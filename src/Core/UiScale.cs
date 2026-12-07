// Octo - how big the overlays (keyboard, quick menu, pointer ring, popups) are on a given screen.
// Rule: follow that screen's Windows scaling (so a phone or tablet stream, which Windows scales
// up, gets big readable overlays), times the user's "overlay size", and always FIT the screen.
// The designs are drawn at 100 % scaling on H9's 27-inch 1440p screen (scale 1.0 there).
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class UiScale
{
    /// [general] ui_scale: the user's multiplier (0.5 .. 3).
    public static volatile float User = 1f;

    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Native.POINT p, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint dpiX, out uint dpiY);

    /// Windows scaling of the screen containing p (1.0 = 100 %).
    public static float DpiAt(Point p)
    {
        try
        {
            IntPtr mon = MonitorFromPoint(new Native.POINT { X = p.X, Y = p.Y }, 2 /*NEAREST*/);
            uint dx, dy;
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0 /*EFFECTIVE*/, out dx, out dy) == 0 && dx > 0) return dx / 96f;
        }
        catch (Exception fx) { Fault.Note("dpi", fx); }
        return 1f;
    }

    /// Scale for an overlay designed at logicalW x logicalH, shown on the screen containing p:
    /// screen scaling x user size x extra, but never bigger than `fit` of the working area.
    public static float For(Point p, float logicalW, float logicalH, float fit, float extra)
    {
        var wa = Screen.FromPoint(p).WorkingArea;
        return Fit(DpiAt(p) * User * extra, wa.Width, wa.Height, logicalW, logicalH, fit);
    }

    /// Pure maths (self-tested): wanted scale, clamped so the overlay fits, and never microscopic.
    public static float Fit(float want, int screenW, int screenH, float logicalW, float logicalH, float fit)
    {
        float maxK = Math.Min(screenW * fit / logicalW, screenH * fit / logicalH);
        float k = Math.Min(want, maxK);
        return Math.Max(0.35f, k);
    }

    public static Point Cursor { get { return System.Windows.Forms.Cursor.Position; } }
}
