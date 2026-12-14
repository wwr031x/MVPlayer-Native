// ---------------------------------------------------------------
// 官方插件 · 屏幕叠加（时钟 + 节拍脉冲）
//
// 画在所有 UI 之上，但只占右上角一小块，不挡任何点击。
// 演示 PaintOverlay 扩展点：宿主每帧把 VizFrame 递进来，插件自己画。
// ---------------------------------------------------------------
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using MVPlayerNative.Core;

namespace OfficialOverlay
{
    [MVPlugin("official-overlay", "官方叠加 · 时钟")]
    public sealed class OfficialOverlayPlugin : MVPluginBase
    {
        private float _pulse;

        public override void PaintOverlay(Graphics g, Rectangle area, VizFrame f)
        {
            if (area.Width < 200 || area.Height < 100) return;

            // 节拍脉冲：Beat 是单帧脉冲，这里做衰减包络，看着才像"跟着鼓点呼吸"
            _pulse += (f.Beat - _pulse) * 0.25f;
            if (_pulse < 0f) _pulse = 0f;

            var oldSmooth = g.SmoothingMode;
            var oldText = g.TextRenderingHint;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            // ---- 时钟 ----
            string clock = DateTime.Now.ToString("HH:mm");
            using (var font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fontS = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                float cw = g.MeasureString(clock, font).Width;
                float x = area.Right - cw - 26;
                float y = 74;

                using (var shadow = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
                    g.DrawString(clock, font, shadow, x + 1, y + 1);
                using (var b = new SolidBrush(Color.FromArgb(214, 255, 255, 255)))
                    g.DrawString(clock, font, b, x, y);

                // 秒级进度细线已按用户要求移除（右上角不再显示时钟下方的横线）。

                // ---- 节拍点：跟着鼓点放大缩小 ----
                float dotR = 3f + _pulse * 7f;
                float dx = x - 12f, dy = y + 8f;
                using (var halo = new SolidBrush(Color.FromArgb((int)(70 * _pulse), f.Tint.R, f.Tint.G, f.Tint.B)))
                    g.FillEllipse(halo, dx - dotR * 2.2f, dy - dotR * 2.2f, dotR * 4.4f, dotR * 4.4f);
                using (var core = new SolidBrush(Color.FromArgb(200, f.Tint.R, f.Tint.G, f.Tint.B)))
                    g.FillEllipse(core, dx - dotR * 0.5f, dy - dotR * 0.5f, dotR, dotR);
            }

            g.SmoothingMode = oldSmooth;
            g.TextRenderingHint = oldText;
        }
    }
}
