// 主窗体：状态、输入分发、业务逻辑。绘制在 MainForm.Paint.cs。
// 界面全自绘（immediate mode），每帧重建命中区，状态用缓动过渡。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MVPlayerNative.Core;
using MVPlayerNative.Player;
using MVPlayerNative.Platforms;

namespace MVPlayerNative.UI
{
    internal enum ViewMode { Home, Now, Tracks, Plugin }
    internal enum PanelKind { None, Preset, Queue, Playlist, Settings, Mixer, Login, Shelf, Search, Plugins, Import }

    internal sealed partial class MainForm : Form, MVPlayerNative.Core.IPluginHost
    {
        // ---------------- 服务 ----------------
        public Settings St;
        public AudioEngine Engine;
        public AudioProxy Proxy;
        public SpectrumAnalyzer Spec;
        public Aggregator Agg;
        public VizEngine Viz;
        public StreamResolver Resolver;        // 多来源解析（含单源 6.5s 超时、最多 3 源）
        public NextTrackPrefetcher Prefetch;   // 下一首预取（常驻，缓存容量 120）
        public LyricWarmer LyricWarm;           // 队列/歌单歌词后台预热（零等待命中持久缓存）
        public AiEnhanceService AiService;      // AI 重制（实验，后台缓存，不阻塞播放）

        // ---------------- 数据 ----------------
        public Song Now;
        public readonly List<Song> Queue = new List<Song>();
        public int QueueIndex = -1;
        public readonly List<Playlist> HomeCards = new List<Playlist>();
        private int _homeLoadGen;   // LoadHome 的代次：只有最新一次的结果才允许写进 HomeCards
        private int _homeRenderGen = -1;
        private int _homeRenderTick;
        private string _lastHomeSignature = "";
        private DateTime _dailyDay; // 上次加载每日推荐的那一天（跨天要重新拉，否则挂一整夜看到的还是昨天的日推）
        public readonly List<Playlist> Shelf = new List<Playlist>();
        public readonly List<Song> DailySongs = new List<Song>();
        public readonly List<Song> Results = new List<Song>();
        public readonly List<Song> Tracks = new List<Song>();
        public Playlist OpenPlaylist;
        public string TracksTitle = "";
        public int TracksIndex = -1;

        // ---------------- 歌词 ----------------
        public readonly List<LyricLine> LyricLines = new List<LyricLine>();
        public int LyricIndex = -1;
        public double LyricScroll;        // 平滑滚动位置（行单位，浮点）
        public double LyricTarget;
        public string LyricStatus = "";
        public bool LyricVisible = true;

        // ---------------- 界面状态 ----------------
        public ViewMode View = ViewMode.Home;
        public PanelKind Panel = PanelKind.None;
        private PanelKind _lastPanelKind = PanelKind.None;   // 关闭动画期间继续绘制最后打开的面板
        private bool _suppressHits;                          // 关闭动画只画不收命中，避免残影拦截点击
        private ViewMode _viewSeen = ViewMode.Home;
        private double _viewAnim = 1;                        // 视图切换淡入+上移 0..1
        internal float StageSlideY;                            // 视图切换时舞台下移量（逻辑像素，Stage3D 物理像素直绘要手动加）
        private float _userMenuAnim;                         // 头像菜单 0..1
        private float _modeMenuAnim;                         // 播放模式菜单 0..1
        private float _searchHistAnim;                       // 搜索历史下拉 0..1
        public bool UserMenu;
        public bool ModeMenuOpen;          // 底部播放模式弹出菜单
        private Rectangle _modeBtnRect;     // 播放模式按钮客户区矩形（绘制层回写，菜单锚点）
        public bool EqDevicePickerOpen;    // 调音台「设备适配」应用内液态玻璃选择器
        private float _eqDeviceAnim;        // 设备选择器弹出/收起 0..1
        private int _eqDeviceGroup;         // 当前选中的品牌分组索引
        private float _eqDeviceScroll;      // 右侧设备列表滚动位置（逻辑像素）
        private float _eqDeviceMaxScroll;   // 右侧设备列表最大可滚动距离
        private Rectangle _eqDeviceBox = Rectangle.Empty;       // 选择器整体矩形（逻辑坐标）
        private Rectangle _eqDeviceListRect = Rectangle.Empty;  // 右侧设备列表可视区域
        public double PanelT;             // 0..1 面板滑入
        private double _panelGoal;         // 面板动画的目标值（0 或 1）
        private double _panelFrom;         // 本次动画的起点
        private double _panelElapsed;      // 本次动画已走的时间（秒）
        public string SrcTab = Src.All;
        public string Query = "";
        public bool Searching;
        public bool Loading;
        public string LoadText = "";
        public double ToastT;
        public string ToastText = "";
        public int HoverResult = -1;
        public int HoverTrack = -1;
        public int HoverShelf = -1;
        public int HoverQueue = -1;
        public double ScrollResults;
        /// <summary>搜索下拉去重后的最大可滚行数（PaintSearchDrop 回写）。</summary>
        private double _resultsMaxScroll;
        public double ScrollTracks;
        /// <summary>歌单列表可滚动的最大行数（绘制层按视口高度/行高算出后回写），滚轮侧据此夹紧。</summary>
        private double _tracksMaxScroll;
        public double ScrollQueue;
        /// <summary>队列面板当前可见行数（PaintQueueBody 回写），无限追加后据此滚到底部。</summary>
        private int _queueVisibleRows = 8;
        /// <summary>底部上一首/下一首按钮的客户区矩形（Paint 回写），供悬停滚轮切歌命中。</summary>
        private Rectangle _prevBtnRect, _nextBtnRect;
        public double ScrollHome;
        /// <summary>可视化面板的当前分类：0 = 视觉效果（Mineradio），1 = 沉浸歌词（Folia）。</summary>
        public int PresetTab;
        /// <summary>可视化面板的滚动偏移（分类内模式多于一屏时用）。</summary>
        public double ScrollPreset;
        public double ScrollShelf;
        /// <summary>歌单抽屉当前可见行数（PaintShelfBody 回写）。</summary>
        private int _shelfVisibleRows = 8;
        public double Volume = 0.85;
        public double VolumeAnim = 0.85;
        public bool Seeking;
        public bool SearchFocus;
        public double BootT = 1.7;
        // 启动遮罩墙钟硬超时：即使 UI 线程被阻塞、定时器停摆，最多 6 秒也强制消失，
        // 避免“卡在进入动画”（BootT 只靠 Delta 衰减，卡顿/异常时可能迟迟不归零）。
        private readonly int _bootStartTick = Environment.TickCount;

        // ---------------- 时间 ----------------
        public double Time;
        public double Delta = 0.016;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _lastClock;

        // ---------------- 输入 ----------------
        public Point MousePos = new Point(-9999, -9999);
        public bool MouseIn;
        // ---- 整窗等比缩放（窗口多大，界面和字体就按同一比例放大/缩小）----
        // 设计基准 1024×640：窗口比它大时整个界面（含字体）等比放大，
        // 比它小时等比缩小；默认 1180×720 会得到约 1.125 倍，1366×728 约 1.14 倍。
        private const float UiDesignW = 1024f;
        private const float UiDesignH = 640f;
        private float _uiScale = 1f;
        private int _vw = 1024, _vh = 640;
        private float _searchBoxFontScale;
        public int VW { get { return _vw; } }
        public int VH { get { return _vh; } }
        public float UiScale { get { return _uiScale; } }

        private void UpdateUiScale()
        {
            int cw = ClientSize.Width, ch = ClientSize.Height;
            if (cw <= 0 || ch <= 0) return;
            float s = Math.Min(cw / UiDesignW, ch / UiDesignH);
            if (s < 0.5f) s = 0.5f;
            if (s > 4f) s = 4f;
            s = (float)Math.Round(s, 3);
            if (s < 0.5f) s = 0.5f;
            int nw = (int)Math.Round(cw / s);
            int nh = (int)Math.Round(ch / s);
            if (nw < 1) nw = 1;
            if (nh < 1) nh = 1;
            if (Math.Abs(s - _uiScale) > 0.0001f || nw != _vw || nh != _vh)
            {
                _uiScale = s;
                _vw = nw;
                _vh = nh;
                _paintSig = null;
            }
        }

        private Point ToLogical(Point p)
        {
            // 用向下取整而不是四舍五入：像素→逻辑坐标与命中的半开区间 [x, x+w) 一致，
            // 贴边点击不会因为进位跑到矩形外面。
            return new Point((int)Math.Floor(p.X / _uiScale), (int)Math.Floor(p.Y / _uiScale));
        }

        private float ToLogicalX(float x) { return x / _uiScale; }
        private float ToLogicalY(float y) { return y / _uiScale; }
        public readonly List<Hit> Hits = new List<Hit>();
        // 主舞台（首页/播放页/歌单页）的屏幕矩形。点空白处时用它把「关面板 / 回播放页」抢回主舞台：
        // 右侧抽屉和左侧歌单架就悬在舞台边上，只靠 z 序永远压不过这两块浮层走。
        public Rectangle StageScreenRect;
        private CursorKind _cursorNow = CursorKind.Default;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private TextBox _searchBox;
        private int _searchSeq;
        // 搜索模式：0 = 歌曲 / 1 = 歌单（顶部搜索框右侧的小胶囊切换）
        private int _searchMode;
        public readonly List<Playlist> PlaylistResults = new List<Playlist>();
        // 搜索历史面板快照 + 清空/删除时的「粒子飘散」粒子（对齐鸿蒙删除信息的粒子消散动效）
        private Rectangle _histPanelRect;
        private Rectangle _histRowsRect;
        private readonly List<KeyValuePair<Rectangle, string>> _histRowSnaps = new List<KeyValuePair<Rectangle, string>>();
        private sealed class HistParticle
        {
            public float X, Y, Vx, Vy, Life, MaxLife, Size;
            public Color Color;
        }
        private readonly List<HistParticle> _histParticles = new List<HistParticle>();
        private double _histParticleLast;
        private double _searchDebounce;
        private string _pendingQuery = "";
        private bool _dragSeek;
        private bool _dragVol;
        // 液态玻璃播放条：按住时胶囊弹性放大（移植 AndroidLiquidGlass 的 pressProgress）
        private bool _barPressed;
        private float _barPressT;
        private float _barPressVel;
        private bool _dragWindow;
        private bool _pluginVizDrag;
        private Point _dragOrigin;
        private Rectangle _restoreRect;
        private Rectangle _fullscreenRestoreRect;
        private bool _fullscreenWasMaximized;
        private bool _maximized;
        private bool _applyingBounds;
        private int _minBaseW = 960, _minBaseH = 620;

        // ---------------- 播放 ----------------
        private CancellationTokenSource _playCts;
        private int _playSeq;
        private string _lastStartKey = "";
        private int _lastStartTick = -10000;
        // 启动阶段先让首帧/恢复播放跑通，再并发解码封面，避免 GDI+ 全局锁和线程池争用把 UI 卡住。
        private readonly TaskCompletionSource<bool> _coverLoadGate = new TaskCompletionSource<bool>();
        private int _coverGateTimeoutMs = 3000;
        private int _homeCoverReleaseTick = -1;
        private int _playRetries;
        private string _retrySongId = "";
        private bool _retryLowerQuality;
        private string _retryLowerQualityKey = "";
        private readonly HashSet<string> _lowerQualitySongs = new HashSet<string>();
        private int _skipStreak;
        private string _failKey;
        // 无限听歌：按喜欢歌手后台检索补充的候选池（落盘 recommend_pool.json，7 天内重启直接复用）
        private readonly List<Song> _infiniteExtra = new List<Song>();
        private bool _infiniteExtraLoaded;
        private DateTime _infinitePoolSavedAt = DateTime.MinValue;
        private bool _infiniteFetching;
        private DateTime _infiniteFetchAt = DateTime.MinValue;
        // 无限听歌「下一首推荐」缓冲：随机模式下按交替节奏把本地算法推荐曲直接插到当前曲后面播放，
        // 不再是只往 700 多首队列的尾巴追加（那样随机播放几乎永远抽不到）。
        private readonly List<Song> _infiniteUpNext = new List<Song>();
        private bool _infShuffleAlt = true;
        private int _failCount;
        private double _fade;
        private double _fadeTarget = 1;

        public MainForm()
        {
            St = Settings.Load();
            if (St.ResumeLast && St.LastSong != null) _coverGateTimeoutMs = 30000;
            Text = "MVPlayer";
            FormBorderStyle = FormBorderStyle.None;
            // 恢复上次关闭时的窗口位置（双 -1 表示从未记录过，继续居中显示）；
            // 多屏/改分辨率后按保存位置所在屏幕重新夹回工作区，避免窗口跑到屏幕外。
            bool hasSavedPos = St.WinX != -1 || St.WinY != -1;
            Screen startScreen = Screen.PrimaryScreen;
            if (hasSavedPos)
            {
                try
                {
                    startScreen = Screen.FromRectangle(new Rectangle(St.WinX, St.WinY,
                        Math.Max(1, St.WinW), Math.Max(1, St.WinH)));
                }
                catch { hasSavedPos = false; }
            }
            StartPosition = hasSavedPos ? FormStartPosition.Manual : FormStartPosition.CenterScreen;
            // 启动尺寸按当前屏幕工作区收敛：在 1366×768 / 高 DPI 小屏 / 竖屏上不要把窗口
            // 撑出屏幕外，同时把最小尺寸也限制在当前屏内，否则系统会挡住 Bounds 赋值。
            Rectangle startWa = startScreen != null ? startScreen.WorkingArea : new Rectangle(0, 0, 1920, 1080);
            ApplyMinSizeForWorkArea(startWa);
            int w = St.WinW > 0 ? St.WinW : 1180;
            int h = St.WinH > 0 ? St.WinH : 720;
            w = Math.Max(MinimumSize.Width, Math.Min(w, startWa.Width));
            h = Math.Max(MinimumSize.Height, Math.Min(h, startWa.Height));
            ClientSize = new Size(w, h);
            if (hasSavedPos && startScreen != null)
            {
                Rectangle clamped = ClampToWorkArea(new Rectangle(St.WinX, St.WinY, w, h), startScreen);
                Location = new Point(clamped.X, clamped.Y);
            }
            UpdateUiScale();
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            KeyPreview = true;
            BackColor = Theme.Bg;
            AllowDrop = false;

            // 任务栏/标题栏图标：直接用编译时嵌进 exe 的那个
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // ---- 服务 ----
            Proxy = new AudioProxy();
            Proxy.Start();

            Engine = new AudioEngine();
            // 默认走自渲染 PCM 内核（waveOut + 预取缓冲）：只有这条通路能插入十段均衡。
            // 旧配置里的 0/1 统一迁到 2；个别网络流解码失败时引擎会自动回退内置 MediaPlayer。
            try
            {
                if (St.AudioBackend != 2)
                {
                    St.AudioBackend = 2;
                    St.SaveThrottled();
                }
                Engine.SetBackend(St.AudioBackend);
            }
            catch { }
            try { Engine.PreferredOutputDeviceId = St.OutputDeviceId; } catch { }
            InitOutputDeviceWatcher();
            Engine.Volume = St.Volume;
            Volume = St.Volume;
            VolumeAnim = St.Volume;
            Engine.Ended += OnEngineEnded;
            Engine.Failed += OnEngineFailed;
            Engine.Opened += OnEngineOpened;
            Engine.SyncEq(St.Eq.Enabled, St.Eq.Bands);

            Spec = new SpectrumAnalyzer();
            Spec.Start();

            Agg = new Aggregator();

            // 万物皆插件：插件在平台注册之后、主循环之前加载，
            // 这样插件里的 Load() 已经能搜索、能拿到 NowPlaying。
            // 注意：这段（以及下面的 SelectPreset / RestoreSession）已经挪到 Shown 里，
            // 因为 11 个插件的 Assembly.LoadFrom + JIT 实测要 420ms，
            // 卡在构造函数里等于让用户多等 420ms 才看到窗口。
            // 挪到 Shown 后窗口先出现，插件在首帧之后紧接着加载。

            // 播放解析（多来源 + 超时 + 分档文案）与下一首预取（常驻，带缓存）
            Resolver = new StreamResolver(Agg);
            Prefetch = new NextTrackPrefetcher(Agg);
            LyricWarm = new LyricWarmer(Agg);
            AiService = new AiEnhanceService(Resolver, St);
            AiService.Completed += OnAiEnhanceCompleted;
            AiService.Failed += OnAiEnhanceFailed;
            LyricStore.BeginWarm();

            // 媒体键：PlayPause/Next/Prev 依赖队列，由这里处理；Stop/Pause 引擎内部已做
            Engine.MediaCommandReceived += delegate (MediaCommand cmd)
            {
                DispatchMediaCommand(cmd, "appcommand");
            };

            Viz = new VizEngine(this);

            // ---- 搜索框 ----
            _searchBox = new TextBox();
            _searchBox.BorderStyle = BorderStyle.None;
            _searchBox.BackColor = Color.FromArgb(18, 23, 34);
            _searchBox.ForeColor = Theme.Text;
            _searchBox.Font = Pen2.Ui(13f);
            _searchBox.Visible = false;
            _searchBox.TextChanged += OnSearchTextChanged;
            _searchBox.KeyDown += OnSearchKeyDown;
            _searchBox.GotFocus += delegate { SearchFocus = true; OnSearchFocused(); Invalidate(); };
            _searchBox.LostFocus += delegate { SearchFocus = false; _searchBox.Visible = false; Invalidate(); };
            // 文本框是真实子控件，点击不会走 MainForm.OnMouseDown，要自己把上次的结果下拉拉起来
            _searchBox.Click += delegate { OnSearchFocused(); };
            // 搜索框平时由主窗体自绘（液态玻璃 + 占位/已输入文字），只有聚焦输入时才显示原生 TextBox，
            // 并由 PaintSearchBox 把它的背景色同步成玻璃底色；不然原生 TextBox 的深色方块会盖在玻璃上变成一坨黑块。
            _searchBox.TabStop = false;
            Controls.Add(_searchBox);

            // ---- 恢复上次会话 ----
            InitNewYearEgg();
            _timer.Interval = 15;
            _timer.Tick += OnTick;
            _timer.Start();

            // ---- 重活全部挪到窗口真正显示之后 ----
            // 原来这四步直接写在构造函数里，等于卡住 Application.Run 显示窗口：
            // 实测「启动」日志到「主页快照命中」中间有 1.6s，用户看到的就是
            // "双击后一秒内窗口不出来/出来也不响应"。
            // LoadHome 虽然是 async，但它开头的 HomeCache.LoadSnapshot()（~520ms）
            // 在第一个 await 之前，仍然同步阻塞构造。
            // 必须挂 Shown 而不是 BeginInvoke：构造函数里句柄还没创建，
            // BeginInvoke 会抛「在创建窗口句柄之前，不能在控件上调用 Invoke 或 BeginInvoke」。
            Shown += delegate
            {
                var t0 = Environment.TickCount;

                // 主页快照内部已 await Task.Run 后台读取，先启动、不阻塞动画。
                // 首帧只渲染本地快照并立即返回，不发起平台网络请求，也不与插件注册争用 Agg。
                LoadHome(false, true);

                // 插件加载（约 420ms）在 PluginManager 内部每个 DLL 之间泵送消息，
                // 让启动动画的定时器/绘制穿插执行：动画不冻结，功能也不延后就绪。
                try
                {
                    MVPlayerNative.Core.PluginManager.SetDisabled(St.DisabledPlugins);
                    int pluginCount = PluginManager.LoadAll(this);
                    MVPlayerNative.Core.PluginManager.LogSummary();
                    MVPlayerNative.UI.MainForm.RefreshPresetsFromPlugins();
                    // 插件里的数据源要等插件加载完才能挂到聚合器上
                    int extSrc = MVPlayerNative.Platforms.PluginSourceRegistry.AttachAll(Agg);
                    if (extSrc > 0) MVPlayerNative.Core.Log.Info("[plugin-src] 插件数据源共 " + extSrc + " 个");
                    // 平台插件就绪后才放行歌词后台预热，否则会拿到空 Agg 误判「无歌词」。
                    if (LyricWarm != null) LyricWarm.SetReady();
                    // 主题插件在启动时覆盖一次内置配色
                    var themes = MVPlayerNative.Core.PluginManager.OfType<MVPlayerNative.Core.IThemePlugin>();
                    if (themes.Count > 0) MVPlayerNative.Core.Theme.ApplyFromPlugin(themes[0]);
                }
                catch (Exception exp)
                {
                    MVPlayerNative.Core.Log.Warn("[plugin] 初始化异常：" + exp.Message);
                }
                int tPlugin = Environment.TickCount;

                // 2) 可视化预设：依赖插件清单，必须排在插件之后
                try { SelectPreset(St.Preset, false); } catch (Exception ex) { Log.Warn("选择原创可视化失败：" + ex.Message); }
                // 3) 恢复上次会话：依赖平台注册（Resolver/Agg），也要排在插件之后
                try { RestoreSession(); } catch (Exception ex) { Log.Warn("恢复会话异常：" + ex.Message); }
                int tSess = Environment.TickCount;

                // 首帧 LoadHome 启动时插件可能还没注册完，Agg.All 为空会直接渲染 0 个歌单。
                // 插件挂载、会话恢复后再跑一代；旧一代的结果会被 _homeLoadGen 丢弃。
                LoadHome();
                int tHome = Environment.TickCount;
                // 账号资料/浏览器登录态是纯 IO + 网络，再往后排一拍，
                // 让消息循环先跑一轮，窗口在这 1 秒里是可点的
                BeginInvoke(new Action(delegate
                {
                    RefreshAllAccounts();   // 启动时把各平台账号资料 + 头像补一遍（头像是内存缓存，不跨进程）
                    TryBrowserLoginAll();   // 还没登录的平台，尝试直接从本机浏览器读登录态
                    Log.Info("首帧后任务：插件 " + (tPlugin - t0) + "ms / 预设+会话 " + (tSess - tPlugin)
                             + "ms / LoadHome " + (tHome - tSess) + "ms / 账号+浏览器登录态 " + (Environment.TickCount - tHome) + "ms");
                }));
            };

            // 老交互（Electron 版登录态迁移）更重，单独再往后挪一拍
            Shown += async delegate
            {
                // 同样避开启动动画播放期（本地迁移可能有同步文件 IO）。
                int bootDelay2 = (St != null && St.BootStyle == "none") ? 200 : 2250;
                await Task.Delay(bootDelay2);
                if (IsDisposed) return;
                // 官网 mvplayer:// 协议启动安装完成后的提示：等启动动画播完再弹，避免被启动遮罩盖住
                string startupNotice = MVPlayerNative.Core.PluginInstaller.StartupNotice;
                if (!string.IsNullOrEmpty(startupNotice))
                {
                    MVPlayerNative.Core.PluginInstaller.StartupNotice = null;
                    Toast(startupNotice);
                }
                // 从 Electron 版把登录态捞过来（只在原生版还没登录过任何平台时生效），
                // 捞到之后逐个平台真实验证一遍，验证通过才算登录。
                try
                {
                    int migrated = St.ImportLegacyLogins();
                    if (migrated > 0) VerifyImportedLogins();
                }
                catch (Exception ex) { Log.Warn("登录态迁移异常：" + ex.Message); }
            };

            // 每次启动自动检查 GitHub 新版本（避开启动动画与新手引导；发现更新才会弹出更新日志）
            Shown += delegate { RunStartupUpdateCheck(); };
        }

        /// <summary>把迁移进来的 cookie 逐个送进平台做真实校验。</summary>
        private async void VerifyImportedLogins()
        {
            foreach (var src in Src.Searchable)
            {
                var acc = St.GetAccount(src);
                if (acc == null || string.IsNullOrEmpty(acc.Cookie)) continue;
                try
                {
                    // 统一走 IQrLoginProvider，不再逐个平台强转
                    var prov = Agg.Get(src) as IQrLoginProvider;
                    bool ok = prov != null && await prov.LoginByCookieAsync(acc.Cookie, CancellationToken.None).ConfigureAwait(false);
                    if (ok) { Log.Info("迁移登录态验证通过：" + Theme.SourceLabel(src)); AfterLogin(src); }
                    else Log.Warn("迁移登录态已失效：" + Theme.SourceLabel(src));
                }
                catch (Exception ex) { Log.Warn("验证迁移登录态失败（" + src + "）：" + ex.Message); }
            }
        }

        // ================= 恢复 / 保存 =================

        private double _pendingSeek = -1;
        private int _pendingSeekAt;
        private void SetPendingSeek(double startAt)
        {
            if (startAt > 0.5)
            {
                _pendingSeek = startAt;
                _pendingSeekAt = Environment.TickCount;
            }
            else _pendingSeek = -1;
        }
        private double _saveT = 15;
        private double _dbgT = 3;
        private double _busyT;
        private int _dbgFrames;

        /// <summary>引擎打开后才知道总时长，所以恢复播放的定位要等 Duration 出来再写。</summary>
        private void ApplyPendingSeek()
        {
            if (_pendingSeek < 0) return;
            // waveOut 的起始定位已经交给预取线程在首次出声前完成，这里不再二次 seek（避免开头漏播）。
            if (Engine.IsWaveOut) { _pendingSeek = -1; return; }
            double dur = Engine.DurationSec;
            if (dur <= 0) return;
            // 刚 Open 时 MF 网络流还在建立缓冲，立刻 seek 容易 E_ABORT；等音频真正开始跑一小会儿再定位。
            if (Environment.TickCount - _pendingSeekAt < 450) return;
            var st = Engine.State;
            if (st != PlayState.Playing && st != PlayState.Paused) return;
            double target = _pendingSeek;
            _pendingSeek = -1;
            if (target >= dur - 1.5)
            {
                Log.Info("恢复位置接近结尾（" + target.ToString("0.0") + "s / " + dur.ToString("0.0") + "s），改为从头播放");
                target = 0;
            }
            try
            {
                Engine.PositionSec = target;
                Log.Info("恢复上次播放位置 " + target.ToString("0.0") + "s");
            }
            catch (Exception ex) { Log.Warn("恢复位置失败：" + ex.Message); }
        }

        private void RestoreSession()
        {
            try
            {
                if (St.Queue != null && St.Queue.Count > 0)
                {
                    Queue.Clear();
                    foreach (var s in St.Queue) if (s != null) Queue.Add(s);
                    if (St.LastSong != null)
                    {
                        int idx = FindQueueIndex(St.LastSong);
                        if (idx >= 0)
                        {
                            QueueIndex = idx;
                            Now = Queue[idx];
                        }
                    }
                }
                if (St.Mode == PlayMode.Single) St.Mode = PlayMode.List;

                // 启动即开始预热整个恢复队列的歌词（优先当前曲与后面 6 首）。
                // 自动恢复播放的 900ms 计时器还没触发时，当前曲歌词通常已经进内存缓存 → 开播 0ms 命中。
                if (LyricWarm != null && Queue.Count > 0)
                    LyricWarm.ResetQueue(Queue, QueueIndex >= 0 ? QueueIndex : 0, 6, 2);
                if (LyricWarm != null && St.Favorites != null && St.Favorites.Count > 0)
                    LyricWarm.WarmBack(St.Favorites);

                // 恢复上次播放：等窗体和代理就绪后再拉流，避免启动瞬间阻塞
                if (St.ResumeLast && Now != null)
                {
                    double pos = St.LastPos;
                    var t = new System.Windows.Forms.Timer();
                    t.Interval = 900;
                    t.Tick += delegate
                    {
                        t.Stop();
                        t.Dispose();
                        StartPlay(Now, pos);
                    };
                    t.Start();
                    Log.Info("准备恢复上次播放：" + Now.Name);
                }
                else if (Now != null && Prefetch != null)
                {
                    // 不自动播放时，也提前解析上次那首的地址；用户回来点播放时尽量直接命中。
                    Song seed = Now;
                    var t = new System.Windows.Forms.Timer();
                    t.Interval = 1500;
                    t.Tick += delegate
                    {
                        t.Stop();
                        t.Dispose();
                        try { Prefetch.PrefetchNextList(new List<Song> { seed }, 0, 1); }
                        catch (Exception ex) { Log.Warn("启动预取上次歌曲失败：" + ex.Message); }
                    };
                    t.Start();
                    Log.Info("已安排上次歌曲地址预取：" + Now.Name);
                }
            }
            catch (Exception ex) { Log.Error("恢复会话失败", ex); }
        }

        private int FindQueueIndex(Song s)
        {
            if (s == null) return -1;
            for (int i = 0; i < Queue.Count; i++)
                if (Queue[i].Key == s.Key) return i;
            return -1;
        }

        // ================= 主循环 =================

        // 模态弹窗（更新日志 / 公告等全屏遮罩窗体）显示期间暂停主窗定时器：
        // 否则主窗仍按 30fps 重绘并叠加全屏半透明子窗体，弹窗打开/滚动会被拖得很卡。
        private int _modalPauseDepth;

        internal void SuspendRenderForModal()
        {
            _modalPauseDepth++;
            if (_modalPauseDepth == 1)
            {
                try { _timer.Stop(); } catch { }
            }
        }

        internal void ResumeRenderForModal()
        {
            if (_modalPauseDepth <= 0) return;
            _modalPauseDepth--;
            if (_modalPauseDepth == 0 && !IsDisposed)
            {
                _lastClock = _clock.Elapsed.TotalSeconds;
                try { _timer.Start(); } catch { }
                Invalidate();
            }
        }

        private void OnTick(object sender, EventArgs e)
        {
            // 累计播放时长（插件统计页用）
            if (Engine.State == PlayState.Playing) _playedSec += _timer.Interval / 1000.0;
            double now = _clock.Elapsed.TotalSeconds;
            Delta = now - _lastClock;
            _lastClock = now;
            if (Delta <= 0) Delta = 0.001;
            if (Delta > 0.15) Delta = 0.15;
            Time = now;

            // 自动恢复播放后通常停在播放页；主页歌单封面不是首屏必需。
            // 等用户真正回到主页并让首帧画完后，再放行批量封面解码，避免和播放页首帧/GDI+ 锁竞争。
            if (!_coverLoadGate.Task.IsCompleted)
            {
                if (View == ViewMode.Home)
                {
                    if (_homeCoverReleaseTick < 0) _homeCoverReleaseTick = Environment.TickCount;
                    else if (Environment.TickCount - _homeCoverReleaseTick > 1200)
                        EnableCoverLoading("回到主页后延迟加载封面");
                }
                else
                {
                    _homeCoverReleaseTick = -1;
                }
            }

            try
            {
                Spec.Tick(Delta);
                UpdateAnims();
                TickNewYear((float)Delta);
                ApplyPendingSeek();
                if (Viz != null) Viz.Tick(Delta);
                // BootT 只降不升：从 1.7 单调衰减到 0，启动遮罩只播一次（见 UpdateAnims 的 BootT -= Delta*0.8）。
                // 以前这里还有一句 BootT += Delta 想把它顶回 1.7，和衰减互相抵消，BootT 会在 1.55 附近往复，
                // 表现就是启动遮罩淡出后又自己冒出来一次（用户看到「遮罩常驻」）。

                // 每 15 秒落一次盘，进程被强杀也不丢队列与播放位置
                _saveT -= Delta;
                if (_saveT <= 0)
                {
                    _saveT = 15;
                    SaveSession();
                    // 网易云「每日推荐」每天早上 6:00 换一批。程序经常整夜挂着，
                    // 不重新拉的话早上看到的还是昨天那批 —— 用户会觉得"日推不对"。
                    if (_dailyDay != DateTime.Today && DateTime.Now.Hour >= 6)
                    {
                        Log.Info("跨天：重新加载每日推荐（上次 " + _dailyDay.ToString("yyyy-MM-dd") + "）");
                        LoadHome();
                    }
                }

                UpdateDesktopLyric();
                SyncSmtc();
            }
            catch (Exception ex) { Log.Error("主循环异常", ex); }

            // 帧率自适应：播放/启动动画/Toast/面板过渡时按最近整帧耗时在 12–30fps 间切换，
            // 空闲降到 8–12fps。实测首页 3D 歌单环每帧要 ~23ms、整帧 40ms 上下，
            // 慢机/低内存时硬顶 30fps 反而会因换页更卡，所以用 _profSum/_profN 做自适应。
            // Seeking/_dragSeek 残留会让 busy 恒为 true，所以这里对它们加超时兜底。
            _busyT = (Seeking || _dragSeek || _dragVol) ? _busyT + Delta : 0;
            if (_busyT > 3.0)
            {
                // 拖动态超过 3 秒还没收到 MouseUp —— 大概率是子控件吃掉了消息，强制复位
                if (Seeking) { Seeking = false; }
                _dragSeek = false;
                _dragVol = false;
                _busyT = 0;
            }
            bool busy = BootT < 1.7f || ToastT > 0.01f
                        || (PanelT > 0.001f && PanelT < 0.999f)
                        || Engine.State == PlayState.Playing || Engine.State == PlayState.Opening
                        || Seeking || _dragSeek || _dragVol
                        || _viewAnim < 0.999
                        || _userMenuAnim > 0.002f || _userMenuAnim < 0.998f && UserMenu
                        || _modeMenuAnim > 0.002f || _modeMenuAnim < 0.998f && ModeMenuOpen
                        || _eqDeviceAnim > 0.002f || _eqDeviceAnim < 0.998f && EqDevicePickerOpen
                        || _searchHistAnim > 0.002f || _searchHistAnim < 0.998f && _searchBox != null && _searchBox.Focused
                        || _histParticles.Count > 0
                        || _railTL > 0.012f || _railTR > 0.012f
                        || _nyDynamic
                        || _barPressed || Math.Abs(_barPressT) > 0.0006f || Math.Abs(_barPressVel) > 0.003f
                        || (Viz != null && Viz.PluginVizAnimating);
            // 播放/动画/拖动时按最近整帧平均耗时选档：<24ms 跑 30fps（3D 舞台/逐字歌词更润），
            // 24–38ms 给 20fps，>=38ms 退回 12fps 保证不卡死；非播放态鼠标在窗口 12fps、空闲 8fps。
            bool hot = busy;
            bool fbViz = View == ViewMode.Now && Viz != null && Viz.HasPluginViz() && Viz.IsPluginFullBleed();
            int want;
            if (hot)
            {
                double avgFrame = _profN > 0 ? _profSum / _profN : 0;
                if (fbViz)
                {
                    // 满铺流光等持续绸面/流体插件：20fps 以下绸面流动会有顿挫感，优先保 25~30fps，
                    // 只有真掉帧超过 46ms 才退到 18fps 保底（配合液态玻璃 52ms 短窗缓存，整帧约 28~34ms）。
                    if (avgFrame <= 0 || avgFrame < 30) want = 30;
                    else if (avgFrame < 46) want = 25;
                    else want = 18;
                }
                else
                {
                    if (avgFrame <= 0) want = 24;
                    else if (avgFrame < 24) want = 30;
                    else if (avgFrame < 38) want = 20;
                    else want = 12;
                }
            }
            else want = Environment.TickCount - _mouseMoveTick < 450 ? 16 : (MouseIn ? 12 : 8);
            // want 是"每秒帧数"，Timer.Interval 是毫秒 —— 之前直接把 12 赋给 Interval，
            // 等于按 12ms(83fps) 请求重绘，实测把 CPU 顶到 96%。这里换算成毫秒。
            int ms = Math.Max(16, 1000 / want);
            if (_timer.Interval != ms) _timer.Interval = ms;

            _dbgT -= Delta;
            if (_dbgT <= 0)
            {
                _dbgT = 30;
                Log.Info("性能：帧=" + _dbgFrames + " 全帧avg=" + (_profN > 0 ? (_profSum / _profN).ToString("0.0") : "?") + "ms max=" + _profMax.ToString("0.0") + "ms n=" + _profN
                         + " viz=" + (_profN > 0 ? (_profViz / _profN).ToString("0.0") : "0") + "ms"
                         + " stage=" + (_profN > 0 ? (_profStage / _profN).ToString("0.0") : "0") + "ms"
                         + " top=" + (_profN > 0 ? (_profTop / _profN).ToString("0.0") : "0") + "ms"
                         + " player=" + (_profN > 0 ? (_profPlayer / _profN).ToString("0.0") : "0") + "ms"
                         + " panels=" + (_profN > 0 ? (_profPanels / _profN).ToString("0.0") : "0") + "ms"
                         + (View == ViewMode.Now && !(Viz != null && Viz.HasPluginViz())
                             ? " [now: bg=" + (_profN > 0 ? (_profBackdrop / _profN).ToString("0.0") : "0")
                               + " veil=" + (_profN > 0 ? (_profVeil / _profN).ToString("0.0") : "0")
                               + " now=" + (_profN > 0 ? (_profNow / _profN).ToString("0.0") : "0")
                               + " vinyl=" + (_profN > 0 ? (_profVinyl / _profN).ToString("0.0") : "0")
                               + " texts=" + (_profN > 0 ? (_profTexts / _profN).ToString("0.0") : "0")
                               + " lyrics=" + (_profN > 0 ? (_profLyrics / _profN).ToString("0.0") : "0")
                               + "|glow=" + (_profN > 0 ? (_profGlow / _profN).ToString("0.0") : "0")
                               + " ring=" + (_profN > 0 ? (_profRing / _profN).ToString("0.0") : "0")
                               + " cov=" + (_profN > 0 ? (_profCoverImg / _profN).ToString("0.0") : "0")
                               + "|top: bg=" + (_profN > 0 ? (_profTopBg / _profN).ToString("0.0") : "0")
                               + " brand=" + (_profN > 0 ? (_profTopBrand / _profN).ToString("0.0") : "0")
                               + " tabs=" + (_profN > 0 ? (_profTopTabs / _profN).ToString("0.0") : "0")
                               + " icons=" + (_profN > 0 ? (_profTopIcons / _profN).ToString("0.0") : "0")
                               + " av=" + (_profN > 0 ? (_profTopAv / _profN).ToString("0.0") : "0")
                               + " win=" + (_profN > 0 ? (_profTopWin / _profN).ToString("0.0") : "0")
                               + " search=" + (_profN > 0 ? (_profTopSearch / _profN).ToString("0.0") : "0") + "]"
                             : ""));
                if (Viz != null) { Viz._dbgHit = 0; Viz._dbgMiss = 0; }
                _dbgFrames = 0; _profSum = 0; _profMax = 0; _profN = 0;
                _profViz = 0; _profStage = 0; _profTop = 0; _profPlayer = 0; _profPanels = 0;
                _profBackdrop = 0; _profVeil = 0; _profNow = 0;
                _profVinyl = 0; _profTexts = 0; _profLyrics = 0;
                _profGlow = 0; _profRing = 0; _profCoverImg = 0;
                _profTopBg = 0; _profTopBrand = 0; _profTopTabs = 0; _profTopIcons = 0;
                _profTopAv = 0; _profTopWin = 0; _profTopSearch = 0;
            }
            _dbgFrames++;

            Invalidate();
        }

        private void UpdateAnims()
        {            Delta = Math.Max(0.001, Math.Min(0.15, Delta));
            float dt = (float)Delta;

            double target = Panel != PanelKind.None ? 1 : 0;
            if (target != _panelGoal)
            {
                // 目标变了：从当前位置重新起一段动画（拖到一半又关，也不会跳）
                _panelGoal = target;
                _panelFrom = PanelT;
                _panelElapsed = 0;
            }
            if (PanelT != _panelGoal)
            {
                _panelElapsed += dt;
                // 与安卓端右侧抽屉一致：220ms easeOutCubic
                double k = Math.Min(1.0, _panelElapsed / 0.22);
                double e = 1.0 - (1.0 - k) * (1.0 - k) * (1.0 - k);   // easeOutCubic
                PanelT = _panelFrom + (_panelGoal - _panelFrom) * e;
                if (k >= 1.0) { PanelT = _panelGoal; _panelFrom = _panelGoal; }
            }

            // 视图切换：对齐安卓端 fadeSlideRoute —— 280ms easeOutCubic 淡入 + 自下而上轻微滑入
            if (View != _viewSeen) { _viewSeen = View; _viewAnim = 0; }
            if (_viewAnim < 1) _viewAnim = Math.Min(1, _viewAnim + dt / 0.28);
            // 头像菜单 / 播放模式菜单：180ms easeOutCubic（原先是无时限指数逼近，收尾拖沓又不明显）
            float uGoal = UserMenu ? 1f : 0f;
            if (_userMenuAnim < uGoal) _userMenuAnim = Math.Min(uGoal, _userMenuAnim + dt / 0.18f);
            else if (_userMenuAnim > uGoal) _userMenuAnim = Math.Max(uGoal, _userMenuAnim - dt / 0.14f);
            float mGoal = ModeMenuOpen ? 1f : 0f;
            if (_modeMenuAnim < mGoal) _modeMenuAnim = Math.Min(mGoal, _modeMenuAnim + dt / 0.18f);
            else if (_modeMenuAnim > mGoal) _modeMenuAnim = Math.Max(mGoal, _modeMenuAnim - dt / 0.14f);
            float eqGoal = EqDevicePickerOpen ? 1f : 0f;
            if (_eqDeviceAnim < eqGoal) _eqDeviceAnim = Math.Min(eqGoal, _eqDeviceAnim + dt / 0.18f);
            else if (_eqDeviceAnim > eqGoal) _eqDeviceAnim = Math.Max(eqGoal, _eqDeviceAnim - dt / 0.14f);
            bool histWant = _searchBox != null && _searchBox.Focused && string.IsNullOrEmpty(Query)
                && St != null && St.History != null && St.History.Count > 0 && Panel == PanelKind.None;
            float hGoal = histWant ? 1f : 0f;
            if (_searchHistAnim < hGoal) _searchHistAnim = Math.Min(hGoal, _searchHistAnim + dt / 0.18f);
            else if (_searchHistAnim > hGoal) _searchHistAnim = Math.Max(hGoal, _searchHistAnim - dt / 0.14f);

            VolumeAnim += (Volume - VolumeAnim) * Math.Min(1, Delta * 18);

            // hover 渐入：本帧没任何命中就当鼠标移出了
            if (_hoverSeenKey != _hoverKey) { _hoverKey = _hoverSeenKey; _hoverT = 0f; }
            else if (_hoverT < 1f) _hoverT = Math.Min(1f, _hoverT + dt * 9f);
            _hoverSeenKey = 0;

            if (ToastT > 0) ToastT -= Delta;
            if (BootT > 0)
            {
                BootT -= Delta * 0.8;
                // 墙钟兜底：超过 6 秒无论 Delta 累积多少都强制结束启动动画
                if (Environment.TickCount - _bootStartTick > 6000) BootT = 0;
            }

            // 搜索防抖
            if (_searchDebounce > 0)
            {
                _searchDebounce -= Delta;
                if (_searchDebounce <= 0 && _pendingQuery != Query)
                {
                    Query = _pendingQuery;
                    if (string.IsNullOrWhiteSpace(Query)) ResetSearch();
                    else DoSearch(Query);
                }
            }

            // 歌词：找当前行 + 平滑滚动。拖动进度条时由 ApplySeekFromX 实时预览，
            // 这里不能用尚未 seek 的旧 Position 把歌词拉回旧行。
            if (!Seeking && !_dragSeek && Now != null && LyricLines.Count > 0)
            {
                double pos = Engine.PositionSec;
                int idx = Lrc.ActiveIndex(LyricLines, pos);
                if (idx != LyricIndex)
                {
                    LyricIndex = idx;
                    LyricTarget = idx;
                }
            }
            LyricScroll += (LyricTarget - LyricScroll) * Math.Min(1, Delta * 9);
            if (Math.Abs(LyricTarget - LyricScroll) < 0.001) LyricScroll = LyricTarget;

            // 音量淡入
            if (Math.Abs(_fade - _fadeTarget) > 0.001)
            {
                _fade += (_fadeTarget - _fade) * Math.Min(1, Delta * 9);
                Engine.SetRealtimeVolume(Volume * _fade);
            }

            // 液态玻璃播放条按压回弹：欠阻尼弹簧，松手有轻微过冲，和 AndroidLiquidGlass 的
            // DampedDragAnimation 手感一致（按压 1.0 → 放大 1.2%，松手回弹到 1.0）。
            float glassTarget = _barPressed ? 1f : 0f;
            float gdt = (float)Math.Min(0.05, Math.Max(0.001, Delta));
            _barPressVel += (glassTarget - _barPressT) * 620f * gdt;
            _barPressVel *= (float)Math.Exp(-26f * gdt);
            _barPressT += _barPressVel * gdt;
            if (Math.Abs(_barPressT) > 1.6f) _barPressT = Math.Sign(_barPressT) * 1.6f;
            if (glassTarget == 0f && Math.Abs(_barPressT) < 0.0006f && Math.Abs(_barPressVel) < 0.003f)
            {
                _barPressT = 0f;
                _barPressVel = 0f;
            }
        }

        // ================= 窗口行为 =================

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateUiScale();
            if (_searchBox != null) LayoutSearchBox();
            _paintSig = null;
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;
            if (m.Msg == WM_NCHITTEST)
            {
                int lp = m.LParam.ToInt32();
                int sx = (short)(lp & 0xffff);
                int sy = (short)((lp >> 16) & 0xffff);
                Point p = PointToClient(new Point(sx, sy));
                int b = 5;
                int W = ClientSize.Width, H = ClientSize.Height;
                // 右下角留一块 16px 的缩放握把（对应界面上画的三道斜线），
                // 拖动它和拖动窗口边缘一样触发系统缩放，整个界面与字体等比变化。
                if (!_fullScreen && p.X <= W && p.X > W - 16 && p.Y <= H && p.Y > H - 16)
                {
                    m.Result = (IntPtr)17;   // HTBOTTOMRIGHT
                    return;
                }
                bool l = p.X >= 0 && p.X < b;
                bool r = p.X <= W && p.X > W - b;
                bool t = p.Y >= 0 && p.Y < b;
                bool bo = p.Y <= H && p.Y > H - b;
                int hit = 0;
                if (t && l) hit = 13; else if (t && r) hit = 14;
                else if (bo && l) hit = 16; else if (bo && r) hit = 17;
                else if (l) hit = 10; else if (r) hit = 11;
                else if (t) hit = 12; else if (bo) hit = 15;
                if (hit != 0) { m.Result = (IntPtr)hit; return; }
            }

            // 全局媒体键（RegisterHotKey）：窗口在后台/最小化时也能收到
            if (m.Msg == 0x0312)
            {
                HandleHotkey(m.WParam.ToInt32());
                m.Result = (IntPtr)1;
                return;
            }

            // 媒体键：WM_APPCOMMAND 先给引擎解析，Stop/Pause 它自己处理，
            // PlayPause/Next/Prev 通过 MediaCommandReceived 事件回到本窗体。
            // 必须吃掉这条消息，否则 DefWindowProc 会再翻译成 WM_KEYDOWN，一次按键响两次。
            if (m.Msg == MediaKey.WM_APPCOMMAND && Engine != null && Engine.HandleAppCommandMessage(m.LParam))
            {
                m.Result = (IntPtr)1;
                return;
            }

            // 显示器热插拔 / 分辨率变化 / DPI 变化：最大化、全屏与普通窗口都要重新贴合当前屏幕，
            // 避免还停在旧屏幕的坐标上（多屏拔掉副屏、缩放切换后窗口跑出可见区）。
            if (m.Msg == 0x007E || m.Msg == 0x02E0)   // WM_DISPLAYCHANGE / WM_DPICHANGED
            {
                base.WndProc(ref m);
                try
                {
                    if (IsHandleCreated && !IsDisposed)
                        BeginInvoke((MethodInvoker)OnDisplayChanged);
                }
                catch { }
                return;
            }

            // 蓝牙/音频设备热插拔：即时触发枚举与顶部连接横幅（不等 2.5s 轮询）。
            if (m.Msg == 0x0219)
            {
                HandleDeviceChange(m.WParam);
            }

            base.WndProc(ref m);
        }

        private void CloseApp() { Close(); }

        private void MinimizeApp() { WindowState = FormWindowState.Minimized; }

        private void ApplyMinSizeForWorkArea(Rectangle wa)
        {
            if (wa.Width <= 0 || wa.Height <= 0) return;
            _minBaseW = Math.Min(960, Math.Max(480, wa.Width));
            _minBaseH = Math.Min(620, Math.Max(320, wa.Height));
            var ms = new Size(_minBaseW, _minBaseH);
            if (MinimumSize != ms) MinimumSize = ms;
        }

        /// <summary>把窗口矩形收敛到指定屏幕工作区内：尺寸不超屏、位置不跑出可见区。</summary>
        private Rectangle ClampToWorkArea(Rectangle b, Screen sc)
        {
            if (sc == null) sc = Screen.PrimaryScreen;
            Rectangle wa = sc.WorkingArea;
            int minW = Math.Min(960, wa.Width), minH = Math.Min(620, wa.Height);
            int w = Math.Max(minW, Math.Min(b.Width, wa.Width));
            int h = Math.Max(minH, Math.Min(b.Height, wa.Height));
            int x = Math.Max(wa.Left, Math.Min(b.X, wa.Right - w));
            int y = Math.Max(wa.Top, Math.Min(b.Y, wa.Bottom - h));
            return new Rectangle(x, y, w, h);
        }

        /// <summary>当前操作所属屏幕：光标在窗口内时以光标所在屏为准（多屏双击标题栏/全屏跟着鼠标走）。</summary>
        private Screen TargetScreen()
        {
            try
            {
                Point cur = Cursor.Position;
                if (Bounds.Contains(cur)) return Screen.FromPoint(cur);
            }
            catch { }
            return Screen.FromRectangle(Bounds);
        }

        private void OnDisplayChanged()
        {
            if (_applyingBounds || IsDisposed || !IsHandleCreated) return;
            try
            {
                Screen sc = TargetScreen();
                ApplyMinSizeForWorkArea(_fullScreen ? sc.Bounds : sc.WorkingArea);
                _applyingBounds = true;
                try
                {
                    if (_fullScreen) Bounds = sc.Bounds;
                    else if (_maximized) Bounds = sc.WorkingArea;
                    else
                    {
                        Rectangle nb = ClampToWorkArea(Bounds, sc);
                        if (nb != Bounds) Bounds = nb;
                    }
                }
                finally { _applyingBounds = false; }
                UpdateUiScale();
                _paintSig = null;
                Invalidate();
            }
            catch (Exception ex) { Log.Warn("显示器/DPI 变化适配失败：" + ex.Message); }
        }

        private void MaximizeApp()
        {
            if (_fullScreen) return;
            if (!_maximized)
            {
                RememberNormalBounds();
                Screen sc = TargetScreen();
                _restoreRect = ClampToWorkArea(Bounds, sc);
                ApplyMinSizeForWorkArea(sc.WorkingArea);
                _maximized = true;
                _applyingBounds = true;
                try { Bounds = sc.WorkingArea; }
                finally { _applyingBounds = false; }
            }
            else
            {
                _maximized = false;
                Screen sc = Screen.FromRectangle(_restoreRect);
                ApplyMinSizeForWorkArea(sc.WorkingArea);
                _applyingBounds = true;
                try { Bounds = ClampToWorkArea(_restoreRect, sc); }
                finally { _applyingBounds = false; }
            }
            _paintSig = null;
            Invalidate();
        }

        private bool _fullScreen;

        /// <summary>
        /// 真·全屏：铺满整块屏幕（含任务栏区域），并隐藏自绘标题栏与播放条，画面按比例缩放不拉伸。
        /// F11 切换、Esc 退出。窗口本身无边框，所以只改 Bounds 就够。
        /// 支持多显示器 / 不同分辨率 / 不同 DPI：进入时记住当前屏，退出时回到原屏且不越界。
        /// </summary>
        private void ToggleFullScreen()
        {
            if (!_fullScreen)
            {
                RememberNormalBounds();
                _fullscreenRestoreRect = _maximized ? _restoreRect : ClampToWorkArea(Bounds, TargetScreen());
                _fullscreenWasMaximized = _maximized;
                Screen sc = TargetScreen();
                _maximized = false;
                _fullScreen = true;
                ApplyMinSizeForWorkArea(sc.Bounds);
                _applyingBounds = true;
                try { Bounds = sc.Bounds; }
                finally { _applyingBounds = false; }
                ModeMenuOpen = false;
                UserMenu = false;
                // 搜索框是 WinForms 子控件，自绘层隐藏它不会跟着藏，得单独处理
                if (_searchBox != null) _searchBox.Visible = false;
                Toast("已进入全屏 · 按 Esc 或 F11 退出");
            }
            else
            {
                _fullScreen = false;
                Screen sc = Screen.FromRectangle(_fullscreenRestoreRect);
                ApplyMinSizeForWorkArea(sc.WorkingArea);
                _maximized = _fullscreenWasMaximized;
                _applyingBounds = true;
                try
                {
                    Bounds = _maximized ? sc.WorkingArea : ClampToWorkArea(_fullscreenRestoreRect, sc);
                }
                finally { _applyingBounds = false; }
                Toast("已退出全屏");
            }
            LayoutSearchBox();
            _paintSig = null;   // 签名里没有全屏标志，强制重画
            Invalidate();
        }

        /// <summary>正处于普通窗口态时，把当前尺寸与左上角位置记进设置（最大化/全屏/最小化时不覆盖）。</summary>
        private void RememberNormalBounds()
        {
            if (St == null || _maximized || _fullScreen) return;
            if (WindowState != FormWindowState.Normal) return;
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            St.WinW = ClientSize.Width;
            St.WinH = ClientSize.Height;
            St.WinX = Left;
            St.WinY = Top;
        }

        /// <summary>把当前会话写进设置（关窗、定时存盘共用）。</summary>
        public void SaveSession()
        {
            try
            {
                St.Volume = Volume;
                RememberNormalBounds();
                St.Queue.Clear();
                foreach (var s in Queue) St.Queue.Add(s);
                // 只有真正播出声音的歌才记成「上次播放」，否则会一直恢复一首取不到流的歌
                if (Now != null && (Engine.State == PlayState.Playing || Engine.State == PlayState.Paused || Engine.DurationSec > 0))
                {
                    St.LastSong = Now;
                    St.LastPos = Engine.PositionSec;
                }
                St.LastSrc = SrcTab;
                St.Save();
            }
            catch (Exception ex) { Log.Error("保存会话失败", ex); }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { InitSystemIntegration(); }
            catch (Exception ex) { Log.Warn("系统集成初始化失败：" + ex.Message); }
            try { InitSmtc(); } catch { }
            try { if (St != null && St.GlobalMediaKeys) RegisterGlobalHotkeys(); } catch { }
            try { RegisterCustomHotkeys(false); } catch { }
            try { ApplySleepSetting(); } catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 开启“关闭最小化到托盘”且是用户点 X/Alt+F4：隐藏而不是退出，托盘菜单可彻底退出。
            if (!_reallyExit && St != null && St.TrayOnClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                try
                {
                    if (_tray != null)
                    {
                        _tray.Visible = true;
                        _tray.ShowBalloonTip(1500, "MVPlayer", "已最小化到托盘，双击图标恢复窗口", ToolTipIcon.Info);
                    }
                }
                catch { }
                return;
            }

            SaveSession();
            try { _timer.Stop(); } catch { }
            try { if (_playCts != null) _playCts.Cancel(); } catch { }
            try { if (Spec != null) Spec.Dispose(); } catch { }
            try { if (AiService != null) AiService.Dispose(); } catch { }
            try { if (Proxy != null) Proxy.Dispose(); } catch { }
            try { if (Engine != null) Engine.Dispose(); } catch { }
            try { if (_dl != null && !_dl.IsDisposed) _dl.Close(); } catch { }
            try { StopSleepTimer(); } catch { }
            try { UnregisterGlobalHotkeys(); } catch { }
            try { UnregisterCustomHotkeys(); } catch { }
            try { DisposeSmtc(); } catch { }
            try
            {
                if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            }
            catch { }
            base.OnFormClosing(e);
        }

        // ================= 桌面歌词 =================

        private DesktopLyric _dl;
        private string _dlMain = "", _dlNext = "";

        private void UpdateDesktopLyric()
        {
            if (St == null) return;
            if (!St.DesktopLyric)
            {
                if (_dl != null && !_dl.IsDisposed && _dl.Visible) _dl.Hide();
                return;
            }
            string main = "", next = "";
            if (LyricLines.Count > 0)
            {
                int i = LyricIndex < 0 ? 0 : LyricIndex;
                if (i < LyricLines.Count) main = LyricLines[i].Text;
                if (i + 1 < LyricLines.Count) next = LyricLines[i + 1].Text;
            }
            else if (Now != null) main = Now.Name + " - " + Now.ArtistText;

            bool created = false;
            if (_dl == null || _dl.IsDisposed)
            {
                _dl = new DesktopLyric();
                _dl.ClosedCallback = delegate { St.DesktopLyric = false; St.SaveThrottled(); };
                _dl.MovedCallback = delegate(int x, int y)
                {
                    St.DesktopLyricX = x;
                    St.DesktopLyricY = y;
                    St.SaveThrottled();
                };
                // 强制新窗口走一次 SetLyric（即使当前没有歌词、文案为空也要把初始尺寸/占位画出来）。
                _dlMain = null;
                _dlNext = null;
                created = true;
            }
            if (main != _dlMain || next != _dlNext)
            {
                _dlMain = main;
                _dlNext = next;
                _dl.SetLyric(main, next, St.DesktopLyricFont);
            }
            if (created && (St.DesktopLyricX != -1 || St.DesktopLyricY != -1))
                _dl.RestorePlacement(St.DesktopLyricX, St.DesktopLyricY);
            // 先处理显示，再判断歌词是否变化：以前先 return 会让「双击关闭/设置里关掉后再开」
            // 在歌词没换句时一直不重新出现，必须等到下一句歌词才冒出来。
            if (!_dl.Visible) _dl.Show();
        }

        // ================= 输入 =================

        public void AddHit(Rectangle r, Action click, string tip = null, CursorKind cur = CursorKind.Hand)
        {
            if (_suppressHits) return;
            Hits.Add(new Hit { Rect = r, Click = click, Tip = tip, Cursor = cur });
        }

        // 抽屉打开时整屏铺的那块「点哪关哪」：后面画的主舞台元素是唯一能真正响应它的一块，
        // 所以 OnMouseDown 要能把它和其它命中区分开（见 IsDismissHit）。
        public void AddDismissHit(Rectangle r, Action click)
        {
            _dismissHit = Hits.Count;
            Hits.Add(new Hit { Rect = r, Click = click, Cursor = CursorKind.Default });
        }

        private int _dismissHit = -1;

        /// <summary>这个位置的命中是不是「点哪关哪」那块整屏遮罩。</summary>
        private bool IsDismissHit(Point p)
        {
            for (int i = Hits.Count - 1; i >= 0; i--)
            {
                var h = Hits[i];
                if (h.Rect.Contains(p)) return i == _dismissHit && h.Click != null;
            }
            return false;
        }

        private Hit FindHit(Point p)
        {
            for (int i = Hits.Count - 1; i >= 0; i--)
            {
                var h = Hits[i];
                if (h.Rect.Contains(p)) return h;
            }
            return new Hit();
        }

        // ---- hover 渐入 ----
        // 鼠标在元素之间移动时，高亮从 0 淡到 1（约 110ms），避免硬闪。
        // 用一个全局 key 记录"当前悬停的是哪个矩形"：同一帧里谁最后命中就算谁，
        // 换目标就重新计时，所以连续划过一排卡片时高亮是"跟手淡入"而不是逐格跳亮。
        private int _hoverKey;
        private float _hoverT;
        private int _hoverSeenKey;
        // 最近一次鼠标移动的时刻：静止态按 8–12fps 刷就够了，但鼠标一动就得临时提帧，
        // 否则 hover 高亮要等下一拍（最多 83ms）才跟手。
        internal int _mouseMoveTick;

        public bool Hover(Rectangle r)
        {
            if (!MouseIn || !r.Contains(MousePos)) return false;
            _hoverSeenKey = r.GetHashCode();
            return true;
        }

        /// <summary>当前位置命中 r 时返回 0..1 的 hover 渐入进度，用来乘高亮透明度。</summary>
        public float HoverA(Rectangle r)
        {
            if (!Hover(r)) return 0f;
            return _hoverT;
        }

        public bool Hover(RectangleF rf)
        {
            if (!MouseIn || !rf.Contains(MousePos.X, MousePos.Y)) return false;
            _hoverSeenKey = rf.GetHashCode();
            return true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            
            base.OnMouseMove(e);
            Point lp = ToLogical(e.Location);
            MousePos = lp;
            MouseIn = true;
            _mouseMoveTick = Environment.TickCount;

            // 可视化模式（如莫比乌斯环）拖动旋转：按下后移动鼠标直接交给插件。
            if (_pluginVizDrag)
            {
                if ((Control.MouseButtons & MouseButtons.Left) == 0)
                {
                    _pluginVizDrag = false;
                    if (Viz != null) Viz.PluginVizPointerUp(lp);
                    Invalidate();
                }
                else
                {
                    if (Viz != null) Viz.PluginVizPointerMove(lp);
                    Invalidate();
                    return;
                }
            }

            // 3D 舞台只在自己的预设中接管转盘拖动，不影响插件模式。
            if (Stage3DView.CarouselDragMove(lp))
            {
                Invalidate();
                return;
            }

            // 保险：鼠标在窗口外松开（或被 TextBox 等子控件吃掉 MouseUp）会让拖动状态卡住，
            // 下一帧一旦发现左键已经松开就强制收尾。
            if ((_dragSeek || _dragVol || EqDragIndex >= 0 || DragLyricSize || _dragWindow)
                && (Control.MouseButtons & MouseButtons.Left) == 0)
            {
                OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, e.X, e.Y, 0));
            }

            if (_dragWindow)
            {
                var scr = PointToScreen(e.Location);
                Location = new Point(scr.X - _dragOrigin.X, scr.Y - _dragOrigin.Y);
                return;
            }
            if (_dragSeek)
            {
                ApplySeekFromX(lp.X);
                return;
            }
            if (_dragVol)
            {
                ApplyVolumeFromX(lp.X);
                return;
            }
            if (EqDragIndex >= 0)
            {
                ApplyEqAt(EqDragIndex, lp.Y);
                return;
            }
            if (DragLyricSize)
            {
                ApplyLyricSizeFromX(lp.X);
                return;
            }

            // 设备选择器是模态浮层：框外不显示底层抽屉/主界面的手型光标。
            if (EqDevicePickerOpen && !_eqDeviceBox.Contains(lp))
            {
                if (_cursorNow != CursorKind.Default) { _cursorNow = CursorKind.Default; ApplyCursor(); }
                return;
            }

            var h = FindHit(lp);
            CursorKind k = h.Tip != null || h.Click != null ? h.Cursor : CursorKind.Default;
            if (k == CursorKind.Default && _cursorNow != CursorKind.Default) { _cursorNow = k; ApplyCursor(); }
            else if (k != _cursorNow) { _cursorNow = k; ApplyCursor(); }
        }

        private void ApplyCursor()
        {
            try
            {
                if (_cursorNow == CursorKind.Hand) Cursor = Cursors.Hand;
                else if (_cursorNow == CursorKind.SizeWE) Cursor = Cursors.SizeWE;
                else if (_cursorNow == CursorKind.SizeAll) Cursor = Cursors.SizeAll;
                else Cursor = Cursors.Default;
            }
            catch { }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            MouseIn = false;
            MousePos = new Point(-9999, -9999);
        }

        /// <summary>
        /// 主舞台空白处（除了顶栏/底部播放条）被点击时：
        ///   * 开着抽屉/滑出栏 → 先关它，并把这次点击吃掉（不再顺手跳播放页）
        ///   * 其余情况不做任何跳转：主页点空白就留在主页，避免误触突然切到播放页。
        /// 只在命中区为空、且没拖到任何东西时才接管，所以侧栏里的卡片文字照样能点。
        /// </summary>
        private bool MasterStageClick(Point p)
        {
            if (p.Y < Theme.TopBarH || p.Y > VH - Theme.PlayerH) return false;
            // 歌单架/播放队列只在播放页滑出，它们自己会拦点击（RailClick），那两块交给侧栏处理
            if (View == ViewMode.Now && RailLeftRect.Contains(p)) return false;
            if (View == ViewMode.Now && RailRightRect.Contains(p)) return false;
            if (!FindHit(p).Rect.IsEmpty && !IsDismissHit(p)) return false;
            if (Panel != PanelKind.None || UserMenu || ModeMenuOpen)
            {
                Panel = PanelKind.None;
                UserMenu = false;
                ModeMenuOpen = false;
                return true;
            }
            // 抽屉的整屏遮罩自己会关面板（命中已在上面放行），这里不重复处理
            return false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Point lp = ToLogical(e.Location);

            // 设备适配选择器是模态浮层：点在选择器外只关选择器，保留抽屉与当前曲线。
            if (EqDevicePickerOpen && e.Button == MouseButtons.Left && !_eqDeviceBox.Contains(lp))
            {
                EqDevicePickerOpen = false;
                Invalidate();
                return;
            }

            // 录制自定义快捷键时，点到别处即取消录制；若点到录制按钮，下面的命中会重新开始录制。
            if (_hotkeyCapture != 0)
                CancelHotkeyCapture(false);

            // 3D 舞台封面转盘：按下、横向拖动切歌。
            // 头像菜单/模式菜单/抽屉开着时先让点击落到关闭浮层，不要被转盘中心吞掉。
            if (View == ViewMode.Now && Panel == PanelKind.None && !UserMenu && !ModeMenuOpen
                && Stage3DView.CarouselTryDown(lp))
                return;
            if (e.Button == MouseButtons.Left && _searchBox.Focused)
            {
                var h0 = FindHit(lp);
                if (h0.Click == null) _searchBox.Visible = true;
            }
            var h = FindHit(lp);
            if (e.Button == MouseButtons.Left)
            {
                // 液态玻璃播放条：落在胶囊里按下就触发玻璃弹性放大（命中按钮照常执行）。
                if (!_fullScreen && Panel == PanelKind.None && !UserMenu && !ModeMenuOpen)
                {
                    var pBar = new Rectangle(Theme.PlayerSideGap, VH - Theme.PlayerH - Theme.PlayerBottomGap,
                        VW - Theme.PlayerSideGap * 2, Theme.PlayerH);
                    if (pBar.Contains(lp)) _barPressed = true;
                }
                // 侧栏上盖了一层抽屉/滑出栏时，这两块的命中区纯属"压住"：
                // 落在主舞台空白处应该 关面板 / 回播放页，而不是被侧栏吃掉。
                if (MasterStageClick(lp)) return;
                if (Panel == PanelKind.None && RailClick(lp.X, lp.Y)) return;
                if (h.Click != null) { h.Click(); return; }
                // 可视化模式自己的鼠标拖拽（莫比乌斯环旋转等），放在按钮/侧栏命中之后。
                if (View == ViewMode.Now && Panel == PanelKind.None && Viz != null
                    && Viz.PluginVizPointerDown(lp))
                {
                    _pluginVizDrag = true;
                    Invalidate();
                    return;
                }
                // 空白处按住拖动窗口
                if (lp.Y < 58 || lp.Y > VH - 108)
                {
                    _dragWindow = true;
                    _dragOrigin = PointToScreen(e.Location);
                    _dragOrigin.Offset(-Location.X, -Location.Y);
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            
            base.OnMouseUp(e);
            _barPressed = false;
            Point lp = ToLogical(e.Location);

            if (_pluginVizDrag)
            {
                _pluginVizDrag = false;
                if (Viz != null) Viz.PluginVizPointerUp(lp);
                Invalidate();
            }
            Stage3DView.CarouselDragUp();
            _dragWindow = false;
            if (_dragSeek)
            {
                _dragSeek = false;
                if (Now != null)
                {
                    double total = Engine.DurationSec > 0 ? Engine.DurationSec : (Now.DurationMs / 1000.0);
                    double target = total > 0 ? Math.Min(SeekValue, total) : SeekValue;
                    Log.Info("跳转到 " + target.ToString("0.0") + "s");
                    Engine.Position = TimeSpan.FromSeconds(target);
                    PreviewLyricAt(target);
                }
                Seeking = false;
            }
            _dragVol = false;
            EqDragIndex = -1;
            DragLyricSize = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            Point lp = ToLogical(e.Location);

            // 插件可视化（Mineradio 封面 / 莫比乌斯环）：双击复位视角与缩放。
            // 双击的第二次 MouseDown 已启动过一次拖动，这里取消拖动并交给插件回正。
            if (View == ViewMode.Now && Panel == PanelKind.None && Viz != null
                && e.Button == MouseButtons.Left && Viz.PluginVizPointerDoubleClick(lp))
            {
                _pluginVizDrag = false;
                Invalidate();
                return;
            }

            if (lp.Y < 58)
            {
                var h = FindHit(lp);
                if (h.Click == null) MaximizeApp();
            }
        }

        public double SeekValue;

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            // 封面模式下滚轮缩放视角（用户要求），不参与页面滚动

            base.OnMouseWheel(e);
            Point lp = ToLogical(e.Location);

            // 设备选择器打开时滚轮只滚动右侧设备列表，不穿透到底层抽屉/页面。
            if (EqDevicePickerOpen)
            {
                int ewd = -Math.Sign(e.Delta);
                float nextScroll = _eqDeviceScroll + ewd * 58f;
                if (nextScroll < 0) nextScroll = 0;
                if (nextScroll > _eqDeviceMaxScroll) nextScroll = _eqDeviceMaxScroll;
                _eqDeviceScroll = nextScroll;
                Invalidate();
                return;
            }

            // 抽屉/搜索下拉优先滚动各自列表（设置面板走 MouseWheel 事件订阅，不在此处理）。
            // wd：向下滚为正（与 Scroll* 行偏移方向一致）。
            int wd = -Math.Sign(e.Delta);
            if (Panel == PanelKind.Queue)
            {
                int maxQ = Math.Max(0, Queue.Count - _queueVisibleRows);
                ScrollQueue = Math.Max(0, Math.Min(maxQ, ScrollQueue + wd * 3));
                return;
            }
            if (Panel == PanelKind.Shelf)
            {
                int maxS = Math.Max(0, Shelf.Count - _shelfVisibleRows);
                ScrollShelf = Math.Max(0, Math.Min(maxS, ScrollShelf + wd * 3));
                return;
            }
            if (Panel == PanelKind.Search)
            {
                ScrollResults = Math.Max(0, Math.Min(_resultsMaxScroll, ScrollResults + wd * 3));
                return;
            }

            // 两侧歌单架/播放队列优先吃滚轮：架子挡住的地方必须先上下滚架子，
            // 不能被子层的可视化缩放或 3D 转盘切歌抢走（用户反馈架子滚不动）。
            if (View == ViewMode.Now && Panel == PanelKind.None && RailWheel(lp.X, lp.Y, wd)) return;

            // 可视化模式滚轮缩放（如莫比乌斯环），优先于 3D 舞台转盘切歌和页面滚动。
            if (View == ViewMode.Now && Panel == PanelKind.None && Viz != null
                && Viz.PluginVizPointerWheel(lp, e.Delta))
            {
                Invalidate();
                return;
            }

            // 3D 舞台封面/邻封面上滚动切歌。
            if (View == ViewMode.Now && Panel == PanelKind.None
                && Stage3DView.CarouselWheel(lp, e.Delta))
                return;

            // 悬停在底部上一首/下一首按钮上时，滚轮直接切歌（滚轮式切歌），
            // 优先级高于底部条的音量滚轮与歌词滚动。
            if (View == ViewMode.Now && Panel == PanelKind.None
                && (_prevBtnRect.Contains(lp) || _nextBtnRect.Contains(lp)))
            {
                if (e.Delta > 0) Prev();
                else Next();
                return;
            }

            int d = Math.Sign(e.Delta) * -1;

            // 可视化面板自己滚（必须放在「有面板就返回」之前，否则永远滚不动）
            if (Panel == PanelKind.Preset)
            {
                ScrollPreset = Math.Max(0, ScrollPreset + d * 0.9);
                return;
            }
            if (Panel != PanelKind.None) return;

            if (View == ViewMode.Home)
            {
                // 直接在这里夹紧（以前只在 Paint 里夹）：Paint 若提前 return 就不会纠正，
                // 而且靠绘制帧纠正会多滚一帧，看起来像"滚到头卡一下"。
                double limit = _homeMaxScroll > 1f ? _homeMaxScroll / 48.0 : 0.0;
                double next = ScrollHome + d * 1.4;   // 一格滚 1.4*48 ≈ 67px，滚过整页不用划十几次
                if (next < 0) next = 0;
                if (next > limit) next = limit;
                ScrollHome = next;
                // 滚轮日志改成只在滚动范围异常时记（每格都记会把日志刷爆，查别的 bug 时根本翻不到）
                if (_homeMaxScroll < 1f)
                    MVPlayerNative.Core.Log.Warn("滚轮主页 d=" + d + " 但 maxScroll=" + _homeMaxScroll.ToString("0") + "，内容高度算成 0 了");
                return;
            }
            if (View == ViewMode.Tracks)
            {
                // 上限用绘制层回写的 _tracksMaxScroll（单位：行），内容不足一屏时为 0。
                // 以前只夹下限，滚过末行后 ScrollTracks 继续增大，要等下一帧绘制才被 effScroll 压回，表现为短暂空滚。
                double nextTracks = ScrollTracks + d * 3;
                if (nextTracks < 0) nextTracks = 0;
                if (nextTracks > _tracksMaxScroll) nextTracks = _tracksMaxScroll;
                ScrollTracks = nextTracks;
                return;
            }
            // Now 视图：滚轮改歌词偏移或音量
            if (MouseIn && MousePos.Y > VH - 108)
            {
                // 上滚增大、下滚减小（与主流播放器一致）；d 向下为正，所以用 -d。
                SetVolume(Volume - d * 0.03);
                return;
            }
            LyricTarget = Math.Max(-3, Math.Min(LyricLines.Count + 2, LyricTarget + d * 0.9));
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_hotkeyCapture != 0)
            {
                Keys key = keyData & Keys.KeyCode;
                if (key == Keys.None) return true;
                if (key == Keys.Escape)
                {
                    CancelHotkeyCapture(true);
                    return true;
                }
                if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu ||
                    key == Keys.LWin || key == Keys.RWin)
                {
                    // 只按下修饰键时继续等待主键。
                    return true;
                }
                string spec = HotkeySpec.FromKeyData(keyData);
                string err = null;
                bool valid = spec != null && HotkeySpec.Validate(spec, out err);
                if (!valid)
                {
                    Toast(err ?? "无法识别这个按键");
                    return true;
                }
                int slot = _hotkeyCapture;
                spec = HotkeySpec.Normalize(spec, "");
                // 播放/暂停、上一首、下一首三个槽位互斥，避免注册时后一个被前一个占用。
                for (int s = 1; s <= 3; s++)
                {
                    if (s == slot) continue;
                    string other = HotkeySlotValue(s);
                    if (!string.IsNullOrEmpty(other) && string.Equals(spec, other, StringComparison.OrdinalIgnoreCase))
                    {
                        Toast("这个快捷键已用于「" + HotkeySlotName(s) + "」，请换一个");
                        return true;
                    }
                }
                SetHotkeySlot(slot, spec);
                _hotkeyCapture = 0;
                St.Save();
                RebindCustomHotkeys();
                Toast("已设置" + HotkeySlotName(slot) + "快捷键：" + HotkeySpec.Display(spec));
                Invalidate();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // F11 全屏不受搜索框焦点影响，放在最前面
            if (e.KeyCode == Keys.F11) { ToggleFullScreen(); e.Handled = true; return; }
            if (EqDevicePickerOpen && e.KeyCode == Keys.Escape)
            {
                EqDevicePickerOpen = false;
                e.Handled = true;
                return;
            }
            if (ModeMenuOpen && e.KeyCode == Keys.Escape)
            {
                ModeMenuOpen = false;
                e.Handled = true;
                return;
            }
            if (e.Control && e.KeyCode == Keys.I)
            {
                ToggleInfinite();
                e.Handled = true;
                return;
            }
            if (_searchBox.Focused && e.KeyCode != Keys.Escape) return;

            // 自定义快捷键：窗口前台时即使全局热键被占用没注册上，也能直接生效（WM_HOTKEY 重复到达由去重拦截）。
            if (HotkeySpec.Matches(St.HotkeyPlay, e.KeyData))
            {
                DispatchMediaCommand(MediaCommand.PlayPause, "custom-key");
                e.Handled = true;
                return;
            }
            if (HotkeySpec.Matches(St.HotkeyPrev, e.KeyData))
            {
                DispatchMediaCommand(MediaCommand.Prev, "custom-key");
                e.Handled = true;
                return;
            }
            if (HotkeySpec.Matches(St.HotkeyNext, e.KeyData))
            {
                DispatchMediaCommand(MediaCommand.Next, "custom-key");
                e.Handled = true;
                return;
            }

            // 兼容旧提示里的 Ctrl+← / Ctrl+→ 前台切歌（纯 ←/→ 仍是 ±5 秒快进快退）。
            if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Left)
            {
                DispatchMediaCommand(MediaCommand.Prev, "ctrl-arrow");
                e.Handled = true;
                return;
            }
            if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Right)
            {
                DispatchMediaCommand(MediaCommand.Next, "ctrl-arrow");
                e.Handled = true;
                return;
            }

            switch (e.KeyCode)
            {
                case Keys.Space:
                    TogglePlay();
                    e.Handled = true;
                    break;
                case Keys.Left:
                    if (Engine.DurationSec > 0) Engine.Position = TimeSpan.FromSeconds(Math.Max(0, Engine.PositionSec - 5));
                    break;
                case Keys.Right:
                    if (Engine.DurationSec > 0) Engine.Position = TimeSpan.FromSeconds(Math.Min(Engine.DurationSec, Engine.PositionSec + 5));
                    break;
                case Keys.Up:
                    SetVolume(Volume + 0.05);
                    break;
                case Keys.Down:
                    SetVolume(Volume - 0.05);
                    break;
                case Keys.Escape:
                    if (_fullScreen) { ToggleFullScreen(); }
                    else if (Panel != PanelKind.None) { Panel = PanelKind.None; }
                    else if (View == ViewMode.Plugin) { View = ViewMode.Home; PluginViewId = null; }
                    else if (View == ViewMode.Tracks) { View = Now != null ? ViewMode.Now : ViewMode.Home; }
                    else _searchBox.Visible = false;
                    break;
                case Keys.F11:
                    ToggleFullScreen();
                    e.Handled = true;
                    break;
                case Keys.MediaPlayPause:
                    DispatchMediaCommand(MediaCommand.PlayPause, "key");
                    e.Handled = true;
                    break;
                case Keys.MediaNextTrack:
                    DispatchMediaCommand(MediaCommand.Next, "key");
                    e.Handled = true;
                    break;
                case Keys.MediaPreviousTrack:
                    DispatchMediaCommand(MediaCommand.Prev, "key");
                    e.Handled = true;
                    break;
                case Keys.MediaStop:
                    DispatchMediaCommand(MediaCommand.Stop, "key");
                    e.Handled = true;
                    break;
                default:
                    // 交给插件命令处理（格式如 "Ctrl+Alt+R"）
                    if (MVPlayerNative.Core.PluginManager.TryRunKey(e.KeyCode, e.Control, e.Alt, e.Shift))
                        e.Handled = true;
                    break;
            }
        }

        // ================= 搜索 =================

        private void OnSearchTextChanged(object sender, EventArgs e)
        {
            _pendingQuery = _searchBox.Text;
            _searchDebounce = 0.35;
        }

        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                _pendingQuery = _searchBox.Text;
                _searchDebounce = 0;
                Query = _pendingQuery;
                if (string.IsNullOrWhiteSpace(Query)) ResetSearch();
                else { RememberSearch(Query); DoSearch(Query); }
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                ResetSearch();
                _searchBox.Text = "";
                _pendingQuery = "";
                _searchDebounce = 0;
                Query = "";
                // 只关闭搜索，不切换当前页面：在播放页点搜索框/按 Esc 仍留在播放页
                e.SuppressKeyPress = true;
            }
        }

        private void ResetSearch()
        {
            _searchSeq++;
            Results.Clear();
            PlaylistResults.Clear();
            Searching = false;
            ScrollResults = 0;
            if (Panel == PanelKind.Search) Panel = PanelKind.None;
        }

        /// <summary>把用户确认过的关键词写入搜索历史（去重、置顶、最多 20 条，持久化到 settings.json）。</summary>
        private void RememberSearch(string kw)
        {
            try
            {
                kw = (kw ?? "").Trim();
                if (kw.Length == 0 || St == null) return;
                if (St.History == null) St.History = new List<string>();
                St.History.RemoveAll(delegate (string h) { return string.Equals(h, kw, StringComparison.OrdinalIgnoreCase); });
                St.History.Insert(0, kw);
                while (St.History.Count > 20) St.History.RemoveAt(St.History.Count - 1);
                St.SaveThrottled();
            }
            catch { }
        }

        /// <summary>搜索模式切换：歌曲 ⇄ 歌单。已有搜索结果时立刻按新模式重搜。</summary>
        public void ToggleSearchMode()
        {
            _searchMode = _searchMode == 0 ? 1 : 0;
            Results.Clear();
            PlaylistResults.Clear();
            ScrollResults = 0;
            if (Panel == PanelKind.Search) Panel = PanelKind.None;
            Invalidate();
            if (!string.IsNullOrWhiteSpace(Query)) DoSearch(Query);
            else Toast(_searchMode == 1 ? "搜索模式：歌单（输入关键词搜公开歌单）" : "搜索模式：歌曲");
        }

        public async void DoSearch(string kw)
        {
            if (_searchMode == 1) { DoPlaylistSearch(kw); return; }
            EnableCoverLoading("发起搜索");
            int seq = ++_searchSeq;
            Log.Info("搜索开始「" + kw + "」src=" + SrcTab);
            Searching = true;
            Results.Clear();
            ScrollResults = 0;
            Panel = PanelKind.Search;
            ModeMenuOpen = false;
            // 不再强制 View = Home：在播放页点击搜索框发起搜索时留在当前页，只弹出结果浮层
            try
            {
                // 流式搜索：哪个平台先回来就先显示哪个，不再等最慢的那个（汽水常年 1s+）。
                // 每个平台独立 await，结果到了就地合并重排；全部结束才收尾。
                var srcList = new List<string>();
                if (SrcTab == null || SrcTab == Src.All)
                {
                    foreach (var s0 in Src.Searchable) srcList.Add(s0);
                }
                else srcList.Add(SrcTab);

                var parts = new Dictionary<string, List<Song>>();
                var tasks = new List<Task>();
                int arrived = 0;
                foreach (var s0 in srcList)
                {
                    string cap = s0;
                    tasks.Add(Task.Run(async delegate
                    {
                        List<Song> got = null;
                        try { got = await Agg.SearchAsync(cap, kw, 12, CancellationToken.None).ConfigureAwait(false); }
                        catch { }
                        lock (parts)
                        {
                            if (!parts.ContainsKey(cap)) parts[cap] = got ?? new List<Song>();
                            arrived++;
                        }
                    }));
                }

                // 只要还没全部到齐，就每 60ms 把已到的部分刷进结果列表
                // 注意这里不能 ConfigureAwait(false)：Results / Searching / 重绘都要在 UI 线程上做，
                // 否则后台线程改 List 的同时 UI 正在画，会抛「集合已修改」或画出半截列表。
                while (true)
                {
                    await Task.Delay(60);
                    if (seq != _searchSeq) return;
                    var ready = new List<List<Song>>();
                    lock (parts)
                    {
                        foreach (var s0 in srcList)
                        {
                            List<Song> one;
                            if (parts.TryGetValue(s0, out one) && one != null && one.Count > 0) ready.Add(one);
                        }
                    }
                    if (ready.Count > 0)
                    {
                        var merged = new List<Song>();
                        int mx = 0;
                        foreach (var l in ready) if (l.Count > mx) mx = l.Count;
                        for (int i = 0; i < mx; i++)
                            foreach (var l in ready)
                                if (i < l.Count) merged.Add(l[i]);
                        Results.Clear();
                        Results.AddRange(merged);
                        if (LyricWarm != null) LyricWarm.WarmFront(Results, 16);
                        Invalidate();
                    }
                    bool done;
                    lock (parts) { done = (arrived >= srcList.Count); }
                    if (done) break;
                }
                if (seq != _searchSeq) return;
                // 同一首歌（歌名 + 首位歌手相同）跨平台合并来源，供面板画 .sr-src-group 徽标组
                try
                {
                    var groups = new Dictionary<string, List<string>>();
                    for (int gi = 0; gi < Results.Count; gi++)
                    {
                        var sg = Results[gi];
                        if (sg == null) continue;
                        string key = (sg.Name ?? "") + "\\u0001" + (sg.Artists != null && sg.Artists.Count > 0 ? sg.Artists[0] : "");
                        List<string> arr2;
                        if (!groups.TryGetValue(key, out arr2)) { arr2 = new List<string>(); groups[key] = arr2; }
                        if (!arr2.Contains(sg.Source)) arr2.Add(sg.Source);
                    }
                    for (int gi = 0; gi < Results.Count; gi++)
                    {
                        var sg = Results[gi];
                        if (sg == null) continue;
                        string key = (sg.Name ?? "") + "\\u0001" + (sg.Artists != null && sg.Artists.Count > 0 ? sg.Artists[0] : "");
                        List<string> arr2;
                        if (groups.TryGetValue(key, out arr2) && arr2.Count > 1) sg.AllSources = arr2;
                    }
                }
                catch { }
                Searching = false;
                if (Results.Count == 0) Toast("没有找到「" + kw + "」");
                LoadCovers(Results);
                if (LyricWarm != null) LyricWarm.WarmFront(Results, 16);
            }
            catch (Exception ex)
            {
                if (seq != _searchSeq) return;
                Searching = false;
                Log.Warn("搜索失败：" + ex.Message);
                Toast("搜索失败：" + ex.Message);
            }
        }

        /// <summary>歌单搜索（搜索模式=歌单）：四个平台并发、流式合并，按 平台轮流 排列；
        /// 同名同作者的歌单跨平台合并来源徽标（AllSources），点一行直接打开歌单曲目页。</summary>
        private async void DoPlaylistSearch(string kw)
        {
            EnableCoverLoading("发起歌单搜索");
            int seq = ++_searchSeq;
            Log.Info("歌单搜索开始「" + kw + "」src=" + SrcTab);
            Searching = true;
            Results.Clear();
            PlaylistResults.Clear();
            ScrollResults = 0;
            Panel = PanelKind.Search;
            ModeMenuOpen = false;
            try
            {
                var srcList = new List<string>();
                if (SrcTab == null || SrcTab == Src.All)
                {
                    foreach (var s0 in Src.Searchable) srcList.Add(s0);
                }
                else srcList.Add(SrcTab);

                var parts = new Dictionary<string, List<Playlist>>();
                var tasks = new List<Task>();
                int arrived = 0;
                foreach (var s0 in srcList)
                {
                    string cap = s0;
                    tasks.Add(Task.Run(async delegate
                    {
                        List<Playlist> got = null;
                        try { got = await Agg.SearchPlaylistsAsync(cap, kw, 10, CancellationToken.None).ConfigureAwait(false); }
                        catch { }
                        lock (parts)
                        {
                            if (!parts.ContainsKey(cap)) parts[cap] = got ?? new List<Playlist>();
                            arrived++;
                        }
                    }));
                }

                while (true)
                {
                    await Task.Delay(60);
                    if (seq != _searchSeq) return;
                    var ready = new List<List<Playlist>>();
                    lock (parts)
                    {
                        foreach (var s0 in srcList)
                        {
                            List<Playlist> one;
                            if (parts.TryGetValue(s0, out one) && one != null && one.Count > 0) ready.Add(one);
                        }
                    }
                    if (ready.Count > 0)
                    {
                        var merged = MergePlaylistResults(ready);
                        PlaylistResults.Clear();
                        PlaylistResults.AddRange(merged);
                        try { LoadPlaylistCovers(PlaylistResults.ToArray()); } catch { }
                        Invalidate();
                    }
                    bool done;
                    lock (parts) { done = (arrived >= srcList.Count); }
                    if (done) break;
                }
                if (seq != _searchSeq) return;
                Searching = false;
                if (PlaylistResults.Count == 0) Toast("没有找到歌单「" + kw + "」");
                else { try { LoadPlaylistCovers(PlaylistResults.ToArray()); } catch { } }
                Invalidate();
            }
            catch (Exception ex)
            {
                if (seq != _searchSeq) return;
                Searching = false;
                Log.Warn("歌单搜索失败：" + ex.Message);
                Toast("歌单搜索失败：" + ex.Message);
            }
        }

        private static List<Playlist> MergePlaylistResults(List<List<Playlist>> lists)
        {
            var merged = new List<Playlist>();
            var groups = new Dictionary<string, List<string>>();
            var index = new Dictionary<string, Playlist>();
            int mx = 0;
            foreach (var l in lists) if (l.Count > mx) mx = l.Count;
            for (int i = 0; i < mx; i++)
            {
                foreach (var l in lists)
                {
                    if (i >= l.Count) continue;
                    var pl = l[i];
                    if (pl == null || string.IsNullOrEmpty(pl.Id)) continue;
                    string plName = (pl.Name ?? "").Trim().ToLowerInvariant();
                    string plCreator = (pl.Creator ?? "").Trim().ToLowerInvariant();
                    // 作者为空的（如汽水搜索结果只有 owner_id）不做跨平台合并，按来源+id 独立成条，
                    // 否则同名不同人的歌单会被错误合并掉。
                    string gkey = plCreator.Length == 0
                        ? (pl.Source + "\u0001" + pl.Id)
                        : (plName + "\u0001" + plCreator);
                    Playlist exist;
                    if (index.TryGetValue(gkey, out exist))
                    {
                        List<string> srcs;
                        if (!groups.TryGetValue(gkey, out srcs)) { srcs = new List<string>(); groups[gkey] = srcs; }
                        if (!srcs.Contains(pl.Source)) srcs.Add(pl.Source);
                        if (exist.AllSources == null) exist.AllSources = new List<string>(srcs);
                        else exist.AllSources = new List<string>(srcs);
                        continue;
                    }
                    pl.AllSources = new List<string> { pl.Source };
                    index[gkey] = pl;
                    groups[gkey] = pl.AllSources;
                    merged.Add(pl);
                }
            }
            return merged;
        }

        // ================= 主页 =================

        public async void LoadHome(bool fetchNetwork = true, bool snapshotOnly = false)
        {
            int gen = ++_homeLoadGen;
            int loadStartTick = Environment.TickCount;
            _dailyDay = DateTime.Today;   // 标记"今天这批拉过了"，避免主循环重复触发
            CoverStore.PruneAsync();      // 封面缓存超量就后台清一批，不占首屏时间
            try
            {
                // ---------- 0. 热启动：先把上一轮快照铺满首屏，不等任何网络 ----------
                // 目标：有缓存时 400ms 内就能看到歌单和日推；随后 1.8s 内用新数据静默覆盖。
                // 快照反序列化实测 ~520ms，必须丢到后台线程：否则窗口虽然已经显示，
                // 但 UI 线程被它卡住，用户点什么都不响应（"出来了但点不动"）。
                var snap = await Task.Run(new Func<MVPlayerNative.Core.HomeSnapshot>(MVPlayerNative.Core.HomeCache.LoadSnapshot));
                if (snap != null && snap.Cards.Count > 0)
                {
                    HomeCards.Clear();
                    Shelf.Clear();
                    for (int i = 0; i < snap.Cards.Count; i++)
                    {
                        Playlist c = snap.Cards[i];
                        if (c == null) continue;
                        // 登出后不能还显示上一号的私人歌单：私人内容按当前登录态过滤
                        if ((c.Kind == "fav" || c.Kind == "mine" || c.Kind == "daily") && !SrcLogged(c.Source)) continue;
                        if (c.Kind == "dailypl" && c.Source == Src.QQ && !SrcLogged(Src.QQ)) continue;
                        // 快照不存 Preloaded（太大）；日推卡从快照的 dailies 里补回来，点开才能秒开
                        if (c.Kind == "dailypl" && (c.Preloaded == null || c.Preloaded.Count == 0))
                        {
                            List<Song> pd = snap.GetDaily(c.Source);
                            if (pd != null && pd.Count > 0) c.Preloaded = new List<Song>(pd);
                        }
                        HomeCards.Add(c);
                    }
                    for (int i = 0; i < HomeCards.Count; i++) Shelf.Add(HomeCards[i]);
                    DailySongs.Clear();
                        for (int i = 0; i < snap.Daily.Count; i++)
                        {
                            Song ds = snap.Daily[i];
                            if (ds == null) continue;
                            // 网易云/QQ 的日推是登录态私人内容，退出登录后快照里的旧日推不能再展示
                            if ((ds.Source == Src.NetEase || ds.Source == Src.QQ) && !SrcLogged(ds.Source)) continue;
                            DailySongs.Add(ds);
                        }
                    LoadPlaylistCovers(HomeCards.ToArray());
                    if (DailySongs.Count > 0)
                    {
                        LoadCovers(DailySongs);
                        if (LyricWarm != null) LyricWarm.WarmFront(DailySongs, 24);
                    }
                    _lastHomeSignature = BuildHomeSignature(HomeCards, DailySongs);
                    Log.Info("主页快照命中：歌单 " + HomeCards.Count + " 个，日推 " + DailySongs.Count + " 首（后台刷新中）");
                    if (snapshotOnly)
                    {
                        _homeRenderGen = gen;
                        _homeRenderTick = Environment.TickCount;
                        return;
                    }
                }
                if (gen != _homeLoadGen) return;

                // ---------- 1. 并行取数：四平台我的歌单 + 网易云推荐歌单 + 四平台每日推荐 ----------
                // 每路自己 catch，谁慢都不拖累别人；整体最多等 1.8s，到点先渲染，
                // 没回来的任务继续在后台跑完（平台层会把结果写磁盘缓存，下次就是热启动）。
                var mineBySrc = new Dictionary<string, List<Playlist>>();
                var dailyBySrc = new Dictionary<string, List<Song>>();
                var reco = new List<Playlist>();
                var gate = new object();
                var jobs = new List<Task>();

                var nePlat = Agg.Get(Src.NetEase);
                var ne = nePlat as IRecommendProvider;
                var neAcc = nePlat != null ? nePlat.GetAccount() : null;
                bool neLogged = nePlat != null && neAcc != null && neAcc.Logged;

                if (fetchNetwork)
                {
                foreach (var p in Agg.All)
                {
                    var pp = p;
                    jobs.Add(Task.Run(async delegate
                    {
                        var l = await HomeData.LoadMineAsync(pp).ConfigureAwait(false);
                        if (l == null || l.Count == 0) return;
                        lock (gate) mineBySrc[pp.Src] = l;
                    }));
                }

                if (neLogged)
                {
                    jobs.Add(Task.Run(async delegate
                    {
                        var l = await HomeData.LoadNeDailyPlaylistsAsync(ne).ConfigureAwait(false);
                        if (l == null || l.Count == 0) return;
                        lock (gate) { reco.Clear(); reco.AddRange(l); }
                    }));
                    // 网易云的日推歌曲统一走下面 Searchable 里的 IDailySource（NetEasePlatform 已实现），
                    // 不再单独起第二路重复请求；缓存由插件按 ne:<uid> 读写。
                }

                // 每日推荐按平台分开做：每个平台一张卡，各自打开各自的列表。
                // 网易云那张同时喂给主页的 Hero 大卡（保持"和你 App 里一样"）。
                for (int si = 0; si < Src.Searchable.Length; si++)
                {
                    string src0 = Src.Searchable[si];
                    var p0 = Agg.Get(src0);
                    var daily0 = p0 as IDailySource;
                    if (daily0 == null) continue;
                    // QQ 日推必须登录；其余平台免登录也能拉（酷狗榜单 / 汽水车机 feed）
                    if (src0 == Src.QQ && !SrcLogged(Src.QQ)) continue;
                    var dd = daily0;
                    jobs.Add(Task.Run(async delegate
                    {
                        var l = await HomeData.LoadDailyAsync(dd, src0).ConfigureAwait(false);
                        if (l == null || l.Count == 0) return;
                        lock (gate) dailyBySrc[src0] = l;
                    }));
                }

                if (jobs.Count > 0)
                {
                    // 冷启动的关键是「别等最慢的那个」：1.8s 到点先渲染，没回来的继续跑。
                    // 有快照的热启动可以更短——用户已经看到内容了，700ms 足够覆盖缓存命中的那几路，
                    // 慢的（QQ 日推 2~3s）交给下面的二次刷新补。
                    int waitMs = snap != null ? 700 : 1800;
                    var allJobs = Task.WhenAll(jobs.ToArray());
                    await Task.WhenAny(allJobs, Task.Delay(waitMs)).ConfigureAwait(true);
                    // 还有没回来的（联通性差的平台日推常要 2~4s）：等它们全部结束后静默再刷一次。
                    // 否则首屏那几个格子会一直停在快照旧数据上，直到用户手动刷新。
                    if (!allJobs.IsCompleted)
                    {
                        allJobs.ContinueWith(delegate(Task done)
                        {
                            int jobsDoneTick = Environment.TickCount;
                            try
                            {
                                BeginInvoke(new Action(delegate
                                {
                                    if (IsDisposed || gen != _homeLoadGen) return;
                                    // 慢请求完成后只做一次“缓存落地刷新”，不能再发起一轮网络请求；
                                    // 否则每个平台 10s 超时都会触发新的 LoadHome，形成重复请求/封面取消风暴。
                                    // 若 UI 线程恢复时已经在请求完成后合并并渲染，就无需再重复刷封面。
                                    if (_homeRenderGen == gen && _homeRenderTick >= jobsDoneTick) return;
                                    LoadHome(false);
                                }));
                            }
                            catch { }
                        });
                        // 这里**不要**用 TaskScheduler.FromCurrentSynchronizationContext()：
                        // LoadHome 前半段全是 ConfigureAwait(false)，走到这里已经在线程池上，
                        // Current 为 null 会抛「当前的 SynchronizationContext 不能用作 TaskScheduler」，
                        // 表现为首次启动（无 settings）时整页加载失败。回 UI 靠上面的 BeginInvoke 就够了。
                    }
                }
                }
                else
                {
                    // 启动首帧/慢请求完成后的缓存刷新：只读本地缓存，不重复打平台接口。
                    foreach (var s in Src.Searchable)
                    {
                        if (!SrcLogged(s)) continue;
                        List<Playlist> cachedMine = HomeCache.LoadMine(s);
                        if (cachedMine != null && cachedMine.Count > 0)
                        {
                            lock (gate) mineBySrc[s] = cachedMine;
                        }
                        List<Song> cachedDaily = HomeCache.LoadDaily(s);
                        if (cachedDaily != null && cachedDaily.Count > 0)
                        {
                            lock (gate) dailyBySrc[s] = cachedDaily;
                        }
                    }
                    List<Playlist> cachedReco = HomeCache.LoadReco();
                    if (cachedReco != null && cachedReco.Count > 0)
                    {
                        lock (gate) reco.AddRange(cachedReco);
                    }
                }
                if (gen != _homeLoadGen) return;

                // ---------- 2. 合并：本轮拿到用新的，超时/失败的格子用快照旧数据补 ----------
                // 1.8s 到点先渲染时，没回来的任务还在后台往字典里写。读取必须和写入共用一把锁，
                // 否则 Dictionary 并发读写会抛「集合已修改」/ 读到半个桶。
                Dictionary<string, List<Playlist>> mineGot;
                Dictionary<string, List<Song>> dailyGot;
                List<Playlist> recoGot;
                lock (gate)
                {
                    mineGot = new Dictionary<string, List<Playlist>>(mineBySrc);
                    dailyGot = new Dictionary<string, List<Song>>(dailyBySrc);
                    recoGot = new List<Playlist>(reco);
                }

                var all = new List<Playlist>();
                for (int si = 0; si < Src.Searchable.Length; si++)
                {
                    string s = Src.Searchable[si];
                    List<Playlist> got;
                    List<Playlist> pick = null;
                    if (mineGot.TryGetValue(s, out got) && got != null && got.Count > 0) pick = got;
                    else if (snap != null && SrcLogged(s)) pick = snap.GetMine(s);
                    if (pick != null) all.AddRange(pick);
                }

                List<Playlist> recoPick = null;
                if (recoGot.Count > 0) recoPick = recoGot;
                else if (snap != null && snap.Reco.Count > 0) recoPick = snap.Reco;
                if (recoPick != null) all.AddRange(recoPick);

                for (int si = 0; si < Src.Searchable.Length; si++)
                {
                    string s = Src.Searchable[si];
                    // QQ / 网易云的日推是登录态私人内容；酷狗榜单 / 汽水车机 feed 免登录也能拉
                    if ((s == Src.QQ || s == Src.NetEase) && !SrcLogged(s)) continue;
                    List<Song> got;
                    List<Song> pick = null;
                    if (dailyGot.TryGetValue(s, out got) && got != null && got.Count > 0) pick = got;
                    else if (snap != null) pick = snap.GetDaily(s);
                    if (pick == null || pick.Count == 0) continue;
                    if (s == Src.NetEase)
                    {
                        DailySongs.Clear();
                        DailySongs.AddRange(pick);
                        LoadCovers(DailySongs);
                        if (LyricWarm != null) LyricWarm.WarmFront(DailySongs, 24);
                    }
                    else
                    {
                        all.Add(new Playlist
                        {
                            Source = s,
                            Id = "daily-" + s,
                            Name = Theme.SourceLabel(s) + "每日推荐",
                            Kind = "dailypl",
                            TrackCount = pick.Count,
                            Sub = "每日推荐",
                            Preloaded = new List<Song>(pick)
                        });
                        LoadCovers(pick);
                    }
                    Log.Info(s + " 每日推荐 " + pick.Count + " 首");
                }

                // 一个平台都没登录时，拿网易云的热门推荐兜底，免得主页空得只剩一句「去登录」
                if (all.Count == 0 && ne != null && !neLogged)
                {
                    try
                    {
                        var rec = await ne.GetRecommendedPlaylistsAsync(12, CancellationToken.None);
                        if (rec != null) all.AddRange(rec);
                    }
                    catch (Exception ex) { Log.Warn("推荐歌单加载失败：" + ex.Message); }
                }

                // ---------- 3. 存快照（下次热启动用）+ 后台预取首页歌单曲目（点开 500ms 内出数）----------
                try
                {
                    var preview = new List<Playlist>();
                    for (int i = 0; i < all.Count; i++) if (all[i] != null && all[i].Kind == "fav") preview.Add(all[i]);
                    for (int i = 0; i < all.Count; i++) if (all[i] != null && all[i].Kind == "mine") preview.Add(all[i]);
                    for (int i = 0; i < all.Count; i++) if (all[i] != null && (all[i].Kind == "daily" || all[i].Kind == "dailypl" || all[i].Kind == "search")) preview.Add(all[i]);

                    var snapNow = new HomeSnapshot();
                    snapNow.At = HomeCache.Now();
                    snapNow.Cards = preview;
                    // 本轮没拿到日推（超时/接口抽风）时别把快照里的好数据覆盖成空，
                    // 否则热启动会「有快照但日推 0 首」，下一轮更拿不回来。
                    if (DailySongs.Count > 0) snapNow.Daily = new List<Song>(DailySongs);
                    else if (snap != null && SrcLogged(Src.NetEase) && snap.Daily.Count > 0) snapNow.Daily = new List<Song>(snap.Daily);
                    else snapNow.Daily = new List<Song>();
                    snapNow.Reco = recoPick != null ? new List<Playlist>(recoPick) : new List<Playlist>();
                    for (int si = 0; si < Src.Searchable.Length; si++)
                    {
                        string s = Src.Searchable[si];
                        List<Playlist> m;
                        if (mineGot.TryGetValue(s, out m) && m != null && m.Count > 0) snapNow.Mine[s] = m;
                        else if (snap != null && snap.GetMine(s) != null) snapNow.Mine[s] = snap.GetMine(s);
                        List<Song> d;
                        if (dailyGot.TryGetValue(s, out d) && d != null && d.Count > 0) snapNow.Dailies[s] = d;
                        else if (snap != null && snap.GetDaily(s) != null) snapNow.Dailies[s] = snap.GetDaily(s);
                    }
                    // JSON 序列化/写盘和歌单曲目缓存扫描都放到后台：
                    // 数据已经在内存里，不能让缓存落盘拖住主页首次绘制。
                    var snapToSave = snapNow;
                    var previewToPrefetch = preview;
                    var aggForPrefetch = Agg;
                    Task.Run(delegate
                    {
                        try { HomeCache.SaveSnapshot(snapToSave); }
                        catch (Exception exSave) { Log.Warn("主页快照后台保存失败：" + exSave.Message); }
                        try { HomeData.PrefetchTracks(previewToPrefetch, 4, aggForPrefetch); }
                        catch (Exception exPrefetch) { Log.Warn("首页曲目预取失败：" + exPrefetch.Message); }
                    });
                }
                catch (Exception exCache) { Log.Warn("主页快照保存失败：" + exCache.Message); }

                // 多轮 LoadHome 会并发跑（启动、登录后、刷新各触发一次），
                // 之前只在开头 Clear，后来那轮 awaited 回来再 Add 就叠加上去了
                // （实测日志 主页歌单 54 → 80 → 107 个）。写入前再清一次，并只让最新一代落地。
                if (gen != _homeLoadGen) return;

                // 快照已渲染过、网络/缓存合并后的内容签名也没变时，不要清空重建歌单/封面，
                // 否则会出现封面下载被取消、主页闪一下、用户正在点的位置被重置。
                string homeSignature = BuildHomeSignature(all, DailySongs);
                if (string.Equals(homeSignature, _lastHomeSignature, StringComparison.Ordinal))
                {
                    _homeRenderGen = gen;
                    _homeRenderTick = Environment.TickCount;
                    Log.Info("主页内容无变化，跳过重复重建（" + HomeCards.Count + " 个歌单）");
                    return;
                }
                _lastHomeSignature = homeSignature;

                HomeCards.Clear();
                Shelf.Clear();
                // 3D 环只放用户自己的歌单（收藏 + 创建 = Kind mine/fav，外加「我喜欢」）。
                // 每日推荐（daily）、推荐歌单（search）不进环，它们走下面的「推荐歌单」区。
                foreach (var pl in all) if (pl.Kind == "fav") HomeCards.Add(pl);
                foreach (var pl in all) if (pl.Kind == "mine") HomeCards.Add(pl);
                // daily / search 也要留在 HomeCards 里 —— 下面的「推荐歌单」区块从它取数据
                foreach (var pl in all) if (pl.Kind == "daily" || pl.Kind == "dailypl" || pl.Kind == "search") HomeCards.Add(pl);
                foreach (var pl in HomeCards) Shelf.Add(pl);
                _homeRenderGen = gen;
                _homeRenderTick = Environment.TickCount;
                Log.Info("主页歌单 " + HomeCards.Count + " 个，每日推荐歌曲 " + DailySongs.Count + " 首（本轮渲染 "
                    + (Environment.TickCount - loadStartTick) + "ms）");
                // 传快照：封面加载是 await 循环，期间别的平台可能还在往 HomeCards 里加，
                // 直接传 HomeCards 会「集合已修改」把 UI 线程打炸。
                LoadPlaylistCovers(HomeCards.ToArray());
                // 首页那两块与现在播放的歌，封面要单独补一下：LoadCovers 只覆盖 HomeCards/DailySongs，
                // 「继续播放」卡和底部胶囊用的是 Now/Queue 里的 Song 实例，之前一直是 ♪ 占位就是这个原因
                try
                {
                    var need = new List<Song>();
                    if (Now != null && Now.CoverImage == null) need.Add(Now);
                    for (int i = 0; i < Queue.Count; i++)
                    {
                        var q = Queue[i];
                        if (q != null && q.CoverImage == null && !string.IsNullOrEmpty(q.PicUrl)) need.Add(q);
                    }
                    if (need.Count > 0) LoadCovers(need);
                }
                catch (Exception ex3) { Log.Warn("补封面失败：" + ex3.Message); }
            }
            catch (Exception ex) { Log.Error("加载主页失败", ex); }
        }

        /// <summary>
        /// 当前是否已登录某平台。快照/缓存里的私人内容（我的歌单、日推）只对当前登录态生效，
        /// 否则「登出后还显示上一号的歌单」这种串号问题会很难解释。
        /// </summary>
        private static string BuildHomeSignature(List<Playlist> cards, List<Song> daily)
        {
            var sb = new StringBuilder();
            if (cards != null)
            {
                foreach (Playlist pl in cards)
                {
                    if (pl == null) continue;
                    sb.Append(pl.Source).Append('|').Append(pl.Id).Append('|')
                      .Append(pl.Kind).Append('|').Append(pl.TrackCount).Append(';');
                    // 日推卡的曲目是直接挂在 Preloaded 上的，数量相同但内容换了也要刷新。
                    if (pl.Preloaded != null)
                    {
                        foreach (Song t in pl.Preloaded)
                        {
                            if (t != null) sb.Append(t.Key).Append(',');
                        }
                    }
                    sb.Append('#');
                }
            }
            sb.Append("DAILY:");
            if (daily != null)
            {
                foreach (Song s in daily)
                {
                    if (s != null) sb.Append(s.Key).Append(',');
                }
            }
            return sb.ToString();
        }

        private bool SrcLogged(string src)
        {
            if (string.IsNullOrEmpty(src)) return false;
            if (Agg == null) return false;
            var p = Agg.Get(src);
            if (p == null) return false;
            var a = p.GetAccount();
            return a != null && a.Logged;
        }

        private void EnableCoverLoading(string reason)
        {
            if (_coverLoadGate.Task.IsCompleted) return;
            if (_coverLoadGate.TrySetResult(true))
                Log.Info("封面加载放行：" + reason);
        }

        private async Task WaitCoverLoadGateAsync()
        {
            if (_coverLoadGate.Task.IsCompleted) return;
            int timeoutMs = _coverGateTimeoutMs;
            var timeout = Task.Delay(timeoutMs);
            var first = await Task.WhenAny(_coverLoadGate.Task, timeout).ConfigureAwait(false);
            if (first == timeout && _coverLoadGate.TrySetResult(true))
                Log.Info("封面加载等待 " + timeoutMs + "ms 超时，自动放行");
        }

        public async void LoadPlaylistCovers(Playlist[] list)
        {
            if (list == null) return;
            await WaitCoverLoadGateAsync();
            // 并发下载（原来串行,23 个歌单每个 12s 超时会拖成几分钟,期间卡片全是黑块)
            const int batch = 3;
            for (int i = 0; i < list.Length; i += batch)
            {
                var tasks = new List<Task>();
                for (int k = i; k < list.Length && k < i + batch; k++)
                {
                    var pl = list[k];
                    if (pl == null || string.IsNullOrEmpty(pl.PicUrl) || pl.CoverImage != null) continue;
                    // 命中磁盘缓存时，LoadOnePlaylistCover 会在当前线程同步解码；
                    // 放到线程池，避免 30+ 张封面把主页首帧/切歌点击堵在 UI 线程。
                    tasks.Add(Task.Run(() => LoadOnePlaylistCover(pl)));
                }
                if (tasks.Count > 0) { try { await Task.WhenAll(tasks); } catch { } }
                // 封面下载/解码完成后再请求重绘；不要在 UI 线程同步解码整批缓存图。
                try { if (IsHandleCreated) BeginInvoke((Action)Invalidate); } catch { }
            }
        }

        private async Task LoadOnePlaylistCover(Playlist pl)
        {
            try
            {
                // 用缩略图 URL（180×180）而不是原图：网易云原图动辄 800KB+，
                // 跨境单张要 3-4 秒，几十张并发必然撞 HttpClient 的 14 秒超时。
                string url = CoverUrl(pl.PicUrl);
                // 先看磁盘缓存：二次启动时这里是纯本地读（<5ms），首屏直接满图
                byte[] bytes = CoverStore.TryLoad(url);
                if (bytes == null || bytes.Length == 0)
                {
                    bytes = await Net.General.GetBytesAsync(url, CoverReferer(url), null, CoverMaxBytes).ConfigureAwait(false);
                    if (bytes == null || bytes.Length == 0)
                        bytes = await Net.General.GetBytesAsync(url, CoverReferer(url), null, CoverMaxBytes).ConfigureAwait(false);   // 失败重试一次
                    if (bytes != null && bytes.Length > 0) CoverStore.Save(url, bytes);
                }
                if (bytes != null && bytes.Length > 0) pl.CoverImage = BytesToImage(bytes);
            }
            catch { }
            try { if (IsHandleCreated) BeginInvoke((Action)Invalidate); } catch { }
        }

        public async void LoadCovers(List<Song> list)
        {
            if (list == null) return;
            await WaitCoverLoadGateAsync();
            Song[] snapshot;
            try { snapshot = list.ToArray(); }
            catch { return; }

            var pending = new List<Song>();
            for (int i = 0; i < snapshot.Length; i++)
            {
                var s = snapshot[i];
                if (s != null && s.CoverImage == null && !string.IsNullOrEmpty(s.PicUrl)) pending.Add(s);
            }
            if (pending.Count == 0) return;

            // 下载保留并发，但解码线程降到 2，避免多张高清封面同时缩放时和 UI 绘制抢 GDI+ 锁。
            const int Workers = 2;
            int next = -1;
            var jobs = new List<Task>(Workers);
            for (int w = 0; w < Workers; w++)
            {
                jobs.Add(Task.Run(async delegate
                {
                    while (true)
                    {
                        int i = System.Threading.Interlocked.Increment(ref next);
                        if (i >= pending.Count) return;
                        var s = pending[i];
                        try
                        {
                            string cu = CoverUrl(s.PicUrl);
                            // 先磁盘缓存，命中就不走网络（列表几十首时这是最大的差别）
                            byte[] bytes = CoverStore.TryLoad(cu);
                            if (bytes == null || bytes.Length == 0)
                            {
                                bytes = await Net.General.GetBytesAsync(cu, CoverReferer(cu), null, CoverMaxBytes).ConfigureAwait(false);
                                if (bytes != null && bytes.Length > 0) CoverStore.Save(cu, bytes);
                            }
                            if (bytes != null && bytes.Length > 0) s.CoverImage = BytesToImage(bytes);
                        }
                        catch { }
                    }
                }));
            }
            try { await Task.WhenAll(jobs).ConfigureAwait(false); }
            catch { }
        }

        /// <summary>封面统一换缩略图：原图动辄几百 KB 到 8 MB，是「启动慢 / 切歌慢 / 接口超时」的头号元凶。</summary>
        private static string CoverUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            if (url.IndexOf("music.126.net", StringComparison.OrdinalIgnoreCase) >= 0 &&
                url.IndexOf('?') < 0)
            {
                return url + "?param=180y180";
            }
            // 抖音 / 汽水图床：~tplv-xxx-image.jpeg 是原图（实测单张 7.2 MB，首页二十多张一起下直接把带宽打满，
            // 连 QQ/酷狗/汽水接口都被拖到 6s 超时，封面自己 10s 也下不完）。
            // 同一模板换成 resize:200:200 只要 ~11 KB（小 600 倍），实测 CDN 直接支持。
            if (url.IndexOf("douyinpic.com", StringComparison.OrdinalIgnoreCase) >= 0 &&
                url.IndexOf('?') < 0)
            {
                int tplv = url.IndexOf("~tplv-", StringComparison.OrdinalIgnoreCase);
                if (tplv > 0)
                {
                    int dash = url.LastIndexOf("-image.", StringComparison.OrdinalIgnoreCase);
                    if (dash > tplv)
                        return url.Substring(0, dash) + "-resize:200:200" + url.Substring(dash + 6);
                }
            }
            return url;
        }

        /// <summary>封面下载上限：缩略图正常只有 10–80KB，超过 2MB 一定是原图/异常，直接放弃别拖垮整批。</summary>
        private const int CoverMaxBytes = 2 * 1024 * 1024;

        /// <summary>按图床域名补防盗链 Referer；部分签名 URL 不带来源会被 CDN 拒（返回空体）。</summary>
        private static string CoverReferer(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (url.IndexOf("music.126.net", StringComparison.OrdinalIgnoreCase) >= 0)
                return "https://music.163.com/";
            if (url.IndexOf("qq.com", StringComparison.OrdinalIgnoreCase) >= 0 ||
                url.IndexOf("gtimg.cn", StringComparison.OrdinalIgnoreCase) >= 0)
                return "https://y.qq.com/";
            if (url.IndexOf("kugou.com", StringComparison.OrdinalIgnoreCase) >= 0)
                return "https://www.kugou.com/";
            if (url.IndexOf("douyinpic.com", StringComparison.OrdinalIgnoreCase) >= 0 ||
                url.IndexOf("douyin.com", StringComparison.OrdinalIgnoreCase) >= 0)
                return "https://music.douyin.com/";
            return null;
        }

        public static Image BytesToImage(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 8) return null;
            try
            {
                using (var ms = new System.IO.MemoryStream(bytes))
                using (var src = Image.FromStream(ms, false, false))
                {
                    // GDI+ 是延迟解码的，MemoryStream 一关图像就废了（重绘时抛
                    // 「GDI+ 中发生一般性错误」），必须当场复制成独立位图。
                    // 统一成 32bppArgb + 96DPI：网络缩略图 DPI 有 72/240/300 等，
                    // 不统一时后续浮点条带采样会错位（封面只剩左上角/发黑）。
                    Bitmap bmp = new Bitmap(src.Width, src.Height,
                        System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    bmp.SetResolution(96f, 96f);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.DrawImage(src, 0, 0, src.Width, src.Height);
                    }

                    // 大图降采样到 640：3000px 原图解码后约 36MB，在 3.9GB 内存的机器上
                    // 会拖垮封面缩放/透视绘制，甚至让 GDI+ 静默产出黑块。播放页显示约 252px，
                    // 640 已足够清晰（约 2.5x）。
                    const int maxSide = 640;
                    if (bmp.Width > maxSide || bmp.Height > maxSide)
                    {
                        float scale = Math.Min((float)maxSide / bmp.Width, (float)maxSide / bmp.Height);
                        int nw = Math.Max(1, (int)Math.Round(bmp.Width * scale));
                        int nh = Math.Max(1, (int)Math.Round(bmp.Height * scale));
                        Bitmap small = new Bitmap(nw, nh,
                            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        small.SetResolution(96f, 96f);
                        using (Graphics g2 = Graphics.FromImage(small))
                        {
                            g2.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g2.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                            g2.DrawImage(bmp, 0, 0, nw, nh);
                        }
                        bmp.Dispose();
                        bmp = small;
                    }
                    return bmp;
                }
            }
            catch { return null; }
        }

        // ================= 歌单 =================

        public async void OpenShelfPlaylist(Playlist pl)
        {
            if (pl == null) return;
            EnableCoverLoading("打开歌单");
            OpenPlaylist = pl;
            TracksTitle = pl.Name;
            Tracks.Clear();
            ScrollTracks = 0;
            View = ViewMode.Tracks;
            TracksIndex = -1;
            Loading = true;
            LoadText = "正在加载《" + pl.Name + "》…";
            if (pl.Preloaded != null)
            {
                Tracks.AddRange(pl.Preloaded);
                LoadCovers(Tracks);
                Loading = false;
                PrefetchPlaylistHead(Tracks);
                if (LyricWarm != null) LyricWarm.WarmFront(Tracks, 36);
                return;
            }
            // 上次打开过这个歌单 → 先把磁盘缓存贴上来，界面立刻有内容，网络结果回来再覆盖。
            // 之前只有首页预加载过的歌单才秒开，点别的歌单要干等网络（用户说的「不秒读」）。
            var cachedTracks = MVPlayerNative.Core.HomeCache.LoadTracks(pl.Source, pl.Id);
            if (cachedTracks != null && cachedTracks.Count > 0)
            {
                Tracks.AddRange(cachedTracks);
                LoadCovers(Tracks);
                Loading = false;
                Log.Info("歌单缓存命中：" + pl.Name + " " + cachedTracks.Count + " 首（后台刷新中）");
                PrefetchPlaylistHead(Tracks);
                if (LyricWarm != null) LyricWarm.WarmFront(Tracks, 36);
            }
            try
            {
                var p = Agg.Get(pl.Source);
                if (p == null) { Toast("平台未接入"); return; }
                var list = await p.GetTracksAsync(pl, CancellationToken.None);
                Tracks.Clear();
                if (list != null) Tracks.AddRange(list);
                if (Tracks.Count == 0) Toast("歌单为空");
                else if (list != null) MVPlayerNative.Core.HomeCache.SaveTracks(pl.Source, pl.Id, list);
                LoadCovers(Tracks);
                PrefetchPlaylistHead(Tracks);
                if (LyricWarm != null) LyricWarm.WarmFront(Tracks, 36);
            }
            catch (Exception ex)
            {
                Log.Error("加载歌单失败", ex);
                Toast("加载失败：" + ex.Message);
            }
            finally { Loading = false; }
        }

        // ================= 播放 =================

        public void PlayQueueAt(int idx)
        {
            if (idx < 0 || idx >= Queue.Count) return;
            QueueIndex = idx;
            StartPlay(Queue[idx]);
        }

        public void PlayListAt(List<Song> list, int idx, bool replaceQueue, string sourceTitle)
        {
            if (list == null || idx < 0 || idx >= list.Count) return;

            if (replaceQueue)
            {
                Queue.Clear();
                Queue.AddRange(list);
                QueueIndex = idx;
            }
            else
            {
                int exist = -1;
                for (int i = 0; i < Queue.Count; i++)
                    if (Queue[i].Key == list[idx].Key) { exist = i; break; }
                if (exist < 0)
                {
                    Queue.Add(list[idx]);
                    exist = Queue.Count - 1;
                }
                QueueIndex = exist;
            }
            StartPlay(list[idx]);
        }

        // ================= 我喜欢（本地收藏） =================

        public bool IsFavorite(Song s)
        {
            if (s == null || St == null) return false;
            var fav = St.Favorites;
            for (int i = 0; i < fav.Count; i++) if (fav[i].Key == s.Key) return true;
            return false;
        }

        public void ToggleFavorite(Song s)
        {
            if (s == null) { Toast("还没有在播放的歌"); return; }
            var fav = St.Favorites;
            int idx = -1;
            for (int i = 0; i < fav.Count; i++) if (fav[i].Key == s.Key) { idx = i; break; }
            if (idx >= 0) { fav.RemoveAt(idx); Toast("已取消喜欢：" + s.Name); }
            else { fav.Add(s); Toast("已加入我喜欢：" + s.Name); }
            try { LocalRecommender.OnFavoriteChanged(s, idx < 0); } catch { }
            St.SaveThrottled();
        }

        /// <summary>打开「每日推荐」列表（直接喂 DailySongs，不能再切成"上一次打开的曲目页"）。</summary>
        public void OpenDailySongs()
        {
            if (DailySongs.Count == 0) { Toast("每日推荐还没加载出来"); return; }
            var pl = new Playlist();
            pl.Source = Src.NetEase;
            pl.Id = "local-daily";
            pl.Name = "每日推荐";
            pl.Kind = "daily";
            pl.Sub = "每日推荐";
            pl.TrackCount = DailySongs.Count;
            pl.Preloaded = new List<Song>(DailySongs);
            OpenShelfPlaylist(pl);
        }

        /// <summary>打开「我喜欢」列表（列表本身挂在 Playlist.Preloaded 上，不依赖任何平台）。</summary>
        public void OpenFavorites()
        {
            var pl = new Playlist();
            pl.Source = Src.NetEase;
            pl.Id = "local-fav";
            pl.Name = "我喜欢";
            pl.Kind = "fav";
            pl.Sub = "本地收藏";
            pl.TrackCount = St.Favorites.Count;
            pl.Preloaded = new List<Song>(St.Favorites);
            Log.Info("打开我喜欢：共 " + pl.Preloaded.Count + " 首");
            OpenShelfPlaylist(pl);
        }

        // ================= 本地音乐（本机文件，不依赖平台/网络） =================

        private static readonly string[] LocalAudioExts =
            { ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".wma", ".ape", ".opus", ".aiff", ".aif" };

        private static bool IsLocalAudioFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext;
            try { ext = System.IO.Path.GetExtension(path); }
            catch { return false; }
            if (string.IsNullOrEmpty(ext)) return false;
            for (int i = 0; i < LocalAudioExts.Length; i++)
                if (string.Equals(ext, LocalAudioExts[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>把选中的音频文件加入本地音乐库（按绝对路径去重，不移动/删除原文件）。</summary>
        public void ImportLocalFiles(string[] files)
        {
            if (files == null || files.Length == 0) return;
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in St.LocalSongs)
                if (!string.IsNullOrEmpty(s.Id)) existing.Add(s.Id);

            int added = 0, skipped = 0, bad = 0;
            foreach (var f in files)
            {
                if (string.IsNullOrEmpty(f) || !IsLocalAudioFile(f)) continue;
                string full;
                try { full = System.IO.Path.GetFullPath(f); }
                catch { bad++; continue; }
                if (existing.Contains(full)) { skipped++; continue; }
                var song = BuildLocalSong(full);
                if (song == null) { bad++; continue; }
                St.LocalSongs.Add(song);
                existing.Add(full);
                added++;
            }

            if (added > 0)
            {
                St.Save();
                string msg = "已导入 " + added + " 首本地音乐";
                if (skipped > 0) msg += "，跳过重复 " + skipped + " 首";
                if (bad > 0) msg += "，" + bad + " 个文件无法读取";
                Toast(msg);
                Invalidate();
            }
            else
            {
                Toast(skipped > 0 ? "这些歌曲都已在本地音乐库中" : "没有可导入的音频文件");
            }
        }

        /// <summary>递归扫描文件夹并导入。</summary>
        public void ImportLocalFolder()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择音乐文件夹（会递归扫描子文件夹）";
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                var files = new List<string>();
                try { EnumerateAudioFiles(dlg.SelectedPath, files); }
                catch (Exception ex)
                {
                    Log.Warn("扫描音乐文件夹失败：" + ex.Message);
                    Toast("扫描失败：" + ex.Message);
                    return;
                }
                if (files.Count == 0) { Toast("该文件夹（含子文件夹）下没有找到音频文件"); return; }
                ImportLocalFiles(files.ToArray());
            }
        }

        /// <summary>选择一个或多个音频文件导入。</summary>
        public void ImportLocalFilesDialog()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择音频文件（可多选）";
                dlg.Multiselect = true;
                dlg.Filter = "音频文件|*.mp3;*.flac;*.wav;*.m4a;*.aac;*.ogg;*.wma;*.ape;*.opus;*.aiff;*.aif|所有文件|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                ImportLocalFiles(dlg.FileNames);
            }
        }

        private static void EnumerateAudioFiles(string dir, List<string> output)
        {
            string[] files = null;
            try { files = System.IO.Directory.GetFiles(dir); }
            catch { /* 无权限/被占用的目录跳过 */ }
            if (files != null)
                foreach (var f in files)
                    if (IsLocalAudioFile(f)) output.Add(f);

            string[] sub = null;
            try { sub = System.IO.Directory.GetDirectories(dir); }
            catch { return; }
            foreach (var d in sub) EnumerateAudioFiles(d, output);
        }

        private static Song BuildLocalSong(string path)
        {
            try
            {
                string file = System.IO.Path.GetFileNameWithoutExtension(path);
                string name = file;
                string artist = "";
                int dash = file.IndexOf(" - ", StringComparison.Ordinal);
                if (dash > 0)
                {
                    artist = file.Substring(0, dash).Trim();
                    name = file.Substring(dash + 3).Trim();
                }
                if (string.IsNullOrEmpty(name)) name = file;

                var s = new Song();
                s.Source = Src.Local;
                s.Id = path;
                s.Name = name;
                if (!string.IsNullOrEmpty(artist)) s.Artists.Add(artist);
                return s;
            }
            catch { return null; }
        }

        /// <summary>打开本地音乐歌单（Preloaded 直出，不请求任何平台）。</summary>
        public void OpenLocalPlaylist()
        {
            var pl = new Playlist();
            pl.Source = Src.Local;
            pl.Id = "local-library";
            pl.Name = "本地音乐";
            pl.Kind = "fav";
            pl.Sub = "本机文件 · " + St.LocalSongs.Count + " 首";
            pl.TrackCount = St.LocalSongs.Count;
            pl.Preloaded = new List<Song>(St.LocalSongs);
            Log.Info("打开本地音乐：共 " + pl.Preloaded.Count + " 首");
            OpenShelfPlaylist(pl);
        }

        public void ClearLocalLibrary()
        {
            if (St.LocalSongs.Count == 0) { Toast("本地音乐库已经是空的"); return; }
            var r = MessageBox.Show(this,
                "确定清空已导入的本地音乐列表吗？\n（只会移除列表记录，不会删除磁盘上的音频文件）",
                "清空本地音乐", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (r != DialogResult.OK) return;
            St.LocalSongs.Clear();
            St.Save();
            Toast("已清空本地音乐列表（文件仍保留在原位置）");
            Invalidate();
        }

        public void Enqueue(List<Song> list)
        {
            if (list == null) return;
            int n = 0;
            foreach (var s in list)
            {
                bool dup = false;
                for (int i = 0; i < Queue.Count; i++) if (Queue[i].Key == s.Key) { dup = true; break; }
                if (!dup) { Queue.Add(s); n++; }
            }
            if (n > 0) Toast("已加入队列 " + n + " 首");
            if (n > 0 && LyricWarm != null) LyricWarm.WarmBack(list);
        }

        public void StartPlay(Song s)
        {
            StartPlay(s, 0);
        }

        public async void StartPlay(Song s, double startAt)
        {
            if (s == null) return;

            // 双击/重复点击同一首时，第二次会取消第一次的解析并从头再来；
            // 加载中 1.5s 内的重复请求直接忽略。
            int startTick = Environment.TickCount;
            if (!string.IsNullOrEmpty(s.Key)
                && s.Key == _lastStartKey
                && Loading
                && startTick - _lastStartTick < 1500)
            {
                Log.Info("忽略重复播放请求：" + s.Name);
                return;
            }
            _lastStartKey = s.Key;
            _lastStartTick = startTick;

            bool oneShotLower = _retryLowerQuality &&
                string.Equals(_retryLowerQualityKey, s.Key, StringComparison.Ordinal);
            if (oneShotLower) { _retryLowerQuality = false; _retryLowerQualityKey = ""; }
            bool lowerRetry = oneShotLower ||
                (s.Source != Src.Local && !string.IsNullOrEmpty(s.Key) && _lowerQualitySongs.Contains(s.Key));

            int seq = ++_playSeq;
            if (_playCts != null) { try { _playCts.Cancel(); } catch { } }
            // 切到别的歌才取消旧预取；若正在解析的就是当前这首，保留任务并在下面等待。
            if (Prefetch != null) { try { Prefetch.CancelExcept(s.Key); } catch { } }
            _playCts = new CancellationTokenSource();
            var ct = _playCts.Token;

            Now = s;
            // 音质偏好下发给插件：auto 优先最高档，拉不到由插件自动降级；
            // 若最高档解码/播放失败，失败重试会自动把这一首降到较高档重取。
            string wantLevel = St.Quality;
            if (lowerRetry)
            {
                wantLevel = St.Quality == "standard" ? "standard" : (St.Quality == "higher" ? "standard" : "higher");
                Log.Warn("上一档音源解码/播放失败，降级重取：" + s.Name + " → " + wantLevel);
            }
            s.WantedLevel = wantLevel;
            View = ViewMode.Now;

            // 预取命中最先结算：先把播放地址搬过来，同时拿到预取 entry 里的歌词（内存命中 0ms）。
            ResolveOutcome ro = null;
            PrefetchEntry hit = null;
            PrefetchEntry lyricHit = null;
            if (s.Source != Src.Local && !lowerRetry && Prefetch != null && Prefetch.TryGetFor(s, out hit))
            {
                lyricHit = hit;
                if (hit.HasStream)
                {
                    StreamResolver.ApplyTo(s, hit.Outcome.Song);
                    Log.Info("预取命中：" + s.Name + " [" + hit.Outcome.Platform + "]");
                }
                else if (hit.Outcome != null && !hit.Outcome.Cancelled)
                {
                    ro = hit.Outcome;
                }
            }

            Loading = true;
            LoadText = "正在获取播放地址…";
            _fade = 0;
            _fadeTarget = 1;

            if (s.CoverImage == null && !string.IsNullOrEmpty(s.PicUrl))
            {
                LoadOneCover(s);
            }

            // 本机文件：直接交给音频引擎打开，绕过平台解析 / 在线歌词 / 预取。
            if (s.Source == Src.Local)
            {
                string localPath = s.Id;
                if (string.IsNullOrEmpty(localPath) || !System.IO.File.Exists(localPath))
                {
                    HandleLocalUnavailable(s, "文件不存在或已被移动");
                    return;
                }

                Log.Info("开始播放本地文件 " + localPath);
                if (s.Key != _playedLastKey) { _playedLastKey = s.Key; _playedCount++; }

                string playLocal = localPath;
                bool aiLocal = false;
                if (St.AiEnhance && AiService != null)
                {
                    string aiCachedLocal = AiService.TryGetCachedPath(s);
                    if (!string.IsNullOrEmpty(aiCachedLocal)) { playLocal = aiCachedLocal; aiLocal = true; }
                }
                string fileUri;
                try { fileUri = new Uri(playLocal).AbsoluteUri; }
                catch { fileUri = playLocal; }

                LoadText = aiLocal ? "正在播放 AI 重制…" : "正在播放本地文件…";
                Engine.SetRealtimeVolume(0);
                if (Engine != null) Engine.SyncPostEnhance(!aiLocal && St.AudioEnhance && AudioEnhancer.ShouldEnhanceSong(s));
                SetPendingSeek(startAt);
                try
                {
                    Engine.Open(fileUri, true, startAt);
                }
                catch (Exception openEx)
                {
                    Log.Warn("本地文件打开失败：" + localPath + " · " + openEx.Message);
                    HandleLocalUnavailable(s, "格式不支持或解码失败");
                    return;
                }
                _fade = 0;
                LyricLines.Clear();
                LyricIndex = -1;
                LyricScroll = 0;
                LyricTarget = 0;
                LyricStatus = "本地音乐";
                try { LocalRecommender.OnStarted(s); } catch { }
                if (St.AiEnhance && AiService != null && !aiLocal)
                {
                    try { AiService.QueueSong(s); } catch { }
                }
                return;
            }

            var plat = Agg.Get(s.Source);
            if (plat == null)
            {
                Loading = false;
                LyricLines.Clear();
                LyricIndex = -1;
                LyricScroll = 0;
                LyricTarget = 0;
                LyricStatus = "";
                Toast("平台 " + s.Source + " 未接入");
                return;
            }

            Log.Info("开始播放 [" + s.Source + "] " + s.Name + " - " + s.ArtistText);
            // 换歌计数（同一首重复调用不重复加）
            if (s.Key != _playedLastKey) { _playedLastKey = s.Key; _playedCount++; }

            // 零等待歌词：预取内存 → 歌曲内存 → 持久缓存（内存字典/磁盘）任一命中都同步应用，
            // 不等播放地址解析/音频缓冲，也不等歌词接口；后面第一个 await 之前界面与插件已经有词。
            bool lyricReady = false;
            string fastText = null;
            string fastOrigin = "";
            if (lyricHit != null && lyricHit.HasLyric)
            {
                fastText = lyricHit.Lyric;
                fastOrigin = "预取内存";
            }
            else if (!string.IsNullOrEmpty(s.LyricText))
            {
                fastText = s.LyricText;
                fastOrigin = "歌曲内存";
            }
            else
            {
                string cachedLyric;
                if (LyricStore.TryGet(s.Key, out cachedLyric) && !string.IsNullOrEmpty(cachedLyric))
                {
                    fastText = cachedLyric;
                    fastOrigin = "持久缓存";
                }
            }
            if (!string.IsNullOrEmpty(fastText))
            {
                ++_lyricSeq;
                _lyricEmptyHint = "";
                lyricReady = ApplyLyricTextNow(s, fastText, startAt > 0 ? startAt : 0, fastOrigin, 0);
            }
            if (!lyricReady)
            {
                LyricLines.Clear();
                LyricIndex = -1;
                LyricScroll = 0;
                LyricTarget = 0;
                LyricStatus = "正在加载歌词…";
            }
            // 队列歌词预热重排：当前曲 → 后 6 首 → 前 2 首 → 整队列入缓存（已缓存的自动跳过）
            if (LyricWarm != null && Queue.Count > 0)
            {
                int qi = QueueIndex;
                if (qi < 0 || qi >= Queue.Count || Queue[qi] == null || Queue[qi].Key != s.Key) qi = FindQueueIndex(s);
                if (qi >= 0) LyricWarm.ResetQueue(Queue, qi, 6, 2);
            }

            // AI 重制缓存命中时直接播本地 FLAC，不再等待平台解析/预取（已有缓存 = 零网络等待）。
            bool aiPlayed = false;
            string aiCached = null;
            if (St.AiEnhance && AiService != null && !lowerRetry)
            {
                aiCached = AiService.TryGetCachedPath(s);
                if (!string.IsNullOrEmpty(aiCached))
                {
                    if (OpenAiCachedFile(s, aiCached, startAt))
                    {
                        aiPlayed = true;
                        Log.Info("AI 重制缓存命中（跳过解析）：" + s.Name + " → " + aiCached);
                    }
                    else aiCached = null;
                }
            }

            if (!aiPlayed)
            {
                // 预取还在跑：等同一个解析任务，而不是取消后重新请求。
                System.Threading.Tasks.Task<PrefetchEntry> pendingTask = null;
                if (string.IsNullOrEmpty(s.StreamUrl) && ro == null && !lowerRetry
                    && Prefetch != null && Prefetch.TryGetPending(s, out pendingTask))
                {
                    int pendingStart = Environment.TickCount;
                    PrefetchEntry pendingEntry = null;
                    try { pendingEntry = await pendingTask; }
                    catch (Exception ex) { Log.Warn("等待预取解析异常：" + ex.Message); }
                    if (seq != _playSeq || ct.IsCancellationRequested) return;
                    if (pendingEntry != null)
                    {
                        ro = pendingEntry.Outcome;
                        if (pendingEntry.Outcome == null || !pendingEntry.Outcome.Cancelled) lyricHit = pendingEntry;
                    }
                    // 被取消的预取结果不能直接复用，否则下面会被当成"正在解析"跳过重试
                    if (ro != null && ro.Cancelled) ro = null;
                    Log.Info("等待进行中的预取解析 " + (Environment.TickCount - pendingStart) + "ms：" + s.Name);
                }

                if (string.IsNullOrEmpty(s.StreamUrl) && ro == null)
                {
                    int resolveStart = Environment.TickCount;
                    try { ro = await Resolver.ResolveSongAsync(s, ct); }
                    catch (Exception ex) { Log.Warn("解析播放地址异常：" + ex.Message); }
                    Log.Info("播放地址解析耗时 " + (Environment.TickCount - resolveStart) + "ms：" + s.Name);
                    if (seq != _playSeq || ct.IsCancellationRequested) return;
                }

                // 失败/取消统一在这里收口：无论是刚解析的还是预取缓存里的失败结论都要走，
                // 否则会拿着空 StreamUrl 去 Open 一个空代理地址，失败提示和自动跳歌全被吞掉。
                if (string.IsNullOrEmpty(s.StreamUrl))
                {
                    if (ro == null || ro.Cancelled)
                    {
                        Loading = false;
                        LoadText = "";
                        return;
                    }
                    if (!ro.Ok)
                    {
                        Loading = false;
                        LoadText = "无法播放";
                        LyricStatus = "";   // 别让歌词区永远停在「正在加载歌词…」
                        Log.Warn("取不到播放地址：" + s.Name + " · " + ro.Text);
                        Toast(ro.Text);     // 四档文案（VIP / 平台不可用 / 网络超时 / 全部来源失败）已在内
                        Engine.Close();

                        // 同一首歌连续两次取不到就自动跳下一首可播的，
                        // 否则会卡在这首歌上无限重试（每两秒一次，CPU 直接爆）。
                        string fk = s.Key;
                        if (fk == _failKey) _failCount++;
                        else { _failKey = fk; _failCount = 1; }
                        if (_failCount >= 2)
                        {
                            _failCount = 0; _failKey = null;
                            BeginInvoke((MethodInvoker)delegate { Next(); });
                        }
                        return;
                    }
                    if (ro.Song != null && !ReferenceEquals(ro.Song, s)) StreamResolver.ApplyTo(s, ro.Song);
                    if (string.IsNullOrEmpty(s.StreamUrl))
                    {
                        Loading = false;
                        LoadText = "无法播放";
                        LyricStatus = "";
                        Log.Warn("解析结果没有可用地址：" + s.Name);
                        Toast("取不到可播放的地址");
                        return;
                    }
                }

                aiCached = null;
                if (St.AiEnhance && AiService != null)
                    aiCached = AiService.TryGetCachedPath(s);

                if (!string.IsNullOrEmpty(aiCached))
                {
                    if (OpenAiCachedFile(s, aiCached, startAt))
                    {
                        aiPlayed = true;
                        Log.Info("AI 重制缓存播放：" + s.Name + " → " + aiCached);
                    }
                    else aiCached = null;
                }

                if (!aiPlayed)
                {
                    Log.Info("播放地址 " + s.StreamUrl + "  (referer=" + s.Referer + ")");

                    string local = Proxy.Register(s.StreamUrl, s.Referer, s.Cookie);
                    LoadText = "正在缓冲…";
                    // 只在「换了一首歌」时清零重试计数；同一首歌被自动重试时保留，否则会无限重试。
                    if (!string.Equals(_retrySongId, s.Id, StringComparison.Ordinal)) { _playRetries = 0; _retrySongId = s.Id; }
                    Engine.SetRealtimeVolume(0);
                    if (Engine != null) Engine.SyncPostEnhance(St.AudioEnhance && AudioEnhancer.ShouldEnhanceSong(s));
                    SetPendingSeek(startAt);
                    Engine.Open(local, true, startAt);
                }
            }
            if (s.Source == Src.Qishui && s.Quality == "试听")
            {
                Log.Info("汽水会员曲试听：" + s.Name + "（当前账号非会员，播放试听片段）");
                Toast("《" + s.Name + "》是汽水会员曲，当前账号为非会员，仅播放试听片段");
            }
            _fade = 0;
            try { LocalRecommender.OnStarted(s); } catch { }
            // 无限模式：每次成功开播后保证尾部有足够待播（幂等，充足时立即返回）
            try
            {
                if (LocalRecommender.InfiniteEnabled && St.Mode != PlayMode.Single)
                    EnsureInfiniteBuffer();
            }
            catch { }

            // 歌词并行：命中内存/持久缓存时上面已经 0ms 应用；未命中才进入共享取词中枢（与预热去重）
            if (!lyricReady) LoadLyricSmart(s, ct, lyricHit);
            // 下一首预取：不延迟，开播立刻在后台起跑（连切下一首也已经在缓存里）
            PrefetchNextTrack();
            // AI 重制实验：不阻塞当前播放；先排队正在播放的这首（底部控制栏据此显示「AI 正在修复音质」），
            // 再预热下一首；命中缓存/无损源会直接跳过。
            if (St.AiEnhance && AiService != null)
            {
                try
                {
                    if (!aiPlayed) AiService.QueueSong(s);
                    int aiNext = FindPlayable(QueueIndex + 1, 1);
                    if (aiNext >= 0 && aiNext < Queue.Count) AiService.QueueSong(Queue[aiNext]);
                }
                catch (Exception exAi) { Log.Warn("AI 重制排队失败：" + exAi.Message); }
            }
        }

        private bool OpenAiCachedFile(Song s, string cachedPath, double startAt)
        {
            try
            {
                string aiUri = new Uri(cachedPath).AbsoluteUri;
                LoadText = "正在播放 AI 重制…";
                if (!string.Equals(_retrySongId, s.Id, StringComparison.Ordinal)) { _playRetries = 0; _retrySongId = s.Id; }
                Engine.SetRealtimeVolume(0);
                if (Engine != null) Engine.SyncPostEnhance(false);
                SetPendingSeek(startAt);
                Engine.Open(aiUri, true, startAt);
                return true;
            }
            catch (Exception exAi)
            {
                Log.Warn("AI 重制缓存打开失败，回退在线流：" + PlayFailText.Short(exAi));
                try { Engine.Close(); } catch { }
                if (AiService != null) AiService.DiscardCache(s);
                return false;
            }
        }

        private void OnAiEnhanceCompleted(Song song, string path)
        {
            SafeInvoke(delegate
            {
                string nm = song == null ? "" : song.Name;
                if (!string.IsNullOrEmpty(nm)) Toast("AI 重制已完成：" + nm + "（下次播放自动启用）");
                Invalidate();
            });
        }

        private void OnAiEnhanceFailed(Song song, string reason)
        {
            SafeInvoke(delegate
            {
                string nm = song == null ? "" : song.Name;
                Log.Warn("AI 重制提示：" + nm + " · " + reason);
                string r = reason ?? "未知错误";
                if (r.Length > 64) r = r.Substring(0, 64);
                Toast("AI 重制失败：" + r);
                Invalidate();
            });
        }

        /// <summary>把队列里接下来最多 5 首可播的歌交给预取器（实际解析前 4 首地址 + 后台歌词）。</summary>
        private void PrefetchNextTrack()
        {
            if (Prefetch == null || Queue.Count == 0) return;
            var list = new List<Song>();
            int i = FindPlayable(QueueIndex + 1, 1);
            for (int k = 0; k < 5 && i >= 0 && i < Queue.Count; k++)
            {
                list.Add(Queue[i]);
                i = FindPlayable(i + 1, 1);
            }
            // 立刻预取接下来 4 首地址，连按多次下一首也秒切（每首只有一两个小请求，后台顺序跑）
            if (list.Count > 0) Prefetch.PrefetchNextList(list, 0, 4);
        }

        /// <summary>
        /// 打开歌单后立刻在后台解析前三首地址：用户点歌时通常已经有地址。
        /// 当前正在播放的歌跳过（它已经有地址），其余照常预取，不再因为一首已在播放就整批放弃。
        /// </summary>
        private void PrefetchPlaylistHead(IList<Song> tracks)
        {
            if (Prefetch == null || tracks == null || tracks.Count == 0) return;
            var head = new List<Song>();
            for (int i = 0; i < tracks.Count && head.Count < 3; i++)
            {
                Song s = tracks[i];
                if (s == null) continue;
                if (Now != null && s.Key == Now.Key) continue;
                head.Add(s);
            }
            if (head.Count > 0) Prefetch.PrefetchNextList(head, 0, 3);
        }

        private async Task LoadOneCover(Song s)
        {
            try
            {
                if (s == null) return;
                if (string.IsNullOrEmpty(s.PicUrl)) { Log.Warn("封面地址为空：" + s.Name + " [" + s.Source + "]"); return; }

                // 统一走 180 缩略图并与批量加载共用缓存 key。旧逻辑直接下原图（2-5MB），
                // 图片通道超时容易被掐断，表现为队列/切歌封面一直是音符占位。
                string cu = CoverUrl(s.PicUrl);
                byte[] bytes = CoverStore.TryLoad(cu);
                if (bytes == null || bytes.Length == 0 &&
                    !string.Equals(cu, s.PicUrl, StringComparison.OrdinalIgnoreCase))
                {
                    // 兼容旧版本按原图 URL 落盘的缓存
                    bytes = CoverStore.TryLoad(s.PicUrl);
                }
                if (bytes == null || bytes.Length == 0)
                {
                    string referer = CoverReferer(cu);
                    for (int attempt = 0; attempt < 2 && (bytes == null || bytes.Length == 0); attempt++)
                    {
                        bytes = await Net.General.GetBytesAsync(cu, referer, null, CoverMaxBytes);
                        if (bytes != null && bytes.Length > 0) CoverStore.Save(cu, bytes);
                    }
                }
                if (bytes == null || bytes.Length == 0) { Log.Warn("封面下载为空：" + s.Name + " " + cu); return; }
                var img = BytesToImage(bytes);
                if (img == null)
                {
                    Log.Warn("封面解码失败（webp 之类 GDI+ 不认的格式）：" + s.Name + " " + cu);
                    return;
                }
                s.CoverImage = img;
                // 封面是异步下完的，主循环那会儿已经画过一帧了；不主动重绘的话，
                // 用户会一直看到 ♪ 占位直到下一次交互（之前"封面不渲染"就是这个）
                try
                {
                    if (IsHandleCreated && !IsDisposed)
                        BeginInvoke((MethodInvoker)delegate { Invalidate(); });
                }
                catch { }
            }
            catch (Exception ex) { Log.Warn("封面异常：" + s.Name + " " + ex.Message); }
        }

        private void OnEngineOpened()
        {
            SafeInvoke(delegate
            {
                Loading = false;
                _fade = 0;
                _fadeTarget = 1;
                _skipStreak = 0;   // 成功开播即重置“连续失败自动切歌”计数
            });
        }

        private void OnEngineFailed(Exception ex)
        {
            SafeInvoke(delegate
            {
                Loading = false;
                LoadText = "加载失败";
                string reason = ex != null ? ex.Message : "未知错误";
                // 流偶发断开 / 首包解码失败：重新取一次地址续播；
                // 在线流优先降一档重取，避免最高档（如 FLAC-in-MP4）解码失败后反复撞同一地址。
                if (Now != null && _playRetries < 1)
                {
                    _playRetries++;
                    double resume = Engine.PositionSec;
                    if (Now.Source != Src.Local)
                    {
                        _retryLowerQuality = true;
                        _retryLowerQualityKey = Now.Key;
                        if (!string.IsNullOrEmpty(Now.Key)) _lowerQualitySongs.Add(Now.Key);
                        Now.StreamUrl = "";
                        Now.Referer = "";
                        Now.Cookie = "";
                        Now.Quality = "";
                        Log.Warn("播放中断/解码失败，降级音质重试：" + reason);
                        Toast("音源播放失败，正在降档重试…");
                    }
                    else
                    {
                        Log.Warn("播放中断，自动重试：" + reason);
                        Toast("播放中断，正在重试…");
                    }
                    StartPlay(Now, resume);
                    return;
                }
                _playRetries = 0;
                // 重试也失败：别停在这首死循环，自动跳下一首（连续失败 3 首才停下）
                if (Queue.Count > 1 && _skipStreak < 3)
                {
                    _skipStreak++;
                    Log.Warn("播放失败，自动跳到下一首（连续第 " + _skipStreak + " 次）");
                    Toast("播放失败，已跳到下一首");
                    Next();
                    return;
                }
                _skipStreak = 0;
                Toast("播放失败：" + reason);
                Log.Warn("播放失败：" + reason);
            });
        }

        private void OnEngineEnded()
        {
            SafeInvoke(delegate { OnTrackEnded(); });
        }

        /// <summary>本地文件缺失/打不开时的统一兜底：提示；非单曲循环且队列多于一首时自动跳到下一首。</summary>
        private void HandleLocalUnavailable(Song s, string reason)
        {
            Loading = false;
            LoadText = "";
            LyricStatus = "";
            try { Engine.Close(); } catch { }
            string name = s == null ? "" : s.Name;
            Log.Warn("本地歌曲不可播：" + name + " · " + reason);

            bool canSkip = s != null && St.Mode != PlayMode.Single && Queue.Count > 1;
            if (canSkip)
                Toast("本地文件无法播放（" + reason + "），已跳过：" + name);
            else
                Toast("本地文件无法播放：" + name + "（" + reason + "）");

            if (canSkip)
            {
                // 延迟到本次 StartPlay 返回后再切，避免在 async void 调用栈里同步重入。
                BeginInvoke((MethodInvoker)delegate { Next(); });
            }
        }

        /// <summary>这个平台的这首歌现在能不能播（未登录的 QQ / 酷狗基本都播不了）。</summary>
        private bool LikelyPlayable(Song s)
        {
            if (s == null) return false;
            // 本机文件不经过平台聚合：文件还在就视为可播，缺失则让 FindPlayable 跳过。
            if (s.Source == Src.Local) return System.IO.File.Exists(s.Id);
            var p = Agg.Get(s.Source);
            if (p == null) return false;
            var acc = p.GetAccount();
            if (acc != null && acc.Logged) return true;
            // 未登录：汽水走车机通道随便播；网易云能拿试听；QQ 只有免费档；酷狗直接要登录
            return s.Source == Src.Qishui || s.Source == Src.NetEase || s.Source == Src.QQ;
        }

        /// <summary>从 from 开始按 dir 找下一首「大概能播」的歌，最多看整圈一遍。</summary>
        private int FindPlayable(int from, int dir)
        {
            int n = Queue.Count;
            if (n == 0) return -1;
            for (int i = 0; i < n; i++)
            {
                int idx = ((from + dir * i) % n + n) % n;
                if (LikelyPlayable(Queue[idx])) return idx;
            }
            return from % n;
        }

        /// <summary>从 from 开始向队列末尾找下一首「大概能播」的歌（顺序播放不回头）。</summary>
        private int FindPlayableForward(int from)
        {
            for (int i = Math.Max(0, from); i < Queue.Count; i++)
                if (LikelyPlayable(Queue[i])) return i;
            return -1;
        }

        private void OnTrackEnded()
        {
            if (Queue.Count == 0) return;
            try { LocalRecommender.OnCompleted(Now); } catch { }
            if (St.Mode == PlayMode.Single)
            {
                // 队列里有位置就重新开一遍这首（StartPlay 会重置进度重新取流）；
                // 队列没有对应项时才退回到引擎原地重播，避免先 Play 又被 StartPlay 重开导致两下声音。
                if (QueueIndex >= 0 && QueueIndex < Queue.Count) StartPlay(Queue[QueueIndex]);
                else if (Now != null) { Engine.Position = TimeSpan.Zero; Engine.Play(); }
                return;
            }
            if (St.Mode == PlayMode.Shuffle)
            {
                if (LocalRecommender.InfiniteEnabled)
                {
                    try { EnsureInfiniteBuffer(); } catch { }
                    // 随机模式下旧逻辑只会从 700 多首队列里随机抽，追加到队尾的推荐几乎永远抽不到，
                    // 所以「无限听歌」看起来完全没生效。现在默认交替：一首本地算法推荐 → 一首队列随机。
                    if (_infShuffleAlt)
                    {
                        Song rec = TakeInfiniteNext();
                        if (rec != null)
                        {
                            _infShuffleAlt = false;
                            PlayInfiniteNext(rec);
                            return;
                        }
                    }
                    _infShuffleAlt = true;
                }
                if (Queue.Count == 1) { StartPlay(Queue[0]); return; }
                int r;
                do { r = new Random().Next(Queue.Count); } while (r == QueueIndex && Queue.Count > 1);
                QueueIndex = r;
                StartPlay(Queue[r]);
                return;
            }
            // 无限听歌：当前位置之后待播不足时，按收藏/历史/偏好歌手候选自动补歌，
            // 队列会持续增长，而不是等到最后一首才临时找歌（用户反馈“没生效”的主因）。
            if (LocalRecommender.InfiniteEnabled)
            {
                try { EnsureInfiniteBuffer(); }
                catch (Exception ex) { Log.Warn("无限补歌失败：" + ex.Message); }
            }
            if (St.Mode == PlayMode.Sequential)
            {
                // 顺序播放：按队列往下走，不绕回队首；开了无限听歌时上面已经按时补歌
                int nxtSeq = FindPlayableForward(QueueIndex + 1);
                if (nxtSeq < 0)
                {
                    try { if (Engine.State == PlayState.Playing) Engine.Pause(); } catch { }
                    return;
                }
                QueueIndex = nxtSeq;
                StartPlay(Queue[nxtSeq]);
                return;
            }
            int next = FindPlayable(QueueIndex + 1, 1);
            if (next < 0) next = 0;
            QueueIndex = next;
            StartPlay(Queue[next]);
        }

        private void EnsureInfiniteExtraLoaded()
        {
            if (_infiniteExtraLoaded) return;
            _infiniteExtraLoaded = true;
            try
            {
                var saved = LocalRecommender.LoadCandidatePool();
                if (saved.Count == 0) return;
                var have = new HashSet<string>();
                foreach (var e in _infiniteExtra)
                    if (e != null && !string.IsNullOrEmpty(e.Key)) have.Add(e.Key);
                int loaded = 0;
                foreach (var s in saved)
                {
                    if (_infiniteExtra.Count >= 180) break;
                    if (s == null || string.IsNullOrEmpty(s.Key) || !have.Add(s.Key)) continue;
                    _infiniteExtra.Add(s);
                    loaded++;
                }
                if (loaded > 0) Log.Info("无限候选：从本地候选池恢复 " + loaded + " 首");
            }
            catch (Exception ex) { Log.Warn("无限候选池恢复失败：" + ex.Message); }
        }

        private void SaveInfinitePoolIfDue()
        {
            DateTime now = DateTime.UtcNow;
            if (_infinitePoolSavedAt != DateTime.MinValue && (now - _infinitePoolSavedAt).TotalMinutes < 10.0) return;
            _infinitePoolSavedAt = now;
            try { LocalRecommender.SaveCandidatePool(_infiniteExtra); } catch { }
        }

        /// <summary>把队列里已经被用户拒绝/屏蔽的自动推荐曲清出去（不动当前播放项），
        /// 避免重启后旧算法塞进来的不合口味歌曲还排在前面。</summary>
        private bool PurgeRejectedAutoQueue()
        {
            if (Queue.Count == 0) return false;
            bool changed = false;
            try
            {
                for (int i = Queue.Count - 1; i >= 0; i--)
                {
                    if (i == QueueIndex) continue;
                    Song q = Queue[i];
                    if (q == null) continue;
                    if (!LocalRecommender.IsAutoAdded(q)) continue;
                    if (!LocalRecommender.IsRejected(q)) continue;
                    Queue.RemoveAt(i);
                    if (i < QueueIndex) QueueIndex--;
                    changed = true;
                }
                if (changed)
                {
                    St.Queue.Clear();
                    foreach (var q in Queue) St.Queue.Add(q);
                    St.SaveThrottled();
                    Log.Info("无限听歌：已从队列清理不合口味的自动推荐曲，剩余 " + Queue.Count + " 首");
                }
            }
            catch (Exception ex) { Log.Warn("清理自动推荐队列失败：" + ex.Message); }
            return changed;
        }

        /// <summary>
        /// 无限模式缓冲：保证当前播放位置之后至少有 target 首待播。
        /// 候选来自收藏 / 可信历史 / 按喜欢歌手检索的候选池 / 每日推荐；队列只用来排除已排歌，
        /// 不再参与口味画像（自动追加过的歌会被 MarkAutoAdded 标记并永久排除）。
        /// 第一轮只收可播的；不够再放宽可播限制（播放失败会自动跳下一首），保证队列能增长。
        /// 补不够时异步触发一次「按喜欢歌手搜歌」扩充候选池。
        /// </summary>
        private void EnsureInfiniteBuffer(bool force = false)
        {
            if (!LocalRecommender.InfiniteEnabled) return;
            if (Queue.Count == 0 || QueueIndex < 0) return;
            EnsureInfiniteExtraLoaded();
            if (PurgeRejectedAutoQueue() && Queue.Count == 0) return;
            if (QueueIndex >= Queue.Count) QueueIndex = Queue.Count - 1;
            // 同步补满「下一首推荐」缓冲（随机模式交替插播靠它生效）
            try { FillInfiniteUpNext(6); } catch { }

            const int target = 12;
            int after = Queue.Count - 1 - QueueIndex;
            int need = force ? 10 : target - after;
            if (need <= 0) return;

            // 清理候选池：已经进队列的、被标记为自动推荐/不喜欢的，都不能继续占名额，
            // 否则 180 首池子满后会永久枯竭，或者把旧推荐反复塞回来。
            try
            {
                var liveKeys = new HashSet<string>();
                foreach (var q in Queue)
                    if (q != null && !string.IsNullOrEmpty(q.Key)) liveKeys.Add(q.Key);
                if (Now != null && !string.IsNullOrEmpty(Now.Key)) liveKeys.Add(Now.Key);
                _infiniteExtra.RemoveAll(delegate(Song e)
                {
                    if (e == null || string.IsNullOrEmpty(e.Key)) return true;
                    if (liveKeys.Contains(e.Key)) return true;
                    return LocalRecommender.IsBlockedCandidate(e);
                });
            }
            catch { }

            // 待播不足时优先在后台按口味歌手扩充候选池；否则每日推荐/历史如果刚好凑够 12 首，
            // 发现流程永远不会触发，补进来的歌依旧不合口味。
            if (_infiniteExtra.Count < 60) StartInfiniteDiscovery();

            var existing = new HashSet<string>();
            var softSeen = new HashSet<string>();
            foreach (var q in Queue)
            {
                if (q == null || string.IsNullOrEmpty(q.Key)) continue;
                existing.Add(q.Key);
                string soft = LocalRecommender.SongSoftKey(q);
                if (soft.Length > 0) softSeen.Add(soft);
            }
            if (Now != null && !string.IsNullOrEmpty(Now.Key)) existing.Add(Now.Key);

            // 最近听过的也直接从候选里排除，避免它们占住名额、把真正的新歌挤掉
            var exclude = new HashSet<string>(existing);
            try
            {
                var recent = LocalRecommender.RecentKeys;
                int lim = Math.Min(12, recent.Count);
                for (int i = 0; i < lim; i++)
                    if (!string.IsNullOrEmpty(recent[i])) exclude.Add(recent[i]);
            }
            catch { }

            // 只使用按口味歌手检索到的候选池：每日推荐热歌/杂歌不再兜底，
            // 以前启动早期候选池为空时会把完全不合口味的日推歌直接塞进队列并反复出现。
            var extra = new List<Song>(_infiniteExtra.Count);
            extra.AddRange(_infiniteExtra);

            int want = Math.Max(need * 4, 36);
            List<Song> recs;
            try
            {
                recs = LocalRecommender.Recommend(want, Now, Queue, St.Favorites, extra, exclude);
            }
            catch (Exception ex)
            {
                Log.Warn("无限推荐失败：" + ex.Message);
                return;
            }

            int added = 0;
            var addedSongs = new List<Song>();
            if (recs != null && recs.Count > 0)
            {
                for (int pass = 0; pass < 2 && added < need; pass++)
                {
                    foreach (var cand in recs)
                    {
                        if (added >= need) break;
                        if (cand == null || string.IsNullOrEmpty(cand.Key)) continue;
                        if (Now != null && cand.Key == Now.Key) continue;
                        if (existing.Contains(cand.Key)) continue;
                        if (LocalRecommender.IsBlockedCandidate(cand)) continue;
                        string soft = LocalRecommender.SongSoftKey(cand);
                        if (soft.Length > 0 && softSeen.Contains(soft)) continue;
                        if (pass == 0 && !LikelyPlayable(cand)) continue;

                        Queue.Add(cand);
                        LocalRecommender.MarkAutoAdded(cand);
                        addedSongs.Add(cand);
                        existing.Add(cand.Key);
                        if (soft.Length > 0) softSeen.Add(soft);
                        added++;
                    }
                }
            }

            if (added > 0)
            {
                if (LyricWarm != null) LyricWarm.WarmBack(addedSongs);
                try
                {
                    St.Queue.Clear();
                    foreach (var q in Queue) St.Queue.Add(q);
                    St.SaveThrottled();
                }
                catch { }

                // 队列面板打开时：仅当用户本来就在底部附近才跟随滚到底，
                // 避免用户上翻浏览时被强制拉回。
                try
                {
                    if (Panel == PanelKind.Queue)
                    {
                        int oldCount = Queue.Count - added;
                        int oldMax = Math.Max(0, oldCount - _queueVisibleRows);
                        bool nearBottom = ScrollQueue >= oldMax - 1;
                        if (nearBottom)
                            ScrollQueue = Math.Max(0, Queue.Count - _queueVisibleRows);
                    }
                }
                catch { }
                Log.Info("无限听歌：追加 " + added + " 首，队列共 " + Queue.Count + " 首");
            }
            else
            {
                Log.Info("无限听歌：本轮候选不足以追加新歌（候选池 " + extra.Count + " 首），尝试按偏好歌手扩充");
            }

            // 补得不够（首次使用/候选池只有每日推荐/口味不匹配）时，后台按喜欢的歌手补充候选
            if (added < need) StartInfiniteDiscovery();
        }

        /// <summary>把本地推荐算法的结果预取到「下一首推荐」缓冲：<paramref name="want"/> 首。
        /// 只排除队列里已有的、最近听过的、自动推荐过的、明确不喜欢的歌，保证随机模式插播的都是新推荐。</summary>
        private void FillInfiniteUpNext(int want)
        {
            if (!LocalRecommender.InfiniteEnabled) return;
            if (want <= 0) want = 6;
            EnsureInfiniteExtraLoaded();
            int guard = 0;
            while (_infiniteUpNext.Count < want && guard++ < 2)
            {
                if (_infiniteExtra.Count < 60) StartInfiniteDiscovery();
                var exclude = new HashSet<string>();
                foreach (var q in Queue)
                    if (q != null && !string.IsNullOrEmpty(q.Key)) exclude.Add(q.Key);
                if (Now != null && !string.IsNullOrEmpty(Now.Key)) exclude.Add(Now.Key);
                foreach (var u in _infiniteUpNext)
                    if (u != null && !string.IsNullOrEmpty(u.Key)) exclude.Add(u.Key);
                try
                {
                    var recent = LocalRecommender.RecentKeys;
                    int lim = Math.Min(12, recent.Count);
                    for (int i = 0; i < lim; i++)
                        if (!string.IsNullOrEmpty(recent[i])) exclude.Add(recent[i]);
                }
                catch { }

                var extra = new List<Song>(_infiniteExtra);
                List<Song> recs = null;
                try { recs = LocalRecommender.Recommend(want * 3 + 12, Now, Queue, St.Favorites, extra, exclude); }
                catch (Exception ex) { Log.Warn("无限推荐失败：" + ex.Message); }
                if (recs == null || recs.Count == 0) break;

                var softSeen = new HashSet<string>();
                foreach (var q in Queue)
                {
                    if (q == null) continue;
                    string sk = LocalRecommender.SongSoftKey(q);
                    if (!string.IsNullOrEmpty(sk)) softSeen.Add(sk);
                }
                foreach (var u in _infiniteUpNext)
                {
                    if (u == null) continue;
                    string sk = LocalRecommender.SongSoftKey(u);
                    if (!string.IsNullOrEmpty(sk)) softSeen.Add(sk);
                }
                int added = 0;
                foreach (var cand in recs)
                {
                    if (_infiniteUpNext.Count >= want) break;
                    if (cand == null || string.IsNullOrEmpty(cand.Key)) continue;
                    if (exclude.Contains(cand.Key)) continue;
                    if (LocalRecommender.IsBlockedCandidate(cand)) continue;
                    string soft = LocalRecommender.SongSoftKey(cand);
                    if (soft.Length > 0 && !softSeen.Add(soft)) continue;
                    _infiniteUpNext.Add(cand);
                    exclude.Add(cand.Key);
                    added++;
                }
                Log.Info("无限听歌：预取推荐 " + added + " 首（下一首推荐缓冲 " + _infiniteUpNext.Count + " 首）");
                if (added == 0) break;
            }
        }

        /// <summary>取出一首已经预选好的本地算法推荐曲（缓冲空时现场补一次）。</summary>
        private Song TakeInfiniteNext()
        {
            try
            {
                if (_infiniteUpNext.Count == 0) FillInfiniteUpNext(6);
                if (_infiniteUpNext.Count == 0) return null;
                Song s = _infiniteUpNext[0];
                _infiniteUpNext.RemoveAt(0);
                // 先标记「自动推荐」再补缓冲，避免刚取出的这首在补货时又被 Recommend 原样推回来
                try { LocalRecommender.MarkAutoAdded(s); } catch { }
                try { FillInfiniteUpNext(6); } catch { }
                return s;
            }
            catch { return null; }
        }

        /// <summary>把推荐曲插到当前曲后面立刻播放（Prev 还能回到刚才那首，队列顺序不乱）。</summary>
        private void PlayInfiniteNext(Song rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.Key)) return;
            for (int i = 0; i < Queue.Count; i++)
            {
                if (Queue[i] != null && Queue[i].Key == rec.Key)
                {
                    QueueIndex = i;
                    StartPlay(Queue[i]);
                    return;
                }
            }
            int at = Math.Max(0, Math.Min(QueueIndex + 1, Queue.Count));
            Queue.Insert(at, rec);
            try { LocalRecommender.MarkAutoAdded(rec); } catch { }
            try
            {
                St.Queue.Clear();
                foreach (var q in Queue) St.Queue.Add(q);
                St.SaveThrottled();
            }
            catch { }
            QueueIndex = at;
            Log.Info("无限听歌：插播本地推荐「" + rec.Name + " - " + rec.ArtistText + "」");
            Toast("∞ 无限听歌推荐：" + rec.Name + " - " + rec.ArtistText);
            StartPlay(rec);
        }

        /// <summary>
        /// 无限听歌的后台候选补充：取收藏/播放历史/队列里权重最高的几位歌手，
        /// 在聚合搜索里找他们的歌（只保留歌手匹配的结果），把候选池扩充到真正贴合用户口味的范围。
        /// 结果回到 UI 线程后再次触发补歌；25 秒内不重复发起，避免拖动队列时刷请求。
        /// </summary>
        private async void StartInfiniteDiscovery()
        {
            if (!LocalRecommender.InfiniteEnabled || Agg == null) return;
            if (_infiniteFetching) return;
            if ((DateTime.UtcNow - _infiniteFetchAt).TotalSeconds < 25) return;
            EnsureInfiniteExtraLoaded();

            List<string> artists = null;
            // 取 16 位而不是 10 位：收藏的歌手往往集中在头部，多取几位才能覆盖真正反复听的高播历史艺人
            // （如 TOXICE / sleepyyer / LXSTSDVCE / ITY），否则候选池仍长期偏向少数收藏艺人。
            try { artists = LocalRecommender.TopArtists(St.Favorites, null, 16); }
            catch { }
            if (artists == null || artists.Count == 0) return;

            _infiniteFetching = true;
            _infiniteFetchAt = DateTime.UtcNow;
            int added = 0;
            try
            {
                var tasks = new List<Task<List<Song>>>();
                using (var cts = new CancellationTokenSource(9000))
                {
                    foreach (var artist in artists)
                        tasks.Add(Agg.SearchAsync(Src.All, artist, 8, cts.Token));
                    var results = await Task.WhenAll(tasks);
                    if (IsDisposed) return;

                    var queueKeys = new HashSet<string>();
                    var extraKeys = new HashSet<string>();
                    var softSeen = new HashSet<string>();
                    foreach (var q in Queue)
                    {
                        if (q == null || string.IsNullOrEmpty(q.Key)) continue;
                        queueKeys.Add(q.Key);
                        string qSoft = LocalRecommender.SongSoftKey(q);
                        if (qSoft.Length > 0) softSeen.Add(qSoft);
                    }
                    foreach (var e in _infiniteExtra)
                    {
                        if (e == null || string.IsNullOrEmpty(e.Key)) continue;
                        extraKeys.Add(e.Key);
                        string soft = LocalRecommender.SongSoftKey(e);
                        if (soft.Length > 0) softSeen.Add(soft);
                    }

                    for (int i = 0; i < results.Length && _infiniteExtra.Count < 180; i++)
                    {
                        var list = results[i];
                        if (list == null) continue;
                        string artist = artists[i];
                        foreach (var s in list)
                        {
                            if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                            if (_infiniteExtra.Count >= 180) break;
                            if (!LocalRecommender.MatchesArtist(s, artist)) continue;
                            if (LocalRecommender.IsBlockedCandidate(s)) continue;
                            if (!LikelyPlayable(s)) continue;
                            if (queueKeys.Contains(s.Key) || extraKeys.Contains(s.Key)) continue;
                            string soft = LocalRecommender.SongSoftKey(s);
                            if (soft.Length > 0 && !softSeen.Add(soft)) continue;
                            extraKeys.Add(s.Key);
                            _infiniteExtra.Add(s);
                            added++;
                        }
                    }
                }
                if (added > 0) SaveInfinitePoolIfDue();
                Log.Info("无限发现：偏好歌手「" + string.Join("、", artists.ToArray()) + "」新增候选 "
                    + added + " 首，候选池共 " + _infiniteExtra.Count + " 首");
            }
            catch (Exception ex) { Log.Warn("无限发现失败：" + ex.Message); }
            finally
            {
                _infiniteFetching = false;
                if (!IsDisposed && LocalRecommender.InfiniteEnabled)
                {
                    try { EnsureInfiniteBuffer(); } catch { }
                    Invalidate();
                }
            }
        }

        public void TogglePlay()
        {
            if (Now == null)
            {
                if (Queue.Count > 0) PlayQueueAt(Math.Max(0, QueueIndex));
                return;
            }
            if (Engine.State == PlayState.Playing)
            {
                Engine.Pause();
            }
            else if (Engine.State == PlayState.Paused)
            {
                Engine.Play();
            }
            else
            {
                StartPlay(Now);
            }
        }

        public void Next()
        {
            if (Queue.Count == 0) return;
            try
            {
                // Next() 时可能还没真正开播（DurationSec=0），但自动推荐曲被秒切仍应记负反馈。
                if (Now != null)
                    LocalRecommender.OnSkipped(Now, Engine.PositionSec, Engine.DurationSec);
            }
            catch { }
            int next = FindPlayable(QueueIndex + 1, 1);
            if (next < 0) next = 0;
            PlayQueueAt(next);
        }

        public void Prev()
        {
            if (Queue.Count == 0) return;
            // 切歌键/媒体键统一直接切到上一首：以前播放超过 3 秒时只把进度归零，
            // 用户按上一首看起来像“没反应/没切歌”，这里不再拦截。
            int prev = FindPlayable(QueueIndex - 1, -1);
            if (prev < 0) prev = 0;
            PlayQueueAt(prev);
        }

        public void SetVolume(double v)
        {
            Volume = Math.Max(0, Math.Min(1, v));
            St.Volume = Volume;
            St.SaveThrottled();
            Engine.SetRealtimeVolume(Volume * _fade);
        }

        public void ToggleMode()
        {
            if (St.Mode == PlayMode.List) St.Mode = PlayMode.Single;
            else if (St.Mode == PlayMode.Single) St.Mode = PlayMode.Shuffle;
            else if (St.Mode == PlayMode.Shuffle) St.Mode = PlayMode.Sequential;
            else St.Mode = PlayMode.List;
            St.SaveThrottled();
            Toast("播放模式：" + ModeLabel(St.Mode));
            Invalidate();
        }

        public void SetMode(PlayMode m)
        {
            St.Mode = m;
            St.SaveThrottled();
            Toast("播放模式：" + ModeLabel(m));
            Invalidate();
        }

        public static string ModeLabel(PlayMode m)
        {
            if (m == PlayMode.Single) return "单曲循环";
            if (m == PlayMode.Shuffle) return "随机播放";
            if (m == PlayMode.Sequential) return "顺序播放";
            return "列表循环";
        }

        /// <summary>无限听歌开关：队列播到末尾时按本地偏好自动续歌（Ctrl+I）。</summary>
        public void ToggleInfinite()
        {
            bool on = !LocalRecommender.InfiniteEnabled;
            LocalRecommender.SetInfinite(on);
            if (on)
            {
                // 开启瞬间就强制补一批并把队列滚到底，让用户立刻看到“列表在变长”
                try
                {
                    _infShuffleAlt = true;
                    EnsureInfiniteBuffer(true);
                    FillInfiniteUpNext(8);   // 提前选好下一批推荐曲，随机模式下一首播完就交替插播
                    if (_infiniteExtra.Count < 60) StartInfiniteDiscovery();   // 候选池不足时按喜欢的歌手后台扩充
                    if (Panel == PanelKind.Queue)
                        ScrollQueue = Math.Max(0, Queue.Count - _queueVisibleRows);
                }
                catch { }
                Toast("无限听歌已开启：随机播放会交替插播本地算法推荐曲（Ctrl+I 关闭）");
            }
            else
            {
                Toast("无限听歌已关闭");
            }
            Invalidate();
        }

        public void Toast(string msg)
        {
            ToastText = msg;
            ToastT = 2.6;
            Log.Info("toast: " + msg);
        }

        // ---------------- 插件宿主（MVPlayerNative.Core.IPluginHost） ----------------
        // 「万物皆插件」：这里的成员就是插件能拿到的全部宿主能力。
        // 改这个接口 = 改插件 SDK，配套文档在 docs\PLUGIN_API.md。

        // 插件实际拿到的是 HostProxy，它会把 DataDir 覆盖成插件自己的子目录
        public string DataDir { get { return MVPlayerNative.Core.PluginManager.RootDir; } }
        private int _playedCount;
        private string _playedLastKey;
        private double _playedSec;
        public int PlayedCount { get { return _playedCount; } }
        public double PlayedSeconds { get { return _playedSec; } }
        public double MemoryMB { get { return GC.GetTotalMemory(false) / 1048576.0; } }

        // 字段 St 已存在，接口属性用显式实现避开重名
        MVPlayerNative.Core.Settings MVPlayerNative.Core.IPluginHost.St { get { return St; } }

        public void RegisterPlatform(MVPlayerNative.Platforms.IPlatform p)
        {
            if (p == null || Agg == null) return;
            Agg.Register(p);
            MVPlayerNative.Core.Log.Info("[plugin-src] 平台已注册：" + p.Src);
        }

        // 封面点云给可视化插件用（星云这类模式要拿现成的点，不想自己拆封面）
        public float[] PollCloud() { return Viz == null ? null : Viz.CloudBuffer(); }
        public int CloudCount { get { return Viz == null ? 0 : Viz.CloudCount; } }

        public MVPlayerNative.Core.Song NowPlaying { get { return Now; } }

        public double PositionSec { get { return Seeking ? SeekValue : (Engine == null ? 0 : Engine.Position.TotalSeconds); } }

        public bool IsPlaying { get { return Engine != null && Engine.State == PlayState.Playing; } }

        // Volume 字段是 double，接口要 float —— 显式实现避开重名
        float MVPlayerNative.Core.IPluginHost.Volume { get { return (float)Volume; } }

        public void Play(MVPlayerNative.Core.Song song)
        {
            if (song == null) return;
            var one = new List<MVPlayerNative.Core.Song>();
            one.Add(song);
            PlayListAt(one, 0, true, "插件");
        }

        public void TogglePause() { TogglePlay(); }

        // Next/Prev 已有同名方法，接口自动匹配

        public void SetVolume(float v) { SetVolume((double)v); }

        // DoSearch 是 async void，拿不到返回值；插件搜索走这里做简单同步封装
        public List<MVPlayerNative.Core.Song> Search(string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return null;
            try
            {
                var task = Agg.SearchAsync(Src.All, keyword, 10, System.Threading.CancellationToken.None);
                if (task.Wait(8000) && task.Result != null) return task.Result;
            }
            catch (Exception ex)
            {
                MVPlayerNative.Core.Log.Warn("[plugin] Search 失败：" + ex.Message);
            }
            return null;
        }

        // 静态类 Log 和接口方法 Log 同名，显式实现
        void MVPlayerNative.Core.IPluginHost.Log(string message)
        {
            MVPlayerNative.Core.Log.Info(message == null ? "" : message);
        }


        public void SafeInvoke(Action a)
        {
            if (a == null) return;
            if (IsDisposed) return;
            try
            {
                if (InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch (Exception ex) { Log.Warn("Invoke 失败：" + ex.Message); }
        }

        public void TogglePanel(PanelKind k)
        {
            ModeMenuOpen = false;
            UserMenu = false;
            Panel = Panel == k ? PanelKind.None : k;
            if (Panel != PanelKind.None) _lastPanelKind = Panel;
            _paintSig = null;
            Invalidate();
        }

        public void ApplySeekFromX(int x)
        {
            var r = SeekBarRect;
            if (r.Width <= 0) return;
            double t = (x - r.X) / (double)r.Width;
            t = Math.Max(0, Math.Min(1, t));
            double total = Engine.DurationSec > 0 ? Engine.DurationSec : (Now != null ? Now.DurationMs / 1000.0 : 0);
            Seeking = true;
            SeekValue = t * total;
            PreviewLyricAt(SeekValue);
        }

        // 拖动/跳转进度时让歌词立即定位到目标行（不做长距离平滑动画），
        // 否则拖到哪歌词都停在旧行，看起来像“歌词固定不动”。
        private void PreviewLyricAt(double pos)
        {
            if (LyricLines == null || LyricLines.Count == 0) return;
            int idx = Lrc.ActiveIndex(LyricLines, pos);
            LyricIndex = idx;
            LyricTarget = idx;
            LyricScroll = idx;
        }

        public void ApplyVolumeFromX(int x)
        {
            var r = VolBarRect;
            if (r.Width <= 0) return;
            double t = (x - r.X) / (double)r.Width;
            SetVolume(t);
        }
    }
}
