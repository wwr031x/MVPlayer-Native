// MainForm.OutputDevice.cs - output-device display / switching / Bluetooth
// connection popup. All enumeration runs on a background thread and only
// winmm is used (see AudioDevices), so the UI thread never blocks on COM.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MVPlayerNative.Player;

namespace MVPlayerNative.UI
{
    internal partial class MainForm
    {
        private System.Windows.Forms.Timer _btDevTimer;
        private bool _btBaselineReady;
        private readonly HashSet<string> _btKnown = new HashSet<string>();
        private readonly HashSet<string> _btPrompted = new HashSet<string>();
        private bool _btPromptOpen;

        private List<AudioOutDevice> _devCache;
        private int _devCacheTick;

        private void InitOutputDeviceWatcher()
        {
            if (_btDevTimer != null) return;
            _btDevTimer = new System.Windows.Forms.Timer();
            _btDevTimer.Interval = 2500;
            _btDevTimer.Tick += BtDevTimerTick;
            _btDevTimer.Start();
        }

        private void BtDevTimerTick(object sender, EventArgs e)
        {
            if (_btPromptOpen) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                List<AudioOutDevice> devs = null;
                try { devs = AudioDevices.Enumerate(); }
                catch { devs = new List<AudioOutDevice>(); }
                try
                {
                    BeginInvoke((MethodInvoker)delegate { OnDevicesPolled(devs); });
                }
                catch { }
            });
        }

        private void OnDevicesPolled(List<AudioOutDevice> devs)
        {
            _devCache = devs;
            _devCacheTick = Environment.TickCount;
            if (devs == null) return;

            var nowBt = new HashSet<string>();
            AudioOutDevice newBt = null;
            string cur = CurrentOutputDeviceName();

            foreach (var d in devs)
            {
                if (d.IsVirtual || !d.IsBluetooth) continue;
                nowBt.Add(d.Name);

                if (_btBaselineReady && !_btKnown.Contains(d.Name) && !_btPrompted.Contains(d.Name))
                {
                    // Do not prompt if this device is already the active output.
                    string key = d.Name.Length > 12 ? d.Name.Substring(0, 12) : d.Name;
                    bool inUse = !string.IsNullOrEmpty(cur) &&
                        cur.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!inUse && newBt == null) newBt = d;
                }
            }

            // First poll is only a baseline: devices already connected at
            // startup must not trigger a popup.
            if (!_btBaselineReady)
            {
                _btBaselineReady = true;
                foreach (var n in nowBt) _btKnown.Add(n);
                return;
            }

            // Removed devices forget the "already asked" flag so a reconnect
            // asks again.
            var gone = new List<string>();
            foreach (var n in _btKnown)
                if (!nowBt.Contains(n)) gone.Add(n);
            foreach (var n in gone)
            {
                _btKnown.Remove(n);
                _btPrompted.Remove(n);
            }
            foreach (var n in nowBt) _btKnown.Add(n);

            if (newBt != null)
            {
                _btPrompted.Add(newBt.Name);
                PromptBluetoothDevice(newBt);
            }
        }

        private void PromptBluetoothDevice(AudioOutDevice dev)
        {
            _btPromptOpen = true;
            try
            {
                bool canSwitch = Engine != null && Engine.IsWaveOut;
                if (canSwitch)
                {
                    var r = MessageBox.Show(this,
                        "检测到蓝牙音频设备「" + dev.Name + "」已连接。\n是否切换到该设备播放？",
                        "蓝牙音频设备",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2);
                    if (r == DialogResult.Yes)
                        ApplyOutputDevice(dev.Id, dev.Name);
                }
                else
                {
                    // WASAPI / 内置后端走系统默认端点，无法在应用内按索引切换；
                    // 不擅自重开当前歌曲（部分音源在 waveOut 下无法输出 PCM）。
                    MessageBox.Show(this,
                        "检测到蓝牙音频设备「" + dev.Name + "」已连接。\n\n" +
                        "当前音频后端使用系统默认输出，暂不支持在应用内自动切换。\n" +
                        "如需指定设备，可在「设置 → 渲染 → 音频后端」选择 waveOut 后再切换。",
                        "蓝牙音频设备",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch { }
            finally
            {
                _btPromptOpen = false;
            }
        }

        public string CurrentOutputDeviceName()
        {
            try
            {
                if (Engine != null)
                {
                    string n = Engine.CurrentOutputDeviceName;
                    if (!string.IsNullOrEmpty(n)) return n;
                }
            }
            catch { }
            int id = St != null ? St.OutputDeviceId : AudioDevices.DefaultId;
            return AudioDevices.DisplayName(id, null);
        }

        public void ApplyOutputDevice(int id, string name)
        {
            if (St == null) return;

            // 只有真正运行在 waveOut 后端时才能按索引即时切换并恢复进度。
            // 其它后端（WASAPI / 内置）使用系统默认端点：只保存偏好，不打断当前播放，
            // 也不擅自把后端改成 waveOut（部分在线音源在 waveOut 下无法输出 PCM）。
            bool waveActive = Engine != null && Engine.IsWaveOut;
            if (!waveActive)
            {
                St.OutputDeviceId = id;
                St.Save();
                if (id == AudioDevices.DefaultId)
                    Toast("已设为系统默认输出设备");
                else
                    Toast("已保存设备偏好；即时切换需 waveOut 后端（设置 → 渲染 → 音频后端），当前播放不受影响");
                Invalidate();
                return;
            }

            St.OutputDeviceId = id;
            St.Save();

            string err;
            bool ok = false;
            try
            {
                ok = Engine.SwitchOutputDevice(id, out err);
            }
            catch (Exception ex)
            {
                err = ex.Message;
            }

            if (ok)
            {
                string shown = string.IsNullOrEmpty(name) ? CurrentOutputDeviceName() : name;
                Toast("已切换输出设备：" + shown);
            }
            else
            {
                // SwitchOutputDevice 失败时内部已回退到可用后端，这里只提示，不改后端设置。
                Toast(string.IsNullOrEmpty(err) ? "切换失败，已保持原播放" : err);
            }
            Invalidate();
        }

        public void ShowOutputDeviceMenuAtControl(RectangleF anchor)
        {
            Point screen = PointToScreen(new Point((int)anchor.Left, (int)anchor.Bottom + 4));
            ShowOutputDeviceMenu(screen);
        }

        public void ShowOutputDeviceMenu(Point screenAnchor)
        {
            var menu = new ContextMenuStrip();

            var def = new ToolStripMenuItem(AudioDevices.DefaultName);
            def.Checked = (St == null || St.OutputDeviceId == AudioDevices.DefaultId);
            def.Click += delegate { ApplyOutputDevice(AudioDevices.DefaultId, AudioDevices.DefaultName); };
            menu.Items.Add(def);
            menu.Items.Add(new ToolStripSeparator());

            List<AudioOutDevice> devs = _devCache;
            if (devs == null || Environment.TickCount - _devCacheTick > 3000)
            {
                try { devs = AudioDevices.Enumerate(); }
                catch { devs = new List<AudioOutDevice>(); }
                _devCache = devs;
                _devCacheTick = Environment.TickCount;
            }

            int shown = 0;
            foreach (var d in devs)
            {
                if (d.IsVirtual) continue;
                int id = d.Id;
                string nm = d.Name;
                var item = new ToolStripMenuItem((d.IsBluetooth ? "[蓝牙] " : "") + nm);
                item.Checked = (St != null && St.OutputDeviceId == id);
                item.Click += delegate { ApplyOutputDevice(id, nm); };
                menu.Items.Add(item);
                shown++;
            }

            if (shown == 0)
            {
                var none = new ToolStripMenuItem("未检测到可用输出设备");
                none.Enabled = false;
                menu.Items.Add(none);
            }

            menu.Show(this, screenAnchor);
        }
    }
}
