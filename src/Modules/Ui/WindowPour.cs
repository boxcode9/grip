// Grip - a top-level window that pours open and drains shut (LiquidGhost). The window is cloaked
// (DWM: there, laid out, painted, taking input - but not shown) while the ghost plays its opening,
// and again as soon as the ghost of its closing is up, so Windows never shows a frame of its own
// open / close animation in between.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class WindowPour
{
    /// The corner radius of a Windows 11 window, and the pane its pour starts from (logical px, share
    /// of its size, px lower).
    internal const float Corner = 8, DropCorner = 26, DropShrink = 0.90f, DropRise = 14;
    /// Diagnostics: how the last picture was taken ("surface" / "print"), and the UI thread's cost (ms)
    /// of starting the last pour.
    internal static string LastPicture = "";
    internal static double LastOpenMs;

    public static bool Cloak(IntPtr h, bool on) { return MacChrome.SetAttr(h, 13 /*DWMWA_CLOAK*/, on ? 1 : 0) == 0; }

    internal static RectangleF Drop(Rectangle at, float k) { return Liquid.PaneOf(at, DropShrink, DropRise * k); }

    /// The window as it is drawn right now. Its surface is read directly (it is there while the
    /// window is cloaked or covered); if that gives nothing, the window prints itself.
    internal static Bitmap Picture(Form f)
    {
        int w = f.Width, h = f.Height;
        if (w <= 0 || h <= 0 || !f.IsHandleCreated) return null;
        var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        try
        {
            if (Surface(f.Handle, b)) { LastPicture = "surface"; return b; }
            f.DrawToBitmap(b, new Rectangle(0, 0, w, h));
            LastPicture = "print";
            return b;
        }
        catch (Exception) { b.Dispose(); throw; }
    }

    /// Copies the window's surface into b. False: Windows refused, or it came back blank.
    internal static bool Surface(IntPtr hwnd, Bitmap b)
    {
        IntPtr src = GetWindowDC(hwnd);
        if (src == IntPtr.Zero) return false;
        bool ok;
        try
        {
            using (var g = Graphics.FromImage(b))
            {
                IntPtr dst = g.GetHdc();
                try { ok = BitBlt(dst, 0, 0, b.Width, b.Height, src, 0, 0, 0x00CC0020 /*SRCCOPY*/); }
                finally { g.ReleaseHdc(dst); }
            }
        }
        finally { ReleaseDC(hwnd, src); }
        return ok && !Blank(b);
    }

    /// One colour everywhere (a surface that was never drawn)?
    internal static bool Blank(Bitmap b)
    {
        int first = b.GetPixel(b.Width / 2, b.Height / 2).ToArgb() & 0xFFFFFF;
        for (int i = 1; i < 24; i++)
        {
            int x = (b.Width - 1) * i / 24, y = (b.Height - 1) * ((i * 7) % 24) / 24;
            if ((b.GetPixel(x, y).ToArgb() & 0xFFFFFF) != first) return false;
        }
        return true;
    }

    /// The window was just shown, cloaked: paints it, and pours it open. `shown` is called when it is
    /// to be uncloaked (always, once: at once if there is no pour).
    public static void Open(Form f, Action shown)
    {
        bool ok = false;
        try
        {
            if (f.WindowState == FormWindowState.Normal && Liquid.On)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                f.Update();                              // drawn now, so its surface is its picture
                float k = f.DeviceDpi / 96f;
                var at = f.Bounds;
                using (var face = Picture(f))
                    ok = face != null && LiquidGhost.Open(f, at, Drop(at, k), DropCorner * k, Corner * k, k, face, false, shown, false);
                LastOpenMs = sw.Elapsed.TotalMilliseconds;
                Log.Write("app", "window pour: " + (ok ? "picture by " + LastPicture + ", " : "no ghost, ") + LastOpenMs.ToString("0") + " ms to start");
            }
        }
        catch (Exception ex) { Liquid.Trouble("window: " + ex.Message); }
        if (!ok) shown();
    }

    /// The window is about to close: its ghost drains away in its place. True = the ghost is up and
    /// the window is cloaked (it can be destroyed unseen).
    public static bool Close(Form f)
    {
        try
        {
            if (!f.IsHandleCreated || !f.Visible || f.WindowState != FormWindowState.Normal) return false;
            if (LiquidGhost.Reverse(f)) return true;     // still pouring in (and still cloaked): the pour turns round
            if (!Liquid.On) return false;
            float k = f.DeviceDpi / 96f;
            var at = f.Bounds;
            using (var face = Picture(f))
            {
                if (face == null || !LiquidGhost.Close(f, at, Corner * k, k, face, Drop(at, k), DropCorner * k)) return false;
            }
            Cloak(f.Handle, true);
            return true;
        }
        catch (Exception ex) { Liquid.Trouble("window: " + ex.Message); return false; }
    }

    [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
}
