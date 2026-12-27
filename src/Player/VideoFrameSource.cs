// 视频背景帧源：给 VizEngine.CustomBgImage() 供帧，输出 targetW x (targetW*9/16) 的 Bitmap。
//
// 后端选择（按顺序尝试，前一档不通自动降级）：
//   1) FfmpegVideoDecoder —— 外部 ffmpeg.exe 子进程流式解码。全格式（H.264/HEVC/...），
//      实测首帧 ~200ms、之后 130~200fps，最稳。
//   2) MfVideoDecoder —— 纯 Media Foundation 手动驱动解码 MFT。零外部依赖，但只能解
//      H.264（这台机器没注册 HEVC 解码 MFT）。没有 ffmpeg 的机器靠它兜底。
//   3) 都失败 —— Open 返回 false，调用方回退"跟随歌曲封面"。
//
// 首帧延迟策略（lead 要求）：Open 不阻塞等首帧，进程/解码器一启动就返回 true；
//   这期间 Frame 是 null，VizEngine 的 PaintCoverBackdrop 会先画封面模糊底图，
//   等 Tick 里第一帧到了再无缝换成视频，用户不会看到黑屏等待。
//
// 为什么 Tick 里要限帧：EnsureGlow() 用引用相等判断底图是否变化（VizEngine.cs:741），
//   每帧都换新 Bitmap 会触发整屏模糊重建（~20-40ms）。背景是模糊底图，12fps 完全够看，
//   所以这里把帧率压到 ~12fps，兼顾"能动"和"不抢 UI 线程"。
//
// 项目没开 /unsafe，像素搬运一律走 Marshal.Copy。
using System;
using System.Drawing;
using System.Threading;
using MVPlayerNative.Core;

namespace MVPlayerNative.Player
{
    internal sealed class VideoFrameSource : IDisposable
    {
        // 同一路径失败后的冷却时间（60s），避免调用方每帧重试时反复拉起 ffmpeg 进程/刷日志
        private static string s_failPath;
        private static long s_failAt;

        private const int FirstFrameTimeoutMs = 8000;

        private FfmpegVideoDecoder _ff;
        private MfVideoDecoder _mf;
        private Bitmap _frame;
        private int _dstW;
        private int _dstH;
        private long _lastPubMs;
        private long _costSumTick;
        private int _costN;
        private int _tickCalls;
        private long _openedAt;
        private int _minIntervalMs;
        private string _lastErr;

        public Bitmap Frame { get { return _frame; } }
        public string Path { get; private set; }
        public string LastError { get { return _lastErr; } }

        public bool Open(string path, int targetW)
        {
            Close();
            Path = null;
            if (string.IsNullOrEmpty(path)) { _lastErr = "空路径"; return false; }

            // 冷却：刚失败过的同一个文件直接拒，别反复起进程
            long now0 = Environment.TickCount;
            if (s_failPath == path && unchecked(now0 - s_failAt) < 60000) { _lastErr = "冷却中"; return false; }

            int w = targetW; if (w < 64) w = 320;
            int h = (w * 9 / 16); if (h < 36) h = 180;
            _dstW = w; _dstH = h;
            _minIntervalMs = 60;   // ~16.7fps；背景还要过模糊+暗色遮罩，不需要满帧
            _lastPubMs = 0;
            _openedAt = now0;

            string err1 = null, err2 = null;

            // 1) ffmpeg：进程起来就算成功，首帧随后异步到达
            try
            {
                var ff = new FfmpegVideoDecoder();
                if (ff.Open(path, w, h))
                {
                    _ff = ff;
                    Path = path;
                    _lastErr = null;
                    Log.Info("[vidbg] ffmpeg 已启动 " + w + "x" + h + " " + path);
                    return true;
                }
                err1 = ff.LastError;
                ff.Dispose();
            }
            catch (Exception ex) { err1 = ex.Message; }

            // 2) Media Foundation：同步解一帧验证，能出帧才算成功
            try
            {
                var mf = new MfVideoDecoder();
                if (mf.Open(path, w, h))
                {
                    Bitmap b = null;
                    try { b = mf.Tick(); } catch { }
                    if (b != null)
                    {
                        _mf = mf;
                        Path = path;
                        _lastErr = null;
                        _frame = b;
                        _lastPubMs = Environment.TickCount;
                        Log.Info("[vidbg] MF 解码就绪 " + w + "x" + h + " " + path);
                        return true;
                    }
                    err2 = "MF 首帧失败";
                    mf.Dispose();
                }
                else { err2 = mf.LastError; mf.Dispose(); }
            }
            catch (Exception ex) { err2 = ex.Message; }

            _lastErr = "ffmpeg:" + (err1 == null ? "-" : err1) + " | mf:" + (err2 == null ? "-" : err2);
            Log.Warn("[vidbg] 打不开，回退封面色：" + _lastErr + " @ " + path);
            s_failPath = path;
            s_failAt = Environment.TickCount;
            Close();
            return false;
        }

        /// <summary>按 ~16fps 取新帧；调用方每帧都可以放心调，内部自己限速。</summary>
        public void Tick()
        {
            if (_ff == null && _mf == null) return;

            // ffmpeg 起来了却一直没帧：超时后关掉进程，回退封面
            if (_ff != null && _frame == null && unchecked(Environment.TickCount - _openedAt) > FirstFrameTimeoutMs)
            {
                _lastErr = "ffmpeg " + (FirstFrameTimeoutMs / 1000) + "s 内无首帧";
                Log.Warn("[vidbg] " + _lastErr + "，回退封面色");
                try { _ff.Dispose(); } catch { }
                _ff = null;
                s_failPath = Path;
                s_failAt = Environment.TickCount;
                return;
            }

            _tickCalls++;
            long now = Environment.TickCount;
            if (unchecked(now - _lastPubMs) < _minIntervalMs) return;

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Bitmap nb = null;
            try
            {
                if (_ff != null) nb = _ff.Tick();
                if (nb == null && _mf != null) nb = _mf.Tick();
            }
            catch (Exception ex) { _lastErr = ex.Message; }
            if (nb == null) return;

            bool first = (_frame == null);
            _lastPubMs = now;
            Bitmap old = _frame;
            _frame = nb;
            // 旧帧交给 GC 前先释放 GDI 资源；VizEngine 只拿它做过引用比较，不会再用
            if (old != null) { try { old.Dispose(); } catch { } }
            if (first) Log.Info("[vidbg] 首帧已显示");

            // 采样统计：每 120 帧打一条，用于现场判断"取帧+转Bitmap"是否真的够快
            _costSumTick += (System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            _costN++;
            if (_costN >= 120)
            {
                double msPerFrame = _costSumTick * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _costN;
                Log.Info("[vidbg] 平均单帧 " + msPerFrame.ToString("0.00") + "ms（取帧+转Bitmap），"
                    + "期间 Tick 被调用 " + _tickCalls + " 次 / 发布 120 帧");
                _costSumTick = 0;
                _costN = 0;
                _tickCalls = 0;
            }
        }

        public void Close()
        {
            try { if (_ff != null) { _ff.Dispose(); _ff = null; } } catch { }
            try { if (_mf != null) { _mf.Dispose(); _mf = null; } } catch { }
            try { if (_frame != null) { _frame.Dispose(); _frame = null; } } catch { }
            Path = null;
        }

        public void Dispose()
        {
            Close();
        }
    }
}
