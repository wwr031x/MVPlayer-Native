// 统一歌词服务 + 全应用取词去重中枢。
//
// 以前的取词逻辑只活在 MainForm 的界面异步流程里：预取器只能直取原平台歌词，
// 跨平台兜底、缓存、去重都各写一份，歌曲还没轮到播放时没有人替它把歌词准备好。
// 现在所有入口（界面当前曲、下一首预取、队列/歌单后台预热）全部走这里：
//   1) LyricStore 内存/磁盘持久缓存命中 → 0 网络、0 等待；
//   2) 同一首歌的并发请求合并成同一个 Task，绝不重复打接口；
//   3) 原平台直取（4.5s 硬超时）→ 原平台为空才跨平台映射网易云 → 网易云重试一次；
//   4) 取到的歌词立刻写入 LyricStore，下一首/下次启动直接命中。
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    internal sealed class LyricResult
    {
        public string Text = "";
        public string Error = "";
        public bool FromCache;
        public int ElapsedMs;
        public string SourcePlatform = "";
    }

    internal static class LyricService
    {
        // ------------------------------------------------------------ 跨平台匹配工具

        public static string FirstArtistOf(Song s)
        {
            if (s == null || s.Artists == null) return "";
            for (int i = 0; i < s.Artists.Count; i++)
            {
                string a = s.Artists[i];
                if (!string.IsNullOrWhiteSpace(a)) return a.Trim();
            }
            return "";
        }

        /// <summary>歌手名归一化；「未知歌手」这种占位不算歌手。</summary>
        public static string ArtistNorm(Song s)
        {
            if (s == null) return "";
            string t = s.ArtistText ?? "";
            if (t == "未知歌手") t = "";
            return LrcNorm(t);
        }

        /// <summary>对齐 Electron 的 norm()：小写 + 去掉空白 / 括号 / 连字符 / 点 / 间隔号。</summary>
        public static string LrcNorm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = char.ToLowerInvariant(s[i]);
                if (char.IsWhiteSpace(c)) continue;
                if ("-_.·・()（）[]【】".IndexOf(c) >= 0) continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 从网易云搜索结果里挑最像原曲的一首：先「歌名 + 歌手」严格匹配，不过再只按歌名兜底；
        /// 同一档里优先时长最接近的，避免搜到同名翻唱/remix（歌词时间轴不同，会表现成整首歌词错位）。
        /// </summary>
        public static Song PickMappedSong(List<Song> list, string wantT, string wantA, int wantDurMs)
        {
            if (list == null || list.Count == 0) return null;
            var strict = new List<Song>();
            var exact = new List<Song>();
            var loose = new List<Song>();
            for (int i = 0; i < list.Count; i++)
            {
                Song c = list[i];
                if (c == null) continue;
                string st = LrcNorm(c.Name);
                if (st.Length == 0) continue;
                bool titleMatch = st.IndexOf(wantT, StringComparison.Ordinal) >= 0 ||
                                  wantT.IndexOf(st, StringComparison.Ordinal) >= 0;
                if (!titleMatch) continue;
                string sa = ArtistNorm(c);
                bool artistMatch = wantA.Length == 0 || sa.Length == 0 ||
                                   sa.IndexOf(wantA, StringComparison.Ordinal) >= 0 ||
                                   wantA.IndexOf(sa, StringComparison.Ordinal) >= 0;
                if (artistMatch) strict.Add(c);
                if (LrcNorm(c.Name) == wantT) exact.Add(c);
                loose.Add(c);
            }
            Song pick = PickClosestDuration(strict, wantDurMs, 4500);
            if (pick != null) return pick;
            pick = PickClosestDuration(exact, wantDurMs, 6000);
            if (pick != null) return pick;
            pick = PickClosestDuration(loose, wantDurMs, 8000);
            if (pick != null) return pick;
            if (strict.Count > 0) return strict[0];
            if (exact.Count > 0) return exact[0];
            return loose.Count > 0 ? loose[0] : null;
        }

        public static Song PickClosestDuration(List<Song> list, int wantDurMs, int maxDiffMs)
        {
            if (list == null || list.Count == 0) return null;
            Song best = null;
            int bestDiff = int.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                Song c = list[i];
                if (c == null || c.DurationMs <= 0) continue;
                int diff = wantDurMs > 0 ? Math.Abs(c.DurationMs - wantDurMs) : 0;
                if (wantDurMs > 0 && diff > maxDiffMs) continue;
                if (diff < bestDiff) { bestDiff = diff; best = c; }
            }
            return best;
        }

        // ------------------------------------------------------------ 网络取词

        /// <summary>给单个平台取词加硬超时，防止一个卡住的口子把整首歌的歌词拖到十几秒。</summary>
        public static async Task<string> FetchBoundedAsync(IPlatform plat, Song target, int timeoutMs, CancellationToken ct)
        {
            if (plat == null || target == null) return null;
            using (var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                try
                {
                    attemptCts.CancelAfter(timeoutMs);
                    string got = await plat.GetLyricAsync(target, attemptCts.Token).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    return got;
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) throw;
                    throw new TimeoutException("取词超时 " + timeoutMs + "ms");
                }
            }
        }

        /// <summary>跨平台映射：QQ / 酷狗 / 汽水 / 其它源原平台无词时，拿歌名去网易云搜一遍。</summary>
        public static async Task<Song> MapToNetEaseAsync(Aggregator agg, Song s, CancellationToken ct)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.Name) || agg == null) return null;
            string title = s.Name.Trim();
            string artist = FirstArtistOf(s);
            string wantT = LrcNorm(title);
            string wantA = LrcNorm(artist);
            if (wantT.Length == 0) return null;

            var queries = new List<string>();
            queries.Add(title);
            if (wantA.Length > 0 && wantA != wantT) queries.Add(title + " " + artist);

            for (int i = 0; i < queries.Count; i++)
            {
                if (ct.IsCancellationRequested) return null;
                string q = queries[i];
                List<Song> got = null;
                try
                {
                    got = await agg.SearchAsync(Src.NetEase, q, 20, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    Log.Warn("[lyric] 跨平台映射搜索失败 q=" + q + "：" + ex.Message);
                    continue;
                }

                Song hit = PickMappedSong(got, wantT, wantA, s.DurationMs);
                Log.Info("[lyric] 跨平台映射 q=" + q + " n=" + (got == null ? 0 : got.Count) +
                         " hit=" + (hit == null ? "-" : ((hit.Name ?? "") + " / " + (hit.ArtistText ?? ""))));
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>完整智能取词（不带界面状态）：缓存 → 原平台 → 跨平台兜底；成功后写持久缓存。</summary>
        public static async Task<LyricResult> FetchAsync(Aggregator agg, Song s, CancellationToken ct)
        {
            var res = new LyricResult();
            if (s == null) return res;
            int started = Environment.TickCount;

            string cached;
            if (LyricStore.TryGet(s.Key, out cached))
            {
                res.Text = cached;
                res.FromCache = true;
                res.ElapsedMs = 0;
                res.SourcePlatform = "cache";
                return res;
            }

            if (s.Source != Src.Local && (agg == null || agg.Get(s.Source) == null))
            {
                // 插件尚未注册完成（例如窗口刚创建时的首页快照预热）：直接放弃本次，不重试、不记空词。
                res.Error = "平台未就绪";
                res.ElapsedMs = Environment.TickCount - started;
                return res;
            }

            string text = null;
            string lastErr = "";
            Song mappedHit = null;

            // 1) 原平台直取：QQ/酷狗/汽水/网易云自身都有歌词接口，单次请求远快于跨平台搜索。
            if (s.Source != Src.Local)
            {
                int t0 = Environment.TickCount;
                try
                {
                    IPlatform plat = agg == null ? null : agg.Get(s.Source);
                    text = await FetchBoundedAsync(plat, s, 4500, ct).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(text))
                    {
                        Log.Warn("[lyric] 原平台取词为空（" + s.Source + "，" + (Environment.TickCount - t0) + "ms）：" + s.Name);
                    }
                    else
                    {
                        res.SourcePlatform = s.Source;
                        Log.Info("[lyric] 原平台取词命中（" + s.Source + "，" + (Environment.TickCount - t0) + "ms）：" + s.Name);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    lastErr = ex.Message;
                    text = null;
                    Log.Warn("[lyric] 原平台取词失败（" + s.Source + "）：" + ex.Message);
                }
                text = string.IsNullOrEmpty(text) ? null : text;
            }

            // 2) 原平台没有词：非网易云跨平台映射到网易云兜底；网易云自身只短重试一次。
            if (string.IsNullOrEmpty(text) && s.Source != Src.NetEase)
            {
                int tMap = Environment.TickCount;
                Song mapped = null;
                try { mapped = await MapToNetEaseAsync(agg, s, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    lastErr = ex.Message;
                    Log.Warn("[lyric] 跨平台映射异常：" + ex.Message);
                }

                if (mapped != null)
                {
                    mappedHit = mapped;
                    Log.Info("[lyric] 跨平台映射成功（" + (Environment.TickCount - tMap) + "ms）：" +
                             s.Source + " " + s.Name + " → " + mapped.Name + " / " + mapped.ArtistText);
                    if (!string.IsNullOrEmpty(mapped.LyricText))
                    {
                        text = mapped.LyricText;
                        res.SourcePlatform = mapped.Source;
                    }
                    else
                    {
                        int t0 = Environment.TickCount;
                        try
                        {
                            IPlatform ne = agg == null ? null : agg.Get(Src.NetEase);
                            text = await FetchBoundedAsync(ne, mapped, 4500, ct).ConfigureAwait(false);
                            if (!string.IsNullOrEmpty(text))
                            {
                                res.SourcePlatform = Src.NetEase;
                                Log.Info("[lyric] 网易云兜底取词命中（" + (Environment.TickCount - t0) + "ms）：" + mapped.Name);
                            }
                            else
                            {
                                Log.Warn("[lyric] 网易云兜底取词为空（" + (Environment.TickCount - t0) + "ms）：" + mapped.Name);
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            lastErr = ex.Message;
                            text = null;
                            Log.Warn("[lyric] 网易云兜底取词失败：" + ex.Message);
                        }
                        text = string.IsNullOrEmpty(text) ? null : text;
                    }
                }
                else
                {
                    Log.Info("[lyric] 跨平台映射未命中（" + (Environment.TickCount - tMap) + "ms）：" + s.Source + " " + s.Name);
                }
            }
            else if (string.IsNullOrEmpty(text) && s.Source == Src.NetEase)
            {
                // 网易云自身第一次空返回时只补一次短暂重试，不再 1.2s + 2.4s 干等。
                try { await Task.Delay(350, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                int t0 = Environment.TickCount;
                try
                {
                    IPlatform ne = agg == null ? null : agg.Get(Src.NetEase);
                    text = await FetchBoundedAsync(ne, s, 4000, ct).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(text))
                    {
                        res.SourcePlatform = Src.NetEase;
                        Log.Info("[lyric] 网易云重试命中（" + (Environment.TickCount - t0) + "ms）：" + s.Name);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    lastErr = ex.Message;
                    text = null;
                }
                text = string.IsNullOrEmpty(text) ? null : text;
            }

            res.Text = text ?? "";
            res.Error = lastErr;
            res.ElapsedMs = Environment.TickCount - started;
            if (res.Text.Length > 0)
            {
                LyricStore.Save(s.Key, res.Text);
                // 跨平台映射命中的网易云条目同时缓存一份，之后直接播网易云版本也能秒出。
                if (mappedHit != null && !string.Equals(mappedHit.Key, s.Key, StringComparison.Ordinal))
                {
                    try { LyricStore.Save(mappedHit.Key, res.Text); } catch { }
                }
            }
            return res;
        }
    }

    /// <summary>
    /// 取词去重中枢：同一首歌无论被界面、预取器还是队列预热器同时请求，只发一次网络请求。
    /// 返回的 Task 完成后歌词已在 LyricStore 内（成功时），调用方可以选择取消等待而不影响后台落盘。
    /// </summary>
    internal static class LyricHub
    {
        private const int OverallTimeoutMs = 16000;
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Task<LyricResult>> _inflight =
            new Dictionary<string, Task<LyricResult>>(StringComparer.Ordinal);

        public static Task<LyricResult> FetchAsync(Aggregator agg, Song song)
        {
            if (song == null) return Task.FromResult(new LyricResult());
            string key = song.Key;
            string cached;
            if (LyricStore.TryGet(key, out cached))
            {
                return Task.FromResult(new LyricResult
                {
                    Text = cached,
                    FromCache = true,
                    ElapsedMs = 0,
                    SourcePlatform = "cache"
                });
            }

            lock (Gate)
            {
                Task<LyricResult> running;
                if (_inflight.TryGetValue(key, out running) && running != null) return running;

                var tcs = new TaskCompletionSource<LyricResult>();
                Task<LyricResult> task = tcs.Task;
                _inflight[key] = task;
                // 不在锁内启动异步链路，也不捕获 UI 同步上下文：整条链在后台跑完。
                Task.Run(async delegate
                {
                    LyricResult res = null;
                    try
                    {
                        using (var cts = new CancellationTokenSource(OverallTimeoutMs))
                        {
                            res = await LyricService.FetchAsync(agg, song, cts.Token).ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        res = new LyricResult { Error = "取词超时" };
                    }
                    catch (Exception ex)
                    {
                        res = new LyricResult { Error = ex.Message };
                        Log.Warn("[lyric] 取词异常：" + ex.Message);
                    }
                    if (res != null && !string.IsNullOrEmpty(res.Text))
                    {
                        // LyricService 已写盘；这里补齐一层内存写入，防止极端情况下写盘失败后重启丢缓存。
                        LyricStore.Save(key, res.Text);
                    }
                    lock (Gate) { _inflight.Remove(key); }
                    tcs.TrySetResult(res ?? new LyricResult());
                });
                return task;
            }
        }
    }
}