// 旗舰 3D 舞台：封面透视 + 悬浮倒影 + 逐字歌词。
// 由 docs/ui-v1/stage3d/Stage3DPreview.cs 移植，数据全部来自主程序真实状态：
//   封面 Now.CoverImage / 取色 CoverTint()、歌词 LyricLines+LyricIndex+PositionSec、
//   节拍能量 Spec、播放状态 Engine.State。
// 设计基准 1280x720，按实际舞台区域 r 的高度等比缩放，宽度方向用比例布局，适配 1366x768。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using MVPlayerNative.Core;
using MVPlayerNative.Player;

namespace MVPlayerNative.UI
{
    internal sealed partial class MainForm
    {
        private Stage3D _stage3d;

        private Stage3D Stage3DView { get { if (_stage3d == null) _stage3d = new Stage3D(this); return _stage3d; } }

        /// <summary>3D 舞台是否为当前预设（PaintStage / VizEngine 用它分流）。</summary>
        internal bool IsStage3D { get { return Viz != null && Viz.Preset == Stage3DPresetId; } }

        internal const string Stage3DPresetId = "stage3d";

        /// <summary>左右相邻封面的实际点击热区（客户端坐标），供歌单架边缘热区避让。</summary>
        internal Rectangle LeftCoverHitRect { get { return _stage3d == null ? Rectangle.Empty : _stage3d.LeftCoverHit; } }
        internal Rectangle RightCoverHitRect { get { return _stage3d == null ? Rectangle.Empty : _stage3d.RightCoverHit; } }

        private sealed class Stage3D
        {
            private readonly MainForm _f;

            // 设计基准
            private const float DesignH = 720f;

            // 背景资产（随封面/尺寸重建）
            private Bitmap _bgBlur;
            private Image _bgSrc;
            private int _bgW, _bgH;
            private Bitmap _grain;
            // 静态叠层（压暗 + 底部渐变 + 颗粒 + 暗角）：按尺寸只建一次，
            // 切歌时只重画 1/10 模糊底图 + 1:1 叠层，不再每首歌做 5 次全屏填充。
            private Bitmap _overlay;
            private int _ovW, _ovH, _ovVer;
            private int _bdVer;
            // 光晕 / 地面阴影：按「显示尺寸 + 透明度档」分桶缓存，透明度烘焙进位图里，
            // 每帧直接 1:1 贴图。旧版每帧把 480 的图用 HighQualityBilinear 放缩 + ColorMatrix 叠 alpha，
            // 实测这一步单独就吃掉 10–20ms/帧。
            private readonly Dictionary<string, Bitmap> _glowCache = new Dictionary<string, Bitmap>();
            private string _glowSizeKey = "";
            private Color _glowColor = Color.FromArgb(120, 140, 255);
            private readonly Dictionary<string, Bitmap> _groundCache = new Dictionary<string, Bitmap>();
            private string _groundSizeKey = "";
            private Bitmap _placeholder;

            // 静态背景合成（模糊底 + 压暗 + 底部渐变 + 颗粒 + 暗角），仅在封面/尺寸变化时重建
            private Bitmap _backdrop;
            private int _bdW, _bdH;
            private Image _bdSrc;

            // 歌词排版缓存：进度只影响逐字裁剪，换行/字号/翻译只在当前行或宽度变化时重算
            private string _lyricKey;
            private List<string> _lyricWrapped;
            private List<string> _lyricTrans;
            // 每行每个字符前缀的整串宽度（含 kerning），排版变化时一次性算好，
            // 播放进度变化时直接查表，避免每帧 Substring + MeasureString。
            private List<float[]> _lyricPrefixW;
            private float _lyricSize, _lyricLineH, _lyricTransH, _lyricTotalH;

            // 歌名/歌手/上一句的省略结果缓存：只在文本、宽度、缩放变化时重新测量
            private string _titleKey, _titleEll;
            private string _artistKey, _artistEll;
            private string _prevKey, _prevEll;

            // 复用的 alpha 图像属性（glow/ground 每帧只改 Matrix33）
            private ImageAttributes _ia;
            private ColorMatrix _cm;

            // 分段耗时采样（每 45 帧输出一次）
            private int _dbgN;
            private double _tBg, _tCover, _tLyric;

            // 歌词显隐时封面转盘的居中动画：0=歌词显示(封面偏左)，1=歌词隐藏(封面居中)
            private float _hideAnim;
            private int _lastHideTick;

            // 主封面透视缓存：只在切歌/尺寸/固定角度变化时重建（角度不随鼠标每帧变，避免低内存下反复采样）。
            private Bitmap _coverCache;
            private Image _coverCacheSrc;
            private int _coverCw = -1;
            private float _coverUi = -1f;
            private int _coverAngle = -999;

            // 横向滚轮转盘：左右相邻封面各一张小缓存（切歌即换），以及命中区/拖动状态。
            private Bitmap _sideL, _sideR;
            private string _sideLKey, _sideRKey;
            // 左右邻封面各自去重：旧实现只有一个 key，左/右交替调用会互相覆盖，
            // 下载中的同一首可能被每帧重复发起。
            private readonly System.Collections.Generic.HashSet<string> _sideKicked =
                new System.Collections.Generic.HashSet<string>();
            private Rectangle _carLRect, _carCRect, _carRRect, _carWheelRect;

            /// <summary>最近一帧左右邻封面的点击热区；没有邻封面时为空。</summary>
            internal Rectangle LeftCoverHit { get { return _carLRect; } }
            internal Rectangle RightCoverHit { get { return _carRRect; } }

            private float _carDragX;
            private bool _carDragging;
            private int _carLastX;
            private float _carAccum;
            private int _lastCarSwitchTick;
            private float _ui = 1f;

            /// <summary>窗口逻辑坐标 → 物理像素的缩放（与 MainForm.UiScale 一致）。</summary>
            private int Px(float v) { return (int)Math.Round(v * _ui); }

            /// <summary>
            /// 把按物理像素预渲染好的缓存位图 1:1 贴到后台位图。
            /// 以前缓存按逻辑像素生成、每帧再被 ScaleTransform 非整数放大（1.118×），
            /// 全屏底图一次就要 30ms、三张封面 18ms；改成 device 像素 1:1 拷贝后只剩内存带宽。
            /// </summary>
            private void DrawBmp(Graphics g, Bitmap bmp, float logicalX, float logicalY)
            {
                var st = g.Save();
                try
                {
                    g.ResetTransform();
                    // ResetTransform 会丢掉 MainForm.PaintStage 的视图切换位移，这里手动补上
                    int oy = (int)Math.Round(_f.StageSlideY * _ui);
                    g.DrawImageUnscaled(bmp, (int)Math.Round(logicalX * _ui), (int)Math.Round(logicalY * _ui) + oy);
                }
                finally { g.Restore(st); }
            }

            private void DrawBmpAlpha(Graphics g, Image bmp, float logicalX, float logicalY, float alpha)
            {
                if (bmp == null || alpha <= 0.01f) return;
                var st = g.Save();
                try
                {
                    g.ResetTransform();
                    DrawImageAlpha(g, bmp, new RectangleF(logicalX * _ui, (logicalY + _f.StageSlideY) * _ui, bmp.Width, bmp.Height), alpha);
                }
                finally { g.Restore(st); }
            }

            /// <summary>把预乘位图整体乘上固定透明度（构建缓存时做一次，热路径不再走 ColorMatrix）。</summary>
            private static void ApplyAlphaInPlace(Bitmap bmp, float a)
            {
                if (bmp == null || a >= 0.999f) return;
                Rectangle rc = new Rectangle(0, 0, bmp.Width, bmp.Height);
                BitmapData bd = bmp.LockBits(rc, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
                try
                {
                    int len = bd.Stride * bmp.Height;
                    byte[] buf = new byte[len];
                    System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, buf, 0, len);
                    for (int i = 0; i < len; i++) buf[i] = (byte)(buf[i] * a);
                    System.Runtime.InteropServices.Marshal.Copy(buf, 0, bd.Scan0, len);
                }
                finally { bmp.UnlockBits(bd); }
            }

            private Color _tint = Color.FromArgb(150, 170, 255);
            private Color _tint2 = Color.FromArgb(70, 60, 120);
            private Image _tintSrc;

            private StringFormat _sf;

            private double _time;
            private int _lastTick;
            private float _energy;
            private float _beat;

            // 切歌时背景/封面的短淡入，避免硬切闪一下
            private Image _fadeSrc;
            private float _fadeT = 1f;

            // OOM 熔断：低内存时位图绘制会连续抛异常，熔断期只铺底色，避免每帧异常空转拖死 UI
            private int _oomUntilMs;

            /// <summary>由绘制守卫在捕获到 OutOfMemoryException 时调用：降级 20 秒并尝试回收内存。</summary>
            public void NotifyOom()
            {
                _oomUntilMs = Environment.TickCount + 20000;
                try { GC.Collect(); } catch { }
            }

            public Stage3D(MainForm f) { _f = f; }

            // ================= 基础工具 =================

            private StringFormat SF
            {
                get
                {
                    if (_sf == null)
                    {
                        _sf = new StringFormat(StringFormat.GenericTypographic);
                        _sf.FormatFlags |= StringFormatFlags.NoWrap;
                    }
                    return _sf;
                }
            }

            private static Color A(int a, Color c) { return Color.FromArgb(a, c.R, c.G, c.B); }

            private static Color Blend(Color a, Color b, float t)
            {
                int r = (int)(a.R + (b.R - a.R) * t);
                int gg = (int)(a.G + (b.G - a.G) * t);
                int bl = (int)(a.B + (b.B - a.B) * t);
                return Color.FromArgb(255, r, gg, bl);
            }

            private float TW(Graphics g, string s, Font ft)
            {
                if (string.IsNullOrEmpty(s)) return 0f;
                return g.MeasureString(s, ft, int.MaxValue, SF).Width;
            }

            private void DrawStr(Graphics g, string s, Font ft, Color c, float x, float y)
            {
                if (string.IsNullOrEmpty(s) || ft == null) return;
                if (float.IsNaN(x) || float.IsNaN(y)) return;
                try { g.DrawString(s, ft, Pen2.B(c), x, y, SF); }
                catch { }
            }

            private string Ellipsis(Graphics g, string s, Font ft, float maxW)
            {
                if (string.IsNullOrEmpty(s)) return "";
                if (TW(g, s, ft) <= maxW) return s;
                while (s.Length > 1 && TW(g, s + "…", ft) > maxW)
                    s = s.Substring(0, s.Length - 1);
                return s + "…";
            }

            private static GraphicsPath RR(RectangleF r, float rad)
            {
                GraphicsPath p = new GraphicsPath();
                float d = rad * 2f;
                if (rad <= 0.5f || d > r.Width || d > r.Height) { p.AddRectangle(r); p.CloseFigure(); return p; }
                p.AddArc(r.X, r.Y, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                return p;
            }

            // ================= 歌词换行 / 均衡 =================

            private static bool IsCjk(char c)
            {
                return c >= 0x4E00 && c <= 0x9FFF;
            }

            private List<string> Wrap(Graphics g, string text, Font ft, float maxW)
            {
                List<string> lines = new List<string>();
                if (string.IsNullOrEmpty(text)) { lines.Add(""); return lines; }

                // 切分可换行单元：
                //  - 空白：空格单元（行首忽略）
                //  - CJK 汉字：每个字一个单元（中文可在任意字间断行）
                //  - 其它语言（英/俄/日假名等）：连续非空白、非 CJK 字符组成一个词，
                //    标点附着在词上，避免把 любовь 拆成 любов + ь 这种孤字母。
                List<string> units = new List<string>();
                int i = 0;
                while (i < text.Length)
                {
                    char c = text[i];
                    if (char.IsWhiteSpace(c)) { units.Add(" "); i++; }
                    else if (IsCjk(c)) { units.Add(c.ToString()); i++; }
                    else
                    {
                        int s = i;
                        while (i < text.Length)
                        {
                            char d = text[i];
                            if (char.IsWhiteSpace(d) || IsCjk(d)) break;
                            i++;
                        }
                        units.Add(text.Substring(s, i - s));
                    }
                }

                string cur = "";
                foreach (string u in units)
                {
                    if (u == " ")
                    {
                        if (cur.Length == 0) continue;          // 行首空格忽略
                        if (TW(g, cur + " ", ft) <= maxW) cur += " ";
                        // 加空格就超宽时不加，下一个词会触发换行
                        continue;
                    }

                    string candidate = cur.Length == 0 ? u : cur + u;
                    if (cur.Length > 0 && TW(g, candidate, ft) > maxW)
                    {
                        if (TW(g, u, ft) > maxW)
                        {
                            // 单个词本身超宽（长英文/链接）：先收当前行，再在词内硬断
                            lines.Add(cur.TrimEnd());
                            cur = "";
                            string piece = "";
                            foreach (char ch in u)
                            {
                                if (piece.Length > 0 && TW(g, piece + ch, ft) > maxW)
                                {
                                    lines.Add(piece);
                                    piece = ch.ToString();
                                }
                                else piece += ch;
                            }
                            cur = piece;
                        }
                        else
                        {
                            lines.Add(cur.TrimEnd());
                            cur = u;
                        }
                    }
                    else cur = candidate;
                }
                if (cur.Length > 0) lines.Add(cur.TrimEnd());
                if (lines.Count == 0) lines.Add("");
                if (IsMostlyCjk(text)) BalanceLastTwo(lines, g, ft, maxW);
                return lines;
            }

            private static bool IsMostlyCjk(string text)
            {
                int cjk = 0, total = 0;
                foreach (char c in text)
                {
                    if (char.IsWhiteSpace(c)) continue;
                    total++;
                    if (c >= 0x4E00 && c <= 0x9FFF) cjk++;
                }
                return total > 0 && cjk * 2 >= total;
            }

            private void BalanceLastTwo(List<string> lines, Graphics g, Font ft, float maxW)
            {
                if (lines.Count < 2) return;
                int a = lines.Count - 2;
                int b = lines.Count - 1;
                int guard = 0;
                while (guard++ < 80)
                {
                    string la = lines[a];
                    string lb = lines[b];
                    if (la.Length == 0) break;
                    if (TW(g, lb, ft) >= TW(g, la, ft) * 0.82f) break;
                    char ch = la[la.Length - 1];
                    string newLa = la.Substring(0, la.Length - 1);
                    string newLb = ch + lb;
                    if (TW(g, newLb, ft) > maxW) break;
                    lines[a] = newLa;
                    lines[b] = newLb;
                }
            }

            private List<string> PickLines(Graphics g, string text, float maxW, float start, float min,
                FontStyle style, out float size)
            {
                for (float s = start; s >= min; s -= 2f)
                {
                    Font ft = Pen2.Ui(s, style);
                    List<string> ls = Wrap(g, text, ft, maxW);
                    if (ls.Count <= 2) { size = s; return ls; }
                }
                size = min;
                List<string> fallback = Wrap(g, text, Pen2.Ui(min, style), maxW);
                if (fallback.Count > 2)
                {
                    Font ftMin = Pen2.Ui(min, style);
                    string second = fallback[1];
                    while (second.Length > 0 && TW(g, second + "…", ftMin) > maxW)
                        second = second.Substring(0, second.Length - 1);
                    fallback = new List<string> { fallback[0], second + "…" };
                }
                return fallback;
            }

            // ================= 资产 =================

            private Image CurrentCover()
            {
                Song now = _f.Now;
                if (now != null && now.CoverImage != null) return now.CoverImage;
                if (_placeholder == null) _placeholder = MakePlaceholder();
                return _placeholder;
            }

            private static Bitmap MakePlaceholder()
            {
                Bitmap b = new Bitmap(512, 512);
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath clip = RR(new Rectangle(0, 0, 512, 512), 58))
                    {
                        g.SetClip(clip);
                        ColorBlend cb = new ColorBlend(3);
                        cb.Positions = new float[] { 0f, 0.52f, 1f };
                        cb.Colors = new Color[] { Color.FromArgb(255, 92, 71, 184), Color.FromArgb(255, 115, 130, 220), Color.FromArgb(255, 115, 199, 242) };
                        using (LinearGradientBrush br = new LinearGradientBrush(new Rectangle(0, 0, 512, 512),
                            Color.FromArgb(255, 92, 71, 184), Color.FromArgb(255, 115, 199, 242), 48f))
                        {
                            br.InterpolationColors = cb;
                            g.FillRectangle(br, 0, 0, 512, 512);
                        }
                        using (Font f = Pen2.Ui(150f, FontStyle.Bold))
                        using (SolidBrush w = new SolidBrush(Color.FromArgb(220, 255, 255, 255)))
                        {
                            StringFormat c = new StringFormat(StringFormat.GenericTypographic);
                            c.Alignment = StringAlignment.Center;
                            c.LineAlignment = StringAlignment.Center;
                            g.DrawString("♪", f, w, new RectangleF(0, 30, 512, 460), c);
                        }
                    }
                }
                return b;
            }

            private void EnsureTint(Image cover)
            {
                if (ReferenceEquals(_tintSrc, cover)) return;
                _tintSrc = cover;
                Color avg = AverageCoverColor(cover);
                _tint = Blend(avg, Color.White, 0.22f);
                _tint2 = Blend(_tint, Color.Black, 0.46f);
                _glowColor = _tint;
                ClearGlowCache();
                ClearGroundCache();
            }

            private void ClearGlowCache()
            {
                foreach (var v in _glowCache.Values) { try { v.Dispose(); } catch { } }
                _glowCache.Clear();
                _glowSizeKey = "";
            }

            private void ClearGroundCache()
            {
                foreach (var v in _groundCache.Values) { try { v.Dispose(); } catch { } }
                _groundCache.Clear();
                _groundSizeKey = "";
            }

            /// <summary>取一张「显示尺寸=size、中心透明度=centerAlpha」的径向光晕（PArgb，烘焙好 alpha，直接贴）。</summary>
            private Bitmap GetGlow(int size, int centerAlpha)
            {
                if (size < 32) size = 32;
                size = ((size + 15) / 16) * 16;                 // 16px 一档，避免逐帧重建
                int a = Math.Max(0, Math.Min(255, centerAlpha));
                string sk = size.ToString();
                if (sk != _glowSizeKey)
                {
                    // 尺寸变了旧档全作废（每张约 0.8–1MB，不能无限攒）
                    ClearGlowCache();
                    _glowSizeKey = sk;
                }
                string key = sk + "|" + a;
                Bitmap b;
                if (_glowCache.TryGetValue(key, out b)) return b;
                if (_glowCache.Count >= 6) ClearGlowCache();
                try
                {
                    // 程序化径向渐变：逐像素写入预乘位图（几万像素 <1ms），
                    // 不再使用昂贵的 PathGradientBrush（每次切歌重建会吃掉十几毫秒）。
                    b = MakeRadialGlow(size, _glowColor, a);
                    _glowSizeKey = sk;
                    _glowCache[key] = b;
                    return b;
                }
                catch (OutOfMemoryException) { return null; }
            }

            private static Bitmap MakeRadialGlow(int size, Color c, int centerAlpha)
            {
                Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    int stride = bd.Stride;
                    byte[] buf = new byte[stride * size];
                    float cx = (size - 1) / 2f, cy = cx;
                    float inv = 1f / Math.Max(1f, size / 2f);
                    for (int y = 0; y < size; y++)
                    {
                        float dy = (y - cy) * inv;
                        int row = y * stride;
                        for (int x = 0; x < size; x++)
                        {
                            float dx = (x - cx) * inv;
                            float r2 = dx * dx + dy * dy;
                            if (r2 >= 1f) continue;
                            float t = 1f - (float)Math.Sqrt(r2);
                            // smoothstep：中心饱满、边缘平滑收敛到 0
                            float f = t * t * (3f - 2f * t);
                            int a = (int)(centerAlpha * f);
                            if (a <= 0) continue;
                            int o = row + x * 4;
                            buf[o] = (byte)(c.B * a / 255);
                            buf[o + 1] = (byte)(c.G * a / 255);
                            buf[o + 2] = (byte)(c.R * a / 255);
                            buf[o + 3] = (byte)a;
                        }
                    }
                    System.Runtime.InteropServices.Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
                }
                finally { bmp.UnlockBits(bd); }
                return bmp;
            }

            /// <summary>取一张「显示尺寸 w×h、中心透明度=centerAlpha」的椭圆地面阴影（烘焙好 alpha，直接贴）。</summary>
            private Bitmap GetGround(int w, int h, int centerAlpha)
            {
                if (w < 8) w = 8;
                if (h < 4) h = 4;
                w = ((w + 7) / 8) * 8;                          // 8px 一档
                h = ((h + 3) / 4) * 4;
                int a = Math.Max(0, Math.Min(255, centerAlpha));
                string sk = w + "x" + h;
                if (sk != _groundSizeKey)
                {
                    ClearGroundCache();
                    _groundSizeKey = sk;
                }
                string key = sk + "|" + a;
                Bitmap b;
                if (_groundCache.TryGetValue(key, out b)) return b;
                if (_groundCache.Count >= 8) ClearGroundCache();
                try
                {
                    // 程序化椭圆阴影（逐像素写入 PArgb，几百像素宽只要 <0.3ms），
                    // 替代每次切歌重建一次的 PathGradientBrush。
                    b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                    BitmapData bd = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                    try
                    {
                        int stride = bd.Stride;
                        byte[] buf = new byte[stride * h];
                        float rx = w / 2f, ry = h * 0.375f, cx = (w - 1) / 2f, cy = (h - 1) / 2f;
                        for (int y = 0; y < h; y++)
                        {
                            float dy = (y - cy) / ry;
                            int row = y * stride;
                            for (int x = 0; x < w; x++)
                            {
                                float dx = (x - cx) / rx;
                                float r2 = dx * dx + dy * dy;
                                if (r2 >= 1f) continue;
                                float t = 1f - (float)Math.Sqrt(r2);
                                int aa = (int)(a * t * t);
                                if (aa <= 0) continue;
                                buf[row + x * 4 + 3] = (byte)aa;
                            }
                        }
                        System.Runtime.InteropServices.Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
                    }
                    finally { b.UnlockBits(bd); }
                    _groundSizeKey = sk;
                    _groundCache[key] = b;
                    return b;
                }
                catch (OutOfMemoryException) { return null; }
            }

            private static Color AverageCoverColor(Image img)
            {
                try
                {
                    // 8×8 采样 + 一次绘制，64 次 GetPixel 远快于原来的 16×16=256 次
                    Bitmap small = new Bitmap(8, 8, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.Bilinear;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(img, 0, 0, 8, 8);
                    }
                    long rr = 0, gg = 0, bb = 0;
                    int n = 0;
                    for (int y = 0; y < 8; y++)
                        for (int x = 0; x < 8; x++)
                        {
                            Color c = small.GetPixel(x, y);
                            if (c.A < 128) continue;
                            rr += c.R; gg += c.G; bb += c.B; n++;
                        }
                    small.Dispose();
                    if (n == 0) n = 1;
                    return Color.FromArgb((int)(rr / n), (int)(gg / n), (int)(bb / n));
                }
                catch { return Color.FromArgb(120, 140, 255); }
            }

            private void EnsureBg(Image cover, int w, int h)
            {
                if (_bgBlur != null && _bgW == w && _bgH == h && ReferenceEquals(_bgSrc, cover)) return;
                if (_bgBlur != null) { _bgBlur.Dispose(); _bgBlur = null; }
                _bgSrc = cover;
                _bgW = w; _bgH = h;
                int bw = Math.Max(24, w / 10);
                int bh = Math.Max(24, h / 10);
                // 必须是预乘 PArgb 且不透明：之前用默认的 32bppArgb 透明底图，
                // 再在 _backdrop(PArgb) 上用高速双线性放大 10 倍，GDI+ 的 ARGB→PArgb
                // 快速缩放会在高亮像素处溢出成纯白噪点（沿封面亮部/光环出现一圈白色散点），
                // 且边缘采样出透明像素；改为不透明 PArgb 底图 + 半像素偏移，一次根治。
                Bitmap b = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.Clear(Color.FromArgb(255, 12, 13, 20));
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    if (cover != null) g.DrawImage(cover, 0, 0, bw, bh);
                }
                _bgBlur = b;
            }

            /// <summary>按尺寸/主题版本缓存静态叠层（压暗 + 底部渐变 + 颗粒 + 暗角）。</summary>
            private bool EnsureOverlay(int w, int h)
            {
                if (_overlay != null && _ovW == w && _ovH == h && _ovVer == Theme.Version) return true;
                try
                {
                    if (_overlay != null) { _overlay.Dispose(); _overlay = null; }
                    EnsureGrain();
                    Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                    using (Graphics g = Graphics.FromImage(b))
                    {
                        g.Clear(Color.FromArgb(0, 0, 0, 0));
                        using (SolidBrush dim = new SolidBrush(Color.FromArgb(156, 6, 7, 13)))
                            g.FillRectangle(dim, 0, 0, w, h);

                        RectangleF bottomGrad = new RectangleF(0, h * 0.42f, w, h * 0.58f);
                        using (LinearGradientBrush bg2 = new LinearGradientBrush(bottomGrad,
                            Color.FromArgb(0, 5, 6, 11), Color.FromArgb(196, 5, 6, 11), 90f))
                            g.FillRectangle(bg2, bottomGrad);

                        using (TextureBrush tb = new TextureBrush(_grain))
                            g.FillRectangle(tb, 0, 0, w, h);

                        using (var path = new GraphicsPath())
                        {
                            path.AddRectangle(new Rectangle(0, 0, w, h));
                            using (var pgb = new PathGradientBrush(path))
                            {
                                pgb.CenterColor = Color.FromArgb(0, 0, 0, 0);
                                pgb.SurroundColors = new Color[] { Color.FromArgb(150, 0, 0, 0) };
                                g.FillRectangle(pgb, 0, 0, w, h);
                            }
                        }
                    }
                    _overlay = b;
                    _ovW = w; _ovH = h; _ovVer = Theme.Version;
                    return true;
                }
                catch (OutOfMemoryException) { return false; }
            }

            private void EnsureGrain()
            {
                if (_grain != null) return;
                Bitmap b = new Bitmap(128, 128);
                Random r = new Random(123);
                for (int y = 0; y < 128; y++)
                    for (int x = 0; x < 128; x++)
                    {
                        int v = r.Next(0, 255);
                        int a = r.Next(0, 9);
                        b.SetPixel(x, y, Color.FromArgb(a, v, v, v));
                    }
                _grain = b;
            }

            /// <summary>
            /// 背景 = 1/10 模糊封面放大 + 静态叠层（1:1）。切歌时只重画这两次 blit，
            /// 不再每首歌做 5 次全屏填充/纹理平铺/暗角混合，避免连续切歌掉帧。
            /// </summary>
            private bool EnsureBackdrop(Image cover, int w, int h)
            {
                if (_backdrop != null && _bdW == w && _bdH == h
                    && ReferenceEquals(_bdSrc, cover) && _bdVer == Theme.Version) return true;
                _bdW = w; _bdH = h; _bdSrc = cover; _bdVer = Theme.Version;

                // 切歌时复用同一块全屏 PArgb 缓冲重画，不再每首歌 new 一张 3–4MB 的位图（减少 LOH 与 GC）
                Bitmap b = _backdrop;
                bool fresh = b == null || b.Width != w || b.Height != h
                    || b.PixelFormat != PixelFormat.Format32bppPArgb;
                try
                {
                    EnsureBg(cover, w, h);
                    if (!EnsureOverlay(w, h)) { _bdSrc = null; return false; }

                    if (fresh)
                    {
                        if (b != null) { try { b.Dispose(); } catch { } }
                        b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                    }
                    using (Graphics g = Graphics.FromImage(b))
                    {
                        // 底图是 1/10 缩略图放大 10 倍，双线性已经足够糊，比高质量双线性快得多
                        g.InterpolationMode = InterpolationMode.Bilinear;
                        g.CompositingQuality = CompositingQuality.HighSpeed;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(_bgBlur, 0, 0, w, h);
                        g.DrawImageUnscaled(_overlay, 0, 0);
                    }
                    _backdrop = b;
                    return true;
                }
                catch (OutOfMemoryException)
                {
                    // 内存紧张时放弃合成位图，调用方改用纯色/原图降级，下一帧自动重试。
                    if (fresh && b != null) { try { b.Dispose(); } catch { } }
                    if (_backdrop != null) { try { _backdrop.Dispose(); } catch { } _backdrop = null; }
                    _bdSrc = null;
                    return false;
                }
            }

            private void DrawImageAlpha(Graphics g, Image img, RectangleF dest, float alpha)
            {
                if (alpha <= 0.01f || img == null) return;
                if (_ia == null) { _ia = new ImageAttributes(); _cm = new ColorMatrix(); }
                _cm.Matrix33 = alpha;
                _ia.SetColorMatrix(_cm);
                Rectangle dr = Rectangle.Round(dest);
                g.DrawImage(img, dr, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, _ia);
            }

            // ================= 封面 3D 透视缓存 =================

            private Bitmap GetCoverCache(Image src, float angle, float cw)
            {
                // 固定角度的斜放透视：按物理像素生成一次，切歌/尺寸/角度桶/UI 缩放变化才重建。
                int cwi = Math.Max(64, (int)Math.Round(cw * _ui));
                int angleBucket = (int)Math.Round(angle * 20f);
                if (_coverCache != null && _coverCw == cwi && _coverAngle == angleBucket
                    && Math.Abs(_coverUi - _ui) < 0.001f
                    && ReferenceEquals(_coverCacheSrc, src))
                    return _coverCache;
                if (_coverCache != null) { _coverCache.Dispose(); _coverCache = null; }
                _coverCw = cwi;
                _coverAngle = angleBucket;
                _coverUi = _ui;
                _coverCacheSrc = src;

                Bitmap card = null;
                Bitmap persp = null;
                try
                {
                    card = BuildRoundedSquare(src, cwi);
                    if (card == null) return null;
                    if (Math.Abs(angle) < 0.03f)
                    {
                        _coverCache = card;
                        return card;
                    }
                    persp = BuildPerspective(card, angle);
                    if (persp == null)
                    {
                        // 透视失败就用圆角卡兜底，绝不返回残图/黑块
                        _coverCache = card;
                        return card;
                    }
                    card.Dispose();
                    _coverCache = persp;
                    return persp;
                }
                catch (Exception ex)
                {
                    if (persp != null) persp.Dispose();
                    if (card != null) card.Dispose();
                    Log.Warn("[cover] 透视缓存失败，降级直绘：" + ex.GetType().Name + " " + ex.Message);
                    return null;
                }
            }

            private static Bitmap BuildRoundedSquare(Image src, int cwi)
            {
                Bitmap bmp = new Bitmap(cwi, cwi, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;

                    int radius = Math.Max(8, (int)(cwi * 0.07f));
                    Rectangle cardRect = new Rectangle(0, 0, cwi - 1, cwi - 1);
                    using (GraphicsPath path = RR(cardRect, radius))
                    {
                        g.SetClip(path);
                        MainForm.DrawCoverFill(g, src, new Rectangle(0, 0, cwi, cwi));
                        g.ResetClip();
                        using (Pen edge = new Pen(Color.FromArgb(42, 255, 255, 255), 1f))
                            g.DrawPath(edge, path);
                    }
                }
                return bmp;
            }

            // 绕 Y 轴旋转的近似透视：36 列条带，每列按深度缩放并垂直居中；
            // 用近端归一化保证结果仍在 cwi×cwi 画布内，相邻列重叠 1.2px 防露缝。
            private static Bitmap BuildPerspective(Bitmap card, float angle)
            {
                int cwi = card.Width;
                double sin = Math.Sin(angle);
                double f = cwi * 2.4;
                double pNear = f / (f - cwi * 0.5 * Math.Abs(sin));
                double norm = 1.0 / pNear;

                Bitmap outBmp = new Bitmap(cwi, cwi, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(outBmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.CompositingQuality = CompositingQuality.HighSpeed;
                    g.PixelOffsetMode = PixelOffsetMode.Half;

                    const int cols = 28;
                    float center = cwi / 2f;
                    for (int i = 0; i < cols; i++)
                    {
                        double u0 = (double)i / cols;
                        double u1 = (double)(i + 1) / cols;
                        double z0 = (u0 - 0.5) * cwi * sin;
                        double z1 = (u1 - 0.5) * cwi * sin;
                        double p0 = f / (f + z0) * norm;
                        double p1 = f / (f + z1) * norm;
                        double x0 = (u0 - 0.5) * cwi * p0;
                        double x1 = (u1 - 0.5) * cwi * p1;

                        float dx = center + (float)x0;
                        float dw = (float)(x1 - x0) + 1.2f;
                        float dh = (float)(cwi * (p0 + p1) * 0.5);
                        float dy = center - dh / 2f;
                        float sx = (float)(u0 * cwi);
                        float sw = (float)((u1 - u0) * cwi) + 1.2f;

                        g.DrawImage(card,
                            new RectangleF(dx, dy, dw, dh),
                            new RectangleF(sx, 0, sw, cwi),
                            GraphicsUnit.Pixel);
                    }
                }
                return outBmp;
            }

            // 左右相邻封面：小尺寸圆角卡 + 整体斜切（仿射，单次绘制，不做透视条带，省内存）。
            private Bitmap GetSideCache(Song s, float size, float skew)
            {
                int si = Math.Max(48, (int)Math.Round(size * _ui));
                int skewBucket = (int)Math.Round(skew * 20f);
                string key = (s == null ? "__ph__" : (s.Key ?? "")) + "|" + si + "|" + skewBucket;
                bool left = skew < 0f;

                if (left)
                {
                    if (_sideL != null && _sideLKey == key) return _sideL;
                    if (_sideL != null) { _sideL.Dispose(); _sideL = null; }
                    _sideLKey = key;
                }
                else
                {
                    if (_sideR != null && _sideRKey == key) return _sideR;
                    if (_sideR != null) { _sideR.Dispose(); _sideR = null; }
                    _sideRKey = key;
                }

                Image src = (s != null && s.CoverImage != null) ? s.CoverImage : _placeholder;
                Bitmap card = BuildRoundedSquare(src, si);
                float sk = skew * si;
                int outW = si + (int)Math.Abs(sk) + 2;
                Bitmap outBmp = new Bitmap(outW, si, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(outBmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.CompositingQuality = CompositingQuality.HighSpeed;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    // 先斜切、再把负方向（左邻）多出的部分平移回画布内
                    using (Matrix mx = new Matrix())
                    {
                        mx.Shear(skew, 0f);
                        if (skew < 0f) mx.Translate(-sk, 0f);
                        g.Transform = mx;
                        g.DrawImage(card, 0, 0);
                    }
                }
                card.Dispose();
                // 固定基础透明度直接烘焙进位图，热路径不再每帧对两张邻封面做 ColorMatrix + 缩放。
                bool hasReal = s != null && s.CoverImage != null;
                ApplyAlphaInPlace(outBmp, hasReal ? 0.46f : 0.30f);

                if (left) _sideL = outBmp; else _sideR = outBmp;
                return outBmp;
            }

            private readonly Queue<Song> _coverQueue = new Queue<Song>();
            private int _coverPump;

            private void KickSideCover(Song s, string side)
            {
                if (s == null || s.CoverImage != null || string.IsNullOrEmpty(s.PicUrl)) return;
                string k = side + ":" + (s.Key ?? s.PicUrl);
                if (!_sideKicked.Add(k)) return;
                _coverQueue.Enqueue(s);
                PumpCoverQueue();
            }

            // 严格串行下载/解码封面：以前连续切歌时每首各开一个 Task，几十个线程同时做
            // GDI+ 解码会抢全局图形锁，UI 线程绘制被卡住 200~400ms；串行后同一时刻只解一张图。
            private async void PumpCoverQueue()
            {
                if (System.Threading.Interlocked.CompareExchange(ref _coverPump, 1, 0) != 0) return;
                try
                {
                    while (_coverQueue.Count > 0)
                    {
                        Song s = _coverQueue.Dequeue();
                        if (s == null || s.CoverImage != null) continue;
                        try { await _f.LoadOneCover(s); } catch { }
                    }
                }
                finally { System.Threading.Interlocked.Exchange(ref _coverPump, 0); }
            }

            /// <summary>队列不堵时再提前预热后第 2 首，连续切歌时封面已就绪。</summary>
            private void PrefetchCoversAround()
            {
                if (_coverQueue.Count > 2) return;
                // 只是在工作线程之外排一首待预热封面；PumpCoverQueue 保证同一时刻只解一张图
                var q = _f.Queue;
                if (q == null || q.Count <= 2 || _f.QueueIndex < 0) return;
                int idx = (_f.QueueIndex + 2) % q.Count;
                Song s = q[idx];
                if (s == null || s.CoverImage != null || string.IsNullOrEmpty(s.PicUrl)) return;
                string k = "P:" + (s.Key ?? s.PicUrl);
                if (!_sideKicked.Add(k)) return;
                _coverQueue.Enqueue(s);
                if (_coverQueue.Count > 160) _coverQueue.Clear();
                PumpCoverQueue();
            }

            // 绘制一侧邻封面并回写命中矩形；hover 时轻微放大、提亮。
            private void DrawSide(Graphics g, Song s, float centerX, float cy,
                float size, float skew, bool left)
            {
                if (s == null) return;
                Bitmap bmp = GetSideCache(s, size, skew);
                if (bmp == null) return;

                Rectangle hit = Rectangle.Round(new RectangleF(
                    centerX - size * 0.66f, cy - size / 2f, size * 1.32f, size));
                float hover = _f.HoverA(hit);

                float scale = 1f + hover * 0.07f;
                float w = bmp.Width / _ui * scale;
                float h = bmp.Height / _ui * scale;
                float dx = centerX - w / 2f, dy = cy - h / 2f;
                if (scale <= 1.001f)
                {
                    DrawBmp(g, bmp, dx, dy);
                }
                else
                {
                    var st = g.Save();
                    try
                    {
                        g.ResetTransform();
                        g.InterpolationMode = InterpolationMode.Bilinear;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(bmp, new RectangleF(dx * _ui, (dy + _f.StageSlideY) * _ui, w * _ui, h * _ui));
                    }
                    finally { g.Restore(st); }
                }

                if (left) _carLRect = hit; else _carRRect = hit;
            }

            // ---- 转盘交互（由 MainForm 鼠标事件转发）----

            public bool CarouselTryDown(Point p)
            {
                if (!_f.IsStage3D) return false;
                if (_carCRect.Contains(p))
                {
                    _carDragging = true;
                    _carLastX = p.X;
                    _carAccum = 0f;
                    return true;
                }
                return false;
            }

            public bool CarouselDragMove(Point p)
            {
                if (!_carDragging) return false;
                int dx = p.X - _carLastX;
                _carLastX = p.X;
                _carDragX += dx;
                _carAccum += dx;

                float coverLogicalW = _coverCw / Math.Max(0.1f, _ui);
                float threshold = Math.Max(46f, coverLogicalW * 0.22f);
                int nowTick = Environment.TickCount;
                if (_carAccum <= -threshold)
                {
                    if (nowTick - _lastCarSwitchTick >= 140)
                    {
                        _lastCarSwitchTick = nowTick;
                        _f.Next();
                        _carAccum = 0f;
                    }
                    else _carAccum = -threshold;
                }
                else if (_carAccum >= threshold)
                {
                    if (nowTick - _lastCarSwitchTick >= 140)
                    {
                        _lastCarSwitchTick = nowTick;
                        _f.Prev();
                        _carAccum = 0f;
                    }
                    else _carAccum = threshold;
                }
                float max = Math.Max(32f, _coverCw / Math.Max(0.1f, _ui) * 0.34f);
                if (_carDragX > max) _carDragX = max;
                if (_carDragX < -max) _carDragX = -max;
                return true;
            }

            public void CarouselDragUp()
            {
                _carDragging = false;
            }

            public bool CarouselWheel(Point p, int delta)
            {
                if (!_f.IsStage3D) return false;
                if (!_carWheelRect.Contains(p)) return false;
                if (delta == 0) return false;
                // 连续滚轮/快速连点转盘时合并切歌请求：至少间隔 110ms 再切下一首，
                // 避免 3D 舞台背景/封面缓存和流解析被十几个请求同时打爆导致画面卡顿。
                int now = Environment.TickCount;
                if (now - _lastCarSwitchTick < 110) return true;
                _lastCarSwitchTick = now;
                if (delta > 0) _f.Prev();
                else _f.Next();
                return true;
            }

            // 转盘（含左右邻封面）的整体包围区，供歌单架/队列的贴边 hover 判定避让：
            // 鼠标在封面高度内时，贴边呼出热区要收窄到封面左/右缘之外，避免“想点封面却弹出架子把封面挤走”。
            public Rectangle CarouselBand { get { return _carWheelRect; } }

            // ================= 歌词 =================

            private void DrawLyrics(Graphics g, float x, float maxW, float centerY, float s)
            {
                var lines = _f.LyricLines;
                int idx = _f.LyricIndex;
                double pos = _f.PositionSec;

                // 兜底：启动瞬间 / 索引异常时按时间重算
                if (lines == null || lines.Count == 0)
                {
                    string empty = string.IsNullOrEmpty(_f.LyricStatus) ? "暂无歌词" : _f.LyricStatus;
                    Font ef = Pen2.Ui(30f * s, FontStyle.Bold);
                    DrawStr(g, empty, ef, A(210, Color.White), x, centerY - 18f * s);
                    return;
                }
                if (idx < 0 || idx >= lines.Count)
                {
                    try { idx = Lrc.ActiveIndex(lines, pos); } catch { idx = -1; }
                }
                bool introWait = false;
                if (idx < 0)
                {
                    // 歌词已加载、只是还没到第一行（前奏/间奏）：显示第一句待唱，
                    // 不能误报“暂无歌词”。钳到 0 后由 introWait 让第一句保持可见。
                    if (lines.Count > 0)
                    {
                        idx = 0;
                        introWait = true;
                    }
                    else
                    {
                        string empty = string.IsNullOrEmpty(_f.LyricStatus) ? "暂无歌词" : _f.LyricStatus;
                        Font ef = Pen2.Ui(30f * s, FontStyle.Bold);
                        DrawStr(g, empty, ef, A(210, Color.White), x, centerY - 18f * s);
                        return;
                    }
                }

                LyricLine cur = lines[idx];
                double dur = cur.Dur;
                if (dur <= 0.05)
                {
                    if (idx + 1 < lines.Count) dur = lines[idx + 1].At - cur.At;
                    if (dur <= 0.05) dur = 4.0;
                }
                float progress = (float)((pos - cur.At) / dur);
                if (progress < 0) progress = 0;
                if (progress > 1) progress = 1;

                float age = (float)(pos - cur.At);
                if (age < 0) age = 0;
                if (age > 0.45f) age = 0.45f;
                float k = age / 0.45f;
                float enter = 1f - (1f - k) * (1f - k) * (1f - k);

                // 换行/字号/翻译只在「当前行、可用宽度、缩放」变化时重算；
                // 播放进度只影响逐字裁剪，不影响排版，避免每帧数百次 MeasureString。
                string key = idx + "|" + (cur.Text ?? "") + "|" + (cur.Trans ?? "")
                    + "|" + Math.Round(maxW, 1) + "|" + Math.Round(s, 3);
                List<string> wrapped;
                List<string> trans;
                float size, lineH, transH, totalH;
                if (key != _lyricKey)
                {
                    _lyricKey = key;
                    wrapped = PickLines(g, cur.Text ?? "", maxW, 50f * s, 21f * s, FontStyle.Bold, out size);
                    lineH = size * 1.34f;

                    trans = Wrap(g, cur.Trans ?? "", Pen2.Ui(18f * s, FontStyle.Regular), maxW);
                    if (trans.Count > 2)
                    {
                        Font tf0 = Pen2.Ui(18f * s, FontStyle.Regular);
                        string t2 = trans[1];
                        while (t2.Length > 0 && TW(g, t2 + "…", tf0) > maxW)
                            t2 = t2.Substring(0, t2.Length - 1);
                        trans = new List<string> { trans[0], t2 + "…" };
                    }
                    transH = trans.Count * 27f * s;
                    totalH = wrapped.Count * lineH + (trans.Count > 0 ? 14f * s + transH : 0);

                    _lyricWrapped = wrapped;
                    _lyricTrans = trans;
                    _lyricSize = size;
                    _lyricLineH = lineH;
                    _lyricTransH = transH;
                    _lyricTotalH = totalH;

                    // 预计算每行 0..len 个字符前缀的整串宽度（只在换句/换行/缩放时执行）
                    Font lf = Pen2.Ui(size, FontStyle.Bold);
                    List<float[]> pw = new List<float[]>(wrapped.Count);
                    for (int li = 0; li < wrapped.Count; li++)
                    {
                        string ln = wrapped[li];
                        float[] arr = new float[ln.Length + 1];
                        for (int c = 1; c <= ln.Length; c++)
                            arr[c] = TW(g, ln.Substring(0, c), lf);
                        pw.Add(arr);
                    }
                    _lyricPrefixW = pw;
                }
                else
                {
                    wrapped = _lyricWrapped;
                    trans = _lyricTrans;
                    size = _lyricSize;
                    lineH = _lyricLineH;
                    transH = _lyricTransH;
                    totalH = _lyricTotalH;
                }
                Font ft = Pen2.Ui(size, FontStyle.Bold);
                float top = centerY - totalH / 2f;

                // 上一句（景深）
                if (idx > 0)
                {
                    Font pf = Pen2.Ui(18f * s, FontStyle.Regular);
                    string prevText = lines[idx - 1].Text ?? "";
                    string pKey = idx + "|" + prevText + "|" + Math.Round(maxW, 1) + "|" + Math.Round(s, 3);
                    if (pKey != _prevKey)
                    {
                        _prevKey = pKey;
                        _prevEll = Ellipsis(g, prevText, pf, maxW);
                    }
                    // 进入时轻微上移 + 淡入，和当前句的上滑节奏一致
                    float py = top - 38f * s + (1f - enter) * 10f * s;
                    DrawStr(g, _prevEll, pf, A((int)(50 * enter), Color.White), x, py);
                }

                float y = DrawCurrent(g, wrapped, x, top, lineH, maxW, progress, enter, ft, s, _lyricPrefixW, introWait);

                if (trans.Count > 0)
                {
                    Font tf = Pen2.Ui(18f * s, FontStyle.Regular);
                    for (int i = 0; i < trans.Count; i++)
                        DrawStr(g, trans[i], tf, A((int)(128 * enter), Color.White),
                            x, y + 14f * s + i * 27f * s);
                }
            }

            private float DrawCurrent(Graphics g, List<string> lines, float x, float topY, float lineH,
                float maxW, float progress, float enter, Font ft, float s, List<float[]> prefixWidths,
                bool introWait)
            {
                // 歌词颜色跟随设置（未唱用本色低透明，已唱用提亮色）；设置缺失时回退白色。
                Color lyricIdle = Color.White;
                Color lyricPlay = Color.White;
                if (_f.St != null)
                {
                    lyricIdle = _f.St.LyricColor;
                    lyricPlay = _f.St.LyricHiColor;
                }
                int totalChars = 0;
                for (int i = 0; i < lines.Count; i++) totalChars += lines[i].Length;
                int played = (int)Math.Round(progress * totalChars);
                int startChar = 0;

                for (int i = 0; i < lines.Count; i++)
                {
                    string line = lines[i];
                    float ly = topY + i * lineH + (1f - enter) * 12f * s;

                    // 柔光：随节拍轻微呼吸（起拍已平滑，不会硬闪），上限避免过曝
                    int glowA = (int)(70f * enter * (0.85f + 0.30f * _beat));
                    if (glowA > 96) glowA = 96;
                    Color glow = A(glowA, _tint);
                    DrawStr(g, line, ft, glow, x, ly + 2.4f * s);
                    DrawStr(g, line, ft, glow, x, ly - 2.4f * s);
                    // 未唱底色；前奏等待时第一句直接给足透明度，避免被误当成“没有歌词”
                    int idleA = introWait ? 96 : (int)(54 * enter);
                    DrawStr(g, line, ft, A(idleA, lyricIdle), x, ly);

                    int k = played - startChar;
                    if (k < 0) k = 0;
                    if (k > line.Length) k = line.Length;
                    if (k > 0)
                    {
                        // 前缀宽度在换句时已按整串（含 kerning）预计算，这里直接查表，
                        // 不再每帧 Substring/MeasureString；裁剪后整行重绘白色，避免逐字错位。
                        float pw = 0f;
                        if (prefixWidths != null && i < prefixWidths.Count
                            && k < prefixWidths[i].Length)
                            pw = prefixWidths[i][k];
                        else
                            pw = TW(g, line.Substring(0, k), ft);
                        var state = g.Save();
                        g.SetClip(new RectangleF(x - 6f * s, ly - 5f * s,
                            pw + 10f * s, ft.Height + 10f * s), CombineMode.Replace);
                        DrawStr(g, line, ft, A((int)(255 * enter), lyricPlay), x, ly);
                        g.Restore(state);
                    }
                    startChar += line.Length;
                }
                return topY + lines.Count * lineH;
            }

            // ================= 主绘制 =================

            public void Paint(Graphics g, Rectangle r)
            {
                int nowMs = Environment.TickCount;
                // 熔断期不碰任何位图，只铺深色底；20 秒后自动重试（内存可能已被释放）
                if (nowMs < _oomUntilMs)
                {
                    try { g.FillRectangle(Pen2.B(Color.FromArgb(255, 6, 7, 13)), r); } catch { }
                    return;
                }
                _ui = Math.Max(0.5f, _f.UiScale);   // 缓存位图按物理像素生成并 1:1 blit
                if (_lastTick == 0) _lastTick = nowMs;
                float dt = (nowMs - _lastTick) / 1000f;
                _lastTick = nowMs;
                if (dt > 0.1f) dt = 0.1f;
                _time += dt;

                // 转盘拖动松手后弹性回中（指数衰减，不抖）
                if (!_carDragging)
                {
                    if (Math.Abs(_carDragX) > 0.2f)
                        _carDragX *= (float)Math.Exp(-dt * 12f);
                    else
                        _carDragX = 0f;
                }

                // 节拍 / 能量平滑
                var spec = _f.Spec;
                float k = Math.Min(1f, dt * 8f);
                if (spec != null)
                {
                    _energy += (Math.Min(1f, spec.Energy) - _energy) * k;
                    float b = Math.Min(1f, spec.Beat);
                    // 起拍用快速指数逼近而不是瞬间跳到峰值，避免封面/光晕/阴影硬抖；
                    // 回落仍用指数衰减，保持“踩下去、慢慢松开”的手感。
                    float atk = Math.Min(1f, dt * 16f);
                    if (b > _beat) _beat += (b - _beat) * atk;
                    else _beat *= (float)Math.Exp(-dt * 4.5);
                }
                else
                {
                    _beat *= (float)Math.Exp(-dt * 4.5);
                }

                // 窄/竖窗：封面居中竖排，透视角度也收小，避免边缘被拉成一条长线。
                bool narrowStage = r.Width < 720f || r.Width < r.Height * 1.05f;

                // 斜放角度固定（不随鼠标摆动，避免抖动与缓存反复重建）。
                float targetAngle = narrowStage ? 0.08f : 0.20f;

                var swT = System.Diagnostics.Stopwatch.StartNew();
                Image cover = CurrentCover();
                EnsureTint(cover);

                // 封面来源变化（切歌/首次加载）时启动 0.45s 淡入
                if (!ReferenceEquals(_fadeSrc, cover))
                {
                    _fadeSrc = cover;
                    _fadeT = 0f;
                }
                if (_fadeT < 1f) _fadeT = Math.Min(1f, _fadeT + dt / 0.32f);
                float fade = 1f - (1f - _fadeT) * (1f - _fadeT);

                int bgW = Math.Max(32, Px(r.Width));
                int bgH = Math.Max(32, Px(r.Height));
                bool bgReady = EnsureBackdrop(cover, bgW, bgH);

                float s = Math.Max(0.80f, Math.Min(1.28f, r.Height / DesignH));

                // 静态背景已合成到物理像素 _backdrop，每帧一次 1:1 设备拷贝；内存不足时降级为原图+压暗。
                // 切歌淡入期间先铺一层深色底，再按 alpha 叠新背景，避免旧帧被瞬间替换。
                if (bgReady && _backdrop != null)
                {
                    if (fade >= 0.999f)
                        DrawBmp(g, _backdrop, r.X, r.Y);
                    else
                    {
                        g.FillRectangle(Pen2.B(Color.FromArgb(255, 6, 7, 13)), r);
                        DrawBmpAlpha(g, _backdrop, r.X, r.Y, fade);
                    }
                }
                else
                {
                    try { g.DrawImage(cover, r); } catch { }
                    using (SolidBrush dim = new SolidBrush(Color.FromArgb(176, 6, 7, 13)))
                        g.FillRectangle(dim, r);
                }
                double tBg = swT.Elapsed.TotalMilliseconds;
                swT.Restart();

                // 布局：宽屏左封面+右歌词；窄/竖屏改为封面居中放大、歌词下移，
                // 否则宽度限制会把封面压成左上角一小块、右栏歌词也挤在一起。
                // 左「歌单架」/右「播放队列」是覆盖式浮层（最后绘制）。它们滑出时，
                // 封面转盘与歌词要在剩余宽度内平滑避让，否则左邻封面/歌词会被架子压住“打架”。
                // 收起时 _railTL/_railTR≈0，inset=0，布局与原来完全一致。
                float railL = 0f, railR = 0f;
                try { railL = _f._railTL; railR = _f._railTR; } catch { }
                float insetL = railL * (RailMargin + RailW + 14f);
                float insetR = railR * (RailMargin + RailW + 14f);
                float layX = r.X + insetL;
                float layW = Math.Max(300f, r.Width - insetL - insetR);
                float layRight = layX + layW;

                float cw, cx, cy, lx, maxW, lyricCY;
                float sideSize, gap, skew;
                if (narrowStage)
                {
                    // 窄/竖屏：转盘居中，两侧邻封面只露一小部分，歌词下移。
                    cw = Math.Max(128f, Math.Min(r.Height * 0.32f, layW * 0.56f));
                    cx = layX + layW / 2f;
                    cy = r.Y + r.Height * 0.255f;
                    lx = layX + layW * 0.10f;
                    maxW = layW * 0.80f;
                    lyricCY = r.Y + r.Height * 0.735f;
                    sideSize = cw * 0.50f;
                    gap = cw * 0.70f;
                    skew = 0.10f;
                }
                else
                {
                    // 宽屏：主封面偏左并略缩小，给左右转盘邻封面留位；歌词右移。
                    cw = Math.Max(150f, Math.Min(r.Height * 0.40f, layW * 0.205f));
                    cx = layX + layW * 0.245f;
                    cy = r.Y + r.Height * 0.44f;
                    lx = layX + layW * 0.485f;
                    maxW = layRight - lx - layW * 0.035f;
                    lyricCY = r.Y + r.Height * 0.50f;
                    sideSize = cw * 0.58f;
                    gap = cw * 0.66f;
                    skew = 0.16f;
                }

                // 歌词隐藏后，三个封面（主封面+左右邻封面）平滑移到水平正中；
                // 显示歌词时平滑移回左侧让位位置。窄屏本就居中，不做位移。
                int hideNow = Environment.TickCount;
                float hideDt = _lastHideTick == 0 ? 0.033f
                    : Math.Min(0.05f, (hideNow - _lastHideTick) / 1000f);
                _lastHideTick = hideNow;
                float hideTarget = _f.LyricVisible ? 0f : 1f;
                float hideK = 1f - (float)Math.Exp(-hideDt * 9f);
                _hideAnim += (hideTarget - _hideAnim) * hideK;
                if (Math.Abs(hideTarget - _hideAnim) < 0.002f) _hideAnim = hideTarget;
                if (!narrowStage)
                {
                    float cxShow = layX + layW * 0.245f;
                    float cxCenter = layX + layW / 2f;
                    cx = cxShow + (cxCenter - cxShow) * _hideAnim;
                }

                // 封面后光晕（仅透明度轻微呼吸，尺寸不再脉动，避免封面区域“抖”）。
                // 亮度分 4 档（0.46 / 0.50 / 0.54 / 0.58）预先烘焙进位图，每帧 1:1 贴图，
                // 不再做「480 → 560*s 高质量缩放 + ColorMatrix 叠 alpha」。
                float glowAlpha = 0.46f + 0.12f * _beat;
                int glowBucket = (int)Math.Round((glowAlpha - 0.46f) / 0.04f);
                if (glowBucket < 0) glowBucket = 0; else if (glowBucket > 3) glowBucket = 3;
                Bitmap glowBmp = GetGlow(Px(560f * s), (int)Math.Round(64f * (0.46f + glowBucket * 0.04f)));
                if (glowBmp != null)
                {
                    float lgsz = glowBmp.Width / _ui;
                    DrawBmp(g, glowBmp, cx - lgsz / 2f, cy - lgsz / 2f);
                }

                // 颗粒与暗角已在 EnsureBackdrop 的静态叠层里合成，正常路径不再重复绘制；
                // 背景位图因内存不足降级时由上面的 cover + 压暗兜底即可。

                // 封面保持稳定：不上下悬浮、不随节拍缩放（用户反馈抖动），
                // 地面阴影也固定；节拍只保留在背景光晕的轻微呼吸上。
                float shW = cw * 1.12f;
                float shY = cy + cw / 2f + 54f * s;
                int shBucket = (int)Math.Round(((0.48f + 0.16f * _beat) - 0.48f) / 0.04f);
                if (shBucket < 0) shBucket = 0; else if (shBucket > 3) shBucket = 3;
                Bitmap gndBmp = GetGround(Px(shW), Px(30f * s),
                    (int)Math.Round(150f * (0.48f + shBucket * 0.04f)));
                if (gndBmp != null)
                    DrawBmp(g, gndBmp, cx - gndBmp.Width / (2f * _ui) + _carDragX * 0.3f, shY);

                // 横向滚轮转盘：左右相邻封面先画（压在主封面后），拖动时按 0.45 系数视差移动。
                Song leftSong = null, rightSong = null;
                int leftIdx = -1, rightIdx = -1;
                if (_f.Queue != null && _f.QueueIndex >= 0 && _f.Queue.Count > 0)
                {
                    int n = _f.Queue.Count;
                    // 手动上一首/下一首在首尾会循环（见 Next/Prev），转盘邻封面与点击也要一致，
                    // 否则最后一首右侧、第一首左侧会“凭空少一个封面”。
                    if (_f.QueueIndex > 0) { leftIdx = _f.QueueIndex - 1; }
                    else if (n > 1) { leftIdx = n - 1; }
                    if (_f.QueueIndex + 1 < n) { rightIdx = _f.QueueIndex + 1; }
                    else if (n > 1) { rightIdx = 0; }
                    if (leftIdx >= 0) leftSong = _f.Queue[leftIdx];
                    if (rightIdx >= 0) rightSong = _f.Queue[rightIdx];
                }
                KickSideCover(leftSong, "L");
                KickSideCover(rightSong, "R");
                PrefetchCoversAround();   // 再往前预热 ±2 首封面，连续切歌不临时下载/解码

                float sidePar = _carDragX * 0.45f;
                DrawSide(g, leftSong, cx - gap + sidePar, cy, sideSize, -skew, true);
                DrawSide(g, rightSong, cx + gap + sidePar, cy, sideSize, skew, false);

                // 邻封面点击切歌（命中与绘制同源；AddHit 每帧随 Hits.Clear 重建）
                if (leftSong != null)
                {
                    int li = leftIdx;
                    _f.AddHit(_carLRect, delegate { _f.PlayQueueAt(li); }, "上一首");
                }
                if (rightSong != null)
                {
                    int ri = rightIdx;
                    _f.AddHit(_carRRect, delegate { _f.PlayQueueAt(ri); }, "下一首");
                }

                Bitmap cc = null;
                try { cc = GetCoverCache(cover, targetAngle, cw); }
                catch (Exception exCover)
                {
                    cc = null;
                    Log.Warn("[cover] 封面缓存失败，降级直绘：" + exCover.GetType().Name + " " + exCover.Message);
                }
                float originX = cx - cw / 2f + _carDragX;
                float originY = cy - cw / 2f;
                if (cc != null)
                {
                    float lw = cc.Width / _ui, lh = cc.Height / _ui;
                    float ox = cx - lw / 2f + _carDragX;
                    float oy = cy - lh / 2f;
                    if (fade >= 0.999f)
                        DrawBmp(g, cc, ox, oy);
                    else
                        DrawBmpAlpha(g, cc, ox, oy, fade);
                }
                else
                {
                    try
                    {
                        RectangleF fallbackDest = new RectangleF(cx - cw / 2f + _carDragX, cy - cw / 2f, cw, cw);
                        if (fade >= 0.999f) g.DrawImage(cover, fallbackDest);
                        else DrawImageAlpha(g, cover, fallbackDest, fade);
                    }
                    catch { }
                }

                // 转盘命中区（中心拖动 + 滚轮热区），用未拖动的静态几何，避免拖动时热区漂移。
                _carCRect = Rectangle.Round(new RectangleF(cx - cw / 2f, cy - cw / 2f, cw, cw));
                _carWheelRect = Rectangle.Round(new RectangleF(
                    cx - gap - sideSize * 0.75f, cy - cw / 2f - 14f * s,
                    (gap + sideSize * 0.75f) * 2f, cw + 28f * s));

                // 歌名 / 歌手：与封面左缘对齐，宽度略宽于封面
                Song now = _f.Now;
                string title = now != null ? now.Name : "还没有播放";
                string artist = now != null ? now.ArtistText : "选一首歌开始";
                float metaW = narrowStage ? r.Width * 0.84f : cw + 44f * s;
                float nameX = cx - cw / 2f;
                float nameY = cy + cw / 2f + 24f * s;
                Font nf = Pen2.Ui(23f * s, FontStyle.Bold);
                Font af = Pen2.Ui(13f * s, FontStyle.Regular);
                string tKey = title + "|" + Math.Round(metaW, 1) + "|" + Math.Round(s, 3);
                if (tKey != _titleKey)
                {
                    _titleKey = tKey;
                    _titleEll = Ellipsis(g, title, nf, metaW);
                }
                string aKey = artist + "|" + Math.Round(metaW, 1) + "|" + Math.Round(s, 3);
                if (aKey != _artistKey)
                {
                    _artistKey = aKey;
                    _artistEll = Ellipsis(g, artist, af, metaW);
                }
                if (narrowStage)
                {
                    // 窄/竖屏：歌名歌手在避让后的可用区内居中
                    var titleR = new RectangleF(layX + layW * 0.08f, nameY,
                        layW * 0.84f, 30f * s);
                    Pen2.TextC(g, _titleEll, nf, Color.FromArgb(238, 255, 255, 255), titleR);
                    var artR = new RectangleF(layX + layW * 0.08f, nameY + 30f * s,
                        layW * 0.84f, 20f * s);
                    Pen2.TextC(g, _artistEll, af, Color.FromArgb(140, 255, 255, 255), artR);
                }
                else
                {
                    DrawStr(g, _titleEll, nf, Color.FromArgb(238, 255, 255, 255),
                        nameX, nameY);
                    DrawStr(g, _artistEll, af, Color.FromArgb(140, 255, 255, 255),
                        nameX, nameY + 30f * s);
                }

                // 顶部状态
                Font lb = Pen2.Ui(11.5f * s, FontStyle.Bold);
                DrawStr(g, "NOW PLAYING", lb, A(200, _tint), r.X + 48f * s, r.Y + 24f * s);
                bool playing = _f.Engine != null &&
                    (_f.Engine.State == PlayState.Playing || _f.Engine.State == PlayState.Opening);
                string state = playing ? "播放中" : "已暂停";
                Font sf2 = Pen2.Ui(11.5f * s, FontStyle.Regular);
                float sw = TW(g, state, sf2);
                DrawStr(g, state, sf2, Color.FromArgb(120, 255, 255, 255),
                    r.Right - 48f * s - sw, r.Y + 24f * s);

                double tCover = swT.Elapsed.TotalMilliseconds;
                swT.Restart();

                // 歌词（右栏整体裁剪，防止超长句/异常测量画出屏幕或压到播放条）。
                // 顶部“文”按钮切换 LyricVisible；隐藏时不绘制，封面同时平滑居中。
                if (_f.LyricVisible)
                {
                    var lyricState = g.Save();
                    g.SetClip(new RectangleF(lx - 14f * s, r.Y, maxW + 28f * s, r.Height),
                        CombineMode.Replace);
                    DrawLyrics(g, lx, maxW, lyricCY, s);
                    g.Restore(lyricState);
                }

                double tLyric = swT.Elapsed.TotalMilliseconds;
                _dbgN++;
                _tBg += tBg;
                _tCover += tCover;
                _tLyric += tLyric;
                if (_dbgN >= 45)
                {
                    Log.Info("[3D] n=" + _dbgN
                        + " bg=" + (_tBg / _dbgN).ToString("0.0")
                        + " cover=" + (_tCover / _dbgN).ToString("0.0")
                        + " lyric=" + (_tLyric / _dbgN).ToString("0.0")
                        + " total=" + ((_tBg + _tCover + _tLyric) / _dbgN).ToString("0.0") + "ms");
                    _dbgN = 0;
                    _tBg = 0;
                    _tCover = 0;
                    _tLyric = 0;
                }
            }
        }

    }
}
