// 浮层面板：搜索下拉 / 右侧抽屉（队列·歌单架·预设·设置·调音台）/ 登录四宫格。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    internal sealed partial class MainForm
    {
        // v1.0.2 内置 3D 舞台保留；其余模式只来自当前安装的 MuseViz 插件。
        private static readonly string[] BuiltinPresetIds = { Stage3DPresetId };
        private static readonly string[] BuiltinPresetNames = { "3D 舞台" };
        private static readonly string[] BuiltinPresetHints = { "透视封面、悬浮倒影、节拍律动与逐字歌词" };
        public static string[] PresetIds = { Stage3DPresetId };
        public static string[] PresetNames = { "3D 舞台" };
        public static string[] PresetHints = { "透视封面、悬浮倒影、节拍律动与逐字歌词" };

        /// <summary>启动时合并内置 3D 舞台与插件提供的模式。</summary>
        public static void RefreshPresetsFromPlugins()
        {
            var ids = new List<string>();
            var names = new List<string>();
            var hints = new List<string>();
            for (int i = 0; i < BuiltinPresetIds.Length; i++)
            {
                ids.Add(BuiltinPresetIds[i]);
                names.Add(BuiltinPresetNames[i]);
                hints.Add(BuiltinPresetHints[i]);
            }
            try { MVPlayerNative.Core.PluginManager.CollectViz(ids, names, hints, null); }
            catch (Exception ex) { MVPlayerNative.Core.Log.Warn("[plugin] 收集可视化模式失败：" + ex.Message); }
            PresetIds = ids.ToArray();
            PresetNames = names.ToArray();
            PresetHints = hints.ToArray();
            MVPlayerNative.Core.Log.Info("[plugin] 可视化模式共 " + PresetIds.Length + " 个：" + string.Join(",", PresetIds));
        }
        

        private void PaintPanels(Graphics g)
        {
            if (Panel != PanelKind.None) _lastPanelKind = Panel;
            if (Panel == PanelKind.None && PanelT <= 0.005) return;
            PanelKind kind = Panel != PanelKind.None ? Panel : _lastPanelKind;

            bool wasSuppress = _suppressHits;
            if (Panel == PanelKind.None) _suppressHits = true;   // 关闭动画只画不收点击
            try
            {
                if (kind == PanelKind.Search) { PaintSearchDrop(g); return; }
                if (kind == PanelKind.Login) { PaintLoginModal(g); return; }
                if (kind == PanelKind.Import) { PaintPlaylistImportModal(g); return; }
                if (kind == PanelKind.None) return;
                PaintSideDrawer(g, kind);
            }
            finally { _suppressHits = wasSuppress; }
        }

        // ================= 搜索下拉 =================

        private void PaintSearchDrop(Graphics g)
        {
            // ── 照搬 JS #search-results：与搜索框同宽、max-height 420、padding 6、radius 14 ──
            var sr = SearchBoxRect;
            if (sr.Width < 60) return;
            int w = Math.Max(sr.Width, 420);   // 太窄的话缩略图/文本/徽标挤不下
            int x = sr.X;
            if (x + w > VW - 16) x = VW - w - 16;

            const float rowH = 52f;      // .sr-item: padding 8 + img 36 + padding 8
            float st = Ease.OutCubic(Ease.Clamp01((float)PanelT));
            bool plMode = _searchMode == 1;
            int totalCount = plMode ? PlaylistResults.Count : Results.Count;
            int shown = Math.Min(totalCount, 8);
            float h = 12 + (Searching ? 44 : 0) + (totalCount == 0 && !Searching ? 46 : shown * rowH) + 12;
            if (h > 420) h = 420;       // max-height: 420px
            var box = new Rectangle(x, sr.Bottom + 6 - (int)((1f - st) * 16f), w, (int)h);
            if (box.Bottom > VH - 20) box.Y = VH - 20 - box.Height;

            // 拦截底层点击（面板外）：只关结果浮层，不改变当前页面
            AddHit(new Rectangle(0, 0, VW, VH),
                delegate { Panel = PanelKind.None; }, null, CursorKind.Default);

            Pen2.Shadow(g, box, 14, 120, 5);
            bool dropGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightDrop = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color dropTint = lightDrop
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.38f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                dropGlass = PaintGlassSurface(g, "popover", box, 14, dropTint, 0f,
                    lightDrop ? 0.56f : 0.40f);
            }
            if (!dropGlass) Pen2.FillRound(g, box, 14, Theme.SurfaceElevated);   // 搜索浮层统一用 SurfaceElevated
            Pen2.StrokeRound(g, box, 14, Theme.Line, 1f);

            if (Searching)
            {
                float ang = (float)((Time * 300) % 360);
                var old = g.Transform;
                g.TranslateTransform(box.X + 30, box.Y + 30);
                g.RotateTransform(ang);
                using (var pen = new Pen(Theme.AccentNow, 2f)) { pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; g.DrawArc(pen, -7, -7, 14, 14, 0, 260); }
                g.Transform = old;
                Pen2.Text(g, plMode ? "正在四个平台搜索歌单…" : "正在四个平台搜索…", Pen2.Ui(12.5f), Theme.TextDim, box.X + 50, box.Y + 21);
                AddHit(box, delegate { }, null, CursorKind.Default);
                return;
            }

            if (plMode)
            {
                PaintPlaylistDrop(g, box);
                return;
            }

            if (Results.Count == 0)
            {
                Pen2.Text(g, "没有结果，换个关键词试试", Pen2.Ui(12.5f), Theme.TextDim, box.X + 20, box.Y + 22);
                AddHit(box, delegate { }, null, CursorKind.Default);
                return;
            }

            var listRect = new Rectangle(box.X + 6, box.Y + 6, box.Width - 12, box.Height - 12);
            // 先铺面板本身的兜底命中（吞掉空白处点击），再逐行 AddHit —— FindHit 倒序，
            // 后加的行会盖在上面，否则整块面板会把每一行都吃掉。
            AddHit(box, delegate { }, null, CursorKind.Default);
            g.SetClip(listRect);
            // 聚合搜索会给同一首歌在多平台各出一条；画的时候按「歌名+首位歌手」去重只显示一次，
            // 徽标组已经把平台都标出来了，重复行纯属噪声（JS 版就是合并成一条的）。
            var vis = new List<int>(Results.Count);
            var seenKey = new HashSet<string>();
            for (int vi2 = 0; vi2 < Results.Count; vi2++)
            {
                var sv2 = Results[vi2];
                if (sv2 == null) continue;
                string k2 = (sv2.Name ?? "") + "\u0001" + (sv2.Artists != null && sv2.Artists.Count > 0 ? sv2.Artists[0] : "");
                if (!seenKey.Add(k2)) continue;
                vis.Add(vi2);
            }
            int resultsVisible = Math.Max(1, (int)(listRect.Height / rowH));
            _resultsMaxScroll = Math.Max(0, vis.Count - resultsVisible);
            int start = (int)Math.Floor(ScrollResults);
            float off = (float)(ScrollResults - start) * rowH;
            HoverResult = -1;

            for (int vi = start; vi < vis.Count && vi < start + (int)(listRect.Height / rowH) + 2; vi++)
            {
                int i = vis[vi];
                var s = Results[i];
                var row = new Rectangle(listRect.X, (int)(listRect.Y + (vi - start) * rowH - off), listRect.Width, (int)rowH - 2);
                try
                {
                bool hov = Hover(row);
                if (hov) HoverResult = i;
                if (hov) Pen2.FillRound(g, row, 10, Theme.Alpha(Color.White, 18));   // hover: rgba(255,255,255,0.07)

                // .sr-item img —— 36x36、圆角 8、底色 #0b0f19
                var thumb = new Rectangle(row.X + 10, row.Y + 8, 36, 36);
                Image ci = s.CoverImage;
                try
                {
                    Pen2.FillRound(g, thumb, 8, Theme.Card);
                    if (ci != null && ci.Width > 0 && ci.Height > 0)
                    {
                        // 缩略图缓存：一次缩好反复用，避免每帧从大图 bicubic 缩放
                        Image sm = s.ThumbSmall;
                        if (sm == null)
                        {
                            try
                            {
                                int side = Math.Min(ci.Width, ci.Height);
                                int sx0 = (ci.Width - side) / 2, sy0 = (ci.Height - side) / 2;
                                var tb = new Bitmap(thumb.Width, thumb.Height,
                                    System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                                using (var tg = Graphics.FromImage(tb))
                                {
                                    tg.InterpolationMode = InterpolationMode.Bilinear;
                                    tg.PixelOffsetMode = PixelOffsetMode.Half;
                                    tg.DrawImage(ci, new Rectangle(0, 0, thumb.Width, thumb.Height),
                                        new Rectangle(sx0, sy0, side, side), GraphicsUnit.Pixel);
                                }
                                sm = tb;
                                s.ThumbSmall = sm;
                            }
                            catch { sm = null; }
                        }
                        if (sm != null) g.DrawImageUnscaled(sm, thumb.X, thumb.Y);
                    }
                }
                catch (Exception exThumb)
                {
                    MVPlayerNative.Core.Log.Warn("[sr] 缩略图失败 i=" + i + " " + exThumb.GetType().Name + " msg=" + exThumb.Message + " thumb=" + thumb + " img=" + (ci == null ? "null" : ci.Width + "x" + ci.Height));
                }

                // 右侧：VIP 徽标 + 来源徽标组（照搬 .sr-vip / .sr-src-group）
                int rightPad = row.Right - 10;
                if (s.Fee != 0 && rightPad - 32 > row.X + 60)
                {
                    var vip = new Rectangle(rightPad - 30, row.Y + 18, 30, 16);
                    Pen2.FillRound(g, vip, 4, Theme.Alpha(Theme.AccentNow, 40));
                    Pen2.StrokeRound(g, vip, 4, Theme.Alpha(Theme.AccentNow, 120), 1f);
                    Pen2.TextC(g, "VIP", Pen2.Ui(9.5f), Color.White, vip);
                    rightPad -= 36;
                }
                {
                    // .sr-src-group：同一首歌在多平台都有时，把所有来源都标出来（去重），从右往左排
                    var srcs = (s.AllSources != null && s.AllSources.Count > 0)
                        ? s.AllSources
                        : new List<string> { s.Source };
                    Font bf2 = Pen2.Ui(9f);
                    foreach (var srcOne in srcs)
                    {
                        string lab = Theme.SourceLabel(srcOne);
                        if (string.IsNullOrEmpty(lab)) lab = "?";
                        float lw2 = 0f;
                        try
                        {
                            var szm = g.MeasureString(lab, bf2);
                            lw2 = szm.Width + 10f;          // .sr-src: padding 1px 5px → 左右各 5
                        }
                        catch { }
                        // 按字符数兜底：中文 9px 字号实际约 12px/字，不能只给 34（会裁掉「网易云」的第三个字）
                        if (lw2 < lab.Length * 12f + 10f) lw2 = lab.Length * 12f + 10f;
                        if (lw2 > 90f) lw2 = 90f;
                        int bx2 = (int)(rightPad - lw2);
                        if (bx2 < row.X + 50) break;     // 放不下了就不再画
                        var badge = new Rectangle(bx2, row.Y + 18, (int)lw2, 16);
                        Color sc = Theme.SourceColor(srcOne);
                        Pen2.FillRound(g, badge, 4, Color.FromArgb(22, sc.R, sc.G, sc.B));
                        Pen2.StrokeRound(g, badge, 4, Color.FromArgb(102, sc.R, sc.G, sc.B), 1f);
                        Pen2.TextC(g, lab, Pen2.Ui(9f), sc, badge);
                        rightPad = bx2 - 3;              // .sr-src-group: gap 3px
                    }
                }

                // .sr-text —— 歌名 13px、副标题 11px（歌手 · 专辑）
                float tx = row.X + 57;
                float tw = Math.Max(60f, rightPad - 46 - tx);
                Pen2.Text(g, Pen2.Ellipsis(g, s.Name, Pen2.Ui(13f), tw),
                    Pen2.Ui(13f), hov ? Theme.Text : Theme.TextSoft, tx, row.Y + 9);
                Pen2.Text(g, Pen2.Ellipsis(g, s.ArtistText + (string.IsNullOrEmpty(s.Album) ? "" : " · " + s.Album),
                        Pen2.Ui(11f), tw),
                    Pen2.Ui(11f), Theme.TextDim, tx, row.Y + 28);

                var addB = new Rectangle(row.Right - 40, row.Y + 13, 26, 26);
                if (Hover(addB)) Pen2.FillRound(g, addB, 13, Theme.Alpha(Color.White, 14));
                Pen2.TextC(g, "＋", Pen2.Ui(12f), Theme.TextDim, addB);

                int idx = i;
                AddHit(row, delegate { RememberSearch(Query); PlayListAt(Results, idx, true, "搜索结果"); Panel = PanelKind.None; }, s.Name);
                AddHit(addB, delegate
                {
                    RememberSearch(Query);
                    Enqueue(new List<Song> { Results[idx] });
                }, "加入队列（同时记住本次搜索）");
                }
                catch (Exception exRow)
                {
                    MVPlayerNative.Core.Log.Warn("[sr] 行绘制失败 i=" + i + "：" + exRow.GetType().Name + " " + exRow.Message);
                }
            }
            g.ResetClip();
        }

        /// <summary>歌单搜索下拉的行绘制：36×36 封面 + 歌单名 + 创建者·曲目数 + 来源徽标；点行打开歌单曲目页。</summary>
        private void PaintPlaylistDrop(Graphics g, Rectangle box)
        {
            if (PlaylistResults.Count == 0)
            {
                Pen2.Text(g, "没有找到歌单，换个关键词试试", Pen2.Ui(12.5f), Theme.TextDim, box.X + 20, box.Y + 22);
                AddHit(box, delegate { }, null, CursorKind.Default);
                return;
            }
            const float rowH = 52f;
            var listRect = new Rectangle(box.X + 6, box.Y + 6, box.Width - 12, box.Height - 12);
            AddHit(box, delegate { }, null, CursorKind.Default);
            g.SetClip(listRect);
            int visible = Math.Max(1, (int)(listRect.Height / rowH));
            _resultsMaxScroll = Math.Max(0, PlaylistResults.Count - visible);
            if (ScrollResults > _resultsMaxScroll) ScrollResults = _resultsMaxScroll;
            int start = (int)Math.Floor(ScrollResults);
            float off = (float)(ScrollResults - start) * rowH;
            for (int i = start; i < PlaylistResults.Count && i < start + visible + 2; i++)
            {
                var pl = PlaylistResults[i];
                if (pl == null) continue;
                var row = new Rectangle(listRect.X, (int)(listRect.Y + (i - start) * rowH - off), listRect.Width, (int)rowH - 2);
                try
                {
                    bool hov = Hover(row);
                    if (hov) Pen2.FillRound(g, row, 10, Theme.Alpha(Color.White, 18));

                    // 封面 36×36 圆角 8
                    var thumb = new Rectangle(row.X + 10, row.Y + 8, 36, 36);
                    Pen2.FillRound(g, thumb, 8, Theme.Card);
                    Image ci = pl.CoverImage;
                    if (ci != null && ci.Width > 0 && ci.Height > 0)
                    {
                        try
                        {
                            int side = Math.Min(ci.Width, ci.Height);
                            int sx0 = (ci.Width - side) / 2, sy0 = (ci.Height - side) / 2;
                            var state = g.Save();
                            using (var clip = Pen2.RoundRect(thumb, 8f)) g.SetClip(clip, CombineMode.Intersect);
                            g.InterpolationMode = InterpolationMode.Bilinear;
                            g.PixelOffsetMode = PixelOffsetMode.Half;
                            g.DrawImage(ci, thumb, new Rectangle(sx0, sy0, side, side), GraphicsUnit.Pixel);
                            g.Restore(state);
                        }
                        catch { }
                    }

                    // 右侧：来源徽标组（跨平台同名歌单会合并多个来源）
                    int rightPad = row.Right - 10;
                    {
                        var srcs = (pl.AllSources != null && pl.AllSources.Count > 0)
                            ? pl.AllSources
                            : new List<string> { pl.Source };
                        Font bf2 = Pen2.Ui(9f);
                        foreach (var srcOne in srcs)
                        {
                            string lab = Theme.SourceLabel(srcOne);
                            if (string.IsNullOrEmpty(lab)) lab = "?";
                            float lw2 = 0f;
                            try { lw2 = g.MeasureString(lab, bf2).Width + 10f; } catch { }
                            if (lw2 < lab.Length * 12f + 10f) lw2 = lab.Length * 12f + 10f;
                            if (lw2 > 90f) lw2 = 90f;
                            int bx2 = (int)(rightPad - lw2);
                            if (bx2 < row.X + 50) break;
                            var badge = new Rectangle(bx2, row.Y + 18, (int)lw2, 16);
                            Color sc = Theme.SourceColor(srcOne);
                            Pen2.FillRound(g, badge, 4, Color.FromArgb(22, sc.R, sc.G, sc.B));
                            Pen2.StrokeRound(g, badge, 4, Color.FromArgb(102, sc.R, sc.G, sc.B), 1f);
                            Pen2.TextC(g, lab, Pen2.Ui(9f), sc, badge);
                            rightPad = bx2 - 3;
                        }
                    }

                    // 文本：歌单名 13px / 创建者 · N 首 11px
                    float tx = row.X + 57;
                    float tw = Math.Max(60f, rightPad - 10 - tx);
                    Pen2.Text(g, Pen2.Ellipsis(g, pl.Name, Pen2.Ui(13f), tw),
                        Pen2.Ui(13f), hov ? Theme.Text : Theme.TextSoft, tx, row.Y + 9);
                    string sub = (pl.Creator ?? "").Trim();
                    if (pl.TrackCount > 0) sub += (sub.Length > 0 ? " · " : "") + pl.TrackCount + " 首";
                    Pen2.Text(g, Pen2.Ellipsis(g, sub, Pen2.Ui(11f), tw),
                        Pen2.Ui(11f), Theme.TextDim, tx, row.Y + 28);

                    var plCap = pl;
                    AddHit(row, delegate
                    {
                        RememberSearch(Query);
                        Panel = PanelKind.None;
                        OpenShelfPlaylist(plCap);
                    }, (pl.Name ?? "歌单") + "（" + sub + "）");
                }
                catch (Exception exRow)
                {
                    MVPlayerNative.Core.Log.Warn("[sr] 歌单行绘制失败 i=" + i + "：" + exRow.GetType().Name + " " + exRow.Message);
                }
            }
            g.ResetClip();
        }

        private void PaintSideDrawer(Graphics g, PanelKind kind)
        {
            float t = (float)Ease.OutCubic(Math.Max(0, Math.Min(1, (float)PanelT)));
            if (kind == PanelKind.None) return;
            const int drawerW = 380;
            // 右侧抽屉只在「顶栏下方 ~ 播放条上方」之间展开，不再铺满全高盖住顶栏图标、
            // 半透明透出重影或压到进度条/播放控制；全屏时（无顶栏/播放条）才贴满整高。
            int top = _fullScreen ? 8 : Theme.TopBarH + 6;
            int bottom = _fullScreen ? VH - 8 : VH - Theme.PlayerH - Theme.PlayerBottomGap - 26;
            if (bottom - top < 200) bottom = VH - 8;
            float x = VW - drawerW * t;
            // 右边多画 18px 溢出屏幕外，只露左侧圆角，视觉上仍是贴右滑出的玻璃抽屉
            var r = new Rectangle((int)x, top, drawerW + 18, bottom - top);

            // 遮罩：只覆盖抽屉左侧的舞台区域（不抢顶栏与播放条），点击空白关闭；
            // 抽屉自身背后的画面保持原亮度，供玻璃面板采样折射。
            int maskW = Math.Max(0, (int)x);
            if (Panel != PanelKind.None)
            {
                AddDismissHit(new Rectangle(0, top, maskW, bottom - top), delegate { Panel = PanelKind.None; });
            }

            if (t < 0.02) return;

            // 抽屉遮罩：和安卓手机端右侧队列面板一样，背景同步压暗（0→120 随抽屉滑出淡入），
            // 让抽屉浮起来、滑入/滑出更明显；只压抽屉左侧舞台，不盖顶栏和播放条。
            int scA = (int)(t * 120f);
            if (scA > 0 && maskW > 0)
                using (var scBr = new SolidBrush(Color.FromArgb(scA, 0, 0, 0)))
                    g.FillRectangle(scBr, 0, top, maskW, bottom - top);

            // 抽屉空白处拦住底层点击（否则会点到被遮住的舞台按钮）
            var hitR = new Rectangle((int)x, top, drawerW, bottom - top);
            AddHit(hitR, delegate { }, null, CursorKind.Default);

            // 液态玻璃插件启用时抽屉本身也是玻璃面：采样背后的封面/首页内容做模糊+边缘折射；
            // 没有插件或关掉开关仍是原来的压暗渐变面板，保证任何主题下都能读干净。
            Pen2.Shadow(g, new Rectangle((int)x, top, drawerW, bottom - top), 18, 110, 6);
            var visRect = new Rectangle((int)x, top, drawerW, bottom - top);
            bool drawerGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightDrawer = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color drawerTint = lightDrawer
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.38f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                drawerGlass = PaintGlassSurface(g, "drawer", visRect, 18, drawerTint, 0f,
                    lightDrawer ? 0.52f : 0.42f);
                if (drawerGlass)
                    Pen2.StrokeRound(g, visRect, 18, Theme.White(lightDrawer ? 60 : 34), 1f);
            }
            if (!drawerGlass)
            {
                int bgA = St.Glass ? 238 : 252;
                // Pen2.RoundRect 是全局复用的缓存 GraphicsPath，不能 Dispose；用 Save/Restore 恢复裁剪区
                var clipPath = Pen2.RoundRect(visRect, 18);
                var gs = g.Save();
                try
                {
                    g.SetClip(clipPath, CombineMode.Intersect);
                    using (var lg = new LinearGradientBrush(visRect,
                               Color.FromArgb(bgA, Theme.BgLift.R, Theme.BgLift.G, Theme.BgLift.B),
                               Color.FromArgb(Math.Min(255, bgA + 4), Theme.Bg.R, Theme.Bg.G, Theme.Bg.B), 90f))
                        g.FillRectangle(lg, visRect);
                }
                finally { g.Restore(gs); }
            }
            Pen2.Line(g, r.X + 0.5f, top + 16, r.X + 0.5f, bottom - 16, Theme.Line);

            string title = "";
            switch (kind)
            {
                case PanelKind.Queue: title = "播放队列"; break;
                case PanelKind.Shelf: title = "歌单架"; break;
                case PanelKind.Preset: title = "可视化"; break;
                case PanelKind.Settings: title = "设置"; break;
                case PanelKind.Mixer: title = "调音台"; break;
                case PanelKind.Playlist: title = "歌单"; break;
                case PanelKind.Plugins: title = "插件"; break;
            }

            // 标题栏：标题与关闭按钮都在 52px 头部里垂直居中
            const int headH = 52;
            Pen2.TextL(g, title, Pen2.Ui(17f, FontStyle.Bold), Theme.Text,
                new RectangleF(r.X + 22, top, drawerW - 96, headH));
            var closeR = new Rectangle((int)x + drawerW - 46, top + 12, 28, 28);
            if (Hover(closeR)) Pen2.FillRound(g, closeR, 14, Theme.Alpha(Color.White, 12));
            Pen2.TextC(g, "×", Pen2.Ui(15f), Hover(closeR) ? Theme.Text : Theme.TextDim, closeR);
            AddHit(closeR, delegate { Panel = PanelKind.None; }, "关闭");
            Pen2.Line(g, r.X + 18, top + headH, r.X + drawerW - 18, top + headH, Theme.LineSoft);

            var body = new Rectangle((int)x + 18, top + headH + 12, drawerW - 36, r.Height - headH - 12 - 16);
            switch (kind)
            {
                case PanelKind.Queue: PaintQueueBody(g, body); break;
                case PanelKind.Shelf: PaintShelfBody(g, body); break;
                case PanelKind.Preset: PaintPresetBody(g, body); break;
                case PanelKind.Settings: PaintSettingsBody(g, body); break;
                case PanelKind.Mixer: PaintMixerBody(g, body); break;
                case PanelKind.Plugins: PaintPluginsBody(g, body); break;
            }
        }

        // ---- 队列 ----

        private void PaintQueueBody(Graphics g, Rectangle body)
        {
            string qmode = Queue.Count + " 首 · " + ModeLabel(St.Mode);
            float qmw = g.MeasureString(qmode, Pen2.Ui(11f)).Width + 18f;
            var qmodeB = new Rectangle(body.X, body.Y - 10, (int)Math.Min(qmw, body.Width - 86), 26);
            if (Hover(qmodeB)) Pen2.FillRound(g, qmodeB, 13, Theme.Alpha(Color.White, 12));
            Pen2.Text(g, Pen2.Ellipsis(g, qmode, Pen2.Ui(11f), qmodeB.Width - 12), Pen2.Ui(11f),
                Hover(qmodeB) ? Theme.TextSoft : Theme.TextDim, qmodeB.X + 4, body.Y - 4);
            AddHit(qmodeB, delegate { ToggleMode(); }, "点击切换播放模式（当前：" + ModeLabel(St.Mode) + "）");

            var clearB = new Rectangle(body.Right - 76, body.Y - 8, 76, 26);
            if (Hover(clearB)) Pen2.FillRound(g, clearB, 13, Theme.Alpha(Color.White, 10));
            Pen2.TextC(g, "清空", Pen2.Ui(11f), Theme.TextDim, clearB);
            AddHit(clearB, delegate { if (Queue.Count > 0) { Queue.Clear(); QueueIndex = -1; Toast("队列已清空"); } }, "清空队列");

            if (Queue.Count == 0)
            {
                Pen2.Text(g, "队列是空的", Pen2.Ui(12.5f), Theme.TextFaint, body.X + 6, body.Y + 40);
                return;
            }

            float rowH = 54;
            var listRect = new Rectangle(body.X, body.Y + 26, body.Width, body.Height - 26);
            int rows = Math.Max(1, (int)(listRect.Height / rowH));
            _queueVisibleRows = rows; // 供无限追加后滚到底部
            int start = (int)Math.Floor(ScrollQueue);
            float off = (float)(ScrollQueue - start) * rowH;
            g.SetClip(listRect);
            HoverQueue = -1;

            for (int i = start; i < Queue.Count && i < start + rows + 1; i++)
            {
                var s = Queue[i];
                if (s != null) KickRailSongCover(s);   // 队列面板可见行按需加载封面（滚动到哪加载到哪）
                var row = new Rectangle(listRect.X, (int)(listRect.Y + (i - start) * rowH - off), listRect.Width, (int)rowH - 4);
                bool cur = i == QueueIndex;
                bool hov = Hover(row);
                if (hov) HoverQueue = i;
                if (cur) Pen2.FillRound(g, row, 10, Theme.Alpha(Theme.AccentNow, 26));
                else if (hov) Pen2.FillRound(g, row, 10, Theme.Alpha(Color.White, 9));

                var cov = new Rectangle(row.X + 6, row.Y + 6, 34, 34);
                if (s.CoverImage != null)
                {
                    g.SetClip(Pen2.RoundRect(cov, 8), CombineMode.Intersect);
                    DrawCoverFill(g, s.CoverImage, cov);
                    g.ResetClip();
                    g.SetClip(listRect);
                }
                else
                {
                    Pen2.FillRound(g, cov, 8, Theme.Card);
                    Pen2.TextC(g, "♪", Pen2.Icon(13f), Theme.TextFaint, cov);
                }

                float tx = row.X + 50;
                float qFeeW = SongBadgeWidth(g, s, 13f);
                float qNameW = Math.Max(40f, row.Width - 100 - (qFeeW > 0f ? qFeeW + 6f : 0f));
                string qNameDisp = Pen2.Ellipsis(g, s.Name, Pen2.Ui(12.5f, FontStyle.Bold), qNameW);
                Pen2.Text(g, qNameDisp,
                    Pen2.Ui(12.5f, FontStyle.Bold), cur ? Theme.AccentNow : Theme.TextSoft, tx, row.Y + 8);
                if (qFeeW > 0f)
                {
                    float qNameActual = g.MeasureString(qNameDisp, Pen2.Ui(12.5f, FontStyle.Bold)).Width;
                    DrawSongBadge(g, tx + qNameActual + 6f, row.Y + 9f, s, 13f, 1f);
                }
                Pen2.Text(g, Pen2.Ellipsis(g, s.ArtistText, Pen2.Ui(10.5f), row.Width - 100),
                    Pen2.Ui(10.5f), Theme.TextDim, tx, row.Y + 28);

                var delB = new Rectangle(row.Right - 32, row.Y + 14, 24, 24);
                if (Hover(delB)) Pen2.FillRound(g, delB, 12, Theme.Alpha(Color.White, 14));
                Pen2.TextC(g, "×", Pen2.Ui(12f), Theme.TextFaint, delB);

                int idx = i;
                AddHit(row, delegate { PlayQueueAt(idx); }, s.Name);
                AddHit(delB, delegate
                {
                    if (idx < Queue.Count)
                    {
                        Song removed = Queue[idx];
                        Queue.RemoveAt(idx);
                        // 用户亲手从队列删歌 = 明确不喜欢：进入冷却，不再被无限模式推荐回来
                        try { MVPlayerNative.Player.LocalRecommender.OnDisliked(removed); } catch { }
                        if (QueueIndex > idx) QueueIndex--;
                        else if (QueueIndex == idx) { QueueIndex = Math.Min(idx, Queue.Count - 1); }
                    }
                }, "从队列移除");
            }
            g.ResetClip();
        }

        // ---- 歌单架 ----

        private void PaintShelfBody(Graphics g, Rectangle body)
        {
            if (Shelf.Count == 0)
            {
                Pen2.Text(g, "还没有歌单，先登录一个平台", Pen2.Ui(12.5f), Theme.TextFaint, body.X + 6, body.Y + 36);
                var b = new Rectangle(body.X + 6, body.Y + 68, 108, 34);
                Pen2.FillRound(g, b, 17, Theme.Alpha(Theme.AccentNow, 30));
                Pen2.TextC(g, "去登录", Pen2.Ui(12.5f, FontStyle.Bold), Theme.AccentNow, b);
                AddHit(b, delegate { TogglePanel(PanelKind.Login); }, "登录");
                return;
            }

            float rowH = 64;
            var listRect = new Rectangle(body.X, body.Y + 6, body.Width, body.Height - 6);
            int rows = Math.Max(1, (int)(listRect.Height / rowH));
            _shelfVisibleRows = rows;
            int start = (int)Math.Floor(ScrollShelf);
            float off = (float)(ScrollShelf - start) * rowH;
            g.SetClip(listRect);
            HoverShelf = -1;

            for (int i = start; i < Shelf.Count && i < start + rows + 1; i++)
            {
                var pl = Shelf[i];
                var row = new Rectangle(listRect.X, (int)(listRect.Y + (i - start) * rowH - off), listRect.Width, (int)rowH - 6);
                bool hov = Hover(row);
                if (hov) HoverShelf = i;
                if (hov) Pen2.FillRound(g, row, 10, Theme.Alpha(Color.White, 9));
                if (OpenPlaylist != null && OpenPlaylist.Id == pl.Id && OpenPlaylist.Source == pl.Source)
                    Pen2.FillRound(g, row, 10, Theme.Alpha(Theme.AccentNow, 20));

                var cov = new Rectangle(row.X + 6, row.Y + 5, 46, 46);
                if (pl.CoverImage != null)
                {
                    g.SetClip(Pen2.RoundRect(cov, 9), CombineMode.Intersect);
                    DrawCoverFill(g, pl.CoverImage, cov);
                    g.ResetClip();
                    g.SetClip(listRect);
                }
                else
                {
                    Pen2.FillRound(g, cov, 9, Theme.Card);
                    Pen2.TextC(g, "♫", Pen2.Icon(14f), Theme.TextFaint, cov);
                }

                float tx = row.X + 62;
                Pen2.Text(g, Pen2.Ellipsis(g, pl.Name, Pen2.Ui(12.5f, FontStyle.Bold), row.Width - 80),
                    Pen2.Ui(12.5f, FontStyle.Bold), Theme.TextSoft, tx, row.Y + 10);
                string sub = (pl.TrackCount > 0 ? pl.TrackCount + " 首" : "") +
                             (string.IsNullOrEmpty(pl.Creator) ? "" : " · " + pl.Creator);
                Pen2.Text(g, Pen2.Ellipsis(g, sub, Pen2.Ui(10.5f), row.Width - 80),
                    Pen2.Ui(10.5f), Theme.TextDim, tx, row.Y + 31);

                var tag = new Rectangle(row.Right - 52, row.Y + 18, 40, 16);
                Pen2.FillRound(g, tag, 8, Theme.Alpha(Theme.SourceColor(pl.Source), 190));
                Pen2.TextC(g, Theme.SourceLabel(pl.Source), Pen2.Ui(9f, FontStyle.Bold), Color.White, tag);

                var p = pl;
                AddHit(row, delegate { OpenShelfPlaylist(p); Panel = PanelKind.None; }, p.Name);
            }
            g.ResetClip();
        }

        // ---- 预设 ----

        /// <summary>群唱舞台与镜台归到「沉浸歌词」，封面与莫比乌斯环留在「视觉效果」。</summary>
        private static bool IsFolia(string id)
        {
            return id == "muse-lyric-chorus" || id == "muse-diorama";
        }

        private void PaintPresetBody(Graphics g, Rectangle body)
        {
            // 当前模式放在标题栏分隔线和下方 Tab 之间，上移 8px，避免压到卡片上沿
            Pen2.Text(g, "当前：" + PresetName(St.Preset), Pen2.Ui(11f), Theme.TextDim, body.X + 4, body.Y - 12);

            // 只剩一个内置模式时不再显示「视觉效果 / 沉浸歌词」分类 Tab。
            bool singlePreset = PresetIds.Length <= 1;
            if (!singlePreset)
            {
                // 两个大类：Mineradio 那批是"视觉效果"，Folia 那批是"沉浸歌词"
                float halfW = (body.Width - 8) / 2f;
                for (int k = 0; k < 2; k++)
                {
                    var tr = new Rectangle((int)(body.X + k * (halfW + 8)), body.Y + 8, (int)halfW, 30);
                    bool on = PresetTab == k;
                    Pen2.FillRound(g, tr, 15, on ? Theme.Alpha(Theme.AccentNow, 34) : (Hover(tr) ? Theme.CardHi : Theme.Card));
                    Pen2.StrokeRound(g, tr, 15, on ? Theme.Alpha(Theme.AccentNow, 150) : Theme.LineSoft, 1f);
                    Pen2.TextC(g, k == 0 ? "视觉效果" : "沉浸歌词", Pen2.Ui(11.5f, FontStyle.Bold),
                        on ? Theme.AccentNow : Theme.TextSoft, tr);
                    int kk = k;
                    AddHit(tr, delegate { PresetTab = kk; ScrollPreset = 0; }, kk == 0 ? "视觉效果模式" : "沉浸歌词模式");
                }
            }

            var list = new Rectangle(body.X, singlePreset ? body.Y + 10 : body.Y + 48,
                body.Width, body.Height - (singlePreset ? 16 : 54));
            if (list.Height < 40) return;

            float cw = (list.Width - 12) / 2f;
            float ch = 62f;
            float scroll = (float)ScrollPreset;
            int shown = 0;

            g.SetClip(list);
            // 面板兜底命中要在逐行之前铺，否则整块面板会把每一张卡都吃掉
            AddHit(list, delegate { }, null);

            for (int i = 0; i < PresetIds.Length; i++)
            {
                bool folia = IsFolia(PresetIds[i]);
                if (folia != (PresetTab == 1)) continue;
                int col = shown % 2, row = shown / 2;
                var card = new Rectangle((int)(list.X + col * (cw + 12)),
                    (int)(list.Y + row * (ch + 8) - scroll), (int)cw, (int)ch);
                shown++;
                if (card.Bottom < list.Y + 2 || card.Y > list.Bottom - 2) continue;

                bool sel = St.Preset == PresetIds[i];
                bool hov = Hover(card);
                Pen2.FillRound(g, card, 12, sel ? Theme.Alpha(Theme.AccentNow, 30) : (hov ? Theme.CardHi : Theme.Card));
                Pen2.StrokeRound(g, card, 12, sel ? Theme.Alpha(Theme.AccentNow, 160) : Theme.LineSoft, 1f);
                Pen2.TextC(g, Pen2.Ellipsis(g, PresetNames[i], Pen2.Ui(12.5f, FontStyle.Bold), card.Width - 20),
                    Pen2.Ui(12.5f, FontStyle.Bold), sel ? Theme.AccentNow : Theme.Text, card);

                string id = PresetIds[i];
                AddHit(card, delegate { SelectPreset(id); }, PresetNames[i]);
            }
            g.ResetClip();

            if (shown * 2 > 0)
            {
                int rows = (shown + 1) / 2;
                float contentH = rows * (ch + 8);
                float maxScroll = Math.Max(0f, contentH - list.Height + 6);
                if (scroll > maxScroll) ScrollPreset = maxScroll;
                if (maxScroll > 0)
                    Pen2.Text(g, "滚轮可下滑 · 共 " + shown + " 个", Pen2.Ui(9.5f), Theme.TextFaint,
                        list.X + 2, list.Bottom - 14);
            }
        }

        public static string PresetName(string id)
        {
            for (int i = 0; i < PresetIds.Length; i++) if (PresetIds[i] == id) return PresetNames[i];
            return id;
        }

        public void SelectPreset(string id)
        {
            SelectPreset(id, true);
        }

        /// <param name="announce">false 用于启动时还原，不要弹 Toast 也不要写盘。</param>
        public void SelectPreset(string id, bool announce)
        {
            // 旧预设 id 或缺失插件统一回退到第一个原创模式；插件未就绪时只记录，不空引用。
            if (PresetIds.Length == 0)
            {
                Log.Warn("没有可用的可视化插件");
                return;
            }
            if (string.IsNullOrEmpty(id) || Array.IndexOf(PresetIds, id) < 0)
                id = PresetIds[0];
            Log.Info("切换可视化预设：" + id + "（旧的是 " + (St.Preset ?? "null") + "）");
            St.Preset = id;
            if (announce) St.SaveThrottled();
            if (Viz != null) Viz.Preset = id;
            LyricVisible = true;
            // 播放页内切换可视化预设（3D 舞台 / 莫比乌斯环 / Mineradio 封面 / 沉浸歌词）也走同款
            // 淡入+上浮过渡，不再硬切；启动还原时不播动画。
            if (announce) _viewAnim = 0;
            if (announce) Toast("可视化：" + PresetName(id));
        }



        // ---- 设置 ----

        // 设置面板内部滚动 / 滑块拖动（都用事件订阅完成，主壳 OnMouseMove/OnMouseWheel 不用改）
        private float _setScroll;
        private float _setContentH;
        private Rectangle _setBody;
        private bool _setHooked;
        private RectangleF _setDragTrack = RectangleF.Empty;
        private Action<float> _setDragApply;

        private void HookSettingsInput()
        {
            if (_setHooked) return;
            _setHooked = true;
            MouseWheel += OnSettingsWheel;
            MouseMove += OnSettingsDragMove;
            MouseUp += OnSettingsDragEnd;
        }

        private void OnSettingsWheel(object sender, MouseEventArgs e)
        {
            if (Panel != PanelKind.Settings || PanelT < 0.55f) return;
            Point lp = ToLogical(e.Location);
            if (!_setBody.Contains(lp.X, lp.Y)) return;
            float max = Math.Max(0f, _setContentH - _setBody.Height);
            _setScroll -= e.Delta / 120f * 56f;
            if (_setScroll < 0f) _setScroll = 0f;
            if (_setScroll > max) _setScroll = max;
        }

        private void OnSettingsDragMove(object sender, MouseEventArgs e)
        {
            if (_setDragApply == null) return;
            if ((Control.MouseButtons & MouseButtons.Left) == 0) { OnSettingsDragEnd(sender, e); return; }
            ApplySettingsDrag(ToLogicalX(e.X));
        }

        private void OnSettingsDragEnd(object sender, MouseEventArgs e)
        {
            if (_setDragApply == null) return;
            _setDragApply = null;
            _setDragTrack = RectangleF.Empty;
            St.Save();
        }

        private void ApplySettingsDrag(float x)
        {
            if (_setDragApply == null || _setDragTrack.Width <= 1f) return;
            float f = (x - _setDragTrack.X) / _setDragTrack.Width;
            _setDragApply(Math.Max(0f, Math.Min(1f, f)));
            Invalidate();
        }

        /// <summary>加命中时裁剪到设置面板可视区，滚动出视野的控件点不到。</summary>
        private void SettingsHit(Rectangle r, Action act, string tip)
        {
            Rectangle c = Rectangle.Intersect(r, _setBody);
            if (c.Width > 2 && c.Height > 2) AddHit(c, act, tip);
        }

        // ---- 插件管理 ----

        private float _pluginScroll;
        private float _pluginContentH;
        private Rectangle _pluginBody;
        private bool _pluginHooked;

        private void HookPluginInput()
        {
            if (_pluginHooked) return;
            _pluginHooked = true;
            MouseWheel += OnPluginWheel;
        }

        private void OnPluginWheel(object sender, MouseEventArgs e)
        {
            if (Panel != PanelKind.Plugins || PanelT < 0.55f) return;
            Point lp = ToLogical(e.Location);
            if (!_pluginBody.Contains(lp.X, lp.Y)) return;
            float max = Math.Max(0f, _pluginContentH - _pluginBody.Height);
            _pluginScroll -= e.Delta / 120f * 56f;
            if (_pluginScroll < 0f) _pluginScroll = 0f;
            if (_pluginScroll > max) _pluginScroll = max;
        }

        /// <summary>插件开关：立即生效（.NET 卸不掉程序集，但可以停止回调），并写回设置。</summary>
        private void TogglePlugin(string id, bool on)
        {
            if (!MVPlayerNative.Core.PluginManager.SetEnabled(id, on, St.DisabledPlugins)) return;
            MVPlayerNative.Core.PluginManager.RefreshAfterToggle();
            St.Save();
            Invalidate();
        }

        private void PaintPluginsBody(Graphics g, Rectangle body)
        {
            var mgr = typeof(MVPlayerNative.Core.PluginManager);
            var all = MVPlayerNative.Core.PluginManager.All;
            var files = MVPlayerNative.Core.PluginManager.ScanFiles();

            // ---- 工具条 ----
            var importB = new Rectangle(body.X, body.Y, 96, 30);
            bool hovI = Hover(importB);
            Pen2.FillRound(g, importB, 15, hovI ? Theme.Alpha(Theme.AccentNow, 60) : Theme.Alpha(Theme.AccentNow, 34));
            Pen2.TextC(g, "导入插件", Pen2.Ui(12f, FontStyle.Bold), Theme.Text, importB);
            AddHit(importB, delegate { ImportPluginDialog(); }, "选择 dll 导入");

            var reloadB = new Rectangle(body.X + 106, body.Y, 72, 30);
            bool hovR = Hover(reloadB);
            if (hovR) Pen2.FillRound(g, reloadB, 15, Theme.Alpha(Color.White, 12));
            Pen2.TextC(g, "重载", Pen2.Ui(12f), hovR ? Theme.Text : Theme.TextSoft, reloadB);
            AddHit(reloadB, delegate { ReloadPlugins(); }, "重新扫描插件目录");

            Pen2.TextR(g, all.Count + " 个已加载 · " + files.Count + " 个文件",
                Pen2.Ui(11f), Theme.TextDim, new RectangleF(body.Right - 170, body.Y + 6, 170, 18));

            HookPluginInput();
            _pluginBody = body;
            float topY = body.Y + 44;
            Rectangle listClip = new Rectangle(body.X, (int)topY, body.Width, body.Bottom - (int)topY);
            var clipState = g.Save();
            g.SetClip(listClip);
            float y = topY - _pluginScroll;

            // ---- 插件提供的整屏页面（IViewPlugin）----
            var pages = MVPlayerNative.Core.PluginManager.OfType<MVPlayerNative.Core.IViewPlugin>();
            if (pages.Count > 0)
            {
                Pen2.Text(g, "插件页面", Pen2.Ui(12f), Theme.TextSoft, body.X + 2, y);
                y += 22;
                float px = body.X + 2;
                for (int pi = 0; pi < pages.Count; pi++)
                {
                    string[] ids = null, names = null;
                    try { ids = pages[pi].ViewIds; names = pages[pi].ViewNames; } catch { }
                    if (ids == null) continue;
                    for (int k = 0; k < ids.Length; k++)
                    {
                        string nm = (names != null && k < names.Length) ? names[k] : ids[k];
                        float bw = 14f + nm.Length * 13f;
                        var btn = new Rectangle((int)px, (int)y, (int)bw, 28);
                        bool hov = Hover(btn);
                        Pen2.FillRound(g, btn, 14, hov ? Theme.Alpha(Theme.AccentNow, 56) : Theme.Alpha(Color.White, 9));
                        Pen2.TextC(g, nm, Pen2.Ui(12f), hov ? Theme.Text : Theme.TextSoft, btn);
                        string pid = ids[k];
                        var pageHit = Rectangle.Intersect(btn, listClip);
                        if (pageHit.Width > 2 && pageHit.Height > 2)
                            AddHit(pageHit, delegate { PluginViewId = pid; View = ViewMode.Plugin; Panel = PanelKind.None; }, "打开 " + nm);
                        px += bw + 8;
                    }
                }
                y += 38;
                Pen2.Line(g, body.X, y - 14, body.Right, y - 14, Theme.LineSoft);
            }

            if (all.Count == 0)
            {
                Pen2.Text(g, "还没有插件", Pen2.Ui(13f), Theme.TextSoft, body.X + 2, y);
                y += 24;
                Pen2.Text(g, "点「导入插件」选一个 dll，或者把 dll 直接放进：",
                    Pen2.Ui(11f), Theme.TextDim, body.X + 2, y);
                y += 20;
                Pen2.Text(g, MVPlayerNative.Core.PluginManager.RootDir, Pen2.Ui(10.5f), Theme.AccentNow, body.X + 2, y);
                g.Restore(clipState);
                _pluginContentH = 0;
                _pluginScroll = 0;
                return;
            }

            float rowH = 74f;
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                float cardTop = y;
                float cardH = rowH - 8;
                // 完全滚出可视区的卡片：不绘制、不注册命中，避免点到抽屉外的遮罩
                if (cardTop + cardH < topY || cardTop > body.Bottom)
                {
                    y += rowH;
                    continue;
                }
                var card = new Rectangle(body.X, (int)cardTop, body.Width, (int)cardH);

                Pen2.FillRound(g, card, 12, Theme.Alpha(Color.White, e.Ok ? 7 : 5));
                Pen2.StrokeRound(g, card, 12, Theme.Alpha(Color.White, e.Ok ? 16 : 10), 1f);

                // 左侧图标块
                var ico = new Rectangle(card.X + 10, card.Y + 11, 42, 42);
                Color icoC = e.Ok ? Theme.AccentNow : Theme.TextDim;
                Pen2.FillRound(g, ico, 10, Theme.Alpha(icoC, 40));
                string glyph = string.IsNullOrEmpty(e.Name) ? "?" : e.Name.Substring(0, 1);
                Pen2.TextC(g, glyph, Pen2.Ui(17f, FontStyle.Bold), icoC, ico);

                // 名称 / id / 版本
                float tx = ico.Right + 12;
                Pen2.Text(g, string.IsNullOrEmpty(e.Name) ? "（未命名）" : e.Name,
                    Pen2.Ui(13f, FontStyle.Bold), Theme.Text, tx, card.Y + 12);
                string sub = e.Id;
                if (e.Meta != null && !string.IsNullOrEmpty(e.Meta.Version)) sub += "  v" + e.Meta.Version;
                if (!e.Ok && !string.IsNullOrEmpty(e.Error)) sub += "  · 加载失败：" + e.Error;
                Pen2.Text(g, sub, Pen2.Ui(10.5f), e.Ok ? Theme.TextDim : Theme.Alpha(Theme.Danger, 220),
                    tx, card.Y + 32);

                // 能力标签
                string caps = "";
                try { caps = MVPlayerNative.Core.PluginManager.CapsOf(e.Instance); } catch { }
                if (string.IsNullOrEmpty(caps)) caps = e.Ok ? "（无扩展点）" : "未启用";
                Pen2.Text(g, caps, Pen2.Ui(10f), e.Ok ? Theme.TextSoft : Theme.TextDim, tx, card.Y + 50);

                // 右侧开关：点一下立即启停，不用重启
                var sw = new Rectangle(card.Right - 96, card.Y + 26, 34, 18);
                bool on = e.Enabled;
                Pen2.FillRound(g, sw, 9, on ? Theme.Alpha(Theme.AccentNow, 210) : Theme.Alpha(Color.White, 26));
                var knob = new Rectangle(on ? sw.Right - 16 : sw.X + 2, sw.Y + 2, 14, 14);
                Pen2.FillRound(g, knob, 7, on ? Color.White : Theme.Alpha(Color.White, 120));
                Pen2.Text(g, on ? "开" : "关", Pen2.Ui(9.5f), on ? Theme.TextDim : Theme.TextFaint, sw.X - 22, sw.Y + 3);
                string eid = e.Id;
                bool nextOn = !on;
                var swHit = Rectangle.Intersect(sw, listClip);
                if (swHit.Width > 2 && swHit.Height > 2)
                    AddHit(swHit, delegate { TogglePlugin(eid, nextOn); }, on ? "停用" : "启用");

                // 右侧删除
                var delB = new Rectangle(card.Right - 40, card.Y + 18, 30, 26);
                bool hovD = Hover(delB);
                if (hovD) Pen2.FillRound(g, delB, 8, Theme.Alpha(Theme.Danger, 90));
                Pen2.TextC(g, "×", Pen2.Ui(14f), hovD ? Color.White : Theme.TextDim, delB);
                string pid = e.Id;
                var delHit = Rectangle.Intersect(delB, listClip);
                if (delHit.Width > 2 && delHit.Height > 2)
                    AddHit(delHit, delegate { RemovePlugin(pid); }, "删除插件");

                // 数据目录提示（有 DataDir 的插件）
                y += rowH;
            }

            y += 6;
            Pen2.Text(g, "提示：导入/删除后需要重启程序才生效（.NET 无法卸载已加载的程序集）",
                Pen2.Ui(10.5f), Theme.TextDim, body.X + 2, y);
            y += Theme.PlayerH; // 底部避让悬浮播放条

            g.Restore(clipState);

            // 内容高度、滚动夹紧与右侧滚动条
            _pluginContentH = (y + _pluginScroll) - topY;
            float maxPlugin = Math.Max(0f, _pluginContentH - listClip.Height);
            if (_pluginScroll > maxPlugin) _pluginScroll = maxPlugin;
            if (_pluginScroll < 0f) _pluginScroll = 0f;
            if (maxPlugin > 1f)
            {
                float thumbH = Math.Max(32f, listClip.Height * (listClip.Height / _pluginContentH));
                float thumbY = topY + (listClip.Height - thumbH) * (_pluginScroll / maxPlugin);
                Pen2.FillRound(g, new RectangleF(body.Right + 4, thumbY, 3, thumbH), 1.5f,
                    Theme.Alpha(Theme.Text, 56));
            }
        }

        private void ImportPluginDialog()
        {
            try
            {
                using (var dlg = new System.Windows.Forms.OpenFileDialog())
                {
                    dlg.Title = "选择插件 dll（可多选）";
                    dlg.Filter = "MVPlayer 插件 (*.dll)|*.dll|所有文件 (*.*)|*.*";
                    dlg.Multiselect = true;
                    dlg.InitialDirectory = MVPlayerNative.Core.PluginManager.RootDir;
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        int n = 0;
                        for (int i = 0; i < dlg.FileNames.Length; i++)
                        {
                            if (MVPlayerNative.Core.PluginManager.Import(dlg.FileNames[i]) != null) n++;
                        }
                        Toast(n > 0 ? ("已导入 " + n + " 个插件，重启后生效") : "导入失败，详情看日志");
                        Invalidate();
                    }
                }
            }
            catch (Exception ex)
            {
                Toast("导入失败：" + ex.Message);
            }
        }

        private void ReloadPlugins()
        {
            try
            {
                MVPlayerNative.Core.PluginManager.LoadAll(this);
                MVPlayerNative.UI.MainForm.RefreshPresetsFromPlugins();
                MVPlayerNative.Core.PluginManager.LogSummary();
                Toast("插件已重新扫描（" + MVPlayerNative.Core.PluginManager.All.Count + " 个）");
            }
            catch (Exception ex)
            {
                Toast("重载失败：" + ex.Message);
            }
            Invalidate();
        }

        private void RemovePlugin(string id)
        {
            bool ok = MVPlayerNative.Core.PluginManager.Remove(id);
            Toast(ok ? ("已删除 " + id + "，重启后生效") : "删除失败：dll 可能被占用，重启后再删");
            Invalidate();
        }

        private void PaintSettingsBody(Graphics g, Rectangle body)
        {
            HookSettingsInput();
            _setBody = body;
            float topY = body.Y + 4;
            float y = topY - _setScroll;
            var clipState = g.Save();
            g.SetClip(body);
            y = SettingToggle(g, body, y, "恢复上次播放", "重启后从上次那首继续", St.ResumeLast, delegate
            { St.ResumeLast = !St.ResumeLast; St.SaveThrottled(); });
            // 呼吸灯 / 节拍驱动入口已按用户要求移除（Settings 字段保留以兼容旧配置）。
            y = SettingToggle(g, body, y, "桌面歌词", "独立悬浮窗显示当前行", St.DesktopLyric, delegate
            { St.DesktopLyric = !St.DesktopLyric; St.SaveThrottled(); Toast(St.DesktopLyric ? "桌面歌词：开" : "桌面歌词：关"); });
            y = SettingToggle(g, body, y, "随封面取色", "让强调色跟着封面走", St.AutoTheme, delegate
            { St.AutoTheme = !St.AutoTheme; St.SaveThrottled(); });
            // 桌面歌词字号滑块已按用户要求移除（字段与拖动逻辑保留，只是不再有入口）。

            // ---- 歌词颜色（7.11）----
            y += 12;
            Pen2.Line(g, body.X, y, body.Right, y, Theme.LineSoft);
            y += 16;
            Pen2.Text(g, "歌词颜色", Pen2.Ui(12.5f), Theme.Text, body.X, y);
            Pen2.TextR(g, St.LyricColorHex, Pen2.Ui(11f), Theme.TextDim, new RectangleF(body.Right - 90, y, 90, 18));
            y += 24;
            string[] swatch =
            {
                "#e8ecf6", "#ffffff", "#ffd9a8", "#ffb066", "#d9c2ff",
                "#a882ff", "#a8ffd8", "#5ee0b4", "#ff9ab6", "#7fd8ff"
            };
            float swW = (body.Width - 4 * 8) / 5f;
            for (int i = 0; i < swatch.Length; i++)
            {
                int rowI = i / 5, colI = i % 5;
                var b = new Rectangle((int)(body.X + colI * (swW + 8)), (int)(y + rowI * 34), (int)swW, 26);
                Color sc = Settings.ParseHex(swatch[i], Color.White);
                Pen2.FillRound(g, b, 13, sc);
                bool sel = string.Equals(St.LyricColorHex, swatch[i], StringComparison.OrdinalIgnoreCase);
                Pen2.StrokeRound(g, b, 13, sel ? Theme.AccentNow : Theme.Alpha(Color.White, 40), sel ? 2f : 1f);
                string hx = swatch[i];
                SettingsHit(b, delegate { St.LyricColorHex = hx; St.SaveThrottled(); Invalidate(); }, "歌词用这个颜色");
            }
            y += 2 * 34 + 2;

            // 自定义颜色：预设色块不够用时打开系统调色板
            var lyricCustomB = new Rectangle((int)body.X, (int)y, (int)body.Width, 30);
            bool hovLyricCustom = Hover(lyricCustomB);
            Pen2.FillRound(g, lyricCustomB, 12, Theme.Alpha(Color.White, hovLyricCustom ? 15 : 8));
            Pen2.StrokeRound(g, lyricCustomB, 12, Theme.Alpha(Color.White, hovLyricCustom ? 46 : 20), 1f);
            Pen2.TextC(g, "自定义歌词颜色…", Pen2.Ui(11.5f),
                hovLyricCustom ? Theme.Text : Theme.TextSoft, lyricCustomB);
            SettingsHit(lyricCustomB, PickLyricColor, "用系统调色板选择歌词颜色");
            y += 38;

            // 歌词位置/微调（LyricPos/LyricX/LyricY）当前未接入实际绘制，且不同可视化模式
            // 布局不同；按用户要求先隐藏，待按模式分别接入定位后再开放。
            y += 12;

            // ---- 本地音乐（导入本机文件，离线可播）----
            y = SettingsSection(g, body, y, "本地音乐");
            Pen2.Text(g, "已导入 " + St.LocalSongs.Count + " 首 · 文件保留在原位置，不会被移动或删除",
                Pen2.Ui(10.5f), Theme.TextDim, body.X, y);
            y += 24;

            const float locH = 34f, locGap = 12f;
            float locW = (body.Width - locGap) / 2f;

            var locFolderB = new Rectangle((int)body.X, (int)y, (int)locW, (int)locH);
            bool hovLF = Hover(locFolderB);
            Pen2.FillRound(g, locFolderB, 16, Theme.Alpha(Color.White, hovLF ? 15 : 8));
            Pen2.StrokeRound(g, locFolderB, 16, Theme.Alpha(Color.White, hovLF ? 46 : 20), 1f);
            Pen2.TextC(g, "导入文件夹", Pen2.Ui(11.5f), hovLF ? Theme.Text : Theme.TextSoft, locFolderB);
            SettingsHit(locFolderB, delegate { ImportLocalFolder(); }, "递归导入文件夹里的音频");

            var locFileB = new Rectangle((int)(body.X + locW + locGap), (int)y, (int)locW, (int)locH);
            bool hovLFile = Hover(locFileB);
            Pen2.FillRound(g, locFileB, 16, Theme.Alpha(Color.White, hovLFile ? 15 : 8));
            Pen2.StrokeRound(g, locFileB, 16, Theme.Alpha(Color.White, hovLFile ? 46 : 20), 1f);
            Pen2.TextC(g, "导入音频文件", Pen2.Ui(11.5f), hovLFile ? Theme.Text : Theme.TextSoft, locFileB);
            SettingsHit(locFileB, delegate { ImportLocalFilesDialog(); }, "选择一个或多个音频文件");

            y += locH + 10;

            var locOpenB = new Rectangle((int)body.X, (int)y, (int)locW, (int)locH);
            bool hovLO = Hover(locOpenB);
            Pen2.FillRound(g, locOpenB, 16, Theme.Alpha(Theme.AccentNow, hovLO ? 40 : 22));
            Pen2.StrokeRound(g, locOpenB, 16, Theme.Alpha(Theme.AccentNow, hovLO ? 96 : 56), 1f);
            Pen2.TextC(g, "打开本地歌单", Pen2.Ui(11.5f), Theme.AccentNow, locOpenB);
            SettingsHit(locOpenB, delegate { OpenLocalPlaylist(); }, "打开本地音乐列表");

            var locClearB = new Rectangle((int)(body.X + locW + locGap), (int)y, (int)locW, (int)locH);
            bool hovLC = Hover(locClearB);
            Pen2.FillRound(g, locClearB, 16, Theme.Alpha(Theme.Danger, hovLC ? 46 : 30));
            Pen2.StrokeRound(g, locClearB, 16, Theme.Alpha(Theme.Danger, hovLC ? 110 : 60), 1f);
            Pen2.TextC(g, "清空列表", Pen2.Ui(11.5f), Theme.DangerText, locClearB);
            SettingsHit(locClearB, delegate { ClearLocalLibrary(); }, "仅清空列表记录，不删除磁盘文件");

            y += locH;

            // ---- 播放与后台（全局媒体键 / 托盘 / 睡眠定时）----
            y = SettingsSection(g, body, y, "播放与后台");
            y = SettingToggle(g, body, y, "全局媒体键", "窗口在后台时，键盘 / 蓝牙耳机或音箱媒体键也能控制", St.GlobalMediaKeys, delegate
            {
                St.GlobalMediaKeys = !St.GlobalMediaKeys;
                St.SaveThrottled();
                if (St.GlobalMediaKeys) RegisterGlobalHotkeys();
                else UnregisterGlobalHotkeys();
                if (_smtc != null) _smtc.SetEnabled(St.GlobalMediaKeys);
                Toast(St.GlobalMediaKeys ? "全局媒体键已开启" : "全局媒体键已关闭");
                Invalidate();
            });
            y = SettingHotkey(g, body, y, "播放/暂停快捷键", St.HotkeyPlay, 3);
            y = SettingHotkey(g, body, y, "上一首快捷键", St.HotkeyPrev, 1);
            y = SettingHotkey(g, body, y, "下一首快捷键", St.HotkeyNext, 2);
            y = SettingToggle(g, body, y, "关闭时最小化到托盘", "点关闭留在后台播放；托盘右键可彻底退出", St.TrayOnClose, delegate
            {
                St.TrayOnClose = !St.TrayOnClose;
                St.SaveThrottled();
                UpdateTrayVisibility();
                Toast(St.TrayOnClose ? "关闭窗口将最小化到托盘" : "关闭窗口将直接退出");
            });
            y = SettingSegment(g, body, y, "睡眠定时",
                new[] { "0", "15", "30", "45", "60", "90" },
                new[] { "关闭", "15分钟", "30分钟", "45分钟", "60分钟", "90分钟" },
                St.SleepMinutes.ToString(),
                delegate(string v)
                {
                    int m = 0;
                    int.TryParse(v, out m);
                    St.SleepMinutes = m;
                    St.SaveThrottled();
                    if (m > 0) StartSleepTimer(m, St.SleepAction);
                    else StopSleepTimer();
                });
            if (St.SleepMinutes > 0 && _sleepDeadline.HasValue)
            {
                Pen2.Text(g, "倒计时进行中：" + SleepRemainText() + "，到点" + (St.SleepAction == 1 ? "退出程序" : "暂停播放"),
                    Pen2.Ui(10.5f), Theme.TextDim, body.X + 4, y);
                y += 22;
            }
            y = SettingSegment(g, body, y, "到点动作",
                new[] { "0", "1" }, new[] { "暂停播放", "退出程序" },
                St.SleepAction.ToString(),
                delegate(string v)
                {
                    St.SleepAction = (v == "1") ? 1 : 0;
                    St.SaveThrottled();
                });

            // ---- 背景（自定义图片 / 视频）----
            y = SettingsSection(g, body, y, "背景");
            string bgNow = string.IsNullOrEmpty(St.CustomBgPath) ? "跟随歌曲封面" : System.IO.Path.GetFileName(St.CustomBgPath);
            y = SettingSegment(g, body, y, "背景（图片 / 视频）", new[] { "use", "pick", "clear" },
                new[] { bgNow.Length > 14 ? bgNow.Substring(0, 13) + "…" : bgNow, "导入图片…", "恢复默认" },
                string.IsNullOrEmpty(St.CustomBgPath) ? "use" : "use",
                delegate(string v)
                {
                    if (v == "pick") PickCustomBackground();
                    else if (v == "clear") { St.CustomBgPath = ""; St.Save(); Toast("背景已恢复为跟随歌曲封面"); Invalidate(); }
                });

            // ---- 可视化（7.3–7.9）----
            y = SettingsSection(g, body, y, "渲染");
            y = SettingSegment(g, body, y, "音质", new[] { "auto", "standard", "higher", "lossless" },
                new[] { "自动", "标准", "较高", "无损" }, St.Quality,
                delegate(string v)
                {
                    St.Quality = v; St.SaveThrottled();
                    Toast(v == "lossless" ? "音质偏好：无损 / 极高（优先最高档，无权限自动降级）"
                        : v == "higher" ? "音质偏好：较高（约 320k）"
                        : v == "standard" ? "音质偏好：标准" : "音质偏好：自动（优先最高音质，取不到自动降级）");
                });
            y = SettingToggle(g, body, y, "低音质音源后优化",
                "有损/低码率流实时启用增强谐波、空气感、低频修复与声场展宽；无损源直通",
                St.AudioEnhance,
                delegate
                {
                    St.AudioEnhance = !St.AudioEnhance;
                    St.SaveThrottled();
                    if (Engine != null)
                        Engine.SyncPostEnhance(St.AudioEnhance && Now != null &&
                            MVPlayerNative.Player.AudioEnhancer.ShouldEnhanceSong(Now));
                    Toast(St.AudioEnhance ? "低音质音源后优化（增强版）已开启" : "低音质音源后优化已关闭");
                    Invalidate();
                });
            string aiNote = (AiService != null && !AiService.GpuAvailable)
                ? "当前无 CUDA GPU：Overtone CPU 重制约需 15 倍歌长，已自动跳过"
                : "内置 AI 运行时：后台 Overtone 生成 48k FLAC 缓存，首播不等待，缓存后自动播放";
            y = SettingToggle(g, body, y, "AI 音质重制（实验）", aiNote, St.AiEnhance,
                delegate
                {
                    St.AiEnhance = !St.AiEnhance;
                    St.SaveThrottled();
                    if (AiService != null) AiService.ClearFailed();
                    if (St.AiEnhance)
                    {
                        if (AiService != null && !AiService.GpuAvailable)
                        {
                            Toast("当前无可用 GPU：AI 重制已自动跳过，实时低音质后优化仍生效");
                        }
                        else
                        {
                            Toast("AI 重制实验版已开启：后台排队生成，不阻塞播放");
                            try
                            {
                                if (AiService != null)
                                {
                                    int aiNext = FindPlayable(QueueIndex + 1, 1);
                                    if (aiNext >= 0 && aiNext < Queue.Count) AiService.QueueSong(Queue[aiNext]);
                                    if (Now != null) AiService.QueueSong(Now);
                                }
                            }
                            catch { }
                        }
                    }
                    else Toast("AI 重制实验版已关闭");
                    Invalidate();
                });
            if (St.AiEnhance && AiService != null)
            {
                Pen2.Text(g, Pen2.Ellipsis(g, "AI 状态：" + AiService.StatusText, Pen2.Ui(10f), body.Width - 8),
                    Pen2.Ui(10f), Theme.TextDim, body.X + 4, y);
                y += 20;
            }
            // 设置页备注：说明 AI 重制与实时优化的实际关系，避免误以为没有任何音质处理。
            string noteA = (AiService != null && !AiService.GpuAvailable)
                ? "备注：本机无 CUDA GPU，AI 重制已自动跳过；"
                : "备注：AI 重制在后台缓存，不阻塞当前播放；";
            string noteB = "低音质音源实时优化已加强（增强版），有损流播放中立即生效。";
            Pen2.Text(g, Pen2.Ellipsis(g, noteA, Pen2.Ui(9.5f), body.Width - 8),
                Pen2.Ui(9.5f), Theme.TextDim, body.X + 4, y);
            y += 16;
            Pen2.Text(g, Pen2.Ellipsis(g, noteB, Pen2.Ui(9.5f), body.Width - 8),
                Pen2.Ui(9.5f), Theme.TextDim, body.X + 4, y);
            y += 22;
            // 自渲染 PCM 内核支持实时 DSP（十段均衡 + 低音质后优化），默认输出走该通路。
            Pen2.Text(g, "音频输出", Pen2.Ui(12.5f), Theme.Text, body.X, y);
            y += 24;
            var backendB = new Rectangle((int)body.X, (int)y, 220, 28);
            Pen2.FillRound(g, backendB, 14, Theme.Alpha(Theme.AccentNow, 26));
            Pen2.TextC(g, "自渲染 PCM · 均衡/后优化已接入", Pen2.Ui(10.5f), Theme.AccentNow, backendB);
            y += 38;

            // 输出设备：waveOut 可运行时切换；选具体设备会自动切到 waveOut 后端。
            Pen2.Text(g, "输出设备", Pen2.Ui(12.5f), Theme.Text, body.X, y);
            y += 24;
            var devBtn = new Rectangle((int)body.X, (int)y, 220, 28);
            string devName = CurrentOutputDeviceName();
            string devBtnText = Pen2.Ellipsis(g, devName, Pen2.Ui(10.5f), 172);
            Pen2.FillRound(g, devBtn, 14, Theme.Alpha(Theme.AccentNow, 26));
            Pen2.TextC(g, devBtnText, Pen2.Ui(10.5f), Theme.AccentNow,
                new RectangleF(devBtn.X + 8, devBtn.Y, devBtn.Width - 40, devBtn.Height));
            Pen2.TextR(g, "切换", Pen2.Ui(10f), Theme.TextDim,
                new RectangleF(devBtn.Right - 32, devBtn.Y, 26, devBtn.Height));
            SettingsHit(devBtn, delegate { ShowOutputDeviceMenuAtControl(devBtn); },
                "选择音频输出设备（蓝牙 / 声卡）");
            y += 38;

            y = SettingSegment(g, body, y, "帧率上限", new[] { "30", "60" },
                new[] { "30 FPS", "60 FPS" }, St.FpsCap >= 60 ? "60" : "30",
                delegate(string v) { St.FpsCap = v == "60" ? 60 : 30; St.SaveThrottled(); });
            y += 34;
            Pen2.Line(g, body.X, y, body.Right, y, Theme.LineSoft);
            y += 16;
            Pen2.Text(g, "启动动画", Pen2.Ui(12.5f), Theme.Text, body.X, y);
            y += 24;
            string[] boots = { "3d", "ring", "none" };
            string[] bootNames = { "3D 旋转", "光环", "关闭" };
            for (int i = 0; i < boots.Length; i++)
            {
                var b = new Rectangle((int)(body.X + i * 96), (int)y, 88, 30);
                bool sel = St.BootStyle == boots[i];
                Pen2.FillRound(g, b, 15, sel ? Theme.Alpha(Theme.AccentNow, 34) : Theme.Alpha(Color.White, 8));
                Pen2.TextC(g, bootNames[i], Pen2.Ui(11.5f), sel ? Theme.AccentNow : Theme.TextDim, b);
                int k = i;
                SettingsHit(b, delegate { St.BootStyle = boots[k]; St.SaveThrottled(); }, bootNames[i]);
            }

            y += 46;
            Pen2.Line(g, body.X, y, body.Right, y, Theme.LineSoft);
            y += 18;
            Pen2.Text(g, "关于", Pen2.Ui(12.5f, FontStyle.Bold), Theme.Text, body.X, y);
            y += 28;

            // 产品名 + 版本胶囊（版本/渠道只从 AppInfo 读，不写死）
            var nameFont = Pen2.Ui(15f, FontStyle.Bold);
            Pen2.Text(g, AppInfo.Product, nameFont, Theme.Text, body.X, y);
            string verText = AppInfo.Channel + " v" + AppInfo.Version;
            var verFont = Pen2.Ui(10f, FontStyle.Bold);
            float nameW = Pen2.Measure(g, AppInfo.Product, nameFont).Width;
            float verW = Pen2.Measure(g, verText, verFont).Width + 18f;
            var verB = new RectangleF(body.X + nameW + 12f, y - 2f, verW, 20f);
            Pen2.FillRound(g, verB, 10, Theme.Alpha(Theme.AccentNow, 34));
            Pen2.TextC(g, verText, verFont, Theme.AccentNow, verB);
            y += 26;

            Pen2.Text(g, AppInfo.Tagline + " · 纯 .NET / WinForms", Pen2.Ui(11f), Theme.TextSub, body.X, y);
            y += 22;

            string dirText = "数据目录：" + Log.Dir;
            Pen2.Text(g, Pen2.Ellipsis(g, dirText, Pen2.Ui(10.5f), body.Width - 4f),
                Pen2.Ui(10.5f), Theme.TextDim, body.X, y);
            y += 24;

            // 缓存占用 + 一键清理（封面 / 歌词 / 歌单快照可重建缓存；登录态与 AI 增强缓存不动）
            long cacheBytes = CacheMaintenance.TotalBytes(false);
            string cacheText = "缓存占用：" + CacheMaintenance.FormatBytes(cacheBytes) + "（可重建）";
            Pen2.TextL(g, Pen2.Ellipsis(g, cacheText, Pen2.Ui(10.5f), body.Width - 92f),
                Pen2.Ui(10.5f), Theme.TextDim, new RectangleF(body.X, y + 2f, body.Width - 88f, 20f));
            var clearCacheB = new Rectangle((int)(body.Right - 78f), (int)y, 76, 24);
            bool hovClearCache = Hover(clearCacheB);
            Pen2.FillRound(g, clearCacheB, 12, Theme.Alpha(Color.White, hovClearCache ? 15 : 8));
            Pen2.StrokeRound(g, clearCacheB, 12, Theme.Alpha(Color.White, hovClearCache ? 46 : 20), 1f);
            Pen2.TextC(g, "清理缓存", Pen2.Ui(10.5f), hovClearCache ? Theme.Text : Theme.TextSoft, clearCacheB);
            SettingsHit(clearCacheB, delegate
            {
                long freed = CacheMaintenance.Clear();
                Toast(freed > 0 ? "已清理 " + CacheMaintenance.FormatBytes(freed) + " 缓存" : "缓存已经是空的");
                Invalidate();
            }, "清理封面 / 歌词 / 歌单快照缓存（不影响登录、收藏与歌单）");
            y += 36;

            // 操作按钮：统一高度 / 圆角 / 间距，并补 hover 反馈
            // 三行全部按 body 宽度等分成两列（右侧留 2px 安全边），杜绝窄抽屉/缩放下最右列被裁切
            const float btnH = 34f, btnGap = 12f;
            float colW = (float)Math.Floor((body.Width - btnGap - 2f) / 2f);
            var openB = new Rectangle((int)body.X, (int)y, (int)colW, (int)btnH);
            bool hovOpen = Hover(openB);
            Pen2.FillRound(g, openB, 16, Theme.Alpha(Color.White, hovOpen ? 15 : 8));
            Pen2.StrokeRound(g, openB, 16, Theme.Alpha(Color.White, hovOpen ? 46 : 20), 1f);
            Pen2.TextC(g, "打开数据目录", Pen2.Ui(11.5f), hovOpen ? Theme.Text : Theme.TextSoft, openB);
            SettingsHit(openB, delegate
            {
                try { System.Diagnostics.Process.Start("explorer.exe", Log.Dir); } catch { }
            }, "资源管理器");

            var quitB = new Rectangle((int)(body.X + colW + btnGap), (int)y, (int)colW, (int)btnH);
            bool hovQuit = Hover(quitB);
            Pen2.FillRound(g, quitB, 16, Theme.Alpha(Theme.Danger, hovQuit ? 46 : 30));
            Pen2.StrokeRound(g, quitB, 16, Theme.Alpha(Theme.Danger, hovQuit ? 110 : 60), 1f);
            Pen2.TextC(g, "退出程序", Pen2.Ui(11.5f), Theme.DangerText, quitB);
            SettingsHit(quitB, delegate { Close(); }, "退出");

            // 第二行：重新观看新手引导（首启引导完成后，仍可从关于页重播）
            y += btnH + btnGap;
            var guideB = new Rectangle((int)body.X, (int)y, (int)colW, (int)btnH);
            bool hovGuide = Hover(guideB);
            Pen2.FillRound(g, guideB, 16, Theme.Alpha(Theme.AccentNow, hovGuide ? 40 : 22));
            Pen2.StrokeRound(g, guideB, 16, Theme.Alpha(Theme.AccentNow, hovGuide ? 96 : 56), 1f);
            Pen2.TextC(g, "重新观看新手引导", Pen2.Ui(11.5f), Theme.AccentNow, guideB);
            SettingsHit(guideB, delegate { OnboardingGuide.Show(this); }, "重新观看新手引导");

            // 恢复默认设置：只重置偏好，不动登录/收藏/歌单/队列/窗口位置
            var resetB = new Rectangle((int)(body.X + colW + btnGap), (int)y, (int)colW, (int)btnH);
            bool hovReset = Hover(resetB);
            Pen2.FillRound(g, resetB, 16, Theme.Alpha(Theme.Danger, hovReset ? 40 : 22));
            Pen2.StrokeRound(g, resetB, 16, Theme.Alpha(Theme.Danger, hovReset ? 100 : 56), 1f);
            Pen2.TextC(g, "恢复默认设置", Pen2.Ui(11.5f), Theme.DangerText, resetB);
            SettingsHit(resetB, ResetSettingsWithConfirm, "把播放/歌词/视觉等偏好恢复为默认（不影响收藏与登录）");

            y += btnH + btnGap;

            // 第三行：GitHub 检查更新 / 下载并自动替换重启（状态与点击逻辑在 MainForm.Update.cs）
            var updB = new Rectangle((int)body.X, (int)y, (int)colW, (int)btnH);
            bool hovUpd = Hover(updB);
            bool updHot = _updState == 3 || _updState == 4;
            Pen2.FillRound(g, updB, 16, updHot
                ? Theme.Alpha(Theme.AccentNow, hovUpd ? 60 : 44)
                : Theme.Alpha(Color.White, hovUpd ? 15 : 8));
            Pen2.StrokeRound(g, updB, 16, updHot
                ? Theme.Alpha(Theme.AccentNow, 110)
                : Theme.Alpha(Color.White, hovUpd ? 46 : 20), 1f);
            Pen2.TextC(g, UpdateButtonLabel(), Pen2.Ui(11.5f),
                updHot ? Theme.AccentNow : (hovUpd ? Theme.Text : Theme.TextSoft), updB);
            SettingsHit(updB, UpdateCheckClicked, "检查 GitHub 新版本，支持应用内下载并自动替换重启");

            // 更新日志 / 公告：查看官方公告、版本历史与 GitHub Release 说明
            var logB = new Rectangle((int)(body.X + colW + btnGap), (int)y, (int)colW, (int)btnH);
            bool hovLog = Hover(logB);
            Pen2.FillRound(g, logB, 16, Theme.Alpha(Color.White, hovLog ? 15 : 8));
            Pen2.StrokeRound(g, logB, 16, Theme.Alpha(Color.White, hovLog ? 46 : 20), 1f);
            Pen2.TextC(g, "更新日志 / 公告", Pen2.Ui(11.5f), hovLog ? Theme.Text : Theme.TextSoft, logB);
            if (_updState == 3)
                g.FillEllipse(Pen2.B(Theme.AccentNow), logB.Right - 13, logB.Y + 7, 5, 5);
            SettingsHit(logB, OpenUpdateLogClicked, "查看官方公告、版本更新日志与 GitHub 最新发布说明");

            y += btnH;

            // ---- 加入社群：QQ 群 / QQ 频道（点击卡片用默认浏览器打开官方邀请短链，QQ 会接管唤起加群页）----
            y += 20;
            Pen2.Line(g, body.X, y, body.Right, y, Theme.LineSoft);
            y += 16;
            Pen2.Text(g, "加入社群", Pen2.Ui(12.5f, FontStyle.Bold), Theme.Text, body.X, y);
            y += 26;

            float socialGap = 14f;
            float socialW = (body.Width - socialGap) / 2f;
            PaintSocialCard(g, body, body.X, y, socialW, 192f,
                "QQ 群", "群号 " + SocialGroupId, SocialGroupUrl,
                GetSocialQr(SocialGroupUrl, ref _socialQrGroup));
            PaintSocialCard(g, body, body.X + socialW + socialGap, y, socialW, 192f,
                "QQ 频道", "频道号 " + SocialChannelId, SocialChannelUrl,
                GetSocialQr(SocialChannelUrl, ref _socialQrChannel));
            y += 192f;

            // 底部避让：悬浮播放胶囊（含其上方的进度条/时间）会盖住最底内容，
            // 多留一个胶囊高度，让滚到底时两张卡片和“点击加入”都在播放条上方、可点。
            y += Theme.PlayerH;

            g.Restore(clipState);
            // 内容高度算到最后一块（社群卡片）的底边，再加一段安全留白，
            // 避免滚到底时按钮被底部悬浮胶囊压住。
            _setContentH = (y - topY) + _setScroll + 28;
            float maxScroll = Math.Max(0f, _setContentH - body.Height);
            if (_setScroll > maxScroll) _setScroll = maxScroll;
            if (_setScroll < 0f) _setScroll = 0f;

            // 右侧滚动指示条（内容超出可视区才画）
            if (maxScroll > 1f)
            {
                float thumbH = Math.Max(32f, body.Height * (body.Height / _setContentH));
                float thumbY = body.Y + (body.Height - thumbH) * (_setScroll / maxScroll);
                Pen2.FillRound(g, new RectangleF(body.Right + 4, thumbY, 3, thumbH), 1.5f,
                    Theme.Alpha(Theme.Text, 56));
            }
        }

        // ---------------- 关于页：QQ 群 / QQ 频道 ----------------
        // 官方邀请短链（由用户提供的群/频道二维码解码得到）。点击卡片用默认浏览器打开，
        // 已安装 QQ 时会由 QQ 接管并直接进入加群/加频道页。
        private const string SocialGroupId = "1139039072";
        private const string SocialGroupUrl = "https://qm.qq.com/q/vjAZqccqwS";
        private const string SocialChannelId = "pd36500711";
        private const string SocialChannelUrl = "https://pd.qq.com/s/gc5vuvj0bj";

        private static bool[,] _socialQrGroup;
        private static bool[,] _socialQrChannel;

        private static bool[,] GetSocialQr(string url, ref bool[,] cache)
        {
            if (cache == null) cache = Qr.Encode(url);
            return cache;
        }

        private void PaintSocialCard(Graphics g, Rectangle body, float x, float y, float w, float h,
            string name, string idText, string url, bool[,] qr)
        {
            var card = new Rectangle((int)x, (int)y, (int)w, (int)h);
            bool hov = Hover(card);
            Color brand = Theme.SourceColor(Src.QQ);

            Pen2.FillRound(g, card, 14, Theme.Alpha(Color.White, hov ? 15 : 8));
            Pen2.StrokeRound(g, card, 14, Theme.Alpha(brand, hov ? 130 : 58), 1f);

            // 二维码（白底圆角，模块整数对齐，保证可扫）
            const int qs = 96;
            var qbox = new Rectangle(card.X + (card.Width - qs) / 2, card.Y + 14, qs, qs);
            if (qr != null) PaintQr(g, qbox, qr);
            else Pen2.FillRound(g, qbox, 10, Color.White);

            float ty = qbox.Bottom + 8;
            Pen2.TextC(g, name, Pen2.Ui(12f, FontStyle.Bold), Theme.Text,
                new RectangleF(card.X, ty, card.Width, 18));
            ty += 19;
            Pen2.TextC(g, idText, Pen2.Ui(10f), Theme.TextDim,
                new RectangleF(card.X, ty, card.Width, 15));

            // 底部“点击加入”胶囊（仅视觉，整卡都可点）
            ty += 19;
            var joinB = new RectangleF(card.X + 20, ty, card.Width - 40, 22);
            Pen2.FillRound(g, joinB, 11, Theme.Alpha(brand, hov ? 42 : 24));
            Pen2.TextC(g, "点击加入", Pen2.Ui(10.5f, FontStyle.Bold), brand, joinB);

            string urlCap = url;
            SettingsHit(card, delegate { OpenSocialUrl(urlCap); }, "用 QQ 打开" + name);
        }

        private void OpenSocialUrl(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception ex)
            {
                Log.Warn("打开社群邀请链接失败：" + ex.Message);
                try { Clipboard.SetText(url); } catch { }
                Toast("未能自动打开浏览器，邀请链接已复制：" + url);
            }
        }

        private float SettingToggle(Graphics g, Rectangle body, float y, string title, string sub, bool on, Action toggle)
        {
            var row = new Rectangle(body.X, (int)y, body.Width, 42);
            if (Hover(row)) Pen2.FillRound(g, row, 10, Theme.Alpha(Color.White, 6));
            Pen2.Text(g, title, Pen2.Ui(12.5f, FontStyle.Bold), Theme.TextSoft, body.X + 4, y + 2);
            // 副标题限制在开关左侧，避免长说明叠到右侧开关上（渲染/音频设置区曾出现过的重叠）。
            Pen2.Text(g, Pen2.Ellipsis(g, sub ?? "", Pen2.Ui(10.5f), Math.Max(40f, body.Width - 66f)),
                Pen2.Ui(10.5f), Theme.TextDim, body.X + 4, y + 21);

            var sw = new Rectangle(body.Right - 50, (int)y + 9, 42, 22);
            Pen2.FillRound(g, sw, 11, on ? Theme.AccentNow : Theme.Alpha(Color.White, 26));
            g.FillEllipse(Pen2.B(Color.White), sw.X + (on ? 21 : 2), sw.Y + 2, 18, 18);
            SettingsHit(row, toggle, title);
            return y + 44;
        }

        /// <summary>自定义全局快捷键录制行：点击右侧键帽后按键，带清除按钮。</summary>
        private float SettingHotkey(Graphics g, Rectangle body, float y, string title, string spec, int slot)
        {
            var row = new Rectangle(body.X, (int)y, body.Width, 46);
            if (Hover(row)) Pen2.FillRound(g, row, 10, Theme.Alpha(Color.White, 6));
            bool capturing = _hotkeyCapture == slot;
            Pen2.Text(g, title, Pen2.Ui(12.5f, FontStyle.Bold), Theme.TextSoft, body.X + 4, y + 2);
            Pen2.Text(g, capturing ? "请按下组合键，Esc 取消" : "点击右侧键帽录制 · 全局生效",
                Pen2.Ui(10.5f), capturing ? Theme.AccentNow : Theme.TextDim, body.X + 4, y + 21);

            int clearW = string.IsNullOrEmpty(spec) || capturing ? 0 : 40;
            int keyW = clearW > 0 ? 120 : 166;
            var keyB = new Rectangle(body.Right - clearW - (clearW > 0 ? 6 : 0) - keyW, (int)y + 9, keyW, 28);
            if (clearW > 0)
            {
                var clearB = new Rectangle(body.Right - clearW, (int)y + 9, clearW, 28);
                Pen2.FillRound(g, clearB, 14, Theme.Alpha(Color.White, 8));
                Pen2.TextC(g, "清除", Pen2.Ui(10.5f), Theme.TextDim, clearB);
                SettingsHit(clearB, delegate { ClearHotkey(slot); }, "清除" + title);
            }

            bool hov = Hover(keyB);
            Pen2.FillRound(g, keyB, 14,
                capturing ? Theme.Alpha(Theme.AccentNow, 36)
                : (hov ? Theme.Alpha(Color.White, 18) : Theme.Alpha(Color.White, 9)));
            Pen2.StrokeRound(g, keyB, 14,
                capturing ? Theme.AccentNow : Theme.Alpha(Color.White, hov ? 42 : 22), 1f);
            string label = capturing ? "请按快捷键…" : HotkeySpec.Display(spec);
            Pen2.TextC(g, label, Pen2.Ui(10.5f, capturing || string.IsNullOrEmpty(spec) ? FontStyle.Bold : FontStyle.Regular),
                capturing ? Theme.AccentNow : (string.IsNullOrEmpty(spec) ? Theme.TextDim : Theme.Text), keyB);
            SettingsHit(keyB, delegate { StartHotkeyCapture(slot); }, "录制" + title);

            return y + 48;
        }

        private void ClearHotkey(int slot)
        {
            SetHotkeySlot(slot, "");
            _hotkeyCapture = 0;
            St.Save();
            RebindCustomHotkeys();
            Toast("已清除" + HotkeySlotName(slot) + "快捷键");
            Invalidate();
        }

        /// <summary>设置面板的分节标题（带回分隔线）。</summary>
        private float SettingsSection(Graphics g, Rectangle body, float y, string title)
        {
            y += 10;
            Pen2.Line(g, body.X, y, body.Right, y, Theme.LineSoft);
            y += 14;
            Pen2.Text(g, title, Pen2.Ui(12.5f, FontStyle.Bold), Theme.Text, body.X, y);
            return y + 26;
        }

        /// <summary>设置面板的分段按钮组：一行等分按钮，选中是强调色。</summary>
        /// <summary>选一张本地图片当背景。选中后立即生效，无需重启。</summary>
        private void PickCustomBackground()
        {
            using (var dlg = new System.Windows.Forms.OpenFileDialog())
            {
                dlg.Title = "选择背景（图片或视频）";
                // 视频背景还没做通：WPF 的 RenderTargetBitmap 抓不到 VideoDrawing 的画面（硬件合成层取不到），
                // 要支持视频得走 DirectShow SampleGrabber 那条路，先用图片。
                dlg.Filter = "图片或视频|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif;*.mp4;*.mkv;*.webm;*.avi;*.mov;*.wmv;*.m4v|所有文件|*.*";
                dlg.CheckFileExists = true;
                if (dlg.ShowDialog(this) != System.Windows.Forms.DialogResult.OK) return;
                St.CustomBgPath = dlg.FileName;
                St.Save();
                Toast("背景已改为 " + System.IO.Path.GetFileName(dlg.FileName));
                Invalidate();
            }
        }

        /// <summary>系统调色板选歌词颜色；确认后写入并立即刷新。</summary>
        private void PickLyricColor()
        {
            using (var dlg = new System.Windows.Forms.ColorDialog())
            {
                dlg.FullOpen = true;
                try { dlg.Color = St.LyricColor; } catch { }
                if (dlg.ShowDialog(this) != System.Windows.Forms.DialogResult.OK) return;
                St.LyricColorHex = Settings.FormatHex(dlg.Color);
                St.SaveThrottled();
                Toast("歌词颜色已更新");
                Invalidate();
            }
        }

        /// <summary>恢复默认设置前二次确认；登录/收藏/歌单/队列/窗口位置保留。</summary>
        private void ResetSettingsWithConfirm()
        {
            var r = System.Windows.Forms.MessageBox.Show(this,
                "将把播放、歌词、视觉、后台等偏好恢复为默认值。\n\n" +
                "不会清除：登录状态、本地收藏、歌单、播放队列、搜索历史和窗口位置。\n" +
                "音频后端、全局热键、托盘等设置重启后完全生效。\n\n确定恢复默认？",
                "恢复默认设置",
                System.Windows.Forms.MessageBoxButtons.OKCancel,
                System.Windows.Forms.MessageBoxIcon.Warning);
            if (r != System.Windows.Forms.DialogResult.OK) return;
            St.ResetPreferences();
            if (St.GlobalMediaKeys) RegisterGlobalHotkeys();
            else UnregisterGlobalHotkeys();
            RebindCustomHotkeys();
            if (_smtc != null) _smtc.SetEnabled(St.GlobalMediaKeys);
            Toast("已恢复默认设置，部分项重启后生效");
            Invalidate();
        }

        private float SettingSegment(Graphics g, Rectangle body, float y, string title,
            string[] ids, string[] names, string val, Action<string> set)
        {
            Pen2.Text(g, title, Pen2.Ui(12.5f), Theme.Text, body.X, y);
            y += 24;
            float gap = 6f;
            int n = ids.Length;
            float w = (body.Width - gap * (n - 1)) / n;
            for (int i = 0; i < n; i++)
            {
                var b = new Rectangle((int)(body.X + i * (w + gap)), (int)y, (int)w, 28);
                bool sel = val == ids[i];
                Pen2.FillRound(g, b, 14, sel ? Theme.Alpha(Theme.AccentNow, 34) : Theme.Alpha(Color.White, 8));
                string label = names.Length > i ? names[i] : ids[i];
                Pen2.TextC(g, label, Pen2.Ui(11f), sel ? Theme.AccentNow : Theme.TextDim, b);
                string id = ids[i];
                SettingsHit(b, delegate { set(id); }, label);
            }
            return y + 38;
        }

        // ---- 调音台 ----

        private float[] _eqDrag;

        private void PaintMixerBody(Graphics g, Rectangle body)
        {
            // 自渲染内核已启用：十段均衡直接作用在 PCM 输出链路（EQ 默认关闭，用户启用后实时生效）。
            var eq = St.Eq;
            int n = eq.Bands.Length;
            if (_eqDrag == null || _eqDrag.Length != n) _eqDrag = new float[n];
            EqDeviceProfile profile = EqState.FindDeviceProfile(eq.DeviceProfile);

            Pen2.TextL(g, "十段均衡 · " + (eq.Enabled ? "已启用" : "已关闭"), Pen2.Ui(11f), Theme.TextDim,
                new RectangleF(body.X + 2, body.Y, 150, 24));

            // 启用/重置放在标题同一行右侧：抽屉高度被顶栏与播放条收窄后，
            // 原来独占一行会把预设和推子挤出面板，压到播放条上。
            var rsR = new Rectangle(body.Right - 50, body.Y - 1, 48, 24);
            var enR = new Rectangle(rsR.X - 6 - 68, body.Y - 1, 68, 24);
            Pen2.FillRound(g, enR, 12, eq.Enabled ? Theme.AccentNow : Theme.Alpha(Color.White, 14));
            Pen2.TextC(g, eq.Enabled ? "启用中" : "已关闭", Pen2.Ui(10.5f, FontStyle.Bold),
                eq.Enabled ? Theme.OnAccent : Theme.TextDim, enR);
            AddHit(enR, delegate
            {
                eq.Enabled = !eq.Enabled;
                St.SaveThrottled();
                if (Engine != null) Engine.SyncEq(St.Eq.Enabled, St.Eq.Bands);
            }, "开关均衡");

            Pen2.FillRound(g, rsR, 12, Theme.Alpha(Color.White, 10));
            Pen2.TextC(g, "重置", Pen2.Ui(10.5f), Theme.TextDim, rsR);
            AddHit(rsR, delegate
            {
                for (int i = 0; i < St.Eq.Bands.Length; i++) St.Eq.Bands[i] = 0;
                St.Eq.Preset = "";
                St.Eq.DeviceProfile = "";
                St.SaveThrottled();
                if (Engine != null) Engine.SyncEq(St.Eq.Enabled, St.Eq.Bands);
                Toast("均衡已重置为平直");
            }, "重置均衡");

            // ---- 设备适配：按热门蓝牙耳机/音箱的真实频响缺陷生成温和修正曲线 ----
            float devY = body.Y + 29f;
            Pen2.TextL(g, "设备适配", Pen2.Ui(10.5f), Theme.TextDim,
                new RectangleF(body.X + 2, devY, 54, 26));
            const int detectW = 60, devGap = 6;
            var devPick = new Rectangle(body.X + 58, (int)devY, body.Width - 58 - 2 - detectW - devGap, 26);
            var detectB = new Rectangle(devPick.Right + devGap, (int)devY, detectW, 26);
            bool hasProfile = profile != null;
            bool devHover = Hover(devPick);
            Pen2.FillRound(g, devPick, 13, hasProfile
                ? Theme.Alpha(Theme.AccentNow, 28)
                : Theme.Alpha(Color.White, devHover ? 14 : 8));
            Pen2.StrokeRound(g, devPick, 13, hasProfile
                ? Theme.Alpha(Theme.AccentNow, 96)
                : Theme.Alpha(Color.White, devHover ? 42 : 18), 1f);
            string devLabel = hasProfile ? profile.Name : "选择设备适配…";
            Pen2.TextL(g, Pen2.Ellipsis(g, devLabel, Pen2.Ui(10f), devPick.Width - 30),
                Pen2.Ui(10f), hasProfile ? Theme.Text : Theme.TextDim,
                new RectangleF(devPick.X + 9, devPick.Y, devPick.Width - 30, devPick.Height));
            Pen2.TextR(g, "▾", Pen2.Ui(10f), hasProfile ? Theme.AccentNow : Theme.TextDim,
                new RectangleF(devPick.Right - 22, devPick.Y, 16, devPick.Height));
            AddHit(devPick, delegate { OpenEqDevicePicker(); }, "选择设备适配");

            bool detHover = Hover(detectB);
            Pen2.FillRound(g, detectB, 13, Theme.Alpha(Color.White, detHover ? 14 : 8));
            Pen2.StrokeRound(g, detectB, 13, Theme.Alpha(Color.White, detHover ? 42 : 18), 1f);
            Pen2.TextC(g, "识别当前", Pen2.Ui(9.5f), detHover ? Theme.Text : Theme.TextDim, detectB);
            AddHit(detectB, delegate { IdentifyCurrentEqDevice(); }, "按当前输出设备名自动匹配适配");

            // 状态行：已选设备显示针对的缺陷（推子被手动改过会标注「已微调」）；未选显示当前输出设备名。
            string devSub;
            if (hasProfile)
            {
                bool tweaked = !EqBandsMatchProfile(eq.Bands, profile.Bands);
                devSub = (tweaked ? "已微调 · " : "") + "缺陷：" + profile.Defect;
            }
            else
            {
                devSub = "当前输出：" + CurrentOutputDeviceName() + " · 可选设备或点「识别当前」";
            }
            Pen2.TextL(g, Pen2.Ellipsis(g, devSub, Pen2.Ui(9f), body.Width - 4),
                Pen2.Ui(9f), Theme.TextFaint,
                new RectangleF(body.X + 2, devY + 29, body.Width - 4, 15));

            // 预设网格：5 列紧凑排版，10 个精选预设完整放进收窄后的抽屉
            var presetNames = new List<string>(EqState.Presets.Keys);
            const int eqCols = 5;
            int eqRows = (presetNames.Count + eqCols - 1) / eqCols;
            float presetY = body.Y + 74f;
            float gap = 6f;
            float pw = (body.Width - 8 - gap * (eqCols - 1)) / eqCols;
            const float ph = 24f, pgap = 5f;
            for (int i = 0; i < presetNames.Count; i++)
            {
                int row = i / eqCols, col = i % eqCols;
                var b = new Rectangle((int)(body.X + 4 + col * (pw + gap)),
                                      (int)(presetY + row * (ph + pgap)), (int)pw, (int)ph);
                bool sel = eq.Preset == presetNames[i];
                Pen2.FillRound(g, b, 12, sel ? Theme.Alpha(Theme.AccentNow, 34) : Theme.Alpha(Color.White, 8));
                Pen2.TextC(g, presetNames[i], Pen2.Ui(10.5f), sel ? Theme.AccentNow : Theme.TextDim, b);
                string key = presetNames[i];
                AddHit(b, delegate { eq.Preset = key; eq.DeviceProfile = ""; ApplyEqPreset(key); }, key);
            }
            float presetBlockH = eqRows * (ph + pgap) - pgap;

            // 竖向推子：上方留数值标签、下方留频率标签与说明，保证不出抽屉底边
            float top = presetY + presetBlockH + 24;
            float bottom = body.Bottom - 42;
            if (bottom - top < 70) bottom = top + 70;
            float areaH = bottom - top;
            float mid = (top + bottom) / 2f;
            float barW = (body.Width - 12) / n;

            EqTop = top;
            EqAreaH = areaH;
            EqBarW = barW;

            for (int i = 0; i < n; i++)
            {
                float bx = body.X + 6 + i * barW + barW / 2f;
                Pen2.FillRound(g, new RectangleF(bx - 1.5f, top, 3, areaH), 1.5f, Theme.Alpha(Color.White, 22));
                Pen2.Line(g, bx - 5, mid, bx + 5, mid, Theme.Alpha(Color.White, 34));

                float v = Math.Max(-12, Math.Min(12, eq.Bands[i]));
                float ky = mid - v / 12f * (areaH / 2f - 8);
                if (ky < mid) Pen2.FillRound(g, new RectangleF(bx - 2.5f, ky, 5, mid - ky), 2.5f, Theme.AccentNow);
                else if (ky > mid) Pen2.FillRound(g, new RectangleF(bx - 2.5f, mid, 5, ky - mid), 2.5f, Theme.Alpha(Theme.AccentNow, 120));

                g.FillEllipse(Pen2.B(Theme.Text), bx - 6, ky - 6, 12, 12);
                if (Hover(new Rectangle((int)(bx - barW / 2f), (int)top, (int)barW, (int)areaH)))
                    Pen2.DrawGlow(g, Theme.AccentNow, bx, ky, 12, 0.5f);

                if (i % 2 == 0)
                {
                    string lbl = EqState.Freqs[i] >= 1000 ? (EqState.Freqs[i] / 1000) + "k" : EqState.Freqs[i].ToString();
                    Pen2.TextC(g, lbl, Pen2.Ui(9f), Theme.TextFaint,
                        new RectangleF(bx - barW / 2f, bottom + 8, barW, 14));
                }
                Pen2.TextC(g, v.ToString("+0;-0;0"), Pen2.Mono(9f), Theme.TextDim,
                    new RectangleF(bx - barW / 2f, top - 20, barW, 14));

                int idx = i;
                var hitR = new Rectangle((int)(bx - barW / 2f), (int)top - 6, (int)barW, (int)areaH + 12);
                AddHit(hitR, delegate { EqDragIndex = idx; ApplyEqAt(idx, MousePos.Y); }, "拖动调整");
            }

            Pen2.TextL(g, "注：十段均衡与设备适配均实时生效；适配后仍可拖动推子微调。",
                Pen2.Ui(9.5f), Theme.TextFaint,
                new RectangleF(body.X + 2, body.Bottom - 20, body.Width - 4, 16));
        }

        private static bool EqBandsMatchProfile(float[] bands, float[] profile)
        {
            if (bands == null || profile == null) return false;
            for (int i = 0; i < bands.Length && i < profile.Length; i++)
                if (Math.Abs(bands[i] - profile[i]) > 0.05f) return false;
            return true;
        }

        /// <summary>打开应用内液态玻璃设备选择器，默认定位到当前已选设备所在品牌。</summary>
        private void OpenEqDevicePicker()
        {
            string curId = St.Eq.DeviceProfile ?? "";
            int giSel = 0;
            int selRow = -1;
            if (!string.IsNullOrEmpty(curId))
            {
                for (int gi = 0; gi < EqState.DeviceGroups.Length; gi++)
                {
                    string[] grp = EqState.DeviceGroups[gi];
                    if (grp == null || grp.Length < 2) continue;
                    int row = 0;
                    bool found = false;
                    for (int k = 1; k < grp.Length; k++)
                    {
                        if (grp[k] == null) continue;
                        if (string.Equals(grp[k], curId, StringComparison.OrdinalIgnoreCase))
                        {
                            found = true;
                            selRow = row;
                            break;
                        }
                        if (EqState.FindDeviceProfile(grp[k]) != null) row++;
                    }
                    if (found) { giSel = gi; break; }
                }
            }
            _eqDeviceGroup = giSel;
            // 当前设备在分组后半段时先滚到大致可见的位置，避免打开后还要自己找。
            _eqDeviceScroll = selRow > 3 ? (selRow - 3) * 52f : 0f;
            if (_eqDeviceScroll < 0f) _eqDeviceScroll = 0f;
            _eqDeviceMaxScroll = 0f;
            EqDevicePickerOpen = true;
            Invalidate();
        }

        /// <summary>应用内液态玻璃「设备适配」选择器：左侧品牌分组、右侧设备列表，支持滚轮与 Esc/点外关闭。</summary>
        private void PaintEqDevicePicker(Graphics g)
        {
            if (Panel != PanelKind.Mixer)
            {
                EqDevicePickerOpen = false;
                _eqDeviceAnim = 0f;
                return;
            }
            if (!EqDevicePickerOpen && _eqDeviceAnim <= 0.002f) return;

            bool interactive = EqDevicePickerOpen;
            float mt = Ease.OutCubic(Ease.Clamp01(_eqDeviceAnim));
            if (mt <= 0.002f) return;
            int op = (int)(255 * mt);
            bool prevSuppress = _suppressHits;
            if (!interactive) _suppressHits = true;
            try
            {
                // 轻遮罩 + 任意处点击关闭（保留抽屉和当前曲线）
                g.FillRectangle(Pen2.B(Color.FromArgb((int)(78 * mt), 3, 5, 11)), 0, 0, VW, VH);

                int w = Math.Min(660, VW - 32);
                int h = Math.Min(470, VH - 80);
                if (w < 360) { w = VW; }
                if (h < 260) { h = VH; }
                int x = (VW - w) / 2;
                int y = (VH - h) / 2 + (int)((1f - mt) * 16f);
                var box = new Rectangle(x, y, w, h);
                _eqDeviceBox = box;

                Pen2.Shadow(g, box, 22, (int)(135 * mt), 7);
                bool glass = false;
                if (St != null && St.Glass && _backBuf != null)
                {
                    bool lightPicker = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                    Color pickerTint = lightPicker
                        ? Theme.Blend(Theme.BgLift, Color.White, 0.38f)
                        : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.32f);
                    glass = PaintGlassSurface(g, "popover", box, 22, pickerTint, 0f,
                        lightPicker ? 0.54f : 0.38f, mt);
                }
                if (!glass) Pen2.FillRound(g, box, 22, Theme.Alpha(Theme.SurfaceElevated, op));
                Pen2.StrokeRound(g, box, 22, Theme.Alpha(Theme.Line, op), 1f);
                var inner = new Rectangle(box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2);
                Pen2.StrokeRound(g, inner, 21, Theme.Alpha(Color.White, (int)(16 * mt)), 1f);
                AddHit(box, delegate { }, null, CursorKind.Default);

                // 顶部：声波胶囊图标 + 标题 + 说明 + 识别当前 / 关闭
                var icon = new Rectangle(box.X + 18, box.Y + 16, 30, 30);
                Pen2.FillRound(g, icon, 9, Theme.Alpha(Theme.AccentNow, (int)(54 * mt)));
                using (var pen = new Pen(Theme.Alpha(Theme.AccentNow, op), 2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    float cxp = icon.X + icon.Width / 2f;
                    float[] hs = { 4f, 9f, 13f, 8f, 4f };
                    for (int i = 0; i < hs.Length; i++)
                    {
                        float lx = cxp - 8f + i * 4f;
                        g.DrawLine(pen, lx, icon.Y + 15f - hs[i] / 2f, lx, icon.Y + 15f + hs[i] / 2f);
                    }
                }
                Pen2.TextL(g, "设备适配", Pen2.Ui(15f, FontStyle.Bold), Theme.Alpha(Theme.Text, op),
                    new RectangleF(box.X + 58, box.Y + 11, 260, 23));
                Pen2.TextL(g, EqState.DeviceProfiles.Count + " 条设备档案 · 按真实频响缺陷温和补偿", Pen2.Ui(10f),
                    Theme.Alpha(Theme.TextDim, op), new RectangleF(box.X + 58, box.Y + 34, 340, 17));

                var closeR = new Rectangle(box.Right - 18 - 30, box.Y + 16, 30, 30);
                bool closeHov = interactive && Hover(closeR);
                float closeT = closeHov ? HoverA(closeR) : 0f;
                if (closeT > 0.01f) Pen2.FillRound(g, closeR, 15, Theme.Alpha(Color.White, (int)(18 * closeT * mt)));
                Color closeC = Pen2.Lerp(Theme.Alpha(Theme.TextDim, op), Theme.Alpha(Theme.Text, op), closeT);
                using (var pen = new Pen(closeC, 1.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    float cx2 = closeR.X + closeR.Width / 2f, cy2 = closeR.Y + closeR.Height / 2f;
                    g.DrawLine(pen, cx2 - 4.5f, cy2 - 4.5f, cx2 + 4.5f, cy2 + 4.5f);
                    g.DrawLine(pen, cx2 + 4.5f, cy2 - 4.5f, cx2 - 4.5f, cy2 + 4.5f);
                }
                if (interactive) AddHit(closeR, delegate { EqDevicePickerOpen = false; }, "关闭");

                var idR = new Rectangle(closeR.X - 10 - 88, box.Y + 18, 88, 28);
                bool idHov = interactive && Hover(idR);
                float idT = idHov ? HoverA(idR) : 0f;
                Pen2.FillRound(g, idR, 14, Theme.Alpha(Theme.AccentNow, (int)((18 + 20 * idT) * mt)));
                Pen2.StrokeRound(g, idR, 14, Theme.Alpha(Theme.AccentNow, (int)((74 + 48 * idT) * mt)), 1f);
                Pen2.TextC(g, "识别当前", Pen2.Ui(9.5f, FontStyle.Bold), Theme.Alpha(Theme.AccentNow, op), idR);
                if (interactive) AddHit(idR, delegate
                {
                    if (IdentifyCurrentEqDevice()) EqDevicePickerOpen = false;
                }, "按当前输出设备名自动匹配适配");

                Pen2.Line(g, box.X + 16, box.Y + 62, box.Right - 16, box.Y + 62, Theme.Alpha(Color.White, (int)(15 * mt)), 1f);

                // 左侧品牌分组
                var left = new Rectangle(box.X + 14, box.Y + 72, 174, box.Height - 86);
                if (left.Height < 160) { left = new Rectangle(box.X + 14, box.Y + 72, 174, Math.Max(80, box.Height - 86)); }
                Pen2.FillRound(g, left, 14, Theme.Alpha(Color.White, (int)(7 * mt)));
                const int groupRowH = 31;
                int gy = left.Y + 6;
                for (int gi = 0; gi < EqState.DeviceGroups.Length; gi++)
                {
                    string[] grp = EqState.DeviceGroups[gi];
                    if (grp == null || grp.Length < 2) continue;
                    int count = 0;
                    for (int k = 1; k < grp.Length; k++)
                        if (grp[k] != null && EqState.FindDeviceProfile(grp[k]) != null) count++;
                    if (count == 0) continue;

                    var gr = new Rectangle(left.X + 5, gy, left.Width - 10, groupRowH - 2);
                    bool sel = gi == _eqDeviceGroup;
                    bool hov = interactive && Hover(gr);
                    float ht = hov ? HoverA(gr) : 0f;
                    if (sel) Pen2.FillRound(g, gr, 9, Theme.Alpha(Theme.AccentNow, (int)(32 * mt)));
                    else if (ht > 0.01f) Pen2.FillRound(g, gr, 9, Theme.Alpha(Color.White, (int)(11 * ht * mt)));
                    if (sel) Pen2.FillRound(g, new Rectangle(gr.X + 3, gr.Y + 8, 3, gr.Height - 16), 1.5f, Theme.Alpha(Theme.AccentNow, op));

                    string gname = Pen2.Ellipsis(g, grp[0], Pen2.Ui(10.5f, sel ? FontStyle.Bold : FontStyle.Regular), gr.Width - 40);
                    Pen2.TextL(g, gname, Pen2.Ui(10.5f, sel ? FontStyle.Bold : FontStyle.Regular),
                        Theme.Alpha(sel ? Theme.Text : Theme.TextSoft, op), new RectangleF(gr.X + 12, gr.Y, gr.Width - 40, gr.Height));
                    Pen2.TextR(g, count.ToString(), Pen2.Ui(9f), Theme.Alpha(sel ? Theme.AccentNow : Theme.TextFaint, op),
                        new RectangleF(gr.X + gr.Width - 28, gr.Y, 20, gr.Height));

                    int giCopy = gi;
                    if (interactive) AddHit(gr, delegate
                    {
                        if (_eqDeviceGroup != giCopy)
                        {
                            _eqDeviceGroup = giCopy;
                            _eqDeviceScroll = 0f;
                            _eqDeviceMaxScroll = 0f;
                        }
                        Invalidate();
                    }, "查看" + grp[0]);
                    gy += groupRowH;
                }

                // 左下角：关闭设备适配（保留当前曲线）
                Pen2.Line(g, left.X + 10, left.Bottom - 39, left.Right - 10, left.Bottom - 39, Theme.Alpha(Color.White, (int)(14 * mt)), 1f);
                var offR = new Rectangle(left.X + 5, left.Bottom - 33, left.Width - 10, 27);
                bool hasCur = EqState.FindDeviceProfile(St.Eq.DeviceProfile) != null;
                bool offHov = interactive && Hover(offR);
                float offT = offHov ? HoverA(offR) : 0f;
                if (offT > 0.01f) Pen2.FillRound(g, offR, 9, Theme.Alpha(Color.White, (int)(11 * offT * mt)));
                Pen2.TextL(g, "关闭设备适配", Pen2.Ui(9.5f), Theme.Alpha(hasCur ? Theme.TextSoft : Theme.TextFaint, op), offR, 10f);
                if (interactive) AddHit(offR, delegate
                {
                    ApplyEqDeviceProfile("", true);
                    EqDevicePickerOpen = false;
                }, "关闭设备适配（保留当前曲线）");

                // 右侧：当前分组的设备列表
                string[] curGroup = EqState.DeviceGroups[_eqDeviceGroup];
                var ids = new List<EqDeviceProfile>();
                if (curGroup != null)
                {
                    for (int k = 1; k < curGroup.Length; k++)
                    {
                        EqDeviceProfile p = curGroup[k] == null ? null : EqState.FindDeviceProfile(curGroup[k]);
                        if (p != null) ids.Add(p);
                    }
                }
                var list = new Rectangle(left.Right + 8, box.Y + 72, box.Right - 14 - (left.Right + 8), box.Height - 86);
                const int listHead = 27;
                const int footH = 34;
                var rowsArea = new Rectangle(list.X, list.Y + listHead, list.Width,
                    Math.Max(60, list.Height - listHead - footH - 8));
                _eqDeviceListRect = rowsArea;

                string gtitle = curGroup == null ? "" : curGroup[0];
                Pen2.TextL(g, gtitle, Pen2.Ui(11.5f, FontStyle.Bold), Theme.Alpha(Theme.Text, op),
                    new RectangleF(list.X + 4, list.Y, 220, 22));
                Pen2.TextR(g, ids.Count + " 款", Pen2.Ui(9.5f), Theme.Alpha(Theme.TextDim, op),
                    new RectangleF(list.X + list.Width - 120, list.Y, 116, 22));

                const int rowH = 48, rowGap = 4;
                float contentH = ids.Count * (rowH + rowGap) - rowGap;
                _eqDeviceMaxScroll = Math.Max(0f, contentH - rowsArea.Height);
                if (_eqDeviceScroll > _eqDeviceMaxScroll) _eqDeviceScroll = _eqDeviceMaxScroll;
                if (_eqDeviceScroll < 0f) _eqDeviceScroll = 0f;

                string curId = St.Eq.DeviceProfile ?? "";
                var savedClip = g.Clip;
                g.SetClip(rowsArea);
                EqDeviceProfile hoveredProfile = null;
                for (int i = 0; i < ids.Count; i++)
                {
                    float ry = rowsArea.Y + i * (rowH + rowGap) - _eqDeviceScroll;
                    if (ry > rowsArea.Bottom) break;
                    if (ry + rowH < rowsArea.Y) continue;
                    var rr = new Rectangle(rowsArea.X, (int)Math.Round(ry),
                        rowsArea.Width - (_eqDeviceMaxScroll > 1f ? 10 : 0), rowH);
                    EqDeviceProfile p = ids[i];
                    bool sel = string.Equals(curId, p.Id, StringComparison.OrdinalIgnoreCase);
                    bool hov = interactive && rowsArea.Contains(MousePos) && rr.Contains(MousePos);
                    float ht = hov ? HoverA(rr) : 0f;

                    if (sel)
                    {
                        Pen2.FillRound(g, rr, 12, Theme.Alpha(Theme.AccentNow, (int)(26 * mt)));
                        Pen2.StrokeRound(g, rr, 12, Theme.Alpha(Theme.AccentNow, (int)(112 * mt)), 1f);
                    }
                    else if (ht > 0.01f)
                    {
                        Pen2.FillRound(g, rr, 12, Theme.Alpha(Color.White, (int)(15 * ht * mt)));
                        Pen2.StrokeRound(g, rr, 12, Theme.Alpha(Color.White, (int)(28 * ht * mt)), 1f);
                    }
                    else
                    {
                        Pen2.FillRound(g, rr, 12, Theme.Alpha(Color.White, (int)(5 * mt)));
                    }
                    if (sel) Pen2.FillRound(g, new Rectangle(rr.X + 8, rr.Y + (rowH - 22) / 2, 3, 22), 1.5f,
                        Theme.Alpha(Theme.AccentNow, op));

                    int textX = rr.X + (sel ? 20 : 15);
                    int reserve = 62;
                    float textW = rr.Width - (textX - rr.X) - reserve;
                    Font nf = Pen2.Ui(12f, sel ? FontStyle.Bold : FontStyle.Regular);
                    string name = Pen2.Ellipsis(g, p.Name, nf, textW);
                    Pen2.TextL(g, name, nf, Theme.Alpha(sel ? Theme.Text : Theme.TextSoft, op),
                        new RectangleF(textX, rr.Y + 5, textW, 19));
                    Font df = Pen2.Ui(9.5f);
                    string defText = Pen2.Ellipsis(g, "缺陷：" + p.Defect, df, textW);
                    Pen2.TextL(g, defText, df, Theme.Alpha(sel ? Theme.TextSub : Theme.TextDim, op),
                        new RectangleF(textX, rr.Y + 25, textW, 16));

                    if (sel)
                    {
                        var badge = new Rectangle(rr.Right - 56, rr.Y + (rowH - 20) / 2, 46, 20);
                        Pen2.FillRound(g, badge, 10, Theme.Alpha(Theme.AccentNow, (int)(38 * mt)));
                        Pen2.TextC(g, "使用中", Pen2.Ui(8.5f, FontStyle.Bold), Theme.Alpha(Theme.AccentNow, op), badge);
                    }
                    else if (ht > 0.05f)
                    {
                        Pen2.TextR(g, "应用", Pen2.Ui(9.5f), Theme.Alpha(Theme.AccentNow, (int)(op * ht)),
                            new RectangleF(rr.Right - 48, rr.Y, 38, rowH));
                    }
                    if (hov) hoveredProfile = p;

                    Rectangle hitR = Rectangle.Intersect(rr, rowsArea);
                    if (interactive && hitR.Width > 0 && hitR.Height > 0)
                    {
                        string pid = p.Id;
                        AddHit(hitR, delegate
                        {
                            ApplyEqDeviceProfile(pid, true);
                            EqDevicePickerOpen = false;
                        }, p.Name + " · " + p.Defect);
                    }
                }
                g.SetClip(savedClip, CombineMode.Replace);

                if (_eqDeviceMaxScroll > 1f)
                {
                    int trackH = rowsArea.Height - 4;
                    var track = new Rectangle(rowsArea.Right - 4, rowsArea.Y + 2, 3, trackH);
                    Pen2.FillRound(g, track, 1.5f, Theme.Alpha(Color.White, (int)(14 * mt)));
                    int thumbH = Math.Max(26, (int)(trackH * ((float)rowsArea.Height / (rowsArea.Height + _eqDeviceMaxScroll))));
                    int thumbY = track.Y + (int)((trackH - thumbH) * (_eqDeviceScroll / _eqDeviceMaxScroll));
                    Pen2.FillRound(g, new Rectangle(track.X, thumbY, 3, thumbH), 1.5f, Theme.Alpha(Color.White, (int)(92 * mt)));
                }

                var foot = new Rectangle(rowsArea.X, rowsArea.Bottom + 6, rowsArea.Width, footH);
                Pen2.FillRound(g, foot, 10, Theme.Alpha(Color.White, (int)(7 * mt)));
                Pen2.FillRound(g, new Rectangle(foot.X + 11, foot.Y + (footH - 5) / 2, 5, 5), 2.5f,
                    Theme.Alpha(hoveredProfile != null ? Theme.AccentNow : Theme.TextFaint, op));
                string footText = hoveredProfile != null
                    ? (hoveredProfile.Detail ?? "")
                    : "点击设备即可应用修正曲线 · 之后仍可在调音台拖动推子微调";
                footText = Pen2.Ellipsis(g, footText, Pen2.Ui(9.5f), foot.Width - 34);
                Pen2.TextL(g, footText, Pen2.Ui(9.5f),
                    Theme.Alpha(hoveredProfile != null ? Theme.TextSoft : Theme.TextFaint, op),
                    new RectangleF(foot.X + 22, foot.Y, foot.Width - 30, foot.Height));
            }
            finally { _suppressHits = prevSuppress; }
        }

        /// <summary>识别当前输出设备并应用匹配的设备适配；不识别时提示在设备选择器里手动选择。</summary>
        private bool IdentifyCurrentEqDevice()
        {
            string name = CurrentOutputDeviceName();
            EqDeviceProfile p = EqState.MatchDeviceProfile(name);
            if (p == null)
            {
                string shown = string.IsNullOrEmpty(name) ? "未知设备" : name;
                if (shown.Length > 20) shown = shown.Substring(0, 19) + "…";
                Toast("未识别当前输出「" + shown + "」，请在设备适配里手动选择");
                return false;
            }
            ApplyEqDeviceProfile(p.Id, false);
            Toast("识别为 " + p.Name + "，已应用设备适配");
            return true;
        }

        /// <summary>应用设备适配曲线（id 为空 = 关闭设备适配并保留当前曲线）。</summary>
        private void ApplyEqDeviceProfile(string id, bool toast)
        {
            EqDeviceProfile p = EqState.FindDeviceProfile(id);
            St.Eq.DeviceProfile = p == null ? "" : p.Id;
            if (p != null)
            {
                for (int i = 0; i < St.Eq.Bands.Length && i < p.Bands.Length; i++) St.Eq.Bands[i] = p.Bands[i];
                St.Eq.Preset = "";
                St.Eq.Enabled = true;
            }
            St.SaveThrottled();
            if (Engine != null) Engine.SyncEq(St.Eq.Enabled, St.Eq.Bands);
            if (toast) Toast(p == null ? "已关闭设备适配" : "已应用设备适配：" + p.Name);
            Invalidate();
        }

        /// <summary>按鼠标 Y 设某一段的增益（-12..+12 dB）。</summary>
        public void ApplyEqAt(int i, int y)
        {
            if (EqAreaH <= 1 || i < 0 || i >= St.Eq.Bands.Length) return;
            float mid = EqTop + EqAreaH / 2f;
            float half = EqAreaH / 2f - 8;
            if (half < 4) half = 4;
            float v = (mid - y) / half * 12f;
            St.Eq.Bands[i] = (float)Math.Round(Math.Max(-12, Math.Min(12, v)) * 2) / 2f;
            St.SaveThrottled();
            if (Engine != null) Engine.SyncEq(St.Eq.Enabled, St.Eq.Bands);
        }

        /// <summary>歌词字号滑块：18~60px，拖动时实时改设置。</summary>
        public void ApplyLyricSizeFromX(float x)
        {
            if (LyricSizeSlider.Width <= 1) return;
            float f = (x - LyricSizeSlider.X) / LyricSizeSlider.Width;
            f = Math.Max(0, Math.Min(1, f));
            St.DesktopLyricFont = (int)Math.Round(18 + f * 42);
            St.SaveThrottled();
        }

        private void ApplyEqPreset(string key)
        {
            float[] bands;
            if (EqState.Presets.TryGetValue(key, out bands) && bands != null)
            {
                for (int i = 0; i < St.Eq.Bands.Length && i < bands.Length; i++) St.Eq.Bands[i] = bands[i];
            }
            St.Eq.DeviceProfile = "";
            St.SaveThrottled();
            if (Engine != null) Engine.SyncEq(St.Eq.Enabled, St.Eq.Bands);
        }

        // ================= 登录四宫格 =================

        private void PaintLoginModal(Graphics g)
        {
            float t = (float)Ease.OutBack((float)Math.Max(0, Math.Min(1, PanelT)));
            int W = VW, H = VH;
            int mw = Math.Min(1040, W - 80), mh = 516;
            float mx = W / 2f - mw / 2f;
            float my = H / 2f - mh / 2f;
            var r = new Rectangle((int)mx, (int)(my + (1 - t) * 24), mw, mh);

            g.FillRectangle(Pen2.B(Theme.Black((int)(PanelT * 160))), 0, 0, W, H);
            AddHit(new Rectangle(0, 0, W, H), delegate { Panel = PanelKind.None; }, null, CursorKind.Default);

            Pen2.Shadow(g, r, 20, 150, 8);
            bool lmGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightLm = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color lmTint = lightLm
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.36f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.30f);
                lmGlass = PaintGlassSurface(g, "modal", r, 20, lmTint, 0f,
                    lightLm ? 0.55f : 0.40f, Math.Max(0.08f, Math.Min(1f, (float)PanelT)));
            }
            if (!lmGlass) Pen2.FillRound(g, r, 20, Theme.SurfaceElevated);
            Pen2.StrokeRound(g, r, 20, Theme.Line, 1f);

            Pen2.Text(g, "登录四个平台", Pen2.Ui(18f, FontStyle.Bold), Theme.Text, r.X + 26, r.Y + 22);
            Pen2.Text(g, "扫码、浏览器登录或粘贴 Cookie，登录后自动同步我的歌单", Pen2.Ui(11.5f), Theme.TextDim, r.X + 26, r.Y + 50);

            var closeR = new Rectangle(r.Right - 44, r.Y + 18, 28, 28);
            if (Hover(closeR)) Pen2.FillRound(g, closeR, 14, Theme.Alpha(Color.White, 12));
            Pen2.TextC(g, "×", Pen2.Ui(15f), Theme.TextDim, closeR);
            AddHit(closeR, delegate { Panel = PanelKind.None; }, "关闭");

            string[] srcs = { Src.NetEase, Src.QQ, Src.Kugou, Src.Qishui };
            float cw = (mw - 52 - 3 * 16) / 4f;
            for (int i = 0; i < 4; i++)
            {
                var card = new Rectangle((int)(r.X + 26 + i * (cw + 16)), r.Y + 82, (int)cw, 406);
                string cs = srcs[i];
                // 先注册整张卡片的命中，再画卡片（卡片里的「显示二维码」「粘贴 Cookie」按钮
                // 注册得更晚，优先级更高）。不这么做的话，点卡片中间那块空白会穿到最外层
                // 「点任意处关闭」的遮罩上，登录框直接关掉，用户看到的就是「点了没反应」。
                AddHit(card, delegate { OnLoginMain(cs); }, LoginAction(cs));
                PaintLoginCard(g, card, srcs[i]);
            }
        }

        private void PaintLoginCard(Graphics g, Rectangle card, string src)
        {
            var acc = St.GetAccount(src);
            var brand = Theme.SourceColor(src);
            bool cardGlass = false;
            if (St != null && St.Glass && _backBuf != null)
            {
                bool lightC = (Theme.Bg.R + Theme.Bg.G + Theme.Bg.B) > 384;
                Color cTint = lightC
                    ? Theme.Blend(Theme.BgLift, Color.White, 0.40f)
                    : Theme.Blend(Theme.SurfaceCapsule, Theme.BgLift, 0.34f);
                cardGlass = PaintGlassSurface(g, "card", card, 14, cTint, 0f, lightC ? 0.60f : 0.46f, 0.92f);
            }
            if (!cardGlass) Pen2.FillRound(g, card, 14, Theme.Card);
            Pen2.StrokeRound(g, card, 14, acc.Logged ? Theme.Alpha(brand, 120) : Theme.LineSoft, 1f);

            Pen2.Text(g, Theme.SourceLabel(src), Pen2.Ui(13.5f, FontStyle.Bold), brand, card.X + 14, card.Y + 12);
            var badge = new Rectangle(card.Right - 62, card.Y + 12, 48, 18);
            FillBadge(g, badge, acc.Logged ? "已登录" : "未登录", acc.Logged ? brand : Theme.TextFaint);

            var body = new Rectangle(card.X + 14, card.Y + 44, card.Width - 28, 246);
            if (acc.Logged)
            {
                var av = new Rectangle(body.X + body.Width / 2 - 32, body.Y + 16, 64, 64);
                if (acc.AvatarImage != null)
                {
                    g.SetClip(Pen2.RoundRect(av, 32));
                    DrawCoverFill(g, acc.AvatarImage, av);
                    g.ResetClip();
                }
                else
                {
                    g.FillEllipse(Pen2.B(brand), av);
                    Pen2.TextC(g, (acc.Name != null && acc.Name.Length > 0) ? acc.Name.Substring(0, 1) : "?",
                        Pen2.Ui(24f, FontStyle.Bold), Color.White, av);
                }
                Pen2.TextC(g, Pen2.Ellipsis(g, acc.Name, Pen2.Ui(12.5f, FontStyle.Bold), body.Width),
                    Pen2.Ui(12.5f, FontStyle.Bold), Theme.Text, new RectangleF(body.X, av.Bottom + 10, body.Width, 20));
                // 会员状态：Note 里存的是平台返回的会员信息（网易云黑胶 / QQ 绿钻 / 酷狗 VIP / 汽水会员）
                string vip = string.IsNullOrEmpty(acc.Note) ? "普通用户" : acc.Note;
                bool isVip = vip.Contains("VIP") || vip.Contains("黑胶") || vip.Contains("绿钻") || vip.Contains("会员");
                var vipBox = new Rectangle(body.X + body.Width / 2 - 44, av.Bottom + 32, 88, 20);
                Pen2.FillRound(g, vipBox, 10, Theme.Alpha(isVip ? Theme.Gold : Theme.TextFaint, isVip ? 42 : 24));
                Pen2.TextC(g, Pen2.Ellipsis(g, vip, Pen2.Ui(10f, FontStyle.Bold), vipBox.Width - 10),
                    Pen2.Ui(10f, FontStyle.Bold), isVip ? Theme.Gold : Theme.TextDim, vipBox);
            }
            else if (QrSrc == src && _qrImage != null)
            {
                // 平台自己给的二维码图片（QQ/汽水）。
                // 1) 先铺白色圆角底：服务端 PNG 可能是透明底或静区不足，深色卡片上黑码会糊，
                //    手机识别器容易扫不出；圆角裁剪避免直角白底溢出卡片。
                // 2) 缩放按源/目标大小选择：源图比显示大（缩小）用高质量双三次，避免最近邻
                //    非整数采样丢模块；源图比显示小（放大）才用最近邻保持锐利。
                int qs2 = Math.Min(body.Width - 4, 194);
                var qbox2 = new Rectangle(body.X + (body.Width - qs2) / 2, body.Y + 4, qs2, qs2);
                var gs = g.Save();
                try
                {
                    g.SetClip(Pen2.RoundRect(qbox2, 10));
                    using (var wb = new SolidBrush(Color.White))
                        g.FillRectangle(wb, qbox2);
                    bool downscale = _qrImage.Width > qbox2.Width || _qrImage.Height > qbox2.Height;
                    g.InterpolationMode = downscale
                        ? System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic
                        : System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(_qrImage, qbox2);
                }
                finally
                {
                    g.Restore(gs);
                }
                PaintQrStatusText(g, src, body, qbox2);
            }
            else if (QrSrc == src && _qrModules != null)
            {
                int qs = Math.Min(body.Width - 4, 194);
                var qbox = new Rectangle(body.X + (body.Width - qs) / 2, body.Y + 4, qs, qs);
                PaintQr(g, qbox, _qrModules);
                PaintQrStatusText(g, src, body, qbox);
            }
            else if (QrSrc == src)
            {
                // 加载态 / QQ·酷狗的"已打开浏览器"提示，都走这里
                string msg = string.IsNullOrEmpty(QrStatus) ? "正在加载二维码…" : QrStatus;
                Pen2.TextC(g, Pen2.Ellipsis(g, msg, Pen2.Ui(11.5f), body.Width), Pen2.Ui(11.5f), Theme.TextSoft,
                    new RectangleF(body.X, body.Y + 74, body.Width, 20));
                Pen2.TextC(g, LoginHint(src), Pen2.Ui(10f), Theme.TextDim,
                    new RectangleF(body.X, body.Y + 96, body.Width, 18));
            }
            else
            {
                // QQ / 酷狗没有可用的扫码接口，别写"扫码登录"骗人
                bool qr = (src == Src.NetEase || src == Src.Qishui);
                Pen2.TextC(g, qr ? "扫码登录" : "浏览器登录", Pen2.Ui(12f), Theme.TextSoft, new RectangleF(body.X, body.Y + 74, body.Width, 20));
                Pen2.TextC(g, LoginHint(src), Pen2.Ui(10f), Theme.TextDim, new RectangleF(body.X, body.Y + 96, body.Width, 18));
            }

            // 汽水扫码常驻风险提示。固定在主按钮上方，二维码展开/收起时都可见。
            if (!acc.Logged && src == Src.Qishui)
            {
                var warn = new Rectangle(card.X + 14, card.Bottom - 108, card.Width - 28, 20);
                Pen2.FillRound(g, warn, 10, Theme.Alpha(Theme.Gold, 24));
                Pen2.StrokeRound(g, warn, 10, Theme.Alpha(Theme.Gold, 96), 1f);
                Pen2.TextC(g, "扫码卡住？可浏览器扫码或粘贴 Cookie",
                    Pen2.Ui(9f), Theme.Gold, warn);
            }

            // 主按钮：未登录=扫码，已登录=刷新资料
            var main = new Rectangle(card.X + 14, card.Bottom - 82, card.Width - 28, 32);
            Pen2.FillRound(g, main, 16, Theme.Alpha(brand, acc.Logged ? 26 : 200));
            Pen2.TextC(g, acc.Logged ? "刷新资料" : LoginAction(src), Pen2.Ui(11.5f, FontStyle.Bold),
                acc.Logged ? brand : Color.White, main);
            AddHit(main, delegate { OnLoginMain(src); }, LoginAction(src));

            // 第二行：已登录=整宽退出；未登录=浏览器登录 + 粘贴 Cookie 两个等宽入口。
            // 绘制矩形与 AddHit 必须是同一个，避免“看得到点不到”。
            int rowY = card.Bottom - 40;
            if (acc.Logged)
            {
                var sub = new Rectangle(card.X + 14, rowY, card.Width - 28, 28);
                Pen2.FillRound(g, sub, 14, Theme.Alpha(Color.White, 12));
                Pen2.StrokeRound(g, sub, 14, Theme.Alpha(Color.White, 26), 1f);
                Pen2.TextC(g, "退出登录", Pen2.Ui(10.5f, FontStyle.Bold), Theme.DangerText, sub);
                AddHit(sub, delegate { OnLoginSub(src); }, "退出这个平台");
            }
            else if (src == Src.Qishui)
            {
                // www.qishui.com 本身只是下载页，但 passport 的 sdk-next 扫码页可在真实
                // Edge 中运行；专用浏览器会让官方 JS 完成轮询，再由 CDP 读取 qishui 域 Cookie。
                int gap = 10;
                int bw = (card.Width - 28 - gap) / 2;
                var browser = new Rectangle(card.X + 14, rowY, bw, 28);
                var cookie = new Rectangle(card.X + 14 + bw + gap, rowY, bw, 28);

                Pen2.FillRound(g, browser, 14, Theme.Alpha(Color.White, 12));
                Pen2.StrokeRound(g, browser, 14, Theme.Alpha(Color.White, 26), 1f);
                Pen2.TextC(g, "浏览器扫码", Pen2.Ui(10.5f, FontStyle.Bold), Theme.TextSoft, browser);
                AddHit(browser, delegate { OpenQishuiBrowserLogin(); }, "打开汽水官方扫码页，登录后自动读取 Cookie");

                Pen2.FillRound(g, cookie, 14, Theme.Alpha(Color.White, 12));
                Pen2.StrokeRound(g, cookie, 14, Theme.Alpha(Color.White, 26), 1f);
                Pen2.TextC(g, "粘贴 Cookie", Pen2.Ui(10.5f, FontStyle.Bold), Theme.TextSoft, cookie);
                AddHit(cookie, delegate { OnLoginSub(src); }, "从剪贴板粘贴 Cookie 登录");
            }
            else
            {
                int gap = 10;
                int bw = (card.Width - 28 - gap) / 2;
                var browser = new Rectangle(card.X + 14, rowY, bw, 28);
                var cookie = new Rectangle(card.X + 14 + bw + gap, rowY, bw, 28);

                Pen2.FillRound(g, browser, 14, Theme.Alpha(Color.White, 12));
                Pen2.StrokeRound(g, browser, 14, Theme.Alpha(Color.White, 26), 1f);
                Pen2.TextC(g, "浏览器登录", Pen2.Ui(10.5f, FontStyle.Bold), Theme.TextSoft, browser);
                AddHit(browser, delegate { OpenLoginPage(src); }, "打开浏览器登录页，登录后复制 Cookie");

                Pen2.FillRound(g, cookie, 14, Theme.Alpha(Color.White, 12));
                Pen2.StrokeRound(g, cookie, 14, Theme.Alpha(Color.White, 26), 1f);
                Pen2.TextC(g, "粘贴 Cookie", Pen2.Ui(10.5f, FontStyle.Bold), Theme.TextSoft, cookie);
                AddHit(cookie, delegate { OnLoginSub(src); }, "从剪贴板粘贴 Cookie 登录");
            }
        }

        /// <summary>二维码下方的状态文字（色点 + 提示），图片码和矩阵码共用。</summary>
        private void PaintQrStatusText(Graphics g, string src, Rectangle body, Rectangle qbox)
        {
            Color stC = Theme.TextDim;
            if (QrStatus != null && (QrStatus.Contains("失败") || QrStatus.Contains("风控") || QrStatus.Contains("超时") || QrStatus.Contains("拦截"))) stC = Theme.DangerText;
            else if (QrStatus != null && QrStatus.Contains("已扫码")) stC = Theme.Gold;
            else if (QrStatus != null && QrStatus.Contains("过期")) stC = Theme.BrandQishui;
            else if (QrStatus != null && (QrStatus.Contains("登录中") || QrStatus.Contains("确认中"))) stC = Theme.AccentNow;
            else if (QrStatus != null && QrStatus.Contains("等待")) stC = Theme.TextSoft;
            var stFont = Pen2.Ui(10f);
            float stW = Pen2.Measure(g, QrStatus ?? "", stFont).Width;
            // 状态点 + 状态文字作为一个整体水平居中，点与文字垂直居中对齐，不再压住首字
            float dotX = body.X + body.Width / 2f - stW / 2f - 12f;
            var dot = new RectangleF(dotX, qbox.Bottom + 8 + 9f - 3f, 6, 6);
            g.FillEllipse(Pen2.B(stC), dot);
            Pen2.TextC(g, QrStatus, stFont, stC,
                new RectangleF(body.X, qbox.Bottom + 8, body.Width, 18));
            // 状态已是「已扫码/成功/过期」等明确结果时，不再重复下面的扫码引导
            bool showHint = string.IsNullOrEmpty(QrStatus) || QrStatus.Contains("等待") || QrStatus.Contains("生成中");
            if (showHint)
                Pen2.TextC(g, LoginHint(src), Pen2.Ui(9.5f), Theme.TextFaint,
                    new RectangleF(body.X, qbox.Bottom + 26, body.Width, 18));
        }

        private static string LoginAction(string src)
        {
            // 四个平台现在都能应用内扫码：网易云/汽水出可编码的 URL，QQ 出图片码，酷狗出 URL 码。
            if (src == Src.NetEase || src == Src.Qishui || src == Src.QQ || src == Src.Kugou)
                return "显示二维码";
            return "打开登录窗口";
        }

        private static string LoginHint(string src)
        {
            if (src == Src.NetEase) return "手机网易云 App 扫码";
            if (src == Src.QQ) return "手机 QQ 扫码";
            if (src == Src.Kugou) return "手机酷狗音乐 App 扫码";
            // 汽水的扫码走的是抖音账号体系，服务端 copywriting 明确要求「使用抖音 APP 扫码验证」，
            // 用汽水音乐 App 扫是认不出来的。
            return "手机抖音 App 扫码";
        }

        private void FillBadge(Graphics g, Rectangle r, string text, Color c)
        {
            Pen2.FillRound(g, r, 9, Theme.Alpha(c, 40));
            Pen2.TextC(g, text, Pen2.Ui(9f, FontStyle.Bold), c, r);
        }

        private void OnLoginMain(string src)
        {
            var acc = St.GetAccount(src);
            if (acc.Logged)
            {
                Toast("刷新《" + Theme.SourceLabel(src) + "》资料…");
                RefreshAllAccounts();
                return;
            }
            if (Agg.Get(src) == null)
            {
                Toast("《" + Theme.SourceLabel(src) + "》平台还没接入");
                return;
            }
            // 四个平台现在都能应用内扫码：点了就立刻出码，不再先跑"读浏览器 cookie"
            // （那 1~3 秒在用户眼里就是"点了没反应"）。
            StartLogin(src);
            // 用户主动退出过的平台，点「显示二维码」就老老实实出码，不再偷偷从浏览器 cookie 自动登回去。
            if (!St.IsLoggedOut(src)) TryBrowserCookieInBackground(src);
        }

        /// <summary>后台读一次浏览器 cookie，读到了就直接登录，不阻塞 UI。</summary>
        private async void TryBrowserCookieInBackground(string src)
        {
            if (St.IsLoggedOut(src)) return;
            string ck = null;
            try
            {
                string s = src;
                ck = await System.Threading.Tasks.Task.Run(delegate { return MVPlayerNative.Core.BrowserCookie.ForPlatform(s); });
            }
            catch (Exception ex) { Log.Warn("[" + src + "] 读浏览器 cookie 失败：" + ex.Message); }
            if (string.IsNullOrEmpty(ck))
            {
                Log.Info("[" + src + "] 浏览器里没有登录态，改用扫码");
                return;
            }
            if (St.IsLoggedOut(src)) return;
            Log.Info("[" + src + "] 浏览器里读到登录态（" + ck.Length + " 字符），自动登录");
            Toast("从浏览器读到了《" + Theme.SourceLabel(src) + "》登录态，正在登录…");
            await LoginWithCookie(src, ck);
        }

        /// <summary>启动时跑一遍：没登录的平台，尝试直接从本机浏览器读登录态，读到就自动登录。</summary>
        public async void TryBrowserLoginAll()
        {
            await System.Threading.Tasks.Task.Delay(2500);   // 等主页先刷出来，别抢网络
            int done = 0;
            foreach (var src in Src.Searchable)
            {
                var acc = St.GetAccount(src);
                if (acc != null && acc.Logged) continue;
                if (St.IsLoggedOut(src))
                {
                    Log.Info("[" + src + "] 用户已主动退出登录，跳过浏览器自动登录");
                    continue;
                }
                if (Agg.Get(src) == null) continue;
                string ck = null;
                try
                {
                    string s = src;
                    ck = await System.Threading.Tasks.Task.Run(delegate { return MVPlayerNative.Core.BrowserCookie.ForPlatform(s); });
                }
                catch { }
                Log.Info("[" + src + "] 浏览器登录态：" + (string.IsNullOrEmpty(ck) ? "没读到" : (ck.Length + " 字符")));
                if (string.IsNullOrEmpty(ck)) continue;
                if (St.IsLoggedOut(src)) continue;
                Log.Info("[" + src + "] 启动时从浏览器读到登录态，自动登录");
                await LoginWithCookie(src, ck);
                done++;
            }
            if (done > 0) { LoadHome(); Toast("已从浏览器自动登录 " + done + " 个平台"); }
        }

        private void OnLoginSub(string src)
        {
            var acc = St.GetAccount(src);
            if (acc.Logged)
            {
                acc.Logged = false;
                acc.Cookie = "";
                acc.Uid = "";
                acc.Name = "";
                acc.Avatar = "";
                acc.AvatarImage = null;
                acc.Note = "";
                // 记录“用户主动退出”：重启后不再从浏览器 / 老版本数据自动把账号登回来
                St.MarkLoggedOut(src);
                // 清掉平台插件内存里的 Cookie / token 以及全局会话里的 Cookie，
                // 否则刷新资料或拉歌单还会带着旧登录态，看起来像退出没生效。
                try
                {
                    var plat = Agg.Get(src) as MVPlayerNative.Platforms.ILogoutAware;
                    if (plat != null) plat.OnLoggedOut();
                }
                catch (Exception ex) { Log.Warn("[" + src + "] 清理平台登录态失败：" + ex.Message); }
                try { Net.For(src).ClearCookies(); } catch { }
                // 退出时同样清掉该平台的日推/歌单/主页快照缓存，避免残留旧账号数据。
                HomeCache.InvalidateSource(src);
                St.Save();
                CancelQr();
                Toast("已退出《" + Theme.SourceLabel(src) + "》");
                LoadHome();
                return;
            }
            PasteCookie(src);
        }
    }
}
