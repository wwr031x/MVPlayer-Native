// 「主动拉一次账号信息」的通用契约。
// 有的平台登录后用 cookie 还能查到 vip 等级、昵称头像，宿主刷新登录态时用它。
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    public interface IAccountRefresher
    {
        /// <summary>带着当前 cookie 去平台查一次账号信息，失败返回 null。</summary>
        Task<Account> RefreshAccountAsync(CancellationToken ct);
    }
}
