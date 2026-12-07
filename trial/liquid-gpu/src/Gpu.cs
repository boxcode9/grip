// LiquidTrial - the D3D11 side: device on the adapter that owns the keyboard's monitor, shaders
// (compiled at run time with D3DCompile, bytecode cached next to the exe), textures and the passes:
//   backdrop -> 1/2 (-> 1/4) -> separable Gaussian -> smoothed luminance (EMA) -> the glass shader.
// Every COM pointer made here is released in Dispose (in reverse order); a device loss
// (DXGI_ERROR_DEVICE_REMOVED / RESET) is reported to the caller, which disposes and rebuilds.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

sealed class Tex
{
    public IntPtr T, Srv, Rtv;
    public int W, H;
    public void Release() { Com.Release(ref Rtv); Com.Release(ref Srv); Com.Release(ref T); }
}

sealed unsafe class Gpu : IDisposable
{
    public IntPtr Device, Ctx, DxgiDevice, Adapter, Factory2, Output;     // Output: IDXGIOutput of the keyboard's monitor (may be 0)
    public string AdapterName = "?";
    public W.RECT OutputRect;
    IntPtr vs, psDown, psBlur, psLum, psGlass, psOver, psDiff, psSynth;
    IntPtr samp, blendEma, cbMain, cbAux;
    readonly List<Tex> owned = new List<Tex>();

    // cached context methods (slot numbers: d3d11.h ID3D11DeviceContextVtbl)
    F3 vsSetShader, psSetShader, psSetSrv, psSetSamplers, psSetCb, omSetRt, omSetBlend;
    F1 iaSetTopology, iaSetLayout, begin, end;
    F2 draw, rsSetViewports, unmap, copyResource, clearRtv;
    F5 map;
    F8 copyRegion;
    F4 getData;
    F6 updateSub;
    F0 flush, clearState;

    public delegate void Stamps(int i);
    public static string ShaderSource, ShaderHeader;
    public static string CacheDir;

    // ---------------------------------------------------------------- device
    /// Device on the adapter whose output shows `monitor` (IntPtr.Zero = the default adapter).
    public Gpu(IntPtr monitor)
    {
        IntPtr f1;
        Com.Check(Dx.CreateDXGIFactory1(Com.IID_IDXGIFactory2, out f1), "CreateDXGIFactory1");
        Factory2 = f1;
        var enumA = Com.Fn<F2>(Factory2, 12);                          // IDXGIFactory1::EnumAdapters1
        for (uint ai = 0; Adapter == IntPtr.Zero; ai++)
        {
            IntPtr a;
            if (enumA(Factory2, Com.P(ai), (IntPtr)(&a)) < 0) break;
            var enumO = Com.Fn<F2>(a, 7);                              // IDXGIAdapter::EnumOutputs
            for (uint oi = 0; ; oi++)
            {
                IntPtr o;
                if (enumO(a, Com.P(oi), (IntPtr)(&o)) < 0) break;
                var od = new OUTPUT_DESC();
                IntPtr buf = Marshal.AllocHGlobal(96);
                try
                {
                    Com.Fn<F1>(o, 7)(o, buf);                         // IDXGIOutput::GetDesc
                    od = (OUTPUT_DESC)Marshal.PtrToStructure(buf, typeof(OUTPUT_DESC));
                }
                finally { Marshal.FreeHGlobal(buf); }
                if (monitor == IntPtr.Zero || od.Monitor == monitor)
                {
                    Adapter = a;
                    Output = o;
                    OutputRect = od.Desktop;
                    break;
                }
                Com.Release(ref o);
            }
            if (Adapter == IntPtr.Zero) Com.Release(ref a);
        }
        if (Adapter != IntPtr.Zero)
        {
            IntPtr buf = Marshal.AllocHGlobal(320);
            try
            {
                if (Com.Fn<F1>(Adapter, 10)(Adapter, buf) >= 0)        // IDXGIAdapter1::GetDesc1
                    AdapterName = ((ADAPTER_DESC1)Marshal.PtrToStructure(buf, typeof(ADAPTER_DESC1))).Description;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        int* levels = stackalloc int[2];
        levels[0] = 0xb100; levels[1] = 0xb000;
        IntPtr dev, ctx;
        int got;
        int hr = Dx.D3D11CreateDevice(Adapter, Adapter == IntPtr.Zero ? 1 /*HARDWARE*/ : 0 /*UNKNOWN*/, IntPtr.Zero, 0x20 /*BGRA*/, (IntPtr)levels, 2, 7, out dev, out got, out ctx);
        Com.Check(hr, "D3D11CreateDevice");
        Device = dev;
        Ctx = ctx;
        Com.Check(Com.QI(Device, Com.IID_IDXGIDevice, out DxgiDevice), "QI IDXGIDevice");
        IntPtr d1;
        if (Com.QI(Device, Com.IID_IDXGIDevice1, out d1) >= 0) { Com.Fn<F1>(d1, 12)(d1, Com.P(Environment.GetEnvironmentVariable("LT_LAT") == "1" ? 1 : 2)); Com.Release(ref d1); }   // SetMaximumFrameLatency(2): with Present(0) a second queued frame keeps every compositor tick fed (LT_LAT=1 = old)

        vsSetShader = Com.Fn<F3>(Ctx, 11); psSetShader = Com.Fn<F3>(Ctx, 9); psSetSrv = Com.Fn<F3>(Ctx, 8);
        psSetSamplers = Com.Fn<F3>(Ctx, 10); psSetCb = Com.Fn<F3>(Ctx, 16); omSetRt = Com.Fn<F3>(Ctx, 33);
        omSetBlend = Com.Fn<F3>(Ctx, 35); iaSetTopology = Com.Fn<F1>(Ctx, 24); iaSetLayout = Com.Fn<F1>(Ctx, 17);
        begin = Com.Fn<F1>(Ctx, 27); end = Com.Fn<F1>(Ctx, 28); draw = Com.Fn<F2>(Ctx, 13);
        rsSetViewports = Com.Fn<F2>(Ctx, 44); unmap = Com.Fn<F2>(Ctx, 15); copyResource = Com.Fn<F2>(Ctx, 47);
        clearRtv = Com.Fn<F2>(Ctx, 50); map = Com.Fn<F5>(Ctx, 14); copyRegion = Com.Fn<F8>(Ctx, 46);
        getData = Com.Fn<F4>(Ctx, 29); updateSub = Com.Fn<F6>(Ctx, 48); flush = Com.Fn<F0>(Ctx, 111); clearState = Com.Fn<F0>(Ctx, 110);

        BuildPipeline();
    }

    public int RemovedReason() { return Com.Fn<F0>(Device, 39)(Device); }   // ID3D11Device::GetDeviceRemovedReason

    // ---------------------------------------------------------------- shaders
    public static double CompileMs;

    byte[] Compile(string entry, string target)
    {
        string src = ShaderHeader + ShaderSource;
        string key;
        using (var sha = System.Security.Cryptography.SHA1.Create())
            key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(src + "|" + entry + "|" + target + "|O3"))).Replace("-", "").Substring(0, 24);
        string file = CacheDir == null ? null : Path.Combine(CacheDir, entry + "-" + key + ".cso");
        if (file != null && File.Exists(file)) return File.ReadAllBytes(file);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        IntPtr code, err;
        byte[] bytes = Encoding.ASCII.GetBytes(src);
        int hr = Dx.D3DCompile(bytes, (UIntPtr)bytes.Length, "glass.hlsl", IntPtr.Zero, IntPtr.Zero, entry, target, 1u << 15 /*O3*/, 0, out code, out err);
        string msg = err != IntPtr.Zero ? Encoding.ASCII.GetString(Dx.BlobBytes(err)).TrimEnd('\0') : "";
        Com.Release(ref err);
        if (hr < 0) { Com.Release(ref code); throw new Exception("shader " + entry + ": " + msg); }
        var b = Dx.BlobBytes(code);
        Com.Release(ref code);
        CompileMs += sw.Elapsed.TotalMilliseconds;
        if (file != null)
        {
            try
            {
                Directory.CreateDirectory(CacheDir);
                foreach (var old in Directory.GetFiles(CacheDir, entry + "-*.cso")) File.Delete(old);
                File.WriteAllBytes(file, b);
            }
            catch (Exception) { }
        }
        return b;
    }

    IntPtr Shader(string entry, bool pixel)
    {
        var b = Compile(entry, pixel ? "ps_5_0" : "vs_5_0");
        IntPtr s;
        fixed (byte* p = b) Com.Check(Com.Fn<F4>(Device, pixel ? 15 : 12)(Device, (IntPtr)p, (IntPtr)b.Length, IntPtr.Zero, (IntPtr)(&s)), "Create shader " + entry);
        return s;
    }

    public const int AuxFloats = 4 * (2 + 16);

    void BuildPipeline()
    {
        vs = Shader("VS", false);
        psDown = Shader("PS_Down", true);
        psBlur = Shader("PS_Blur", true);
        psLum = Shader("PS_Lum", true);
        psGlass = Shader("PS_Glass", true);
        psOver = Shader("PS_Over", true);
        psDiff = Shader("PS_Diff", true);
        psSynth = Shader("PS_Synth", true);
        var sd = new SAMPLER_DESC { Filter = 0x15, AddressU = 3, AddressV = 3, AddressW = 3, MaxAnisotropy = 1, ComparisonFunc = 1, MaxLOD = float.MaxValue };
        IntPtr s;
        Com.Check(Com.Fn<F2>(Device, 23)(Device, (IntPtr)(&sd), (IntPtr)(&s)), "CreateSamplerState");
        samp = s;
        var bd = new BLEND_DESC();
        bd.RT0 = new RT_BLEND { BlendEnable = 1, SrcBlend = 14 /*BLEND_FACTOR*/, DestBlend = 15 /*INV_BLEND_FACTOR*/, BlendOp = 1, SrcBlendAlpha = 2, DestBlendAlpha = 1, BlendOpAlpha = 1, WriteMask = 0xF };
        Com.Check(Com.Fn<F2>(Device, 20)(Device, (IntPtr)(&bd), (IntPtr)(&s)), "CreateBlendState");
        blendEma = s;
        cbMain = Buffer(Scene.NC * 16);
        cbAux = Buffer(AuxFloats * 4);
    }

    IntPtr Buffer(int bytes)
    {
        var d = new BUFFER_DESC { ByteWidth = (uint)((bytes + 15) / 16 * 16), Usage = Dx.USAGE_DYNAMIC, BindFlags = Dx.BIND_CB, CPUAccessFlags = Dx.CPU_WRITE };
        IntPtr b;
        Com.Check(Com.Fn<F3>(Device, 3)(Device, (IntPtr)(&d), IntPtr.Zero, (IntPtr)(&b)), "CreateBuffer");
        return b;
    }

    // ---------------------------------------------------------------- textures
    public Tex Texture(int w, int h, uint fmt, bool rt, bool srv, uint usage, uint cpu, IntPtr data, int pitch)
    {
        var d = new TEX2D_DESC { Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = fmt, SampleCount = 1, Usage = usage,
                                 BindFlags = (rt ? Dx.BIND_RTV : 0) | (srv ? Dx.BIND_SRV : 0), CPUAccessFlags = cpu };
        var init = new SUBRESOURCE_DATA { pSysMem = data, SysMemPitch = (uint)pitch };
        IntPtr t;
        Com.Check(Com.Fn<F3>(Device, 5)(Device, (IntPtr)(&d), data == IntPtr.Zero ? IntPtr.Zero : (IntPtr)(&init), (IntPtr)(&t)), "CreateTexture2D " + w + "x" + h);
        var x = new Tex { T = t, W = w, H = h };
        IntPtr v;
        if (srv) { Com.Check(Com.Fn<F3>(Device, 7)(Device, t, IntPtr.Zero, (IntPtr)(&v)), "CreateSRV"); x.Srv = v; }
        if (rt) { Com.Check(Com.Fn<F3>(Device, 9)(Device, t, IntPtr.Zero, (IntPtr)(&v)), "CreateRTV"); x.Rtv = v; }
        owned.Add(x);
        return x;
    }

    public Tex Target(int w, int h) { return Texture(w, h, Dx.FMT_B8G8R8A8, true, true, Dx.USAGE_DEFAULT, 0, IntPtr.Zero, 0); }

    public Tex FromPixels(int[] px, int w, int h)
    {
        fixed (int* p = px) return Texture(w, h, Dx.FMT_B8G8R8A8, false, true, Dx.USAGE_DEFAULT, 0, (IntPtr)p, w * 4);
    }

    public Tex Staging(int w, int h) { return Texture(w, h, Dx.FMT_B8G8R8A8, false, false, Dx.USAGE_STAGING, Dx.CPU_READ, IntPtr.Zero, 0); }

    /// An RTV over a texture made elsewhere (the swap chain's back buffer).
    public Tex Wrap(IntPtr texture, int w, int h)
    {
        IntPtr v;
        Com.Check(Com.Fn<F3>(Device, 9)(Device, texture, IntPtr.Zero, (IntPtr)(&v)), "CreateRTV (back buffer)");
        var x = new Tex { T = texture, Rtv = v, W = w, H = h };
        owned.Add(x);
        return x;
    }

    public void Free(Tex t)
    {
        if (t == null) return;
        owned.Remove(t);
        t.Release();
    }

    public void Upload(Tex t, int[] px)
    {
        fixed (int* p = px) updateSub(Ctx, t.T, IntPtr.Zero, IntPtr.Zero, (IntPtr)p, Com.P(t.W * 4), IntPtr.Zero);
    }

    public void Copy(Tex dst, Tex src) { copyResource(Ctx, dst.T, src.T); }

    /// src's (sx, sy, w, h) into dst at (dx, dy); srcTex may be any texture of the same format.
    public void CopyRegion(IntPtr dst, int dx, int dy, IntPtr src, int sx, int sy, int w, int h)
    {
        if (w <= 0 || h <= 0) return;
        var b = new BOX { Left = (uint)sx, Top = (uint)sy, Front = 0, Right = (uint)(sx + w), Bottom = (uint)(sy + h), Back = 1 };
        copyRegion(Ctx, dst, IntPtr.Zero, Com.P(dx), Com.P(dy), IntPtr.Zero, src, IntPtr.Zero, (IntPtr)(&b));
    }

    /// Reads a staging texture into px (w*h BGRA, top-down). False if the GPU is not done (noWait).
    public bool Read(Tex staging, byte[] px, bool wait)
    {
        MAPPED m;
        int hr;
        while (true)
        {
            hr = map(Ctx, staging.T, IntPtr.Zero, Com.P(Dx.MAP_READ), Com.P(wait ? 0 : 0x100000 /*DO_NOT_WAIT*/), (IntPtr)(&m));
            if (hr == Dx.DXGI_ERROR_WAS_STILL_DRAWING && !wait) return false;
            break;
        }
        Com.Check(hr, "Map staging");
        try
        {
            int row = staging.W * 4;
            for (int y = 0; y < staging.H; y++) Marshal.Copy(m.pData + (int)(y * m.RowPitch), px, y * row, row);
        }
        finally { unmap(Ctx, staging.T, IntPtr.Zero); }
        return true;
    }

    // ---------------------------------------------------------------- constants
    public void SetMain(float[] c)
    {
        MAPPED m;
        Com.Check(map(Ctx, cbMain, IntPtr.Zero, Com.P(Dx.MAP_WRITE_DISCARD), IntPtr.Zero, (IntPtr)(&m)), "Map cb");
        Marshal.Copy(c, 0, m.pData, c.Length);
        unmap(Ctx, cbMain, IntPtr.Zero);
    }

    readonly float[] aux = new float[AuxFloats];

    void SetAux()
    {
        MAPPED m;
        Com.Check(map(Ctx, cbAux, IntPtr.Zero, Com.P(Dx.MAP_WRITE_DISCARD), IntPtr.Zero, (IntPtr)(&m)), "Map aux");
        Marshal.Copy(aux, 0, m.pData, aux.Length);
        unmap(Ctx, cbAux, IntPtr.Zero);
    }

    // ---------------------------------------------------------------- passes
    IntPtr[] srvs = new IntPtr[4];
    static readonly float[] zero4 = new float[4];

    void Bind(Tex target, IntPtr ps, Tex t0, Tex t1, Tex t2, Tex t3)
    {
        IntPtr rtv = target.Rtv;
        IntPtr nul = IntPtr.Zero;
        // unbind the inputs first (a texture can't be a target and an input at once)
        IntPtr* none = stackalloc IntPtr[4];
        psSetSrv(Ctx, IntPtr.Zero, Com.P(4), (IntPtr)none);
        omSetRt(Ctx, Com.P(1), (IntPtr)(&rtv), IntPtr.Zero);
        var vp = new VIEWPORT { Width = target.W, Height = target.H, MaxDepth = 1 };
        rsSetViewports(Ctx, Com.P(1), (IntPtr)(&vp));
        iaSetLayout(Ctx, IntPtr.Zero);
        iaSetTopology(Ctx, Com.P(4));
        vsSetShader(Ctx, vs, IntPtr.Zero, IntPtr.Zero);
        psSetShader(Ctx, ps, IntPtr.Zero, IntPtr.Zero);
        IntPtr s = samp;
        psSetSamplers(Ctx, IntPtr.Zero, Com.P(1), (IntPtr)(&s));
        IntPtr* cbs = stackalloc IntPtr[2];
        cbs[0] = cbMain; cbs[1] = cbAux;
        psSetCb(Ctx, IntPtr.Zero, Com.P(2), (IntPtr)cbs);
        IntPtr* v = stackalloc IntPtr[4];
        v[0] = t0 == null ? nul : t0.Srv; v[1] = t1 == null ? nul : t1.Srv; v[2] = t2 == null ? nul : t2.Srv; v[3] = t3 == null ? nul : t3.Srv;
        psSetSrv(Ctx, IntPtr.Zero, Com.P(4), (IntPtr)v);
    }

    void Draw() { draw(Ctx, Com.P(3), IntPtr.Zero); }

    void NoBlend() { fixed (float* f = zero4) omSetBlend(Ctx, IntPtr.Zero, (IntPtr)f, Com.P(0xFFFFFFFFu)); }

    public void Down(Tex src, Tex dst)
    {
        NoBlend();
        Bind(dst, psDown, src, null, null, null);
        Draw();
    }

    // Gaussian weights for sigma (in texels of the blurred texture), as linear-sampled pairs
    float lastSigma = -1;
    int pairs;
    readonly float[] wOff = new float[16], wW = new float[16];

    void Weights(float sigma)
    {
        if (Math.Abs(sigma - lastSigma) < 1e-4f) return;
        lastSigma = sigma;
        int r = Math.Min(30, Math.Max(1, (int)Math.Ceiling(sigma * 3)));
        var g = new float[r + 1];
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
    }

    public void Blur(Tex src, Tex tmp, Tex dst, float sigmaTexels)
    {
        Weights(Math.Max(0.3f, sigmaTexels));
        NoBlend();
        for (int pass = 0; pass < 2; pass++)
        {
            Tex from = pass == 0 ? src : tmp, to = pass == 0 ? tmp : dst;
            Array.Clear(aux, 0, aux.Length);
            aux[0] = pass == 0 ? 1f / from.W : 0; aux[1] = pass == 0 ? 0 : 1f / from.H; aux[2] = pairs;
            for (int i = 0; i <= pairs; i++) { aux[8 + 4 * i] = wOff[i]; aux[8 + 4 * i + 1] = wW[i]; }
            SetAux();
            Bind(to, psBlur, from, null, null, null);
            Draw();
        }
    }

    /// Smoothed luminance: blend = how much of the new value goes in (1 = replace).
    public void Lum(Tex blurred, Tex lum, int canvasW, int canvasH, float blend)
    {
        Array.Clear(aux, 0, aux.Length);
        aux[0] = 4f / canvasW; aux[1] = 4f / canvasH;       // 4 canvas px between taps: 4x4 taps cover a 16 px block
        SetAux();
        float* bf = stackalloc float[4];
        bf[0] = bf[1] = bf[2] = bf[3] = blend;
        omSetBlend(Ctx, blendEma, (IntPtr)bf, Com.P(0xFFFFFFFFu));
        Bind(lum, psLum, blurred, null, null, null);
        Draw();
        NoBlend();
    }

    public void Glass(Tex target, Tex sharp, Tex blurred, Tex lum, Tex atlas)
    {
        NoBlend();
        Bind(target, psGlass, sharp, blurred, lum, atlas);
        Draw();
    }

    public void Clear(Tex t, float r, float g, float b, float a)
    {
        float* c = stackalloc float[4];
        c[0] = r; c[1] = g; c[2] = b; c[3] = a;
        clearRtv(Ctx, t.Rtv, (IntPtr)c);
    }

    /// The recorder's DWM: the keyboard (premultiplied) over the desktop at (x, y).
    public void Over(Tex target, Tex desktop, Tex keyboard, int x, int y)
    {
        Array.Clear(aux, 0, aux.Length);
        aux[0] = x; aux[1] = y; aux[2] = keyboard.W; aux[3] = keyboard.H;
        SetAux();
        NoBlend();
        Bind(target, psOver, desktop, null, keyboard, null);
        Draw();
    }

    /// The synthetic desktop for the recorder / bench: wallpaper, a scrolling page, a moving card.
    public void Synth(Tex target, Tex page, float time, float scroll, float[] pageRect, float[] card)
    {
        Array.Clear(aux, 0, aux.Length);
        aux[0] = time; aux[1] = scroll; aux[2] = target.W; aux[3] = target.H;
        for (int i = 0; i < 4; i++) { aux[4 + i] = pageRect[i]; aux[8 + i] = card[i]; }
        aux[12] = page.W; aux[13] = page.H;
        SetAux();
        NoBlend();
        Bind(target, psSynth, null, page, null, null);
        Draw();
    }

    // ---------------------------------------------------------------- change detection (occlusion query)
    IntPtr diffQuery;
    bool diffPending;

    public void DiffBegin(Tex target, Tex fresh, Tex current)
    {
        if (diffQuery == IntPtr.Zero)
        {
            var qd = new QUERY_DESC { Query = 1 /*OCCLUSION*/ };
            IntPtr q;
            Com.Check(Com.Fn<F2>(Device, 24)(Device, (IntPtr)(&qd), (IntPtr)(&q)), "CreateQuery");
            diffQuery = q;
        }
        NoBlend();
        begin(Ctx, diffQuery);
        Bind(target, psDiff, fresh, current, null, null);
        Draw();
        end(Ctx, diffQuery);
        diffPending = true;
    }

    /// -1 = not ready, else changed pixel count.
    public long DiffResult()
    {
        if (!diffPending) return -1;
        ulong n;
        int hr = getData(Ctx, diffQuery, (IntPtr)(&n), Com.P(8), Com.P(1));
        if (hr != 0) return -1;
        diffPending = false;
        return (long)n;
    }

    // ---------------------------------------------------------------- GPU timing
    IntPtr[] tsDisjoint = new IntPtr[4];
    IntPtr[,] ts = new IntPtr[4, 4];
    int tsFrame;

    public void TimingBegin()
    {
        int f = tsFrame & 3;
        if (tsDisjoint[f] == IntPtr.Zero)
        {
            var qd = new QUERY_DESC { Query = 3 /*TIMESTAMP_DISJOINT*/ };
            IntPtr q;
            Com.Check(Com.Fn<F2>(Device, 24)(Device, (IntPtr)(&qd), (IntPtr)(&q)), "CreateQuery");
            tsDisjoint[f] = q;
            for (int i = 0; i < 4; i++)
            {
                qd.Query = 2; /*TIMESTAMP*/
                Com.Check(Com.Fn<F2>(Device, 24)(Device, (IntPtr)(&qd), (IntPtr)(&q)), "CreateQuery");
                ts[f, i] = q;
            }
        }
        begin(Ctx, tsDisjoint[f]);
    }

    public void Stamp(int i) { end(Ctx, ts[tsFrame & 3, i]); }

    public void TimingEnd() { end(Ctx, tsDisjoint[tsFrame & 3]); tsFrame++; }

    /// Waits for the timings of the frame `back` frames ago: ms between stamps (0-1, 1-2, 2-3).
    public bool Timings(int back, double[] ms)
    {
        int f = (tsFrame - back) & 3;
        if (tsDisjoint[f] == IntPtr.Zero) return false;
        TS_DISJOINT dj;
        while (getData(Ctx, tsDisjoint[f], (IntPtr)(&dj), Com.P(sizeof(TS_DISJOINT)), IntPtr.Zero) == 1) { }
        if (dj.Disjoint != 0 || dj.Frequency == 0) return false;
        var t = new ulong[4];
        for (int i = 0; i < 4; i++)
        {
            ulong v;
            while (getData(Ctx, ts[f, i], (IntPtr)(&v), Com.P(8), IntPtr.Zero) == 1) { }
            t[i] = v;
        }
        for (int i = 0; i < 3; i++) ms[i] = (double)(long)(t[i + 1] - t[i]) * 1000.0 / dj.Frequency;
        return true;
    }

    public void Flush() { flush(Ctx); }

    // ---------------------------------------------------------------- teardown
    public int Dispose2()
    {
        if (Ctx != IntPtr.Zero) { clearState(Ctx); flush(Ctx); }
        foreach (var t in owned) t.Release();
        owned.Clear();
        for (int f = 0; f < 4; f++)
        {
            Com.Release(ref tsDisjoint[f]);
            for (int i = 0; i < 4; i++) { IntPtr q = ts[f, i]; Com.Release(ref q); ts[f, i] = IntPtr.Zero; }
        }
        Com.Release(ref diffQuery);
        Com.Release(ref vs); Com.Release(ref psDown); Com.Release(ref psBlur); Com.Release(ref psLum); Com.Release(ref psGlass);
        Com.Release(ref psOver); Com.Release(ref psDiff); Com.Release(ref psSynth);
        Com.Release(ref samp); Com.Release(ref blendEma); Com.Release(ref cbMain); Com.Release(ref cbAux);
        Com.Release(ref Ctx);
        Com.Release(ref DxgiDevice);
        int left = Com.Release(ref Device);                             // 0 = nothing of ours still holds the device
        Com.Release(ref Output);
        Com.Release(ref Adapter);
        Com.Release(ref Factory2);
        return left;
    }

    public void Dispose() { Dispose2(); }
}
