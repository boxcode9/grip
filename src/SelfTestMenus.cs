// Grip - self-test checks for the Liquid Glass menus (Modules/Ui/TrayMenu.cs). No window is shown.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

static partial class SelfTest
{
    static partial void ChecksMenus()
    {
        // (placement on the same monitor + hint split: SelfTest.MenuChecks, run by Body, unchanged)
        float savedLevel = Glass.Level;
        try
        {
            MenuStackChecks();
            ShapeChecks();
            LayoutChecks();
            GlassChecks();
            SnapshotChecks();
            LookChecks();
        }
        finally
        {
            Glass.Configure((int)Math.Round(savedLevel * 100), false);
            TrayMenu.ClearPreview();
        }
    }

    static void ShapeChecks()
    {
        Check("menus: selection is concentric with the panel (radius - inset)", Math.Abs(TrayMenu.SelectionRadius - (TrayMenu.Radius - TrayMenu.Inset)) < 1e-4 && TrayMenu.Radius >= 12, null);

        // the window region = the pixels the antialiased shape covers fully, one run per row
        foreach (float s in new[] { 1f, 1.5f })
        {
            int w = 220, h = 160;
            var spans = TrayMenu.RowSpans(w, h, s);
            bool sym = true, mid = true, exact = true;
            int partial = 0;
            for (int y = 0; y < h; y++)
            {
                int a = spans[2 * y], b = spans[2 * y + 1];
                if (Math.Abs(a - (w - b)) > 1) sym = false;            // GDI+'s antialiasing is symmetric to a pixel
                if (y > TrayMenu.Radius * s * 1.3f + 2 && y < h - TrayMenu.Radius * s * 1.3f - 2 && (a != 0 || b != w)) mid = false;
            }
            using (var path = TrayMenu.Shape(w, h, s))
            using (var m = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(m))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.FillPath(Brushes.White, path);
                }
                var px = Glass.Pixels(m, PixelFormat.Format32bppPArgb);
                for (int y = 0; y < h; y++)
                {
                    int a = spans[2 * y], b = spans[2 * y + 1];
                    for (int x = 0; x < w; x++)
                    {
                        int cov = (px[y * w + x] >> 24) & 255;
                        bool inRegion = x >= a && x < b;
                        if (inRegion != (cov == 255)) exact = false;
                        if (cov > 0 && cov < 255) partial++;
                    }
                }
            }
            int cut = spans[0];
            Check("menus: window region hugs the rounded shape at " + s + "x (corners cut, sides full, symmetric)", sym && mid && cut >= (int)(TrayMenu.Radius * s * 0.6f), "cut " + cut + " sym " + sym + " mid " + mid);
            Check("menus: window region = the fully covered pixels at " + s + "x (no window pixel shows the snapshot instead of the screen)", exact && partial > 0, "exact " + exact + ", " + partial + " partly covered pixels left to the shadow window");
            using (var rgn = TrayMenu.ShapeRegion(w, h, s))
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                var bb = rgn.GetBounds(g);
                Check("menus: region bounds = the window at " + s + "x", bb == new RectangleF(0, 0, w, h) && !rgn.IsVisible(0, 0) && rgn.IsVisible(w / 2, 0) && rgn.IsVisible(0, h / 2), bb.ToString());
            }
        }

        // the shadow: dropped (more below than above), soft, fades out before its edges
        var sh = MenuShadow.ImageFor(220, 160, 1f);
        var spx = Glass.Pixels(sh.Img, PixelFormat.Format32bppArgb);
        int sw = sh.Img.Width, ox = -sh.Offset.X, oy = -sh.Offset.Y;
        Func<int, int, int> A = delegate(int x, int y) { return (spx[y * sw + x] >> 24) & 255; };
        int below = A(ox + 110, oy + 160 + 6), above = A(ox + 110, oy - 6), side = A(ox - 3, oy + 80), corner = A(0, 0);
        Check("menus: shadow drops below the panel, soft at the sides, clear at its edges", below > above && below > 40 && side > 0 && corner == 0, below + "/" + above + "/" + side + "/" + corner);

        // shadow pictures (~1-2 MB each) are a small LRU, not a pile
        var keep = MenuShadow.ImageFor(300, 200, 1f);
        for (int i = 0; i < 9; i++) { MenuShadow.ImageFor(120 + 10 * i, 90, 1f); MenuShadow.ImageFor(300, 200, 1f); }
        bool kept = ReferenceEquals(keep, MenuShadow.ImageFor(300, 200, 1f)) && keep.Img != null;
        Check("menus: shadow pictures are a " + MenuShadow.MaxImages + "-entry LRU (the one in use stays)", MenuShadow.CachedImages <= MenuShadow.MaxImages && MenuShadow.MaxImages == 6 && kept,
              MenuShadow.CachedImages + " cached, kept " + kept);
    }

    static void LayoutChecks()
    {
        using (var m = new ContextMenuStrip())
        {
            TrayMenu.Apply(m);
            m.Items.Add(new ToolStripMenuItem("Head  ·  x") { Enabled = false, Tag = TrayMenu.HeaderTag });
            m.Items.Add(new ToolStripSeparator());
            var sub = new ToolStripMenuItem("Gamepad");
            sub.DropDownItems.Add(new ToolStripMenuItem("Spiral"));
            sub.DropDownItems.Add(new ToolStripMenuItem("Petals") { Checked = true });
            m.Items.Add(sub);
            m.Items.Add(new ToolStripMenuItem("Couch mode  (double-tap Guide)"));
            m.Items.Add(new ToolStripMenuItem("Exit"));
            TrayMenu.Decorate(m);
            m.PerformLayout();
            float s = TrayMenu.ScaleOf(m);
            int inset = (int)Math.Round(TrayMenu.Inset * s);
            var first = m.Items[0];
            var last = m.Items[m.Items.Count - 1];
            Check("menus: first and last rows sit the panel's inset from its top and bottom", first.Bounds.Y == inset && m.Height - last.Bounds.Bottom == inset,
                  first.Bounds.Y + " / " + (m.Height - last.Bounds.Bottom) + " want " + inset);
            Check("menus: no legacy drop shadow (own shadow window instead), submenus too", !m.DropShadowEnabled && !sub.DropDown.DropShadowEnabled && MenuShadow.IsAttached(m) && MenuShadow.IsAttached(sub.DropDown), null);
            Check("menus: a submenu's first row lines up with the row it hangs off", TrayMenu.AlignedTop(500, sub.DropDown) == 500 - sub.DropDown.Items[0].Bounds.Y && sub.DropDown.Items[0].Bounds.Y == inset,
                  TrayMenu.AlignedTop(500, sub.DropDown).ToString());
            int rowH = m.Items[3].Height;
            Check("menus: rows are about 24 px at 100 % (Tahoe)", Math.Abs(rowH - 24 * s) <= 2 * s, rowH.ToString());
            Check("menus: selection spans the panel inside its inset", Math.Abs(OctoMenuRenderer.SelectionRect(m, m.Items[3]).Width - (m.Width - 2 * TrayMenu.Inset * s)) < 0.5f, null);
            var sz = m.Size;
            TrayMenu.Decorate(m);
            m.PerformLayout();
            Check("menus: decorating again changes nothing (no relayout churn per open)", m.Size == sz && first.Bounds.Y == inset, sz + " -> " + m.Size);
        }
    }

    static void GlassChecks()
    {
        // the level drives the panel's blur; behind the rows it never drops under a frost floor
        Glass.Configure(0, false);
        float blur0 = TrayMenu.PanelBlur(1f), text0 = TrayMenu.TextBlur(1f), tint0 = TrayMenu.TextTint(1f);
        var o0 = TrayMenu.MenuGlass(1f);
        Glass.Configure(35, false);
        float blur35 = TrayMenu.PanelBlur(1f);
        Glass.Configure(100, false);
        float blur1 = TrayMenu.PanelBlur(1f);
        var o1 = TrayMenu.MenuGlass(1f);
        Check("menus: Clear glass keeps a frost floor behind menu text (the level drives the panel's blur)", text0 >= TrayMenu.TextFrost - 0.1f && blur0 < blur35 && blur35 < blur1 && blur0 < 4f,
              "text " + text0 + ", panel " + blur0 + " / " + blur35 + " / " + blur1);
        Check("menus: Clear glass keeps a readable tint over bright screens; the panel is clear at every level (round 7)", tint0 >= 0.71f && Math.Abs(o1.TintScale - TrayMenu.ClearTint) < 1e-4 && Math.Abs(o0.TintScale - TrayMenu.ClearTint) < 1e-4,
              "under text at Clear over white " + tint0 + ", panel tint scale " + o0.TintScale + " / " + o1.TintScale);
        Glass.Configure(Glass.DefaultLevel, false);

        // the chrome (backdrop + shadow + glass) is built once, then reused until the glass setting changes
        using (var screen = new Bitmap(500, 400, PixelFormat.Format32bppArgb))
        using (var m = new ContextMenuStrip())
        {
            using (var g = Graphics.FromImage(screen))
            using (var b = new LinearGradientBrush(new Rectangle(0, 0, 500, 400), Color.White, Color.FromArgb(30, 60, 140), 30f))
                g.FillRectangle(b, 0, 0, 500, 400);
            TrayMenu.Apply(m);
            m.Items.Add(new ToolStripMenuItem("Settings…"));
            m.Items.Add(new ToolStripMenuItem("Exit"));
            TrayMenu.Decorate(m);
            m.PerformLayout();
            var at = new Rectangle(50, 40, m.Width, m.Height);
            var src = GlassSource.FromImage(screen, new Rectangle(0, 0, 500, 400), TrayMenu.SnapshotBlur(1f));
            TrayMenu.PreviewGlass = src;
            TrayMenu.PreviewRect = delegate(ToolStrip t) { return ReferenceEquals(t, m) ? at : Rectangle.Empty; };
            try
            {
                TrayMenu.ChromeOf(m);                          // warm-up (first use JIT-compiles the engine)
                at = new Rectangle(60, 50, m.Width, m.Height);    // moved: a new backdrop, so a fresh build
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var c1 = TrayMenu.ChromeOf(m);
                long ms = sw.ElapsedMilliseconds;
                var c2 = TrayMenu.ChromeOf(m);
                Check("menus: glass chrome is cached between repaints", ReferenceEquals(c1, c2) && c1.Width == m.Width && c1.Height == m.Height, null);
                Check("menus: glass chrome builds quickly (once per open)", ms < 60, ms + " ms for " + m.Width + "x" + m.Height);
                Color mean = TrayMenu.GlassMean(m);
                Color sec = TrayMenu.Secondary(m), ter = TrayMenu.Tertiary(m);
                Check("menus: secondary / disabled text adapt to the glass (brighter than it, dimmer than labels)",
                      sec.G > ter.G && ter.G > mean.G && sec.G < Theme.Mac.Label.G, mean + " " + sec + " " + ter);
                Glass.Configure(0, false);
                var c3 = TrayMenu.ChromeOf(m);
                Check("menus: glass chrome rebuilds when the glass setting changes (Glass.Version)", !ReferenceEquals(c2, c3), null);
            }
            finally
            {
                TrayMenu.ClearPreview();
                src.Dispose();
                Glass.Configure(Glass.DefaultLevel, false);
            }
        }
    }

    /// The snapshot: only the area the menu tree can reach, none at all for solid glass.
    static void SnapshotChecks()
    {
        Glass.Configure(Glass.DefaultLevel, false);
        var monitor = new Rectangle(0, 0, 2560, 1440);
        var work = new Rectangle(0, 0, 2560, 1392);
        int div;
        Check("menus: solid glass (Reduce Transparency) takes no snapshot", TrayMenu.SnapshotArea(new Rectangle(2200, 900, 300, 450), 1f, monitor, true, out div).IsEmpty, null);
        using (var m = new ContextMenuStrip())
        {
            TrayMenu.Apply(m);
            m.Items.Add(new ToolStripMenuItem("Settings…"));
            var pad = new ToolStripMenuItem("Gamepad");
            pad.DropDownItems.Add(new ToolStripMenuItem("Pad mouse on  (View + Start, Ctrl+Alt+G)"));
            var kb = new ToolStripMenuItem("On-screen keyboard style");
            kb.DropDownItems.Add(new ToolStripMenuItem("Spiral"));
            kb.DropDownItems.Add(new ToolStripMenuItem("Petals") { Checked = true });
            pad.DropDownItems.Add(kb);
            m.Items.Add(pad);
            var off = new ToolStripMenuItem("Always in this app") { Enabled = false };    // can't open: no room kept for it
            off.DropDownItems.Add(new ToolStripMenuItem("a very long item that would need a very wide submenu to show"));
            m.Items.Add(off);
            m.Items.Add(new ToolStripMenuItem("Exit"));
            TrayMenu.Decorate(m);
            IntPtr h = m.Handle;
            m.PerformLayout();
            foreach (var d in new ToolStripDropDown[] { pad.DropDown, kb.DropDown }) { h = d.Handle; d.PerformLayout(); }
            // a tray menu at the bottom-right of a 1440p screen: its submenus cascade left
            var root = new Rectangle(work.Right - m.Width, work.Bottom - m.Height, m.Width, m.Height);
            var reach = TrayMenu.Reach(m, root, work);
            var area = TrayMenu.SnapshotArea(reach, 1f, monitor, false, out div);
            int z1 = pad.DropDown.GetPreferredSize(Size.Empty).Width, z2 = kb.DropDown.GetPreferredSize(Size.Empty).Width;
            int margin = (int)Math.Ceiling(3 * TrayMenu.PanelBlur(1f)) + 2;
            bool covers = reach.Contains(root) && reach.Left <= root.Left - z1 - z2 + 2 && reach.Right == root.Right;
            bool tight = Rectangle.Inflate(reach, margin, margin).Contains(area) && monitor.Contains(area) && reach.Width <= root.Width + z1 + z2 + 2 && reach.Bottom <= work.Bottom;
            long px = (long)area.Width * area.Height, all = (long)monitor.Width * monitor.Height;
            Check("menus: snapshot area = the menu tree's reach (+ the blur's), not the monitor", covers && tight && px * 4 < all,
                  "root " + root + " reach " + reach + " area " + area + " = " + (100 * px / all) + " % of the monitor");
            // round 7: the menu is clear (its blur stays under the 6 px where the snapshot is cut 4x)
            Check("menus: a clear menu's thin blur keeps a full-size snapshot", div == 1 && TrayMenu.PanelBlur(1f) < 6f, "minDiv " + div + " at blur " + TrayMenu.PanelBlur(1f));
        }
    }

    /// What the menu looks like: the level shows, white text stays readable, the corners blend with the
    /// live screen (not the snapshot).
    static void LookChecks()
    {
        using (var m = new ContextMenuStrip())
        {
            TrayMenu.Apply(m);
            m.Items.Add(new ToolStripMenuItem("Settings…"));
            m.Items.Add(new ToolStripMenuItem("Keep the PC awake"));
            m.Items.Add(new ToolStripMenuItem("Exit"));
            TrayMenu.Decorate(m);
            m.PerformLayout();
            int W = m.Width, H = m.Height;
            var at = new Rectangle(40, 40, W, H);
            float s = TrayMenu.ScaleOf(m);
            Func<Color, int, Color> meanOver = delegate(Color fill, int level)
            {
                using (var screen = new Bitmap(W + 80, H + 80, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(screen)) g.Clear(fill);
                    Glass.Configure(level, false);
                    var src = GlassSource.FromImage(screen, new Rectangle(0, 0, screen.Width, screen.Height), TrayMenu.SnapshotBlur(s));
                    TrayMenu.PreviewGlass = src;
                    TrayMenu.PreviewRect = delegate(ToolStrip t) { return ReferenceEquals(t, m) ? at : Rectangle.Empty; };
                    try
                    {
                        var c = TrayMenu.ChromeOf(m);
                        return c.GetPixel(W / 2, H / 2);            // behind the middle row's text
                    }
                    finally { TrayMenu.ClearPreview(); src.Dispose(); }
                }
            };
            try
            {
                var blue = Color.FromArgb(50, 90, 170);
                Color c0 = meanOver(blue, 0), c35 = meanOver(blue, 35), c100 = meanOver(blue, 100);
                Check("menus: the glass level still shows through the clear panel (Clear lets more through, Tinted is denser)", c0.B > c35.B + 4 && c35.B > c100.B + 8,
                      "over blue: clear " + c0 + ", default " + c35 + ", tinted " + c100);
                Color w0 = meanOver(Color.White, 0), w35 = meanOver(Color.White, 35), w100 = meanOver(Color.White, 100);
                Func<Color, double> contrast = delegate(Color c)
                {
                    Func<int, double> lin = delegate(int v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
                    double l = 0.2126 * lin(c.R) + 0.7152 * lin(c.G) + 0.0722 * lin(c.B);
                    return 1.05 / (l + 0.05);
                };
                double k0 = contrast(w0), k35 = contrast(w35), k100 = contrast(w100);
                Check("menus: white menu text reads over a white page at every level (>= 4.5:1)", k0 >= 4.5 && k35 >= 4.5 && k100 >= 4.5,
                      "contrast " + k0.ToString("0.0") + " / " + k35.ToString("0.0") + " / " + k100.ToString("0.0") + " (" + w0 + ")");
            }
            finally { Glass.Configure(Glass.DefaultLevel, false); }

            // corners: over a sharp checkerboard, the pixels outside the window region are the shadow
            // window's: the glass's own antialiased edge over the LIVE screen, never the blurred snapshot
            using (var screen = new Bitmap(W + 80, H + 80, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(screen))
                {
                    g.Clear(Color.White);
                    for (int y = 0; y < screen.Height; y += 2)
                        for (int x = (y / 2) % 2 * 2; x < screen.Width; x += 4)
                            g.FillRectangle(Brushes.Black, x, y, 2, 2);
                }
                var src = GlassSource.FromImage(screen, new Rectangle(0, 0, screen.Width, screen.Height), TrayMenu.SnapshotBlur(s));
                TrayMenu.PreviewGlass = src;
                TrayMenu.PreviewRect = delegate(ToolStrip t) { return ReferenceEquals(t, m) ? at : Rectangle.Empty; };
                try
                {
                    var chrome = TrayMenu.ChromeOf(m);
                    var edge = TrayMenu.EdgeOf(m, W, H);
                    var sh = MenuShadow.ImageFor(W, H, s);
                    using (var shot = (Bitmap)screen.Clone())
                    {
                        using (var g = Graphics.FromImage(shot))
                        {
                            using (var pic = MenuShadow.WithEdge(sh, edge)) g.DrawImageUnscaled(pic, at.X + sh.Offset.X, at.Y + sh.Offset.Y);
                            using (var rgn = TrayMenu.ShapeRegion(W, H, s))
                            {
                                rgn.Translate(at.X, at.Y);
                                g.SetClip(rgn, CombineMode.Replace);
                                g.DrawImageUnscaled(chrome, at.X, at.Y);
                            }
                        }
                        var shp = Glass.Pixels(sh.Img, PixelFormat.Format32bppPArgb);
                        int sw = sh.Img.Width, ox = -sh.Offset.X, oy = -sh.Offset.Y;
                        int worst = 0, fringe = 0;
                        var spans = TrayMenu.RowSpans(W, H, s);
                        for (int y = 0; edge != null && y < edge.Band; y++)
                            for (int x = 0; x < W; x++)
                            {
                                if (x >= spans[2 * y] && x < spans[2 * y + 1]) continue;        // the window's own
                                int f = edge.Top[y * W + x], fa = (f >> 24) & 255;
                                int sa = (shp[(oy + y) * sw + ox + x] >> 24) & 255;
                                Color bg = screen.GetPixel(at.X + x, at.Y + y), got = shot.GetPixel(at.X + x, at.Y + y);
                                // expected: glass edge (premultiplied) over (screen darkened by the shadow)
                                double keep = (1 - fa / 255.0) * (1 - sa / 255.0);
                                int er = (int)Math.Round(((f >> 16) & 255) + bg.R * keep), eb = (int)Math.Round((f & 255) + bg.B * keep);
                                worst = Math.Max(worst, Math.Max(Math.Abs(got.R - er), Math.Abs(got.B - eb)));
                                if (fa > 0) fringe++;
                            }
                        Check("menus: corners outside the shape show the live screen behind (antialiased edge on the shadow window, no snapshot halo)",
                              edge != null && fringe > 0 && worst <= 4, fringe + " edge pixels, worst error " + worst);
                    }
                }
                finally { TrayMenu.ClearPreview(); src.Dispose(); }
            }
        }
    }
}
