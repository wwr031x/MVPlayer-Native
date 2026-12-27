// UI 工具箱：字形/画刷/路径缓存 + 立即模式命中区 + 缓动。
// WinForms 全自绘的要点：每帧别 new Font / new Brush（GDI+ 句柄会爆），全部缓存。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MVPlayerNative.UI
{
    internal enum CursorKind { Default, Hand, SizeWE, SizeAll }

    /// <summary>一个可命中区域（每帧重建，倒序命中即可实现"后画的在上层"）。</summary>
    internal struct Hit
    {
        public Rectangle Rect;
        public Action Click;
        public string Tip;
        public CursorKind Cursor;
    }

    internal static class Ease
    {
        public static float OutCubic(float t) { t = 1 - t; return 1 - t * t * t; }
        public static float InOutCubic(float t) { return t < 0.5f ? 4 * t * t * t : 1 - (float)Math.Pow(-2 * t + 2, 3) / 2; }
        public static float OutBack(float t, float s = 1.56f)
        {
            t -= 1;
            return t * t * ((s + 1) * t + s) + 1;
        }
        public static float Clamp01(float v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
        public static double Lerp(double a, double b, double t) { return a + (b - a) * t; }
    }

    /// <summary>带缓动的标量。</summary>
    internal sealed class Anim
    {
        public float Value;
        public float Target;
        public float Speed = 14f;

        public Anim(float v = 0) { Value = v; Target = v; }

        public void Update(float dt)
        {
            if (Math.Abs(Target - Value) < 0.0008f) { Value = Target; return; }
            Value += (Target - Value) * Math.Min(1f, dt * Speed);
        }
    }

    /// <summary>绘制辅助：缓存字体/画刷/路径，提供圆角矩形、文字、发光等常用件。</summary>
    internal static class Pen2
    {
        // ---- 字体缓存 ----
        private static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();
        private static readonly Dictionary<string, Font> FontsBold = new Dictionary<string, Font>();

        public static Font F(string family, float size, FontStyle style = FontStyle.Regular)
        {
            var cache = (style & FontStyle.Bold) != 0 ? FontsBold : Fonts;
            var key = family + "|" + size.ToString("0.##") + "|" + (int)style;
            Font f;
            if (cache.TryGetValue(key, out f)) return f;
            f = new Font(family, size, style, GraphicsUnit.Pixel);
            cache[key] = f;
            return f;
        }

        private static string _uiFamily, _iconFamily, _monoFamily;

        /// <summary>挑一个本机真有的字体（英文版 Windows 可能没雅黑，缺了会画成方块）。</summary>
        private static string FirstFont(params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                try { using (var ff = new FontFamily(names[i])) { return names[i]; } }
                catch { }
            }
            try { return System.Drawing.SystemFonts.DefaultFont.FontFamily.Name; }
            catch { return "Arial"; }
        }

        private static void PickFonts()
        {
            if (_uiFamily != null) return;
            _uiFamily = FirstFont("Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI", "Tahoma", "Arial");
            _iconFamily = FirstFont("Segoe UI Symbol", "Segoe UI", "Arial");
            _monoFamily = FirstFont("Consolas", "Courier New", "Courier");
        }

        public static Font Ui(float size, FontStyle s = FontStyle.Regular) { PickFonts(); return F(_uiFamily, size, s); }
        public static Font Icon(float size) { PickFonts(); return F(_iconFamily, size); }
        public static Font Mono(float size, FontStyle s = FontStyle.Regular) { PickFonts(); return F(_monoFamily, size, s); }

        // ---- 画刷缓存（按 ARGB 键） ----
        private static readonly Dictionary<int, SolidBrush> Brushes = new Dictionary<int, SolidBrush>();

        public static SolidBrush B(Color c)
        {
            int key = c.ToArgb();
            SolidBrush br;
            if (Brushes.TryGetValue(key, out br)) return br;
            br = new SolidBrush(c);
            Brushes[key] = br;
            return br;
        }

        public static SolidBrush B(int a, int r, int g, int b) { return B(Color.FromArgb(a, r, g, b)); }

        // ---- 线性渐变缓存（少量，键用字符串） ----
        private static readonly Dictionary<string, LinearGradientBrush> Grads = new Dictionary<string, LinearGradientBrush>();

        public static LinearGradientBrush Grad(Rectangle r, Color c1, Color c2, float angle = 90f)
        {
            var key = r.X + "," + r.Y + "," + r.Width + "," + r.Height + "," + c1.ToArgb() + "," + c2.ToArgb() + "," + (int)angle;
            LinearGradientBrush gb;
            if (Grads.TryGetValue(key, out gb)) return gb;
            if (r.Width <= 0 || r.Height <= 0) r = new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height));
            gb = new LinearGradientBrush(r, c1, c2, angle);
            Grads[key] = gb;
            return gb;
        }

        // ---- 圆角路径 ----
        private static readonly Dictionary<string, GraphicsPath> Paths = new Dictionary<string, GraphicsPath>();

        public static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var key = ((int)r.X) + "," + ((int)r.Y) + "," + ((int)r.Width) + "," + ((int)r.Height) + "," + ((int)rad);
            GraphicsPath p;
            if (Paths.TryGetValue(key, out p)) return p;
            p = BuildRoundRect(r, rad);
            if (Paths.Count > 2400) { foreach (var v in Paths.Values) v.Dispose(); Paths.Clear(); }   // 400 太小：首页一帧就要几百个圆角矩形，频繁全清会让 GDI+ 每帧重建几百条 Path
            Paths[key] = p;
            return p;
        }

        private static GraphicsPath BuildRoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) return p;
            rad = Math.Min(rad, Math.Min(r.Width, r.Height) / 2f);
            if (rad <= 0.5f) { p.AddRectangle(r); return p; }
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float rad, Color c)
        {
            g.FillPath(B(c), RoundRect(r, rad));
        }

        public static void StrokeRound(Graphics g, RectangleF r, float rad, Color c, float w = 1f)
        {
            using (var pen = new Pen(c, w)) g.DrawPath(pen, RoundRect(r, rad));
        }

        /// <summary>投影：在矩形下方叠几层半透明圆角。</summary>
        // 阴影按尺寸缓存成位图：原来每帧要 FillPath 好几遍圆角矩形，
        // 首页 Hero 卡 spread=7 就要 7 次，单块就 2ms 起。
        private static readonly Dictionary<string, Bitmap> _shadowCache = new Dictionary<string, Bitmap>();

        public static void Shadow(Graphics g, RectangleF r, float rad, int alpha = 60, int spread = 3)
        {
            int w = (int)Math.Ceiling(r.Width + spread * 2);
            int h = (int)Math.Ceiling(r.Height + spread * 2);
            if (w < 4 || h < 4 || w > 1600 || h > 1200)
            {
                for (int i = spread; i >= 1; i--)
                {
                    var rr0 = new RectangleF(r.X - i, r.Y - i + 2, r.Width + i * 2, r.Height + i * 2);
                    FillRound(g, rr0, rad + i, Color.FromArgb(Math.Max(2, alpha / (i + 2)), 0, 0, 0));
                }
                return;
            }

            string key = w + "x" + h + "|" + (int)rad + "|" + alpha + "|" + spread;
            Bitmap bmp;
            if (!_shadowCache.TryGetValue(key, out bmp))
            {
                if (_shadowCache.Count > 400) _shadowCache.Clear();
                bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var gg = Graphics.FromImage(bmp))
                {
                    gg.SmoothingMode = SmoothingMode.HighQuality;
                    for (int i = spread; i >= 1; i--)
                    {
                        var rr = new RectangleF(spread - i, spread - i + 2, r.Width + i * 2, r.Height + i * 2);
                        using (var b = new SolidBrush(Color.FromArgb(Math.Max(2, alpha / (i + 2)), 0, 0, 0)))
                        {
                            gg.FillPath(b, RoundRect(rr, rad + i));
                        }
                    }
                }
                _shadowCache[key] = bmp;
            }
            g.DrawImageUnscaled(bmp, (int)(r.X - spread), (int)(r.Y - spread));
        }

        /// <summary>发光点/光斑：用径向渐变（缓存尺寸）。</summary>
        private static readonly Dictionary<string, Bitmap> GlowTex = new Dictionary<string, Bitmap>();

        /// <summary>按 t（0..1）在两色之间线性插值，保持 a 的透明度。</summary>
        public static Color Lerp(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static Bitmap Glow(Color c, int size)
        {
            size = Math.Max(4, Math.Min(512, size));
            var key = c.ToArgb() + "x" + size;
            Bitmap bmp;
            if (GlowTex.TryGetValue(key, out bmp)) return bmp;
            bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var gg = Graphics.FromImage(bmp))
            {
                gg.SmoothingMode = SmoothingMode.HighQuality;
                var r = new Rectangle(0, 0, size, size);
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(r);
                    using (var pg = new PathGradientBrush(path))
                    {
                        pg.CenterColor = c;
                        pg.SurroundColors = new[] { Color.FromArgb(0, c.R, c.G, c.B) };
                        pg.CenterPoint = new PointF(size / 2f, size / 2f);
                        gg.FillEllipse(pg, r);
                    }
                }
            }
            if (GlowTex.Count > 1200) { foreach (var v in GlowTex.Values) v.Dispose(); GlowTex.Clear(); }
            GlowTex[key] = bmp;
            return bmp;
        }

        public static void DrawGlow(Graphics g, Color c, float cx, float cy, float radius, float alpha)
        {
            if (radius < 1 || alpha <= 0.01f) return;
            // 量化粒度直接决定缓存命中率：呼吸光的半径和亮度每帧都在变，
            // 量化太细（8px/16）时 beat 一抖就换一档，等于每帧新建 512×512 径向渐变（实测 60ms）。
            // 量化到 32px/32 之后组合数只有 16×8，视觉上看不出档位跳变，但基本每帧都命中。
            int size = (int)Math.Min(512, radius * 2);
            size = (size / 32) * 32;
            if (size < 32) size = 32;
            int a = (int)Math.Min(255, 255 * alpha);
            a = (a / 32) * 32;
            if (a < 32) a = 32;
            var bmp = Glow(Color.FromArgb(a, c.R, c.G, c.B), size);
            // 坑：缓存位图是按 size 取的（已量化到 32 的倍数），但这里以前用未量化的
            // radius*2 去绘，于是每一帧都在做一次高质量缩放，实测光这一下就吃掉 12ms。
            // 量化尺寸和位图一致时直接整数位置贴图即可，视觉上看不出 1~2px 的差别。
            int gx = (int)Math.Round(cx - size / 2.0);
            int gy = (int)Math.Round(cy - size / 2.0);
            g.DrawImageUnscaled(bmp, gx, gy);
        }

        // MeasureString 是 GDI+ 里最贵的调用之一（顶栏十几个标签每帧都要量一次），
        // 结果只跟「字体 + 文本」有关，缓存起来。字体对象本身是复用的，GetHashCode 稳定。
        private static readonly Dictionary<string, SizeF> Measures = new Dictionary<string, SizeF>();

        public static SizeF Measure(Graphics g, string s, Font f)
        {
            if (g == null || string.IsNullOrEmpty(s) || f == null) return SizeF.Empty;
            string key = f.GetHashCode().ToString() + "|" + s;
            SizeF sz;
            if (Measures.TryGetValue(key, out sz)) return sz;
            try { sz = g.MeasureString(s, f); }
            catch { sz = new SizeF(s.Length * f.Size * 0.6f, f.Size * 1.4f); }
            if (Measures.Count > 3000) Measures.Clear();
            Measures[key] = sz;
            return sz;
        }

        // ---- 圆角路径缓存 ----
        // RoundRect 每次都要 new GraphicsPath + 4 段弧，播放条这类每帧要建 5~6 个，
        // 本身就是几百次 GDI+ 对象创建。矩形和圆角固定时直接复用同一个 path。
        private static readonly Dictionary<string, GraphicsPath> RoundedPaths = new Dictionary<string, GraphicsPath>();

        public static GraphicsPath RoundRectCached(RectangleF r, float rad)
        {
            string key = r.X.ToString("0.#") + "," + r.Y.ToString("0.#") + "," + r.Width.ToString("0.#") + "," + r.Height.ToString("0.#") + "," + rad.ToString("0.#");
            GraphicsPath p;
            if (RoundedPaths.TryGetValue(key, out p)) return p;
            if (RoundedPaths.Count > 600)
            {
                // 本字典独立拥有这些 path：清理时必须 Dispose，否则 GDI 句柄泄漏。
                // 关键：不能走 RoundRect() 的共享 Paths 字典——那边超过 2400 会统一
                // Dispose+Clear，会把这里仍缓存的固定几何（播放条胶囊等）一起释放，
                // 之后 FillPath 命中已释放路径抛 ArgumentException，播放条整帧不画。
                foreach (var v in RoundedPaths.Values) v.Dispose();
                RoundedPaths.Clear();
            }
            p = BuildRoundRect(r, rad);
            RoundedPaths[key] = p;
            return p;
        }

        // ---- 文字 ----
        // 居中/右对齐统一按「真实字形墨迹边界」对齐，而不是 GDI+ 默认排版框（带上下留白和
        // 字符侧边距，中文、×、–、♫、VIP 等放在按钮里会明显偏左上/偏右）。墨迹盒按
        // 字体+文本缓存，命中后每帧只做一次 DrawString，不增加绘制开销。
        private static readonly StringFormat SfTypo = CreateTypoFormat();
        private static readonly Dictionary<string, RectangleF> InkBoxCache = new Dictionary<string, RectangleF>(512);

        private static StringFormat CreateTypoFormat()
        {
            var sf = new StringFormat(StringFormat.GenericTypographic);
            sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            sf.Trimming = StringTrimming.None;
            return sf;
        }

        private static RectangleF InkBox(Graphics g, string s, Font f)
        {
            string key = f.GetHashCode().ToString() + "|" + s;
            RectangleF b;
            if (InkBoxCache.TryGetValue(key, out b)) return b;
            try
            {
                using (var p = new GraphicsPath())
                {
                    p.AddString(s, f.FontFamily, (int)f.Style, f.Size, new PointF(0, 0), SfTypo);
                    b = p.GetBounds();
                }
                // 纯空白串没有墨迹轮廓，退回排版测量值，至少保持不崩
                if (b.Width <= 0.01f || b.Height <= 0.01f)
                {
                    SizeF sz = g.MeasureString(s, f, int.MaxValue, SfTypo);
                    b = new RectangleF(0, 0, Math.Max(1f, sz.Width), Math.Max(1f, sz.Height));
                }
            }
            catch
            {
                SizeF sz;
                try { sz = g.MeasureString(s, f); } catch { sz = new SizeF(s.Length * f.Size * 0.6f, f.Size); }
                b = new RectangleF(0, 0, Math.Max(1f, sz.Width), Math.Max(1f, sz.Height));
            }
            if (InkBoxCache.Count > 3600) InkBoxCache.Clear();
            InkBoxCache[key] = b;
            return b;
        }

        public static void Text(Graphics g, string s, Font f, Color c, float x, float y)
        {
            if (string.IsNullOrEmpty(s) || f == null) return;
            // GDI+ 的 DrawString 在坐标/尺寸离谱时会抛 ArgumentException（参数无效），
            // 一旦抛过异常整帧就废了，所以这里先把明显越界的挡掉。
            if (float.IsNaN(x) || float.IsNaN(y) || Math.Abs(x) > 30000f || Math.Abs(y) > 30000f) return;
            try
            {
                // 以前这里每次 new SolidBrush，顶栏十几个标签就是十几个 GDI+ 对象/帧；
                // Pen2.B 本来就有按颜色缓存，直接用。
                g.DrawString(s, f, B(c), x, y);
            }
            catch { }
        }

        public static void TextC(Graphics g, string s, Font f, Color c, RectangleF box)
        {
            if (string.IsNullOrEmpty(s) || f == null) return;
            // box 是 NaN / 离谱坐标时 MeasureString 与 DrawString 都会抛「参数无效」，一抛整帧就废
            if (float.IsNaN(box.X) || float.IsNaN(box.Y) || float.IsNaN(box.Width) || float.IsNaN(box.Height)) return;
            if (Math.Abs(box.X) > 30000f || Math.Abs(box.Y) > 30000f) return;
            try
            {
                var ink = InkBox(g, s, f);
                float dx = box.X + box.Width / 2f - (ink.X + ink.Width / 2f);
                float dy = box.Y + box.Height / 2f - (ink.Y + ink.Height / 2f);
                g.DrawString(s, f, B(c), dx, dy, SfTypo);
            }
            catch { }
        }

        /// <summary>左对齐 + 垂直按字形墨迹居中（抽屉标题、菜单项、列表主文案用）。</summary>
        public static void TextL(Graphics g, string s, Font f, Color c, RectangleF box, float padLeft = 0f)
        {
            if (string.IsNullOrEmpty(s) || f == null) return;
            if (float.IsNaN(box.X) || float.IsNaN(box.Y) || float.IsNaN(box.Width) || float.IsNaN(box.Height)) return;
            if (Math.Abs(box.X) > 30000f || Math.Abs(box.Y) > 30000f) return;
            try
            {
                var ink = InkBox(g, s, f);
                float dx = box.X + padLeft - ink.X;
                float dy = box.Y + box.Height / 2f - (ink.Y + ink.Height / 2f);
                g.DrawString(s, f, B(c), dx, dy, SfTypo);
            }
            catch { }
        }

        public static void TextR(Graphics g, string s, Font f, Color c, RectangleF box)
        {
            if (string.IsNullOrEmpty(s) || f == null) return;
            if (float.IsNaN(box.X) || float.IsNaN(box.Y) || float.IsNaN(box.Width) || float.IsNaN(box.Height)) return;
            if (Math.Abs(box.X) > 30000f || Math.Abs(box.Y) > 30000f) return;
            try
            {
                var ink = InkBox(g, s, f);
                float dx = box.Right - (ink.X + ink.Width);
                float dy = box.Y + box.Height / 2f - (ink.Y + ink.Height / 2f);
                g.DrawString(s, f, B(c), dx, dy, SfTypo);
            }
            catch { }
        }

        /// <summary>单行裁切：超出宽度画省略号。</summary>
        // 省略号截断的结果缓存：MeasureString 一次 0.2~0.5ms，首页几十处每帧都测就很可观。
        private static readonly Dictionary<string, string> _ellCache = new Dictionary<string, string>(256);

        public static string Ellipsis(Graphics g, string s, Font f, float maxW)
        {
            if (string.IsNullOrEmpty(s) || f == null) return "";
            if (maxW <= 4 || float.IsNaN(maxW)) return "";
            // MeasureString 在某些 Graphics 状态下会抛「参数无效」（比如之前某块绘制已经把
            // 这个 Graphics 弄坏）。这里兜住，返回原串让调用方的 DrawString 自己再兜一次。
            // 先用字符宽度粗估一次：明显放得下就直接返回，省掉 MeasureString。
            // 歌词一帧要调 20 次 Ellipsis，每次 MeasureString 约 0.5~0.9ms，
            // 光这一项就吃掉 10~15ms —— 而绝大多数歌词行根本不超宽。
            // 粗估偏保守（系数 0.92），宁可偶尔多测一次也不能提前截断。
            {
                float est = 0f;
                float hh = f.Height;
                for (int i = 0; i < s.Length; i++) est += s[i] > 0x2E80 ? hh : hh * 0.56f;
                if (est < maxW * 0.92f) return s;
            }
            try
            {
                if (Measure(g, s, f).Width <= maxW) return s;
            }
            catch { return s; }

            string key = s + "\u0001" + f.Size.ToString("0.0") + "\u0001" + f.Style + "\u0001" + (int)maxW;
            string hit;
            if (_ellCache.TryGetValue(key, out hit)) return hit;
            if (_ellCache.Count > 3000) _ellCache.Clear();

            int n = s.Length;
            while (n > 1)
            {
                n -= Math.Max(1, n / 8);
                var t = s.Substring(0, n) + "…";
                try
                {
                    if (Measure(g, t, f).Width <= maxW)
                    {
                        _ellCache[key] = t;
                        return t;
                    }
                }
                catch { _ellCache[key] = t; return t; }
            }
            _ellCache[key] = "…";
            return "…";
        }

        /// <summary>多行折行。</summary>
        public static List<string> Wrap(Graphics g, string s, Font f, float maxW, int maxLines = 8)
        {
            var outp = new List<string>();
            if (string.IsNullOrEmpty(s)) return outp;
            var cur = "";
            foreach (var ch in s)
            {
                var test = cur + ch;
                if (g.MeasureString(test, f).Width > maxW && cur.Length > 0)
                {
                    outp.Add(cur);
                    cur = ch.ToString();
                    if (outp.Count >= maxLines) return outp;
                }
                else cur = test;
            }
            if (cur.Length > 0) outp.Add(cur);
            return outp;
        }

        // ---- 其它 ----
        public static Color WithAlpha(Color c, float a) { return Color.FromArgb((int)Math.Max(0, Math.Min(255, a * 255)), c.R, c.G, c.B); }

        public static void Line(Graphics g, float x1, float y1, float x2, float y2, Color c, float w = 1f)
        {
            using (var pen = new Pen(c, w)) g.DrawLine(pen, x1, y1, x2, y2);
        }

        public static void SetQuality(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            // 不用 HighQualityBicubic：每帧十几张封面缩放的代价是 15ms/帧，
            // HighQualityBilinear 视觉上几乎看不出差别，但快 2–3 倍。
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }
    }

    /// <summary>可用鼠标/滚轮交互的层（面板、下拉等）。</summary>
    internal interface ILayer
    {
        bool Visible { get; }
        Rectangle Bounds { get; }
        void Paint(Graphics g, float dt);
        bool MouseDown(Point p, MouseButtons btn);
        bool MouseMove(Point p);
        bool MouseWheel(Point p, int delta);
        bool KeyDown(Keys k);
    }
}
