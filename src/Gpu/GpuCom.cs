// Grip GPU glass - raw COM: calls through vtable slots (no ComImport, no projections, no NuGet).
// Every method is called as (this, args...) with pointer-sized arguments: on x64 a 32-bit integer
// argument travels in a 64-bit slot, so one family of delegates (GF0..GF8, all IntPtr) covers every
// D3D11 / DXGI / DComp / WinRT call used here. Delegates are made once per function pointer and
// cached, so steady-state frames make no managed allocations.
// Slot numbers are the C vtable order from the Windows SDK headers (d3d11.h, dxgi*.h, dcomp.h,
// windows.graphics.capture.h): see the comments at each call site.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GF0(IntPtr s);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GF1(IntPtr s, IntPtr a);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GF2(IntPtr s, IntPtr a, IntPtr b);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GF3(IntPtr s, IntPtr a, IntPtr b, IntPtr c);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GF4(IntPtr s, IntPtr a, IntPtr b, IntPtr c, IntPtr d);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GF5(IntPtr s, IntPtr a, IntPtr b, IntPtr c, IntPtr d, IntPtr e);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GF6(IntPtr s, IntPtr a, IntPtr b, IntPtr c, IntPtr d, IntPtr e, IntPtr f);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GF8(IntPtr s, IntPtr a, IntPtr b, IntPtr c, IntPtr d, IntPtr e, IntPtr f, IntPtr g, IntPtr h);

static class GpuCom
{
    static readonly Dictionary<long, Delegate> cache = new Dictionary<long, Delegate>();

    /// The delegate for slot `slot` of obj's vtable (cached by function pointer).
    public static T Fn<T>(IntPtr obj, int slot) where T : class
    {
        if (obj == IntPtr.Zero) throw new InvalidOperationException("null COM object");
        IntPtr vt = Marshal.ReadIntPtr(obj);
        IntPtr fn = Marshal.ReadIntPtr(vt, slot * IntPtr.Size);
        long key = fn.ToInt64() ^ ((long)typeof(T).MetadataToken << 48);
        Delegate d;
        lock (cache)
        {
            if (!cache.TryGetValue(key, out d)) { d = Marshal.GetDelegateForFunctionPointer(fn, typeof(T)); cache[key] = d; }
        }
        return (T)(object)d;
    }

    public static IntPtr P(long v) { return new IntPtr(v); }
    public static IntPtr P(int v) { return new IntPtr(v); }
    public static IntPtr P(uint v) { return new IntPtr((long)v); }

    public static int AddRef(IntPtr o) { return o == IntPtr.Zero ? 0 : Fn<GF0>(o, 1)(o); }

    /// Releases and zeroes the pointer; returns the remaining count.
    public static int Release(ref IntPtr o)
    {
        if (o == IntPtr.Zero) return 0;
        int n = Fn<GF0>(o, 2)(o);
        o = IntPtr.Zero;
        return n;
    }

    public static int QI(IntPtr o, IntPtr iid, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (o == IntPtr.Zero) return unchecked((int)0x80004003);
        IntPtr r;
        int hr;
        unsafe { hr = Fn<GF2>(o, 0)(o, iid, (IntPtr)(&r)); }
        if (hr >= 0) result = r;
        return hr;
    }

    public static void Check(int hr, string what)
    {
        if (hr < 0) throw new GpuFailure(hr, what);
    }

    // GUIDs live in unmanaged memory for the whole run (pointers are passed to COM).
    static readonly Dictionary<string, IntPtr> guids = new Dictionary<string, IntPtr>();
    public static IntPtr Iid(string g)
    {
        IntPtr p;
        if (guids.TryGetValue(g, out p)) return p;
        p = Marshal.AllocHGlobal(16);
        Marshal.Copy(new Guid(g).ToByteArray(), 0, p, 16);
        guids[g] = p;
        return p;
    }

    public static readonly IntPtr IID_ID3D11Device = Iid("db6f6ddb-ac77-4e88-8253-819df9bbf140");
    public static readonly IntPtr IID_ID3D11Texture2D = Iid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    public static readonly IntPtr IID_IDXGIDevice = Iid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    public static readonly IntPtr IID_IDXGIDevice1 = Iid("77db970f-6276-48ba-ba28-070143b4392c");
    public static readonly IntPtr IID_IDXGIAdapter1 = Iid("29038f61-3839-4626-91fd-086879011a05");
    public static readonly IntPtr IID_IDXGIFactory1 = Iid("770aae78-f26f-4dba-a829-253c83d1b387");
    public static readonly IntPtr IID_IDXGIFactory2 = Iid("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
    public static readonly IntPtr IID_IDXGIResource = Iid("035f3ab4-482e-4e50-b41f-8a7f8bd8960b");
    public static readonly IntPtr IID_IDCompositionDevice = Iid("C37EA93A-E7AA-450D-B16F-9746CB0407F3");
    // WinRT capture
    public static readonly IntPtr IID_IGraphicsCaptureItemInterop = Iid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    public static readonly IntPtr IID_IGraphicsCaptureItem = Iid("79c3f95b-31f7-4ec2-a464-632ef5d30760");
    public static readonly IntPtr IID_IDirect3D11CaptureFramePoolStatics2 = Iid("589b103f-6bbc-5df5-a991-02e28b3b66d5");
    public static readonly IntPtr IID_IGraphicsCaptureSession2 = Iid("2c39ae40-7d2e-5044-804e-8b6799d4cf9e");
    public static readonly IntPtr IID_IGraphicsCaptureSession3 = Iid("f2cdd966-22ae-5ea1-9596-3a289344c3be");
    public static readonly IntPtr IID_IGraphicsCaptureSession5 = Iid("67c0ea62-1f85-5061-925a-239be0ac09cb");     // MinUpdateInterval (24H2+)
    public static readonly IntPtr IID_IDirect3DDxgiInterfaceAccess = Iid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    public static readonly IntPtr IID_IClosable = Iid("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

    // ---------------------------------------------------------------- WinRT activation
    [DllImport("combase.dll")] static extern int RoInitialize(int type);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, IntPtr iid, out IntPtr factory);

    static bool roInit;
    /// A thread of our own that makes WinRT calls (the capture starter): the multithreaded apartment.
    public static void InitThread() { try { RoInitialize(1); } catch (Exception fx) { Fault.Note("gpu RoInitialize", fx); } }

    public static int Factory(string runtimeClass, IntPtr iid, out IntPtr factory)
    {
        factory = IntPtr.Zero;
        if (!roInit) { roInit = true; try { RoInitialize(1); } catch (Exception fx) { Fault.Note("gpu RoInitialize", fx); } }
        IntPtr h;
        int hr = WindowsCreateString(runtimeClass, runtimeClass.Length, out h);
        if (hr < 0) return hr;
        try { return RoGetActivationFactory(h, iid, out factory); }
        finally { WindowsDeleteString(h); }
    }
}

sealed class GpuFailure : Exception
{
    public readonly int HResult32;
    public GpuFailure(int hr, string what) : base(what + " failed: 0x" + hr.ToString("X8")) { HResult32 = hr; }
    public bool DeviceLost { get { return HResult32 == unchecked((int)0x887A0005) || HResult32 == unchecked((int)0x887A0007) || HResult32 == unchecked((int)0x887A0006) || HResult32 == unchecked((int)0x887A0020); } }
}

// ---------------------------------------------------------------- D3D11 / DXGI structs
[StructLayout(LayoutKind.Sequential)]
struct TEX2D_DESC { public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags; }
[StructLayout(LayoutKind.Sequential)]
struct BUFFER_DESC { public uint ByteWidth, Usage, BindFlags, CPUAccessFlags, MiscFlags, StructureByteStride; }
[StructLayout(LayoutKind.Sequential)]
struct SUBRESOURCE_DATA { public IntPtr pSysMem; public uint SysMemPitch, SysMemSlicePitch; }
[StructLayout(LayoutKind.Sequential)]
struct MAPPED { public IntPtr pData; public uint RowPitch, DepthPitch; }
[StructLayout(LayoutKind.Sequential)]
struct VIEWPORT { public float X, Y, Width, Height, MinDepth, MaxDepth; }
[StructLayout(LayoutKind.Sequential)]
struct SAMPLER_DESC { public int Filter, AddressU, AddressV, AddressW; public float MipLODBias; public uint MaxAnisotropy; public int ComparisonFunc; public float B0, B1, B2, B3, MinLOD, MaxLOD; }
[StructLayout(LayoutKind.Sequential)]
struct RT_BLEND { public int BlendEnable, SrcBlend, DestBlend, BlendOp, SrcBlendAlpha, DestBlendAlpha, BlendOpAlpha; public uint WriteMask; }
[StructLayout(LayoutKind.Sequential)]
unsafe struct BLEND_DESC { public int AlphaToCoverage, Independent; public RT_BLEND RT0, RT1, RT2, RT3, RT4, RT5, RT6, RT7; }
[StructLayout(LayoutKind.Sequential)]
struct BOX { public uint Left, Top, Front, Right, Bottom, Back; }
[StructLayout(LayoutKind.Sequential)]
struct QUERY_DESC { public uint Query, MiscFlags; }
[StructLayout(LayoutKind.Sequential)]
struct TS_DISJOINT { public ulong Frequency; public int Disjoint; }
[StructLayout(LayoutKind.Sequential)]
struct SWAPCHAIN_DESC1 { public uint Width, Height, Format; public int Stereo; public uint SampleCount, SampleQuality, BufferUsage, BufferCount, Scaling, SwapEffect, AlphaMode, Flags; }
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct OUTPUT_DESC
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    public GpuW.RECT Desktop;
    public int Attached, Rotation;
    public IntPtr Monitor;
}
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct ADAPTER_DESC1
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    public uint VendorId, DeviceId, SubSysId, Revision;
    public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
    public uint LuidLow; public int LuidHigh;
    public uint Flags;
}
[StructLayout(LayoutKind.Sequential)]

static class GpuDx
{
    public const uint FMT_B8G8R8A8 = 87, FMT_R8G8_UNORM = 49, FMT_R8_UNORM = 61, FMT_R16G16B16A16_FLOAT = 10, FMT_R11G11B10 = 26;
    public const uint USAGE_DEFAULT = 0, USAGE_IMMUTABLE = 1, USAGE_DYNAMIC = 2, USAGE_STAGING = 3;
    public const uint BIND_CB = 0x4, BIND_SRV = 0x8, BIND_RTV = 0x20;
    public const uint CPU_WRITE = 0x10000, CPU_READ = 0x20000;
    public const uint MAP_READ = 1, MAP_WRITE_DISCARD = 4;
    public const int S_OK = 0;
    public const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027), DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026),
                     DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002), DXGI_ERROR_DEVICE_REMOVED = unchecked((int)0x887A0005),
                     DXGI_ERROR_WAS_STILL_DRAWING = unchecked((int)0x887A000A);

    [DllImport("d3d11.dll")]
    public static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint nLevels, uint sdk, out IntPtr device, out int level, out IntPtr context);
    [DllImport("d3d11.dll")] public static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr inspectable);
    [DllImport("dxgi.dll")] public static extern int CreateDXGIFactory1(IntPtr iid, out IntPtr factory);
    [DllImport("dcomp.dll")] public static extern int DCompositionCreateDevice(IntPtr dxgiDevice, IntPtr iid, out IntPtr dcomp);
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)]
    public static extern int D3DCompile(byte[] src, UIntPtr size, string name, IntPtr defines, IntPtr include, string entry, string target, uint f1, uint f2, out IntPtr code, out IntPtr errors);

    /// ID3DBlob bytes (slot 3 GetBufferPointer, slot 4 GetBufferSize: both return pointer-sized values).
    public static byte[] BlobBytes(IntPtr blob)
    {
        if (blob == IntPtr.Zero) return new byte[0];
        IntPtr p = GpuCom.Fn<GR0>(blob, 3)(blob);
        long n = GpuCom.Fn<GR0>(blob, 4)(blob).ToInt64();
        var b = new byte[n];
        Marshal.Copy(p, b, 0, (int)n);
        return b;
    }
}

[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GR0(IntPtr s);
