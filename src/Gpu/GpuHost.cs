// Grip GPU glass - the one place that owns the GPU: the shared device, the lock around its immediate
// context, the DirectComposition device, the render thread that drives live overlays, and what happens
// when the device is lost.
//
// Threading (a deliberate change from port\PLAN.md, see port\NOTES-fable.md): there is no job queue.
// GpuHost.Sync guards the context; the render thread takes it once per overlay frame, the UI thread takes
// it to build an offscreen piece (GpuGlass) or to hand over ink / a frame state. Never call into WinForms
// or wait on the UI thread while holding it.
//
// The render thread paces on the compositor clock (DCompositionWaitForCompositorClock: one frame per
// refresh, whatever the display's rate) while an overlay animates, and blocks on the wake event while
// none does: idle = no GPU work, no timers.
//
// Fallback: Available is false when [general] gpu = off, when no hardware D3D11 device exists (RDP's
// basic display driver, a VM), or after repeated device losses; every caller then uses the CPU engine.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

static unsafe class GpuHost
{
    public static readonly object Sync = new object();

    static GpuDevice dev;
    static IntPtr dcomp;
    static bool enabled = true, failed;
    static int generation, losses;
    static long lastLossTick;
    static string status = "not started";
    static readonly Stopwatch clock = Stopwatch.StartNew();

    /// [general] gpu = on | off (Program.LoadSettings). Off drops the device; on lets it come back.
    public static void Configure(bool on)
    {
        if (on == enabled) return;
        enabled = on;
        if (!on)
        {
            Shutdown(false);
            Wake();                             // an overlay on screen finds no device now and goes to its CPU drawing
        }
        else { lock (Sync) { failed = false; losses = 0; rebuildTries = 0; rebuildAt = 0; } if (Background && warm != 2) WarmAsync(); }
        // menus, Settings and every cached piece were drawn by the other engine: all of it redraws
        // (after the warm-up when the shaders are not compiled yet: WarmNow does it then)
        if (Background && (!on || warm == 2)) Glass.Refresh();
        Log.Write("gpu", "gpu glass " + (on ? "on" : "off (software renderer)"));
    }

    /// Live overlays follow the window behind them (Windows.Graphics.Capture) instead of a still
    /// snapshot. [general] glass_live = on|off.
    public static volatile bool LiveBackdrop = true;

    public static bool Enabled { get { return enabled; } }

    /// True when glass can be rendered on the GPU right now (creates the device on first use, and
    /// compiles the shaders if they are not cached yet: can take seconds the first time).
    public static bool Available
    {
        get
        {
            if (!enabled || failed) return false;
            if (warm != 2) WarmNow();
            if (failed) return false;
            if (dev != null) return true;
            lock (Sync) return Ensure() != null;
        }
    }

    /// The same without ever waiting: false while the shaders are still compiling in the background
    /// (the resident app; callers draw on the CPU meanwhile). Tools and tests (Background = false)
    /// wait instead, so their output does not depend on timing.
    public static bool Ready
    {
        get
        {
            if (!enabled || failed) return false;
            if (warm != 2)
            {
                if (Background) { WarmAsync(); return false; }
                WarmNow();
                if (failed) return false;
            }
            if (dev != null) return true;
            lock (Sync) return Ensure() != null;
        }
    }

    /// Set by the resident app: shaders compile on a worker thread and glass is drawn on the CPU until
    /// they are ready.
    public static bool Background;

    /// GPU glass is on and its shaders are compiled (never waits, never starts anything): which engine
    /// a piece drawn now would come from. Part of the piece cache key.
    public static bool Usable { get { return enabled && !failed && warm == 2; } }

    static volatile int warm;             // 0 = not yet, 1 = compiling, 2 = shaders ready
    static readonly object warmGate = new object();

    /// Compiles every shader (outside Sync: the compiler can take seconds), then makes the device.
    public static void WarmNow()
    {
        if (warm == 2 || !enabled) return;
        lock (warmGate)
        {
            if (warm == 2) return;
            warm = 1;
            try
            {
                GpuDevice.Precompile();
                GpuGlass.Precompile();
                GpuShapeScene.Precompile();
            }
            catch (Exception ex)
            {
                failed = true;
                status = "unavailable: " + ex.Message;
                Log.Write("gpu", "shaders failed to compile, software renderer: " + ex.Message);
            }
            warm = 2;
        }
        if (!failed) lock (Sync) Ensure();
        // the live backdrop's WinRT classes load here, off the UI and render threads, not at the first keyboard
        if (!failed && Background && LiveBackdrop) { try { string why; GpuWindowCapture.Supported(out why); } catch (Exception fx) { Fault.Note("gpu capture probe", fx); } }
        if (Background) Glass.Refresh();        // surfaces drawn on the CPU meanwhile redraw with the GPU look
    }

    /// Why the GPU is or is not in use (log / Settings / selftest).
    public static string Status { get { return status; } }

    /// Bumped whenever the device is (re)made: anything built for an older generation is gone.
    public static int Generation { get { return generation; } }

    /// Seconds on the render clock (springs, blooms).
    public static double Now { get { return clock.Elapsed.TotalSeconds; } }

    // Right after a device loss (driver update, GPU reset, sleep / wake) making the new device can fail
    // for a moment. That is not "this PC has no GPU": it is tried again a few times, further apart,
    // and everything draws on the CPU meanwhile.
    static int rebuildTries;
    static double rebuildAt, lastLossAt = -1e9;
    internal static double RebuildDelay = 1.5;         // seconds x the try (the self-test shortens it)
    internal static int FailCreatesForTest;            // self-test: the next n device creations fail
    /// The device is gone after a loss and not back yet (no failure of anything that asks meanwhile).
    public static bool Rebuilding { get { return enabled && !failed && dev == null && rebuildTries > 0; } }

    /// The device, made if needed. Call under Sync. Null when the GPU can't be used (right now).
    public static GpuDevice Ensure()
    {
        if (dev != null) return dev;
        if (!enabled || failed) return null;
        if (rebuildTries > 0 && Now < rebuildAt) return null;
        try
        {
            if (FailCreatesForTest > 0) { FailCreatesForTest--; throw new Exception("device creation failed (self-test)"); }
            var d = new GpuDevice();
            if (d.Software)
            {
                status = "no hardware GPU (" + d.AdapterName + "): software renderer";
                d.Dispose();
                failed = true;
                Log.Write("gpu", status);
                return null;
            }
            dev = d;
            generation++;
            rebuildTries = 0;
            status = "on: " + d.AdapterName.Trim();
            Log.Write("gpu", "device ready on " + d.AdapterName.Trim() + (GpuDevice.CompileMs > 0 ? ", shaders compiled in " + (int)GpuDevice.CompileMs + " ms" : ""));
            return dev;
        }
        catch (Exception ex)
        {
            if (Now - lastLossAt < 60 && rebuildTries < 5)
            {
                rebuildTries++;
                rebuildAt = Now + RebuildDelay * rebuildTries;
                status = "rebuilding after a device loss";
                Log.Write("gpu", "device not back yet (" + ex.Message + "): try " + rebuildTries + " of 5, software renderer meanwhile");
                return null;
            }
            failed = true;
            rebuildTries = 0;
            status = "unavailable: " + ex.Message;
            Log.Write("gpu", "no GPU glass, using the software renderer: " + ex.Message);
            return null;
        }
    }

    /// The shared DirectComposition device (made on first use). Call under Sync.
    public static IntPtr DComp()
    {
        if (dcomp != IntPtr.Zero) return dcomp;
        var d = Ensure();
        if (d == null) throw new InvalidOperationException("no GPU device");
        IntPtr dc;
        GpuCom.Check(GpuDx.DCompositionCreateDevice(d.DxgiDevice, GpuCom.IID_IDCompositionDevice, out dc), "DCompositionCreateDevice");
        dcomp = dc;
        return dcomp;
    }

    /// A GPU call failed. Device removed / reset: everything is torn down and rebuilt on the next use
    /// (three losses within a minute = give up, software renderer until restart). Returns true when it
    /// was a device loss. Call under Sync.
    public static bool Failed(Exception ex, string where)
    {
        var gf = ex as GpuFailure;
        bool lost = gf != null && gf.DeviceLost;
        if (!lost && dev != null)
        {
            try { lost = dev.RemovedReason() != 0; } catch (Exception) { lost = true; }
        }
        if (!lost) { Log.Write("gpu", where + " failed: " + ex.Message); return false; }
        long now = Environment.TickCount;
        if (unchecked(now - lastLossTick) > 60000) losses = 0;
        lastLossTick = now;
        lastLossAt = Now;
        losses++;
        Log.Write("gpu", "device lost in " + where + " (" + ex.Message + "), rebuilding" + (losses >= 3 ? ": third time in a minute, software renderer from here" : ""));
        TearDown();
        if (losses >= 3) { failed = true; status = "off after repeated device losses"; }
        return true;
    }

    /// Test hook: what a device loss does (tear down, rebuild on next use), without a real loss.
    internal static void SimulateLoss() { lock (Sync) { lastLossAt = Now; TearDown(); } }

    /// Device references still held after the last teardown (0 = no leaked COM object).
    internal static int LastTeardownRefs = -1;

    // under Sync
    static void TearDown()
    {
        for (int i = 0; i < overlays.Count; i++) overlays[i].DeviceGone();
        GpuGlass.DeviceGone();
        GpuCom.Release(ref dcomp);
        if (dev != null) { LastTeardownRefs = dev.Dispose2(); dev = null; }
        generation++;
    }

    // ---------------------------------------------------------------- render thread
    static readonly List<GpuOverlay> overlays = new List<GpuOverlay>();
    static Thread thread;
    static volatile bool quit;
    static readonly AutoResetEvent wake = new AutoResetEvent(false);
    static bool clockAvailable = true;
    internal static long Frames;                  // overlay frames presented (tests, perf notes)

    internal static void Register(GpuOverlay o)
    {
        lock (Sync)
        {
            if (!overlays.Contains(o)) overlays.Add(o);
            if (thread == null && !quit)
            {
                thread = new Thread(RenderLoop) { IsBackground = true, Name = "Grip GPU glass", Priority = ThreadPriority.AboveNormal };
                thread.Start();
            }
        }
        Wake();
    }

    internal static void Unregister(GpuOverlay o) { lock (Sync) overlays.Remove(o); }

    /// Something changed (a frame state, visibility): the render thread looks again now.
    public static void Wake() { wake.Set(); }

    static void RenderLoop()
    {
        uint timeoutMs = 34;
        while (!quit)
        {
            bool busy = false;
            try
            {
                lock (Sync)
                {
                    double now = Now;
                    for (int i = 0; i < overlays.Count; i++)
                    {
                        var o = overlays[i];
                        try { busy |= o.Frame(now); }
                        catch (Exception ex)
                        {
                            if (Failed(ex, "overlay frame")) { busy = true; break; }
                            o.Broken(ex);
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("gpu", "render loop: " + ex.Message); }
            if (quit) break;
            if (!busy) { wake.WaitOne(); continue; }
            WaitClock(timeoutMs);
        }
    }

    /// One compositor tick (or a wake, or the timeout). Without the export (older Windows) a 4 ms wait.
    static void WaitClock(uint timeoutMs)
    {
        if (clockAvailable)
        {
            try
            {
                uint st = GpuW.DCompositionWaitForCompositorClock(0, IntPtr.Zero, timeoutMs);
                if (st == GpuW.STATUS_GRAPHICS_PRESENT_OCCLUDED) wake.WaitOne(16);   // display off: the clock returns at once
                return;
            }
            catch (EntryPointNotFoundException) { clockAvailable = false; }
            catch (DllNotFoundException) { clockAvailable = false; }
        }
        wake.WaitOne(4);
    }

    /// App exit (final = true), or gpu turned off: stop the thread, release everything.
    public static void Shutdown(bool final)
    {
        Thread t;
        lock (Sync) { t = thread; if (final) quit = true; }
        if (final && t != null)
        {
            Wake();
            t.Join(1000);
        }
        lock (Sync)
        {
            TearDown();
            if (final) { thread = null; overlays.Clear(); }
            status = final ? "shut down" : "off (software renderer)";
        }
    }

    static int warmQueued;

    /// Start-up: compile every shader and make the device on a worker thread, so the first menu or
    /// overlay doesn't pay for it (first run after an update: seconds of D3DCompile, then cached on disk).
    public static void WarmAsync()
    {
        if (!enabled || warm == 2) return;
        if (Interlocked.Exchange(ref warmQueued, 1) == 1) return;
        var t = new Thread(delegate()
        {
            try { WarmNow(); }
            catch (Exception ex) { Log.Write("gpu", "warm-up: " + ex.Message); }
            finally { warmQueued = 0; }
        });
        t.IsBackground = true;
        t.Priority = ThreadPriority.BelowNormal;
        t.Name = "Grip GPU warm-up";
        t.Start();
    }
}
