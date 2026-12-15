// 主窗体：状态、输入分发、业务逻辑。绘制在 MainForm.Paint.cs。
// 界面全自绘（immediate mode），每帧重建命中区，状态用缓动过渡。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MVPlayerNative.Core;
using MVPlayerNative.Player;
using MVPlayerNative.Platforms;

namespace MVPlayerNative.UI
{
    internal enum ViewMode { Home, Now, Tracks, Plugin }
    internal enum PanelKind { None, Preset, Queue, Playlist, Settings, Mixer, Login, Shelf, Search, Plugins }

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
        public NextTrackPrefetcher Prefetch;   // 下一首预取（常驻，缓存容量 60）

        // ---------------- 数据 ----------------
        public Song Now;
        public readonly List<Song> Queue = new List<Song>();
        public int QueueIndex = -1;
        public readonly List<Playlist> HomeCards = new List<Playlist>();
        private int _homeLoadGen;   // LoadHome 的代次：只有最新一次的结果才允许写进 HomeCards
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
        public bool UserMenu;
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
        public int HoverCard = -1;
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
        public readonly List<Hit> Hits = new List<Hit>();
        // 主舞台（首页/播放页/歌单页）的屏幕矩形。点空白处时用它把「关面板 / 回播放页」抢回主舞台：
        // 右侧抽屉和左侧歌单架就悬在舞台边上，只靠 z 序永远压不过这两块浮层走。
        public Rectangle StageScreenRect;
        private CursorKind _cursorNow = CursorKind.Default;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private TextBox _searchBox;
        private int _searchSeq;
        private double _searchDebounce;
        private string _pendingQuery = "";
        private bool _dragSeek;
        private bool _dragVol;
        private bool _dragWindow;
        private Point _dragOrigin;
        // 封面模式：画面区域长按拖动 = 转封面，滚轮 = 缩放，双击 = 回正
        private bool _coverDrag;
        private Point _coverDragFrom;
        private Rectangle _restoreRect;
        private bool _maximized;

        // ---------------- 播放 ----------------
        private CancellationTokenSource _playCts;
        private int _playSeq;
        private int _playRetries;
        private string _retrySongId = "";
        private int _skipStreak;
        private string _failKey;
        private int _failCount;
        private bool _userPaused;
        private double _fade;
        private double _fadeTarget = 1;

        public MainForm()
        {
            St = Settings.Load();
            Text = "MVPlayer";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            int w = St.WinW > 0 ? St.WinW : 1180;
            int h = St.WinH > 0 ? St.WinH : 720;
            ClientSize = new Size(Math.Max(960, w), Math.Max(620, h));
            MinimumSize = new Size(960, 620);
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
            // 发布版固定内置 WPF MediaPlayer：自渲染 waveOut/WASAPI 在部分机器/蓝牙链路上
            // 存在爆音，EQ 也尚未在该通路稳定；旧配置若为 1/2 一律归一化到 0，避免误触爆音。
            try
            {
                if (St.AudioBackend != 0)
                {
                    St.AudioBackend = 0;
                    St.SaveThrottled();
                }
            }
            catch { }
            try { Engine.PreferredOutputDeviceId = St.OutputDeviceId; } catch { }
            InitOutputDeviceWatcher();
            InitHolidayEgg();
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

            // 媒体键：PlayPause/Next/Prev 依赖队列，由这里处理；Stop/Pause 引擎内部已做
            Engine.MediaCommandReceived += delegate (MediaCommand cmd)
            {
                switch (cmd)
                {
                    case MediaCommand.PlayPause: TogglePlay(); break;
                    case MediaCommand.Next: Next(); break;
                    case MediaCommand.Prev: Prev(); break;
                    case MediaCommand.Stop: _userPaused = true; break;
                }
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
            _searchBox.GotFocus += delegate { SearchFocus = true; OnSearchFocused(); };
            _searchBox.LostFocus += delegate { SearchFocus = false; };
            // 文本框是真实子控件，点击不会走 MainForm.OnMouseDown，要自己把上次的结果下拉拉起来
            _searchBox.Click += delegate { OnSearchFocused(); };
            Controls.Add(_searchBox);

            // ---- 恢复上次会话 ----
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
                LoadHome();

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
                try { if (!string.IsNullOrEmpty(St.Preset)) SelectPreset(St.Preset, false); } catch { }
                // 3) 恢复上次会话：依赖平台注册（Resolver/Agg），也要排在插件之后
                try { RestoreSession(); } catch (Exception ex) { Log.Warn("恢复会话异常：" + ex.Message); }
                int tSess = Environment.TickCount;

                // LoadHome 已在动画等待前启动（快照后台读取），这里只记录耗时。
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
                // 从 Electron 版把登录态捞过来（只在原生版还没登录过任何平台时生效），
                // 捞到之后逐个平台真实验证一遍，验证通过才算登录。
                try
                {
                    int migrated = St.ImportLegacyLogins();
                    if (migrated > 0) VerifyImportedLogins();
                }
                catch (Exception ex) { Log.Warn("登录态迁移异常：" + ex.Message); }
            };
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
        private double _saveT = 15;
        private double _dbgT = 3;
        private double _busyT;
        private int _dbgFrames;

        /// <summary>引擎打开后才知道总时长，所以恢复播放的定位要等 Duration 出来再写。</summary>
        private void ApplyPendingSeek()
        {
            if (_pendingSeek < 0) return;
            if (Engine.DurationSec <= 0) return;
            double target = _pendingSeek;
            _pendingSeek = -1;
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
                    if (St.LastSong != null && St.LastSong.Key == null) { }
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

            try
            {
                Spec.Tick(Delta);
                UpdateAnims();
                PollPlayback();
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
                        || Seeking || _dragSeek || _dragVol;
            // 播放/动画/拖动时按最近整帧平均耗时选档：<24ms 跑 30fps（3D 舞台/逐字歌词更润），
            // 24–38ms 给 20fps，>=38ms 退回 12fps 保证不卡死；非播放态鼠标在窗口 12fps、空闲 8fps。
            bool hot = busy;
            int want;
            if (hot)
            {
                double avgFrame = _profN > 0 ? _profSum / _profN : 0;
                if (avgFrame <= 0) want = 24;
                else if (avgFrame < 24) want = 30;
                else if (avgFrame < 38) want = 20;
                else want = 12;
            }
            else want = MouseIn ? 12 : 8;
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
                double k = Math.Min(1.0, _panelElapsed / 0.18);
                double e = 1.0 - (1.0 - k) * (1.0 - k) * (1.0 - k);   // easeOutCubic
                PanelT = _panelFrom + (_panelGoal - _panelFrom) * e;
                if (k >= 1.0) { PanelT = _panelGoal; _panelFrom = _panelGoal; }
            }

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
        }

        private void PollPlayback()
        {
            if (Now == null) return;
            if (Loading) return;
            // 结束时补一次通知（MediaEnded 有时不来）
            double d = Engine.DurationSec;
            double p = Engine.PositionSec;
            if (d > 0.5 && p > d - 0.12 && Engine.State == PlayState.Playing && !_userPaused)
            {
                // 交给 MediaEnded 处理，这里只兜底：不重复触发
            }
        }

        // ================= 窗口行为 =================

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

            // 蓝牙/音频设备热插拔：即时触发枚举与顶部连接横幅（不等 2.5s 轮询）。
            if (m.Msg == 0x0219)
            {
                HandleDeviceChange(m.WParam);
            }

            base.WndProc(ref m);
        }

        private void CloseApp() { Close(); }

        private void MinimizeApp() { WindowState = FormWindowState.Minimized; }

        private void MaximizeApp()
        {
            if (!_maximized)
            {
                _restoreRect = Bounds;
                Screen sc = Screen.FromControl(this);
                Bounds = sc.WorkingArea;
                _maximized = true;
            }
            else
            {
                Bounds = _restoreRect;
                _maximized = false;
            }
        }

        private bool _fullScreen;

        /// <summary>
        /// 真·全屏：铺满整块屏幕（含任务栏区域），并隐藏自绘标题栏与播放条，画面按比例缩放不拉伸。
        /// F11 切换、Esc 退出。窗口本身无边框，所以只改 Bounds 就够。
        /// </summary>
        private void ToggleFullScreen()
        {
            if (!_fullScreen)
            {
                _restoreRect = Bounds;
                _maximized = false;
                Screen sc = Screen.FromControl(this);
                Bounds = sc.Bounds;
                _fullScreen = true;
                // 搜索框是 WinForms 子控件，自绘层隐藏它不会跟着藏，得单独处理
                if (_searchBox != null) _searchBox.Visible = false;
            }
            else
            {
                Bounds = _restoreRect;
                _fullScreen = false;
            }
            _paintSig = null;   // 签名里没有全屏标志，强制重画
            Invalidate();
        }

        /// <summary>把当前会话写进设置（关窗、定时存盘共用）。</summary>
        public void SaveSession()
        {
            try
            {
                St.Volume = Volume;
                if (!_maximized && !_fullScreen) { St.WinW = ClientSize.Width; St.WinH = ClientSize.Height; }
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
            try { if (St != null && St.GlobalMediaKeys) RegisterGlobalHotkeys(); } catch { }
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
            try { if (Proxy != null) Proxy.Dispose(); } catch { }
            try { if (Engine != null) Engine.Dispose(); } catch { }
            try { if (_dl != null && !_dl.IsDisposed) _dl.Close(); } catch { }
            try { StopSleepTimer(); } catch { }
            try { UnregisterGlobalHotkeys(); } catch { }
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
            if (main == _dlMain && next == _dlNext && _dl != null && !_dl.IsDisposed) return;

            if (_dl == null || _dl.IsDisposed)
            {
                _dl = new DesktopLyric();
                _dl.ClosedCallback = delegate { St.DesktopLyric = false; St.SaveThrottled(); };
            }
            _dlMain = main;
            _dlNext = next;
            _dl.SetLyric(main, next, St.DesktopLyricFont);
            if (!_dl.Visible) _dl.Show();
        }

        // ================= 输入 =================

        public void AddHit(Rectangle r, Action click, string tip = null, CursorKind cur = CursorKind.Hand)
        {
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

        public void AddHitRight(Rectangle r, Action right, string tip = null)
        {
            Hits.Add(new Hit { Rect = r, RightClick = right, Tip = tip, Cursor = CursorKind.Hand });
        }

        public void AddHitFull(Rectangle r, Action click, Action right, string tip = null)
        {
            Hits.Add(new Hit { Rect = r, Click = click, RightClick = right, Tip = tip, Cursor = CursorKind.Hand });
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

        /// <summary>把颜色按 hover 进度压暗/减淡：没 hover 时 alpha 为 0，hover 满时保持原样。</summary>
        public Color HoverCol(Color c, Rectangle r)
        {
            float t = HoverA(r);
            if (t <= 0.01f) return Color.FromArgb(0, c.R, c.G, c.B);
            return Color.FromArgb((int)(c.A * t), c.R, c.G, c.B);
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
            MousePos = e.Location;
            MouseIn = true;

            if (_coverDrag && Viz != null && Viz.IsCover)
            {
                Viz.DragCover(e.X - _coverDragFrom.X, e.Y - _coverDragFrom.Y);
                _coverDragFrom = e.Location;
                Invalidate();
                return;
            }

            // 转盘横向拖动：超过阈值切一首，返回 true 表示已接管本次移动
            if (Stage3DView.CarouselDragMove(e.Location))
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
                ApplySeekFromX(e.X);
                return;
            }
            if (_dragVol)
            {
                ApplyVolumeFromX(e.X);
                return;
            }
            if (EqDragIndex >= 0)
            {
                ApplyEqAt(EqDragIndex, e.Y);
                return;
            }
            if (DragLyricSize)
            {
                ApplyLyricSizeFromX(e.X);
                return;
            }

            var h = FindHit(e.Location);
            CursorKind k = h.Tip != null || h.Click != null || h.RightClick != null ? h.Cursor : CursorKind.Default;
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
        ///   * 开着抽屉/滑出栏 → 先关它
        ///   * 停在首页/歌单页又有在播的歌 → 回播放页（原来只有底部封面和首页「继续播放」卡能进播放页，
        ///     其它地方点破天也没反应，用户会觉得按钮全死了）
        /// 只在命中区为空、且没拖到任何东西时才接管，所以侧栏里的卡片文字照样能点。
        /// </summary>
        private bool MasterStageClick(Point p)
        {
            if (p.Y < Theme.TopBarH || p.Y > ClientSize.Height - Theme.PlayerH) return false;
            // 歌单架/播放队列只在播放页滑出，它们自己会拦点击（RailClick），那两块交给侧栏处理
            if (View == ViewMode.Now && RailLeftRect.Contains(p)) return false;
            if (View == ViewMode.Now && RailRightRect.Contains(p)) return false;
            if (!FindHit(p).Rect.IsEmpty && !IsDismissHit(p)) return false;
            if (Panel != PanelKind.None || UserMenu)
            {
                Panel = PanelKind.None;
                UserMenu = false;
                return true;
            }
            if (View != ViewMode.Now && Now != null)
            {
                View = ViewMode.Now;
                return true;
            }
            // 抽屉的整屏遮罩自己会关面板（命中已在上面放行），这里不重复处理
            return false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            // 圣诞祝福条的关闭按钮要在封面拖拽拦截之前处理，否则播放页空白处会被拖拽吞掉点击
            if (e.Button == MouseButtons.Left && HolidayTryCloseBlessing(e.Location)) return;

            if (e.Button == MouseButtons.Left && Viz != null && Viz.IsCover
                && e.Y > Theme.TopBarH && e.Y < ClientSize.Height - Theme.PlayerH
                // 右侧抽屉面板（宽 380）里是可点的卡片/开关，不能被拖拽拦掉，
                // 否则「所有二级菜单只能开关、里面的东西点不动」
                && e.X < ClientSize.Width - 400)
            {
                MVPlayerNative.Core.Log.Info("[cover] down " + e.X + "," + e.Y);
                _coverDrag = true;
                _coverDragFrom = e.Location;
                return;
            }
            // 3D 转盘：在主封面上按下开始横向拖动切歌（左右邻封面的点击由 AddHit 处理）
            if (View == ViewMode.Now && Panel == PanelKind.None
                && Stage3DView.CarouselTryDown(e.Location))
                return;
            if (e.Button == MouseButtons.Left && _searchBox.Focused)
            {
                var h0 = FindHit(e.Location);
                if (h0.Click == null && h0.RightClick == null) _searchBox.Visible = true;
            }
            var h = FindHit(e.Location);
            if (e.Button == MouseButtons.Left)
            {
                // 侧栏上盖了一层抽屉/滑出栏时，这两块的命中区纯属"压住"：
                // 落在主舞台空白处应该 关面板 / 回播放页，而不是被侧栏吃掉。
                if (MasterStageClick(e.Location)) return;
                if (Panel == PanelKind.None && RailClick(e.X, e.Y)) return;
                if (h.Click != null) { h.Click(); return; }
                // 空白处按住拖动窗口
                if (e.Y < 58 || e.Y > ClientSize.Height - 108)
                {
                    _dragWindow = true;
                    _dragOrigin = PointToScreen(e.Location);
                    _dragOrigin.Offset(-Location.X, -Location.Y);
                }
            }
            else if (e.Button == MouseButtons.Right)
            {
                if (h.RightClick != null) h.RightClick();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            
            base.OnMouseUp(e);

            if (_coverDrag)
            {
                MVPlayerNative.Core.Log.Info("[cover] up");
                _coverDrag = false;
                if (Viz != null) Viz.EndCoverDrag();
                Invalidate();
                return;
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

            // 只有双击"可视化画面区"（顶栏与播放条之间）才算回正；
            // 顶栏按钮、播放条、侧栏上双击不该弹"视角已回正"
            bool inVizArea = e.Y > Theme.TopBarH && e.Y < ClientSize.Height - Theme.PlayerH;
            if (Viz != null && Viz.IsCover && inVizArea)
            {
                MVPlayerNative.Core.Log.Info("[cover] dblclick reset");
                Viz.ResetCover();
                _coverDrag = false;
                Toast("视角已回正");
                Invalidate();
                return;
            }
            if (e.Y < 58)
            {
                var h = FindHit(e.Location);
                if (h.Click == null) MaximizeApp();
            }
        }

        public double SeekValue;

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            // 封面模式下滚轮缩放视角（用户要求），不参与页面滚动

            base.OnMouseWheel(e);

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

            if (Viz != null && Viz.IsCover)
            {
                MVPlayerNative.Core.Log.Info("[cover] wheel d=" + e.Delta);
                Viz.ZoomCover(e.Delta > 0 ? 1f : -1f);
                Invalidate();
                return;
            }

            // 3D 转盘热区：鼠标在封面/邻封面上滚动即切歌（优先级高于歌词/队列滚动）
            if (View == ViewMode.Now && Panel == PanelKind.None
                && Stage3DView.CarouselWheel(e.Location, e.Delta))
                return;

            // 悬停在底部上一首/下一首按钮上时，滚轮直接切歌（滚轮式切歌），
            // 优先级高于底部条的音量滚轮与歌词滚动。
            if (View == ViewMode.Now && Panel == PanelKind.None
                && (_prevBtnRect.Contains(e.Location) || _nextBtnRect.Contains(e.Location)))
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

            if (View == ViewMode.Now && RailWheel(e.X, e.Y, d)) return;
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
            if (MouseIn && MousePos.Y > ClientSize.Height - 108)
            {
                // 上滚增大、下滚减小（与主流播放器一致）；d 向下为正，所以用 -d。
                SetVolume(Volume - d * 0.03);
                return;
            }
            LyricTarget = Math.Max(-3, Math.Min(LyricLines.Count + 2, LyricTarget + d * 0.9));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // F11 全屏不受搜索框焦点影响，放在最前面
            if (e.KeyCode == Keys.F11) { ToggleFullScreen(); e.Handled = true; return; }
            if (e.Control && e.KeyCode == Keys.I)
            {
                ToggleInfinite();
                e.Handled = true;
                return;
            }
            if (_searchBox.Focused && e.KeyCode != Keys.Escape) return;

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
                    TogglePlay();
                    break;
                case Keys.MediaNextTrack:
                    Next();
                    break;
                case Keys.MediaPreviousTrack:
                    Prev();
                    break;
                case Keys.MediaStop:
                    _userPaused = true;
                    Engine.Stop();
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
                else DoSearch(Query);
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                ResetSearch();
                _searchBox.Text = "";
                Query = "";
                View = Now != null ? ViewMode.Now : ViewMode.Home;
                e.SuppressKeyPress = true;
            }
        }

        private void ResetSearch()
        {
            _searchSeq++;
            Results.Clear();
            Searching = false;
            ScrollResults = 0;
            if (Panel == PanelKind.Search) Panel = PanelKind.None;
        }

        public async void DoSearch(string kw)
        {
            int seq = ++_searchSeq;
            Log.Info("搜索开始「" + kw + "」src=" + SrcTab);

            // 记一条搜索历史：去重、置顶、最多 10 条
            try
            {
                kw = (kw ?? "").Trim();
                if (kw.Length > 0 && St != null && St.History != null)
                {
                    St.History.RemoveAll(delegate (string h) { return string.Equals(h, kw, StringComparison.OrdinalIgnoreCase); });
                    St.History.Insert(0, kw);
                    while (St.History.Count > 10) St.History.RemoveAt(St.History.Count - 1);
                    St.SaveThrottled();
                }
            }
            catch { }
            Searching = true;
            Results.Clear();
            ScrollResults = 0;
            Panel = PanelKind.Search;
            View = ViewMode.Home;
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
                while (true)
                {
                    await Task.Delay(60).ConfigureAwait(false);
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
            }
            catch (Exception ex)
            {
                if (seq != _searchSeq) return;
                Searching = false;
                Log.Warn("搜索失败：" + ex.Message);
                Toast("搜索失败：" + ex.Message);
            }
        }

        // ================= 主页 =================

        public async void LoadHome()
        {
            int gen = ++_homeLoadGen;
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
                    for (int i = 0; i < snap.Daily.Count; i++) DailySongs.Add(snap.Daily[i]);
                    LoadPlaylistCovers(HomeCards.ToArray());
                    if (DailySongs.Count > 0) LoadCovers(DailySongs);
                    Log.Info("主页快照命中：歌单 " + HomeCards.Count + " 个，日推 " + DailySongs.Count + " 首（后台刷新中）");
                }

                // ---------- 1. 并行取数：四平台我的歌单 + 网易云推荐歌单 + 四平台每日推荐 ----------
                // 每路自己 catch，谁慢都不拖累别人；整体最多等 1.8s，到点先渲染，
                // 没回来的任务继续在后台跑完（平台层会把结果写磁盘缓存，下次就是热启动）。
                var mineBySrc = new Dictionary<string, List<Playlist>>();
                var dailyBySrc = new Dictionary<string, List<Song>>();
                var reco = new List<Playlist>();
                var gate = new object();
                var jobs = new List<Task>();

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

                var nePlat = Agg.Get(Src.NetEase);
                var ne = nePlat as IRecommendProvider;
                var neAcc = nePlat != null ? nePlat.GetAccount() : null;
                bool neLogged = nePlat != null && neAcc != null && neAcc.Logged;
                if (neLogged)
                {
                    jobs.Add(Task.Run(async delegate
                    {
                        var l = await HomeData.LoadNeDailyPlaylistsAsync(ne).ConfigureAwait(false);
                        if (l == null || l.Count == 0) return;
                        lock (gate) { reco.Clear(); reco.AddRange(l); }
                    }));
                    // 网易云每日推荐歌曲不走歌单架，它喂的是主页 Hero 大卡（DailySongs）。
                    // NetEasePlatform 没实现 IDailySource（日推接口是它自家的明文档），所以这里单独起一路。
                    jobs.Add(Task.Run(async delegate
                    {
                        var ds = nePlat as IDailySource;
                        if (ds == null) return;
                        var l = await ds.GetDailySongsAsync(CancellationToken.None).ConfigureAwait(false);
                        if (l == null || l.Count == 0) return;
                        lock (gate) dailyBySrc[Src.NetEase] = l;
                    }));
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
                            try
                            {
                                BeginInvoke(new Action(delegate
                                {
                                    if (!IsDisposed && gen == _homeLoadGen) LoadHome();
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
                    if (s == Src.QQ && !SrcLogged(Src.QQ)) continue;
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
                    else if (snap != null && snap.Daily.Count > 0) snapNow.Daily = new List<Song>(snap.Daily);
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
                    HomeCache.SaveSnapshot(snapNow);
                    HomeData.PrefetchTracks(preview, 4, Agg);
                }
                catch (Exception exCache) { Log.Warn("主页快照保存失败：" + exCache.Message); }

                // 多轮 LoadHome 会并发跑（启动、登录后、刷新各触发一次），
                // 之前只在开头 Clear，后来那轮 awaited 回来再 Add 就叠加上去了
                // （实测日志 主页歌单 54 → 80 → 107 个）。写入前再清一次，并只让最新一代落地。
                if (gen != _homeLoadGen) return;
                HomeCards.Clear();
                Shelf.Clear();
                // 3D 环只放用户自己的歌单（收藏 + 创建 = Kind mine/fav，外加「我喜欢」）。
                // 每日推荐（daily）、推荐歌单（search）不进环，它们走下面的「推荐歌单」区。
                foreach (var pl in all) if (pl.Kind == "fav") HomeCards.Add(pl);
                foreach (var pl in all) if (pl.Kind == "mine") HomeCards.Add(pl);
                // daily / search 也要留在 HomeCards 里 —— 下面的「推荐歌单」区块从它取数据
                foreach (var pl in all) if (pl.Kind == "daily" || pl.Kind == "dailypl" || pl.Kind == "search") HomeCards.Add(pl);
                foreach (var pl in HomeCards) Shelf.Add(pl);
                // 传快照：封面加载是 await 循环，期间别的平台可能还在往 HomeCards 里加，
                // 直接传 HomeCards 会「集合已修改」把 UI 线程打炸。
                LoadPlaylistCovers(HomeCards.ToArray());
                Log.Info("主页歌单 " + HomeCards.Count + " 个，每日推荐歌曲 " + DailySongs.Count + " 首");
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
        private bool SrcLogged(string src)
        {
            if (string.IsNullOrEmpty(src)) return false;
            if (Agg == null) return false;
            var p = Agg.Get(src);
            if (p == null) return false;
            var a = p.GetAccount();
            return a != null && a.Logged;
        }

        public async void LoadPlaylistCovers(Playlist[] list)
        {
            if (list == null) return;
            // 并发下载（原来串行,23 个歌单每个 12s 超时会拖成几分钟,期间卡片全是黑块)
            const int batch = 8;
            for (int i = 0; i < list.Length; i += batch)
            {
                var tasks = new List<Task>();
                for (int k = i; k < list.Length && k < i + batch; k++)
                {
                    var pl = list[k];
                    if (pl == null || string.IsNullOrEmpty(pl.PicUrl) || pl.CoverImage != null) continue;
                    tasks.Add(LoadOnePlaylistCover(pl));
                }
                if (tasks.Count > 0) { try { await Task.WhenAll(tasks); } catch { } }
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
                    bytes = await Net.General.GetBytesAsync(url, CoverReferer(url)).ConfigureAwait(false);
                    if (bytes == null || bytes.Length == 0)
                        bytes = await Net.General.GetBytesAsync(url, CoverReferer(url)).ConfigureAwait(false);   // 失败重试一次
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

            // 并发 6 个下载。串行 foreach 会把 60+ 张封面排成一条队，
            // NetSession 的 HttpClient 超时 14s 一到就整批「已取消一个任务」。
            const int Workers = 6;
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
                                bytes = await Net.General.GetBytesAsync(cu, CoverReferer(cu)).ConfigureAwait(false);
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

        /// <summary>封面只要缩略图，网易云原图动辄几百 KB，加个尺寸参数能省 90% 流量。</summary>
        private static string CoverUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            if (url.IndexOf("music.126.net", StringComparison.OrdinalIgnoreCase) >= 0 &&
                url.IndexOf('?') < 0)
            {
                return url + "?param=180y180";
            }
            return url;
        }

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
        }

        public void PlayNextEnqueue(Song s)
        {
            if (s == null) return;
            int at = QueueIndex >= 0 ? QueueIndex + 1 : Queue.Count;
            Queue.Insert(Math.Min(at, Queue.Count), s);
            Toast("下一首播放：" + s.Name);
        }

        public async void StartPlay(Song s)
        {
            StartPlay(s, 0);
        }

        public async void StartPlay(Song s, double startAt)
        {
            if (s == null) return;
            int seq = ++_playSeq;
            if (_playCts != null) { try { _playCts.Cancel(); } catch { } }
            // 切歌了，别再给上一首做预取
            if (Prefetch != null) { try { Prefetch.Cancel(); } catch { } }
            _playCts = new CancellationTokenSource();
            var ct = _playCts.Token;

            Now = s;
            // 音质偏好下发给插件：插件按这个优先试对应档位，拉不到自动降级
            s.WantedLevel = St.Quality;
            View = ViewMode.Now;
            LyricLines.Clear();
            LyricIndex = -1;
            LyricScroll = 0;
            LyricTarget = 0;
            LyricStatus = "正在加载歌词…";
            _userPaused = false;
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

                string fileUri;
                try { fileUri = new Uri(localPath).AbsoluteUri; }
                catch { fileUri = localPath; }

                LoadText = "正在播放本地文件…";
                Engine.Volume = 0;
                Engine.SetRealtimeVolume(0);
                _pendingSeek = startAt > 0.5 ? startAt : -1;
                try
                {
                    Engine.Open(fileUri);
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
                LyricStatus = "本地音乐";
                try { LocalRecommender.OnStarted(s); } catch { }
                return;
            }

            var plat = Agg.Get(s.Source);
            if (plat == null)
            {
                Loading = false;
                Toast("平台 " + s.Source + " 未接入");
                return;
            }

            Log.Info("开始播放 [" + s.Source + "] " + s.Name + " - " + s.ArtistText);
            // 换歌计数（同一首重复调用不重复加）
            if (s.Key != _playedLastKey) { _playedLastKey = s.Key; _playedCount++; }

            // 预取命中先秒开（切下一首时基本不用等）
            PrefetchEntry hit;
            if (Prefetch != null && Prefetch.TryGetFor(s, out hit) && hit.HasStream)
            {
                StreamResolver.ApplyTo(s, hit.Outcome.Song);
                Log.Info("预取命中：" + s.Name + " [" + hit.Outcome.Platform + "]");
            }

            if (string.IsNullOrEmpty(s.StreamUrl))
            {
                ResolveOutcome ro = null;
                try { ro = await Resolver.ResolveSongAsync(s, ct); }
                catch (Exception ex) { Log.Warn("解析播放地址异常：" + ex.Message); }
                if (seq != _playSeq || ct.IsCancellationRequested) return;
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
                if (!ReferenceEquals(ro.Song, s)) StreamResolver.ApplyTo(s, ro.Song);
            }

            Log.Info("播放地址 " + s.StreamUrl + "  (referer=" + s.Referer + ")");

            string local = Proxy.Register(s.StreamUrl, s.Referer, s.Cookie);
            LoadText = "正在缓冲…";
            // 只在「换了一首歌」时清零重试计数；同一首歌被自动重试时保留，否则会无限重试。
            if (!string.Equals(_retrySongId, s.Id, StringComparison.Ordinal)) { _playRetries = 0; _retrySongId = s.Id; }
            Engine.Volume = 0;
            Engine.SetRealtimeVolume(0);
            _pendingSeek = startAt > 0.5 ? startAt : -1;
            Engine.Open(local);
            _fade = 0;
            try { LocalRecommender.OnStarted(s); } catch { }
            // 无限模式：每次成功开播后保证尾部有足够待播（幂等，充足时立即返回）
            try
            {
                if (LocalRecommender.InfiniteEnabled && St.Mode != PlayMode.Single)
                    EnsureInfiniteBuffer();
            }
            catch { }

            // 歌词并行（新管线：跨平台映射 + 三次重试 + 三档空状态 + 补绘防覆盖）
            LoadLyricSmart(s, ct);
            // 下一首预取（延迟 800ms 后台跑，切过去基本秒开）
            PrefetchNextTrack();
        }

        /// <summary>把队列里接下来最多 3 首可播的歌交给预取器。</summary>
        private void PrefetchNextTrack()
        {
            if (Prefetch == null || Queue.Count == 0) return;
            var list = new List<Song>();
            int i = FindPlayable(QueueIndex + 1, 1);
            for (int k = 0; k < 3 && i >= 0 && i < Queue.Count; k++)
            {
                list.Add(Queue[i]);
                i = FindPlayable(i + 1, 1);
            }
            if (list.Count > 0) Prefetch.PrefetchNextList(list, NextTrackPrefetcher.DefaultDelayMs);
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
                        bytes = await Net.General.GetBytesAsync(cu, referer);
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

        private async void LoadLyric(Song s, CancellationToken ct)
        {
            try
            {
                LyricStatus = "正在加载歌词…";
                var plat = Agg.Get(s.Source);
                if (plat == null) { LyricStatus = "无歌词"; return; }

                string text = null;
                // 歌词接口偶发空返回/超时，重试 2 次（间隔 600ms）
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    if (attempt > 0)
                    {
                        try { await Task.Delay(600, ct); } catch { return; }
                        Log.Info("歌词重试 " + attempt + "/2：" + s.Name);
                    }
                    try { text = await plat.GetLyricAsync(s, ct); }
                    catch (Exception lex)
                    {
                        Log.Warn("歌词第 " + (attempt + 1) + " 次请求失败：" + lex.Message);
                        text = null;
                    }
                    if (ct.IsCancellationRequested || Now != s) return;
                    if (!string.IsNullOrEmpty(text)) break;
                }
                var lines = Lrc.Parse(text);
                LyricLines.Clear();
                if (lines != null && lines.Count > 0)
                {
                    LyricLines.AddRange(lines);
                    for (int i = 0; i < LyricLines.Count; i++) LyricLines[i].Dur = (i + 1 < LyricLines.Count ? LyricLines[i + 1].At - LyricLines[i].At : 8);
                    LyricIndex = -1;
                    LyricStatus = "";
                    LyricTarget = 0;
                    LyricScroll = 0;
                }
                else
                {
                    LyricStatus = Lrc.IsInstrumentalNote(text) ? "纯音乐，请欣赏" : "暂无歌词";
                }
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                LyricStatus = "歌词加载失败";
                Log.Warn("歌词加载失败：" + ex.Message);
            }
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
                // 流偶发断开 / 首包解码失败：重新取一次地址续播
                if (Now != null && _playRetries < 1)
                {
                    _playRetries++;
                    double resume = Engine.PositionSec;
                    Log.Warn("播放中断，自动重试：" + reason);
                    Toast("播放中断，正在重试…");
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

        private void OnTrackEnded()
        {
            if (Queue.Count == 0) return;
            try { LocalRecommender.OnCompleted(Now); } catch { }
            if (St.Mode == PlayMode.Single)
            {
                if (Now != null) { Engine.Position = TimeSpan.Zero; Engine.Play(); }
                if (QueueIndex >= 0) StartPlay(Queue[QueueIndex]);
                return;
            }
            if (St.Mode == PlayMode.Shuffle)
            {
                if (LocalRecommender.InfiniteEnabled)
                {
                    try { EnsureInfiniteBuffer(); } catch { }
                }
                if (Queue.Count == 1) { StartPlay(Queue[0]); return; }
                int r;
                do { r = new Random().Next(Queue.Count); } while (r == QueueIndex && Queue.Count > 1);
                QueueIndex = r;
                StartPlay(Queue[r]);
                return;
            }
            // 无限听歌：当前位置之后待播不足时，按收藏/历史/每日推荐自动补歌，
            // 队列会持续增长，而不是等到最后一首才临时找歌（用户反馈“没生效”的主因）。
            if (LocalRecommender.InfiniteEnabled)
            {
                try { EnsureInfiniteBuffer(); }
                catch (Exception ex) { Log.Warn("无限补歌失败：" + ex.Message); }
            }
            int next = FindPlayable(QueueIndex + 1, 1);
            if (next < 0) next = 0;
            QueueIndex = next;
            StartPlay(Queue[next]);
        }

        /// <summary>
        /// 无限模式缓冲：保证当前播放位置之后至少有 target 首待播。
        /// 候选来自收藏/历史/队列/每日推荐；已在队列、当前、最近听过的不重复追加。
        /// 第一轮只收可播的；不够再放宽可播限制（播放失败会自动跳下一首），保证队列能增长。
        /// </summary>
        private void EnsureInfiniteBuffer(bool force = false)
        {
            if (!LocalRecommender.InfiniteEnabled) return;
            if (Queue.Count == 0 || QueueIndex < 0) return;

            const int target = 12;
            int after = Queue.Count - 1 - QueueIndex;
            // 常规：尾部待播不足 target 时补；手动开启(force)：无论剩余多少都先补一批，
            // 让用户立刻在队列里看到“无限”增长。
            int need = force ? 10 : target - after;
            if (need <= 0) return;

            var existing = new HashSet<string>();
            foreach (var q in Queue)
                if (q != null && !string.IsNullOrEmpty(q.Key)) existing.Add(q.Key);

            // 多取一些，过滤“已在队列/最近/当前”后仍够补
            int want = Math.Max(need * 3, 24);
            List<Song> recs;
            try
            {
                recs = LocalRecommender.Recommend(want, Now, Queue, St.Favorites, DailySongs);
            }
            catch (Exception ex)
            {
                Log.Warn("无限推荐失败：" + ex.Message);
                return;
            }
            if (recs == null || recs.Count == 0) return;

            int added = 0;
            for (int pass = 0; pass < 2 && added < need; pass++)
            {
                foreach (var cand in recs)
                {
                    if (added >= need) break;
                    if (cand == null || string.IsNullOrEmpty(cand.Key)) continue;
                    if (Now != null && cand.Key == Now.Key) continue;
                    if (existing.Contains(cand.Key)) continue;
                    if (LocalRecommender.IsRecent(cand.Key, 12)) continue;
                    if (pass == 0 && !LikelyPlayable(cand)) continue;

                    Queue.Add(cand);
                    existing.Add(cand.Key);
                    added++;
                }
            }

            if (added <= 0) return;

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
                _userPaused = true;
            }
            else if (Engine.State == PlayState.Paused)
            {
                Engine.Play();
                _userPaused = false;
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
                if (Now != null && Engine.DurationSec > 0)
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
            if (Engine.PositionSec > 3 && Now != null)
            {
                Engine.Position = TimeSpan.Zero;
                return;
            }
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
            else St.Mode = PlayMode.List;
            St.SaveThrottled();
            Toast("播放模式：" + ModeLabel(St.Mode));
        }

        public static string ModeLabel(PlayMode m)
        {
            if (m == PlayMode.Single) return "单曲循环";
            if (m == PlayMode.Shuffle) return "随机播放";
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
                    EnsureInfiniteBuffer(true);
                    if (Panel == PanelKind.Queue)
                        ScrollQueue = Math.Max(0, Queue.Count - _queueVisibleRows);
                }
                catch { }
                Toast("无限听歌已开启：队列会持续追加推荐歌曲（Ctrl+I 关闭）");
            }
            else
            {
                Toast("无限听歌已关闭");
            }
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

        public double PositionSec { get { return Engine == null ? 0 : Engine.Position.TotalSeconds; } }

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
            if (Panel == k) { Panel = PanelKind.None; return; }
            Panel = k;
            if (k == PanelKind.Search) Panel = PanelKind.Search;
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
