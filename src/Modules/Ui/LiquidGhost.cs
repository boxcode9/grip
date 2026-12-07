// Grip - liquid motion (12-05, H9 on the first GPU build: "you were focused too much on the glass
// side. Now I want you to focus on the liquid side of things"). Menus, submenus and the Settings
// window do not fade on and off any more: they pour.
// - Opening: a drop of glass (real refraction of what is behind it, grabbed before the thing shows)
//   grows from where the thing comes from - the pointer for a root menu, the edge of the parent row
//   for a submenu, a slightly smaller pane for a window - into the thing's place. Its two axes run on
//   two springs (one leads, one trails, both overshoot a little), so the far edges swing out and
//   settle the way a liquid does. The thing's own picture rides on the glass, stretched over it and
//   cut to its shape, and comes in as the drop spreads. When it lands the real thing is switched on
//   underneath and the ghost fades off it.
// - Closing: the other way round, quicker and without the swing: the picture goes, the pane draws
//   back into the drop and is gone.
// The ghost is a click-through GPU window (LayeredOverlay); the motion is a frame program run by the
// render thread (GpuOverlay.Play), one frame per composed frame at the display's own rate, so it
// stays even while the UI thread builds a window. The real thing takes input from the first frame.
// Without the GPU (or with transparency or animations off) everything falls back to the fades in
// MenuMotion.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

/// The maths of a pour. Pure, self-tested.
static class Liquid
{
    // opening: the leading axis and the trailing one (response s, damping ratio)
    internal const float LeadResponse = 0.24f, LeadDamping = 0.74f, TrailResponse = 0.30f, TrailDamping = 0.80f;
    // closing: no swing
    internal const float DrainLead = 0.20f, DrainTrail = 0.25f, DrainSec = 0.25f;
    /// The ghost's fade off the real thing, the swing (px) a pour may still have when it lands, and
    /// the longest a pour takes.
    internal const float FadeSec = 0.09f, LandPx = 1.25f, MaxPourSec = 0.46f, MinPourSec = 0.14f;

    /// Set after repeated trouble: everything falls back to the plain fades.
    internal static bool Broken;
    static int troubles;

    internal static bool On { get { return !Broken && Theme.AnimationsOnCached && !Glass.Solid && GpuHost.Ready; } }

    internal static void Trouble(string what)
    {
        troubles++;
        Log.Write("app", "liquid motion: " + what + (troubles >= 3 ? " (off for this run)" : ""));
        if (troubles >= 3) Broken = true;
    }

    internal static float Smooth(float x)
    {
        x = x < 0 ? 0 : x > 1 ? 1 : x;
        return x * x * (3 - 2 * x);
    }

    /// Seconds until a spring that moves span px swings less than px about its rest.
    internal static float Settle(float span, float response, float damping, float px)
    {
        span = Math.Abs(span);
        if (span <= px) return 0;
        double w0 = 2 * Math.PI / response, z = Math.Max(0.05, Math.Min(0.999, damping));
        return (float)(Math.Log(span / (px * Math.Sqrt(1 - z * z))) / (z * w0));
    }

    /// How long the pour from `from` to `to` takes: until both axes have settled.
    internal static float PourSec(RectangleF from, RectangleF to, bool leadX)
    {
        float sx = Math.Max(Math.Abs(to.Left - from.Left), Math.Abs(to.Right - from.Right));
        float sy = Math.Max(Math.Abs(to.Top - from.Top), Math.Abs(to.Bottom - from.Bottom));
        float a = Settle(sx, leadX ? LeadResponse : TrailResponse, leadX ? LeadDamping : TrailDamping, LandPx);
        float b = Settle(sy, leadX ? TrailResponse : LeadResponse, leadX ? TrailDamping : LeadDamping, LandPx);
        return Math.Min(MaxPourSec, Math.Max(MinPourSec, Math.Max(a, b)));
    }

    /// a -> b, tx of the way across and ty of the way down (either may pass 1: the swing). Never
    /// thinner than 1 px.
    internal static RectangleF Mix(RectangleF a, RectangleF b, float tx, float ty)
    {
        float l = a.Left + (b.Left - a.Left) * tx, r = a.Right + (b.Right - a.Right) * tx;
        float t = a.Top + (b.Top - a.Top) * ty, bt = a.Bottom + (b.Bottom - a.Bottom) * ty;
        return RectangleF.FromLTRB(l, t, Math.Max(l + 1, r), Math.Max(t + 1, bt));
    }

    /// A round drop `size` across, as near `from` as fits inside `at`.
    internal static RectangleF DropAt(Rectangle at, Point from, float size)
    {
        size = Math.Max(2, Math.Min(size, Math.Min(at.Width, at.Height)));
        float h = size / 2;
        float cx = Math.Max(at.Left + h, Math.Min(at.Right - h, from.X));
        float cy = Math.Max(at.Top + h, Math.Min(at.Bottom - h, from.Y));
        return new RectangleF(cx - h, cy - h, size, size);
    }

    /// A submenu's drop: a slit `width` wide and as tall as its parent's row, on the edge of `at` that
    /// faces the row.
    internal static RectangleF SlitAt(Rectangle at, Rectangle row, float width)
    {
        width = Math.Max(2, Math.Min(width, at.Width));
        float h = Math.Max(2, Math.Min(row.Height, at.Height));
        float y = Math.Max(at.Top, Math.Min(at.Bottom - h, row.Top));
        bool right = at.Left + at.Width / 2f >= row.Left + row.Width / 2f;       // the submenu sits to the row's right
        return new RectangleF(right ? at.Left : at.Right - width, y, width, h);
    }

    /// A window's drop: the same pane a little smaller about its centre, a touch lower.
    internal static RectangleF PaneOf(Rectangle at, float shrink, float rise)
    {
        float w = at.Width * shrink, h = at.Height * shrink;
        return new RectangleF(at.Left + (at.Width - w) / 2f, at.Top + (at.Height - h) / 2f + rise, w, h);
    }

    /// Room the ghost window keeps around the thing: its shadow, and the swing of its far edges.
    internal static int Pad(Rectangle at, float k)
    {
        return (int)Math.Ceiling(64 * k + 0.05f * Math.Max(at.Width, at.Height));
    }
}

/// One pour: what the render thread turns into a frame for a time. Filled by the UI thread before it
/// is played, then left alone (a reversal plays another Pour).
sealed class Pour
{
    public const int Open = 0, Fade = 1, Drain = 2;
    public int Mode;
    /// Window px. Open: the drop -> the thing at rest. Drain: where it is -> the drop. Fade: To only.
    public RectangleF From, To;
    public float FromRadius, ToRadius, K = 1, Sec = 0.3f;
    public bool LeadX, Solid, Picture;
    /// Drain: the picture's opacity it starts from (a pour turned round half way).
    public float InkFrom = 1;
    // where it is (the render thread writes, the UI thread reads for a reversal: a frame late is fine)
    public float NowL, NowT, NowR, NowB, NowRadius, NowInk;
    public readonly Func<GpuFrame, double, bool> Step;

    public Pour() { Step = Run; }

    bool Run(GpuFrame f, double seconds) { return Fill(f, (float)seconds); }

    public RectangleF Now { get { return RectangleF.FromLTRB(NowL, NowT, Math.Max(NowL + 1, NowR), Math.Max(NowT + 1, NowB)); } }

    public void Rest(RectangleF r, float radius, float ink)
    {
        NowL = r.Left; NowT = r.Top; NowR = r.Right; NowB = r.Bottom; NowRadius = radius; NowInk = ink;
    }

    /// The frame t seconds in. False = this was the last one. Arithmetic only (render thread).
    internal bool Fill(GpuFrame f, float t)
    {
        bool more = t < Sec;
        RectangleF r;
        float rad, ink, glass = 1, shadow = 1, opacity = 1, mat = 1;
        if (Mode == Open)
        {
            float lead = more ? Lg.SpringStep(t, Liquid.LeadResponse, Liquid.LeadDamping) : 1;
            float trail = more ? Lg.SpringStep(t, Liquid.TrailResponse, Liquid.TrailDamping) : 1;
            r = Liquid.Mix(From, To, LeadX ? lead : trail, LeadX ? trail : lead);
            float g = Math.Min(lead, trail);
            rad = FromRadius + (ToRadius - FromRadius) * Liquid.Smooth(g);
            ink = more ? Liquid.Smooth((g - 0.20f) / 0.55f) : 1;
            shadow = Liquid.Smooth(g / 0.5f);
            mat = Liquid.Smooth(t / 0.07f);
        }
        else if (Mode == Fade)
        {
            r = To;
            rad = ToRadius;
            ink = 1;
            shadow = 0;                              // the real thing's own shadow is up now
            opacity = more ? 1 - Liquid.Smooth(t / Math.Max(0.001f, Sec)) : 0;
        }
        else
        {
            float lead = more ? Lg.SpringStep(t, Liquid.DrainLead, 0.999f) : 1;
            float trail = more ? Lg.SpringStep(t, Liquid.DrainTrail, 0.999f) : 1;
            r = Liquid.Mix(From, To, LeadX ? lead : trail, LeadX ? trail : lead);
            float g = Math.Min(lead, trail);
            rad = FromRadius + (ToRadius - FromRadius) * Liquid.Smooth(g);
            ink = InkFrom * (1 - Liquid.Smooth(g / 0.60f));
            glass = 1 - Liquid.Smooth((g - 0.40f) / 0.60f);
            shadow = 1 - Liquid.Smooth(g / 0.6f);
            opacity = more ? 1 : 0;
        }
        rad = Math.Max(1, Math.Min(rad, Math.Min(r.Width, r.Height) / 2));
        f.Clear();
        f.K = K; f.Scale = 1; f.Rise = 0; f.AnchorX = 0; f.AnchorY = 0;
        f.LightAngle = GpuFrame.RestLight; f.LightIntensity = 1; f.BloomAmount = 0; f.BrightTint = 1;
        f.Solid = Solid; f.Animating = false;
        f.Opacity = opacity; f.Materialise = mat; f.Shadow = shadow; f.GlassOpacity = glass;
        f.InkBase = Picture; f.InkLens = false; f.InkHalo = 0; f.InkOpacity = ink; f.InkClip = 1;
        f.InkX = r.X; f.InkY = r.Y; f.InkW = r.Width; f.InkH = r.Height;
        f.Base(GpuShape.Squircled(r, rad).Glass(14 * K, 10 * K));
        NowL = r.Left; NowT = r.Top; NowR = r.Right; NowB = r.Bottom; NowRadius = rad; NowInk = ink;
        return more;
    }
}

/// The window a pour plays in. A few are kept and reused; each stands for one thing (a menu window,
/// the Settings window) from the start of its pour until it has faded off or drained away.
sealed class LiquidGhost : LayeredOverlay
{
    const int MaxGhosts = 6;                 // (a three-deep tray tree pouring while two menus it left still drain)
    static readonly List<LiquidGhost> pool = new List<LiquidGhost>();

    /// What a thing's opening left for its closing: where it came from, and what was behind it.
    sealed class Mark { public RectangleF Drop; public float DropRadius; public Rectangle At, BackAt; public int[] Back; public bool LeadX; }
    static readonly ConditionalWeakTable<object, Mark> marks = new ConditionalWeakTable<object, Mark>();

    /// Diagnostics (self-test, log): pours begun, landed, drained, turned round, and cut off by the guard.
    internal static int Poured, Landed, Drained, Reversed, Late;
    /// Self-test: ghosts made by the tests stay off the screen.
    internal static bool TestKeepHidden;

    Pour cur;
    long watchPresented;
    object owner;
    IntPtr over;                             // menus: the window this ghost stands for (see Follow); else zero
    int phase;                               // 0 idle, 1 pouring in, 2 fading off the real thing, 3 draining
    Action landed;
    readonly System.Windows.Forms.Timer guard = new System.Windows.Forms.Timer();

    LiquidGhost()
    {
        guard.Tick += delegate { Overdue(); };
    }

    internal int PhaseForTest { get { return phase; } }
    internal Pour PourForTest { get { return cur; } }
    internal static int LiveForTest { get { int n = 0; foreach (var g in pool) if (g.phase != 0) n++; return n; } }
    /// Diagnostics (--menutest): the pooled ghosts, which one this is, and what it stands for.
    internal static int SlotsForTest { get { return pool.Count; } }
    internal static LiquidGhost SlotForTest(int i) { return i >= 0 && i < pool.Count ? pool[i] : null; }
    internal int SlotForTest() { return pool.IndexOf(this); }
    internal object OwnerForTest { get { return owner; } }

    static LiquidGhost Free()
    {
        foreach (var g in pool) if (g.phase == 0 && !g.IsDisposed) return g;
        if (pool.Count >= MaxGhosts) return null;
        var n = new LiquidGhost();
        n.TestHidden = TestKeepHidden;
        pool.Add(n);
        return n;
    }

    internal static LiquidGhost Of(object owner)
    {
        if (owner == null) return null;
        foreach (var g in pool) if (g.phase != 0 && ReferenceEquals(g.owner, owner)) return g;
        return null;
    }

    // ------------------------------------------------------------------ a menu's ghost in the stack of windows
    // A ghost is put at the top of the topmost band when it comes up (Up). For a menu that is not
    // enough: Windows.Forms raises a menu window right after it has shown, and when the tree's menu
    // windows share an owner - a tray menu's do: the window that was active when it opened - Windows
    // raises every one of them with it. The ghost, owned by none of them, is left under the lot. Seen
    // 12-05: a third-level menu that flips left opens over the root menu; its pour played behind the
    // root and the menu "popped up suddenly, no motion". So a menu's ghost follows its menu window:
    // directly above it - above it and everything under it (the menus it hangs off), under what is
    // above it (a deeper menu that opened later, and that one's ghost) - put back there whenever a
    // menu window of the tree has been raised (MenuMotion.Raised) and when it lands.

    /// `owner`'s playing ghost stands for the (topmost) window hwnd from now on: Restack keeps it
    /// directly above that window. Until the first Restack it stays where Up put it (on top).
    public static void Follow(object owner, IntPtr hwnd)
    {
        var g = Of(owner);
        if (g != null && !TestNoFollow) g.over = hwnd;
    }

    /// Harness (--menutest): ghosts follow nothing, as before 12-05 (on top when they come up and when
    /// they land, nothing in between), to show what that does to a menu tree with one owner.
    internal static bool TestNoFollow;

    /// Something raised windows (a menu window has just opened): every playing ghost that follows a
    /// window goes back to its place in the stack.
    public static void Restack()
    {
        foreach (var g in pool) if (g.phase != 0 && g.over != IntPtr.Zero) g.Settle();
    }

    /// Pure (self-tested): where a ghost (window `self`) that follows a window goes. above: the window
    /// directly above the one it follows (zero: none, that one is the top). followed: that window is
    /// there and topmost. (A draining menu's ghost follows the menu it hung off: MenuMotion.Leave.)
    /// Zero = it is where it belongs; HWND_TOPMOST (-1) = to the top of the topmost band; else the
    /// window to go directly under (which puts it directly above the one it follows).
    internal static IntPtr PlaceFor(IntPtr self, IntPtr above, bool followed)
    {
        if (!followed || above == IntPtr.Zero) return new IntPtr(-1);
        return above == self ? IntPtr.Zero : above;
    }

    // back to its place: directly above the window it follows; the top for one that follows none
    // (a window's pour, a root menu draining) or whose window has gone
    void Settle()
    {
        if (!IsHandleCreated) return;
        try
        {
            bool followed = over != IntPtr.Zero && IsWindow(over) && (GetWindowLong(over, -20 /*GWL_EXSTYLE*/) & 0x8 /*TOPMOST*/) != 0;
            IntPtr to = PlaceFor(Handle, followed ? GetWindow(over, 3 /*GW_HWNDPREV*/) : IntPtr.Zero, followed);
            if (to == IntPtr.Zero) return;
            const uint Quiet = 0x0001 /*NOSIZE*/ | 0x0002 /*NOMOVE*/ | 0x0010 /*NOACTIVATE*/ | 0x0200 /*NOOWNERZORDER*/;
            if (to == new IntPtr(-1)) KeepOnTop();
            else if (SetWindowPos(Handle, to, 0, 0, 0, 0, Quiet)) Restacked++;
            // (refused - that window went away just now: it stays where it is; the top would put it
            // over the menus that opened after it, the very thing this is here to stop)
            else if (!settleFailed) { settleFailed = true; Log.Write("gpu", "liquid ghost: could not go back above its menu (left in place)"); }
        }
        catch (Exception ex) { Log.Write("gpu", "liquid ghost: " + ex.Message); }
    }

    /// Diagnostics: times a ghost was put back directly above its menu window.
    internal static int Restacked;
    static bool settleFailed;

    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    // a new one for every play: the render thread may still be inside a step of the one before
    static Pour Next() { return new Pour(); }

    /// The ghost's window for a thing at `at`: room around it for the swing and the shadow, kept on
    /// the desktop (a window larger than the desktop is cut down by Windows.Forms, and nothing of it
    /// shows out there anyway). A thing that is off the desktop altogether keeps the plain one.
    internal static Rectangle WinFor(Rectangle at, float k)
    {
        int pad = Liquid.Pad(at, k);
        var win = Rectangle.Inflate(at, pad, pad);
        var on = Rectangle.Intersect(win, SystemInformation.VirtualScreen);
        return on.Width >= 8 && on.Height >= 8 && on.IntersectsWith(at) ? on : win;
    }

    /// The screen behind `area`, or null (then the glass is drawn solid).
    static int[] Grab(Rectangle area)
    {
        try
        {
            int w, h;
            int[] px = GrabForTest != null ? GrabForTest(area) : Glass.GrabPixels(area, 1, out w, out h);
            return px != null && px.Length == area.Width * area.Height ? px : null;
        }
        catch (Exception ex) { Log.Write("gpu", "liquid ghost: backdrop grab failed: " + ex.Message); return null; }
    }

    /// The thing's picture as the ghost's ink: opaque, whatever GDI left in its alpha.
    void SendInk(Bitmap face)
    {
        var ov = Gpu;
        if (ov == null || face == null) return;
        int w = face.Width, h = face.Height;
        var d = face.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            var row = new int[w];
            for (int y = 0; y < h; y++)
            {
                IntPtr p = d.Scan0 + y * d.Stride;
                Marshal.Copy(p, row, 0, w);
                for (int x = 0; x < w; x++) row[x] |= unchecked((int)0xFF000000);
                Marshal.Copy(row, 0, p, w);
            }
            ov.SetInk(d.Scan0, d.Stride, w, h);
        }
        finally { face.UnlockBits(d); }
    }

    static RectangleF Local(RectangleF r, Rectangle win) { return new RectangleF(r.X - win.X, r.Y - win.Y, r.Width, r.Height); }

    bool Ready()
    {
        if (!Visible) SetGpuWindow(WantGpuWindow());
        return GpuWindow && Gpu != null && !Gpu.Failed;
    }

    // false: the window did not take these bounds (everything drawn in it is laid out for them)
    bool Up(Rectangle win, int[] back)
    {
        var ov = Gpu;
        if (Visible) { Hide(); GpuHide(); }
        SetBounds(win.X, win.Y, win.Width, win.Height);
        if (Bounds != win)
        {
            Log.Write("gpu", "liquid ghost: asked for " + win + ", got " + Bounds + ": no pour");
            return false;
        }
        ov.SetBackdrop(back);
        KeepOnTop();
        ShowOverlay();
        GpuShow(false);
        return true;
    }

    /// Pours `owner` open: from `drop` into `at` (both screen px), corner radius `radius` at rest, UI
    /// scale k. face: its picture (at's size; null = bare glass). leadX: across leads, down trails.
    /// landed: called on the UI thread when the real thing is to be switched on (always called, once,
    /// if this returns true - also when the pour is cut off). The real thing must be invisible (but
    /// may be there) until then. False: no pour; show it your own way.
    public static bool Open(object owner, Rectangle at, RectangleF drop, float radius, float k, Bitmap face, bool leadX, Action landed)
    {
        return Open(owner, at, drop, -1, radius, k, face, leadX, landed);
    }

    /// The same; dropRadius: the drop's corner radius (below 0: as round as it can be).
    public static bool Open(object owner, Rectangle at, RectangleF drop, float dropRadius, float radius, float k, Bitmap face, bool leadX, Action landed)
    {
        return Open(owner, at, drop, dropRadius, radius, k, face, leadX, landed, true);
    }

    /// The same; keepBack: what is behind it now is kept for its closing (a glass thing, whose own
    /// glass shows that same grab for as long as it is up). False for an opaque thing: by the time
    /// that closes, the screen behind it is another one (see Close).
    public static bool Open(object owner, Rectangle at, RectangleF drop, float dropRadius, float radius, float k, Bitmap face, bool leadX, Action landed, bool keepBack)
    {
        if (dropRadius < 0) dropRadius = Math.Min(drop.Width, drop.Height) / 2;
        if (!Liquid.On || owner == null || at.Width < 8 || at.Height < 8) return false;
        LiquidGhost g = null;
        try
        {
            var old = Of(owner);
            if (old != null) old.Finish(true);
            g = Free();
            if (g == null || !g.Ready()) return false;
            var win = WinFor(at, k);
            int[] back = Grab(win);
            if (!g.Up(win, back)) { g.Finish(false); return false; }
            g.SendInk(face);
            var p = Next();
            p.Mode = Pour.Open;
            p.From = Local(drop, win);
            p.To = Local(at, win);
            p.FromRadius = dropRadius;
            p.ToRadius = radius;
            p.K = k; p.LeadX = leadX; p.Solid = back == null; p.Picture = face != null; p.InkFrom = 1;
            p.Sec = Liquid.PourSec(p.From, p.To, leadX);
            p.Rest(p.From, p.FromRadius, 0);
            Mark m;
            if (!marks.TryGetValue(owner, out m)) { m = new Mark(); marks.Add(owner, m); }
            m.Drop = drop; m.DropRadius = dropRadius; m.At = at; m.Back = keepBack ? back : null; m.BackAt = win; m.LeadX = leadX;
            g.cur = p; g.owner = owner; g.landed = landed; g.phase = 1;
            g.Gpu.Play(p.Step);
            g.Watch(p.Sec + 0.35f);
            Poured++;
            return true;
        }
        catch (Exception ex)
        {
            Liquid.Trouble("open: " + ex.Message);
            if (g != null) { g.landed = null; g.Finish(false); }
            return false;
        }
    }

    /// Drains `owner` away: from `at` (screen px, where it is) back into the drop its opening came
    /// from. face: its picture as it is now. The call returns when the ghost's first frame is up (a few
    /// ms), so the real thing can be hidden right after it with no frame in between. False: no ghost.
    public static bool Close(object owner, Rectangle at, float radius, float k, Bitmap face)
    {
        return Close(owner, at, radius, k, face, RectangleF.Empty, -1);
    }

    /// The same; elseDrop / elseRadius: the drop to drain into when its opening left none that fits.
    public static bool Close(object owner, Rectangle at, float radius, float k, Bitmap face, RectangleF elseDrop, float elseRadius)
    {
        if (owner == null) return false;
        // what its opening kept is used here or never (whichever way this goes)
        Mark m;
        int[] kept = null;
        if (marks.TryGetValue(owner, out m)) { kept = m.Back; m.Back = null; }
        if (!Liquid.On || at.Width < 8 || at.Height < 8) return false;
        LiquidGhost g = null;
        try
        {
            g = Free();
            if (g == null || !g.Ready()) return false;
            var win = WinFor(at, k);
            // back into the drop it came from (the thing may have moved since; a resized one, or one
            // that never poured, goes into a drop of its own at the top)
            bool known = m != null && m.At.Size == at.Size;
            RectangleF drop = known ? new RectangleF(m.Drop.X + at.X - m.At.X, m.Drop.Y + at.Y - m.At.Y, m.Drop.Width, m.Drop.Height)
                                    : !elseDrop.IsEmpty ? elseDrop : Liquid.DropAt(at, new Point(at.Left + at.Width / 2, at.Top), 22 * k);
            float dropRadius = known ? m.DropRadius : elseRadius >= 0 && !elseDrop.IsEmpty ? elseRadius : Math.Min(drop.Width, drop.Height) / 2;
            // behind the glass: what the opening kept (a glass thing: the grab its own glass shows).
            // Without one - an opaque thing, a thing that moved - the screen as it is now, with the
            // thing itself in it: the pane looks like the thing melting to glass, never like a screen
            // from minutes ago
            bool fresh = kept != null && m.BackAt == win;
            int[] back = fresh ? kept : Grab(win);
            if (!fresh) Regrabbed++;
            if (!g.Up(win, back)) { g.Finish(false); return false; }
            g.SendInk(face);
            var p = Next();
            p.Mode = Pour.Drain;
            p.From = Local(at, win);
            p.To = Local(drop, win);
            p.FromRadius = radius;
            p.ToRadius = dropRadius;
            p.K = k; p.LeadX = known && m.LeadX; p.Solid = back == null; p.Picture = face != null; p.InkFrom = 1;
            p.Sec = Liquid.DrainSec;
            p.Rest(p.From, p.FromRadius, 1);
            g.cur = p; g.owner = owner; g.landed = null; g.phase = 3;
            long before = Interlocked.Read(ref g.Gpu.Presented);
            g.Gpu.Play(p.Step);
            g.Watch(Liquid.DrainSec + 0.35f);
            Drained++;
            if (!g.TestHidden)
            {
                // the real thing hides when this returns: the ghost's first frame goes up first
                int t0 = Environment.TickCount;
                while (Interlocked.Read(ref g.Gpu.Presented) == before && !g.Gpu.Failed && unchecked(Environment.TickCount - t0) < 34) Thread.Sleep(1);
            }
            return true;
        }
        catch (Exception ex)
        {
            Liquid.Trouble("close: " + ex.Message);
            if (g != null) g.Finish(false);
            return false;
        }
    }

    /// `owner` goes away while its pour is still coming in: the pour turns round where it is. True =
    /// taken care of. False = no pour in flight (it has landed, or there was none): close it normally.
    public static bool Reverse(object owner)
    {
        var g = Of(owner);
        if (g == null) return false;
        if (g.phase == 3) return true;
        if (g.phase == 2) { g.Finish(false); return false; }       // the real thing is on: this ghost is in the way
        DropKept(owner);
        try
        {
            var from = g.cur;
            var p = Next();
            p.Mode = Pour.Drain;
            p.From = from.Now;
            p.To = from.From;
            p.FromRadius = from.NowRadius;
            p.ToRadius = from.FromRadius;
            p.K = from.K; p.LeadX = from.LeadX; p.Solid = from.Solid; p.Picture = from.Picture; p.InkFrom = from.NowInk;
            p.Sec = Liquid.DrainSec;
            p.Rest(p.From, p.FromRadius, p.InkFrom);
            g.cur = p; g.landed = null; g.phase = 3;
            g.Gpu.Play(p.Step);
            g.Watch(p.Sec + 0.35f);
            Reversed++;
            return true;
        }
        catch (Exception ex)
        {
            Liquid.Trouble("reverse: " + ex.Message);
            g.landed = null;
            g.Finish(false);
            return true;
        }
    }

    /// `owner` is gone (closed, hidden): a pour still coming in or fading off it ends now.
    public static void Forget(object owner)
    {
        DropKept(owner);
        var g = Of(owner);
        if (g != null && g.phase != 3) { g.landed = null; g.Finish(false); }
    }

    // the backdrop a thing's opening kept for its closing is not needed any more
    static void DropKept(object owner)
    {
        Mark m;
        if (owner != null && marks.TryGetValue(owner, out m)) m.Back = null;
    }

    /// Diagnostics: closings that took a new backdrop (the opening kept none, or one for another place).
    internal static int Regrabbed;

    void Watch(float sec)
    {
        guard.Stop();
        guard.Interval = Math.Max(50, (int)(sec * 1000));
        var ov = Gpu;
        watchPresented = ov != null ? Interlocked.Read(ref ov.Presented) : 0;
        guard.Start();
    }

    // the render thread never said "played" (a stuck GPU, a hidden compositor): never leave the real
    // thing invisible or a picture on the screen
    void Overdue()
    {
        guard.Stop();
        if (phase == 0) return;
        Late++;
        // only a render thread that drew nothing is trouble (three of those turn liquid motion off);
        // one that was merely held up - a first swap chain, a busy machine - is a late pour, no more
        var ov = Gpu;
        bool drew = ov != null && !ov.Failed && Interlocked.Read(ref ov.Presented) != watchPresented;
        if (drew) Log.Write("app", "liquid motion: a pour ran late (phase " + phase + "), cut short");
        else Liquid.Trouble("a pour did not finish in time (phase " + phase + ")");
        Finish(true);
    }

    protected override void OnGpuPlayed()
    {
        var ov = Gpu;
        if (phase == 0 || ov == null) return;
        if (ov.Playing) return;                      // from the program before the one that plays now
        if (phase != 1) { Finish(false); return; }
        // landed: the real thing on, this ghost above it, fading off
        guard.Stop();
        phase = 2;
        Landed++;
        var call = landed;
        landed = null;
        try { if (call != null) call(); }
        catch (Exception ex) { Liquid.Trouble("landing: " + ex.Message); }
        if (phase != 2) return;                      // the landing closed it
        try
        {
            Settle();                                // above the real thing: on top, or (a menu) directly above its window
            var from = cur;
            var p = Next();
            p.Mode = Pour.Fade;
            p.From = from.To; p.To = from.To;
            p.FromRadius = from.ToRadius; p.ToRadius = from.ToRadius;
            p.K = from.K; p.LeadX = from.LeadX; p.Solid = from.Solid; p.Picture = from.Picture; p.InkFrom = 1;
            p.Sec = Liquid.FadeSec;
            p.Rest(p.To, p.ToRadius, 1);
            cur = p;
            ov.Play(p.Step);
            Watch(p.Sec + 0.35f);
        }
        catch (Exception ex) { Liquid.Trouble("fade: " + ex.Message); Finish(false); }
    }

    protected override void OnGpuFailed() { Finish(true); }

    /// Ends whatever plays. land: a pour still coming in switches its real thing on first.
    void Finish(bool land)
    {
        guard.Stop();
        var call = phase == 1 && land ? landed : null;
        landed = null;
        phase = 0;
        owner = null;
        over = IntPtr.Zero;
        try
        {
            if (Visible) Hide();
            GpuHide();
            var ov = Gpu;
            if (ov != null) ov.DropInk();             // a pooled ghost keeps no window-sized pictures
        }
        catch (Exception ex) { Log.Write("gpu", "liquid ghost: " + ex.Message); }
        try { if (call != null) call(); }
        catch (Exception ex) { Liquid.Trouble("landing: " + ex.Message); }
    }

    /// Self-test: the frame of a pour at `seconds`, drawn offscreen (null without a GPU). back: what is
    /// behind the ghost window (win's size; null = solid glass).
    internal static Bitmap FrameForTest(Pour p, Size win, int[] back, Bitmap face, float seconds)
    {
        bool keep = TestKeepHidden;
        TestKeepHidden = true;
        LiquidGhost g = null;
        try
        {
            g = new LiquidGhost();
            g.TestHidden = true;
            g.SetGpuWindow(true);
            var ov = g.Gpu;
            if (ov == null) return null;
            g.SetBounds(0, 0, win.Width, win.Height);
            ov.Show(win.Width, win.Height);
            ov.SetBackdrop(back);
            g.SendInk(face);
            ov.PushInk();
            return ov.ProgramFrameForTest(p.Step, seconds);
        }
        finally
        {
            TestKeepHidden = keep;
            if (g != null) g.Dispose();
        }
    }
}
