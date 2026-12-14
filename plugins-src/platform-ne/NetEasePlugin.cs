// 网易云平台的插件入口。平台实现来自原来的 Platforms 插件，现在独立成一个 dll。
using MVPlayerNative.Core;
using MVPlayerNative.Platforms;

namespace MvPlatformNetEase
{
    [MVPlugin("platform-ne", "网易云平台")]
    public sealed class NetEasePlugin : MVPluginBase
    {
        public override void Load(IPluginHost host)
        {
            base.Load(host);
            var st = Host.St;
            if (st == null)
            {
                MVPlayerNative.Core.Log.Warn("[platform-ne] 拿不到 Settings，平台未注册");
                return;
            }
            Host.RegisterPlatform(new NetEasePlatform(st));
            MVPlayerNative.Core.Log.Info("[platform-ne] 网易云平台已注册");
        }
    }
}