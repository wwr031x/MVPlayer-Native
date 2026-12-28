using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MVPlayerNative.Core;

namespace OfficialLiquidGlass
{
    /// <summary>
    /// 液态玻璃（Liquid Glass）：移植 Kyant0/AndroidLiquidGlass 的 Backdrop 渲染思路 ——
    /// 截取胶囊背后的真实画面 → 降采样模糊 → 按胶囊 SDF 在边缘做向内折射（R/B 通道错位产生色散）
    /// → 叠加边缘高光、内阴影与主题染色；按住胶囊时带 DampedDragAnimation 式弹性放大。
    /// 全部像素处理在托管数组里完成，按 0.5x 分辨率渲染后再插值上屏（边缘另有 1px 外描边保锐利）。
    /// </summary>
    internal sealed class LiquidGlass
    {
        private const float RenderRes = 0.5f;       // 玻璃图半分辨率渲染，再 2x 插值上屏
        private const int BlurDown = 4;             // 小图降采样倍数（越大越糊）
        private const float LensDepthDip = 22f;     // 折射带宽度（逻辑像素，对齐 AndroidLiquidGlass 的 24dp）
        private const float LensAmountDip = 19f;    // 边缘最大折射位移（逻辑像素）
        private const float Chroma = 0.16f;         // R/B 色散比例
        private const float PadDip = 30f;           // 向外多截的边，供模糊采样使用
        private const int AlphaOpaque = unchecked((int)0xFF000000);

        // 缓存（仅窗口尺寸/DPI 变化时重建）
        private int _keyDw, _keyDh, _keyRad, _keyPad;
        private int _pad, _pw, _ph, _sw, _sh, _gw, _gh, _spw, _sph, _padOut;
        private float _lensDepth, _lensAmount, _lastUiScale;
        private Bitmap _outBmp;
        private int[] _padPix, _smallPix, _blurTmp, _softPix, _outPix, _hrPix, _fullPix;
        private int[] _hx0, _hx1, _hwx, _vy0, _vy1, _vwy;
        private float[] _ox, _oy, _nx, _ny, _edge, _aa;

        private static int Clamp(int v, int lo, int hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        private static float Clamp01(float v)
        {
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }

        private void DisposeCache()
        {
            if (_outBmp != null) { _outBmp.Dispose(); _outBmp = null; }
            _padPix = _smallPix = _blurTmp = _softPix = _outPix = null;
            _hrPix = _fullPix = null;
            _hx0 = _hx1 = _hwx = _vy0 = _vy1 = _vwy = null;
            _ox = _oy = _nx = _ny = _edge = _aa = null;
        }

        private void EnsureCache(int dw, int dh, int radDev, int pad)
        {
            if (_keyDw == dw && _keyDh == dh && _keyRad == radDev && _keyPad == pad && _outBmp != null)
                return;

            DisposeCache();
            _keyDw = dw; _keyDh = dh; _keyRad = radDev; _keyPad = pad;
            _pad = pad;
            _pw = dw + pad * 2;
            _ph = dh + pad * 2;
            _sw = Math.Max(4, (_pw + BlurDown - 1) / BlurDown);
            _sh = Math.Max(2, (_ph + BlurDown - 1) / BlurDown);
            _gw = Math.Max(8, (int)Math.Ceiling(dw * RenderRes));
            _gh = Math.Max(4, (int)Math.Ceiling(dh * RenderRes));
            _spw = Math.Max(8, (int)Math.Ceiling(_pw * RenderRes));
            _sph = Math.Max(4, (int)Math.Ceiling(_ph * RenderRes));
            _padOut = (int)Math.Round(pad * RenderRes);

            _outBmp = new Bitmap(dw, dh, PixelFormat.Format32bppPArgb);
            _padPix = new int[_pw * _ph];
            _smallPix = new int[_sw * _sh];
            _blurTmp = new int[_sw * _sh];
            _softPix = new int[_spw * _sph];
            _outPix = new int[_gw * _gh];
            _hrPix = new int[dw * _gh];
            _fullPix = new int[dw * dh];

            // 预计算半分辨率玻璃图 → 设备分辨率的两级线性插值权重（固定整数，逐帧不再做浮点）。
            _hx0 = new int[dw]; _hx1 = new int[dw]; _hwx = new int[dw];
            float hStep = _gw / (float)dw;
            for (int x = 0; x < dw; x++)
            {
                float fx = (x + 0.5f) * hStep - 0.5f;
                if (fx < 0f) fx = 0f; else if (fx > _gw - 1.001f) fx = _gw - 1.001f;
                int i0 = (int)fx;
                _hx0[x] = i0;
                _hx1[x] = Math.Min(i0 + 1, _gw - 1);
                _hwx[x] = (int)((fx - i0) * 256f);
            }
            _vy0 = new int[dh]; _vy1 = new int[dh]; _vwy = new int[dh];
            float vStep = _gh / (float)dh;
            for (int y = 0; y < dh; y++)
            {
                float fy = (y + 0.5f) * vStep - 0.5f;
                if (fy < 0f) fy = 0f; else if (fy > _gh - 1.001f) fy = _gh - 1.001f;
                int i0 = (int)fy;
                _vy0[y] = i0;
                _vy1[y] = Math.Min(i0 + 1, _gh - 1);
                _vwy[y] = (int)((fy - i0) * 256f);
            }

            int n = _gw * _gh;
            _ox = new float[n]; _oy = new float[n];
            _nx = new float[n]; _ny = new float[n];
            _edge = new float[n]; _aa = new float[n];

            float hw = _gw * 0.5f, hh = _gh * 0.5f;
            float r = Math.Min(radDev * RenderRes, Math.Min(hw, hh));
            float lensDepth = Math.Max(2f, _lensDepth);
            float lensAmount = Math.Max(1f, _lensAmount);

            int idx = 0;
            for (int y = 0; y < _gh; y++)
            {
                float ly = y + 0.5f - hh;
                for (int x = 0; x < _gw; x++, idx++)
                {
                    float lx = x + 0.5f - hw;
                    float qx = Math.Abs(lx) - (hw - r);
                    float qy = Math.Abs(ly) - (hh - r);
                    float ax = qx > 0f ? qx : 0f;
                    float ay = qy > 0f ? qy : 0f;
                    float d = (float)Math.Sqrt(ax * ax + ay * ay) + Math.Min(Math.Max(qx, qy), 0f) - r;
                    _aa[idx] = Clamp01(0.5f - d);

                    float k = Clamp01(1f - (-d) / lensDepth);
                    k = k * k * (3f - 2f * k);
                    float mag = lensAmount * k * k;

                    float gx, gy;
                    if (qx > 0f && qy > 0f)
                    {
                        float len = (float)Math.Sqrt(qx * qx + qy * qy);
                        if (len < 0.0001f) len = 1f;
                        gx = (lx >= 0f ? qx : -qx) / len;
                        gy = (ly >= 0f ? qy : -qy) / len;
                    }
                    else if (qx > qy)
                    {
                        gx = lx >= 0f ? 1f : -1f;
                        gy = 0f;
                    }
                    else
                    {
                        gx = 0f;
                        gy = ly >= 0f ? 1f : -1f;
                    }

                    _nx[idx] = gx; _ny[idx] = gy; _edge[idx] = k;
                    // 向内法线采样：边界处看到更靠中心的内容，形成厚玻璃的边缘压缩/折射。
                    _ox[idx] = -gx * mag;
                    _oy[idx] = -gy * mag;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Bilinear(int[] src, int w, int h, float fx, float fy)
        {
            if (fx < 0f) fx = 0f; else if (fx > w - 1.001f) fx = w - 1.001f;
            if (fy < 0f) fy = 0f; else if (fy > h - 1.001f) fy = h - 1.001f;
            int x0 = (int)fx, y0 = (int)fy;
            float tx = fx - x0, ty = fy - y0;
            int i00 = y0 * w + x0;
            int c00 = src[i00], c10 = src[i00 + 1];
            int c01 = src[i00 + w], c11 = src[i00 + w + 1];
            int w00 = (int)((1f - tx) * (1f - ty) * 256f);
            int w10 = (int)(tx * (1f - ty) * 256f);
            int w01 = (int)((1f - tx) * ty * 256f);
            int w11 = 256 - w00 - w10 - w01;
            int r = (((c00 >> 16 & 255) * w00 + (c10 >> 16 & 255) * w10
                    + (c01 >> 16 & 255) * w01 + (c11 >> 16 & 255) * w11) >> 8);
            int g = (((c00 >> 8 & 255) * w00 + (c10 >> 8 & 255) * w10
                    + (c01 >> 8 & 255) * w01 + (c11 >> 8 & 255) * w11) >> 8);
            int b = (((c00 & 255) * w00 + (c10 & 255) * w10
                    + (c01 & 255) * w01 + (c11 & 255) * w11) >> 8);
            return AlphaOpaque | (r << 16) | (g << 8) | b;
        }

        /// <summary>对降采样小图做两遍 1-2-1 盒式模糊（相当于约 5 逻辑像素的柔化）。</summary>
        private void BlurSmall(int w, int h)
        {
            int[] a = _smallPix, b = _blurTmp;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int l = a[row + (x > 0 ? x - 1 : 0)];
                    int c = a[row + x];
                    int r = a[row + (x + 1 < w ? x + 1 : w - 1)];
                    b[row + x] = AlphaOpaque
                        | ((((l >> 16 & 255) + 2 * (c >> 16 & 255) + (r >> 16 & 255)) >> 2) << 16)
                        | ((((l >> 8 & 255) + 2 * (c >> 8 & 255) + (r >> 8 & 255)) >> 2) << 8)
                        | (((l & 255) + 2 * (c & 255) + (r & 255)) >> 2);
                }
            }
            for (int y = 0; y < h; y++)
            {
                int up = y > 0 ? y - 1 : 0;
                int dn = y + 1 < h ? y + 1 : h - 1;
                for (int x = 0; x < w; x++)
                {
                    int u = b[up * w + x];
                    int c = b[y * w + x];
                    int d = b[dn * w + x];
                    a[y * w + x] = AlphaOpaque
                        | ((((u >> 16 & 255) + 2 * (c >> 16 & 255) + (d >> 16 & 255)) >> 2) << 16)
                        | ((((u >> 8 & 255) + 2 * (c >> 8 & 255) + (d >> 8 & 255)) >> 2) << 8)
                        | (((u & 255) + 2 * (c & 255) + (d & 255)) >> 2);
                }
            }
        }

        /// <summary>
        /// 在 g 上绘制液态玻璃胶囊底（不含外描边/文字）。
        /// frame 必须已包含胶囊背后的完整画面；g 是带 _uiScale 缩放变换的帧缓冲 Graphics。
        /// </summary>
        public void Render(Graphics g, Bitmap frame, Rectangle bar, int radius,
            float uiScale, Color tint, float press, float tintMix, float opacity = 1f)
        {
            if (g == null || frame == null || bar.Width < 16 || bar.Height < 16) return;
            if (uiScale <= 0.05f) uiScale = 1f;

            int dx = (int)Math.Round(bar.X * uiScale);
            int dy = (int)Math.Round(bar.Y * uiScale);
            int dw = Math.Max(8, (int)Math.Round(bar.Right * uiScale) - dx);
            int dh = Math.Max(8, (int)Math.Round(bar.Bottom * uiScale) - dy);
            int radDev = Clamp((int)Math.Round(radius * uiScale), 2, Math.Min(dw, dh) / 2);
            int pad = Clamp((int)Math.Ceiling(PadDip * uiScale) + 2, 6, 96);

            if (_keyDw != dw || _keyDh != dh || _keyRad != radDev || _keyPad != pad
                || Math.Abs(_lastUiScale - uiScale) > 0.002f)
            {
                _lastUiScale = uiScale;
                _lensDepth = LensDepthDip * uiScale * RenderRes;
                _lensAmount = LensAmountDip * uiScale * RenderRes;
                _keyDw = 0;   // 强制重建（DPI 变化时几何映射也要重算）
                EnsureCache(dw, dh, radDev, pad);
            }

            int pw = _pw, ph = _ph, sw = _sw, sh = _sh, p = _pad;
            int fw = frame.Width, fh = frame.Height;
            int bgColor = AlphaOpaque | (Theme.Bg.R << 16) | (Theme.Bg.G << 8) | Theme.Bg.B;

            // 1) 把胶囊 + padding 的背后画面拷贝到托管数组（只拷这一块，避免大图 GDI+ 绘制）。
            BitmapData bdF = frame.LockBits(new Rectangle(0, 0, fw, fh),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int srcOriginX = dx - p, srcOriginY = dy - p;
                int x0 = Math.Max(0, srcOriginX), x1 = Math.Min(fw, srcOriginX + pw);
                int copyCount = Math.Max(0, x1 - x0);
                int dstOffX = x0 - srcOriginX;
                for (int py = 0; py < ph; py++)
                {
                    int fy = srcOriginY + py;
                    int rowOff = py * pw;
                    if (fy < 0 || fy >= fh || copyCount <= 0)
                    {
                        for (int k = 0; k < pw; k++) _padPix[rowOff + k] = bgColor;
                        continue;
                    }
                    IntPtr srcRow = new IntPtr(bdF.Scan0.ToInt64() + (long)fy * bdF.Stride);
                    if (dstOffX == 0 && copyCount == pw)
                    {
                        Marshal.Copy(srcRow, _padPix, rowOff, pw);
                    }
                    else
                    {
                        for (int k = 0; k < dstOffX; k++) _padPix[rowOff + k] = bgColor;
                        Marshal.Copy(new IntPtr(srcRow.ToInt64() + (long)x0 * 4), _padPix, rowOff + dstOffX, copyCount);
                        for (int k = dstOffX + copyCount; k < pw; k++) _padPix[rowOff + k] = bgColor;
                    }
                }
            }
            finally { frame.UnlockBits(bdF); }

            // 2) 降采样（只取块中心，后面有模糊不必双线性）→ 1-2-1 分离模糊 → 双线性放大到半分辨率。
            float sxStep = pw / (float)sw, syStep = ph / (float)sh;
            for (int y = 0; y < sh; y++)
            {
                int fy = Clamp((int)((y + 0.5f) * syStep), 0, ph - 1);
                int rowOff = y * sw;
                int srcRow = fy * pw;
                for (int x = 0; x < sw; x++)
                {
                    int fx = Clamp((int)((x + 0.5f) * sxStep), 0, pw - 1);
                    _smallPix[rowOff + x] = _padPix[srcRow + fx];
                }
            }
            BlurSmall(sw, sh);

            int spw = _spw, sph = _sph;
            float uxStep = sw / (float)spw, uyStep = sh / (float)sph;
            for (int y = 0; y < sph; y++)
            {
                float fy = (y + 0.5f) * uyStep - 0.5f;
                int rowOff = y * spw;
                for (int x = 0; x < spw; x++)
                {
                    float fx = (x + 0.5f) * uxStep - 0.5f;
                    _softPix[rowOff + x] = Bilinear(_smallPix, sw, sh, fx, fy);
                }
            }
            // 3) 逐像素：SDF 掩码 + 三通道错位采样 + 染色 + 高光/阴影。
            int tr = tint.R, tg = tint.G, tb = tint.B;
            int mix = Clamp((int)(tintMix * 256f), 0, 255);
            int inv = 256 - mix;
            float edgeGain = 0.40f + 0.30f * Clamp01(press);
            float shadeGain = 0.30f;
            float invR = 1f + Chroma, invB = 1f - Chroma;
            int maxX = spw - 1, maxY = sph - 1;
            int padOut = _padOut;
            int outp = 0;
            for (int y = 0; y < _gh; y++)
            {
                float baseY = padOut + y + 0.5f;
                for (int x = 0; x < _gw; x++, outp++)
                {
                    int a = (int)(_aa[outp] * 255f + 0.5f);
                    if (opacity < 0.997f) a = (int)(a * opacity + 0.5f);
                    if (a <= 0)
                    {
                        _outPix[outp] = 0;
                        continue;
                    }

                    float bx = padOut + x + 0.5f;
                    float ox = _ox[outp], oy = _oy[outp];

                    int gx0 = Clamp((int)(bx + ox), 0, maxX);
                    int gy0 = Clamp((int)(baseY + oy), 0, maxY);
                    int cG = _softPix[gy0 * spw + gx0];

                    int rx0 = Clamp((int)(bx + ox * invR), 0, maxX);
                    int ry0 = Clamp((int)(baseY + oy * invR), 0, maxY);
                    int cR = _softPix[ry0 * spw + rx0];

                    int bx0 = Clamp((int)(bx + ox * invB), 0, maxX);
                    int by0 = Clamp((int)(baseY + oy * invB), 0, maxY);
                    int cB = _softPix[by0 * spw + bx0];

                    int r = (cR >> 16) & 255;
                    int g0 = (cG >> 8) & 255;
                    int b = cB & 255;

                    // 饱和度 1.18（vibrance）：让玻璃背后的封面色彩更鲜活
                    int lum = (r * 77 + g0 * 150 + b * 29) >> 8;
                    r = Clamp(lum + (r - lum) * 118 / 100, 0, 255);
                    g0 = Clamp(lum + (g0 - lum) * 118 / 100, 0, 255);
                    b = Clamp(lum + (b - lum) * 118 / 100, 0, 255);

                    // 主题染色：保留背景透出，同时保证歌词/曲名的对比度
                    r = (r * inv + tr * mix) >> 8;
                    g0 = (g0 * inv + tg * mix) >> 8;
                    b = (b * inv + tb * mix) >> 8;

                    float e = _edge[outp];
                    if (e > 0.01f)
                    {
                        float ndl = _nx[outp] * -0.34f + _ny[outp] * -0.94f;
                        if (ndl > 0f)
                        {
                            // 高光集中在最外沿（三次方），避免整条边带泛白像塑料管
                            float e3 = e * e * e;
                            int add = (int)(ndl * e3 * edgeGain * 255f);
                            r += add; g0 += add; b += add;
                        }
                        else
                        {
                            float shadeK = (-ndl) * e * e * shadeGain;
                            float kk = 1f - shadeK;
                            r = (int)(r * kk); g0 = (int)(g0 * kk); b = (int)(b * kk);
                        }
                    }

                    r = Clamp(r, 0, 255); g0 = Clamp(g0, 0, 255); b = Clamp(b, 0, 255);
                    int pr = r * a / 255;
                    int pgc = g0 * a / 255;
                    int pb = b * a / 255;
                    _outPix[outp] = (a << 24) | (pr << 16) | (pgc << 8) | pb;
                }
            }
            // 3.5) 半分辨率 → 设备分辨率：先横向、再纵向做可分离线性插值（预计算整数权重）。
            int gw = _gw, gh = _gh;
            for (int y = 0; y < gh; y++)
            {
                int srcRow = y * gw;
                int dstRow = y * dw;
                for (int x = 0; x < dw; x++)
                {
                    int c0 = _outPix[srcRow + _hx0[x]];
                    int c1 = _outPix[srcRow + _hx1[x]];
                    int wb = _hwx[x];
                    int wa = 256 - wb;
                    _hrPix[dstRow + x] =
                        (((((c0 >> 24 & 255) * wa + (c1 >> 24 & 255) * wb) >> 8) & 255) << 24)
                        | (((((c0 >> 16 & 255) * wa + (c1 >> 16 & 255) * wb) >> 8) & 255) << 16)
                        | (((((c0 >> 8 & 255) * wa + (c1 >> 8 & 255) * wb) >> 8) & 255) << 8)
                        | ((((c0 & 255) * wa + (c1 & 255) * wb) >> 8) & 255);
                }
            }
            for (int y = 0; y < dh; y++)
            {
                int r0 = _vy0[y] * dw;
                int r1 = _vy1[y] * dw;
                int dstRow = y * dw;
                int wb = _vwy[y];
                int wa = 256 - wb;
                for (int x = 0; x < dw; x++)
                {
                    int c0 = _hrPix[r0 + x];
                    int c1 = _hrPix[r1 + x];
                    _fullPix[dstRow + x] =
                        (((((c0 >> 24 & 255) * wa + (c1 >> 24 & 255) * wb) >> 8) & 255) << 24)
                        | (((((c0 >> 16 & 255) * wa + (c1 >> 16 & 255) * wb) >> 8) & 255) << 16)
                        | (((((c0 >> 8 & 255) * wa + (c1 >> 8 & 255) * wb) >> 8) & 255) << 8)
                        | ((((c0 & 255) * wa + (c1 & 255) * wb) >> 8) & 255);
                }
            }
            BitmapData bdO = _outBmp.LockBits(new Rectangle(0, 0, dw, dh),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = 0; y < dh; y++)
                    Marshal.Copy(_fullPix, y * dw, new IntPtr(bdO.Scan0.ToInt64() + (long)y * bdO.Stride), dw);
            }
            finally { _outBmp.UnlockBits(bdO); }

            // 4) 上屏：静止态 1:1 贴图（最快）；按压弹簧只在缩放时走带插值的整图缩放。
            GraphicsState st = g.Save();
            try
            {
                g.ResetTransform();
                float scale = 1f + 0.012f * press;
                if (scale < 0.985f) scale = 0.985f;
                if (scale > 1.028f) scale = 1.028f;
                if (Math.Abs(scale - 1f) <= 0.0004f)
                {
                    g.DrawImageUnscaled(_outBmp, dx, dy);
                }
                else
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    float cx = dx + dw * 0.5f, cy = dy + dh * 0.5f;
                    g.TranslateTransform(cx, cy);
                    g.ScaleTransform(scale, scale);
                    g.TranslateTransform(-cx, -cy);
                    g.DrawImage(_outBmp, new Rectangle(dx, dy, dw, dh), new Rectangle(0, 0, dw, dh), GraphicsUnit.Pixel);
                }
            }
            finally
            {
                g.Restore(st);
            }
        }
    }
}