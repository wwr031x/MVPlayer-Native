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

        // ---------------- 全局媒体键（RegisterHotKey） ----------------
        // 前台时系统走 WM_APPCOMMAND（AudioEngine 已处理）；注册全局热键后，
        // 窗口在后台/最小化也能收到 WM_HOTKEY。
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const uint MOD_NOREPEAT = 0x4000;
        private const uint VK_MEDIA_NEXT_TRACK = 0xB0;
        private const uint VK_MEDIA_PREV_TRACK = 0xB1;
        private const uint VK_MEDIA_STOP = 0xB2;
        private const uint VK_MEDIA_PLAY_PAUSE = 0xB3;

        private const int HK_NEXT = 1;
        private const int HK_PREV = 2;
        private const int HK_STOP = 3;
        private const int HK_PLAY = 4;

        private bool _hotkeysRegistered;

        private void RegisterGlobalHotkeys()
        {
            if (_hotkeysRegistered || !IsHandleCreated) return;
            int ok = 0;
            if (RegisterHotKey(Handle, HK_PLAY, MOD_NOREPEAT, VK_MEDIA_PLAY_PAUSE)) ok++;
            if (RegisterHotKey(Handle, HK_NEXT, MOD_NOREPEAT, VK_MEDIA_NEXT_TRACK)) ok++;
            if (RegisterHotKey(Handle, HK_PREV, MOD_NOREPEAT, VK_MEDIA_PREV_TRACK)) ok++;
            if (RegisterHotKey(Handle, HK_STOP, MOD_NOREPEAT, VK_MEDIA_STOP)) ok++;
            _hotkeysRegistered = ok > 0;
            if (ok < 4) Log.Warn("全局媒体键注册 " + ok + "/4（部分可能被其他播放器占用）");
        }

        private void UnregisterGlobalHotkeys()
        {
            if (!_hotkeysRegistered || !IsHandleCreated) return;
            try { UnregisterHotKey(Handle, HK_PLAY); } catch { }
            try { UnregisterHotKey(Handle, HK_NEXT); } catch { }
            try { UnregisterHotKey(Handle, HK_PREV); } catch { }
            try { UnregisterHotKey(Handle, HK_STOP); } catch { }
            _hotkeysRegistered = false;
        }

        private void HandleHotkey(int id)
        {
            try
            {
                switch (id)
                {
                    case HK_PLAY: TogglePlay(); break;
                    case HK_NEXT: Next(); break;
                    case HK_PREV: Prev(); break;
                    case HK_STOP:
                        _userPaused = true;
                        if (Engine != null) Engine.Pause();
                        break;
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
                    _userPaused = true;
                    if (Engine != null) Engine.Pause();
                }
                catch { }
                Toast("睡眠定时到点，已暂停播放");
            }
        }
    }
}
