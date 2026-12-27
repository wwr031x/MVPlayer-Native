// 「推荐歌单 / 日推歌曲」的通用契约。
// 宿主首页只认这个接口，不认 NetEasePlatform 这个具体类型 —— 平台才能搬到插件里。
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public interface IRecommendProvider
    {
        /// <summary>每日推荐歌单（登录后才有）。</summary>
        Task<List<Playlist>> GetDailyPlaylistsAsync(CancellationToken ct);

        /// <summary>热门推荐歌单（未登录或日推为空时兜底）。</summary>
        Task<List<Playlist>> GetRecommendedPlaylistsAsync(int limit, CancellationToken ct);
    }
}
