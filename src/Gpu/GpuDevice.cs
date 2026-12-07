// Octo GPU glass - the D3D11 device: shaders (HLSL built into the exe, compiled at run time with
// D3DCompile, bytecode cached under %LOCALAPPDATA%\Octo\shader-cache by source hash), textures, and
// the small passes every glass surface shares (1/2 downsample, separable Gaussian, smoothed luminance).
// Ported from trial\liquid-gpu\src\Gpu.cs; one device for the whole app instead of one per keyboard.
// Nothing here locks: callers hold GpuHost.Sync (the immediate context is not thread-safe).
// Every COM pointer made here is released in Dispose; a device loss surfaces as GpuFailure.DeviceLost.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

sealed class GpuTex
{
    public IntPtr T, Srv, Rtv;
    public int W, H;
    public void Release() { GpuCom.Release(ref Rtv); GpuCom.Release(ref Srv); GpuCom.Release(ref T); }
}

sealed unsafe class GpuDevice : IDisposable
{
    public IntPtr Device, Ctx, DxgiDevice, Adapter;
    public string AdapterName = "?";
    /// The Microsoft Basic Render Driver (WARP): full-window shaders on the CPU would be slower than
    /// Octo's own CPU engine, so GpuHost treats it as "no GPU".
    public bool Software;
    IntPtr vs, psDown, psBlur, psLum;
    IntPtr samp, blendEma, blendOver, cbAux;
    readonly List<GpuTex> owned = new List<GpuTex>();
    readonly Dictionary<string, IntPtr> shaders = new Dictionary<string, IntPtr>();
    readonly List<IntPtr> buffers = new List<IntPtr>();

    // cached context methods (slot numbers: d3d11.h ID3D11DeviceContextVtbl)
    GF3 vsSetShader, psSetShader, psSetSrv, psSetSamplers, psSetCb, omSetRt, omSetBlend;
    GF1 iaSetTopology, iaSetLayout, begin, end;
    GF2 draw, rsSetViewports, unmap, copyResource, clearRtv;
    GF5 map;
    GF8 copyRegion;
    GF4 getData;
    GF6 updateSub;
    GF0 flush, clearState;

    public const int AuxFloats = 4 * (2 + 16);
    public const int MaxTextures = 6;
    public const uint FMT_RGBA32F = 2;

    // ---------------------------------------------------------------- device
    public GpuDevice()
    {
        int* levels = stackalloc int[2];
        levels[0] = 0xb100; levels[1] = 0xb000;
        IntPtr dev, ctx;
        int got;
        int hr = GpuDx.D3D11CreateDevice(IntPtr.Zero, 1 /*HARDWARE*/, IntPtr.Zero, 0x20 /*BGRA*/, (IntPtr)levels, 2, 7, out dev, out got, out ctx);
        GpuCom.Check(hr, "D3D11CreateDevice");
        Device = dev;
        Ctx = ctx;
        try
        {
            GpuCom.Check(GpuCom.QI(Device, GpuCom.IID_IDXGIDevice, out DxgiDevice), "QI IDXGIDevice");
            IntPtr a;
            GpuCom.Check(GpuCom.Fn<GF1>(DxgiDevice, 7)(DxgiDevice, (IntPtr)(&a)), "GetAdapter");   // IDXGIDevice::GetAdapter
            Adapter = a;
            IntPtr a1;
            if (GpuCom.QI(Adapter, GpuCom.IID_IDXGIAdapter1, out a1) >= 0)
            {
                IntPtr buf = Marshal.AllocHGlobal(320);
                try
                {
                    if (GpuCom.Fn<GF1>(a1, 10)(a1, buf) >= 0)                                         // IDXGIAdapter1::GetDesc1
                    {
                        var d = (ADAPTER_DESC1)Marshal.PtrToStructure(buf, typeof(ADAPTER_DESC1));
                        AdapterName = d.Description;
                        Software = (d.Flags & 2) != 0 || (d.VendorId == 0x1414 && d.DeviceId == 0x8c);  // DXGI_ADAPTER_FLAG_SOFTWARE / Basic Render Driver
                    }
                }
                finally { Marshal.FreeHGlobal(buf); GpuCom.Release(ref a1); }
            }
            IntPtr d1;
            // SetMaximumFrameLatency(2): with Present(0) a second queued frame keeps every compositor tick fed
            if (GpuCom.QI(Device, GpuCom.IID_IDXGIDevice1, out d1) >= 0) { GpuCom.Fn<GF1>(d1, 12)(d1, GpuCom.P(2)); GpuCom.Release(ref d1); }

            vsSetShader = GpuCom.Fn<GF3>(Ctx, 11); psSetShader = GpuCom.Fn<GF3>(Ctx, 9); psSetSrv = GpuCom.Fn<GF3>(Ctx, 8);
            psSetSamplers = GpuCom.Fn<GF3>(Ctx, 10); psSetCb = GpuCom.Fn<GF3>(Ctx, 16); omSetRt = GpuCom.Fn<GF3>(Ctx, 33);
            omSetBlend = GpuCom.Fn<GF3>(Ctx, 35); iaSetTopology = GpuCom.Fn<GF1>(Ctx, 24); iaSetLayout = GpuCom.Fn<GF1>(Ctx, 17);
            begin = GpuCom.Fn<GF1>(Ctx, 27); end = GpuCom.Fn<GF1>(Ctx, 28); draw = GpuCom.Fn<GF2>(Ctx, 13);
            rsSetViewports = GpuCom.Fn<GF2>(Ctx, 44); unmap = GpuCom.Fn<GF2>(Ctx, 15); copyResource = GpuCom.Fn<GF2>(Ctx, 47);
            clearRtv = GpuCom.Fn<GF2>(Ctx, 50); map = GpuCom.Fn<GF5>(Ctx, 14); copyRegion = GpuCom.Fn<GF8>(Ctx, 46);
            getData = GpuCom.Fn<GF4>(Ctx, 29); updateSub = GpuCom.Fn<GF6>(Ctx, 48); flush = GpuCom.Fn<GF0>(Ctx, 111); clearState = GpuCom.Fn<GF0>(Ctx, 110);

            BuildPipeline();
        }
        catch (Exception) { Dispose2(); throw; }
    }

    public int RemovedReason() { return GpuCom.Fn<GF0>(Device, 39)(Device); }   // ID3D11Device::GetDeviceRemovedReason

    // ---------------------------------------------------------------- shaders
    public static double CompileMs;
    static readonly Dictionary<string, string> sources = new Dictionary<string, string>();
    static string cacheDir;

    /// %LOCALAPPDATA%\Octo\shader-cache (never the repo / the exe's folder).
    public static string CacheDir
    {
        get
        {
            if (cacheDir == null) cacheDir = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Octo"), "shader-cache");
            return cacheDir;
        }
        set { cacheDir = value; }
    }

    /// The text of an HLSL file built into the exe (build.ps1 /resource:).
    public static string Source(string file)
    {
        lock (sources)
        {
            string s;
            if (sources.TryGetValue(file, out s)) return s;
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
            {
                if (st == null) throw new FileNotFoundException("shader resource missing: " + file);
                using (var r = new StreamReader(st)) s = r.ReadToEnd();
            }
            sources[file] = s;
            return s;
        }
    }

    static readonly Dictionary<string, byte[]> bytecode = new Dictionary<string, byte[]>();

    /// The compiled shader (from memory, the disk cache, or D3DCompile - which can take seconds for
    /// the big ones). Static and lock-free while compiling: GpuHost warms every shader on a worker
    /// thread at start-up so nothing on the UI or render thread ever waits for the compiler.
    public static byte[] Bytecode(string file, string header, string entry, bool pixel)
    {
        string id = file + "|" + entry + "|" + (header == null ? 0 : header.GetHashCode());
        byte[] b;
        lock (bytecode) if (bytecode.TryGetValue(id, out b)) return b;
        string src = CommonHeader + (header ?? "") + (file == "common.hlsl" ? "" : Source("common.hlsl")) + Source(file);
        b = Compile(src, file, entry, pixel ? "ps_5_0" : "vs_5_0");
        lock (bytecode) bytecode[id] = b;
        return b;
    }

    static byte[] Compile(string src, string name, string entry, string target)
    {
        string key;
        using (var sha = System.Security.Cryptography.SHA1.Create())
            key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(src + "|" + entry + "|" + target + "|O3"))).Replace("-", "").Substring(0, 24);
        string file = Path.Combine(CacheDir, Path.GetFileNameWithoutExtension(name) + "-" + entry + "-" + key + ".cso");
        try
        {
            if (File.Exists(file))
            {
                // a cache file cut short (power loss, a full disk) must never reach CreatePixelShader
                var cached = File.ReadAllBytes(file);
                if (ValidDxbc(cached)) return cached;
                Log.Write("gpu", "shader cache: " + Path.GetFileName(file) + " is damaged, compiling again");
                File.Delete(file);
            }
        }
        catch (Exception fx) { Fault.Note("gpu shader cache read", fx); }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        IntPtr code, err;
        byte[] bytes = Encoding.ASCII.GetBytes(src);
        int hr = GpuDx.D3DCompile(bytes, (UIntPtr)bytes.Length, name, IntPtr.Zero, IntPtr.Zero, entry, target, 1u << 15 /*O3*/, 0, out code, out err);
        string msg = err != IntPtr.Zero ? Encoding.ASCII.GetString(GpuDx.BlobBytes(err)).TrimEnd('\0') : "";
        GpuCom.Release(ref err);
        if (hr < 0) { GpuCom.Release(ref code); throw new Exception("shader " + name + ":" + entry + ": " + msg); }
        var b = GpuDx.BlobBytes(code);
        GpuCom.Release(ref code);
        CompileMs += sw.Elapsed.TotalMilliseconds;
        Log.Write("gpu", "compiled " + name + ":" + entry + " in " + (int)sw.Elapsed.TotalMilliseconds + " ms");
        try
        {
            Directory.CreateDirectory(CacheDir);
            foreach (var old in Directory.GetFiles(CacheDir, Path.GetFileNameWithoutExtension(name) + "-" + entry + "-*.cso")) File.Delete(old);
            foreach (var old in Directory.GetFiles(CacheDir, "*.tmp"))
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(old)).TotalMinutes > 10) File.Delete(old);
            // whole or not at all: written beside it, then renamed (another Octo may be compiling the same one)
            string tmp = file + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
            File.WriteAllBytes(tmp, b);
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file);
        }
        catch (Exception fx) { Fault.Note("gpu shader cache write", fx); }
        return b;
    }

    /// A whole DXBC container: the magic, and the length its own header states.
    internal static bool ValidDxbc(byte[] b)
    {
        return b != null && b.Length >= 32 && b[0] == (byte)'D' && b[1] == (byte)'X' && b[2] == (byte)'B' && b[3] == (byte)'C' && BitConverter.ToInt32(b, 24) == b.Length;
    }

    /// Self-test: one shader through the disk cache.
    internal static byte[] CompileForTest(string src, string name, string entry, string target) { return Compile(src, name, entry, target); }

    /// A pixel (or the vertex) shader from `file` (common.hlsl is put in front of every other file),
    /// with `header` (#defines made by the C# side, so constant layouts cannot drift) before it all.
    /// Made once per device; released with it.
    public IntPtr Shader(string file, string header, string entry, bool pixel)
    {
        string id = file + "|" + entry + "|" + (header == null ? 0 : header.GetHashCode());
        IntPtr s;
        if (shaders.TryGetValue(id, out s)) return s;
        var b = Bytecode(file, header, entry, pixel);
        fixed (byte* p = b) GpuCom.Check(GpuCom.Fn<GF4>(Device, pixel ? 15 : 12)(Device, (IntPtr)p, (IntPtr)b.Length, IntPtr.Zero, (IntPtr)(&s)), "Create shader " + entry);
        shaders[id] = s;
        return s;
    }

    /// The optics constants every shader shares, from the same maths as the CPU engine
    /// (LiquidEngine.MakeBend): bezel height / width, and the Snell bend's maximum (normalisation).
    static string commonHeader;
    static string CommonHeader
    {
        get
        {
            if (commonHeader != null) return commonHeader;
            double max = 0;
            for (int i = 0; i <= 2048; i++)
            {
                double x = i / 2048.0, t = 1 - x, t4 = t * t * t * t, b = Math.Max(1 - t4, 1e-5);
                double h = Math.Pow(b, 0.25), dh = t * t * t * Math.Pow(b, -0.75), slope = 0.6 * dh;
                double th1 = Math.Atan(slope), th2 = Math.Asin(Math.Sin(th1) / 1.5);
                max = Math.Max(max, Math.Tan(th1 - th2) * (0.35 + 0.6 * h));
            }
            commonHeader = "#define THICK 0.6\n#define BEND_MAX " + max.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n";
            return commonHeader;
        }
    }

    /// A flip-model, premultiplied-alpha swap chain for DirectComposition (from the device's own factory).
    public IntPtr SwapChain(int w, int h)
    {
        IntPtr factory;
        GpuCom.Check(GpuCom.Fn<GF2>(Adapter, 6)(Adapter, GpuCom.IID_IDXGIFactory2, (IntPtr)(&factory)), "GetParent factory");
        try
        {
            var d = new SWAPCHAIN_DESC1 { Width = (uint)w, Height = (uint)h, Format = GpuDx.FMT_B8G8R8A8, SampleCount = 1, BufferUsage = 0x20, BufferCount = 2, Scaling = 0, SwapEffect = 3, AlphaMode = 1 };
            IntPtr s;
            GpuCom.Check(GpuCom.Fn<GF4>(factory, 24)(factory, Device, (IntPtr)(&d), IntPtr.Zero, (IntPtr)(&s)), "CreateSwapChainForComposition");
            return s;
        }
        finally { GpuCom.Release(ref factory); }
    }

    /// Compiles the shared passes (no device needed; see Bytecode).
    public static void Precompile()
    {
        Bytecode("common.hlsl", null, "VS", false);
        Bytecode("common.hlsl", null, "PS_Down", true);
        Bytecode("common.hlsl", null, "PS_Blur", true);
        Bytecode("common.hlsl", null, "PS_Lum", true);
    }

    void BuildPipeline()
    {
        vs = Shader("common.hlsl", null, "VS", false);
        psDown = Shader("common.hlsl", null, "PS_Down", true);
        psBlur = Shader("common.hlsl", null, "PS_Blur", true);
        psLum = Shader("common.hlsl", null, "PS_Lum", true);
        var sd = new SAMPLER_DESC { Filter = 0x15, AddressU = 3, AddressV = 3, AddressW = 3, MaxAnisotropy = 1, ComparisonFunc = 1, MaxLOD = float.MaxValue };
        IntPtr s;
        GpuCom.Check(GpuCom.Fn<GF2>(Device, 23)(Device, (IntPtr)(&sd), (IntPtr)(&s)), "CreateSamplerState");
        samp = s;
        var bd = new BLEND_DESC();
        bd.RT0 = new RT_BLEND { BlendEnable = 1, SrcBlend = 14 /*BLEND_FACTOR*/, DestBlend = 15 /*INV_BLEND_FACTOR*/, BlendOp = 1, SrcBlendAlpha = 2, DestBlendAlpha = 1, BlendOpAlpha = 1, WriteMask = 0xF };
        GpuCom.Check(GpuCom.Fn<GF2>(Device, 20)(Device, (IntPtr)(&bd), (IntPtr)(&s)), "CreateBlendState");
        blendEma = s;
        bd.RT0 = new RT_BLEND { BlendEnable = 1, SrcBlend = 2 /*ONE*/, DestBlend = 6 /*INV_SRC_ALPHA*/, BlendOp = 1, SrcBlendAlpha = 2, DestBlendAlpha = 6, BlendOpAlpha = 1, WriteMask = 0xF };
        GpuCom.Check(GpuCom.Fn<GF2>(Device, 20)(Device, (IntPtr)(&bd), (IntPtr)(&s)), "CreateBlendState");
        blendOver = s;
        cbAux = ConstBuffer(AuxFloats * 4);
    }

    /// A dynamic constant buffer (released with the device).
    public IntPtr ConstBuffer(int bytes)
    {
        var d = new BUFFER_DESC { ByteWidth = (uint)((bytes + 15) / 16 * 16), Usage = GpuDx.USAGE_DYNAMIC, BindFlags = GpuDx.BIND_CB, CPUAccessFlags = GpuDx.CPU_WRITE };
        IntPtr b;
        GpuCom.Check(GpuCom.Fn<GF3>(Device, 3)(Device, (IntPtr)(&d), IntPtr.Zero, (IntPtr)(&b)), "CreateBuffer");
        buffers.Add(b);
        return b;
    }

    public void SetConstants(IntPtr cb, float[] c, int floats)
    {
        MAPPED m;
        GpuCom.Check(map(Ctx, cb, IntPtr.Zero, GpuCom.P(GpuDx.MAP_WRITE_DISCARD), IntPtr.Zero, (IntPtr)(&m)), "Map cb");
        Marshal.Copy(c, 0, m.pData, floats);
        unmap(Ctx, cb, IntPtr.Zero);
    }

    // ---------------------------------------------------------------- textures
    public GpuTex Texture(int w, int h, uint fmt, bool rt, bool srv, uint usage, uint cpu, IntPtr data, int pitch)
    {
        var d = new TEX2D_DESC { Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = fmt, SampleCount = 1, Usage = usage,
                                 BindFlags = (rt ? GpuDx.BIND_RTV : 0) | (srv ? GpuDx.BIND_SRV : 0), CPUAccessFlags = cpu };
        var init = new SUBRESOURCE_DATA { pSysMem = data, SysMemPitch = (uint)pitch };
        IntPtr t;
        GpuCom.Check(GpuCom.Fn<GF3>(Device, 5)(Device, (IntPtr)(&d), data == IntPtr.Zero ? IntPtr.Zero : (IntPtr)(&init), (IntPtr)(&t)), "CreateTexture2D " + w + "x" + h);
        var x = new GpuTex { T = t, W = w, H = h };
        try
        {
            IntPtr v;
            if (srv) { GpuCom.Check(GpuCom.Fn<GF3>(Device, 7)(Device, t, IntPtr.Zero, (IntPtr)(&v)), "CreateSRV"); x.Srv = v; }
            if (rt) { GpuCom.Check(GpuCom.Fn<GF3>(Device, 9)(Device, t, IntPtr.Zero, (IntPtr)(&v)), "CreateRTV"); x.Rtv = v; }
        }
        catch (Exception) { x.Release(); throw; }
        owned.Add(x);
        return x;
    }

    /// A BGRA render target that can also be sampled.
    public GpuTex Target(int w, int h) { return Texture(w, h, GpuDx.FMT_B8G8R8A8, true, true, GpuDx.USAGE_DEFAULT, 0, IntPtr.Zero, 0); }

    /// A BGRA texture the CPU fills (Upload / UploadRows).
    public GpuTex Plain(int w, int h) { return Texture(w, h, GpuDx.FMT_B8G8R8A8, false, true, GpuDx.USAGE_DEFAULT, 0, IntPtr.Zero, 0); }

    public GpuTex Staging(int w, int h) { return Texture(w, h, GpuDx.FMT_B8G8R8A8, false, false, GpuDx.USAGE_STAGING, GpuDx.CPU_READ, IntPtr.Zero, 0); }

    /// An RTV over a texture made elsewhere (the swap chain's back buffer). Takes over the reference.
    public GpuTex Wrap(IntPtr texture, int w, int h)
    {
        IntPtr v;
        int hr = GpuCom.Fn<GF3>(Device, 9)(Device, texture, IntPtr.Zero, (IntPtr)(&v));
        if (hr < 0) { GpuCom.Release(ref texture); GpuCom.Check(hr, "CreateRTV (back buffer)"); }
        var x = new GpuTex { T = texture, Rtv = v, W = w, H = h };
        owned.Add(x);
        return x;
    }

    public void Free(GpuTex t)
    {
        if (t == null) return;
        owned.Remove(t);
        t.Release();
    }

    /// Live textures (leak checks).
    public int TextureCount { get { return owned.Count; } }

    public void Upload(GpuTex t, int[] px)
    {
        fixed (int* p = px) updateSub(Ctx, t.T, IntPtr.Zero, IntPtr.Zero, (IntPtr)p, GpuCom.P(t.W * 4), IntPtr.Zero);
    }

    /// Fills the top-left w x h of t from memory (rows `pitch` bytes apart).
    public void UploadRows(GpuTex t, IntPtr data, int pitch, int w, int h)
    {
        var b = new BOX { Left = 0, Top = 0, Front = 0, Right = (uint)w, Bottom = (uint)h, Back = 1 };
        updateSub(Ctx, t.T, IntPtr.Zero, (IntPtr)(&b), data, GpuCom.P(pitch), IntPtr.Zero);
    }

    public void Copy(GpuTex dst, GpuTex src) { copyResource(Ctx, dst.T, src.T); }

    /// src's (sx, sy, w, h) into dst at (dx, dy); src may be any texture of the same format.
    public void CopyRegion(IntPtr dst, int dx, int dy, IntPtr src, int sx, int sy, int w, int h)
    {
        if (w <= 0 || h <= 0) return;
        var b = new BOX { Left = (uint)sx, Top = (uint)sy, Front = 0, Right = (uint)(sx + w), Bottom = (uint)(sy + h), Back = 1 };
        copyRegion(Ctx, dst, IntPtr.Zero, GpuCom.P(dx), GpuCom.P(dy), IntPtr.Zero, src, IntPtr.Zero, (IntPtr)(&b));
    }

    /// Reads the top-left w x h of a staging texture into px (BGRA ints, top-down), waiting for the GPU.
    public void Read(GpuTex staging, int[] px, int w, int h)
    {
        MAPPED m;
        GpuCom.Check(map(Ctx, staging.T, IntPtr.Zero, GpuCom.P(GpuDx.MAP_READ), IntPtr.Zero, (IntPtr)(&m)), "Map staging");
        try { for (int y = 0; y < h; y++) Marshal.Copy(m.pData + (int)(y * m.RowPitch), px, y * w, w); }
        finally { unmap(Ctx, staging.T, IntPtr.Zero); }
    }

    // ---------------------------------------------------------------- passes
    static readonly float[] zero4 = new float[4];
    readonly float[] aux = new float[AuxFloats];

    void SetAux() { SetConstants(cbAux, aux, aux.Length); }

    /// Binds a full-target pass: target (viewport vw x vh from its top-left), pixel shader, its
    /// constant buffer (b0; b1 is always the aux buffer) and up to six textures.
    void Bind(GpuTex target, int vw, int vh, IntPtr ps, IntPtr cb0, GpuTex t0, GpuTex t1, GpuTex t2, GpuTex t3, GpuTex t4, GpuTex t5)
    {
        IntPtr rtv = target.Rtv;
        // unbind the inputs first (a texture can't be a target and an input at once)
        IntPtr* none = stackalloc IntPtr[MaxTextures];
        for (int i = 0; i < MaxTextures; i++) none[i] = IntPtr.Zero;
        psSetSrv(Ctx, IntPtr.Zero, GpuCom.P(MaxTextures), (IntPtr)none);
        omSetRt(Ctx, GpuCom.P(1), (IntPtr)(&rtv), IntPtr.Zero);
        var vp = new VIEWPORT { Width = vw, Height = vh, MaxDepth = 1 };
        rsSetViewports(Ctx, GpuCom.P(1), (IntPtr)(&vp));
        iaSetLayout(Ctx, IntPtr.Zero);
        iaSetTopology(Ctx, GpuCom.P(4));
        vsSetShader(Ctx, vs, IntPtr.Zero, IntPtr.Zero);
        psSetShader(Ctx, ps, IntPtr.Zero, IntPtr.Zero);
        IntPtr s = samp;
        psSetSamplers(Ctx, IntPtr.Zero, GpuCom.P(1), (IntPtr)(&s));
        IntPtr* cbs = stackalloc IntPtr[2];
        cbs[0] = cb0; cbs[1] = cbAux;
        psSetCb(Ctx, IntPtr.Zero, GpuCom.P(2), (IntPtr)cbs);
        IntPtr* v = stackalloc IntPtr[MaxTextures];
        v[0] = t0 == null ? IntPtr.Zero : t0.Srv; v[1] = t1 == null ? IntPtr.Zero : t1.Srv; v[2] = t2 == null ? IntPtr.Zero : t2.Srv;
        v[3] = t3 == null ? IntPtr.Zero : t3.Srv; v[4] = t4 == null ? IntPtr.Zero : t4.Srv; v[5] = t5 == null ? IntPtr.Zero : t5.Srv;
        psSetSrv(Ctx, IntPtr.Zero, GpuCom.P(MaxTextures), (IntPtr)v);
    }

    void NoBlend() { fixed (float* f = zero4) omSetBlend(Ctx, IntPtr.Zero, (IntPtr)f, GpuCom.P(0xFFFFFFFFu)); }

    /// One full-viewport triangle with a caller's pixel shader, replacing the target's pixels.
    public void Pass(GpuTex target, int vw, int vh, IntPtr ps, IntPtr cb0, GpuTex t0, GpuTex t1, GpuTex t2, GpuTex t3, GpuTex t4, GpuTex t5)
    {
        NoBlend();
        Bind(target, vw, vh, ps, cb0, t0, t1, t2, t3, t4, t5);
        draw(Ctx, GpuCom.P(3), IntPtr.Zero);
    }

    /// Releases every input and the target binding (before a swap chain is resized or presented).
    public void Unbind()
    {
        IntPtr* none = stackalloc IntPtr[MaxTextures];
        for (int i = 0; i < MaxTextures; i++) none[i] = IntPtr.Zero;
        psSetSrv(Ctx, IntPtr.Zero, GpuCom.P(MaxTextures), (IntPtr)none);
        omSetRt(Ctx, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }

    public void Down(GpuTex src, GpuTex dst)
    {
        NoBlend();
        Bind(dst, dst.W, dst.H, psDown, IntPtr.Zero, src, null, null, null, null, null);
        draw(Ctx, GpuCom.P(3), IntPtr.Zero);
    }

    // Gaussian weights for sigma (in texels of the blurred texture), as linear-sampled pairs
    float lastSigma = -1;
    int pairs;
    readonly float[] wOff = new float[16], wW = new float[16], gauss = new float[32];

    void Weights(float sigma)
    {
        if (Math.Abs(sigma - lastSigma) < 1e-4f) return;
        lastSigma = sigma;
        int r = Math.Min(30, Math.Max(1, (int)Math.Ceiling(sigma * 3)));
        var g = gauss;
        float sum = 0;
        for (int i = 0; i <= r; i++) { g[i] = (float)Math.Exp(-i * i / (2.0 * sigma * sigma)); sum += i == 0 ? g[i] : 2 * g[i]; }
        for (int i = 0; i <= r; i++) g[i] /= sum;
        wOff[0] = 0; wW[0] = g[0];
        pairs = 0;
        for (int i = 1; i <= r; i += 2)
        {
            float a = g[i], b = i + 1 <= r ? g[i + 1] : 0;
            float w = a + b;
            pairs++;
            wOff[pairs] = w > 0 ? (i * a + (i + 1) * b) / w : i;
            wW[pairs] = w;
            if (pairs == 15) break;
        }
        // a truncated kernel (30 texels) no longer sums to 1: renormalise so a flat colour stays flat
        float tot = wW[0];
        for (int i = 1; i <= pairs; i++) tot += 2 * wW[i];
        for (int i = 0; i <= pairs; i++) wW[i] /= tot;
    }

    public void Blur(GpuTex src, GpuTex tmp, GpuTex dst, float sigmaTexels)
    {
        Weights(Math.Max(0.3f, sigmaTexels));
        NoBlend();
        for (int pass = 0; pass < 2; pass++)
        {
            GpuTex from = pass == 0 ? src : tmp, to = pass == 0 ? tmp : dst;
            Array.Clear(aux, 0, aux.Length);
            aux[0] = pass == 0 ? 1f / from.W : 0; aux[1] = pass == 0 ? 0 : 1f / from.H; aux[2] = pairs;
            for (int i = 0; i <= pairs; i++) { aux[8 + 4 * i] = wOff[i]; aux[8 + 4 * i + 1] = wW[i]; }
            SetAux();
            Bind(to, to.W, to.H, psBlur, IntPtr.Zero, from, null, null, null, null, null);
            draw(Ctx, GpuCom.P(3), IntPtr.Zero);
        }
    }

    /// Smoothed luminance: blend = how much of the new value goes in (1 = replace).
    public void Lum(GpuTex blurred, GpuTex lum, int canvasW, int canvasH, float blend)
    {
        Array.Clear(aux, 0, aux.Length);
        aux[0] = 4f / canvasW; aux[1] = 4f / canvasH;       // 4 canvas px between taps: 4x4 taps cover a 16 px block
        SetAux();
        float* bf = stackalloc float[4];
        bf[0] = bf[1] = bf[2] = bf[3] = blend;
        omSetBlend(Ctx, blendEma, (IntPtr)bf, GpuCom.P(0xFFFFFFFFu));
        Bind(lum, lum.W, lum.H, psLum, IntPtr.Zero, blurred, null, null, null, null, null);
        draw(Ctx, GpuCom.P(3), IntPtr.Zero);
        NoBlend();
    }

    public void Clear(GpuTex t, float r, float g, float b, float a)
    {
        float* c = stackalloc float[4];
        c[0] = r; c[1] = g; c[2] = b; c[3] = a;
        clearRtv(Ctx, t.Rtv, (IntPtr)c);
    }

    public void Flush() { flush(Ctx); }

    // ---------------------------------------------------------------- GPU timing (perf notes, --gpubench)
    IntPtr tsDisjoint, tsA, tsB;

    public void TimeBegin()
    {
        if (tsDisjoint == IntPtr.Zero)
        {
            var qd = new QUERY_DESC { Query = 3 /*TIMESTAMP_DISJOINT*/ };
            IntPtr q;
            GpuCom.Check(GpuCom.Fn<GF2>(Device, 24)(Device, (IntPtr)(&qd), (IntPtr)(&q)), "CreateQuery");
            tsDisjoint = q;
            qd.Query = 2; /*TIMESTAMP*/
            GpuCom.Check(GpuCom.Fn<GF2>(Device, 24)(Device, (IntPtr)(&qd), (IntPtr)(&q)), "CreateQuery");
            tsA = q;
            GpuCom.Check(GpuCom.Fn<GF2>(Device, 24)(Device, (IntPtr)(&qd), (IntPtr)(&q)), "CreateQuery");
            tsB = q;
        }
        begin(Ctx, tsDisjoint);
        end(Ctx, tsA);
    }

    /// GPU milliseconds since TimeBegin (waits for the GPU); -1 if the counter was disjoint.
    public double TimeEnd()
    {
        end(Ctx, tsB);
        end(Ctx, tsDisjoint);
        TS_DISJOINT dj;
        while (getData(Ctx, tsDisjoint, (IntPtr)(&dj), GpuCom.P(sizeof(TS_DISJOINT)), IntPtr.Zero) == 1) { }
        if (dj.Disjoint != 0 || dj.Frequency == 0) return -1;
        ulong a, b;
        while (getData(Ctx, tsA, (IntPtr)(&a), GpuCom.P(8), IntPtr.Zero) == 1) { }
        while (getData(Ctx, tsB, (IntPtr)(&b), GpuCom.P(8), IntPtr.Zero) == 1) { }
        return (double)(long)(b - a) * 1000.0 / dj.Frequency;
    }

    // ---------------------------------------------------------------- teardown
    /// Releases everything; returns the device's remaining reference count (0 = nothing leaked).
    public int Dispose2()
    {
        if (Ctx != IntPtr.Zero) { clearState(Ctx); flush(Ctx); }
        foreach (var t in owned) t.Release();
        owned.Clear();
        GpuCom.Release(ref tsDisjoint); GpuCom.Release(ref tsA); GpuCom.Release(ref tsB);
        foreach (var s in shaders.Values) { IntPtr p = s; GpuCom.Release(ref p); }
        shaders.Clear();
        vs = psDown = psBlur = psLum = IntPtr.Zero;
        foreach (var b in buffers) { IntPtr p = b; GpuCom.Release(ref p); }
        buffers.Clear();
        cbAux = IntPtr.Zero;
        GpuCom.Release(ref samp); GpuCom.Release(ref blendEma); GpuCom.Release(ref blendOver);
        GpuCom.Release(ref Ctx);
        GpuCom.Release(ref Adapter);
        GpuCom.Release(ref DxgiDevice);
        return GpuCom.Release(ref Device);
    }

    public void Dispose() { Dispose2(); }
}
