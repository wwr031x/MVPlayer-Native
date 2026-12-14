// ---------------------------------------------------------------
// 黑胶星轨 stage-vinyl：旋转封面黑胶 + 环形频谱 + 节拍冲击波。
// 歌词在黑胶下方逐字点亮；无词时黑胶与频谱仍是完整画面。
// ---------------------------------------------------------------
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.OfficialStage
{
    public sealed partial class OfficialStage
    {
        private Bitmap _vinylBase;
        private float _vinylR = -1f;

        private float[] _starX, _starY, _starR, _starPh;
        private int _starW, _starH;

        private void DisposeVinylCache()
        {
            if (_vinylBase != null) { _vinylBase.Dispose(); _vinylBase = null; }
            _vinylR = -1f;
            _starX = null;
        }

        private void PaintVinyl(Graphics g, int w, int h, VizFrame f, Song song, int idx,
            float prog, float enter, bool playing, Color tint)
        {
            float time = f.Time;

            // 背景径向微光
            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h),
                Color.FromArgb(255, 10, 12, 16), Color.FromArgb(255, 4, 5, 8), 90f))
                g.FillRectangle(bg, 0, 0, w, h);

            InitStars(w, h);
            DrawStars(g, w, h, time, tint);

            DrawTitleCenter(g, w, song, tint, (int)(215 * enter), 42f);

            float cx = w * 0.5f;
            float cy = h * 0.355f;
            float R = Math.Min(w * 0.150f, h * 0.185f);
            if (R < 64f) R = 64f;

            // 节拍冲击波（在黑胶下层）
            for (int i = 0; i < 2; i++)
            {
                float phase = (time * 0.45f + i * 0.5f) % 1f;
                float rr = R * (1.02f + phase * 0.42f);
                int a = (int)((1f - phase) * (26 + f.Beat * 40));
                if (a > 2)
                {
                    using (var pen = new Pen(WithA(tint, a), 1.6f))
                        g.DrawEllipse(pen, cx - rr, cy - rr, rr * 2f, rr * 2f);
                }
            }

            // 环形频谱柱
            DrawRingSpectrum(g, cx, cy, R, f, tint);

            // 黑胶底盘
            EnsureVinylBase(R);
            if (_vinylBase != null)
            {
                float bs = R * 2f + 10f;
                g.DrawImage(_vinylBase, cx - bs / 2f, cy - bs / 2f, bs, bs);
            }

            // 旋转层：高光 + 封面标签（角度跟随播放位置，暂停即停）
            double pos = 0;
            try { pos = Host.PositionSec; } catch { }
            float angle = (float)(pos * 24.0);

            float lr = R * 0.34f;
            GraphicsState gs = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(angle);

            // 斜向高光弧
            using (var pen = new Pen(Color.FromArgb(26, 255, 255, 255), R * 0.07f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, -R * 0.80f, -R * 0.80f, R * 1.60f, R * 1.60f, -52f, 64f);
            }

            // 封面（圆形裁剪）
            Image cover = f.Cover;
            if (cover != null)
            {
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(-lr, -lr, lr * 2f, lr * 2f);
                    g.SetClip(path);
                    g.DrawImage(cover, -lr, -lr, lr * 2f, lr * 2f);
                }
            }
            else
            {
                using (var br = new LinearGradientBrush(
                    new RectangleF(-lr, -lr, lr * 2f, lr * 2f),
                    Theme.Blend(tint, Color.Black, 0.25f),
                    Theme.Blend(tint, Color.Black, 0.62f), 45f))
                    g.FillEllipse(br, -lr, -lr, lr * 2f, lr * 2f);

                string initial = "";
                if (song != null && !string.IsNullOrEmpty(song.Name))
                    initial = song.Name.Trim().Substring(0, 1);
                if (initial.Length > 0)
                {
                    Font ift = F(lr * 0.9f, FontStyle.Bold);
                    SizeF ts = g.MeasureString(initial, ift, int.MaxValue, SF);
                    using (var b = new SolidBrush(WithA(Theme.OnAccent, 235)))
                        g.DrawString(initial, ift, b, -ts.Width / 2f, -ts.Height / 2f, SF);
                }
            }
            g.ResetClip();
            g.Restore(gs);

            // 标签外圈 + 中心轴
            using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255), 1.4f))
                g.DrawEllipse(pen, cx - lr, cy - lr, lr * 2f, lr * 2f);
            float hub = R * 0.05f;
            using (var b = new SolidBrush(Theme.Blend(tint, Color.White, 0.35f)))
                g.FillEllipse(b, cx - hub, cy - hub, hub * 2f, hub * 2f);
            using (var pen = new Pen(Color.FromArgb(120, 0, 0, 0), 1f))
                g.DrawEllipse(pen, cx - hub, cy - hub, hub * 2f, hub * 2f);

            // ---- 歌词区 ----
            float lyricTop = h * 0.615f;
            CurLine cur = BuildCur(g, w, w * 0.72f, 2,
                new float[] { 38f, 34f, 30f, 27f, 24f, 21f }, idx);

            if (cur == null)
            {
                DrawEmptyCenter(g, w, h, song, song == null ? "" : (song.LyricText ?? ""),
                    playing, time, 0.685f, (int)(165 * enter));
                return;
            }

            float globalDone = prog * Math.Max(1, cur.RawLen);
            Color doneC = Theme.Blend(Color.White, tint, 0.22f);
            Color todoC = Color.FromArgb((int)(62 * enter), 255, 255, 255);
            using (var bDone = new SolidBrush(WithA(doneC, (int)(255 * enter))))
            using (var bTodo = new SolidBrush(todoC))
            {
                DrawCurrentCentered(g, w, cur, lyricTop, globalDone, bDone, bTodo);
            }

            if (cur.HasTrans)
                DrawTransCenter(g, w, cur, lyricTop + cur.TotalH + 6f,
                    (int)(175 * enter), tint);
        }

        private void DrawRingSpectrum(Graphics g, float cx, float cy, float R, VizFrame f, Color tint)
        {
            const int N = 64;
            float r1 = R * 1.10f;
            float step = (float)Math.PI * 2f / N;
            using (var pen = new Pen(Color.FromArgb(150, tint), 2.4f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                for (int i = 0; i < N; i++)
                {
                    // 8 段频谱映射到 64 柱，每段 8 柱
                    int band = i / 8;
                    float lv = _smooth[band];
                    float wob = 0.5f + 0.5f * (float)Math.Sin(f.Time * 2.2f + i * 0.55f);
                    float len = R * (0.018f + lv * 0.085f * (0.75f + wob * 0.45f)
                        + f.Beat * 0.02f);
                    float a = i * step - (float)Math.PI / 2f;
                    float cos = (float)Math.Cos(a);
                    float sin = (float)Math.Sin(a);
                    float x1 = cx + cos * r1;
                    float y1 = cy + sin * r1;
                    float x2 = cx + cos * (r1 + len);
                    float y2 = cy + sin * (r1 + len);
                    int alpha = (int)(70 + lv * 150);
                    pen.Color = WithA(tint, alpha);
                    g.DrawLine(pen, x1, y1, x2, y2);
                }
            }

            // 连续波形细线
            var pts = new PointF[N + 1];
            for (int i = 0; i <= N; i++)
            {
                int k = i % N;
                int band = k / 8;
                float lv = _smooth[band];
                float a = k * step - (float)Math.PI / 2f;
                float rr = R * 1.055f + lv * R * 0.035f;
                pts[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr);
            }
            using (var pen = new Pen(WithA(Theme.LyricA, 55), 1.2f))
                g.DrawLines(pen, pts);
        }

        private void EnsureVinylBase(float R)
        {
            if (_vinylBase != null && Math.Abs(_vinylR - R) < 0.5f) return;
            if (_vinylBase != null) { _vinylBase.Dispose(); _vinylBase = null; }

            int size = (int)Math.Ceiling(R * 2f + 10f);
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float c = size / 2f;

                var rect = new RectangleF(c - R, c - R, R * 2f, R * 2f);
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(rect);
                    using (var pgb = new PathGradientBrush(path))
                    {
                        pgb.CenterColor = Color.FromArgb(255, 34, 37, 44);
                        pgb.SurroundColors = new[] { Color.FromArgb(255, 6, 7, 10) };
                        g.FillPath(pgb, path);
                    }
                }

                // 同心纹路
                for (float rr = R * 0.46f; rr < R * 0.985f; rr += R * 0.021f)
                {
                    using (var pen = new Pen(Color.FromArgb(13, 255, 255, 255), 1f))
                        g.DrawEllipse(pen, c - rr, c - rr, rr * 2f, rr * 2f);
                }

                // 外沿
                using (var pen = new Pen(Color.FromArgb(55, 255, 255, 255), 1.4f))
                    g.DrawEllipse(pen, c - R, c - R, R * 2f, R * 2f);
            }
            _vinylBase = bmp;
            _vinylR = R;
        }

        private void InitStars(int w, int h)
        {
            if (_starX != null && _starW == w && _starH == h) return;
            _starW = w;
            _starH = h;
            const int N = 110;
            _starX = new float[N];
            _starY = new float[N];
            _starR = new float[N];
            _starPh = new float[N];
            for (int i = 0; i < N; i++)
            {
                _starX[i] = (float)Rng.NextDouble();
                _starY[i] = (float)Rng.NextDouble();
                _starR[i] = 0.5f + (float)Rng.NextDouble() * 1.3f;
                _starPh[i] = (float)Rng.NextDouble() * 6.28318f;
            }
        }

        private void DrawStars(Graphics g, int w, int h, float time, Color tint)
        {
            if (_starX == null) return;
            for (int i = 0; i < _starX.Length; i++)
            {
                float tw = 0.35f + 0.65f * (0.5f + 0.5f * (float)Math.Sin(time * 1.4f + _starPh[i]));
                int a = (int)(26 * tw);
                if (a <= 2) continue;
                float x = _starX[i] * w;
                float y = _starY[i] * h;
                using (var b = new SolidBrush(WithA(tint, a)))
                    g.FillEllipse(b, x - _starR[i] / 2f, y - _starR[i] / 2f,
                        _starR[i], _starR[i]);
            }
        }
    }
}
