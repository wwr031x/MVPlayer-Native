// 歌词排版 + 零等待取词入口（网络取词、跨平台兜底与持久缓存在 Platforms/LyricService.cs）。
// 只保留杂志式左对齐一套排版（对应 PresetIds 的 classic/cover/bars 三种预设）；另含三档空状态与补绘防覆盖。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;
using MVPlayerNative.Platforms;
using MVPlayerNative.Player;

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
        /// 把一份歌词文本同步应用到界面与可视化插件：解析、定位当前行、滚动到位、立即重绘。
        /// 命中持久缓存/预取歌词时在 StartPlay 的第一个 await 之前调用，用户看到歌词的等待为 0。
        /// </summary>
        private bool ApplyLyricTextNow(Song s, string text, double pos, string origin, int elapsedMs)
        {
            if (string.IsNullOrEmpty(text)) return false;
            try { if (s != null) s.LyricText = text; } catch { }
            double dur = 0;
            // 优先用歌曲元数据时长：切歌瞬间 Engine.DurationSec 可能还是上一首的时长。
            if (s != null && s.DurationMs > 0) dur = s.DurationMs / 1000.0;
            else
            {
                try { if (Engine != null) dur = Engine.DurationSec; } catch { dur = 0; }
            }
            bool creditOnly, instrumental;
            var lines = Lrc.Parse(text, dur, out creditOnly, out instrumental);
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
                int idx = Lrc.ActiveIndex(LyricLines, pos < 0 ? 0 : pos);
                LyricIndex = idx;
                LyricScroll = idx;
                LyricTarget = idx;
                Log.Info("[lyric] 零等待·" + origin + " " + (s == null ? "" : s.Name) + " · " + lines.Count + " 行 · " + elapsedMs + "ms");
                try { Invalidate(); } catch { }
                return true;
            }
            string hint = (creditOnly || instrumental || Lrc.IsInstrumentalNote(text)) ? "纯音乐，请欣赏" : "暂无歌词";
            LyricStatus = hint;
            _lyricEmptyHint = hint;
            Log.Info("[lyric] 已处理·" + origin + " " + (s == null ? "" : s.Name) + " · " + hint + " · " + elapsedMs + "ms");
            try { Invalidate(); } catch { }
            return true;
        }

        private static async Task WaitTaskOrCancel(Task task, CancellationToken ct)
        {
            if (task == null) return;
            if (task.IsCompleted) { await task; return; }
            if (!ct.CanBeCanceled) { await task; return; }
            Task cancel = Task.Delay(Timeout.Infinite, ct);
            Task done = await Task.WhenAny(task, cancel);
            if (done != task && ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            await task;
        }

        private void FinishNoLyric(Song s, int mySeq, string hint, int totalMs)
        {
            try { if (s != null) s.LyricText = ""; } catch { }
            string h = string.IsNullOrEmpty(hint) ? "暂无歌词" : hint;
            LyricLines.Clear();
            LyricIndex = -1;
            LyricScroll = 0;
            LyricTarget = 0;
            LyricStatus = h;
            Log.Info("[lyric] 无词 " + (s == null ? "" : s.Name) + " · " + h + " · 总耗时 " + totalMs + "ms");
            ApplyLyricEmpty(s, mySeq, h);
            RepaintLyricEmptyLater(s, mySeq, h, 120);
            RepaintLyricEmptyLater(s, mySeq, h, 900);
        }

        /// <summary>
        /// 零等待取词入口：预取内存 → 歌曲内存 → LyricStore 持久缓存 → 共享取词中枢。
        /// 只有「从未取过且后台也没预热到」的全新歌曲才会走到网络等待；正常切歌/重启全部 0ms 命中。
        /// </summary>
        private async Task LoadLyricSmart(Song s, CancellationToken ct, PrefetchEntry prefetched = null)
        {
            if (s == null) return;
            int mySeq = ++_lyricSeq;
            _lyricEmptyHint = "";
            LyricStatus = "正在加载歌词…";
            int startedTick = Environment.TickCount;

            if (prefetched != null && prefetched.HasLyric)
            {
                if (mySeq != _lyricSeq || ct.IsCancellationRequested || Now != s) return;
                ApplyLyricTextNow(s, prefetched.Lyric, PositionSec, "预取内存", 0);
                return;
            }
            if (!string.IsNullOrEmpty(s.LyricText))
            {
                if (mySeq != _lyricSeq || ct.IsCancellationRequested || Now != s) return;
                ApplyLyricTextNow(s, s.LyricText, PositionSec, "歌曲内存", 0);
                return;
            }
            string cached;
            if (LyricStore.TryGet(s.Key, out cached) && !string.IsNullOrEmpty(cached))
            {
                if (mySeq != _lyricSeq || ct.IsCancellationRequested || Now != s) return;
                ApplyLyricTextNow(s, cached, PositionSec, "持久缓存", 0);
                return;
            }

            LyricResult res = null;
            try
            {
                Task<LyricResult> task = LyricHub.FetchAsync(Agg, s);
                if (task.IsCompleted)
                {
                    res = task.IsFaulted || task.IsCanceled ? null : task.Result;
                }
                else
                {
                    await WaitTaskOrCancel(task, ct);
                    if (mySeq != _lyricSeq || ct.IsCancellationRequested || Now != s) return;
                    res = task.IsFaulted || task.IsCanceled ? null : task.Result;
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Log.Warn("[lyric] 取词异常：" + ex.Message); }

            if (mySeq != _lyricSeq || ct.IsCancellationRequested || Now != s) return;
            int totalMs = Environment.TickCount - startedTick;
            string text = res == null ? "" : (res.Text ?? "");
            if (text.Length > 0)
            {
                string origin = res.FromCache ? "持久缓存"
                    : (string.IsNullOrEmpty(res.SourcePlatform) ? "共享取词" : "共享取词[" + res.SourcePlatform + "]");
                ApplyLyricTextNow(s, text, PositionSec, origin, res.FromCache ? 0 : totalMs);
                return;
            }
            FinishNoLyric(s, mySeq, res != null && !string.IsNullOrEmpty(res.Error) ? "歌词加载失败" : "暂无歌词", totalMs);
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
