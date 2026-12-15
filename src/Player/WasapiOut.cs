// WASAPI 共享模式输出（P/Invoke，无第三方依赖 —— 项目走 csc 直编，没有 NuGet）。
// 负责把 16bit PCM 推给默认渲染设备；可作为 MediaPlayer 之外的第二条播放链路的输出端。
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace MVPlayerNative.Player
{
    /// <summary>
    /// WASAPI 渲染端。共享模式，设备混音格式固定是 32bit float，
    /// 所以这里把进来的 16bit 有符号 PCM 转成 float 再送。
    /// </summary>
    internal sealed class WasapiOut : IDisposable
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            int GetDevice(string id, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                         [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            int OpenPropertyStore(int access, out IntPtr props);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetState(out int state);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufDuration, long periodicity,
                                         IntPtr format, IntPtr sessionGuid);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint padding);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minPeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioRenderClient
        {
            [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
            [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WAVEFORMATEX
        {
            public short wFormatTag;
            public short nChannels;
            public int nSamplesPerSec;
            public int nAvgBytesPerSec;
            public short nBlockAlign;
            public short wBitsPerSample;
            public short cbSize;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WAVEFORMATEXTENSIBLE_FULL
        {
            public WAVEFORMATEX Format;
            public short Samples;          // validBitsPerSample
            public int ChannelMask;
            public Guid SubFormat;         // KSDATAFORMAT_SUBTYPE_PCM 或 _IEEE_FLOAT
        }

        private const int eRender = 0;
        private const int eConsole = 0;
        private const int CLSCTX_ALL = 23;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const int FLAG_EVENTCALLBACK = 0x00040000;
        private const int AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = unchecked((int)0x80000000);
        private const int AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
        private const long HNS_PER_SEC = 10000000L;

        [DllImport("kernel32.dll")]
        private static extern IntPtr CreateEvent(IntPtr attrs, bool manualReset, bool initialState, IntPtr name);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, uint coinit);

        public event Action<byte[], int> NeedData;   // (16bit 交错 PCM, 帧数) —— 每帧由 Decoder 填

        private IMMDeviceEnumerator _enum;
        private IMMDevice _device;
        private IAudioClient _client;
        private IAudioRenderClient _render;
        private IntPtr _fmtPtr;
        private IntPtr _evt;
        private Thread _thread;
        private volatile bool _run;
        private volatile bool _paused;
        private readonly object _ioGate = new object();
        private bool _clientActive;   // IAudioClient 是否在运行；Reset 后必须重新 Start

        private int _rate = 48000;
        private int _channels = 2;
        private bool _floatFormat;   // 设备混音格式是 float（共享模式几乎总是）
        private int _bits = 16;      // 设备位深：16 / 24 / 32
        private int _blockAlign;
        private byte[] _mid = new byte[0];   // 重采样后的 16bit 中间缓冲（再统一转设备位深）

        public int SampleRate { get { return _rate; } }
        /// <summary>喂进来的 PCM 采样率。和设备不同时会自动重采样（线性插值）。</summary>
        public int SourceRate { get; set; }
        /// <summary>喂进来的声道数。落单声道会自动铺到所有声道。</summary>
        public int SourceChannels { get; set; }
        public int Channels { get { return _channels; } }
        public bool Running { get { return _run; } }
        public float Gain = 1f;

        /// <summary>初始化并启动渲染线程。失败抛异常，由调用方决定是否回退。</summary>
        public void Start()
        {
            CoInitializeEx(IntPtr.Zero, 0x2);   // STA

            // 用 CLSID 创建：同一进程里 WasapiLoopback 也建了同 GUID 的 ComImport 类，
            // CLR 的 RCW 类型缓存会让强转失败（报"无法将类型 X 转换为类型 X"）。
            object enumObj = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            _enum = (IMMDeviceEnumerator)enumObj;
            int hr = _enum.GetDefaultAudioEndpoint(eRender, eConsole, out _device);
            if (hr != 0) throw new InvalidOperationException("取默认渲染设备失败 hr=0x" + hr.ToString("X8"));

            var iid = typeof(IAudioClient).GUID;
            object obj;
            hr = _device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out obj);
            if (hr != 0) throw new InvalidOperationException("激活 IAudioClient 失败 hr=0x" + hr.ToString("X8"));
            _client = (IAudioClient)obj;

            hr = _client.GetMixFormat(out _fmtPtr);
            if (hr != 0) throw new InvalidOperationException("取混音格式失败 hr=0x" + hr.ToString("X8"));

            // 读混合格式：共享模式必须按设备格式送数据。
            // 注意 WAVEFORMATEX.wFormatTag 是 short，0xFFFE(EXTENSIBLE) 读出来是 -2，
            // 必须用 (ushort) 还原成 65534 才进得了 EXTENSIBLE 分支；以前这里直接跟 int 65534 比，
            // 恒 false —— SubFormat 永远识别不出来，32bit PCM 的声卡会被当成 float 送数据（无声/电流声）。
            var wf = (WAVEFORMATEX)Marshal.PtrToStructure(_fmtPtr, typeof(WAVEFORMATEX));
            int tag = (ushort)wf.wFormatTag;
            _rate = wf.nSamplesPerSec;
            _channels = wf.nChannels;
            _blockAlign = wf.nBlockAlign;
            _bits = wf.wBitsPerSample;
            _floatFormat = false;
            if (tag == 0xFFFE)
            {
                try
                {
                    var full = (WAVEFORMATEXTENSIBLE_FULL)Marshal.PtrToStructure(_fmtPtr, typeof(WAVEFORMATEXTENSIBLE_FULL));
                    Guid flt = new Guid("00000003-0000-0010-8000-00AA00389B71");   // KSDATAFORMAT_SUBTYPE_IEEE_FLOAT
                    Guid pcm = new Guid("00000001-0000-0010-8000-00AA00389B71");   // KSDATAFORMAT_SUBTYPE_PCM
                    if (full.SubFormat == flt) { _floatFormat = true; _bits = 32; }
                    else if (full.SubFormat == pcm) { _floatFormat = false; }
                    MVPlayerNative.Core.Log.Info("[wo] SubFormat=" + full.SubFormat.ToString());
                }
                catch { }
            }
            else if (tag == 3) { _floatFormat = true; _bits = 32; }   // 旧式 WAVE_FORMAT_IEEE_FLOAT
            else if (tag == 1) { _floatFormat = false; }
            if (!_floatFormat && _bits != 16 && _bits != 24 && _bits != 32) _bits = 16;
            MVPlayerNative.Core.Log.Info("[wo] 混音格式 tag=0x" + tag.ToString("X4") + " bits=" + _bits
                + " align=" + wf.nBlockAlign + " ch=" + wf.nChannels + " rate=" + wf.nSamplesPerSec + " float=" + _floatFormat);

            // 轮询式：不用 AUDCLNT_STREAMFLAGS_EVENTCALLBACK。
            // 事件回调要求 SetEventHandle 必须成功且事件语义正确，一旦错了就表现为
            // 「Loop 每 200ms 超时一次，然后一次写满整个缓冲区，把正在播的数据覆盖掉」= 电流声。
            // 这里直接用 padding 轮询，代价只是多几次 GetCurrentPadding，稳定得多。
            hr = _client.Initialize(AUDCLNT_SHAREMODE_SHARED, 0,
                                    HNS_PER_SEC / 10, 0, _fmtPtr, IntPtr.Zero);
            if (hr != 0) throw new InvalidOperationException("IAudioClient.Initialize 失败 hr=0x" + hr.ToString("X8"));

            var iidRender = typeof(IAudioRenderClient).GUID;
            object robj;
            hr = _client.GetService(ref iidRender, out robj);
            if (hr != 0) throw new InvalidOperationException("取 IAudioRenderClient 失败 hr=0x" + hr.ToString("X8"));
            _render = (IAudioRenderClient)robj;

            _run = true;
            _paused = false;
            _client.Start();
            _clientActive = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Priority = ThreadPriority.AboveNormal;
            _thread.Start();
        }

        public void Pause() { _paused = true; }

        public void Resume()
        {
            _paused = false;
            lock (_ioGate)
            {
                // Reset 后客户端处于停止态，必须重新 Start，否则 seek 后无声。
                if (_client != null && !_clientActive)
                {
                    try { _client.Start(); _clientActive = true; } catch { }
                }
            }
        }

        /// <summary>
        /// seek 前调用：先让渲染线程停止取数，再在锁内 Reset 清空设备缓冲，
        /// 并把重采样相位归零。调用方随后定位解码器，再 Resume()。
        /// </summary>
        public void PauseAndFlush()
        {
            _paused = true;
            lock (_ioGate)
            {
                try { if (_client != null) _client.Reset(); } catch { }
                _clientActive = false;
                _resPhase = 0;
            }
        }

        /// <summary>丢掉当前缓冲里的音频（seek 时用）。</summary>
        public void Flush()
        {
            PauseAndFlush();
        }

        private void Loop()
        {
            uint bufFrames = 0;
            try { _client.GetBufferSize(out bufFrames); } catch { }
            if (bufFrames == 0) bufFrames = 4800;

            int frameBytes = _blockAlign > 0 ? _blockAlign : (4 * _channels);
            var tmp = new byte[frameBytes * (int)bufFrames];
            var src = new byte[frameBytes * (int)bufFrames * 4 + 64];
            while (_run)
            {
                try
                {

                    // 轮询节奏：按空闲帧数换算成毫秒，最少 2ms 最多 20ms，
                    // 既不空转烧 CPU，也不会等太久导致 underrun
                    if (!_run) break;

                    uint pad = 0;
                    if (_client.GetCurrentPadding(out pad) != 0) continue;
                    uint free = bufFrames - pad;
                    if (free == 0) continue;

                    if (_paused)
                    {
                        // 暂停时送静音，保持管线活着（否则设备会报 underrun）。
                        // 与 PauseAndFlush 的 Reset 串行；若已 Reset（seek 中）则跳过。
                        lock (_ioGate)
                        {
                            if (!_run || !_clientActive) { Thread.Sleep(5); continue; }
                            IntPtr pz;
                            if (_render.GetBuffer(free, out pz) == 0)
                            {
                                Marshal.Copy(new byte[frameBytes * (int)free], 0, pz, frameBytes * (int)free);
                                _render.ReleaseBuffer(free, 0);
                            }
                        }
                        continue;
                    }

                    var need = NeedData;
                    if (need == null)
                    {
                        IntPtr pz2;
                        if (_render.GetBuffer(free, out pz2) == 0)
                        {
                            Marshal.Copy(new byte[frameBytes * (int)free], 0, pz2, frameBytes * (int)free);
                            _render.ReleaseBuffer(free, 0);
                        }
                        continue;
                    }

                    int srcRate = SourceRate > 0 ? SourceRate : _rate;
                    int srcCh = SourceChannels > 0 ? SourceChannels : _channels;
                    int outFrames = (int)free;
                    int needFrames;
                    if (srcRate == _rate)
                    {
                        needFrames = outFrames;
                    }
                    else
                    {
                        // 多要 2 帧给插值留余量，避免最后一个输出帧越界采样
                        needFrames = (int)((long)outFrames * srcRate / _rate) + 2;
                    }

                    int srcFrameBytes = 2 * srcCh;
                    if (src.Length < srcFrameBytes * needFrames)
                        Array.Resize(ref src, srcFrameBytes * needFrames);

                    need(src, needFrames);

                    int bytes = frameBytes * outFrames;
                    if (srcRate == _rate && srcCh == _channels)
                    {
                        ConvertTo(src, tmp, bytes);
                    }
                    else
                    {
                        // 先把重采样结果落成 16bit 交错（设备声道数），再统一按设备位深转换。
                        // 以前重采样直接往设备格式里写，PCM24/PCM32 的设备会整体错位（听感=电流声/无声）。
                        int midBytes = outFrames * _channels * 2;
                        if (_mid.Length < midBytes) _mid = new byte[midBytes];
                        Resample16(src, needFrames, srcRate, srcCh, _mid, outFrames);
                        ConvertTo(_mid, tmp, bytes);
                    }

                    lock (_ioGate)
                    {
                        // 解码读取在锁外完成；若期间发生 seek/停止/关闭，丢弃这块旧数据，
                        // 绝不写入已 Reset 的设备缓冲（否则新旧片段拼接成“砰”）。
                        if (!_run || _paused || !_clientActive) continue;

                        IntPtr p;
                        int hr = _render.GetBuffer(free, out p);
                        if (hr != 0) continue;
                        Marshal.Copy(tmp, 0, p, bytes);
                        _render.ReleaseBuffer(free, 0);
                    }
                    if ((++_dbgBlocks % 40) == 1)
                    {
                        var sb2 = new System.Text.StringBuilder();
                        int lim = bytes < 24 ? bytes : 24;
                        for (int q = 0; q < lim; q++) sb2.Append(tmp[q].ToString("X2")).Append(' ');
                        MVPlayerNative.Core.Log.Info("[wo] blk=" + _dbgBlocks + " outF=" + outFrames
                            + " srcF=" + needFrames + " bytes=" + bytes + " hex=" + sb2.ToString());
                    }
                    // 交还缓冲之后再睡：睡在 ReleaseBuffer 之前会让设备端一直拿不到数据
                    int sleepMs = (int)((long)outFrames * 1000 / _rate / 2);
                    if (sleepMs < 2) sleepMs = 2;
                    if (sleepMs > 20) sleepMs = 20;
                    Thread.Sleep(sleepMs);
                }
                catch (Exception)
                {
                    Thread.Sleep(10);
                }
            }
        }

        private int _dbgBlocks;
        private double _resPhase;   // 重采样小数相位，跨块保留，避免每块接头有咔哒声

        /// <summary>
        /// 线性插值重采样 + 声道适配，直接在 16bit 交错 PCM 上做，输出设备格式。
        /// 采样率比例通常是 22050→48000 / 44100→48000 这种固定比，线性插值足够（不会有明显高频损失，
        /// 因为这些音频源的奈奎斯特频率本来就低于 24kHz）。
        /// </summary>
        private void Resample16(byte[] src, int srcFrames, int srcRate, int srcCh,
                                byte[] dst, int outFrames)
        {
            double step = (double)srcRate / _rate;
            float gain = Gain;
            int dstCh = _channels;
            double pos = _resPhase;

            for (int i = 0; i < outFrames; i++)
            {
                int i0 = (int)pos;
                int i1 = i0 + 1;
                if (i0 >= srcFrames) i0 = srcFrames - 1;
                if (i1 >= srcFrames) i1 = srcFrames - 1;
                if (i0 < 0) i0 = 0;
                if (i1 < 0) i1 = 0;
                double fr = pos - (int)pos;

                for (int c = 0; c < dstCh; c++)
                {
                    int sc = c < srcCh ? c : srcCh - 1;
                    int o0 = (i0 * srcCh + sc) * 2;
                    int o1 = (i1 * srcCh + sc) * 2;
                    short s0 = (short)(src[o0] | (src[o0 + 1] << 8));
                    short s1 = (short)(src[o1] | (src[o1 + 1] << 8));
                    float v = (float)(s0 + (s1 - s0) * fr);

                    int iv = (int)(v * gain);
                    if (iv > 32767) iv = 32767; else if (iv < -32768) iv = -32768;
                    int d = (i * dstCh + c) * 2;
                    dst[d] = (byte)(iv & 0xFF);
                    dst[d + 1] = (byte)((iv >> 8) & 0xFF);
                }
                pos += step;
            }
            // 保留小数相位：pos 走完这一步后已推进 outFrames*step 个源帧，
            // 下一块应当从「已消耗的源帧数」处继续，而不是从 0 重新开始
            double consumed = outFrames * step;
            _resPhase = pos - consumed;
            if (_resPhase < 0) _resPhase = 0;
            if (_resPhase > 8) _resPhase = 0;   // 漂移保护
        }

        /// <summary>把 16bit 交错 PCM 转成设备要的格式（float 或 16bit），并乘增益。</summary>
        private void ConvertTo(byte[] src, byte[] dst, int bytes)
        {
            float gain = Gain;
            if (_floatFormat)
            {
                int n = bytes / 4;   // 每个样本 4 字节 float32（原来是 bytes/2，写双倍长度导致错位）
                for (int i = 0, j = 0; i < n; i++, j += 4)
                {
                    short s = (short)(src[i * 2] | (src[i * 2 + 1] << 8));
                    float f = (s / 32768f) * gain;
                    if (f > 1f) f = 1f; else if (f < -1f) f = -1f;
                    int bits = BitConverter.ToInt32(BitConverter.GetBytes(f), 0);
                    dst[j] = (byte)(bits & 0xFF);
                    dst[j + 1] = (byte)((bits >> 8) & 0xFF);
                    dst[j + 2] = (byte)((bits >> 16) & 0xFF);
                    dst[j + 3] = (byte)((bits >> 24) & 0xFF);
                }
            }
            else if (_bits == 24)
            {
                // PCM24：16bit 左移 8 位刚好填满 24 位
                int n = bytes / 3;
                for (int i = 0, j = 0; i < n; i++, j += 3)
                {
                    short s = (short)(src[i * 2] | (src[i * 2 + 1] << 8));
                    long v = (long)(s * gain) << 8;
                    if (v > 8388607) v = 8388607; else if (v < -8388608) v = -8388608;
                    dst[j] = (byte)(v & 0xFF);
                    dst[j + 1] = (byte)((v >> 8) & 0xFF);
                    dst[j + 2] = (byte)((v >> 16) & 0xFF);
                }
            }
            else if (_bits == 32)
            {
                // PCM32：16bit 左移 16 位
                int n = bytes / 4;
                for (int i = 0, j = 0; i < n; i++, j += 4)
                {
                    short s = (short)(src[i * 2] | (src[i * 2 + 1] << 8));
                    long v = (long)(s * gain) << 16;
                    dst[j] = (byte)(v & 0xFF);
                    dst[j + 1] = (byte)((v >> 8) & 0xFF);
                    dst[j + 2] = (byte)((v >> 16) & 0xFF);
                    dst[j + 3] = (byte)((v >> 24) & 0xFF);
                }
            }
            else
            {
                // 设备就是 16bit：只做增益
                if (Math.Abs(gain - 1f) < 0.001f)
                {
                    Buffer.BlockCopy(src, 0, dst, 0, bytes);
                }
                else
                {
                    for (int i = 0; i < bytes; i += 2)
                    {
                        short s = (short)(src[i] | (src[i + 1] << 8));
                        int v = (int)(s * gain);
                        if (v > 32767) v = 32767; else if (v < -32768) v = -32768;
                        dst[i] = (byte)(v & 0xFF);
                        dst[i + 1] = (byte)((v >> 8) & 0xFF);
                    }
                }
            }
        }

        public void Dispose()
        {
            _run = false;
            _paused = true;
            lock (_ioGate)
            {
                try { if (_client != null) _client.Stop(); } catch { }
                _clientActive = false;
            }
            try { if (_thread != null) _thread.Join(500); } catch { }
            if (_evt != IntPtr.Zero) { try { CloseHandle(_evt); } catch { } _evt = IntPtr.Zero; }
            if (_fmtPtr != IntPtr.Zero) { try { Marshal.FreeCoTaskMem(_fmtPtr); } catch { } _fmtPtr = IntPtr.Zero; }
            try { if (_render != null) Marshal.ReleaseComObject(_render); } catch { }
            try { if (_client != null) Marshal.ReleaseComObject(_client); } catch { }
            try { if (_device != null) Marshal.ReleaseComObject(_device); } catch { }
            try { if (_enum != null) Marshal.ReleaseComObject(_enum); } catch { }
            _render = null; _client = null; _device = null; _enum = null;
        }
    }
}
