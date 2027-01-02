// 「歌单搜索」可选能力契约。
// 宿主搜索模式切到「歌单」时，只对实现了这个接口的平台发起歌单检索。
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public interface IPlaylistSearchProvider
    {
        /// <summary>关键词搜索歌单（公开歌单，不要求登录）。</summary>
        Task<List<Playlist>> SearchPlaylistsAsync(string keyword, int limit, CancellationToken ct);
    }
}
