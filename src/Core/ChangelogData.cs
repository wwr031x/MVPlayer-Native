// ChangelogData.cs - 应用内「更新日志 / 公告」的内置数据（离线兜底）。
// 在线时会优先合并 GitHub Releases 的正式说明；这里保证没网或接口不可用时也有完整内容可看。
using System;
using System.Collections.Generic;

namespace MVPlayerNative.Core
{
    /// <summary>一条官方公告。</summary>
    public sealed class AppAnnouncement
    {
        public string Date;
        public string Tag;
        public string Title;
        public string Body;
    }

    /// <summary>更新日志中的一行：Bullet=true 为列表项，false 为小标题。</summary>
    public sealed class ChangelogLine
    {
        public bool Bullet;
        public string Text;

        public ChangelogLine(bool bullet, string text)
        {
            Bullet = bullet;
            Text = text;
        }
    }

    /// <summary>一个版本的更新日志。</summary>
    public sealed class ChangelogEntry
    {
        public string Version;
        public string Date;
        public string Title;
        public List<ChangelogLine> Lines = new List<ChangelogLine>();
    }

    public static class ChangelogData
    {
        // 最新公告排在最前。
        public static readonly AppAnnouncement[] Announcements = new AppAnnouncement[]
        {
            new AppAnnouncement
            {
                Date = "2026-12-28",
                Tag = "版本",
                Title = "MVPlayer v1.0.11 更新说明",
                Body = "新增开源插件「官方主题 · 液态玻璃」：基于 Kyant0/AndroidLiquidGlass 的实时折射效果，顶栏、底部播放胶囊、右侧播放列表抽屉、搜索下拉与头像菜单全部换成可透出背景的液态玻璃面板，并带按压回弹与按压高光；所有玻璃面板改为由插件提供，可在插件管理中即时开关（关闭后回退磨砂实底），也可在官网官方插件中心一键直装或单独下载 DLL。官网官方插件中心同步升级为 10 个官方插件、主题与叠加分类 3 个。"
            },
            new AppAnnouncement
            {
                Date = "2026-12-28",
                Tag = "版本",
                Title = "MVPlayer v1.0.9 更新说明",
                Body = "本次更新重点升级音质：四平台优先获取最高可用音质，新增低音质后优化 DSP，并上线内置 AI 音质重制（实验）——无需配置 Python，后台将 128k 等有损音源重制为 48kHz/24bit FLAC 缓存，首播不等待、缓存命中自动播放。同步修复连续拖动进度条死机、关闭重开无声与回声、蓝牙媒体键和切歌快捷键失效、更新日志弹窗卡顿等问题，并完善高音质取流失败自动降档重试。"
            },
            new AppAnnouncement
            {
                Date = "2026-12-27",
                Tag = "版本",
                Title = "MVPlayer v1.0.8 更新说明",
                Body = "本次更新新增 Folia 风格「镜台」可视化模式：点云立方体 / 圆柱 / 圆环 / 三角晶体与巨幅三维歌词在深空穿行，镜头按句推拉环绕，当前字逐字点亮并带辉光与上浮残影。同步修复重新登录后每日推荐不刷新、退出登录重启后登录态恢复、播放无声与回声、可视化面板等多处界面重叠；新增主页 / 播放页 / 抽屉过渡动画，优化 3D 舞台封面架连续切歌卡顿。"
            },
            new AppAnnouncement
            {
                Date = "2026-12-26",
                Tag = "版本",
                Title = "MVPlayer v1.0.7 更新说明",
                Body = "本次更新新增整窗等比缩放：拖动窗口右下角握把或窗口边缘改变大小时，标题栏、页面、设置面板、按钮图标与全部文字字体都会按同一比例放大或缩小；同时适配鼠标点击、滚轮、搜索框与拖动条命中，播放页与全屏画面也保持清晰等比显示。"
            },
            new AppAnnouncement
            {
                Date = "2026-12-26",
                Tag = "版本",
                Title = "MVPlayer v1.0.6 更新说明",
                Body = "本次更新加入应用内「更新日志 / 公告」与启动自动检查更新：每次打开软件都会自动检查 GitHub 新版本，发现更新时可直接查看说明并一键下载安装。同时修复部分网络下更新下载失败的问题，自动切换可用线路并校验文件完整性。"
            },
            new AppAnnouncement
            {
                Date = "2026-12-24",
                Tag = "平台",
                Title = "汽水音乐已正式接入",
                Body = "支持扫码登录，歌单、搜索、播放、歌词全链路可用；可在登录面板选择汽水音乐扫码或粘贴 Cookie 登录。"
            },
            new AppAnnouncement
            {
                Date = "2026-12-24",
                Tag = "插件",
                Title = "官方插件支持一键直装",
                Body = "官网「官方插件」页按分类展示全部官方插件，点击即可通过 mvplayer:// 协议直装到 MVPlayer，也可以在软件内导入插件。"
            }
        };

        // 内置更新日志（新版本在前）；在线时会用 GitHub Release 说明替换同版本条目。
        public static readonly ChangelogEntry[] Entries = new ChangelogEntry[]
        {
            Make("1.0.11", "2026-12-28", "液态玻璃插件化与官方插件中心同步",
                "新增新插件扩展点 IGlassSurfacePlugin 与玻璃面数据结构 GlassSurface：宿主把当前帧缓冲与每个玻璃面的位置 / 圆角 / 染色 / 按压 / 透明度交给插件，插件可返回自定义渲染替代默认面板底",
                "新增官方插件「官方主题 · 液态玻璃」（official-liquid-glass）：移植 Kyant0/AndroidLiquidGlass 的实时折射玻璃效果，覆盖顶栏胶囊、底部播放胶囊、右侧抽屉、搜索下拉与头像菜单，支持按压高光与欠阻尼回弹",
                "所有玻璃面板统一由插件绘制，无插件或插件停用时自动回退磨砂实底；插件管理页新增「玻璃面板」能力标签，支持运行时即时开启 / 关闭",
                "官网官方插件中心同步上架液态玻璃插件，插件总数升级为 10 个、主题与叠加分类 3 个，支持 mvplayer://install-plugin?id=official-liquid-glass 一键直装与单独下载 DLL",
                "官方插件清单与 SHA-256 校验表更新；旧版 v1.0.10 及更早客户端需升级至 v1.0.11 才支持液态玻璃扩展点"),
            Make("1.0.9", "2026-12-28", "高音质取流、低音质后优化与 AI 音质重制",
                "四平台高音质取流：网易云 / QQ / 酷狗 / 汽水优先请求最高可用音质，歌单与日推同步缓存高音质 hash；播放失败自动按 auto / lossless → higher → standard 降档重取",
                "新增低音质后优化：对 128k 等有损低码率在线流做谐波补偿、空气感、低频修复与微展宽，无损 FLAC / Hi-Res 自动直通不改原音，可在设置中开关",
                "AI 音质重制（实验版）落地：内置 Python 运行时与 Overtone small 权重，无需手动配置；后台 3 线程低优先级生成 48kHz/24bit FLAC 缓存，首播原音源不等待、再次播放自动命中缓存，并显示重制进度百分比",
                "修复连续点击进度条调整进度导致死机：后台合并 seek 队列并安全重建解码器",
                "修复关闭软件再打开无声与回声：启动及 seek 先定位再 Flush 并重试，清理异常音量路径",
                "接入 SMTC 系统媒体传输控制：修复蓝牙媒体键无法控制上一首 / 下一首 / 暂停，并支持自定义键盘切歌快捷键与 Ctrl+←/→ 切歌",
                "优化更新日志 / 公告界面卡顿：缓存布局与远端 Release 180 秒，移除整窗透明动画，打开时暂停主窗口渲染",
                "官方插件安装源切换至 mvplayer.localhost.cc，并同步最新平台插件与 SHA-256 校验清单"),
            Make("1.0.8", "2026-12-27", "镜台可视化、日推刷新与全量体验修复",
                "新增 MuseViz「镜台」可视化（Folia diorama 风格）：点云立方体 / 圆柱 / 圆环 / 三角晶体与深蓝几何背景，巨幅单行歌词沿三维走廊穿行；镜头按句在推近、拉远、环绕、横移、升降、摆动间平滑跟随运镜",
                "镜台模式当前句按卡拉 OK 逐字点亮并带当前字辉光与上浮残影，邻句按景深淡入淡出，点云几何体随节拍呼吸与辉光；原线框版「棱台」已替换为镜台",
                "修复重新登录后每日推荐不刷新：退出登录时清理该平台主页与日推缓存，登录成功后强制刷新；移除网易云日推重复请求分支与缓存回写续期，避免旧内容反复命中",
                "修复退出登录后再次启动软件又恢复登录态的问题：退出时彻底清除对应平台登录态并持久化",
                "修复播放无声与重复回声问题，完善输出设备 / 蓝牙切换时的播放链路重建",
                "全量排查并修复界面重叠：可视化抽屉标题与当前模式、头像菜单与设置面板、队列与调音台抽屉越过播放条、主页每日推荐被播放条遮挡、模式切换面板文字重叠等",
                "增强过渡动画：主页 / 播放页切换、抽屉展开收起、弹窗与列表切换更顺滑，过渡观感向安卓端 MVPlayer 靠齐",
                "优化 3D 舞台封面架连续切歌性能，减少快速切歌时的卡顿与封面占位闪烁"),
            Make("1.0.7", "2026-12-26", "整窗等比缩放（含字体）",
                "拖动窗口右下角握把或窗口边缘调整大小时，整个界面按同一比例等比放大 / 缩小，标题、卡片、播放条、设置抽屉、3D 舞台与播放页布局同步缩放",
                "全部自绘文字、图标、按钮与字体大小随窗口等比变化；搜索框等原生控件同步放大位置与字号",
                "右下角新增可视化缩放握把，提示可直接拖拽缩放；全屏模式下自动隐藏",
                "鼠标点击、悬停、滚轮、进度条 / 音量 / 均衡器拖动与搜索框命中坐标全部按缩放比例换算",
                "离屏缓冲按实际客户区像素绘制后 1:1 上屏，放大后的文字与图形保持清晰；更新日志 / 公告弹窗与首次启动引导同步适配等比缩放"),
            Make("1.0.6", "2026-12-26", "更新日志与启动自动检查更新",
                "新增「更新日志 / 公告」：设置 → 关于可查看官方公告、版本历史与在线同步的 Release 说明",
                "每次启动自动检查 GitHub 新版本；发现更新时展示更新内容，可直接在应用内下载并重启安装",
                "启动检查带超时与静默失败保护：离线或接口异常时不打断启动与播放",
                "修复应用内更新下载失败：GitHub 直连不稳定时自动切换镜像线路，并按官方 SHA-256 校验安装包完整性；全部线路失败时可一键打开 GitHub Release 手动下载",
                "清理旧版节日彩蛋相关代码与资源，精简程序"),
            Make("1.0.5", "2026-12-24", "全屏按钮与官方插件中心",
                "顶栏右上角新增独立全屏按钮，支持 Esc / F11 退出全屏",
                "官网新增「官方插件」分类页，支持 mvplayer:// 协议一键直装与单独下载 dll",
                "优化启动阶段插件加载：9 个插件约 250ms 全部加载完成"),
            Make("1.0.4", "2026-12-24", "十段均衡器与 MuseViz 模式修复",
                "十段均衡器在自渲染 waveOut 输出链路实时生效，修复系数重置与回退粘滞问题",
                "MuseViz 歌词完整显示；自定义歌词颜色统一作用于 3D 舞台与全部歌词模式",
                "Mineradio 封面拖动方向与灵敏度修复，双击回正；莫比乌斯环接入节拍驱动并支持双击回正"),
            Make("1.0.3", "2026-12-24", "汽水音乐接入与歌词零等待",
                "汽水音乐扫码 / Cookie 登录，歌单、搜索、播放、歌词全链路可用",
                "歌词内存 + 磁盘持久缓存、共享取词去重与后台预热，切歌时歌词即时显示",
                "新增 MuseViz 可视化模式与滚动歌词；修复搜索记录与播放模式交互"),
            Make("1.0.2", "2026-12-15", "修复应用内更新资产解析",
                "修复 GitHub Release 的 assets 数组反序列化问题，应用内可直接下载并自动替换安装"),
            Make("1.0.1", "2026-12-15", "稳定性更新",
                "修复 waveOut 输出设备切换相关问题，完善均衡器、解码器与播放回退路径",
                "优化 QQ / 酷狗 / 汽水登录与 Cookie 粘贴流程，补充登录界面处理"),
            Make("1.0.0", "2026-12-14", "首个公开测试版",
                "四平台搜索与主页推荐、歌单架、播放队列、3D 舞台与逐字歌词",
                "输出设备切换、蓝牙提示、全局媒体键、本地偏好推荐与无限连播")
        };

        private static ChangelogEntry Make(string version, string date, string title, params string[] bullets)
        {
            var e = new ChangelogEntry();
            e.Version = version;
            e.Date = date;
            e.Title = title;
            for (int i = 0; i < bullets.Length; i++)
                e.Lines.Add(new ChangelogLine(true, bullets[i]));
            return e;
        }
    }
}