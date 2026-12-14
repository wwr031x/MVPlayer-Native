using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.OfficialViz
{
    /// <summary>
    /// 官方可视化插件。演示「插件给宿主补可视化模式」这条路怎么走：
    /// 只要实现 VizIds / VizNames / VizHints + VizPaint，宿主启动时
    /// RefreshPresetsFromPlugins() 就会把模式写进预设面板。
    ///
    /// 提供两个模式：
    ///   aurora  —— 视觉效果：极光绸带 + 频谱山脊（吃 Level8 / Beat）
    ///   lyrics  —— 沉浸歌词：暗场 + 缓慢流动的粒子云，把画面中央让给歌词
    /// </summary>
    [MVPlugin("official-viz", "官方可视化 · 极光")]
    public sealed class OfficialVizPlugin : MVPluginBase
    {
        private static readonly string[] Ids = { "aurora", "lyrics" };
        private static readonly string[] Names = { "极光", "沉浸歌词" };
        private static readonly string[] Hints = {
            "极光绸带 + 频谱山脊，跟着底鼓起伏",
            "暗场粒子云，中间留给歌词"
        };

        public override string[] VizIds { get { return Ids; } }
        public override string[] VizNames { get { return Names; } }
        public override string[] VizHints { get { return Hints; } }

        // 复用缓冲：VizPaint 每帧都会调，绝不能在里头 new 大对象
        private float[] _smooth = new float[8];
        private readonly List<PointF[]> _ribbons = new List<PointF[]>();

        public override void Load(IPluginHost host)
        {
            base.Load(host);
            for (int i = 0; i < 3; i++) _ribbons.Add(new PointF[64]);
            Host.Log("[official-viz] 已注册 2 个可视化模式");
        }

        public override void VizPaint(string id, Graphics g, int w, int h, VizFrame f)
        {
            if (w < 8 || h < 8 || f == null) return;

            // 频谱轻微平滑，避免柱子跳得太生硬
            for (int i = 0; i < 8; i++)
            {
                float v = f.Level8[i];
                if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
                _smooth[i] += (v - _smooth[i]) * 0.35f;
            }

            if (id == "lyrics") PaintLyricsScene(g, w, h, f);
            else PaintAurora(g, w, h, f);
        }

        // ================= 极光 =================

        private void PaintAurora(Graphics g, int w, int h, VizFrame f)
        {
            Color tint = f.Tint;

            // 底色：上暗下更暗，中间留一点主题色
            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h),
                       Color.FromArgb(255, 8, 9, 12), Color.FromArgb(255, 4, 6, 10), LinearGradientMode.Vertical))
                g.FillRectangle(bg, 0, 0, w, h);

            // 三条绸带：正弦波 + 频谱驱动，颜色取自主题色，由暗到亮叠三层
            float beat = f.Beat;
            for (int r = 0; r < 3; r++)
            {
                var pts = _ribbons[r];
                float amp = h * (0.10f + 0.05f * r) * (1f + beat * 0.55f + f.Energy * 0.35f);
                float baseY = h * (0.30f + 0.16f * r);
                float speed = 0.55f + r * 0.23f;
                for (int i = 0; i < pts.Length; i++)
                {
                    float u = (float)i / (pts.Length - 1);
                    float x = u * w;
                    float y = baseY
                        + (float)Math.Sin(u * 6.2f + f.Time * speed) * amp
                        + (float)Math.Sin(u * 13.7f - f.Time * speed * 0.7f) * amp * 0.35f;
                    pts[i] = new PointF(x, y);
                }
                int alpha = 90 - r * 22;
                using (var pen = new Pen(Color.FromArgb(alpha, tint), 2.5f + r * 1.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLines(pen, pts);
                }
            }

            // 频谱山脊：8 段当山峰高度，从底部堆上去
            float step = (float)w / 8f;
            for (int i = 0; i < 8; i++)
            {
                float bh = h * (0.04f + _smooth[i] * 0.42f);
                float x = i * step;
                using (var br = new LinearGradientBrush(
                           new Rectangle((int)x, (int)(h - bh), Math.Max(2, (int)(step * 0.62f)), Math.Max(2, (int)bh)),
                           Color.FromArgb(150, tint), Color.FromArgb(0, tint), LinearGradientMode.Vertical))
                    g.FillRectangle(br, x + step * 0.19f, h - bh, step * 0.62f, bh);
            }
        }

        // ================= 沉浸歌词 =================

        private void PaintLyricsScene(Graphics g, int w, int h, VizFrame f)
        {
            Color tint = f.Tint;
            g.Clear(Color.FromArgb(255, 6, 7, 10));

            // 两团呼吸中的柔光，位置避开中间的歌词区
            float pulse = 0.55f + f.Bass * 0.45f;
            DrawBlob(g, w * 0.18f, h * 0.72f, Math.Min(w, h) * 0.42f * pulse, tint, 26);
            DrawBlob(g, w * 0.84f, h * 0.26f, Math.Min(w, h) * 0.34f * pulse, tint, 18);

            // 缓慢漂移的点阵当作"空气中的尘埃"
            int cols = 26, rows = 14;
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < cols; x++)
                {
                    float u = (float)x / cols, v = (float)y / rows;
                    float dx = (float)Math.Sin(u * 9.1f + f.Time * 0.32f + v * 3.7f);
                    float dy = (float)Math.Cos(v * 7.7f + f.Time * 0.27f + u * 2.9f);
                    float px = (u + dx * 0.022f) * w;
                    float py = (v + dy * 0.022f) * h;
                    int a = (int)(14 + 42 * (0.4f + 0.6f * f.Energy) * (0.4f + 0.6f * f.Treble));
                    if (a < 6) a = 6;
                    using (var br = new SolidBrush(Color.FromArgb(a, tint)))
                        g.FillEllipse(br, px - 1.1f, py - 1.1f, 2.2f, 2.2f);
                }
            }
        }

        private static void DrawBlob(Graphics g, float cx, float cy, float r, Color tint, int alpha)
        {
            if (r < 6f) return;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - r, cy - r, r * 2, r * 2);
                using (var br = new PathGradientBrush(path))
                {
                    br.CenterPoint = new PointF(cx, cy);
                    br.CenterColor = Color.FromArgb(alpha, tint);
                    br.SurroundColors = new[] { Color.FromArgb(0, tint) };
                    g.FillPath(br, path);
                }
            }
        }
    }
}
