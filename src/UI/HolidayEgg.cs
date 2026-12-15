// HolidayEgg.cs - 圣诞彩蛋核心：仅 2026-12-25 当天自动激活，或关于页连点强制预览。
// 纯逻辑 + 飘雪透明层 + 限定图标；主窗挂载/祝福与帽子绘制在 MainForm.Holiday.cs。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    internal static class HolidayEgg
    {
        public const int Year = 2026;
        public const int Month = 12;
        public const int Day = 25;

        public static bool IsChristmasToday()
        {
            DateTime t = DateTime.Today;
            return t.Year == Year && t.Month == Month && t.Day == Day;
        }

        /// <summary>
        /// 激活条件：圣诞当天自动出现，或关于页连点版本号 5 次强制预览。
        /// 设置里的彩蛋开关已隐藏；HolidayEggEnabled 仅为兼容旧配置保留，不再作为门槛，
        /// 否则旧版本手动关闭过的用户连点预览也会被挡住。
        /// </summary>
        public static bool ShouldActivate(Settings s)
        {
            if (s == null) return false;
            return IsChristmasToday() || s.HolidayPreview;
        }

        // ---------------- 限定图标：红底白 M + 小圣诞帽 ----------------
        private static Icon _icon;

        public static Icon GetIcon()
        {
            if (_icon != null) return _icon;
            try
            {
                using (Bitmap bmp = new Bitmap(32, 32))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    GraphicsPath path = RoundedRect(new Rectangle(0, 0, 32, 32), 7);
                    using (var red = new LinearGradientBrush(new Rectangle(0, 0, 32, 32),
                        Color.FromArgb(226, 74, 66), Color.FromArgb(150, 24, 32), 90f))
                        g.FillPath(red, path);
                    using (var goldEdge = new Pen(Color.FromArgb(210, 244, 210, 138), 1.1f))
                        g.DrawPath(goldEdge, path);
                    path.Dispose();

                    // 白色 M（矢量折线，避免字体差异）
                    using (Pen pen = new Pen(Color.White, 3.2f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLines(pen, new PointF[]
                        {
                            new PointF(7.5f, 23.5f),
                            new PointF(7.5f, 12f),
                            new PointF(16f, 18.5f),
                            new PointF(24.5f, 12f),
                            new PointF(24.5f, 23.5f)
                        });
                    }

                    DrawMiniHat(g, 19.5f, 2.5f, 10.5f);

                    IntPtr hicon = bmp.GetHicon();
                    _icon = Icon.FromHandle(hicon);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[holiday] 生成限定图标失败：" + ex.Message);
                _icon = null;
            }
            return _icon;
        }

        private static void DrawMiniHat(Graphics g, float x, float y, float s)
        {
            using (SolidBrush red = new SolidBrush(Color.FromArgb(224, 70, 60)))
            {
                PointF[] body = new PointF[]
                {
                    new PointF(x + s * 0.10f, y + s * 0.74f),
                    new PointF(x + s * 0.92f, y + s * 0.74f),
                    new PointF(x + s * 0.64f, y + s * 0.06f)
                };
                g.FillPolygon(red, body);
            }
            using (SolidBrush white = new SolidBrush(Color.White))
                g.FillEllipse(white, x, y + s * 0.60f, s, s * 0.30f);
            using (SolidBrush gold = new SolidBrush(Color.FromArgb(244, 210, 138)))
                g.FillEllipse(gold, x + s * 0.52f, y - s * 0.04f, s * 0.30f, s * 0.30f);
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------------- 飘雪透明层（鼠标穿透、不抢焦点、不进任务栏） ----------------
        public sealed class SnowForm : Form
        {
            private const int GwlExStyle = -20;
            private const int WsExLayered = 0x00080000;
            private const int WsExTransparent = 0x00000020;
            private const int WsExNoActivate = 0x08000000;
            private const int WsExToolWindow = 0x00000080;

            [DllImport("user32.dll")]
            private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
            [DllImport("user32.dll")]
            private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

            private const int BucketW = 4;           // 雪堆分桶宽度（px）
            private const float MaxPileH = 14f;      // 雪堆相对栏顶的最大高度（避免盖住悬浮进度条）
            private const int MaxPileFlakes = 320;
            private const int PileLifeMin = 70;      // 积雪最短寿命（帧，33ms/帧）
            private const int PileLifeRand = 130;    // 寿命随机增量：约 2.3~6.6 秒，独立随机避免整堆同时融化
            private const double SettleChance = 0.35; // 落地后真正堆积的比例；其余直接循环，保证空中一直有雪
            private const float BlowRadius = 50f;     // 鼠标吹开半径
            private const float BlowSpeed = 3.6f;    // 触发吹开的每帧位移阈值

            private readonly List<Flake> _flakes = new List<Flake>();
            private readonly Timer _timer;
            private readonly Random _rnd = new Random();
            private SolidBrush _white;
            private SolidBrush _gold;
            private SolidBrush _pink;

            // 底部控制栏顶沿（SnowForm 客户坐标）；_hasGround=false 时雪不堆积
            private bool _hasGround;
            private float _groundLeft;
            private float _groundRight;
            private float _groundTop;
            private float[] _pile;
            private int _bucketCount;
            private bool _firstBounds = true;

            // 鼠标拂过速度（换算成每 33ms 帧位移，做了平滑）
            private Point _lastMouse;
            private bool _hasMouse;
            private float _mouseVx;
            private float _mouseVy;
            private int _lastMouseTick;

            public SnowForm()
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                BackColor = Color.Magenta;
                TransparencyKey = Color.Magenta;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                    | ControlStyles.OptimizedDoubleBuffer, true);

                _white = new SolidBrush(Color.White);
                _gold = new SolidBrush(Color.FromArgb(247, 220, 158));
                _pink = new SolidBrush(Color.FromArgb(255, 190, 190));

                for (int i = 0; i < 280; i++)
                {
                    int tint = _rnd.Next(10); // 约 20% 金/粉点缀，其余纯白
                    _flakes.Add(new Flake
                    {
                        X = _rnd.Next(0, 1200),
                        Y = _rnd.Next(0, 800),
                        R = 1.6f + (float)_rnd.NextDouble() * 2.4f,
                        Vy = 1.5f + (float)_rnd.NextDouble() * 2.0f,
                        Drift = 0.25f + (float)_rnd.NextDouble() * 0.6f,
                        Phase = (float)_rnd.NextDouble() * 6.28f,
                        Brush = tint <= 7 ? 0 : (tint == 8 ? 1 : 2)
                    });
                }

                _timer = new Timer();
                _timer.Interval = 33;
                _timer.Tick += delegate { Step(); };
                _timer.Start();
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                try
                {
                    int ex = GetWindowLong(Handle, GwlExStyle);
                    SetWindowLong(Handle, GwlExStyle,
                        ex | WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow);
                }
                catch { }
            }

            protected override void OnVisibleChanged(EventArgs e)
            {
                base.OnVisibleChanged(e);
                if (_timer != null) _timer.Enabled = Visible;
            }

            public void SyncBounds(Rectangle bounds)
            {
                if (bounds.Width <= 0 || bounds.Height <= 0) return;
                Bounds = bounds;
                for (int i = 0; i < _flakes.Count; i++)
                {
                    Flake f = _flakes[i];
                    if (_firstBounds || f.X > bounds.Width) f.X = _rnd.Next(0, bounds.Width);
                    if (_firstBounds || f.Y > bounds.Height) f.Y = _rnd.Next(0, bounds.Height);
                    if (f.X < 0) f.X = 0;
                }
                _firstBounds = false;
                RebuildPile();
            }

            /// <summary>主窗把底部播放胶囊的屏幕矩形传进来；null=当前无播放栏（如全屏），雪不堆积。</summary>
            public void SetGround(Rectangle? screenBar)
            {
                if (!screenBar.HasValue)
                {
                    _hasGround = false;
                    _pile = null;
                    _bucketCount = 0;
                    return;
                }

                Rectangle b = screenBar.Value;
                Point tl = PointToClient(new Point(b.Left, b.Top));
                Point br = PointToClient(new Point(b.Right, b.Bottom));

                // 避开胶囊左右半圆角（半径 46），雪只堆在平直顶沿
                float inset = Theme.CapsuleRadius;
                float left = tl.X + inset;
                float right = br.X - inset;
                float top = tl.Y;

                if (right <= left)
                {
                    _hasGround = false;
                    _pile = null;
                    _bucketCount = 0;
                    return;
                }

                // 拖动窗口时客户坐标不变，跳过重建，避免雪堆被反复清空
                if (_hasGround && _pile != null
                    && Math.Abs(_groundLeft - left) < 0.5f
                    && Math.Abs(_groundRight - right) < 0.5f
                    && Math.Abs(_groundTop - top) < 0.5f)
                {
                    return;
                }

                _groundLeft = left;
                _groundRight = right;
                _groundTop = top;
                _hasGround = true;
                RebuildPile();
            }

            private void RebuildPile()
            {
                if (!_hasGround) return;
                _bucketCount = (int)((_groundRight - _groundLeft) / BucketW) + 2;
                _pile = new float[_bucketCount];
                for (int i = 0; i < _bucketCount; i++) _pile[i] = _groundTop;

                // 地面变化（窗口缩放 / 全屏切换）后，已堆积的雪重新落下
                for (int i = 0; i < _flakes.Count; i++)
                {
                    Flake f = _flakes[i];
                    if (f.State == 1)
                    {
                        f.State = 0;
                        f.Bucket = -1;
                        f.Vx = 0;
                        f.Vy = 0;
                        f.Life = 0;
                        f.Y = -_rnd.Next(0, 60);
                        f.X = _rnd.Next(0, Math.Max(1, Width));
                    }
                }
            }

            private int BucketAt(float x)
            {
                int b = (int)((x - _groundLeft) / BucketW);
                if (b < 0) b = 0;
                if (b >= _bucketCount) b = _bucketCount - 1;
                return b;
            }

            private void ResetFlake(Flake f, int w)
            {
                f.State = 0;
                f.Bucket = -1;
                f.Vx = 0;
                f.Vy = 0;
                f.Life = 0;
                f.Y = -4;
                f.X = _rnd.Next(0, Math.Max(1, w));
            }

            private void Step()
            {
                int w = Width;
                int h = Height;
                UpdateMouse();

                int settled = 0;
                for (int i = 0; i < _flakes.Count; i++)
                    if (_flakes[i].State == 1) settled++;

                for (int i = 0; i < _flakes.Count; i++)
                {
                    Flake f = _flakes[i];

                    if (f.State == 2)
                    {
                        // 被鼠标吹起：抛物线飘散，落回雪面则重新堆积，飞出/超时则重置
                        f.Vy += 0.12f;
                        f.Vx *= 0.985f;
                        f.X += f.Vx;
                        f.Y += f.Vy;
                        f.Life++;

                        bool landed = false;
                        if (_hasGround && f.Vy > 0
                            && f.X >= _groundLeft && f.X <= _groundRight)
                        {
                            int b = BucketAt(f.X);
                            if (f.Y >= _pile[b] - f.R * 0.35f)
                            {
                                if (TrySettle(f, b, ref settled)) landed = true;
                                else ResetFlake(f, w);
                            }
                        }

                        if (!landed && (f.Life > 140 || f.Y > h + 20
                            || f.X < -20 || f.X > w + 20))
                        {
                            ResetFlake(f, w);
                        }
                        continue;
                    }

                    if (f.State == 1)
                    {
                        // 每片雪独立寿命，到期融化回顶部重新飘落；避免整桶同时融化、
                        // 或所有雪花很快静止成一小堆后空中长时间无雪。
                        f.Life++;
                        if (f.Life >= f.LifeMax)
                        {
                            settled--;
                            if (_hasGround && f.Bucket >= 0 && f.Bucket < _bucketCount)
                                _pile[f.Bucket] = Math.Min(_groundTop, _pile[f.Bucket] + f.R * 0.9f);
                            ResetFlake(f, w);
                        }
                        continue;
                    }

                    // 下落
                    f.Phase += 0.03f;
                    f.Y += f.Vy;
                    f.X += (float)Math.Sin(f.Phase) * f.Drift;

                    if (_hasGround && f.X >= _groundLeft && f.X <= _groundRight)
                    {
                        int b = BucketAt(f.X);
                        float surface = _pile[b];
                        if (f.Y >= surface - f.R * 0.35f)
                        {
                            // 雪堆已满、或本次不堆积（落到栏后/直接穿过），都回到顶部循环，
                            // 保证空中始终有持续飘落的雪，而不是很快全部堆住。
                            if (surface <= _groundTop - MaxPileH
                                || settled >= MaxPileFlakes
                                || _rnd.NextDouble() > SettleChance)
                            {
                                ResetFlake(f, w);
                            }
                            else if (TrySettle(f, b, ref settled))
                            {
                                continue;
                            }
                        }
                    }

                    if (f.Y > h + 4) ResetFlake(f, w);
                    if (f.X < -4) f.X = w + 3;
                    else if (f.X > w + 4) f.X = -3;
                }

                BlowNearby();
                Invalidate();
            }

            private bool TrySettle(Flake f, int b, ref int settled)
            {
                if (!_hasGround || _pile == null || b < 0 || b >= _bucketCount) return false;
                float surface = _pile[b];
                if (surface <= _groundTop - MaxPileH || settled >= MaxPileFlakes) return false;

                f.Y = surface - f.R * 0.35f;
                f.State = 1;
                f.Bucket = b;
                f.Vx = 0;
                f.Vy = 0;
                f.Life = 0;
                f.LifeMax = PileLifeMin + _rnd.Next(PileLifeRand);
                _pile[b] = surface - f.R * 0.6f;
                settled++;
                return true;
            }

            private void UpdateMouse()
            {
                Point p = PointToClient(Cursor.Position);
                int now = Environment.TickCount;

                if (!_hasMouse)
                {
                    _lastMouse = p;
                    _lastMouseTick = now;
                    _hasMouse = true;
                    _mouseVx = 0;
                    _mouseVy = 0;
                    return;
                }

                int dt = now - _lastMouseTick;
                if (dt <= 0) dt = 33;
                float instX = (p.X - _lastMouse.X) * 33f / dt;
                float instY = (p.Y - _lastMouse.Y) * 33f / dt;
                _mouseVx = _mouseVx * 0.5f + instX * 0.5f;
                _mouseVy = _mouseVy * 0.5f + instY * 0.5f;
                _lastMouse = p;
                _lastMouseTick = now;
            }

            // 鼠标快速拂过底部雪面时，把附近堆积的雪卷起
            private void BlowNearby()
            {
                if (!_hasGround || _pile == null) return;

                float speed = (float)Math.Sqrt(_mouseVx * _mouseVx + _mouseVy * _mouseVy);
                if (speed < BlowSpeed) return;

                // 只在控制栏顶沿附近生效
                if (_lastMouse.Y < _groundTop - 56 || _lastMouse.Y > _groundTop + 60) return;
                if (_lastMouse.X < _groundLeft - 30 || _lastMouse.X > _groundRight + 30) return;

                for (int i = 0; i < _flakes.Count; i++)
                {
                    Flake f = _flakes[i];
                    if (f.State != 1) continue;

                    float dx = f.X - _lastMouse.X;
                    float dy = f.Y - _lastMouse.Y;
                    if (dx * dx + dy * dy > BlowRadius * BlowRadius) continue;

                    f.State = 2;
                    f.Life = 0;
                    f.Vx = _mouseVx * 0.4f + (float)(_rnd.NextDouble() - 0.5) * 1.8f;
                    f.Vy = -1.8f - (float)_rnd.NextDouble() * 2.0f
                           - Math.Min(2.4f, speed * 0.07f);

                    if (f.Bucket >= 0 && f.Bucket < _bucketCount)
                        _pile[f.Bucket] = Math.Min(_groundTop, _pile[f.Bucket] + f.R * 0.6f);
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Color.Magenta);
                g.SmoothingMode = SmoothingMode.None;

                // 不再绘制连续贴顶白边（用户反馈像一条生硬白线）；雪堆由真实落雪错落形成。

                for (int i = 0; i < _flakes.Count; i++)
                {
                    Flake f = _flakes[i];
                    float r = f.R;
                    if (f.State == 2)
                        r *= Math.Max(0.25f, 1f - f.Life / 140f); // 吹飞时逐渐缩小消散
                    SolidBrush b = f.Brush == 0 ? _white : (f.Brush == 1 ? _gold : _pink);
                    g.FillEllipse(b, f.X - r / 2f, f.Y - r / 2f, r, r);
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    if (_timer != null) _timer.Dispose();
                    if (_white != null) _white.Dispose();
                    if (_gold != null) _gold.Dispose();
                    if (_pink != null) _pink.Dispose();
                }
                base.Dispose(disposing);
            }

            private sealed class Flake
            {
                public float X;
                public float Y;
                public float R;
                public float Vy;
                public float Drift;
                public float Phase;
                public int Brush;
                public int State;       // 0=下落 1=堆积 2=被吹起
                public float Vx;
                public int Bucket = -1;
                public int Life;
                public int LifeMax;     // 本次堆积的独立寿命（帧）
            }
        }
    }
}
