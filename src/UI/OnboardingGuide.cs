// 首次启动新手引导：独立的模态遮罩窗体，不依赖主窗自绘管线，
// 避免和 DeepSeek 正在改的 Paint/Panels 产生并发冲突。
// 进度只写一个小 JSON（%LOCALAPPDATA%\MVPlayerNative\onboarding.json），
// 不碰 settings.json，避免破坏账号/cookie 等嵌套结构。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    internal static class OnboardingGuide
    {
        private const string FileName = "onboarding.json";
        private const int Version = 1;

        public static string FilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MVPlayerNative", FileName);
            }
        }

        public static bool IsDone()
        {
            try
            {
                if (!File.Exists(FilePath)) return false;
                string t = File.ReadAllText(FilePath);
                return t.IndexOf("\"done\"", StringComparison.Ordinal) >= 0
                    && t.IndexOf("true", StringComparison.Ordinal) >= 0;
            }
            catch { return false; }
        }

        public static void MarkDone()
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(FilePath, "{\"done\":true,\"version\":" + Version + "}");
            }
            catch (Exception ex) { Log.Error("新手引导标记写入失败", ex); }
        }

        /// <summary>主窗构造后调用：延迟 1.2s 再弹，避开启动加载高峰。</summary>
        public static void MaybeStart(MainForm form)
        {
            if (form == null || IsDone()) return;
            Timer t = new Timer();
            t.Interval = 1200;
            t.Tick += delegate(object s, EventArgs e)
            {
                t.Stop();
                t.Dispose();
                try
                {
                    if (form.IsDisposed || form.Disposing) return;
                    if (IsDone()) return;
                    using (GuideForm dlg = new GuideForm())
                        dlg.ShowDialog(form);
                    MarkDone();
                }
                catch (Exception ex) { Log.Error("新手引导启动失败", ex); }
            };
            t.Start();
        }

        /// <summary>供设置/关于页“重新观看”入口调用（后续接入按钮）。</summary>
        public static void Show(MainForm owner)
        {
            try
            {
                using (GuideForm dlg = new GuideForm())
                    dlg.ShowDialog(owner);
                MarkDone();
            }
            catch (Exception ex) { Log.Error("新手引导打开失败", ex); }
        }
    }

    internal sealed class GuideForm : Form
    {
        private readonly string[] _titles;
        private readonly string[] _bodies;
        private int _step;

        private Button _btnSkip;
        private Button _btnPrev;
        private Button _btnNext;

        private Font _fTitle;
        private Font _fBody;
        private Font _fSmall;

        private RectangleF _card;
        private float _uiScale = 1f;
        private int _vw = 1024, _vh = 640;

        public GuideForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            // 用整体半透明压暗主窗（TransparencyKey 会让圆角抗锯齿出现洋红毛边）；
            // 卡片和按钮仍为不透明绘制，92% 透明度下文字清晰。
            BackColor = Color.FromArgb(8, 10, 15);
            Opacity = 0.94;
            DoubleBuffered = true;
            ClientSize = new Size(900, 600);

            _titles = new string[]
            {
                "欢迎使用 MVPlayer",
                "搜索与播放",
                "3D 舞台与逐字歌词",
                "歌单、队列与收藏",
                "个性化与小工具"
            };
            _bodies = new string[]
            {
                "这是一款本地优先的音乐播放器，支持网易云、QQ 音乐、酷狗、汽水等平台登录与歌单同步。"
                + "所有播放、歌词与歌单数据都保存在本机，先花半分钟了解几个核心操作。",

                "在顶部搜索歌名、歌手或歌单，双击歌曲即可播放。底部播放条支持暂停、切歌、进度拖动、"
                + "音量与播放模式切换；拖动进度条时会实时预览。",

                "播放页默认是 3D 舞台：透视封面、节拍光效、悬浮倒影与逐字歌词。鼠标左右移动可轻微转动封面，"
                + "节拍来临时光晕和歌词会跟着呼吸。设置里还能切换其他可视化模式。",

                "左侧歌单架、播放队列和收藏随时切换；登录后云端歌单自动同步，受限歌曲会有角标提示。"
                + "播放页右侧抽屉可以快速查看队列与歌词。播放到队列末尾时按 Ctrl+I 开启无限听歌，"
                + "会根据你的收藏和最近播放自动续歌。",

                "设置中可调整音质、十段均衡、主题、桌面歌词、插件与启动行为。"
                + "如果以后想再看一遍引导，可删除数据目录下的 onboarding.json，或在设置里重新打开。"
            };

            BuildButtons();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (Owner != null)
            {
                Bounds = Owner.Bounds;
            }
            else
            {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                Bounds = wa;
            }

            float cwPx = ClientSize.Width, chPx = ClientSize.Height;
            float s = Math.Min(cwPx / 1024f, chPx / 640f);
            if (s < 0.5f) s = 0.5f;
            if (s > 4f) s = 4f;
            s = (float)Math.Round(s, 3);
            if (s < 0.5f) s = 0.5f;
            _uiScale = s;
            _vw = Math.Max(1, (int)Math.Round(cwPx / s));
            _vh = Math.Max(1, (int)Math.Round(chPx / s));

            float w = 580f;
            float h = 330f;
            _card = new RectangleF((_vw - w) / 2f, (_vh - h) / 2f, w, h);

            _fTitle = Pen2.Ui(23f, FontStyle.Bold);
            _fBody = Pen2.Ui(14f, FontStyle.Regular);
            _fSmall = Pen2.Ui(12f, FontStyle.Regular);

            LayoutButtons();
            UpdateStep();
        }

        private void BuildButtons()
        {
            _btnSkip = MakeButton("跳过", false);
            _btnPrev = MakeButton("上一步", false);
            _btnNext = MakeButton("下一步", true);

            _btnSkip.Click += delegate { Close(); };
            _btnPrev.Click += delegate { if (_step > 0) { _step--; UpdateStep(); } };
            _btnNext.Click += delegate
            {
                if (_step >= _titles.Length - 1) Close();
                else { _step++; UpdateStep(); }
            };

            Controls.Add(_btnSkip);
            Controls.Add(_btnPrev);
            Controls.Add(_btnNext);

            CancelButton = _btnSkip;
        }

        private static Button MakeButton(string text, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.Font = Pen2.Ui(13f, FontStyle.Bold);
            b.Size = new Size(96, 36);
            b.Cursor = Cursors.Hand;
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            if (primary)
            {
                b.BackColor = Theme.AccentNow;
                b.ForeColor = Color.FromArgb(10, 14, 18);
                b.FlatAppearance.MouseOverBackColor = Color.FromArgb(120, 255, 236);
                b.FlatAppearance.MouseDownBackColor = Color.FromArgb(0, 210, 180);
            }
            else
            {
                b.BackColor = Color.FromArgb(28, 32, 40);
                b.ForeColor = Theme.TextSub;
                b.FlatAppearance.BorderColor = Color.FromArgb(58, 64, 76);
                b.FlatAppearance.MouseOverBackColor = Color.FromArgb(38, 44, 54);
                b.FlatAppearance.MouseDownBackColor = Color.FromArgb(24, 28, 35);
            }
            return b;
        }

        private void LayoutButtons()
        {
            // 按钮是真实 WinForms 子控件，不跟随 Graphics 缩放矩阵：位置/尺寸/字号手动按 _uiScale 放大。
            float s = _uiScale;
            int bw = Math.Max(1, (int)Math.Round(96f * s));
            int bh = Math.Max(1, (int)Math.Round(36f * s));
            Font bf = Pen2.Ui(13f * s, FontStyle.Bold);
            Button[] bs = { _btnSkip, _btnPrev, _btnNext };
            for (int i = 0; i < bs.Length; i++)
            {
                bs[i].Size = new Size(bw, bh);
                bs[i].Font = bf;
            }
            float right = _card.Right - 30f;
            float y = _card.Bottom - 58f;
            _btnNext.Location = new Point((int)Math.Round((right - 96f) * s), (int)Math.Round(y * s));
            _btnPrev.Location = new Point((int)Math.Round((right - 96f - 12f - 96f) * s), (int)Math.Round(y * s));
            _btnSkip.Location = new Point((int)Math.Round((_card.Left + 30f) * s), (int)Math.Round(y * s));
        }

        private void UpdateStep()
        {
            _btnPrev.Enabled = _step > 0;
            _btnPrev.BackColor = _step > 0 ? Color.FromArgb(28, 32, 40) : Color.FromArgb(22, 25, 31);
            _btnNext.Text = _step == _titles.Length - 1 ? "开始使用" : "下一步";
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            if (_uiScale != 1f) g.ScaleTransform(_uiScale, _uiScale);

            // 卡片投影（几层低透明度圆角矩形）
            for (int i = 8; i >= 1; i--)
            {
                RectangleF sh = RectangleF.Inflate(_card, i * 1.6f, i * 1.6f);
                using (GraphicsPath p = Rounded(sh, 18f + i))
                using (Pen pen = new Pen(Color.FromArgb(10, 0, 0, 0), 2f))
                    g.DrawPath(pen, p);
            }

            using (GraphicsPath card = Rounded(_card, 18f))
            using (SolidBrush cb = new SolidBrush(Theme.Card))
                g.FillPath(cb, card);
            using (GraphicsPath card = Rounded(_card, 18f))
            using (Pen border = new Pen(Color.FromArgb(52, 255, 255, 255), 1f))
                g.DrawPath(border, card);

            float tx = _card.Left + 34f;
            float tw = _card.Width - 68f;

            // 顶部强调条
            using (GraphicsPath bar = Rounded(new RectangleF(tx, _card.Top + 30f, 34f, 4f), 2f))
            using (SolidBrush ab = new SolidBrush(Theme.AccentNow))
                g.FillPath(ab, bar);

            // 标题
            using (SolidBrush tb = new SolidBrush(Theme.Text))
                g.DrawString(_titles[_step], _fTitle, tb, tx, _card.Top + 44f);

            // 右上角步骤计数
            string counter = (_step + 1) + " / " + _titles.Length;
            SizeF cs = g.MeasureString(counter, _fSmall);
            using (SolidBrush cb2 = new SolidBrush(Theme.TextFaint))
                g.DrawString(counter, _fSmall, cb2, _card.Right - 34f - cs.Width, _card.Top + 48f);

            // 正文（按 CJK 字 / 拉丁词换行）
            float bodyY = _card.Top + 92f;
            List<string> lines = WrapText(g, _bodies[_step], _fBody, tw);
            float lh = _fBody.GetHeight(g) + 7f;
            using (SolidBrush bb = new SolidBrush(Theme.TextSub))
            {
                for (int i = 0; i < lines.Count; i++)
                    g.DrawString(lines[i], _fBody, bb, tx, bodyY + i * lh);
            }

            // 底部圆点（水平居中，避开左下“跳过”按钮）
            float dotY = _card.Bottom - 40f;
            float dotTotalW = (_titles.Length - 1) * 18f + 14f;
            float dotX = _card.Left + (_card.Width - dotTotalW) / 2f;
            for (int i = 0; i < _titles.Length; i++)
            {
                bool on = i == _step;
                RectangleF dr = new RectangleF(dotX + i * 18f, dotY, on ? 14f : 7f, 7f);
                using (GraphicsPath dp = Rounded(dr, 3.5f))
                using (SolidBrush db = new SolidBrush(on ? Theme.AccentNow : Color.FromArgb(70, 80, 96)))
                    g.FillPath(db, dp);
            }
        }

        private static bool IsCjk(char c)
        {
            return c >= 0x4E00 && c <= 0x9FFF;
        }

        private static List<string> WrapText(Graphics g, string text, Font font, float maxW)
        {
            List<string> lines = new List<string>();
            string cur = "";
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    if (cur.Length > 0) cur += " ";
                    i++;
                    continue;
                }

                string unit;
                if (IsCjk(c))
                {
                    unit = c.ToString();
                    i++;
                }
                else
                {
                    int s = i;
                    while (i < text.Length && !char.IsWhiteSpace(text[i]) && !IsCjk(text[i])) i++;
                    unit = text.Substring(s, i - s);
                }

                string candidate = cur + unit;
                if (cur.Length > 0 && g.MeasureString(candidate, font).Width > maxW)
                {
                    lines.Add(cur.TrimEnd());
                    cur = unit;
                }
                else
                {
                    cur = candidate;
                }
            }
            if (cur.Length > 0) lines.Add(cur.TrimEnd());
            return lines;
        }

        private static GraphicsPath Rounded(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2f;
            if (rad <= 0.5f || d > r.Width || d > r.Height)
            {
                p.AddRectangle(r);
                p.CloseFigure();
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
