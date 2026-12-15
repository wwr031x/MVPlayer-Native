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

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int cx, int cy);

        private void InitOutputDeviceWatcher()
        {
            if (_btDevTimer != null) return;
            _btDevTimer = new System.Windows.Forms.Timer();
            _btDevTimer.Interval = 2500;
            _btDevTimer.Tick += BtDevTimerTick;
            _btDevTimer.Start();
        }

        private void BtDevTimerTick(object sender, EventArgs e)
        {
            // 横幅是非模态的，不能再用 _btPromptOpen 阻塞轮询（否则横幅显示期间检测不到断开）。
            System.Threading.ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                List<AudioOutDevice> devs = null;
                try { devs = AudioDevices.Enumerate(); }
                catch { devs = new List<AudioOutDevice>(); }
                try
                {
                    BeginInvoke((MethodInvoker)delegate { OnDevicesPolled(devs); });
                }
                catch { }
            });
        }

        private void OnDevicesPolled(List<AudioOutDevice> devs)
        {
            _devCache = devs;
            _devCacheTick = Environment.TickCount;
            if (devs == null) return;

            var nowBt = new HashSet<string>();
            AudioOutDevice newBt = null;

            foreach (var d in devs)
            {
                if (d.IsVirtual || !d.IsBluetooth) continue;
                nowBt.Add(d.Name);

                // 运行中新出现的蓝牙设备：即使 Windows 已把默认输出切到它，也按手机式通知弹出。
                if (_btBaselineReady && !_btKnown.Contains(d.Name) && !_btPrompted.Contains(d.Name)
                    && newBt == null)
                {
                    newBt = d;
                }
            }

            // 首次轮询只建基线：启动时已连接的设备不弹。
            if (!_btBaselineReady)
            {
                _btBaselineReady = true;
                foreach (var n in nowBt) _btKnown.Add(n);
                return;
            }

            // 断开检测（基于“设备从枚举中消失”）。内置 MediaPlayer 跟随系统默认端点，
            // St.OutputDeviceId 恒为默认值，旧的按 activeId 检测会直接 return，导致断开不提示。
            CheckBluetoothGone(nowBt);

            // 仍在线的设备清掉断开计数并加入已知集合。
            foreach (var n in nowBt)
            {
                _btGoneCount.Remove(n);
                _btKnown.Add(n);
            }

            if (newBt != null)
            {
                _btPrompted.Add(newBt.Name);
                PromptBluetoothDevice(newBt);
            }
        }

        /// <summary>
        /// 蓝牙设备连续多次枚举不到（已断开）时，弹断开横幅并切回系统默认扬声器。
        /// 内置模式下 ApplyOutputDevice 只保存偏好（系统默认端点由 Windows 自动切换）。
        /// </summary>
        private void CheckBluetoothGone(HashSet<string> nowBt)
        {
            var confirmed = new List<string>();
            foreach (var n in _btKnown)
            {
                if (nowBt.Contains(n)) continue;
                int c;
                _btGoneCount.TryGetValue(n, out c);
                c++;
                _btGoneCount[n] = c;
                if (c >= BtDisconnectConfirmPolls) confirmed.Add(n);
            }

            foreach (var name in confirmed)
            {
                _btKnown.Remove(name);
                _btPrompted.Remove(name);
                _btGoneCount.Remove(name);

                try { MVPlayerNative.Core.Log.Info("[audio] 蓝牙设备已断开：" + name + "，切回系统默认扬声器"); }
                catch { }

                try { ApplyOutputDevice(AudioDevices.DefaultId, AudioDevices.DefaultName, true); }
                catch { }
                Toast("蓝牙设备已断开，已切回扬声器");
                ShowBluetoothDisconnectBanner();
            }
        }

        private void PromptBluetoothDevice(AudioOutDevice dev)
        {
            ShowBtBanner(true, "蓝牙已连接",
                (dev == null ? "" : dev.Name) + " · 声音将自动切换",
                dev == null ? -1 : dev.Id, dev == null ? null : dev.Name);
        }

        private void ShowBluetoothDisconnectBanner()
        {
            ShowBtBanner(false, "蓝牙已断开", "已自动切回设备扬声器", -1, null);
        }

        /// <summary>不抢焦点的顶部横幅窗体（手机通知风格 + Win10/11 亚克力磨砂）。</summary>
        private sealed class BtBannerForm : Form
        {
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
                try { f.Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, w, h, 18, 18)); } catch { }
                f.EnableAcrylic(Color.FromArgb(214, 24, 28, 38));

                Color accent = connected ? Color.FromArgb(74, 158, 255) : Theme.DangerText;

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

                    TextRenderer.DrawText(g, title,
                        new Font(f.Font.FontFamily, 12f, FontStyle.Bold),
                        new Rectangle(70, 13, 250, 22), Theme.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, sub,
                        new Font(f.Font.FontFamily, 9.5f),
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
                    settings.Font = new Font(f.Font.FontFamily, 9.5f, FontStyle.Bold);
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
                close.Font = new Font(f.Font.FontFamily, 13f);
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

        /// <summary>WM_DEVICECHANGE：蓝牙/音频设备热插拔即时触发枚举（防抖 700ms），做到连接即弹。</summary>
        private void HandleDeviceChange(IntPtr wParam)
        {
            int evt = wParam.ToInt32();
            // DBT_DEVICEARRIVAL=0x8000 / DEVICEREMOVECOMPLETE=0x8004 / DEVNODES_CHANGED=0x0007
            if (evt != 0x8000 && evt != 0x8004 && evt != 0x0007) return;

            if (_btDeviceChangeTimer == null)
            {
                _btDeviceChangeTimer = new System.Windows.Forms.Timer();
                _btDeviceChangeTimer.Interval = 700;
                _btDeviceChangeTimer.Tick += delegate
                {
                    _btDeviceChangeTimer.Stop();
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate(object state)
                    {
                        List<AudioOutDevice> devs = null;
                        try { devs = AudioDevices.Enumerate(); }
                        catch { devs = new List<AudioOutDevice>(); }
                        try { BeginInvoke((MethodInvoker)delegate { OnDevicesPolled(devs); }); }
                        catch { }
                    });
                };
            }
            _btDeviceChangeTimer.Stop();
            _btDeviceChangeTimer.Start();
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

        public void ApplyOutputDevice(int id, string name, bool silent = false)
        {
            if (St == null) return;

            St.OutputDeviceId = id;
            St.Save();

            // 发布版固定内置 MediaPlayer：它跟随系统默认端点，不支持按索引即时重开。
            // 绝不能在这里调用 SwitchOutputDevice——它在指定具体设备时会把后端偷偷切到
            // waveOut（该通路有爆音）。蓝牙连接/断开由 Windows 自动切换默认端点。
            bool builtin = St.AudioBackend == 0;
            string err = "";
            bool ok = false;
            if (!builtin)
            {
                try
                {
                    ok = Engine != null && Engine.SwitchOutputDevice(id, out err);
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }
            }
            else
            {
                // 内置下只保存偏好；系统默认端点（id=-1）视为跟随成功。
                ok = (id == AudioDevices.DefaultId);
                if (!ok) err = "内置播放器跟随系统默认输出，已保存偏好";
            }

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
            Point screen = PointToScreen(new Point((int)anchor.Left, (int)anchor.Bottom + 4));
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

            List<AudioOutDevice> devs = _devCache;
            if (devs == null || Environment.TickCount - _devCacheTick > 3000)
            {
                try { devs = AudioDevices.Enumerate(); }
                catch { devs = new List<AudioOutDevice>(); }
                _devCache = devs;
                _devCacheTick = Environment.TickCount;
            }

            int shown = 0;
            foreach (var d in devs)
            {
                if (d.IsVirtual) continue;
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
                var none = new ToolStripMenuItem("未检测到可用输出设备");
                none.Enabled = false;
                menu.Items.Add(none);
            }

            menu.Show(this, screenAnchor);
        }
    }
}
