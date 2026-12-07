// Grip - "--render": every menu (tray menu + nested submenus, Settings pop-up, the long sectioned
// pad-action list scrolled, the text-field menu) over a dark and a bright screen, at 100 % and 150 %,
// at Glass.Level 0 / 0.35 / 1 and Solid. Composed the way the screen shows them: each menu window's
// exact region over the backdrop, with its shadow window underneath. Nothing is shown on screen.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

static partial class Preview
{
    /// One menu window in a scene: the (never shown) drop-down and where it sits.
    sealed class MenuAt
    {
        public ToolStripDropDown Menu;
        public Rectangle At;
    }

    /// A scene: the screen behind (drawn for scale k), what sits on it (controls), the menus on top.
    sealed class MenuScene
    {
        public int W, H;
        public float K = 1;
        public bool Bright;
        public Action<Graphics> Content;                 // drawn over the backdrop, under the menus (and in the glass)
        public readonly List<MenuAt> Menus = new List<MenuAt>();
        public ToolStripItem Hot;
        public Action Cleanup;                           // disposes what the scene made
    }

    static readonly string[] GlassNames = { "clear 0", "default 35", "tinted 100", "solid" };

    /// --menutest: the full tray menu as Program.BuildMenu() makes it (sample state, the screen's own
    /// scale), every window of it invisible (opacity 0). rebuild: built again on every Opening, as the
    /// app does (old items disposed). The Gamepad item (its submenu cascades once more): PadOf(menu).
    static ContextMenuStrip LatencyTray(bool rebuild)
    {
        var menu = new ContextMenuStrip();
        TrayMenu.Apply(menu);
        menu.Opacity = 0;
        FillTray(menu);
        if (rebuild)
            menu.Opening += delegate
            {
                var old = new ToolStripItem[menu.Items.Count];
                menu.Items.CopyTo(old, 0);
                menu.Items.Clear();
                foreach (var it in old) it.Dispose();
                FillTray(menu);
            };
        return menu;
    }

    static ToolStripMenuItem PadOf(ContextMenuStrip menu)
    {
        foreach (ToolStripItem it in menu.Items) if (it.Text == "More") return (ToolStripMenuItem)it;
        return null;
    }

    static void FillTray(ContextMenuStrip menu)
    {
        ToolStripMenuItem couch, more;
        SampleTray(menu.Items, false, out couch, out more);
        TrayMenu.Decorate(menu);
        more.DropDown.Opacity = 0;
    }

    /// The tray menu's items as Program.BuildMenu() makes them (round 4, 12-06), with sample state:
    /// claude.exe in front with no preset (so Save shows), pad mouse on, keep awake on. warn: the one
    /// red line on top (an app Grip needs is missing).
    static void SampleTray(ToolStripItemCollection items, bool warn, out ToolStripMenuItem couch, out ToolStripMenuItem more)
    {
        if (warn)
        {
            items.Add(Item("\u2717  Hex Missing", false));
            items.Add(new ToolStripSeparator());
        }
        foreach (string m in new[] { "dictation", "scaling" })
        {
            var it = Item(Buttons.Title(m), m == "dictation");
            it.Tag = TrayMenu.ModeTag + m;
            items.Add(it);
        }
        items.Add(Item("Save", false));
        items.Add(new ToolStripSeparator());
        items.Add(Item("Pad Mouse", true));
        couch = Item("Couch Mode", false);
        items.Add(couch);
        items.Add(Item("Keep Awake", true));
        items.Add(Item("Mute Mics", false));
        items.Add(new ToolStripSeparator());
        items.Add(Item("Settings", false));
        more = Item("More", false);
        more.DropDownItems.Add(Item("Edit Config", false));
        more.DropDownItems.Add(Item("Open Log", false));
        items.Add(more);
        items.Add(Item("Exit", false));
    }

    /// --menutest's stand-in for the tray: a window that never activates (the window in front keeps
    /// the keyboard; opacity 0, so it is never seen either).
    sealed class QuietAnchor : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /*NOACTIVATE*/ | 0x80 /*TOOLWINDOW*/ | 0x20 /*TRANSPARENT*/;
                return cp;
            }
        }
    }

    static partial void RenderMenus(string outDir)
    {
        float savedLevel = Glass.Level;
        Form host = null;
        try
        {
            host = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), Size = new Size(900, 700),
                              ShowInTaskbar = false, Opacity = 0, FormBorderStyle = FormBorderStyle.None, BackColor = Theme.Mac.Window };
            host.Show();
            foreach (float k in new[] { 1f, 1.5f })
            {
                string pct = ((int)Math.Round(k * 100)).ToString();
                Sheet(outDir, "menu-tray-" + pct, k, delegate(bool bright) { return TrayScene(k, bright, false); });
                Sheet(outDir, "menu-tray-nested-left-" + pct, k, delegate(bool bright) { return TrayScene(k, bright, true); });
                Sheet(outDir, "menu-settings-popup-" + pct, k, delegate(bool bright) { return PopupScene(host, k, bright); });
                Sheet(outDir, "menu-pad-list-scrolled-" + pct, k, delegate(bool bright) { return PadListScene(host, k, bright); });
                Sheet(outDir, "menu-text-field-" + pct, k, delegate(bool bright) { return EditScene(host, k, bright); });
                FrostSheet(outDir, "menu-tray-frost-" + pct, k, delegate(bool bright) { return TrayScene(k, bright, false); });
            }
            // the classic tray-menu*.png names, re-rendered with the real window shape and shadow
            Glass.Configure(Glass.DefaultLevel, false);
            ClassicTray(outDir);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(outDir, "menu-render-error.txt"), ex.ToString());
        }
        finally
        {
            Glass.Configure((int)Math.Round(savedLevel * 100), false);
            TrayMenu.PreviewSolid = false;
            TrayMenu.PreviewScale = 0;
            TrayMenu.ClearPreview();
            if (host != null) { host.Close(); host.Dispose(); }
        }
    }

    // ------------------------------------------------------------------ sheets
    /// name-<dark|bright>.png at the default glass, plus name-levels.png: rows dark / bright,
    /// columns clear 0 / default 35 / tinted 100 / solid.
    static void Sheet(string outDir, string name, float k, Func<bool, MenuScene> make)
    {
        var cells = new Bitmap[2, 4];
        try
        {
            for (int row = 0; row < 2; row++)
                for (int col = 0; col < 4; col++)
                {
                    Glass.Configure(col == 0 ? 0 : col == 1 ? 35 : 100, false);
                    TrayMenu.PreviewSolid = col == 3;
                    if (col == 3) Glass.Configure(35, false);
                    var sc = make(row == 1);
                    try { cells[row, col] = Compose(sc); }
                    finally { if (sc.Cleanup != null) sc.Cleanup(); }
                    if (col == 1) cells[row, col].Save(Path.Combine(outDir, name + (row == 0 ? "-dark" : "-bright") + ".png"), ImageFormat.Png);
                }
            TrayMenu.PreviewSolid = false;
            int cw = cells[0, 0].Width, ch = cells[0, 0].Height, cap = (int)(26 * Math.Max(1f, k * 0.8f)), gap = 8;
            using (var sheet = new Bitmap(4 * cw + 5 * gap, 2 * (ch + cap) + 3 * gap, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(sheet))
            using (var f = new Font("Segoe UI", 13f * Math.Max(1f, k * 0.8f), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                g.Clear(Color.FromArgb(18, 18, 20));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                for (int row = 0; row < 2; row++)
                    for (int col = 0; col < 4; col++)
                    {
                        int x = gap + col * (cw + gap), y = gap + row * (ch + cap + gap);
                        g.DrawString((row == 0 ? "dark  ·  " : "bright  ·  ") + "glass " + GlassNames[col], f, Brushes.Gainsboro, x, y + 3);
                        g.DrawImageUnscaled(cells[row, col], x, y + cap);
                    }
                sheet.Save(Path.Combine(outDir, name + "-levels.png"), ImageFormat.Png);
            }
        }
        finally
        {
            foreach (var b in cells) if (b != null) b.Dispose();
            TrayMenu.PreviewSolid = false;
        }
    }

    /// Self-test: the tray menu composed over the sample screen, as the previews do it.
    internal static Bitmap TrayPictureForTest(float k, bool bright)
    {
        var sc = TrayScene(k, bright, false);
        try { return Compose(sc); }
        finally
        {
            if (sc.Cleanup != null) sc.Cleanup();
            TrayMenu.PreviewScale = 0;
        }
    }

    static readonly string[] FrostNames = { "auto", "0 sharp", "100 frosted" };
    static readonly int[] FrostValues = { -1, 0, 100 };

    /// name.png: the scene at glass 0 / 35 / 100 (rows) and frost auto / 0 / 100 (columns), over the
    /// dark or the bright backdrop (two pictures: name-dark.png, name-bright.png).
    static void FrostSheet(string outDir, string name, float k, Func<bool, MenuScene> make)
    {
        int fr0 = Glass.FrostPct, lv0 = (int)Math.Round(Glass.Level * 100);
        int[] levels = { 0, 35, 100 };
        for (int pass = 0; pass < 2; pass++)
        {
            var cells = new Bitmap[3, 3];
            try
            {
                for (int row = 0; row < 3; row++)
                    for (int col = 0; col < 3; col++)
                    {
                        Glass.Configure(levels[row], false, FrostValues[col]);
                        var sc = make(pass == 1);
                        try { cells[row, col] = Compose(sc); }
                        finally { if (sc.Cleanup != null) sc.Cleanup(); }
                    }
                int cw = cells[0, 0].Width, ch = cells[0, 0].Height, cap = (int)(26 * Math.Max(1f, k * 0.8f)), gap = 8;
                using (var sheet = new Bitmap(3 * cw + 4 * gap, 3 * (ch + cap) + 4 * gap, PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(sheet))
                using (var f = new Font("Segoe UI", 13f * Math.Max(1f, k * 0.8f), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    g.Clear(Color.FromArgb(18, 18, 20));
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                    for (int row = 0; row < 3; row++)
                        for (int col = 0; col < 3; col++)
                        {
                            int x = gap + col * (cw + gap), y = gap + row * (ch + cap + gap);
                            g.DrawString("glass " + levels[row] + "  ·  frost " + FrostNames[col], f, Brushes.Gainsboro, x, y + 3);
                            g.DrawImageUnscaled(cells[row, col], x, y + cap);
                        }
                    sheet.Save(Path.Combine(outDir, name + (pass == 0 ? "-dark" : "-bright") + ".png"), ImageFormat.Png);
                }
            }
            finally
            {
                foreach (var b in cells) if (b != null) b.Dispose();
                Glass.Configure(lv0, false, fr0);
            }
        }
    }

    /// Paints the scene: backdrop, content, then every menu window as the screen shows it (its
    /// shadow window, then its exact region), with glass made from the picture behind.
    static Bitmap Compose(MenuScene sc)
    {
        var bmp = new Bitmap(sc.W, sc.H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Screenful(g, sc.W, sc.H, sc.K, sc.Bright);
            if (sc.Content != null) sc.Content(g);
        }
        var rects = new Dictionary<ToolStrip, Rectangle>();
        foreach (var m in sc.Menus) rects[m.Menu] = m.At;
        var src = GlassSource.FromImage(bmp, new Rectangle(0, 0, sc.W, sc.H), TrayMenu.SnapshotBlur(sc.K));
        TrayMenu.PreviewGlass = src;
        TrayMenu.PreviewRect = delegate(ToolStrip t) { Rectangle r; return rects.TryGetValue(t, out r) ? r : Rectangle.Empty; };
        TrayMenu.PreviewHot = sc.Hot;
        try
        {
            foreach (var m in sc.Menus)
            {
                using (var snap = Snap(m.Menu))
                using (var g = Graphics.FromImage(bmp))
                {
                    // the shadow window (with the glass's antialiased corner pixels), then the window's region
                    float s = TrayMenu.ScaleOf(m.Menu);
                    var sh = MenuShadow.ImageFor(m.At.Width, m.At.Height, s);
                    using (var pic = MenuShadow.WithEdge(sh, TrayMenu.EdgeOf(m.Menu, m.At.Width, m.At.Height)))
                        g.DrawImageUnscaled(pic, m.At.X + sh.Offset.X, m.At.Y + sh.Offset.Y);
                    using (var rgn = TrayMenu.ShapeRegion(m.At.Width, m.At.Height, s))
                    {
                        rgn.Translate(m.At.X, m.At.Y);
                        g.SetClip(rgn, CombineMode.Replace);
                        g.DrawImageUnscaled(snap, m.At.X, m.At.Y);
                        ScrollArrows(g, m.Menu, m.At);
                        g.ResetClip();
                    }
                }
            }
        }
        finally
        {
            TrayMenu.ClearPreview();
            src.Dispose();
        }
        return bmp;
    }

    /// The scroll arrows of a too-tall menu, as their (see-through) child windows paint them: the
    /// menu's glass with the chevron on it, covering the rows scrolled under them.
    static void ScrollArrows(Graphics g, ToolStripDropDown menu, Rectangle at)
    {
        var dm = menu as ToolStripDropDownMenu;
        if (dm == null) return;
        var bf = BindingFlags.NonPublic | BindingFlags.Instance;
        var req = typeof(ToolStripDropDownMenu).GetProperty("RequiresScrollButtons", bf);
        if (req == null || !(bool)req.GetValue(dm, null)) return;
        foreach (string name in new[] { "UpScrollButton", "DownScrollButton" })
        {
            var p = typeof(ToolStripDropDownMenu).GetProperty(name, bf);
            var host = p != null ? p.GetValue(dm, null) as ToolStripControlHost : null;
            // (Control.Visible reads false while the menu itself is hidden: go by the laid-out bounds)
            if (host == null || host.Control == null || host.Bounds.Height <= 0 || host.Bounds.Width <= 0) continue;
            var b = host.Bounds;
            var chrome = TrayMenu.ChromeOf(dm);
            g.DrawImage(chrome, new Rectangle(at.X + b.X, at.Y + b.Y, b.Width, b.Height), b, GraphicsUnit.Pixel);
            var lab = host.Control as Label;
            if (lab != null && lab.Image != null)
                g.DrawImageUnscaled(lab.Image, at.X + b.X + (b.Width - lab.Image.Width) / 2, at.Y + b.Y + (b.Height - lab.Image.Height) / 2);
        }
    }

    // ------------------------------------------------------------------ backdrops
    /// A screen to put menus on, drawn for scale k. Dark: a night wallpaper with a dark app window
    /// and a bright photo strip. Bright: a light wallpaper with a white document window full of text.
    static void Screenful(Graphics g, int w, int h, float k, bool bright)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        if (!bright)
        {
            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(16, 24, 52), Color.FromArgb(58, 26, 78), 35f))
                g.FillRectangle(bg, 0, 0, w, h);
            Glow(g, w * 0.70f, h * 0.85f, w * 0.55f, Color.FromArgb(150, 236, 104, 56));
            Glow(g, w * 0.12f, h * 0.10f, w * 0.35f, Color.FromArgb(120, 40, 140, 220));
            // a dark app window with text, and a colourful photo strip across it
            var win = new RectangleF(w * 0.04f, h * 0.30f, w * 0.52f, h * 0.62f);
            using (var p = Theme.Rounded(win, 10 * k))
            using (var b = new SolidBrush(Color.FromArgb(30, 30, 34)))
                g.FillPath(b, p);
            using (var f = new Font("Segoe UI", 13f * k, GraphicsUnit.Pixel))
            using (var tb = new SolidBrush(Color.FromArgb(205, 205, 212)))
                for (float y = win.Y + 12 * k; y < win.Bottom - 16 * k; y += 21 * k)
                    g.DrawString("const glass = Liquid(path, backdrop);  // grip.exe", f, tb, win.X + 12 * k, y);
            using (var b = new LinearGradientBrush(new RectangleF(w * 0.60f, 0, w * 0.40f, h), Color.FromArgb(255, 196, 64), Color.FromArgb(20, 160, 170), 70f))
                g.FillRectangle(b, w * 0.62f, h * 0.06f, w * 0.30f, h * 0.20f);
        }
        else
        {
            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(206, 226, 246), Color.FromArgb(246, 222, 206), 35f))
                g.FillRectangle(bg, 0, 0, w, h);
            var win = new RectangleF(w * 0.03f, h * 0.04f, w * 0.94f, h * 0.92f);
            using (var p = Theme.Rounded(win, 10 * k))
            using (var b = new SolidBrush(Color.FromArgb(252, 252, 253)))
                g.FillPath(b, p);
            using (var f = new Font("Segoe UI", 13f * k, GraphicsUnit.Pixel))
            using (var tb = new SolidBrush(Color.FromArgb(58, 58, 62)))
                for (float y = win.Y + 14 * k; y < win.Bottom - 16 * k; y += 21 * k)
                    g.DrawString("The quick brown fox jumps over the lazy dog  ·  Sample document text, 12:34", f, tb, win.X + 14 * k, y);
            using (var b = new LinearGradientBrush(new RectangleF(w * 0.55f, 0, w * 0.40f, h), Color.FromArgb(255, 120, 60), Color.FromArgb(40, 120, 255), 20f))
                g.FillRectangle(b, w * 0.58f, h * 0.55f, w * 0.34f, h * 0.30f);
        }
    }

    static void Glow(Graphics g, float cx, float cy, float r, Color c)
    {
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(cx - r, cy - r, 2 * r, 2 * r);
            using (var pb = new PathGradientBrush(path) { CenterColor = c, SurroundColors = new[] { Color.FromArgb(0, c) } })
                g.FillPath(pb, path);
        }
    }

    // ------------------------------------------------------------------ tray menu
    sealed class Tray
    {
        public ContextMenuStrip Menu;
        public ToolStripMenuItem More, Couch;
    }

    /// The tray menu as Program.BuildMenu() makes it (sample state), at scale k.
    static Tray BuildTray(float k)
    {
        TrayMenu.PreviewScale = k;
        var t = new Tray();
        var menu = new ContextMenuStrip();
        TrayMenu.Apply(menu);
        menu.Font = TrayMenu.PreviewMenuFont;
        SampleTray(menu.Items, false, out t.Couch, out t.More);
        TrayMenu.Decorate(menu);
        t.Menu = menu;
        return t;
    }

    /// The tray menu (hovering Couch mode), or with More open to the LEFT (the menu sits at the
    /// screen's right edge, so the cascade goes left).
    static MenuScene TrayScene(float k, bool bright, bool nested)
    {
        var t = BuildTray(k);
        int m = (int)(40 * k), ov = (int)(3 * k);
        Size z0 = Laid(t.Menu);
        var sc = new MenuScene { K = k, Bright = bright };
        if (!nested)
        {
            sc.W = z0.Width + 2 * m + (int)(140 * k);
            sc.H = z0.Height + 2 * m;
            sc.Menus.Add(new MenuAt { Menu = t.Menu, At = new Rectangle(m + (int)(70 * k), m, z0.Width, z0.Height) });
            sc.Hot = t.Couch;
            sc.Cleanup = delegate { t.Menu.Dispose(); };
            return sc;
        }
        TrayMenu.Decorate(t.More.DropDown);
        Size z1 = Laid(t.More.DropDown);
        int x0 = m + z1.Width - ov;
        var r0 = new Rectangle(x0, m, z0.Width, z0.Height);
        var r1 = new Rectangle(r0.Left - z1.Width + ov, TrayMenu.AlignedTop(r0.Top + t.More.Bounds.Top, t.More.DropDown), z1.Width, z1.Height);
        sc.W = r0.Right + m;
        sc.H = Math.Max(r0.Bottom, r1.Bottom) + m;
        sc.Menus.Add(new MenuAt { Menu = t.Menu, At = r0 });
        sc.Menus.Add(new MenuAt { Menu = t.More.DropDown, At = r1 });
        sc.Hot = t.More.DropDown.Items[1];              // hovering Open Log; the open path stays lit
        sc.Cleanup = delegate { t.Menu.Dispose(); };
        return sc;
    }

    /// tray-menu*.png (the names --render always wrote) with the real shape, glass and shadow.
    static void ClassicTray(string outDir)
    {
        var t = BuildTray(1f);
        TrayMenu.Decorate(t.More.DropDown);
        ClassicOne(outDir, "tray-menu", t.Menu, null, null, false);
        ClassicOne(outDir, "tray-menu-more", t.Menu, t.More, null, false);
        ClassicOne(outDir, "tray-menu-more-left", t.Menu, t.More, null, true);   // near a screen's right edge: opens left
        var w = new ContextMenuStrip();
        TrayMenu.Apply(w);
        w.Font = TrayMenu.PreviewMenuFont;
        ToolStripMenuItem c2, m2;
        SampleTray(w.Items, true, out c2, out m2);
        TrayMenu.Decorate(w);
        ClassicOne(outDir, "tray-menu-warn", w, null, null, false);
        w.Dispose();
        t.Menu.Dispose();
    }

    static void ClassicOne(string outDir, string name, ToolStripDropDown top, ToolStripMenuItem sub, ToolStripMenuItem sub2, bool left)
    {
        int m = 36, ov = 3;
        Size z0 = Laid(top), z1 = sub != null ? Laid(sub.DropDown) : Size.Empty, z2 = sub2 != null ? Laid(sub2.DropDown) : Size.Empty;
        int x0 = left ? m + z1.Width + z2.Width - 2 * ov : m;
        var r0 = new Rectangle(x0, m, z0.Width, z0.Height);
        Rectangle r1 = Rectangle.Empty, r2 = Rectangle.Empty;
        if (sub != null) r1 = new Rectangle(left ? r0.Left - z1.Width + ov : r0.Right - ov, TrayMenu.AlignedTop(r0.Top + sub.Bounds.Top, sub.DropDown), z1.Width, z1.Height);
        if (sub2 != null) r2 = new Rectangle(left ? r1.Left - z2.Width + ov : r1.Right - ov, TrayMenu.AlignedTop(r1.Top + sub2.Bounds.Top, sub2.DropDown), z2.Width, z2.Height);
        var sc = new MenuScene { K = 1, W = Math.Max(r0.Right, Math.Max(r1.Right, r2.Right)) + m, H = Math.Max(r0.Bottom, Math.Max(r1.Bottom, r2.Bottom)) + m };
        sc.Content = null;
        sc.Menus.Add(new MenuAt { Menu = top, At = r0 });
        if (sub != null) sc.Menus.Add(new MenuAt { Menu = sub.DropDown, At = r1 });
        if (sub2 != null) sc.Menus.Add(new MenuAt { Menu = sub2.DropDown, At = r2 });
        sc.Hot = sub2 ?? sub;
        using (var bmp = ComposeOn(sc, delegate(Graphics g) { Wallpaper(g, sc.W, sc.H); }))
            bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
    }

    /// Compose with a custom backdrop painter (the classic wallpaper).
    static Bitmap ComposeOn(MenuScene sc, Action<Graphics> backdrop)
    {
        var old = sc.Content;
        sc.Content = delegate(Graphics g) { backdrop(g); if (old != null) old(g); };
        return Compose(sc);
    }

    // ------------------------------------------------------------------ Settings menus
    /// A piece of the Settings window (title + a grouped card holding control c), drawn at its place.
    static Action<Graphics> CardWith(Control c, Rectangle card, string label, string title, float k)
    {
        return delegate(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var win = new RectangleF(card.X - 20 * k, card.Y - 54 * k, card.Width + 40 * k, card.Height + 54 * k + 22 * k);
            using (var p = Theme.Rounded(win, 12 * k))
            {
                using (var b = new SolidBrush(Theme.Mac.Window)) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255), 1f)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, title, MacUi.Font(15, 600, k), new Rectangle((int)(win.X + 20 * k), (int)(win.Y + 14 * k), (int)win.Width, (int)(26 * k)), Theme.Mac.Label,
                                  TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            using (var p = Theme.Rounded(card, Theme.Mac.RadiusCard * k))
            using (var b = new SolidBrush(Theme.Mac.Group))
                g.FillPath(b, p);
            TextRenderer.DrawText(g, label, MacUi.Body(k), new Rectangle(card.X + (int)(14 * k), card.Y, card.Width, card.Height), Theme.Mac.Label,
                                  TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            using (var b = new Bitmap(c.Width, c.Height))
            {
                c.DrawToBitmap(b, new Rectangle(0, 0, c.Width, c.Height));
                g.DrawImageUnscaled(b, c.Left, c.Top);
            }
        };
    }

    /// A Settings pop-up button (keyboard style) with its menu open: the ticked item's text lands on
    /// the button's text, the menu reaches the button's right edge.
    static MenuScene PopupScene(Form host, float k, bool bright)
    {
        var pop = new MacPopup(new[] { "spiral", "qwerty", "petals" }, 100);
        host.Controls.Add(pop);
        MacUi.Adopt(pop, k);
        pop.SelectedItem = "petals";
        pop.Size = pop.Preferred;
        int m = (int)(40 * k);
        var card = new Rectangle(m + (int)(20 * k), (int)(120 * k), (int)(400 * k), (int)(44 * k));
        pop.Location = new Point(card.Right - pop.Width - (int)(10 * k), card.Y + (card.Height - pop.Height) / 2);
        Point at;
        var menu = pop.PrepareMenu(out at);
        Laid(menu);
        var r = new Rectangle(pop.Left + at.X, pop.Top + at.Y, menu.Width, menu.Height);
        var sc = new MenuScene { K = k, Bright = bright, W = card.Right + m + (int)(80 * k), H = Math.Max(card.Bottom, r.Bottom) + (int)(90 * k) };
        sc.Content = CardWith(pop, card, "On-screen keyboard", "Gamepad", k);
        sc.Menus.Add(new MenuAt { Menu = menu, At = r });
        sc.Hot = menu.Items[1];
        sc.Cleanup = delegate { host.Controls.Remove(pop); pop.Dispose(); };
        return sc;
    }

    static string[] PadPresetList()
    {
        try
        {
            var f = typeof(SettingsWindow).GetField("PadPresets", BindingFlags.NonPublic | BindingFlags.Static);
            var v = f != null ? f.GetValue(null) as string[] : null;
            if (v != null) return v;
        }
        catch (Exception fx) { Fault.Note("preview pad presets", fx); }
        return new[] { "none", MacUi.Head("Mouse"), "left-click", "right-click", MacUi.Head("Keys"), "tap Enter", "tap Escape" };
    }

    /// The long sectioned pad-action list (a combo's presets) in a too-short space: scroll arrows
    /// top and bottom, scrolled down to a section header.
    static MenuScene PadListScene(Form host, float k, bool bright)
    {
        var cb = new MacCombo(PadPresetList(), "tap MediaPlayPause", 240);
        host.Controls.Add(cb);
        MacUi.Adopt(cb, k);
        cb.Size = cb.Preferred;
        int m = (int)(40 * k);
        var card = new Rectangle(m + (int)(20 * k), m + (int)(54 * k), (int)(470 * k), (int)(44 * k));
        cb.Location = new Point(card.Right - cb.Width - (int)(10 * k), card.Y + (card.Height - cb.Height) / 2);
        Point at;
        var menu = cb.PrepareMenu(out at);
        Laid(menu);
        int tall = (int)(330 * k);
        Scrolled(menu, tall, 9);
        var r = new Rectangle(cb.Left + at.X, cb.Top + at.Y, menu.Width, menu.Height);
        var sc = new MenuScene { K = k, Bright = bright, W = card.Right + m + (int)(40 * k), H = r.Bottom + m };
        sc.Content = CardWith(cb, card, "A button", "Pad buttons", k);
        sc.Menus.Add(new MenuAt { Menu = menu, At = r });
        foreach (ToolStripItem it in menu.Items) if (it.Text == "tap Win+D") sc.Hot = it;
        sc.Cleanup = delegate { host.Controls.Remove(cb); cb.Dispose(); };
        return sc;
    }

    /// Makes a drop-down behave as if the screen only had room for `height` px: scroll buttons on,
    /// then scrolled down `steps` rows (what WinForms does when a list is taller than the screen).
    static void Scrolled(ToolStripDropDownMenu menu, int height, int steps)
    {
        var bf = BindingFlags.NonPublic | BindingFlags.Instance;
        var req = typeof(ToolStripDropDownMenu).GetProperty("RequiresScrollButtons", bf);
        var scroll = typeof(ToolStripDropDownMenu).GetMethod("ScrollInternal", bf, null, new[] { typeof(bool) }, null);
        menu.AutoSize = false;
        menu.Size = new Size(menu.Width, height);
        if (req != null) req.SetValue(menu, true, null);
        menu.PerformLayout();
        if (scroll != null) for (int i = 0; i < steps; i++) scroll.Invoke(menu, new object[] { false });
        // the arrows are child windows WinForms only shows with the menu: show them for the picture
        foreach (string name in new[] { "UpScrollButton", "DownScrollButton" })
        {
            var p = typeof(ToolStripDropDownMenu).GetProperty(name, bf);
            var host = p != null ? p.GetValue(menu, null) as ToolStripControlHost : null;
            if (host != null && host.Control != null) { host.Control.Bounds = host.Bounds; host.Control.Visible = true; }
        }
        TrayMenu.TintScrollButtons(menu);                // as Opened does on screen
        menu.Invalidate();
    }

    /// The text-field menu (Undo / Cut / Copy / Paste / Delete / Select All) opened on a field,
    /// nothing selected: Cut, Copy and Delete greyed out.
    static MenuScene EditScene(Form host, float k, bool bright)
    {
        var tf = new MacTextField("Headset Microphone (USB)", 240);
        host.Controls.Add(tf);
        MacUi.Adopt(tf, k);
        tf.Size = tf.Preferred;
        int m = (int)(40 * k);
        var card = new Rectangle(m + (int)(20 * k), m + (int)(54 * k), (int)(440 * k), (int)(44 * k));
        tf.Location = new Point(card.Right - tf.Width - (int)(10 * k), card.Y + (card.Height - tf.Height) / 2);
        var menu = MacTextField.EditMenu;
        TrayMenu.MarkSettings(menu, k);
        menu.Font = MacUi.Body(k);
        // Undo, -, Cut, Copy, Paste, Delete, -, Select All
        bool[] on = { true, true, false, false, true, false, true, true };
        for (int i = 0; i < menu.Items.Count && i < on.Length; i++) menu.Items[i].Enabled = on[i];
        TrayMenu.Decorate(menu);
        menu.MinimumSize = Size.Empty;
        Laid(menu);
        var r = new Rectangle(tf.Left + (int)(96 * k), tf.Top + tf.Height / 2, menu.Width, menu.Height);
        var sc = new MenuScene { K = k, Bright = bright, W = r.Right + m, H = r.Bottom + m };
        sc.Content = CardWith(tf, card, "Microphone", "General", k);
        sc.Menus.Add(new MenuAt { Menu = menu, At = r });
        sc.Hot = menu.Items[4];                          // Paste
        sc.Cleanup = delegate { host.Controls.Remove(tf); tf.Dispose(); };
        return sc;
    }
}
