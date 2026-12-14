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
}
