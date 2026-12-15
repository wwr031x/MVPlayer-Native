// Equalizer —— 十段图示均衡，直接处理 16bit 交错 PCM。
// 挂在 AudioEngine 的解码回调末尾：只有 WASAPI / waveOut 这两个后端能插进来，
// 内置 MediaPlayer 后端没有 PCM 出口，设成内置时均衡不生效（调音台面板里有提示）。
using System;

namespace MVPlayerNative.Player
{
    internal sealed class Equalizer
    {
        public const int Bands = 10;
        private static readonly float[] Freqs = { 31f, 62f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f };

        // 一阶状态的双二阶（RBJ peaking），直接形 I
        private struct Biquad
        {
            public float B0, B1, B2, A1, A2;
            public float X1, X2, Y1, Y2;
        }

        private Biquad[][] _ch;   // [声道][段]
        private int _rate = 48000;
        private int _channels = 2;
        private bool _on;
        private readonly float[] _gains = new float[Bands];
        private readonly object _gate = new object();

        public bool Active { get { return _on; } }

        /// <summary>按当前设置更新系数；rate/channels 或某个增益变了才重算。</summary>
        public void Configure(int rate, int channels, bool enabled, float[] gainsDb)
        {
            if (rate <= 0) rate = 48000;
            if (channels <= 0) channels = 2;
            lock (_gate)
            {
                bool need = _ch == null || rate != _rate || channels != _channels;
                if (gainsDb != null)
                {
                    for (int i = 0; i < Bands; i++)
                    {
                        float v = i < gainsDb.Length ? gainsDb[i] : 0f;
                        if (Math.Abs(v - _gains[i]) > 0.01f) need = true;
                        _gains[i] = v;
                    }
                }
                _on = enabled;
                if (!need) return;

                _rate = rate;
                _channels = channels;
                if (_ch == null || _ch.Length != channels)
                {
                    _ch = new Biquad[channels][];
                    for (int c = 0; c < channels; c++) _ch[c] = new Biquad[Bands];
                }
                for (int c = 0; c < channels; c++)
                    for (int b = 0; b < Bands; b++)
                    {
                        _ch[c][b] = default(Biquad);
                        Peaking(ref _ch[c][b], rate, Freqs[b], _gains[b]);
                    }
            }
        }

        /// <summary>
        /// 清空所有 biquad 的历史状态。seek / 切歌 / 输出格式变化后必须调用：
        /// 否则新位置或新歌开头会带着上一段样本的滤波记忆，产生“砰”的瞬态爆音。
        /// </summary>
        public void Reset()
        {
            lock (_gate)
            {
                if (_ch == null) return;
                for (int c = 0; c < _ch.Length; c++)
                    for (int b = 0; b < _ch[c].Length; b++)
                        _ch[c][b] = default(Biquad);
            }
        }

        /// <summary>原地处理一段 16bit 交错 PCM。</summary>
        public void Process(byte[] pcm, int frames, int channels)
        {
            if (!_on || pcm == null || frames <= 0) return;
            Biquad[][] table;
            lock (_gate) table = _ch;
            if (table == null || table.Length < channels) return;

            int n = frames * channels;
            for (int i = 0; i < n; i++)
            {
                int si = i * 2;
                if (si + 1 >= pcm.Length) return;
                int c = i % channels;
                Biquad[] band = table[c];
                float x = (short)(pcm[si] | (pcm[si + 1] << 8));
                for (int b = 0; b < Bands; b++)
                {
                    Biquad q = band[b];
                    float y = q.B0 * x + q.B1 * q.X1 + q.B2 * q.X2 - q.A1 * q.Y1 - q.A2 * q.Y2;
                    q.X2 = q.X1; q.X1 = x;
                    q.Y2 = q.Y1; q.Y1 = y;
                    band[b] = q;
                    x = y;
                }
                int v = (int)x;
                if (v > 32767) v = 32767;
                else if (v < -32768) v = -32768;
                pcm[si] = (byte)(v & 0xff);
                pcm[si + 1] = (byte)((v >> 8) & 0xff);
            }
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
