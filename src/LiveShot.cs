// Grip - "--settingsshot <folder>": the REAL Settings window on a real screen for a couple of seconds
// (live DWM acrylic, Windows 11 corners, the custom chrome), screenshotted, then closed. Proof that the
// offscreen --render composites match what Windows actually draws.
// Never moves the pointer or sends input. The window takes focus only when the PC has been idle for
// 2+ minutes (the acrylic only shows on an active window), and the old foreground window gets it back.
// Prefers a secondary screen. Reads the ini, never writes it.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class LiveShot
{
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);

    static int IdleSeconds()
    {
        var li = new LASTINPUTINFO();
        li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
        if (!GetLastInputInfo(ref li)) return 0;
        return (int)(((uint)Environment.TickCount - li.dwTime) / 1000);
    }

    static void Pump(int ms)
    {
        var t = System.Diagnostics.Stopwatch.StartNew();
        while (t.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(10); }
    }

    /// H9 said go: the window takes the focus without waiting for an idle PC.
    internal static bool Go;
    /// "primary": on the primary screen (180 Hz) instead of the first other one (round 8).
    internal static bool OnPrimary;

    public static int Settings(string iniPath, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        Screen scr = Screen.PrimaryScreen;
        if (!OnPrimary) foreach (var s in Screen.AllScreens) if (!s.Primary) { scr = s; break; }
        int idle = IdleSeconds();
        bool activate = idle >= 120 || Go;
        IntPtr prev = GetForegroundWindow();
        log.AppendLine("screen " + scr.DeviceName + " work " + scr.WorkingArea + ", idle " + idle + " s, activate " + activate);

        var hook = SettingsWindow.ConfirmHook;
        SettingsWindow.RenderMode = !activate;                 // shown without taking focus
        SettingsWindow.ConfirmHook = delegate { return MacSheetChoice.DontSave; };
        int rc = 0;
        try
        {
            using (var w = new SettingsWindow(iniPath))
            {
                w.StartPosition = FormStartPosition.Manual;
                w.ShowInTaskbar = false;
                bool dry = Environment.GetEnvironmentVariable("OCTO_DRY") == "1";   // invisible: placement only
                if (dry) w.Opacity = 0;
                var wa = scr.WorkingArea;
                var at = new Point(wa.X + Math.Max(0, (wa.Width - 920) / 2), wa.Y + Math.Max(0, (wa.Height - 680) / 3));
                w.Location = at;
                w.Pours = !dry;                                 // as the tray's Settings... opens it: poured in
                int poured0 = LiquidGhost.Poured, landed0 = LiquidGhost.Landed, late0 = LiquidGhost.Late;
                w.Show();
                if (activate) w.Activate();
                if (!dry)
                {
                    FramesAt(Rectangle.Inflate(new Rectangle(at, w.Size), 120, 120), scr, outDir, "live-pour-open", new[] { 30, 60, 90, 120, 160, 220, 320, 520 }, log);
                    log.AppendLine("window pour: poured " + (LiquidGhost.Poured - poured0) + " landed " + (LiquidGhost.Landed - landed0) + " late " + (LiquidGhost.Late - late0) +
                                   ", picture by " + WindowPour.LastPicture + ", " + WindowPour.LastOpenMs.ToString("0") + " ms on the UI thread to start, still cloaked " + w.CloakedForTest +
                                   ", liquid on " + Liquid.On);
                }
                Pump(400);
                if (w.Location != at) { log.AppendLine("another app moved it to " + w.Location + ", back to " + at); w.Location = at; }
                Pump(dry ? 200 : 500);
                if (dry) { log.AppendLine("dry " + w.Bounds); w.Close(); File.WriteAllText(Path.Combine(outDir, "live.txt"), log.ToString()); return 0; }
                log.AppendLine("bounds " + w.Bounds + ", dpi " + w.DeviceDpi + ", live acrylic " + w.LiveBackdrop + ", active " + (Form.ActiveForm == w));
                if (!activate) w.ActiveForRender(true);         // paint as active (selection blue) even unfocused

                Shot(w, scr, Path.Combine(outDir, "live-1-mouse.png"), log);
                w.ShowPage(3);
                Pump(300);
                Shot(w, scr, Path.Combine(outDir, "live-4-general.png"), log);
                Motion(w, scr, outDir, activate, log);
                ScrollCosts(w, scr, outDir, log);
                w.ShowPage(3);
                Pump(300);
                var gp = w.GlassPicker;
                int keep = gp.Slider.Value;
                foreach (int v in new[] { 0, 100 })
                {
                    gp.Slider.Value = v;
                    w.ApplyLiveGlass();
                    w.Invalidate(true);
                    Pump(350);
                    Shot(w, scr, Path.Combine(outDir, "live-glass-" + v + ".png"), log);
                }
                gp.Slider.Value = keep;
                w.ApplyLiveGlass();
                w.ShowPage(0);
                w.LightsForRender(0, -1);
                w.Invalidate(true);
                Pump(300);
                Shot(w, scr, Path.Combine(outDir, "live-lights-hover.png"), log);
                w.LightsForRender(-1, -1);
                var last = Rectangle.Inflate(w.Bounds, 120, 120);
                int drained0 = LiquidGhost.Drained;
                w.Close();
                FramesAt(last, scr, outDir, "live-pour-close", new[] { 0, 25, 50, 80, 120, 180, 300 }, log);
                log.AppendLine("window drain: drained " + (LiquidGhost.Drained - drained0) + ", ghosts live " + LiquidGhost.LiveForTest + ", liquid broken " + Liquid.Broken);
            }
        }
        catch (Exception ex) { log.AppendLine("FAILED " + ex); rc = 1; }
        finally
        {
            SettingsWindow.ConfirmHook = hook;
            SettingsWindow.RenderMode = false;
            if (activate && prev != IntPtr.Zero) log.AppendLine("focus back " + SetForegroundWindow(prev));
        }
        File.WriteAllText(Path.Combine(outDir, "live.txt"), log.ToString());
        return rc;
    }

    /// The window's own motion, driven from here (no pointer, no keys), a few screen grabs through each:
    /// a smooth scroll (the repaint in thin bands that used to lose text rows), a page switch, and -
    /// only when the window could take focus - a pop-up menu opening and closing.
    static void Motion(SettingsWindow w, Screen scr, string outDir, bool active, StringBuilder log)
    {
        try
        {
            var pg = w.Page(3);
            pg.ScrollTo(Math.Min(pg.MaxScroll, 330), false);
            Frames(w, scr, outDir, "live-scroll", new[] { 30, 70, 120, 190, 300, 600 }, log);
            pg.ScrollTo(0, false);
            Pump(600);
            w.ShowPage(0);
            Frames(w, scr, outDir, "live-switch", new[] { 15, 60, 110, 200, 450 }, log);
            w.Say("Saved 2 changes. Applies within a second.");
            Frames(w, scr, outDir, "live-status", new[] { 30, 90, 260 }, log);
            if (!active) log.AppendLine("menu: skipped (the window is not active)");
            else MenuShots(w, scr, outDir, log);
            Pump(400);
            Costs(w, log);
        }
        catch (Exception ex) { log.AppendLine("motion FAILED " + ex); }
    }

    // a pop-up menu of the window pouring open and draining shut (the first pop-up on any page, in an open card)
    static void MenuShots(SettingsWindow w, Screen scr, string outDir, StringBuilder log)
    {
        try
        {
            MacPopup pop = null;
            int page = -1;
            for (int i = 0; i < 4 && pop == null; i++)
                foreach (var c in w.Page(i).Cards)
                {
                    if (!c.IsOpen) continue;
                    foreach (var r in c.Rows) if (pop == null && r.Ctl is MacPopup) { pop = (MacPopup)r.Ctl; page = i; }
                }
            if (pop == null) { log.AppendLine("menu: no pop-up in an open card on any page"); return; }
            w.ShowPage(page);
            Pump(500);
            w.Page(page).ScrollIntoView(pop, true);
            Pump(300);
            if (!pop.Visible) { log.AppendLine("menu: the pop-up on page " + page + " is not shown"); return; }
            Point at;
            var menu = pop.PrepareMenu(out at);
            int p0 = LiquidGhost.Poured, l0 = LiquidGhost.Landed, d0 = LiquidGhost.Drained;
            menu.Show(pop, at);
            Frames(w, scr, outDir, "live-menu-open", new[] { 12, 35, 60, 90, 130, 190, 300, 480 }, log);
            log.AppendLine("menu opacity " + menu.Opacity.ToString("0.0000") + ", poured " + (LiquidGhost.Poured - p0) + " landed " + (LiquidGhost.Landed - l0) +
                           ", " + MenuMotion.LastPourMs.ToString("0.0") + " ms on the UI thread to start, old fades shown " + MenuGhosts.Shown);
            menu.Close();
            Frames(w, scr, outDir, "live-menu-close", new[] { 0, 20, 45, 75, 110, 160, 320 }, log);
            log.AppendLine("drained " + (LiquidGhost.Drained - d0) + ", late " + LiquidGhost.Late + ", old fades shown " + MenuGhosts.Shown + " finished " + MenuGhosts.Finished + " refused " + MenuGhosts.Refused);
        }
        catch (Exception ex) { log.AppendLine("menu FAILED " + ex); }
    }

    /// What a frame costs here: the whole first paint after a page switch (every page, then again warm),
    /// and the longest single step while a page scrolls and while a switch settles.
    static void Costs(SettingsWindow w, StringBuilder log)
    {
        var t = new System.Diagnostics.Stopwatch();
        int[] order = { 1, 2, 3, 0, 1, 2, 3, 0 };
        var sb = new StringBuilder("switch, first paint ms:");
        for (int i = 0; i < order.Length; i++)
        {
            t.Restart();
            w.ShowPage(order[i]);
            long shown = t.ElapsedMilliseconds;
            RedrawWindow(w.Handle, IntPtr.Zero, IntPtr.Zero, 0x0100 /*UPDATENOW*/ | 0x0080 /*ALLCHILDREN*/);
            sb.Append(" p" + order[i] + " " + shown + "+" + (t.ElapsedMilliseconds - shown));
            log.AppendLine("  settle p" + order[i] + ": " + Steps(500));
        }
        log.AppendLine(sb.ToString());
        w.ShowPage(3);
        Pump(500);
        var pg = w.Page(3);
        for (int k = 0; k < 2; k++)
        {
            FrameClock.Reset();
            pg.ScrollTo(Math.Min(pg.MaxScroll, 330), false);
            log.AppendLine("scroll down: " + Steps(700) + " | frame clock: " + FrameClock.Report());
            FrameClock.Reset();
            pg.ScrollTo(0, false);
            log.AppendLine("scroll up: " + Steps(700) + " | frame clock: " + FrameClock.Report());
        }
        // a card opening and closing (the pane's edge passing over its controls)
        foreach (var c in pg.Cards)
        {
            if (c.Title != "Advanced") continue;
            bool was = c.IsOpen;
            FrameClock.Reset();
            c.SetOpen(!was, true);
            log.AppendLine("card " + (was ? "close" : "open") + ": " + Steps(700) + " | frame clock: " + FrameClock.Report());
            FrameClock.Reset();
            c.SetOpen(was, true);
            log.AppendLine("card " + (was ? "open" : "close") + ": " + Steps(700) + " | frame clock: " + FrameClock.Report());
        }
    }

    /// 12-06 (#12): scrolling felt uneven where cards are folded. Every page, scrolled top to bottom and
    /// back with real wheel notches (a notch every 50 ms) while the pointer rests over the cards, as H9
    /// scrolls: cards as they open by default, then all open. Per run: the frame clock, how many card
    /// backdrops were redrawn, and stalls (the page still had distance to go but did not move for
    /// longer than two frames).
    static void ScrollCosts(SettingsWindow w, Screen scr, string outDir, StringBuilder log)
    {
        Point keep = Cursor.Position;
        var spies = new System.Collections.Generic.List<PaintSpy>();
        Spy(w, spies);
        try
        {
            for (int pi = 0; pi < 4; pi++)
            {
                w.ShowPage(pi);
                Pump(300);
                var pg = w.Page(pi);
                var was = new bool[pg.Cards.Count];
                for (int i = 0; i < was.Length; i++) was[i] = pg.Cards[i].IsOpen;
                foreach (string state in new[] { "default", "open" })
                {
                    for (int i = 0; i < was.Length; i++) pg.Cards[i].SetOpen(state == "default" ? was[i] : true, false);
                    Pump(300);
                    pg.ScrollTo(0, true);
                    Rectangle r = pg.RectangleToScreen(pg.ClientRectangle);
                    Cursor.Position = new Point(r.Left + r.Width / 2, r.Top + r.Height * 2 / 5);
                    Pump(200);
                    foreach (int dir in new[] { -1, 1 })
                    {
                        FrameClock.Reset();
                        PaintSpy.Clear();
                        int builds = MacCard.BackdropBuilds, notches = 0, stalls = 0, er = MacEdgeStrip.Renders, ec = MacEdgeStrip.ContentRenders;
                        long fs = FrameClock.TicksSteps, fa = FrameClock.TicksAll, tb = MacEdgeStrip.TicksBackdrop, tc = MacEdgeStrip.TicksContent, tl = MacEdgeStrip.TicksBlur, to = MacEdgeStrip.TicksOver;
                        long worstStall = 0;
                        bool stalled = false;
                        var t = System.Diagnostics.Stopwatch.StartNew();
                        float lastOff = pg.Offset;
                        long lastMove = 0, nextNotch = 0;
                        while (t.ElapsedMilliseconds < 8000)
                        {
                            bool end = dir < 0 ? pg.Offset >= pg.MaxScroll - 0.5f : pg.Offset <= 0.5f;
                            if (end && notches > 0) break;
                            if (t.ElapsedMilliseconds >= nextNotch) { mouse_event(0x0800, 0, 0, 120 * dir, UIntPtr.Zero); notches++; nextNotch += 50; }
                            MsgWaitForMultipleObjects(0, null, false, 2, 0x04FF);
                            Application.DoEvents();
                            long now = t.ElapsedMilliseconds;
                            if (Math.Abs(pg.Offset - lastOff) > 0.01f) { lastOff = pg.Offset; lastMove = now; stalled = false; }
                            else if (now - lastMove > 17 && notches > 1)
                            {
                                if (!stalled) { stalls++; stalled = true; }
                                worstStall = Math.Max(worstStall, now - lastMove);
                            }
                        }
                        Pump(300);
                        log.AppendLine("wheel p" + pi + " " + state + (dir < 0 ? " down" : " up") + " (" + pg.MaxScroll.ToString("0") + " px, " + notches + " notches, "
                                       + (MacCard.BackdropBuilds - builds) + " backdrops, " + stalls + " stalls, worst " + worstStall + " ms): " + FrameClock.Report());
                        double f = System.Diagnostics.Stopwatch.Frequency / 1000.0;
                        log.AppendLine("   edges: " + (MacEdgeStrip.Renders - er) + " pictures, " + (MacEdgeStrip.ContentRenders - ec) + " content layers; ms backdrop "
                                       + ((MacEdgeStrip.TicksBackdrop - tb) / f).ToString("0") + ", content " + ((MacEdgeStrip.TicksContent - tc) / f).ToString("0") + ", blur " + ((MacEdgeStrip.TicksBlur - tl) / f).ToString("0") + ", over " + ((MacEdgeStrip.TicksOver - to) / f).ToString("0")
                                       + " | frames: steps " + ((FrameClock.TicksSteps - fs) / f).ToString("0") + " ms of " + ((FrameClock.TicksAll - fa) / f).ToString("0"));
                        log.AppendLine("   paints: " + PaintSpy.Top(10));
                        // after the wheel: nothing left behind (a scroller trail, rows not drawn)
                        if (state == "default") Shot(w, scr, Path.Combine(outDir, "live-wheel-p" + pi + (dir < 0 ? "-bottom" : "-top") + ".png"), log);
                    }
                }
                for (int i = 0; i < was.Length; i++) pg.Cards[i].SetOpen(was[i], false);
                pg.ScrollTo(0, true);
            }
        }
        finally { Cursor.Position = keep; foreach (var sp in spies) sp.ReleaseHandle(); }
    }

    static void Spy(Control c, System.Collections.Generic.List<PaintSpy> into)
    {
        if (c.IsHandleCreated)
        {
            string key = c.GetType().Name;
            var card = c as MacCard;
            if (card != null) key += "(" + card.Title + (card.IsOpen ? "" : ",folded") + ")";
            var sp = new PaintSpy(key);
            sp.AssignHandle(c.Handle);
            into.Add(sp);
        }
        foreach (Control k in c.Controls) Spy(k, into);
    }

    /// Diagnostics: time each window spends in WM_PAINT / WM_ERASEBKGND, by control type (12-06, #12).
    sealed class PaintSpy : NativeWindow
    {
        static readonly System.Collections.Generic.Dictionary<string, long> ticks = new System.Collections.Generic.Dictionary<string, long>();
        static readonly System.Collections.Generic.Dictionary<string, int> counts = new System.Collections.Generic.Dictionary<string, int>();
        static int depth;
        readonly string key;
        public PaintSpy(string key) { this.key = key; }
        public static void Clear() { ticks.Clear(); counts.Clear(); }
        protected override void WndProc(ref Message m)
        {
            if ((m.Msg != 0x000F && m.Msg != 0x0014) || depth > 0) { base.WndProc(ref m); return; }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            depth++;
            try { base.WndProc(ref m); }
            finally
            {
                depth--;
                long d = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                long v; ticks.TryGetValue(key, out v); ticks[key] = v + d;
                int n; counts.TryGetValue(key, out n); counts[key] = n + 1;
            }
        }
        public static string Top(int k)
        {
            var list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, long>>(ticks);
            list.Sort(delegate(System.Collections.Generic.KeyValuePair<string, long> a, System.Collections.Generic.KeyValuePair<string, long> b) { return b.Value.CompareTo(a.Value); });
            var sb = new StringBuilder();
            double f = System.Diagnostics.Stopwatch.Frequency / 1000.0;
            for (int i = 0; i < list.Count && i < k; i++)
                sb.Append(list[i].Key).Append(' ').Append((list[i].Value / f).ToString("0")).Append("ms/").Append(counts[list[i].Key]).Append("; ");
            return sb.ToString();
        }
    }

    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern uint MsgWaitForMultipleObjects(uint count, IntPtr[] handles, bool all, uint ms, uint wake);

    // pumps for a while; how long the single steps took (count, longest, how many over a 60 Hz frame)
    static string Steps(int ms)
    {
        var t = System.Diagnostics.Stopwatch.StartNew();
        var one = new System.Diagnostics.Stopwatch();
        int n = 0, slow = 0;
        long worst = 0, first = -1;
        while (t.ElapsedMilliseconds < ms)
        {
            one.Restart();
            Application.DoEvents();
            long d = one.ElapsedMilliseconds;
            if (first < 0) first = d;
            if (d > 0) n++;
            if (d > worst) worst = d;
            if (d > 17) slow++;
            Thread.Sleep(1);
        }
        return "first " + first + " ms, longest " + worst + " ms, " + slow + " over 17 ms, " + n + " working steps";
    }

    // grabs at the given times (ms from now), saved afterwards so saving does not eat the animation
    static void Frames(Form w, Screen scr, string outDir, string name, int[] at, StringBuilder log)
    {
        FramesAt(Rectangle.Inflate(w.Bounds, 28, 28), scr, outDir, name, at, log);
    }

    // the same for a screen area (a window that is not there yet, or gone already)
    static void FramesAt(Rectangle area, Screen scr, string outDir, string name, int[] at, StringBuilder log)
    {
        var t = System.Diagnostics.Stopwatch.StartNew();
        var shots = new Bitmap[at.Length];
        var when = new long[at.Length];
        try
        {
            for (int i = 0; i < at.Length; i++)
            {
                while (t.ElapsedMilliseconds < at[i]) { Application.DoEvents(); Thread.Sleep(1); }
                when[i] = t.ElapsedMilliseconds;
                shots[i] = GrabArea(area, scr);
            }
            for (int i = 0; i < at.Length; i++)
            {
                if (shots[i] == null) continue;
                string file = name + "-" + (i + 1) + "-" + when[i] + "ms.png";
                shots[i].Save(Path.Combine(outDir, file), ImageFormat.Png);
                log.AppendLine(file);
            }
        }
        finally { foreach (var b in shots) if (b != null) b.Dispose(); }
    }

    static Bitmap Grab(Form w, Screen scr) { return GrabArea(Rectangle.Inflate(w.Bounds, 28, 28), scr); }

    static Bitmap GrabArea(Rectangle r, Screen scr)
    {
        r.Intersect(scr.Bounds);
        if (r.Width <= 0 || r.Height <= 0) return null;
        var b = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b))
        {
            IntPtr dst = g.GetHdc(), src = GetDC(IntPtr.Zero);
            try { BitBlt(dst, 0, 0, r.Width, r.Height, src, r.X, r.Y, 0x00CC0020 /*SRCCOPY*/ | 0x40000000 /*CAPTUREBLT*/); }
            finally { ReleaseDC(IntPtr.Zero, src); g.ReleaseHdc(dst); }
        }
        return b;
    }

    /// The window and a margin around it (corners, edge, shadow), as the screen shows it.
    static void Shot(Form w, Screen scr, string file, StringBuilder log)
    {
        using (var b = Grab(w, scr))
        {
            if (b == null) { log.AppendLine(Path.GetFileName(file) + " off screen"); return; }
            b.Save(file, ImageFormat.Png);
            log.AppendLine(Path.GetFileName(file) + " " + b.Width + "x" + b.Height);
        }
    }
}
