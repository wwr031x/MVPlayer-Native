// QQ 音乐（qq）—— 搜索免签；播放 musicu.fcg（ct:19）；歌单 ct:24 + 三件套。见 api-spec.md §4。
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public sealed class QQPlatform : IPlatform, IDailySource, IQrLoginProvider, IQrPngProvider, IPlaylistSearchProvider, MVPlayerNative.Platforms.ILogoutAware
    {
        private const string QQRef = "https://y.qq.com/";
        private const string SearchUrl = "https://c.y.qq.com/soso/fcgi-bin/client_search_cp";
        private const string MusicU = "https://u.y.qq.com/cgi-bin/musicu.fcg";
        private const string PicPrefix = "https://y.gtimg.cn/music/photo_new/T002R300x300M000";

        // 音质从高到低：臻品母带 / 全景声 / 无损 FLAC / 无损 / 320k / 192k / 96k / 128k。
        // 同一次 CgiGetVkey 批量请求全部带上：服务端按账号权限返回 purl，没权限的档位只回 104003/104009，不增加往返。
        private static readonly string[][] QQBestChain =
        {
            new[] { "AI00", ".flac", "臻品母带 FLAC" },
            new[] { "Q000", ".flac", "全景声 FLAC" },
            new[] { "F000", ".flac", "无损 FLAC" },
            new[] { "RS01", ".flac", "无损 FLAC" },
            new[] { "M800", ".mp3",  "320k MP3" },
            new[] { "C600", ".m4a",  "192k AAC" },
            new[] { "C400", ".m4a",  "96k AAC" },
            new[] { "M500", ".mp3",  "128k MP3" }
        };

        private static readonly string[][] QQHigherChain =
        {
            new[] { "M800", ".mp3",  "320k MP3" },
            new[] { "C600", ".m4a",  "192k AAC" },
            new[] { "C400", ".m4a",  "96k AAC" },
            new[] { "M500", ".mp3",  "128k MP3" },
            new[] { "F000", ".flac", "无损 FLAC" },
            new[] { "AI00", ".flac", "臻品母带 FLAC" },
            new[] { "Q000", ".flac", "全景声 FLAC" },
            new[] { "RS01", ".flac", "无损 FLAC" }
        };

        private static readonly string[][] QQStandardChain =
        {
            new[] { "C400", ".m4a",  "96k AAC" },
            new[] { "M500", ".mp3",  "128k MP3" },
            new[] { "C600", ".m4a",  "192k AAC" },
            new[] { "M800", ".mp3",  "320k MP3" },
            new[] { "F000", ".flac", "无损 FLAC" },
            new[] { "AI00", ".flac", "臻品母带 FLAC" },
            new[] { "Q000", ".flac", "全景声 FLAC" },
            new[] { "RS01", ".flac", "无损 FLAC" }
        };

        private static string[][] QQFormatsFor(string wanted)
        {
            if (wanted == "standard") return QQStandardChain;
            if (wanted == "higher") return QQHigherChain;
            return QQBestChain;
        }

        private readonly NetSession _net;
        /// <summary>连续非 200（当前实测是 403 风控）次数，达阈值直接停轮询。</summary>
        private int _qq403Streak;
        private readonly Settings _st;
        private string _loadedCookie;
        private readonly object _cookieLock = new object();
        /// <summary>搜索并发闸门：首页「无限听歌」会同时打十几个同关键词搜索，无节制并发会被 QQ 直接挂起到超时。</summary>
        private static readonly SemaphoreSlim SearchGate = new SemaphoreSlim(6, 6);

        public QQPlatform(Settings st)
        {
            _st = st;
            _net = Net.QQ;
        }

        public string Src { get { return MVPlayerNative.Core.Src.QQ; } }

        // ------------------------------------------------------------ cookie

        private Account Acc { get { return _st == null ? null : _st.GetAccount(MVPlayerNative.Core.Src.QQ); } }

        private string RawCookie
        {
            get
            {
                var a = Acc;
                return a == null ? "" : (a.Cookie ?? "");
            }
        }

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
                    _net.LoadCookies(raw, "y.qq.com");
                    _net.LoadCookies(raw, "qq.com");
                    _loadedCookie = raw;
                }
                catch (Exception ex) { Log.Warn("QQ cookie 加载失败：" + ex.Message); }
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

        private string Uin()
        {
            string u = CookieVal(RawCookie, "uin", "qqmusic_uin", "p_uin", "wxuin");
            var sb = new StringBuilder();
            foreach (char c in u) if (char.IsDigit(c)) sb.Append(c);
            return sb.ToString();
        }

        private string Key()
        {
            return CookieVal(RawCookie, "qm_keyst", "qqmusic_key", "music_key", "wxskey");
        }

        public static bool HasLogin(string cookie)
        {
            string uin = CookieVal(cookie, "uin", "qqmusic_uin", "p_uin", "wxuin");
            string key = CookieVal(cookie, "qm_keyst", "qqmusic_key", "music_key", "wxskey");
            string loose = key;
            if (string.IsNullOrEmpty(loose)) loose = CookieVal(cookie, "p_skey", "skey");
            return !string.IsNullOrEmpty(uin) && !string.IsNullOrEmpty(loose);
        }

        private bool PlaybackReady { get { return !string.IsNullOrEmpty(Uin()) && !string.IsNullOrEmpty(Key()); } }

        private static uint Hash33(string s)
        {
            uint h = 5381;
            foreach (char c in s) h += (h << 5) + (uint)c;
            return h & 0x7fffffff;
        }

        // ------------------------------------------------------------ 搜索

        public async Task<List<Song>> SearchAsync(string keyword, int limit, CancellationToken ct)
        {
            var list = new List<Song>();
            if (string.IsNullOrEmpty(keyword)) return list;
            if (limit <= 0) limit = 30;
            EnsureCookie();

            string url = SearchUrl + "?format=json&new_json=1&p=1&n=" + limit + "&cr=1&catZhida=1&w=" +
                         Uri.EscapeDataString(keyword);
            bool entered = false;
            try
            {
                // 并发闸门：同一时刻最多 6 个搜索在飞；超时 6s、失败再试 1 次；上层 ct 取消立即放行。
                await SearchGate.WaitAsync(ct).ConfigureAwait(false);
                entered = true;
                string text = await QqHttp.GetAsync(url, RawCookie, QQRef, 6000, 2, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(text)) return list;
                var j = J.Parse(text);
                foreach (var it in j.At("data.song.list").Items)
                {
                    var s = ToSong(it);
                    if (s != null) list.Add(s);
                }
            }
            catch (OperationCanceledException) { return list; }
            catch (Exception ex) { Log.Warn("QQ 搜索失败：" + ex.Message); }
            finally
            {
                if (entered)
                {
                    try { SearchGate.Release(); } catch { }
                }
            }
            return list;
        }

        /// <summary>歌单搜索（公开歌单，c.y.qq.com client_music_search_songlist，匿名也可用）。</summary>
        public async Task<List<Playlist>> SearchPlaylistsAsync(string keyword, int limit, CancellationToken ct)
        {
            var list = new List<Playlist>();
            if (string.IsNullOrEmpty(keyword)) return list;
            if (limit <= 0) limit = 12;
            EnsureCookie();

            string url = "https://c.y.qq.com/soso/fcgi-bin/client_music_search_songlist?format=json&num_per_page=" +
                         limit + "&page_no=0&query=" + Uri.EscapeDataString(keyword) + "&remoteplace=txt.yqq.playlist";
            bool entered = false;
            try
            {
                await SearchGate.WaitAsync(ct).ConfigureAwait(false);
                entered = true;
                string text = await QqHttp.GetAsync(url, RawCookie, QQRef, 6000, 2, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(text)) return list;
                var j = J.Parse(text);
                foreach (var it in j.At("data.list").Items)
                {
                    var pl = new Playlist();
                    pl.Source = MVPlayerNative.Core.Src.QQ;
                    pl.Id = it.Str("dissid");
                    if (string.IsNullOrEmpty(pl.Id)) continue;
                    pl.Name = it.Str("dissname");
                    if (string.IsNullOrEmpty(pl.Name)) continue;
                    pl.PicUrl = it.Str("imgurl");
                    pl.TrackCount = (int)it.Long("song_count");
                    pl.Creator = it.Str("creator.name");
                    pl.Kind = "search";
                    list.Add(pl);
                    if (list.Count >= limit) break;
                }
                Log.Info("[qq] 歌单搜索 playlists=" + list.Count);
            }
            catch (OperationCanceledException) { return list; }
            catch (Exception ex) { Log.Warn("QQ 歌单搜索失败：" + ex.Message); }
            finally
            {
                if (entered) { try { SearchGate.Release(); } catch { } }
            }
            return list;
        }

        private static Song ToSong(J it)
        {
            if (it.IsNull) return null;
            var s = new Song();
            s.Source = MVPlayerNative.Core.Src.QQ;
            s.Id = it.Str("songmid");
            if (string.IsNullOrEmpty(s.Id)) s.Id = it.Str("mid");
            if (string.IsNullOrEmpty(s.Id)) return null;
            s.MediaMid = it.Str("media_mid");
            if (string.IsNullOrEmpty(s.MediaMid)) s.MediaMid = it.Str("file.media_mid");
            if (string.IsNullOrEmpty(s.MediaMid)) s.MediaMid = s.Id;
            s.Name = it.Str("songname");
            if (string.IsNullOrEmpty(s.Name)) s.Name = it.Str("name");
            if (string.IsNullOrEmpty(s.Name)) s.Name = it.Str("title");
            s.Artists = it.StrList("singer", "name");
            s.Album = it.Str("albumname");
            if (string.IsNullOrEmpty(s.Album)) s.Album = it.Str("album.name");
            string amid = it.Str("albummid");
            if (string.IsNullOrEmpty(amid)) amid = it.Str("album.mid");
            s.AlbumId = amid;
            if (!string.IsNullOrEmpty(amid)) s.PicUrl = PicPrefix + amid + ".jpg";
            double iv = it.Dbl("interval");
            if (iv <= 0) iv = it.Dbl("duration");
            s.DurationMs = iv > 1000 ? (int)iv : (int)(iv * 1000);
            long pay = it.Long("pay.payplay");
            if (pay == 0) pay = it.Long("pay.pay_play");
            s.Fee = pay == 0 ? 0 : 1;
            return s;
        }

        // ------------------------------------------------------------ 播放

        private Task<string> MusicUAsync(string body, CancellationToken ct)
        {
            return MusicUAsync(body, 8000, 2, ct);
        }

        private Task<string> MusicUAsync(string body, int timeoutMs, int attempts, CancellationToken ct)
        {
            EnsureCookie();
            var headers = new Dictionary<string, string> { { "Origin", "https://y.qq.com" } };
            // 关键：musicu.fcg 必须带上登录 Cookie（全量 raw），否则服务端按游客处理，
            // 只会返回免费档 vkey，VIP 歌拿到的 purl 直接 404。
            return QqHttp.PostJsonAsync(MusicU, body, RawCookie, QQRef, headers, timeoutMs, attempts, ct);
        }

        public async Task<bool> ResolvePlayUrlAsync(Song song, CancellationToken ct)
        {
            if (song == null || string.IsNullOrEmpty(song.Id)) return false;
            if (!string.IsNullOrEmpty(song.StreamUrl)) return true;

            // 未登录也试一次：免费档（C400/M500）用 uin=0 就能拿到，只有 VIP 档才需要登录
            bool logged = PlaybackReady;
            string uin = logged ? Uin() : "0";
            string key = logged ? Key() : "";
            string mid = string.IsNullOrEmpty(song.MediaMid) ? song.Id : song.MediaMid;
            string songmid = song.Id;   // 注意：请求里的 songmid 必须用歌曲的 songmid，filename 才用 mediaMid
            string guid = new Random().Next(1000000000, 2000000000).ToString();

            // 音质偏好：auto/lossless 优先无损与母带，higher 先 320k，standard 先 96k AAC；
            // 某档没权限时服务端 purl 为空，循环会继续试下一档，非会员机也能正常出声。
            string[][] formats = QQFormatsFor(song.WantedLevel);

            var filenames = new StringBuilder();
            var mids = new StringBuilder();
            var types = new StringBuilder();
            for (int i = 0; i < formats.Length; i++)
            {
                if (i > 0) { filenames.Append(','); mids.Append(','); types.Append(','); }
                filenames.Append('"').Append(formats[i][0]).Append(mid).Append(formats[i][1]).Append('"');
                mids.Append('"').Append(songmid).Append('"');
                types.Append('0');
            }

            var sb = new StringBuilder();
            sb.Append("{\"comm\":{\"uin\":\"").Append(uin)
              .Append("\",\"format\":\"json\",\"ct\":19,\"cv\":0,\"authst\":\"").Append(key)
              .Append("\"},\"req_0\":{\"module\":\"vkey.GetVkeyServer\",\"method\":\"CgiGetVkey\",\"param\":{")
              .Append("\"guid\":\"").Append(guid)
              .Append("\",\"songmid\":[").Append(mids)
              .Append("],\"songtype\":[").Append(types)
              .Append("],\"uin\":\"").Append(uin)
              .Append("\",\"loginflag\":1,\"platform\":\"20\",\"filename\":[").Append(filenames)
              .Append("]}}}");

            string text;
            try { text = await MusicUAsync(sb.ToString(), 3800, 1, ct).ConfigureAwait(false); }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return false;
                Log.Warn("QQ 取地址失败：" + ex.Message); return false;
            }

            var j = J.Parse(text);
            string sip = j.Str("req_0.data.sip.0");
            if (string.IsNullOrEmpty(sip)) sip = "https://ws.stream.qqmusic.qq.com/";
            if (!sip.EndsWith("/")) sip += "/";

            bool allNoRight = true;
            int idx = 0;
            foreach (var it in j.At("req_0.data.midurlinfo").Items)
            {
                string purl = it.Str("purl");
                if (!string.IsNullOrEmpty(purl))
                {
                    // 优先按响应里的 filename 前缀匹配，避免服务端顺序变化时标错音质。
                    string fn = it.Str("filename");
                    string[] fmt = null;
                    if (!string.IsNullOrEmpty(fn))
                    {
                        for (int fi = 0; fi < formats.Length; fi++)
                        {
                            if (fn.StartsWith(formats[fi][0], StringComparison.OrdinalIgnoreCase))
                            {
                                fmt = formats[fi];
                                break;
                            }
                        }
                    }
                    if (fmt == null) fmt = formats[Math.Min(idx, formats.Length - 1)];

                    bool absolute = purl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                                 || purl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                    song.StreamUrl = absolute ? purl : sip + purl;
                    song.Referer = QQRef;
                    song.Cookie = RawCookie;
                    song.Quality = fmt[2];
                    Log.Info("[qq] 取流命中 " + fmt[0] + fmt[1] + " → " + song.Quality);
                    return true;
                }
                if (it.Long("result") != 104003) allNoRight = false;
                idx++;
            }
            Log.Warn(allNoRight
                ? "QQ 返回无权限（104003）：这首歌全部音质都需要 VIP"
                : "QQ 返回空播放地址（可能需要 VIP 或授权已过期）");
            return false;
        }

        // ------------------------------------------------------------ 歌词

        public async Task<string> GetLyricAsync(Song song, CancellationToken ct)
        {
            if (song == null || string.IsNullOrEmpty(song.Id)) return null;
            EnsureCookie();
            string url = "https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=" +
                         Uri.EscapeDataString(song.Id) + "&format=json&nobase64=1&g_tk=5381";
            string text;
            try { text = await QqHttp.GetAsync(url, RawCookie, QQRef, 3200, 1, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex) { Log.Warn("QQ 歌词失败：" + ex.Message); return null; }
            if (string.IsNullOrEmpty(text)) return null;
            text = text.Trim();
            if (text.StartsWith("MusicJsonCallback", StringComparison.OrdinalIgnoreCase))
            {
                int a = text.IndexOf('(');
                int b = text.LastIndexOf(')');
                if (a >= 0 && b > a) text = text.Substring(a + 1, b - a - 1);
            }
            var j = J.Parse(text);
            string lrc = j.Str("lyric");
            if (string.IsNullOrEmpty(lrc)) return null;
            lrc = WebUtility.HtmlDecode(lrc);
            string trans = j.Str("trans");
            if (!string.IsNullOrEmpty(trans))
            {
                trans = WebUtility.HtmlDecode(trans);
                lrc = lrc + "\n<<<TRANS>>>\n" + trans;
            }
            return lrc;
        }

        // ------------------------------------------------------------ 歌单

        private string UserComm(long ct2)
        {
            string uin = Uin();
            string key = Key();
            // 匿名（未登录）：musicu.fcg 的公开歌单接口（CgiGetDiss）接受 uin=0 + 空 authst，
            // 这样未登录也能打开「歌单搜索」找到的公开歌单，不会因为 PlaybackReady=false 直接空列表。
            if (string.IsNullOrEmpty(uin)) { uin = "0"; key = key ?? ""; }
            string tme = uin.Length >= 19 ? "1" : "0";
            string gtk = Hash33(key).ToString();
            // 按 docs/api-ne-qq.md §2.0 实测可用的骨架带齐 qq / platform / g_tk_new_20200303
            return "\"comm\":{\"ct\":" + ct2 + ",\"cv\":0,\"format\":\"json\",\"uin\":\"" + uin +
                   "\",\"qq\":\"" + uin + "\",\"platform\":\"yqq.json\",\"tmeLoginType\":\"" + tme +
                   "\",\"g_tk\":\"" + gtk + "\",\"g_tk_new_20200303\":\"" + gtk + "\",\"authst\":\"" + key + "\"}";
        }

        /// <summary>每日推荐 30 首：先拉 RecommendFeed 找 subtype=510 的卡，再用 CgiGetDiss 取歌。</summary>
        public async Task<List<Song>> GetDailySongsAsync(CancellationToken ct)
        {
            var list = new List<Song>();
            if (!PlaybackReady) { Log.Warn("QQ 每日推荐：需要登录"); return list; }

            // 日推是登录态内容，缓存 key 带 uin，换号不会串
            string dailyKey = "qq:" + Uin();
            List<Song> cachedDaily = HomeCache.LoadDaily(dailyKey);
            if (cachedDaily != null && cachedDaily.Count > 0) return cachedDaily;

            string body = "{" + UserComm(24) + ",\"req_0\":{\"module\":\"music.recommend.RecommendFeed\"," +
                          "\"method\":\"get_recommend_feed\",\"param\":{\"direction\":0,\"page\":1," +
                          "\"v_cache\":[],\"v_uniq\":[],\"s_num\":0}}}";
            string text;
            try { text = await MusicUAsync(body, ct).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("QQ 每日推荐 Feed 失败：" + ex.Message); return list; }

            var j = J.Parse(text);
            long code = j.Long("req_0.code");
            if (code != 0) { Log.Warn("QQ 每日推荐 Feed code=" + code); return list; }

            // 风格改版时结构会变，递归扫所有 v_card 找 subtype===510，别写死 v_shelf[0]
            string disstid = null, dirid = "202";
            var shelves = j.At("req_0.data.v_shelf").ItemsList();
            for (int si = 0; si < shelves.Count && disstid == null; si++)
            {
                var niches = shelves[si].At("v_niche").ItemsList();
                for (int ni = 0; ni < niches.Count && disstid == null; ni++)
                {
                    var cards = niches[ni].At("v_card").ItemsList();
                    for (int ci = 0; ci < cards.Count; ci++)
                    {
                        if ((int)cards[ci].Long("subtype") != 510) continue;
                        disstid = cards[ci].Str("id");
                        string d = cards[ci].Str("miscellany.dirid");
                        if (!string.IsNullOrEmpty(d)) dirid = d;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(disstid)) { Log.Warn("QQ 每日推荐：没找到 subtype=510 的卡"); return list; }

            string body2 = "{" + UserComm(24) + ",\"req_0\":{\"module\":\"music.srfDissInfo.DissInfo\"," +
                           "\"method\":\"CgiGetDiss\",\"param\":{\"disstid\":" + disstid + ",\"dirid\":" + dirid +
                           ",\"tag\":1,\"song_begin\":0,\"song_num\":30,\"userinfo\":1}}}";
            string text2;
            try { text2 = await MusicUAsync(body2, ct).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("QQ 每日推荐取歌失败：" + ex.Message); return list; }

            var j2 = J.Parse(text2);
            var data = j2.At("req_0.data");
            if (data.IsNull) { Log.Warn("QQ 每日推荐：取歌返回空"); return list; }
            foreach (var it in data.At("songlist").Items)
            {
                var s = ToSong(it);
                if (s != null) list.Add(s);
            }
            Log.Info("QQ 每日推荐 " + list.Count + " 首");
            if (list.Count > 0) HomeCache.SaveDaily(dailyKey, list);
            return list;
        }

        public async Task<List<Playlist>> GetMyPlaylistsAsync(CancellationToken ct)
        {
            var list = new List<Playlist>();
            Log.Info("[qq] 拉我的歌单：PlaybackReady=" + PlaybackReady + " uin=" + Uin() + " key长=" + (Key() == null ? 0 : Key().Length));
            if (!PlaybackReady) return list;
            string uin = Uin();
            string body = "{" + UserComm(24) + ",\"req_0\":{\"module\":\"music.musicasset.PlaylistBaseRead\"," +
                          "\"method\":\"GetPlaylistByUin\",\"param\":{\"uin\":\"" + uin + "\"}}}";
            string text;
            try { text = await MusicUAsync(body, ct).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("QQ 我的歌单失败：" + ex.Message); return list; }

            var j = J.Parse(text);
            long code = j.Long("req_0.code");
            if (code != 0) { Log.Warn("QQ 我的歌单 code=" + code); return list; }
            int rawCount = j.At("req_0.data.v_playlist").Count;
            Log.Info("[qq] GetPlaylistByUin 返回 v_playlist=" + rawCount + " 条；原始：" +
                     (text.Length > 360 ? text.Substring(0, 360) : text));

            foreach (var p in j.At("req_0.data.v_playlist").Items)
            {
                var pl = new Playlist();
                pl.Source = MVPlayerNative.Core.Src.QQ;
                pl.Id = p.Str("tid");
                if (string.IsNullOrEmpty(pl.Id)) pl.Id = p.Str("disstid");
                pl.Name = p.Str("dirName");
                if (string.IsNullOrEmpty(pl.Name)) pl.Name = p.Str("title");
                pl.PicUrl = p.Str("picUrl");
                if (string.IsNullOrEmpty(pl.PicUrl)) pl.PicUrl = p.Str("cover");
                pl.TrackCount = (int)p.Long("songNum");
                pl.Creator = p.Str("nickname");
                if (string.IsNullOrEmpty(pl.Creator)) pl.Creator = p.Str("creator");
                pl.Sub = p.Str("dirId") == "201" ? "喜欢" : "";
                pl.Kind = "mine";
                // 「我喜欢」是虚拟歌单（tid 可能为空），单独记下来，取曲目时走 special_song
                if (p.Str("dirId") == "201")
                {
                    pl.Meta = "liked";
                    if (string.IsNullOrEmpty(pl.Id)) pl.Id = "liked-" + uin;
                    if (string.IsNullOrEmpty(pl.Name)) pl.Name = "我喜欢";
                }
                // 按 Id 去重：QQ 的 v_playlist 里可能返回多条 dirId=201（都用 liked-<uin> 当 Id），
                // 不去重的话主页 3D 环会画出七八张一模一样的「我喜欢」卡片。
                if (!string.IsNullOrEmpty(pl.Id))
                {
                    bool dup = false;
                    for (int k = 0; k < list.Count; k++)
                        if (list[k].Id == pl.Id) { dup = true; break; }
                    if (!dup) list.Add(pl);
                }
            }

            // v_playlist 常常不带「我喜欢」，单独补一张，保证入口一定在
            bool hasLiked = false;
            for (int i = 0; i < list.Count; i++) if (list[i].Meta == "liked") { hasLiked = true; break; }
            if (!hasLiked)
            {
                var fav = new Playlist();
                fav.Source = MVPlayerNative.Core.Src.QQ;
                fav.Id = "liked-" + uin;
                fav.Name = "我喜欢";
                fav.Sub = "喜欢";
                fav.Kind = "mine";
                fav.Meta = "liked";
                list.Insert(0, fav);
            }
            Log.Info("[qq] 我的歌单 " + list.Count + " 个：" + (list.Count > 0 ? list[0].Name : "空"));
            return list;
        }

        /// <summary>
        /// 「我喜欢」：与普通歌单同一个接口 CgiGetDiss，只是带 dirid=201（见 docs/api-ne-qq.md §2.9.1 实测）。
        /// 旧实现用的 SpecialSong.GetSongList 模块不存在，每次都被回 500003（module 不存在）。
        /// likedTid 是 v_playlist 里 dirId=201 那条的 tid；拿不到数字 tid 时传 0 兜底。
        /// </summary>
        public async Task<List<Song>> GetLikedAsync(CancellationToken ct)
        {
            return await GetLikedInnerAsync(null, ct).ConfigureAwait(false);
        }

        private static bool QqIsDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
                if (s[i] < '0' || s[i] > '9') return false;
            return true;
        }

        private async Task<List<Song>> GetLikedInnerAsync(string likedTid, CancellationToken ct)
        {
            var list = new List<Song>();
            if (!PlaybackReady) return list;
            string disstid = QqIsDigits(likedTid) ? likedTid : "0";
            long begin = 0;
            for (int page = 0; page < 30; page++)
            {
                if (ct.IsCancellationRequested) break;
                string body = "{" + UserComm(24) + ",\"req_0\":{\"module\":\"music.srfDissInfo.DissInfo\"," +
                              "\"method\":\"CgiGetDiss\",\"param\":{\"disstid\":" + disstid +
                              ",\"dirid\":201,\"tag\":1,\"song_begin\":" + begin + ",\"song_num\":100,\"userinfo\":1}}}";
                string text;
                try { text = await MusicUAsync(body, 8000, 2, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Log.Warn("QQ 我喜欢第 " + page + " 页失败：" + ex.Message); break; }

                var j = J.Parse(text);
                long code = j.Long("req_0.code");
                var data = j.At("req_0.data");
                if (data.IsNull)
                {
                    Log.Warn("QQ 我喜欢返回空数据 req_0.code=" + code + " 顶层code=" + j.Long("code") + " disstid=" + disstid
                             + " 响应前 240：" + (string.IsNullOrEmpty(text) ? "(null)" : (text.Length > 240 ? text.Substring(0, 240) : text)));
                    break;
                }
                var items = data.At("songlist").ItemsList();
                if (items.Count == 0) break;
                int got = 0;
                foreach (var it in items)
                {
                    var s = ToSong(it);
                    if (s != null) { list.Add(s); got++; }
                }
                long total = data.Long("total_song_num");
                long hasmore = data.Long("hasmore");
                if (total > 0 && list.Count >= total) break;
                if (hasmore != 1 && items.Count < 100) break;
                begin += items.Count;
                if (items.Count < 100 && total <= 0 && hasmore != 1) break;
            }
            Log.Info("QQ 我喜欢 " + list.Count + " 首");
            return list;
        }

        public async Task<List<Song>> GetTracksAsync(Playlist pl, CancellationToken ct)
        {
            var list = new List<Song>();
            // 公开歌单不走登录门槛：未登录时 UserComm 用 uin=0 匿名查 CgiGetDiss 同样能拿到曲目；
            // 「我喜欢」虚拟歌单在 GetLikedInnerAsync 里自己检查 PlaybackReady。
            if (pl == null) return list;
            if (string.IsNullOrEmpty(pl.Id)) return list;

            List<Song> cached = HomeCache.LoadTracks(MVPlayerNative.Core.Src.QQ, pl.Id);
            if (cached != null && cached.Count > 0) return cached;

            if (pl.Meta == "liked")
            {
                list = await GetLikedInnerAsync(pl.Id, ct).ConfigureAwait(false);
                if (list.Count > 0) HomeCache.SaveTracks(MVPlayerNative.Core.Src.QQ, pl.Id, list);
                return list;
            }

            long begin = 0;
            for (int page = 0; page < 30; page++)
            {
                if (ct.IsCancellationRequested) break;
                string body = "{" + UserComm(24) + ",\"req_0\":{\"module\":\"music.srfDissInfo.DissInfo\"," +
                              "\"method\":\"CgiGetDiss\",\"param\":{\"disstid\":" + pl.Id +
                              ",\"dirid\":0,\"tag\":1,\"song_begin\":" + begin + ",\"song_num\":100,\"userinfo\":1}}}";
                string text;
                try { text = await MusicUAsync(body, 8000, 2, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Log.Warn("QQ 歌单曲目失败：" + ex.Message); break; }

                var j = J.Parse(text);
                long code = j.Long("req_0.code");
                var data = j.At("req_0.data");
                if (data.IsNull)
                {
                    if (page == 0)
                        Log.Warn("QQ 歌单曲目返回空数据 req_0.code=" + code + " 顶层code=" + j.Long("code") + " id=" + pl.Id);
                    break;
                }
                string title = data.Str("dirinfo.title");
                if (!string.IsNullOrEmpty(title)) pl.Name = title;

                var items = data.At("songlist").ItemsList();
                if (items.Count == 0) break;
                int got = 0;
                foreach (var it in items)
                {
                    var s = ToSong(it);
                    if (s != null) { list.Add(s); got++; }
                }
                long total = data.Long("total_song_num");
                long hasmore = data.Long("hasmore");
                if (total > 0 && list.Count >= total) break;
                if (items.Count < 100)
                {
                    if (hasmore != 1) break;
                    if (got == 0) break;
                }
                begin += items.Count;
            }
            if (list.Count > 0) HomeCache.SaveTracks(MVPlayerNative.Core.Src.QQ, pl.Id, list);
            return list;
        }

        // ------------------------------------------------------------ 账号

        public Account GetAccount() { return Acc; }

        /// <summary>用浏览器复制来的 Cookie 登录：只要能解析出 uin + qm_keyst 就算成功。</summary>
        // ---------------- 网页扫码登录 ----------------
        // QQ 音乐登录本质是 QQ 互联 OAuth：
        //   ① ptqrshow 出二维码（二进制 PNG，qrsig 在 Set-Cookie 里）
        //   ② ptqrlogin 轮询，ptqrtoken = hash33(qrsig)
        //   ③ 扫码成功后拿 OAuth code（graph.qq.com/oauth2.0/authorize，同一个 cookie 容器）
        //   ④ musicu.fcg 的 QQConnectLogin.LoginServer/QQLogin 用 code 换 musickey
        // 二维码内容 key 只在服务端生成、只存在于图片里，客户端没法自己重画，所以走 IQrPngProvider。
        private const string QqPtAppId = "716027609";
        private const string QqClientId = "100497308";
        private const string QqU1 = "https://graph.qq.com/oauth2.0/login_jump";
        private const string QqUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        private const string QqRef = "https://xui.ptlogin2.qq.com/";
        private static readonly Random QqRnd = new Random();
        private string _qrSig;

        private static long QqNowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        Task<string> IQrLoginProvider.CreateQrAsync(CancellationToken ct)
        {
            return Task.FromResult<string>(null);
        }

        async Task<byte[]> IQrPngProvider.CreateQrPngAsync(CancellationToken ct)
        {
            _qrSig = null;
            try
            {
                string u1 = Uri.EscapeDataString(QqU1);
                string url = "https://ssl.ptlogin2.qq.com/ptqrshow?appid=" + QqPtAppId +
                             "&e=2&l=M&s=3&d=72&v=4&t=" + QqRnd.NextDouble().ToString(System.Globalization.CultureInfo.InvariantCulture) +
                             "&daid=383&pt_3rd_aid=" + QqClientId + "&u1=" + u1;
                var hdr = new Dictionary<string, string>();
                hdr["Referer"] = QqRef;
                byte[] png = await _net.GetBytesWithCookiesAsync(url, QqRef, hdr).ConfigureAwait(false);
                if (png == null || png.Length < 100) { Log.Warn("QQ 取二维码失败：响应太短"); return null; }
                // Set-Cookie 里的 Domain 可能是不带点的 ssl.ptlogin2.qq.com，
                // 那样 CookieContainer 只认精确域名，拿 ptlogin2.qq.com 去取会落空。
                _qrSig = _net.GetCookieValue("ssl.ptlogin2.qq.com", "qrsig");
                if (string.IsNullOrEmpty(_qrSig)) _qrSig = _net.GetCookieValue("ptlogin2.qq.com", "qrsig");
                if (string.IsNullOrEmpty(_qrSig)) _qrSig = _net.GetCookieValue("qq.com", "qrsig");
                if (string.IsNullOrEmpty(_qrSig)) { Log.Warn("QQ 取二维码失败：没有拿到 qrsig"); return null; }
                Log.Info("QQ 二维码已生成 " + png.Length + " 字节 qrsig=" + _qrSig.Length + " 字符");
                return png;
            }
            catch (Exception ex) { Log.Warn("QQ 取二维码异常：" + ex.Message); return null; }
        }

        async Task<QrState> IQrLoginProvider.PollQrAsync(string session, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(_qrSig)) return QrState.Failed;
            try
            {
                string u1 = Uri.EscapeDataString(QqU1);
                string url = "https://ssl.ptlogin2.qq.com/ptqrlogin?u1=" + u1 +
                             "&ptqrtoken=" + Hash33(_qrSig) +
                             "&ptredirect=0&h=1&t=1&g=1&from_ui=1&ptlang=2052&action=0-0-" + QqNowMs() +
                             "&js_ver=20102616&js_type=1&login_sig=&pt_uistyle=40&aid=" + QqPtAppId +
                             "&daid=383&pt_3rd_aid=" + QqClientId + "&has_onekey=1";
                var hdr = new Dictionary<string, string>();
                hdr["Referer"] = QqRef;
                var st = await _net.GetWithStatusAsync(url, QqRef, hdr, ct).ConfigureAwait(false);
                string body = st.Body;
                if (st.Status != 200)
                {
                    _qq403Streak++;
                    Log.Warn("QQ 扫码轮询：HTTP " + st.Status + (st.Status == 403 ? "（风控拦截）" : "") +
                        (string.IsNullOrEmpty(body) ? "，空 body" : "，body=" + body.Substring(0, Math.Min(160, body.Length))) +
                        "，连续第 " + _qq403Streak + " 次");
                    // 连续 8 次（约 13 秒）都拿不到 200，说明扫码接口当前就是被风控：
                    // 返回 Failed 让宿主停止轮询并引导「粘贴 Cookie 登录」，别继续加压。
                    if (_qq403Streak >= 8)
                    {
                        Log.Warn("QQ 扫码轮询：连续 " + _qq403Streak + " 次被风控，停止轮询（请改用「粘贴 Cookie 登录」）");
                        return QrState.Failed;
                    }
                    return QrState.Waiting;
                }
                _qq403Streak = 0;
                if (string.IsNullOrEmpty(body)) { Log.Warn("QQ 扫码轮询：空响应（cookie 没接住？）"); return QrState.Waiting; }
                var m = System.Text.RegularExpressions.Regex.Match(body,
                    @"ptuiCB\('(\d+)','(\d+)','([^']*)','(\d+)','([^']*)',\s*'([^']*)'\)");
                if (!m.Success) { Log.Warn("QQ 扫码轮询：响应格式不认识 " + body.Substring(0, Math.Min(120, body.Length))); return QrState.Waiting; }
                string code = m.Groups[1].Value;
                string jump = m.Groups[3].Value;
                if (code == "66") return QrState.Waiting;
                if (code == "67") return QrState.Scanned;
                if (code == "65" || code == "53") return QrState.Expired;
                if (code == "0")
                {
                    bool ok = await FinishQqScanAsync(jump).ConfigureAwait(false);
                    return ok ? QrState.Success : QrState.Failed;
                }
                return QrState.Waiting;
            }
            catch (Exception ex)
            {
                Log.Warn("QQ 扫码轮询异常：" + ex.Message);
                return QrState.Waiting;
            }
        }

        /// <summary>扫码成功后：拿 OAuth code → 换 musickey → 拼成 y.qq.com 认的 cookie。</summary>
        private async Task<bool> FinishQqScanAsync(string jumpUrl)
        {
            // ① 走一遍 authorize 拿 code（同一个 cookie 容器里已经有 QQ 登录态了）
            string redirect = "https://y.qq.com/portal/wx_redirect.html?login_type=1&format=json";
            string auth = "https://graph.qq.com/oauth2.0/authorize?response_type=code&client_id=" + QqClientId +
                          "&redirect_uri=" + Uri.EscapeDataString(redirect) +
                          "&state=" + QqRnd.Next() + "&scope=get_user_info,get_app_friends";
            string code = null;
            try
            {
                string finalUrl = await _net.ResolveRedirectAsync(auth, "https://graph.qq.com/").ConfigureAwait(false);
                code = ExtractQuery(finalUrl, "code");
                if (string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(jumpUrl))
                {
                    // 兜底：直接跟一遍 ptuiCB 给的跳转 URL
                    string ju = await _net.ResolveRedirectAsync(jumpUrl, "https://graph.qq.com/").ConfigureAwait(false);
                    code = ExtractQuery(ju, "code");
                }
            }
            catch (Exception ex) { Log.Warn("QQ OAuth 取 code 异常：" + ex.Message); }

            if (string.IsNullOrEmpty(code))
            {
                Log.Warn("QQ OAuth 没拿到 code，可能是授权页需要额外确认");
                return false;
            }

            // ② code 换 musickey
            string bodyD = "{\"comm\":{\"g_tk\":5381,\"platform\":\"yqq\",\"ct\":24,\"cv\":0},"
                         + "\"req\":{\"module\":\"QQConnectLogin.LoginServer\",\"method\":\"QQLogin\","
                         + "\"param\":{\"code\":\"" + code + "\"}}}";
            string resp;
            try { resp = await _net.PostJsonAsync("https://u.y.qq.com/cgi-bin/musicu.fcg", bodyD, "https://y.qq.com/").ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("QQ 换 musickey 异常：" + ex.Message); return false; }

            var j = J.Parse(resp);
            long rc = j.Long("req.code");
            var d = j.At("req.data");
            string musicid = d.Str("musicid");
            if (string.IsNullOrEmpty(musicid)) musicid = d.Long("musicid").ToString();
            string musickey = d.Str("musickey");
            if (rc != 0 || string.IsNullOrEmpty(musickey) || string.IsNullOrEmpty(musicid))
            {
                Log.Warn("QQ 换 musickey 失败 req.code=" + rc);
                return false;
            }

            // ③ 拼 y.qq.com 认的 cookie
            string cookie = "uin=o" + musicid + "; qm_keyst=" + musickey + "; qqmusic_key=" + musickey +
                            "; qqmusic_uin=" + musicid + "; tmeLoginType=1";
            bool ok = await LoginByCookieAsync(cookie).ConfigureAwait(false);
            if (ok) Log.Info("QQ 扫码登录成功 musicid=" + musicid);
            return ok;
        }

        private static string ExtractQuery(string url, string key)
        {
            if (string.IsNullOrEmpty(url)) return null;
            int q = url.IndexOf('?');
            if (q < 0) return null;
            string query = url.Substring(q + 1);
            foreach (var part in query.Split('&'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                if (part.Substring(0, eq) == key) return Uri.UnescapeDataString(part.Substring(eq + 1));
            }
            return null;
        }

        async Task<bool> IQrLoginProvider.LoginByCookieAsync(string cookie, CancellationToken ct)
        {
            return await LoginByCookieAsync(cookie).ConfigureAwait(false);
        }

        int IQrLoginProvider.PollIntervalMs { get { return 1500; } }

        public async Task<bool> LoginByCookieAsync(string cookie)
        {
            if (string.IsNullOrWhiteSpace(cookie)) return false;
            cookie = cookie.Trim();
            if (!HasLogin(cookie))
            {
                Log.Warn("QQ cookie 缺少 uin 或 qm_keyst");
                return false;
            }
            try
            {
                _net.LoadCookies(cookie, "y.qq.com");
                _net.LoadCookies(cookie, "qq.com");
                _net.LoadCookies(cookie, "c.y.qq.com");
                lock (_cookieLock) { _loadedCookie = cookie; }
            }
            catch (Exception ex) { Log.Warn("QQ cookie 加载失败：" + ex.Message); }

            string uin = CookieVal(cookie, "uin", "qqmusic_uin", "p_uin", "wxuin");
            var sb = new StringBuilder();
            foreach (char c in uin) if (char.IsDigit(c)) sb.Append(c);

            var acc = _st.GetAccount(MVPlayerNative.Core.Src.QQ);
            acc.Source = MVPlayerNative.Core.Src.QQ;
            acc.Logged = true;
            acc.Uid = sb.ToString();
            acc.Cookie = cookie;
            acc.Name = "QQ " + acc.Uid;
            // QQ 音乐本身不返回头像，用 QQ 号取 qlogo 头像（免鉴权、稳定）
            acc.Avatar = string.IsNullOrEmpty(acc.Uid) ? "" : ("https://q.qlogo.cn/headimg_dl?dst_uin=" + acc.Uid + "&spec=100");
            acc.Note = "QQ音乐";
            _st.Save();

            // 顺手把昵称补上（拿不到就保持默认）
            await Task.Delay(1).ConfigureAwait(false);
            Log.Info("QQ 登录成功 uid=" + acc.Uid);
            return true;
        }
    }
}
