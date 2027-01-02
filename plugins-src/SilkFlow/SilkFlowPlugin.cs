// SilkFlow —— 「流光」可视化插件：整屏真丝缎面质地 + 随节奏与鼓点扩散的绸面波纹。
// 纯 C# 5 / .NET Framework 4.x 兼容；仅使用宿主公开插件接口，不触碰宿主内部状态。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.SilkFlow
{
    [MVPlugin("silk-flow-plugin", "流光", Version = "1.2", Author = "MVPlayer",
        Description = "真丝绸缎播放界面：经纬织纹与各向异性流光，扫光与褶皱漂移速度随歌曲 BPM 动态变化，绸面波纹随鼓点与频谱起伏；点击起涟漪、拖动拨绸、滚轮调褶皱密度、双击复位。全版本宿主兼容：旧版自动在舞台区域渲染，新版自动整窗满铺。")]
    public sealed partial class SilkFlowPlugin : MVPluginBase
    {
        private const string ModeId = "silk-flow";

        private static readonly string[] ModeIds = { ModeId };
        private static readonly string[] ModeNames = { "流光" };
        private static readonly string[] ModeHints =
        {
            "流光：整屏丝绸质地，绸面波纹随鼓点与频谱起伏；点击泛起涟漪，按住拖动拨动绸面，滚轮调节褶皱密度，双击复位"
        };

        public override string[] VizIds { get { return ModeIds; } }
        public override string[] VizNames { get { return ModeNames; } }
        public override string[] VizHints { get { return ModeHints; } }

        /// <summary>
        /// 向宿主声明：流光希望铺满整个窗口（含液态玻璃顶栏与悬浮播放胶囊背后），原生物理像素 1:1 渲染不拉伸。
        /// 注意：故意写成普通公开属性（不是 override），这样按旧版宿主插件 API 编译时也能正常加载——
        /// 旧宿主不认识这个属性会忽略它，只在舞台区域渲染；新版宿主通过反射识别并开启满铺通道。
        /// </summary>
        public new bool VizFullBleed { get { return true; } }

        /// <summary>新版宿主 VizFrame.UiScale 字段（旧宿主没有，反射读取避免 MissingFieldException）。</summary>
        private static readonly System.Reflection.FieldInfo UiScaleField =
            typeof(VizFrame).GetField("UiScale", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        private bool _fullBleedActive;

        // ---------------- 波形与纹理 LUT ----------------
        private const int SinSize = 16384;
        private const int SinMask = 16383;
        private const int SinQuarter = 4096;
        private const float P2I = (float)(16384.0 / (2.0 * Math.PI)); // 弧度 -> 相位表索引
        private static readonly float[] SinL = new float[SinSize + SinQuarter];
        private static readonly float[] SpecBroad = new float[1025];  // 宽幅珠光层 pow 6
        private static readonly float[] SpecSoft = new float[1025];   // 中层柔光 pow 14
        private static readonly float[] SpecMid = new float[1025];    // 主高光带 pow 40
        private static readonly float[] SpecGlint = new float[1025];  // 亮芯丝光 pow 180
        private static readonly float[] SpecRim = new float[1025];    // 副光幻彩层 pow 34
        private static readonly float[] DiffLut = new float[1025];    // 包裹漫反射曲线
        private static readonly int[] ToneLut = new int[16384];       // ACES 色调映射 + sRGB 伽马（输入 0..8）
        private static readonly float[] Bayer4 =
        {
            -0.375f,  0.125f, -0.3125f, 0.1875f,
             0.375f, -0.125f,  0.4375f, -0.0625f,
            -0.3125f, 0.1875f, -0.375f,  0.125f,
             0.4375f, -0.0625f, 0.375f, -0.125f
        };

        private static bool _lutsReady;

        // ---------------- 音频平滑与节拍 ----------------
        private readonly float[] _bands = new float[8];
        private float _bassSlow, _bassFast, _midSm, _treSm, _energySm, _beatEnv;
        private float _lastBeatVal, _lastBassVal, _lastBeatTriggerAt = -10f;
        private float _lastTime = -1f;
        private int _beatCount;

        // ---------------- 涟漪池 ----------------
        private sealed class Ripple
        {
            public bool Active;
            public float Cx, Cy;      // 归一化屏幕坐标 0..1
            public float Born;
            public float Age;
            public float Life;
            public float Strength;
            public float Freq;        // 每单位（屏高）的波数（周期数）
            public float Speed;       // 波前传播速度（屏高/秒）
            public bool IsUser;       // 是否来自点击/拖动交互
        }

        private const int RipplePoolSize = 16;
        private readonly Ripple[] _ripples = new Ripple[RipplePoolSize];
        private int _rippleSeq;

        // ---------------- 指针交互与参数 ----------------
        private bool _dragging;
        private float _lastPtrX, _lastPtrY;
        private float _lastDragRippleAt = -10f;
        private float _dragAccumDist;
        private float _foldScale = 1f, _foldScaleTarget = 1f; // 褶皱密度倍率
        private float _hudUntil = -10f;
        private string _hudText = "";

        // ---------------- 绸缎调色板（HSL 缓动 -> 每帧转线性 RGB） ----------------
        private Image _paletteCoverRef;
        private int _paletteTintKey;
        private float _curHue = 192f, _curSat = 0.72f;
        private float _tgtHue = 192f, _tgtSat = 0.72f;
        private float _curBodyL = 0.21f, _tgtBodyL = 0.21f;

        // 当前帧计算出的线性颜色（0..1 浮点线性光）
        private float _deepR, _deepG, _deepB;
        private float _bodyR, _bodyG, _bodyB;
        private float _altR, _altG, _altB;
        private float _sheenR, _sheenG, _sheenB;
        private float _glintR, _glintG, _glintB;
        private float _l2R, _l2G, _l2B;
        private float _sssR, _sssG, _sssB;
        private float _bounceR, _bounceG, _bounceB;
        private float _beatPhase, _lastDt = 1f / 30f, _uis = 1f, _lastUiScale = 1f;
        // 流光相位：以 120 BPM = 1.0 倍速累加，实际扫光/褶皱漂移速度随歌曲 BPM 快慢动态变化
        private float _flowPhase;
        private float _flowRate = 1f;
        private float _modeEnteredTime = -1f;

        // ---------------- 字体与画笔缓存 ----------------
        private readonly Dictionary<string, Font> _fonts = new Dictionary<string, Font>();
        private readonly Dictionary<string, string> _fitCache = new Dictionary<string, string>();
        private StringFormat _sfLeft, _sfCenter;
        private Bitmap _coverThumb;
        private Image _coverThumbSrc;
        private int _coverThumbSize;
        private LinearGradientBrush _karaokeBrush;
        private string _karaokeBrushKey = "";

        private StringFormat SFLeft
        {
            get
            {
                if (_sfLeft == null)
                {
                    _sfLeft = new StringFormat(StringFormat.GenericTypographic);
                    _sfLeft.Alignment = StringAlignment.Near;
                    _sfLeft.LineAlignment = StringAlignment.Near;
                    _sfLeft.FormatFlags |= StringFormatFlags.NoWrap;
                    _sfLeft.Trimming = StringTrimming.None;
                }
                return _sfLeft;
            }
        }

        private StringFormat SFCenter
        {
            get
            {
                if (_sfCenter == null)
                {
                    _sfCenter = new StringFormat(StringFormat.GenericTypographic);
                    _sfCenter.Alignment = StringAlignment.Center;
                    _sfCenter.LineAlignment = StringAlignment.Near;
                    _sfCenter.FormatFlags |= StringFormatFlags.NoWrap;
                    _sfCenter.Trimming = StringTrimming.None;
                }
                return _sfCenter;
            }
        }

        public override void Load(IPluginHost host)
        {
            base.Load(host);
            EnsureStaticLuts();
            for (int i = 0; i < RipplePoolSize; i++)
                if (_ripples[i] == null) _ripples[i] = new Ripple();
            try { if (Host != null) Host.Log("[silk-flow] 流光插件已加载"); } catch { }
        }

        public override void Unload()
        {
            foreach (KeyValuePair<string, Font> kv in _fonts)
            {
                try { kv.Value.Dispose(); } catch { }
            }
            _fonts.Clear();
            _fitCache.Clear();
            if (_sfLeft != null) { try { _sfLeft.Dispose(); } catch { } _sfLeft = null; }
            if (_sfCenter != null) { try { _sfCenter.Dispose(); } catch { } _sfCenter = null; }
            if (_coverThumb != null) { try { _coverThumb.Dispose(); } catch { } _coverThumb = null; }
            _coverThumbSrc = null;
            if (_karaokeBrush != null) { try { _karaokeBrush.Dispose(); } catch { } _karaokeBrush = null; }
            _karaokeBrushKey = "";
            DisposeBrushCache();
            DisposeSilkBuffers();
            ResetLyricState();
        }

        private readonly Dictionary<int, SolidBrush> _brushCache = new Dictionary<int, SolidBrush>();

        private SolidBrush BrushFor(Color c) { return BrushFor(c.ToArgb()); }

        private SolidBrush BrushFor(int argb)
        {
            SolidBrush b;
            if (_brushCache.TryGetValue(argb, out b)) return b;
            if (_brushCache.Count > 900) DisposeBrushCache();
            b = new SolidBrush(Color.FromArgb(argb));
            _brushCache[argb] = b;
            return b;
        }

        private void DisposeBrushCache()
        {
            foreach (KeyValuePair<int, SolidBrush> kv in _brushCache)
            {
                try { kv.Value.Dispose(); } catch { }
            }
            _brushCache.Clear();
        }

        private static void EnsureStaticLuts()
        {
            if (_lutsReady) return;

            for (int i = 0; i < SinL.Length; i++)
                SinL[i] = (float)Math.Sin(i * (2.0 * Math.PI / SinSize));

            for (int i = 0; i <= 1024; i++)
            {
                double x = i / 1024.0;
                SpecBroad[i] = (float)Math.Pow(x, 6.0);
                SpecSoft[i] = (float)Math.Pow(x, 18.0);
                SpecMid[i] = (float)Math.Pow(x, 62.0);
                SpecGlint[i] = (float)Math.Pow(x, 260.0);
                SpecRim[i] = (float)Math.Pow(x, 48.0);
                DiffLut[i] = (float)Math.Pow(x, 1.95);
            }

            for (int i = 0; i < ToneLut.Length; i++)
            {
                double x = i / 2048.0; // 0..8 线性光
                // 暗部与中间调忠实还原线性调色板（不用 ACES 陡脚压黑深宝石色），仅对 >0.85 的高光做柔和肩部滚降
                double y = x;
                if (x > 0.85)
                {
                    double over = x - 0.85;
                    y = 0.85 + 0.15 * (1.0 - Math.Exp(-over / 0.15));
                }
                if (y > 1.0) y = 1.0;
                double srgb = y <= 0.0031308 ? 12.92 * y : 1.055 * Math.Pow(y, 1.0 / 2.4) - 0.055;
                int b = (int)(srgb * 255.0 + 0.5);
                if (b < 0) b = 0; else if (b > 255) b = 255;
                ToneLut[i] = b;
            }

            _lutsReady = true;
        }

        // ---------------- 主绘制入口 ----------------

        public override void VizPaint(string id, Graphics g, int w, int h, VizFrame frame)
        {
            if (g == null || frame == null || w < 16 || h < 16) return;
            try
            {
                EnsureStaticLuts();

                float dt = _lastTime < 0f ? 1f / 30f : frame.Time - _lastTime;
                if (dt <= 0f || dt > 0.2f) dt = 1f / 30f;
                _lastTime = frame.Time;
                _lastDt = dt;
                float rawUiScale = 0f;
                try
                {
                    if (UiScaleField != null)
                    {
                        object sv = UiScaleField.GetValue(frame);
                        if (sv is float) rawUiScale = (float)sv;
                    }
                }
                catch { rawUiScale = 0f; }
                _fullBleedActive = rawUiScale > 0.05f;
                _uis = _fullBleedActive ? Clamp(rawUiScale, 0.5f, 3f) : 1f;
                _lastUiScale = _uis;
                _lastViewW = w;
                _lastViewH = h;
                if (_modeEnteredTime < 0f) _modeEnteredTime = frame.Time;

                StepAudio(frame, dt);
                StepPalette(frame, dt);
                UpdateLyrics(frame);

                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.None;
                g.CompositingQuality = CompositingQuality.HighSpeed;

                RenderSilk(g, w, h, frame, dt);
                long tUi0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (DbgMode != 1)
                {
                    g.CompositingMode = CompositingMode.SourceOver;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.None;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    PaintSilkUi(g, w, h, frame);
                }
                ProfMs[4] = (System.Diagnostics.Stopwatch.GetTimestamp() - tUi0) * (1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
            catch (Exception ex)
            {
                try
                {
                    using (SolidBrush fb = new SolidBrush(Color.FromArgb(18, 24, 38)))
                        g.FillRectangle(fb, 0, 0, w, h);
                    LogOnce("[silk-flow] VizPaint 异常：" + ex.GetType().Name + " " + ex.Message);
                }
                catch { }
            }
        }

        private string _lastErrMsg = "";
        private void LogOnce(string msg)
        {
            if (msg == _lastErrMsg) return;
            _lastErrMsg = msg;
            try { if (Host != null) Host.Log(msg); } catch { }
        }

        private void StepAudio(VizFrame f, float dt)
        {
            for (int i = 0; i < 8; i++)
            {
                float target = f.Level8 != null && i < f.Level8.Length ? Clamp01(f.Level8[i]) : 0f;
                float k = Math.Min(1f, dt * (target > _bands[i] ? 17f : 6.2f));
                _bands[i] += (target - _bands[i]) * k;
            }
            float bass = Clamp01(f.Bass);
            float mid = Clamp01(f.Mid);
            float tre = Clamp01(f.Treble);
            float eng = Clamp01(f.Energy);
            _bassFast += (bass - _bassFast) * Math.Min(1f, dt * 20f);
            _bassSlow += (bass - _bassSlow) * Math.Min(1f, dt * 3.2f);
            _midSm += (mid - _midSm) * Math.Min(1f, dt * 10f);
            _treSm += (tre - _treSm) * Math.Min(1f, dt * 12f);
            _energySm += (eng - _energySm) * Math.Min(1f, dt * 5f);

            float bpm = f.Bpm > 40f && f.Bpm < 240f ? f.Bpm : 120f;
            bool playing = true;
            try { if (Host != null) playing = Host.IsPlaying; } catch { }
            _beatPhase += dt * (playing ? (bpm / 60f) * (2f * (float)Math.PI) : 0.7f);
            if (_beatPhase > 6283.185f) _beatPhase -= 6283.185f;

            // 绸面扫光/褶皱漂移相位：120 BPM 基准为 1.0 倍速，随当前歌曲 BPM 加快或放慢；
            // 暂停时像呼吸一样慢下来，切歌 BPM 变化时平滑过渡避免速度突变。
            float flowTarget = playing ? Clamp(bpm / 120f, 0.55f, 1.9f) : 0.35f;
            _flowRate += (flowTarget - _flowRate) * Math.Min(1f, dt * 1.8f);
            _flowPhase += dt * _flowRate;
            if (_flowPhase > 6283.185f) _flowPhase -= 6283.185f;

            float beatNow = Clamp01(f.Beat);
            float minGap = 0.165f;
            if (f.Bpm > 45f && f.Bpm < 220f)
                minGap = Math.Max(0.15f, Math.Min(0.32f, 60f / f.Bpm * 0.42f));

            bool hit = (beatNow > 0.32f && beatNow > _lastBeatVal + 0.07f)
                || (beatNow > 0.60f && _lastBeatVal <= 0.60f)
                || (_bassFast - _bassSlow > 0.085f && bass > 0.16f && bass > _lastBassVal + 0.035f);
            if (hit && f.Time - _lastBeatTriggerAt >= minGap)
            {
                _lastBeatTriggerAt = f.Time;
                _beatEnv = 1f;
                SpawnBeatRipple(f.Time);
            }
            _beatEnv *= (float)Math.Exp(-dt * 5.2f);
            if (_beatEnv < 0.002f) _beatEnv = 0f;
            _lastBeatVal = beatNow;
            _lastBassVal = bass;
        }

        private void SpawnBeatRipple(float now)
        {
            _beatCount++;
            // 黄金角环绕布点 + 缓慢漂移：连续鼓点形成自然干涉的波纹场，而不是死板同心圆。
            float ang = _beatCount * 2.3999632f;
            float rad = 0.13f + 0.11f * (float)Math.Sin(now * 0.31f + _beatCount * 0.17f);
            float cx = 0.5f + (float)Math.Cos(ang) * rad * 1.25f;
            float cy = 0.48f + (float)Math.Sin(ang) * rad;
            float strength = 0.62f + 0.36f * _bassFast;
            SpawnRipple(cx, cy, strength, now, false, _beatCount % 4 == 1);
        }

        private void SpawnRipple(float cx, float cy, float strength, float now, bool isClick, bool accent)
        {
            int idx = -1;
            float oldest = float.MaxValue;
            for (int i = 0; i < RipplePoolSize; i++)
            {
                Ripple r = _ripples[i];
                if (r == null) continue;
                if (!r.Active) { idx = i; break; }
                if (r.Born < oldest) { oldest = r.Born; idx = i; }
            }
            if (idx < 0) return;
            Ripple nr = _ripples[idx];
            nr.Active = true;
            nr.Cx = Clamp01(cx);
            nr.Cy = Clamp01(cy);
            nr.Born = now;
            nr.Age = 0f;
            nr.IsUser = isClick;
            nr.Life = isClick ? 1.65f : (accent ? 1.5f : 1.25f);
            nr.Strength = strength * (accent ? 1.18f : 1f);
            _rippleSeq++;
            nr.Freq = isClick ? 7.6f : (5.1f + (_rippleSeq % 3) * 0.55f);
            nr.Speed = isClick ? 0.60f : (accent ? 0.56f : 0.50f);
        }

        // ---------------- 调色板 ----------------

        private void StepPalette(VizFrame f, float dt)
        {
            Image cov = f.Cover;
            int tintKey = f.Tint.ToArgb();
            if (!object.ReferenceEquals(cov, _paletteCoverRef) || (cov == null && tintKey != _paletteTintKey))
            {
                _paletteCoverRef = cov;
                _paletteTintKey = tintKey;
                float h, s, l;
                SampleCoverHsl(cov, f.Tint, out h, out s, out l);
                _tgtHue = h;
                _tgtSat = s;
                _tgtBodyL = l;
            }

            float k = Math.Min(1f, dt * 2.4f);
            _curHue = LerpHue(_curHue, _tgtHue, k);
            _curSat += (_tgtSat - _curSat) * k;
            _curBodyL += (_tgtBodyL - _curBodyL) * k;

            float t = _lastTime < 0f ? 0f : _lastTime;
            float sat = Clamp(_curSat, 0.72f, 0.95f);
            // 深宝石暗谷 + 艳丽染色缎身 + 邻近色双色绸幻彩副色 + 高饱和绸色流光层（真丝高光带饱和绸色而非灰白）
            Color cDeep = ColorFromHsl(_curHue - 7f, sat, 0.075f);
            Color cBody = ColorFromHsl(_curHue, sat * 0.98f, 0.255f);
            float altHue = _curHue + 34f + (float)Math.Sin(t * 0.21f) * 8f;
            Color cAlt = ColorFromHsl(altHue, sat * 0.90f, 0.46f);
            Color cSheen = ColorFromHsl(_curHue + 14f, Math.Min(0.90f, sat * 0.85f), 0.61f);
            // 亮芯珠光仍保留绸色饱和，杜绝变成金属银白高光
            Color cGlint = ColorFromHsl(_curHue + 22f, sat * 0.48f, 0.88f);
            Color cL2 = ColorFromHsl(_curHue + 42f, sat * 0.45f, 0.56f);
            Color cSss = ColorFromHsl(_curHue + 5f, Math.Min(1f, sat * 1.02f), 0.40f);
            Color cBounce = ColorFromHsl(_curHue + 14f, sat * 0.85f, 0.22f);

            ToLinear(cDeep, out _deepR, out _deepG, out _deepB);
            ToLinear(cBody, out _bodyR, out _bodyG, out _bodyB);
            ToLinear(cAlt, out _altR, out _altG, out _altB);
            ToLinear(cSheen, out _sheenR, out _sheenG, out _sheenB);
            ToLinear(cGlint, out _glintR, out _glintG, out _glintB);
            ToLinear(cL2, out _l2R, out _l2G, out _l2B);
            ToLinear(cSss, out _sssR, out _sssG, out _sssB);
            ToLinear(cBounce, out _bounceR, out _bounceG, out _bounceB);
        }

        private static void SampleCoverHsl(Image cover, Color tint, out float hue, out float sat, out float light)
        {
            // 默认以主题色（宿主已按封面取色）为主；封面存在时再融合封面高饱和像素色相。
            float th, ts, tl;
            RgbToHsl(tint, out th, out ts, out tl);

            if (cover == null)
            {
                hue = th;
                sat = Clamp(0.58f + ts * 0.35f, 0.56f, 0.86f);
                light = 0.20f;
                return;
            }

            double sumSin = 0, sumCos = 0, sumW = 0;
            try
            {
                using (Bitmap tiny = new Bitmap(24, 24, PixelFormat.Format32bppArgb))
                {
                    using (Graphics tg = Graphics.FromImage(tiny))
                    {
                        tg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        tg.DrawImage(cover, new Rectangle(0, 0, 24, 24));
                    }
                    BitmapData bd = tiny.LockBits(new Rectangle(0, 0, 24, 24), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        int stride = bd.Stride;
                        IntPtr scan = bd.Scan0;
                        byte[] buf = new byte[stride * 24];
                        System.Runtime.InteropServices.Marshal.Copy(scan, buf, 0, buf.Length);
                        for (int y = 0; y < 24; y++)
                        {
                            int row = y * stride;
                            for (int x = 0; x < 24; x++)
                            {
                                int o = row + x * 4;
                                int b = buf[o], g = buf[o + 1], r = buf[o + 2];
                                float ph, ps, pl;
                                RgbToHsl(Color.FromArgb(r, g, b), out ph, out ps, out pl);
                                if (pl < 0.06f || pl > 0.90f) continue;
                                float w = ps * ps * (0.35f + pl) * (1.2f - Math.Abs(pl - 0.48f));
                                if (w < 0.01f) continue;
                                double rad = ph * (Math.PI / 180.0);
                                sumSin += Math.Sin(rad) * w;
                                sumCos += Math.Cos(rad) * w;
                                sumW += w;
                            }
                        }
                    }
                    finally { tiny.UnlockBits(bd); }
                }
            }
            catch { }

            if (sumW > 0.5)
            {
                double a = Math.Atan2(sumSin, sumCos) * (180.0 / Math.PI);
                if (a < 0) a += 360.0;
                // 封面色彩越鲜明越以封面色相为主；封面偏灰时才让主题色兜底
                float cw = Clamp01((float)(sumW / 65.0));
                hue = LerpHue((float)a, th, (1f - cw) * 0.45f);
                sat = Clamp(0.60f + Math.Max(ts, 0.45f) * 0.14f, 0.58f, 0.72f);
            }
            else
            {
                hue = th;
                sat = Clamp(0.56f + ts * 0.25f, 0.55f, 0.72f);
            }
            light = 0.25f;
        }

        // ---------------- 鼠标交互 ----------------

        /// <summary>顶栏液态玻璃区与底部播放胶囊区不拦截鼠标：保留窗口拖动、双击最大化与底部空白交互。</summary>
        private bool IsChromePoint(int x, int y)
        {
            // 只有整窗满铺时画布才含顶栏/底部胶囊；旧宿主舞台区域模式整块画布都可交互。
            if (!_fullBleedActive) return false;
            float uis = _lastUiScale > 0.2f ? _lastUiScale : 1f;
            return y < 62f * uis || y > _lastViewH - 110f * uis;
        }

        public override bool VizMouseDown(string id, int x, int y)
        {
            if (id != ModeId || IsChromePoint(x, y)) return false;
            _dragging = true;
            _lastPtrX = x;
            _lastPtrY = y;
            _dragAccumDist = 0f;
            float now = _lastTime < 0f ? 0f : _lastTime;
            float cx = _lastViewW > 0 ? x / (float)_lastViewW : 0.5f;
            float cy = _lastViewH > 0 ? y / (float)_lastViewH : 0.5f;
            SpawnRipple(cx, cy, 1.28f, now, true, true);
            return true;
        }

        public override bool VizMouseMove(string id, int x, int y)
        {
            if (id != ModeId || !_dragging) return false;
            float dx = x - _lastPtrX, dy = y - _lastPtrY;
            _dragAccumDist += (float)Math.Sqrt(dx * dx + dy * dy);
            _lastPtrX = x;
            _lastPtrY = y;
            float now = _lastTime < 0f ? 0f : _lastTime;
            float thresh = 28f * (_lastUiScale > 0.2f ? _lastUiScale : 1f);
            if (_dragAccumDist > thresh && now - _lastDragRippleAt > 0.055f)
            {
                _dragAccumDist = 0f;
                _lastDragRippleAt = now;
                float cx = _lastViewW > 0 ? x / (float)_lastViewW : 0.5f;
                float cy = _lastViewH > 0 ? y / (float)_lastViewH : 0.5f;
                SpawnRipple(cx, cy, 0.72f, now, true, false);
            }
            return true;
        }

        public override bool VizMouseUp(string id, int x, int y)
        {
            if (id != ModeId) return false;
            bool was = _dragging;
            _dragging = false;
            if (was)
            {
                float now = _lastTime < 0f ? 0f : _lastTime;
                float cx = _lastViewW > 0 ? x / (float)_lastViewW : 0.5f;
                float cy = _lastViewH > 0 ? y / (float)_lastViewH : 0.5f;
                SpawnRipple(cx, cy, 0.82f, now, true, false);
            }
            return was;
        }

        public override bool VizMouseWheel(string id, int x, int y, int delta)
        {
            if (id != ModeId || IsChromePoint(x, y)) return false;
            float factor = (float)Math.Pow(1.12f, delta / 120f);
            _foldScaleTarget = Clamp(_foldScaleTarget * factor, 0.62f, 1.72f);
            _hudText = "褶皱密度  " + ((int)Math.Round(_foldScaleTarget * 100f)) + "%";
            _hudUntil = (_lastTime < 0f ? 0f : _lastTime) + 1.05f;
            return true;
        }

        public override bool VizMouseDoubleClick(string id, int x, int y)
        {
            if (id != ModeId || IsChromePoint(x, y)) return false;
            _dragging = false;
            _foldScaleTarget = 1f;
            _hudText = "已复位褶皱密度";
            _hudUntil = (_lastTime < 0f ? 0f : _lastTime) + 1.05f;
            float now = _lastTime < 0f ? 0f : _lastTime;
            float cx = _lastViewW > 0 ? x / (float)_lastViewW : 0.5f;
            float cy = _lastViewH > 0 ? y / (float)_lastViewH : 0.5f;
            SpawnRipple(cx, cy, 1.15f, now, true, true);
            SpawnRipple(cx, cy, 0.85f, now + 0.12f, true, false);
            return true;
        }

        private int _lastViewW = 1180, _lastViewH = 600;

        // ---------------- 工具函数 ----------------

        private static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }
        private static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }
        private static float Lerp(float a, float b, float t) { return a + (b - a) * t; }

        private static float LerpHue(float a, float b, float t)
        {
            float d = b - a;
            while (d > 180f) d -= 360f;
            while (d < -180f) d += 360f;
            float r = a + d * t;
            r %= 360f;
            if (r < 0f) r += 360f;
            return r;
        }

        private static void RgbToHsl(Color c, out float h, out float s, out float l)
        {
            float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
            float max = Math.Max(r, Math.Max(g, b));
            float min = Math.Min(r, Math.Min(g, b));
            l = (max + min) * 0.5f;
            float d = max - min;
            if (d < 0.00001f)
            {
                h = 0f; s = 0f;
                return;
            }
            s = l > 0.5f ? d / (2f - max - min) : d / (max + min);
            float hr;
            if (max == r) hr = (g - b) / d + (g < b ? 6f : 0f);
            else if (max == g) hr = (b - r) / d + 2f;
            else hr = (r - g) / d + 4f;
            h = hr * 60f;
        }

        private static Color ColorFromHsl(float h, float s, float l)
        {
            h = h % 360f;
            if (h < 0f) h += 360f;
            s = Clamp01(s);
            l = Clamp(l, 0.01f, 0.97f);
            if (s < 0.0001f)
            {
                int gray = (int)(l * 255f + 0.5f);
                return Color.FromArgb(gray, gray, gray);
            }
            float q = l < 0.5f ? l * (1f + s) : l + s - l * s;
            float p = 2f * l - q;
            float hk = h / 360f;
            float r = HueToChannel(p, q, hk + 1f / 3f);
            float g = HueToChannel(p, q, hk);
            float b = HueToChannel(p, q, hk - 1f / 3f);
            return Color.FromArgb(
                (int)(Clamp01(r) * 255f + 0.5f),
                (int)(Clamp01(g) * 255f + 0.5f),
                (int)(Clamp01(b) * 255f + 0.5f));
        }

        private static float HueToChannel(float p, float q, float t)
        {
            if (t < 0f) t += 1f;
            if (t > 1f) t -= 1f;
            if (t < 1f / 6f) return p + (q - p) * 6f * t;
            if (t < 1f / 2f) return q;
            if (t < 2f / 3f) return p + (q - p) * (2f / 3f - t) * 6f;
            return p;
        }

        private static void ToLinear(Color c, out float r, out float g, out float b)
        {
            r = (float)Math.Pow(c.R / 255.0, 2.2);
            g = (float)Math.Pow(c.G / 255.0, 2.2);
            b = (float)Math.Pow(c.B / 255.0, 2.2);
        }
    }
}
