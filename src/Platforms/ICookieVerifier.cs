using System.Threading;
using System.Threading.Tasks;

namespace MVPlayerNative.Platforms
{
    /// <summary>
    /// 可选接口：Cookie 登录后做一次轻量有效性校验。
    /// 插件实现它之后，宿主在 LoginByCookieAsync 成功后会再调一次这里；
    /// 返回 false 就回滚账号并提示"Cookie 已失效"，避免粘贴过期 Cookie 也显示登录成功。
    /// 不实现的插件不受影响（宿主按旧逻辑处理）。
    /// </summary>
    public interface ICookieVerifier
    {
        /// <summary>返回 true 表示 Cookie 确实可用；false 表示失效/被风控。</summary>
        Task<bool> VerifyCookieAsync(string cookie, CancellationToken ct);
    }
}
