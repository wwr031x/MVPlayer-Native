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
        private struct MobiusQuad
        {
            public int U, V;
            public float Depth;
        }

        private const int MobiusNU = 72;       // 沿环分段数（透视为主要观感来源）
        private const int MobiusNV = 6;        // 带宽方向分段数
        private const int MobiusTexW = 512;    // 纹理精度，保证低分段下画面依然细腻
        private const int MobiusTexH = 32;

        private Bitmap _mobiusCanvas;
        private int _mobiusCanvasW = -1, _mobiusCanvasH = -1;
        private int[] _mobiusPixels;

        private readonly float[] _mobX = new float[(MobiusNU + 1) * (MobiusNV + 1)];
        private readonly float[] _mobY = new float[(MobiusNU + 1) * (MobiusNV + 1)];
        private readonly float[] _mobDepth = new float[(MobiusNU + 1) * (MobiusNV + 1)];
        private readonly float[] _mobNx = new float[(MobiusNU + 1) * (MobiusNV + 1)];
        private readonly float[] _mobNy = new float[(MobiusNU + 1) * (MobiusNV + 1)];
        private readonly float[] _mobNz = new float[(MobiusNU + 1) * (MobiusNV + 1)];
        private readonly float[] _mobU = new float[(MobiusNU + 1) * (MobiusNV + 1)];
        private readonly float[] _mobV = new float[(MobiusNU + 1) * (MobiusNV + 1)];
        private readonly MobiusQuad[] _mobQuads = new MobiusQuad[MobiusNU * MobiusNV];
        private static readonly Comparison<MobiusQuad> MobiusQuadComparison = CompareMobiusQuad;

        private int[] _mobTexRgb;
        private Image _mobTexSrc;
        private int _mobTexKey;
        private bool _mobTexInit;
        private int[] _mobCoverRgb;
        private Image _mobCoverSrc;
        private bool _mobPatternInit;
        private readonly float[] _mobShade = new float[MobiusTexH];
        private readonly float[] _mobFilamentMix = new float[MobiusTexH];

        // 手动视角：默认静止不自动旋转；左键拖动改变环绕角度与俯仰，滚轮缩放。
        private float _mobSpin = 0.62f;
        private float _mobTilt = 0.62f;
        private const float MobiusRoll = 0.055f;
        private const float MobiusMinZoom = 0.55f;
        private const float MobiusMaxZoom = 2.20f;
        private float _mobZoom = 1f;
        private bool _mobDragging;
        private int _mobLastX, _mobLastY;

        public override bool VizMouseDown(string id, int x, int y)
        {
            if (id == "muse-cover") return CoverMouseDown(x, y);
            if (id != "muse-mobius") return false;
            _mobDragging = true;
            _mobLastX = x;
            _mobLastY = y;
            return true;
        }

        public override bool VizMouseMove(string id, int x, int y)
        {
            if (id == "muse-cover") return CoverMouseMove(x, y);
            if (id != "muse-mobius" || !_mobDragging) return false;
            int dx = x - _mobLastX;
            int dy = y - _mobLastY;
            _mobLastX = x;
            _mobLastY = y;
            if (dx == 0 && dy == 0) return false;
            _mobSpin += dx * 0.0075f;
            _mobTilt += dy * 0.006f;
            if (_mobTilt > 1.38f) _mobTilt = 1.38f;
            else if (_mobTilt < -1.38f) _mobTilt = -1.38f;
            return true;
        }

        public override bool VizMouseUp(string id, int x, int y)
        {
            if (id == "muse-cover") return CoverMouseUp(x, y);
            if (id != "muse-mobius") return false;
            _mobDragging = false;
            return true;
        }

        public override bool VizMouseDoubleClick(string id, int x, int y)
        {
            if (id == "muse-cover") return CoverDoubleClick();
            if (id != "muse-mobius") return false;
            // 双击回正：回到默认正面视角与 100% 缩放。
            _mobDragging = false;
            _mobSpin = 0.62f;
            _mobTilt = 0.62f;
            _mobZoom = 1f;
            return true;
        }

        public override bool VizMouseWheel(string id, int x, int y, int delta)
        {
            if (id == "muse-cover") return CoverMouseWheel(delta);
            if (id != "muse-mobius") return false;
            float factor = (float)Math.Pow(1.16f, delta / 120f);
            _mobZoom *= factor;
            if (_mobZoom < MobiusMinZoom) _mobZoom = MobiusMinZoom;
            else if (_mobZoom > MobiusMaxZoom) _mobZoom = MobiusMaxZoom;
            return true;
        }

        private static int CompareMobiusQuad(MobiusQuad a, MobiusQuad b)
        {
            return a.Depth.CompareTo(b.Depth);
        }

        private void ResetMobiusCaches()
        {
            if (_mobiusCanvas != null) { try { _mobiusCanvas.Dispose(); } catch { } _mobiusCanvas = null; }
            _mobiusCanvasW = -1;
            _mobiusCanvasH = -1;
            _mobiusPixels = null;
            _mobTexRgb = null;
            _mobTexSrc = null;
            _mobTexKey = 0;
            _mobTexInit = false;
            _mobCoverRgb = null;
            _mobCoverSrc = null;
        }

        private void EnsureMobiusCanvas(int w, int h)
        {
            if (_mobiusCanvas != null && _mobiusCanvasW == w && _mobiusCanvasH == h && _mobiusPixels != null) return;
            if (_mobiusCanvas != null) { try { _mobiusCanvas.Dispose(); } catch { } _mobiusCanvas = null; }
            _mobiusCanvas = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            _mobiusCanvasW = w;
            _mobiusCanvasH = h;
            _mobiusPixels = new int[w * h];
        }

        private void CopyAtmosphereToMobius(int[] pixels, int w, int h)
        {
            if (pixels == null) return;
            BitmapData bd = _mobiusCanvas.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(pixels, 0, bd.Scan0, _mobiusPixels.Length); }
            finally { _mobiusCanvas.UnlockBits(bd); }
        }

        private static int Clamp255(int v)
        {
            return v < 0 ? 0 : (v > 255 ? 255 : v);
        }

        private static Color VividMobiusColor(Color c)
        {
            float r0 = c.R, g0 = c.G, b0 = c.B;
            float lum = 0.30f * r0 + 0.59f * g0 + 0.11f * b0;
            float lb = (float)Math.Pow(lum / 255f, 0.82f) * 255f;
            const float k = 1.35f;
            return Color.FromArgb(
                Clamp255((int)(lb + (r0 - lum) * k)),
                Clamp255((int)(lb + (g0 - lum) * k)),
                Clamp255((int)(lb + (b0 - lum) * k)));
        }

        private static Color ShiftMobiusHue(Color c, float degrees)
        {
            float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
            float max = Math.Max(r, Math.Max(g, b));
            float min = Math.Min(r, Math.Min(g, b));
            float d = max - min;
            float h = 0f;
            if (d > 0.0001f)
            {
                if (max == r) h = ((g - b) / d) % 6f;
                else if (max == g) h = (b - r) / d + 2f;
                else h = (r - g) / d + 4f;
                h /= 6f;
                if (h < 0f) h += 1f;
            }
            h = (h + degrees / 360f) % 1f;
            if (h < 0f) h += 1f;
            float s = max > 0.0001f ? d / max : 0f;
            float v = max;
            int i = (int)(h * 6f);
            float f = h * 6f - i;
            float p = v * (1f - s);
            float q = v * (1f - f * s);
            float t = v * (1f - (1f - f) * s);
            float rr, gg, bb;
            switch (i % 6)
            {
                case 0: rr = v; gg = t; bb = p; break;
                case 1: rr = q; gg = v; bb = p; break;
                case 2: rr = p; gg = v; bb = t; break;
                case 3: rr = p; gg = q; bb = v; break;
                case 4: rr = t; gg = p; bb = v; break;
                default: rr = v; gg = p; bb = q; break;
            }
            return Color.FromArgb(255, Clamp255((int)(rr * 255f + 0.5f)),
                Clamp255((int)(gg * 255f + 0.5f)), Clamp255((int)(bb * 255f + 0.5f)));
        }

        private static Color ScaleMobiusColor(Color c, float k)
        {
            return Color.FromArgb(255, Clamp255((int)(c.R * k)), Clamp255((int)(c.G * k)), Clamp255((int)(c.B * k)));
        }

        private void InitMobiusPattern()
        {
            if (_mobPatternInit) return;
            _mobPatternInit = true;
            for (int iv = 0; iv < MobiusTexH; iv++)
            {
                float ty = (iv + 0.5f) / MobiusTexH;
                float sv = (float)Math.Sin(ty * Math.PI);
                if (sv < 0f) sv = 0f;
                float crown = (float)Math.Pow(sv, 0.65);
                _mobShade[iv] = 0.52f + crown * 0.48f;
                float filament = Math.Max(
                    (float)Math.Exp(-Math.Pow((ty - 0.10f) * 35f, 2)),
                    (float)Math.Exp(-Math.Pow((ty - 0.90f) * 35f, 2)));
                float core = (float)Math.Exp(-Math.Pow((ty - 0.50f) * 18f, 2)) * 0.18f;
                _mobFilamentMix[iv] = Math.Min(0.52f, filament * 0.40f + core);
            }
        }

        private bool EnsureMobiusCoverCache(Image cover)
        {
            if (cover == null) { _mobCoverSrc = null; return false; }
            if (object.ReferenceEquals(_mobCoverSrc, cover) && _mobCoverRgb != null) return true;
            if (_mobCoverRgb == null) _mobCoverRgb = new int[MobiusTexW * MobiusTexH];
            try
            {
                using (Bitmap bmp = new Bitmap(MobiusTexW, MobiusTexH, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(cover, 0, 0, MobiusTexW, MobiusTexH);
                    }
                    BitmapData bd = bmp.LockBits(new Rectangle(0, 0, MobiusTexW, MobiusTexH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try { Marshal.Copy(bd.Scan0, _mobCoverRgb, 0, _mobCoverRgb.Length); }
                    finally { bmp.UnlockBits(bd); }
                }
                for (int i = 0; i < _mobCoverRgb.Length; i++)
                {
                    int p = _mobCoverRgb[i];
                    Color v = VividMobiusColor(Color.FromArgb(255, (p >> 16) & 255, (p >> 8) & 255, p & 255));
                    _mobCoverRgb[i] = (v.R << 16) | (v.G << 8) | v.B;
                }
                _mobCoverSrc = cover;
                return true;
            }
            catch
            {
                _mobCoverSrc = null;
                return false;
            }
        }

        private void BuildMobiusTexture(Image cover, Color accent, Color accent2)
        {
            _mobTexInit = true;
            _mobTexSrc = cover;
            InitMobiusPattern();
            if (_mobTexRgb == null) _mobTexRgb = new int[MobiusTexW * MobiusTexH];
            int[] coverRgb = EnsureMobiusCoverCache(cover) ? _mobCoverRgb : null;
            int ar = accent.R, ag = accent.G, ab = accent.B;
            int br = accent2.R, bg = accent2.G, bb = accent2.B;
            for (int iu = 0; iu < MobiusTexW; iu++)
            {
                float phase = (iu + 0.5f) / MobiusTexW * 3f * 6.2831853f;
                float grad = 0.5f + 0.5f * (float)Math.Sin(phase);
                int bcr = (int)(ar + (br - ar) * grad);
                int bcg = (int)(ag + (bg - ag) * grad);
                int bcb = (int)(ab + (bb - ab) * grad);
                int off = iu * MobiusTexH;
                for (int iv = 0; iv < MobiusTexH; iv++)
                {
                    int r = bcr, g = bcg, b = bcb;
                    if (coverRgb != null)
                    {
                        int p = coverRgb[off + iv];
                        int cr = (p >> 16) & 255, cg = (p >> 8) & 255, cb = p & 255;
                        r = (int)(r + (cr - r) * 0.30f);
                        g = (int)(g + (cg - g) * 0.30f);
                        b = (int)(b + (cb - b) * 0.30f);
                    }
                    float shade = _mobShade[iv];
                    float fm = _mobFilamentMix[iv];
                    r = Clamp255((int)(r * shade));
                    g = Clamp255((int)(g * shade));
                    b = Clamp255((int)(b * shade));
                    r = Clamp255((int)(r + (224 - r) * fm));
                    g = Clamp255((int)(g + (249 - g) * fm));
                    b = Clamp255((int)(b + (255 - b) * fm));
                    _mobTexRgb[off + iv] = (r << 16) | (g << 8) | b;
                }
            }
        }

        private void DrawMobiusBackground(Graphics g, int w, int h, VizFrame f, Color accent, Color accent2, float cx, float cy, float S)
        {
            // 三枚大范围柔光原来每帧要在 GDI+ 里做 3 次全屏级半透明缩放绘制（实测 8~10ms/帧，
            // 是老双核上莫比乌斯环最贵的一项）。底色氛围已经由 GetAtmospherePixels 缓存提供，
            // 环体周围的高光由 DrawMobiusBloom 负责，这里只保留轻盈的星点层。
            for (int layer = 0; layer < 2; layer++)
            {
                Color dotCol = WithAlpha(Mix(accent, Color.White, layer == 0 ? 0.35f : 0.72f), layer == 0 ? 26 : 78);
                SolidBrush brush = BrushOf(dotCol);
                int count = layer == 0 ? 120 : 64;
                for (int i = 0; i < count; i++)
                {
                    int seed = i + layer * 307 + 1201;
                    float dx = H01(seed * 71 + 3) * w;
                    float dy = (H01(seed * 83 + 7) + f.Time * (0.0012f + layer * 0.0016f)) % 1f * h;
                    float drift = (float)Math.Sin(f.Time * 0.12f + i * 0.7f) * (6f + layer * 5f);
                    float r = 0.4f + H01(seed * 97) * (0.6f + layer * 0.5f) + f.Treble * 0.4f;
                    g.FillEllipse(brush, dx + drift - r, dy - r, r * 2f, r * 2f);
                }
            }
        }

        private void RenderMobius(int w, int h, VizFrame f, float cx, float cy, float S,
            float pulseAge, float impact, float beat, Color accent, Color accent2)
        {
            const int NU = MobiusNU;
            const int NV = MobiusNV;
            const int stride = NU + 1;
            const float TwoPi = 6.2831853f;

            float t = f.Time;
            float spin = _mobSpin;
            float tilt = _mobTilt;
            const float roll = MobiusRoll;
            float energy = Clamp01(f.Energy);
            float bass = Clamp01(f.Bass);
            // 节拍驱动：鼓点到来时环带变宽、半径向外弹、并叠加一圈沿环传播的波纹。
            float halfW = 0.28f * (1f + 0.08f * (float)Math.Sin(t * 0.63f) + 0.14f * energy + 0.17f * beat);
            float radius = 1f + 0.05f * bass + 0.04f * impact + 0.075f * beat;
            const float camDist = 3.6f;

            float ca = (float)Math.Cos(spin), sa = (float)Math.Sin(spin);
            float ct = (float)Math.Cos(tilt), st = (float)Math.Sin(tilt);
            float cr = (float)Math.Cos(roll), sr = (float)Math.Sin(roll);

            for (int iu = 0; iu <= NU; iu++)
            {
                float u = iu == NU ? TwoPi : iu * (TwoPi / NU);
                float half = u * 0.5f;
                float cosu = (float)Math.Cos(u), sinu = (float)Math.Sin(u);
                float cosh = (float)Math.Cos(half), sinh = (float)Math.Sin(half);

                float bandPos = (iu % NU) / (float)NU * 7f;
                int band = Math.Min(6, (int)bandPos);
                float level = Lerp(_bands[band], _bands[band + 1], bandPos - band);
                float wave = (0.025f + 0.07f * energy) * (float)Math.Sin(u * 3f - t * 1.75f) * (0.35f + level);
                wave += impact * 0.05f * (float)Math.Sin(u * 2f + pulseAge * 9.5f);
                wave += beat * 0.085f * (float)Math.Sin(u * 4f + t * 3.2f);

                for (int iv = 0; iv <= NV; iv++)
                {
                    float v = iv / (float)NV * 2f - 1f;
                    float r = (1f + v * halfW * cosh) * radius + wave;
                    float x = r * cosu;
                    float y = r * sinu;
                    float z = v * halfW * sinh;

                    float x1 = x * ca - y * sa;
                    float y1 = x * sa + y * ca;
                    float z1 = z;

                    float y2 = y1 * ct - z1 * st;
                    float z2 = y1 * st + z1 * ct;
                    float x2 = x1;

                    float x3 = x2 * cr - y2 * sr;
                    float y3 = x2 * sr + y2 * cr;
                    float z3 = z2;

                    float persp = camDist / (camDist - z3);
                    int idx = iv * stride + iu;
                    _mobX[idx] = cx + x3 * persp * S;
                    _mobY[idx] = cy + y3 * persp * S;
                    _mobDepth[idx] = z3;
                    _mobU[idx] = u / TwoPi * 3f;          // 三份封面首尾循环，长宽比 1:1
                    _mobV[idx] = iv / (float)NV;

                    // 解析法线（局部空间），再用同样的旋转矩阵转到视图空间
                    float dux = -v * halfW * 0.5f * sinh * cosu - r * sinu;
                    float duy = -v * halfW * 0.5f * sinh * sinu + r * cosu;
                    float duz = v * halfW * 0.5f * cosh;
                    float dvx = halfW * cosh * cosu;
                    float dvy = halfW * cosh * sinu;
                    float dvz = halfW * sinh;
                    float nx = duy * dvz - duz * dvy;
                    float ny = duz * dvx - dux * dvz;
                    float nz = dux * dvy - duy * dvx;
                    float nl = 1f / (float)Math.Sqrt(nx * nx + ny * ny + nz * nz + 1e-9f);
                    nx *= nl; ny *= nl; nz *= nl;

                    float n1x = nx * ca - ny * sa;
                    float n1y = nx * sa + ny * ca;
                    float n1z = nz;
                    float n2y = n1y * ct - n1z * st;
                    float n2z = n1y * st + n1z * ct;
                    float n2x = n1x;
                    _mobNx[idx] = n2x * cr - n2y * sr;
                    _mobNy[idx] = n2x * sr + n2y * cr;
                    _mobNz[idx] = n2z;
                }
            }

            int qn = 0;
            for (int iu = 0; iu < NU; iu++)
            {
                for (int iv = 0; iv < NV; iv++)
                {
                    int i00 = iv * stride + iu;
                    int i10 = i00 + 1;
                    int i01 = i00 + stride;
                    int i11 = i01 + 1;
                    _mobQuads[qn++] = new MobiusQuad
                    {
                        U = iu,
                        V = iv,
                        Depth = (_mobDepth[i00] + _mobDepth[i10] + _mobDepth[i01] + _mobDepth[i11]) * 0.25f
                    };
                }
            }
            Array.Sort(_mobQuads, MobiusQuadComparison);

            // 光照方向（左上前）与半程向量（Blinn-Phong 高光）
            const float lx = -0.40f, ly = -0.50f, lz = 0.76f;
            const float hx = -0.214f, hy = -0.267f, hz = 0.940f;
            float lightAngle = (t * 0.85f) % TwoPi;
            float lightAngle2 = TwoPi - (t * 0.50f) % TwoPi;

            int[] px = _mobiusPixels;
            Color edgeBase = Mix(accent, Color.White, 0.62f);

            for (int q = 0; q < qn; q++)
            {
                MobiusQuad quad = _mobQuads[q];
                int iu = quad.U;
                int iv = quad.V;
                int i00 = iv * stride + iu;
                int i10 = i00 + 1;
                int i01 = i00 + stride;
                int i11 = i01 + 1;

                float x0 = _mobX[i00], y0 = _mobY[i00];
                float x1 = _mobX[i10], y1 = _mobY[i10];
                float x2 = _mobX[i11], y2 = _mobY[i11];
                float x3 = _mobX[i01], y3 = _mobY[i01];

                float nx = _mobNx[i00] + _mobNx[i10] + _mobNx[i01] + _mobNx[i11];
                float ny = _mobNy[i00] + _mobNy[i10] + _mobNy[i01] + _mobNy[i11];
                float nz = _mobNz[i00] + _mobNz[i10] + _mobNz[i01] + _mobNz[i11];
                float nl = 1f / (float)Math.Sqrt(nx * nx + ny * ny + nz * nz + 1e-9f);
                nx *= nl; ny *= nl; nz *= nl;

                float lam = Math.Abs(nx * lx + ny * ly + nz * lz);
                float hdot = Math.Abs(nx * hx + ny * hy + nz * hz);
                float sp = hdot * hdot;
                sp *= sp; sp *= sp; sp *= sp;    // hdot^16

                float angle = (iu + 0.5f) * (TwoPi / NU);
                float du = angle - lightAngle;
                if (du > Math.PI) du -= TwoPi; else if (du < -Math.PI) du += TwoPi;
                float beam = (float)Math.Exp(-(du * du) * 3.2f);
                float du2 = angle - lightAngle2;
                if (du2 > Math.PI) du2 -= TwoPi; else if (du2 < -Math.PI) du2 += TwoPi;
                float beam2 = (float)Math.Exp(-(du2 * du2) * 6.0f) * 0.40f;
                if (beam2 > beam) beam = beam2;

                float edge = (iv == 0 || iv == NV - 1) ? 1.08f : 1f;
                float lit = (0.28f + 0.82f * lam) * edge;
                float glow = beam * (0.18f + 0.12f * bass) + impact * 0.16f;
                float fog = 0.58f + 0.42f * Clamp01((quad.Depth + 1.38f) / 2.76f);
                float br = (lit + glow) * fog;
                if (br > 1.06f) br = 1.06f;

                float mixAcc = Clamp01(0.06f + 0.20f * (1f - lam) + beam * 0.24f);
                float white = 255f * sp * 0.18f * fog + beam * 24f * fog;

                FillMobiusQuadSmooth(px, w, h,
                    x0, y0, _mobU[i00], _mobV[i00],
                    x1, y1, _mobU[i10], _mobV[i10],
                    x2, y2, _mobU[i11], _mobV[i11],
                    x3, y3, _mobU[i01], _mobV[i01],
                    br, mixAcc, accent.R, accent.G, accent.B, white, 246);

                // 扭曲骨架：每隔几段画一条淡淡的横肋
                if (iv == 0 && (iu % 8) == 0)
                {
                    int iTop = iu;
                    int iBot = NV * stride + iu;
                    float ra = (float)(0.14f + 0.30f * beam) * fog;
                    DrawMobiusLine(px, w, h, _mobX[iTop], _mobY[iTop], _mobX[iBot], _mobY[iBot],
                        edgeBase.R, edgeBase.G, edgeBase.B, ra * 130f);
                }

                // 带缘描边：让环的扭转轮廓更清晰
                if (iv == 0 || iv == NV - 1)
                {
                    int row = iv == 0 ? 0 : NV;
                    int ia = row * stride + iu;
                    int ib = ia + 1;
                    float edgeLit = 0.40f + 0.55f * beam + 0.30f * impact + 0.20f * bass;
                    if (edgeLit > 1.20f) edgeLit = 1.20f;
                    int ea = (int)(205f * edgeLit * fog);
                    int er = edgeBase.R + (int)(beam * 46f);
                    int eg = edgeBase.G + (int)(beam * 46f);
                    int eb = edgeBase.B + (int)(beam * 46f);
                    if (er > 255) er = 255;
                    if (eg > 255) eg = 255;
                    if (eb > 255) eb = 255;
                    DrawMobiusLine(px, w, h, _mobX[ia], _mobY[ia], _mobX[ib], _mobY[ib], er, eg, eb, ea);
                }
            }
        }

        private static void BlendMobiusPixel(int[] px, int w, int h, int x, int y, int r, int g, int b, float a)
        {
            if (a <= 0.5f || x < 0 || y < 0 || x >= w || y >= h) return;
            int ai = (int)(a + 0.5f);
            if (ai > 255) ai = 255;
            int idx = y * w + x;
            int dst = px[idx];
            int dr = (dst >> 16) & 255;
            int dg = (dst >> 8) & 255;
            int db = dst & 255;
            int inv = 255 - ai;
            int nr = (r * ai + dr * inv + 127) / 255;
            int ng = (g * ai + dg * inv + 127) / 255;
            int nb = (b * ai + db * inv + 127) / 255;
            px[idx] = unchecked((int)0xFF000000) | (nr << 16) | (ng << 8) | nb;
        }

        private static void IntersectMobiusEdge(float ax, float ay, float au, float av,
            float bx, float by, float bu, float bv, float yc,
            ref float minX, ref float maxX, ref float minU, ref float maxU, ref float minV, ref float maxV, ref int count)
        {
            if ((ay <= yc && by > yc) || (by <= yc && ay > yc))
            {
                float t = (yc - ay) / (by - ay);
                float x = ax + (bx - ax) * t;
                float u = au + (bu - au) * t;
                float v = av + (bv - av) * t;
                if (x < minX) { minX = x; minU = u; minV = v; }
                if (x > maxX) { maxX = x; maxU = u; maxV = v; }
                count++;
            }
        }

        private void FillMobiusQuadSmooth(int[] px, int w, int h,
            float x0, float y0, float u0, float v0,
            float x1, float y1, float u1, float v1,
            float x2, float y2, float u2, float v2,
            float x3, float y3, float u3, float v3,
            float br, float mixAcc, int ar, int ag, int ab, float white, int alpha)
        {
            float minYf = Math.Min(Math.Min(y0, y1), Math.Min(y2, y3));
            float maxYf = Math.Max(Math.Max(y0, y1), Math.Max(y2, y3));
            int minY = (int)Math.Floor(minYf), maxY = (int)Math.Ceiling(maxYf);
            if (minY < 0) minY = 0;
            if (maxY >= h) maxY = h - 1;
            if (minY > maxY) return;
            int invA = 255 - alpha;
            float invMix = 1f - mixAcc;
            // 预先把颜色混合系数折叠进采样后的线性变换，省掉每像素 3 次乘法。
            float kR = invMix * br;
            float baseR = ar * mixAcc * br + white;
            float baseG = ag * mixAcc * br + white;
            float baseB = ab * mixAcc * br + white;
            int[] tex = _mobTexRgb;
            const int TW = MobiusTexW;
            const int TH = MobiusTexH;

            for (int y = minY; y <= maxY; y++)
            {
                float yc = y + 0.5f;
                float minX = float.MaxValue, maxX = float.MinValue;
                float minU = 0f, maxU = 0f, minV = 0f, maxV = 0f;
                int count = 0;
                IntersectMobiusEdge(x0, y0, u0, v0, x1, y1, u1, v1, yc, ref minX, ref maxX, ref minU, ref maxU, ref minV, ref maxV, ref count);
                IntersectMobiusEdge(x1, y1, u1, v1, x2, y2, u2, v2, yc, ref minX, ref maxX, ref minU, ref maxU, ref minV, ref maxV, ref count);
                IntersectMobiusEdge(x2, y2, u2, v2, x3, y3, u3, v3, yc, ref minX, ref maxX, ref minU, ref maxU, ref minV, ref maxV, ref count);
                IntersectMobiusEdge(x3, y3, u3, v3, x0, y0, u0, v0, yc, ref minX, ref maxX, ref minU, ref maxU, ref minV, ref maxV, ref count);
                if (count < 2) continue;
                int sx0 = (int)Math.Ceiling(minX - 0.5f);
                int sx1 = (int)Math.Ceiling(maxX - 0.5f) - 1;
                if (sx0 < 0) sx0 = 0;
                if (sx1 >= w) sx1 = w - 1;
                if (sx0 > sx1) continue;
                float dx = sx1 - sx0 + 1f;
                if (dx < 1f) dx = 1f;
                float du = (maxU - minU) / dx;
                float dv = (maxV - minV) / dx;
                float u = minU + du * (sx0 - (minX - 0.5f));
                float v = minV + dv * (sx0 - (minX - 0.5f));
                int off = y * w;
                for (int x = sx0; x <= sx1; x++, u += du, v += dv)
                {
                    // u 恒在 [0,3] 内，v 已夹到 [0,1]：用截断代替 Math.Floor，并把双线性权重改成
                    // 0..256 的整数权重，避免旧双核 CPU 上每像素大量浮点运算与 Math.Floor 调用。
                    float fu = u - (int)u;
                    float fv = v < 0f ? 0f : (v > 1f ? 1f : v);
                    float txf = fu * TW - 0.5f;
                    float tyf = fv * TH - 0.5f;
                    int ix = (int)txf;
                    int iy = (int)tyf;
                    if (txf < 0f) ix--;
                    if (tyf < 0f) iy--;
                    float fx = txf - ix;
                    float fy = tyf - iy;
                    if (ix < 0) ix = 0; else if (ix > TW - 2) ix = TW - 2;
                    if (iy < 0) iy = 0; else if (iy > TH - 2) iy = TH - 2;
                    int fxq = (int)(fx * 256f);
                    int fyq = (int)(fy * 256f);
                    int w00 = (256 - fxq) * (256 - fyq);
                    int w10 = fxq * (256 - fyq);
                    int w01 = (256 - fxq) * fyq;
                    int w11 = fxq * fyq;
                    int rowA = iy * TW + ix;
                    int rowB = rowA + TW;
                    int p00 = tex[rowA];
                    int p10 = tex[rowA + 1];
                    int p01 = tex[rowB];
                    int p11 = tex[rowB + 1];
                    int tr = (((p00 >> 16) & 255) * w00 + ((p10 >> 16) & 255) * w10
                        + ((p01 >> 16) & 255) * w01 + ((p11 >> 16) & 255) * w11) >> 16;
                    int tg = (((p00 >> 8) & 255) * w00 + ((p10 >> 8) & 255) * w10
                        + ((p01 >> 8) & 255) * w01 + ((p11 >> 8) & 255) * w11) >> 16;
                    int tb = ((p00 & 255) * w00 + (p10 & 255) * w10
                        + (p01 & 255) * w01 + (p11 & 255) * w11) >> 16;
                    int rr = (int)(tr * kR + baseR);
                    int gg = (int)(tg * kR + baseG);
                    int bb = (int)(tb * kR + baseB);
                    if (rr > 255) rr = 255;
                    if (gg > 255) gg = 255;
                    if (bb > 255) bb = 255;
                    int idx = off + x;
                    int dst = px[idx];
                    int dr = (dst >> 16) & 255;
                    int dg = (dst >> 8) & 255;
                    int db = dst & 255;
                    int nr = (rr * alpha + dr * invA + 127) / 255;
                    int ng = (gg * alpha + dg * invA + 127) / 255;
                    int nb = (bb * alpha + db * invA + 127) / 255;
                    px[idx] = unchecked((int)0xFF000000) | (nr << 16) | (ng << 8) | nb;
                }
            }
        }

        private static void DrawMobiusLine(int[] px, int w, int h,
            float x0, float y0, float x1, float y1, int r, int g, int b, float alpha)
        {
            if (alpha <= 0.5f) return;
            bool steep = Math.Abs(y1 - y0) > Math.Abs(x1 - x0);
            if (steep)
            {
                float t = x0; x0 = y0; y0 = t;
                t = x1; x1 = y1; y1 = t;
            }
            if (x0 > x1)
            {
                float t = x0; x0 = x1; x1 = t;
                t = y0; y0 = y1; y1 = t;
            }
            float dx = x1 - x0, dy = y1 - y0;
            if (dx < 0.001f)
            {
                if (steep) BlendMobiusPixel(px, w, h, (int)Math.Round(y0), (int)Math.Round(x0), r, g, b, alpha);
                else BlendMobiusPixel(px, w, h, (int)Math.Round(x0), (int)Math.Round(y0), r, g, b, alpha);
                return;
            }
            float grad = dy / dx;
            int xs = (int)Math.Round(x0), xe = (int)Math.Round(x1);
            float y = y0 + grad * (xs - x0);
            for (int x = xs; x <= xe; x++, y += grad)
            {
                int iy = (int)Math.Floor(y);
                float f = y - iy;
                if (steep)
                {
                    BlendMobiusPixel(px, w, h, iy, x, r, g, b, alpha * (1f - f));
                    BlendMobiusPixel(px, w, h, iy + 1, x, r, g, b, alpha * f);
                }
                else
                {
                    BlendMobiusPixel(px, w, h, x, iy, r, g, b, alpha * (1f - f));
                    BlendMobiusPixel(px, w, h, x, iy + 1, r, g, b, alpha * f);
                }
            }
        }

        private void DrawMobiusBloom(Graphics g, VizFrame f, Color accent, Color accent2, float S, float beat)
        {
            beat = Clamp01(beat);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int haloAlpha = Clamp255((int)(26 + 46 * beat));
            int softAlpha = Clamp255((int)(62 + 62 * beat));
            int coreAlpha = Clamp255((int)(154 + 86 * beat));
            float haloW = Math.Max(3f, S * 0.032f * (1f + 0.95f * beat));
            float softW = Math.Max(1.6f, S * 0.011f * (1f + 0.70f * beat));
            float coreW = Math.Max(0.75f, S * 0.0035f * (1f + 0.85f * beat));
            for (int row = 0; row <= MobiusNV; row += MobiusNV)
            {
                PointF[] edge = new PointF[MobiusNU + 1];
                for (int i = 0; i <= MobiusNU; i++)
                {
                    int idx = row * (MobiusNU + 1) + i;
                    edge[i] = new PointF(_mobX[idx], _mobY[idx]);
                }
                Color glowColor = row == 0 ? accent : accent2;
                using (Pen halo = new Pen(Color.FromArgb(haloAlpha, glowColor), haloW))
                using (Pen soft = new Pen(Color.FromArgb(softAlpha, Mix(glowColor, Color.White, 0.20f + 0.18f * beat)), softW))
                using (Pen core = new Pen(Color.FromArgb(coreAlpha, Mix(glowColor, Color.White, 0.58f + 0.20f * beat)), coreW))
                {
                    halo.StartCap = soft.StartCap = core.StartCap = LineCap.Round;
                    halo.EndCap = soft.EndCap = core.EndCap = LineCap.Round;
                    g.DrawLines(halo, edge);
                    g.DrawLines(soft, edge);
                    g.DrawLines(core, edge);
                }
            }

            float a = f.Time * 0.72f;
            float u = (a % 6.2831853f + 6.2831853f) % 6.2831853f;
            int iu = Math.Min(MobiusNU - 1, (int)(u / 6.2831853f * MobiusNU));
            float k = u / 6.2831853f * MobiusNU - iu;
            int ia = iu, ib = iu + 1;
            float x = Lerp(_mobX[ia], _mobX[ib], k);
            float y = Lerp(_mobY[ia], _mobY[ib], k);
            float r = 2.2f + f.Bass * 1.6f + beat * 2.2f;
            Glow(g, x, y, 26f + f.Bass * 12f + beat * 26f, accent, Clamp255((int)(90 + 60 * beat)));
            using (SolidBrush b = new SolidBrush(Color.FromArgb(235, 238, 253, 255)))
                g.FillEllipse(b, x - r, y - r, r * 2f, r * 2f);
        }

        private void PaintMobius(Graphics g, int w, int h, VizFrame f)
        {
            Color rawTint = f.Tint;
            int colorRange = Math.Max(rawTint.R, Math.Max(rawTint.G, rawTint.B)) - Math.Min(rawTint.R, Math.Min(rawTint.G, rawTint.B));
            Color coverMain = VividMobiusColor(colorRange < 30 ? Color.FromArgb(82, 221, 255) : rawTint);
            int vividRange = Math.Max(coverMain.R, Math.Max(coverMain.G, coverMain.B)) - Math.Min(coverMain.R, Math.Min(coverMain.G, coverMain.B));
            if (vividRange < 34) coverMain = Color.FromArgb(82, 221, 255);

            float pulseAge = Math.Max(0f, f.Time - _pulseAt);
            float impact = (float)Math.Exp(-pulseAge * 4.0f);
            // 节拍包络：MuseViz 用低频跳变 + 上升沿检测出的鼓点包络，比只跟 f.Beat 更稳更明显。
            float beat = Clamp01(Math.Max(_beatEnv, f.Beat * 0.55f));
            // 节奏强度：整体能量 + 低频 + 鼓点脉冲共同驱动配色，强度越高封面主色占比越大、越亮。
            float rhythm = Clamp01(0.06f + 0.34f * Clamp01(f.Energy) + 0.18f * Clamp01(f.Bass)
                + 0.08f * Clamp01(f.Treble) + 0.26f * impact + 0.42f * beat);
            Color cool = Color.FromArgb(82, 221, 255);
            Color violet = Color.FromArgb(170, 82, 255);
            Color coverSecond = ShiftMobiusHue(coverMain, 42f);
            Color accent = Mix(cool, coverMain, 0.18f + 0.72f * rhythm);
            Color accent2 = Mix(violet, coverSecond, 0.20f + 0.66f * rhythm);
            accent = ScaleMobiusColor(accent, 0.88f + 0.30f * rhythm);
            accent2 = ScaleMobiusColor(accent2, 0.86f + 0.24f * rhythm);

            float cx = w * 0.52f;
            float cy = h * 0.53f;
            float S = Math.Min(w * 0.215f, h * 0.262f) * _mobZoom * (1f + 0.045f * beat);

            EnsureMobiusCanvas(w, h);
            Color atmoTint = Mix(coverMain, violet, 0.38f);
            int[] atmo = GetAtmospherePixels(w, h, atmoTint, f.Energy * 0.62f);
            CopyAtmosphereToMobius(atmo, w, h);
            using (Graphics cg = Graphics.FromImage(_mobiusCanvas))
            {
                cg.SmoothingMode = SmoothingMode.AntiAlias;
                cg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                cg.InterpolationMode = InterpolationMode.Bilinear;
                cg.PixelOffsetMode = PixelOffsetMode.None;
                cg.CompositingQuality = CompositingQuality.HighSpeed;
                DrawMobiusBackground(cg, w, h, f, accent, accent2, cx, cy, S);
            }

            int texKey = accent.ToArgb() ^ (accent2.ToArgb() * 397);
            if (!_mobTexInit || !object.ReferenceEquals(_mobTexSrc, f.Cover) || _mobTexKey != texKey)
            {
                BuildMobiusTexture(f.Cover, accent, accent2);
                _mobTexKey = texKey;
            }

            Rectangle rect = new Rectangle(0, 0, w, h);
            BitmapData bd = _mobiusCanvas.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            try
            {
                Marshal.Copy(bd.Scan0, _mobiusPixels, 0, _mobiusPixels.Length);
                RenderMobius(w, h, f, cx, cy, S, pulseAge, impact, beat, accent, accent2);
                Marshal.Copy(_mobiusPixels, 0, bd.Scan0, _mobiusPixels.Length);
            }
            finally { _mobiusCanvas.UnlockBits(bd); }

            using (Graphics cg = Graphics.FromImage(_mobiusCanvas))
                DrawMobiusBloom(cg, f, accent, accent2, S, beat);

            g.DrawImageUnscaled(_mobiusCanvas, 0, 0);

            PaintSignature(g, w, "03", "MÖBIUS LOOP", "莫比乌斯环", accent);
            PaintSongCaption(g, w, f);
            PaintMobiusLyrics(g, w, h, f, accent);
        }

        private void PaintMobiusLyrics(Graphics g, int w, int h, VizFrame f, Color accent)
        {
            Color lc = f.LyricColor;
            Color lh = f.LyricHiColor;
            Color neighborCol = Mix(lc, Color.White, 0.42f);
            Color transCol = Mix(lc, Color.White, 0.50f);
            if (_displayIndex >= 0 && LyricAt(_displayIndex).Length > 0)
            {
                string current = LyricAt(_displayIndex);
                // 最多 3 行、宽度放宽到 64%：长句自动缩字号/折行完整显示，绝不截断。
                BuildWrap(g, w, h, current, 3, Math.Min(36f, h * 0.062f), 0.64f);
                Font ft = F(_wrapFontSize, FontStyle.Bold);
                float totalH = _wrapped.Count * _wrapLineHeight;
                float topMargin = h * 0.135f;
                float centerY = topMargin + totalH * 0.5f;
                float delta = LyricOffset(_displayIndex);
                float activeW = LyricActiveWeight();
                bool hasTr = LyricTranslation(_displayIndex).Length > 0;
                float lineStep = Math.Max(totalH * 0.78f + (hasTr ? 20f : 0f), Math.Min(58f, h * 0.095f));
                float activeCenter = centerY + delta * lineStep;
                float startY = activeCenter - totalH * 0.5f;
                // 当前句（含多行）整体落在下方歌词安全区，避免顶进签名/右上歌名。
                float minStart = topMargin;
                if (startY < minStart)
                {
                    centerY += minStart - startY;
                    activeCenter = centerY + delta * lineStep;
                    startY = activeCenter - totalH * 0.5f;
                }

                var clipState = g.Save();
                float clipBottom = Math.Min(h * 0.46f, Math.Max(h * 0.40f, topMargin + totalH + 40f + h * 0.09f));
                g.SetClip(new RectangleF(0, 0, w, clipBottom), CombineMode.Intersect);

                Glow(g, w * 0.5f, activeCenter, Math.Min(w * 0.30f, h * 0.34f), Color.Black, 128);

                float nearFont = Math.Max(13f, _wrapFontSize * 0.54f);
                float farFont = Math.Max(10f, _wrapFontSize * 0.41f);
                // 顶部区域只有约 1 行高，落在顶边/右上歌名高度上的前后句直接不画，避免重叠。
                float neighborMinY = topMargin - h * 0.018f;
                float ny;
                ny = centerY + LyricOffset(_displayIndex - 2) * lineStep;
                if (ny >= neighborMinY) DrawScrollNeighbor(g, w, _displayIndex - 2, ny,
                    farFont, w * 0.50f, 34, neighborCol, true);
                ny = centerY + LyricOffset(_displayIndex + 2) * lineStep;
                if (ny >= neighborMinY) DrawScrollNeighbor(g, w, _displayIndex + 2, ny,
                    farFont, w * 0.50f, 34, neighborCol, true);
                ny = centerY + LyricOffset(_displayIndex - 1) * lineStep;
                if (ny >= neighborMinY) DrawScrollNeighbor(g, w, _displayIndex - 1, ny,
                    nearFont, w * 0.56f, 68, neighborCol, true);
                ny = centerY + LyricOffset(_displayIndex + 1) * lineStep;
                if (ny >= neighborMinY) DrawScrollNeighbor(g, w, _displayIndex + 1, ny,
                    nearFont, w * 0.56f, 68, neighborCol, true);

                int activeAlpha = (int)(255 * activeW);
                if (activeAlpha > 4)
                {
                    float done = _lyricProgress * Math.Max(1, current.Length);
                    int shadowAlpha = (int)(210 * activeW);
                    for (int i = 0; i < _wrapped.Count; i++)
                    {
                        WrapLine line = _wrapped[i];
                        float x = (w - TW(g, line.Text, ft)) * 0.5f;
                        float y = startY + i * _wrapLineHeight;
                        using (var shadow = new SolidBrush(Color.FromArgb(shadowAlpha, 0, 0, 0)))
                            g.DrawString(line.Text, ft, shadow, x + 1.5f, y + 2.5f, SF);
                        float p = line.Text.Length == 0 ? 0f : Clamp01((done - line.Start) / line.Text.Length);
                        DrawKaraokeLine(g, x, y, line.Text, ft, p, lc, lh, activeAlpha, 0.70f);
                    }
                    DrawTranslation(g, w, _displayIndex, startY + totalH + 5f, 14.5f, true, activeW, transCol);
                }
                g.Restore(clipState);
            }
            else
            {
                string title = _lyricSong == null ? "让音乐沿无限之环流动" : (_lyricSong.Name ?? "");
                Font ft = F(22f, FontStyle.Bold);
                title = FitPreview(g, title, ft, w * 0.56f);
                Glow(g, w * 0.5f, h * 0.13f, w * 0.24f, Color.Black, 108);
                using (var br = new SolidBrush(Color.FromArgb(220, Mix(lc, Color.White, 0.35f))))
                    g.DrawString(title, ft, br, (w - TW(g, title, ft)) * 0.5f, h * 0.10f, SF);
            }
        }
    }
}