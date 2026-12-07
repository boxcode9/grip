// Octo - the Settings window's glass (12-05, after H9's first look at the GPU build: "very modern,
// the liquid glass look", not a copy of Apple's window).
// - MacAmbient: what the cards float over. Not a flat grey: soft pools of coloured light (the accent
//   blue, the logo's violet, a little teal) on the window's dark, so a see-through card has something
//   to show. It belongs to the page's content and scrolls with it. Drawn from one 1024 x 1024 tile
//   that wraps seamlessly; the tile is dithered, because a slow gradient on a dark surface would
//   otherwise show its 8-bit steps as bands.
// - MacGlassCard: a card as a pane of glass on that: a thin milky fill the light shows through, a
//   bright hairline where the top edge catches the light, a fainter one along the bottom.
// With transparency off (Glass.Solid) both fall back to the flat surfaces they replaced.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class MacAmbient
{
    // pure black behind the cards (12-06, H9 #13: "absolute black"); the cards keep Theme.Mac.Group
    internal static readonly Color SettingsMaterial = Color.FromArgb(0, 0, 0);
    public const int TileSize = 1024;
    static Bitmap tile;
    // the tile twice across (itself, then mirrored), so a fill is a few plain copies of its pixels
    static Bitmap wide;
    /// Diagnostics: false = the old way (a mirrored texture brush: 17 ms for a page at 150 %).
    internal static bool Copies = true;

    /// False = the flat window colour (transparency effects off).
    public static bool On { get { return !MacUi.Solid; } }

    struct Pool { public float X, Y, R, A; public int Cr, Cg, Cb; }
    static readonly Pool[] Pools =
    {
        new Pool { X = 150, Y = 110, R = 560, A = 0.30f, Cr = 10, Cg = 132, Cb = 255 },     // accent blue, top left
        new Pool { X = 880, Y = 470, R = 600, A = 0.26f, Cr = 139, Cg = 92, Cb = 246 },     // the logo's violet, right
        new Pool { X = 300, Y = 840, R = 520, A = 0.17f, Cr = 20, Cg = 184, Cb = 166 },     // teal, lower left
    };

    /// How far the colour has come in at column x: all of it, from the window's left edge on (it used
    /// to fade in beside the sidebar; the window is one surface now).
    /// Across, the tile does not wrap: it repeats mirrored (Fold), so a window wider than the tile
    /// carries the colour on with no seam and no dark band through the cards.
    internal static float Envelope(int x) { return 1f; }

    /// The tile column for content column x (the tile repeats mirrored across).
    internal static int Fold(int x)
    {
        int m = (x % (2 * TileSize) + 2 * TileSize) % (2 * TileSize);
        return m < TileSize ? m : 2 * TileSize - 1 - m;
    }

    /// The tile row for content row y (the tile wraps down the page).
    internal static int Wrap(int y) { return (y % TileSize + TileSize) % TileSize; }

    /// The colour of the backdrop at a point of the tile (before dithering): tests, and the tile itself.
    internal static void ColourAt(int x, int y, out float r, out float g, out float b)
    {
        Color bc = Theme.Mac.Window;
        r = bc.R; g = bc.G; b = bc.B;
        float env = Envelope(x);
        if (env <= 0) return;
        for (int i = 0; i < Pools.Length; i++)
        {
            var p = Pools[i];
            // down the page the tile wraps: the nearest copy of the pool
            float dx = Math.Abs(x - p.X), dy = Math.Abs(y - p.Y);
            if (dy > TileSize / 2f) dy = TileSize - dy;
            float d = (float)Math.Sqrt(dx * dx + dy * dy) / p.R;
            if (d >= 1) continue;
            float t = 1 - d, f = t * t * (3 - 2 * t) * p.A * env;
            r += (p.Cr - r) * f; g += (p.Cg - g) * f; b += (p.Cb - b) * f;
        }
    }

    static int[] Pixels()
    {
        var px = new int[TileSize * TileSize];
        uint seed = 0x9E3779B9;
        for (int y = 0; y < TileSize; y++)
            for (int x = 0; x < TileSize; x++)
            {
                float r, g, b;
                ColourAt(x, y, out r, out g, out b);
                // one noise value for the three channels (no colour speckle), a full step wide
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float n = (seed & 0xFFFF) / 65536f;
                int ir = (int)(r + n), ig = (int)(g + n), ib = (int)(b + n);
                px[y * TileSize + x] = unchecked((int)0xFF000000) | Math.Min(255, ir) << 16 | Math.Min(255, ig) << 8 | Math.Min(255, ib);
            }
        return px;
    }

    static Bitmap Tile()
    {
        if (tile != null) return tile;
        var bmp = new Bitmap(TileSize, TileSize, PixelFormat.Format32bppRgb);
        var px = Pixels();
        var d = bmp.LockBits(new Rectangle(0, 0, TileSize, TileSize), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try { Marshal.Copy(px, 0, d.Scan0, px.Length); } finally { bmp.UnlockBits(d); }
        tile = bmp;
        return tile;
    }

    static Bitmap Wide()
    {
        if (wide != null) return wide;
        var px = Pixels();
        var bmp = new Bitmap(2 * TileSize, TileSize, PixelFormat.Format32bppPArgb);
        var row = new int[2 * TileSize];
        var d = bmp.LockBits(new Rectangle(0, 0, 2 * TileSize, TileSize), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < TileSize; y++)
            {
                Array.Copy(px, y * TileSize, row, 0, TileSize);
                for (int x = 0; x < TileSize; x++) row[2 * TileSize - 1 - x] = px[y * TileSize + x];
                Marshal.Copy(row, 0, d.Scan0 + y * d.Stride, row.Length);
            }
        }
        finally { bmp.UnlockBits(d); }
        wide = bmp;
        return wide;
    }

    /// Fills area (g's coordinates) with the backdrop; (ox, oy) = where the content's own (0, 0) is in
    /// g's coordinates.
    public static void Paint(Graphics g, Rectangle area, int ox, int oy, Control owner = null)
    {
        if (area.Width <= 0 || area.Height <= 0 || MacAlpha.ContentOnly) return;
        if (owner != null && owner.FindForm() is SettingsWindow)
        {
            // A fixed cool charcoal backing, with shading supplied by the rounded cards.
            // No scrolling colour pools, wallpaper, alpha tint or dependency on global glass.
            var state = g.Save();
            g.CompositingMode = CompositingMode.SourceCopy;
            using (var brush = new SolidBrush(SettingsMaterial)) g.FillRectangle(brush, area);
            g.Restore(state);
            return;
        }
        if (MacAlpha.Now && !MacUi.Solid)
        {
            // real glass: the blurred desktop is the backdrop; all this adds is the tint of the glass
            // itself, the same over the whole window (nothing to scroll, nothing to line up)
            var sa = g.Save();
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.CompositingMode = CompositingMode.SourceCopy;
            using (var b = new SolidBrush(MacAlpha.Tint)) g.FillRectangle(b, area);
            g.Restore(sa);
            return;
        }
        if (!On)
        {
            using (var b = new SolidBrush(Theme.Mac.Window)) g.FillRectangle(b, area);
            return;
        }
        var st = g.Save();
        g.SmoothingMode = SmoothingMode.None;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.CompositingMode = CompositingMode.SourceCopy;
        if (!Copies)
        {
            g.PixelOffsetMode = PixelOffsetMode.None;
            using (var brush = new TextureBrush(Tile(), WrapMode.TileFlipX))
            {
                brush.TranslateTransform(ox, oy);
                g.FillRectangle(brush, area);
            }
            g.Restore(st);
            return;
        }
        // pixel for pixel out of the doubled tile: it wraps down the page and (being itself + its
        // mirror) across, so the area is at most a few rectangles of it
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var w2 = Wide();
        int T = TileSize, T2 = 2 * TileSize;
        for (int y = area.Top; y < area.Bottom; )
        {
            int ty = Wrap(y - oy), h = Math.Min(T - ty, area.Bottom - y);
            for (int x = area.Left; x < area.Right; )
            {
                int tx = ((x - ox) % T2 + T2) % T2, w = Math.Min(T2 - tx, area.Right - x);
                g.DrawImage(w2, new Rectangle(x, y, w, h), tx, ty, w, h, GraphicsUnit.Pixel);
                x += w;
            }
            y += h;
        }
        g.Restore(st);
    }
}

/// The toolbar and the bottom bar: the same backdrop as the page under them (so the window is one
/// surface). MacEdgeFade dissolves the content into them: neither a dark slab nor a hairline.
static class MacGlassBar
{
    /// Where c's top-left corner is in its window (px).
    public static Point InWindow(Control c)
    {
        int x = 0, y = 0;
        for (Control p = c; p != null && p.Parent != null; p = p.Parent) { x += p.Left; y += p.Top; }
        return new Point(x, y);
    }

    /// The bar's colour at a point (for text that fades in and out of it): same arguments as Paint.
    public static Color ColourAt(Point origin, int x, int y, float amount, Control owner = null)
    {
        if (owner != null && owner.FindForm() is SettingsWindow) return MacAmbient.SettingsMaterial;
        if (!MacAmbient.On) return Theme.Mac.Window;
        if (MacAlpha.Now) return MacAlpha.TintSolid;
        float r, g, b;
        MacAmbient.ColourAt(MacAmbient.Fold(x - origin.X), MacAmbient.Wrap(y - origin.Y), out r, out g, out b);
        float v = 0; // the page fades into the bar; the bar never darkens into a bordered slab
        return Color.FromArgb((int)(r + (18 - r) * v), (int)(g + (18 - g) * v), (int)(b + (22 - b) * v));
    }

    /// Fills area. origin: where the page content's (0, 0) is, in g's coordinates. amount: 0 = nothing
    /// under the bar (just the backdrop) .. 1 = content under it. edgeY: the hairline's row (g's
    /// coordinates), width px wide from x = left.
    public static void Paint(Graphics g, Rectangle area, Point origin, float amount, int left, int width, int edgeY, Control owner = null)
    {
        if (area.Width <= 0 || area.Height <= 0) return;
        if (owner != null && owner.FindForm() is SettingsWindow)
        { MacAmbient.Paint(g, area, origin.X, origin.Y, owner); return; }
        if (!MacAmbient.On && !MacAlpha.Now)
        {
            using (var b = new SolidBrush(Theme.Mac.Window)) g.FillRectangle(b, area);
            return;
        }
        MacAmbient.Paint(g, area, origin.X, origin.Y);
        // MacEdgeFade owns the transition; deliberately no bar border or dark overlay.
    }
}

static class MacGlassCard
{
    /// Hairlines inside a glass card: light through glass, not a grey line.
    public static Color Separator { get { return MacAmbient.On ? Color.FromArgb(26, 255, 255, 255) : Theme.Mac.Separator; } }

    /// The pane itself. hot: 0 = at rest, up to 1 = lit a little more (hover), over `hotPart` only
    /// (empty = the whole pane).
    public static void Paint(Graphics g, RectangleF shape, float radius, float s, float hot, RectangleF hotPart)
    {
        if (shape.Width <= 0 || shape.Height <= 0) return;
        using (var path = Glass.Squircle(shape, radius))
        {
            if (!MacAmbient.On)
            {
                using (var b = new SolidBrush(Theme.Mac.Group)) g.FillPath(b, path);
                if (hot > 0.01f) FillPart(g, path, hotPart.IsEmpty ? shape : hotPart, Theme.Mix(Theme.Mac.Group, Theme.Mac.GroupHot, hot));
                return;
            }
            // the fill: milky, a little denser at the top where the light comes in
            using (var lg = new LinearGradientBrush(RectangleF.Inflate(shape, 1, 1), Color.FromArgb(22, 255, 255, 255), Color.FromArgb(13, 255, 255, 255), 90f))
                g.FillPath(lg, path);
            if (hot > 0.01f) FillPart(g, path, hotPart.IsEmpty ? shape : hotPart, Color.FromArgb((int)(12 * hot), 255, 255, 255));
            // the edge: bright where the top catches the light, nearly gone down the sides, a faint
            // return along the bottom (light leaving the pane)
            float w = Math.Max(1f, s);
            var inner = RectangleF.Inflate(shape, -w / 2, -w / 2);
            if (inner.Width <= 0 || inner.Height <= 0) return;
            using (var edge = Glass.Squircle(inner, Math.Max(0.5f, radius - w / 2)))
            using (var lg = new LinearGradientBrush(RectangleF.Inflate(shape, 1, 1), Color.White, Color.White, 90f))
            {
                float top = Math.Min(0.45f, radius * 1.6f / Math.Max(1f, shape.Height));
                lg.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(64, 255, 255, 255), Color.FromArgb(18, 255, 255, 255), Color.FromArgb(12, 255, 255, 255), Color.FromArgb(30, 255, 255, 255) },
                    Positions = new[] { 0f, top, 1f - top, 1f }
                };
                using (var pen = new Pen(lg, w)) g.DrawPath(pen, edge);
            }
        }
    }

    static void FillPart(Graphics g, GraphicsPath path, RectangleF part, Color c)
    {
        var st = g.Save();
        g.SetClip(path, CombineMode.Intersect);
        using (var b = new SolidBrush(c)) g.FillRectangle(b, part);
        g.Restore(st);
    }
}
