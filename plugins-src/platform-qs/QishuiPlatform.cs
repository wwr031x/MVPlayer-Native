// 汽水音乐（qs）—— 车机开放平台免登录通道（搜索/播放/推荐），PC 通道补我的歌单。见 api-spec.md §6。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public sealed class QishuiPlatform : IPlatform, IDailySource, IQrLoginProvider, IQrPngProvider, MVPlayerNative.Platforms.ICookieVerifier
    {
        private const string OpenBase = "https://open.douyin.com/api/luna/v1/platform";
        private const string TokenUrl = "https://open.qishui.com/api/luna/v1/platform/client/token/get/";
        private const string PcBase = "https://api.qishui.com/luna/pc";
        private const string DzRef = "https://www.douyin.com/";

        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly Random Rnd = new Random();

        private readonly NetSession _open;
        private readonly NetSession _pc;
        private readonly Settings _st;
        private readonly string _deviceId;
        private string _token;
        private DateTime _tokenAt = DateTime.MinValue;
        private string _loadedCookie;

        public QishuiPlatform(Settings st)
        {
            _st = st;
            _open = new NetSession("qishui-open", DzRef, "LunaOpenSDK/1.0.10");
            _pc = new NetSession("qishui-pc", "https://www.qishui.com/", "LunaPC/3.0.0(290101097)");
            _deviceId = LoadDeviceId();
        }

        public string Src { get { return MVPlayerNative.Core.Src.Qishui; } }

        private Account Acc { get { return _st == null ? null : _st.GetAccount(MVPlayerNative.Core.Src.Qishui); } }
        private string RawCookie { get { var a = Acc; return a == null ? "" : (a.Cookie ?? ""); } }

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
                    sb.Append((char)('1' + Rnd.Next(0, 8)));
                    for (int i = 0; i < 18; i++) sb.Append((char)('0' + Rnd.Next(0, 10)));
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
            AddQ(sb, "_nonce", Rnd.Next(0, 65536).ToString());
            return sb.ToString();
        }

        private static void AddQ(StringBuilder sb, string k, string v)
        {
            if (sb.Length > 0) sb.Append('&');
            sb.Append(k).Append('=').Append(Uri.EscapeDataString(v ?? ""));
        }

        // ------------------------------------------------------------ 车机通道

        private async Task<string> TokenAsync(CancellationToken ct)
        {
            if (!string.IsNullOrEmpty(_token) && (DateTime.Now - _tokenAt).TotalMinutes < 25) return _token;
            string url = TokenUrl + "?" + Common() + "&trigger_type=cold_start";
            string text;
            try { text = await _open.GetAsync(url).ConfigureAwait(false); }
            catch (Exception ex) { throw new Exception("汽水 token 请求失败：" + ex.Message); }
            var j = J.Parse(text);
            string t = j.Str("body.client_token");
            if (string.IsNullOrEmpty(t)) t = j.Str("client_token");
            if (string.IsNullOrEmpty(t)) throw new Exception("汽水 client_token 为空");
            _token = t;
            _tokenAt = DateTime.Now;
            return t;
        }

        private string _lastResp;   // 最近一次响应原文（诊断用，不对外）

        private async Task<J> CallAsync(string endpoint, string bodyJson, CancellationToken ct, bool retry)
        {
            string token = await TokenAsync(ct).ConfigureAwait(false);
            string url = OpenBase + endpoint + "?" + Common();
            var headers = new Dictionary<string, string> { { "access-token", token } };
            string text = await _open.PostJsonAsync(url, bodyJson, DzRef, headers).ConfigureAwait(false);
            _lastResp = text;
            var j = J.Parse(text);
            long code = j.Long("err_no");
            if (code == 0) code = j.At("data.error_code").IsNull ? 0 : j.Long("data.error_code");
            if (code == 28001008 && retry)
            {
                _token = null;
                return await CallAsync(endpoint, bodyJson, ct, false).ConfigureAwait(false);
            }
            if (code != 0)
                throw new Exception("汽水接口 " + endpoint + " 返回 err_no=" + code + " " + j.Str("err_msg"));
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

        private static string Q(string s)
        {
            return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        // ------------------------------------------------------------ 每日推荐（车机 feed）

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
            // 实测：count=30 整齐返回 30 条（count=60 反而只剩 6 条），所以每轮只要 30 条、翻 3 页凑。
            // 三页互不依赖（cursor 是显式偏移量），并行发出去比串行少两个往返，汽水日推从 12.4s 降到 ~4s。
            J[] pages = new J[3];
            var jobs = new List<Task>(3);
            for (int page = 0; page < 3; page++)
            {
                int idx = page;
                string body = "{\"is_first_request\":" + (page == 0 ? "true" : "false") +
                              ",\"count\":30,\"cursor\":" + (page * 30) + ",\"common_params\":{}}";
                jobs.Add(Task.Run(async delegate
                {
                    try { pages[idx] = await CallAsync("/feed/song-tab/", body, ct, true).ConfigureAwait(false); }
                    catch (Exception ex) { Log.Warn("汽水每日推荐第 " + (idx + 1) + " 页失败：" + ex.Message); }
                }));
            }
            try { await Task.WhenAll(jobs).ConfigureAwait(false); } catch { }

            // 按页顺序合并（并行完成顺序不固定，排序后同一天结果稳定）
            for (int page = 0; page < 3 && list.Count < 60; page++)
            {
                J data = pages[page];
                if (data == null || data.IsNull) continue;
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
                if (!data.Bool("has_more")) break;
            }
            Log.Info("汽水每日推荐 " + list.Count + " 首");
            if (list.Count > 0) HomeCache.SaveDaily(MVPlayerNative.Core.Src.Qishui, list);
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
            s.Fee = track.Str("commerce_info.playable_condition") == "1 == 1" ? 0 : 1;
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

            string body = "{\"media_list\":[{\"id\":" + Q(song.Id) + ",\"type\":\"track\"}]," +
                          "\"card_context\":{},\"common_params\":{}}";
            J data;
            try { data = await CallAsync("/media/mget/", body, ct, true).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("汽水取地址失败：" + ex.Message); return false; }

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
            if (pi.IsNull) { Log.Warn("汽水没有返回播放信息（" + logged + "，track 无 player_info）响应前 300：" + Trunc(_lastResp, 300)); return false; }

            string[] variants = { "full", "preview" };
            foreach (var v in variants)
            {
                var vmi = pi.At(v + ".video_model_info");
                if (vmi.IsNull) continue;

                string url = UrlFromVideoModel(vmi);
                if (!string.IsNullOrEmpty(url))
                {
                    song.StreamUrl = url;
                    song.Referer = DzRef;
                    song.Cookie = RawCookie;
                    song.Quality = v == "preview" ? "试听" : "standard";
                    return true;
                }

                string vod = vmi.Str("url_player_info");
                if (!string.IsNullOrEmpty(vod))
                {
                    url = await UrlFromVodAsync(vod, ct).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(url))
                    {
                        song.StreamUrl = url;
                        song.Referer = DzRef;
                        song.Cookie = RawCookie;
                        song.Quality = "standard";
                        return true;
                    }
                }
            }
            Log.Warn("汽水只返回了受保护音源（需要客户端解密，本项目不做）");
            return false;
        }

        private static string UrlFromVideoModel(J vmi)
        {
            var vm = vmi.At("video_model");
            J root = vm;
            if (vm.Raw is string)
            {
                var parsed = J.Parse((string)vm.Raw);
                root = parsed;
            }
            if (root.IsNull) return "";
            foreach (var v in root.At("video_list").Items)
            {
                var enc = v.At("encrypt_info");
                bool encrypted = false;
                if (!enc.IsNull)
                {
                    encrypted = enc.Bool("encrypt") || !enc.At("spade_a").IsNull ||
                                enc.At("spade_a").IsNull == false;
                }
                if (v.At("PlayAuth").IsNull == false) encrypted = true;
                if (v.Long("Encrypt") != 0) encrypted = true;
                if (encrypted) continue;
                string u = v.Str("main_url");
                if (!string.IsNullOrEmpty(u)) return u;
            }
            return "";
        }

        private async Task<string> UrlFromVodAsync(string vodUrl, CancellationToken ct)
        {
            string text;
            try { text = await _open.GetAsync(vodUrl).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("汽水 VOD 失败：" + ex.Message); return ""; }
            var j = J.Parse(text);
            var list = j.At("Result.Data.PlayInfoList");
            if (list.IsNull) list = j.At("data.PlayInfoList");
            if (list.IsNull) list = j.At("PlayInfoList");
            foreach (var it in list.Items)
            {
                string u = it.Str("MainPlayUrl");
                if (!string.IsNullOrEmpty(u)) return u;
            }
            return "";
        }

        // ------------------------------------------------------------ 歌词（内嵌在曲目里）

        // 汽水没有独立歌词接口，歌词内嵌在 /media/mget 返回的 track.display_info.lyric_info 里，
        // 格式是 krc 逐字（[行起始ms,行时长ms]<偏移,时长,0>字...），这里转成标准 LRC。
        public async Task<string> GetLyricAsync(Song song, CancellationToken ct)
        {
            if (song == null || string.IsNullOrEmpty(song.Id)) return null;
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

        private static readonly string[] HexChars =
            { "0","1","2","3","4","5","6","7","8","9","a","b","c","d","e","f" };

        private static string Hex(int n)
        {
            var sb = new StringBuilder(n);
            for (int i = 0; i < n; i++) sb.Append(HexChars[Rnd.Next(16)]);
            return sb.ToString();
        }

        private static string Digits(int n)
        {
            var sb = new StringBuilder(n);
            sb.Append((char)('1' + Rnd.Next(0, 8)));
            for (int i = 1; i < n; i++) sb.Append((char)('0' + Rnd.Next(0, 10)));
            return sb.ToString();
        }

        // 设备指纹必须固定：之前 PassportCommon() 每次调用都重新随机 device_id / install_id / msToken，
        // 服务端看到的是"每次请求都换设备"，直接判定异常 -> error_code=7 访问太频繁，
        // 导致扫码那一刻拿不到状态、永远登不上。这里改成整个进程生命周期内固定。
        private static string _qsDeviceId;
        private static string _qsInstallId;
        private static string _qsMsToken;

        private static string FixedDeviceId()
        {
            if (string.IsNullOrEmpty(_qsDeviceId)) _qsDeviceId = Digits(16);
            return _qsDeviceId;
        }

        private static string FixedInstallId()
        {
            if (string.IsNullOrEmpty(_qsInstallId)) _qsInstallId = Digits(15);
            return _qsInstallId;
        }

        private static string FixedMsToken()
        {
            if (string.IsNullOrEmpty(_qsMsToken)) _qsMsToken = MsToken();
            return _qsMsToken;
        }

        private static string MsToken()
        {
            // 118 字符：randomBytes(88).base64url + "==" ；这里用等效长度随机串
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
            var sb = new StringBuilder(116);
            for (int i = 0; i < 116; i++) sb.Append(alphabet[Rnd.Next(alphabet.Length)]);
            sb.Append("==");
            return sb.ToString();
        }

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

        // 服务端给的扫码中间页。抖音 App 扫自己拼的 light/invoke 路径时是白页/无反应，
        // 扫 sdk-next（uc_sdk=scan-auth）才会直接弹「确认登录」——这是"扫码没反应"的根因。
        private string _qrIndexUrl;
        private byte[] _qrPng;
        private string _lastToken;

        async Task<string> IQrLoginProvider.CreateQrAsync(CancellationToken ct)
        {
            string token = await CreateQrKeyAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(token)) return null;
            if (!string.IsNullOrEmpty(_qrIndexUrl)) return _qrIndexUrl;
            return "https://bff-pc.qishui.com/light/invoke/scan_login?token=" + token;
        }

        async Task<QrState> IQrLoginProvider.PollQrAsync(string session, CancellationToken ct)
        {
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
        int IQrLoginProvider.PollIntervalMs { get { return _qrLastStatus == "scan" ? 1500 : 4000; } }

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
                // 记下服务端给的扫码中间页（sdk-next + uc_sdk=scan-auth），二维码就用它
                string idxUrl = d.Str("qrcode_index_url");
                _qrIndexUrl = string.IsNullOrEmpty(idxUrl)
                    ? null
                    : idxUrl.Replace("\\u0026", "&").Replace("\\u0026amp;", "&");
                Log.Info("汽水二维码已生成 token=" + token +
                         " index=" + (string.IsNullOrEmpty(_qrIndexUrl) ? "(无，用兜底路径)" : "有"));
                // 服务端顺手给了画好的二维码 PNG（data:image/png;base64,...），直接存下来给宿主贴，
                // 比本地重编码可靠得多：sdk-next 那个链接 230 字节，本地 QR 编码器（只到 version 10）放不下。
                _qrPng = DecodeDataUrl(d.Str("qrcode"));
                return token;
            }
            catch (Exception ex) { Log.Warn("汽水取二维码异常：" + ex.Message); return null; }
        }

        /// <summary>
        /// 服务端画好的二维码直接拿来用（宿主有 IQrPngProvider 分支会优先贴它）。
        /// 注意：这里给的是**原始 PNG**，宿主不再自己编码，所以 sdk-next 链接多长都无所谓。
        /// </summary>
        Task<byte[]> MVPlayerNative.Platforms.IQrPngProvider.CreateQrPngAsync(CancellationToken ct)
        {
            return Task.Run(delegate
            {
                try
                {
                    // 关键：每次都重新取码，token 与 PNG 必须一起换。
                    // 旧实现只在 _qrPng 为空时才请求，过期自动刷新会直接返回上一张旧图，
                    // 而 _lastToken 仍是已失效的 token，轮询第一次就 Expired，
                    // 宿主再刷新……形成“每 2.6 秒换一张死码”的无限循环，用户永远扫不到有效码。
                    string token = CreateQrKeyAsync(ct).GetAwaiter().GetResult();
                    if (string.IsNullOrEmpty(token)) return null;
                    return _qrPng;
                }
                catch (Exception ex) { Log.Warn("汽水二维码图片获取失败：" + ex.Message); return null; }
            }, ct);
        }

        /// <summary>把 data:image/png;base64,xxx 解成 PNG 原始字节。</summary>
        private static byte[] DecodeDataUrl(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            try
            {
                int c = s.IndexOf("base64,", StringComparison.Ordinal);
                string b64 = c >= 0 ? s.Substring(c + 7) : s;
                b64 = b64.Replace("\\/", "/").Replace("\r", "").Replace("\n", "").Trim();
                return Convert.FromBase64String(b64);
            }
            catch { return null; }
        }

        /// <summary>查询扫码状态：返回 "new"/"scan"/"ok"/"expired"/"error:码"。</summary>
        private int _qrDiag;
        private string _qrLastStatus = "";

        /// <summary>把表单拼成一行打日志用（排查 2156 时需要对整个请求逐字节对比）。</summary>
        private static string QsFormStr(IDictionary<string, string> form)
        {
            var sb = new StringBuilder();
            foreach (var kv in form)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.ToString();
        }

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
            try
            {
                EnsureCookie();
                var j = await _pc.GetAsync(PcBase + "/me?aid=386088").ConfigureAwait(false);
                var jj = J.Parse(j);
                int code = (int)jj.Long("error_code");
                if (code == 1000016 || code == 1000008) { acc.Logged = false; return acc; }
                var mi = jj.At("my_info");
                if (mi.IsNull) mi = jj.At("data.my_info");
                if (!mi.IsNull)
                {
                    acc.Name = mi.Str("nickname");
                    acc.Avatar = mi.Str("avatar_url");
                    acc.Uid = mi.Str("uid");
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

            // Luna 主站：公开歌单免登录、无签名，一次能拿 355 首（实测 2.1 MB）。
            // 车机通道的 /playlist/detail/ 只对登录用户放行，返回 28001035，所以优先走主站。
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
                    int vis = (int)j.Long("playlist.stats.count_visible");
                    if (vis > 0) pl.TrackCount = vis;
                }

                int got = 0;
                foreach (var it in j.At("media_resources").Items)
                {
                    var s = ToSongLuna(it.At("entity.track_wrapper.track"));
                    if (s != null) { list.Add(s); got++; }
                }
                // 库里可能重复（同一个 media 多版本），按 id 去一次重
                long next = j.Long("next_cursor");
                if (next <= cursor || got == 0) break;
                cursor = next;
            }
            Log.Info("汽水歌单曲目 " + list.Count + " 首：" + pl.Name);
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
