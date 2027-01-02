// 汽水音乐（qs）—— 车机开放平台免登录通道（搜索/播放/推荐），PC 通道补我的歌单。见 api-spec.md §6。
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public sealed class QishuiPlatform : IPlatform, IDailySource, IQrLoginProvider, IQrPngProvider, IQrWebLoginUrlProvider, IQrSmsVerifyProvider, MVPlayerNative.Platforms.ICookieVerifier, MVPlayerNative.Platforms.IPlaylistSearchProvider, MVPlayerNative.Platforms.ILogoutAware, MVPlayerNative.Platforms.IAccountRefresher
    {
        private const string OpenBase = "https://open.douyin.com/api/luna/v1/platform";
        private const string TokenUrl = "https://open.qishui.com/api/luna/v1/platform/client/token/get/";
        private const string PcBase = "https://api.qishui.com/luna/pc";
        private const string SeoUrl = "https://api.qishui.com/luna/h5/seo_track";
        private const string SeoBetaUrl = "https://beta-luna.douyin.com/luna/h5/seo_track";
        private const string DzRef = "https://www.douyin.com/";
        private const string QsRef = "https://www.qishui.com/";

        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly Random Rnd = new Random();
        private static readonly object RndLock = new object();

        // 开放平台接口（client_token / search / feed / mget）专用通道。
        // 宿主 NetSession 固定 6s 超时且 POST 超时不重试，而 search 单次响应 ~350 KB、feed 每页 ~670 KB，
        // 家用宽带上 1.3–1.8s 只是常态，稍一抖动就 6s 掐断 →「已取消一个任务」。
        // 这里独立 25s 超时 + 退避重试，不占用宿主的 6s 通道。
        private static readonly HttpClient OpenApiHttp = CreateOpenApiHttp();

        private readonly NetSession _open;
        private readonly NetSession _pc;
        private readonly NetSession _seo;
        private readonly Settings _st;
        private readonly string _deviceId;
        // 开放平台（抖音授权）通道：出码 / 轮询 / 凭据持久化都在这里
        private readonly QishuiOpenAuth _oa;
        private readonly SemaphoreSlim _tokenGate = new SemaphoreSlim(1, 1);   // client_token 单飞
        private readonly object _tokenLock = new object();
        private string _token;
        private DateTime _tokenAt = DateTime.MinValue;
        private string _loadedCookie;

        public QishuiPlatform(Settings st)
        {
            try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; } catch { }
            _st = st;
            _open = new NetSession("qishui-open", DzRef, "LunaOpenSDK/1.0.10");
            _pc = new NetSession("qishui-pc", QsRef, "LunaPC/3.0.0(290101097)");
            _seo = new NetSession("qishui-seo", QsRef, NetSession.DesktopUa);
            _deviceId = LoadDeviceId();
            _oa = new QishuiOpenAuth(_deviceId);
        }

        public string Src { get { return MVPlayerNative.Core.Src.Qishui; } }

        private Account Acc { get { return _st == null ? null : _st.GetAccount(MVPlayerNative.Core.Src.Qishui); } }
        private string RawCookie { get { var a = Acc; return a == null ? "" : (a.Cookie ?? ""); } }

        /// <summary>用户退出登录：清掉内存里的 Cookie / token 与缓存标记，避免刷新时又带着旧登录态。</summary>
        public void OnLoggedOut()
        {
            try { _oa.Clear(); } catch { }
            _loadedCookie = null;
            InvalidateToken(null);
            _pc.ClearCookies();
            _seo.ClearCookies();
            _open.ClearCookies();
        }

        private static int NextRand(int max)
        {
            lock (RndLock) return Rnd.Next(max);
        }

        // ------------------------------------------------------------ 设备号

        private static string LoadDeviceId()
        {
            try
            {
                string dir = Log.Dir;
                if (!string.IsNullOrEmpty(dir))
                {
                    string p = Path.Combine(dir, "qishui-device.txt");
                    if (File.Exists(p))
                    {
                        string s = File.ReadAllText(p).Trim();
                        if (s.Length >= 15 && s.Length <= 24) return s;
                    }
                    var sb = new StringBuilder(19);
                    sb.Append((char)('1' + NextRand(8)));
                    for (int i = 0; i < 18; i++) sb.Append((char)('0' + NextRand(10)));
                    string id = sb.ToString();
                    File.WriteAllText(p, id, new UTF8Encoding(false));
                    return id;
                }
            }
            catch { }
            return "1234567890123456789";
        }

        private string Common()
        {
            var sb = new StringBuilder();
            AddQ(sb, "aid", "765213");
            AddQ(sb, "app_id", "765213");
            AddQ(sb, "app_name", "byte_autoservice_lite");
            AddQ(sb, "version_code", "100010");
            AddQ(sb, "version_name", "1.0.10");
            AddQ(sb, "channel", "bydSong");
            AddQ(sb, "sdk_aid", "753999");
            AddQ(sb, "caller_name", "luna_open_sdk");
            AddQ(sb, "sdk_version_code", "100000100");
            AddQ(sb, "sdk_version_name", "0.0.1");
            AddQ(sb, "sdk_channel", "Test");
            AddQ(sb, "vehicle_type", "BYD");
            AddQ(sb, "device_brand", "BYD");
            AddQ(sb, "device_type", "BYD");
            AddQ(sb, "device_platform", "android");
            AddQ(sb, "resolution", "1920x1080");
            AddQ(sb, "os_version", "13");
            AddQ(sb, "ac", "wifi");
            AddQ(sb, "device_id", _deviceId);
            AddQ(sb, "did", _deviceId);
            AddQ(sb, "iid", _deviceId);
            AddQ(sb, "vehicle_id", "qishui-" + _deviceId);
            AddQ(sb, "_timestamp", ((long)(DateTime.UtcNow - Epoch).TotalSeconds).ToString());
            AddQ(sb, "_nonce", NextRand(65536).ToString());
            return sb.ToString();
        }

        private static void AddQ(StringBuilder sb, string k, string v)
        {
            if (sb.Length > 0) sb.Append('&');
            sb.Append(k).Append('=').Append(Uri.EscapeDataString(v ?? ""));
        }

        // ------------------------------------------------------------ 车机通道（开放平台接口走插件自带的超时/重试通道）

        private sealed class OpenResp
        {
            public int Status;
            public string Body = "";
            public string Error;
        }

        private static HttpClient CreateOpenApiHttp()
        {
            HttpClientHandler h = new HttpClientHandler();
            h.UseCookies = false;
            h.AllowAutoRedirect = true;
            h.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            h.MaxConnectionsPerServer = 16;
            HttpClient c = new HttpClient(h);
            c.Timeout = TimeSpan.FromSeconds(25);
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "LunaOpenSDK/1.0.10");
            c.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            return c;
        }

        private static string TrimUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            int q = url.IndexOf('?');
            return q > 0 ? url.Substring(0, q) : url;
        }

        private static async Task<OpenResp> OpenSendOnceAsync(HttpMethod method, string url, string body, string token, CancellationToken ct)
        {
            OpenResp r = new OpenResp();
            try
            {
                using (HttpRequestMessage req = new HttpRequestMessage(method, url))
                {
                    req.Headers.TryAddWithoutValidation("Referer", DzRef);
                    if (!string.IsNullOrEmpty(token)) req.Headers.TryAddWithoutValidation("access-token", token);
                    if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await OpenApiHttp.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                    {
                        r.Status = (int)resp.StatusCode;
                        r.Body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex)
            {
                r.Status = 0;
                r.Error = ex.Message;
            }
            return r;
        }

        /// <summary>开放平台请求：无响应/超时/5xx/429 退避重试（最多 3 次）；4xx 与业务错误直接返回。</summary>
        private static async Task<OpenResp> OpenSendAsync(HttpMethod method, string url, string body, string token, CancellationToken ct)
        {
            OpenResp last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0)
                {
                    try { await Task.Delay(350 * attempt + NextRand(200), ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
                if (ct.IsCancellationRequested) break;
                last = await OpenSendOnceAsync(method, url, body, token, ct).ConfigureAwait(false);
                bool transient = last.Status == 0 || last.Status >= 500 || last.Status == 429;
                if (!transient) break;
                Log.Warn("汽水开放平台请求失败，重试（第 " + (attempt + 1) + " 次）" + method + " " + TrimUrl(url) +
                         " :: http=" + last.Status + " " + (last.Error ?? ""));
            }
            return last ?? new OpenResp();
        }

        private string PeekToken()
        {
            lock (_tokenLock)
            {
                if (!string.IsNullOrEmpty(_token) && (DateTime.UtcNow - _tokenAt).TotalMinutes < 25) return _token;
                return null;
            }
        }

        /// <summary>作废 client_token；used 非空时只在当前 token 仍是它时才清（别把别的线程刚换好的新 token 清掉）。</summary>
        private void InvalidateToken(string used)
        {
            lock (_tokenLock)
            {
                if (used == null || _token == used) { _token = null; _tokenAt = DateTime.MinValue; }
            }
        }

        private async Task<string> TokenAsync(CancellationToken ct)
        {
            string cached = PeekToken();
            if (cached != null) return cached;
            // 单飞：首页并行拉 3 页日推时，3 个线程同时发现没有 token，只让一个去换
            await _tokenGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                cached = PeekToken();
                if (cached != null) return cached;
                string url = TokenUrl + "?" + Common() + "&trigger_type=cold_start";
                OpenResp r = await OpenSendAsync(HttpMethod.Get, url, null, null, ct).ConfigureAwait(false);
                if (r.Status != 200 || string.IsNullOrEmpty(r.Body))
                    throw new Exception("汽水 token 请求失败：http=" + r.Status + " " + (r.Error ?? "空响应"));
                var j = J.Parse(r.Body);
                string t = j.Str("body.client_token");
                if (string.IsNullOrEmpty(t)) t = j.Str("client_token");
                if (string.IsNullOrEmpty(t)) throw new Exception("汽水 client_token 为空");
                lock (_tokenLock) { _token = t; _tokenAt = DateTime.UtcNow; }
                return t;
            }
            finally { _tokenGate.Release(); }
        }

        private string _lastResp;   // 最近一次响应原文（诊断用，不对外）

        private async Task<J> CallAsync(string endpoint, string bodyJson, CancellationToken ct, bool retry)
        {
            string token = await TokenAsync(ct).ConfigureAwait(false);
            string url = OpenBase + endpoint + "?" + Common();
            OpenResp r = await OpenSendAsync(HttpMethod.Post, url, bodyJson, token, ct).ConfigureAwait(false);
            if (r.Status != 200 || string.IsNullOrEmpty(r.Body))
                throw new Exception("汽水接口 " + endpoint + " 无响应（http=" + r.Status + " " + (r.Error ?? "空响应") + "）");
            string text = r.Body;
            _lastResp = text;
            var j = J.Parse(text);
            if (j.IsNull)
                throw new Exception("汽水接口 " + endpoint + " 返回非 JSON（" + text.Length + " 字节）：" + Trunc(text, 120));
            long code = j.Long("err_no");
            if (code == 0) code = j.At("data.error_code").IsNull ? 0 : j.Long("data.error_code");
            if ((code == 28001008 || code == 28001003) && retry)
            {
                // client_token 过期：只作废「本次用的那个」，换新的再试一次
                InvalidateToken(token);
                Log.Warn("汽水接口 " + endpoint + " 返回 err_no=" + code + "（client_token 失效），换新 token 重试");
                return await CallAsync(endpoint, bodyJson, ct, false).ConfigureAwait(false);
            }
            if (code != 0)
                throw new Exception("汽水接口 " + endpoint + " 返回 err_no=" + code + " " + j.Str("err_msg") + "（" + text.Length + "B）");
            return j.At("data");
        }

        // ------------------------------------------------------------ 搜索

        public async Task<List<Song>> SearchAsync(string keyword, int limit, CancellationToken ct)
        {
            var list = new List<Song>();
            if (string.IsNullOrEmpty(keyword)) return list;
            if (limit <= 0) limit = 30;

            string body = "{\"q\":" + Q(keyword) + ",\"cursor\":0,\"search_id\":\"\",\"from_search_id\":\"\"," +
                          "\"search_method\":\"input\",\"search_type\":\"track\",\"search_scene\":\"normal\"," +
                          "\"scene_name\":\"search\",\"ab_param\":\"\",\"last_viewed_media\":{},\"common_params\":{}}";
            J data;
            try { data = await CallAsync("/search/", body, ct, true).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("汽水搜索失败：" + ex.Message); return list; }

            foreach (var g in data.At("result_groups").Items)
            {
                if (g.Str("id") != "tracks") continue;
                foreach (var row in g.At("data").Items)
                {
                    var tr = row.At("entity.track");
                    if (tr.IsNull) tr = row.At("track_entity");
                    if (tr.IsNull) tr = row.At("entity.track_entity");
                    var s = ToSong(tr);
                    if (s != null) list.Add(s);
                    if (list.Count >= limit) return list;
                }
            }
            return list;
        }

        /// <summary>歌单搜索：同一个 /search/ 接口，search_type=playlist，结果组 id=playlists。</summary>
        public async Task<List<Playlist>> SearchPlaylistsAsync(string keyword, int limit, CancellationToken ct)
        {
            var list = new List<Playlist>();
            if (string.IsNullOrEmpty(keyword)) return list;
            if (limit <= 0) limit = 12;

            string body = "{\"q\":" + Q(keyword) + ",\"cursor\":0,\"search_id\":\"\",\"from_search_id\":\"\"," +
                          "\"search_method\":\"input\",\"search_type\":\"playlist\",\"search_scene\":\"normal\"," +
                          "\"scene_name\":\"search\",\"ab_param\":\"\",\"last_viewed_media\":{},\"common_params\":{}}";
            J data;
            try { data = await CallAsync("/search/", body, ct, true).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("汽水歌单搜索失败：" + ex.Message); return list; }

            foreach (var g in data.At("result_groups").Items)
            {
                if (g.Str("id") != "playlists") continue;
                foreach (var row in g.At("data").Items)
                {
                    J plj = row.At("entity.playlist");
                    if (plj.IsNull) plj = row.At("playlist");
                    if (plj.IsNull) continue;
                    J b = plj.At("base_info");
                    if (b.IsNull) b = plj;
                    var pl = new Playlist();
                    pl.Source = MVPlayerNative.Core.Src.Qishui;
                    pl.Id = b.Str("id");
                    if (string.IsNullOrEmpty(pl.Id)) continue;
                    pl.Name = b.Str("title");
                    if (string.IsNullOrEmpty(pl.Name)) pl.Name = b.Str("public_title");
                    if (string.IsNullOrEmpty(pl.Name)) continue;
                    pl.PicUrl = CoverOf(plj.At("display_info"));
                    if (string.IsNullOrEmpty(pl.PicUrl)) pl.PicUrl = PcCover(plj.At("display_info.url_cover"));
                    pl.TrackCount = (int)plj.Long("resource_cnt.track_cnt");
                    if (pl.TrackCount <= 0) pl.TrackCount = (int)plj.Long("resource_cnt.media_count");
                    pl.Creator = plj.Str("owner.nickname");
                    pl.Kind = "search";
                    list.Add(pl);
                    if (list.Count >= limit) break;
                }
            }
            Log.Info("[qs] 歌单搜索 playlists=" + list.Count);
            return list;
        }

        private static string Q(string s)
        {
            return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        // ------------------------------------------------------------ 每日推荐（车机 feed）

        /// <summary>拉一页车机 feed（30 条）。失败记日志并返回 null，由调用方决定补页/是否写缓存。</summary>
        private async Task<J> FeedPageAsync(int page, CancellationToken ct)
        {
            string body = "{\"is_first_request\":" + (page == 0 ? "true" : "false") +
                          ",\"count\":30,\"cursor\":" + (page * 30) + ",\"common_params\":{}}";
            try { return await CallAsync("/feed/song-tab/", body, ct, true).ConfigureAwait(false); }
            catch (Exception ex)
            {
                Log.Warn("汽水每日推荐第 " + (page + 1) + " 页失败：" + ex.Message);
                return null;
            }
        }

        private static void AppendFeedPage(J data, List<Song> list, HashSet<string> seen)
        {
            if (data == null || data.IsNull) return;
            foreach (var item in data.At("items").Items)
            {
                if (item == null) continue;
                var tr = item.At("entity.media.track_entity");
                if (tr.IsNull) tr = item.At("entity.track");
                if (tr.IsNull) tr = item.At("track_entity");
                var s = ToSong(tr);
                if (s == null) continue;
                if (!seen.Add(s.Id)) continue;
                list.Add(s);
                if (list.Count >= 60) break;
            }
        }

        /// <summary>
        /// 车机通道的「推荐」信息流，免登录即可用。
        /// 实测：body 必须带 "is_first_request":true（写 1 会返回 28001007 data_type: 33）。
        /// </summary>
        public async Task<List<Song>> GetDailySongsAsync(CancellationToken ct)
        {
            var list = new List<Song>();
            List<Song> cachedDaily = HomeCache.LoadDaily(MVPlayerNative.Core.Src.Qishui);
            if (cachedDaily != null && cachedDaily.Count > 0) return cachedDaily;
            var seen = new HashSet<string>();
            // 实测：count=30 整齐返回 30 条（count=60 反而只剩 6 条），所以每轮只要 30 条、按 cursor 偏移翻页。
            // 先并行拉前两页（两页 60 条就够用）；只有前两页凑不满 60 条才补第 3 页——
            // 少发一页 = 少 ~670 KB 长响应，首屏更快、也少一个最容易超时的点。
            J[] pages = new J[3];
            Task t0 = Task.Run(async delegate { pages[0] = await FeedPageAsync(0, ct).ConfigureAwait(false); });
            Task t1 = Task.Run(async delegate { pages[1] = await FeedPageAsync(1, ct).ConfigureAwait(false); });
            try { await Task.WhenAll(t0, t1).ConfigureAwait(false); } catch { }
            AppendFeedPage(pages[0], list, seen);
            AppendFeedPage(pages[1], list, seen);

            int failed = (pages[0] == null ? 1 : 0) + (pages[1] == null ? 1 : 0);
            bool hasMore = true;
            if (pages[1] != null) hasMore = pages[1].Bool("has_more");
            else if (pages[0] != null) hasMore = pages[0].Bool("has_more");
            if (list.Count < 60 && hasMore)
            {
                pages[2] = await FeedPageAsync(2, ct).ConfigureAwait(false);
                if (pages[2] == null) failed++;
                AppendFeedPage(pages[2], list, seen);
            }
            Log.Info("汽水每日推荐 " + list.Count + " 首" + (failed > 0 ? "（" + failed + " 页失败）" : ""));
            // 整轮都成功才写缓存：缺页的列表一旦写进 20 分钟缓存，用户这段时间一直看着残缺日推。
            if (list.Count > 0 && failed == 0) HomeCache.SaveDaily(MVPlayerNative.Core.Src.Qishui, list);
            return list;
        }

        private static Song ToSong(J track)
        {
            if (track.IsNull) return null;
            var baseInfo = track.At("base_info");
            if (baseInfo.IsNull) baseInfo = track;
            string id = baseInfo.Str("id");
            if (string.IsNullOrEmpty(id)) return null;

            var s = new Song();
            s.Source = MVPlayerNative.Core.Src.Qishui;
            s.Id = id;
            s.Name = baseInfo.Str("name");
            s.Artists = track.StrList("related_info.artist_links", "name");
            if (s.Artists.Count == 0) s.Artists = track.StrList("artist_links", "name");
            s.Album = track.Str("related_info.album_link.name");
            s.AlbumId = track.Str("related_info.album_link.id");
            s.PicUrl = CoverOf(track.At("display_info"));
            s.DurationMs = (int)baseInfo.Long("duration_ms");
            s.Fee = 0;
            if (!track.At("commerce_info.playable_condition").IsNull &&
                track.Str("commerce_info.playable_condition") != "1 == 1") s.Fee = 1;
            if (track.Bool("label_info.only_vip_playable")) s.Fee = 1;
            s.MediaMid = "";
            return s;
        }

        private static string CoverOf(J display)
        {
            if (display.IsNull) return "";
            string[] keys = { "cover_url", "url_cover", "cover" };
            foreach (var k in keys)
            {
                var c = display.At(k);
                if (c.IsNull) continue;
                string u = BuildCover(c);
                if (!string.IsNullOrEmpty(u)) return u;
            }
            return BuildCover(display);
        }

        private static string BuildCover(J c)
        {
            var urls = c.At("urls");
            string host = urls.Count > 0 ? FirstStr(urls) : c.Str("url");
            string uri = c.Str("uri");
            string tpl = c.Str("template_prefix");
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(uri)) return "";
            if (string.IsNullOrEmpty(tpl)) return host + uri;
            // GDI+ 不认 webp，抖音图床支持直接换后缀转格式
            return host + uri + "~" + tpl + "-image.jpeg";
        }

        private static string FirstStr(J arr)
        {
            foreach (var it in arr.Items) { var v = it.Str(); if (!string.IsNullOrEmpty(v)) return v; }
            return "";
        }

        // ------------------------------------------------------------ 播放

        public async Task<bool> ResolvePlayUrlAsync(Song song, CancellationToken ct)
        {
            if (song == null || string.IsNullOrEmpty(song.Id)) return false;
            if (!string.IsNullOrEmpty(song.StreamUrl)) return true;
            EnsureCookie();

            DateTime started = DateTime.UtcNow;

            // 1) Web seo_track（当前可用主通道）：免费曲返回完整未加密 AAC，仅会员曲返回试听片段。
            // 原车机 /media/mget/ 现在只回 track_entity、不再带 player_info，所以必须优先走这里。
            try
            {
                J seo = await FetchSeoTrackAsync(song.Id, ct).ConfigureAwait(false);
                if (seo != null && !seo.IsNull)
                {
                    var tp = seo.At("track_player");
                    if (!tp.IsNull)
                    {
                        var vm = ParseVideoModel(tp.At("video_model"));
                        double vidDur;
                        VideoPick pick = BestVideo(vm, song.WantedLevel, out vidDur);
                        string url = pick.Url;
                        if (!string.IsNullOrEmpty(url))
                        {
                            var track = seo.At("seo_track.track");
                            bool preview = IsPreviewTrack(track, vidDur);
                            string quality = preview ? "试听" : pick.Quality;
                            ApplyPlayUrl(song, url, QsRef, quality, preview);
                            Log.Info("汽水取地址成功（seo_track" + (preview ? " 试听" : " 完整") +
                                     "）：" + song.Name + " · " + quality +
                                     (pick.Encrypted ? "（encrypted）" : ""));
                            return true;
                        }
                        Log.Warn("汽水 seo_track 未返回可用明文音源：" + song.Name);
                    }
                    else Log.Warn("汽水 seo_track 响应缺 track_player（status=" + seo.Str("status_info.status_code") + "）");
                }
            }
            catch (Exception ex) { Log.Warn("汽水 seo_track 取地址失败：" + ex.Message); }

            if (ct.IsCancellationRequested) return false;
            if ((DateTime.UtcNow - started).TotalMilliseconds > 3800)
            {
                Log.Warn("汽水 seo_track 超时，跳过车机兜底：" + song.Name);
                return false;
            }

            // 2) 旧车机 open mget 兜底（兼容仍下发 player_info 的账号/曲目）。
            return await ResolvePlayUrlByMgetAsync(song, ct).ConfigureAwait(false);
        }

        private async Task<J> FetchSeoTrackAsync(string trackId, CancellationToken ct)
        {
            string id = Uri.EscapeDataString(trackId);
            string[] urls =
            {
                SeoUrl + "?track_id=" + id + "&device_platform=web&aid=386088",
                SeoBetaUrl + "?track_id=" + id + "&device_platform=web"
            };
            // 主备两路并发赛跑，谁先给出可用结果用谁：
            // 实测主站平均 0.6s 但偶发 3–5s 的长尾，串行等主站会把首源预算（宿主 4s）直接耗光；
            // 并发后长尾交给另一路兜住，最坏耗时 ≈ 单路 1.9s（原来是 1.8 + 1.4 = 3.2s）。
            // 注：race 故意不 Dispose——落败那一路的 GetAsync 还挂在它的 token 上，
            // 提前 Dispose 会让后台续延里注册令牌抛 ObjectDisposedException；Cancel 后由 GC 回收即可。
            CancellationTokenSource race = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                Task<J> a = SeoFromAsync(urls[0], "api", race.Token);
                Task<J> b = SeoFromAsync(urls[1], "beta", race.Token);
                Task<J> first = await Task.WhenAny(a, b).ConfigureAwait(false);
                J j = await first.ConfigureAwait(false);
                if (j != null)
                {
                    try { race.Cancel(); } catch { }
                    return j;
                }
                Task<J> second = first == a ? b : a;
                j = await second.ConfigureAwait(false);
                if (j != null) { try { race.Cancel(); } catch { } }
                return j;
            }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested) Log.Warn("汽水 seo_track 请求失败：" + ex.Message);
                return null;
            }
        }

        private async Task<J> SeoFromAsync(string url, string name, CancellationToken ct)
        {
            try
            {
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(1900);
                    string text = await _seo.GetAsync(url, QsRef, null, cts.Token).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(text))
                    {
                        Log.Warn("汽水 seo_track 空响应（" + name + "）");
                        return null;
                    }
                    J j = J.Parse(text);
                    if (!j.At("track_player").IsNull || !j.At("seo_track.track").IsNull) return j;
                    Log.Warn("汽水 seo_track 返回异常（" + name + "）：" + Trunc(text, 200));
                    return null;
                }
            }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested) Log.Warn("汽水 seo_track 请求失败（" + name + "）：" + ex.Message);
                return null;
            }
        }

        private static J ParseVideoModel(J vm)
        {
            if (vm == null || vm.IsNull) return null;
            if (vm.Raw is string)
            {
                string raw = ((string)vm.Raw).Trim();
                if (raw.Length == 0) return null;
                try { return J.Parse(raw); } catch { return null; }
            }
            return vm;
        }

        private static bool IsEncryptedVideo(J v)
        {
            var enc = v.At("encrypt_info");
            if (!enc.IsNull)
            {
                if (enc.Bool("encrypt")) return true;
                if (!string.IsNullOrEmpty(enc.Str("spade_a"))) return true;
            }
            if (!string.IsNullOrEmpty(v.Str("PlayAuth"))) return true;
            if (v.Long("Encrypt") != 0) return true;
            return false;
        }

        private static int VideoQualityRank(string quality)
        {
            switch ((quality ?? "").Trim().ToLowerInvariant())
            {
                case "hi_res":
                case "hi-res":
                case "hires": return 6;
                case "lossless": return 5;
                case "highest": return 4;
                case "higher": return 3;
                case "medium": return 2;
                case "low": return 1;
                default: return 0;
            }
        }

        private static string VideoQualityLabel(J meta)
        {
            string q = (meta.Str("quality") ?? "").Trim().ToLowerInvariant();
            string qName;
            switch (q)
            {
                case "hi_res":
                case "hi-res":
                case "hires": qName = "Hi-Res"; break;
                case "lossless": qName = "无损"; break;
                case "highest": qName = "极高"; break;
                case "higher": qName = "较高"; break;
                case "medium": qName = "标准"; break;
                case "low": qName = "低"; break;
                default: qName = q.Length > 0 ? q : "未知音质"; break;
            }
            string codec = (meta.Str("codec_type") ?? "").Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(codec)) codec = (meta.Str("vtype") ?? "").Trim().ToUpperInvariant();
            double br = meta.Dbl("real_bitrate");
            if (br <= 0) br = meta.Dbl("bitrate");
            string label = qName;
            if (!string.IsNullOrEmpty(codec)) label += " " + codec;
            if (br > 0) label += " " + (int)Math.Round(br / 1000.0) + "k";
            return label;
        }

        private sealed class VideoPick
        {
            public string Url = "";
            public string Quality = "";
            public bool Encrypted;
        }

        private static VideoPick BestVideo(J vm, string wantedLevel, out double durationSec)
        {
            durationSec = 0;
            var pick = new VideoPick();
            if (vm == null || vm.IsNull) return pick;
            durationSec = vm.Dbl("video_duration");
            double bestScore = -1;
            bool wantStandard = wantedLevel == "standard";
            bool wantHigher = wantedLevel == "higher";
            foreach (var v in vm.At("video_list").Items)
            {
                // 文档实测：encrypt=true 的 main_url 仍然可直接播放，不再跳过加密档；
                // 只有 GET 真返回 403 时才应回退，这里保留未加密档作为同档优先项。
                string u = v.Str("main_url");
                if (string.IsNullOrEmpty(u)) u = v.Str("backup_url");
                if (string.IsNullOrEmpty(u)) continue;
                var meta = v.At("video_meta");
                string q = (meta.Str("quality") ?? "").Trim().ToLowerInvariant();
                double br = meta.Dbl("real_bitrate");
                if (br <= 0) br = meta.Dbl("bitrate");
                bool enc = IsEncryptedVideo(v);

                double score;
                if (wantStandard)
                {
                    int pref = q == "medium" ? 6
                        : q == "low" ? 5
                        : q == "higher" ? 4
                        : q == "highest" ? 3
                        : q == "lossless" ? 2
                        : q == "hi_res" || q == "hi-res" || q == "hires" ? 1 : 0;
                    score = pref * 1000000000.0 + br;
                }
                else if (wantHigher)
                {
                    // 「较高」优先最高码率 AAC，不把无损大文件排在前面；无损只在 AAC 档都没有时兜底。
                    int pref = q == "highest" ? 6
                        : q == "higher" ? 5
                        : q == "medium" ? 4
                        : q == "lossless" ? 3
                        : q == "hi_res" || q == "hi-res" || q == "hires" ? 2
                        : q == "low" ? 1 : 0;
                    score = pref * 1000000000.0 + br;
                }
                else
                {
                    // auto / lossless：无条件先拿最高档（Hi-Res → 无损 → 极高…）。
                    // 汽水无损是 FLAC-in-MP4，若宿主解码失败，MainForm 会自动降档重取较高 AAC。
                    score = VideoQualityRank(q) * 1000000000.0 + br;
                }
                if (!enc) score += 1;   // 同档同码率优先未加密，少一层 403 风险
                if (score > bestScore)
                {
                    bestScore = score;
                    pick.Url = u;
                    pick.Quality = VideoQualityLabel(meta);
                    pick.Encrypted = enc;
                }
            }
            return pick;
        }

        private static bool IsPreviewTrack(J track, double vidDurSec)
        {
            if (track == null || track.IsNull) return false;
            var pv = track.At("preview");
            if (!pv.IsNull && pv.Long("duration") > 0) return true;
            long trackMs = track.Long("duration");
            if (trackMs > 5000 && vidDurSec > 0 && vidDurSec < (trackMs / 1000.0) * 0.85 - 0.5) return true;
            return false;
        }

        private static void ApplyPlayUrl(Song song, string url, string referer, string quality, bool preview)
        {
            song.StreamUrl = url;
            song.Referer = referer;
            song.Cookie = "";
            song.Quality = quality;
            if (preview) song.Fee = 1;
        }

        private async Task<bool> ResolvePlayUrlByMgetAsync(Song song, CancellationToken ct)
        {
            string body = "{\"media_list\":[{\"id\":" + Q(song.Id) + ",\"type\":\"track\"}]," +
                          "\"card_context\":{},\"common_params\":{}}";
            J data;
            try { data = await CallAsync("/media/mget/", body, ct, true).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("汽水取地址失败（mget 兜底）：" + ex.Message); return false; }

            J track = null;
            foreach (var m in data.At("media_list").Items)
            {
                var t = m.At("track");
                if (t.IsNull) t = m.At("track_entity");
                if (t.IsNull) t = m.At("media.track_entity");
                if (t.IsNull) t = m;
                if (!t.IsNull) { track = t; break; }
            }
            string logged = (Acc != null && Acc.Logged && !string.IsNullOrEmpty(Acc.Uid)) ? "已登录" : "未登录";
            if (track == null) { Log.Warn("汽水没有返回播放信息（" + logged + "，media_list 无 track）响应前 300：" + Trunc(_lastResp, 300)); return false; }

            var pi = track.At("player_info");
            if (pi.IsNull) { Log.Warn("汽水没有返回播放信息（" + logged + "，seo 与 mget 均无 player_info）响应前 300：" + Trunc(_lastResp, 300)); return false; }

            string[] variants = { "full", "preview" };
            foreach (var v in variants)
            {
                var vmi = pi.At(v + ".video_model_info");
                if (vmi.IsNull) continue;

                double dummy;
                VideoPick pick = BestVideo(ParseVideoModel(vmi.At("video_model")), song.WantedLevel, out dummy);
                string url = pick.Url;
                if (!string.IsNullOrEmpty(url))
                {
                    bool preview = v == "preview";
                    string quality = preview ? "试听" : pick.Quality;
                    ApplyPlayUrl(song, url, DzRef, quality, preview);
                    song.Cookie = RawCookie;
                    return true;
                }
            }
            Log.Warn("汽水没有返回可用音源（video_list 为空或全部无 main_url）");
            return false;
        }

        // ------------------------------------------------------------ 歌词（内嵌在曲目里）

        // 汽水没有独立歌词接口，歌词内嵌在 /media/mget 返回的 track.display_info.lyric_info 里，
        // 格式是 krc 逐字（[行起始ms,行时长ms]<偏移,时长,0>字...），这里转成标准 LRC。
        public async Task<string> GetLyricAsync(Song song, CancellationToken ct)
        {
            if (song == null || string.IsNullOrEmpty(song.Id)) return null;
            // 先走 seo_track（当前稳定通道，歌词和播放信息同一份响应）
            try
            {
                J seo = await FetchSeoTrackAsync(song.Id, ct).ConfigureAwait(false);
                if (seo != null && !seo.IsNull)
                {
                    string krc = seo.Str("lyric.content");
                    if (!string.IsNullOrEmpty(krc))
                    {
                        string type = seo.Str("lyric.type").ToLowerInvariant();
                        if (type == "lrc" || type == "text") return krc;
                        string lrc = KrcToLrc(krc);
                        if (!string.IsNullOrEmpty(lrc)) return lrc;
                    }
                }
            }
            catch (Exception ex) { Log.Warn("汽水 seo_track 歌词失败：" + ex.Message); }
            if (ct.IsCancellationRequested) return null;
            // 兜底：旧车机 mget 的 display_info.lyric_info
            try
            {
                string body = "{\"media_list\":[{\"id\":" + Q(song.Id) + ",\"type\":\"track\"}]," +
                              "\"card_context\":{},\"common_params\":{}}";
                var data = await CallAsync("/media/mget/", body, ct, true).ConfigureAwait(false);
                J track = null;
                foreach (var m in data.At("media_list").Items)
                {
                    var t = m.At("track");
                    if (t.IsNull) t = m.At("track_entity");
                    if (t.IsNull) t = m.At("media.track_entity");
                    if (t.IsNull) t = m;
                    if (!t.IsNull) { track = t; break; }
                }
                if (track == null) return null;

                string krc = track.Str("display_info.lyric_info.lyric_entity.content");
                if (string.IsNullOrEmpty(krc)) return null;
                return KrcToLrc(krc);
            }
            catch (Exception ex) { Log.Warn("汽水歌词失败：" + ex.Message); return null; }
        }

        private static readonly System.Text.RegularExpressions.Regex KrcLineRx =
            new System.Text.RegularExpressions.Regex(@"^\[(\d+),(\d+)\](.*)$",
                System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex KrcWordRx =
            new System.Text.RegularExpressions.Regex(@"<\d+,\d+,\d+>",
                System.Text.RegularExpressions.RegexOptions.Compiled);

        private static string KrcToLrc(string krc)
        {
            var sb = new System.Text.StringBuilder();
            string[] lines = krc.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var m = KrcLineRx.Match(lines[i]);
                if (!m.Success) continue;
                long ms;
                if (!long.TryParse(m.Groups[1].Value, out ms)) continue;
                string text = KrcWordRx.Replace(m.Groups[3].Value, "").Trim();
                if (text.Length == 0) continue;
                int min = (int)(ms / 60000);
                int sec = (int)((ms / 1000) % 60);
                int cs = (int)((ms % 1000) / 10);
                sb.Append('[').Append(min.ToString("00")).Append(':')
                  .Append(sec.ToString("00")).Append('.')
                  .Append(cs.ToString("00")).Append(']').Append(text).Append("\r\n");
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------ 扫码登录（passport，纯 HTTP）
        // 实测：/passport/web/get_qrcode/ 与 /check_qrconnect/ 都不校验 a_bogus，
        // 之前 4031「当前版本过低」是缺 passport_jssdk_* 这组参数，不是缺签名。

        private string PassportCommon()
        {
            var sb = new StringBuilder();
            sb.Append("passport_jssdk_version=2.4.13&");
            sb.Append("passport_jssdk_type=normal&");
            sb.Append("is_from_ttaccountsdk=1&");
            sb.Append("aid=386088&");
            sb.Append("language=zh&");
            sb.Append("account_sdk_source=web&");
            sb.Append("p_js_v=2.4.13&");
            sb.Append("p_js_t=pro&");
            sb.Append("p_zt=3.3.5&");
            sb.Append("p_ver=1.0.29&");
            sb.Append("device_platform=PC&");
            sb.Append("version_code=3.5.2");
            // 不要带 device_id / install_id / msToken / biz_trace_id / is_from_iesaccountsaas / p_bd。
            // 实测手动请求只带上面这几项时 get_qrcode 和 check_qrconnect 都返回 error_code=0；
            // 一旦带上伪造的 msToken（116 字符随机串）和设备号，服务端直接回 error_code=7
            // 「访问太频繁」，扫码那一刻永远拿不到状态。风控认的就是这些假指纹。
            return sb.ToString();
        }

        /// <summary>取扫码 token；失败返回 null。</summary>
        // ---------------- IQrLoginProvider ----------------

        // 服务端给的扫码中间页。它是“身份验证”页，适合在真实浏览器里打开并由官方 JS 轮询；
        // 应用内本地二维码则使用 Electron 版实测的 PC 深链，避免把身份验证码当成登录码。
        private string _qrIndexUrl;
        private string _lastToken;

        // ---------------- 签名页登录（bdms.js 现场签名；见 QishuiSignedPage.cs） ----------------
        private QishuiSignedPage _qsSigned;
        private string _qsIsFrontier = "false";
        private long _qsExpireAt;
        private long _qsCooldownUntil;
        private int _qsSignedErrStreak;
        private int _qsSignedBusyStreak;
        private int _qsSignedPollN;
        private bool _qsSignedScanned;
        private bool _qsRedirected;
        private string _qsSignedLast = "";

        // ---- 2046 二次验证（扫码确认后的短信验证码 / MFA） ----
        private bool _mfaPending;          // 已收到 2046，等用户输入短信验证码
        private bool _mfaVerified;         // validate_code 通过，之后的 check 要带 verify 参数
        private bool _mfaStuck;            // 2046 参数解析不了/上行走不通，别再重复处理
        private string _mfaEncryptUid = "";
        private string _mfaMobile = "";
        private string _mfaWay = "";
        private string _mfaHint = "";
        private string _mfaDesc = "";
        private bool _mfaCodeSent;
        private readonly Dictionary<string, string> _mfaVerify = new Dictionary<string, string>();

        private static long NowUnix() { return (long)(DateTime.UtcNow - Epoch).TotalSeconds; }

        private static bool IsScanStatus(string status)
        {
            return status == "scan" || status == "scanned" || status == "scaned" || status == "1" || status == "2";
        }

        private static bool IsConfirmedStatus(string status)
        {
            return status == "confirmed" || status == "confirm" || status == "ok" || status == "success"
                || status == "logged_in" || status == "loggedin" || status == "3";
        }

        private static byte[] DecodeDataUrl(string dataUrl)
        {
            if (string.IsNullOrEmpty(dataUrl)) return null;
            int comma = dataUrl.IndexOf(',');
            if (comma < 0) return null;
            try
            {
                string b64 = dataUrl.Substring(comma + 1).Trim();
                return Convert.FromBase64String(b64);
            }
            catch { return null; }
        }

        private static string SafeHost(string url)
        {
            try { return new Uri(url).Host; } catch { return "?"; }
        }

        private void CloseSigned()
        {
            QishuiSignedPage p = _qsSigned;
            _qsSigned = null;
            if (p != null) { try { p.Dispose(); } catch { } }
            _qsExpireAt = 0;
            _qsCooldownUntil = 0;
            _qsSignedErrStreak = 0;
            _qsSignedBusyStreak = 0;
            _qsSignedPollN = 0;
            _qsSignedScanned = false;
            _qsRedirected = false;
            _qsSignedLast = "";
            _qsIsFrontier = "false";
            ResetMfa();
        }

        private static Dictionary<string, string> SignedQrQuery()
        {
            var query = new Dictionary<string, string>();
            query["next"] = "https://api.qishui.com";
            query["need_logo"] = "false";
            query["need_short_url"] = "false";
            query["is_new_login"] = "1";
            return query;
        }

        /// <summary>
        /// 新路：真实浏览器页面（bdms.js）签发二维码。二维码内容 = 服务端下发的
        /// qrcode_index_url 原样（libresoda 真机实测：改写成 light/invoke/scan_login 深链
        /// 只能上报“已扫码”，确认永远落不了地），所以直接返回服务端给的二维码 PNG。
        /// 失败返回 null，调用方退回旧通道。
        /// </summary>
        private async Task<byte[]> CreateSignedQrPngAsync(CancellationToken ct)
        {
            QishuiSignedPage page = new QishuiSignedPage();
            try
            {
                bool opened = await page.OpenAsync(ct).ConfigureAwait(false);
                if (!opened)
                {
                    Log.Warn("[qs] 签名页启动失败，退回旧通道");
                    try { page.Dispose(); } catch { }
                    return null;
                }
                QishuiSignedPage.Response r = await page.RequestAsync("/passport/web/get_qrcode/", SignedQrQuery(), null, ct).ConfigureAwait(false);
                if (r == null || r.HttpStatus != 200)
                {
                    Log.Warn("[qs] 签名页 get_qrcode 无响应 http=" + (r == null ? 0 : r.HttpStatus) + " err=" + (r == null ? "null" : r.Error));
                    try { page.Dispose(); } catch { }
                    return null;
                }
                J j = J.Parse(r.Text);
                J d = j.At("data");
                if (d.IsNull) d = j;
                int code = (int)d.Long("error_code");
                string token = d.Str("token");
                byte[] png = DecodeDataUrl(d.Str("qrcode"));
                bool signed = r.Url != null && r.Url.IndexOf("a_bogus=", StringComparison.Ordinal) >= 0;
                if (code != 0 || string.IsNullOrEmpty(token))
                {
                    Log.Warn("[qs] 签名页 get_qrcode 失败 http=" + r.HttpStatus + " signed=" + (signed ? "有" : "无") +
                             " error_code=" + code + " desc=" + d.Str("description") + " msg=" + j.Str("message"));
                    try { page.Dispose(); } catch { }
                    return null;
                }
                if (png == null)
                {
                    Log.Warn("[qs] 签名页二维码响应里没有可解码的 qrcode 图片");
                    try { page.Dispose(); } catch { }
                    return null;
                }
                _qsSigned = page;
                _lastToken = token;
                _qsIsFrontier = d.Bool("is_frontier") ? "true" : "false";
                string idxUrl = d.Str("qrcode_index_url");
                _qrIndexUrl = string.IsNullOrEmpty(idxUrl) ? null : idxUrl.Replace("\\u0026", "&").Replace("\\u0026amp;", "&");
                long exp = d.Long("expire_time");
                _qsExpireAt = exp > 1000000000 ? exp : NowUnix() + 180;
                Log.Info("[qs] 签名页二维码已生成 token=" + token + " a_bogus=" + (signed ? "有" : "无") +
                         " is_frontier=" + _qsIsFrontier + " png=" + png.Length + "B expire_in=" + (_qsExpireAt - NowUnix()) + "s");
                return png;
            }
            catch (OperationCanceledException)
            {
                try { page.Dispose(); } catch { }
                return null;
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] 签名页取码异常：" + ex.Message);
                try { page.Dispose(); } catch { }
                return null;
            }
        }

        async Task<byte[]> IQrPngProvider.CreateQrPngAsync(CancellationToken ct)
        {
            CloseSigned();
            // 首选：抖音开放平台授权码（抖音 App 原生授权页，不依赖 bdms 签名，
            // 也不碰已经整站 404 的 bff-pc.qishui.com）。失败才走老的签名页/旧通道。
            try
            {
                byte[] openPng = await _oa.CreateQrAsync(ct).ConfigureAwait(false);
                if (openPng != null && openPng.Length > 0)
                {
                    Log.Info("[qs] 使用开放平台二维码（" + openPng.Length + " 字节）");
                    return openPng;
                }
            }
            catch (Exception ex) { Log.Warn("[qs] 开放平台出码异常，退回旧通道：" + ex.Message); }
            // 之前 MVPlayer 被强杀时可能残留 headless Edge（带 mvqs- 临时 profile），先清掉省内存
            try { QishuiSignedPage.KillOrphanBrowsers(); } catch { }
            if (QishuiSignedPage.IsSupported())
            {
                byte[] png = await CreateSignedQrPngAsync(ct).ConfigureAwait(false);
                if (png != null) return png;
            }
            else
            {
                Log.Warn("[qs] 未找到 Edge/Chrome，签名页不可用，退回旧通道");
            }
            return await CreateLegacyQrPngAsync(ct).ConfigureAwait(false);
        }

        /// <summary>旧通道（未签名纯 HTTP）取二维码，仅作签名页不可用时的兜底。</summary>
        private async Task<byte[]> CreateLegacyQrPngAsync(CancellationToken ct)
        {
            try
            {
                string url = "https://api.qishui.com/passport/web/get_qrcode/?" + PassportCommon() +
                             "&next=" + Uri.EscapeDataString("https://api.qishui.com") +
                             "&need_logo=false&need_short_url=false";
                var resp = await _open.GetAsync(url).ConfigureAwait(false);
                var j = J.Parse(resp);
                var d = j.At("data");
                int code = (int)d.Long("error_code");
                if (code != 0)
                {
                    Log.Warn("汽水取二维码失败 error_code=" + code + " " + d.Str("description"));
                    return null;
                }
                string token = d.Str("token");
                byte[] png = DecodeDataUrl(d.Str("qrcode"));
                if (string.IsNullOrEmpty(token) || png == null)
                {
                    Log.Warn("汽水旧通道二维码缺 token 或图片");
                    return null;
                }
                _lastToken = token;
                _qsIsFrontier = d.Bool("is_frontier") ? "true" : "false";
                string idxUrl = d.Str("qrcode_index_url");
                _qrIndexUrl = string.IsNullOrEmpty(idxUrl) ? null : idxUrl.Replace("\\u0026", "&").Replace("\\u0026amp;", "&");
                long exp = d.Long("expire_time");
                _qsExpireAt = exp > 1000000000 ? exp : NowUnix() + 180;
                Log.Info("汽水二维码已生成（旧通道） token=" + token +
                         " index=" + (string.IsNullOrEmpty(_qrIndexUrl) ? "(无)" : "有") +
                         " png=" + png.Length + "B");
                return png;
            }
            catch (Exception ex) { Log.Warn("汽水取二维码异常：" + ex.Message); return null; }
        }

        private async Task<QrState> ApplySignedCookieAsync(string cookie, CancellationToken ct)
        {
            var acc = _st.GetAccount(MVPlayerNative.Core.Src.Qishui);
            acc.Cookie = cookie;
            acc.Logged = HasLogin(cookie);
            _loadedCookie = null;
            if (!acc.Logged) return QrState.Waiting;
            _st.Save();
            Log.Info("汽水签名页扫码登录成功，cookie 字段数=" + cookie.Split(';').Length);
            try { await FetchAccountAsync(ct).ConfigureAwait(false); } catch { }
            CloseSigned();
            return QrState.Success;
        }

        private async Task<QrState> PollSignedAsync(CancellationToken ct)
        {
            QishuiSignedPage page = _qsSigned;
            if (page == null) return QrState.Waiting;
            if (string.IsNullOrEmpty(_lastToken)) return QrState.Waiting;

            if (_qsExpireAt > 0 && NowUnix() > _qsExpireAt + 2)
            {
                Log.Info("[qs] 签名页二维码过期（本地时钟），关闭签名页");
                CloseSigned();
                return QrState.Expired;
            }

            // 确认后已跳 redirect_url：不再发 check（页面已离开 api.qishui.com），只看 cookie。
            if (_qsRedirected)
            {
                string h0 = await page.BuildCookieHeaderAsync(ct).ConfigureAwait(false);
                if (HasLogin(h0)) return await ApplySignedCookieAsync(h0, ct).ConfigureAwait(false);
                return QrState.Waiting;
            }

            // 2046 二次验证阶段：等用户输入短信验证码，期间不再重复 check_qrconnect（避免刷到限流 7）
            if (_mfaPending) return QrState.Scanned;
            if (_mfaStuck) return QrState.Waiting;

            if (DateTime.UtcNow.Ticks < _qsCooldownUntil) return QrState.Waiting;

            var form = new Dictionary<string, string>();
            form["token"] = _lastToken;
            form["need_logo"] = "false";
            form["need_short_url"] = "false";
            form["is_frontier"] = string.IsNullOrEmpty(_qsIsFrontier) ? "false" : _qsIsFrontier;
            form["is_new_login"] = "1";
            form["next"] = "https://api.qishui.com";
            if (_mfaVerified)
            {
                foreach (var kv in _mfaVerify) form[kv.Key] = kv.Value;
                if (!form.ContainsKey("std_verify_way")) form["std_verify_way"] = "";
            }

            QishuiSignedPage.Response r = await page.RequestAsync("/passport/web/check_qrconnect/", null, form, ct).ConfigureAwait(false);
            _qsSignedPollN++;

            if (r == null || r.HttpStatus != 200)
            {
                _qsSignedErrStreak++;
                if (_qsSignedErrStreak <= 3 || _qsSignedErrStreak % 5 == 0)
                    Log.Warn("[qs] 签名页 check 无响应 http=" + (r == null ? 0 : r.HttpStatus) + " err=" + (r == null ? "null" : r.Error) + " 第 " + _qsSignedErrStreak + " 次");
                if (_qsSignedErrStreak >= 12)
                {
                    Log.Warn("[qs] 签名页 check 连续无响应，判定签名页已失效");
                    CloseSigned();
                    return QrState.Failed;
                }
                return QrState.Waiting;
            }
            _qsSignedErrStreak = 0;

            J j = J.Parse(r.Text);
            J d = j.At("data");
            if (d.IsNull) d = j;
            int code = (int)d.Long("error_code");
            string status = d.Str("status").ToLowerInvariant();
            bool signed = r.Url != null && r.Url.IndexOf("a_bogus=", StringComparison.Ordinal) >= 0;

            if (code == 7 || code == 1049 || code == 2156)
            {
                // 7=访问太频繁；1049=风控临时拒绝；2156=系统繁忙。都是临时限流：
                // 冷却 5 秒继续轮询（libresoda 真机实测：冷却必须约 5 秒，太久会把扫码→确认窗口整个跳过），绝不判失败。
                _qsSignedBusyStreak++;
                _qsCooldownUntil = DateTime.UtcNow.AddMilliseconds(5000).Ticks;
                if (_qsSignedBusyStreak <= 3 || _qsSignedBusyStreak % 5 == 0)
                    Log.Warn("[qs] 签名页 check 风控码 " + code + " status=" + status + " 第 " + _qsSignedBusyStreak +
                             " 次（冷却 5s 继续轮询）signed=" + (signed ? "有" : "无") + " desc=" + d.Str("description"));
                if (IsScanStatus(status)) _qsSignedScanned = true;
                if (_qsSignedScanned)
                {
                    string got0 = await page.BuildCookieHeaderAsync(ct).ConfigureAwait(false);
                    if (HasLogin(got0)) return await ApplySignedCookieAsync(got0, ct).ConfigureAwait(false);
                }
                return QrState.Waiting;
            }
            _qsSignedBusyStreak = 0;

            if (status != _qsSignedLast || code != 0)
            {
                _qsSignedLast = status;
                Log.Info("[qs] 签名页 check status=" + status + " code=" + code + " signed=" + (signed ? "有" : "无") + " 第 " + _qsSignedPollN + " 次");
            }

            string accountFlow = d.Str("account_flow").ToLowerInvariant();
            if (code == 2046 || accountFlow == "verify")
            {
                // 扫码确认后抖音要求二次验证（短信验证码）。解析 verify 参数 -> 自动发短信 -> 宿主弹框收验证码。
                _qsSignedScanned = true;
                if (_mfaPending) return QrState.Scanned;
                if (_mfaStuck) return QrState.Waiting;
                if (_mfaVerified)
                {
                    Log.Warn("[qs] 二次验证通过后 check 仍返回 2046，停止本次验证");
                    _mfaStuck = true;
                    return QrState.Waiting;
                }
                await BeginMfaAsync(r.Text, ct).ConfigureAwait(false);
                return _mfaPending ? QrState.Scanned : QrState.Waiting;
            }
            if (code != 0)
            {
                Log.Warn("[qs] 签名页 check 非零 code=" + code + " status=" + status + " desc=" + d.Str("description") + " msg=" + j.Str("message"));
            }

            if (status == "expired" || status == "timeout" || status == "cancelled" || status == "canceled" || code == 2)
            {
                Log.Info("[qs] 签名页二维码已过期（服务端）");
                CloseSigned();
                return QrState.Expired;
            }
            if (IsScanStatus(status))
            {
                _qsSignedScanned = true;
                return QrState.Scanned;
            }
            if (IsConfirmedStatus(status) || !string.IsNullOrEmpty(d.Str("session_cookie")))
            {
                // 确认后登录态不在响应体里，而在签名页浏览器的 cookie jar 里：
                // 先读 jar；没有就跟着 redirect_url 一跳把会话 cookie 引出来。
                string got = await page.BuildCookieHeaderAsync(ct).ConfigureAwait(false);
                string sc = d.Str("session_cookie");
                if (!string.IsNullOrEmpty(sc) && sc.IndexOf("sessionid", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (string.IsNullOrEmpty(got)) got = sc;
                    else if (got.IndexOf("sessionid", StringComparison.OrdinalIgnoreCase) < 0) got = got + "; " + sc;
                }
                if (HasLogin(got)) return await ApplySignedCookieAsync(got, ct).ConfigureAwait(false);

                string redirect = d.Str("redirect_url");
                if (string.IsNullOrEmpty(redirect)) redirect = d.Str("redirect_uri");
                if (!string.IsNullOrEmpty(redirect) &&
                    (redirect.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || redirect.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
                {
                    Log.Info("[qs] 扫码已确认，跟随 redirect_url 收 cookie（host=" + SafeHost(redirect) + "）");
                    _qsRedirected = true;
                    await page.NavigateAsync(redirect, 2500, ct).ConfigureAwait(false);
                    string got2 = await page.BuildCookieHeaderAsync(ct).ConfigureAwait(false);
                    if (HasLogin(got2)) return await ApplySignedCookieAsync(got2, ct).ConfigureAwait(false);
                }
                // 还没拿到 sessionid：等下一轮再收
                return QrState.Waiting;
            }
            return QrState.Waiting;
        }

        // ---------------- 2046 二次验证（短信验证码 / MFA） ----------------
        // 参考 SolitudeKing/music-lib soda/login.go：check_qrconnect 返回 2046 / account_flow=verify 时，
        // 响应里带 encrypt_uid 及 std_verify_* 参数：用它们调 /passport/web/send_code/ 发短信，
        // /passport/web/validate_code/ 提交 6 位验证码（hex 编码），然后带 verify 参数再 check_qrconnect。

        private static readonly string[] MfaVerifyKeys =
        {
            "passport_mfa_retry_tag", "std_verify_flow_id", "std_verify_scene", "std_verify_template",
            "std_verify_token", "std_verify_type", "std_verify_way"
        };

        private void ResetMfa()
        {
            _mfaPending = false;
            _mfaVerified = false;
            _mfaStuck = false;
            _mfaEncryptUid = "";
            _mfaMobile = "";
            _mfaWay = "";
            _mfaHint = "";
            _mfaDesc = "";
            _mfaCodeSent = false;
            _mfaVerify.Clear();
        }

        private static string MaskMobile(string m)
        {
            if (string.IsNullOrEmpty(m)) return "";
            string t = m.Trim();
            if (t.Length >= 7) return t.Substring(0, 3) + "****" + t.Substring(t.Length - 4);
            return t;
        }

        private static string ClipText(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        private void ScanMfaQueryString(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            string s = text;
            // 整个 verify_params 可能是 URL 编码过的（%3D / %26），先整体解一次再拆
            if (s.IndexOf("%3D", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("%26", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                try { s = Uri.UnescapeDataString(s); } catch { }
            }
            int q = s.IndexOf('?');
            if (q >= 0) s = s.Substring(q + 1);
            int hash = s.IndexOf('#');
            if (hash >= 0) s = s.Substring(0, hash);
            string[] parts = s.Split('&');
            for (int i = 0; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq <= 0) continue;
                string k = parts[i].Substring(0, eq).Trim();
                string v = parts[i].Substring(eq + 1).Trim();
                if (v.Length == 0) continue;
                try { v = Uri.UnescapeDataString(v); } catch { }
                if (k == "encrypt_uid" && _mfaEncryptUid.Length == 0) _mfaEncryptUid = v;
                if (k == "mobile" && _mfaMobile.Length == 0) _mfaMobile = v;
                for (int j = 0; j < MfaVerifyKeys.Length; j++)
                {
                    if (k == MfaVerifyKeys[j] && !_mfaVerify.ContainsKey(k)) _mfaVerify[k] = v;
                }
            }
        }

        private void ScanMfaNode(object node, List<string> ways)
        {
            if (node == null) return;
            var dict = node as Dictionary<string, object>;
            if (dict != null)
            {
                foreach (var kv in dict)
                {
                    string key = kv.Key ?? "";
                    string lk = key.ToLowerInvariant();
                    object v = kv.Value;
                    if (v == null) continue;
                    if (v is Dictionary<string, object> || v is object[])
                    {
                        var varray = v as object[];
                        if (varray != null && (lk == "verify_way" || lk == "verify_ways" || lk == "available_verify_ways" || lk == "verify_way_list"))
                        {
                            for (int ai = 0; ai < varray.Length; ai++)
                            {
                                object ao = varray[ai];
                                if (ao != null && !(ao is Dictionary<string, object>) && !(ao is object[]))
                                {
                                    string astr = Convert.ToString(ao, System.Globalization.CultureInfo.InvariantCulture);
                                    if (!string.IsNullOrEmpty(astr)) ways.Add(astr);
                                }
                            }
                            continue;
                        }
                        ScanMfaNode(v, ways);
                        continue;
                    }
                    string sv = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";
                    if (sv.Length == 0) continue;
                    if (lk == "encrypt_uid") { if (_mfaEncryptUid.Length == 0) _mfaEncryptUid = sv; continue; }
                    if (lk == "mobile" || lk == "channel_mobile" || lk == "sms_content" || lk == "description")
                    {
                        if (lk == "mobile" && _mfaMobile.Length == 0) _mfaMobile = sv;
                        if (lk == "description" && _mfaDesc.Length == 0) _mfaDesc = sv;
                        if ((lk == "channel_mobile" || lk == "sms_content") && !_mfaVerify.ContainsKey(lk)) _mfaVerify[lk] = sv;
                        continue;
                    }
                    if (lk == "verify_way" || lk == "verify_ways" || lk == "available_verify_ways" || lk == "verify_way_list")
                    {
                        ways.Add(sv);
                        continue;
                    }
                    bool matched = false;
                    for (int i = 0; i < MfaVerifyKeys.Length; i++)
                    {
                        if (lk == MfaVerifyKeys[i])
                        {
                            if (!_mfaVerify.ContainsKey(MfaVerifyKeys[i])) _mfaVerify[MfaVerifyKeys[i]] = sv;
                            matched = true;
                            break;
                        }
                    }
                    if (matched) continue;
                    if (sv.IndexOf("std_verify_", StringComparison.Ordinal) >= 0 ||
                        sv.IndexOf("passport_mfa_retry_tag", StringComparison.Ordinal) >= 0 ||
                        sv.IndexOf("encrypt_uid", StringComparison.Ordinal) >= 0)
                    {
                        ScanMfaQueryString(sv);
                    }
                    if (sv[0] == '{' && (sv.IndexOf("verify", StringComparison.OrdinalIgnoreCase) >= 0 || sv.IndexOf("encrypt_uid", StringComparison.Ordinal) >= 0))
                    {
                        try
                        {
                            J nj = J.Parse(sv);
                            if (!nj.IsNull) ScanMfaNode(nj.Raw, ways);
                        }
                        catch { }
                    }
                }
                return;
            }
            var arr = node as object[];
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++) ScanMfaNode(arr[i], ways);
            }
        }

        private async Task BeginMfaAsync(string body, CancellationToken ct)
        {
            ResetMfa();
            _qsSignedScanned = true;
            string raw = body ?? "";
            var ways = new List<string>();
            try
            {
                J root = J.Parse(raw);
                ScanMfaNode(root.Raw, ways);
            }
            catch { }
            string wayJoined = string.Join(",", ways.ToArray());
            if (wayJoined.IndexOf("mobile_sms", StringComparison.OrdinalIgnoreCase) >= 0) _mfaWay = "mobile_sms_verify";
            else if (wayJoined.IndexOf("up_sms", StringComparison.OrdinalIgnoreCase) >= 0) _mfaWay = "mobile_up_sms_verify";
            else if (ways.Count > 0) _mfaWay = ways[0];

            Log.Info("[qs] check 2046 二次验证 way=" + wayJoined + " mobile=" + MaskMobile(_mfaMobile) +
                     " uid=" + ClipText(_mfaEncryptUid, 12) +
                     " params=" + string.Join(",", new List<string>(_mfaVerify.Keys).ToArray()) +
                     " desc=" + _mfaDesc + " body=" + ClipText(raw, 1200));

            if (_mfaEncryptUid.Length == 0)
            {
                Log.Warn("[qs] 2046 响应里没解析到 encrypt_uid，无法走短信验证");
                _mfaStuck = true;
                return;
            }
            if (_mfaWay == "mobile_up_sms_verify" && wayJoined.IndexOf("mobile_sms", StringComparison.OrdinalIgnoreCase) < 0)
            {
                // 上行短信验证：要让用户用手机发一条短信，不是输验证码；先记录现状。
                _mfaHint = string.IsNullOrEmpty(_mfaDesc) ? "抖音要求上行短信验证，暂不支持" : ("抖音要求：" + _mfaDesc);
                _mfaStuck = true;
                return;
            }
            _mfaPending = true;
            _mfaHint = "已扫码，抖音要求短信验证";
            bool sent = await SendMfaSmsAsync(ct).ConfigureAwait(false);
            _mfaHint = sent
                ? ("验证码已发送至 " + (string.IsNullOrEmpty(_mfaMobile) ? "手机" : MaskMobile(_mfaMobile)) + "，请输入短信验证码")
                : "发送短信验证码失败，可点「重发验证码」";
        }

        // 按 music-lib 的字段顺序拼表单（服务端对顺序敏感时保持一致）
        private Dictionary<string, string> BuildMfaForm(string mode, string codeHex)
        {
            var form = new Dictionary<string, string>();
            form["mix_mode"] = "1";
            form["type"] = "3737";
            form["encrypt_uid"] = _mfaEncryptUid;
            form["verify_ticket"] = "";
            form["copywriting_key"] = "qr_connect";
            form["ies_safety_diversion_tag"] = "mfa";
            form["new_verify_flow"] = "";
            string[] order = { "std_verify_flow_id", "std_verify_scene", "std_verify_template", "std_verify_token", "std_verify_type" };
            for (int i = 0; i < order.Length; i++)
            {
                string v;
                if (_mfaVerify.TryGetValue(order[i], out v) && v != null) form[order[i]] = v;
            }
            form["std_verify_way"] = "mobile_sms_verify";
            if (mode == "send") form["is6Digits"] = "1";
            else form["code"] = codeHex ?? "";
            form["aid"] = "386088";
            form["new_authn_sdk_version"] = "1.0.0.404-web";
            string tag;
            if (_mfaVerify.TryGetValue("passport_mfa_retry_tag", out tag) && !string.IsNullOrEmpty(tag)) form["passport_mfa_retry_tag"] = tag;
            return form;
        }

        private async Task<bool> SendMfaSmsAsync(CancellationToken ct)
        {
            QishuiSignedPage page = _qsSigned;
            if (page == null || _mfaEncryptUid.Length == 0) return false;
            var form = BuildMfaForm("send", null);
            QishuiSignedPage.Response r = await page.RequestAsync("/passport/web/send_code/", null, form, ct).ConfigureAwait(false);
            if (r == null || r.HttpStatus != 200)
            {
                Log.Warn("[qs] send_code 无响应 http=" + (r == null ? 0 : r.HttpStatus) + " err=" + (r == null ? "null" : r.Error));
                return false;
            }
            bool ok = false;
            string msg = "";
            long ec = -1;
            try
            {
                J j = J.Parse(r.Text);
                msg = j.Str("message");
                string mob = j.Str("data.mobile");
                if (mob.Length > 0) _mfaMobile = mob;
                ec = j.Long("data.error_code");
                ok = msg.Equals("success", StringComparison.OrdinalIgnoreCase) || ec == 0 || string.IsNullOrEmpty(msg);
            }
            catch { }
            _mfaCodeSent = ok;
            Log.Info("[qs] send_code ok=" + ok + " message=" + msg + " error_code=" + ec + " mobile=" + MaskMobile(_mfaMobile) + " body=" + ClipText(r.Text, 400));
            return ok;
        }

        private async Task<QrState> SubmitMfaCodeAsync(string code, CancellationToken ct)
        {
            QishuiSignedPage page = _qsSigned;
            if (!_mfaPending || page == null || _mfaEncryptUid.Length == 0) return QrState.Failed;
            code = (code ?? "").Trim();
            if (code.Length < 4) return QrState.Failed;

            var hex = new StringBuilder();
            for (int i = 0; i < code.Length; i++) hex.Append(((int)code[i]).ToString("x2"));
            var form = BuildMfaForm("validate", hex.ToString());

            QishuiSignedPage.Response r = await page.RequestAsync("/passport/web/validate_code/", null, form, ct).ConfigureAwait(false);
            if (r == null || r.HttpStatus != 200)
            {
                Log.Warn("[qs] validate_code 无响应 http=" + (r == null ? 0 : r.HttpStatus) + " err=" + (r == null ? "null" : r.Error));
                return QrState.Failed;
            }
            bool ok = false;
            string msg = "";
            string ticket = "";
            try
            {
                J j = J.Parse(r.Text);
                msg = j.Str("message");
                ticket = j.Str("data.ticket");
                long ec = j.Long("data.error_code");
                ok = ticket.Length > 0 || msg.Equals("success", StringComparison.OrdinalIgnoreCase) || ec == 0 || string.IsNullOrEmpty(msg);
            }
            catch { }
            Log.Info("[qs] validate_code ok=" + ok + " message=" + msg + " ticket=" + (ticket.Length > 0 ? "有" : "无") + " body=" + ClipText(r.Text, 400));
            if (!ok) return QrState.Failed;

            // 验证通过：带着 verify 参数再 check_qrconnect，拿最终会话 cookie。
            _mfaPending = false;
            _mfaVerified = true;
            return await PollSignedAsync(ct).ConfigureAwait(false);
        }

        bool IQrSmsVerifyProvider.SmsVerifyRequired
        {
            get { return _mfaPending && _mfaEncryptUid.Length > 0 && _qsSigned != null; }
        }

        string IQrSmsVerifyProvider.SmsVerifyHint
        {
            get { return _mfaHint ?? ""; }
        }

        Task<QrState> IQrSmsVerifyProvider.SubmitSmsCodeAsync(string code, CancellationToken ct)
        {
            return SubmitMfaCodeAsync(code, ct);
        }

        Task<bool> IQrSmsVerifyProvider.ResendSmsCodeAsync(CancellationToken ct)
        {
            return SendMfaSmsAsync(ct);
        }

        async Task<string> IQrLoginProvider.CreateQrAsync(CancellationToken ct)
        {
            string token = await CreateQrKeyAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(token)) return null;
            return BuildScanLoginUrl(token);
        }

        /// <summary>供专用 Edge/CDP 打开的官方扫码页；页面自身会完成扫码轮询和 Cookie 种植。</summary>
        async Task<string> IQrWebLoginUrlProvider.CreateWebLoginUrlAsync(CancellationToken ct)
        {
            // bff-pc.qishui.com 下的 sdk-next / light/invoke 现在整站 404（2027-01 实测），
            // 打开也是 404 / scan_error.html，所以不再给宿主这条死路，统一走应用内二维码。
            await Task.FromResult(0).ConfigureAwait(false);
            return null;
        }

        private static string BuildScanLoginUrl(string token)
        {
            string computer = Environment.MachineName ?? "PC";
            if (computer.Length > 24) computer = computer.Substring(0, 24);
            return "https://bff-pc.qishui.com/light/invoke/scan_login?token=" +
                   Uri.EscapeDataString(token) +
                   "&os=Windows&computer_name=" + Uri.EscapeDataString(computer);
        }

        async Task<QrState> IQrLoginProvider.PollQrAsync(string session, CancellationToken ct)
        {
            // 本轮二维码是开放平台出的：只查开放平台，别混进 passport 的 2156 逻辑。
            if (_oa.QrPending)
            {
                string ost = await _oa.CheckQrAsync(ct).ConfigureAwait(false);
                _qrLastStatus = ost == "scan" ? "scan" : "";
                if (ost == "ok")
                {
                    var oacc = _st.GetAccount(MVPlayerNative.Core.Src.Qishui);
                    var u = _oa.CurrentUser;
                    if (u != null)
                    {
                        oacc.Name = string.IsNullOrEmpty(u.Nickname) ? "汽水音乐" : u.Nickname;
                        oacc.Avatar = u.Avatar;
                        oacc.Uid = u.Id;
                    }
                    oacc.Logged = true;
                    oacc.Note = "";
                    _st.Save();
                    Log.Info("[qs] 开放平台扫码登录完成");
                    return QrState.Success;
                }
                if (ost == "scan") return QrState.Scanned;
                if (ost == "new") return QrState.Waiting;
                if (ost == "expired") { _oa.CancelQr(); return QrState.Expired; }
                if (ost == "failed") { _oa.CancelQr(); return QrState.Failed; }
                return QrState.Waiting;
            }
            if (_qsSigned != null)
            {
                try { return await PollSignedAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return QrState.Waiting; }
                catch (Exception ex) { Log.Warn("[qs] 签名页轮询异常：" + ex.Message); return QrState.Waiting; }
            }
            string token = session ?? "";
            int idx = token.IndexOf("token=", StringComparison.Ordinal);
            if (idx >= 0)
            {
                token = token.Substring(idx + 6);
                // session 现在可能是 sdk-next 完整 URL，token 后面还挂着 &uc_sdk=... 之类
                int amp = token.IndexOf('&');
                if (amp >= 0) token = token.Substring(0, amp);
            }
            // 宿主走 IQrPngProvider 分支时传进来的 session 是空串
            // （二维码图片直接来自服务端，它不需要 session）。
            // 这里退回上一次生成码时记下的 token，否则空 token 永远查不出「已扫码」。
            if (string.IsNullOrEmpty(token)) token = _lastToken ?? "";
            if (string.IsNullOrEmpty(token)) return QrState.Waiting;
            string st = await CheckQrAsync(token, ct).ConfigureAwait(false);
            if (st == "ok") return QrState.Success;
            if (st == "scan") return QrState.Scanned;
            if (st == "new") return QrState.Waiting;
            if (st == "expired") return QrState.Expired;
            // busy = 服务端限流（2156 系统繁忙 / error_code=7 访问太频繁）。
            // 连续撞满 5 次后 CheckQrAsync 会改回 "failed"，让宿主收尾给可执行提示；
            // 单次/少数几次仍然当没查到处理，避免刚扫码就误判失败（"扫了没反应"的老问题）。
            if (st == "failed") return QrState.Failed;
            if (st == "busy") return QrState.Waiting;
            if (st == "verify") return QrState.Waiting;
            if (st != null && st.StartsWith("error:", StringComparison.Ordinal))
            {
                // 单次网络抖动继续等；连续两次都拿不到有效状态才暴露失败。
                // 以前这里一律当 Waiting 吞掉，扫码确认了也永远显示「等待扫码」——就是"没反应"。
                _qrErrStreak++;
                if (_qrErrStreak >= 2)
                {
                    Log.Warn("[qs] 扫码轮询连续失败：" + st);
                    _qrErrStreak = 0;
                    return QrState.Failed;
                }
                return QrState.Waiting;
            }
            _qrErrStreak = 0;
            return QrState.Waiting;
        }
        private int _qrErrStreak;
        private int _qrDbgN;
        /// <summary>连续 2156（系统繁忙/确认窗口限流）次数，用于退避与日志节流。</summary>
        private int _qrBusyStreak;

        async Task<bool> IQrLoginProvider.LoginByCookieAsync(string cookie, CancellationToken ct)
        {
            return await LoginByCookieAsync(cookie).ConfigureAwait(false);
        }

        // 2600ms：实测 1500ms 连续轮询会被服务端限流（error_code=7 访问太频繁），
        // 一被限流用户手机上的"确认"就抢不到，扫码等于白扫。
        // 未扫码时 4s 一次（少打扰抖音、降低撞限流的概率），扫码确认后 1.5s 一次（尽快拿到登录态）。
        int IQrLoginProvider.PollIntervalMs
        {
            get
            {
                // 开放平台：1.5s 一次，确认后主机立刻能拿到 code（它没有 passport 那套 IP 风控）。
                if (_oa.QrPending) return _qrLastStatus == "scan" ? 1500 : 2000;
                // 签名页：扫码前 3s 一次；已扫码 2.5s 一次（>=2.5s 才不会被 passport 判成高频）。
                if (_qsSigned != null) return _qsSignedScanned ? 2500 : 3000;
                return _qrLastStatus == "scan" ? 1500 : 4000;
            }
        }

        public async Task<string> CreateQrKeyAsync(CancellationToken ct)
        {
            try
            {
                string url = "https://api.qishui.com/passport/web/get_qrcode/?" + PassportCommon() +
                             "&next=" + Uri.EscapeDataString("https://api.qishui.com") +
                             "&need_logo=false&need_short_url=false";
                var resp = await _open.GetAsync(url).ConfigureAwait(false);
                var j = J.Parse(resp);
                var d = j.At("data");
                int code = (int)d.Long("error_code");
                if (code != 0)
                {
                    Log.Warn("汽水取二维码失败 error_code=" + code + " " + d.Str("description"));
                    return null;
                }
                string token = d.Str("token");
                if (string.IsNullOrEmpty(token)) return null;
                _lastToken = token;
                // 记下官方扫码页（sdk-next + uc_sdk=scan-auth）。应用内二维码改用 PC 深链；
                // 这个长 URL 只给专用 Edge/CDP 浏览器扫码流程使用。
                string idxUrl = d.Str("qrcode_index_url");
                _qrIndexUrl = string.IsNullOrEmpty(idxUrl)
                    ? null
                    : idxUrl.Replace("\\u0026", "&").Replace("\\u0026amp;", "&");
                string qrPng = d.Str("qrcode");
                Log.Info("汽水二维码已生成 token=" + token +
                         " index=" + (string.IsNullOrEmpty(_qrIndexUrl) ? "(无)" : "有") +
                         " png=" + (string.IsNullOrEmpty(qrPng) ? "无" : qrPng.Length.ToString() + " chars"));
                return token;
            }
            catch (Exception ex) { Log.Warn("汽水取二维码异常：" + ex.Message); return null; }
        }

        /// <summary>查询扫码状态：返回 "new"/"scan"/"ok"/"expired"/"error:码"。</summary>
        private string _qrLastStatus = "";

        // 上一次看到的 cookie 登录态，用于日志去重（每 4s 一次轮询不能刷屏）
        private string _lastJar = "";

        /// <summary>从 cookie 容器里捞扫码登录态（sessionid 系列）。
        /// 服务端在扫码确认成功时会把会话塞进 Set-Cookie，此时 check 的 body 仍可能
        /// 是 2156/空——只看 body 会把已经到手的登录态丢掉。</summary>
        private string SessionCookieFromJar()
        {
            try
            {
                string[] hosts = { "api.qishui.com", "qishui.com", "www.qishui.com", "music.douyin.com", "douyin.com" };
                string[] keys = { "sessionid", "sessionid_ss", "sid_guard", "sid_tt" };
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < hosts.Length; i++)
                {
                    for (int k = 0; k < keys.Length; k++)
                    {
                        string v = _open.GetCookieValue(hosts[i], keys[k]);
                        if (string.IsNullOrEmpty(v)) continue;
                        if (sb.Length > 0) sb.Append("; ");
                        sb.Append(keys[k]).Append('=').Append(v);
                    }
                }
                return sb.ToString();
            }
            catch { return ""; }
        }

        public async Task<string> CheckQrAsync(string token, CancellationToken ct)
        {
            try
            {
                string url = "https://api.qishui.com/passport/web/check_qrconnect/?" + PassportCommon();
                var form = new Dictionary<string, string>();
                form["need_logo"] = "false";
                form["need_short_url"] = "false";
                form["token"] = token;
                form["is_new_login"] = "1";
                // Mineradio 的 PC 端 check 带 is_frontier=true（新版前端判定）。不带它服务端
                // 可能走旧逻辑，实测手机确认后更容易回 2156。加上成本为零，先带上。
                form["is_frontier"] = "true";
                form["next"] = "https://api.qishui.com";
                if (_qrDbgN++ < 3) Log.Info("[qs] check 请求 token=" + token + " referer=默认(" + DzRef + ")");
                // 关键：不要覆盖 Referer。get_qrcode 用的是 _open 的默认来源 https://www.douyin.com/，
                // check_qrconnect 必须同源，否则抖音 passport 会把这次查询判成 error_code=2156「系统繁忙」——
                // 表现就是手机扫码确认了、PC 端一直「等待扫码」。实测同源请求稳定返回 error_code=0。
                var resp = await _open.PostFormAsync(url, form).ConfigureAwait(false);
                var j = J.Parse(resp);
                var d = j.At("data");
                int code = (int)d.Long("error_code");
                string status = d.Str("status");
                // 2156「系统繁忙」：把完整请求打进日志（以前只看得到 token，没法跟手动
                // 请求逐字节对比），然后用「不带 Referer」再试一次。手动实测不带 Referer
                // 时 check_qrconnect 稳定返回 error_code=0，带 douyin.com 来源反而会被
                // passport 判成系统繁忙。
                if (code == 2156 || code == 7)
                {
                    _qrBusyStreak++;
                    if (_qrBusyStreak <= 3 || _qrBusyStreak % 5 == 0)
                        Log.Warn("[qs] check 返回 " + code + "（连续第 " + _qrBusyStreak + " 次）token=" + token);
                    // 2156 是抖音对「扫码状态查询」的风控限流，不是能靠换 Referer / 换 token /
                    // 隔几秒重发绕开的东西：实测同一 IP 一旦被限，连没被扫过的新码都直接回
                    // 2156，而且每多发一次请求就多撞一次、冷却期只会更长（2026-12-13 实测，
                    // IP 级冷却持续 10 分钟以上）。所以这里坚决不再发第二次请求，也不 Delay；
                    // 连续撞满 5 次就交宿主收尾，让卡片直接给「等几分钟 / 粘贴 Cookie」。
                    // 关键兜底：扫码确认后服务端常常已经把 sessionid 系列写进 Set-Cookie
                    // （body 却继续回 2156）。只盯 body 会一直"等不到登录"。
                    string got = SessionCookieFromJar();
                    if (!string.IsNullOrEmpty(got))
                    {
                        Log.Info("[qs] 2156 但 cookie 里已有登录态，直接采用：" + got);
                        var acc = _st.GetAccount(MVPlayerNative.Core.Src.Qishui);
                        acc.Cookie = string.IsNullOrEmpty(RawCookie)
                            ? got
                            : (RawCookie.IndexOf("sessionid", StringComparison.OrdinalIgnoreCase) >= 0 ? RawCookie : RawCookie + "; " + got);
                        acc.Logged = true;
                        _loadedCookie = null;
                        _st.Save();
                        try { await FetchAccountAsync(ct).ConfigureAwait(false); } catch { }
                        return "ok";
                    }
                    if (_qrBusyStreak >= 5) return "failed";
                    return "busy";
                }
                else if (code == 0) _qrBusyStreak = 0;
                // 诊断：cookie 容器里一旦出现 sessionid 系列，说明服务端已经接纳登录
                // （2156 的 body 也可能已经种上）。日志只在变化时打，便于真机复盘。
                string jarNow = SessionCookieFromJar();
                if (jarNow != _lastJar)
                {
                    _lastJar = jarNow;
                    if (jarNow.Length > 0) Log.Info("[qs] cookie 容器出现登录态：" + jarNow);
                }
                // 诊断：把 status/error_code 打出来，码过期和已扫的区分全靠它
                // 只在状态真的变化时打，避免每 1.5 秒刷一条 "new"
                if (status != _qrLastStatus || code != 0)
                {
                    _qrLastStatus = status;
                    Log.Info("[qs] check status=" + status + " code=" + code +
                             " data=" + (resp == null ? "null" : (resp.Length > 600 ? resp.Substring(0, 600) : resp)));
                }
                if (code == 2046) return "verify";
                if (code == 7) return "busy";
                // 服务端的状态是字符串（"new" 未扫 / "scan" 已扫 / "confirmed" 已确认）。
                // 不同版本还会混用数字，所以两种写法都认。
                bool scanned = (status == "scan" || status == "scanned" || status == "2");
                bool confirmed = (status == "confirmed" || status == "3" || status == "ok" || status == "success");
                if (scanned) return "scan";
                if (status == "expired" || status == "timeout") return "expired";
                if (confirmed)
                {
                    // 会话字段名各版本不一样，全捞一遍；实在没有就退回整个响应里找 sessionid=
                    string sc = d.Str("session_cookie");
                    if (string.IsNullOrEmpty(sc)) sc = d.Str("cookie");
                    if (string.IsNullOrEmpty(sc)) sc = d.Str("sessionid");
                    if (string.IsNullOrEmpty(sc)) sc = d.Str("sid_guard");
                    if (string.IsNullOrEmpty(sc)) sc = d.Str("sid_tt");
                    if (string.IsNullOrEmpty(sc) && !string.IsNullOrEmpty(resp))
                    {
                        int p = resp.IndexOf("sessionid=", StringComparison.Ordinal);
                        if (p >= 0)
                        {
                            int e = p;
                            while (e < resp.Length && "\"}\\ ;".IndexOf(resp[e]) < 0) e++;
                            sc = resp.Substring(p, e - p);
                        }
                    }
                    string cookie = RawCookie;
                    if (!string.IsNullOrEmpty(sc))
                    {
                        if (string.IsNullOrEmpty(cookie)) cookie = sc;
                        else if (cookie.IndexOf("sessionid", StringComparison.Ordinal) < 0) cookie = cookie + "; " + sc;
                    }
                    var acc = _st.GetAccount(MVPlayerNative.Core.Src.Qishui);
                    acc.Cookie = cookie;
                    acc.Logged = !string.IsNullOrEmpty(cookie) &&
                                 (cookie.IndexOf("sessionid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  cookie.IndexOf("sid_guard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  cookie.IndexOf("sid_tt", StringComparison.OrdinalIgnoreCase) >= 0);
                    _loadedCookie = null;
                    if (acc.Logged)
                    {
                        _st.Save();
                        try { await FetchAccountAsync(ct).ConfigureAwait(false); } catch { }
                        Log.Info("汽水扫码登录成功");
                    }
                    else
                    {
                        // 确认了却没会话：把服务端原话留在日志里，下次一眼看得出它到底给了什么
                        Log.Warn("[qs] 扫码已确认但没拿到会话，原始响应：" +
                                 (resp == null ? "null" : (resp.Length > 1200 ? resp.Substring(0, 1200) : resp)));
                    }
                    return acc.Logged ? "ok" : "error:cookie";
                }
                if (status == "1" || status == "2" || status == "scan") return "scan";
                return "new";
            }
            catch (Exception ex) { Log.Warn("汽水查询扫码状态异常：" + ex.Message); return "error:" + ex.Message; }
        }

        /// <summary>拉一次账号资料（昵称/头像），失败不影响登录态。</summary>
        public async Task<Account> FetchAccountAsync(CancellationToken ct)
        {
            var acc = _st.GetAccount(MVPlayerNative.Core.Src.Qishui);
            // 开放平台登录态优先：它有真正的持久化（access_code 可续期），
            // 扫码过一次之后重启软件也不用再扫。
            try
            {
                if (_oa.HasCredential && await _oa.RestoreAsync(ct).ConfigureAwait(false))
                {
                    var u = _oa.CurrentUser;
                    if (u != null)
                    {
                        acc.Name = string.IsNullOrEmpty(u.Nickname) ? "汽水音乐" : u.Nickname;
                        acc.Avatar = u.Avatar;
                        acc.Uid = u.Id;
                    }
                    acc.Logged = true;
                    acc.Note = "";
                    _st.Save();
                    return acc;
                }
            }
            catch (Exception ex) { Log.Warn("[qs] 开放平台账号恢复异常：" + ex.Message); }
            try
            {
                EnsureCookie();
                var j = await _pc.GetAsync(PcBase + "/me?aid=386088").ConfigureAwait(false);
                var jj = J.Parse(j);
                int code = (int)jj.Long("error_code");
                if (code == 1000016 || code == 1000008)
                {
                    acc.Logged = false;
                    acc.Note = "汽水登录已过期，请重新扫码或粘贴 Cookie";
                    _st.Save();
                    Log.Warn("汽水登录态已过期：error_code=" + code);
                    return acc;
                }
                var mi = jj.At("my_info");
                if (mi.IsNull) mi = jj.At("data.my_info");
                if (!mi.IsNull)
                {
                    acc.Name = mi.Str("nickname");
                    acc.Avatar = mi.Str("avatar_url");
                    acc.Uid = mi.Str("uid");
                    if (string.IsNullOrEmpty(acc.Uid)) acc.Uid = mi.Str("user_id");
                    if (string.IsNullOrEmpty(acc.Uid)) acc.Uid = mi.Str("sec_uid");
                    acc.Logged = true;
                    _st.Save();
                }
            }
            catch (Exception ex) { Log.Warn("汽水账号资料失败：" + ex.Message); }
            return acc;
        }

        // ------------------------------------------------------------ 我���歌单（PC 通道）

        private void EnsureCookie()
        {
            string raw = RawCookie;
            if (string.IsNullOrEmpty(raw) || raw == _loadedCookie) return;
            try
            {
                _pc.LoadCookies(raw, "qishui.com");
                _pc.LoadCookies(raw, "douyin.com");
                _seo.LoadCookies(raw, "qishui.com");
                _seo.LoadCookies(raw, "douyin.com");
                _loadedCookie = raw;
            }
            catch (Exception ex) { Log.Warn("汽水 cookie 加载失败：" + ex.Message); }
        }

        public static bool HasLogin(string cookie)
        {
            if (string.IsNullOrEmpty(cookie)) return false;
            // 抖音游客态也可能带匿名 sessionid（值很怪/为空），所以只看强登录特征。
            foreach (var n in new[] { "sessionid_ss=", "sid_guard=", "sid_tt=", "sessionid=" })
            {
                int i = cookie.IndexOf(n, StringComparison.Ordinal);
                if (i < 0) continue;
                int s = i + n.Length, e = cookie.IndexOf(';', s);
                string v = (e < 0 ? cookie.Substring(s) : cookie.Substring(s, e - s)).Trim();
                if (n == "sessionid=") continue;               // 匿名 sessionid 也可能是游客，不单独作数
                if (v.Length > 0) return true;
            }
            // 兜底：有 sessionid_ss / sid_guard 键就算（旧逻辑保留给调用方）
            return cookie.IndexOf("sid_guard=", StringComparison.Ordinal) >= 0
                || cookie.IndexOf("sessionid_ss=", StringComparison.Ordinal) >= 0;
        }

        public async Task<List<Playlist>> GetMyPlaylistsAsync(CancellationToken ct)
        {
            var list = new List<Playlist>();
            // 开放平台登录态：用 ticket-guard 调车机侧的「我的歌单」
            if (_oa.HasCredential)
            {
                var data = await _oa.AccountPostAsync("/me/playlist/", "\"count\":100,\"cursor\":\"0\"", ct).ConfigureAwait(false);
                if (data != null)
                {
                    J rows = data.At("playlists");
                    if (rows.IsNull) rows = data.At("playlist_list");
                    foreach (var row in rows.Items)
                    {
                        J pl = row.At("playlist");
                        if (pl.IsNull) pl = row;
                        J b = pl.At("base_info");
                        if (b.IsNull) b = pl;
                        var item = new Playlist();
                        item.Source = MVPlayerNative.Core.Src.Qishui;
                        item.Id = b.Str("id");
                        item.Name = b.Str("title");
                        if (string.IsNullOrEmpty(item.Name)) item.Name = b.Str("public_title");
                        item.PicUrl = PcCover(b.At("cover_url"));
                        if (string.IsNullOrEmpty(item.PicUrl)) item.PicUrl = PcCover(b.At("url_cover"));
                        item.TrackCount = (int)b.Long("stats.count");
                        if (item.TrackCount <= 0) item.TrackCount = (int)b.Long("resource_cnt.count");
                        item.Creator = b.Str("owner.nickname");
                        item.Kind = "mine";
                        if (!string.IsNullOrEmpty(item.Id)) list.Add(item);
                    }
                    if (list.Count > 0) return list;
                }
            }
            if (!HasLogin(RawCookie)) return list;
            EnsureCookie();

            J j;
            try { j = J.Parse(await _pc.GetAsync(PcBase + "/me/playlist?aid=386088").ConfigureAwait(false)); }
            catch (Exception ex) { Log.Warn("汽水我的歌单失败：" + ex.Message); return list; }

            long code = j.At("status_code").IsNull ? j.Long("status_info.status_code") : j.Long("status_code");
            if (code != 0) { Log.Warn("汽水我的歌单 status_code=" + code); return list; }

            foreach (var p in j.At("playlists").Items)
            {
                var pl = new Playlist();
                pl.Source = MVPlayerNative.Core.Src.Qishui;
                pl.Id = p.Str("id");
                pl.Name = p.Str("title");
                if (string.IsNullOrEmpty(pl.Name)) pl.Name = p.Str("public_title");
                pl.PicUrl = PcCover(p.At("cover_url"));
                if (string.IsNullOrEmpty(pl.PicUrl)) pl.PicUrl = PcCover(p.At("url_cover"));
                pl.TrackCount = (int)p.Long("stats.count");
                if (pl.TrackCount <= 0) pl.TrackCount = (int)p.Long("resource_cnt.count");
                pl.Creator = p.Str("owner.nickname");
                pl.Kind = "mine";
                if (!string.IsNullOrEmpty(pl.Id)) list.Add(pl);
            }
            return list;
        }

        private static string PcCover(J c)
        {
            if (c.IsNull) return "";
            string host = c.At("urls").Count > 0 ? FirstStr(c.At("urls")) : c.Str("url");
            string uri = c.Str("uri");
            string tpl = c.Str("template_prefix");
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(uri)) return "";
            return string.IsNullOrEmpty(tpl) ? host + uri : host + uri + "~" + tpl + ".image";
        }

        public async Task<List<Song>> GetTracksAsync(Playlist pl, CancellationToken ct)
        {
            var list = new List<Song>();
            if (pl == null || string.IsNullOrEmpty(pl.Id)) return list;
            List<Song> cached = HomeCache.LoadTracks(MVPlayerNative.Core.Src.Qishui, pl.Id);
            if (cached != null && cached.Count > 0) return cached;
            EnsureCookie();

            // Luna 主站：公开歌单免登录，按 cursor 偏移分页（每页最多 100）。
            // 实测 count_tracks 才是真实曲目数，count_visible 会包含已下架/隐藏项。
            var seen = new HashSet<string>(StringComparer.Ordinal);
            long cursor = 0;
            for (int page = 0; page < 12; page++)
            {
                string url = "https://api.qishui.com/luna/playlist/detail?aid=386088&count=100&playlist_id=" +
                             Uri.EscapeDataString(pl.Id);
                if (cursor > 0) url += "&cursor=" + cursor;
                J j;
                try { j = J.Parse(await _pc.GetAsync(url).ConfigureAwait(false)); }
                catch (Exception ex) { Log.Warn("汽水歌单曲目失败：" + ex.Message); break; }

                if (page == 0)
                {
                    string title = j.Str("playlist.title");
                    if (!string.IsNullOrEmpty(title)) pl.Name = title;
                    int tracks = (int)j.Long("playlist.count_tracks");
                    if (tracks <= 0) tracks = (int)j.Long("playlist.stats.count_visible");
                    if (tracks > 0) pl.TrackCount = tracks;
                }

                int rawCount = 0;
                int added = 0;
                foreach (var it in j.At("media_resources").Items)
                {
                    rawCount++;
                    var s = ToSongLuna(it.At("entity.track_wrapper.track"));
                    if (s == null) continue;
                    if (!seen.Add(s.Id)) continue;
                    list.Add(s);
                    added++;
                }
                long next = j.Long("next_cursor");
                if (rawCount == 0 || added == 0 || next <= cursor) break;
                if (pl.TrackCount > 0 && list.Count >= pl.TrackCount) break;
                cursor = next;
            }
            Log.Info("汽水歌单曲目 " + list.Count + " 首（去重后）：" + pl.Name);
            if (list.Count > 0) HomeCache.SaveTracks(MVPlayerNative.Core.Src.Qishui, pl.Id, list);
            return list;
        }

        /// <summary>Luna 主站的 track 结构（和车机通道的 track_entity 字段名不同）。</summary>
        private Song ToSongLuna(J t)
        {
            if (t.IsNull) return null;
            var s = new Song();
            s.Source = MVPlayerNative.Core.Src.Qishui;
            s.Id = t.Str("id");
            if (string.IsNullOrEmpty(s.Id)) return null;
            s.MediaMid = s.Id;
            s.Name = t.Str("name");
            if (string.IsNullOrEmpty(s.Name)) return null;
            foreach (var a in t.At("artists").Items)
            {
                string n = a.Str("name");
                if (!string.IsNullOrEmpty(n)) s.Artists.Add(n);
            }
            s.Album = t.Str("album.name");
            s.DurationMs = (int)t.Long("duration");
            s.PicUrl = LunaCover(t.At("album.url_cover"));
            s.Fee = t.Bool("label_info.only_vip_playable") ? 1 : 0;
            return s;
        }

        private static string LunaCover(J c)
        {
            if (c.IsNull) return "";
            string host = c.At("urls").Count > 0 ? FirstStr(c.At("urls")) : c.Str("url");
            string uri = c.Str("uri");
            string tpl = c.Str("template_prefix");
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(uri)) return "";
            return string.IsNullOrEmpty(tpl) ? host + uri : host + uri + "~" + tpl + ".image";
        }

        public Account GetAccount() { return Acc; }

        /// <summary>汽水 cookie 登录（浏览器里从 qishui.com 复制的整条 cookie）。</summary>
        public async Task<bool> LoginByCookieAsync(string cookie)
        {
            if (string.IsNullOrWhiteSpace(cookie)) return false;
            cookie = cookie.Trim();
            if (!HasLogin(cookie))
            {
                Log.Warn("汽水 cookie 缺少 sessionid");
                return false;
            }
            try
            {
                _pc.LoadCookies(cookie, "qishui.com");
                _pc.LoadCookies(cookie, "douyin.com");
                _seo.LoadCookies(cookie, "qishui.com");
                _seo.LoadCookies(cookie, "douyin.com");
                _loadedCookie = cookie;
            }
            catch (Exception ex) { Log.Warn("汽水 cookie 加载失败：" + ex.Message); }

            var acc = _st.GetAccount(MVPlayerNative.Core.Src.Qishui);
            acc.Source = MVPlayerNative.Core.Src.Qishui;
            acc.Logged = true;
            acc.Cookie = cookie;
            acc.Name = "汽水音乐";
            acc.Avatar = "";

            // 尽量取到昵称和头像
            bool gotUid = false;
            string meBody = null;
            try
            {
                meBody = await _pc.GetAsync(PcBase + "/me?aid=386088").ConfigureAwait(false);
                var j = J.Parse(meBody);
                var info = j.At("my_info");
                if (!info.IsNull)
                {
                    string nick = info.Str("nickname");
                    if (!string.IsNullOrEmpty(nick)) acc.Name = nick;
                    string av = info.Str("avatar_url");
                    if (!string.IsNullOrEmpty(av)) acc.Avatar = av;
                    acc.Uid = info.Str("uid");
                    if (string.IsNullOrEmpty(acc.Uid)) acc.Uid = info.Str("user_id");
                    if (string.IsNullOrEmpty(acc.Uid)) acc.Uid = info.Str("sec_uid");
                    if (!string.IsNullOrEmpty(acc.Uid)) gotUid = true;
                }
                else Log.Warn("汽水 /me 没有 my_info，响应前 300：" + Trunc(meBody, 300));
            }
            catch (Exception ex) { Log.Warn("汽水账号信息获取失败：" + ex.Message + " 响应前 200：" + Trunc(meBody, 200)); }

            // /me 拿不到 uid 说明网页登录态（可能只是抖音域游客 session）对汽水 PC 接口无效，
            // 之前这里无条件 return true 会造成"假登录成功"（豆包 #42）。
            if (!gotUid)
            {
                Log.Warn("汽水登录失败：/me 未返回 uid（cookie 键名 " + CookieKeys(cookie) + "），可能是游客态或域不通用");
                return false;
            }

            _st.Save();
            Log.Info("汽水登录成功：" + acc.Name);
            return true;
        }

        /// <summary>只取 cookie 的键名清单（不泄漏值），用于诊断。</summary>
        static string CookieKeys(string cookie)
        {
            if (string.IsNullOrEmpty(cookie)) return "(空)";
            var sb = new System.Text.StringBuilder();
            foreach (var part in cookie.Split(';'))
            {
                int eq = part.IndexOf('=');
                string k = (eq > 0 ? part.Substring(0, eq) : part).Trim();
                if (k.Length == 0) continue;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(k);
            }
            return sb.ToString();
        }

        static string Trunc(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "(null)";
            return s.Length <= n ? s : s.Substring(0, n);
        }

        /// <summary>P0-1：Cookie 有效性校验（宿主登录成功后调用，false 则回滚账号）。</summary>
        async Task<bool> MVPlayerNative.Platforms.ICookieVerifier.VerifyCookieAsync(string cookie, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(cookie)) return false;
            string body = null;
            try
            {
                body = await _pc.GetAsync(PcBase + "/me?aid=386088").ConfigureAwait(false);
                var j = J.Parse(body);
                var info = j.At("my_info");
                if (info.IsNull)
                {
                    // 豆包 #42：原来静默 return false，日志里无从判断是游客 session、跨域还是缺签名。
                    Log.Warn("汽水 cookie 校验：/me 无 my_info（cookie 键名 " + CookieKeys(cookie) + "），响应前 300：" + Trunc(body, 300));
                    return false;
                }
                string uid = info.Str("uid");
                if (string.IsNullOrEmpty(uid)) uid = info.Str("user_id");
                if (string.IsNullOrEmpty(uid)) uid = info.Str("sec_uid");
                if (string.IsNullOrEmpty(uid)) { Log.Warn("汽水 cookie 校验：my_info 里没有 uid，响应前 300：" + Trunc(body, 300)); return false; }
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("汽水 cookie 校验异常：" + ex.Message + " 响应前 200：" + Trunc(body, 200));
                return false;
            }
        }

        /// <summary>
        /// 宿主启动/定时刷新登录态时调用。开放平台凭据能续期就直接免扫码恢复，
        /// 恢复不了才退回 cookie 通道；都没登录就返回 null（宿主会跳过这次刷新）。
        /// </summary>
        async Task<Account> MVPlayerNative.Platforms.IAccountRefresher.RefreshAccountAsync(CancellationToken ct)
        {
            if (_oa.HasCredential)
            {
                try
                {
                    if (await _oa.RestoreAsync(ct).ConfigureAwait(false))
                    {
                        var acc = _st.GetAccount(MVPlayerNative.Core.Src.Qishui);
                        var u = _oa.CurrentUser;
                        if (u != null)
                        {
                            acc.Name = string.IsNullOrEmpty(u.Nickname) ? "汽水音乐" : u.Nickname;
                            acc.Avatar = u.Avatar;
                            acc.Uid = u.Id;
                        }
                        acc.Logged = true;
                        acc.Note = "";
                        _st.Save();
                        return acc;
                    }
                }
                catch (Exception ex) { Log.Warn("[qs] 刷新开放平台登录态异常：" + ex.Message); }
            }
            if (HasLogin(RawCookie))
            {
                try { return await FetchAccountAsync(ct).ConfigureAwait(false); }
                catch (Exception ex) { Log.Warn("[qs] 刷新 cookie 登录态异常：" + ex.Message); }
            }
            return null;
        }

        /// <summary>是否看起来已登录（豆包 #42：抖音游客也可能带匿名 sessionid，收紧判断）。</summary>
        static bool HasLoginCookie(string cookie)
        {
            if (string.IsNullOrEmpty(cookie)) return false;
            // 强特征：sid_guard / sessionid_ss（抖音/汽水登录态才会种）
            if (cookie.IndexOf("sid_guard", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (cookie.IndexOf("sessionid_ss", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }
}
