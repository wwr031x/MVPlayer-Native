// 汽水音乐扫码登录（抖音开放平台 OAuth）+ 登录态持久化。
//
// 为什么换通道：
//   老的 passport 扫码（api.qishui.com/passport/web/get_qrcode）有两个死结：
//   1) check_qrconnect 会被抖音按 IP 风控（error_code=2156/7），一旦被限，
//      换 token / 换 Referer / 隔几秒重发都没用，冷却十分钟起步；
//   2) 它下发的 qrcode_index_url 指向 bff-pc.qishui.com，该域名现在整站 404；
//      应用内深链 /light/invoke/scan_login 也会 302 到 scan_error.html。
//   所以「扫了没反应 / 根本扫不上」不是偶发，是这条链路本身已经废了。
//
// 现在改走开放平台授权码（和汽水车机端同一套，长期稳定）：
//   GET  open.douyin.com/oauth/get_qrcode     出码（抖音 App 扫码 → 原生授权页）
//   GET  open.douyin.com/oauth/check_qrcode   轮询（new / scanned / confirmed / expired / refused）
//   确认后 code → open.qishui.com/.../access/code/get → open-client.douyin.com/.../get_access_ticket
//   拿到 access_code + ticket-guard 凭据（ticket / client_cert / 私钥），之后：
//   - access_token 过期用 access/code/refresh 静默续期，不用再扫码
//   - 凭据用 DPAPI（当前用户）加密落盘，重启软件自动恢复登录
//
// csc 4.0 / C# 5 语法：不要用字符串内插、?.、nameof。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    internal sealed class QishuiOpenAuth
    {
        // 汽水车机端（开放平台）常量，和被广泛使用的开源实现保持逐字节一致。
        private const string Prefix = "/api/luna/v1/platform";
        private const string ClientKey = "aw4bbxfujo741d09";
        private const string SdkUa = "LunaOpenSDK/1.0.10";
        private const string QrUrl = "https://open.douyin.com/oauth/get_qrcode/";
        private const string CheckUrl = "https://open.douyin.com/oauth/check_qrcode/";
        private const string CodeUrl = "https://open.qishui.com" + Prefix + "/access/code/get/";
        private const string RefreshUrl = "https://open.qishui.com" + Prefix + "/access/code/refresh/";
        private const string TicketUrl = "https://open-client.douyin.com/passport/open/get_access_ticket/";
        private const string ApiBase = "https://open.douyin.com" + Prefix;
        private const string Scope =
            "user_info,luna.openapi.platform.interaction,luna.openapi.platform.me_tab,luna.commerce.openapi_platform.vip_info";
        // scope 下单签名：开放平台给「汽水车机」这个 app_identity 的固定值。
        private const string QrSignature = "cf9024ea72d9c71813238b13ea107a3d";

        // 授权失败 = 凭据作废，必须重新扫码（开放平台的鉴权错误码）
        private static readonly int[] AuthCodes = { 28001003, 28001007, 28001008, 10007 };

        private static readonly HttpClient Http = CreateHttp();
        private static readonly object Gate = new object();

        private readonly string _deviceId;
        private Session _session;
        private bool _loaded;
        private string _qrToken;
        private long _qrExpireAt;

        public QishuiOpenAuth(string deviceId)
        {
            _deviceId = NormalizeDeviceId(deviceId);
        }

        // ---------------------------------------------------------------- 数据模型

        public sealed class UserInfo
        {
            public string Id;
            public string Nickname;
            public string Avatar;
            public bool IsVip;
        }

        private sealed class Session
        {
            public string DeviceId;
            public string AccessCode;
            public string OpenId;
            public string Ticket;
            public string TsSign;
            public string GuardCert;
            public string GuardKey;      // base64(CNG EccPrivateBlob)
            public string UserId;
            public string Nickname;
            public string Avatar;
            public bool IsVip;
            public long ExpiresAt;       // unix 秒
            public long SavedAt;
        }

        private sealed class Guard
        {
            public string KeyBlob;       // base64(CNG EccPrivateBlob)
            public string Csr;           // base64(PEM CSR)
        }

        private sealed class HttpResult
        {
            public int Status;
            public string Body;
            public string GuardServerData;   // bd-ticket-guard-server-data 响应头（原样 base64）
            public string Error;
        }

        // ---------------------------------------------------------------- 对外状态

        /// <summary>本地是否已有可用的开放平台登录态（可能已过期，需要 RestoreAsync 续期）。</summary>
        public bool HasCredential
        {
            get
            {
                Load();
                return _session != null && !string.IsNullOrEmpty(_session.AccessCode);
            }
        }

        /// <summary>当前登录态的账号资料（没登录返回 null）。</summary>
        public UserInfo CurrentUser
        {
            get
            {
                Load();
                if (_session == null || string.IsNullOrEmpty(_session.UserId)) return null;
                var u = new UserInfo();
                u.Id = _session.UserId;
                u.Nickname = _session.Nickname;
                u.Avatar = _session.Avatar;
                u.IsVip = _session.IsVip;
                return u;
            }
        }

        /// <summary>是否有一张等待扫码的二维码，宿主轮询时据此选择开放平台通道。</summary>
        public bool QrPending
        {
            get { return !string.IsNullOrEmpty(_qrToken); }
        }

        // ---------------------------------------------------------------- 扫码

        /// <summary>出码：返回二维码 PNG 原始字节（服务端直接给的图，内容和抖音原生授权页一致）。</summary>
        public async Task<byte[]> CreateQrAsync(CancellationToken ct)
        {
            try
            {
                string url = QrUrl + "?" + QrQuery();
                HttpResult r = await SendAsync(HttpMethod.Get, url, null, null, ct).ConfigureAwait(false);
                if (r.Status != 200 && string.IsNullOrEmpty(r.Body))
                {
                    Log.Warn("[qs] 开放平台取码无响应 http=" + r.Status + " " + (r.Error ?? ""));
                    return null;
                }
                J j = J.Parse(r.Body);
                J d = j.At("data");
                if (d.IsNull) d = j;
                int code = (int)d.Long("error_code");
                if (code != 0)
                {
                    Log.Warn("[qs] 开放平台取码失败 error_code=" + code + " " + d.Str("description"));
                    return null;
                }
                string token = d.Str("token");
                string b64 = d.Str("qrcode");
                if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(b64))
                {
                    Log.Warn("[qs] 开放平台取码缺 token/qrcode");
                    return null;
                }
                int comma = b64.IndexOf(',');
                if (comma >= 0) b64 = b64.Substring(comma + 1);
                byte[] png = Convert.FromBase64String(b64.Trim());
                _qrToken = token;
                _qrExpireAt = NowUnix() + 290;
                Log.Info("[qs] 开放平台二维码已生成 token=" + token + " png=" + png.Length + "B");
                return png;
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] 开放平台取码异常：" + ex.Message);
                return null;
            }
        }

        /// <summary>轮询扫码状态：ok / scan / new / expired / failed。</summary>
        public async Task<string> CheckQrAsync(CancellationToken ct)
        {
            if (string.IsNullOrEmpty(_qrToken)) return "expired";
            if (NowUnix() > _qrExpireAt) { _qrToken = null; return "expired"; }
            try
            {
                string url = CheckUrl + "?" + QrQuery() +
                             "&token=" + Uri.EscapeDataString(_qrToken) +
                             "&timestamp=" + ((long)(DateTime.UtcNow - Epoch).TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
                HttpResult r = await SendAsync(HttpMethod.Get, url, null, null, ct).ConfigureAwait(false);
                J j = J.Parse(r.Body);
                J d = j.At("data");
                if (d.IsNull) d = j;
                int code = (int)d.Long("error_code");
                string status = d.Str("status");
                if (code != 0)
                {
                    Log.Warn("[qs] 开放平台轮询 error_code=" + code + " status=" + status + " " + d.Str("description"));
                    return "new";   // 单次抖动继续等，别把用户正在扫的码判死
                }
                if (status == "confirmed")
                {
                    string authCode = d.Str("code");
                    if (string.IsNullOrEmpty(authCode)) authCode = d.Str("auth_code");
                    _qrToken = null;
                    if (string.IsNullOrEmpty(authCode))
                    {
                        Log.Warn("[qs] 扫码已确认但没有 auth code");
                        return "failed";
                    }
                    bool ok = await FinishAsync(authCode, ct).ConfigureAwait(false);
                    return ok ? "ok" : "failed";
                }
                if (status == "scanned" || status == "scanning" || status == "scan") return "scan";
                if (status == "expired") { _qrToken = null; return "expired"; }
                if (status == "refused") { _qrToken = null; Log.Warn("[qs] 用户在手机上拒绝了授权"); return "failed"; }
                return "new";
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] 开放平台轮询异常：" + ex.Message);
                return "new";
            }
        }

        public void CancelQr()
        {
            _qrToken = null;
        }

        // ---------------------------------------------------------------- 授权码 → 凭据

        private async Task<bool> FinishAsync(string authCode, CancellationToken ct)
        {
            try
            {
                string url = CodeUrl + "?" + CarParams() + "&auth_code=" + Uri.EscapeDataString(authCode);
                HttpResult r = await SendAsync(HttpMethod.Get, url, null, null, ct).ConfigureAwait(false);
                J j = J.Parse(r.Body);
                long err = j.Long("err_no");
                if (err != 0)
                {
                    Log.Warn("[qs] 换 access_code 失败 err_no=" + err + " " + j.Str("err_msg"));
                    return false;
                }
                J d = j.At("data.data");
                if (d.IsNull) d = j.At("data");
                string accessCode = d.Str("access_code");
                string openId = d.Str("open_id");
                if (string.IsNullOrEmpty(openId)) openId = d.Str("open_uid");
                long exp = d.Long("expires_time");
                if (string.IsNullOrEmpty(accessCode))
                {
                    Log.Warn("[qs] access_code 为空，响应：" + Trunc(r.Body, 300));
                    return false;
                }

                Guard guard = NewGuard();
                Session s = await ExchangeTicketAsync(accessCode, openId, exp, guard, ct).ConfigureAwait(false);
                if (s == null) return false;

                UserInfo me = await MeAsync(s, ct).ConfigureAwait(false);
                if (me != null)
                {
                    s.UserId = me.Id;
                    s.Nickname = me.Nickname;
                    s.Avatar = me.Avatar;
                    s.IsVip = me.IsVip;
                }
                lock (Gate)
                {
                    _session = s;
                    _loaded = true;
                }
                Save();
                Log.Info("[qs] 开放平台扫码登录成功 user=" + (s.UserId ?? "?") + " nick=" + (s.Nickname ?? ""));
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] 开放平台登录收尾失败：" + ex.Message);
                return false;
            }
        }

        /// <summary>access_code 换 ticket（ticket-guard 握手：客户端提交 PKCS#10 CSR，服务端下发 ticket + 客户端证书）。</summary>
        private async Task<Session> ExchangeTicketAsync(string accessCode, string openId, long exp, Guard guard, CancellationToken ct)
        {
            string url = TicketUrl + "?aid=1128&client_key=" + ClientKey + "&device_platform=android";
            Dictionary<string, string> form = new Dictionary<string, string>();
            form["access_code"] = accessCode;
            form["open_id"] = openId ?? "";
            Dictionary<string, string> headers = new Dictionary<string, string>();
            headers["bd-ticket-guard-version"] = "1";
            headers["bd-ticket-guard-client-csr"] = guard.Csr;

            string body = FormEncode(form);
            HttpResult r = await SendAsync(HttpMethod.Post, url, body,
                "application/x-www-form-urlencoded", headers, ct).ConfigureAwait(false);

            J j = J.Parse(r.Body);
            J d = j.At("data");
            if (d.IsNull) d = j;
            int code = (int)d.Long("error_code");
            if (code != 0)
            {
                Log.Warn("[qs] 换 ticket 失败 error_code=" + code + " " + d.Str("description"));
                return null;
            }
            if (string.IsNullOrEmpty(r.GuardServerData))
            {
                Log.Warn("[qs] 换 ticket 成功但没有 bd-ticket-guard-server-data 响应头");
                return null;
            }
            byte[] raw = Convert.FromBase64String(r.GuardServerData);
            J g = J.Parse(Encoding.UTF8.GetString(raw));
            string ticket = g.Str("ticket");
            string tsSign = g.Str("ts_sign");
            string cert = g.Str("client_cert");
            if (string.IsNullOrEmpty(ticket) || string.IsNullOrEmpty(cert))
            {
                Log.Warn("[qs] ticket-guard 响应缺字段");
                return null;
            }
            if (cert.IndexOf("-----BEGIN", StringComparison.Ordinal) >= 0)
                cert = Convert.ToBase64String(Encoding.UTF8.GetBytes(cert));

            Session s = new Session();
            s.DeviceId = _deviceId;
            s.AccessCode = accessCode;
            s.OpenId = openId ?? "";
            s.Ticket = ticket;
            s.TsSign = tsSign ?? "";
            s.GuardCert = cert;
            s.GuardKey = guard.KeyBlob;
            s.ExpiresAt = NormalizeExpiry(exp);
            s.SavedAt = NowUnix();
            return s;
        }

        // ---------------------------------------------------------------- 恢复 / 续期

        /// <summary>启动时调用：本地有凭据就静默续期 + 校验身份；成功返回 true（无需扫码）。</summary>
        public async Task<bool> RestoreAsync(CancellationToken ct)
        {
            Load();
            Session s = _session;
            if (s == null || string.IsNullOrEmpty(s.AccessCode)) return false;
            try
            {
                if (s.ExpiresAt <= NowUnix() + 3600)
                {
                    if (!await RefreshAsync(s, ct).ConfigureAwait(false)) return false;
                    s = _session;
                }
                else
                {
                    UserInfo me = await MeAsync(s, ct).ConfigureAwait(false);
                    if (me == null) throw new Exception("me/info 无数据");
                    ApplyUser(s, me);
                    Save();
                }
                Log.Info("[qs] 开放平台登录态已恢复（免扫码）user=" + (s.UserId ?? "?"));
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] 开放平台登录态恢复失败：" + ex.Message);
                return false;
            }
        }

        private async Task<bool> RefreshAsync(Session old, CancellationToken ct)
        {
            try
            {
                string url = RefreshUrl + "?" + CarParams() +
                             "&access_code=" + Uri.EscapeDataString(old.AccessCode);
                HttpResult r = await SendAsync(HttpMethod.Get, url, null, null, ct).ConfigureAwait(false);
                J j = J.Parse(r.Body);
                long err = j.Long("err_no");
                if (err != 0)
                {
                    Log.Warn("[qs] 续期 access_code 失败 err_no=" + err + " " + j.Str("err_msg"));
                    if (IsAuthCode((int)err)) Clear();
                    return false;
                }
                J d = j.At("data.data");
                if (d.IsNull) d = j.At("data");
                string accessCode = d.Str("access_code");
                string openId = d.Str("open_id");
                if (string.IsNullOrEmpty(openId)) openId = old.OpenId;
                long exp = d.Long("expires_time");
                if (string.IsNullOrEmpty(accessCode))
                {
                    Log.Warn("[qs] 续期返回的 access_code 为空");
                    return false;
                }
                Guard guard = NewGuard();
                Session s = await ExchangeTicketAsync(accessCode, openId, exp, guard, ct).ConfigureAwait(false);
                if (s == null) return false;

                UserInfo me = await MeAsync(s, ct).ConfigureAwait(false);
                if (me != null) ApplyUser(s, me);
                else { s.UserId = old.UserId; s.Nickname = old.Nickname; s.Avatar = old.Avatar; s.IsVip = old.IsVip; }

                lock (Gate) { _session = s; _loaded = true; }
                Save();
                Log.Info("[qs] 开放平台登录态已静默续期");
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] 续期异常：" + ex.Message);
                return false;
            }
        }

        private static void ApplyUser(Session s, UserInfo me)
        {
            s.UserId = me.Id;
            s.Nickname = me.Nickname;
            s.Avatar = me.Avatar;
            s.IsVip = me.IsVip;
        }

        // ---------------------------------------------------------------- 账号接口

        private async Task<UserInfo> MeAsync(Session s, CancellationToken ct)
        {
            try
            {
                string body = "{\"common_params\":{\"user_id\":" + JsonStr(s.UserId ?? "") + "}}";
                HttpResult r = await SendAsync(HttpMethod.Post, ApiBase + "/me/info/", body, "application/json; charset=UTF-8",
                    GuardHeaders(s, "/me/info/"), ct).ConfigureAwait(false);
                J j = J.Parse(r.Body);
                long code = j.Long("err_no");
                if (code == 0) code = j.At("data.error_code").IsNull ? 0 : j.Long("data.error_code");
                if (code != 0)
                {
                    if (IsAuthCode((int)code)) Clear();
                    Log.Warn("[qs] me/info 返回 err_no=" + code + " " + j.Str("err_msg"));
                    return null;
                }
                J d = j.At("data.data");
                if (d.IsNull) d = j.At("data");
                J mi = d.At("my_info");
                if (mi.IsNull) mi = j.At("my_info");
                if (mi.IsNull) return null;
                UserInfo u = new UserInfo();
                u.Id = mi.Str("id");
                if (string.IsNullOrEmpty(u.Id)) u.Id = mi.Str("uid");
                u.Nickname = mi.Str("nickname");
                u.Avatar = mi.Str("medium_avatar_url");
                if (string.IsNullOrEmpty(u.Avatar)) u.Avatar = mi.Str("avatar_url");
                if (string.IsNullOrEmpty(u.Avatar)) u.Avatar = mi.Str("thumb_avatar_url");
                u.IsVip = mi.Bool("is_vip");
                return u;
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] me/info 异常：" + ex.Message);
                return null;
            }
        }

        /// <summary>带 ticket-guard 的账号级 GET/POST（目前只用到我的歌单）。</summary>
        public async Task<J> AccountPostAsync(string path, string bodyExtra, CancellationToken ct)
        {
            Load();
            Session s = _session;
            if (s == null || string.IsNullOrEmpty(s.Ticket)) return null;
            try
            {
                string body = "{" + (string.IsNullOrEmpty(bodyExtra) ? "" : bodyExtra + ",") +
                              "\"common_params\":{\"user_id\":" + JsonStr(s.UserId ?? "") + "}}";
                HttpResult r = await SendAsync(HttpMethod.Post, ApiBase + path, body, "application/json; charset=UTF-8",
                    GuardHeaders(s, path), ct).ConfigureAwait(false);
                J j = J.Parse(r.Body);
                long code = j.Long("err_no");
                if (code == 0) code = j.At("data.error_code").IsNull ? 0 : j.Long("data.error_code");
                if (code != 0)
                {
                    if (IsAuthCode((int)code)) Clear();
                    Log.Warn("[qs] " + path + " 返回 err_no=" + code + " " + j.Str("err_msg"));
                    return null;
                }
                J d = j.At("data.data");
                if (d.IsNull) d = j.At("data");
                return d;
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] " + path + " 异常：" + ex.Message);
                return null;
            }
        }

        public string DeviceId { get { return _deviceId; } }

        public void Clear()
        {
            lock (Gate) { _session = null; _loaded = true; }
            _qrToken = null;
            try { if (File.Exists(SessionPath)) File.Delete(SessionPath); } catch { }
        }

        // ---------------------------------------------------------------- ticket-guard 签名

        private static Dictionary<string, string> GuardHeaders(Session s, string path)
        {
            long ts = NowUnix();
            byte[] key = Convert.FromBase64String(s.GuardKey);
            string content = "ticket=" + s.Ticket + "&path=" + Prefix + path + "&timestamp=" + ts.ToString(CultureInfo.InvariantCulture);
            string reqSign = Convert.ToBase64String(SignHash(key, Sha256(content)));
            string data = "{\"ts_sign\":" + JsonStr(s.TsSign ?? "") +
                          ",\"req_content\":\"ticket,path,timestamp\"" +
                          ",\"req_sign\":" + JsonStr(reqSign) +
                          ",\"timestamp\":" + ts.ToString(CultureInfo.InvariantCulture) + "}";
            Dictionary<string, string> h = new Dictionary<string, string>();
            h["access-token"] = s.Ticket;
            h["bd-ticket-guard-version"] = "1";
            h["bd-ticket-guard-client-cert"] = s.GuardCert;
            h["bd-ticket-guard-client-data"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(data));
            return h;
        }

        // ---------------------------------------------------------------- P-256 密钥 + PKCS#10

        private static Guard NewGuard()
        {
            CngKeyCreationParameters p = new CngKeyCreationParameters();
            p.ExportPolicy = CngExportPolicies.AllowPlaintextExport;
            p.KeyUsage = CngKeyUsages.Signing;
            p.Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider;
            using (CngKey key = CngKey.Create(CngAlgorithm.ECDsaP256, null, p))
            {
                byte[] priv = key.Export(CngKeyBlobFormat.EccPrivateBlob);
                byte[] pub = key.Export(CngKeyBlobFormat.EccPublicBlob);
                Guard g = new Guard();
                g.KeyBlob = Convert.ToBase64String(priv);
                g.Csr = BuildCsr(key, pub);
                return g;
            }
        }

        private static byte[] SignHash(byte[] keyBlob, byte[] hash)
        {
            using (CngKey key = CngKey.Import(keyBlob, CngKeyBlobFormat.EccPrivateBlob))
            using (ECDsaCng ec = new ECDsaCng(key))
                return ec.SignHash(hash);
        }

        /// <summary>按 X.509 组装 PKCS#10（Subject=CN=bd-ticket-guard，OU/O 为空），返回 base64(PEM)。</summary>
        private static string BuildCsr(CngKey key, byte[] pubBlob)
        {
            // BCRYPT_ECCKEY_BLOB: DWORD magic + DWORD cbKey + X[cbKey] + Y[cbKey]
            int cb = (int)BitConverter.ToUInt32(pubBlob, 4);
            byte[] x = new byte[cb];
            byte[] y = new byte[cb];
            Buffer.BlockCopy(pubBlob, 8, x, 0, cb);
            Buffer.BlockCopy(pubBlob, 8 + cb, y, 0, cb);

            byte[] oidEc = HexBytes("06072A8648CE3D0201");                 // 1.2.840.10045.2.1
            byte[] oidP256 = HexBytes("06082A8648CE3D030107");             // 1.2.840.10045.3.1.7
            byte[] oidSha256 = HexBytes("06082A8648CE3D040302");           // 1.2.840.10045.4.3.2
            byte[] algId = Tlv(0x30, oidEc, oidP256);
            byte[] point = new byte[1 + x.Length + y.Length];
            point[0] = 0x04;
            Buffer.BlockCopy(x, 0, point, 1, x.Length);
            Buffer.BlockCopy(y, 0, point, 1 + x.Length, y.Length);
            byte[] spki = Tlv(0x30, algId, Tlv(0x03, new byte[] { 0x00 }, point));

            byte[] subject = Tlv(0x30,
                Tlv(0x31, Tlv(0x30, HexBytes("0603550403"), Tlv(0x0C, Encoding.UTF8.GetBytes("bd-ticket-guard")))),
                Tlv(0x31, Tlv(0x30, HexBytes("060355040B"), Tlv(0x0C, new byte[0]))),
                Tlv(0x31, Tlv(0x30, HexBytes("060355040A"), Tlv(0x0C, new byte[0]))));

            byte[] info = Tlv(0x30, new byte[] { 0x02, 0x01, 0x00 }, subject, spki, Tlv(0xA0));

            byte[] sig;
            using (ECDsaCng ec = new ECDsaCng(key))
                sig = ec.SignHash(Sha256(info));

            byte[] request = Tlv(0x30, info, Tlv(0x30, oidSha256), Tlv(0x03, new byte[] { 0x00 }, EcdsaRawToDer(sig)));
            string b64 = Convert.ToBase64String(request);
            StringBuilder sb = new StringBuilder();
            sb.Append("-----BEGIN CERTIFICATE REQUEST-----\n");
            for (int i = 0; i < b64.Length; i += 64)
                sb.Append(b64.Substring(i, Math.Min(64, b64.Length - i))).Append('\n');
            sb.Append("-----END CERTIFICATE REQUEST-----\n");
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(sb.ToString()));
        }

        /// <summary>CNG 给的是 r||s（定长），X.509 要 SEQUENCE{INTEGER r, INTEGER s}。</summary>
        private static byte[] EcdsaRawToDer(byte[] raw)
        {
            int half = raw.Length / 2;
            byte[] r = TrimInt(raw, 0, half);
            byte[] s = TrimInt(raw, half, half);
            return Tlv(0x30, Tlv(0x02, r), Tlv(0x02, s));
        }

        private static byte[] TrimInt(byte[] buf, int off, int len)
        {
            int i = off;
            int end = off + len;
            while (i < end - 1 && buf[i] == 0) i++;
            bool high = (buf[i] & 0x80) != 0;
            byte[] v = new byte[end - i + (high ? 1 : 0)];
            if (high) { v[0] = 0x00; Buffer.BlockCopy(buf, i, v, 1, end - i); }
            else Buffer.BlockCopy(buf, i, v, 0, end - i);
            return v;
        }

        private static byte[] Tlv(byte tag, params byte[][] parts)
        {
            int len = 0;
            for (int i = 0; i < parts.Length; i++) len += parts[i].Length;
            byte[] lenBytes = DerLen(len);
            byte[] outBuf = new byte[1 + lenBytes.Length + len];
            outBuf[0] = tag;
            Buffer.BlockCopy(lenBytes, 0, outBuf, 1, lenBytes.Length);
            int at = 1 + lenBytes.Length;
            for (int i = 0; i < parts.Length; i++)
            {
                Buffer.BlockCopy(parts[i], 0, outBuf, at, parts[i].Length);
                at += parts[i].Length;
            }
            return outBuf;
        }

        private static byte[] DerLen(int n)
        {
            if (n < 128) return new byte[] { (byte)n };
            if (n < 256) return new byte[] { 0x81, (byte)n };
            return new byte[] { 0x82, (byte)(n >> 8), (byte)(n & 0xFF) };
        }

        private static byte[] HexBytes(string hex)
        {
            byte[] b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++)
                b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return b;
        }

        private static byte[] Sha256(string text)
        {
            using (SHA256 sha = SHA256.Create())
                return sha.ComputeHash(Encoding.UTF8.GetBytes(text));
        }

        private static byte[] Sha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
                return sha.ComputeHash(data);
        }

        // ---------------------------------------------------------------- 持久化（DPAPI）

        private static string SessionPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MVPlayerNative");
                return Path.Combine(dir, "qishui-open.dat");
            }
        }

        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("MVPlayer.Qishui.OpenAuth.v1");

        private void Load()
        {
            lock (Gate)
            {
                if (_loaded) return;
                _loaded = true;
                try
                {
                    string p = SessionPath;
                    if (!File.Exists(p)) return;
                    byte[] raw = File.ReadAllBytes(p);
                    if (raw.Length < 5) return;
                    byte[] data = null;
                    if (raw[0] == (byte)'Q' && raw[1] == (byte)'S' && raw[2] == (byte)'O' && raw[3] == 1)
                    {
                        byte[] tail = new byte[raw.Length - 4];
                        Buffer.BlockCopy(raw, 4, tail, 0, tail.Length);
                        data = Unprotect(tail);
                    }
                    else data = raw;   // 早期/无 DPAPI 时存的明文
                    if (data == null) return;
                    J j = J.Parse(Encoding.UTF8.GetString(data));
                    if (j.IsNull) return;
                    Session s = new Session();
                    s.DeviceId = j.Str("device_id");
                    s.AccessCode = j.Str("access_code");
                    s.OpenId = j.Str("open_id");
                    s.Ticket = j.Str("ticket");
                    s.TsSign = j.Str("ts_sign");
                    s.GuardCert = j.Str("guard_cert");
                    s.GuardKey = j.Str("guard_key");
                    s.UserId = j.Str("user_id");
                    s.Nickname = j.Str("nickname");
                    s.Avatar = j.Str("avatar");
                    s.IsVip = j.Bool("is_vip");
                    s.ExpiresAt = j.Long("expires_at");
                    s.SavedAt = j.Long("saved_at");
                    if (!string.IsNullOrEmpty(s.AccessCode) && !string.IsNullOrEmpty(s.GuardKey)) _session = s;
                }
                catch (Exception ex) { Log.Warn("[qs] 读取开放平台登录态失败：" + ex.Message); }
            }
        }

        private void Save()
        {
            Session s;
            lock (Gate) { s = _session; }
            if (s == null) return;
            try
            {
                string dir = Path.GetDirectoryName(SessionPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string json = "{" +
                    "\"device_id\":" + JsonStr(s.DeviceId) + "," +
                    "\"access_code\":" + JsonStr(s.AccessCode) + "," +
                    "\"open_id\":" + JsonStr(s.OpenId) + "," +
                    "\"ticket\":" + JsonStr(s.Ticket) + "," +
                    "\"ts_sign\":" + JsonStr(s.TsSign) + "," +
                    "\"guard_cert\":" + JsonStr(s.GuardCert) + "," +
                    "\"guard_key\":" + JsonStr(s.GuardKey) + "," +
                    "\"user_id\":" + JsonStr(s.UserId) + "," +
                    "\"nickname\":" + JsonStr(s.Nickname) + "," +
                    "\"avatar\":" + JsonStr(s.Avatar) + "," +
                    "\"is_vip\":" + (s.IsVip ? "true" : "false") + "," +
                    "\"expires_at\":" + s.ExpiresAt.ToString(CultureInfo.InvariantCulture) + "," +
                    "\"saved_at\":" + NowUnix().ToString(CultureInfo.InvariantCulture) +
                    "}";
                byte[] body = Protect(Encoding.UTF8.GetBytes(json));
                byte[] outBytes = new byte[4 + body.Length];
                outBytes[0] = (byte)'Q'; outBytes[1] = (byte)'S'; outBytes[2] = (byte)'O'; outBytes[3] = 1;
                Buffer.BlockCopy(body, 0, outBytes, 4, body.Length);
                File.WriteAllBytes(SessionPath, outBytes);
            }
            catch (Exception ex) { Log.Warn("[qs] 保存开放平台登录态失败：" + ex.Message); }
        }

        private static byte[] Protect(byte[] data)
        {
            try
            {
                return ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] DPAPI 加密不可用，登录态将按明文保存：" + ex.Message);
                return data;
            }
        }

        private static byte[] Unprotect(byte[] data)
        {
            try { return ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser); }
            catch { return null; }
        }

        // ---------------------------------------------------------------- HTTP 小工具

        private static HttpClient CreateHttp()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            HttpClientHandler h = new HttpClientHandler();
            h.UseCookies = false;
            h.AllowAutoRedirect = true;
            h.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            h.MaxConnectionsPerServer = 8;
            HttpClient c = new HttpClient(h);
            c.Timeout = TimeSpan.FromSeconds(20);
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", SdkUa);
            return c;
        }

        private static async Task<HttpResult> SendAsync(HttpMethod method, string url, string body, string contentType,
            CancellationToken ct)
        {
            return await SendAsync(method, url, body, contentType, null, ct).ConfigureAwait(false);
        }

        private static async Task<HttpResult> SendAsync(HttpMethod method, string url, string body, string contentType,
            IDictionary<string, string> headers, CancellationToken ct)
        {
            HttpResult r = new HttpResult();
            try
            {
                using (HttpRequestMessage req = new HttpRequestMessage(method, url))
                {
                    if (body != null)
                        req.Content = new StringContent(body, Encoding.UTF8, contentType ?? "application/json; charset=UTF-8");
                    if (headers != null)
                        foreach (KeyValuePair<string, string> kv in headers)
                            req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                    using (HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
                    {
                        r.Status = (int)resp.StatusCode;
                        r.Body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        IEnumerable<string> vals;
                        if (resp.Headers.TryGetValues("bd-ticket-guard-server-data", out vals))
                            foreach (string v in vals) { r.GuardServerData = v; break; }
                    }
                }
            }
            catch (Exception ex)
            {
                r.Error = ex.Message;
                if (r.Body == null) r.Body = "";
            }
            return r;
        }

        // ---------------------------------------------------------------- 参数

        private string QrQuery()
        {
            Dictionary<string, string> p = new Dictionary<string, string>();
            p["aid"] = "1128";
            p["client_key"] = ClientKey;
            p["scope"] = Scope;
            p["state"] = "";
            p["next"] = "";
            p["jump_type"] = "native";
            p["optional_scope_check"] = "";
            p["optional_scope_uncheck"] = "";
            p["customize_params"] = "{\"source\":\"pc_auth\",\"not_skip_confirm\":\"true\"}";
            p["source_from"] = "native";
            p["device_platform"] = "android";
            p["app_identity"] = Md5Hex("com.luna.music.car");
            p["signature"] = QrSignature;
            return FormEncode(p);
        }

        private string CarParams()
        {
            Dictionary<string, string> p = new Dictionary<string, string>();
            p["aid"] = "765213";
            p["app_id"] = "765213";
            p["app_name"] = "byte_autoservice_lite";
            p["version_code"] = "100010";
            p["version_name"] = "1.0.10";
            p["channel"] = "bydSong";
            p["sdk_aid"] = "753999";
            p["caller_name"] = "luna_open_sdk";
            p["sdk_version_code"] = "100000100";
            p["sdk_version_name"] = "0.0.1";
            p["sdk_channel"] = "Test";
            p["vehicle_type"] = "BYD";
            p["device_brand"] = "BYD";
            p["device_type"] = "BYD";
            p["device_platform"] = "android";
            p["resolution"] = "1920x1080";
            p["os_version"] = "13";
            p["ac"] = "wifi";
            p["device_id"] = _deviceId;
            p["did"] = _deviceId;
            p["iid"] = _deviceId;
            p["vehicle_id"] = "qishui-" + _deviceId;
            p["_timestamp"] = NowUnix().ToString(CultureInfo.InvariantCulture);
            p["_nonce"] = new Random().Next(0, 65536).ToString(CultureInfo.InvariantCulture);
            return FormEncode(p);
        }

        private static string FormEncode(IDictionary<string, string> form)
        {
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in form)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value ?? ""));
            }
            return sb.ToString();
        }

        private static string JsonStr(string s)
        {
            if (s == null) return "\"\"";
            StringBuilder sb = new StringBuilder("\"");
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        private static string Md5Hex(string text)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(text));
                StringBuilder sb = new StringBuilder(h.Length * 2);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        // ---------------------------------------------------------------- 小工具

        private static string NormalizeDeviceId(string id)
        {
            if (!string.IsNullOrEmpty(id) && id.Length == 19)
            {
                bool digits = true;
                for (int i = 0; i < id.Length; i++)
                    if (id[i] < '0' || id[i] > '9') { digits = false; break; }
                if (digits) return id;
            }
            // 车机端要求 19 位纯数字；平台传进来的不是就现造一个（同进程内保持稳定）。
            Random r = new Random(unchecked((int)DateTime.Now.Ticks));
            StringBuilder sb = new StringBuilder(19);
            sb.Append('1' + r.Next(0, 8));
            for (int i = 0; i < 18; i++) sb.Append('0' + r.Next(0, 10));
            return sb.ToString();
        }

        private static long NormalizeExpiry(long raw)
        {
            long now = NowUnix();
            if (raw > 1000000000000L) return raw / 1000;
            if (raw > 1000000000L) return raw;
            if (raw > 0) return now + raw;
            return now + 6 * 3600;
        }

        private static bool IsAuthCode(int code)
        {
            for (int i = 0; i < AuthCodes.Length; i++) if (AuthCodes[i] == code) return true;
            return false;
        }

        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private static long NowUnix()
        {
            return (long)(DateTime.UtcNow - Epoch).TotalSeconds;
        }

        private static string Trunc(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "(null)";
            return s.Length <= n ? s : s.Substring(0, n);
        }

        /// <summary>诊断：跑一遍 ticket 交换（用假 code），把服务端原话带回来，用来验证 CSR 是否被受理。</summary>
        public static async Task<string> SelfTestTicketAsync(CancellationToken ct)
        {
            Guard g = NewGuard();
            string url = TicketUrl + "?aid=1128&client_key=" + ClientKey + "&device_platform=android";
            Dictionary<string, string> form = new Dictionary<string, string>();
            form["access_code"] = "SELFTEST";
            form["open_id"] = "0";
            Dictionary<string, string> h = new Dictionary<string, string>();
            h["bd-ticket-guard-version"] = "1";
            h["bd-ticket-guard-client-csr"] = g.Csr;
            HttpResult r = await SendAsync(HttpMethod.Post, url, FormEncode(form),
                "application/x-www-form-urlencoded", h, ct).ConfigureAwait(false);
            return "http=" + r.Status + " guard-header=" + (string.IsNullOrEmpty(r.GuardServerData) ? "无" : "有") +
                   " body=" + Trunc(r.Body, 200);
        }
    }
}
