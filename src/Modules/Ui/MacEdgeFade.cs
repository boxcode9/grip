// Octo - where the Settings page meets the top bar and the bottom bar (12-05, H9: "rather than
// keeping a border here ... the middle portion should actually have a fade to blur like classy blur
// so that it gives a better visual experience like seamlessness").
// No line, no darker pane, no hard cut: content that scrolls toward a bar dissolves. Over a band of
// MacEdge.Band logical px it is blurred more and more and its own alpha goes to nothing at the bar,
// while the page's backdrop under it turns into the bar's. Bars and page read as one surface.
//
// How: WinForms child windows cannot be composited, so the blur is made here.
// - MacEdgeStrip: two click-through child windows of the page (hit test = HTTRANSPARENT), above its
//   content and below its scroller. The page's bit-copy scrolling never touches them (Windows clips
//   the content at its siblings), so a strip shows exactly what it painted last.
// - A strip's picture is composed in a premultiplied 32-bit bitmap that STARTS TRANSPARENT:
//     1  the backdrop: the page's, through MacUi.PaintUnder (may be nothing once the page is
//        see-through glass), turning into the bar's own backdrop towards the bar;
//     2  the content under the strip (cards, rows, controls, drawn by their own paint code into a
//        transparent layer), blurred with a radius that grows towards the bar, times a mask that
//        falls to 0 at the bar, laid over step 1 with premultiplied "over".
//   Then one DrawImage in SourceCopy puts it on the window.
// - Cost: the content layer is kept and reused while the page only scrolls (a little more of it is
//   drawn than needed, so a new one is due every ~50 px); the blur is two box passes each way with
//   a fractional radius per row (16-bit lanes in a 64-bit word: one add per pixel moves all four
//   channels). Nothing runs while nothing moves: a strip only works when it is invalidated.
// - A strip grows in with the first MacEdge.GrowOver px that pass under its bar and is hidden (not
//   there at all) while nothing is under the bar: a page at rest at its top looks as it always did.
// UI THREAD ONLY.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// The edge effect's curves (pure, self-tested). t = 0 at the bar .. 1 at the band's inner edge.
static class MacEdge
{
    /// The band's height, the largest blur radius of one box pass, the scrolling over which a band
    /// grows to its height, and how much more content a layer keeps than it needs (logical px).
    public const float Band = 32, MaxBlur = 5, GrowOver = 32, Look = 64;

    /// How much of its band a strip has: 0 with nothing past the bar, 1 once GrowOver px are.
    public static float Reach(float pastPx, float scale)
    {
        float span = GrowOver * scale;
        if (span <= 0 || pastPx <= 0) return 0;
        return pastPx >= span ? 1 : pastPx / span;
    }

    /// The content's alpha: 0 at the bar, 1 at the inner edge, level at both ends (no step, no kink).
    public static float Alpha(float t)
    {
        t = t < 0 ? 0 : t > 1 ? 1 : t;
        return t * t * (3 - 2 * t);
    }

    /// The blur radius as a share of the largest: 1 at the bar, 0 at the inner edge, where it also
    /// arrives level (so the band joins the sharp page without a seam).
    public static float Radius(float t)
    {
        t = t < 0 ? 0 : t > 1 ? 1 : t;
        float u = 1 - t;
        return u * (float)Math.Sqrt(u);
    }

    /// The share of the page's own backdrop (the rest is the bar's): 0 at the bar, 1 at the inner edge.
    public static float Backdrop(float t) { return Alpha(t); }

    /// The band in px at a scale, never more than a third of the page.
    public static int BandPx(float scale, int pageHeight)
    {
        return Math.Max(0, Math.Min((int)Math.Round(Band * scale), pageHeight / 3));
    }

    /// Rows a box pass may reach past the row it writes (px at a scale).
    public static int PadPx(float scale) { return (int)Math.Ceiling(MaxBlur * scale) + 2; }
}

/// A premultiplied 32-bit DIB with a device context (controls paint into it through GDI), its bits
/// (the blur reads and writes them) and a GDI+ view of the same memory. Grows; kept between frames.
sealed class MacEdgeDib : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    /// Diagnostics: DIBs made since the start (a scroll must make none).
    internal static int Made;

    public IntPtr Dc, Bits;
    /// Capacity in px; a row is Width px long.
    public int Width, Height;
    public Bitmap View;
    /// A Graphics over View, kept (no per-frame object).
    public Graphics G;
    IntPtr hbmp, oldBmp;

    /// Room for w x h. False when Windows has no memory for it (then nothing is drawn).
    public bool Fit(int w, int h)
    {
        if (w <= 0 || h <= 0) return false;
        if (Bits != IntPtr.Zero && w <= Width && h <= Height && Width - w <= 256 && Height - h <= 128) return true;
        Free();
        int cw = (w + 63) & ~63, ch = (h + 15) & ~15;
        try
        {
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = cw, biHeight = -ch, biPlanes = 1, biBitCount = 32 };
            Dc = CreateCompatibleDC(IntPtr.Zero);
            hbmp = CreateDIBSection(Dc, ref bi, 0 /*DIB_RGB_COLORS*/, out Bits, IntPtr.Zero, 0);
            if (Dc == IntPtr.Zero || hbmp == IntPtr.Zero || Bits == IntPtr.Zero) { Free(); return false; }
            oldBmp = SelectObject(Dc, hbmp);
            View = new Bitmap(cw, ch, cw * 4, PixelFormat.Format32bppPArgb, Bits);
            G = Graphics.FromImage(View);
            Width = cw;
            Height = ch;
            Made++;
            return true;
        }
        catch (Exception) { Free(); return false; }
    }

    public void Free()
    {
        if (G != null) { G.Dispose(); G = null; }
        if (View != null) { View.Dispose(); View = null; }
        if (Dc != IntPtr.Zero)
        {
            if (oldBmp != IntPtr.Zero) SelectObject(Dc, oldBmp);
            DeleteDC(Dc);
            Dc = IntPtr.Zero;
        }
        if (hbmp != IntPtr.Zero) { DeleteObject(hbmp); hbmp = IntPtr.Zero; }
        oldBmp = Bits = IntPtr.Zero;
        Width = Height = 0;
    }

    public void Dispose() { Free(); }
}

/// The pixel work: box blurs with a radius per row, and the two blends. Premultiplied ARGB in,
/// premultiplied ARGB out (a channel never ends above its alpha).
static unsafe class MacEdgePixels
{
    const ulong M = 0x0000FFFF0000FFFFUL, Half = 0x0000800000008000UL;
    /// A row blurred by less than this is copied.
    public const float Eps = 0.02f;

    /// Diagnostics: box passes run since the start.
    internal static int Passes;

    // one pixel's four channels in four 16-bit lanes: sums of up to 257 pixels fit, and one 64-bit
    // add or subtract moves all four
    static ulong Spread(uint p)
    {
        ulong x = p;
        x = (x | (x << 16)) & 0x0000FFFF0000FFFFUL;
        return (x | (x << 8)) & 0x00FF00FF00FF00FFUL;
    }

    public static void Zero(uint* p, long count)
    {
        ulong* q = (ulong*)p;
        long n = count >> 1;
        for (long i = 0; i < n; i++) q[i] = 0;
        if ((count & 1) != 0) p[count - 1] = 0;
    }

    static void Copy(uint* src, uint* dst, int count)
    {
        Buffer.MemoryCopy(src, dst, (long)count * 4, (long)count * 4);
    }

    /// A box of radius r (fractional: the two outermost pixels count for r's fraction) has
    /// 2n + 1 + 2f pixels; the weights of the whole ones and of the two outer ones, in 1/65536.
    static void Weights(float r, out int n, out ulong whole, out ulong outer)
    {
        n = (int)r;
        float f = r - n, total = 2 * n + 1 + 2 * f;
        whole = (ulong)(65536f / total);
        outer = (ulong)(f * 65536f / total);
    }

    /// Along the rows: rows [rowA, rowB) of src (w px wide) blurred into the same rows of dst, each by
    /// its own radius rad[row]. Outside the row there is nothing (transparent). scratch: w + 2 * (the
    /// largest radius + 3) words.
    public static void Rows(uint* src, int srcStride, uint* dst, int dstStride, int w, int rowA, int rowB, float[] rad, ulong[] scratch)
    {
        Passes++;
        fixed (ulong* e0 = scratch)
            for (int y = rowA; y < rowB; y++)
            {
                uint* s = src + (long)y * srcStride, d = dst + (long)y * dstStride;
                float r = rad[y];
                if (r < Eps) { Copy(s, d, w); continue; }
                int n;
                ulong wa, wb;
                Weights(r, out n, out wa, out wb);
                int pad = n + 2;
                ulong* e = e0 + pad;
                for (int i = 1; i <= pad; i++) { e[-i] = 0; e[w - 1 + i] = 0; }
                uint any = 0;
                for (int x = 0; x < w; x++) { uint p = s[x]; any |= p; e[x] = Spread(p); }
                if (any == 0) { Zero(d, w); continue; }           // a gap between two cards
                ulong sum = 0;
                for (int i = 0; i <= n; i++) sum += e[i];
                ulong* lead = e + n + 1, tail = e - n;
                for (int x = 0; x < w; x++)
                {
                    ulong edge = tail[x - 1] + lead[x];
                    ulong lo = (sum & M) * wa + (edge & M) * wb + Half;
                    ulong hi = ((sum >> 16) & M) * wa + ((edge >> 16) & M) * wb + Half;
                    d[x] = (uint)((lo >> 16) & 0xFF) | ((uint)(lo >> 48) & 0xFF) << 16 | ((uint)(hi >> 16) & 0xFF) << 8 | ((uint)(hi >> 48) & 0xFF) << 24;
                    sum += lead[x] - tail[x];
                }
            }
    }

    /// Down the columns: rows [outA, outB) of dst from rows [inA, inB) of src (nothing outside them),
    /// each output row by its own radius. prefix: (inB - inA + 1) * w words; at most 257 rows in.
    public static void Cols(uint* src, int srcStride, uint* dst, int dstStride, int w, int inA, int inB, int outA, int outB, float[] rad, ulong[] prefix)
    {
        Passes++;
        int rows = inB - inA;
        fixed (ulong* P = prefix)
        {
            for (int x = 0; x < w; x++) P[x] = 0;
            for (int k = 0; k < rows; k++)
            {
                uint* s = src + (long)(inA + k) * srcStride;
                ulong* a = P + (long)k * w, b = a + w;
                for (int x = 0; x < w; x++) b[x] = a[x] + Spread(s[x]);
            }
            for (int y = outA; y < outB; y++)
            {
                uint* d = dst + (long)y * dstStride;
                float r = rad[y];
                if (r < Eps)
                {
                    if (y >= inA && y < inB) Copy(src + (long)y * srcStride, d, w); else Zero(d, w);
                    continue;
                }
                int n;
                ulong wa, wb;
                Weights(r, out n, out wa, out wb);
                ulong* a1 = P + (long)(Clamp(y - n, inA, inB) - inA) * w, b1 = P + (long)(Clamp(y + n + 1, inA, inB) - inA) * w;
                ulong* a2 = P + (long)(Clamp(y - n - 1, inA, inB) - inA) * w, b2 = P + (long)(Clamp(y + n + 2, inA, inB) - inA) * w;
                for (int x = 0; x < w; x++)
                {
                    ulong lowEnd = a1[x], highEnd = b1[x];
                    ulong sum = highEnd - lowEnd, edge = (b2[x] - highEnd) + (lowEnd - a2[x]);
                    ulong lo = (sum & M) * wa + (edge & M) * wb + Half;
                    ulong hi = ((sum >> 16) & M) * wa + ((edge >> 16) & M) * wb + Half;
                    d[x] = (uint)((lo >> 16) & 0xFF) | ((uint)(lo >> 48) & 0xFF) << 16 | ((uint)(hi >> 16) & 0xFF) << 8 | ((uint)(hi >> 48) & 0xFF) << 24;
                }
            }
        }
    }

    static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }

    /// One row of backdrop: dst = other + (dst - other) * share / 256 (share = dst's part, 0..256).
    public static void Mix(uint* dst, uint* other, int w, int share)
    {
        if (share >= 256) return;
        if (share <= 0) { Copy(other, dst, w); return; }
        uint a = (uint)share, b = 256 - a;
        for (int x = 0; x < w; x++)
        {
            uint p = dst[x], q = other[x];
            if (p == q) continue;
            uint rb = (((p & 0x00FF00FF) * a + (q & 0x00FF00FF) * b + 0x00800080) >> 8) & 0x00FF00FF;
            uint ag = (((p >> 8) & 0x00FF00FF) * a + ((q >> 8) & 0x00FF00FF) * b + 0x00800080) & 0xFF00FF00;
            dst[x] = rb | ag;
        }
    }

    /// One row of content over one row of backdrop: dst = src * alpha / 256 "over" dst.
    public static void Over(uint* dst, uint* src, int w, int alpha)
    {
        if (alpha <= 0) return;
        uint m = (uint)Math.Min(256, alpha);
        for (int x = 0; x < w; x++)
        {
            uint s = src[x];
            if (s == 0) continue;
            if (m < 256) s = ((((s & 0x00FF00FF) * m) >> 8) & 0x00FF00FF) | ((((s >> 8) & 0x00FF00FF) * m) & 0xFF00FF00);
            uint sa = s >> 24;
            if (sa == 255) { dst[x] = s; continue; }
            if (sa == 0) continue;
            uint ia = 255 - sa, p = dst[x];
            uint rb = (p & 0x00FF00FF) * ia + 0x00800080, ag = ((p >> 8) & 0x00FF00FF) * ia + 0x00800080;
            rb = ((rb + ((rb >> 8) & 0x00FF00FF)) >> 8) & 0x00FF00FF;
            ag = (ag + ((ag >> 8) & 0x00FF00FF)) & 0xFF00FF00;
            dst[x] = s + (rb | ag);
        }
    }

    /// After controls painted through GDI: Windows' text drawing leaves alpha 0 on the pixels it
    /// wrote. A pixel with colour but no alpha cannot be premultiplied colour, so it is GDI's: opaque.
    public static void Mend(uint* p, long count)
    {
        for (long i = 0; i < count; i++)
        {
            uint v = p[i];
            if (v != 0 && (v & 0xFF000000) == 0) p[i] = v | 0xFF000000;
        }
    }
}

/// One of a page's two edge strips. Click-through, never focused; draws only when invalidated.
sealed unsafe class MacEdgeStrip : Control, IMacPaint
{
    [DllImport("gdi32.dll")] static extern int SaveDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool RestoreDC(IntPtr hdc, int saved);
    [DllImport("gdi32.dll")] static extern bool SetViewportOrgEx(IntPtr hdc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")] static extern int IntersectClipRect(IntPtr hdc, int l, int t, int r, int b);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    const int WM_NCHITTEST = 0x0084, WM_PRINTCLIENT = 0x0318, PRF_CLIENT = 4, PRF_ERASEBKGND = 8;

    readonly MacEdgeFade host;
    /// The strip above the bottom bar (else: the one under the top bar).
    internal readonly bool AtBottom;

    // diagnostics, all strips: pictures composed, content layers drawn, and where the time went (ticks)
    internal static int Renders, ContentRenders;
    internal static long TicksBackdrop, TicksContent, TicksBlur, TicksOver;

    readonly MacEdgeDib pic = new MacEdgeDib(), barBack = new MacEdgeDib(), layer = new MacEdgeDib();
    bool active, stale = true, fresh;
    float reach;
    int picW, picH;                                  // the picture's size, when it holds one
    bool picSolid;
    int glassVersion = -1;
    bool alphaMode;
    int seenLeft = int.MinValue, seenTop = int.MinValue;      // the content's place in the picture

    // the bar's backdrop under the strip: only changes with the strip's place and the glass
    int barW, barH, barY = int.MinValue;
    bool barSolid, barOk;

    // the content layer: content rows [layerY, layerY + layerRows), columns from content x = layerX
    bool layerOk, layerSolid;
    int layerX, layerW, layerY, layerRows;

    // per work row (pad rows on the bar's side, the band, two rows inside it)
    float[] rad = new float[0];
    int[] alpha = new int[0], share = new int[0];

    // shared by all strips (UI thread, paints do not nest): two work pictures and the blur's scratch
    static uint[] workA = new uint[0], workB = new uint[0];
    static ulong[] prefix = new ulong[0], lanes = new ulong[0];

    internal MacEdgeStrip(MacEdgeFade host, bool bottom)
    {
        this.host = host;
        AtBottom = bottom;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Visible = false;
        BackColor = Theme.Mac.Window;
        AccessibleRole = AccessibleRole.None;
    }

    /// Content is under the bar: the strip is there.
    internal bool Active { get { return active; } }
    /// 0..1: how much of its band the strip has.
    internal float Reach { get { return reach; } }
    /// Its picture is out of date (it is invalidated and will compose a new one when it paints).
    internal bool Stale { get { return stale; } }
    internal bool HasContentLayer { get { return layerOk; } }

    // every point of a strip belongs to what is under it: hover, clicks and the wheel go there
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST) { m.Result = (IntPtr)MacChrome.HTTRANSPARENT; return; }
        base.WndProc(ref m);
    }

    /// The scroll position moved, or the page was laid out: more or less of the band, or none.
    internal void Set(float r)
    {
        bool show = r * Height >= 0.5f && Width > 0 && Height >= 4;
        if (show != active)
        {
            active = show;
            stale = true;
            fresh = false;
            Visible = show;
            // gone: its pictures go too (while it is away nothing tells it what changed under it, and a
            // content layer kept from before came back on the next scroll as rows that had moved on)
            if (!show) Drop();
        }
        if (!show) { reach = 0; return; }
        var c = host.Content;
        if (r != reach || c.Left != seenLeft || c.Top != seenTop || stale)
        {
            reach = r;
            MarkStale();
        }
    }

    /// What is under the strip changed: a new picture at the next paint (this frame's, inside a frame).
    internal void MarkStale()
    {
        stale = true;
        fresh = false;
        if (!active) return;
        if (IsHandleCreated) Invalidate();
        FrameClock.Paint(this);
    }

    /// The content under the strip must be drawn again (layout, a control's look).
    internal void DropContent() { layerOk = false; }

    /// Something was invalidated at r (page px): is it under the strip?
    internal void Damage(Rectangle r)
    {
        if (!active) return;
        int pad = 2 * MacEdge.PadPx(host.Scale) + 2;
        if (layerOk)
        {
            int top = layerY + host.Content.Top;
            if (r.Bottom > top && r.Top < top + layerRows) layerOk = false;
        }
        if (r.Bottom > Top - pad && r.Top < Top + Height + pad) MarkStale();
    }

    /// The picture, up to date (the scroller copies its own columns from it).
    internal void Ensure() { if (stale || picW != Width || picH != Height) Render(); }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        // (hidden with its page: a page that is not shown keeps no pictures)
        if (!Visible && active) Drop();
    }

    void Drop()
    {
        pic.Free();
        barBack.Free();
        layer.Free();
        picW = picH = 0;
        barOk = layerOk = false;
        stale = true;
        fresh = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Drop();
        base.Dispose(disposing);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        // every paint composes anew (whatever invalidated the strip may have changed what is under
        // it), unless the scroller already had it composed for this frame
        if (!fresh) Render();
        fresh = false;
        Present(e.Graphics, e.ClipRectangle);
    }

    /// The whole strip into g at (0, 0) (tests and renders).
    internal void PaintForTest(Graphics g)
    {
        Render();
        fresh = false;
        Present(g, new Rectangle(0, 0, Width, Height));
    }

    /// The picture's premultiplied pixel at (x, y) (tests).
    internal uint PixelForTest(int x, int y)
    {
        if (pic.Bits == IntPtr.Zero || x < 0 || y < 0 || x >= picW || y >= picH) return 0;
        return ((uint*)pic.Bits)[(long)y * pic.Width + x];
    }

    void Present(Graphics g, Rectangle clip)
    {
        var r = Rectangle.Intersect(clip, new Rectangle(0, 0, Width, Height));
        if (r.Width <= 0 || r.Height <= 0) return;
        if (pic.View == null || picW != Width || picH != Height)
        {
            MacUi.PaintUnder(this, g, 0, 0);          // no picture (no memory): the backdrop alone
            return;
        }
        // 12-06 (#12): straight from the picture's DC to the window's (the strip is Opaque: e.Graphics
        // is the window's own DC, no transform); GDI+ DrawImage here was most of a strip's paint
        IntPtr dc = IntPtr.Zero;
        try { dc = g.GetHdc(); }
        catch (Exception) { dc = IntPtr.Zero; }
        if (dc != IntPtr.Zero)
        {
            bool ok;
            try { ok = BitBlt(dc, r.X, r.Y, r.Width, r.Height, pic.Dc, r.X, r.Y, 0x00CC0020 /*SRCCOPY*/); }
            finally { g.ReleaseHdc(dc); }
            if (ok) return;
        }
        CopyTo(g, r, r.X, r.Y);
    }

    /// Part of the picture into g: dest (g's px) from the picture at (sx, sy). ONE DrawImage, SourceCopy.
    internal void CopyTo(Graphics g, Rectangle dest, int sx, int sy)
    {
        if (pic.View == null) return;
        var cm = g.CompositingMode;
        var im = g.InterpolationMode;
        var pm = g.PixelOffsetMode;
        var sm = g.SmoothingMode;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.None;
        g.DrawImage(pic.View, dest, sx, sy, dest.Width, dest.Height, GraphicsUnit.Pixel);
        g.CompositingMode = cm;
        g.InterpolationMode = im;
        g.PixelOffsetMode = pm;
        g.SmoothingMode = sm;
    }

    // ------------------------------------------------------------------ composing the picture
    void Render()
    {
        if (glassVersion != Glass.Version || alphaMode != MacAlpha.Now)
        {
            barOk = layerOk = false;
            glassVersion = Glass.Version; alphaMode = MacAlpha.Now;
        }
        stale = false;
        fresh = true;
        int w = Width, band = Height;
        var content = host.Content;
        int prevTop = seenTop;
        seenLeft = content.Left;
        seenTop = content.Top;
        if (w <= 0 || band <= 0 || !pic.Fit(w, band)) { picW = picH = 0; return; }
        Renders++;
        long t0 = Stopwatch.GetTimestamp();
        bool solid = MacUi.Solid;
        float s = host.Scale;

        // work rows: `outer` rows past the bar's edge (the blur reaches for them), the band, two inside
        int p = MacEdge.PadPx(s), outer = 2 * p, inner = 2, hw = outer + band + inner;
        int b0 = AtBottom ? inner : outer;                 // the band's first work row
        int pageY0 = Top - b0;                           // work row 0 on the page
        float hb = Math.Max(0.5f, reach * band);         // the band the strip has right now
        // Opaque Settings fades content into its fixed material without spreading glyphs into
        // cloudy patches. Keep the legacy blur for standalone alpha fixtures/other consumers.
        float rmax = solid || FindForm() is SettingsWindow ? 0 : MacEdge.MaxBlur * s * reach;
        if (rad.Length < hw) { rad = new float[hw]; alpha = new int[hw]; share = new int[hw]; }
        for (int i = 0; i < hw; i++)
        {
            float depth = AtBottom ? b0 + band - 1 - i + 0.5f : i - b0 + 0.5f;
            float t = depth / hb;
            rad[i] = t <= 0 ? rmax : t >= 1 ? 0 : rmax * MacEdge.Radius(t);
            alpha[i] = t <= 0 ? 0 : t >= 1 ? 256 : (int)Math.Round(256 * MacEdge.Alpha(t));
            share[i] = t <= 0 ? 0 : t >= 1 ? 256 : (int)Math.Round(256 * MacEdge.Backdrop(t));
        }

        uint* px = (uint*)pic.Bits;
        int stride = pic.Width;

        // ---- STEP 1: THE BACKDROP. The picture starts transparent; the page paints what is behind
        // its content here through MacUi.PaintUnder (nothing at all, once the page is see-through).
        for (int y = 0; y < band; y++) MacEdgePixels.Zero(px + (long)y * stride, w);
        var g = pic.G;
        g.ResetTransform();
        g.SetClip(new Rectangle(0, 0, w, band));
        if (MacEdgeFade.Backdrop) MacUi.PaintUnder(this, g, 0, 0);
        g.Flush(FlushIntention.Sync);
        // ---- step 1b: towards the bar the page's backdrop turns into the bar's own (the page's moves
        // with the scrolling, the bar's does not: without this the two would meet in a line). With
        // one flat colour for both (transparency off) there is nothing to turn.
        if (!solid && MacEdgeFade.Backdrop && BarBackdrop(w, band, solid))
        {
            uint* bar = (uint*)barBack.Bits;
            for (int y = 0; y < band; y++) MacEdgePixels.Mix(px + (long)y * stride, bar + (long)y * barBack.Width, w, share[b0 + y]);
        }
        long t1 = Stopwatch.GetTimestamp();
        TicksBackdrop += t1 - t0;

        // ---- STEP 2: THE CONTENT, drawn by the controls themselves into a transparent layer, blurred
        // by a radius that grows towards the bar, its own alpha falling to 0 there, over step 1.
        int cx, cw;
        host.Column(out cx, out cw);
        int lx0 = Math.Max(0, cx - outer), lx1 = Math.Min(w, cx + cw + outer), wl = lx1 - lx0;
        if (wl > 0 && ContentLayer(lx0 - content.Left, wl, pageY0 - content.Top, hw, solid, s, prevTop != int.MinValue && prevTop != seenTop ? seenTop - prevTop : 0))
        {
            long t2 = Stopwatch.GetTimestamp();
            TicksContent += t2 - t1;
            int ls = layer.Width;
            uint* lay = (uint*)layer.Bits + (long)(pageY0 - content.Top - layerY) * ls;       // work row 0 in the layer
            bool blur = rmax >= MacEdgePixels.Eps && hw <= 256;
            if (blur)
            {
                int need = wl * hw;
                if (workA.Length < need) { workA = new uint[need + need / 4]; workB = new uint[need + need / 4]; }
                if (prefix.Length < wl * (hw + 1)) prefix = new ulong[wl * (hw + 1) + wl * hw / 4];
                if (lanes.Length < wl + 2 * (p + 4)) lanes = new ulong[wl + 2 * (p + 4) + 256];
                int midA = Math.Max(0, b0 - p), midB = Math.Min(hw, b0 + band + p);
                fixed (uint* A = workA, B = workB)
                {
                    // twice along the rows and twice down the columns: a soft, round blur, the same
                    // each way (text goes soft, not sideways)
                    MacEdgePixels.Rows(lay, ls, A, wl, wl, 0, hw, rad, lanes);
                    MacEdgePixels.Cols(A, wl, B, wl, wl, 0, hw, midA, midB, rad, prefix);
                    MacEdgePixels.Rows(B, wl, A, wl, wl, midA, midB, rad, lanes);
                    MacEdgePixels.Cols(A, wl, B, wl, wl, midA, midB, b0, b0 + band, rad, prefix);
                    long t3 = Stopwatch.GetTimestamp();
                    TicksBlur += t3 - t2;
                    for (int y = 0; y < band; y++)
                        MacEdgePixels.Over(px + (long)y * stride + lx0, B + (long)(b0 + y) * wl, wl, alpha[b0 + y]);
                    TicksOver += Stopwatch.GetTimestamp() - t3;
                }
            }
            else
            {
                for (int y = 0; y < band; y++)
                    MacEdgePixels.Over(px + (long)y * stride + lx0, lay + (long)(b0 + y) * ls, wl, alpha[b0 + y]);
                TicksOver += Stopwatch.GetTimestamp() - t2;
            }
        }
        picW = w;
        picH = band;
        // the scroller copies its columns from this picture: it draws again when the glass changed
        if (picSolid != solid) { picSolid = solid; host.GlassChanged(); }
    }

    /// The bar's own backdrop, carried on under the strip: the bars paint the page's backdrop from
    /// where the page's content is before any scrolling (SettingsWindow.ContentOrigin), i.e. from the
    /// page's corner. Kept: it only changes with the strip's place and the glass.
    bool BarBackdrop(int w, int band, bool solid)
    {
        if (barOk && barW == w && barH == band && barY == Top && barSolid == solid && barBack.Bits != IntPtr.Zero) return true;
        barOk = false;
        if (!barBack.Fit(w, band)) return false;
        uint* b = (uint*)barBack.Bits;
        for (int y = 0; y < band; y++) MacEdgePixels.Zero(b + (long)y * barBack.Width, w);
        var g = barBack.G;
        g.ResetTransform();
        g.SetClip(new Rectangle(0, 0, w, band));
        MacGlassBar.Paint(g, new Rectangle(0, 0, w, band), new Point(-Left, -Top), 0, 0, 0, 0, this);
        g.Flush(FlushIntention.Sync);
        barW = w; barH = band; barY = Top; barSolid = solid;
        barOk = true;
        return true;
    }

    /// The content layer holds content rows [y, y + rows), columns [x, x + w) (content px), drawn now
    /// or kept from an earlier frame of the same scroll. moved: px the content went since the last
    /// picture (0 = it did not; then no more is drawn than is needed).
    bool ContentLayer(int x, int w, int y, int rows, bool solid, float s, int moved)
    {
        if (layerOk && layer.Bits != IntPtr.Zero && layerSolid == solid && layerX == x && layerW == w && y >= layerY && y + rows <= layerY + layerRows) return true;
        layerOk = false;
        int look = (int)Math.Round(MacEdge.Look * s);
        if (!layer.Fit(w, rows + look)) return false;
        // more of it in the direction the content comes from, so the next frames find theirs here
        int before = moved == 0 ? 0 : moved > 0 ? look * 3 / 4 : look / 4;
        int total = rows + (moved == 0 ? 0 : look);
        int top = y - before;
        uint* bits = (uint*)layer.Bits;
        for (int i = 0; i < total; i++) MacEdgePixels.Zero(bits + (long)i * layer.Width, w);
        var all = new Rectangle(0, 0, w, total);
        var content = host.Content;
        try
        {
            for (int i = content.Controls.Count - 1; i >= 0; i--)
            {
                var c = content.Controls[i];
                PaintTree(c, c.Left - x, c.Top - top, all);
            }
        }
        catch (Exception) { return false; }
        GdiFlush();
        for (int i = 0; i < total; i++) MacEdgePixels.Mend(bits + (long)i * layer.Width, w);
        layerX = x; layerW = w; layerY = top; layerRows = total; layerSolid = solid;
        layerOk = true;
        ContentRenders++;
        return true;
    }

    /// c and what is in it, by their own paint code, into the layer: c's corner at (x, y) there,
    /// nothing outside clip (what c's parents let through).
    void PaintTree(Control c, int x, int y, Rectangle clip)
    {
        if (!c.Visible) return;
        var r = Rectangle.Intersect(clip, new Rectangle(x, y, c.Width, c.Height));
        if (r.Width <= 0 || r.Height <= 0) return;
        IntPtr dc = layer.Dc;
        int saved = SaveDC(dc);
        try
        {
            // placed and clipped on the device context itself: text drawn by Windows (MacUi.Text) only
            // knows the context, not a GDI+ transform
            SetViewportOrgEx(dc, x, y, IntPtr.Zero);
            IntersectClipRect(dc, r.X - x, r.Y - y, r.Right - x, r.Bottom - y);
            if (c is TextBoxBase)
            {
                if (c.IsHandleCreated) SendMessage(c.Handle, WM_PRINTCLIENT, dc, (IntPtr)(PRF_CLIENT | PRF_ERASEBKGND));
            }
            else
            {
                var painter = c as IMacPaint;
                if ((painter != null || c is MacChip) && MacAlpha.Now)
                {
                    var state = layer.G.Save();
                    bool contentOnly = MacAlpha.ContentOnly;
                    MacAlpha.Force(true);
                    MacAlpha.ContentOnly = true;
                    try
                    {
                        layer.G.ResetTransform(); layer.G.SetClip(r);
                        layer.G.TranslateTransform(x, y);
                        using (var pe = new PaintEventArgs(layer.G, new Rectangle(r.X-x, r.Y-y, r.Width, r.Height)))
                            if (painter != null) painter.PaintNow(pe); else MacPaintInvoker.DrawControl(c, pe);
                        layer.G.Flush(FlushIntention.Sync);
                    }
                    finally { MacAlpha.ContentOnly = contentOnly; MacAlpha.Force(false); layer.G.Restore(state); }
                }
                else
                {
                var part = new Rectangle(r.X - x, r.Y - y, r.Width, r.Height);
                using (var g = Graphics.FromHdc(dc))
                using (var e = new PaintEventArgs(g, part))
                {
                    g.SetClip(part);
                    InvokePaintBackground(c, e);
                    InvokePaint(c, e);
                }
                }
            }
        }
        finally { RestoreDC(dc, saved); }
        if (!c.HasChildren) return;
        for (int i = c.Controls.Count - 1; i >= 0; i--)
        {
            var k = c.Controls[i];
            PaintTree(k, x + k.Left, y + k.Top, r);
        }
    }
}

/// A page's two edge strips and what keeps them up to date: the page tells it about scrolling and
/// layout, and it listens to every control of the page for repaints (hover, press, a switch moving).
sealed class MacEdgeFade
{
    /// Diagnostics: false = no strips (the page as it was before them).
    internal static bool On = true;
    /// Tests: false = no backdrop step at all (as if the page were fully see-through).
    internal static bool Backdrop = true;

    readonly MacPage page;
    readonly Control thumb;
    internal readonly MacSurface Content;
    internal readonly MacEdgeStrip Top, Bottom;
    readonly InvalidateEventHandler onInvalidated;
    readonly ControlEventHandler onAdded, onRemoved;
    readonly EventHandler onText;
    readonly KeyEventHandler onKey;
    readonly MouseEventHandler onMouse;

    /// thumb: the page's scroller, which lies over the strips' right end.
    public MacEdgeFade(MacPage page, MacSurface content, Control thumb)
    {
        this.page = page;
        this.thumb = thumb;
        Content = content;
        Top = new MacEdgeStrip(this, false);
        Bottom = new MacEdgeStrip(this, true);
        page.Controls.Add(Top);
        page.Controls.Add(Bottom);
        Top.BringToFront();                  // over the content; the page puts its scroller over them
        Bottom.BringToFront();
        onInvalidated = delegate(object o, InvalidateEventArgs e) { Damage((Control)o, e.InvalidRect); };
        onText = delegate(object o, EventArgs e) { var c = (Control)o; Damage(c, new Rectangle(0, 0, c.Width, c.Height)); };
        onKey = delegate(object o, KeyEventArgs e) { onText(o, e); };          // (the selection moved)
        onMouse = delegate(object o, MouseEventArgs e) { onText(o, e); };
        onAdded = delegate(object o, ControlEventArgs e) { Watch(e.Control); Touch(); };
        onRemoved = delegate(object o, ControlEventArgs e) { Unwatch(e.Control); Touch(); };
        Watch(content);
    }

    internal float Scale { get { return page.UiScale; } }
    internal void Column(out int x, out int w) { page.ColumnIn(page.Width, out x, out w); }

    // every control of the page says when it wants repainting; under a strip nothing would come of
    // it (the strip covers it), so the strip composes a new picture instead
    void Watch(Control c)
    {
        c.Invalidated += onInvalidated;
        c.ControlAdded += onAdded;
        c.ControlRemoved += onRemoved;
        if (c is TextBoxBase)
        {
            // a native box draws its text, caret and selection itself (no Invalidated)
            c.TextChanged += onText; c.GotFocus += onText; c.LostFocus += onText; c.KeyUp += onKey; c.MouseUp += onMouse;
        }
        if (!c.HasChildren) return;
        foreach (Control k in c.Controls) Watch(k);
    }

    void Unwatch(Control c)
    {
        c.Invalidated -= onInvalidated;
        c.ControlAdded -= onAdded;
        c.ControlRemoved -= onRemoved;
        if (c is TextBoxBase)
        {
            c.TextChanged -= onText; c.GotFocus -= onText; c.LostFocus -= onText; c.KeyUp -= onKey; c.MouseUp -= onMouse;
        }
        if (!c.HasChildren) return;
        foreach (Control k in c.Controls) Unwatch(k);
    }

    void Damage(Control c, Rectangle r)
    {
        if (!Top.Active && !Bottom.Active) return;
        int x = r.X, y = r.Y;
        Control p = c;
        for (; p != null && p != page; p = p.Parent) { x += p.Left; y += p.Top; }
        if (p == null) return;
        var at = new Rectangle(x, y, r.Width, r.Height);
        Top.Damage(at);
        Bottom.Damage(at);
    }

    /// The page was laid out (size, scale, a card's height): where the strips are, and their content.
    public void Layout()
    {
        int w = page.Width, h = page.Height, band = MacEdge.BandPx(page.UiScale, h);
        Top.SetBounds(0, 0, w, band);
        Bottom.SetBounds(0, h - band, w, band);
        Touch();
    }

    /// What is under the strips was laid out anew: its layers are drawn again.
    public void Touch()
    {
        Top.DropContent();
        Bottom.DropContent();
        Top.MarkStale();
        Bottom.MarkStale();
    }

    /// The scroll position (or the page's rise into place) moved: how much of each band there is.
    public void Sync()
    {
        float s = page.UiScale, max = page.MaxScroll, off = Math.Max(0, Math.Min(max, page.Offset));
        bool on = On && max > 0;
        Top.Set(on ? MacEdge.Reach(off, s) : 0);
        Bottom.Set(on ? MacEdge.Reach(max - off, s) : 0);
    }

    internal void GlassChanged() { if (thumb != null && thumb.IsHandleCreated) thumb.Invalidate(); }

    /// For a sibling that lies over the strips (the scroller, `over`, painting into g): the strips'
    /// pictures where it covers them, so its own backdrop is theirs.
    public void PaintOver(Graphics g, Control over)
    {
        PaintOver(Top, g, over);
        PaintOver(Bottom, g, over);
    }

    static void PaintOver(MacEdgeStrip s, Graphics g, Control over)
    {
        if (!s.Active) return;
        var r = Rectangle.Intersect(over.Bounds, s.Bounds);
        if (r.Width <= 0 || r.Height <= 0) return;
        s.Ensure();
        s.CopyTo(g, new Rectangle(r.X - over.Left, r.Y - over.Top, r.Width, r.Height), r.X - s.Left, r.Y - s.Top);
    }
}