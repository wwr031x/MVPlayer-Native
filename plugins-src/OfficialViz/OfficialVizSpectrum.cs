// ---------------------------------------------------------------
// 官方可视化 · 光谱带 (spectrum)
//
// 第三个模式，也是给插件作者看的最简范本：
//   * VizIds / VizNames / VizHints 三件套声明模式
//   * VizPaint 里只做一件事：八段频谱柱子 + 底部倒影
//
// 注意约定：插件拿到的 Graphics 已经清成 Theme.Bg，
// 所以这里可以放心在上面画；不要假设宿主还会替你铺底图。
// ---------------------------------------------------------------
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.OfficialViz
{
    [MVPlugin("official-viz-spectrum", "官方可视化 · 光谱带")]
    public sealed class OfficialVizSpectrum : MVPluginBase
    {
        private static readonly string[] Ids = { "spectrum" };
        private static readonly string[] Names = { "光谱带" };
        private static readonly string[] Hints = { "八段频谱柱 + 倒影，底鼓一来整体发光" };

        public override string[] VizIds { get { return Ids; } }
        public override string[] VizNames { get { return Names; } }
        public override string[] VizHints { get { return Hints; } }

        private readonly float[] _v = new float[8];
        private readonly float[] _peak = new float[8];

        public override void Load(IPluginHost host)
        {
            base.Load(host);
            Host.Log("[official-viz-spectrum] 已注册模式 spectrum");
        }

        public override void VizPaint(string id, Graphics g, int w, int h, VizFrame f)
        {
            if (w < 8 || h < 8 || f == null) return;

            Color tint = f.Tint;
            g.Clear(Theme.Bg);

            // 平滑 + 峰值回落
            for (int i = 0; i < 8; i++)
            {
                float v = f.Level8[i];
                if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
                _v[i] += (v - _v[i]) * 0.32f;
                if (_v[i] > _peak[i]) _peak[i] = _v[i];
                else _peak[i] -= 0.008f;
                if (_peak[i] < 0f) _peak[i] = 0f;
            }

            float glow = 0.35f + f.Beat * 0.65f;
            float step = (float)w / 8f;
            float baseY = h * 0.72f;

            for (int i = 0; i < 8; i++)
            {
                float bw = step * 0.56f;
                float x = i * step + (step - bw) * 0.5f;
                float bh = Math.Max(3f, h * 0.46f * _v[i]);

                using (var br = new LinearGradientBrush(
                           new Rectangle((int)x, (int)(baseY - bh), Math.Max(2, (int)bw), Math.Max(2, (int)bh)),
                           Color.FromArgb((int)(160 + 90 * glow), tint),
                           Color.FromArgb(60, tint), LinearGradientMode.Vertical))
                    g.FillRectangle(br, x, baseY - bh, bw, bh);

                // 峰值帽子
                float py = baseY - Math.Max(3f, h * 0.46f * _peak[i]) - 3f;
                using (var pen = new Pen(Color.FromArgb(210, tint), 2f))
                    g.DrawLine(pen, x, py, x + bw, py);

                // 倒影：压扁 + 半透明
                using (var br2 = new LinearGradientBrush(
                           new Rectangle((int)x, (int)baseY, Math.Max(2, (int)bw), Math.Max(2, (int)(bh * 0.45f))),
                           Color.FromArgb(40, tint), Color.FromArgb(0, tint), LinearGradientMode.Vertical))
                    g.FillRectangle(br2, x, baseY, bw, bh * 0.45f);
            }

            // 地平线
            using (var pen = new Pen(Color.FromArgb(70, tint), 1f))
                g.DrawLine(pen, 0, baseY, w, baseY);
        }
    }
}
