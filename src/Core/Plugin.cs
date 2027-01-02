using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace MVPlayerNative.Core
{
    /// <summary>
    /// 插件能力集合。宿主每帧算好一份，交给插件的可视化回调使用。
    /// 所有字段都是「只读输入」，插件不该也不可能改它。
    /// </summary>
    public sealed class VizFrame
    {
        /// <summary>自启动以来的秒数（单调递增，别用它算节拍，用 Beat）。</summary>
        public float Time;

        /// <summary>0..1 总能量。</summary>
        public float Energy;
        /// <summary>0..1 低频（60-150Hz）。</summary>
        public float Bass;
        /// <summary>0..1 中频（400-1000Hz）。</summary>
        public float Mid;
        /// <summary>0..1 高频（9k-14kHz）。</summary>
        public float Treble;
        /// <summary>0..1 节拍脉冲，只在鼓点那一帧跳到高位然后衰减。</summary>
        public float Beat;
        public float Bpm;              // 估计 BPM，0 表示还在测

        /// <summary>
        /// 8 段频谱，已按 KUGOU WAVE 的增益归一化到 0..1。
        /// [0]SubBass 20-60Hz [1]Bass 60-150 [2]LowMid 150-400 [3]Mid 400-1k
        /// [4]HighMid 1k-2.5k [5]Presence 2.5k-5k [6]Brilliance 5k-10k [7]Air 10k-16k
        /// </summary>
        public float[] Level8;

        /// <summary>当前封面图，可能为 null（还没下载好）。调用方不要 Dispose 它。</summary>
        public Image Cover;

        /// <summary>主题主色，取自封面或用户设置。</summary>
        public Color Tint;

        /// <summary>歌词本色（设置里的「歌词颜色」）；未唱/普通句与渐变起点使用。</summary>
        public Color LyricColor = Color.FromArgb(0x7f, 0xd8, 0xff);
        /// <summary>歌词高亮色：由歌词本色向白色提亮，已唱部分使用。</summary>
        public Color LyricHiColor = Color.FromArgb(168, 246, 255);

        /// <summary>画布宽高（像素）。</summary>
        public int Width;
        public int Height;
        /// <summary>整窗 UI 缩放比例（逻辑像素 -> 物理像素）。普通模式画布为逻辑像素；满铺模式画布为物理像素。</summary>
        public float UiScale = 1f;

        public VizFrame()
        {
            Level8 = new float[8];
        }
    }

    /// <summary>
    /// 玻璃面板绘制上下文。宿主在绘制顶栏 / 播放胶囊 / 右侧抽屉 / 搜索下拉 / 头像菜单
    /// 这些需要特殊背景的面板之前传给 IGlassSurfacePlugin。
    /// </summary>
    public sealed class GlassSurface
    {
        /// <summary>面板位置标识：top / player / drawer / popover / menu。</summary>
        public string Slot;
        /// <summary>面板逻辑坐标（宿主 Graphics 已带整窗缩放矩阵）。</summary>
        public Rectangle Bounds;
        /// <summary>圆角半径（逻辑像素）。</summary>
        public int Radius;
        /// <summary>整窗 UI 缩放比例。</summary>
        public float UiScale;
        /// <summary>主题染色基色。</summary>
        public Color Tint;
        /// <summary>按压弹性进度（0..1，可略过冲），播放胶囊用。</summary>
        public float Press;
        /// <summary>主题染色混合比例（0..1）。</summary>
        public float TintMix;
        /// <summary>面板整体透明度（0..1，头像菜单淡入用）。</summary>
        public float Opacity;
    }

    /// <summary>
    /// 自定义玻璃面板背景（如液态玻璃）。宿主把当前帧缓冲交给插件采样，
    /// 插件返回 true 表示已经画好面板底，宿主不再画默认实底。
    /// </summary>
    public interface IGlassSurfacePlugin
    {
        bool PaintGlass(Graphics g, Bitmap frame, GlassSurface surface);
    }

    /// <summary>
    /// 插件能用的宿主能力。每个方法都做了异常隔离，插件里抛异常不会影响播放。
    /// </summary>
    public interface IPluginHost
    {
        /// <summary>当前播放的歌曲，没有就是 null。</summary>
        Song NowPlaying { get; }

        /// <summary>当前播放位置（秒）。</summary>
        double PositionSec { get; }

        /// <summary>0..1 音量。</summary>
        float Volume { get; }

        /// <summary>是否正在播放。</summary>
        bool IsPlaying { get; }

        /// <summary>开始播放一首歌。</summary>
        void Play(Song song);

        /// <summary>暂停 / 继续。</summary>
        void TogglePause();

        /// <summary>下一首 / 上一首。</summary>
        void Next();
        void Prev();

        /// <summary>设置音量（0..1）。</summary>
        void SetVolume(float v);

        /// <summary>聚合搜索（网易云/QQ/酷狗/汽水）。</summary>
        List<Song> Search(string keyword);

        /// <summary>右下角弹一条提示。</summary>
        void Toast(string message);

        /// <summary>请求重绘（插件改了状态后调用，否则画面不会更新）。</summary>
        void Invalidate();

        /// <summary>写日志，会进 app.log。</summary>
        void Log(string message);

        /// <summary>插件私有的持久化目录（每个插件一个子目录，已创建好）。</summary>
        string DataDir { get; }

        /// <summary>本次运行一共播过多少首（换歌就 +1）。</summary>
        int PlayedCount { get; }
        /// <summary>本次运行累计播放了多少秒。</summary>
        double PlayedSeconds { get; }
        /// <summary>托管内存占用（MB）。</summary>
        double MemoryMB { get; }

        /// <summary>宿主设置（读写用户配置，包括各平台的 cookie 与账号）。</summary>
        Settings St { get; }

        /// <summary>
        /// 注册一个音乐平台实现。插件在 Load 里调用即可接入搜索与播放。
        /// 同一个 Src 重复注册会覆盖。
        /// </summary>
        void RegisterPlatform(MVPlayerNative.Platforms.IPlatform p);

        /// <summary>
        /// 封面点云：每 5 个 float 一个点（nx, ny, z, 亮度, 保留），nx/ny 是 0..1 的封面归一化坐标，
        /// z 是 0.20..1.00 的深度（1 = 离镜头最近）。宿主每帧推进一次聚散形变，插件只读不写。
        /// 返回的是宿主复用的同一块缓冲，别存起来跨帧用，也别改它。
        /// </summary>
        float[] PollCloud();

        /// <summary>点云里的有效点数（PollCloud 返回数组长度的 1/5）。</summary>
        int CloudCount { get; }
    }

    /// <summary>
    /// 标记一个类是插件。宿主要求：public、非抽象、有 public 无参构造函数。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class MVPluginAttribute : Attribute
    {
        public string Id;
        public string Name;
        public string Version;
        public string Author;
        public string Description;

        public MVPluginAttribute(string id, string name)
        {
            Id = id;
            Name = name;
            Version = "1.0";
            Author = "";
            Description = "";
        }
    }

    /// <summary>
    /// 插件基类。只重写你需要的部分，其余留空即可。
    /// </summary>
    public abstract class MVPluginBase
    {
        /// <summary>宿主回调，Load 之后可用。</summary>
        protected IPluginHost Host;

        /// <summary>插件加载时调用一次。</summary>
        public virtual void Load(IPluginHost host) { Host = host; }

        /// <summary>插件卸载/程序退出时调用。</summary>
        public virtual void Unload() { }

        /// <summary>
        /// 本插件提供的可视化模式 id（英文小写，全局唯一）。
        /// 返回 null 表示这个插件不提供可视化模式。
        /// </summary>
        public virtual string[] VizIds { get { return null; } }

        /// <summary>与 VizIds 一一对应的中文显示名。</summary>
        public virtual string[] VizNames { get { return null; } }

        /// <summary>与 VizIds 一一对应的说明文字（鼠标停在上面的提示）。</summary>
        public virtual string[] VizHints { get { return null; } }

        /// <summary>
        /// 返回 true 表示该可视化要求铺满整个窗口（含顶栏和悬浮播放胶囊背后的区域，消除上下黑边，
        /// 并让顶栏/胶囊的液态玻璃折射到真实画面），且画布按物理像素 1:1 渲染。
        /// 默认 false 保持原有舞台区域与逻辑坐标行为，不影响其它插件。
        /// 提示：为了插件在旧版本宿主上也能直接加载，新插件请改用「普通公开 bool VizFullBleed 属性」
        /// 声明（不要 override 本成员），宿主会通过反射识别。
        /// </summary>
        public virtual bool VizFullBleed { get { return false; } }

        /// <summary>
        /// 画一帧。id 是 VizIds 里的某一项（同一个插件可以提供多个模式）。
        /// g 是已经清好底的画布，w/h 是画布尺寸。
        /// </summary>
        public virtual void VizPaint(string id, Graphics g, int w, int h, VizFrame frame) { }

        /// <summary>
        /// 可视化鼠标交互：坐标是当前可视化画布内的局部坐标（左上原点）。
        /// 返回 true 表示已消费该事件，宿主不会再触发页面点击/滚动等其它逻辑。
        /// 默认不处理，不影响只做展示的动态壁纸类模式。
        /// </summary>
        public virtual bool VizMouseDown(string id, int x, int y) { return false; }
        public virtual bool VizMouseMove(string id, int x, int y) { return false; }
        public virtual bool VizMouseUp(string id, int x, int y) { return false; }
        public virtual bool VizMouseWheel(string id, int x, int y, int delta) { return false; }
        /// <summary>双击可视化画布：用于视角/缩放回正等复位操作；返回 true 表示已消费。</summary>
        public virtual bool VizMouseDoubleClick(string id, int x, int y) { return false; }

        /// <summary>
        /// 叠在界面上层的绘制（不会盖住播放控制条）。用来做角落 HUD、毛玻璃卡片之类。
        /// 默认什么都不画。
        /// </summary>
        public virtual void PaintOverlay(Graphics g, Rectangle area, VizFrame frame) { }

        /// <summary>每帧回调（约 15-30fps）。做计时、状态机用。</summary>
        public virtual void Tick(double dt) { }
    }

    // =====================================================================
    //  扩展点：插件按需实现下列任意接口，PluginManager 会自动识别能力。
    //  一个插件可以同时实现多个接口 —— 想做什么就实现什么，没实现的就不生效。
    // =====================================================================

    /// <summary>自定义页面/视图。会给一个整块画布，自己画自己的界面。</summary>
    public interface IViewPlugin
    {
        string[] ViewIds { get; }
        string[] ViewNames { get; }
        void PaintView(string id, Graphics g, Rectangle area, VizFrame frame);
        /// <summary>鼠标点击，返回 true 表示已消费（宿主不再处理）。</summary>
        bool OnViewClick(string id, int x, int y, int button);   // button: 0=左 1=右 2=中
    }

    /// <summary>音乐数据源（一个新的音乐平台）。</summary>
    public interface ISourcePlugin
    {
        string SourceId { get; }
        string SourceName { get; }
        /// <summary>该源的主题色。</summary>
        Color SourceColor { get; }
        List<Song> Search(string keyword, int limit);
        /// <summary>解析可播放地址，失败返回 null。</summary>
        string ResolveStreamUrl(Song song);
    }

    /// <summary>
    /// 登录/鉴权。宿主会把扫码或浏览器回跳拿到的 payload 原样交给插件。
    /// 具体怎么登录（二维码、OAuth、cookie 粘贴）都由插件自己决定。
    /// </summary>
    public interface IAuthPlugin
    {
        string AuthId { get; }
        string AuthName { get; }
        bool IsLoggedIn { get; }
        /// <summary>返回一个要展示/跳转的登录地址，不需要返回 null。</summary>
        string LoginUrl();
        /// <summary>宿主拿到登录结果后回调；payload 格式由插件自己定。</summary>
        void OnLoginResult(string payload);
        /// <summary>退出登录。</summary>
        void Logout();
        /// <summary>登录状态变化时宿主会重绘；插件主动通知用 Host.Invalidate()。</summary>
    }

    /// <summary>命令/快捷键。会出现在插件页的命令列表里，也可以绑定快捷键。</summary>
    public interface ICommandPlugin
    {
        string[] CommandIds { get; }
        string[] CommandNames { get; }
        /// <summary>
        /// 每个命令的快捷键，和 CommandIds 一一对应。
        /// 格式如 "Ctrl+Alt+R"、"Alt+1"、"F8"，空字符串表示不绑快捷键。
        /// 宿主只认 Ctrl / Alt / Shift 三个修饰键 + 一个主键。
        /// </summary>
        string[] CommandKeys { get; }
        void Execute(string commandId);
    }

    /// <summary>音频后处理。样本是交错 float（-1..1），可以直接改。</summary>
    public interface IDspPlugin
    {
        /// <summary>处理一块音频。channels 是声道数。</summary>
        void Process(float[] samples, int channels);
    }

    /// <summary>主题/皮肤。返回 null 表示不覆盖该项。</summary>
    public interface IThemePlugin
    {
        Color? Background { get; }
        Color? Card { get; }
        Color? Text { get; }
        Color? Accent { get; }
        /// <summary>圆角半径，负值表示不覆盖。</summary>
        float CornerRadius { get; }
    }

    /// <summary>一个已加载插件的运行时记录。</summary>
    /// <summary>插件提供的一条命令（插件页展示 + 快捷键绑定用）。</summary>
    public sealed class PluginCommand
    {
        public string Id;
        public string Name;
        public string Key;
        public ICommandPlugin Handler;
    }

    public sealed class PluginEntry
    {
        public MVPluginBase Instance;
        public MVPluginAttribute Meta;
        public string AssemblyPath;
        public string Error;
        public bool Ok;
        /// <summary>用户开关。关掉的插件保留加载态（.NET 卸不掉程序集），但不参与任何回调。</summary>
        public bool Enabled = true;

        public string Id { get { return Meta == null ? "" : Meta.Id; } }
        public string Name { get { return Meta == null ? "" : Meta.Name; } }
    }

    /// <summary>
    /// 插件加载器。扫描 plugins 目录下的 dll，反射找带 [MVPlugin] 的类并实例化。
    /// 单个插件加载失败只记录错误，不影响其它插件和主程序。
    /// </summary>
    public static class PluginManager
    {
        private static readonly List<PluginEntry> _all = new List<PluginEntry>();
        private static string _root;

        public static List<PluginEntry> All { get { return _all; } }

        /// <summary>插件根目录，默认 %LOCALAPPDATA%\MVPlayerNative\plugins。</summary>
        public static string RootDir
        {
            get
            {
                if (_root == null)
                {
                    _root = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "MVPlayerNative", "plugins");
                }
                return _root;
            }
        }

        /// <summary>
        /// 把分发版自带的插件（exe 同目录 plugins\*.dll）补进用户插件目录。
        /// 只在本地缺同名文件时拷贝——用户自己编译/替换过的插件永远优先，不会被分发包覆盖。
        /// 这样发布出去的就是「解压即用」，不需要用户先跑一遍 build-plugin。
        /// </summary>
        private static void SyncBundled(string targetDir)
        {
            try
            {
                string bundled = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plugins");
                if (!System.IO.Directory.Exists(bundled)) return;
                if (string.Equals(System.IO.Path.GetFullPath(bundled), System.IO.Path.GetFullPath(targetDir),
                                  StringComparison.OrdinalIgnoreCase)) return;

                string[] src = System.IO.Directory.GetFiles(bundled, "*.dll");
                int copied = 0;
                for (int i = 0; i < src.Length; i++)
                {
                    string name = System.IO.Path.GetFileName(src[i]);
                    string dst = System.IO.Path.Combine(targetDir, name);
                    if (System.IO.File.Exists(dst)) continue;
                    try
                    {
                        System.IO.File.Copy(src[i], dst, false);
                        copied++;
                    }
                    catch (Exception ex) { Log.Warn("[plugin] 内置插件拷贝失败 " + name + "：" + ex.Message); }
                }
                if (copied > 0) Log.Info("[plugin] 已从安装目录补充 " + copied + " 个内置插件");
            }
            catch (Exception ex) { Log.Warn("[plugin] 内置插件同步失败：" + ex.Message); }
        }

        /// <summary>应用官网直装留下的待生效插件（plugins\pending\*.dll）。</summary>
        private static void ApplyPending(string targetDir)
        {
            string pend = System.IO.Path.Combine(targetDir, "pending");
            if (!System.IO.Directory.Exists(pend)) return;
            string[] files;
            try { files = System.IO.Directory.GetFiles(pend, "*.dll"); }
            catch (Exception ex)
            {
                Log.Warn("[plugin] 枚举待生效插件失败：" + ex.Message);
                return;
            }
            for (int i = 0; i < files.Length; i++)
            {
                string name = System.IO.Path.GetFileName(files[i]);
                string dst = System.IO.Path.Combine(targetDir, name);
                try
                {
                    System.IO.File.Copy(files[i], dst, true);
                    System.IO.File.Delete(files[i]);
                    Log.Info("[plugin] 已应用官网直装插件：" + name);
                }
                catch (Exception ex)
                {
                    Log.Warn("[plugin] 应用待生效插件失败 " + name + "：" + ex.Message);
                }
            }
        }

        /// <summary>
        /// 加载全部插件。host 是宿主能力实现。
        /// 返回成功加载的数量。
        /// </summary>
        public static int LoadAll(IPluginHost host)
        {
            _all.Clear();
            string dir = RootDir;
            try
            {
                if (!System.IO.Directory.Exists(dir))
                {
                    System.IO.Directory.CreateDirectory(dir);
                    Log.Info("[plugin] 插件目录已创建：" + dir);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[plugin] 插件目录不可用：" + ex.Message);
                return 0;
            }

            // 官网直装时若目标 dll 正被运行中的程序占用，会先写进 pending 子目录；
            // 必须在扫描插件与 SyncBundled 之前覆盖到插件根目录，保证下次启动加载新版本。
            ApplyPending(dir);

            // 分发版自带的插件：exe 同目录 plugins\ 下的 dll。
            // 只补缺失的，绝不覆盖用户自己装/自己编的版本（先到先得，本地优先）。
            SyncBundled(dir);

            string[] files;
            try { files = System.IO.Directory.GetFiles(dir, "*.dll"); }
            catch (Exception ex)
            {
                Log.Warn("[plugin] 枚举插件失败：" + ex.Message);
                return 0;
            }

            int ok = 0;
            // 平台数据源优先加载：主页/恢复播放依赖它们；可视化和工具插件即使慢，
            // 也不应把歌单与取流链路挡在后面。
            Array.Sort(files, delegate(string a, string b)
            {
                int pa = System.IO.Path.GetFileName(a).StartsWith("platform-", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                int pb = System.IO.Path.GetFileName(b).StartsWith("platform-", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                if (pa != pb) return pa.CompareTo(pb);
                return string.CompareOrdinal(a, b);
            });
            // 注意：这里**不要**改成 Parallel.For 并行预加载。
            // 实测冷启动时并行反而更慢（906ms→1500ms）：线程池预热 + 每线程 JIT
            // 的开销远大于 11 个小 DLL 的串行 IO。
            {
            for (int i = 0; i < files.Length; i++)
            {
                string path = files[i];
                try
                {
                    Assembly asm = Assembly.LoadFrom(path);
                    Type[] types = asm.GetTypes();
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty.IsAbstract || !ty.IsClass) continue;
                        if (!typeof(MVPluginBase).IsAssignableFrom(ty)) continue;

                        object[] attrs = ty.GetCustomAttributes(typeof(MVPluginAttribute), false);
                        if (attrs == null || attrs.Length == 0) continue;

                        var e = new PluginEntry();
                        e.AssemblyPath = path;
                        e.Meta = (MVPluginAttribute)attrs[0];
                        try
                        {
                            var inst = (MVPluginBase)Activator.CreateInstance(ty);
                            string data = System.IO.Path.Combine(dir, "data", e.Meta.Id);
                            try { if (!System.IO.Directory.Exists(data)) System.IO.Directory.CreateDirectory(data); }
                            catch { }
                            inst.Load(new HostProxy(host, data));
                            e.Instance = inst;
                            e.Ok = true;
                            ok++;
                            Log.Info("[plugin] 已加载 " + e.Meta.Id + "（" + e.Meta.Name + " v" + e.Meta.Version + "）");
                        }
                        catch (Exception ex2)
                        {
                            e.Error = ex2.Message;
                            Log.Warn("[plugin] 实例化失败 " + ty.FullName + "：" + ex2.Message);
                        }
                        _all.Add(e);
                    }
                }
                catch (Exception ex3)
                {
                    Log.Warn("[plugin] 加载失败 " + System.IO.Path.GetFileName(path) + "：" + ex3.Message);
                }

                // 不要在加载循环里 Application.DoEvents()/泵消息：那会把启动阶段排队的
                // 重回调（封面加载等）提前拉进来同步执行，卡住后面所有插件不加载。
                // 插件本身很小（每个十几毫秒），串行跑完再回到消息循环即可。
            }
            }
            Log.Info("[plugin] 插件加载完成：成功 " + ok + " 个 / 共 " + _all.Count + " 个");
            return ok;
        }

        /// <summary>开关变化后刷新宿主侧的派生数据（可视化模式列表、命令表、叠加层标记）。</summary>
        public static void RefreshAfterToggle()
        {
            try { MVPlayerNative.UI.MainForm.RefreshPresetsFromPlugins(); } catch { }
        }

        private static readonly System.Collections.Generic.HashSet<string> _disabled =
            new System.Collections.Generic.HashSet<string>();

        /// <summary>宿主启动时把上次保存的禁用列表灌进来，必须在 LoadAll 之前调用。</summary>
        public static void SetDisabled(System.Collections.Generic.List<string> ids)
        {
            _disabled.Clear();
            if (ids == null) return;
            for (int i = 0; i < ids.Count; i++)
                if (!string.IsNullOrEmpty(ids[i])) _disabled.Add(ids[i]);
        }

        /// <summary>打开/关闭某个插件。关掉的插件保留加载态，但不再参与任何回调。</summary>
        public static bool SetEnabled(string pluginId, bool on, System.Collections.Generic.List<string> persist)
        {
            PluginEntry hit = null;
            for (int i = 0; i < _all.Count; i++)
                if (_all[i] != null && _all[i].Id == pluginId) { hit = _all[i]; break; }
            if (hit == null) return false;
            hit.Enabled = on;
            if (on) _disabled.Remove(pluginId); else _disabled.Add(pluginId);
            if (persist != null)
            {
                persist.Clear();
                foreach (string d in _disabled) persist.Add(d);
            }
            Log.Info("[plugin] " + (on ? "启用" : "停用") + " " + pluginId);
            return true;
        }

        /// <summary>收集所有插件提供的可视化模式（id / 名称 / 提示 / 所属插件）。</summary>
        public static void CollectViz(List<string> ids, List<string> names, List<string> hints, List<MVPluginBase> owners)
        {
            if (ids == null) return;
            for (int i = 0; i < _all.Count; i++)
            {
                var e = _all[i];
                if (!e.Ok || e.Instance == null || !e.Enabled) continue;
                string[] vIds = null, vNames = null, vHints = null;
                try { vIds = e.Instance.VizIds; } catch { }
                if (vIds == null || vIds.Length == 0) continue;
                try { vNames = e.Instance.VizNames; } catch { }
                try { vHints = e.Instance.VizHints; } catch { }

                for (int k = 0; k < vIds.Length; k++)
                {
                    string vid = vIds[k];
                    if (string.IsNullOrEmpty(vid)) continue;
                    // 内置的 classic 不允许被插件覆盖
                    if (vid == "classic") continue;
                    if (ids.Contains(vid)) continue;
                    ids.Add(vid);
                    if (names != null) names.Add(vNames != null && k < vNames.Length ? vNames[k] : vid);
                    if (hints != null) hints.Add(vHints != null && k < vHints.Length ? vHints[k] : "");
                    if (owners != null) owners.Add(e.Instance);
                }
            }
        }

        /// <summary>按接口类型枚举已加载的插件实例。</summary>
        public static List<T> OfType<T>() where T : class
        {
            var list = new List<T>();
            for (int i = 0; i < _all.Count; i++)
            {
                var e = _all[i];
                if (!e.Ok || e.Instance == null || !e.Enabled) continue;
                T t = e.Instance as T;
                if (t != null) list.Add(t);
            }
            return list;
        }

        /// <summary>看某个插件具备哪些扩展能力，写日志用。</summary>
        public static string CapsOf(MVPluginBase inst)
        {
            if (inst == null) return "";
            var caps = new List<string>();
            if (inst.VizIds != null) caps.Add("可视化");
            if (inst as IViewPlugin != null) caps.Add("界面");
            if (inst as ISourcePlugin != null) caps.Add("数据源");
            if (inst as IAuthPlugin != null) caps.Add("登录");
            if (inst as ICommandPlugin != null) caps.Add("命令");
            if (inst as IDspPlugin != null) caps.Add("音频处理");
            if (inst as IThemePlugin != null) caps.Add("主题");
            if (inst as IGlassSurfacePlugin != null) caps.Add("玻璃面板");
            return caps.Count == 0 ? "（无扩展点）" : string.Join("/", caps.ToArray());
        }

        /// <summary>按 id 找插件实例，找不到返回 null。</summary>
        public static MVPluginBase FindByViz(string id)
        {
            for (int i = 0; i < _all.Count; i++)
            {
                var e = _all[i];
                if (!e.Ok || e.Instance == null || !e.Enabled) continue;
                try
                {
                    string[] vIds = e.Instance.VizIds;
                    if (vIds == null) continue;
                    for (int k = 0; k < vIds.Length; k++)
                        if (vIds[k] == id) return e.Instance;
                }
                catch { }
            }
            return null;
        }

        private static readonly Dictionary<Type, bool> _vizFullBleedTypes = new Dictionary<Type, bool>();

        /// <summary>指定可视化 id 是否声明了整窗物理像素满铺（VizFullBleed）。</summary>
        public static bool VizFullBleed(string id)
        {
            var inst = FindByViz(id);
            if (inst == null) return false;
            // 1) 新版基类虚属性：兼容直接 override 的新插件
            try { if (inst.VizFullBleed) return true; } catch { }
            // 2) 兼容按旧宿主编译的插件：只能用「普通公开 bool VizFullBleed 属性」声明能力
            //    （旧宿主基类里没有这个成员，普通属性不会影响加载；这里按声明类型反射读取，
            //    避免插件编译期引用新 API 导致旧版本宿主 TypeLoadException）。
            Type t = inst.GetType();
            bool hit;
            lock (_vizFullBleedTypes)
            {
                if (_vizFullBleedTypes.TryGetValue(t, out hit)) return hit;
            }
            bool declared = false;
            try
            {
                PropertyInfo pi = t.GetProperty("VizFullBleed", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (pi != null && pi.PropertyType == typeof(bool) && pi.CanRead && pi.GetIndexParameters().Length == 0)
                {
                    object v = pi.GetValue(inst, null);
                    declared = v is bool && (bool)v;
                }
            }
            catch { declared = false; }
            lock (_vizFullBleedTypes) { _vizFullBleedTypes[t] = declared; }
            return declared;
        }

        /// <summary>
        /// 让负责某个可视化模式的插件画一帧背景。
        /// 返回 false 表示没有插件提供这个 id（或绘制抛了异常），调用方该走兜底画面。
        /// </summary>
        public static bool PaintViz(string id, Graphics g, int w, int h, VizFrame frame)
        {
            if (string.IsNullOrEmpty(id) || id == "classic") return false;
            var inst = FindByViz(id);
            if (inst == null) return false;
            try
            {
                if (frame != null) { frame.Width = w; frame.Height = h; }
                inst.VizPaint(id, g, w, h, frame);
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("[plugin] 可视化 " + id + " 绘制异常：" + ex.Message);
                return false;
            }
        }

        /// <summary>把可视化画布内的鼠标事件转交给负责该模式的插件，带异常隔离。</summary>
        public static bool VizMouse(string id, int kind, int x, int y, int delta)
        {
            if (string.IsNullOrEmpty(id) || id == "classic") return false;
            var inst = FindByViz(id);
            if (inst == null) return false;
            try
            {
                switch (kind)
                {
                    case 0: return inst.VizMouseDown(id, x, y);
                    case 1: return inst.VizMouseMove(id, x, y);
                    case 2: return inst.VizMouseUp(id, x, y);
                    case 3: return inst.VizMouseWheel(id, x, y, delta);
                    case 4: return inst.VizMouseDoubleClick(id, x, y);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[plugin] 可视化 " + id + " 交互异常：" + ex.Message);
            }
            return false;
        }

        /// <summary>有没有插件实现了叠加层（每帧查一次列表太浪费，缓存起来）。</summary>
        public static bool HasOverlays
        {
            get
            {
                for (int i = 0; i < _all.Count; i++)
                {
                    // 必须同时判断 Enabled：PaintOverlays 只画启用的插件，
                    // 否则用户禁用时钟后，宿主仍会按“有叠加层”预留避让空间。
                    if (_all[i].Ok && _all[i].Instance != null && _all[i].Enabled) return true;
                }
                return false;
            }
        }

        /// <summary>调用所有插件的 PaintOverlay。</summary>
        public static void PaintOverlays(Graphics g, Rectangle area, VizFrame frame)
        {
            for (int i = 0; i < _all.Count; i++)
            {
                var e = _all[i];
                if (!e.Ok || e.Instance == null || !e.Enabled) continue;
                try { e.Instance.PaintOverlay(g, area, frame); }
                catch (Exception ex) { Log.Warn("[plugin] " + e.Id + " PaintOverlay 异常：" + ex.Message); }
            }
        }

        /// <summary>有没有启用中的玻璃面板插件（顶栏采样背景铺展判断用）。</summary>
        public static bool HasGlassSurface
        {
            get
            {
                for (int i = 0; i < _all.Count; i++)
                {
                    var e = _all[i];
                    if (e.Ok && e.Instance != null && e.Enabled && e.Instance is IGlassSurfacePlugin) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// 请玻璃面板插件绘制一个玻璃面（顶栏 / 播放胶囊 / 抽屉 / 搜索下拉 / 头像菜单）。
        /// 没有启用中的插件处理时返回 false，宿主走原来的实底绘制。
        /// </summary>
        public static bool PaintGlass(Graphics g, Bitmap frame, GlassSurface surface)
        {
            if (g == null || frame == null || surface == null) return false;
            for (int i = 0; i < _all.Count; i++)
            {
                var e = _all[i];
                if (!e.Ok || e.Instance == null || !e.Enabled) continue;
                var p = e.Instance as IGlassSurfacePlugin;
                if (p == null) continue;
                try
                {
                    if (p.PaintGlass(g, frame, surface)) return true;
                }
                catch (Exception ex) { Log.Warn("[plugin] " + e.Id + " PaintGlass 异常：" + ex.Message); }
            }
            return false;
        }

        // ---------------- 插件管理页要用的几个方法 ----------------

        /// <summary>列出插件目录里所有 dll（不管加载成功没）。</summary>
        public static List<string> ScanFiles()
        {
            var list = new List<string>();
            try
            {
                string dir = RootDir;
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                string[] files = System.IO.Directory.GetFiles(dir, "*.dll");
                for (int i = 0; i < files.Length; i++) list.Add(files[i]);
            }
            catch (Exception ex)
            {
                Log.Warn("[plugin] 扫描插件目录失败：" + ex.Message);
            }
            return list;
        }

        /// <summary>
        /// 导入插件：把一个 dll 复制进插件目录。返回目标路径，失败返回 null。
        /// 注意：.NET 无法卸载已加载的程序集，导入后必须重启程序才生效。
        /// </summary>
        public static string Import(string sourceDll)
        {
            if (string.IsNullOrEmpty(sourceDll) || !System.IO.File.Exists(sourceDll)) return null;
            try
            {
                string dir = RootDir;
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                string name = System.IO.Path.GetFileName(sourceDll);
                string dst = System.IO.Path.Combine(dir, name);
                if (System.IO.File.Exists(dst)) System.IO.File.Delete(dst);
                System.IO.File.Copy(sourceDll, dst, true);
                Log.Info("[plugin] 已导入 " + name + " → " + dst);
                return dst;
            }
            catch (Exception ex)
            {
                Log.Warn("[plugin] 导入失败：" + ex.Message);
                return null;
            }
        }

        /// <summary>删除某个插件的 dll。返回是否成功。同理需要重启。</summary>
        public static bool Remove(string pluginId)
        {
            if (string.IsNullOrEmpty(pluginId)) return false;
            string path = null;
            for (int i = 0; i < _all.Count; i++)
            {
                if (_all[i].Id == pluginId) { path = _all[i].AssemblyPath; break; }
            }
            if (path == null) return false;
            try
            {
                System.IO.File.Delete(path);
                Log.Info("[plugin] 已删除 " + pluginId + "（" + path + "）");
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("[plugin] 删除失败（dll 可能被占用，重启后再删）：" + ex.Message);
                return false;
            }
        }

        // ---------------- 命令 / 快捷键 ----------------

        /// <summary>收集所有插件命令（插件页展示用）。</summary>
        public static List<PluginCommand> CollectCommands()
        {
            var list = new List<PluginCommand>();
            var cmds = OfType<ICommandPlugin>();
            for (int i = 0; i < cmds.Count; i++)
            {
                var c = cmds[i];
                string[] ids = null, names = null, keys = null;
                try { ids = c.CommandIds; names = c.CommandNames; keys = c.CommandKeys; } catch { }
                if (ids == null) continue;
                for (int k = 0; k < ids.Length; k++)
                {
                    var item = new PluginCommand();
                    item.Id = ids[k];
                    item.Name = (names != null && k < names.Length) ? names[k] : ids[k];
                    item.Key = (keys != null && k < keys.Length) ? keys[k] : "";
                    item.Handler = c;
                    list.Add(item);
                }
            }
            return list;
        }

        /// <summary>
        /// 按键是否命中某个插件命令；命中就执行并返回 true。
        /// key 是 Keys 枚举值，宿主传进来。
        /// </summary>
        public static bool TryRunKey(Keys key, bool ctrl, bool alt, bool shift)
        {
            var list = CollectCommands();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.IsNullOrEmpty(list[i].Key)) continue;
                if (!KeyMatches(list[i].Key, key, ctrl, alt, shift)) continue;
                try { list[i].Handler.Execute(list[i].Id); }
                catch (Exception ex) { Log.Warn("[plugin] 命令 " + list[i].Id + " 执行失败：" + ex.Message); }
                return true;
            }
            return false;
        }

        private static bool KeyMatches(string spec, Keys key, bool ctrl, bool alt, bool shift)
        {
            if (string.IsNullOrEmpty(spec)) return false;
            bool wantCtrl = false, wantAlt = false, wantShift = false;
            string main = spec;
            string[] parts = spec.Split('+');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string p = parts[i].Trim().ToLowerInvariant();
                if (p == "ctrl" || p == "control") wantCtrl = true;
                else if (p == "alt") wantAlt = true;
                else if (p == "shift") wantShift = true;
            }
            main = parts[parts.Length - 1].Trim();
            if (wantCtrl != ctrl || wantAlt != alt || wantShift != shift) return false;
            try
            {
                Keys want = (Keys)Enum.Parse(typeof(Keys), main, true);
                return want == key;
            }
            catch { return false; }
        }

        /// <summary>把所有插件的能力写进日志，方便用户确认插件有没有被认出来。</summary>
        public static void LogSummary()
        {
            if (_all.Count == 0)
            {
                Log.Info("[plugin] 没有发现插件。把编译好的 dll 放进：" + RootDir);
                return;
            }
            for (int i = 0; i < _all.Count; i++)
            {
                var e = _all[i];
                if (!e.Ok) { Log.Warn("[plugin] " + System.IO.Path.GetFileName(e.AssemblyPath) + " 未启用：" + e.Error); continue; }
                string viz = "";
                try
                {
                    string[] vIds = e.Instance.VizIds;
                    if (vIds != null && vIds.Length > 0) viz = "，可视化：" + string.Join(",", vIds);
                }
                catch { }
                Log.Info("[plugin] " + e.Id + " / " + e.Name + "（" + e.AssemblyPath + "）" + viz);
            }
        }

        /// <summary>
        /// 把宿主包装一层：plugin 抛异常时不冒泡到宿主。
        /// </summary>
        private sealed class HostProxy : IPluginHost
        {
            private readonly IPluginHost _inner;
            private readonly string _dataDir;

            public HostProxy(IPluginHost inner, string dataDir)
            {
                _inner = inner;
                _dataDir = dataDir;
            }

            public string DataDir { get { return _dataDir; } }
        public int PlayedCount { get { try { return _inner.PlayedCount; } catch { return 0; } } }
        public double PlayedSeconds { get { try { return _inner.PlayedSeconds; } catch { return 0; } } }
        public double MemoryMB { get { try { return _inner.MemoryMB; } catch { return 0; } } }
            public Song NowPlaying { get { try { return _inner.NowPlaying; } catch { return null; } } }
            public double PositionSec { get { try { return _inner.PositionSec; } catch { return 0; } } }
            public float Volume { get { try { return _inner.Volume; } catch { return 0; } } }
            public bool IsPlaying { get { try { return _inner.IsPlaying; } catch { return false; } } }
            public void Play(Song song) { try { _inner.Play(song); } catch (Exception ex) { MVPlayerNative.Core.Log.Warn("[plugin] Play：" + ex.Message); } }
            public void TogglePause() { try { _inner.TogglePause(); } catch (Exception ex) { MVPlayerNative.Core.Log.Warn("[plugin] TogglePause：" + ex.Message); } }
            public void Next() { try { _inner.Next(); } catch (Exception ex) { MVPlayerNative.Core.Log.Warn("[plugin] Next：" + ex.Message); } }
            public void Prev() { try { _inner.Prev(); } catch (Exception ex) { MVPlayerNative.Core.Log.Warn("[plugin] Prev：" + ex.Message); } }
            public void SetVolume(float v) { try { _inner.SetVolume(v); } catch (Exception ex) { MVPlayerNative.Core.Log.Warn("[plugin] SetVolume：" + ex.Message); } }
            public List<Song> Search(string keyword) { try { return _inner.Search(keyword); } catch (Exception ex) { MVPlayerNative.Core.Log.Warn("[plugin] Search：" + ex.Message); return null; } }
            public void Toast(string message) { try { _inner.Toast(message); } catch { } }
            public void Invalidate() { try { _inner.Invalidate(); } catch { } }
            public Settings St { get { try { return _inner.St; } catch { return null; } } }
            public void RegisterPlatform(MVPlayerNative.Platforms.IPlatform p)
            {
                try { _inner.RegisterPlatform(p); }
                catch (Exception ex) { MVPlayerNative.Core.Log.Warn("[plugin] RegisterPlatform：" + ex.Message); }
            }
            public void Log(string message) { MVPlayerNative.Core.Log.Info("[plugin] " + (message == null ? "" : message)); }
            public float[] PollCloud() { try { return _inner.PollCloud(); } catch { return null; } }
            public int CloudCount { get { try { return _inner.CloudCount; } catch { return 0; } } }
        }
    }
}
