// 可选能力：平台插件自己缓存了 Cookie / token 时，用户点「退出登录」后宿主通知它清掉内存态。
// 只清 Settings 里的账号字段不够：插件内存里的 CookieContainer 还在，刷新资料/拉歌单仍可能把账号登回来。
namespace MVPlayerNative.Platforms
{
    public interface ILogoutAware
    {
        void OnLoggedOut();
    }
}