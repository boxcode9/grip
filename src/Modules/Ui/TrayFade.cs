// Grip - the tray icon cross-fades (~180 ms) when the mode colour, pause state or pad dot changes,
// instead of snapping. Instant when Windows' "Animation effects" is off. UI THREAD ONLY.
// The art is TrayArt.TrayBitmap: the Apple menu-bar style template octopus (or the classic one).
// Owns every bitmap and icon it makes: each frame's Icon is disposed when the next one replaces it.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class TrayFade
{
    const int Ms = 180;
    static Timer timer;
    static NotifyIcon tray;
    static Bitmap from, to;      // fade endpoints (owned)
    static Bitmap shown;         // the frame on screen now (owned)
    static Icon current;         // the Icon made from `shown` (owned)
    static string key;
    static int start;

    /// Show the octo for this mode colour (eyes closed when sleep; pad dot unless Color.Empty).
    public static void Set(NotifyIcon icon, Color tint, bool sleep, Color dot)
    {
        int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
        bool light = TrayArt.TemplateIcon && TrayArt.LightTaskbar();          // template ink follows the taskbar
        string k = size + "|" + tint.ToArgb() + "|" + sleep + "|" + dot.ToArgb() + "|" + light;
        if (k == key && ReferenceEquals(icon, tray)) return;                 // nothing changed
        key = k;
        tray = icon;
        var next = TrayArt.TrayBitmap(size, tint, sleep, dot);
        if (timer != null) timer.Stop();                                     // a new change cancels a fade in flight
        bool animate = shown != null && shown.Width == size && shown.Height == size && Theme.AnimationsOnCached;
        if (!animate)
        {
            Release(ref from);
            Release(ref to);
            Show(next);
            return;
        }
        var begin = (Bitmap)shown.Clone();                                   // start from what's visible (even mid-fade)
        Release(ref from);
        Release(ref to);
        from = begin;
        to = next;
        start = Environment.TickCount;
        if (timer == null)
        {
            timer = new Timer();
            timer.Interval = 30;
            timer.Tick += delegate { Tick(); };
        }
        timer.Start();
    }

    static void Tick()
    {
        if (from == null || to == null) { timer.Stop(); return; }
        float t = Math.Min(1f, unchecked(Environment.TickCount - start) / (float)Ms);
        if (t >= 1f)
        {
            timer.Stop();
            Show((Bitmap)to.Clone());
            Release(ref from);
            Release(ref to);
            return;
        }
        Show(Lerp(from, to, Theme.EaseInOutCubic(t)));
    }

    /// Takes ownership of frame.
    static void Show(Bitmap frame)
    {
        IntPtr h = frame.GetHicon();
        Icon ic;
        try { using (var tmp = Icon.FromHandle(h)) ic = (Icon)tmp.Clone(); }
        finally { Native.DestroyIcon(h); }
        if (tray != null) tray.Icon = ic;
        if (current != null) current.Dispose();
        current = ic;
        if (shown != null && !ReferenceEquals(shown, frame)) shown.Dispose();
        shown = frame;
    }

    /// Per-pixel blend of two same-size 32-bit images.
    static Bitmap Lerp(Bitmap a, Bitmap b, float t)
    {
        int w = a.Width, h = a.Height, n = w * h;
        var result = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, w, h);
        var da = a.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var db = b.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var dr = result.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pa = new int[n];
            var pb = new int[n];
            var pr = new int[n];
            Marshal.Copy(da.Scan0, pa, 0, n);          // 32 bpp: stride is exactly w * 4
            Marshal.Copy(db.Scan0, pb, 0, n);
            for (int i = 0; i < n; i++) pr[i] = Mix(pa[i], pb[i], t);
            Marshal.Copy(pr, 0, dr.Scan0, n);
        }
        finally
        {
            a.UnlockBits(da);
            b.UnlockBits(db);
            result.UnlockBits(dr);
        }
        return result;
    }

    /// Blend two ARGB pixels in premultiplied space, so transparent pixels (stored as white) don't tint the edges.
    static int Mix(int x, int y, float t)
    {
        float ax = (x >> 24) & 255, ay = (y >> 24) & 255;
        float a = ax + (ay - ax) * t;                              // 0..255
        if (a < 1f) return 0;
        int r = Straight(((x >> 16) & 255) * ax * (1 - t) + ((y >> 16) & 255) * ay * t, a);
        int g = Straight(((x >> 8) & 255) * ax * (1 - t) + ((y >> 8) & 255) * ay * t, a);
        int b = Straight((x & 255) * ax * (1 - t) + (y & 255) * ay * t, a);
        return ((int)(a + 0.5f) << 24) | (r << 16) | (g << 8) | b;
    }

    /// premultiplied (colour x alpha) sum back to a straight colour channel
    static int Straight(float premultiplied, float a)
    {
        int v = (int)(premultiplied / a + 0.5f);
        return v < 0 ? 0 : v > 255 ? 255 : v;
    }

    static void Release(ref Bitmap b)
    {
        if (b != null) b.Dispose();
        b = null;
    }

    /// App exit: stop the timer and free every bitmap / icon.
    public static void Dispose()
    {
        if (timer != null) { timer.Stop(); timer.Dispose(); timer = null; }
        Release(ref from);
        Release(ref to);
        Release(ref shown);
        if (current != null) { current.Dispose(); current = null; }
        tray = null;
        key = null;
    }
}
