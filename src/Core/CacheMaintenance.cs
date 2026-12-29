// Cache maintenance helpers: measure and clear rebuildable disk caches under
// %LOCALAPPDATA%\MVPlayerNative\cache (covers, lyrics, playlist/home snapshots).
// The AI enhancement cache (cache\ai) is intentionally left untouched.
using System;
using System.IO;

namespace MVPlayerNative.Core
{
    public static class CacheMaintenance
    {
        private static readonly object Gate = new object();
        private static long _cachedBytes = -1;
        private static int _cachedTick;
        private const int CacheTtlMs = 10000;

        public static long TotalBytes(bool force)
        {
            lock (Gate)
            {
                int now = Environment.TickCount;
                if (!force && _cachedBytes >= 0 && unchecked(now - _cachedTick) >= 0 && unchecked(now - _cachedTick) < CacheTtlMs)
                    return _cachedBytes;
                long total = MeasureRoot(Log.CacheDir);
                _cachedBytes = total;
                _cachedTick = now;
                return total;
            }
        }

        private static long MeasureRoot(string root)
        {
            if (string.IsNullOrEmpty(root)) return 0;
            long total = 0;
            try
            {
                if (Directory.Exists(root))
                {
                    foreach (string f in Directory.GetFiles(root))
                    {
                        if (IsSnapshotFile(f)) total += SafeLength(f);
                    }
                    total += MeasureDir(Path.Combine(root, "covers"));
                    total += MeasureDir(Path.Combine(root, "lyrics"));
                }
            }
            catch { }
            return total;
        }

        private static long MeasureDir(string dir)
        {
            long total = 0;
            try
            {
                if (!Directory.Exists(dir)) return 0;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    total += SafeLength(f);
            }
            catch { }
            return total;
        }

        private static long SafeLength(string f)
        {
            try { FileInfo fi = new FileInfo(f); return fi.Exists ? fi.Length : 0; }
            catch { return 0; }
        }

        private static bool IsSnapshotFile(string path)
        {
            try { return string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        private static void DeleteTree(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                    try { File.Delete(f); } catch { }
                }
                foreach (string d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories))
                {
                    try { if (Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d, false); } catch { }
                }
            }
            catch { }
        }

        /// <summary>
        /// Removes rebuildable cache content (covers, lyrics, JSON snapshots) and returns bytes freed.
        /// Locked/in-use files are skipped safely. cache\ai is preserved.
        /// </summary>
        public static long Clear()
        {
            lock (Gate)
            {
                string root = Log.CacheDir;
                if (string.IsNullOrEmpty(root)) return 0;
                long before = MeasureRoot(root);
                try
                {
                    if (Directory.Exists(root))
                    {
                        foreach (string f in Directory.GetFiles(root))
                        {
                            if (!IsSnapshotFile(f)) continue;
                            try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                            try { File.Delete(f); } catch { }
                        }
                    }
                    DeleteTree(Path.Combine(root, "covers"));
                    DeleteTree(Path.Combine(root, "lyrics"));
                }
                catch { }
                long after = MeasureRoot(root);
                long freed = before - after;
                if (freed < 0) freed = 0;
                _cachedBytes = after;
                _cachedTick = Environment.TickCount;
                try { Log.Info("[cache] cleared " + FormatBytes(freed) + ", remaining " + FormatBytes(after)); } catch { }
                return freed;
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024.0) return kb.ToString("0.0") + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024.0) return mb.ToString("0.0") + " MB";
            return (mb / 1024.0).ToString("0.00") + " GB";
        }
    }
}