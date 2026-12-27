using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.MuseViz
{
    public sealed partial class MuseVizPlugin
    {
        private Song _chorusSongRef;
        private float _chorusFlightStart = -10f;
        private int _chorusTargetIndex = -2;
        private float _chorusFromX, _chorusFromY, _chorusFromZ;
        private float _chorusCamX, _chorusCamY, _chorusCamZ;
        private float _chorusFlightAmount;
        private const int ChorusStarCount = 230;
        private readonly float[] _chorusStarSX = new float[ChorusStarCount];
        private readonly float[] _chorusStarSY = new float[ChorusStarCount];
        private readonly float[] _chorusStarOX = new float[ChorusStarCount];
        private readonly float[] _chorusStarOY = new float[ChorusStarCount];
        private readonly int[] _chorusStarBucket = new int[ChorusStarCount];
        private string _chorusWrapKey = "";
        private List<WrapLine> _chorusWrapLines;
        private float[] _chorusLineWidths;
        private float _chorusWrapFontSize = 60f;
        private Bitmap _chorusBackdrop;
        private int _chorusBackdropW = -1, _chorusBackdropH = -1, _chorusBackdropKey = -1, _chorusBackdropBucket = -1;

        private void ResetChorusCaches()
        {
            if (_chorusBackdrop != null) { try { _chorusBackdrop.Dispose(); } catch { } _chorusBackdrop = null; }
            _chorusBackdropW = -1;
            _chorusBackdropH = -1;
            _chorusBackdropKey = -1;
            _chorusBackdropBucket = -1;
        }

        private void PaintChorusBackdrop(Graphics g, int w, int h, VizFrame f, Color accent)
        {
            int qr = QuantChannel(accent.R, 8), qg = QuantChannel(accent.G, 8), qb = QuantChannel(accent.B, 8);
            int key = (qr << 16) | (qg << 8) | qb;
            int bucket = (int)(Clamp01(f.Energy) * 4f);
            if (bucket > 3) bucket = 3;
            if (_chorusBackdrop == null || _chorusBackdropW != w || _chorusBackdropH != h ||
                _chorusBackdropKey != key || _chorusBackdropBucket != bucket)
            {
                ResetChorusCaches();
                _chorusBackdropW = w;
                _chorusBackdropH = h;
                _chorusBackdropKey = key;
                _chorusBackdropBucket = bucket;
                Color accentQ = Color.FromArgb(qr, qg, qb);
                float e = (bucket + 0.5f) / 4f;
                Color top = Mix(Color.FromArgb(5, 8, 17), accentQ, 0.09f + e * 0.025f);
                Color bottom = Color.FromArgb(2, 4, 10);
                int[] px = new int[w * h];
                float invW = w > 1 ? 1f / (w - 1) : 0f;
                float invH = h > 1 ? 1f / (h - 1) : 0f;
                for (int y = 0; y < h; y++)
                {
                    float ty = y * invH;
                    float r = Lerp(top.R, bottom.R, ty);
                    float g0 = Lerp(top.G, bottom.G, ty);
                    float b = Lerp(top.B, bottom.B, ty);
                    float dy = (ty - 0.44f) / 0.56f;
                    float dy2 = dy * dy;
                    int off = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        float dx = ((x * invW) - 0.50f) / 0.50f;
                        float d = (float)Math.Sqrt(dx * dx + dy2);
                        float keep = 1f - Clamp01((d - 0.44f) / 0.64f) * 62f / 255f;
                        px[off + x] = (255 << 24) | ((int)(r * keep) << 16) | ((int)(g0 * keep) << 8) | (int)(b * keep);
                    }
                }
                _chorusBackdrop = CreateAtmosphereBitmap(px, w, h);
            }
            g.DrawImageUnscaled(_chorusBackdrop, 0, 0);
        }

        private static float ChorusWorldX(int index)
        {
            return (float)Math.Sin(index * 0.91f) * 430f + (index % 2 == 0 ? -150f : 150f);
        }

        private static float ChorusWorldY(int index)
        {
            return (float)Math.Cos(index * 0.67f) * 185f;
        }

        private static float ChorusWorldZ(int index)
        {
            return index * 850f;
        }

        private void UpdateChorusCamera(VizFrame f)
        {
            Song song = null;
            try { song = Host.NowPlaying; } catch { }
            int target = Math.Max(0, _lyricActive);
            if (_chorusTargetIndex < 0 || !object.ReferenceEquals(song, _chorusSongRef))
            {
                _chorusSongRef = song;
                _chorusTargetIndex = target;
                _chorusFromX = _chorusCamX = ChorusWorldX(target);
                _chorusFromY = _chorusCamY = ChorusWorldY(target);
                _chorusFromZ = _chorusCamZ = ChorusWorldZ(target);
                _chorusFlightStart = f.Time - 2f;
                _chorusFlightAmount = 0f;
            }
            else if (_lyricActive >= 0 && target != _chorusTargetIndex)
            {
                // 从镜头当前所在位置启程；即使快速切句，也不会让画面跳回旧句的起点。
                _chorusFromX = _chorusCamX;
                _chorusFromY = _chorusCamY;
                _chorusFromZ = _chorusCamZ;
                _chorusTargetIndex = target;
                _chorusFlightStart = f.Time;
            }

            float elapsed = Math.Max(0f, f.Time - _chorusFlightStart);
            float u = Ease(elapsed / 1.35f);
            _chorusCamX = Lerp(_chorusFromX, ChorusWorldX(_chorusTargetIndex), u);
            _chorusCamY = Lerp(_chorusFromY, ChorusWorldY(_chorusTargetIndex), u);
            _chorusCamZ = Lerp(_chorusFromZ, ChorusWorldZ(_chorusTargetIndex), u);
            _chorusFlightAmount = 1f - u;
        }

        private void PaintLyricChorus(Graphics g, int w, int h, VizFrame f)
        {
            Color accent = Mix(f.Tint, Color.FromArgb(100, 220, 205), 0.25f);
            UpdateChorusCamera(f);
            PaintChorusBackdrop(g, w, h, f, accent);
            PaintSignature(g, w, "02", "CHORUS FIELD", "群唱舞台", accent);
            PaintChorusField(g, w, h, f, accent);

            if (_displayIndex < 0 || LyricAt(_displayIndex).Length == 0)
            {
                PaintLyricFallback(g, w, h, f, "每一句，都有自己的声场");
                return;
            }

            // 背景声场的远景句仍保留世界坐标与换句时的镜头飞跃，但当前句必须固定钉在屏幕中心：
            // 镜头飞完要 1.35s，若让当前句跟着镜头飞，新句会晚 1 秒多才到位，看起来就是歌词不同步。
            string activeText = LyricAt(_displayIndex);
            int first = Math.Max(0, _displayIndex - 1);
            int last = Math.Min(_lyrics.Count - 1, _displayIndex + 4);
            for (int index = last; index >= first; index--)
            {
                if (index == _displayIndex) continue;
                string text = LyricAt(index);
                if (text.Length == 0) continue;
                float dz = 620f + ChorusWorldZ(index) - _chorusCamZ;
                if (dz < 105f) continue; // 已经飞过镜头的歌词位于摄像机后方，不再钉在屏幕上。
                float scale = 620f / dz;
                if (scale > 1.85f) continue;
                float sx = w * 0.50f + (ChorusWorldX(index) - _chorusCamX) * scale;
                float sy = h * 0.445f + (ChorusWorldY(index) - _chorusCamY) * scale;
                // 中央留给当前句；后续句从四周空间进入，避免多层歌词叠读。
                bool occupiesCenter = Math.Abs(sx - w * 0.50f) < w * 0.31f &&
                    Math.Abs(sy - h * 0.445f) < h * 0.235f;
                if (!occupiesCenter)
                    DrawChorusWorldPreview(g, w, h, text, sx, sy, scale, Mix(f.LyricColor, Color.White, 0.40f));
            }
            DrawChorusWorldActive(g, w, h, f, activeText, w * 0.50f, h * 0.445f, 1f, accent);
        }

        private void DrawChorusWorldActive(Graphics g, int w, int h, VizFrame f,
            string text, float sx, float sy, float scale, Color accent)
        {
            float preferred = Math.Min(60f, h * 0.106f);
            float maxW = w * 0.78f;
            string wrapKey = text + "|" + w + "x" + h + "|" + preferred.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            if (_chorusWrapLines == null || wrapKey != _chorusWrapKey)
            {
                // 当前句最多 3 行：先缩字号直到完整放下，绝不截断；缩到 46% 仍超行数则保留全部文字。
                float size = preferred;
                float minSize = Math.Max(15f, preferred * 0.46f);
                List<WrapLine> fitLines = null;
                Font fitFont = null;
                while (true)
                {
                    fitFont = F(size, FontStyle.Bold);
                    fitLines = WrapText(g, text, fitFont, maxW, 3);
                    if (fitLines.Count <= 3 || size <= minSize + 0.05f) break;
                    size = Math.Max(minSize, size - 2f);
                }
                _chorusWrapFontSize = size;
                _chorusWrapLines = fitLines;
                _chorusLineWidths = new float[_chorusWrapLines.Count];
                for (int i = 0; i < _chorusWrapLines.Count; i++)
                    _chorusLineWidths[i] = TW(g, _chorusWrapLines[i].Text, fitFont);
                _chorusWrapKey = wrapKey;
            }
            var lines = _chorusWrapLines;
            // 当前句在换句瞬间就以较高透明度出现，约 0.25s 内完成上浮，不再从 16% 透明度慢慢淡入。
            float roll = 0.58f + 0.42f * Ease((f.Time - _lyricChangeAt) * 4.2f);
            if (roll > 1f) roll = 1f;
            sy += (1f - roll) * h * 0.022f;
            float scaledSize = Math.Max(9f, _chorusWrapFontSize * scale);
            Font drawFont = F(scaledSize, FontStyle.Bold);
            float lineHeight = _chorusWrapFontSize * 1.26f * scale;
            float totalH = Math.Max(1, lines.Count) * lineHeight;
            float startY = sy - totalH * 0.5f;

            Glow(g, sx, sy, Math.Min(w * 0.31f, h * 0.34f) * scale,
                Color.Black, (int)(92 * roll));
            for (int i = 0; i < lines.Count; i++)
            {
                WrapLine line = lines[i];
                float lineWidth = _chorusLineWidths[i] * scale;
                float x = sx - lineWidth * 0.5f;
                float y = startY + i * lineHeight;
                DrawFlowCharacters(g, line, drawFont, x, y, text.Length,
                    _lyricProgress, f.LyricColor, f.LyricHiColor, roll, f.Time);
            }

            if (LyricTranslation(_displayIndex).Length > 0)
            {
                Color trCol = Mix(f.LyricColor, Color.White, 0.50f);
                DrawTranslation(g, w, _displayIndex, startY + totalH + 8f * scale,
                    Math.Max(10.5f, 18f * scale), true, roll, trCol);
            }
        }

        private void DrawChorusWorldPreview(Graphics g, int w, int h, string text,
            float sx, float sy, float scale, Color col)
        {
            float baseSize = Math.Min(36f, h * 0.063f);
            float fs = Math.Max(8f, baseSize * scale);
            float maxW = w * 0.62f;
            float minFs = Math.Max(7f, fs * 0.50f);
            Font drawFont = F(fs, FontStyle.Bold);
            while (fs > minFs + 0.05f && TW(g, text, drawFont) > maxW)
            {
                fs = Math.Max(minFs, fs - 0.75f);
                drawFont = F(fs, FontStyle.Bold);
            }
            List<WrapLine> lines = new List<WrapLine>();
            if (TW(g, text, drawFont) > maxW) lines = WrapText(g, text, drawFont, maxW, 3);
            else lines.Add(new WrapLine { Text = text, Start = 0 });
            int alpha = Math.Min(152, (int)(58 + scale * 102));
            alpha = ((alpha + 2) / 4) * 4;
            if (alpha > 152) alpha = 152;
            float lineH = drawFont.Height * 1.08f;
            float y0 = sy - lines.Count * lineH * 0.5f;
            using (var br = new SolidBrush(Color.FromArgb(alpha, col)))
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    string lt = lines[i].Text;
                    float width = TW(g, lt, drawFont);
                    g.DrawString(lt, drawFont, br, sx - width * 0.5f, y0 + i * lineH, SF);
                }
            }
        }

        private void PaintChorusField(Graphics g, int w, int h, VizFrame f, Color accent)
        {
            float elapsed = Math.Max(0f, f.Time - _chorusFlightStart);
            float flight = _chorusFlightAmount;
            float travelBoost = Ease(elapsed / 1.35f);
            float cx = w * 0.50f, cy = h * 0.445f;
            SmoothingMode oldSmoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;

            const int starCount = ChorusStarCount;
            float[] sx = _chorusStarSX, sy = _chorusStarSY;
            float[] sox = _chorusStarOX, soy = _chorusStarOY;
            int[] bucket = _chorusStarBucket;
            for (int i = 0; i < starCount; i++)
            {
                float nx = H01(i * 71 + 4);
                float ny = H01(i * 97 + 2);
                float travel = (H01(i * 37 + 8) + elapsed * 0.008f + travelBoost * 0.52f) % 1f;
                float z = 1f - travel;
                float depth = 1f / (z * 4.2f + 0.12f);
                float oldDepth = 1f / (Math.Min(1f, z + 0.012f + flight * 0.070f) * 4.2f + 0.12f);
                sx[i] = cx + (nx - 0.5f) * w * 0.70f * depth;
                sy[i] = cy + (ny - 0.5f) * h * 0.70f * depth;
                sox[i] = cx + (nx - 0.5f) * w * 0.70f * oldDepth;
                soy[i] = cy + (ny - 0.5f) * h * 0.70f * oldDepth;
                bucket[i] = Math.Min(7, (int)(travel * 8f));
            }
            Color starColor = Mix(accent, Color.White, 0.65f);
            for (int b = 0; b < 8; b++)
            {
                float t = (b + 0.5f) / 8f;
                Pen pen = PenOf(Color.FromArgb((int)(25 + t * 145), starColor), 0.55f + t * 1.2f);
                for (int i = 0; i < starCount; i++)
                    if (bucket[i] == b) g.DrawLine(pen, sox[i], soy[i], sx[i], sy[i]);
            }
            g.SmoothingMode = oldSmoothing;
        }
    }
}
