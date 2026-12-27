// 频谱：真实采集走 WASAPI loopback（抓默认输出设备的混音），失败则降级成时间驱动的伪频谱。
// 一个 radix-2 FFT + 对数分带 + 节拍检测，供七个可视化预设驱动。
using System;
using System.Threading;
using MVPlayerNative.Core;

namespace MVPlayerNative.Player
{
    /// <summary>迭代式 radix-2 复数 FFT（原地）。长度必须是 2 的幂。</summary>
    internal static class Fft
    {
        public static void Forward(float[] re, float[] im)
        {
            int n = re.Length;
            if (n < 2 || im.Length != n) return;
            // 位反转置换
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    float t = re[i]; re[i] = re[j]; re[j] = t;
                    t = im[i]; im[i] = im[j]; im[j] = t;
                }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len;
                float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    float cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = i + k + len / 2;
                        float xr = re[b] * cr - im[b] * ci;
                        float xi = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi;
                        re[a] += xr; im[a] += xi;
                        float ncr = cr * wr - ci * wi;
                        ci = cr * wi + ci * wr;
                        cr = ncr;
                    }
                }
            }
        }
    }

    /// <summary>64 段对数频谱 + 节拍。UI 每帧 Tick 一次做平滑与衰减。</summary>
    internal sealed class SpectrumAnalyzer : IDisposable
    {
        public const int Bands = 64;
        private const int FftSize = 2048;
        private const int Hop = 512;

        public readonly float[] Level = new float[Bands];      // 平滑后的输出（0..1）
        public readonly float[] Peak = new float[Bands];       // 峰值保持

        // ================= 8 段频谱（KUGOU WAVE 的分法） =================
        // 原来的 64 段对数分箱是"平均律"式的，可视化拿它并段只能画出整屏一起呼吸；
        // 这里按 KUGOU 的 8 个频段独立取峰值，每段自带增益，给 SILK 之类的可视化用。
        public const int Bands8 = 8;
        // 每段的显示增益 = KUGOU 默认配置的 0~100 值 / 50：
        //   SubBass 90, Bass 92, LowMid 50, Mid 50, HighMid 50, Presence 25, Brilliance 50, Air 48
        private static readonly float[] Gain8 = { 1.8f, 1.84f, 1.0f, 1.0f, 1.0f, 0.5f, 1.0f, 0.96f };
        // 8 段的真实频率上下界（Hz）
        private static readonly double[] F8Lo = { 20, 60, 150, 400, 1000, 2500, 5000, 10000 };
        private static readonly double[] F8Hi = { 60, 150, 400, 1000, 2500, 5000, 10000, 16000 };
        private readonly float[] _raw8 = new float[Bands8];
        public readonly float[] Level8 = new float[Bands8];    // 已按增益放大、已归一化到 0..1
        public readonly float[] Peak8 = new float[Bands8];     // 峰值帽（带衰减）
        public float SubBass { get { return Level8[0]; } }     // 20~60Hz
        public float Bass8 { get { return Level8[1]; } }       // 60~150Hz
        public float LowMid { get { return Level8[2]; } }      // 150~400Hz
        public float Mid8 { get { return Level8[3]; } }        // 400~1kHz
        public float HighMid { get { return Level8[4]; } }     // 1k~2.5kHz
        public float Presence { get { return Level8[5]; } }    // 2.5k~5kHz
        public float Brilliance { get { return Level8[6]; } }  // 5k~10kHz
        public float Air { get { return Level8[7]; } }         // 10k~16kHz

        // ---- 3 个音色感知量（0..1） ----
        public float Warmth { get; private set; }      // 低频能量 / 总能量（20~400Hz 占比）
        public float Brightness { get; private set; }  // 高频能量 / 总能量（5k~16kHz 占比）
        public float Sharpness { get; private set; }   // 谱通量正导数之和（攻击感），已平滑
        private float _rawWarmth, _rawBrightness, _rawSharpness;

        public float Energy { get; private set; }               // 总能量 0..1
        public float Bass { get; private set; }
        public float Mid { get; private set; }
        public float Treble { get; private set; }
        public float Beat { get; private set; }                 // 0..1 脉冲
        public float Bpm { get; private set; }                  // 估计 BPM（0 = 还没测出来）
        public bool BeatHit { get; private set; }
        public bool RealCapture { get; private set; }           // 是否是真实采集
        public string StatusText { get; private set; }

        private readonly float[] _raw = new float[Bands];
        private float _rawEnergy, _rawBass, _rawMid, _rawTreble;
        private readonly object _gate = new object();

        private WasapiLoopback _wasapi;
        private Thread _pseudoThread;
        private volatile bool _running;
        private readonly Random _rnd = new Random(20261114);

        // FFT 工作区
        private readonly float[] _fftRe = new float[FftSize];
        private readonly float[] _fftIm = new float[FftSize];
        private readonly float[] _window = new float[FftSize];
        private readonly float[] _ring = new float[FftSize];
        private int _ringPos;
        private int _sinceHop;
        private int _bandHi = -1;
        private double[] _bandF0, _bandF1;   // 每段的真实频率上下界（Hz），算 bass/mid/treble 时要用
        private bool _bandTableReady;

        // 8 段用的 bin 区间 + 逐 bin 幅度缓存（64 段 / 8 段 / 音色量共用，省掉重复 sqrt）
        private int[] _b8Start, _b8End;
        private float[] _mag;
        private readonly float[] _prevRaw = new float[Bands];   // 上一帧的 64 段值，算谱通量（Sharpness）

        private float _bassHist = 1e-4f;

        public SpectrumAnalyzer()
        {
            for (int i = 0; i < FftSize; i++)
                _window[i] = (float)(0.5 * (1 - Math.Cos(2 * Math.PI * i / (FftSize - 1))));
            StatusText = "初始化中";
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _wasapi = new WasapiLoopback();
            _wasapi.Samples += OnWasapiSamples;
            // WASAPI 初始化要枚举系统音频设备（IMMDeviceEnumerator + COM）。这台机器装了好几个
            // 蓝牙音频设备，枚举它们会超时，实测能把主线程卡住两分半，表现就是「窗口一直不出来」。
            // 所以整段丢后台线程，UI 先起来，频谱晚几十秒就绪。
            System.Threading.Tasks.Task.Run(delegate
            {
                bool ok = false;
                try { ok = _wasapi.Start(); }
                catch (Exception ex) { Log.Warn("WASAPI 启动失败：" + ex.Message); }
                RealCapture = ok;
                if (ok)
                {
                    Log.Info("频谱采集：WASAPI loopback " + _wasapi.SampleRate + "Hz " + _wasapi.Channels + "ch");
                    StatusText = "真实频谱";
                }
                else
                {
                    Log.Warn("频谱采集：降级为伪频谱");
                    StatusText = "模拟频谱";
                    _pseudoThread = new Thread(PseudoLoop) { IsBackground = true, Name = "pseudo-viz" };
                    _pseudoThread.Start();
                }
            });
        }

        private void OnWasapiSamples(float[] mono, int count, int sampleRate)
        {
            if (!_bandTableReady) BuildBandTable(sampleRate);
            for (int i = 0; i < count; i++)
            {
                _ring[_ringPos] = mono[i];
                _ringPos = (_ringPos + 1) % FftSize;
                if (++_sinceHop >= Hop)
                {
                    _sinceHop = 0;
                    ComputeFrame(sampleRate);
                }
            }
        }

        /// <summary>把 30Hz~16kHz 按对数分成 64 段，预计算每段的 bin 区间。</summary>
        private int[] _bandStart, _bandEnd;
        private void BuildBandTable(int sampleRate)
        {
            _bandTableReady = true;
            double binHz = (double)sampleRate / FftSize;
            _bandStart = new int[Bands];
            _bandEnd = new int[Bands];
            _bandF0 = new double[Bands];
            _bandF1 = new double[Bands];
            double lo = 30, hi = Math.Min(16000, sampleRate * 0.45);
            int maxBin = FftSize / 2 - 1;
            for (int b = 0; b < Bands; b++)
            {
                double f0 = lo * Math.Pow(hi / lo, (double)b / Bands);
                double f1 = lo * Math.Pow(hi / lo, (double)(b + 1) / Bands);
                _bandF0[b] = f0;
                _bandF1[b] = f1;
                int i0 = (int)Math.Floor(f0 / binHz);
                int i1 = (int)Math.Ceiling(f1 / binHz);
                if (i1 <= i0) i1 = i0 + 1;
                _bandStart[b] = Math.Max(1, Math.Min(maxBin, i0));
                _bandEnd[b] = Math.Max(_bandStart[b] + 1, Math.Min(maxBin + 1, i1));
            }
            _bandHi = maxBin;
            Build8Table(sampleRate);
        }

        /// <summary>按 KUGOU WAVE 的分法给 8 段固定频率区间算 bin 范围。</summary>
        private void Build8Table(int sampleRate)
        {
            double binHz = (double)sampleRate / FftSize;
            int maxBin = FftSize / 2 - 1;
            _b8Start = new int[Bands8];
            _b8End = new int[Bands8];
            for (int b = 0; b < Bands8; b++)
            {
                double f0 = F8Lo[b];
                double f1 = Math.Min(F8Hi[b], sampleRate * 0.45);
                int i0 = (int)Math.Floor(f0 / binHz);
                int i1 = (int)Math.Ceiling(f1 / binHz);
                if (i1 <= i0) i1 = i0 + 1;
                _b8Start[b] = Math.Max(1, Math.Min(maxBin, i0));
                _b8End[b] = Math.Max(_b8Start[b] + 1, Math.Min(maxBin + 1, i1));
            }
        }

        private void ComputeFrame(int sampleRate)
        {
            // 环形缓冲 → 按时间顺序铺到 FFT 输入
            int n = FftSize;
            for (int i = 0; i < n; i++)
            {
                int idx = (_ringPos + i) % n;
                _fftRe[i] = _ring[idx] * _window[i];
                _fftIm[i] = 0;
            }
            Fft.Forward(_fftRe, _fftIm);

            float norm = 2f / n;
            int maxBin = n / 2 - 1;
            // 先把每个 bin 的幅度算一遍：64 段、8 段、Warmth/Brightness 都复用这份数据
            if (_mag == null || _mag.Length != maxBin + 1) _mag = new float[maxBin + 1];
            for (int k = 1; k <= maxBin; k++)
                _mag[k] = (float)Math.Sqrt(_fftRe[k] * _fftRe[k] + _fftIm[k] * _fftIm[k]) * norm;

            double sum = 0;
            float bass = 0, mid = 0, treble = 0;
            int bassN = 0, midN = 0, trebN = 0;
            double binHz = (double)sampleRate / n;

            var raw = new float[Bands];
            for (int b = 0; b < Bands; b++)
            {
                float peak = 0;
                double acc = 0;
                int cnt = 0;
                for (int k = _bandStart[b]; k < _bandEnd[b]; k++)
                {
                    float mag = _mag[k];
                    if (mag > peak) peak = mag;
                    acc += mag; cnt++;
                }
                float v = peak * 0.65f + (float)(acc / Math.Max(1, cnt)) * 0.35f;
                // dB 映射：-72dB..-6dB → 0..1（再开个方根让低段更容易看见）
                double db = 20 * Math.Log10(v + 1e-9);
                float norm01 = (float)Clamp01((db + 72) / 66.0);
                raw[b] = (float)Math.Pow(norm01, 0.85);
                sum += raw[b] * raw[b];

                // 频段归属必须按该段的**真实频率**判断。原来这里写的是
                // `double f = b * (16000.0 / Bands);` —— 线性均分，而 _bandStart/_bandEnd
                // 是对数分布（30Hz→16kHz），两者对不上，导致 bass/mid/treble 完全错位。
                // 下面三段边界对齐 Mineradio 原版 AnalyserNode 的分组：
                //   bass = 52~165Hz, mid = 420~2600Hz, treble = 9000~14000Hz
                double fc = (_bandF0[b] + _bandF1[b]) * 0.5;
                if (fc >= 52 && fc < 165) { bass += peak; bassN++; }
                else if (fc >= 420 && fc < 2600) { mid += peak; midN++; }
                else if (fc >= 9000 && fc < 14000) { treble += peak; trebN++; }
            }

            float energy = (float)Math.Sqrt(sum / Bands);
            float bassV = Db01(bass / Math.Max(1, bassN));
            float midV = Db01(mid / Math.Max(1, midN));
            float trebV = Db01(treble / Math.Max(1, trebN));

            // ---------------- 8 段（KUGOU WAVE 分法） ----------------
            var raw8 = new float[Bands8];
            for (int b = 0; b < Bands8; b++)
            {
                float peak = 0;
                double acc = 0;
                int cnt = 0;
                for (int k = _b8Start[b]; k < _b8End[b]; k++)
                {
                    float mag = _mag[k];
                    if (mag > peak) peak = mag;
                    acc += mag; cnt++;
                }
                float v = peak * 0.65f + (float)(acc / Math.Max(1, cnt)) * 0.35f;
                double db = 20 * Math.Log10(v + 1e-9);
                float baseN = (float)Clamp01((db + 72) / 66.0);
                // 先开 0.9 次方让高频段也看得见，再乘该段增益（配置 0~100 / 50），最后归一化 clamp
                raw8[b] = (float)Math.Min(1.0, Math.Pow(baseN, 0.9) * Gain8[b]);
            }

            // ---------------- 音色感知量 ----------------
            // Warmth / Brightness：线性功率占比（低频、高频各占总能量多少），乘标定系数拉到 0..1
            double powTotal = 0, powWarm = 0, powBright = 0;
            for (int k = 1; k <= maxBin; k++)
            {
                double f = k * binHz;
                double p = (double)_mag[k] * _mag[k];
                powTotal += p;
                if (f <= 400) powWarm += p;
                else if (f >= 5000) powBright += p;
            }
            float warmth = powTotal > 1e-12 ? (float)Clamp01(powWarm / powTotal * 2.2) : 0f;
            float bright = powTotal > 1e-12 ? (float)Clamp01(powBright / powTotal * 3.0) : 0f;

            // Sharpness：谱通量正增量之和 / 段数 —— 越是"噼里啪啦"的攻击（鼓、拨弦）越大
            float flux = 0;
            for (int b = 0; b < Bands; b++)
            {
                float d = raw[b] - _prevRaw[b];
                if (d > 0) flux += d;
            }
            Array.Copy(raw, _prevRaw, Bands);
            float sharp = (float)Clamp01(flux / Bands * 6.0);

            lock (_gate)
            {
                Array.Copy(raw, _raw, Bands);
                Array.Copy(raw8, _raw8, Bands8);
                _rawEnergy = energy;
                _rawBass = bassV;
                _rawMid = midV;
                _rawTreble = trebV;
                _rawWarmth = warmth;
                _rawBrightness = bright;
                _rawSharpness = sharp;
                // 节拍：看低频能量相对历史均值的「跳变」，而不是绝对比值。
                // 原来的 bassV > _bassHist*1.35+0.05 在低频饱和时恒假（bassV 和 _bassHist 都贴 1.0），
                // 实测 bass=1.00 而 beat 连续为 0，涟漪永远出不来。
                float bassDev = bassV - _bassHist;
                if (bassDev > 0.055f && bassV > 0.10f) _pendingBeat = true;
                _bassHist = _bassHist * 0.88f + bassV * 0.12f;
            }
        }

        private float Db01(float lin)
        {
            double db = 20 * Math.Log10(lin + 1e-9);
            return (float)Clamp01((db + 60) / 54.0);
        }

        private volatile bool _pendingBeat;
        private double _beatEnv;
        // BPM 估计：记录最近 8 次拍点间隔，取中位数换算（不受偶尔漏检/多检影响）
        private double _clock, _lastBeatAt = -1;
        private readonly double[] _beatIv = new double[8];
        private int _beatIvN;

        private void PseudoLoop()
        {
            int t = 0;
            var bands = new float[Bands];
            while (_running)
            {
                Thread.Sleep(40);   // 原来 16ms 空跑一次，实测占 18% CPU；40ms 对 12fps 的 UI 已经够快
                t++;
                double time = t * 0.016;
                // 慢速和弦骨架 + 打击感
                double baseBeat = 0.5 + 0.5 * Math.Sin(time * Math.PI * 2 * 1.9);
                for (int b = 0; b < Bands; b++)
                {
                    double f = (double)b / Bands;
                    double v = 0.30
                             + 0.22 * Math.Sin(time * 1.7 + f * 5.2)
                             + 0.16 * Math.Sin(time * 3.1 + f * 11.0)
                             + 0.10 * Math.Sin(time * 0.7 + f * 2.1);
                    v += baseBeat * 0.30 * Math.Exp(-f * 3.2);            // 低频随拍子起伏
                    v += _rnd.NextDouble() * 0.06;
                    bands[b] = (float)Clamp01(v);
                }
                lock (_gate)
                {
                    Array.Copy(bands, _raw, Bands);
                    // 8 段伪频谱：从 64 段重采样取每段最大值，没有真实采集时 SILK 也要有东西在动
                    for (int i = 0; i < Bands8; i++)
                    {
                        int b0 = (int)((double)i * Bands / Bands8);
                        int b1 = (int)((double)(i + 1) * Bands / Bands8);
                        float m = 0;
                        for (int k = b0; k < b1 && k < Bands; k++) if (bands[k] > m) m = bands[k];
                        _raw8[i] = (float)Math.Min(1.0, m * Gain8[i]);
                    }
                    _rawWarmth = (float)Clamp01((bands[3] + bands[4] + bands[6]) * 0.9);
                    _rawBrightness = (float)Clamp01((bands[44] + bands[52] + bands[60]) * 0.9);
                    _rawSharpness = (float)Clamp01(baseBeat * 0.7 + _rnd.NextDouble() * 0.25);
                    _rawBass = (float)Clamp01(0.35 + 0.55 * baseBeat);
                    _rawMid = (float)(0.40 + 0.2 * Math.Sin(time * 2.3));
                    _rawTreble = (float)(0.30 + 0.15 * Math.Sin(time * 5.1));
                    _rawEnergy = (_rawBass + _rawMid + _rawTreble) / 3f;
                    if (baseBeat > 0.94) _pendingBeat = true;
                }
            }
        }

        /// <summary>UI 每帧调用：把原始频谱平滑成好看的包络。</summary>
        public void Tick(double dt)
        {
            if (dt <= 0) dt = 0.016;
            if (dt > 0.12) dt = 0.12;
            _clock += dt;
            float[] raw;
            float[] raw8;
            float e, ba, mi, tr, w, br, sh;
            bool beat;
            lock (_gate)
            {
                raw = (float[])_raw.Clone();
                raw8 = (float[])_raw8.Clone();
                e = _rawEnergy; ba = _rawBass; mi = _rawMid; tr = _rawTreble;
                w = _rawWarmth; br = _rawBrightness; sh = _rawSharpness;
                beat = _pendingBeat; _pendingBeat = false;
            }

            float up = (float)(1 - Math.Exp(-dt * 26));    // 上升快
            float down = (float)(1 - Math.Exp(-dt * 6.5)); // 回落慢
            for (int i = 0; i < Bands; i++)
            {
                float target = raw[i];
                float cur = Level[i];
                Level[i] = cur + (target - cur) * (target > cur ? up : down);
                // 相邻段轻微互相带动，避免锯齿
                if (i > 0) Level[i] = Math.Max(Level[i], Level[i - 1] * 0.82f);
                if (Level[i] > Peak[i]) Peak[i] = Level[i];
                else Peak[i] = Math.Max(Level[i], Peak[i] - (float)(dt * 0.55));
            }

            Energy += (e - Energy) * (float)(1 - Math.Exp(-dt * 12));
            Bass += (ba - Bass) * (float)(1 - Math.Exp(-dt * 14));
            Mid += (mi - Mid) * (float)(1 - Math.Exp(-dt * 12));
            Treble += (tr - Treble) * (float)(1 - Math.Exp(-dt * 14));

            // 8 段：同样上升快、下落慢；峰值帽慢慢往下爬
            for (int i = 0; i < Bands8; i++)
            {
                float target = raw8[i];
                float cur = Level8[i];
                Level8[i] = cur + (target - cur) * (target > cur ? up : down);
                if (Level8[i] > Peak8[i]) Peak8[i] = Level8[i];
                else Peak8[i] = Math.Max(Level8[i], Peak8[i] - (float)(dt * 0.42));
            }

            // 音色量：Warmth/Brightness 慢一些（听感是"整体音色"），Sharpness 要跟得上攻击
            float tw = (float)(1 - Math.Exp(-dt * 9));
            Warmth += (w - Warmth) * tw;
            Brightness += (br - Brightness) * tw;
            float tsu = (float)(1 - Math.Exp(-dt * 30));
            float tsd = (float)(1 - Math.Exp(-dt * 7));
            Sharpness += (sh - Sharpness) * (sh > Sharpness ? tsu : tsd);

            BeatHit = beat;
            if (beat)
            {
                _beatEnv = 1.0;
                if (_lastBeatAt >= 0)
                {
                    double iv = _clock - _lastBeatAt;
                    if (iv > 0.25 && iv < 2.5)
                    {
                        _beatIv[_beatIvN % _beatIv.Length] = iv;
                        _beatIvN++;
                    }
                }
                _lastBeatAt = _clock;
                if (_beatIvN >= 3)
                {
                    int n = Math.Min(_beatIv.Length, _beatIvN);
                    double[] arr = new double[n];
                    Array.Copy(_beatIv, arr, n);
                    Array.Sort(arr);
                    double bpm = 60.0 / arr[n / 2];
                    // 规整到 70~180 的常用区间，避免倍频/半频跳变
                    while (bpm < 70) bpm *= 2;
                    while (bpm > 180) bpm /= 2;
                    if (bpm > 60 && bpm < 200) Bpm += (float)(bpm - Bpm) * 0.2f;
                }
            }
            _beatEnv *= Math.Exp(-dt * 6.2);
            Beat = (float)Clamp01(_beatEnv);
        }

        private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        public void Dispose()
        {
            _running = false;
            try { if (_wasapi != null) _wasapi.Dispose(); } catch { }
            _wasapi = null;
        }
    }
}
