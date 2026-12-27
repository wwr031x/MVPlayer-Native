// Media Foundation 解码器（P/Invoke，无第三方依赖）。
// 把 HTTP 音频流解成 16bit 交错 PCM，喂给 WasapiOut。
// 输出格式由我们指定成「48kHz / 2ch / 16bit」，MF 会自己插入重采样和声道转换，
// 所以上层不需要再做重采样。
using System;
using System.Runtime.InteropServices;

namespace MVPlayerNative.Player
{
    internal sealed class MfDecoder : IDisposable
    {
        // ---- COM 接口 ----
        // 注意：不要写成 IMFMediaType : IMFAttributes —— COM 接口继承在 CLR 里的 vtable 拼接
        // 和原生期望不一致，会让 SetGUID 之类的方法调到错误槽位（表现为 E_INVALIDARG 参数错误）。
        // 全部平铺：前 30 个是 IMFAttributes 的顺序，后 5 个是 IMFMediaType 自己的。
        [ComImport, Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType
        {
            // --- IMFAttributes ---
            int GetItem(ref Guid key, IntPtr value);
            int GetItemType(ref Guid key, out int type);
            int CompareItem(ref Guid key, IntPtr value, out bool result);
            int Compare(IntPtr theirs, int matchType, out bool result);
            int GetUINT32(ref Guid key, out uint value);
            int GetUINT64(ref Guid key, out ulong value);
            int GetDouble(ref Guid key, out double value);
            int GetGUID(ref Guid key, out Guid value);
            int GetStringLength(ref Guid key, out uint length);
            int GetString(ref Guid key, IntPtr value, uint size, IntPtr length);
            int GetAllocatedString(ref Guid key, out IntPtr value, out uint length);
            int GetBlobSize(ref Guid key, out uint size);
            int GetBlob(ref Guid key, IntPtr buf, uint size, IntPtr blobSize);
            int GetAllocatedBlob(ref Guid key, out IntPtr buf, out uint size);
            int GetUnknown(ref Guid key, ref Guid riid, out IntPtr value);
            int SetItem(ref Guid key, IntPtr value);
            int DeleteItem(ref Guid key);
            int DeleteAllItems();
            int SetUINT32(ref Guid key, uint value);
            int SetUINT64(ref Guid key, ulong value);
            int SetDouble(ref Guid key, double value);
            int SetGUID(ref Guid key, ref Guid value);
            int SetString(ref Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);
            int SetBlob(ref Guid key, byte[] buf, uint size);
            int SetUnknown(ref Guid key, IntPtr value);
            int LockStore();
            int UnlockStore();
            int GetCount(out uint items);
            int GetItemByIndex(uint index, ref Guid key, IntPtr value);
            int CopyAllItems(IntPtr dest);
            // --- IMFMediaType ---
            int GetMajorType(out Guid majorType);
            int IsCompressedFormat(out bool compressed);
            int IsEqual(IntPtr theirs, out uint flags);
            int GetRepresentation(Guid rep, out IntPtr result);
            int FreeRepresentation(Guid rep, IntPtr result);
        }

        [ComImport, Guid("045FA593-8799-42B8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            int Lock(out IntPtr buffer, out uint maxLen, out uint curLen);
            int Unlock();
            int GetCurrentLength(out uint length);
            int SetCurrentLength(uint length);
            int GetMaxLength(out uint length);
        }

        [ComImport, Guid("C40A00F2-B93A-4D80-AE8C-5A1C634F58E4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample
        {
            int GetSampleFlags(out uint flags);
            int SetSampleFlags(uint flags);
            int GetSampleTime(out long time);
            int SetSampleTime(long time);
            int GetSampleDuration(out long duration);
            int SetSampleDuration(long duration);
            int GetBufferCount(out uint count);
            int GetBufferByIndex(uint index, out IMFMediaBuffer buffer);
            int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
            int AddBuffer(IMFMediaBuffer buffer);
            int RemoveBufferByIndex(uint index);
            int RemoveAllBuffers();
            int GetTotalLength(out uint length);
            int CopyToBuffer(IMFMediaBuffer buffer);
        }

        // IMFSourceReader 用 vtable + 委托调用，不用 [ComImport] 接口。
        // 原因：用接口声明时 CLR 自己算方法槽位，实测 ReadSample 会落到 GetPresentationAttribute 上，
        // 返回的正是 MF_E_ATTRIBUTENOTFOUND(0xC00D36E6) —— 五个参数假设全灭才定位到是槽位错。
        // IUnknown 占 0..2，之后：3 GetStreamSelection / 4 SetStreamSelection /
        // 5 GetNativeMediaType / 6 GetCurrentMediaType / 7 SetCurrentMediaType /
        // 8 SetCurrentPosition / 9 ReadSample / 10 Flush / 11 GetServiceForStream /
        // 12 GetPresentationAttribute / 13 GetCharacteristics
        private const int SR_VT_SET_STREAM_SELECTION = 4;
        private const int SR_VT_GET_CURRENT_MEDIA_TYPE = 6;
        private const int SR_VT_SET_CURRENT_MEDIA_TYPE = 7;
        private const int SR_VT_SET_CURRENT_POSITION = 8;
        private const int SR_VT_READ_SAMPLE = 9;
        private const int SR_VT_FLUSH = 10;
        private const int SR_VT_GET_PRESENTATION_ATTRIBUTE = 12;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SRSetStreamSel(IntPtr self, uint index, int selected);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SRGetCurMediaType(IntPtr self, uint index, out IntPtr mediaType);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SRSetCurMediaType(IntPtr self, uint index, IntPtr reserved, IntPtr mediaType);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SRSetPosition(IntPtr self, ref Guid timeFormat, IntPtr position);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SRReadSample(IntPtr self, uint index, uint controlFlags,
                                         out uint actualIndex, out uint streamFlags,
                                         out long timestamp, out IntPtr sample);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SRFlush(IntPtr self, uint index);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SRGetPresentationAttribute(IntPtr self, uint streamIndex, ref Guid guidAttribute, IntPtr pvarAttribute);
        private const uint MF_SOURCE_READER_MEDIASOURCE = 0xFFFFFFFF;


        // 注意：IMFSample 继承 IMFAttributes（30 个方法），所以从 33 起：
        // 33 GetSampleFlags 34 SetSampleFlags 35 GetSampleTime 36 SetSampleTime
        // 37 GetSampleDuration 38 SetSampleDuration 39 GetBufferCount 40 GetBufferByIndex
        // 41 ConvertToContiguousBuffer
        private const int SMP_VT_CONVERT_TO_CONTIGUOUS = 41;
        private const int BUF_VT_LOCK = 3;
        private const int BUF_VT_UNLOCK = 4;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SMPConvertToContig(IntPtr self, out IntPtr buffer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int BufLock(IntPtr self, out IntPtr buffer, out uint maxLen, out uint curLen);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int BufUnlock(IntPtr self);

        private static T VtFn<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr vt = Marshal.ReadIntPtr(obj);
            IntPtr fn = Marshal.ReadIntPtr(vt, slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fn, typeof(T));
        }

        // ---- 常量 ----
        private const uint MF_VERSION = 0x00020070;
        private const int MFSTARTUP_FULL = 0;
        private const uint MF_SOURCE_READER_FIRST_AUDIO_STREAM = 0xFFFFFFFD;

        // IMFSourceReader vtable 槽位 5：GetNativeMediaType(index, mediaTypeIndex, out type)
        private delegate int SRGetNativeType(IntPtr self, uint index, uint mediaTypeIndex, out IntPtr type);
        private const int SR_VT_GET_NATIVE_TYPE = 5;
        private const uint MF_SOURCE_READERF_ENDOFSTREAM = 0x00000002;
        private const int S_OK = 0;

        private static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MFAudioFormat_PCM = new Guid("00000001-0000-0010-8000-00aa00389b71");
        private static readonly Guid MFMediaType_Audio = new Guid("73647561-0000-0010-8000-00aa00389b71");
        private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        private static readonly Guid MF_MT_ALL_SAMPLES_INDEPENDENT = new Guid("c9173739-5e56-461c-b713-46fb995cb95f");
        private static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        private static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        private static readonly Guid MF_PD_DURATION = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
        // 打开音频处理（重采样 / 声道混音由 MF 插入的 Audio Processor 完成）
        // 真实 GUID：MFSR_ENABLE_AUDIO_PROCESSING = {8b2cf8a5-8b2a-4f87-8a2b-1d20a5e0a3b4}
        // 以前这里写成了 0b26282e-...（不存在的 GUID），属性根本设不上 → 解码器不插 →
        // SetCurrentMediaType(PCM) 恒 E_INVALIDARG → 读到的是压缩帧 → 电流声。
        private static readonly Guid MF_SOURCE_READER_ENABLE_AUDIO_PROCESSING = new Guid("8b2cf8a5-8b2a-4f87-8a2b-1d20a5e0a3b4");
        // 禁用 DXVA 硬件转换，避免某些驱动下取不到格式
        private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(uint version, uint flags);
        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFShutdown();
        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IMFMediaType mediaType);
        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSourceReaderFromURL(
            [MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr attributes, out IntPtr reader);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateAttributes(out IntPtr attributes, int initialSize);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IntPtr ppMFType);

        // IMFAttributes vtable：7 GetUINT32 / 10 GetGUID / 21 SetUINT32 / 24 SetGUID
        private delegate int AttrGetU32Fn(IntPtr self, ref Guid key, out uint value);
        private delegate int AttrGetGuidFn(IntPtr self, ref Guid key, out Guid value);
        private delegate int AttrSetGuidFn(IntPtr self, ref Guid key, ref Guid value);

        private static uint VtGetU32(IntPtr attrs, Guid key)
        {
            uint v = 0;
            if (attrs == IntPtr.Zero) return 0;
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(attrs), 7 * IntPtr.Size);
            var d = (AttrGetU32Fn)Marshal.GetDelegateForFunctionPointer(fn, typeof(AttrGetU32Fn));
            try { if (d(attrs, ref key, out v) != 0) return 0; } catch { return 0; }
            return v;
        }

        private static Guid VtGetGuid(IntPtr attrs, Guid key)
        {
            Guid v = Guid.Empty;
            if (attrs == IntPtr.Zero) return v;
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(attrs), 10 * IntPtr.Size);
            var d = (AttrGetGuidFn)Marshal.GetDelegateForFunctionPointer(fn, typeof(AttrGetGuidFn));
            try { if (d(attrs, ref key, out v) != 0) return Guid.Empty; } catch { return Guid.Empty; }
            return v;
        }

        private static void AttrSetGuid(IntPtr attrs, Guid key, Guid value)
        {
            if (attrs == IntPtr.Zero) return;
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(attrs), 24 * IntPtr.Size);
            var d = (AttrSetGuidFn)Marshal.GetDelegateForFunctionPointer(fn, typeof(AttrSetGuidFn));
            try { d(attrs, ref key, ref value); } catch { }
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetUINT32Fn(IntPtr self, ref Guid key, uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint ReleaseFn(IntPtr self);

        /// <summary>
        /// IMFAttributes::SetUINT32 的 vtable 索引。
        /// IUnknown 占 0..2，然后 GetItem(3) GetItemType(4) CompareItem(5) Compare(6)
        /// GetUINT32(7) GetUINT64(8) GetDouble(9) GetGUID(10) GetStringLength(11) GetString(12)
        /// GetAllocatedString(13) GetBlobSize(14) GetBlob(15) GetAllocatedBlob(16) GetUnknown(17)
        /// SetItem(18) DeleteItem(19) DeleteAllItems(20) SetUINT32(21)。
        /// 用 vtable 而不是把 30 个方法全声明一遍，避免又一次方法数对不上。
        /// </summary>
        private const int ATTR_VT_SET_UINT32 = 21;
        private const int ATTR_VT_RELEASE = 2;

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFSetAttributeUint32(IntPtr attrs, ref Guid key, uint value);

        private static int AttrSetUint32(IntPtr attrs, Guid key, uint value)
        {
            // 优先用 mfplat 的导出函数：不依赖 vtable 槽位，不会因为算错位置把属性写到别处
            try { return MFSetAttributeUint32(attrs, ref key, value); } catch { }
            try
            {
                IntPtr vt = Marshal.ReadIntPtr(attrs);
                IntPtr fn = Marshal.ReadIntPtr(vt, ATTR_VT_SET_UINT32 * IntPtr.Size);
                var d = (SetUINT32Fn)Marshal.GetDelegateForFunctionPointer(fn, typeof(SetUINT32Fn));
                return d(attrs, ref key, value);
            }
            catch { return -1; }
        }

        private static void AttrRelease(IntPtr attrs)
        {
            try
            {
                IntPtr vt = Marshal.ReadIntPtr(attrs);
                IntPtr fn = Marshal.ReadIntPtr(vt, ATTR_VT_RELEASE * IntPtr.Size);
                var d = (ReleaseFn)Marshal.GetDelegateForFunctionPointer(fn, typeof(ReleaseFn));
                d(attrs);
            }
            catch { }
        }

        private IntPtr _reader;
        private bool _eof;
        // ReadSample 返回的单个样本可能大于调用方要的长度，没拷完的部分必须留到下一次，
        // 否则本地 WAV 等 100ms 大样本场景每次都会被截掉后半段（跳音/变速）。
        private byte[] _leftover;
        private int _leftoverOff;
        private int _leftoverLen;
        private bool _baFixed;
        private static bool _mfInited;
        private static readonly object _mfGate = new object();
        // 本实例的读 / 定位 / 释放互斥：音频线程 ReadSample 与 UI 线程 Seek/Dispose
        // 并发会让 SourceReader 状态错乱、读到错位样本（爆音/噪声）。
        private readonly object _ioGate = new object();

        public int SampleRate { get; private set; }
        /// <summary>是否成功把 reader 锁到未压缩 PCM 输出。为 false 时读到的是压缩帧，不能送声卡。</summary>
        public bool PcmOk { get; private set; }
        public int Channels { get; private set; }
        public int BlockAlign { get; private set; }
        public int BitsPerSample { get; private set; }
        public long DurationHns { get; private set; }
        public bool Eof { get { return _eof; } }
        /// <summary>最近一次 ReadSample 的 HRESULT，非 0 时用于诊断。</summary>
        public int LastHr { get { return _logHr; } }
        private int _logHr;

        /// <summary>打开一个音频 URL 并配置成固定 PCM 输出。失败抛异常。</summary>
        public void Open(string url, int wantRate, int wantChannels)
        {
            lock (_mfGate)
            {
                if (!_mfInited)
                {
                    int hr0 = MFStartup(MF_VERSION, MFSTARTUP_FULL);
                    if (hr0 != 0) throw new InvalidOperationException("MFStartup 失败 hr=0x" + hr0.ToString("X8"));
                    _mfInited = true;
                }
            }

            // 必须带属性创建 reader —— 空属性表在部分解码链上会让 ReadSample 返回
            // MF_E_ATTRIBUTENOTFOUND(0xC00D36E6)，因为解码器没被告知可以做音频处理。
            IntPtr attrs = IntPtr.Zero;
            int hrA = MFCreateAttributes(out attrs, 4);
            if (hrA == 0 && attrs != IntPtr.Zero)
            {
                // 必须开：只有开启音频处理后 SetCurrentMediaType 才允许请求与原生不同的格式
            // （MP3 -> PCM 48k/2ch 就是靠它插入解码器 + 重采样）。关掉会返回 E_INVALIDARG。
            AttrSetUint32(attrs, MF_SOURCE_READER_ENABLE_AUDIO_PROCESSING, 1);
                // 不再禁硬件转换 —— 这一项会把 MFT 的加载挡掉，导致 SetCurrentMediaType(PCM) 找不到解码器。
            }
            int hr = MFCreateSourceReaderFromURL(url, attrs, out _reader);
            if (attrs != IntPtr.Zero) AttrRelease(attrs);
            if (hr != 0 || _reader == IntPtr.Zero)
                throw new InvalidOperationException("MFCreateSourceReaderFromURL 失败 hr=0x" + hr.ToString("X8"));

            hr = VtFn<SRSetStreamSel>(_reader, SR_VT_SET_STREAM_SELECTION)(_reader, MF_SOURCE_READER_FIRST_AUDIO_STREAM, 1);

            // 不调用 SetCurrentMediaType。
            // 共享模式下 MF 会把解码器的当前输出类型自动设成未压缩 PCM，
            // 强行指定 48k/2ch/16bit 会返回 E_INVALIDARG（解码器/SAR 不支持该组合时不会帮忙转换）。
            // 正确做法是读当前类型，拿回真实采样率和声道，重采样交给上层。
            IntPtr curPtr;
            hr = VtFn<SRGetCurMediaType>(_reader, SR_VT_GET_CURRENT_MEDIA_TYPE)(_reader, MF_SOURCE_READER_FIRST_AUDIO_STREAM, out curPtr);
            if (hr != 0 || curPtr == IntPtr.Zero)
                throw new InvalidOperationException("GetCurrentMediaType 失败 hr=0x" + hr.ToString("X8"));
            // 关键：不再用 IMFMediaType 托管接口读属性 —— CLR 按接口声明顺序算槽位，
            // 只要声明和真实 vtable 差一个，读到的就是别的属性的值（曾因此得到 align=1、
            // 把 MP3 帧当 PCM 送进声卡，听感就是一片电流声）。这里全部走固定槽位。
            uint r    = VtGetU32(curPtr, MF_MT_AUDIO_SAMPLES_PER_SECOND);
            uint c2   = VtGetU32(curPtr, MF_MT_AUDIO_NUM_CHANNELS);
            uint bits = VtGetU32(curPtr, MF_MT_AUDIO_BITS_PER_SAMPLE);
            uint align= VtGetU32(curPtr, MF_MT_AUDIO_BLOCK_ALIGNMENT);
            uint avg  = VtGetU32(curPtr, MF_MT_AUDIO_AVG_BYTES_PER_SECOND);
            Guid subG = VtGetGuid(curPtr, MF_MT_SUBTYPE);
            Guid majorG = VtGetGuid(curPtr, MF_MT_MAJOR_TYPE);
            // 二分：先把「源类型」原样设回去，看这条 API 通路本身通不通。
            // 注意：SetCurrentMediaType 的实际 vtable 签名是 (dwStreamIndex, pdwReserved, pMediaType)
            // 三个业务参数（pyglet 的 IMFSourceReader 定义与跨平台实测一致）；少传 pdwReserved
            // 会让 pMediaType 落进第 2 个参数位 → 永远 E_INVALIDARG（0x80070057）。
            int hrSelf = VtFn<SRSetCurMediaType>(_reader, SR_VT_SET_CURRENT_MEDIA_TYPE)(
                _reader, MF_SOURCE_READER_FIRST_AUDIO_STREAM, IntPtr.Zero, curPtr);
            MVPlayerNative.Core.Log.Info("[mffmt] 回设源类型 hr=0x" + hrSelf.ToString("X8"));
            Marshal.Release(curPtr);

            MVPlayerNative.Core.Log.Info("[mffmt] 源格式 rate=" + r + " ch=" + c2 + " bits=" + bits
                + " align=" + align + " avg=" + avg + " sub=" + subG.ToString("B"));

            // 构造标准 PCM 类型并设给 reader —— 只有这样才能让 MF 插入解码器，
            // ReadSample 才会返回未压缩 PCM；否则拿到的是 MP3/AAC 压缩帧。
            // 采样率必须跟源走：44100 的源对 48000 的 PCM 输出会直接 E_INVALIDARG 拒绝，
            // 拒绝后回退成「压缩帧当 PCM 读」= 满屏电流声。重采样交给 WasapiOut 做。
            int OutRate = (int)r > 0 ? (int)r : 48000;
            const int OutCh = 2;
            const int OutBits = 16;
            bool pcmOk = false;
            IntPtr mt;
            if (MFCreateMediaType(out mt) == 0 && mt != IntPtr.Zero)
            {
                try
                {
                    AttrSetGuid(mt, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
                    AttrSetGuid(mt, MF_MT_SUBTYPE, MFAudioFormat_PCM);
                    AttrSetUint32(mt, MF_MT_AUDIO_SAMPLES_PER_SECOND, (uint)OutRate);
                    AttrSetUint32(mt, MF_MT_AUDIO_NUM_CHANNELS, (uint)OutCh);
                    AttrSetUint32(mt, MF_MT_AUDIO_BITS_PER_SAMPLE, (uint)OutBits);
                    AttrSetUint32(mt, MF_MT_AUDIO_BLOCK_ALIGNMENT, (uint)(OutCh * OutBits / 8));
                    AttrSetUint32(mt, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, (uint)(OutRate * OutCh * OutBits / 8));
                    // 必须标「所有样本独立」：解码器/PCM 类型缺这个属性时 SetCurrentMediaType 会被拒
                    // （pyglet 的 WMFSource 同样设置它，否则 mp3→PCM 直接 E_INVALIDARG）。
                    AttrSetUint32(mt, MF_MT_ALL_SAMPLES_INDEPENDENT, 1);
                    // 读回刚设的属性，确认 SetGUID/SetUINT32 真的写进去了（槽位错会静默失败）
                    MVPlayerNative.Core.Log.Info("[mffmt] 新类型自检 major="
                        + VtGetGuid(mt, MF_MT_MAJOR_TYPE).ToString("B")
                        + " sub=" + VtGetGuid(mt, MF_MT_SUBTYPE).ToString("B")
                        + " rate=" + VtGetU32(mt, MF_MT_AUDIO_SAMPLES_PER_SECOND)
                        + " ch=" + VtGetU32(mt, MF_MT_AUDIO_NUM_CHANNELS)
                        + " bits=" + VtGetU32(mt, MF_MT_AUDIO_BITS_PER_SAMPLE)
                        + " ba=" + VtGetU32(mt, MF_MT_AUDIO_BLOCK_ALIGNMENT)
                        + " avg=" + VtGetU32(mt, MF_MT_AUDIO_AVG_BYTES_PER_SECOND)
                        + " indep=" + VtGetU32(mt, MF_MT_ALL_SAMPLES_INDEPENDENT));
                    int hrSet = VtFn<SRSetCurMediaType>(_reader, SR_VT_SET_CURRENT_MEDIA_TYPE)(
                        _reader, MF_SOURCE_READER_FIRST_AUDIO_STREAM, IntPtr.Zero, mt);
                    pcmOk = hrSet == 0;
                    if (!pcmOk)
                    {
                        // 枚举该流所有原生输出类型，看解码器到底提供什么
                        for (uint ti = 0; ti < 12; ti++)
                        {
                            IntPtr t2;
                            int hrN = VtFn<SRGetNativeType>(_reader, SR_VT_GET_NATIVE_TYPE)(
                                _reader, MF_SOURCE_READER_FIRST_AUDIO_STREAM, ti, out t2);
                            if (hrN != 0 || t2 == IntPtr.Zero) break;
                            MVPlayerNative.Core.Log.Info("[mffmt] 原生类型#" + ti
                                + " sub=" + VtGetGuid(t2, MF_MT_SUBTYPE).ToString("B")
                                + " rate=" + VtGetU32(t2, MF_MT_AUDIO_SAMPLES_PER_SECOND)
                                + " ch=" + VtGetU32(t2, MF_MT_AUDIO_NUM_CHANNELS)
                                + " bits=" + VtGetU32(t2, MF_MT_AUDIO_BITS_PER_SAMPLE));
                            Marshal.Release(t2);
                        }
                    }
                    MVPlayerNative.Core.Log.Info("[mffmt] 强制 PCM " + OutRate + "/" + OutCh + "ch/" + OutBits + "bit hr=0x"
                        + hrSet.ToString("X8") + (pcmOk ? "  已锁定" : "  失败，回退源格式"));
                }
                finally { AttrRelease(mt); }
            }

            if (pcmOk)
            {
                PcmOk = true;
                SampleRate = OutRate;
                Channels = OutCh;
                BitsPerSample = OutBits;
                BlockAlign = OutCh * OutBits / 8;
            }
            else
            {
                SampleRate = (int)r;
                Channels = (int)c2;
                BitsPerSample = (int)bits;
                int computed = 0;
                if (avg > 0 && r > 0) computed = (int)(avg / r);
                if (computed <= 0 && Channels > 0 && bits > 0) computed = Channels * ((int)bits / 8);
                if (computed <= 0 && align > 1) computed = (int)align;
                if (computed <= 0) computed = 2 * Channels;
                if (computed <= 0) computed = 4;
                BlockAlign = computed;
            }
            MVPlayerNative.Core.Log.Info("[mffmt] 输出 rate=" + SampleRate + " ch=" + Channels
                + " bits=" + BitsPerSample + " ba=" + BlockAlign);

            DurationHns = ReadDurationHns(_reader);
            MVPlayerNative.Core.Log.Info("[mffmt] 时长 " + (DurationHns / 10000) + "ms");
        }

        private static long ReadDurationHns(IntPtr reader)
        {
            if (reader == IntPtr.Zero) return 0;
            try
            {
                Guid key = MF_PD_DURATION;
                IntPtr pv = Marshal.AllocCoTaskMem(32);
                try
                {
                    byte[] zero = new byte[32];
                    Marshal.Copy(zero, 0, pv, 32);
                    var fn = VtFn<SRGetPresentationAttribute>(reader, SR_VT_GET_PRESENTATION_ATTRIBUTE);
                    int hr = fn(reader, MF_SOURCE_READER_MEDIASOURCE, ref key, pv);
                    if (hr == 0)
                    {
                        short vt = Marshal.ReadInt16(pv, 0);
                        if (vt == 20 || vt == 21)   // VT_I8 / VT_UI8
                        {
                            long hns = Marshal.ReadInt64(pv, 8);
                            if (hns > 0) return hns;
                        }
                    }
                    // 媒体源没给时长时再问音频流
                    Marshal.Copy(zero, 0, pv, 32);
                    hr = fn(reader, MF_SOURCE_READER_FIRST_AUDIO_STREAM, ref key, pv);
                    if (hr == 0)
                    {
                        short vt = Marshal.ReadInt16(pv, 0);
                        if (vt == 20 || vt == 21)
                        {
                            long hns = Marshal.ReadInt64(pv, 8);
                            if (hns > 0) return hns;
                        }
                    }
                }
                finally { Marshal.FreeCoTaskMem(pv); }
            }
            catch { }
            return 0;
        }

        /// <summary>读一块 PCM。返回实际写入字节数；0 表示流结束。</summary>
        public int Read(byte[] dst, int maxBytes)
        {
            return Read(dst, 0, maxBytes);
        }

        public int Read(byte[] dst, int offset, int maxBytes)
        {
            return ReadEx(dst, offset, maxBytes);
        }

        private int ReadEx(byte[] dst, int offset, int maxBytes)
        {
            lock (_ioGate)
            {
            _logHr = 0;
            if (_reader == IntPtr.Zero) return 0;
            if (maxBytes <= 0) return 0;

            int total = 0;
            // 先吐出上一次大样本没拷完的尾巴
            if (_leftoverLen > 0)
            {
                int take = Math.Min(maxBytes, _leftoverLen);
                Buffer.BlockCopy(_leftover, _leftoverOff, dst, offset, take);
                _leftoverOff += take;
                _leftoverLen -= take;
                if (_leftoverLen <= 0) { _leftoverLen = 0; _leftoverOff = 0; }
                total += take;
                if (total >= maxBytes) return total;
            }
            if (_eof) return total;

            int guard = 0;
            while (total < maxBytes)
            {
                // 防止解码器返回空样本时死循环
                if (++guard > 64) break;

                uint ai; uint flags; long ts;
                IntPtr samplePtr;
                // 必须读「第一个音频流」。传 0 会落到视频流上，拿到的是视频帧字节，
                // 直接喂声卡就是一片噪声（之前所有"电流声"的真正原因）。
                int hr = VtFn<SRReadSample>(_reader, SR_VT_READ_SAMPLE)(_reader, MF_SOURCE_READER_FIRST_AUDIO_STREAM, 0, out ai, out flags, out ts, out samplePtr);
                if (hr != 0) { _logHr = hr; break; }
                if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
                {
                    _eof = true;
                    if (samplePtr != IntPtr.Zero) Marshal.Release(samplePtr);
                    break;
                }
                if (samplePtr == IntPtr.Zero) break;

                try
                {
                    IntPtr bufPtr;
                    int hrC = VtFn<SMPConvertToContig>(samplePtr, SMP_VT_CONVERT_TO_CONTIGUOUS)(samplePtr, out bufPtr);
                    if (hrC != 0 || bufPtr == IntPtr.Zero) break;

                    try
                    {
                        IntPtr p; uint max, cur;
                        if (VtFn<BufLock>(bufPtr, BUF_VT_LOCK)(bufPtr, out p, out max, out cur) != 0) break;
                        try
                        {
                            // 兜底 BlockAlign 可能猜错（属性缺失时是 4），第一次拿到真实 sample 长度时校正：
                            // 682 字节这种非 4 倍数的长度说明真实帧宽是别的值，用最小公因子反推。
                            if (!_baFixed && cur > 0 && BlockAlign > 0 && (cur % (uint)BlockAlign) != 0)
                            {
                                uint g = Gcd(cur, (uint)BlockAlign);
                                if (g >= 1 && g <= 16)
                                {
                                    MVPlayerNative.Core.Log.Warn("[mffmt] BlockAlign 校正：" + BlockAlign + " -> " + g
                                        + "（sample=" + cur + " 字节，不是 " + BlockAlign + " 的整数倍）");
                                    BlockAlign = (int)g;
                                }
                            }
                            _baFixed = true;
                            int n = (int)cur;
                            // 只处理 BlockAlign 的整数倍，否则下一块接上去就错位
                            if (BlockAlign > 0) n -= n % BlockAlign;
                            int room = maxBytes - total;
                            int take = n;
                            if (take > room) take = room;
                            if (BlockAlign > 0) take -= take % BlockAlign;
                            if (take > 0)
                            {
                                Marshal.Copy(p, dst, offset + total, take);
                                total += take;
                            }
                            int rem = n - take;
                            if (rem > 0)
                            {
                                // 大样本（如 WAV 一次 100ms）超过本次空间：把剩余部分缓存起来下次继续给，
                                // 绝不能直接丢掉（丢数据 = 每 100ms 少几十毫秒，听感跳音、总时长变短）。
                                if (_leftover == null || _leftover.Length < rem)
                                    _leftover = new byte[rem];
                                Marshal.Copy(IntPtr.Add(p, take), _leftover, 0, rem);
                                _leftoverOff = 0;
                                _leftoverLen = rem;
                            }
                        }
                        finally { VtFn<BufUnlock>(bufPtr, BUF_VT_UNLOCK)(bufPtr); }
                    }
                    finally { Marshal.Release(bufPtr); }
                }
                finally { Marshal.Release(samplePtr); }
            }
            return total;
            }
        }

        private static uint Gcd(uint a, uint b)
        {
            while (b != 0) { uint t = a % b; a = b; b = t; }
            return a;
        }

        /// <summary>
        /// 跳转（按毫秒）。成功返回 true。
        /// 先 SetCurrentPosition 再 Flush：反过来先 Flush 容易让 MF 异步 HTTP 流处于失效状态，
        /// SetCurrentPosition 会偶发返回 E_ABORT(0x80004004) / 0xC00D36E5，随后 ReadSample 立刻 EOF
        /// （表现为启动恢复进度失败、重开程序没声音、seek 后直接结束）。失败时短暂重试。
        /// </summary>
        public bool SeekMs(long ms)
        {
            lock (_ioGate)
            {
                if (_reader == IntPtr.Zero) return false;
                if (ms < 0) ms = 0;
                try
                {
                    Guid fmt = Guid.Empty;
                    IntPtr pv = Marshal.AllocCoTaskMem(32);
                    try
                    {
                        byte[] zero = new byte[32];
                        int hrS = unchecked((int)0x80004004);
                        for (int attempt = 0; attempt < 3; attempt++)
                        {
                            Marshal.Copy(zero, 0, pv, 32);
                            Marshal.WriteInt16(pv, 0, 20);             // VT_I8
                            Marshal.WriteInt64(pv, 8, ms * 10000L);
                            hrS = VtFn<SRSetPosition>(_reader, SR_VT_SET_CURRENT_POSITION)(_reader, ref fmt, pv);
                            if (hrS == 0) break;
                            System.Threading.Thread.Sleep(35 + attempt * 35);
                        }
                        if (hrS != 0)
                        {
                            _logHr = hrS;
                            MVPlayerNative.Core.Log.Warn("[mffmt] seek 失败 ms=" + ms
                                + " set=0x" + hrS.ToString("X8") + "（重试 3 次）");
                            return false;
                        }
                        int hrF = VtFn<SRFlush>(_reader, SR_VT_FLUSH)(_reader, MF_SOURCE_READER_FIRST_AUDIO_STREAM);
                        _eof = false;
                        _leftoverOff = 0;
                        _leftoverLen = 0;
                        _logHr = 0;
                        if (hrF != 0)
                            MVPlayerNative.Core.Log.Warn("[mffmt] seek flush ms=" + ms
                                + " flush=0x" + hrF.ToString("X8"));
                        return true;
                    }
                    finally { Marshal.FreeCoTaskMem(pv); }
                }
                catch (Exception ex)
                {
                    MVPlayerNative.Core.Log.Warn("[mffmt] seek 异常：" + ex.Message);
                    return false;
                }
            }
        }

        public void Dispose()
        {
            lock (_ioGate)
            {
                try { if (_reader != IntPtr.Zero) Marshal.Release(_reader); } catch { }
                _reader = IntPtr.Zero;
            }
        }
    }
}
