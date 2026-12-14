// 视频背景解码后端（首选）：ffmpeg 子进程流式解 raw RGB24 帧。
//
// 为什么用它：本机 Media Foundation 没有 HEVC 解码 MFT，微信/iPhone 常见的 HEVC 视频
//   MF 根本解不了；ffmpeg 什么都解。实测 320x180：首帧 ~200ms，之后吞吐 130~200fps；
//   -stream_loop -1 让源无限循环，不用反复起进程。
//
// 进程生命周期（重点，别留孤儿）：
//   * 子进程创建后立刻塞进一个 Job Object（JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE），
//     宿主进程无论正常退出还是崩溃，句柄一关系统就会连带杀掉 ffmpeg，不会堆积。
//   * Close() 里额外 Kill + WaitForExit，切背景/退出时立即回收。
//
// 为什么要单独线程：ffmpeg 灌帧速度远快于消费速度，必须在后台持续读走，否则管道写满
//   会卡住 ffmpeg。读完一帧 sleep 一下形成背压，把产出限速到 ~25fps，CPU 占用很低。
//
// 项目没开 /unsafe，像素搬运一律走 Marshal.Copy。
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace MVPlayerNative.Player
{
    internal sealed class FfmpegVideoDecoder : IDisposable
    {
        private Process _proc;
        private Thread _thread;
        private volatile bool _running;
        private volatile bool _hasNew;
        private byte[] _front;
        private byte[] _back;
        private readonly object _sync = new object();
        private string _path;
        private int _w;
        private int _h;
        private int _frameBytes;
        private int _paceMs;
        private string _lastErr;

        public int Width { get { return _w; } }
        public int Height { get { return _h; } }
        public string LastError { get { return _lastErr; } }

        // ---------------------------------------------------------------- ffmpeg 定位
        // 查找顺序（lead 定的策略）：程序目录 tools\ffmpeg.exe > 程序目录\ffmpeg.exe
        //   > 程序目录 tools\ffmpeg\ffmpeg.exe > PATH > 开发机兜底
        private static string s_ffmpegPath;
        private static bool s_ffmpegSearched;

        public static string FindFfmpeg()
        {
            if (s_ffmpegSearched) return s_ffmpegPath;
            s_ffmpegSearched = true;
            try
            {
                string env = Environment.GetEnvironmentVariable("MVPLAYER_FFMPEG");
                if (IsGood(env)) { s_ffmpegPath = env; return s_ffmpegPath; }

                string baseDir = null;
                try { baseDir = AppDomain.CurrentDomain.BaseDirectory; } catch { }
                if (!string.IsNullOrEmpty(baseDir))
                {
                    string[] rel = new string[]
                    {
                        Path.Combine("tools", "ffmpeg.exe"),
                        "ffmpeg.exe",
                        Path.Combine("tools", "ffmpeg", "ffmpeg.exe"),
                        Path.Combine("bin", "ffmpeg.exe")
                    };
                    for (int i = 0; i < rel.Length; i++)
                    {
                        string p = Path.Combine(baseDir, rel[i]);
                        if (IsGood(p)) { s_ffmpegPath = p; return s_ffmpegPath; }
                    }
                }

                string pathVar = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrEmpty(pathVar))
                {
                    string[] parts = pathVar.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < parts.Length; i++)
                    {
                        try
                        {
                            string p = Path.Combine(parts[i].Trim(), "ffmpeg.exe");
                            if (IsGood(p)) { s_ffmpegPath = p; return s_ffmpegPath; }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            s_ffmpegPath = null;
            return null;
        }

        private static bool IsGood(string p)
        {
            try { return !string.IsNullOrEmpty(p) && File.Exists(p); }
            catch { return false; }
        }

        // ---------------------------------------------------------------- Job Object（防孤儿进程）
        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr attrs, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint len);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        private IntPtr _job = IntPtr.Zero;

        /// <summary>建 Job Object 并打开 KILL_ON_JOB_CLOSE：宿主一死，子进程跟着死。</summary>
        private bool EnsureJob()
        {
            if (_job != IntPtr.Zero) return true;
            try
            {
                _job = CreateJobObject(IntPtr.Zero, null);
                if (_job == IntPtr.Zero) return false;
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                int size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                IntPtr p = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, p, false);
                    if (!SetInformationJobObject(_job, JobObjectExtendedLimitInformation, p, (uint)size))
                    {
                        CloseHandle(_job); _job = IntPtr.Zero;
                        return false;
                    }
                }
                finally { Marshal.FreeHGlobal(p); }
                return true;
            }
            catch { return false; }
        }

        private void KillJob()
        {
            try
            {
                if (_job != IntPtr.Zero) { CloseHandle(_job); _job = IntPtr.Zero; }
            }
            catch { }
        }

        // ---------------------------------------------------------------- 生命周期
        /// <summary>启动解码管线。不等首帧就返回（调用方先画封面，帧到了自然替换）。</summary>
        public bool Open(string path, int w, int h)
        {
            Close();
            string ff = FindFfmpeg();
            if (ff == null) { _lastErr = "未找到 ffmpeg.exe"; return false; }
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { _lastErr = "视频文件不存在"; return false; }
            if (w < 16) w = 320;
            if (h < 16) h = Math.Max(16, w * 9 / 16);

            _path = path; _w = w; _h = h;
            _frameBytes = w * h * 3;
            _front = new byte[_frameBytes];
            _back = new byte[_frameBytes];
            _hasNew = false;
            _paceMs = 40;   // ~25fps 上限，背景用不着更快

            if (!StartProcess(ff)) return false;
            _running = true;
            _thread = new Thread(ReaderLoop);
            _thread.IsBackground = true;
            _thread.Name = "vidbg-ffmpeg";
            _thread.Start();
            return true;
        }

        private bool StartProcess(string ff)
        {
            try
            {
                // cover 缩放：等比放大到铺满再居中裁切，避免背景被拉变形
                string vf = "scale=" + _w + ":" + _h + ":force_original_aspect_ratio=increase,crop=" + _w + ":" + _h;
                string args = "-hide_banner -nostdin -loglevel error -stream_loop -1 -i \"" + _path + "\""
                    + " -an -sn -vf \"" + vf + "\" -f rawvideo -pix_fmt rgb24 -";

                var psi = new ProcessStartInfo(ff, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                var p = new Process();
                p.StartInfo = psi;
                p.ErrorDataReceived += OnStderr;
                p.Start();

                // 挂进 Job Object：宿主异常退出也不会留孤儿 ffmpeg
                try
                {
                    if (EnsureJob()) AssignProcessToJobObject(_job, p.Handle);
                }
                catch { }

                p.BeginErrorReadLine();
                _proc = p;
                _lastErr = null;
                return true;
            }
            catch (Exception ex) { _lastErr = ex.Message; return false; }
        }

        private void OnStderr(object sender, DataReceivedEventArgs e)
        {
            if (e.Data != null && _lastErr == null) _lastErr = e.Data;
        }

        private void ReaderLoop()
        {
            while (_running)
            {
                Stream stdout;
                try
                {
                    if (_proc == null) break;
                    stdout = _proc.StandardOutput.BaseStream;
                }
                catch { break; }

                int got = 0;
                bool broken = false;
                while (got < _frameBytes)
                {
                    if (!_running) return;
                    int n;
                    try { n = stdout.Read(_back, got, _frameBytes - got); }
                    catch { n = 0; broken = true; }
                    if (n <= 0) break;
                    got += n;
                }

                if (got < _frameBytes)
                {
                    if (!_running) return;
                    // 正常情况 -stream_loop -1 会兜住；真到 EOF 就重起一个进程接着放
                    if (broken || !Restart()) return;
                    continue;
                }

                lock (_sync)
                {
                    byte[] t = _front; _front = _back; _back = t;
                    _hasNew = true;
                }
                try { Thread.Sleep(_paceMs); } catch { return; }
            }
        }

        private bool Restart()
        {
            try
            {
                Process old = _proc; _proc = null;
                if (old != null) { try { old.Kill(); } catch { } try { old.WaitForExit(500); } catch { } try { old.Dispose(); } catch { } }
                string ff = FindFfmpeg();
                if (ff == null) return false;
                return StartProcess(ff);
            }
            catch { return false; }
        }

        /// <summary>取一帧；没有新帧返回 null。返回的 Bitmap 由调用方负责释放。</summary>
        public Bitmap Tick()
        {
            if (!_hasNew) return null;
            byte[] src;
            lock (_sync)
            {
                if (!_hasNew) return null;
                _hasNew = false;
                src = _front;
            }
            if (src == null) return null;
            return Rgb24ToBitmap(src, _w, _h);
        }

        /// <summary>RGB24 缓冲 → 24bpp Bitmap。stride 对齐时一次 Marshal.Copy 搞定。</summary>
        internal static Bitmap Rgb24ToBitmap(byte[] src, int w, int h)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            try
            {
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                try
                {
                    int rowBytes = w * 3;
                    if (bd.Stride == rowBytes)
                    {
                        Marshal.Copy(src, 0, bd.Scan0, rowBytes * h);
                    }
                    else
                    {
                        for (int y = 0; y < h; y++)
                        {
                            Marshal.Copy(src, y * rowBytes, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), rowBytes);
                        }
                    }
                }
                finally { bmp.UnlockBits(bd); }
            }
            catch { }
            return bmp;
        }

        public void Close()
        {
            _running = false;
            try
            {
                if (_proc != null)
                {
                    try { _proc.Kill(); } catch { }
                    try { _proc.WaitForExit(500); } catch { }
                    try { _proc.Dispose(); } catch { }
                    _proc = null;
                }
            }
            catch { }
            try
            {
                if (_thread != null && _thread.IsAlive)
                {
                    if (!_thread.Join(600)) { try { _thread.Abort(); } catch { } }
                }
            }
            catch { }
            _thread = null;
            KillJob();
            _hasNew = false;
        }

        public void Dispose() { Close(); }
    }
}
