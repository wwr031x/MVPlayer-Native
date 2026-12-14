// ---------------------------------------------------------------
// 官方可视化 · 舞台奇观（OfficialStage）
//
// 与旧的 lyrics-flow/particle/echo「同一套居中逐字排版的变体」不同，
// 本插件三个模式的视觉主体完全不同，且无歌词时也有完整画面：
//
//   stage-ink    墨韵：宣纸纹理 + 洇墨晕染的当前句，东方留白
//   stage-vinyl  黑胶星轨：旋转封面黑胶 + 环形频谱 + 节拍冲击波
//   stage-hanabi 花火聚字：烟花升空爆炸，粒子聚合为当前句字形
//
// 数据来源（不碰取流/接口/播放/命中）：
//   Host.NowPlaying.LyricText / Host.PositionSec / Host.IsPlaying
//   Lrc.Parse / Lrc.ActiveIndex（宿主自带，引用 MVPlayer.exe）
//
// 约定：VizPaint 的 Graphics 已 Clear；插件自己画满整屏。
// 严格 C#5：无字符串插值 / ?. / 表达式体 / 自动属性初始化 / out var。
// ---------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.OfficialStage
{
    [MVPlugin("official-stage", "官方可视化 · 舞台奇观")]
    public sealed partial class OfficialStage : MVPluginBase
    {
        private static readonly string[] Ids = { "stage-ink", "stage-vinyl", "stage-hanabi" };
        private static readonly string[] Names = { "墨韵", "黑胶星轨", "花火聚字" };
        private static readonly string[] Hints = {
            "宣纸洇墨，歌词如墨迹晕开，留白东方意境",
            "旋转黑胶封面与环形频谱，底鼓时冲击波扩散",
            "烟花升空炸开，粒子聚成当前歌词，唱完散落"
        };

        public override string[] VizIds { get { return Ids; } }
        public override string[] VizNames { get { return Names; } }
        public override string[] VizHints { get { return Hints; } }

        // ---- 歌词数据（同一 string 引用零解析） ----
        private List<LyricLine> _lines;
        private string _rawRef;
        private string _rawText = "";
        private bool _instrumental;
        private int _active = -1;
        private double _changeAt;
        private readonly Stopwatch _sw = Stopwatch.StartNew();

        // ---- 字体 / 文本测量 ----
        private readonly Dictionary<string, Font> _fonts = new Dictionary<string, Font>();
        private static StringFormat _sf;

        // ---- 频谱平滑 ----
        private readonly float[] _smooth = new float[8];

        // ---- 当前句换行/宽度缓存（单槽，切句或切模式才重建） ----
        private string _curKey = "";
        private CurLine _cur;

        // ---- 通用随机 ----
        private static readonly Random Rng = new Random(20261209);

        // 烘焙的白色径向软圆（染色后复用，避免每帧 PathGradientBrush 大填充）
        private Bitmap _glowTex;

        public override void Load(IPluginHost host)
        {
            base.Load(host);
            Host.Log("[official-stage] 已注册 3 个舞台模式：ink / vinyl / hanabi");
        }

        public override void Unload()
        {
            foreach (KeyValuePair<string, Font> kv in _fonts)
            {
                try { kv.Value.Dispose(); } catch { }
            }
            _fonts.Clear();
            DisposeInkCache();
            DisposeVinylCache();
            DisposeHanabiCache();
            if (_glowTex != null) { _glowTex.Dispose(); _glowTex = null; }
        }

        private Font F(float size, FontStyle style)
        {
            string key = size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "|" + (int)style;
            Font ft;
            if (!_fonts.TryGetValue(key, out ft))
            {
                ft = new Font(Theme.UiFont, size, style, GraphicsUnit.Pixel);
                _fonts[key] = ft;
            }
            return ft;
        }

        private static StringFormat SF
        {
            get
            {
                if (_sf == null)
                {
                    _sf = StringFormat.GenericTypographic;
                    _sf.FormatFlags |= StringFormatFlags.NoWrap;
                }
                return _sf;
            }
        }

        private static float TW(Graphics g, string s, Font ft)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            return g.MeasureString(s, ft, int.MaxValue, SF).Width;
        }

        private static string Ellipsis(Graphics g, string s, Font ft, float maxW)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (TW(g, s, ft) <= maxW) return s;
            while (s.Length > 1 && TW(g, s + "…", ft) > maxW)
                s = s.Substring(0, s.Length - 1);
            return s + "…";
        }

        private static float Noise(float n)
        {
            long x = (long)(n * 374761393.0) + 668265263L;
            x = (x ^ (x >> 13)) * 1274126177L;
            x = x ^ (x >> 16);
            return (x & 0x7fffffffL) / (float)0x7fffffff;
        }

        // ============================================================
        // 每帧入口
        // ============================================================
        public override void VizPaint(string id, Graphics g, int w, int h, VizFrame f)
        {
            if (w < 8 || h < 8 || f == null) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.Clear(Theme.BgDeep);

            Song song = null;
            try { song = Host.NowPlaying; } catch { }

            string raw = song == null ? "" : (song.LyricText ?? "");
            EnsureLyrics(raw, song);

            double pos = 0;
            bool playing = false;
            try { pos = Host.PositionSec; } catch { }
            try { playing = Host.IsPlaying; } catch { }

            int idx = Lrc.ActiveIndex(_lines, pos);
            if (idx != _active)
            {
                _active = idx;
                _changeAt = _sw.Elapsed.TotalSeconds;
            }

            float prog = idx >= 0 ? LineProgress(idx, pos) : 0f;

            float age = (float)(_sw.Elapsed.TotalSeconds - _changeAt);
            if (age < 0f) age = 0f;
            if (age > 0.45f) age = 0.45f;
            float k = age / 0.45f;
            float enter = 1f - (1f - k) * (1f - k) * (1f - k);

            for (int i = 0; i < 8; i++)
            {
                float v = f.Level8[i];
                if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
                _smooth[i] += (v - _smooth[i]) * 0.32f;
            }

            Color tint = f.Tint;

            if (id == "stage-ink")
                PaintInk(g, w, h, f, song, idx, prog, enter, playing, tint);
            else if (id == "stage-vinyl")
                PaintVinyl(g, w, h, f, song, idx, prog, enter, playing, tint);
            else
                PaintHanabi(g, w, h, f, song, idx, prog, enter, playing, tint);
        }

        // ============================================================
        // 歌词数据
        // ============================================================
        private void EnsureLyrics(string raw, Song song)
        {
            if (object.ReferenceEquals(raw, _rawRef)) return;
            _rawRef = raw;

            if (string.IsNullOrEmpty(raw))
            {
                _lines = null;
                _rawText = "";
                _instrumental = false;
                _active = -1;
                _curKey = "";
                _cur = null;
                return;
            }

            if (_rawText == raw) return;
            _rawText = raw;

            try
            {
                double dur = 0;
                if (song != null && song.DurationMs > 0) dur = song.DurationMs / 1000.0;
                bool creditOnly, instrumental;
                List<LyricLine> parsed = Lrc.Parse(raw, dur, out creditOnly, out instrumental);
                _lines = parsed;
                _instrumental = instrumental || creditOnly;
                _active = -1;
                _curKey = "";
                _cur = null;
            }
            catch
            {
                _lines = null;
                _instrumental = false;
            }
        }

        private float LineProgress(int idx, double pos)
        {
            if (_lines == null || idx < 0 || idx >= _lines.Count) return 0f;
            LyricLine ln = _lines[idx];
            if (ln.Dur <= 0.05) return 1f;
            float p = (float)((pos - ln.At) / ln.Dur);
            if (p < 0f) p = 0f;
            if (p > 1f) p = 1f;
            return p;
        }

        // ============================================================
        // 当前句换行 / 宽度缓存
        // ============================================================
        private sealed class WLine
        {
            public string Text;
            public int Start;
            public float[] Widths;
        }

        private sealed class CurLine
        {
            public List<WLine> Lines;
            public float Size;
            public float LineH;
            public float TotalH;
            public string Trans;
            public bool HasTrans;
            public int RawLen;
        }

        private CurLine BuildCur(Graphics g, int w, float maxW, int maxLines, float[] sizes, int idx)
        {
            if (_lines == null || idx < 0 || idx >= _lines.Count) return null;
            LyricLine ll = _lines[idx];
            string text = (ll.Text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (text.Length == 0) return null;

            string trans = (ll.Trans ?? "").Trim();
            string key = idx + "@" + w + "#" + text.Length + "#" + trans.Length
                + "#" + maxLines + "#" + maxW.ToString("0") + "#" + sizes[0].ToString("0");
            if (key == _curKey && _cur != null) return _cur;

            float chosen = sizes[sizes.Length - 1];
            List<WLine> wrapped = null;
            for (int si = 0; si < sizes.Length; si++)
            {
                float sz = sizes[si];
                Font ft = F(sz, FontStyle.Bold);
                List<WLine> wl = Wrap(g, text, ft, maxW, maxLines);
                if (wl.Count <= maxLines)
                {
                    wrapped = wl;
                    chosen = sz;
                    break;
                }
            }
            if (wrapped == null)
            {
                chosen = sizes[sizes.Length - 1];
                wrapped = Wrap(g, text, F(chosen, FontStyle.Bold), maxW, maxLines);
            }

            Font bold = F(chosen, FontStyle.Bold);
            for (int i = 0; i < wrapped.Count; i++)
                wrapped[i].Widths = CharWidths(g, wrapped[i].Text, bold);

            var cur = new CurLine();
            cur.Lines = wrapped;
            cur.Size = chosen;
            cur.LineH = chosen * 1.42f;
            cur.TotalH = cur.LineH * wrapped.Count;
            cur.Trans = trans;
            cur.HasTrans = trans.Length > 0;
            cur.RawLen = text.Length;

            _curKey = key;
            _cur = cur;
            return cur;
        }

        private static List<WLine> Wrap(Graphics g, string text, Font ft, float maxW, int maxLines)
        {
            var res = new List<WLine>();
            int n = text.Length;
            int i = 0;
            while (i < n)
            {
                int j = i;
                while (j < n)
                {
                    string cand = text.Substring(i, j - i + 1);
                    if (TW(g, cand, ft) > maxW && j > i) break;
                    j++;
                }

                if (j >= n)
                {
                    res.Add(new WLine { Text = text.Substring(i), Start = i });
                    break;
                }

                if (res.Count == maxLines - 1)
                {
                    string last = text.Substring(i);
                    while (last.Length > 1 && TW(g, last + "…", ft) > maxW)
                        last = last.Substring(0, last.Length - 1);
                    res.Add(new WLine { Text = last + "…", Start = i });
                    break;
                }

                res.Add(new WLine { Text = text.Substring(i, j - i), Start = i });
                i = j;
            }
            return res;
        }

        private static float[] CharWidths(Graphics g, string s, Font ft)
        {
            var arr = new float[s.Length];
            for (int i = 0; i < s.Length; i++)
                arr[i] = TW(g, s.Substring(i, 1), ft);
            return arr;
        }

        private static float SumWidths(float[] ws)
        {
            float t = 0f;
            if (ws == null) return 0f;
            for (int i = 0; i < ws.Length; i++) t += ws[i];
            return t;
        }

        // ============================================================
        // 共享绘制：标题 / 空状态 / 上下句 / 翻译 / 居中逐字
        // ============================================================
        private static void SongTitle(Song song, out string title, out string artist)
        {
            title = "";
            artist = "";
            if (song == null) return;
            title = song.Name ?? "";
            artist = song.ArtistText ?? "";
            if (artist == "未知歌手") artist = "";
        }

        private void DrawTitleLeft(Graphics g, int w, Song song, Color tint, int alpha)
        {
            string title, artist;
            SongTitle(song, out title, out artist);
            if (title.Length == 0) return;

            float x = Math.Max(44f, w * 0.07f);
            float y = 54f;
            Font ftT = F(15f, FontStyle.Bold);
            Font ftA = F(12f, FontStyle.Regular);

            using (var b = new SolidBrush(Color.FromArgb(alpha, Theme.Text.R, Theme.Text.G, Theme.Text.B)))
                g.DrawString(Ellipsis(g, title, ftT, w - x * 2), ftT, b, x, y, SF);

            if (artist.Length > 0)
            {
                using (var b = new SolidBrush(Color.FromArgb((int)(alpha * 0.72f),
                    Theme.TextSub.R, Theme.TextSub.G, Theme.TextSub.B)))
                    g.DrawString(Ellipsis(g, artist, ftA, w - x * 2), ftA, b, x, y + 22f, SF);
            }
        }

        private void DrawTitleCenter(Graphics g, int w, Song song, Color tint, int alpha, float y)
        {
            string title, artist;
            SongTitle(song, out title, out artist);
            if (title.Length == 0) return;

            Font ftT = F(15f, FontStyle.Bold);
            Font ftA = F(12f, FontStyle.Regular);
            string t = Ellipsis(g, title, ftT, w * 0.7f);
            float tw = TW(g, t, ftT);
            using (var b = new SolidBrush(Color.FromArgb(alpha, Theme.Text.R, Theme.Text.G, Theme.Text.B)))
                g.DrawString(t, ftT, b, (w - tw) / 2f, y, SF);

            if (artist.Length > 0)
            {
                string a = Ellipsis(g, artist, ftA, w * 0.6f);
                float aw = TW(g, a, ftA);
                using (var b = new SolidBrush(Color.FromArgb((int)(alpha * 0.7f),
                    Theme.TextSub.R, Theme.TextSub.G, Theme.TextSub.B)))
                    g.DrawString(a, ftA, b, (w - aw) / 2f, y + 22f, SF);
            }
        }

        private string EmptyHint(Song song, string raw, bool playing)
        {
            string title = song == null ? "" : (song.Name ?? "").Trim();
            if (title.Length == 0) return "选择一首歌开始";
            if (_instrumental || (raw != null && raw.Trim().Length > 0 && _lines == null))
                return "纯音乐，请欣赏";
            if (playing) return "歌词加载中";
            return "暂无歌词";
        }

        private void DrawEmptyCenter(Graphics g, int w, int h, Song song, string raw,
            bool playing, float time, float yRatio, int alpha)
        {
            string hint = EmptyHint(song, raw, playing);
            Font ft = F(16f, FontStyle.Regular);
            string s = Ellipsis(g, hint, ft, w * 0.7f);
            float tw = TW(g, s, ft);
            float x = (w - tw) / 2f;
            float y = h * yRatio;

            int a = alpha;
            if (playing && (song != null && (song.Name ?? "").Trim().Length > 0))
                a = (int)(alpha * (0.72f + 0.28f * (0.5f + 0.5f * (float)Math.Sin(time * 3.0))));
            using (var b = new SolidBrush(Color.FromArgb(a, Theme.TextSub.R, Theme.TextSub.G, Theme.TextSub.B)))
                g.DrawString(s, ft, b, x, y, SF);
        }

        private void DrawSideLine(Graphics g, int w, string text, float y, float size, int alpha, Color tint)
        {
            if (string.IsNullOrEmpty(text)) return;
            Font ft = F(size, FontStyle.Regular);
            string s = Ellipsis(g, text, ft, w * 0.72f);
            float tw = TW(g, s, ft);
            float x = (w - tw) / 2f;
            using (var b = new SolidBrush(Color.FromArgb(alpha,
                Theme.TextSub.R, Theme.TextSub.G, Theme.TextSub.B)))
                g.DrawString(s, ft, b, x, y, SF);
        }

        private void DrawTransCenter(Graphics g, int w, CurLine cur, float topY, int alpha, Color tint)
        {
            if (cur == null || !cur.HasTrans) return;
            float ts = Math.Max(12f, cur.Size * 0.34f);
            Font ft = F(ts, FontStyle.Regular);
            string s = Ellipsis(g, cur.Trans, ft, w * 0.8f);
            float tw = TW(g, s, ft);
            float x = (w - tw) / 2f;
            using (var b = new SolidBrush(Color.FromArgb(alpha,
                Theme.LyricA.R, Theme.LyricA.G, Theme.LyricA.B)))
                g.DrawString(s, ft, b, x, topY, SF);
        }

        /// <summary>居中逐字绘制当前句。done/todo 为已含 alpha 的画刷颜色。</summary>
        private void DrawCurrentCentered(Graphics g, int w, CurLine cur, float topY,
            float globalDone, Brush done, Brush todo)
        {
            if (cur == null || cur.Lines == null || cur.Lines.Count == 0) return;
            Font ft = F(cur.Size, FontStyle.Bold);
            float y = topY;
            for (int r = 0; r < cur.Lines.Count; r++)
            {
                WLine wl = cur.Lines[r];
                float lw = SumWidths(wl.Widths);
                float x = (w - lw) / 2f;
                int doneChars = (int)Math.Floor(globalDone - wl.Start);
                if (doneChars < 0) doneChars = 0;
                if (doneChars > wl.Text.Length) doneChars = wl.Text.Length;

                for (int c = 0; c < wl.Text.Length; c++)
                {
                    Brush br = c < doneChars ? done : todo;
                    g.DrawString(wl.Text.Substring(c, 1), ft, br, x, y, SF);
                    x += wl.Widths[c];
                }
                y += cur.LineH;
            }
        }

        private void EnsureGlowTex()
        {
            if (_glowTex != null) return;
            _glowTex = new Bitmap(S_GLOW, S_GLOW, PixelFormat.Format32bppArgb);
            using (Graphics gg = Graphics.FromImage(_glowTex))
            {
                gg.Clear(Color.Transparent);
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(0, 0, S_GLOW, S_GLOW);
                    using (var pgb = new PathGradientBrush(path))
                    {
                        pgb.CenterColor = Color.FromArgb(255, 255, 255, 255);
                        pgb.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                        gg.FillPath(pgb, path);
                    }
                }
            }
        }

        private void DrawGlow(Graphics g, float cx, float cy, float r, Color c, int alpha)
        {
            if (r < 4f || alpha <= 0) return;
            EnsureGlowTex();
            if (alpha > 255) alpha = 255;

            var cm = new ColorMatrix();
            cm.Matrix00 = c.R / 255f;
            cm.Matrix11 = c.G / 255f;
            cm.Matrix22 = c.B / 255f;
            cm.Matrix33 = alpha / 255f;
            cm.Matrix44 = 1f;
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                Rectangle dest = Rectangle.Round(new RectangleF(cx - r, cy - r, r * 2f, r * 2f));
                g.DrawImage(_glowTex, dest, 0, 0, S_GLOW, S_GLOW, GraphicsUnit.Pixel, ia);
            }
        }

        private const int S_GLOW = 128;

        private static Color WithA(Color c, int a)
        {
            if (a < 0) a = 0;
            if (a > 255) a = 255;
            return Color.FromArgb(a, c.R, c.G, c.B);
        }
    }
}
