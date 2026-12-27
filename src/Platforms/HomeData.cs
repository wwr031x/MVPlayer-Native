// 主页取数的包装层：缓存优先 + 后台刷新 + 可放弃的超时。
// 平台适配器（NetEasePlatform 等）只管「怎么拉」，这里管「拉之前先看缓存、拉完写缓存」。
// 这样 MainForm.LoadHome 可以纯并行、不管缓存细节；打开歌单走的 GetTracksAsync 也复用同一份缓存。
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public static class HomeData
    {
        /// <summary>
        /// 我的歌单：有登录态且缓存新鲜 → 直接给缓存（0 网络），同时后台静默刷一遍；
        /// 没缓存才等网络。未登录不读缓存，免得登出后还显示上一号的歌单。
        /// </summary>
        public static async Task<List<Playlist>> LoadMineAsync(IPlatform p)
        {
            if (p == null) return null;
            try
            {
                var acc = p.GetAccount();
                bool logged = acc != null && acc.Logged;
                // 未登录时「我的歌单」没有意义，也绝不能带着旧 uid/内存 Cookie 去拉上一号的私人歌单。
                if (!logged) return new List<Playlist>();

                List<Playlist> cached = HomeCache.LoadMine(p.Src);
                if (cached != null && cached.Count > 0)
                {
                    RefreshMineInBackground(p);
                    return cached;
                }

                List<Playlist> list = await p.GetMyPlaylistsAsync(CancellationToken.None).ConfigureAwait(false);
                if (list != null && list.Count > 0) HomeCache.SaveMine(p.Src, list);
                return list;
            }
            catch (Exception ex)
            {
                Log.Warn(p.Src + " 我的歌单加载失败：" + ex.Message);
                return null;
            }
        }

        private static void RefreshMineInBackground(IPlatform p)
        {
            Task.Run(async delegate
            {
                try
                {
                    List<Playlist> fresh = await p.GetMyPlaylistsAsync(CancellationToken.None).ConfigureAwait(false);
                    if (fresh != null && fresh.Count > 0) HomeCache.SaveMine(p.Src, fresh);
                }
                catch { }
            });
        }

        /// <summary>每日推荐：缓存的事在平台适配器内部做（kg/qq/qs/ne 各自知道自己等哪条接口）。</summary>
        public static async Task<List<Song>> LoadDailyAsync(IDailySource d, string src)
        {
            if (d == null) return null;
            try
            {
                // 缓存由各平台插件按自己的 key（如 ne:<uid>、qq:<uin>）负责读写；
                // 这里只透传结果，绝不能把缓存命中的旧列表再写回续期，否则 TTL 永远不会过期。
                return await d.GetDailySongsAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn(src + " 每日推荐加载失败：" + ex.Message);
                return null;
            }
        }

        /// <summary>网易云每日推荐歌单（第 2 层兜底：拿不到日推歌单就取热门推荐）。</summary>
        public static async Task<List<Playlist>> LoadNeDailyPlaylistsAsync(IRecommendProvider ne)
        {
            if (ne == null) return null;
            try
            {
                List<Playlist> cached = HomeCache.LoadReco();
                if (cached != null && cached.Count > 0)
                {
                    Task.Run(async delegate
                    {
                        try
                        {
                            List<Playlist> f = await FetchNeDailyPlaylists(ne).ConfigureAwait(false);
                            if (f != null && f.Count > 0) HomeCache.SaveReco(f);
                        }
                        catch { }
                    });
                    return cached;
                }

                List<Playlist> list = await FetchNeDailyPlaylists(ne).ConfigureAwait(false);
                if (list != null && list.Count > 0) HomeCache.SaveReco(list);
                return list;
            }
            catch (Exception ex)
            {
                Log.Warn("每日推荐歌单加载失败：" + ex.Message);
                return null;
            }
        }

        private static async Task<List<Playlist>> FetchNeDailyPlaylists(IRecommendProvider ne)
        {
            List<Playlist> daily = await ne.GetDailyPlaylistsAsync(CancellationToken.None).ConfigureAwait(false);
            if (daily != null && daily.Count > 0) return daily;
            return await ne.GetRecommendedPlaylistsAsync(12, CancellationToken.None).ConfigureAwait(false);
        }

        /// <summary>
        /// 首页歌单曲目预取：用户点开歌单时能直接命中磁盘缓存（点开 ≤500ms）。
        /// 延迟 2.5s 再跑，别跟首屏的封面下载抢带宽；只取还没缓存的，最多 max 个。
        /// </summary>
        public static void PrefetchTracks(IEnumerable<Playlist> cards, int max, Aggregator agg)
        {
            if (cards == null || max <= 0 || agg == null) return;
            var picks = new List<Playlist>();
            foreach (var pl in cards)
            {
                if (picks.Count >= max) break;
                if (pl == null || string.IsNullOrEmpty(pl.Id)) continue;
                if (pl.Preloaded != null && pl.Preloaded.Count > 0) continue;   // 日推卡本来就有曲目
                if (string.IsNullOrEmpty(pl.Source)) continue;
                if (HomeCache.LoadTracks(pl.Source, pl.Id) != null) continue;
                picks.Add(pl);
            }
            if (picks.Count == 0) return;

            Task.Run(async delegate
            {
                await Task.Delay(2500).ConfigureAwait(false);
                for (int i = 0; i < picks.Count; i++)
                {
                    try
                    {
                        Playlist pl = picks[i];
                        IPlatform p = agg.Get(pl.Source);
                        if (p == null) continue;
                        List<Song> list = await p.GetTracksAsync(pl, CancellationToken.None).ConfigureAwait(false);
                        if (list != null && list.Count > 0) HomeCache.SaveTracks(pl.Source, pl.Id, list);
                    }
                    catch { }
                }
            });
        }
    }
}
