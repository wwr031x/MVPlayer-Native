// 网络层：每个平台一套 Cookie 容器（登录态互相隔离），统一 UA / 超时 / 重试 / 解压。
// .NET Framework 4.8 自带 HttpClientHandler，够用，不引第三方。
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MVPlayerNative.Core
{
    /// <summary>一个平台的网络会话。</summary>
    public sealed class NetSession
    {
        public readonly string Name;
        public readonly string DefaultReferer;
        public readonly string UserAgent;

        private readonly CookieContainer _cookies = new CookieContainer();
        private readonly HttpClient _http;
        private readonly HttpClient _streamHttp;   // 拉音频流用：不自动解压、超时长
        private readonly HttpClient _imgHttp;      // 封面用：6 秒短超时，失败就放弃别拖累整批

        public const string DesktopUa =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        public NetSession(string name, string referer, string userAgent = null)
        {
            Name = name;
            DefaultReferer = referer;
            UserAgent = string.IsNullOrEmpty(userAgent) ? DesktopUa : userAgent;

            // .NET Framework 的 ServicePoint 默认每主机只允许 2 个并发连接，
            // 首页几十张封面一起下时会排队到 HttpClient.Timeout（14s）后全部报「已取消一个任务」。
            // 这里显式放开并发，并在进程级也抬一次 DefaultConnectionLimit。
            try { System.Net.ServicePointManager.DefaultConnectionLimit = 64; } catch { }

            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseCookies = true,
                CookieContainer = _cookies,
                AllowAutoRedirect = true,
                MaxConnectionsPerServer = 32,
            };
            // 6s：接口正常都是亚秒级，超 6s 基本是对方挂了或网络断了，多等只会拖死首屏（原先 14s×3 次最坏 43s）
            _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(6) };
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
            if (!string.IsNullOrEmpty(referer))
                _http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", referer);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");

            // 专门给封面用的短超时通道：汽水图床（p3-luna.douyinpic.com）经常要十几秒，
            // 走主通道会把整批封面拖到 14s 超时全灭，首页就是一片 ♪ 占位。
            // 封面统一走 180 缩略图（几十 KB），10s 足够；原图几 MB 时 6s 容易被掐断。
            var ih = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseCookies = false,
                AllowAutoRedirect = true,
                MaxConnectionsPerServer = 16,
            };
            _imgHttp = new HttpClient(ih) { Timeout = TimeSpan.FromSeconds(10) };
            _imgHttp.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);

            var sh = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.None,
                UseCookies = false,
                AllowAutoRedirect = true,
                MaxConnectionsPerServer = 16,
            };
            _streamHttp = new HttpClient(sh) { Timeout = TimeSpan.FromMinutes(3) };
            _streamHttp.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        }

        public CookieContainer Cookies { get { return _cookies; } }

        // ------------------------------------------------------------ 基础请求

        public async Task<string> GetAsync(string url, string referer = null, IDictionary<string, string> headers = null,
            CancellationToken ct = default(CancellationToken))
        {
            return await SendAsync(HttpMethod.Get, url, null, referer, headers, null, ct).ConfigureAwait(false);
        }

        public async Task<string> PostFormAsync(string url, IDictionary<string, string> form,
            string referer = null, IDictionary<string, string> headers = null, string contentType = null,
            CancellationToken ct = default(CancellationToken))
        {
            var body = FormEncode(form);
            var ctType = contentType ?? "application/x-www-form-urlencoded; charset=UTF-8";
            return await SendAsync(HttpMethod.Post, url, body, referer, headers, ctType, ct).ConfigureAwait(false);
        }

        public async Task<string> PostJsonAsync(string url, string json,
            string referer = null, IDictionary<string, string> headers = null,
            CancellationToken ct = default(CancellationToken))
        {
            return await SendAsync(HttpMethod.Post, url, json, referer, headers, "application/json; charset=UTF-8", ct)
                .ConfigureAwait(false);
        }

        private async Task<string> SendAsync(HttpMethod method, string url, string body, string referer,
            IDictionary<string, string> headers, string contentType, CancellationToken ct = default(CancellationToken))
        {
            Exception last = null;
            // 只重试 1 次：首页并发拉十几个接口，每个都重试 3 次会把最慢那条拖到几十秒。
            // 真正的容错交给上层（超时先渲染快照 + 后台再刷）。
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using (var req = new HttpRequestMessage(method, url))
                    {
                        if (body != null)
                            req.Content = MakeContent(body, contentType);

                        var refToUse = referer ?? DefaultReferer;
                        if (!string.IsNullOrEmpty(refToUse))
                            req.Headers.TryAddWithoutValidation("Referer", refToUse);
                        if (headers != null)
                            foreach (var kv in headers)
                                req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);

                        using (var resp = await _http.SendAsync(req, ct).ConfigureAwait(false))
                        {
                            var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                            if ((int)resp.StatusCode >= 500) last = new Exception("HTTP " + (int)resp.StatusCode);
                            else return text;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // 上层主动取消（切歌 / 预取被取代 / 首源超时）：请求真的断掉，不重试、不刷警告。
                    // 旧实现完全不接 ct，被放弃的请求还会在后台跑满 6s×2 次，占着连接拖慢下一首。
                    if (ct.IsCancellationRequested) throw;
                    last = ex;
                    // POST 超时不要重试：请求可能已经在服务端生效（发短信 / 校验验证码），
                    // 再提交一次等于连发两次，汽水会直接记「错误次数过多」。
                    if (method == HttpMethod.Post && ex is OperationCanceledException) break;
                }
                if (attempt < 1) await Task.Delay(250, ct).ConfigureAwait(false);
            }
            Log.Warn("[" + Name + "] 请求失败 " + method + " " + Trim(url) + " :: " + Describe(last));
            throw last ?? new Exception("请求失败");
        }

        /// <summary>GetWithStatusAsync 的返回值。C# 5 没有元组，只能自己包一层。</summary>
        public sealed class NetStatus
        {
            public int Status;
            public string Body;
        }

        /// <summary>
        /// 带状态码的 GET。SendAsync 对 4xx 会「成功返回空 body」，插件层因此看不到 403，
        /// 只能记成「空响应（cookie 没接住？）」。风控/限流这类问题必须能看到状态码。
        /// </summary>
        public async Task<NetStatus> GetWithStatusAsync(string url, string referer = null,
            IDictionary<string, string> headers = null, CancellationToken ct = default(CancellationToken))
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                var refToUse = referer ?? DefaultReferer;
                if (!string.IsNullOrEmpty(refToUse))
                    req.Headers.TryAddWithoutValidation("Referer", refToUse);
                if (headers != null)
                    foreach (var kv in headers)
                        req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                try
                {
                    using (var resp = await _http.SendAsync(req, ct).ConfigureAwait(false))
                    {
                        string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return new NetStatus { Status = (int)resp.StatusCode, Body = text };
                    }
                }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested)
                        Log.Warn("[" + Name + "] 状态请求失败 " + Trim(url) + " :: " + Describe(ex));
                    return new NetStatus { Status = 0, Body = null };
                }
            }
        }

        /// <summary>StringContent 的 mediaType 不能带 charset 参数，否则 HttpContent 构造就炸。</summary>
        private static HttpContent MakeContent(string body, string contentType)
        {
            string media = contentType;
            if (string.IsNullOrEmpty(media)) media = "application/x-www-form-urlencoded";
            string charset = "utf-8";
            int semi = media.IndexOf(';');
            if (semi >= 0)
            {
                string tail = media.Substring(semi + 1).Trim();
                media = media.Substring(0, semi).Trim();
                int eq = tail.IndexOf('=');
                if (eq > 0) charset = tail.Substring(eq + 1).Trim().Trim('"');
            }
            Encoding enc;
            try { enc = Encoding.GetEncoding(charset); }
            catch { enc = Encoding.UTF8; }
            return new StringContent(body, enc, media);
        }

        /// <summary>把异常链摊平成一行，免得只看到「发送请求时出错」这种废话。</summary>
        public static string Describe(Exception ex)
        {
            if (ex == null) return "";
            var sb = new StringBuilder();
            Exception e = ex;
            for (int i = 0; e != null && i < 5; i++)
            {
                if (i > 0) sb.Append(" <- ");
                sb.Append(e.GetType().Name);
                if (!string.IsNullOrEmpty(e.Message)) sb.Append(": ").Append(e.Message);
                e = e.InnerException;
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------ 下载

        /// <summary>
        /// 取二进制内容，但走带 CookieContainer 的主通道。
        /// 扫码登录的图片接口（QQ ptqrshow）把关键凭据放在 Set-Cookie 里，
        /// 走 GetBytesAsync 的图片通道（UseCookies=false）会把 Set-Cookie 整个丢掉。
        /// </summary>
        public async Task<byte[]> GetBytesWithCookiesAsync(string url, string referer = null,
            IDictionary<string, string> headers = null, int maxBytes = 24 * 1024 * 1024,
            CancellationToken ct = default(CancellationToken))
        {
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    var refToUse = referer ?? DefaultReferer;
                    if (!string.IsNullOrEmpty(refToUse)) req.Headers.TryAddWithoutValidation("Referer", refToUse);
                    if (headers != null)
                        foreach (var kv in headers) req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                    using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) return null;
                        var cl = resp.Content.Headers.ContentLength;
                        if (cl.HasValue && cl.Value > maxBytes) return null;
                        var data = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        if (data != null && data.Length > maxBytes) return null;
                        return data;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested) Log.Warn("[" + Name + "] 请求失败 " + url + "：" + ex.Message);
                return null;
            }
        }

        public async Task<byte[]> GetBytesAsync(string url, string referer = null,
            IDictionary<string, string> headers = null, int maxBytes = 24 * 1024 * 1024,
            CancellationToken ct = default(CancellationToken))
        {
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    var refToUse = referer ?? DefaultReferer;
                    if (!string.IsNullOrEmpty(refToUse)) req.Headers.TryAddWithoutValidation("Referer", refToUse);
                    if (headers != null)
                        foreach (var kv in headers) req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);

                    using (var resp = await _imgHttp.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) return null;
                        // 先看 Content-Length：原图级大图在下载前就拒掉，别占带宽也别等 10s 超时
                        var cl = resp.Content.Headers.ContentLength;
                        if (cl.HasValue && cl.Value > maxBytes)
                        {
                            Log.Info("[" + Name + "] 图片过大已跳过 " + (cl.Value / 1024) + "KB " + Trim(url));
                            return null;
                        }
                        var data = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        if (data != null && data.Length > maxBytes) return null;
                        return data;
                    }
                }
            }
            catch (Exception ex)
            {
                // 超时（HttpClient.Timeout）和主动取消都会走到这里：前者照旧告警，后者静默
                if (!ct.IsCancellationRequested)
                    Log.Warn("[" + Name + "] 下载失败 " + Trim(url) + " :: " + ex.Message);
                return null;
            }
        }

        /// <summary>拿一个可直接播放的流地址：GET 一次，返回最终 URL（处理 302 跳转）。</summary>
        public async Task<string> ResolveRedirectAsync(string url, string referer = null)
        {
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    var refToUse = referer ?? DefaultReferer;
                    if (!string.IsNullOrEmpty(refToUse)) req.Headers.TryAddWithoutValidation("Referer", refToUse);
                    using (var resp = await _streamHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode && (int)resp.StatusCode != 206) return null;
                        var final = resp.RequestMessage != null ? resp.RequestMessage.RequestUri.ToString() : url;
                        return final;
                    }
                }
            }
            catch { return null; }
        }

        // ------------------------------------------------------------ Cookie 存取

        public string DumpCookies(string domainFilter = null)
        {
            var sb = new StringBuilder();
            var seen = new HashSet<string>();
            foreach (var host in _knownHosts)
            {
                if (domainFilter != null && host.IndexOf(domainFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                try
                {
                    foreach (Cookie c in _cookies.GetCookies(new Uri("https://" + host)))
                    {
                        var key = c.Name + "@" + c.Domain;
                        if (!seen.Add(key)) continue;
                        if (sb.Length > 0) sb.Append("; ");
                        sb.Append(c.Name).Append('=').Append(c.Value);
                    }
                }
                catch { }
            }
            return sb.ToString();
        }

        /// <summary>.NET Framework 的 CookieContainer 没有 GetAllCookies()，只能按已知域枚举。</summary>
        private readonly List<string> _knownHosts = new List<string>
        {
            "music.163.com", "163.com", "y.qq.com", "qq.com", "c.y.qq.com",
            "kugou.com", "www.kugou.com", "login-user.kugou.com",
            "music.douyin.com", "douyin.com", "www.douyin.com", "api.qishui.com", "qishui.com"
        };

        /// <summary>清空会话里的 Cookie（退出登录时必须调用，否则插件内存里的 Cookie 仍会继续带着登录态）。</summary>
        public void ClearCookies()
        {
            foreach (var host in _knownHosts)
            {
                try
                {
                    Uri uri = new Uri("https://" + host);
                    var list = _cookies.GetCookies(uri);
                    foreach (Cookie c in list)
                    {
                        try
                        {
                            var dead = new Cookie(c.Name, "", c.Path ?? "/") { Expires = DateTime.Now.AddDays(-1) };
                            _cookies.Add(uri, dead);
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        public void LoadCookies(string cookieHeader, string domain)
        {
            if (string.IsNullOrWhiteSpace(cookieHeader) || string.IsNullOrEmpty(domain)) return;
            foreach (var part in cookieHeader.Split(';'))
            {
                var kv = part.Trim();
                if (kv.Length == 0) continue;
                var eq = kv.IndexOf('=');
                if (eq <= 0) continue;
                var name = kv.Substring(0, eq).Trim();
                var value = kv.Substring(eq + 1).Trim();
                if (name.Length == 0) continue;
                try { _cookies.Add(new Cookie(name, value, "/", domain)); } catch { }
            }
        }

        public string GetCookieValue(string domain, string name)
        {
            try
            {
                foreach (Cookie c in _cookies.GetCookies(new Uri("https://" + domain)))
                    if (c.Name == name) return c.Value;
            }
            catch { }
            return "";
        }

        public static string FormEncode(IDictionary<string, string> form)
        {
            if (form == null) return "";
            var sb = new StringBuilder();
            foreach (var kv in form)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value ?? ""));
            }
            return sb.ToString();
        }

        public static string Trim(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= 140 ? s : s.Substring(0, 140) + "…";
        }
    }

    /// <summary>全局网络会话集合。</summary>
    public static class Net
    {
        public static readonly NetSession NetEase = new NetSession("ne", "https://music.163.com/");
        public static readonly NetSession QQ      = new NetSession("qq", "https://y.qq.com/");
        public static readonly NetSession Kugou   = new NetSession("kg", "https://www.kugou.com/");
        public static readonly NetSession Qishui  = new NetSession("qs", "https://music.douyin.com/");
        /// <summary>通用（封面 / 壁纸之类）。</summary>
        public static readonly NetSession General = new NetSession("gen", "");

        public static NetSession For(string src)
        {
            switch (src)
            {
                case Src.QQ: return QQ;
                case Src.Kugou: return Kugou;
                case Src.Qishui: return Qishui;
                default: return NetEase;
            }
        }
    }
}
