// AudioEnhancer —— 低音质音源的后优化 DSP（只在有损/低码率流上启用，无损源直通）。
//
// 说明：后处理不能把 128k MP3 变成真正的无损文件，但可以针对有损编码常见的
// “发闷、高频被切、低频发虚”做感知补偿：
//   1) 24Hz 次声高通，清掉无用低频摆动；
//   2) 85Hz 低架 + 55~110Hz 二次谐波低频修复，让小音箱/耳机也能感到低频下潜；
//   3) 2.2~6.5kHz 激励带软饱和生成谐波，再经 7.2kHz 高通，补空气感和细节；
//   4) 11kHz 高架轻微提亮（有损编码最常丢掉这一段）；
//   5) 220Hz 以上 Side 微展宽（+6%），改善分离度；
//   6) 0.94 以上软限幅，避免新增谐波造成削顶。
//
// 处理 16bit 交错 PCM；挂载在 Equalizer 之后、软件音量之前，waveOut / WASAPI 共用。
using System;
using MVPlayerNative.Core;

namespace MVPlayerNative.Player
{
    internal sealed class AudioEnhancer
    {
        private struct Biquad
        {
            public float B0, B1, B2, A1, A2;
            public float Z1, Z2;

            public float Process(float x)
            {
                // 转置直接 II 型：状态少、数值稳定，适合实时音频块。
                float y = B0 * x + Z1;
                Z1 = B1 * x - A1 * y + Z2;
                Z2 = B2 * x - A2 * y;
                return y;
            }

            public void Reset()
            {
                Z1 = 0f;
                Z2 = 0f;
            }

            public void SetHighPass(float fs, float f, float q)
            {
                double w0 = 2.0 * Math.PI * f / fs;
                float cos = (float)Math.Cos(w0);
                float alpha = (float)Math.Sin(w0) / (2f * q);
                float a0 = 1f + alpha;
                B0 = ((1f + cos) * 0.5f) / a0;
                B1 = -(1f + cos) / a0;
                B2 = ((1f + cos) * 0.5f) / a0;
                A1 = (-2f * cos) / a0;
                A2 = (1f - alpha) / a0;
            }

            public void SetLowPass(float fs, float f, float q)
            {
                double w0 = 2.0 * Math.PI * f / fs;
                float cos = (float)Math.Cos(w0);
                float alpha = (float)Math.Sin(w0) / (2f * q);
                float a0 = 1f + alpha;
                B0 = ((1f - cos) * 0.5f) / a0;
                B1 = (1f - cos) / a0;
                B2 = ((1f - cos) * 0.5f) / a0;
                A1 = (-2f * cos) / a0;
                A2 = (1f - alpha) / a0;
            }

            public void SetLowShelf(float fs, float f, float gainDb)
            {
                float A = (float)Math.Pow(10.0, gainDb / 40.0);
                double w0 = 2.0 * Math.PI * f / fs;
                float cos = (float)Math.Cos(w0);
                float sin = (float)Math.Sin(w0);
                const float S = 0.8f;
                float alpha = sin * 0.5f * (float)Math.Sqrt((A + 1.0 / A) * (1.0 / S - 1.0) + 2.0);
                float sq = (float)Math.Sqrt(A);
                float a0 = (A + 1f) + (A - 1f) * cos + 2f * sq * alpha;
                B0 = (A * ((A + 1f) - (A - 1f) * cos + 2f * sq * alpha)) / a0;
                B1 = (2f * A * ((A - 1f) - (A + 1f) * cos)) / a0;
                B2 = (A * ((A + 1f) - (A - 1f) * cos - 2f * sq * alpha)) / a0;
                A1 = (-2f * ((A - 1f) + (A + 1f) * cos)) / a0;
                A2 = ((A + 1f) + (A - 1f) * cos - 2f * sq * alpha) / a0;
            }

            public void SetHighShelf(float fs, float f, float gainDb)
            {
                float A = (float)Math.Pow(10.0, gainDb / 40.0);
                double w0 = 2.0 * Math.PI * f / fs;
                float cos = (float)Math.Cos(w0);
                float sin = (float)Math.Sin(w0);
                const float S = 0.8f;
                float alpha = sin * 0.5f * (float)Math.Sqrt((A + 1.0 / A) * (1.0 / S - 1.0) + 2.0);
                float sq = (float)Math.Sqrt(A);
                float a0 = (A + 1f) - (A - 1f) * cos + 2f * sq * alpha;
                B0 = (A * ((A + 1f) + (A - 1f) * cos + 2f * sq * alpha)) / a0;
                B1 = (-2f * A * ((A - 1f) + (A + 1f) * cos)) / a0;
                B2 = (A * ((A + 1f) + (A - 1f) * cos - 2f * sq * alpha)) / a0;
                A1 = (2f * ((A - 1f) - (A + 1f) * cos)) / a0;
                A2 = ((A + 1f) - (A - 1f) * cos - 2f * sq * alpha) / a0;
            }
        }

        private sealed class ChannelState
        {
            public Biquad HpSub;
            public Biquad LowShelf;
            public Biquad HighShelf;
            public Biquad ExcHp, ExcLp, ExcPost;
            public Biquad LowHp, LowLp, LowPost;
        }

        // 激励器参数（与离线验证脚本 /tmp/dsp_proto3.py 同值）：中性偏暖、不刺耳。
        private const float ExcDrive = 2.8f;
        private const float ExcBias = 0.35f;
        private const float ExcMix = 0.30f;
        private const float LowDrive = 2.2f;
        private const float LowBias = 0.20f;
        private const float LowMix = 0.12f;
        private const float WidthAdd = 0.06f;
        private const float LimitThreshold = 0.94f;
        private static readonly float ExcBiasTanh = (float)Math.Tanh(ExcBias);
        private static readonly float ExcLinear = 1f - ExcBiasTanh * ExcBiasTanh;
        private static readonly float LowBiasTanh = (float)Math.Tanh(LowBias);
        private static readonly float LowLinear = 1f - LowBiasTanh * LowBiasTanh;

        private ChannelState[] _ch;
        private Biquad _widthHp;
        private int _rate = 48000;
        private int _channels = 2;
        private bool _on;
        private readonly object _gate = new object();

        public bool Active { get { return _on; } }

        public void Configure(int rate, int channels, bool enabled)
        {
            if (rate <= 0) rate = 48000;
            if (channels <= 0) channels = 2;
            lock (_gate)
            {
                bool layoutChanged = _ch == null || rate != _rate || channels != _channels || _ch.Length != channels;
                bool wasOn = _on;
                _rate = rate;
                _channels = channels;
                _on = enabled;
                if (layoutChanged)
                {
                    _ch = new ChannelState[channels];
                    for (int c = 0; c < channels; c++)
                    {
                        var cs = new ChannelState();
                        cs.HpSub.SetHighPass(rate, 24f, 0.707f);
                        cs.LowShelf.SetLowShelf(rate, 85f, 0.7f);
                        cs.HighShelf.SetHighShelf(rate, 11000f, 1.0f);
                        cs.ExcHp.SetHighPass(rate, 2200f, 0.8f);
                        cs.ExcLp.SetLowPass(rate, 6500f, 0.7f);
                        cs.ExcPost.SetHighPass(rate, 7200f, 0.707f);
                        cs.LowHp.SetHighPass(rate, 45f, 0.7f);
                        cs.LowLp.SetLowPass(rate, 110f, 0.7f);
                        cs.LowPost.SetHighPass(rate, 95f, 0.707f);
                        _ch[c] = cs;
                    }
                    _widthHp.SetHighPass(rate, 220f, 0.707f);
                    ResetState();
                }
                else if (enabled && !wasOn)
                {
                    ResetState();
                }
            }
        }

        public void Reset()
        {
            lock (_gate) { ResetState(); }
        }

        private void ResetState()
        {
            if (_ch == null) return;
            for (int c = 0; c < _ch.Length; c++)
            {
                var cs = _ch[c];
                if (cs == null) continue;
                cs.HpSub.Reset(); cs.LowShelf.Reset(); cs.HighShelf.Reset();
                cs.ExcHp.Reset(); cs.ExcLp.Reset(); cs.ExcPost.Reset();
                cs.LowHp.Reset(); cs.LowLp.Reset(); cs.LowPost.Reset();
            }
            _widthHp.Reset();
        }

        /// <summary>原地处理一段 16bit 交错 PCM（与 Equalizer 相同的调用约定）。</summary>
        public void Process(byte[] pcm, int frames, int channels)
        {
            if (!_on || pcm == null || frames <= 0) return;
            lock (_gate)
            {
                ChannelState[] table = _ch;
                if (table == null || table.Length < channels || channels <= 0) return;

                if (channels == 2)
                {
                    ChannelState cl = table[0];
                    ChannelState cr = table[1];
                    for (int f = 0, si = 0; f < frames; f++, si += 4)
                    {
                        if (si + 3 >= pcm.Length) return;
                        float l = (short)(pcm[si] | (pcm[si + 1] << 8)) * (1f / 32768f);
                        float r = (short)(pcm[si + 2] | (pcm[si + 3] << 8)) * (1f / 32768f);
                        l = ProcessChannel(cl, l);
                        r = ProcessChannel(cr, r);

                        // 220Hz 以上 Side 微展宽：只动高频空间感，低频保持居中扎实。
                        float mid = 0.5f * (l + r);
                        float side = 0.5f * (l - r);
                        side += WidthAdd * _widthHp.Process(side);
                        l = Limit(mid + side);
                        r = Limit(mid - side);

                        WriteSample(pcm, si, l);
                        WriteSample(pcm, si + 2, r);
                    }
                    return;
                }

                for (int f = 0, baseIdx = 0; f < frames; f++, baseIdx += channels * 2)
                {
                    for (int c = 0; c < channels; c++)
                    {
                        int si = baseIdx + c * 2;
                        if (si + 1 >= pcm.Length) return;
                        float x = (short)(pcm[si] | (pcm[si + 1] << 8)) * (1f / 32768f);
                        x = Limit(ProcessChannel(table[c], x));
                        WriteSample(pcm, si, x);
                    }
                }
            }
        }

        private static float ProcessChannel(ChannelState cs, float x)
        {
            x = cs.HpSub.Process(x);
            x = cs.LowShelf.Process(x);
            x = cs.HighShelf.Process(x);

            // 细节激励：带内软饱和后减掉线性基波，只留新增谐波，再高通到 7.2kHz 以上。
            float band = cs.ExcHp.Process(x);
            band = cs.ExcLp.Process(band);
            float shaped = (float)Math.Tanh(ExcDrive * band + ExcBias) - ExcBiasTanh
                           - ExcDrive * ExcLinear * band;
            float exc = cs.ExcPost.Process(shaped) * ExcMix;

            // 低频修复：55~110Hz 只留二次谐波，给小单元补一点“听得见的低音”。
            float low = cs.LowHp.Process(x);
            low = cs.LowLp.Process(low);
            float lowShaped = (float)Math.Tanh(LowDrive * low + LowBias) - LowBiasTanh
                              - LowDrive * LowLinear * low;
            float bass = cs.LowPost.Process(lowShaped) * LowMix;

            return x + exc + bass;
        }

        private static float Limit(float y)
        {
            float a = y >= 0f ? y : -y;
            if (a <= LimitThreshold) return y;
            float over = (a - LimitThreshold) / (1f - LimitThreshold);
            float lim = LimitThreshold + (1f - LimitThreshold) * (float)Math.Tanh(over);
            return y >= 0f ? lim : -lim;
        }

        private static void WriteSample(byte[] pcm, int si, float sample)
        {
            float v = sample * 32768f;
            int iv = v >= 0f ? (int)(v + 0.5f) : (int)(v - 0.5f);
            if (iv > 32767) iv = 32767;
            else if (iv < -32768) iv = -32768;
            pcm[si] = (byte)(iv & 0xff);
            pcm[si + 1] = (byte)((iv >> 8) & 0xff);
        }

        // ------------------------------------------------------------ 音源判定

        /// <summary>根据插件写入的 Song.Quality 判断是不是无损/高解析源。</summary>
        public static bool IsLosslessLabel(string quality)
        {
            if (string.IsNullOrEmpty(quality)) return false;
            string q = quality.ToUpperInvariant();
            return q.Contains("无损") || q.Contains("FLAC") || q.Contains("母带") || q.Contains("全景声")
                || q.Contains("HI-RES") || q.Contains("HIRES") || q.Contains("JYMASTER") || q.Contains("LOSSLESS");
        }

        /// <summary>
        /// 这首当前解析到的音源是否需要启用后优化：
        /// 无损直通；在线有损/低码率/未知音质启用；本地仅常见有损扩展名启用。
        /// </summary>
        public static bool ShouldEnhanceSong(Song song)
        {
            if (song == null) return false;
            if (song.Source == Src.Local)
            {
                string ext = "";
                try { ext = (System.IO.Path.GetExtension(song.Id ?? "") ?? "").ToLowerInvariant(); }
                catch { }
                return ext == ".mp3" || ext == ".m4a" || ext == ".aac" || ext == ".ogg" || ext == ".opus" || ext == ".wma";
            }
            if (string.IsNullOrEmpty(song.Quality)) return true;
            return !IsLosslessLabel(song.Quality);
        }
    }
}