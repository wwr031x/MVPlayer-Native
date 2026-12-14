// ---------------------------------------------------------------
// 花火聚字 stage-hanabi：夜空烟花 + 粒子聚合歌词。
// 有词：当前句采样成点阵，烟花粒子弹簧聚合，已唱点亮；切句炸开重聚。
// 无词：纯烟花秀。粒子用小矩形批量绘制，爆炸粒子按 alpha 分档缓存画刷。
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
        // 聚字粒子
        private sealed class GlyphP
        {
            public float X, Y, Vx, Vy, Tx, Ty;
        }
        private GlyphP[] _glyph;
        private float[] _glyphPx;   // 相对文字左的 x（用于进度判定）
        private float _glyphW, _glyphH;
        private string _glyphKey = "";
        private int _lastGlyphIdx = -999;

        // 粒子批量像素画布（粒子飞入时可能在全屏，故按整屏分配）
        private Bitmap _glyphCanvas;
        private byte[] _glyphBuf;
        private int _gcW, _gcH, _gcStride;

        // 烟花
        private sealed class Rocket
        {
            public float X, Y, Vy, TargetY;
            public Color C;
        }
        private sealed class Spark
        {
            public float X, Y, Vx, Vy, Life, MaxLife, Size;
            public Color C;
        }
        private readonly List<Rocket> _rockets = new List<Rocket>();
        private readonly List<Spark> _sparks = new List<Spark>();
        private float _nextLaunch = 0.4f;
        private float _lastBeat;
        private float _hanabiLastT;

        // 城市剪影 / 星 / 烘焙夜空
        private Bitmap _city;
        private Bitmap _skyFull;
        private string _skyKey = "";
        private int _cityW, _cityH;
        private float[] _hStarX, _hStarY, _hStarR, _hStarPh;
        private int _hStarW, _hStarH;

        private readonly Dictionary<int, SolidBrush> _fxBrushes = new Dictionary<int, SolidBrush>();

        private void DisposeHanabiCache()
        {
            if (_city != null) { _city.Dispose(); _city = null; }
            if (_skyFull != null) { _skyFull.Dispose(); _skyFull = null; }
            _skyKey = "";
            foreach (KeyValuePair<int, SolidBrush> kv in _fxBrushes)
            {
                try { kv.Value.Dispose(); } catch { }
            }
            _fxBrushes.Clear();
            _glyph = null;
            _glyphPx = null;
            _glyphKey = "";
            if (_glyphCanvas != null) { _glyphCanvas.Dispose(); _glyphCanvas = null; }
            _glyphBuf = null;
            _gcW = _gcH = 0;
            _rockets.Clear();
            _sparks.Clear();
        }

        private void PaintHanabi(Graphics g, int w, int h, VizFrame f, Song song, int idx,
            float prog, float enter, bool playing, Color tint)
        {
            float time = f.Time;
            float dt = (float)(_sw.Elapsed.TotalSeconds - _hanabiLastT);
            _hanabiLastT = (float)_sw.Elapsed.TotalSeconds;
            if (dt < 0f || dt > 0.08f) dt = 0.016f;

            PaintNightSky(g, w, h, time, tint);

            CurLine cur = null;
            if (idx >= 0)
            {
                cur = BuildCur(g, w, w * 0.82f, 1,
                    new float[] { 44f, 40f, 36f, 32f, 28f, 25f, 22f }, idx);
            }

            bool hasLyric = cur != null && cur.Lines != null && cur.Lines.Count > 0;

            // 烟花调度（有词时更克制、集中在上方，避免抢字）
            _nextLaunch -= dt;
            if (_nextLaunch <= 0f)
            {
                LaunchRocket(w, h, tint, hasLyric);
                _nextLaunch = hasLyric
                    ? 1.25f + (float)Rng.NextDouble() * 1.4f
                    : 0.45f + (float)Rng.NextDouble() * 0.5f;
            }
            if (f.Beat > 0.62f && _lastBeat <= 0.62f && _sparks.Count < 260)
                LaunchRocket(w, h, tint, hasLyric);
            _lastBeat = f.Beat;

            UpdateFireworks(dt, w, h, tint);
            DrawFireworks(g, hasLyric ? 0.42f : 1f);

            DrawTitleCenter(g, w, song, tint, (int)(210 * enter), 44f);

            if (hasLyric)
            {
                float lyricTop = h * 0.50f;
                EnsureGlyph(cur, w, h, lyricTop, idx);
                UpdateGlyph(dt, prog, f, tint, enter);
                EnsureGlyphCanvas(w, h);
                DrawGlyph(g, prog, f, tint, enter, w, h);

                if (cur.HasTrans)
                    DrawTransCenter(g, w, cur, lyricTop + cur.Size * 1.55f,
                        (int)(170 * enter), tint);
            }
            else
            {
                DrawEmptyCenter(g, w, h, song, song == null ? "" : (song.LyricText ?? ""),
                    playing, time, 0.47f, (int)(165 * enter));
            }
        }

        // ============================================================
        // 夜空 / 城市 / 星
        // ============================================================
        private void PaintNightSky(Graphics g, int w, int h, float time, Color tint)
        {
            // 渐变 / 地平线光 / 城市剪影烘焙为整屏位图
            EnsureSkyFull(w, h, tint);
            if (_skyFull != null)
                g.DrawImage(_skyFull, 0, 0, w, h);

            // 星点闪烁保留逐帧（数量少，开销低）
            InitHStars(w, h);
            for (int i = 0; i < _hStarX.Length; i++)
            {
                float tw = 0.3f + 0.7f * (0.5f + 0.5f * (float)Math.Sin(time * 1.2f + _hStarPh[i]));
                int a = (int)(30 * tw);
                if (a <= 2) continue;
                using (var b = new SolidBrush(Color.FromArgb(a, 220, 230, 255)))
                    g.FillRectangle(b, _hStarX[i] * w, _hStarY[i] * h * 0.72f,
                        _hStarR[i], _hStarR[i]);
            }
        }

        private void EnsureSkyFull(int w, int h, Color tint)
        {
            string key = w + "x" + h + "#" + tint.ToArgb();
            if (_skyFull != null && _skyKey == key) return;
            if (_skyFull != null) { _skyFull.Dispose(); _skyFull = null; }

            EnsureCity(w, h);

            _skyFull = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics pg = Graphics.FromImage(_skyFull))
            {
                pg.SmoothingMode = SmoothingMode.AntiAlias;
                pg.InterpolationMode = InterpolationMode.Bilinear;

                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h),
                    Color.FromArgb(255, 9, 12, 28), Color.FromArgb(255, 5, 6, 14), 90f))
                    pg.FillRectangle(bg, 0, 0, w, h);

                // 地平线微光
                DrawGlow(pg, w * 0.5f, h * 1.02f, w * 0.55f, tint, 14);

                if (_city != null)
                    pg.DrawImage(_city, 0, h - _cityH, w, _cityH);
            }
            _skyKey = key;
        }

        private void InitHStars(int w, int h)
        {
            if (_hStarX != null && _hStarW == w && _hStarH == h) return;
            _hStarW = w; _hStarH = h;
            const int N = 90;
            _hStarX = new float[N]; _hStarY = new float[N];
            _hStarR = new float[N]; _hStarPh = new float[N];
            for (int i = 0; i < N; i++)
            {
                _hStarX[i] = (float)Rng.NextDouble();
                _hStarY[i] = (float)Rng.NextDouble();
                _hStarR[i] = 0.8f + (float)Rng.NextDouble() * 1.2f;
                _hStarPh[i] = (float)Rng.NextDouble() * 6.28318f;
            }
        }

        private void EnsureCity(int w, int h)
        {
            int ch = (int)(h * 0.16f);
            if (_city != null && _cityW == w && _cityH == ch) return;
            if (_city != null) { _city.Dispose(); _city = null; }
            _cityW = w; _cityH = ch;

            var bmp = new Bitmap(w, ch, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                int x = 0;
                var rand = new Random(777);
                while (x < w)
                {
                    int bw = 26 + rand.Next(46);
                    int bh = (int)(ch * (0.35 + rand.NextDouble() * 0.6));
                    int y = ch - bh;
                    using (var b = new SolidBrush(Color.FromArgb(255, 6, 8, 16)))
                        g.FillRectangle(b, x, y, bw, bh);
                    // 零星亮窗
                    for (int wy = y + 8; wy < ch - 6; wy += 12)
                    {
                        for (int wx = x + 6; wx < x + bw - 6; wx += 10)
                        {
                            if (rand.NextDouble() < 0.16)
                            {
                                using (var wb = new SolidBrush(Color.FromArgb(40, 255, 214, 140)))
                                    g.FillRectangle(wb, wx, wy, 3, 4);
                            }
                        }
                    }
                    x += bw + 2 + rand.Next(10);
                }
            }
            _city = bmp;
        }

        // ============================================================
        // 烟花物理
        // ============================================================
        private void LaunchRocket(int w, int h, Color tint, bool low)
        {
            if (_rockets.Count > 6) return;
            float x;
            if (low)
            {
                // 有词时火箭从左右两侧升空，避免尾迹穿过中央歌词
                bool left = Rng.NextDouble() < 0.5f;
                x = left
                    ? w * (0.07f + (float)Rng.NextDouble() * 0.18f)
                    : w * (0.75f + (float)Rng.NextDouble() * 0.18f);
            }
            else
            {
                x = w * (0.15f + (float)Rng.NextDouble() * 0.7f);
            }
            // 有词时烟花压到画面上部，避开中部歌词
            float targetY = h * (low
                ? (0.10f + (float)Rng.NextDouble() * 0.20f)
                : (0.14f + (float)Rng.NextDouble() * 0.26f));
            Color c = PickFireColor(tint);
            _rockets.Add(new Rocket
            {
                X = x, Y = h + 4,
                Vy = -(h * 0.62f + (float)Rng.NextDouble() * h * 0.2f),
                TargetY = targetY,
                C = c
            });
        }

        private Color PickFireColor(Color tint)
        {
            int r = Rng.Next(5);
            if (r == 0) return tint;
            if (r == 1) return Theme.Gold;
            if (r == 2) return Theme.LyricA;
            if (r == 3) return Color.FromArgb(255, 255, 130, 180);
            return Color.FromArgb(255, 220, 235, 255);
        }

        private void UpdateFireworks(float dt, int w, int h, Color tint)
        {
            for (int i = _rockets.Count - 1; i >= 0; i--)
            {
                Rocket r = _rockets[i];
                r.Y += r.Vy * dt;
                r.Vy += 120f * dt;
                if (r.Y <= r.TargetY || r.Vy >= 0f)
                {
                    Explode(r.X, r.Y, r.C);
                    _rockets.RemoveAt(i);
                }
            }

            for (int i = _sparks.Count - 1; i >= 0; i--)
            {
                Spark s = _sparks[i];
                s.Life -= dt;
                if (s.Life <= 0f) { _sparks.RemoveAt(i); continue; }
                s.X += s.Vx * dt;
                s.Y += s.Vy * dt;
                s.Vy += 52f * dt;
                s.Vx *= 0.985f;
                s.Vy *= 0.99f;
            }
        }

        private void Explode(float x, float y, Color c)
        {
            int n = 54 + Rng.Next(28);
            for (int i = 0; i < n; i++)
            {
                float ang = (float)Rng.NextDouble() * 6.28318f;
                float sp = 40f + (float)Rng.NextDouble() * 150f;
                float life = 0.7f + (float)Rng.NextDouble() * 0.8f;
                _sparks.Add(new Spark
                {
                    X = x, Y = y,
                    Vx = (float)Math.Cos(ang) * sp,
                    Vy = (float)Math.Sin(ang) * sp,
                    Life = life, MaxLife = life,
                    Size = 1.2f + (float)Rng.NextDouble() * 1.6f,
                    C = c
                });
            }
        }

        private void DrawFireworks(Graphics g, float alphaScale)
        {
            // 火箭（带短尾）
            for (int i = 0; i < _rockets.Count; i++)
            {
                Rocket r = _rockets[i];
                using (var pen = new Pen(WithA(r.C, (int)(180 * alphaScale)), 1.6f))
                    g.DrawLine(pen, r.X, r.Y, r.X, r.Y + 14f);
            }

            // 爆炸粒子（alpha 分档缓存画刷）
            for (int i = 0; i < _sparks.Count; i++)
            {
                Spark s = _sparks[i];
                float t = s.Life / s.MaxLife;
                int bucket = (int)(t * 4f);
                if (bucket > 4) bucket = 4;
                int a = (int)(235 * t * alphaScale);
                if (a <= 4) continue;
                SolidBrush b = GetFxBrush(s.C, bucket);
                float sz = s.Size * (0.6f + 0.4f * t);
                g.FillRectangle(b, s.X - sz / 2f, s.Y - sz / 2f, sz, sz);
            }
        }

        private SolidBrush GetFxBrush(Color c, int bucket)
        {
            int a = 60 + bucket * 45; // 60..240
            int key = c.ToArgb() * 8 + bucket;
            SolidBrush b;
            if (!_fxBrushes.TryGetValue(key, out b))
            {
                b = new SolidBrush(Color.FromArgb(a, c.R, c.G, c.B));
                _fxBrushes[key] = b;
            }
            return b;
        }

        // ============================================================
        // 字形采样 + 弹簧聚合
        // ============================================================
        private void EnsureGlyph(CurLine cur, int w, int h, float top, int idx)
        {
            if (cur.Lines == null || cur.Lines.Count == 0) return;
            string text = cur.Lines[0].Text;
            float size = cur.Size;
            string key = idx + "@" + w + "#" + text.Length + "#" + size.ToString("0.##",
                System.Globalization.CultureInfo.InvariantCulture);
            if (key == _glyphKey && _glyph != null) return;

            // 测量文字块
            Font ft = F(size, FontStyle.Bold);
            float textW = SumWidths(cur.Lines[0].Widths);
            float textH = size * 1.3f;

            int bw = (int)Math.Ceiling(textW) + 8;
            int bh = (int)Math.Ceiling(textH) + 8;
            if (bw <= 0 || bh <= 0 || bw > 4000 || bh > 1200) return;

            // 采样步长：点越密字形越实（LockBits 批量渲染，可承受更密）
            int step = 4;
            float[] px = null;
            float[] py = null;
            using (var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb))
            using (var gg = Graphics.FromImage(bmp))
            {
                gg.TextRenderingHint = TextRenderingHint.AntiAlias;
                gg.Clear(Color.Transparent);
                gg.DrawString(text, ft, Brushes.White, 4, 2, SF);

                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, bw, bh),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                int stride = bd.Stride;
                byte[] buf = new byte[stride * bh];
                Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                bmp.UnlockBits(bd);

                var xs = new List<float>();
                var ys = new List<float>();
                for (int y = 0; y < bh; y += step)
                {
                    int row = y * stride;
                    for (int x = 0; x < bw; x += step)
                    {
                        if (buf[row + x * 4 + 3] > 96)
                        {
                            xs.Add(x - 4);
                            ys.Add(y - 2);
                        }
                    }
                }
                px = xs.ToArray();
                py = ys.ToArray();
            }

            int n = px.Length;
            _glyphPx = px;
            _glyphW = textW;
            _glyphH = textH;

            float cx = w / 2f;
            float originX = cx - textW / 2f;

            bool sameCount = _glyph != null && _glyph.Length == n;
            if (!sameCount)
            {
                _glyph = new GlyphP[n];
                for (int i = 0; i < n; i++)
                {
                    // 从屏幕下方/四周飞入
                    _glyph[i] = new GlyphP
                    {
                        X = cx + (float)(Rng.NextDouble() - 0.5) * w * 0.8f,
                        Y = h + 40f + (float)Rng.NextDouble() * 120f,
                        Vx = (float)(Rng.NextDouble() - 0.5) * 40f,
                        Vy = -40f - (float)Rng.NextDouble() * 80f,
                        Tx = originX + px[i],
                        Ty = top + py[i]
                    };
                }
            }
            else
            {
                // 切句：炸开再被新目标拉回
                for (int i = 0; i < n; i++)
                {
                    GlyphP p = _glyph[i];
                    float ang = (float)Rng.NextDouble() * 6.28318f;
                    float sp = 60f + (float)Rng.NextDouble() * 180f;
                    p.Vx += (float)Math.Cos(ang) * sp;
                    p.Vy += (float)Math.Sin(ang) * sp - 40f;
                    p.Tx = originX + px[i];
                    p.Ty = top + py[i];
                }
            }

            _glyphKey = key;
            _lastGlyphIdx = idx;
        }

        private void UpdateGlyph(float dt, float prog, VizFrame f, Color tint, float enter)
        {
            if (_glyph == null) return;
            // 帧率归一化的弹簧子步
            float steps = dt * 60f;
            if (steps < 1f) steps = 1f;
            if (steps > 2.5f) steps = 2.5f;
            float k = 0.085f;
            float damp = 0.80f;
            for (int s = 0; s < (int)steps; s++)
            {
                for (int i = 0; i < _glyph.Length; i++)
                {
                    GlyphP p = _glyph[i];
                    p.Vx = (p.Vx + (p.Tx - p.X) * k) * damp;
                    p.Vy = (p.Vy + (p.Ty - p.Y) * k) * damp;
                    p.X += p.Vx;
                    p.Y += p.Vy;
                }
            }
        }

        private void EnsureGlyphCanvas(int w, int h)
        {
            if (_glyphCanvas != null && _gcW == w && _gcH == h) return;
            if (_glyphCanvas != null) { _glyphCanvas.Dispose(); _glyphCanvas = null; }
            _gcW = w;
            _gcH = h;
            _glyphCanvas = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            BitmapData bd = _glyphCanvas.LockBits(new Rectangle(0, 0, w, h),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            _gcStride = bd.Stride;
            _glyphBuf = new byte[_gcStride * h];
            _glyphCanvas.UnlockBits(bd);
        }

        // 粒子直接写进 32bpp 像素缓冲（BGRA），一次 Marshal.Copy + 一次 DrawImage，
        // 避免每粒子一次 GDI FillRectangle（数千次调用是之前 120ms+ 的主因）。
        private void DrawGlyph(Graphics g, float prog, VizFrame f, Color tint, float enter,
            int w, int h)
        {
            if (_glyph == null || _glyphPx == null || _glyphCanvas == null || _glyphBuf == null)
                return;

            Array.Clear(_glyphBuf, 0, _glyphBuf.Length);

            float doneW = _glyphW * prog;
            Color done = Theme.Blend(Color.White, tint, 0.35f);
            Color todo = Color.FromArgb(255, 132, 152, 178);
            int da = (int)(245 * enter);
            int ta = (int)(165 * enter);
            // 统一 2px 点阵，靠亮度/颜色区分已唱未唱；尺寸跳变会让字形发糊、抖动
            const int doneSize = 2;
            const int todoSize = 2;

            for (int i = 0; i < _glyph.Length; i++)
            {
                GlyphP p = _glyph[i];
                bool isDone = _glyphPx[i] <= doneW;
                int a = isDone ? da : ta;
                if (a <= 0) continue;

                Color c = isDone ? done : todo;
                int sz = isDone ? doneSize : todoSize;
                int half = sz >> 1;
                int x0 = (int)p.X - half;
                int y0 = (int)p.Y - half;
                byte bv = c.B, gv = c.G, rv = c.R, av = (byte)a;

                for (int yy = 0; yy < sz; yy++)
                {
                    int py = y0 + yy;
                    if (py < 0 || py >= h) continue;
                    int row = py * _gcStride;
                    for (int xx = 0; xx < sz; xx++)
                    {
                        int px = x0 + xx;
                        if (px < 0 || px >= w) continue;
                        int o = row + px * 4;
                        _glyphBuf[o] = bv;
                        _glyphBuf[o + 1] = gv;
                        _glyphBuf[o + 2] = rv;
                        _glyphBuf[o + 3] = av;
                    }
                }
            }

            BitmapData bd = _glyphCanvas.LockBits(new Rectangle(0, 0, w, h),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(_glyphBuf, 0, bd.Scan0, _glyphBuf.Length);
            _glyphCanvas.UnlockBits(bd);
            g.DrawImage(_glyphCanvas, 0, 0, w, h);
        }
    }
}
