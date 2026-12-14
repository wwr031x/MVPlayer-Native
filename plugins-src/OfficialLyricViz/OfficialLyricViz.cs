// ---------------------------------------------------------------
// 官方可视化 · 歌词舞台（OfficialLyricViz）
//
// 调研 Mineradio / Folia 后自创的三个「歌词 + 视觉」模式：
//   lyrics-flow     流光逐字：当前句逐字扫光，底部频谱流光，居中舞台
//   lyrics-particle 粒子歌词：当前句拆成发光点阵，随演唱进度点亮
//   lyrics-echo     回声群唱：声波环扩散 + 歌词错位重影，副歌更有现场感
//
// 数据来源（不碰取流/接口/播放逻辑）：
//   Host.NowPlaying.LyricText  —— 合并翻译后的 LRC 原文（主程序取词后回填）
//   Host.PositionSec           —— 当前播放秒数
//   Lrc.Parse / Lrc.ActiveIndex —— 宿主自带的歌词解析（引用 MVPlayer.exe）
//
// 约定：插件拿到的 Graphics 已 Clear；插件模式下宿主不画默认歌词，
// 所以这里必须自己把歌词画全（含空状态）。id 统一以 lyrics 开头，
// 宿主会给歌词区做压暗与较低 bloom，提升文字可读性。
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

namespace MVPlayerNative.Plugins.OfficialLyricViz
{
    [MVPlugin("official-lyric-viz", "官方可视化 · 歌词舞台")]
    public sealed class OfficialLyricViz : MVPluginBase
    {
        private static readonly string[] Ids = { "lyrics-flow", "lyrics-particle", "lyrics-echo" };
        private static readonly string[] Names = { "流光逐字", "粒子歌词", "回声群唱" };
        private static readonly string[] Hints = {
            "当前句逐字点亮，底部频谱流光，居中沉浸舞台",
            "歌词拆成发光粒子，随演唱进度逐字点亮",
            "声波环扩散 + 歌词回声重影，副歌更有现场感"
        };

        public override string[] VizIds { get { return Ids; } }
        public override string[] VizNames { get { return Names; } }
        public override string[] VizHints { get { return Hints; } }

        // ---- 歌词数据缓存（播放中同一 string 对象，零解析开销） ----
        private List<LyricLine> _lines;
        private string _rawRef;
        private string _rawText = "";
        private bool _instrumental;
        private int _active = -1;
        private double _changeAt;
        private readonly Stopwatch _sw = Stopwatch.StartNew();

        // ---- 字体缓存（绝不每帧 new Font） ----
        private readonly Dictionary<string, Font> _fonts = new Dictionary<string, Font>();
        private static StringFormat _sf;

        // ---- 频谱平滑 ----
        private readonly float[] _smooth = new float[8];

        // ---- 当前句换行缓存 ----
        private string _wrapKey = "";
        private List<WLine> _wrapLines = new List<WLine>();
        private float _curSize;
        private float _lineH;
        private float _curH;

        // ---- 粒子点阵缓存 ----
        private string _dotKey = "";
        private float[] _dotX;
        private float[] _dotY;
        private float[] _dotPh;
        private float _dotW;
        private float _dotH;

        // ---- 漂浮微尘（归一化坐标，尺寸变化也不用重建） ----
        private const int DustN = 64;
        private readonly float[] _dustX = new float[DustN];
        private readonly float[] _dustY = new float[DustN];
        private readonly float[] _dustSp = new float[DustN];
        private bool _dustInit;

        public override void Load(IPluginHost host)
        {
            base.Load(host);
            Host.Log("[official-lyric-viz] 已注册 3 个歌词模式：flow / particle / echo");
        }

        public override void Unload()
        {
            foreach (KeyValuePair<string, Font> kv in _fonts)
            {
                try { kv.Value.Dispose(); } catch { }
            }
            _fonts.Clear();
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

        // 与实际 DrawString 完全一致的测量口径（GenericTypographic + NoWrap），
        // 否则默认格式的 padding/换行差异会让长句换行后溢出屏幕。
        private static float TW(Graphics g, string s, Font ft)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            return g.MeasureString(s, ft, int.MaxValue, SF).Width;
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
            float prog = LineProgress(idx, pos);

            // 切句入场（easeOutCubic，约 0.4s）
            float age = (float)(_sw.Elapsed.TotalSeconds - _changeAt);
            if (age < 0) age = 0;
            if (age > 0.42f) age = 0.42f;
            float k = age / 0.42f;
            float enter = 1f - (1f - k) * (1f - k) * (1f - k);

            for (int i = 0; i < 8; i++)
            {
                float v = f.Level8[i];
                if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
                _smooth[i] += (v - _smooth[i]) * 0.32f;
            }

            Color tint = f.Tint;

            if (id == "lyrics-particle")
                PaintParticle(g, w, h, f, song, idx, prog, enter, tint, playing);
            else if (id == "lyrics-echo")
                PaintEcho(g, w, h, f, song, idx, prog, enter, tint, playing);
            else
                PaintFlow(g, w, h, f, song, idx, prog, enter, tint, playing);
        }

        // ============================================================
        // 歌词数据
        // ============================================================
        private void EnsureLyrics(string raw, Song song)
        {
            // 同一字符串对象（播放中歌词不变）：直接复用，零开销
            if (object.ReferenceEquals(raw, _rawRef)) return;
            _rawRef = raw;

            if (string.IsNullOrEmpty(raw))
            {
                _lines = null;
                _rawText = "";
                _instrumental = false;
                _active = -1;
                return;
            }

            // 新对象但文本相同（例如重新取词返回同样内容）：也不重解析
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
        // 布局
        // ============================================================
        private sealed class WLine
        {
            public string Text;
            public int Start;
        }

        private sealed class Stage
        {
            public float W, H, MarginX, MaxW;
            public float CenterY;
            public float CurSize, LineH, CurH, CurTop;
            public List<WLine> Lines;
            public float PrevSize, PrevY, NextY, TransY, TransSize;
            public bool HasTrans;
            public string Trans;
            public int RawLen;
        }

        private Stage BuildStage(Graphics g, int w, int h, int idx, bool singleLine)
        {
            if (_lines == null || idx < 0 || idx >= _lines.Count) return null;
            LyricLine line = _lines[idx];
            string text = (line.Text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (text.Length == 0) return null;

            var st = new Stage();
            st.W = w; st.H = h;
            st.MarginX = Math.Max(48f, w * 0.085f);
            // 留 3% 余量，避免中文标点/字距在不同字体回退下贴边或溢出
            st.MaxW = (w - st.MarginX * 2f) * 0.97f;
            st.CenterY = h * 0.45f;
            st.Trans = line.Trans ?? "";
            st.HasTrans = st.Trans.Trim().Length > 0;
            st.RawLen = text.Length;

            // 字号自适应：优先 42，放不下逐级缩小；普通模式最多两行，粒子模式强制单行
            int maxLines = singleLine ? 1 : 2;
            float[] sizes = singleLine
                ? new float[] { 42f, 38f, 34f, 30f, 27f, 24f, 21f, 19f }
                : new float[] { 42f, 38f, 34f, 30f, 27f, 24f };
            string key = (singleLine ? "S" : "M") + idx + "@" + w + "x" + h + "#" + text.Length + "#" + (st.HasTrans ? st.Trans.Length : 0);
            if (key != _wrapKey)
            {
                _wrapKey = key;
                _wrapLines = null;
                for (int si = 0; si < sizes.Length; si++)
                {
                    float sz = sizes[si];
                    Font ft = F(sz, FontStyle.Bold);
                    List<WLine> wrapped = Wrap(g, text, ft, st.MaxW, maxLines);
                    if (wrapped.Count <= maxLines)
                    {
                        _wrapLines = wrapped;
                        _curSize = sz;
                        break;
                    }
                }
                if (_wrapLines == null)
                {
                    _curSize = sizes[sizes.Length - 1];
                    _wrapLines = Wrap(g, text, F(_curSize, FontStyle.Bold), st.MaxW, maxLines);
                }
                _lineH = _curSize * 1.42f;
                _curH = _lineH * _wrapLines.Count;
            }

            st.CurSize = _curSize;
            st.LineH = _lineH;
            st.CurH = _curH;
            st.Lines = _wrapLines;
            st.CurTop = st.CenterY - st.CurH / 2f;

            st.PrevSize = Math.Max(13f, st.CurSize * 0.38f);
            float prevH = st.PrevSize * 1.35f;
            st.PrevY = st.CurTop - prevH - 24f;

            st.TransSize = Math.Max(12f, st.CurSize * 0.34f);
            float transH = st.TransSize * 1.4f;
            if (st.HasTrans)
                st.TransY = st.CurTop + st.CurH + 8f;
            float nextTop = st.HasTrans ? st.TransY + transH + 12f : st.CurTop + st.CurH + 16f;
            st.NextY = nextTop;

            // 底部避让播放胶囊（约 108px）；超出就整体上移
            float nextBottom = st.NextY + st.PrevSize * 1.35f;
            float bottomLimit = h - 108f;
            if (nextBottom > bottomLimit)
            {
                float shift = nextBottom - bottomLimit;
                st.CurTop -= shift;
                st.PrevY -= shift;
                st.TransY -= shift;
                st.NextY -= shift;
            }
            if (st.PrevY < 64f)
            {
                float up = 64f - st.PrevY;
                st.CurTop += up; st.PrevY += up; st.TransY += up; st.NextY += up;
            }
            return st;
        }

        /// <summary>按字符断行（中文友好），最多 maxLines 行，末行加省略号。</summary>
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
                    while (last.Length > 1 &&
                           TW(g, last + "…", ft) > maxW)
                        last = last.Substring(0, last.Length - 1);
                    res.Add(new WLine { Text = last + "…", Start = i });
                    break;
                }

                res.Add(new WLine { Text = text.Substring(i, j - i), Start = i });
                i = j;
            }
            return res;
        }

        // ============================================================
        // 通用绘制：顶部歌名 / 上下句 / 翻译 / 空状态
        // ============================================================
        private void DrawHeader(Graphics g, int w, Song song, Color tint)
        {
            if (song == null) return;
            string title = song.Name ?? "";
            string artist = song.ArtistText ?? "";
            if (artist == "未知歌手") artist = "";

            float x = Math.Max(48f, w * 0.085f);
            float y = 66f;
            Font ftT = F(15f, FontStyle.Bold);
            Font ftA = F(12f, FontStyle.Regular);

            string t = Ellipsis(g, title, ftT, w - x * 2);
            using (var b = new SolidBrush(Theme.White(210)))
                g.DrawString(t, ftT, b, x, y, SF);

            if (artist.Length > 0)
            {
                string a = Ellipsis(g, artist, ftA, w - x * 2);
                using (var b = new SolidBrush(Theme.TextDim))
                    g.DrawString(a, ftA, b, x, y + 22f, SF);
            }
        }

        private static string Ellipsis(Graphics g, string s, Font ft, float maxW)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (TW(g, s, ft) <= maxW) return s;
            while (s.Length > 1 && TW(g, s + "…", ft) > maxW)
                s = s.Substring(0, s.Length - 1);
            return s + "…";
        }

        private void DrawSideLine(Graphics g, int w, string text, float y, float size, int alpha, Color tint)
        {
            if (string.IsNullOrEmpty(text)) return;
            Font ft = F(size, FontStyle.Regular);
            string s = Ellipsis(g, text, ft, w * 0.72f);
            float tw = TW(g, s, ft);
            float x = (w - tw) / 2f;
            using (var b = new SolidBrush(Color.FromArgb(alpha, Theme.TextSub.R, Theme.TextSub.G, Theme.TextSub.B)))
                g.DrawString(s, ft, b, x, y, SF);
        }

        private void DrawTrans(Graphics g, int w, Stage st, float enter)
        {
            if (!st.HasTrans) return;
            Font ft = F(st.TransSize, FontStyle.Regular);
            string s = Ellipsis(g, st.Trans, ft, st.MaxW);
            float tw = TW(g, s, ft);
            float x = (w - tw) / 2f;
            int a = (int)(190 * enter);
            using (var b = new SolidBrush(Color.FromArgb(a, Theme.LyricA.R, Theme.LyricA.G, Theme.LyricA.B)))
                g.DrawString(s, ft, b, x, st.TransY, SF);
        }

        private void DrawEmpty(Graphics g, int w, int h, Song song, string raw, bool playing, float time)
        {
            string title = song == null ? "" : (song.Name ?? "").Trim();
            string hint;
            if (title.Length == 0)
                hint = "选择一首歌开始";
            else if (_instrumental || (raw != null && raw.Trim().Length > 0 && _lines == null))
                hint = "纯音乐，请欣赏";
            else if (playing)
                hint = "歌词加载中";
            else
                hint = "暂无歌词";

            Font ft = F(16f, FontStyle.Regular);
            string s = Ellipsis(g, hint, ft, w * 0.7f);
            float tw = TW(g, s, ft);
            float x = (w - tw) / 2f;
            float y = h * 0.45f - 12f;

            int alpha = 150;
            if (playing && title.Length > 0)
                alpha = 120 + (int)(40 * (0.5f + 0.5f * (float)Math.Sin(time * 3.2)));
            using (var b = new SolidBrush(Color.FromArgb(alpha, Theme.TextSub.R, Theme.TextSub.G, Theme.TextSub.B)))
                g.DrawString(s, ft, b, x, y, SF);
        }

        // ============================================================
        // 当前句：矢量逐字扫光（Flow / Echo 共用）
        // ============================================================
        private void DrawCurrentVector(Graphics g, int w, Stage st, float prog, float enter,
            Color tint, bool echo, float beat, float time)
        {
            if (st.Lines == null || st.Lines.Count == 0) return;

            Font ft = F(st.CurSize, FontStyle.Bold);
            // 已唱字符数按原始歌词长度映射（Wrap 切分保留了 Start 偏移）
            float globalDone = prog * Math.Max(1, st.RawLen);

            Color doneBase = Theme.Blend(Color.White, tint, 0.28f);
            int doneA = (int)(255 * enter);
            Color done = Color.FromArgb(doneA, doneBase.R, doneBase.G, doneBase.B);
            int todoA = (int)(66 * enter);
            Color todo = Color.FromArgb(todoA, 255, 255, 255);

            // 回声重影（Echo）：先画两层错位副本
            if (echo)
            {
                float spread = (6f + beat * 7f) * enter;
                float drift = (float)Math.Sin(time * 1.4) * 1.5f;
                for (int pass = 0; pass < 2; pass++)
                {
                    float dx = (pass == 0 ? -spread : spread) + drift * (pass == 0 ? 1 : -1);
                    float dy = pass == 0 ? 2f : -2f;
                    int ga = (pass == 0 ? 40 : 26) * (int)enter;
                    Color gc = Color.FromArgb(ga, tint.R, tint.G, tint.B);
                    using (var gb = new SolidBrush(gc))
                    {
                        float yy = st.CurTop;
                        for (int r = 0; r < st.Lines.Count; r++)
                        {
                            string ln = st.Lines[r].Text;
                            float lw = TW(g, ln, ft);
                            g.DrawString(ln, ft, gb, (w - lw) / 2f + dx, yy + dy, SF);
                            yy += st.LineH;
                        }
                    }
                }
            }

            float y = st.CurTop;
            for (int r = 0; r < st.Lines.Count; r++)
            {
                WLine wl = st.Lines[r];
                string ln = wl.Text;
                float lw = TW(g, ln, ft);
                float x = (w - lw) / 2f;

                int doneChars = (int)Math.Floor(globalDone - wl.Start);
                if (doneChars < 0) doneChars = 0;
                if (doneChars > ln.Length) doneChars = ln.Length;

                // 逐字符着色：避免按前缀宽度裁剪时，粗体/字距误差把最后一个字切出残片
                float cx = x;
                using (var bDone = new SolidBrush(done))
                using (var bTodo = new SolidBrush(todo))
                {
                    for (int c = 0; c < ln.Length; c++)
                    {
                        Brush br = c < doneChars ? bDone : bTodo;
                        string ch = ln.Substring(c, 1);
                        g.DrawString(ch, ft, br, cx, y, SF);
                        cx += TW(g, ch, ft);
                    }
                }

                y += st.LineH;
            }
        }

        // ============================================================
        // 模式一：流光逐字
        // ============================================================
        private void PaintFlow(Graphics g, int w, int h, VizFrame f, Song song, int idx,
            float prog, float enter, Color tint, bool playing)
        {
            PaintBaseGradient(g, w, h);
            DrawGlow(g, w * 0.5f, h * 0.30f, w * 0.55f, tint, (int)(12 + f.Energy * 14));

            // 两条缓慢流动的正弦光带（压在歌词下方，不抢字）
            for (int r = 0; r < 2; r++)
            {
                float baseY = h * (0.80f + r * 0.055f);
                float amp = h * (0.012f + r * 0.006f) * (1f + f.Bass * 0.8f + f.Beat * 0.3f);
                var pts = new PointF[40];
                for (int i = 0; i < pts.Length; i++)
                {
                    float u = i / (float)(pts.Length - 1);
                    float x = u * w;
                    float y = baseY
                        + (float)Math.Sin(u * 6.0f + f.Time * (0.5f + r * 0.2f)) * amp
                        + (float)Math.Sin(u * 13.0f - f.Time * 0.35f) * amp * 0.4f;
                    pts[i] = new PointF(x, y);
                }
                int a = 22 + r * 10 + (int)(f.Energy * 18);
                using (var pen = new Pen(Color.FromArgb(a, tint), 1.5f + r * 0.8f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLines(pen, pts);
                }
            }

            // 底部 8 段频谱（很淡，只做氛围）
            float step = w / 8f;
            float specBaseY = h * 0.86f;
            for (int i = 0; i < 8; i++)
            {
                float bh = 6f + _smooth[i] * h * 0.075f;
                float bw = step * 0.42f;
                float x = i * step + (step - bw) / 2f;
                using (var br = new LinearGradientBrush(
                    new RectangleF(x, specBaseY - bh, bw, bh),
                    Color.FromArgb(46, tint), Color.FromArgb(0, tint), 90f))
                    g.FillRectangle(br, x, specBaseY - bh, bw, bh);
            }

            DrawHeader(g, w, song, tint);

            Stage st = BuildStage(g, w, h, idx, false);
            if (st == null)
            {
                DrawEmpty(g, w, h, song, song == null ? "" : (song.LyricText ?? ""), playing, f.Time);
                return;
            }

            if (idx > 0)
                DrawSideLine(g, w, _lines[idx - 1].Text, st.PrevY, st.PrevSize, 120, tint);
            DrawCurrentVector(g, w, st, prog, enter, tint, false, f.Beat, f.Time);
            DrawTrans(g, w, st, enter);
            if (idx + 1 < _lines.Count)
                DrawSideLine(g, w, _lines[idx + 1].Text, st.NextY, st.PrevSize, 96, tint);
        }

        // ============================================================
        // 模式二：粒子歌词
        // ============================================================
        private void PaintParticle(Graphics g, int w, int h, VizFrame f, Song song, int idx,
            float prog, float enter, Color tint, bool playing)
        {
            PaintBaseGradient(g, w, h);
            InitDust(w, h);
            DrawDust(g, w, h, f.Time, tint, f.Energy);
            DrawGlow(g, w * 0.5f, h * 0.45f, w * 0.42f, tint, (int)(10 + f.Bass * 16 + f.Beat * 14));

            DrawHeader(g, w, song, tint);

            Stage st = BuildStage(g, w, h, idx, true);
            if (st == null)
            {
                DrawEmpty(g, w, h, song, song == null ? "" : (song.LyricText ?? ""), playing, f.Time);
                return;
            }

            // 粒子点阵按单行设计（进度按 x 映射），BuildStage 已保证单行
            string all = st.Lines[0].Text;
            EnsureDots(all, st.CurSize);

            float cx = w / 2f;
            float top = st.CurTop;
            float doneW = _dotW * prog;

            Color doneBase = Theme.Blend(Color.White, tint, 0.22f);
            int doneA = (int)(235 * enter);
            Color done = Color.FromArgb(doneA, doneBase.R, doneBase.G, doneBase.B);
            Color todo = Color.FromArgb((int)(120 * enter), 255, 255, 255);

            using (var bDone = new SolidBrush(done))
            using (var bTodo = new SolidBrush(todo))
            {
                for (int i = 0; _dotX != null && i < _dotX.Length; i++)
                {
                    float bx = cx - _dotW / 2f + _dotX[i];
                    float by = top + _dotY[i];
                    float wob = (float)Math.Sin(f.Time * 1.1f + _dotPh[i] * 6.2831f) * 0.8f;
                    bool isDone = _dotX[i] <= doneW;
                    float rad = isDone ? (2.0f + f.Beat * 0.7f) : 1.45f;
                    Brush br = isDone ? bDone : bTodo;
                    g.FillEllipse(br, bx + wob - rad / 2f, by - rad / 2f, rad, rad);
                }
            }

            DrawTrans(g, w, st, enter);
            if (idx + 1 < _lines.Count)
                DrawSideLine(g, w, _lines[idx + 1].Text, st.NextY, st.PrevSize, 80, tint);
        }

        private void EnsureDots(string text, float size)
        {
            string key = text + "@" + size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            if (key == _dotKey) return;
            _dotKey = key;
            _dotX = null; _dotY = null; _dotPh = null;
            _dotW = 0; _dotH = 0;
            if (string.IsNullOrEmpty(text)) return;

            Font ft = F(size, FontStyle.Bold);
            SizeF ts;
            using (var tmp = new Bitmap(4, 4))
            using (var tg = Graphics.FromImage(tmp))
            {
                tg.TextRenderingHint = TextRenderingHint.AntiAlias;
                ts = tg.MeasureString(text, ft, 2000, SF);
            }

            int bw = (int)Math.Ceiling(ts.Width) + 10;
            int bh = (int)Math.Ceiling(ts.Height) + 10;
            if (bw <= 0 || bh <= 0 || bw > 4000 || bh > 1200) return;

            using (var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb))
            using (var gg = Graphics.FromImage(bmp))
            {
                gg.TextRenderingHint = TextRenderingHint.AntiAlias;
                gg.Clear(Color.Transparent);
                gg.DrawString(text, ft, Brushes.White, 5, 5, SF);

                var rect = new Rectangle(0, 0, bw, bh);
                BitmapData bd = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                int stride = bd.Stride;
                byte[] buf = new byte[stride * bh];
                Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                bmp.UnlockBits(bd);

                int step = 3;
                var xs = new List<float>();
                var ys = new List<float>();
                var ph = new List<float>();
                for (int y = 0; y < bh; y += step)
                {
                    int row = y * stride;
                    for (int x = 0; x < bw; x += step)
                    {
                        byte a = buf[row + x * 4 + 3];
                        if (a > 96)
                        {
                            xs.Add(x - 5);
                            ys.Add(y - 5);
                            ph.Add(Noise(x * 13.1f + y * 7.7f));
                        }
                    }
                }
                _dotX = xs.ToArray();
                _dotY = ys.ToArray();
                _dotPh = ph.ToArray();
                _dotW = ts.Width;
                _dotH = ts.Height;
            }
        }

        // ============================================================
        // 模式三：回声群唱
        // ============================================================
        private void PaintEcho(Graphics g, int w, int h, VizFrame f, Song song, int idx,
            float prog, float enter, Color tint, bool playing)
        {
            PaintBaseGradient(g, w, h);

            float cx = w * 0.5f;
            float cy = h * 0.45f;
            float maxR = Math.Min(w, h) * 0.46f;

            // 扩散声波环
            for (int i = 0; i < 4; i++)
            {
                float phase = (f.Time * 0.10f + i * 0.25f) % 1f;
                float r = phase * maxR;
                int a = (int)((1f - phase) * (24 + f.Beat * 46 + f.Energy * 18));
                if (a <= 2) continue;
                using (var pen = new Pen(Color.FromArgb(a, tint), 1.4f + (1f - phase) * 1.4f))
                    g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
            }
            DrawGlow(g, cx, cy, maxR * 0.9f, tint, (int)(10 + f.Bass * 14 + f.Beat * 18));

            DrawHeader(g, w, song, tint);

            Stage st = BuildStage(g, w, h, idx, false);
            if (st == null)
            {
                DrawEmpty(g, w, h, song, song == null ? "" : (song.LyricText ?? ""), playing, f.Time);
                return;
            }

            if (idx > 0)
                DrawSideLine(g, w, _lines[idx - 1].Text, st.PrevY, st.PrevSize, 110, tint);
            DrawCurrentVector(g, w, st, prog, enter, tint, true, f.Beat, f.Time);
            DrawTrans(g, w, st, enter);
            if (idx + 1 < _lines.Count)
                DrawSideLine(g, w, _lines[idx + 1].Text, st.NextY, st.PrevSize, 90, tint);
        }

        // ============================================================
        // 背景与小工具
        // ============================================================
        private void PaintBaseGradient(Graphics g, int w, int h)
        {
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, w, h),
                Color.FromArgb(255, 7, 9, 13), Color.FromArgb(255, 4, 5, 8), 90f))
                g.FillRectangle(br, 0, 0, w, h);
        }

        private void InitDust(int w, int h)
        {
            if (_dustInit) return;
            _dustInit = true;
            for (int i = 0; i < DustN; i++)
            {
                _dustX[i] = Noise(i * 3 + 1);
                _dustY[i] = Noise(i * 7 + 91);
                _dustSp[i] = 0.006f + Noise(i * 11 + 5) * 0.018f;
            }
        }

        private void DrawDust(Graphics g, int w, int h, float time, Color tint, float energy)
        {
            for (int i = 0; i < DustN; i++)
            {
                float x = (_dustX[i] * w + time * _dustSp[i] * w) % w;
                float y = (_dustY[i] * h - time * _dustSp[i] * h * 0.6f + h * 2) % h;
                int a = (int)(14 + 26 * (0.4f + 0.6f * energy));
                float r = 0.8f + Noise(i * 5) * 1.3f;
                using (var br = new SolidBrush(Color.FromArgb(a, tint)))
                    g.FillEllipse(br, x - r / 2, y - r / 2, r, r);
            }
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

        private static float Noise(float n)
        {
            long x = (long)(n * 374761393.0) + 668265263L;
            x = (x ^ (x >> 13)) * 1274126177L;
            x = x ^ (x >> 16);
            return (x & 0x7fffffffL) / (float)0x7fffffff;
        }
    }
}
