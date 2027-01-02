// 本地收藏 → 平台歌单：先把「我喜欢（本地收藏）」通过网易云官方导入接口生成一张公开歌单，
// 再把歌单链接交给 QQ 音乐 / 酷狗 / 汽水的官方「导入外部歌单」入口；同时提供复制歌曲清单备用。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MVPlayerNative.Core;
using MVPlayerNative.Platforms;

namespace MVPlayerNative.UI
{
    internal sealed partial class MainForm
    {
        private bool _importBusy;
        private string _importStatus = "";
        private string _importError = "";
        private string _importLink = "";
        private string _importName = "";
        private string _importPlaylistId = "";
        private string _importForSig = "";
        private CancellationTokenSource _importCts;

        private static string FavoritesSignature(Settings st)
        {
            if (st == null || st.Favorites == null) return "";
            var sb = new StringBuilder();
            sb.Append(st.Favorites.Count);
            for (int i = 0; i < st.Favorites.Count; i++)
            {
                var s = st.Favorites[i];
                if (s != null) sb.Append('|').Append(s.Key);
            }
            return sb.ToString();
        }

        private void OpenPlaylistImportDialog()
        {
            if (St == null || St.Favorites == null || St.Favorites.Count == 0)
            {
                Toast("本地收藏还没有歌曲，先点喜欢收藏几首");
                return;
            }
            string sig = FavoritesSignature(St);
            if (!_importBusy && _importForSig != sig)
            {
                _importForSig = sig;
                _importLink = "";
                _importName = "";
                _importPlaylistId = "";
                _importError = "";
                _importStatus = "";
            }
            ModeMenuOpen = false;
            UserMenu = false;
            Panel = PanelKind.Import;
            _lastPanelKind = PanelKind.Import;
            _paintSig = null;
            Invalidate();
        }

        private async void StartNetEasePlaylistImport()
        {
            if (_importBusy) return;
            if (St == null || St.Favorites == null || St.Favorites.Count == 0)
            {
                Toast("本地收藏还没有歌曲");
                return;
            }
            var acc = St.GetAccount(Src.NetEase);
            if (acc == null || !acc.Logged)
            {
                Toast("请先登录网易云音乐");
                return;
            }
            var prov = Agg.Get(Src.NetEase) as IPlaylistImportProvider;
            if (prov == null)
            {
                _importError = "网易云插件还没有提供歌单导入能力（platform-ne.dll 需要更新）";
                _importStatus = _importError;
                Invalidate();
                return;
            }

            var snapshot = new List<Song>(St.Favorites);
            string name = "MVPlayer 本地收藏 " + DateTime.Now.ToString("MM-dd HH:mm:ss");
            _importForSig = FavoritesSignature(St);
            _importBusy = true;
            _importLink = "";
            _importName = "";
            _importPlaylistId = "";
            _importError = "";
            _importStatus = "正在准备导入…";
            if (_importCts != null) { try { _importCts.Cancel(); } catch { } }
            _importCts = new CancellationTokenSource();
            CancellationToken ct = _importCts.Token;
            _paintSig = null;
            Invalidate();

            try
            {
                var res = await prov.ImportPlaylistAsync(name, snapshot, delegate(string msg)
                {
                    if (string.IsNullOrEmpty(msg)) return;
                    SafeInvoke(delegate
                    {
                        if (_importBusy) { _importStatus = msg; Invalidate(); }
                    });
                }, ct);
                if (IsDisposed) return;
                if (res != null && res.Success)
                {
                    _importLink = res.PlaylistUrl ?? "";
                    _importName = string.IsNullOrEmpty(res.PlaylistName) ? name : res.PlaylistName;
                    _importPlaylistId = res.PlaylistId ?? "";
                    _importStatus = string.IsNullOrEmpty(res.Message) ? "网易云歌单已生成" : res.Message;
                    _importError = "";
                    Log.Info("[import] 网易云歌单已生成：" + _importName + " " + _importLink);
                    Toast("网易云歌单已生成，复制链接即可导入其他平台");
                }
                else
                {
                    _importError = (res != null && !string.IsNullOrEmpty(res.Message)) ? res.Message : "网易云歌单生成失败";
                    _importStatus = _importError;
                    Log.Warn("[import] 网易云歌单导入失败：" + _importError);
                    Toast("网易云歌单生成失败");
                }
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed) { _importError = "已取消"; _importStatus = _importError; }
            }
            catch (Exception ex)
            {
                Log.Warn("[import] 网易云歌单导入异常：" + ex.Message);
                if (!IsDisposed) { _importError = "导入异常：" + ex.Message; _importStatus = _importError; }
            }
            finally
            {
                _importBusy = false;
                _paintSig = null;
                if (!IsDisposed) Invalidate();
            }
        }

        private void CopyImportLink()
        {
            if (string.IsNullOrEmpty(_importLink))
            {
                Toast("还没有生成网易云歌单");
                return;
            }
            try
            {
                Clipboard.SetText(_importLink);
                Toast("已复制网易云歌单链接");
            }
            catch (Exception ex)
            {
                Toast("复制失败：" + ex.Message);
            }
        }

        private void OpenImportPlaylist()
        {
            if (string.IsNullOrEmpty(_importLink)) return;
            try
            {
                System.Diagnostics.Process.Start(_importLink);
            }
            catch (Exception ex)
            {
                Log.Warn("[import] 打开网易云歌单失败：" + ex.Message);
                try { Clipboard.SetText(_importLink); } catch { }
                Toast("打不开浏览器，歌单链接已复制");
            }
        }

        private void CopyImportSongList()
        {
            if (St == null || St.Favorites == null || St.Favorites.Count == 0)
            {
                Toast("本地收藏是空的");
                return;
            }
            var lines = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Song s in St.Favorites)
            {
                if (s == null) continue;
                string nm = (s.Name ?? "").Trim();
                if (nm.Length == 0) continue;
                string ar = (s.Artists != null && s.Artists.Count > 0) ? s.ArtistText : "";
                if (ar == "未知歌手") ar = "";
                if (!seen.Add(nm + "\u0001" + ar)) continue;
                lines.Add(ar.Length > 0 ? nm + " - " + ar : nm);
            }
            try
            {
                Clipboard.SetText(string.Join("\r\n", lines.ToArray()));
                Toast("已复制 " + lines.Count + " 首歌曲清单");
            }
            catch (Exception ex)
            {
                Toast("复制失败：" + ex.Message);
            }
        }

        private void PaintImportButton(Graphics g, Rectangle b, string label, bool primary, bool enabled, Action onClick)
        {
            bool hov = enabled && Hover(b);
            if (primary)
            {
                Pen2.FillRound(g, b, b.Height / 2, Theme.Alpha(Theme.AccentNow, enabled ? (hov ? 235 : 190) : 60));
                Pen2.TextC(g, label, Pen2.Ui(11.5f, FontStyle.Bold), enabled ? Color.White : Theme.TextFaint, b);
            }
            else
            {
                Pen2.FillRound(g, b, b.Height / 2, Theme.Alpha(Color.White, enabled ? (hov ? 16 : 10) : 4));
                Pen2.StrokeRound(g, b, b.Height / 2, Theme.Alpha(Color.White, enabled ? (hov ? 48 : 28) : 14), 1f);
                Pen2.TextC(g, label, Pen2.Ui(11f, FontStyle.Bold), enabled ? (hov ? Theme.Text : Theme.TextSoft) : Theme.TextFaint, b);
            }
            if (enabled && onClick != null) AddHit(b, onClick, label);
        }

        private static void DrawImportWrapped(Graphics g, string text, Font font, Color color, float x, float y,
            float width, int maxLines, float lineH)
        {
            if (string.IsNullOrEmpty(text)) return;
            int start = 0;
            for (int line = 0; line < maxLines && start < text.Length; line++)
            {
                int len = 1;
                while (start + len < text.Length)
                {
                    string probe = text.Substring(start, len + 1);
                    if (g.MeasureString(probe, font).Width > width) break;
                    len++;
                }
                string seg;
                if (line == maxLines - 1 && start + len < text.Length)
                    seg = Pen2.Ellipsis(g, text.Substring(start), font, width);
                else
                    seg = text.Substring(start, len);
                Pen2.Text(g, seg, font, color, x, y + line * lineH);
                start += len;
                if (seg.EndsWith("…")) break;
            }
        }

        private void PaintPlaylistImportModal(Graphics g)
        {
            float t = (float)Ease.OutBack((float)Math.Max(0, Math.Min(1, PanelT)));
            int W = VW, H = VH;
            int mw = Math.Min(780, W - 64);
            int mh = Math.Min(540, H - 44);
            float mx = W / 2f - mw / 2f;
            float my = H / 2f - mh / 2f;
            var r = new Rectangle((int)mx, (int)(my + (1 - t) * 24), mw, mh);

            g.FillRectangle(Pen2.B(Theme.Black((int)(PanelT * 160))), 0, 0, W, H);
            AddHit(new Rectangle(0, 0, W, H), delegate { Panel = PanelKind.None; }, null, CursorKind.Default);

            Pen2.Shadow(g, r, 20, 150, 8);
            bool imGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightIm = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color imTint = lightIm
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.36f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.30f);
                imGlass = PaintGlassSurface(g, "modal", r, 20, imTint, 0f,
                    lightIm ? 0.55f : 0.40f, Math.Max(0.08f, Math.Min(1f, (float)PanelT)));
            }
            if (!imGlass) Pen2.FillRound(g, r, 20, Theme.SurfaceElevated);
            Pen2.StrokeRound(g, r, 20, Theme.Line, 1f);
            AddHit(r, delegate { }, null, CursorKind.Default);

            Pen2.Text(g, "导入本地收藏到平台", Pen2.Ui(18f, FontStyle.Bold), Theme.Text, r.X + 26, r.Y + 20);
            Pen2.Text(g, "先把「我喜欢」生成一张网易云公开歌单，再把链接导入 QQ 音乐、酷狗和汽水",
                Pen2.Ui(11.5f), Theme.TextDim, r.X + 26, r.Y + 49);

            var closeR = new Rectangle(r.Right - 44, r.Y + 18, 28, 28);
            if (Hover(closeR)) Pen2.FillRound(g, closeR, 14, Theme.Alpha(Color.White, 12));
            Pen2.TextC(g, "×", Pen2.Ui(15f), Hover(closeR) ? Theme.Text : Theme.TextDim, closeR);
            AddHit(closeR, delegate { Panel = PanelKind.None; }, "关闭");

            int pad = 24;
            int gap = 16;
            int colW = (mw - pad * 2 - gap) / 2;
            int top = r.Y + 84;
            int colH = mh - 84 - 42;
            var left = new Rectangle(r.X + pad, top, colW, colH);
            var right = new Rectangle(left.Right + gap, top, colW, colH);
            PaintImportNeCard(g, left);
            PaintImportOtherCard(g, right);

            Pen2.Text(g, "提示：平台按歌名 + 歌手匹配，版权缺失或下架的歌曲可能被跳过。",
                Pen2.Ui(10f), Theme.TextFaint, r.X + pad + 2, r.Bottom - 27);
        }

        private void PaintImportNeCard(Graphics g, Rectangle card)
        {
            Color brand = Theme.SourceColor(Src.NetEase);
            bool neCardGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightNc = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color ncTint = lightNc
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.40f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.34f);
                neCardGlass = PaintGlassSurface(g, "card", card, 14, ncTint, 0f, lightNc ? 0.60f : 0.46f, 0.92f);
            }
            if (!neCardGlass) Pen2.FillRound(g, card, 14, Theme.Card);
            Pen2.StrokeRound(g, card, 14, Theme.Alpha(brand, 72), 1f);

            int x = card.X + 16;
            int y = card.Y + 14;
            int cw = card.Width - 32;
            Pen2.Text(g, "① 生成网易云公开歌单", Pen2.Ui(13f, FontStyle.Bold), Theme.Text, x, y);
            var acc = St == null ? null : St.GetAccount(Src.NetEase);
            bool logged = acc != null && acc.Logged;
            FillBadge(g, new Rectangle(card.Right - 16 - 58, card.Y + 12, 58, 20),
                logged ? "已登录" : "未登录", logged ? brand : Theme.TextFaint);

            y += 30;
            Pen2.Text(g, "使用网易云官方「导入外部歌单」能力", Pen2.Ui(11f), Theme.TextSub, x, y);
            y += 18;
            Pen2.Text(g, "按歌名 + 歌手自动匹配，生成一张公开歌单。", Pen2.Ui(11f), Theme.TextSub, x, y);
            y += 26;
            Pen2.Text(g, "本地收藏 " + (St != null && St.Favorites != null ? St.Favorites.Count : 0) + " 首 · 自动去重后再导入",
                Pen2.Ui(10.5f), Theme.TextDim, x, y);

            int sy = y + 24;
            int syMax = card.Bottom - 68;
            if (_importBusy)
            {
                float ang = (float)((Time * 300) % 360);
                var gs = g.Save();
                try
                {
                    g.TranslateTransform(x + 10f, sy + 12f);
                    g.RotateTransform(ang);
                    using (var pen = new Pen(Theme.AccentNow, 2f))
                    {
                        pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                        g.DrawArc(pen, -7, -7, 14, 14, 0, 260);
                    }
                }
                finally { g.Restore(gs); }
                Pen2.Text(g, Pen2.Ellipsis(g, string.IsNullOrEmpty(_importStatus) ? "正在生成歌单…" : _importStatus,
                        Pen2.Ui(11.5f), cw - 30),
                    Pen2.Ui(11.5f), Theme.TextSoft, x + 28, sy + 3);
                DrawImportWrapped(g, "正在匹配歌曲并写入你的网易云歌单，完成后会自动显示可复制的链接。",
                    Pen2.Ui(10.5f), Theme.TextDim, x, sy + 28, cw, 2, 16f);
                AddHit(new Rectangle(x, sy, cw, Math.Max(40, syMax - sy)), delegate { }, null, CursorKind.Default);
            }
            else if (!string.IsNullOrEmpty(_importLink))
            {
                Pen2.Text(g, "✓", Pen2.Ui(13f, FontStyle.Bold), Theme.AccentNow, x, sy - 1);
                Pen2.Text(g, "歌单已生成", Pen2.Ui(12f, FontStyle.Bold), Theme.Text, x + 20, sy - 1);
                Pen2.Text(g, Pen2.Ellipsis(g, _importName, Pen2.Ui(10.5f), cw - 20),
                    Pen2.Ui(10.5f), Theme.TextDim, x, sy + 20);

                var linkBox = new Rectangle(x, sy + 44, cw, 34);
                Pen2.FillRound(g, linkBox, 9, Theme.Alpha(Color.White, 7));
                Pen2.StrokeRound(g, linkBox, 9, Theme.Alpha(Color.White, 22), 1f);
                Pen2.Text(g, Pen2.Ellipsis(g, _importLink, Pen2.Ui(10.5f), cw - 20),
                    Pen2.Ui(10.5f), Theme.TextSoft, x + 10, sy + 54);

                int bw = (cw - 8) / 2;
                var copyB = new Rectangle(x, sy + 88, bw, 30);
                var openB = new Rectangle(x + bw + 8, sy + 88, bw, 30);
                PaintImportButton(g, copyB, "复制链接", true, true, CopyImportLink);
                PaintImportButton(g, openB, "打开歌单", false, true, OpenImportPlaylist);
                if (sy + 124 < syMax)
                    Pen2.Text(g, "复制链接后，打开右侧对应平台的导入入口粘贴。",
                        Pen2.Ui(10f), Theme.TextFaint, x, sy + 128);
                AddHit(new Rectangle(x, sy, cw, Math.Max(40, syMax - sy)), delegate { }, null, CursorKind.Default);
            }
            else if (!string.IsNullOrEmpty(_importError))
            {
                Pen2.Text(g, "! ", Pen2.Ui(13f, FontStyle.Bold), Theme.DangerText, x, sy - 1);
                Pen2.Text(g, "生成失败", Pen2.Ui(12f, FontStyle.Bold), Theme.DangerText, x + 16, sy - 1);
                DrawImportWrapped(g, _importError, Pen2.Ui(10.5f), Theme.TextSub, x, sy + 22, cw, 4, 16f);
                AddHit(new Rectangle(x, sy, cw, Math.Max(40, syMax - sy)), delegate { }, null, CursorKind.Default);
            }
            else
            {
                string hint = logged
                    ? "点击下方按钮，把本地收藏生成一张公开歌单。"
                    : "需要先登录网易云音乐，才能通过官方导入接口生成歌单。";
                DrawImportWrapped(g, hint, Pen2.Ui(10.5f), Theme.TextDim, x, sy + 2, cw, 3, 16f);
                AddHit(new Rectangle(x, sy, cw, Math.Max(40, syMax - sy)), delegate { }, null, CursorKind.Default);
            }

            var action = new Rectangle(x, card.Bottom - 52, cw, 36);
            if (!logged)
                PaintImportButton(g, action, "去登录网易云", true, !_importBusy, delegate { TogglePanel(PanelKind.Login); });
            else if (_importBusy)
                PaintImportButton(g, action, "正在生成歌单…", true, false, null);
            else
                PaintImportButton(g, action, string.IsNullOrEmpty(_importLink) ? "生成网易云歌单" : "重新生成一张歌单",
                    true, true, delegate { StartNetEasePlaylistImport(); });
        }

        private void PaintImportOtherCard(Graphics g, Rectangle card)
        {
            bool otherCardGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightOc = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color ocTint = lightOc
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.40f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.34f);
                otherCardGlass = PaintGlassSurface(g, "card", card, 14, ocTint, 0f, lightOc ? 0.60f : 0.46f, 0.92f);
            }
            if (!otherCardGlass) Pen2.FillRound(g, card, 14, Theme.Card);
            Pen2.StrokeRound(g, card, 14, Theme.Alpha(Color.White, 26), 1f);

            int x = card.X + 16;
            int y = card.Y + 14;
            int cw = card.Width - 32;
            Pen2.Text(g, "② 导入到其他平台", Pen2.Ui(13f, FontStyle.Bold), Theme.Text, x, y);
            y += 30;
            Pen2.Text(g, "复制生成好的网易云歌单链接，在各平台 App 的", Pen2.Ui(11f), Theme.TextSub, x, y);
            y += 18;
            Pen2.Text(g, "「导入外部歌单 / 导入歌单」入口粘贴即可。", Pen2.Ui(11f), Theme.TextSub, x, y);

            y += 24;
            string[] srcs = { Src.QQ, Src.Kugou, Src.Qishui };
            string[] names = { "QQ 音乐", "酷狗音乐", "汽水音乐" };
            string[] glyphs = { "Q", "酷", "汽" };
            string[] hows = {
                "我的 → 自建歌单 → 导入外部歌单",
                "我的 → 导入歌单 → 粘贴歌单链接",
                "我的 → 导入外部歌单 → 粘贴网易云链接"
            };
            for (int i = 0; i < srcs.Length; i++)
            {
                var row = new Rectangle(x, y, cw, 58);
                Color brand = Theme.SourceColor(srcs[i]);
                Pen2.FillRound(g, row, 10, Theme.Alpha(Color.White, 5));
                var icon = new Rectangle(x + 8, y + 13, 30, 30);
                Pen2.FillRound(g, icon, 9, Theme.Alpha(brand, 42));
                Pen2.TextC(g, glyphs[i], Pen2.Ui(11f, FontStyle.Bold), brand, icon);
                Pen2.Text(g, names[i], Pen2.Ui(11.5f, FontStyle.Bold), brand, x + 46, y + 12);
                Pen2.Text(g, Pen2.Ellipsis(g, hows[i], Pen2.Ui(10f), cw - 46 - 52),
                    Pen2.Ui(10f), Theme.TextDim, x + 46, y + 32);

                var copyB = new Rectangle(row.Right - 48, y + 17, 42, 24);
                bool canCopy = !string.IsNullOrEmpty(_importLink);
                PaintImportButton(g, copyB, "复制", false, canCopy, CopyImportLink);
                y += 62;
            }

            int copyListY = card.Bottom - 52;
            if (!string.IsNullOrEmpty(_importLink) && copyListY - y > 16)
            {
                Pen2.Text(g, "每行右侧「复制」都会复制同一个网易云歌单链接。",
                    Pen2.Ui(9.5f), Theme.TextFaint, x, y + 4);
            }
            var listB = new Rectangle(x, copyListY, cw, 36);
            PaintImportButton(g, listB, "复制歌曲清单（文字导入备用）", false, true, CopyImportSongList);
        }
    }
}
