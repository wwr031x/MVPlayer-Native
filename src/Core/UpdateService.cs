// UpdateService.cs - 应用内更新：GitHub Releases 检测、下载 zip、解压并生成退出后替换脚本。
// 仅在用户点击“立即更新”时下载/安装；启动自动检查只读 GitHub API，不自动下载或安装。
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MVPlayerNative.Core
{
    /// <summary>一次 Release 的精简信息。</summary>
    public sealed class ReleaseInfo
    {
        public string Version;
        public string Tag;
        public string Name;
        public string Notes;
        public string PublishedAt;
        public string HtmlUrl;
        public string AssetUrl;
        public string AssetName;
        public long AssetSize;
        public string AssetDigest;
    }

    /// <summary>下载解压完成后，交给外部批处理脚本执行的安装计划。</summary>
    public sealed class ApplyPlan
    {
        public string BatPath;
        public string SrcRoot;
        public string InstallDir;
        public string Version;
    }

    public static class UpdateService
    {
        // 应用内更新走 GitHub Releases：https://github.com/wwr031x/MVPlayer-Native
        public const string Owner = "wwr031x";
        public const string Repo = "MVPlayer-Native";

        // GitHub Release 直连在部分网络下会断开或卡住：仅在能拿到 GitHub 官方 sha256 校验值、
        // 且下载后校验一致时才接受镜像内容，避免被第三方镜像投毒。
        private static readonly string[] MirrorPrefixes = new string[]
        {
            "https://gh-proxy.com/",
            "https://ghproxy.net/"
        };
        private const int HeaderTimeoutSeconds = 20;
        private const int StallTimeoutMs = 20000;

        private static readonly HttpClient _http = CreateClient();

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler();
            try { handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; }
            catch { }
            var c = new HttpClient(handler);
            c.Timeout = TimeSpan.FromMinutes(10);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("MVPlayer-Native-Updater");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return c;
        }

        public static bool Configured
        {
            get { return !string.IsNullOrEmpty(Owner) && Owner.IndexOf("YOUR-", StringComparison.Ordinal) < 0; }
        }

        /// <summary>拉取最新 Release。没有发布资产时 AssetUrl 为空（可只提示去网页下载）。</summary>
        /// <param name="timeoutSeconds">超时秒数；&lt;=0 用 HttpClient 默认超时。</param>
        public static async Task<ReleaseInfo> CheckLatestAsync(int timeoutSeconds = 0)
        {
            if (!Configured)
                throw new InvalidOperationException("尚未配置 GitHub 仓库地址（UpdateService.Owner/Repo）。");

            string url = "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest";
            string json;
            using (var cts = timeoutSeconds > 0 ? new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)) : null)
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            using (var resp = await _http.SendAsync(req, cts != null ? cts.Token : CancellationToken.None))
            {
                // 仓库还没发布 Release 时 GitHub 返回 404：按“暂无更新”处理，不把状态码抛给用户。
                if (resp.StatusCode == HttpStatusCode.NotFound) return null;
                resp.EnsureSuccessStatusCode();
                json = await resp.Content.ReadAsStringAsync();
            }

            var ser = new JavaScriptSerializer();
            var dict = ser.Deserialize<Dictionary<string, object>>(json);
            return dict == null ? null : ParseRelease(dict);
        }

        /// <summary>拉取最近若干条 GitHub Release，用于应用内更新日志（新版本在前）。</summary>
        public static async Task<List<ReleaseInfo>> GetReleasesAsync(int count = 8, int timeoutSeconds = 0)
        {
            var list = new List<ReleaseInfo>();
            if (!Configured) return list;
            if (count < 1) count = 1;
            if (count > 30) count = 30;

            string url = "https://api.github.com/repos/" + Owner + "/" + Repo
                         + "/releases?per_page=" + count.ToString();
            string json;
            using (var cts = timeoutSeconds > 0 ? new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)) : null)
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            using (var resp = await _http.SendAsync(req, cts != null ? cts.Token : CancellationToken.None))
            {
                if (resp.StatusCode == HttpStatusCode.NotFound) return list;
                resp.EnsureSuccessStatusCode();
                json = await resp.Content.ReadAsStringAsync();
            }

            var ser = new JavaScriptSerializer();
            var arr = ser.Deserialize<object>(json) as IList;
            if (arr == null) return list;
            for (int i = 0; i < arr.Count; i++)
            {
                var dict = arr[i] as Dictionary<string, object>;
                if (dict == null) continue;
                var info = ParseRelease(dict);
                if (info != null) list.Add(info);
            }
            return list;
        }

        private static ReleaseInfo ParseRelease(Dictionary<string, object> dict)
        {
            if (dict == null) return null;

            var info = new ReleaseInfo();
            info.Tag = GetStr(dict, "tag_name");
            info.Name = GetStr(dict, "name");
            info.Notes = GetStr(dict, "body");
            info.PublishedAt = GetStr(dict, "published_at");
            info.HtmlUrl = GetStr(dict, "html_url");
            info.Version = NormalizeVersion(info.Tag);
            if (string.IsNullOrEmpty(info.Version)) info.Version = NormalizeVersion(info.Name);

            object assetsObj;
            if (dict.TryGetValue("assets", out assetsObj))
            {
                // JavaScriptSerializer 把 JSON 数组反序列化为 ArrayList，不能强转 object[]
                var assets = assetsObj as IList;
                if (assets != null)
                {
                    string fallbackUrl = null;
                    string fallbackName = null;
                    string fallbackDigest = "";
                    long fallbackSize = 0;
                    for (int i = 0; i < assets.Count; i++)
                    {
                        var a = assets[i] as Dictionary<string, object>;
                        if (a == null) continue;
                        string name = GetStr(a, "name");
                        string dl = GetStr(a, "browser_download_url");
                        if (string.IsNullOrEmpty(dl) || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                            continue;

                        long size = 0;
                        object sizeObj;
                        if (a.TryGetValue("size", out sizeObj) && sizeObj != null)
                            long.TryParse(Convert.ToString(sizeObj), out size);
                        string digest = NormalizeSha256(GetStr(a, "digest"));

                        // 优先 win64 绿色包，否则取第一个 zip
                        if (name.IndexOf("win64", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            info.AssetName = name;
                            info.AssetUrl = dl;
                            info.AssetSize = size;
                            info.AssetDigest = digest;
                            break;
                        }
                        if (fallbackUrl == null)
                        {
                            fallbackUrl = dl;
                            fallbackName = name;
                            fallbackSize = size;
                            fallbackDigest = digest;
                        }
                    }
                    if (string.IsNullOrEmpty(info.AssetUrl) && fallbackUrl != null)
                    {
                        info.AssetName = fallbackName;
                        info.AssetUrl = fallbackUrl;
                        info.AssetSize = fallbackSize;
                        info.AssetDigest = fallbackDigest;
                    }
                }
            }

            return info;
        }

        /// <summary>下载 zip（镜像 + 直连多线路回退、大小与 SHA-256 校验）、解压、定位 MVPlayer.exe，并生成退出后替换用的 cmd 脚本。</summary>
        public static async Task<ApplyPlan> PrepareInstallAsync(
            string assetUrl, string assetName, long assetSize, string assetDigest, IProgress<double> progress)
        {
            if (string.IsNullOrEmpty(assetUrl))
                throw new InvalidOperationException("该 Release 没有可下载的 zip 资产。");

            string work = Path.Combine(Path.GetTempPath(), "MVPlayer-update");
            try { if (Directory.Exists(work)) Directory.Delete(work, true); }
            catch { }
            Directory.CreateDirectory(work);

            string zipPath = Path.Combine(work, "update.zip");
            await DownloadWithFallbackAsync(assetUrl, assetSize, assetDigest, zipPath, progress);

            string extractDir = Path.Combine(work, "extracted");
            ZipFile.ExtractToDirectory(zipPath, extractDir);

            string[] exes = Directory.GetFiles(extractDir, "MVPlayer.exe", SearchOption.AllDirectories);
            if (exes == null || exes.Length == 0)
                throw new InvalidOperationException("压缩包里没有找到 MVPlayer.exe，发布包结构可能已变化。");

            string srcRoot = Path.GetDirectoryName(exes[0]);
            string installDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');

            var plan = new ApplyPlan();
            plan.SrcRoot = srcRoot;
            plan.InstallDir = installDir;
            plan.Version = NormalizeVersion(assetName);
            plan.BatPath = Path.Combine(work, "apply-update.cmd");
            File.WriteAllText(plan.BatPath, BuildBatch(srcRoot, installDir), Encoding.ASCII);
            return plan;
        }

        private static List<string> BuildDownloadCandidates(string assetUrl, string digest)
        {
            var list = new List<string>();
            // 只有拿到 GitHub 官方 sha256 才启用镜像；旧 Release 没有 digest 时只走直连。
            if (!string.IsNullOrEmpty(digest) && assetUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < MirrorPrefixes.Length; i++)
                    list.Add(MirrorPrefixes[i] + assetUrl);
            }
            list.Add(assetUrl);
            return list;
        }

        private static string CandidateLabel(string url, string assetUrl)
        {
            if (string.Equals(url, assetUrl, StringComparison.OrdinalIgnoreCase)) return "GitHub 直连";
            if (url.EndsWith(assetUrl, StringComparison.OrdinalIgnoreCase))
            {
                string prefix = url.Substring(0, url.Length - assetUrl.Length).TrimEnd('/');
                try { return "镜像 " + new Uri(prefix).Host; }
                catch { return "镜像"; }
            }
            return "下载线路";
        }

        private static async Task DownloadWithFallbackAsync(
            string assetUrl, long expectedSize, string expectedDigest, string dest, IProgress<double> progress)
        {
            string digest = NormalizeSha256(expectedDigest);
            var candidates = BuildDownloadCandidates(assetUrl, digest);
            var errors = new List<string>();
            for (int i = 0; i < candidates.Count; i++)
            {
                string url = candidates[i];
                string label = CandidateLabel(url, assetUrl);
                try
                {
                    if (progress != null) progress.Report(0);
                    Log.Info("[update] 尝试下载线路：" + label);
                    await DownloadOnceAsync(url, dest, progress);

                    var fi = new FileInfo(dest);
                    if (expectedSize > 0 && fi.Length != expectedSize)
                        throw new InvalidDataException("文件大小不一致（收到 " + fi.Length + " / 应为 " + expectedSize + " 字节）");
                    if (!string.IsNullOrEmpty(digest))
                    {
                        string actual = ComputeSha256(dest);
                        if (!string.Equals(actual, digest, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("文件校验失败（SHA-256 不匹配）");
                    }
                    Log.Info("[update] 下载成功（" + label + "，" + fi.Length + " 字节）");
                    return;
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                    string msg = DescribeError(ex);
                    errors.Add(label + "：" + msg);
                    Log.Warn("[update] 下载线路失败（" + label + "）：" + msg);
                }
            }
            throw new InvalidOperationException("所有下载线路均失败：\n" + string.Join("\n", errors.ToArray()));
        }

        private static async Task DownloadOnceAsync(string url, string dest, IProgress<double> progress)
        {
            using (var handler = new HttpClientHandler())
            {
                try
                {
                    handler.AllowAutoRedirect = true;
                    handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                }
                catch { }
                using (var http = new HttpClient(handler))
                {
                    http.Timeout = TimeSpan.FromMinutes(10);
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("MVPlayer-Native-Updater");
                    using (var headerCts = new CancellationTokenSource(TimeSpan.FromSeconds(HeaderTimeoutSeconds)))
                    using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, headerCts.Token))
                    {
                        resp.EnsureSuccessStatusCode();
                        long total = resp.Content.Headers.ContentLength ?? -1L;
                        using (Stream src = await resp.Content.ReadAsStreamAsync())
                        using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            byte[] buf = new byte[81920];
                            long read = 0;
                            int n;
                            while (true)
                            {
                                using (var readCts = new CancellationTokenSource())
                                {
                                    Task<int> readTask = src.ReadAsync(buf, 0, buf.Length, readCts.Token);
                                    Task delayTask = Task.Delay(StallTimeoutMs, readCts.Token);
                                    Task finished = await Task.WhenAny(readTask, delayTask);
                                    if (finished != readTask)
                                    {
                                        readCts.Cancel();
                                        throw new TimeoutException("下载超时（长时间没有收到数据）");
                                    }
                                    readCts.Cancel();
                                    n = await readTask;
                                }
                                if (n <= 0) break;
                                await fs.WriteAsync(buf, 0, n);
                                read += n;
                                if (progress != null && total > 0)
                                    progress.Report(Math.Min(1.0, (double)read / total));
                            }
                        }
                    }
                }
            }
        }

        private static string NormalizeSha256(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(7);
            s = s.Trim().ToLowerInvariant();
            if (s.Length != 64) return "";
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return "";
            }
            return s;
        }

        private static string ComputeSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static string DescribeError(Exception ex)
        {
            if (ex == null) return "未知错误";
            if (ex is OperationCanceledException || ex is TimeoutException) return "连接超时";
            string msg = ex.Message ?? "";
            // .NET Framework 的 HttpRequestException 外层只有笼统的“发送请求时出错。”，把内层原因带出来。
            if (ex.InnerException != null && !string.IsNullOrEmpty(ex.InnerException.Message)
                && (msg.Length == 0 || msg.IndexOf("发送请求时出错", StringComparison.Ordinal) >= 0))
                msg = msg + "（" + ex.InnerException.Message + "）";
            if (msg.Length > 120) msg = msg.Substring(0, 120) + "…";
            return msg;
        }

        // 退出主程序后：等进程结束 → 覆盖 exe 与内置插件 → 同步官方插件到用户目录 → 重启。
        // 只覆盖发布包里存在的官方插件 dll；用户自建插件不在 src\plugins 内，不会被动到。
        private static string BuildBatch(string src, string dst)
        {
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("setlocal");
            sb.AppendLine("set \"EXE=MVPlayer.exe\"");
            sb.AppendLine("set \"SRC=" + src + "\"");
            sb.AppendLine("set \"DST=" + dst + "\"");
            sb.AppendLine("set \"PLUGINS=%LOCALAPPDATA%\\MVPlayerNative\\plugins\"");
            sb.AppendLine("echo MVPlayer is updating, please wait...");
            sb.AppendLine(":wait");
            sb.AppendLine("tasklist /fi \"imagename eq %EXE%\" 2>nul | find /i \"%EXE%\" >nul");
            sb.AppendLine("if not errorlevel 1 (");
            sb.AppendLine("  timeout /t 1 /nobreak >nul");
            sb.AppendLine("  goto wait");
            sb.AppendLine(")");
            sb.AppendLine("xcopy \"%SRC%\\*\" \"%DST%\" /E /Y /I /Q");
            sb.AppendLine("if errorlevel 1 goto fail");
            sb.AppendLine("if exist \"%SRC%\\plugins\\*.dll\" xcopy \"%SRC%\\plugins\\*.dll\" \"%PLUGINS%\" /Y /I /Q");
            sb.AppendLine("start \"\" \"%DST%\\%EXE%\"");
            sb.AppendLine("(goto) 2>nul & del \"%~f0\"");
            sb.AppendLine("exit /b 0");
            sb.AppendLine(":fail");
            sb.AppendLine("echo.");
            sb.AppendLine("Update failed. Please close MVPlayer and copy files manually, or run as administrator.");
            sb.AppendLine("pause");
            sb.AppendLine("exit /b 1");
            return sb.ToString();
        }

        // ---------------- 版本比较 ----------------

        public static string NormalizeVersion(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            int v = s.IndexOf('v');
            if (v >= 0) s = s.Substring(v + 1);
            int dash = s.IndexOf('-');
            if (dash >= 0) s = s.Substring(0, dash);
            return s.Trim();
        }

        /// <summary>按数字段比较；a&gt;b 返回 1，相等 0，a&lt;b -1。</summary>
        public static int Compare(string a, string b)
        {
            int[] pa = ParseVersion(a);
            int[] pb = ParseVersion(b);
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                int x = i < pa.Length ? pa[i] : 0;
                int y = i < pb.Length ? pb[i] : 0;
                if (x != y) return x < y ? -1 : 1;
            }
            return 0;
        }

        private static int[] ParseVersion(string s)
        {
            if (string.IsNullOrEmpty(s)) return new int[0];
            string[] parts = s.Split('.');
            var list = new List<int>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                int num = 0;
                for (int j = 0; j < p.Length; j++)
                {
                    if (p[j] < '0' || p[j] > '9') break;
                    num = num * 10 + (p[j] - '0');
                }
                list.Add(num);
            }
            return list.ToArray();
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
                return Convert.ToString(v);
            return "";
        }
    }
}
