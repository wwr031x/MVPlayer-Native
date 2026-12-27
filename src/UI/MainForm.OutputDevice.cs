// MainForm.OutputDevice.cs - output-device display / switching / Bluetooth
// connection popup, plus automatic fallback to the default speaker when a
// Bluetooth output disconnects. All enumeration runs on a background thread
// and only winmm is used (see AudioDevices), so the UI thread never blocks.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MVPlayerNative.Core;
using MVPlayerNative.Player;

namespace MVPlayerNative.UI
{
    internal partial class MainForm
    {
        private System.Windows.Forms.Timer _btDevTimer;
        private bool _btBaselineReady;
        private readonly HashSet<string> _btKnown = new HashSet<string>();
        private readonly HashSet<string> _btPrompted = new HashSet<string>();

        // 设备轮询单飞 + 防抖：任何时刻最多一个后台 winmm 枚举，避免蓝牙热插拔时堆积阻塞。
        private int _devPollBusy;
        private int _devPollPending;
        private int _btLastFallbackTick;
        private const int BtFallbackCooldownMs = 5000;

        // 手机风格顶部连接横幅（非模态、自动消失）+ 系统设备变化即时触发
        private Form _btBanner;
        private System.Windows.Forms.Timer _btBannerTimer;
        private System.Windows.Forms.Timer _btDeviceChangeTimer;

        // 蓝牙断开防抖：设备名连续 N 次轮询都枚举不到，才判定断开并提示，
        // 避免蓝牙链路瞬时抖动 / 枚举延迟造成误判。
        private readonly Dictionary<string, int> _btGoneCount = new Dictionary<string, int>();
        private const int BtDisconnectConfirmPolls = 2;

        private List<AudioOutDevice> _devCache;
        private int _devCacheTick;
        private int _outputSwitchSeq;
        private bool _outputSwitchRunning;
        private bool _outputSwitchQueued;
        private int _outputSwitchQueuedId;
        private string _outputSwitchQueuedName;
        private bool _outputSwitchQueuedSilent;

        private void InitOutputDeviceWatcher()
        {
            if (_btDevTimer != null) return;
            _btDevTimer = new System.Windows.Forms.Timer();
            // 首次快速建立设备基线，之后降为 8 秒兜底轮询；热插拔主要靠 WM_DEVICECHANGE 即时触发。
            _btDevTimer.Interval = 2500;
            _btDevTimer.Tick += BtDevTimerTick;
            _btDevTimer.Start();
        }

        private void BtDevTimerTick(object sender, EventArgs e)
        {
            // 横幅是非模态的，不能再用 _btPromptOpen 阻塞轮询（否则横幅显示期间检测不到断开）。
            QueueDevicePoll();
        }

        /// <summary>单飞后台枚举：已有任务在跑时只标记补一轮，绝不并发堆积。</summary>
        private void QueueDevicePoll()
        {
            if (System.Threading.Interlocked.Exchange(ref _devPollBusy, 1) != 0)
            {
                System.Threading.Interlocked.Exchange(ref _devPollPending, 1);
                return;
            }
            System.Threading.ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                List<AudioOutDevice> devs = null;
                try { devs = AudioDevices.Enumerate(); }
                catch { devs = new List<AudioOutDevice>(); }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        System.Threading.Interlocked.Exchange(ref _devPollBusy, 0);
                        try { OnDevicesPolled(devs); }
                        catch (Exception ex)
                        {
                            try { Log.Warn("[audio] 设备轮询处理异常：" + ex.Message); } catch { }
                        }
                        if (System.Threading.Interlocked.Exchange(ref _devPollPending, 0) != 0)
                            ScheduleDeviceChangePoll(600);
                    });
                }
                catch
                {
                    System.Threading.Interlocked.Exchange(ref _devPollBusy, 0);
                }
            });
        }

        /// <summary>蓝牙设备常常同时暴露 Hands-Free AG 与 Stereo 两个端点；归并成同一组，只提示一次。</summary>
        private static string BtGroupKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string s = name.ToLowerInvariant();
            s = s.Replace("hands-free ag audio", "")
                 .Replace("hands-free ag", "")
                 .Replace("handsfree ag", "")
                 .Replace("hands-free", "")
                 .Replace("handsfree", "")
                 .Replace("a2dp", "")
                 .Replace("stereo", "")
                 .Replace("蓝牙", "")
                 .Replace("耳机", "");
            s = s.Trim('(', ')', '（', '）', ' ', '-', '_', '·');
            return s;
        }

        private static string PickBluetoothDisplay(List<string> names)
        {
            if (names == null || names.Count == 0) return "";
            for (int i = 0; i < names.Count; i++)
            {
                string lo = names[i].ToLowerInvariant();
                if (lo.IndexOf("hands-free") < 0 && lo.IndexOf("handsfree") < 0) return names[i];
            }
            return names[0];
        }

        private void OnDevicesPolled(List<AudioOutDevice> devs)
        {
            if (devs == null) devs = new List<AudioOutDevice>();
            _devCache = devs;
            _devCacheTick = Environment.TickCount;
            if (_btDevTimer != null && _btBaselineReady && _btDevTimer.Interval != 8000)
                _btDevTimer.Interval = 8000;

            var nowBt = new HashSet<string>();
            var nowBtDevices = new List<AudioOutDevice>();
            foreach (var d in devs)
            {
                if (d.IsVirtual || !d.IsBluetooth) continue;
                nowBt.Add(d.Name);
                nowBtDevices.Add(d);
            }

            // 首次轮询只建基线：启动时已连接的设备不弹。
            if (!_btBaselineReady)
            {
                _btBaselineReady = true;
                foreach (var n in nowBt) _btKnown.Add(n);
                return;
            }

            // 找出真正新接入的蓝牙设备（按端点归组：同一耳机的第二个端点不重复提示）。
            var knownGroups = new HashSet<string>();
            foreach (var n in _btKnown) knownGroups.Add(BtGroupKey(n));
            var newNames = new List<string>();
            var newGroups = new HashSet<string>();
            AudioOutDevice promptDev = null;
            var freshNames = new List<string>();
            bool secondEndpointArrived = false;
            bool followDefault = (St == null || St.OutputDeviceId == AudioDevices.DefaultId)
                && Engine != null && Engine.IsWaveOut
                && Engine.State != PlayState.Idle
                && !string.IsNullOrEmpty(Engine.CurrentUrl);
            foreach (var d in nowBtDevices)
            {
                if (_btKnown.Contains(d.Name)) continue;
                if (_btPrompted.Contains(d.Name))
                {
                    // 同一耳机之前提示过的端点重新出现（例如通话结束 Stereo 回来）：不重复弹横幅，
                    // 但视作端点就绪，让「跟随系统默认」偏好可以再对齐一次输出设备。
                    secondEndpointArrived = true;
                    continue;
                }
                string gk = BtGroupKey(d.Name);
                if (knownGroups.Contains(gk) || newGroups.Contains(gk))
                {
                    // 同组另一个端点晚一步出现：静默登记，不再弹第二次横幅；
                    // 但若系统默认输出正随 Stereo 端点就绪而改变，需要再跟随一次。
                    secondEndpointArrived = true;
                    _btKnown.Add(d.Name);
                    _btPrompted.Add(d.Name);
                    _btGoneCount.Remove(d.Name);
                    continue;
                }
                newGroups.Add(gk);
                newNames.Add(d.Name);
                freshNames.Add(d.Name);
                promptDev = d;
            }

            if (newNames.Count > 0)
            {
                foreach (var n in newNames)
                {
                    _btKnown.Add(n);
                    _btPrompted.Add(n);
                    _btGoneCount.Remove(n);
                }
                string display = PickBluetoothDisplay(freshNames);
                if (promptDev == null) promptDev = nowBtDevices[0];
                // 横幅上的「切换」要指向实际显示的那个端点（通常是 Stereo），而不是先枚举到的 Hands-Free AG。
                if (!string.IsNullOrEmpty(display) && promptDev.Name != display)
                {
                    for (int i = 0; i < nowBtDevices.Count; i++)
                        if (nowBtDevices[i].Name == display) { promptDev = nowBtDevices[i]; break; }
                }
                // 横幅显示挑选后的友好名称（优先 Stereo 端点，不显示 Hands-Free AG 尾巴）。
                var shown = new AudioOutDevice
                {
                    Id = promptDev.Id,
                    Name = display,
                    IsBluetooth = true,
                    IsVirtual = false
                };
                bool autoFollow = followDefault;
                try { Log.Info("[audio] 蓝牙设备已连接：" + display + (autoFollow ? "（跟随系统默认切换）" : "")); } catch { }
                PromptBluetoothDevice(shown, autoFollow);

                // 偏好是系统默认输出时，主动跟随系统把当前流轻量切到新蓝牙设备（保留解码缓冲，不整曲重开）。
                if (autoFollow)
                    ApplyOutputDevice(AudioDevices.DefaultId, AudioDevices.DefaultName, true);
            }
            else if (secondEndpointArrived && followDefault)
            {
                // 第一条端点出现时系统默认可能还停在旧扬声器；Stereo 端点就绪后再跟随一次。
                try { Log.Info("[audio] 蓝牙第二端点就绪，再次跟随系统默认切换"); } catch { }
                ApplyOutputDevice(AudioDevices.DefaultId, AudioDevices.DefaultName, true);
            }

            // 断开检测（基于“设备从枚举中消失”）。
            CheckBluetoothGone(nowBt);

            // 仍在线的设备清掉断开计数并加入已知集合。
            foreach (var n in nowBt)
            {
                _btGoneCount.Remove(n);
                _btKnown.Add(n);
            }
        }

        /// <summary>
        /// 蓝牙设备连续多次枚举不到（已断开）时，合并同组端点，只弹一次横幅并轻量切回系统默认扬声器。
        /// </summary>
        private void CheckBluetoothGone(HashSet<string> nowBt)
        {
            var confirmed = new List<string>();
            var groupStillAlive = new List<string>();
            var nowGroups = new HashSet<string>();
            foreach (var n in nowBt) nowGroups.Add(BtGroupKey(n));
            bool pending = false;
            foreach (var n in _btKnown)
            {
                if (nowBt.Contains(n)) continue;
                // 同一耳机的另一个端点还在（例如通话时 Stereo 端点临时下线、Hands-Free AG 仍在线）：
                // 不算断开，只把消失的端点从已知集合摘掉，之后回来时会静默归组。
                if (nowGroups.Contains(BtGroupKey(n)))
                {
                    _btGoneCount.Remove(n);
                    groupStillAlive.Add(n);
                    continue;
                }
                int c;
                _btGoneCount.TryGetValue(n, out c);
                c++;
                _btGoneCount[n] = c;
                if (c >= BtDisconnectConfirmPolls) confirmed.Add(n);
                else pending = true;
            }
            for (int i = 0; i < groupStillAlive.Count; i++) _btKnown.Remove(groupStillAlive[i]);
            if (confirmed.Count == 0)
            {
                // 消失但还没确认：尽快补一轮枚举确认，别等 8 秒兜底轮询。
                if (pending) ScheduleDeviceChangePoll(900);
                return;
            }

            foreach (var name in confirmed)
            {
                _btKnown.Remove(name);
                _btPrompted.Remove(name);
                _btGoneCount.Remove(name);
            }

            // 同一只蓝牙耳机的两个端点可能隔一拍先后确认断开；冷却期内只切一次、只提示一次。
            int now = Environment.TickCount;
            if (unchecked(now - _btLastFallbackTick) < BtFallbackCooldownMs) return;
            _btLastFallbackTick = now;

            string shownName = PickBluetoothDisplay(confirmed);
            try
            {
                Log.Info("[audio] 蓝牙设备已断开：" + shownName
                    + (confirmed.Count > 1 ? "（含 " + confirmed.Count + " 个端点）" : "")
                    + "，切回系统默认扬声器");
            }
            catch { }

            // 异步轻量切换：保留解码器与 PCM 缓冲，只替换输出句柄，不阻塞 UI 也不重开网络流。
            try { ApplyOutputDevice(AudioDevices.DefaultId, AudioDevices.DefaultName, true); }
            catch { }
            Toast("蓝牙设备已断开，已切回扬声器");
            ShowBluetoothDisconnectBanner();
        }

        private void PromptBluetoothDevice(AudioOutDevice dev, bool autoFollow)
        {
            ShowBtBanner(true, "蓝牙已连接",
                (dev == null ? "" : dev.Name) + (autoFollow ? " · 声音将自动切换" : " · 点击右侧可切换"),
                dev == null ? -1 : dev.Id, dev == null ? null : dev.Name);
        }

        private void ShowBluetoothDisconnectBanner()
        {
            ShowBtBanner(false, "蓝牙已断开", "已自动切回系统默认扬声器", -1, null);
        }

        /// <summary>不抢焦点的顶部横幅窗体（手机通知风格 + Win10/11 亚克力磨砂）。</summary>
        private sealed class BtBannerForm : Form
        {
            public Font TitleFontObj;
            public Font SubFontObj;
            public Font BtnFontObj;
            public Font CloseFontObj;

            public BtBannerForm()
            {
                // 双缓冲自绘，避免横幅首次显示/重绘时闪烁。
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.UserPaint, true);
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (!disposing) return;
                if (TitleFontObj != null) { try { TitleFontObj.Dispose(); } catch { } TitleFontObj = null; }
                if (SubFontObj != null) { try { SubFontObj.Dispose(); } catch { } SubFontObj = null; }
                if (BtnFontObj != null) { try { BtnFontObj.Dispose(); } catch { } BtnFontObj = null; }
                if (CloseFontObj != null) { try { CloseFontObj.Dispose(); } catch { } CloseFontObj = null; }
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            private const int WsExNoActivate = 0x08000000;
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= WsExNoActivate;
                    return cp;
                }
            }

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionData data);

            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            private struct AccentPolicy
            {
                public int AccentState;
                public int AccentFlags;
                public int GradientColor;
                public int AnimationId;
            }

            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            private struct WindowCompositionData
            {
                public int Attribute;
                public IntPtr Data;
                public int SizeOfData;
            }

            // 亚克力磨砂；失败（旧系统/远程桌面）时静默回退到不透明深色 BackColor。
            public void EnableAcrylic(Color tint)
            {
                try
                {
                    var accent = new AccentPolicy
                    {
                        AccentState = 4, // ACCENT_ENABLE_ACRYLICBLURBEHIND
                        AccentFlags = 2,
                        GradientColor = (tint.A << 24) | (tint.B << 16) | (tint.G << 8) | tint.R,
                        AnimationId = 0
                    };
                    int size = System.Runtime.InteropServices.Marshal.SizeOf(accent);
                    IntPtr ptr = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
                    try
                    {
                        System.Runtime.InteropServices.Marshal.StructureToPtr(accent, ptr, false);
                        var data = new WindowCompositionData
                        {
                            Attribute = 19, // WCA_ACCENT_POLICY
                            Data = ptr,
                            SizeOfData = size
                        };
                        SetWindowCompositionAttribute(Handle, ref data);
                    }
                    finally
                    {
                        System.Runtime.InteropServices.Marshal.FreeHGlobal(ptr);
                    }
                }
                catch { }
            }
        }

        // 蓝牙 rune（24×24 填充路径，Material bluetooth 图标）。
        private static readonly PointF[] BtGlyphPoints =
        {
            new PointF(17.71f,7.71f), new PointF(12f,2f), new PointF(11f,2f),
            new PointF(11f,9.59f), new PointF(6.41f,5f), new PointF(5f,6.41f),
            new PointF(10.59f,12f), new PointF(5f,17.59f), new PointF(6.41f,19f),
            new PointF(11f,14.41f), new PointF(11f,22f), new PointF(12f,22f),
            new PointF(17.71f,16.29f), new PointF(13.41f,12f), new PointF(17.71f,7.71f)
        };

        private static void DrawBluetoothGlyph(Graphics g, RectangleF rect, Color color, bool disconnected)
        {
            var pts = new PointF[BtGlyphPoints.Length];
            for (int i = 0; i < pts.Length; i++)
            {
                pts[i] = new PointF(
                    rect.X + BtGlyphPoints[i].X / 24f * rect.Width,
                    rect.Y + BtGlyphPoints[i].Y / 24f * rect.Height);
            }
            using (var path = new GraphicsPath())
            {
                path.AddLines(pts);
                path.CloseFigure();
                using (var b = new SolidBrush(color)) g.FillPath(b, path);
            }
            if (disconnected)
            {
                using (var pen = new Pen(Color.FromArgb(236, 100, 100), 2.6f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                })
                {
                    g.DrawLine(pen, rect.Left + 2, rect.Top + 2, rect.Right - 2, rect.Bottom - 2);
                }
            }
        }

        /// <summary>托管圆角 Region，随窗体释放，不再每次通过 HRGN 泄漏 GDI 句柄。</summary>
        private static Region RoundRegion(int w, int h, int r)
        {
            var path = new GraphicsPath();
            int d = r * 2;
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(w - d - 1, 0, d, d, 270, 90);
            path.AddArc(w - d - 1, h - d - 1, d, d, 0, 90);
            path.AddArc(0, h - d - 1, d, d, 90, 90);
            path.CloseFigure();
            var region = new Region(path);
            path.Dispose();
            return region;
        }

        /// <summary>
        /// 蓝牙连接/断开的顶部玻璃横幅：非模态、不抢焦点、数秒自动消失。
        /// 连接时“声音设置”可打开系统面板；断开时仅提示已切回扬声器。
        /// </summary>
        private void ShowBtBanner(bool connected, string title, string sub, int devId, string devName)
        {
            try
            {
                CloseBtBanner();

                int w = 440, h = 78;
                var f = new BtBannerForm();
                f.FormBorderStyle = FormBorderStyle.None;
                f.StartPosition = FormStartPosition.Manual;
                f.ShowInTaskbar = false;
                f.TopMost = true;
                f.ClientSize = new Size(w, h);
                // 不透明兜底；亚克力生效时由 DWM 绘制磨砂。Form.BackColor 不能用带 alpha 的颜色。
                f.BackColor = Theme.OpaqueOnBg(Theme.SurfaceElevated);
                try { f.Region = RoundRegion(w, h, 18); } catch { }
                f.TitleFontObj = new Font(f.Font.FontFamily, 12f, FontStyle.Bold);
                f.SubFontObj = new Font(f.Font.FontFamily, 9.5f);
                f.BtnFontObj = new Font(f.Font.FontFamily, 9.5f, FontStyle.Bold);
                f.CloseFontObj = new Font(f.Font.FontFamily, 13f);
                f.EnableAcrylic(Color.FromArgb(214, 24, 28, 38));

                Color accent = connected ? Color.FromArgb(74, 158, 255) : Theme.DangerText;
                Font titleFont = f.TitleFontObj;
                Font subFont = f.SubFontObj;

                f.Paint += delegate(object s, PaintEventArgs e)
                {
                    var g = e.Graphics;
                    g.SmoothingMode = SmoothingMode.AntiAlias;

                    // 玻璃顶部高光 + 细描边
                    using (var hi = new LinearGradientBrush(new Rectangle(0, 0, w, h),
                        Color.FromArgb(46, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                    {
                        g.FillRectangle(hi, 0, 0, w, h);
                    }
                    using (var pen = new Pen(Theme.Alpha(Color.White, 34)))
                        g.DrawRectangle(pen, 0, 0, w - 1, h - 1);

                    var ic = new RectangleF(18, 19, 40, 40);
                    using (var gb = new LinearGradientBrush(ic,
                        ControlPaint.Light(accent, 0.18f), ControlPaint.Dark(accent, 0.12f), 90f))
                    {
                        g.FillEllipse(gb, ic);
                    }
                    DrawBluetoothGlyph(g, new RectangleF(ic.X + 10, ic.Y + 10, 20, 20),
                        Color.White, !connected);

                    TextRenderer.DrawText(g, title, titleFont,
                        new Rectangle(70, 13, 250, 22), Theme.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, sub, subFont,
                        new Rectangle(70, 38, 252, 20), Theme.TextSub,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                };

                if (connected)
                {
                    var settings = new Button();
                    settings.Text = "声音设置";
                    settings.FlatStyle = FlatStyle.Flat;
                    settings.FlatAppearance.BorderSize = 0;
                    settings.Size = new Size(76, 30);
                    settings.Location = new Point(w - 92, 24);
                    settings.Font = f.BtnFontObj;
                    settings.BackColor = accent;
                    settings.ForeColor = Color.White;
                    settings.Cursor = Cursors.Hand;
                    settings.FlatAppearance.MouseOverBackColor = ControlPaint.Light(accent, 0.12f);
                    settings.Click += delegate
                    {
                        try { ApplyOutputDevice(devId, devName, true); } catch { }
                        try { Process.Start("ms-settings:sound"); } catch { }
                        CloseBtBanner();
                    };
                    f.Controls.Add(settings);
                }

                var close = new Label();
                close.Text = "×";
                close.AutoSize = false;
                close.Size = new Size(22, 22);
                close.Location = new Point(w - 26, 4);
                close.Font = f.CloseFontObj;
                close.ForeColor = Theme.TextDim;
                close.TextAlign = ContentAlignment.MiddleCenter;
                close.Cursor = Cursors.Hand;
                close.Click += delegate { CloseBtBanner(); };
                f.Controls.Add(close);

                try
                {
                    int x, y;
                    if (Visible && WindowState != FormWindowState.Minimized)
                    {
                        x = Bounds.X + (Bounds.Width - w) / 2;
                        y = Bounds.Y + 12;
                    }
                    else
                    {
                        var wa = Screen.PrimaryScreen.WorkingArea;
                        x = wa.X + (wa.Width - w) / 2;
                        y = wa.Y + 12;
                    }
                    f.Location = new Point(x, y);
                }
                catch { f.StartPosition = FormStartPosition.CenterScreen; }

                _btBanner = f;
                if (Visible && WindowState != FormWindowState.Minimized) f.Show(this);
                else f.Show();

                _btBannerTimer = new System.Windows.Forms.Timer();
                _btBannerTimer.Interval = connected ? 6000 : 4200;
                _btBannerTimer.Tick += delegate { CloseBtBanner(); };
                _btBannerTimer.Start();
            }
            catch (Exception ex)
            {
                try { Log.Warn("[audio] 蓝牙横幅失败：" + ex.Message); } catch { }
            }
        }

        private void CloseBtBanner()
        {
            if (_btBannerTimer != null)
            {
                _btBannerTimer.Stop();
                _btBannerTimer.Dispose();
                _btBannerTimer = null;
            }
            if (_btBanner != null && !_btBanner.IsDisposed)
            {
                try { _btBanner.Close(); } catch { }
            }
            _btBanner = null;
        }

        /// <summary>设备变化防抖：蓝牙热插拔会连续发来多条消息，等设备列表稳定后再统一枚举一次。</summary>
        private void ScheduleDeviceChangePoll(int ms)
        {
            if (_btDeviceChangeTimer == null)
            {
                _btDeviceChangeTimer = new System.Windows.Forms.Timer();
                _btDeviceChangeTimer.Tick += delegate
                {
                    _btDeviceChangeTimer.Stop();
                    QueueDevicePoll();
                };
            }
            _btDeviceChangeTimer.Stop();
            _btDeviceChangeTimer.Interval = ms;
            _btDeviceChangeTimer.Start();
        }

        /// <summary>WM_DEVICECHANGE：蓝牙/音频设备热插拔即时触发枚举（防抖 1.2s），做到连接即弹。</summary>
        private void HandleDeviceChange(IntPtr wParam)
        {
            int evt = wParam.ToInt32();
            // DBT_DEVICEARRIVAL=0x8000 / DEVICEREMOVECOMPLETE=0x8004 / DEVNODES_CHANGED=0x0007
            if (evt != 0x8000 && evt != 0x8004 && evt != 0x0007) return;
            ScheduleDeviceChangePoll(1200);
        }

        public string CurrentOutputDeviceName()
        {
            try
            {
                if (Engine != null)
                {
                    string n = Engine.CurrentOutputDeviceName;
                    if (!string.IsNullOrEmpty(n)) return n;
                }
            }
            catch { }
            int id = St != null ? St.OutputDeviceId : AudioDevices.DefaultId;
            return AudioDevices.DisplayName(id, null);
        }

        /// <summary>
        /// 切换输出设备：保存偏好后把实际设备切换放到后台线程执行（不阻塞 UI 线程），
        /// waveOut 播放中走「保留解码缓冲只换输出句柄」的轻量路径。
        /// </summary>
        public void ApplyOutputDevice(int id, string name, bool silent = false)
        {
            if (St == null) return;
            bool changed = St.OutputDeviceId != id;
            St.OutputDeviceId = id;
            if (changed) { try { St.Save(); } catch { } }
            QueueOutputSwitch(id, name, silent);
            Invalidate();
        }

        private void QueueOutputSwitch(int id, string name, bool silent)
        {
            AudioEngine engine = Engine;
            if (engine == null)
            {
                if (!silent) Toast("播放引擎尚未就绪");
                return;
            }
            // 单飞 + 只保留最后一次请求：用户快速连点多个设备时，工作线程严格按请求顺序执行，
            // 不会出现「旧请求后拿到锁把新设备又切回去」的乱序，也不会并发堆积。
            _outputSwitchQueuedId = id;
            _outputSwitchQueuedName = name;
            _outputSwitchQueuedSilent = silent;
            _outputSwitchQueued = true;
            if (!_outputSwitchRunning) RunNextOutputSwitch();
        }

        private void RunNextOutputSwitch()
        {
            if (!_outputSwitchQueued)
            {
                _outputSwitchRunning = false;
                return;
            }
            _outputSwitchQueued = false;
            _outputSwitchRunning = true;
            int id = _outputSwitchQueuedId;
            string name = _outputSwitchQueuedName;
            bool silent = _outputSwitchQueuedSilent;
            int seq = ++_outputSwitchSeq;
            AudioEngine engine = Engine;
            if (engine == null)
            {
                if (!silent) Toast("播放引擎尚未就绪");
                RunNextOutputSwitch();
                return;
            }
            System.Threading.ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                string err = "";
                bool ok = false;
                try { ok = engine.SwitchOutputDevice(id, out err); }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (seq == _outputSwitchSeq) OnOutputSwitchDone(id, name, silent, ok, err);
                        RunNextOutputSwitch();
                    });
                }
                catch
                {
                    // 窗口已销毁，不能再 BeginInvoke；清标记避免卡在“运行中”。
                    _outputSwitchRunning = false;
                    _outputSwitchQueued = false;
                }
            });
        }

        private void OnOutputSwitchDone(int id, string name, bool silent, bool ok, string err)
        {
            if (IsDisposed) return;
            if (!silent)
            {
                string shown = string.IsNullOrEmpty(name) ? CurrentOutputDeviceName() : name;
                if (ok)
                {
                    Toast(id == AudioDevices.DefaultId
                        ? "已切换到系统默认扬声器"
                        : "已切换输出设备：" + shown);
                }
                else if (id == AudioDevices.DefaultId)
                {
                    Toast("已设为系统默认输出，播放会在切歌/重开时跟随");
                }
                else
                {
                    Toast(string.IsNullOrEmpty(err) ? "已保存设备偏好，下次播放生效" : err);
                }
            }
            Invalidate();
        }

        public void ShowOutputDeviceMenuAtControl(RectangleF anchor)
        {
            // anchor 是逻辑坐标，PointToScreen 需要真实客户区像素坐标
            Point screen = PointToScreen(new Point((int)Math.Round(anchor.Left * _uiScale),
                (int)Math.Round((anchor.Bottom + 4) * _uiScale)));
            ShowOutputDeviceMenu(screen);
        }

        public void ShowOutputDeviceMenu(Point screenAnchor)
        {
            var menu = new ContextMenuStrip();

            var def = new ToolStripMenuItem(AudioDevices.DefaultName);
            def.Checked = (St == null || St.OutputDeviceId == AudioDevices.DefaultId);
            def.Click += delegate { ApplyOutputDevice(AudioDevices.DefaultId, AudioDevices.DefaultName); };
            menu.Items.Add(def);
            menu.Items.Add(new ToolStripSeparator());

            // 菜单只用后台轮询维护的缓存，绝不在 UI 线程同步调用 winmm 枚举（蓝牙热插拔时可能卡顿）。
            List<AudioOutDevice> devs = _devCache;
            if (devs == null)
            {
                devs = new List<AudioOutDevice>();
                QueueDevicePoll();
            }
            else if (Environment.TickCount - _devCacheTick > 15000)
            {
                QueueDevicePoll();
            }

            int shown = 0;
            foreach (var d in devs)
            {
                // 虚拟声卡（ToDesk Virtual Audio 等远程桌面声卡）也可能就是用户实际收声的默认输出，
                // 不能从菜单里隐藏；否则系统默认被切到物理声卡后用户无法手动选回来。
                int id = d.Id;
                string nm = d.Name;
                var item = new ToolStripMenuItem((d.IsBluetooth ? "[蓝牙] " : "") + nm);
                item.Checked = (St != null && St.OutputDeviceId == id);
                item.Click += delegate { ApplyOutputDevice(id, nm); };
                menu.Items.Add(item);
                shown++;
            }

            if (shown == 0)
            {
                var none = new ToolStripMenuItem(devs.Count == 0 ? "正在获取输出设备…" : "未检测到可用输出设备");
                none.Enabled = false;
                menu.Items.Add(none);
            }

            menu.Show(this, screenAnchor);
        }
    }
}
