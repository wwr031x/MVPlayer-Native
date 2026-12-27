using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MVPlayerNative.Core;
using MVPlayerNative.Platforms;

namespace MVPlayerNative.UI
{
    /// <summary>登录：扫码（网易云）+ 粘贴 Cookie（四平台通用）。</summary>
    internal sealed partial class MainForm
    {
        public string QrSrc = null;
        public string QrKey = null;
        public string QrStatus = "";
        private bool[,] _qrModules;
        // 平台直接给的二维码图片（QQ 音乐那种内容 key 只在服务端的）
        private Image _qrImage;
        private void SetQrImage(Image img)
        {
            if (_qrImage != null && !ReferenceEquals(_qrImage, img))
            {
                try { _qrImage.Dispose(); } catch { }
            }
            _qrImage = img;
        }
        private CancellationTokenSource _qrCts;
        // 汽水过期自动刷新次数：必须跨“轮询循环重启”保留。旧实现用 PollQrAsync 的局部变量，
        // 每次过期都 CancelQr+StartQrLoginAsync 重开循环，计数归零，导致无限刷新死循环。
        private int _qrAutoRefresh;
        // 本轮二维码是否已被手机扫到（Scanned）。扫到之后若轮询因 2156/403 抖动回到 Waiting，
        // 不能把文案打回“等待扫码”，否则用户以为要重新扫；应提示正在同步确认结果。
        private bool _qrScanned;
        // 专用浏览器自动抓 Cookie 的取消源（与扫码轮询分开，避免互相 Cancel）。
        private CancellationTokenSource _browserLoginCts;
        // 2046 短信验证输入框是否正在显示（防止轮询每圈重复弹）
        private bool _smsDialogOpen;

        /// <summary>主按钮：网易云走扫码，其它平台引导粘贴 Cookie。</summary>
        private async void StartLogin(string src)
        {
            // 四个平台都能应用内扫码了，统一走二维码流程；只有平台没实现扫码能力时才退浏览器。
            var prov = Agg.Get(src) as IQrLoginProvider;
            bool canQr = prov != null &&
                         (prov is IQrPngProvider || prov.GetType() != null);
            if (canQr)
            {
                await StartQrLoginAsync(src);
                return;
            }
            OpenLoginPage(src);
        }

        private void OpenLoginPage(string src)
        {
            if (src == Src.Qishui)
            {
                OpenQishuiBrowserLogin();
                return;
            }

            string url = LoginUrl(src);
            // 优先用专用 Edge + CDP 自动抓取登录态，用户无需复制 Cookie；
            // 找不到 Edge 时才退回系统浏览器 + 手动粘贴。
            if (Core.EdgeCdpLogin.FindEdge() != null)
            {
                StartBrowserAutoLogin(src);
                return;
            }
            try
            {
                System.Diagnostics.Process.Start(url);
                // 先掐掉别的平台的二维码轮询：它会每 2~3 秒回写 QrStatus，
                // 把这里设的提示覆盖成"等待扫码…"，看着就像点了没反应
                CancelQr();
                // 卡片上给一个明确状态，别再"点了没反应"
                QrSrc = src;
                _qrModules = null;
                QrStatus = "已在浏览器打开登录页";
                Toast("请在浏览器里登录，回来后点「粘贴 Cookie 登录」");
            }
            catch (Exception ex)
            {
                Log.Warn("打开登录页失败：" + ex.Message);
                Toast("打不开浏览器，请手动登录后粘贴 Cookie");
            }
        }

        private static string LoginUrl(string src)
        {
            if (src == Src.QQ) return "https://y.qq.com/";
            if (src == Src.Kugou) return "https://www.kugou.com/";
            if (src == Src.Qishui) return "https://www.qishui.com/";
            return "https://music.163.com/";
        }

        /// <summary>
        /// 汽水没有普通网页登录入口，但 passport 官方扫码页可在真实浏览器里运行。
        /// 先向插件取本次二维码对应的 sdk-next 页面，再交给专用 Edge/CDP；
        /// 页面自身完成轮询和跳转，避免纯 HTTP 确认阶段被风控挡住。
        /// </summary>
        private async void OpenQishuiBrowserLogin()
        {
            CancelQr();
            QrSrc = Src.Qishui;
            _qrModules = null;
            SetQrImage(null);
            QrStatus = "正在生成汽水官方扫码页…";
            SafeInvoke(delegate { Invalidate(); });

            string url = null;
            try
            {
                var webProv = Agg.Get(Src.Qishui) as IQrWebLoginUrlProvider;
                if (webProv != null)
                    url = await webProv.CreateWebLoginUrlAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn("[qs] 生成浏览器扫码页失败：" + ex.Message);
            }

            if (string.IsNullOrEmpty(url))
                url = LoginUrl(Src.Qishui);

            if (Core.EdgeCdpLogin.FindEdge() != null)
            {
                // 官方 passport 页自己处理 SSO 跳转；不要让旧的 www.qishui.com 导航打断扫码。
                StartBrowserAutoLogin(Src.Qishui, url, false);
                return;
            }

            try
            {
                System.Diagnostics.Process.Start(url);
                QrStatus = "已在浏览器打开官方扫码页，登录后点「粘贴 Cookie」";
                Toast("请在浏览器里完成抖音扫码，回来后点「粘贴 Cookie」");
            }
            catch (Exception ex)
            {
                Log.Warn("打开汽水扫码页失败：" + ex.Message);
                QrStatus = "打不开浏览器，请改用粘贴 Cookie";
            }
        }

        /// <summary>启动专用 Edge 登录窗，后台经 CDP 抓到关键 Cookie 后自动登录。</summary>
        private async void StartBrowserAutoLogin(string src, string startUrl = null, bool autoSsoNavigation = true)
        {
            // 先停掉扫码轮询和上一次浏览器登录（CancelQr 会取消 _browserLoginCts），再建新的。
            CancelQr();
            var cts = new CancellationTokenSource();
            _browserLoginCts = cts;
            CancellationToken ct = cts.Token;

            QrSrc = src;
            _qrModules = null;
            SetQrImage(null);
            QrStatus = "正在打开登录浏览器…";
            SafeInvoke(delegate { Invalidate(); });

            string srcCap = src;
            string cookie = null;
            // Qishui needs the extra SSO redirect (Douyin -> qishui.com), give it more time.
            int loginTimeout = src == Src.Qishui ? 240000 : 180000;
            try
            {
                cookie = await Core.EdgeCdpLogin.WaitForCookieAsync(src, 9222, loginTimeout, ct,
                    delegate(string status)
                    {
                        SafeInvoke(delegate
                        {
                            QrStatus = status;
                            Invalidate();
                        });
                    }, startUrl, autoSsoNavigation);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.Warn("browser auto login error: " + ex.Message);
            }

            if (ct.IsCancellationRequested) return;

            if (!string.IsNullOrEmpty(cookie))
            {
                QrStatus = "已识别登录态，正在同步…";
                SafeInvoke(delegate { Invalidate(); });
                await LoginWithCookie(srcCap, cookie);
                return;
            }

            SafeInvoke(delegate
            {
                QrStatus = "未自动识别到登录态，可重试或点「粘贴 Cookie」";
                Invalidate();
            });
        }

        public async Task StartQrLoginAsync(string src, bool isAutoRefresh = false)
        {
            // 用户主动点「显示二维码」/重新登录：重置过期自动刷新计数。
            // 过期后的内部自动刷新传 isAutoRefresh=true，保留计数，避免每次重开循环都归零。
            if (!isAutoRefresh)
            {
                _qrAutoRefresh = 0;
            }
            _qrScanned = false;
            // 再点一次收起。PNG 码（QQ/汽水）展开时 _qrModules 为 null，旧判断会漏，
            // 导致再点卡片不是收起而是重新取一张新码。
            if (QrSrc == src && (_qrModules != null || _qrImage != null))
            {
                CancelQr();
                return;
            }
            CancelQr();

            QrSrc = src;
            QrStatus = "正在生成二维码…";
            _qrModules = null;
            SetQrImage(null);
            var cts = new CancellationTokenSource();
            _qrCts = cts;

            // 只要平台实现了 IQrLoginProvider 就支持扫码 —— 宿主不认识任何具体平台类，
            // 这样平台才能真的搬到插件 dll 里。
            var prov = Agg.Get(src) as IQrLoginProvider;
            if (prov == null)
            {
                Toast("该平台不支持扫码");
                QrSrc = null;
                return;
            }

            // 汽水走抖音账号，提示里写「抖音」比写「汽水」管用（服务端 copywriting 也是这么要求的）
            string label = Theme.SourceLabel(src);
            if (src == Src.Qishui) label = "抖音";

            // 有的平台（QQ 音乐）出的是二维码图片，内容 key 只在服务端，客户端没法自己重画。
            // 这类平台实现 IQrPngProvider，宿主直接贴它给的 PNG。
            var pngProv = Agg.Get(src) as IQrPngProvider;
            if (pngProv != null)
            {
                try
                {
                    byte[] png = await pngProv.CreateQrPngAsync(cts.Token).ConfigureAwait(false);
                    if (cts.IsCancellationRequested) return;
                    if (png != null && png.Length > 0)
                    {
                        Image img = null;
                        try
                        {
                            using (var ms = new System.IO.MemoryStream(png))
                            using (var tmp = Image.FromStream(ms))
                                img = new Bitmap(tmp);
                        }
                        catch (Exception ex2) { Log.Warn("二维码图片解析失败：" + ex2.Message); }
                        if (img != null)
                        {
                            SafeInvoke(delegate
                            {
                                SetQrImage(img);
                                QrStatus = "等待扫码";
                                Log.Info(label + " 二维码图片已生成 " + png.Length + " 字节");
                            });
                            PollQrAsync(prov, src, "", cts).ConfigureAwait(false);
                            return;
                        }
                    }
                    SafeInvoke(delegate { QrStatus = "二维码生成失败，改用下面的「粘贴 Cookie 登录」"; });
                    return;
                }
                catch (Exception ex3)
                {
                    Log.Warn("生成二维码图片失败：" + ex3.Message);
                    SafeInvoke(delegate { QrStatus = "生成失败：" + ex3.Message; });
                    return;
                }
            }

            try
            {
                string session = await prov.CreateQrAsync(cts.Token).ConfigureAwait(false);
                if (cts.IsCancellationRequested) return;
                if (string.IsNullOrEmpty(session))
                {
                    // 不要清 QrSrc：清掉之后卡片会退回「扫码登录」的初始外观，
                    // 用户看不到失败原因，只会觉得「点了没反应」。保留 QrSrc 才能把
                    // QrStatus 里的失败文案画在卡片中间。
                    QrStatus = "二维码生成失败，改用下面的「粘贴 Cookie 登录」";
                    return;
                }
                QrKey = session;
                // 汽水 PC 深链需要 os/computer_name；插件已带参数时不要重复追加。
                // 服务端 sdk-next 中间页自身参数完整，也不能乱加。
                if (src == Src.Qishui &&
                    session.IndexOf("uc_sdk", StringComparison.Ordinal) < 0 &&
                    session.IndexOf("os=", StringComparison.OrdinalIgnoreCase) < 0)
                    session += "&os=Windows&computer_name=" + Uri.EscapeDataString(Environment.MachineName);
                _qrModules = Qr.Encode(session);
                QrStatus = _qrModules == null ? "二维码生成失败" : "等待扫码";
                Log.Info(label + " 二维码已生成 size=" + (_qrModules == null ? 0 : _qrModules.GetLength(0)));
            }
            catch (Exception ex)
            {
                Log.Warn("生成二维码失败：" + ex.Message);
                QrStatus = "生成失败：" + ex.Message;
                return;
            }

            PollQrAsync(prov, src, QrKey, cts).ConfigureAwait(false);
        }

        private async Task PollQrAsync(IQrLoginProvider prov, string src, string session, CancellationTokenSource cts)
        {
            var ct = cts.Token;
            int idle = 0;
            // 进入 Scanned 的时刻：用于“手机已确认但服务端一直 2156/403”的超时兜底，
            // 避免无限显示“正在同步登录态”。
            DateTime scannedAt = DateTime.MinValue;
            // 汽水的码只有 5 分钟，过期自动换一张，别让用户盯着一个死码。
            // 自动刷新次数用字段 _qrAutoRefresh（跨循环保留），见下面 Expired 分支。
            string label = Theme.SourceLabel(src);
            while (!ct.IsCancellationRequested)
            {
                try { await Task.Delay(prov.PollIntervalMs, ct).ConfigureAwait(false); }
                catch { return; }
                if (ct.IsCancellationRequested) return;

                try
                {
                    if (idle < 3) Log.Info("[" + src + "] 轮询第 " + (idle + 1) + " 次 session=" + QrKey);
                    QrState st = await prov.PollQrAsync(session, ct).ConfigureAwait(false);
                    if (idle < 3) Log.Info("[" + src + "] 轮询结果 " + st);
                    if (ct.IsCancellationRequested) return;
                    // 扫码确认后服务端要求二次验证（抖音 2046 短信验证码）：弹一次验证码输入框，轮询暂停在 Scanned。
                    var smsProv = prov as IQrSmsVerifyProvider;
                    if (smsProv != null && smsProv.SmsVerifyRequired)
                    {
                        _qrScanned = true;
                        if (!_smsDialogOpen)
                        {
                            _smsDialogOpen = true;
                            string smsHint = smsProv.SmsVerifyHint ?? "";
                            SafeInvoke(delegate { QrStatus = string.IsNullOrEmpty(smsHint) ? "请输入短信验证码" : smsHint; });
                            SafeInvoke(delegate { ShowSmsVerifyDialog(src, smsProv, cts); });
                        }
                        continue;
                    }
                    if (st == QrState.Waiting)
                    {
                        idle++;
                        if (_qrScanned)
                        {
                            double sinceScan = scannedAt == DateTime.MinValue ? 0 : (DateTime.UtcNow - scannedAt).TotalSeconds;
                            if (sinceScan >= 50)
                            {
                                // 手机已扫但确认阶段持续被 2156/403 挡住（退避也无法恢复）。
                                // 停止轮询、保留二维码与“粘贴 Cookie”按钮，明确引导兜底，别再无限转圈。
                                Log.Warn("[" + src + "] 扫码确认后 " + (int)sinceScan + "s 仍无登录态，停止轮询并引导 Cookie");
                                StopQrPollingKeepCard("确认超时，建议改用 Cookie 登录");
                                return;
                            }
                            // 已扫到、手机可能正在确认；此时的 Waiting 多为服务端繁忙/限流
                            // （汽水 2156、QQ 403），保留“同步中”提示，不要回退成“等待扫码”。
                            SafeInvoke(delegate { QrStatus = "手机已确认，正在同步登录态…"; });
                        }
                        else
                        {
                            // 汽水的码只认抖音 App，扫不动是常事：等久了直接把可用的兜底办法摆出来
                            string waitTip = idle > 2 ? "等待扫码…" : ("用" + label + " App 扫码");
                            if (idle > 5 && src == Src.Qishui) waitTip = "扫不动？用浏览器登录后点「粘贴 Cookie」";
                            SafeInvoke(delegate { QrStatus = waitTip; });
                        }
                    }
                    else if (st == QrState.Scanned)
                    {
                        _qrScanned = true;
                        scannedAt = DateTime.UtcNow;
                        SafeInvoke(delegate { QrStatus = "已扫码，请在手机上确认"; });
                    }
                    else if (st == QrState.Success)
                    {
                        SafeInvoke(delegate
                        {
                            QrStatus = "登录成功";
                            AfterLogin(src);
                        });
                        return;
                    }
                    else if (st == QrState.Expired)
                    {
                        // 自动刷新次数用字段 _qrAutoRefresh（跨循环）。旧实现的局部计数在
                        // CancelQr+StartQrLoginAsync 重开循环后归零，导致无限刷新死循环。
                        if (src == Src.Qishui && _qrAutoRefresh < 2)
                        {
                            _qrAutoRefresh++;
                            int next = _qrAutoRefresh;
                            SafeInvoke(delegate { QrStatus = "二维码已过期，正在刷新（" + next + "/2）…"; });
                            SafeInvoke(delegate { CancelQr(); });
                            SafeInvoke(delegate { var _ = StartQrLoginAsync(src, true); });
                            return;
                        }
                        SafeInvoke(delegate { QrStatus = "二维码已过期，点按钮刷新"; });
                        return;
                    }
                    else if (st == QrState.Failed)
                    {
                        // 插件侧已判定终态（如 QQ 连续 8 次 403、汽水确认阶段持续 2156）。
                        // 保留二维码卡片和下方 Cookie 按钮，给明确可执行的兜底，而不是只说“重试”。
                        // 汽水的 2156 是抖音侧 IP 级限流（实测冷却 10 分钟以上），
                        // 文案要直接告诉用户"等一会儿再试"，而不是让人以为扫码方式错了。
                        string failMsg = src == Src.QQ
                            ? "QQ 风控拦截，请用 Cookie 登录"
                            : (src == Src.Qishui
                                ? "抖音限流中，等 2-5 分钟再显示二维码，或粘贴 Cookie"
                                : "登录失败，请用 Cookie 登录");
                        Log.Warn("[" + src + "] 扫码终态 Failed：" + failMsg);
                        StopQrPollingKeepCard(failMsg);
                        return;
                    }
                    else
                    {
                        SafeInvoke(delegate
                        {
                            QrStatus = src == Src.Qishui
                                ? "扫码没拿到会话，改用「粘贴 Cookie 登录」最稳"
                                : "扫码未完成，可改用「粘贴 Cookie 登录」或重试";
                        });
                        return;
                    }
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) return;
                    Log.Warn("扫码轮询异常：" + ex.Message);
                    idle++;
                    if (idle > 6) { SafeInvoke(delegate { QrStatus = "网络异常，点按钮重试"; }); return; }
                }
            }
        }

        /// <summary>抖音扫码确认后的 2046 二次验证：弹出短信验证码输入框（在 UI 线程调用）。</summary>
        private void ShowSmsVerifyDialog(string src, IQrSmsVerifyProvider sms, CancellationTokenSource cts)
        {
            try
            {
                if (cts == null || cts.IsCancellationRequested) { _smsDialogOpen = false; return; }
                using (var f = new Form())
                {
                    f.Text = "抖音二次验证";
                    f.FormBorderStyle = FormBorderStyle.FixedDialog;
                    f.StartPosition = FormStartPosition.CenterScreen;
                    f.ClientSize = new Size(392, 200);
                    f.MaximizeBox = false;
                    f.MinimizeBox = false;
                    f.TopMost = true;
                    var lab = new Label();
                    lab.AutoSize = false;
                    lab.Left = 16; lab.Top = 12; lab.Width = 360; lab.Height = 48;
                    lab.Text = (string.IsNullOrEmpty(sms.SmsVerifyHint) ? "抖音要求短信验证" : sms.SmsVerifyHint) + "\r\n请输入手机收到的 6 位短信验证码：";
                    var tb = new TextBox();
                    tb.Left = 16; tb.Top = 64; tb.Width = 360;
                    tb.MaxLength = 6;
                    tb.Font = new Font("Microsoft YaHei UI", 13f);
                    var btnOk = new Button();
                    btnOk.Text = "验证"; btnOk.Left = 256; btnOk.Top = 112; btnOk.Width = 120; btnOk.Height = 34;
                    var btnRe = new Button();
                    btnRe.Text = "重发验证码"; btnRe.Left = 16; btnRe.Top = 112; btnRe.Width = 110; btnRe.Height = 34;
                    var btnCancel = new Button();
                    btnCancel.Text = "取消"; btnCancel.Left = 136; btnCancel.Top = 112; btnCancel.Width = 110; btnCancel.Height = 34;
                    f.Controls.Add(lab); f.Controls.Add(tb); f.Controls.Add(btnOk); f.Controls.Add(btnRe); f.Controls.Add(btnCancel);
                    f.AcceptButton = btnOk;
                    f.CancelButton = btnCancel;

                    bool loggedIn = false;
                    btnOk.Click += async delegate
                    {
                        string code = (tb.Text ?? "").Trim();
                        if (code.Length < 4) { lab.Text = "请输入手机收到的短信验证码"; return; }
                        btnOk.Enabled = false; btnRe.Enabled = false; btnCancel.Enabled = false;
                        lab.Text = "正在验证验证码…";
                        try
                        {
                            QrState rs = await sms.SubmitSmsCodeAsync(code, cts.Token).ConfigureAwait(true);
                            if (rs == QrState.Success)
                            {
                                loggedIn = true;
                                f.DialogResult = DialogResult.OK;
                                f.Close();
                                return;
                            }
                            if (rs == QrState.Waiting || rs == QrState.Scanned)
                            {
                                // 验证码已通过，等最终确认；后面轮询继续
                                f.DialogResult = DialogResult.OK;
                                f.Close();
                                return;
                            }
                            lab.Text = "验证码不对或已过期，请重试";
                            btnOk.Enabled = true; btnRe.Enabled = true; btnCancel.Enabled = true;
                        }
                        catch (Exception ex)
                        {
                            lab.Text = "提交失败：" + ex.Message;
                            btnOk.Enabled = true; btnRe.Enabled = true; btnCancel.Enabled = true;
                        }
                    };
                    btnRe.Click += async delegate
                    {
                        btnRe.Enabled = false;
                        lab.Text = "正在重发验证码…";
                        try
                        {
                            bool ok = await sms.ResendSmsCodeAsync(cts.Token).ConfigureAwait(true);
                            lab.Text = ok ? ("验证码已重发：" + (sms.SmsVerifyHint ?? "")) : "重发失败，请稍后再试";
                        }
                        catch (Exception ex) { lab.Text = "重发失败：" + ex.Message; }
                        try { if (!f.IsDisposed) btnRe.Enabled = true; } catch { }
                    };
                    btnCancel.Click += delegate { f.DialogResult = DialogResult.Cancel; f.Close(); };

                    f.ShowDialog(this);
                    _smsDialogOpen = false;
                    if (loggedIn)
                    {
                        QrStatus = "登录成功";
                        AfterLogin(src);
                    }
                    else if (f.DialogResult == DialogResult.Cancel && !cts.IsCancellationRequested)
                    {
                        StopQrPollingKeepCard("已取消短信验证，点按钮重试");
                    }
                }
            }
            catch (Exception ex)
            {
                _smsDialogOpen = false;
                Log.Warn("[qs] 短信验证弹窗失败：" + ex.Message);
            }
        }

        /// <summary>停止扫码轮询，但保留二维码卡片与 Cookie 按钮（区别于 CancelQr 的清空）。</summary>
        private void StopQrPollingKeepCard(string status)
        {
            try { if (_qrCts != null) _qrCts.Cancel(); } catch { }
            SafeInvoke(delegate { QrStatus = status; });
        }

        private void CancelQr()
        {
            if (_qrCts != null)
            {
                try { _qrCts.Cancel(); } catch { }
                _qrCts = null;
            }
            if (_browserLoginCts != null)
            {
                try { _browserLoginCts.Cancel(); } catch { }
                _browserLoginCts = null;
            }
            QrKey = null;
            _qrModules = null;
            _qrScanned = false;
            SetQrImage(null);
            QrSrc = null;
            QrStatus = "";
        }

        /// <summary>登录成功后统一收尾：拉账号头像、刷新歌单。</summary>
        public async void AfterLogin(string src)
        {
            // 登录成功：撤销该平台“已主动退出”标记并落盘，之后才允许自动登录逻辑正常工作。
            if (St.IsLoggedOut(src))
            {
                St.ClearLoggedOut(src);
                St.Save();
            }
            // 调用方可能在线程池上（LoginWithCookie 里 await 用了 ConfigureAwait(false)），
            // 这里的 CancelQr / Toast / LoadHome 全是 UI 操作，必须先切回 UI 线程。
            if (InvokeRequired)
            {
                SafeInvoke(delegate { AfterLogin(src); });
                return;
            }
            try
            {
                var acc = St.GetAccount(src);
                if (!string.IsNullOrEmpty(acc.Avatar) && acc.AvatarImage == null)
                {
                    var bytes = await Net.General.GetBytesAsync(acc.Avatar);
                    if (bytes != null && bytes.Length > 0) acc.AvatarImage = BytesToImage(bytes);
                }
            }
            catch { }

            CancelQr();
            // 登录成功后清掉该平台的旧日推/歌单/主页快照缓存，强制重新向服务器拉取；
            // 否则重登同一账号时 key 不变，会命中登录前的旧缓存（20 分钟内不刷新）。
            HomeCache.InvalidateSource(src);
            Log.Info("[" + src + "] 登录成功，已清理主页缓存并刷新");
            Toast("《" + Theme.SourceLabel(src) + "》登录成功");
            LoadHome();

            // 顺带把其它平台的账号资料也刷一遍
            RefreshAllAccounts();
        }

        /// <summary>下载账号头像（AvatarImage 是内存缓存，重启就没了，所以每次刷新都要补）。</summary>
        public async void LoadAvatar(Account acc)
        {
            if (acc == null || acc.AvatarImage != null) return;
            if (string.IsNullOrEmpty(acc.Avatar)) return;
            try
            {
                var bytes = await Net.General.GetBytesAsync(acc.Avatar);
                if (bytes != null && bytes.Length > 0)
                {
                    acc.AvatarImage = BytesToImage(bytes);
                    if (acc.AvatarImage == null) Log.Warn("头像解码失败：" + acc.Avatar);
                }
                else Log.Warn("头像下载为空：" + acc.Avatar);
            }
            catch (Exception ex) { Log.Warn("头像下载出错：" + ex.Message); }
            Invalidate();
        }

        public async void RefreshAllAccounts()
        {
            // 先把所有已登录账号的头像补上（内存缓存不跨进程）
            foreach (var s0 in Src.Searchable)
            {
                var a0 = St.GetAccount(s0);
                if (a0 != null && a0.Logged) LoadAvatar(a0);
            }
            // 各平台账号资料并行刷新（原先串行 await，四个平台要等最慢的一个）；
            // 结果回到 UI 线程统一写 St，避免并发 Save 互相覆盖。
            var jobs = new List<Task<KeyValuePair<string, Account>>>();
            foreach (var src in Src.Searchable)
            {
                // 用户主动退出过的平台别再后台刷新账号资料，避免旧内存 Cookie 把账号“刷活”。
                if (St.IsLoggedOut(src)) continue;
                var plat = Agg.Get(src);
                if (plat == null) continue;
                var refr = plat as IAccountRefresher;
                if (refr == null) continue;
                string srcCap = src;
                jobs.Add(Task.Run(async delegate
                {
                    try
                    {
                        var acc = await refr.RefreshAccountAsync(CancellationToken.None).ConfigureAwait(false);
                        return new KeyValuePair<string, Account>(srcCap, acc);
                    }
                    catch { return new KeyValuePair<string, Account>(srcCap, null); }
                }));
            }

            KeyValuePair<string, Account>[] results;
            try { results = await Task.WhenAll(jobs); }
            catch { return; }

            bool changed = false;
            foreach (var kv in results)
            {
                var acc = kv.Value;
                if (St.IsLoggedOut(kv.Key)) continue;   // 刷新期间用户刚好点了退出：丢弃这次结果
                if (acc != null && acc.Logged)
                {
                    St.Accounts[kv.Key] = acc;
                    LoadAvatar(acc);
                    changed = true;
                }
            }
            if (changed) St.Save();
        }

        /// <summary>从剪贴板取 Cookie 登录。</summary>
        public async void PasteCookie(string src)
        {
            string text = null;
            try { text = Clipboard.GetText(); } catch { }
            if (string.IsNullOrWhiteSpace(text) || text.IndexOf('=') < 0)
            {
                Toast("剪贴板里没有 Cookie —— 先在浏览器登录，复制整条 Cookie 再点这里");
                return;
            }
            text = text.Trim();
            await LoginWithCookie(src, text);
        }

        /// <summary>用一条 Cookie 串登录指定平台（剪贴板登录和浏览器自动读取共用）。</summary>
        public async System.Threading.Tasks.Task<bool> LoginWithCookie(string src, string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            Toast("正在用 Cookie 登录《" + Theme.SourceLabel(src) + "》…");
            Log.Info("[" + src + "] 尝试 cookie 登录，长度 " + text.Length);

            // 备份登录前账号，供“Cookie 校验失败”回滚（LoginByCookieAsync 内部已 Save 过一次）。
            Account oldAcc = null;
            if (St.Accounts != null && St.Accounts.ContainsKey(src))
                oldAcc = St.Accounts[src].Clone();

            try
            {
                // 统一走 IQrLoginProvider —— 宿主不再逐个平台强转
                var prov = Agg.Get(src) as IQrLoginProvider;
                bool ok = prov != null && await prov.LoginByCookieAsync(text, CancellationToken.None).ConfigureAwait(false);

                if (ok)
                {
                    // 可选二次校验：插件实现 ICookieVerifier 时，用一次轻量请求确认 Cookie 真的有效，
                    // 避免“只看 uin/sessionid 字段存在就登录成功”的假成功。
                    var verifier = prov as ICookieVerifier;
                    if (verifier != null)
                    {
                        bool valid = false;
                        try
                        {
                            valid = await verifier.VerifyCookieAsync(text, CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception vex)
                        {
                            // 校验接口本身网络/解析异常时不武断判失效，放行并记录，避免误伤有效 Cookie。
                            Log.Warn("cookie 校验异常（放行）：" + vex.Message);
                            valid = true;
                        }

                        if (!valid)
                        {
                            // 回滚到登录前状态并重新保存。
                            if (oldAcc != null) St.Accounts[src] = oldAcc;
                            else St.Accounts.Remove(src);
                            St.Save();
                            Log.Info("[" + src + "] cookie 校验未通过，已回滚账号状态");
                            Toast("Cookie 已失效，请重新登录");
                            SetLoginFailedStatus(src, "Cookie 已失效，可重新扫码、浏览器登录或粘贴 Cookie");
                            return false;
                        }
                    }

                    AfterLogin(src);
                    return true;
                }
                Toast("Cookie 无效或已过期");
                SetLoginFailedStatus(src, "Cookie 无效或已过期，可重试或点「浏览器登录」");
                return false;
            }
            catch (Exception ex)
            {
                Log.Warn("cookie 登录异常：" + ex.Message);
                Toast("登录失败：" + ex.Message);
                SetLoginFailedStatus(src, "登录失败，可重试或点「浏览器登录」");
                return false;
            }
        }

        /// <summary>浏览器/粘贴登录失败时，把登录卡状态从“正在同步”复位为可操作，避免一直转圈。</summary>
        private void SetLoginFailedStatus(string src, string status)
        {
            try
            {
                SafeInvoke(delegate
                {
                    // 仅当登录卡正显示该平台时才改文案；后台自动读 Cookie 失败不应覆盖别的平台状态。
                    if (QrSrc == src)
                    {
                        QrStatus = status;
                        Invalidate();
                    }
                });
            }
            catch { }
        }

        // ---------------- 二维码绘制 ----------------

        public void PaintQr(Graphics g, Rectangle box, bool[,] m)
        {
            if (m == null) return;
            int n = m.GetLength(0);
            if (n == 0) return;

            Pen2.FillRound(g, box, 10, Color.White);

            // 模块必须落在整数像素上。cell 取浮点时每个模块的边界都压在半像素上，
            // 抗锯齿一糊就是灰边，手机扫不出来（37 模块的网易云码尤其明显）。
            const int pad = 4;
            int area = Math.Min(box.Width, box.Height) - pad * 2;
            if (area < n) return;
            int cell = area / n;
            int drawn = cell * n;
            int ox = box.X + (box.Width - drawn) / 2;
            int oy = box.Y + (box.Height - drawn) / 2;

            var oldSmooth = g.SmoothingMode;
            var oldPixel = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using (var b = new SolidBrush(Color.FromArgb(18, 22, 34)))
            {
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                        if (m[y, x])
                            g.FillRectangle(b, ox + x * cell, oy + y * cell, cell, cell);
            }
            g.SmoothingMode = oldSmooth;
            g.PixelOffsetMode = oldPixel;
        }
    }
}

