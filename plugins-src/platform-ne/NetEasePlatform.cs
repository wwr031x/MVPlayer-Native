// 网易云音乐（ne）—— weapi 双层 AES + RSA 裸模幂，全部按 api-spec.md §3 实现。
using System;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public sealed class NetEasePlatform : IPlatform, IQrLoginProvider, IRecommendProvider, IDailySource, IAccountRefresher, MVPlayerNative.Platforms.ILogoutAware
    {
        private const string BaseUrl = "https://music.163.com";
        private const string Referer = "https://music.163.com/";
        private const string PresetKey = "0CoJUm6Qyw8W8jud";
        private const string IvText = "0102030405060708";
        private const string ModulusHex =
            "00e0b509f6259df8642dbc35662901477df22677ec152b5ff68ace615bb7b725152b3ab17a876aea8a5aa76d2e417629ec4ee341f56135fccf695280104e0312ecbda92557c93870114af6c9d05c4f7f0c3685b7a46bee255932575cce10b424d813cfe4875d3e82047b97ddef52741d546b8e289dc6935b3ece0462db0a22b8e7";

        private static readonly BigInteger Modulus = ParseHexBE(ModulusHex);
        private static readonly BigInteger Exponent = new BigInteger(new byte[] { 0x01, 0x00, 0x01, 0x00 });

        private readonly NetSession _net;
        private readonly Settings _st;

        public NetEasePlatform(Settings st)
        {
            _st = st;
            _net = Net.NetEase;
            try
            {
                _net.Cookies.SetCookies(new Uri(BaseUrl), "os=pc; appver=2.9.7; channel=netease; __remember_me=true");
            }
            catch { }
        }

        public string Src { get { return MVPlayerNative.Core.Src.NetEase; } }

        private string _loadedCookie;

        /// <summary>
        /// 每个请求前把 settings 里存的 cookie 灌回 NetSession。
        /// 少了这一步，程序重启后所有网易云请求都是"未登录"状态：
        /// 日推会退回匿名泛化推荐池（一堆和你口味无关的歌）、账号信息拿不到，
        /// 而界面上因为 settings 里 logged=true 还显示着"已登录"。
        /// </summary>
        private void EnsureCookie()
        {
            var acc = _st == null ? null : _st.GetAccount(MVPlayerNative.Core.Src.NetEase);
            string raw = acc == null ? "" : (acc.Cookie ?? "");
            if (string.IsNullOrEmpty(raw) || raw == _loadedCookie) return;
            try
            {
                _net.LoadCookies(raw.Trim(), "music.163.com");
                _loadedCookie = raw;
            }
            catch (Exception ex) { Log.Warn("网易云 cookie 加载失败：" + ex.Message); }
        }

        /// <summary>用户退出登录：清掉内存里的 Cookie 与缓存标记，避免刷新时又带着旧登录态。</summary>
        public void OnLoggedOut()
        {
            _loadedCookie = null;
            _net.ClearCookies();
            try { _net.Cookies.SetCookies(new Uri(BaseUrl), "os=pc; appver=2.9.7; channel=netease; __remember_me=true"); } catch { }
        }

        // ------------------------------------------------------------ 加密

        private static BigInteger ParseHexBE(string hex)
        {
            if (hex.Length % 2 == 1) hex = "0" + hex;
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring((bytes.Length - 1 - i) * 2, 2), 16);
            return new BigInteger(bytes);
        }

        private static string Aes(string text, string key)
        {
            using (var aes = new AesManaged())
            {
                aes.KeySize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = Encoding.UTF8.GetBytes(key);
                aes.IV = Encoding.UTF8.GetBytes(IvText);
                using (var enc = aes.CreateEncryptor())
                {
                    var data = Encoding.UTF8.GetBytes(text);
                    return Convert.ToBase64String(enc.TransformFinalBlock(data, 0, data.Length));
                }
            }
        }

        // ===== eapi：App 端那套加密 =====
        // 前因：weapi/明文的 /discovery/recommend/songs 都只返回「新歌推荐」那 30 首，
        // 拿不到手机 App 里那份个性化每日推荐。App 用的是 /eapi/ 这条路：
        //   params = AES-128-ECB( path + "-36cd479b6b5-" + json + "-36cd479b6b5-" +
        //                         md5("nobody"+path+"use"+json+"md5forencrypt") , "e82ckenh8dichen8" )
        // 结果按 hex 传（不是 base64），并且 cookie 要带 os=android / appver 等。
        private const string EapiKey = "e82ckenh8dichen8";
        private const string EapiSep = "-36cd479b6b5-";
        // eapi 的设备标识：每次运行随机生成一个 32 位 hex，够用（服务端只拿它做串号）
        private readonly string _eapiDevice = Guid.NewGuid().ToString("N");

        private static string Md5Hex(string text)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                var b = md5.ComputeHash(Encoding.UTF8.GetBytes(text));
                var sb = new StringBuilder(b.Length * 2);
                for (int i = 0; i < b.Length; i++) sb.Append(b[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static string EapiAes(string text)
        {
            using (var aes = new AesManaged())
            {
                aes.KeySize = 128;
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = Encoding.UTF8.GetBytes(EapiKey);
                using (var enc = aes.CreateEncryptor())
                {
                    var data = Encoding.UTF8.GetBytes(text);
                    var outb = enc.TransformFinalBlock(data, 0, data.Length);
                    var sb = new StringBuilder(outb.Length * 2);
                    for (int i = 0; i < outb.Length; i++) sb.Append(outb[i].ToString("x2"));
                    return sb.ToString();
                }
            }
        }

        private async Task<J> EapiJsonAsync(string path, Dictionary<string, object> payload,
            CancellationToken ct = default(CancellationToken))
        {
            EnsureCookie();
            // eapi 的 payload 里必须塞一个 header 对象：服务端会先看 os 决定走哪套推荐。
            // 只带 os=pc 时 /discovery/recommend/songs 返回的是「新歌推荐」那 30 首；
            // 声明成 android 才会给手机 App 那份个性化日推。
            var hdrObj = new Dictionary<string, object>();
            hdrObj["os"] = "android";
            hdrObj["appver"] = "8.9.70";
            hdrObj["osver"] = "13";
            hdrObj["deviceId"] = _eapiDevice;
            hdrObj["requestId"] = _eapiDevice;
            hdrObj["channel"] = "netease";
            hdrObj["mobilename"] = "Android";
            hdrObj["resolution"] = "1920x1080";
            hdrObj["versioncode"] = "140";
            hdrObj["buildver"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            if (payload == null) payload = new Dictionary<string, object>();
            payload["header"] = hdrObj;
            string json = J.ToJson(payload);
            string digest = Md5Hex("nobody" + path + "use" + json + "md5forencrypt");
            string raw = path + EapiSep + json + EapiSep + digest;
            string enc = EapiAes(raw);
            var form = new Dictionary<string, string> { { "params", enc } };
            var hdr = new Dictionary<string, string>();
            hdr["Origin"] = "https://music.163.com";
            hdr["Referer"] = "https://music.163.com/";
            string url = BaseUrl + "/eapi" + path;
            string text = await _net.PostFormAsync(url, form, Referer, hdr, null, ct).ConfigureAwait(false);
            var j = J.Parse(text);
            long code = j.Long("code");
            if (!j.IsNull && j.At("code") != null && !j.At("code").IsNull && code != 200 && code != 800 && code != 0)
                throw new Exception("网易云接口返回 code=" + code);
            return j;
        }

        private static string RsaEncrypt(string text)        {
            // 网易云是「裸模幂」：明文 = secret 反转后的字节（大端），c = m^65537 mod N，输出定长 256 hex。
            // .NET 的 BigInteger(byte[]) 按小端解释，所以这里要先把大端字节序倒过来再补 0。
            var rev = new string(text.Reverse().ToArray());
            var be = Encoding.UTF8.GetBytes(rev);
            var le = new byte[be.Length];
            for (int i = 0; i < be.Length; i++) le[i] = be[be.Length - 1 - i];
            var arr = new byte[le.Length + 1];        // 末尾补 0 → BigInteger 视为正数
            Array.Copy(le, arr, le.Length);
            var m = new BigInteger(arr);
            var c = BigInteger.ModPow(m, Exponent, Modulus);
            var hex = c.ToString("x");
            if (hex.Length > 256) hex = hex.Substring(hex.Length - 256);
            return hex.PadLeft(256, '0');
        }

        private static string RandHex()
        {
            var b = new byte[8];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            var sb = new StringBuilder(16);
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        private async Task<string> WeapiAsync(string path, Dictionary<string, object> payload, CancellationToken ct)
        {
            EnsureCookie();
            string csrf = "";
            try { csrf = _net.GetCookieValue("music.163.com", "__csrf") ?? ""; } catch { }
            payload["csrf_token"] = csrf;

            string secret = RandHex();
            string p1 = Aes(J.ToJson(payload), PresetKey);
            string p2 = Aes(p1, secret);
            string enc = RsaEncrypt(secret);

            var form = new Dictionary<string, string> { { "params", p2 }, { "encSecKey", enc } };
            string url = BaseUrl + path + (path.IndexOf('?') >= 0 ? "&" : "?") + "csrf_token=" + Uri.EscapeDataString(csrf);
            return await _net.PostFormAsync(url, form, Referer, null, null, ct).ConfigureAwait(false);
        }

        private async Task<J> WeapiJsonAsync(string path, Dictionary<string, object> payload, CancellationToken ct)
        {
            var text = await WeapiAsync(path, payload, ct).ConfigureAwait(false);
            var j = J.Parse(text);
            long code = j.Long("code");
            if (!j.IsNull && j.At("code") != null && !j.At("code").IsNull && code != 200 && code != 800 && code != 0)
                throw new Exception("网易云接口返回 code=" + code + " " + j.Str("message"));
            return j;
        }

        // ------------------------------------------------------------ 搜索

        public async Task<List<Song>> SearchAsync(string keyword, int limit, CancellationToken ct)
        {
            var list = new List<Song>();
            if (string.IsNullOrEmpty(keyword)) return list;
            if (limit <= 0) limit = 30;

            var payload = new Dictionary<string, object>
            {
                { "s", keyword }, { "type", 1 }, { "limit", limit }, { "offset", 0 }, { "total", true }
            };
            J j = null;
            try { j = await WeapiJsonAsync("/weapi/cloudsearch/pc", payload, ct).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("网易云搜索失败：" + ex.Message); return list; }

            Log.Info("[ne] cloudsearch code=" + j.Long("code") + " songs=" + j.At("result.songs").Count
                     + " songCount=" + j.Long("result.songCount"));

            foreach (var it in j.At("result.songs").Items)
            {
                var s = ToSong(it);
                if (s != null) list.Add(s);
            }
            return list;
        }

        private static Song ToSong(J s)
        {
            if (s.IsNull) return null;
            var song = new Song();
            song.Source = MVPlayerNative.Core.Src.NetEase;
            song.Id = s.Str("id");
            if (string.IsNullOrEmpty(song.Id)) return null;
            song.Name = s.Str("name");

            var ar = s.At("ar").Count > 0 ? "ar" : "artists";
            song.Artists = s.StrList(ar, "name");
            var al = s.At("al").IsNull ? s.At("album") : s.At("al");
            song.Album = al.Str("name");
            song.AlbumId = al.Str("id");
            song.PicUrl = al.Str("picUrl");
            if (string.IsNullOrEmpty(song.PicUrl)) song.PicUrl = s.Str("picUrl");
            song.DurationMs = (int)s.Long("dt");
            if (song.DurationMs <= 0) song.DurationMs = (int)s.Long("duration");
            song.Fee = (int)s.Long("fee");
            song.MediaMid = song.Id;
            return song;
        }

        // ------------------------------------------------------------ 播放地址

        private static string[] NeLevels(string wanted)
        {
            if (wanted == "standard") return new[] { "standard", "higher", "exhigh" };
            if (wanted == "higher") return new[] { "exhigh", "higher", "standard" };
            // auto/lossless 都从最高档往下试：非会员会被服务端自动降级成当前账号可用的最高档，
            // 会员则能真正拿到无损 / Hi-Res / 臻品母带。
            return new[] { "jymaster", "hires", "lossless", "exhigh", "higher", "standard" };
        }

        private static Dictionary<string, object> NeUrlPayload(string songId, string level, string encode)
        {
            return new Dictionary<string, object>
            {
                { "ids", "[" + songId + "]" },
                { "level", level },
                { "encodeType", encode }
            };
        }

        private void ApplyNeUrl(Song song, string url, J d, string requestedLevel, string requestedEncode)
        {
            song.StreamUrl = url;
            song.Referer = Referer;
            song.Cookie = SafeDump();

            bool trial = !d.At("freeTrialInfo").IsNull;
            double br = d.Dbl("br");
            string actualLevel = d.Str("level");
            if (string.IsNullOrEmpty(actualLevel)) actualLevel = requestedLevel;
            string type = d.Str("type");

            if (trial)
            {
                song.Quality = "试听 30 秒";
            }
            else
            {
                string label = actualLevel;
                if (br > 0) label += " · " + ((int)(br / 1000)) + "k";
                if (!string.IsNullOrEmpty(type)) label += " " + type.ToUpperInvariant();
                song.Quality = label;
            }
            Log.Info("[ne] 取流 level=" + requestedLevel + " encode=" + requestedEncode
                     + " → 实际=" + actualLevel + (br > 0 ? " " + ((int)(br / 1000)) + "k" : "")
                     + (string.IsNullOrEmpty(type) ? "" : " " + type) + (trial ? "（试听）" : ""));
        }

        public async Task<bool> ResolvePlayUrlAsync(Song song, CancellationToken ct)
        {
            if (song == null || string.IsNullOrEmpty(song.Id)) return false;
            if (!string.IsNullOrEmpty(song.StreamUrl)) return true;

            string[] levels = NeLevels(song.WantedLevel);
            // encodeType=flac 在非会员账号上会降级成 MP3（exhigh 可拿到 320k MP3，高于 aac 的 256k）；
            // 会员账号请求 lossless/hires 时则返回真正的 FLAC。每个档位先 flac、无地址再退回 aac。
            string[] encodes = { "flac", "aac" };
            string trialUrl = null, trialLevel = null, trialEncode = null;
            J trialData = null;

            foreach (var level in levels)
            {
                foreach (var encode in encodes)
                {
                    if (ct.IsCancellationRequested) return false;

                    // 取播放地址优先走 eapi：标准 weapi 对会员曲目经常回 null url（表现为"整首都需要 VIP"），
                    // 而 eapi 带 deviceId/requestId 才是 App 真正用的那条路。eapi 失败再退回 weapi。
                    bool eapiGotUrl = false;
                    try
                    {
                        var je = await EapiJsonAsync("/api/song/enhance/player/url/v1",
                            NeUrlPayload(song.Id, level, encode), ct).ConfigureAwait(false);
                        var de = je.At("data.0");
                        if (de != null && !de.IsNull)
                        {
                            string ue = de.Str("url");
                            if (!string.IsNullOrEmpty(ue))
                            {
                                eapiGotUrl = true;
                                if (!de.At("freeTrialInfo").IsNull)
                                {
                                    if (trialUrl == null) { trialUrl = ue; trialData = de; trialLevel = level; trialEncode = encode; }
                                    break;   // 这一档只给试听，不再重复试 aac / weapi
                                }
                                ApplyNeUrl(song, ue, de, level, encode);
                                return true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (ct.IsCancellationRequested) return false;
                        Log.Warn("网易云 eapi 取地址失败：" + ex.Message);
                    }
                    if (eapiGotUrl) continue;

                    string text = null;
                    try
                    {
                        text = await WeapiAsync("/weapi/song/enhance/player/url/v1",
                            NeUrlPayload(song.Id, level, encode), ct).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        if (ct.IsCancellationRequested) return false;
                        Log.Warn("网易云取地址失败：" + ex.Message);
                    }
                    if (string.IsNullOrEmpty(text)) continue;

                    var j = J.Parse(text);
                    var d0 = j.At("data.0");
                    string url = d0.Str("url");
                    if (string.IsNullOrEmpty(url)) continue;

                    if (!d0.At("freeTrialInfo").IsNull)
                    {
                        if (trialUrl == null) { trialUrl = url; trialData = d0; trialLevel = level; trialEncode = encode; }
                        continue;
                    }
                    ApplyNeUrl(song, url, d0, level, encode);
                    return true;
                }
            }

            // 全档位都只有试听片段时，保留最佳的那条试听地址（不把它当成完整歌曲）。
            if (!string.IsNullOrEmpty(trialUrl) && trialData != null)
            {
                ApplyNeUrl(song, trialUrl, trialData, trialLevel, trialEncode);
                return true;
            }
            return false;
        }

        private string SafeDump()
        {
            try { return _net.DumpCookies("music.163.com") ?? ""; } catch { return ""; }
        }

        // ------------------------------------------------------------ 歌词

        public async Task<string> GetLyricAsync(Song song, CancellationToken ct)
        {
            if (song == null || string.IsNullOrEmpty(song.Id)) return null;
            var payload = new Dictionary<string, object>
            {
                { "id", song.Id }, { "lv", -1 }, { "kv", -1 }, { "tv", -1 }, { "rv", -1 }
            };
            string text;
            try { text = await WeapiAsync("/weapi/song/lyric", payload, ct).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("网易云歌词失败：" + ex.Message); return null; }
            var j = J.Parse(text);
            if (j.Bool("nolyric")) return "";
            string lrc = j.Str("lrc.lyric");
            string tly = j.Str("tlyric.lyric");
            if (string.IsNullOrEmpty(lrc)) return null;
            return string.IsNullOrEmpty(tly) ? lrc : lrc + "\n<<<TRANS>>>\n" + tly;
        }

        // ------------------------------------------------------------ 歌单

        public async Task<List<Playlist>> GetMyPlaylistsAsync(CancellationToken ct)
        {
            var list = new List<Playlist>();
            var acc = GetAccount();
            if (acc == null || !acc.Logged) return list;
            EnsureCookie();
            string uid = acc != null ? acc.Uid : "";

            // 老账号可能只持久化了 Cookie、UID 字段为空；歌单接口必须带 uid。
            // 先补一次账号资料，成功后 FetchAccountAsync 会把 UID/Cookie 一起落盘。
            if (string.IsNullOrEmpty(uid))
            {
                Log.Info("[ne] 我的歌单：本地 UID 为空，先刷新账号资料");
                var fresh = await FetchAccountAsync(ct).ConfigureAwait(false);
                if (fresh != null && fresh.Logged) uid = fresh.Uid;
            }
            if (string.IsNullOrEmpty(uid))
            {
                Log.Warn("[ne] 我的歌单跳过：仍未取得 UID；若 Cookie 已过期请重新扫码或粘贴 Cookie");
                return list;
            }

            var payload = new Dictionary<string, object>
            {
                { "uid", uid }, { "limit", 100 }, { "offset", 0 }, { "includeVideo", true }
            };
            J j;
            try { j = await WeapiJsonAsync("/weapi/user/playlist", payload, ct).ConfigureAwait(false); }
            catch (Exception ex)
            {
                Log.Warn("网易云我的歌单失败：" + ex.Message);
                if (IsLoginExpiredError(ex.Message)) MarkAccountExpired("歌单接口返回未登录：" + ex.Message);
                return list;
            }

            foreach (var p in j.At("playlist").Items)
            {
                var pl = new Playlist();
                pl.Source = MVPlayerNative.Core.Src.NetEase;
                pl.Id = p.Str("id");
                pl.Name = p.Str("name");
                pl.PicUrl = p.Str("coverImgUrl");
                pl.TrackCount = (int)p.Long("trackCount");
                pl.Creator = p.Str("creator.nickname");
                pl.Kind = "mine";
                // specialType=5 是网易云自动生成的「我喜欢的音乐」，单独标出来放到最前面，
                // 否则它混在创建的歌单里，序号和「喜欢」语义都看不出来
                if (p.Long("specialType") == 5)
                {
                    pl.Kind = "fav";
                    pl.Sub = "喜欢";
                    if (string.IsNullOrEmpty(pl.Name)) pl.Name = "我喜欢的音乐";
                    list.Insert(0, pl);
                    continue;
                }
                if (!string.IsNullOrEmpty(pl.Id)) list.Add(pl);
            }
            Log.Info("[ne] 我的歌单 " + list.Count + " 个（uid=" + uid + "，接口返回 " + j.At("playlist").Count + " 条）");
            return list;
        }

        /// <summary>每日推荐歌曲（登录后才有，服务端每天换一批）。</summary>
        public async Task<List<Song>> GetDailySongsAsync(CancellationToken ct)
        {
            var list = new List<Song>();
            var accd = GetAccount();
            if (accd == null || !accd.Logged) return list;
            EnsureCookie();
            // 日推是登录态内容，缓存 key 带上 uid，换账号不会串
            var neAcc = GetAccount();
            string dailyKey = neAcc != null && !string.IsNullOrEmpty(neAcc.Uid) ? ("ne:" + neAcc.Uid) : MVPlayerNative.Core.Src.NetEase;
            // uid 拿不到时（实测这个账号就是：登录态只有 cookie、userId 为空）退化成固定 key "ne"。
            // 否则 dailyKey=null 会让日推缓存整体失效，每次冷启动都重新等 3~4s 的接口。
            List<Song> cachedDaily = HomeCache.LoadDaily(dailyKey);
            if (cachedDaily != null && cachedDaily.Count > 0) return cachedDaily;
            // 兼容更早版本写下的文件名（那时 key 还是 "ne"）：读到就顺手迁到带 uid 的新 key，
            // 否则老缓存永远读不到，每次冷启动都要重新走 3~4s 的接口。
            {
                List<Song> legacy = HomeCache.LoadDaily(MVPlayerNative.Core.Src.NetEase);
                if (legacy != null && legacy.Count > 0)
                {
                    HomeCache.SaveDaily(dailyKey, legacy);
                    return legacy;
                }
            }
            var payload = new Dictionary<string, object>
            {
                { "offset", 0 }, { "limit", 200 }, { "total", true }
            };
            // 依次试三个接口，取第一个真的有内容的。
            // 实测：v1 在这个账号上返回空数组；v3 的 data.dailySongs 是「推荐池」（跟手机 App 的
            // 每日推荐内容完全不同）；v2 才是 App「每日推荐」用的那个。
            J arr = null;
            J eapiArr = null;
            // 原来这里先走 eapi（实测 3.1s），但 eapi 给的其实是"推荐池/新歌推荐"，
            // 真正的每日推荐是下面带 realIP 的明文 /api/v2（一个请求就到）。
            // 所以 eapi 从主路挪到明文+weapi 都失败之后的兜底（见下方）。
            // 明文 /api/ 通道：v2 是真·每日推荐（weapi 版要会员，明文这版可能不要），
            // v3 的 data.dailySongs 是"推荐池"，只当兜底
            try
            {
                string csrf0 = "";
                try { csrf0 = _net.GetCookieValue("music.163.com", "__csrf") ?? ""; } catch { }
                var hdr0 = new Dictionary<string, string>();
                hdr0["Origin"] = "https://music.163.com";
                hdr0["X-Real-IP"] = "116.25.146.177";
                hdr0["X-Forwarded-For"] = "116.25.146.177";
                var form0 = new Dictionary<string, string>();
                form0["realIP"] = "116.25.146.177";
                form0["offset"] = "0";
                form0["limit"] = "200";
                form0["total"] = "true";
                string[] plains = new string[] {
                    "/api/v2/discovery/recommend/songs",
                    "/api/v3/discovery/recommend/songs"
                };
                for (int pi = 0; pi < plains.Length; pi++)
                {
                    try
                    {
                        string plain = await _net.PostFormAsync(
                            BaseUrl + plains[pi] + "?csrf_token=" + Uri.EscapeDataString(csrf0),
                            form0, Referer, hdr0).ConfigureAwait(false);
                        var jp = J.Parse(plain);
                        J cp = jp.At("recommend");
                        if (cp == null || cp.IsNull || cp.Count == 0) cp = jp.At("data.recommend");
                        if (cp == null || cp.IsNull || cp.Count == 0) cp = jp.At("data.dailySongs");
                        Log.Info("[ne] 明文 " + plains[pi] + "：code=" + jp.Long("code")
                                 + " recommend=" + jp.At("recommend").Count
                                 + " data.recommend=" + jp.At("data.recommend").Count
                                 + " dailySongs=" + jp.At("data.dailySongs").Count);
                        // 只有 v2 的结果直接采用（那是真日推）；v3 只当兜底
                        if (cp != null && !cp.IsNull && cp.Count > 0)
                        {
                            if (pi == 0) { arr = cp; break; }
                            if (eapiArr == null) eapiArr = cp;
                        }
                    }
                    catch (Exception ex2) { Log.Warn("网易云明文 " + plains[pi] + " 失败：" + ex2.Message); }
                }
            }
            catch (Exception ex) { Log.Warn("网易云明文日推失败：" + ex.Message); }
            string[] paths = new string[] {
                "/weapi/v1/discovery/recommend/songs",
                "/weapi/v2/discovery/recommend/songs",
                "/weapi/v3/discovery/recommend/songs"
            };
            for (int k = 0; k < paths.Length && (arr == null || arr.IsNull || arr.Count == 0); k++)
            {
                Log.Info("[ne] 尝试日推接口 " + paths[k]);
                try
                {
                    // v1 不接受 offset/limit（会被当成非法参数静默返回空数组），
                    // 但 realIP 必须带 —— 日推是按 IP 定位的
                    var pv = paths[k].IndexOf("/v1/") >= 0
                        ? new Dictionary<string, object> { { "realIP", "116.25.146.177" } }
                        : payload;
                    var jk = await WeapiJsonAsync(paths[k], pv, ct).ConfigureAwait(false);
                    J cand = jk.At("recommend");
                    if (cand == null || cand.IsNull || cand.Count == 0) cand = jk.At("data.recommend");
                    if (cand == null || cand.IsNull || cand.Count == 0) cand = jk.At("data.dailySongs");
                    Log.Info("[ne] 日推 " + paths[k] + "：code=" + jk.Long("code")
                             + " recommend=" + jk.At("recommend").Count
                             + " data.recommend=" + jk.At("data.recommend").Count
                             + " dailySongs=" + jk.At("data.dailySongs").Count);
                    if (cand != null && !cand.IsNull && cand.Count > 0) { arr = cand; break; }
                }
                catch (Exception ex) { Log.Warn("网易云日推 " + paths[k] + " 失败：" + ex.Message); }
            }
            // eapi 兜底：手机 App 那条路（3.1s 起，内容可能是"新歌推荐"），只在明文和 weapi 全挂时才走
            if ((arr == null || arr.IsNull || arr.Count == 0) && eapiArr == null)
            {
                try
                {
                    var je = await EapiJsonAsync("/api/v3/discovery/recommend/songs",
                        new Dictionary<string, object> { { "offset", 0 }, { "limit", 200 }, { "total", true } }, ct).ConfigureAwait(false);
                    J ce = je.At("data.dailySongs");
                    if (ce == null || ce.IsNull || ce.Count == 0) ce = je.At("recommend");
                    Log.Info("[ne] eapi 兜底日推：code=" + je.Long("code")
                             + " dailySongs=" + je.At("data.dailySongs").Count + " recommend=" + je.At("recommend").Count);
                    if (ce != null && !ce.IsNull && ce.Count > 0) eapiArr = ce;
                }
                catch (Exception ex) { Log.Warn("网易云 eapi 兜底日推失败：" + ex.Message); }
            }
            // weapi 三条都没拿到时，回退到 eapi 的结果（可能是"新歌推荐"那批，
            // 但总比主页空着好；用户能从歌名看出这是兜底数据）
            if ((arr == null || arr.IsNull || arr.Count == 0) && eapiArr != null) arr = eapiArr;
            if (arr == null) { Log.Warn("网易云每日推荐歌曲：三个接口都没拿到数据"); return list; }
            int raw = arr == null ? 0 : arr.Count;
            if (arr == null || arr.IsNull || arr.Count == 0)
            {
                Log.Warn("网易云每日推荐歌曲为空");
                return list;
            }
            foreach (var s in arr.Items)
            {
                var song = ToSong(s);
                if (song != null) list.Add(song);
            }
            // 打前几首的歌名，方便和手机 App 的「每日推荐」对比内容是否正确
            string head = "";
            for (int i = 0; i < list.Count && i < 5; i++) head += (i > 0 ? " / " : "") + list[i].Name;
            Log.Info("网易云每日推荐歌曲 " + list.Count + " 首（原始 " + raw + " 条）：" + head);
            if (list.Count > 0) HomeCache.SaveDaily(dailyKey, list);
            return list;
        }

        /// <summary>每日推荐歌单（登录专属；失败由调用方降级到热门推荐）。</summary>
        public async Task<List<Playlist>> GetDailyPlaylistsAsync(CancellationToken ct)
        {
            var list = new List<Playlist>();
            J j;
            try { j = await WeapiJsonAsync("/weapi/v1/discovery/recommend/resource", new Dictionary<string, object>(), ct).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("网易云每日推荐歌单失败：" + ex.Message); return list; }

            foreach (var p in j.At("recommend").Items)
            {
                var pl = new Playlist();
                pl.Source = MVPlayerNative.Core.Src.NetEase;
                pl.Id = p.Str("id");
                pl.Name = p.Str("name");
                pl.PicUrl = p.Str("picUrl");
                pl.TrackCount = (int)p.Long("trackCount");
                pl.Creator = "每日推荐";
                pl.Kind = "daily";
                if (!string.IsNullOrEmpty(pl.Id)) list.Add(pl);
            }
            Log.Info("网易云每日推荐歌单 " + list.Count + " 个");
            return list;
        }

        /// <summary>免登录的热门推荐歌单，给主页兜底用（没登录也有一点内容可看）。</summary>
        public async Task<List<Playlist>> GetRecommendedPlaylistsAsync(int limit, CancellationToken ct)
        {
            var list = new List<Playlist>();
            var payload = new Dictionary<string, object>
            {
                { "limit", limit <= 0 ? 12 : limit }, { "total", true }, { "n", 1000 }
            };
            J j;
            try { j = await WeapiJsonAsync("/weapi/personalized/playlist", payload, ct).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("网易云推荐歌单失败：" + ex.Message); return list; }

            foreach (var p in j.At("result").Items)
            {
                var pl = new Playlist();
                pl.Source = MVPlayerNative.Core.Src.NetEase;
                pl.Id = p.Str("id");
                pl.Name = p.Str("name");
                pl.PicUrl = p.Str("picUrl");
                pl.TrackCount = (int)p.Long("trackCount");
                pl.Creator = p.Str("creator.nickname");
                pl.Kind = "search";
                if (!string.IsNullOrEmpty(pl.Id)) list.Add(pl);
            }
            return list;
        }

        public async Task<List<Song>> GetTracksAsync(Playlist pl, CancellationToken ct)
        {
            var list = new List<Song>();
            if (pl == null || string.IsNullOrEmpty(pl.Id)) return list;
            List<Song> cached = HomeCache.LoadTracks(MVPlayerNative.Core.Src.NetEase, pl.Id);
            if (cached != null && cached.Count > 0) return cached;
            var payload = new Dictionary<string, object> { { "id", pl.Id }, { "n", 1000 }, { "s", 8 } };
            J j;
            try { j = await WeapiJsonAsync("/weapi/v6/playlist/detail", payload, ct).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("网易云歌单详情失败：" + ex.Message); return list; }

            var plNode = j.At("playlist");
            string name = plNode.Str("name");
            if (!string.IsNullOrEmpty(name)) pl.Name = name;

            foreach (var it in plNode.At("tracks").Items)
            {
                var s = ToSong(it);
                if (s != null) list.Add(s);
            }
            if (list.Count > 0) HomeCache.SaveTracks(MVPlayerNative.Core.Src.NetEase, pl.Id, list);
            return list;
        }

        // ------------------------------------------------------------ 账号

        public Account GetAccount()
        {
            return _st == null ? null : _st.GetAccount(MVPlayerNative.Core.Src.NetEase);
        }

        /// <summary>网易云会员等级是数字，界面上显示成中文数字（1→壹 … 10→拾）。</summary>
        private static string VipLevelCn(int lv)
        {
            string[] cn = { "", "壹", "贰", "叁", "肆", "伍", "陆", "柒", "捌", "玖", "拾" };
            if (lv <= 0) return "";
            return "·" + (lv < cn.Length ? cn[lv] : lv.ToString());
        }

        public async Task<Account> FetchAccountAsync(CancellationToken ct)
        {
            EnsureCookie();

            string text;
            try
            {
                text = await WeapiAsync("/weapi/w/nuser/account/get", new Dictionary<string, object>(), ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn("网易云账号请求失败：" + ex.Message);
                if (IsLoginExpiredError(ex.Message)) MarkAccountExpired(ex.Message);
                return null;
            }

            J j;
            try { j = J.Parse(text); }
            catch (Exception ex)
            {
                Log.Warn("网易云账号响应解析失败：" + ex.Message);
                return null;
            }

            long code = j.Long("code");
            string message = j.Str("message");
            if (code != 200)
            {
                Log.Warn("网易云账号接口 code=" + code + " message=" + message);
                if (code == 301 || IsLoginExpiredMessage(message)) MarkAccountExpired("code=" + code + " " + message);
                return null;
            }

            var p = j.At("profile");
            if (p.IsNull)
            {
                // code=200 但没有 profile，可能是风控/临时空响应；不能直接把旧登录态打成过期。
                Log.Warn("网易云账号接口未返回 profile，保留原登录态；message=" + message);
                return null;
            }

            var old = GetAccount();
            var acc = old ?? new Account();
            acc.Source = MVPlayerNative.Core.Src.NetEase;
            acc.Logged = true;
            acc.Uid = ExtractUid(j);
            acc.Name = p.Str("nickname");
            acc.Avatar = p.Str("avatarUrl");
            // 会员状态：网易云 profile.vipType 11 = 黑胶SVIP、10 = 黑胶VIP、0 = 普通
            // 光看 vipType 不够（有些账号 vipType 为 0 但有 vipRights），再兜一层权益判断
            long vipType = p.Long("vipType");
            int vipLevel = (int)p.Long("vipLevel");
            bool hasRights = p.At("vipRights").Count > 0;
            Log.Info("网易云会员：vipType=" + vipType + " vipLevel=" + vipLevel + " vipRights=" + p.At("vipRights").Count
                     + " uid=" + (string.IsNullOrEmpty(acc.Uid) ? "(空)" : "有"));
            if (vipType >= 11) acc.Note = vipLevel > 0 ? ("黑胶SVIP" + VipLevelCn(vipLevel)) : "黑胶SVIP";
            else if (vipType >= 10 || hasRights) acc.Note = vipLevel > 0 ? ("黑胶VIP" + VipLevelCn(vipLevel)) : "黑胶VIP";
            else acc.Note = "普通用户";
            acc.Cookie = SafeDump();

            if (string.IsNullOrEmpty(acc.Uid))
            {
                // profile/会员数据能返回，说明 Cookie 仍有效；这里更可能是 UID 字段路径变化。
                // 保留 Cookie 和登录状态，避免一次字段兼容问题把用户踢去重新扫码。
                if (string.IsNullOrEmpty(acc.Note)) acc.Note = "已登录（UID 字段缺失）";
                _st.Accounts[MVPlayerNative.Core.Src.NetEase] = acc;
                _st.Save();
                Log.Warn("网易云账号资料缺少 UID，但 profile/会员数据有效；Cookie 已保留");
                return acc;
            }

            _st.Accounts[MVPlayerNative.Core.Src.NetEase] = acc;
            _st.Save();
            return acc;
        }

        private static string ExtractUid(J j)
        {
            string[] paths =
            {
                "profile.userId", "account.id", "account.userId", "userId",
                "profile.user_id", "account.user_id"
            };
            for (int i = 0; i < paths.Length; i++)
            {
                string uid = j.Str(paths[i]);
                if (!string.IsNullOrEmpty(uid) && uid != "0") return uid;
            }
            return "";
        }

        private static bool IsLoginExpiredMessage(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            return message.IndexOf("未登录", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("登录已过期", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("请先登录", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsLoginExpiredError(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            return error.IndexOf("code=301", StringComparison.OrdinalIgnoreCase) >= 0
                || IsLoginExpiredMessage(error);
        }

        private void MarkAccountExpired(string reason)
        {
            try
            {
                var acc = GetAccount();
                if (acc == null) return;
                bool wasLogged = acc.Logged;
                acc.Logged = false;
                acc.Note = "登录已过期，请重新登录";
                _st.Save();
                if (wasLogged) Log.Warn("网易云登录态已标记过期：" + reason);
            }
            catch (Exception ex)
            {
                Log.Warn("标记网易云过期状态失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------ 扫码登录

        /// <summary>
        /// 扫码登录必须走明文 /api/ 接口：weapi 会把 801/802/803 当成接口错误，
        /// 表现出来就是「扫完码授权了但还是过期」。
        /// </summary>
        // ---------------- IQrLoginProvider ----------------
        // 宿主的登录流程只认这个接口，不再依赖 NetEasePlatform 这个具体类型，
        // 这样平台才能搬到插件 dll 里。

        Task<string> IQrLoginProvider.CreateQrAsync(CancellationToken ct)
        {
            return CreateQrWithUrlAsync(ct);
        }

        private async Task<string> CreateQrWithUrlAsync(CancellationToken ct)
        {
            string key = await CreateQrKeyAsync(ct).ConfigureAwait(false);
            return "https://music.163.com/login?codekey=" + key;
        }

        async Task<QrState> IQrLoginProvider.PollQrAsync(string session, CancellationToken ct)
        {
            // session 就是 CreateQrAsync 返回的整条 URL，把 codekey 后面的 key 取出来
            string key = session ?? "";
            int idx = key.IndexOf("codekey=", StringComparison.Ordinal);
            if (idx >= 0) key = key.Substring(idx + 8);
            int code = await CheckQrAsync(key, ct).ConfigureAwait(false);
            if (code == 801) return QrState.Waiting;
            if (code == 802) return QrState.Scanned;
            if (code == 803 || code == 200) return QrState.Success;
            if (code == 800) return QrState.Expired;
            return QrState.Failed;
        }

        async Task<bool> IQrLoginProvider.LoginByCookieAsync(string cookie, CancellationToken ct)
        {
            var acc = await LoginByCookieAsync(cookie, ct).ConfigureAwait(false);
            return acc != null;
        }

        int IQrLoginProvider.PollIntervalMs { get { return 2000; } }

        // ---------------- IAccountRefresher ----------------

        Task<Account> IAccountRefresher.RefreshAccountAsync(CancellationToken ct)
        {
            return FetchAccountAsync(ct);
        }

        public async Task<string> CreateQrKeyAsync(CancellationToken ct)
        {
            var form = new Dictionary<string, string> { { "type", "1" } };
            // 主站对未登录 IP 有风控（-462「网络环境存在风险」），换 interface 域名 + 伪 IP 头通常能过
            string[] hosts = { "https://interface.music.163.com", BaseUrl };
            Exception last = null;
            foreach (var host in hosts)
            {
                try
                {
                    var hdr = new Dictionary<string, string>();
                    hdr["Origin"] = "https://music.163.com";
                    hdr["X-Real-IP"] = "116.25.146.177";
                    hdr["X-Forwarded-For"] = "116.25.146.177";
                    string text = await _net.PostFormAsync(host + "/api/login/qrcode/unikey", form, Referer, hdr).ConfigureAwait(false);
                    var j = J.Parse(text);
                    long code = j.Long("code");
                    string key = j.Str("unikey");
                    if (code == 200 && !string.IsNullOrEmpty(key)) return key;
                    last = new Exception("取二维码失败 code=" + code + " " + j.Str("message"));
                    Log.Warn("二维码接口 " + host + " 返回 code=" + code + " " + j.Str("message"));
                }
                catch (Exception ex)
                {
                    last = ex;
                    Log.Warn("二维码接口 " + host + " 异常：" + ex.Message);
                }
            }
            throw last ?? new Exception("取二维码失败");
        }

        /// <summary>轮询扫码状态：801 待扫码 / 802 已扫待确认 / 803 成功 / 800 过期。</summary>
        public async Task<int> CheckQrAsync(string key, CancellationToken ct)
        {
            var form = new Dictionary<string, string> { { "key", key }, { "type", "1" } };
            var hdr = new Dictionary<string, string> { { "Origin", BaseUrl } };
            string text = await _net.PostFormAsync(BaseUrl + "/api/login/qrcode/client/login", form, Referer, hdr).ConfigureAwait(false);
            var j = J.Parse(text);
            int code = (int)j.Long("code");
            if (code == 803 || code == 200)
            {
                // 成功：网易云会把 MUSIC_U 种在 handler 的 CookieContainer 里
                var acc = await FetchAccountAsync(ct).ConfigureAwait(false);
                if (acc != null)
                {
                    _st.Accounts[MVPlayerNative.Core.Src.NetEase] = acc;
                    _st.Save();
                    Log.Info("网易云登录成功：" + acc.Name);
                }
            }
            return code;
        }

        /// <summary>直接用 cookie 字符串登录（浏览器里复制的那种）。</summary>
        public async Task<Account> LoginByCookieAsync(string cookie, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(cookie)) return null;
            _net.LoadCookies(cookie.Trim(), "music.163.com");
            _loadedCookie = cookie.Trim();
            var acc = await FetchAccountAsync(ct).ConfigureAwait(false);
            if (acc != null && acc.Logged)
            {
                acc.Cookie = cookie.Trim();
                _st.Accounts[MVPlayerNative.Core.Src.NetEase] = acc;
                _st.Save();
                Log.Info("网易云 cookie 登录成功：" + acc.Name);
            }
            return acc;
        }
    }
}
