using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    /// <summary>桌面歌词：置顶的无边框小窗，只显示当前行和下一行，可以拖着走，双击关掉。</summary>
    internal sealed class DesktopLyric : Form
    {
        private string _main = "";
        private string _next = "";
        private int _size = 30;
        private bool _placing;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTCLIENT = 1;
        private const int HTCAPTION = 2;

        public DesktopLyric()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(9, 13, 21);
            Opacity = 0.88;
            Size = new Size(820, 118);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Bottom - Height - 60);
        }

        /// <summary>恢复上次拖动后的位置，并按当前显示器工作区夹紧，避免换屏后跑到屏幕外。</summary>
        public void RestorePlacement(int x, int y)
        {
            int nx = x, ny = y;
            try
            {
                Screen sc = Screen.FromRectangle(new Rectangle(x, y, Math.Max(1, Width), Math.Max(1, Height)));
                Rectangle wa = sc.WorkingArea;
                nx = Math.Max(wa.Left, Math.Min(x, wa.Right - Width));
                ny = Math.Max(wa.Top, Math.Min(y, wa.Bottom - Height));
            }
            catch { }
            _placing = true;
            try { Location = new Point(nx, ny); }
            finally { _placing = false; }
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (_placing || !Visible) return;
            if (MovedCallback != null) MovedCallback(Left, Top);
        }

        public void SetLyric(string main, string next, int size)
        {
            main = main ?? "";
            next = next ?? "";
            if (main == _main && next == _next && size == _size) return;
            _main = main;
            _next = next;
            _size = size < 16 ? 16 : (size > 72 ? 72 : size);
            // 窗口高度跟着字号走
            int h = _size * 2 + 58;
            if (Height != h) Height = h;
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result == HTCLIENT) m.Result = (IntPtr)HTCAPTION;
                return;
            }
            base.WndProc(ref m);
        }

        public Action ClosedCallback;
        /// <summary>用户拖动桌面歌词后回调新的左上角坐标（主窗体负责写入设置）。</summary>
        public Action<int, int> MovedCallback;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            Hide();
            if (ClosedCallback != null) ClosedCallback();
        }

        // 无边框窗口没有 X 按钮，但 Alt+F4/系统关闭会走这里；
        // 仅在用户主动关闭时同步设置，主程序退出连带关闭不改动用户偏好。
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.CloseReason == CloseReason.UserClosing && ClosedCallback != null)
                ClosedCallback();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Pen2.SetQuality(g);
            var r = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);

            g.FillRectangle(Pen2.B(Color.FromArgb(9, 13, 21)), r);
            using (var pen = new Pen(Theme.White(40), 1f))
                g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);

            var fm = Pen2.Ui(_size, FontStyle.Bold);
            var fn = Pen2.Ui(_size * 0.66f);
            string main = string.IsNullOrEmpty(_main) ? "♪  MVPlayer" : _main;

            float y = ClientSize.Height / 2f - _size * 0.62f;
            float mh = g.MeasureString(main, fm).Height;
            Pen2.DrawGlow(g, Theme.AccentNow, ClientSize.Width / 2f, y + mh / 2f, ClientSize.Width * 0.42f, 0.10f);
            Pen2.TextC(g, Pen2.Ellipsis(g, main, fm, ClientSize.Width - 40), fm,
                Color.White, new RectangleF(20, y, ClientSize.Width - 40, mh + 4));

            if (!string.IsNullOrEmpty(_next))
            {
                Pen2.TextC(g, Pen2.Ellipsis(g, _next, fn, ClientSize.Width - 40), fn,
                    Color.FromArgb(130, 210, 220, 235),
                    new RectangleF(20, y + mh + 6, ClientSize.Width - 40, fn.Height + 6));
            }
        }
    }
}
