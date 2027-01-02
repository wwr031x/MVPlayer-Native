// SilkLyrics —— 「流光」歌词平滑滚动、逐字卡拉OK点亮、非重叠排版与歌曲信息角标。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.SilkFlow
{
    public sealed partial class SilkFlowPlugin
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
        private Song _lyricSong;
        private int _lyricActive = -2;
        private int _displayIndex = -1;
        private float _lyricProgress;
        private bool _hasReadableLyric;

        private const float LyricScrollDur = 0.52f;
        private float _lyricScrollPos, _lyricScrollFrom;
        private int _lyricScrollTarget = -1;
        private float _lyricScrollStart = -10f;

        private string _wrapKey = "";
        private List<WrapLine> _wrapped = new List<WrapLine>();
        private float _wrapFontSize, _wrapLineH;
        private int _wrapRawLen = 1;

        private string _trKey = "";
        private List<string> _trLines = new List<string>();
        private float _trFontSize, _trLineH;

        private GraphicsPath _uiPath;
        private readonly StringFormat _sfRight = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Far,
            LineAlignment = StringAlignment.Near,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.None
        };

        private Pen _cardPen;
        private float _lyricScale = 1f, _safeTop = 80f, _safeBottom = 500f;
        private readonly Dictionary<string, float> _twCache = new Dictionary<string, float>();

        private void ResetLyricState()
        {
            _lyrics = null;
            _lyricRawRef = null;
            _lyricRawText = "";
            _lyricActive = -2;
            _displayIndex = -1;
            _lyricScrollTarget = -1;
            _lyricScrollPos = 0f;
            _wrapKey = "";
            _trKey = "";
            _twCache.Clear();
            _hasReadableLyric = false;
            if (_uiPath != null) { try { _uiPath.Dispose(); } catch { } _uiPath = null; }
            _sfRight.Dispose();
            if (_cardPen != null) { try { _cardPen.Dispose(); } catch { } _cardPen = null; }
        }

        private float LyricViewportTop(float h)
        {
            return _safeTop + 4f * _lyricScale;
        }

        private float LyricCenterY(float h)
        {
            return (_safeTop + _safeBottom) * 0.5f;
        }

        private Font F(float size) { return F(size, FontStyle.Regular); }

        private Font F(float size, FontStyle style)
        {
            size = Math.Max(8f, size);
            string key = size.ToString("0.##", CultureInfo.InvariantCulture) + "|" + (int)style;
            Font ft;
            if (!_fonts.TryGetValue(key, out ft))
            {
                ft = new Font(Theme.UiFont, size, style, GraphicsUnit.Pixel);
                _fonts.Add(key, ft);
            }
            return ft;
        }

        private float TW(Graphics g, string text, Font ft)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            string key = (int)ft.Style + "|" + ft.Size.ToString("0.##", CultureInfo.InvariantCulture) + "|" + text;
            float w;
            if (_twCache.TryGetValue(key, out w)) return w;
            w = g.MeasureString(text, ft, 10000, SFLeft).Width;
            if (_twCache.Count > 1500) _twCache.Clear();
            _twCache[key] = w;
            return w;
        }

        private static Color Mix(Color a, Color b, float t)
        {
            t = Clamp01(t);
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t + 0.5f),
                (int)(a.G + (b.G - a.G) * t + 0.5f),
                (int)(a.B + (b.B - a.B) * t + 0.5f));
        }

        private static void AddRoundRect(GraphicsPath p, RectangleF r, float rad)
        {
            p.Reset();
            float d = rad * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d < 0.5f) { p.AddRectangle(r); p.CloseFigure(); return; }
            float x = r.X, y = r.Y, w = r.Width, h = r.Height;
            p.AddArc(x, y, d, d, 180f, 90f);
            p.AddArc(x + w - d, y, d, d, 270f, 90f);
            p.AddArc(x + w - d, y + h - d, d, d, 0f, 90f);
            p.AddArc(x, y + h - d, d, d, 90f, 90f);
            p.CloseFigure();
        }

        private GraphicsPath UiPath { get { return _uiPath ?? (_uiPath = new GraphicsPath()); } }

        private string FitText(Graphics g, string text, Font ft, float maxW)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (TW(g, text, ft) <= maxW) return text;
            string key = text + "|" + ft.Size.ToString("0.#", CultureInfo.InvariantCulture) + "|" + (int)(maxW * 2f);
            string cached;
            if (_fitCache.TryGetValue(key, out cached)) return cached;
            string s = text.Trim();
            while (s.Length > 2 && TW(g, s + "…", ft) > maxW)
                s = s.Substring(0, s.Length - 1);
            string val = s.Length > 0 ? s.TrimEnd() + "…" : "…";
            if (_fitCache.Count >= 256) _fitCache.Clear();
            _fitCache[key] = val;
            return val;
        }

        private void UpdateLyrics(VizFrame f)
        {
            Song song = null;
            try { song = Host != null ? Host.NowPlaying : null; } catch { }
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
            string raw = song != null ? (song.LyricText ?? "") : "";
            EnsureLyricText(raw, song);

            double pos = 0;
            try { pos = Host != null ? Host.PositionSec : 0; } catch { }
            int idx = _lyrics == null ? -1 : Lrc.ActiveIndex(_lyrics, pos);
            if (idx != _lyricActive)
            {
                _lyricActive = idx;
                _wrapKey = "";
                _trKey = "";
            }

            _displayIndex = idx;
            _lyricProgress = 0f;
            if (idx >= 0 && idx < _lyrics.Count)
            {
                LyricLine line = _lyrics[idx];
                _lyricProgress = line.Dur <= 0.05f ? 1f : Clamp01((float)((pos - line.At) / line.Dur));
            }
            else if (idx < 0 && _lyrics != null && _lyrics.Count > 0 && pos < _lyrics[0].At)
            {
                _displayIndex = 0; // 前奏预览第一句（未唱态，不提前点亮）
            }

            UpdateLyricScroll(f.Time);

            _hasReadableLyric = false;
            if (_displayIndex >= 0 && _lyrics != null && _displayIndex < _lyrics.Count)
                _hasReadableLyric = LyricAt(_displayIndex).Length > 0;
        }

        private void EnsureLyricText(string raw, Song song)
        {
            if (object.ReferenceEquals(raw, _lyricRawRef) && raw == _lyricRawText) return;
            _lyricRawRef = raw;
            if (raw == _lyricRawText) return;
            _lyricRawText = raw;
            _lyricActive = -2;
            _lyricScrollTarget = -1;
            _lyricScrollPos = 0f;
            _lyricScrollFrom = 0f;
            _lyricScrollStart = -10f;
            _wrapKey = "";
            _trKey = "";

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
                float uCur = Clamp01((now - _lyricScrollStart) / LyricScrollDur);
                float cur = Lerp(_lyricScrollFrom, _lyricScrollTarget, 1f - (1f - uCur) * (1f - uCur) * (1f - uCur));
                int jump = Math.Abs(_displayIndex - _lyricScrollTarget);
                if (_displayIndex < _lyricScrollTarget || jump > 2)
                    _lyricScrollFrom = _displayIndex;
                else
                    _lyricScrollFrom = cur;
                _lyricScrollTarget = _displayIndex;
                _lyricScrollStart = now;
            }
            float u = Clamp01((now - _lyricScrollStart) / LyricScrollDur);
            float e = 1f - (1f - u) * (1f - u) * (1f - u);
            _lyricScrollPos = Lerp(_lyricScrollFrom, _lyricScrollTarget, e);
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
            return (_lyrics[index].Trans ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private List<WrapLine> WrapText(Graphics g, string text, Font ft, float maxW)
        {
            List<WrapLine> result = new List<WrapLine>();
            if (string.IsNullOrEmpty(text)) return result;
            int n = text.Length;
            int i = 0;
            while (i < n)
            {
                while (i < n && text[i] == ' ') i++;
                if (i >= n) break;
                int j = i + 1;
                int lastFit = i, lastWordFit = -1;
                while (j <= n)
                {
                    string cand = text.Substring(i, j - i);
                    if (TW(g, cand, ft) > maxW && j - i > 1) break;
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
                string lt = text.Substring(i, end - i).Trim();
                if (lt.Length > 0) result.Add(new WrapLine { Text = lt, Start = i });
                i = end;
                while (i < n && text[i] == ' ') i++;
            }
            return result;
        }

        private void BuildWrap(Graphics g, string text, float preferred, float maxW, int maxLines)
        {
            string key = text + "|" + (int)(maxW) + "|" + preferred.ToString("0.#", CultureInfo.InvariantCulture) + "|" + maxLines;
            if (key == _wrapKey) return;
            _wrapKey = key;
            _wrapRawLen = Math.Max(1, text.Length);

            float[] ratios = { 1f, 0.92f, 0.85f, 0.78f, 0.71f, 0.64f, 0.57f, 0.50f, 0.44f, 0.39f };
            float minSz = 12f * _lyricScale;
            List<WrapLine> picked = null;
            float pickedSize = Math.Max(minSz, preferred * ratios[ratios.Length - 1]);
            for (int s = 0; s < ratios.Length; s++)
            {
                float size = Math.Max(minSz, preferred * ratios[s]);
                Font ft = F(size, FontStyle.Bold);
                List<WrapLine> lines = WrapText(g, text, ft, maxW);
                picked = lines;
                pickedSize = size;
                if (lines.Count <= maxLines) break;
            }
            _wrapped = picked ?? new List<WrapLine>();
            _wrapFontSize = pickedSize;
            _wrapLineH = _wrapFontSize * 1.28f;
        }

        private void BuildTransWrap(Graphics g, string text, float preferred, float maxW)
        {
            string key = text + "|" + (int)maxW + "|" + preferred.ToString("0.#", CultureInfo.InvariantCulture);
            if (key == _trKey) return;
            _trKey = key;
            _trLines = new List<string>();
            float[] ratios = { 1f, 0.9f, 0.8f, 0.72f, 0.64f, 0.56f };
            for (int i = 0; i < ratios.Length; i++)
            {
                float sz = Math.Max(10.5f * _lyricScale, preferred * ratios[i]);
                Font ft = F(sz);
                List<WrapLine> w = WrapText(g, text, ft, maxW);
                _trLines.Clear();
                for (int k = 0; k < w.Count; k++) _trLines.Add(w[k].Text);
                _trFontSize = sz;
                if (w.Count <= 2 || i == ratios.Length - 1) break;
            }
            if (_trLines.Count > 2) _trLines = _trLines.GetRange(0, 2);
            _trLineH = _trFontSize * 1.22f;
        }

        private void DrawKaraoke(Graphics g, string text, Font ft, float x, float y, float progress,
            Color baseCol, Color hiCol, int alpha)
        {
            float fullW = TW(g, text, ft);
            if (fullW <= 0.5f) return;
            float k = _lyricScale;

            // 1 次斜下暗影 + 1 次未唱底字 + 1 次已唱子串点亮（全部纯色画刷、无裁剪区域，走 GDI+ 字形缓存快路径）
            SolidBrush sh = BrushFor(Color.FromArgb((int)(alpha * 0.68f), 0, 0, 0));
            g.DrawString(text, ft, sh, x + 1.4f * k, y + 2.2f * k, SFLeft);

            Color unsung = Mix(baseCol, Color.White, 0.54f);
            SolidBrush ub = BrushFor(Color.FromArgb((int)(alpha * 0.97f), unsung));
            g.DrawString(text, ft, ub, x, y, SFLeft);

            float p = Clamp01(progress);
            if (p <= 0.002f || text.Length == 0) return;
            int n = (int)Math.Round(text.Length * p);
            if (n < 1) n = 1;
            if (n > text.Length) n = text.Length;
            string sung = n >= text.Length ? text : text.Substring(0, n);
            Color sungCol = Mix(Mix(hiCol, Color.White, 0.42f), baseCol, 1f - alpha / 255f);
            SolidBrush sb = BrushFor(sungCol);
            g.DrawString(sung, ft, sb, x, y, SFLeft);
        }

        private void PaintSilkUi(Graphics g, int w, int h, VizFrame f)
        {
            float uis = _uis > 0.05f ? _uis : 1f;
            // 顶栏玻璃底边在 56*uis，底部悬浮胶囊顶边在 h - 108*uis：歌词与角标全部落在中间自由区
            // 满铺模式：让开顶栏玻璃与底部胶囊；旧宿主舞台区域模式：画布本身已不含它们，只留小边距。
            _safeTop = _fullBleedActive ? 66f * uis : 14f * uis;
            _safeBottom = Math.Max(_safeTop + 120f * uis, h - (_fullBleedActive ? 116f : 14f) * uis);
            _lyricScale = uis * Clamp(((_safeBottom - _safeTop) / uis) / 440f, 0.85f, 1.20f);

            Color lc = f.LyricColor;
            Color hi = f.LyricHiColor;
            if (lc.A == 0) lc = Color.FromArgb(0x7f, 0xd8, 0xff);
            if (hi.A == 0) hi = Mix(lc, Color.White, 0.72f);
            g.TextRenderingHint = TextRenderingHint.AntiAlias;

            PaintTopSongCard(g, w, f, hi);

            // 操作提示胶囊放在右上安全区，进入模式后展示 5.6s 再淡出，不常驻遮挡绸面
            float hintAge = f.Time - _modeEnteredTime;
            float hFade = hintAge < 5.6f ? 1f : Clamp01((7.0f - hintAge) / 1.4f);
            if (w >= 760 * uis && hFade > 0.01f)
            {
                const string hint = "点击起涟漪 · 拖动拨绸 · 滚轮调密度 · 双击复位";
                float k = _lyricScale;
                Font hf = F(11f * k);
                float hw = TW(g, hint, hf);
                float rx = w - 24f * k - hw - 12f * k;
                float ry = _safeTop + 62f * k;
                RectangleF hr = new RectangleF(rx - 12f * k, ry, hw + 24f * k, 27f * k);
                GraphicsPath hp = UiPath;
                AddRoundRect(hp, hr, 13.5f * k);
                g.FillPath(BrushFor(Color.FromArgb((int)(125 * hFade), 8, 12, 22)), hp);
                g.DrawString(hint, hf, BrushFor(Color.FromArgb((int)(196 * hFade), 236, 244, 252)), rx, ry + 7f * k, SFLeft);
            }

            if (_lyrics != null && _lyrics.Count > 0 && _displayIndex >= 0 && _displayIndex < _lyrics.Count)
            {
                PaintLyricStack(g, w, h, f, lc, hi);
            }
            else
            {
                PaintFallbackTitle(g, w, h, f, lc, hi);
            }

            // 滚轮/双击的短暂提示胶囊（避开底部进度条与时间文字）
            if (f.Time < _hudUntil && !string.IsNullOrEmpty(_hudText))
            {
                float fade = Clamp01((_hudUntil - f.Time) / 0.35f);
                int a = (int)(fade * 235f);
                if (a > 4)
                {
                    float k = _lyricScale;
                    Font tf = F(11.5f * k, FontStyle.Bold);
                    float tw = TW(g, _hudText, tf);
                    var r = new RectangleF(w * 0.5f - tw * 0.5f - 16f * k, _safeBottom - 38f * k, tw + 32f * k, 28f * k);
                    GraphicsPath p = UiPath;
                    AddRoundRect(p, r, 14f * k);
                    g.FillPath(BrushFor(Color.FromArgb((int)(fade * 150f), 8, 10, 18)), p);
                    g.DrawString(_hudText, tf, BrushFor(Color.FromArgb(a, 238, 242, 255)), r.X + 16f * k, r.Y + 6.5f * k, SFLeft);
                }
            }
        }

        private Bitmap _cardBmp;
        private string _cardCacheKey = "";
        private Image _cardCoverRef;

        private void PaintTopSongCard(Graphics g, int w, VizFrame f, Color hi)
        {
            Song song = null;
            try { song = Host != null ? Host.NowPlaying : null; } catch { }
            string title = song != null && !string.IsNullOrEmpty(song.Name) ? song.Name : "流光";
            string artist = song != null ? (song.ArtistText ?? "") : "让丝绸随节奏呼吸";

            float k = _lyricScale;
            float cardX = 20f * k, cardY = _safeTop + 4f * k, cardH = 62f * k, thumbSz = 48f * k;
            Font tf = F(13.5f * k, FontStyle.Bold);
            Font af = F(11f * k);
            float maxTW = Math.Min(260f * k, Math.Max(110f * k, w * 0.24f));
            string tFit = FitText(g, title, tf, maxTW);
            string aFit = FitText(g, artist, af, maxTW);
            float tw = TW(g, tFit, tf), aw = TW(g, aFit, af);
            float textW = Math.Min(maxTW, Math.Max(Math.Max(tw, aw), 78f * k));
            float cardW = 9f * k + thumbSz + 10f * k + textW + 12f * k;

            int cwPx = Math.Max(32, (int)Math.Ceiling(cardW + 8f));
            int chPx = Math.Max(24, (int)Math.Ceiling(cardH + 12f));
            string ck = title + "|" + artist + "|" + cwPx + "x" + chPx + "|" + ((int)(k * 1000f)) + "|" + hi.ToArgb();

            if (_cardBmp == null || _cardBmp.Width != cwPx || _cardBmp.Height != chPx ||
                _cardCacheKey != ck || !object.ReferenceEquals(f.Cover, _cardCoverRef))
            {
                string tDraw = tw <= textW ? tFit : FitText(g, title, tf, textW);
                string aDraw = aw <= textW ? aFit : FitText(g, artist, af, textW);
                Bitmap nb = new Bitmap(cwPx, chPx, PixelFormat.Format32bppPArgb);
                using (Graphics cg = Graphics.FromImage(nb))
                {
                    cg.SmoothingMode = SmoothingMode.AntiAlias;
                    cg.TextRenderingHint = TextRenderingHint.AntiAlias;
                    cg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    float cX = 2f, cY = 4f;
                    float thumbX = cX + 9f * k, thumbY = cY + 7f * k;
                    float tx = thumbX + thumbSz + 10f * k;

                    using (GraphicsPath p = new GraphicsPath())
                    {
                        AddRoundRect(p, new RectangleF(cX, cY + 3f * k, cardW, cardH), 16f * k);
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(66, 0, 0, 0))) cg.FillPath(b, p);

                        AddRoundRect(p, new RectangleF(cX, cY, cardW, cardH), 16f * k);
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(118, 10, 13, 24))) cg.FillPath(b, p);
                        using (Pen pn = new Pen(Color.FromArgb(48, 255, 255, 255), 1f)) cg.DrawPath(pn, p);
                    }

                    int thumbPx = Math.Max(16, (int)Math.Round(thumbSz));
                    Bitmap thumb = GetCoverThumb(f.Cover, thumbPx);
                    if (thumb != null)
                        cg.DrawImage(thumb, new RectangleF(thumbX, thumbY, thumbSz, thumbSz));
                    else
                    {
                        using (GraphicsPath tp = new GraphicsPath())
                        {
                            AddRoundRect(tp, new RectangleF(thumbX, thumbY, thumbSz, thumbSz), 10f * k);
                            using (SolidBrush b = new SolidBrush(Mix(hi, Color.Black, 0.42f))) cg.FillPath(b, tp);
                        }
                        using (Font mf = new Font("Segoe UI", 18f * k, FontStyle.Bold))
                        using (SolidBrush wb = new SolidBrush(Color.White))
                            cg.DrawString("M", mf, wb, thumbX + thumbSz * 0.31f, thumbY + thumbSz * 0.18f, SFLeft);
                    }

                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
                        cg.DrawString(tDraw, tf, sb, tx + 1f * k, cY + 9f * k + 1.8f * k, SFLeft);
                    using (SolidBrush tb = new SolidBrush(Color.FromArgb(250, 248, 250, 255)))
                        cg.DrawString(tDraw, tf, tb, tx, cY + 9f * k, SFLeft);
                    using (SolidBrush ab = new SolidBrush(Color.FromArgb(218, 228, 236, 248)))
                        cg.DrawString(aDraw, af, ab, tx, cY + 29f * k, SFLeft);

                    using (SolidBrush hb = new SolidBrush(Color.FromArgb(225, hi)))
                        cg.FillRectangle(hb, new RectangleF(tx, cY + cardH - 13f * k, 20f * k, 2.4f * k));
                    using (Font lf = new Font("Microsoft YaHei UI", 9.5f * k))
                    using (SolidBrush lb = new SolidBrush(Color.FromArgb(190, Mix(hi, Color.White, 0.45f))))
                        cg.DrawString("流光", lf, lb, tx + 26f * k, cY + cardH - 18.5f * k, SFLeft);
                }

                Bitmap old = _cardBmp;
                _cardBmp = nb;
                _cardCacheKey = ck;
                _cardCoverRef = f.Cover;
                if (old != null) { try { old.Dispose(); } catch { } }
            }

            g.DrawImageUnscaled(_cardBmp, (int)Math.Round(cardX - 2f), (int)Math.Round(cardY - 4f));
        }

        private Bitmap GetCoverThumb(Image cover, int size)
        {
            if (cover == null) return null;
            if (_coverThumb != null && object.ReferenceEquals(cover, _coverThumbSrc) && _coverThumbSize == size)
                return _coverThumb;

            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (Graphics cg = Graphics.FromImage(bmp))
            {
                cg.SmoothingMode = SmoothingMode.AntiAlias;
                cg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                cg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                GraphicsPath clip = new GraphicsPath();
                AddRoundRect(clip, new RectangleF(0f, 0f, size, size), size * 0.22f);
                cg.SetClip(clip);
                float iw = cover.Width, ih = cover.Height;
                float s = Math.Max(size / Math.Max(1f, iw), size / Math.Max(1f, ih));
                float dw = iw * s, dh = ih * s;
                cg.DrawImage(cover, (size - dw) * 0.5f, (size - dh) * 0.5f, dw, dh);
                cg.ResetClip();
                using (Pen p = new Pen(Color.FromArgb(52, 255, 255, 255), 1.2f))
                    cg.DrawPath(p, clip);
                clip.Dispose();
            }

            if (_coverThumb != null) { try { _coverThumb.Dispose(); } catch { } }
            _coverThumb = bmp;
            _coverThumbSrc = cover;
            _coverThumbSize = size;
            return bmp;
        }

        private void PaintLyricStack(Graphics g, int w, int h, VizFrame f, Color lc, Color hi)
        {
            string current = LyricAt(_displayIndex);
            float k = _lyricScale;
            float vpTop = LyricViewportTop(h);
            float vpBottom = _safeBottom - 4f * k;
            float centerY = LyricCenterY(h);

            if (current.Length == 0)
            {
                // 纯音乐间奏：只淡淡浮出相邻句，不抢画面
                for (int idx = _displayIndex - 1; idx <= _displayIndex + 1; idx += 2)
                {
                    string t = LyricAt(idx);
                    if (t.Length == 0) continue;
                    float off = idx - _lyricScrollPos;
                    float y = centerY + off * 58f * k;
                    Font nf = F(16f * k);
                    string ft = FitText(g, t, nf, w * 0.58f);
                    float tw = TW(g, ft, nf);
                    int a = Math.Abs(off) < 1.4f ? 135 : 70;
                    Color nc = Mix(lc, Color.White, 0.55f);
                    float nx = (w - tw) * 0.5f;
                    g.DrawString(ft, nf, BrushFor(Color.FromArgb((int)(a * 0.9f), 0, 0, 0)), nx + 1f * k, y + 1.5f * k, SFLeft);
                    g.DrawString(ft, nf, BrushFor(Color.FromArgb(a, nc)), nx, y, SFLeft);
                }
                return;
            }

            float sideClear = w > 620 * k ? 110f * k : 24f * k;
            float maxW = Math.Min(w * 0.64f, w - 2f * sideClear);
            maxW = Clamp(maxW, 180f * k, 860f * k);

            float pref = Math.Min(32f * k, (_safeBottom - _safeTop) * 0.082f);
            if (pref < 22f * k) pref = 22f * k;
            BuildWrap(g, current, pref, maxW, 3);
            Font activeFont = F(_wrapFontSize, FontStyle.Bold);

            string tr = LyricTranslation(_displayIndex);
            float trH = 0f;
            if (tr.Length > 0)
            {
                float trPref = Math.Max(12.5f * k, _wrapFontSize * 0.45f);
                BuildTransWrap(g, tr, trPref, maxW * 0.94f);
                trH = _trLines.Count * _trLineH + 6f * k;
            }

            float activeH = _wrapped.Count * _wrapLineH;
            float blockH = activeH + trH;
            float stepPx = blockH + 44f * k;
            float delta = _displayIndex - _lyricScrollPos;
            if (delta > 1.3f) delta = 1.3f;
            if (delta < -1.3f) delta = -1.3f;
            float activeTop = centerY - blockH * 0.5f + delta * stepPx;

            // 保证当前句整块始终在歌词安全视口内，不被上下裁剪
            float minTop = vpTop + 2f * k, maxTop = Math.Max(minTop, vpBottom - blockH - 2f * k);
            if (activeTop < minTop) activeTop = minTop;
            if (activeTop > maxTop) activeTop = maxTop;

            float activeW = 1f - Math.Abs(delta) * 0.42f;
            if (activeW < 0.45f) activeW = 0.45f;
            if (_lyricActive < 0) activeW *= 0.76f; // 前奏预览首句稍暗

            Color neighborCol = Mix(lc, Color.White, 0.74f);
            float nFont1Sz = Math.Max(13.5f * k, _wrapFontSize * 0.54f);
            float nFont2Sz = Math.Max(11.5f * k, _wrapFontSize * 0.44f);
            Font nf1 = F(nFont1Sz), nf2 = F(nFont2Sz);
            float nh1 = nFont1Sz * 1.32f, nh2 = nFont2Sz * 1.35f;
            float gap = Math.Max(13f * k, 15f * k);
            float maxNW = Math.Min(maxW * 0.94f, w * 0.62f);

            // 相邻前句（在 activeTop 之上）
            float prev1Bottom = activeTop - gap;
            float prev2Bottom = prev1Bottom - nh1 - 8f * k;
            DrawNeighborLine(g, w, _displayIndex - 1, prev1Bottom - nh1, nf1, maxNW, 204, neighborCol, vpTop, vpBottom);
            DrawNeighborLine(g, w, _displayIndex - 2, prev2Bottom - nh2, nf2, maxNW, 132, neighborCol, vpTop, vpBottom);

            // 相邻后句（在整块 activeH + 翻译 之下）
            float belowTop = activeTop + blockH;
            DrawNeighborLine(g, w, _displayIndex + 1, belowTop + gap, nf1, maxNW, 214, neighborCol, vpTop, vpBottom);
            DrawNeighborLine(g, w, _displayIndex + 2, belowTop + gap + nh1 + 8f * k, nf2, maxNW, 140, neighborCol, vpTop, vpBottom);

            // 当前句逐字点亮
            int alpha = (int)(255f * Clamp01(activeW));
            for (int i = 0; i < _wrapped.Count; i++)
            {
                WrapLine line = _wrapped[i];
                float x = (w - TW(g, line.Text, activeFont)) * 0.5f;
                float y = activeTop + i * _wrapLineH + (_wrapLineH - activeFont.Height) * 0.5f;
                float p = line.Text.Length == 0 ? 0f : Clamp01((_lyricProgress * Math.Max(1, _wrapRawLen) - line.Start) / line.Text.Length);
                DrawKaraoke(g, line.Text, activeFont, x, y, p, lc, hi, alpha);
            }

            if (tr.Length > 0 && _trLines.Count > 0)
            {
                Font trf = F(_trFontSize);
                Color tc = Mix(lc, Color.White, 0.74f);
                float ty = activeTop + activeH + 4f;
                SolidBrush trSh = BrushFor(Color.FromArgb((int)(125 * activeW), 0, 0, 0));
                SolidBrush trB = BrushFor(Color.FromArgb((int)(212 * activeW), tc));
                for (int i = 0; i < _trLines.Count; i++)
                {
                    string lt = _trLines[i];
                    float lx = (w - TW(g, lt, trf)) * 0.5f;
                    float yy = ty + i * _trLineH;
                    g.DrawString(lt, trf, trSh, lx + 1f * k, yy + 1.8f * k, SFLeft);
                    g.DrawString(lt, trf, trB, lx, yy, SFLeft);
                }
            }

            // 相邻句已按 vpTop/vpBottom 边缘自然淡入淡出，当前句位置也夹在视口内，无需 GDI+ 裁剪区域（裁剪会让 DrawString 走慢速软件路径）
        }

        private void DrawNeighborLine(Graphics g, int w, int idx, float y, Font font, float maxW, int baseAlpha,
            Color col, float vpTop, float vpBottom)
        {
            if (_lyrics == null || idx < 0 || idx >= _lyrics.Count) return;
            string text = LyricAt(idx);
            if (text.Length == 0) return;

            float lineH = font.Height * 1.25f;
            float cy = y + lineH * 0.5f;
            // 靠近上下视口边缘时自然淡出，不硬切
            float fadeW = 34f * _lyricScale;
            float edge = 1f;
            float topFade = (cy - vpTop) / fadeW;
            float botFade = (vpBottom - cy) / fadeW;
            if (topFade < edge) edge = topFade;
            if (botFade < edge) edge = botFade;
            edge = Clamp01(edge);
            int a = (int)(baseAlpha * edge);
            if (a < 6) return;

            Font ft = font;
            if (TW(g, text, ft) > maxW)
            {
                float sz = ft.Size * 0.92f;
                float minSz = 10.5f * _lyricScale;
                while (sz > minSz)
                {
                    Font cand = F(sz);
                    if (TW(g, text, cand) <= maxW) { ft = cand; break; }
                    sz -= 0.6f;
                }
            }
            string s = FitText(g, text, ft, maxW);
            float x = (w - TW(g, s, ft)) * 0.5f;
            float k = _lyricScale;
            SolidBrush sh = BrushFor(Color.FromArgb((int)(a * 0.66f), 0, 0, 0));
            g.DrawString(s, ft, sh, x + 1.1f * k, y + 1.3f * k, SFLeft);
            g.DrawString(s, ft, sh, x - 1.0f * k, y - 0.9f * k, SFLeft);
            g.DrawString(s, ft, BrushFor(Color.FromArgb(a, col)), x, y, SFLeft);
        }

        private void PaintFallbackTitle(Graphics g, int w, int h, VizFrame f, Color lc, Color hi)
        {
            Song song = _lyricSong;
            string title = song != null && !string.IsNullOrEmpty(song.Name) ? song.Name : "流光 · Silk Flow";
            string sub;
            if (_lyricInstrumental) sub = "纯音乐 · 让丝绸随旋律起伏";
            else if (song != null) sub = song.ArtistText ?? "";
            else sub = "点击绸面泛起涟漪 · 鼓点扩散波纹 · 丝光随频谱流淌";

            float k = _lyricScale;
            float maxW = Math.Min(w * 0.62f, 780f * k);
            float size = Math.Min(30f * k, (_safeBottom - _safeTop) * 0.075f);
            if (size < 20f * k) size = 20f * k;
            Font tf = F(size, FontStyle.Bold);
            while (size > 15f * k && TW(g, title, tf) > maxW)
            {
                size -= 1f * k;
                tf = F(size, FontStyle.Bold);
            }
            string s = FitText(g, title, tf, maxW);
            float tw = TW(g, s, tf);
            float x = (w - tw) * 0.5f;
            float y = LyricCenterY(h) - size * 0.6f;

            SolidBrush fsh = BrushFor(Color.FromArgb(155, 0, 0, 0));
            g.DrawString(s, tf, fsh, x + 1.5f * k, y + 2.5f * k, SFLeft);
            g.DrawString(s, tf, fsh, x - 1.2f * k, y + 2f * k, SFLeft);
            g.DrawString(s, tf, BrushFor(Mix(hi, Color.White, 0.35f)), x, y, SFLeft);

            if (sub.Length > 0)
            {
                Font sf = F(13.5f * k);
                string ss = FitText(g, sub, sf, maxW);
                float sw = TW(g, ss, sf);
                float sx = (w - sw) * 0.5f;
                float sy = y + size + 20f * k;
                g.DrawString(ss, sf, BrushFor(Color.FromArgb(135, 0, 0, 0)), sx + 1f * k, sy + 1.8f * k, SFLeft);
                g.DrawString(ss, sf, BrushFor(Color.FromArgb(230, 236, 242, 250)), sx, sy, SFLeft);
            }
        }
    }
}
