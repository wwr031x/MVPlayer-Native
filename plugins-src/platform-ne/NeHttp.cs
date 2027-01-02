// NE 插件专用「快车道」HTTP：独立连接池（不跟宿主 NetSession 抢 6s 固定超时/连接），
// 每个请求可单独设超时、按需重试（只用于只读请求），并全程接上层 CancellationToken。
// 与宿主 NetSession 不同点：Cookie 不走 CookieContainer，而是调用方直接传 Cookie 头（=容器 dump）。
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    internal static class NeHttp
    {
        private const string Tag = "ne";
        private const string Ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        private static readonly HttpClient Client = Create();

        private static HttpClient Create()
        {
            try { if (ServicePointManager.DefaultConnectionLimit < 64) ServicePointManager.DefaultConnectionLimit = 64; } catch { }
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseCookies = false,
                AllowAutoRedirect = true,
                MaxConnectionsPerServer = 32
            };
            var c = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Ua);
            c.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            return c;
        }

        public static Task<string> GetAsync(string url, string cookie, string referer, int timeoutMs, int attempts, CancellationToken ct)
        {
            return SendAsync(HttpMethod.Get, url, null, null, cookie, referer, null, timeoutMs, attempts, ct);
        }

        public static Task<string> PostFormAsync(string url, IDictionary<string, string> form, string cookie, string referer,
            IDictionary<string, string> headers, int timeoutMs, int attempts, CancellationToken ct)
        {
            return SendAsync(HttpMethod.Post, url, NetSession.FormEncode(form), "application/x-www-form-urlencoded",
                cookie, referer, headers, timeoutMs, attempts, ct);
        }

        public static async Task<string> SendAsync(HttpMethod method, string url, string body, string contentType,
            string cookie, string referer, IDictionary<string, string> headers, int timeoutMs, int attempts, CancellationToken ct)
        {
            if (attempts < 1) attempts = 1;
            if (timeoutMs < 500) timeoutMs = 500;
            Exception last = null;
            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    using (var req = new HttpRequestMessage(method, url))
                    {
                        if (body != null)
                        {
                            string media = contentType ?? "application/x-www-form-urlencoded";
                            int semi = media.IndexOf(';');
                            if (semi > 0) media = media.Substring(0, semi).Trim();
                            req.Content = new StringContent(body, Encoding.UTF8, media);
                        }
                        if (!string.IsNullOrEmpty(referer)) req.Headers.TryAddWithoutValidation("Referer", referer);
                        if (!string.IsNullOrEmpty(cookie)) req.Headers.TryAddWithoutValidation("Cookie", cookie);
                        if (headers != null)
                        {
                            foreach (var kv in headers)
                            {
                                if (string.Equals(kv.Key, "Cookie", StringComparison.OrdinalIgnoreCase)) continue;
                                if (string.Equals(kv.Key, "Referer", StringComparison.OrdinalIgnoreCase)) continue;
                                req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                            }
                        }
                        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                        {
                            cts.CancelAfter(timeoutMs);
                            using (var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false))
                            {
                                int status = (int)resp.StatusCode;
                                string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                                if (status >= 500 || status == 429 || status == 408)
                                    last = new Exception("HTTP " + status);
                                else
                                    return text;
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) throw;
                    last = new TimeoutException("超时(" + sw.ElapsedMilliseconds + "ms)");
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) throw;
                    last = ex;
                }
                if (attempt < attempts)
                {
                    try { await Task.Delay(160 * attempt, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { throw; }
                }
            }
            Log.Warn("[" + Tag + "] 接口请求失败 " + method + " " + NetSession.Trim(url) + " ×" + attempts + " :: " + NetSession.Describe(last));
            throw last ?? new Exception("请求失败");
        }
    }
}
