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

        // 设置页开关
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
    }
}
