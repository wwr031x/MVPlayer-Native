// MVPlayer Native —— 纯 .NET Framework 4.8 / WinForms 原生实现，csc 单文件编译。
using System;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using MVPlayerNative.Core;
using MVPlayerNative.UI;

namespace MVPlayerNative
{
    internal static class Program
    {
        // 进程级单实例互斥：防止连点桌面图标开出两个 MVPlayer 同时播同一首歌（听起来就是回声/重奏）。
        private static Mutex _instanceMutex;

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // 普通启动时先抢单实例锁；协议直装（mvplayer://install?plugin=...）仍允许新进程执行安装后再退出。
            bool createdNew = true;
            try { _instanceMutex = new Mutex(true, "Local\\MVPlayerNative_SingleInstance", out createdNew); }
            catch { createdNew = true; }
            if (!createdNew)
            {
                string protoId;
                bool isProtoInstall = PluginProtocol.TryGetInstallPluginId(args, out protoId);
                if (!isProtoInstall)
                {
                    Log.Info("检测到已有 MVPlayer 实例，唤醒已有窗口后退出（避免双实例同时播放产生回声）");
                    try
                    {
                        // 首个实例可能还在启动（主窗体尚未创建），最多等 2.4 秒拿到窗口句柄再置前。
                        for (int attempt = 0; attempt < 12; attempt++)
                        {
                            if (PluginProtocol.FindExistingWindowHandle() != IntPtr.Zero) break;
                            Thread.Sleep(200);
                        }
                        PluginProtocol.ActivateExistingInstance();
                    }
                    catch { }
                    Log.Info("======== 退出 ========");
                    return;
                }
            }
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                Log.Error("UI 线程异常", e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log.Error("未捕获异常", e.ExceptionObject as Exception);
            };
            Log.Info("======== MVPlayer Native 启动 ========");
            int tBoot = Environment.TickCount;
            Log.EnvInfo();
            // 刻意**不**做 DPI 感知：界面全自绘，交给系统做 DPI 虚拟化（整窗位图缩放）
            // 比 per-monitor 下字变小、布局错位安全得多。
            SetupNetwork();
            int tNet = Environment.TickCount;
            if (!SelfTest()) return;
            int tTest = Environment.TickCount;

            // 注册 mvplayer:// 协议（官网插件页一键直装用）；注册失败不影响正常启动。
            PluginProtocol.Register();

            // 命令行或协议唤起：先处理官方插件安装，再决定是否创建主窗体。
            string protoPluginId;
            if (PluginProtocol.TryGetInstallPluginId(args, out protoPluginId))
            {
                Log.Info("[protocol] 收到插件安装请求：" + protoPluginId);
                bool otherInstance = PluginProtocol.HasOtherInstance();
                bool changed, staged;
                string installError;
                bool installed = PluginInstaller.Install(protoPluginId, out changed, out staged, out installError);
                OfficialPluginInfo info = OfficialPlugins.Find(protoPluginId);
                string pluginName = info != null ? info.Name : protoPluginId;

                if (otherInstance)
                {
                    // 已有 MVPlayer 在运行：当前进程只做安装，不再开第二个播放器窗口。
                    // MessageBox 必须挂在已有主窗体上，否则会被置前的主窗口挡住。
                    PluginProtocol.ActivateExistingInstance();
                    IntPtr ownerHandle = PluginProtocol.FindExistingWindowHandle();
                    IWin32Window owner = ownerHandle != IntPtr.Zero
                        ? new PluginProtocol.WindowOwner(ownerHandle) : null;
                    if (!installed)
                    {
                        MessageBox.Show(owner, installError ?? "安装失败，请稍后重试。", "MVPlayer 官方插件",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else if (!changed)
                    {
                        MessageBox.Show(owner, "官方插件「" + pluginName + "」已安装，无需重复安装。", "MVPlayer 官方插件",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        MessageBox.Show(owner, "官方插件「" + pluginName + "」已安装。\n\nMVPlayer 当前正在运行，请关闭后重新打开，让插件生效。",
                            "MVPlayer 官方插件", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    PluginProtocol.ActivateExistingInstance();
                    Log.Info("======== 退出 ========");
                    return;
                }

                if (!installed)
                {
                    MessageBox.Show(installError ?? "安装失败，请稍后重试。", "MVPlayer 官方插件",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else if (!changed)
                {
                    PluginInstaller.StartupNotice = "官方插件「" + pluginName + "」已安装，无需重复安装";
                }
                else if (staged)
                {
                    PluginInstaller.StartupNotice = "官方插件「" + pluginName + "」已安装，重启后生效";
                }
                else
                {
                    PluginInstaller.StartupNotice = "官方插件「" + pluginName + "」已安装并启用";
                }
            }

            try
            {
                var form = new MainForm();
                int tForm = Environment.TickCount;
                Log.Info("启动耗时：网络设置 " + (tNet - tBoot) + "ms / 自检 " + (tTest - tNet)
                         + "ms / 主窗体构造 " + (tForm - tTest) + "ms（合计 " + (tForm - tBoot) + "ms）");
                // 首次启动延迟弹出新手引导（内部判断 onboarding.json，已完成则直接返回）
                OnboardingGuide.MaybeStart(form);
                Application.Run(form);
            }
            catch (Exception ex)
            {
                Log.Error("主窗体崩溃", ex);
                MessageBox.Show("启动失败：" + ex.Message + "\n\n日志：" + Log.Dir,
                    "MVPlayer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            Log.Info("======== 退出 ========");
        }

        // ------------------------------------------------------------ 兼容性

        /// <summary>
        /// 换到别的电脑上前先自检：缺 .NET 4.8 / WPF 程序集时给出人能看懂的中文提示，
        /// 而不是弹一个英文异常框或者干脆黑屏。
        /// </summary>
        private static bool SelfTest()
        {
            // 1) WPF 程序集（播放内核依赖 MediaPlayer）。
            //    注意不能 Assembly.Load("PresentationCore")：它不在 GAC 里，按简单名加载必然失败，
            //    要用带全名的 Type.GetType 才会走正常的程序集解析。
            bool hasWpf = true;
            try
            {
                var t = Type.GetType("System.Windows.Media.MediaPlayer, PresentationCore, " +
                                     "Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35", false);
                if (t == null) hasWpf = false;
            }
            catch { hasWpf = false; }
            Log.Info("WPF 播放内核：" + (hasWpf ? "可用" : "缺失（将无法播放音频）"));

            // 2) 数据目录可写
            bool canWrite = true;
            try
            {
                string probe = System.IO.Path.Combine(Log.Dir, ".write-test");
                System.IO.File.WriteAllText(probe, "1");
                System.IO.File.Delete(probe);
            }
            catch { canWrite = false; }
            Log.Info("数据目录可写：" + (canWrite ? "是" : "否") + "  " + Log.Dir);

            if (!canWrite)
            {
                MessageBox.Show("无法写入数据目录：\n" + Log.Dir +
                                "\n\n请检查磁盘空间或杀毒软件权限。", "MVPlayer",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (!hasWpf)
            {
                var r = MessageBox.Show(
                    "这台电脑缺少 .NET Framework 4.8 的 WPF 组件（PresentationCore.dll），\n" +
                    "界面和歌单能看，但**无法播放音频**。\n\n" +
                    "解决办法：安装 .NET Framework 4.8 运行库后重开本程序。\n\n" +
                    "仍然继续启动吗？", "MVPlayer",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes) return false;
            }
            return true;
        }

        // .NET Framework 默认走系统 Schannel 策略，部分新 CDN（酷狗图床 / 抖音开放平台）
        // 只开 TLS1.2+，不显式指定就会「未能创建 SSL/TLS 安全通道」。
        private static void SetupNetwork()
        {
            try
            {
                const int Tls13 = 12288;
                ServicePointManager.SecurityProtocol =
                    SecurityProtocolType.Tls12 | (SecurityProtocolType)Tls13;
            }
            catch
            {
                try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }
                catch { }
            }
            try
            {
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.DefaultConnectionLimit = 48;
                ServicePointManager.UseNagleAlgorithm = false;
            }
            catch { }
            Log.Info("网络安全协议：" + ServicePointManager.SecurityProtocol);
        }
    }
}
