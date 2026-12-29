// Equalizer —— 十段图示均衡，直接处理 16bit 交错 PCM。
// 挂在 AudioEngine 的解码回调末尾：只有自渲染 PCM 通路（waveOut）能插进来，
// 内置 MediaPlayer 后端没有 PCM 出口，设成内置时均衡不生效。
using System;

namespace MVPlayerNative.Player
{
    internal sealed class Equalizer
    {
        public const int Bands = 10;
        private static readonly float[] Freqs = { 31f, 62f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f };

        // 二阶 IIR 双二阶（RBJ peaking）
        private struct Biquad
        {
            public float B0, B1, B2, A1, A2;
            public float X1, X2, Y1, Y2;
        }

        private Biquad[][] _ch;   // [声道][段]
        private int _rate = 48000;
        private int _channels = 2;
        private bool _on;
        private float _preamp = 1f;
        private const float LimiterThreshold = 0.95f;   // 约 31129，真正接近满刻度才介入
        private readonly float[] _gains = new float[Bands];
        private readonly object _gate = new object();

        public bool Active { get { return _on; } }
        public float Preamp { get { return _preamp; } }

        /// <summary>按当前设置更新系数；rate/channels 或某个增益变了才重算。</summary>
        public void Configure(int rate, int channels, bool enabled, float[] gainsDb)
        {
            if (rate <= 0) rate = 48000;
            if (channels <= 0) channels = 2;
            lock (_gate)
            {
                bool layoutChanged = _ch == null || rate != _rate || channels != _channels || _ch.Length != channels;
                bool coeffChanged = layoutChanged;
                if (gainsDb != null)
                {
                    for (int i = 0; i < Bands; i++)
                    {
                        float v = i < gainsDb.Length ? gainsDb[i] : 0f;
                        if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
                        if (v > 12f) v = 12f; else if (v < -12f) v = -12f;
                        if (Math.Abs(v - _gains[i]) > 0.01f) coeffChanged = true;
                        _gains[i] = v;
                    }
                }
                bool wasOn = _on;
                _on = enabled;
                if (enabled && !wasOn) ResetStatesLocked();
                if (!coeffChanged) return;

                _rate = rate;
                _channels = channels;
                if (layoutChanged)
                {
                    _ch = new Biquad[channels][];
                    for (int c = 0; c < channels; c++) _ch[c] = new Biquad[Bands];
                }
                // 重算系数时保留每段滤波器的历史状态（X/Y），避免拖动均衡滑块时
                // 状态被清零造成“咔哒”瞬态；切歌/seek 才调用 Reset() 清状态。
                for (int c = 0; c < channels; c++)
                    for (int b = 0; b < Bands; b++)
                    {
                        Biquad q = _ch[c][b];
                        Peaking(ref q, rate, Freqs[b], _gains[b]);
                        _ch[c][b] = q;
                    }

                // 完整前级补偿：相邻低频段（31/62/125Hz）提升会叠加，不能只按单段最大增益补。
                // 这里直接按 10 段级联后的实际峰值响应算前级，保证均衡后的峰值不超过 0dBFS；
                // 后级软限幅只兜底，不再靠压限硬吃掉低频峰值，从而避免嗡嗡的失真声。
                float peakDb = PeakResponseDb(rate);
                _preamp = (float)Math.Pow(10.0, -peakDb / 20.0);
            }
        }

        private void ResetStatesLocked()
        {
            if (_ch == null) return;
            for (int c = 0; c < _ch.Length; c++)
                for (int b = 0; b < _ch[c].Length; b++)
                {
                    _ch[c][b].X1 = 0f;
                    _ch[c][b].X2 = 0f;
                    _ch[c][b].Y1 = 0f;
                    _ch[c][b].Y2 = 0f;
                }
        }

        /// <summary>在 20Hz~20kHz（不超过输出奈奎斯特的 90%）对数频率点上求 10 段级联后的最大增益响应 dB。</summary>
        private float PeakResponseDb(int rate)
        {
            if (_ch == null || _ch.Length == 0) return 0f;
            Biquad[] band = _ch[0];
            double fMax = Math.Min(20000.0, rate * 0.45);
            if (fMax < 100.0) fMax = 100.0;
            double logLo = Math.Log(20.0), logHi = Math.Log(fMax);
            const int Points = 180;
            double peak = 0.0;   // 至少 0dB：只有全频被抬升时才需要衰减前级
            for (int i = 0; i <= Points; i++)
            {
                double f = Math.Exp(logLo + (logHi - logLo) * i / Points);
                double w = 2.0 * Math.PI * f / rate;
                double z1r = Math.Cos(w), z1i = -Math.Sin(w);
                double z2r = Math.Cos(2.0 * w), z2i = -Math.Sin(2.0 * w);
                double totalDb = 0.0;
                for (int b = 0; b < Bands; b++)
                {
                    Biquad q = band[b];
                    double nr = q.B0 + q.B1 * z1r + q.B2 * z2r;
                    double ni = q.B1 * z1i + q.B2 * z2i;
                    double dr = 1.0 + q.A1 * z1r + q.A2 * z2r;
                    double di = q.A1 * z1i + q.A2 * z2i;
                    double mag2 = (nr * nr + ni * ni) / Math.Max(1e-20, dr * dr + di * di);
                    totalDb += 10.0 * Math.Log10(Math.Max(mag2, 1e-20));
                }
                if (totalDb > peak) peak = totalDb;
            }
            return (float)peak;
        }

        /// <summary>
        /// 清空所有 biquad 的历史状态。seek / 切歌 / 输出格式变化后必须调用：
        /// 否则新位置或新歌开头会带着上一段样本的滤波记忆，产生“砰”的瞬态爆音。
        /// 注意只清 X/Y 历史，不能把 B0..A2 系数一起清掉（清掉就等于整条均衡变全零静音）。
        /// </summary>
        public void Reset()
        {
            lock (_gate) { ResetStatesLocked(); }
        }

        /// <summary>原地处理一段 16bit 交错 PCM。</summary>
        public void Process(byte[] pcm, int frames, int channels)
        {
            if (!_on || pcm == null || frames <= 0) return;
            lock (_gate)
            {
                Biquad[][] table = _ch;
                if (table == null || table.Length < channels) return;

                int n = frames * channels;
                float pre = _preamp;
                if (pre <= 0f || float.IsNaN(pre)) pre = 1f;
                for (int i = 0; i < n; i++)
                {
                    int si = i * 2;
                    if (si + 1 >= pcm.Length) return;
                    int c = i % channels;
                    Biquad[] band = table[c];
                    float x = (short)(pcm[si] | (pcm[si + 1] << 8));
                    x *= pre;
                    for (int b = 0; b < Bands; b++)
                    {
                        Biquad q = band[b];
                        float y = q.B0 * x + q.B1 * q.X1 + q.B2 * q.X2 - q.A1 * q.Y1 - q.A2 * q.Y2;
                        q.X2 = q.X1; q.X1 = x;
                        q.Y2 = q.Y1; q.Y1 = y;
                        band[b] = q;
                        x = y;
                    }
                    // 真正的软限幅：从 0.95 起平滑压缩到 1.0 以内，连续单调，
                    // 不会像旧版 tanh(x/32767) 那样在阈值处把峰值从 30000 直接压到 23700 造成破音。
                    x = SoftLimit(x);
                    int v = (int)Math.Round(x);
                    if (v > 32767) v = 32767;
                    else if (v < -32768) v = -32768;
                    pcm[si] = (byte)(v & 0xff);
                    pcm[si + 1] = (byte)((v >> 8) & 0xff);
                }
            }
        }

        private static float SoftLimit(float x)
        {
            const float lim = LimiterThreshold * 32767f;
            const float range = 32767f - lim;
            if (x > lim) return lim + range * (float)Math.Tanh((x - lim) / range);
            if (x < -lim) return -lim - range * (float)Math.Tanh((-x - lim) / range);
            return x;
        }

        /// <summary>
        /// RBJ peaking 系数。Q≈1.41 大致对应一个倍频程带宽，10 段 31Hz~16kHz 正好铺满。
        /// gainDb=0 时分子分母相同，滤波器退化成直通。
        /// </summary>
        private static void Peaking(ref Biquad q, float fs, float f, float gainDb)
        {
            if (gainDb > 11.9f) gainDb = 11.9f;
            if (gainDb < -11.9f) gainDb = -11.9f;
            if (fs <= 0) fs = 48000f;
            if (f > fs * 0.45f) f = fs * 0.45f;

            float A = (float)Math.Pow(10.0, gainDb / 40.0);
            double w0 = 2.0 * Math.PI * f / fs;
            float cos = (float)Math.Cos(w0);
            float alpha = (float)Math.Sin(w0) / (2.0f * 1.41f);
            float a0 = 1f + alpha / A;
            q.B0 = (1f + alpha * A) / a0;
            q.B1 = (-2f * cos) / a0;
            q.B2 = (1f - alpha * A) / a0;
            q.A1 = (-2f * cos) / a0;
            q.A2 = (1f - alpha / A) / a0;
        }
    }
}