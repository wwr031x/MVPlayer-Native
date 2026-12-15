// MainForm.Holiday.cs - 圣诞彩蛋主窗挂载：飘雪层跟随、红金皮肤、限定图标、
// 播放页祝福条（可关闭）、关于页连点预览、设置开关。仅 2026-12-25 当天自动激活。
using System;
using System.Drawing;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    internal partial class MainForm
    {
        private HolidayEgg.SnowForm _holidaySnow;
        private bool _holidayActive;
        private bool _holidayBlessingDismissed;
        private bool _holidayGreetingShown;
        private Timer _holidayGreetTimer;
        private Rectangle _holidayCloseRect;
        private int _aboutTapCount;
        private int _aboutTapLastTick;
        private bool _lastChristmas;
        private Timer _holidayDayTimer;
        private Timer _holidayTrayTimer;
        private Icon _defaultIcon;

        private void InitHolidayEgg()
        {
            try
            {
                _defaultIcon = Icon;
                _lastChristmas = HolidayEgg.IsChristmasToday();

                LocationChanged += delegate { HolidaySyncOverlay(); };
                SizeChanged += delegate { HolidaySyncOverlay(); };
                VisibleChanged += delegate { HolidaySyncOverlay(); };

                Shown += delegate
                {
                    // 插件主题在 Shown 后才加载，延迟再刷一次皮肤；托盘也可能此时才初始化
                    _holidayTrayTimer = new Timer();
                    _holidayTrayTimer.Interval = 1200;
                    _holidayTrayTimer.Tick += delegate
                    {
                        _holidayTrayTimer.Stop();
                        HolidaySyncTrayIcon();
                        ApplyHoliday();
                    };
                    _holidayTrayTimer.Start();
                };

                // 跨天（24 号开着到 25 号）自动激活
                _holidayDayTimer = new Timer();
                _holidayDayTimer.Interval = 60000;
                _holidayDayTimer.Tick += delegate
                {
                    bool today = HolidayEgg.IsChristmasToday();
                    if (today != _lastChristmas)
                    {
                        _lastChristmas = today;
                        ApplyHoliday();
                    }
                };
                _holidayDayTimer.Start();

                ApplyHoliday();
            }
            catch (Exception ex)
            {
                Log.Warn("[holiday] 初始化失败：" + ex.Message);
            }
        }

        private void ApplyHoliday()
        {
            bool active = HolidayEgg.ShouldActivate(St);
            _holidayActive = active;

            try { Theme.SetHoliday(active); } catch { }

            HolidayApplyIcon(active);

            if (active)
            {
                if (_holidaySnow == null || _holidaySnow.IsDisposed)
                {
                    _holidaySnow = new HolidayEgg.SnowForm();
                    _holidaySnow.Show(this);
                }
                HolidaySyncOverlay();
                _holidaySnow.Show();
                QueueHolidayGreeting();
            }
            else
            {
                if (_holidaySnow != null && !_holidaySnow.IsDisposed)
                    _holidaySnow.Hide();
            }

            Invalidate();
        }

        private void HolidaySyncOverlay()
        {
            if (_holidaySnow == null || _holidaySnow.IsDisposed) return;
            if (!Visible || WindowState == FormWindowState.Minimized)
            {
                _holidaySnow.Hide();
                return;
            }
            _holidaySnow.Show();
            _holidaySnow.SyncBounds(Bounds);
            HolidaySyncGround();
        }

        // 把底部播放胶囊的屏幕矩形告诉飘雪层，雪堆在胶囊顶沿；全屏无播放栏时不堆积
        private void HolidaySyncGround()
        {
            if (_holidaySnow == null || _holidaySnow.IsDisposed) return;

            Rectangle? bar = null;
            try
            {
                if (!_fullScreen)
                {
                    int h = ClientSize.Height;
                    int top = h - Theme.PlayerH - Theme.PlayerBottomGap;
                    Rectangle clientBar = new Rectangle(
                        Theme.PlayerSideGap, top,
                        ClientSize.Width - Theme.PlayerSideGap * 2, Theme.PlayerH);
                    bar = RectangleToScreen(clientBar);
                }
            }
            catch
            {
                bar = null;
            }

            _holidaySnow.SetGround(bar);
        }

        private void HolidayApplyIcon(bool active)
        {
            try
            {
                Icon ic = active ? HolidayEgg.GetIcon() : _defaultIcon;
                if (ic != null) Icon = ic;
                HolidaySyncTrayIcon();
            }
            catch { }
        }

        private void HolidaySyncTrayIcon()
        {
            try
            {
                if (_tray != null)
                    _tray.Icon = Icon;
            }
            catch { }
        }

        // 设置页开关（UI 入口已隐藏，方法保留供将来恢复；当前无调用方）
        private void HolidayToggleEnabled()
        {
            St.HolidayEggEnabled = !St.HolidayEggEnabled;
            St.SaveThrottled();
            if (St.HolidayEggEnabled) _holidayBlessingDismissed = false;
            ApplyHoliday();
            Toast(St.HolidayEggEnabled
                ? "圣诞彩蛋已开启（12 月 25 日当天自动出现）"
                : "圣诞彩蛋已关闭");
        }

        // 关于页连点 5 次：切换隐藏预览（发布晚于圣诞也能手动复现）
        private void HolidayAboutTap()
        {
            int now = Environment.TickCount;
            if (now - _aboutTapLastTick > 1800) _aboutTapCount = 1;
            else _aboutTapCount++;
            _aboutTapLastTick = now;

            if (_aboutTapCount >= 5)
            {
                _aboutTapCount = 0;
                St.HolidayPreview = !St.HolidayPreview;
                St.Save();
                _holidayBlessingDismissed = false;
                _holidayGreetingShown = false;
                ApplyHoliday();
                Toast(St.HolidayPreview
                    ? "圣诞彩蛋预览已开启（再连点版本号 5 次关闭）"
                    : "圣诞彩蛋预览已关闭");
            }
        }

        // 播放页封面右上角的小圣诞帽（仅经典封面布局）
        private void PaintHolidayHat(Graphics g, Rectangle art)
        {
            if (!_holidayActive) return;
            try
            {
                float s = art.Width * 0.34f;
                float x = art.Right - s * 0.60f;
                float y = art.Top - s * 0.28f;

                using (SolidBrush red = new SolidBrush(Color.FromArgb(224, 70, 60)))
                {
                    PointF[] body = new PointF[]
                    {
                        new PointF(x + s * 0.10f, y + s * 0.74f),
                        new PointF(x + s * 0.92f, y + s * 0.74f),
                        new PointF(x + s * 0.64f, y + s * 0.06f)
                    };
                    g.FillPolygon(red, body);
                }
                using (SolidBrush white = new SolidBrush(Color.White))
                {
                    g.FillEllipse(white, x, y + s * 0.60f, s, s * 0.30f);
                    g.FillEllipse(white, x + s * 0.52f, y - s * 0.04f, s * 0.30f, s * 0.30f);
                }
            }
            catch { }
        }

        // 播放页顶部祝福条；关闭按钮命中矩形供 OnMouseDown 前置判断
        private void PaintHolidayBlessing(Graphics g, Rectangle r)
        {
            _holidayCloseRect = Rectangle.Empty;
            if (!_holidayActive || _holidayBlessingDismissed) return;
            if (View != ViewMode.Now || Panel != PanelKind.None) return;

            try
            {
                string text = "圣诞快乐 · 好歌相伴";
                Font font = Pen2.Ui(12.5f, FontStyle.Bold);
                SizeF ts = Pen2.Measure(g, text, font);

                float w = ts.Width + 80f;
                float h = 34f;
                float x = r.X + 24f;
                float y = r.Y + 10f;
                RectangleF box = new RectangleF(x, y, w, h);

                Pen2.FillRound(g, box, h / 2f, Color.FromArgb(205, 120, 22, 26));
                Pen2.StrokeRound(g, box, h / 2f, Theme.Alpha(Theme.Gold, 170), 1f);

                DrawHolidaySnowflake(g, x + 18f, y + h / 2f, 5.5f, Theme.Gold);
                Pen2.TextC(g, text, font, Color.FromArgb(255, 246, 232),
                    new RectangleF(x + 26f, y, w - 54f, h));

                float cx = x + w - 20f;
                float cy = y + h / 2f;
                using (Pen pen = new Pen(Theme.Alpha(Theme.Gold, 220), 1.6f))
                {
                    g.DrawLine(pen, cx - 4f, cy - 4f, cx + 4f, cy + 4f);
                    g.DrawLine(pen, cx + 4f, cy - 4f, cx - 4f, cy + 4f);
                }

                _holidayCloseRect = Rectangle.Round(new RectangleF(x + w - 32f, y, 30f, h));
            }
            catch
            {
                _holidayCloseRect = Rectangle.Empty;
            }
        }

        private static void DrawHolidaySnowflake(Graphics g, float cx, float cy, float rad, Color c)
        {
            using (Pen pen = new Pen(c, 1.3f))
            {
                for (int i = 0; i < 3; i++)
                {
                    double a = i * Math.PI / 3.0;
                    float dx = (float)Math.Cos(a) * rad;
                    float dy = (float)Math.Sin(a) * rad;
                    g.DrawLine(pen, cx - dx, cy - dy, cx + dx, cy + dy);
                }
            }
        }

        private bool HolidayTryCloseBlessing(Point p)
        {
            if (_holidayCloseRect.IsEmpty) return false;
            if (_holidayCloseRect.Contains(p))
            {
                _holidayBlessingDismissed = true;
                _holidayCloseRect = Rectangle.Empty;
                Invalidate();
                return true;
            }
            return false;
        }

        // 彩蛋激活（圣诞当天 / 关于页连点预览）时弹一次“圣诞快乐”对话框。
        private bool _holidayGreetingShowing;

        private void QueueHolidayGreeting()
        {
            if (_holidayGreetingShown || _holidayGreetingShowing) return;
            if (!IsHandleCreated || !Visible)
            {
                // 主窗尚未显示：延迟重试，避免句柄/可见性未就绪时弹窗被盖住或抛异常。
                if (_holidayGreetTimer == null)
                {
                    _holidayGreetTimer = new Timer();
                    _holidayGreetTimer.Interval = 700;
                    _holidayGreetTimer.Tick += delegate
                    {
                        _holidayGreetTimer.Stop();
                        QueueHolidayGreeting();
                    };
                }
                _holidayGreetTimer.Start();
                return;
            }
            try { BeginInvoke((MethodInvoker)ShowHolidayGreeting); } catch { }
        }

        private void ShowHolidayGreeting()
        {
            if (_holidayGreetingShown || _holidayGreetingShowing || !_holidayActive) return;
            _holidayGreetingShowing = true;
            try
            {
                int w = 460, h = 322;
                using (var f = new Form())
                {
                    f.FormBorderStyle = FormBorderStyle.None;
                    f.StartPosition = FormStartPosition.CenterParent;
                    f.ShowInTaskbar = false;
                    f.TopMost = true;
                    f.ClientSize = new Size(w, h);
                    // 窗体背景必须不透明（alpha 色赋给 BackColor 会抛异常）；渐变在 Paint 里画。
                    f.BackColor = Color.FromArgb(110, 19, 26);
                    f.Font = SystemFonts.MessageBoxFont;
                    try { f.Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, w, h, 22, 22)); } catch { }

                    var deco = new PointF[]
                    {
                        new PointF(58, 74), new PointF(402, 66), new PointF(70, 236),
                        new PointF(392, 224), new PointF(122, 42), new PointF(340, 46),
                        new PointF(46, 150), new PointF(414, 150)
                    };

                    f.Paint += delegate(object s, PaintEventArgs e)
                    {
                        var g = e.Graphics;
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                        // 红金纵向渐变底
                        using (var bg = new System.Drawing.Drawing2D.LinearGradientBrush(
                            new Rectangle(0, 0, w, h),
                            Color.FromArgb(166, 35, 43), Color.FromArgb(104, 17, 24), 90f))
                        {
                            g.FillRectangle(bg, 0, 0, w, h);
                        }

                        // 装饰小雪花
                        for (int i = 0; i < deco.Length; i++)
                            DrawHolidaySnowflake(g, deco[i].X, deco[i].Y, 5.5f,
                                Color.FromArgb(38, 255, 232, 196));

                        // 金色双层描边
                        using (var gold = new Pen(Color.FromArgb(220, 244, 210, 138), 1.6f))
                            g.DrawPath(gold, Pen2.RoundRect(new Rectangle(1, 1, w - 3, h - 3), 21));
                        using (var inner = new Pen(Color.FromArgb(60, 244, 210, 138), 1f))
                            g.DrawPath(inner, Pen2.RoundRect(new Rectangle(7, 7, w - 15, h - 15), 16));

                        // 顶部礼物徽章
                        float cx = w / 2f, cy = 66f, rr = 36f;
                        var badge = new RectangleF(cx - rr, cy - rr, rr * 2, rr * 2);
                        using (var gb = new System.Drawing.Drawing2D.LinearGradientBrush(badge,
                            Color.FromArgb(255, 248, 226, 168), Color.FromArgb(201, 150, 58), 90f))
                        {
                            g.FillEllipse(gb, badge);
                        }
                        using (var gp = new Pen(Color.FromArgb(180, 255, 244, 214), 1.4f))
                            g.DrawEllipse(gp, badge);

                        // 礼物盒（深红盒身 + 金色丝带/蝴蝶结）
                        var boxBody = new RectangleF(cx - 15, cy - 1, 30, 21);
                        var boxLid = new RectangleF(cx - 18, cy - 9, 36, 9);
                        using (var red = new SolidBrush(Color.FromArgb(178, 38, 46)))
                        {
                            g.FillRectangle(red, boxBody);
                            g.FillRectangle(red, boxLid);
                        }
                        using (var goldB = new SolidBrush(Color.FromArgb(244, 210, 138)))
                        {
                            g.FillRectangle(goldB, cx - 3, cy - 9, 6, 29);
                            g.FillEllipse(goldB, cx - 12, cy - 16, 11, 8);
                            g.FillEllipse(goldB, cx + 1, cy - 16, 11, 8);
                        }
                    };

                    var title = new Label
                    {
                        Text = "圣诞快乐",
                        AutoSize = false,
                        TextAlign = ContentAlignment.MiddleCenter,
                        Location = new Point(24, 116),
                        Size = new Size(w - 48, 34),
                        Font = new Font(f.Font.FontFamily, 22f, FontStyle.Bold),
                        ForeColor = Color.FromArgb(247, 222, 158)
                    };
                    f.Controls.Add(title);

                    var body = new Label
                    {
                        Text = "祝各位 MVPlayer 播放器玩家圣诞节快乐！\n愿好歌相伴，温暖一冬。",
                        AutoSize = false,
                        TextAlign = ContentAlignment.MiddleCenter,
                        Location = new Point(30, 156),
                        Size = new Size(w - 60, 54),
                        Font = new Font(f.Font.FontFamily, 11f),
                        ForeColor = Color.FromArgb(244, 232, 220)
                    };
                    f.Controls.Add(body);

                    var ok = new Button
                    {
                        Text = "开始听歌",
                        FlatStyle = FlatStyle.Flat,
                        Size = new Size(156, 40),
                        Location = new Point((w - 156) / 2, h - 66),
                        Font = new Font(f.Font.FontFamily, 11f, FontStyle.Bold),
                        BackColor = Color.FromArgb(232, 193, 105),
                        ForeColor = Color.FromArgb(74, 30, 18),
                        Cursor = Cursors.Hand,
                        DialogResult = DialogResult.OK
                    };
                    ok.FlatAppearance.BorderSize = 0;
                    ok.FlatAppearance.MouseOverBackColor = Color.FromArgb(244, 210, 138);
                    f.Controls.Add(ok);
                    f.AcceptButton = ok;
                    f.CancelButton = ok;

                    var close = new Label
                    {
                        Text = "×",
                        AutoSize = false,
                        Size = new Size(28, 28),
                        Location = new Point(w - 36, 10),
                        Font = new Font(f.Font.FontFamily, 15f),
                        ForeColor = Color.FromArgb(210, 235, 220),
                        TextAlign = ContentAlignment.MiddleCenter,
                        Cursor = Cursors.Hand
                    };
                    close.Click += delegate { f.DialogResult = DialogResult.Cancel; f.Close(); };
                    f.Controls.Add(close);

                    f.ShowDialog(this);
                }
                _holidayGreetingShown = true;
            }
            catch (Exception ex)
            {
                // 弹窗失败不能永久标记“已弹”，否则再次连点也不会重试。
                _holidayGreetingShown = false;
                try { Log.Warn("[holiday] 圣诞祝福弹窗失败：" + ex.Message); } catch { }
            }
            finally
            {
                _holidayGreetingShowing = false;
            }
        }
    }
}
