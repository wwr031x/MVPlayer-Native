// ---------------------------------------------------------------
// 官方插件 · 官方主题 · 液态玻璃
//
// 把 Kyant0/AndroidLiquidGlass 的 Backdrop 渲染思路接到宿主新增的
// IGlassSurfacePlugin 扩展点：宿主把当前帧缓冲与每个玻璃面的位置/圆角/
// 主题染色/按压缩放传进来，插件负责采样背后画面、模糊、边缘折射色散、
// 高光染色并绘制玻璃面。停用本插件后宿主自动退回原来的实底界面。
// ---------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Drawing;
using MVPlayerNative.Core;

namespace OfficialLiquidGlass
{
    [MVPlugin("official-liquid-glass", "官方主题 · 液态玻璃")]
    public sealed class OfficialLiquidGlassPlugin : MVPluginBase, IGlassSurfacePlugin
    {
        private readonly Dictionary<string, LiquidGlass> _renderers = new Dictionary<string, LiquidGlass>();

        public override void Load(IPluginHost host)
        {
            base.Load(host);
            Host.Log("[liquid-glass] 液态玻璃插件已加载");
        }

        public bool PaintGlass(Graphics g, Bitmap frame, GlassSurface surface)
        {
            if (g == null || frame == null || surface == null) return false;
            if (surface.Bounds.Width < 16 || surface.Bounds.Height < 16) return false;

            string key = string.IsNullOrEmpty(surface.Slot) ? "default" : surface.Slot;
            LiquidGlass renderer;
            if (!_renderers.TryGetValue(key, out renderer))
            {
                renderer = new LiquidGlass();
                _renderers[key] = renderer;
            }
            renderer.Render(g, frame, surface.Bounds, surface.Radius, surface.UiScale,
                surface.Tint, surface.Press, surface.TintMix, surface.Opacity);
            return true;
        }
    }
}