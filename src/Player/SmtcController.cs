// Windows 系统媒体控制（SMTC）接入。
// 蓝牙耳机 / 蓝牙音箱上的播放暂停、上一首、下一首按键在 Windows 10/11 上
// 通过系统媒体会话（SMTC）分发；只靠 WM_APPCOMMAND / RegisterHotKey 在后台
// 或部分蓝牙设备上收不到按键，所以这里为 MVPlayer 注册一个 SMTC 会话。
using System;
using System.Runtime.InteropServices;
using MVPlayerNative.Core;
using MVPlayerNative.Player;

#if HAS_WINRT
using Windows.Foundation;
using Windows.Media;
#endif

namespace MVPlayerNative.Player
{
    internal sealed class SmtcController : IDisposable
    {
        public const string SourceName = "smtc";

        private readonly Action<MediaCommand, string> _onCommand;
#if HAS_WINRT
        private SystemMediaTransportControls _smtc;
        private TypedEventHandler<SystemMediaTransportControls, SystemMediaTransportControlsButtonPressedEventArgs> _buttonHandler;
        private string _lastTitle;
        private string _lastArtist;
        private string _lastAlbum;
        private int _lastPlaybackStatus = -1;
        private bool _updaterReady;
        private bool _warnedUpdate;
        private bool _enabled;
#endif
        private bool _disposed;

        public bool Available
        {
#if HAS_WINRT
            get { return _smtc != null && !_disposed; }
#else
            get { return false; }
#endif
        }

        public SmtcController(IntPtr hwnd, bool enabled, Action<MediaCommand, string> onCommand)
        {
            _onCommand = onCommand;
#if HAS_WINRT
            _enabled = enabled;
            if (hwnd == IntPtr.Zero) throw new ArgumentException("window handle is empty", "hwnd");

            IntPtr factory = IntPtr.Zero;
            IntPtr hstring = IntPtr.Zero;
            IntPtr smtcPtr = IntPtr.Zero;
            try
            {
                const string className = "Windows.Media.SystemMediaTransportControls";
                int hr = WindowsCreateString(className, className.Length, out hstring);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                Guid interopIid = new Guid("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a");
                hr = RoGetActivationFactory(hstring, ref interopIid, out factory);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                // ISystemMediaTransportControlsInterop 继承 IInspectable（6 个槽位），
                // GetForWindow 位于第 7 个槽（索引 6）。
                IntPtr vtbl = Marshal.ReadIntPtr(factory);
                IntPtr fn = Marshal.ReadIntPtr(vtbl, 6 * IntPtr.Size);
                var getForWindow = (GetForWindowDelegate)Marshal.GetDelegateForFunctionPointer(
                    fn, typeof(GetForWindowDelegate));

                Guid smtcIid = new Guid("99fa3ff4-1742-42a6-902e-087d41f965ec");
                hr = getForWindow(factory, hwnd, ref smtcIid, out smtcPtr);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                if (smtcPtr == IntPtr.Zero) throw new InvalidOperationException("GetForWindow returned null");

                object rcw = Marshal.GetObjectForIUnknown(smtcPtr);
                _smtc = rcw as SystemMediaTransportControls;
                if (_smtc == null) throw new InvalidOperationException("SMTC projection unavailable");

                _smtc.IsEnabled = enabled;
                _smtc.IsPlayEnabled = true;
                _smtc.IsPauseEnabled = true;
                _smtc.IsStopEnabled = true;
                _smtc.IsNextEnabled = true;
                _smtc.IsPreviousEnabled = true;

                _buttonHandler = new TypedEventHandler<SystemMediaTransportControls, SystemMediaTransportControlsButtonPressedEventArgs>(OnButtonPressed);
                _smtc.ButtonPressed += _buttonHandler;

                try
                {
                    _smtc.DisplayUpdater.Type = MediaPlaybackType.Music;
                    _updaterReady = true;
                }
                catch { }

                _smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
                _lastPlaybackStatus = (int)MediaPlaybackStatus.Stopped;
                Log.Info("[smtc] 系统媒体会话已接入（蓝牙耳机/音箱播放与切歌按键" +
                    (enabled ? "可用" : "已按设置关闭") + "）");
            }
            finally
            {
                if (hstring != IntPtr.Zero) { try { WindowsDeleteString(hstring); } catch { } }
                if (factory != IntPtr.Zero) { try { Marshal.Release(factory); } catch { } }
                if (smtcPtr != IntPtr.Zero) { try { Marshal.Release(smtcPtr); } catch { } }
            }
#else
            if (_onCommand == null) _onCommand = null;
            Log.Info("[smtc] 当前系统不支持 WinRT 元数据，仅使用传统媒体键通道");
#endif
        }

#if HAS_WINRT
        private void OnButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
        {
            try
            {
                if (_disposed || !_enabled || _onCommand == null || args == null) return;
                MediaCommand cmd = MediaCommand.None;
                switch (args.Button)
                {
                    case SystemMediaTransportControlsButton.Play: cmd = MediaCommand.Play; break;
                    case SystemMediaTransportControlsButton.Pause: cmd = MediaCommand.Pause; break;
                    case SystemMediaTransportControlsButton.Stop: cmd = MediaCommand.Stop; break;
                    case SystemMediaTransportControlsButton.Next: cmd = MediaCommand.Next; break;
                    case SystemMediaTransportControlsButton.Previous: cmd = MediaCommand.Prev; break;
                }
                if (cmd != MediaCommand.None)
                {
                    Log.Info("[smtc] 收到系统媒体按键：" + args.Button);
                    _onCommand(cmd, SourceName);
                }
            }
            catch (Exception ex)
            {
                try { Log.Warn("[smtc] 处理系统媒体按键失败：" + ex.Message); } catch { }
            }
        }
#endif

        /// <summary>跟随「全局媒体键」设置启用/停用系统媒体会话。</summary>
        public void SetEnabled(bool enabled)
        {
#if HAS_WINRT
            if (_disposed || _smtc == null) return;
            try
            {
                _enabled = enabled;
                _smtc.IsEnabled = enabled;
                if (!enabled)
                {
                    _smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
                    _lastPlaybackStatus = (int)MediaPlaybackStatus.Stopped;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[smtc] 切换启用状态失败：" + ex.Message);
            }
#else
            if (enabled) { }
#endif
        }

        /// <summary>同步当前歌曲与播放状态到 Windows 媒体浮层/蓝牙设备；内部判重，可每帧调用。</summary>
        public void Sync(string title, string artist, string album, PlayState state)
        {
#if HAS_WINRT
            if (_disposed || _smtc == null || !_enabled) return;
            try
            {
                title = string.IsNullOrEmpty(title) ? "MVPlayer" : title;
                artist = artist ?? "";
                album = album ?? "";

                if (_lastTitle != title || _lastArtist != artist || _lastAlbum != album)
                {
                    _lastTitle = title;
                    _lastArtist = artist;
                    _lastAlbum = album;
                    try
                    {
                        if (!_updaterReady)
                        {
                            _smtc.DisplayUpdater.Type = MediaPlaybackType.Music;
                            _updaterReady = true;
                        }
                        var mp = _smtc.DisplayUpdater.MusicProperties;
                        mp.Title = title;
                        mp.Artist = artist;
                        mp.AlbumTitle = album;
                        _smtc.DisplayUpdater.Update();
                    }
                    catch (Exception ex)
                    {
                        if (!_warnedUpdate)
                        {
                            _warnedUpdate = true;
                            Log.Warn("[smtc] 更新歌曲信息失败：" + ex.Message);
                        }
                    }
                }

                MediaPlaybackStatus status;
                if (state == PlayState.Playing) status = MediaPlaybackStatus.Playing;
                else if (state == PlayState.Paused) status = MediaPlaybackStatus.Paused;
                else if (state == PlayState.Opening) status = MediaPlaybackStatus.Changing;
                else status = MediaPlaybackStatus.Stopped;

                if ((int)status != _lastPlaybackStatus)
                {
                    _lastPlaybackStatus = (int)status;
                    _smtc.PlaybackStatus = status;
                }
            }
            catch (Exception ex)
            {
                if (!_warnedUpdate)
                {
                    _warnedUpdate = true;
                    Log.Warn("[smtc] 同步播放状态失败：" + ex.Message);
                }
            }
#else
            if (title == null && artist == null && album == null && state == PlayState.Idle) { }
#endif
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
#if HAS_WINRT
            try
            {
                if (_smtc != null)
                {
                    if (_buttonHandler != null)
                    {
                        try { _smtc.ButtonPressed -= _buttonHandler; } catch { }
                    }
                    try { _smtc.IsEnabled = false; } catch { }
                    try { _smtc.PlaybackStatus = MediaPlaybackStatus.Stopped; } catch { }
                    try { Marshal.FinalReleaseComObject(_smtc); } catch { }
                }
            }
            catch { }
            _smtc = null;
            _buttonHandler = null;
#endif
        }

#if HAS_WINRT
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetForWindowDelegate(IntPtr factory, IntPtr hwnd, ref Guid iid, out IntPtr result);

        [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string sourceString, int length, out IntPtr hstring);

        [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll")]
        private static extern int WindowsDeleteString(IntPtr hstring);

        [DllImport("api-ms-win-core-winrt-l1-1-0.dll")]
        private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
#endif
    }
}