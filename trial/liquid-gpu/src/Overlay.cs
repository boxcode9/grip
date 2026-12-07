// LiquidTrial - the on-screen keyboard: a topmost, never-activating, redirection-free window whose
// pixels are a DirectComposition visual holding a premultiplied flip-model swap chain. The compositor
// clock paces input and rendering, with no draws while the scene and backdrop are at rest.
// Backdrops: Snapshot (GDI grab at open), Window (Windows.Graphics.Capture of the window under the
// keyboard; stays visible to stream capture), Desktop (DXGI duplication + excluded from capture:
// hidden from streams). Device loss rebuilds the GPU side in place.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

enum Backdrop { Snapshot, Window, Desktop }

sealed unsafe class Overlay : IDisposable
{
    public readonly Scene Sc;
    public Engine Eng;
    public IntPtr Hwnd;
    public int X, Y, CW, CH;
    public IntPtr Monitor;
    public float UserMult = 1;         // --scale / Ctrl+wheel / LB+RB+right stick: a multiplier on the Windows scaling
    float pendingMult = -1;            // a resize waiting for the wheel / stick to settle (one atlas rebuild, not one per notch)
    double pendingAt = -1, lastPadScale = -1;
    bool chordSeen;

    /// Size for a monitor: its Windows scaling x the user multiplier, clamped so the whole keyboard
    /// (canvas incl. panels, field and caption) fits in 90 % of the work-area width and 60 % of its height.
    public static float ScaleFor(IntPtr mon, float mult)
    {
        W.RECT full;
        var wa = W.WorkArea(mon, out full);
        float fit = Math.Min(0.90f * wa.W / Scene.LW, 0.60f * wa.H / Scene.LH);
        float k = Math.Min(W.DpiScale(mon) * mult, fit);
        return (float)Math.Round(Math.Max(0.5f, k) * 100) / 100f;
    }

    void ResizeBy(float factor, double now)
    {
        float from = pendingMult > 0 ? pendingMult : UserMult;
        pendingMult = Math.Max(0.4f, Math.Min(4f, from * factor));
        pendingAt = now;
        Sc.Touch(now);
    }
    public Backdrop Live;              // the live source picked at start (Window or Desktop); Snapshot = none
    public Backdrop Src;               // what feeds the glass right now
    public string Status = "";
    public int Rebuilds;

    IntPtr swap, dcomp, target, visual;
    Tex back;
    WindowCapture wgc;
    DesktopDup dda;
    int[] snapshot;
    readonly W.WndProc proc;
    const string ClassName = "LiquidTrialGlass";
    readonly Stopwatch clock = Stopwatch.StartNew();
    double lastRetarget = -1, lastFrameAt, lastStep, lastMouseInput, lastPadInput;
    bool presentPaced;
    static readonly int syncInterval = Environment.GetEnvironmentVariable("LT_SYNC") == "1" ? 1 : 0;   // Present(0): the compositor clock paces (Present(1) + latency 1 skipped every other refresh: ~98 vs ~126 fps measured on screen). LT_SYNC=1 = old way
    static readonly bool forceClock = Environment.GetEnvironmentVariable("LT_PACE") == "clock";   // A/B test: always wait on the compositor clock
    bool frameWanted = true, hover, pinned, checkBlack;
    float mouseX = -1, mouseY = -1;
    bool mouseAim;
    int padPrev;
    bool padAim;
    bool clickThrough = true, relayout;
    IntPtr paintStruct = Marshal.AllocHGlobal(128);

    public Overlay(Scene sc, IntPtr monitor, Backdrop live, bool grab = true, int atX = int.MinValue, int atY = int.MinValue)
    {
        Sc = sc;
        Monitor = monitor;
        Live = live;
        CW = (int)Math.Round(Scene.LW * sc.K);
        CH = (int)Math.Round(Scene.LH * sc.K);
        W.RECT full;
        var wa = W.WorkArea(monitor, out full);
        X = wa.L + (wa.W - CW) / 2;
        Y = wa.B - CH;
        if (atX != int.MinValue) { X = Math.Max(wa.L, Math.Min(wa.R - CW, atX)); Y = Math.Max(wa.T, Math.Min(wa.B - CH, atY)); }   // --selfcheck: over a window

        // the still backdrop, grabbed before anything of ours is on screen
        snapshot = grab ? W.Grab(X, Y, CW, CH, true) : null;
        if (snapshot == null) { snapshot = new int[CW * CH]; for (int i = 0; i < snapshot.Length; i++) snapshot[i] = unchecked((int)0xFF808080); }

        proc = WndProcImpl;
        var wc = new W.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf(typeof(W.WNDCLASSEX)), lpfnWndProc = proc, hInstance = W.GetModuleHandle(IntPtr.Zero),
            hCursor = W.LoadCursor(IntPtr.Zero, (IntPtr)32512), lpszClassName = ClassName
        };
        W.RegisterClassEx(ref wc);
        // layered + transparent = click-through; the loop drops "transparent" only while the pointer is on the glass
        Hwnd = W.CreateWindowEx(W.WS_EX_TOPMOST | W.WS_EX_TOOLWINDOW | W.WS_EX_NOACTIVATE | W.WS_EX_NOREDIRECTIONBITMAP | W.WS_EX_LAYERED | W.WS_EX_TRANSPARENT,
                                ClassName, "LiquidTrial", W.WS_POPUP, X, Y, CW, CH, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        if (Hwnd == IntPtr.Zero) throw new Exception("CreateWindowEx failed " + Marshal.GetLastWin32Error());
        W.SetLayeredWindowAttributes(Hwnd, 0, 255, 2 /*LWA_ALPHA*/);
        BuildGpu();
    }

    double Now { get { return clock.Elapsed.TotalSeconds; } }

    // ---------------------------------------------------------------- GPU side (rebuilt on device loss)
    void BuildGpu()
    {
        Eng = new Engine(Monitor, Sc, CW, CH);
        var g = Eng.G;
        Eng.SetSnapshot(snapshot);
        // the swap chain must come from the device's own factory
        IntPtr adapter, factory;
        Com.Check(Com.Fn<F1>(g.DxgiDevice, 7)(g.DxgiDevice, (IntPtr)(&adapter)), "GetAdapter");
        try { Com.Check(Com.Fn<F2>(adapter, 6)(adapter, Com.IID_IDXGIFactory2, (IntPtr)(&factory)), "GetParent factory"); }
        finally { Com.Release(ref adapter); }
        try
        {
            var d = new SWAPCHAIN_DESC1 { Width = (uint)CW, Height = (uint)CH, Format = Dx.FMT_B8G8R8A8, SampleCount = 1, BufferUsage = 0x20, BufferCount = 2, Scaling = 0, SwapEffect = 3, AlphaMode = 1 };
            IntPtr s;
            Com.Check(Com.Fn<F4>(factory, 24)(factory, g.Device, (IntPtr)(&d), IntPtr.Zero, (IntPtr)(&s)), "CreateSwapChainForComposition");
            swap = s;
        }
        finally { Com.Release(ref factory); }
        IntPtr bb;
        Com.Check(Com.Fn<F3>(swap, 9)(swap, IntPtr.Zero, Com.IID_ID3D11Texture2D, (IntPtr)(&bb)), "GetBuffer");
        back = g.Wrap(bb, CW, CH);
        Com.Check(Dx.DCompositionCreateDevice(g.DxgiDevice, Com.IID_IDCompositionDevice, out dcomp), "DCompositionCreateDevice");
        IntPtr t, v;
        Com.Check(Com.Fn<F3>(dcomp, 6)(dcomp, Hwnd, Com.P(1), (IntPtr)(&t)), "CreateTargetForHwnd");
        target = t;
        Com.Check(Com.Fn<F1>(dcomp, 7)(dcomp, (IntPtr)(&v)), "CreateVisual");
        visual = v;
        Com.Check(Com.Fn<F1>(visual, 15)(visual, swap), "SetContent");
        Com.Check(Com.Fn<F1>(target, 3)(target, visual), "SetRoot");
        Com.Check(Com.Fn<F0>(dcomp, 3)(dcomp), "Commit");
        StartSource(Live);
        frameWanted = true;
    }

    /// Releases every COM object of the GPU side; returns the device's last reference count (0 = clean).
    int TearDownGpu()
    {
        blackStage = null;
        if (wgc != null) { wgc.Dispose(); wgc = null; }
        if (dda != null) { dda.Dispose(); dda = null; }
        Com.Release(ref visual);
        Com.Release(ref target);
        Com.Release(ref dcomp);
        if (Eng != null && back != null) { Eng.G.Free(back); back = null; }
        Com.Release(ref swap);
        int left = Eng == null ? 0 : Eng.Release();
        Eng = null;
        return left;
    }

    // ---------------------------------------------------------------- backdrop sources
    public void StartSource(Backdrop b)
    {
        if (wgc != null) wgc.Stop();
        if (dda != null) dda.Stop();
        W.SetWindowDisplayAffinity(Hwnd, W.WDA_NONE);
        Src = Backdrop.Snapshot;
        Eng.G.Copy(Eng.Sharp, Eng.Snap);
        Eng.BackdropChanged(Now);
        if (b == Backdrop.Window)
        {
            string why;
            if (!WindowCapture.Supported(out why)) { Status = "window capture unavailable: " + why; }
            else
            {
                if (wgc == null) wgc = new WindowCapture();
                Src = Backdrop.Window;
                lastRetarget = -1;                         // pick the window under us on the next tick
            }
        }
        else if (b == Backdrop.Desktop)
        {
            if (dda == null) dda = new DesktopDup();
            W.SetWindowDisplayAffinity(Hwnd, W.WDA_EXCLUDEFROMCAPTURE);
            if (dda.Start(Eng.G)) Src = Backdrop.Desktop;
            else { Status = "desktop duplication failed: " + dda.Error; W.SetWindowDisplayAffinity(Hwnd, W.WDA_NONE); }
        }
        Caption();
    }

    void Caption()
    {
        if (Src == Backdrop.Window) { Sc.Mode = "live"; Sc.LiveDot = true; }
        else if (Src == Backdrop.Desktop) { Sc.Mode = "live · hidden from stream"; Sc.LiveDot = true; }
        else { Sc.Mode = Live == Backdrop.Snapshot ? "still" : "still (live off)"; Sc.LiveDot = false; }
        frameWanted = true;
    }

    public void ToggleLive()
    {
        if (Src == Backdrop.Snapshot) StartSource(Live == Backdrop.Snapshot ? Backdrop.Window : Live);
        else StartSource(Backdrop.Snapshot);
        if (Live == Backdrop.Snapshot && Src != Backdrop.Snapshot) Live = Src;
    }

    W.RECT KbRect { get { return new W.RECT { L = X, T = Y, R = X + CW, B = Y + CH }; } }
    IntPtr blackTarget;

    static readonly float[] Spots = { Scene.CX, Scene.CY, Scene.CX, Scene.CY + Scene.R + Scene.Gap + Scene.FieldH / 2, Scene.CX, Scene.CY - Scene.R + 30,
                                      Scene.CX - Scene.R - Scene.Gap - Scene.PanelW / 2, Scene.CY, Scene.CX + Scene.R + Scene.Gap + Scene.PanelW / 2, Scene.CY };

    /// The top window under the disc's centre, else under the field, the top of the disc, the side panels.
    IntPtr UnderKeyboard()
    {
        float k = Sc.K;
        for (int i = 0; i < Spots.Length; i += 2)
        {
            IntPtr h = WindowCapture.WindowUnder(X + (int)(Spots[i] * k), Y + (int)(Spots[i + 1] * k), Hwnd);
            if (h != IntPtr.Zero) return h;
        }
        return IntPtr.Zero;
    }

    Tex blackStage;
    byte[] blackPx;

    /// True when the captured part is (almost) pure black while the snapshot there is not.
    bool CapturedBlack()
    {
        var r = wgc.LastCopy;
        if (r.W <= 0 || r.H <= 0) return false;
        if (blackStage == null) { blackStage = Eng.G.Staging(CW, CH); blackPx = new byte[CW * CH * 4]; }
        Eng.G.Copy(blackStage, Eng.Sharp);
        Eng.G.Read(blackStage, blackPx, true);
        long black = 0, n = 0, snapLit = 0;
        for (int y = r.T; y < r.B; y += 4)
            for (int x = r.L; x < r.R; x += 4)
            {
                int o = (y * CW + x) * 4;
                n++;
                if (blackPx[o] < 3 && blackPx[o + 1] < 3 && blackPx[o + 2] < 3) black++;
                if ((snapshot[y * CW + x] & 0xFFFFFF) != 0) snapLit++;
            }
        return n > 0 && black > n * 0.97 && snapLit > n * 0.2;
    }

    /// Test hook (probe): capture this window, whatever is on screen.
    public bool Pin(IntPtr hwnd)
    {
        if (wgc == null) wgc = new WindowCapture();
        pinned = true;
        Src = Backdrop.Window;
        Caption();
        return wgc.Start(Eng.G, hwnd);
    }

    public bool PollOnce() { return PollSource(Now); }

    /// Probe: the resize / display-change path on a hidden window (UserMult -> Relayout), then the
    /// glyph rects of the next frame against the new atlas.
    public string TestResize(float mult)
    {
        float k0 = Sc.K;
        double t0 = Now;
        Sc.OpenNow(t0);
        var c0 = new float[Scene.NC * 4];
        for (int i = 0; i <= 90; i++) Sc.Step(t0 + i / 60.0, 1 / 60f);        // open: panels + caption up
        Sc.Fill(c0, CW, CH);                                                  // caches filled from the old atlas
        UserMult = mult;
        Relayout();
        for (int i = 91; i <= 120; i++) Sc.Step(t0 + i / 60.0, 1 / 60f);
        Render(t0 + 2, 1 / 60f);
        var c = new float[Scene.NC * 4];
        Sc.Fill(c, CW, CH);
        string msg;
        int bad = Sc.GlyphCheck(c, out msg);
        if (Eng.AtlasT.H != Sc.Atlas.Height) { bad++; msg = "engine atlas texture height " + Eng.AtlasT.H + " != " + Sc.Atlas.Height; }
        return (bad == 0 ? "OK" : "FAILED") + ": " + k0 + "x -> " + Sc.K + "x (multiplier " + mult + ", clamped to fit), window " + CW + "x" + CH + ", glyphs " + msg;
    }

    /// Probe: cloak the window (DWM never shows it), then show it. False if it could not be cloaked.
    public bool ShowCloaked()
    {
        int on = 1, cloaked = 0;
        W.DwmSetWindowAttribute(Hwnd, 13 /*CLOAK*/, ref on, 4);
        if (W.DwmGetWindowAttribute(Hwnd, 14 /*CLOAKED*/, out cloaked, 4) != 0 || cloaked == 0) return false;
        W.ShowWindow(Hwnd, W.SW_SHOWNOACTIVATE);
        return true;
    }

    /// Probe: open and draw (and present) for `seconds` of real time; tick runs each frame.
    public void DrawFor(double seconds, Action<double> tick)
    {
        double t0 = Now, last = t0;
        if (!Sc.Open) Sc.OpenNow(t0);
        while (Now - t0 < seconds)
        {
            W.MSG msg;
            for (int nm = 0; nm < 256 && W.PeekMessage(out msg, IntPtr.Zero, 0, 0, W.PM_REMOVE); nm++) { W.TranslateMessage(ref msg); W.DispatchMessage(ref msg); }
            double now = Now;
            if (tick != null) tick(now - t0);
            Sc.Step(now, (float)Math.Min(0.05, now - last));
            Render(now, (float)Math.Max(1e-3, now - last));
            last = now;
        }
    }

    /// New backdrop pixels this tick? (Also follows the window under the keyboard.)
    bool PollSource(double now)
    {
        bool lost;
        if (Src == Backdrop.Window)
        {
            if (!pinned && (lastRetarget < 0 || now - lastRetarget > 0.3))
            {
                lastRetarget = now;
                IntPtr under = UnderKeyboard();
                if (under != wgc.Target)
                {
                    if (under == IntPtr.Zero || under == blackTarget)
                    {
                        if (wgc.Target == IntPtr.Zero) return false;
                        wgc.Stop(); Eng.G.Copy(Eng.Sharp, Eng.Snap); Eng.BackdropChanged(now); return true;
                    }
                    if (wgc.Start(Eng.G, under)) checkBlack = true;
                    else
                    {
                        Status = "window capture: " + wgc.Error;
                        blackTarget = under;                         // don't retry it every 0.3 s
                        Eng.G.Copy(Eng.Sharp, Eng.Snap); Eng.BackdropChanged(now); return true;
                    }
                }
            }
            if (wgc.Target == IntPtr.Zero) return false;
            bool got = wgc.Poll(Eng.G, Eng.Sharp, Eng.Snap, KbRect, out lost);
            if (lost) { wgc.Stop(); Eng.G.Copy(Eng.Sharp, Eng.Snap); Eng.BackdropChanged(now); return true; }
            if (got && checkBlack)
            {
                // exclusive full-screen / protected content captures as black: keep the snapshot for that window
                checkBlack = false;
                if (CapturedBlack())
                {
                    blackTarget = wgc.Target;
                    wgc.Stop();
                    Eng.G.Copy(Eng.Sharp, Eng.Snap);
                    Status = "window under the keyboard captures black: snapshot used";
                }
            }
            if (got) Eng.BackdropChanged(now);
            return got;
        }
        if (Src == Backdrop.Desktop)
        {
            bool got = dda.Poll(Eng.G, Eng.Sharp, KbRect, Eng.G.OutputRect, out lost);
            if (lost)
            {
                if (!dda.Start(Eng.G)) { StartSource(Backdrop.Snapshot); Status = "desktop duplication lost: " + dda.Error; return true; }
            }
            if (got) Eng.BackdropChanged(now);
            return got;
        }
        return false;
    }

    // ---------------------------------------------------------------- hit-testing: only the glass takes the pointer
    /// Click-through everywhere except on the glass shapes (+3 px): toggles WS_EX_TRANSPARENT.
    void UpdateHit(double now)
    {
        W.POINT pt;
        if (!W.GetCursorPos(out pt)) return;
        float x = pt.X - X, y = pt.Y - Y;
        bool on = x >= 0 && y >= 0 && x < CW && y < CH && !Sc.Closing && Sc.Hit(x, y, 3 * Sc.K);
        if (on == !clickThrough) return;
        clickThrough = !on;
        int ex = W.GetWindowLong(Hwnd, W.GWL_EXSTYLE);
        W.SetWindowLong(Hwnd, W.GWL_EXSTYLE, on ? ex & ~W.WS_EX_TRANSPARENT : ex | W.WS_EX_TRANSPARENT);
        if (!on && mouseAim && !padAim) { mouseAim = false; Sc.Aim(false, Sc.AimAngle, now); }
    }

    // ---------------------------------------------------------------- display / scaling changes
    /// Re-place (and re-scale, if the scaling changed) at the bottom centre of the primary screen.
    void Relayout()
    {
        relayout = false;
        var mon = W.PrimaryMonitor();
        float k = ScaleFor(mon, UserMult);
        W.RECT full;
        var wa = W.WorkArea(mon, out full);
        int cw = (int)Math.Round(Scene.LW * k), ch = (int)Math.Round(Scene.LH * k);
        int x = wa.L + (wa.W - cw) / 2, y = wa.B - ch;
        bool rebuild = Math.Abs(k - Sc.K) > 1e-3 || mon != Monitor;
        if (!rebuild && x == X && y == Y) return;
        var keep = Src;
        if (rebuild) TearDownGpu();
        X = x; Y = y; CW = cw; CH = ch; Monitor = mon;
        if (rebuild) { Sc.K = k; Sc.Atlas = Atlas.Build(k); }
        W.SetWindowPos(Hwnd, (IntPtr)(-1) /*TOPMOST*/, X, Y, CW, CH, W.SWP_NOACTIVATE);
        // a fresh snapshot without ourselves in it
        W.SetWindowDisplayAffinity(Hwnd, W.WDA_EXCLUDEFROMCAPTURE);
        snapshot = W.Grab(X, Y, CW, CH, true);
        if (snapshot == null) { snapshot = new int[CW * CH]; for (int i = 0; i < snapshot.Length; i++) snapshot[i] = unchecked((int)0xFF808080); }
        W.SetWindowDisplayAffinity(Hwnd, W.WDA_NONE);
        if (rebuild) BuildGpu();
        else Eng.SetSnapshot(snapshot);
        StartSource(keep == Backdrop.Snapshot ? Backdrop.Snapshot : Live);
        frameWanted = true;
    }
    // ---------------------------------------------------------------- window messages
    IntPtr WndProcImpl(IntPtr h, uint m, IntPtr wp, IntPtr lp)
    {
        double now = Now;
        if ((m >= W.WM_MOUSEMOVE && m <= 0x20E /*WM_MOUSEHWHEEL*/) || m == W.WM_MOUSELEAVE) lastMouseInput = now;
        switch (m)
        {
            case W.WM_MOUSEACTIVATE: return (IntPtr)W.MA_NOACTIVATE;
            case W.WM_ERASEBKGND: return (IntPtr)1;
            case W.WM_PAINT:
                // BeginPaint/EndPaint, not ValidateRect: a hidden layered window otherwise gets WM_PAINT forever
                W.BeginPaint(h, paintStruct); W.EndPaint(h, paintStruct);
                frameWanted = true; return IntPtr.Zero;
            case W.WM_MOUSEMOVE:
            {
                if (!hover)
                {
                    hover = true;
                    var t = new W.TRACKMOUSEEVENT { cbSize = Marshal.SizeOf(typeof(W.TRACKMOUSEEVENT)), dwFlags = W.TME_LEAVE, hwnd = h };
                    W.TrackMouseEvent(ref t);
                }
                mouseX = (short)(lp.ToInt64() & 0xFFFF); mouseY = (short)((lp.ToInt64() >> 16) & 0xFFFF);
                UpdateHit(now);
                if (!clickThrough) MouseAim(now);
                return IntPtr.Zero;
            }
            case W.WM_MOUSELEAVE:
                hover = false;
                if (mouseAim && !padAim) { mouseAim = false; Sc.Aim(false, Sc.AimAngle, now); }
                return IntPtr.Zero;
            case W.WM_RBUTTONDOWN: ToggleLive(); return IntPtr.Zero;
            case W.WM_LBUTTONDOWN:
                if (!Sc.Closing) Sc.Click((short)(lp.ToInt64() & 0xFFFF), (short)((lp.ToInt64() >> 16) & 0xFFFF), now, Row);
                return IntPtr.Zero;
            case W.WM_MOUSEWHEEL:
            {
                int delta = (short)((wp.ToInt64() >> 16) & 0xFFFF);
                if ((wp.ToInt64() & 0x8 /*MK_CONTROL*/) != 0) { ResizeBy((float)Math.Pow(1.08, delta / 120.0), now); return IntPtr.Zero; }
                Sc.LevelTarget = Math.Max(0, Math.Min(1, Sc.LevelTarget + delta / 120f * 0.05f));
                Sc.Touch(now);
                return IntPtr.Zero;
            }
            case W.WM_DISPLAYCHANGE: case W.WM_DPICHANGED:
                relayout = true;                                           // handled in the loop
                return IntPtr.Zero;
            case W.WM_SETTINGCHANGE:
                if (wp.ToInt64() == 0x2F /*SPI_SETWORKAREA*/) relayout = true;
                break;
            case W.WM_CLOSE: Sc.CloseNow(now); return IntPtr.Zero;
        }
        return W.DefWindowProc(h, m, wp, lp);
    }

    void MouseAim(double now)
    {
        if (padAim || Sc.Closing) return;
        float dx = mouseX - Sc.Cx(), dy = mouseY - Sc.Cy(), r = (float)Math.Sqrt(dx * dx + dy * dy), k = Sc.K;
        bool on = r >= (Scene.Ri - 4) * k && r <= (Scene.Ro + 10) * k;
        if (on) { mouseAim = true; Sc.Aim(true, (float)Math.Atan2(dy, dx), now); }
        else if (mouseAim) { mouseAim = false; Sc.Aim(false, Sc.AimAngle, now); }
    }

    void Row(string row)
    {
        double now = Now;
        switch (row)
        {
            case "L0": Sc.CloseNow(now); break;
            case "L1": Sc.Delete(now); break;
            case "L2": Sc.ToggleNumbers(now); break;
            case "R0": Sc.Enter(now); break;
            case "R1": Sc.Space(now); break;
            case "R2": ToggleLive(); break;
        }
    }

    // ---------------------------------------------------------------- input polling
    void PollPad(double now)
    {
        int b; float lx, ly;
        if (!Pad.Read(out b, out lx, out ly))
        {
            if (padAim) { padAim = false; Sc.Aim(false, Sc.AimAngle, now); }
            if (padPrev != 0) lastPadInput = now;
            padPrev = 0;
            return;
        }
        ApplyPad(now, b, lx, ly);
    }

    void ApplyPad(double now, int b, float lx, float ly)
    {
        int down = b & ~padPrev, up = padPrev & ~b;
        padPrev = b;
        // LB + RB held together = resize with the right stick (so LB / RB act on release, unless chorded)
        if ((b & (Pad.LB | Pad.RB)) == (Pad.LB | Pad.RB))
        {
            chordSeen = true;
            if (Math.Abs(Pad.RY) > 0.6f && now - lastPadScale > 0.22) { lastPadScale = now; ResizeBy(Pad.RY > 0 ? 1.08f : 1 / 1.08f, now); }
        }
        float mag = (float)Math.Sqrt(lx * lx + ly * ly);
        if (mag > 0.5f || (padAim && mag > 0.35f)) { padAim = true; Sc.Aim(true, (float)Math.Atan2(-ly, lx), now); }
        else if (padAim) { padAim = false; Sc.Aim(false, Sc.AimAngle, now); }
        if (padAim || b != 0 || up != 0) lastPadInput = now;
        if (Sc.Closing) return;
        if ((down & Pad.Y) != 0) Sc.Face(0, now);
        if ((down & Pad.B) != 0) Sc.Face(1, now);
        if ((down & Pad.A) != 0) Sc.Face(2, now);
        if ((down & Pad.X) != 0) Sc.Face(3, now);
        if ((up & Pad.LB) != 0 && !chordSeen) Sc.Delete(now);
        if ((up & Pad.RB) != 0 && !chordSeen) Sc.Space(now);
        if ((b & (Pad.LB | Pad.RB)) == 0) chordSeen = false;
        if ((down & Pad.LT) != 0) Sc.ToggleNumbers(now);
        if ((down & Pad.RT) != 0) Sc.Enter(now);
        if ((down & Pad.START) != 0) ToggleLive();
        if ((down & Pad.BACK) != 0) Sc.CloseNow(now);
    }

    // ---------------------------------------------------------------- main loop
    /// Runs until the keyboard has closed. tick (optional) runs once per loop with the time since
    /// the open; return false to close. The probe supplies a synthetic stick angle and stays hidden.
    public void Run(Func<double, bool> tick, Func<double, float> hiddenAim = null)
    {
        bool hidden = hiddenAim != null;
        var pacing = new FramePacing();
        pacing.ReadRefreshPeriod();
        double t0 = Now;
        double lastFresh = t0;
        lastMouseInput = lastPadInput = t0;
        Sc.CaptionFps = 0;
        Sc.OpenNow(t0);
        Render(t0, 0, null, !hidden);
        if (!hidden) W.ShowWindow(Hwnd, W.SW_SHOWNOACTIVATE);
        lastFrameAt = lastStep = t0;
        long loops = 0;
        while (true)
        {
            long q0 = Stopwatch.GetTimestamp(); loops++;
            W.MSG msg;
            for (int nm = 0; nm < 256 && W.PeekMessage(out msg, IntPtr.Zero, 0, 0, W.PM_REMOVE); nm++) { W.TranslateMessage(ref msg); W.DispatchMessage(ref msg); }
            long q1 = Stopwatch.GetTimestamp(); prof[0] += q1 - q0;
            double now = Now;
            if (tick != null && !tick(now - t0)) Sc.CloseNow(now);
            if (pendingAt >= 0 && now - pendingAt > 0.25) { UserMult = pendingMult; pendingMult = -1; pendingAt = -1; relayout = true; }
            if (relayout)
            {
                if (hidden) relayout = false;
                else
                {
                    pacing.BreakRun();
                    try { Relayout(); } catch (ComFailure ex) { if (ex.DeviceLost) Rebuild(); else throw; }
                }
                pacing.ReadRefreshPeriod();
            }
            if (hidden)
            {
                float angle = hiddenAim(now - t0);
                ApplyPad(now, 0, (float)Math.Cos(angle), -(float)Math.Sin(angle));
            }
            else { long q2 = Stopwatch.GetTimestamp(); PollPad(now); long q3 = Stopwatch.GetTimestamp(); prof[1] += q3 - q2; UpdateHit(now); prof[2] += Stopwatch.GetTimestamp() - q3; }
            long q4 = Stopwatch.GetTimestamp();
            bool fresh = false;
            try { fresh = PollSource(now); }
            catch (ComFailure ex)
            {
                if (hidden) throw;
                pacing.BreakRun();
                if (ex.DeviceLost) { Rebuild(); pacing.Wait(false); continue; }
                Status = ex.Message;
                StartSource(Backdrop.Snapshot);
            }
            long q5 = Stopwatch.GetTimestamp(); prof[3] += q5 - q4;
            if (fresh) lastFresh = now;
            float dt = (float)Math.Min(0.05, Math.Max(0, now - lastStep));
            lastStep = now;
            bool moving = Sc.Step(now, dt);
            prof[4] += Stopwatch.GetTimestamp() - q5;
            if (Sc.Closed) break;
            // Ease the tint at 30 Hz when it is the only thing changing.
            bool settling = Eng.Settling(now);
            bool padActive = padAim || padPrev != 0;
            bool draw = moving || fresh || frameWanted || padActive || (settling && now - lastFrameAt >= 1 / 30.0);
            // A live capture can keep flowing at a lower rate than the compositor clock.
            if (!draw && now - lastFresh >= 0.10) pacing.BreakRun();
            int fps = pacing.CaptionFps;
            if (draw || (fps == 0 && Sc.CaptionFps != 0))
            {
                Sc.CaptionFps = fps;
                frameWanted = false;
                float fdt = (float)Math.Min(0.1, Math.Max(1e-3, now - lastFrameAt));   // the tint's smoothing runs on frame time
                lastFrameAt = now;
                long r0 = Stopwatch.GetTimestamp();
                Render(now, fdt, pacing, !hidden);
                // Present(1) with frame latency 1 already blocks until the display takes the frame.
                // Waiting on the compositor clock as well would skip every other refresh.
                presentPaced = Stopwatch.GetTimestamp() - r0 >= pacing.RefreshTicks * 0.35;
                if (!draw) pacing.BreakRun(); // The redraw that removes the caption is an isolated present.
            }
            bool idle = !draw && !settling && now - lastFresh >= 2 && now - lastMouseInput >= 2 && now - lastPadInput >= 2 && Sc.IdleFor(now) >= 2;
            long q6 = Stopwatch.GetTimestamp();
            if (!(draw && presentPaced && !forceClock)) pacing.Wait(idle);
            prof[7] += Stopwatch.GetTimestamp() - q6;   // a Present that returned at once (hidden, occluded) still waits: no spin
            presentPaced = false;
        }
        if (!hidden) W.ShowWindow(Hwnd, W.SW_HIDE);
        pacing.WriteLog(hidden);
        double f = 1000.0 / Stopwatch.Frequency / Math.Max(1, loops);
        Log.Line("profile (avg ms per loop, " + loops + " loops): msgs " + (prof[0] * f).ToString("0.000") + ", pad " + (prof[1] * f).ToString("0.000") + ", hit " + (prof[2] * f).ToString("0.000") + ", source " + (prof[3] * f).ToString("0.000") + ", step " + (prof[4] * f).ToString("0.000") + ", engine " + (prof[5] * f).ToString("0.000") + ", present " + (prof[6] * f).ToString("0.000") + ", wait " + (prof[7] * f).ToString("0.000"));
    }
    readonly long[] prof = new long[8];   // TEMP profiling: msgs, pad, hit, source, step, engine, present, wait

    void Render(double now, float dt, FramePacing pacing = null, bool recover = true)
    {
        try
        {
            long e0 = Stopwatch.GetTimestamp();
            Eng.Render(back, now, dt, null);
            long at = Stopwatch.GetTimestamp(); prof[5] += at - e0;
            int hr = Com.Fn<F2>(swap, 8)(swap, Com.P(syncInterval), IntPtr.Zero);     // Present(sync, 0)
            prof[6] += Stopwatch.GetTimestamp() - at;
            Com.Check(hr, "Present");
            if (pacing != null)
            {
                if (hr == Dx.S_OK) pacing.Presented(at);
                else pacing.BreakRun();
            }
        }
        catch (ComFailure ex)
        {
            if (!recover || !ex.DeviceLost) throw;
            if (pacing != null) pacing.BreakRun();
            Rebuild();
        }
    }

    sealed class FramePacing
    {
        const int Capacity = 8192;
        static readonly long Frequency = Stopwatch.Frequency;
        readonly long[] intervals = new long[Capacity];
        long frames, count, elapsed, missed, previous = -1;
        long windowStart, windowTicks, captionAt;
        long signals, timeouts, occluded;
        bool clockAvailable = true;
        double refreshTicks;
        public double RefreshTicks { get { return refreshTicks > 0 ? refreshTicks : Frequency / 60.0; } }
        uint timeoutMs = 8;
        public int CaptionFps { get; private set; }

        public void ReadRefreshPeriod()
        {
            var info = new W.DWM_TIMING_INFO { cbSize = (uint)sizeof(W.DWM_TIMING_INFO) };
            Com.Check(W.DwmGetCompositionTimingInfo(IntPtr.Zero, ref info), "DwmGetCompositionTimingInfo");
            refreshTicks = info.qpcRefreshPeriod;
            if (refreshTicks <= 0 && info.refreshNumerator != 0)
                refreshTicks = Frequency * (double)info.refreshDenominator / info.refreshNumerator;
            if (refreshTicks > 0)
                timeoutMs = (uint)Math.Max(1, Math.Round(1500 * refreshTicks / Frequency));
        }

        public void Wait(bool idle)
        {
            if (idle || !clockAvailable)
            {
                W.MsgWaitForMultipleObjects(0, IntPtr.Zero, false, idle ? 16u : 4u, W.QS_ALLINPUT);
                return;
            }
            uint status;
            try { status = W.DCompositionWaitForCompositorClock(0, IntPtr.Zero, timeoutMs); }
            catch (EntryPointNotFoundException)
            {
                clockAvailable = false;
                W.MsgWaitForMultipleObjects(0, IntPtr.Zero, false, 4, W.QS_ALLINPUT);
                return;
            }
            if (status == W.STATUS_SUCCESS) signals++;
            else if (status == W.STATUS_TIMEOUT) timeouts++;
            else if (status == W.STATUS_GRAPHICS_PRESENT_OCCLUDED)
            {
                // With the display off the clock returns immediately, so block on messages instead.
                occluded++;
                W.MsgWaitForMultipleObjects(0, IntPtr.Zero, false, timeoutMs, W.QS_ALLINPUT);
            }
            else throw new InvalidOperationException("DCompositionWaitForCompositorClock NTSTATUS 0x" + status.ToString("X8"));
        }

        public void BreakRun()
        {
            previous = -1;
            windowStart = count;
            windowTicks = 0;
            captionAt = 0;
            CaptionFps = 0;
        }

        public void Presented(long at)
        {
            frames++;
            if (previous >= 0)
            {
                long interval = at - previous;
                elapsed += interval;
                if (refreshTicks > 0 && interval > refreshTicks * 1.5) missed++;
                int slot = (int)(count % Capacity);
                if (count - windowStart == Capacity) windowTicks -= intervals[(int)(windowStart++ % Capacity)];
                intervals[slot] = interval;
                count++;
                windowTicks += interval;
                while (windowTicks > Frequency) windowTicks -= intervals[(int)(windowStart++ % Capacity)];
                // Use the last second of intervals, but let the caption hold between updates.
                if (at >= captionAt && windowTicks >= Frequency / 4)
                {
                    CaptionFps = (int)Math.Round((count - windowStart) * (double)Frequency / windowTicks);
                    captionAt = at + Frequency / 4;
                }
            }
            previous = at;
        }

        public void WriteLog(bool hidden)
        {
            int samples = (int)Math.Min(count, Capacity);
            // The ring only needs ordering once, after the keyboard closes.
            Array.Sort(intervals, 0, samples);
            double p50 = samples == 0 ? double.NaN : Milliseconds(intervals[(samples - 1) / 2]);
            double p99 = samples == 0 ? double.NaN : Milliseconds(intervals[(int)Math.Ceiling(samples * 0.99) - 1]);
            double fps = elapsed == 0 ? double.NaN : count * (double)Frequency / elapsed;
            Log.Line(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "pacing{0}: {1} frames presented, avg {2:0.00} fps, refresh {3:0.000} ms, p50 {4:0.000} ms, p99 {5:0.000} ms ({6}/{7} intervals), missed {8}; compositor clock {9} signals, {10} timeouts, {11} occluded{12}",
                hidden ? " (hidden)" : "", frames, fps, Milliseconds(refreshTicks > 0 ? refreshTicks : double.NaN), p50, p99, samples, count,
                refreshTicks > 0 ? missed.ToString(System.Globalization.CultureInfo.InvariantCulture) : "n/a", signals, timeouts, occluded,
                clockAvailable ? "" : ", export missing (4 ms wait)"));
        }

        static double Milliseconds(double ticks) { return ticks * 1000 / Frequency; }
    }

    void Rebuild()
    {
        Rebuilds++;
        var keep = Src == Backdrop.Snapshot ? Backdrop.Snapshot : Live;
        TearDownGpu();
        BuildGpu();
        if (keep != Live) StartSource(keep);
    }

    /// Screen pixels of the keyboard's rect (GDI, includes our composition).
    public int[] GrabSelf() { return W.Grab(X, Y, CW, CH, true); }

    public int Dispose2()
    {
        int left = TearDownGpu();
        if (Hwnd != IntPtr.Zero) { W.DestroyWindow(Hwnd); Hwnd = IntPtr.Zero; }
        if (paintStruct != IntPtr.Zero) { Marshal.FreeHGlobal(paintStruct); paintStruct = IntPtr.Zero; }
        W.UnregisterClass(ClassName, W.GetModuleHandle(IntPtr.Zero));
        return left;
    }

    public void Dispose() { Dispose2(); }
}
