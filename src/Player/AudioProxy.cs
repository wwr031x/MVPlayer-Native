// 迷你 HTTP 代理：QQ/酷狗/汽水的 CDN 要 Referer/UA 才肯给流，而 WPF MediaPlayer 没法自定义请求头。
// 所以在本地起一个 TcpListener（不用 HttpListener，避免 netsh urlacl 需要管理员），
// 把 MediaPlayer 的请求转发到真实 URL，并补上 Referer / UA / Range。
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Player
{
    internal sealed class AudioProxy : IDisposable
    {
        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;
        private int _port;

        /// <summary>目标 URL 表：token → (url, referer)。</summary>
        private readonly Dictionary<string, ProxyTarget> _map = new Dictionary<string, ProxyTarget>();
        private readonly object _gate = new object();
        private int _seq;

        private sealed class ProxyTarget
        {
            public string Url;
            public string Referer;
            public string Cookie;
        }

        public int Port { get { return _port; } }
        public bool Running { get { return _running; } }

        public void Start()
        {
            if (_running) return;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    int p = attempt == 0 ? 18321 : 18321 + attempt;
                    var l = new TcpListener(IPAddress.Loopback, p);
                    l.Start(64);
                    _listener = l;
                    _port = ((IPEndPoint)l.LocalEndpoint).Port;
                    break;
                }
                catch (SocketException) { }
            }
            if (_listener == null)
            {
                Log.Error("音频代理启动失败（端口都被占用）");
                return;
            }
            _running = true;
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "audio-proxy" };
            _acceptThread.Start();
            Log.Info("音频代理已启动 127.0.0.1:" + _port);
        }

        /// <summary>注册一个要代理的流地址，返回给 MediaPlayer 用的本地地址。</summary>
        public string Register(string url, string referer, string cookie)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (!_running) Start();
            if (!_running) return url;   // 代理起不来就直接给原地址（有些源站不校验 Referer）
            string token;
            lock (_gate)
            {
                _seq++;
                token = _seq.ToString("x") + "-" + (url.GetHashCode() & 0x7fffffff).ToString("x");
                _map[token] = new ProxyTarget { Url = url, Referer = referer, Cookie = cookie };
                // 只保留最近 40 个，避免长期跑涨内存
                if (_map.Count > 40)
                {
                    var keys = new List<string>(_map.Keys);
                    for (int i = 0; i < keys.Count - 20; i++) _map.Remove(keys[i]);
                }
            }
            return "http://127.0.0.1:" + _port + "/s/" + token;
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    var client = _listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
                }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex)
                {
                    if (_running) Log.Warn("代理 accept 异常：" + ex.Message);
                    Thread.Sleep(30);
                }
            }
        }

        private void HandleClient(TcpClient client)
        {
            string target = null;
            try
            {
                client.NoDelay = true;
                client.ReceiveTimeout = 20000;
                client.SendTimeout = 20000;
                using (client)
                using (var stream = client.GetStream())
                {
                    var header = ReadHeaders(stream);
                    if (header == null || header.Length == 0) return;

                    var lines = header.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    var first = lines[0].Split(' ');
                    if (first.Length < 2) return;
                    var method = first[0].ToUpperInvariant();
                    var path = first[1];

                    if (path == "/ping")
                    {
                        WriteAscii(stream, "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
                        return;
                    }

                    string range = null;
                    foreach (var ln in lines)
                    {
                        if (ln.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                            range = ln.Substring(6).Trim();
                        if (ln.StartsWith("Icy-MetaData:", StringComparison.OrdinalIgnoreCase)) { }
                    }

                    if (!path.StartsWith("/s/", StringComparison.Ordinal)) { WriteError(stream, "404 Not Found"); return; }
                    var token = path.Substring(3);
                    var q = token.IndexOf('?');
                    if (q >= 0) token = token.Substring(0, q);

                    ProxyTarget t;
                    lock (_gate) _map.TryGetValue(token, out t);
                    if (t == null) { WriteError(stream, "404 Not Found"); return; }
                    target = t.Url;

                    if (method == "HEAD") { WriteError(stream, "405 Method Not Allowed"); return; }

                    Forward(stream, t, range);
                }
            }
            catch (IOException) { /* 客户端断开（MediaPlayer 切歌时很常见），不算错 */ }
            catch (Exception ex)
            {
                Log.Warn("代理转发失败 " + NetSession.Trim(target ?? "") + " :: " + ex.Message);
            }
        }

        private static void Forward(NetworkStream outStream, ProxyTarget t, string range)
        {
            var uri = new Uri(t.Url);
            var req = (HttpWebRequest)WebRequest.Create(uri);
            req.Method = "GET";
            req.Timeout = 20000;
            req.ReadWriteTimeout = 25000;
            req.AllowAutoRedirect = true;
            req.UserAgent = NetSession.DesktopUa;
            req.Accept = "*/*";
            req.KeepAlive = false;
            req.Proxy = null;                       // 别走系统代理，否则本地回环会绕出去
            if (!string.IsNullOrEmpty(t.Referer)) req.Referer = t.Referer;
            if (!string.IsNullOrEmpty(t.Cookie)) req.Headers["Cookie"] = t.Cookie;
            if (!string.IsNullOrEmpty(range)) req.AddRange(range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)
                ? ParseRange(range.Substring(6)) : 0);

            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                var sb = new StringBuilder();
                int code = (int)resp.StatusCode;
                sb.Append("HTTP/1.1 ").Append(code).Append(' ').Append(resp.StatusDescription).Append("\r\n");
                // MediaPlayer（WMP 内核）对 Content-Type: application/octet-stream 会直接报
                // 0xC00D11BA「需要编解码器」，网易云 CDN 的 m4a 有时就返回 octet-stream。
                // 所以按扩展名给一个明确的音频 MIME，不要无脑透传上游。
                string ct = GuessAudioMime(uri.AbsolutePath, resp.ContentType);
                sb.Append("Content-Type: ").Append(ct).Append("\r\n");
                long len = resp.ContentLength;
                if (len >= 0) sb.Append("Content-Length: ").Append(len).Append("\r\n");
                if (!string.IsNullOrEmpty(resp.Headers["Content-Range"]))
                    sb.Append("Content-Range: ").Append(resp.Headers["Content-Range"]).Append("\r\n");
                sb.Append("Accept-Ranges: bytes\r\n");
                sb.Append("Access-Control-Allow-Origin: *\r\n");
                sb.Append("Connection: close\r\n\r\n");
                WriteAscii(outStream, sb.ToString());

                using (var src = resp.GetResponseStream())
                {
                    if (src == null) return;
                    var buf = new byte[64 * 1024];
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        outStream.Write(buf, 0, n);
                        outStream.Flush();
                    }
                }
            }
        }

        /// <summary>
        /// 按 URL 扩展名推断音频 MIME。上游给的是 octet-stream（或干脆没给）时，
        /// WMP 内核会当成"未知格式"直接 0xC00D11BA，所以这里必须自己给准。
        /// </summary>
        private static string GuessAudioMime(string path, string upstream)
        {
            string p = (path ?? "").ToLowerInvariant();
            if (p.EndsWith(".mp3", StringComparison.Ordinal)) return "audio/mpeg";
            if (p.EndsWith(".m4a", StringComparison.Ordinal)) return "audio/mp4";
            if (p.EndsWith(".aac", StringComparison.Ordinal)) return "audio/aac";
            if (p.EndsWith(".flac", StringComparison.Ordinal)) return "audio/flac";
            if (p.EndsWith(".wav", StringComparison.Ordinal)) return "audio/wav";
            if (p.EndsWith(".ogg", StringComparison.Ordinal)) return "audio/ogg";
            if (p.EndsWith(".m4s", StringComparison.Ordinal)) return "audio/mp4";
            // 扩展名不可用时才看上游；只认音频类型，octet-stream 一律按 mp3 兜底。
            if (!string.IsNullOrEmpty(upstream))
            {
                string u = upstream.Trim();
                int semi = u.IndexOf(';');
                if (semi > 0) u = u.Substring(0, semi).Trim();
                string ul = u.ToLowerInvariant();
                // 汽水无损档常返回 video/mp4（容器里装 FLAC/AAC），WMP 只认 audio/*，这里统一归一化。
                if (ul == "video/mp4") return "audio/mp4";
                if (ul == "audio/x-flac" || ul == "application/x-flac") return "audio/flac";
                if (ul == "audio/mp3" || ul == "audio/mpeg3") return "audio/mpeg";
                if (ul.StartsWith("audio/", StringComparison.Ordinal)) return ul;
            }
            return "audio/mpeg";
        }

        private static long ParseRange(string s)
        {
            // "0-" / "12345-" / "0-100"
            var dash = s.IndexOf('-');
            if (dash <= 0) return 0;
            long v;
            return long.TryParse(s.Substring(0, dash), out v) ? v : 0;
        }

        private static string ReadHeaders(NetworkStream stream)
        {
            var buf = new List<byte>(2048);
            var one = new byte[1];
            int guard = 0;
            while (guard++ < 16384)
            {
                int n = stream.Read(one, 0, 1);
                if (n <= 0) break;
                buf.Add(one[0]);
                int c = buf.Count;
                if (c >= 4 && buf[c - 4] == 13 && buf[c - 3] == 10 && buf[c - 2] == 13 && buf[c - 1] == 10)
                    break;
            }
            return Encoding.UTF8.GetString(buf.ToArray());
        }

        private static void WriteAscii(Stream s, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            s.Write(bytes, 0, bytes.Length);
            s.Flush();
        }

        private static void WriteError(Stream s, string status)
        {
            WriteAscii(s, "HTTP/1.1 " + status + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        }

        public void Dispose()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
            _listener = null;
        }
    }
}
