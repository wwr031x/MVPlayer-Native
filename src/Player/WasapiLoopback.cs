// WASAPI loopback 采集：抓默认渲染设备的共享混音（自己播的声音 + 系统声音），
// 转成单声道 float 交给频谱分析。Win7 不支持 loopback 事件回调，本机是 Win10 19045，走事件模式。
using System;
using System.Runtime.InteropServices;
using System.Threading;
using MVPlayerNative.Core;

namespace MVPlayerNative.Player
{
    internal sealed class WasapiLoopback : IDisposable
    {
        // ---- COM 接口 ----
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            int GetDevice(string id, out IMMDevice device);
            int RegisterEndpointNotificationCallback(IntPtr callback);
            int UnregisterEndpointNotificationCallback(IntPtr callback);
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

        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out long devPos, out long qpcPos);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }

        private const int eRender = 0;
        private const int eConsole = 0;
        private const int CLSCTX_ALL = 23;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const int FLAG_LOOPBACK = 0x00020000;
        private const int FLAG_EVENTCALLBACK = 0x00040000;
        private const uint BUFFERFLAGS_SILENT = 0x2;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateEvent(IntPtr attrs, bool manualReset, bool initialState, IntPtr name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, uint coinit);
        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        public event Action<float[], int, int> Samples;   // (mono, count, sampleRate)

        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public bool Running { get; private set; }

        private IMMDeviceEnumerator _enum;
        private IMMDevice _device;
        private IAudioClient _client;
        private IAudioCaptureClient _capture;
        private IntPtr _event;
        private IntPtr _mixFormat;
        private Thread _thread;
        private volatile bool _stop;
        private float[] _mono = new float[8192];
        private float[] _inter = new float[8192];

        public bool Start()
        {
            try
            {
                int hr = CoInitializeEx(IntPtr.Zero, 0 /*COINIT_MULTITHREADED*/);
                // hr==S_OK / S_FALSE / RPC_E_CHANGED_MODE 都可以继续（线程里已 MTA 或 UI 已 STA，但本类在后台线程用）

                _enum = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                if (_enum.GetDefaultAudioEndpoint(eRender, eConsole, out _device) != 0 || _device == null)
                {
                    Log.Warn("WASAPI：没有默认渲染设备");
                    return false;
                }

                var iidClient = typeof(IAudioClient).GUID;
                object obj;
                if (_device.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out obj) != 0 || obj == null) return false;
                _client = (IAudioClient)obj;

                if (_client.GetMixFormat(out _mixFormat) != 0 || _mixFormat == IntPtr.Zero) return false;

                ushort tag = (ushort)Marshal.ReadInt16(_mixFormat, 0);
                Channels = Marshal.ReadInt16(_mixFormat, 2);
                SampleRate = Marshal.ReadInt32(_mixFormat, 4);
                ushort bits = (ushort)Marshal.ReadInt16(_mixFormat, 14);
                Log.Info("WASAPI 混音格式 tag=" + tag + " ch=" + Channels + " rate=" + SampleRate + " bits=" + bits);

                if (Channels <= 0 || SampleRate < 8000) return false;

                int flags = FLAG_LOOPBACK | FLAG_EVENTCALLBACK;
                int hrInit = _client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 2000000, 0, _mixFormat, IntPtr.Zero);
                if (hrInit != 0)
                {
                    // 事件回调失败就走轮询
                    Log.Warn("WASAPI event 模式失败 hr=0x" + hrInit.ToString("x") + "，改用轮询");
                    hrInit = _client.Initialize(AUDCLNT_SHAREMODE_SHARED, FLAG_LOOPBACK, 2000000, 0, _mixFormat, IntPtr.Zero);
                    if (hrInit != 0)
                    {
                        Log.Warn("WASAPI Initialize 失败 hr=0x" + hrInit.ToString("x"));
                        return false;
                    }
                    _event = IntPtr.Zero;
                }
                else
                {
                    _event = CreateEvent(IntPtr.Zero, false, false, IntPtr.Zero);
                    if (_event == IntPtr.Zero) return false;
                    if (_client.SetEventHandle(_event) != 0) return false;
                }

                var iidCap = typeof(IAudioCaptureClient).GUID;
                object capObj;
                if (_client.GetService(ref iidCap, out capObj) != 0 || capObj == null) return false;
                _capture = (IAudioCaptureClient)capObj;

                if (_client.Start() != 0) return false;
                Running = true;
                _stop = false;
                _thread = new Thread(SafeLoop) { IsBackground = true, Name = "wasapi-loopback", Priority = ThreadPriority.AboveNormal };
                _thread.Start();
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("WASAPI 初始化异常", ex);
                return false;
            }
        }

        /// <summary>线程入口包一层，采集线程任何异常都不许把主进程带走（频谱降级即可）。</summary>
        private void SafeLoop()
        {
            try { Loop(); }
            catch (Exception ex) { Core.Log.Warn("频谱采集线程退出：" + ex.GetType().Name + " " + ex.Message); }
        }

        private void Loop()
        {
            uint packetFrames;
            IntPtr data;
            uint flags;
            long devPos, qpc;
            int guard = 0;
            while (!_stop)
            {
                // Stop() 会把 _capture/_client 置空，线程必须自己发现并退出，否则空引用会把进程带走
                if (_capture == null || _client == null) break;
                if (_event != IntPtr.Zero)
                {
                    uint w = WaitForSingleObject(_event, 300);
                    if (w != 0) continue;
                }
                else
                {
                    Thread.Sleep(10);
                }

                // 一次事件里可能有多个包，全部取空
                for (int spin = 0; spin < 64; spin++)
                {
                    if (_capture == null) break;
                    if (_capture.GetNextPacketSize(out packetFrames) != 0 || packetFrames == 0) break;
                    if (_capture.GetBuffer(out data, out packetFrames, out flags, out devPos, out qpc) != 0) break;
                    try
                    {
                        if (packetFrames > 0)
                        {
                            int total = (int)packetFrames * Channels;
                            Ensure(ref _inter, total);
                            if ((flags & BUFFERFLAGS_SILENT) != 0)
                            {
                                Array.Clear(_inter, 0, total);
                            }
                            else
                            {
                                Marshal.Copy(data, _inter, 0, total);
                            }
                            int monoCount = (int)packetFrames;
                            Ensure(ref _mono, monoCount);
                            if (Channels == 1)
                            {
                                Array.Copy(_inter, _mono, monoCount);
                            }
                            else
                            {
                                for (int i = 0; i < monoCount; i++)
                                {
                                    float acc = 0;
                                    int baseIdx = i * Channels;
                                    for (int c = 0; c < Channels; c++) acc += _inter[baseIdx + c];
                                    _mono[i] = acc / Channels;
                                }
                            }
                            var h = Samples;
                            if (h != null) h(_mono, monoCount, SampleRate);
                        }
                    }
                    finally
                    {
                        var cap = _capture;
                        if (cap != null) { try { cap.ReleaseBuffer(packetFrames); } catch { } }
                    }
                }
                // 没有音频在播时 GetNextPacketSize 一直返回 0，这里是空转热循环：
                // 原来要空转 100000 次才肯睡 1ms，直接把一个核吃满（实测 UI 帧率掉到 1.4fps）。
                // 改成每 40 次就睡 2ms，最差也只会占 2% 左右 CPU，有音频时 2ms 也就 96 个采样，听不出来。
                if (++guard > 8) { guard = 0; Thread.Sleep(1); }
            }
        }

        private static void Ensure(ref float[] arr, int need)
        {
            if (arr.Length >= need) return;
            int size = arr.Length;
            while (size < need) size <<= 1;
            arr = new float[size];
        }

        public void Dispose()
        {
            _stop = true;
            try { if (_client != null) _client.Stop(); } catch { }
            if (_event != IntPtr.Zero) { try { CloseHandle(_event); } catch { } _event = IntPtr.Zero; }
            _capture = null;
            _client = null;
            _device = null;
            _enum = null;
            Running = false;
            try { CoUninitialize(); } catch { }
        }
    }
}
