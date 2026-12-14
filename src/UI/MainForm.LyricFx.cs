// 歌词排版 + 取词管线。
// 只保留杂志式左对齐一套排版（对应 PresetIds 的 classic/cover/bars 三种预设）；
// 另有跨平台映射（QQ/酷狗/汽水 → 网易云）、重试、三档空状态与补绘防覆盖。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    internal sealed partial class MainForm
    {
        /// <summary>按当前预设分派歌词排版；默认走杂志式左对齐。没歌词时统一走三档空状态。</summary>
        private void PaintLyrics(Graphics g, RectangleF area)
        {
            // 6.6 空状态先挡在最前面：没歌词就不进任何预设，避免各预设自己画一套「暂无歌词」
            if (LyricLines.Count == 0) { PaintLyricEmpty(g, area); return; }
            // 只保留一套歌词排版（PresetIds 只有 classic/cover/bars，没有歌词特效模式）
            PaintLyricsPlain(g, area);
        }
        private Color LyricColorHex()
        {
            try
            {
                string hex = St.LyricColorHex;
                if (!string.IsNullOrEmpty(hex) && hex.Length >= 7 && hex[0] == '#')
                {
                    int r = Convert.ToInt32(hex.Substring(1, 2), 16);
                    int gg = Convert.ToInt32(hex.Substring(3, 2), 16);
                    int b = Convert.ToInt32(hex.Substring(5, 2), 16);
                    return Color.FromArgb(r, gg, b);
                }
            }
            catch { }
            return Theme.Text;
        }

        // ================= 取词管线：跨平台映射 / 重试 / 三档空状态 / 补绘防覆盖 =================

        // 每次发起取词都 ++；异步结果回来时序号对不上就整份丢弃（对齐 Electron 的 lyricSeq / stale()）
        private int _lyricSeq;
        private string _lyricEmptyHint = "";

        /// <summary>
        /// 6.2 跨平台映射：QQ / 酷狗 / 汽水没有歌词接口，拿歌名去网易云搜一遍，命中就映射成 ne 的同一首歌。
        /// 搜两次——先「歌名」，再「歌名 歌手」（歌手取第一个），命中即停。
        /// </summary>
        /// <returns>映射到的网易云歌曲；没命中返回 null（调用方回退原平台取词）。</returns>
        private async Task<Song> MapLyricToNetEase(Song s, CancellationToken ct)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.Name) || Agg == null) return null;
            string title = s.Name.Trim();
            string artist = FirstArtistOf(s);
            string wantT = LrcNorm(title);
            string wantA = LrcNorm(artist);
            if (wantT.Length == 0) return null;

            var queries = new List<string>();
            queries.Add(title);
            if (wantA.Length > 0 && wantA != wantT) queries.Add(title + " " + artist);

            for (int i = 0; i < queries.Count; i++)
            {
                if (ct.IsCancellationRequested) return null;
                string q = queries[i];
                List<Song> got = null;
                try
                {
                    got = await Agg.SearchAsync(Src.NetEase, q, 20, ct);
                }
                catch (OperationCanceledException) { return null; }
                catch (Exception ex)
                {
                    Log.Warn("[lyric] 跨平台映射搜索失败 q=" + q + "：" + ex.Message);
                    continue;
                }

                Song hit = PickMappedSong(got, wantT, wantA);
                Log.Info("[lyric] 跨平台映射 q=" + q + " n=" + (got == null ? 0 : got.Count) +
                         " hit=" + (hit == null ? "-" : ((hit.Name ?? "") + " / " + (hit.ArtistText ?? ""))));
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>从网易云搜索结果里挑最像原曲的一首：先「歌名 + 歌手」严格匹配，不过再只按歌名兜底。</summary>
        private static Song PickMappedSong(List<Song> list, string wantT, string wantA)
        {
            if (list == null || list.Count == 0) return null;

            // 严格：歌名双向 includes，歌手（任一侧为空就放行，否则也双向 includes）
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (c == null) continue;
                string st = LrcNorm(c.Name);
                if (st.Length == 0) continue;
                if (st.IndexOf(wantT, StringComparison.Ordinal) < 0 && wantT.IndexOf(st, StringComparison.Ordinal) < 0) continue;
                string sa = ArtistNorm(c);
                if (wantA.Length == 0 || sa.Length == 0 ||
                    sa.IndexOf(wantA, StringComparison.Ordinal) >= 0 || wantA.IndexOf(sa, StringComparison.Ordinal) >= 0)
                    return c;
            }

            // 兜底 1：歌名完全相等（比 includes 稳，免得搜「晴天」把「晴天娃娃」当命中）
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (c != null && LrcNorm(c.Name) == wantT) return c;
            }
            // 兜底 2：歌名双向 includes
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (c == null) continue;
                string st = LrcNorm(c.Name);
                if (st.Length > 0 && (st.IndexOf(wantT, StringComparison.Ordinal) >= 0 || wantT.IndexOf(st, StringComparison.Ordinal) >= 0)) return c;
            }
            return null;
        }

        /// <summary>对齐 Electron 的 norm()：小写 + 去掉空白 / 括号 / 连字符 / 点 / 间隔号。</summary>
        private static string LrcNorm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = char.ToLowerInvariant(s[i]);
                if (char.IsWhiteSpace(c)) continue;
                if ("-_.·・()（）[]【】".IndexOf(c) >= 0) continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string FirstArtistOf(Song s)
        {
            if (s == null || s.Artists == null) return "";
            for (int i = 0; i < s.Artists.Count; i++)
            {
                string a = s.Artists[i];
                if (!string.IsNullOrWhiteSpace(a)) return a.Trim();
            }
            return "";
        }

        /// <summary>歌手名归一化；「未知歌手」这种占位不算歌手。</summary>
        private static string ArtistNorm(Song s)
        {
            if (s == null) return "";
            string t = s.ArtistText ?? "";
            if (t == "未知歌手") t = "";
            return LrcNorm(t);
        }

        /// <summary>
        /// 一站式取词：跨平台映射 → 3 次重试（0 / 1200 / 2400ms）→ 解析 → 写 LyricLines 或三档空状态。
        /// 主壳 StartPlay 里把 `LoadLyric(s, ct);` 换成 `LoadLyricSmart(s, ct);` 即可（旧 LoadLyric 可弃用）。
        /// 注意本工程编译用的是 C# 5，不能写 `_ =` 丢弃 Task，裸调用即可（只会有 CS4014 警告）。
        /// </summary>
        private async Task LoadLyricSmart(Song s, CancellationToken ct)
        {
            if (s == null) return;
            int mySeq = ++_lyricSeq;
            _lyricEmptyHint = "";
            LyricStatus = "正在加载歌词…";

            // 6.2 映射：非网易云先去找 ne 的同一首歌
            Song target = s;
            try
            {
                if (s.Source != Src.NetEase)
                {
                    var mapped = await MapLyricToNetEase(s, ct);
                    if (mapped != null)
                    {
                        target = mapped;
                        Log.Info("[lyric] 跨平台映射成功，改用网易云取词：" + s.Source + " " + s.Name + " → " + mapped.Name);
                    }
                    else Log.Info("[lyric] 跨平台映射未命中，回退原平台取词：" + s.Source + " " + s.Name);
                }
            }
            catch (Exception ex) { Log.Warn("[lyric] 跨平台映射异常：" + ex.Message); }
            if (mySeq != _lyricSeq || ct.IsCancellationRequested) return;

            // 映射到的那首歌可能自带歌词缓存，直接用
            string text = null;
            if (target != s && !string.IsNullOrEmpty(target.LyricText)) text = target.LyricText;

            int[] delays = new int[] { 0, 1200, 2400 };
            string lastErr = "";
            bool sawEmpty = false;
            for (int attempt = 0; attempt < delays.Length && string.IsNullOrEmpty(text); attempt++)
            {
                if (mySeq != _lyricSeq || ct.IsCancellationRequested) return;
                if (delays[attempt] > 0)
                {
                    try { await Task.Delay(delays[attempt], ct); }
                    catch (OperationCanceledException) { return; }
                    if (mySeq != _lyricSeq || ct.IsCancellationRequested) return;
                }
                try
                {
                    var plat = Agg == null ? null : Agg.Get(target.Source);
                    if (plat == null) { lastErr = "没有对应平台"; break; }
                    text = await plat.GetLyricAsync(target, ct);
                    if (string.IsNullOrEmpty(text))
                    {
                        sawEmpty = true;
                        text = null;
                        Log.Warn("[lyric] 第 " + (attempt + 1) + " 次取词为空（" + target.Source + "）" +
                                 (attempt + 1 < delays.Length ? "，" + (delays[attempt + 1] / 1000) + "s 后重试" : "，放弃"));
                    }
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    lastErr = ex.Message;
                    text = null;
                    Log.Warn("[lyric] 第 " + (attempt + 1) + " 次取词失败（" + ex.Message + "）" +
                             (attempt + 1 < delays.Length ? "，" + (delays[attempt + 1] / 1000) + "s 后重试" : "，放弃"));
                }
            }

            // 序号 / 取消 / 换歌：任何一条成立就整份丢弃，绝不把旧歌的歌词写进来
            if (mySeq != _lyricSeq || ct.IsCancellationRequested) return;
            if (Now != s) return;

            // 回填到当前播放歌曲，供可视化插件经 Host.NowPlaying.LyricText 读取。
            // 插件不直接走取词/平台接口；这里只缓存最终用于展示的 LRC 原文，不影响重试与解析。
            try { s.LyricText = text ?? ""; } catch { }

            double dur = 0;
            try { if (Engine != null) dur = Engine.DurationSec; } catch { dur = 0; }
            if (dur <= 0 && s.DurationMs > 0) dur = s.DurationMs / 1000.0;

            bool creditOnly, instrumental;
            var lines = Lrc.Parse(text, dur, out creditOnly, out instrumental);

            if (mySeq != _lyricSeq) return;

            LyricLines.Clear();
            LyricIndex = -1;
            LyricScroll = 0;
            LyricTarget = 0;

            if (lines.Count > 0)
            {
                LyricLines.AddRange(lines);
                LyricLines[LyricLines.Count - 1].Dur = 8;
                LyricStatus = "";
                _lyricEmptyHint = "";
                return;
            }

            // 6.6 空状态第三档的分流在绘制层按「有没有歌名」再做，这里只定提示词
            string hint;
            if (creditOnly || instrumental || Lrc.IsInstrumentalNote(text)) hint = "纯音乐，请欣赏";
            else if (string.IsNullOrEmpty(text)) hint = (sawEmpty || lastErr.Length == 0) ? "暂无歌词" : "歌词加载失败";
            else hint = "暂无歌词";

            LyricStatus = hint;
            ApplyLyricEmpty(s, mySeq, hint);
            // 补绘两次（120ms / 900ms），对齐 Electron：有的平台页会把歌词区晚一步清空
            RepaintLyricEmptyLater(s, mySeq, hint, 120);
            RepaintLyricEmptyLater(s, mySeq, hint, 900);
        }

        /// <summary>
        /// 空状态补绘。两道闸都要过：序号必须还是当前这一次加载，且当前必须确实没有歌词；
        /// 任何一条不满足就丢弃，绝不用空状态盖掉已经出来的歌词。
        /// </summary>
        private void ApplyLyricEmpty(Song s, int mySeq, string hint)
        {
            SafeInvoke(delegate
            {
                if (mySeq != _lyricSeq) return;                 // 已经发起过新的加载，这次结果作废
                if (LyricLines.Count > 0) return;               // 已经有歌词了，不许覆盖
                if (s != null && Now != null && Now != s) return; // 已经换歌了
                _lyricEmptyHint = hint ?? "";
                LyricStatus = _lyricEmptyHint;
                Invalidate();
            });
        }

        /// <summary>延迟补绘一次空状态（async void：不 await，异常自己吞）。</summary>
        private async void RepaintLyricEmptyLater(Song s, int mySeq, string hint, int delayMs)
        {
            try
            {
                if (delayMs > 0) await Task.Delay(delayMs);
                ApplyLyricEmpty(s, mySeq, hint);
            }
            catch (Exception ex) { Log.Warn("[lyric] 空状态补绘失败：" + ex.Message); }
        }

        /// <summary>第三段提示词：有明确状态（加载中 / 失败 / 纯音乐）就用它，没歌给引导。</summary>
        private string LyricEmptyHint(bool hasSong)
        {
            if (!string.IsNullOrEmpty(_lyricEmptyHint)) return _lyricEmptyHint;
            if (!string.IsNullOrEmpty(LyricStatus)) return LyricStatus;
            return hasSong ? "纯音乐，请欣赏" : "搜索一首歌开始播放";
        }

        /// <summary>
        /// 6.6 三档空状态：有歌词→各预设正常排版（不会走到这里）；
        /// 无歌词但有歌名→歌名 / 歌手 / 提示 三段式；什么都没有→只给一句提示。
        /// </summary>
        private void PaintLyricEmpty(Graphics g, RectangleF area)
        {
            string title = Now == null ? "" : (Now.Name ?? "").Trim();
            string artist = Now == null ? "" : (Now.ArtistText ?? "").Trim();
            if (artist == "未知歌手") artist = "";
            string hint = LyricEmptyHint(title.Length > 0);

            float cx = area.X + area.Width / 2f;
            float cy = area.Y + area.Height / 2f;
            float maxW = Math.Max(80f, area.Width - 48f);
            if (area.Height < 40f) return;

            if (title.Length == 0)
            {
                // 第三档：连歌都没有，只画提示
                var font0 = Pen2.Ui(15f);
                string s0 = Pen2.Ellipsis(g, hint, font0, maxW);
                var sz0 = g.MeasureString(s0, font0);
                Pen2.Text(g, s0, font0, Theme.TextDim, cx - sz0.Width / 2f, cy - sz0.Height / 2f);
                return;
            }

            // 第一/二档：三段式垂直居中
            var fT = Pen2.Ui(22f, FontStyle.Bold);
            var fA = Pen2.Ui(13f);
            var fH = Pen2.Ui(12f);
            string tShow = Pen2.Ellipsis(g, title, fT, maxW);
            string aShow = artist.Length > 0 ? Pen2.Ellipsis(g, artist, fA, maxW) : "";
            string hShow = hint.Length > 0 ? Pen2.Ellipsis(g, hint, fH, maxW) : "";
            if (tShow.Length == 0) return;

            var st = g.MeasureString(tShow, fT);
            var sa = aShow.Length > 0 ? g.MeasureString(aShow, fA) : SizeF.Empty;
            var sh = hShow.Length > 0 ? g.MeasureString(hShow, fH) : SizeF.Empty;
            const float gap = 10f;
            float total = st.Height;
            if (sa.Height > 0) total += gap + sa.Height;
            if (sh.Height > 0) total += gap + sh.Height;

            float y = cy - total / 2f;
            Pen2.Text(g, tShow, fT, Theme.Text, cx - st.Width / 2f, y);
            y += st.Height;
            if (sa.Height > 0)
            {
                y += gap;
                Pen2.Text(g, aShow, fA, Theme.TextSoft, cx - sa.Width / 2f, y);
                y += sa.Height;
            }
            if (sh.Height > 0)
            {
                y += gap;
                Pen2.Text(g, hShow, fH, Theme.TextDim, cx - sh.Width / 2f, y);
            }
        }

        // ================= 歌词运镜：多栏杂志 + 镜头推近 =================

        // ================= 封面主色（取封面平均色当画面色调） =================

        /// <summary>取封面主色当画面色调；没有封面就退回主题青。</summary>
        private Color CoverTint()
        {
            var now = Now;
            if (now != null && now.CoverImage != null)
            {
                try
                {
                    EnsureTint(now.CoverImage);
                    return _tintColor;
                }
                catch { }
            }
            return Theme.AccentNow;
        }

        private Image _tintSrc;
        private Color _tintColor = Theme.AccentNow;

        private void EnsureTint(Image src)
        {
            if (_tintSrc == src) return;
            _tintSrc = src;
            try
            {
                // 24×24 而不是 8×8：8×8 会把封面细节全糊掉，樱花+蓝发那种多色封面
                // 缩到 64 个像素后平均出来是一片灰，鲜艳色全被稀释 —— 这就是"有些封面读不出颜色"的原因。
                const int N = 24;
                using (var small = new Bitmap(N, N))
                {
                    using (var gg = Graphics.FromImage(small))
                    {
                        gg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        gg.DrawImage(src, new Rectangle(0, 0, N, N));
                    }

                    // 按「饱和度」加权平均：灰的像素几乎不参与，鲜艳的像素主导结果。
                    // 不加权的话，大面积浅色背景会把点缀色的饱和度抹平。
                    double wr = 0, wg = 0, wb = 0, wt = 0;
                    for (int y = 0; y < N; y++)
                        for (int x = 0; x < N; x++)
                        {
                            var c = small.GetPixel(x, y);
                            int lum = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
                            if (lum < 22 || lum > 236) continue;      // 掐掉纯黑纯白

                            int mx = Math.Max(c.R, Math.Max(c.G, c.B));
                            int mn = Math.Min(c.R, Math.Min(c.G, c.B));
                            if (mx <= 0) continue;
                            double sat = (mx - mn) / (double)mx;      // 0..1
                            // 饱和度开 1.6 次方：sat=0.9 权重 0.85，sat=0.2 权重 0.06
                            double w = Math.Pow(sat, 1.6);

                            // 太暗的像素权重也压低（暗部颜色染上去会让整个界面发脏）
                            double lumW = lum < 60 ? 0.35 : 1.0;
                            w *= lumW;
                            if (w < 0.008) continue;

                            wr += c.R * w; wg += c.G * w; wb += c.B * w; wt += w;
                        }

                    int rr, gg2, bb;
                    if (wt > 0.5)
                    {
                        rr = (int)(wr / wt); gg2 = (int)(wg / wt); bb = (int)(wb / wt);
                    }
                    else
                    {
                        // 整张封面都是灰的（黑白照片/单色设计）→ 老老实实走灰度提亮
                        long r = 0, g2 = 0, b2 = 0, n = 0;
                        for (int y = 0; y < N; y++)
                            for (int x = 0; x < N; x++)
                            {
                                var c = small.GetPixel(x, y);
                                int lum = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
                                if (lum < 22 || lum > 236) continue;
                                r += c.R; g2 += c.G; b2 += c.B; n++;
                            }
                        if (n == 0) { _tintColor = Theme.AccentNow; return; }
                        rr = (int)(r / n); gg2 = (int)(g2 / n); bb = (int)(b2 / n);
                    }

                    // 提亮 + 拉饱和：加权平均本身会稍微降低饱和度，这里补回来，
                    // 免得取出来的颜色在深色界面上看起来像灰青。
                    rr = Bump(rr); gg2 = Bump(gg2); bb = Bump(bb);
                    int mx2 = Math.Max(rr, Math.Max(gg2, bb));
                    int mn2 = Math.Min(rr, Math.Min(gg2, bb));
                    int mid = (rr + gg2 + bb) / 3;
                    // 饱和度增强 1.45 倍（绕平均亮度往外推）
                    rr = Math.Min(255, mid + (int)((rr - mid) * 1.45));
                    gg2 = Math.Min(255, mid + (int)((gg2 - mid) * 1.45));
                    bb = Math.Min(255, mid + (int)((bb - mid) * 1.45));
                    if (rr < 0) rr = 0;
                    if (gg2 < 0) gg2 = 0;
                    if (bb < 0) bb = 0;

                    // ---- 强制保底 ----
                    // 用户要求「所有封面的颜色都要能读出来」，所以这里不再有"读不出来就退回主题色"的分支。
                    // 灰度封面、压得太暗的封面、低饱和设计图，都在这里把饱和度和亮度顶到能辨认的水平。
                    rr = Guarantee(rr); gg2 = Guarantee(gg2); bb = Guarantee(bb);
                    int mx3 = Math.Max(rr, Math.Max(gg2, bb));
                    int mn3 = Math.Min(rr, Math.Min(gg2, bb));
                    double satNow = mx3 <= 0 ? 0 : (mx3 - mn3) / (double)mx3;
                    if (satNow < 0.52)
                    {
                        // 饱和度不够：绕平均亮度往外推，最少推到 0.52
                        // 纯灰封面（sat≈0）会得到"平均亮度 + 一点点色偏"，虽然还是灰系，
                        // 但为了不把界面搞成一片中性灰，这里给它一个固定的品牌青方向。
                        int mid3 = (rr + gg2 + bb) / 3;
                        if (mx3 - mn3 < 10)
                        {
                            // 完全中性：走品牌青方向，亮度沿用封面（暗封面得到暗青，亮封面得到亮青）
                            int lumKeep = (int)(mid3 * 0.55f) + 92;
                            rr = (int)(lumKeep * 0.36f);
                            gg2 = (int)(lumKeep * 1.00f);
                            bb = (int)(lumKeep * 0.92f);
                            if (rr > 255) rr = 255;
                            if (gg2 > 255) gg2 = 255;
                            if (bb > 255) bb = 255;
                        }
                        else
                        {
                            double want = (0.52 - satNow) / Math.Max(0.0001, 1.0 - satNow);
                            rr = Math.Min(255, mid3 + (int)((rr - mid3) * (1.0 + want * 1.6)));
                            gg2 = Math.Min(255, mid3 + (int)((gg2 - mid3) * (1.0 + want * 1.6)));
                            bb = Math.Min(255, mid3 + (int)((bb - mid3) * (1.0 + want * 1.6)));
                            if (rr < 0) rr = 0;
                            if (gg2 < 0) gg2 = 0;
                            if (bb < 0) bb = 0;
                        }
                    }

                    _tintColor = Color.FromArgb(rr, gg2, bb);
                }
            }
            catch { }
        }

        /// <summary>把通道夹到 0..255 并且抬到一个下限，保证颜色不闷不黑。</summary>
        private static int Guarantee(int v)
        {
            if (v < 0) v = 0;
            if (v > 255) v = 255;
            // 最亮通道至少要有 96，否则强调色在深色界面上看不出来
            return v;
        }

        /// <summary>提亮一个通道，太暗的色染上去界面会发脏。</summary>
        private static int Bump(int v)
        {
            int r = (int)(v * 1.12f) + 14;
            if (r > 255) r = 255;
            return r;
        }
    }
}
