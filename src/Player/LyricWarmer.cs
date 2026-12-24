// 歌词后台预热器。
//
// 目标：用户点歌时 StartPlay 只做一次内存/磁盘字典查询就拿到歌词，不等待任何接口。
// 做法：
//   - 两级队列：urgent = 当前曲 + 后面 6 首 + 前面 2 首（切歌/启动恢复时重排）；
//               normal = 队列其余歌曲 / 刚打开的歌单 / 搜索结果 / 每日推荐 / 收藏。
//     列表预热永远排在 urgent 之后，不会把当前曲挤到后面去。
//   - 单并发：实测对同一歌词接口并发 2 路会把单次响应从 ~150ms 拉到 1~4s，
//     反而连累播放地址解析；串行既稳又不抢占播放关键路径，一个 40 首队列通常几秒内全部入库。
//   - 同一首歌由 LyricHub 全局去重，界面/预取/预热不会重复打同一个接口。
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MVPlayerNative.Core;
using MVPlayerNative.Platforms;

namespace MVPlayerNative.Player
{
    internal sealed class LyricWarmer
    {
        private const int DefaultAhead = 6;
        private const int DefaultBehind = 2;
        private const int EmptyTtlMs = 5 * 60 * 1000;
        private const int MaxQueueWarm = 96;
        // 切歌/启动后先让路 2.5 秒：等当前曲地址解析、首帧和播放预取跑完，再开始补队列其余歌曲，
        // 避免后台歌词请求与播放地址解析抢同一条平台连接。urgent（当前+下几首）不受此限制。
        private const int NormalHoldMs = 2500;

        private readonly Aggregator _agg;
        private readonly object _gate = new object();
        private readonly List<Song> _urgent = new List<Song>();
        private readonly List<Song> _normal = new List<Song>();
        private readonly HashSet<string> _queued = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _active = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _emptyAt = new Dictionary<string, int>(StringComparer.Ordinal);
        private bool _ready;
        private int _workers;
        private int _normalNotBefore;
        private bool _wakeScheduled;

        public LyricWarmer(Aggregator agg)
        {
            _agg = agg;
        }

        public int PendingCount
        {
            get { lock (_gate) { return _urgent.Count + _normal.Count + _workers; } }
        }

        /// <summary>平台插件全部注册完成后再放行预热，避免在 Agg 为空时误判「无歌词」。</summary>
        public void SetReady()
        {
            lock (_gate) { _ready = true; }
            Pump();
        }

        /// <summary>队列变化/切歌时调用：当前曲与前后几首进 urgent，其余整队列进 normal。</summary>
        public void ResetQueue(IList<Song> songs, int centerIndex, int ahead = DefaultAhead, int behind = DefaultBehind)
        {
            if (songs == null || songs.Count == 0) return;
            int n = songs.Count;
            int center = centerIndex;
            if (center < 0 || center >= n) center = 0;
            var urgent = new List<Song>(ahead + behind + 1);
            var normal = new List<Song>(Math.Min(n, MaxQueueWarm));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            AddOrdered(songs, urgent, seen, center);
            for (int k = 1; k <= ahead && urgent.Count < MaxQueueWarm; k++)
                AddOrdered(songs, urgent, seen, (center + k) % n);
            for (int k = 1; k <= behind && urgent.Count < MaxQueueWarm; k++)
                AddOrdered(songs, urgent, seen, ((center - k) % n + n) % n);
            for (int i = 0; i < n && urgent.Count + normal.Count < MaxQueueWarm; i++)
                AddOrdered(songs, normal, seen, i);

            lock (_gate)
            {
                _urgent.Clear();
                _normal.Clear();
                _queued.Clear();
                _normalNotBefore = unchecked(Environment.TickCount + NormalHoldMs);
                for (int i = 0; i < urgent.Count; i++) EnqueueLocked(urgent[i], 0);
                for (int i = 0; i < normal.Count; i++) EnqueueLocked(normal[i], 1);
            }
            Pump();
        }

        /// <summary>把一批歌单/搜索结果插到 normal 队列最前面（保持传入顺序）。不抢占 current/next 的 urgent。</summary>
        public void WarmFront(IList<Song> songs, int max)
        {
            if (songs == null || songs.Count == 0 || max <= 0) return;
            var add = new List<Song>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < songs.Count && add.Count < max; i++)
            {
                Song s = songs[i];
                if (s == null || string.IsNullOrEmpty(s.Key) || s.Source == Src.Local) continue;
                if (!seen.Add(s.Key)) continue;
                add.Add(s);
            }
            if (add.Count == 0) return;
            lock (_gate)
            {
                for (int i = add.Count - 1; i >= 0; i--) EnqueueLocked(add[i], 2);
            }
            Pump();
        }

        /// <summary>低优先级预热（例如启动时把本地收藏也提前备好），追加到 normal 尾部。</summary>
        public void WarmBack(IList<Song> songs)
        {
            if (songs == null || songs.Count == 0) return;
            bool any = false;
            lock (_gate)
            {
                for (int i = 0; i < songs.Count; i++)
                    if (EnqueueLocked(songs[i], 1)) any = true;
            }
            if (any) Pump();
        }

        private static void AddOrdered(IList<Song> songs, List<Song> order, HashSet<string> seen, int index)
        {
            if (index < 0 || index >= songs.Count) return;
            Song s = songs[index];
            if (s == null || string.IsNullOrEmpty(s.Key) || s.Source == Src.Local) return;
            if (!seen.Add(s.Key)) return;
            order.Add(s);
        }

        /// <summary>target: 0 = urgent 尾部，1 = normal 尾部，2 = normal 头部。</summary>
        private bool EnqueueLocked(Song s, int target)
        {
            if (!_ready) return false;
            if (s == null || string.IsNullOrEmpty(s.Key) || s.Source == Src.Local) return false;
            string key = s.Key;
            if (_queued.Contains(key) || _active.Contains(key)) return false;
            if (LyricStore.HasMemory(key)) return false;
            int emptyAt;
            if (_emptyAt.TryGetValue(key, out emptyAt) && unchecked(Environment.TickCount - emptyAt) < EmptyTtlMs) return false;
            if (target == 0) _urgent.Add(s);
            else if (target == 1) _normal.Add(s);
            else _normal.Insert(0, s);
            _queued.Add(key);
            return true;
        }

        private Song TakeLocked(out int waitMs)
        {
            waitMs = 0;
            while (_urgent.Count > 0)
            {
                Song s = _urgent[0];
                _urgent.RemoveAt(0);
                string key = s.Key;
                _queued.Remove(key);
                if (IsSkippableLocked(key)) continue;
                _active.Add(key);
                return s;
            }
            if (_normal.Count == 0) return null;
            int remain = unchecked(_normalNotBefore - Environment.TickCount);
            if (remain > 0)
            {
                waitMs = remain;
                return null;
            }
            while (_normal.Count > 0)
            {
                Song s = _normal[0];
                _normal.RemoveAt(0);
                string key = s.Key;
                _queued.Remove(key);
                if (IsSkippableLocked(key)) continue;
                _active.Add(key);
                return s;
            }
            return null;
        }

        private bool IsSkippableLocked(string key)
        {
            if (_active.Contains(key) || LyricStore.HasMemory(key)) return true;
            int emptyAt;
            return _emptyAt.TryGetValue(key, out emptyAt) && unchecked(Environment.TickCount - emptyAt) < EmptyTtlMs;
        }

        private void Pump()
        {
            Song start = null;
            int waitMs = 0;
            lock (_gate)
            {
                if (!_ready || _workers > 0) return;
                start = TakeLocked(out waitMs);
                if (start == null)
                {
                    if (waitMs > 0 && !_wakeScheduled)
                    {
                        _wakeScheduled = true;
                        int delay = waitMs;
                        Task.Run(async delegate
                        {
                            try { await Task.Delay(delay).ConfigureAwait(false); } catch { }
                            lock (_gate) { _wakeScheduled = false; }
                            Pump();
                        });
                    }
                    return;
                }
                _workers++;
            }
            if (start != null)
            {
                Song song = start;
                Task.Run(async delegate
                {
                    await WorkAsync(song).ConfigureAwait(false);
                });
            }
        }

        private async Task WorkAsync(Song s)
        {
            LyricResult r = null;
            try
            {
                r = await LyricHub.FetchAsync(_agg, s).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn("[lyric-warm] 预热异常：" + s.Name + " · " + ex.Message);
            }
            string key = s.Key;
            bool hasLyric = r != null && !string.IsNullOrEmpty(r.Text);
            bool notReady = r != null && r.Error == "平台未就绪";
            lock (_gate)
            {
                _active.Remove(key);
                if (_workers > 0) _workers--;
                if (hasLyric) _emptyAt.Remove(key);
                else if (!notReady) _emptyAt[key] = Environment.TickCount;
            }
            if (hasLyric && r != null && !r.FromCache)
            {
                Log.Info("[lyric-warm] 已后台入库：" + s.Name + " · " + r.ElapsedMs + "ms");
            }
            Pump();
        }
    }
}