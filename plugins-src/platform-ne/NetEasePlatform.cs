// 网易云音乐（ne）—— weapi 双层 AES + RSA 裸模幂，全部按 api-spec.md §3 实现。
using System;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public sealed class NetEasePlatform : IPlatform, IPlaylistImportProvider, IQrLoginProvider, IRecommendProvider, IDailySource, IAccountRefresher, IPlaylistSearchProvider, MVPlayerNative.Platforms.ILogoutAware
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
        private readonly object _cookieLock = new object();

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
            if (string.IsNullOrEmpty(raw)) return;
            raw = raw.Trim();
            lock (_cookieLock)
            {
                if (raw == _loadedCookie) return;
                try
                {
                    _net.LoadCookies(raw, "music.163.com");
                    _loadedCookie = raw;
                }
                catch (Exception ex) { Log.Warn("网易云 cookie 加载失败：" + ex.Message); }
            }
        }

        /// <summary>用户退出登录：清掉内存里的 Cookie 与缓存标记，避免刷新时又带着旧登录态。</summary>
        public void OnLoggedOut()
        {
            lock (_cookieLock) { _loadedCookie = null; }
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
            // 快车道：单次 3.2s 超时、不重试（取流主循环有 12+ 次机会，重试只会白白拖长首源等待）
            string text = await NeHttp.PostFormAsync(url, form, SafeDump(), Referer, hdr, 3200, 1, ct).ConfigureAwait(false);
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
            // 快车道：单次 6s 超时、超时/5xx 再试 1 次；cookie 用容器 dump（含 os=pc 等基础 cookie 与登录 MUSIC_U）
            return await NeHttp.PostFormAsync(url, form, SafeDump(), Referer, null, 6000, 2, ct).ConfigureAwait(false);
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

        /// <summary>歌单搜索（cloudsearch type=1000，公开歌单，免登录）。</summary>
        public async Task<List<Playlist>> SearchPlaylistsAsync(string keyword, int limit, CancellationToken ct)
        {
            var list = new List<Playlist>();
            if (string.IsNullOrEmpty(keyword)) return list;
            if (limit <= 0) limit = 12;

            var payload = new Dictionary<string, object>
            {
                { "s", keyword }, { "type", 1000 }, { "limit", limit }, { "offset", 0 }, { "total", true }
            };
            J j = null;
            try { j = await WeapiJsonAsync("/weapi/cloudsearch/pc", payload, ct).ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("网易云歌单搜索失败：" + ex.Message); return list; }

            foreach (var it in j.At("result.playlists").Items)
            {
                var pl = new Playlist();
                pl.Source = MVPlayerNative.Core.Src.NetEase;
                pl.Id = it.Str("id");
                if (string.IsNullOrEmpty(pl.Id)) continue;
                pl.Name = it.Str("name");
                if (string.IsNullOrEmpty(pl.Name)) continue;
                pl.PicUrl = it.Str("coverImgUrl");
                pl.TrackCount = (int)it.Long("trackCount");
                pl.Creator = it.Str("creator.nickname");
                pl.Kind = "search";
                list.Add(pl);
                if (list.Count >= limit) break;
            }
            Log.Info("[ne] 歌单搜索 code=" + j.Long("code") + " playlists=" + list.Count);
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
                    // 而 eapi 带 deviceId/requestId 才是 App 真正用的那条路。eapi 请求异常才退回 weapi。
                    bool eapiAnswered = false;
                    try
                    {
                        var je = await EapiJsonAsync("/api/song/enhance/player/url/v1",
                            NeUrlPayload(song.Id, level, encode), ct).ConfigureAwait(false);
                        var de = je.At("data.0");
                        if (de != null && !de.IsNull)
                        {
                            eapiAnswered = true;
                            string ue = de.Str("url");
                            if (!string.IsNullOrEmpty(ue))
                            {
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
                    // eapi 正常回了 data 但 url 为空 = 这一档账号无权限/无版权，再问 weapi 只会拿到同样的空结果：
                    // 直接跳过，单次取流最坏请求数从 24 个降到 12 个（实测非会员/无版权曲经常卡满首源 4s 就是它）。
                    if (eapiAnswered) continue;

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
                    if (ct.IsCancellationRequested) break;
                    try
                    {
                        string plain = await _net.PostFormAsync(
                            BaseUrl + plains[pi] + "?csrf_token=" + Uri.EscapeDataString(csrf0),
                            form0, Referer, hdr0, null, ct).ConfigureAwait(false);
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

        // ---------------- IPlaylistImportProvider（本地收藏 → 网易云公开歌单） ----------------

        public bool IsPlaylistImportSupported { get { return true; } }

        public async Task<PlaylistImportOutcome> ImportPlaylistAsync(string playlistName, IList<Song> songs,
            Action<string> progress, CancellationToken ct)
        {
            var outcome = new PlaylistImportOutcome();
            if (songs == null || songs.Count == 0)
            {
                outcome.Message = "本地收藏是空的，先收藏几首歌再导入";
                return outcome;
            }
            var acc = GetAccount();
            if (acc == null || !acc.Logged)
            {
                outcome.Message = "请先登录网易云音乐";
                return outcome;
            }
            EnsureCookie();
            string name = string.IsNullOrWhiteSpace(playlistName)
                ? "MVPlayer 本地收藏 " + DateTime.Now.ToString("MM-dd HH:mm")
                : playlistName.Trim();
            if (name.Length > 80) name = name.Substring(0, 80);

            // 本地记录的 logged=true 可能是过期的：创建歌单前先向账号接口确认登录态，
            // 否则后面创建歌单只会收到含糊的 code=301 系统错误。确认失效时标回未登录，
            // 导入弹窗下次打开就会显示「去登录网易云」。
            if (progress != null) progress("正在确认网易云登录状态…");
            try
            {
                var chk = await WeapiJsonAsync("/weapi/w/nuser/account/get",
                    new Dictionary<string, object>(), ct).ConfigureAwait(false);
                var profile = chk.At("profile");
                if (profile == null || profile.IsNull)
                {
                    MarkAccountExpired("歌单导入前检查：账号接口未返回 profile");
                    outcome.Message = "网易云登录已失效，请先重新登录网易云后再导入";
                    return outcome;
                }
            }
            catch (Exception ex)
            {
                outcome.Message = "检查网易云登录状态失败：" + ex.Message;
                return outcome;
            }

            var wanted = new List<Song>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Song s in songs)
            {
                if (s == null) continue;
                string nm = (s.Name ?? "").Trim();
                if (nm.Length == 0) continue;
                string ar = (s.Artists != null && s.Artists.Count > 0) ? s.ArtistText : "";
                if (ar == "未知歌手") ar = "";
                string key = nm + "\u0001" + ar;
                if (!seen.Add(key)) continue;
                wanted.Add(s);
            }
            if (wanted.Count == 0)
            {
                outcome.Message = "本地收藏里没有可导入的歌曲";
                return outcome;
            }
            outcome.PlaylistName = name;

            // 网易云官方的「文字导入任务」接口目前经常直接返回 code=301 系统错误（2027-01 实测 eapi/weapi 多域名均失败），
            // 所以这里改成更稳的等价方案：逐首搜索匹配网易云歌曲 → 创建公开歌单 → 批量加入歌曲。
            var matchedIds = new List<string>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            int matchedSongs = 0;
            var missing = new List<string>();
            for (int i = 0; i < wanted.Count; i++)
            {
                if (ct.IsCancellationRequested) ct.ThrowIfCancellationRequested();
                Song s = wanted[i];
                string nm = (s.Name ?? "").Trim();
                string primaryArtist = "";
                if (s.Artists != null && s.Artists.Count > 0) primaryArtist = (s.Artists[0] ?? "").Trim();
                if (primaryArtist == "未知歌手") primaryArtist = "";
                if (progress != null)
                    progress("正在匹配网易云歌曲 " + (i + 1) + "/" + wanted.Count + "：" + nm);

                string query = primaryArtist.Length > 0 ? nm + " " + primaryArtist : nm;
                List<Song> results = null;
                try { results = await SearchAsync(query, 5, ct).ConfigureAwait(false); }
                catch (Exception ex) { Log.Warn("网易云歌单导入搜索失败：" + nm + "：" + ex.Message); }
                Song pick = PickBestMatch(s, results);
                if (pick == null && primaryArtist.Length > 0)
                {
                    try { results = await SearchAsync(nm, 5, ct).ConfigureAwait(false); }
                    catch (Exception ex) { Log.Warn("网易云歌单导入搜索失败（仅歌名）：" + nm + "：" + ex.Message); }
                    pick = PickBestMatch(s, results);
                }
                if (pick == null || string.IsNullOrEmpty(pick.Id))
                {
                    missing.Add(nm);
                    continue;
                }
                matchedSongs++;
                if (seenIds.Add(pick.Id)) matchedIds.Add(pick.Id);
            }
            if (matchedIds.Count == 0)
            {
                outcome.Message = "没有在网易云匹配到可导入的歌曲（共 " + wanted.Count + " 首）";
                return outcome;
            }

            if (progress != null) progress("正在创建网易云歌单…");
            J created;
            try
            {
                var cp = new Dictionary<string, object>
                {
                    { "name", name },
                    { "privacy", "0" },
                    { "type", "NORMAL" }
                };
                created = await WeapiJsonAsync("/weapi/playlist/create", cp, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                outcome.Message = "创建网易云歌单失败：" + ex.Message;
                return outcome;
            }
            long pidNum = created.Long("id");
            if (pidNum <= 0) pidNum = created.At("playlist.id").Long();
            string pid = pidNum > 0 ? pidNum.ToString() : "";
            if (string.IsNullOrEmpty(pid))
            {
                outcome.Message = "创建网易云歌单失败：接口未返回歌单 ID";
                return outcome;
            }

            int added = 0;
            try
            {
                for (int off = 0; off < matchedIds.Count; off += 100)
                {
                    if (ct.IsCancellationRequested) ct.ThrowIfCancellationRequested();
                    var chunk = matchedIds.GetRange(off, Math.Min(100, matchedIds.Count - off));
                    if (progress != null)
                        progress("正在向网易云歌单加入歌曲 " + Math.Min(off + chunk.Count, matchedIds.Count) + "/" + matchedIds.Count + "…");
                    await AddTracksToPlaylistAsync(pid, chunk, ct).ConfigureAwait(false);
                    added += chunk.Count;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("网易云歌单加歌失败，清理刚创建的空歌单 pid=" + pid + "：" + ex.Message);
                try
                {
                    // C# 5 不允许在 catch 块里 await，这里直接等清理请求完成。
                    WeapiJsonAsync("/weapi/playlist/remove",
                        new Dictionary<string, object> { { "ids", "[" + pid + "]" } }, ct).GetAwaiter().GetResult();
                }
                catch (Exception cex) { Log.Warn("清理网易云歌单失败：" + cex.Message); }
                outcome.Message = "向网易云歌单加入歌曲失败：" + ex.Message;
                return outcome;
            }

            outcome.Success = true;
            outcome.PlaylistId = pid;
            outcome.PlaylistUrl = "https://music.163.com/playlist?id=" + pid;
            outcome.SongCount = matchedSongs;
            if (missing.Count == 0)
                outcome.Message = "网易云歌单已生成（" + matchedSongs + " 首）";
            else
                outcome.Message = "网易云歌单已生成（成功匹配 " + matchedSongs + "/" + wanted.Count + " 首，"
                    + missing.Count + " 首未匹配到）";
            Log.Info("[ne] 直接建歌单导入完成 playlistId=" + pid + " matched=" + matchedSongs + "/" + wanted.Count
                     + " uniqueTracks=" + added + " missing=" + missing.Count);
            return outcome;
        }

        private async Task AddTracksToPlaylistAsync(string pid, List<string> ids, CancellationToken ct)
        {
            var idsJson = J.ToJson(ids);
            try
            {
                var p = new Dictionary<string, object>
                {
                    { "op", "add" },
                    { "pid", pid },
                    { "trackIds", idsJson },
                    { "imme", "true" }
                };
                await WeapiJsonAsync("/weapi/playlist/manipulate/tracks", p, ct).ConfigureAwait(false);
                return;
            }
            catch (Exception ex)
            {
                Log.Warn("网易云 manipulate/tracks 加歌失败，改走 track/add：" + ex.Message);
            }
            object[] objs = new object[ids.Count];
            for (int i = 0; i < ids.Count; i++)
                objs[i] = new Dictionary<string, object> { { "type", 3 }, { "id", ids[i] } };
            var p2 = new Dictionary<string, object>
            {
                { "id", pid },
                { "tracks", J.ToJson(objs) }
            };
            await WeapiJsonAsync("/weapi/playlist/track/add", p2, ct).ConfigureAwait(false);
        }

        private static string NormalizeMatchText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        private static Song PickBestMatch(Song target, List<Song> results)
        {
            if (target == null || results == null || results.Count == 0) return null;
            string wantName = NormalizeMatchText(target.Name);
            if (wantName.Length == 0) return null;
            string wantArtist = "";
            if (target.Artists != null && target.Artists.Count > 0)
                wantArtist = NormalizeMatchText(target.Artists[0]);

            Song best = null;
            int bestScore = -1;
            for (int i = 0; i < results.Count; i++)
            {
                Song c = results[i];
                if (c == null || string.IsNullOrEmpty(c.Id)) continue;
                string cn = NormalizeMatchText(c.Name);
                if (cn.Length == 0) continue;
                bool exact = cn == wantName;
                bool contains = cn.Contains(wantName) || wantName.Contains(cn);
                if (!exact && !contains) continue;
                int score = exact ? 100 : 40;
                if (wantArtist.Length > 0 && c.Artists != null)
                {
                    foreach (string a in c.Artists)
                    {
                        string an = NormalizeMatchText(a);
                        if (an.Length == 0) continue;
                        if (an == wantArtist) { score += 60; break; }
                        if (an.Contains(wantArtist) || wantArtist.Contains(an)) { score += 30; break; }
                    }
                }
                score += Math.Max(0, 5 - i);
                if (score > bestScore) { bestScore = score; best = c; }
            }
            return best;
        }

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
                // code=200 但没有 profile：多为风控/偶发空响应。隔 350ms 再确认一次；
                // 两次都空才放弃本轮，且不能把旧登录态打成过期。
                try { await Task.Delay(350, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return null; }
                try
                {
                    string text2 = await WeapiAsync("/weapi/w/nuser/account/get", new Dictionary<string, object>(), ct).ConfigureAwait(false);
                    var j2 = J.Parse(text2);
                    if (j2.Long("code") == 200 && !j2.At("profile").IsNull)
                    {
                        j = j2;
                        p = j2.At("profile");
                        Log.Info("网易云账号接口二次确认拿到 profile");
                    }
                }
                catch (OperationCanceledException) { return null; }
                catch (Exception ex) { Log.Warn("网易云账号接口重试失败：" + ex.Message); }
            }
            if (p.IsNull)
            {
                Log.Warn("网易云账号接口未返回 profile，保留原登录态；message=" + j.Str("message"));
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
                || message.IndexOf("需要登录", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("登录已过期", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("请先登录", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsLoginExpiredError(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            // 不能只看 code=301：部分接口（如歌单导入任务）参数/风控问题也会回 301 系统错误，
            // 只有明确提示未登录/需要登录时才把账号标记为过期，避免一次失败把用户的登录态清掉。
            return IsLoginExpiredMessage(error);
        }

        private void MarkAccountExpired(string reason)
        {
            try
            {
                var acc = GetAccount();
                if (acc == null) return;
                bool wasLogged = acc.Logged;
                acc.Logged = false;
                acc.Cookie = "";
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

        private DateTime _qrCooldownUntilUtc = DateTime.MinValue;

        public async Task<string> CreateQrKeyAsync(CancellationToken ct)
        {
            DateTime now = DateTime.UtcNow;
            if (now < _qrCooldownUntilUtc)
            {
                int sec = Math.Max(1, (int)Math.Ceiling((_qrCooldownUntilUtc - now).TotalSeconds));
                throw new Exception("网易云触发风控，请 " + sec + " 秒后再点「显示二维码」");
            }

            // 起一张新码就是重新登录：把内存和设置里残留的旧 MUSIC_U 清掉。
            // 实测带着过期 MUSIC_U 请求 interface 的 unikey 也会直接被 -462「网络环境风险」拒绝，
            // 之后 FetchAccountAsync 还会把旧 Cookie 重新灌回来，导致扫码永远登不上。
            OnLoggedOut();
            try
            {
                var oldAcc = GetAccount();
                if (oldAcc != null && !string.IsNullOrEmpty(oldAcc.Cookie))
                {
                    oldAcc.Cookie = "";
                    _st.Save();
                }
            }
            catch { }

            var form = new Dictionary<string, string> { { "type", "1" } };
            var hdr = new Dictionary<string, string> { { "Origin", "https://music.163.com" } };
            // 主站 music.163.com 对未登录 IP 基本固定回 -462；interface 域名才是当前可用的入口。
            const string host = "https://interface.music.163.com";
            try
            {
                string text = await _net.PostFormAsync(host + "/api/login/qrcode/unikey", form, Referer, hdr, null, ct).ConfigureAwait(false);
                var j = J.Parse(text);
                long code = j.Long("code");
                string key = j.Str("unikey");
                if (code == 200 && !string.IsNullOrEmpty(key)) return key;
                string msg = j.Str("message");
                Log.Warn("二维码接口 " + host + " 返回 code=" + code + " " + msg);
                if (code == -462)
                {
                    _qrCooldownUntilUtc = DateTime.UtcNow.AddSeconds(15);
                    throw new Exception("网易云触发风控，请 15 秒后再点「显示二维码」");
                }
                throw new Exception("取二维码失败 code=" + code + " " + msg);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Warn("二维码接口异常：" + ex.Message);
                throw;
            }
        }

        /// <summary>轮询扫码状态：801 待扫码 / 802 已扫待确认 / 803 成功 / 800 过期。</summary>
        public async Task<int> CheckQrAsync(string key, CancellationToken ct)
        {
            var form = new Dictionary<string, string> { { "key", key }, { "type", "1" } };
            var hdr = new Dictionary<string, string> { { "Origin", BaseUrl } };
            // 取码走 interface，但轮询必须走主站：interface 连续轮询十几次会被风控回 -462，
            // 而 PollQrAsync 把未知 code 当 Failed，表现就是“扫了码也提示登录失败”。
            int code = 0;
            string message = "";
            try
            {
                string text = await _net.PostFormAsync(BaseUrl + "/api/login/qrcode/client/login", form, Referer, hdr, null, ct).ConfigureAwait(false);
                var j = J.Parse(text);
                code = (int)j.Long("code");
                message = j.Str("message");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Log.Warn("[ne] 二维码主站轮询异常：" + ex.Message); }

            // 主站偶发风控/空响应时，再用 interface 补一次（两边认同一条 key）
            if (code != 800 && code != 801 && code != 802 && code != 803 && code != 200)
            {
                if (code != 0) Log.Warn("[ne] 二维码主站轮询 code=" + code + " " + message);
                try
                {
                    string alt = await _net.PostFormAsync("https://interface.music.163.com/api/login/qrcode/client/login", form, Referer, hdr, null, ct).ConfigureAwait(false);
                    var aj = J.Parse(alt);
                    int acode = (int)aj.Long("code");
                    string amsg = aj.Str("message");
                    if (acode == 800 || acode == 801 || acode == 802 || acode == 803 || acode == 200)
                    {
                        code = acode;
                        message = amsg;
                    }
                    else Log.Warn("[ne] 二维码 interface 轮询 code=" + acode + " " + amsg);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Log.Warn("[ne] 二维码 interface 轮询异常：" + ex.Message); }
            }

            if (code == 802) Log.Info("[ne] 二维码已扫码，等待手机确认");
            if (code == 803 || code == 200)
            {
                // 登录 Cookie 可能只种在某个域名下；复制一份到 music.163.com，
                // 后续 FetchAccountAsync / 歌单接口用的是 BaseUrl，否则会读不到刚拿到的 MUSIC_U。
                Log.Info("[ne] 二维码已确认，同步登录态");
                try
                {
                    var sb = new StringBuilder();
                    Uri[] uris = { new Uri("https://interface.music.163.com"), new Uri(BaseUrl) };
                    foreach (var uri in uris)
                    {
                        foreach (Cookie c in _net.Cookies.GetCookies(uri))
                        {
                            if (c == null || string.IsNullOrEmpty(c.Value)) continue;
                            if (sb.Length > 0) sb.Append("; ");
                            sb.Append(c.Name).Append('=').Append(c.Value);
                        }
                    }
                    // FetchAccountAsync 里的 EnsureCookie 不能再把设置里旧的过期 MUSIC_U 灌回来
                    var oldAcc = GetAccount();
                    if (oldAcc != null && !string.IsNullOrEmpty(oldAcc.Cookie))
                    {
                        oldAcc.Cookie = "";
                        _loadedCookie = "";
                        _st.Save();
                    }
                    if (sb.Length > 0) _net.LoadCookies(sb.ToString(), "music.163.com");
                }
                catch (Exception ex) { Log.Warn("桥接网易云登录 Cookie 失败：" + ex.Message); }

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
            string cc = cookie.Trim();
            var existing = GetAccount();
            string oldCookie = existing == null ? "" : (existing.Cookie ?? "");

            lock (_cookieLock)
            {
                _net.LoadCookies(cc, "music.163.com");
                _loadedCookie = cc;
            }

            // 旧 Bug：这里只改了内存容器，settings 里还是旧 cookie；紧接着 FetchAccountAsync → EnsureCookie
            // 发现 acc.Cookie(旧) != _loadedCookie → 把旧 cookie 又灌回容器盖掉刚粘贴的新 cookie，
            // 表现为「粘贴新 cookie 登录失败 / 登进去还是旧账号」。所以先落盘新 cookie 再拉账号。
            if (existing != null)
            {
                existing.Cookie = cc;
                _st.Save();
            }

            var acc = await FetchAccountAsync(ct).ConfigureAwait(false);
            if (acc != null && acc.Logged)
            {
                acc.Cookie = cc;
                _st.Accounts[MVPlayerNative.Core.Src.NetEase] = acc;
                _st.Save();
                Log.Info("网易云 cookie 登录成功：" + acc.Name);
                return acc;
            }

            // 失败：把设置里的旧 cookie 还原回去，下次请求仍按旧登录态走（不会把账号留在半截状态）
            if (existing != null)
            {
                existing.Cookie = oldCookie;
                _st.Save();
            }
            lock (_cookieLock) { _loadedCookie = ""; }
            try { EnsureCookie(); } catch { }
            return acc;
        }
    }
}
