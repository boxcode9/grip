// Grip - one frame clock for everything Windows-drawn that moves (Settings, menus): a tick on the UI
// thread once per frame the compositor shows, on the display's own rhythm (180 Hz on a 180 Hz screen),
// instead of a WM_TIMER (64 Hz at best, late and uneven: H9, 12-05, "jittery").
//   - A small thread waits for the compositor (DwmFlush) and posts ONE message per frame to a
//     message-only window of the UI thread; while that message is unhandled no other is posted, so a
//     slow frame is skipped, never queued.
//   - After the steps ran, the windows they named are painted NOW (Control.Update), so a frame's
//     movement and its pixels reach the compositor together.
//   - Runs only while something moves. On battery the rate is capped (EcoHz).
//   - Round 8 (H9 12-07): paced by the screen the moving window is on. DwmFlush follows the fastest
//     screen (180 Hz), so on the 60 Hz screen three frames were made per one shown, in uneven groups
//     (gaps of 16-28 ms). On a screen other than the primary the thread waits for THAT screen's
//     vertical blank (D3DKMTWaitForVerticalBlankEvent, as browsers do); DwmFlush when that fails.
// UI THREAD ONLY (Run / the steps). The GPU overlays have their own compositor-rate tick (GpuOverlay).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class FrameClock
{
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr mon, ref MonitorInfoEx info);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string driver, string device, string output, IntPtr init);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromHdc(ref OpenAdapter a);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint adapter);
    [DllImport("gdi32.dll")] static extern int D3DKMTWaitForVerticalBlankEvent(ref WaitVBlank w);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx
    {
        public int Size;
        public int L, T, R, B, WL, WT, WR, WB;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential)] struct OpenAdapter { public IntPtr Dc; public uint Adapter; public uint LuidLow; public int LuidHigh; public uint Source; }
    [StructLayout(LayoutKind.Sequential)] struct WaitVBlank { public uint Adapter; public uint Device; public uint Source; }

    const int WM_FRAME = 0x8000 + 0x61;
    /// The rate on battery; 0 = never capped.
    internal const int EcoHz = 60;

    sealed class Door : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_FRAME) { Frame(); return; }
            base.WndProc(ref m);
        }
    }

    static readonly List<Func<float, bool>> steps = new List<Func<float, bool>>();
    static readonly List<Func<float, bool>> round = new List<Func<float, bool>>();
    static readonly List<Control> dirty = new List<Control>();
    static readonly ManualResetEvent wanted = new ManualResetEvent(false);
    static Door door;                       // static: must not be collected while the thread posts to it
    static volatile IntPtr doorHandle;
    static Thread thread;
    static int pending;                     // 1 while a frame message waits in the queue
    static long last;
    static volatile int capHz;
    static bool inFrame;
    // the screen to pace by: null = the compositor (DwmFlush), else a display device ("\\.\DISPLAY2")
    static volatile string paceDevice;
    static IntPtr paceMonitor;              // UI thread: the monitor paceDevice was looked up for
    static volatile int rescans;            // counts display changes / wake-ups: a pacing thread retries failed screens
    /// One pacing thread's own vertical-blank state (a stuck thread keeps its handle; its successor opens its own).
    sealed class Vb { public string Open, Failed; public uint Adapter, Source; public int Rescans; }
    // a screen's vertical blank that never comes (a screen switched off) must not stop every animation:
    // a wait over StuckMs when something new wants frames = a new pacing thread on the compositor only
    static long waitStart;                  // when the pacing thread began waiting for a vertical blank (0 = not)
    static volatile bool noVblank;
    static volatile int generation;
    const int StuckMs = 120;
    /// Diagnostics: the display the last frames were paced by ("compositor" = DwmFlush).
    internal static string PacedBy { get { return paceDevice ?? "compositor"; } }

    // diagnostics: frames handled since the last Reset, the time spent in them, the longest, the gaps
    static int frames, lateFrames;
    static long busyTicks, worstTicks, firstTick, lastTick, worstGap;
    /// Diagnostics (never reset): time in the steps, and in whole frames (steps + painting).
    internal static long TicksSteps, TicksAll;

    /// step(dt) runs every frame until it returns false. Adding one that is already running does nothing.
    public static void Run(Func<float, bool> step)
    {
        if (step == null) return;
        if (!steps.Contains(step)) steps.Add(step);
        Start();
    }

    /// From inside a step: paint this control's window (all of it that is invalid, children included)
    /// before the frame ends, so what moved and what was repainted show in the same frame.
    public static void Paint(Control c)
    {
        if (c == null || !inFrame) return;
        var top = c.TopLevelControl ?? c;
        if (!dirty.Contains(top)) dirty.Add(top);
    }

    public static bool Running { get { return steps.Count > 0; } }

    static void Start()
    {
        if (door == null)
        {
            door = new Door();
            door.CreateHandle(new CreateParams { Parent = new IntPtr(-3) /*HWND_MESSAGE*/ });
            doorHandle = door.Handle;
            Application.ApplicationExit += delegate { doorHandle = IntPtr.Zero; wanted.Set(); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += delegate { Rescan(); };
            Microsoft.Win32.SystemEvents.PowerModeChanged += delegate(object s, Microsoft.Win32.PowerModeChangedEventArgs e) { if (e.Mode == Microsoft.Win32.PowerModes.Resume) Rescan(); };
            Microsoft.Win32.SystemEvents.SessionSwitch += delegate(object s, Microsoft.Win32.SessionSwitchEventArgs e) { if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) Rescan(); };
        }
        long ws = Interlocked.Read(ref waitStart);
        if (thread != null && ws != 0 && (Stopwatch.GetTimestamp() - ws) * 1000 > Stopwatch.Frequency * StuckMs)
        {
            noVblank = true;                     // (the stuck thread leaves when its wait ever returns)
            generation++;
            thread = null;
            Interlocked.Exchange(ref waitStart, 0);
            Interlocked.Exchange(ref pending, 0);
            Log.Write("app", "frame clock: a screen's vertical blank stopped coming; pacing by the compositor");
        }
        if (thread == null)
        {
            int gen = generation;
            thread = new Thread(delegate() { Pace(gen); });
            thread.IsBackground = true;
            thread.Name = "grip-frames";
            thread.Start();
        }
        if (!wanted.WaitOne(0))
        {
            // a new run: paced by the compositor until a window it paints says which screen it is on
            // (a menu fade on the primary is not held to the screen Settings scrolled on last)
            paceDevice = null;
            paceMonitor = IntPtr.Zero;
            last = Stopwatch.GetTimestamp();
            capHz = OnBattery() ? EcoHz : 0;
            wanted.Set();
        }
    }

    static bool OnBattery()
    {
        try { return SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline; }
        catch (Exception) { return false; }
    }

    // the pacing thread: one post per composed frame while anything moves
    static void Pace(int gen)
    {
        var vb = new Vb { Rescans = rescans };
        long lastPost = 0;
        int noWait = 0;
        while (true)
        {
            wanted.WaitOne();
            IntPtr h = doorHandle;
            if (h == IntPtr.Zero || gen != generation) return;
            int hr;
            long t0 = Stopwatch.GetTimestamp();
            if (!WaitScreen(vb)) { try { hr = DwmFlush(); } catch (Exception) { hr = -1; } }
            else hr = 0;
            if (hr != 0) Thread.Sleep(6);                      // no compositor to wait for (remote session)
            else if ((Stopwatch.GetTimestamp() - t0) * 2000 < Stopwatch.Frequency)
            {
                // back at once: fine now and then (the frame was about to turn), but again and again
                // means nothing is composing (display off) - never spin a core on that
                if (++noWait >= 4) Thread.Sleep(4);
            }
            else noWait = 0;
            int cap = capHz;
            long now = Stopwatch.GetTimestamp();
            if (cap > 0 && (now - lastPost) * cap < Stopwatch.Frequency * 0.93) continue;
            if (Interlocked.CompareExchange(ref pending, 1, 0) != 0) continue;       // the last one is still unhandled
            lastPost = now;
            if (!PostMessage(h, WM_FRAME, IntPtr.Zero, IntPtr.Zero)) Interlocked.Exchange(ref pending, 0);
        }
    }

    /// Pacing thread: waits for the vertical blank of the screen paceDevice names; false = no such
    /// wait (the primary screen, or the device's wait failed): the caller waits for the compositor.
    static bool WaitScreen(Vb vb)
    {
        int rs = rescans;
        if (vb.Rescans != rs) { vb.Rescans = rs; vb.Failed = null; }      // screens changed / woke: try again
        string dev = noVblank ? null : paceDevice;
        if (dev != vb.Open)
        {
            CloseScreen(vb);
            if (dev == null || dev == vb.Failed) return false;
            uint ad, src;
            if (!OpenScreen(dev, out ad, out src)) { vb.Failed = dev; return false; }
            vb.Adapter = ad; vb.Source = src; vb.Open = dev;
        }
        if (vb.Open == null) return false;
        var w = new WaitVBlank { Adapter = vb.Adapter, Source = vb.Source };
        int r;
        Interlocked.Exchange(ref waitStart, Stopwatch.GetTimestamp());
        try { r = D3DKMTWaitForVerticalBlankEvent(ref w); } catch (Exception) { r = -1; }
        Interlocked.Exchange(ref waitStart, 0);
        if (r == 0) return true;
        vb.Failed = vb.Open;                      // (asleep, unplugged): the compositor for this screen, until a rescan
        CloseScreen(vb);
        return false;
    }

    /// A display device's adapter and output, for its vertical blank.
    static bool OpenScreen(string dev, out uint adapter, out uint source)
    {
        adapter = source = 0;
        try
        {
            IntPtr dc = CreateDC(dev, null, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return false;
            var a = new OpenAdapter { Dc = dc };
            int st = D3DKMTOpenAdapterFromHdc(ref a);
            DeleteDC(dc);
            if (st != 0) return false;
            adapter = a.Adapter;
            source = a.Source;
            return true;
        }
        catch (Exception) { return false; }
    }

    /// Selftest: the rate n vertical blanks of that display come at (Hz), or -1 (no such wait there).
    /// Called on a thread of its own (a switched-off screen may never answer).
    internal static double VblankHz(string device, int n)
    {
        uint ad, src;
        if (!OpenScreen(device, out ad, out src)) return -1;
        try
        {
            var w = new WaitVBlank { Adapter = ad, Source = src };
            if (D3DKMTWaitForVerticalBlankEvent(ref w) != 0) return -1;
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) if (D3DKMTWaitForVerticalBlankEvent(ref w) != 0) return -1;
            return n * (double)Stopwatch.Frequency / Math.Max(1, Stopwatch.GetTimestamp() - t0);
        }
        finally { D3DKMTCloseAdapter(ref ad); }
    }

    static void CloseScreen(Vb vb)
    {
        if (vb.Open == null) return;
        uint a = vb.Adapter;
        try { D3DKMTCloseAdapter(ref a); } catch (Exception) { }
        vb.Open = null;
        vb.Adapter = 0;
    }

    /// UI thread, each frame: pace by the screen of the window that moved (the first one painted).
    /// Looks the screen up only when the window changed screens (no allocation per frame).
    static void PaceBy(Control c)
    {
        IntPtr h;
        try { if (!c.IsHandleCreated || c.IsDisposed) return; h = c.Handle; } catch (Exception) { return; }
        IntPtr mon = MonitorFromWindow(h, 2 /*MONITOR_DEFAULTTONEAREST*/);
        if (mon == paceMonitor) return;
        paceMonitor = mon;
        var mi = new MonitorInfoEx { Size = Marshal.SizeOf(typeof(MonitorInfoEx)) };
        if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref mi)) { paceDevice = null; return; }
        paceDevice = (mi.Flags & 1 /*MONITORINFOF_PRIMARY*/) != 0 || string.IsNullOrEmpty(mi.Device) ? null : mi.Device;
    }

    /// The display settings changed: look the screen up again (a device may be another screen now).
    internal static void Rescan() { paceMonitor = IntPtr.Zero; rescans++; }

    static void Frame()
    {
        Interlocked.Exchange(ref pending, 0);
        if (steps.Count == 0) { wanted.Reset(); return; }
        long now = Stopwatch.GetTimestamp();
        float dt = Math.Max(0.0005f, Math.Min(0.05f, (float)(now - last) / Stopwatch.Frequency));
        last = now;
        round.Clear();
        round.AddRange(steps);
        inFrame = true;
        try
        {
            for (int i = 0; i < round.Count; i++)
            {
                var s = round[i];
                bool more;
                try { more = s(dt); } catch (Exception fx) { Fault.Note("animation step", fx); more = false; }   // a step that throws is dropped
                if (!more) steps.Remove(s);
            }
            long mid = Stopwatch.GetTimestamp();
            TicksSteps += mid - now;
            if (dirty.Count > 0) PaceBy(dirty[0]);
            for (int i = 0; i < dirty.Count; i++)
            {
                var c = dirty[i];
                try { if (c.IsHandleCreated && !c.IsDisposed) RedrawWindow(c.Handle, IntPtr.Zero, IntPtr.Zero, 0x0100 /*RDW_UPDATENOW*/ | 0x0080 /*RDW_ALLCHILDREN*/); } catch (Exception fx) { Fault.Note("frame redraw", fx); }
            }
        }
        finally { dirty.Clear(); round.Clear(); inFrame = false; }
        long end = Stopwatch.GetTimestamp();
        Note(now, end);
        TicksAll += end - now;
        if (steps.Count == 0) wanted.Reset();
    }

    static void Note(long begin, long end)
    {
        long d = end - begin;
        if (frames == 0) firstTick = begin;
        else if (begin - lastTick > worstGap) worstGap = begin - lastTick;
        lastTick = begin;
        frames++;
        busyTicks += d;
        if (d > worstTicks) worstTicks = d;
        if (d * 125 > Stopwatch.Frequency) lateFrames++;      // over 8 ms: cannot hold 120 Hz
    }

    /// Diagnostics: forget the counts.
    internal static void Reset() { frames = lateFrames = 0; busyTicks = worstTicks = firstTick = lastTick = worstGap = 0; }

    /// Diagnostics: "n frames in t ms (r Hz), work avg a ms, longest w ms, k over 8 ms, longest gap g ms".
    internal static string Report()
    {
        if (frames < 2) return frames + " frames";
        double f = Stopwatch.Frequency, span = (lastTick - firstTick) / f;
        return frames + " frames in " + (span * 1000).ToString("0") + " ms (" + ((frames - 1) / Math.Max(1e-6, span)).ToString("0") + " Hz), work avg " +
               (busyTicks / f * 1000 / frames).ToString("0.00") + " ms, longest " + (worstTicks / f * 1000).ToString("0.0") + " ms, " + lateFrames +
               " over 8 ms, longest gap " + (worstGap / f * 1000).ToString("0.0") + " ms, paced by " + PacedBy;
    }

    internal static int Frames { get { return frames; } }

    /// Selftest: one frame by hand (no thread, no message), dt seconds after the last.
    internal static void StepForTest(float dt)
    {
        round.Clear();
        round.AddRange(steps);
        for (int i = 0; i < round.Count; i++)
        {
            var s = round[i];
            bool more;
            try { more = s(dt); } catch (Exception fx) { Fault.Note("animation step", fx); more = false; }   // a step that throws is dropped
            if (!more) steps.Remove(s);
        }
        round.Clear();
        if (steps.Count == 0) wanted.Reset();
    }
}
