// 本地推荐引擎：不依赖任何在线接口，只根据
//   1) 本地收藏（St.Favorites，强信号）
//   2) 非自动推荐且反复播放/完播的可信历史（独立 playhistory.json 聚合）
//   3) 明确负反馈（快速切走 / 移出队列 / 取消喜欢）
// 做歌手 / 专辑 / 歌名文本相似度打分，并做简单的多样性与冷却，
// 供“无限听歌”在队列播到末尾时自动续歌。队列不参与画像，避免自动追加的歌形成回音室。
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

    /// <summary>用户明确点过“不喜欢”/切走/移出队列的歌曲，用于冷却与降权。</summary>
    public sealed class RejectedSong
    {
        public string Key = "";
        public string Name = "";
        public string Artist = "";
        public long At;          // 最近一次负反馈的 Unix 秒
    }

    /// <summary>本地推荐与播放历史的唯一入口（静态门面）。</summary>
    public static class LocalRecommender
    {
        private const int MaxStats = 400;
        private const int MaxRecent = 60;
        private const int MaxAutoKeys = 1500;
        private const int MaxRejected = 400;
        private const int RecentCooldown = 12;   // 最近 12 首不优先重复
        private const double HalfLifeDays = 21.0;       // 长期偏好半衰期（2 天太短，几天不听画像就归零）
        private const double ShortHalfLifeDays = 3.0;    // 近期偏好附加权重

        private static readonly object _gate = new object();
        private static readonly Random _rng = new Random();
        private static Timer _saveTimer;
        private static bool _loaded;

        private static readonly List<PlayStat> _stats = new List<PlayStat>();
        private static readonly List<string> _recent = new List<string>();
        // 无限模式自动追加过的歌：绝不能反过来当作“用户口味”，也不能在清空队列后再次推荐。
        private static readonly HashSet<string> _autoSet = new HashSet<string>();
        private static readonly List<string> _autoOrder = new List<string>();
        // 明确负反馈（快速切走 / 移出队列 / 取消喜欢）：歌曲直接冷却，歌手降权。
        private static readonly List<RejectedSong> _rejected = new List<RejectedSong>();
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
        private static string PoolPath { get { return Path.Combine(DataDir, "recommend_pool.json"); } }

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

        // ------------------------------------------------------------ 候选池持久化

        /// <summary>读取上次「按偏好歌手」检索到的候选池（7 天内有效），避免重启后先用无关候选垫场。</summary>
        public static List<Song> LoadCandidatePool()
        {
            var list = new List<Song>();
            try
            {
                if (!File.Exists(PoolPath)) return list;
                var j = J.Parse(File.ReadAllText(PoolPath, Encoding.UTF8));
                long at = j.Long("at");
                if (at <= 0 || NowUnix() - at > 7L * 86400L) return list;
                foreach (var it in j.At("items").Items)
                {
                    Song s = Settings.SongFromJson(it);
                    if (s == null || string.IsNullOrEmpty(s.Id) || string.IsNullOrEmpty(s.Key)) continue;
                    if (IsBlockedCandidate(s)) continue;
                    list.Add(s);
                }
            }
            catch (Exception ex) { Log.Warn("推荐候选池读取失败：" + ex.Message); }
            return list;
        }

        public static void SaveCandidatePool(List<Song> pool)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var root = new Dictionary<string, object>();
                root["at"] = NowUnix();
                root["items"] = Settings.SongsToJson(pool);
                File.WriteAllText(PoolPath, J.ToJson(root), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Warn("推荐候选池保存失败：" + ex.Message); }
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

        /// <summary>
        /// 用户主动切歌：记一次负反馈。
        /// 旧逻辑要听满 15 秒才算跳过，导致点开推荐曲 2 秒就切走时完全没惩罚，
        /// 同一首/同一歌手会被反复推。现在只要真的开播后切走（>=2 秒）就记；
        /// 自动追加的推荐曲在快听完（85%）前切走，直接进入“不再推荐”冷却。
        /// </summary>
        public static void OnSkipped(Song s, double posSec, double durSec)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return;
            EnsureLoaded();
            lock (_gate)
            {
                bool auto = _autoSet.Contains(s.Key);
                // 自动推荐曲被快速切走（甚至还没开播就按下一首）也必须记负反馈，
                // 否则用户连续秒切推荐曲时画像毫无惩罚，下一轮还会推同一批歌。
                if (!auto && posSec < 2.0) return;       // 自己点的歌：前奏/切歌抖动不算
                if (durSec > 0 && posSec >= durSec * 0.88) return; // 快听完了不算跳过
                if (!auto && durSec <= 0) return;
                PlayStat st = FindOrCreateLocked(s);
                st.Skips++;
                bool early = durSec <= 0 || posSec < durSec * 0.35;
                // 自动推荐曲：开播前/前 35% 被切走直接加入不再推荐；自己点的歌只在 45 秒内切走才算明确拒绝
                if (early && (auto || posSec < 45.0))
                    AddRejectedLocked(s);
                ScheduleSaveLocked();
            }
        }

        /// <summary>无限模式自动追加了一首歌。仅用于标记来源，不计入用户口味。</summary>
        public static void MarkAutoAdded(Song s)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return;
            EnsureLoaded();
            lock (_gate)
            {
                if (_autoSet.Add(s.Key))
                {
                    _autoOrder.Add(s.Key);
                    while (_autoOrder.Count > MaxAutoKeys)
                    {
                        _autoSet.Remove(_autoOrder[0]);
                        _autoOrder.RemoveAt(0);
                    }
                    ScheduleSaveLocked();
                }
            }
        }

        public static bool IsAutoAdded(Song s)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return false;
            EnsureLoaded();
            lock (_gate) { return _autoSet.Contains(s.Key); }
        }

        public static bool IsRejected(Song s)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return false;
            EnsureLoaded();
            lock (_gate) { return FindRejectedLocked(s.Key) != null; }
        }

        /// <summary>明确定“不喜欢”：从队列移除、或推荐曲在播放中被切走时调用。</summary>
        public static void OnDisliked(Song s)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return;
            EnsureLoaded();
            lock (_gate)
            {
                AddRejectedLocked(s);
                ScheduleSaveLocked();
            }
        }

        /// <summary>收藏状态变化：加回喜欢时解除负反馈冷却。</summary>
        public static void OnFavoriteChanged(Song s, bool added)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return;
            EnsureLoaded();
            lock (_gate)
            {
                if (!added)
                {
                    // 取消喜欢 = 明确负反馈，直接进入不再推荐列表
                    AddRejectedLocked(s);
                    ScheduleSaveLocked();
                    return;
                }
                bool changed = false;
                for (int i = _rejected.Count - 1; i >= 0; i--)
                {
                    if (_rejected[i].Key == s.Key) { _rejected.RemoveAt(i); changed = true; }
                }
                if (changed) ScheduleSaveLocked();
            }
        }

        /// <summary>候选是否已经应被直接过滤（自动推荐过 / 不喜欢 / 低质量版本）。</summary>
        public static bool IsBlockedCandidate(Song s)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return true;
            EnsureLoaded();
            lock (_gate)
            {
                if (_autoSet.Contains(s.Key) || FindRejectedLocked(s.Key) != null) return true;
            }
            return IsLowValueTitle(s.Name);
        }

        private static void AddRejectedLocked(Song s)
        {
            if (s == null || string.IsNullOrEmpty(s.Key)) return;
            RejectedSong r = FindRejectedLocked(s.Key);
            if (r == null)
            {
                r = new RejectedSong();
                r.Key = s.Key;
                _rejected.Add(r);
                if (_rejected.Count > MaxRejected) _rejected.RemoveAt(0);
            }
            r.Name = s.Name ?? "";
            r.Artist = (s.Artists != null && s.Artists.Count > 0) ? s.Artists[0] : "";
            r.At = NowUnix();
        }

        private static RejectedSong FindRejectedLocked(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < _rejected.Count; i++)
                if (_rejected[i].Key == key) return _rejected[i];
            return null;
        }

        private static bool IsLocalStatKey(string key)
        {
            return !string.IsNullOrEmpty(key) && key.StartsWith("local:", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLowValueTitle(string name)
        {
            string n = Norm(name);
            if (n.Length == 0) return false;
            return n.IndexOf("伴奏", StringComparison.Ordinal) >= 0
                || n.IndexOf("karaoke", StringComparison.Ordinal) >= 0
                || n.IndexOf("ktv", StringComparison.Ordinal) >= 0
                || n.IndexOf("翻唱", StringComparison.Ordinal) >= 0
                || n.IndexOf("清唱", StringComparison.Ordinal) >= 0
                || n.IndexOf("串烧", StringComparison.Ordinal) >= 0
                || n.IndexOf("铃声", StringComparison.Ordinal) >= 0;
        }

        // ------------------------------------------------------------ 推荐

        /// <summary>
        /// 按口味画像对候选排序，返回前 count 首。
        /// 画像来自本地收藏 + 反复播放/完播的历史（包括用户认可的自动推荐曲，不再一刀切排除）；
        /// 队列本身不参与画像（排除已排歌，避免无限模式自己追加的歌造成口味回音室）。
        /// 非收藏候选必须命中偏好歌手/专辑/强历史门槛且分数达标，不再拿无关的每日推荐凑数。
        /// 自动追加过的歌、明确不喜欢/快速切走的歌、低质量版本不会再次进入候选。
        /// exclude 里的歌（已在队列/当前/最近）直接跳过，不浪费推荐名额。
        /// </summary>
        public static List<Song> Recommend(int count, Song current,
            List<Song> queue, List<Song> favorites, List<Song> extra = null,
            HashSet<string> exclude = null)
        {
            EnsureLoaded();
            if (count <= 0) count = 1;

            var autoSet = new HashSet<string>();
            var rejectedSet = new HashSet<string>();
            var rejectedList = new List<RejectedSong>();
            lock (_gate)
            {
                foreach (var k in _autoSet) autoSet.Add(k);
                foreach (var r in _rejected) { rejectedSet.Add(r.Key); rejectedList.Add(r); }
            }

            var candidates = new Dictionary<string, Song>();
            var favKeys = new HashSet<string>();
            var seenSoft = new HashSet<string>();

            AddCandidates(candidates, favorites, favKeys, exclude, seenSoft, autoSet, rejectedSet);
            // 外部补充池（每日推荐 / 按偏好歌手发现的歌）：保证有足够新歌可无限续
            AddCandidates(candidates, extra, null, exclude, seenSoft, autoSet, rejectedSet);

            // 历史只补入“可信强正反馈”的歌，不再把 400 首自动播放记录都当候选。
            lock (_gate)
            {
                foreach (var st in _stats)
                {
                    if (string.IsNullOrEmpty(st.Key) || candidates.ContainsKey(st.Key)) continue;
                    if (exclude != null && exclude.Contains(st.Key)) continue;
                    if (rejectedSet.Contains(st.Key)) continue;
                    bool isFav = favKeys.Contains(st.Key);
                    if (!isFav)
                    {
                        if (autoSet.Contains(st.Key)) continue;
                        if (!IsStrongSignal(st)) continue;
                    }
                    Song hs = FromStat(st);
                    if (!isFav && IsLowValueTitle(hs.Name)) continue;
                    string soft = SongSoftKey(hs);
                    if (soft.Length > 0 && !seenSoft.Add(soft)) continue;
                    candidates[st.Key] = hs;
                }
            }

            if (candidates.Count == 0) return new List<Song>();

            // ---- 偏好画像：只取收藏 + 可信强历史（歌手 / 专辑权重）
            var artistW = new Dictionary<string, double>();
            var albumW = new Dictionary<string, double>();
            var artistNeg = new Dictionary<string, double>();
            var textSeeds = new HashSet<string>();
            var statScore = new Dictionary<string, double>();
            long now = NowUnix();

            if (favorites != null)
            {
                foreach (var f in favorites)
                {
                    if (f == null) continue;
                    AddFavoriteArtists(artistW, f, 7.0, 2.0);
                    AddAlbum(albumW, f.Album, 3.0);
                    AddTextSeed(textSeeds, f);
                }
            }

            // 明确负反馈的歌手累积降权（30 天半衰期，至少保留 25%）
            foreach (var r in rejectedList)
            {
                if (string.IsNullOrEmpty(r.Artist)) continue;
                double ageDays = (now - r.At) / 86400.0;
                if (ageDays < 0) ageDays = 0;
                double dec = Math.Pow(0.5, ageDays / 30.0);
                if (dec < 0.25) dec = 0.25;
                AddWeightOne(artistNeg, r.Artist, 1.0 * dec);
            }

            lock (_gate)
            {
                foreach (var st in _stats)
                {
                    if (string.IsNullOrEmpty(st.Key)) continue;
                    if (IsLocalStatKey(st.Key)) continue;
                    bool isFav = favKeys.Contains(st.Key);
                    if (!isFav)
                    {
                        if (rejectedSet.Contains(st.Key)) continue;
                        // 自动推荐曲不再一刀切排除：用户反复播放/完播的自动曲是真实口味信号。
                        if (!IsPositiveStat(st, autoSet.Contains(st.Key))) continue;
                    }
                    double ageDays = (now - st.LastAt) / 86400.0;
                    if (ageDays < 0) ageDays = 0;
                    double longDecay = Math.Pow(0.5, ageDays / HalfLifeDays);
                    double shortDecay = Math.Pow(0.5, ageDays / ShortHalfLifeDays);
                    double compRate = st.Plays > 0 ? (double)st.Completed / st.Plays : 0.5;
                    if (compRate > 1.5) compRate = 1.5;
                    if (compRate < 0) compRate = 0;
                    int plays = Math.Min(st.Plays, 15);
                    int completed = Math.Min(st.Completed, 20);
                    int skips = Math.Min(st.Skips, 10);
                    double raw = 0.45 * plays + 0.65 * completed * (0.5 + 0.5 * compRate) - 0.8 * skips;
                    if (raw < 0) raw = 0;
                    if (raw <= 0) continue;
                    double w = raw * (longDecay * 0.7 + shortDecay * 0.45);

                    AddWeightOne(artistW, st.Artist, w * 1.0);
                    AddAlbum(albumW, st.Album, w * 0.45);
                    if (!statScore.ContainsKey(st.Key)) statScore[st.Key] = Math.Min(12.0, raw);
                    if (st.Completed > 0 || st.Plays >= 2)
                        AddTextSeedRaw(textSeeds, st.Name, st.Album, st.Artist);
                    if (!isFav && st.Skips > 0)
                        AddWeightOne(artistNeg, st.Artist, Math.Min(st.Skips, 3) * 0.35 * shortDecay);
                }
            }

            // 画像权重归一化：最高歌手 12 分、最高专辑 8 分，避免个别老歌把其它信号淹没
            NormalizeWeights(artistW, 12.0);
            NormalizeWeights(albumW, 8.0);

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
                if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                if (string.Equals(s.Source, Src.Local, StringComparison.OrdinalIgnoreCase)) continue; // 本地文件（含自测音轨）不进在线推荐
                bool isFav = favKeys.Contains(s.Key);
                if (!isFav && (rejectedSet.Contains(s.Key) || IsLowValueTitle(s.Name))) continue;

                double score = 0;
                if (isFav) score += 9.0;

                double bestArtist = 0;
                double bestNeg = 0;
                if (s.Artists != null)
                {
                    foreach (var a in s.Artists)
                    {
                        string ak = Norm(a);
                        double w;
                        if (artistW.TryGetValue(ak, out w) && w > bestArtist) bestArtist = w;
                        double nw;
                        if (artistNeg.TryGetValue(ak, out nw) && nw > bestNeg) bestNeg = nw;
                    }
                }
                if (!isFav && bestNeg >= 2.0) continue;   // 同一歌手被多次明确拒绝，直接跳过
                score += bestArtist;
                score -= bestNeg * 4.5;                    // 单次拒绝也显著降权

                double bestAlbum = 0;
                if (!string.IsNullOrEmpty(s.Album))
                {
                    double w;
                    if (albumW.TryGetValue(Norm(s.Album), out w)) bestAlbum = w;
                }
                score += bestAlbum * 0.7;

                // 文本相似只做锦上添花；旧版 1.8 权重大，容易把歌名带相同字眼的无关歌推上来
                double textSim = TextSimilarity(s, textSeeds);
                score += textSim * 0.6;

                double sb;
                bool hasStat = statScore.TryGetValue(s.Key, out sb);
                if (hasStat) score += Math.Min(4.0, sb * 0.6);

                // 口味门槛：非收藏/非历史认可的候选，必须至少命中偏好歌手、偏好专辑相关文本或强历史，
                // 不再把零相关的“每日推荐”或搜索结果拿来凑够数量（以前会混进完全无关的歌）。
                if (!isFav)
                {
                    bool artistHit = bestArtist > 0.25;
                    bool albumTextHit = bestAlbum > 1.0 && textSim > 0.15;
                    if (!artistHit && !albumTextHit && !hasStat) continue;
                    if (score <= 0.5) continue;
                }

                // 最近播过的降权，避免连着重复；候选太少时减轻，保证有歌可推
                if (recentSet.Contains(s.Key))
                    score -= smallPool ? 3.5 : 10.0;

                // 多样性：和上一首同歌手轻微降权
                if (!string.IsNullOrEmpty(curArtist) && candidates.Count > 8 && s.Artists != null)
                {
                    foreach (var a in s.Artists)
                    {
                        if (Norm(a) == curArtist) { score -= 2.5; break; }
                    }
                }

                // 少量随机探索，只在相近分数间打散，不再让低分候选靠随机翻身
                score += _rng.NextDouble() * 0.35;

                scored.Add(new KeyValuePair<Song, double>(s, score));
            }

            scored.Sort(delegate(KeyValuePair<Song, double> x, KeyValuePair<Song, double> y)
            {
                return y.Value.CompareTo(x.Value);
            });

            // 两轮选歌：第一轮同一歌手最多 2 首 + 同专辑最多 3 首，保证口味匹配又不至于整批同一个人；
            // 候选不够时第二轮放开限制补齐。
            var result = new List<Song>();
            var picked = new HashSet<string>();
            var artistCount = new Dictionary<string, int>();
            var albumCount = new Dictionary<string, int>();
            for (int pass = 0; pass < 2 && result.Count < count; pass++)
            {
                for (int i = 0; i < scored.Count && result.Count < count; i++)
                {
                    Song s = scored[i].Key;
                    if (s == null || string.IsNullOrEmpty(s.Key) || !picked.Add(s.Key)) continue;
                    string aKey = s.Artists != null && s.Artists.Count > 0 ? Norm(s.Artists[0]) : "";
                    string alKey = Norm(s.Album);
                    if (pass == 0)
                    {
                        int ac = 0, alc = 0;
                        if (aKey.Length > 0) artistCount.TryGetValue(aKey, out ac);
                        if (alKey.Length > 0) albumCount.TryGetValue(alKey, out alc);
                        if (aKey.Length > 0 && ac >= 2) { picked.Remove(s.Key); continue; }
                        if (alKey.Length > 0 && alc >= 3) { picked.Remove(s.Key); continue; }
                    }
                    result.Add(s);
                    if (aKey.Length > 0)
                    {
                        int ac;
                        artistCount.TryGetValue(aKey, out ac);
                        artistCount[aKey] = ac + 1;
                    }
                    if (alKey.Length > 0)
                    {
                        int alc;
                        albumCount.TryGetValue(alKey, out alc);
                        albumCount[alKey] = alc + 1;
                    }
                }
            }
            return result;
        }

        // ------------------------------------------------------------ 内部：候选/画像

        /// <summary>按当前口味给出最值得检索的歌手名（只取收藏 + 可信强历史，队列不参与画像），供无限模式扩充候选池。</summary>
        public static List<string> TopArtists(List<Song> favorites, List<Song> queue, int count)
        {
            EnsureLoaded();
            if (count <= 0) count = 1;
            var weights = new Dictionary<string, double>();
            var display = new Dictionary<string, string>();
            var favKeys = new HashSet<string>();

            if (favorites != null)
            {
                foreach (var f in favorites)
                {
                    if (f == null) continue;
                    if (!string.IsNullOrEmpty(f.Key)) favKeys.Add(f.Key);
                    if (f.Artists == null) continue;
                    for (int i = 0; i < f.Artists.Count; i++)
                    {
                        string a = f.Artists[i];
                        string k = Norm(a);
                        if (k.Length < 2) continue;
                        if (!display.ContainsKey(k)) display[k] = a.Trim();
                        AddWeightOne(weights, k, i == 0 ? 7.0 : 2.0);
                    }
                }
            }
            lock (_gate)
            {
                long now = NowUnix();
                foreach (var st in _stats)
                {
                    if (string.IsNullOrEmpty(st.Key)) continue;
                    if (IsLocalStatKey(st.Key)) continue;
                    bool isFav = favKeys.Contains(st.Key);
                    if (!isFav)
                    {
                        if (FindRejectedLocked(st.Key) != null) continue;
                        // 自动推荐里被反复播放/完播的歌同样反映口味，不再把最强信号排除在画像外。
                        if (!IsPositiveStat(st, _autoSet.Contains(st.Key))) continue;
                    }
                    string k = Norm(st.Artist);
                    if (k.Length < 2) continue;
                    double ageDays = (now - st.LastAt) / 86400.0;
                    if (ageDays < 0) ageDays = 0;
                    double longDecay = Math.Pow(0.5, ageDays / HalfLifeDays);
                    double shortDecay = Math.Pow(0.5, ageDays / ShortHalfLifeDays);
                    double compRate = st.Plays > 0 ? (double)st.Completed / st.Plays : 0.5;
                    if (compRate > 1.5) compRate = 1.5;
                    if (compRate < 0) compRate = 0;
                    int plays = Math.Min(st.Plays, 15);
                    int completed = Math.Min(st.Completed, 20);
                    int skips = Math.Min(st.Skips, 10);
                    double raw = 0.45 * plays + 0.65 * completed * (0.5 + 0.5 * compRate) - 0.8 * skips;
                    if (raw < 0) raw = 0;
                    double w = raw * (longDecay * 0.7 + shortDecay * 0.45);
                    if (w <= 0) continue;
                    if (!display.ContainsKey(k)) display[k] = st.Artist.Trim();
                    AddWeightOne(weights, k, w * 1.0);
                }
            }

            var list = new List<KeyValuePair<string, double>>();
            foreach (var kv in weights)
                if (kv.Value > 0 && kv.Key.Length >= 2 && display.ContainsKey(kv.Key)) list.Add(kv);
            list.Sort(delegate(KeyValuePair<string, double> x, KeyValuePair<string, double> y)
            {
                return y.Value.CompareTo(x.Value);
            });
            var result = new List<string>();
            for (int i = 0; i < list.Count && result.Count < count; i++)
                result.Add(display[list[i].Key]);
            return result;
        }

        /// <summary>是否算“可信的强正反馈”：非自动推荐、至少两次播放或两次完播、没有反复切走。</summary>
        private static bool IsStrongSignal(PlayStat st)
        {
            if (st == null) return false;
            if (st.Skips >= 3) return false;
            double compRate = st.Plays > 0 ? (double)st.Completed / st.Plays : 0.0;
            if (st.Skips > 0 && compRate < 0.5) return false;
            return st.Plays >= 2 || st.Completed >= 2;
        }

        /// <summary>
        /// 自动推荐曲的“被认可”判定：不能因为只播放了 1-2 次（可能是重试/误触）就计入画像，
        /// 但反复播放或多次完播说明用户真的喜欢，必须进入口味画像。
        /// </summary>
        private static bool IsPositiveStat(PlayStat st, bool auto)
        {
            if (!IsStrongSignal(st)) return false;
            if (!auto) return true;
            if (st.Plays >= 3 || st.Completed >= 2) return true;
            return st.Plays >= 2 && st.Completed >= 1 && st.Skips == 0;
        }

        private static void AddFavoriteArtists(Dictionary<string, double> dict, Song f,
            double primaryWeight, double otherWeight)
        {
            if (dict == null || f == null || f.Artists == null) return;
            for (int i = 0; i < f.Artists.Count; i++)
                AddWeightOne(dict, f.Artists[i], i == 0 ? primaryWeight : otherWeight);
        }

        private static void NormalizeWeights(Dictionary<string, double> dict, double maxValue)
        {
            if (dict == null || dict.Count == 0) return;
            double max = 0;
            foreach (var kv in dict) if (kv.Value > max) max = kv.Value;
            if (max <= maxValue || max <= 0) return;
            double scale = maxValue / max;
            var keys = new List<string>(dict.Keys);
            foreach (var k in keys) dict[k] *= scale;
        }

        private static void AddCandidates(Dictionary<string, Song> dict, List<Song> list,
            HashSet<string> favKeys, HashSet<string> exclude, HashSet<string> seenSoft,
            HashSet<string> autoSet, HashSet<string> rejectedSet)
        {
            if (list == null) return;
            foreach (var s in list)
            {
                if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                if (string.Equals(s.Source, Src.Local, StringComparison.OrdinalIgnoreCase)) continue;
                // 收藏签名在排除前记录：即使收藏已在队列里，也仍然是画像的正反馈
                if (favKeys != null) favKeys.Add(s.Key);
                bool isFav = favKeys != null && favKeys.Contains(s.Key);
                if (exclude != null && exclude.Contains(s.Key)) continue;
                if (!isFav)
                {
                    if (rejectedSet != null && rejectedSet.Contains(s.Key)) continue;
                    if (autoSet != null && autoSet.Contains(s.Key)) continue;
                    if (IsLowValueTitle(s.Name)) continue;
                }
                if (dict.ContainsKey(s.Key)) continue;
                string soft = SongSoftKey(s);
                if (soft.Length > 0 && seenSoft != null && !seenSoft.Add(soft)) continue;
                dict[s.Key] = s;
            }
        }

        /// <summary>跨平台同曲去重用的软键：规范化歌名 + 首位歌手。</summary>
        public static string SongSoftKey(Song s)
        {
            if (s == null) return "";
            string name = Norm(s.Name);
            if (name.Length == 0) return "";
            string artist = (s.Artists != null && s.Artists.Count > 0) ? Norm(s.Artists[0]) : "";
            return name + "|" + artist;
        }

        /// <summary>候选歌曲的第一歌手是否精确匹配指定歌手（避免搜索把同名/合作/无关曲目算进来）。</summary>
        public static bool MatchesArtist(Song s, string artistName)
        {
            if (s == null || s.Artists == null || s.Artists.Count == 0) return false;
            string want = Norm(artistName);
            if (want.Length < 2) return false;
            // 只认第一歌手：搜索歌手名时，结果里经常混进“专辑歌手/客串”完全无关的曲目。
            string got = Norm(s.Artists[0]);
            if (got.Length < 2) return false;
            if (got == want) return true;
            if (want.Length >= 3 && got.Length >= 3
                && (got.IndexOf(want, StringComparison.Ordinal) >= 0
                    || want.IndexOf(got, StringComparison.Ordinal) >= 0))
                return true;
            return false;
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
            _autoSet.Clear();
            _autoOrder.Clear();
            _rejected.Clear();
            if (!File.Exists(HistPath)) return;
            string rawHist = File.ReadAllText(HistPath, Encoding.UTF8);
            if (string.IsNullOrEmpty(rawHist) || rawHist.Trim().Length == 0) return;
            var j = J.Parse(rawHist);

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

            foreach (var it in j.At("auto").Items)
            {
                string k = it.Str();
                if (string.IsNullOrEmpty(k)) continue;
                if (_autoSet.Add(k)) _autoOrder.Add(k);
            }

            foreach (var it in j.At("rejected").Items)
            {
                string k = it.Str("k");
                if (string.IsNullOrEmpty(k)) continue;
                var r = new RejectedSong();
                r.Key = k;
                r.Name = it.Str("n");
                r.Artist = it.Str("a");
                r.At = it.Long("t");
                _rejected.Add(r);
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
                var auto = new List<object>();
                foreach (var k in _autoOrder) auto.Add(k);
                var rejected = new List<object>();
                foreach (var r in _rejected)
                {
                    var d = new Dictionary<string, object>();
                    d["k"] = r.Key;
                    d["n"] = r.Name ?? "";
                    d["a"] = r.Artist ?? "";
                    d["t"] = r.At;
                    rejected.Add(d);
                }

                var root = new Dictionary<string, object>();
                root["stats"] = arr;
                root["recent"] = recent;
                root["auto"] = auto;
                root["rejected"] = rejected;
                // 原子写：先写临时文件再替换。以前直接 WriteAllText 覆盖，进程中途退出/被杀时
                // 会把 playhistory.json 截成 0 字节（用户机器上实测 0 字节 → 播放历史、自动推荐标记、
                // 不喜欢记录全部丢失，本地算法只剩收藏可用，推荐当然「没用」）。
                string json = J.ToJson(root);
                string tmp = HistPath + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                try
                {
                    if (File.Exists(HistPath)) File.Replace(tmp, HistPath, null);
                    else File.Move(tmp, HistPath);
                }
                catch
                {
                    try { File.Copy(tmp, HistPath, true); File.Delete(tmp); }
                    catch { }
                }
            }
            catch (Exception ex) { Log.Warn("播放历史保存失败：" + ex.Message); }
        }
    }
}
