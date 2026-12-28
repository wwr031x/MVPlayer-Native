// 元旦彩蛋（2027）的界面层：23:59 跨年倒计时卡片 -> 零点祝福烟花 -> 元旦当天角落小徽章。
// 重要：这是隐藏彩蛋，不写入公告 / 更新日志 / 设置页；只在本地日期命中 2026-12-31 23:59 ~ 2027-01-01 全天时生效。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    internal sealed partial class MainForm
    {
        private struct NyBurst
        {
            public float X, Y, Delay, Radius;
            public int Color;
        }

        private struct NySpark
        {
            public int Burst;
            public float Angle, Speed, Delay, Life, Size;
            public int Color;
        }

        // 固定节日色板：金 / 珊瑚红 / 冰蓝 / 淡紫 / 樱粉 / 暖白
        private static readonly Color[] NyPalette = new Color[]
        {
            Color.FromArgb(255, 216, 126),
            Color.FromArgb(255, 120, 132),
            Color.FromArgb(108, 228, 255),
            Color.FromArgb(186, 146, 255),
            Color.FromArgb(255, 138, 198),
            Color.FromArgb(255, 246, 222)
        };

        private NewYearMoment _nyMoment;
        private bool _nyMomentInit;
        private float _nyAnim;
        private float _nyCelebrateT;
        private bool _nyCelebrateDismissed;
        private bool _nyGreetingOpen;
        private float _nyGreetingT;
        private bool _nyDynamic;
        private NyBurst[] _nyBursts;
        private NySpark[] _nySparks;
        private SolidBrush[] _nySparkBrushes;

        // 透明度按 8 阶梯量化：Pen2 的画刷/路径缓存按颜色键保存，逐帧浮点透明度会让缓存无上限增长。
        private static int NyQ(int alpha)
        {
            if (alpha <= 0) return 0;
            if (alpha > 248) alpha = 248;
            return (alpha / 8) * 8;
        }

        private static int NyOp(float a)
        {
            if (a <= 0f) return 0;
            if (a >= 1f) return 248;
            return NyQ((int)(a * 255f));
        }

        private void InitNewYearEgg()
        {
            _nyMoment = NewYearEgg.Evaluate(DateTime.Now);
            _nyMomentInit = true;
            _nyAnim = 0f;

            float[] bx = { 0.17f, 0.83f, 0.29f, 0.71f, 0.50f, 0.11f, 0.89f };
            float[] by = { 0.25f, 0.22f, 0.15f, 0.17f, 0.12f, 0.50f, 0.47f };
            float[] bd = { 0.02f, 0.30f, 0.58f, 0.88f, 1.20f, 1.52f, 1.84f };
            float[] br = { 1.14f, 1.10f, 1.02f, 1.06f, 1.18f, 1.00f, 1.02f };

            _nyBursts = new NyBurst[bx.Length];
            var rng = new Random(20270101);
            const int perBurst = 26;
            _nySparks = new NySpark[bx.Length * perBurst];
            int k = 0;
            for (int bi = 0; bi < bx.Length; bi++)
            {
                _nyBursts[bi] = new NyBurst
                {
                    X = bx[bi],
                    Y = by[bi],
                    Delay = bd[bi],
                    Radius = br[bi],
                    Color = bi % NyPalette.Length
                };
                for (int si = 0; si < perBurst; si++)
                {
                    bool outer = si < 18;
                    int count = outer ? 18 : 8;
                    int idx = outer ? si : si - 18;
                    float ang = (float)(idx * Math.PI * 2.0 / count + (rng.NextDouble() - 0.5) * 0.26);
                    int col = rng.Next(10) < 7 ? (bi % NyPalette.Length) : (rng.Next(2) == 0 ? 5 : 0);
                    _nySparks[k++] = new NySpark
                    {
                        Burst = bi,
                        Angle = ang,
                        Speed = outer ? 94f + (float)rng.NextDouble() * 110f : 48f + (float)rng.NextDouble() * 44f,
                        Delay = (float)rng.NextDouble() * 0.05f,
                        Life = outer ? 1.45f + (float)rng.NextDouble() * 0.42f : 1.08f + (float)rng.NextDouble() * 0.30f,
                        Size = outer ? 2.4f + (float)rng.NextDouble() * 1.7f : 1.9f + (float)rng.NextDouble() * 1.2f,
                        Color = col
                    };
                }
            }

            _nySparkBrushes = new SolidBrush[NyPalette.Length];
            for (int i = 0; i < NyPalette.Length; i++) _nySparkBrushes[i] = new SolidBrush(NyPalette[i]);
        }

        private bool NewYearChipVisible()
        {
            if (_nyMoment.Phase == NewYearPhase.Greeting) return true;
            if (_nyMoment.Phase == NewYearPhase.Celebrate && !NewYearOverlayVisible()) return true;
            return false;
        }

        private bool NewYearOverlayVisible()
        {
            if (_nyGreetingOpen) return true;
            if (_nyMoment.Phase != NewYearPhase.Celebrate || _nyCelebrateDismissed) return false;
            return _nyCelebrateT < 9.0f;
        }

        private void TickNewYear(float dt)
        {
            if (!_nyMomentInit) InitNewYearEgg();
            NewYearMoment now = NewYearEgg.Evaluate(DateTime.Now);
            NewYearPhase old = _nyMoment.Phase;
            _nyMoment = now;
            if (now.Phase != old)
            {
                _nyAnim = 0f;
                if (now.Phase == NewYearPhase.Celebrate)
                {
                    _nyCelebrateT = 0f;
                    _nyCelebrateDismissed = false;
                    _nyGreetingOpen = false;
                    Log.Info("元旦彩蛋：进入零点祝福");
                }
                else if (now.Phase == NewYearPhase.Greeting)
                {
                    _nyGreetingOpen = false;
                }
                else if (now.Phase == NewYearPhase.None)
                {
                    _nyGreetingOpen = false;
                }
                else if (now.Phase == NewYearPhase.Countdown)
                {
                    Log.Info("元旦彩蛋：进入跨年倒计时");
                }
            }

            float goal = now.Phase == NewYearPhase.None ? 0f : 1f;
            if (_nyAnim < goal) _nyAnim = Math.Min(goal, _nyAnim + dt / 0.35f);
            else if (_nyAnim > goal) _nyAnim = Math.Max(goal, _nyAnim - dt / 0.25f);

            // 启动页还在时不计零点祝福的 9 秒展示时间：零点前后刚打开软件也能完整看到整段烟花
            if (now.Phase == NewYearPhase.Celebrate && !_nyGreetingOpen && BootT <= 0f)
                _nyCelebrateT += dt;
            if (_nyGreetingOpen) _nyGreetingT += dt;

            bool overlay = NewYearOverlayVisible();
            _nyDynamic = now.Phase == NewYearPhase.Countdown || overlay || _nyAnim < 0.998f;
        }

        private void OpenNewYearGreeting()
        {
            _nyGreetingOpen = true;
            _nyGreetingT = 0f;
            if (_nyMoment.Phase == NewYearPhase.Celebrate) _nyCelebrateDismissed = true;
            Invalidate();
        }

        private void DismissNewYearOverlay()
        {
            if (_nyGreetingOpen) _nyGreetingOpen = false;
            else if (_nyMoment.Phase == NewYearPhase.Celebrate) _nyCelebrateDismissed = true;
            Invalidate();
        }

        private void PaintNewYear(Graphics g)
        {
            if (!_nyMomentInit) return;
            if (NewYearOverlayVisible())
            {
                PaintNewYearCelebrate(g);
                return;
            }
            if (_nyMoment.Phase == NewYearPhase.Countdown)
            {
                PaintNewYearCountdown(g);
                return;
            }
            if (NewYearChipVisible()) PaintNewYearChip(g);
        }

        // ---- 23:59:00 ~ 00:00:00：不挡操作的小卡片 + 环形倒数 ----
        private void PaintNewYearCountdown(Graphics g)
        {
            float a = Ease.OutCubic(Ease.Clamp01(_nyAnim));
            if (a <= 0.01f) return;
            int op = NyOp(a);
            if (op < 4) return;

            int W = VW, H = VH;
            int sec = _nyMoment.SecondsLeft;
            bool hot = sec <= 10;
            float pulse = hot ? (0.5f + 0.5f * (float)Math.Sin(Time * 7.5)) : 0f;

            Color gold = Color.FromArgb(255, 214, 126);
            Color coral = Color.FromArgb(255, 122, 104);
            Color accent = hot ? Pen2.Lerp(gold, coral, 0.4f + 0.6f * pulse) : gold;
            float frac = (float)Math.Max(0.0, Math.Min(1.0, _nyMoment.Fraction));

            const float cardW = 456f;
            const float cardH = 136f;
            float cx = W / 2f;
            float topY = Math.Max(_fullScreen ? 42f : Theme.TopBarH + 26f, H * 0.16f);
            float slide = (1f - a) * 12f;
            var card = new RectangleF(cx - cardW / 2f, topY + slide, cardW, cardH);

            Pen2.DrawGlow(g, accent, cx, card.Y + cardH / 2f, 260f, 0.20f * a);
            Pen2.FillRound(g, new RectangleF(card.X + 10, card.Y + 8, card.Width - 20, card.Height), 26f,
                Color.FromArgb(NyQ((int)(70 * a)), 0, 0, 0));
            Pen2.FillRound(g, card, 26f, Color.FromArgb(NyQ((int)(236 * a)), 13, 16, 30));
            Pen2.StrokeRound(g, card, 26f,
                Color.FromArgb(NyQ((int)((hot ? 150 : 108) * a)), accent.R, accent.G, accent.B), 1.2f);
            Pen2.Line(g, card.X + 30, card.Y + 1.2f, card.Right - 30, card.Y + 1.2f,
                Color.FromArgb(NyQ((int)(54 * a)), 255, 255, 255), 1f);

            // 左侧文案
            float lx = card.X + 28f;
            float textW = cardW - 154f;
            Pen2.TextL(g, "2027 · NEW YEAR", Pen2.Ui(9.5f, FontStyle.Bold),
                Color.FromArgb(NyQ((int)(228 * a)), accent.R, accent.G, accent.B),
                new RectangleF(lx, card.Y + 15f, textW, 16f));
            Pen2.TextL(g, "2027 即将到来", Pen2.Ui(18f, FontStyle.Bold),
                Color.FromArgb(NyQ((int)(252 * a)), 245, 247, 255),
                new RectangleF(lx, card.Y + 32f, textW, 28f));
            string sub = hot ? ("最后 " + sec + " 秒 · 准备跨年") : ("最后 " + sec + " 秒 · 好歌相伴");
            Pen2.TextL(g, sub, Pen2.Ui(11.2f),
                Color.FromArgb(NyQ((int)(195 * a)), 190, 200, 222),
                new RectangleF(lx, card.Y + 63f, textW, 20f));

            // 底部进度条（按 3px 量化，避免路径缓存被连续浮点宽度刷爆）
            float trackW = textW - 2f;
            var track = new RectangleF(lx, card.Y + 96f, trackW, 5f);
            Pen2.FillRound(g, track, 2.5f, Color.FromArgb(NyQ((int)(24 * a)), 255, 255, 255));
            float fillW = (float)Math.Round(trackW * frac / 3f) * 3f;
            if (fillW > 5f)
            {
                Pen2.FillRound(g, new RectangleF(lx, card.Y + 96f, fillW, 5f), 2.5f,
                    Color.FromArgb(NyQ((int)(235 * a)), accent.R, accent.G, accent.B));
                g.FillEllipse(Pen2.B(Color.FromArgb(NyQ((int)(255 * a)), 255, 245, 220)),
                    lx + fillW - 3f, card.Y + 95f, 7f, 7f);
            }

            // 右侧环形倒数
            float rcx = card.Right - 66f;
            float rcy = card.Y + cardH / 2f;
            const float rad = 43f;
            if (hot) Pen2.DrawGlow(g, accent, rcx, rcy, 64f, (0.20f + 0.16f * pulse) * a);
            using (var bgPen = new Pen(Color.FromArgb(NyQ((int)(24 * a)), 255, 255, 255), 6f))
                g.DrawEllipse(bgPen, rcx - rad, rcy - rad, rad * 2f, rad * 2f);
            float sweep = 360f * (1f - frac);
            if (sweep > 0.4f)
            {
                using (var ringPen = new Pen(Color.FromArgb(NyQ((int)(246 * a)), accent.R, accent.G, accent.B), 6f))
                {
                    ringPen.StartCap = LineCap.Round;
                    ringPen.EndCap = LineCap.Round;
                    g.DrawArc(ringPen, rcx - rad, rcy - rad, rad * 2f, rad * 2f, -90f, sweep);
                }
            }
            using (var innerPen = new Pen(Color.FromArgb(NyQ((int)(18 * a)), 255, 255, 255), 1f))
                g.DrawEllipse(innerPen, rcx - rad + 7f, rcy - rad + 7f, (rad - 7f) * 2f, (rad - 7f) * 2f);
            Pen2.TextC(g, sec.ToString("00"), Pen2.Mono(25f, FontStyle.Bold),
                Color.FromArgb(NyQ((int)(252 * a)), 250, 244, 228),
                new RectangleF(rcx - 34f, rcy - 24f, 68f, 31f));
            Pen2.TextC(g, "秒", Pen2.Ui(9.5f),
                Color.FromArgb(NyQ((int)(165 * a)), 178, 190, 212),
                new RectangleF(rcx - 34f, rcy + 7f, 68f, 16f));
        }

        // ---- 00:00:00 起：全屏烟花祝福（9 秒后自动退到小徽章，也可点击收起） ----
        private void PaintNewYearCelebrate(Graphics g)
        {
            int W = VW, H = VH;
            bool fromChip = _nyGreetingOpen || _nyMoment.Phase == NewYearPhase.Greeting;
            float t = fromChip ? _nyGreetingT : _nyCelebrateT;
            float lifeA = 1f;
            if (!fromChip)
            {
                // 固定 9 秒展示，最后 0.5 秒淡出，避免突然消失
                lifeA = Ease.Clamp01((9.0f - t) / 0.5f);
            }
            float a = Ease.OutCubic(Ease.Clamp01(t / 0.45f)) * lifeA;
            if (a <= 0.004f) return;
            int op = NyOp(a);
            if (op < 4) return;

            // 夜色底淡入到完全不透明，避免主舞台的大封面/歌词在白字祝福后面透出来
            int veilA = (int)Math.Round(255.0 * Math.Max(0.0, Math.Min(1.0, a)));
            if (veilA > 0)
            {
                using (var veil = new SolidBrush(Color.FromArgb(veilA, 5, 7, 17)))
                    g.FillRectangle(veil, 0, 0, W, H);
            }
            Pen2.DrawGlow(g, Color.FromArgb(255, 198, 96), W * 0.50f, H * 0.31f, 300f, 0.22f * a);
            Pen2.DrawGlow(g, Color.FromArgb(78, 178, 255), W * 0.14f, H * 0.20f, 190f, 0.17f * a);
            Pen2.DrawGlow(g, Color.FromArgb(255, 96, 164), W * 0.86f, H * 0.23f, 190f, 0.15f * a);

            DrawNewYearFireworks(g, t, a, W, H);

            float pop = Ease.OutCubic(Ease.Clamp01(t / 0.55f));
            float baseY = H * 0.50f + (1f - pop) * 26f;
            float cx = W / 2f;

            // 主年份
            var yearR = new RectangleF(0, baseY - 162f, W, 116f);
            Pen2.DrawGlow(g, Color.FromArgb(255, 206, 110), cx, baseY - 104f, 260f, 0.34f * a);
            Pen2.TextC(g, "2027", Pen2.Ui(92f, FontStyle.Bold),
                Color.FromArgb(NyQ((int)(70 * a)), 0, 0, 0),
                new RectangleF(0, baseY - 158f, W, 116f));
            Pen2.TextC(g, "2027", Pen2.Ui(92f, FontStyle.Bold),
                Color.FromArgb(op, 255, 224, 146), yearR);

            float ly = baseY - 104f;
            using (var linePen = new Pen(Color.FromArgb(NyQ((int)(120 * a)), 255, 214, 130), 1f))
            {
                g.DrawLine(linePen, cx - 188f, ly, cx - 142f, ly);
                g.DrawLine(linePen, cx + 142f, ly, cx + 188f, ly);
            }
            Pen2.TextC(g, "✦", Pen2.Icon(11f), Color.FromArgb(NyQ((int)(210 * a)), 255, 218, 136),
                new RectangleF(cx - 214f, ly - 9f, 18f, 18f));
            Pen2.TextC(g, "✦", Pen2.Icon(11f), Color.FromArgb(NyQ((int)(210 * a)), 255, 218, 136),
                new RectangleF(cx + 196f, ly - 9f, 18f, 18f));

            // 祝福文案
            Pen2.DrawGlow(g, Color.FromArgb(255, 184, 96), cx, baseY - 6f, 130f, 0.18f * a);
            Pen2.TextC(g, "元旦快乐", Pen2.Ui(34f, FontStyle.Bold),
                Color.FromArgb(op, 255, 255, 255), new RectangleF(0, baseY - 32f, W, 48f));
            Pen2.TextC(g, "愿新的一年，有好歌相伴", Pen2.Ui(13.5f),
                Color.FromArgb(NyQ((int)(212 * a)), 210, 220, 240),
                new RectangleF(0, baseY + 20f, W, 22f));

            // 收下祝福按钮（整屏点击也可关闭）
            var btn = new Rectangle((int)(cx - 68f), (int)(baseY + 66f), 136, 40);
            float ht = Hover(btn) ? HoverA(btn) : 0f;
            ht = (float)Math.Round(ht * 10f) / 10f;
            Color btnC = Pen2.Lerp(Color.FromArgb(255, 206, 104), Color.FromArgb(255, 230, 148), ht);
            Pen2.DrawGlow(g, Color.FromArgb(255, 208, 108), cx, btn.Y + 20f, 100f, 0.16f * a);
            Pen2.FillRound(g, btn, 20f, Color.FromArgb(op, btnC.R, btnC.G, btnC.B));
            Pen2.TextC(g, "收下祝福", Pen2.Ui(12.5f, FontStyle.Bold), Color.FromArgb(op, 28, 20, 8), btn);
            Pen2.TextC(g, "点击任意处关闭", Pen2.Ui(9.5f),
                Color.FromArgb(NyQ((int)(112 * a)), 186, 196, 220),
                new RectangleF(0, baseY + 114f, W, 18f));

            // 一出现就接管整屏点击：既避免点击穿透到下面的播放器控件，也保持“点任意处关闭”
            AddHit(new Rectangle(0, 0, W, H), delegate { DismissNewYearOverlay(); }, "收下新年祝福");
        }

        private void DrawNewYearFireworks(Graphics g, float t, float alpha, int W, int H)
        {
            if (_nyBursts == null || _nySparks == null || _nySparkBrushes == null) return;
            const float period = 3.0f;
            float reach = Math.Min(1.25f, Math.Max(0.55f, Math.Min(W, H) / 760f));
            for (int bi = 0; bi < _nyBursts.Length; bi++)
            {
                NyBurst b = _nyBursts[bi];
                float age = t - b.Delay;
                age = age % period;
                if (age < 0f) age += period;
                if (age > 2.0f) continue;

                float cx = W * b.X;
                float cy = H * b.Y;
                float br = b.Radius * reach;
                float flash = age < 0.22f ? (1f - age / 0.22f) : 0f;
                if (flash > 0.02f)
                    Pen2.DrawGlow(g, NyPalette[b.Color], cx, cy, 70f * reach, 0.26f * flash * alpha);

                for (int si = 0; si < _nySparks.Length; si++)
                {
                    NySpark s = _nySparks[si];
                    if (s.Burst != bi) continue;
                    float sa = age - s.Delay;
                    if (sa <= 0f || sa >= s.Life) continue;
                    float p = sa / s.Life;
                    float ease = 1f - (1f - p) * (1f - p);
                    float rr = s.Speed * ease * br;
                    float ca = (float)Math.Cos(s.Angle);
                    float sn = (float)Math.Sin(s.Angle);
                    float sx = cx + ca * rr;
                    float sy = cy + sn * rr + 44f * sa * sa * reach;
                    float fa = (float)Math.Pow(1f - p, 0.95) * (0.74f + 0.26f * flash);
                    int aa = NyQ((int)(255f * fa * alpha));
                    if (aa < 8) continue;

                    Color c = NyPalette[s.Color];
                    float sz = s.Size * (0.64f + 0.36f * (1f - p));
                    // 头 + 拖尾两个点：比 GDI+ 画线便宜，暗底上已有流星感
                    _nySparkBrushes[s.Color].Color = Color.FromArgb(aa, c.R, c.G, c.B);
                    g.FillEllipse(_nySparkBrushes[s.Color], sx - sz / 2f, sy - sz / 2f, sz, sz);

                    float sp = sa - 0.085f;
                    if (sp > 0f)
                    {
                        float pp = sp / s.Life;
                        float ee = 1f - (1f - pp) * (1f - pp);
                        float tr = s.Speed * ee * br * 0.96f;
                        float tx = cx + ca * tr;
                        float ty = cy + sn * tr + 44f * sp * sp * reach;
                        _nySparkBrushes[s.Color].Color = Color.FromArgb(Math.Max(0, aa / 2), c.R, c.G, c.B);
                        g.FillEllipse(_nySparkBrushes[s.Color], tx - 1.6f, ty - 1.6f, 3.2f, 3.2f);
                    }
                }
            }
        }

        // ---- 元旦当天：左下角不抢眼的小徽章，点开可重看烟花 ----
        private void PaintNewYearChip(Graphics g)
        {
            float a = Ease.OutCubic(Ease.Clamp01(_nyAnim));
            if (a <= 0.01f) return;
            int op = NyOp(a);
            if (op < 4) return;

            int w = 156, h = 30;
            int x = Pad;
            int y = _fullScreen ? VH - 50 : VH - Theme.PlayerH - Theme.PlayerBottomGap - 40;
            y += (int)((1f - a) * 10f);
            var r = new Rectangle(x, y, w, h);
            bool hov = Hover(r);
            float ht = hov ? HoverA(r) : 0f;
            ht = (float)Math.Round(ht * 10f) / 10f;

            Pen2.FillRound(g, new RectangleF(r.X, r.Y + 2f, r.Width, r.Height), 15f,
                Color.FromArgb(NyQ((int)(60 * a)), 0, 0, 0));
            Pen2.FillRound(g, r, 15f, Color.FromArgb(NyQ((int)(230 * a)), 15, 18, 30));
            Pen2.StrokeRound(g, r, 15f,
                Color.FromArgb(NyQ((int)((105 + 70 * ht) * a)), 255, 208, 104), 1f);
            Pen2.TextC(g, "✦", Pen2.Icon(11f), Color.FromArgb(op, 255, 214, 126),
                new RectangleF(x + 8f, y, 20f, h));
            Pen2.TextL(g, "2027 · 元旦快乐", Pen2.Ui(10.5f, FontStyle.Bold),
                Color.FromArgb(op, 241, 236, 224), new RectangleF(x + 26f, y, w - 30f, h));
            AddHit(r, delegate { OpenNewYearGreeting(); }, "查看新年祝福");
        }
    }
}
