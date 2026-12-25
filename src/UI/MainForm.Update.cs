// MainForm.Update.cs - 更新检查与安装：
//   1) 关于页“检查更新”（手动）；
//   2) 每次启动后延迟自动检查 GitHub 新版本，发现更新时展示更新日志并支持应用内更新；
//   3) 关于页“更新日志 / 公告”入口。
// 下载/解压在后台线程；UI 状态只在 UI 线程更新。真正的文件替换由外部 cmd 脚本在进程退出后完成。
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    internal partial class MainForm
    {
        // 0=空闲 1=检查中 2=已是最新 3=有新版待下载 4=下载中 5=失败
        private int _updState;
        private string _updVersion = "";
        private string _updNotes = "";
        private string _updAssetUrl = "";
        private string _updAssetName = "";
        private long _updAssetSize;
        private string _updAssetDigest = "";
        private string _updHtmlUrl = "";
        private double _updProgress;
        private string _updError = "";

        private string UpdateButtonLabel()
        {
            switch (_updState)
            {
                case 1: return "正在检查…";
                case 2: return "已是最新";
                case 3: return "立即更新 v" + _updVersion;
                case 4: return "下载中 " + (int)(_updProgress * 100) + "%";
                case 5: return "重试更新";
                default: return "检查更新";
            }
        }

        private string UpdateStatusLine()
        {
            switch (_updState)
            {
                case 1: return "正在检查 GitHub 新版本…";
                case 2: return "已检查更新 · 当前版本 v" + AppInfo.Version + " 已是最新";
                case 3: return "发现新版本 v" + _updVersion + " · 可在应用内直接下载更新";
                case 4: return "正在下载更新 " + (int)(_updProgress * 100) + "%…";
                case 5:
                    return "上次检查失败" + (string.IsNullOrEmpty(_updError) ? "" : "：" + _updError);
                default:
                    if (!string.IsNullOrEmpty(_updError))
                        return "启动自动检查未完成，可点击「检查更新」重试";
                    return "启动时会自动检查 GitHub 新版本";
            }
        }

        private async void UpdateCheckClicked()
        {
            if (_updState == 1 || _updState == 4) return;

            // 有新版时，按钮承担“下载并安装”
            if (_updState == 3)
            {
                await DownloadAndInstallAsync();
                return;
            }

            await CheckForUpdatesAsync(false);
        }

        /// <summary>
        /// 检查 GitHub 最新 Release。
        /// automatic=true 为启动自动检查：失败不弹错、不打扰用户，只在日志里记录；
        /// 发现新版本时弹出「更新日志 / 公告」窗口展示说明并允许立即更新。
        /// </summary>
        private async Task CheckForUpdatesAsync(bool automatic)
        {
            if (_updState == 1 || _updState == 4) return;

            _updState = 1;
            _updError = "";
            Invalidate();

            bool foundNew = false;
            try
            {
                int timeoutSec = automatic ? 12 : 20;
                ReleaseInfo info = await Task.Run(delegate { return UpdateService.CheckLatestAsync(timeoutSec); });
                if (IsDisposed) return;

                if (info == null)
                {
                    // 404 / 尚无 Release：当前包即最新测试版，不把错误码展示给用户。
                    _updState = 2;
                    _updError = "";
                    Log.Info("[update] " + (automatic ? "启动自动检查" : "手动检查")
                             + "：远端暂无 Release，当前 v" + AppInfo.Version);
                    if (!automatic) Toast("当前已是最新版本 v" + AppInfo.Version + "（正式更新包尚未发布）");
                }
                else if (UpdateService.Compare(info.Version, AppInfo.Version) > 0)
                {
                    _updState = 3;
                    _updVersion = info.Version;
                    _updNotes = info.Notes ?? "";
                    _updAssetUrl = info.AssetUrl ?? "";
                    _updAssetName = info.AssetName ?? "";
                    _updAssetSize = info.AssetSize;
                    _updAssetDigest = info.AssetDigest ?? "";
                    _updHtmlUrl = info.HtmlUrl ?? "";
                    foundNew = true;
                    Log.Info("[update] " + (automatic ? "启动自动检查" : "手动检查")
                             + "：发现新版本 v" + info.Version + "（当前 v" + AppInfo.Version + "）");
                    if (!automatic) Toast("发现新版本 v" + info.Version + "，点“立即更新”下载");
                }
                else
                {
                    _updState = 2;
                    _updError = "";
                    Log.Info("[update] " + (automatic ? "启动自动检查" : "手动检查")
                             + "：已是最新（当前 v" + AppInfo.Version + "，远端 v" + info.Version + "）");
                    if (!automatic) Toast("当前已是最新版本 v" + AppInfo.Version);
                }
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                if (automatic)
                {
                    // 启动自动检查失败时保持静默：不打断启动/播放，关于页可手动重试。
                    _updState = 0;
                    _updError = ex.Message;
                    Log.Warn("[update] 启动自动检查失败（已忽略）：" + ex.Message);
                }
                else
                {
                    _updState = 5;
                    _updError = ex.Message;
                    Log.Warn("[update] 检查失败：" + ex.Message);
                    Toast("检查更新失败：" + ex.Message);
                }
            }

            if (!IsDisposed) Invalidate();

            if (automatic && foundNew && !IsDisposed && _updState == 3)
            {
                UpdateLogAction act = UpdateLogForm.OpenDialog(this, _updVersion, UpdateStatusLine(),
                    _updVersion, _updNotes);
                if (act == UpdateLogAction.Install && !IsDisposed && _updState == 3)
                    await DownloadAndInstallAsync();
            }
        }

        /// <summary>每次启动自动检查一次：避开启动动画与新手引导，发现更新再弹更新日志。</summary>
        private async void RunStartupUpdateCheck()
        {
            try
            {
                // 给启动动画/首帧与首页加载留出时间，避免抢启动阶段的 CPU 与网络。
                await Task.Delay(2800);
                // 首次启动会弹新手引导；等引导完成后再检查，避免两个模态框叠在一起。
                while (!IsDisposed && !Disposing && !OnboardingGuide.IsDone())
                    await Task.Delay(1200);
                if (IsDisposed || Disposing) return;
                if (_updState == 1 || _updState == 3 || _updState == 4) return; // 用户已经手动检查/正在下载

                Log.Info("[update] 启动自动检查更新开始（当前 v" + AppInfo.Version + "）");
                await CheckForUpdatesAsync(true);
            }
            catch (Exception ex)
            {
                Log.Warn("[update] 启动自动检查调度异常（已忽略）：" + ex.Message);
            }
        }

        /// <summary>关于页「更新日志 / 公告」按钮：查看公告、版本历史与远程 Release 说明。</summary>
        private async void OpenUpdateLogClicked()
        {
            string pending = _updState == 3 ? _updVersion : "";
            string preVer = !string.IsNullOrEmpty(_updVersion) ? _updVersion : "";
            string preNotes = _updNotes ?? "";

            UpdateLogAction act = UpdateLogForm.OpenDialog(this, pending, UpdateStatusLine(), preVer, preNotes);
            if (IsDisposed) return;
            if (act == UpdateLogAction.Install)
            {
                if (_updState == 3) await DownloadAndInstallAsync();
                else UpdateCheckClicked();
            }
            else if (act == UpdateLogAction.Check)
            {
                UpdateCheckClicked();
            }
        }

        private async Task DownloadAndInstallAsync()
        {
            if (string.IsNullOrEmpty(_updAssetUrl))
            {
                // 没有 zip 资产：打开 Release 网页让用户手动下载
                try
                {
                    Process.Start("https://github.com/" + UpdateService.Owner + "/" + UpdateService.Repo + "/releases/latest");
                }
                catch { }
                Toast("该版本没有安装包，请在浏览器中手动下载");
                return;
            }

            _updState = 4;
            _updProgress = 0;
            _updError = "";
            Invalidate();

            ApplyPlan plan = null;
            try
            {
                var progress = new Progress<double>(delegate(double p)
                {
                    _updProgress = p;
                    Invalidate();
                });

                plan = await Task.Run(delegate
                {
                    return UpdateService.PrepareInstallAsync(_updAssetUrl, _updAssetName,
                        _updAssetSize, _updAssetDigest, progress);
                });
            }
            catch (Exception ex)
            {
                _updState = 5;
                _updError = ex.Message;
                Log.Warn("[update] 下载/解压失败：" + ex.Message);
                DialogResult open = MessageBox.Show(this,
                    "下载或解压失败：\n" + ex.Message + "\n\n是否打开 GitHub Release 页面手动下载？",
                    "更新失败", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (open == DialogResult.Yes)
                {
                    try
                    {
                        string page = !string.IsNullOrEmpty(_updHtmlUrl)
                            ? _updHtmlUrl
                            : "https://github.com/" + UpdateService.Owner + "/" + UpdateService.Repo + "/releases/latest";
                        Process.Start(page);
                    }
                    catch { }
                }
                Invalidate();
                return;
            }

            string notes = "";
            if (!string.IsNullOrEmpty(_updNotes))
            {
                notes = _updNotes;
                if (notes.Length > 600) notes = notes.Substring(0, 600) + "…";
            }

            string confirm = "新版本 v" + _updVersion + " 已下载完成。\n\n"
                + (string.IsNullOrEmpty(notes) ? "" : notes + "\n\n")
                + "点“确定”后将关闭 MVPlayer，自动替换程序文件并重启；\n"
                + "点“取消”则暂不更新（安装包已下载到临时目录）。";

            DialogResult dr = MessageBox.Show(this, confirm, "确认更新",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
            if (dr != DialogResult.OK)
            {
                _updState = 3;
                Invalidate();
                return;
            }

            try
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c \"" + plan.BatPath + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                Log.Warn("[update] 启动替换脚本失败：" + ex.Message);
                MessageBox.Show(this,
                    "无法启动更新脚本：" + ex.Message + "\n请手动解压下载包覆盖安装目录。",
                    "更新失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _updState = 5;
                _updError = "无法启动更新脚本";
                Invalidate();
                return;
            }

            // 脚本会等待本进程退出后再复制
            Close();
        }
    }
}