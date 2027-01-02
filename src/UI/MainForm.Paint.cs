// 主窗体绘制：顶栏 / 主舞台（首页·播放页·歌单页）/ 播放条 / 面板 / 提示。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using MVPlayerNative.Core;
using MVPlayerNative.Player;

namespace MVPlayerNative.UI
{
    internal sealed partial class MainForm
    {
        public RectangleF SeekBarRect = RectangleF.Empty;
        public RectangleF VolBarRect = RectangleF.Empty;
        public float EqTop, EqAreaH, EqBarW;
        public int EqDragIndex = -1;
        public RectangleF LyricSizeSlider = RectangleF.Empty;
        public bool DragLyricSize;

        // ---- 首页 3D 环形歌单架（对照 app.js:1938 shelfEl() / style.css .shelf）----
        private const float ShelfCardW = 136f;      // .shelf-card width
        private const float ShelfCardH = 168f;      // .shelf-card height（JS 原版就是 168，不是正方形）
        private const float ShelfImgH = 136f;       // .shelf-card img height（136 图 + 32 标题 = 168）
        private const float ShelfRadius = 262f;     // translateZ(262px)
        private const float ShelfPersp = 1200f;     // perspective: 1200px
        private const float ShelfHeight = 208f;     // .shelf height
        private const float ShelfIdleDeg = 4f;      // 空闲自转 4°/s（app.js: rot += dt*0.004）
        private const float ShelfDragDeg = 0.24f;   // 拖动 rot += dx*0.24
        private static readonly string[] RingSources = { "ne", "qq", "kg", "qs" };

        private struct ShelfCardRef
        {
            public Rectangle Rect;
            public int Group;
            public Playlist Pl;
        }

        private readonly List<ShelfCardRef> _shelfHits = new List<ShelfCardRef>();
        private readonly float[] _shelfRot = new float[4];
        private bool _shelfHooked;
        private bool _shelfDragging;
        private bool _shelfMoved;
        private int _shelfDragGroup = -1;
        private int _shelfDownX;
        private int _shelfStartX;
        private Playlist _shelfDownPl;
        private double _shelfLastT;

        private const int Pad = 24;

        /// <summary>双缓冲离屏位图。每帧 new 一张 1180×720 的位图等于 3.4 MB/帧的分配，
        /// 60fps 下就是 200 MB/s，GC 会被直接打满 —— 尺寸不变就一直复用。</summary>
        private Bitmap _backBuf;

        /// <summary>整帧缓存：界面大多数时候是静止的，timer 只是"保险刷新"。
        /// 这台机器上全屏 GDI+ blit 一次就要 20ms、整帧重画 80~120ms，
        /// 静止帧再把所有东西重画一遍纯属白烧 CPU。
        /// 这里用状态签名判断"本帧和上一帧是否一样"，一样就直接贴上一帧的位图。
        /// 签名里带了 (int)(Time*2)，所以最坏情况也会每半秒强制重刷一次 ——
        /// 万一哪个状态没被签名覆盖到，最多晚 0.5 秒显示，不会真的冻住。</summary>
        private string _paintSig;

        private static string FirstId(List<Song> l) { return (l != null && l.Count > 0 && l[0] != null) ? l[0].Id : "-"; }
        private static string FirstPlId(List<Playlist> l) { return (l != null && l.Count > 0 && l[0] != null) ? l[0].Id : "-"; }

        private string PaintSignature()
        {
            var sb = new System.Text.StringBuilder(200);
            // 配色版本一变签名就变，保证整帧重画（主题插件改色后不会贴旧帧）
            // 强调色跟着封面走，封面一换颜色就变 —— 也要进签名，否则贴旧帧看不到变化
            sb.Append(MVPlayerNative.Core.Theme.Version).Append('|').Append(AccentSig).Append('|');
            // 窗口尺寸必须进签名：缩放窗口时若命中缓存就会贴一张旧尺寸的位图，整屏错位
            sb.Append(ClientSize.Width).Append('x').Append(ClientSize.Height).Append('@').Append(_uiScale.ToString("0.###")).Append('|');
            sb.Append((int)View).Append('|').Append((int)Panel).Append('|').Append(PanelT.ToString("0.00")).Append('|');
            // 列表只比 Count 不够：换一次搜索词条目数常常一样，得把首条 Id 也带上
            sb.Append(SrcTab).Append('|').Append(Query).Append('|').Append(Tracks.Count).Append('|').Append(FirstId(Tracks)).Append('|');
            sb.Append(Results.Count).Append('|').Append(FirstId(Results)).Append('|');
            // 搜索模式（歌曲/歌单）与歌单结果也进签名：切模式/歌单流式到达时必须重画
            sb.Append(_searchMode).Append('|').Append(PlaylistResults.Count).Append('|').Append(FirstPlId(PlaylistResults)).Append('|');
            // 搜索框聚焦状态决定是否显示原生 TextBox / 采样玻璃底色：聚焦切换必须触发重画
            sb.Append(_searchBox != null && _searchBox.Focused ? "f" : "-").Append('|');
            if (_histParticles.Count > 0) sb.Append("P").Append(_histParticles.Count).Append('|');
            sb.Append(Queue.Count).Append('|').Append(FirstId(Queue)).Append('|');
            sb.Append(ScrollHome.ToString("0.###")).Append('|').Append(ScrollTracks.ToString("0.###")).Append('|');
            sb.Append(ScrollResults.ToString("0.###")).Append('|').Append(ScrollQueue.ToString("0.###")).Append('|');
            sb.Append(ToastT > 0.01 ? "t" : "-").Append('|').Append(LyricVisible ? "L" : "-").Append('|');
            sb.Append((int)St.Mode).Append(ModeMenuOpen ? "M" : "-").Append('|');
            sb.Append(UserMenu ? "U" : "-").Append('|').Append(_fullScreen ? "F" : "-").Append('|');
            // 歌单架/播放队列的展开进度与选中焦点决定画面，不放进签名会被静止帧缓存吞掉动画
            sb.Append((int)(_railTL * 200)).Append(',').Append((int)(_railTR * 200)).Append(',').Append(ShelfSel).Append(',').Append(QueueSel).Append('|');
            sb.Append(HomeCards.Count).Append('|').Append(FirstPlId(HomeCards)).Append('|');
            sb.Append(Now == null ? "-" : (Now.Id + Now.Name)).Append('|');
            // 可视化预设必须进签名：切换后 _cache 清了、但整帧签名不变的话会直接贴旧帧，画面一动不动
            sb.Append(Viz == null ? "-" : Viz.Preset).Append('|');
            sb.Append((int)Engine.State).Append('|').Append((int)(Engine.PositionSec * 4)).Append('|');
            sb.Append(Volume.ToString("0.00")).Append('|');
            var cp = Cursor.Position;
            sb.Append(cp.X).Append(',').Append(cp.Y).Append('|');
            for (int i = 0; i < _shelfRot.Length; i++) sb.Append((int)(_shelfRot[i] / 2f)).Append(',');
            // 封面模式的相机会被滚轮/拖拽改，必须进签名，否则改了角度却命中旧帧，
            // 画面上一点反应都没有（"滚轮没效果""拖动不了"就是这个）。
            // 元旦彩蛋状态：倒计时/零点祝福为动态帧，徽章与关闭状态靠签名触发重绘
            sb.Append('|').Append((int)_nyMoment.Phase)
              .Append(NewYearOverlayVisible() ? "O" : "-")
              .Append(_nyGreetingOpen ? "G" : "-")
              .Append(_nyCelebrateDismissed ? "D" : "-");
            sb.Append('|').Append((int)(Time * 2));
            return sb.ToString();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 有动画/交互的帧必须整帧重画；静止帧走签名比对，一样就贴缓存。
            bool dynamicFrame = BootT < 1.7f || ToastT > 0.01 || ModeMenuOpen || UserMenu
                                || (PanelT > 0.001f && PanelT < 0.999f)
                                || _viewAnim < 0.999
                                || _userMenuAnim > 0.002f || _userMenuAnim < 0.998f
                                || _modeMenuAnim > 0.002f || _modeMenuAnim < 0.998f
                                || _eqDeviceAnim > 0.002f || _eqDeviceAnim < 0.998f
                                || _searchHistAnim > 0.002f || _searchHistAnim < 0.998f
                                || _histParticles.Count > 0
                                || _railTL > 0.012f || _railTR > 0.012f
                                // 面板打开时一律整帧重画：面板里有开关/滑块/颜色球等大量可变状态，
                                // 逐项塞进签名既啰嗦又容易漏，漏一项就是"点了开关没反应"。
                                || Panel != PanelKind.None
                                // 播放中只有「播放页」需要逐帧重绘（歌词滚动、封面呼吸）。
                                // 主页上播放时整帧重绘是纯浪费 —— 主页唯一会动的就是底部进度条，
                                // 而签名里已经带了 (int)(Engine.PositionSec * 4)，每 0.25s 自动刷一次就够。
                                // 之前这里不看 View，导致主页一边播放一边每帧全量重画（实测 stage 62ms / 14fps）。
                                || (Engine.State == PlayState.Playing && View == ViewMode.Now)
                                || Engine.State == PlayState.Opening
                                || Seeking || _dragSeek || _dragVol || _shelfDragging
                                || _barPressed || Math.Abs(_barPressT) > 0.0006f || Math.Abs(_barPressVel) > 0.003f
                                || _nyDynamic;
            var eG = e.Graphics;
            string sigNow = null;
            if (!dynamicFrame)
            {
                sigNow = PaintSignature();
                if (_backBuf != null && sigNow == _paintSig)
                {
                    // 命中：界面完全没变，上一帧的位图就是本帧结果，连 Hits 都还留着。
                    eG.DrawImageUnscaled(_backBuf, 0, 0);
                    LayoutSearchBox();
                    return;
                }
            }
            _paintSig = sigNow;   // 动画帧恒为 null，下一帧一定重画

            Hits.Clear();
            var swAll = System.Diagnostics.Stopwatch.StartNew();
            var g = eG;
            Pen2.SetQuality(g);

            var full = new Rectangle(0, 0, VW, VH);
            if (full.Width <= 0 || full.Height <= 0) return;
            Bitmap bmp = null;
            try
            {
                // 后台位图按真实客户区像素分配，绘制时用 ScaleTransform 把逻辑坐标放大到像素，
                // 这样上屏 DrawImageUnscaled 是 1:1 拷贝，且放大后的字体直接按目标像素光栅化（不发虚）。
                int bw = Math.Max(1, ClientSize.Width);
                int bh = Math.Max(1, ClientSize.Height);
                if (_backBuf == null || _backBuf.Width != bw || _backBuf.Height != bh)
                {
                    if (_backBuf != null) _backBuf.Dispose();
                    _backBuf = new Bitmap(bw, bh);
                }
                bmp = _backBuf;
            }
            catch (Exception exAlloc)
            {
                // 低内存时连全屏后台位图都分配不出来：直接在屏幕上画底色，绝不让异常逃出 OnPaint
                _paintFail++;
                if (_paintFail <= 4 || _paintFail % 200 == 0)
                    Log.Warn("后台位图分配失败（第 " + _paintFail + " 次）：" + exAlloc.GetType().Name + " " + exAlloc.Message);
                try { eG.Clear(Theme.Bg); } catch { }
                return;
            }
            try
            {
                using (var gg = Graphics.FromImage(bmp))
                {
                    Pen2.SetQuality(gg);
                    // 整窗等比缩放：所有排版继续使用 1180×720 基准附近的逻辑坐标，
                    // 在这里统一放大到真实像素，文字/图标/面板随窗口一起变大。
                    gg.ScaleTransform(_uiScale, _uiScale);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    // viz 也必须包 Guard：它在 OnPaint 最前面，一旦抛异常整帧就断在这里，
                    // 后面所有 AddHit 都注册不上 —— 表现是"全软件点击都没反应"。
                    // 可视化只在播放页渲染：主页/列表页时它会被整个盖住，白烧 30ms/帧（主页 12fps 的元凶）
                    // 注意：这里必须先清屏再让 viz 画背景。以前只有"非播放页"才 Clear，
                    // 播放页完全依赖 Viz.PaintBackground 覆盖整屏；一旦它画的比屏幕小、
                    // 或者当前块没画满，bmp 里就会留着上一次（可能是首页）的画面 ——
                    // 表现就是"顶栏和播放条在动、中间那块画面卡死不刷新"。
                    gg.Clear(Theme.Bg);
                    if (Viz != null && View == ViewMode.Now)
                        Guard(gg, "viz", delegate { Viz.PaintBackground(gg, full); });
                    _profViz += sw.Elapsed.TotalMilliseconds;

                    // 分块隔离：任何一块抛异常只丢这一块，其它照常画。
                    // GDI+ 的异常一旦冒到 WinForms 就会画白底红叉，而"整帧清黑"会让界面闪烁，
                    // 所以这里逐块 try/catch，出问题只记日志、不清屏、保留上一帧。
                    sw.Restart(); Guard(gg, "stage", delegate { PaintStage(gg); });
                    double stageMs = sw.Elapsed.TotalMilliseconds;
                    _profStage += stageMs;
                    if (stageMs > 300) Log.Warn("慢绘制 stage " + stageMs.ToString("0") + "ms view=" + View
                        + " home=" + HomeCards.Count + " tracks=" + Tracks.Count + " panel=" + Panel);
                    // 全屏时隐藏自绘标题栏与播放条，让画面占满整块屏幕（画面本身按比例缩放，不拉伸）
                    if (!_fullScreen)
                    {
                        sw.Restart(); Guard(gg, "top", delegate { PaintTopBar(gg); });
                        double topMs = sw.Elapsed.TotalMilliseconds;
                        _profTop += topMs;
                        if (topMs > 300) Log.Warn("慢绘制 top " + topMs.ToString("0") + "ms");
                        sw.Restart(); Guard(gg, "player", delegate { PaintPlayerBar(gg); });
                        double playerMs = sw.Elapsed.TotalMilliseconds;
                        _profPlayer += playerMs;
                        if (playerMs > 300) Log.Warn("慢绘制 player " + playerMs.ToString("0") + "ms");
                    }
                    sw.Restart(); Guard(gg, "panels", delegate { PaintPanels(gg); });
                    double panelsMs = sw.Elapsed.TotalMilliseconds;
                    _profPanels += panelsMs;
                    if (panelsMs > 300) Log.Warn("慢绘制 panels " + panelsMs.ToString("0") + "ms");
                    sw.Restart(); Guard(gg, "eqdevice", delegate { PaintEqDevicePicker(gg); });
                    sw.Restart(); Guard(gg, "searchhist", delegate { PaintSearchHistory(gg); });
                    sw.Restart(); Guard(gg, "modemenu", delegate { PaintModeMenu(gg); });
                    sw.Restart(); Guard(gg, "boot", delegate { PaintBoot(gg); PaintToast(gg); }); sw.Stop();
                    // 插件叠加层画在最上层（时钟、歌名跑马灯之类），插件自己决定画什么
                    Guard(gg, "plugoverlay", delegate { PaintPluginOverlays(gg, full); });
                    // 元旦隐藏彩蛋：只在 12/31 23:59 ~ 1/1 全天有内容，平时这里只做一次空判断
                    Guard(gg, "newyear", delegate { PaintNewYear(gg); });
                    _profTotal = swAll.Elapsed.TotalMilliseconds;
                    _profSum += _profTotal; _profN++; if (_profTotal > _profMax) _profMax = _profTotal;
                }
            }
            catch (Exception ex)
            {
                // GDI+ 只要抛过一次异常，同一个 Graphics 后面就全废了，绝不能让它冒到 WinForms 去画红叉。
                // 这里自己兜底成一张"最小可用"的画面，下一帧多半就恢复正常了。
                // 外边这一层只兜 viz/背景这种整帧级的意外：不清屏、不显示提示，保留上一帧画面。
                _paintFail++;
                if (_paintFail <= 4 || _paintFail % 200 == 0)
                    Log.Warn("界面重绘出错（第 " + _paintFail + " 次）：" + ex.GetType().Name + " " + ex.Message);
                if (ex is OutOfMemoryException) { try { GC.Collect(); } catch { } }
            }
            // 上屏单独兜底：低内存时连 blit 都可能抛 OOM，一旦逃出 OnPaint 就会被 WinForms
            // 画成白屏/红叉并停止后续重绘。这里失败就直接清成底色，下一帧再试。
            try
            {
                g.DrawImageUnscaled(bmp, 0, 0);
            }
            catch (Exception exBlit)
            {
                _paintFail++;
                if (_paintFail <= 4 || _paintFail % 200 == 0)
                    Log.Warn("画面上屏失败（第 " + _paintFail + " 次）：" + exBlit.GetType().Name + " " + exBlit.Message);
                try { eG.Clear(Theme.Bg); } catch { }
            }

            LayoutSearchBox();
        }

        /// <summary>当前显示的插件页面 id（null 表示没在插件页）。</summary>
        public string PluginViewId;

        /// <summary>画插件提供的整屏页面（IViewPlugin.PaintView）。</summary>
        private void PaintPluginView(Graphics g, Rectangle r)
        {
            using (var bg = new SolidBrush(Theme.Bg)) g.FillRectangle(bg, r);

            var pages = MVPlayerNative.Core.PluginManager.OfType<MVPlayerNative.Core.IViewPlugin>();
            if (pages.Count == 0) return;

            // 找当前 id；没有就取第一个
            object page = null;
            string wantName = null, wantId = PluginViewId;
            for (int i = 0; i < pages.Count; i++)
            {
                string[] ids = null, names = null;
                try { ids = pages[i].ViewIds; names = pages[i].ViewNames; } catch { }
                if (ids == null || ids.Length == 0) continue;
                for (int k = 0; k < ids.Length; k++)
                {
                    if (wantId == null || ids[k] == wantId)
                    {
                        page = pages[i];
                        PluginViewId = ids[k];
                        wantId = ids[k];
                        wantName = (names != null && k < names.Length) ? names[k] : ids[k];
                        break;
                    }
                }
                if (page != null) break;
            }
            if (page == null) return;
            if (wantName == null) wantName = PluginViewId;

            // 标题
            Pen2.Text(g, wantName, Pen2.Ui(19f, FontStyle.Bold), Theme.Text, r.X + 34, r.Y + 18);
            Pen2.Line(g, r.X + 34, r.Y + 48, r.Right - 34, r.Y + 48, Theme.LineSoft);

            var body = new Rectangle(r.X + 34, r.Y + 60, r.Width - 68, r.Height - 78);
            try
            {
                if (_ovFrame == null) _ovFrame = new MVPlayerNative.Core.VizFrame();
                FillFrame(_ovFrame, body);
                ((MVPlayerNative.Core.IViewPlugin)page).PaintView(PluginViewId, g, body, _ovFrame);
            }
            catch (Exception ex)
            {
                MVPlayerNative.Core.Log.Warn("[plugin-view] 绘制失败：" + ex.Message);
                Pen2.Text(g, "这个页面出错了：" + ex.Message, Pen2.Ui(12f), Theme.TextDim, body.X, body.Y);
            }
        }

        /// <summary>把当前状态打包成 VizFrame 交给插件叠加层。帧对象复用，不每帧 new。</summary>
        private MVPlayerNative.Core.VizFrame _ovFrame;

        /// <summary>把当前状态灌进 VizFrame（叠加层和插件页面共用）。</summary>
        private void FillFrame(MVPlayerNative.Core.VizFrame f, Rectangle area)
        {
            f.Time = (float)(Environment.TickCount / 1000.0);
            var sp = Spec;
            if (sp != null)
            {
                f.Energy = sp.Energy;
                f.Bass = sp.Bass;
                f.Mid = sp.Mid;
                f.Treble = sp.Treble;
                f.Beat = sp.Beat;
                f.Bpm = sp.Bpm;
                if (sp.Level8 != null) System.Array.Copy(sp.Level8, f.Level8, System.Math.Min(8, sp.Level8.Length));
            }
            f.Cover = Now != null ? Now.CoverImage : null;
            f.Tint = AccentColor();
            f.Width = area.Width;
            f.Height = area.Height;
        }

        private void PaintPluginOverlays(Graphics g, Rectangle full)
        {
            if (!MVPlayerNative.Core.PluginManager.HasOverlays) return;
            // 面板打开时右上角会被抽屉盖住，叠加层画上去就是"时钟压在面板标题上"，直接跳过
            if (Panel != PanelKind.None) return;
            // 叠加层是给播放可视化舞台用的（时钟/节拍点压在画面右上角）。
            // 主页右上角本来就有大时钟+日期，叠加层再画一个小号「· HH:mm」会直接叠在大时钟上方；
            // 歌单页/插件页也不是可视化舞台，同样不画，避免压住页面右上角内容。
            if (View != ViewMode.Now) return;
            if (_ovFrame == null) _ovFrame = new MVPlayerNative.Core.VizFrame();
            var f = _ovFrame;
            FillFrame(f, full);
            MVPlayerNative.Core.PluginManager.PaintOverlays(g, full, f);
        }

        private int _paintFail;

        public double _profViz, _profStage, _profTop, _profPlayer, _profPanels, _profTotal;
        /// <summary>stage 内部分项：封面模糊底图 / 暗色遮罩 / PaintNow（封面卡+歌词+文案）。</summary>
        public double _profBackdrop, _profVeil, _profNow;
        /// <summary>PaintNow 内部分项：封面卡 / 文字 / 歌词。</summary>
        public double _profVinyl, _profTexts, _profLyrics;
        /// <summary>封面卡内部分项：呼吸光 / 旋转环 / 封面图。</summary>
        public double _profGlow, _profRing, _profCoverImg;
        /// <summary>顶栏内部分项：底图 / 品牌 / 标签 / 图标 / 头像 / 窗口按钮 / 搜索框。</summary>
        public double _profTopBg, _profTopBrand, _profTopTabs, _profTopIcons, _profTopAv, _profTopWin, _profTopSearch;
        public double _profSum, _profMax; public int _profN;
        /// <summary>只取栈的前两行（文件名+方法名），够定位又不刷屏。</summary>
        private readonly System.Collections.Generic.Dictionary<string, int> _guardLog = new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>单块绘制的异常隔离：抛了只记日志，绝不清屏、绝不冒到 WinForms。</summary>
        private void Guard(Graphics g, string name, Action a)
        {
            try { a(); }
            catch (Exception ex)
            {
                // 某一块画到一半抛异常时，它可能已经改过 clip / transform 却没来得及还原，
                // 后续几块就会画到错位置（例如顶栏跑到画面中间）。这里强制复位，
                // 并恢复整窗缩放矩阵，不能直接 ResetTransform 成 1:1。
                try
                {
                    if (g != null)
                    {
                        g.ResetClip();
                        g.ResetTransform();
                        if (_uiScale != 1f) g.ScaleTransform(_uiScale, _uiScale);
                    }
                }
                catch { }
                string k = "g:" + name;
                if (!_guardLog.ContainsKey(k)) _guardLog[k] = 0;
                _guardLog[k]++;
                int n = _guardLog[k];
                if (n <= 3 || n % 200 == 0)
                    Log.Warn("绘制块 " + name + " 出错（第 " + n + " 次）：" + ex.GetType().Name + " " + ex.Message
                        + "  @ " + CutStack(ex.StackTrace));
                // 3D 舞台 OOM 时启用原有熔断；插件绘制异常由插件管理器隔离。
                if (name == "stage" && ex is OutOfMemoryException)
                {
                    try { Stage3DView.NotifyOom(); } catch { }
                    try { GC.Collect(); } catch { }
                }
            }
        }

        private static string CutStack(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] ls = s.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string r = "";
            for (int i = 0; i < ls.Length && i < 4; i++) r += (i > 0 ? " <- " : "") + ls[i].Trim();
            return r;
        }
        // 歌词当前行的字形路径缓存：文字没变就不重建（AddString 是每帧最贵的一步）
        private GraphicsPath _lyPath; private string _lyPathKey;

        // ================= 顶栏 =================

        private Bitmap _topBg;
        private int _topBgW = -1;
        private int _topBgVer = -1;

        private Bitmap _avBmp;
        private int _avSrc, _avSize;

        /// <summary>32×32 头像缩略图缓存：原图很大，每帧缩放开销极高。</summary>
        private Bitmap AvatarCached(Image img, int size)
        {
            if (img == null || size <= 0) return null;
            int src = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(img);
            if (_avBmp != null && _avSrc == src && _avSize == size) return _avBmp;
            try
            {
                var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var gg = Graphics.FromImage(bmp))
                {
                    gg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    gg.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    gg.DrawImage(img, new Rectangle(0, 0, size, size));
                }
                var old = _avBmp;
                _avBmp = bmp; _avSrc = src; _avSize = size;
                if (old != null) old.Dispose();
                return _avBmp;
            }
            catch { return null; }
        }

        /// <summary>交给玻璃面板插件（如官方液态玻璃）绘制面板底；未启用/插件缺失/关闭设置返回 false。</summary>
        private bool PaintGlassSurface(Graphics g, string slot, Rectangle rect, int radius,
            Color tint, float press, float tintMix, float opacity = 1f)
        {
            if (St == null || !St.Glass || _backBuf == null) return false;
            var surface = new MVPlayerNative.Core.GlassSurface();
            surface.Slot = slot;
            surface.Bounds = rect;
            surface.Radius = radius;
            surface.UiScale = _uiScale;
            surface.Tint = tint;
            surface.Press = press;
            surface.TintMix = tintMix;
            surface.Opacity = opacity;
            return MVPlayerNative.Core.PluginManager.PaintGlass(g, _backBuf, surface);
        }

        private void PaintTopBar(Graphics g)
        {
            var swT = System.Diagnostics.Stopwatch.StartNew();
            int W = VW;
            const int H = Theme.TopBarH;

            // 液态玻璃模式下顶栏本身是一条悬浮玻璃胶囊（由官方液态玻璃插件绘制）：
            // 采样顶栏背后的真实画面，边缘折射/色散/高光，控件全部压在玻璃上；
            // 未启用插件或关掉“液态玻璃”开关时仍用原来的静态渐变缓存。
            bool topGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                var dock = new Rectangle(4, 4, W - 8, H - 8);
                int dockRad = (H - 8) / 2;
                bool lightTop = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color topTint = lightTop
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.38f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                topGlass = PaintGlassSurface(g, "top", dock, dockRad, topTint, 0f,
                    lightTop ? 0.52f : 0.36f);
                if (topGlass)
                {
                    Pen2.StrokeRound(g, dock, dockRad, Theme.White(lightTop ? 66 : 50), 1f);
                    Pen2.StrokeRound(g, new Rectangle(dock.X + 2, dock.Y + 2, dock.Width - 4, dock.Height - 4),
                        dockRad - 2, Theme.White(12), 1f);
                }
            }
            if (!topGlass && (_topBg == null || _topBgW != W || _topBgVer != Theme.Version))
            {
                if (_topBg != null) _topBg.Dispose();
                _topBg = new Bitmap(W, H + 10, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var gg2 = Graphics.FromImage(_topBg))
                using (var lg = new LinearGradientBrush(new Rectangle(0, 0, W, H + 10),
                           Color.FromArgb(150, 5, 6, 9), Color.FromArgb(0, 5, 6, 9), 90f))
                {
                    gg2.FillRectangle(lg, 0, 0, W, H + 10);
                }
                _topBgW = W;
                _topBgVer = Theme.Version;
                g.DrawImageUnscaled(_topBg, 0, 0);
                Pen2.Line(g, 0, H - 0.5f, W, H - 0.5f, Theme.White(20));
            }
            else if (!topGlass)
            {
                g.DrawImageUnscaled(_topBg, 0, 0);
                Pen2.Line(g, 0, H - 0.5f, W, H - 0.5f, Theme.White(20));
            }
            _profTopBg += swT.Elapsed.TotalMilliseconds;
            swT.Restart();

            // ---- 品牌 ----
            float bx = Pad + 2;
            Color accent = AccentColor();
            Pen2.DrawGlow(g, accent, bx + 7, H / 2f, 16, 0.75f);
            g.FillEllipse(Pen2.B(accent), bx + 2, H / 2f - 5, 10, 10);
            Pen2.TextL(g, "MVPlayer", Pen2.Ui(15f, FontStyle.Bold), Theme.Text,
                new RectangleF(bx + 20, 0, 160, H));
            _profTopBrand += swT.Elapsed.TotalMilliseconds;
            swT.Restart();

            // ---- 平台标签 ----
            float tx = bx + 210;
            // tab 列表动态生成：内置四平台 + 插件注册的数据源
            var srcList = Src.Searchable;
            var tabs = new string[srcList.Length + 1];
            tabs[0] = Src.All;
            for (int ti = 0; ti < srcList.Length; ti++) tabs[ti + 1] = srcList[ti];
            for (int i = 0; i < tabs.Length; i++)
            {
                string s = tabs[i];
                bool sel = SrcTab == s;
                // 宽度按标签实际字宽算：插件源的显示名长度不确定，写死会把名字裁掉
                string lab0 = Theme.SourceLabel(s);
                float tw = 8f + lab0.Length * 13.5f;
                if (s == Src.All) tw = 46f;
                if (tw < 44f) tw = 44f;
                if (tw > 96f) tw = 96f;
                var r = new Rectangle((int)tx, 14, (int)tw, 28);
                bool hov = Hover(r) && Panel == PanelKind.None;
                if (sel)
                {
                    Pen2.FillRound(g, r, 14, Theme.Alpha(Theme.SourceColor(s == Src.All ? Src.NetEase : s), 44));
                    Pen2.TextC(g, Theme.SourceLabel(s), Pen2.Ui(12.5f, FontStyle.Bold),
                        s == Src.All ? Theme.Text : Theme.SourceColor(s), r);
                }
                else
                {
                    if (hov) Pen2.FillRound(g, r, 14, Theme.Alpha(Color.White, 8));
                    Pen2.TextC(g, Theme.SourceLabel(s), Pen2.Ui(12.5f),
                        hov ? Theme.TextSoft : Theme.TextDim, r);
                }
                AddHit(r, delegate { SrcTab = s; St.LastSrc = s; if (!string.IsNullOrEmpty(Query)) DoSearch(Query); }, Theme.SourceLabel(s) + " 搜索");
                tx += tw + 4;
            }
            _tabsEnd = tx;
            _profTopTabs += swT.Elapsed.TotalMilliseconds;
            swT.Restart();

            // ---- 右侧按钮组 ----
            int rightEdge = W - Theme.WinBtnW * 3 - 8;
            float bw = 34, gap = 2;
            string[] icons = { "⌂", "✦", "文", "☰", "EQ", "◫", "⚙" };
            string[] tips = { "首页", "可视化预设", "歌词开关", "播放队列", "调音台", "插件", "设置" };
            PanelKind[] kinds = { PanelKind.None, PanelKind.Preset, PanelKind.None, PanelKind.Queue, PanelKind.Mixer, PanelKind.Plugins, PanelKind.Settings };
            float totalW = icons.Length * bw + (icons.Length - 1) * gap;
            float startX = rightEdge - totalW - 6;

            for (int i = 0; i < icons.Length; i++)
            {
                var r = new Rectangle((int)(startX + i * (bw + gap)), 11, (int)bw, 34);
                bool hov = Hover(r);
                bool active = kinds[i] != PanelKind.None && Panel == kinds[i];
                if (icons[i] == "文" && LyricVisible) active = true;
                if (active) Pen2.FillRound(g, r, 10, Theme.Alpha(Theme.AccentNow, 40));
                else
                {
                    float ha = HoverA(r);
                    if (ha > 0.01f) Pen2.FillRound(g, r, 10, Theme.Alpha(Color.White, (int)(12 * ha)));
                }
                float ht = hov ? HoverA(r) : 0f;
                Color ic = active ? Theme.AccentNow : Pen2.Lerp(Theme.TextSoft, Theme.Text, ht);
                if (icons[i] == "EQ") Pen2.TextC(g, "EQ", Pen2.Ui(9.5f, FontStyle.Bold), ic, r);
                else Pen2.TextC(g, icons[i], Pen2.Icon(15f), ic, r);
                int k = i;
                AddHit(r, delegate { OnTopButton(k, kinds); }, tips[i]);
            }
            _profTopIcons += swT.Elapsed.TotalMilliseconds;
            swT.Restart();

            // ---- 用户头像 ----
            var av = new Rectangle((int)startX - 44, 12, 32, 32);
            var acc = CurrentAccount();
            if (acc != null && acc.Logged)
            {
                if (acc.AvatarImage != null)
                {
                    // 头像原图动辄 500×500，以前每帧 g.DrawImage(img, av) 把它缩到 32×32
                    // 做一次高质量重采样 —— 顶栏 24ms 里光这一个头像就占 17ms。
                    var avBmp = AvatarCached(acc.AvatarImage, av.Width);
                    if (avBmp != null)
                    {
                        g.SetClip(Pen2.RoundRect(av, 16));
                        g.DrawImageUnscaled(avBmp, av.X, av.Y);
                        g.ResetClip();
                    }
                }
                else
                {
                    Pen2.FillRound(g, av, 16, Theme.Alpha(Theme.SourceColor(acc.Source), 200));
                    Pen2.TextC(g, (acc.Name != null && acc.Name.Length > 0) ? acc.Name.Substring(0, 1) : "?",
                        Pen2.Ui(14f, FontStyle.Bold), Color.White, av);
                }
                if (Hover(av) && !UserMenu && Panel == PanelKind.None)
                {
                    Pen2.StrokeRound(g, av, 16, Theme.Alpha(Theme.AccentNow, 180), 1.5f);
                    ShowTip(g, av, acc.Source.ToUpper() + " · " + acc.Name);
                }
            }
            else
            {
                Pen2.FillRound(g, av, 16, Theme.Alpha(Color.White, 12));
                Pen2.TextC(g, "登", Pen2.Ui(13f), Theme.TextDim, av);
                if (Hover(av)) Pen2.StrokeRound(g, av, 16, Theme.Line, 1f);
            }
            AddHit(av, delegate
            {
                if (acc != null && acc.Logged)
                {
                    bool open = !UserMenu;
                    UserMenu = open;
                    if (open)
                    {
                        // 打开头像菜单时收起右侧抽屉，避免两层浮层同时出现、菜单项被抽屉遮罩挡住点击
                        Panel = PanelKind.None;
                        ModeMenuOpen = false;
                    }
                }
                else TogglePanel(PanelKind.Login);
            }, "登录 / 账号");
            _profTopAv += swT.Elapsed.TotalMilliseconds;
            swT.Restart();

            // ---- 用户菜单（已登录时点头像弹出，带展开/收起过渡） ----
            if (acc != null && acc.Logged && (UserMenu || _userMenuAnim > 0.01f))
            {
                bool interactive = UserMenu;
                float mt = Ease.OutCubic(Ease.Clamp01(_userMenuAnim));
                int op = (int)(255 * mt);
                if (interactive)
                {
                    var full = new Rectangle(0, 0, W, VH);
                    AddDismissHit(full, delegate { UserMenu = false; });
                }
                int mw = 196;
                int mTop = av.Bottom + 6 - (int)((1f - mt) * 14f);
                var mr = new Rectangle(av.Right - mw, mTop, mw, 28 + 3 * 34);
                Pen2.Shadow(g, mr, 12f, (int)(90 * mt), 5);
                bool menuGlass = false;
                if (St != null && St.Glass && _backBuf != null)
                {
                    bool lightMenu = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                    Color menuTint = lightMenu
                        ? Theme.Blend(Theme.BgLift, Color.White, 0.38f)
                        : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                    menuGlass = PaintGlassSurface(g, "menu", mr, 12, menuTint, 0f,
                        lightMenu ? 0.54f : 0.40f, mt);
                    if (menuGlass) Pen2.StrokeRound(g, mr, 12f, Theme.Alpha(Theme.Line, op), 1f);
                }
                if (!menuGlass)
                {
                    Pen2.FillRound(g, mr, 12f, Theme.Alpha(Theme.SurfaceElevated, op));
                    Pen2.StrokeRound(g, mr, 12f, Theme.Alpha(Theme.Line, op), 1f);
                }

                // 抬头：账号名 + 平台来源徽标（徽标带平台文字，并且给姓名让出宽度，绝不重叠）
                string srcLab = Theme.SourceLabel(acc.Source);
                float badgeW = Math.Max(34f, 14f + srcLab.Length * 10f);
                var badge = new RectangleF(mr.Right - badgeW - 10, mr.Y + 7, badgeW, 16);
                var head = new RectangleF(mr.X + 12, mr.Y + 4, mr.Width - 24 - badgeW - 8, 22);
                Pen2.TextL(g, Pen2.Ellipsis(g, acc.Name, Pen2.Ui(11.5f, FontStyle.Bold), head.Width),
                    Pen2.Ui(11.5f, FontStyle.Bold), Theme.Alpha(Theme.Text, op), head);
                Pen2.FillRound(g, badge, 8, Theme.Alpha(Theme.SourceColor(acc.Source), (int)(46 * mt)));
                Pen2.StrokeRound(g, badge, 8, Theme.Alpha(Theme.SourceColor(acc.Source), (int)(110 * mt)), 1f);
                Pen2.TextC(g, srcLab, Pen2.Ui(9f, FontStyle.Bold), Theme.Alpha(Theme.SourceColor(acc.Source), op), badge);

                string[] items = { "刷新资料", "切换账号", "退出登录" };
                for (int i = 0; i < items.Length; i++)
                {
                    var ir = new Rectangle(mr.X + 6, mr.Y + 28 + i * 34, mr.Width - 12, 30);
                    bool hov = interactive && Hover(ir);
                    float irT = hov ? HoverA(ir) : 0f;
                    if (irT > 0.01f) Pen2.FillRound(g, ir, 8f, Theme.Alpha(Color.White, (int)(10 * irT * mt)));
                    Color tc = i == 2
                        ? Theme.Alpha(Theme.DangerText, op)
                        : Pen2.Lerp(Theme.Alpha(Theme.TextSoft, op), Theme.Alpha(Theme.Text, op), irT);
                    Pen2.TextL(g, items[i], Pen2.Ui(12.5f), tc, ir, 10f);
                    int k = i;
                    if (interactive) AddHit(ir, delegate { OnUserMenu(k); }, null);
                }
            }

            // ---- 窗口按钮：铺满顶栏高度，图标在 56px 顶栏里真正垂直居中 ----
            var fsR = new Rectangle(W - Theme.WinBtnW * 3, 0, Theme.WinBtnW, H);
            var minR = new Rectangle(W - Theme.WinBtnW * 2, 0, Theme.WinBtnW, H);
            var clsR = new Rectangle(W - Theme.WinBtnW, 0, Theme.WinBtnW, H);

            var fsHover = new Rectangle(fsR.X + (fsR.Width - 26) / 2, (H - 26) / 2, 26, 26);
            if (Hover(fsR)) g.FillEllipse(Pen2.B(Theme.White(30)), fsHover);
            Color fsC = Hover(fsR) ? Theme.Text : Theme.TextDim;
            {
                float fcx = fsR.X + fsR.Width / 2f, fcy = H / 2f;
                float hs = 5f, len = 3.4f;
                using (var pen = new Pen(fsC, 1.35f))
                {
                    pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    // 四角朝外的全屏框：只画四个 L 形角标，比字体符号更清晰
                    g.DrawLine(pen, fcx - hs, fcy - hs, fcx - hs + len, fcy - hs);
                    g.DrawLine(pen, fcx - hs, fcy - hs, fcx - hs, fcy - hs + len);
                    g.DrawLine(pen, fcx + hs, fcy - hs, fcx + hs - len, fcy - hs);
                    g.DrawLine(pen, fcx + hs, fcy - hs, fcx + hs, fcy - hs + len);
                    g.DrawLine(pen, fcx - hs, fcy + hs, fcx - hs + len, fcy + hs);
                    g.DrawLine(pen, fcx - hs, fcy + hs, fcx - hs, fcy + hs - len);
                    g.DrawLine(pen, fcx + hs, fcy + hs, fcx + hs - len, fcy + hs);
                    g.DrawLine(pen, fcx + hs, fcy + hs, fcx + hs, fcy + hs - len);
                }
            }
            AddHit(fsR, ToggleFullScreen, "全屏（F11）");

            var minHover = new Rectangle(minR.X + (minR.Width - 26) / 2, (H - 26) / 2, 26, 26);
            if (Hover(minR)) g.FillEllipse(Pen2.B(Theme.White(30)), minHover);
            Pen2.TextC(g, "–", Pen2.Ui(15f), Hover(minR) ? Theme.Text : Theme.TextDim, minR);
            AddHit(minR, MinimizeApp, "最小化");

            var clsHover = new Rectangle(clsR.X + (clsR.Width - 26) / 2, (H - 26) / 2, 26, 26);
            if (Hover(clsR)) g.FillEllipse(Pen2.B(Color.FromArgb(220, 220, 60, 60)), clsHover);
            Pen2.TextC(g, "×", Pen2.Ui(16f), Hover(clsR) ? Color.White : Theme.TextDim, clsR);
            AddHit(clsR, CloseApp, "关闭");
            _profTopWin += swT.Elapsed.TotalMilliseconds;
            swT.Restart();

            // ---- 搜索框 ----
            PaintSearchBox(g);
            _profTopSearch += swT.Elapsed.TotalMilliseconds;
        }

        private void OnTopButton(int i, PanelKind[] kinds)
        {
            UserMenu = false;
            ModeMenuOpen = false;
            if (i == 0) { Panel = PanelKind.None; View = ViewMode.Home; }
            else if (i == 1) TogglePanel(PanelKind.Preset);
            else if (i == 2) { LyricVisible = !LyricVisible; Toast(LyricVisible ? "歌词已显示" : "歌词已隐藏"); }
            else TogglePanel(kinds[i]);
        }

        /// <summary>已登录时点头像弹出的三项菜单。</summary>
        private void OnUserMenu(int idx)
        {
            UserMenu = false;
            if (idx == 0)
            {
                RefreshAllAccounts();
                Toast("正在刷新账号资料…");
            }
            else if (idx == 1)
            {
                Panel = PanelKind.Login;
            }
            else
            {
                // 不一次性全退：打开登录面板，让用户在四张卡上逐个选择退出哪个平台
                CancelQr();
                Panel = PanelKind.Login;
                Toast("在下面选择要退出登录的平台");
            }
        }

        private void PaintSearchBox(Graphics g)
        {
            int W = VW;
            int rightEdge = W - Theme.WinBtnW * 3 - 8;
            float startX = rightEdge - (6 * 34 + 5 * 2) - 6 - 44;
            // 搜索框右边界要让开用户头像（头像在 startX-44，宽 32）。
            // 原来按 startX-12 算，搜索框一直怼到头像上，可点击的 Edit 控件把头像盖住，
            // 点头像只会让搜索框获得焦点，登录面板根本打不开。
            float sx = startX - 44 - 12 - 340;
            // 左边界不能越过平台标签区，否则最后一个"汽水"会被搜索框压住
            float minSx = _tabsEnd + 14;
            if (sx < minSx) sx = minSx;
            float sw = startX - 44 - 12 - sx;
            // 宁可窄也不回头压标签：sx 已经卡在标签区右侧，这里只兜个最小可用宽度
            if (sw < 90) sw = 90;
            SearchBoxRect = new Rectangle((int)sx, 12, (int)sw, 32);

            var r = SearchBoxRect;
            bool focused = _searchBox != null && _searchBox.Focused;
            bool boxGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightBox = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color boxTint = lightBox
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.38f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                boxGlass = PaintGlassSurface(g, "searchbox", r, 16, boxTint, 0f, lightBox ? 0.5f : 0.34f, 0.92f);
            }
            if (!boxGlass) Pen2.FillRound(g, r, 16, Color.FromArgb(20, 25, 36));
            Pen2.StrokeRound(g, r, 16, focused ? Theme.Alpha(Theme.AccentNow, 120) : Theme.Line, 1f);

            // U+2315「⌕」在 Segoe UI Symbol 里是“电话录音”，字形像 ρ 而非放大镜；
            // 直接矢量画一个圆环+斜柄，避免字体回退/码位歧义。
            float iconCx = r.X + 15.5f, iconCy = r.Y + 16f, iconR = 3.4f;
            using (var searchPen = new Pen(Theme.TextDim, 1.3f))
            {
                g.DrawEllipse(searchPen, iconCx - iconR, iconCy - iconR, iconR * 2f, iconR * 2f);
                g.DrawLine(searchPen, iconCx + iconR * 0.7f, iconCy + iconR * 0.7f,
                           iconCx + iconR * 1.55f, iconCy + iconR * 1.55f);
            }
            if (string.IsNullOrEmpty(Query) && !focused)
            {
                // 窄屏时搜索框会被平台标签挤得很窄，占位文案必须按宽度省略，
                // 否则“专辑…”会溢出搜索框、压到右侧头像或搜索模式胶囊。
                string ph = Pen2.Ellipsis(g, _searchMode == 1 ? "搜索歌单、合集…" : "搜索歌曲、歌手、专辑…",
                    Pen2.Ui(12.5f), Math.Max(30, r.Width - 34 - 10 - 54));
                Pen2.Text(g, ph, Pen2.Ui(12.5f), Theme.TextFaint, r.X + 34, r.Y + 8);
            }
            else if (!focused && !string.IsNullOrEmpty(Query))
            {
                // 未聚焦时由主窗体自绘已输入的搜索词，原生 TextBox 不显示（否则会盖住玻璃变成黑块）
                float inputW = Math.Max(30, r.Width - 34 - 10 - 54);
                string qShown = Pen2.Ellipsis(g, Query, Pen2.Ui(13f), inputW);
                var qClip = g.Save();
                try
                {
                    g.SetClip(new RectangleF(r.X + 34, r.Y + 4, inputW, r.Height - 8));
                    Pen2.Text(g, qShown, Pen2.Ui(13f), Theme.Text, r.X + 34, r.Y + 7);
                }
                finally { g.Restore(qClip); }
            }
            else if (focused && _searchBox != null)
            {
                // 聚焦时原生 TextBox 负责输入法/光标/选区；它的背景色采样自当前玻璃底色，
                // 不再用固定的深色方块盖在液态玻璃搜索框上。
                var inputRect = new Rectangle(r.X + 32, r.Y + 6, Math.Max(20, r.Width - 32 - 54), r.Height - 12);
                Color bg = SampleBackBufColor(inputRect, Color.FromArgb(20, 25, 36));
                Color cur = _searchBox.BackColor;
                if (Math.Abs(cur.R - bg.R) + Math.Abs(cur.G - bg.G) + Math.Abs(cur.B - bg.B) >= 3)
                    _searchBox.BackColor = bg;
                if (_searchBox.ForeColor != Theme.Text) _searchBox.ForeColor = Theme.Text;
            }

            // 搜索模式切换胶囊：歌曲 ⇄ 歌单（点击立刻切换，已有结果时自动按新模式重搜）
            var modeR = new Rectangle(r.Right - 50, r.Y + 5, 44, 22);
            bool mHov = Hover(modeR);
            bool plMode = _searchMode == 1;
            if (plMode) Pen2.FillRound(g, modeR, 11, Theme.Alpha(Theme.AccentNow, 62));
            else if (mHov) Pen2.FillRound(g, modeR, 11, Theme.Alpha(Color.White, 14));
            Pen2.StrokeRound(g, modeR, 11, plMode ? Theme.Alpha(Theme.AccentNow, 140) : Theme.Alpha(Color.White, 30), 1f);
            Pen2.TextC(g, plMode ? "歌单" : "歌曲", Pen2.Ui(10.5f, plMode ? FontStyle.Bold : FontStyle.Regular),
                plMode ? Theme.Text : (mHov ? Theme.TextSoft : Theme.TextDim), modeR);

            AddHit(r, delegate { FocusSearch(); }, "搜索");
            AddHit(modeR, ToggleSearchMode, plMode ? "搜索模式：歌单（点击切换到歌曲）" : "搜索模式：歌曲（点击切换到歌单）");
        }

        public Rectangle SearchBoxRect;

        /// <summary>采样当前帧后台位图在指定逻辑区域里的平均色，用于让原生 TextBox 背景与液态玻璃底色融合。</summary>
        private Color SampleBackBufColor(Rectangle logical, Color fallback)
        {
            try
            {
                if (_backBuf == null) return fallback;
                float s = _uiScale > 0.01f ? _uiScale : 1f;
                int x0 = (int)Math.Floor(logical.X * s);
                int y0 = (int)Math.Floor(logical.Y * s);
                int x1 = (int)Math.Ceiling(logical.Right * s);
                int y1 = (int)Math.Ceiling(logical.Bottom * s);
                x0 = Math.Max(0, Math.Min(_backBuf.Width - 1, x0));
                x1 = Math.Max(x0 + 1, Math.Min(_backBuf.Width, x1));
                y0 = Math.Max(0, Math.Min(_backBuf.Height - 1, y0));
                y1 = Math.Max(y0 + 1, Math.Min(_backBuf.Height, y1));
                long sr = 0, sg = 0, sb = 0;
                int n = 0;
                const int nx = 9, ny = 3;
                for (int iy = 0; iy < ny; iy++)
                {
                    int py = y0 + (int)((y1 - y0 - 1) * ((iy + 0.5f) / ny));
                    for (int ix = 0; ix < nx; ix++)
                    {
                        int px = x0 + (int)((x1 - x0 - 1) * ((ix + 0.5f) / nx));
                        Color c = _backBuf.GetPixel(px, py);
                        sr += c.R; sg += c.G; sb += c.B; n++;
                    }
                }
                if (n == 0) return fallback;
                return Color.FromArgb((int)(sr / n), (int)(sg / n), (int)(sb / n));
            }
            catch { return fallback; }
        }

        /// <summary>搜索框聚焦且输入为空时，在下方列出最近搜索记录（最多 12 条），
        /// 每条右侧 × 可单删，「清空」时整块文字化成粒子飘散（鸿蒙删除信息的消散动效）。</summary>
        private void PaintSearchHistory(Graphics g)
        {
            bool hasHist = St != null && St.History != null && St.History.Count > 0;
            bool want = _searchBox != null && _searchBox.Focused && string.IsNullOrEmpty(Query)
                && hasHist && Panel == PanelKind.None;
            bool keepFade = _searchHistAnim > 0.01f && (hasHist || _histParticles.Count > 0);
            if (!want && !keepFade)
            {
                _histRowSnaps.Clear();
                _histPanelRect = Rectangle.Empty;
                _histRowsRect = Rectangle.Empty;
                if (_histParticles.Count > 0) DrawHistoryParticles(g);
                return;
            }

            float ht = Ease.OutCubic(Ease.Clamp01(_searchHistAnim));
            var box = SearchBoxRect;
            int total = hasHist ? St.History.Count : 0;
            int n = Math.Min(12, total);
            const int rowH = 30;
            const int headH = 30;                 // .sr-history-head
            int w = Math.Max(box.Width, 420);     // 和搜索面板同宽
            if (box.X + w > VW - 16) w = VW - 16 - box.X;
            int panelH = n > 0 ? (headH + n * rowH + 8) : 22;
            var panel = new Rectangle(box.X, box.Bottom + 6 - (int)((1f - ht) * 14f), w, panelH);
            _histPanelRect = panel;

            bool prevSuppress = _suppressHits;
            if (!want) _suppressHits = true;
            try
            {
            Pen2.Shadow(g, panel, 14, 120, 5);
            // 液态玻璃面板（与搜索结果浮层同一色板）
            bool histGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightHist = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color hTint = lightHist
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.38f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                histGlass = PaintGlassSurface(g, "popover", panel, 14, hTint, 0f,
                    lightHist ? 0.56f : 0.40f, Math.Max(0.05f, ht));
            }
            if (!histGlass) Pen2.FillRound(g, panel, 14, Color.FromArgb((int)(247 * ht), 11, 15, 24));   // 同 #0b0f18
            Pen2.StrokeRound(g, panel, 14, Theme.Line, 1f);
            // 历史面板会叠在搜索浮层之上，先吞掉面板自身点击，避免点空白/标题穿透到下面的结果行。
            AddHit(panel, delegate { }, null, CursorKind.Default);

            if (n <= 0)
            {
                DrawHistoryParticles(g);
                return;
            }

            // ── .sr-history-head：左边「最近搜索」，右边「清空」 ──
            var headRect = new Rectangle(panel.X + 6, panel.Y + 4, panel.Width - 12, headH);
            Pen2.TextL(g, "最近搜索", Pen2.Ui(11.5f), Theme.TextDim, headRect, 8f);
            var clr = new Rectangle(headRect.Right - 56, headRect.Y + 3, 50, 24);
            if (Hover(clr)) Pen2.FillRound(g, clr, 6, Theme.White(20));
            Pen2.TextC(g, "清空", Pen2.Ui(11f), Theme.TextDim, clr);
            AddHit(clr, ClearSearchHistoryAnimated, "清空搜索历史（粒子飘散）");

            var snaps = new List<KeyValuePair<Rectangle, string>>(n);
            for (int i = 0; i < n; i++)
            {
                string kw = St.History[i];
                var row = new Rectangle(panel.X + 4, panel.Y + 4 + headH + i * rowH, panel.Width - 8, rowH);

                // 悬停高亮
                bool hot = row.Contains(MousePos);
                if (hot) Pen2.FillRound(g, row, 7, Theme.Alpha(Theme.AccentNow, 26));

                Pen2.TextC(g, "🕘", Pen2.Icon(12f), Color.FromArgb(140, 200, 210, 225),
                    new Rectangle(row.X + 6, row.Y, 26, rowH));   // .sr-history-item 的 🕘
                Pen2.TextL(g, Pen2.Ellipsis(g, kw, Pen2.Ui(12f), row.Width - 70), Pen2.Ui(12f),
                          Theme.TextSoft, new RectangleF(row.X + 28, row.Y, row.Width - 70, rowH));

                // 右侧删除按钮
                var del = new Rectangle(row.Right - 26, row.Y + 5, 20, 20);
                if (Hover(del)) Pen2.FillRound(g, del, 10, Theme.White(18));
                Pen2.TextC(g, "×", Pen2.Ui(13f), hot ? Theme.TextSoft : Theme.TextDim, del);

                int idx = i;
                string captured = kw;
                AddHit(new Rectangle(row.X, row.Y, row.Width - 28, row.Height), delegate
                {
                    if (_searchBox != null) _searchBox.Text = captured;
                    _pendingQuery = captured;
                    Query = captured;
                    RememberSearch(captured);
                    DoSearch(captured);
                }, "历史：" + captured);

                AddHit(del, delegate { DeleteSearchHistoryAt(idx); }, "删除记录");

                snaps.Add(new KeyValuePair<Rectangle, string>(row, kw));
            }
            _histRowSnaps.Clear();
            _histRowSnaps.AddRange(snaps);
            _histRowsRect = new Rectangle(panel.X + 4, panel.Y + 4 + headH, panel.Width - 8, n * rowH);
            }
            finally { _suppressHits = prevSuppress; }
            if (_histParticles.Count > 0) DrawHistoryParticles(g);
        }

        /// <summary>「清空」：把当前面板里的历史行文字像素拆成粒子向外飘散，再清空列表。</summary>
        private void ClearSearchHistoryAnimated()
        {
            if (St == null || St.History == null || St.History.Count == 0) return;
            SpawnHistoryParticles(_histRowSnaps);
            St.History.Clear();
            St.SaveThrottled();
            _histRowSnaps.Clear();
            Invalidate();
        }

        /// <summary>单条「×」删除：只把被删的那一行化成一小簇粒子。</summary>
        private void DeleteSearchHistoryAt(int idx)
        {
            if (St == null || St.History == null || idx < 0 || idx >= St.History.Count) return;
            var one = new List<KeyValuePair<Rectangle, string>>();
            if (idx < _histRowSnaps.Count) one.Add(_histRowSnaps[idx]);
            SpawnHistoryParticles(one);
            St.History.RemoveAt(idx);
            St.SaveThrottled();
            _histRowSnaps.Clear();
            Invalidate();
        }

        private void SpawnHistoryParticles(List<KeyValuePair<Rectangle, string>> rows)
        {
            if (rows == null || rows.Count == 0 || _histParticles.Count >= 1500) return;
            var rnd = new Random(Environment.TickCount ^ (int)(Time * 1000));
            int cx = _histPanelRect.Width > 0 ? _histPanelRect.X + _histPanelRect.Width / 2 : VW / 2;
            int halfW = Math.Max(60, (_histPanelRect.Width > 0 ? _histPanelRect.Width : 420) / 2);
            foreach (var kv in rows)
            {
                var row = kv.Key;
                string kw = kv.Value ?? "";
                if (row.Width <= 8 || row.Height <= 6) continue;
                System.Drawing.Bitmap bmp = null;
                try
                {
                    bmp = new System.Drawing.Bitmap(Math.Max(1, row.Width), Math.Max(1, row.Height),
                        System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (var bg = Graphics.FromImage(bmp))
                    {
                        bg.Clear(Color.Transparent);
                        bg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                        // 左侧时钟点位（对应面板里的 🕘 位置）
                        using (var ib = new SolidBrush(Color.FromArgb(200, 200, 210, 225)))
                            bg.FillEllipse(ib, 11f, row.Height * 0.5f - 5f, 10f, 10f);
                        Font tf = Pen2.Ui(12f);
                        using (var tb = new SolidBrush(Color.FromArgb(232, 222, 230, 242)))
                        using (var sf = new StringFormat())
                        {
                            sf.Trimming = StringTrimming.EllipsisCharacter;
                            sf.FormatFlags = StringFormatFlags.NoWrap;
                            bg.DrawString(kw, tf, tb, new RectangleF(28f, 0f, Math.Max(8f, row.Width - 56f), row.Height), sf);
                        }
                    }
                    int step = 3;
                    while (step < 8 && _histParticles.Count + (row.Width / step) * (row.Height / step) > 1500) step++;
                    for (int y = 0; y < row.Height && _histParticles.Count < 1600; y += step)
                    {
                        for (int x = 0; x < row.Width && _histParticles.Count < 1600; x += step)
                        {
                            Color c = bmp.GetPixel(x, y);
                            if (c.A < 70) continue;
                            float px = row.X + x, py = row.Y + y;
                            float dir = (px - cx) / (float)halfW;   // -1..1：向两侧散开
                            var p = new HistParticle();
                            p.X = px + (float)(rnd.NextDouble() - 0.5) * 2f;
                            p.Y = py + (float)(rnd.NextDouble() - 0.5) * 2f;
                            p.Vx = dir * 190f + (float)(rnd.NextDouble() - 0.5) * 110f;
                            p.Vy = -(float)(30 + rnd.NextDouble() * 110) + dir * 30f;
                            p.MaxLife = 0.5f + (float)rnd.NextDouble() * 0.7f;
                            p.Life = p.MaxLife;
                            p.Size = 1.6f + (float)rnd.NextDouble() * 1.8f;
                            p.Color = Color.FromArgb(Math.Min(255, c.R + 30), Math.Min(255, c.G + 30), Math.Min(255, c.B + 30));
                            _histParticles.Add(p);
                        }
                    }
                }
                catch (Exception ex)
                {
                    MVPlayerNative.Core.Log.Warn("搜索历史粒子生成失败：" + ex.Message);
                }
                finally { if (bmp != null) bmp.Dispose(); }
            }
            if (_histParticles.Count > 0) _histParticleLast = 0;
        }

        /// <summary>每帧推进并绘制搜索历史粒子（向两侧炸开 + 下坠 + 渐隐缩小）。</summary>
        private void DrawHistoryParticles(Graphics g)
        {
            if (_histParticles.Count == 0) return;
            double now = Time;
            float dt = (float)(now - _histParticleLast);
            if (dt <= 0 || dt > 0.1f) dt = 0.016f;
            _histParticleLast = now;
            const float grav = 260f;
            for (int i = _histParticles.Count - 1; i >= 0; i--)
            {
                HistParticle p = _histParticles[i];
                p.Life -= dt;
                if (p.Life <= 0 || p.Y > VH + 24 || p.X < -24 || p.X > VW + 24)
                {
                    _histParticles.RemoveAt(i);
                    continue;
                }
                p.Vy += grav * dt;
                p.X += p.Vx * dt;
                p.Y += p.Vy * dt;
                p.Vx *= 1f - Math.Min(0.9f, 1.2f * dt);
                float k = p.Life / p.MaxLife;
                int a = (int)(255f * (float)Math.Pow(k, 0.65));
                if (a <= 2) continue;
                float sz = p.Size * (0.55f + 0.45f * k);
                using (var b = new SolidBrush(Color.FromArgb(Math.Min(255, a), p.Color)))
                    g.FillEllipse(b, p.X - sz * 0.5f, p.Y - sz * 0.5f, sz, sz);
            }
        }

        /// <summary>强调色：设置里开了「随封面取色」就跟着封面主色走，否则用主题青。</summary>
        /// <summary>给签名用的强调色指纹（动态取色变了但其它状态没变时也要重绘）。</summary>
        public int AccentSig;

        public Color AccentColor()
        {
            Color c = ComputeAccent();
            AccentSig = c.ToArgb();
            MVPlayerNative.Core.Theme.SetAccentLive(c);
            return c;
        }

        private Color ComputeAccent()
        {
            if (St != null && St.AutoTheme && Now != null)
            {
                try
                {
                    var t = CoverTint();
                    // 封面是黑白/灰调时取出来的色没有识别度，退回主题青
                    int mx = Math.Max(t.R, Math.Max(t.G, t.B));
                    int mn = Math.Min(t.R, Math.Min(t.G, t.B));
                    // 取色算法已经做过饱和增强，这里阈值可以放松：太严会把大量封面挡回去用主题色
                    // CoverTint 已经做了强制保底（灰封面转品牌青方向、低饱和顶到 0.52），
                    // 所以这里不再判断有没有辨识度 —— 任何封面都直接用它，不再退回主题色。
                    return t;
                }
                catch { }
            }
            return Theme.AccentNow;
        }

        private void FocusSearch()
        {
            if (_searchBox == null) return;
            ModeMenuOpen = false;
            UserMenu = false;
            // 先显示再聚焦（隐藏控件拿不到焦点）；聚焦后由 LayoutSearchBox 保持显示
            _searchBox.Visible = true;
            _searchBox.Focus();
            OnSearchFocused();
            Invalidate();
        }

        // 点/聚焦搜索框时：上次的搜索结果还在就把下拉重新拉起来（只开浮层，不切页面）
        private void OnSearchFocused()
        {
            ModeMenuOpen = false;
            if (Panel != PanelKind.None) return;
            if (_searchMode == 0 && Results.Count > 0) { Panel = PanelKind.Search; return; }
            if (_searchMode == 1 && PlaylistResults.Count > 0) { Panel = PanelKind.Search; return; }
            if (_searchBox != null && !string.IsNullOrWhiteSpace(_searchBox.Text)
                && Query != _searchBox.Text)
            {
                _pendingQuery = _searchBox.Text;
                Query = _pendingQuery;
                DoSearch(Query);
            }
        }

        private void LayoutSearchBox()
        {
            if (_searchBox == null) return;
            if (_fullScreen) { _searchBox.Visible = false; return; }
            var r = SearchBoxRect;
            if (r.Width < 60) { _searchBox.Visible = false; return; }
            // 搜索框是 WinForms 真实子控件，不跟随 Graphics 的缩放矩阵，
            // 所以位置/尺寸/字号都要按 UiScale 手动放大，和外面自绘的搜索框对齐。
            float s = _uiScale;
            if (Math.Abs(_searchBoxFontScale - s) > 0.0001f)
            {
                _searchBoxFontScale = s;
                _searchBox.Font = Pen2.Ui(13f * s);
            }
            int bx = (int)Math.Round((r.X + 32) * s);
            int by = (int)Math.Round((r.Y + 7) * s);
            // 右侧 54px 留给「歌曲/歌单」模式胶囊，文字输入区不压胶囊
            int bw = Math.Max(1, (int)Math.Round(Math.Max(40, r.Width - 44 - 54) * s));
            int bh = Math.Max(1, (int)Math.Round(20 * s));
            _searchBox.SetBounds(bx, by, bw, bh);
            // 只有聚焦输入时才显示原生 TextBox；平时隐藏，让主窗体自绘的液态玻璃、占位符和已输入文字完整显示。
            bool showNative = _searchBox.Focused;
            if (_searchBox.Visible != showNative) _searchBox.Visible = showNative;
        }

        // ================= 主舞台 =================

        private void PaintStage(Graphics g)
        {
            int W = VW;
            // 全屏时顶栏和播放条都不画，舞台区域占满整块屏幕
            int top = _fullScreen ? 0 : Theme.TopBarH;
            int bottom = _fullScreen ? VH : VH - Theme.PlayerH;
            var r = new Rectangle(0, top, W, Math.Max(10, bottom - top));
            // 顶栏玻璃需要背后有真实画面可折射：非全屏且开启液态玻璃时把封面模糊底图向上铺满到窗口顶端，
            // 舞台内容本身仍只画在 r 内（裁剪切在 PaintHome / 各视图自己的绘制范围）；
            // 关闭液态玻璃时保持原来的舞台范围，旧顶栏渐变观感不变。
            bool bleedTop = !_fullScreen && St != null && St.Glass && _backBuf != null
                && MVPlayerNative.Core.PluginManager.HasGlassSurface;
            var bgRect = bleedTop ? new Rectangle(0, 0, W, r.Bottom) : r;
            // 记下舞台的屏幕坐标，OnMouseDown 用它判断「点空白处更要紧的是关面板/回播放页」
            StageScreenRect = RectangleToScreen(r);

            var swBd = System.Diagnostics.Stopwatch.StartNew();
            // 视图切换（主页↔播放页、切可视化预设）：安卓端 fadeSlideRoute 同款 ——
            // 整块舞台从下方 22px 处 easeOutCubic 滑入并淡入，280ms 内完成；静止后零开销。
            float viewT = Ease.Clamp01((float)_viewAnim);
            float viewEase = Ease.OutCubic(viewT);
            StageSlideY = (1f - viewEase) * 22f;
            bool stageAnim = _viewAnim < 0.999;
            var stageSave = stageAnim ? g.Save() : default(GraphicsState);
            if (stageAnim) g.TranslateTransform(0f, StageSlideY);
            try
            {
            switch (View)
            {
                case ViewMode.Tracks: PaintTracks(g, r); break;
                case ViewMode.Now:
                    // v1.0.2 内置 3D 舞台保留完整独立绘制与交互。
                    if (IsStage3D)
                    {
                        Stage3DView.Paint(g, r);
                        break;
                    }
                    // Muse 插件铺满整屏，不再叠加经典封面卡和普通歌词。
                    if (Viz != null && Viz.HasPluginViz())
                    {
                        // 支持满铺的插件画满整窗（含顶栏与播放胶囊背后），其余仍画原舞台区域。
                        Viz.PaintPluginVizLayer(g, Viz.IsPluginFullBleed() ? new Rectangle(0, 0, W, VH) : r);
                        PaintNow(g, r);
                        break;
                    }
                    // 经典模式：铺一层封面背景（原来这里是纯背景色，封面比例一窄四周就是大片黑边）。
                    // 用 cover 铺满 + 一层暗色，歌词和封面卡在上面才不飘。
                    // 「模糊底图 + 212 遮罩」合成一张缓存位图：分开画时遮罩那次全屏 alpha
                    // 填充实测 7~10ms，合成后每帧只剩一次 blit。
                    Bitmap bd = NowBackdrop(bgRect.Width, bgRect.Height);
                    if (bd != null)
                    {
                        g.DrawImageUnscaled(bd, bgRect.X, bgRect.Y);
                        _profBackdrop += swBd.Elapsed.TotalMilliseconds;
                        _profVeil += 0;
                        swBd.Restart();
                    }
                    else
                    {
                        if (Viz != null)
                        {
                            Viz.PaintCoverBackdrop(g, bgRect);
                            _profBackdrop += swBd.Elapsed.TotalMilliseconds;
                            swBd.Restart();
                        }
                        // 播放页遮罩加深到 212：底部进度条/时间压在封面亮区时也要清晰
                        using (var veilNow = new SolidBrush(Color.FromArgb(212, 0, 0, 0))) g.FillRectangle(veilNow, bgRect);
                        _profVeil += swBd.Elapsed.TotalMilliseconds;
                        swBd.Restart();
                    }
                    PaintNow(g, r);
                    _profNow += swBd.Elapsed.TotalMilliseconds;
                    break;
                case ViewMode.Plugin: PaintPluginView(g, r); break;
                default:
                    // 主页：铺一层封面模糊底图当氛围（约 8ms，缓存命中时就是一次全屏 blit），
                    // 再压一层暗色，免得底图太亮把卡片和文字吃掉。
                    swBd.Restart();
                    if (Viz != null) Viz.PaintCoverBackdrop(g, bgRect);
                    double homeBgMs = swBd.Elapsed.TotalMilliseconds;
                    swBd.Restart();
                    // 首页遮罩从 112 提到 158：模糊封面偏亮时，副标题/卡片文字才不会被吃掉
                    using (var veil = new SolidBrush(Color.FromArgb(158, 0, 0, 0))) g.FillRectangle(veil, bgRect);
                    double homeVeilMs = swBd.Elapsed.TotalMilliseconds;
                    swBd.Restart();
                    // 外再兜一层 stage 裁剪：防止内部任何临时 SetClip 把整页裁剪区冲掉后，卡片/封面漏到顶栏或播放条下方
                    var homeClip = g.Save();
                    try
                    {
                        g.SetClip(r);
                        PaintHome(g, r);
                    }
                    finally { g.Restore(homeClip); }
                    double homePaintMs = swBd.Elapsed.TotalMilliseconds;
                    if (homeBgMs + homeVeilMs + homePaintMs > 300)
                        Log.Warn("慢绘制 Home 背景=" + homeBgMs.ToString("0") + "ms 遮罩=" + homeVeilMs.ToString("0")
                            + "ms 卡片=" + homePaintMs.ToString("0") + "ms");
                    break;
            }
            }
            finally
            {
                if (stageAnim) { g.Restore(stageSave); StageSlideY = 0f; }
            }

            // 视图切换淡入：主题底色遮罩从 200→0 盖在新内容上并随位移一起退场，
            // 叠加 TranslateTransform 后就是安卓端那种「淡入 + 上浮」的页面切换观感。
            if (_viewAnim < 0.999)
            {
                int va = (int)((1f - viewEase) * 200f);
                if (va > 0)
                    using (var vbr = new SolidBrush(Color.FromArgb(va, Theme.Bg.R, Theme.Bg.G, Theme.Bg.B)))
                        g.FillRectangle(vbr, r);
            }

            // 两侧滑出栏（歌单架 / 播放队列）永远最后画，盖在舞台内容之上
            swBd.Restart();
            PaintRails(g, r);
            double railsMs = swBd.Elapsed.TotalMilliseconds;
            if (railsMs > 300) Log.Warn("慢绘制 Rails " + railsMs.ToString("0") + "ms");
        }

        private string Greeting()
        {
            int h = DateTime.Now.Hour;
            if (h >= 5 && h < 9) return "早安，来点晨间轻音乐";
            if (h >= 9 && h < 12) return "上午好，今天听点什么";
            if (h >= 12 && h < 14) return "午间小憩，放首慢歌";
            if (h >= 14 && h < 18) return "下午好，继续加油";
            if (h >= 18 && h < 23) return "晚上好，夜深了放点喜欢的";
            return "夜猫子，注意休息";
        }

        private void PaintHome(Graphics g, Rectangle r)
        {
            // 整页一起滚：题头（问候语/时钟）也要跟着上滑，不能只在下面几块减偏移（那样会看到标题压住内容）
            // 滚出 stage 的部分必须裁掉，否则题头会跑到顶栏下面和品牌/搜索框叠在一起
            var stClip = g.Save();
            g.SetClip(r);
            float homeScroll = (float)ScrollHome * 48f;
            float x = 48;
            float y = r.Y + 34 - homeScroll;

            var acc = CurrentAccount();
            string who = acc != null && acc.Logged ? acc.Name : "访客";
            Pen2.Text(g, Greeting(), Pen2.Ui(25f, FontStyle.Bold), Theme.Text, x, y);
            Pen2.Text(g, who + " · 从四个平台汇成一张歌单", Pen2.Ui(12.5f), Theme.TextSoft, x + 2, y + 38);

            // 时钟
            string clock = DateTime.Now.ToString("HH:mm");
            var cf = Pen2.Mono(34f, FontStyle.Bold);
            float cw = g.MeasureString(clock, cf).Width;
            Pen2.Text(g, clock, cf, Theme.Alpha(Theme.Text, 225), r.Width - 48 - cw, y - 4);
            Pen2.TextR(g, DateTime.Now.ToString("M月d日 dddd"), Pen2.Ui(11.5f), Theme.TextSub,
                new RectangleF(r.Width - 48 - 160, y + 36, 160, 20));

            float gridY = y + 82;
            var swHomeSec = System.Diagnostics.Stopwatch.StartNew();
            double homeTopMs = 0, homeDailyMs = 0, homeShelfMs = 0;

            // ---- 继续播放（队列非空时，首页第一块）----
            if (Queue.Count > 0 && QueueIndex >= 0 && QueueIndex < Queue.Count)
            {
                var cur = Queue[QueueIndex];
                float hw = Math.Min(r.Width - 96, 560), hh = 96;
                var hero = new Rectangle((int)x, (int)(gridY), (int)hw, (int)hh);
                bool hovP = Hover(hero) && Panel == PanelKind.None;
                Pen2.Shadow(g, hero, 16, hovP ? 100 : 60, 6);
                Pen2.FillRound(g, hero, 16, Theme.Alpha(Theme.Card, 238));

                var ca = new Rectangle(hero.X + 10, hero.Y + 10, (int)hh - 20, (int)hh - 20);
                if (cur.CoverImage != null)
                {
                    var cvSt = g.Save();
                    try { g.SetClip(Pen2.RoundRect(ca, 10), CombineMode.Intersect); DrawCoverFill(g, cur.CoverImage, ca); }
                    finally { g.Restore(cvSt); }
                }
                else
                {
                    Pen2.FillRound(g, ca, 10, Theme.Card);
                    Pen2.TextC(g, "♫", Pen2.Icon(18f), Theme.TextFaint, ca);
                }

                float tx = hero.X + hh + 6;
                float tw = hw - hh - 30;
                Pen2.Text(g, "继续播放", Pen2.Ui(10.5f, FontStyle.Bold), Theme.AccentNow, tx, hero.Y + 15);
                Pen2.Text(g, Pen2.Ellipsis(g, cur.Name, Pen2.Ui(15f, FontStyle.Bold), tw), Pen2.Ui(15f, FontStyle.Bold),
                    hovP ? Theme.Text : Theme.TextSoft, tx, hero.Y + 34);
                Pen2.Text(g, Pen2.Ellipsis(g, cur.ArtistText, Pen2.Ui(11.5f), tw), Pen2.Ui(11.5f), Theme.TextSub, tx, hero.Y + 57);
                Pen2.Text(g, "点这里回到播放页", Pen2.Ui(10f), Theme.TextDim, tx, hero.Y + 75);

                if (hovP) Pen2.StrokeRound(g, hero, 16, Theme.Alpha(Theme.AccentNow, 150), 1f);
                AddHit(hero, delegate { View = ViewMode.Now; }, cur.Name);
                gridY += hh + 26;
            }

            // ---- 我喜欢（本地收藏，有歌就显示一行入口）----
            if (St != null && St.Favorites.Count > 0)
            {
                var favBox = new Rectangle((int)x, (int)(gridY), (int)Math.Min(r.Width - 96, 340), 68);
                bool hovF = Hover(favBox) && Panel == PanelKind.None;
                Pen2.Shadow(g, favBox, 14, hovF ? 90 : 50, 5);
                Pen2.FillRound(g, favBox, 14, Theme.Alpha(Theme.Card, hovF ? 250 : 236));
                Pen2.StrokeRound(g, favBox, 14, Theme.Alpha(Theme.Gold, hovF ? 150 : 60), 1f);
                Pen2.Text(g, "♥", Pen2.Icon(20f), Theme.Gold, favBox.X + 16, favBox.Y + 20);
                Pen2.Text(g, "我喜欢", Pen2.Ui(13.5f, FontStyle.Bold), Theme.Text, favBox.X + 48, favBox.Y + 15);
                Pen2.Text(g, St.Favorites.Count + " 首 · 本地收藏 · 点播放条 ♥ 加入", Pen2.Ui(10.5f), Theme.TextSub, favBox.X + 48, favBox.Y + 38);
                AddHit(favBox, delegate { OpenFavorites(); }, "打开我喜欢");
                gridY += 68 + 22;
            }

            // ---- 本地音乐（本机文件；未导入时作为导入入口）----
            {
                var locBox = new Rectangle((int)x, (int)(gridY), (int)Math.Min(r.Width - 96, 340), 68);
                bool hovLoc = Hover(locBox) && Panel == PanelKind.None;
                Pen2.Shadow(g, locBox, 14, hovLoc ? 90 : 50, 5);
                Pen2.FillRound(g, locBox, 14, Theme.Alpha(Theme.Card, hovLoc ? 250 : 236));
                Pen2.StrokeRound(g, locBox, 14, Theme.Alpha(Theme.AccentNow, hovLoc ? 150 : 60), 1f);
                Pen2.Text(g, "♫", Pen2.Icon(20f), Theme.AccentNow, locBox.X + 16, locBox.Y + 20);
                Pen2.Text(g, "本地音乐", Pen2.Ui(13.5f, FontStyle.Bold), Theme.Text, locBox.X + 48, locBox.Y + 15);
                string locSub = St.LocalSongs.Count > 0
                    ? St.LocalSongs.Count + " 首 · 本机文件 · 断网也能播"
                    : "导入文件夹或音频，离线也能听";
                Pen2.Text(g, locSub, Pen2.Ui(10.5f), Theme.TextSub, locBox.X + 48, locBox.Y + 38);
                int locCount = St.LocalSongs.Count;
                AddHit(locBox, delegate
                {
                    if (locCount > 0) OpenLocalPlaylist();
                    else ImportLocalFolder();
                }, locCount > 0 ? "打开本地音乐" : "导入本地音乐");
                gridY += 68 + 22;
            }

            homeTopMs = swHomeSec.Elapsed.TotalMilliseconds;
            swHomeSec.Restart();

            // ---- 每日推荐 Hero 卡（登录后才有）----
            if (DailySongs.Count > 0)
            {
                Pen2.Text(g, "每日推荐", Pen2.Ui(15f, FontStyle.Bold), Theme.Text, x, gridY);
                gridY += 30;
                float heroW = Math.Min(r.Width - 96, 660), heroH = 196;
                var dhero = new Rectangle((int)x, (int)(gridY), (int)heroW, (int)heroH);
                bool hovD = Hover(dhero) && Panel == PanelKind.None;
                var swDaily = System.Diagnostics.Stopwatch.StartNew();
                Pen2.Shadow(g, dhero, 18, hovD ? 110 : 65, 7);
                Pen2.FillRound(g, dhero, 18, Theme.Alpha(Theme.Card, 242));
                double dHeroBgMs = swDaily.Elapsed.TotalMilliseconds;
                swDaily.Restart();

                int bigS = 172;
                var bigR = new Rectangle(dhero.X + 12, dhero.Y + 12, bigS, bigS);
                var s0 = DailySongs[0];
                if (s0.CoverImage != null)
                {
                    var cvSt = g.Save();
                    try { g.SetClip(Pen2.RoundRect(bigR, 12), CombineMode.Intersect); DrawCoverFill(g, s0.CoverImage, bigR); }
                    finally { g.Restore(cvSt); }
                }
                else
                {
                    Pen2.FillRound(g, bigR, 12, Theme.Card);
                    Pen2.TextC(g, "♫", Pen2.Icon(24f), Theme.TextFaint, bigR);
                }

                // 右侧缩略图拼贴：3 列 × 2 行；高度固定 46，文字区按缩略图实际底部排布，杜绝压图
                float gx0 = bigR.Right + 12;
                float gavail = heroW - bigS - 40;
                const int tcols = 3, trows = 2;
                float tg = 8;
                float tcw = (gavail - tg * (tcols - 1)) / tcols;
                float tch = Math.Min(46f, tcw * 0.62f);
                int thumbN = Math.Min(tcols * trows, DailySongs.Count - 1);
                int thumbRows = thumbN > 0 ? (thumbN + tcols - 1) / tcols : 0;
                if (thumbN > 0 && gavail > 60 && tcw > 20)
                {
                    for (int i = 0; i < thumbN; i++)
                    {
                        int col = i % tcols, row = i / tcols;
                        var tr = new Rectangle((int)(gx0 + col * (tcw + tg)), (int)(dhero.Y + 12 + row * (tch + tg)), (int)tcw, (int)tch);
                        var sn = DailySongs[i + 1];
                        if (sn.CoverImage != null)
                        {
                            var cvSt = g.Save();
                            try { g.SetClip(Pen2.RoundRect(tr, 8), CombineMode.Intersect); DrawCoverFill(g, sn.CoverImage, tr); }
                            finally { g.Restore(cvSt); }
                        }
                        else Pen2.FillRound(g, tr, 8, Theme.Card);
                    }
                }
                double dThumbsMs = swDaily.Elapsed.TotalMilliseconds;
                swDaily.Restart();

                float tx2 = bigR.Right + 12;
                float thumbBottom = thumbRows > 0
                    ? dhero.Y + 12 + thumbRows * tch + tg * (thumbRows - 1)
                    : dhero.Y + 12 + 46;
                float ty2 = thumbBottom + 12;
                Pen2.Text(g, "每日推荐", Pen2.Ui(17f, FontStyle.Bold), hovD ? Theme.Text : Theme.TextSoft, tx2, ty2);
                var badge = new Rectangle((int)tx2 + 76, (int)ty2 + 3, 34, 17);
                Pen2.FillRound(g, badge, 8, Theme.Alpha(Theme.AccentNow, 45));
                Pen2.TextC(g, "每日", Pen2.Ui(9f, FontStyle.Bold), Theme.AccentNow, badge);
                Pen2.Text(g, DailySongs.Count + " 首 · 根据你的口味生成", Pen2.Ui(11.5f), Theme.TextSub, tx2, ty2 + 26);
                double dTextMs = swDaily.Elapsed.TotalMilliseconds;
                swDaily.Restart();

                if (hovD) Pen2.StrokeRound(g, dhero, 18, Theme.Alpha(Theme.AccentNow, 160), 1.5f);
                // 点「每日推荐」要打开**日推这 30 首**，不能只切 View ——
                // 只切 View 会显示上一次打开的曲目列表（用户看到的是别的歌单）。
                AddHit(dhero, delegate { OpenDailySongs(); }, "每日推荐");
                gridY += heroH + 26;

                // 其它平台的每日推荐：四个平台分开做，各一张小卡，点开各自的列表
                var dailies = new List<Playlist>();
                for (int i = 0; i < HomeCards.Count; i++)
                    if (HomeCards[i].Kind == "dailypl") dailies.Add(HomeCards[i]);
                if (dailies.Count > 0)
                {
                    float dcw = 196, dch = 68, dcgap = 12;
                    for (int i = 0; i < dailies.Count && i < 6; i++)
                    {
                        var pl = dailies[i];
                        var cr = new Rectangle((int)(x + i * (dcw + dcgap)), (int)(gridY), (int)dcw, (int)dch);
                        if (cr.Right > r.Right - 20) break;
                        bool hovX = Hover(cr) && Panel == PanelKind.None;
                        Pen2.Shadow(g, cr, 12, hovX ? 90 : 55, 4);
                        Pen2.FillRound(g, cr, 12, Theme.Alpha(Theme.Card, hovX ? 250 : 236));
                        var ic = new Rectangle(cr.X + 8, cr.Y + 8, 52, 52);
                        var cov = (pl.Preloaded != null && pl.Preloaded.Count > 0) ? pl.Preloaded[0].CoverImage : null;
                        if (cov != null)
                        {
                            var cvSt = g.Save();
                            try { g.SetClip(Pen2.RoundRect(ic, 9), CombineMode.Intersect); DrawCoverFill(g, cov, ic); }
                            finally { g.Restore(cvSt); }
                        }
                        else Pen2.FillRound(g, ic, 9, Theme.CardHi);
                        g.FillEllipse(Pen2.B(Theme.SourceColor(pl.Source)), ic.Right + 8, cr.Y + 12, 5, 5);
                        Pen2.Text(g, Pen2.Ellipsis(g, Theme.SourceLabel(pl.Source) + "每日推荐", Pen2.Ui(12.5f, FontStyle.Bold), 110),
                            Pen2.Ui(12.5f, FontStyle.Bold), Theme.Text, ic.Right + 17, cr.Y + 15);
                        Pen2.Text(g, pl.TrackCount + " 首", Pen2.Ui(11f), Theme.TextSub, ic.Right + 8, cr.Y + 36);
                        if (hovX) Pen2.StrokeRound(g, cr, 12, Theme.Alpha(Theme.SourceColor(pl.Source), 150), 1.3f);
                        var cap = pl;
                        AddHit(cr, delegate { OpenShelfPlaylist(cap); }, cap.Name);
                    }
                    gridY += dch + 24;
                }
                double dPlMs = swDaily.Elapsed.TotalMilliseconds;
                if (dHeroBgMs + dThumbsMs + dTextMs + dPlMs > 300)
                    Log.Warn("慢绘制 日推内部 背景=" + dHeroBgMs.ToString("0") + "ms 封面=" + dThumbsMs.ToString("0")
                        + "ms 文字=" + dTextMs.ToString("0") + "ms 平台卡=" + dPlMs.ToString("0") + "ms");
            }
            homeDailyMs = swHomeSec.Elapsed.TotalMilliseconds;
            swHomeSec.Restart();

            // ---- 你的歌单 · 多平台（4.5 分组 + 4.7 3D 环形歌单架）----
            // 裁剪到 stage 区域：滚动后标题/卡片会跑进顶栏和播放条下面，不裁会压住它们
            var clipState = g.Save();
            try
            {
                g.SetClip(r, CombineMode.Intersect);
                PaintHomeShelves(g, r, x, gridY);
            }
            finally { g.Restore(clipState); }
            homeShelfMs = swHomeSec.Elapsed.TotalMilliseconds;

            // ---------------- 整页滚动上限（必须用「未滚动」的坐标算）----------------
            // gridY 已经减过 homeScroll，加回来就是未滚动时歌单架这一节的 y。
            // 以前在 PaintHomeShelves 里用滚动后的 contentBottom 算上限，上限会跟着
            // ScrollHome 一起缩小，结果只能滚到真实需求的一半 —— 这就是"划不到底"的根因。
            float gridYUnscrolled = gridY + homeScroll;
            // r.Bottom 已扣除 PlayerH（舞台底约在胶囊中部）；胶囊上方还悬浮进度条/时间，
            // 不能再减一次 PlayerH，否则滚动上限偏小、歌单架滚到底后下方空出约 60px。
            float usableBottom = r.Bottom - Theme.PlayerBottomGap - 35f;
            float maxScroll = Math.Max(0f, gridYUnscrolled + _homeContentH - usableBottom);
            if (maxScroll < 1f || Math.Abs(maxScroll - _homeMaxScroll) > 40f)
                MVPlayerNative.Core.Log.Info("主页滚动：maxScroll=" + (int)maxScroll
                    + " contentH=" + (int)_homeContentH
                    + " contentBottom=" + (int)(gridYUnscrolled + _homeContentH)
                    + " usableBottom=" + (int)usableBottom + " scroll=" + (int)(ScrollHome * 48));
            _homeMaxScroll = maxScroll;
            if ((float)ScrollHome * 48f > maxScroll) ScrollHome = maxScroll / 48.0;
            if (ScrollHome < 0) ScrollHome = 0;
            if (maxScroll > 1f)
                Pen2.TextR(g, "滚轮查看更多", Pen2.Ui(10.5f), Theme.TextSub,
                    new RectangleF(r.Width - 48 - 130, usableBottom - 20, 130, 18));

            double homeTotalMs = homeTopMs + homeDailyMs + homeShelfMs;
            if (homeTotalMs > 300)
                Log.Warn("慢绘制 Home 顶部=" + homeTopMs.ToString("0") + "ms 日推=" + homeDailyMs.ToString("0")
                    + "ms 歌单架=" + homeShelfMs.ToString("0") + "ms");

            g.Restore(stClip);
        }

        // ================= 首页 3D 环形歌单架 =================
        // 照 app.js:1938 shelfEl()：封面 rotateY(i*step) translateZ(262px) 围成一圈，
        // step = min(30, 360/n)，perspective 1200px，拖动 rot += dx*0.24，空闲 4°/s 自转。

        private static float NormDeg(float a)
        {
            a = a % 360f;
            if (a > 180f) a -= 360f;
            else if (a < -180f) a += 360f;
            return a;
        }

        // 首页整页滚动的两个派生量（都由 PaintHome 每帧重算）：
        // _homeContentH = 歌单架这一节的高度（相对它的 topY，**不含 ScrollHome 偏移**）
        // _homeMaxScroll = 整页真实可滚动距离（像素），由未滚动的坐标算出
        private float _homeContentH;
        private float _homeMaxScroll;
        // 平台标签区的右边界（由 PaintTopBar 每帧写入），搜索框拿它当左边界下限，
        // 否则"汽水"标签会被搜索框盖住 —— 标签固定宽度累加，跟窗口宽度无关。
        private float _tabsEnd;

        private void PaintHomeShelves(Graphics g, Rectangle r, float x, float topY)
        {

            HookShelfInput();
            _shelfHits.Clear();

            if (HomeCards.Count == 0)
            {
                // 首启 / 无歌单空态：居中引导卡（未登录引导扫码、已登录引导重新加载）。
                // 内容很短，滚动上限归零；具体绘制见 PaintHomeEmpty。
                _homeContentH = 0f;
                PaintHomeEmpty(g, r, topY);
                return;
            }

            // 空闲自转（拖动时暂停）
            double dt = Time - _shelfLastT;
            if (dt < 0 || dt > 0.5) dt = Delta > 0 ? Delta : 0.016;
            _shelfLastT = Time;
            if (!_shelfDragging)
            {
                for (int k = 0; k < _shelfRot.Length; k++)
                    _shelfRot[k] = NormDeg(_shelfRot[k] + (float)(dt * ShelfIdleDeg));
            }
            // topY 传进来时已经含了滚动偏移（PaintHome 的 y 减过 homeScroll），这里不能再减一次
            float y = topY;
            Pen2.Text(g, "你的歌单 · 多平台", Pen2.Ui(17f, FontStyle.Bold), Theme.Text, x, y);
            Pen2.Text(g, "拖动歌单架可以转着看，点封面进歌单", Pen2.Ui(11f), Theme.TextFaint, x + 2, y + 24);
            y += 48;

            float contentBottom = y;
            var notes = new List<string>();
            for (int s = 0; s < RingSources.Length; s++)
            {
                string src = RingSources[s];
                var list = new List<Playlist>();
                for (int i = 0; i < HomeCards.Count; i++)
                {
                    var pl = HomeCards[i];
                    // 只画"我的歌单"进 3D 环；推荐歌单（Kind=="search"）单独一块，照 app.js:2395
                    if (pl == null || pl.Source != src || pl.Kind == "daily" || pl.Kind == "dailypl" || pl.Kind == "search") continue;
                    // 按 Id 去重：平台层已经去过一次，但 HomeCards 是多轮 LoadHome 累积的，
                    // 同一张「我喜欢」可能被塞进来多次 —— 环里就会画出好几张一模一样的卡片。
                    bool dup = false;
                    for (int k = 0; k < list.Count; k++)
                        if (list[k].Id == pl.Id && list[k].Name == pl.Name) { dup = true; break; }
                    if (!dup) list.Add(pl);
                }
                if (list.Count == 0)
                {
                    // 照 app.js:2381 —— 空平台不在这里画，统一收集到循环后面的「其它平台」区块
                    notes.Add(src);
                    continue;
                }

                g.FillEllipse(Pen2.B(Theme.SourceColor(src)), x - 11, y + 7, 5, 5);
                Pen2.Text(g, Theme.SourceLabel(src) + " · " + list.Count + " 个",
                    Pen2.Ui(12.5f, FontStyle.Bold), Theme.TextSoft, x, y);
                y += 24;

                // 几何一律按逻辑满高算，绝不按"当前滚动位置"压高度再累加：
                // 之前用 maxH = 视口剩余高度 压 area.Height，再按压过的高度累加 contentBottom，
                // 于是 contentBottom 会随 ScrollHome 变化（实测 904 → 1044），
                // 最大滚动距离跟着一起变 —— 表现就是"快滚到底时又冒出一截 / 位置往回跳"。
                // 视口和悬浮播放条的遮挡交给 PaintHome 的 SetClip(r) 处理即可。
                var area = new Rectangle((int)x, (int)y, (int)(r.Width - x * 2), (int)ShelfHeight);
                if (area.Bottom > r.Y && area.Top < r.Bottom)
                    PaintPlaylistRing(g, area, list, s);
                y += ShelfHeight + 6;
                if (y > contentBottom) contentBottom = y;   // 取各区块最大值，别被后面的覆盖掉
            }

            // ---- 推荐歌单（照 app.js:2395 的 rec.playlists 区块：独立一格网格，不按平台分组）----
            var recList = new List<Playlist>();
            for (int i = 0; i < HomeCards.Count; i++)
            {
                var pl = HomeCards[i];
                if (pl != null && pl.Kind == "search") recList.Add(pl);
            }
            if (recList.Count > 0)
            {
                // y 在进这个分支前已经减过 ScrollHome 的偏移，这里不能再减一次
                // （之前写成 y - (float)ScrollHome * 48f，滚动后整块被推上去两倍距离，和上面几块叠在一起）
                float ry = y;
                Pen2.Text(g, "推荐歌单", Pen2.Ui(17f, FontStyle.Bold), Theme.Text, x, ry);
                ry += 28;
                // 瀑布流（照 KUGOU WAVE 的封面墙）：列宽固定、每张卡高度在三种比例间循环，
                // 各列独立往下堆，形成高低错落。规整等大网格看着像表格，错落才有相册墙的感觉。
                const float rcw = 132f, rgap = 14f;
                int perRow = Math.Max(1, (int)((r.Width - x * 2 + rgap) / (rcw + rgap)));
                if (perRow > 4) perRow = 4;              // 太窄会显得碎
                if (perRow > recList.Count) perRow = recList.Count;
                float[] colY = new float[perRow];
                for (int c = 0; c < perRow; c++) colY[c] = ry;
                float maxBottom = ry;
                for (int i = 0; i < recList.Count; i++)
                {
                    // 比例循环 4:3 → 1:1 → 3:4，三张一循环，避免同列连续两个同高
                    int ph = i % 3;
                    float rch2 = ph == 0 ? rcw * 1.33f : (ph == 1 ? rcw : rcw * 0.75f);
                    // 下一步放到当前最矮的那一列，保证各列高度不越拉越开
                    int col = 0;
                    for (int c = 1; c < perRow; c++) if (colY[c] < colY[col]) col = c;
                    var rc = new Rectangle((int)(x + col * (rcw + rgap)),
                                           (int)colY[col], (int)rcw, (int)rch2);
                    if (rc.Bottom > r.Y && rc.Top < r.Bottom)
                    {
                        var pl = recList[i];
                        if (pl.CoverImage != null)
                        {
                            var cvSt = g.Save();
                            try { g.SetClip(Pen2.RoundRect(rc, 16), CombineMode.Intersect); DrawCoverFill(g, pl.CoverImage, rc); }
                            finally { g.Restore(cvSt); }
                        }
                        else Pen2.FillRound(g, rc, 16, Theme.Card);
                        Pen2.Text(g, Pen2.Ellipsis(g, pl.Name, Pen2.Ui(11.5f), rcw - 8), Pen2.Ui(11.5f),
                                  Theme.TextSoft, rc.X, rc.Bottom + 5);
                        if (pl.TrackCount > 0)
                            Pen2.Text(g, pl.TrackCount + " 首", Pen2.Ui(10f), Theme.TextFaint, rc.X, rc.Bottom + 20);
                        AddHit(rc, delegate { OpenShelfPlaylist(pl); }, pl.Name);
                    }
                    colY[col] = rc.Bottom + 28f + rgap;
                    if (colY[col] > maxBottom) maxBottom = colY[col];
                }
                y = maxBottom + 8f;
                if (y > contentBottom) contentBottom = y;   // 取各区块最大值，别被后面的覆盖掉
            }

            // ---- 其它平台（照 app.js:2381 的 groupNotes：空平台集中成一块灰条，加载失败的可点重试）----
            if (notes.Count > 0)
            {
                float ny = y;
                Pen2.Text(g, "其它平台", Pen2.Ui(17f, FontStyle.Bold), Theme.Text, x, ny);
                ny += 30;
                for (int i = 0; i < notes.Count; i++)
                {
                    var row = new Rectangle((int)x, (int)ny, Math.Min((int)(r.Width - x * 2), 520), 32);
                    if (row.Bottom > r.Y && row.Top < r.Bottom)
                    {
                        Pen2.FillRound(g, row, 9, Theme.Alpha(Theme.Card, 140));
                        string lbl = Theme.SourceLabel(notes[i]);
                        Pen2.Text(g, Pen2.Ellipsis(g, lbl + "：暂无歌单（未登录或该账号没有歌单）",
                                  Pen2.Ui(11.5f), row.Width - 20), Pen2.Ui(11.5f),
                                  Theme.TextDim, row.X + 12, row.Y + 9);
                        string cap = notes[i];
                        AddHit(row, delegate { LoadHome(); }, "重新加载 " + lbl);
                    }
                    ny += 38;
                }
                y = ny + 6;
                if (y > contentBottom) contentBottom = y;   // 取各区块最大值，别被后面的覆盖掉
            }

            // 歌单还在异步加载时 groups 会是 0，这时按"每个平台至少一个环"给个保底高度，
            // 否则 contentBottom 停在上面的标题处，内容高度算成两百来像素，看起来就是"划不到底"。
            if (contentBottom < topY + 48f + RingSources.Length * (ShelfHeight + 6))
                contentBottom = topY + 48f + RingSources.Length * (ShelfHeight + 6);

            // 只把「这一节整体有多高」交出去，滚动上限由 PaintHome 用**未滚动**的坐标算。
            // 千万不能在这里拿 contentBottom 直接算 maxScroll：contentBottom 已经减过 ScrollHome，
            // 算出来的上限会随滚动位置一起缩水（实测只剩真实需求的一半 —— 这就是"主页划不到底"的根因）。
            _homeContentH = contentBottom - topY;
            if (_homeContentH < 0f) _homeContentH = 0f;
        }

        /// <summary>
        /// 首页没有任何歌单时的居中引导卡：未登录引导去登录，已登录引导重新加载。
        /// 所有可点区域都用 AddHit 注册，且与绘制矩形同源（看板约定）。
        /// </summary>
        private void PaintHomeEmpty(Graphics g, Rectangle r, float topY)
        {
            bool logged = CurrentAccount() != null;

            // 可用纵向区域：题头之下、悬浮播放条（含其上方进度条/时间）之上
            float usableBottom = r.Bottom - Theme.PlayerBottomGap - 35f;
            float availH = Math.Max(180f, usableBottom - topY);

            float cardW = Math.Min(560f, r.Width - 96f);
            float cardX = r.X + (r.Width - cardW) / 2f;

            // 说明文案按宽度折成最多两行（窄窗口也不溢出）
            var descFont = Pen2.Ui(11.5f);
            string desc = logged
                ? "当前账号暂无歌单，或歌单还在加载。可以先搜索一首歌，或重新加载首页。"
                : "扫码登录网易云、QQ 音乐、酷狗或汽水，我的歌单与每日推荐会自动同步到这里。";
            var descLines = WrapLines(g, desc, descFont, cardW - 72f, 2);
            float descH = descLines.Count * 19f;

            // 纵向节奏：上内边距26 + 图标60 + 16 + 标题24 + 10 + 说明 +（平台行）+ 20 + 按钮38 + 下内边距24
            float platformH = logged ? 0f : 14f + 16f;
            float cardH = 26f + 60f + 16f + 24f + 10f + descH + platformH + 20f + 38f + 24f;
            float cardY = topY + Math.Max(8f, (availH - cardH) / 2f);
            if (cardY + cardH > usableBottom) cardY = usableBottom - cardH;
            if (cardY < topY + 4f) cardY = topY + 4f;

            var card = new RectangleF(cardX, cardY, cardW, cardH);
            Pen2.Shadow(g, card, 22, 70, 8);
            Pen2.FillRound(g, card, 22, Theme.Alpha(Theme.Card, 236));
            Pen2.StrokeRound(g, card, 22, Theme.Alpha(Theme.LineSoft, 170), 1f);

            float cx = card.X + card.Width / 2f;
            float y = card.Y + 26f;

            // 顶部占位视觉：圆角底 + 音符（无封面时的统一锚点，克制不堆特效）
            var icon = new RectangleF(cx - 30f, y, 60f, 60f);
            Pen2.FillRound(g, icon, 18, Theme.Alpha(Theme.AccentNow, 26));
            Pen2.StrokeRound(g, icon, 18, Theme.Alpha(Theme.AccentNow, 70), 1f);
            Pen2.TextC(g, "♫", Pen2.Icon(26f), Theme.AccentNow, icon);
            y += 60f + 16f;

            string title = logged ? "还没有可展示的歌单" : "登录后，四个平台汇成一张歌单";
            Pen2.TextC(g, title, Pen2.Ui(17f, FontStyle.Bold), Theme.Text,
                new RectangleF(card.X + 28f, y, card.Width - 56f, 24f));
            y += 24f + 10f;

            for (int i = 0; i < descLines.Count; i++)
            {
                Pen2.TextC(g, descLines[i], descFont, Theme.TextSub,
                    new RectangleF(card.X + 36f, y + i * 19f, card.Width - 72f, 19f));
            }
            y += descH;

            // 未登录：四平台彩色圆点 + 名称，强化“四平台合一”
            if (!logged)
            {
                y += 14f;
                const float dot = 6f, gap = 18f, dotTextGap = 6f;
                var labelFont = Pen2.Ui(10.5f);
                var labels = new string[RingSources.Length];
                float totalW = 0f;
                for (int i = 0; i < RingSources.Length; i++)
                {
                    labels[i] = Theme.SourceLabel(RingSources[i]);
                    totalW += dot + dotTextGap + Pen2.Measure(g, labels[i], labelFont).Width;
                    if (i < RingSources.Length - 1) totalW += gap;
                }
                float px = cx - totalW / 2f;
                float py = y + 4f;
                for (int i = 0; i < RingSources.Length; i++)
                {
                    g.FillEllipse(Pen2.B(Theme.SourceColor(RingSources[i])), px, py, dot, dot);
                    float lw = Pen2.Measure(g, labels[i], labelFont).Width;
                    Pen2.Text(g, labels[i], labelFont, Theme.TextDim, px + dot + dotTextGap, y);
                    px += dot + dotTextGap + lw + gap;
                }
                y += 16f;
            }

            // 主操作按钮（居中，hover 反馈）
            y += 20f;
            const float btnW = 132f, btnH = 38f;
            var btn = new Rectangle((int)(cx - btnW / 2f), (int)y, (int)btnW, (int)btnH);
            bool hov = Hover(btn) && Panel == PanelKind.None;
            if (logged)
            {
                Pen2.FillRound(g, btn, 19, Theme.Alpha(Theme.AccentNow, hov ? 42 : 26));
                Pen2.StrokeRound(g, btn, 19, Theme.Alpha(Theme.AccentNow, hov ? 160 : 90), 1f);
                Pen2.TextC(g, "重新加载", Pen2.Ui(12.5f, FontStyle.Bold), Theme.AccentNow, btn);
                AddHit(btn, delegate { LoadHome(); }, "重新加载首页");
            }
            else
            {
                Pen2.FillRound(g, btn, 19, hov ? Theme.AccentNow : Theme.Alpha(Theme.AccentNow, 235));
                Pen2.TextC(g, "去登录", Pen2.Ui(12.5f, FontStyle.Bold), Theme.OnAccent, btn);
                AddHit(btn, delegate { TogglePanel(PanelKind.Login); }, "四平台登录");
            }
        }

        /// <summary>
        /// 按宽度把文本贪心折成最多 maxLines 行；超出最后一行时加省略号。
        /// 中文按字符断行，英文尽量在空格处断词。
        /// </summary>
        private static List<string> WrapLines(Graphics g, string text, Font f, float maxW, int maxLines)
        {
            var raw = new List<string>();
            if (string.IsNullOrEmpty(text)) return raw;

            int i = 0;
            while (i < text.Length)
            {
                int j = i;
                while (j < text.Length)
                {
                    if (j > i && Pen2.Measure(g, text.Substring(i, j - i + 1), f).Width > maxW) break;
                    j++;
                }
                int len = j - i;
                // 还没到行尾且当前行超过 4 个字符时，优先回退到最后一个空格（英文断词）
                if (j < text.Length && text[j] != ' ' && len > 4)
                {
                    int sp = text.LastIndexOf(' ', j - 1, len);
                    if (sp > i + 2) len = sp - i;
                }
                raw.Add(text.Substring(i, len).TrimEnd());
                i += len;
                while (i < text.Length && text[i] == ' ') i++;
            }

            var result = new List<string>();
            int take = Math.Min(raw.Count, maxLines);
            for (int k = 0; k < take; k++)
            {
                if (k == take - 1 && raw.Count > maxLines)
                {
                    string rest = string.Join("", raw.GetRange(k, raw.Count - k).ToArray());
                    result.Add(Pen2.Ellipsis(g, rest, f, maxW));
                }
                else
                {
                    result.Add(raw[k]);
                }
            }
            return result;
        }

        // 环形歌单架的离屏缓存。透视卡片在 ScaleTransform 下每张要 3ms，
        // 一屏十几张就是 40–70ms/帧 —— 环自转只有 4°/s，完全没必要每帧重画。
        private readonly Dictionary<int, Bitmap> _ringBmp = new Dictionary<int, Bitmap>();
        private readonly Dictionary<int, string> _ringSig = new Dictionary<int, string>();
        private readonly Dictionary<int, float> _ringRot = new Dictionary<int, float>();
        private readonly Dictionary<int, List<ShelfCardRef>> _ringHits = new Dictionary<int, List<ShelfCardRef>>();

        private void PaintPlaylistRing(Graphics g, Rectangle area, List<Playlist> list, int group)
        {
            int n = list.Count;
            if (n <= 0) return;

            string sig = area.Width + "x" + area.Height + "|" + n + "|"
                         + (list[0] != null ? (list[0].Id ?? "") : "");
            // 只有 1～2 张卡时不自转：这么少占不满一圈，转起来有很长一段时间正面全空
            // （"QQ · 1 个"就只剩一张卡，转到背面就直接消失）。固定 0° 永远正面朝前。
            float rotNow = n <= 2 ? 0f : _shelfRot[group];
            float lastRot;
            _ringRot.TryGetValue(group, out lastRot);
            Bitmap bmp;
            _ringBmp.TryGetValue(group, out bmp);
            string lastSig;
            _ringSig.TryGetValue(group, out lastSig);

            // 环自转 4°/s，角度差不超 8° 就贴旧图（≈2 秒重画一次），
            // 主页 4 个环时这一项能省掉一大半重绘 —— 这是首页卡顿的主要来源
            bool needRedraw = bmp == null || bmp.Width != area.Width || bmp.Height != area.Height
                              || lastSig != sig
                              || Math.Abs(NormDeg(lastRot - rotNow)) > 8f;

            if (!needRedraw)
            {
                g.DrawImageUnscaled(bmp, area.X, area.Y);
                List<ShelfCardRef> old;
                if (_ringHits.TryGetValue(group, out old) && old != null)
                {
                    // 环缓存里存的是相对 area 的坐标，贴图时 area 会随主页滚动上下移动，
                    // 所以命中矩形必须在这里重新偏移一次 —— 以前存的是绘制当帧的绝对坐标，
                    // 滚动之后点卡片会点到上一个位置。
                    for (int i = 0; i < old.Count; i++)
                    {
                        var abs = old[i].Rect;
                        abs.Offset(area.X, area.Y);
                        _shelfHits.Add(new ShelfCardRef { Rect = abs, Group = old[i].Group, Pl = old[i].Pl });
                        AddHit(abs, null, old[i].Pl == null ? null : old[i].Pl.Name);
                    }
                    // hover 高亮单独叠一层描边，不因为鼠标移进环区就重画整圈
                    if (MouseIn)
                    {
                        for (int i = 0; i < old.Count; i++)
                        {
                            var abs = old[i].Rect;
                            abs.Offset(area.X, area.Y);
                            if (!abs.Contains(MousePos)) continue;
                            Pen2.StrokeRound(g, abs, 12,
                                Theme.Alpha(Theme.AccentNow, 200), 1.6f);
                            break;
                        }
                    }
                }
                return;
            }

            if (bmp == null || bmp.Width != area.Width || bmp.Height != area.Height)
            {
                if (bmp != null) bmp.Dispose();
                bmp = new Bitmap(area.Width, area.Height);
                _ringBmp[group] = bmp;
            }

            int hit0 = _shelfHits.Count;
            using (var rg = Graphics.FromImage(bmp))
            {
                Pen2.SetQuality(rg);
                // 环是每 8° 重画一次的动画，位图会被反复复用；
                // 不清屏的话每帧的卡片都"叠"在上一帧的残影上 ——
                // QQ 只有 1 个歌单却画出 6 张一样的"我喜欢"就是残影累积，不是数据重复。
                rg.Clear(Color.Transparent);
                rg.TranslateTransform(-area.X, -area.Y);
                PaintPlaylistRingCore(rg, area, list, group);
            }

            List<ShelfCardRef> mine;
            if (!_ringHits.TryGetValue(group, out mine) || mine == null)
            {
                mine = new List<ShelfCardRef>();
                _ringHits[group] = mine;
            }
            mine.Clear();
            for (int i = hit0; i < _shelfHits.Count; i++)
            {
                // Core 写进来的是相对 area 的坐标（缓存要能跟着滚动走），这里换成绝对坐标
                ShelfCardRef rel = _shelfHits[i];
                mine.Add(rel);
                var abs = rel.Rect;
                abs.Offset(area.X, area.Y);
                _shelfHits[i] = new ShelfCardRef { Rect = abs, Group = rel.Group, Pl = rel.Pl };
                Playlist hp = rel.Pl;
                AddHit(abs, null, hp == null ? null : hp.Name);
            }

            _ringSig[group] = sig;
            _ringRot[group] = rotNow;
            g.DrawImageUnscaled(bmp, area.X, area.Y);
        }

        private void PaintPlaylistRingCore(Graphics g, Rectangle area, List<Playlist> list, int group)
        {
            // 3D 环绕歌单架（照 Electron 版 .shelf / shelfEl）：
            // 每张卡绕 Y 轴均匀分布在一个圆环上，靠前的放大、靠后的缩小并压暗，
            // rot 由 _shelfRot[group] 驱动自转，鼠标拖动可以转。
            int n = list.Count;
            if (n <= 0) return;

            // 参数照抄 mineradio 的 shelfEl（app.js:1938-2014）+ style.css:1097-1130：
            //   step = min(30, 360/n)、radius = 262、卡片 = rotateY(i*step) translateZ(262px)、
            //   容器 = translateZ(-262px) rotateY(rot)、perspective: 1200px、perspective-origin: 50% 42%、
            //   卡片 136×168、backface-visibility: hidden。
            var stOuter = g.Save();
            g.SetClip(area);

            float step = Math.Min(30f, 360f / n);
            float R = ShelfRadius;            // 262
            float focal = ShelfPersp;         // 1200（CSS perspective）
            float rot = (n <= 2) ? 0f : _shelfRot[group];
            float cx = area.X + area.Width * 0.5f;
            float cy = area.Y + area.Height * 0.42f;   // perspective-origin: 50% 42%

            // 每张卡的圆心位置按 CSS 的透视投影算：
            //   卡片在环上的位置     = (R*sinφ, 0, R*cosφ)
            //   容器 translateZ(-R) 后 = (R*sinφ, 0, R*cosφ - R)
            //   屏幕缩放 scale        = d / (d - z) = d / (d + R*(1 - cosφ))
            //   （φ = i*step + rot；z 越小越远，所以 scale 落在 [d/(d+2R), 1]）
            // 旧实现用 focal/(focal + R + cz*R*0.55) 再乘一个 1.16，既不是 CSS 的语义，
            // 也没有做 rotateY 造成的**横向压扁**，于是卡片看起来是平铺在环上的一排，比例不对。
            int[] order = new int[n];
            float[] px = new float[n], ps = new float[n], pz = new float[n], pcos = new float[n];
            for (int i = 0; i < n; i++)
            {
                double rad = (i * step + rot) * Math.PI / 180.0;
                float sz = (float)Math.Sin(rad);
                float cz = (float)Math.Cos(rad);
                float zc = R * cz - R;                 // 卡片圆心的 z，范围 [-2R, 0]
                float sc = focal / (focal - zc);       // CSS perspective 的缩放
                pz[i] = zc;
                pcos[i] = cz;
                px[i] = cx + R * sz * sc;              // 横向位置也按透视缩放
                ps[i] = sc;
                order[i] = i;
            }
            // 按 z 从远到近画（zc 小的先画），近的盖住远的
            for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                    if (pz[order[a]] > pz[order[b]]) { int t = order[a]; order[a] = order[b]; order[b] = t; }

            float minSc = focal / (focal + R * 2f);    // 最远那张的 scale
            for (int k = 0; k < n; k++)
            {
                int i = order[k];
                // backface-visibility: hidden —— 转到背面（cosφ <= 0）的卡片直接不画。
                // 以前是靠 bright 压暗硬画，背面卡片和正面卡片叠在一起就是用户说的"拉花"。
                if (pcos[i] <= 0.02f) continue;

                float s = ps[i];
                float halfW = ShelfCardW * s * pcos[i] * 0.5f, halfH = ShelfCardH * s * 0.5f;
                if (px[i] + halfW < area.Left || px[i] - halfW > area.Right) continue;
                if (cy - halfH > area.Bottom || cy + halfH < area.Top) continue;

                // 景深压暗：按 scale 在 [minSc, 1] 里的位置映射到 [0.55, 1]
                float t01 = (s - minSc) / (1f - minSc);
                if (t01 < 0f) t01 = 0f; else if (t01 > 1f) t01 = 1f;
                float bright = 0.55f + 0.45f * t01;

                // 命中矩形存相对 area 的坐标，配合 _ringHits 缓存跟着主页滚动走（见 PaintPlaylistRing）
                var hitRect = new Rectangle((int)(px[i] - area.X - halfW), (int)(cy - area.Y - halfH),
                                            (int)(halfW * 2), (int)(halfH * 2));
                var absRect = hitRect;
                absRect.Offset(area.X, area.Y);
                bool hov = MouseIn && Panel == PanelKind.None && absRect.Contains(MousePos);

                var st = g.Save();
                g.TranslateTransform(px[i], cy);
                // 横向按 cosφ 压扁：这才是 rotateY 真正的投影结果（侧过去的卡片变窄），
                // 缺了这一项，卡片在任何角度都是全宽，看起来就像平贴的一排。
                g.ScaleTransform(pcos[i] * s, s);
                PaintShelfCard(g, list[i], hov, 1f, bright);
                g.Restore(st);
                _shelfHits.Add(new ShelfCardRef { Rect = hitRect, Group = group, Pl = list[i] });
            }

            g.Restore(stOuter);
        }

        private void PaintShelfCard(Graphics g, Playlist pl, bool hov, float scale, float bright)
        {
            var card = new RectangleF(-ShelfCardW / 2f, -ShelfCardH / 2f, ShelfCardW, ShelfCardH);
            // 透视缩放越小离得越远。远处的卡片在屏幕上只有几十像素，
            // 还把阴影+封面+文字全画一遍纯属浪费（每张 4ms，23 张就是 90ms/帧）。
            // 透视缩放 s 的实际范围是 0.70（最远）~1.0（正对镜头），所以要按这个区间分档：
            // 阴影是 10 层圆角路径（单张约 3ms），只留给正对镜头的两三张。
            bool far = bright < 0.72f;
            // 3D 环里卡片一律不画阴影：Pen2.Shadow 是 10 层圆角路径，
            // 只要外层有 ScaleTransform，每层路径都要按新缩放重新光栅化，
            // 在旋转的卡片上就是肉眼看到的放射状拉丝（"拉花"）。
            // 立体感靠 bright（背面压暗）和透视缩放已经够了。
            // bright 现在的范围是 [0.55, 1]，对应 cosφ 从 -1 到 1（背面已被剔除），
            // 0.85 ≈ cosφ >= 0.5 —— 正面 ±60° 内的卡片都显示标题，和 JS 版一致。
            bool near = bright >= 0.85f;

            // 阴影整片去掉（见上面 near 的注释：ScaleTransform 下 10 层圆角路径 = 拉花）

            Pen2.FillRound(g, card, 14, Theme.Alpha(Theme.Card, (int)((hov ? 250 : 236) * (0.55f + bright * 0.45f))));

            var img = new RectangleF(card.X, card.Y, ShelfCardW, ShelfImgH);
            if (pl.CoverImage != null)
            {
                var st = g.Save();
                // 关键：这里**不能**用 Pen2.RoundRect 做裁剪。那是个被缓存的 GraphicsPath，
                // 外层还有非整数 ScaleTransform（透视 0.70~1.0），路径每次都要按新缩放
                // 重新光栅化并做裁剪判定 —— 旋转时会糊成放射状拉丝（用户说的"拉花"）。
                // 改成矩形裁剪（SetClip(RectangleF) 走的是快路径，不做路径光栅化）。
                g.SetClip(img);
                var src = pl.CoverImage;
                float k = Math.Max(img.Width / src.Width, img.Height / src.Height);
                float dw = src.Width * k, dh = src.Height * k;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(src, new RectangleF(img.X + (img.Width - dw) * 0.5f,
                                                img.Y + (img.Height - dh) * 0.5f, dw, dh));
                g.Restore(st);
            }
            else if (!far)
            {
                Pen2.FillRound(g, img, 14, Theme.Alpha(Theme.Card, 255));
                Pen2.TextC(g, Theme.SourceLabel(pl.Source), Pen2.Ui(12f), Theme.TextFaint, img);
            }

            if (near)
            {
                string title = Pen2.Ellipsis(g, pl.Name == null ? "" : pl.Name,
                    Pen2.Ui(12f, FontStyle.Bold), ShelfCardW - 20);
                Pen2.Text(g, title, Pen2.Ui(12f, FontStyle.Bold), hov ? Theme.Text : Theme.TextSoft,
                    card.X + 10, card.Y + ShelfImgH + 6);
            }

            if (hov) Pen2.StrokeRound(g, card, 14, Theme.Alpha(Theme.AccentNow, 190), 1.5f);
            else if (near) Pen2.StrokeRound(g, card, 14, Theme.Line, 1f);   // .shelf-card border（只给正对那张）
        }

        private void HookShelfInput()
        {
            if (_shelfHooked) return;
            _shelfHooked = true;
            MouseDown += OnShelfMouseDown;
            MouseMove += OnShelfMouseMove;
            MouseUp += OnShelfMouseUp;
        }

        private bool ShelfHitAt(Point p, out ShelfCardRef hit)
        {
            for (int i = _shelfHits.Count - 1; i >= 0; i--)
            {
                if (_shelfHits[i].Rect.Contains(p)) { hit = _shelfHits[i]; return true; }
            }
            hit = new ShelfCardRef();
            return false;
        }

        // 事件订阅在 base.OnMouseXxx(e) 里触发，先于主壳的命中/拖动逻辑；
        // 卡片不挂 AddHit（否则按下就跳走），按压位移 < 3px 才算点击（app.js:1985）。
        private void OnShelfMouseDown(object sender, MouseEventArgs e)
        {
            _shelfDragging = false;
            _shelfDragGroup = -1;
            _shelfDownPl = null;
            if (e.Button != MouseButtons.Left) return;
            if (View != ViewMode.Home || Panel != PanelKind.None) return;
            Point lp = ToLogical(e.Location);

            ShelfCardRef hit;
            if (!ShelfHitAt(lp, out hit)) return;

            _shelfDragging = true;
            _shelfMoved = false;
            _shelfDragGroup = hit.Group;
            _shelfDownX = lp.X;
            _shelfStartX = lp.X;
            _shelfDownPl = hit.Pl;
        }

        private void OnShelfMouseMove(object sender, MouseEventArgs e)
        {
            if (!_shelfDragging) return;
            if ((Control.MouseButtons & MouseButtons.Left) == 0)
            {
                _shelfDragging = false;
                _shelfDownPl = null;
                return;
            }
            int lx = ToLogical(e.Location).X;
            int dx = lx - _shelfDownX;
            _shelfDownX = lx;
            if (Math.Abs(lx - _shelfStartX) > 3) _shelfMoved = true;
            if (dx != 0 && _shelfDragGroup >= 0 && _shelfDragGroup < _shelfRot.Length)
                _shelfRot[_shelfDragGroup] = NormDeg(_shelfRot[_shelfDragGroup] + dx * ShelfDragDeg);
        }

        private void OnShelfMouseUp(object sender, MouseEventArgs e)
        {
            bool wasDrag = _shelfDragging, moved = _shelfMoved;
            var pl = _shelfDownPl;
            _shelfDragging = false;
            _shelfMoved = false;
            _shelfDragGroup = -1;
            _shelfDownPl = null;

            if (e.Button != MouseButtons.Left) return;
            if (!wasDrag || moved || pl == null) return;
            if (View != ViewMode.Home || Panel != PanelKind.None) return;
            OpenShelfPlaylist(pl);
        }

        /// <summary>封面缩略图缓存：每帧把 12 张原图（常 300–600px）缩到 120px 是主页最大的开销。
        /// 按目标尺寸分档缓存，同一张封面同一档只缩一次。</summary>
        private static readonly Dictionary<string, Bitmap> _thumbCache = new Dictionary<string, Bitmap>();
        private static readonly List<string> _thumbOrder = new List<string>();

        private static int ThumbBucket(int v)
        {
            if (v <= 64) return 64;
            if (v <= 96) return 96;
            if (v <= 128) return 128;
            if (v <= 192) return 192;
            if (v <= 256) return 256;
            if (v <= 384) return 384;
            return 512;
        }

        public static Bitmap Thumb(Image src, int w, int h)
        {
            if (src == null) return null;
            int bw = ThumbBucket(Math.Max(8, w)), bh = ThumbBucket(Math.Max(8, h));
            string k = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(src).ToString() + "|" + bw + "x" + bh;
            Bitmap b;
            if (_thumbCache.TryGetValue(k, out b) && b != null) return b;

            try
            {
                float s = Math.Max(bw / (float)src.Width, bh / (float)src.Height);
                int tw = Math.Max(1, (int)(src.Width * s)), th = Math.Max(1, (int)(src.Height * s));
                b = new Bitmap(tw, th);
                using (var tg = Graphics.FromImage(b))
                {
                    tg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    tg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    tg.DrawImage(src, new Rectangle(0, 0, tw, th));
                }
            }
            catch { return null; }

            _thumbCache[k] = b;
            _thumbOrder.Add(k);
            while (_thumbOrder.Count > 160)
            {
                var ok = _thumbOrder[0];
                _thumbOrder.RemoveAt(0);
                Bitmap ob;
                if (_thumbCache.TryGetValue(ok, out ob))
                {
                    _thumbCache.Remove(ok);
                    if (ob != null && !object.ReferenceEquals(ob, b)) ob.Dispose();
                }
            }
            return b;
        }

        private Bitmap _vinylBmp;
        private int _vinylW, _vinylH;
        private int _vinylSrc;

        /// <summary>圆角封面卡（封面 + 高光边）的位图缓存；封面没变就不重画。</summary>
        private Bitmap VinylCached(Image img, Rectangle art)
        {
            int src = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(img);
            if (_vinylBmp != null && _vinylSrc == src && _vinylW == art.Width && _vinylH == art.Height) return _vinylBmp;
            try
            {
                var bmp = new Bitmap(art.Width, art.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var gg = Graphics.FromImage(bmp))
                {
                    gg.SmoothingMode = SmoothingMode.AntiAlias;
                    var local = new Rectangle(0, 0, art.Width, art.Height);
                    gg.SetClip(Pen2.RoundRect(local, 18), CombineMode.Intersect);
                    DrawCoverFill(gg, img, local);
                    gg.ResetClip();
                    using (var pen = new Pen(Theme.White(48), 1f))
                        gg.DrawPath(pen, Pen2.RoundRect(local, 18));
                }
                var old = _vinylBmp;
                _vinylBmp = bmp; _vinylSrc = src; _vinylW = art.Width; _vinylH = art.Height;
                if (old != null) old.Dispose();
                return _vinylBmp;
            }
            catch (Exception ex)
            {
                MVPlayerNative.Core.Log.Warn("[paint] VinylCached 失败：" + ex.GetType().Name + " " + ex.Message);
                return null;
            }
        }

        // ---- 播放页底图缓存 ----
        // 经典模式每帧要先「封面模糊铺满」再盖一层 212 暗色，两段加起来实测 15ms 左右。
        // 这两段的结果只跟（当前曲目封面、自定义背景、尺寸）有关，合成一张位图缓存下来，
        // 每帧就只剩一次 DrawImageUnscaled。
        private Bitmap _nowBd;
        private int _nowBdW, _nowBdH;
        private string _nowBdKey;

        /// <summary>自定义背景是视频时不能缓存，否则画面会被冻在第一帧。</summary>
        private static bool IsVideoBg(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            string e = System.IO.Path.GetExtension(p);
            if (string.IsNullOrEmpty(e)) return false;
            switch (e.ToLowerInvariant())
            {
                case ".mp4": case ".mkv": case ".webm": case ".avi":
                case ".mov": case ".wmv": case ".m4v":
                    return true;
            }
            return false;
        }

        private static int _nowBdDbg;

        /// <summary>封面模糊 + 212 遮罩的合成缓存；失败返回 null，调用方回落到分段绘制。</summary>
        private Bitmap NowBackdrop(int w, int h)
        {
            if (w <= 0 || h <= 0 || Viz == null)
            {
                if (_nowBdDbg < 3) { _nowBdDbg++; MVPlayerNative.Core.Log.Info("[paint] NowBackdrop 跳过：w=" + w + " h=" + h + " vizNull=" + (Viz == null)); }
                return null;
            }
            string bg = St != null ? St.CustomBgPath : null;
            if (IsVideoBg(bg))
            {
                if (_nowBdDbg < 3) { _nowBdDbg++; MVPlayerNative.Core.Log.Info("[paint] NowBackdrop 跳过：视频背景 " + bg); }
                return null;
            }
            var cover = Now != null ? Now.CoverImage : null;
            // 封面是异步加载的：图没到和到了要算两张不同的底图，所以把封面对象的身份也放进 key
            string key = (Now != null ? Now.Name : "0") + "|" + (cover != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(cover).ToString() : "-") + "|" + (bg ?? "");
            if (_nowBd != null && _nowBdW == w && _nowBdH == h && _nowBdKey == key) return _nowBd;
            try
            {
                var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var gg = Graphics.FromImage(bmp))
                {
                    var rr = new Rectangle(0, 0, w, h);
                    gg.Clear(Theme.Bg);
                    Viz.PaintCoverBackdrop(gg, rr);
                    using (var veil = new SolidBrush(Color.FromArgb(212, 0, 0, 0))) gg.FillRectangle(veil, rr);
                }
                var old = _nowBd;
                _nowBd = bmp; _nowBdW = w; _nowBdH = h; _nowBdKey = key;
                if (old != null) old.Dispose();
                return _nowBd;
            }
            catch (Exception ex)
            {
                MVPlayerNative.Core.Log.Warn("[paint] NowBackdrop 失败：" + ex.GetType().Name + " " + ex.Message);
                return null;
            }
        }

        public static void DrawCoverFill(Graphics g, Image img, Rectangle dst)        {
            if (img == null || g == null) return;
            if (dst.Width <= 0 || dst.Height <= 0) return;
            try
            {
                var thumb = Thumb(img, dst.Width, dst.Height);
                if (thumb == null) return;
                if (thumb.Width <= 0 || thumb.Height <= 0) return;
                float sx = dst.Width / (float)thumb.Width, sy = dst.Height / (float)thumb.Height;
                float s = Math.Max(sx, sy);
                int w = (int)(thumb.Width * s), h = (int)(thumb.Height * s);
                if (w <= 0 || h <= 0) return;
                int x = dst.X + (dst.Width - w) / 2, y = dst.Y + (dst.Height - h) / 2;
                g.DrawImage(thumb, new Rectangle(x, y, w, h));
            }
            catch (Exception ex)
            {
                MVPlayerNative.Core.Log.Warn("[cover] DrawCoverFill 失败：" + ex.GetType().Name + " " + ex.Message);
            }
        }

        // ---- 播放页 ----

        private void PaintNow(Graphics g, Rectangle r)
        {
            int W = VW;
            bool isClassic = Viz == null || Viz.Preset == "classic" || Viz.Preset.Length == 0;

            // 「经典」是标准播放器样式：左边封面卡 + 歌名歌手，右边歌词。
            // 其余可视化模式画面本身就是主角，不再压封面卡和歌词（用户要求），否则互相打架。
            if (isClassic)
            {
                float artSize = Math.Min(r.Height * 0.56f, 300f);
                float cx = 48 + artSize / 2f;
                float cy = r.Y + r.Height * 0.44f;
                var art = new Rectangle((int)(cx - artSize / 2), (int)(cy - artSize / 2), (int)artSize, (int)artSize);

                var swN = System.Diagnostics.Stopwatch.StartNew();
                DrawVinyl(g, art);
                _profVinyl += swN.Elapsed.TotalMilliseconds;
                swN.Restart();

                var now = Now;
                string title = now != null ? now.Name : "还没有播放";
                string artist = now != null ? now.ArtistText : "选一首歌开始";
                float boxW = artSize + 60;

                Pen2.Text(g, Pen2.Ellipsis(g, title, Pen2.Ui(22f, FontStyle.Bold), boxW),
                    Pen2.Ui(22f, FontStyle.Bold), Theme.Text, 48, art.Bottom + 24);
                Pen2.Text(g, Pen2.Ellipsis(g, artist, Pen2.Ui(13f), boxW),
                    Pen2.Ui(13f), Theme.TextSub, 48, art.Bottom + 56);
                // 快捷键提示放在封面信息组下方；原来贴 r.Bottom-20 会和悬浮进度条/时间重叠
                Pen2.Text(g, "空格 播放/暂停 · ←→ 快退快进 · 滚轮 歌词偏移",
                    Pen2.Ui(10.5f), Theme.TextFaint, 48, art.Bottom + 88);
                _profTexts += swN.Elapsed.TotalMilliseconds;
                swN.Restart();

                float lx = art.Right + 56;
                float lw = W - lx - 48;
                if (lw < 240) lx = art.Right + 24;
                if (lw < 240) lw = W - lx - 24;
                var lr = new RectangleF(lx, r.Y + 8, lw, r.Height - 16);
                if (LyricVisible) PaintLyrics(g, lr);
                _profLyrics += swN.Elapsed.TotalMilliseconds;
            }

            // 快捷键提示已移到经典布局的封面信息组下方（避免与悬浮进度条重叠）；
            // 可视化模式本身是沉浸画面，不再常驻提示。
        }

        private void DrawVinyl(Graphics g, Rectangle art)
        {
            float cx = art.X + art.Width / 2f, cy = art.Y + art.Height / 2f;
            float rad = art.Width / 2f;
            Color accent = AccentColor();
            var swV = System.Diagnostics.Stopwatch.StartNew();

            // 呼吸光（设置里可以关掉）
            float e = Spec != null ? Spec.Energy : 0;
            float b = Spec != null ? Spec.Beat : 0;
            if (St.BreathLight)
                Pen2.DrawGlow(g, accent, cx, cy, rad * (1.5f + b * 0.10f), 0.20f + e * 0.18f);
            _profGlow += swV.Elapsed.TotalMilliseconds;
            swV.Restart();

            // 旋转环
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Theme.Alpha(accent, 90), 1.4f))
            {
                pen.DashStyle = DashStyle.Dash;
                pen.DashPattern = new float[] { 2f, 7f };
                float r2 = rad + 14;
                var old = g.Transform;
                g.TranslateTransform(cx, cy);
                g.RotateTransform((float)((Time * 14) % 360));
                g.DrawEllipse(pen, -r2, -r2, r2 * 2, r2 * 2);
                g.Transform = old;
            }
            _profRing += swV.Elapsed.TotalMilliseconds;
            swV.Restart();

            // 封面
            var img = Now != null ? Now.CoverImage : null;
            if (img != null)
            {
                // 「圆角裁剪 + cover 缩放 + 高光边」三项合起来是 vinyl 的大头（实测 ~20ms），
                // 只跟封面对象和尺寸有关，缓存成一张位图，每帧一次 blit。
                Bitmap vb = VinylCached(img, art);
                if (vb != null)
                {
                    g.DrawImageUnscaled(vb, art.X, art.Y);
                }
                else
                {
                    g.SetClip(new RectangleF(art.X, art.Y, art.Width, art.Height));
                    g.SetClip(Pen2.RoundRect(art, 18), CombineMode.Intersect);
                    DrawCoverFill(g, img, art);
                    g.ResetClip();
                    // 内侧高光边
                    using (var pen = new Pen(Theme.White(48), 1f))
                        g.DrawPath(pen, Pen2.RoundRect(art, 18));
                }
            }
            else
            {
                // 无封面：黑底白 M 品牌占位
                Pen2.FillRound(g, art, 18, Color.Black);
                Pen2.StrokeRound(g, art, 18, Theme.Alpha(Theme.Line, 40), 1f);
                Pen2.TextC(g, "M", Pen2.Ui(art.Width * 0.40f, FontStyle.Bold), Color.White, art);
            }
            _profCoverImg += swV.Elapsed.TotalMilliseconds;
        }

        // ---- 歌词 ----

        /// <summary>默认歌词排版（配合封面/音域回响）：左对齐杂志式，当前行白色加粗。</summary>
        private LinearGradientBrush _lyBrush;
        private string _lyBrushKey = "";

        private static Color MixColor(Color a, Color b, float t)
        {
            t = t < 0f ? 0f : (t > 1f ? 1f : t);
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        private void PaintLyricsPlain(Graphics g, RectangleF area)
        {
            if (LyricLines.Count == 0)
            {
                string s = string.IsNullOrEmpty(LyricStatus) ? "暂无歌词" : LyricStatus;
                Pen2.Text(g, s, Pen2.Ui(15f), Theme.TextSub, area.X + 8, area.Y + area.Height / 2f - 10);
                return;
            }

            // 字号跟着设置里的「歌词字号」走（30px 是基准，等比缩放）
            float sc = St != null ? Math.Max(0.6f, Math.Min(2f, St.DesktopLyricFont / 30f)) : 1f;
            float lineH = 62f * sc;   // 巨型当前行 + 翻译要的呼吸空间（30px 主字占约 40px，翻译约 17px）
            float centerY = area.Y + area.Height / 2f - 8;

            // 可见行数按可用高度算，字号调大时自动减少行数，避免歌词溢到顶栏/播放条上
            int visRows = Math.Max(2, (int)(area.Height / lineH / 2f));
            int first = Math.Max(0, (int)Math.Floor(LyricScroll) - visRows);
            int last = Math.Min(LyricLines.Count - 1, (int)Math.Ceiling(LyricScroll) + visRows);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.SetClip(area);
            // 歌词颜色跟随「设置 → 歌词颜色」：本色用于未唱/邻句/译文，高亮色用于已唱部分。
            Color lyricCol = St != null ? St.LyricColor : Theme.LyricA;
            Color lyricHi = St != null ? St.LyricHiColor : Theme.LyricB;
            for (int i = first; i <= last; i++)
            {
                float dy = (i - (float)LyricScroll);
                float y = centerY + dy * lineH + lineH / 2f - 10;
                if (y < area.Y - 40 || y > area.Bottom + 40) continue;

                float dist = Math.Abs(dy);
                var line = LyricLines[i];
                bool cur = i == LyricIndex;
                float alpha = cur ? 1f : Math.Max(0f, 0.62f - dist * 0.11f);
                if (alpha <= 0.02f) continue;

                var f = cur ? Pen2.Ui(30f * sc, FontStyle.Bold) : Pen2.Ui(16f * sc);
                string text = Pen2.Ellipsis(g, line.Text, f, area.Width - 16);

                if (cur)
                {
                    // Mineradio 式巨型渐变歌词：白 → 歌词高亮色 → 歌词本色 垂直裁剪 + 两层同色辉光
                    var sz = g.MeasureString(text, f);
                    Pen2.DrawGlow(g, lyricCol, area.X + 8 + sz.Width / 2f, y + sz.Height * 0.44f,
                        sz.Width * 0.62f, 0.16f);

                    string lpKey = text + "|" + f.Size.ToString("0.0");
                    if (_lyPathKey != lpKey || _lyPath == null)
                    {
                        if (_lyPath != null) _lyPath.Dispose();
                        _lyPath = new GraphicsPath();
                        _lyPath.AddString(text, f.FontFamily, (int)f.Style, f.Size, new PointF(0, 0),
                            StringFormat.GenericTypographic);
                        _lyPathKey = lpKey;
                    }
                    var stLy = g.Save();
                    g.TranslateTransform(area.X + 8, y);
                    // 注意：这里绝不能 using —— _lyPath 是跨帧复用的缓存路径，
                    // using 会在块结束时把它 Dispose 掉，下一帧再用就抛 ArgumentException（参数无效）。
                    var path = _lyPath;
                    {
                        using (var pen = new Pen(Color.FromArgb(64, lyricCol), Math.Max(3.2f, 4.4f * sc)))
                        {
                            pen.LineJoin = LineJoin.Round;
                            g.DrawPath(pen, path);
                        }
                        using (var pen = new Pen(Color.FromArgb(112, lyricHi), Math.Max(1.4f, 2.0f * sc)))
                        {
                            pen.LineJoin = LineJoin.Round;
                            g.DrawPath(pen, path);
                        }
                        var bounds = path.GetBounds();
                        // 渐变笔刷按 (宽度/16, LyricA, LyricB) 缓存：歌词跨帧时这一行宽度和主题色基本不变，
                        // 命中率很高。原来每帧都要 new LinearGradientBrush + ColorBlend + 设 InterpolationColors，
                        // 长行（60 字）时这笔开销不小。
                        int bwq = ((int)bounds.Width / 16) * 16;
                        if (bwq < 16) bwq = 16;
                        string brKey = bwq + "|" + lyricHi.ToArgb() + "|" + lyricCol.ToArgb();
                        if (_lyBrush == null || _lyBrushKey != brKey)
                        {
                            if (_lyBrush != null) _lyBrush.Dispose();
                            var bb = new RectangleF(0, 0, bwq + 16, Math.Max(8f, bounds.Height));
                            var nb = new LinearGradientBrush(bb, Color.White, lyricCol, 90f);
                            var blend = new ColorBlend(3);
                            blend.Colors = new Color[]
                            {
                                Color.FromArgb(255, 255, 255, 255),
                                lyricHi,
                                lyricCol
                            };
                            blend.Positions = new float[] { 0f, 0.54f, 1f };
                            nb.InterpolationColors = blend;
                            _lyBrush = nb;
                            _lyBrushKey = brKey;
                        }
                        g.FillPath(_lyBrush, path);
                    }
                    g.Restore(stLy);
                }
                else
                {
                    var col = Color.FromArgb((int)(235 * alpha), MixColor(lyricCol, Color.White, 0.45f));
                    Pen2.Text(g, text, f, col, area.X + 8, y);
                }

                if (line.Trans.Length > 0)
                {
                    var tf = Pen2.Ui(12.5f * sc);
                    var tcol = Color.FromArgb((int)(150 * alpha), MixColor(lyricCol, Color.White, 0.58f));
                    // 翻译的纵坐标要按主歌词的实际行高推，不能写死 27/21：
                    // 当前行是 30px 大写字母、行高约 40px，固定 +27 会让翻译压在歌词上。
                    float mainH = (cur ? 40f : 22f) * sc;
                    Pen2.Text(g, Pen2.Ellipsis(g, line.Trans, tf, area.Width - 16), tf, tcol, area.X + 8, y + mainH + 2f * sc);
                }
            }
            g.ResetClip();

            // 上下渐隐靠 alpha 随距离衰减实现，这里不再额外叠遮罩（叠了会在封面背景上糊出黑块）
        }

        // ---- 歌单曲目页 ----

        private void PaintTracks(Graphics g, Rectangle r)
        {
            float x = 48;
            float y = r.Y + 24;

            // 返回
            var back = new Rectangle((int)x - 4, (int)y, 32, 32);
            if (Hover(back)) Pen2.FillRound(g, back, 16, Theme.Alpha(Color.White, 10));
            Pen2.TextC(g, "‹", Pen2.Ui(22f), Hover(back) ? Theme.Text : Theme.TextSub, back);
            AddHit(back, delegate { View = Now != null ? ViewMode.Now : ViewMode.Home; }, "返回");

            bool isFavList = OpenPlaylist != null && OpenPlaylist.Id == "local-fav";

            // 歌单封面（有则显示在标题左侧，没有则标题保持原位）
            float titleX = x + 34;
            float titleY = y - 2;
            Image plCover = OpenPlaylist != null ? OpenPlaylist.CoverImage : null;
            // 每日推荐走 DailySongs 直接播放，OpenPlaylist 可能没带封面，用第一首兜底
            if (plCover == null && DailySongs != null && DailySongs.Count > 0)
                plCover = DailySongs[0].CoverImage;
            if (plCover != null)
            {
                var plr = new Rectangle((int)x + 34, (int)y - 6, 56, 56);
                g.SetClip(Pen2.RoundRect(plr, Theme.RadiusMd));
                DrawCoverFill(g, plCover, plr);
                g.ResetClip();
                titleX = plr.Right + 14;
                titleY = y + 2;
            }

            Pen2.Text(g, Pen2.Ellipsis(g, TracksTitle, Pen2.Ui(22f, FontStyle.Bold), Math.Max(120f, r.Width - (isFavList ? 520 : 420))),
                Pen2.Ui(22f, FontStyle.Bold), Theme.Text, titleX, titleY);
            Pen2.Text(g, Tracks.Count + " 首 · " + (isFavList ? "本地收藏" : Theme.SourceLabel(OpenPlaylist != null ? OpenPlaylist.Source : "")),
                Pen2.Ui(12f), Theme.TextSub, titleX + 1, titleY + 30);

            // 右上角官方时钟叠加层（OfficialOverlay）固定在 y≈74、右缘 26，节拍脉冲点还会向左扩约 34px，
            // 与这两个头部按钮处于同一行。有启用的叠加层且没有抽屉面板时，把按钮组整体左移避让；
            // 没有叠加层（或面板打开、叠加层本就跳过）时保持原位置。
            float headShift = (MVPlayerNative.Core.PluginManager.HasOverlays && Panel == PanelKind.None) ? 84f : 0f;

            // 本地收藏：导入到平台（生成网易云公开歌单，再给 QQ/酷狗/汽水 导入指引）
            if (isFavList)
            {
                var importB = new Rectangle(r.Width - 346 - (int)headShift, (int)y + 2, 132, 34);
                bool importHov = Hover(importB);
                Color neBrand = Theme.SourceColor(Src.NetEase);
                Pen2.FillRound(g, importB, 17, Theme.Alpha(neBrand, importHov ? 58 : 34));
                Pen2.StrokeRound(g, importB, 17, Theme.Alpha(neBrand, importHov ? 170 : 96), 1f);
                Pen2.TextC(g, "导入到平台", Pen2.Ui(11.5f, FontStyle.Bold),
                    importHov ? Theme.Text : Theme.TextSoft, importB);
                AddHit(importB, delegate { OpenPlaylistImportDialog(); }, "把本地收藏导入到四个平台");
            }

            // 全部加入队列（右）
            var addAll = new Rectangle(r.Width - 96 - (int)headShift, (int)y + 2, 48, 34);
            if (Hover(addAll)) Pen2.FillRound(g, addAll, 17, Theme.Alpha(Color.White, 14));
            Pen2.TextC(g, "＋", Pen2.Ui(15f), Hover(addAll) ? Theme.Text : Theme.TextSoft, addAll);
            AddHit(addAll, delegate { Enqueue(Tracks); }, "全部加入队列");

            // 播放全部（左）：矢量三角 + 文字，hover 时底色加深
            var playAll = new Rectangle(r.Width - 204 - (int)headShift, (int)y + 2, 100, 34);
            bool playAllHov = Hover(playAll);
            Pen2.FillRound(g, playAll, 17, Theme.Alpha(Theme.AccentNow, playAllHov ? 52 : 34));
            var paFont = Pen2.Ui(12f, FontStyle.Bold);
            string paLabel = "播放全部";
            var paSz = g.MeasureString(paLabel, paFont);
            float paTotal = paSz.Width + 15;
            float paStartX = playAll.X + (playAll.Width - paTotal) / 2f;
            DrawPlayGlyph(g, new RectangleF(paStartX, playAll.Y + playAll.Height / 2f - 6, 12, 12), Theme.AccentNow);
            Pen2.Text(g, paLabel, paFont, Theme.AccentNow,
                paStartX + 15, playAll.Y + (playAll.Height - paSz.Height) / 2f - 1);
            AddHit(playAll, delegate
            {
                if (Tracks.Count > 0) PlayListAt(Tracks, 0, true, TracksTitle);
            }, "播放全部");

            // 列表（底部留出悬浮胶囊 + 间距，避免最后一行被盖住）
            float listY = y + (plCover != null ? 78 : 64);
            float rowH = 56;
            // r.Bottom 只到 H-PlayerH（约胶囊中部），而胶囊上方还悬浮着进度条与时间
            // （进度条在胶囊顶上方 9px，时间再上 18px、文字约 14px 高）。
            // 原来只减 PlayerBottomGap+8，滚到最后一首时歌手名会和左下/右下的播放时间叠在一起。
            // 这里再避开「胶囊底距 + 进度时间区」，让最后一行完整落在时间文字上方。
            float listBottom = r.Bottom - Theme.PlayerBottomGap - 35f;
            var listRect = new Rectangle((int)x, (int)listY, r.Width - (int)x * 2, (int)(listBottom - listY));
            int rows = Math.Max(1, (int)(listRect.Height / rowH));
            // 绘制层 clamp：滚轮状态本身的上限由交互侧维护，这里保证滚到底时
            // 最后一行完整落在胶囊上方、且不会出现整屏空白。
            double maxScrollRows = Math.Max(0.0, (Tracks.Count * (double)rowH - listRect.Height) / rowH);
            // 回写给滚轮交互侧做上限夹紧（MainForm.OnMouseWheel），避免滚过末行后靠绘制层纠正、出现短暂空滚。
            _tracksMaxScroll = maxScrollRows;
            double effScroll = Math.Min(ScrollTracks, maxScrollRows);
            int start = (int)Math.Floor(effScroll);
            float off = (float)((effScroll - start) * rowH);

            g.SetClip(listRect);
            if (Tracks.Count == 0)
            {
                Pen2.TextC(g, "暂无歌曲", Pen2.Ui(13f), Theme.TextSub,
                    new RectangleF(listRect.X, listRect.Y + 48, listRect.Width, 30));
            }
            for (int i = start; i < Tracks.Count && i < start + rows + 1; i++)
            {
                float ry = listRect.Y + (i - start) * rowH - off;
                var row = new Rectangle(listRect.X, (int)ry, listRect.Width, (int)rowH - 4);
                var song = Tracks[i];
                bool play = Now != null && Now.Key == song.Key;
                bool hov = Hover(row) && Panel == PanelKind.None;
                HoverTrack = hov ? i : HoverTrack;

                if (play)
                {
                    Pen2.FillRound(g, row, 12, Theme.Alpha(Theme.AccentNow, 24));
                    // 播放态左侧青色指示条
                    Pen2.FillRound(g, new RectangleF(row.X, row.Y + 14, 3, row.Height - 28), 1.5f, Theme.AccentNow);
                }
                else if (hov) Pen2.FillRound(g, row, 12, Theme.Alpha(Color.White, 8));

                // 序号 / 播放指示
                var idxRect = new RectangleF(row.X + 8, row.Y, 24, row.Height);
                if (play)
                    DrawPlayGlyph(g, new RectangleF(row.X + 13, row.Y + row.Height / 2f - 6, 12, 12), Theme.AccentNow);
                else
                    Pen2.TextC(g, (i + 1).ToString("00"), Pen2.Mono(11f),
                        hov ? Theme.TextSoft : Theme.TextFaint, idxRect);

                // 歌曲封面 40×40
                var cov = new Rectangle(row.X + 38, row.Y + 6, 40, 40);
                if (song.CoverImage != null)
                {
                    // 必须 Save/Restore：直接 ResetClip 会把外层 listRect 的裁剪也清掉，
                    // 最后一行就会画到悬浮胶囊下面。
                    var covState = g.Save();
                    g.SetClip(Pen2.RoundRect(cov, 8));
                    DrawCoverFill(g, song.CoverImage, cov);
                    g.Restore(covState);
                }
                else
                {
                    Pen2.FillRound(g, cov, 8, Theme.Card);
                    Pen2.TextC(g, "♫", Pen2.Icon(15f), Theme.TextFaint, cov);
                }

                float tx2 = row.X + 90;
                float nameW = row.Width - 90 - 232;
                float songBadgeW = SongBadgeWidth(g, song, 14f);
                float nameW2 = Math.Max(24f, nameW - (songBadgeW > 0f ? songBadgeW + 6f : 0f));
                string nameDisp = Pen2.Ellipsis(g, song.Name, Pen2.Ui(13.5f, FontStyle.Bold), nameW2);
                Pen2.Text(g, nameDisp,
                    Pen2.Ui(13.5f, FontStyle.Bold),
                    play ? Theme.AccentNow : (hov ? Theme.Text : Theme.TextSoft), tx2, row.Y + 8);
                if (songBadgeW > 0f)
                {
                    float nameActual = g.MeasureString(nameDisp, Pen2.Ui(13.5f, FontStyle.Bold)).Width;
                    DrawSongBadge(g, tx2 + nameActual + 6f, row.Y + 10f, song, 14f, 1f);
                }
                Pen2.Text(g, Pen2.Ellipsis(g, song.ArtistText, Pen2.Ui(11.5f), nameW),
                    Pen2.Ui(11.5f), Theme.TextSub, tx2, row.Y + 29);

                // 加入队列按钮（右侧）
                var addBtn = new Rectangle(row.Right - 44, row.Y + 12, 28, 28);
                if (Hover(addBtn)) Pen2.FillRound(g, addBtn, 14, Theme.Alpha(Color.White, 14));
                Pen2.TextC(g, "＋", Pen2.Ui(13f), Hover(addBtn) ? Theme.Text : Theme.TextSub, addBtn);

                // 时长（加队列左侧）
                Pen2.TextR(g, FmtMs(song.DurationMs), Pen2.Mono(11f), Theme.TextFaint,
                    new RectangleF(addBtn.X - 64, row.Y, 52, row.Height));

                // 平台徽章：按文字宽度自适应（原来固定 26px，"网易云"三个字会被挤成块）
                string srcLabel = Theme.SourceLabel(song.Source);
                var badgeFont = Pen2.Ui(9f, FontStyle.Bold);
                var badgeSz = g.MeasureString(srcLabel, badgeFont);
                float badgeW = badgeSz.Width + 14;
                float badgeH = 18;
                var badge = new RectangleF(addBtn.X - 64 - 10 - badgeW,
                    row.Y + (row.Height - badgeH) / 2f, badgeW, badgeH);
                Pen2.FillRound(g, badge, 9, Theme.Alpha(Theme.SourceColor(song.Source), 210));
                Pen2.TextC(g, srcLabel, badgeFont, Color.White, badge);

                int idx = i;
                AddHit(row, delegate { PlayListAt(Tracks, idx, true, TracksTitle); }, song.Name);
                AddHit(addBtn, delegate { Enqueue(new List<Song> { Tracks[idx] }); }, "加入队列");
            }
            g.ResetClip();
        }

        /// <summary>
        /// 曲目角标：VIP/付费保留权限标识；fee=8 不再写死「低音质」，改为显示已解析到的实际流音质，
        /// 未知音质时不显示，避免把实际无损源误标成低音质。纯视觉，不改 Song/播放逻辑。
        /// </summary>
        private static string SongBadgeLabel(Song song)
        {
            if (song == null) return null;
            if (song.Fee == 1) return "VIP";
            if (song.Fee == 4) return "付费";
            if (song.Fee == 8) return QualityBadgeLabel(song.Quality);
            return null;
        }

        /// <summary>把四平台各自的 Song.Quality 原文压成短角标：无损 891k / Hi-Res 1800k / 320k MP3 / 试听。</summary>
        private static string QualityBadgeLabel(string quality)
        {
            if (string.IsNullOrEmpty(quality)) return null;
            string q = quality.Trim();
            if (q.Length == 0 || q == "未知音质") return null;
            string upper = q.ToUpperInvariant();
            if (q.Contains("试听")) return "试听";

            string bitrate = ExtractBitrateToken(q);
            string codec = "";
            if (upper.Contains("FLAC")) codec = "FLAC";
            else if (upper.Contains("MP3")) codec = "MP3";
            else if (upper.Contains("AAC")) codec = "AAC";
            else if (upper.Contains("M4A")) codec = "M4A";
            else if (upper.Contains("OGG")) codec = "OGG";
            else if (upper.Contains("OPUS")) codec = "OPUS";

            bool master = q.Contains("母带") || upper.Contains("JYMASTER") || upper.Contains("MASTER");
            bool spatial = q.Contains("全景声");
            bool hires = upper.Contains("HI-RES") || upper.Contains("HIRES") || upper.Contains("HI RES");
            bool lossless = AudioEnhancer.IsLosslessLabel(q);
            string head = "";
            if (master) head = "母带";
            else if (spatial) head = "全景声";
            else if (hires) head = "Hi-Res";
            else if (lossless) head = "无损";
            if (head.Length > 0)
                return bitrate.Length > 0 ? head + " " + bitrate : head;

            if (bitrate.Length > 0)
                return codec.Length > 0 ? bitrate + " " + codec : bitrate;
            if (codec.Length > 0) return codec;
            if (upper.Contains("STANDARD")) return "标准";
            if (upper.Contains("HIGHEST")) return "极高";
            if (upper.Contains("EXHIGH") || upper.Contains("HIGHER") || upper == "HIGH") return "高品质";
            return q.Length > 10 ? q.Substring(0, 10) + "…" : q;
        }

        private static string ExtractBitrateToken(string q)
        {
            for (int i = 0; i < q.Length; i++)
            {
                if (q[i] < '0' || q[i] > '9') continue;
                int j = i;
                while (j < q.Length && q[j] >= '0' && q[j] <= '9') j++;
                int k = j;
                while (k < q.Length && q[k] == ' ') k++;
                if (k < q.Length && (q[k] == 'k' || q[k] == 'K') && j - i >= 2 && j - i <= 4)
                    return q.Substring(i, j - i) + "k";
                i = j - 1;
            }
            return "";
        }

        /// <summary>角标宽度（含左右内边距）；无角标返回 0。</summary>
        private static float SongBadgeWidth(Graphics g, Song song, float h)
        {
            string label = SongBadgeLabel(song);
            if (string.IsNullOrEmpty(label)) return 0f;
            Font f = Pen2.Ui(8.5f, FontStyle.Bold);
            SizeF sz = g.MeasureString(label, f);
            return sz.Width + 10f;
        }

        /// <summary>
        /// 画曲目小胶囊角标。mul 为侧栏整体透明度倍率（0..1），其余位置传 1。
        /// 返回标签宽度；无角标返回 0。
        /// </summary>
        private static float DrawSongBadge(Graphics g, float x, float y, Song song, float h, float mul)
        {
            string label = SongBadgeLabel(song);
            if (string.IsNullOrEmpty(label)) return 0f;
            if (mul < 0f) mul = 0f;
            if (mul > 1f) mul = 1f;
            Color fg;
            Color bg;
            if (song.Fee == 1)
            {
                fg = Color.FromArgb((int)(235 * mul), 255, 255, 255);
                bg = Theme.Alpha(Theme.AccentNow, (int)(58 * mul));
            }
            else if (song.Fee == 4)
            {
                fg = Color.FromArgb((int)(235 * mul), Theme.DangerText.R, Theme.DangerText.G, Theme.DangerText.B);
                bg = Theme.Alpha(Theme.Danger, (int)(46 * mul));
            }
            else if (!string.IsNullOrEmpty(song.Quality) && song.Quality.Contains("试听"))
            {
                fg = Color.FromArgb((int)(235 * mul), Theme.DangerText.R, Theme.DangerText.G, Theme.DangerText.B);
                bg = Theme.Alpha(Theme.Danger, (int)(46 * mul));
            }
            else if (AudioEnhancer.IsLosslessLabel(song.Quality))
            {
                fg = Color.FromArgb((int)(235 * mul), Theme.Gold.R, Theme.Gold.G, Theme.Gold.B);
                bg = Theme.Alpha(Theme.Gold, (int)(34 * mul));
            }
            else
            {
                // 有损/普通实际流音质用强调色胶囊，和金色无损/蓝色 VIP 区分开
                fg = Color.FromArgb((int)(235 * mul), Theme.AccentNow.R, Theme.AccentNow.G, Theme.AccentNow.B);
                bg = Theme.Alpha(Theme.AccentNow, (int)(38 * mul));
            }
            Font f = Pen2.Ui(8.5f, FontStyle.Bold);
            SizeF sz = g.MeasureString(label, f);
            float w = sz.Width + 10f;
            var rect = new RectangleF(x, y, w, h);
            Pen2.FillRound(g, rect, h / 2f, bg);
            Pen2.TextC(g, label, f, fg, rect);
            return w;
        }

        /// <summary>矢量播放三角：相对按钮中心绘制，视觉重心右移 1px 抵消三角形的光学偏移。</summary>
        private static void DrawPlayGlyph(Graphics g, RectangleF r, Color c)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float s = r.Width * 0.30f;
            var pts = new PointF[]
            {
                new PointF(cx - s * 0.55f + 1.2f, cy - s),
                new PointF(cx - s * 0.55f + 1.2f, cy + s),
                new PointF(cx + s * 0.72f + 1.2f, cy)
            };
            using (var b = new SolidBrush(c)) g.FillPolygon(b, pts);
        }

        /// <summary>矢量暂停双竖条：圆角端点，比 Unicode 字形更稳。</summary>
        private static void DrawPauseGlyph(Graphics g, RectangleF r, Color c)
        {
            float barW = r.Width * 0.15f;
            float barH = r.Height * 0.40f;
            float gap = r.Width * 0.13f;
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            using (var b = new SolidBrush(c))
            {
                g.FillRectangle(b, cx - gap - barW, cy - barH / 2f, barW, barH);
                g.FillRectangle(b, cx + gap, cy - barH / 2f, barW, barH);
            }
        }

        /// <summary>矢量上一首/下一首：竖线 + 三角，和播放/暂停同一套几何风格，避免 Unicode 字形老旧。</summary>
        private static void DrawSkipGlyph(Graphics g, RectangleF r, Color c, bool next)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float k = r.Width / 40f;
            using (var b = new SolidBrush(c))
            {
                if (next)
                {
                    g.FillRectangle(b, cx + 5.5f * k, cy - 7f * k, 2f * k, 14f * k);
                    var tri = new[]
                    {
                        new PointF(cx - 6f * k, cy - 7f * k),
                        new PointF(cx + 2.5f * k, cy),
                        new PointF(cx - 6f * k, cy + 7f * k)
                    };
                    g.FillPolygon(b, tri);
                }
                else
                {
                    g.FillRectangle(b, cx - 7.5f * k, cy - 7f * k, 2f * k, 14f * k);
                    var tri = new[]
                    {
                        new PointF(cx + 6f * k, cy - 7f * k),
                        new PointF(cx - 2.5f * k, cy),
                        new PointF(cx + 6f * k, cy + 7f * k)
                    };
                    g.FillPolygon(b, tri);
                }
            }
        }

        /// <summary>自绘音量图标：GDI+ 里 emoji 🔊 没有字形，会画成豆腐块，只能手画。</summary>
        private void DrawVolumeIcon(Graphics g, Rectangle r, Color c)
        {
            float hx = r.X + 3;
            float hy = r.Y + r.Height / 2f;
            var horn = new[]
            {
                new PointF(hx, hy - 3.5f),
                new PointF(hx + 3.5f, hy - 3.5f),
                new PointF(hx + 8.5f, hy - 8f),
                new PointF(hx + 8.5f, hy + 8f),
                new PointF(hx + 3.5f, hy + 3.5f),
                new PointF(hx, hy + 3.5f),
            };
            using (var b = new SolidBrush(c)) g.FillPolygon(b, horn);
            using (var pen = new Pen(c, 1.5f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (Volume > 0.01)
                {
                    g.DrawArc(pen, hx + 5f, hy - 6f, 8f, 12f, -50f, 100f);
                    if (Volume > 0.45) g.DrawArc(pen, hx + 7.5f, hy - 10f, 13f, 20f, -50f, 100f);
                }
                else
                {
                    g.DrawLine(pen, hx + 11f, hy - 4f, hx + 17f, hy + 4f);
                    g.DrawLine(pen, hx + 17f, hy - 4f, hx + 11f, hy + 4f);
                }
            }
        }

        public static string FmtMs(int ms)
        {
            if (ms <= 0) return "--:--";
            int s = ms / 1000;
            return (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        }

        public static string FmtSec(double sec)
        {
            if (sec < 0 || double.IsNaN(sec)) sec = 0;
            int s = (int)sec;
            return (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        }

        // ================= 播放条 =================

        private void PaintPlayerBar(Graphics g)
        {
            int W = VW, H = VH;
            Color accent = AccentColor();

            // Mineradio 式悬浮胶囊：离底 16px、左右内缩、圆角 46、玻璃 + 双内发光
            var bar = new Rectangle(Theme.PlayerSideGap, H - Theme.PlayerH - Theme.PlayerBottomGap,
                W - Theme.PlayerSideGap * 2, Theme.PlayerH);
            int rad = Theme.CapsuleRadius;

            // 胶囊投影
            Pen2.Shadow(g, new Rectangle(bar.X - 2, bar.Y + 2, bar.Width + 4, bar.Height), rad);

            // 胶囊底：默认交给官方液态玻璃插件绘制（移植 Kyant0/AndroidLiquidGlass）：
            // 采样背后真实画面 → 模糊 → 胶囊边缘折射/色散 → 高光内阴影 → 主题染色。
            // 未启用插件或关掉“液态玻璃”开关就退回原来的不透明渐变胶囊，保证任何主题下都能读干净。
            bool barGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightGlass = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color glassTint = lightGlass
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.38f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                float glassPress = Math.Abs(_barPressT) < 0.0006f ? 0f : _barPressT;
                barGlass = PaintGlassSurface(g, "player", bar, rad, glassTint,
                    glassPress, lightGlass ? 0.56f : 0.38f);
                if (barGlass)
                {
                    // 极细的玻璃外沿高光（里层由插件 LiquidGlass 的边缘法线高光负责）
                    Pen2.StrokeRound(g, bar, rad, Theme.White(54), 1f);
                    Pen2.StrokeRound(g, new Rectangle(bar.X + 2, bar.Y + 2, bar.Width - 4, bar.Height - 4), rad - 2,
                        Theme.White(14), 1f);
                }
            }
            if (!barGlass)
            {
                g.FillPath(Pen2.Grad(bar,
                           Color.FromArgb(246, Theme.SurfaceCapsule.R, Theme.SurfaceCapsule.G, Theme.SurfaceCapsule.B),
                           Color.FromArgb(252, Theme.BgLift.R, Theme.BgLift.G, Theme.BgLift.B), 90f),
                           Pen2.RoundRectCached(bar, rad));
                // 外描边 + 顶部内高光，做出玻璃厚度
                Pen2.StrokeRound(g, bar, rad, Theme.White(72), 1f);
                Pen2.StrokeRound(g, new Rectangle(bar.X + 2, bar.Y + 2, bar.Width - 4, bar.Height - 4), rad - 2,
                    Theme.White(22), 1f);
            }

            int cy = bar.Y + bar.Height / 2;   // 与胶囊、左侧封面严格同一水平中心（之前 +6 整体偏下）

            // 右侧控件位置先算好：左侧歌名宽度据此自适应，窄窗口也不会压住模式/无限按钮
            float volW = 96;
            int rightEdge = bar.Right - 24;
            float vx = rightEdge - volW;
            var volIcon = new Rectangle((int)vx - 32, cy - 12, 26, 24);
            var modeB = new Rectangle(volIcon.X - 12 - 84, cy - 15, 84, 30);
            var likeB = new Rectangle(modeB.X - 10 - 32, cy - 15, 32, 30);
            var infB = new Rectangle(likeB.X - 8 - 32, cy - 15, 32, 30);

            // ---- 左侧：封面 + 曲名 ----
            // AI 音质重制状态提前查询：当前歌曲排队/修复中时占用左侧副标题行（作者位置），
            // 不再塞在中间控制区右侧被截成「AI 正在修...」。
            bool aiShow = false, aiActive = false;
            int aiPct = -1;
            if (Now != null && St != null && St.AiEnhance && AiService != null)
                aiShow = AiService.TryGetEnhanceState(Now, out aiActive, out aiPct);

            var cov = new Rectangle(bar.X + 16, bar.Y + 16, bar.Height - 32, bar.Height - 32);
            if (Now != null && Now.CoverImage != null)
            {
                g.SetClip(Pen2.RoundRect(cov, Theme.RadiusMd));
                DrawCoverFill(g, Now.CoverImage, cov);
                g.ResetClip();
            }
            else
            {
                Pen2.FillRound(g, cov, Theme.RadiusMd, Theme.Card);
                Pen2.TextC(g, "♫", Pen2.Icon(22f), Theme.TextFaint, cov);
            }
            if (Hover(cov) && Now != null) Pen2.StrokeRound(g, cov, Theme.RadiusMd, Theme.Alpha(accent, 150), 1f);
            AddHit(cov, delegate { if (Now != null) View = ViewMode.Now; }, "回到播放页");

            float tx = cov.Right + 16;
            string barName = Now != null ? Now.Name : "未在播放";
            float barFeeW = Now != null ? SongBadgeWidth(g, Now, 14f) : 0f;
            // 左侧文字不能越过中间播放控制区（窄窗时右侧控件虽已自适应，仍要与上一首按钮留 18px 间隔）
            float centerLimit = W / 2 - 104 - 18;
            float leftAvail = Math.Max(60f, Math.Min(infB.X - 14f, centerLimit) - tx);
            float barNameW = Math.Max(80f, Math.Min(260f, leftAvail - (barFeeW > 0f ? barFeeW + 6f : 0f)));
            string barNameDisp = Pen2.Ellipsis(g, barName, Pen2.Ui(14f, FontStyle.Bold), barNameW);
            Pen2.Text(g, barNameDisp, Pen2.Ui(14f, FontStyle.Bold), Theme.Text, tx, bar.Y + 25);
            if (barFeeW > 0f && Now != null)
            {
                float barNameActual = g.MeasureString(barNameDisp, Pen2.Ui(14f, FontStyle.Bold)).Width;
                DrawSongBadge(g, tx + barNameActual + 6f, bar.Y + 28f, Now, 14f, 1f);
            }
            // 副标题行：AI 修复中显示完整状态；平时显示作者，超长时横向无缝滚动，不再直接省略号截断
            if (aiShow)
            {
                float pulse = 0.55f + 0.45f * (float)Math.Sin(Time * 6.0);
                Pen2.DrawGlow(g, Theme.AccentNow, tx + 4, bar.Y + 58, 9, 0.45f * pulse);
                g.FillEllipse(Pen2.B(Theme.AccentNow), tx, bar.Y + 54, 8, 8);
                string aiText = "AI 正在修复音质";
                if (aiActive && aiPct >= 0) aiText += " · " + aiPct + "%";
                var aiFont = Pen2.Ui(12f, FontStyle.Bold);
                float aiAvail = Math.Max(40f, leftAvail - 14f);
                Pen2.Text(g, Pen2.Ellipsis(g, aiText, aiFont, aiAvail), aiFont, Theme.AccentNow, tx + 14, bar.Y + 49);
            }
            else
            {
                var artistFont = Pen2.Ui(12f);
                string artistDisp = Now != null ? Now.ArtistText : "选一首歌开始";
                float artistW = Pen2.Measure(g, artistDisp, artistFont).Width;
                if (artistW > leftAvail)
                {
                    // 无缝跑马灯：第一份向左滑出，第二份紧跟在 gap 后从右侧进入，循环衔接
                    const float marqueeGap = 40f;
                    float span = artistW + marqueeGap;
                    float offset = (float)((Time * 26.0) % span);
                    var oldClip = g.Save();
                    g.SetClip(new RectangleF(tx, bar.Y + 46, leftAvail + 1f, 26f), CombineMode.Intersect);
                    Pen2.Text(g, artistDisp, artistFont, Theme.TextSub, tx - offset, bar.Y + 50);
                    Pen2.Text(g, artistDisp, artistFont, Theme.TextSub, tx - offset + span, bar.Y + 50);
                    g.Restore(oldClip);
                }
                else
                {
                    Pen2.Text(g, artistDisp, artistFont, Theme.TextSub, tx, bar.Y + 50);
                }
            }

            // ---- 中间：控制按钮（正圆 58） ----
            var prevB = new Rectangle(W / 2 - 104, cy - 20, 40, 40);
            var playB = new Rectangle(W / 2 - 29, cy - 29, 58, 58);
            var nextB = new Rectangle(W / 2 + 64, cy - 20, 40, 40);

            _prevBtnRect = prevB;
            bool prevHov = Hover(prevB);
            if (prevHov) Pen2.FillRound(g, prevB, 20, Theme.Alpha(Color.White, 16));
            DrawSkipGlyph(g,
                new RectangleF(prevB.X + (prevHov ? -1.5f : 0f), prevB.Y, prevB.Width, prevB.Height),
                prevHov ? Theme.Text : Theme.TextSoft, false);
            AddHit(prevB, Prev, "上一首（点击 / 悬停滚轮" +
                (St != null && !string.IsNullOrEmpty(St.HotkeyPrev) ? " / " + HotkeySpec.Display(St.HotkeyPrev) : " / Ctrl+←") + "）");

            bool playing = Engine.State == PlayState.Playing;
            Pen2.DrawGlow(g, accent, playB.X + 29, playB.Y + 29, 42, playing ? 0.46f : 0.22f);
            g.FillEllipse(Pen2.B(accent), playB);
            if (Hover(playB)) g.FillEllipse(Pen2.B(Theme.White(60)), playB);
            // 播放/暂停用矢量多边形绘制：Unicode 符号在不同 Windows 版本上字形、居中都不一致
            var glyphCol = Color.FromArgb(2, 22, 20);
            if (playing) DrawPauseGlyph(g, playB, glyphCol);
            else DrawPlayGlyph(g, playB, glyphCol);
            AddHit(playB, TogglePlay, playing ? "暂停 (空格)" : "播放 (空格)");

            _nextBtnRect = nextB;
            bool nextHov = Hover(nextB);
            if (nextHov) Pen2.FillRound(g, nextB, 20, Theme.Alpha(Color.White, 16));
            DrawSkipGlyph(g,
                new RectangleF(nextB.X + (nextHov ? 1.5f : 0f), nextB.Y, nextB.Width, nextB.Height),
                nextHov ? Theme.Text : Theme.TextSoft, true);
            AddHit(nextB, Next, "下一首（点击 / 悬停滚轮" +
                (St != null && !string.IsNullOrEmpty(St.HotkeyNext) ? " / " + HotkeySpec.Display(St.HotkeyNext) : " / Ctrl+→") + "）");

            // ---- 右侧：模式 / 喜欢 / 无限 / 音量 ----
            if (Hover(volIcon)) Pen2.FillRound(g, volIcon, 12, Theme.Alpha(Color.White, 12));
            DrawVolumeIcon(g, volIcon, Hover(volIcon) ? Theme.Text : Theme.TextSub);
            AddHit(volIcon, delegate
            {
                ShowOutputDeviceMenuAtControl(
                    new RectangleF(volIcon.X, volIcon.Y, volIcon.Width, volIcon.Height));
            }, "输出设备：" + CurrentOutputDeviceName() + "（点击切换）");

            var vtrack = new RectangleF(vx, cy - 1.5f, volW, 3);
            Pen2.FillRound(g, vtrack, 1.5f, Theme.Alpha(Color.White, 26));
            double va = VolumeAnim;
            if (va > 0.01)
                Pen2.FillRound(g, new RectangleF(vtrack.X, vtrack.Y, (float)(vtrack.Width * va), 3), 1.5f,
                    Theme.Alpha(Theme.Text, 210));
            // 手柄常态隐藏，hover / 拖动才浮出
            if (Hover(volIcon) || Hover(new Rectangle((int)vtrack.X, (int)vtrack.Y - 10, (int)vtrack.Width, 22)) || _dragVol)
                g.FillEllipse(Pen2.B(Theme.Text), (float)(vtrack.X + vtrack.Width * va) - 5, vtrack.Y - 3.5f, 10, 10);
            VolBarRect = new RectangleF(vtrack.X - 8, vtrack.Y - 10, vtrack.Width + 16, 22);
            AddHit(new Rectangle((int)VolBarRect.X, (int)VolBarRect.Y, (int)VolBarRect.Width, (int)VolBarRect.Height),
                delegate { _dragVol = true; ApplyVolumeFromX(MousePos.X); }, "音量");

            // 播放模式：胶囊按钮 + 点开的四模式选择菜单（列表循环/单曲循环/随机播放/顺序播放）
            _modeBtnRect = modeB;
            bool modeHot = Hover(modeB) || ModeMenuOpen;
            if (ModeMenuOpen) Pen2.FillRound(g, modeB, 15, Theme.Alpha(accent, 44));
            else if (Hover(modeB)) Pen2.FillRound(g, modeB, 15, Theme.Alpha(Color.White, 12));
            if (modeHot) Pen2.StrokeRound(g, modeB, 15,
                ModeMenuOpen ? Theme.Alpha(accent, 150) : Theme.White(26), 1f);
            Pen2.TextC(g, ModeLabel(St.Mode), Pen2.Ui(11f, ModeMenuOpen ? FontStyle.Bold : FontStyle.Regular),
                modeHot ? Theme.Text : Theme.TextSub, modeB);
            AddHit(modeB, delegate
            {
                UserMenu = false;
                ModeMenuOpen = !ModeMenuOpen;
                Invalidate();
            }, "播放模式：" + ModeLabel(St.Mode) + "（点击选择）");

            if (Hover(likeB)) Pen2.FillRound(g, likeB, 15, Theme.Alpha(Color.White, 12));
            bool favCur = IsFavorite(Now);
            Pen2.TextC(g, favCur ? "♥" : "♡", Pen2.Icon(15f), favCur ? Theme.Gold : (Hover(likeB) ? Theme.Gold : Theme.TextDim), likeB);
            AddHit(likeB, delegate { ToggleFavorite(Now); }, favCur ? "取消喜欢" : "加入我喜欢");

            // 无限听歌开关（Ctrl+I）：始终显示，窄窗口靠左侧歌名自适应让位
            bool infOn = LocalRecommender.InfiniteEnabled;
            if (infOn) Pen2.FillRound(g, infB, 15, Theme.Alpha(Theme.AccentNow, 46));
            else if (Hover(infB)) Pen2.FillRound(g, infB, 15, Theme.Alpha(Color.White, 12));
            if (infOn) Pen2.StrokeRound(g, infB, 15, Theme.Alpha(Theme.AccentNow, 110), 1f);
            Pen2.TextC(g, "∞", Pen2.Ui(15f, FontStyle.Bold),
                infOn ? Theme.AccentNow : (Hover(infB) ? Theme.TextSoft : Theme.TextDim), infB);
            AddHit(infB, ToggleInfinite,
                infOn ? "关闭无限听歌（Ctrl+I）" : "无限听歌：按收藏、历史和偏好歌手自动续歌（Ctrl+I）");

            // ---- 进度条：悬浮在胶囊上方 10px，3px 细线，手柄 hover 才出现 ----
            double dur = Engine.DurationSec > 0 ? Engine.DurationSec : (Now != null ? Now.DurationMs / 1000.0 : 0);
            double pos = Seeking ? SeekValue : Engine.PositionSec;
            if (dur <= 0) pos = 0;
            float prog = dur > 0 ? (float)Math.Max(0, Math.Min(1, pos / dur)) : 0;

            float barX = bar.X + 28;
            float barW = bar.Width - 56;
            float barY = bar.Y - 9;
            var track = new RectangleF(barX, barY, barW, 3);
            bool fbPlugin = Viz != null && View == ViewMode.Now && Viz.IsPluginFullBleed();
            if (fbPlugin)
            {
                Pen2.FillRound(g, new RectangleF(barX - 1, barY - 0.5f, barW + 2, 5f), 2.5f, Theme.Alpha(Color.Black, 72));
            }
            Pen2.FillRound(g, track, 1.5f, fbPlugin ? Theme.Alpha(Color.White, 88) : Theme.Alpha(Color.White, 30));
            if (prog > 0)
                Pen2.FillRound(g, new RectangleF(barX, barY, Math.Max(2, barW * prog), 3), 1.5f, accent);
            float kx = barX + barW * prog;
            bool seekHot = Hover(new Rectangle((int)barX, (int)barY - 10, (int)barW, 22)) || _dragSeek;
            if (seekHot)
            {
                Pen2.DrawGlow(g, accent, kx, barY + 1.5f, 12, 0.75f);
                g.FillEllipse(Pen2.B(Color.White), kx - 5, barY - 3.5f, 10, 10);
            }

            SeekBarRect = new RectangleF(barX - 8, barY - 10, barW + 16, 22);
            AddHit(new Rectangle((int)SeekBarRect.X, (int)SeekBarRect.Y, (int)SeekBarRect.Width, (int)SeekBarRect.Height),
                delegate { _dragSeek = true; ApplySeekFromX(MousePos.X); }, "拖动跳转");

            // 时间：进度条上方的等宽小字（TextSub 保证在模糊封面上可读；满铺插件绸面高光上加深色柔影保证对比度）
            if (fbPlugin)
            {
                Font tf = Pen2.Mono(10.5f);
                Color shCol = Color.FromArgb(170, 0, 0, 0);
                Color fgCol = Color.FromArgb(240, 245, 250, 255);
                Pen2.Text(g, FmtSec(pos), tf, shCol, barX, barY - 17);
                Pen2.TextR(g, FmtSec(dur), tf, shCol, new RectangleF(barX + barW - 60, barY - 17, 60, 14));
                Pen2.Text(g, FmtSec(pos), tf, fgCol, barX, barY - 18);
                Pen2.TextR(g, FmtSec(dur), tf, fgCol, new RectangleF(barX + barW - 60, barY - 18, 60, 14));
            }
            else
            {
                Pen2.Text(g, FmtSec(pos), Pen2.Mono(10.5f), Theme.TextSub, barX, barY - 18);
                Pen2.TextR(g, FmtSec(dur), Pen2.Mono(10.5f), Theme.TextSub,
                    new RectangleF(barX + barW - 60, barY - 18, 60, 14));
            }

            // 加载指示：宽度夹在下一首按钮与右侧模式按钮之间，窄窗口省略而不是压到模式按钮上
            if (Loading)
            {
                float ax = W / 2f + 128;
                float ay = cy;
                float ang = (float)((Time * 260) % 360);
                var old = g.Transform;
                g.TranslateTransform(ax, ay);
                g.RotateTransform(ang);
                using (var pen = new Pen(Theme.AccentNow, 2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, -7, -7, 14, 14, 0, 260);
                }
                g.Transform = old;
                float loadW = infB.X - 12f - (ax + 14f);
                if (loadW > 30f)
                    Pen2.Text(g, Pen2.Ellipsis(g, LoadText, Pen2.Ui(11f), loadW), Pen2.Ui(11f), Theme.TextDim, ax + 14, ay - 8);
            }
            PaintResizeGrip(g);
        }

        /// <summary>右下角缩放握把：提示可以拖住这里等比例放大/缩小整个界面（含字体）。</summary>
        private void PaintResizeGrip(Graphics g)
        {
            if (_fullScreen) return;
            float x = VW - 7f, y = VH - 7f;
            Color c = Theme.Alpha(Theme.TextSub, 170);
            Pen2.Line(g, x - 10f, y, x, y - 10f, c, 1.2f);
            Pen2.Line(g, x - 6f, y, x, y - 6f, c, 1.2f);
            Pen2.Line(g, x - 2f, y, x, y - 2f, c, 1.2f);
        }

        // ================= 播放模式菜单 =================

        /// <summary>点击底部播放模式胶囊后弹出的四模式选择菜单（盖在播放条上方）。</summary>
        private void PaintModeMenu(Graphics g)
        {
            if (!ModeMenuOpen && _modeMenuAnim <= 0.01f) return;
            if (_fullScreen || _modeBtnRect.Width <= 0) { ModeMenuOpen = false; return; }

            bool interactive = ModeMenuOpen;
            float mt = Ease.OutCubic(Ease.Clamp01(_modeMenuAnim));
            int op = (int)(255 * mt);
            bool prevSuppress = _suppressHits;
            if (!interactive) _suppressHits = true;
            try
            {
            // 全屏拦截底层点击：点菜单外任意位置只关闭菜单
            AddHit(new Rectangle(0, 0, VW, VH),
                delegate { ModeMenuOpen = false; }, null, CursorKind.Default);

            PlayMode[] modes = { PlayMode.List, PlayMode.Single, PlayMode.Shuffle, PlayMode.Sequential };
            string[] labels = { "列表循环", "单曲循环", "随机播放", "顺序播放" };
            string[] descs = { "播完最后一首后回到开头继续", "当前歌曲循环播放", "队列内随机切歌", "按队列顺序播放，播完停止" };

            const int w = 224;
            const int headH = 34;
            const int rowH = 42;
            const int pad = 6;
            int h = headH + modes.Length * rowH + pad;
            int x = _modeBtnRect.Right - w + 10;
            if (x < 16) x = 16;
            if (x + w > VW - 16) x = VW - w - 16;
            int y = _modeBtnRect.Y - h - 12;
            if (y < 64) y = _modeBtnRect.Bottom + 10;
            // 从按钮方向弹出（14px 位移 + 180ms easeOutCubic 淡入），命中框跟着最终位置走
            y += (int)((1f - mt) * 14f);
            var box = new Rectangle(x, y, w, h);

            Pen2.Shadow(g, box, 14, (int)(120 * mt), 5);
            bool mmGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightMm = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color mmTint = lightMm
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.38f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                mmGlass = PaintGlassSurface(g, "modemenu", box, 14, mmTint, 0f,
                    lightMm ? 0.56f : 0.40f, Math.Max(0.05f, mt));
            }
            if (!mmGlass) Pen2.FillRound(g, box, 14, Color.FromArgb((int)(250 * mt), 12, 16, 26));
            Pen2.StrokeRound(g, box, 14, Theme.Alpha(Theme.Line, op), 1f);
            Pen2.TextL(g, "播放模式", Pen2.Ui(10.5f, FontStyle.Bold), Theme.Alpha(Theme.TextDim, op),
                new RectangleF(box.X + 16, box.Y, 120, headH), 0f);
            AddHit(box, delegate { }, null, CursorKind.Default);

            for (int i = 0; i < modes.Length; i++)
            {
                var row = new Rectangle(box.X + pad, box.Y + headH + i * rowH, box.Width - pad * 2, rowH - 2);
                bool cur = St.Mode == modes[i];
                bool hov = Hover(row);
                if (cur) Pen2.FillRound(g, row, 10, Theme.Alpha(Theme.AccentNow, (int)(30 * mt)));
                else if (hov) Pen2.FillRound(g, row, 10, Theme.Alpha(Color.White, (int)(10 * mt)));

                var dot = new Rectangle(row.X + 12, row.Y + (row.Height - 8) / 2, 8, 8);
                if (cur)
                {
                    Pen2.FillRound(g, dot, 4, Theme.Alpha(Theme.AccentNow, op));
                }
                else
                {
                    using (var ring = new Pen(Theme.Alpha(Theme.TextFaint, op), 1f))
                        g.DrawEllipse(ring, dot.X, dot.Y, dot.Width, dot.Height);
                }
                Pen2.TextL(g, labels[i], Pen2.Ui(12.5f, cur ? FontStyle.Bold : FontStyle.Regular),
                    Theme.Alpha(cur ? Theme.Text : Theme.TextSoft, op), new RectangleF(row.X + 30, row.Y + 3, row.Width - 38, 19));
                Pen2.TextL(g, Pen2.Ellipsis(g, descs[i], Pen2.Ui(10.5f), row.Width - 38),
                    Pen2.Ui(10.5f), Theme.Alpha(cur ? Theme.TextSub : Theme.TextDim, op),
                    new RectangleF(row.X + 30, row.Y + 21, row.Width - 38, 17));

                PlayMode chosen = modes[i];
                string chosenLabel = labels[i];
                AddHit(row, delegate
                {
                    ModeMenuOpen = false;
                    SetMode(chosen);
                }, "切换到" + chosenLabel);
            }
            }
            finally { _suppressHits = prevSuppress; }
        }

        // ================= 提示 =================

        private void PaintToast(Graphics g)
        {
            if (ToastT <= 0 || string.IsNullOrEmpty(ToastText)) return;
            float a = (float)Math.Min(1, ToastT / 0.35);
            var f = Pen2.Ui(12.5f);
            float tw = g.MeasureString(ToastText, f).Width + 36;
            float x = VW / 2f - tw / 2f;
            float y = VH - Theme.PlayerH - Theme.PlayerBottomGap - 96;
            var r = new RectangleF(x, y, tw, 40);
            // 液态玻璃 Toast；淡入透明度通过 opacity 传给玻璃插件，插件不可用时回退实底
            bool toastGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightToast = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color tTint = lightToast
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.34f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.30f);
                toastGlass = PaintGlassSurface(g, "toast", Rectangle.Round(r), 20, tTint, 0f,
                    lightToast ? 0.55f : 0.42f, Math.Max(0.05f, a));
            }
            if (!toastGlass) Pen2.FillRound(g, r, 20, Color.FromArgb((int)(236 * a), 22, 28, 40));
            Pen2.StrokeRound(g, r, 20, Color.FromArgb((int)(70 * a), 255, 255, 255), 1f);
            Pen2.TextC(g, ToastText, f, Color.FromArgb((int)(250 * a), 232, 236, 246), r);
        }

        private void ShowTip(Graphics g, Rectangle anchor, string text)
        {
            var f = Pen2.Ui(11f);
            float tw = g.MeasureString(text, f).Width + 20;
            var r = new RectangleF(anchor.X + anchor.Width / 2f - tw / 2f, anchor.Bottom + 8, tw, 26);
            bool tipGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightTip = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color tipTint = lightTip
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.36f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                tipGlass = PaintGlassSurface(g, "tip", Rectangle.Round(r), 13, tipTint, 0f,
                    lightTip ? 0.56f : 0.42f);
            }
            if (!tipGlass) Pen2.FillRound(g, r, 13, Color.FromArgb(240, 22, 28, 40));
            Pen2.StrokeRound(g, r, 13, Theme.Line, 1f);
            Pen2.TextC(g, text, f, Theme.Text, r);
        }

        // ---------------- 账号辅助 ----------------

        public Account CurrentAccount()
        {
            try
            {
                for (int i = 0; i < Src.Searchable.Length; i++)
                {
                    var acc = St.GetAccount(Src.Searchable[i]);
                    if (acc != null && acc.Logged) return acc;
                }
            }
            catch { }
            return null;
        }
        // ================= 启动动画 =================

        private void PaintBoot(Graphics g)
        {
            if (St == null || St.BootStyle == "none") return;
            // BootT 从 1.7 单调衰减到 0，遮罩只播一次：
            //   1.7 ~ 0.65  不透明（显示）
            //   0.65 ~ 0     淡出
            // 以前用 (BootT-0.85)/0.65 当 outT，BootT 越小 outT 越负 → clamp 0 → alpha 恒 255，
            // 结果启动 2 秒后遮罩不但没消失，还把整个界面永久盖住。
            // 墙钟硬超时双保险：即使主循环没跑到，启动遮罩也不会永久盖住界面
            if (BootT <= 0 || Environment.TickCount - _bootStartTick > 6000) return;
            int W = VW, H = VH;
            float outT = (float)Math.Max(0, Math.Min(1, (0.65 - BootT) / 0.65));
            float inT = (float)Math.Max(0, Math.Min(1, (1.7 - BootT) / 0.30));
            int a = (int)(255 * (1 - Ease.InOutCubic(outT)));
            if (a <= 2) return;

            Color accent = AccentColor();
            g.FillRectangle(Pen2.B(Color.FromArgb(a, 5, 7, 13)), 0, 0, W, H);
            float cx = W / 2f, cy = H / 2f - 16;

            if (St.BootStyle == "ring")
            {
                for (int i = 0; i < 3; i++)
                {
                    float ph = (float)((BootT * 1.5 + i * 0.33) % 1.0);
                    float rr = 30 + ph * 190;
                    int aa = (int)((1 - ph) * 150 * (1 - outT));
                    if (aa <= 2) continue;
                    using (var pen = new Pen(Color.FromArgb(aa, accent), 2f - ph * 1.2f))
                        g.DrawEllipse(pen, cx - rr, cy - rr, rr * 2, rr * 2);
                }
                Pen2.DrawGlow(g, accent, cx, cy, 34, 0.85f * (1 - outT));
            }
            else
            {
                // 3D 旋转：一圈倾斜的椭圆轨道 + 中心光点
                float rot = (float)(BootT * 220);
                var state = g.Save();
                g.TranslateTransform(cx, cy);
                g.RotateTransform(-18f);
                for (int i = 0; i < 26; i++)
                {
                    float a2 = (float)((rot + i * (360.0 / 26)) * Math.PI / 180.0);
                    float rx = 96f, ry = 34f;
                    float px = (float)Math.Cos(a2) * rx;
                    float py = (float)Math.Sin(a2) * ry;
                    float depth = 0.45f + 0.55f * (float)((Math.Sin(a2) + 1) / 2);
                    int aa = (int)((1 - outT) * 235 * depth);
                    float sz = 2f + depth * 3f;
                    g.FillEllipse(Pen2.B(Color.FromArgb(aa, 255, 255, 255)), px - sz / 2, py - sz / 2, sz, sz);
                }
                g.Restore(state);
                Pen2.DrawGlow(g, accent, cx, cy, 46, 0.75f * (1 - outT) * inT);
                g.FillEllipse(Pen2.B(Color.FromArgb(a, accent)), cx - 6, cy - 6, 12, 12);
            }

            // 品牌名
            float bs = 0.86f + 0.14f * Ease.OutCubic(inT);
            var f = Pen2.Ui(26f * bs, FontStyle.Bold);
            Pen2.TextC(g, "MVPlayer", f, Color.FromArgb((int)(a * inT), 255, 255, 255),
                new RectangleF(0, cy + 74, W, 40));
            Pen2.TextC(g, "native · 四个平台汇成一张歌单", Pen2.Ui(11.5f),
                Color.FromArgb((int)(a * inT * 0.55f), 200, 212, 228), new RectangleF(0, cy + 112, W, 22));
        }

    }
}
