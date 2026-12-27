using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.MuseViz
{
    public sealed partial class MuseVizPlugin
    {
        private sealed class WrapLine
        {
            public string Text;
            public int Start;
        }

        private List<LyricLine> _lyrics;
        private string _lyricRawRef;
        private string _lyricRawText = "";
        private bool _lyricInstrumental;
        private int _lyricActive = -2;
        private int _displayIndex = -1;
        private float _lyricChangeAt;
        private string _wrapKey = "";
        private List<WrapLine> _wrapped = new List<WrapLine>();
        private float _wrapFontSize, _wrapLineHeight, _wrapWidth;
        private Song _lyricSong;
        private double _lyricPos;
        private float _lyricProgress;

        // 平滑滚动歌词：_lyricScrollPos 是浮点行号，换句时从旧位置缓动到新行号，
        // 所有模式都按 (行号 - _lyricScrollPos) 定位，从而得到类似 3D 舞台的逐行上滚。
        private const float LyricScrollDur = 0.56f;
        private float _lyricScrollPos;
        private int _lyricScrollTarget = -1;
        private float _lyricScrollFrom;
        private float _lyricScrollStart = -10f;

        private void ResetLyricCache()
        {
            _lyrics = null;
            _lyricRawRef = null;
            _lyricRawText = "";
            _lyricActive = -2;
            _displayIndex = -1;
            _lyricScrollTarget = -1;
            _lyricScrollPos = 0f;
            _lyricScrollFrom = 0f;
            _lyricScrollStart = -10f;
            _wrapKey = "";
            _wrapped = new List<WrapLine>();
            _fitPreviewCache.Clear();
        }

        private void PrepareLyrics(VizFrame f)
        {
            Song song = null;
            try { song = Host.NowPlaying; } catch { }
            bool songChanged = !object.ReferenceEquals(song, _lyricSong);
            if (songChanged)
            {
                _lyricActive = -2;
                _lyricScrollTarget = -1;
                _lyricScrollPos = 0f;
                _lyricScrollFrom = 0f;
                _lyricScrollStart = -10f;
            }
            _lyricSong = song;
            string raw = song == null ? "" : (song.LyricText ?? "");
            EnsureLyricText(raw, song);
            try { _lyricPos = Host.PositionSec; } catch { _lyricPos = 0; }
            int idx = _lyrics == null ? -1 : Lrc.ActiveIndex(_lyrics, _lyricPos);
            if (idx != _lyricActive)
            {
                _lyricActive = idx;
                _lyricChangeAt = f.Time;
                _wrapKey = "";
            }
            _displayIndex = idx;
            if (idx < 0 && _lyrics != null && _lyrics.Count > 0 && _lyricPos < _lyrics[0].At)
                _displayIndex = 0;
            UpdateLyricScroll(f.Time);
            _lyricProgress = 0f;
            if (idx >= 0 && idx < _lyrics.Count)
            {
                LyricLine line = _lyrics[idx];
                _lyricProgress = line.Dur <= 0.05f ? 1f : Clamp01((float)((_lyricPos - line.At) / line.Dur));
            }
        }

        private void UpdateLyricScroll(float now)
        {
            if (_lyricScrollTarget < 0)
            {
                _lyricScrollTarget = _displayIndex;
                _lyricScrollPos = _displayIndex;
                _lyricScrollFrom = _displayIndex;
                _lyricScrollStart = now - LyricScrollDur;
                return;
            }
            if (_displayIndex != _lyricScrollTarget)
            {
                float cur = LyricScrollAt(now);
                int old = _lyricScrollTarget;
                int jump = Math.Abs(_displayIndex - old);
                // 正常前进：从当前浮点位置缓动到下一行；用户拖进度/切歌/回跳：直接到位不做长距离倒滚
                if (_displayIndex < old || jump > 2)
                {
                    _lyricScrollFrom = _displayIndex;
                    _lyricScrollStart = now - LyricScrollDur;
                }
                else
                {
                    _lyricScrollFrom = cur;
                    _lyricScrollStart = now;
                }
                _lyricScrollTarget = _displayIndex;
            }
            _lyricScrollPos = LyricScrollAt(now);
        }

        private float LyricScrollAt(float now)
        {
            float u = Clamp01((now - _lyricScrollStart) / LyricScrollDur);
            float e = 1f - (1f - u) * (1f - u) * (1f - u);
            return Lerp(_lyricScrollFrom, (float)_lyricScrollTarget, e);
        }

        /// <summary>某行相对当前滚动中心的偏移（行单位）：当前句 0，上一句 -1，下一句 +1。</summary>
        private float LyricOffset(int index)
        {
            return index - _lyricScrollPos;
        }

        /// <summary>按偏离中心的行数计算淡出权重（0~1）；中心附近保持全亮，超过一行后逐渐淡出。</summary>
        private float LyricScrollWeight(int index)
        {
            float ad = Math.Abs(LyricOffset(index));
            if (ad >= 1.85f) return 0f;
            if (ad <= 0.95f) return 1f;
            float v = Clamp01(1f - (ad - 0.95f) / 0.9f);
            return v * v;
        }

        /// <summary>当前句在滚动过程中的透明度权重：从下方进入时稍暗，到位后全亮。</summary>
        private float LyricActiveWeight()
        {
            float d = Math.Abs(LyricOffset(_displayIndex));
            float wgt = 1f - d * 0.72f;
            if (wgt < 0.34f) wgt = 0.34f;
            if (wgt > 1f) wgt = 1f;
            return wgt;
        }

        /// <summary>画前后句的预览行：随滚动中心平滑移动，文字过长时先缩字号、再折行，绝不截断。</summary>
        private void DrawScrollNeighbor(Graphics g, int w, int index, float centerY,
            float fontSize, float maxWidth, int baseAlpha, Color col, bool shadow)
        {
            if (_lyrics == null || index < 0 || index >= _lyrics.Count) return;
            float d = LyricOffset(index);
            if (Math.Abs(d) > 1.7f) return;
            string text = LyricAt(index);
            if (text.Length == 0) return;
            float weight = LyricScrollWeight(index);
            int alpha = (int)(baseAlpha * weight);
            if (alpha < 4) return;

            float size = fontSize;
            float minSize = Math.Max(9f, fontSize * 0.50f);
            Font ft = F(size);
            while (size > minSize + 0.05f && TW(g, text, ft) > maxWidth)
            {
                size = Math.Max(minSize, size - 1f);
                ft = F(size);
            }
            List<WrapLine> lines;
            if (TW(g, text, ft) > maxWidth)
                lines = WrapText(g, text, ft, maxWidth, 4);
            else
            {
                lines = new List<WrapLine>(1);
                lines.Add(new WrapLine { Text = text, Start = 0 });
            }
            float lineH = ft.Height * 1.10f;
            float totalH = lines.Count * lineH;
            float y0 = centerY - totalH * 0.5f;
            using (var sb = new SolidBrush(Color.FromArgb((int)(alpha * 0.72f), 0, 0, 0)))
            using (var br = new SolidBrush(Color.FromArgb(alpha, col)))
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    string lt = lines[i].Text;
                    float x = (w - TW(g, lt, ft)) * 0.5f;
                    float y = y0 + i * lineH + (lineH - ft.Height) * 0.5f;
                    if (shadow) g.DrawString(lt, ft, sb, x + 1.5f, y + 2.2f, SF);
                    g.DrawString(lt, ft, br, x, y, SF);
                }
            }
        }

        private void EnsureLyricText(string raw, Song song)
        {
            if (object.ReferenceEquals(raw, _lyricRawRef)) return;
            _lyricRawRef = raw;
            if (raw == _lyricRawText) return;
            _lyricRawText = raw;
            _lyricActive = -2;
            _lyricScrollTarget = -1;
            _lyricScrollPos = 0f;
            _lyricScrollFrom = 0f;
            _lyricScrollStart = -10f;
            _wrapKey = "";
            if (string.IsNullOrEmpty(raw))
            {
                _lyrics = null;
                _lyricInstrumental = false;
                return;
            }
            try
            {
                double dur = song != null && song.DurationMs > 0 ? song.DurationMs / 1000.0 : 0;
                bool creditOnly, instrumental;
                _lyrics = Lrc.Parse(raw, dur, out creditOnly, out instrumental);
                _lyricInstrumental = (_lyrics == null || _lyrics.Count == 0) && (instrumental || creditOnly);
            }
            catch
            {
                _lyrics = null;
                _lyricInstrumental = false;
            }
        }

        private string LyricAt(int index)
        {
            if (_lyrics == null || index < 0 || index >= _lyrics.Count) return "";
            return (_lyrics[index].Text ?? "")
                .Replace("\u00A0", " ").Replace("\u2009", " ").Replace("\u2007", " ")
                .Replace("\u202F", " ").Replace("\t", " ")
                .Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private string LyricTranslation(int index)
        {
            if (_lyrics == null || index < 0 || index >= _lyrics.Count) return "";
            return (_lyrics[index].Trans ?? "").Trim();
        }

        private void BuildWrap(Graphics g, int w, int h, string text, int maxLines, float preferred, float maxWidthScale)
        {
            // 可读性优先于固定字号：从首选字号一路缩到 34%，目标是完整放进 maxLines 行。
            // 若缩到最小仍多于 maxLines 行，也保留全部文字（只让步布局，不再用“…”截断）。
            string key = text + "|" + w + "x" + h + "|" + maxLines + "|" + preferred.ToString("0.#") + "|" + maxWidthScale.ToString("0.##");
            if (key == _wrapKey) return;
            _wrapKey = key;
            _wrapped = new List<WrapLine>();
            float maxW = w * maxWidthScale;
            float[] ratios = { 1f, 0.92f, 0.85f, 0.78f, 0.71f, 0.64f, 0.57f, 0.50f, 0.44f, 0.38f, 0.34f };
            float pickedSize = Math.Max(11f, preferred * ratios[ratios.Length - 1]);
            List<WrapLine> picked = null;
            for (int s = 0; s < ratios.Length; s++)
            {
                float size = Math.Max(11f, preferred * ratios[s]);
                Font ft = F(size, FontStyle.Bold);
                List<WrapLine> lines = WrapText(g, text, ft, maxW, maxLines);
                picked = lines;
                pickedSize = size;
                if (lines.Count <= maxLines) break;
            }
            _wrapped = picked ?? new List<WrapLine>();
            _wrapFontSize = pickedSize;
            _wrapWidth = 0;
            Font pft = F(_wrapFontSize, FontStyle.Bold);
            for (int i = 0; i < _wrapped.Count; i++)
                _wrapWidth = Math.Max(_wrapWidth, TW(g, _wrapped[i].Text, pft));
            _wrapLineHeight = _wrapFontSize * 1.28f;
        }

        /// <summary>按宽度折行并返回全部行；绝不截断/省略，行数由调用方选择字号来适配。</summary>
        private List<WrapLine> WrapText(Graphics g, string text, Font ft, float maxW, int maxLines)
        {
            var result = new List<WrapLine>();
            if (string.IsNullOrEmpty(text)) return result;
            int n = text.Length;
            int i = 0;
            while (i < n)
            {
                while (i < n && text[i] == ' ') i++;
                if (i >= n) break;
                int j = i + 1;
                int lastFit = i;
                int lastWordFit = -1;
                while (j <= n)
                {
                    string candidate = text.Substring(i, j - i);
                    if (TW(g, candidate, ft) > maxW && j - i > 1) break;
                    lastFit = j;
                    char ch = text[j - 1];
                    if (ch == ' ' || ch == '-' || ch == '/' || ch == '，' || ch == '。' || ch == '、' || ch == ',' || ch == '.')
                        lastWordFit = j;
                    j++;
                }
                int end;
                if (lastFit >= n) end = n;
                else
                {
                    end = lastWordFit > i ? lastWordFit : lastFit;
                    if (end <= i) end = i + 1;
                }
                string lineText = text.Substring(i, end - i).Trim();
                if (lineText.Length > 0)
                    result.Add(new WrapLine { Text = lineText, Start = i });
                i = end;
                while (i < n && text[i] == ' ') i++;
            }
            return result;
        }

        private void DrawTranslation(Graphics g, int w, int index, float y, float size, bool center, float alphaScale, Color col)
        {
            string text = LyricTranslation(index);
            if (text.Length == 0) return;
            int alpha = (int)(150 * Clamp01(alphaScale));
            if (alpha < 4) return;
            float maxW = w * 0.76f;
            float fs = size;
            float minFs = Math.Max(9.5f, size * 0.62f);
            Font ft = F(fs);
            while (fs > minFs + 0.05f && TW(g, text, ft) > maxW)
            {
                fs = Math.Max(minFs, fs - 0.75f);
                ft = F(fs);
            }
            List<string> lines = new List<string>(1);
            if (TW(g, text, ft) > maxW)
            {
                List<WrapLine> wrapped = WrapText(g, text, ft, maxW, 3);
                for (int i = 0; i < wrapped.Count; i++) lines.Add(wrapped[i].Text);
            }
            else lines.Add(text);
            using (var br = new SolidBrush(Color.FromArgb(alpha, col)))
            {
                float lineH = ft.Height * 1.12f;
                for (int i = 0; i < lines.Count; i++)
                {
                    string lt = lines[i];
                    float x = center ? (w - TW(g, lt, ft)) * 0.5f : w * 0.12f;
                    g.DrawString(lt, ft, br, x, y + i * lineH, SF);
                }
            }
        }

        // 稳定逐字流光：整行一次排版，以裁切高亮推进，保持词距、字号与基线不变。
        private void DrawFlowCharacters(Graphics g, WrapLine line, Font ft, float x, float y,
            int rawLength, float globalProgress, Color baseCol, Color hiCol, float enter, float time)
        {
            if (enter <= 0f || line.Text.Length == 0) return;
            float progress = Clamp01((globalProgress * Math.Max(1, rawLength) - line.Start) /
                line.Text.Length);
            DrawKaraokeLine(g, x, y, line.Text, ft, progress, baseCol, hiCol, (int)(246 * Clamp01(enter)));
        }

        private void DrawKaraokeLine(Graphics g, float x, float y, string text, Font ft,
            float progress, Color baseCol, Color hiCol, int alpha, float unsungAlpha = 0.42f)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (unsungAlpha < 0f) unsungAlpha = 0f;
            if (unsungAlpha > 1f) unsungAlpha = 1f;
            g.DrawString(text, ft, BrushOf(Color.FromArgb((int)(alpha * unsungAlpha), baseCol)), x, y, SF);
            float fullW = TW(g, text, ft);
            float doneW = fullW * Clamp01(progress);
            if (doneW <= 0.1f) return;
            var old = g.Clip;
            g.SetClip(new RectangleF(x - 1f, y - 3f, doneW + 2f, ft.Height * 1.55f), CombineMode.Intersect);
            string brushKey = text + "|" + ft.Size + "|" + x.ToString("0.##") + "|" + y.ToString("0.##")
                + "|" + baseCol.ToArgb() + "|" + hiCol.ToArgb() + "|" + alpha;
            if (brushKey != _karaokeBrushKey || _karaokeBrush == null)
            {
                if (_karaokeBrush != null) { try { _karaokeBrush.Dispose(); } catch { } }
                _karaokeBrush = new LinearGradientBrush(new RectangleF(x, y, Math.Max(1f, fullW), ft.Height * 1.2f),
                    WithAlpha(Mix(hiCol, Color.White, 0.45f), alpha), WithAlpha(hiCol, alpha), 0f);
                _karaokeBrushKey = brushKey;
            }
            g.DrawString(text, ft, _karaokeBrush, x, y, SF);
            g.Clip = old;
        }

        private readonly Dictionary<string, string> _fitPreviewCache = new Dictionary<string, string>();

        private string FitPreview(Graphics g, string text, Font font, float maxWidth)
        {
            if (text == null) return "";
            string key = text + "|" + font.Size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                + "|" + (int)font.Style + "|" + (int)(maxWidth * 10f);
            string cached;
            if (_fitPreviewCache.TryGetValue(key, out cached)) return cached;
            string value = text.Trim();
            while (value.Length > 2 && TW(g, value, font) > maxWidth)
                value = value.Substring(0, value.Length - 2);
            if (_fitPreviewCache.Count >= 128) _fitPreviewCache.Clear();
            _fitPreviewCache.Add(key, value);
            return value;
        }

        private void PaintLyricFallback(Graphics g, int w, int h, VizFrame f, string message)
        {
            string title = _lyricSong == null ? message : (_lyricSong.Name ?? message);
            BuildWrap(g, w, h, title, 2, Math.Min(56f, h * 0.10f), 0.72f);
            Font ft = F(_wrapFontSize, FontStyle.Bold);
            float y = h * 0.44f - _wrapped.Count * _wrapLineHeight * 0.5f;
            Glow(g, w * 0.5f, h * 0.45f, Math.Min(w * 0.35f, h * 0.40f), f.Tint, 45);
            for (int i = 0; i < _wrapped.Count; i++)
            {
                string text = _wrapped[i].Text;
                using (var br = new SolidBrush(Color.FromArgb(224, 232, 237, 248)))
                    g.DrawString(text, ft, br, (w - TW(g, text, ft)) * 0.5f, y + i * _wrapLineHeight, SF);
            }
            Font sf = F(13f);
            string sub = _lyricSong == null ? "MUSE  ·  IMMERSIVE VISUAL" : (_lyricSong.ArtistText ?? "纯音乐 / 暂无歌词");
            using (var br = new SolidBrush(Color.FromArgb(95, 190, 204, 225)))
                g.DrawString(sub, sf, br, (w - TW(g, sub, sf)) * 0.5f, y + _wrapped.Count * _wrapLineHeight + 18f, SF);
        }

        private string _karaokeBrushKey = "";
        private LinearGradientBrush _karaokeBrush;
    }
}
