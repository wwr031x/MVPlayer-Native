// 磁盘缓存（%LOCALAPPDATA%\MVPlayerNative\cache\）：
//   1) home.json        —— 主页快照（我的歌单 / 每日推荐 / 推荐歌单，按平台分组）
//                          热启动时先铺满首屏、再后台刷新（热启动目标 ≤400ms）
//   2) mine-{src}.json  —— 单平台「我的歌单」
//   3) daily-{src}.json —— 单平台「每日推荐」
//   4) tracks-{src}-{id}.json —— 单个歌单的曲目（点开歌单时直接命中，目标 ≤500ms）
// 全部按「时间戳 + TTL」过期；写入走 .tmp 再 Move，避免进程被杀留下半个 JSON。
// 说明：这里手写 JSON 而不是复用 JavaScriptSerializer —— Song/Playlist 上有 Image 字段，
// 直接序列化会炸；而且缓存的字段集合要稳定，手写更可控。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MVPlayerNative.Core
{
    /// <summary>一次主页快照：按平台分组，某个平台本轮拉失败/超时就用上一轮的旧格补上。</summary>
    public sealed class HomeSnapshot
    {
        public long At;
        public List<Playlist> Cards = new List<Playlist>();     // 上次最终展示的 HomeCards（已筛选、已排序）
        public List<Song> Daily = new List<Song>();             // 上次的 DailySongs（网易云那张 Hero 卡）
        public Dictionary<string, List<Playlist>> Mine = new Dictionary<string, List<Playlist>>();
        public List<Playlist> Reco = new List<Playlist>();      // 网易云每日推荐歌单（或热门推荐兜底）
        public Dictionary<string, List<Song>> Dailies = new Dictionary<string, List<Song>>();

        public List<Playlist> GetMine(string src)
        {
            List<Playlist> l;
            return (src != null && Mine.TryGetValue(src, out l)) ? l : null;
        }

        public List<Song> GetDaily(string src)
        {
            List<Song> l;
            return (src != null && Dailies.TryGetValue(src, out l)) ? l : null;
        }
    }

    public static class HomeCache
    {
        /// <summary>快照 24h：跨天也先用旧数据顶上，1.8s 内就会被新数据覆盖。</summary>
        public const int SnapshotTtlSec = 24 * 60 * 60;
        /// <summary>我的歌单 10min：歌单增删不频繁，但登录后才有的变化要能及时看到。</summary>
        public const int PlaylistTtlSec = 10 * 60;
        /// <summary>每日推荐 20min：一天内内容不变，跨天靠过期重拉。</summary>
        public const int DailyTtlSec = 20 * 60;
        /// <summary>歌单曲目 12h：曲目变动少，打开列表优先命中缓存。</summary>
        public const int TracksTtlSec = 12 * 60 * 60;

        private static readonly string[] AllSrc = { Src.NetEase, Src.QQ, Src.Kugou, Src.Qishui };

        private static string _root;

        private static string Root
        {
            get
            {
                if (_root == null)
                {
                    string dir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    _root = Path.Combine(Path.Combine(dir, "MVPlayerNative"), "cache");
                    try { Directory.CreateDirectory(_root); } catch { }
                }
                return _root;
            }
        }

        public static long Now()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        private static bool Fresh(long at, int ttlSec)
        {
            if (at <= 0 || ttlSec <= 0) return false;
            long age = Now() - at;
            return age >= -60 && age <= ttlSec;   // 允许 60s 时钟回拨
        }

        // ------------------------------------------------------------ 快照

        public static HomeSnapshot LoadSnapshot()
        {
            J j = ReadFile(PathFor("home"));
            if (j == null) return null;
            long at = j.Long("at");
            if (!Fresh(at, SnapshotTtlSec)) return null;

            var snap = new HomeSnapshot();
            snap.At = at;
            snap.Cards = ReadPlaylists(j.At("cards"));
            snap.Daily = ReadSongs(j.At("daily"));
            snap.Reco = ReadPlaylists(j.At("reco"));
            for (int i = 0; i < AllSrc.Length; i++)
            {
                string src = AllSrc[i];
                List<Playlist> mine = ReadPlaylists(j.At("mine." + src));
                if (mine.Count > 0) snap.Mine[src] = mine;
                List<Song> daily = ReadSongs(j.At("dailies." + src));
                if (daily.Count > 0) snap.Dailies[src] = daily;
            }
            if (snap.Cards.Count == 0 && snap.Mine.Count == 0) return null;
            return snap;
        }

        public static void SaveSnapshot(HomeSnapshot snap)
        {
            if (snap == null) return;
            try { WriteFile(PathFor("home"), SnapshotJson(snap)); }
            catch (Exception ex) { Log.Warn("主页快照写入失败：" + ex.Message); }
        }

        private static string SnapshotJson(HomeSnapshot snap)
        {
            var sb = new StringBuilder(48 * 1024);
            sb.Append("{\"at\":").Append(Now());
            sb.Append(",\"cards\":").Append(PlaylistsJson(snap.Cards));
            sb.Append(",\"daily\":").Append(SongsJson(snap.Daily));
            sb.Append(",\"reco\":").Append(PlaylistsJson(snap.Reco));
            sb.Append(",\"mine\":{");
            bool first = true;
            for (int i = 0; i < AllSrc.Length; i++)
            {
                string src = AllSrc[i];
                List<Playlist> l = snap.GetMine(src);
                if (l == null || l.Count == 0) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append(Str(src)).Append(':').Append(PlaylistsJson(l));
            }
            sb.Append("},\"dailies\":{");
            first = true;
            for (int i = 0; i < AllSrc.Length; i++)
            {
                string src = AllSrc[i];
                List<Song> l = snap.GetDaily(src);
                if (l == null || l.Count == 0) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append(Str(src)).Append(':').Append(SongsJson(l));
            }
            sb.Append("}}");
            return sb.ToString();
        }

        // ------------------------------------------------------------ 单平台

        public static List<Playlist> LoadMine(string src)
        {
            return LoadPlaylists(PathFor("mine-" + Safe(src)), PlaylistTtlSec);
        }

        public static void SaveMine(string src, List<Playlist> list)
        {
            SavePlaylists(PathFor("mine-" + Safe(src)), list, PlaylistTtlSec);
        }

        public static List<Playlist> LoadReco()
        {
            return LoadPlaylists(PathFor("reco-ne"), PlaylistTtlSec);
        }

        public static void SaveReco(List<Playlist> list)
        {
            SavePlaylists(PathFor("reco-ne"), list, PlaylistTtlSec);
        }

        public static List<Song> LoadDaily(string src)
        {
            return LoadSongs(PathFor("daily-" + Safe(src)), DailyTtlSec);
        }

        public static void SaveDaily(string src, List<Song> list)
        {
            SaveSongs(PathFor("daily-" + Safe(src)), list, DailyTtlSec);
        }

        /// <summary>
        /// 登录/退出登录时清掉该平台的日推、我的歌单与主页快照分片。
        /// 重登同一账号时缓存 key 不变，如果不清就会直接命中登录前的旧列表；
        /// 同时清掉旧 key（如 qq / ne）与带 uid 的 key（如 ne_10019437820）。
        /// </summary>
        public static void InvalidateSource(string src)
        {
            if (string.IsNullOrEmpty(src)) return;
            string safe = Safe(src);
            lock (_writeGate)
            {
                try
                {
                    if (Directory.Exists(Root))
                    {
                        foreach (string f in Directory.GetFiles(Root, "daily-" + safe + "*.json")) TryDelete(f);
                        foreach (string f in Directory.GetFiles(Root, "mine-" + safe + ".json")) TryDelete(f);
                        if (src == Src.NetEase) TryDelete(PathFor("reco-ne"));
                    }
                }
                catch (Exception ex) { Log.Warn("清理平台缓存失败：" + ex.Message); }
            }
            RemoveSnapshotSource(src);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { }
        }

        private static void RemoveSnapshotSource(string src)
        {
            HomeSnapshot snap = LoadSnapshot();
            if (snap == null) return;
            snap.Mine.Remove(src);
            snap.Dailies.Remove(src);
            if (src == Src.NetEase)
            {
                snap.Daily.Clear();
                snap.Reco.Clear();
            }
            snap.Cards.RemoveAll(delegate(Playlist p) { return p != null && p.Source == src; });
            try { WriteFile(PathFor("home"), SnapshotJson(snap)); }
            catch (Exception ex) { Log.Warn("清理主页快照缓存失败：" + ex.Message); }
        }

        public static List<Song> LoadTracks(string src, string plId)
        {
            if (string.IsNullOrEmpty(plId)) return null;
            return LoadSongs(PathFor("tracks-" + Safe(src) + "-" + Safe(plId)), TracksTtlSec);
        }

        public static void SaveTracks(string src, string plId, List<Song> list)
        {
            if (string.IsNullOrEmpty(plId)) return;
            SaveSongs(PathFor("tracks-" + Safe(src) + "-" + Safe(plId)), list, TracksTtlSec);
        }

        // ------------------------------------------------------------ 读写

        private static string PathFor(string name)
        {
            return Path.Combine(Root, name + ".json");
        }

        /// <summary>文件名只留 [A-Za-z0-9_-]，其余换 _；歌单 id 有数字也有 hash，别让文件名炸掉。</summary>
        private static string Safe(string s)
        {
            if (string.IsNullOrEmpty(s)) return "_";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length && sb.Length < 64; i++)
            {
                char c = s[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                sb.Append(ok ? c : '_');
            }
            return sb.Length == 0 ? "_" : sb.ToString();
        }

        private static J ReadFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                return J.Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch { return null; }
        }

        private static readonly object _writeGate = new object();

        private static void WriteFile(string path, string text)
        {
            // 同一份缓存会被多处同时写（首页刷新 / 封面预加载 / 打开歌单 / 日推刷新），
            // 固定 ".tmp" 名会撞出「文件正由另一进程使用」。写盘只有几十 KB，串行化代价可忽略。
            lock (_writeGate)
            {
                try
                {
                    Directory.CreateDirectory(Root);
                    string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllText(tmp, text, new UTF8Encoding(false));
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(tmp, path);
                }
                catch (Exception ex) { Log.Warn("缓存写入失败 " + Path.GetFileName(path) + "：" + ex.Message); }
            }
        }

        private static List<Playlist> LoadPlaylists(string path, int ttlSec)
        {
            J j = ReadFile(path);
            if (j == null || !Fresh(j.Long("at"), ttlSec)) return null;
            List<Playlist> list = ReadPlaylists(j.At("items"));
            return list.Count > 0 ? list : null;
        }

        private static void SavePlaylists(string path, List<Playlist> list, int ttlSec)
        {
            if (list == null || list.Count == 0) return;
            WriteFile(path, "{\"at\":" + Now() + ",\"items\":" + PlaylistsJson(list) + "}");
        }

        private static List<Song> LoadSongs(string path, int ttlSec)
        {
            J j = ReadFile(path);
            if (j == null || !Fresh(j.Long("at"), ttlSec)) return null;
            List<Song> list = ReadSongs(j.At("items"));
            return list.Count > 0 ? list : null;
        }

        private static void SaveSongs(string path, List<Song> list, int ttlSec)
        {
            if (list == null || list.Count == 0) return;
            WriteFile(path, "{\"at\":" + Now() + ",\"items\":" + SongsJson(list) + "}");
        }

        // ------------------------------------------------------------ 序列化

        private static List<Playlist> ReadPlaylists(J node)
        {
            var list = new List<Playlist>();
            if (node == null || node.IsNull) return list;
            foreach (var it in node.Items)
            {
                if (it == null || it.IsNull) continue;
                var pl = new Playlist();
                pl.Source = it.Str("source");
                pl.Id = it.Str("id");
                pl.Name = it.Str("name");
                pl.PicUrl = it.Str("picUrl");
                pl.TrackCount = (int)it.Long("trackCount");
                pl.Creator = it.Str("creator");
                pl.Kind = it.Str("kind");
                pl.Sub = it.Str("sub");
                pl.Meta = it.Str("meta");
                if (string.IsNullOrEmpty(pl.Source) && string.IsNullOrEmpty(pl.Name)) continue;
                list.Add(pl);
            }
            return list;
        }

        private static List<Song> ReadSongs(J node)
        {
            var list = new List<Song>();
            if (node == null || node.IsNull) return list;
            foreach (var it in node.Items)
            {
                if (it == null || it.IsNull) continue;
                var s = new Song();
                s.Source = it.Str("source");
                s.Id = it.Str("id");
                s.MediaMid = it.Str("mediaMid");
                s.AlbumId = it.Str("albumId");
                s.Name = it.Str("name");
                s.Artists = it.StrList("artists", "");
                s.Album = it.Str("album");
                s.PicUrl = it.Str("picUrl");
                s.DurationMs = (int)it.Long("durationMs");
                s.Fee = (int)it.Long("fee");
                if (string.IsNullOrEmpty(s.Id) && string.IsNullOrEmpty(s.Name)) continue;
                list.Add(s);
            }
            return list;
        }

        private static string PlaylistsJson(List<Playlist> list)
        {
            if (list == null || list.Count == 0) return "[]";
            var sb = new StringBuilder(list.Count * 160);
            sb.Append('[');
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(',');
                Playlist pl = list[i];
                if (pl == null) { sb.Append("{}"); continue; }
                sb.Append("{\"source\":").Append(Str(pl.Source));
                sb.Append(",\"id\":").Append(Str(pl.Id));
                sb.Append(",\"name\":").Append(Str(pl.Name));
                sb.Append(",\"picUrl\":").Append(Str(pl.PicUrl));
                sb.Append(",\"trackCount\":").Append(pl.TrackCount);
                sb.Append(",\"creator\":").Append(Str(pl.Creator));
                sb.Append(",\"kind\":").Append(Str(pl.Kind));
                sb.Append(",\"sub\":").Append(Str(pl.Sub));
                sb.Append(",\"meta\":").Append(Str(pl.Meta));
                sb.Append('}');
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string SongsJson(List<Song> list)
        {
            if (list == null || list.Count == 0) return "[]";
            var sb = new StringBuilder(list.Count * 200);
            sb.Append('[');
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(',');
                Song s = list[i];
                if (s == null) { sb.Append("{}"); continue; }
                sb.Append("{\"source\":").Append(Str(s.Source));
                sb.Append(",\"id\":").Append(Str(s.Id));
                sb.Append(",\"mediaMid\":").Append(Str(s.MediaMid));
                sb.Append(",\"albumId\":").Append(Str(s.AlbumId));
                sb.Append(",\"name\":").Append(Str(s.Name));
                sb.Append(",\"artists\":[");
                if (s.Artists != null)
                {
                    for (int k = 0; k < s.Artists.Count; k++)
                    {
                        if (k > 0) sb.Append(',');
                        sb.Append(Str(s.Artists[k]));
                    }
                }
                sb.Append("],\"album\":").Append(Str(s.Album));
                sb.Append(",\"picUrl\":").Append(Str(s.PicUrl));
                sb.Append(",\"durationMs\":").Append(s.DurationMs);
                sb.Append(",\"fee\":").Append(s.Fee);
                sb.Append('}');
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>JSON 字符串转义：只处理会破坏结构的字符，中文原样写（UTF-8 存盘）。</summary>
        private static string Str(string s)
        {
            if (s == null) return "\"\"";
            var sb = new StringBuilder(s.Length + 8);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
