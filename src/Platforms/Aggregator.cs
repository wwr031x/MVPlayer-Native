// 平台抽象：四个平台各实现一份，Aggregator 负责跨平台并发搜索与聚合。
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public interface IPlatform
    {
        string Src { get; }

        /// <summary>关键词搜索单曲。</summary>
        Task<List<Song>> SearchAsync(string keyword, int limit, CancellationToken ct);

        /// <summary>把 StreamUrl / Referer / Cookie 填好，供播放器使用。</summary>
        Task<bool> ResolvePlayUrlAsync(Song song, CancellationToken ct);

        /// <summary>登录用户的歌单（未登录返回空）。</summary>
        Task<List<Playlist>> GetMyPlaylistsAsync(CancellationToken ct);

        /// <summary>歌单曲目。</summary>
        Task<List<Song>> GetTracksAsync(Playlist pl, CancellationToken ct);

        /// <summary>取歌词（返回合并翻译后的 LRC 原文，没有就空串）。</summary>
        Task<string> GetLyricAsync(Song song, CancellationToken ct);

        /// <summary>登录用户信息（未登录返回 null）。</summary>
        Account GetAccount();
    }

    /// <summary>可选能力：平台支持「每日推荐歌曲」。</summary>
    public interface IDailySource
    {
        Task<List<Song>> GetDailySongsAsync(CancellationToken ct);
    }

    /// <summary>搜索聚合：并行打多个平台，按平台分别排序返回。</summary>
    public sealed class Aggregator
    {
        private readonly Dictionary<string, IPlatform> _map = new Dictionary<string, IPlatform>();

        public void Register(IPlatform p)
        {
            if (p != null) _map[p.Src] = p;
        }

        public IPlatform Get(string src)
        {
            IPlatform p;
            return _map.TryGetValue(src ?? "", out p) ? p : null;
        }

        public IEnumerable<IPlatform> All { get { return _map.Values; } }

        /// <summary>在指定平台（或全部）搜索，结果合并成一首列表，带平台标签。
        /// 同一关键词 15s 内复用结果；相同 key 的并发请求合并成一个（切歌多源候选会重复搜同一首）。</summary>
        public Task<List<Song>> SearchAsync(string src, string keyword, int perPlatform, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(keyword))
                return Task.FromResult(new List<Song>());

            string key = (src ?? "all") + "|" + perPlatform + "|" + keyword.Trim().ToLowerInvariant();
            lock (_searchCache)
            {
                SearchCacheEntry e;
                if (_searchCache.TryGetValue(key, out e))
                {
                    if (e.InFlight != null) return e.InFlight;
                    if (e.Result != null && DateTime.UtcNow - e.At < SearchCacheTtl)
                        return Task.FromResult(CloneSongs(e.Result));
                    _searchCache.Remove(key);
                }

                if (_searchCache.Count >= 80) _searchCache.Clear();

                var inflight = SearchAsyncCore(src, keyword, perPlatform, ct);
                _searchCache[key] = new SearchCacheEntry { InFlight = inflight };
                inflight.ContinueWith(delegate(Task<List<Song>> done)
                {
                    lock (_searchCache)
                    {
                        SearchCacheEntry cur;
                        if (!_searchCache.TryGetValue(key, out cur) ||
                            !ReferenceEquals(cur.InFlight, done)) return;
                        if (done.IsCompleted && !done.IsFaulted &&
                            done.Result != null && done.Result.Count > 0)
                        {
                            cur.Result = done.Result;
                            cur.At = DateTime.UtcNow;
                            cur.InFlight = null;
                        }
                        else
                        {
                            _searchCache.Remove(key);
                        }
                    }
                });
                return inflight;
            }
        }

        private static List<Song> CloneSongs(List<Song> src)
        {
            if (src == null) return new List<Song>();
            return new List<Song>(src);
        }

        private sealed class SearchCacheEntry
        {
            public List<Song> Result;
            public DateTime At;
            public Task<List<Song>> InFlight;
        }

        private static readonly TimeSpan SearchCacheTtl = TimeSpan.FromSeconds(15);
        private readonly Dictionary<string, SearchCacheEntry> _searchCache =
            new Dictionary<string, SearchCacheEntry>();

        // ===================== 歌单搜索（搜索模式的「歌单」页签） =====================

        private readonly Dictionary<string, KeyValuePair<DateTime, List<Playlist>>> _plSearchCache =
            new Dictionary<string, KeyValuePair<DateTime, List<Playlist>>>();

        /// <summary>跨平台搜索歌单：只调用实现了 IPlaylistSearchProvider 的平台，结果按平台轮流交叉排列。
        /// 同一关键词 30s 内复用结果，避免反复敲字/切平台时刷请求。</summary>
        public Task<List<Playlist>> SearchPlaylistsAsync(string src, string keyword, int perPlatform, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(keyword))
                return Task.FromResult(new List<Playlist>());
            string key = (src ?? "all") + "|pl|" + perPlatform + "|" + keyword.Trim().ToLowerInvariant();
            lock (_plSearchCache)
            {
                KeyValuePair<DateTime, List<Playlist>> hit;
                if (_plSearchCache.TryGetValue(key, out hit) &&
                    DateTime.UtcNow - hit.Key < TimeSpan.FromSeconds(30))
                    return Task.FromResult(new List<Playlist>(hit.Value));
            }
            return SearchPlaylistsCoreAsync(src, keyword, perPlatform, key, ct);
        }

        private async Task<List<Playlist>> SearchPlaylistsCoreAsync(string src, string keyword, int perPlatform,
            string key, CancellationToken ct)
        {
            var targets = new List<IPlatform>();
            if (src == null || src == Src.All)
            {
                foreach (var s in Src.Searchable)
                {
                    var p = Get(s);
                    if (p != null && p is IPlaylistSearchProvider) targets.Add(p);
                }
            }
            else
            {
                var p = Get(src);
                if (p != null && p is IPlaylistSearchProvider) targets.Add(p);
            }
            var list = new List<Playlist>();
            if (targets.Count == 0) return list;

            var tasks = new List<Task<List<Playlist>>>();
            foreach (var p in targets)
                tasks.Add(SafePlaylistSearch(p, (IPlaylistSearchProvider)p, keyword, perPlatform, ct));
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            var lists = new List<List<Playlist>>();
            foreach (var r in results)
                if (r != null && r.Count > 0) lists.Add(r);
            int max = 0;
            foreach (var l in lists) if (l.Count > max) max = l.Count;
            for (int i = 0; i < max; i++)
                foreach (var l in lists)
                    if (i < l.Count) list.Add(l[i]);
            lock (_plSearchCache)
            {
                if (_plSearchCache.Count >= 40) _plSearchCache.Clear();
                _plSearchCache[key] = new KeyValuePair<DateTime, List<Playlist>>(DateTime.UtcNow, list);
            }
            return list;
        }

        private static async Task<List<Playlist>> SafePlaylistSearch(IPlatform p, IPlaylistSearchProvider sp,
            string kw, int limit, CancellationToken ct)
        {
            try
            {
                var r = await sp.SearchPlaylistsAsync(kw, limit, ct).ConfigureAwait(false);
                Log.Info("[" + p.Src + "] 歌单搜索「" + kw + "」返回 " + (r == null ? 0 : r.Count) + " 条");
                return r ?? new List<Playlist>();
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex)
            {
                Log.Warn(p.Src + " 歌单搜索失败：" + ex.Message);
                return null;
            }
        }

        private async Task<List<Song>> SearchAsyncCore(string src, string keyword, int perPlatform, CancellationToken ct)
        {
            var list = new List<Song>();
            var targets = new List<IPlatform>();
            if (src == null || src == Src.All)
            {
                foreach (var s in Src.Searchable)
                {
                    var p = Get(s);
                    if (p != null) targets.Add(p);
                }
            }
            else
            {
                var p = Get(src);
                if (p != null) targets.Add(p);
            }
            if (targets.Count == 0) return list;

            var tasks = new List<Task<List<Song>>>();
            foreach (var p in targets) tasks.Add(SafeSearch(p, keyword, perPlatform, ct));
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            // 交叉合并：让四个平台的结果轮流出现，而不是同一个平台刷满一整屏
            var lists = new List<List<Song>>();
            foreach (var r in results)
                if (r != null && r.Count > 0) lists.Add(r);
            int max = 0;
            foreach (var l in lists) if (l.Count > max) max = l.Count;
            for (int i = 0; i < max; i++)
                foreach (var l in lists)
                    if (i < l.Count) list.Add(l[i]);
            return list;
        }

        private static async Task<List<Song>> SafeSearch(IPlatform p, string kw, int limit, CancellationToken ct)
        {
            try
            {
                var r = await p.SearchAsync(kw, limit, ct).ConfigureAwait(false);
                Log.Info("[" + p.Src + "] 搜索「" + kw + "」返回 " + (r == null ? 0 : r.Count) + " 条");
                return r ?? new List<Song>();
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex)
            {
                Log.Warn(p.Src + " 搜索失败：" + ex.Message);
                return null;
            }
        }

        // ===================== 多来源解析支持（只新增，不改动上面的现有方法） =====================

        /// <summary>
        /// 把一首歌扩成「播放来源候选」列表，给 Player\AudioEngine.cs 的 StreamResolver 用：
        /// seed 永远排第 0 位，后面是其它平台上同名同歌手的候选，最多 total 个。
        /// 对齐 Electron 版 resolveStream 的 sources[] 顺序语义（主源优先，备源兜底）。
        /// </summary>
        public async Task<List<Song>> BuildPlaySourcesAsync(Song seed, int total, CancellationToken ct)
        {
            const int matchThreshold = 3;

            var result = new List<Song>();
            if (seed == null) return result;
            if (total <= 0) total = 1;
            result.Add(seed);
            if (result.Count >= total) return result;

            string kw = CandidateKeyword(seed);
            if (string.IsNullOrEmpty(kw)) return result;

            var targets = new List<IPlatform>();
            foreach (var s in Src.Searchable)
            {
                if (s == seed.Source) continue;          // 本平台那首已经在第 0 位
                var p = Get(s);
                if (p != null) targets.Add(p);
            }
            if (targets.Count == 0) return result;

            var tasks = new List<Task<List<Song>>>();
            // 走 SearchAsync：同一首歌短时间内重复解析播放源时命中缓存/合并并发，避免重复打接口
            foreach (var p in targets) tasks.Add(SearchAsync(p.Src, kw, 6, ct));
            List<Song>[] got;
            try
            {
                got = await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Warn("多来源候选搜索异常：" + ex.Message);
                return result;
            }
            if (ct.IsCancellationRequested) return result;

            // 每个平台只留一首最像的，再按相似度排序（避免 3 个备源全落到同一个平台）
            var scored = new List<KeyValuePair<Song, int>>();
            foreach (var list in got)
            {
                if (list == null) continue;
                Song best = null;
                int bestScore = 0;
                foreach (var c in list)
                {
                    if (c == null || string.IsNullOrEmpty(c.Id)) continue;
                    if (string.IsNullOrEmpty(c.Source) || c.Source == seed.Source) continue;
                    if (Get(c.Source) == null) continue;
                    int sc = MatchScore(seed, c);
                    if (sc > bestScore) { bestScore = sc; best = c; }
                }
                if (best != null && bestScore >= matchThreshold)
                    scored.Add(new KeyValuePair<Song, int>(best, bestScore));
            }
            scored.Sort(delegate (KeyValuePair<Song, int> a, KeyValuePair<Song, int> b) { return b.Value - a.Value; });
            foreach (var kv in scored)
            {
                result.Add(kv.Key);
                if (result.Count >= total) break;
            }

            Log.Info("多来源候选：" + seed.Name + "（" + seed.Source + "）→ " + result.Count
                     + " 个源：" + JoinSources(result));
            return result;
        }

        /// <summary>搜索关键词：歌名去掉「(Live)」这类尾巴 + 第一歌手，召回率高一点。</summary>
        private static string CandidateKeyword(Song seed)
        {
            if (seed == null) return "";
            string n = (seed.Name ?? "").Trim();
            int cut = n.IndexOf('(');
            int cut2 = n.IndexOf('（');
            if (cut < 0 || (cut2 >= 0 && cut2 < cut)) cut = cut2;
            if (cut > 0) n = n.Substring(0, cut).Trim();
            if (n.Length == 0) return "";
            string artist = "";
            if (seed.Artists != null && seed.Artists.Count > 0) artist = (seed.Artists[0] ?? "").Trim();
            return artist.Length == 0 ? n : n + " " + artist;
        }

        /// <summary>两首歌是不是「同一首」的相似度打分（0 = 不是同一首）。</summary>
        private static int MatchScore(Song a, Song b)
        {
            if (a == null || b == null) return 0;
            string na = NormName(a.Name);
            string nb = NormName(b.Name);
            if (na.Length == 0 || nb.Length == 0) return 0;

            // Live / 伴奏 / Remix 版本不跟原版互相冒充
            if (IsVersionTagged(a.Name) != IsVersionTagged(b.Name)) return 0;

            int score = 0;
            if (na == nb) score += 4;
            else if (na.IndexOf(nb, StringComparison.Ordinal) >= 0 || nb.IndexOf(na, StringComparison.Ordinal) >= 0) score += 1;
            else return 0;

            if (ArtistsOverlap(a, b)) score += 3;

            int da = a.DurationMs;
            int db = b.DurationMs;
            if (da > 0 && db > 0)
            {
                int diff = Math.Abs(da - db);
                if (diff <= 5000) score += 3;
                else if (diff <= 15000) score += 1;
                else score -= 2;
            }
            return score;
        }

        /// <summary>规范化歌名：去空白和常见修饰符号，统一小写。</summary>
        private static string NormName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (char.IsWhiteSpace(c)) continue;
                switch (c)
                {
                    case '《': case '》': case '(': case ')': case '（': case '）':
                    case '[': case ']': case '【': case '】':
                    case '-': case '—': case '_': case '·': case '・':
                    case '\'': case '"': case '“': case '”':
                    case '!': case '！': case '?': case '？':
                    case ',': case '，': case '.': case '。':
                    case '&': case '＆':
                        continue;
                }
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>两首歌有没有共同的歌手（任一侧包含即可，兼容「周杰伦」/「周杰伦 feat. xxx」）。</summary>
        private static bool ArtistsOverlap(Song a, Song b)
        {
            if (a == null || b == null || a.Artists == null || b.Artists == null) return false;
            foreach (var x in a.Artists)
            {
                string nx = NormName(x);
                if (nx.Length == 0) continue;
                foreach (var y in b.Artists)
                {
                    string ny = NormName(y);
                    if (ny.Length == 0) continue;
                    if (nx == ny) return true;
                    if (nx.Length >= 2 && ny.Length >= 2
                        && (nx.IndexOf(ny, StringComparison.Ordinal) >= 0 || ny.IndexOf(nx, StringComparison.Ordinal) >= 0))
                        return true;
                }
            }
            return false;
        }

        /// <summary>歌名里带版本标记（Live / 伴奏 / Remix / Cover / DJ / 片段）。</summary>
        private static bool IsVersionTagged(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string x = name.ToLowerInvariant();
            return x.IndexOf("live") >= 0
                || x.IndexOf("伴奏") >= 0
                || x.IndexOf("remix") >= 0
                || x.IndexOf("cover") >= 0
                || x.IndexOf("翻自") >= 0
                || x.IndexOf("纯音乐") >= 0
                || x.IndexOf("dj") >= 0
                || x.IndexOf("片段") >= 0;
        }

        private static string JoinSources(List<Song> list)
        {
            if (list == null || list.Count == 0) return "";
            var sb = new System.Text.StringBuilder();
            foreach (var s in list)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(s == null ? "?" : s.Source);
            }
            return sb.ToString();
        }
    }

    // =====================================================================
    // 平台能力位表（ELECTRON-FEATURES.md 第 16 节 / server/adapters/*.mjs）
    //
    // 取值严格照第 16 节表格：
    //   ne : 6 列里只有 liked 是「未声明（P3）」          → Liked = false
    //   qq : daily「未声明」                             → Daily = false
    //   kg : 打勾的四项全 true；daily / liked「未声明」   → Daily = false, Liked = false
    //   qs : playlistTracks 明确 ❌；daily / liked 未声明 → PlaylistTracks = false
    //
    // 约定：表格里写「未声明」/「—」的格子一律按 false 落位（未声明即 UI 不能当它可用，
    // 否则首页会出现「看起来完整、其实缺一半」的空格子）。需要区分「未声明」和
    // 「明确不支持」时用 PlatformCaps.IsDeclared(src, cap)。
    // =====================================================================

    /// <summary>单平台能力位。字段名与表格表头一一对应（Search ↔ search ...）。</summary>
    public struct PlatformCapabilities
    {
        public string Source;       // ne / qq / kg / qs
        public bool Search;         // search
        public bool PlayUrl;        // playUrl
        public bool UserPlaylists;  // userPlaylists
        public bool PlaylistTracks; // playlistTracks
        public bool Daily;          // daily
        public bool Liked;          // liked

        /// <summary>按表头名取能力（大小写不敏感）。</summary>
        public bool this[string cap]
        {
            get
            {
                switch (PlatformCaps.Normalize(cap))
                {
                    case "search": return Search;
                    case "playurl": return PlayUrl;
                    case "userplaylists": return UserPlaylists;
                    case "playlisttracks": return PlaylistTracks;
                    case "daily": return Daily;
                    case "liked": return Liked;
                    default: return false;
                }
            }
        }
    }

    /// <summary>能力位表与静态查询（UI 直接 PlatformCaps.Can("ne", "liked") 即可）。</summary>
    public static class PlatformCaps
    {
        private static readonly Dictionary<string, PlatformCapabilities> Table = BuildTable();

        private static Dictionary<string, PlatformCapabilities> BuildTable()
        {
            var t = new Dictionary<string, PlatformCapabilities>(StringComparer.OrdinalIgnoreCase);

            // 网易云：只有 liked 未声明；其余五项表格全 ✅
            t["ne"] = new PlatformCapabilities
            {
                Source = "ne",
                Search = true,
                PlayUrl = true,
                UserPlaylists = true,
                PlaylistTracks = true,
                Daily = true,
                Liked = false,
            };

            // QQ：daily 未声明；其余五项（含 liked）全 ✅。
            // 表格备注：空账号表现是「只有我喜欢且 0 首」，不是报错。
            t["qq"] = new PlatformCapabilities
            {
                Source = "qq",
                Search = true,
                PlayUrl = true,
                UserPlaylists = true,
                PlaylistTracks = true,
                Daily = false,
                Liked = true,
            };

            // 酷狗：表格打勾的是 search / playUrl / userPlaylists / playlistTracks 四项（全 true）；
            // daily 与 liked 在表格里都是「未声明」（liked 写作「—」）→ 两项 false。
            t["kg"] = new PlatformCapabilities
            {
                Source = "kg",
                Search = true,
                PlayUrl = true,
                UserPlaylists = true,
                PlaylistTracks = true,
                Daily = false,
                Liked = false,
            };

            // 汽水：playlistTracks 明确 ❌（PC 网关不返回 media_resources，真曲目要 bdms 签名）；
            // daily / liked 未声明。
            t["qs"] = new PlatformCapabilities
            {
                Source = "qs",
                Search = true,
                PlayUrl = true,
                UserPlaylists = true,
                PlaylistTracks = false,
                Daily = false,
                Liked = false,
            };

            return t;
        }

        /// <summary>「未声明」的能力位（表格里写「未声明」/「—」的格子）。</summary>
        private static readonly Dictionary<string, string[]> Undeclared =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "ne", new[] { "liked" } },
                { "qq", new[] { "daily" } },
                { "kg", new[] { "daily", "liked" } },
                { "qs", new[] { "daily", "liked" } },
            };

        /// <summary>取整个能力位；未知平台返回全 false 的空结构（Source 保留传入值）。</summary>
        public static PlatformCapabilities Of(string src)
        {
            PlatformCapabilities c;
            if (!string.IsNullOrEmpty(src) && Table.TryGetValue(src.Trim(), out c)) return c;
            var empty = new PlatformCapabilities();
            empty.Source = src == null ? "" : src.Trim();
            return empty;
        }

        /// <summary>便捷查询：该平台这一项能力能不能用。cap 取 search/playUrl/userPlaylists/playlistTracks/daily/liked。</summary>
        public static bool Can(string src, string cap)
        {
            return Of(src)[cap];
        }

        /// <summary>该能力位在后端是否「已声明」。false 表示表格里是「未声明」/「—」（值按 false 处理）。</summary>
        public static bool IsDeclared(string src, string cap)
        {
            if (string.IsNullOrEmpty(src)) return false;
            string key = src.Trim();
            if (!Table.ContainsKey(key)) return false;
            string k = Normalize(cap);
            string[] list;
            if (!Undeclared.TryGetValue(key, out list)) return true;
            for (int i = 0; i < list.Length; i++)
                if (list[i] == k) return false;
            return true;
        }

        /// <summary>能力位的中文名（首页灰条文案用）。</summary>
        public static string Label(string cap)
        {
            switch (Normalize(cap))
            {
                case "search": return "搜索";
                case "playurl": return "播放链接";
                case "userplaylists": return "我的歌单";
                case "playlisttracks": return "歌单曲目";
                case "daily": return "每日推荐";
                case "liked": return "我喜欢的音乐";
                default: return cap == null ? "" : cap;
            }
        }

        internal static string Normalize(string cap)
        {
            return (cap == null ? "" : cap).Trim().ToLowerInvariant();
        }
    }
}
