// Qishui signed-page login engine.
//
// Douyin passport rejects qishui QR login requests (get_qrcode / check_qrconnect)
// unless they are signed by the official security component bdms.js (a_bogus).
// That component only runs inside a real browser page. So this helper:
//   1. launches Edge (or Chrome) headless with a throw-away profile + CDP port;
//   2. opens https://api.qishui.com/ and loads bdms.js there, calls bdms.init;
//   3. sends the passport XHRs from inside that page so bdms signs them;
//   4. reads qishui.com cookies back through CDP Network.getAllCookies.
//
// ASCII only on purpose: csc 4.0 compiles with the system ANSI code page.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    internal sealed class QishuiSignedPage : IDisposable
    {
        public sealed class Response
        {
            public int HttpStatus;
            public string Url;
            public string Text;
            public string Error;
        }

        private const string PageOrigin = "https://api.qishui.com";
        private const string BdmsUrl = "https://lf-headquarters-speed.yhgfb-cn-static.com/obj/rc-client-security/web/stable/1.0.0.41/bdms.js";
        private const string DesktopUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/146.0.0.0 Safari/537.36";

        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        private static readonly object LiveLock = new object();
        private static readonly List<QishuiSignedPage> Live = new List<QishuiSignedPage>();

        static QishuiSignedPage()
        {
            try { AppDomain.CurrentDomain.ProcessExit += delegate { CloseAll(); }; } catch { }
        }

        private Process _proc;
        private string _udd;
        private int _port;
        private ClientWebSocket _ws;
        private int _seq;
        private string _msToken;
        private bool _disposed;

        // Persistent passport identity (16-digit device id, 15-digit install id, uuid.login).
        public string DeviceId;
        public string InstallId;
        public string PortraitId;

        public bool IsOpen { get { return _ws != null && _ws.State == WebSocketState.Open; } }

        // ---------------------------------------------------------------- static helpers

        public static bool IsSupported()
        {
            return !string.IsNullOrEmpty(FindBrowser());
        }

        public static string FindBrowser()
        {
            // Optional override (custom install path / test harness).
            try
            {
                string env = Environment.GetEnvironmentVariable("MV_QISHUI_BROWSER");
                if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
            }
            catch { }
            string[] fixedPaths =
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe"
            };
            for (int i = 0; i < fixedPaths.Length; i++)
            {
                try { if (File.Exists(fixedPaths[i])) return fixedPaths[i]; } catch { }
            }

            string[] roots =
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application",
                @"C:\Program Files\Microsoft\Edge\Application",
                @"C:\Program Files\Google\Chrome\Application",
                @"C:\Program Files (x86)\Google\Chrome\Application"
            };
            string[] leafs = { "msedge.exe", "chrome.exe" };
            for (int r = 0; r < roots.Length; r++)
            {
                try
                {
                    if (!Directory.Exists(roots[r])) continue;
                    string[] dirs = Directory.GetDirectories(roots[r]);
                    Array.Sort(dirs);
                    for (int i = dirs.Length - 1; i >= 0; i--)
                    {
                        for (int k = 0; k < leafs.Length; k++)
                        {
                            string exe = Path.Combine(dirs[i], leafs[k]);
                            if (File.Exists(exe)) return exe;
                        }
                    }
                    for (int k = 0; k < leafs.Length; k++)
                    {
                        string exe = Path.Combine(roots[r], leafs[k]);
                        if (File.Exists(exe)) return exe;
                    }
                }
                catch { }
            }

            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string[] localPaths =
                {
                    Path.Combine(local, @"Google\Chrome\Application\chrome.exe"),
                    Path.Combine(local, @"Microsoft\Edge\Application\msedge.exe")
                };
                for (int i = 0; i < localPaths.Length; i++)
                {
                    if (File.Exists(localPaths[i])) return localPaths[i];
                }
            }
            catch { }
            return null;
        }

        private static void CloseAll()
        {
            List<QishuiSignedPage> copy;
            lock (LiveLock) { copy = new List<QishuiSignedPage>(Live); Live.Clear(); }
            for (int i = 0; i < copy.Count; i++)
            {
                try { copy[i].DisposeBrowser(); } catch { }
            }
        }

        // Kill msedge/chrome processes left over from a previous (force-killed) MVPlayer run:
        // they still carry our throw-away profile dir ("mvqs-...") in their command line.
        public static void KillOrphanBrowsers()
        {
            try
            {
                var searcher = new System.Management.ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='msedge.exe' OR Name='chrome.exe'");
                var kills = new List<int>();
                foreach (System.Management.ManagementObject mo in searcher.Get())
                {
                    try
                    {
                        string cl = Convert.ToString(mo["CommandLine"]) ?? "";
                        if (cl.IndexOf("mvqs-", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            cl.IndexOf("--type=", StringComparison.Ordinal) < 0)
                        {
                            kills.Add(Convert.ToInt32(mo["ProcessId"]));
                        }
                    }
                    catch { }
                    finally { try { mo.Dispose(); } catch { } }
                }
                try { searcher.Dispose(); } catch { }
                for (int i = 0; i < kills.Count; i++)
                {
                    try
                    {
                        var psi = new ProcessStartInfo("taskkill", "/F /T /PID " + kills[i]);
                        psi.UseShellExecute = false;
                        psi.CreateNoWindow = true;
                        using (Process kp = Process.Start(psi)) { }
                        Log.Info("[qs] killed orphan signed-page browser pid=" + kills[i]);
                    }
                    catch { }
                }
                CleanOldTempProfiles();
            }
            catch (Exception ex) { Log.Warn("[qs] orphan browser cleanup failed: " + ex.Message); }
        }

        private static void CleanOldTempProfiles()
        {
            try
            {
                string[] dirs = Directory.GetDirectories(Path.GetTempPath(), "mvqs-*");
                for (int i = 0; i < dirs.Length; i++)
                {
                    try
                    {
                        if ((DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dirs[i])).TotalMinutes < 1) continue;
                        Directory.Delete(dirs[i], true);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static string IdentityPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MVPlayerNative", "qishui-device.json");
        }

        private static bool IsDigits(string s, int len)
        {
            if (string.IsNullOrEmpty(s) || s.Length != len) return false;
            for (int i = 0; i < s.Length; i++) { if (s[i] < '0' || s[i] > '9') return false; }
            return true;
        }

        private static string RandomDigits(int n)
        {
            byte[] b = new byte[n];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            var sb = new StringBuilder(n);
            sb.Append((char)('1' + (b[0] % 9)));
            for (int k = 1; k < n; k++) sb.Append((char)('0' + (b[k] % 10)));
            return sb.ToString();
        }

        // msToken shape accepted by bdms: 118 base64url chars + "==" (88 random bytes).
        private static string MakeMsToken()
        {
            byte[] b = new byte[88];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            string s = Convert.ToBase64String(b).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            return s + "==";
        }

        private static string Md5Upper(string s)
        {
            using (var md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("X2"));
                return sb.ToString();
            }
        }

        private static string FormEncode(IDictionary<string, string> form)
        {
            var sb = new StringBuilder();
            foreach (var kv in form)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value ?? ""));
            }
            return sb.ToString();
        }

        private void LoadIdentity()
        {
            string path = IdentityPath();
            try
            {
                if (File.Exists(path))
                {
                    J j = J.Parse(File.ReadAllText(path, Encoding.UTF8));
                    string d = j.Str("device_id");
                    string i = j.Str("install_id");
                    string p = j.Str("portrait_id");
                    if (IsDigits(d, 16) && IsDigits(i, 15) && p.EndsWith(".login", StringComparison.Ordinal))
                    {
                        DeviceId = d; InstallId = i; PortraitId = p;
                        return;
                    }
                }
            }
            catch { }

            DeviceId = RandomDigits(16);
            InstallId = RandomDigits(15);
            PortraitId = Guid.NewGuid().ToString() + ".login";
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var d = new Dictionary<string, object>();
                d["device_id"] = DeviceId;
                d["install_id"] = InstallId;
                d["portrait_id"] = PortraitId;
                File.WriteAllText(path, J.ToJson(d), Encoding.UTF8);
            }
            catch { }
        }

        // ---------------------------------------------------------------- lifecycle

        public async Task<bool> OpenAsync(CancellationToken ct)
        {
            _disposed = false;
            string browser = FindBrowser();
            if (string.IsNullOrEmpty(browser))
            {
                Log.Warn("[qs] signed page: no Edge/Chrome found");
                return false;
            }
            LoadIdentity();
            _msToken = MakeMsToken();

            bool ok = await StartBrowserAsync(browser, true, ct).ConfigureAwait(false);
            if (!ok && !ct.IsCancellationRequested)
            {
                Log.Warn("[qs] signed page: headless launch failed, retry with a normal window");
                DisposeBrowser();
                ok = await StartBrowserAsync(browser, false, ct).ConfigureAwait(false);
            }
            if (!ok) return false;

            lock (LiveLock) { Live.Add(this); }

            try
            {
                await CdpAsync("Page.enable", null, 4000, ct).ConfigureAwait(false);
                await CdpAsync("Runtime.enable", null, 4000, ct).ConfigureAwait(false);
                await CdpAsync("Network.enable", null, 4000, ct).ConfigureAwait(false);

                var ua = new Dictionary<string, object>();
                ua["userAgent"] = DesktopUa;
                ua["acceptLanguage"] = "zh-CN,zh;q=0.9";
                ua["platform"] = "Win32";
                await CdpAsync("Network.setUserAgentOverride", ua, 4000, ct).ConfigureAwait(false);

                var nav = new Dictionary<string, object>();
                nav["url"] = PageOrigin + "/";
                await CdpAsync("Page.navigate", nav, 8000, ct).ConfigureAwait(false);

                bool ready = false;
                for (int i = 0; i < 40 && !ct.IsCancellationRequested; i++)
                {
                    await Task.Delay(300, ct).ConfigureAwait(false);
                    string st = await EvaluateStringAsync(
                        "(location.origin === 'https://api.qishui.com' && document.readyState === 'complete') ? ('ok|' + location.href) : ('wait|' + location.href + '|' + document.readyState)",
                        3000, ct).ConfigureAwait(false);
                    if (st != null && st.StartsWith("ok|", StringComparison.Ordinal)) { ready = true; break; }
                }
                if (!ready)
                {
                    Log.Warn("[qs] signed page: api.qishui.com page not ready");
                    return false;
                }

                string boot = await EvaluateStringAsync(BuildBootstrapJs(), 30000, ct).ConfigureAwait(false);
                if (boot != "ok")
                {
                    Log.Warn("[qs] signed page: bdms bootstrap failed: " + (boot ?? "null"));
                    return false;
                }
                Log.Info("[qs] signed page ready (bdms signed, device=" + DeviceId.Substring(0, 4) + "****)");
                return true;
            }
            catch (OperationCanceledException) { return false; }
            catch (Exception ex)
            {
                Log.Warn("[qs] signed page open error: " + ex.Message);
                return false;
            }
        }

        private async Task<bool> StartBrowserAsync(string exe, bool headless, CancellationToken ct)
        {
            try
            {
                _udd = Path.Combine(Path.GetTempPath(), "mvqs-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_udd);
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] signed page: temp profile error: " + ex.Message);
                return false;
            }

            // Prefer a concrete free port: --remote-debugging-port=0 works in headless mode
            // (DevToolsActivePort file), but a fixed port also lets the headed fallback be
            // probed over /json/version without relying on that file.
            int wantPort = PickFreePort();
            string args =
                (headless ? "--headless=new " : "--new-window ") +
                "--disable-gpu --disable-dev-shm-usage --no-first-run --no-default-browser-check " +
                "--disable-extensions --disable-sync --disable-background-networking --mute-audio " +
                "--window-size=1280,900 --remote-debugging-port=" + (wantPort > 0 ? wantPort : 0) +
                " --user-data-dir=\"" + _udd + "\" about:blank";

            try
            {
                var psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = args;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                _proc = Process.Start(psi);
                if (_proc == null) { Log.Warn("[qs] signed page: browser did not start"); return false; }
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] signed page: launch error: " + ex.Message);
                return false;
            }

            // Chromium writes the ephemeral DevTools port to <profile>/DevToolsActivePort.
            string portFile = Path.Combine(_udd, "DevToolsActivePort");
            int port = 0;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 12000 && !ct.IsCancellationRequested)
            {
                bool exited = false;
                try { exited = _proc.HasExited; } catch { exited = true; }
                if (exited) break;
                if (port <= 0 && File.Exists(portFile))
                {
                    try
                    {
                        string[] lines = File.ReadAllLines(portFile);
                        if (lines.Length > 0) int.TryParse(lines[0].Trim(), out port);
                    }
                    catch { }
                }
                if (port <= 0 && wantPort > 0)
                {
                    string ver = await HttpGetStringAsync("http://127.0.0.1:" + wantPort + "/json/version", 700).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(ver)) port = wantPort;
                }
                if (port > 0) break;
                try { await Task.Delay(200, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return false; }
            }
            if (port <= 0)
            {
                Log.Warn("[qs] signed page: no DevTools port from browser");
                return false;
            }
            _port = port;

            string wsUrl = null;
            for (int i = 0; i < 40 && wsUrl == null && !ct.IsCancellationRequested; i++)
            {
                wsUrl = await FindPageWsAsync(port).ConfigureAwait(false);
                if (wsUrl == null) await Task.Delay(250, ct).ConfigureAwait(false);
            }
            if (string.IsNullOrEmpty(wsUrl))
            {
                Log.Warn("[qs] signed page: no page target in browser");
                return false;
            }

            try
            {
                _ws = new ClientWebSocket();
                _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(8000);
                    await _ws.ConnectAsync(new Uri(wsUrl), cts.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] signed page: cdp connect error: " + ex.Message);
                return false;
            }
            return true;
        }

        private static int PickFreePort()
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int p = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();
                return p;
            }
            catch { return 0; }
        }

        private static async Task<string> HttpGetStringAsync(string url, int timeoutMs)
        {
            try
            {
                using (var cts = new CancellationTokenSource(timeoutMs))
                {
                    var resp = await Http.GetAsync(url, cts.Token).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode) return null;
                    return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
            catch { return null; }
        }

        private static async Task<string> FindPageWsAsync(int port)
        {
            try
            {
                string json = await HttpGetStringAsync("http://127.0.0.1:" + port + "/json/list", 1500).ConfigureAwait(false);
                J root = J.Parse(json);
                if (!root.IsArray) return null;
                string fallback = null;
                foreach (J it in root.ItemsList())
                {
                    if (it.Str("type") != "page") continue;
                    string ws = it.Str("webSocketDebuggerUrl");
                    if (string.IsNullOrEmpty(ws)) continue;
                    string url = it.Str("url");
                    if (url.StartsWith(PageOrigin, StringComparison.OrdinalIgnoreCase)) return ws;
                    if (fallback == null) fallback = ws;
                }
                return fallback;
            }
            catch { return null; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { if (_ws != null) { try { _ws.Abort(); } catch { } try { _ws.Dispose(); } catch { } _ws = null; } } catch { }
            DisposeBrowser();
            lock (LiveLock) { Live.Remove(this); }
        }

        private void DisposeBrowser()
        {
            int pid = 0;
            try { if (_proc != null && !_proc.HasExited) pid = _proc.Id; } catch { }
            try { if (_proc != null) _proc.Kill(); } catch { }
            if (pid > 0)
            {
                try
                {
                    bool win = Environment.OSVersion.Platform == PlatformID.Win32NT;
                    if (win)
                    {
                        var psi = new ProcessStartInfo("taskkill", "/F /T /PID " + pid);
                        psi.UseShellExecute = false;
                        psi.CreateNoWindow = true;
                        Process.Start(psi);
                    }
                }
                catch { }
            }
            try { if (_proc != null) _proc.Dispose(); } catch { }
            _proc = null;
            _port = 0;
            string dir = _udd;
            _udd = null;
            if (!string.IsNullOrEmpty(dir))
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
                if (Directory.Exists(dir))
                {
                    // Child processes may still hold files for a moment: retry in background.
                    Task.Run(delegate
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            try
                            {
                                System.Threading.Thread.Sleep(500);
                                if (!Directory.Exists(dir)) return;
                                Directory.Delete(dir, true);
                                return;
                            }
                            catch { }
                        }
                    });
                }
            }
        }

        // ---------------------------------------------------------------- CDP

        private static async Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        }

        private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
        {
            byte[] buf = new byte[16384];
            using (var ms = new MemoryStream())
            {
                while (true)
                {
                    var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false);
                    if (r.MessageType == WebSocketMessageType.Close) return null;
                    if (r.Count > 0) ms.Write(buf, 0, r.Count);
                    if (r.EndOfMessage) break;
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private async Task<J> CdpAsync(string method, Dictionary<string, object> prms, int timeoutMs, CancellationToken ct)
        {
            if (_ws == null || _ws.State != WebSocketState.Open) return null;
            int id = Interlocked.Increment(ref _seq);
            var msg = new Dictionary<string, object>();
            msg["id"] = id;
            msg["method"] = method;
            if (prms != null) msg["params"] = prms;

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(timeoutMs);
                try
                {
                    await SendTextAsync(_ws, J.ToJson(msg), cts.Token).ConfigureAwait(false);
                    while (true)
                    {
                        string raw = await ReceiveTextAsync(_ws, cts.Token).ConfigureAwait(false);
                        if (raw == null) return null;
                        if (raw.Length == 0) continue;
                        J m = J.Parse(raw);
                        if (m.Long("id") != id) continue;
                        if (!m.At("error").IsNull)
                        {
                            Log.Warn("[qs] cdp " + method + " error: " + m.At("error.message").Str());
                            return null;
                        }
                        return m.At("result");
                    }
                }
                catch (OperationCanceledException)
                {
                    if (!ct.IsCancellationRequested) Log.Warn("[qs] cdp " + method + " timeout");
                    return null;
                }
                catch (Exception ex)
                {
                    Log.Warn("[qs] cdp " + method + " failed: " + ex.Message);
                    return null;
                }
            }
        }

        private async Task<string> EvaluateStringAsync(string expression, int timeoutMs, CancellationToken ct)
        {
            var p = new Dictionary<string, object>();
            p["expression"] = expression;
            p["awaitPromise"] = true;
            p["returnByValue"] = true;
            p["timeout"] = timeoutMs;

            J res = await CdpAsync("Runtime.evaluate", p, timeoutMs + 4000, ct).ConfigureAwait(false);
            if (res == null) return null;
            J ex = res.At("exceptionDetails");
            if (!ex.IsNull)
            {
                Log.Warn("[qs] page js exception: " + ex.At("exception.description").Str() + " " + ex.At("text").Str());
                return null;
            }
            J val = res.At("result.value");
            if (val.IsNull) return "";
            return val.Str();
        }

        private string BuildBootstrapJs()
        {
            string ms = J.ToJson(_msToken);
            string sdk = J.ToJson(BdmsUrl);
            var sb = new StringBuilder();
            sb.Append("(async () => { try {");
            sb.Append(" if (location.origin !== 'https://api.qishui.com') return 'ERR origin=' + location.origin;");
            sb.Append(" localStorage.setItem('xmst', ").Append(ms).Append(");");
            sb.Append(" localStorage.setItem('xmsty', ").Append(ms).Append(");");
            sb.Append(" window.__mvMs = ").Append(ms).Append(";");
            sb.Append(" await new Promise((resolve, reject) => {");
            sb.Append("   const s = document.createElement('script'); s.charset = 'utf-8'; s.src = ").Append(sdk).Append(";");
            sb.Append("   const t = setTimeout(() => reject(new Error('sdk timeout')), 15000);");
            sb.Append("   s.onload = () => { clearTimeout(t); resolve(); };");
            sb.Append("   s.onerror = () => { clearTimeout(t); reject(new Error('sdk error')); };");
            sb.Append("   document.head.appendChild(s);");
            sb.Append(" });");
            sb.Append(" if (!window.bdms || typeof window.bdms.init !== 'function') return 'ERR sdk missing';");
            sb.Append(" await window.bdms.init({ aid: 386088, paths: ['/passport'] });");
            sb.Append(" return 'ok';");
            sb.Append(" } catch (e) { return 'ERR ' + (e && e.message ? e.message : e); } })()");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- passport calls

        /// <summary>One bdms-signed passport request sent from inside the page.</summary>
        public async Task<Response> RequestAsync(string path, IDictionary<string, string> query,
            IDictionary<string, string> form, CancellationToken ct)
        {
            if (!IsOpen) return null;

            // send_code / validate_code（2046 二次验证）在官方实现里走 lite 版 jssdk query，
            // 与 check_qrconnect 的 normal 版不同；字段集与顺序对齐 SolitudeKing/music-lib 的抓包还原。
            bool lite = path != null &&
                (path.IndexOf("/passport/web/send_code", StringComparison.Ordinal) >= 0 ||
                 path.IndexOf("/passport/web/validate_code", StringComparison.Ordinal) >= 0 ||
                 path.IndexOf("/passport/upsms/verify", StringComparison.Ordinal) >= 0);

            var prms = new Dictionary<string, string>();
            if (lite)
            {
                prms["passport_jssdk_version"] = "5.1.2";
                prms["passport_jssdk_type"] = "lite";
                prms["is_from_ttaccountsdk"] = "1";
                prms["aid"] = "386088";
                prms["language"] = "zh";
                prms["account_app_language"] = "en-US";
                prms["new_authn_sdk_version"] = "1.0.0.404-web";
                prms["is_new_login"] = "1";
                prms["is_from_iesaccountsaas"] = "1";
                prms["device_id"] = DeviceId;
                prms["install_id"] = InstallId;
                prms["did"] = DeviceId;
                prms["iid"] = InstallId;
                prms["device_platform"] = "PC";
                prms["version_code"] = "3.5.2";
            }
            else
            {
                prms["aid"] = "386088";
                prms["passport_jssdk_version"] = "2.4.13";
                prms["passport_jssdk_type"] = "normal";
                prms["is_from_ttaccountsdk"] = "1";
                prms["language"] = "zh";
                prms["account_sdk_source"] = "web";
                prms["p_js_v"] = "2.4.13";
                prms["p_js_t"] = "pro";
                prms["p_zt"] = "3.3.5";
                prms["p_ver"] = "1.0.29";
                prms["p_bd"] = "1.0.0.41";
                prms["is_from_iesaccountsaas"] = "1";
                prms["request_host"] = "app://resources";
                prms["is_new_login"] = "1";
                prms["device_platform"] = "PC";
                prms["version_code"] = "3.5.2";
                prms["account_sdk_source_info"] = "00";
                prms["device_id"] = DeviceId;
                prms["did"] = DeviceId;
                prms["install_id"] = InstallId;
                prms["iid"] = InstallId;
            }
            string trace = Guid.NewGuid().ToString("N");
            prms["biz_trace_id"] = trace.Substring(0, 8);
            if (query != null)
            {
                foreach (var kv in query) prms[kv.Key] = kv.Value;
            }

            Dictionary<string, string> cookies = await GetQishuiCookiesAsync(ct).ConfigureAwait(false);
            var headers = new Dictionary<string, string>();
            headers["Accept"] = lite ? "application/json, text/plain, */*" : "application/json, text/javascript";
            if (lite)
            {
                // bytedance passport 的设备票据头（music-lib 注明为校验验证码所必需）
                headers["bd-ticket-guard-version"] = "2";
                headers["bd-ticket-guard-iteration-version"] = "2";
                headers["bd-ticket-guard-ree-public-key"] = "BAnIxKL96Jby5x+Um9i7HZ2c8O6lfZJRxm6yk73Mqcr06l2qIw2iqu2Mtm3U/6OI98usukA9dqxUlsctVWK9rKA=";
                headers["bd-ticket-guard-server-cert-sn"] = "0";
            }
            // 二次验证（send_code / validate_code）必须把 std_verify_flow_id 放进
            // X-Tt-Passport-Verify-Portrait，否则服务端不认这次验证码（validate 返回 1202）。
            string verifyPortrait = PortraitId;
            if (form != null)
            {
                string flowId = null;
                if (form.TryGetValue("std_verify_flow_id", out flowId) && !string.IsNullOrEmpty(flowId)) verifyPortrait = flowId;
            }
            headers["X-Tt-Passport-Verify-Portrait"] = verifyPortrait;
            headers["X-Tt-Passport-Trace-Id"] = prms["biz_trace_id"];
            headers["X-Tt-Trace-Id"] = "00-" + trace + "-" + trace.Substring(0, 16) + "-01";
            string csrf = null;
            if (cookies == null || !cookies.TryGetValue("passport_csrf_token", out csrf) || string.IsNullOrEmpty(csrf))
            {
                if (cookies != null) cookies.TryGetValue("passport_csrf_token_default", out csrf);
            }
            if (!string.IsNullOrEmpty(csrf)) headers["X-Tt-Passport-Csrf-Token"] = csrf;

            string body = null;
            if (form != null)
            {
                body = FormEncode(form);
                headers["Content-Type"] = "application/x-www-form-urlencoded";
                headers["X-Ss-Stub"] = Md5Upper(body);
            }

            var sb = new StringBuilder();
            sb.Append("(async () => {");
            sb.Append(" const u = new URL(").Append(J.ToJson(PageOrigin + path)).Append(");");
            sb.Append(" const p = ").Append(J.ToJson(prms)).Append(";");
            sb.Append(" for (const k in p) u.searchParams.set(k, p[k]);");
            sb.Append(" u.searchParams.set('msToken', window.__mvMs || '');");
            sb.Append(" return await new Promise(resolve => {");
            sb.Append("  const x = new XMLHttpRequest();");
            sb.Append("  x.open(").Append(form != null ? "'POST'" : "'GET'").Append(", u.href, true);");
            sb.Append("  x.withCredentials = true; x.timeout = 20000;");
            sb.Append("  const h = ").Append(J.ToJson(headers)).Append(";");
            sb.Append("  for (const k in h) x.setRequestHeader(k, h[k]);");
            sb.Append("  x.onload = () => resolve(JSON.stringify({status:x.status, url:x.responseURL, text:x.responseText}));");
            sb.Append("  x.onerror = () => resolve(JSON.stringify({status:0, err:'xhr'}));");
            sb.Append("  x.ontimeout = () => resolve(JSON.stringify({status:0, err:'timeout'}));");
            sb.Append("  x.send(").Append(form != null ? J.ToJson(body) : "null").Append(");");
            sb.Append(" });");
            sb.Append("})()");

            string raw = await EvaluateStringAsync(sb.ToString(), 26000, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(raw))
            {
                var bad = new Response();
                bad.Error = "no response";
                return bad;
            }
            J r = J.Parse(raw);
            var resp = new Response();
            resp.HttpStatus = (int)r.Long("status");
            resp.Url = r.Str("url");
            resp.Text = r.Str("text");
            resp.Error = r.Str("err");
            return resp;
        }

        /// <summary>Top-level navigation (used to follow redirect_url and harvest cookies).</summary>
        public async Task<bool> NavigateAsync(string url, int waitMs, CancellationToken ct)
        {
            if (!IsOpen || string.IsNullOrEmpty(url)) return false;
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return false;
            var nav = new Dictionary<string, object>();
            nav["url"] = url;
            J r = await CdpAsync("Page.navigate", nav, 8000, ct).ConfigureAwait(false);
            if (waitMs > 0)
            {
                try { await Task.Delay(waitMs, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return false; }
            }
            return r != null;
        }

        public async Task<Dictionary<string, string>> GetQishuiCookiesAsync(CancellationToken ct)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            J res = await CdpAsync("Network.getAllCookies", null, 6000, ct).ConfigureAwait(false);
            if (res == null) return dict;
            foreach (J c in res.At("cookies").ItemsList())
            {
                string domain = c.Str("domain");
                if (domain.IndexOf("qishui.com", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string name = c.Str("name");
                if (string.IsNullOrEmpty(name)) continue;
                dict[name] = c.Str("value");
            }
            return dict;
        }

        /// <summary>Cookie header to hand to the platform session (qishui.com jar only).</summary>
        public async Task<string> BuildCookieHeaderAsync(CancellationToken ct)
        {
            Dictionary<string, string> dict = await GetQishuiCookiesAsync(ct).ConfigureAwait(false);
            var sb = new StringBuilder();
            foreach (var kv in dict)
            {
                if (string.IsNullOrEmpty(kv.Value)) continue;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.ToString();
        }
    }
}