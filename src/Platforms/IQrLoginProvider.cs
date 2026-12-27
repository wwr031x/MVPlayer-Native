// 扫码登录的通用契约。
// 目的：宿主（MainForm.Login.cs）不再依赖 NetEasePlatform / QishuiPlatform 这些具体类型，
// 这样平台才能真的搬到插件 dll 里。
using System.Threading;
using System.Threading.Tasks;

namespace MVPlayerNative.Platforms
{
    /// <summary>扫码登录的通用状态。</summary>
    public enum QrState
    {
        Waiting = 0,     // 还没扫
        Scanned = 1,     // 扫了，等手机确认
        Success = 2,     // 登录成功
        Expired = 3,     // 二维码过期
        Failed = 4       // 出错
    }

    /// <summary>
    /// 一个平台如果支持扫码登录，实现这个接口。
    /// 宿主只认这个接口，不认具体平台类。
    /// </summary>
    public interface IQrLoginProvider
    {
        /// <summary>生成扫码会话，返回二维码里要编码的内容（通常是一个 URL）。</summary>
        Task<string> CreateQrAsync(CancellationToken ct);

        /// <summary>轮询扫码结果。session 是 CreateQrAsync 的返回值里带的 key/token。</summary>
        Task<QrState> PollQrAsync(string session, CancellationToken ct);

        /// <summary>用 cookie 直接登录（浏览器登录回来的 cookie）。</summary>
        Task<bool> LoginByCookieAsync(string cookie, CancellationToken ct);

        /// <summary>轮询间隔（毫秒）。不同平台不一样。</summary>
        int PollIntervalMs { get; }
    }

    /// <summary>
    /// 可选能力：有些平台（QQ 音乐）出的是**二维码图片**而不是可编码的 URL，
    /// 内容 key 只在服务端和图片里，客户端没法自己重画，只能直接贴图。
    /// 实现了这个接口，宿主就优先用它给的 PNG，不再调 CreateQrAsync。
    /// </summary>
    public interface IQrPngProvider
    {
        /// <summary>返回二维码 PNG 的原始字节；拿不到就返回 null。</summary>
        Task<byte[]> CreateQrPngAsync(CancellationToken ct);
    }

    /// <summary>
    /// 可选能力：平台的扫码确认页本身是一个可在真实浏览器中运行的官方页面。
    /// 宿主用专用 Edge + CDP 打开该页面，让官方 JS 完成轮询/设备风控，再读取 Cookie。
    /// </summary>
    public interface IQrWebLoginUrlProvider
    {
        /// <summary>生成一次新的扫码会话，并返回可在浏览器打开的官方扫码页 URL。</summary>
        Task<string> CreateWebLoginUrlAsync(CancellationToken ct);
    }

    /// <summary>
    /// 可选能力：扫码确认后服务端要求“二次验证”（抖音 2046 短信验证码）的平台实现此接口。
    /// 宿主轮询时若 SmsVerifyRequired=true 就弹出验证码输入框，把用户输入的验证码交给 SubmitSmsCodeAsync。
    /// </summary>
    public interface IQrSmsVerifyProvider
    {
        /// <summary>当前是否正在等用户输入短信验证码。</summary>
        bool SmsVerifyRequired { get; }
        /// <summary>给用户看的一句话提示（如“验证码已发送至 138****1234”）。</summary>
        string SmsVerifyHint { get; }
        /// <summary>提交验证码：Success=已登录；Waiting/Scanned=已通过、等最终确认（继续轮询）；其它=不对/失败可重试。</summary>
        Task<QrState> SubmitSmsCodeAsync(string code, CancellationToken ct);
        /// <summary>重新发送验证码。</summary>
        Task<bool> ResendSmsCodeAsync(CancellationToken ct);
    }
}
