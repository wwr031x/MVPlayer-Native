// ---------------------------------------------------------------
// 官方可视化 · 网格星云 (nebula)
//
// 和其他模式的区别：它用的是宿主给的**封面点云**（VizFrame 里没有点云，
// 走 Host.PollCloud()），画面是"封面被拆成 4096 颗星"的三维旋转投影。
// 这也是最能说明"宿主只给数据、画面归插件"的一个例子。
// ---------------------------------------------------------------
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.OfficialViz
{
    [MVPlugin("official-viz-nebula", "官方可视化 · 星云")]
    public sealed class OfficialVizNebula : MVPluginBase
    {
        private static readonly string[] Ids = { "nebula" };
        private static readonly string[] Names = { "星云" };
        private static readonly string[] Hints = { "封面点云缓慢自转，底鼓时整团星云一起呼吸" };

        public override string[] VizIds { get { return Ids; } }
        public override string[] VizNames { get { return Names; } }
        public override string[] VizHints { get { return Hints; } }

        private float[] _cloud = new float[0];
        private int _cloudCount;
        private int _benchPath;   // 每个点的 bench 缓存，避免每帧除同一个数

        public override void Load(IPluginHost host)
        {
            base.Load(host);
            Host.Log("[official-viz-nebula] 已注册模式 nebula");
        }

        public override void VizPaint(string id, Graphics g, int w, int h, VizFrame f)
        {
            if (w < 8 || h < 8 || f == null) return;

            g.Clear(Theme.Bg);

            // 取封面点云：宿主已经按 30fps 推进过（做聚散形变），这里只在它变化时刷新引用
            float[] cloud = Host.PollCloud();
            int count = Host.CloudCount;
            if (cloud != null && count > 0)
            {
                _cloud = cloud;
                _cloudCount = Math.Min(count, cloud.Length / 5);
            }

            Color tint = f.Tint;
            float cx = w * 0.5f, cy = h * 0.5f;
            // 半径按短边算：宽屏时星云不会撑出画面
            float rad = Math.Min(w, h) * (0.30f + f.Bass * 0.06f + f.Beat * 0.05f);

            // 缓慢自转 + 倾斜（俯角 24°），让点云看起来是立体的
            float a = f.Time * 0.22f;
            float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            float tilt = 0.42f;

            // 底色光晕：跟着底鼓呼吸
            DrawGlow(g, cx, cy, rad * 1.9f, tint, (int)(10 + f.Energy * 16));

            for (int i = 0; i < _cloudCount; i++)
            {
                int k = i * 5;
                float nx = _cloud[k] - 0.5f;
                float ny = _cloud[k + 1] - 0.5f;
                float z = _cloud[k + 2];
                float lum = _cloud[k + 3];

                // 绕 Y 轴旋转
                float rx = nx * ca + z * sa;
                float rz = -nx * sa + z * ca;
                // 俯视压缩 y + 透视
                float scale = 1f / (1f + rz * 0.35f);
                float px = cx + rx * rad * 2f * scale;
                float py = cy + ny * rad * 2f * tilt * scale;

                // 越远越暗，越近越亮：纯二维叠加，不排序也看不出破绽
                float depth = Math.Max(0.15f, Math.Min(1f, 1f - rz * 0.45f));
                int al = (int)(30 + 200 * lum * depth * (0.55f + 0.45f * f.Energy));
                if (al < 6) al = 6; else if (al > 255) al = 255;
                float sz = 0.7f + 1.5f * depth;

                using (var br = new SolidBrush(Color.FromArgb(al, tint)))
                    g.FillEllipse(br, px - sz * 0.5f, py - sz * 0.5f, sz, sz);
            }

            // 中心核心：一小团更亮的暖光
            DrawGlow(g, cx, cy, rad * 0.55f, Color.White, (int)(8 + f.Beat * 22));
        }

        private static void DrawGlow(Graphics g, float cx, float cy, float r, Color c, int alpha)
        {
            if (r < 4f || alpha <= 0) return;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - r, cy - r, r * 2, r * 2);
                using (var br = new PathGradientBrush(path))
                {
                    br.CenterPoint = new PointF(cx, cy);
                    br.CenterColor = Color.FromArgb(alpha, c);
                    br.SurroundColors = new[] { Color.FromArgb(0, c) };
                    g.FillPath(br, path);
                }
            }
        }
    }
}
