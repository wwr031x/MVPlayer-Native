// 视频背景解码后端（兜底）：Media Foundation 手动驱动解码 MFT。
//
// 背景：这台机器上 IMFSourceReader 的 SetCurrentMediaType 对任何非源格式都返回
//   E_INVALIDARG（见 docs 里的排查记录），即 SAR 只解封装、不肯插入解码/转换 MFT。
//   但"设成源类型本身"是成功的，所以这里只让 SAR 出压缩 sample，解码器自己建：
//     SAR(native H264 sample) -> CLSID_CMSH264DecoderMFT -> NV12 -> 手写下采样 -> RGB24
//
// 局限：系统只注册了 H.264 解码 MFT（62CE7E72-...），没有 HEVC 的。
//   HEVC 视频走这条路会在 Open 里直接返回 false，交给 FfmpegVideoDecoder。
//
// 项目没开 /unsafe，像素搬运一律走 Marshal.Copy。
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace MVPlayerNative.Player
{
    internal sealed class MfVideoDecoder : IDisposable
    {
        private const uint MF_VERSION = 0x00020070;
        private const uint MFSTARTUP_FULL = 0;
        private const uint MF_SOURCE_READER_FIRST_VIDEO_STREAM = 0xFFFFFFFC;
        private const uint MF_SOURCE_READERF_ENDOFSTREAM = 0x00000002;
        private const int MF_E_TRANSFORM_NEED_MORE_INPUT = unchecked((int)0xC00D6D72);
        private const int MF_E_TRANSFORM_STREAM_CHANGE = unchecked((int)0xC00D6D61);
        private const int MF_E_NOTACCEPTING = unchecked((int)0xC00D36B5);
        private const int MFT_MESSAGE_NOTIFY_BEGIN_STREAMING = 0x10000000;
        private const int MFT_MESSAGE_NOTIFY_START_OF_STREAM = 0x00000008;
        private const uint MFT_OUTPUT_STREAM_PROVIDES_SAMPLES = 0x00000100;

        private static readonly Guid K_SUB = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid K_FSIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid K_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        private static readonly Guid F_RGB32 = new Guid("00000016-0000-0010-8000-00aa00389b71");
        private static readonly Guid F_NV12 = new Guid("3231564E-0000-0010-8000-00AA00389B71");
        private static readonly Guid F_YUY2 = new Guid("32595559-0000-0010-8000-00aa00389b71");
        private static readonly Guid F_H264 = new Guid("34363248-0000-0010-8000-00aa00389b71");
        private static readonly Guid IID_IMFTransform = new Guid("bf94c121-5b05-4e6f-8000-ba598961414d");
        private static readonly Guid CLSID_H264DEC = new Guid("62CE7E72-4C71-4D20-B15D-452831A87D9D");

        [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFStartup(uint version, uint flags);
        [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFShutdown();
        [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFCreateSample(out IntPtr pp);
        [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFCreateMemoryBuffer(uint maxLen, out IntPtr pp);
        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr attributes, out IntPtr reader);
        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint ctx, ref Guid iid, out IntPtr ppv);
        [DllImport("ole32.dll", ExactSpelling = true)] private static extern int CoInitializeEx(IntPtr p, uint f);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint D_Release(IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_SetStreamSelection(IntPtr s, uint idx, int sel);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_GetCurMediaType(IntPtr s, uint idx, out IntPtr mt);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_ReadSample(IntPtr s, uint idx, uint flags, out uint actualIdx, out uint streamFlags, out long ts, out IntPtr sample);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_SetPosition(IntPtr s, ref Guid timeFormat, IntPtr position);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_SampleToBuffer(IntPtr s, out IntPtr buffer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_BufLock(IntPtr s, out IntPtr buffer, out uint maxLen, out uint curLen);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_BufUnlock(IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_GetGuid(IntPtr s, ref Guid key, out Guid value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_GetU64(IntPtr s, ref Guid key, out ulong value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_GetU32(IntPtr s, ref Guid key, out uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_TfGetOutputStreamInfo(IntPtr s, uint id, out MFT_OUTPUT_STREAM_INFO info);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_TfGetOutputAvailableType(IntPtr s, uint id, uint idx, out IntPtr mt);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_TfSetInputType(IntPtr s, uint id, IntPtr mt, uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_TfSetOutputType(IntPtr s, uint id, IntPtr mt, uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_TfProcessMessage(IntPtr s, int msg, IntPtr param);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_TfProcessInput(IntPtr s, uint id, IntPtr sample, uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_TfProcessOutput(IntPtr s, uint flags, uint count, IntPtr buffers, out uint status);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int D_SampleAddBuffer(IntPtr s, IntPtr buf);

        [StructLayout(LayoutKind.Sequential)]
        private struct MFT_OUTPUT_STREAM_INFO { public uint dwFlags; public uint cbSize; public uint cbAlignment; }

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        private struct MFT_OUTPUT_DATA_BUFFER { public uint dwStreamID; public IntPtr pSample; public uint dwStatus; public IntPtr pEvents; }

        private static T Vt<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fn, typeof(T));
        }
        private static void Rel(IntPtr p)
        {
            if (p == IntPtr.Zero) return;
            try { Vt<D_Release>(p, 2)(p); } catch { }
        }
        private static Guid GetGuid(IntPtr o, Guid k)
        {
            Guid kk = k, v = Guid.Empty;
            try { if (Vt<D_GetGuid>(o, 10)(o, ref kk, out v) != 0) return Guid.Empty; } catch { return Guid.Empty; }
            return v;
        }
        private static ulong GetU64(IntPtr o, Guid k)
        {
            Guid kk = k; ulong v = 0;
            try { if (Vt<D_GetU64>(o, 8)(o, ref kk, out v) != 0) return 0; } catch { return 0; }
            return v;
        }
        private static uint GetU32(IntPtr o, Guid k)
        {
            Guid kk = k; uint v = 0;
            try { if (Vt<D_GetU32>(o, 7)(o, ref kk, out v) != 0) return 0; } catch { return 0; }
            return v;
        }

        // ---------------------------------------------------------------- 状态
        private IntPtr _reader;
        private IntPtr _tf;
        private IntPtr _inMt;
        private IntPtr _outMt;
        private MFT_OUTPUT_STREAM_INFO _osi;
        private Guid _outSub;
        private int _srcW, _srcH, _srcStride;
        private int _dstW, _dstH;
        private byte[] _rgb;
        private byte[] _yplane;
        private byte[] _uvplane;
        private bool _open;
        private bool _dead;
        private string _lastErr;
        private int _streamChanges;

        public string LastError { get { return _lastErr; } }
        public int Width { get { return _dstW; } }
        public int Height { get { return _dstH; } }
        public bool IsDead { get { return _dead; } }

        // ---------------------------------------------------------------- Open
        public bool Open(string path, int w, int h)
        {
            Close();
            if (string.IsNullOrEmpty(path)) { _lastErr = "路径为空"; return false; }
            if (w < 16) w = 320;
            if (h < 16) h = w * 9 / 16;
            _dstW = w; _dstH = h;
            _rgb = new byte[w * h * 3];

            try
            {
                CoInitializeEx(IntPtr.Zero, 0);
                int hr = MFStartup(MF_VERSION, MFSTARTUP_FULL);
                if (hr != 0) { _lastErr = "MFStartup 0x" + hr.ToString("X8"); return false; }

                hr = MFCreateSourceReaderFromURL(path, IntPtr.Zero, out _reader);
                if (hr != 0 || _reader == IntPtr.Zero) { _lastErr = "SAR 0x" + hr.ToString("X8"); return Fail(); }
                Vt<D_SetStreamSelection>(_reader, 4)(_reader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, 1);

                if (Vt<D_GetCurMediaType>(_reader, 6)(_reader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, out _inMt) != 0 || _inMt == IntPtr.Zero)
                { _lastErr = "读不到视频 native 类型"; return Fail(); }

                Guid native = GetGuid(_inMt, K_SUB);
                if (native != F_H264)
                {
                    // 系统没有对应解码 MFT（典型就是 HEVC）：交给 ffmpeg 后端
                    _lastErr = "无解码器 MFT";
                    return Fail();
                }

                Guid cid = CLSID_H264DEC;
                Guid iid = IID_IMFTransform;
                hr = CoCreateInstance(ref cid, IntPtr.Zero, 1, ref iid, out _tf);
                if (hr != 0 || _tf == IntPtr.Zero) { _lastErr = "解码器 MFT 创建失败 0x" + hr.ToString("X8"); return Fail(); }

                hr = Vt<D_TfSetInputType>(_tf, 15)(_tf, 0, _inMt, 0);
                if (hr != 0) { _lastErr = "SetInputType 0x" + hr.ToString("X8"); return Fail(); }

                if (!ChooseOutput()) { _lastErr = "没有可用输出类型"; return Fail(); }

                Vt<D_TfProcessMessage>(_tf, 23)(_tf, MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, IntPtr.Zero);
                Vt<D_TfProcessMessage>(_tf, 23)(_tf, MFT_MESSAGE_NOTIFY_START_OF_STREAM, IntPtr.Zero);

                _open = true;
                _dead = false;
                return true;
            }
            catch (Exception ex) { _lastErr = ex.Message; return Fail(); }
        }

        private bool Fail()
        {
            Close();
            _dead = true;
            return false;
        }

        /// <summary>选输出类型：RGB32 优先（省转换），否则第一个（H264 解码器实际是 NV12）。</summary>
        private bool ChooseOutput()
        {
            Guid pick = Guid.Empty;
            for (uint i = 0; ; i++)
            {
                IntPtr t;
                if (Vt<D_TfGetOutputAvailableType>(_tf, 14)(_tf, 0, i, out t) != 0 || t == IntPtr.Zero) break;
                Guid s = GetGuid(t, K_SUB);
                Rel(t);
                if (s == F_RGB32) { pick = s; break; }
                if (pick == Guid.Empty) pick = s;
            }
            if (pick == Guid.Empty) return false;

            for (uint i = 0; ; i++)
            {
                IntPtr t;
                if (Vt<D_TfGetOutputAvailableType>(_tf, 14)(_tf, 0, i, out t) != 0 || t == IntPtr.Zero) break;
                if (GetGuid(t, K_SUB) == pick)
                {
                    int h = Vt<D_TfSetOutputType>(_tf, 16)(_tf, 0, t, 0);
                    if (h == 0)
                    {
                        ulong fs = GetU64(t, K_FSIZE);
                        _srcW = (int)(fs >> 32);
                        _srcH = (int)(fs & 0xFFFFFFFF);
                        uint stride = GetU32(t, K_STRIDE);
                        if (stride == 0 || stride > 16384) stride = (uint)_srcW;
                        _srcStride = (int)stride;
                        Vt<D_TfGetOutputStreamInfo>(_tf, 7)(_tf, 0, out _osi);
                        _outSub = pick;
                        if (_outMt != IntPtr.Zero) Rel(_outMt);
                        _outMt = t;
                        if (_outSub == F_RGB32) { _yplane = null; _uvplane = null; }
                        else { _yplane = new byte[_srcStride * _srcH]; _uvplane = new byte[_srcStride * _srcH]; }
                        return true;
                    }
                }
                Rel(t);
            }
            return false;
        }

        // ---------------------------------------------------------------- Tick
        /// <summary>解码一帧并转成 dstW x dstH 的 24bpp Bitmap；暂时没有可出的帧返回 null。</summary>
        public Bitmap Tick()
        {
            if (!_open || _dead) return null;
            try
            {
                // 一个输入 sample 不一定马上产出一个输出帧（H.264 要等首个 IDR/GOP 积累），
                // 所以这一轮要多喂几个；上限 24 足够覆盖常见 B 帧延迟。
                for (int guard = 0; guard < 24; guard++)
                {
                    uint ai, sf; long ts; IntPtr smp;
                    int hr = Vt<D_ReadSample>(_reader, 9)(_reader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, 0, out ai, out sf, out ts, out smp);
                    if (hr != 0) { _dead = true; return null; }
                    if ((sf & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
                    {
                        if (smp != IntPtr.Zero) Rel(smp);
                        SeekToStart();
                        continue;
                    }
                    if (smp == IntPtr.Zero) continue;

                    int h2 = Vt<D_TfProcessInput>(_tf, 24)(_tf, 0, smp, 0);
                    if (h2 == MF_E_NOTACCEPTING) { Drain(); h2 = Vt<D_TfProcessInput>(_tf, 24)(_tf, 0, smp, 0); }
                    Rel(smp);
                    if (h2 != 0) { _dead = true; return null; }

                    Bitmap bmp = Drain();
                    if (bmp != null) return bmp;
                }
            }
            catch (Exception ex) { _lastErr = ex.Message; _dead = true; }
            return null;
        }

        private void SeekToStart()
        {
            try
            {
                Guid tf = new Guid("00000001-0000-0000-0000-000000000000"); // MF_TIME_FORMAT_100ns
                IntPtr pv = Marshal.AllocHGlobal(8);
                Marshal.WriteInt64(pv, 0);
                Vt<D_SetPosition>(_reader, 8)(_reader, ref tf, pv);
                Marshal.FreeHGlobal(pv);
            }
            catch { }
            try
            {
                if (_tf != IntPtr.Zero)
                {
                    Vt<D_TfProcessMessage>(_tf, 23)(_tf, MFT_MESSAGE_NOTIFY_START_OF_STREAM, IntPtr.Zero);
                }
            }
            catch { }
        }

        /// <summary>把解码器里所有可出的帧都抽出来，返回最后一帧的 Bitmap。</summary>
        private Bitmap Drain()
        {
            Bitmap last = null;
            for (int guard = 0; guard < 16; guard++)
            {
                bool own = (_osi.dwFlags & MFT_OUTPUT_STREAM_PROVIDES_SAMPLES) == 0;
                IntPtr sb = IntPtr.Zero, mb;
                if (own)
                {
                    if (MFCreateSample(out sb) != 0) break;
                    uint need = _osi.cbSize > 0 ? _osi.cbSize : (uint)(_srcW * _srcH * 2);
                    if (MFCreateMemoryBuffer(need, out mb) != 0) { Rel(sb); break; }
                    Vt<D_SampleAddBuffer>(sb, 42)(sb, mb);
                    Rel(mb);
                }
                IntPtr bufs = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(MFT_OUTPUT_DATA_BUFFER)));
                var odb = new MFT_OUTPUT_DATA_BUFFER();
                odb.dwStreamID = 0; odb.pSample = sb; odb.dwStatus = 0; odb.pEvents = IntPtr.Zero;
                Marshal.StructureToPtr(odb, bufs, false);
                uint st;
                int hr = Vt<D_TfProcessOutput>(_tf, 25)(_tf, 0, 1, bufs, out st);
                var odb2 = (MFT_OUTPUT_DATA_BUFFER)Marshal.PtrToStructure(bufs, typeof(MFT_OUTPUT_DATA_BUFFER));
                Marshal.FreeHGlobal(bufs);

                if (hr == MF_E_TRANSFORM_STREAM_CHANGE)
                {
                    _streamChanges++;
                    if (!ChooseOutput()) { _dead = true; return last; }
                    if (sb != IntPtr.Zero) Rel(sb);
                    continue;
                }
                if (hr == MF_E_TRANSFORM_NEED_MORE_INPUT) { if (sb != IntPtr.Zero) Rel(sb); return last; }
                if (hr != 0) { _dead = true; if (sb != IntPtr.Zero) Rel(sb); return last; }

                IntPtr outSmp = odb2.pSample;
                if (outSmp != IntPtr.Zero)
                {
                    IntPtr cont = IntPtr.Zero;
                    if (Vt<D_SampleToBuffer>(outSmp, 41)(outSmp, out cont) == 0 && cont != IntPtr.Zero)
                    {
                        IntPtr data; uint maxLen, curLen;
                        if (Vt<D_BufLock>(cont, 3)(cont, out data, out maxLen, out curLen) == 0 && data != IntPtr.Zero)
                        {
                            try
                            {
                                if (_outSub == F_RGB32) CopyRgb(data, curLen);
                                else if (_outSub == F_NV12) CopyNv12(data, curLen);
                                else if (_outSub == F_YUY2) CopyYuy2(data, curLen);
                                else { _dead = true; return last; }
                                if (last != null) last.Dispose();
                                last = FfmpegVideoDecoder.Rgb24ToBitmap(_rgb, _dstW, _dstH);
                            }
                            finally { Vt<D_BufUnlock>(cont, 4)(cont); }
                        }
                        Rel(cont);
                    }
                    Rel(outSmp);
                }
                if (sb != IntPtr.Zero) Rel(sb);
            }
            return last;
        }

        // ---------------------------------------------------------------- 像素转换（含下采样）
        private void CopyRgb(IntPtr data, uint len)
        {
            int stride = _srcStride;
            byte[] row = new byte[stride];
            for (int dy = 0; dy < _dstH; dy++)
            {
                int sy = (int)((long)dy * _srcH / _dstH);
                if (sy >= _srcH) sy = _srcH - 1;
                Marshal.Copy(new IntPtr(data.ToInt64() + (long)sy * stride), row, 0, stride);
                int o = dy * _dstW * 3;
                for (int dx = 0; dx < _dstW; dx++)
                {
                    int sx = (int)((long)dx * _srcW / _dstW);
                    if (sx >= _srcW) sx = _srcW - 1;
                    int si = sx * 4;
                    _rgb[o] = row[si];
                    _rgb[o + 1] = row[si + 1];
                    _rgb[o + 2] = row[si + 2];
                    o += 3;
                }
            }
        }

        private void CopyNv12(IntPtr data, uint len)
        {
            int stride = _srcStride;
            int need = stride * _srcH;
            if (need <= 0) return;
            if (_yplane == null || _yplane.Length < need) _yplane = new byte[need];
            if (_uvplane == null || _uvplane.Length < need) _uvplane = new byte[need];
            long basePtr = data.ToInt64();
            Marshal.Copy(new IntPtr(basePtr), _yplane, 0, need);
            // UV 平面紧跟在 Y 之后，高度是 _srcH/2 行
            int uvNeed = stride * ((_srcH + 1) / 2);
            if (uvNeed > _uvplane.Length) uvNeed = _uvplane.Length;
            try { Marshal.Copy(new IntPtr(basePtr + need), _uvplane, 0, uvNeed); }
            catch { }

            for (int dy = 0; dy < _dstH; dy++)
            {
                int sy = (int)((long)dy * _srcH / _dstH);
                if (sy >= _srcH) sy = _srcH - 1;
                int yBase = sy * stride;
                int uvBase = (sy >> 1) * stride;
                int o = dy * _dstW * 3;
                for (int dx = 0; dx < _dstW; dx++)
                {
                    int sx = (int)((long)dx * _srcW / _dstW);
                    if (sx >= _srcW) sx = _srcW - 1;
                    int Y = _yplane[yBase + sx];
                    int ux = uvBase + ((sx >> 1) << 1);
                    int U = _uvplane[ux] - 128;
                    int V = _uvplane[ux + 1] - 128;
                    int C = Y - 16;
                    int r = (298 * C + 409 * V + 128) >> 8;
                    int g = (298 * C - 100 * U - 208 * V + 128) >> 8;
                    int b = (298 * C + 516 * U + 128) >> 8;
                    if (r < 0) r = 0; else if (r > 255) r = 255;
                    if (g < 0) g = 0; else if (g > 255) g = 255;
                    if (b < 0) b = 0; else if (b > 255) b = 255;
                    _rgb[o] = (byte)b; _rgb[o + 1] = (byte)g; _rgb[o + 2] = (byte)r;
                    o += 3;
                }
            }
        }

        private void CopyYuy2(IntPtr data, uint len)
        {
            int stride = _srcStride;
            byte[] row = new byte[stride];
            for (int dy = 0; dy < _dstH; dy++)
            {
                int sy = (int)((long)dy * _srcH / _dstH);
                if (sy >= _srcH) sy = _srcH - 1;
                Marshal.Copy(new IntPtr(data.ToInt64() + (long)sy * stride), row, 0, stride);
                int o = dy * _dstW * 3;
                for (int dx = 0; dx < _dstW; dx++)
                {
                    int sx = (int)((long)dx * _srcW / _dstW);
                    if (sx >= _srcW) sx = _srcW - 1;
                    int si = (sx >> 1) << 2;
                    int Y = row[si];
                    int U = row[si + 1] - 128;
                    int V = row[si + 3] - 128;
                    int C = Y - 16;
                    int r = (298 * C + 409 * V + 128) >> 8;
                    int g = (298 * C - 100 * U - 208 * V + 128) >> 8;
                    int b = (298 * C + 516 * U + 128) >> 8;
                    if (r < 0) r = 0; else if (r > 255) r = 255;
                    if (g < 0) g = 0; else if (g > 255) g = 255;
                    if (b < 0) b = 0; else if (b > 255) b = 255;
                    _rgb[o] = (byte)b; _rgb[o + 1] = (byte)g; _rgb[o + 2] = (byte)r;
                    o += 3;
                }
            }
        }

        // ---------------------------------------------------------------- Close
        public void Close()
        {
            _open = false;
            Rel(_inMt); _inMt = IntPtr.Zero;
            Rel(_outMt); _outMt = IntPtr.Zero;
            Rel(_tf); _tf = IntPtr.Zero;
            Rel(_reader); _reader = IntPtr.Zero;
            try { MFShutdown(); } catch { }
        }

        public void Dispose() { Close(); }
    }
}
