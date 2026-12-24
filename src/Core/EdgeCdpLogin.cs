using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MVPlayerNative.Core
{
    /// <summary>
    /// Automatic login via a dedicated Edge profile + Chrome DevTools Protocol.
    ///
    /// Why not read the Cookies SQLite directly:
    ///  - Chromium 127+ App-Bound Encryption (cookie prefix v20) binds the key to the
    ///    browser application, so a third-party process cannot decrypt it with DPAPI.
    ///  - Chromium 136+ ignores --remote-debugging-port on the default user-data-dir.
    ///
    /// We therefore launch Edge with a private user-data-dir (created by this app),
    /// open the platform login page, and ask the browser itself (CDP
    /// Network.getAllCookies) for the plaintext cookies. The user only scans/logs in;
    /// no manual cookie copy is needed.
    ///
    /// This file is ASCII-only on purpose (the build compiles without a BOM).
    /// Chinese UI text lives in MainForm.Login.cs.
    /// </summary>
    public static class EdgeCdpLogin
    {
        private sealed class PlatformSpec
        {
            public string Url;
            public string[] Hosts;
            public string[] MustHave;

            // Qishui only: cookies on this domain are the real PC-API login state.
            // Douyin-domain cookies are the SSO source and are only a fallback.
            public string PrimaryDomain;

            // Qishui only: after the Douyin login is detected, navigate here once to
            // let the SSO redirect plant qishui.com cookies.
            public string SsoUrl;

            // Qishui only: non-empty strong session keys. A bare anonymous
            // "sessionid" (guest) is not enough.
            public string[] StrongKeys;
        }

        private static PlatformSpec Spec(string src)
        {
            if (src == Src.QQ)
            {
                return new PlatformSpec
                {
                    Url = "https://y.qq.com/",
                    Hosts = new[] { "y.qq.com", "qq.com", "c.y.qq.com" },
                    MustHave = new[] { "qm_keyst", "qqmusic_key", "wxskey", "p_skey" }
                };
            }
            if (src == Src.Kugou)
            {
                return new PlatformSpec
                {
                    Url = "https://www.kugou.com/",
                    Hosts = new[] { "kugou.com", "www.kugou.com", "login-user.kugou.com" },
                    MustHave = new[] { "t", "token", "KuGoo" }
                };
            }
            if (src == Src.Qishui)
            {
                return new PlatformSpec
                {
                    // The scan/login itself goes through the Douyin account system.
                    Url = "https://music.douyin.com/",
                    Hosts = new[]
                    {
                        "douyin.com", "qishui.com", "api.qishui.com",
                        "music.douyin.com", "www.qishui.com"
                    },
                    MustHave = new[] { "sessionid", "sessionid_ss", "sid_guard", "sid_tt" },
                    PrimaryDomain = "qishui.com",
                    SsoUrl = "https://www.qishui.com/",
                    StrongKeys = new[] { "sid_guard", "sessionid_ss", "sid_tt" }
                };
            }
            return new PlatformSpec
            {
                Url = "https://music.163.com/",
                Hosts = new[] { "music.163.com", "163.com", "interface.music.163.com" },
                MustHave = new[] { "MUSIC_U" }
            };
        }

        public static string FindEdge()
        {
            string[] candidates =
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
            };
            foreach (string p in candidates)
            {
                if (File.Exists(p)) return p;
            }
            try
            {
                string root = @"C:\Program Files (x86)\Microsoft\Edge\Application";
                if (Directory.Exists(root))
                {
                    string[] dirs = Directory.GetDirectories(root);
                    Array.Sort(dirs);
                    for (int i = dirs.Length - 1; i >= 0; i--)
                    {
                        string exe = Path.Combine(dirs[i], "msedge.exe");
                        if (File.Exists(exe)) return exe;
                    }
                }
            }
            catch { }
            return null;
        }

        public static string ProfileDir()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MVPlayerNative", "edge-login");
            try { Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        /// <summary>
        /// Launch the dedicated Edge profile (if needed) and poll CDP until a usable
        /// cookie string is found, the timeout elapses, or the caller cancels.
        /// Returns the merged "k=v; ..." cookie string, or null on failure/timeout.
        /// onStatus (optional) receives human-readable progress for the login card.
        /// </summary>
        public static async Task<string> WaitForCookieAsync(
            string src, int port, int timeoutMs, CancellationToken ct, Action<string> onStatus,
            string startUrl = null, bool autoSsoNavigation = true)
        {
            PlatformSpec spec = Spec(src);
            string launchUrl = string.IsNullOrEmpty(startUrl) ? spec.Url : startUrl;
            string edge = FindEdge();
            if (string.IsNullOrEmpty(edge))
            {
                Log.Warn("edge cdp: msedge.exe not found");
                return null;
            }

            if (!await IsPortReady(port))
            {
                try
                {
                    var psi = new ProcessStartInfo();
                    psi.FileName = edge;
                    psi.Arguments =
                        "--remote-debugging-port=" + port +
                        " --user-data-dir=\"" + ProfileDir() + "\"" +
                        " --no-first-run --no-default-browser-check" +
                        " --new-window \"" + launchUrl + "\"";
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    Log.Info("edge cdp: launched dedicated profile, port " + port);
                }
                catch (Exception ex)
                {
                    Log.Warn("edge cdp: launch failed: " + ex.Message);
                    return null;
                }
            }

            string[] preferHosts = BuildPreferHosts(spec);
            bool primaryFlow = !string.IsNullOrEmpty(spec.PrimaryDomain);
            DateTime lastNav = DateTime.MinValue;
            string phase = "";

            var sw = Stopwatch.StartNew();
            while (!ct.IsCancellationRequested && sw.ElapsedMilliseconds < timeoutMs)
            {
                try { await Task.Delay(1500, ct); }
                catch (TaskCanceledException) { return null; }

                string wsUrl = await GetPageWebSocketUrl(port, preferHosts);
                if (string.IsNullOrEmpty(wsUrl)) continue;

                string json = await GetAllCookiesJson(wsUrl, ct);
                if (string.IsNullOrEmpty(json)) continue;

                if (primaryFlow)
                {
                    CookieBag bag = ParseCookies(json, spec);
                    if (bag == null) continue;

                    // Real Qishui PC-API session: cookies planted on qishui.com.
                    if (bag.PrimaryStrong)
                    {
                        Log.Info("edge cdp: " + src +
                                 " qishui-domain login ready; keys: " + DomainKeySummary(bag));
                        string merged = MergeCookieString(bag.Primary, bag.Fallback);
                        if (!string.IsNullOrEmpty(merged))
                        {
                            Log.Info("edge cdp: captured " + merged.Length + " chars for " + src);
                            return merged;
                        }
                    }

                    // Douyin account is logged in, but qishui.com cookies have not been
                    // planted yet. The legacy homepage SSO path may navigate once; the
                    // official passport page already performs its own redirect, so do not
                    // interrupt it when autoSsoNavigation is false.
                    if (bag.FallbackStrong)
                    {
                        if (autoSsoNavigation && !string.IsNullOrEmpty(spec.SsoUrl))
                        {
                            if (phase != "sso")
                            {
                                phase = "sso";
                                Log.Info("edge cdp: " + src +
                                         " douyin login detected but no qishui SSO cookie; navigate " +
                                         spec.SsoUrl + "; domains: " + DomainKeySummary(bag));
                                ReportStatus(onStatus, "抖音已登录，正在跳转汽水完成授权…");
                            }

                            if ((DateTime.UtcNow - lastNav).TotalSeconds >= 8)
                            {
                                lastNav = DateTime.UtcNow;
                                await NavigateAsync(wsUrl, spec.SsoUrl, ct);
                            }
                        }
                        else if (phase != "wait-qishui")
                        {
                            phase = "wait-qishui";
                            Log.Info("edge cdp: " + src +
                                     " douyin login detected, waiting for official passport redirect; domains: " +
                                     DomainKeySummary(bag));
                            ReportStatus(onStatus, "已扫码确认，正在等待汽水授权完成…");
                        }
                    }
                    else
                    {
                        if (phase != "wait")
                        {
                            phase = "wait";
                            ReportStatus(onStatus, "请在弹出的浏览器里登录汽水（抖音扫码）");
                        }
                    }
                    continue;
                }

                string cookie = ExtractPlatformCookie(json, spec, src);
                if (!string.IsNullOrEmpty(cookie))
                {
                    Log.Info("edge cdp: captured " + cookie.Length + " chars for " + src);
                    return cookie;
                }
            }

            if (ct.IsCancellationRequested) return null;
            Log.Info("edge cdp: timeout waiting for " + src);
            return null;
        }

        private static string[] BuildPreferHosts(PlatformSpec spec)
        {
            var list = new List<string>();
            if (!string.IsNullOrEmpty(spec.PrimaryDomain)) list.Add(spec.PrimaryDomain);
            try
            {
                string host = new Uri(spec.Url).Host;
                if (!string.IsNullOrEmpty(host) && !list.Contains(host)) list.Add(host);
            }
            catch { }
            foreach (string h in spec.Hosts)
            {
                if (!list.Contains(h)) list.Add(h);
            }
            return list.ToArray();
        }

        private static void ReportStatus(Action<string> onStatus, string text)
        {
            if (onStatus == null) return;
            try { onStatus(text); } catch { }
        }

        private static async Task<bool> IsPortReady(int port)
        {
            string s = await HttpGetString("http://127.0.0.1:" + port + "/json/version", 700);
            return !string.IsNullOrEmpty(s);
        }

        private static async Task<string> GetPageWebSocketUrl(int port, string[] preferHosts)
        {
            string list = await HttpGetString("http://127.0.0.1:" + port + "/json/list", 1500);
            if (string.IsNullOrEmpty(list)) return null;

            J root = J.Parse(list);
            if (!root.IsArray) return null;

            string fallback = null;
            var matched = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (J it in root.ItemsList())
            {
                if (it.At("type").Str() != "page") continue;
                string ws = it.At("webSocketDebuggerUrl").Str();
                if (string.IsNullOrEmpty(ws)) continue;
                if (fallback == null) fallback = ws;

                string url = it.At("url").Str();
                if (string.IsNullOrEmpty(url) || preferHosts == null) continue;

                foreach (string h in preferHosts)
                {
                    if (string.IsNullOrEmpty(h)) continue;
                    if (url.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0 &&
                        !matched.ContainsKey(h))
                    {
                        matched[h] = ws;
                    }
                }
            }

            if (preferHosts != null)
            {
                foreach (string h in preferHosts)
                {
                    string ws;
                    if (!string.IsNullOrEmpty(h) && matched.TryGetValue(h, out ws)) return ws;
                }
            }
            return fallback;
        }

        private static async Task<string> GetAllCookiesJson(string wsUrl, CancellationToken ct)
        {
            using (var ws = new ClientWebSocket())
            {
                var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                linked.CancelAfter(4000);
                try
                {
                    await ws.ConnectAsync(new Uri(wsUrl), linked.Token);
                    await SendText(ws, "{\"id\":1,\"method\":\"Network.enable\"}", linked.Token);
                    await ReceiveUntilId(ws, 1, linked.Token);

                    await SendText(ws, "{\"id\":2,\"method\":\"Network.getAllCookies\"}", linked.Token);
                    string json = await ReceiveUntilId(ws, 2, linked.Token);

                    try
                    {
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
                    }
                    catch { }
                    return json;
                }
                catch
                {
                    return null;
                }
                finally
                {
                    linked.Dispose();
                }
            }
        }

        // Navigate the current page to a URL (used to trigger the Qishui SSO redirect).
        private static async Task NavigateAsync(string wsUrl, string url, CancellationToken ct)
        {
            using (var ws = new ClientWebSocket())
            {
                var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                linked.CancelAfter(5000);
                try
                {
                    await ws.ConnectAsync(new Uri(wsUrl), linked.Token);
                    await SendText(ws, "{\"id\":1,\"method\":\"Page.enable\"}", linked.Token);
                    await ReceiveUntilId(ws, 1, linked.Token);

                    string msg = "{\"id\":2,\"method\":\"Page.navigate\",\"params\":{\"url\":\"" +
                                 url + "\"}}";
                    await SendText(ws, msg, linked.Token);
                    await ReceiveUntilId(ws, 2, linked.Token);

                    try
                    {
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
                    }
                    catch { }
                }
                catch { }
                finally
                {
                    linked.Dispose();
                }
            }
        }

        private static async Task SendText(ClientWebSocket ws, string text, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
        }

        private static async Task<string> ReceiveUntilId(
            ClientWebSocket ws, int wantId, CancellationToken ct)
        {
            var buf = new byte[16384];
            for (int i = 0; i < 60; i++)
            {
                var sb = new StringBuilder();
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                    if (r.MessageType == WebSocketMessageType.Close) return null;
                    if (r.Count > 0) sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                } while (!r.EndOfMessage);

                string msg = sb.ToString();
                J j = J.Parse(msg);
                if (j.At("id").Str() == wantId.ToString()) return msg;
            }
            return null;
        }

        private sealed class CookieBag
        {
            public Dictionary<string, string> All =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Primary =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Fallback =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, List<string>> ByDomain =
                new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            public bool PrimaryStrong;
            public bool FallbackStrong;
        }

        private static CookieBag ParseCookies(string json, PlatformSpec spec)
        {
            J root = J.Parse(json);
            J arr = root.At("result.cookies");
            if (!arr.IsArray) return null;

            var bag = new CookieBag();
            string[] primaryHosts = string.IsNullOrEmpty(spec.PrimaryDomain)
                ? new string[0]
                : new[] { spec.PrimaryDomain };

            foreach (J c in arr.ItemsList())
            {
                string domain = c.At("domain").Str();
                string name = c.At("name").Str();
                string value = c.At("value").Str();
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(value)) continue;
                if (!DomainMatch(domain, spec.Hosts)) continue;

                if (!bag.All.ContainsKey(name)) bag.All[name] = value;

                bool isPrimary = primaryHosts.Length > 0 && DomainMatch(domain, primaryHosts);
                Dictionary<string, string> target = isPrimary ? bag.Primary : bag.Fallback;
                if (!target.ContainsKey(name)) target[name] = value;

                List<string> names;
                if (!bag.ByDomain.TryGetValue(domain, out names))
                {
                    names = new List<string>();
                    bag.ByDomain[domain] = names;
                }
                if (!names.Contains(name)) names.Add(name);
            }

            bag.PrimaryStrong = HasStrong(bag.Primary, spec.StrongKeys);
            bag.FallbackStrong = HasStrong(bag.Fallback, spec.StrongKeys);
            return bag;
        }

        private static bool HasStrong(Dictionary<string, string> cookies, string[] strongKeys)
        {
            if (cookies == null || cookies.Count == 0) return false;
            if (strongKeys == null || strongKeys.Length == 0) return true;

            foreach (string k in strongKeys)
            {
                string v;
                if (!cookies.TryGetValue(k, out v)) continue;
                if (string.IsNullOrEmpty(v)) continue;
                string t = v.Trim();
                if (t.Length > 0 && t != "0" && t != "null" && t != "undefined") return true;
            }
            return false;
        }

        // first-domain cookies win on duplicate names; second fills the rest.
        private static string MergeCookieString(
            Dictionary<string, string> first, Dictionary<string, string> second)
        {
            var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (first != null)
            {
                foreach (KeyValuePair<string, string> kv in first) merged[kv.Key] = kv.Value;
            }
            if (second != null)
            {
                foreach (KeyValuePair<string, string> kv in second)
                {
                    if (!merged.ContainsKey(kv.Key)) merged[kv.Key] = kv.Value;
                }
            }

            var sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in merged)
            {
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.ToString();
        }

        private static string DomainKeySummary(CookieBag bag)
        {
            var db = new StringBuilder();
            foreach (KeyValuePair<string, List<string>> kv in bag.ByDomain)
            {
                if (db.Length > 0) db.Append(" | ");
                db.Append(kv.Key).Append("=[")
                  .Append(string.Join(",", kv.Value.ToArray())).Append("]");
            }
            return db.ToString();
        }

        private static string ExtractPlatformCookie(string json, PlatformSpec spec, string src)
        {
            CookieBag bag = ParseCookies(json, spec);
            if (bag == null) return null;

            bool hasKey = false;
            foreach (string k in spec.MustHave)
            {
                if (bag.All.ContainsKey(k)) { hasKey = true; break; }
            }
            if (!hasKey) return null;

            // Only cookie names and domains are logged, never values.
            try
            {
                Log.Info("edge cdp: " + src + " cookie keys (sid_guard=" +
                         bag.All.ContainsKey("sid_guard") + ",sessionid_ss=" +
                         bag.All.ContainsKey("sessionid_ss") + "): " +
                         DomainKeySummary(bag));
            }
            catch { }

            return MergeCookieString(bag.All, null);
        }

        private static bool DomainMatch(string domain, string[] hosts)
        {
            if (string.IsNullOrEmpty(domain)) return false;
            string d = domain.TrimStart('.');
            foreach (string h in hosts)
            {
                if (d.Equals(h, StringComparison.OrdinalIgnoreCase)) return true;
                if (d.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static async Task<string> HttpGetString(string url, int timeoutMs)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                using (var resp = (HttpWebResponse)await req.GetResponseAsync())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return await sr.ReadToEndAsync();
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
