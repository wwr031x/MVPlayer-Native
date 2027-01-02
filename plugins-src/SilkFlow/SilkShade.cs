// SilkShade —— 流光（第 7.5 代）：垂坠真丝长褶 + 幻彩珠光缎面 + 原生丝线微纹 + 鼓点/触控物理波纹。
// 双核弱本架构：
// 1) 内部光学场按约 13.5 万像素预算求解物理光学（折面法线 + 包裹漫反射 + 缎面宽瓣高光 + 柔亮折脊 + 幻彩肩光 + 褶皱微环境光遮蔽 + 波纹斜率），
//    常驻专属工作线程与主线程双核分半并行，行首预插值域扭曲消除内层双线性权重计算。
// 2) 上采样到原生物理像素采用 unsafe 纯整数双线性 + 沿褶线弯曲对齐的 1:1 丝线纤维微纹，零浮点除法与零三角函数。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.SilkFlow
{
    public sealed partial class SilkFlowPlugin
    {
        private Bitmap _screenBmp;
        private int _silkW = -1, _silkH = -1;
        private int[] _px;
        public readonly double[] ProfMs = new double[8];
        public static int DbgMode = 0;

        private const int InternalPixelBudget = 105000;
        private int _sw, _sh;
        private int[] _ipx;
        private int[] _hBuf;
        private float[] _rowWarpBuf;

        private const int CW = 96, CH = 64;
        private float[] _warpA, _warpB, _envAmp;
        private int[] _warpAInt;
        private int[] _wIx0, _mwy0;
        private float[] _wfxA, _wfyA;

        private float[] _colPh0, _colPhB, _colPhC;
        private int[] _colFilInt, _uIx0, _uFx, _colWpX;
        private float _k0y, _kBy, _kCy;
        private float _geoT;
        private float _h1x, _h1y, _h1z, _h2x, _h2y, _h2z, _l1x, _l1y, _l1z;
        private float _stepXf, _stepYf;
        private int _passKind;

        private static readonly int[] BayerInt16 = new int[]
        {
            0, 2, 0, 2,
            3, 1, 3, 1,
            0, 2, 0, 2,
            3, 1, 3, 1
        };

        private Thread _wThread;
        private AutoResetEvent _evWork;
        private ManualResetEvent _evDone;
        private volatile bool _wQuit;

        private struct RipTask
        {
            public float Cx, Cy, Outer, Outer2, Inner2, InvW, SlopeScale;
        }
        private readonly RipTask[] _ripTasks = new RipTask[6];
        private int _ripCount;
        private readonly float[] _ripDy0 = new float[6];
        private readonly float[] _ripDy1 = new float[6];

        // ---------------- 静态 LUT（全部 L1 常驻） ----------------
        private const int FoldN = 4096;
        private static readonly float[] FoldD = new float[FoldN];
        private static readonly float[] KajAniso = new float[1025];
        private static readonly float[] SlBroad = new float[1025];    // 宽缎光瓣 pow 11
        private static readonly float[] SlSharp = new float[1025];    // 柔亮折脊光 pow 38
        private static readonly float[] SlShoulder = new float[1025]; // 幻彩肩光 pow 4.5
        private static readonly float[] SlDiff = new float[1025];     // 包裹漫反射 u^1.45
        private static readonly float[] InvSqrtLut = new float[2049]; // s2 in [0,8]
        private static readonly int[] FilIntLut = new int[1024];      // 丝线纤维波形 [-100..100]
        private static readonly int[] ToneByte = new int[4097];       // linear [0,2.5] -> sRGB byte
        private static readonly float[] RipD = new float[1025];
        private static bool _shadeLutsReady;

        private static void EnsureShadeLuts()
        {
            if (_shadeLutsReady) return;

            double maxD = 0.0001;
            double[] dh = new double[FoldN];
            for (int i = 0; i < FoldN; i++)
            {
                double p = i * (2.0 * Math.PI / FoldN);
                double s1 = Math.Sin(p), c1 = Math.Cos(p);
                dh[i] = Math.Cos(p + 0.32 * s1) * (1.0 + 0.32 * c1) + 0.20 * Math.Cos(2.0 * p + 0.5);
                if (Math.Abs(dh[i]) > maxD) maxD = Math.Abs(dh[i]);
            }
            for (int i = 0; i < FoldN; i++) FoldD[i] = (float)(dh[i] / maxD);

            for (int i = 0; i <= 1024; i++)
            {
                double th1 = i / 512.0 - 1.0;
                double s = Math.Sqrt(Math.Max(0.0, 1.0 - th1 * th1));
                KajAniso[i] = (float)Math.Pow(s, 40.0);

                double u = i / 1024.0;
                SlBroad[i] = (float)Math.Pow(u, 11.0);
                SlSharp[i] = (float)Math.Pow(u, 24.0);
                SlShoulder[i] = (float)Math.Pow(u, 4.5);
                SlDiff[i] = (float)Math.Pow(u, 1.45);
            }

            for (int i = 0; i <= 2048; i++)
            {
                double s2 = i * (8.0 / 2048.0);
                InvSqrtLut[i] = (float)(1.0 / Math.Sqrt(1.0 + s2));
            }

            for (int i = 0; i < 1024; i++)
            {
                double p = i * (2.0 * Math.PI / 1024.0);
                FilIntLut[i] = (int)((0.80 * Math.Sin(p) + 0.20 * Math.Sin(2.0 * p + 0.6)) * 100.0);
            }

            double[] rh = new double[1025];
            for (int i = 0; i <= 1024; i++)
            {
                double q = i / 1024.0;
                double win = Math.Sin(Math.PI * q);
                rh[i] = win * win * Math.Cos(2.0 * Math.PI * 1.5 * q);
            }
            double maxRd = 0.0001;
            double[] rd = new double[1025];
            for (int i = 0; i <= 1024; i++)
            {
                int a = i > 0 ? i - 1 : 0, b = i < 1024 ? i + 1 : 1024;
                rd[i] = (rh[b] - rh[a]) / ((b - a) / 1024.0);
                if (Math.Abs(rd[i]) > maxRd) maxRd = Math.Abs(rd[i]);
            }
            for (int i = 0; i <= 1024; i++) RipD[i] = (float)(rd[i] / maxRd);

            for (int i = 0; i <= 4096; i++)
            {
                double x = i * (2.5 / 4096.0);
                double y = x;
                if (x > 0.80)
                {
                    double over = x - 0.80;
                    y = 0.80 + 0.20 * (1.0 - Math.Exp(-over / 0.25));
                }
                if (y > 1.0) y = 1.0;
                double srgb = y <= 0.0031308 ? 12.92 * y : 1.055 * Math.Pow(y, 1.0 / 2.4) - 0.055;
                int b = (int)(srgb * 255.0 + 0.5);
                ToneByte[i] = b < 0 ? 0 : (b > 255 ? 255 : b);
            }

            _shadeLutsReady = true;
        }

        // ---------------- 常驻工作线程 ----------------

        private void EnsureWorker()
        {
            if (_wThread != null) return;
            _wQuit = false;
            _evWork = new AutoResetEvent(false);
            _evDone = new ManualResetEvent(true);
            _wThread = new Thread(WorkerLoop);
            _wThread.IsBackground = true;
            _wThread.Name = "SilkFlow-Worker";
            _wThread.Priority = ThreadPriority.Normal;
            _wThread.Start();
        }

        private void StopWorker()
        {
            if (_wThread == null) return;
            _wQuit = true;
            try { _evWork.Set(); } catch { }
            try { _wThread.Join(1500); } catch { }
            _wThread = null;
            try { if (_evWork != null) _evWork.Dispose(); } catch { }
            try { if (_evDone != null) _evDone.Dispose(); } catch { }
            _evWork = null;
            _evDone = null;
        }

        private void WorkerLoop()
        {
            while (true)
            {
                try { _evWork.WaitOne(); } catch { break; }
                if (_wQuit) break;
                try
                {
                    if (_passKind == 0) ShadeInternalRows(_sh / 2, _sh, 1);
                    else if (_passKind == 1) HorizontalBlendRows(_sh / 2, _sh);
                    else VerticalSilkRows(_silkH / 2, _silkH);
                }
                catch { }
                try { _evDone.Set(); } catch { break; }
            }
        }

        private double RunPassMeasured()
        {
            double freq = System.Diagnostics.Stopwatch.Frequency / 1000.0;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _evDone.Reset();
            _evWork.Set();
            if (_passKind == 0) ShadeInternalRows(0, _sh / 2, 0);
            else if (_passKind == 1) HorizontalBlendRows(0, _sh / 2);
            else VerticalSilkRows(0, _silkH / 2);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            _evDone.WaitOne();
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            ProfMs[7] = (t2 - t1) / freq;
            return (t2 - t0) / freq;
        }

        // ---------------- 缓冲区 ----------------

        private void DisposeSilkBuffers()
        {
            StopWorker();
            if (_cardBmp != null) { try { _cardBmp.Dispose(); } catch { } _cardBmp = null; }
            if (_screenBmp != null) { try { _screenBmp.Dispose(); } catch { } _screenBmp = null; }
            _silkW = -1;
            _silkH = -1;
            _px = null;
            _ipx = null;
            _hBuf = null;
            _colPh0 = _colPhB = _colPhC = null;
            _uIx0 = null; _uFx = null; _colWpX = null; _colFilInt = null;
            _wIx0 = null; _mwy0 = null; _wfxA = null; _wfyA = null;
            _rowWarpBuf = null;
        }

        private void EnsureSilkBuffers(int w, int h)
        {
            if (_screenBmp != null && _silkW == w && _silkH == h && _px != null) return;
            if (_screenBmp != null) { try { _screenBmp.Dispose(); } catch { } _screenBmp = null; }
            _silkW = w;
            _silkH = h;
            _px = new int[w * h];
            _screenBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);

            double sc = Math.Min(0.6, Math.Sqrt(InternalPixelBudget / (double)(w * h)));
            int sw = Math.Max(32, (int)Math.Round(w * sc));
            int sh = Math.Max(32, (int)Math.Round(h * sc));
            _sw = sw;
            _sh = sh;
            _ipx = new int[sw * sh];
            _hBuf = new int[sh * w];
            _rowWarpBuf = new float[6 * sw];

            _warpA = new float[CW * CH];
            _warpB = new float[CW * CH];
            _envAmp = new float[CW * CH];
            _warpAInt = new int[CW * CH];

            _colPh0 = new float[sw];
            _colPhB = new float[sw];
            _colPhC = new float[sw];
            _wIx0 = new int[sw];
            _wfxA = new float[sw];
            _mwy0 = new int[sh];
            _wfyA = new float[sh];
            for (int x = 0; x < sw; x++)
            {
                float wx = (x / (float)Math.Max(1, sw - 1)) * (CW - 1);
                int ix = (int)wx;
                if (ix > CW - 2) ix = CW - 2;
                _wIx0[x] = ix;
                _wfxA[x] = wx - ix;
            }
            for (int y = 0; y < sh; y++)
            {
                float wy = (y / (float)Math.Max(1, sh - 1)) * (CH - 1);
                int iy = (int)wy;
                if (iy > CH - 2) iy = CH - 2;
                _mwy0[y] = iy * CW;
                _wfyA[y] = wy - iy;
            }

            _uIx0 = new int[w];
            _uFx = new int[w];
            _colWpX = new int[w];
            _colFilInt = new int[w];
            for (int x = 0; x < w; x++)
            {
                float gx = (x + 0.5f) * (sw / (float)w) - 0.5f;
                int ix = (int)gx;
                if (ix < 0) { ix = 0; gx = 0f; }
                else if (ix > sw - 2) { ix = sw - 2; gx = sw - 1; }
                int fx = (int)((gx - ix) * 256f);
                if (fx < 0) fx = 0; else if (fx > 256) fx = 256;
                _uIx0[x] = ix;
                _uFx[x] = fx;
                _colWpX[x] = (int)(x * (CW - 1.001f) / Math.Max(1, w - 1));
            }

            EnsureWorker();
        }

        // ---------------- 值噪声 ----------------

        private static float HashVal(int ix, int iy, int seed)
        {
            unchecked
            {
                uint h = (uint)(ix * 374761393 + iy * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFF) * (2f / 65535f) - 1f;
            }
        }

        private static float ValueNoise(float x, float y, int seed)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            float fx = x - ix, fy = y - iy;
            float ux = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
            float uy = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);
            float a = HashVal(ix, iy, seed);
            float b = HashVal(ix + 1, iy, seed);
            float c = HashVal(ix, iy + 1, seed);
            float d = HashVal(ix + 1, iy + 1, seed);
            float ab = a + (b - a) * ux;
            float cd = c + (d - c) * ux;
            return ab + (cd - ab) * uy;
        }

        private static float SinFast(float rad)
        {
            int i = (int)(rad * P2I) & SinMask;
            return SinL[i];
        }

        private static float CosFast(float rad)
        {
            return SinFast(rad + 1.5707963f);
        }

        private static void Norm3(ref float x, ref float y, ref float z)
        {
            float l = (float)Math.Sqrt(x * x + y * y + z * z);
            if (l > 1e-6f) { x /= l; y /= l; z /= l; }
        }

        // ---------------- 主入口 ----------------

        private void RenderSilk(Graphics g, int w, int h, VizFrame f, float dt)
        {
            EnsureShadeLuts();
            EnsureSilkBuffers(w, h);

            _foldScale += (_foldScaleTarget - _foldScale) * Math.Min(1f, dt * 9f);
            // 绸面流光的时间相位用 _flowPhase（已按歌曲 BPM 累积），不再用恒定流逝的 f.Time，
            // 这样扫过绸面的高光、褶皱漂移和暗纹流速会随 BPM 快慢动态变化。
            float t = _flowPhase;
            _geoT = t;

            float lx = -0.70f, ly = -0.33f, lz = 0.63f;
            Norm3(ref lx, ref ly, ref lz);
            _l1x = lx; _l1y = ly; _l1z = lz;
            float hx = lx, hy = ly, hz = lz + 1f;
            Norm3(ref hx, ref hy, ref hz);
            _h1x = hx; _h1y = hy; _h1z = hz;

            float l2x = 0.66f, l2y = 0.48f, l2z = 0.57f;
            Norm3(ref l2x, ref l2y, ref l2z);
            hx = l2x; hy = l2y; hz = l2z + 1f;
            Norm3(ref hx, ref hy, ref hz);
            _h2x = hx; _h2y = hy; _h2z = hz;

            float ang0 = 0.64f + 0.05f * SinFast(t * 0.08f);
            float n0x = -SinFast(ang0), n0y = CosFast(ang0);

            float freq0 = 3.45f * _foldScale;
            float k0x = freq0 * n0x, k0y = freq0 * n0y;

            float freqB = 1.95f * _foldScale;
            float kbX = freqB * (0.68f * n0x + 0.73f * n0y);
            float kbY = freqB * (0.68f * n0y - 0.73f * n0x);

            float freqC = 5.2f * _foldScale;
            float angC = ang0 - 0.42f;
            float kCx = freqC * (-SinFast(angC)), kCy = freqC * CosFast(angC);

            float invH = 1f / h;
            for (int x = 0; x < _sw; x++)
            {
                float u = x * invH;
                _colPh0[x] = u * k0x;
                _colPhB[x] = u * kbX;
                _colPhC[x] = u * kCx;
            }
            _k0y = k0y; _kBy = kbY; _kCy = kCy;

            // 丝线沿主折线方向延展（周期约 4.2 物理像素），相位步长预存入整数列数组
            _stepXf = n0x * 0.24f * 1024f;
            _stepYf = n0y * 0.24f * 1024f;
            for (int x = 0; x < w; x++) _colFilInt[x] = (int)(x * _stepXf);

            // 1) 粗域扭曲
            float wSpeed = t * 0.07f;
            float aspect = w / (float)h;
            for (int gy = 0; gy < CH; gy++)
            {
                float ny = gy / (float)(CH - 1);
                int ro = gy * CW;
                for (int gx = 0; gx < CW; gx++)
                {
                    float nx = gx / (float)(CW - 1) * aspect * 0.75f;
                    float wa = 0.80f * ValueNoise(nx * 1.35f - wSpeed, ny * 1.35f + wSpeed * 0.55f, 17)
                             + 0.30f * ValueNoise(nx * 2.8f + wSpeed * 0.6f, ny * 2.8f - wSpeed * 0.4f, 41);
                    float wb = 0.85f * ValueNoise(nx * 1.7f + 11.3f + wSpeed * 0.35f, ny * 1.7f - 3.7f, 131)
                             + 0.30f * ValueNoise(nx * 3.6f, ny * 3.6f + wSpeed * 0.6f, 197);
                    float e = ValueNoise(nx * 1.65f - 5.1f, ny * 1.65f + wSpeed * 0.3f, 251);
                    float ampM = 0.42f + 1.00f * Clamp01(e * 0.95f + 0.5f);
                    _warpA[ro + gx] = wa;
                    _warpAInt[ro + gx] = (int)(wa * 450f);
                    _warpB[ro + gx] = wb;
                    _envAmp[ro + gx] = ampM;
                }
            }

            PrepareRipTasks(dt);

            // 2) 内部光学场并行
            _passKind = 0;
            ProfMs[0] = RunPassMeasured();

            // 3) 原生物理像素上采样：横向插值（行数少、连续读） + 纵向插值与丝线微纹（纯整数顺序流）
            ProfMs[5] = 0;
            _passKind = 1;
            ProfMs[5] += RunPassMeasured();
            _passKind = 2;
            ProfMs[5] += RunPassMeasured();

            // 4) 写入屏幕位图 1:1 贴出
            long b0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BitmapData bd = _screenBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(_px, 0, bd.Scan0, w * h); }
            finally { _screenBmp.UnlockBits(bd); }

            var oldCm = g.CompositingMode;
            var oldT = g.Transform;
            try
            {
                g.ResetTransform();
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImageUnscaled(_screenBmp, 0, 0);
            }
            finally { g.CompositingMode = oldCm; g.Transform = oldT; }
            long b1 = System.Diagnostics.Stopwatch.GetTimestamp();

            ProfMs[6] = (b1 - b0) * (1000.0 / System.Diagnostics.Stopwatch.Frequency);
            ProfMs[2] = ProfMs[5] + ProfMs[6];
            ProfMs[3] = ProfMs[0] + ProfMs[2];
        }

        private void PrepareRipTasks(float dt2)
        {
            bool playing = true;
            try { if (Host != null) playing = Host.IsPlaying; } catch { }
            float ageScale = playing ? 1f : 3.6f;
            if (dt2 <= 0f || dt2 >= 0.2f) dt2 = 1f / 30f;

            int sw = _sw, sh = _sh;
            _ripCount = 0;
            for (int i = 0; i < RipplePoolSize; i++)
            {
                Ripple r = _ripples[i];
                if (r == null || !r.Active) continue;
                r.Age += dt2 * ageScale;
                if (r.Age >= r.Life) { r.Active = false; continue; }

                float u = r.Age / r.Life;
                float strengthCur = r.Strength * (1f - u) * (1f - u);
                if (strengthCur < 0.04f) continue;

                float front = r.Speed * r.Age * sh;
                if (front < 1.5f) continue;
                float widthPx = (r.IsUser ? 0.26f : 0.24f) * sh;
                float inner = front - widthPx;
                if (inner < 0f) inner = 0f;

                int slot = -1;
                float slopeCandidate = strengthCur * (r.IsUser ? 1.15f : 1.05f);
                if (_ripCount < 6) slot = _ripCount++;
                else
                {
                    int weakest = 0;
                    float minS = _ripTasks[0].SlopeScale;
                    for (int k = 1; k < 6; k++) if (_ripTasks[k].SlopeScale < minS) { minS = _ripTasks[k].SlopeScale; weakest = k; }
                    if (slopeCandidate > minS) slot = weakest;
                }
                if (slot < 0) continue;

                _ripTasks[slot].Cx = r.Cx * sw;
                _ripTasks[slot].Cy = r.Cy * sh;
                _ripTasks[slot].Outer = front;
                _ripTasks[slot].Outer2 = front * front;
                _ripTasks[slot].Inner2 = inner * inner;
                _ripTasks[slot].InvW = 1f / widthPx;
                _ripTasks[slot].SlopeScale = slopeCandidate;
            }
        }

        private unsafe void ShadeInternalRows(int yStart, int yEnd, int half)
        {
            int sw = _sw, sh = _sh;
            float invH = 1f / _silkH;
            float t = _geoT;

            float ang0 = 0.64f + 0.05f * SinFast(t * 0.08f);
            float n0x = -SinFast(ang0), n0y = CosFast(ang0);
            float k0y = _k0y, kBy = _kBy, kCy = _kCy;
            float h1x = _h1x, h1y = _h1y, h1z = _h1z;
            float h2x = _h2x, h2y = _h2y, h2z = _h2z;
            float l1x = _l1x, l1y = _l1y, l1z = _l1z;

            float beatPh = _beatPhase * (1f / (2f * (float)Math.PI));
            float s0Base = 0.80f + 0.24f * _bassFast + 0.20f * _beatEnv + 0.05f * _energySm;
            float sBAmp = 0.20f + 0.20f * _beatEnv + 0.08f * _bassFast;
            float drift = t * 0.045f;

            float lustK = 0.92f + 0.28f * _energySm + 0.42f * _beatEnv;
            float kB = 1.14f * lustK;
            float kG = 0.80f * lustK;
            float kS = 0.44f * lustK;
            float kK = 0.44f * lustK;
            float kRim = 0.40f * (0.90f + 0.30f * _treSm);

            float dR = _deepR, dG = _deepG, dB = _deepB;
            float bR = _bodyR, bG = _bodyG, bB = _bodyB;
            float aR = _altR, aG = _altG, aB = _altB;
            float shR = _sheenR, shG = _sheenG, shB = _sheenB;
            float gR = _glintR, gG = _glintG, gB = _glintB;
            float l2r = _l2R, l2g = _l2G, l2b = _l2B;
            float mixAltR = aR * 0.65f + l2r * 0.35f;
            float mixAltG = aG * 0.65f + l2g * 0.35f;
            float mixAltB = aB * 0.65f + l2b * 0.35f;

            int scratchBase = (half == 0 ? 0 : 3 * sw);
            float[] dyArr = half == 0 ? _ripDy0 : _ripDy1;
            int ripN = _ripCount;

            fixed (float* dyP = dyArr)
            fixed (int* ipx = _ipx)
            fixed (float* waG = _warpA)
            fixed (float* wbG = _warpB)
            fixed (float* enG = _envAmp)
            fixed (float* rwb = _rowWarpBuf)
            fixed (float* foldD = FoldD)
            fixed (float* kajLut = KajAniso)
            fixed (float* broadL = SlBroad)
            fixed (float* sharpL = SlSharp)
            fixed (float* shldrL = SlShoulder)
            fixed (float* diffL = SlDiff)
            fixed (float* invSqrt = InvSqrtLut)
            fixed (int* toneL = ToneByte)
            fixed (float* sinL = SinL)
            fixed (float* ripD = RipD)
            fixed (int* wIx0 = _wIx0)
            fixed (float* wfxA = _wfxA)
            fixed (int* mwy0 = _mwy0)
            fixed (float* wfyA = _wfyA)
            fixed (float* colPh0 = _colPh0)
            fixed (float* colPhB = _colPhB)
            fixed (float* colPhC = _colPhC)
            fixed (RipTask* rt = _ripTasks)
            {
                float* waRow = rwb + scratchBase;
                float* wbRow = waRow + sw;
                float* enRow = wbRow + sw;

                for (int y = yStart; y < yEnd; y++)
                {
                    int ro0 = mwy0[y];
                    int ro1 = ro0 + CW;
                    float wfy = wfyA[y], wfy1 = 1f - wfy;
                    for (int x = 0; x < sw; x++)
                    {
                        int ix = wIx0[x];
                        float fx = wfxA[x], fx1 = 1f - fx;
                        int p00 = ro0 + ix;
                        waRow[x] = (waG[p00] * fx1 + waG[p00 + 1] * fx) * wfy1 + (waG[p00 + CW] * fx1 + waG[p00 + CW + 1] * fx) * wfy;
                        wbRow[x] = (wbG[p00] * fx1 + wbG[p00 + 1] * fx) * wfy1 + (wbG[p00 + CW] * fx1 + wbG[p00 + CW + 1] * fx) * wfy;
                        enRow[x] = (enG[p00] * fx1 + enG[p00 + 1] * fx) * wfy1 + (enG[p00 + CW] * fx1 + enG[p00 + CW + 1] * fx) * wfy;
                    }

                    float v = y * invH;
                    float rPh0 = v * k0y + drift;
                    float rPhB = v * kBy - beatPh + t * 0.018f;
                    float rPhC = v * kCy - drift * 0.7f;

                    for (int j = 0; j < ripN; j++)
                    {
                        float dy = y - rt[j].Cy;
                        dyP[j] = dy * dy;
                    }

                    int* outP = ipx + y * sw;

                    for (int x = 0; x < sw; x++)
                    {
                        float wa = waRow[x];
                        float wb = wbRow[x];
                        float ampM = enRow[x];

                        float ph0 = rPh0 + colPh0[x] + wa * 0.44f;
                        float fD0 = foldD[((int)(ph0 * FoldN)) & (FoldN - 1)];

                        float phB = rPhB + colPhB[x] + wb * 0.38f;
                        float fDB = foldD[((int)(phB * FoldN)) & (FoldN - 1)];

                        float bunch = wb - 0.05f;
                        if (bunch < 0f) bunch = 0f;
                        float phC = rPhC + colPhC[x] + wa * 0.30f + wb * 0.25f;
                        float fDC = foldD[((int)(phC * FoldN)) & (FoldN - 1)];
                        float sC = bunch * bunch * 0.45f;

                        float s0 = s0Base * ampM;
                        float gx = fD0 * s0 * n0x + fDB * sBAmp * 0.84f + fDC * sC * 0.9f;
                        float gy = fD0 * s0 * n0y + fDB * sBAmp * 0.54f + fDC * sC * 0.2f;

                        for (int j = 0; j < ripN; j++)
                        {
                            float dx = x - rt[j].Cx;
                            float r2 = dx * dx + dyP[j];
                            if (r2 > rt[j].Outer2 || r2 < rt[j].Inner2) continue;
                            float r = (float)Math.Sqrt(r2);
                            float q = (rt[j].Outer - r) * rt[j].InvW;
                            float fq = q * 1024f;
                            int qi = (int)fq;
                            if (qi < 0) qi = 0; else if (qi > 1023) qi = 1023;
                            float ff = fq - qi;
                            float ds = ripD[qi] + (ripD[qi + 1] - ripD[qi]) * ff;
                            float dsR = ds * rt[j].SlopeScale * (70f / (r + 26f)) * 0.9f * rt[j].InvW;
                            gx += dsR * dx;
                            gy += dsR * (y - rt[j].Cy);
                        }

                        int isIdx = (int)((gx * gx + gy * gy) * 256f);
                        if (isIdx > 2047) isIdx = 2047;
                        float invLen = invSqrt[isIdx];
                        float nx = -gx * invLen, ny = -gy * invLen, nz = invLen;

                        float angT = ang0 + wa * 0.28f + wb * 0.16f;
                        int ta = (int)(angT * P2I) & SinMask;
                        float tx = sinL[(ta + SinQuarter) & SinMask];
                        float ty = sinL[ta];
                        float tdn = tx * nx + ty * ny;
                        float th1 = (tx * h1x + ty * h1y - tdn * h1z) * 0.86f;
                        int iK = (int)((th1 + 1f) * 512f);
                        if (iK < 0) iK = 0; else if (iK > 1024) iK = 1024;

                        float ao = 0.90f + 0.13f * fD0;
                        if (ao < 0.52f) ao = 0.52f; else if (ao > 1.14f) ao = 1.14f;

                        float ndl1 = nx * l1x + ny * l1y + nz * l1z;
                        float diffW = (ndl1 + 0.30f) * 0.7692f;
                        if (diffW < 0f) diffW = 0f; else if (diffW > 1f) diffW = 1f;
                        float diffC = diffL[(int)(diffW * 1024f)];

                        float ndh1 = nx * h1x + ny * h1y + nz * h1z;
                        int nhi = (int)(ndh1 * 1024f);
                        if (nhi < 0) nhi = 0; else if (nhi > 1024) nhi = 1024;

                        float ndh2 = nx * h2x + ny * h2y + nz * h2z;
                        if (ndh2 < 0f) ndh2 = 0f;
                        float n2 = ndh2 * ndh2, n4 = n2 * n2;
                        float rimSoft = n4 * n4 * n4; // ndh2^12 柔和背光

                        float aoS = 0.46f + 0.62f * ao;
                        float aK = broadL[nhi] * kB * aoS;
                        float rK = sharpL[nhi] * kG * aoS;
                        float kL = kajLut[iK] * kK * aoS;
                        float sK = (shldrL[nhi] * kS + rimSoft * kRim) * aoS;

                        float bodyK = (0.14f + 1.08f * diffC) * (0.44f + 0.66f * ao);
                        float deepK = 0.72f - 0.46f * diffC;

                        float sheenAll = aK + kL + sK;

                        float linR = dR * deepK + bR * bodyK + mixAltR * sK + shR * sheenAll + gR * rK;
                        float linG = dG * deepK + bG * bodyK + mixAltG * sK + shG * sheenAll + gG * rK;
                        float linB = dB * deepK + bB * bodyK + mixAltB * sK + shB * sheenAll + gB * rK;

                        int ri = (int)(linR * 1638.4f);
                        int gi = (int)(linG * 1638.4f);
                        int bi = (int)(linB * 1638.4f);
                        if (ri < 0) ri = 0; else if (ri > 4096) ri = 4096;
                        if (gi < 0) gi = 0; else if (gi > 4096) gi = 4096;
                        if (bi < 0) bi = 0; else if (bi > 4096) bi = 4096;

                        *outP++ = -16777216 | (toneL[ri] << 16) | (toneL[gi] << 8) | toneL[bi];
                    }
                }
            }
        }

        // 横向插值：只为 sh 条内部行各生成一条全宽行（约为全图 1/4 的计算量），写入连续行缓冲供纵向直接流式读取
        private unsafe void HorizontalBlendRows(int yStart, int yEnd)
        {
            int w = _silkW, sw = _sw;
            fixed (int* ipx = _ipx)
            fixed (int* hb = _hBuf)
            fixed (int* uIx0 = _uIx0)
            fixed (int* uFx = _uFx)
            {
                for (int iy = yStart; iy < yEnd; iy++)
                {
                    int* src = ipx + iy * sw;
                    int* dst = hb + iy * w;
                    int lastIx = -1;
                    int c0 = 0, c1 = 0;
                    for (int x = 0; x < w; x++)
                    {
                        int ix = uIx0[x];
                        if (ix != lastIx)
                        {
                            c0 = src[ix];
                            c1 = src[ix + 1];
                            lastIx = ix;
                        }
                        int fx = uFx[x];

                        int b0 = c0 & 255, b1 = c1 & 255;
                        int g0 = (c0 >> 8) & 255, g1 = (c1 >> 8) & 255;
                        int r0 = (c0 >> 16) & 255, r1 = (c1 >> 16) & 255;

                        int b = b0 + ((b1 - b0) * fx >> 8);
                        int g = g0 + ((g1 - g0) * fx >> 8);
                        int r = r0 + ((r1 - r0) * fx >> 8);
                        *dst++ = -16777216 | (r << 16) | (g << 8) | b;
                    }
                }
            }
        }

        // 纵向插值 + 1:1 丝线微纹：纯整数顺序指针流，无列索引跳转
        private unsafe void VerticalSilkRows(int yStart, int yEnd)
        {
            int w = _silkW, h = _silkH, sh = _sh;
            float scaleY = sh / (float)h;
            int flowInt = (int)(_geoT * 40f);
            float syf = _stepYf;

            fixed (int* hb = _hBuf)
            fixed (int* pxP = _px)
            fixed (int* wpArr = _colWpX)
            fixed (int* filCol = _colFilInt)
            fixed (int* wai = _warpAInt)
            fixed (int* filL = FilIntLut)
            fixed (int* bayer = BayerInt16)
            {
                for (int y = yStart; y < yEnd; y++)
                {
                    float gy = (y + 0.5f) * scaleY - 0.5f;
                    int iy = (int)gy;
                    if (iy < 0) { iy = 0; gy = 0f; }
                    else if (iy > sh - 2) { iy = sh - 2; gy = sh - 1; }
                    int fy = (int)((gy - iy) * 256f);
                    if (fy < 0) fy = 0; else if (fy > 256) fy = 256;

                    int* r0 = hb + iy * w;
                    int* r1 = r0 + w;

                    int rowCoarse = y * (CH - 1) / Math.Max(1, h - 1);
                    int rowBase = rowCoarse * CW;
                    int mRowInt = (int)(y * syf) + flowInt;
                    int brow = (y & 3) << 2;

                    int* outP = pxP + y * w;

                    for (int x = 0; x < w; x++)
                    {
                        int c0 = r0[x], c1 = r1[x];

                        int b0 = c0 & 255, b1 = c1 & 255;
                        int g0 = (c0 >> 8) & 255, g1 = (c1 >> 8) & 255;
                        int r0v = (c0 >> 16) & 255, r1v = (c1 >> 16) & 255;

                        int b = b0 + ((b1 - b0) * fy >> 8);
                        int g = g0 + ((g1 - g0) * fy >> 8);
                        int r = r0v + ((r1v - r0v) * fy >> 8);

                        int phase = filCol[x] + mRowInt + wai[rowBase + wpArr[x]];
                        int gr = filL[phase & 1023];
                        r += (r * gr) >> 10;
                        g += (g * gr) >> 10;
                        b += (b * gr) >> 10;

                        int d = bayer[(x & 3) + brow] - 1;
                        r += d; g += d; b += d;
                        if (r < 0) r = 0; else if (r > 255) r = 255;
                        if (g < 0) g = 0; else if (g > 255) g = 255;
                        if (b < 0) b = 0; else if (b > 255) b = 255;

                        *outP++ = -16777216 | (r << 16) | (g << 8) | b;
                    }
                }
            }
        }
    }
}
