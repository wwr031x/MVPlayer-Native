// AudioDevices - lightweight winmm output-device enumeration.
//
// IMPORTANT: do NOT use MMDeviceEnumerator here. On this machine several
// Bluetooth render endpoints make COM enumeration block the UI thread for
// roughly two minutes (window never appears). waveOutGetNumDevs /
// waveOutGetDevCaps go through winmm and return immediately.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MVPlayerNative.Player
{
    internal sealed class AudioOutDevice
    {
        public int Id;
        public string Name;
        public bool IsBluetooth;
        public bool IsVirtual;
    }

    internal static class AudioDevices
    {
        public const int DefaultId = -1; // WAVE_MAPPER

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WAVEOUTCAPS
        {
            public short wMid;
            public short wPid;
            public int vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public int dwFormats;
            public short wChannels;
            public short wReserved1;
            public int dwSupport;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int waveOutGetDevCaps(IntPtr uDeviceID, ref WAVEOUTCAPS pwoc, int cbwoc);

        private static readonly string[] VirtualWords =
        {
            "virtual", "todesk", "vb-audio", "vb audio", "cable", "voicemeeter",
            "steam streaming", "obs", "nvidia broadcast", "discord", "wave link"
        };

        // Only explicit Bluetooth / wireless-earbud markers. A plain wired
        // "Headphones" must NOT trigger the Bluetooth connection popup.
        private static readonly string[] BluetoothWords =
        {
            "bluetooth", "蓝牙", "a2dp", "hands-free", "handsfree", "airpods",
            "galaxy buds", "freebuds", "buds pro", "earbuds", "wireless headset"
        };

        public static bool IsVirtualName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string lo = name.ToLowerInvariant();
            for (int i = 0; i < VirtualWords.Length; i++)
                if (lo.IndexOf(VirtualWords[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public static bool IsBluetoothName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string lo = name.ToLowerInvariant();
            for (int i = 0; i < BluetoothWords.Length; i++)
                if (lo.IndexOf(BluetoothWords[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public static List<AudioOutDevice> Enumerate()
        {
            var list = new List<AudioOutDevice>();
            int n = waveOutGetNumDevs();
            int sz = Marshal.SizeOf(typeof(WAVEOUTCAPS));
            for (int i = 0; i < n && i < 32; i++)
            {
                var caps = new WAVEOUTCAPS();
                if (waveOutGetDevCaps(new IntPtr(i), ref caps, sz) != 0) continue;
                string name = caps.szPname;
                if (string.IsNullOrWhiteSpace(name)) continue;
                list.Add(new AudioOutDevice
                {
                    Id = i,
                    Name = name.Trim(),
                    IsVirtual = IsVirtualName(name),
                    IsBluetooth = IsBluetoothName(name)
                });
            }
            return list;
        }

        public static string DefaultName
        {
            get { return "系统默认输出设备"; }
        }

        public static string DisplayName(int id, string fallback)
        {
            if (id == DefaultId) return DefaultName;
            if (!string.IsNullOrEmpty(fallback)) return fallback;
            try
            {
                var devs = Enumerate();
                for (int i = 0; i < devs.Count; i++)
                    if (devs[i].Id == id) return devs[i].Name;
            }
            catch { }
            return "输出设备 #" + id;
        }
    }
}
