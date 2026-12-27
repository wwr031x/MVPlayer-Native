// UpdateLogForm.cs - 应用内「更新日志 / 公告」弹窗（独立模态遮罩窗体，不依赖主窗自绘管线）。
// 离线时显示 ChangelogData 内置内容；联网后自动合并 GitHub Releases 的正式更新说明。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    internal enum UpdateLogAction { None, Check, Install }

    internal sealed class UpdateLogForm : Form
    {
        private readonly string _pendingVersion;
        private readonly string _statusLine;
        private readonly string _preloadedVersion;
        private readonly string _preloadedNotes;

        private ChangelogEntry[] _remoteEntries;
        private int _remoteState; // 0=正在同步 1=已同步 2=同步失败
        private readonly List<ChangelogEntry> _displayEntries = new List<ChangelogEntry>();

        // 文本折行结果缓存到布局对象里，OnPaint 不再做 MeasureString；解决打开/滚动时每帧
        // 对整页中文重新逐字 MeasureString 导致界面卡死的问题。
        private sealed class AnnouncementLayout
        {
            public AppAnnouncement Ann;
            public List<string> BodyLines;
            public float Height;
            public float TagW;
            public string Title;
        }

        private sealed class WrappedLine
        {
            public ChangelogLine Line;
            public List<string> Lines;
        }

        private sealed class EntryLayout
        {
            public ChangelogEntry Entry;
            public string PillText;
            public float PillW;
            public string Title;
            public float Height;
            public List<WrappedLine> Wrapped;
        }

        private List<AnnouncementLayout> _annLayouts = new List<AnnouncementLayout>();
        private List<EntryLayout> _entryLayouts = new List<EntryLayout>();

        private float _scroll;
        private float _maxScroll;
        private float _contentH;
        private RectangleF _card;
        private RectangleF _scrollRect;
        private RectangleF _btnPrimary;
        private RectangleF _btnSecondary;
        private RectangleF _btnClose;
        private int _hover = -1; // 0=主按钮 1=次按钮 2=关闭

        private Font _fTitle;
        private Font _fSub;
        private Font _fSection;
        private Font _fTag;
        private Font _fCardTitle;
        private Font _fBody;
        private Font _fVer;
        private Font _fDate;
        private Font _fEntryTitle;
        private Font _fHeading;
        private Font _fButton;
        private Font _fSmall;
        private Font _fClose;

        // 与主窗一致的整窗等比缩放：本窗体覆盖主窗大小，因此也按 1024×640 基准缩放卡片与字体。
        private const float UiDesignW = 1024f;
        private const float UiDesignH = 640f;
        private float _uiScale = 1f;
        private int _vw = 1024, _vh = 640;

        // 远端 Release 列表短缓存：同一会话重复打开公告栏不再重新拉取/重新排版。
        private static List<ReleaseInfo> _releaseCache;
        private static DateTime _releaseCacheAt = DateTime.MinValue;
        private const double ReleaseCacheSeconds = 180;

        private Point ToLogical(Point p)
        {
            return new Point((int)Math.Round(p.X / _uiScale), (int)Math.Round(p.Y / _uiScale));
        }

        // 入场过渡：只让卡片做 14px 上滑，不再对整个全屏半透明窗体做 Opacity 动画
        //（全屏 layered window 每帧改透明度会强制整窗合成，打开时特别卡）。
        private float _anim;
        private Timer _animTimer;
        private const float RestOpacity = 0.94f;

        public UpdateLogAction Action = UpdateLogAction.None;

        private UpdateLogForm(string pendingVersion, string statusLine, string preloadedVersion, string preloadedNotes)
        {
            _pendingVersion = pendingVersion ?? "";
            _statusLine = statusLine ?? "";
            _preloadedVersion = preloadedVersion ?? "";
            _preloadedNotes = preloadedNotes ?? "";

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            // 和 OnboardingGuide 保持一致：整窗半透明压暗主界面，卡片与文字不透明绘制
            BackColor = Color.FromArgb(8, 10, 15);
            Opacity = RestOpacity;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            ClientSize = new Size(900, 650);
            _animTimer = new Timer();
            _animTimer.Interval = 15;
            _animTimer.Tick += delegate
            {
                _anim = Math.Min(1f, _anim + 0.16f);
                InvalidateCard();
                if (_anim >= 1f) { _animTimer.Stop(); }
            };
            Shown += delegate
            {
                _anim = 0f;
                if (_animTimer != null) _animTimer.Start();
            };
            FormClosed += delegate
            {
                try { if (_animTimer != null) { _animTimer.Stop(); _animTimer.Dispose(); _animTimer = null; } } catch { }
            };
        }

        public static UpdateLogAction OpenDialog(MainForm owner, string pendingVersion, string statusLine,
            string preloadedVersion, string preloadedNotes)
        {
            bool suspended = false;
            try
            {
                if (owner != null && !owner.IsDisposed)
                {
                    owner.SuspendRenderForModal();
                    suspended = true;
                }
                using (var dlg = new UpdateLogForm(pendingVersion, statusLine, preloadedVersion, preloadedNotes))
                {
                    dlg.ShowDialog(owner);
                    return dlg.Action;
                }
            }
            catch (Exception ex)
            {
                Log.Error("更新日志窗口打开失败", ex);
                return UpdateLogAction.None;
            }
            finally
            {
                if (suspended && owner != null && !owner.IsDisposed)
                {
                    try { owner.ResumeRenderForModal(); } catch { }
                }
            }
        }

        private string PrimaryText()
        {
            return _pendingVersion.Length > 0 ? "立即更新 v" + _pendingVersion : "检查更新";
        }

        private string SecondaryText()
        {
            return _pendingVersion.Length > 0 ? "稍后" : "关闭";
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (Owner != null)
                Bounds = Owner.Bounds;
            else
                Bounds = Screen.FromControl(this).WorkingArea;

            float cwPx = ClientSize.Width;
            float chPx = ClientSize.Height;
            float s = Math.Min(cwPx / UiDesignW, chPx / UiDesignH);
            if (s < 0.5f) s = 0.5f;
            if (s > 4f) s = 4f;
            s = (float)Math.Round(s, 3);
            if (s < 0.5f) s = 0.5f;
            _uiScale = s;
            _vw = Math.Max(1, (int)Math.Round(cwPx / s));
            _vh = Math.Max(1, (int)Math.Round(chPx / s));
            float cw = _vw;
            float ch = _vh;
            float w = Math.Min(780f, Math.Max(480f, cw - 56f));
            float h = Math.Min(620f, Math.Max(380f, ch - 44f));
            if (w > cw) w = cw;
            if (h > ch) h = ch;
            _card = new RectangleF((cw - w) / 2f, (ch - h) / 2f, w, h);

            _fTitle = Pen2.Ui(21f, FontStyle.Bold);
            _fSub = Pen2.Ui(10.5f);
            _fSection = Pen2.Ui(12.5f, FontStyle.Bold);
            _fTag = Pen2.Ui(9.5f, FontStyle.Bold);
            _fCardTitle = Pen2.Ui(13f, FontStyle.Bold);
            _fBody = Pen2.Ui(11.5f);
            _fVer = Pen2.Ui(10f, FontStyle.Bold);
            _fDate = Pen2.Ui(10f);
            _fEntryTitle = Pen2.Ui(13f, FontStyle.Bold);
            _fHeading = Pen2.Ui(11.5f, FontStyle.Bold);
            _fButton = Pen2.Ui(12f, FontStyle.Bold);
            _fSmall = Pen2.Ui(10f);
            _fClose = Pen2.Ui(16f);

            LayoutRectangles();
            RebuildEntries();
            RebuildLayout();
        }

        private void LayoutRectangles()
        {
            _btnClose = new RectangleF(_card.Right - 48f, _card.Top + 22f, 30f, 30f);
            float footerTop = _card.Bottom - 74f;
            float scrollTop = _card.Top + 110f;
            _scrollRect = new RectangleF(_card.Left + 30f, scrollTop,
                _card.Width - 60f - 10f, Math.Max(80f, footerTop - scrollTop - 10f));

            float btnH = 36f;
            float pw = Math.Max(126f, MeasureText(PrimaryText(), _fButton) + 44f);
            _btnPrimary = new RectangleF(_card.Right - 30f - pw, footerTop + 16f, pw, btnH);
            _btnSecondary = new RectangleF(_btnPrimary.Left - 12f - 88f, footerTop + 16f, 88f, btnH);
        }

        private float MeasureText(string s, Font f)
        {
            try
            {
                using (Graphics g = CreateGraphics())
                    return Pen2.Measure(g, s ?? "", f).Width;
            }
            catch { return (s ?? "").Length * 12f; }
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                List<ReleaseInfo> list = null;
                if (_releaseCache != null && (DateTime.UtcNow - _releaseCacheAt).TotalSeconds < ReleaseCacheSeconds)
                {
                    list = _releaseCache;
                }
                else
                {
                    list = await Task.Run(delegate
                    {
                        return UpdateService.GetReleasesAsync(8, 15);
                    });
                    _releaseCache = list;
                    _releaseCacheAt = DateTime.UtcNow;
                }
                if (IsDisposed) return;
                _remoteEntries = BuildRemoteEntries(list);
                _remoteState = 1;
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                _remoteEntries = null;
                _remoteState = 2;
                Log.Warn("[update] 同步 GitHub 更新日志失败，已显示内置日志：" + ex.Message);
            }
            if (!IsDisposed)
            {
                float ratio = _maxScroll > 1f ? _scroll / _maxScroll : 0f;
                RebuildEntries();
                RebuildLayout();
                if (_maxScroll > 1f) _scroll = Math.Max(0f, Math.Min(_maxScroll, ratio * _maxScroll));
                InvalidateScrollArea();
            }
        }

        // 注意：本窗体所有字体/画刷都来自 Pen2 的全局缓存，绝不能在这里 Dispose，
        // 否则主窗下一帧继续复用同一 Font 时会抛 ArgumentException 导致整页绘制失败。
        // ---------------- 数据合并 ----------------

        private void RebuildEntries()
        {
            _displayEntries.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (_remoteEntries != null)
            {
                for (int i = 0; i < _remoteEntries.Length; i++)
                {
                    ChangelogEntry re = _remoteEntries[i];
                    if (re == null || string.IsNullOrEmpty(re.Version) || seen.Contains(re.Version)) continue;
                    _displayEntries.Add(re);
                    seen.Add(re.Version);
                }
            }
            else if (_preloadedVersion.Length > 0 && _preloadedNotes.Length > 0
                     && UpdateService.Compare(_preloadedVersion, AppInfo.Version) > 0)
            {
                var pre = new ReleaseInfo();
                pre.Version = _preloadedVersion;
                pre.Tag = "v" + _preloadedVersion;
                pre.Name = "MVPlayer Native v" + _preloadedVersion;
                pre.Notes = _preloadedNotes;
                ChangelogEntry pe = ParseReleaseEntry(pre);
                if (pe != null && !seen.Contains(pe.Version))
                {
                    _displayEntries.Add(pe);
                    seen.Add(pe.Version);
                }
            }

            for (int i = 0; i < ChangelogData.Entries.Length; i++)
            {
                ChangelogEntry le = ChangelogData.Entries[i];
                if (le == null || string.IsNullOrEmpty(le.Version) || seen.Contains(le.Version)) continue;
                _displayEntries.Add(le);
                seen.Add(le.Version);
            }

            _displayEntries.Sort(delegate(ChangelogEntry a, ChangelogEntry b)
            {
                return -UpdateService.Compare(a.Version, b.Version);
            });
        }

        private static ChangelogEntry[] BuildRemoteEntries(List<ReleaseInfo> releases)
        {
            var list = new List<ChangelogEntry>();
            if (releases != null)
            {
                for (int i = 0; i < releases.Count; i++)
                {
                    ChangelogEntry e = ParseReleaseEntry(releases[i]);
                    if (e != null) list.Add(e);
                }
            }
            return list.ToArray();
        }

        private static ChangelogEntry ParseReleaseEntry(ReleaseInfo r)
        {
            if (r == null) return null;
            string ver = UpdateService.NormalizeVersion(r.Tag);
            if (string.IsNullOrEmpty(ver)) ver = UpdateService.NormalizeVersion(r.Name);
            if (string.IsNullOrEmpty(ver)) ver = UpdateService.NormalizeVersion(r.Version);
            if (string.IsNullOrEmpty(ver)) return null;

            List<ChangelogLine> lines = ParseReleaseNotes(r.Notes);
            if (lines.Count == 0) return null;

            var e = new ChangelogEntry();
            e.Version = ver;
            e.Date = FormatDate(r.PublishedAt);
            e.Title = CleanReleaseTitle(r.Name);
            if (string.IsNullOrEmpty(e.Title)) e.Title = "版本更新";
            e.Lines = lines;
            return e;
        }

        private static string CleanReleaseTitle(string raw)
        {
            string t = CleanInline(raw);
            if (string.IsNullOrEmpty(t)) return "";
            t = Regex.Replace(t, @"^MVPlayer(\s+Native)?\s*", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"^v?\d+(\.\d+)+\s*", "", RegexOptions.IgnoreCase);
            return t.Trim();
        }

        private static string FormatDate(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            DateTime dt;
            if (DateTime.TryParse(raw, out dt)) return dt.ToString("yyyy-MM-dd");
            return raw.Length >= 10 ? raw.Substring(0, 10) : raw;
        }

        // 把 Release 的 Markdown 正文压成适合弹窗显示的短行：保留 ### 小标题和列表项，
        // 过滤安装说明 / 校验 / 表格 / 引用等与“更新内容”无关的段落。
        private static List<ChangelogLine> ParseReleaseNotes(string notes)
        {
            var lines = new List<ChangelogLine>();
            if (string.IsNullOrEmpty(notes)) return lines;

            string[] rawLines = notes.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            bool skipSection = false;
            bool inCode = false;
            int count = 0;

            for (int i = 0; i < rawLines.Length; i++)
            {
                string raw = rawLines[i] ?? "";
                string line = raw.Trim();
                if (line.StartsWith("```", StringComparison.Ordinal))
                {
                    inCode = !inCode;
                    continue;
                }
                if (inCode || line.Length == 0) continue;

                if (line.StartsWith("#", StringComparison.Ordinal))
                {
                    string h = CleanInline(line.TrimStart('#').Trim());
                    if (line.StartsWith("### ", StringComparison.Ordinal))
                    {
                        if (h.IndexOf("下载", StringComparison.Ordinal) >= 0
                            || h.IndexOf("安装包", StringComparison.Ordinal) >= 0
                            || h.IndexOf("文件校验", StringComparison.Ordinal) >= 0)
                        {
                            skipSection = true;
                            continue;
                        }
                        skipSection = false;
                        if (h.Length > 0 && count < 45)
                        {
                            lines.Add(new ChangelogLine(false, h));
                            count++;
                        }
                    }
                    else
                    {
                        // ## 版本大标题 / # 标题已经由版本胶囊展示，不重复显示
                        skipSection = false;
                    }
                    continue;
                }

                if (skipSection) continue;
                if (line.StartsWith(">", StringComparison.Ordinal)) continue;
                if (line.StartsWith("|", StringComparison.Ordinal)) continue;
                if (line.StartsWith("---", StringComparison.Ordinal)) continue;

                bool bullet = false;
                string text = line;
                if (line.StartsWith("- ", StringComparison.Ordinal)
                    || line.StartsWith("* ", StringComparison.Ordinal)
                    || line.StartsWith("+ ", StringComparison.Ordinal))
                {
                    bullet = true;
                    text = line.Substring(2);
                }
                else
                {
                    int dot = line.IndexOf(". ", StringComparison.Ordinal);
                    if (dot > 0 && dot <= 2 && IsDigitsOnly(line.Substring(0, dot)))
                    {
                        bullet = true;
                        text = line.Substring(dot + 2);
                    }
                }

                text = CleanInline(text);
                if (text.Length == 0) continue;
                if (count >= 45) break;
                lines.Add(new ChangelogLine(bullet, text));
                count++;
            }
            return lines;
        }

        private static bool IsDigitsOnly(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
                if (s[i] < '0' || s[i] > '9') return false;
            return true;
        }

        private static string CleanInline(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("**", "").Replace("__", "").Replace("`", "");
            s = Regex.Replace(s, @"\[([^\]]+)\]\([^\)]+\)", "$1");
            s = s.Replace("&nbsp;", " ").Replace("&amp;", "&").Replace("&gt;", ">").Replace("&lt;", "<");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        // ---------------- 预排版 ----------------

        private void RebuildLayout()
        {
            if (_fTitle == null || _scrollRect.Width <= 0f) return;
            Graphics mg = null;
            try { mg = CreateGraphics(); }
            catch { mg = null; }
            if (mg == null) return;
            try
            {
                mg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                BuildLayoutWith(mg);
            }
            finally { try { mg.Dispose(); } catch { } }
        }

        private void BuildLayoutWith(Graphics mg)
        {
            float x = _scrollRect.Left;
            float w = _scrollRect.Width - 2f;

            var anns = new List<AnnouncementLayout>();
            for (int i = 0; i < ChangelogData.Announcements.Length; i++)
            {
                AppAnnouncement ann = ChangelogData.Announcements[i];
                var al = new AnnouncementLayout();
                al.Ann = ann;
                al.BodyLines = WrapText(mg, ann.Body ?? "", _fBody, w - 32f);
                al.Height = 78f + al.BodyLines.Count * 20f;
                al.TagW = Math.Max(44f, Pen2.Measure(mg, ann.Tag ?? "公告", _fTag).Width + 18f);
                al.Title = Pen2.Ellipsis(mg, ann.Title ?? "", _fCardTitle, w - 32f);
                anns.Add(al);
            }
            _annLayouts = anns;

            float h = 26f; // "官方公告" 标题
            for (int i = 0; i < anns.Count; i++) h += anns[i].Height + 12f;
            h += 2f + 16f + 28f; // 分隔线 + "版本更新日志" 标题

            var entries = new List<EntryLayout>();
            for (int i = 0; i < _displayEntries.Count; i++)
            {
                ChangelogEntry entry = _displayEntries[i];
                var el = new EntryLayout();
                el.Entry = entry;
                bool current = entry.Version == AppInfo.Version;
                el.PillText = "v" + entry.Version + (current ? " · 当前" : "");
                el.PillW = Math.Max(54f, Pen2.Measure(mg, el.PillText, _fVer).Width + 22f);
                float dateW = 78f;
                float titleMaxW = Math.Max(80f, w - el.PillW - 12f - dateW - 8f);
                el.Title = Pen2.Ellipsis(mg, entry.Title ?? "", _fEntryTitle, titleMaxW);

                var wrapped = new List<WrappedLine>();
                float eh = 32f;
                if (entry.Lines != null)
                {
                    for (int k = 0; k < entry.Lines.Count; k++)
                    {
                        ChangelogLine ln = entry.Lines[k];
                        if (ln == null) continue;
                        var wl = new WrappedLine();
                        wl.Line = ln;
                        wl.Lines = WrapText(mg, ln.Text ?? "",
                            ln.Bullet ? _fBody : _fHeading,
                            ln.Bullet ? w - 18f : w - 4f);
                        wrapped.Add(wl);
                        if (!ln.Bullet) eh += 4f + wl.Lines.Count * 22f + 2f;
                        else eh += wl.Lines.Count * 20f + 2f;
                    }
                }
                eh += 10f + 16f;
                el.Wrapped = wrapped;
                el.Height = eh;
                entries.Add(el);
                h += eh;
            }
            _entryLayouts = entries;
            _contentH = h;
            _maxScroll = Math.Max(0f, _contentH - _scrollRect.Height);
            if (_scroll > _maxScroll) _scroll = _maxScroll;
            if (_scroll < 0f) _scroll = 0f;
        }

        // ---------------- 绘制 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            if (_uiScale != 1f) g.ScaleTransform(_uiScale, _uiScale);
            // 入场时卡片从下方 14px 缓动滑入；命中区用最终位置，0.18s 内几乎无感
            if (_anim < 0.999f)
            {
                float at = Ease.OutCubic(_anim);
                g.TranslateTransform(0f, (1f - at) * 14f);
            }

            // 卡片投影
            for (int i = 8; i >= 1; i--)
            {
                RectangleF sh = RectangleF.Inflate(_card, i * 1.6f, i * 1.6f);
                using (GraphicsPath p = Rounded(sh, 18f + i))
                using (Pen pen = new Pen(Color.FromArgb(10, 0, 0, 0), 2f))
                    g.DrawPath(pen, p);
            }
            using (GraphicsPath cardPath = Rounded(_card, 18f))
            using (SolidBrush cb = new SolidBrush(Color.FromArgb(18, 21, 27)))
                g.FillPath(cb, cardPath);
            using (GraphicsPath cardPath = Rounded(_card, 18f))
            using (Pen border = new Pen(Color.FromArgb(58, 255, 255, 255), 1f))
                g.DrawPath(border, cardPath);

            // 头部
            Pen2.FillRound(g, new RectangleF(_card.Left + 30f, _card.Top + 28f, 34f, 4f), 2f, Theme.AccentNow);
            Pen2.Text(g, "更新日志 / 公告", _fTitle, Theme.Text, _card.Left + 30f, _card.Top + 40f);
            string sub = AppInfo.Product + " · " + AppInfo.Channel + " v" + AppInfo.Version + " · 启动时自动检查 GitHub 更新";
            Pen2.Text(g, Pen2.Ellipsis(g, sub, _fSub, _card.Width - 140f), _fSub, Theme.TextDim,
                _card.Left + 31f, _card.Top + 78f);

            bool hovClose = _hover == 2;
            if (hovClose) Pen2.FillRound(g, _btnClose, 9f, Theme.Alpha(Color.White, 18));
            Pen2.TextC(g, "×", _fClose, hovClose ? Theme.Text : Theme.TextDim, _btnClose);

            // 滚动区域
            GraphicsState clipState = g.Save();
            g.SetClip(_scrollRect);

            float x = _scrollRect.Left;
            float w = _scrollRect.Width - 2f;
            float top = _scrollRect.Top - _scroll;
            float y = top;

            Pen2.Text(g, "官方公告", _fSection, Theme.Text, x, y);
            Pen2.TextR(g, "ANNOUNCEMENT", _fSmall, Theme.TextFaint,
                new RectangleF(x, y + 1f, w, 18f));
            y += 26f;

            for (int i = 0; i < _annLayouts.Count; i++)
            {
                AnnouncementLayout al = _annLayouts[i];
                PaintAnnouncementCard(g, new RectangleF(x, y, w, al.Height), al, i == 0);
                y += al.Height + 12f;
            }

            y += 2f;
            Pen2.Line(g, x, y, x + w, y, Theme.LineSoft);
            y += 16f;

            Pen2.Text(g, "版本更新日志", _fSection, Theme.Text, x, y);
            string syncText;
            Color syncColor;
            if (_remoteState == 0)
            {
                syncText = "正在同步 GitHub 最新说明…";
                syncColor = Theme.AccentNow;
            }
            else if (_remoteState == 1)
            {
                syncText = "已同步 GitHub Releases";
                syncColor = Theme.TextDim;
            }
            else
            {
                syncText = "当前显示内置日志";
                syncColor = Theme.TextDim;
            }
            Pen2.TextR(g, syncText, _fSmall, syncColor, new RectangleF(x, y + 1f, w, 18f));
            y += 28f;

            for (int i = 0; i < _entryLayouts.Count; i++)
                PaintChangelogEntry(g, _entryLayouts[i], x, ref y, w);

            g.Restore(clipState);

            // 滚动条
            if (_maxScroll > 1f)
            {
                float trackX = _scrollRect.Right + 7f;
                float thumbH = Math.Max(36f, _scrollRect.Height * (_scrollRect.Height / Math.Max(_scrollRect.Height, _contentH)));
                float thumbY = _scrollRect.Top + (_scrollRect.Height - thumbH) * (_scroll / _maxScroll);
                Pen2.FillRound(g, new RectangleF(trackX, _scrollRect.Top, 3f, _scrollRect.Height), 1.5f,
                    Theme.Alpha(Color.White, 12));
                Pen2.FillRound(g, new RectangleF(trackX, thumbY, 3f, thumbH), 1.5f,
                    Theme.Alpha(Theme.AccentNow, 150));
            }

            // 底栏
            float footerTop = _card.Bottom - 74f;
            Pen2.Line(g, _card.Left + 30f, footerTop, _card.Right - 30f, footerTop, Theme.LineSoft);
            float statusMaxW = Math.Max(60f, _btnSecondary.Left - 18f - (_card.Left + 30f));
            Color statusColor = _statusLine.StartsWith("发现新版本", StringComparison.Ordinal)
                ? Theme.AccentNow : Theme.TextDim;
            Pen2.Text(g, Pen2.Ellipsis(g, _statusLine, _fSmall, statusMaxW), _fSmall, statusColor,
                _card.Left + 30f, footerTop + 27f);

            Color primaryBg = _hover == 0 ? Pen2.Lerp(Theme.AccentNow, Color.White, 0.12f) : Theme.AccentNow;
            Pen2.FillRound(g, _btnPrimary, 18f, primaryBg);
            Pen2.TextC(g, PrimaryText(), _fButton, Theme.OnAccent, _btnPrimary);

            Pen2.FillRound(g, _btnSecondary, 18f, Theme.Alpha(Color.White, _hover == 1 ? 18 : 9));
            Pen2.StrokeRound(g, _btnSecondary, 18f, Theme.Alpha(Color.White, _hover == 1 ? 56 : 26), 1f);
            Pen2.TextC(g, SecondaryText(), _fButton, _hover == 1 ? Theme.Text : Theme.TextSoft, _btnSecondary);
        }

        private void PaintAnnouncementCard(Graphics g, RectangleF r, AnnouncementLayout al, bool latest)
        {
            AppAnnouncement ann = al.Ann;
            Pen2.FillRound(g, r, 14f, Theme.Alpha(Color.White, latest ? 10 : 6));
            Pen2.StrokeRound(g, r, 14f,
                latest ? Theme.Alpha(Theme.AccentNow, 70) : Theme.Alpha(Color.White, 20), 1f);

            float px = r.X + 16f;
            float py = r.Y + 14f;

            string tag = ann.Tag ?? "公告";
            var tagR = new RectangleF(px, py, al.TagW, 20f);
            Pen2.FillRound(g, tagR, 10f, Theme.Alpha(Theme.AccentNow, 36));
            Pen2.TextC(g, tag, _fTag, Theme.AccentNow, tagR);
            if (!string.IsNullOrEmpty(ann.Date))
                Pen2.TextR(g, ann.Date, _fDate, Theme.TextDim, new RectangleF(r.Right - 100f, py + 3f, 84f, 16f));
            py += 26f;

            Pen2.Text(g, al.Title, _fCardTitle, Theme.Text, px, py);
            py += 24f;

            for (int i = 0; i < al.BodyLines.Count; i++)
                Pen2.Text(g, al.BodyLines[i], _fBody, Theme.TextSoft, px, py + i * 20f);
        }

        private void PaintChangelogEntry(Graphics g, EntryLayout el, float x, ref float y, float w)
        {
            ChangelogEntry entry = el.Entry;
            bool current = entry.Version == AppInfo.Version;
            var pill = new RectangleF(x, y + 1f, el.PillW, 22f);
            Pen2.FillRound(g, pill, 11f, current ? Theme.Alpha(Theme.AccentNow, 42) : Theme.Alpha(Color.White, 10));
            Pen2.TextC(g, el.PillText, _fVer, current ? Theme.AccentNow : Theme.TextSoft, pill);

            float dateW = 78f;
            float titleX = x + el.PillW + 12f;
            Pen2.Text(g, el.Title, _fEntryTitle, Theme.Text, titleX, y + 2f);
            if (!string.IsNullOrEmpty(entry.Date))
                Pen2.TextR(g, entry.Date, _fDate, Theme.TextDim, new RectangleF(x + w - dateW, y + 4f, dateW, 18f));
            y += 32f;

            for (int i = 0; i < el.Wrapped.Count; i++)
            {
                WrappedLine wl = el.Wrapped[i];
                ChangelogLine ln = wl.Line;
                if (!ln.Bullet)
                {
                    y += 4f;
                    for (int k = 0; k < wl.Lines.Count; k++)
                    {
                        Pen2.Text(g, wl.Lines[k], _fHeading, Theme.TextSoft, x, y);
                        y += 22f;
                    }
                    y += 2f;
                }
                else
                {
                    g.FillEllipse(Pen2.B(Theme.Alpha(Theme.AccentNow, 190)), x + 4f, y + 8f, 4f, 4f);
                    for (int k = 0; k < wl.Lines.Count; k++)
                    {
                        Pen2.Text(g, wl.Lines[k], _fBody, Theme.TextSoft, x + 16f, y);
                        y += 20f;
                    }
                    y += 2f;
                }
            }
            y += 10f;
            Pen2.Line(g, x, y, x + w, y, Theme.LineSoft);
            y += 16f;
        }

        // ---------------- 局部刷新 ----------------

        private void InvalidateLogical(RectangleF r)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            float s = _uiScale > 0f ? _uiScale : 1f;
            int x = (int)Math.Floor(r.X * s) - 2;
            int y = (int)Math.Floor(r.Y * s) - 2;
            int w = (int)Math.Ceiling(r.Width * s) + 4;
            int h = (int)Math.Ceiling(r.Height * s) + 4;
            Invalidate(new Rectangle(x, y, w, h));
        }

        private void InvalidateCard()
        {
            InvalidateLogical(RectangleF.Inflate(_card, 24f, 24f));
        }

        private void InvalidateScrollArea()
        {
            InvalidateLogical(new RectangleF(_scrollRect.X - 2f, _scrollRect.Y - 2f,
                _scrollRect.Width + 22f, _scrollRect.Height + 4f));
        }

        private void InvalidateButtons()
        {
            float x = Math.Min(_btnSecondary.X, _btnClose.X) - 4f;
            float y = Math.Min(_btnSecondary.Y, _btnClose.Y) - 4f;
            float r = Math.Max(_btnPrimary.Right, _btnClose.Right) + 4f;
            float b = Math.Max(_btnSecondary.Bottom, _btnClose.Bottom) + 4f;
            InvalidateLogical(new RectangleF(x, y, r - x, b - y));
        }

        // ---------------- 交互 ----------------

        private int HitButton(Point p)
        {
            if (_btnPrimary.Contains(p.X, p.Y)) return 0;
            if (_btnSecondary.Contains(p.X, p.Y)) return 1;
            if (_btnClose.Contains(p.X, p.Y)) return 2;
            return -1;
        }

        private void TriggerPrimary()
        {
            Action = _pendingVersion.Length > 0 ? UpdateLogAction.Install : UpdateLogAction.Check;
            Close();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hov = HitButton(ToLogical(e.Location));
            if (hov != _hover)
            {
                _hover = hov;
                InvalidateButtons();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != -1)
            {
                _hover = -1;
                InvalidateButtons();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Point lp = ToLogical(e.Location);
            if (_btnClose.Contains(lp.X, lp.Y))
            {
                Action = UpdateLogAction.None;
                Close();
                return;
            }
            if (_btnPrimary.Contains(lp.X, lp.Y))
            {
                TriggerPrimary();
                return;
            }
            if (_btnSecondary.Contains(lp.X, lp.Y))
            {
                Action = UpdateLogAction.None;
                Close();
                return;
            }
            if (!_card.Contains(lp.X, lp.Y))
            {
                Action = UpdateLogAction.None;
                Close();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_maxScroll <= 0f) return;
            _scroll -= e.Delta * 0.55f;
            if (_scroll < 0f) _scroll = 0f;
            if (_scroll > _maxScroll) _scroll = _maxScroll;
            InvalidateScrollArea();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                Action = UpdateLogAction.None;
                Close();
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                TriggerPrimary();
                e.Handled = true;
                return;
            }

            float step = 0f;
            if (e.KeyCode == Keys.Down) step = 56f;
            else if (e.KeyCode == Keys.Up) step = -56f;
            else if (e.KeyCode == Keys.PageDown) step = _scrollRect.Height * 0.85f;
            else if (e.KeyCode == Keys.PageUp) step = -_scrollRect.Height * 0.85f;
            else if (e.KeyCode == Keys.Home) { _scroll = 0f; InvalidateScrollArea(); e.Handled = true; return; }
            else if (e.KeyCode == Keys.End) { _scroll = _maxScroll; InvalidateScrollArea(); e.Handled = true; return; }
            else return;

            _scroll += step;
            if (_scroll < 0f) _scroll = 0f;
            if (_scroll > _maxScroll) _scroll = _maxScroll;
            InvalidateScrollArea();
            e.Handled = true;
        }

        // ---------------- 文本换行（中文按字、英文按词，二分测宽避免逐字 MeasureString） ----------------

        private static List<string> WrapText(Graphics g, string text, Font font, float maxW)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(text)) return lines;
            if (maxW < 24f) maxW = 24f;

            string[] paras = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int p = 0; p < paras.Length; p++)
                WrapParagraph(g, paras[p], font, maxW, lines);
            return lines;
        }

        private static string JoinUnits(List<string> units, int start, int endInclusive)
        {
            var sb = new StringBuilder();
            for (int i = start; i <= endInclusive; i++) sb.Append(units[i]);
            return sb.ToString();
        }

        private static void WrapParagraph(Graphics g, string text, Font font, float maxW, List<string> lines)
        {
            if (string.IsNullOrEmpty(text)) return;

            // 快速路径：按字符宽度粗估，明显放得下就不调用 MeasureString。
            float est = 0f;
            float hh = font.Height;
            for (int i = 0; i < text.Length; i++)
                est += text[i] > 0x2E80 ? hh : hh * 0.56f;
            if (est < maxW * 0.9f)
            {
                string compact = Regex.Replace(text, @"\s+", " ").Trim();
                if (compact.Length > 0) lines.Add(compact);
                return;
            }

            var units = new List<string>();
            int idx = 0;
            while (idx < text.Length)
            {
                char c = text[idx];
                if (char.IsWhiteSpace(c))
                {
                    if (units.Count > 0 && units[units.Count - 1] != " ") units.Add(" ");
                    idx++;
                    continue;
                }
                string unit;
                if (c >= 0x2E80)
                {
                    unit = c.ToString();
                    idx++;
                }
                else
                {
                    int s = idx;
                    while (idx < text.Length && !char.IsWhiteSpace(text[idx]) && text[idx] < 0x2E80) idx++;
                    unit = text.Substring(s, idx - s);
                }
                units.Add(unit);
            }

            int start = 0;
            while (start < units.Count)
            {
                while (start < units.Count && units[start] == " ") start++;
                if (start >= units.Count) break;

                int lo = start, hi = units.Count - 1, best = start;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1;
                    string cand = JoinUnits(units, start, mid).TrimEnd();
                    if (Pen2.Measure(g, cand, font).Width <= maxW)
                    {
                        best = mid;
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }
                string line = JoinUnits(units, start, best).TrimEnd();
                if (line.Length > 0) lines.Add(line);
                start = best + 1;
            }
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