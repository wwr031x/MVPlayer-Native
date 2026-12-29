// 配置持久化：%LOCALAPPDATA%\MVPlayerNative\settings.json
// 保存：设置项 / 各平台登录态 / 播放队列 / 续播位置 / EQ / 视觉预设。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace MVPlayerNative.Core
{
    /// <summary>EQ 设备适配档案：按热门蓝牙耳机/音箱的已知频响缺陷给出一条温和的修正曲线。</summary>
    public sealed class EqDeviceProfile
    {
        public string Id;
        public string Name;
        public string Defect;       // 一句话缺陷，显示在调音台状态行
        public string Detail;       // 完整修正说明，作为菜单提示
        public float[] Bands;       // 10 段，对应 EqState.Freqs
        public string[] Keywords;   // 已归一化（小写、去分隔符）的输出设备名关键词
    }

    public sealed partial class EqState
    {
        public const int CurrentVersion = 2;  // v2：精简预设 + 重新校准低音预设曲线（防叠加过猛嗡嗡）
        public int Version = CurrentVersion;
        public bool Enabled;
        public float Preamp;                 // dB，-12..+12
        public float[] Bands = new float[10];// 各段增益 dB，-12..+12
        public string Preset = "平直";
        public string DeviceProfile = "";    // 设备适配 id；空 = 未使用

        public static readonly int[] Freqs = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };

        // 只保留最常用的 10 个预设（5 列 × 2 行）；去掉与场景重复、低频过猛或很少用到的预设。
        // 低频预设经过重叠响应校准（31/62/125Hz 同时提升会叠加），峰值控制在约 +4.5dB，避免发闷嗡嗡。
        public static readonly Dictionary<string, float[]> Presets = new Dictionary<string, float[]>
        {
            { "平直",   new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 } },
            { "流行",   new float[] { -1, 0, 1, 2, 3, 3, 2, 0, -1, -1 } },
            { "摇滚",   new float[] { 2, 2, 1.5f, 0, -1, -1, 0, 1.5f, 2.5f, 3 } },
            { "人声",   new float[] { -2, -2, -1, 1, 3, 4, 4, 2, 0, -2 } },
            { "低音增强", new float[] { 3, 3.5f, 2.5f, 1, 0, 0, 0, 0, 0, 0 } },
            { "高音增强", new float[] { 0, 0, 0, 0, 0, 1, 2, 3, 4, 5 } },
            { "电子",   new float[] { 2.5f, 2, 0.5f, 0, -0.5f, 1, 0, 1.5f, 2.5f, 3 } },
            { "古典",   new float[] { 2, 1.5f, 1, 0, 0, 0, -0.5f, 1, 1.5f, 2 } },
            { "爵士",   new float[] { 2, 1.5f, 1, 1.5f, -0.5f, -0.5f, 0, 0.5f, 1.5f, 2 } },
            { "民谣",   new float[] { -1, -0.5f, 0, 1, 2, 2, 1.5f, 1, 0, -1 } },
        };

        /// <summary>旧版预设（已删或改名）迁移到保留预设，避免升级后继续使用旧的过猛低频曲线。</summary>
        public static string MigratePresetName(string oldName)
        {
            if (string.IsNullOrEmpty(oldName)) return "";
            if (Presets.ContainsKey(oldName)) return oldName;
            switch (oldName)
            {
                case "flat": return "平直";
                case "重低音": return "低音增强";
                case "原声": return "民谣";
                case "深夜":
                case "深夜人声": return "人声";
                case "派对":
                case "嘻哈": return "电子";
                case "金属": return "摇滚";
                case "柔和":
                case "轻音乐": return "古典";
                case "车载":
                case "耳机":
                case "外放": return "平直";
                default: return "";
            }
        }

        public EqState Clone() { return (EqState)MemberwiseClone(); }
    }

    public sealed class Settings
    {
        // ---- 播放 ----
        public double Volume = 0.85;
        public PlayMode Mode = PlayMode.List;
        public bool FadeOnSwitch = true;

        // ---- 视觉 ----
        public string Preset = "cover";
        public bool BreathLight = true;       // 呼吸灯
        public bool Glass = true;             // 液态玻璃
        public bool BeatViz = true;           // 节拍驱动
        public string BootStyle = "3d";       // 启动动画：3d / ring / none

        // ---- 视觉调节 ----
        public int AudioBackend = 2;    // 0=内置(WPF MediaPlayer) 1=WASAPI(实验) 2=waveOut(winmm 自渲染，支持 EQ)
        public int OutputDeviceId = -1; // -1=系统默认输出；否则为 waveOut 设备索引
        /// <summary>被用户关掉的插件 id，重启后保持关闭。</summary>
        public List<string> DisabledPlugins = new List<string>();
        public int FpsCap = 30;               // 帧率上限：30 / 60
        public string LyricColorHex = "#7fd8ff"; // 歌词颜色
        // 自定义背景：本地图片或视频的绝对路径。空 = 用当前歌曲封面当背景。
        public string CustomBgPath = "";
        public string LyricPos = "center";    // 7.12 歌词位置：center/left/right/top/bottom
        public double LyricX = 0;             // 7.12 位置微调 X：-100..100（应用时夹到 ±62）
        public double LyricY = 0;             // 7.12 位置微调 Y：-100..100（应用时夹到 ±48）

        // 取值域
        public static readonly string[] LyricPosIds = { "center", "left", "right", "top", "bottom" };

        public const string DefaultLyricColorHex = "#7fd8ff";

        // ---- 换算（歌词绘制直接取用）----
        public string LyricPosId { get { return NormalizeChoice(LyricPos, LyricPosIds, "center"); } }

        /// <summary>歌词颜色。</summary>
        public Color LyricColor
        {
            get { return ParseHex(LyricColorHex, Color.FromArgb(0x7f, 0xd8, 0xff)); }
        }

        /// <summary>歌词高亮色：本色向白色提亮 72%（Electron --ly-hi = v + (255-v)*0.72）。</summary>
        public Color LyricHiColor
        {
            get
            {
                Color c = LyricColor;
                return Color.FromArgb(c.A,
                    (int)(c.R + (255 - c.R) * 0.72),
                    (int)(c.G + (255 - c.G) * 0.72),
                    (int)(c.B + (255 - c.B) * 0.72));
            }
        }

        /// <summary>歌词 X 微调（已夹到 ±62）。</summary>
        public double LyricXClamped { get { return Clamp(LyricX, -62, 62); } }

        /// <summary>歌词 Y 微调（已夹到 ±48）。</summary>
        public double LyricYClamped { get { return Clamp(LyricY, -48, 48); } }

        /// <summary>把任意字符串收敛到 ids 里的某一项（大小写不敏感），否则返回 fallback。</summary>
        public static string NormalizeChoice(string v, string[] ids, string fallback)
        {
            if (!string.IsNullOrEmpty(v) && ids != null)
            {
                string s = v.Trim();
                for (int i = 0; i < ids.Length; i++)
                    if (string.Equals(ids[i], s, StringComparison.OrdinalIgnoreCase)) return ids[i];
            }
            return fallback;
        }

        /// <summary>#rrggbb / rrggbb / #rgb 解析；失败返回 fallback。</summary>
        public static Color ParseHex(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            string s = hex.Trim();
            if (s.Length > 0 && s[0] == '#') s = s.Substring(1);
            if (s.Length == 3) s = new string(new char[] { s[0], s[0], s[1], s[1], s[2], s[2] });
            if (s.Length != 6) return fallback;
            int v;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return fallback;
            return Color.FromArgb(255, (v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
        }

        /// <summary>Color → "#rrggbb"。</summary>
        public static string FormatHex(Color c)
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0:x2}{1:x2}{2:x2}", c.R, c.G, c.B);
        }

        /// <summary>把任意颜色串规整成 "#rrggbb"（失败用默认 #7fd8ff）。</summary>
        public static string NormalizeHex(string hex)
        {
            Color c = ParseHex(hex, Color.Empty);
            if (c.IsEmpty) return DefaultLyricColorHex;
            return FormatHex(c);
        }


        // ---- 行为 ----
        public bool ResumeLast = true;        // 续播记忆
        public bool AutoTheme = true;         // 随封面取色
        public bool DesktopLyric = false;
        public int DesktopLyricX = -1;
        public int DesktopLyricY = -1;
        public int DesktopLyricFont = 30;

        // ---- 后台播放 / 系统集成 ----
        public bool GlobalMediaKeys = true;   // 全局媒体键：窗口在后台时键盘/耳机媒体键也能控制
        public string HotkeyPlay = HotkeySpec.DefaultPlay; // 自定义全局播放/暂停键
        public string HotkeyPrev = HotkeySpec.DefaultPrev; // 自定义全局切歌键：上一首
        public string HotkeyNext = HotkeySpec.DefaultNext; // 自定义全局切歌键：下一首
        public bool TrayOnClose = false;      // 点关闭最小化到托盘（默认直接退出，避免后台偷跑）
        public int SleepMinutes = 0;          // 睡眠定时：0=关；可选 15/30/45/60/90
        public int SleepAction = 0;           // 到点动作：0=暂停播放，1=退出程序

        // ---- 窗口 ----
        public int WinW = 1180;
        public int WinH = 720;
        public int WinX = -1;
        public int WinY = -1;

        // ---- 登录态 ----
        public Dictionary<string, Account> Accounts = new Dictionary<string, Account>();
        /// <summary>用户主动退出过的平台：重启后不再自动从浏览器/老版本捞回登录态，直到用户重新登录成功。</summary>
        public List<string> LoggedOutSources = new List<string>();

        // ---- 队列 / 续播 ----
        public List<Song> Queue = new List<Song>();
        /// <summary>我喜欢的歌（本地收藏，不依赖任何平台账号）。</summary>
        public List<Song> Favorites = new List<Song>();
        /// <summary>导入的本机音乐（Source=local，Id=文件绝对路径）。文件本身不移动、不删除。</summary>
        public List<Song> LocalSongs = new List<Song>();
        public Song LastSong;
        public double LastPos;
        public string LastSrc = "all";

        // ---- 左右 rail（歌单架 / 播放队列）----
        // 双击卡片锁定后架子常显，鼠标移出也不收起；状态跨启动保留。
        public bool RailLeftLocked;
        public bool RailRightLocked;

        // ---- EQ ----
        public EqState Eq = new EqState();

        // ---- 音质偏好 ----
        // auto=优先最高音质（取不到再降级）；standard=标准；higher=较高；lossless=无损/极高
        // 插件 ResolvePlayUrlAsync 读 Song.WantedLevel 决定优先试哪一档
        public string Quality = "auto";
        // 有损/低码率音源的后优化 DSP（谐波补偿、空气感、低频修复、微展宽）；无损源自动直通
        public bool AudioEnhance = true;
        // 实验性：后台用 Overtone 生成 48kHz/24bit AI 重制并缓存；首播直接放原始音源不等待
        public bool AiEnhance = false;
        // 可选：指定 python.exe 绝对路径（留空自动探测 python / py / python3）
        public string AiEnhancePython = "";
        // AI 模型：small（快、默认）/ base（质量更高、慢约 3 倍）
        public string AiEnhanceModel = "small";

        // ---- 搜索历史 ----
        public List<string> History = new List<string>();

        // ------------------------------------------------------------ 默认值 / 一键重置

        /// <summary>
        /// 可重置的偏好项默认值（键 = C# 字段名）。账号、收藏、本地歌曲、队列、搜索历史、
        /// 窗口位置、被禁用的插件等用户数据不在此列，重置不会清空它们。
        /// 新增可重置设置时，把字段名和默认值加到这里即可，ResetPreferences 会按字典反射写回。
        /// </summary>
        public static readonly Dictionary<string, object> PreferenceDefaults =
            new Dictionary<string, object>
        {
            { "Volume", 0.85 },
            { "Mode", PlayMode.List },
            { "FadeOnSwitch", true },
            { "BreathLight", true },
            { "Glass", true },
            { "BeatViz", true },
            { "BootStyle", "3d" },
            { "AudioBackend", 2 },
            { "OutputDeviceId", -1 },
            { "FpsCap", 30 },
            { "LyricColorHex", DefaultLyricColorHex },
            { "CustomBgPath", "" },
            { "LyricPos", "center" },
            { "LyricX", 0.0 },
            { "LyricY", 0.0 },
            { "ResumeLast", true },
            { "AutoTheme", true },
            { "DesktopLyric", false },
            { "DesktopLyricX", -1 },
            { "DesktopLyricY", -1 },
            { "DesktopLyricFont", 30 },
            { "GlobalMediaKeys", true },
            { "HotkeyPlay", HotkeySpec.DefaultPlay },
            { "HotkeyPrev", HotkeySpec.DefaultPrev },
            { "HotkeyNext", HotkeySpec.DefaultNext },
            { "TrayOnClose", false },
            { "SleepMinutes", 0 },
            { "SleepAction", 0 },
            { "Quality", "auto" },
            { "AudioEnhance", true },
            { "AiEnhance", false },
            { "AiEnhancePython", "" },
            { "AiEnhanceModel", "small" },
            { "RailLeftLocked", false },
            { "RailRightLocked", false },
        };

        /// <summary>把偏好项恢复成 PreferenceDefaults；EQ 也复位。登录/收藏/歌单/队列/窗口位置保留。</summary>
        public void ResetPreferences()
        {
            foreach (KeyValuePair<string, object> kv in PreferenceDefaults)
            {
                FieldInfo f = typeof(Settings).GetField(kv.Key,
                    BindingFlags.Public | BindingFlags.Instance);
                if (f == null) continue;
                object v = kv.Value;
                try
                {
                    if (f.FieldType.IsEnum)
                        v = Enum.ToObject(f.FieldType, Convert.ToInt32(v));
                    else if (f.FieldType == typeof(double))
                        v = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                    else if (f.FieldType == typeof(float))
                        v = Convert.ToSingle(v, CultureInfo.InvariantCulture);
                    else if (f.FieldType == typeof(int))
                        v = Convert.ToInt32(v);
                    else if (f.FieldType == typeof(bool))
                        v = Convert.ToBoolean(v);
                    else if (f.FieldType == typeof(string))
                        v = Convert.ToString(v);
                    f.SetValue(this, v);
                }
                catch (Exception ex)
                {
                    Log.Warn("重置设置项失败：" + kv.Key + " " + ex.Message);
                }
            }
            Eq = new EqState();
            Save();
        }

        // ------------------------------------------------------------ 读写

        private static string PathFile
        {
            get
            {
                var dir = Log.Dir;
                if (string.IsNullOrEmpty(dir)) return null;
                return Path.Combine(dir, "settings.json");
            }
        }

        private static readonly object Gate = new object();
        private static DateTime _lastSaveAt = DateTime.MinValue;

        // ---- 配置滚动备份 ----
        // 启动成功解析后按 6 小时间隔留快照；保存覆盖前若收藏数量下降则强制留底，
        // 常规保存按 10 分钟间隔留底；最多保留 8 份。JSON 损坏时不覆盖备份，改为从最近备份恢复。
        private const int BackupKeep = 8;
        private const int BackupLoadIntervalMin = 360;
        private const int BackupSaveIntervalMin = 10;
        private static int _lastSavedFavCount = -1;
        private static bool _recoveringBackup;

        private static string BackupDir
        {
            get
            {
                var dir = Log.Dir;
                if (string.IsNullOrEmpty(dir)) return null;
                return Path.Combine(dir, "backups");
            }
        }

        public static Settings Load()
        {
            try
            {
                var p = PathFile;
                if (p == null || !File.Exists(p)) return new Settings();
                var json = File.ReadAllText(p, Encoding.UTF8);
                var j = J.Parse(json);
                var s = new Settings();
                s.Volume = Clamp(j.Dbl("volume"), 0, 1);
                if (s.Volume <= 0) s.Volume = 0.85;
                s.Mode = (PlayMode)(int)j.Long("mode");
                string preset = j.Str("preset");
                if (!string.IsNullOrEmpty(preset)) s.Preset = preset;
                s.BreathLight = j.At("breathLight").IsNull ? true : j.Bool("breathLight");
                s.Glass = j.At("glass").IsNull ? true : j.Bool("glass");
                s.BeatViz = j.At("beatViz").IsNull ? true : j.Bool("beatViz");
                s.ResumeLast = j.At("resumeLast").IsNull ? true : j.Bool("resumeLast");
                s.AutoTheme = j.At("autoTheme").IsNull ? true : j.Bool("autoTheme");
                s.DesktopLyric = j.Bool("desktopLyric");
                s.DesktopLyricX = (int)j.Long("desktopLyricX");
                s.DesktopLyricY = (int)j.Long("desktopLyricY");
                s.DesktopLyricFont = (int)j.Long("desktopLyricFont");
                if (s.DesktopLyricFont < 16 || s.DesktopLyricFont > 72) s.DesktopLyricFont = 30;
                s.GlobalMediaKeys = j.At("globalMediaKeys").IsNull ? true : j.Bool("globalMediaKeys");
                s.HotkeyPlay = j.At("hotkeyPlay").IsNull
                    ? HotkeySpec.DefaultPlay
                    : HotkeySpec.Normalize(j.Str("hotkeyPlay"), HotkeySpec.DefaultPlay);
                s.HotkeyPrev = j.At("hotkeyPrev").IsNull
                    ? HotkeySpec.DefaultPrev
                    : HotkeySpec.Normalize(j.Str("hotkeyPrev"), HotkeySpec.DefaultPrev);
                s.HotkeyNext = j.At("hotkeyNext").IsNull
                    ? HotkeySpec.DefaultNext
                    : HotkeySpec.Normalize(j.Str("hotkeyNext"), HotkeySpec.DefaultNext);
                s.TrayOnClose = j.Bool("trayOnClose");
                s.SleepMinutes = (int)j.Long("sleepMinutes");
                if (s.SleepMinutes != 15 && s.SleepMinutes != 30 && s.SleepMinutes != 45 &&
                    s.SleepMinutes != 60 && s.SleepMinutes != 90) s.SleepMinutes = 0;
                s.SleepAction = (int)j.Long("sleepAction") == 1 ? 1 : 0;
                string bs = j.Str("bootStyle");
                if (!string.IsNullOrEmpty(bs)) s.BootStyle = bs;
                string ql = j.Str("quality");
                if (!string.IsNullOrEmpty(ql)) s.Quality = ql;
                s.AudioEnhance = j.At("audioEnhance").IsNull ? true : j.Bool("audioEnhance");
                s.AiEnhance = j.Bool("aiEnhance");
                string aip = j.Str("aiEnhancePython");
                s.AiEnhancePython = aip == null ? "" : aip;
                string aim = j.Str("aiEnhanceModel");
                s.AiEnhanceModel = aim == "base" ? "base" : "small";
                s.FpsCap = (int)j.Long("fps") >= 60 ? 60 : 30;
            try
            {
                var dpl = j["disabledPlugins"];
                if (dpl != null && dpl.Count > 0)
                {
                    var items = dpl.ItemsList();
                    for (int i = 0; i < items.Count; i++)
                    {
                        string v = items[i] == null ? "" : items[i].Str();
                        if (!string.IsNullOrEmpty(v)) s.DisabledPlugins.Add(v);
                    }
                }
            }
            catch { }
            string cbp = j.Str("customBgPath");
            s.CustomBgPath = (cbp == null) ? "" : cbp;
            int ab = (int)j.Long("audioBackend");
            if (ab < 0 || ab > 2) ab = 2;
            if (ab == 0) ab = 2;   // 旧版内置后端已停用：统一迁到支持均衡的自渲染内核
            s.AudioBackend = ab;
            if (!j.At("outputDeviceId").IsNull)
            {
                int od = (int)j.Long("outputDeviceId");
                s.OutputDeviceId = od < -1 ? -1 : od;
            }
                string lch = j.Str("lyricColorHex");
                if (!string.IsNullOrEmpty(lch)) s.LyricColorHex = NormalizeHex(lch);
                s.LyricPos = NormalizeChoice(j.Str("lyricPos"), LyricPosIds, "center");
                if (!j.At("lyricX").IsNull) s.LyricX = Clamp(j.Dbl("lyricX"), -100, 100);
                if (!j.At("lyricY").IsNull) s.LyricY = Clamp(j.Dbl("lyricY"), -100, 100);
                s.WinW = (int)j.Long("winW"); if (s.WinW < 900) s.WinW = 1180;
                s.WinH = (int)j.Long("winH"); if (s.WinH < 560) s.WinH = 720;
                s.WinX = (int)j.Long("winX");
                s.WinY = (int)j.Long("winY");
                s.LastPos = j.Dbl("lastPos");
                s.RailLeftLocked = j.Bool("railLeftLocked");
                s.RailRightLocked = j.Bool("railRightLocked");

                foreach (var it in j.At("searchHistory").Items)
                {
                    var h = it.Str();
                    if (!string.IsNullOrEmpty(h) && !s.History.Contains(h)) s.History.Add(h);
                }
                while (s.History.Count > 10) s.History.RemoveAt(s.History.Count - 1);

                foreach (var it in j.At("accounts").Items)
                {
                    var a = new Account
                    {
                        Source = it.Str("source"),
                        Logged = it.Bool("logged"),
                        Uid = it.Str("uid"),
                        Name = it.Str("name"),
                        Avatar = it.Str("avatar"),
                        Cookie = it.Str("cookie"),
                        Note = it.Str("note"),
                    };
                    if (!string.IsNullOrEmpty(a.Source)) s.Accounts[a.Source] = a;
                }
                try
                {
                    foreach (var it in j.At("loggedOutSources").Items)
                    {
                        string v = it == null ? "" : it.Str();
                        if (!string.IsNullOrEmpty(v) && !s.LoggedOutSources.Contains(v)) s.LoggedOutSources.Add(v);
                    }
                }
                catch { }

                var last = j.At("lastSong");
                if (!last.IsNull && !string.IsNullOrEmpty(last.Str("id")))
                {
                    s.LastSong = SongFromJson(last);
                    s.LastSrc = last.Str("lastSrc");
                }

                foreach (var it in j.At("queue").Items)
                {
                    var song = SongFromJson(it);
                    if (song != null && !string.IsNullOrEmpty(song.Id)) s.Queue.Add(song);
                }

                foreach (var it in j.At("favorites").Items)
                {
                    var song = SongFromJson(it);
                    if (song != null && !string.IsNullOrEmpty(song.Id)) s.Favorites.Add(song);
                }

                foreach (var it in j.At("localSongs").Items)
                {
                    var song = SongFromJson(it);
                    // 本地歌的 Id 是文件绝对路径；文件可能已被移动/删除，仍保留条目，播放时再提示。
                    if (song != null && !string.IsNullOrEmpty(song.Id))
                    {
                        song.Source = Src.Local;
                        s.LocalSongs.Add(song);
                    }
                }

                var eq = j.At("eq");
                if (!eq.IsNull)
                {
                    int oldEqVersion = eq.At("version").IsNull ? 0 : (int)eq.Dbl("version");
                    s.Eq.Enabled = eq.Bool("enabled");
                    s.Eq.Preamp = (float)eq.Dbl("preamp");
                    s.Eq.Preset = eq.At("preset").IsNull ? "平直" : eq.Str("preset");
                    s.Eq.DeviceProfile = eq.At("deviceProfile").IsNull ? "" : eq.Str("deviceProfile");
                    if (EqState.FindDeviceProfile(s.Eq.DeviceProfile) == null) s.Eq.DeviceProfile = "";
                    var bands = eq.At("bands");
                    int i = 0;
                    foreach (var b in bands.Items)
                    {
                        if (i >= s.Eq.Bands.Length) break;
                        s.Eq.Bands[i++] = (float)b.Dbl();
                    }
                    bool known = string.IsNullOrEmpty(s.Eq.Preset) || EqState.Presets.ContainsKey(s.Eq.Preset);
                    bool needPresetRefresh = oldEqVersion < EqState.CurrentVersion &&
                        (!string.IsNullOrEmpty(s.Eq.Preset) || !known);
                    if (needPresetRefresh)
                    {
                        string migrated = string.IsNullOrEmpty(s.Eq.Preset) ? "" : EqState.MigratePresetName(s.Eq.Preset);
                        s.Eq.Preset = migrated;
                        float[] mg;
                        if (!string.IsNullOrEmpty(migrated) && EqState.Presets.TryGetValue(migrated, out mg) && mg != null)
                            for (int k = 0; k < s.Eq.Bands.Length && k < mg.Length; k++) s.Eq.Bands[k] = mg[k];
                    }
                    s.Eq.Version = EqState.CurrentVersion;
                }
                _lastSavedFavCount = s.Favorites.Count;
                RotateBackup(p, BackupLoadIntervalMin, false, s.Favorites.Count);
                return s;
            }
            catch (Exception ex)
            {
                Log.Error("读取设置失败，使用默认值", ex);
                // 损坏时先隔离坏文件并尝试从最近的好备份恢复；恢复后递归重读一次。
                if (!_recoveringBackup)
                {
                    var p2 = PathFile;
                    if (p2 != null && TryRecoverFromBackup(p2))
                    {
                        _recoveringBackup = true;
                        try { return Load(); }
                        finally { _recoveringBackup = false; }
                    }
                }
                return new Settings();
            }
        }

        internal static Song SongFromJson(J it)
        {
            try
            {
                var s = new Song
                {
                    Source = it.Str("source"),
                    Id = it.Str("id"),
                    MediaMid = it.Str("mediaMid"),
                    AlbumId = it.Str("albumId"),
                    Name = it.Str("name"),
                    Album = it.Str("album"),
                    PicUrl = it.Str("picUrl"),
                    DurationMs = (int)it.Long("durationMs"),
                    Fee = (int)it.Long("fee"),
                };
                if (string.IsNullOrEmpty(s.Source)) s.Source = Src.NetEase;
                foreach (var a in it.At("artists").Items)
                {
                    var n = a.Str();
                    if (!string.IsNullOrEmpty(n)) s.Artists.Add(n);
                }
                return s;
            }
            catch { return null; }
        }

        internal static List<Dictionary<string, object>> SongsToJson(IEnumerable<Song> songs)
        {
            var list = new List<Dictionary<string, object>>();
            if (songs == null) return list;
            foreach (var s in songs)
            {
                if (s == null || string.IsNullOrEmpty(s.Id)) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "source", s.Source },
                    { "id", s.Id },
                    { "mediaMid", s.MediaMid ?? "" },
                    { "albumId", s.AlbumId ?? "" },
                    { "name", s.Name ?? "" },
                    { "artists", s.Artists },
                    { "album", s.Album ?? "" },
                    { "picUrl", s.PicUrl ?? "" },
                    { "durationMs", s.DurationMs },
                    { "fee", s.Fee },
                });
            }
            return list;
        }

        public void Save()
        {
            lock (Gate)
            {
                try
                {
                    var p = PathFile;
                    if (p == null) return;

                    var accounts = new List<Dictionary<string, object>>();
                    foreach (var kv in Accounts)
                    {
                        var a = kv.Value;
                        accounts.Add(new Dictionary<string, object>
                        {
                            { "source", a.Source },
                            { "logged", a.Logged },
                            { "uid", a.Uid ?? "" },
                            { "name", a.Name ?? "" },
                            { "avatar", a.Avatar ?? "" },
                            { "cookie", a.Cookie ?? "" },
                            { "note", a.Note ?? "" },
                        });
                    }

                    var root = new Dictionary<string, object>
                    {
                        { "volume", Math.Round(Volume, 3) },
                        { "mode", (int)Mode },
                        { "preset", Preset },
                        { "breathLight", BreathLight },
                        { "glass", Glass },
                        { "beatViz", BeatViz },
                        { "bootStyle", BootStyle },
                        { "fps", FpsCap >= 60 ? 60 : 30 },
            { "audioBackend", AudioBackend },
            { "outputDeviceId", OutputDeviceId },
            { "customBgPath", CustomBgPath == null ? "" : CustomBgPath },
            { "disabledPlugins", DisabledPlugins },
                        { "lyricColorHex", LyricColorHex },
                        { "lyricPos", LyricPosId },
                        { "lyricX", Math.Round(LyricX, 1) },
                        { "lyricY", Math.Round(LyricY, 1) },
                        { "resumeLast", ResumeLast },
                        { "autoTheme", AutoTheme },
                        { "desktopLyric", DesktopLyric },
                        { "desktopLyricX", DesktopLyricX },
                        { "desktopLyricY", DesktopLyricY },
                        { "desktopLyricFont", DesktopLyricFont },
                        { "globalMediaKeys", GlobalMediaKeys },
                        { "hotkeyPlay", HotkeyPlay ?? "" },
                        { "hotkeyPrev", HotkeyPrev ?? "" },
                        { "hotkeyNext", HotkeyNext ?? "" },
                        { "trayOnClose", TrayOnClose },
                        { "sleepMinutes", SleepMinutes },
                        { "sleepAction", SleepAction },
                        { "winW", WinW },
                        { "winH", WinH },
                        { "winX", WinX },
                        { "winY", WinY },
                        { "lastPos", Math.Round(LastPos, 2) },
                        { "railLeftLocked", RailLeftLocked },
                        { "railRightLocked", RailRightLocked },
                        { "quality", Quality },
                        { "audioEnhance", AudioEnhance },
                        { "aiEnhance", AiEnhance },
                        { "aiEnhancePython", AiEnhancePython == null ? "" : AiEnhancePython },
                        { "aiEnhanceModel", string.IsNullOrEmpty(AiEnhanceModel) ? "small" : AiEnhanceModel },
                        { "accounts", accounts },
                        { "loggedOutSources", LoggedOutSources },
                        { "queue", SongsToJson(Queue) },
                        { "favorites", SongsToJson(Favorites) },
                        { "localSongs", SongsToJson(LocalSongs) },
                        { "eq", new Dictionary<string, object>
                            {
                                { "version", Eq.Version },
                                { "enabled", Eq.Enabled },
                                { "preamp", Eq.Preamp },
                                { "preset", Eq.Preset },
                                { "deviceProfile", Eq.DeviceProfile == null ? "" : Eq.DeviceProfile },
                                { "bands", Eq.Bands },
                            }
                        },
                    };

                    if (LastSong != null && !string.IsNullOrEmpty(LastSong.Id))
                    {
                        var ls = SongsToJson(new[] { LastSong });
                        if (ls.Count > 0)
                        {
                            ls[0]["lastSrc"] = LastSrc ?? "all";
                            root["lastSong"] = ls[0];
                        }
                    }

                    // 搜索历史：最多保留 10 条
                    var histArr = new List<object>();
                    for (int hi = 0; hi < History.Count && hi < 10; hi++) histArr.Add(History[hi]);
                    root["searchHistory"] = histArr;

                    var json = J.ToJson(root);
                    // 收藏数量下降（含被清空）时，覆盖前强制备份磁盘上的上一版。
                    bool favShrink = _lastSavedFavCount >= 0 && Favorites.Count < _lastSavedFavCount;
                    RotateBackup(p, BackupSaveIntervalMin, favShrink, Favorites.Count);
                    var tmp = p + ".tmp";
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    if (File.Exists(p)) File.Delete(p);
                    File.Move(tmp, p);
                    _lastSaveAt = DateTime.Now;
                    _lastSavedFavCount = Favorites.Count;
                }
                catch (Exception ex)
                {
                    Log.Error("保存设置失败", ex);
                }
            }
        }

        /// <summary>节流保存：断开快速拖动音量时的写盘。</summary>
        public void SaveThrottled()
        {
            if ((DateTime.Now - _lastSaveAt).TotalMilliseconds < 1200) return;
            Save();
        }

        // ---------------- 滚动备份 / 损坏恢复 ----------------

        private static FileInfo FindLatestBackup(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
                var files = Directory.GetFiles(dir, "settings-*.json");
                if (files == null || files.Length == 0) return null;
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                return new FileInfo(files[files.Length - 1]);
            }
            catch { return null; }
        }

        private static void CleanupBackups(string dir)
        {
            try
            {
                var files = Directory.GetFiles(dir, "settings-*.json");
                if (files == null || files.Length <= BackupKeep) return;
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                int remove = files.Length - BackupKeep;
                for (int i = 0; i < remove; i++)
                {
                    try { File.Delete(files[i]); } catch { }
                }
            }
            catch { }
        }

        /// <summary>把当前 settings.json 复制到 backups；force=true 时无视时间间隔。任何失败都不影响正常读写。</summary>
        private static void RotateBackup(string p, int minAgeMinutes, bool force, int favCount)
        {
            try
            {
                if (string.IsNullOrEmpty(p) || !File.Exists(p)) return;
                var dir = BackupDir;
                if (string.IsNullOrEmpty(dir)) return;

                if (!force)
                {
                    var latest = FindLatestBackup(dir);
                    if (latest != null && (DateTime.Now - latest.LastWriteTime).TotalMinutes < minAgeMinutes) return;
                }

                Directory.CreateDirectory(dir);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                string dst = Path.Combine(dir, "settings-" + stamp + ".json");
                File.Copy(p, dst, true);
                CleanupBackups(dir);

                if (force)
                    Log.Warn("检测到收藏数量下降，已在覆盖前备份旧配置（" + _lastSavedFavCount + "→" + favCount + "）");
            }
            catch (Exception ex)
            {
                Log.Warn("配置滚动备份失败：" + ex.Message);
            }
        }

        /// <summary>settings.json 解析失败时，把坏文件隔离到 settings.corrupt-*.json，并从最近一份好备份恢复。</summary>
        private static bool TryRecoverFromBackup(string p)
        {
            try
            {
                var dir = BackupDir;
                var latest = FindLatestBackup(dir);
                if (latest == null || !latest.Exists) return false;

                if (File.Exists(p))
                {
                    try
                    {
                        string parent = Path.GetDirectoryName(p);
                        if (!string.IsNullOrEmpty(parent))
                        {
                            string bad = Path.Combine(parent,
                                "settings.corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".json");
                            File.Move(p, bad);
                        }
                    }
                    catch { }
                }

                File.Copy(latest.FullName, p, true);
                Log.Warn("settings.json 解析失败，已从最近备份恢复：" + latest.Name);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("从备份恢复设置失败", ex);
                return false;
            }
        }

        /// <summary>取某平台账号；没有就建空的（未登录）。</summary>
        public Account GetAccount(string src)
        {
            if (string.IsNullOrEmpty(src)) return null;
            Account a;
            if (Accounts.TryGetValue(src, out a) && a != null)
            {
                a.Source = src;
                return a;
            }
            a = new Account();
            a.Source = src;
            Accounts[src] = a;
            return a;
        }

        public bool IsLoggedOut(string src)
        {
            return !string.IsNullOrEmpty(src) && LoggedOutSources != null && LoggedOutSources.Contains(src);
        }

        public void MarkLoggedOut(string src)
        {
            if (string.IsNullOrEmpty(src)) return;
            if (LoggedOutSources == null) LoggedOutSources = new List<string>();
            if (!LoggedOutSources.Contains(src)) LoggedOutSources.Add(src);
        }

        public void ClearLoggedOut(string src)
        {
            if (string.IsNullOrEmpty(src) || LoggedOutSources == null) return;
            LoggedOutSources.Remove(src);
        }

        // ---------------- 从 Electron 版迁移登录态 ----------------
        // 原生版每装一份就是新用户，老用户（Electron 版）的四个平台登录态得捞过来，
        // 不然换个实现就得重新扫码。只在「本程序还没有任何登录过的账号」时做一次。

        /// <summary>返回迁移进来的平台数；0 表示没迁移。</summary>
        public int ImportLegacyLogins()
        {
            // 用户主动退出过任意平台，说明已经不需要「第一次启动捞老登录态」的兜底了；
            // 否则退出后重启又会被老版本数据/浏览器 cookie 自动登回去。
            if (LoggedOutSources != null && LoggedOutSources.Count > 0) return 0;
            int hasAny = 0;
            foreach (var kv in Accounts)
                if (kv.Value != null && kv.Value.Logged && !string.IsNullOrEmpty(kv.Value.Cookie)) hasAny++;
            if (hasAny > 0) return 0;   // 已经登录过，不覆盖用户当前状态

            var dir = FindLegacyDataDir();
            if (dir == null)
            {
                Log.Info("没有找到 Electron 版数据目录，跳过登录态迁移");
                return 0;
            }

            int n = 0;
            try
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

                // 网易云：session.json 是一条 Cookie 串（MUSIC_U / __csrf…），直接喂给 LoginByCookie
                var neFile = Path.Combine(dir, "session.json");
                if (File.Exists(neFile))
                {
                    var s = ReadNode(neFile, ser);
                    if (s != null)
                    {
                        var sb = new StringBuilder();
                        foreach (var k in s.Keys)
                        {
                            var v = s[k] == null ? "" : s[k].ToString();
                            if (v.Length == 0) continue;
                            if (sb.Length > 0) sb.Append("; ");
                            sb.Append(k).Append('=').Append(v);
                        }
                        if (sb.Length > 0 && sb.ToString().IndexOf("MUSIC_U=", StringComparison.Ordinal) >= 0)
                        {
                            var a = GetAccount("ne");
                            a.Cookie = sb.ToString();
                            a.Logged = false;      // 真伪交给 LoginByCookieAsync 验证
                            a.Note = "来自 Electron 版";
                            n++;
                            Log.Info("迁移网易云 Cookie（" + a.Cookie.Length + " 字符）");
                        }
                    }
                }

                // QQ / 酷狗：providers.json 里 qq.cookie、kg.cookie（以及 kg.token）
                var pf = Path.Combine(dir, "providers.json");
                if (File.Exists(pf))
                {
                    var root = ReadNode(pf, ser);
                    if (root != null)
                    {
                        var qq = GetDict(root, "qq");
                        if (qq != null)
                        {
                            var cookie = Str(qq, "cookie");
                            if (cookie.Length == 0) cookie = BuildQqCookie(qq);
                            if (cookie.Length > 0 && cookie.IndexOf("qm_keyst=", StringComparison.Ordinal) >= 0)
                            {
                                var a = GetAccount("qq");
                                a.Cookie = cookie;
                                a.Uid = Str(qq, "uin");
                                a.Logged = false;
                                a.Note = "来自 Electron 版";
                                n++;
                                Log.Info("迁移 QQ Cookie（" + cookie.Length + " 字符）");
                            }
                        }

                        var kg = GetDict(root, "kg");
                        if (kg != null)
                        {
                            var cookie = Str(kg, "cookie");
                            var uid = Str(kg, "userid");
                            var tok = Str(kg, "token");
                            if (cookie.Length == 0) cookie = "userid=" + uid + "; token=" + tok + "; t=" + tok;
                            else if (tok.Length > 0 && cookie.IndexOf("token=", StringComparison.Ordinal) < 0)
                                cookie = cookie + "; token=" + tok + "; t=" + tok;
                            if (uid.Length > 0 && uid != "0" && tok.Length > 0)
                            {
                                var a = GetAccount("kg");
                                a.Cookie = cookie;
                                a.Uid = uid;
                                a.Logged = false;
                                a.Note = "来自 Electron 版";
                                n++;
                                Log.Info("迁移酷狗 Cookie（uid=" + uid + "）");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("迁移 Electron 版登录态失败：" + ex.Message);
            }

            if (n > 0) Save();
            return n;
        }

        /// <summary>找 Electron 版的数据目录（新位置优先，其次老位置）。</summary>
        private static string FindLegacyDataDir()
        {
            try
            {
                var cands = new List<string>();
                cands.Add(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MVPlayer", "data"));
                cands.Add(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "MVPlayer", "app", "data"));
                cands.Add(Path.Combine("D:\\MVPlayer", "app", "data"));
                cands.Add(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "MVPlayer", "data"));
                foreach (var d in cands)
                {
                    if (!Directory.Exists(d)) continue;
                    if (File.Exists(Path.Combine(d, "session.json")) ||
                        File.Exists(Path.Combine(d, "providers.json"))) return d;
                }
            }
            catch { }
            return null;
        }

        private static Dictionary<string, object> ReadNode(string file, JavaScriptSerializer ser)
        {
            try
            {
                var txt = File.ReadAllText(file, Encoding.UTF8).TrimStart('\uFEFF');
                if (txt.Length == 0) return null;
                return ser.DeserializeObject(txt) as Dictionary<string, object>;
            }
            catch (Exception ex)
            {
                Log.Warn("读取 " + Path.GetFileName(file) + " 失败：" + ex.Message);
                return null;
            }
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> d, string key)
        {
            object o;
            if (d == null || !d.TryGetValue(key, out o)) return null;
            return o as Dictionary<string, object>;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object o;
            if (d == null || !d.TryGetValue(key, out o) || o == null) return "";
            return o.ToString();
        }

        /// <summary>老包里可能只存了 raw 字典，兜底拼一条 cookie。</summary>
        private static string BuildQqCookie(Dictionary<string, object> qq)
        {
            var raw = GetDict(qq, "raw");
            if (raw == null) return "";
            var parts = new List<string>();
            foreach (var k in new[] { "wxuin", "uin", "qm_keyst", "qqmusic_key", "login_type", "tmeLoginType", "euin" })
            {
                var v = Str(raw, k);
                if (v.Length > 0) parts.Add(k + "=" + v);
            }
            return string.Join("; ", parts.ToArray());
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (double.IsNaN(v)) return lo;
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }
    }
}
