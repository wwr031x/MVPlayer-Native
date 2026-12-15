// MainForm.EggDialog.cs - 汽水扫码登录的开发者彩蛋对话框。
// 纯 UI：通用深色圆角玻璃弹窗 + 三个固定文案的业务入口。不改变任何登录/轮询逻辑。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    internal partial class MainForm
    {
        /// <summary>
        /// 通用彩蛋对话框。cancelText 为 null 时只有一个主按钮；
        /// autoCloseMs&gt;0 时到时自动按“确定”关闭（用于“算了拦不住你”5 秒倒计时）。
        /// </summary>
        private DialogResult ShowEggDialog(string title, string body,
            string okText, string cancelText, int autoCloseMs, Color accent, int glyph)
        {
            int w = 452;
            int h = cancelText != null ? 264 : 238;
            using (var f = new Form())
            {
                f.FormBorderStyle = FormBorderStyle.None;
                f.StartPosition = FormStartPosition.CenterParent;
                f.ShowInTaskbar = false;
                f.TopMost = true;
                f.ClientSize = new Size(w, h);
                // Form.BackColor 不支持带 alpha 的颜色，必须用不透明混合色（否则抛异常）。
                f.BackColor = Theme.OpaqueOnBg(Theme.SurfaceElevated);
                f.Font = SystemFonts.MessageBoxFont;
                try { f.Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, w, h, 22, 22)); } catch { }

                f.Paint += delegate(object s, PaintEventArgs e)
                {
                    var g = e.Graphics;
                    g.SmoothingMode = SmoothingMode.AntiAlias;

                    // 顶部极淡的强调色渐变，营造玻璃卡片层次
                    using (var top = new LinearGradientBrush(
                        new Rectangle(0, 0, w, 116),
                        Theme.Alpha(accent, 42), Color.FromArgb(0, accent), 90f))
                    {
                        g.FillRectangle(top, 0, 0, w, 116);
                    }

                    // 右上角装饰光环（低透明度，不抢正文）
                    using (var ring = new Pen(Theme.Alpha(accent, 24), 10))
                        g.DrawEllipse(ring, w - 120, -60, 152, 152);
                    using (var ring2 = new Pen(Theme.Alpha(accent, 16), 2))
                        g.DrawEllipse(ring2, w - 98, -38, 108, 108);

                    DrawEggGlyph(g, new Rectangle(28, 26, 50, 50), accent, glyph);

                    // 底部一条强调色渐隐线
                    using (var line = new LinearGradientBrush(
                        new Rectangle(0, h - 3, w, 3),
                        Color.FromArgb(0, accent), Theme.Alpha(accent, 150), 0f))
                    {
                        g.FillRectangle(line, 0, h - 3, w, 3);
                    }

                    using (var pen = new Pen(Theme.Alpha(Color.White, 28)))
                        g.DrawRectangle(pen, 0, 0, w - 1, h - 1);
                };

                var titleLbl = new Label
                {
                    Text = title,
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Location = new Point(92, 30),
                    Size = new Size(w - 150, 32),
                    Font = new Font(f.Font.FontFamily, 15f, FontStyle.Bold),
                    ForeColor = Theme.Text
                };
                f.Controls.Add(titleLbl);

                var bodyLbl = new Label
                {
                    Text = body,
                    AutoSize = false,
                    TextAlign = ContentAlignment.TopLeft,
                    Location = new Point(30, 94),
                    Size = new Size(w - 60, h - 160),
                    Font = new Font(f.Font.FontFamily, 10.5f),
                    ForeColor = Theme.TextSub
                };
                f.Controls.Add(bodyLbl);

                // 右上角关闭
                var close = new Label
                {
                    Text = "×",
                    AutoSize = false,
                    Size = new Size(32, 32),
                    Location = new Point(w - 44, 12),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font(f.Font.FontFamily, 14f),
                    ForeColor = Theme.TextSub,
                    Cursor = Cursors.Hand
                };
                close.MouseEnter += delegate { close.ForeColor = Theme.Text; };
                close.MouseLeave += delegate { close.ForeColor = Theme.TextSub; };
                close.Click += delegate
                {
                    try { f.DialogResult = DialogResult.Cancel; f.Close(); } catch { }
                };
                f.Controls.Add(close);

                int btnY = h - 60;
                Button ok = MakeEggButton(okText, true, accent);
                ok.Location = new Point(w - 30 - ok.Width, btnY);
                ok.DialogResult = DialogResult.OK;
                f.Controls.Add(ok);

                Button cancel = null;
                if (cancelText != null)
                {
                    cancel = MakeEggButton(cancelText, false, accent);
                    cancel.Location = new Point(w - 30 - ok.Width - 12 - cancel.Width, btnY);
                    cancel.DialogResult = DialogResult.Cancel;
                    f.Controls.Add(cancel);
                }

                f.AcceptButton = ok;
                f.CancelButton = cancel ?? ok;

                Timer autoTimer = null;
                if (autoCloseMs > 0)
                {
                    autoTimer = new Timer { Interval = autoCloseMs };
                    autoTimer.Tick += delegate
                    {
                        autoTimer.Stop();
                        try { f.DialogResult = DialogResult.OK; f.Close(); } catch { }
                    };
                }

                // 入场：淡入 + 轻微上移
                f.Opacity = 0;
                Point targetLoc = Point.Empty;
                f.Shown += delegate
                {
                    targetLoc = f.Location;
                    f.Location = new Point(targetLoc.X, targetLoc.Y + 18);

                    var enter = new Timer { Interval = 14 };
                    int frame = 0;
                    enter.Tick += delegate
                    {
                        frame++;
                        float k = Math.Min(1f, frame / 13f);
                        float e = 1f - (1f - k) * (1f - k) * (1f - k);
                        f.Opacity = k;
                        f.Location = new Point(targetLoc.X,
                            targetLoc.Y + (int)Math.Round(18 * (1f - e)));
                        if (k >= 1f)
                        {
                            enter.Stop();
                            enter.Dispose();
                        }
                    };
                    enter.Start();

                    if (autoTimer != null) autoTimer.Start();
                };

                DialogResult dr = f.ShowDialog(this);
                if (autoTimer != null) autoTimer.Dispose();
                return dr;
            }
        }

        private static Button MakeEggButton(string text, bool primary, Color accent)
        {
            var b = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Size = new Size(152, 40),
                Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 10f, FontStyle.Bold)
            };
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            if (primary)
            {
                b.BackColor = accent;
                b.ForeColor = Color.FromArgb(58, 24, 30);
                b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(accent, 0.14f);
            }
            else
            {
                b.BackColor = Theme.Alpha(Color.White, 12);
                b.ForeColor = Theme.Text;
                b.FlatAppearance.BorderColor = Theme.Line;
                b.FlatAppearance.MouseOverBackColor = Theme.Alpha(Color.White, 24);
            }
            try
            {
                b.Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, b.Width, b.Height, 9, 9));
            }
            catch { }
            return b;
        }

        private static void DrawEggGlyph(Graphics g, Rectangle r, Color accent, int kind)
        {
            Color dark = Color.FromArgb(58, 24, 30);
            using (var b = new LinearGradientBrush(r,
                Color.FromArgb(255,
                    Math.Min(255, accent.R + 34),
                    Math.Min(255, accent.G + 34),
                    Math.Min(255, accent.B + 34)),
                Color.FromArgb(214, accent.R, accent.G, accent.B), 90f))
            {
                g.FillEllipse(b, r);
            }

            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            using (var pen = new Pen(dark, 2.6f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            })
            using (var brush = new SolidBrush(dark))
            {
                if (kind == 2)
                {
                    g.FillEllipse(brush, cx - 8.5f, cy - 5f, 4f, 4f);
                    g.FillEllipse(brush, cx + 4.5f, cy - 5f, 4f, 4f);
                    g.DrawArc(pen, cx - 8.5f, cy - 1.5f, 17, 13, 22, 136);
                }
                else
                {
                    g.DrawLine(pen, cx, r.Y + 10, cx, r.Bottom - 14);
                    g.FillEllipse(brush, cx - 2.1f, r.Bottom - 12, 4.2f, 4.2f);
                }
            }
        }

        // ---- 汽水扫码彩蛋的三个固定节点 ----

        /// <summary>点“显示二维码/扫码登录”前的开发者忠告。返回 true=继续尝试。</summary>
        private bool ShowQishuiDevWarning()
        {
            return ShowEggDialog(
                "来自开发者的话",
                "真的不能用，你要非得要试我也拦不住你。\n\n" +
                "汽水扫码走的是抖音账号体系，当前接口经常拿不到登录数据；" +
                "更稳的办法是直接粘贴 Cookie。",
                "继续尝试", "不弄了", 0, Theme.BrandQishui, 1) == DialogResult.OK;
        }

        /// <summary>选择继续后，显示 5 秒“算了拦不住你”，关闭后再生成二维码。</summary>
        private void ShowQishuiWaitEgg()
        {
            ShowEggDialog(
                "……",
                "算了拦不住你，二维码马上就来。",
                "知道了", null, 5000, Theme.BrandQishui, 2);
        }

        /// <summary>扫码后长时间仍拿不到登录数据时的吐槽彩蛋。</summary>
        private void ShowQishuiTimeoutEgg()
        {
            ShowEggDialog(
                "果然吧",
                "告诉你了你不信 😅",
                "知道了", null, 0, Theme.Gold, 2);
        }
    }
}
