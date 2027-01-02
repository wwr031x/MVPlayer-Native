// 版本信息单一来源：改这一个文件就够了，release.ps1 会从 AssemblyVersion 读出版本号做包名。
using System.Reflection;

[assembly: AssemblyTitle("MVPlayer")]
[assembly: AssemblyProduct("MVPlayer Native")]
[assembly: AssemblyDescription("第三方音乐播放器：四个平台汇成一张歌单")]
[assembly: AssemblyCompany("MVPlayer")]
[assembly: AssemblyCopyright("Copyright © 2026 MVPlayer")]
[assembly: AssemblyVersion("1.0.13.0")]
[assembly: AssemblyFileVersion("1.0.13.0")]
[assembly: AssemblyInformationalVersion("1.0.13")]

namespace MVPlayerNative
{
    /// <summary>运行期能读到的版本信息（关于页 / 日志 / 更新检查都用这里）。</summary>
    internal static class AppInfo
    {
        /// <summary>对外版本号，形如 1.0.9。</summary>
        public const string Version = "1.0.13";

        /// <summary>渠道标记：正式版 / 测试版。</summary>
        public const string Channel = "测试版";

        /// <summary>产品名，顶栏与关于页共用。</summary>
        public const string Product = "MVPlayer Native";

        /// <summary>一句话卖点。</summary>
        public const string Tagline = "四个平台汇成一张歌单";
    }
}
