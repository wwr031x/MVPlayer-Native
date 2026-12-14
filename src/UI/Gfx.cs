using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MVPlayerNative.UI
{
    /// <summary>
    /// GDI+ 缺的几样东西：加法混合的辉光后处理（bloom）、可缓存的柔光粒子精灵、
    /// 以及快很多的手写盒式模糊。全部走 LockBits，不依赖任何第三方库。
    /// </summary>
    internal static class Gfx
    {
        // ================= 柔光粒子精灵 =================

        // 粒子颜色按每通道 2 位量化成 4x4x4=64 桶，尺寸 3 档，共 192 张 16x16 小图（约 200KB）
        private static readonly Bitmap[] _sprites = new Bitmap[64 * 3];
        private static readonly int[] _spriteSize = new int[64 * 3];

        public static readonly int[] SpriteSizes = new int[] { 12, 20, 30 };

        private static int Bucket(Color c)
        {
            return ((c.R >> 6) & 3) | (((c.G >> 6) & 3) << 2) | (((c.B >> 6) & 3) << 4);
        }

        /// <summary>取一张柔光圆点精灵（中心亮、边缘透明）。颜色会被量化到最近的桶。</summary>
        public static Bitmap Sprite(Color c, int sizeIdx)
        {
            if (sizeIdx < 0) sizeIdx = 0;
            if (sizeIdx > 2) sizeIdx = 2;
            int b = Bucket(c);
            int key = b * 3 + sizeIdx;
            var bmp = _sprites[key];
            if (bmp != null) return bmp;

            int s = SpriteSizes[sizeIdx];
            bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
            int r = ((b & 3) << 6) | 32;
            int g = (((b >> 2) & 3) << 6) | 32;
            int bl = (((b >> 4) & 3) << 6) | 32;
            using (var gg = Graphics.FromImage(bmp))
            {
                gg.SmoothingMode = SmoothingMode.AntiAlias;
                gg.Clear(Color.Transparent);
                // 径向渐变：中心 alpha 拉满，60% 处半衰，边缘归零 —— 叠起来就是柔和的光斑
                float rad = s / 2f;
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(0, 0, s - 0.5f, s - 0.5f);
                    using (var pgb = new PathGradientBrush(path))
                    {
                        pgb.CenterPoint = new PointF(rad, rad);
                        pgb.CenterColor = Color.FromArgb(235, r, g, bl);
                        pgb.SurroundColors = new Color[] { Color.FromArgb(0, r, g, bl) };
                        pgb.FocusScales = new PointF(0.22f, 0.22f);
                        gg.FillEllipse(pgb, 0, 0, s - 0.5f, s - 0.5f);
                    }
                    // 内芯再叠一层更实的中心，让亮点有"核"（用同色提亮，别用纯白，否则整团发灰）
                    using (var pgb2 = new PathGradientBrush(path))
                    {
                        pgb2.CenterPoint = new PointF(rad, rad);
                        pgb2.CenterColor = Color.FromArgb(210,
                            Math.Min(255, r + 72), Math.Min(255, g + 72), Math.Min(255, bl + 72));
                        pgb2.SurroundColors = new Color[] { Color.FromArgb(0, r, g, bl) };
                        pgb2.FocusScales = new PointF(0.34f, 0.34f);
                        gg.FillEllipse(pgb2, s * 0.26f, s * 0.26f, s * 0.48f, s * 0.48f);
                    }
                }
            }
            _sprites[key] = bmp;
            _spriteSize[key] = s;
            return bmp;
        }

        /// <summary>画一个柔光点（中心在 cx,cy），alpha 作为整体强度。</summary>
        public static void Dot(Graphics g, Color c, float cx, float cy, float scale, int alpha)
        {
            if (alpha <= 1 || scale <= 0.01f) return;
            int si = scale < 0.72f ? 0 : (scale < 1.5f ? 1 : 2);
            var sp = Sprite(c, si);
            float s = SpriteSizes[si] * scale;
            if (alpha >= 254)
            {
                g.DrawImage(sp, cx - s / 2f, cy - s / 2f, s, s);
                return;
            }
            // alpha 通过 ColorMatrix 调，不做逐点染色（那样会毁掉缓存的精灵）
            var ia = TintMatrix(alpha);
            var dst = new Rectangle((int)(cx - s / 2f), (int)(cy - s / 2f), (int)s, (int)s);
            g.DrawImage(sp, dst, 0, 0, sp.Width, sp.Height, GraphicsUnit.Pixel, ia);
        }

        private static readonly Dictionary<int, ImageAttributes> _attr = new Dictionary<int, ImageAttributes>();

        private static ImageAttributes TintMatrix(int alpha)
        {
            int q = alpha / 8 * 8;
            if (q < 8) q = 8;
            if (q > 255) q = 255;
            ImageAttributes ia;
            if (_attr.TryGetValue(q, out ia)) return ia;
            ia = new ImageAttributes();
            var cm = new ColorMatrix();
            cm.Matrix00 = 1f; cm.Matrix11 = 1f; cm.Matrix22 = 1f;
            cm.Matrix33 = q / 255f;
            cm.Matrix44 = 1f;
            ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
            _attr[q] = ia;
            return ia;
        }

        // ================= 辉光后处理 =================

        private static readonly Dictionary<long, Bitmap> _blurBuf = new Dictionary<long, Bitmap>();

        /// <summary>
        /// 把画面里亮的部分抽出来模糊后加回去，模拟 GPU 上的 bloom。
        /// 整个流程：1/4 降采样 → 抽亮部 → 两次盒式模糊 → 加法叠回原图。
        /// </summary>
        public static void Bloom(Bitmap canvas, Rectangle area, float strength, int threshold)
        {
            if (strength <= 0.01f) return;
            int w = Math.Max(4, area.Width / 4);
            int h = Math.Max(4, area.Height / 4);
            long key = ((long)w << 20) | (long)h;
            Bitmap small;
            if (!_blurBuf.TryGetValue(key, out small) || small == null)
            {
                if (_blurBuf.Count > 6) { foreach (var b in _blurBuf.Values) if (b != null) b.Dispose(); _blurBuf.Clear(); }
                small = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                _blurBuf[key] = small;
            }

            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(canvas, new Rectangle(0, 0, w, h), area, GraphicsUnit.Pixel);
            }
            Extract(small, threshold);
            BoxBlur(small, 2);
            BoxBlur(small, 2);
            AddUpscaled(canvas, small, area, strength);
        }

        /// <summary>把亮度低于阈值的像素压暗，只留下"发光"的部分。</summary>
        private static void Extract(Bitmap b, int threshold)
        {
            Rectangle rc = new Rectangle(0, 0, b.Width, b.Height);
            BitmapData d = b.LockBits(rc, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            int n = Math.Abs(d.Stride) * b.Height;
            byte[] buf = new byte[n];
            System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, n);
            int stride = Math.Abs(d.Stride);
            for (int y = 0; y < b.Height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < b.Width; x++)
                {
                    int i = row + x * 4;
                    int lum = (buf[i + 2] * 30 + buf[i + 1] * 59 + buf[i] * 11) / 100;
                    if (lum <= threshold) { buf[i] = 0; buf[i + 1] = 0; buf[i + 2] = 0; }
                    else
                    {
                        int k = (lum - threshold) * 255 / Math.Max(1, 255 - threshold);
                        buf[i + 2] = (byte)(buf[i + 2] * k / 255);
                        buf[i + 1] = (byte)(buf[i + 1] * k / 255);
                        buf[i] = (byte)(buf[i] * k / 255);
                    }
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, d.Scan0, n);
            b.UnlockBits(d);
        }

        /// <summary>手写盒式模糊（可重复调用来逼近高斯）。</summary>
        public static void BoxBlur(Bitmap b, int radius)
        {
            if (radius < 1) return;
            int w = b.Width, h = b.Height;
            Rectangle rc = new Rectangle(0, 0, w, h);
            BitmapData d = b.LockBits(rc, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            int stride = Math.Abs(d.Stride);
            byte[] buf = new byte[stride * h];
            System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
            byte[] tmp = new byte[buf.Length];
            int div = radius * 2 + 1;

            // 横向
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int ch = 0; ch < 4; ch++)
                {
                    int sum = 0;
                    for (int k = -radius; k <= radius; k++)
                    {
                        int xx = k < 0 ? 0 : (k >= w ? w - 1 : k);
                        sum += buf[row + xx * 4 + ch];
                    }
                    for (int x = 0; x < w; x++)
                    {
                        tmp[row + x * 4 + ch] = (byte)(sum / div);
                        int add = x + radius + 1; if (add >= w) add = w - 1;
                        int sub = x - radius; if (sub < 0) sub = 0;
                        sum += buf[row + add * 4 + ch] - buf[row + sub * 4 + ch];
                    }
                }
            }
            // 纵向
            for (int x = 0; x < w; x++)
            {
                int col = x * 4;
                for (int ch = 0; ch < 4; ch++)
                {
                    int sum = 0;
                    for (int k = -radius; k <= radius; k++)
                    {
                        int yy = k < 0 ? 0 : (k >= h ? h - 1 : k);
                        sum += tmp[yy * stride + col + ch];
                    }
                    for (int y = 0; y < h; y++)
                    {
                        buf[y * stride + col + ch] = (byte)(sum / div);
                        int add = y + radius + 1; if (add >= h) add = h - 1;
                        int sub = y - radius; if (sub < 0) sub = 0;
                        sum += tmp[add * stride + col + ch] - tmp[sub * stride + col + ch];
                    }
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, d.Scan0, buf.Length);
            b.UnlockBits(d);
        }

        /// <summary>把小图双线性放大后按 strength 加法混合回大图。</summary>
        private static void AddUpscaled(Bitmap canvas, Bitmap small, Rectangle area, float strength)
        {
            int sw = small.Width, sh = small.Height;
            // 先把小图取成数组，避免每像素都碰 LockBits
            Rectangle sRc = new Rectangle(0, 0, sw, sh);
            BitmapData sD = small.LockBits(sRc, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int sStride = Math.Abs(sD.Stride);
            byte[] sBuf = new byte[sStride * sh];
            System.Runtime.InteropServices.Marshal.Copy(sD.Scan0, sBuf, 0, sBuf.Length);
            small.UnlockBits(sD);

            int x0 = area.X, y0 = area.Y, aw = area.Width, ah = area.Height;
            if (x0 < 0) { aw += x0; x0 = 0; }
            if (y0 < 0) { ah += y0; y0 = 0; }
            if (x0 + aw > canvas.Width) aw = canvas.Width - x0;
            if (y0 + ah > canvas.Height) ah = canvas.Height - y0;
            if (aw <= 0 || ah <= 0) return;

            var rc = new Rectangle(x0, y0, aw, ah);
            BitmapData d = canvas.LockBits(rc, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            int stride = Math.Abs(d.Stride);
            byte[] buf = new byte[stride * ah];
            System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);

            float sx = (float)sw / area.Width;
            float sy = (float)sh / area.Height;
            int sf = (int)(strength * 256);

            for (int y = 0; y < ah; y++)
            {
                float fy = (y + (y0 - area.Y)) * sy;
                int iy = (int)fy; if (iy >= sh - 1) iy = sh - 2;
                float ty = fy - iy;
                int r0 = iy * sStride, r1 = (iy + 1) * sStride;
                int row = y * stride;
                for (int x = 0; x < aw; x++)
                {
                    float fx = (x + (x0 - area.X)) * sx;
                    int ix = (int)fx; if (ix >= sw - 1) ix = sw - 2;
                    float tx = fx - ix;
                    int a0 = ix * 4, a1 = (ix + 1) * 4;
                    // 双线性取 blue/green/red
                    for (int ch = 0; ch < 3; ch++)
                    {
                        int v = (int)(
                            (sBuf[r0 + a0 + ch] * (1 - tx) + sBuf[r0 + a1 + ch] * tx) * (1 - ty) +
                            (sBuf[r1 + a0 + ch] * (1 - tx) + sBuf[r1 + a1 + ch] * tx) * ty);
                        if (v == 0) continue;
                        int i = row + x * 4 + ch;
                        int nv = buf[i] + (v * sf >> 8);
                        buf[i] = (byte)(nv > 255 ? 255 : nv);
                    }
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, d.Scan0, buf.Length);
            canvas.UnlockBits(d);
        }

        /// <summary>整幅画面按比例压暗（用来做运动残影）。</summary>
        public static void Darken(Bitmap b, Rectangle area, int keep)
        {
            if (keep >= 255) return;
            if (keep < 0) keep = 0;
            Rectangle rc = new Rectangle(0, 0, b.Width, b.Height);
            BitmapData d = b.LockBits(rc, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            int stride = Math.Abs(d.Stride);
            byte[] buf = new byte[stride * b.Height];
            System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
            for (int y = 0; y < b.Height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < b.Width; x++)
                {
                    int i = row + x * 4;
                    buf[i] = (byte)(buf[i] * keep >> 8);
                    buf[i + 1] = (byte)(buf[i + 1] * keep >> 8);
                    buf[i + 2] = (byte)(buf[i + 2] * keep >> 8);
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, d.Scan0, buf.Length);
            b.UnlockBits(d);
        }

        // ================= 小工具 =================

        /// <summary>简单确定性噪声（画面抖动、粒子漂移用）。</summary>
        public static float Noise(int seed)
        {
            int n = seed * 1103515245 + 12345;
            n ^= n >> 13;
            n *= 1274126177;
            n ^= n >> 16;
            return ((n & 0xFFFF) / 65535f) * 2f - 1f;
        }

        /// <summary>简单确定性噪声（画面抖动、粒子漂移用）。返回值 0..1。</summary>
        public static float Noise01(int seed)
        {
            return (Noise(seed) + 1f) * 0.5f;
        }

        /// <summary>浮点种子的噪声重载，方便用 i*7.31f 这种写法。</summary>
        public static float Noise(float seed)
        {
            return Noise(unchecked((int)(seed * 9176f) + 17));
        }

        public static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * t;
        }
    }
}
