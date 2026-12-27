// 视频背景：用 WPF MediaPlayer 播放，再定时把画面抓到 GDI+ 位图给自绘界面当背景。
//
// 为什么不直接播放：
//   主界面是 WinForms + GDI+ 全自绘，没有可以承载视频的窗口句柄层级
//   （放一个 WPF 控件进去会盖住所有自绘内容，也会破坏整帧缓存）。
// 为什么不自己解视频帧：
//   这台机器的 Media Foundation 在解音频时就已经证明拿不到解码器
//   （见 docs\AUDIO_BACKEND.md），视频是同一套管线，风险一样。
// 所以走 WPF MediaPlayer 播放 + RenderTargetBitmap 抓帧：
//   MediaPlayer 内部用 MF/EVR 正常解码播放，我们只定期把它的画面拷一张出来。
//
// 关键设计：抓帧分辨率故意很小（默认 320×180）。背景本来就要强模糊
// （磨砂玻璃效果），小图放大反而更快、更糊得自然，也把抓帧成本压到 1~2ms。
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MVPlayerNative.UI
{
    internal sealed class VideoBg : IDisposable
    {
        private System.Windows.Media.MediaPlayer _mp;
        private System.Windows.Media.DrawingVisual _dv;
        private System.Windows.Media.Imaging.RenderTargetBitmap _rtb;
        private System.Windows.Media.VideoDrawing _vd;
        private Bitmap _frame;
        private byte[] _pixels;
        private string _path;
        private int _w, _h;
        private bool _open;
        private long _lastTick;
        private int _dbgTick;

        /// <summary>当前解码出来的画面（可能为 null）。调用方直接 DrawImage 铺满即可。</summary>
        public Bitmap Frame { get { return _frame; } }
        public bool Ok { get { return _open && _frame != null; } }
        public string Path { get { return _path; } }

        /// <summary>打开一个视频文件并开始循环播放（静音）。失败返回 false，调用方退回封面背景。</summary>
        public bool Open(string path, int w, int h)
        {
            Close();
            if (string.IsNullOrEmpty(path) || w < 16 || h < 16) return false;
            if (!System.IO.File.Exists(path)) { Core.Log.Warn("[videobg] 文件不存在：" + path); return false; }
            try
            {
                _w = w; _h = h;
                _path = path;
                _pixels = new byte[_w * _h * 4];

                _mp = new System.Windows.Media.MediaPlayer();
                _mp.IsMuted = true;              // 背景视频不出声，音乐才是主角
                _mp.Volume = 0;
                _mp.ScrubbingEnabled = true;     // 允许抓帧时暂停/定位
                _mp.MediaOpened += delegate { _mp.Position = TimeSpan.Zero; _mp.Play(); };
                _mp.MediaEnded += delegate { try { _mp.Position = TimeSpan.Zero; _mp.Play(); } catch { } };
                _mp.MediaFailed += delegate(object s, System.Windows.Media.ExceptionEventArgs e)
                {
                    Core.Log.Warn("[videobg] 解码失败：" + (e.ErrorException != null ? e.ErrorException.Message : "unknown"));
                };
                _mp.Open(new Uri(path, UriKind.Absolute));

                _dv = new System.Windows.Media.DrawingVisual();
                _vd = new System.Windows.Media.VideoDrawing();
                _vd.Player = _mp;
                _vd.Rect = new System.Windows.Rect(0, 0, _w, _h);

                _rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    _w, _h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);

                _open = true;
                Core.Log.Info("[videobg] 已打开视频背景：" + System.IO.Path.GetFileName(path) + " 抓帧 " + _w + "x" + _h);
                return true;
            }
            catch (Exception ex)
            {
                Core.Log.Warn("[videobg] 打开失败：" + ex.Message);
                Close();
                return false;
            }
        }

        /// <summary>由主循环定时调用（约 10fps 一次），把最新画面抓到 Frame。</summary>
        public void Tick()
        {
            if (!_open || _mp == null || _rtb == null) return;
            // 每 90ms 抓一帧：背景是模糊的，10fps 足够，再快只是白烧 CPU
            long now = Environment.TickCount;
            if (now - _lastTick < 90) return;
            _lastTick = now;
            try
            {
                // NaturalVideoWidth 在 MediaOpened 之前是 0；这里不再直接 return，
                // 而是照常渲染并统计像素，用日志判断到底卡在哪一层。

                using (var dc = _dv.RenderOpen())
                {
                    // 先铺黑底，避免视频比例与画布不一致时残留上一帧
                    dc.DrawRectangle(System.Windows.Media.Brushes.Black, null,
                        new System.Windows.Rect(0, 0, _w, _h));
                    dc.DrawDrawing(_vd);
                }
                _rtb.Clear();
                _rtb.Render(_dv);

                _rtb.CopyPixels(_pixels, _w * 4, 0);
                // 诊断：统计非零字节，判断 RenderTargetBitmap 是否真的抓到画面
                _dbgTick++;
                if (_dbgTick <= 8 || (_dbgTick % 60) == 0)
                {
                    int nz = 0;
                    for (int i = 3; i < _pixels.Length; i += 4) if (_pixels[i] != 0) nz++;
                    Core.Log.Info("[videobg] tick=" + _dbgTick + " vw=" + _mp.NaturalVideoWidth +
                        " vh=" + _mp.NaturalVideoHeight + " pos=" + (long)_mp.Position.TotalMilliseconds +
                        "ms nz=" + nz + "/" + (_w * _h));
                }
                if (_frame == null)
                {
                    _frame = new Bitmap(_w, _h, PixelFormat.Format32bppPArgb);
                }
                var bd = _frame.LockBits(new Rectangle(0, 0, _w, _h),
                    ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try { Marshal.Copy(_pixels, 0, bd.Scan0, _pixels.Length); }
                finally { _frame.UnlockBits(bd); }
            }
            catch (Exception ex)
            {
                Core.Log.Warn("[videobg] 抓帧失败：" + ex.Message);
                Close();
            }
        }

        public void Close()
        {
            try { if (_mp != null) { _mp.Stop(); _mp.Close(); } } catch { }
            _mp = null; _dv = null; _vd = null; _rtb = null; _open = false;
            if (_frame != null) { _frame.Dispose(); _frame = null; }
            _pixels = null;
            _path = null;
        }

        public void Dispose() { Close(); }
    }
}
