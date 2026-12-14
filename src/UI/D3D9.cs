using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MVPlayerNative.UI
{
    /// <summary>
    /// 极简 D3D9 封装：只做"把一堆预变换的三角形画到离屏表面，再把像素读回托管内存"。
    ///
    /// 为什么不用 ComImport 接口：IDirect3DDevice9 有 119 个方法，要声明到第 82 个（DrawPrimitiveUP）
    /// 才能用，写完一屏签名只要有一个参数类型不对就是栈失衡崩溃。这里改成"取 vtable 指针 +
    /// GetDelegateForFunctionPointer"，只声明真正要调的那几个，索引独占一行、改起来也直观。
    ///
    /// 单文件约束：d3d9.dll 是系统库，不引入任何第三方程序集。
    /// </summary>
    internal static class D3D9
    {
        // ---- vtable 索引（IDirect3D9 / IDirect3DDevice9 / IDirect3DSurface9）----
        // IUnknown 占 0..2（QueryInterface / AddRef / Release）
        private const int ID3D9_CreateDevice = 16;
        private const int Dev_GetRenderTargetData = 32;
        private const int Dev_GetBackBuffer = 18;
        private const int Dev_BeginScene = 41;
        private const int Dev_EndScene = 42;
        private const int Dev_Clear = 43;
        private const int Dev_DrawPrimitiveUP = 83;
        private const int Dev_CreateOffscreenPlainSurface2 = 36;
        private const int Surf_LockRect = 13;
        private const int Surf_UnlockRect = 14;

        [StructLayout(LayoutKind.Sequential)]
        public struct PresentParams
        {
            public uint BackBufferWidth;
            public uint BackBufferHeight;
            public int BackBufferFormat;
            public uint BackBufferCount;
            public int MultiSampleType;
            public uint MultiSampleQuality;
            public int SwapEffect;
            public IntPtr DeviceWindowHandle;
            public int Windowed;
            public int EnableAutoDepthStencil;
            public int AutoDepthStencilFormat;
            public uint Flags;
            public uint FullScreen_RefreshRateInHz;
            public uint PresentationInterval;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct D3DRect
        {
            public int x1, y1, x2, y2;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LockedRect
        {
            public int Pitch;
            public IntPtr pBits;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct Vertex
        {
            public float X, Y, Z, W;   // 预变换屏幕坐标（D3DFVF_XYZRHW）
            public int Color;          // D3DCOLOR (ARGB)
        }

        private const uint D3DFVF_XYZRHW_DIFFUSE = 0x004 | 0x040;   // XYZRHW | DIFFUSE

        [DllImport("d3d9.dll", EntryPoint = "Direct3DCreate9Ex", PreserveSig = true)]
        private static extern int Direct3DCreate9Ex(uint sdkVersion, out IntPtr d3d9);

        [DllImport("d3d9.dll", EntryPoint = "Direct3DCreate9")]
        private static extern IntPtr Direct3DCreate9(uint sdkVersion);

        private delegate int CreateDeviceDel(IntPtr self, uint adapter, int deviceType, IntPtr hFocus,
            uint behaviorFlags, ref PresentParams pp, out IntPtr device);
        private delegate int GetBackBufferDel(IntPtr self, uint swapChain, uint backBuffer, int type, out IntPtr surface);
        private delegate int CreatePlainSurfaceDel(IntPtr self, uint width, uint height, int format, int pool,
            out IntPtr surface, IntPtr sharedHandle);
        private delegate int GetRenderTargetDataDel(IntPtr self, IntPtr renderTarget, IntPtr destSurface);
        private delegate int NoArgDel(IntPtr self);
        private delegate int SetFvfDel(IntPtr self, uint fvf);
        private delegate int SetRenderStateDel(IntPtr self, int state, uint value);
        private delegate int ClearDel(IntPtr self, uint count, IntPtr rects, uint flags, uint color, float z, uint stencil);
        private delegate int DrawPrimUPDel(IntPtr self, int primType, uint count, IntPtr vertexData, uint stride);
        private delegate int LockRectDel(IntPtr self, out LockedRect rect, IntPtr rect2, uint flags);
        private delegate int UnlockRectDel(IntPtr self);

        private static T Fn<T>(IntPtr obj, int index) where T : class
        {
            IntPtr vtbl = Marshal.ReadIntPtr(obj, 0);
            IntPtr fn = Marshal.ReadIntPtr(vtbl, index * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fn, typeof(T));
        }

        public static IntPtr Direct3D
        {
            get
            {
                IntPtr p;
                int hr = Direct3DCreate9Ex(32, out p);
                if (hr >= 0 && p != IntPtr.Zero) return p;
                // 远程桌面 / 无 WDDM 会话下 Create9Ex 返回 D3DERR_NOTAVAILABLE(0x8876086A)，退回旧接口再试
                p = Direct3DCreate9(32);
                if (p == IntPtr.Zero) throw new InvalidOperationException("Direct3DCreate9Ex hr=0x" + hr.ToString("X8") + "，Direct3DCreate9 也返回 NULL");
                return p;
            }
        }

        /// <summary>窗口化、A8R8G8B8 后台缓冲、不要深度缓冲、立刻交换（DISCARD）。</summary>
        public static IntPtr CreateDevice(IntPtr d3d, IntPtr hwnd, int width, int height)
        {
            var pp = new PresentParams();
            pp.BackBufferWidth = (uint)width;
            pp.BackBufferHeight = (uint)height;
            pp.BackBufferFormat = 21;          // D3DFMT_A8R8G8B8
            pp.BackBufferCount = 1;
            pp.MultiSampleType = 0;            // NONE
            pp.SwapEffect = 1;                 // DISCARD
            pp.DeviceWindowHandle = hwnd;
            pp.Windowed = 1;
            pp.EnableAutoDepthStencil = 0;
            pp.PresentationInterval = 0x80000000;   // IMMEDIATE

            var f = Fn<CreateDeviceDel>(d3d, ID3D9_CreateDevice);
            IntPtr dev;
            // 0x02=FPU_PRESERVE，0x40=HARDWARE_VERTEXPROCESSING，0x20=SOFTWARE_VERTEXPROCESSING
            int hr = f(d3d, 0 /*ADAPTER_DEFAULT*/, 1 /*HAL*/, IntPtr.Zero, 0x02 | 0x40, ref pp, out dev);
            if (hr < 0 || dev == IntPtr.Zero)
                hr = f(d3d, 0, 1, IntPtr.Zero, 0x02 | 0x20, ref pp, out dev);
            if (hr < 0 || dev == IntPtr.Zero)
                throw new InvalidOperationException("CreateDevice 失败 hr=0x" + hr.ToString("X8") + " hwnd=" + pp.DeviceWindowHandle);
            return dev;
        }

        public static IntPtr BackBuffer(IntPtr dev)
        {
            var f = Fn<GetBackBufferDel>(dev, Dev_GetBackBuffer);
            IntPtr s;
            int hr = f(dev, 0, 0, 0 /*MONO*/, out s);
            if (hr < 0) throw new InvalidOperationException("GetBackBuffer 失败 hr=0x" + hr.ToString("X8"));
            return s;
        }

        /// <summary>建一块可锁的 SYSTEMMEM 表面，尺寸格式必须和后台缓冲一致，用于回读。</summary>
        public static IntPtr CreateStagingSurface(IntPtr dev, int width, int height)
        {
            var f = Fn<CreatePlainSurfaceDel>(dev, 36);
            IntPtr s;
            int hr = f(dev, (uint)width, (uint)height, 21 /*A8R8G8B8*/, 2 /*SYSTEMMEM*/, out s, IntPtr.Zero);
            if (hr < 0) throw new InvalidOperationException("CreateOffscreenPlainSurface 失败 hr=0x" + hr.ToString("X8"));
            return s;
        }

        public static void BeginFrame(IntPtr dev)
        {
            // 固定管线必须先把 FVF 和几个关键状态设好，否则 DrawPrimitiveUP 会因为
            // "不知道顶点布局 / 开着光照" 直接拒绝甚至崩在驱动里。
            Fn<SetFvfDel>(dev, 89)(dev, D3DFVF_XYZRHW_DIFFUSE);
            var rs = Fn<SetRenderStateDel>(dev, 57);
            rs(dev, 137 /*LIGHTING*/, 0);
            rs(dev, 22 /*CULLMODE*/, 1 /*NONE*/);
            rs(dev, 7 /*ZENABLE*/, 0);
            rs(dev, 14 /*ZWRITEENABLE*/, 0);
            rs(dev, 174 /*ALPHABLENDENABLE*/, 1);
            rs(dev, 19 /*SRCBLEND*/, 5 /*SRCALPHA*/);
            rs(dev, 20 /*DESTBLEND*/, 2 /*ONE*/);            // 加法混合，和 JS 的 ONE/ONE 一个意思
            rs(dev, 206 /*ALPHATESTENABLE*/, 0);
            rs(dev, 27 /*SCISSORTESTENABLE*/, 0);
            Fn<NoArgDel>(dev, Dev_BeginScene)(dev);
        }

        public static void EndFrame(IntPtr dev)
        {
            Fn<NoArgDel>(dev, Dev_EndScene)(dev);
        }

        /// <summary>整屏清成指定 D3DCOLOR（0xAARRGGBB 的 uint）。</summary>
        public static void ClearAll(IntPtr dev, uint color)
        {
            Fn<ClearDel>(dev, Dev_Clear)(dev, 0, IntPtr.Zero, 0x1 /*TARGET*/, color, 1f, 0);
        }

        /// <summary>一次性提交三角形列表。每个顶点 20 字节（XYZRHW + DIFFUSE），数组直接钉住零拷贝。</summary>
        private static GCHandle _pinH;        // 顶点数组的钉住句柄，只分配一次
        private static D3D9.Vertex[] _pinArr;  // 句柄对应的数组

        public static void DrawTriangles(IntPtr dev, Vertex[] verts, int start, int count)
        {
            if (count <= 0) return;
            if (_pinArr != verts)
            {
                if (_pinH.IsAllocated) _pinH.Free();
                _pinH = GCHandle.Alloc(verts, GCHandleType.Pinned);
                _pinArr = verts;
            }
            GCHandle h = _pinH;
            try
            {
                IntPtr ptr = (IntPtr)(h.AddrOfPinnedObject().ToInt64() + (long)start * 20);   // Vertex 是 20 字节
                Fn<DrawPrimUPDel>(dev, Dev_DrawPrimitiveUP)(dev, 4 /*TRIANGLELIST*/, (uint)(count / 3), ptr, 20);
            }
            finally { /* 句柄复用，不释放 */ }
        }

        /// <summary>切换混合模式：false = SRC_ALPHA/ONE_MINUS_SRC_ALPHA（正常覆盖），true = ONE/ONE（加法叠加）。</summary>
        public static void SetAdditive(IntPtr dev, bool on)
        {
            Fn<SetRenderStateDel>(dev, 57)(dev, 20 /*DESTBLEND*/, on ? 2u /*ONE*/ : 6u /*INVSRCALPHA*/);
        }

        /// <summary>把后台缓冲抓进 staging 表面，然后锁住把像素拷到托管数组。</summary>
        public static void ReadBack(IntPtr dev, IntPtr backBuffer, IntPtr staging, int width, int height, int[] dest)
        {
            MVPlayerNative.Core.Log.Info("[gpu] rb1 调 GetRenderTargetData");
            int hr = Fn<GetRenderTargetDataDel>(dev, Dev_GetRenderTargetData)(dev, backBuffer, staging);
            MVPlayerNative.Core.Log.Info("[gpu] rb2 返回 hr=0x" + hr.ToString("X8"));
            if (hr < 0) throw new InvalidOperationException("GetRenderTargetData 失败 hr=0x" + hr.ToString("X8"));

            MVPlayerNative.Core.Log.Info("[gpu] rb3 调 LockRect");
            var lf = Fn<LockRectDel>(staging, Surf_LockRect);
            LockedRect lr;
            hr = lf(staging, out lr, IntPtr.Zero, 0x1 /*READONLY*/);
            MVPlayerNative.Core.Log.Info("[gpu] rb4 LockRect hr=0x" + hr.ToString("X8") + " pitch=" + lr.Pitch + " bits=" + lr.pBits.ToInt64().ToString("X"));
            if (hr < 0) throw new InvalidOperationException("LockRect 失败 hr=0x" + hr.ToString("X8"));
            try
            {
                for (int y = 0; y < height; y++)
                {
                    IntPtr row = new IntPtr(lr.pBits.ToInt64() + (long)y * lr.Pitch);
                    Marshal.Copy(row, dest, y * width, width);
                }
                MVPlayerNative.Core.Log.Info("[gpu] rb5 拷完");
            }
            finally
            {
                Fn<UnlockRectDel>(staging, Surf_UnlockRect)(staging);
                MVPlayerNative.Core.Log.Info("[gpu] rb6 UnlockRect ok");
            }
        }

        public static void ReleaseCom(IntPtr p)
        {
            if (p == IntPtr.Zero) return;
            try { Fn<NoArgDel>(p, 2)(p); } catch { }
        }
    }
}
