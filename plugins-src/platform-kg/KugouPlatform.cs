// 酷狗（kg）—— 搜索免签；播放 md5 签名 + 登录票据；歌单受 WAF 限制不支持。见 api-spec.md §5。
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public sealed class KugouPlatform : IPlatform, IDailySource, IQrLoginProvider, IPlaylistSearchProvider, MVPlayerNative.Platforms.ILogoutAware
    {
        private const string KgRef = "https://www.kugou.com/";
        private const string MRef = "https://m.kugou.com/";
        private const string SearchUrl = "https://songsearch.kugou.com/song_search_v2";
        private const string PicPrefix = "https://imge.kugou.com/stdmusic/240/";

        private readonly NetSession _net;
        private readonly Settings _st;
        private string _loadedCookie;
        private readonly object _cookieLock = new object();
        /// <summary>扫码轮询连续异常计数：网络/接口连续报错时及时转 Failed，别让宿主一直空转。</summary>
        private int _qrErrStreak;

        public KugouPlatform(Settings st)
        {
            _st = st;
            _net = Net.Kugou;
        }

        public string Src { get { return MVPlayerNative.Core.Src.Kugou; } }

        private Account Acc { get { return _st == null ? null : _st.GetAccount(MVPlayerNative.Core.Src.Kugou); } }
        private string RawCookie { get { var a = Acc; return a == null ? "" : (a.Cookie ?? ""); } }

        private void EnsureCookie()
        {
            string raw = RawCookie;
            if (string.IsNullOrEmpty(raw)) return;
            raw = raw.Trim();
            lock (_cookieLock)
            {
                if (raw == _loadedCookie) return;
                try
                {
                    _net.LoadCookies(raw, "kugou.com");
                    _net.LoadCookies(raw, "login-user.kugou.com");
                    _loadedCookie = raw;
                }
                catch (Exception ex) { Log.Warn("酷狗 cookie 加载失败：" + ex.Message); }
            }
        }

        /// <summary>用户退出登录：清掉内存里的 Cookie 与缓存标记，避免刷新时又带着旧登录态。</summary>
        public void OnLoggedOut()
        {
            lock (_cookieLock) { _loadedCookie = null; }
            _net.ClearCookies();
        }

        private static string CookieVal(string cookie, params string[] names)
        {
            if (string.IsNullOrEmpty(cookie)) return "";
            foreach (var part in cookie.Split(';'))
            {
                var t = part.Trim();
                int eq = t.IndexOf('=');
                if (eq <= 0) continue;
                string k = t.Substring(0, eq).Trim();
                foreach (var n in names)
                    if (k.Equals(n, StringComparison.OrdinalIgnoreCase))
                        return t.Substring(eq + 1).Trim();
            }
            return "";
        }

        private string UserId()
        {
            string uid = CookieVal(RawCookie, "userid", "KugooID", "kugouID", "UserId", "uid", "kg_uid");
            return uid == "0" ? "" : uid;
        }

        private string Token()
        {
            return CookieVal(RawCookie, "t", "token", "Token", "kg_token");
        }

        private bool PlaybackReady
        {
            get { return !string.IsNullOrEmpty(UserId()) && !string.IsNullOrEmpty(Token()); }
        }

        public static bool HasLogin(string cookie)
        {
            string uid = CookieVal(cookie, "userid", "KugooID", "kugouID", "UserId", "uid", "kg_uid");
            string token = CookieVal(cookie, "t", "token", "Token", "kg_token");
            return !string.IsNullOrEmpty(uid) && uid != "0" && !string.IsNullOrEmpty(token);
        }

        private static string Md5Hex(string s)
        {
            using (var md5 = MD5.Create())
            {
                var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder(32);
                foreach (var b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // ------------------------------------------------------------ 搜索

        public async Task<List<Song>> SearchAsync(string keyword, int limit, CancellationToken ct)
        {
            var list = new List<Song>();
            if (string.IsNullOrEmpty(keyword)) return list;
            if (limit <= 0) limit = 30;
            EnsureCookie();

            string url = SearchUrl + "?keyword=" + Uri.EscapeDataString(keyword) +
                         "&page=1&pagesize=" + limit +
                         "&platform=WebFilter&userid=0&clientver=2000&iscorrection=1&privilege_filter=0&filter=10";
            string text;
            try { text = await KgHttp.GetAsync(url, RawCookie, KgRef, 6000, 2, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return list; }
            catch (Exception ex) { Log.Warn("酷狗搜索失败：" + ex.Message); return list; }

            var j = J.Parse(text);
            foreach (var it in j.At("data.lists").Items)
            {
                var s = new Song();
                s.Source = MVPlayerNative.Core.Src.Kugou;
                string hash = it.Str("FileHash");
                if (string.IsNullOrEmpty(hash)) hash = it.Str("HQFileHash");
                if (string.IsNullOrEmpty(hash)) hash = it.Str("SQFileHash");
                if (string.IsNullOrEmpty(hash)) hash = it.Str("ResFileHash");
                if (string.IsNullOrEmpty(hash)) hash = it.Str("SuperFileHash");
                if (string.IsNullOrEmpty(hash)) continue;
                s.Id = hash;
                // 酷狗只在搜索响应里给高音质 hash；按 HQ|SQ|Res|Super 顺序编码进 MediaMid，
                // 取流时按用户音质偏好依次尝试（旧接口带登录票据时有机会返回对应档位）。
                string hq = it.Str("HQFileHash") ?? "";
                string sq = it.Str("SQFileHash") ?? "";
                string res = it.Str("ResFileHash") ?? "";
                string sup = it.Str("SuperFileHash") ?? "";
                string packed = hq + "|" + sq + "|" + res + "|" + sup;
                s.MediaMid = packed.Trim('|').Length == 0 ? "" : packed;
                s.Name = (it.Str("SongName") ?? "").Trim();
                if (string.IsNullOrEmpty(s.Name)) s.Name = (it.Str("FileName") ?? "").Trim();
                string singer = it.Str("SingerName");
                if (!string.IsNullOrEmpty(singer))
                {
                    foreach (var a in singer.Split(new[] { '、', '&', ',', '，', '/', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var t = a.Trim();
                        if (t.Length > 0) s.Artists.Add(t);
                    }
                }
                s.Album = it.Str("AlbumName");
                string aid = it.Str("AlbumID");
                s.AlbumId = aid;
                if (!string.IsNullOrEmpty(aid) && aid != "0") s.PicUrl = PicPrefix + aid + ".jpg";
                double dur = it.Dbl("Duration");
                if (dur <= 0) dur = it.Dbl("FileDuration");
                s.DurationMs = (int)(dur * 1000);
                long priv = it.Long("Privilege");
                s.Fee = (priv >= 10 && priv != 0) ? 1 : 0;
                list.Add(s);
            }
            return list;
        }

        /// <summary>歌单搜索（mobiles 公开歌单搜索，匿名可用）。</summary>
        public async Task<List<Playlist>> SearchPlaylistsAsync(string keyword, int limit, CancellationToken ct)
        {
            var list = new List<Playlist>();
            if (string.IsNullOrEmpty(keyword)) return list;
            if (limit <= 0) limit = 12;
            EnsureCookie();

            string url = "https://mobiles.kugou.com/api/v3/search/special?format=json&keyword=" +
                         Uri.EscapeDataString(keyword) + "&page=1&pagesize=" + limit + "&showtype=1";
            string text = null;
            try { text = await KgHttp.GetAsync(url, RawCookie, MRef, 6000, 2, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return list; }
            catch (Exception ex) { Log.Warn("酷狗歌单搜索失败：" + ex.Message); return list; }
            if (string.IsNullOrEmpty(text) || text.TrimStart().Length == 0 || text.TrimStart()[0] != '{') return list;

            J j;
            try { j = J.Parse(text); }
            catch (Exception ex) { Log.Warn("酷狗歌单搜索解析失败：" + ex.Message); return list; }
            foreach (var it in j.At("data.info").Items)
            {
                var pl = new Playlist();
                pl.Source = MVPlayerNative.Core.Src.Kugou;
                pl.Id = it.Str("specialid");
                if (string.IsNullOrEmpty(pl.Id)) continue;
                pl.Name = it.Str("specialname");
                if (string.IsNullOrEmpty(pl.Name)) continue;
                string img = it.Str("imgurl");
                if (!string.IsNullOrEmpty(img)) img = img.Replace("{size}", "240");
                pl.PicUrl = img;
                pl.TrackCount = (int)it.Long("songcount");
                pl.Creator = it.Str("nickname");
                pl.Kind = "search";
                list.Add(pl);
                if (list.Count >= limit) break;
            }
            Log.Info("[kg] 歌单搜索 playlists=" + list.Count);
            return list;
        }

        // ------------------------------------------------------------ 播放

        private static void AddKgHash(List<string> list, string h)
        {
            if (string.IsNullOrEmpty(h)) return;
            h = h.Trim().ToLowerInvariant();
            if (h.Length > 0 && !list.Contains(h)) list.Add(h);
        }

        private static List<string> KgCandidateHashes(Song song)
        {
            var list = new List<string>();
            // MediaMid 格式：HQ|SQ|Res|Super（老缓存可能只有 HQ 一段）。
            // standard 保持 128k 主 hash；其余档位从高音质 hash 往下试，失败/无权限再回退主 hash。
            if (song.WantedLevel != "standard" && !string.IsNullOrEmpty(song.MediaMid))
            {
                string[] parts = song.MediaMid.Split('|');
                string[] order = song.WantedLevel == "higher"
                    ? new[] { "0", "1", "2", "3" }
                    : new[] { "3", "2", "1", "0" };
                foreach (var idxStr in order)
                {
                    int idx = idxStr[0] - '0';
                    if (idx < parts.Length) AddKgHash(list, parts[idx]);
                }
            }
            AddKgHash(list, song.Id);
            return list;
        }

        private static string KgQualityLabel(long bitRate, string ext)
        {
            string e = (ext ?? "").Trim().ToLowerInvariant();
            string extName = e == "flac" ? "FLAC"
                : e == "m4a" ? "M4A"
                : e == "ogg" ? "OGG"
                : e == "mp3" ? "MP3"
                : e.ToUpperInvariant();
            if (e == "flac" || bitRate >= 900)
                return "无损" + (extName.Length > 0 ? " " + extName : "") + (bitRate > 0 ? " " + bitRate + "k" : "");
            if (bitRate > 0) return bitRate + "k " + (extName.Length > 0 ? extName : "音频");
            return extName.Length > 0 ? extName : "未知音质";
        }

        public async Task<bool> ResolvePlayUrlAsync(Song song, CancellationToken ct)
        {
            if (song == null || string.IsNullOrEmpty(song.Id)) return false;
            if (!string.IsNullOrEmpty(song.StreamUrl)) return true;
            if (!PlaybackReady)
            {
                Log.Warn("酷狗播放地址：需要登录（userid/token 缺失）");
                return false;
            }
            EnsureCookie();

            string uid = UserId();
            string token = Uri.EscapeDataString(Token());
            // 候选 hash（SQ/Super/HQ/主 hash 最多 5 个）并行问：以前串行每个 1 次往返，
            // 碰到失效高音质 hash 要把 5 次超时全等完；并行后最坏只等 1 个超时，结果仍按优先级取。
            List<string> cands = KgCandidateHashes(song);
            var tasks = new Task<KgResolveResult>[cands.Count];
            for (int i = 0; i < cands.Count; i++)
                tasks[i] = ResolveOneHashAsync(cands[i], uid, token, ct);
            KgResolveResult[] results;
            try { results = await Task.WhenAll(tasks).ConfigureAwait(false); }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return false;
                Log.Warn("酷狗取地址异常：" + ex.Message);
                return false;
            }

            string lastErr = "";
            for (int i = 0; i < results.Length; i++)
            {
                var r = results[i];
                if (r == null) continue;
                if (!string.IsNullOrEmpty(r.Stream))
                {
                    song.StreamUrl = r.Stream;
                    song.Referer = MRef;
                    song.Cookie = RawCookie;
                    song.Quality = KgQualityLabel(r.BitRate, r.Ext);
                    string hash = r.Hash ?? "";
                    Log.Info("[kg] 取流 hash=" + (hash.Length > 8 ? hash.Substring(0, 8) : hash)
                             + "… bitRate=" + r.BitRate + " ext=" + r.Ext + " → " + song.Quality);
                    return true;
                }
                if (string.IsNullOrEmpty(lastErr) && !string.IsNullOrEmpty(r.Err)) lastErr = r.Err;
            }
            Log.Warn("酷狗返回空播放地址" + (string.IsNullOrEmpty(lastErr) ? "" : "：" + lastErr));
            return false;
        }

        private sealed class KgResolveResult
        {
            public string Hash;
            public string Stream;
            public long BitRate;
            public string Ext;
            public string Err;
        }

        private async Task<KgResolveResult> ResolveOneHashAsync(string hash, string uid, string token, CancellationToken ct)
        {
            var r = new KgResolveResult();
            r.Hash = hash;
            try
            {
                string key = Md5Hex(hash + "kgcloud");
                string url = "https://m.kugou.com/app/i/getSongInfo.php?cmd=playInfo&hash=" + hash +
                             "&key=" + key + "&userid=" + uid + "&token=" + token;
                string text = await KgHttp.GetAsync(url, RawCookie, MRef, 3500, 1, ct).ConfigureAwait(false);
                var j = J.Parse(text);
                string stream = j.Str("url");
                if (string.IsNullOrEmpty(stream))
                {
                    foreach (var it in j.At("backup_url").Items)
                    {
                        stream = it.Str();
                        if (!string.IsNullOrEmpty(stream)) break;
                    }
                }
                if (string.IsNullOrEmpty(stream))
                {
                    r.Err = j.Str("error");
                    return r;
                }
                r.Stream = stream;
                r.BitRate = j.Long("bitRate");
                r.Ext = j.Str("extName");
            }
            catch (OperationCanceledException) { r.Err = "已取消"; }
            catch (Exception ex) { r.Err = ex.Message; }
            return r;
        }

        // ------------------------------------------------------------ 歌词

        public async Task<string> GetLyricAsync(Song song, CancellationToken ct)
        {
            if (song == null || string.IsNullOrEmpty(song.Id)) return null;
            EnsureCookie();
            // 实测：client=pc + keyword/duration 一起带，宁可多给参数也别漏（漏了 candidate 会是空的）
            int durSec = song.DurationMs > 0 ? (int)Math.Round(song.DurationMs / 1000.0) : 0;
            string kw = "";
            if (!string.IsNullOrEmpty(song.Name))
            {
                kw = song.Name;
                if (!string.IsNullOrEmpty(song.ArtistText)) kw += " " + song.ArtistText;
            }
            var cands = new List<string>();
            cands.Add("https://krcs.kugou.com/search?ver=1&man=yes&client=pc&keyword=" + Uri.EscapeDataString(kw) +
                      "&duration=" + durSec + "&hash=" + Uri.EscapeDataString(song.Id.ToLowerInvariant()));
            // 拿不到就只用 hash 再试一次（有的老歌关键字搜不到）
            cands.Add("https://krcs.kugou.com/search?ver=1&man=yes&client=pc&keyword=&duration=&hash=" +
                      Uri.EscapeDataString(song.Id.ToLowerInvariant()));

            string id = null, access = null;
            for (int ci = 0; ci < cands.Count && id == null; ci++)
            {
                string text;
                try { text = await KgHttp.GetAsync(cands[ci], RawCookie, KgRef, 3500, 1, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return null; }
                catch (Exception ex) { Log.Warn("酷狗歌词搜索失败：" + ex.Message); continue; }
                var j = J.Parse(text);
                long st = j.Long("status");
                if (st != 0 && st != 200) continue;
                var c0 = j.At("candidates.0");
                if (c0.IsNull) continue;
                id = c0.Str("id");
                access = c0.Str("accesskey");
            }
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(access)) return null;

            string dl = "https://lyrics.kugou.com/download?ver=1&client=pc&id=" + id +
                        "&accesskey=" + Uri.EscapeDataString(access) + "&fmt=lrc&charset=utf8";
            string res;
            try { res = await KgHttp.GetAsync(dl, RawCookie, KgRef, 3500, 1, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex) { Log.Warn("酷狗歌词下载失败：" + ex.Message); return null; }

            var jj = J.Parse(res);
            string b64 = jj.Str("content");
            if (string.IsNullOrEmpty(b64)) return null;
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(b64)); }
            catch { return null; }
        }

        // ------------------------------------------------------------ 歌单（走 m 站页面通道）

        private const string KgMobileRef = "https://m.kugou.com/";

        /// <summary>cookie 里的 userid（游客态是 "0"，UserId() 会把它转成空串）</summary>
        private string Uid()
        {
            return UserId();
        }

        public async Task<List<Playlist>> GetMyPlaylistsAsync(CancellationToken ct)
        {
            var list = new List<Playlist>();
            string uid = Uid();
            if (string.IsNullOrEmpty(uid) || uid == "0")
            {
                Log.Warn("酷狗我的歌单：需要登录（userid 缺失或为 0）");
                return list;
            }

            // 先 /plist/list/<uid>，空了再退 /plist/index/<uid>（两个包结构都兼容，见 docs/api-kg-qs.md §2.4.3）
            string[] urls = new string[]
            {
                "https://m.kugou.com/plist/list/" + uid + "?json=true",
                "https://m.kugou.com/plist/index/" + uid + "?json=true"
            };
            string lastText = null, lastUrl = null;
            for (int i = 0; i < urls.Length && list.Count == 0; i++)
            {
                if (ct.IsCancellationRequested) break;
                string text;
                try { text = await KgHttp.GetAsync(urls[i], RawCookie, KgMobileRef, 12000, 2, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Log.Warn("酷狗歌单 " + (i + 1) + "/" + urls.Length + " 失败：" + ex.Message); continue; }
                lastText = text;
                lastUrl = urls[i];
                try { list = ParseKgPlaylists(text); }
                catch (Exception ex) { Log.Warn("酷狗歌单解析失败：" + ex.Message); }
            }
            if (list.Count == 0)
                Log.Warn("酷狗我的歌单：接口返回空（未登录，或该账号没有公开歌单）uid=" + uid + " url=" + (lastUrl ?? "-")
                         + " 原文前 160：" + (string.IsNullOrEmpty(lastText) ? "(null)" : lastText.Substring(0, Math.Min(160, lastText.Length))));
            else Log.Info("酷狗我的歌单 " + list.Count + " 个");
            return list;
        }

        private static List<Playlist> ParseKgPlaylists(string text)
        {
            var list = new List<Playlist>();
            if (string.IsNullOrEmpty(text)) return list;
            var j = J.Parse(text);
            // {list:{list:{info}},total} 或 {plist:{list:{info}},total}
            var arr = j.At("list.list.info");
            if (arr.Count == 0) arr = j.At("plist.list.info");
            if (arr.Count == 0) arr = j.At("data.info");
            int total = (int)j.At("list.list.total").Long();
            if (total == 0) total = (int)j.At("plist.list.total").Long();

            // 坑：uid 不存在时接口静默回退成「全站热门 600 个」（一页 30 条、每条播放量动辄上千万）。
            // 首页 id 会变（3900117 → 3823475 …），所以不能写死 id：用 total>=600 且首条播放量离谱 来识别。
            var first = arr.ItemsList();
            if (total >= 600 && first.Count >= 30)
            {
                long hot = first[0].Long("playcount");
                if (hot >= 1000000)
                {
                    Log.Warn("酷狗我的歌单：uid 未被识别（返回的是全站热门 first=" + PickId(first[0]) +
                             " playcount=" + hot + "），已丢弃");
                    return list;
                }
            }

            foreach (var it in first)
            {
                if (it == null) continue;
                string id = PickId(it);
                if (string.IsNullOrEmpty(id)) continue;
                var pl = new Playlist();
                pl.Source = MVPlayerNative.Core.Src.Kugou;
                pl.Id = id;
                pl.Name = PickStr(it, "specialname", "special_name", "listname", "playlistname", "name", "title");
                long sc = PickLong(it, "songcount", "song_count", "total_count", "total", "songnum", "count");
                pl.TrackCount = (int)sc;
                pl.Creator = PickStr(it, "username", "nickname", "singername");
                string img = PickStr(it, "imgurl", "img_url", "img", "cover", "banner_url", "pic");
                if (!string.IsNullOrEmpty(img)) pl.PicUrl = img.Replace("{size}", "240");
                pl.Kind = "mine";
                list.Add(pl);
            }
            if (list.Count == 0 && total > 0) Log.Warn("酷狗歌单包结构不认识，total=" + total);
            return list;
        }

        private static string PickId(J it)
        {
            return PickStr(it, "specialid", "special_id", "global_collection_id", "gcid", "listid", "plistid", "id");
        }

        private static string PickStr(J it, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                string v = it.Str(names[i]);
                if (!string.IsNullOrEmpty(v)) return v;
            }
            return "";
        }

        private static long PickLong(J it, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                long v = it.Long(names[i]);
                if (v != 0) return v;
            }
            return 0;
        }

        public async Task<List<Song>> GetTracksAsync(Playlist pl, CancellationToken ct)
        {
            return await GetTracksInnerAsync(pl, ct, 0).ConfigureAwait(false);
        }

        /// <summary>
        /// maxSongs &gt; 0 表示「只要前 N 首」（日推只要 20 首）：把 pagesize 直接设成 N 一次拿完，
        /// 不再像以前那样为了 20 首把整张 839 首的榜单翻 9 页。maxSongs = 0 走全量并落磁盘缓存。
        /// </summary>
        private async Task<List<Song>> GetTracksInnerAsync(Playlist pl, CancellationToken ct, int maxSongs)
        {
            var songs = new List<Song>();
            if (pl == null || string.IsNullOrEmpty(pl.Id)) return songs;
            EnsureCookie();

            bool partial = maxSongs > 0;
            if (!partial)
            {
                List<Song> cached = HomeCache.LoadTracks(MVPlayerNative.Core.Src.Kugou, pl.Id);
                if (cached != null && cached.Count > 0) return cached;
            }

            // m 站详情只给 10 首且分页无效，必须走 mobiles
            int per = partial ? Math.Min(100, Math.Max(20, maxSongs)) : 100;
            int page = 1, total = int.MaxValue, got = 0;
            while (got < total && page <= 20 && (!partial || got < maxSongs))
            {
                string url = "https://mobiles.kugou.com/api/v3/special/song?specialid=" +
                             Uri.EscapeDataString(pl.Id) + "&page=" + page + "&pagesize=" + per + "&plat=0&version=8000&area_code=1&mid=1";
                string text;
                try { text = await KgHttp.GetAsync(url, RawCookie, KgRef, 12000, 2, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Log.Warn("酷狗歌单曲目第 " + page + " 页失败：" + ex.Message); break; }

                var j = J.Parse(text);
                long t = j.At("data.total").Long();
                if (t > 0) total = (int)t;
                var arr = j.At("data.info").ItemsList();
                if (arr.Count == 0) break;

                foreach (var it in arr)
                {
                    if (it == null) continue;
                    var s = new Song();
                    s.Source = MVPlayerNative.Core.Src.Kugou;
                    s.Id = it.Str("hash");
                    if (string.IsNullOrEmpty(s.Id)) continue;
                    string fn = it.Str("filename");
                    // "歌手 - 歌名"，拆不出就整体当歌名
                    string artist = "", name = fn;
                    int dash = fn == null ? -1 : fn.IndexOf(" - ", StringComparison.Ordinal);
                    if (dash > 0)
                    {
                        artist = fn.Substring(0, dash).Trim();
                        name = fn.Substring(dash + 3).Trim();
                    }
                    s.Name = name;
                    if (!string.IsNullOrEmpty(artist)) s.Artists.Add(artist);
                    long dur = it.Long("duration");
                    s.DurationMs = (int)(dur * 1000);
                    long aid = it.Long("album_id");
                    if (aid > 0) s.PicUrl = "https://imge.kugou.com/stdmusic/240/" + aid + ".jpg";
                    int priv = (int)it.Long("privilege");
                    s.Fee = (priv >= 10 && priv != 0) ? 1 : 0;
                    // mobiles 接口同样带 320hash/sqhash，按与搜索一致的 HQ|SQ|Res|Super 打包，供高音质取流使用。
                    string kh = (it.Str("320hash") ?? "").Trim();
                    if (kh.Length == 0) kh = (it.Str("hash_high") ?? "").Trim();
                    string ks = (it.Str("sqhash") ?? "").Trim();
                    string packed = kh + "|" + ks + "||";
                    s.MediaMid = packed.Trim('|').Length == 0 ? "" : packed;
                    songs.Add(s);
                }
                got += arr.Count;
                if (partial && got >= maxSongs) break;
                if (arr.Count < per) break;
                page++;
            }
            if (partial && songs.Count > maxSongs) songs.RemoveRange(maxSongs, songs.Count - maxSongs);
            Log.Info("酷狗歌单「" + pl.Name + "」曲目 " + songs.Count + " 首");
            if (!partial && songs.Count > 0) HomeCache.SaveTracks(MVPlayerNative.Core.Src.Kugou, pl.Id, songs);
            return songs;
        }

        public Account GetAccount() { return Acc; }

        // ------------------------------------------------------------ 每日推荐（m 站榜单）

        /// <summary>
        /// 酷狗没有真正意义上的「每日推荐」，用 m 站首页的推荐歌单拼出来：
        /// `special.list` 是编辑精选榜（600+ 个），`data` 是首页板块。
        /// 每日按日期取不同的几个榜，保证「今天和昨天不一样」。
        /// </summary>
        public async Task<List<Song>> GetDailySongsAsync(CancellationToken ct)
        {
            var songs = new List<Song>();
            List<Song> cachedDaily = HomeCache.LoadDaily(MVPlayerNative.Core.Src.Kugou);
            if (cachedDaily != null && cachedDaily.Count > 0) return cachedDaily;
            EnsureCookie();
            string text;
            try
            {
                text = await KgHttp.GetAsync("https://m.kugou.com/?json=true", RawCookie, KgMobileRef, 12000, 2, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return songs; }
            catch (Exception ex) { Log.Warn("酷狗每日推荐首页失败：" + ex.Message); return songs; }

            var j = J.Parse(text);
            var pool = new List<J>();
            foreach (var it in j.At("special.list.info").Items) if (it != null) pool.Add(it);
            if (pool.Count == 0)
            {
                foreach (var it in j.At("special.list").Items) if (it != null) pool.Add(it);
            }
            if (pool.Count == 0)
            {
                Log.Warn("酷狗每日推荐：首页没有 special.list");
                return songs;
            }

            // 按「今天是本年度的第几天」轮换起点，同一天稳定、隔天变化
            int day = DateTime.Now.DayOfYear;
            int picks = Math.Min(3, pool.Count);
            var picked = new List<J>(picks);
            for (int k = 0; k < picks; k++) picked.Add(pool[(day * 7 + k * 5) % pool.Count]);

            var seen = new HashSet<string>();
            var pickList = new List<Playlist>(picked.Count);
            for (int k = 0; k < picked.Count; k++)
            {
                string sid = PickId(picked[k]);
                if (string.IsNullOrEmpty(sid)) continue;
                var plObj = new Playlist();
                plObj.Source = MVPlayerNative.Core.Src.Kugou;
                plObj.Id = sid;
                plObj.Name = PickStr(picked[k], "specialname", "filename");
                pickList.Add(plObj);
            }

            // 3 个榜单并行、每个只要前 20 首。以前是串行拉整张榜单（839 首 = 9 页），单这一步就 9.9s。
            var perList = new List<Song>[pickList.Count];
            var jobs = new List<Task>(pickList.Count);
            for (int k = 0; k < pickList.Count; k++)
            {
                int idx = k;
                jobs.Add(Task.Run(async delegate
                {
                    try { perList[idx] = await GetTracksInnerAsync(pickList[idx], ct, 20).ConfigureAwait(false); }
                    catch (Exception ex) { Log.Warn("酷狗每日推荐取「" + pickList[idx].Name + "」失败：" + ex.Message); }
                }));
            }
            try { await Task.WhenAll(jobs).ConfigureAwait(false); } catch { }

            // 按 0/1/2 榜的固定顺序合并去重（并行完成顺序不固定，这里排序保证同一天结果稳定）
            for (int k = 0; k < perList.Length && songs.Count < 60; k++)
            {
                var tracks = perList[k];
                if (tracks == null) continue;
                for (int i = 0; i < tracks.Count && i < 20 && songs.Count < 60; i++)
                    if (seen.Add(tracks[i].Id)) songs.Add(tracks[i]);
            }
            Log.Info("酷狗每日推荐 " + songs.Count + " 首（来自 " + pickList.Count + " 个榜单）");
            if (songs.Count > 0) HomeCache.SaveDaily(MVPlayerNative.Core.Src.Kugou, songs);
            return songs;
        }

        /// <summary>酷狗 cookie 登录：要有非 0 的 userid 和 token（游客态也会下发 userid=0）。</summary>
        // ---------------- IQrLoginProvider ----------------
        // ---------------- 网页扫码登录 ----------------
        // 接口契约实测过：/v2/qrcode 出码（返回 qrcode key + base64 图片），
        // /v2/get_userinfo_qrcode 轮询，status=4 时直接给 token + userid。
        // 所有请求必须带 MD5 双夹心签名：除 signature 外全部参数按 key 升序拼 k=v，
        // 两边夹盐再 MD5 转大写。缺 srcappid 会返回 20006。
        private const string KgWebSalt = "NVPh5oo715z5DIWAeQlhMDsWXXQV4hwt";
        private const string KgQrAppId = "1014";
        private const string KgQrTxt = "https://h5.kugou.com/apps/loginQRCode/html/index.html?appid=1014&";
        private string _qrKey;
        private string _qrMid;
        private const string KgQrDfid = "-";

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        private string QrMid()
        {
            if (!string.IsNullOrEmpty(_qrMid)) return _qrMid;
            string saved = CookieVal(RawCookie, "KUGOU_API_MID");
            if (!string.IsNullOrEmpty(saved) && saved.Length == 32) { _qrMid = saved; return _qrMid; }
            _qrMid = Md5Hex(Guid.NewGuid().ToString("N"));
            return _qrMid;
        }

        private static string KgSign(Dictionary<string, string> par)
        {
            var keys = new List<string>(par.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            foreach (var k in keys) sb.Append(k).Append('=').Append(par[k] == null ? "" : par[k]);
            string raw = KgWebSalt + sb.ToString() + KgWebSalt;
            using (var md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(raw));
                var hs = new StringBuilder(32);
                foreach (byte b in h) hs.Append(b.ToString("X2"));
                return hs.ToString();
            }
        }

        private static string KgQuery(Dictionary<string, string> par)
        {
            var keys = new List<string>(par.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            foreach (var k in keys)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(k).Append('=').Append(Uri.EscapeDataString(par[k] == null ? "" : par[k]));
            }
            return sb.ToString();
        }

        private Dictionary<string, string> QrBaseParams()
        {
            var par = new Dictionary<string, string>();
            par["appid"] = KgQrAppId;
            par["clientver"] = "20000";
            par["clienttime"] = NowMs().ToString();
            par["mid"] = QrMid();
            par["uuid"] = QrMid();
            par["dfid"] = KgQrDfid;
            return par;
        }

        async Task<string> IQrLoginProvider.CreateQrAsync(CancellationToken ct)
        {
            _qrKey = null;
            _qrErrStreak = 0;
            try
            {
                var par = QrBaseParams();
                par["type"] = "1";
                par["plat"] = "4";
                par["srcappid"] = "2919";
                par["qrcode_txt"] = KgQrTxt;
                par["signature"] = KgSign(par);
                string url = "https://login-user.kugou.com/v2/qrcode?" + KgQuery(par);
                string text = await _net.GetAsync(url, "https://www.kugou.com/", null, ct).ConfigureAwait(false);
                var j = J.Parse(text);
                long ec = j.Long("error_code");
                if (ec != 0)
                {
                    Log.Warn("酷狗取二维码失败 error_code=" + ec + " " + j.Str("data"));
                    return null;
                }
                string key = j.At("data").Str("qrcode");
                if (string.IsNullOrEmpty(key)) { Log.Warn("酷狗取二维码：响应里没有 qrcode"); return null; }
                _qrKey = key;
                Log.Info("酷狗二维码已生成 key=" + key);
                return KgQrTxt + "qrcode=" + key;
            }
            catch (Exception ex) { Log.Warn("酷狗取二维码异常：" + ex.Message); return null; }
        }

        async Task<QrState> IQrLoginProvider.PollQrAsync(string session, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(_qrKey)) return QrState.Failed;
            try
            {
                var par = QrBaseParams();
                par["appid"] = KgQrAppId;
                par["srcappid"] = "2919";
                par["plat"] = "4";
                par["qrcode"] = _qrKey;
                par["dev"] = "-";
                par["signature"] = KgSign(par);
                string url = "https://login-user.kugou.com/v2/get_userinfo_qrcode?" + KgQuery(par);
                string text = await _net.GetAsync(url, "https://www.kugou.com/", null, ct).ConfigureAwait(false);
                var j = J.Parse(text);
                long ec = j.Long("error_code");
                if (ec != 0)
                {
                    // 以前 error_code 非 0 永远回 Waiting：二维码 session 失效 / 风控时宿主会一直空转轮询。
                    _qrErrStreak++;
                    Log.Warn("酷狗扫码轮询 error_code=" + ec + "（连续 " + _qrErrStreak + " 次）");
                    return _qrErrStreak >= 6 ? QrState.Failed : QrState.Waiting;
                }
                _qrErrStreak = 0;
                var d = j.At("data");
                int st = (int)d.Long("status");
                if (st == 1) return QrState.Waiting;
                if (st == 2) return QrState.Scanned;
                if (st == 0) return QrState.Expired;
                if (st == 4)
                {
                    string token = d.Str("token");
                    string userid = d.Str("userid");
                    if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(userid))
                    {
                        Log.Warn("酷狗扫码成功但响应里缺 token/userid");
                        return QrState.Failed;
                    }
                    string cookie = "token=" + token + "; userid=" + userid +
                                    "; KUGOU_API_MID=" + QrMid() + "; dfid=" + KgQrDfid;
                    string nick = d.Str("nickname");
                    if (string.IsNullOrEmpty(nick)) nick = d.Str("username");
                    bool ok = await LoginByCookieAsync(cookie, nick).ConfigureAwait(false);
                    return ok ? QrState.Success : QrState.Failed;
                }
                return QrState.Waiting;
            }
            catch (OperationCanceledException) { return QrState.Waiting; }
            catch (Exception ex)
            {
                _qrErrStreak++;
                Log.Warn("酷狗扫码轮询异常：" + ex.Message + "（连续 " + _qrErrStreak + " 次）");
                return _qrErrStreak >= 8 ? QrState.Failed : QrState.Waiting;
            }
        }

        async Task<bool> IQrLoginProvider.LoginByCookieAsync(string cookie, CancellationToken ct)
        {
            return await LoginByCookieAsync(cookie).ConfigureAwait(false);
        }

        int IQrLoginProvider.PollIntervalMs { get { return 1500; } }

        public async Task<bool> LoginByCookieAsync(string cookie, string nick = null)
        {
            if (string.IsNullOrWhiteSpace(cookie)) return false;
            cookie = cookie.Trim();
            if (!HasLogin(cookie))
            {
                Log.Warn("酷狗 cookie 缺少 userid 或 token");
                return false;
            }
            try
            {
                _net.LoadCookies(cookie, "kugou.com");
                _net.LoadCookies(cookie, "www.kugou.com");
                _net.LoadCookies(cookie, "m.kugou.com");
                _net.LoadCookies(cookie, "login-user.kugou.com");
                lock (_cookieLock) { _loadedCookie = cookie; }
            }
            catch (Exception ex) { Log.Warn("酷狗 cookie 加载失败：" + ex.Message); }

            var acc = _st.GetAccount(MVPlayerNative.Core.Src.Kugou);
            acc.Source = MVPlayerNative.Core.Src.Kugou;
            acc.Logged = true;
            acc.Cookie = cookie;
            acc.Uid = CookieVal(cookie, "userid", "KugooID", "kugouID", "UserId", "uid", "kg_uid");
            acc.Name = !string.IsNullOrWhiteSpace(nick) ? nick : ("酷狗 " + acc.Uid);
            acc.Avatar = "";
            _st.Save();

            await Task.Delay(1).ConfigureAwait(false);
            Log.Info("酷狗登录成功 uid=" + acc.Uid);
            return true;
        }
    }
}
