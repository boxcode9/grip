// Octo GPU glass - the live backdrop: Windows.Graphics.Capture of the top-level window under an overlay
// (raw WinRT COM: RoGetActivationFactory + vtable calls, no projections). A per-window capture never
// contains our overlay, so there is no feedback loop and the overlay stays visible to stream capture
// (Rubylight). Outside that window's rect the open-time snapshot stands in.
// Ported from trial\liquid-gpu\src\Capture.cs; DXGI desktop duplication was left behind on purpose:
// it needs WDA_EXCLUDEFROMCAPTURE, which hides the overlay from streams.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

sealed unsafe class GpuWindowCapture : IDisposable
{
    IntPtr interop, statics, rtDevice, item, pool, session;
    public IntPtr Target;
    public string Error = "";
    int poolW, poolH;
    public int Frames, LastW, LastH;
    /// Frames the capture had queued that were dropped unseen for a newer one (tests, log).
    public int Skipped;
    /// MinUpdateInterval was set to 1 ms (Windows 11 24H2+): Windows sends every frame the window draws.
    public bool Uncapped;
    public GpuW.RECT LastCopy;                // keyboard-local rect the last frame wrote
    public bool BorderOff;

    // vtable slots (windows.graphics.capture.h; IInspectable adds 3, 4, 5)
    const int Interop_CreateForWindow = 3, Item_get_Size = 7, Statics2_CreateFreeThreaded = 6, Pool_Recreate = 6, Pool_TryGetNextFrame = 7,
              Pool_CreateCaptureSession = 10, Session_StartCapture = 6, Session2_put_Cursor = 7, Session3_put_Border = 7, Session5_put_MinUpdateInterval = 7,
              Frame_get_Surface = 6, Frame_get_ContentSize = 8, Access_GetInterface = 3, Closable_Close = 6;

    /// The capture border (the yellow frame Windows draws around a captured window) could not be
    /// turned off here: live glass stays off for good (a border flashing behind the keyboard is worse
    /// than a still picture).
    public static volatile bool BorderStuck;

    static readonly uint ownPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
    /// A window of this process.
    internal static bool Ours(IntPtr h) { uint pid; Native.GetWindowThreadProcessId(h, out pid); return pid == ownPid; }

    public static bool Supported(out string why)
    {
        why = "";
        if (BorderStuck) { why = "the capture border cannot be turned off on this Windows"; return false; }
        IntPtr f;
        int hr = GpuCom.Factory("Windows.Graphics.Capture.GraphicsCaptureItem", GpuCom.IID_IGraphicsCaptureItemInterop, out f);
        if (hr < 0) { why = "no capture interop 0x" + hr.ToString("X8"); return false; }
        GpuCom.Release(ref f);
        return true;
    }

    /// Starts capturing hwnd with the device's D3D. False (and Error) if it can't.
    public bool Start(GpuDevice g, IntPtr hwnd)
    {
        Stop();
        Target = hwnd;
        try
        {
            if (interop == IntPtr.Zero)
            {
                GpuCom.Check(GpuCom.Factory("Windows.Graphics.Capture.GraphicsCaptureItem", GpuCom.IID_IGraphicsCaptureItemInterop, out interop), "capture item factory");
                GpuCom.Check(GpuCom.Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", GpuCom.IID_IDirect3D11CaptureFramePoolStatics2, out statics), "frame pool factory");
                GpuCom.Check(GpuDx.CreateDirect3D11DeviceFromDXGIDevice(g.DxgiDevice, out rtDevice), "CreateDirect3D11DeviceFromDXGIDevice");
            }
            IntPtr it;
            GpuCom.Check(GpuCom.Fn<GF3>(interop, Interop_CreateForWindow)(interop, hwnd, GpuCom.IID_IGraphicsCaptureItem, (IntPtr)(&it)), "CreateForWindow");
            item = it;
            long size;
            GpuCom.Check(GpuCom.Fn<GF1>(item, Item_get_Size)(item, (IntPtr)(&size)), "item size");
            poolW = (int)(size & 0xFFFFFFFF); poolH = (int)(size >> 32);
            if (poolW <= 0 || poolH <= 0) throw new Exception("empty window");
            IntPtr pl;
            GpuCom.Check(GpuCom.Fn<GF5>(statics, Statics2_CreateFreeThreaded)(statics, rtDevice, GpuCom.P(87), GpuCom.P(2), GpuCom.P(size), (IntPtr)(&pl)), "CreateFreeThreaded");
            pool = pl;
            IntPtr se;
            GpuCom.Check(GpuCom.Fn<GF2>(pool, Pool_CreateCaptureSession)(pool, item, (IntPtr)(&se)), "CreateCaptureSession");
            session = se;
            IntPtr s2, s3;
            if (GpuCom.QI(session, GpuCom.IID_IGraphicsCaptureSession2, out s2) >= 0) { GpuCom.Fn<GF1>(s2, Session2_put_Cursor)(s2, IntPtr.Zero); GpuCom.Release(ref s2); }
            BorderOff = false;
            if (GpuCom.QI(session, GpuCom.IID_IGraphicsCaptureSession3, out s3) >= 0) { BorderOff = GpuCom.Fn<GF1>(s3, Session3_put_Border)(s3, IntPtr.Zero) >= 0; GpuCom.Release(ref s3); }
            if (!BorderOff) { BorderStuck = true; throw new Exception("the capture border cannot be turned off on this Windows"); }
            // Round 6: no rate cap from Windows - the glass follows the window at the display's rate
            // (H9: 120 Hz at least; this PC runs 180 Hz). 1 ms in 100 ns units. Older Windows: no such
            // setting, and no cap either.
            IntPtr s5;
            Uncapped = false;
            if (GpuCom.QI(session, GpuCom.IID_IGraphicsCaptureSession5, out s5) >= 0) { Uncapped = GpuCom.Fn<GF1>(s5, Session5_put_MinUpdateInterval)(s5, GpuCom.P(10000L)) >= 0; GpuCom.Release(ref s5); }
            GpuCom.Check(GpuCom.Fn<GF0>(session, Session_StartCapture)(session), "StartCapture");
            Frames = 0;
            Error = "";
            return true;
        }
        catch (Exception ex) { Error = ex.Message; Stop(); return false; }
    }

    /// Takes the newest frame, if any, and copies the part of the window under the keyboard into
    /// sharp (after restoring the snapshot underneath). kb: the keyboard's screen rect.
    public bool Poll(GpuDevice g, GpuTex sharp, GpuTex snap, GpuW.RECT kb, out bool lost)
    {
        lost = false;
        if (pool == IntPtr.Zero) return false;
        IntPtr frame;
        int hr = GpuCom.Fn<GF1>(pool, Pool_TryGetNextFrame)(pool, (IntPtr)(&frame));
        if (hr < 0) { lost = true; Error = "TryGetNextFrame 0x" + hr.ToString("X8"); return false; }
        if (frame == IntPtr.Zero) return false;
        // Round 6: only the newest frame counts. One tick can find two queued (the window drew twice
        // between compositor ticks); showing the older one would put the glass a frame behind.
        for (int n = 0; n < 4; n++)
        {
            IntPtr newer;
            if (GpuCom.Fn<GF1>(pool, Pool_TryGetNextFrame)(pool, (IntPtr)(&newer)) < 0 || newer == IntPtr.Zero) break;
            CloseFrame(ref frame);
            frame = newer;
            Skipped++;
        }
        IntPtr surface = IntPtr.Zero, access = IntPtr.Zero, tex = IntPtr.Zero;
        bool copied = false;
        try
        {
            long cs;
            GpuCom.Fn<GF1>(frame, Frame_get_ContentSize)(frame, (IntPtr)(&cs));
            int cw = (int)(cs & 0xFFFFFFFF), ch = (int)(cs >> 32);
            LastW = cw; LastH = ch;
            if (GpuCom.Fn<GF1>(frame, Frame_get_Surface)(frame, (IntPtr)(&surface)) < 0) return false;
            if (GpuCom.QI(surface, GpuCom.IID_IDirect3DDxgiInterfaceAccess, out access) < 0) return false;
            IntPtr t;
            if (GpuCom.Fn<GF2>(access, Access_GetInterface)(access, GpuCom.IID_ID3D11Texture2D, (IntPtr)(&t)) < 0) return false;
            tex = t;
            GpuW.RECT wr;
            if (GpuW.DwmGetWindowAttribute(Target, 9 /*EXTENDED_FRAME_BOUNDS*/, out wr, 16) != 0) GpuW.GetWindowRect(Target, out wr);
            int vw = Math.Min(cw, poolW), vh = Math.Min(ch, poolH);
            int x0 = Math.Max(kb.L, wr.L), y0 = Math.Max(kb.T, wr.T), x1 = Math.Min(kb.R, Math.Min(wr.R, wr.L + vw)), y1 = Math.Min(kb.B, Math.Min(wr.B, wr.T + vh));
            g.Copy(sharp, snap);
            if (x1 > x0 && y1 > y0) g.CopyRegion(sharp.T, x0 - kb.L, y0 - kb.T, tex, x0 - wr.L, y0 - wr.T, x1 - x0, y1 - y0);
            LastCopy = new GpuW.RECT { L = Math.Max(0, x0 - kb.L), T = Math.Max(0, y0 - kb.T), R = Math.Max(0, x1 - kb.L), B = Math.Max(0, y1 - kb.T) };
            copied = true;
            Frames++;
            if (cw != poolW || ch != poolH)
            {
                poolW = cw; poolH = ch;
                long size = ((long)ch << 32) | (uint)cw;
                GpuCom.Fn<GF4>(pool, Pool_Recreate)(pool, rtDevice, GpuCom.P(87), GpuCom.P(2), GpuCom.P(size));
            }
        }
        finally
        {
            GpuCom.Release(ref tex);
            GpuCom.Release(ref access);
            GpuCom.Release(ref surface);
            CloseFrame(ref frame);
        }
        return copied;
    }

    static void CloseFrame(ref IntPtr frame)
    {
        IntPtr cl;
        if (GpuCom.QI(frame, GpuCom.IID_IClosable, out cl) >= 0) { GpuCom.Fn<GF0>(cl, Closable_Close)(cl); GpuCom.Release(ref cl); }
        GpuCom.Release(ref frame);
    }

    public void Stop()
    {
        IntPtr cl;
        if (session != IntPtr.Zero && GpuCom.QI(session, GpuCom.IID_IClosable, out cl) >= 0) { GpuCom.Fn<GF0>(cl, Closable_Close)(cl); GpuCom.Release(ref cl); }
        if (pool != IntPtr.Zero && GpuCom.QI(pool, GpuCom.IID_IClosable, out cl) >= 0) { GpuCom.Fn<GF0>(cl, Closable_Close)(cl); GpuCom.Release(ref cl); }
        GpuCom.Release(ref session);
        GpuCom.Release(ref pool);
        GpuCom.Release(ref item);
        Target = IntPtr.Zero;
    }

    public void Dispose()
    {
        Stop();
        GpuCom.Release(ref rtDevice);
        GpuCom.Release(ref statics);
        GpuCom.Release(ref interop);
    }

    /// The top-level window under screen point (x, y), skipping ours and see-through overlays.
    /// IntPtr.Zero over the desktop (then the snapshot is the backdrop).
    public static IntPtr WindowUnder(int x, int y, IntPtr self)
    {
        IntPtr shell = GpuW.GetShellWindow();
        for (IntPtr h = GpuW.GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GpuW.GetWindow(h, GpuW.GW_HWNDNEXT))
        {
            if (h == self || !GpuW.IsWindowVisible(h) || GpuW.IsIconic(h)) continue;
            int ex = GpuW.GetWindowLong(h, GpuW.GWL_EXSTYLE);
            if ((ex & GpuW.WS_EX_TRANSPARENT) != 0 || (ex & GpuW.WS_EX_TOOLWINDOW) != 0 || (ex & GpuW.WS_EX_NOACTIVATE) != 0) continue;
            int cloaked;
            if (GpuW.DwmGetWindowAttribute(h, 14 /*CLOAKED*/, out cloaked, 4) == 0 && cloaked != 0) continue;
            if ((ex & GpuW.WS_EX_LAYERED) != 0)
            {
                uint key, flags; byte alpha;
                if (GpuW.GetLayeredWindowAttributes(h, out key, out alpha, out flags) && (flags & 2) != 0 && alpha < 20) continue;
            }
            GpuW.RECT r;
            if (GpuW.DwmGetWindowAttribute(h, 9, out r, 16) != 0 && !GpuW.GetWindowRect(h, out r)) continue;
            if (r.W < 80 || r.H < 80) continue;
            if (x < r.L || x >= r.R || y < r.T || y >= r.B) continue;
            if (h == shell) return IntPtr.Zero;
            string cls = GpuW.ClassOf(h);
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return IntPtr.Zero;
            // never a window of Octo itself (Settings): its UI thread may be waiting for the render
            // thread, which would be waiting for that window's frames. The snapshot stands in.
            if (Ours(h)) return IntPtr.Zero;
            return h;
        }
        return IntPtr.Zero;
    }
}

/// Round 6b (H9: no half second before the glass goes live): a capture is started on a thread of its
/// own, from the overlay's first frame, so the render thread never waits for one (a start can take
/// half a second) and nothing waits for the open animation. The render thread takes the capture on at
/// the first tick after it runs; until then the open-time snapshot stands in.
sealed class GpuCaptureStart
{
    public readonly IntPtr Target;
    public readonly int Gen;
    public volatile bool Done;
    public bool Ok;
    public string Error = "";
    public double Ms;
    public GpuWindowCapture Cap;
    bool abandoned;
    readonly GpuDevice dev;

    static readonly Queue<GpuCaptureStart> queue = new Queue<GpuCaptureStart>();
    static readonly AutoResetEvent wake = new AutoResetEvent(false);
    static Thread thread;
    /// Starts the starter thread has run this session (tests).
    public static int Started;

    GpuCaptureStart(GpuDevice d, IntPtr hwnd) { dev = d; Target = hwnd; Gen = GpuHost.Generation; }

    /// Queues a start of hwnd's capture on device d (render thread).
    public static GpuCaptureStart Begin(GpuDevice d, IntPtr hwnd)
    {
        var r = new GpuCaptureStart(d, hwnd);
        lock (queue)
        {
            queue.Enqueue(r);
            if (thread == null)
            {
                thread = new Thread(Run) { IsBackground = true, Name = "Octo capture starter", Priority = ThreadPriority.AboveNormal };
                thread.Start();
            }
        }
        wake.Set();
        return r;
    }

    static void Run()
    {
        GpuCom.InitThread();
        while (true)
        {
            wake.WaitOne();
            while (true)
            {
                GpuCaptureStart r;
                lock (queue) { if (queue.Count == 0) break; r = queue.Dequeue(); }
                try { r.Work(); }
                catch (Exception ex) { Fault.Note("capture start", ex); r.Done = true; }
            }
        }
    }

    void Work()
    {
        lock (this) if (abandoned) { Done = true; return; }
        long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
        GpuWindowCapture c = null;
        bool ok = false;
        string err = "";
        if (Gen == GpuHost.Generation)
        {
            c = new GpuWindowCapture();
            try { ok = c.Start(dev, Target); err = c.Error; }
            catch (Exception ex) { ok = false; err = ex.Message; }
        }
        else err = "the device changed";
        if (!ok && c != null) { Release(c); c = null; }
        Ms = (System.Diagnostics.Stopwatch.GetTimestamp() - s0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        Interlocked.Increment(ref Started);
        bool drop;
        lock (this)
        {
            drop = abandoned;
            if (!drop) { Ok = ok; Error = err; Cap = c; }
            Done = true;
        }
        if (drop && c != null) Release(c);
        GpuHost.Wake();
    }

    /// The overlay no longer wants it: a start still running releases its capture itself; a finished
    /// one is released here.
    public void Abandon()
    {
        GpuWindowCapture c = null;
        lock (this)
        {
            abandoned = true;
            if (Done) { c = Cap; Cap = null; }
        }
        if (c != null) Release(c);
    }

    static void Release(GpuWindowCapture c)
    {
        try { c.Dispose(); } catch (Exception fx) { Fault.Note("capture start", fx); }
    }
}
