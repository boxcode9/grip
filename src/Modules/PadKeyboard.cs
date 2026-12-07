// Octo - gamepad on-screen keyboard: layout logic (pure, self-tested) and the overlay.
// The overlay never takes focus, so typed text lands in the app in front.
//
// Petals is the one style: 8 petals round the left stick, each holding 4 characters picked with the
// face buttons. The window is see-through (per-pixel alpha). (Spiral and QWERTY were retired 12-06, #15.)
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class KbLayout
{
    // ---------------------------------------------------------------- petals
    // 8 petals around the stick; each holds 4 characters picked with Y (top), B (right),
    // A (bottom), X (left). View toggles digits and symbols.
    public static readonly string[] PetalsLower = { "abcd", "efgh", "ijkl", "mnop", "qrst", "uvwx", "yz.,", "?!'-" };
    public static readonly string[] PetalsNum = { "1234", "5678", "90@#", "$%&*", "()_+", "=;:/", "\"<>[", "]~^\\" };

    /// Petal 0 = up, then clockwise. -1 = stick near the centre.
    public static int PetalPick(double x, double y)
    {
        if (Math.Sqrt(x * x + y * y) < 0.35) return -1;
        double deg = Math.Atan2(x, y) * 180 / Math.PI;     // 0 = up, 90 = right
        if (deg < 0) deg += 360;
        return (int)Math.Floor((deg + 22.5) / 45) % 8;
    }

    /// face: 0 = Y, 1 = B, 2 = A, 3 = X.
    public static string PetalChar(int petal, int face, bool numbers, bool caps)
    {
        if (petal < 0 || petal > 7 || face < 0 || face > 3) return "";
        string c = (numbers ? PetalsNum : PetalsLower)[petal].Substring(face, 1);
        return caps && !numbers ? c.ToUpperInvariant() : c;
    }
}

/// What the overlay draws. Built on the pad thread, read by the UI thread (immutable once built).
sealed class KbView
{
    public bool Numbers, Caps;         // View: digits + symbols page; Y at the hub: capitals
    public int Petal = -1;             // the petal the stick points at (0 = up, clockwise); -1 = centred
    public bool Moving;               // move mode: the stick drags the keyboard
    public float PosX = -1, PosY = -1, Size = 1f;   // saved spot (fraction of the screen, -1 = bottom-centre) + size
    public float StreamX = -1, StreamY = -1, StreamSize = 1.5f;   // the same on a streaming display (phone / tablet)
    public bool Listening;             // the talk button is held (Hex is recording)
    public string Echo = "", Close = "LT", Talk = "RT";
}

/// The keyboard window: a layered overlay (LayeredOverlay) drawn into one persistent canvas per size.
sealed class KeyboardOverlay : LayeredOverlay
{
    static readonly Color Accent = Theme.Accent;
    /// The static layers (PetalArt's chrome, shadows, face, glow...) are dropped this long after the
    /// keyboard hides, unless it opens again first (a quick reopen reuses them).
    public const int DropAfterMs = 30000;

    volatile KbView target = new KbView();      // written by the pad thread, read by the UI timer
    // motion (UI thread): whole-overlay fade
    float fade = 1f, fadeWant = 1f;
    readonly Stopwatch clock = Stopwatch.StartNew();
    double lastStep;
    readonly Timer anim = new Timer();
    readonly float[] pop = new float[8];         // animated petal "pop-out" 0..1 (UI thread)
    KbView drawn;
    bool dirty = true;

    // petals (Apple style): springs, glass, hints, caret
    readonly Spring[] popS = new Spring[8];
    readonly Spring hubS = Springy(1, 0.30f, 0.8f), hintS = Springy(0, 0.25f, 1f), listenS = Springy(0, 0.35f, 1f), riseS = Springy(0, 0.40f, 0.85f);
    readonly PetalFx fx = new PetalFx();
    GlassSource glassSrc;                        // snapshot of what's behind: at open, on a drop, on a size / DPI change
    Bitmap glassImg;                             // ... cut to the window
    Rectangle glassAt;
    int lastPetal = -2;
    string lastEcho = "";
    double changedAt, caretAt;
    float caretA = 1f;
    bool firstUse;                               // one of the first 3 opens ever: show the face-button map
    bool onStream;                               // shown on a streaming display (its own size and spot)
    volatile bool resnap;                        // the glass setting changed: snapshot again (its blur follows the level)
    volatile bool replace;                       // DPI or display settings changed: place it again, new snapshot
    readonly Timer dropLater = new Timer();      // hidden: the static layers go after DropAfterMs
    Bitmap lastCanvas;                           // the canvas the last frame went into (self-test: reused, not re-made)

    // GPU glass (LayeredOverlay's GPU window mode): the same state and springs, drawn as a GpuFrame
    // plus ink. Chosen each time the keyboard opens; the CPU drawing below stays for gpu = off,
    // Reduce Transparency, a GPU that is not ready, and after GPU failures.
    readonly KbGpu kbGpu = new KbGpu();
    bool animating;                              // the frame being drawn is not the last of its motion
    /// Self-test / --gpulive: no first-use counting in the registry.
    internal static bool NoHintCount;

    // ------------------------------------------------------------------ Settings' preview (round 8)
    /// Settings' live preview (H9 12-07): the real keyboard beside Settings' window (this rectangle)
    /// instead of at its saved spot, pointing at the petals by itself and typing one now and then. It
    /// never counts toward the first-use hints. Empty = the normal keyboard.
    internal Rectangle Beside;
    internal bool Demo;
    KbView[] demoPoint, demoPress;
    double demoAt;
    public const double DemoBeat = 1.1;          // seconds per petal

    /// The preview's next pose: a petal a beat, pressed (a letter typed) for the last part of it.
    void DemoPick()
    {
        if (demoPoint == null)
        {
            demoPoint = new KbView[8];
            demoPress = new KbView[8];
            for (int p = 0; p < 8; p++)
            {
                demoPoint[p] = new KbView { Petal = p, Echo = "Glass" };
                demoPress[p] = new KbView { Petal = p, Echo = "Glass" + KbLayout.PetalChar(p, p % 4, false, false) };
            }
        }
        int petal;
        var want = DemoPressed(clock.Elapsed.TotalSeconds - demoAt, out petal) ? demoPress[petal] : demoPoint[petal];
        if (!ReferenceEquals(target, want)) { target = want; dirty = true; }
    }

    /// Pure (self-tested): the preview's petal t seconds in, and whether its letter is typed yet.
    internal static bool DemoPressed(double t, out int petal)
    {
        t = Math.Max(0, t);
        int beat = (int)(t / DemoBeat);
        petal = beat % 8;
        return t - beat * DemoBeat >= 0.65;
    }

    /// Up, and not fading out.
    internal bool Showing { get { return Visible && fadeWant > 0f; } }

    /// The preview's size beside this rectangle (Settings), as BesideRect makes it.
    internal static Size PreviewSize(Rectangle beside)
    {
        var scr = Screen.FromRectangle(beside);
        var ls = LogicalSize;
        float k = ScaleFor(scr, ls, 1f, false);
        return new Size((int)(ls.Width * k), (int)(ls.Height * k));
    }

    // round 8: Settings' preview is a second keyboard; the static art (PetalArt) is shared, so it goes
    // only when no keyboard is up
    static readonly System.Collections.Generic.List<KeyboardOverlay> all = new System.Collections.Generic.List<KeyboardOverlay>();
    static bool OtherUp(KeyboardOverlay me)
    {
        foreach (var o in all) if (o != me && !o.IsDisposed && o.Visible) return true;
        return false;
    }

    /// Gone now (Settings' preview closing with its card).
    internal void HideNow() { fade = fadeWant = 0f; Gone(); }

    /// A spring with an Apple-style response (seconds to settle, roughly) and damping ratio.
    static Spring Springy(float v, float response, float damping)
    {
        var s = new Spring(v);
        s.Stiffness = (float)Math.Pow(2 * Math.PI / response, 2);
        s.Damping = (float)(4 * Math.PI * damping / response);
        return s;
    }

    /// Steps a spring in small slices (stable at any frame time); true if it moved.
    static bool Run(Spring s, float dt)
    {
        float before = s.Value;
        int n = Math.Max(1, (int)Math.Ceiling(dt * 240));
        bool moving = false;
        for (int i = 0; i < n; i++) moving = s.Step(dt / n);
        return moving || s.Value != before;
    }

    public KeyboardOverlay()
    {
        anim.Interval = 15;
        anim.Tick += delegate { Step(); };
        dropLater.Interval = DropAfterMs;
        dropLater.Tick += delegate { dropLater.Stop(); if (!Visible) { if (!OtherUp(this)) PetalArt.DropAll(); kbGpu.Dispose(); } };
        all.Add(this);
        for (int p = 0; p < 8; p++) popS[p] = Springy(0, 0.30f, 0.8f);
        fx.Lum = LumAt;
        VisibleChanged += delegate { if (Visible) anim.Start(); else anim.Stop(); };
        Glass.Changed += GlassChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
    }

    /// Clear / tinted or Reduce Transparency changed (UI thread): new glass on the next frame.
    void GlassChanged() { resnap = true; dirty = true; }

    /// Resolution / scaling changed: size and spot again, and a new snapshot (on the next frame).
    void DisplayChanged(object sender, EventArgs e) { replace = true; dirty = true; }

    /// Per-monitor DPI changed (another screen, or its scaling). Not WinForms' rescale: the keyboard
    /// sizes itself. In move mode the drop re-places and re-snapshots instead.
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true;
        if (!wasMoving) replace = true;
        dirty = true;
        base.OnDpiChanged(e);
    }

    /// Any thread: the newest state. The UI timer animates towards it.
    public KbView Target { set { target = value; dirty = true; Kick(); } }

    /// The compositor showed an animating frame, or the pad thread changed something: the next step.
    protected override void OnGpuTick()
    {
        if (Visible) Step();
        else if (Gpu != null) Gpu.TickDone();
    }

    /// The GPU link failed for this window: the same keyboard, drawn by the CPU, from this frame on.
    protected override void OnGpuFailed()
    {
        if (!GpuWindow) return;
        bool vis = Visible;
        if (vis) Hide();
        SetGpuWindow(false);
        anim.Interval = 15;
        if (!vis) return;
        Snapshot();
        Show();
        dirty = true;
        Redraw();
    }

    /// Logical size (scale 1.0 = 100 % Windows scaling on H9's 27-inch 1440p screen).
    public static Size LogicalSize { get { return new Size(PetalArt.W, PetalArt.H); } }

    float k = 1f;                                   // current scale (UI thread)
    readonly object moveLock = new object();
    float pendDx, pendDy, pendScale = 1f;           // move-mode input from the pad thread
    bool wasMoving;
    float liveSize = 1f, mcx, mcy;                  // move mode: size + centre (float, so slow drags aren't lost)

    /// Move mode ended: where it was dropped (centre as a fraction of the screen), its size, and
    /// whether that was on a streaming display (saved separately).
    public event Action<float, float, float, bool> Placed;

    /// Any thread (pad, move mode): drag by dx, dy pixels / resize by a factor.
    public void AddMove(float dx, float dy) { lock (moveLock) { pendDx += dx; pendDy += dy; } Kick(); }
    public void AddScale(float f) { lock (moveLock) { pendScale *= f; } Kick(); }

    /// Shows the newest Target (set by the pad thread before this is posted).
    public void ShowAt()
    {
        var v = target;
        bool fresh = !Visible;
        drawn = null;
        if (fresh)
        {
            SetGpuWindow(WantGpuWindow());           // hidden: the only time the window can change how it is drawn
            anim.Interval = GpuWindow ? 50 : 15;     // GPU: the compositor's ticks animate; the timer only blinks the caret
            kbGpu.Settle(v);
        }
        Place(v, Cursor.Position);
        dropLater.Stop();                            // back before the static layers were dropped: reuse them
        if (fresh)
        {
            replace = false;                         // placed above, snapshotted below
            fade = Theme.AnimationsOnCached ? 0f : 1f;   // fade in from nothing; a re-show mid fade-out carries on from there
            firstUse = !NoHintCount && !Demo && HintOpen();
            demoAt = clock.Elapsed.TotalSeconds;
            for (int p = 0; p < 8; p++) { popS[p].Snap(p == v.Petal ? 1 : 0); pop[p] = popS[p].Value; }
            hubS.Snap(v.Petal < 0 ? 1 : 0);
            hintS.Snap(0);
            listenS.Snap(v.Listening ? 1 : 0);
            riseS.Snap(Theme.AnimationsOnCached ? 14f : 0f);
            lastPetal = v.Petal;
            lastEcho = v.Echo;
            changedAt = caretAt = clock.Elapsed.TotalSeconds;
            Snapshot();                              // frosted glass: what is behind it
        }
        fadeWant = 1f;
        lastStep = clock.Elapsed.TotalSeconds;
        animating = fade != fadeWant;
        if (!Visible) Show();
        GpuWake = GpuWindow ? Handle : IntPtr.Zero;
        Redraw();
    }

    /// Frosted glass: what is behind the keyboard. At open it is still hidden. On a drop or a size / DPI
    /// change it is on screen. CPU window: that is fine, the grab (StretchBlt from the screen DC without
    /// CAPTUREBLT) leaves layered windows out, so this one is never in its own snapshot, and the whole
    /// area is taken again (the screen behind may have changed since the open). GPU window: it IS in a
    /// grab, so GpuBackdrop takes the part the keyboard covers from the backdrop it has. Either way it
    /// is not hidden, moved or excluded from capture (that would flicker, or hide it from the Rubylight
    /// stream).
    void Snapshot() { Snapshot(Bounds); }

    /// at: where the keyboard is about to be (GPU; the CPU path always takes it around its bounds).
    void Snapshot(Rectangle at)
    {
        snapshots++;
        DropGlass();
        double t = clock.Elapsed.TotalMilliseconds;
        if (GpuWindow)
        {
            // the GPU blurs it itself: just the pixels behind the window, full size. On screen, a GPU
            // window IS in a screen grab (unlike the layered CPU one), so GpuBackdrop takes the part
            // the keyboard covers from what it already knows (LayeredOverlay.GpuBehind)
            GpuBackdrop(at);
            double gms = clock.Elapsed.TotalMilliseconds - t;
            if (gms > 80) Log.Write("pad", "keyboard glass snapshot took " + (int)gms + " ms");
            return;
        }
        // only around the keyboard (reading the whole screen back is the slow part), with room to drag it a bit
        var b = Bounds;
        var area = Rectangle.Intersect(Screen.FromRectangle(b).Bounds, Rectangle.Inflate(b, b.Width / 3, b.Height / 3));
        glassSrc = GlassSource.FromScreen(area, 20f * k);
        double ms = clock.Elapsed.TotalMilliseconds - t;
        if (ms > 80) Log.Write("pad", "keyboard glass snapshot took " + (int)ms + " ms");
    }

    void DropGlass()
    {
        DropCut();
        if (glassSrc != null) { glassSrc.Dispose(); glassSrc = null; }
    }

    /// The window-sized cut of the snapshot: the engine's pieces built over it go with it.
    void DropCut()
    {
        if (glassImg == null) return;
        LiquidEngine.Release(glassImg);
        glassImg.Dispose();
        glassImg = null;
    }

    /// Hidden: the snapshot and every engine piece over it (the glass, the lenses) go now; the static
    /// layers DropAfterMs later, unless it opens again first.
    void Gone()
    {
        Hide();
        GpuHide();                                   // (also when it was never shown: tests) stops drawing, drops the backdrop
        DropGlass();
        if (!OtherUp(this)) PetalArt.ReleaseGlass();
        dropLater.Stop();
        dropLater.Start();
    }

    /// Brightness behind a window-space rect (picks each glass piece's tint).
    float LumAt(RectangleF r)
    {
        var src = glassSrc;
        return src == null ? 0.5f : src.Lum(new RectangleF(r.X + glassAt.X, r.Y + glassAt.Y, r.Width, r.Height));
    }

    /// Fade out, then hide. Instant when Windows' animation effects are off. ShowAt() during the fade cancels it.
    public void HideAnimated()
    {
        if (!Visible) return;
        if (!Theme.AnimationsOnCached) { fade = fadeWant = 0f; Gone(); return; }
        fadeWant = 0f;
        lastStep = clock.Elapsed.TotalSeconds;
    }

    /// Size for that screen (its Windows scaling x overlay size x keyboard size, fitted), at the
    /// saved spot (fraction of the working area) or bottom-centre. A streaming display (the phone
    /// or tablet is looking at it) has its own size and spot.
    void Place(KbView v, Point onScreen) { var r = PlaceRect(v, onScreen); SetBounds(r.X, r.Y, r.Width, r.Height); }

    /// Where Place would put it (and the scale for there), without moving the window yet.
    Rectangle PlaceRect(KbView v, Point onScreen)
    {
        if (Beside.Width > 0) return BesideRect();
        var scr = Screen.FromPoint(onScreen);
        var wa = scr.WorkingArea;
        var ls = LogicalSize;
        onStream = Displays.IsStream(scr);
        float px = onStream ? v.StreamX : v.PosX, py = onStream ? v.StreamY : v.PosY;
        k = ScaleFor(scr, ls, onStream ? v.StreamSize : v.Size, onStream);
        int w = (int)(ls.Width * k), h = (int)(ls.Height * k);
        int x = (int)(wa.Left + (px >= 0 ? px : 0.5f) * wa.Width - w / 2f);
        int margin = (int)((onStream ? 24 : 0) * k);                           // every canvas has its own bottom margin
        int y = py >= 0 ? (int)(wa.Top + py * wa.Height - h / 2f) : wa.Bottom - h - margin;
        return new Rectangle(Clamp(x, wa.Left, wa.Right - w), Clamp(y, wa.Top, wa.Bottom - h), w, h);
    }

    /// Settings' preview: left of Settings' window when it fits on that screen, else right of it, level
    /// with its middle; the normal size for that screen.
    Rectangle BesideRect()
    {
        var scr = Screen.FromRectangle(Beside);
        var wa = scr.WorkingArea;
        var ls = LogicalSize;
        onStream = false;
        k = ScaleFor(scr, ls, 1f, false);
        int w = (int)(ls.Width * k), h = (int)(ls.Height * k);
        int x = Beside.Left - w >= wa.Left ? Beside.Left - w : Beside.Right;
        int y = Beside.Top + (Beside.Height - h) / 2;
        return new Rectangle(Clamp(x, wa.Left, wa.Right - w), Clamp(y, wa.Top, wa.Bottom - h), w, h);
    }

    /// Scale on a screen. Streaming display: the stream size, smaller on a taller (tablet) stream so
    /// it looks the same size in the hand. Elsewhere: Windows scaling x overlay size x keyboard size.
    static float ScaleFor(Screen scr, Size ls, float size, bool stream)
    {
        var wa = scr.WorkingArea;
        if (stream) return UiScale.Fit(size * StreamFactor(scr.Bounds.Height) * UiScale.User, wa.Width, wa.Height, ls.Width, ls.Height, 0.96f);
        return UiScale.For(new Point(wa.Left + wa.Width / 2, wa.Top + wa.Height / 2), ls.Width, ls.Height, 0.96f, size);
    }

    /// Pure (self-tested): 1080p phone stream = 1, a 1504-px-tall tablet stream = 0.8.
    public static float StreamFactor(int screenHeight) { return Math.Min(1f, 1200f / Math.Max(1, screenHeight)); }

    static int Clamp(int v, int lo, int hi) { return hi < lo ? lo : Math.Max(lo, Math.Min(hi, v)); }

    public void SetView(KbView v) { Target = v; }

    void Step()
    {
        if (Demo && fadeWant > 0f) DemoPick();
        var v = target;
        double now = clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Min(0.05, Math.Max(0, now - lastStep));
        lastStep = now;
        if (fade != fadeWant)
        {
            fade = fadeWant > fade ? Math.Min(fadeWant, fade + dt * 1000f / 140f) : Math.Max(fadeWant, fade - dt * 1000f / 180f);
            dirty = true;
        }
        if (fadeWant <= 0f && fade <= 0f) { Gone(); return; }                  // also when closed before the first fade-in tick
        bool moving = StepPetals(v, now, dt);                              // springs, rise, listening, caret
        if (GpuWindow) moving |= kbGpu.Step(v, dt);                        // the press bloom and the light following the stick
        Drag(v);
        animating = moving || fade != fadeWant;
        if (moving || dirty || !ReferenceEquals(v, drawn)) Redraw();
        else if (Gpu != null) Gpu.TickDone();
    }

    /// What a change of the echo typed: its last character, or null when it only got shorter (delete).
    public static string Typed(string before, string after)
    {
        if (string.IsNullOrEmpty(after)) return null;
        if (before != null && after.Length < before.Length && string.CompareOrdinal(before, 0, after, 0, after.Length) == 0) return null;
        return after.Substring(after.Length - 1);
    }

    /// Petals: springs for the picked petal, hub, hints, listening and open / close; caret blink.
    bool StepPetals(KbView v, double now, float dt)
    {
        if (v.Petal != lastPetal || v.Echo != lastEcho)
        {
            if (v.Echo != lastEcho)
            {
                caretAt = now;
                if (GpuWindow && !v.Listening && !v.Moving) kbGpu.PressAt(PetalArt.PressPoint(v, Typed(lastEcho, v.Echo), k));
            }
            lastPetal = v.Petal;
            lastEcho = v.Echo;
            changedAt = now;
        }
        bool moving = false;
        for (int p = 0; p < 8; p++)
        {
            popS[p].Target = p == v.Petal ? 1f : 0f;
            moving |= Run(popS[p], dt);
            pop[p] = popS[p].Value;
        }
        bool hesitating = v.Petal >= 0 && now - changedAt > 1.4;           // pointing at a petal, not pressing anything
        hubS.Target = v.Petal < 0 && !v.Listening ? 1f : 0f;
        hintS.Target = v.Petal >= 0 && !v.Listening && !v.Moving && (firstUse || hesitating) ? 1f : 0f;
        listenS.Target = v.Listening ? 1f : 0f;
        riseS.Target = fadeWant > 0 ? 0f : 10f;
        moving |= Run(hubS, dt) | Run(hintS, dt) | Run(listenS, dt) | Run(riseS, dt);
        if (listenS.Value > 0.01f) moving = true;                          // the glow and waveform keep moving
        float ca = v.Listening ? 0f : CaretAlpha(now - caretAt);
        if (Math.Abs(ca - caretA) > 0.04f || (ca != caretA && (ca == 0f || ca == 1f))) { caretA = ca; moving = true; }
        return moving;
    }

    /// Caret blink: solid while typing, then on / off every 0.53 s (like macOS; only 2 redraws a second).
    public static float CaretAlpha(double since)
    {
        if (since < 0.6) return 1f;
        return (since - 0.6) % 1.06 < 0.53 ? 1f : 0f;
    }

    /// The face-button map shows on the first 3 opens ever (counted in HKCU\Software\Octo).
    static bool HintOpen()
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Octo"))
            {
                int n = key.GetValue("KeyboardHintOpens") is int ? (int)key.GetValue("KeyboardHintOpens") : 0;
                if (n >= 3) return false;
                key.SetValue("KeyboardHintOpens", n + 1, Microsoft.Win32.RegistryValueKind.DWord);
                return true;
            }
        }
        catch (Exception) { return false; }
    }

    /// Move mode: apply the pad's drag / resize; report the drop spot when it ends.
    void Drag(KbView v)
    {
        float dx, dy, sc;
        lock (moveLock) { dx = pendDx; dy = pendDy; sc = pendScale; pendDx = pendDy = 0; pendScale = 1f; }
        if (v.Moving)
        {
            if (!wasMoving)
            {
                wasMoving = true; liveSize = onStream ? v.StreamSize : v.Size; mcx = Left + Width / 2f; mcy = Top + Height / 2f;
                // GPU: the drop cannot grab the screen under a keyboard that is on it. Its whole work area
                // is taken now, while the keyboard still sits on the backdrop it knows; the drop cuts its
                // glass out of this picture (the keyboard never leaves this work area while it moves)
                if (GpuWindow) GpuBehind(Screen.FromPoint(new Point((int)mcx, (int)mcy)).WorkingArea);
            }
            if (dx == 0 && dy == 0 && sc == 1f) return;
            if (sc != 1f) liveSize = Math.Max(0.4f, Math.Min(3f, liveSize * sc));
            var ls = LogicalSize;
            var scr = Screen.FromPoint(new Point((int)mcx, (int)mcy));
            var wa = scr.WorkingArea;
            k = ScaleFor(scr, ls, liveSize, onStream);
            int w = (int)(ls.Width * k), h = (int)(ls.Height * k);
            mcx = Math.Max(wa.Left + w / 2f, Math.Min(wa.Right - w / 2f, mcx + dx));
            mcy = Math.Max(wa.Top + h / 2f, Math.Min(wa.Bottom - h / 2f, mcy + dy));
            SetBounds((int)(mcx - w / 2f), (int)(mcy - h / 2f), w, h);
            dirty = true;
        }
        else if (wasMoving)
        {
            wasMoving = false;
            var wa = Screen.FromControl(this).WorkingArea;
            float fx = (Left + Width / 2f - wa.Left) / wa.Width, fy = (Top + Height / 2f - wa.Top) / wa.Height;
            var ev = Placed;
            if (ev != null) ev(fx, fy, liveSize, onStream);
            Snapshot();                                  // dropped: glass from what is behind it now (it may be far from the open spot, or bigger)
            dirty = true;
        }
    }

    void Redraw()
    {
        dirty = false;
        var v = target;
        drawn = v;
        if (!IsHandleCreated) return;
        if (!v.Moving && replace)
        {
            replace = false;
            // DPI or display change: new size, and glass for the new area
            var to = PlaceRect(v, new Point(Left + Width / 2, Top + Height / 2));
            if (GpuWindow)
            {
                Snapshot(to);                                                    // before the move: the keyboard is patched out where it still is
                SetBounds(to.X, to.Y, to.Width, to.Height);
            }
            else
            {
                SetBounds(to.X, to.Y, to.Width, to.Height);
                Snapshot();                                                      // the grab skips this (layered) window
            }
        }
        if (resnap)
        {
            resnap = false;
            // CPU: the snapshot is blurred for the level, so it is taken again (the grab skips this layered
            // window). GPU: its backdrop is the plain screen and the blur is the shader's: nothing to retake
            if (glassSrc != null && !GpuWindow && !v.Moving) Snapshot();
        }
        if (GpuWindow)
        {
            FxNow(null);
            FrameGpu(v, pop, fx);
            return;
        }
        var b = Bounds;
        if (glassSrc == null) DropCut();
        else if (v.Moving) { }                            // dragging: plain glass below, a new snapshot on the drop
        else if (glassImg == null || b != glassAt)
        {
            DropCut();
            glassImg = glassSrc.Under(b);
            glassAt = b;
        }
        FxNow(v.Moving ? null : glassImg);
        Frame(v, pop, fx);
    }

    // the animation state of this moment, for either drawing path
    void FxNow(Bitmap glass)
    {
        fx.Glass = glass;
        fx.Rise = riseS.Value;
        fx.Hub = Math.Max(0, hubS.Value);                  // a spring can dip below 0 (negative = settle from the view)
        fx.Hints = Math.Max(0, hintS.Value);
        fx.Listen = Math.Max(0, listenS.Value);
        fx.Caret = caretA;
        fx.Time = clock.Elapsed.TotalSeconds;
    }

    /// One frame on the GPU: the shapes of this moment, the ink if what it shows changed, and - while
    /// anything still moves - a request for the compositor's next tick (OnGpuTick steps the springs).
    void FrameGpu(KbView v, float[] pops, PetalFx f)
    {
        var ov = Gpu;
        if (ov == null) return;
        var b = Bounds;
        GpuShow(LiveGlass && !v.Moving);
        float a = fadeWant < fade ? fade : Theme.EaseOutCubic(fade);          // eases in, fades out linearly
        kbGpu.Update(v, pops, b.Width, b.Height, k, f, a, a);
        kbGpu.Frame.Animating = animating;
        kbGpu.Upload(ov);
        ov.Submit(kbGpu.Frame);
    }

    /// One frame on screen: drawn into the persistent canvas (one DIB per window size, kept between
    /// frames, so no bitmap is made or converted per frame) and pushed with the whole-overlay fade.
    void Frame(KbView v, float[] pops, PetalFx f)
    {
        var cv = Canvas(Width, Height);
        using (var g = Graphics.FromImage(cv)) Draw(g, v, pops, cv.Width, cv.Height, k, f);
        float a = fadeWant < fade ? fade : Theme.EaseOutCubic(fade);                                 // eases in, fades out linearly
        PushAlpha = (byte)Math.Max(0, Math.Min(255, (int)(255 * a)));                                // whole-overlay fade
        PushCanvas();
        lastCanvas = cv;
    }

    // ------------------------------------------------------------------ --kbcost / self-test hooks
    /// The real frame path on this window without ever showing it: off-screen, w x h at scale kk.
    internal void CostSetup(int w, int h, float kk) { CostSetup(w, h, kk, false); }

    /// The same on the GPU path (gpu = true and the GPU is available): a swap chain on the hidden window.
    internal void CostSetup(int w, int h, float kk, bool gpu)
    {
        SetGpuWindow(gpu && !ForceCpu && GpuHost.Available);
        IntPtr hwnd = Handle;                         // a hidden layered window: UpdateLayeredWindow works, nothing shows
        k = kk;
        fade = fadeWant = 1f;
        animating = false;
        SetBounds(-32000, -32000, w, h);
    }

    /// One real frame (canvas + push, or shapes + ink + submit) of v with f's animation values.
    internal void CostFrame(KbView v, float[] pops, PetalFx f)
    {
        if (GpuWindow) FrameGpu(v, pops, f);
        else Frame(v, pops, f);
    }

    /// Self-test / --kbcost: the GPU side of this keyboard.
    internal KbGpu GpuState { get { return kbGpu; } }
    internal void GpuBackdropForTest(int[] px) { if (Gpu != null) Gpu.SetBackdrop(px); }
    internal void GpuFailedForTest() { OnGpuFailed(); }
    /// Self-test: the snapshot a show / drop takes, and a new target drawn after a DPI / display change
    /// (re-placed, new glass).
    internal void SnapshotForTest() { Snapshot(); }
    internal void ReplaceForTest(KbView v) { target = v; replace = true; Redraw(); }

    /// The canvas the last frame was drawn into.
    internal Bitmap LastCanvas { get { return lastCanvas; } }

    /// Self-test: what hiding does (on a window that was never shown), and whether the drop is armed.
    internal void GoneForTest() { Gone(); }
    internal bool DropPending { get { return dropLater.Enabled; } }

    /// Self-test: a move-mode step (v.Moving = dragging; then not = the drop), and snapshots taken so far.
    internal void DragForTest(KbView v) { Drag(v); }
    internal int Snapshots { get { return snapshots; } }
    int snapshots;

    // ------------------------------------------------------------------ drawing (also used by --render)
    /// Settled look (no animation in flight): for --render.
    public static Bitmap Render(KbView v, int w, int h, float k) { return Render(v, w, h, k, null); }

    /// Settled look over a glass backdrop (fx: the glass, hints) for --render.
    public static Bitmap Render(KbView v, int w, int h, float k, PetalFx fx)
    {
        var settled = new float[8];
        if (v.Petal >= 0 && v.Petal < 8) settled[v.Petal] = 1;
        return Render(v, settled, w, h, k, fx);
    }

    /// fx: the petal keyboard's glass + animation state (null = settled, plain dark glass).
    /// A new bitmap per call: for --render and the self-test (the overlay draws into its canvas).
    public static Bitmap Render(KbView v, float[] pop, int w, int h, float k, PetalFx fx)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp)) Draw(g, v, pop, w, h, k, fx);
        return bmp;
    }

    /// The whole frame into g (PetalArt.Draw sets every pixel: no clear needed first).
    static void Draw(Graphics g, KbView v, float[] pop, int w, int h, float k, PetalFx fx)
    {
        PetalArt.Draw(g, v, pop, w, h, k, fx ?? new PetalFx());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            all.Remove(this);
            Glass.Changed -= GlassChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            anim.Dispose();
            dropLater.Dispose();
            DropGlass();
            kbGpu.Dispose();
        }
        base.Dispose(disposing);
    }
}
