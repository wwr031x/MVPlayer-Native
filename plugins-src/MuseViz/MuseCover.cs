using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.MuseViz
{
    public sealed partial class MuseVizPlugin
    {
        // Mineradio 封面模式：XY 平面 88×88 粒子丝绸 + Z 轴五分量起伏 + 鼓点涟漪 + 双层伪 bloom。
        private const int CoverGrid = 88;
        private const int CoverTex = 256;
        private const int CoverRippleMax = 12;
        private const float CoverPlane = 4.8f;
        private const float CoverFovScale = 2.1445069f; // 1 / tan(25°)
        private const float CoverDepth = 0.22f;
        private const float CoverK = 1.15f;
        private const int CoverRippleLutN = 96;
        private const float CoverRippleMaxD = 5.5f;
        private const int CoverNoiseLutN = 24;

        private struct CoverPoint
        {
            public float GX, GY;
            public float PX, PY;
            public float Rand;
            public float R, G, B;
            public float Lum;
            public float Depth;
        }

        private struct CoverDraw
        {
            public float X, Y;
            public float Base;
            public float Rand;
            public float R, G, B;
            public float Lum;
        }

        private struct CoverRipple
        {
            public float X, Y, Age, Str;
        }

        private CoverPoint[] _coverPoints;
        private int _coverPointCount;
        private Image _coverTexSrc;
        private bool _coverTexReady;
        private float _coverBloomAmt = 0.8f;
        private Color _coverPalPrimary = Color.FromArgb(79, 107, 216);
        private Color _coverPalSecondary = Color.FromArgb(123, 92, 214);

        private readonly CoverRipple[] _coverRipples = new CoverRipple[CoverRippleMax];
        private float _coverPrevBass;
        private float _coverRippleCd;
        private uint _coverRandState = 0x9E3779B9u;
        private float _coverPunch;
        private float _coverYaw;
        private float _coverPitch = 0.16f;
        private float _coverZoom = 1f;
        private float _coverYawTarget;
        private float _coverPitchTarget = 0.16f;
        private float _coverZoomTarget = 1f;
        private float _coverYawVel;
        private float _coverPitchVel;
        private int _coverLastMoveTick;
        private bool _coverDragging;
        private int _coverDragX, _coverDragY;
        private float _coverLastDx, _coverLastDy;
        private object _coverSongRef;

        private Bitmap _coverCanvas;
        private int[] _coverPixels;
        private int _coverW, _coverH;
        private int[] _coverBloomPixels;
        private int _coverBloomW, _coverBloomH;
        private int[] _coverBgBasePx;
        private int[] _coverBgGlowPx;
        private int _coverBgKey = -1;
        private int _coverBgW, _coverBgH;
        private CoverDraw[] _coverDraw;
        private readonly float[] _coverRippleLut = new float[CoverRippleMax * CoverRippleLutN];
        private readonly int[] _coverRippleActiveIdx = new int[CoverRippleMax];
        private int _coverRippleActiveCount;
        private readonly float[] _coverMidNoiseLut = new float[CoverNoiseLutN * CoverNoiseLutN];
        private readonly float[] _coverBassNoiseLut = new float[CoverNoiseLutN * CoverNoiseLutN];

        private static readonly byte[] CoverAlphaLut = BuildCoverAlphaLut();
        private static readonly byte[] CoverRimLut = BuildCoverRimLut();

        private static byte[] BuildCoverAlphaLut()
        {
            byte[] lut = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                double r2 = i / 255.0;
                double a = Math.Pow(Math.Max(0.0, 1.0 - r2), 2.4) * 255.0 + 0.5;
                lut[i] = (byte)(a < 0 ? 0 : (a > 255 ? 255 : (int)a));
            }
            return lut;
        }

        private static byte[] BuildCoverRimLut()
        {
            byte[] lut = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                double r = Math.Sqrt(i / 255.0);
                double t = (r - 0.44) / 0.50;
                if (t < 0.0) t = 0.0;
                if (t > 1.0) t = 1.0;
                double s = t * t * (3.0 - 2.0 * t);
                lut[i] = (byte)(s * 255.0 + 0.5);
            }
            return lut;
        }

        private void ResetMineradioCover()
        {
            if (_coverCanvas != null) { try { _coverCanvas.Dispose(); } catch { } _coverCanvas = null; }
            _coverPixels = null;
            _coverW = 0;
            _coverH = 0;
            _coverBloomPixels = null;
            _coverBloomW = 0;
            _coverBloomH = 0;
            _coverBgBasePx = null;
            _coverBgGlowPx = null;
            _coverBgKey = -1;
            _coverBgW = 0;
            _coverBgH = 0;
            _coverDraw = null;
            _coverPoints = null;
            _coverPointCount = 0;
            _coverTexSrc = null;
            _coverTexReady = false;
            _coverBloomAmt = 0.8f;
            _coverPalPrimary = Color.FromArgb(79, 107, 216);
            _coverPalSecondary = Color.FromArgb(123, 92, 214);
            ClearCoverRipples();
            _coverPrevBass = 0f;
            _coverRippleCd = 0f;
            _coverPunch = 0f;
            _coverYaw = 0f;
            _coverPitch = 0.16f;
            _coverZoom = 1f;
            _coverYawTarget = 0f;
            _coverPitchTarget = 0.16f;
            _coverZoomTarget = 1f;
            _coverYawVel = 0f;
            _coverPitchVel = 0f;
            _coverDragging = false;
            _coverLastDx = 0f;
            _coverLastDy = 0f;
            _coverLastMoveTick = 0;
            _coverSongRef = null;
        }

        private void ClearCoverRipples()
        {
            for (int i = 0; i < CoverRippleMax; i++)
            {
                _coverRipples[i].Age = 0f;
                _coverRipples[i].Str = 0f;
            }
        }

        private void EnsureCoverCanvas(int w, int h)
        {
            if (_coverCanvas != null && _coverW == w && _coverH == h && _coverPixels != null)
                return;
            if (_coverCanvas != null) { try { _coverCanvas.Dispose(); } catch { } }
            _coverCanvas = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            _coverPixels = new int[w * h];
            _coverBloomW = (w + 1) / 2;
            _coverBloomH = (h + 1) / 2;
            _coverBloomPixels = new int[_coverBloomW * _coverBloomH];
            _coverDraw = new CoverDraw[CoverGrid * CoverGrid];
            _coverW = w;
            _coverH = h;
            _coverBgKey = -1;
            _coverBgW = 0;
            _coverBgH = 0;
        }

        private void EnsureCoverTexture(Image cover)
        {
            if (_coverTexReady && object.ReferenceEquals(_coverTexSrc, cover)) return;
            _coverTexSrc = cover;
            _coverTexReady = true;

            int s = CoverTex;
            int[] raw = new int[s * s];
            if (cover != null)
            {
                using (Bitmap src = new Bitmap(s, s, PixelFormat.Format32bppArgb))
                {
                    using (Graphics sg = Graphics.FromImage(src))
                    {
                        sg.Clear(Color.FromArgb(255, 18, 14, 36));
                        sg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        sg.DrawImage(cover, new Rectangle(0, 0, s, s), 0, 0, cover.Width, cover.Height, GraphicsUnit.Pixel);
                    }
                    BitmapData bd = src.LockBits(new Rectangle(0, 0, s, s), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try { Marshal.Copy(bd.Scan0, raw, 0, raw.Length); }
                    finally { src.UnlockBits(bd); }
                }
            }
            else
            {
                for (int y = 0; y < s; y++)
                {
                    float v = 1f - y / (float)(s - 1);
                    for (int x = 0; x < s; x++)
                    {
                        float u = x / (float)(s - 1);
                        float mr = Lerp(0.85f, 0.45f, u);
                        float mg = Lerp(0.55f, 0.78f, u);
                        float mb = 0.95f;
                        float r = Lerp(0.36f, mr, v);
                        float g = Lerp(0.28f, mg, v);
                        float bl = Lerp(0.72f, mb, v);
                        raw[y * s + x] = (255 << 24) | (ToByte(r) << 16) | (ToByte(g) << 8) | ToByte(bl);
                    }
                }
            }

            // 1. 调色板：跳过近黑，从封面亮部统计主/辅色
            ExtractCoverPalette(raw, s);

            // 2. 亮度 + 曝光 + 盒式模糊（半径 4）+ Sobel 深度/边缘
            float[] lum = new float[s * s];
            double lumSum = 0.0;
            for (int i = 0; i < raw.Length; i++)
            {
                int p = raw[i];
                int r = (p >> 16) & 255;
                int g = (p >> 8) & 255;
                int b = p & 255;
                float l = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;
                lum[i] = l;
                lumSum += l;
            }
            float mean = (float)(lumSum / (s * s));
            float ex = (float)Math.Pow(0.46 / Math.Max(0.08, mean), 0.55);
            if (ex < 0.55f) ex = 0.55f;
            if (ex > 2.30f) ex = 2.30f;
            _coverBloomAmt = Clamp01(1.16f - mean * 0.72f);
            if (_coverBloomAmt < 0.42f) _coverBloomAmt = 0.42f;
            if (_coverBloomAmt > 1.12f) _coverBloomAmt = 1.12f;

            float[] b1 = new float[s * s];
            float[] b2 = new float[s * s];
            for (int y = 0; y < s; y++)
            {
                int row = y * s;
                for (int x = 0; x < s; x++)
                {
                    float sum = 0f;
                    for (int k = -4; k <= 4; k++)
                    {
                        int xx = x + k;
                        if (xx < 0) xx = 0;
                        else if (xx >= s) xx = s - 1;
                        sum += lum[row + xx];
                    }
                    b1[row + x] = sum * (1f / 9f);
                }
            }
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float sum = 0f;
                    for (int k = -4; k <= 4; k++)
                    {
                        int yy = y + k;
                        if (yy < 0) yy = 0;
                        else if (yy >= s) yy = s - 1;
                        sum += b1[yy * s + x];
                    }
                    b2[y * s + x] = sum * (1f / 9f);
                }
            }

            byte[] rTex = new byte[s * s];
            byte[] gTex = new byte[s * s];
            byte[] bTex = new byte[s * s];
            byte[] depthTex = new byte[s * s];
            byte[] lumTex = new byte[s * s];
            for (int y = 0; y < s; y++)
            {
                int ym = y > 0 ? y - 1 : y;
                int yp = y < s - 1 ? y + 1 : y;
                for (int x = 0; x < s; x++)
                {
                    int xm = x > 0 ? x - 1 : x;
                    int xp = x < s - 1 ? x + 1 : x;
                    int i = y * s + x;
                    int p = raw[i];
                    int rr = (p >> 16) & 255;
                    int gg = (p >> 8) & 255;
                    int bb = p & 255;

                    float v = rr / 255f * ex;
                    if (v > 0.86f) v = 0.86f + (v - 0.86f) / (1f + (v - 0.86f) * 3.4f);
                    rTex[i] = ToByte(v);
                    v = gg / 255f * ex;
                    if (v > 0.86f) v = 0.86f + (v - 0.86f) / (1f + (v - 0.86f) * 3.4f);
                    gTex[i] = ToByte(v);
                    v = bb / 255f * ex;
                    if (v > 0.86f) v = 0.86f + (v - 0.86f) / (1f + (v - 0.86f) * 3.4f);
                    bTex[i] = ToByte(v);

                    float gx = -b2[ym * s + xp] - 2f * b2[y * s + xp] - b2[yp * s + xp]
                        + b2[ym * s + xm] + 2f * b2[y * s + xm] + b2[yp * s + xm];
                    float gy = b2[yp * s + xm] + 2f * b2[yp * s + x] + b2[yp * s + xp]
                        - b2[ym * s + xm] - 2f * b2[ym * s + x] - b2[ym * s + xp];
                    float edge = (float)Math.Sqrt(gx * gx + gy * gy) * 6f * 1.4f;
                    if (edge > 1f) edge = 1f;

                    float u = (x + 0.5f) / s - 0.5f;
                    float vv = (y + 0.5f) / s - 0.5f;
                    float centre = 1f - (float)Math.Sqrt(u * u + vv * vv) * 2f;
                    if (centre < 0f) centre = 0f;
                    float relief = (b2[i] - mean) * 1.25f + 0.52f;
                    if (relief < 0f) relief = 0f;
                    if (relief > 1f) relief = 1f;
                    float depth = relief * 0.52f + centre * 0.55f;
                    if (depth > 1f) depth = 1f;

                    depthTex[i] = ToByte(depth);
                    float lumVal = lum[i] * ex;
                    if (lumVal > 1f) lumVal = 1f;
                    lumTex[i] = ToByte(lumVal);
                }
            }

            // 3. 把封面采样值烘到 88×88 粒子属性上，避免每帧重复纹理采样和 gamma。
            int grid = CoverGrid;
            CoverPoint[] pts = new CoverPoint[grid * grid];
            for (int iy = 0; iy < grid; iy++)
            {
                for (int ix = 0; ix < grid; ix++)
                {
                    int idx = iy * grid + ix;
                    float gx2 = ix / (float)(grid - 1);
                    float gy2 = 1f - iy / (float)(grid - 1);
                    float fx = (ix + 0.5f) / grid * (s - 1);
                    float fy = (iy + 0.5f) / grid * (s - 1);
                    int x0 = (int)Math.Floor(fx);
                    int y0 = (int)Math.Floor(fy);
                    if (x0 < 0) x0 = 0;
                    if (x0 > s - 2) x0 = s - 2;
                    if (y0 < 0) y0 = 0;
                    if (y0 > s - 2) y0 = s - 2;
                    int x1 = x0 + 1;
                    int y1 = y0 + 1;
                    float tx = fx - x0;
                    float ty = fy - y0;

                    float cr = SampleCoverByte(rTex, s, x0, y0, x1, y1, tx, ty) / 255f;
                    float cg = SampleCoverByte(gTex, s, x0, y0, x1, y1, tx, ty) / 255f;
                    float cb = SampleCoverByte(bTex, s, x0, y0, x1, y1, tx, ty) / 255f;
                    float lumVal = SampleCoverByte(lumTex, s, x0, y0, x1, y1, tx, ty) / 255f;
                    float depth = SampleCoverByte(depthTex, s, x0, y0, x1, y1, tx, ty) / 255f;

                    cr = (float)Math.Pow(cr, 1.10);
                    cg = (float)Math.Pow(cg, 1.10);
                    cb = (float)Math.Pow(cb, 1.10);
                    float dl = Clamp01(1f - lumVal * 6.5f) * 0.82f;
                    if (cr < 0.22f) cr += (0.22f - cr) * dl;
                    if (cg < 0.34f) cg += (0.34f - cg) * dl;
                    if (cb < 0.58f) cb += (0.58f - cb) * dl;
                    float bright = 0.55f + lumVal * 0.45f;
                    cr *= bright;
                    cg *= bright;
                    cb *= bright;

                    CoverPoint cp = new CoverPoint();
                    cp.GX = gx2;
                    cp.GY = gy2;
                    cp.PX = (gx2 - 0.5f) * CoverPlane;
                    cp.PY = (gy2 - 0.5f) * CoverPlane;
                    cp.Rand = H01(idx * 7919 + 23);
                    cp.R = cr;
                    cp.G = cg;
                    cp.B = cb;
                    cp.Lum = lumVal;
                    cp.Depth = depth;
                    pts[idx] = cp;
                }
            }
            _coverPoints = pts;
            _coverPointCount = pts.Length;
        }

        private void ExtractCoverPalette(int[] raw, int s)
        {
            float sumR = 0f, sumG = 0f, sumB = 0f;
            float sumR2 = 0f, sumG2 = 0f, sumB2 = 0f;
            int count = 0;
            const int samples = 24;
            for (int gy = 0; gy < samples; gy++)
            {
                int py = (int)((gy + 0.5f) / samples * s);
                if (py >= s) py = s - 1;
                for (int gx = 0; gx < samples; gx++)
                {
                    int px = (int)((gx + 0.5f) / samples * s);
                    if (px >= s) px = s - 1;
                    int p = raw[py * s + px];
                    int r = (p >> 16) & 255;
                    int g = (p >> 8) & 255;
                    int b = p & 255;
                    float l = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;
                    if (l < 0.06f) continue;
                    sumR += r; sumG += g; sumB += b;
                    sumR2 += r * r; sumG2 += g * g; sumB2 += b * b;
                    count++;
                }
            }
            if (count == 0)
            {
                _coverPalPrimary = Color.FromArgb(79, 107, 216);
                _coverPalSecondary = Color.FromArgb(123, 92, 214);
                return;
            }
            float inv = 1f / count;
            float mr = sumR * inv, mg = sumG * inv, mb = sumB * inv;
            float vr = Math.Max(0f, sumR2 * inv - mr * mr);
            float vg = Math.Max(0f, sumG2 * inv - mg * mg);
            float vb = Math.Max(0f, sumB2 * inv - mb * mb);
            _coverPalPrimary = CapCoverLum(mr * 1.12f + 8f, mg * 1.12f + 8f, mb * 1.12f + 8f, 0.56f);
            _coverPalSecondary = CapCoverLum(mr * 0.75f + 24f + (float)Math.Sqrt(vr),
                mg * 0.75f + 20f + (float)Math.Sqrt(vg),
                mb * 0.75f + 30f + (float)Math.Sqrt(vb), 0.62f);
        }

        private static Color CapCoverLum(float r, float g, float b, float maxLum)
        {
            float l = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;
            if (l > maxLum && l > 0.0001f)
            {
                float k = maxLum / l;
                r *= k; g *= k; b *= k;
            }
            return Color.FromArgb(ToByte(r / 255f), ToByte(g / 255f), ToByte(b / 255f));
        }

        private static float SampleCoverByte(byte[] a, int s, int x0, int y0, int x1, int y1, float tx, float ty)
        {
            float v00 = a[y0 * s + x0];
            float v10 = a[y0 * s + x1];
            float v01 = a[y1 * s + x0];
            float v11 = a[y1 * s + x1];
            float top = v00 + (v10 - v00) * tx;
            float bot = v01 + (v11 - v01) * tx;
            return top + (bot - top) * ty;
        }

        private static byte ToByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 1f) return 255;
            return (byte)(v * 255f + 0.5f);
        }

        private static float CoverSmoothStep(float edge0, float edge1, float x)
        {
            float t = ClampF((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float ClampF(float v)
        {
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }

        private float NextCoverRand()
        {
            _coverRandState = _coverRandState * 1664525u + 1013904223u;
            return (_coverRandState >> 8) * (1f / 16777216f);
        }

        private void SpawnCoverRipples()
        {
            int spots = 2 + (NextCoverRand() < 0.5f ? 1 : 0);
            for (int s = 0; s < spots; s++)
            {
                int slot = FindCoverRippleSlot();
                CoverRipple r;
                r.X = (NextCoverRand() - 0.5f) * 4.2f;
                r.Y = (NextCoverRand() - 0.5f) * 3.0f;
                r.Age = 0f;
                r.Str = 0.65f + _bands[1] * 1.4f + NextCoverRand() * 0.25f;
                _coverRipples[slot] = r;
            }
        }

        private int FindCoverRippleSlot()
        {
            int oldest = 0;
            float oldestAge = -1f;
            for (int i = 0; i < CoverRippleMax; i++)
            {
                if (_coverRipples[i].Str <= 0.001f || _coverRipples[i].Age >= 2f)
                    return i;
                if (_coverRipples[i].Age > oldestAge)
                {
                    oldestAge = _coverRipples[i].Age;
                    oldest = i;
                }
            }
            return oldest;
        }

        private void ClampCoverCamera()
        {
            if (_coverPitchTarget < -0.20f) _coverPitchTarget = -0.20f;
            if (_coverPitchTarget > 0.85f) _coverPitchTarget = 0.85f;
            const float twoPi = 6.2831853f;
            if (_coverYawTarget > twoPi) { _coverYawTarget -= twoPi; _coverYaw -= twoPi; }
            else if (_coverYawTarget < -twoPi) { _coverYawTarget += twoPi; _coverYaw += twoPi; }
        }

        private const float CoverDragSens = 0.0024f; // rad/px：比原来的 0.006 柔 2.5 倍

        private bool CoverMouseDown(int x, int y)
        {
            _coverDragging = true;
            _coverDragX = x;
            _coverDragY = y;
            _coverYawVel = 0f;
            _coverPitchVel = 0f;
            _coverLastDx = 0f;
            _coverLastDy = 0f;
            _coverLastMoveTick = Environment.TickCount;
            _coverPunch = 1f;
            return true;
        }

        private bool CoverMouseMove(int x, int y)
        {
            if (!_coverDragging) return false;
            int dx = x - _coverDragX;
            int dy = y - _coverDragY;
            _coverDragX = x;
            _coverDragY = y;
            if (dx == 0 && dy == 0) return false;
            // 拖动方向和手感对齐 Mineradio：左右拖跟着鼠标转、上下拖向上抬起，
            // 灵敏度降到 0.0024 rad/px，避免轻轻一动就甩过头。
            _coverYawTarget += dx * CoverDragSens;
            _coverPitchTarget += dy * CoverDragSens;
            ClampCoverCamera();
            _coverLastDx = dx;
            _coverLastDy = dy;
            int now = Environment.TickCount;
            float dtSec = Math.Max(0.008f, Math.Min(0.08f, (now - _coverLastMoveTick) / 1000f));
            _coverLastMoveTick = now;
            // 松手后的惯性按拖动速度而不是单帧位移算；上限 1.8 rad/s，约 0.28s 衰减完。
            _coverYawVel = ClampFloat(dx * CoverDragSens / dtSec * 0.35f, -1.8f, 1.8f);
            _coverPitchVel = ClampFloat(dy * CoverDragSens / dtSec * 0.35f, -1.6f, 1.6f);
            return true;
        }

        private bool CoverMouseUp(int x, int y)
        {
            if (!_coverDragging) return false;
            _coverDragging = false;
            _coverLastDx = 0f;
            _coverLastDy = 0f;
            return true;
        }

        private bool CoverDoubleClick()
        {
            // 双击回正：只复位相机，不动纹理缓存，下一帧立刻回到正面。
            _coverDragging = false;
            _coverYaw = 0f;
            _coverPitch = 0.16f;
            _coverZoom = 1f;
            _coverYawTarget = 0f;
            _coverPitchTarget = 0.16f;
            _coverZoomTarget = 1f;
            _coverYawVel = 0f;
            _coverPitchVel = 0f;
            _coverLastDx = 0f;
            _coverLastDy = 0f;
            _coverPunch = 0.6f;
            return true;
        }

        private static float ClampFloat(float v, float lo, float hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        private bool CoverMouseWheel(int delta)
        {
            _coverZoomTarget *= delta > 0 ? 0.92f : 1.08f;
            if (_coverZoomTarget < 0.55f) _coverZoomTarget = 0.55f;
            if (_coverZoomTarget > 1.85f) _coverZoomTarget = 1.85f;
            return true;
        }

        private void PaintMineradioCover(Graphics g, int w, int h, VizFrame f, float dt)
        {
            EnsureCoverTexture(f.Cover);
            EnsureCoverCanvas(w, h);

            Song nowSong = null;
            try { nowSong = Host.NowPlaying; } catch { }
            if (!object.ReferenceEquals(nowSong, _coverSongRef))
            {
                _coverSongRef = nowSong;
                _coverPunch = 1f;
            }

            _coverPunch -= dt * 1.6f;
            if (_coverPunch < 0f) _coverPunch = 0f;

            float rawBass = 0f;
            if (f.Level8 != null && f.Level8.Length > 1) rawBass = Clamp01(f.Level8[1]);
            float onset = rawBass - _coverPrevBass;
            _coverPrevBass = rawBass;
            _coverRippleCd -= dt;
            if ((_beatTriggered || onset > 0.12f) && _coverRippleCd <= 0f)
            {
                SpawnCoverRipples();
                _coverRippleCd = 0.32f;
            }
            for (int i = 0; i < CoverRippleMax; i++)
            {
                if (_coverRipples[i].Str <= 0.001f) continue;
                _coverRipples[i].Age += dt;
                if (_coverRipples[i].Age >= 2f)
                {
                    _coverRipples[i].Age = 0f;
                    _coverRipples[i].Str = 0f;
                }
            }

            if (!_coverDragging)
            {
                _coverYawTarget += _coverYawVel * dt;
                _coverPitchTarget += _coverPitchVel * dt;
                ClampCoverCamera();
                float decay = (float)Math.Exp(-dt * 6.3f);
                _coverYawVel *= decay;
                _coverPitchVel *= decay;
            }
            float ky = 1f - (float)Math.Exp(-dt * 6.25f);
            float kz = 1f - (float)Math.Exp(-dt * 7.15f);
            _coverYaw += (_coverYawTarget - _coverYaw) * ky;
            _coverPitch += (_coverPitchTarget - _coverPitch) * ky;
            _coverZoom += (_coverZoomTarget - _coverZoom) * kz;

            FillCoverBackground(w, h, Clamp01(f.Energy), _bands[1]);

            float yaw = _coverYaw;
            float tilt = _coverPitch - 0.16f;
            float cyaw = (float)Math.Cos(yaw);
            float syaw = (float)Math.Sin(yaw);
            float ctilt = (float)Math.Cos(tilt);
            float stilt = (float)Math.Sin(tilt);
            float rx = cyaw, ry = stilt * syaw, rz = -ctilt * syaw;
            float uy = ctilt, uz = stilt;
            float fx = syaw, fy = -stilt * cyaw, fz = ctilt * cyaw;

            float eyeZ = 7.4f * _coverZoom * (1f - _coverPunch * 0.2f);
            float scaleBase = CoverFovScale * h * 0.5f;
            float pixel = h / 720f;
            if (pixel < 0.75f) pixel = 0.75f;
            if (pixel > 1.7f) pixel = 1.7f;
            float uBass = _bands[1];
            float uMid = _bands[3];
            float uTreble = _bands[6];
            float time = f.Time;
            float tMid = time * 0.28f;

            BuildCoverRippleLuts();
            BuildCoverNoiseLuts(time);
            int activeRipples = _coverRippleActiveCount;
            float rippleMaxD2 = CoverRippleMaxD * CoverRippleMaxD;
            float rippleLutScale = (CoverRippleLutN - 1) / CoverRippleMaxD;

            int drawCount = 0;
            CoverDraw[] draws = _coverDraw;
            CoverPoint[] pts = _coverPoints;
            int count = _coverPointCount;
            for (int i = 0; i < count; i++)
            {
                CoverPoint cp = pts[i];
                float bx = rx * cp.PX;
                float by = ry * cp.PX + uy * cp.PY;
                float bz = rz * cp.PX + uz * cp.PY;

                float zRip = 0f;
                for (int ra = 0; ra < activeRipples; ra++)
                {
                    CoverRipple rp = _coverRipples[_coverRippleActiveIdx[ra]];
                    float dxr = bx - rp.X;
                    float dyr = by - rp.Y;
                    float d2 = dxr * dxr + dyr * dyr;
                    if (d2 >= rippleMaxD2) continue;
                    float fi = (float)Math.Sqrt(d2) * rippleLutScale;
                    int li = (int)fi;
                    int lslot = ra * CoverRippleLutN;
                    if (li >= CoverRippleLutN - 1)
                        zRip += _coverRippleLut[lslot + CoverRippleLutN - 1];
                    else
                    {
                        float v0 = _coverRippleLut[lslot + li];
                        zRip += v0 + (_coverRippleLut[lslot + li + 1] - v0) * (fi - li);
                    }
                }

                float gx = cp.GX;
                float gy = cp.GY;
                float n1 = CoverNoise.Snoise(gx * 2.8f, gy * 2.8f, tMid * 1.4f);
                float n2 = CoverNoise.Snoise(gx * 5.6f + 13.7f, gy * 5.6f + 13.7f, tMid * 2.8f + 13.7f);
                float midMask = SampleCoverNoiseLut(_coverMidNoiseLut, gx, gy);
                float bassNoise = SampleCoverNoiseLut(_coverBassNoiseLut, gx, gy);
                float z = zRip;
                z += (n1 * 0.6f + n2 * 0.4f) * uMid * 0.32f * midMask;
                z += CoverNoise.Snoise(gx * 6.5f, gy * 6.5f, time * 3.2f + cp.Rand * 20f) * uTreble * 0.10f;
                z += bassNoise * uBass * 0.24f;
                z += (cp.Depth - 0.5f) * CoverDepth * cp.Depth * 1.40f;
                z *= CoverK;

                float px = bx + fx * z;
                float py = by + fy * z;
                float pz = bz + fz * z;
                float dz = eyeZ - pz;
                if (dz < 0.25f) continue;
                float invDz = 1f / dz;
                float sx = w * 0.5f + px * scaleBase * invDz;
                float sy = h * 0.5f - py * scaleBase * invDz;
                if (sx < -34f || sx > w + 34f || sy < -34f || sy > h + 34f) continue;
                float dist = (float)Math.Sqrt(px * px + py * py + dz * dz);
                if (dist < 2f) dist = 2f;
                float baseSize = 26f / dist * pixel;

                CoverDraw d = new CoverDraw();
                d.X = sx;
                d.Y = sy;
                d.Base = baseSize;
                d.Rand = cp.Rand;
                d.R = cp.R;
                d.G = cp.G;
                d.B = cp.B;
                d.Lum = cp.Lum;
                draws[drawCount++] = d;
            }

            // 第一遍：正常混合，逐点柔边圆盘 + 边缘明暗
            for (int i = 0; i < drawCount; i++)
            {
                CoverDraw d = draws[i];
                float size = d.Base * (0.85f + d.Rand * 0.4f);
                if (size < 0.6f) size = 0.6f;
                if (size > 26f) size = 26f;
                PlotCoverPoint(d, size);
            }
            // 第二遍：半分辨率加色 bloom，再 2×2 上采样合并（省 3/4 像素填充，兼顾柔光与性能）
            Array.Clear(_coverBloomPixels, 0, _coverBloomPixels.Length);
            float bloomAmt = _coverBloomAmt;
            for (int i = 0; i < drawCount; i++)
            {
                CoverDraw d = draws[i];
                float size = d.Base * 2.15f * (0.85f + d.Rand * 0.4f);
                if (size < 0.6f) size = 0.6f;
                if (size > 26f) size = 26f;
                PlotCoverBloom(d, size, bloomAmt);
            }
            MergeCoverBloom(w, h);

            Rectangle rect = new Rectangle(0, 0, w, h);
            BitmapData bd = _coverCanvas.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(_coverPixels, 0, bd.Scan0, _coverPixels.Length); }
            finally { _coverCanvas.UnlockBits(bd); }
            g.DrawImageUnscaled(_coverCanvas, 0, 0);

            Color accent = Mix(_coverPalPrimary, Color.FromArgb(126, 224, 255), 0.35f);
            PaintSignature(g, w, "01", "MINERADIO COVER", "封面", accent);
            PaintSongCaption(g, w, f);
            PaintCoverLyrics(g, w, h, f, accent);
        }

        private void PlotCoverPoint(CoverDraw d, float size)
        {
            int w = _coverW;
            int h = _coverH;
            int[] px = _coverPixels;
            float radius = size * 0.5f;
            if (radius < 0.34f) radius = 0.34f;
            int x0 = (int)Math.Floor(d.X - radius);
            int x1 = (int)Math.Ceiling(d.X + radius);
            int y0 = (int)Math.Floor(d.Y - radius);
            int y1 = (int)Math.Ceiling(d.Y + radius);
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 >= w) x1 = w - 1;
            if (y1 >= h) y1 = h - 1;
            if (x1 < x0 || y1 < y0) return;

            float invR = 1f / radius;
            float rimScale = (d.Lum > 0.5f ? -0.18f : 0.16f) * 0.72f;
            float r255 = d.R * 255f;
            float g255 = d.G * 255f;
            float b255 = d.B * 255f;
            float drR = rimScale * 255f;
            for (int y = y0; y <= y1; y++)
            {
                float ny = (y + 0.5f - d.Y) * invR;
                float ny2 = ny * ny;
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    float nx = (x + 0.5f - d.X) * invR;
                    float r2 = nx * nx + ny2;
                    if (r2 >= 1f) continue;
                    int li = (int)(r2 * 255f);
                    float alpha = CoverAlphaLut[li] * (0.92f / 255f);
                    if (alpha <= 0.001f) continue;
                    float rim = CoverRimLut[li] * (1f / 255f);
                    float rr = r255 + rim * drR;
                    float gg = g255 + rim * drR;
                    float bb = b255 + rim * drR;
                    if (rr < 0f) rr = 0f; if (rr > 255f) rr = 255f;
                    if (gg < 0f) gg = 0f; if (gg > 255f) gg = 255f;
                    if (bb < 0f) bb = 0f; if (bb > 255f) bb = 255f;
                    int p = px[row + x];
                    int dr = (p >> 16) & 255;
                    int dg = (p >> 8) & 255;
                    int db = p & 255;
                    int nr = (int)(dr + (rr - dr) * alpha + 0.5f);
                    int ng = (int)(dg + (gg - dg) * alpha + 0.5f);
                    int nb = (int)(db + (bb - db) * alpha + 0.5f);
                    if (nr < 0) nr = 0; if (nr > 255) nr = 255;
                    if (ng < 0) ng = 0; if (ng > 255) ng = 255;
                    if (nb < 0) nb = 0; if (nb > 255) nb = 255;
                    px[row + x] = (255 << 24) | (nr << 16) | (ng << 8) | nb;
                }
            }
        }

        private void PlotCoverBloom(CoverDraw d, float size, float bloomAmt)
        {
            int w = _coverBloomW;
            int h = _coverBloomH;
            int[] px = _coverBloomPixels;
            float cx = d.X * 0.5f;
            float cy = d.Y * 0.5f;
            float radius = size * 0.25f;
            if (radius < 0.24f) radius = 0.24f;
            int x0 = (int)Math.Floor(cx - radius);
            int x1 = (int)Math.Ceiling(cx + radius);
            int y0 = (int)Math.Floor(cy - radius);
            int y1 = (int)Math.Ceiling(cy + radius);
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 >= w) x1 = w - 1;
            if (y1 >= h) y1 = h - 1;
            if (x1 < x0 || y1 < y0) return;

            float rimScale = (d.Lum > 0.5f ? -0.18f : 0.16f) * 0.72f;
            float r255 = d.R * 255f;
            float g255 = d.G * 255f;
            float b255 = d.B * 255f;
            float drR = rimScale * 255f;
            float bloomK = bloomAmt * 255f;
            float invR = 1f / radius;
            for (int y = y0; y <= y1; y++)
            {
                float ny = (y + 0.5f - cy) * invR;
                float ny2 = ny * ny;
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    float nx = (x + 0.5f - cx) * invR;
                    float r2 = nx * nx + ny2;
                    if (r2 >= 1f) continue;
                    int li = (int)(r2 * 255f);
                    float a = CoverAlphaLut[li] * (1f / 255f);
                    if (a <= 0.001f) continue;
                    float rim = CoverRimLut[li] * (1f / 255f);
                    float rr = (r255 + rim * drR) * (1.15f / 255f);
                    float gg = (g255 + rim * drR) * (1.15f / 255f);
                    float bb = (b255 + rim * drR) * (1.15f / 255f);
                    if (rr < 0f) rr = 0f; else if (rr > 0.88f) rr = 0.88f;
                    if (gg < 0f) gg = 0f; else if (gg > 0.88f) gg = 0.88f;
                    if (bb < 0f) bb = 0f; else if (bb > 0.88f) bb = 0.88f;
                    int p = px[row + x];
                    int dr = (p >> 16) & 255;
                    int dg = (p >> 8) & 255;
                    int db = p & 255;
                    int nr = dr + (int)(rr * bloomK * a + 0.5f);
                    int ng = dg + (int)(gg * bloomK * a + 0.5f);
                    int nb = db + (int)(bb * bloomK * a + 0.5f);
                    if (nr > 255) nr = 255;
                    if (ng > 255) ng = 255;
                    if (nb > 255) nb = 255;
                    px[row + x] = (nr << 16) | (ng << 8) | nb;
                }
            }
        }

        private void MergeCoverBloom(int w, int h)
        {
            int bw = _coverBloomW;
            int bh = _coverBloomH;
            int[] bloom = _coverBloomPixels;
            int[] dst = _coverPixels;
            for (int sy = 0; sy < bh; sy++)
            {
                int y0 = sy * 2;
                int y1 = y0 + 1 < h ? y0 + 1 : y0;
                int srow = sy * bw;
                int drow0 = y0 * w;
                int drow1 = y1 * w;
                for (int sx = 0; sx < bw; sx++)
                {
                    int p = bloom[srow + sx];
                    if (p == 0) continue;
                    int br = (p >> 16) & 255;
                    int bg = (p >> 8) & 255;
                    int bb = p & 255;
                    if (br == 0 && bg == 0 && bb == 0) continue;
                    int x0 = sx * 2;
                    int x1 = x0 + 1 < w ? x0 + 1 : x0;
                    int idx = drow0 + x0;
                    int q = dst[idx];
                    int qr = ((q >> 16) & 255) + br; if (qr > 255) qr = 255;
                    int qg = ((q >> 8) & 255) + bg; if (qg > 255) qg = 255;
                    int qb = (q & 255) + bb; if (qb > 255) qb = 255;
                    dst[idx] = (255 << 24) | (qr << 16) | (qg << 8) | qb;
                    if (x1 != x0)
                    {
                        idx = drow0 + x1;
                        q = dst[idx];
                        qr = ((q >> 16) & 255) + br; if (qr > 255) qr = 255;
                        qg = ((q >> 8) & 255) + bg; if (qg > 255) qg = 255;
                        qb = (q & 255) + bb; if (qb > 255) qb = 255;
                        dst[idx] = (255 << 24) | (qr << 16) | (qg << 8) | qb;
                    }
                    if (drow1 != drow0)
                    {
                        idx = drow1 + x0;
                        q = dst[idx];
                        qr = ((q >> 16) & 255) + br; if (qr > 255) qr = 255;
                        qg = ((q >> 8) & 255) + bg; if (qg > 255) qg = 255;
                        qb = (q & 255) + bb; if (qb > 255) qb = 255;
                        dst[idx] = (255 << 24) | (qr << 16) | (qg << 8) | qb;
                        if (x1 != x0)
                        {
                            idx = drow1 + x1;
                            q = dst[idx];
                            qr = ((q >> 16) & 255) + br; if (qr > 255) qr = 255;
                            qg = ((q >> 8) & 255) + bg; if (qg > 255) qg = 255;
                            qb = (q & 255) + bb; if (qb > 255) qb = 255;
                            dst[idx] = (255 << 24) | (qr << 16) | (qg << 8) | qb;
                        }
                    }
                }
            }
        }

        private void BuildCoverRippleLuts()
        {
            _coverRippleActiveCount = 0;
            for (int i = 0; i < CoverRippleMax; i++)
            {
                CoverRipple rp = _coverRipples[i];
                if (rp.Str <= 0.001f) continue;
                int slot = _coverRippleActiveCount;
                if (slot >= CoverRippleMax) break;
                _coverRippleActiveIdx[slot] = i;
                float age = rp.Age;
                float life = 1f - Clamp01(age * 0.5f);
                float bulgeW = 0.55f + age * 0.55f;
                float invBulge = 1f / (bulgeW * bulgeW);
                float front = age * 2.1f;
                float ringW = 0.20f + age * 0.12f;
                float invRing = 1f / (ringW * ringW);
                float life2Str = life * life * rp.Str;
                float lifeStr = life * rp.Str;
                int baseIdx = slot * CoverRippleLutN;
                for (int k = 0; k < CoverRippleLutN; k++)
                {
                    float dist = k * (CoverRippleMaxD / (CoverRippleLutN - 1));
                    float bulge = (float)Math.Exp(-(dist * dist) * invBulge) * life2Str;
                    float rd = dist - front;
                    float ring = (float)Math.Exp(-(rd * rd) * invRing) * lifeStr;
                    _coverRippleLut[baseIdx + k] = (bulge * 0.55f + ring * 0.75f) * 0.45f;
                }
                _coverRippleActiveCount++;
            }
        }

        private void BuildCoverNoiseLuts(float time)
        {
            int n = CoverNoiseLutN;
            float inv = 1f / (n - 1);
            float tm = time * 0.12f;
            float tb = time * 0.22f;
            float[] mid = _coverMidNoiseLut;
            float[] bass = _coverBassNoiseLut;
            for (int iy = 0; iy < n; iy++)
            {
                float gy = iy * inv;
                int row = iy * n;
                for (int ix = 0; ix < n; ix++)
                {
                    float gx = ix * inv;
                    float mn = CoverNoise.Snoise(gx * 0.6f, gy * 0.6f, tm);
                    mid[row + ix] = 0.55f + 0.45f * (mn * 0.5f + 0.5f);
                    bass[row + ix] = CoverNoise.Snoise(gx * 0.35f, gy * 0.35f, tb);
                }
            }
        }

        private static float SampleCoverNoiseLut(float[] lut, float gx, float gy)
        {
            const int n = CoverNoiseLutN;
            float fx = gx * (n - 1);
            float fy = gy * (n - 1);
            int ix = (int)fx;
            int iy = (int)fy;
            if (ix > n - 2) ix = n - 2;
            if (iy > n - 2) iy = n - 2;
            float tx = fx - ix;
            float ty = fy - iy;
            int i = iy * n + ix;
            float a = lut[i];
            float b = lut[i + 1];
            float c = lut[i + n];
            float d = lut[i + n + 1];
            float top = a + (b - a) * tx;
            float bot = c + (d - c) * tx;
            return top + (bot - top) * ty;
        }

        private void EnsureCoverBackgroundCache(int bw, int bh)
        {
            int palKey = (_coverPalPrimary.ToArgb() * 397) ^ _coverPalSecondary.ToArgb();
            int key = palKey ^ (bw * 73856093) ^ (bh * 19349663);
            if (_coverBgBasePx != null && _coverBgKey == key && _coverBgW == bw && _coverBgH == bh) return;
            _coverBgBasePx = new int[bw * bh];
            _coverBgGlowPx = new int[bw * bh];
            _coverBgKey = key;
            _coverBgW = bw;
            _coverBgH = bh;

            float pr = _coverPalPrimary.R / 255f;
            float pg = _coverPalPrimary.G / 255f;
            float pb = _coverPalPrimary.B / 255f;
            float sr = _coverPalSecondary.R / 255f;
            float sg = _coverPalSecondary.G / 255f;
            float sb = _coverPalSecondary.B / 255f;
            float br = pr * 0.06f, bgc = pg * 0.06f, bb = pb * 0.06f;
            float cr = pr * 0.5f, cg = pg * 0.5f, cb = pb * 0.5f;
            float wr = sr * 0.5f, wg = sg * 0.5f, wb = sb * 0.5f;
            float mr = cr + (wr - cr) * 0.35f;
            float mg = cg + (wg - cg) * 0.35f;
            float mb = cb + (wb - cb) * 0.35f;
            const float maxGlow = 0.34f;

            float invW = bw > 1 ? 1f / (bw - 1) : 0f;
            float invH = bh > 1 ? 1f / (bh - 1) : 0f;
            int[] basePx = _coverBgBasePx;
            int[] glowPx = _coverBgGlowPx;
            for (int y = 0; y < bh; y++)
            {
                float ny = y * invH - 0.5f;
                float gy = -ny;
                int row = y * bw;
                for (int x = 0; x < bw; x++)
                {
                    float nx = x * invW - 0.5f;
                    float rx = nx * 1.25f;
                    float r = (float)Math.Sqrt(rx * rx + ny * ny);
                    float spatial = 1f - CoverSmoothStep(0f, 0.95f, r);
                    float r0 = br, g0 = bgc, b0 = bb;
                    float d1x = nx + 0.28f, d1y = gy - 0.16f;
                    float d1 = (float)Math.Sqrt(d1x * d1x + d1y * d1y);
                    float k1 = (1f - CoverSmoothStep(0f, 0.85f, d1)) * 0.035f;
                    r0 += cr * k1; g0 += cg * k1; b0 += cb * k1;
                    float d2x = nx - 0.30f, d2y = gy + 0.20f;
                    float d2 = (float)Math.Sqrt(d2x * d2x + d2y * d2y);
                    float k2 = (1f - CoverSmoothStep(0f, 0.80f, d2)) * 0.030f;
                    r0 += wr * k2; g0 += wg * k2; b0 += wb * k2;
                    float vig = 1f - CoverSmoothStep(0.45f, 0.95f, r) * 0.55f;
                    r0 *= vig; g0 *= vig; b0 *= vig;
                    basePx[row + x] = (255 << 24)
                        | (ToByte(r0) << 16) | (ToByte(g0) << 8) | ToByte(b0);
                    float gs = spatial * vig * maxGlow;
                    glowPx[row + x] = (255 << 24)
                        | (ToByte(mr * gs * 2.2f) << 16)
                        | (ToByte(mg * gs * 2.2f) << 8)
                        | ToByte(mb * gs * 2.2f);
                }
            }
            // 上面 2.2 倍是为了在字节里保留精度；下面按 gsScale 还原。
        }

        private void FillCoverBackground(int w, int h, float energy, float bass)
        {
            int bw = (w + 1) / 2;
            int bh = (h + 1) / 2;
            EnsureCoverBackgroundCache(bw, bh);
            float gMul = 0.10f + bass * 0.16f + energy * 0.06f;
            float scale = gMul / (0.34f * 2.2f);
            int[] basePx = _coverBgBasePx;
            int[] glowPx = _coverBgGlowPx;
            int[] dst = _coverPixels;
            for (int sy = 0; sy < bh; sy++)
            {
                int y0 = sy * 2;
                int y1 = y0 + 1 < h ? y0 + 1 : y0;
                int srow = sy * bw;
                int drow0 = y0 * w;
                int drow1 = y1 * w;
                for (int sx = 0; sx < bw; sx++)
                {
                    int b = basePx[srow + sx];
                    int gl = glowPx[srow + sx];
                    int ir = (b >> 16) & 255;
                    int ig = (b >> 8) & 255;
                    int ib = b & 255;
                    ir += (int)(((gl >> 16) & 255) * scale + 0.5f);
                    ig += (int)(((gl >> 8) & 255) * scale + 0.5f);
                    ib += (int)((gl & 255) * scale + 0.5f);
                    if (ir > 255) ir = 255;
                    if (ig > 255) ig = 255;
                    if (ib > 255) ib = 255;
                    int c = (255 << 24) | (ir << 16) | (ig << 8) | ib;
                    int x0 = sx * 2;
                    int x1 = x0 + 1 < w ? x0 + 1 : x0;
                    dst[drow0 + x0] = c;
                    dst[drow0 + x1] = c;
                    if (drow1 != drow0)
                    {
                        dst[drow1 + x0] = c;
                        dst[drow1 + x1] = c;
                    }
                }
            }
        }

        private void PaintCoverLyrics(Graphics g, int w, int h, VizFrame f, Color accent)
        {
            Color lc = f.LyricColor;
            Color lh = f.LyricHiColor;
            Color neighborCol = Mix(lc, Color.White, 0.42f);
            Color transCol = Mix(lc, Color.White, 0.52f);
            if (_displayIndex >= 0 && LyricAt(_displayIndex).Length > 0)
            {
                string current = LyricAt(_displayIndex);
                BuildWrap(g, w, h, current, 3, Math.Min(42f, h * 0.072f), 0.72f);
                Font ft = F(_wrapFontSize, FontStyle.Bold);
                float totalH = _wrapped.Count * _wrapLineHeight;
                float centerY = h * 0.69f;
                float activeW = LyricActiveWeight();
                bool hasTr = LyricTranslation(_displayIndex).Length > 0;
                float lineStep = Math.Max(totalH * 0.78f + (hasTr ? 20f : 0f), Math.Min(h * 0.145f, 86f));
                float activeCenter = centerY + LyricOffset(_displayIndex) * lineStep;
                float activeTop = activeCenter - totalH * 0.5f;
                // 多行歌词整体限制在下方歌词区，避免顶到签名/歌名；超长歌词允许从 0.44h 起排。
                float clipTop = h * 0.42f;
                if (activeTop < clipTop) { centerY += clipTop - activeTop; activeCenter = centerY + LyricOffset(_displayIndex) * lineStep; activeTop = activeCenter - totalH * 0.5f; }
                float startY = activeTop;

                GraphicsState clipState = g.Save();
                g.SetClip(new RectangleF(0, clipTop, w, h - clipTop), CombineMode.Intersect);

                Glow(g, w * 0.5f, activeCenter, Math.Min(w * 0.42f, h * 0.31f), Color.Black, 190);
                Glow(g, w * 0.5f, activeCenter, Math.Min(w * 0.26f, h * 0.16f), Color.Black, 135);

                float nearFont = Math.Max(13f, _wrapFontSize * 0.54f);
                float farFont = Math.Max(10f, _wrapFontSize * 0.42f);
                DrawScrollNeighbor(g, w, _displayIndex - 2, centerY + LyricOffset(_displayIndex - 2) * lineStep,
                    farFont, w * 0.58f, 34, neighborCol, true);
                DrawScrollNeighbor(g, w, _displayIndex + 2, centerY + LyricOffset(_displayIndex + 2) * lineStep,
                    farFont, w * 0.58f, 34, neighborCol, true);
                DrawScrollNeighbor(g, w, _displayIndex - 1, centerY + LyricOffset(_displayIndex - 1) * lineStep,
                    nearFont, w * 0.68f, 66, neighborCol, true);
                DrawScrollNeighbor(g, w, _displayIndex + 1, centerY + LyricOffset(_displayIndex + 1) * lineStep,
                    nearFont, w * 0.68f, 66, neighborCol, true);

                int activeAlpha = (int)(252f * activeW);
                if (activeAlpha > 4)
                {
                    float done = _lyricProgress * Math.Max(1, current.Length);
                    for (int i = 0; i < _wrapped.Count; i++)
                    {
                        WrapLine line = _wrapped[i];
                        float x = (w - TW(g, line.Text, ft)) * 0.5f;
                        float y = startY + i * _wrapLineHeight;
                        using (SolidBrush shadow = new SolidBrush(Color.FromArgb((int)(228f * activeW), 0, 0, 0)))
                        {
                            g.DrawString(line.Text, ft, shadow, x + 1.8f, y + 2.8f, SF);
                            g.DrawString(line.Text, ft, shadow, x - 1.2f, y + 1.4f, SF);
                        }
                        float p = line.Text.Length == 0 ? 0f : Clamp01((done - line.Start) / line.Text.Length);
                        DrawKaraokeLine(g, x, y, line.Text, ft, p, lc, lh, activeAlpha, 0.72f);
                    }
                    DrawTranslation(g, w, _displayIndex, startY + totalH + 5f, Math.Min(15.5f, h * 0.025f), true, activeW, transCol);
                }
                g.Restore(clipState);
                return;
            }

            string title = _lyricSong == null ? "让封面在声音里流动" : (_lyricSong.Name ?? "");
            if (title.Length == 0) title = "让封面在声音里流动";
            Font tft = F(24f, FontStyle.Bold);
            title = FitPreview(g, title, tft, w * 0.58f);
            Glow(g, w * 0.5f, h * 0.78f, Math.Min(w * 0.26f, h * 0.20f), Color.Black, 125);
            using (SolidBrush br = new SolidBrush(Color.FromArgb(225, Mix(lc, Color.White, 0.35f))))
                g.DrawString(title, tft, br, (w - TW(g, title, tft)) * 0.5f,
                    h * 0.78f - tft.Height * 0.5f, SF);
        }

        private static class CoverNoise
        {
            private static readonly int[] perm = new int[512];

            static CoverNoise()
            {
                int[] p = new int[256];
                for (int i = 0; i < 256; i++) p[i] = i;
                uint seed = 1337u;
                for (int i = 255; i > 0; i--)
                {
                    seed = seed * 1664525u + 1013904223u;
                    int j = (int)((seed >> 16) % (uint)(i + 1));
                    int t = p[i]; p[i] = p[j]; p[j] = t;
                }
                for (int i = 0; i < 512; i++) perm[i] = p[i & 255];
            }

            private static float Grad(int hash, float x, float y, float z)
            {
                int h = hash & 15;
                float u = h < 8 ? x : y;
                float v = h < 4 ? y : (h == 12 || h == 14 ? x : z);
                return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
            }

            private static int FastFloor(float x)
            {
                int i = (int)x;
                return x < i ? i - 1 : i;
            }

            public static float Snoise(float x, float y, float z)
            {
                float F3 = 1f / 3f;
                float G3 = 1f / 6f;
                float s = (x + y + z) * F3;
                int i = FastFloor(x + s);
                int j = FastFloor(y + s);
                int k = FastFloor(z + s);
                float t = (i + j + k) * G3;
                float x0 = x - (i - t);
                float y0 = y - (j - t);
                float z0 = z - (k - t);

                int i1, j1, k1, i2, j2, k2;
                if (x0 >= y0)
                {
                    if (y0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
                    else if (x0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 0; k2 = 1; }
                    else { i1 = 0; j1 = 0; k1 = 1; i2 = 1; j2 = 0; k2 = 1; }
                }
                else
                {
                    if (y0 < z0) { i1 = 0; j1 = 0; k1 = 1; i2 = 0; j2 = 1; k2 = 1; }
                    else if (x0 < z0) { i1 = 0; j1 = 1; k1 = 0; i2 = 0; j2 = 1; k2 = 1; }
                    else { i1 = 0; j1 = 1; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
                }
                float x1 = x0 - i1 + G3;
                float y1 = y0 - j1 + G3;
                float z1 = z0 - k1 + G3;
                float x2 = x0 - i2 + F3;
                float y2 = y0 - j2 + F3;
                float z2 = z0 - k2 + F3;
                float x3 = x0 - 0.5f;
                float y3 = y0 - 0.5f;
                float z3 = z0 - 0.5f;

                int ii = i & 255;
                int jj = j & 255;
                int kk = k & 255;
                int gi0 = perm[ii + perm[jj + perm[kk]]] & 15;
                int gi1 = perm[ii + i1 + perm[jj + j1 + perm[kk + k1]]] & 15;
                int gi2 = perm[ii + i2 + perm[jj + j2 + perm[kk + k2]]] & 15;
                int gi3 = perm[ii + 1 + perm[jj + 1 + perm[kk + 1]]] & 15;

                float n0 = 0f, n1 = 0f, n2 = 0f, n3 = 0f;
                float t0 = 0.6f - x0 * x0 - y0 * y0 - z0 * z0;
                if (t0 > 0f) { t0 *= t0; n0 = t0 * t0 * Grad(gi0, x0, y0, z0); }
                float t1 = 0.6f - x1 * x1 - y1 * y1 - z1 * z1;
                if (t1 > 0f) { t1 *= t1; n1 = t1 * t1 * Grad(gi1, x1, y1, z1); }
                float t2 = 0.6f - x2 * x2 - y2 * y2 - z2 * z2;
                if (t2 > 0f) { t2 *= t2; n2 = t2 * t2 * Grad(gi2, x2, y2, z2); }
                float t3 = 0.6f - x3 * x3 - y3 * y3 - z3 * z3;
                if (t3 > 0f) { t3 *= t3; n3 = t3 * t3 * Grad(gi3, x3, y3, z3); }
                return 32f * (n0 + n1 + n2 + n3);
            }
        }
    }
}