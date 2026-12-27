using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MVPlayerNative.Core
{
    /// <summary>
    /// 从本机浏览器（Edge / Chrome）的 Cookies 数据库里直接读各平台登录态，
    /// 省掉手动复制粘贴 Cookie 的麻烦。
    ///
    /// 实现要点：
    ///  - Windows 10 自带 winsqlite3.dll，直接 P/Invoke，不引第三方库；
    ///  - Cookies 库被浏览器独占，先复制到临时目录再打开；
    ///  - encrypted_value 分两种：老版本是纯 DPAPI，Chrome 80+ 是 "v10" 前缀 + AES-256-GCM
    ///    （密钥在 Local State 的 encrypted_key 里，本身又被 DPAPI 保护）。两种都试。
    /// </summary>
    public static class BrowserCookie
    {
        // ---------------- sqlite3 ----------------
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, IntPtr tail);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr stmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_text(IntPtr stmt, int i);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_blob(IntPtr stmt, int i);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_bytes(IntPtr stmt, int i);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr stmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr db);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_errmsg(IntPtr db);

        // ---------------- DPAPI ----------------
        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr,
            IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        private static byte[] Unprotect(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            var inBlob = new DataBlob();
            var outBlob = new DataBlob();
            IntPtr pin = IntPtr.Zero;
            try
            {
                pin = Marshal.AllocHGlobal(data.Length);
                Marshal.Copy(data, 0, pin, data.Length);
                inBlob.cbData = data.Length;
                inBlob.pbData = pin;
                if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outBlob))
                    return null;
                var res = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, res, 0, outBlob.cbData);
                return res;
            }
            catch { return null; }
            finally
            {
                if (pin != IntPtr.Zero) Marshal.FreeHGlobal(pin);
                if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
            }
        }

        // ---------------- Chromium v10/v11 AES-GCM 解密 ----------------
        // 现代 Edge/Chrome 把 cookie 用 AES-256-GCM 加密（前缀 v10/v11），主密钥放在
        // User Data\Local State 的 os_crypt.encrypted_key（DPAPI 保护）。
        // 若启用 App-Bound Encryption（APPB / cookie v20），需要 COM 提权，本方法解不开，
        // 由上层提示改用扫码或粘贴 Cookie。

        [DllImport("bcrypt.dll")]
        private static extern int BCryptOpenAlgorithmProvider(out IntPtr phAlgorithm, string pszAlgId, string pszImplementation, uint dwFlags);
        [DllImport("bcrypt.dll")]
        private static extern int BCryptSetProperty(IntPtr hObject, string pszProperty, byte[] pbInput, int cbInput, uint dwFlags);
        [DllImport("bcrypt.dll")]
        private static extern int BCryptGenerateSymmetricKey(IntPtr hAlgorithm, out IntPtr phKey, IntPtr pbKeyObject, int cbKeyObject, byte[] pbSecret, int cbSecret, uint dwFlags);
        [DllImport("bcrypt.dll")]
        private static extern int BCryptDecrypt(IntPtr hKey, byte[] pbInput, int cbInput, ref BCRYPT_AUTH_INFO pPaddingInfo, IntPtr pbIV, int cbIV, byte[] pbOutput, int cbOutput, out int pcbResult, uint dwFlags);
        [DllImport("bcrypt.dll")]
        private static extern int BCryptDestroyKey(IntPtr hKey);
        [DllImport("bcrypt.dll")]
        private static extern int BCryptCloseAlgorithmProvider(IntPtr hAlgorithm, uint dwFlags);

        [StructLayout(LayoutKind.Sequential)]
        private struct BCRYPT_AUTH_INFO
        {
            public int cbSize;
            public int dwInfoVersion;
            public IntPtr pbNonce;
            public int cbNonce;
            public IntPtr pbAuthData;
            public int cbAuthData;
            public IntPtr pbTag;
            public int cbTag;
            public IntPtr pbMacContext;
            public int cbMacContext;
            public int cbAAD;
            public long cbData;
            public int dwFlags;
        }

        private static readonly Dictionary<string, byte[]> _masterKeys =
            new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _keyLock = new object();

        /// <summary>按 Cookies 文件路径推导 User Data 根目录（...\User Data）。</summary>
        private static string UserDataRoot(string dbPath)
        {
            try
            {
                var d = new DirectoryInfo(Path.GetDirectoryName(dbPath));
                while (d != null)
                {
                    if (string.Equals(d.Name, "User Data", StringComparison.OrdinalIgnoreCase)) return d.FullName;
                    d = d.Parent;
                }
            }
            catch { }
            return null;
        }

        /// <summary>读 Local State 的 DPAPI 主密钥；APPB（App-Bound）或失败返回 null。</summary>
        private static byte[] GetMasterKey(string dbPath, out bool appBound)
        {
            appBound = false;
            string root = UserDataRoot(dbPath);
            if (string.IsNullOrEmpty(root)) return null;

            lock (_keyLock)
            {
                byte[] cached;
                if (_masterKeys.TryGetValue(root, out cached)) return cached;
            }

            byte[] key = null;
            try
            {
                string lsPath = Path.Combine(root, "Local State");
                if (File.Exists(lsPath))
                {
                    string json = File.ReadAllText(lsPath, Encoding.UTF8);
                    string encKey = J.Parse(json).At("os_crypt").Str("encrypted_key");
                    if (!string.IsNullOrEmpty(encKey))
                    {
                        byte[] raw = Convert.FromBase64String(encKey);
                        if (raw.Length > 5 && raw[0] == (byte)'D' && raw[1] == (byte)'P' &&
                            raw[2] == (byte)'A' && raw[3] == (byte)'P' && raw[4] == (byte)'I')
                        {
                            var body = new byte[raw.Length - 5];
                            Array.Copy(raw, 5, body, 0, body.Length);
                            key = Unprotect(body);
                        }
                        else if (raw.Length > 4 && raw[0] == (byte)'A' && raw[1] == (byte)'P' &&
                                 raw[2] == (byte)'P' && raw[3] == (byte)'B')
                        {
                            appBound = true;
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("读取浏览器 Local State 主密钥失败：" + ex.Message); }

            if (key != null && key.Length == 32)
            {
                lock (_keyLock) { _masterKeys[root] = key; }
            }
            return key;
        }

        /// <summary>AES-256-GCM 解密（Chromium 布局：12B nonce + 密文 + 16B tag）。</summary>
        private static byte[] AesGcmDecrypt(byte[] key, byte[] nonce, byte[] tag, byte[] cipher)
        {
            IntPtr hAlg = IntPtr.Zero, hKey = IntPtr.Zero;
            GCHandle hN = default(GCHandle), hT = default(GCHandle);
            try
            {
                if (BCryptOpenAlgorithmProvider(out hAlg, "AES", null, 0) != 0) return null;
                byte[] mode = Encoding.Unicode.GetBytes("ChainingModeGCM\0");
                if (BCryptSetProperty(hAlg, "ChainingMode", mode, mode.Length, 0) != 0) return null;
                if (BCryptGenerateSymmetricKey(hAlg, out hKey, IntPtr.Zero, 0, key, key.Length, 0) != 0) return null;

                var info = new BCRYPT_AUTH_INFO();
                info.cbSize = Marshal.SizeOf(typeof(BCRYPT_AUTH_INFO));
                info.dwInfoVersion = 1;
                hN = GCHandle.Alloc(nonce, GCHandleType.Pinned);
                hT = GCHandle.Alloc(tag, GCHandleType.Pinned);
                info.pbNonce = hN.AddrOfPinnedObject();
                info.cbNonce = nonce.Length;
                info.pbTag = hT.AddrOfPinnedObject();
                info.cbTag = tag.Length;

                var outBuf = new byte[cipher.Length];
                int outLen;
                int st = BCryptDecrypt(hKey, cipher, cipher.Length, ref info,
                    IntPtr.Zero, 0, outBuf, outBuf.Length, out outLen, 0);
                if (st != 0) return null;
                if (outLen != outBuf.Length)
                {
                    var trimmed = new byte[outLen];
                    Array.Copy(outBuf, trimmed, outLen);
                    outBuf = trimmed;
                }
                return outBuf;
            }
            catch { return null; }
            finally
            {
                if (hN.IsAllocated) hN.Free();
                if (hT.IsAllocated) hT.Free();
                if (hKey != IntPtr.Zero) { try { BCryptDestroyKey(hKey); } catch { } }
                if (hAlg != IntPtr.Zero) { try { BCryptCloseAlgorithmProvider(hAlg, 0); } catch { } }
            }
        }

        // ---------------- 浏览器位置 ----------------
        /// <summary>返回所有可用的 Cookies 数据库路径（Edge 优先，其次 Chrome）。</summary>
        public static List<string> CookieDbPaths()
        {
            var list = new List<string>();
            try
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string[] roots = {
                    Path.Combine(local, "Microsoft", "Edge", "User Data"),
                    Path.Combine(local, "Google", "Chrome", "User Data")
                };
                foreach (var root in roots)
                {
                    if (!Directory.Exists(root)) continue;
                    string def = Path.Combine(root, "Default", "Network", "Cookies");
                    if (File.Exists(def)) list.Add(def);
                    string def2 = Path.Combine(root, "Default", "Cookies");   // 老版本布局
                    if (File.Exists(def2)) list.Add(def2);
                    // 其它 profile（Profile 1/2…）
                    try
                    {
                        foreach (var dir in Directory.GetDirectories(root, "Profile *"))
                        {
                            string p1 = Path.Combine(dir, "Network", "Cookies");
                            if (File.Exists(p1)) list.Add(p1);
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        /// <summary>
        /// 读某个浏览器库里所有 cookie，返回 host → "k=v; k=v" 的字典。
        /// 失败（库被占用/格式不认识）返回空字典，不抛异常。
        /// </summary>
        public static Dictionary<string, string> ReadAll(string dbPath)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(dbPath)) return result;

            string tmp = null;
            try
            {
                // 复制一份再读，避免和浏览器抢锁
                tmp = Path.Combine(Path.GetTempPath(), "mvcookies_" + Guid.NewGuid().ToString("N") + ".db");
                File.Copy(dbPath, tmp, true);
            }
            catch (Exception ex)
            {
                // Edge/Chrome 运行时可能独占锁库；明确记录，避免上层只看到“没读到”
                Log.Warn("复制浏览器 Cookie 库失败（浏览器可能正在运行并独占文件）：" + ex.Message);
                return result;
            }

            bool appBound = false;
            byte[] masterKey = GetMasterKey(dbPath, out appBound);
            int gcmFail = 0, v20 = 0;

            IntPtr db = IntPtr.Zero;
            try
            {
                byte[] pathBytes = Encoding.UTF8.GetBytes(tmp + "\0");
                if (sqlite3_open_v2(pathBytes, out db, 1 /*READONLY*/, IntPtr.Zero) != 0)
                {
                    Log.Warn("浏览器 cookie 库打不开：" + Marshal.PtrToStringAnsi(sqlite3_errmsg(db)));
                    return result;
                }

                string sql = "SELECT host_key, name, encrypted_value, value FROM cookies";
                IntPtr stmt = IntPtr.Zero;
                byte[] sqlBytes = Encoding.UTF8.GetBytes(sql + "\0");
                if (sqlite3_prepare_v2(db, sqlBytes, sqlBytes.Length, out stmt, IntPtr.Zero) != 0)
                {
                    Log.Warn("浏览器 cookie 查询失败：" + Marshal.PtrToStringAnsi(sqlite3_errmsg(db)));
                    return result;
                }

                var hosts = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    while (sqlite3_step(stmt) == 100 /*SQLITE_ROW*/)
                    {
                        string host = ColumnText(stmt, 0);
                        string name = ColumnText(stmt, 1);
                        if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(name)) continue;

                        string val = "";
                        int nBytes = sqlite3_column_bytes(stmt, 2);
                        if (nBytes > 0)
                        {
                            IntPtr p = sqlite3_column_blob(stmt, 2);
                            if (p != IntPtr.Zero)
                            {
                                var enc = new byte[nBytes];
                                Marshal.Copy(p, enc, 0, nBytes);
                                val = Decrypt(enc, masterKey, ref gcmFail, ref v20);
                            }
                        }
                        if (string.IsNullOrEmpty(val)) val = ColumnText(stmt, 3);
                        if (string.IsNullOrEmpty(val)) continue;

                        host = host.TrimStart('.');
                        StringBuilder sb;
                        if (!hosts.TryGetValue(host, out sb)) { sb = new StringBuilder(); hosts[host] = sb; }
                        if (sb.Length > 0) sb.Append("; ");
                        sb.Append(name).Append('=').Append(val);
                    }
                }
                finally { try { sqlite3_finalize(stmt); } catch { } }

                foreach (var kv in hosts) result[kv.Key] = kv.Value.ToString();

                if (v20 > 0)
                    Log.Warn("检测到新版 App-Bound 加密 Cookie（v20），本机暂不支持自动读取，请改用扫码或粘贴 Cookie");
                else if (gcmFail > 0 && (masterKey == null || appBound))
                    Log.Warn("Cookie 为 v10/v11 加密但取不到可用主密钥（可能已启用 App-Bound），自动读取失败");
            }
            catch (Exception ex) { Log.Warn("读浏览器 cookie 出错：" + ex.Message); }
            finally
            {
                if (db != IntPtr.Zero) { try { sqlite3_close(db); } catch { } }
                try { if (tmp != null) File.Delete(tmp); } catch { }
            }
            return result;
        }

        private static string ColumnText(IntPtr stmt, int i)
        {
            IntPtr p = sqlite3_column_text(stmt, i);
            return p == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(p);
        }

        /// <summary>
        /// encrypted_value 解密：v10/v11 走 AES-GCM（主密钥来自 Local State）；
        /// v20 是 App-Bound，暂不支持；无前缀的老格式直接 DPAPI。
        /// </summary>
        private static string Decrypt(byte[] enc, byte[] masterKey, ref int gcmFail, ref int v20)
        {
            if (enc == null || enc.Length == 0) return null;

            if (enc.Length > 3 && enc[0] == 'v' && enc[1] == '2' && enc[2] == '0')
            {
                v20++;
                return null;
            }

            bool isV10 = enc.Length > 3 && enc[0] == 'v' && enc[1] == '1' &&
                        (enc[2] == '0' || enc[2] == '1');
            if (isV10)
            {
                // Chromium 布局：3 字节版本 + 12B nonce + 密文 + 16B tag
                const int nonceLen = 12, tagLen = 16;
                if (masterKey != null && enc.Length > 3 + nonceLen + tagLen)
                {
                    var nonce = new byte[nonceLen];
                    var tag = new byte[tagLen];
                    int cipherLen = enc.Length - 3 - nonceLen - tagLen;
                    var cipher = new byte[cipherLen];
                    Array.Copy(enc, 3, nonce, 0, nonceLen);
                    Array.Copy(enc, 3 + nonceLen, cipher, 0, cipherLen);
                    Array.Copy(enc, 3 + nonceLen + cipherLen, tag, 0, tagLen);
                    byte[] plain = AesGcmDecrypt(masterKey, nonce, tag, cipher);
                    if (plain != null) return PlainToString(plain);
                }
                gcmFail++;
                return null;
            }

            // 老版本：纯 DPAPI
            return PlainToString(Unprotect(enc));
        }

        /// <summary>解密后的明文：Chrome 80+ 前 32 字节是 SHA256(host_key)，能认出就跳过。</summary>
        private static string PlainToString(byte[] plain)
        {
            if (plain == null || plain.Length == 0) return null;
            if (plain.Length > 32 && LooksLikeCookieValue(plain, 32))
                return Encoding.UTF8.GetString(plain, 32, plain.Length - 32);
            if (LooksLikeCookieValue(plain, 0))
                return Encoding.UTF8.GetString(plain, 0, plain.Length);
            return Encoding.UTF8.GetString(plain);
        }

        private static bool LooksLikeCookieValue(byte[] b, int off)
        {
            int n = b.Length - off;
            if (n <= 0) return false;
            for (int i = off; i < b.Length; i++)
            {
                byte c = b[i];
                if (c < 0x20 || c > 0x7E) return false;   // 非可见 ASCII 就当没剥对
            }
            return true;
        }

        /// <summary>
        /// 按平台域名从浏览器 cookie 里拼出登录 Cookie 串。
        /// src 取 Src.NetEase / Src.QQ / Src.Kugou / Src.Qishui。
        /// 找不到返回 null。
        /// </summary>
        public static string ForPlatform(string src)
        {
            string[] hosts;
            string[] mustHave;
            if (src == Src.NetEase) { hosts = new[] { "music.163.com", "163.com", "interface.music.163.com" }; mustHave = new[] { "MUSIC_U" }; }
            else if (src == Src.QQ) { hosts = new[] { "y.qq.com", "qq.com", "c.y.qq.com" }; mustHave = new[] { "qm_keyst", "qqmusic_key", "wxskey", "p_skey" }; }
            else if (src == Src.Kugou) { hosts = new[] { "kugou.com", "www.kugou.com", "login-user.kugou.com" }; mustHave = new[] { "t", "token", "KuGoo" }; }
            else if (src == Src.Qishui) { hosts = new[] { "douyin.com", "qishui.com", "api.qishui.com", "music.douyin.com" }; mustHave = new[] { "sessionid", "sessionid_ss", "sid_guard", "sid_tt" }; }
            else return null;

            var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var db in CookieDbPaths())
            {
                var one = ReadAll(db);
                if (one.Count == 0) continue;
                foreach (var kv in one)
                {
                    bool match = false;
                    foreach (var h in hosts)
                        if (kv.Key.Equals(h, StringComparison.OrdinalIgnoreCase) ||
                            kv.Key.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)) { match = true; break; }
                    if (!match) continue;

                    // 拆开再合并，同名键保留第一个
                    foreach (var part in kv.Value.Split(';'))
                    {
                        var t = part.Trim();
                        if (t.Length == 0) continue;
                        int eq = t.IndexOf('=');
                        if (eq <= 0) continue;
                        var k = t.Substring(0, eq).Trim();
                        if (!all.ContainsKey(k)) all[k] = t.Substring(eq + 1).Trim();
                    }
                }
                if (HasAny(all, mustHave)) break;   // 这个库已经拿到关键键，不用再试下一个
            }

            if (!HasAny(all, mustHave)) return null;
            var sb = new StringBuilder();
            foreach (var kv in all)
            {
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.ToString();
        }

        private static bool HasAny(Dictionary<string, string> d, string[] keys)
        {
            foreach (var k in keys) if (d.ContainsKey(k)) return true;
            return false;
        }
    }
}
