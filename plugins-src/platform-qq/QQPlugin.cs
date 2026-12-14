// QQ音乐平台的插件入口。平台实现来自原来的 Platforms 插件，现在独立成一个 dll。
using MVPlayerNative.Core;
using MVPlayerNative.Platforms;

namespace MvPlatformQQ
{
    [MVPlugin("platform-qq", "QQ音乐平台")]
    public sealed class QQPlugin : MVPluginBase
    {
        public override void Load(IPluginHost host)
        {
            base.Load(host);
            var st = Host.St;
            if (st == null)
            {
                MVPlayerNative.Core.Log.Warn("[platform-qq] 拿不到 Settings，平台未注册");
                return;
            }
            Host.RegisterPlatform(new QQPlatform(st));
            MVPlayerNative.Core.Log.Info("[platform-qq] QQ音乐平台已注册");
        }
    }
}