// 封面磁盘缓存（%LOCALAPPDATA%\MVPlayerNative\cache\covers\）
//
// 为什么需要它：封面以前只在内存里（Song.CoverImage / Playlist.CoverImage），
// 每次启动都得把首页几十张图重新下一遍。跨境线路单张 200-800ms，
// 所以"歌单名字秒出、封面一张张慢慢亮"就是用户说的"数据加载慢"。
// 这里把图片按 URL 落盘，二次启动直接读本地文件（单张 <5ms），首屏瞬间满图。
//
// 容量控制：最多 CoverMaxFiles 个文件 / 大约 CoverMaxBytes 字节，
// 超了先按最后写入时间删最旧的一批（启动时清一次，不占渲染时间）。
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MVPlayerNative.Core
{
    public static class CoverStore
    {
        private const int CoverMaxFiles = 3000;
        private const long CoverMaxBytes = 200L * 1024 * 1024;   // 200MB

        private static string _root;
        private static readonly object Gate = new object();

        private static string Root
        {
            get
            {
                if (_root == null)
                {
                    string dir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    _root = Path.Combine(Path.Combine(Path.Combine(dir, "MVPlayerNative"), "cache"), "covers");
                    try { Directory.CreateDirectory(_root); } catch { }
                }
                return _root;
            }
        }

        /// <summary>URL → 文件名。同一个地址永远落到同一个文件，换 CDN 参数会另存一份（无所谓）。</summary>
        private static string PathFor(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            try
            {
                using (var md5 = MD5.Create())
                {
                    byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(url));
                    var sb = new StringBuilder(40);
                    for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                    sb.Append(".img");
                    return Path.Combine(Root, sb.ToString());
                }
            }
            catch { return null; }
        }

        /// <summary>命中就返回原始图片字节，没有返回 null（调用方自己去下载）。</summary>
        public static byte[] TryLoad(string url)
        {
            string p = PathFor(url);
            if (p == null) return null;
            try
            {
                if (!File.Exists(p)) return null;
                // 空文件是上次写到一半被杀留下的，删掉当没命中
                var fi = new FileInfo(p);
                if (fi.Length < 256) { try { fi.Delete(); } catch { } return null; }
                return File.ReadAllBytes(p);
            }
            catch { return null; }
        }

        /// <summary>把下载到的图片存盘。失败静默——缓存不是功能，不能因为写不了盘就报错。</summary>
        public static void Save(string url, byte[] bytes)
        {
            if (bytes == null || bytes.Length < 256) return;
            string p = PathFor(url);
            if (p == null) return;
            try
            {
                lock (Gate)
                {
                    string tmp = p + ".tmp";
                    File.WriteAllBytes(tmp, bytes);
                    if (File.Exists(p)) File.Delete(p);
                    File.Move(tmp, p);
                }
            }
            catch { }
        }

        /// <summary>
        /// 启动时清一次超量缓存。放后台线程调，别占首屏时间。
        /// </summary>
        public static void PruneAsync()
        {
            System.Threading.Tasks.Task.Run((Action)Prune);
        }

        private static void Prune()
        {
            try
            {
                var dir = new DirectoryInfo(Root);
                if (!dir.Exists) return;
                FileInfo[] files = dir.GetFiles("*.img");
                if (files.Length <= CoverMaxFiles) return;

                long total = 0;
                var all = new List<FileInfo>(files.Length);
                for (int i = 0; i < files.Length; i++) { total += files[i].Length; all.Add(files[i]); }
                if (files.Length <= CoverMaxFiles && total <= CoverMaxBytes) return;

                // 最旧的先删，删到目标以内（留 10% 余量，免得每次启动都删）
                all.Sort(delegate (FileInfo a, FileInfo b) { return a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc); });
                int targetFiles = (int)(CoverMaxFiles * 0.9);
                long targetBytes = (long)(CoverMaxBytes * 0.9);
                int idx = 0;
                while (idx < all.Count && (all.Count - idx > targetFiles || total > targetBytes))
                {
                    total -= all[idx].Length;
                    try { all[idx].Delete(); } catch { }
                    idx++;
                }
                Log.Info("封面缓存清理：删除 " + idx + " 张，剩余 " + (all.Count - idx) + " 张 / " + (total / 1024) + "KB");
            }
            catch (Exception ex) { Log.Warn("封面缓存清理失败：" + ex.Message); }
        }
    }
}
