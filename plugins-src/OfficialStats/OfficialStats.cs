// ---------------------------------------------------------------
// 官方插件 · 运行统计页
//
// 演示 IViewPlugin：一个整屏页面。入口在插件管理页的「插件页面」里。
// 显示本次运行的播放统计 + 实时频谱。
// ---------------------------------------------------------------
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using MVPlayerNative.Core;

namespace OfficialStats
{
    [MVPlugin("official-stats", "官方统计页")]
    public sealed class OfficialStatsPlugin : MVPluginBase, IViewPlugin
    {
        private static readonly string[] Ids = { "stats" };
        private static readonly string[] Names = { "运行统计" };

        public string[] ViewIds { get { return Ids; } }
        public string[] ViewNames { get { return Names; } }
        public bool OnViewClick(string viewId, int x, int y, int button) { return false; }

        public void PaintView(string viewId, Graphics g, Rectangle area, VizFrame f)
        {
            if (area.Width < 300 || area.Height < 200) return;
            var oldSmooth = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // ---- 三块统计卡 ----
            float cw = (area.Width - 40) / 3f;
            DrawStat(g, new RectangleF(area.X, area.Y, cw, 96), "本次播放", Host.PlayedCount + " 首", f.Tint);
            DrawStat(g, new RectangleF(area.X + cw + 20, area.Y, cw, 96), "累计时长", FormatSec(Host.PlayedSeconds), f.Tint);
            DrawStat(g, new RectangleF(area.X + (cw + 20) * 2, area.Y, cw, 96), "内存占用", Host.MemoryMB.ToString("0.0") + " MB", f.Tint);

            // ---- 当前歌曲 ----
            float y = area.Y + 116;
            var song = Host.NowPlaying;
            string line1 = song == null ? "当前没有播放" : (song.Name ?? "");
            string line2 = song == null ? "" : (song.ArtistText ?? "");
            using (var b1 = new SolidBrush(Theme.Text))
            using (var b2 = new SolidBrush(Theme.TextDim))
            using (var f1 = new Font("Microsoft YaHei UI", 17f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var f2 = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                g.DrawString(line1, f1, b1, area.X, y);
                if (!string.IsNullOrEmpty(line2)) g.DrawString(line2, f2, b2, area.X, y + 26);
            }
            y += 58;

            // ---- 实时 8 段频谱 ----
            using (var b = new SolidBrush(Theme.TextSoft))
            using (var f3 = new Font("Microsoft YaHei UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel))
                g.DrawString("实时频谱", f3, b, area.X, y);
            y += 22;

            string[] labels = { "Sub", "Bass", "LowMid", "Mid", "HiMid", "Pres", "Bril", "Air" };
            float barW = (area.Width - 7 * 8f) / 8f;
            if (barW > 90f) barW = 90f;
            float maxH = area.Bottom - y - 34;
            if (maxH < 20f) maxH = 20f;
            for (int i = 0; i < 8; i++)
            {
                float v = (f.Level8 != null && i < f.Level8.Length) ? f.Level8[i] : 0f;
                if (v < 0f) v = 0f;
                if (v > 1f) v = 1f;
                float bx = area.X + i * (barW + 8f);
                float bh = maxH * v;
                var track = new RectangleF(bx, y, barW, maxH);
                using (var tb = new SolidBrush(Color.FromArgb(22, 255, 255, 255)))
                    g.FillRectangle(tb, track);
                if (bh > 1f)
                {
                    var bar = new RectangleF(bx, y + maxH - bh, barW, bh);
                    using (var lg = new LinearGradientBrush(new RectangleF(bx, y, barW, maxH),
                               Color.FromArgb(236, f.Tint.R, f.Tint.G, f.Tint.B),
                               Color.FromArgb(120, f.Tint.R, f.Tint.G, f.Tint.B), 90f))
                        g.FillRectangle(lg, bar);
                }
                using (var b2 = new SolidBrush(Theme.TextDim))
                using (var f4 = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Pixel))
                    g.DrawString(labels[i], f4, b2, bx, y + maxH + 6f);
            }

            g.SmoothingMode = oldSmooth;
        }

        private static void DrawStat(Graphics g, RectangleF r, string label, string value, Color tint)
        {
            using (var path = RoundRect(r, 14f))
            using (var b = new SolidBrush(Color.FromArgb(18, 255, 255, 255)))
                g.FillPath(b, path);
            using (var b = new SolidBrush(Theme.TextDim))
            using (var f = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Regular, GraphicsUnit.Pixel))
                g.DrawString(label, f, b, r.X + 18, r.Y + 18);
            using (var b = new SolidBrush(Color.FromArgb(235, tint.R, tint.G, tint.B)))
            using (var f = new Font("Microsoft YaHei UI", 24f, FontStyle.Bold, GraphicsUnit.Pixel))
                g.DrawString(value, f, b, r.X + 18, r.Y + 44);
        }

        private static string FormatSec(double sec)
        {
            int s = (int)sec;
            int h = s / 3600, m = (s % 3600) / 60;
            if (h > 0) return h + " 时 " + m + " 分";
            return m + " 分 " + (s % 60) + " 秒";
        }

        private static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2f;
            p.AddArc(r.X, r.Y, d, d, 180f, 90f);
            p.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            p.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure();
            return p;
        }
    }
}
