// 系统集成：托盘图标 / 全局媒体键 / 睡眠定时。
// 全部为新增的独立能力，不改动取流、播放状态机与绘制主流程；设置项在 MainForm.Panels.cs。
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MVPlayerNative.Core;
using MVPlayerNative.Player;

namespace MVPlayerNative.UI
{
    internal sealed partial class MainForm
    {
        // ---------------- 托盘 ----------------
        private NotifyIcon _tray;
        private ContextMenuStrip _trayMenu;
        private bool _systemInit;
        private bool _reallyExit;   // 托盘菜单“退出”置 true，OnFormClosing 才真正清理

        private void InitSystemIntegration()
        {
            if (_systemInit) return;
            _systemInit = true;
            try
            {
                _trayMenu = new ContextMenuStrip();
                _trayMenu.Items.Add("播放/暂停", null, delegate { TogglePlay(); });
                _trayMenu.Items.Add("上一首", null, delegate { Prev(); });
                _trayMenu.Items.Add("下一首", null, delegate { Next(); });
                _trayMenu.Items.Add(new ToolStripSeparator());
                _trayMenu.Items.Add("显示主窗口", null, delegate { ShowMainWindow(); });
                _trayMenu.Items.Add("退出 MVPlayer", null, delegate { ExitAppFromTray(); });
                _trayMenu.Opening += delegate
                {
                    try
                    {
                        var mi = _trayMenu.Items[0] as ToolStripMenuItem;
                        if (mi != null)
                            mi.Text = (Engine != null && Engine.State == PlayState.Playing) ? "暂停" : "播放";
                    }
                    catch { }
                };

                _tray = new NotifyIcon();
                try { _tray.Icon = Icon; } catch { }
                _tray.Text = "MVPlayer";
                _tray.ContextMenuStrip = _trayMenu;
                _tray.DoubleClick += delegate { ShowMainWindow(); };
                UpdateTrayVisibility();
            }
            catch (Exception ex)
            {
                Log.Warn("托盘初始化失败：" + ex.Message);
            }
        }

        private void UpdateTrayVisibility()
        {
            if (_tray == null || St == null) return;
            try { _tray.Visible = St.TrayOnClose; } catch { }
        }

        private void ShowMainWindow()
        {
            try
            {
                Show();
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
                BringToFront();
            }
            catch { }
        }

        private void ExitAppFromTray()
        {
            _reallyExit = true;
            Close();
        }

        // ---------------- 全局媒体键（RegisterHotKey + SMTC） ----------------
        // 前台时系统走 WM_APPCOMMAND（AudioEngine 已处理）；注册全局热键后，
        // 窗口在后台/最小化也能收到 WM_HOTKEY。
        // 蓝牙耳机/音箱的按键在 Windows 10/11 上走系统媒体会话（SMTC），
        // SmtcController 接入后可与热键/APPCOMMAND 共用同一套去重分发。
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const uint VK_MEDIA_NEXT_TRACK = 0xB0;
        private const uint VK_MEDIA_PREV_TRACK = 0xB1;
        private const uint VK_MEDIA_STOP = 0xB2;
        private const uint VK_MEDIA_PLAY_PAUSE = 0xB3;

        private const int HK_NEXT = 1;
        private const int HK_PREV = 2;
        private const int HK_STOP = 3;
        private const int HK_PLAY = 4;
        private const int HK_CUSTOM_PREV = 10;
        private const int HK_CUSTOM_NEXT = 11;
        private const int HK_CUSTOM_PLAY = 12;

        private bool _hotkeysRegistered;
        private bool _customPrevRegistered;
        private bool _customNextRegistered;
        private bool _customPlayRegistered;
        private int _hotkeyCapture; // 0=未录制，1=上一首，2=下一首，3=播放/暂停
        private MediaCommand _lastMediaCmd;
        private int _lastMediaCmdTick;

        private SmtcController _smtc;
        private IntPtr _smtcHwnd;
        private bool _smtcWarned;

        private void InitSmtc()
        {
            if (!IsHandleCreated || IsDisposed) return;
            if (_smtc != null && _smtcHwnd == Handle && _smtc.Available) return;
            DisposeSmtc();
            _smtcHwnd = Handle;
            bool mediaEnabled = St == null || St.GlobalMediaKeys;
            try
            {
                _smtc = new SmtcController(Handle, mediaEnabled, OnSmtcCommand);
            }
            catch (Exception ex)
            {
                _smtc = null;
                if (!_smtcWarned)
                {
                    _smtcWarned = true;
                    Log.Warn("[smtc] 系统媒体会话接入失败（将使用传统媒体键通道）：" + ex.Message);
                }
            }
        }

        private void OnSmtcCommand(MediaCommand cmd, string source)
        {
            // SMTC 事件可能在后台线程触发，统一切回 UI 线程再操作队列/引擎。
            try
            {
                if (!IsHandleCreated || IsDisposed) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    DispatchMediaCommand(cmd, source);
                });
            }
            catch { }
        }

        private void SyncSmtc()
        {
            if (_smtc == null || Engine == null || Now == null)
            {
                if (_smtc != null && Engine != null)
                    _smtc.Sync("MVPlayer", "", "", Engine.State);
                return;
            }
            string title = Now.Name ?? "";
            string artist = Now.ArtistText ?? "";
            string album = Now.Album ?? "";
            if (!string.IsNullOrEmpty(title) || !string.IsNullOrEmpty(artist))
                _smtc.Sync(title, artist, album, Engine.State);
            else
                _smtc.Sync("MVPlayer", "", "", Engine.State);
        }

        private void DisposeSmtc()
        {
            try { if (_smtc != null) _smtc.Dispose(); } catch { }
            _smtc = null;
            _smtcHwnd = IntPtr.Zero;
        }

        private void RegisterGlobalHotkeys()
        {
            if (_hotkeysRegistered || !IsHandleCreated) return;
            int ok = 0;
            if (RegisterHotKey(Handle, HK_PLAY, HotkeySpec.MOD_NOREPEAT, VK_MEDIA_PLAY_PAUSE)) ok++;
            if (RegisterHotKey(Handle, HK_NEXT, HotkeySpec.MOD_NOREPEAT, VK_MEDIA_NEXT_TRACK)) ok++;
            if (RegisterHotKey(Handle, HK_PREV, HotkeySpec.MOD_NOREPEAT, VK_MEDIA_PREV_TRACK)) ok++;
            if (RegisterHotKey(Handle, HK_STOP, HotkeySpec.MOD_NOREPEAT, VK_MEDIA_STOP)) ok++;
            _hotkeysRegistered = ok > 0;
            if (ok < 4) Log.Warn("全局媒体键注册 " + ok + "/4（部分可能被其他播放器占用）");
        }

        private void UnregisterGlobalHotkeys()
        {
            if (_hotkeysRegistered && IsHandleCreated)
            {
                try { UnregisterHotKey(Handle, HK_PLAY); } catch { }
                try { UnregisterHotKey(Handle, HK_NEXT); } catch { }
                try { UnregisterHotKey(Handle, HK_PREV); } catch { }
                try { UnregisterHotKey(Handle, HK_STOP); } catch { }
            }
            _hotkeysRegistered = false;
        }

        private void RegisterCustomHotkeys(bool notify)
        {
            if (!IsHandleCreated || St == null) return;
            UnregisterCustomHotkeys();
            bool okPrev = true, okNext = true, okPlay = true;
            uint mods, vk;

            if (!string.IsNullOrEmpty(St.HotkeyPlay))
            {
                if (HotkeySpec.TryParse(St.HotkeyPlay, out mods, out vk))
                {
                    if (RegisterHotKey(Handle, HK_CUSTOM_PLAY, mods | HotkeySpec.MOD_NOREPEAT, vk))
                        _customPlayRegistered = true;
                    else
                    {
                        okPlay = false;
                        Log.Warn("自定义播放/暂停快捷键注册失败：" + St.HotkeyPlay + "（可能被其他程序占用）");
                    }
                }
            }
            if (!string.IsNullOrEmpty(St.HotkeyPrev))
            {
                if (HotkeySpec.TryParse(St.HotkeyPrev, out mods, out vk))
                {
                    if (RegisterHotKey(Handle, HK_CUSTOM_PREV, mods | HotkeySpec.MOD_NOREPEAT, vk))
                        _customPrevRegistered = true;
                    else
                    {
                        okPrev = false;
                        Log.Warn("自定义上一首快捷键注册失败：" + St.HotkeyPrev + "（可能被其他程序占用）");
                    }
                }
            }
            if (!string.IsNullOrEmpty(St.HotkeyNext))
            {
                if (HotkeySpec.TryParse(St.HotkeyNext, out mods, out vk))
                {
                    if (RegisterHotKey(Handle, HK_CUSTOM_NEXT, mods | HotkeySpec.MOD_NOREPEAT, vk))
                        _customNextRegistered = true;
                    else
                    {
                        okNext = false;
                        Log.Warn("自定义下一首快捷键注册失败：" + St.HotkeyNext + "（可能被其他程序占用）");
                    }
                }
            }

            if (notify)
            {
                if (!okPlay) Toast("播放/暂停快捷键被占用：" + HotkeySpec.Display(St.HotkeyPlay));
                else if (!okPrev) Toast("上一首快捷键被占用：" + HotkeySpec.Display(St.HotkeyPrev));
                else if (!okNext) Toast("下一首快捷键被占用：" + HotkeySpec.Display(St.HotkeyNext));
            }
        }

        private void UnregisterCustomHotkeys()
        {
            if (IsHandleCreated)
            {
                if (_customPlayRegistered) { try { UnregisterHotKey(Handle, HK_CUSTOM_PLAY); } catch { } }
                if (_customPrevRegistered) { try { UnregisterHotKey(Handle, HK_CUSTOM_PREV); } catch { } }
                if (_customNextRegistered) { try { UnregisterHotKey(Handle, HK_CUSTOM_NEXT); } catch { } }
            }
            _customPlayRegistered = false;
            _customPrevRegistered = false;
            _customNextRegistered = false;
        }

        private void RebindCustomHotkeys()
        {
            UnregisterCustomHotkeys();
            if (IsHandleCreated) RegisterCustomHotkeys(true);
        }

        private void StartHotkeyCapture(int slot)
        {
            // 录制期间先注销已生效的自定义快捷键，否则按下旧快捷键会被系统全局热键直接吞掉，
            // 既录不到冲突提示，还会误触发切歌/播放。取消/设置完成后统一重新注册。
            if (_hotkeyCapture == 0) UnregisterCustomHotkeys();
            _hotkeyCapture = slot;
            try { Activate(); Focus(); } catch { }
            Invalidate();
        }

        private string HotkeySlotValue(int slot)
        {
            if (slot == 1) return St.HotkeyPrev ?? "";
            if (slot == 2) return St.HotkeyNext ?? "";
            return St.HotkeyPlay ?? "";
        }

        private void SetHotkeySlot(int slot, string spec)
        {
            if (slot == 1) St.HotkeyPrev = spec ?? "";
            else if (slot == 2) St.HotkeyNext = spec ?? "";
            else St.HotkeyPlay = spec ?? "";
        }

        private static string HotkeySlotName(int slot)
        {
            if (slot == 1) return "上一首";
            if (slot == 2) return "下一首";
            return "播放/暂停";
        }

        private void CancelHotkeyCapture(bool notify)
        {
            if (_hotkeyCapture == 0) return;
            _hotkeyCapture = 0;
            RegisterCustomHotkeys(false);
            if (notify) Toast("已取消快捷键录制");
            Invalidate();
        }

        /// <summary>所有媒体键入口（APPCOMMAND / 全局热键 / 自定义键 / SMTC）都会走这里，
        /// 180ms 内相同或相邻通道的重复命令只执行一次，避免蓝牙耳机在系统里同时触发两条链路时连切两首。</summary>
        private void DispatchMediaCommand(MediaCommand cmd, string source)
        {
            if (cmd == MediaCommand.None) return;
            int now = Environment.TickCount;
            if (_lastMediaCmd != MediaCommand.None)
            {
                int elapsed = unchecked(now - _lastMediaCmdTick);
                if (elapsed >= 0 && elapsed < 180)
                {
                    Log.Info("忽略重复媒体命令：" + cmd + " <- " + source + "（上次 " + _lastMediaCmd + "，间隔 " + elapsed + "ms）");
                    return;
                }
            }
            _lastMediaCmd = cmd;
            _lastMediaCmdTick = now;
            Log.Info("媒体命令：" + cmd + " <- " + source);
            try
            {
                switch (cmd)
                {
                    case MediaCommand.PlayPause: TogglePlay(); break;
                    case MediaCommand.Play:
                        if (Engine == null || Engine.State == PlayState.Playing) break;
                        if (Engine.State == PlayState.Paused) Engine.Play();
                        else if (Now != null) StartPlay(Now);
                        else TogglePlay();
                        break;
                    case MediaCommand.Pause:
                        if (Engine != null && Engine.State == PlayState.Playing) Engine.Pause();
                        break;
                    case MediaCommand.Next: Next(); break;
                    case MediaCommand.Prev: Prev(); break;
                    case MediaCommand.Stop:
                        if (Engine != null) Engine.Stop();
                        break;
                }
            }
            catch (Exception ex) { Log.Warn("媒体键处理失败（" + source + "）：" + ex.Message); }
        }

        private void HandleHotkey(int id)
        {
            try
            {
                switch (id)
                {
                    case HK_PLAY: DispatchMediaCommand(MediaCommand.PlayPause, "hotkey"); break;
                    case HK_NEXT: DispatchMediaCommand(MediaCommand.Next, "hotkey"); break;
                    case HK_PREV: DispatchMediaCommand(MediaCommand.Prev, "hotkey"); break;
                    case HK_STOP: DispatchMediaCommand(MediaCommand.Stop, "hotkey"); break;
                    case HK_CUSTOM_PREV: DispatchMediaCommand(MediaCommand.Prev, "custom-hotkey"); break;
                    case HK_CUSTOM_NEXT: DispatchMediaCommand(MediaCommand.Next, "custom-hotkey"); break;
                    case HK_CUSTOM_PLAY: DispatchMediaCommand(MediaCommand.PlayPause, "custom-hotkey"); break;
                }
            }
            catch (Exception ex) { Log.Warn("全局媒体键处理失败：" + ex.Message); }
        }

        // ---------------- 睡眠定时 ----------------
        private Timer _sleepTimer;
        private DateTime? _sleepDeadline;

        private void ApplySleepSetting()
        {
            if (St == null) return;
            if (St.SleepMinutes > 0) StartSleepTimer(St.SleepMinutes, St.SleepAction);
            else StopSleepTimer();
        }

        private void StartSleepTimer(int minutes, int action)
        {
            if (_sleepTimer == null)
            {
                _sleepTimer = new Timer();
                _sleepTimer.Interval = 1000;
                _sleepTimer.Tick += OnSleepTick;
            }
            _sleepDeadline = DateTime.Now.AddMinutes(minutes);
            _sleepTimer.Start();
            Toast("睡眠定时：" + minutes + " 分钟后" + (action == 1 ? "退出程序" : "暂停播放"));
        }

        private void StopSleepTimer()
        {
            if (_sleepTimer != null) _sleepTimer.Stop();
            _sleepDeadline = null;
        }

        private string SleepRemainText()
        {
            if (!_sleepDeadline.HasValue) return "";
            int sec = (int)(_sleepDeadline.Value - DateTime.Now).TotalSeconds;
            if (sec < 0) sec = 0;
            return (sec / 60) + ":" + (sec % 60).ToString("00");
        }

        private void OnSleepTick(object sender, EventArgs e)
        {
            if (!_sleepDeadline.HasValue)
            {
                StopSleepTimer();
                return;
            }
            if (DateTime.Now < _sleepDeadline.Value) return;

            int action = St != null ? St.SleepAction : 0;
            StopSleepTimer();
            if (St != null)
            {
                St.SleepMinutes = 0;   // 一次性定时，到点复位，避免下次启动又计时
                try { St.SaveThrottled(); } catch { }
            }

            if (action == 1)
            {
                Toast("睡眠定时到点，退出程序");
                _reallyExit = true;
                Close();
            }
            else
            {
                try
                {
                    if (Engine != null) Engine.Pause();
                }
                catch { }
                Toast("睡眠定时到点，已暂停播放");
            }
        }
    }
}
