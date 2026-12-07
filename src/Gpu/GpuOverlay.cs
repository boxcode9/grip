// Octo GPU glass - a live overlay's link to the screen: a premultiplied-alpha swap chain shown through
// DirectComposition on the overlay's own window (WS_EX_NOREDIRECTIONBITMAP), drawn by the render thread.
//
// The UI thread owns the overlay's logic. It hands over, at any time and without waiting for the GPU:
//   Show(w, h) / Hide()            - the window's pixel size; whether it is on screen
//   SetBackdrop(px)                - what is behind the window (a grab taken while it was hidden)
//   SetInk(...) / SetInkLens(...)  - its text / icons (drawn with GDI+ as before), premultiplied BGRA
//   Submit(frame)                  - the glass shapes for the next frame; publishes the ink set before it
// The render thread (GpuHost) picks the latest of each up once per compositor tick, draws, presents,
// and - while the frame says Animating - posts WM_TICK to the window so the overlay steps its springs
// at the display's rate instead of a 15 ms timer. A frame that did not change is not drawn again.
// Live (optional): the window under the overlay is captured with Windows.Graphics.Capture and copied
// over the snapshot each time it changes, so the glass shows video and scrolling behind it.
// If the GPU side fails for this window, Failed turns true and WM_FAILED is posted: the overlay goes
// back to its CPU drawing.
using System;
using System.Drawing;
using System.Runtime.InteropServices;

sealed unsafe class GpuOverlay : IDisposable
{
    public const int WM_TICK = 0x8000 + 0x51, WM_FAILED = 0x8000 + 0x52, WM_PLAYED = 0x8000 + 0x53;     // WM_APP + ...

    readonly IntPtr hwnd;
    readonly string name;
    readonly object gate = new object();

    // staged by the UI thread (under gate)
    bool visible, clearWanted, frameNew, backdropNew;
    bool awaitFrame = true;             // this show has had no Submit yet: nothing of the show before it may be drawn
    int wantW, wantH, atX, atY;
    int[] backdrop;
    int[] inkStage, inkLive, lensStage, lensLive;
    int inkW, inkH;
    Rectangle lensStageAt, lensLiveAt;
    bool inkStaged, inkNew, lensStaged, lensNew, live;
    readonly GpuFrame staged = new GpuFrame();
    volatile bool tickPending;
    // a frame program (Play): staged under gate, run by the render thread
    Func<GpuFrame, double, bool> programStaged, program;
    bool programNew;
    double programT0 = -1;

    // render side (under GpuHost.Sync)
    readonly GpuFrame cur = new GpuFrame();
    readonly GpuCanvas canvas = new GpuCanvas();
    IntPtr swap, target, visual;
    GpuTex back;
    GF2 present;
    int gen = -1, sw, sh;
    bool dirty, registered;
    double lastSubmit, lastRetarget = -10;
    GpuWindowCapture wgc;
    GpuCaptureStart starting;           // a capture being started on the starter thread (null = none)
    bool wgcDead, wgcChecked;
    IntPtr liveFailedFor;               // a window whose capture would not start: not tried again while it stays behind

    public volatile bool Failed;
    public string Error;
    /// The failure was "no device" (gpu = off, or the device is not back yet after a loss): nothing
    /// wrong with this window. / The window has acted on the failure (LayeredOverlay).
    public volatile bool NoDevice;
    public bool FailSeen;
    /// Frames this overlay has presented (tests, perf notes).
    public long Presented;
    /// CPU milliseconds of the last frame on the render thread (draw calls + Present).
    public double LastFrameMs;
    /// Live backdrop: frames taken from the window behind, and why it is off ("" = running or not asked for).
    public int LiveFrames;
    long liveFirstTs;                        // Stopwatch time of this capture's first frame (0 = none yet)
    static int liveLogs;                     // live-rate log lines this run (the first 30 only)
    public string LiveStatus = "";
    /// From Show() to the first picture on screen, and the longest start of the live capture (ms).
    public double FirstFrameMs, LiveStartMs;
    /// From Show() to the moment the live capture was ready (ms; the last show's).
    public double LiveFirstMs;
    long shownStamp;                    // Show() of a hidden overlay (Stopwatch ticks)
    bool showNew;                       // under gate: that Show has not had its first picture yet
    bool firstShown;                    // render side: this show has a picture on screen
    double firstShownAt;

    public GpuOverlay(IntPtr window, string overlayName)
    {
        hwnd = window;
        name = overlayName;
    }

    void Register()
    {
        if (registered) return;
        registered = true;
        GpuHost.Register(this);
    }

    // ---------------------------------------------------------------- UI thread
    /// The window is (about to be) on screen at w x h pixels.
    public void Show(int w, int h) { Show(w, h, 0, 0, false); }

    /// The same, with its screen position and whether the glass should follow the window behind it live.
    public void Show(int w, int h, int screenX, int screenY, bool liveBackdrop)
    {
        lock (gate)
        {
            if (!visible) { shownStamp = System.Diagnostics.Stopwatch.GetTimestamp(); showNew = true; }
            // (a clear still owed from the Hide before stays owed: the render thread drops the old show's
            // textures first, then draws this one)
            visible = true; wantW = w; wantH = h; atX = screenX; atY = screenY; live = liveBackdrop;
        }
        Register();
        GpuHost.Wake();
    }

    /// The window went away: stop drawing, drop the backdrop and the textures, blank the swap chain.
    /// The next Show draws nothing until its own first Submit, so it never flashes the old picture,
    /// however quickly it follows.
    public void Hide()
    {
        lock (gate) { visible = false; clearWanted = true; awaitFrame = true; backdrop = null; backdropNew = false; frameNew = false; inkNew = lensNew = false; live = false; programStaged = null; programNew = true; }
        tickPending = false;
        GpuHost.Wake();
    }

    /// Lets go of the ink pictures (call after Hide): for a window that shows a different, large
    /// picture every time it is up. The next SetInk makes new ones.
    public void DropInk()
    {
        lock (gate) { inkStage = null; inkLive = null; inkStaged = false; inkNew = false; inkW = 0; inkH = 0; }
    }

    /// What is behind the window: w x h BGRA pixels (the window's size). The array is kept (not copied)
    /// until the next backdrop or Hide; the caller must not write to it again. Null = none (solid glass).
    public void SetBackdrop(int[] px)
    {
        lock (gate) { backdrop = px; backdropNew = px != null; }
    }

    /// Stages the base ink layer from a top-down 32-bit premultiplied surface (stride bytes a row); it
    /// goes to the screen with the next Submit, in the same frame as its shapes.
    public void SetInk(IntPtr bits, int stride, int w, int h)
    {
        lock (gate)
        {
            if (inkStage == null || inkW != w || inkH != h || inkStage.Length != w * h) { inkStage = new int[w * h]; inkLive = null; inkNew = false; inkW = w; inkH = h; }
            CopyRows(bits, stride, inkStage, w, h);
            inkStaged = true;
        }
    }

    /// Stages the ink shown inside lenses (pre-magnified); `at` = the part of the window it covers.
    public void SetInkLens(IntPtr bits, int stride, Rectangle at)
    {
        lock (gate)
        {
            if (lensStage == null || lensStage.Length != at.Width * at.Height) { lensStage = new int[at.Width * at.Height]; lensLive = null; lensNew = false; }
            CopyRows(bits, stride, lensStage, at.Width, at.Height);
            lensStageAt = at;
            lensStaged = true;
        }
    }

    static void CopyRows(IntPtr bits, int stride, int[] to, int w, int h)
    {
        if (stride == w * 4) { Marshal.Copy(bits, to, 0, w * h); return; }
        for (int y = 0; y < h; y++) Marshal.Copy(bits + y * stride, to, y * w, w);
    }

    /// The shapes for the next frame (copied), together with any ink staged since the last Submit.
    public void Submit(GpuFrame f)
    {
        lock (gate)
        {
            f.CopyTo(staged);
            frameNew = true;
            // swap: the UI never writes what the render thread reads
            if (inkStaged) { var t = inkLive; inkLive = inkStage; inkStage = t ?? new int[inkLive.Length]; inkStaged = false; inkNew = true; }
            if (lensStaged) { var t = lensLive; lensLive = lensStage; lensStage = t != null && t.Length == lensLive.Length ? t : new int[lensLive.Length]; lensLiveAt = lensStageAt; lensStaged = false; lensNew = true; }
        }
        tickPending = false;
        GpuHost.Wake();
    }

    /// Plays a frame program: for every composed frame the RENDER thread calls step(frame, seconds since
    /// the first of these frames) and draws what it left in the frame; no UI thread in between, so the
    /// motion stays even while the UI thread is busy (a menu's click building a window). step returns
    /// false with its last frame; that frame stays up and WM_PLAYED is posted to the window. step runs
    /// under the GPU lock: arithmetic on the frame only, nothing of the UI's. Ink staged before Play
    /// goes up with the first frame.
    public void Play(Func<GpuFrame, double, bool> step)
    {
        lock (gate)
        {
            programStaged = step;
            programNew = true;
            if (inkStaged) { var t = inkLive; inkLive = inkStage; inkStage = t ?? new int[inkLive.Length]; inkStaged = false; inkNew = true; }
        }
        GpuHost.Wake();
    }

    /// Ends a program that is staged or playing: the frame it drew last stays up until the next Submit,
    /// and no WM_PLAYED follows. Ink staged meanwhile waits for that Submit.
    public void StopPlay()
    {
        lock (gate) { programStaged = null; programNew = true; }
        GpuHost.Wake();
    }

    /// Ink staged while a program plays (a picture that was not ready when it began) goes up now.
    public void PushInk()
    {
        lock (gate)
        {
            if (inkStaged) { var t = inkLive; inkLive = inkStage; inkStage = t ?? new int[inkLive.Length]; inkStaged = false; inkNew = true; }
        }
        GpuHost.Wake();
    }

    /// True while a program is staged or running.
    public bool Playing { get { lock (gate) return programStaged != null && programNew || program != null; } }

    /// The overlay handled WM_TICK without submitting (nothing moved): allow the next tick.
    public void TickDone() { tickPending = false; }

    /// The current frame as a picture, drawn offscreen (tests, --render, --kbcost). Null if the GPU is
    /// not available.
    public Bitmap Snapshot()
    {
        lock (GpuHost.Sync)
        {
            try
            {
                var d = GpuHost.Ensure();
                if (d == null) return null;
                int w, h;
                if (!Take(d, out w, out h, true)) return null;
                return canvas.RenderBitmap(cur, (float)GpuHost.Now);
            }
            catch (Exception ex) { if (!GpuHost.Failed(ex, name + " snapshot")) Broken(ex); return null; }
        }
    }

    /// Draws the current frame offscreen without reading it back, and waits for the GPU: the cost of
    /// one frame in milliseconds (GPU time; -1 = unknown). For --kbcost.
    public double MeasureFrame()
    {
        lock (GpuHost.Sync)
        {
            try
            {
                var d = GpuHost.Ensure();
                int w, h;
                if (d == null || !Take(d, out w, out h, true)) return -1;
                return canvas.MeasureFrame(cur);
            }
            catch (Exception ex) { GpuHost.Failed(ex, name + " measure"); return -1; }
        }
    }

    public void Dispose()
    {
        if (registered) GpuHost.Unregister(this);
        registered = false;
        lock (GpuHost.Sync)
        {
            var d = gen == GpuHost.Generation ? GpuHost.Ensure() : null;
            StopLive();
            ReleaseSwap(d);
            canvas.Free();
        }
    }

    // ---------------------------------------------------------------- render thread (under GpuHost.Sync)
    /// Takes what the UI staged and uploads it. False: nothing to draw (hidden, no size).
    bool Take(GpuDevice d, out int w, out int h, bool evenHidden)
    {
        lock (gate)
        {
            w = wantW; h = wantH;
            if (frameNew) { staged.CopyTo(cur); frameNew = false; awaitFrame = false; dirty = true; lastSubmit = GpuHost.Now; }
            if (programNew)
            {
                programNew = false;
                program = programStaged;
                programStaged = null;
                programT0 = -1;
                if (program != null) { awaitFrame = false; dirty = true; }
            }
            if ((!visible || awaitFrame) && !evenHidden) return false;
            if (w <= 0 || h <= 0) return false;
            if (!canvas.Ready(d, w, h))
            {
                canvas.Size(d, w, h);
                backdropNew = backdrop != null; inkNew = inkLive != null; lensNew = lensLive != null;
                dirty = true;
            }
            // uploads happen inside the gate: the UI may swap the ink buffers on its next Submit
            if (backdropNew) { backdropNew = false; if (backdrop != null && backdrop.Length == w * h) { canvas.SetBackdrop(backdrop); dirty = true; } }
            if (inkNew) { inkNew = false; if (inkLive != null && inkLive.Length == inkW * inkH) { canvas.SetInk(inkLive, inkW, inkH); dirty = true; } }
            if (lensNew) { lensNew = false; if (lensLive != null && lensLive.Length == lensLiveAt.Width * lensLiveAt.Height) { canvas.SetInkLens(lensLive, lensLiveAt); dirty = true; } }
        }
        return true;
    }

    /// One compositor tick. True while the overlay wants more ticks.
    internal bool Frame(double now)
    {
        if (Failed) return false;
        var d = GpuHost.Ensure();
        if (d == null) { NoDevice = true; Broken(new Exception(GpuHost.Status)); return false; }
        bool clear, wantLive;
        int x, y;
        lock (gate)
        {
            clear = clearWanted; clearWanted = false; wantLive = live && visible; x = atX; y = atY;
            if (showNew) { showNew = false; firstShown = false; }
        }
        int w, h;
        if (clear)
        {
            // the show before this one ended: its capture, backdrop and ink textures go, whatever comes
            // next (a Show right behind the Hide gets fresh ones in Take)
            StopLive();
            canvas.Free();
        }
        if (!Take(d, out w, out h, false))
        {
            if (clear && swap != IntPtr.Zero && gen == GpuHost.Generation && back != null)
            {
                d.Clear(back, 0, 0, 0, 0);
                d.Unbind();
                present(swap, IntPtr.Zero, IntPtr.Zero);
            }
            return false;
        }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        EnsureSwap(d, w, h);
        // The live capture starts with the show's first frame (round 6b). Starting one can take half a
        // second, so that happens on the starter thread (GpuCaptureStart): the overlay's own picture never
        // waits, and the snapshot stands in until the first captured frame.
        bool liveWant = wantLive && canvas.HasBackdrop && !cur.Solid && !Glass.Solid && !wgcDead;
        bool liveOn = liveWant && Live(d, now, x, y, w, h);
        if (!wantLive && (wgc != null || starting != null)) StopLive();
        if (program != null)
        {
            if (programT0 < 0) programT0 = now;
            bool more;
            try { more = program(cur, now - programT0); } catch (Exception) { more = false; }
            cur.Animating = false;                                        // no UI ticks: the program is the clock
            dirty = true;
            if (!more)
            {
                program = null;
                GpuW.PostMessage(hwnd, WM_PLAYED, IntPtr.Zero, IntPtr.Zero);
            }
        }
        if (!dirty) return liveOn || (liveWant && !wgcDead) || (cur.Animating && now - lastSubmit < 0.5);      // waiting for the overlay's next frame
        canvas.Render(cur, back, (float)now);
        d.Unbind();
        int hr = present(swap, IntPtr.Zero, IntPtr.Zero);                 // Present(0, 0): the compositor clock paces
        GpuCom.Check(hr, "Present");
        dirty = false;
        Presented++;
        GpuHost.Frames++;
        LastFrameMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (!firstShown)
        {
            firstShown = true;
            firstShownAt = now;
            FirstFrameMs = (System.Diagnostics.Stopwatch.GetTimestamp() - shownStamp) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }
        if (cur.Animating && !tickPending)
        {
            tickPending = true;
            GpuW.PostMessage(hwnd, WM_TICK, IntPtr.Zero, IntPtr.Zero);
        }
        return liveOn || (liveWant && !wgcDead) || cur.Animating || program != null;
    }

    /// Self-test: a program's frame at `seconds`, as a picture (offscreen; null without a GPU).
    internal Bitmap ProgramFrameForTest(Func<GpuFrame, double, bool> step, double seconds)
    {
        lock (GpuHost.Sync)
        {
            try
            {
                var d = GpuHost.Ensure();
                if (d == null) return null;
                int w, h;
                if (!Take(d, out w, out h, true)) return null;
                step(cur, seconds);
                return canvas.RenderBitmap(cur, (float)GpuHost.Now);
            }
            catch (Exception ex) { if (!GpuHost.Failed(ex, name + " program frame")) Broken(ex); return null; }
        }
    }

    // the window behind the overlay, live: picks it again a few times a second (it may change), copies
    // each new frame of it over the snapshot. Any failure just leaves the snapshot in place.
    bool Live(GpuDevice d, double now, int x, int y, int w, int h)
    {
        if (wgcDead) return false;
        try
        {
            if (!wgcChecked)
            {
                string why;
                if (!GpuWindowCapture.Supported(out why)) { wgcDead = true; LiveStatus = why; return false; }
                wgcChecked = true;
            }
            // a start the starter thread finished: take it on (or note why not)
            if (starting != null && starting.Done)
            {
                var s = starting;
                starting = null;
                if (s.Ms > LiveStartMs) LiveStartMs = s.Ms;
                if (s.Ms > 150) Log.Write("gpu", name + ": live capture took " + (int)s.Ms + " ms to start (off the render thread)");
                LiveFirstMs = (System.Diagnostics.Stopwatch.GetTimestamp() - shownStamp) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (!s.Ok)
                {
                    LiveStatus = s.Error;
                    liveFailedFor = s.Target;                            // not every 0.4 s again: when another window is behind
                    if (GpuWindowCapture.BorderStuck) throw new Exception(s.Error);       // no live glass on this Windows at all
                }
                else if (s.Gen != GpuHost.Generation) s.Abandon();
                else
                {
                    DropCapture(); wgc = s.Cap; LiveStatus = "";
                    if (liveLogs < 30) { liveLogs++; Log.Write("gpu", name + ": live glass ready " + (int)LiveFirstMs + " ms after the show (start " + (int)s.Ms + " ms)"); }
                }
            }
            if (starting == null && now - lastRetarget > 0.4)
            {
                lastRetarget = now;
                IntPtr under = GpuWindowCapture.WindowUnder(x + w / 2, y + h / 2, hwnd);
                if (under != liveFailedFor) liveFailedFor = IntPtr.Zero;
                IntPtr capturing = wgc != null ? wgc.Target : IntPtr.Zero;
                if (under != capturing && under != liveFailedFor)
                {
                    if (wgc != null) { DropCapture(); canvas.RestoreSnapshot(); dirty = true; }
                    if (under != IntPtr.Zero) starting = GpuCaptureStart.Begin(d, under);
                }
            }
            if (wgc == null || wgc.Target == IntPtr.Zero) return true;     // starting, or the desktop (the snapshot is right): keep looking
            bool lost;
            var kb = new GpuW.RECT { L = x, T = y, R = x + w, B = y + h };
            if (wgc.Poll(d, canvas.Sharp, canvas.SnapCopy(), kb, out lost))
            {
                canvas.BackdropChanged(true);
                LiveFrames++;
                if (liveFirstTs == 0) liveFirstTs = System.Diagnostics.Stopwatch.GetTimestamp();
                dirty = true;
            }
            if (lost) { DropCapture(); canvas.RestoreSnapshot(); dirty = true; }
            return true;
        }
        catch (Exception ex)
        {
            var gf = ex as GpuFailure;
            if (gf != null && gf.DeviceLost) throw;
            wgcDead = true;
            LiveStatus = ex.Message;
            Log.Write("gpu", name + ": live backdrop off (" + ex.Message + "), snapshot only");
            try { if (wgc != null) wgc.Dispose(); } catch (Exception fx) { Fault.Note("gpu overlay release", fx); }
            wgc = null;
            if (starting != null) { starting.Abandon(); starting = null; }
            return false;
        }
    }

    void StopLive()
    {
        if (starting != null) { starting.Abandon(); starting = null; }
        lastRetarget = -10;
        liveFailedFor = IntPtr.Zero;
        DropCapture();
    }

    /// Releases the capture that runs (logging the rate it followed at).
    void DropCapture()
    {
        if (wgc == null) return;
        // the rate the glass really followed at (it can only be as fast as the window behind draws)
        if (liveFirstTs != 0 && wgc.Frames >= 20 && liveLogs < 30)
        {
            double s = (System.Diagnostics.Stopwatch.GetTimestamp() - liveFirstTs) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (s > 0.25)
            {
                liveLogs++;
                Log.Write("gpu", name + ": live glass " + (int)Math.Round((wgc.Frames - 1) / s) + " fps over " + s.ToString("0.0") + " s (" +
                          wgc.Frames + " frames, " + wgc.Skipped + " skipped, " + (wgc.Uncapped ? "no rate cap" : "rate cap not settable") + ")");
            }
        }
        liveFirstTs = 0;
        try { wgc.Dispose(); } catch (Exception fx) { Fault.Note("gpu overlay release", fx); }
        wgc = null;
    }

    /// Self-test: ink waiting for the next Submit (base / lens).
    internal bool InkStagedForTest { get { lock (gate) return inkStaged; } }
    internal bool LensStagedForTest { get { lock (gate) return lensStaged; } }
    /// Self-test: what a failed frame does (Failed, WM_FAILED posted), without a real failure.
    internal void FailForTest() { lock (GpuHost.Sync) Broken(new Exception("failed for the self-test")); }

    void EnsureSwap(GpuDevice d, int w, int h)
    {
        if (swap != IntPtr.Zero && gen == GpuHost.Generation && sw == w && sh == h) return;
        if (swap == IntPtr.Zero || gen != GpuHost.Generation)
        {
            swap = d.SwapChain(w, h);
            gen = GpuHost.Generation;
            present = GpuCom.Fn<GF2>(swap, 8);
            IntPtr dc = GpuHost.DComp(), t, v;
            GpuCom.Check(GpuCom.Fn<GF3>(dc, 6)(dc, hwnd, GpuCom.P(1), (IntPtr)(&t)), "CreateTargetForHwnd");
            target = t;
            GpuCom.Check(GpuCom.Fn<GF1>(dc, 7)(dc, (IntPtr)(&v)), "CreateVisual");
            visual = v;
            GpuCom.Check(GpuCom.Fn<GF1>(visual, 15)(visual, swap), "SetContent");
            GpuCom.Check(GpuCom.Fn<GF1>(target, 3)(target, visual), "SetRoot");
            GpuCom.Check(GpuCom.Fn<GF0>(dc, 3)(dc), "Commit");
        }
        else
        {
            d.Unbind();
            d.Free(back);
            back = null;
            GpuCom.Check(GpuCom.Fn<GF5>(swap, 13)(swap, IntPtr.Zero, GpuCom.P(w), GpuCom.P(h), IntPtr.Zero, IntPtr.Zero), "ResizeBuffers");
        }
        IntPtr bb;
        GpuCom.Check(GpuCom.Fn<GF3>(swap, 9)(swap, IntPtr.Zero, GpuCom.IID_ID3D11Texture2D, (IntPtr)(&bb)), "GetBuffer");
        back = d.Wrap(bb, w, h);
        sw = w; sh = h;
        dirty = true;
    }

    void ReleaseSwap(GpuDevice d)
    {
        GpuCom.Release(ref visual);
        GpuCom.Release(ref target);
        if (d != null && back != null) { d.Unbind(); d.Free(back); }
        back = null;
        GpuCom.Release(ref swap);
        present = null;
    }

    /// The device is being torn down (loss, gpu = off): let go of everything made on it. The staged
    /// backdrop and ink are still here, so the next frame rebuilds the picture on the new device.
    internal void DeviceGone()
    {
        StopLive();
        GpuCom.Release(ref visual);
        GpuCom.Release(ref target);
        back = null;                       // the device releases it with its other textures
        GpuCom.Release(ref swap);
        present = null;
        canvas.Forget();
        gen = -1;
        dirty = true;
    }

    /// This overlay can't be drawn on the GPU (not a device loss): tell it to use the CPU path.
    internal void Broken(Exception ex)
    {
        if (Failed) return;
        Failed = true;
        Error = ex.Message;
        Log.Write("gpu", name + ": GPU overlay failed, software drawing from here: " + ex.Message);
        try { StopLive(); ReleaseSwap(gen == GpuHost.Generation ? GpuHost.Ensure() : null); canvas.Free(); } catch (Exception fx) { Fault.Note("gpu overlay release", fx); }
        GpuW.PostMessage(hwnd, WM_FAILED, IntPtr.Zero, IntPtr.Zero);
    }
}
