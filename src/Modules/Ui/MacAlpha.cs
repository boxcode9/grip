// Grip - alpha painting for a window that is real glass. OFF in the app since 12-05 (Settings went
// opaque: a see-through window smeared while it scrolled and showed white edges while it was resized).
// Kept, switched off by MacAlpha.Armed, for a glass Settings later; while it is off every paint here
// costs one bool test (no walk up to the top window). What it does when armed:
// The window asks Windows for a blurred backdrop behind all of it (MacChrome.GlassBackdrop) and then every
// pixel's alpha decides how much of that shows. GDI knows nothing of alpha (it writes 0), so in such
// a window nothing may reach the screen through GDI:
// - MacAlpha.Paint: a control's OnPaint runs against a premultiplied 32-bit DIB (GDI+ keeps alpha
//   right there) and the finished area is copied to the window with its alpha (BitBlt).
// - MacGlassText: Windows' own text (ClearType, the metrics every layout here was measured with)
//   drawn white on black into a scratch DIB; that is the coverage of each glyph, per colour channel,
//   and it goes on as premultiplied ink of the text colour.
// - MacAlpha.Opaque: for the one native child there is (the text box inside a field): after it drew,
//   its pixels get alpha 255.
// A window that is not glass (tests, --uirender, sheets, transparency off) paints exactly as before.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// A control whose OnPaint can be run against another surface.
interface IMacPaint
{
    void PaintNow(PaintEventArgs e);
}

/// A top-level window that may be real glass.
interface IMacGlassWindow
{
    /// True while the window has a live backdrop: its controls paint with alpha.
    bool GlassLive { get; }
}

static class MacAlpha
{
    // (two deep: a paint that makes another control paint at once, e.g. Update() from inside)
    static readonly MacDib[] dibs = { new MacDib(), new MacDib() };

    static readonly Control[] who = new Control[2];
    static int depth, forced;
    internal static bool ContentOnly;

    /// True inside an alpha paint: backdrops paint the glass tint, text goes on as ink.
    public static bool Now { get { return depth > 0 || forced > 0; } }
    /// A picture made outside a paint (a card's cached backdrop) for a glass window: between
    /// Force(true) and Force(false) painting is alpha painting.
    public static void Force(bool on) { forced = Math.Max(0, forced + (on ? 1 : -1)); }
    /// Diagnostics: alpha paints since the start.
    internal static int Paints;

    /// The colour of the glass itself: the keyboards' dark tint (Glass.TintAlpha over a middling
    /// backdrop; a window of text can't follow what is behind it the way a key can).
    public static Color Tint
    {
        get { return Color.FromArgb((int)Math.Round(255 * 0.60f * Glass.TintAlpha(0.55f)), 22, 22, 26); }
    }

    /// The tint as an opaque colour over a dark backdrop: for text that fades into the surface.
    public static Color TintSolid
    {
        get { float a = 0.60f * Glass.TintAlpha(0.55f); return Color.FromArgb((int)(22 * a + 40 * (1 - a)), (int)(22 * a + 40 * (1 - a)), (int)(26 * a + 44 * (1 - a))); }
    }

    /// Off (the app has no glass window): no control takes the alpha path and nothing walks the
    /// parents on each paint. Self-tests arm it around their glass fixtures.
    internal static bool Armed;

    /// Is c in a window that is live glass?
    public static bool For(Control c)
    {
        if (!Armed || c == null) return false;
        Control top = c;
        while (top.Parent != null) top = top.Parent;
        var w = top as IMacGlassWindow;
        return w != null && w.GlassLive;
    }

    /// Call first in OnPaint: true = the control was painted here (through PaintNow, with alpha);
    /// false = paint as always (not glass, or this is the call from here).
    public static bool Paint(Control c, PaintEventArgs e)
    {
        if (forced > 0) return false; // offscreen paint: never present/capture recursively
        if (depth > 0 && who[depth - 1] == c) return false;
        if (depth >= dibs.Length) return false;
        var p = c as IMacPaint;
        if ((p == null && !(c is MacFrostPicker) && !(c is MacChip)) || !For(c)) return false;
        var clip = Rectangle.Intersect(e.ClipRectangle, new Rectangle(0, 0, c.Width, c.Height));
        if (clip.Width <= 0 || clip.Height <= 0) return true;
        var dib = dibs[depth];
        Graphics g = dib.Begin(clip.Width, clip.Height);
        who[depth] = c;
        depth++;
        try
        {
            g.TranslateTransform(-clip.X, -clip.Y);
            g.SetClip(clip);
            using (var e2 = new PaintEventArgs(g, clip))
            {
                if (p != null) p.PaintNow(e2);
                else if (c is MacChip) MacPaintInvoker.DrawControl(c, e2);
                else MacUi.PaintBehind(c, g); // Frost's background-only container, owned by MenuExt
            }
        }
        catch (Exception ex)
        {
            if (!loggedFail) { loggedFail = true; Log.Write("settings", "glass paint of " + c.GetType().Name + " failed: " + ex.Message); }
        }
        finally { depth--; who[depth] = null; }
        dib.End(g, e.Graphics, clip.X, clip.Y);
        Paints++;
        return true;
    }
    static bool loggedFail;

    // ------------------------------------------------------------------ a native child, made opaque
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    static MacDib full;      // every pixel 0xFF000000

    /// Sets alpha 255 on all of a child window's pixels (what GDI drew there has alpha 0, which a
    /// glass window shows as light added to the backdrop). OR with 0xFF000000: colours stay.
    public static void Opaque(Control c)
    {
        if (c == null || !c.IsHandleCreated || c.Width <= 0 || c.Height <= 0) return;
        try
        {
            if (full == null) { full = new MacDib(); full.Solid(512, 64, unchecked((int)0xFF000000)); }
            IntPtr dc = GetDC(c.Handle);
            if (dc == IntPtr.Zero) return;
            try
            {
                for (int y = 0; y < c.Height; y += 64)
                    for (int x = 0; x < c.Width; x += 512)
                        MacDib.Or(dc, x, y, Math.Min(512, c.Width - x), Math.Min(64, c.Height - y), full);
            }
            finally { ReleaseDC(c.Handle, dc); }
        }
        catch (Exception fx) { Fault.Note("alpha paint", fx); }
    }
}

// Adapts the pre-existing Auto checkbox without modifying the shared GPU menu controls.
// A handle-bound hook validates WM_PAINT normally and renders the control through MacAlpha.
// Non-glass/disabled rendering still goes through the original WinForms window procedure.
sealed unsafe class MacAlphaHook : NativeWindow
{
    [StructLayout(LayoutKind.Sequential)] struct PAINTSTRUCT
    {
        public IntPtr dc;
        public int erase;
        public MacChrome.RECT rect;
        public int restore, update;
        public fixed byte reserved[32];
    }
    [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr h, ref PAINTSTRUCT ps);
    [DllImport("user32.dll")] static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT ps);
    readonly Control control;
    public MacAlphaHook(Control c)
    {
        control = c;
        c.HandleCreated += Created; c.HandleDestroyed += Destroyed; c.Disposed += Disposed;
        if(c.IsHandleCreated) AssignHandle(c.Handle);
    }
    void Created(object sender, EventArgs e) { AssignHandle(control.Handle); }
    void Destroyed(object sender, EventArgs e) { if(Handle!=IntPtr.Zero) ReleaseHandle(); }
    void Disposed(object sender, EventArgs e)
    {
        Destroyed(sender,e);
        control.HandleCreated-=Created; control.HandleDestroyed-=Destroyed; control.Disposed-=Disposed;
    }
    protected override void WndProc(ref Message m)
    {
        if(!MacAlpha.Now && MacAlpha.For(control))
        {
            if(m.Msg==0x0014) { m.Result=(IntPtr)1; return; } // WM_ERASEBKGND
            if(m.Msg==0x000F)
            {
                var ps=new PAINTSTRUCT(); IntPtr dc=BeginPaint(m.HWnd,ref ps);
                try
                {
                    if(dc!=IntPtr.Zero)
                        using(var g=Graphics.FromHdc(dc))
                        using(var e=new PaintEventArgs(g,Rectangle.FromLTRB(ps.rect.Left,ps.rect.Top,ps.rect.Right,ps.rect.Bottom)))
                            MacAlpha.Paint(control,e);
                }
                finally { EndPaint(m.HWnd,ref ps); }
                m.Result=IntPtr.Zero; return;
            }
        }
        base.WndProc(ref m);
    }
}

// InvokePaint is protected, not reflection: virtual dispatch preserves the legacy control's ink.
sealed class MacPaintInvoker : Control
{
    static readonly MacPaintInvoker invoker = new MacPaintInvoker();
    internal static void DrawControl(Control c, PaintEventArgs e) { invoker.InvokePaint(c,e); }
}

/// Windows-drawn text on an alpha surface.
static class MacGlassText
{
    sealed class HdcOnly : IDeviceContext
    {
        public IntPtr Hdc;
        public IntPtr GetHdc() { return Hdc; }
        public void ReleaseHdc() { }
        public void Dispose() { }
    }
    static readonly HdcOnly hdc = new HdcOnly();          // UI thread only
    static readonly MacDib ink = new MacDib();
    static int[] row = new int[0];
    [DllImport("gdi32.dll")] static extern int SaveDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool RestoreDC(IntPtr hdc, int saved);
    [DllImport("gdi32.dll")] static extern int IntersectClipRect(IntPtr hdc, int l, int t, int r, int b);
    /// Diagnostics: texts drawn since the start.
    internal static int Drawn;

    /// text in r (g's coordinates), as TextRenderer would draw it with those flags, in colour c
    /// (its alpha counts: see-through text). clipped: nothing outside clip.
    public static void Draw(Graphics g, string text, Font f, Rectangle r, Color c, TextFormatFlags flags, Rectangle clip, bool clipped)
    {
        Rectangle area = r;
        if (clipped) area.Intersect(clip);
        var vis = g.VisibleClipBounds;
        area.Intersect(Rectangle.FromLTRB((int)Math.Floor(vis.Left), (int)Math.Floor(vis.Top), (int)Math.Ceiling(vis.Right), (int)Math.Ceiling(vis.Bottom)));
        if (area.Width <= 0 || area.Height <= 0 || c.A == 0) return;
        int w = area.Width, h = area.Height;
        IntPtr dc = ink.Black(w, h);
        int saved = SaveDC(dc);
        try
        {
            IntersectClipRect(dc, 0, 0, w, h);
            hdc.Hdc = dc;
            TextRenderer.DrawText(hdc, text, f, new Rectangle(r.X - area.X, r.Y - area.Y, r.Width, r.Height), Color.White,
                                  (flags & ~TextFormatFlags.PreserveGraphicsClipping & ~TextFormatFlags.PreserveGraphicsTranslateTransform) | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
        finally { RestoreDC(dc, saved); }
        ink.Flush();

        // White on black gives glyph coverage. Collapse ClearType to grayscale before applying
        // premultiplied ink: subpixel colour cannot assume a particular live backdrop.
        if (row.Length < w) row = new int[Math.Max(w, 256)];
        int tr = c.R, tg = c.G, tb = c.B, ta = c.A;
        bool any = false;
        for (int y = 0; y < h; y++)
        {
            IntPtr line = ink.Row(y);
            Marshal.Copy(line, row, 0, w);
            bool lineAny = false;
            for (int x = 0; x < w; x++)
            {
                int v = row[x] & 0xFFFFFF;
                if (v == 0) { row[x] = 0; continue; }
                int cr = (v >> 16) & 255, cg = (v >> 8) & 255, cb = v & 255;
                if (ta < 255) { cr = cr * ta / 255; cg = cg * ta / 255; cb = cb * ta / 255; }
                // ClearType's three coverages assume a known opaque background. On glass they
                // leave red/cyan fringes. Keep Windows' glyph metrics, but use neutral coverage.
                int a = (cr + 2 * cg + cb + 2) / 4;
                row[x] = a << 24 | ((tr * a + 127) / 255) << 16 | ((tg * a + 127) / 255) << 8 | ((tb * a + 127) / 255);
                lineAny = true;
            }
            // (a line GDI left black is already all zero, alpha included)
            if (lineAny) { Marshal.Copy(row, 0, line, w); any = true; }
        }
        Drawn++;
        if (!any) return;
        var st = g.Save();
        g.CompositingMode = CompositingMode.SourceOver;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.None;
        g.DrawImage(ink.Image, area, 0, 0, w, h, GraphicsUnit.Pixel);
        g.Restore(st);
    }
}
