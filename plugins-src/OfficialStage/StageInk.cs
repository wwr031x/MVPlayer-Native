// ---------------------------------------------------------------
// 墨韵 stage-ink：宣纸底 + 洇墨晕染 + 节拍墨点。
// 文字先渲染到离屏位图，缩小再放大得到柔边"洇墨"层；
// 清晰层逐字着色。无词时是一团呼吸的墨晕。
// ---------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.OfficialStage
{
    public sealed partial class OfficialStage
    {
        private Bitmap _paper;          // 宣纸噪点 tile
        private Bitmap _paperFull;      // 烘焙好的整屏静态背景（渐变+宣纸+光晕）
        private string _paperKey = "";
        private Bitmap _inkBlur;        // 当前句洇墨柔边
        private string _inkKey = "";
        private float _inkLastT;

        private sealed class Splat
        {
            public float X, Y, R, Age, Life, Vx, Vy;
        }
        private readonly List<Splat> _splats = new List<Splat>();
        private float _inkLastBeat;

        private void DisposeInkCache()
        {
            if (_paper != null) { _paper.Dispose(); _paper = null; }
            if (_paperFull != null) { _paperFull.Dispose(); _paperFull = null; }
            _paperKey = "";
            if (_inkBlur != null) { _inkBlur.Dispose(); _inkBlur = null; }
            _inkKey = "";
            _splats.Clear();
        }

        private void PaintInk(Graphics g, int w, int h, VizFrame f, Song song, int idx,
            float prog, float enter, bool playing, Color tint)
        {
            float time = f.Time;
            float dt = (float)(_sw.Elapsed.TotalSeconds - _inkLastT);
            _inkLastT = (float)_sw.Elapsed.TotalSeconds;
            if (dt < 0f || dt > 0.08f) dt = 0.016f;

            PaintPaper(g, w, h, time, tint, f.Energy);

            // 顶部标题
            DrawTitleLeft(g, w, song, tint, (int)(210 * enter));

            CurLine cur = BuildCur(g, w, w * 0.80f, 2,
                new float[] { 46f, 42f, 38f, 34f, 30f, 27f, 24f }, idx);

            if (cur == null)
            {
                // 无词：中央呼吸墨晕
                float cx = w * 0.5f, cy = h * 0.46f;
                float breathe = 1f + (float)Math.Sin(time * 0.8) * 0.05f + f.Bass * 0.08f;
                DrawGlow(g, cx, cy, Math.Min(w, h) * 0.20f * breathe, tint,
                    (int)(16 + f.Energy * 14));
                DrawGlow(g, cx - w * 0.06f, cy + h * 0.03f, Math.Min(w, h) * 0.13f * breathe,
                    Theme.LyricA, 10);
                DrawEmptyCenter(g, w, h, song, song == null ? "" : (song.LyricText ?? ""),
                    playing, time, 0.50f, (int)(170 * enter));
                UpdateSplats(dt, f, null, 0f, 0f, w);
                DrawSplats(g, tint);
                return;
            }

            // ---- 纵向布局：上句 / 当前句 / 翻译 / 下句，整体居中并避让胶囊 ----
            float prevSize = Math.Max(13f, cur.Size * 0.36f);
            float prevH = prevSize * 1.4f;
            float transSize = Math.Max(12f, cur.Size * 0.34f);
            float transH = cur.HasTrans ? transSize * 1.5f : 0f;
            float gap = cur.Size * 0.34f;
            float nextH = prevSize * 1.4f;

            float blockH = prevH + gap + cur.TotalH
                + (cur.HasTrans ? transH + gap * 0.55f : 0f)
                + gap + nextH;
            float top = (h - blockH) / 2f;
            if (top < 86f) top = 86f;
            float bottomLimit = h - 116f;
            if (top + blockH > bottomLimit) top = bottomLimit - blockH;

            float prevY = top;
            float curTop = top + prevH + gap;
            float transY = curTop + cur.TotalH + (cur.HasTrans ? gap * 0.5f : 0f);
            float nextY = transY + (cur.HasTrans ? transH : 0f) + gap;

            if (idx > 0)
                DrawSideLine(g, w, _lines[idx - 1].Text, prevY, prevSize, (int)(120 * enter), tint);

            // ---- 当前句：未唱整行 + 已唱裁剪高亮 + 仅已唱区洇墨辉光 ----
            EnsureInkBitmaps(cur, w);
            float pad = cur.Size * 0.55f;
            float maxLineW = 0f;
            for (int i = 0; i < cur.Lines.Count; i++)
                maxLineW = Math.Max(maxLineW, SumWidths(cur.Lines[i].Widths));
            float globalDone = prog * Math.Max(1, cur.RawLen);
            DrawInkCurrent(g, w, cur, curTop, globalDone, enter, f, tint, pad, maxLineW);

            if (cur.HasTrans)
                DrawTransCenter(g, w, cur, transY, (int)(185 * enter), tint);

            if (idx + 1 < _lines.Count)
                DrawSideLine(g, w, _lines[idx + 1].Text, nextY, prevSize, (int)(96 * enter), tint);

            UpdateSplats(dt, f, cur, curTop, maxLineW, w);
            DrawSplats(g, tint);
        }

        private void EnsureInkBitmaps(CurLine cur, int w)
        {
            string key = _active + "@" + w + "#" + cur.Size.ToString("0.##",
                System.Globalization.CultureInfo.InvariantCulture) + "#" + cur.RawLen;
            if (key == _inkKey && _inkBlur != null) return;

            if (_inkBlur != null) { _inkBlur.Dispose(); _inkBlur = null; }

            float pad = cur.Size * 0.55f;
            float maxLineW = 0f;
            for (int i = 0; i < cur.Lines.Count; i++)
                maxLineW = Math.Max(maxLineW, SumWidths(cur.Lines[i].Widths));
            int bw = (int)Math.Ceiling(maxLineW + pad * 2f);
            int bh = (int)Math.Ceiling(cur.TotalH + pad * 2f);
            if (bw <= 0 || bh <= 0 || bw > 4000 || bh > 1200) { _inkKey = key; return; }

            Font ft = F(cur.Size, FontStyle.Bold);

            // 1) 全尺寸清晰文字
            Bitmap sharp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
            using (Graphics sg = Graphics.FromImage(sharp))
            {
                sg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                sg.Clear(Color.Transparent);
                float y = pad;
                for (int r = 0; r < cur.Lines.Count; r++)
                {
                    WLine wl = cur.Lines[r];
                    float lw = SumWidths(wl.Widths);
                    float x = (bw - lw) / 2f;
                    using (var b = new SolidBrush(Theme.LyricA))
                        sg.DrawString(wl.Text, ft, b, x, y, SF);
                    y += cur.LineH;
                }
            }

            // 2) 缩小（比例越大越柔）
            int sw = Math.Max(8, bw / 8);
            int sh = Math.Max(8, bh / 8);
            Bitmap small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
            using (Graphics smg = Graphics.FromImage(small))
            {
                smg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                smg.DrawImage(sharp, 0, 0, sw, sh);
            }
            sharp.Dispose();

            // 3) 放大回原尺寸 = 柔边洇墨
            Bitmap blur = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
            using (Graphics bg = Graphics.FromImage(blur))
            {
                bg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                bg.DrawImage(small, 0, 0, bw, bh);
            }
            small.Dispose();

            _inkBlur = blur;
            _inkKey = key;
        }

        // 整行绘制：未唱暗色整行；已唱部分用裁剪显示亮色（字内平滑）；
        // 洇墨柔边只在已唱宽度内叠加，避免未唱字背后一团灰雾。
        private void DrawInkCurrent(Graphics g, int w, CurLine cur, float topY, float globalDone,
            float enter, VizFrame f, Color tint, float pad, float maxLineW)
        {
            Font ft = F(cur.Size, FontStyle.Bold);
            Color doneC = Theme.Blend(Color.White, tint, 0.30f);
            int todoA = (int)(64 * enter);
            int doneA = (int)(255 * enter);
            int glowA = (int)((30 + f.Energy * 14 + f.Beat * 10) * enter);

            float y = topY;
            for (int r = 0; r < cur.Lines.Count; r++)
            {
                WLine wl = cur.Lines[r];
                float lw = SumWidths(wl.Widths);
                float x = (w - lw) / 2f;

                int doneChars = (int)Math.Floor(globalDone - wl.Start);
                if (doneChars < 0) doneChars = 0;
                if (doneChars > wl.Text.Length) doneChars = wl.Text.Length;
                float doneW = 0f;
                for (int c = 0; c < doneChars && c < wl.Widths.Length; c++)
                    doneW += wl.Widths[c];

                // 未唱整行
                using (var bTodo = new SolidBrush(Color.FromArgb(todoA, 255, 255, 255)))
                    g.DrawString(wl.Text, ft, bTodo, x, y, SF);

                if (doneW > 0.5f)
                {
                    // 已唱亮色（裁剪到进度，字内平滑）
                    GraphicsState st = g.Save();
                    g.SetClip(new RectangleF(x - 3f, y - 3f, doneW + 6f, cur.LineH + 6f));
                    using (var bDone = new SolidBrush(Color.FromArgb(doneA, doneC.R, doneC.G, doneC.B)))
                        g.DrawString(wl.Text, ft, bDone, x, y, SF);
                    g.Restore(st);

                    // 洇墨辉光：仅已唱区域，1:1 取缓存位图对应行
                    if (_inkBlur != null && glowA > 0)
                    {
                        float srcX = pad + (maxLineW - lw) / 2f;
                        float srcY = pad + r * cur.LineH;
                        GraphicsState st2 = g.Save();
                        g.SetClip(new RectangleF(x - 5f, y - 5f, doneW + 10f, cur.LineH + 10f));
                        DrawImageAlpha(g, _inkBlur,
                            new RectangleF(x, y, lw, cur.LineH),
                            new RectangleF(srcX, srcY, lw, cur.LineH), glowA);
                        g.Restore(st2);
                    }
                }
                y += cur.LineH;
            }
        }

        private void PaintPaper(Graphics g, int w, int h, float time, Color tint, float energy)
        {
            // 渐变/宣纸/光晕均为静态，烘焙成整屏位图，每帧只贴一次
            EnsurePaperFull(w, h, tint);
            if (_paperFull != null)
                g.DrawImage(_paperFull, 0, 0, w, h);
        }

        private void EnsurePaperTile()
        {
            if (_paper != null) return;
            const int TS = 256;
            _paper = new Bitmap(TS, TS, PixelFormat.Format32bppArgb);
            BitmapData bd = _paper.LockBits(new Rectangle(0, 0, TS, TS), ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);
            int stride = bd.Stride;
            byte[] buf = new byte[stride * TS];
            for (int y = 0; y < TS; y++)
            {
                int row = y * stride;
                for (int x = 0; x < TS; x++)
                {
                    int v = (int)(Noise(x * 1.7f + y * 9.3f) * 10f);
                    int idx = row + x * 4;
                    buf[idx] = (byte)v;
                    buf[idx + 1] = (byte)v;
                    buf[idx + 2] = (byte)(v + 2);
                    buf[idx + 3] = (byte)(v > 4 ? 14 : 0);
                }
            }
            Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
            _paper.UnlockBits(bd);
        }

        private void EnsurePaperFull(int w, int h, Color tint)
        {
            string key = w + "x" + h + "#" + tint.ToArgb();
            if (_paperFull != null && _paperKey == key) return;
            if (_paperFull != null) { _paperFull.Dispose(); _paperFull = null; }

            EnsurePaperTile();
            _paperFull = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics pg = Graphics.FromImage(_paperFull))
            {
                pg.SmoothingMode = SmoothingMode.AntiAlias;
                pg.InterpolationMode = InterpolationMode.Bilinear;

                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h),
                    Color.FromArgb(255, 13, 15, 17), Color.FromArgb(255, 5, 6, 8), 90f))
                    pg.FillRectangle(bg, 0, 0, w, h);

                using (var tb = new TextureBrush(_paper, WrapMode.Tile))
                    pg.FillRectangle(tb, 0, 0, w, h);

                float m = Math.Min(w, h);
                DrawGlow(pg, w * 0.28f, h * 0.34f, m * 0.42f, tint, 12);
                DrawGlow(pg, w * 0.74f, h * 0.70f, m * 0.36f, Theme.LyricA, 8);
            }
            _paperKey = key;
        }

        private void UpdateSplats(float dt, VizFrame f, CurLine cur, float curTop,
            float maxLineW, int w)
        {
            if (cur != null && f.Beat > 0.55f && _inkLastBeat <= 0.55f)
            {
                for (int i = 0; i < 7; i++)
                {
                    float sx = w / 2f + (float)(Rng.NextDouble() - 0.5) * (maxLineW + 120f);
                    float sy = curTop + (float)Rng.NextDouble() * cur.TotalH;
                    float ang = (float)Rng.NextDouble() * 6.28318f;
                    float sp = 18f + (float)Rng.NextDouble() * 46f;
                    _splats.Add(new Splat
                    {
                        X = sx, Y = sy,
                        R = 0.8f + (float)Rng.NextDouble() * 2.0f,
                        Age = 0f, Life = 0.45f + (float)Rng.NextDouble() * 0.5f,
                        Vx = (float)Math.Cos(ang) * sp,
                        Vy = (float)Math.Sin(ang) * sp - 12f
                    });
                }
            }
            _inkLastBeat = f.Beat;

            for (int i = _splats.Count - 1; i >= 0; i--)
            {
                Splat s = _splats[i];
                s.Age += dt;
                if (s.Age >= s.Life) { _splats.RemoveAt(i); continue; }
                s.X += s.Vx * dt;
                s.Y += s.Vy * dt;
                s.Vy += 30f * dt;
            }
        }

        private void DrawSplats(Graphics g, Color tint)
        {
            for (int i = 0; i < _splats.Count; i++)
            {
                Splat s = _splats[i];
                float t = 1f - s.Age / s.Life;
                int a = (int)(90 * t * t);
                if (a <= 2) continue;
                using (var b = new SolidBrush(WithA(tint, a)))
                    g.FillEllipse(b, s.X - s.R, s.Y - s.R, s.R * 2f, s.R * 2f);
            }
        }

        private static void DrawImageAlpha(Graphics g, Image img, RectangleF dest, int alpha)
        {
            if (img == null) return;
            DrawImageAlpha(g, img, dest, new RectangleF(0, 0, img.Width, img.Height), alpha);
        }

        private static void DrawImageAlpha(Graphics g, Image img, RectangleF dest,
            RectangleF src, int alpha)
        {
            if (img == null || alpha <= 0) return;
            if (alpha > 255) alpha = 255;
            var cm = new ColorMatrix();
            cm.Matrix00 = 1f; cm.Matrix11 = 1f; cm.Matrix22 = 1f;
            cm.Matrix33 = alpha / 255f; cm.Matrix44 = 1f;
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                Rectangle rd = Rectangle.Round(dest);
                Rectangle rs = Rectangle.Round(src);
                g.DrawImage(img, rd, rs.X, rs.Y, rs.Width, rs.Height, GraphicsUnit.Pixel, ia);
            }
        }
    }
}
