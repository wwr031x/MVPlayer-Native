// 应用日志：写到 %LOCALAPPDATA%\MVPlayerNative\logs\app.log，出 bug 时能复盘。
using System;
using System.IO;
using System.Text;

namespace MVPlayerNative.Core
{
    public static class Log
    {
        private static readonly object Gate = new object();
        private static string _path;
        private static bool _inited;

        public static string Dir { get; private set; }

        /// <summary>换电脑排查用：一次把运行环境打全。</summary>
        public static void EnvInfo()
        {
            try
            {
                Info("系统：" + System.Environment.OSVersion.VersionString +
                     "  64位进程=" + System.Environment.Is64BitProcess +
                     "  64位系统=" + System.Environment.Is64BitOperatingSystem);
                Info(".NET：" + System.Environment.Version);
                Info("CLR：" + System.Runtime.InteropServices.RuntimeEnvironment.GetSystemVersion());
                Info("机器：" + System.Environment.MachineName + "  用户：" + System.Environment.UserName);
                Info("区域：" + System.Globalization.CultureInfo.CurrentCulture.Name +
                     "  屏幕=" + System.Windows.Forms.Screen.PrimaryScreen.Bounds.Width + "x" +
                     System.Windows.Forms.Screen.PrimaryScreen.Bounds.Height +
                     "  显示器数=" + System.Windows.Forms.Screen.AllScreens.Length);
                Info("程序：" + System.Windows.Forms.Application.ExecutablePath);
                Info("当前目录：" + System.Environment.CurrentDirectory);
            }
            catch { }
        }

        private static void Init()
        {
            if (_inited) return;
            _inited = true;
            try
            {
                Dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MVPlayerNative");
                Directory.CreateDirectory(Dir);
                Directory.CreateDirectory(Path.Combine(Dir, "logs"));
                Directory.CreateDirectory(Path.Combine(Dir, "cache"));
                _path = Path.Combine(Dir, "logs", "app.log");
                // 超过 1.5MB 就轮转一份
                if (File.Exists(_path) && new FileInfo(_path).Length > 1536 * 1024)
                {
                    var old = _path + ".1";
                    try { if (File.Exists(old)) File.Delete(old); File.Move(_path, old); } catch { }
                }
            }
            catch { _path = null; }
        }

        public static string CacheDir
        {
            get { Init(); return Dir == null ? null : Path.Combine(Dir, "cache"); }
        }

        public static void Info(string msg) { Write("INFO", msg); }
        public static void Warn(string msg) { Write("WARN", msg); }
        public static void Error(string msg) { Write("ERR ", msg); }

        public static void Error(string msg, Exception ex)
        {
            Write("ERR ", msg + " :: " + (ex == null ? "" : ex.GetType().Name + ": " + ex.Message));
            if (ex != null && ex.StackTrace != null) Write("ERR ", ex.StackTrace);
        }

        // ---- 日志保护：轮转 + 重复限流 ----
        // 踩过的坑：断网时四个平台的所有请求都在失败重试，每次都写一条带完整 URL 的 WARN，
        // 十小时写出 3.8GB，把磁盘吃满、日志也打不开。这里加两道闸。
        private const long MaxBytes = 3L * 1024L * 1024L;   // 3MB 轮转
        private static long _bytesWritten;
        private static int _writeCount;
        private static string _lastKey;
        private static DateTime _lastKeyTime = DateTime.MinValue;
        private static int _suppressed;

        private static void Rotate()
        {
            try
            {
                for (int i = 3; i >= 1; i--)
                {
                    string src = _path + (i == 1 ? "" : "." + (i - 1));
                    string dst = _path + "." + i;
                    if (File.Exists(src))
                    {
                        try { if (File.Exists(dst)) File.Delete(dst); File.Move(src, dst); }
                        catch { }
                    }
                }
            }
            catch { }
            _bytesWritten = 0;
        }

        private static void Write(string level, string msg)
        {
            Init();
            if (_path == null) return;

            // 同一条消息 1 秒内只写一次（断网重试时会疯狂重复同样几行）
            string key = level + "|" + (msg == null ? "" : msg);
            if (key.Length > 160) key = key.Substring(0, 160);
            DateTime now = DateTime.Now;
            lock (Gate)
            {
                if (key == _lastKey && (now - _lastKeyTime).TotalMilliseconds < 1000)
                {
                    _suppressed++;
                    return;
                }
                if (_suppressed > 0)
                {
                    _lastKey = null;
                    _lastKeyTime = DateTime.MinValue;
                    int n = _suppressed;
                    _suppressed = 0;
                    // 直接写文件，避免递归进限流
                    try
                    {
                        string tail = now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [INFO] （同上重复日志已省略 " + n + " 条）" + Environment.NewLine;
                        File.AppendAllText(_path, tail, Encoding.UTF8);
                        _bytesWritten += tail.Length;
                    }
                    catch { }
                }
                _lastKey = key;
                _lastKeyTime = now;
            }

            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + msg + Environment.NewLine;
                lock (Gate)
                {
                    // 运行中也检查大小：只在 Init 里轮转的话，跑十小时也不会轮转
                    _writeCount++;
                    if (_writeCount % 200 == 0)
                    {
                        try
                        {
                            var fi = new FileInfo(_path);
                            if (fi.Exists) _bytesWritten = fi.Length;
                        }
                        catch { }
                    }
                    if (_bytesWritten > MaxBytes) Rotate();
                    File.AppendAllText(_path, line, Encoding.UTF8);
                    _bytesWritten += line.Length;
                }
            }
            catch { }
            System.Diagnostics.Debug.WriteLine(level + " " + msg);
        }
    }
}
