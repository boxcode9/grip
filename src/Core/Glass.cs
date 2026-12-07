// Grip - frosted glass for the overlays, done in GDI+ (Apple-style material).
// When an overlay opens (while it is still hidden) the screen behind it is snapshotted at 1/4 size,
// blurred and saturated, then drawn under every glass piece with a grey tint, a faint top sheen
// and a rim that is brighter at the top-left. The snapshot doesn't update live (that needs a
// Windows.UI.Composition rewrite), and the overlay is never hidden from screen capture: that would
// also hide it from the Rubylight stream.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

/// A blurred, saturated, shrunken copy of a screen area, taken when an overlay opens.
sealed class GlassSource : IDisposable
{
    public readonly Rectangle Area;      // the captured screen area, in screen pixels
    public readonly int Div;             // shrink factor of the stored copy
    readonly int w, h;
    readonly int[] px;                   // blurred + saturated copy, ARGB, w x h

    GlassSource(int[] shot, int sw, int sh, Rectangle area, int div, float blurPx) : this(shot, sw, sh, area, div, blurPx, null) { }

    /// cover: an earlier snapshot taken before something now on screen (e.g. a parent menu) appeared;
    /// where it reaches, its pixels stand in for the fresh grab (before the blur, so nothing of what
    /// appeared bleeds across the seam, and after it, so the two match).
    GlassSource(int[] shot, int sw, int sh, Rectangle area, int div, float blurPx, GlassSource cover)
    {
        Area = area;
        Div = div;
        w = sw;
        h = sh;
        px = shot;
        if (cover != null) Patch(cover);
        Glass.Blur(px, w, h, blurPx * Glass.BlurScale / div);
        Glass.Saturate(px, 1.25f);
        if (cover != null) Patch(cover);
    }

    void Patch(GlassSource cover)
    {
        var c = Rectangle.Intersect(cover.Area, Area);
        if (c.IsEmpty) return;
        for (int y = 0; y < h; y++)
        {
            float Y = Area.Y + (y + 0.5f) * Div;
            if (Y < c.Top || Y >= c.Bottom) continue;
            for (int x = 0; x < w; x++)
            {
                float X = Area.X + (x + 0.5f) * Div;
                if (X < c.Left || X >= c.Right) continue;
                px[y * w + x] = cover.PixelAt(X, Y);
            }
        }
    }

    /// The stored (blurred) colour at a screen point, nearest pixel.
    public int PixelAt(float sx, float sy)
    {
        int x = Clamp((int)((sx - Area.X) / Div), 0, w - 1), y = Clamp((int)((sy - Area.Y) / Div), 0, h - 1);
        return px[y * w + x];
    }

    /// Snapshot of a screen area. Call while the overlay is hidden. blurPx: blur (Gaussian sigma)
    /// in screen pixels. Null if the screen can't be read.
    public static GlassSource FromScreen(Rectangle area, float blurPx) { return FromScreen(area, blurPx, 1); }

    /// The same, stored at least minDiv times smaller (faster; for big areas under frosty glass).
    public static GlassSource FromScreen(Rectangle area, float blurPx, int minDiv) { return FromScreen(area, blurPx, minDiv, null); }

    /// The same, with cover's pixels wherever it reaches (see the constructor): a submenu's own grab
    /// must not pick up its parent menu, which is on screen by then.
    public static GlassSource FromScreen(Rectangle area, float blurPx, int minDiv, GlassSource cover)
    {
        try
        {
            int div = Math.Max(Math.Max(1, minDiv), DivFor(blurPx));
            int sw, sh;
            int[] shot = Glass.GrabPixels(area, div, out sw, out sh);
            return shot == null ? null : new GlassSource(shot, sw, sh, area, div, blurPx, cover);
        }
        catch (Exception ex) { Log.Write("app", "glass snapshot failed: " + ex.Message); return null; }
    }

    /// The same from a picture standing in for the screen (--render previews); area = where it sits.
    public static GlassSource FromImage(Bitmap full, Rectangle area, float blurPx)
    {
        int div = DivFor(blurPx);
        int sw = Math.Max(1, full.Width / div), sh = Math.Max(1, full.Height / div);
        using (var shot = new Bitmap(sw, sh, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(shot))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(full, new Rectangle(0, 0, sw, sh));
            }
            return new GlassSource(Glass.Pixels(shot, PixelFormat.Format32bppArgb), sw, sh, area, div, blurPx);
        }
    }

    /// Shrink factor of the snapshot: frosty glass hides detail anyway (1/4 size, fast); clear glass
    /// shows the backdrop nearly sharp, so it keeps more pixels.
    static int DivFor(float blurPx)
    {
        float s = blurPx * Glass.BlurScale;
        return s >= 9 ? 4 : s >= 4.5f ? 3 : 2;
    }

    /// The blurred backdrop under a window at win (screen pixels), window-sized. Plain bilinear
    /// upscaling in fixed point (GDI+'s scaled DrawImage is 3x slower at phone size).
    public Bitmap Under(Rectangle win)
    {
        int W = Math.Max(1, win.Width), Hh = Math.Max(1, win.Height);
        double step = 1.0 / Div;
        double ox = (win.X - Area.X) * step + 0.5 * step - 0.5, oy = (win.Y - Area.Y) * step + 0.5 * step - 0.5;
        var x0 = new int[W];
        var x1 = new int[W];
        var fx = new uint[W];
        for (int x = 0; x < W; x++)
        {
            double u = ox + x * step;
            int i = (int)Math.Floor(u);
            fx[x] = (uint)((u - i) * 256);
            x0[x] = Math.Max(0, Math.Min(w - 1, i));
            x1[x] = Math.Max(0, Math.Min(w - 1, i + 1));
        }
        int r0 = (int)Math.Floor(oy), r1 = (int)Math.Floor(oy + (Hh - 1) * step) + 1, rows = r1 - r0 + 1;
        var hrow = new int[rows * W];                       // source rows, widened to the window width
        for (int r = 0; r < rows; r++)
        {
            int sr = Math.Max(0, Math.Min(h - 1, r0 + r)) * w, o = r * W;
            for (int x = 0; x < W; x++) hrow[o + x] = (int)Lerp((uint)px[sr + x0[x]], (uint)px[sr + x1[x]], fx[x]);
        }
        var outPx = new int[W * Hh];
        for (int y = 0; y < Hh; y++)
        {
            double v = oy + y * step;
            int j = (int)Math.Floor(v);
            uint f = (uint)((v - j) * 256);
            int a = (j - r0) * W, b = Math.Min(rows - 1, j - r0 + 1) * W, o = y * W;
            for (int x = 0; x < W; x++) outPx[o + x] = (int)Lerp((uint)hrow[a + x], (uint)hrow[b + x], f);
        }
        var bmp = new Bitmap(W, Hh, PixelFormat.Format32bppPArgb);
        Glass.Store(bmp, outPx, PixelFormat.Format32bppPArgb);
        return bmp;
    }

    /// a..b by f/256, two channels at a time.
    static uint Lerp(uint a, uint b, uint f)
    {
        uint g = 256 - f;
        uint rb = (((a & 0x00FF00FFu) * g + (b & 0x00FF00FFu) * f) >> 8) & 0x00FF00FFu;
        uint ag = (((a >> 8) & 0x00FF00FFu) * g + ((b >> 8) & 0x00FF00FFu) * f) & 0xFF00FF00u;
        return rb | ag;
    }

    /// Average brightness 0..1 of the backdrop inside r (screen pixels).
    public float Lum(RectangleF r)
    {
        int x0 = Clamp((int)((r.Left - Area.X) / Div), 0, w - 1), y0 = Clamp((int)((r.Top - Area.Y) / Div), 0, h - 1);
        int x1 = Clamp((int)Math.Ceiling((r.Right - Area.X) / Div), x0 + 1, w), y1 = Clamp((int)Math.Ceiling((r.Bottom - Area.Y) / Div), y0 + 1, h);
        double sum = 0;
        int n = 0;
        for (int y = y0; y < y1; y += 2)
            for (int x = x0; x < x1; x += 2)
            {
                int c = px[y * w + x];
                sum += 0.2126 * ((c >> 16) & 255) + 0.7152 * ((c >> 8) & 255) + 0.0722 * (c & 255);
                n++;
            }
        return n == 0 ? 0.5f : (float)(sum / n / 255);
    }

    static int Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }

    public void Dispose() { }
}

/// How a Liquid Glass piece looks. Sizes are logical px (times k when drawn). Defaults = regular glass.
sealed class LiquidOptions
{
    public float Bezel = 14;          // width of the curved edge band where the backdrop bends (lensing)
    public float Refract = 10;        // how far the backdrop shifts at the very edge, before the bezel ends
    public float TintScale = 1;       // x the level's tint (0 = clear lens, no dimming; 1 = regular)
    public Color Tint = Color.FromArgb(28, 28, 30);   // tint colour (dark glass); alpha comes from Level
    public float Magnify = 1;         // >1 enlarges the backdrop inside the piece around its centre (lens)
    public float Rim = 1;             // x the specular rim light (top-left light), 0 = none
    public float Sheen = 1;           // x the faint top sheen
    public static readonly LiquidOptions Regular = new LiquidOptions();
}

static class Glass
{
    // ------------------------------------------------------------------ Liquid Glass settings
    // [general] glass = 0..100 (0 = clear, most see-through .. 100 = tinted, most solid), Apple's
    // Clear / Tinted choice as a slider. glass_follow_windows: Windows "Transparency effects" off =
    // Solid (no backdrop at all; Apple's Reduce Transparency). Level and Solid are read by every
    // surface when it draws; Version changes whenever either does, so put it in cache keys.
    public const int DefaultLevel = 35;
    static float level = DefaultLevel / 100f;
    static bool solid;
    static int frostPct = -1;                 // [general] frost = auto | 0..100
    static int version;

    /// 0 = clear .. 1 = tinted.
    public static float Level { get { return level; } }
    /// How frosted the backdrop is behind glass, 0 = nearly sharp .. 1 = heavily blurred. Its own
    /// slider ([general] frost); on Auto it follows Level, as it always did.
    public static float Frost { get { return frostPct < 0 ? level : frostPct / 100f; } }
    /// The frost setting itself: -1 = Auto, else 0..100.
    public static int FrostPct { get { return frostPct; } }
    /// "auto" (or anything that is not a number) = -1, else 0..100.
    public static int ParseFrost(string s)
    {
        int v;
        if (s == null || !int.TryParse(s.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out v)) return -1;
        return Math.Max(0, Math.Min(100, v));
    }
    public static string FrostText(int pct) { return pct < 0 ? "auto" : pct.ToString(System.Globalization.CultureInfo.InvariantCulture); }
    /// True when glass must be drawn solid (Windows transparency effects are off and followed).
    public static bool Solid { get { return solid; } }
    /// Bumped on every change of Level / Solid (cache keys).
    public static int Version { get { return version; } }
    /// Raised after Configure changed something (surfaces redraw). Always on the UI thread once
    /// BindUi ran (Configure from any other thread is posted there).
    public static event Action Changed;

    static System.Threading.SynchronizationContext ui;
    static int lastPct = DefaultLevel;
    static bool lastFollow = true;

    /// Call on the UI thread, before anything can change glass from another thread (the GPU warm-up
    /// ends with a Refresh). Safe before the first window exists, and to call again.
    public static void BindUi()
    {
        if (System.Threading.SynchronizationContext.Current == null)
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Forms.WindowsFormsSynchronizationContext());
        ui = System.Threading.SynchronizationContext.Current;
    }

    /// From the ini (Program.LoadSettings, on every reload). levelPct 0..100.
    public static void Configure(int levelPct, bool followWindows) { Configure(levelPct, followWindows, frostPct); }

    /// The same with the frost setting (-1 = Auto, else 0..100).
    public static void Configure(int levelPct, bool followWindows, int frost)
    {
        lastPct = levelPct;
        lastFollow = followWindows;
        float l = Math.Max(0, Math.Min(100, levelPct)) / 100f;
        bool s = followWindows && !WindowsTransparencyOn();
        frost = frost < 0 ? -1 : Math.Min(100, frost);
        if (Math.Abs(l - level) < 0.001f && s == solid && frost == frostPct) return;
        level = l;
        solid = s;
        frostPct = frost;
        version++;
        var ctx = ui;
        if (ctx != null && System.Threading.SynchronizationContext.Current != ctx) ctx.Post(delegate { RaiseChanged(); }, null);
        else RaiseChanged();
    }

    /// Something outside Level / Solid / Frost changed how glass is drawn (the GPU engine came up or
    /// went away): every surface redraws.
    public static void Refresh()
    {
        version++;
        var ctx = ui;
        if (ctx != null && System.Threading.SynchronizationContext.Current != ctx) ctx.Post(delegate { RaiseChanged(); }, null);
        else RaiseChanged();
    }

    /// Again with the last values: Windows' transparency setting may have changed.
    public static void Reconfigure() { Configure(lastPct, lastFollow); }

    static void RaiseChanged()
    {
        var h = Changed;
        if (h == null) return;
        foreach (Action a in h.GetInvocationList())
            try { a(); } catch (Exception ex) { Log.Write("app", "glass change: " + ex.Message); }
    }

    /// Windows Settings > Personalisation > Colours > Transparency effects.
    public static bool WindowsTransparencyOn()
    {
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("EnableTransparency");
                return !(v is int) || (int)v != 0;
            }
        }
        catch (Exception) { return true; }
    }

    static float Mix(float a, float b, float t) { return a + (b - a) * t; }

    /// Dark tint over the blur: darker over bright backdrops so white text stays readable, and
    /// from clear (Level 0) to tinted (Level 1).
    public static float TintAlpha(float lum)
    {
        if (solid) return 0.96f;
        lum = Math.Max(0, Math.Min(1, lum));
        return Math.Min(0.94f, Mix(0.22f, 0.80f, level) + Mix(0.40f, 0.12f, level) * lum);
    }

    /// x the snapshot blur: sharp at Frost 0, heavy at Frost 1 (Frost follows Level on Auto: clear
    /// glass is sharper, tinted glass frostier).
    public static float BlurScale { get { return Mix(0.12f, 1.15f, Frost); } }

    // ------------------------------------------------------------------ screen snapshot
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);

    /// The screen area shrunk by div (HALFTONE averages the pixels, so it is already smooth). Null on failure.
    public static Bitmap Grab(Rectangle area, int div) { return Grab(area, div, false); }

    /// layered: include layered windows (CAPTUREBLT), e.g. to screenshot an overlay.
    public static Bitmap Grab(Rectangle area, int div, bool layered)
    {
        int sw = Math.Max(1, area.Width / div), sh = Math.Max(1, area.Height / div);
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = CreateCompatibleBitmap(screen, sw, sh);
        IntPtr old = SelectObject(mem, hbmp);
        try
        {
            SetStretchBltMode(mem, div > 1 ? 3 /*COLORONCOLOR: fast; the blur smooths it*/ : 4 /*HALFTONE*/);
            SetBrushOrgEx(mem, 0, 0, IntPtr.Zero);
            if (!StretchBlt(mem, 0, 0, sw, sh, screen, area.X, area.Y, area.Width, area.Height, 0x00CC0020u /*SRCCOPY*/ | (layered ? 0x40000000u /*CAPTUREBLT*/ : 0u))) return null;
            SelectObject(mem, old);
            old = IntPtr.Zero;
            using (var tmp = Image.FromHbitmap(hbmp))
                return tmp.Clone(new Rectangle(0, 0, sw, sh), PixelFormat.Format32bppArgb);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            Native.DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, [Out] int[] bits, ref BITMAPINFOHEADER bi, uint usage);

    /// The screen area shrunk by div, straight into ARGB pixels (no GDI+ bitmap): opaque, w x h.
    public static int[] GrabPixels(Rectangle area, int div, out int sw, out int sh)
    {
        sw = Math.Max(1, area.Width / div);
        sh = Math.Max(1, area.Height / div);
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = CreateCompatibleBitmap(screen, sw, sh);
        IntPtr old = SelectObject(mem, hbmp);
        try
        {
            SetStretchBltMode(mem, div > 1 ? 3 /*COLORONCOLOR: fast; the blur smooths it*/ : 4 /*HALFTONE*/);
            SetBrushOrgEx(mem, 0, 0, IntPtr.Zero);
            if (!StretchBlt(mem, 0, 0, sw, sh, screen, area.X, area.Y, area.Width, area.Height, 0x00CC0020u /*SRCCOPY*/)) return null;
            SelectObject(mem, old);
            old = IntPtr.Zero;
            var bi = new BITMAPINFOHEADER { biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)), biWidth = sw, biHeight = -sh, biPlanes = 1, biBitCount = 32 };
            var px = new int[sw * sh];
            if (GetDIBits(mem, hbmp, 0, (uint)sh, px, ref bi, 0 /*DIB_RGB_COLORS*/) != sh) return null;
            for (int i = 0; i < px.Length; i++) px[i] |= unchecked((int)0xFF000000);
            return px;
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            Native.DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    // ------------------------------------------------------------------ pixels
    public static int[] Pixels(Bitmap b, PixelFormat fmt)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, fmt);
        try
        {
            var px = new int[b.Width * b.Height];
            for (int y = 0; y < b.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * b.Width, b.Width);
            return px;
        }
        finally { b.UnlockBits(d); }
    }

    public static void Store(Bitmap b, int[] px, PixelFormat fmt)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, fmt);
        try { for (int y = 0; y < b.Height; y++) Marshal.Copy(px, y * b.Width, d.Scan0 + y * d.Stride, b.Width); }
        finally { b.UnlockBits(d); }
    }

    /// Gaussian-like blur (three box passes) of all four channels. sigma: in pixels of this image.
    public static void Blur(int[] px, int w, int h, float sigma)
    {
        if (sigma < 0.5f || w < 2 || h < 2) return;
        int r = Math.Max(1, (int)Math.Round((Math.Sqrt(4.0 * sigma * sigma + 1) - 1) / 2));   // 3 passes of width 2r+1 ~ sigma
        var tmp = new int[px.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxH(px, tmp, w, h, r);
            BoxV(tmp, px, w, h, r);
        }
    }

    static void BoxH(int[] src, int[] dst, int w, int h, int r)
    {
        int win = 2 * r + 1, half = r;                  // round, don't truncate
        for (int y = 0; y < h; y++)
        {
            int row = y * w, sa = 0, sr = 0, sg = 0, sb = 0;
            for (int i = -r; i <= r; i++)
            {
                int c = src[row + Math.Min(w - 1, Math.Max(0, i))];
                sa += (c >> 24) & 255; sr += (c >> 16) & 255; sg += (c >> 8) & 255; sb += c & 255;
            }
            for (int x = 0; x < w; x++)
            {
                dst[row + x] = (((sa + half) / win) << 24) | (((sr + half) / win) << 16) | (((sg + half) / win) << 8) | ((sb + half) / win);
                int cOut = src[row + Math.Max(0, x - r)], cIn = src[row + Math.Min(w - 1, x + r + 1)];
                sa += ((cIn >> 24) & 255) - ((cOut >> 24) & 255);
                sr += ((cIn >> 16) & 255) - ((cOut >> 16) & 255);
                sg += ((cIn >> 8) & 255) - ((cOut >> 8) & 255);
                sb += (cIn & 255) - (cOut & 255);
            }
        }
    }

    static void BoxV(int[] src, int[] dst, int w, int h, int r)
    {
        int win = 2 * r + 1, half = r;                  // round, don't truncate
        for (int x = 0; x < w; x++)
        {
            int sa = 0, sr = 0, sg = 0, sb = 0;
            for (int i = -r; i <= r; i++)
            {
                int c = src[Math.Min(h - 1, Math.Max(0, i)) * w + x];
                sa += (c >> 24) & 255; sr += (c >> 16) & 255; sg += (c >> 8) & 255; sb += c & 255;
            }
            for (int y = 0; y < h; y++)
            {
                dst[y * w + x] = (((sa + half) / win) << 24) | (((sr + half) / win) << 16) | (((sg + half) / win) << 8) | ((sb + half) / win);
                int cOut = src[Math.Max(0, y - r) * w + x], cIn = src[Math.Min(h - 1, y + r + 1) * w + x];
                sa += ((cIn >> 24) & 255) - ((cOut >> 24) & 255);
                sr += ((cIn >> 16) & 255) - ((cOut >> 16) & 255);
                sg += ((cIn >> 8) & 255) - ((cOut >> 8) & 255);
                sb += (cIn & 255) - (cOut & 255);
            }
        }
    }

    /// Saturation like SVG feColorMatrix type="saturate" (alpha kept).
    public static void Saturate(int[] px, float s)
    {
        float rr = 0.213f + 0.787f * s, rg = 0.715f - 0.715f * s, rb = 0.072f - 0.072f * s;
        float gr = 0.213f - 0.213f * s, gg = 0.715f + 0.285f * s, gb = 0.072f - 0.072f * s;
        float br = 0.213f - 0.213f * s, bg = 0.715f - 0.715f * s, bb = 0.072f + 0.928f * s;
        for (int i = 0; i < px.Length; i++)
        {
            int c = px[i];
            int r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255;
            int nr = To8(rr * r + rg * g + rb * b), ng = To8(gr * r + gg * g + gb * b), nb = To8(br * r + bg * g + bb * b);
            px[i] = (c & unchecked((int)0xFF000000)) | (nr << 16) | (ng << 8) | nb;
        }
    }

    static int To8(float v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5f); }

    // ------------------------------------------------------------------ shapes
    /// Continuous-corner rounded rectangle (Apple's squircle, approximated: a longer, smoother corner ramp).
    public static GraphicsPath Squircle(RectangleF r, float rad)
    {
        float K = Math.Min(1.28f * rad, Math.Min(r.Width / 2, r.Height / 2)), c = 0.55f * rad;
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        var p = new GraphicsPath();
        p.AddLine(x + K, y, x + w - K, y);
        p.AddBezier(x + w - K, y, x + w - K + c, y, x + w, y + K - c, x + w, y + K);
        p.AddLine(x + w, y + K, x + w, y + h - K);
        p.AddBezier(x + w, y + h - K, x + w, y + h - K + c, x + w - K + c, y + h, x + w - K, y + h);
        p.AddLine(x + w - K, y + h, x + K, y + h);
        p.AddBezier(x + K, y + h, x + K - c, y + h, x, y + h - K + c, x, y + h - K);
        p.AddLine(x, y + h - K, x, y + K);
        p.AddBezier(x, y + K, x, y + K - c, x + K - c, y, x + K, y);
        p.CloseFigure();
        return p;
    }

    /// Pill: fully rounded ends.
    public static GraphicsPath Capsule(RectangleF r)
    {
        float d = Math.Min(r.Width, r.Height);
        var p = new GraphicsPath();
        if (r.Width >= r.Height)
        {
            p.AddArc(r.X, r.Y, d, d, 90, 180);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        }
        else
        {
            p.AddArc(r.X, r.Y, d, d, 180, 180);
            p.AddArc(r.X, r.Bottom - d, d, d, 0, 180);
        }
        p.CloseFigure();
        return p;
    }

    /// One glass piece (older name; same as Liquid with regular options).
    public static void Piece(Graphics g, GraphicsPath path, Bitmap backdrop, float lum, float k) { Liquid(g, path, backdrop, lum, k, null); }

    /// One Liquid Glass piece, regular options. path and backdrop share coordinates (window pixels;
    /// backdrop = GlassSource.Under(window), or null = no snapshot: solid dark glass).
    public static void Liquid(Graphics g, GraphicsPath path, Bitmap backdrop, float lum, float k) { Liquid(g, path, backdrop, lum, k, null); }

    /// One Liquid Glass piece: blurred backdrop bent at the edges (lensing), tint from Level,
    /// specular rim lit from the top-left. o = null for regular glass.
    public static void Liquid(Graphics g, GraphicsPath path, Bitmap backdrop, float lum, float k, LiquidOptions o)
    {
        if (o == null) o = LiquidOptions.Regular;
        bool flat = solid || backdrop == null;
        LiquidEngine.Draw(g, path, backdrop, lum, k, o, flat ? 0.95f : TintAlpha(lum), flat);
    }

    static int A(float v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5f); }

    // ------------------------------------------------------------------ soft shadows
    /// A blurred silhouette (drop shadow), made once and drawn many times.
    public sealed class Soft : IDisposable
    {
        public Bitmap Img;
        public RectangleF At;            // where it covers, before the drop offset

        public void Draw(Graphics g, float dx, float dy, float opacity)
        {
            if (opacity <= 0.003f) return;
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Min(1f, opacity) });
                var old = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(Img, new Rectangle((int)Math.Round(At.X + dx), (int)Math.Round(At.Y + dy), (int)Math.Round(At.Width), (int)Math.Round(At.Height)),
                            0, 0, Img.Width, Img.Height, GraphicsUnit.Pixel, ia);
                g.InterpolationMode = old;
            }
        }

        public void Dispose() { if (Img != null) Img.Dispose(); }
    }

    /// Black silhouette of path blurred by sigma (pixels), made at half size (it's soft anyway).
    public static Soft Shadow(GraphicsPath path, float sigma)
    {
        var b = path.GetBounds();
        float pad = sigma * 3 + 2;
        int ds = sigma >= 3 ? 2 : 1;
        var at = new RectangleF((float)Math.Floor(b.X - pad), (float)Math.Floor(b.Y - pad), 0, 0);
        int iw = (int)Math.Ceiling((b.Width + 2 * pad + 2) / ds), ih = (int)Math.Ceiling((b.Height + 2 * pad + 2) / ds);
        at.Width = iw * ds;
        at.Height = ih * ds;
        var img = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(img))
        using (var p = (GraphicsPath)path.Clone())
        using (var m = new Matrix())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            m.Scale(1f / ds, 1f / ds);
            m.Translate(-at.X, -at.Y);
            p.Transform(m);
            g.FillPath(Brushes.Black, p);
        }
        var px = Pixels(img, PixelFormat.Format32bppPArgb);
        Blur(px, iw, ih, sigma / ds);
        Store(img, px, PixelFormat.Format32bppPArgb);
        return new Soft { Img = img, At = at };
    }
}
