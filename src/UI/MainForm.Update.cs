// MainForm.Update.cs - 关于页“检查更新”：GitHub Release 检测、下载进度、确认后退出并自动替换重启。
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

        private async void UpdateCheckClicked()
        {
            if (_updState == 1 || _updState == 4) return;

            // 有新版时，按钮承担“下载并安装”
            if (_updState == 3)
            {
                await DownloadAndInstallAsync();
                return;
            }

            _updState = 1;
            _updError = "";
            Invalidate();

            try
            {
                ReleaseInfo info = await Task.Run(delegate { return UpdateService.CheckLatestAsync(); });

                if (info == null)
                {
                    // 404 / 尚无 Release：当前包即最新测试版，不把错误码展示给用户。
                    _updState = 2;
                    _updError = "";
                    Toast("当前已是最新版本 v" + AppInfo.Version + "（正式更新包尚未发布）");
                }
                else if (UpdateService.Compare(info.Version, AppInfo.Version) > 0)
                {
                    _updState = 3;
                    _updVersion = info.Version;
                    _updNotes = info.Notes ?? "";
                    _updAssetUrl = info.AssetUrl ?? "";
                    _updAssetName = info.AssetName ?? "";
                    Toast("发现新版本 v" + info.Version + "，点“立即更新”下载");
                }
                else
                {
                    _updState = 2;
                    Toast("当前已是最新版本 v" + AppInfo.Version);
                }
            }
            catch (Exception ex)
            {
                _updState = 5;
                _updError = ex.Message;
                Log.Warn("[update] 检查失败：" + ex.Message);
                Toast("检查更新失败：" + ex.Message);
            }

            Invalidate();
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
                    return UpdateService.PrepareInstallAsync(_updAssetUrl, _updAssetName, progress);
                });
            }
            catch (Exception ex)
            {
                _updState = 5;
                _updError = ex.Message;
                Log.Warn("[update] 下载/解压失败：" + ex.Message);
                MessageBox.Show(this,
                    "下载或解压失败：\n" + ex.Message + "\n\n可稍后重试，或到 GitHub Release 手动下载。",
                    "更新失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
                Invalidate();
                return;
            }

            // 脚本会等待本进程退出后再复制
            Close();
        }
    }
}
