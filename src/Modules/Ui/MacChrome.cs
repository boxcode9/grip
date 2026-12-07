// Octo - window chrome for the Settings window (macOS Tahoe look, Windows behaviour underneath).
// - IMacFrame / MacChrome.Pass: child controls hand the points the window handles itself (resize
//   edges, the empty top area = caption, the traffic lights) back to it (HTTRANSPARENT), so drag,
//   Aero snap, resize and the Windows 11 snap-layouts flyout work over custom-painted children.
// - MacDib: alpha-correct painting. Inside the DWM-extended frame (the see-through sidebar) a pixel's
//   alpha decides how much of the live backdrop shows; GDI writes alpha 0, so those controls paint
//   with GDI+ into a premultiplied 32-bit DIB and BitBlt it (alpha included) to the window.
// - DWM attributes (dark, rounded corners, edge colour, acrylic system backdrop, frame extension).
// - The window buttons (minimise / zoom / close) at the right of the top bar.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// A window that handles some points itself (frame edges, caption, traffic lights).
interface IMacFrame
{
    /// True when the window handles this screen point itself; children then pass the hit test on.
    bool OwnsPoint(Point screen);
}

static class MacChrome
{
    public const int HTTRANSPARENT = -1, HTCLIENT = 1, HTCAPTION = 2, HTMINBUTTON = 8, HTMAXBUTTON = 9, HTLEFT = 10, HTRIGHT = 11,
                     HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17, HTCLOSE = 20;
    public const int WM_NCHITTEST = 0x0084;

    /// Call first in a child's WndProc: true (and Result = HTTRANSPARENT) when its window owns the point.
    public static bool Pass(Control c, ref Message m)
    {
        if (m.Msg != WM_NCHITTEST) return false;
        var f = c.FindForm() as IMacFrame;
        if (f == null || !f.OwnsPoint(PointFrom(m.LParam))) return false;
        m.Result = (IntPtr)HTTRANSPARENT;
        return true;
    }

    public static Point PointFrom(IntPtr lParam)
    {
        int v = unchecked((int)(long)lParam);
        return new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF));
    }

    /// Resize zones (logical px), inside the window: it has no outer frame. 8 = the feel of Windows'
    /// own resize border; the top is a little thinner (the caption is there); corners reach further.
    public const float EdgeW = 8, EdgeTop = 6, EdgeCorner = 16;

    /// Width of the side / bottom resize zone at scale k (px). Nothing clickable may sit inside it
    /// (the page's scroller is inset past it).
    public static int EdgePx(float k) { return Math.Max(3, (int)Math.Round(EdgeW * k)); }

    /// The resize zone at p in a client area of that size (scale k), or HTCLIENT.
    public static int EdgeZone(Size client, Point p, float k)
    {
        int b = EdgePx(k), t = Math.Max(3, (int)Math.Round(EdgeTop * k)), c = Math.Max(8, (int)Math.Round(EdgeCorner * k));
        int W = client.Width, H = client.Height;
        if (p.X < 0 || p.Y < 0 || p.X >= W || p.Y >= H) return HTCLIENT;
        bool L = p.X < b, R = p.X >= W - b, T = p.Y < t, B = p.Y >= H - b;
        if (T) return p.X < c ? HTTOPLEFT : p.X >= W - c ? HTTOPRIGHT : HTTOP;
        if (B) return p.X < c ? HTBOTTOMLEFT : p.X >= W - c ? HTBOTTOMRIGHT : HTBOTTOM;
        if (L) return p.Y < c ? HTTOPLEFT : p.Y >= H - c ? HTBOTTOMLEFT : HTLEFT;
        if (R) return p.Y < c ? HTTOPRIGHT : p.Y >= H - c ? HTBOTTOMRIGHT : HTRIGHT;
        return HTCLIENT;
    }

    // ------------------------------------------------------------------ DWM
    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int L, R, T, B; }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);

    public static int SetAttr(IntPtr h, int attr, int value)
    {
        try { return DwmSetWindowAttribute(h, attr, ref value, 4); } catch (Exception) { return -1; }
    }

    /// Dark frame, Windows 11 rounded corners, a quiet light edge. True when the acrylic system
    /// backdrop was accepted (Windows 11 22H2 and later): the extended frame then shows the desktop live.
    public static bool Frame(IntPtr h, bool backdrop)
    {
        SetAttr(h, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, 1);
        SetAttr(h, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, 2 /*DWMWCP_ROUND*/);
        SetAttr(h, 34 /*DWMWA_BORDER_COLOR*/, 66 | (66 << 8) | (70 << 16));
        if (!backdrop) return false;
        return SetAttr(h, 38 /*DWMWA_SYSTEMBACKDROP_TYPE*/, 3 /*DWMSBT_TRANSIENTWINDOW: acrylic*/) == 0;
    }

    // ---- the whole window as glass
    [StructLayout(LayoutKind.Sequential)] struct ACCENT { public int State, Flags, Gradient, Animation; }
    [StructLayout(LayoutKind.Sequential)] struct WCADATA { public int Attribute; public IntPtr Data; public int Size; }
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WCADATA data);

    /// Kinds of live backdrop behind a whole window. Blur: the plain blur of what is behind (the
    /// window's own alpha is all the tint there is: the look of the keyboards' glass). Acrylic: the
    /// system's acrylic material (heavier blur, its own tint and grain).
    public const int GlassOff = 0, GlassBlur = 1, GlassAcrylic = 2;

    /// Turns the whole window into glass (or back). True when Windows took it: from then on a
    /// pixel's alpha decides how much backdrop shows, and nothing may be drawn there with GDI.
    public static bool GlassBackdrop(IntPtr h, int kind)
    {
        try
        {
            bool ok;
            if (kind == GlassAcrylic) { Accent(h, 0); ok = SetAttr(h, 38 /*DWMWA_SYSTEMBACKDROP_TYPE*/, 3 /*DWMSBT_TRANSIENTWINDOW*/) == 0; }
            else
            {
                SetAttr(h, 38, 1 /*DWMSBT_NONE*/);
                ok = Accent(h, kind == GlassBlur ? 3 /*ACCENT_ENABLE_BLURBEHIND*/ : 0);
                if (kind == GlassOff) ok = true;
            }
            var m = kind == GlassOff || !ok ? new MARGINS() : new MARGINS { L = -1, R = -1, T = -1, B = -1 };
            int hr = DwmExtendFrameIntoClientArea(h, ref m);
            return hr == 0 && ok && kind != GlassOff;
        }
        catch (Exception) { return false; }
    }

    static bool Accent(IntPtr h, int state)
    {
        var a = new ACCENT { State = state };
        IntPtr mem = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(ACCENT)));
        try
        {
            Marshal.StructureToPtr(a, mem, false);
            var d = new WCADATA { Attribute = 19 /*WCA_ACCENT_POLICY*/, Data = mem, Size = Marshal.SizeOf(typeof(ACCENT)) };
            return SetWindowCompositionAttribute(h, ref d) != 0;
        }
        catch (Exception) { return false; }
        finally { Marshal.FreeHGlobal(mem); }
    }

    /// The left band (px) where the backdrop may show (0 = none).
    public static void Extend(IntPtr h, int left)
    {
        var m = new MARGINS { L = Math.Max(0, left) };
        try { DwmExtendFrameIntoClientArea(h, ref m); } catch (Exception fx) { Fault.Note("dwm frame", fx); }
    }

    // ------------------------------------------------------------------ work area (maximised windows)
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
    [StructLayout(LayoutKind.Sequential)] struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public IntPtr lParam; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

    /// Where a maximised window's client goes, given the window rect Windows proposes (WM_NCCALCSIZE
    /// rgrc[0]): the work area of the monitor that rect is on (maximising onto another monitor lands
    /// there), one pixel short on each edge of that monitor where an auto-hiding taskbar / app bar
    /// waits, so it can still come up. False if it can't be read.
    public static bool MaximizedRect(RECT proposed, out RECT r)
    {
        r = new RECT();
        try
        {
            IntPtr mon = MonitorFromRect(ref proposed, 2 /*MONITOR_DEFAULTTONEAREST*/);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref mi)) return false;
            r = mi.rcWork;
            for (uint edge = 0; edge < 4; edge++)        // ABE_LEFT, TOP, RIGHT, BOTTOM
            {
                bool flush = edge == 0 ? r.Left == mi.rcMonitor.Left : edge == 1 ? r.Top == mi.rcMonitor.Top
                           : edge == 2 ? r.Right == mi.rcMonitor.Right : r.Bottom == mi.rcMonitor.Bottom;
                if (!flush || !AutoHideBarOn(edge, mi.rcMonitor)) continue;
                if (edge == 0) r.Left += 1; else if (edge == 1) r.Top += 1; else if (edge == 2) r.Right -= 1; else r.Bottom -= 1;
            }
            return true;
        }
        catch (Exception) { return false; }
    }

    /// An auto-hide app bar (the taskbar) waits on that edge of that monitor (ABM_GETAUTOHIDEBAREX).
    static bool AutoHideBarOn(uint edge, RECT monitor)
    {
        var abd = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), uEdge = edge, rc = monitor };
        return SHAppBarMessage(0x0000000B /*ABM_GETAUTOHIDEBAREX*/, ref abd) != IntPtr.Zero;
    }

    // ------------------------------------------------------------------ window buttons
    // Minimise, zoom, close at the right end of the top bar, in Windows' order (12-05, H9: no traffic
    // lights on the left). Round glass buttons; the one under the pointer lights up (close: red).
    // Indices are the window's own: 0 close, 1 minimise, 2 zoom.
    public const float BtnD = 28, BtnStep = 34, BtnRight = 15;

    // from the right edge: close, zoom, minimise
    static int Slot(int i) { return i == 0 ? 0 : i == 2 ? 1 : 2; }

    /// Centre of button i in a bar w x h px at scale s.
    public static PointF ButtonCentre(int i, int w, int h, float s)
    {
        return new PointF(w - (BtnRight + BtnD / 2f + Slot(i) * BtnStep) * s, h / 2f);
    }

    /// The button at p (0 close, 1 minimise, 2 zoom), or -1. Each owns a BtnStep-wide column of the
    /// bar's middle, so there is no dead gap between two buttons.
    public static int ButtonAt(Point p, int w, int h, float s)
    {
        float half = BtnStep * s / 2f, tall = (BtnD / 2f + 5) * s;
        for (int i = 0; i < 3; i++)
        {
            var c = ButtonCentre(i, w, h, s);
            if (Math.Abs(p.X - c.X) <= half && Math.Abs(p.Y - c.Y) <= tall) return i;
        }
        return -1;
    }

    /// The area of the three buttons (hover polling, hit tests).
    public static Rectangle ButtonsGroup(int w, int h, float s)
    {
        var first = ButtonCentre(1, w, h, s);
        var last = ButtonCentre(0, w, h, s);
        float half = BtnStep * s / 2f, tall = (BtnD / 2f + 5) * s;
        return Rectangle.Round(RectangleF.FromLTRB(first.X - half, first.Y - tall, last.X + half, last.Y + tall));
    }

    static readonly Color CloseRed = Color.FromArgb(232, 60, 64);

    /// The three buttons. active: the window is active (quieter glyphs when not); hot / down: the
    /// button under the pointer / held (-1 = none); maximized: the zoom button shows "restore".
    public static void Buttons(Graphics g, int w, int h, float s, bool active, int hot, int down, bool maximized)
    {
        var oldS = g.SmoothingMode;
        var oldP = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float d = BtnD * s;
        for (int i = 0; i < 3; i++)
        {
            var c = ButtonCentre(i, w, h, s);
            var r = new RectangleF(c.X - d / 2, c.Y - d / 2, d, d);
            bool isHot = hot == i, isDown = down == i;
            // a bead of glass: nearly clear at rest, lit under the pointer
            Color fill = i == 0 && (isHot || isDown) ? (isDown ? Theme.Mix(CloseRed, Color.Black, 0.18f) : CloseRed)
                       : Color.FromArgb(isDown ? 62 : isHot ? 42 : 18, 255, 255, 255);
            using (var b = new SolidBrush(fill)) g.FillEllipse(b, r);
            using (var lg = new LinearGradientBrush(RectangleF.Inflate(r, 1, 1), Color.FromArgb(isHot || isDown ? 96 : 54, 255, 255, 255), Color.FromArgb(isHot || isDown ? 26 : 12, 255, 255, 255), 70f))
            using (var pen = new Pen(lg, Math.Max(1f, s)))
                g.DrawEllipse(pen, RectangleF.Inflate(r, -0.5f * s, -0.5f * s));
            Color ink = i == 0 && (isHot || isDown) ? Color.White : isHot || isDown ? Theme.Mac.Label : active ? Theme.Mac.Label2 : Theme.Mac.Label3;
            using (var pen = new Pen(ink, 1.35f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                float a = 4.1f * s;
                if (i == 0)
                {
                    g.DrawLine(pen, c.X - a, c.Y - a, c.X + a, c.Y + a);
                    g.DrawLine(pen, c.X - a, c.Y + a, c.X + a, c.Y - a);
                }
                else if (i == 1) g.DrawLine(pen, c.X - 4.6f * s, c.Y, c.X + 4.6f * s, c.Y);
                else if (!maximized)
                    g.DrawRectangle(pen, c.X - 4.2f * s, c.Y - 4.2f * s, 8.4f * s, 8.4f * s);
                else
                {
                    // restore: a small pane with the corner of another behind it
                    float q = 7.2f * s, o = 2.2f * s;
                    using (var p = Glass.Squircle(new RectangleF(c.X - q / 2 - o / 2, c.Y - q / 2 + o / 2, q, q), 1.9f * s)) g.DrawPath(pen, p);
                    g.DrawLines(pen, new[] { new PointF(c.X - q / 2 + o / 2 + 1.2f * s, c.Y - q / 2 - o / 2), new PointF(c.X + q / 2 + o / 2 - 1.4f * s, c.Y - q / 2 - o / 2),
                                             new PointF(c.X + q / 2 + o / 2, c.Y - q / 2 - o / 2 + 1.4f * s), new PointF(c.X + q / 2 + o / 2, c.Y + q / 2 - o / 2 - 1.2f * s) });
                }
            }
        }
        g.SmoothingMode = oldS;
        g.PixelOffsetMode = oldP;
    }
}

/// A premultiplied 32-bit DIB for alpha-correct painting: Begin gives a GDI+ Graphics over it
/// (cleared to transparent), End copies it (alpha included) to the control with BitBlt. Grows, never
/// shrinks; one shared instance serves the UI thread (paints don't nest).
sealed class MacDib : IDisposable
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
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();

    public static readonly MacDib Shared = new MacDib();

    IntPtr dc, hbmp, oldBmp, bits;
    int capW, capH, curW, curH;
    Bitmap img;

    /// A Graphics over a w x h transparent area (premultiplied ARGB). Dispose it via End.
    public Graphics Begin(int w, int h)
    {
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        if (img == null || w > capW || h > capH) Alloc(Math.Max(w, capW), Math.Max(h, capH));
        curW = w;
        curH = h;
        var g = Graphics.FromImage(img);
        g.SetClip(new Rectangle(0, 0, w, h));
        g.CompositingMode = CompositingMode.SourceCopy;
        using (var clear = new SolidBrush(Color.Transparent)) g.FillRectangle(clear, 0, 0, w, h);
        g.CompositingMode = CompositingMode.SourceOver;
        return g;
    }

    /// Finishes painting and copies the area to target's device context at (0, 0).
    public void End(Graphics g, Graphics target)
    {
        g.Dispose();
        try { GdiFlush(); } catch (Exception fx) { Fault.Note("gdi flush", fx); }
        IntPtr hdc = target.GetHdc();
        try { BitBlt(hdc, 0, 0, curW, curH, dc, 0, 0, 0x00CC0020 /*SRCCOPY*/); }
        finally { target.ReleaseHdc(hdc); }
    }

    /// The same, to (x, y) of target's device context.
    public void End(Graphics g, Graphics target, int x, int y)
    {
        g.Dispose();
        try { GdiFlush(); } catch (Exception fx) { Fault.Note("gdi flush", fx); }
        IntPtr hdc = target.GetHdc();
        try { BitBlt(hdc, x, y, curW, curH, dc, 0, 0, 0x00CC0020 /*SRCCOPY*/); }
        finally { target.ReleaseHdc(hdc); }
    }

    // ---- raw use (MacGlassText, MacAlpha.Opaque)
    [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr hdc, int x, int y, int w, int h, uint rop);

    /// A w x h area, all black with alpha 0; its device context, for GDI to draw on.
    public IntPtr Black(int w, int h)
    {
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        if (img == null || w > capW || h > capH) Alloc(Math.Max(w, capW), Math.Max(h, capH));
        curW = w;
        curH = h;
        PatBlt(dc, 0, 0, w, h, 0x00000042 /*BLACKNESS*/);
        return dc;
    }

    /// A w x h area with every pixel = argb.
    public void Solid(int w, int h, int argb)
    {
        Black(w, h);
        Flush();
        var line = new int[w];
        for (int i = 0; i < w; i++) line[i] = argb;
        for (int y = 0; y < h; y++) Marshal.Copy(line, 0, Row(y), w);
    }

    /// dst |= src's pixels (w x h at x, y of a device context).
    public static void Or(IntPtr hdc, int x, int y, int w, int h, MacDib src)
    {
        BitBlt(hdc, x, y, w, h, src.dc, 0, 0, 0x00EE0086 /*SRCPAINT*/);
    }

    public void Flush() { try { GdiFlush(); } catch (Exception fx) { Fault.Note("gdi flush", fx); } }
    /// The first pixel of row y.
    public IntPtr Row(int y) { return bits + y * capW * 4; }
    /// The area as a picture (premultiplied ARGB), top-left at (0, 0).
    public Bitmap Image { get { return img; } }

    /// QA: the premultiplied pixel at (x, y) of the last painting.
    internal int PixelAt(int x, int y) { return x < 0 || y < 0 || x >= curW || y >= curH ? 0 : Marshal.ReadInt32(bits, (y * capW + x) * 4); }

    void Alloc(int w, int h)
    {
        Free();
        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        dc = CreateCompatibleDC(IntPtr.Zero);
        hbmp = CreateDIBSection(dc, ref bi, 0 /*DIB_RGB_COLORS*/, out bits, IntPtr.Zero, 0);
        if (hbmp == IntPtr.Zero || bits == IntPtr.Zero) { DeleteDC(dc); dc = IntPtr.Zero; throw new OutOfMemoryException("DIB " + w + "x" + h); }
        oldBmp = SelectObject(dc, hbmp);
        img = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
        capW = w;
        capH = h;
    }

    void Free()
    {
        if (img != null) { img.Dispose(); img = null; }
        if (dc != IntPtr.Zero) { SelectObject(dc, oldBmp); DeleteDC(dc); dc = IntPtr.Zero; }
        if (hbmp != IntPtr.Zero) { DeleteObject(hbmp); hbmp = IntPtr.Zero; }
        bits = IntPtr.Zero;
        capW = capH = 0;
    }

    public void Dispose() { Free(); }
}
