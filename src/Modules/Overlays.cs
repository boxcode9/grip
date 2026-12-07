// Octo - see-through overlays in Apple's Liquid Glass (dark): the find-my-pointer ring, the gamepad
// quick menu, and the base every glass popup uses (Osd, tray hover card). Per-pixel-alpha layered
// windows that never take focus and let clicks through. Glass is built once per open (a GlassSource
// snapshot + Glass.Liquid); animation frames only composite cached layers into one persistent
// 32-bit DIB, so a frame allocates nothing big.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// Base: a layered, click-through, no-activate topmost window drawn from a 32-bit premultiplied bitmap.
abstract class LayeredOverlay : Form
{
    protected LayeredOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    /// A window that takes clicks (the left-click card's Save / Undo). Still never activated: the app
    /// in front keeps the keyboard focus (NOACTIVATE). Drawn on the CPU, so it hit-tests by its pixels.
    protected virtual bool Clickable { get { return false; } }
    /// Round 8: a Clickable window that may still be drawn by the GPU (the left-click card's drop). A GPU
    /// window has no pixels to hit-test by, so it starts click-through and the window makes itself
    /// clickable while the pointer is over what it shows (ClickThrough).
    protected virtual bool ClicksOnGpu { get { return false; } }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80000 /*LAYERED*/ | 0x08000000 /*NOACTIVATE*/ | 0x80 /*TOOLWINDOW*/ | 0x8 /*TOPMOST*/;
            if (!Clickable || gpuWindow) cp.ExStyle |= 0x20 /*TRANSPARENT: clicks go through*/;
            if (gpuWindow) cp.ExStyle |= 0x00200000 /*NOREDIRECTIONBITMAP: DirectComposition draws it*/;
            return cp;
        }
    }

    /// GPU window of a Clickable one: clicks go through (false = the window takes them). Only changes the
    /// style when it differs.
    protected void ClickThrough(bool through)
    {
        if (!IsHandleCreated || !gpuWindow || !Clickable) return;
        IntPtr h = Handle;
        int ex = GpuW.GetWindowLong(h, -20 /*GWL_EXSTYLE*/);
        int want = through ? ex | 0x20 : ex & ~0x20;
        if (want != ex) GpuW.SetWindowLong(h, -20, want);
    }

    // ------------------------------------------------------------------ GPU window mode
    // The same window, drawn by the GPU: no redirection surface, a swap chain shown through
    // DirectComposition (GpuOverlay) instead of UpdateLayeredWindow. Still layered (click-through needs
    // it), so it gets a constant alpha of 255 once. A window that has been pushed with
    // UpdateLayeredWindow cannot change over, so the switch re-creates the handle: only while hidden.
    bool gpuWindow;
    GpuOverlay gpuOv;
    Rectangle gpuAt;                             // the bounds the GPU link was last told (empty = not told since it hid)
    bool gpuLive;
    volatile bool gpuKicked;
    /// Failed GPU links of this window (not "gpu = off", not a device that is still coming back): the
    /// CPU for a minute after each, and for good after 3.
    protected int GpuFails;
    int gpuFailTick;
    internal static int GpuRetryMs = 60000;
    internal int GpuFailsForTest { get { return GpuFails; } }
    /// Self-test: this window's GPU link fails now (as a failed frame would: Failed, then WM_FAILED).
    internal void FailGpuForTest()
    {
        if (gpuOv == null) return;
        gpuOv.FailForTest();
        var m = Message.Create(Handle, GpuOverlay.WM_FAILED, IntPtr.Zero, IntPtr.Zero);
        WndProc(ref m);
    }
    /// GPU mode, on screen: the window Kick() wakes (set after Show, cleared when it hides).
    protected IntPtr GpuWake;
    /// Self-test: never the GPU path.
    internal bool ForceCpu;
    /// Self-test: everything a show does except putting the window on screen.
    internal bool TestHidden;
    internal bool GpuActive { get { return gpuWindow && gpuOv != null && !gpuOv.Failed; } }
    internal GpuOverlay GpuLink { get { return gpuOv; } }

    /// Show(), unless a test keeps this window off the screen.
    protected void ShowOverlay()
    {
        if (Visible) return;
        if (TestHidden) { IntPtr h = Handle; return; }
        Show();
    }

    /// Should this window be drawn by the GPU the next time it opens?
    protected bool WantGpuWindow()
    {
        if (ForceCpu || (Clickable && !ClicksOnGpu) || GpuFails >= 3 || Glass.Solid) return false;
        if (GpuFails > 0 && unchecked(Environment.TickCount - gpuFailTick) < GpuRetryMs) return false;
        return GpuHost.Ready;
    }

    /// Tells the GPU link the window's size and place (only when they changed, or after it hid).
    /// live: the glass follows the window behind it (Windows.Graphics.Capture).
    protected void GpuShow(bool live)
    {
        if (gpuOv == null) return;
        var b = Bounds;
        if (b == gpuAt && live == gpuLive) return;
        gpuAt = b;
        gpuLive = live;
        gpuOv.Show(b.Width, b.Height, b.X, b.Y, live);
    }

    /// Any thread, GPU mode: there is no 15 ms timer to notice a change, so wake the UI thread now
    /// (one message at a time; it arrives as OnGpuTick).
    protected void Kick()
    {
        IntPtr h = GpuWake;
        if (h == IntPtr.Zero || gpuKicked) return;
        gpuKicked = true;
        GpuW.PostMessage(h, GpuOverlay.WM_TICK, IntPtr.Zero, IntPtr.Zero);
    }

    /// However it was hidden: the GPU stops drawing and blanks its picture (no stale frame at the next show).
    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible)
        {
            GpuWake = IntPtr.Zero;
            GpuHide();
        }
        base.OnVisibleChanged(e);
    }

    /// Stops the GPU drawing this window and drops its backdrop (the next GpuShow starts clean).
    protected void GpuHide()
    {
        gpuAt = Rectangle.Empty;
        backPx = null;
        backAt = Rectangle.Empty;
        if (gpuOv != null) gpuOv.Hide();
    }

    // ---- the backdrop of a GPU window. A layered window drawn with UpdateLayeredWindow is left out of
    // a plain screen grab, so the CPU overlays can snapshot the screen while they are on it. A
    // DirectComposition window is NOT left out (seen on the real screen, --gpulive): a grab taken while
    // this window is visible has the window's own glass in it. Hiding it for the grab would flicker, and
    // WDA_EXCLUDEFROMCAPTURE would take it out of the Rubylight stream. So the part of a new grab that
    // the window covers right now is taken from the backdrop it already has: that was grabbed while the
    // window was hidden (or patched the same way), so it never holds the window itself.
    int[] backPx;                                // the newest backdrop pixels of this window
    Rectangle backAt;                            // the screen area they show
    /// Self-test: stands in for the screen grab (area -> its pixels), and "this window is on screen".
    internal static Func<Rectangle, int[]> GrabForTest;
    internal bool TestOnScreen;
    /// Grabs patched / pixels the window covered that no earlier backdrop knew (tests, log).
    internal static int BackdropPatches, BackdropUnknown;

    /// The screen behind `area` (screen px), free of this window: see above. Remembered as what the
    /// next grab patches from. Call it BEFORE moving the window: the window must still be where the
    /// screen shows it.
    protected int[] GpuBehind(Rectangle area)
    {
        int[] px = null;
        try
        {
            int w, h;
            px = GrabForTest != null ? GrabForTest(area) : Glass.GrabPixels(area, 1, out w, out h);
            if (px != null && px.Length != area.Width * area.Height) px = null;
        }
        catch (Exception ex) { Log.Write("gpu", GetType().Name + ": backdrop grab failed: " + ex.Message); }
        if (px != null && gpuWindow && ((Visible && !gpuAt.IsEmpty) || TestOnScreen))
        {
            int unknown = BackdropPatch.Apply(px, area, backPx, backAt, Bounds);
            BackdropPatches++;
            BackdropUnknown += unknown;
            if (unknown > 0) Log.Write("gpu", GetType().Name + ": " + unknown + " px of a new backdrop were under the window itself");
        }
        backPx = px;
        backAt = px != null ? area : Rectangle.Empty;
        return px;
    }

    /// The same, handed to the GPU link as this window's backdrop (area = where the window is about to be).
    protected void GpuBackdrop(Rectangle area)
    {
        int[] px = GpuBehind(area);
        var ov = gpuOv;
        if (ov != null) ov.SetBackdrop(px);
    }

    /// Self-test: the newest backdrop and its area.
    internal int[] BackdropForTest { get { return backPx; } }
    internal Rectangle BackdropAtForTest { get { return backAt; } }
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int flags);

    /// True while this window is drawn through GpuOverlay.
    protected bool GpuWindow { get { return gpuWindow; } }

    /// Round 6 (H9, 12-06): every glass window on the desktop - popups, the tray card, the quick menu,
    /// the pointer ring and the keyboard - follows what is behind it live, at the display's rate,
    /// unless Settings > General > Live glass is off ([general] glass_live).
    internal static bool LiveGlass { get { return GpuHost.LiveBackdrop; } }

    /// Self-test: what this window last asked the GPU link for (true = live glass).
    internal bool GpuLiveForTest { get { return gpuLive; } }

    /// The GPU link of this window (GPU window mode, handle created), or null.
    protected GpuOverlay Gpu { get { return gpuOv; } }

    /// Switches between GDI (UpdateLayeredWindow) and GPU drawing. Call while hidden.
    protected void SetGpuWindow(bool on)
    {
        if (gpuWindow == on && (!on || !IsHandleCreated || (gpuOv != null && !gpuOv.Failed))) return;
        DropGpu();
        gpuAt = Rectangle.Empty;
        bool was = gpuWindow;
        gpuWindow = on;
        if (!IsHandleCreated)
        {
            if (on) { IntPtr h = Handle; }          // made now, so the link is there before the first show (backdrop, ink)
            return;
        }
        if (was != on) RecreateHandle();            // OnHandleCreated makes the GpuOverlay
        else if (on) gpuOv = new GpuOverlay(Handle, GetType().Name);     // a failed link: a fresh one on the same window
    }

    void DropGpu()
    {
        if (gpuOv == null) return;
        try { gpuOv.Dispose(); } catch (Exception ex) { Log.Write("gpu", GetType().Name + ": " + ex.Message); }
        gpuOv = null;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!gpuWindow) return;
        SetLayeredWindowAttributes(Handle, 0, 255, 2 /*LWA_ALPHA*/);
        gpuOv = new GpuOverlay(Handle, GetType().Name);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        DropGpu();
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == GpuOverlay.WM_TICK) { gpuKicked = false; if (gpuOv != null) OnGpuTick(); return; }
        if (m.Msg == GpuOverlay.WM_PLAYED) { if (gpuOv != null) OnGpuPlayed(); return; }
        if (m.Msg == GpuOverlay.WM_FAILED)
        {
            var ov = gpuOv;
            if (ov == null || !ov.Failed || ov.FailSeen) return;       // from a link this window no longer has, or handled
            ov.FailSeen = true;
            if (gpuWindow && GpuHost.Enabled && !ov.NoDevice) { GpuFails++; gpuFailTick = Environment.TickCount; }
            OnGpuFailed();
            return;
        }
        base.WndProc(ref m);
    }

    /// The compositor showed a frame that said Animating: step the animation and Submit the next one
    /// (or call Gpu.TickDone() if nothing moved).
    protected virtual void OnGpuTick() { if (gpuOv != null) gpuOv.TickDone(); }

    /// A frame program (GpuOverlay.Play) reached its last frame.
    protected virtual void OnGpuPlayed() { }

    /// The GPU link of this window failed (not a device loss): draw with the CPU from here. What is on
    /// screen is shown again by the CPU, not dropped (WantGpuWindow is false now, or the GPU is off).
    protected virtual void OnGpuFailed() { }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Native.POINT pos, ref SIZE size, IntPtr src, ref Native.POINT srcPos, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// Whole-window opacity used by Push / PushCanvas (0..255): fades without redrawing the content.
    protected byte PushAlpha = 255;

    // the persistent frame surface: a top-down 32-bit DIB that GDI+ draws into directly
    IntPtr dibDc, dib, dibOld;
    Bitmap canvas;

    /// The frame surface, w x h premultiplied ARGB (kept between frames; re-made on a size change).
    /// Draw into it, then PushCanvas(). UI thread only.
    protected Bitmap Canvas(int w, int h)
    {
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        if (canvas != null && canvas.Width == w && canvas.Height == h) return canvas;
        FreeCanvas();
        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        IntPtr screen = GetDC(IntPtr.Zero), bits;
        try
        {
            dibDc = CreateCompatibleDC(screen);
            dib = CreateDIBSection(dibDc, ref bi, 0, out bits, IntPtr.Zero, 0);
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
        if (dib == IntPtr.Zero || bits == IntPtr.Zero)
        {
            FreeCanvas();
            canvas = new Bitmap(w, h, PixelFormat.Format32bppPArgb);    // no DIB: PushCanvas falls back to Push
            return canvas;
        }
        dibOld = SelectObject(dibDc, dib);
        canvas = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
        return canvas;
    }

    /// Puts the canvas on screen at the window's position, with PushAlpha.
    protected void PushCanvas()
    {
        if (canvas == null || !IsHandleCreated) return;
        if (dib == IntPtr.Zero) { Push(canvas); return; }
        GdiFlush();
        IntPtr screen = GetDC(IntPtr.Zero);
        try
        {
            var size = new SIZE { cx = canvas.Width, cy = canvas.Height };
            var src = new Native.POINT();
            var pos = new Native.POINT { X = Left, Y = Top };
            var blend = new BLEND { Op = 0, Flags = 0, Alpha = PushAlpha, Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref pos, ref size, dibDc, ref src, 0, ref blend, 2);
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    void FreeCanvas()
    {
        if (canvas != null) { canvas.Dispose(); canvas = null; }
        if (dibDc != IntPtr.Zero && dibOld != IntPtr.Zero) SelectObject(dibDc, dibOld);
        if (dib != IntPtr.Zero) Native.DeleteObject(dib);
        if (dibDc != IntPtr.Zero) DeleteDC(dibDc);
        dib = dibDc = dibOld = IntPtr.Zero;
    }

    /// Puts any 32-bit bitmap on screen (allocates a DIB per call: fine for one-off frames).
    protected void Push(Bitmap bmp)
    {
        if (!IsHandleCreated) return;
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hbmp = bmp.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(mem, hbmp);
            var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
            var src = new Native.POINT();
            var pos = new Native.POINT { X = Left, Y = Top };
            var blend = new BLEND { Op = 0, Flags = 0, Alpha = PushAlpha, Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref src, 0, ref blend, 2);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (hbmp != IntPtr.Zero) Native.DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// Re-asserts the top of the topmost band: full-screen topmost windows created after us
    /// (Lossless Scaling's output window, some games) would otherwise cover the overlay.
    protected void KeepOnTop()
    {
        if (IsHandleCreated) SetWindowPos(Handle, new IntPtr(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /*NOSIZE|NOMOVE|NOACTIVATE*/);
    }

    protected override void Dispose(bool disposing)
    {
        DropGpu();
        FreeCanvas();
        base.Dispose(disposing);
    }

    protected static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// Shared bits of the glass overlays: springs, symbols (Segoe Fluent glyphs, optically centred),
/// text formats, and which symbol an action label gets.
static class Lg
{
    // glyphs Theme doesn't name (Segoe Fluent Icons / MDL2)
    public const string IcoRecord = "", IcoTaskView = "", IcoPointer = "", IcoProject = "",
                        IcoLock = "", IcoFitPage = "", IcoMusic = "", IcoFolder = "",
                        IcoCopy = "", IcoPaste = "", IcoUndo = "", IcoMinimize = "";

    /// A spring with an Apple-style response (seconds, ~ the settle time) and damping ratio (1 = no overshoot).
    public static Spring Springy(float v, float response, float damping)
    {
        var s = new Spring(v);
        s.Stiffness = (float)Math.Pow(2 * Math.PI / response, 2);
        s.Damping = (float)(4 * Math.PI * damping / response);
        return s;
    }

    /// Steps a spring in small slices (stable at any frame time); true while it moves.
    public static bool Run(Spring s, float dt)
    {
        float before = s.Value;
        int n = Math.Max(1, (int)Math.Ceiling(dt * 240));
        bool moving = false;
        for (int i = 0; i < n; i++) moving = s.Step(dt / n);
        return moving || s.Value != before;
    }

    /// Pure (self-tested): the 0 -> 1 step response of the same spring after sec seconds (overshoots when damping < 1).
    public static float SpringStep(float sec, float response, float damping)
    {
        if (sec <= 0) return 0;
        double w0 = 2 * Math.PI / response, z = Math.Max(0.05, Math.Min(0.999, damping));
        double wd = w0 * Math.Sqrt(1 - z * z);
        return (float)(1 - Math.Exp(-z * w0 * sec) * (Math.Cos(wd * sec) + z * w0 / wd * Math.Sin(wd * sec)));
    }

    public static Color A(Color c, float a) { return Color.FromArgb(Math.Max(0, Math.Min(255, (int)(255 * a + 0.5f))), c.R, c.G, c.B); }

    public static readonly StringFormat Centre = Make(StringAlignment.Center, false);
    public static readonly StringFormat LeftLine = Make(StringAlignment.Near, true);

    static StringFormat Make(StringAlignment h, bool oneLine)
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.Alignment = h;
        f.LineAlignment = StringAlignment.Near;
        f.FormatFlags |= StringFormatFlags.NoClip;
        if (oneLine) { f.FormatFlags |= StringFormatFlags.NoWrap; f.Trimming = StringTrimming.EllipsisCharacter; }
        return f;
    }

    static readonly object gate = new object();
    static readonly Dictionary<string, GraphicsPath> glyphs = new Dictionary<string, GraphicsPath>();
    static FontFamily iconFamily;
    static Bitmap measureBmp;
    static Graphics measureG;

    /// Width of one line of text (typographic, no GDI+ padding).
    public static float TextWidth(string s, Font f)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        lock (gate)
        {
            if (measureG == null) { measureBmp = new Bitmap(1, 1); measureG = Graphics.FromImage(measureBmp); measureG.TextRenderingHint = TextRenderingHint.AntiAlias; }
            return measureG.MeasureString(s, f, new PointF(0, 0), StringFormat.GenericTypographic).Width;
        }
    }

    // ---- pad symbols inside a line of text (round 5): "Pad Mouse Off · View+Start" draws the View and
    // Start buttons from the icon font instead of the words. Write them as PadView / PadStart chars.
    public const char PadView = '\uEECA', PadStart = '\uEDE3';
    public const string PadViewS = "\uEECA", PadStartS = "\uEDE3", PadCombo = "\uEECA+\uEDE3";
    public static bool IsPadGlyph(char ch) { return ch == PadView || ch == PadStart; }
    public static bool HasPadGlyph(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        for (int i = 0; i < s.Length; i++) if (IsPadGlyph(s[i])) return true;
        return false;
    }

    // a symbol is 1.2x the text's size and sits PadGap px (x k) from its neighbours; "+" is dimmer
    const float RunGlyphScale = 1.2f, RunGap = 2f, RunPlusAlpha = 0.6f;
    static readonly StringFormat RunFmt = MakeRun();
    static StringFormat MakeRun()
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        return f;
    }

    static float SpanWidth(string s, Font f)
    {
        lock (gate)
        {
            if (measureG == null) { measureBmp = new Bitmap(1, 1); measureG = Graphics.FromImage(measureBmp); measureG.TextRenderingHint = TextRenderingHint.AntiAlias; }
            return measureG.MeasureString(s, f, new PointF(0, 0), RunFmt).Width;
        }
    }

    /// The ink box of a symbol of size px (em), centred on (0, 0).
    public static RectangleF GlyphInk(string glyph, float px)
    {
        lock (gate) return GlyphPath(glyph, px).GetBounds();
    }

    /// Width of one line that may hold pad symbols (TextWidth when it holds none). k = the scale.
    public static float RunWidth(string s, Font f, float k)
    {
        if (!HasPadGlyph(s)) return TextWidth(s, f);
        float w = 0, gpx = f.Size * RunGlyphScale;
        int i = 0;
        while (i < s.Length)
        {
            if (IsPadGlyph(s[i])) { w += GlyphInk(s[i] == PadView ? PadViewS : PadStartS, gpx).Width + 2 * RunGap * k; i++; continue; }
            int j = i;
            while (j < s.Length && !IsPadGlyph(s[j])) j++;
            w += SpanWidth(s.Substring(i, j - i), f);
            i = j;
        }
        return w;
    }

    /// Draws one line of text at (x, y), at most maxW wide, with any pad symbols drawn from the icon
    /// font (a little brighter than grey text, so they read as buttons). Plain text = DrawString(LeftLine).
    public static void DrawRun(Graphics g, string s, Font f, Color col, float x, float y, float maxW, float k)
    {
        if (string.IsNullOrEmpty(s)) return;
        float h = f.GetHeight();
        if (!HasPadGlyph(s))
        {
            using (var b = new SolidBrush(col)) g.DrawString(s, f, b, new RectangleF(x, y, maxW, h + 2), LeftLine);
            return;
        }
        float gpx = f.Size * RunGlyphScale, end = x + maxW, mid = y + h * 0.5f + 0.5f * k;
        Color gc = A(col, Math.Min(1f, col.A / 255f * 1.35f)), pc = A(col, col.A / 255f * RunPlusAlpha);
        int i = 0;
        while (i < s.Length && x < end)
        {
            if (IsPadGlyph(s[i]))
            {
                string gl = s[i] == PadView ? PadViewS : PadStartS;
                float gw = GlyphInk(gl, gpx).Width;
                Glyph(g, gl, gpx, new PointF(x + RunGap * k + gw / 2f, mid), gc);
                x += gw + 2 * RunGap * k;
                i++;
                continue;
            }
            int j = i;
            while (j < s.Length && !IsPadGlyph(s[j])) j++;
            string part = s.Substring(i, j - i);
            using (var b = new SolidBrush(part == "+" ? pc : col))
                g.DrawString(part, f, b, new RectangleF(x, y, Math.Max(1, end - x), h + 2), RunFmt);
            x += SpanWidth(part, f);
            i = j;
        }
    }

    // the cached path of a symbol, centred on its own ink (call under gate)
    static GraphicsPath GlyphPath(string glyph, float px)
    {
        GraphicsPath p;
        string key = glyph + "@" + px.ToString("0.0");
        if (!glyphs.TryGetValue(key, out p))
        {
            if (glyphs.Count > 300) { foreach (var old in glyphs.Values) old.Dispose(); glyphs.Clear(); }
            if (iconFamily == null) iconFamily = new FontFamily(Theme.FontIcons);
            p = new GraphicsPath();
            p.AddString(glyph, iconFamily, 0, px, new PointF(0, 0), StringFormat.GenericTypographic);
            var b = p.GetBounds();
            using (var m = new Matrix()) { m.Translate(-(b.X + b.Width / 2), -(b.Y + b.Height / 2)); p.Transform(m); }
            glyphs[key] = p;
        }
        return p;
    }

    /// Draws a symbol of size px (em), centred on its own ink at c, in colour col.
    public static void Glyph(Graphics g, string glyph, float px, PointF c, Color col)
    {
        if (string.IsNullOrEmpty(glyph) || px < 1) return;
        lock (gate)
        {
            GraphicsPath p = GlyphPath(glyph, px);
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(c.X, c.Y);
            using (var br = new SolidBrush(col)) g.FillPath(br, p);
            g.Restore(st);
        }
    }

    /// The symbol for an action label (quick menu slots); IcoMore when nothing fits, null for an empty slot.
    public static string GlyphFor(string label)
    {
        string t = (label ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0) return null;
        if (Has(t, "flip mode", "flip-mode")) return Theme.IcoRefresh;
        if (Has(t, "save mode", "save-mode")) return Theme.IcoPin;
        if (Has(t, "screenshot", "snip", "capture", "print screen")) return Theme.IcoCamera;
        if (Has(t, "record", "clip")) return IcoRecord;
        if (Has(t, "lossless", "scaling", "upscal")) return Theme.IcoScale;
        if (Has(t, "mic")) return Has(t, "unmute", " on") ? Theme.IcoMic : Theme.IcoMicOff;
        if (Has(t, "volume", "sound", "audio", "mute")) return Has(t, "mute") ? Theme.IcoMute : Theme.IcoVolume;
        if (Has(t, "close", "alt+f4", "quit app")) return Theme.IcoClose;
        if (Has(t, "desktop")) return Theme.IcoDesktop;
        if (Has(t, "switch", "task view", "alt+tab", "windows")) return IcoTaskView;
        if (Has(t, "couch", "playnite", "big picture")) return Theme.IcoTv;
        if (Has(t, "keyboard", "type")) return Theme.IcoKeyboard;
        if (Has(t, "awake", "caffeine", "no sleep")) return Theme.IcoSun;
        if (Has(t, "sleep")) return Theme.IcoMoon;
        if (Has(t, "pointer", "cursor", "precision")) return IcoPointer;
        if (Has(t, "setting", "preference", "options")) return Theme.IcoSettings;
        if (Has(t, "display", "monitor", "screen", "project")) return IcoProject;
        if (Has(t, "maximi", "full screen", "fullscreen")) return IcoFitPage;
        if (Has(t, "minimi")) return IcoMinimize;
        if (Has(t, "pause")) return Theme.IcoPause;
        if (Has(t, "play", "music", "media")) return Has(t, "music") ? IcoMusic : Theme.IcoPlay;
        if (Has(t, "next", "skip")) return Theme.IcoNext;
        if (Has(t, "previous", "prev")) return Theme.IcoPrev;
        if (Has(t, "lock")) return IcoLock;
        if (Has(t, "power", "shut down", "shutdown", "restart")) return Theme.IcoPower;
        if (Has(t, "search", "find")) return Theme.IcoSearch;
        if (Has(t, "home", "start")) return Theme.IcoHome;
        if (Has(t, "browser", "web", "chrome", "firefox", "edge")) return Theme.IcoGlobe;
        if (Has(t, "refresh", "reload")) return Theme.IcoRefresh;
        if (Has(t, "pad", "controller")) return Theme.IcoGamepad;
        if (Has(t, "mouse", "click")) return Theme.IcoMouse;
        if (Has(t, "folder", "files", "explorer")) return IcoFolder;
        if (Has(t, "copy")) return IcoCopy;
        if (Has(t, "paste")) return IcoPaste;
        if (Has(t, "undo")) return IcoUndo;
        if (Has(t, "camera", "photo")) return Theme.IcoCamera;
        if (Has(t, "video")) return Theme.IcoVideo;
        if (Has(t, "log")) return Theme.IcoLog;
        if (Has(t, "app")) return Theme.IcoApps;
        return Theme.IcoMore;
    }

    static bool Has(string t, params string[] words)
    {
        foreach (string w in words) if (t.Contains(w)) return true;
        return false;
    }

    /// DrawImage with a whole-image opacity (fast path at 1).
    public static void DrawFaded(Graphics g, Bitmap b, RectangleF dest, float alpha)
    {
        if (alpha <= 0.003f) return;
        if (alpha >= 0.997f) { g.DrawImage(b, dest); return; }
        using (var ia = new ImageAttributes())
        {
            ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
            g.DrawImage(b, new[] { dest.Location, new PointF(dest.Right, dest.Top), new PointF(dest.Left, dest.Bottom) },
                        new RectangleF(0, 0, b.Width, b.Height), GraphicsUnit.Pixel, ia);
        }
    }
}

/// Scales a whole frame about an anchor (the open / close springs) with premultiplied bilinear sampling,
/// rows split over the cores. GDI+'s scaled DrawImage costs ~3 ms for a 460 px frame and ~1.4 ms per
/// small sprite; this is well under 1 ms. Buffers are kept between frames. UI thread only.
sealed class Scaler
{
    int[] src = new int[0], dst = new int[0], cx = new int[0], ry = new int[0];
    uint[] fx = new uint[0], fy = new uint[0];
    int w, h;

    /// Takes b's pixels (32 bpp premultiplied) as the source.
    public void Load(Bitmap b)
    {
        w = b.Width;
        h = b.Height;
        if (src.Length != w * h) { src = new int[w * h]; dst = new int[w * h]; }
        if (cx.Length != w) { cx = new int[w]; fx = new uint[w]; }
        if (ry.Length != h) { ry = new int[h]; fy = new uint[h]; }
        var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try { for (int y = 0; y < h; y++) Marshal.Copy(d.Scan0 + y * d.Stride, src, y * w, w); }
        finally { b.UnlockBits(d); }
    }

    /// Writes the source scaled by s about anchor a into target (same size; every pixel replaced).
    public void Draw(Bitmap target, float s, PointF a)
    {
        if (target.Width != w || target.Height != h || w == 0) return;
        float inv = 1f / Math.Max(0.05f, s);
        for (int x = 0; x < w; x++) { float u = a.X + (x + 0.5f - a.X) * inv - 0.5f; int i = (int)Math.Floor(u); cx[x] = i; fx[x] = (uint)((u - i) * 256); }
        for (int y = 0; y < h; y++) { float v = a.Y + (y + 0.5f - a.Y) * inv - 0.5f; int j = (int)Math.Floor(v); ry[y] = j; fy[y] = (uint)((v - j) * 256); }
        int bands = Math.Max(1, Math.Min(Environment.ProcessorCount, h / 32));
        if (bands == 1) Rows(0, h);
        else System.Threading.Tasks.Parallel.For(0, bands, delegate(int b) { Rows(h * b / bands, h * (b + 1) / bands); });
        var d = target.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { for (int y = 0; y < h; y++) Marshal.Copy(dst, y * w, d.Scan0 + y * d.Stride, w); }
        finally { target.UnlockBits(d); }
    }

    void Rows(int y0, int y1)
    {
        for (int y = y0; y < y1; y++)
        {
            int j = ry[y], o = y * w;
            bool r0 = j >= 0 && j < h, r1 = j + 1 >= 0 && j + 1 < h;
            if (!r0 && !r1) { Array.Clear(dst, o, w); continue; }
            int b0 = j * w, b1 = b0 + w;
            uint f = fy[y];
            for (int x = 0; x < w; x++)
            {
                int i = cx[x];
                bool c0 = i >= 0 && i < w, c1 = i + 1 >= 0 && i + 1 < w;
                uint p00 = r0 && c0 ? (uint)src[b0 + i] : 0u, p01 = r0 && c1 ? (uint)src[b0 + i + 1] : 0u;
                uint p10 = r1 && c0 ? (uint)src[b1 + i] : 0u, p11 = r1 && c1 ? (uint)src[b1 + i + 1] : 0u;
                if ((p00 | p01 | p10 | p11) == 0) { dst[o + x] = 0; continue; }
                dst[o + x] = (int)Lerp(Lerp(p00, p01, fx[x]), Lerp(p10, p11, fx[x]), f);
            }
        }
    }

    static uint Lerp(uint a, uint b, uint f)
    {
        uint g = 256 - f;
        uint rb = (((a & 0x00FF00FFu) * g + (b & 0x00FF00FFu) * f) >> 8) & 0x00FF00FFu;
        uint ag = (((a >> 8) & 0x00FF00FFu) * g + ((b >> 8) & 0x00FF00FFu) * f) & 0xFF00FF00u;
        return rb | ag;
    }
}

/// Find-my-pointer: a ring of clear Liquid Glass that springs in onto the pointer, settles, then lets go.
/// The glass is made by the engine once per pulse (RingGlass): a lens sheet the moving band is cut from
/// while it springs in, and the settled ring as one real Liquid piece (bent edges, the engine's rims).
/// Both follow the glass setting (Level tints it, Solid makes it solid). A soft dark halo keeps it
/// visible over any backdrop. Frames only composite those.
sealed partial class PointerRing : LayeredOverlay
{
    public const int Ms = 760;
    public const float Logical = 220;
    readonly Timer anim = new Timer();
    int start;
    float k = 1f;
    RingGlass glass;              // made at Flash, dropped when the pulse ends

    public PointerRing()
    {
        anim.Interval = 15;
        anim.Tick += delegate { Frame(); };
    }

    public void Flash()
    {
        var p = Cursor.Position;
        k = UiScale.For(p, Logical, Logical, 0.5f, 1f);
        int s = (int)(Logical * k);
        var win = new Rectangle(p.X - s / 2, p.Y - s / 2, s, s);
        DropGlass();
        if (!Visible)
        {
            SetGpuWindow(WantGpuWindow());
            anim.Interval = GpuWindow ? 50 : 15;     // GPU: the compositor's ticks animate; the timer is only a safety net
        }
        try
        {
            if (GpuWindow) GpuBackdrop(win);         // before SetBounds: a ring still on screen is patched out of it
            else if (!Glass.Solid)
                using (var src = GlassSource.FromScreen(Rectangle.Intersect(Screen.FromPoint(p).Bounds, win), 5f * k))
                    glass = RingGlass.Build(src, win, s, k);
            else glass = RingGlass.Build(null, win, s, k);
        }
        catch (Exception ex) { Log.Write("app", "pointer ring glass failed: " + ex.Message); glass = null; }
        SetBounds(win.X, win.Y, s, s);
        start = Environment.TickCount;
        KeepOnTop();
        ShowOverlay();
        anim.Start();
        Frame();
    }

    void Frame()
    {
        float t = Math.Min(1f, unchecked(Environment.TickCount - start) / (float)Ms);
        if (!Theme.AnimationsOnCached) t = Math.Max(t, 0.45f);          // no motion: just the settled ring, then gone
        if (t >= 1f) { anim.Stop(); Hide(); GpuHide(); DropGlass(); return; }
        var p = Cursor.Position;                                    // follow the pointer while it moves
        Location = new Point(p.X - Width / 2, p.Y - Height / 2);
        if (GpuWindow) { FrameGpu(t); return; }
        var cv = Canvas(Width, Height);
        using (var g = Graphics.FromImage(cv))
        {
            g.Clear(Color.Transparent);
            Draw(g, Width, t, k, glass);
        }
        PushAlpha = (byte)(255 * Alpha(t));
        PushCanvas();
    }

    void DropGlass()
    {
        if (glass != null) { glass.Dispose(); glass = null; }
    }

    /// Opacity over the pulse (t = 0..1 of Ms): quick in, holds, eases out.
    public static float Alpha(float t)
    {
        float sec = t * Ms / 1000f;
        float o = Theme.Clamp01((t - 0.62f) / 0.38f);
        return Math.Min(1f, sec / 0.07f) * (1 - o * o * (3 - 2 * o));
    }

    /// Ring radius (logical px) over the pulse: springs in from 86 to 30 with a little overshoot, then
    /// eases out a touch as it fades.
    public static float Radius(float t)
    {
        float sec = t * Ms / 1000f;
        float c = Lg.SpringStep(sec, 0.42f, 0.56f);
        float o = Theme.Clamp01((t - 0.62f) / 0.38f);
        return 86 + (30 - 86) * c + 7 * o * o;
    }

    /// Band width (logical px) at time t: thin while it flies in, full once it lands.
    public static float Band(float t) { return 5f + 5.5f * Math.Min(1f, Lg.SpringStep(t * Ms / 1000f, 0.42f, 0.56f)); }

    /// How much of the settled Liquid piece shows (0 = the band cut from the sheet .. 1 = the piece):
    /// it takes over as the ring lands.
    public static float Settle(float t)
    {
        float u = Theme.Clamp01((t * Ms / 1000f - 0.13f) / 0.09f);
        return u * u * (3 - 2 * u);
    }

    /// For --render and tests: the ring at time t (0..1) over nothing (solid glass), alpha included.
    public static Bitmap Render(int size, float t, float k)
    {
        using (var gl = RingGlass.Build(null, new Rectangle(0, 0, size, size), size, k)) return Render(size, t, k, gl);
    }

    /// Same with glass made once (RingGlass.Build), alpha included.
    public static Bitmap Render(int size, float t, float k, RingGlass gl)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var tmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(tmp))
            {
                g.Clear(Color.Transparent);
                Draw(g, size, t, k, gl);
            }
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                Lg.DrawFaded(g, tmp, new RectangleF(0, 0, size, size), Alpha(t));
            }
        }
        return bmp;
    }

    /// One frame (no alpha: the window's PushAlpha fades it).
    public static void Draw(Graphics g, int size, float t, float k, RingGlass gl)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float r = Radius(t) * k, bw = Band(t) * k, c = size / 2f;
        float ro = r + bw / 2, ri = Math.Max(1, r - bw / 2);

        // soft dark halo on both sides of the band: separates it from bright backdrops
        float[] halo = { 0.07f, 0.11f, 0.16f };
        for (int i = 0; i < 3; i++)
            using (var pen = new Pen(Color.FromArgb((int)(255 * halo[i]), 0, 0, 0), bw + (9 - 3 * i) * k))
                g.DrawEllipse(pen, c - r, c - r + 1.2f * k, 2 * r, 2 * r);
        if (gl == null) return;

        float w = Settle(t);
        if (w < 0.999f)
        {
            // flying in: the band cut from the lens sheet, lit by hand (sheen, rims, glint)
            var state = g.Save();
            using (var band = new GraphicsPath(FillMode.Alternate))
            {
                band.AddEllipse(c - ro, c - ro, 2 * ro, 2 * ro);
                band.AddEllipse(c - ri, c - ri, 2 * ri, 2 * ri);
                gl.SheetBrush.ResetTransform();
                gl.SheetBrush.TranslateTransform(c - gl.Sheet.Width / 2f, c - gl.Sheet.Height / 2f);
                g.FillPath(gl.SheetBrush, band);
                var bb = band.GetBounds();
                using (var sheen = new LinearGradientBrush(new RectangleF(bb.X, bb.Y - 1, bb.Width, bb.Height + 2), Color.FromArgb(46, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                    g.FillPath(sheen, band);
            }
            Rims(g, c, ro, ri, k, 1 - w);
            g.Restore(state);
        }
        if (w > 0.001f)
        {
            // landed: the settled ring, one Liquid piece, scaled with the spring's squeeze and release
            float sc = r / (RingGlass.SettledR * k);
            float pw = gl.Settled.Width * sc, ph = gl.Settled.Height * sc;
            var old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.Bilinear;
            Lg.DrawFaded(g, gl.Settled, new RectangleF(c - pw / 2, c - ph / 2, pw, ph), w);
            g.InterpolationMode = old;
            // the engine lights the rims; a glint on the top-left keeps the find-me sparkle
            using (var glint = new Pen(Color.FromArgb((int)(170 * w), 255, 255, 255), 1.6f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(glint, c - ro + 1.2f * k, c - ro + 1.2f * k, 2 * ro - 2.4f * k, 2 * ro - 2.4f * k, 202, 38);
        }
    }

    // specular rims by hand while the band flies in: the outer edge lit from the top-left, the inner
    // edge from the bottom-right (back-rim), and a glint
    static void Rims(Graphics g, float c, float ro, float ri, float k, float a)
    {
        var outer = new RectangleF(c - ro, c - ro, 2 * ro, 2 * ro);
        var inner = new RectangleF(c - ri, c - ri, 2 * ri, 2 * ri);
        using (var lb = new LinearGradientBrush(new RectangleF(outer.X - 1, outer.Y - 1, outer.Width + 2, outer.Height + 2), Color.White, Color.White, 45f))
        {
            lb.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb((int)(250 * a), 255, 255, 255), Color.FromArgb((int)(120 * a), 255, 255, 255), Color.FromArgb((int)(150 * a), 255, 255, 255) },
                Positions = new[] { 0f, 0.55f, 1f }
            };
            using (var pen = new Pen(lb, 1.3f * k)) g.DrawEllipse(pen, outer.X + 0.6f * k, outer.Y + 0.6f * k, outer.Width - 1.2f * k, outer.Height - 1.2f * k);
        }
        using (var lb = new LinearGradientBrush(new RectangleF(inner.X - 1, inner.Y - 1, inner.Width + 2, inner.Height + 2), Color.White, Color.White, 45f))
        {
            lb.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb((int)(90 * a), 255, 255, 255), Color.FromArgb((int)(70 * a), 255, 255, 255), Color.FromArgb((int)(225 * a), 255, 255, 255) },
                Positions = new[] { 0f, 0.5f, 1f }
            };
            using (var pen = new Pen(lb, 1.1f * k)) g.DrawEllipse(pen, inner.X - 0.5f * k, inner.Y - 0.5f * k, inner.Width + 1f * k, inner.Height + 1f * k);
        }
        using (var glint = new Pen(Color.FromArgb((int)(235 * a), 255, 255, 255), 2.0f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(glint, outer.X + 1.2f * k, outer.Y + 1.2f * k, outer.Width - 2.4f * k, outer.Height - 2.4f * k, 200, 42);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { anim.Dispose(); DropGlass(); }
        base.Dispose(disposing);
    }
}

/// The pointer ring's glass, made by the Liquid Glass engine once per pulse (~2-6 ms) and kept as
/// plain bitmaps, so a frame never calls the engine: the lens sheet (a disc of clear magnifying glass
/// as big as the ring ever gets) and the settled ring (an annulus with bent edges and rims).
/// Tint follows Glass.Level (TintScale), Glass.Solid makes both solid.
sealed class RingGlass : IDisposable
{
    public const float SettledR = 30, SettledBand = 10.5f, SheetR = 100;
    public Bitmap Sheet, Settled;
    public TextureBrush SheetBrush;

    // clear glass that magnifies like a lens; flat (solid mode, or no snapshot): an opaque mid grey
    // that reads on dark and light screens
    static readonly Color SolidGrey = Color.FromArgb(92, 92, 98);

    static LiquidOptions SheetGlass(bool flat)
    {
        return new LiquidOptions { Bezel = 1, Refract = 0, TintScale = flat ? 1f : 0.5f, Magnify = 1.18f, Rim = 0, Sheen = 0, Tint = flat ? SolidGrey : Color.FromArgb(26, 26, 30) };
    }

    static LiquidOptions SettledGlass(bool flat)
    {
        return new LiquidOptions { Bezel = 5, Refract = 7, TintScale = flat ? 1f : 0.5f, Magnify = 1.18f, Rim = 1.35f, Sheen = 1.2f, Tint = flat ? SolidGrey : Color.FromArgb(26, 26, 30) };
    }

    /// win = the ring's window (screen px), size = its side; src = the snapshot round it (null = solid).
    public static RingGlass Build(GlassSource src, Rectangle win, int size, float k)
    {
        var rg = new RingGlass();
        Bitmap back = src == null ? null : src.Under(win);
        float lum = src == null ? 0.4f : src.Lum(win);
        bool flat = back == null || Glass.Solid;            // the engine draws flat tint then
        float c = size / 2f;
        try
        {
            rg.Sheet = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(rg.Sheet))
            using (var disc = new GraphicsPath())
            {
                g.Clear(Color.Transparent);
                float R = Math.Min(SheetR * k, c);
                disc.AddEllipse(c - R, c - R, 2 * R, 2 * R);
                Glass.Liquid(g, disc, back, lum, k, SheetGlass(flat));
            }
            rg.SheetBrush = new TextureBrush(rg.Sheet, WrapMode.Clamp);

            // the settled ring in its own small bitmap, centred
            float ro = (SettledR + SettledBand / 2) * k, ri = (SettledR - SettledBand / 2) * k;
            int o = Math.Max(0, (size - (int)Math.Ceiling(2 * ro + 4)) / 2), n = size - 2 * o;   // centred on whole pixels
            rg.Settled = new Bitmap(n, n, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(rg.Settled))
            using (var band = new GraphicsPath(FillMode.Alternate))
            {
                g.Clear(Color.Transparent);
                g.TranslateTransform(-o, -o);                       // the piece is built in window px (the backdrop's)
                band.AddEllipse(c - ro, c - ro, 2 * ro, 2 * ro);
                band.AddEllipse(c - ri, c - ri, 2 * ri, 2 * ri);
                Glass.Liquid(g, band, back, lum, k, SettledGlass(flat));
            }
        }
        catch
        {
            rg.Dispose();
            throw;
        }
        finally
        {
            if (back != null) { LiquidEngine.Release(back); back.Dispose(); }   // the pieces live on in Sheet / Settled
        }
        return rg;
    }

    public void Dispose()
    {
        if (SheetBrush != null) { SheetBrush.Dispose(); SheetBrush = null; }
        if (Sheet != null) { Sheet.Dispose(); Sheet = null; }
        if (Settled != null) { Settled.Dispose(); Settled = null; }
    }
}

/// What the quick menu shows. Built on the pad thread, read on the UI thread.
sealed class QuickView
{
    public string[] Labels = new string[8];
    public int Sel = -1;
}

/// The quick menu's motion state (UI thread), read by the renderer.
sealed class QuickMotion
{
    public float Angle;                        // where the lens is on the ring, radians (unwrapped)
    public float Lens;                         // 0 = no lens .. 1 = full size (springs, may overshoot)
    public float Stretch;                      // 0..0.2: the lens stretches along the ring while it glides
    public float Hub = 1;                      // the centre's newest content fading in, 0..1
    public float Scale = 1;                    // whole menu (opens from a little smaller)
    public float Trail;                        // radians the lens's tail hangs behind it while it glides (signed; GPU glass)
    public readonly float[] Pop = new float[8];
}

/// Everything built once per open: the glass disc (snapshot + Glass.Liquid), one clear-glass lens
/// sprite per slot (made a slot at a time), and the slot / centre content sprites. Frames composite these.
sealed class QuickFx : IDisposable
{
    public Bitmap Backdrop;                    // window-sized blurred screen behind the menu (null = solid glass)
    public float Lum = 0.35f;                  // brightness behind the disc
    internal Bitmap Chrome, Hint;
    internal readonly Bitmap[] Lens = new Bitmap[8], Rest = new Bitmap[8], Hot = new Bitmap[8], Hub = new Bitmap[8];
    internal readonly Bitmap[] MagRest = new Bitmap[8], MagHot = new Bitmap[8];   // the slot content as seen through the lens
    internal readonly int[][] LensPx = new int[8][];                                 // lens sprites' pixels, for the cross-fade
    internal Bitmap LensMix;                                                         // two lens sprites blended (one buffer per open)
    internal int[] MixPx;
    internal int MixA = -1, MixB = -1, MixQ = -1;
    internal readonly string[] Labels = new string[8];
    internal int Size, Version = int.MinValue;
    internal float K;
    internal bool NoGlass;                     // the GPU draws the glass: no chrome, no lens sprites
    internal int TextVersion;                  // counts label changes (the GPU ink follows it)

    internal void DropGlass()
    {
        if (Chrome != null) { Chrome.Dispose(); Chrome = null; }
        for (int i = 0; i < 8; i++)
        {
            if (Lens[i] != null) { Lens[i].Dispose(); Lens[i] = null; }
            LensPx[i] = null;
        }
        if (LensMix != null) { LensMix.Dispose(); LensMix = null; }
        MixPx = null;
        MixA = MixB = MixQ = -1;
    }

    internal void DropSlot(int i)
    {
        if (Rest[i] != null) { Rest[i].Dispose(); Rest[i] = null; }
        if (Hot[i] != null) { Hot[i].Dispose(); Hot[i] = null; }
        if (Hub[i] != null) { Hub[i].Dispose(); Hub[i] = null; }
        if (MagRest[i] != null) { MagRest[i].Dispose(); MagRest[i] = null; }
        if (MagHot[i] != null) { MagHot[i].Dispose(); MagHot[i] = null; }
    }

    internal void DropText()
    {
        if (Hint != null) { Hint.Dispose(); Hint = null; }
        for (int i = 0; i < 8; i++) { DropSlot(i); Labels[i] = null; }
    }

    /// Closes the open: every sprite, then the snapshot, whose glass pieces leave the engine's cache with it.
    public void Dispose()
    {
        DropGlass();
        DropText();
        if (Backdrop != null)
        {
            LiquidEngine.Release(Backdrop);
            Backdrop.Dispose();
            Backdrop = null;
        }
    }
}

/// Hold View, point the right stick, let go: a Liquid Glass disc with 8 actions (symbol over label).
/// A clear glass lens glides round the ring to the pointed slot; the centre shows that action.
sealed partial class QuickMenuOverlay : LayeredOverlay
{
    // geometry, logical px (designed at 460 x 460, 100 % scaling)
    public const float Logical = 460, DiscR = 194, SlotR = 128, LensR = 48, HubR = 64;
    const float SlotW = 104, SlotH = 78, HubW = 132, HubH = 120;

    volatile QuickView target = new QuickView();
    readonly Timer anim = new Timer();
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    readonly QuickMotion motion = new QuickMotion();
    readonly Spring angle = Lg.Springy(0, 0.32f, 0.80f), lens = Lg.Springy(0, 0.34f, 0.62f), scale = Lg.Springy(1, 0.36f, 0.72f), hub = Lg.Springy(1, 0.22f, 1f);
    readonly Spring[] pop = new Spring[8];
    QuickFx fx;
    QuickView drawn;
    int lastSel = -1;
    float k = 1f;
    float fade = 1f, fadeWant = 1f;                 // whole-menu fade (UI thread)
    double lastStep;

    public QuickMenuOverlay()
    {
        anim.Interval = 15;
        anim.Tick += delegate { Step(); };
        for (int i = 0; i < 8; i++) pop[i] = Lg.Springy(0, 0.26f, 0.78f);
        VisibleChanged += delegate { if (Visible) anim.Start(); else anim.Stop(); };
    }

    public QuickView Target { set { target = value; Kick(); } }

    /// Round 8: where the right stick points, screen radians (y down; NaN = not known). Pad thread writes,
    /// the UI thread reads (a float write is atomic); the beads' highlight glides after it.
    public float Aim { get { return aim; } set { aim = value; } }
    volatile float aim = float.NaN;
    /// The GPU beads' window (logical px): bigger than the disc's, for the wider ring (round 8).
    public const float BeadLogical = 520;

    // ------------------------------------------------------------------ Settings' preview (round 8)
    /// Settings' live preview (H9 12-07): the real menu beside Settings' window (this rectangle) instead
    /// of mid-screen, its stick sweeping round the ring by itself. Empty = the normal menu.
    internal Rectangle Beside;
    internal bool Demo;
    QuickView[] demoViews;
    double demoAt;
    public const double DemoBeat = 0.9;          // seconds per slot

    /// Up, and not fading out.
    internal bool Showing { get { return Visible && fadeWant > 0f; } }

    /// The preview's room beside this rectangle (Settings): the beads' window less its clear margin.
    internal static Size PreviewSize(Rectangle beside)
    {
        var wa = Screen.FromRectangle(beside).WorkingArea;
        float k = UiScale.For(new Point(wa.Left + wa.Width / 2, wa.Top + wa.Height / 2), BeadLogical, BeadLogical, 0.92f, 1f);
        int s = (int)((QuickBeads.RingR + QuickBeads.BeadR * (1 + QuickBeads.Swell)) * 2 * k);
        return new Size(s, s);
    }

    /// The preview's labels (as the pad's menu shows them).
    internal void DemoLabels(string[] labels)
    {
        demoViews = new QuickView[8];
        for (int i = 0; i < 8; i++) demoViews[i] = new QuickView { Sel = i, Labels = labels };
    }

    /// The preview's stick: rests on a slot, then eases on to the next; the pick is the nearer one.
    void DemoPick(double now)
    {
        if (demoViews == null) return;
        int sel;
        aim = DemoAim(now - demoAt, out sel);
        var want = demoViews[sel];
        if (!ReferenceEquals(target, want)) target = want;
    }

    /// Pure (self-tested): the preview's stick t seconds in (screen radians) and the slot it picks.
    internal static float DemoAim(double t, out int sel)
    {
        t = Math.Max(0, t);
        int beat = (int)(t / DemoBeat);
        float f = (float)((t - beat * DemoBeat) / DemoBeat);
        float x = Theme.Clamp01((f - 0.45f) / 0.55f), e = x * x * (3 - 2 * x);
        sel = (beat + (e > 0.5f ? 1 : 0)) % 8;
        return SlotAngle(beat % 8) + e * (float)(Math.PI / 4);
    }

    /// Shows the newest Target (set by the pad thread before this is posted).
    public void ShowAt()
    {
        if (Demo && demoViews != null && (!Visible || fadeWant <= 0f))
        {
            demoAt = clock.Elapsed.TotalSeconds;
            aim = float.NaN;
            target = demoViews[0];
        }
        var v = target;
        var wa = Screen.FromPoint(Beside.Width > 0 ? new Point(Beside.Left + Beside.Width / 2, Beside.Top + Beside.Height / 2) : Cursor.Position).WorkingArea;
        bool animate = Theme.AnimationsOnCached;
        bool fresh = !Visible || fadeWant <= 0f;
        if (!Visible)
        {
            SetGpuWindow(WantGpuWindow());           // hidden: the only time the window can change how it is drawn
            anim.Interval = GpuWindow ? 50 : 15;     // GPU: the compositor's ticks animate; the timer is only a safety net
        }
        float L = GpuWindow ? BeadLogical : Logical;  // round 8: the beads' ring is wider than the disc
        k = UiScale.For(new Point(wa.Left + wa.Width / 2, wa.Top + wa.Height / 2), L, L, 0.92f, 1f);
        int s = (int)(L * k);
        var win = new Rectangle(wa.Left + (wa.Width - s) / 2, wa.Top + (wa.Height - s) / 2, s, s);
        if (Beside.Width > 0)
        {
            // Settings' preview: left of Settings when it fits, else right; level with its middle
            int x = Beside.Left - s >= wa.Left ? Beside.Left - s : Beside.Right;
            int y = Beside.Top + (Beside.Height - s) / 2;
            win.X = Math.Max(wa.Left, Math.Min(wa.Right - s, x));
            win.Y = Math.Max(wa.Top, Math.Min(wa.Bottom - s, y));
        }
        // glass: what's behind, taken now. CPU: layered windows, this one included, never show in a grab.
        // GPU: this window does, so GpuBackdrop patches it out
        if (fx != null) fx.Dispose();
        fx = new QuickFx();
        if (GpuWindow)
        {
            fx.NoGlass = true;                       // the GPU blurs and bends it itself: just the pixels behind the window
            GpuBackdrop(win);                        // before SetBounds: a menu still on screen is patched out of it
        }
        else if (!Glass.Solid)
        {
            using (var src = GlassSource.FromScreen(Rectangle.Intersect(Screen.FromRectangle(win).Bounds, win), 22f * k))
            {
                if (src != null)
                {
                    fx.Backdrop = src.Under(win);
                    float R = DiscR * k;
                    fx.Lum = src.Lum(new RectangleF(win.X + s / 2f - R, win.Y + s / 2f - R, 2 * R, 2 * R));
                }
            }
        }
        if (fresh)
        {
            if (!Visible) fade = animate ? 0f : 1f;   // a re-open mid fade-out carries on from there
            scale.Snap(animate ? 0.9f : 1f);
            for (int i = 0; i < 8; i++) pop[i].Snap(i == v.Sel ? 1 : 0);
            lens.Snap(v.Sel >= 0 ? 1 : 0);
            angle.Snap(SlotAngle(Math.Max(0, v.Sel)));
            hub.Snap(1);
            lastSel = v.Sel;
        }
        scale.Target = 1f;
        fadeWant = 1f;
        lastStep = clock.Elapsed.TotalSeconds;
        if (GpuWindow) beads.Open(lastStep, !Visible); // round 7: the beads grow out of a drop (a re-open mid close carries on)
        SetBounds(win.X, win.Y, s, s);
        KeepOnTop();
        animating = true;
        ShowOverlay();
        GpuWake = GpuWindow ? Handle : IntPtr.Zero;
        Redraw();
    }

    /// Gone at once (a slot is about to run, e.g. Screenshot: the menu must not be in the picture).
    public void HideNow()
    {
        beads.Close();
        fade = fadeWant = 0f;
        if (Visible) Hide();
        GpuHide();
        DropFx();
    }

    /// Fade out, then hide. Instant when Windows' animation effects are off. ShowAt() during the fade cancels it.
    public void HideAnimated()
    {
        if (!Visible) return;
        if (!Theme.AnimationsOnCached) { HideNow(); return; }
        fadeWant = 0f;
        scale.Target = 0.96f;
        beads.Close();
        lastStep = clock.Elapsed.TotalSeconds;
    }

    void DropFx()
    {
        if (fx != null) { fx.Dispose(); fx = null; }
        if (flat != null) { flat.Dispose(); flat = null; }
        quickGpu.Dispose();
    }

    void Step()
    {
        if (Demo && fadeWant > 0f) DemoPick(clock.Elapsed.TotalSeconds);
        var v = target;
        double now = clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Min(0.05, Math.Max(0, now - lastStep));
        lastStep = now;
        bool moving = false;
        if (fade != fadeWant)
        {
            fade = fadeWant > fade ? Math.Min(fadeWant, fade + dt * 1000f / 110f) : Math.Max(fadeWant, fade - dt * 1000f / 140f);
            moving = true;
        }
        if (fadeWant <= 0f && fade <= 0f) { Hide(); DropFx(); return; }      // also when closed before the first fade-in tick
        if (v.Sel != lastSel)
        {
            if (v.Sel >= 0)
            {
                float want = SlotAngle(v.Sel);
                if (lastSel < 0) { angle.Snap(want); lens.Snap(0); }
                else
                {
                    // the short way round
                    double d = want - angle.Value;
                    d -= 2 * Math.PI * Math.Round(d / (2 * Math.PI));
                    angle.Target = angle.Value + (float)d;
                }
                lens.Target = 1f;
                hub.Snap(0);
                hub.Target = 1f;
            }
            else lens.Target = 0f;
            lastSel = v.Sel;
        }
        for (int i = 0; i < 8; i++)
        {
            pop[i].Target = i == v.Sel ? 1f : 0f;
            moving |= Lg.Run(pop[i], dt);
        }
        moving |= Lg.Run(angle, dt) | Lg.Run(lens, dt) | Lg.Run(scale, dt) | Lg.Run(hub, dt);
        if (fx != null && fx.Version != int.MinValue && fx.Version != Glass.Version) moving = true;   // glass setting changed: rebuild
        if (GpuWindow)
        {
            // round 7: the beads are water - they breathe and jiggle the whole time the menu is up
            bool still = !Theme.AnimationsOnCached;
            beads.Step(GlassValues.Menu, v.Sel, aim, fadeWant > 0f, dt, now, still);
            moving |= !still;
        }
        animating = moving;
        if (moving || !ReferenceEquals(v, drawn)) Redraw();
        else if (GpuWindow) { if (Gpu != null) Gpu.TickDone(); }
        else WarmOne(v);                                                    // idle frames: build the next lens ahead of time
    }

    bool animating;                                 // the frame being drawn is not the last of its motion (GPU: ask for the next tick)

    protected override void OnGpuTick()
    {
        if (Visible) Step();
        else if (Gpu != null) Gpu.TickDone();
    }

    /// The GPU link failed: the same menu again, drawn by the CPU.
    protected override void OnGpuFailed()
    {
        bool up = (Visible || TestHidden) && fadeWant > 0f && target != null;
        HideNow();
        if (up) ShowAt();
    }

    /// Self-test: open (not fading out), with its pieces built.
    internal bool UpForTest { get { return fadeWant > 0f && fx != null; } }

    /// Builds one missing lens sprite (the pointed slot first), so later glides never wait.
    void WarmOne(QuickView v)
    {
        if (fx == null || fx.Chrome == null) return;
        int n = Width;
        for (int j = 0; j < 8; j++)
        {
            int i = v.Sel >= 0 ? (v.Sel + j) % 8 : j;
            if (string.IsNullOrEmpty(fx.Labels[i])) continue;
            if (fx.Lens[i] == null) { LensFor(fx, i, n, k); return; }
            if (fx.MagHot[i] == null || fx.MagRest[i] == null) { MagFor(fx, i, true, k); MagFor(fx, i, false, k); return; }
        }
    }

    void Redraw()
    {
        var v = target;
        drawn = v;
        motion.Angle = angle.Value;
        motion.Lens = lens.Value;
        motion.Stretch = Math.Min(0.2f, Math.Abs(angle.Velocity) * 0.022f);
        motion.Trail = Math.Max(-0.34f, Math.Min(0.34f, angle.Velocity * 0.035f));
        motion.Hub = hub.Value;
        motion.Scale = scale.Value;
        for (int i = 0; i < 8; i++) motion.Pop[i] = pop[i].Value;
        float f = fadeWant < fade ? fade : Theme.EaseOutCubic(fade);   // eases in, fades out linearly
        PushAlpha = (byte)Math.Max(0, Math.Min(255, (int)(255 * f)));
        if (fx == null) fx = new QuickFx { NoGlass = GpuWindow };
        if (GpuWindow) { FrameGpu(v, f); return; }
        var cv = Canvas(Width, Height);
        if (Math.Abs(motion.Scale - 1) > 0.0015f)
        {
            // opening / closing: draw at full size, then scale the whole frame (fast path, see Scaler)
            if (flat == null || flat.Width != Width || flat.Height != Height)
            {
                if (flat != null) flat.Dispose();
                flat = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            }
            float s = motion.Scale;
            motion.Scale = 1;
            using (var g = Graphics.FromImage(flat)) Draw(g, v, motion, Width, k, fx);
            scaler.Load(flat);
            scaler.Draw(cv, s, new PointF(Width / 2f, Height / 2f));
        }
        else
            using (var g = Graphics.FromImage(cv)) Draw(g, v, motion, Width, k, fx);
        PushCanvas();
    }

    Bitmap flat;                                    // full-size frame before the open / close scale
    readonly Scaler scaler = new Scaler();

    // ------------------------------------------------------------------ drawing (static: --render uses it too)

    /// Slot p's angle: 0 = up, then clockwise.
    public static float SlotAngle(int p) { return (float)(-Math.PI / 2 + p * Math.PI / 4); }

    /// Pure (self-tested): the slots either side of a lens angle and how far it is from the first to the
    /// second (0..1), for the lens sprites' cross-fade.
    public static void Between(float angle, out int a, out int b, out float f)
    {
        double u = (angle + Math.PI / 2) / (Math.PI / 4), fl = Math.Floor(u);
        f = (float)(u - fl);
        a = (int)(((long)fl % 8 + 8) % 8);
        b = (a + 1) % 8;
    }

    /// How much the lens enlarges what is under it (Apple's lens: ~1.15x).
    public const float LensMag = 1.15f;

    static void DrawLens(Graphics g, QuickMotion m, int size, float k, QuickFx fx, float c)
    {
        int i0, i1;
        float f;
        Between(m.Angle, out i0, out i1, out f);
        Bitmap l0 = f < 0.995f ? LensFor(fx, i0, size, k) : null, l1 = f > 0.005f ? LensFor(fx, i1, size, k) : null;
        if (l0 == null && l1 == null) return;
        float px = c + (float)Math.Cos(m.Angle) * SlotR * k, py = c + (float)Math.Sin(m.Angle) * SlotR * k;
        float s = 0.62f + 0.38f * m.Lens, deg = (float)(m.Angle * 180 / Math.PI);
        float sx = s * (1 - 0.45f * m.Stretch), sy = s * (1 + m.Stretch);
        float alpha = Math.Min(1f, m.Lens * 1.6f);
        var ls = g.Save();
        g.TranslateTransform(px, py);
        g.RotateTransform(deg);
        g.ScaleTransform(sx, sy);
        g.RotateTransform(-deg);
        // the two sprites cross-faded into one (a cheap pixel blend, then one transformed draw)
        Bitmap lens = l1 == null ? l0 : l0 == null ? l1 : Mix(fx, i0, i1, f, l0, l1);
        Lg.DrawFaded(g, lens, new RectangleF(-lens.Width / 2f, -lens.Height / 2f, lens.Width, lens.Height), alpha);
        g.Restore(ls);

        // what the lens shows: the slot content beneath, enlarged about each item's own centre, clipped
        // just inside the lens rim (the rim stays on top of it)
        float cr = (LensR - 2.5f) * k;
        using (var clip = new GraphicsPath())
        using (var mx = new Matrix())
        {
            clip.AddEllipse(-cr, -cr, 2 * cr, 2 * cr);
            mx.Translate(px, py);
            mx.Rotate(deg);
            mx.Scale(sx, sy);
            mx.Rotate(-deg);
            clip.Transform(mx);
            RectangleF cb = clip.GetBounds();
            var cs = g.Save();
            g.SetClip(clip, CombineMode.Intersect);
            for (int p = 0; p < 8; p++)
            {
                if (fx.Rest[p] == null) continue;
                float t = Math.Max(0, m.Pop[p]);
                bool hot = t >= 0.5f;
                float qx = c + (float)Math.Cos(SlotAngle(p)) * SlotR * k, qy = c + (float)Math.Sin(SlotAngle(p)) * SlotR * k;
                float hw = fx.Rest[p].Width * LensMag * 0.54f, hh = fx.Rest[p].Height * LensMag * 0.54f;
                if (qx + hw < cb.Left || qx - hw > cb.Right || qy + hh < cb.Top || qy - hh > cb.Bottom) continue;
                Bitmap b = MagFor(fx, p, hot, k);
                if (b == null) continue;
                float want = 1 + 0.07f * t, sc = hot ? want / 1.07f : want;
                // fade the label in with the lens itself
                var dest = new RectangleF(qx - b.Width * sc / 2, qy - b.Height * sc / 2, b.Width * sc, b.Height * sc);
                if (Math.Abs(sc - 1) < 0.002f && alpha >= 0.997f && Math.Abs(m.Scale - 1) <= 0.0015f)
                    g.DrawImageUnscaled(b, (int)Math.Round(dest.X), (int)Math.Round(dest.Y));
                else Lg.DrawFaded(g, b, dest, alpha);
            }
            g.Restore(cs);
        }
    }

    /// Lens sprites a and b blended by f (premultiplied, so a true cross-dissolve) into the open's one mix
    /// buffer; 64 steps between two slots, redone only when the step changes.
    static Bitmap Mix(QuickFx fx, int a, int b, float f, Bitmap la, Bitmap lb)
    {
        int q = Math.Max(0, Math.Min(64, (int)Math.Round(f * 64)));
        if (q == 0) return la;
        if (q == 64) return lb;
        if (fx.LensMix != null && fx.MixA == a && fx.MixB == b && fx.MixQ == q) return fx.LensMix;
        if (fx.LensPx[a] == null) fx.LensPx[a] = Glass.Pixels(la, PixelFormat.Format32bppPArgb);
        if (fx.LensPx[b] == null) fx.LensPx[b] = Glass.Pixels(lb, PixelFormat.Format32bppPArgb);
        int[] pa = fx.LensPx[a], pb = fx.LensPx[b];
        if (pa.Length != pb.Length || la.Width != lb.Width) return q < 32 ? la : lb;
        if (fx.LensMix == null || fx.LensMix.Width != la.Width || fx.LensMix.Height != la.Height)
        {
            if (fx.LensMix != null) fx.LensMix.Dispose();
            fx.LensMix = new Bitmap(la.Width, la.Height, PixelFormat.Format32bppPArgb);
            fx.MixPx = new int[pa.Length];
        }
        int w1 = q * 4, w0 = 256 - w1;
        int[] o = fx.MixPx;
        for (int i = 0; i < o.Length; i++)
        {
            int x = pa[i], y = pb[i];
            if (x == y) { o[i] = x; continue; }
            int A = ((int)((uint)x >> 24) * w0 + (int)((uint)y >> 24) * w1) >> 8;
            int R = (((x >> 16) & 255) * w0 + ((y >> 16) & 255) * w1) >> 8;
            int G = (((x >> 8) & 255) * w0 + ((y >> 8) & 255) * w1) >> 8;
            int B = ((x & 255) * w0 + (y & 255) * w1) >> 8;
            o[i] = (A << 24) | (R << 16) | (G << 8) | B;
        }
        Glass.Store(fx.LensMix, o, PixelFormat.Format32bppPArgb);
        fx.MixA = a;
        fx.MixB = b;
        fx.MixQ = q;
        return fx.LensMix;
    }

    /// The slot's content as the lens shows it (LensMag x, drawn at that size so it stays crisp), made
    /// once per open on first use.
    static Bitmap MagFor(QuickFx fx, int i, bool hot, float k)
    {
        Bitmap[] set = hot ? fx.MagHot : fx.MagRest;
        if (set[i] != null) return set[i];
        string label = fx.Labels[i];
        if (string.IsNullOrEmpty(label)) return null;
        set[i] = SlotSprite(label, k, LensMag * (hot ? 1.07f : 1f), hot);
        return set[i];
    }

    /// For --render: the menu with that pick (pop = each slot's pop-out 0..1), solid glass.
    public static Bitmap Render(QuickView v, float[] pop, int size, float k)
    {
        using (var fx = new QuickFx()) return Render(v, pop, size, k, fx);
    }

    /// Same over a backdrop (fx.Backdrop = the window-sized blurred screen behind it).
    public static Bitmap Render(QuickView v, float[] pop, int size, float k, QuickFx fx)
    {
        var m = new QuickMotion();
        for (int i = 0; i < 8; i++) m.Pop[i] = pop != null && i < pop.Length ? pop[i] : (i == v.Sel ? 1 : 0);
        if (v.Sel >= 0) { m.Angle = SlotAngle(v.Sel); m.Lens = Math.Max(m.Pop[v.Sel], 0.001f); }
        return Render(v, m, size, k, fx);
    }

    /// Any motion state (renders of the glide / open, frame-cost tests).
    public static Bitmap Render(QuickView v, QuickMotion m, int size, float k, QuickFx fx)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp)) Draw(g, v, m, size, k, fx);
        return bmp;
    }

    /// One frame. Builds whatever fx lacks (the glass on first use: ~10 ms; frames after that ~1-2 ms).
    public static void Draw(Graphics g, QuickView v, QuickMotion m, int size, float k, QuickFx fx)
    {
        Ensure(fx, v, size, k);
        g.Clear(Color.Transparent);
        g.CompositingMode = CompositingMode.SourceOver;
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        float c = size / 2f;
        var st = g.Save();
        bool scaled = Math.Abs(m.Scale - 1) > 0.0015f;
        if (scaled)
        {
            g.TranslateTransform(c, c);
            g.ScaleTransform(m.Scale, m.Scale);
            g.TranslateTransform(-c, -c);
            g.DrawImage(fx.Chrome, 0, 0, size, size);
        }
        else g.DrawImageUnscaled(fx.Chrome, 0, 0);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;      // GDI+'s fast path for small scaled sprites

        // slot content: symbol over label; the pointed one grows a touch and goes pure white
        for (int p = 0; p < 8; p++)
        {
            if (fx.Rest[p] == null) continue;
            float t = Math.Max(0, m.Pop[p]);
            Bitmap b = t >= 0.5f ? fx.Hot[p] : fx.Rest[p];
            float want = 1 + 0.07f * t, s = b == fx.Hot[p] ? want / 1.07f : want;
            float px = c + (float)Math.Cos(SlotAngle(p)) * SlotR * k, py = c + (float)Math.Sin(SlotAngle(p)) * SlotR * k;
            float w = b.Width * s, h = b.Height * s;
            if (Math.Abs(s - 1) < 0.002f && !scaled) g.DrawImageUnscaled(b, (int)Math.Round(px - b.Width / 2f), (int)Math.Round(py - b.Height / 2f));
            else g.DrawImage(b, new RectangleF(px - w / 2, py - h / 2, w, h));
        }

        // the lens: clear glass gliding round the ring over the content (stretched a little along the
        // ring while it moves); the two slots' lens sprites either side cross-fade by where it is, and
        // the content under it shows through magnified
        if (v.Sel >= 0 && m.Lens > 0.01f) DrawLens(g, m, size, k, fx, c);

        // centre: the pointed action (or how to use it)
        Bitmap hb = v.Sel >= 0 && v.Sel < 8 && !string.IsNullOrEmpty(fx.Labels[v.Sel]) ? HubFor(fx, v.Sel, k) : fx.Hint;
        if (hb != null)
        {
            float a = v.Sel >= 0 ? Theme.Clamp01(m.Hub) : 1f, hs = 0.94f + 0.06f * a;
            float w = hb.Width * hs, h = hb.Height * hs;
            Lg.DrawFaded(g, hb, new RectangleF(c - w / 2, c - h / 2, w, h), a);
        }
        g.Restore(st);
    }

    static readonly LiquidOptions DiscGlass = new LiquidOptions { Bezel = 20, Refract = 16, TintScale = 1.1f };   // a touch darker: white labels on it

    static LiquidOptions LensGlass()
    {
        // clear, slightly brighter glass that magnifies the disc under it; solid mode: a lighter grey disc
        return new LiquidOptions
        {
            Bezel = 16, Refract = 12, TintScale = Glass.Solid ? 1f : 0.30f, Magnify = 1.12f, Rim = 1.5f, Sheen = 1.4f,
            Tint = Glass.Solid ? Color.FromArgb(70, 70, 75) : Color.White
        };
    }

    /// (Re)builds what is missing or stale: chrome on a size / scale / glass change, text sprites on a label change.
    static void Ensure(QuickFx fx, QuickView v, int size, float k)
    {
        if (fx.Size != size || Math.Abs(fx.K - k) > 0.001f) { fx.DropGlass(); fx.DropText(); fx.Size = size; fx.K = k; }
        if (fx.Version != Glass.Version) { fx.DropGlass(); fx.Version = Glass.Version; }
        if (fx.Chrome == null && !fx.NoGlass) fx.Chrome = BuildChrome(fx, size, k);
        for (int i = 0; i < 8; i++)
        {
            string label = v.Labels != null && i < v.Labels.Length ? v.Labels[i] ?? "" : "";
            if (fx.Labels[i] == label && (label.Length == 0 || fx.Rest[i] != null)) continue;
            fx.DropSlot(i);
            fx.Labels[i] = label;
            fx.TextVersion++;
            if (label.Length == 0) continue;
            fx.Rest[i] = SlotSprite(label, k, 1f, false);
            fx.Hot[i] = SlotSprite(label, k, 1.07f, true);
        }
        if (fx.Hint == null) fx.Hint = HintSprite(k);
    }

    static Bitmap BuildChrome(QuickFx fx, int size, float k)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float c = size / 2f, R = DiscR * k, h = HubR * k;
            using (var disc = new GraphicsPath())
            {
                disc.AddEllipse(c - R, c - R, 2 * R, 2 * R);
                using (var sh = Glass.Shadow(disc, 15 * k)) sh.Draw(g, 0, 10 * k, 0.40f);
                using (var sh = Glass.Shadow(disc, 3 * k)) sh.Draw(g, 0, 1.5f * k, 0.18f);
                Glass.Liquid(g, disc, fx.Backdrop, fx.Lum, k, DiscGlass);
            }
            // the centre well: a faint recess with a hairline, so the ring of actions reads around it
            using (var well = new SolidBrush(Color.FromArgb(24, 0, 0, 0))) g.FillEllipse(well, c - h, c - h, 2 * h, 2 * h);
            using (var lb = new LinearGradientBrush(new RectangleF(c - h - 1, c - h - 1, 2 * h + 2, 2 * h + 2), Color.White, Color.White, 45f))
            {
                lb.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(10, 255, 255, 255), Color.FromArgb(14, 255, 255, 255), Color.FromArgb(44, 255, 255, 255) },
                    Positions = new[] { 0f, 0.5f, 1f }
                };
                using (var pen = new Pen(lb, 1f * k)) g.DrawEllipse(pen, c - h, c - h, 2 * h, 2 * h);
            }
        }
        return bmp;
    }

    /// The lens for slot i, built on first use: clear glass over the disc it sits on (so it bends the disc's
    /// own glass), with a soft lift shadow.
    static Bitmap LensFor(QuickFx fx, int i, int size, float k)
    {
        if (fx.Lens[i] != null) return fx.Lens[i];
        if (fx.Chrome == null) return null;
        float c = size / 2f, lr = LensR * k;
        int pad = (int)Math.Ceiling(10 * k), w = (int)Math.Ceiling(2 * lr) + 2 * pad;
        int ox = (int)Math.Round(c + Math.Cos(SlotAngle(i)) * SlotR * k - w / 2f), oy = (int)Math.Round(c + Math.Sin(SlotAngle(i)) * SlotR * k - w / 2f);
        var sprite = new Bitmap(w, w, PixelFormat.Format32bppPArgb);
        using (var back = new Bitmap(w, w, PixelFormat.Format32bppPArgb))
        {
            using (var gb = Graphics.FromImage(back))
            {
                gb.Clear(Color.Transparent);
                gb.DrawImage(fx.Chrome, new Rectangle(0, 0, w, w), ox, oy, w, w, GraphicsUnit.Pixel);
            }
            using (var g = Graphics.FromImage(sprite))
            using (var path = new GraphicsPath())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                path.AddEllipse(w / 2f - lr, w / 2f - lr, 2 * lr, 2 * lr);
                using (var sh = Glass.Shadow(path, 5 * k)) sh.Draw(g, 0, 3 * k, 0.34f);
                Glass.Liquid(g, path, back, fx.Lum, k, LensGlass());
            }
            LiquidEngine.Release(back);           // the sprite keeps the pixels; the engine's piece goes
        }
        fx.Lens[i] = sprite;
        return sprite;
    }

    /// Label split onto at most two lines that fit width (at the space nearest the middle).
    static string[] Lines(string label, Font f, float width)
    {
        if (Lg.TextWidth(label, f) <= width || label.IndexOf(' ') < 0) return new[] { label };
        int best = -1;
        for (int i = 0; i < label.Length; i++)
            if (label[i] == ' ' && (best < 0 || Math.Abs(i - label.Length / 2) < Math.Abs(best - label.Length / 2))) best = i;
        return new[] { label.Substring(0, best), label.Substring(best + 1) };
    }

    static Bitmap SlotSprite(string label, float k, float s, bool hot)
    {
        int w = (int)Math.Ceiling(SlotW * k * s), h = (int)Math.Ceiling(SlotH * k * s);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            var f = Fonts.Art(12f * k * s, hot ? 600 : 500, false);
            string[] lines = Lines(label, f, 86 * k * s);
            float gh = 22 * k * s, lh = f.GetHeight(), gap = 5 * k * s;
            float block = gh + gap + lines.Length * lh;
            float top = (h - block) / 2f;
            Color col = hot ? Color.White : Color.FromArgb(236, 236, 236, 242);
            Lg.Glyph(g, Lg.GlyphFor(label), gh, new PointF(w / 2f, top + gh / 2f), col);
            using (var b = new SolidBrush(col))
                for (int i = 0; i < lines.Length; i++)
                    g.DrawString(lines[i], f, b, new RectangleF(0, top + gh + gap + i * lh, w, lh + 2), Lg.Centre);
        }
        return bmp;
    }

    static Bitmap HubFor(QuickFx fx, int i, float k)
    {
        if (fx.Hub[i] != null) return fx.Hub[i];
        string label = fx.Labels[i] ?? "";
        int w = (int)Math.Ceiling(HubW * k), h = (int)Math.Ceiling(HubH * k);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            var f = Fonts.Art(14f * k, 600, false);
            var hf = Fonts.Art(11f * k, 500, false);
            string[] lines = Lines(label, f, 100 * k);
            bool hint = lines.Length == 1;
            float gh = 26 * k, lh = f.GetHeight(), gap = 7 * k, hh = hint ? 3 * k + hf.GetHeight() : 0;
            float block = gh + gap + lines.Length * lh + hh, top = (h - block) / 2f;
            Lg.Glyph(g, Lg.GlyphFor(label), gh, new PointF(w / 2f, top + gh / 2f), Color.White);
            for (int j = 0; j < lines.Length; j++)
                g.DrawString(lines[j], f, Brushes.White, new RectangleF(0, top + gh + gap + j * lh, w, lh + 2), Lg.Centre);
            if (hint)
                using (var b = new SolidBrush(Theme.Mac.Label2))
                    g.DrawString("Release to run", hf, b, new RectangleF(0, top + gh + gap + lh + 3 * k, w, hf.GetHeight() + 2), Lg.Centre);
        }
        fx.Hub[i] = bmp;
        return bmp;
    }

    static Bitmap HintSprite(float k)
    {
        int w = (int)Math.Ceiling(HubW * k), h = (int)Math.Ceiling(HubH * k);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            var f = Fonts.Art(12f * k, 500, false);
            float gh = 20 * k, lh = f.GetHeight(), gap = 7 * k, block = gh + gap + 2 * lh, top = (h - block) / 2f;
            Lg.Glyph(g, Theme.IcoGamepad, gh, new PointF(w / 2f, top + gh / 2f), Theme.Mac.Label2);
            using (var b = new SolidBrush(Theme.Mac.Label2))
            {
                g.DrawString("Point the", f, b, new RectangleF(0, top + gh + gap, w, lh + 2), Lg.Centre);
                g.DrawString("right stick", f, b, new RectangleF(0, top + gh + gap + lh, w, lh + 2), Lg.Centre);
            }
        }
        return bmp;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { anim.Dispose(); DropFx(); }
        base.Dispose(disposing);
    }
}

/// Lossless Scaling is scaling right now = its "LosslessScaling" overlay window is visible
/// (found in the Phase 0 step-0 test). Cheap: only that process's top-level windows.
static class LsWatch
{
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool EnumWindows(Native.EnumWindowsProc cb, IntPtr l);

    public static bool IsOn()
    {
        var ps = System.Diagnostics.Process.GetProcessesByName("LosslessScaling");
        if (ps.Length == 0) return false;
        var pids = new System.Collections.Generic.HashSet<uint>();
        foreach (var p in ps) { pids.Add((uint)p.Id); p.Dispose(); }
        bool on = false;
        var sb = new System.Text.StringBuilder(64);
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
            sb.Length = 0;
            Native.GetClassName(h, sb, sb.Capacity);
            if (sb.ToString() == "LosslessScaling") { on = true; return false; }
            return true;
        }, IntPtr.Zero);
        return on;
    }
}
