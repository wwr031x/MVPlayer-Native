// AI 音质重制（实验性，可选）：后台调用 Overtone 把有损流重制为 48kHz/24bit FLAC 并缓存。
// 关键原则：绝不阻塞播放。首播直接放原始音源，重制在后台排队；缓存就绪后下次播放
// 自动走本地 FLAC（零网络、零模型等待），因此不会给切歌/起播增加延迟。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Player
{
    internal sealed class AiEnhanceService : IDisposable
    {
        private const string CacheVersion = "overtone-v1";
        private const int MaxQueue = 8;
        // 后台只吃一半核心（上限 4），给播放解码/界面留出余量，避免 AI 重制反过来造成卡顿。
        private static int SidecarThreads
        {
            get
            {
                int n = Environment.ProcessorCount - 1;
                if (n < 1) n = 1;
                if (n > 4) n = 4;
                return n;
            }
        }

        private readonly StreamResolver _resolver;
        private readonly Settings _settings;
        private readonly object _gate = new object();
        private readonly Queue<Job> _queue = new Queue<Job>();
        private readonly HashSet<string> _queued = new HashSet<string>();
        private readonly HashSet<string> _failed = new HashSet<string>();
        private Thread _worker;
        private AutoResetEvent _wake = new AutoResetEvent(false);
        private volatile bool _disposed;
        private Process _proc;
        private string _pythonPath;
        private bool _scriptWritten;
        private string _status = "空闲";
        private string _activeKey;
        private int _activePercent = -1;
        private bool _gpuChecked;
        private bool _gpuOk;
        private bool _cpuSkipLogged;

        public event Action<Song, string> Completed;
        public event Action<Song, string> Failed;

        private sealed class Job
        {
            public Song Song;
            public string Key;
            public string CachePath;
            public string Name;
        }

        public AiEnhanceService(StreamResolver resolver, Settings settings)
        {
            _resolver = resolver;
            _settings = settings;
        }

        public string StatusText
        {
            get
            {
                if (!CanUseGpuEnhance())
                    return "未运行：当前 AI 运行时无 CUDA GPU（CPU 重制约需 15 倍歌长，已自动跳过）";
                lock (_gate) { return _status; }
            }
        }

        /// <summary>当前配置的 AI 运行时是否具备可用的 CUDA GPU；CPU 版 PyTorch 返回 false。</summary>
        public bool GpuAvailable
        {
            get { return CanUseGpuEnhance(); }
        }

        private bool CanUseGpuEnhance()
        {
            if (_gpuChecked) return _gpuOk;
            _gpuChecked = true;
            _gpuOk = false;
            try
            {
                string configured = (_settings.AiEnhancePython ?? "").Trim();
                string py = "";
                if (configured.Length == 0)
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    string[] bundled =
                    {
                        Path.Combine(local, "MVPlayerNative", "ai-runtime", "python", "python.exe"),
                        Path.Combine(local, "MVPlayerNative", "ai-runtime", "python.exe"),
                        Path.Combine(baseDir, "ai-runtime", "python", "python.exe"),
                        Path.Combine(baseDir, "ai-runtime", "python.exe"),
                        Path.Combine(profile, "MVPlayerAI", "python", "python.exe")
                    };
                    for (int i = 0; i < bundled.Length; i++)
                        if (File.Exists(bundled[i])) { py = bundled[i]; break; }
                }
                else if (configured.IndexOf('\\') >= 0 || configured.IndexOf('/') >= 0)
                {
                    if (File.Exists(configured)) py = configured;
                }

                if (py.Length > 0)
                {
                    string root = Path.GetDirectoryName(py) ?? "";
                    string[] libs =
                    {
                        Path.Combine(root, "Lib", "site-packages", "torch", "lib"),
                        Path.Combine(root, "lib", "site-packages", "torch", "lib"),
                        Path.Combine(root, "..", "Lib", "site-packages", "torch", "lib"),
                        Path.Combine(root, "..", "lib", "python3", "site-packages", "torch", "lib")
                    };
                    for (int i = 0; i < libs.Length; i++)
                    {
                        try
                        {
                            if (!Directory.Exists(libs[i])) continue;
                            if (Directory.GetFiles(libs[i], "*cuda*").Length == 0) return false;
                            _gpuOk = ProbeCuda(py);
                            return _gpuOk;
                        }
                        catch { }
                    }
                }

                string probePy = py.Length > 0 ? py : FindPython();
                if (string.IsNullOrEmpty(probePy)) return false;
                _gpuOk = ProbeCuda(probePy);
                return _gpuOk;
            }
            catch { _gpuOk = false; return false; }
        }

        private static bool ProbeCuda(string python)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = python,
                    Arguments = "-c \"import torch; print('CUDA' if torch.cuda.is_available() else 'CPU')\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    if (!p.WaitForExit(6000))
                    {
                        try { p.Kill(); } catch { }
                        return false;
                    }
                    string outText = p.StandardOutput.ReadToEnd();
                    return p.ExitCode == 0 && outText.IndexOf("CUDA", StringComparison.Ordinal) >= 0;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// 查某首歌是否正在 AI 队列中：queued 表示等待中，active 表示正在跑模型，
        /// percent 为当前处理进度（-1 表示尚无进度）。底部控制栏据此显示「AI 正在修复音质」。
        /// </summary>
        public bool TryGetEnhanceState(Song s, out bool active, out int percent)
        {
            active = false;
            percent = -1;
            if (_disposed || s == null || !_settings.AiEnhance) return false;
            if (!CanUseGpuEnhance()) return false;
            string key;
            try { key = KeyFor(s); } catch { return false; }
            lock (_gate)
            {
                if (_activeKey == key)
                {
                    active = true;
                    percent = _activePercent;
                    return true;
                }
                return _queued.Contains(key);
            }
        }

        private string CacheRoot
        {
            get
            {
                string baseDir = Log.CacheDir;
                if (string.IsNullOrEmpty(baseDir))
                    baseDir = Path.Combine(Path.GetTempPath(), "MVPlayerNative");
                string dir = Path.Combine(baseDir, "ai");
                try { Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        // ------------------------------------------------------------ 命中/排队

        public string TryGetCachedPath(Song s)
        {
            if (_disposed || s == null || !_settings.AiEnhance) return null;
            if (!AudioEnhancer.ShouldEnhanceSong(s)) return null;
            try
            {
                string p = CachePathFor(s);
                return IsValidFlac(p) ? p : null;
            }
            catch { return null; }
        }

        public void DiscardCache(Song s)
        {
            if (s == null) return;
            try
            {
                string p = CachePathFor(s);
                if (!string.IsNullOrEmpty(p) && File.Exists(p)) File.Delete(p);
            }
            catch { }
        }

        public void QueueSong(Song s)
        {
            if (_disposed || s == null || !_settings.AiEnhance) return;
            if (!AudioEnhancer.ShouldEnhanceSong(s)) return;
            if (!CanUseGpuEnhance())
            {
                if (!_cpuSkipLogged)
                {
                    _cpuSkipLogged = true;
                    Log.Info("AI 重制已跳过：当前内置运行时无 CUDA GPU（Overtone CPU 重制约需 15 倍歌长），继续使用实时低音质后优化");
                }
                return;
            }
            string key, path;
            try
            {
                key = KeyFor(s);
                path = CachePathFor(s);
            }
            catch { return; }
            if (IsValidFlac(path)) return;
            lock (_gate)
            {
                if (_disposed || _failed.Contains(key) || _queued.Contains(key)) return;
                if (_queue.Count >= MaxQueue) return;
                _queued.Add(key);
                _queue.Enqueue(new Job
                {
                    Song = CloneSong(s),
                    Key = key,
                    CachePath = path,
                    Name = s.Name ?? ""
                });
                if (_worker == null)
                {
                    _worker = new Thread(WorkerLoop);
                    _worker.IsBackground = true;
                    _worker.Name = "mvplayer-ai-enhance";
                    _worker.Start();
                }
            }
            _wake.Set();
        }

        public void ClearFailed()
        {
            lock (_gate) { _failed.Clear(); }
        }

        // ------------------------------------------------------------ 后台线程

        private void WorkerLoop()
        {
            while (!_disposed)
            {
                Job job = null;
                int left = 0;
                lock (_gate)
                {
                    if (_queue.Count > 0)
                    {
                        job = _queue.Dequeue();
                        left = _queue.Count;
                    }
                }
                if (job == null)
                {
                    try { _wake.WaitOne(1000); } catch { }
                    continue;
                }

                lock (_gate)
                {
                    _activeKey = job.Key;
                    _activePercent = -1;
                    _status = "后台重制中：" + ShortName(job.Name) + (left > 0 ? "（待处理 " + left + " 首）" : "");
                }
                Log.Info("AI 重制开始：" + job.Name);
                try
                {
                    bool produced = ProcessJob(job);
                    lock (_gate)
                    {
                        _queued.Remove(job.Key);
                        _activeKey = null;
                        _activePercent = -1;
                        _status = produced
                            ? "已完成：" + ShortName(job.Name) + "（下次播放自动启用）"
                            : "已跳过无损源：" + ShortName(job.Name);
                    }
                    if (produced)
                    {
                        Log.Info("AI 重制完成：" + job.Name + " → " + job.CachePath);
                        Action<Song, string> h = Completed;
                        if (h != null) { try { h(job.Song, job.CachePath); } catch { } }
                    }
                    else
                    {
                        Log.Info("AI 重制跳过（已解析为无损源）：" + job.Name);
                    }
                }
                catch (Exception ex)
                {
                    if (_disposed) break;
                    lock (_gate)
                    {
                        _queued.Remove(job.Key);
                        _activeKey = null;
                        _activePercent = -1;
                        _failed.Add(job.Key);
                        _status = "失败：" + ShortName(ex.Message);
                    }
                    string msg = PlayFailText.Short(ex);
                    Log.Warn("AI 重制失败：" + job.Name + " · " + msg);
                    Action<Song, string> h = Failed;
                    if (h != null) { try { h(job.Song, msg); } catch { } }
                }
            }
        }

        private bool ProcessJob(Job job)
        {
            string python = FindPython();
            if (string.IsNullOrEmpty(python))
                throw new Exception("AI 重制组件不可用：未找到内置运行时");

            string script = EnsureSidecarScript();
            string inputFile = null;
            bool deleteInput = false;
            string tmpOut = job.CachePath + "." + Guid.NewGuid().ToString("N") + ".tmp.flac";
            try
            {
                Song srcSong;
                if (job.Song.Source == Src.Local)
                {
                    if (string.IsNullOrEmpty(job.Song.Id) || !File.Exists(job.Song.Id))
                        throw new Exception("本地文件不存在");
                    inputFile = job.Song.Id;
                    srcSong = job.Song;
                }
                else
                {
                    Song snap = CloneSong(job.Song);
                    snap.WantedLevel = string.IsNullOrEmpty(_settings.Quality) ? "auto" : _settings.Quality;
                    if (string.IsNullOrEmpty(snap.StreamUrl))
                    {
                        ResolveOutcome ro = null;
                        try { ro = _resolver.ResolveSongAsync(snap, CancellationToken.None).GetAwaiter().GetResult(); }
                        catch (Exception ex) { throw new Exception("解析音源失败：" + PlayFailText.Short(ex)); }
                        if (_disposed) return false;
                        if (ro == null || !ro.Ok || ro.Song == null || string.IsNullOrEmpty(ro.Song.StreamUrl))
                            throw new Exception("无法获取可下载的音源地址");
                        srcSong = ro.Song;
                    }
                    else srcSong = snap;
                    if (!AudioEnhancer.ShouldEnhanceSong(srcSong))
                        return false;
                    inputFile = DownloadToTempOrResolve(srcSong);
                    if (inputFile == null) return false;
                    deleteInput = true;
                }

                if (_disposed) return false;
                string variant = string.IsNullOrEmpty(_settings.AiEnhanceModel) ? "small" : _settings.AiEnhanceModel;
                if (variant != "base") variant = "small";
                RunSidecar(python, script, inputFile, tmpOut, variant, job.Name);
                if (_disposed) return false;
                if (!IsValidFlac(tmpOut))
                    throw new Exception("AI 输出不是有效 FLAC 文件");
                try { if (File.Exists(job.CachePath)) File.Delete(job.CachePath); } catch { }
                File.Move(tmpOut, job.CachePath);
                PruneCache();
                return true;
            }
            finally
            {
                try { if (File.Exists(tmpOut)) File.Delete(tmpOut); } catch { }
                if (deleteInput && !string.IsNullOrEmpty(inputFile))
                {
                    try { if (File.Exists(inputFile)) File.Delete(inputFile); } catch { }
                }
            }
        }

        // ------------------------------------------------------------ Python / sidecar

        private string FindPython()
        {
            string configured = (_settings.AiEnhancePython ?? "").Trim();
            if (configured.Length > 0)
            {
                if (configured.IndexOf('\\') >= 0 || configured.IndexOf('/') >= 0)
                    return File.Exists(configured) ? configured : null;
                return CanRun(configured) ? configured : null;
            }
            if (_pythonPath != null) return _pythonPath.Length > 0 ? _pythonPath : null;
            // 自动探测随软件/本机预置的 AI 运行时，用户无需任何配置。
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] bundled =
            {
                Path.Combine(local, "MVPlayerNative", "ai-runtime", "python", "python.exe"),
                Path.Combine(local, "MVPlayerNative", "ai-runtime", "python.exe"),
                Path.Combine(baseDir, "ai-runtime", "python", "python.exe"),
                Path.Combine(baseDir, "ai-runtime", "python.exe"),
                Path.Combine(profile, "MVPlayerAI", "python", "python.exe")
            };
            for (int i = 0; i < bundled.Length; i++)
            {
                try
                {
                    if (File.Exists(bundled[i]) && CanRun(bundled[i]))
                    {
                        _pythonPath = bundled[i];
                        return _pythonPath;
                    }
                }
                catch { }
            }
            string[] candidates = { "python", "py", "python3" };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (CanRun(candidates[i]))
                {
                    _pythonPath = candidates[i];
                    return _pythonPath;
                }
            }
            _pythonPath = "";
            return null;
        }

        private static bool CanRun(string exe)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "--version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    if (!p.WaitForExit(4000))
                    {
                        try { p.Kill(); } catch { }
                        return false;
                    }
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private string EnsureSidecarScript()
        {
            string path = Path.Combine(CacheRoot, "overtone_sidecar.py");
            if (_scriptWritten && File.Exists(path)) return path;
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, SidecarScript, new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            _scriptWritten = true;
            return path;
        }

        private void RunSidecar(string python, string script, string input, string output, string variant, string jobName)
        {
            var psi = new ProcessStartInfo();
            psi.FileName = python;
            string modelDir = Path.Combine(CacheRoot, "overtone-" + variant);
            psi.Arguments = Quote(script) + " --input " + Quote(input) + " --output " + Quote(output)
                + " --variant " + variant + " --threads " + SidecarThreads
                + " --model-dir " + Quote(modelDir);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.WorkingDirectory = CacheRoot;
            try
            {
                psi.EnvironmentVariables["OMP_NUM_THREADS"] = SidecarThreads.ToString();
                psi.EnvironmentVariables["MKL_NUM_THREADS"] = SidecarThreads.ToString();
                psi.EnvironmentVariables["OPENBLAS_NUM_THREADS"] = SidecarThreads.ToString();
                psi.EnvironmentVariables["NUMEXPR_NUM_THREADS"] = SidecarThreads.ToString();
                psi.EnvironmentVariables["HF_HUB_DISABLE_TELEMETRY"] = "1";
            }
            catch { }

            Process p = new Process();
            p.StartInfo = psi;
            p.Start();
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            lock (_gate) { _proc = p; }
            StringBuilder outBuf = new StringBuilder();
            StringBuilder errBuf = new StringBuilder();
            DataReceivedEventHandler onOut = delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                string line = e.Data;
                lock (outBuf) { outBuf.AppendLine(line); }
                if (line.StartsWith("PROGRESS ", StringComparison.Ordinal))
                {
                    string[] seg = line.Split(' ');
                    int done, total;
                    if (seg.Length >= 3 && int.TryParse(seg[1], out done) && int.TryParse(seg[2], out total) && total > 0)
                    {
                        int pct = done * 100 / total;
                        if (pct > 99) pct = 99;
                        lock (_gate)
                        {
                            _activePercent = pct;
                            _status = "后台重制中：" + ShortName(jobName) + "（" + pct + "%）";
                        }
                    }
                }
            };
            DataReceivedEventHandler onErr = delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                lock (errBuf) { errBuf.AppendLine(e.Data); }
            };
            try
            {
                p.OutputDataReceived += onOut;
                p.ErrorDataReceived += onErr;
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                int waited = 0;
                const int maxWait = 90 * 60 * 1000;
                while (!p.WaitForExit(500))
                {
                    if (_disposed)
                    {
                        try { p.Kill(); } catch { }
                        throw new OperationCanceledException();
                    }
                    waited += 500;
                    if (waited >= maxWait)
                    {
                        try { p.Kill(); } catch { }
                        throw new Exception("AI 重制超时");
                    }
                }
                try { p.WaitForExit(); } catch { }
                string stdout = "", stderr = "";
                lock (outBuf) { stdout = outBuf.ToString(); }
                lock (errBuf) { stderr = errBuf.ToString(); }
                if (p.ExitCode != 0)
                {
                    string detail = (stderr ?? "").Trim();
                    if (detail.Length == 0) detail = (stdout ?? "").Trim();
                    if (detail.Length > 320) detail = detail.Substring(0, 320);
                    throw new Exception(detail.Length > 0 ? detail : ("AI 引擎退出码 " + p.ExitCode));
                }
            }
            finally
            {
                lock (_gate) { if (ReferenceEquals(_proc, p)) _proc = null; }
                try { p.Dispose(); } catch { }
            }
        }

        private static string Quote(string s)
        {
            return "\"" + (s ?? "").Replace("\"", "\\\"") + "\"";
        }

        // ------------------------------------------------------------ 下载音源

        private string DownloadToTempOrResolve(Song s)
        {
            try { return DownloadToTemp(s); }
            catch (Exception first)
            {
                if (_disposed) throw;
                if (s == null || s.Source == Src.Local) throw;
                Log.Warn("AI 下载音源失败，重新解析后重试：" + PlayFailText.Short(first));
                Song fresh = CloneSong(s);
                fresh.StreamUrl = "";
                fresh.Referer = null;
                fresh.Cookie = null;
                ResolveOutcome ro = null;
                try { ro = _resolver.ResolveSongAsync(fresh, CancellationToken.None).GetAwaiter().GetResult(); }
                catch (Exception ex) { throw new Exception("解析音源失败：" + PlayFailText.Short(ex)); }
                if (_disposed) return null;
                if (ro == null || !ro.Ok || ro.Song == null || string.IsNullOrEmpty(ro.Song.StreamUrl))
                    throw first;
                if (!AudioEnhancer.ShouldEnhanceSong(ro.Song)) return null;
                return DownloadToTemp(ro.Song);
            }
        }

        private string DownloadToTemp(Song s)
        {
            if (s == null || string.IsNullOrEmpty(s.StreamUrl))
                throw new Exception("音源地址为空");
            string ext = ".mp3";
            string tmp = Path.Combine(CacheRoot, "src_" + Guid.NewGuid().ToString("N") + ext);
            bool moved = false;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(s.StreamUrl);
                req.Method = "GET";
                req.Timeout = 30000;
                req.ReadWriteTimeout = 120000;
                req.AllowAutoRedirect = true;
                req.UserAgent = NetSession.DesktopUa;
                req.Accept = "*/*";
                req.KeepAlive = false;
                req.Proxy = null;
                if (!string.IsNullOrEmpty(s.Referer)) req.Referer = s.Referer;
                if (!string.IsNullOrEmpty(s.Cookie)) req.Headers["Cookie"] = s.Cookie;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream rs = resp.GetResponseStream())
                {
                    string finalExt = GuessAudioExt(s.StreamUrl, resp.ContentType);
                    if (finalExt != ext)
                    {
                        string newTmp = Path.ChangeExtension(tmp, finalExt);
                        tmp = newTmp;
                    }
                    using (FileStream fs = File.Create(tmp))
                    {
                        if (rs == null) throw new Exception("音源响应为空");
                        byte[] buf = new byte[64 * 1024];
                        int n;
                        long total = 0;
                        while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (_disposed) throw new OperationCanceledException();
                            fs.Write(buf, 0, n);
                            total += n;
                            if (total > 512L * 1024L * 1024L) throw new Exception("音源文件过大");
                        }
                    }
                }
                FileInfo fi = new FileInfo(tmp);
                if (!fi.Exists || fi.Length < 1024) throw new Exception("下载到的音源为空");
                moved = true;
                return tmp;
            }
            finally
            {
                if (!moved)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        }

        private static string GuessAudioExt(string url, string contentType)
        {
            string u = (url ?? "").ToLowerInvariant();
            int q = u.IndexOf('?');
            if (q >= 0) u = u.Substring(0, q);
            if (u.EndsWith(".flac")) return ".flac";
            if (u.EndsWith(".wav")) return ".wav";
            if (u.EndsWith(".ogg") || u.EndsWith(".opus")) return ".ogg";
            if (u.EndsWith(".m4a") || u.EndsWith(".mp4") || u.EndsWith(".aac")) return ".m4a";
            if (u.EndsWith(".mp3")) return ".mp3";
            string ct = (contentType ?? "").ToLowerInvariant();
            if (ct.IndexOf("flac") >= 0) return ".flac";
            if (ct.IndexOf("wav") >= 0) return ".wav";
            if (ct.IndexOf("ogg") >= 0 || ct.IndexOf("opus") >= 0) return ".ogg";
            if (ct.IndexOf("mp4") >= 0 || ct.IndexOf("m4a") >= 0 || ct.IndexOf("aac") >= 0) return ".m4a";
            return ".mp3";
        }

        // ------------------------------------------------------------ 缓存

        private string KeyFor(Song s)
        {
            string model = string.IsNullOrEmpty(_settings.AiEnhanceModel) ? "small" : _settings.AiEnhanceModel;
            string raw = CacheVersion + "|" + model + "|" + s.Source + "|" + (s.Id ?? "") + "|" + (s.MediaMid ?? "");
            if (s.Source == Src.Local)
            {
                try
                {
                    FileInfo fi = new FileInfo(s.Id ?? "");
                    if (fi.Exists) raw += "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                }
                catch { }
            }
            return StableHash(raw);
        }

        private string CachePathFor(Song s)
        {
            return Path.Combine(CacheRoot, KeyFor(s) + ".flac");
        }

        private static bool IsValidFlac(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                FileInfo fi = new FileInfo(path);
                if (fi.Length < 1024) return false;
                using (FileStream fs = File.OpenRead(path))
                {
                    byte[] b = new byte[4];
                    int n = fs.Read(b, 0, 4);
                    return n == 4 && b[0] == (byte)'f' && b[1] == (byte)'L'
                        && b[2] == (byte)'a' && b[3] == (byte)'C';
                }
            }
            catch { return false; }
        }

        private static string StableHash(string s)
        {
            // FNV-1a 64-bit：跨进程稳定，不依赖 .NET 的随机字符串哈希。
            ulong h = 14695981039346656037UL;
            byte[] bytes = Encoding.UTF8.GetBytes(s ?? "");
            for (int i = 0; i < bytes.Length; i++)
            {
                h ^= bytes[i];
                h *= 1099511628211UL;
            }
            return h.ToString("x16");
        }

        private void PruneCache()
        {
            try
            {
                string[] files = Directory.GetFiles(CacheRoot, "*.flac");
                if (files.Length <= 16) return;
                long total = 0;
                for (int i = 0; i < files.Length; i++)
                {
                    try { total += new FileInfo(files[i]).Length; } catch { }
                }
                const long limit = 1536L * 1024L * 1024L;
                if (total <= limit) return;
                Array.Sort(files, delegate(string a, string b)
                {
                    try { return File.GetLastWriteTimeUtc(a).CompareTo(File.GetLastWriteTimeUtc(b)); }
                    catch { return 0; }
                });
                for (int i = 0; i < files.Length - 8 && total > limit; i++)
                {
                    try
                    {
                        long len = new FileInfo(files[i]).Length;
                        File.Delete(files[i]);
                        total -= len;
                    }
                    catch { }
                }
            }
            catch { }
        }

        // ------------------------------------------------------------ 其它

        private static Song CloneSong(Song s)
        {
            Song c = new Song();
            c.Source = s.Source;
            c.Id = s.Id;
            c.MediaMid = s.MediaMid;
            c.AlbumId = s.AlbumId;
            c.Name = s.Name;
            c.Artists = s.Artists == null ? new List<string>() : new List<string>(s.Artists);
            c.Album = s.Album;
            c.PicUrl = s.PicUrl;
            c.DurationMs = s.DurationMs;
            c.Fee = s.Fee;
            c.StreamUrl = s.StreamUrl;
            c.Referer = s.Referer;
            c.Cookie = s.Cookie;
            c.Quality = s.Quality;
            c.WantedLevel = s.WantedLevel;
            return c;
        }

        private static string ShortName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 24 ? s.Substring(0, 23) + "…" : s;
        }

        public void Dispose()
        {
            _disposed = true;
            try { _wake.Set(); } catch { }
            Process p = null;
            lock (_gate) { p = _proc; _proc = null; }
            if (p != null)
            {
                try { if (!p.HasExited) p.Kill(); } catch { }
            }
        }

        // ------------------------------------------------------------ 内嵌 sidecar
        // 单 exe 构建不依赖外部 tools 目录：运行时把脚本写到 cache/ai/overtone_sidecar.py。
        // 脚本中的字符串全部使用单引号，避免 C# @"" 转义。
        private const string SidecarScript = @"#!/usr/bin/env python3
'''MVPlayer experimental AI audio enhancer sidecar (Overtone, 48 kHz stereo).'''
from __future__ import annotations

import argparse
import os
import sys


def parse_args():
    p = argparse.ArgumentParser(description='Enhance one audio file with Overtone')
    p.add_argument('--input', required=True)
    p.add_argument('--output', required=True)
    p.add_argument('--variant', default='small', choices=['small', 'base'])
    p.add_argument('--steps', type=int, default=2)
    p.add_argument('--threads', type=int, default=2)
    p.add_argument('--model-dir', default='')
    return p.parse_args()


def enhance_with_progress(model, wav, steps, chunk_seconds, overlap, seed):
    import numpy as np
    import torch
    from overtone.spectral import SAMPLE_RATE, HOP_LENGTH

    wav = np.ascontiguousarray(wav, dtype=np.float32)
    N = wav.shape[1]
    chunk_frames = max(64, int(round(chunk_seconds * SAMPLE_RATE / HOP_LENGTH)))
    chunk_len = (chunk_frames - 1) * HOP_LENGTH
    hop = max(HOP_LENGTH * 8, int(chunk_len * (1.0 - overlap)))
    use_amp = model.device.type in ('cuda', 'mps') and model.dtype != torch.float32
    if N <= chunk_len:
        x = torch.from_numpy(wav).unsqueeze(0).to(model.device)
        with torch.amp.autocast(model.device.type, dtype=model.dtype, enabled=use_amp):
            y = model.model.enhance_wav(x, steps=steps, solver='euler', seed=seed)
        print('PROGRESS 1 1', flush=True)
        return y[0].float().cpu().numpy()

    positions = []
    pos = 0
    while pos < N:
        positions.append(pos)
        if min(N, pos + chunk_len) == N:
            break
        pos += hop
    total = len(positions)
    out = np.zeros((2, N), dtype=np.float64)
    w_sum = np.zeros((1, N), dtype=np.float64)
    fade = int(chunk_len - hop)
    win = np.ones(chunk_len, dtype=np.float64)
    if fade > 0:
        ramp = 0.5 * (1.0 - np.cos(np.linspace(0.0, np.pi, fade)))
        win[:fade] = ramp
        win[-fade:] = ramp[::-1]
    for chunk_idx, pos in enumerate(positions):
        end = min(N, pos + chunk_len)
        seg = wav[:, pos:end]
        orig_l = seg.shape[1]
        if orig_l < chunk_len:
            seg = np.pad(seg, ((0, 0), (0, chunk_len - orig_l)), mode='reflect')
        x = torch.from_numpy(seg).unsqueeze(0).to(model.device)
        with torch.amp.autocast(model.device.type, dtype=model.dtype, enabled=use_amp):
            y = model.model.enhance_wav(x, steps=steps, solver='euler', seed=seed + chunk_idx)
        y_np = y[0].float().cpu().numpy()[:, :orig_l]
        w_seg = win[:orig_l].copy()
        if pos == 0:
            w_seg[:fade] = 1.0
        if end == N:
            w_seg[-min(fade, orig_l):] = 1.0
        out[:, pos:end] += y_np * w_seg[None, :]
        w_sum[:, pos:end] += w_seg[None, :]
        print('PROGRESS %d %d' % (chunk_idx + 1, total), flush=True)
    return (out / np.maximum(w_sum, 1e-8)).astype(np.float32)


def main():
    args = parse_args()
    if not os.path.isfile(args.input):
        raise FileNotFoundError('input not found: ' + args.input)
    out_dir = os.path.dirname(os.path.abspath(args.output))
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)

    import torch
    if args.threads > 0:
        try:
            torch.set_num_threads(args.threads)
        except Exception:
            pass
    try:
        torch.set_num_interop_threads(1)
    except Exception:
        pass

    from overtone import Overtone
    from overtone.inference import load_audio, save_audio

    device = 'auto'
    fp16 = False
    try:
        if torch.cuda.is_available():
            fp16 = True
    except Exception:
        pass
    model = None
    md = args.model_dir
    if md:
        weights = os.path.join(md, 'overtone-' + args.variant + '.safetensors')
        config = os.path.join(md, 'overtone-' + args.variant + '.json')
        if os.path.isfile(weights) and os.path.isfile(config):
            model = Overtone.from_local(weights, config, device=device, fp16=fp16)
    if model is None:
        raise FileNotFoundError('Overtone model weights not found in ' + md)
    wav = load_audio(args.input)
    out = enhance_with_progress(model, wav, steps=max(1, args.steps),
                                chunk_seconds=2.72, overlap=0.25, seed=42)
    save_audio(args.output, out, subtype='PCM_24')
    print('OK ' + args.output)
    return 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except Exception as exc:
        print('ERR ' + repr(exc), file=sys.stderr)
        sys.exit(1)
";
    }
}