// 汽水音乐平台的插件入口。平台实现来自原来的 Platforms 插件，现在独立成一个 dll。
using MVPlayerNative.Core;
using MVPlayerNative.Platforms;

namespace MvPlatformQishui
{
    [MVPlugin("platform-qs", "汽水音乐平台")]
    public sealed class QishuiPlugin : MVPluginBase
    {
        public override void Load(IPluginHost host)
        {
            base.Load(host);
            var st = Host.St;
            if (st == null)
            {
                MVPlayerNative.Core.Log.Warn("[platform-qs] 拿不到 Settings，平台未注册");
                return;
            }
            Host.RegisterPlatform(new QishuiPlatform(st));
            MVPlayerNative.Core.Log.Info("[platform-qs] 汽水平台已注册");
        }
    }
}