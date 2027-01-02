// 官方插件目录、mvplayer:// 协议和官网一键直装逻辑。
//
// 官网插件页上的「一键安装到 MVPlayer」按钮指向：
//   mvplayer://install-plugin?id=<插件 id>
// Windows 通过 HKCU\Software\Classes\mvplayer 唤起本程序。
// 程序只接受目录里的官方插件 id，下载地址写死为官网 CDN，下载后强制校验 SHA256，
// 不会执行网页传来的任意路径或 URL。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MVPlayerNative.Core
{
    public sealed class OfficialPluginInfo
    {
        public string Id;
        public string Dll;
        public string Name;
        public string Category;
        public string Description;
        public string Version;
        public string Sha256;

        public OfficialPluginInfo(string id, string dll, string name, string category,
                                  string description, string version, string sha256)
        {
            Id = id;
            Dll = dll;
            Name = name;
            Category = category;
            Description = description;
            Version = version;
            Sha256 = sha256;
        }
    }

    /// <summary>官网在售的官方插件清单（与网站官方插件页保持一致）。</summary>
    public static class OfficialPlugins
    {
        // 官网资源根目录：mvplayer.localhost.cc 的 assets/plugins/ 下就是这些 dll。
        public const string CdnBase = "https://mvplayer.localhost.cc/assets/plugins/";
        // 备用下载源：GitHub 仓库 plugins-dist 目录（与 CDN 文件逐字节一致）。
        public const string RawBase = "https://raw.githubusercontent.com/wwr031x/MVPlayer-Native/main/plugins-dist/";

        private static readonly OfficialPluginInfo[] _catalog = new OfficialPluginInfo[]
        {
            new OfficialPluginInfo(
                "muse-viz", "MuseViz.dll", "沉浸舞台 · Muse", "可视化",
                "Mineradio 封面、群唱舞台与莫比乌斯环三种沉浸式可视化，支持节拍驱动、封面取色与双击回正。",
                "1.1", "ef6d7ab65595037af5e47a636fa978b1625dfbf6be722ff8c26f424574c04777"),
            new OfficialPluginInfo(
                "silk-flow-plugin", "SilkFlow.dll", "流光 · SilkFlow", "可视化",
                "真丝绸缎播放界面：经纬织纹与各向异性流光，扫光与褶皱漂移速度随歌曲 BPM 动态变化，绸面波纹随鼓点与频谱起伏；点击起涟漪、拖动拨绸、滚轮调节褶皱密度、双击复位。全版本宿主兼容：旧版自动在舞台区域渲染，新版自动整窗满铺。",
                "1.2", "e256bbcaae689f362e04ee2f53783db42f16e553a9c5f5657c349de3d4aee3da"),
            new OfficialPluginInfo(
                "platform-ne", "platform-ne.dll", "网易云平台", "音乐平台",
                "网易云音乐搜索、推荐歌单、扫码 / Cookie 登录与播放取流。",
                "1.0", "0dcf560434dac540679265624251b32156aa7fd9ff8517abb4048df01ce1b933"),
            new OfficialPluginInfo(
                "platform-qq", "platform-qq.dll", "QQ 音乐平台", "音乐平台",
                "QQ 音乐搜索、歌单、扫码 / Cookie 登录与播放取流。",
                "1.0", "e06a3c78b30893dfccc0864b7f4c2aa34e391e240b427bff5726ac75c112d74d"),
            new OfficialPluginInfo(
                "platform-kg", "platform-kg.dll", "酷狗音乐平台", "音乐平台",
                "酷狗音乐搜索、歌单、扫码 / Cookie 登录与播放取流。",
                "1.0", "9c6ff07015d21fa3cb57a62d939375226f8d2c4aa8d283df365bbe5adaf09da6"),
            new OfficialPluginInfo(
                "platform-qs", "platform-qs.dll", "汽水音乐平台", "音乐平台",
                "汽水音乐搜索、歌单、扫码 / Cookie 登录与播放取流。",
                "1.0", "4788d1040d67525db4e79dd1298b28c9a365db0f694ef8e70a954c6231bfff8e"),
            new OfficialPluginInfo(
                "official-stats", "OfficialStats.dll", "官方统计页", "界面与工具",
                "在插件页提供「运行统计」整屏页面：播放首数、累计时长、内存占用与实时 8 段频谱。",
                "1.0", "feb567459a71914c8a68bb47268de4ca36a0378e11a66af36560f542919eed66"),
            new OfficialPluginInfo(
                "official-tools", "OfficialTools.dll", "官方工具", "界面与工具",
                "提供静音、复制当前歌名、打开插件目录、音量加减五组快捷键命令。",
                "1.0", "d6db270654b0d0f88fafc0e21e0b64ead600410b2b298f09722b540fd77f9dcb"),
            new OfficialPluginInfo(
                "official-liquid-glass", "OfficialLiquidGlass.dll", "官方主题 · 液态玻璃", "主题与叠加",
                "基于 Kyant0/AndroidLiquidGlass 的实时折射液态玻璃：顶栏、播放胶囊、抽屉、搜索下拉与头像菜单均带边缘折射与按压回弹。",
                "1.0", "27007b3b5f83b21cbbfdad949d5c96fe4edb98e029d4b3f9f0a5e82e15f08483"),
            new OfficialPluginInfo(
                "official-theme-amber", "OfficialTheme.dll", "官方主题 · 琥珀", "主题与叠加",
                "把界面强调色切换为琥珀金，不改背景与排版，让按钮、进度条与高亮统一换色。",
                "1.0", "fc6edbf9d74043585c7df3496e2f43b2c5d888794ef54983b1a5f0b6bdf3ae09"),
            new OfficialPluginInfo(
                "official-overlay", "OfficialOverlay.dll", "官方叠加 · 时钟", "主题与叠加",
                "在播放页右上角叠加时钟与随节拍呼吸的脉冲点，不遮挡任何点击操作。",
                "1.0", "8d054335b2fd9ea93e364db684532d6c2b34d2bc836d3ed4a400c1d2cb00c43d")
        };

        public static OfficialPluginInfo[] Catalog { get { return _catalog; } }

        public static OfficialPluginInfo Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string key = id.Trim();
            for (int i = 0; i < _catalog.Length; i++)
            {
                if (string.Equals(_catalog[i].Id, key, StringComparison.OrdinalIgnoreCase)) return _catalog[i];
            }
            return null;
        }
    }

    /// <summary>mvplayer:// 自定义协议的注册、解析与已有实例唤起。</summary>
    public static class PluginProtocol
    {
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        /// <summary>把 mvplayer:// 协议写到当前用户的注册表，启动时调用一次即可。</summary>
        public static void Register()
        {
            try
            {
                Process cur = Process.GetCurrentProcess();
                string exe = cur.MainModule != null ? cur.MainModule.FileName : null;
                if (string.IsNullOrEmpty(exe)) return;
                string cmd = "\"" + exe + "\" \"%1\"";
                using (RegistryKey root = Registry.CurrentUser.CreateSubKey(@"Software\Classes\mvplayer"))
                {
                    if (root == null) return;
                    root.SetValue("", "MVPlayer Native 官方插件安装协议", RegistryValueKind.String);
                    root.SetValue("URL Protocol", "", RegistryValueKind.String);
                    using (RegistryKey icon = root.CreateSubKey("DefaultIcon"))
                        if (icon != null) icon.SetValue("", "\"" + exe + "\",0", RegistryValueKind.String);
                    using (RegistryKey open = root.CreateSubKey(@"shell\open\command"))
                        if (open != null) open.SetValue("", cmd, RegistryValueKind.String);
                }
                Log.Info("[protocol] 已注册 mvplayer:// 协议：" + exe);
            }
            catch (Exception ex)
            {
                Log.Warn("[protocol] 注册 mvplayer:// 协议失败：" + ex.Message);
            }
        }

        /// <summary>从启动参数里解析插件安装请求，支持 ?id=xxx 或 /xxx 两种写法。</summary>
        public static bool TryGetInstallPluginId(string[] args, out string pluginId)
        {
            pluginId = null;
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                string raw = args[i] == null ? "" : args[i].Trim();
                if (raw.Length >= 2 && raw[0] == '"' && raw[raw.Length - 1] == '"')
                    raw = raw.Substring(1, raw.Length - 2).Trim();
                if (raw.IndexOf("mvplayer://", StringComparison.OrdinalIgnoreCase) != 0) continue;

                Uri uri;
                if (!Uri.TryCreate(raw, UriKind.Absolute, out uri)) continue;
                if (!string.Equals(uri.Scheme, "mvplayer", StringComparison.OrdinalIgnoreCase)) continue;

                string host = (uri.Host ?? "").ToLowerInvariant();
                if (host != "install-plugin" && host != "install" && host != "plugin" && host != "plugins")
                    continue;

                string id = GetQueryParam(uri.Query, "id");
                if (string.IsNullOrEmpty(id))
                {
                    string path = (uri.AbsolutePath ?? "").Trim('/');
                    if (path.Length > 0) id = path;
                }
                if (string.IsNullOrEmpty(id)) continue;
                try { pluginId = Uri.UnescapeDataString(id).Trim(); }
                catch { pluginId = id.Trim(); }
                if (!string.IsNullOrEmpty(pluginId)) return true;
            }
            return false;
        }

        private static string GetQueryParam(string query, string key)
        {
            if (string.IsNullOrEmpty(query)) return null;
            string q = query.TrimStart('?');
            string[] parts = q.Split('&');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.IsNullOrEmpty(part)) continue;
                int eq = part.IndexOf('=');
                string k = eq < 0 ? part : part.Substring(0, eq);
                try { k = Uri.UnescapeDataString(k); } catch { }
                if (!string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) continue;
                string v = eq < 0 ? "" : part.Substring(eq + 1);
                try { v = Uri.UnescapeDataString(v.Replace("+", " ")); } catch { }
                return v;
            }
            return null;
        }

        public static bool HasOtherInstance()
        {
            try
            {
                Process cur = Process.GetCurrentProcess();
                Process[] ps = Process.GetProcessesByName(cur.ProcessName);
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].Id != cur.Id) return true;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[protocol] 检查运行实例失败：" + ex.Message);
            }
            return false;
        }

        /// <summary>把 MessageBox 挂在已有主窗体上，避免弹窗跑到主窗口后面。</summary>
        public sealed class WindowOwner : IWin32Window
        {
            private readonly IntPtr _handle;
            public WindowOwner(IntPtr handle) { _handle = handle; }
            public IntPtr Handle { get { return _handle; } }
        }

        /// <summary>找到已经运行的另一个 MVPlayer 主窗口句柄。</summary>
        public static IntPtr FindExistingWindowHandle()
        {
            try
            {
                Process cur = Process.GetCurrentProcess();
                Process[] ps = Process.GetProcessesByName(cur.ProcessName);
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].Id == cur.Id) continue;
                    IntPtr h = IntPtr.Zero;
                    try { h = ps[i].MainWindowHandle; } catch { }
                    if (h == IntPtr.Zero)
                    {
                        try { ps[i].Refresh(); h = ps[i].MainWindowHandle; } catch { }
                    }
                    if (h != IntPtr.Zero) return h;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[protocol] 查找已有窗口失败：" + ex.Message);
            }
            return IntPtr.Zero;
        }

        /// <summary>把已经在运行的 MVPlayer 窗口恢复并提到前台。</summary>
        public static void ActivateExistingInstance()
        {
            try
            {
                Process cur = Process.GetCurrentProcess();
                Process[] ps = Process.GetProcessesByName(cur.ProcessName);
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].Id == cur.Id) continue;
                    IntPtr h = IntPtr.Zero;
                    try { h = ps[i].MainWindowHandle; } catch { }
                    if (h == IntPtr.Zero)
                    {
                        try { ps[i].Refresh(); h = ps[i].MainWindowHandle; } catch { }
                    }
                    if (h == IntPtr.Zero) continue;
                    ShowWindow(h, 9);   // SW_RESTORE
                    SetForegroundWindow(h);
                    break;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[protocol] 激活已有窗口失败：" + ex.Message);
            }
        }
    }

    /// <summary>官网直装：从官方源下载 dll、校验 SHA256 后写入插件目录或待生效队列。</summary>
    public static class PluginInstaller
    {
        /// <summary>本次由协议启动并成功安装后，主窗体显示时弹一次 Toast。</summary>
        public static string StartupNotice;

        public static bool Install(string pluginId, out bool changed, out bool staged, out string error)
        {
            changed = false;
            staged = false;
            error = null;
            OfficialPluginInfo info = OfficialPlugins.Find(pluginId);
            if (info == null)
            {
                error = "未知的官方插件：" + (pluginId ?? "");
                return false;
            }

            string dir = PluginManager.RootDir;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string target = Path.Combine(dir, info.Dll);

                // 本地已经是一模一样的官方版本：不重复下载，直接告知已安装。
                if (File.Exists(target))
                {
                    string localHex = Sha256File(target);
                    if (string.Equals(localHex, info.Sha256, StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                byte[] data = DownloadVerified(info);
                if (data == null)
                {
                    error = "下载官方插件失败，请检查网络后重试。";
                    return false;
                }

                string tmp = Path.Combine(dir, info.Dll + ".download");
                try
                {
                    File.WriteAllBytes(tmp, data);
                    try
                    {
                        File.Copy(tmp, target, true);
                    }
                    catch (Exception exCopy)
                    {
                        // 正在运行的 MVPlayer 已加载同名 dll 时文件会被占用：
                        // 放进 pending，下次启动在扫描插件之前自动替换。
                        string pend = Path.Combine(dir, "pending");
                        if (!Directory.Exists(pend)) Directory.CreateDirectory(pend);
                        File.Copy(tmp, Path.Combine(pend, info.Dll), true);
                        staged = true;
                        Log.Warn("[installer] 目标插件被占用，已转入待生效队列：" + exCopy.Message);
                    }
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }

                changed = true;
                Log.Info("[installer] 已安装官方插件 " + info.Id + "（" + info.Dll + "，"
                         + data.Length + " 字节" + (staged ? "，下次启动生效" : "") + "）");
                return true;
            }
            catch (Exception ex)
            {
                error = "安装插件失败：" + ex.Message;
                Log.Warn("[installer] 安装官方插件失败：" + ex.Message);
                return false;
            }
        }

        private static byte[] DownloadVerified(OfficialPluginInfo info)
        {
            string[] urls = new string[]
            {
                OfficialPlugins.CdnBase + info.Dll,
                OfficialPlugins.RawBase + info.Dll
            };
            for (int i = 0; i < urls.Length; i++)
            {
                try
                {
                    byte[] bytes = DownloadBytes(urls[i], 8000);
                    if (bytes == null || bytes.Length == 0)
                    {
                        Log.Warn("[installer] 下载内容为空：" + urls[i]);
                        continue;
                    }
                    string hex = Sha256Hex(bytes);
                    if (!string.Equals(hex, info.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Warn("[installer] SHA256 校验失败：" + urls[i]);
                        continue;
                    }
                    return bytes;
                }
                catch (Exception ex)
                {
                    Log.Warn("[installer] 从 " + urls[i] + " 下载失败：" + ex.Message);
                }
            }
            return null;
        }

        private static byte[] DownloadBytes(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            req.UserAgent = "MVPlayer-Native/" + MVPlayerNative.AppInfo.Version;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream stream = resp.GetResponseStream())
            {
                if (stream == null) return null;
                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] buf = new byte[16384];
                    int n;
                    while ((n = stream.Read(buf, 0, buf.Length)) > 0)
                    {
                        ms.Write(buf, 0, n);
                        if (ms.Length > 8 * 1024 * 1024) throw new IOException("插件文件过大");
                    }
                    return ms.ToArray();
                }
            }
        }

        private static string Sha256File(string path)
        {
            try
            {
                using (FileStream fs = File.OpenRead(path))
                using (SHA256 sha = SHA256.Create())
                {
                    return Hex(sha.ComputeHash(fs));
                }
            }
            catch
            {
                return null;
            }
        }

        private static string Sha256Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
                return Hex(sha.ComputeHash(data));
        }

        private static string Hex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }
    }
}