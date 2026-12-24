// 歌词持久缓存（%LOCALAPPDATA%\MVPlayerNative\cache\lyrics\）
//
// 目标不是「把接口延迟降低」，而是让播放期看到的歌词等待为 0：
//   - 取到过的歌词全部落盘，重启后仍在；内存预热后查询是纯字典命中（微秒级）。
//   - 预取器、队列预热器、界面加载共用这一份持久缓存，任何入口命中都直接返回。
//   - 文件按歌曲 Key 的 MD5 命名；内存字典同样用这个 MD5 作为键，这样启动预热直接读文件名即可
//     建立内存索引，不需要额外索引文件，也不会出现「预热进了内存却按原始 Key 查不到」的问题。
//   - 写入先写唯一临时文件再原子替换，避免半截歌词。
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MVPlayerNative.Core
{
    internal static class LyricStore
    {
        private static readonly object MemGate = new object();
        private static readonly object DiskGate = new object();
        private static readonly Dictionary<string, string> _mem = new Dictionary<string, string>(StringComparer.Ordinal);
        private static string _root;
        private static int _warmStarted;

        private static string Root
        {
            get
            {
                if (_root == null)
                {
                    string dir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    _root = Path.Combine(Path.Combine(Path.Combine(dir, "MVPlayerNative"), "cache"), "lyrics");
                    try { Directory.CreateDirectory(_root); } catch { }
                }
                return _root;
            }
        }

        /// <summary>歌曲 Key → 缓存文件/内存索引 ID（MD5 十六进制）。</summary>
        private static string KeyId(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            try
            {
                using (var md5 = MD5.Create())
                {
                    byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(key));
                    var sb = new StringBuilder(32);
                    for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return null; }
        }

        private static string PathForId(string id)
        {
            return string.IsNullOrEmpty(id) ? null : Path.Combine(Root, id + ".lrc");
        }

        /// <summary>内存里是否已有这首歌的歌词（不做磁盘 IO，给入队过滤这种高频路径用）。</summary>
        public static bool HasMemory(string key)
        {
            string id = KeyId(key);
            if (id == null) return false;
            lock (MemGate) { return _mem.ContainsKey(id); }
        }

        /// <summary>同步命中：先查内存，再查磁盘；命中后自动回填内存。查不到返回 false。</summary>
        public static bool TryGet(string key, out string text)
        {
            text = null;
            string id = KeyId(key);
            if (id == null) return false;
            lock (MemGate)
            {
                if (_mem.TryGetValue(id, out text)) return !string.IsNullOrEmpty(text);
            }
            string p = PathForId(id);
            if (p == null) return false;
            try
            {
                if (!File.Exists(p)) return false;
                var fi = new FileInfo(p);
                if (fi.Length <= 0 || fi.Length > 2L * 1024 * 1024) return false;
                string got = File.ReadAllText(p, Encoding.UTF8);
                if (string.IsNullOrEmpty(got)) return false;
                lock (MemGate) { _mem[id] = got; }
                text = got;
                return true;
            }
            catch { return false; }
        }

        /// <summary>写入内存并立刻落盘；空歌词不缓存（下次允许重试）。</summary>
        public static void Save(string key, string text)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(text)) return;
            string id = KeyId(key);
            if (id == null) return;
            lock (MemGate) { _mem[id] = text; }
            string p = PathForId(id);
            if (p == null) return;
            lock (DiskGate)
            {
                string tmp = null;
                try
                {
                    Directory.CreateDirectory(Root);
                    tmp = p + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllText(tmp, text, new UTF8Encoding(false));
                    if (File.Exists(p)) File.Delete(p);
                    File.Move(tmp, p);
                    tmp = null;
                }
                catch (Exception ex)
                {
                    Log.Warn("[lyric-store] 歌词落盘失败：" + ex.Message);
                }
                finally
                {
                    if (tmp != null) { try { File.Delete(tmp); } catch { } }
                }
            }
        }

        /// <summary>启动时后台把磁盘里已有歌词全部读进内存，之后播放命中不需要任何磁盘 IO。</summary>
        public static void BeginWarm()
        {
            if (Interlocked.CompareExchange(ref _warmStarted, 1, 0) != 0) return;
            Task.Run(delegate
            {
                int t0 = Environment.TickCount;
                int loaded = 0, failed = 0;
                try
                {
                    var dir = new DirectoryInfo(Root);
                    if (dir.Exists)
                    {
                        FileInfo[] files = dir.GetFiles("*.lrc");
                        for (int i = 0; i < files.Length; i++)
                        {
                            try
                            {
                                if (files[i].Length <= 0 || files[i].Length > 2L * 1024 * 1024) continue;
                                string text = File.ReadAllText(files[i].FullName, Encoding.UTF8);
                                if (string.IsNullOrEmpty(text)) continue;
                                string id = Path.GetFileNameWithoutExtension(files[i].Name);
                                lock (MemGate) { _mem[id] = text; }
                                loaded++;
                            }
                            catch { failed++; }
                        }
                    }
                    Log.Info("[lyric-store] 启动预热完成：" + loaded + " 首歌词常驻内存"
                             + (failed > 0 ? "（" + failed + " 个文件读取失败）" : "")
                             + " · " + (Environment.TickCount - t0) + "ms");
                }
                catch (Exception ex) { Log.Warn("[lyric-store] 启动预热失败：" + ex.Message); }
            });
        }
    }
}