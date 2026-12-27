// MuseViz —— 参考 Mineradio 的封面粒子丝绸与 Folia 的动态歌词排版。
// 全部绘制逻辑独立实现，仅使用宿主公开插件接口。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using MVPlayerNative.Core;

namespace MVPlayerNative.Plugins.MuseViz
{
    [MVPlugin("muse-viz", "沉浸舞台 · Muse", Version = "1.1", Author = "Doubao",
        Description = "Mineradio 封面、群唱舞台、镜台与莫比乌斯环。")]
    public sealed partial class MuseVizPlugin : MVPluginBase
    {
        private static readonly string[] ModeIds = {
            "muse-cover", "muse-lyric-chorus", "muse-diorama", "muse-mobius"
        };
        private static readonly string[] ModeNames = {
            "Mineradio 封面", "群唱舞台", "镜台", "莫比乌斯环"
        };
        private static readonly string[] ModeHints = {
            "Mineradio 封面模式：专辑封面化成粒子丝绸，随节拍起伏与涟漪，拖动旋转、滚轮缩放",
            "歌词固定在三维声场，换句时镜头飞跃到下一句所在的位置",
            "Folia 镜台模式：点云几何体与三维巨幅歌词在深空穿行，镜头随歌词运镜、逐字点亮并留灵魂残影",
            "全息霓光莫比乌斯环，左键拖动旋转视角，滚轮放大缩小，随节拍起伏与流光巡行"
        };

        public override string[] VizIds { get { return ModeIds; } }
        public override string[] VizNames { get { return ModeNames; } }
        public override string[] VizHints { get { return ModeHints; } }

        private readonly float[] _bands = new float[8];
        private readonly float[] _peaks = new float[8];
        private float _lastTime;
        private float _lastBeat;
        private float _lastBass;
        private float _beatEnv;
        private float _lastBeatTriggerAt = -10f;
        private bool _beatTriggered;
        private float _pulseAt = -20f;
        private readonly Dictionary<string, Font> _fonts = new Dictionary<string, Font>();
        private StringFormat _sf;

        public override void Load(IPluginHost host)
        {
            base.Load(host);
            Host.Log("[muse-viz] 注册 Mineradio 封面 / 群唱舞台 / 镜台 / 莫比乌斯环");
        }

        public override void Unload()
        {
            foreach (KeyValuePair<string, Font> kv in _fonts)
            {
                try { kv.Value.Dispose(); } catch { }
            }
            _fonts.Clear();
            DisposeRenderCaches();
            ResetLyricCache();
        }

        private void DisposeRenderCaches()
        {
            DisposeGlowSprites();
            _atmoPxBuckets.Clear();
            _atmoW = -1;
            _atmoH = -1;
            _atmoTintKey = -1;
            if (_karaokeBrush != null) { try { _karaokeBrush.Dispose(); } catch { } _karaokeBrush = null; }
            _karaokeBrushKey = "";
            ResetMineradioCover();
            ResetChorusCaches();
            ResetDioramaCaches();
            ResetMobiusCaches();
            ClearBrushCaches();
        }

        private StringFormat SF
        {
            get
            {
                if (_sf == null)
                {
                    _sf = new StringFormat(StringFormat.GenericTypographic);
                    _sf.FormatFlags |= StringFormatFlags.NoWrap;
                    _sf.Trimming = StringTrimming.None;
                }
                return _sf;
            }
        }

        private Font F(float size)
        {
            return F(size, FontStyle.Regular);
        }

        private Font F(float size, FontStyle style)
        {
            size = Math.Max(8f, size);
            string key = size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "|" + (int)style;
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
            return string.IsNullOrEmpty(text) ? 0f : g.MeasureString(text, ft, 10000, SF).Width;
        }

        public override void VizPaint(string id, Graphics g, int w, int h, VizFrame f)
        {
            if (g == null || f == null || w < 16 || h < 16) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.CompositingQuality = CompositingQuality.HighSpeed;

            float dt = _lastTime <= 0f ? 1f / 30f : f.Time - _lastTime;
            if (dt <= 0f || dt > 0.15f) dt = 1f / 30f;
            _lastTime = f.Time;
            for (int i = 0; i < 8; i++)
            {
                float v = f.Level8 == null || i >= f.Level8.Length ? 0f : Clamp01(f.Level8[i]);
                float speed = v > _bands[i] ? 15f : 5.5f;
                _bands[i] += (v - _bands[i]) * Math.Min(1f, dt * speed);
                _peaks[i] = Math.Max(v, _peaks[i] - dt * 0.19f);
            }
            // 节拍检测：既看 Beat 包络的上升沿，也看低频 Bass 的突变。
            // 30fps/隔帧渲染时 Beat 可能连续两帧都高于阈值，单纯用“跨过 0.70”会漏拍，
            // 所以改成“Beat 明显上升 / 低频跳变”并带 140ms 冷却，保证每个鼓点都能驱动画面。
            float beatNow = Clamp01(f.Beat);
            float bassNow = Clamp01(f.Bass);
            bool beatHit = (beatNow > 0.34f && beatNow > _lastBeat + 0.06f)
                || (beatNow > 0.62f && _lastBeat <= 0.62f)
                || (bassNow - _lastBass > 0.10f && bassNow > 0.12f);
            if (beatHit && f.Time - _lastBeatTriggerAt < 0.14f) beatHit = false;
            if (beatHit)
            {
                _pulseAt = f.Time;
                _lastBeatTriggerAt = f.Time;
                _beatEnv = 1f;
            }
            else
            {
                _beatEnv *= (float)Math.Exp(-dt * 4.6f);
                if (_beatEnv < 0.002f) _beatEnv = 0f;
            }
            _beatTriggered = beatHit;
            _lastBeat = beatNow;
            _lastBass = bassNow;

            switch (id)
            {
                case "muse-cover":
                    PrepareLyrics(f);
                    PaintMineradioCover(g, w, h, f, dt);
                    break;
                case "muse-lyric-chorus":
                    PrepareLyrics(f);
                    PaintLyricChorus(g, w, h, f);
                    break;
                case "muse-diorama":
                    PrepareLyrics(f);
                    PaintDiorama(g, w, h, f);
                    break;
                case "muse-mobius":
                    PrepareLyrics(f);
                    PaintMobius(g, w, h, f);
                    break;
            }
        }

        private readonly Dictionary<int, int[]> _atmoPxBuckets = new Dictionary<int, int[]>();
        private readonly Dictionary<long, Bitmap> _glowSprites = new Dictionary<long, Bitmap>();
        private int _atmoW = -1, _atmoH = -1, _atmoTintKey = -1;

        private void DisposeGlowSprites()
        {
            foreach (KeyValuePair<long, Bitmap> kv in _glowSprites)
            {
                try { kv.Value.Dispose(); } catch { }
            }
            _glowSprites.Clear();
        }

        private int[] GetAtmospherePixels(int w, int h, Color tint, float energy)
        {
            int tk = (tint.R << 16) | (tint.G << 8) | tint.B;
            if (w != _atmoW || h != _atmoH || tk != _atmoTintKey)
            {
                _atmoPxBuckets.Clear();
                _atmoW = w;
                _atmoH = h;
                _atmoTintKey = tk;
            }
            int bucket = (int)(Clamp01(energy) * 8f);
            if (bucket > 7) bucket = 7;
            int[] px;
            if (!_atmoPxBuckets.TryGetValue(bucket, out px))
            {
                px = BuildAtmospherePixels(w, h, tint, (bucket + 0.5f) / 8f);
                if (_atmoPxBuckets.Count >= 8) _atmoPxBuckets.Clear();
                _atmoPxBuckets.Add(bucket, px);
            }
            return px;
        }

        private int[] BuildAtmospherePixels(int w, int h, Color tint, float energy)
        {
            Color top = Mix(Color.FromArgb(5, 7, 15), tint, 0.055f + energy * 0.025f);
            Color bottom = Color.FromArgb(3, 5, 10);
            int[] px = new int[w * h];
            for (int y = 0; y < h; y++)
            {
                float t = h <= 1 ? 0f : y / (float)(h - 1);
                int r = (int)Lerp(top.R, bottom.R, t);
                int gg = (int)Lerp(top.G, bottom.G, t);
                int b = (int)Lerp(top.B, bottom.B, t);
                int c = (255 << 24) | (r << 16) | (gg << 8) | b;
                int off = y * w;
                for (int x = 0; x < w; x++) px[off + x] = c;
            }
            AddGlowSoftware(px, w, h, w * 0.28f, h * 0.40f, Math.Min(w, h) * 0.52f, tint, 11 + (int)(energy * 7f));
            AddGlowSoftware(px, w, h, w * 0.77f, h * 0.72f, Math.Min(w, h) * 0.44f,
                Mix(tint, Color.FromArgb(120, 82, 255), 0.55f), 8);

            // 暗角直接烘进背景缓存，避免每帧再叠一张全屏透明贴图。
            float invW = w > 1 ? 1f / (w - 1) : 0f;
            float invH = h > 1 ? 1f / (h - 1) : 0f;
            for (int y = 0; y < h; y++)
            {
                float dy = ((y * invH) - 0.44f) / 0.56f;
                float dy2 = dy * dy;
                int off = y * w;
                for (int x = 0; x < w; x++)
                {
                    int p = px[off + x];
                    float r = (p >> 16) & 255;
                    float g0 = (p >> 8) & 255;
                    float b = p & 255;
                    float dx = ((x * invW) - 0.50f) / 0.50f;
                    float d = (float)Math.Sqrt(dx * dx + dy2);
                    float keep = 1f - Clamp01((d - 0.44f) / 0.64f) * 62f / 255f;
                    int ir = (int)(r * keep);
                    int ig = (int)(g0 * keep);
                    int ib = (int)(b * keep);
                    px[off + x] = (255 << 24) | (ir << 16) | (ig << 8) | ib;
                }
            }
            return px;
        }

        private static Bitmap CreateAtmosphereBitmap(int[] px, int w, int h)
        {
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(px, 0, bd.Scan0, px.Length); }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }

        private static void AddGlowSoftware(int[] px, int w, int h, float cx, float cy, float r, Color c, int alpha)
        {
            if (r < 4f || alpha <= 0) return;
            int x0 = Math.Max(0, (int)(cx - r));
            int x1 = Math.Min(w - 1, (int)(cx + r));
            int y0 = Math.Max(0, (int)(cy - r));
            int y1 = Math.Min(h - 1, (int)(cy + r));
            float invR = 1f / r;
            float aScale = Clamp01(alpha / 255f);
            for (int y = y0; y <= y1; y++)
            {
                float dy = (y + 0.5f - cy) * invR;
                int off = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = (x + 0.5f - cx) * invR;
                    float d2 = dx * dx + dy * dy;
                    if (d2 >= 1f) continue;
                    float f = 1f - (float)Math.Sqrt(d2);
                    f = f * f * (3f - 2f * f) * aScale;
                    int p = px[off + x];
                    int r0 = (p >> 16) & 255, g0 = (p >> 8) & 255, b0 = p & 255;
                    int r1 = r0 + (int)((c.R - r0) * f);
                    int g1 = g0 + (int)((c.G - g0) * f);
                    int b1 = b0 + (int)((c.B - b0) * f);
                    if (r1 > 255) r1 = 255;
                    if (g1 > 255) g1 = 255;
                    if (b1 > 255) b1 = 255;
                    px[off + x] = (255 << 24) | (r1 << 16) | (g1 << 8) | b1;
                }
            }
        }

        private static int QuantChannel(int v, int step)
        {
            int q = ((v + step / 2) / step) * step;
            return q > 255 ? 255 : q;
        }

        private Bitmap BuildGlowSprite(int size, int cr, int cg, int cb, int alpha)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            int[] px = new int[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f - half) / half;
                int off = y * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float d2 = dx * dx + dy * dy;
                    if (d2 >= 1f) continue;
                    float fall = 1f - (float)Math.Sqrt(d2);
                    fall = fall * fall * (3f - 2f * fall);
                    int a = (int)(fall * alpha + 0.5f);
                    if (a <= 0) continue;
                    if (a > 255) a = 255;
                    int pr = (cr * a + 127) / 255;
                    int pg = (cg * a + 127) / 255;
                    int pb = (cb * a + 127) / 255;
                    px[off + x] = (a << 24) | (pr << 16) | (pg << 8) | pb;
                }
            }
            try { Marshal.Copy(px, 0, data.Scan0, px.Length); }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }

        private void Glow(Graphics g, float cx, float cy, float r, Color c, int alpha)
        {
            if (r < 4f || alpha <= 0) return;
            if (alpha > 255) alpha = 255;
            int destSize = Math.Max(2, (int)(r * 2f + 0.5f));
            bool small = destSize <= 180;
            int spriteSize = small ? 64 : 256;
            int qa = ((alpha + 2) / 4) * 4;
            if (qa > 255) qa = 255;
            if (qa < 4) qa = 4;
            int cr = c.R, cg = c.G, cb = c.B;
            if (small)
            {
                cr = QuantChannel(cr, 16);
                cg = QuantChannel(cg, 16);
                cb = QuantChannel(cb, 16);
            }
            long key = ((long)spriteSize << 40) | ((long)cr << 32) | ((long)cg << 24) | ((long)cb << 16) | (uint)qa;
            Bitmap sprite;
            if (!_glowSprites.TryGetValue(key, out sprite))
            {
                if (_glowSprites.Count >= 384) DisposeGlowSprites();
                sprite = BuildGlowSprite(spriteSize, cr, cg, cb, qa);
                _glowSprites.Add(key, sprite);
            }
            Rectangle dest = new Rectangle((int)Math.Round(cx - r), (int)Math.Round(cy - r), destSize, destSize);
            InterpolationMode oldInterp = g.InterpolationMode;
            g.InterpolationMode = small ? InterpolationMode.Bilinear : InterpolationMode.NearestNeighbor;
            g.DrawImage(sprite, dest, 0, 0, spriteSize, spriteSize, GraphicsUnit.Pixel);
            g.InterpolationMode = oldInterp;
        }

        private readonly Dictionary<int, SolidBrush> _solidBrushCache = new Dictionary<int, SolidBrush>();
        private readonly Dictionary<long, Pen> _penCache = new Dictionary<long, Pen>();

        private static Color QuantColor4(Color c)
        {
            return Color.FromArgb(c.A,
                ((c.R + 8) / 17) * 17,
                ((c.G + 8) / 17) * 17,
                ((c.B + 8) / 17) * 17);
        }

        private void ClearSolidBrushCache()
        {
            foreach (KeyValuePair<int, SolidBrush> kv in _solidBrushCache) { try { kv.Value.Dispose(); } catch { } }
            _solidBrushCache.Clear();
        }

        private void ClearPenCache()
        {
            foreach (KeyValuePair<long, Pen> kv in _penCache) { try { kv.Value.Dispose(); } catch { } }
            _penCache.Clear();
        }

        private void ClearBrushCaches()
        {
            ClearSolidBrushCache();
            ClearPenCache();
        }

        private SolidBrush BrushOf(Color c)
        {
            int key = c.ToArgb();
            SolidBrush br;
            if (!_solidBrushCache.TryGetValue(key, out br))
            {
                if (_solidBrushCache.Count >= 1536) { ClearSolidBrushCache(); }
                br = new SolidBrush(c);
                _solidBrushCache.Add(key, br);
            }
            return br;
        }

        private Pen PenOf(Color c, float width)
        {
            if (width < 0.2f) width = 0.2f;
            int wi = (int)Math.Round(width * 20f);
            float qw = wi / 20f;
            long key = ((long)wi << 32) | (uint)c.ToArgb();
            Pen p;
            if (!_penCache.TryGetValue(key, out p))
            {
                if (_penCache.Count >= 3072) { ClearPenCache(); }
                p = new Pen(c, qw);
                _penCache.Add(key, p);
            }
            return p;
        }

        private void PaintSignature(Graphics g, int w, string index, string english, string chinese, Color tint)
        {
            float x = Math.Max(34f, w * 0.052f);
            g.DrawString(index + "  /  " + english, F(10.5f, FontStyle.Bold),
                BrushOf(WithAlpha(tint, 150)), x, 48f, SF);
            g.DrawString(chinese, F(11.5f), BrushOf(Color.FromArgb(64, 214, 222, 240)), x, 68f, SF);
        }

        private string _captionKey = "";
        private string _captionText = "";
        private float _captionX;

        private void PaintSongCaption(Graphics g, int w, VizFrame f)
        {
            Song s = null;
            try { s = Host.NowPlaying; } catch { }
            if (s == null) return;
            string key = (s.Key ?? "") + "|" + w;
            Font ft = F(11.5f);
            if (key != _captionKey)
            {
                string text = s.Name ?? "";
                string artist = s.ArtistText ?? "";
                if (artist.Length > 0 && artist != "未知歌手") text += "  —  " + artist;
                float max = w * 0.46f;
                float width = TW(g, text, ft);
                while (text.Length > 3 && width > max)
                {
                    text = text.Substring(0, text.Length - 2);
                    width = TW(g, text, ft);
                }
                _captionKey = key;
                _captionText = text;
                _captionX = w * 0.948f - width;
            }
            g.DrawString(_captionText, ft, BrushOf(Color.FromArgb(72, 200, 209, 229)), _captionX, 57f, SF);
        }

        private static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }
        private static float Lerp(float a, float b, float u) { return a + (b - a) * u; }
        private static float Ease(float u) { u = Clamp01(u); return 1f - (1f - u) * (1f - u) * (1f - u); }
        private static Color WithAlpha(Color c, int a)
        {
            return Color.FromArgb(a < 0 ? 0 : (a > 255 ? 255 : a), c.R, c.G, c.B);
        }
        private static Color Mix(Color a, Color b, float t)
        {
            t = Clamp01(t);
            return Color.FromArgb((int)Lerp(a.R, b.R, t), (int)Lerp(a.G, b.G, t), (int)Lerp(a.B, b.B, t));
        }
        private static float H01(int n)
        {
            unchecked
            {
                uint x = (uint)n;
                x = x * 1664525u + 1013904223u;
                x ^= x >> 16;
                x *= 2246822519u;
                x ^= x >> 13;
                return (x & 0x00ffffffu) / 16777216f;
            }
        }
    }
}
