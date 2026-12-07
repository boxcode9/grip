// Octo - "--render <folder>": draws the Settings pages, the tray menu and the keyboards to PNG files
// (proof screenshots without popping anything up on screen). Reads the ini, never writes it.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

static partial class Preview
{
    // Liquid Glass overhaul: each surface adds its renders in its own file (PreviewKeyboards.cs, ...).
    static partial void RenderKeyboards(string outDir);
    static partial void RenderOverlays(string outDir);
    static partial void RenderMenus(string outDir);
    static partial void RenderSettings(string outDir);
    static partial void RenderGlass(string outDir);

    public static int Render(string dir, string outDir)
    {
        Directory.CreateDirectory(outDir);
        RenderTrayIcons(outDir);
        RenderTrayMenu(outDir);
        string ini = Path.Combine(dir, "octo.ini");
        using (var s = new SettingsWindow(ini))
        {
            s.StartPosition = FormStartPosition.Manual;
            s.Location = new Point(-20000, -20000);
            s.ShowInTaskbar = false;
            s.Opacity = 0;
            s.Show();
            s.DefaultGroups();                  // render what a first open looks like, whatever this PC remembers
            string[] names = { "settings-1-mouse", "settings-2-gamepad", "settings-3-pad-buttons", "settings-4-general" };
            for (int i = 0; i < s.PageCount && i < names.Length; i++)
            {
                s.ShowPage(i);
                Application.DoEvents();
                Save(s, Path.Combine(outDir, names[i] + ".png"));
            }
            s.Close();
        }
        // Keyboards are see-through: drawn over a busy sample backdrop so the transparency shows.
        Petals(outDir, "keyboard-petals", new KbView { Petal = 1, Echo = "hello wor" }, new PetalFx { Hints = 1 });
        Petals(outDir, "keyboard-petals-centre", new KbView { Petal = -1, Caps = true, Echo = "Hello wor" }, new PetalFx());
        Petals(outDir, "keyboard-petals-123", new KbView { Petal = 5, Numbers = true, Echo = "call me at 5" }, new PetalFx());
        Petals(outDir, "keyboard-petals-listening", new KbView { Petal = -1, Listening = true, Echo = "hello " }, new PetalFx { Time = 0.3 });
        Petals(outDir, "keyboard-petals-long", new KbView { Petal = 6, Echo = "on the couch, typing on the phone" }, new PetalFx());
        Petals(outDir, "keyboard-petals-empty", new KbView { Petal = -1 }, new PetalFx());
        Petals(outDir, "keyboard-petals-move", new KbView { Petal = -1, Moving = true, Echo = "hello" }, new PetalFx());
        var qv = new QuickView { Sel = 2 };
        var qpc = PadConfig.From(Ini.Parse(File.Exists(ini) ? File.ReadAllText(ini) : ""));
        for (int i = 0; i < 8; i++) qv.Labels[i] = qpc.QuickLabel[i];
        var qpop = new float[8];
        qpop[2] = 1;
        Backdrop(outDir, "quick-menu", QuickMenuOverlay.Render(qv, qpop, 460, 1f));
        Backdrop(outDir, "pointer-ring", PointerRing.Render(220, 0.25f, 1f));
        Device(outDir, "device-phone-stream-1920x1080", 1920, 1080, 1f, true, new KbView { Petal = 2, Echo = "hello from the phone" });
        Device(outDir, "device-tablet-stream-2400x1504", 2400, 1504, 1f, true, new KbView { Petal = 2, Echo = "hello from the tablet" });
        Device(outDir, "device-monitor-2560x1440-100pct", 2560, 1440, 1f, false, new KbView { Petal = 2, Echo = "hello from the monitor" });
        RenderKeyboards(outDir);
        RenderOverlays(outDir);
        RenderMenus(outDir);
        RenderSettings(outDir);
        RenderGlass(outDir);
        RenderGpu(outDir);
        return 0;
    }

    /// A see-through overlay drawn over the same busy sample backdrop as the keyboards.
    static void Backdrop(string outDir, string name, Bitmap overlay)
    {
        using (overlay)
        using (var bmp = new Bitmap(overlay.Width, overlay.Height))
        using (var g = Graphics.FromImage(bmp))
        {
            using (var bg = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, bmp.Width, bmp.Height), Color.FromArgb(40, 90, 160), Color.FromArgb(200, 120, 60), 35f))
                g.FillRectangle(bg, 0, 0, bmp.Width, bmp.Height);
            using (var f = new Font("Segoe UI", 14f, GraphicsUnit.Pixel))     // pixels: same look at any screen scale
            using (var tb = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
                for (int y = 8; y < bmp.Height; y += 24)
                    g.DrawString("Sample window text behind the overlay  ·  claude.exe  ·  12:34", f, tb, 6, y);
            g.DrawImage(overlay, 0, 0, bmp.Width, bmp.Height);
            bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    /// --kbdemo: shows the real petal keyboard (glass from the real screen, real springs) for a few
    /// seconds, saves a screenshot of each state and the frame cost, then closes. Sends no input.
    public static int KeyboardDemo(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var states = new[]
        {
            new KbView { Petal = -1 },
            new KbView { Petal = 1, Echo = "hello wor" },
            new KbView { Petal = 5, Echo = "hello world, typing on the couch" },
            new KbView { Petal = -1, Listening = true, Echo = "hello " },
        };
        var kb = new KeyboardOverlay();
        int i = -1;
        var report = new System.Text.StringBuilder();
        var t = new Timer { Interval = 1100 };
        t.Tick += delegate
        {
            if (i >= 0) Shoot(kb.Bounds, Path.Combine(outDir, "live-" + i + ".png"));
            i++;
            if (i >= states.Length)
            {
                t.Stop();
                report.AppendLine("window " + kb.Bounds);
                report.AppendLine(FrameCost(kb.Bounds));
                kb.HideAnimated();
                var bye = new Timer { Interval = 600 };
                bye.Tick += delegate { bye.Stop(); Application.ExitThread(); };
                bye.Start();
                return;
            }
            kb.Target = states[i];
            if (i == 0) kb.ShowAt();
        };
        t.Start();
        Application.Run();
        File.WriteAllText(Path.Combine(outDir, "live-report.txt"), report.ToString());
        kb.Dispose();
        return 0;
    }

    static void Shoot(Rectangle r, string file)
    {
        try
        {
            using (var b = Glass.Grab(r, 1, true))
                if (b != null) b.Save(file, ImageFormat.Png);
        }
        catch (Exception ex) { Log.Write("app", "kbdemo screenshot failed: " + ex.Message); }
    }

    /// Average time to draw one frame at that window size (what each animation frame costs).
    public static string FrameCost(Rectangle win)
    {
        var v = new KbView { Petal = 2, Echo = "hello world" };
        float k = win.Width / (float)PetalArt.W;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using (var src = GlassSource.FromScreen(Rectangle.Intersect(Screen.FromRectangle(win).Bounds, Rectangle.Inflate(win, win.Width / 3, win.Height / 3)), 20f * k))
        {
            long snap = sw.ElapsedMilliseconds;
            using (var glass = src.Under(win))
            {
                long under = sw.ElapsedMilliseconds - snap;
                long u0 = sw.ElapsedMilliseconds;
                using (src.Under(win)) { }
                under = sw.ElapsedMilliseconds - u0;            // a warm call (the first one pays GDI+ start-up)
                var fx = new PetalFx { Glass = glass, Lum = src.Lum };
                var pop = new float[8];
                using (KeyboardOverlay.Render(v, pop, win.Width, win.Height, k, fx)) { }      // builds the cached layers
                string r = "snapshot " + snap + " ms, cut to window " + under + " ms, k=" + k.ToString("0.00");
                r += "\nsettled frame " + Cost(delegate(int n) { pop[2] = 1; fx.Rise = 0; }, v, pop, win, k, fx);
                r += "\npetal popping " + Cost(delegate(int n) { pop[2] = n / 20f; fx.Rise = 0; }, v, pop, win, k, fx);
                r += "\nopening (rise) " + Cost(delegate(int n) { pop[2] = 1; fx.Rise = 14 - 0.7f * n; }, v, pop, win, k, fx);
                r += "\nlistening " + Cost(delegate(int n) { pop[2] = 0; fx.Rise = 0; fx.Listen = 1; fx.Time = n * 0.016; }, new KbView { Petal = -1, Listening = true, Echo = "hello" }, pop, win, k, fx);
                return r;
            }
        }
    }

    static string Cost(Action<int> setup, KbView v, float[] pop, Rectangle win, float k, PetalFx fx)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int n = 0; n < 20; n++)
        {
            setup(n);
            using (KeyboardOverlay.Render(v, pop, win.Width, win.Height, k, fx)) { }
        }
        fx.Listen = -1;
        return (sw.ElapsedMilliseconds / 20.0).ToString("0.0") + " ms";
    }

    /// A desktop like the mockup's: a blue window, a white one and an orange one, full of text
    /// (the white one is the hard case for white-on-glass text).
    static void Desktop(Graphics g, int w, int h, float fs)
    {
        g.Clear(Color.FromArgb(243, 243, 245));
        using (var blue = new SolidBrush(Color.FromArgb(61, 111, 181))) g.FillRectangle(blue, 0, 0, w * 0.26f, h);
        using (var orange = new SolidBrush(Color.FromArgb(201, 119, 58))) g.FillRectangle(orange, w * 0.80f, 0, w * 0.2f + 1, h);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        using (var f = new Font("Segoe UI", fs, GraphicsUnit.Pixel))
        using (var grey = new SolidBrush(Color.FromArgb(74, 74, 74)))
            for (float y = fs * 0.8f; y < h; y += fs * 1.7f)
            {
                g.DrawString("Sample window text", f, Brushes.White, fs * 0.6f, y);
                g.DrawString("Sample window text behind the keyboard  ·  claude.exe  ·  12:34  ·  more text here", f, grey, w * 0.26f + fs * 0.6f, y);
                g.DrawString("more text here", f, Brushes.White, w * 0.80f + fs * 0.6f, y);
            }
    }

    /// The petal keyboard at size 1.0 over the sample desktop, with real frosted glass made from it.
    static void Petals(string outDir, string name, KbView v, PetalFx fx)
    {
        Size ls = KeyboardOverlay.LogicalSize;
        int w = ls.Width, h = ls.Height;
        using (var bmp = new Bitmap(w, h))
        {
            using (var g = Graphics.FromImage(bmp)) Desktop(g, w, h, 14f);
            using (var src = GlassSource.FromImage(bmp, new Rectangle(0, 0, w, h), 20f))
            using (var glass = src.Under(new Rectangle(0, 0, w, h)))
            {
                fx.Glass = glass;
                fx.Lum = src.Lum;
                using (var kb = KeyboardOverlay.Render(v, w, h, 1f, fx))
                using (var g = Graphics.FromImage(bmp))
                    g.DrawImage(kb, new Rectangle(0, 0, w, h));
            }
            bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    /// The keyboard as it would appear on a whole screen of that size (shrunk to 1200 px wide to view).
    /// stream: a Rubylight / Parsec streaming display (keyboard_size_stream, default 1.5); else Windows scaling dpi.
    static void Device(string outDir, string name, int sw, int sh, float dpi, bool stream, KbView v)
    {
        Size ls = KeyboardOverlay.LogicalSize;
        int bar = (int)(48 * dpi);
        float want = stream ? v.StreamSize * KeyboardOverlay.StreamFactor(sh) : dpi * v.Size;
        float k = UiScale.Fit(want, sw, sh - bar, ls.Width, ls.Height, 0.96f);
        int w = (int)(ls.Width * k), h = (int)(ls.Height * k);
        int x0 = (sw - w) / 2, y0 = sh - bar - h - (int)((stream ? 24 : 0) * k);
        using (var screen = new Bitmap(sw, sh))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, sw, sh, 15f * dpi);
            using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, sw, sh), 20f * k))
            using (var glass = src.Under(new Rectangle(x0, y0, w, h)))
            {
                var fx = new PetalFx { Glass = glass, Lum = r => src.Lum(new RectangleF(r.X + x0, r.Y + y0, r.Width, r.Height)) };
                using (var kb = KeyboardOverlay.Render(v, w, h, k, fx))
                using (var g = Graphics.FromImage(screen))
                    g.DrawImage(kb, new Rectangle(x0, y0, w, h));
            }
            float view = 1200f / sw;
            using (var small = new Bitmap(1200, (int)(sh * view)))
            using (var g2 = Graphics.FromImage(small))
            {
                g2.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g2.DrawImage(screen, 0, 0, small.Width, small.Height);
                small.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
            }
        }
    }

    static void Keyboard(string outDir, string name, KbView v)
    {
        Size ls = KeyboardOverlay.LogicalSize;
        int w = ls.Width, h = ls.Height;
        using (var kb = KeyboardOverlay.Render(v, w, h, 1f))
        using (var bmp = new Bitmap(w, h))
        using (var g = Graphics.FromImage(bmp))
        {
            using (var bg = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(40, 90, 160), Color.FromArgb(200, 120, 60), 35f))
                g.FillRectangle(bg, 0, 0, w, h);
            using (var f = new Font("Segoe UI", 14f, GraphicsUnit.Pixel))     // pixels: same look at any screen scale
            using (var tb = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
                for (int y = 8; y < h; y += 24)
                    g.DrawString("Sample window text behind the keyboard  ·  claude.exe  ·  12:34", f, tb, 6, y);
            g.DrawImage(kb, 0, 0, w, h);
            bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    /// tray-<mode>-<size>.png at the Windows tray sizes (100/125/150/200 %), comparable 1:1 with
    /// brand\out\octo-<mode>-<size>.png, plus the gamepad-dot variant at 16 and 20 px.
    static void RenderTrayIcons(string outDir)
    {
        string[] modes = { "dictation", "scaling", "other", "paused" };
        int[] sizes = { 16, 20, 24, 32 };
        foreach (string m in modes)
        {
            bool paused = m == "paused";
            Color tint = paused ? TrayArt.Paused : TrayArt.For(m);
            foreach (int n in sizes)
            {
                using (var b = TrayArt.TrayBitmap(n, tint, paused, Color.Empty))
                    b.Save(Path.Combine(outDir, "tray-" + m + "-" + n + ".png"), ImageFormat.Png);
            }
        }
        foreach (int n in new[] { 16, 20 })
        {
            using (var b = TrayArt.TrayBitmap(n, TrayArt.Dictation, false, TrayArt.Pad))
                b.Save(Path.Combine(outDir, "tray-dictation-" + n + "-paddot.png"), ImageFormat.Png);
        }
    }

    // ------------------------------------------------------------------ tray menu
    /// tray-menu*.png: the tray menu with sample state, alone and with each submenu open. Mirrors the
    /// layout Program.BuildMenu() builds (no handlers); nothing is shown on screen.
    static void RenderTrayMenu(string outDir)
    {
        using (var menu = new ContextMenuStrip())
        {
            TrayMenu.Apply(menu);
            ToolStripMenuItem couch, more;
            SampleTray(menu.Items, false, out couch, out more);
            TrayMenu.Decorate(menu);

            Compose(outDir, "tray-menu", menu, null, null, false);
            Compose(outDir, "tray-menu-more", menu, more, null, false);
            Compose(outDir, "tray-menu-more-left", menu, more, null, true);   // near a screen's right edge: opens left
        }
    }

    public static string MenuTest()
    {
        var sb = new System.Text.StringBuilder();
        using (var menu = new ContextMenuStrip())
        {
            TrayMenu.Apply(menu);
            menu.Opacity = 0;
            menu.Items.Add(Item("Settings…", false));
            var pad = Item("Gamepad", false);
            pad.DropDownItems.Add(Item("Pad mouse on  (View + Start, Ctrl+Alt+G)", true));
            var kb = Item("On-screen keyboard style", false);
            kb.DropDownItems.Add(Item("Spiral", false));
            kb.DropDownItems.Add(Item("QWERTY with a long enough name", false));
            kb.DropDownItems.Add(Item("Petals", true));
            pad.DropDownItems.Add(kb);
            menu.Items.Add(pad);
            menu.Items.Add(Item("Exit", false));
            TrayMenu.Decorate(menu);
            pad.DropDown.Opacity = 0;
            kb.DropDown.Opacity = 0;
            var scr = Screen.PrimaryScreen.WorkingArea;
            foreach (var screen in Screen.AllScreens) sb.AppendLine("screen " + screen.DeviceName + " work " + screen.WorkingArea);
            var at = new Point(scr.Right - 40, scr.Top + scr.Height / 2);
            IntPtr fg0 = GetForegroundWindow();
            // an invisible, never-activated anchor window on the primary screen stands in for the tray
            // (the pointer is never touched, the window in front keeps the keyboard)
            var anchor = new QuietAnchor { StartPosition = FormStartPosition.Manual, Location = new Point(scr.Right - 200, scr.Top + 100), Size = new Size(100, 100),
                                           ShowInTaskbar = false, Opacity = 0, FormBorderStyle = FormBorderStyle.None };
            anchor.Show();
            menu.Show(anchor, anchor.PointToClient(at));
            Application.DoEvents();
            pad.ShowDropDown();
            Application.DoEvents();
            kb.ShowDropDown();
            Application.DoEvents();
            sb.AppendLine("menu " + menu.Bounds);
            sb.AppendLine("sub  " + pad.DropDown.Bounds + " side " + pad.DropDownDirection);
            sb.AppendLine("sub2 " + kb.DropDown.Bounds + " side " + kb.DropDownDirection);
            bool ok = pad.DropDown.Bounds.Right <= scr.Right && kb.DropDown.Bounds.Right <= scr.Right && menu.Bounds.Right <= scr.Right;
            sb.AppendLine(ok ? "PASS all on the primary screen" : "FAIL something went past the primary screen's right edge");
            menu.Close();
            Application.DoEvents();
            MenuPours(sb, menu, pad, anchor, at);
            MenuFlip(sb, anchor);
            MenuLatency(sb, "test menu", menu, delegate { return pad; }, anchor, scr);
            using (var tray = LatencyTray(false)) MenuLatency(sb, "tray menu", tray, delegate { return PadOf(tray); }, anchor, scr);
            using (var tray = LatencyTray(true)) MenuLatency(sb, "tray menu rebuilt on open (as the app does)", tray, delegate { return PadOf(tray); }, anchor, scr);
            IntPtr fg1 = GetForegroundWindow();
            // only this process taking the foreground is the harness's doing (H9 may switch windows meanwhile)
            uint fgPid = 0;
            if (fg1 != IntPtr.Zero) GetWindowThreadProcessId(fg1, out fgPid);
            // (no foreground window at all afterwards: the harness's windows took it and went away)
            bool ours = fg1 != fg0 && (fg1 == IntPtr.Zero || fgPid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id);
            sb.AppendLine(fg0 == fg1 ? "PASS the window in front kept the focus"
                        : ours ? "FAIL this test took the foreground (" + fg0 + " -> " + fg1 + ")"
                        : "PASS no window of this test took the focus (the foreground window changed to another program's meanwhile: " + fg0 + " -> " + fg1 + ")");
            anchor.Close();
            anchor.Dispose();
        }
        return sb.ToString();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int cmd);

    /// Is window a above window b in the z-order?
    static bool IsAbove(IntPtr a, IntPtr b)
    {
        IntPtr h = b;
        for (int i = 0; i < 4000 && h != IntPtr.Zero; i++)
        {
            h = GetWindow(h, 3 /*GW_HWNDPREV*/);
            if (h == a) return true;
        }
        return false;
    }

    static bool PumpUntil(Func<bool> done, int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms && !done()) { Application.DoEvents(); System.Threading.Thread.Sleep(2); }
        return done();
    }

    /// The liquid motion of real menu windows, with nothing shown: the menus stay invisible and their
    /// ghosts hidden, everything else is the path a tray menu takes (picture, drop, pour on the render
    /// thread, landing, a submenu out of its row, the drain on close).
    static void MenuPours(System.Text.StringBuilder sb, ContextMenuStrip menu, ToolStripMenuItem pad, Form anchor, Point at)
    {
        bool keep = LiquidGhost.TestKeepHidden, inv = MenuMotion.PourInvisible;
        LiquidGhost.TestKeepHidden = true;
        MenuMotion.PourInvisible = true;
        try
        {
            if (!Liquid.On) { sb.AppendLine("liquid: off here (no GPU, or animations / transparency off): pours not run"); return; }
            int p0 = LiquidGhost.Poured, l0 = LiquidGhost.Landed, d0 = LiquidGhost.Drained, r0 = LiquidGhost.Reversed, late0 = LiquidGhost.Late;
            menu.Show(anchor, anchor.PointToClient(at));
            var g = LiquidGhost.Of(menu);
            bool began = LiquidGhost.Poured == p0 + 1 && g != null;
            string first = began ? "from " + g.PourForTest.From + " to " + g.PourForTest.To + " in " + (g.PourForTest.Sec * 1000).ToString("0") + " ms, start cost " + MenuMotion.LastPourMs.ToString("0.0") + " ms, picture " + (MenuMotion.LastFaceBlank ? "BLANK" : "drawn") : "none";
            bool faceOk = !MenuMotion.LastFaceBlank;
            bool landed = PumpUntil(delegate { return LiquidGhost.Landed == l0 + 1; }, 2000);
            bool idle = PumpUntil(delegate { return LiquidGhost.LiveForTest == 0; }, 1000);
            sb.AppendLine("liquid root menu: " + first + ", landed " + landed + ", ghost freed " + idle);
            pad.ShowDropDown();
            var gs = LiquidGhost.Of(pad.DropDown);
            bool sub = LiquidGhost.Poured == p0 + 2 && gs != null;
            float ks = TrayMenu.ScaleOf(menu);             // the slit is 12 px wide and a row high, at the menu's scale
            bool slit = sub && gs.PourForTest.LeadX && gs.PourForTest.From.Width <= 12 * ks + 0.5f && gs.PourForTest.From.Height < 40 * ks;
            string second = sub ? "from " + gs.PourForTest.From + " to " + gs.PourForTest.To + ", start cost " + MenuMotion.LastPourMs.ToString("0.0") + " ms, picture " + (MenuMotion.LastFaceBlank ? "BLANK" : "drawn") : "none";
            faceOk &= !MenuMotion.LastFaceBlank;
            // closed while the submenu still pours in: that one turns round, the root drains
            menu.Close();
            bool turned = LiquidGhost.Reversed == r0 + 1, drained = LiquidGhost.Drained == d0 + 1;
            bool idle2 = PumpUntil(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
            sb.AppendLine("liquid submenu: " + second + ", a slit on the row's side " + slit);
            sb.AppendLine("liquid close: submenu turned round " + turned + ", root drained " + drained + ", ghosts freed " + idle2 + ", late " + (LiquidGhost.Late - late0) + ", broken " + Liquid.Broken);
            bool ok = began && landed && idle && sub && slit && faceOk && turned && drained && idle2 && LiquidGhost.Late == late0 && !Liquid.Broken && menu.Opacity == 0;
            sb.AppendLine(ok ? "PASS real menus pour open, a submenu pours out of its row, both go on close" : "FAIL liquid motion of real menus");

            // a third-level menu may open over the root (flipped at a screen edge): its ghost has to be
            // above every menu window of the tree, or the pour plays behind the root (seen 12-05)
            menu.Show(anchor, anchor.PointToClient(at));
            PumpUntil(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
            pad.ShowDropDown();
            PumpUntil(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
            ToolStripMenuItem kb = null;
            foreach (ToolStripItem it in pad.DropDownItems) { var mi = it as ToolStripMenuItem; if (mi != null && mi.HasDropDownItems) kb = mi; }
            bool above = false, third = false;
            if (kb != null)
            {
                int p3 = LiquidGhost.Poured;
                kb.ShowDropDown();
                Application.DoEvents();
                var g3 = LiquidGhost.Of(kb.DropDown);
                third = LiquidGhost.Poured == p3 + 1 && g3 != null;
                above = third && IsAbove(g3.Handle, menu.Handle) && IsAbove(g3.Handle, pad.DropDown.Handle);
                sb.AppendLine("liquid third level: poured " + third + ", its ghost above the root and the submenu " + above);
            }
            menu.Close();
            PumpUntil(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
            sb.AppendLine(third && above ? "PASS a third-level menu's pour plays above the menus it opens over" : "FAIL a third-level menu's ghost is under the menu tree");
        }
        catch (Exception ex) { sb.AppendLine("FAIL liquid motion of real menus: " + ex); }
        finally
        {
            LiquidGhost.TestKeepHidden = keep;
            MenuMotion.PourInvisible = inv;
        }
    }

    /// Open latency of an (invisible) menu at the bottom-right of the work area, where a tray menu
    /// opens: Show + first paint, and a submenu's, per glass level (median of 7 opens after a warm-up).
    static void MenuLatency(System.Text.StringBuilder sb, string what, ContextMenuStrip menu, Func<ToolStripMenuItem> padOf, Form anchor, Rectangle work)
    {
        float saved = Glass.Level;
        var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
        var areaF = typeof(TrayMenu).GetField("LastSnapshotArea", bf);
        var hitF = typeof(TrayMenu).GetField("EarlyHits", bf);
        var missF = typeof(TrayMenu).GetField("EarlyMisses", bf);
        var at = anchor.PointToClient(new Point(work.Right - 60, work.Bottom - 8));
        try
        {
            foreach (int level in new[] { 35, 0, 100 })
            {
                Glass.Configure(level, false);
                var open = new System.Collections.Generic.List<double>();
                var sub = new System.Collections.Generic.List<double>();
                var snap = new System.Collections.Generic.List<double>();
                var chrome = new System.Collections.Generic.List<double>();
                string area = "";
                for (int i = 0; i < 8; i++)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    menu.Show(anchor, at);
                    menu.Update();
                    double t0 = sw.Elapsed.TotalMilliseconds;
                    long s0 = TrayMenu.LastSnapshotMs, c0 = TrayMenu.LastChromeMs;
                    if (areaF != null) area = areaF.GetValue(null).ToString();
                    Application.DoEvents();
                    var pad = padOf();
                    sw.Restart();
                    pad.ShowDropDown();
                    pad.DropDown.Update();
                    double t1 = sw.Elapsed.TotalMilliseconds;
                    menu.Close();
                    Application.DoEvents();
                    if (i == 0) continue;                       // warm-up (JIT, first shadow / shape)
                    open.Add(t0); sub.Add(t1); snap.Add(s0); chrome.Add(c0);
                }
                sb.AppendLine(what + " " + menu.Size.Width + "x" + menu.Size.Height + ", level " + level + ": open " + Median(open) + " ms (snapshot " + Median(snap) + ", chrome " + Median(chrome) +
                              "), submenu " + Median(sub) + " ms" + (area.Length > 0 ? ", snapshot area " + area : "") +
                              (hitF != null ? ", early snapshot used " + hitF.GetValue(null) + "/" + ((int)hitF.GetValue(null) + (int)missF.GetValue(null)) : ""));
                if (hitF != null) { hitF.SetValue(null, 0); missF.SetValue(null, 0); }
            }
        }
        finally { Glass.Configure((int)Math.Round(saved * 100), false); }
    }

    static string Median(System.Collections.Generic.List<double> v)
    {
        if (v.Count == 0) return "-";
        v.Sort();
        return v[v.Count / 2].ToString("0.0");
    }

    static ToolStripMenuItem Head(string text)
    {
        var it = new ToolStripMenuItem(text);
        it.Enabled = false;
        it.Tag = TrayMenu.HeaderTag;
        return it;
    }

    static ToolStripMenuItem Item(string text, bool check)
    {
        var it = new ToolStripMenuItem(text);
        it.Checked = check;
        return it;
    }

    /// Lays out a (never shown) menu and paints it into a bitmap.
    static Bitmap Snap(ToolStripDropDown d)
    {
        IntPtr h = d.Handle;                 // a hidden popup window, so WM_PRINT has something to paint
        d.PerformLayout();
        Size sz = d.Size;
        var bmp = new Bitmap(sz.Width, sz.Height, PixelFormat.Format32bppArgb);
        d.DrawToBitmap(bmp, new Rectangle(Point.Empty, sz));
        return bmp;
    }

    static Size Laid(ToolStripDropDown d) { IntPtr h = d.Handle; d.PerformLayout(); return d.Size; }

    /// The old Windows 11-style tray-menu*.png (a fixed 8 px panel drawn over the picture) is no
    /// longer written: PreviewMenus.ClassicTray writes the same names (docs\make-screens.py reads
    /// tray-menu, -mouse, -gamepad, -mouse-always) from the real Liquid Glass path: the window's
    /// exact region, its glass, and its shadow window with the antialiased corners.
    static void Compose(string outDir, string name, ToolStripDropDown top, ToolStripMenuItem sub, ToolStripMenuItem sub2, bool left)
    {
    }

    /// A wallpaper-like backdrop (deep blue to violet, a warm glow) with a bright window on the left,
    /// so the menu glass shows over both.
    static void Wallpaper(Graphics g, int w, int h)
    {
        using (var bg = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(28, 52, 120), Color.FromArgb(96, 40, 120), 35f))
            g.FillRectangle(bg, 0, 0, w, h);
        using (var path = new System.Drawing.Drawing2D.GraphicsPath())
        {
            path.AddEllipse(w * 0.45f, h * 0.35f, w * 0.8f, h * 0.9f);
            using (var pb = new System.Drawing.Drawing2D.PathGradientBrush(path) { CenterColor = Color.FromArgb(200, 240, 120, 60), SurroundColors = new[] { Color.FromArgb(0, 240, 120, 60) } })
                g.FillPath(pb, path);
        }
        using (var win = new SolidBrush(Color.FromArgb(245, 245, 247))) g.FillRectangle(win, -10, h * 0.18f, w * 0.30f, h * 0.9f);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        using (var f = new Font("Segoe UI", 13f, GraphicsUnit.Pixel))
        using (var grey = new SolidBrush(Color.FromArgb(80, 80, 84)))
            for (float y = h * 0.18f + 14; y < h; y += 22)
                g.DrawString("Sample window text · claude.exe", f, grey, 8, y);
    }

    static void Panel(Graphics g, Bitmap b, Rectangle r)
    {
        float rad = 8f;
        for (int i = 10; i >= 1; i--)                                  // soft shadow (Windows 11 draws this for real menus)
            using (var path = Theme.Rounded(new RectangleF(r.X - i + 2, r.Y - i + 7, r.Width + 2 * i - 4, r.Height + 2 * i - 4), rad + i))
            using (var sb = new SolidBrush(Color.FromArgb(9, 0, 0, 0)))
                g.FillPath(sb, path);
        using (var path = Theme.Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), rad))
        using (var tb = new TextureBrush(b))
        {
            tb.TranslateTransform(r.X, r.Y);
            g.FillPath(tb, path);
            using (var p = new Pen(Color.FromArgb(46, 255, 255, 255))) g.DrawPath(p, path);
        }
    }

    static void Save(Control c, string path)
    {
        using (var bmp = new Bitmap(c.Width, c.Height))
        {
            c.DrawToBitmap(bmp, new Rectangle(0, 0, c.Width, c.Height));
            bmp.Save(path, ImageFormat.Png);
        }
    }
}
