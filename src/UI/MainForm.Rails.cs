using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace MVPlayerNative.UI
{
    /// <summary>
    /// 播放页两侧的滑出栏：左「歌单架」、右「播放队列」。
    /// 手感对齐 Electron 版 public/js/app.js：
    ///   layoutRail()       —— 5.4 立体排布（translateY(d*76) / translateZ(-|d|*44) / rotateX(-d*12deg) / scale(0.88)）
    ///   bindRailHover()    —— 5.5 贴屏幕左右极窄边缘、纵向贴近架子时呼出
    ///   setRailHover()     —— 5.6 收起时焦点回位到「当前歌单 / 当前歌曲」
    ///   bindRailGestures() —— 5.8 双击锁定常显（写 Settings）、长按 620ms 打开全量列表
    /// </summary>
    internal sealed partial class MainForm
    {
        public float RailT;                     // 0..1 渐显（两条 rail 的最大值，保留给外部读）
        public Rectangle RailLeftRect, RailRightRect;
        public int ShelfSel, QueueSel;

        private const int RailW = 198;
        private const int RailH = 372;
        private const int RailCardH = 66;
        private const int RailMargin = 14;

        // ---- 5.4 立体排布参数（照 app.js:2023 layoutRail）----
        private const float RailStepY = 76f;        // 相邻卡片中心距：translateY(d*76px)
        private const float RailZStep = 44f;        // 纵深：translateZ(-|d|*44px)
        private const float RailPersp = 760f;       // 舞台透视：perspective: 760px
        private const float RailSideScale = 0.88f;  // 非当前卡：scale(0.88)
        private const float RailRotXDeg = 12f;      // 每层绕 X 轴：rotateX(-d*12deg)
        private const float RailFadePer = 0.15f;    // 透明度：1 - |d|*0.15
        private const float RailFadeMin = 0.34f;    // 下限：max(0.34, ...)
        private const int RailMaxDist = 6;          // 最多同时可见 6 层

        // ---- 5.5 贴边 hover：宽度按相邻封面左缘动态收缩，纵向只比架子多一点 ----
        private const int RailEdgeMaxWidth = 72;    // 即使封面离屏幕边较远，也不把整条空白都变成热区
        private const int RailCoverSafetyGap = 4;   // 热区与封面点击区之间保留的安全间距
        private const int RailHoverPadX = 26;       // 展开后保持/点击区横向余量
        private const int RailHoverPadY = 12;        // 收起态和展开态纵向只比架子多 12px
        private const double RailHoverDwell = 0.5;   // 收起态悬停 0.5s 后弹出
        private const int RailBarTopGap = 30;       // 边缘热区在悬浮胶囊(含进度条/时间)上方再留的间距

        // ---- 5.8 长按 / 双击（照 app.js:2225 bindRailGestures）----
        private const double RailLongPress = 0.62;  // 按住 620ms 打开全量列表（仅锁定时，app.js:2239）
        private const double RailClickDelay = 0.22; // 单击延后一个小窗口，让双击能抢在"打开"之前

        // 每侧独立的渐显 / 焦点动画
        private float _railTL, _railTR;
        private float _railFocusL, _railFocusR;
        private bool _railHoverL, _railHoverR;
        private bool _railHoverLPrev, _railHoverRPrev;
        private double _railDwellL = -1;            // 进入边缘带的时间戳；-1=当前不在待触发区
        private double _railDwellR = -1;

        // 按下后的单击（up 后延后执行，双击时取消）/ 长按状态
        private bool _railDownActive;
        private bool _railPending;
        private bool _railLongDone;
        private double _railDownAt;
        private int _railDownSide = -1;

        // 延后执行的单击
        private bool _railClickPending;
        private double _railClickAt;
        private int _railClickSide = -1;

        // 双击判定
        private double _railLastDownAt = -1000;
        private int _railLastDownSide = -1;
        private int _railLastDownX, _railLastDownY;

        private int _railQueueCountSeen = -1;

        private bool RailLockedL
        {
            get { return St != null && St.RailLeftLocked; }
            set { if (St != null) St.RailLeftLocked = value; }
        }

        private bool RailLockedR
        {
            get { return St != null && St.RailRightLocked; }
            set { if (St != null) St.RailRightLocked = value; }
        }

        // ================= 每帧入口 =================

        /// <summary>由 PaintStage 每帧调用（仅 View==Now 时显示）。</summary>
        private void PaintRails(Graphics g, Rectangle stage)
        {
            if (View != ViewMode.Now)
            {
                RailT = 0;
                RailLeftRect = RailRightRect = Rectangle.Empty;
                _railTL = _railTR = 0;
                _railHoverL = _railHoverR = false;
                _railHoverLPrev = _railHoverRPrev = false;
                _railDwellL = _railDwellR = -1;
                RailDropGesture();
                return;
            }

            // +2：让 rail 顶边离开标题栏"双击最大化"的 58px 判定线（OnMouseDoubleClick 只认 e.Y < 58）
            int railY = stage.Y + 2 + Math.Max(0, (stage.Height - RailH) / 2);
            RailLeftRect = new Rectangle(stage.X + RailMargin, railY, RailW, RailH);
            RailRightRect = new Rectangle(stage.Right - RailMargin - RailW, railY, RailW, RailH);

            RailSyncQueue();
            RailUpdateHover(stage);
            RailTickGesture();
            if (View != ViewMode.Now) return;      // 单击里可能打开了歌单（切到 Tracks）

            // 5.5 可见性：锁定或鼠标在命中区，且没有面板打开（app.js:2139 updateRailVisibility）
            bool visL = (RailLockedL || _railHoverL) && Panel == PanelKind.None;
            bool visR = (RailLockedR || _railHoverR) && Panel == PanelKind.None;

            float k = Math.Min(1f, (float)(Delta * 9.0));
            float kf = Math.Min(1f, (float)(Delta * 6.5));

            // 翻卡动画：卡片滑到新的焦点位置（CSS transition 0.42s 的近似）
            if (_railTL < 0.05f) _railFocusL = ShelfSel;
            else _railFocusL += (ShelfSel - _railFocusL) * kf;
            if (_railTR < 0.05f) _railFocusR = QueueSel;
            else _railFocusR += (QueueSel - _railFocusR) * kf;

            // 5.6 收起/呼出都有过渡（不是瞬间出现或消失）
            _railTL += ((visL ? 1f : 0f) - _railTL) * k;
            _railTR += ((visR ? 1f : 0f) - _railTR) * k;
            RailT = Math.Max(_railTL, _railTR);

            if (_railTL < 0.012f && _railTR < 0.012f) return;

            if (_railTL > 0.012f)
                PaintRail(g, RailLeftRect, "歌单架", Shelf.Count, true, _railTL, _railFocusL, RailLockedL);
            if (_railTR > 0.012f)
                PaintRail(g, RailRightRect, "播放队列", Queue.Count, false, _railTR, _railFocusR, RailLockedR);
        }

        /// <summary>5.3 队列长度变化时把焦点对准当前曲；长度没变就保持用户滚到的位置。</summary>
        private void RailSyncQueue()
        {
            if (Queue.Count == _railQueueCountSeen) return;
            _railQueueCountSeen = Queue.Count;
            if (Queue.Count == 0) { QueueSel = 0; return; }
            QueueSel = Math.Max(0, Math.Min(Queue.Count - 1, QueueSel));
            if (QueueIndex >= 0) QueueSel = Math.Min(QueueIndex, Queue.Count - 1);
        }

        // ================= 5.5 贴边 hover + 5.6 收起回位 =================

        private void RailUpdateHover(Rectangle stage)
        {
            bool inStage = MouseIn && stage.Contains(MousePos);

            // 底部悬浮播放胶囊（含其上方的进度条/时间）不参与边缘呼出：
            // 否则鼠标在左下封面/曲名、右下音量/模式等控制区点击时，歌单架会误弹出。
            // 全屏时播放条隐藏、舞台占满整块屏幕，不做底部裁剪。
            int safeBottom = stage.Bottom;
            if (!_fullScreen)
            {
                int barTop = ClientSize.Height - Theme.PlayerH - Theme.PlayerBottomGap;
                safeBottom = Math.Min(safeBottom, barTop - RailBarTopGap);
            }

            // 纵向范围：3D 舞台要避开左右邻封面，只在架子高度附近响应；
            // 其它模式（Muse 可视化）两侧没有封面冲突，整条舞台左右边缘都可以呼出。
            int leftEdgeTop, leftEdgeBottom, rightEdgeTop, rightEdgeBottom;
            if (IsStage3D)
            {
                leftEdgeTop = Math.Max(stage.Top, RailLeftRect.Top - RailHoverPadY);
                leftEdgeBottom = Math.Min(safeBottom, RailLeftRect.Bottom + RailHoverPadY);
                rightEdgeTop = Math.Max(stage.Top, RailRightRect.Top - RailHoverPadY);
                rightEdgeBottom = Math.Min(safeBottom, RailRightRect.Bottom + RailHoverPadY);
            }
            else
            {
                leftEdgeTop = rightEdgeTop = stage.Top;
                leftEdgeBottom = rightEdgeBottom = safeBottom;
            }
            if (leftEdgeBottom < leftEdgeTop) leftEdgeBottom = leftEdgeTop;
            if (rightEdgeBottom < rightEdgeTop) rightEdgeBottom = rightEdgeTop;

            // 收起态只在屏幕最边缘的窄条内响应；宽度按相邻封面的实际点击区收缩，
            // 保证热区右缘不会压到左侧封面，快速划过或点封面也不会误弹出。
            int leftEdgeWidth = RailEdgeWidthForCover(stage, true);
            int rightEdgeWidth = RailEdgeWidthForCover(stage, false);
            bool edgeLHit = inStage
                && MousePos.Y >= leftEdgeTop && MousePos.Y <= leftEdgeBottom
                && MousePos.X <= stage.X + leftEdgeWidth;
            bool edgeRHit = inStage
                && MousePos.Y >= rightEdgeTop && MousePos.Y <= rightEdgeBottom
                && MousePos.X >= stage.Right - rightEdgeWidth;

            // 展开保持区：仅在架子已展开/正在展开时生效，统一外扩一点，
            // 鼠标在卡片附近移动时不会因为稍微移出卡片就立刻收起。
            bool keepL = _railTL >= 0.02f && RailPad(RailLeftRect).Contains(MousePos);
            bool keepR = _railTR >= 0.02f && RailPad(RailRightRect).Contains(MousePos);

            // 收起态首次进入边缘带需悬停 RailHoverDwell 秒才弹出；
            // 已展开后的保持区立即生效，避免展开动画途中鼠标稍动就闪烁收起。
            bool hovL = RailDwelled(edgeLHit, keepL, ref _railDwellL);
            bool hovR = RailDwelled(edgeRHit, keepR, ref _railDwellR);

            // 面板打开时两边都收起（app.js: updateRailVisibility 里的 anyPanelOpen）
            if (Panel != PanelKind.None)
            {
                hovL = false;
                hovR = false;
                _railDwellL = -1;
                _railDwellR = -1;
            }

            // 5.6 鼠标离开的那一刻把焦点拉回去，而不是停在随手滚到的位置
            if (_railHoverLPrev && !hovL) RailRestoreFocus(true);
            if (_railHoverRPrev && !hovR) RailRestoreFocus(false);

            _railHoverLPrev = hovL;
            _railHoverRPrev = hovR;
            _railHoverL = hovL;
            _railHoverR = hovR;
        }

        /// <summary>
        /// 计算收起态边缘热区宽度：3D 舞台下以相邻封面点击区为硬边界，
        /// 再留 4px 安全间距；封面离边太近时宁可把热区收窄到 0，也不与封面重叠。
        /// </summary>
        private int RailEdgeWidthForCover(Rectangle stage, bool left)
        {
            int width = RailEdgeMaxWidth;
            // Muse 等非 3D 舞台模式没有邻封面占位（或 3D 舞台尚未绘制过），
            // 直接给满宽度热区；之前错误地回退成 12px，导致新模式下几乎呼不出两侧架子。
            if (!IsStage3D) return width;
            Rectangle cover = left ? LeftCoverHitRect : RightCoverHitRect;
            if (cover.IsEmpty) return width;

            int available = left
                ? cover.Left - stage.X - RailCoverSafetyGap
                : stage.Right - cover.Right - RailCoverSafetyGap;
            if (available < 0) available = 0;
            return Math.Min(width, available);
        }

        // 边缘带需持续悬停一小段时间才呼出；keep（已展开的保持区）立即保持。
        private bool RailDwelled(bool edgeHit, bool keep, ref double dwell)
        {
            if (keep)
            {
                dwell = -1;
                return true;
            }
            if (!edgeHit)
            {
                dwell = -1;
                return false;
            }
            if (dwell < 0) dwell = Time;
            return Time - dwell >= RailHoverDwell;
        }

        private static Rectangle RailPad(Rectangle box)
        {
            if (box.Width <= 0) return Rectangle.Empty;
            var r = box;
            r.Inflate(RailHoverPadX, RailHoverPadY);
            return r;
        }

        /// <summary>收起时回到「当前歌单 / 当前歌曲」（app.js:2150 setRailHover）。</summary>
        private void RailRestoreFocus(bool left)
        {
            if (left)
            {
                if (Shelf.Count == 0) return;
                // 左侧按当前打开歌单的 id 找；没有当前歌单就保持原位（同 Electron 的 originPlaylistId 为空）
                if (OpenPlaylist == null) return;
                for (int i = 0; i < Shelf.Count; i++)
                {
                    var pl = Shelf[i];
                    if (pl != null && pl.Id == OpenPlaylist.Id && pl.Source == OpenPlaylist.Source)
                    {
                        ShelfSel = i;
                        return;
                    }
                }
                return;
            }

            if (Queue.Count == 0) return;
            if (QueueIndex < 0) return;
            QueueSel = Math.Max(0, Math.Min(Queue.Count - 1, QueueIndex));
        }

        // ================= 5.8 双击锁定 + 长按全量 =================

        private void RailTickGesture()
        {
            // 延后的单击：等过一个小窗口再执行，好让双击（锁定）抢在"打开"之前
            if (_railClickPending && Time - _railClickAt >= RailClickDelay)
            {
                _railClickPending = false;
                if (View == ViewMode.Now && Panel == PanelKind.None) RailRunClick(_railClickSide == 0);
            }

            if (!_railDownActive) return;
            if (Panel != PanelKind.None || View != ViewMode.Now) { RailDropGesture(); return; }

            bool down = RailMouseDown();
            if (down)
            {
                // 按住后拖出架子算取消（同 Electron 的 pointerleave 清 timer）
                Rectangle pad = _railDownSide == 0 ? RailPad(RailLeftRect) : RailPad(RailRightRect);
                if (!pad.Contains(MousePos)) { RailDropGesture(); return; }

                // 长按：620ms 后展开全部条目（右侧→播放队列面板，左侧→歌单列表面板）
                if (!_railLongDone && Time - _railDownAt >= RailLongPress)
                {
                    _railLongDone = true;
                    RailOpenFullList(_railDownSide == 0);
                    RailDropGesture();
                }
                return;
            }

            // 松开：把单击交给上面的延后窗口执行（Electron 的 click 也是 up 时触发）
            _railDownActive = false;
            if (!_railPending) return;
            _railPending = false;

            Rectangle hit = _railDownSide == 0 ? RailPad(RailLeftRect) : RailPad(RailRightRect);
            if (!hit.Contains(MousePos)) return;
            _railClickSide = _railDownSide;
            _railClickAt = Time;
            _railClickPending = true;
        }

        private void RailDropGesture()
        {
            _railDownActive = false;
            _railPending = false;
            _railLongDone = false;
            _railClickPending = false;
            _railLastDownSide = -1;
            _railLastDownAt = -1000;
        }

        private void RailRunClick(bool left)
        {
            if (left)
            {
                if (ShelfSel >= 0 && ShelfSel < Shelf.Count && Shelf[ShelfSel] != null)
                    OpenShelfPlaylist(Shelf[ShelfSel]);
                return;
            }
            if (QueueSel >= 0 && QueueSel < Queue.Count) PlayQueueAt(QueueSel);
        }

        private void RailToggleLock(bool left)
        {
            if (left)
            {
                RailLockedL = !RailLockedL;
                Toast(RailLockedL ? "已锁定歌单架（再双击解锁）" : "已解锁歌单架");
            }
            else
            {
                RailLockedR = !RailLockedR;
                Toast(RailLockedR ? "已锁定播放队列（再双击解锁）" : "已解锁播放队列");
            }
            if (St != null) St.Save();
        }

        private void RailOpenFullList(bool left)
        {
            if (left)
            {
                if (Shelf.Count == 0) { Toast("还没有歌单"); return; }
                ScrollShelf = 0;
                Panel = PanelKind.Shelf;
            }
            else
            {
                if (Queue.Count == 0) { Toast("队列是空的"); return; }
                ScrollQueue = 0;
                Panel = PanelKind.Queue;
            }
        }

        // ================= 交互入口（由 MainForm.cs 调用） =================

        /// <summary>滚轮落在某条 rail 上时返回 true（由 OnMouseWheel 调用）。</summary>
        public bool RailWheel(int x, int y, int dir)
        {
            if (View != ViewMode.Now || Panel != PanelKind.None) return false;

            if (_railTL >= 0.15f && RailLeftRect.Contains(x, y))
            {
                if (Shelf.Count > 0) ShelfSel = Math.Max(0, Math.Min(Shelf.Count - 1, ShelfSel + dir));
                return true;
            }
            if (_railTR >= 0.15f && RailRightRect.Contains(x, y))
            {
                if (Queue.Count > 0) QueueSel = Math.Max(0, Math.Min(Queue.Count - 1, QueueSel + dir));
                return true;
            }
            return false;
        }

        /// <summary>左键落在某条 rail 上时返回 true（由 OnMouseDown 调用）。</summary>
        public bool RailClick(int x, int y)
        {
            if (View != ViewMode.Now || Panel != PanelKind.None) return false;

            int side = -1;
            int idx = -1;
            if (_railTL >= 0.15f && RailLeftRect.Contains(x, y))
            {
                side = 0;
                idx = RailHitIndex(RailLeftRect, Shelf.Count, ShelfSel, x, y);
            }
            else if (_railTR >= 0.15f && RailRightRect.Contains(x, y))
            {
                side = 1;
                idx = RailHitIndex(RailRightRect, Queue.Count, QueueSel, x, y);
            }
            if (side < 0) return false;

            return RailGestureDown(side, idx, x, y);
        }

        private bool RailGestureDown(int side, int idx, int x, int y)
        {
            // 双击：锁定/解锁该侧常显（照 app.js: toggleRailLock）
            bool dbl = _railLastDownSide == side
                       && Time - _railLastDownAt <= SystemInformation.DoubleClickTime / 1000.0
                       && Math.Abs(x - _railLastDownX) <= SystemInformation.DoubleClickSize.Width
                       && Math.Abs(y - _railLastDownY) <= SystemInformation.DoubleClickSize.Height;
            if (dbl)
            {
                RailDropGesture();
                _railLastDownAt = Time;
                _railLastDownSide = side;
                _railLastDownX = x;
                _railLastDownY = y;
                RailToggleLock(side == 0);
                return true;
            }

            _railLastDownAt = Time;
            _railLastDownSide = side;
            _railLastDownX = x;
            _railLastDownY = y;

            // 本次按下：先记长按起点，松开时再决定单击（给双击留窗口）
            _railDownActive = true;
            _railLongDone = false;
            _railDownAt = Time;
            _railDownSide = side;
            _railPending = false;

            if (idx < 0) return true;   // 点在架子空白/空列表上：吃掉点击，长按仍可用

            if (side == 0)
            {
                // 与 Electron 一致：点非当前卡只移焦点，不触发打开
                if (idx != ShelfSel) { ShelfSel = idx; return true; }
            }
            else
            {
                if (idx != QueueSel) { QueueSel = idx; return true; }
            }
            _railPending = true;
            return true;
        }

        /// <summary>把点击的纵向位置换算成卡片索引（按 layoutRail 的立体间距取最近的一张）。</summary>
        private int RailHitIndex(Rectangle box, int count, int sel, int x, int y)
        {
            if (count <= 0) return -1;
            var listR = RailListRect(box);
            if (!listR.Contains(x, y)) return -1;

            sel = Math.Max(0, Math.Min(count - 1, sel));
            float cy = listR.Y + listR.Height / 2f;
            int best = -1;
            float bestDy = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                int d = i - sel;
                if (Math.Abs(d) > RailMaxDist) continue;
                float persp = RailPersp / (RailPersp + Math.Abs(d) * RailZStep);
                float at = cy + d * RailStepY * persp;
                float dy = Math.Abs(y - at);
                if (dy < bestDy) { bestDy = dy; best = i; }
            }
            return best;
        }

        private static bool RailMouseDown()
        {
            return (Control.MouseButtons & MouseButtons.Left) != 0;
        }

        private static Rectangle RailListRect(Rectangle box)
        {
            return new Rectangle(box.X + 10, box.Y + 34, box.Width - 20, box.Height - 66);
        }

        // ================= 绘制 =================

        private void PaintRail(Graphics g, Rectangle box, string title, int count, bool shelf, float t, float focus, bool locked)
        {
            int alpha = (int)Math.Max(0f, Math.Min(255f, 255f * t));
            if (alpha <= 2) return;

            // 收起过渡：translateY(10px) scale(.97) 的近似
            int slide = (int)((1f - t) * 10f);
            var boxS = new Rectangle(box.X, box.Y + slide, box.Width, box.Height);
            float sc = 0.97f + 0.03f * t;

            var stAll = g.Save();
            float bcx = boxS.X + boxS.Width / 2f;
            float bcy = boxS.Y + boxS.Height / 2f;
            g.TranslateTransform(bcx, bcy);
            g.ScaleTransform(sc, sc);
            g.TranslateTransform(-bcx, -bcy);

            // 底板要够实，否则会透出下面的封面和歌名，卡片文字读不清
            Pen2.Shadow(g, boxS, 18f);
            Pen2.FillRound(g, boxS, 18, Color.FromArgb((int)(alpha * 0.96f),
                Theme.BgLift.R, Theme.BgLift.G, Theme.BgLift.B));
            Pen2.StrokeRound(g, boxS, 18, Color.FromArgb((int)(alpha * 0.10f),
                Theme.Text.R, Theme.Text.G, Theme.Text.B), 1f);
            if (locked)
                Pen2.StrokeRound(g, boxS, 18, Color.FromArgb((int)(alpha * 0.55f), Theme.AccentNow), 1.2f);

            string head = locked ? title + " · 已锁定" : title;
            Pen2.TextC(g, head, Pen2.Ui(12.5f),
                locked ? Color.FromArgb(alpha, Theme.AccentNow)
                       : Color.FromArgb((int)(alpha * 0.78f), Theme.TextDim.R, Theme.TextDim.G, Theme.TextDim.B),
                new RectangleF(boxS.X, boxS.Y + 10, boxS.Width, 18));

            var listR = RailListRect(boxS);

            if (count <= 0)
            {
                Pen2.TextC(g, shelf ? "还没有歌单" : "队列是空的", Pen2.Ui(11f),
                    Color.FromArgb((int)(alpha * 0.6f), Theme.TextDim.R, Theme.TextDim.G, Theme.TextDim.B),
                    new RectangleF(listR.X, listR.Y + listR.Height / 2f - 10, listR.Width, 20));
            }
            else
            {
                int sel = Math.Max(0, Math.Min(count - 1, shelf ? ShelfSel : QueueSel));
                float cx = listR.X + listR.Width / 2f;
                float cy = listR.Y + listR.Height / 2f;

                var stClip = g.Save();
                g.SetClip(listR);
                // 从最远一层往中心画，选中项最后画（zIndex = 60-|d|）
                for (int dist = RailMaxDist; dist >= 0; dist--)
                {
                    if (dist == 0)
                    {
                        RailDrawCard(g, listR, cx, cy, sel, sel, focus, shelf, alpha);
                    }
                    else
                    {
                        int a = sel - dist;
                        int b = sel + dist;
                        if (a >= 0) RailDrawCard(g, listR, cx, cy, a, sel, focus, shelf, alpha);
                        if (b < count) RailDrawCard(g, listR, cx, cy, b, sel, focus, shelf, alpha);
                    }
                }
                g.Restore(stClip);
            }

            if (count > 0)
            {
                string hint = "滚轮切换 · 左键" + (shelf ? "打开" : "播放");
                if (locked) hint += " · 长按查看全部";
                Pen2.TextC(g, hint, Pen2.Ui(9.5f),
                    Color.FromArgb((int)(alpha * 0.5f), Theme.TextDim.R, Theme.TextDim.G, Theme.TextDim.B),
                    new RectangleF(boxS.X, boxS.Bottom - 22, boxS.Width, 16));
            }

            g.Restore(stAll);
        }

        /// <summary>5.4 按 |i - focus| 计算立体排布并绘制一张卡。</summary>
        private void RailDrawCard(Graphics g, Rectangle listR, float cx, float cy, int idx, int sel, float focus, bool shelf, int alpha)
        {
            if (idx < 0) return;
            if (shelf) { if (idx >= Shelf.Count) return; }
            else { if (idx >= Queue.Count) return; }

            float d = idx - focus;
            float ad = Math.Abs(d);
            if (ad > RailMaxDist + 0.001f) return;

            // 透视：translateZ(-|d|*44px) 在 perspective:760px 下等价于 760/(760+|d|*44) 的缩放
            float persp = RailPersp / (RailPersp + ad * RailZStep);
            float s = (ad < 0.001f ? 1f : RailSideScale) * persp;
            float cosX = (float)Math.Cos(RailRotXDeg * ad * Math.PI / 180.0);

            // 纵向偏移同样受透视缩短（translateY(d*76px) 在 z 深度上的投影）
            float cardCy = cy + d * RailStepY * persp;
            float op = Math.Max(RailFadeMin, 1f - ad * RailFadePer);
            bool cur = idx == sel;

            var st = g.Save();
            g.TranslateTransform(cx, cardCy);
            g.ScaleTransform(s, Math.Max(0.05f, s * cosX));
            g.TranslateTransform(-cx, -cardCy);

            var card = new Rectangle((int)(cx - listR.Width / 2f), (int)(cardCy - RailCardH / 2f), listR.Width, RailCardH);
            if (shelf) PaintRailPlaylist(g, card, Shelf[idx], cur, op, alpha);
            else PaintRailSong(g, card, Queue[idx], cur, op, alpha);

            g.Restore(st);
        }

        private readonly System.Collections.Generic.HashSet<string> _railCoverKicked =
            new System.Collections.Generic.HashSet<string>();

        // 歌架卡片只在可见时按需拉封面：启动批量加载只覆盖首页/队列前若干，
        // 滚动后出现的队列项、以及左侧歌单 Shelf（不在首页封面批量范围内）都靠这里补。
        private void KickRailSongCover(Song s)
        {
            if (s == null || s.CoverImage != null || string.IsNullOrEmpty(s.PicUrl)) return;
            if (!_railCoverKicked.Add("s:" + s.PicUrl)) return;
            try { LoadOneCover(s); } catch { }
        }

        private void KickRailPlaylistCover(Playlist p)
        {
            if (p == null || p.CoverImage != null || string.IsNullOrEmpty(p.PicUrl)) return;
            if (!_railCoverKicked.Add("p:" + p.PicUrl)) return;
            try { LoadOnePlaylistCover(p); } catch { }
        }

        private void PaintRailSong(Graphics g, Rectangle card, Song s, bool cur, float a, int alpha)
        {
            if (s == null) return;
            KickRailSongCover(s);
            int bgA = (int)(alpha * (cur ? 0.85f : 0.45f) * a);
            Pen2.FillRound(g, card, 12, Color.FromArgb(Math.Max(0, Math.Min(255, bgA)),
                Theme.CardHi.R, Theme.CardHi.G, Theme.CardHi.B));
            if (cur)
            {
                // 选中态叠一层强调色淡底，比单纯描边更有"当前项"的层级
                Pen2.FillRound(g, card, 12, Color.FromArgb((int)(alpha * 0.16f * a),
                    Theme.AccentNow.R, Theme.AccentNow.G, Theme.AccentNow.B));
                Pen2.StrokeRound(g, card, 12, Color.FromArgb((int)(alpha * 0.55f), Theme.AccentNow), 1.2f);
            }

            var cov = new Rectangle(card.X + 8, card.Y + 9, 48, 48);
            if (s.CoverImage != null)
            {
                {
                    var st = g.Save();
                    // 用矩形裁剪：GraphicsPath 裁剪在路径退化/无交集时会抛 ArgumentException，
                    // 而 GDI+ 抛一次整个 Graphics 就废了（表现为界面白屏或错位）。
                    g.SetClip(cov, CombineMode.Intersect);
                    DrawCoverFill(g, s.CoverImage, cov);
                    g.Restore(st);
                }
            }
            else
            {
                Pen2.FillRound(g, cov, 8, Color.FromArgb((int)(alpha * 0.5f * a),
                    Theme.Card.R, Theme.Card.G, Theme.Card.B));
                Pen2.TextC(g, "♫", Pen2.Icon(16f),
                    Color.FromArgb((int)(alpha * 0.6f * a), Theme.TextSoft.R, Theme.TextSoft.G, Theme.TextSoft.B), cov);
            }

            float tx = cov.Right + 10;
            float tw = card.Right - tx - 10;
            if (tw < 12f) return;      // 卡片被压太窄时别画文字，负宽度会让 DrawString 抛参数无效
            float railMul = Math.Max(0f, Math.Min(1f, alpha * a));
            float rFeeW = FeeBadgeWidth(g, s.Fee, 12f);
            float nameTw = tw - (rFeeW > 0f ? rFeeW + 5f : 0f);
            if (nameTw < 24f) nameTw = tw;   // 卡片太窄就不挤角标，歌名占满整行
            var fn = Pen2.Ui(11.5f, cur ? FontStyle.Bold : FontStyle.Regular);
            string railNameDisp = Pen2.Ellipsis(g, s.Name, fn, nameTw);
            Pen2.Text(g, railNameDisp, fn,
                Color.FromArgb((int)(alpha * (cur ? 1f : 0.78f) * a) & 0xFF,
                    Theme.Text.R, Theme.Text.G, Theme.Text.B), tx, card.Y + 14);
            if (rFeeW > 0f && nameTw >= 24f)
            {
                DrawFeeBadge(g, card.Right - 10f - rFeeW, card.Y + 16f, s.Fee, 12f, railMul);
            }
            Pen2.Text(g, Pen2.Ellipsis(g, s.ArtistText, Pen2.Ui(9.5f), tw), Pen2.Ui(9.5f),
                Color.FromArgb((int)(alpha * 0.6f * a),
                    Theme.TextSub.R, Theme.TextSub.G, Theme.TextSub.B), tx, card.Y + 34);
        }

        private void PaintRailPlaylist(Graphics g, Rectangle card, Playlist p, bool cur, float a, int alpha)
        {
            if (p == null) return;
            KickRailPlaylistCover(p);
            int bgA = (int)(alpha * (cur ? 0.85f : 0.45f) * a);
            Pen2.FillRound(g, card, 12, Color.FromArgb(Math.Max(0, Math.Min(255, bgA)),
                Theme.CardHi.R, Theme.CardHi.G, Theme.CardHi.B));
            if (cur)
            {
                // 选中态叠一层强调色淡底，比单纯描边更有"当前项"的层级
                Pen2.FillRound(g, card, 12, Color.FromArgb((int)(alpha * 0.16f * a),
                    Theme.AccentNow.R, Theme.AccentNow.G, Theme.AccentNow.B));
                Pen2.StrokeRound(g, card, 12, Color.FromArgb((int)(alpha * 0.55f), Theme.AccentNow), 1.2f);
            }

            var cov = new Rectangle(card.X + 8, card.Y + 9, 48, 48);
            if (p.CoverImage != null)
            {
                {
                    var st = g.Save();
                    // 用矩形裁剪：GraphicsPath 裁剪在路径退化/无交集时会抛 ArgumentException，
                    // 而 GDI+ 抛一次整个 Graphics 就废了（表现为界面白屏或错位）。
                    g.SetClip(cov, CombineMode.Intersect);
                    DrawCoverFill(g, p.CoverImage, cov);
                    g.Restore(st);
                }
            }
            else
            {
                Pen2.FillRound(g, cov, 8, Color.FromArgb((int)(alpha * 0.5f * a),
                    Theme.Card.R, Theme.Card.G, Theme.Card.B));
                Pen2.TextC(g, "≡", Pen2.Icon(16f),
                    Color.FromArgb((int)(alpha * 0.6f * a), Theme.TextSoft.R, Theme.TextSoft.G, Theme.TextSoft.B), cov);
            }

            float tx = cov.Right + 10;
            float tw = card.Right - tx - 10;
            var fn = Pen2.Ui(11.5f, cur ? FontStyle.Bold : FontStyle.Regular);
            Pen2.Text(g, Pen2.Ellipsis(g, p.Name, fn, tw), fn,
                Color.FromArgb((int)(alpha * (cur ? 1f : 0.78f) * a) & 0xFF,
                    Theme.Text.R, Theme.Text.G, Theme.Text.B), tx, card.Y + 14);
            string sub = Theme.SourceLabel(p.Source) + (p.TrackCount > 0 ? " · " + p.TrackCount + " 首" : "");
            Pen2.Text(g, Pen2.Ellipsis(g, sub, Pen2.Ui(9.5f), tw), Pen2.Ui(9.5f),
                Color.FromArgb((int)(alpha * 0.6f * a),
                    Theme.TextSub.R, Theme.TextSub.G, Theme.TextSub.B), tx, card.Y + 34);
        }
    }
}
