// ---------------------------------------------------------------
// WaveOutPlayer —— winmm.dll 的 waveOut* 传统音频输出。
//
// 为什么不用 WASAPI：AUDCLNT 的状态机（Initialize / SetEventHandle /
// GetBuffer / ReleaseBuffer / 事件时序）任何一处不对，表现就是电流声，
// 而且这些错误在数据层面看不出来（数据我已经 dump 验证过是对的）。
// waveOut 是 PCM 直推模型：准备几个缓冲，填满 → waveOutWrite → 等驱动
// 置 WHDR_DONE → 再填。没有隐式状态，没有 COM，出问题一眼能看出来。
//
// 额外好处：winmm 会走 KMixer 做采样率/声道转换，所以输入直接给解码器
// 的原始格式（44100/22050、16bit、单双声道都行），不需要我们写重采样 ——
// 那段代码本来就是最容易出 bug 的地方。
// ---------------------------------------------------------------
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace MVPlayerNative.Player
{
    /// <summary>基于 winmm waveOut 的 PCM 输出端。</summary>
    internal sealed class WaveOutPlayer : IDisposable
    {
        // ---------- winmm ----------
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WAVEFORMATEX
        {
            public short wFormatTag;      // 1 = WAVE_FORMAT_PCM
            public short nChannels;
            public int nSamplesPerSec;
            public int nAvgBytesPerSec;
            public short nBlockAlign;
            public short wBitsPerSample;
            public short cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public int dwBufferLength;
            public int dwBytesRecorded;
            public IntPtr dwUser;
            public int dwFlags;
            public int dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr hwo, int uDeviceID, ref WAVEFORMATEX lpFormat,
                                              IntPtr dwCallback, IntPtr dwInstance, int dwFlags);

        [DllImport("winmm.dll")]
        private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);

        [DllImport("winmm.dll")]
        private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);

        [DllImport("winmm.dll")]
        private static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, int cbwh);

        [DllImport("winmm.dll")]
        private static extern int waveOutReset(IntPtr hwo);

        [DllImport("winmm.dll")]
        private static extern int waveOutPause(IntPtr hwo);

        [DllImport("winmm.dll")]
        private static extern int waveOutRestart(IntPtr hwo);

        [DllImport("winmm.dll")]
        private static extern int waveOutClose(IntPtr hwo);

        [DllImport("winmm.dll")]
        private static extern int waveOutSetVolume(IntPtr hwo, uint dwVolume);

        [StructLayout(LayoutKind.Sequential)]
        private struct MMTIME
        {
            public uint wType;
            public uint v1;   // union: ms / sample / cb
            public uint v2;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutGetPosition(IntPtr hwo, ref MMTIME pmmt, int cbmmt);

        [DllImport("winmm.dll")]
        private static extern int waveOutGetVolume(IntPtr hwo, out uint pdwVolume);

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

        // 虚拟声卡关键字统一放在 AudioDevices，避免两处维护。
        private static bool IsVirtual(string name)
        {
            return AudioDevices.IsVirtualName(name);
        }

        /// <summary>枚举 waveOut 设备并返回一个「真实声卡」的索引；找不到返回 WAVE_MAPPER。</summary>
        public static int PickDevice()
        {
            int n = waveOutGetNumDevs();
            int sz = Marshal.SizeOf(typeof(WAVEOUTCAPS));
            int fallback = WAVE_MAPPER;
            for (int i = 0; i < n && i < 16; i++)
            {
                var caps = new WAVEOUTCAPS();
                if (waveOutGetDevCaps(new IntPtr(i), ref caps, sz) != 0) continue;
                bool virt = IsVirtual(caps.szPname);
                MVPlayerNative.Core.Log.Info("[waveout] 设备#" + i + " " + caps.szPname
                    + " ch=" + caps.wChannels + (virt ? "  [虚拟，跳过]" : "  [真实]"));
                if (!virt) return i;
            }
            MVPlayerNative.Core.Log.Warn("[waveout] 没找到真实声卡，回退 WAVE_MAPPER");
            return fallback;
        }

        /// <summary>设备已经真正播出去的毫秒数（waveOut 自己算的，不是我们推算的）。</summary>
        public long DevicePlayedMs()
        {
            if (_hwo == IntPtr.Zero) return -1;
            var mmt = new MMTIME();
            mmt.wType = 1;   // TIME_MS
            if (waveOutGetPosition(_hwo, ref mmt, Marshal.SizeOf(typeof(MMTIME))) != 0) return -1;
            return mmt.v1;
        }

        // ---------- 常量 ----------
        private const int WAVE_MAPPER = -1;
        private const int WAVE_FORMAT_PCM = 1;
        private const int WHDR_DONE = 0x00000001;
        private const int WHDR_PREPARED = 0x00000002;
        private const int WHDR_INQUEUE = 0x00000010;
        private const int NBUF = 4;           // 4 个缓冲轮转，降低欠载概率
        private const int MS_PER_BUF = 60;    // 每个缓冲约 60ms

        // ---------- 状态 ----------
        private IntPtr _hwo = IntPtr.Zero;
        private IntPtr[] _hdrPtr;
        private byte[][] _data;   // 托管字节数组（写数据用）
        private IntPtr[] _pinned; // GCHandle 固定后的地址
        private GCHandle[] _handles;
        private int _bufBytes;
        private int _blockAlign;
        private int _rate;
        private int _channels;
        private Thread _thread;
        private volatile bool _run;
        private volatile bool _paused;
        private volatile bool _eof;
        private volatile bool _drainedSignaled;
        private int _vol = 100;
        private int _writes;
        private int _lastSlot = NBUF - 1;
        private int _writeErr;
        private int _devId = WAVE_MAPPER;

        // 所有 waveOut 设备调用（write/pause/restart/reset/close/unprepare）都在这把锁内，
        // 避免 UI 线程 seek/切歌时的 reset 与音频线程的 write 并发 —— 那是“砰/爆”声的典型来源。
        private readonly object _ioGate = new object();

        /// <summary>指定 waveOut 设备索引；-1 表示自动挑选（PickDevice）。</summary>
        public int PreferredDeviceId = -1;

        /// <summary>本次成功打开的设备名。</summary>
        public string DeviceName = "";

        /// <summary>拉取 PCM 数据：buf 待填，frames 帧数（帧 = 一个采样点 × 全部声道）。</summary>
        public Action<byte[], int> NeedData;

        /// <summary>最后一个缓冲真正播完（设备队列清空）时回调一次，宿主据此触发下一首。</summary>
        public Action Drained;

        public void PlayedToEnd() { _drainedSignaled = false; _eof = true; }

        /// <summary>seek / 继续播放之后重新允许喂数据。</summary>
        public void ResumeEof() { _eof = false; _drainedSignaled = false; }

        public bool IsPlaying { get { return _run && !_paused; } }
        public int SampleRate { get { return _rate; } }
        public int Channels { get { return _channels; } }
        public string LastError;

        /// <summary>音量 0..100（写进设备自身音量，不做软件增益）。</summary>
        public int Volume
        {
            get { return _vol; }
            set
            {
                _vol = value < 0 ? 0 : (value > 100 ? 100 : value);
                // 不调 waveOutSetVolume：它是设备级音量，在不少设备上要么失败、
                // 要么把整条输出静音，而 devMs 还在涨 —— 表现为"在播但没声音"。
                // 音量改成软件增益，在 WaveOutNeedData 里做。
            }
        }

        /// <summary>打开设备。rate/ch 用解码器的原始格式，winmm 会自己转。</summary>
        public bool Open(int rate, int channels, bool startPaused = false)
        {
            Close();
            _rate = rate > 0 ? rate : 44100;
            _channels = (channels == 1) ? 1 : 2;
            _blockAlign = _channels * 2;                  // 16bit PCM
            _bufBytes = (int)((long)_rate * MS_PER_BUF / 1000) * _blockAlign;
            if (_bufBytes < _blockAlign * 256) _bufBytes = _blockAlign * 256;

            var fmt = new WAVEFORMATEX();
            fmt.wFormatTag = WAVE_FORMAT_PCM;
            fmt.nChannels = (short)_channels;
            fmt.nSamplesPerSec = _rate;
            fmt.nBlockAlign = (short)_blockAlign;
            fmt.wBitsPerSample = 16;
            fmt.nAvgBytesPerSec = _rate * _blockAlign;
            fmt.cbSize = 0;

            int devId = PreferredDeviceId >= 0 ? PreferredDeviceId : PickDevice();
            int hr = waveOutOpen(out _hwo, devId, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
            _devId = devId;
            if (hr != 0)
            {
                LastError = "waveOutOpen 失败 hr=" + hr;
                MVPlayerNative.Core.Log.Warn("[waveout] " + LastError + " rate=" + _rate + " ch=" + _channels);
                _hwo = IntPtr.Zero;
                return false;
            }

            DeviceName = "";
            try
            {
                var dc = new WAVEOUTCAPS();
                if (waveOutGetDevCaps(new IntPtr(devId), ref dc, Marshal.SizeOf(typeof(WAVEOUTCAPS))) == 0)
                    DeviceName = dc.szPname;
            }
            catch { }
            if (string.IsNullOrEmpty(DeviceName))
                DeviceName = devId < 0 ? AudioDevices.DefaultName : ("设备 #" + devId);

            _hdrPtr = new IntPtr[NBUF];
            _data = new byte[NBUF][];
            _pinned = new IntPtr[NBUF];
            _handles = new GCHandle[NBUF];

            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            for (int i = 0; i < NBUF; i++)
            {
                _data[i] = new byte[_bufBytes];
                _handles[i] = GCHandle.Alloc(_data[i], GCHandleType.Pinned);
                _pinned[i] = _handles[i].AddrOfPinnedObject();

                var hdr = new WAVEHDR();
                hdr.lpData = _pinned[i];
                hdr.dwBufferLength = _bufBytes;
                hdr.dwFlags = 0;
                _hdrPtr[i] = Marshal.AllocHGlobal(hdrSize);
                Marshal.StructureToPtr(hdr, _hdrPtr[i], false);
                int hpr = waveOutPrepareHeader(_hwo, _hdrPtr[i], hdrSize);
                if (hpr != 0) MVPlayerNative.Core.Log.Warn("[waveout] prepare#" + i + " hr=" + hpr);
            }

            uint devVol = 0;
            int hv = waveOutGetVolume(_hwo, out devVol);
            MVPlayerNative.Core.Log.Info("[waveout] 设备音量读回 hr=" + hv + " vol=0x" + devVol.ToString("X8")
                + " (左=" + (devVol & 0xFFFF) + " 右=" + (devVol >> 16) + ")");
            // 读回是 0 => 应用会话音量被设成了 0（之前 waveOutSetVolume 留下的），强制拉满
            if (hv == 0 && devVol == 0)
            {
                int hsv = waveOutSetVolume(_hwo, 0xFFFFFFFF);
                uint after = 0;
                waveOutGetVolume(_hwo, out after);
                MVPlayerNative.Core.Log.Warn("[waveout] 设备音量被置 0，已强制拉满 hr=" + hsv
                    + " now=0x" + after.ToString("X8"));
            }
            _paused = startPaused;
            _eof = false;
            _drainedSignaled = false;
            _run = true;
            _lastSlot = NBUF - 1;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Priority = ThreadPriority.AboveNormal;
            _thread.Start();

            MVPlayerNative.Core.Log.Info("[waveout] 已打开设备：dev=" + _devId + " rate=" + _rate + " ch=" + _channels
                + " blockAlign=" + _blockAlign + " 缓冲=" + NBUF + "×" + _bufBytes + "字节");
            return true;
        }

        private void Loop()
        {
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            byte[] tmp = new byte[_bufBytes];
            while (_run)
            {
                try
                {
                    if (_paused) { Thread.Sleep(15); continue; }
                    if (_eof)
                    {
                        // 等最后几个缓冲播完再退出
                        bool any = false;
                        for (int i = 0; i < NBUF; i++)
                        {
                            var h = (WAVEHDR)Marshal.PtrToStructure(_hdrPtr[i], typeof(WAVEHDR));
                            if ((h.dwFlags & WHDR_INQUEUE) != 0) { any = true; break; }
                        }
                        if (!any)
                        {
                            if (!_drainedSignaled)
                            {
                                _drainedSignaled = true;
                                var cb = Drained;
                                if (cb != null) { try { cb(); } catch { } }
                            }
                            Thread.Sleep(20);
                            continue;
                        }
                        Thread.Sleep(20);
                        continue;
                    }

                    int slot = -1;
                    for (int k = 1; k <= NBUF; k++)
                    {
                        int i = (_lastSlot + k) % NBUF;
                        var h = (WAVEHDR)Marshal.PtrToStructure(_hdrPtr[i], typeof(WAVEHDR));
                        if ((h.dwFlags & WHDR_INQUEUE) == 0) { slot = i; break; }
                    }
                    if (slot < 0) { Thread.Sleep(5); continue; }

                    // 解码/网络读取放在锁外，避免一次慢读阻塞 Pause/Flush/Close。
                    if (NeedData != null) NeedData(tmp, _bufBytes / _blockAlign);
                    else Array.Clear(tmp, 0, _bufBytes);

                    // 真正写设备与 Pause/Reset/Close 串行；读取期间若已被 seek/暂停/关闭，
                    // 锁内双检后丢弃这块旧数据，绝不写入（否则 seek 瞬间会拼上旧片段产生爆音）。
                    lock (_ioGate)
                    {
                        if (!_run || _paused) { Thread.Sleep(10); continue; }

                        Buffer.BlockCopy(tmp, 0, _data[slot], 0, _bufBytes);

                        var h2 = new WAVEHDR();
                        h2.lpData = _pinned[slot];
                        h2.dwBufferLength = _bufBytes;
                        h2.dwBytesRecorded = 0;
                        h2.dwUser = IntPtr.Zero;
                        h2.dwFlags = WHDR_PREPARED;   // 只能有 PREPARED，不能带 INQUEUE/DONE
                        h2.dwLoops = 0;
                        h2.lpNext = IntPtr.Zero;
                        h2.reserved = IntPtr.Zero;
                        Marshal.StructureToPtr(h2, _hdrPtr[slot], false);

                        int hr = waveOutWrite(_hwo, _hdrPtr[slot], hdrSize);
                        _lastSlot = slot;
                        _writes++;
                        if (hr != 0)
                        {
                            _writeErr++;
                            if (_writeErr <= 3)
                                MVPlayerNative.Core.Log.Warn("[waveout] write#" + slot + " hr=" + hr);
                            Thread.Sleep(5);
                        }
                        else if (_writes == 1)
                        {
                            var chk = (WAVEHDR)Marshal.PtrToStructure(_hdrPtr[slot], typeof(WAVEHDR));
                            MVPlayerNative.Core.Log.Info("[waveout] writes=" + _writes + " err=" + _writeErr
                                + " slot=" + slot + " len=" + chk.dwBufferLength
                                + " devMs=" + DevicePlayedMs() + " flags=0x" + chk.dwFlags.ToString("X"));
                        }
                    }
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    Thread.Sleep(20);
                }
            }
        }

        public void Pause()
        {
            if (_hwo == IntPtr.Zero) return;
            _paused = true;
            lock (_ioGate)
            {
                try { waveOutPause(_hwo); } catch { }
            }
        }

        public void Resume()
        {
            if (_hwo == IntPtr.Zero) return;
            _paused = false;
            _eof = false;
            _drainedSignaled = false;
            lock (_ioGate)
            {
                try { waveOutRestart(_hwo); } catch { }
            }
        }

        /// <summary>丢弃所有排队数据（seek / 切歌用），并保持暂停态，由调用方决定何时 Resume。</summary>
        public void PauseAndFlush()
        {
            if (_hwo == IntPtr.Zero) return;
            lock (_ioGate)
            {
                _paused = true;
                try { waveOutReset(_hwo); } catch { }
                _eof = false;
                _drainedSignaled = false;
                _lastSlot = NBUF - 1;
            }
        }

        /// <summary>丢弃所有排队数据（seek / 切歌用）。</summary>
        public void Flush()
        {
            if (_hwo == IntPtr.Zero) return;
            bool wasPaused = _paused;
            lock (_ioGate)
            {
                _paused = true;                       // 先让线程别写
                try { waveOutReset(_hwo); } catch { }
                _eof = false;
                _drainedSignaled = false;
                _lastSlot = NBUF - 1;
                _paused = wasPaused;
                if (!_paused) { try { waveOutRestart(_hwo); } catch { } }
            }
        }

        public void Close()
        {
            _run = false;
            _paused = true;

            // 先在锁内停掉设备、清空缓冲，避免线程仍在写时 close/reset 并发。
            if (_hwo != IntPtr.Zero)
            {
                lock (_ioGate)
                {
                    try { waveOutReset(_hwo); } catch { }
                }
            }

            if (_thread != null)
            {
                try { _thread.Join(800); } catch { }
                _thread = null;
            }

            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            if (_hwo != IntPtr.Zero)
            {
                lock (_ioGate)
                {
                    try { waveOutReset(_hwo); } catch { }
                    if (_hdrPtr != null)
                    {
                        for (int i = 0; i < _hdrPtr.Length; i++)
                        {
                            if (_hdrPtr[i] == IntPtr.Zero) continue;
                            try { waveOutUnprepareHeader(_hwo, _hdrPtr[i], hdrSize); } catch { }
                            Marshal.FreeHGlobal(_hdrPtr[i]);
                            _hdrPtr[i] = IntPtr.Zero;
                        }
                    }
                    try { waveOutClose(_hwo); } catch { }
                    _hwo = IntPtr.Zero;
                }
            }
            if (_handles != null)
            {
                for (int i = 0; i < _handles.Length; i++)
                {
                    if (_handles[i].IsAllocated) _handles[i].Free();
                }
                _handles = null;
            }
            _hdrPtr = null;
            _data = null;
            _pinned = null;
        }

        public void Dispose() { Close(); }
    }
}
