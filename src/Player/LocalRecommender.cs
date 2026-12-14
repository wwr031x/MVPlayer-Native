// 本地推荐引擎：不依赖任何在线接口，只根据
//   1) 本地收藏（St.Favorites，强信号）
//   2) 最近播放 / 完播 / 跳过（独立 playhistory.json 聚合）
//   3) 当前队列（用户主动加入的歌）
// 做歌手 / 专辑 / 歌名文本相似度打分，并做简单的多样性与冷却，
// 供“无限听歌”在队列播到末尾时自动续歌。
//
// 设计约束：
// - 纯逻辑 + 独立 JSON，不碰 settings.json（避免和账号/cookie 嵌套结构冲突）。
// - 所有方法线程安全（UI 线程调用，后台 Timer 落盘）。
// - C#5 语法：无字符串插值 / ?. / 表达式体 / 自动属性初始化器。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using MVPlayerNative.Core;

namespace MVPlayerNative.Player
{
    /// <summary>一首歌的聚合播放统计（按 Key 合并）。</summary>
    public sealed class PlayStat
    {
        public string Key = "";
        public string Name = "";
        public string Artist = "";
        public string Album = "";
        public int DurMs;
        public long LastAt;      // 最近一次开始播放的 Unix 秒
        public int Plays;        // 开始播放次数
        public int Completed;    // 自然播完次数
        public int Skips;        // 播放很短就被切走的次数
    }

    /// <summary>本地推荐与播放历史的唯一入口（静态门面）。</summary>
    public static class LocalRecommender
    {
        private const int MaxStats = 400;
        private const int MaxRecent = 60;
        private const int RecentCooldown = 12;   // 最近 12 首不优先重复
        private const double HalfLifeDays = 2.0;  // 偏好时间衰减半衰期

        private static readonly object _gate = new object();
        private static readonly Random _rng = new Random();
        private static Timer _saveTimer;
        private static bool _loaded;

        private static readonly List<PlayStat> _stats = new List<PlayStat>();
        private static readonly List<string> _recent = new List<string>();
        // 用户明确要求“开无限模式”：首次运行（无 recommend.json）默认开启；
        // 一旦用户用 Ctrl+I / 按钮显式关闭，会写文件，之后以文件为准。
        private static bool _infinite = true;

        private static string DataDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MVPlayerNative");
            }
        }

        private static string HistPath { get { return Path.Combine(DataDir, "playhistory.json"); } }
        private static string CfgPath { get { return Path.Combine(DataDir, "recommend.json"); } }

        // ------------------------------------------------------------ 配置

        public static bool InfiniteEnabled
        {
            get { EnsureLoaded(); lock (_gate) { return _infinite; } }
        }

        public static void SetInfinite(bool on)
        {
            EnsureLoaded();
            lock (_gate)
            {
                _infinite = on;
                SaveConfigLocked();
            }
        }

        public static List<string> RecentKeys
        {
            get
            {
                EnsureLoaded();
                lock (_gate) { return new List<string>(_recent); }
            }
        }

        public static bool IsRecent(string key, int n)
        {
            if (string.IsNullOrEmpty(key)) return false;
            EnsureLoaded();
            lock (_gate)
            {
                int limit = Math.Min(n, _recent.Count);
                for (int i = 0; i < limit; i++)
                    if (_recent[i] == key) return true;
                return false;
            }
        }

        // ------------------------------------------------------------ 播放事件

        /// <summary>开始播放（同一首 3 秒内的重试不重复计数）。</summary>
        public static void OnStarted(Song s)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return;
            EnsureLoaded();
            long now = NowUnix();
            lock (_gate)
            {
                PlayStat st = FindOrCreateLocked(s);
                if (now - st.LastAt < 3 && st.Plays > 0)
                {
                    // 同一首被自动重试：只刷新时间，不增加播放次数
                    st.LastAt = now;
                }
                else
                {
                    st.Plays++;
                    st.LastAt = now;
                }
                UpsertRecentLocked(s.Key);
                ScheduleSaveLocked();
            }
        }

        /// <summary>自然播完（OnTrackEnded 时调用；单曲循环重播也计一次完播）。</summary>
        public static void OnCompleted(Song s)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return;
            EnsureLoaded();
            lock (_gate)
            {
                PlayStat st = FindOrCreateLocked(s);
                st.Completed++;
                st.LastAt = NowUnix();
                ScheduleSaveLocked();
            }
        }

        /// <summary>用户主动切歌且已听超过 15 秒、未到 90%：记一次弱负反馈。</summary>
        public static void OnSkipped(Song s, double posSec, double durSec)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return;
            if (durSec <= 0 || posSec < 15) return;
            if (posSec >= durSec * 0.9) return; // 快听完了不算跳过
            EnsureLoaded();
            lock (_gate)
            {
                PlayStat st = FindOrCreateLocked(s);
                st.Skips++;
                ScheduleSaveLocked();
            }
        }

        // ------------------------------------------------------------ 推荐

        /// <summary>
        /// 按偏好对候选（收藏 + 队列 + 历史 + 外部补充池，如每日推荐）排序，返回前 count 首。
        /// 不做可播性过滤（由 UI 层用 LikelyPlayable 决定），也不硬排除当前歌。
        /// </summary>
        public static List<Song> Recommend(int count, Song current,
            List<Song> queue, List<Song> favorites, List<Song> extra = null)
        {
            EnsureLoaded();
            if (count <= 0) count = 1;

            var candidates = new Dictionary<string, Song>();
            var favKeys = new HashSet<string>();

            AddCandidates(candidates, favorites, favKeys);
            AddCandidates(candidates, queue, null);
            // 外部补充池（每日推荐等）：收藏/历史很少时也有足够新歌可无限续
            AddCandidates(candidates, extra, null);

            // 历史里的歌只在候选缺失时补入（队列/收藏里的完整 Song 信息更全）
            lock (_gate)
            {
                foreach (var st in _stats)
                {
                    if (string.IsNullOrEmpty(st.Key) || candidates.ContainsKey(st.Key)) continue;
                    candidates[st.Key] = FromStat(st);
                }
            }

            if (candidates.Count == 0) return new List<Song>();

            // ---- 偏好画像：歌手 / 专辑权重
            var artistW = new Dictionary<string, double>();
            var albumW = new Dictionary<string, double>();
            var textSeeds = new HashSet<string>();

            if (favorites != null)
            {
                foreach (var f in favorites)
                {
                    if (f == null) continue;
                    AddWeight(artistW, f.Artists, 3.0);
                    AddAlbum(albumW, f.Album, 2.0);
                    AddTextSeed(textSeeds, f);
                }
            }

            lock (_gate)
            {
                long now = NowUnix();
                foreach (var st in _stats)
                {
                    double ageDays = (now - st.LastAt) / 86400.0;
                    if (ageDays < 0) ageDays = 0;
                    double decay = Math.Pow(0.5, ageDays / HalfLifeDays);

                    double completion = st.Plays > 0 ? (double)st.Completed / st.Plays : 0.5;
                    double raw = decay * (0.6 * st.Plays + 1.3 * st.Completed - 1.6 * st.Skips);
                    if (raw < 0) raw = 0;
                    double aw = raw * 0.9;
                    double lw = raw * 0.6;

                    AddWeightOne(artistW, Norm(st.Artist), aw);
                    AddAlbum(albumW, st.Album, lw);

                    // 高偏好（完播过或反复播放）的歌名/专辑作为文本相似种子
                    if (st.Completed > 0 || st.Plays >= 2)
                    {
                        AddTextSeedRaw(textSeeds, st.Name, st.Album, st.Artist);
                    }
                }
            }

            // 最近冷却集合
            var recentSet = new HashSet<string>();
            lock (_gate)
            {
                int lim = Math.Min(RecentCooldown, _recent.Count);
                for (int i = 0; i < lim; i++) recentSet.Add(_recent[i]);
            }

            bool smallPool = candidates.Count <= RecentCooldown + 1;
            string curArtist = current != null && current.Artists != null && current.Artists.Count > 0
                ? Norm(current.Artists[0]) : "";

            var scored = new List<KeyValuePair<Song, double>>(candidates.Count);
            foreach (var kv in candidates)
            {
                Song s = kv.Value;
                double score = 0;

                if (favKeys.Contains(s.Key)) score += 6.0;

                double bestArtist = 0;
                if (s.Artists != null)
                {
                    foreach (var a in s.Artists)
                    {
                        double w;
                        if (artistW.TryGetValue(Norm(a), out w) && w > bestArtist) bestArtist = w;
                    }
                }
                score += bestArtist;

                double bestAlbum = 0;
                if (!string.IsNullOrEmpty(s.Album))
                {
                    double w;
                    if (albumW.TryGetValue(Norm(s.Album), out w)) bestAlbum = w;
                }
                score += bestAlbum;

                score += TextSimilarity(s, textSeeds) * 2.0;

                // 最近播过的降权，避免连着重复；候选太少时减半，保证有歌可推
                if (recentSet.Contains(s.Key))
                    score -= smallPool ? 4.0 : 9.0;

                // 多样性：候选充足时，和上一首同歌手轻微降权
                if (!string.IsNullOrEmpty(curArtist) && candidates.Count > 8 && s.Artists != null)
                {
                    foreach (var a in s.Artists)
                    {
                        if (Norm(a) == curArtist) { score -= 2.5; break; }
                    }
                }

                // 随机探索，避免每次排序完全一致
                score += _rng.NextDouble() * 1.2;

                scored.Add(new KeyValuePair<Song, double>(s, score));
            }

            scored.Sort(delegate(KeyValuePair<Song, double> x, KeyValuePair<Song, double> y)
            {
                return y.Value.CompareTo(x.Value);
            });

            var result = new List<Song>();
            for (int i = 0; i < scored.Count && result.Count < count; i++)
                result.Add(scored[i].Key);
            return result;
        }

        // ------------------------------------------------------------ 内部：候选/画像

        private static void AddCandidates(Dictionary<string, Song> dict, List<Song> list, HashSet<string> favKeys)
        {
            if (list == null) return;
            foreach (var s in list)
            {
                if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                if (!dict.ContainsKey(s.Key)) dict[s.Key] = s;
                if (favKeys != null) favKeys.Add(s.Key);
            }
        }

        private static PlayStat FindOrCreateLocked(Song s)
        {
            for (int i = 0; i < _stats.Count; i++)
            {
                if (_stats[i].Key == s.Key)
                {
                    // 用最新元数据补全（歌名/歌手可能被平台修正）
                    if (!string.IsNullOrEmpty(s.Name)) _stats[i].Name = s.Name;
                    if (!string.IsNullOrEmpty(s.Album)) _stats[i].Album = s.Album;
                    if (s.Artists != null && s.Artists.Count > 0)
                        _stats[i].Artist = s.Artists[0];
                    if (s.DurationMs > 0) _stats[i].DurMs = s.DurationMs;
                    return _stats[i];
                }
            }
            var st = new PlayStat();
            st.Key = s.Key;
            st.Name = s.Name ?? "";
            st.Album = s.Album ?? "";
            st.Artist = (s.Artists != null && s.Artists.Count > 0) ? s.Artists[0] : "";
            st.DurMs = s.DurationMs;
            _stats.Add(st);
            if (_stats.Count > MaxStats)
                _stats.RemoveRange(0, _stats.Count - MaxStats);
            return st;
        }

        private static void UpsertRecentLocked(string key)
        {
            _recent.Remove(key);
            _recent.Insert(0, key);
            while (_recent.Count > MaxRecent) _recent.RemoveAt(_recent.Count - 1);
        }

        private static void AddWeight(Dictionary<string, double> dict, List<string> artists, double w)
        {
            if (dict == null || artists == null) return;
            foreach (var a in artists) AddWeightOne(dict, a, w);
        }

        private static void AddWeightOne(Dictionary<string, double> dict, string name, double w)
        {
            if (dict == null || string.IsNullOrEmpty(name)) return;
            string k = Norm(name);
            if (k.Length == 0) return;
            double old;
            dict.TryGetValue(k, out old);
            dict[k] = old + w;
        }

        private static void AddAlbum(Dictionary<string, double> dict, string album, double w)
        {
            if (dict == null || string.IsNullOrEmpty(album)) return;
            string k = Norm(album);
            if (k.Length == 0) return;
            double old;
            dict.TryGetValue(k, out old);
            dict[k] = old + w;
        }

        private static void AddTextSeed(HashSet<string> seeds, Song s)
        {
            if (s == null) return;
            string artist = (s.Artists != null && s.Artists.Count > 0) ? s.ArtistText : "";
            AddTextSeedRaw(seeds, s.Name, s.Album, artist);
        }

        private static void AddTextSeedRaw(HashSet<string> seeds, string name, string album, string artist)
        {
            AddBigrams(seeds, name);
            AddBigrams(seeds, album);
            AddBigrams(seeds, artist);
        }

        private static double TextSimilarity(Song s, HashSet<string> seeds)
        {
            if (seeds == null || seeds.Count == 0 || s == null) return 0;
            var cand = new HashSet<string>();
            AddBigrams(cand, s.Name);
            AddBigrams(cand, s.Album);
            if (cand.Count == 0) return 0;

            int hit = 0;
            foreach (var bg in cand)
                if (seeds.Contains(bg)) hit++;
            // 候选歌名/专辑被偏好文本覆盖的比例（短歌名也能命中）
            return Math.Min(1.0, (double)hit / cand.Count);
        }

        private static void AddBigrams(HashSet<string> set, string text)
        {
            string n = Norm(text);
            if (n.Length == 0) return;
            if (n.Length == 1) { set.Add(n); return; }
            for (int i = 0; i < n.Length - 1; i++)
                set.Add(n.Substring(i, 2));
        }

        private static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c))
                    sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        private static Song FromStat(PlayStat st)
        {
            var s = new Song();
            string k = st.Key ?? "";
            int p1 = k.IndexOf(':');
            int p2 = k.LastIndexOf(':');
            if (p1 >= 0)
            {
                s.Source = k.Substring(0, p1);
                if (p2 > p1)
                {
                    s.Id = k.Substring(p1 + 1, p2 - p1 - 1);
                    s.MediaMid = k.Substring(p2 + 1);
                }
                else
                {
                    s.Id = k.Substring(p1 + 1);
                }
            }
            s.Name = st.Name ?? "";
            s.Album = st.Album ?? "";
            s.DurationMs = st.DurMs;
            if (!string.IsNullOrEmpty(st.Artist)) s.Artists.Add(st.Artist);
            return s;
        }

        private static long NowUnix()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        // ------------------------------------------------------------ 持久化

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (_gate)
            {
                if (_loaded) return;
                try
                {
                    LoadConfigLocked();
                    LoadHistoryLocked();
                }
                catch (Exception ex)
                {
                    Log.Warn("推荐历史读取失败：" + ex.Message);
                }
                _loaded = true;
            }
        }

        private static void LoadConfigLocked()
        {
            try
            {
                if (!File.Exists(CfgPath)) return; // 保留字段默认值 true
                var j = J.Parse(File.ReadAllText(CfgPath, Encoding.UTF8));
                _infinite = j.Bool("infinite");
            }
            catch { _infinite = true; }
        }

        private static void SaveConfigLocked()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var root = new Dictionary<string, object>();
                root["infinite"] = _infinite;
                File.WriteAllText(CfgPath, J.ToJson(root), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Warn("推荐配置保存失败：" + ex.Message); }
        }

        private static void LoadHistoryLocked()
        {
            _stats.Clear();
            _recent.Clear();
            if (!File.Exists(HistPath)) return;
            var j = J.Parse(File.ReadAllText(HistPath, Encoding.UTF8));

            foreach (var it in j.At("stats").Items)
            {
                var st = new PlayStat();
                st.Key = it.Str("k");
                if (string.IsNullOrEmpty(st.Key)) continue;
                st.Name = it.Str("n");
                st.Artist = it.Str("a");
                st.Album = it.Str("al");
                st.DurMs = (int)it.Long("d");
                st.LastAt = it.Long("t");
                st.Plays = (int)it.Long("p");
                st.Completed = (int)it.Long("c");
                st.Skips = (int)it.Long("s");
                _stats.Add(st);
            }

            foreach (var it in j.At("recent").Items)
            {
                string k = it.Str();
                if (!string.IsNullOrEmpty(k) && !_recent.Contains(k)) _recent.Add(k);
            }
        }

        private static void ScheduleSaveLocked()
        {
            if (_saveTimer == null)
            {
                _saveTimer = new Timer(delegate(object state)
                {
                    lock (_gate) { SaveHistoryLocked(); }
                }, null, 1500, Timeout.Infinite);
            }
            else
            {
                try { _saveTimer.Change(1500, Timeout.Infinite); } catch { }
            }
        }

        private static void SaveHistoryLocked()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var arr = new List<object>();
                foreach (var st in _stats)
                {
                    var d = new Dictionary<string, object>();
                    d["k"] = st.Key;
                    d["n"] = st.Name;
                    d["a"] = st.Artist;
                    d["al"] = st.Album;
                    d["d"] = st.DurMs;
                    d["t"] = st.LastAt;
                    d["p"] = st.Plays;
                    d["c"] = st.Completed;
                    d["s"] = st.Skips;
                    arr.Add(d);
                }
                var recent = new List<object>();
                foreach (var k in _recent) recent.Add(k);

                var root = new Dictionary<string, object>();
                root["stats"] = arr;
                root["recent"] = recent;
                File.WriteAllText(HistPath, J.ToJson(root), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Warn("播放历史保存失败：" + ex.Message); }
        }
    }
}
