using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    /// <summary>
    /// 背景可视化。全部画在一张离屏图层上，最后统一做一次 bloom 再贴到窗面，
    /// 这样辉光只作用在可视化上，不会把 UI 文字糊掉。
    /// </summary>
    internal sealed partial class MainForm
    {
        internal sealed class VizEngine : IDisposable
        {
            private sealed class Particle
            {
                public float NX, NY;      // 封面上的归一化坐标（-1..1）
                public float Z;           // 深度 0.35..1.25
                public float X, Y;        // 当前屏幕偏移（相对圆心，像素）
                public float VX, VY;
                public float Lum;         // 0..1
                public float Phase;
                public Color Tint;
            }

            private readonly MainForm _f;
            private readonly List<Particle> _parts = new List<Particle>();
            private Image _sampledFrom;
        private int _sampleN;
            private int _sampleW, _sampleH;

            private float _smoothEnergy, _smoothBass, _smoothTreble;
            private float _beatPulse;
            private float _smoothBpm;

            // 8 段频谱（0=低频 … 7=高频）：Spectrum.Level 是 64 段对数分箱，这里按下面的边界并段。
            private readonly float[] _bands = new float[8];
            private static readonly int[] BandLo = { 0, 4, 9, 15, 25, 39, 51, 59 };
            private static readonly int[] BandHi = { 4, 9, 14, 24, 38, 50, 58, 63 };
            private double _t;

            // 离屏图层
            private Bitmap _layer;
            // 丝绸可视化（8 段频谱驱动，自己管像素缓冲）
            private int _gdPrepN;
            // 静态帧缓存（未播放时直接复用，省掉每帧的粒子+bloom）
            private Bitmap _cache;
        private Image _fallbackCover;

        /// <summary>封面还没加载时的默认底图（原版 defaultColor 的紫→蓝渐变）。</summary>
        private Image DefaultCover()
        {
            if (_fallbackCover == null)
            {
                var b = new Bitmap(64, 64);
                using (var g = Graphics.FromImage(b))
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, 64, 64),
                           Color.FromArgb(92, 71, 184), Color.FromArgb(115, 199, 242), LinearGradientMode.Vertical))
                    g.FillRectangle(br, 0, 0, 64, 64);
                _fallbackCover = b;
            }
            return _fallbackCover;
        }

        private int _vizTick;
        // 慢模式自适应降频用（见 PaintBackground 里的 every）
        private bool _slowViz;
        private int _slowHits;
        private bool _firstFrame = true;
        private int _bloomSkip;
        // 只保留两套需要绘制的可视化（classic 模式不画可视化，只留底噪）

            private int _cacheW, _cacheH;
            private string _cachePreset;
        // 插件模式缓存帧的频谱指纹：频谱一变就重算，否则整帧缓存会把画面冻住
        private int _cacheCtx;
        private int _lastCtx;
            private object _cacheCover;
            public int _dbgHit, _dbgMiss;
            // 封面模糊光晕
            private Bitmap _glowBmp;
            private Image _glowSrc;
            private int _glowW, _glowH;

            // 预设改成属性：切换时立刻把静态帧缓存丢掉。
            // 原来是个公开字段，切预设后如果缓存条件正好命中（未播放时 canReuse 恒为 true），
            // 就会一直贴旧画面 —— 表现就是"切换模式没有变化"。
            private string _preset = "cover";
            public string Preset
            {
                get { return _preset; }
                set
                {
                    if (_preset == value) return;
                    _preset = value;
                    _cache = null;
                    _cachePreset = null;
                    _cacheCover = null;
                    InvalidatePluginViz(1.6f);
                    _pvDrag = false;
                }
            }

            public VizEngine(MainForm f) { _f = f; }

            // ================= 每帧状态 =================

            public void Tick(double dt)
            {
                if (dt > 0.12) dt = 0.12;
                _t += dt;
                float k = (float)Math.Min(1, dt * 8);
                var spec = _f.Spec;
                bool beatOn = _f.St == null || _f.St.BeatViz;
                if (spec != null)
                {
                    float sens = 1f;
                    _smoothEnergy += (spec.Energy - _smoothEnergy) * k * sens;
                    _smoothBass += (spec.Bass - _smoothBass) * k * 1.4f;
                    _smoothTreble += (spec.Treble - _smoothTreble) * k;
                    if (spec.BeatHit && beatOn) _beatPulse = 1;
                    _smoothBpm += (spec.Bpm - _smoothBpm) * k;

                    // 8 段频谱：把 64 段对数分箱按对数边界并成 8 段，喂给 VisBars 去还原
                    // 原版 uB0..uB4 + uKick 的六路独立驱动。平滑系数对齐原版 bands 的 0.72/0.28。
                    var lv = spec.Level;
                    if (lv != null && lv.Length >= 64)
                    {
                        float kb = (float)Math.Min(1, dt * 14);
                        for (int i = 0; i < 8; i++)
                        {
                            int lo = BandLo[i], hi = BandHi[i];
                            float sum = 0f;
                            for (int j = lo; j <= hi; j++) sum += lv[j];
                            float v = sum / (hi - lo + 1);
                            if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
                            _bands[i] += (v - _bands[i]) * kb;
                        }
                    }
                }
                _beatPulse *= (float)Math.Exp(-dt * 4.5);
                if (!beatOn) _beatPulse = 0f;

                if (Preset == "cover") UpdateParticles(dt);
            }

            private void EnsureLayer(int w, int h)
            {
                if (_layer == null || _layer.Width != w || _layer.Height != h)
                {
                    if (_layer != null) _layer.Dispose();
                    _layer = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                }
            }

            // ================= 入口 =================

            private int _themeVer = -1;

        /// <summary>主题换色后，预渲染的模糊底图 / 缓存层都要重建，否则新色和旧图叠在一起就是重影。</summary>
        private void EnsureThemeVersion()
        {
            int v = Theme.Version;
            if (v == _themeVer) return;
            _themeVer = v;
            if (_glowBmp != null) { _glowBmp.Dispose(); _glowBmp = null; }
            _glowSrc = null;
            if (_cache != null) { _cache.Dispose(); _cache = null; }
            if (_layer != null) { _layer.Dispose(); _layer = null; }
            InvalidatePluginViz(1.2f);
        }

        /// <summary>当前预设是不是某个插件提供的可视化模式。</summary>
        /// <summary>
        /// 插件可视化整屏绘制（播放页直接调用）。宿主内置背景不走这里。
        /// 背景：PaintBackground 对插件模式会提前 return（它自己负责整屏），
        /// 而 MainForm 的 case ViewMode.Now → PaintNow 在非 classic 预设下不画东西，
        /// 两边都不画就成了"播放页整块空白 / 一直停在上一次的画面"。
        /// </summary>
        public bool PaintPluginVizLayer(Graphics dst, Rectangle bounds)
        {
            string p = Preset;
            if (string.IsNullOrEmpty(p) || p == "classic") return false;
            if (MVPlayerNative.Core.PluginManager.FindByViz(p) == null) return false;
            _pvBounds = bounds;

            bool fullBleed = MVPlayerNative.Core.PluginManager.VizFullBleed(p);
            float uis = fullBleed && _f != null && _f.UiScale > 0.05f ? _f.UiScale : 1f;
            int lw = fullBleed ? Math.Max(16, (int)Math.Round(bounds.Width * uis)) : Math.Max(8, bounds.Width);
            int lh = fullBleed ? Math.Max(16, (int)Math.Round(bounds.Height * uis)) : Math.Max(8, bounds.Height);
            int px = fullBleed ? (int)Math.Round(bounds.X * uis) : bounds.X;
            int py = fullBleed ? (int)Math.Round(bounds.Y * uis) : bounds.Y;

            bool playing = _f.Engine != null &&
                (_f.Engine.State == MVPlayerNative.Player.PlayState.Playing ||
                 _f.Engine.State == MVPlayerNative.Player.PlayState.Opening);
            double posNow = _f.PositionSec;
            int lyricIdx = _f.LyricIndex;
            object nowRef = _f.Now;
            // 换歌、换句、拖动进度或歌词异步到达时，让暂停状态下的插件模式也持续重绘一小段，
            // 否则滚动/入场动画会被缓存冻在中间帧，看起来就是歌词不跟手/不同步。
            if (!object.ReferenceEquals(nowRef, _pvSongRef))
            {
                _pvSongRef = nowRef;
                _pvSongGen++;
                ExtendPluginSettle(1.6f);
            }
            if (lyricIdx != _pvLyricIdx || posNow < _pvPosSec - 0.35 || posNow > _pvPosSec + 0.35)
                ExtendPluginSettle(1.5f);
            _pvLyricIdx = lyricIdx;
            _pvPosSec = posNow;

            int ctx = 0;
            MVPlayerNative.Core.VizFrame fr = null;
            try
            {
                fr = BuildVizFrame(lw, lh, _f.Now);
                if (fr != null) ctx = (int)(fr.Energy * 24f) * 2 + (fr.Beat > 0.55f ? 1 : 0);
            }
            catch { }
            int sig = PluginVizSignature(p, lw, lh, ctx);
            _pvTick++;
            // MuseViz 优化后四模式单帧约 11~45ms：40ms 以内每帧直接更新最顺滑；
            // 只有更贵的场景才隔帧重算，避免把主线程交互完全拖死。
            int stride = _pvCostMs < 42 ? 1 : (_pvCostMs < 80 ? 2 : 4);
            bool strideSkip = playing && (_pvTick % stride) != 0;
            bool sameFrame = _pvHasCacheSig && _pvSig == sig;
            bool cached = _pvCache != null && _pvCache.Width == lw && _pvCache.Height == lh && _pvCachePreset == p;
            bool settling = _t < _pvSettleUntil;
            // 播放期沿用原来的隔帧节流；暂停/未播放时只有“画面内容完全没变、也没有动画在播”才复用缓存。
            bool canReuse = cached && (playing ? strideSkip : (!settling && sameFrame));
            if (canReuse)
            {
                BlitPluginCache(dst, _pvCache, px, py, fullBleed);
                return true;
            }

            // 直接画进缓存帧，成功后只做一次贴图；不再先从 _layer 拷到 _pvCache 再贴一次。
            if (_pvCache == null || _pvCache.Width != lw || _pvCache.Height != lh)
            {
                if (_pvCache != null) _pvCache.Dispose();
                _pvCache = new Bitmap(lw, lh, PixelFormat.Format32bppPArgb);
                _pvCachePreset = "";
                _pvHasCacheSig = false;
            }
            int t0 = Environment.TickCount;
            bool ok = false;
            _pvCachePreset = "";
            using (var lg = Graphics.FromImage(_pvCache))
            {
                Pen2.SetQuality(lg);
                lg.Clear(Theme.Bg);
                try { ok = MVPlayerNative.Core.PluginManager.PaintViz(p, lg, lw, lh, fr); }
                catch (Exception exm) { MVPlayerNative.Core.Log.Warn("[" + p + "] 模式失败：" + exm.Message); }
            }
            _pvCostMs += ((Environment.TickCount - t0) - _pvCostMs) * 0.25;
            if (ok)
            {
                _pvSig = sig;
                _pvHasCacheSig = true;
                _pvCachePreset = p;
                BlitPluginCache(dst, _pvCache, px, py, fullBleed);
            }
            return ok;
        }

        private static void BlitPluginCache(Graphics dst, Bitmap bmp, int px, int py, bool fullBleed)
        {
            if (!fullBleed) { dst.DrawImageUnscaled(bmp, px, py); return; }
            var oldT = dst.Transform;
            var oldCm = dst.CompositingMode;
            try
            {
                // dst 带有整窗 _uiScale 缩放矩阵；满铺缓存本身已是物理像素尺寸，ResetTransform 后 1:1 直贴不模糊。
                dst.ResetTransform();
                dst.CompositingMode = CompositingMode.SourceCopy;
                dst.DrawImageUnscaled(bmp, px, py);
            }
            finally { dst.CompositingMode = oldCm; dst.Transform = oldT; }
        }

        private int PluginVizSignature(string p, int lw, int lh, int ctx)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (p == null ? 0 : p.GetHashCode());
                h = h * 31 + lw;
                h = h * 31 + lh;
                h = h * 31 + Theme.Version;
                h = h * 31 + ctx;
                h = h * 31 + _f.LyricIndex;
                // 20Hz 的位置量化：暂停时拖动进度条/逐字高亮变化都会跨过某个刻度，从而触发重绘；
                // 位置不动时同一行内量化值不变，缓存仍可命中。
                h = h * 31 + (int)Math.Floor(_f.PositionSec * 20.0);
                h = h * 31 + _pvSongGen;
                try
                {
                    if (_f != null && _f.St != null)
                    {
                        h = h * 31 + _f.St.LyricColor.ToArgb();
                        h = h * 31 + _f.St.LyricHiColor.ToArgb();
                    }
                }
                catch { }
                Song s = _f.Now;
                if (s != null)
                {
                    string lt = s.LyricText ?? "";
                    // 歌词文本只在替换时重新求哈希，避免播放中每帧遍历整段歌词。
                    if (!object.ReferenceEquals(lt, _pvLyricTextRef))
                    {
                        _pvLyricTextRef = lt;
                        _pvLyricTextHash = lt.GetHashCode();
                    }
                    h = h * 31 + lt.Length;
                    h = h * 31 + _pvLyricTextHash;
                    Image cov = s.CoverImage;
                    h = h * 31 + (cov == null ? 0 : cov.GetHashCode());
                }
                return h;
            }
        }

        private void ExtendPluginSettle(float sec)
        {
            float until = (float)_t + sec;
            if (until > _pvSettleUntil) _pvSettleUntil = until;
        }

        private void InvalidatePluginViz(float settleSec)
        {
            _pvCachePreset = "";
            _pvHasCacheSig = false;
            if (settleSec > 0f) ExtendPluginSettle(settleSec);
        }

        /// <summary>插件模式是否正在播放换歌/换句/指针交互后的收尾动画（主循环据此提高帧率）。</summary>
        public bool PluginVizAnimating { get { return _t < _pvSettleUntil; } }

        private int _pvTick;
        private double _pvCostMs = 8;   // 插件一帧实测耗时（指数平滑），用来决定节流档位
        private string _pvCachePreset = "";
        private Bitmap _pvCache;
        private int _pvSig;
        private bool _pvHasCacheSig;
        private object _pvSongRef;
        private int _pvSongGen;
        private string _pvLyricTextRef;
        private int _pvLyricTextHash;
        private int _pvLyricIdx = int.MinValue;
        private double _pvPosSec = -1;
        private float _pvSettleUntil;

        Rectangle _pvBounds;
            bool _pvDrag;

            private Point ToCanvasLocal(Point p)
            {
                // 普通模式 _pvCache 与 _pvBounds 同尺寸（比例 1）；物理像素满铺模式把逻辑局部坐标换算到物理画布坐标。
                float fx = _pvCache != null && _pvBounds.Width > 0 ? (float)_pvCache.Width / _pvBounds.Width : 1f;
                float fy = _pvCache != null && _pvBounds.Height > 0 ? (float)_pvCache.Height / _pvBounds.Height : 1f;
                return new Point((int)((p.X - _pvBounds.X) * fx), (int)((p.Y - _pvBounds.Y) * fy));
            }

            public bool PluginVizPointerDown(Point p)
            {
                string id = Preset;
                if (_pvBounds.Width <= 0 || !_pvBounds.Contains(p)) return false;
                Point c = ToCanvasLocal(p);
                if (MVPlayerNative.Core.PluginManager.VizMouse(id, 0, c.X, c.Y, 0))
                {
                    _pvDrag = true;
                    InvalidatePluginViz(1.2f);
                    return true;
                }
                return false;
            }

            public bool PluginVizPointerMove(Point p)
            {
                if (!_pvDrag) return false;
                Point c = ToCanvasLocal(p);
                bool used = MVPlayerNative.Core.PluginManager.VizMouse(Preset, 1, c.X, c.Y, 0);
                if (used) InvalidatePluginViz(1.2f);
                return true;
            }

            public void PluginVizPointerUp(Point p)
            {
                if (!_pvDrag) return;
                _pvDrag = false;
                Point c = ToCanvasLocal(p);
                MVPlayerNative.Core.PluginManager.VizMouse(Preset, 2, c.X, c.Y, 0);
                InvalidatePluginViz(1.2f);
            }

            public bool PluginVizPointerWheel(Point p, int delta)
            {
                string id = Preset;
                if (_pvBounds.Width <= 0 || !_pvBounds.Contains(p)) return false;
                Point c = ToCanvasLocal(p);
                if (!MVPlayerNative.Core.PluginManager.VizMouse(id, 3, c.X, c.Y, delta)) return false;
                InvalidatePluginViz(1.2f);
                return true;
            }

            /// <summary>双击可视化画布（封面/莫比乌斯环视角回正）。双击会先经过一次 PointerDown，这里一并清掉拖动状态。</summary>
            public bool PluginVizPointerDoubleClick(Point p)
            {
                string id = Preset;
                if (_pvBounds.Width <= 0 || !_pvBounds.Contains(p)) return false;
                Point c = ToCanvasLocal(p);
                bool used = MVPlayerNative.Core.PluginManager.VizMouse(id, 4, c.X, c.Y, 0);
                if (used)
                {
                    _pvDrag = false;
                    InvalidatePluginViz(1.6f);
                }
                return used;
            }

            public bool PluginVizHasPointer(string id)
            {
                return !string.IsNullOrEmpty(id) && MVPlayerNative.Core.PluginManager.FindByViz(id) != null;
            }

            public bool PluginVizPointerInBounds(Point p)
            {
                return _pvBounds.Width > 0 && _pvBounds.Contains(p);
            }

            public bool HasPluginViz()
            {
            string p = Preset == null ? "" : Preset;
            return p.Length > 0 && p != "classic" && MVPlayerNative.Core.PluginManager.FindByViz(p) != null;
        }

        public bool IsPluginFullBleed()
        {
            return MVPlayerNative.Core.PluginManager.VizFullBleed(Preset);
        }

        public void PaintBackground(Graphics g, Rectangle bounds)
            {
                EnsureThemeVersion();
                int W = bounds.Width, H = bounds.Height;
                if (W < 8 || H < 8) return;


                // 3D 舞台整屏自绘，跳过 2D 模糊背景，避免每帧重复全屏采样。
                if (Preset == Stage3DPresetId) return;

                var now0 = _f.Now;
                var cover0 = now0 == null ? null : now0.CoverImage;
                // 封面还没下载好时给一张默认渐变顶上，否则 silk/tunnel/orbit/vinyl 这些
                // 依赖封面的模式会整帧不画，看起来就像"切了没反应"
                if (cover0 == null) cover0 = DefaultCover();
                string p0 = Preset == null ? "cover" : Preset;
                // 插件可视化自己负责整屏底图（极光/丝绢/粒子各有一套），宿主别再叠封面模糊
                if (p0 != "classic" && MVPlayerNative.Core.PluginManager.FindByViz(p0) != null) return;
                bool playing = _f.Engine != null &&
                    (_f.Engine.State == MVPlayerNative.Player.PlayState.Playing ||
                     _f.Engine.State == MVPlayerNative.Player.PlayState.Opening);

                // 暂停/未播放时背景是静态图 —— 直接贴缓存，跳过整套粒子+bloom。
                // 这是空闲 CPU 占用从 100% 降下来的关键：全屏 GDI+ 模糊每帧都在跑太贵了。
                // 播放中也不每帧重算：每 2 帧更新一次（15fps 下等于 7.5fps 的可视化刷新，
                // 粒子运动本来就慢，肉眼几乎看不出，但 CPU 直接砍一半）。
                _vizTick++;
                // 播放时可视化每秒只重算 3 次，够用且省一半 CPU。
                // 慢模式（镜台一次要画几十块透视牌匾、音域回响一次要画几千个方块）单帧能到 300ms+，
                // 再按 4 帧一次重算会把整个界面拖到个位数帧率 —— 这类模式降到每 8 帧一次，
                // 它们本来就是"缓缓流动"的画面，降频几乎看不出来。
                int every = _slowViz ? 7 : 3;
                // 封面模式的相机会被滚轮/拖拽改：相机一动就必须重算，
                // 否则暂停时 canReuse 恒为真，画面永远停在缩放前的旧帧上。
                // 粒子歌词的内容每帧都在变（聚散形变），不能走整帧缓存
                // 粒子歌词每帧都在变，隔帧重算（缓存命中时贴上一帧，画面 7.5fps 够用）
                bool camMoved = false;
                // 插件模式的帧依频率/底鼓变化：算个粗略指纹，变了就不许复用旧帧
                int ctx = 0;
                if (p0 != "classic")
                {
                    int bands = 0, beat = 0;
                    try
                    {
                        var fr = BuildVizFrame(W, H, _f.Now);
                        if (fr != null)
                        {
                            bands = (int)(fr.Energy * 24f);
                            beat = fr.Beat > 0.55f ? 1 : 0;
                        }
                    }
                    catch { }
                    ctx = bands * 2 + beat;
                }
                _lastCtx = ctx;
                bool canReuse = (!playing || (_vizTick & every) != 0) && !camMoved && p0 != "cover"   // 封面模式有持续流动 + 可交互，缓存会和实时帧交替导致闪烁
                    && (p0 == "classic" || ctx == _cacheCtx);
                var swViz = Stopwatch.StartNew();
                if (canReuse && _cache != null
                    && _cacheW == W && _cacheH == H
                    && _cachePreset == p0
                    && object.ReferenceEquals(_cacheCover, cover0))
                {
                    // 1:1 位图拷贝，不需要任何插值/抗锯齿。
                    // 注意别去改 g 的 SmoothingMode —— 切换渲染状态本身会让 GDI+ 重建管线，比拷贝还贵。
                    // 但 CompositingMode 值得切：SourceCopy 跳过 alpha 混合，全屏拷贝能快三倍以上。
                    var oldCm = g.CompositingMode;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImageUnscaled(_cache, bounds.X, bounds.Y);
                    g.CompositingMode = oldCm;
                    _dbgHit++;
                    return;
                }
                _dbgMiss++;

                // 可视化画在 0.8 倍尺寸的图层上再放大贴回去：bloom 和逐点绘制都省 ~36% 像素，
                // 粒子本身是柔光模糊的，放大后肉眼看不出来，但帧率能明显上去。
                // 图层原来取窗口的 4/5（944×576），最后再用 g.DrawImage 放大回窗口 ——
                // 这台机器上一次非 1:1 的全屏 DrawImage 要 40ms 上下，比多画的那点像素贵得多。
                // 改成等尺寸图层，收尾就能走 DrawImageUnscaled（8ms）。
                int lw = Math.Max(8, W), lh = Math.Max(8, H);
                EnsureLayer(lw, lh);

                var now = _f.Now;
                bool hasCover = now != null && now.CoverImage != null;
                string p = Preset == null ? "cover" : Preset;

                using (var lg = Graphics.FromImage(_layer))
                {
                    // 封面模式定位收尾耗用：205 行 swViz 开始到此处的「前半段」到底花了多少
                    if (p == "cover" && (++_gdPrepN % 60) == 1)
                    {
                        MVPlayerNative.Core.Log.Info("[gdprep] 前半段=" + swViz.ElapsedMilliseconds + "ms lg创建完成");
                    }
                    Pen2.SetQuality(lg);
                    lg.Clear(Theme.Bg);
                    var full = new Rectangle(0, 0, lw, lh);

                    // 底噪：没封面时也要有空气感。
                    // cover 模式不画底噪 —— _vc.Paint 第一件事就是整屏刷黑，画了也是白画。
                    // 经典模式的底图是封面模糊（PaintCoverBackdrop），再铺一层底噪纯属浪费。
                    // 原来这里是 p0 != "cover"，但 cover 模式早就删了，条件形同虚设。
                    // silk 自己整屏刷黑，底噪和全屏 glow 都会被盖掉，直接跳过省一帧的开销。
                    if (p0 != "classic") PaintAmbient(lg, full);

                    // 粒子歌词自带封面底图，再叠一层全屏 glow 只是白白多花 40ms（DrawImage+ImageAttributes）
                    // 全屏 glow 走 DrawImage + ImageAttributes，单次 40ms；经典模式靠封面模糊底图出氛围，
                    // 不需要这条。之前排除的三个模式（particles/desk/cover）都已删除，条件一直在空转。
                    if (hasCover && p0 != "classic")
                    {
                        EnsureGlow(now.CoverImage, lw, lh);
                        if (_glowBmp != null)
                        {
                            // 别铺太亮，否则会把封面粒子整个淹掉（粒子才是主体）
                            float a = 0.16f + _smoothEnergy * 0.20f + _beatPulse * 0.10f;
                            a = Math.Min(0.52f, a);
                            var cm = new ColorMatrix();
                            cm.Matrix33 = a;
                            using (var ia = new ImageAttributes())
                            {
                                ia.SetColorMatrix(cm);
                                lg.DrawImage(_glowBmp, full, 0, 0, _glowBmp.Width, _glowBmp.Height, GraphicsUnit.Pixel, ia);
                            }
                        }
                    }

                    // ---- 预设背景调度 ----
                    // 宿主内置只有 classic（背景就是封面模糊，不额外画）；
                    // 其它可视化模式由插件提供，走 MVPluginBase.VizIds + VizPaint。
                    // 插件要自己铺满整屏，所以画之前先把底噪那一层清掉，免得和它抢画面
                    // （以前模式写死在宿主里，是各自在自己内部 Clear 的，这条约定要保留）。
                    {
                        bool ok = false;
                        if (p != "classic")
                        {
                            var owner = MVPlayerNative.Core.PluginManager.FindByViz(p);
                            if (owner != null)
                            {
                                lg.Clear(Theme.Bg);
                                try { ok = MVPlayerNative.Core.PluginManager.PaintViz(p, lg, lw, lh, BuildVizFrame(lw, lh, now)); }
                                catch (Exception exm) { MVPlayerNative.Core.Log.Warn("[" + p + "] 模式失败：" + exm.Message); }
                            }
                        }

                        if (!ok)
                        {
                            // 兜底：任何模式画挂了（或插件没给这个 id）都退成封面粒子/环境光，绝不白屏
                            if (hasCover) PaintCoverParticles(lg, full, 0.40f);
                            else PaintAmbient(lg, full);
                        }
                        if (p.StartsWith("lyrics")) PaintLyricShade(lg, full);
                    }
                    // 上下压暗：让歌词/字幕更清楚。
                    // cover 模式跳过 —— 它自己就是全屏粒子画面，压暗会把上半屏和下半屏各糊掉一大块，
                    // 而且这两个全屏 LinearGradientBrush 填充一次合计约 15ms。
                    // silk 也一样：丝绸要铺满整屏，上下压暗会把绸面切掉两条。
                    if (p0 != "cover")
                    {
                        using (var tg = new LinearGradientBrush(new Rectangle(0, 0, lw, Math.Max(24, lh / 4)),
                                   Color.FromArgb(190, 5, 7, 13), Color.FromArgb(0, 5, 7, 13), 90f))
                        {
                            lg.FillRectangle(tg, 0, 0, lw, Math.Max(24, lh / 4));
                        }
                        int botH = Math.Max(30, lh / 3);
                        using (var bg2 = new LinearGradientBrush(new Rectangle(0, lh - botH, lw, botH),
                                   Color.FromArgb(0, 5, 7, 13), Color.FromArgb(210, 5, 7, 13), 90f))
                        {
                            lg.FillRectangle(bg2, 0, lh - botH, lw, botH);
                        }
                    }
                }

                // ---- bloom：抽亮部模糊后加回去 ----
                float bloom = p == "off" ? 0.28f : 0.50f;
                if (p.StartsWith("lyrics")) bloom = 0.34f;
                // 首帧的 bloom 要现建小图+两次模糊，实测能吃掉 600ms；跳过一次，
                // 从第二帧起再上光晕，观感几乎无感但启动不卡。
                if (_firstFrame) _firstFrame = false;
                // cover 模式本来就只用 D3D9 输出的清晰粒子，再叠一层全屏 bloom 等于把
                // GPU 刚画好的锐利点阵糊掉，还白花 40ms（隔帧后约 20ms/帧）。
                // 经典模式的背景是「封面模糊 + 上下压暗」，本身已经柔和；再叠全屏 bloom 只会把
                // 歌词糊掉，还要付 40ms（注释见上）。原来排除的 cover 模式早已删除，条件一直在空转。
                else if (p != "classic" && (++_bloomSkip & 1) == 1) Gfx.Bloom(_layer, new Rectangle(0, 0, lw, lh), bloom, 142);
                // 隔帧做 bloom：全屏"缩图→模糊→放大回叠"一次就要 40ms 上下，
                // 20fps 的动画里少做一半几乎看不出来，CPU 却能省下三成。

                g.InterpolationMode = InterpolationMode.Bilinear;
                // 尺寸一致时用 DrawImageUnscaled：GDI+ 的缩放绘制（DrawImage 带非 1:1 目标矩形）
                // 在这台机器上实测 40ms 上下，换成 1:1 贴图只要 8ms 左右。
                if (lw == W && lh == H && bounds.X == 0 && bounds.Y == 0)
                    g.DrawImageUnscaled(_layer, 0, 0);
                else
                    g.DrawImage(_layer, new Rectangle(bounds.X, bounds.Y, W, H));

                // 记录本帧耗时，用来给"慢模式"降频：连续两帧都超过 45ms 就把它当慢模式。
                // 镜台/音域回响这类模式本来一次就要画几百上千个多边形，降到每 8 帧重算一次
                // 反而比"每帧都超时"顺畅得多。
                double ms = swViz.Elapsed.TotalMilliseconds;
                if (ms > 45.0) { _slowHits++; if (_slowHits >= 2) _slowViz = true; }
                else { _slowHits = 0; if (ms < 20.0) _slowViz = false; }

                // 左下角标出当前可视化 id：切换时能立刻确认"系统认为现在是哪个模式"。
                // 半透明小字，不影响观感；后续调试完可以删掉这一块。

                // 未播放时把这一帧存成静态缓存，下一帧直接贴
                if (!playing)
                {
                    if (_cache == null || _cache.Width != W || _cache.Height != H)
                    {
                        if (_cache != null) _cache.Dispose();
                        _cache = new Bitmap(W, H);
                    }
                    using (var cg = Graphics.FromImage(_cache))
                    {
                        // 图层和缓存同尺寸，必须走 Unscaled：DrawImage 带非 1:1 目标矩形
                        // 在这台机器上一次就是 40ms，直接把 viz 从 20ms 抬到 120ms。
                        cg.DrawImageUnscaled(_layer, 0, 0);
                    }
                    _cacheW = W;
                    _cacheH = H;
                    _cachePreset = p0;
                    _cacheCover = cover0;
                    // 插件模式的帧还得带上频谱和底鼓：频谱几乎每帧都在变，
                    // 只按 preset+封面判缓存会把画面冻在缓存命中那一帧上（星云就剩光晕在呼吸）。
                    _cacheCtx = p0 == "classic" ? 0 : _lastCtx;
                }
            }

            // ================= 插件可视化用的宿主快照 =================

            /// <summary>
            /// 每帧填一份 VizFrame 交给负责当前模式的插件。
            /// 只是把引擎里已经算好的平滑值搬过去，不做任何额外计算。
            /// </summary>
            private VizFrame BuildVizFrame(int w, int h, Song now)
            {
                var fr = _vizFrame;
                if (fr == null) { fr = new VizFrame(); _vizFrame = fr; }

                fr.Time = (float)_t;
                fr.Energy = Math.Min(1f, _smoothEnergy);
                fr.Bass = Math.Min(1f, _smoothBass);
                fr.Mid = Math.Min(1f, _smoothBass * 0.45f + _smoothEnergy * 0.55f);
                fr.Treble = Math.Min(1f, _smoothTreble);
                fr.Beat = Math.Min(1f, _beatPulse);
                fr.Bpm = _smoothBpm;

                var lv = _bands;
                if (lv != null)
                    for (int i = 0; i < 8 && i < lv.Length; i++)
                        fr.Level8[i] = lv[i] < 0f ? 0f : (lv[i] > 1f ? 1f : lv[i]);

                fr.Cover = now == null ? null : now.CoverImage;
                Color tint = Theme.AccentNow;
                try { if (_f != null) tint = _f.CoverTint(); } catch { }
                fr.Tint = tint;
                try
                {
                    if (_f != null && _f.St != null)
                    {
                        fr.LyricColor = _f.St.LyricColor;
                        fr.LyricHiColor = _f.St.LyricHiColor;
                    }
                }
                catch { }
                fr.Width = w;
                fr.Height = h;
                try { fr.UiScale = _f != null && _f.UiScale > 0.05f ? _f.UiScale : 1f; } catch { fr.UiScale = 1f; }
                return fr;
            }

            private VizFrame _vizFrame;
            private float[] _cloudBuf;

            /// <summary>
            /// 按帧推进封面点云，并把点云拷给插件。
            /// 格式：每 5 个 float 一个点 —— nx, ny, z(0.20..1.00 深度), lum(0..1), 0。
            /// 插件拿到的是复用缓冲，下一帧会被覆盖，别自己存着。
            /// </summary>
            public float[] CloudBuffer()
            {
                // 插件背景每帧都在画，点云也要跟着每帧推进，否则丝绸波是冻住的
                UpdateParticles(1.0 / 30.0);

                int n = _parts.Count;
                int need = n * 5;
                if (_cloudBuf == null || _cloudBuf.Length < need) _cloudBuf = new float[Math.Max(5, need + need / 4)];
                for (int i = 0; i < n; i++)
                {
                    var p = _parts[i];
                    int o = i * 5;
                    _cloudBuf[o] = p.NX;
                    _cloudBuf[o + 1] = p.NY;
                    _cloudBuf[o + 2] = p.Z;
                    _cloudBuf[o + 3] = p.Lum;
                    _cloudBuf[o + 4] = 0f;
                }
                return _cloudBuf;
            }

            /// <summary>当前点云里的点数。</summary>
            public int CloudCount { get { return _parts.Count; } }

            // ================= 环境光（无封面时） =================

            private void PaintAmbient(Graphics g, Rectangle bounds)
            {
                int W = bounds.Width, H = bounds.Height;
                float t = (float)_t;
                float e = 0.62f + _smoothEnergy * 0.50f + _beatPulse * 0.28f;

                float cx1 = W * (0.24f + 0.035f * (float)Math.Sin(t * 0.21));
                float cy1 = H * (0.26f + 0.045f * (float)Math.Cos(t * 0.17));
                Pen2.DrawGlow(g, Theme.AccentNow, cx1, cy1, W * 0.62f, 0.115f * e);

                float cx2 = W * (0.79f + 0.040f * (float)Math.Cos(t * 0.15));
                float cy2 = H * (0.20f + 0.035f * (float)Math.Sin(t * 0.23));
                Pen2.DrawGlow(g, Theme.BrandQishui, cx2, cy2, W * 0.50f, 0.085f * e);

                float cx3 = W * (0.56f + 0.050f * (float)Math.Sin(t * 0.13));
                float cy3 = H * (0.88f + 0.035f * (float)Math.Cos(t * 0.19));
                Pen2.DrawGlow(g, Theme.BrandQQ, cx3, cy3, W * 0.54f, 0.070f * e);

                using (var lg = new LinearGradientBrush(bounds,
                           Color.FromArgb(40, 79, 209, 197), Color.FromArgb(0, 79, 209, 197), 35f))
                {
                    g.FillRectangle(lg, bounds);
                }
            }
        private void PaintLyricShade(Graphics g, Rectangle bounds)
            {
                int W = bounds.Width, H = bounds.Height;
                int x0 = (int)(W * 0.30), x1 = (int)(W * 0.86);
                if (x1 <= x0) return;
                using (var lg = new LinearGradientBrush(new Rectangle(x0, bounds.Y, x1 - x0, Math.Max(1, bounds.Height)),
                           Color.FromArgb(0, 5, 7, 13), Color.FromArgb(122, 5, 7, 13), 0f))
                {
                    var blend = new ColorBlend(3);
                    blend.Colors = new Color[] {
                        Color.FromArgb(0, 5, 7, 13), Color.FromArgb(104, 5, 7, 13), Color.FromArgb(0, 5, 7, 13) };
                    blend.Positions = new float[] { 0f, 0.5f, 1f };
                    lg.InterpolationColors = blend;
                    g.FillRectangle(lg, bounds);
                }
            }

            // ================= 封面模糊光晕 =================

            /// <summary>
            /// 主页用：只铺封面模糊底图（一次全屏 DrawImageUnscaled，约 8ms）。
            /// 主页不渲染可视化（会被内容整个盖住，白烧 30ms/帧），但要保留这张底图当氛围。
            /// </summary>
            public void PaintCoverBackdrop(Graphics g, Rectangle bounds)
            {
                // 背景源优先级：用户在设置里导入的图片 > 当前歌曲封面。
                Image src = CustomBgImage();
                if (src == null && _f != null && _f.Now != null) src = _f.Now.CoverImage;
                if (src == null || g == null || bounds.Width < 8 || bounds.Height < 8) return;
                try
                {
                    EnsureGlow(src, bounds.Width, bounds.Height);
                    if (_glowBmp != null) g.DrawImageUnscaled(_glowBmp, bounds.X, bounds.Y);
                }
                catch { }
            }
            // ---- 自定义背景图（设置里导入的图片）----
            private VideoBg _videoBg;
            private MVPlayerNative.Player.VideoFrameSource _vidBg;
            private Image _customBg;
            private string _customBgPath;
            private bool _customBgTried;
            private Image CustomBgImage()
            {
                string want = (_f != null && _f.St != null) ? _f.St.CustomBgPath : null;

                // 视频背景：走 Media Foundation 的 IMFSourceReader 解 RGB32 帧。
                // （WPF MediaPlayer 能播但 RenderTargetBitmap 抓不到画面；DirectShow 的
                //   AddSourceFilter 返回 S_OK 却拿不到 filter，两条路都试过且失败。）
                // 打不开就静默退回封面背景，不影响主界面。
                bool isVideo = !string.IsNullOrEmpty(want) &&
                    (want.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ||
                     want.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) ||
                     want.EndsWith(".webm", StringComparison.OrdinalIgnoreCase) ||
                     want.EndsWith(".avi", StringComparison.OrdinalIgnoreCase) ||
                     want.EndsWith(".mov", StringComparison.OrdinalIgnoreCase) ||
                     want.EndsWith(".wmv", StringComparison.OrdinalIgnoreCase) ||
                     want.EndsWith(".m4v", StringComparison.OrdinalIgnoreCase));
                if (isVideo)
                {
                    if (_vidBg == null || _vidBg.Path != want)
                    {
                        if (_vidBg != null) { _vidBg.Dispose(); _vidBg = null; }
                        var nb = new MVPlayerNative.Player.VideoFrameSource();
                        if (!nb.Open(want, 320)) { nb.Dispose(); return null; }
                        _vidBg = nb;
                    }
                    _vidBg.Tick();
                    return _vidBg.Frame;
                }
                if (_vidBg != null) { _vidBg.Dispose(); _vidBg = null; }
                if (_videoBg != null) { _videoBg.Dispose(); _videoBg = null; }

                if (string.IsNullOrEmpty(want)) { _customBgTried = false; _customBgPath = null; return null; }
                if (_customBgTried && _customBgPath == want && _customBg != null) return _customBg;
                if (_customBgTried && _customBgPath == want && _customBg == null) return null;
                _customBgTried = true;
                _customBgPath = want;
                try
                {
                    if (_customBg != null) { _customBg.Dispose(); _customBg = null; }
                    if (!System.IO.File.Exists(want)) { Log.Warn("[bg] 自定义背景不存在：" + want); return null; }
                    // 用流加载，避免 Image.FromFile 长期占用文件句柄（用户换图时会锁定删不掉）
                    using (var fs = new System.IO.FileStream(want, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                    using (var tmp = Image.FromStream(fs))
                    {
                        _customBg = new Bitmap(tmp, tmp.Width, tmp.Height);
                    }
                    Log.Info("[bg] 已加载自定义背景：" + want + " " + _customBg.Width + "x" + _customBg.Height);
                }
                catch (Exception ex)
                {
                    _customBg = null;
                    Log.Warn("[bg] 自定义背景加载失败：" + ex.Message);
                }
                return _customBg;
            }

            private void EnsureGlow(Image src, int w, int h)
            {
                if (_glowSrc == src && _glowBmp != null && _glowW == w && _glowH == h) return;
                // 视频背景每帧都在变，这条路径每秒要走 ~16 次；静态封面一辈子只走一次。
                // 所以只有视频背景才降级插值并复用全屏 Bitmap：底图最后还要模糊+压暗，
                // 两次 HighQualityBilinear 的差别肉眼看不出来，但 CPU 差很多。
                bool live = _vidBg != null && src != null && object.ReferenceEquals(src, _vidBg.Frame);
                try
                {
                    // 底图要"铺满且不变形"：按 cover 规则等比放大再居中裁切。
                    // 原来直接把封面拉成屏幕比例（96×96 → 全屏），既糊又拉伸，
                    // 比例对不上的封面四周就会露出纯黑边 —— 那圈黑就是用户说的黑边。
                    int tw = Math.Max(110, w / 7), th = Math.Max(62, h / 7);
                    using (var tiny = new Bitmap(tw, th, PixelFormat.Format32bppArgb))
                    {
                        using (var gg = Graphics.FromImage(tiny))
                        {
                            gg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            gg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            // cover：取源图中心区域，保证宽高比与目标一致，不会拉伸
                            float sa = (float)src.Width / src.Height;
                            float ta = (float)tw / th;
                            RectangleF sr;
                            if (sa > ta)
                            {
                                float cw = src.Height * ta;
                                sr = new RectangleF((src.Width - cw) / 2f, 0, cw, src.Height);
                            }
                            else
                            {
                                float ch = src.Width / ta;
                                sr = new RectangleF(0, (src.Height - ch) / 2f, src.Width, ch);
                            }
                            gg.DrawImage(src, new Rectangle(0, 0, tw, th), sr, GraphicsUnit.Pixel);
                        }
                        Bitmap big;
                        if (live && _glowBmp != null && _glowW == w && _glowH == h)
                        {
                            // 尺寸没变就复用，省掉每帧一块全屏位图的分配与回收
                            big = _glowBmp;
                        }
                        else
                        {
                            if (_glowBmp != null) _glowBmp.Dispose();
                            big = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                        }
                        using (var gg = Graphics.FromImage(big))
                        {
                            // DrawImage 是整幅覆盖（源不透明），复用旧位图不需要先 Clear
                            gg.InterpolationMode = live ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBilinear;
                            if (live) gg.PixelOffsetMode = PixelOffsetMode.None;
                            gg.DrawImage(tiny, new Rectangle(0, 0, w, h));
                        }
                        _glowBmp = big;
                        _glowSrc = src;
                        _glowW = w;
                        _glowH = h;
                    }
                }
                catch (Exception ex) { Log.Warn("封面光晕失败：" + ex.Message); }
            }

            // ================= 封面粒子（丝绸） =================

            private void SampleCover(Image img)
            {
                int N = 88;
            _sampleN = N;
                _parts.Clear();
                try
                {
                    using (var bmp = new Bitmap(N, N, PixelFormat.Format32bppArgb))
                    {
                        using (var gg = Graphics.FromImage(bmp))
                        {
                            gg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            gg.DrawImage(img, new Rectangle(0, 0, N, N));
                        }
                        var d = bmp.LockBits(new Rectangle(0, 0, N, N), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                        byte[] buf = new byte[Math.Abs(d.Stride) * N];
                        System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
                        int stride = Math.Abs(d.Stride);
                        for (int y = 0; y < N; y++)
                        {
                            int row = y * stride;
                            for (int x = 0; x < N; x++)
                            {
                                // 隔点取样：79×79 全取要画 6241 个带 ImageAttributes 的 DrawImage，
                                // 是全局最贵的一处；隔点后约 3100 个，肉眼看不出区别但快一倍。
                                if (((x + y) & 1) != 0) continue;
                                int i = row + x * 4;
                                byte b = buf[i], gc = buf[i + 1], r = buf[i + 2];
                                int lum = (r * 30 + gc * 59 + b * 11) / 100;
                                if (lum < 16) continue;
                                float nx = (x + 0.5f) / N * 2f - 1f;
                                float ny = (y + 0.5f) / N * 2f - 1f;
                                // 圆角方形（不是正圆）：保留封面原本的方形轮廓，只把四个角磨掉
                                float d2 = nx * nx + ny * ny * ny * ny;
                                if (d2 > 1.55f) continue;
                                var pt = new Particle();
                                pt.NX = nx;
                                pt.NY = ny;
                                // Z 用亮度当"高度"，构建点云立体感
                                pt.Z = 0.20f + Math.Min(1f, lum / 255f) * 0.80f;
                                pt.Lum = Math.Min(1f, lum / 210f);
                                pt.Phase = (float)(_t * 1.4 + nx * 2.2 + ny * 1.7);
                                pt.Tint = Color.FromArgb(255,
                                    Math.Min(255, r + 46), Math.Min(255, gc + 46), Math.Min(255, b + 46));
                                _parts.Add(pt);
                            }
                        }
                        bmp.UnlockBits(d);
                    }
                    _sampledFrom = img;
                    _sampleW = N;
                    _sampleH = N;
                    Log.Info("封面采样 " + N + "x" + N + " → " + _parts.Count + " 个粒子");
                }
                catch (Exception ex) { Log.Warn("封面采样失败：" + ex.Message); }
            }

            private void UpdateParticles(double dt)
            {
                float dtf = (float)dt;
                var now = _f.Now;
                int wantN = 88;
                if (now != null && now.CoverImage != null && (!ReferenceEquals(now.CoverImage, _sampledFrom) || wantN != _sampleN))
                    SampleCover(now.CoverImage);

                float spread = 0.02f + _smoothEnergy * 0.10f + _beatPulse * 0.14f;
                float wob = 0.008f + _smoothBass * 0.032f;
                float ripple = _smoothBass * 0.050f + _beatPulse * 0.038f;
                // 丝绸波：按粒子在画面上的位置给相位，相邻点几乎同相 → 整片一起流动
                float silk = 0.020f + _smoothEnergy * 0.055f + _beatPulse * 0.030f;

                for (int i = 0; i < _parts.Count; i++)
                {
                    var p = _parts[i];
                    p.Phase += dtf * (1.1f + p.Lum * 1.6f);
                    float ph = p.Phase;

                    // 目标位置：封面坐标按深度缩放，叠加呼吸、径向涟漪与横向丝绸波
                    float scale = (0.86f + p.Z * 0.42f) * (1f + spread);
                    float r = (float)Math.Sqrt(p.NX * p.NX + p.NY * p.NY);
                    float wave = (float)Math.Sin(r * 9f - _t * 3.2f) * ripple;
                    float sx = p.NX * 1.9f + (float)_t * 0.55f;
                    float silkY = (float)Math.Sin(sx) * silk * (0.55f + p.Z * 0.55f);
                    float silkX = (float)Math.Sin(p.NY * 2.4f - _t * 0.75f) * silk * 0.55f;
                    float tx = p.NX * scale + (float)Math.Sin(ph) * wob + silkX;
                    float ty = p.NY * scale + (float)Math.Cos(ph * 1.13f) * wob + wave + silkY;

                    // 弹簧跟随
                    float k = 62f * (0.6f + p.Z * 0.8f);
                    p.VX += (tx - p.X) * k * dtf;
                    p.VY += (ty - p.Y) * k * dtf;
                    float damp = (float)Math.Exp(-dtf * 7.5f);
                    p.VX *= damp;
                    p.VY *= damp;
                    p.X += p.VX * dtf;
                    p.Y += p.VY * dtf;
                }
            }

            private void PaintCoverParticles(Graphics g, Rectangle bounds, float weight)
            {
                int n = _parts.Count;
                if (n == 0) return;
                int W = bounds.Width, H = bounds.Height;
                float cx = W * 0.196f;
                float cy = H * 0.462f;
                float R = Math.Min(W * 0.235f, H * 0.375f);
                float bright = 0.72f + _smoothEnergy * 0.42f + _beatPulse * 0.30f;

                // 中心一团柔光当光源
                Pen2.DrawGlow(g, Theme.AccentNow, cx, cy, R * 1.6f, 0.045f * bright * weight);

                // 歌词区从 W*0.26 起线性淡出，到 W*0.46 归零，避免粒子糊住歌词
                float fade0 = W * 0.26f;
                float fade1 = W * 0.46f;

                // 绕 Y 轴小幅摆动 —— 点云轻微立体转动，既不破坏封面可辨识度又有 3D 感
                float ang = (float)Math.Sin(_t * 0.33) * 0.15f;
                float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                float fov = 1.55f;

                for (int i = 0; i < n; i++)
                {
                    var p = _parts[i];
                    // 把亮度当"高度"做透视，靠前的更大更亮
                    float z0 = (p.Z - 0.58f) * 0.85f;
                    float xr = p.X * ca - z0 * sa;
                    float zr = p.X * sa + z0 * ca;
                    float persp = fov / (fov + zr);
                    float px = cx + xr * R * persp;
                    float py = cy + p.Y * R * persp;
                    if (px < -30 || px > W + 30 || py < -30 || py > H + 30) continue;

                    float fade = 1f;
                    if (px > fade0) fade = 1f - (px - fade0) / (fade1 - fade0);
                    if (fade <= 0.02f) continue;

                    float depth = (1f - (zr + 0.7f) / 1.4f);
                    if (depth < 0f) depth = 0f;
                    if (depth > 1f) depth = 1f;
                    float a = (0.28f + p.Lum * 0.62f) * (0.50f + depth * 0.72f) * bright * weight * fade;
                    if (a <= 0.02f) continue;
                    int alpha = (int)(a * 255);
                    if (alpha > 238) alpha = 238;
                    float sc = (0.16f + depth * 0.34f) * (0.85f + p.Lum * 0.45f) * 1f;
                    Gfx.Dot(g, p.Tint, px, py, sc, alpha);
                }
            }
            public void Dispose()
            {
                    if (_layer != null) { _layer.Dispose(); _layer = null; }
                if (_cache != null) { _cache.Dispose(); _cache = null; }
                if (_glowBmp != null) { _glowBmp.Dispose(); _glowBmp = null; }
            }
        }
    }
}
