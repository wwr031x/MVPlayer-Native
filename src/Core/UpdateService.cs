// UpdateService.cs - 应用内更新：GitHub Releases 检测、下载 zip、解压并生成退出后替换脚本。
// 仅在用户点击“立即更新”时下载/安装；启动时不自动联网、不自动安装。
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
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
        public string AssetUrl;
        public string AssetName;
        public long AssetSize;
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
        public static async Task<ReleaseInfo> CheckLatestAsync()
        {
            if (!Configured)
                throw new InvalidOperationException("尚未配置 GitHub 仓库地址（UpdateService.Owner/Repo）。");

            string url = "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest";
            string json;
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            using (var resp = await _http.SendAsync(req))
            {
                // 仓库还没发布 Release 时 GitHub 返回 404：按“暂无更新”处理，不把状态码抛给用户。
                if (resp.StatusCode == HttpStatusCode.NotFound) return null;
                resp.EnsureSuccessStatusCode();
                json = await resp.Content.ReadAsStringAsync();
            }

            var ser = new JavaScriptSerializer();
            var dict = ser.Deserialize<Dictionary<string, object>>(json);
            if (dict == null) return null;

            var info = new ReleaseInfo();
            info.Tag = GetStr(dict, "tag_name");
            info.Name = GetStr(dict, "name");
            info.Notes = GetStr(dict, "body");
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

                        // 优先 win64 绿色包，否则取第一个 zip
                        if (name.IndexOf("win64", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            info.AssetName = name;
                            info.AssetUrl = dl;
                            info.AssetSize = size;
                            break;
                        }
                        if (fallbackUrl == null)
                        {
                            fallbackUrl = dl;
                            fallbackName = name;
                            fallbackSize = size;
                        }
                    }
                    if (string.IsNullOrEmpty(info.AssetUrl) && fallbackUrl != null)
                    {
                        info.AssetName = fallbackName;
                        info.AssetUrl = fallbackUrl;
                        info.AssetSize = fallbackSize;
                    }
                }
            }

            return info;
        }

        /// <summary>下载 zip、解压、定位 MVPlayer.exe，并生成退出后替换用的 cmd 脚本。</summary>
        public static async Task<ApplyPlan> PrepareInstallAsync(
            string assetUrl, string assetName, IProgress<double> progress)
        {
            if (string.IsNullOrEmpty(assetUrl))
                throw new InvalidOperationException("该 Release 没有可下载的 zip 资产。");

            string work = Path.Combine(Path.GetTempPath(), "MVPlayer-update");
            try { if (Directory.Exists(work)) Directory.Delete(work, true); }
            catch { }
            Directory.CreateDirectory(work);

            string zipPath = Path.Combine(work, "update.zip");
            await DownloadAsync(assetUrl, zipPath, progress);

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

        private static async Task DownloadAsync(string url, string dest, IProgress<double> progress)
        {
            using (var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? -1L;
                using (Stream src = await resp.Content.ReadAsStreamAsync())
                using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[81920];
                    long read = 0;
                    int n;
                    while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                    {
                        await fs.WriteAsync(buf, 0, n);
                        read += n;
                        if (progress != null && total > 0)
                            progress.Report((double)read / total);
                    }
                }
            }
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
