// Octo - menus in motion (12-05, H9: "add more animations ... like Apple's").
// - Opening: a menu fades in (110 ms, ease-out; a submenu 80 ms) instead of snapping on. It is the
//   window's own opacity (Windows blends it), so the menu is live from the first frame; its shadow
//   window follows with the same alpha.
// - Closing: the way macOS does it, the menu fades away (160 ms) instead of vanishing. WinForms hides
//   the real window at once and the clicked action may keep the UI thread busy (Settings takes a
//   moment to build), so the fade is a picture of the menu - its own drawing plus its shadow, with
//   the real per-pixel alpha - in a click-through window that a small thread of its own fades and
//   destroys. Nothing is read back from the screen.
// Off when Windows' "Animation effects" is off. Menus a harness keeps invisible (Opacity 0) are left alone.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class MenuMotion
{
    internal const int OpenMs = 110, SubOpenMs = 80, CloseMs = 160;
    // Between shows a menu stays a layered window at (as good as) full opacity: going back to exactly 1
    // makes WinForms drop the layered style, and Windows then repaints the window from nothing (a flash).
    internal const double Resting = 0.9999, Start = 0.01;

    sealed class Fade { public ToolStripDropDown D; public double T0 = -1; public int Ms; }
    static readonly List<Fade> fades = new List<Fade>();
    static readonly Stopwatch clock = Stopwatch.StartNew();
    static Func<float, bool> step;                   // round 8: the open fade runs on the frame clock (display rate)
    static bool broken;

    /// Pure (self-tested): a menu's opacity t ms into an open that takes ms.
    internal static double OpenOpacity(double t, double ms)
    {
        if (t >= ms) return Resting;
        double x = Math.Max(0, t / ms), o = 1 - (1 - x) * (1 - x) * (1 - x);
        return Math.Max(Start, Math.Min(Resting, o));
    }

    /// Pure (self-tested): the closing picture's alpha t ms into its fade (from `from`).
    internal static byte GhostAlpha(double t, double ms, byte from)
    {
        double x = Math.Max(0, Math.Min(1, t / ms)), a = (1 - x) * (1 - x);
        return (byte)Math.Round(from * a);
    }

    /// Once per menu window (root or submenu), before its shadow is attached: the shadow reads the
    /// menu's opacity when it shows.
    public static void Attach(ToolStripDropDown d)
    {
        d.VisibleChanged += delegate { if (d.Visible) Begin(d); };
        d.Opened += delegate { Raised(d); };          // before the shadow's own Opened handler (attached after this)
        d.Closing += delegate(object s, ToolStripDropDownClosingEventArgs e) { if (!e.Cancel) Leave(d); };
        d.Closed += delegate { End(d); };
    }

    static void Drop(ToolStripDropDown d)
    {
        for (int i = fades.Count - 1; i >= 0; i--) if (ReferenceEquals(fades[i].D, d)) fades.RemoveAt(i);
    }

    static bool raiseFailed;

    /// The menu d hangs off, or null (a root menu).
    internal static ToolStripDropDown ParentOf(ToolStripDropDown d)
    {
        var item = d != null ? d.OwnerItem : null;
        return item != null ? item.Owner as ToolStripDropDown : null;
    }

    // d has opened: Windows.Forms raised its window to the top of the topmost band after it showed,
    // and with it every other menu window of the tree when they share an owner (a tray menu's do).
    // What belongs to the tree but is nobody's owned window was left behind: the ghosts (a pour over
    // another menu of the tree then plays behind that menu: LiquidGhost.Follow) and the shadow windows
    // of the menus d hangs off. Each goes back to its place.
    static void Raised(ToolStripDropDown d)
    {
        try
        {
            LiquidGhost.Restack();
            int n = 0;
            for (var p = ParentOf(d); p != null && n < 8; p = ParentOf(p), n++) MenuShadow.Under(p);
        }
        catch (Exception ex)
        {
            if (!raiseFailed) Log.Write("app", "menu motion (stack): " + ex.Message);
            raiseFailed = true;
        }
    }

    // still hidden (WM_SHOWWINDOW): start see-through
    static void Begin(ToolStripDropDown d)
    {
        try
        {
            if (broken || TrayMenu.PreviewGlass != null) return;
            bool unseen = d.Opacity == 0;                 // a harness's invisible menu
            if (unseen && !PourInvisible) return;
            Drop(d);
            if (!Theme.AnimationsOnCached) return;
            if (!unseen) d.Opacity = Start;
            if (Pour(d)) { Tell(d, "pour"); return; }     // liquid: the ghost brings it in and switches it on
            Tell(d, unseen ? "none" : "fade");
            if (unseen) return;
            fades.Add(new Fade { D = d, Ms = d.OwnerItem == null ? OpenMs : SubOpenMs });
            if (step == null) step = delegate { return Tick(); };
            FrameClock.Run(step);
        }
        catch (Exception ex) { Fail("open", ex); }
    }

    /// Where a menu window pours from (screen px): the pointer for a root menu, the edge facing its
    /// parent's row for a submenu.
    internal static RectangleF DropOf(ToolStripDropDown d, Rectangle at, float s, out bool leadX)
    {
        var item = d.OwnerItem;
        leadX = item != null && item.Owner != null;
        if (!leadX) return Liquid.DropAt(at, Cursor.Position, 22 * s);
        return Liquid.SlitAt(at, item.Owner.RectangleToScreen(item.Bounds), 12 * s);
    }

    /// Diagnostics: the UI thread's cost of starting the last pour (ms).
    internal static double LastPourMs;
    /// Harness (--menutest): menus kept invisible (Opacity 0) pour too - with hidden ghosts, and they
    /// stay invisible - so the real path (picture, drop, ghost, landing, drain) runs with nothing shown.
    internal static bool PourInvisible;
    /// Harness: the last menu picture taken for a pour was one flat colour (nothing drawn).
    internal static bool LastFaceBlank;
    /// Diagnostics (--menutest): told "pour" / "fade" / "none" when a menu window begins to
    /// show (still hidden) and "land" when its pour switches it on.
    internal static Action<ToolStripDropDown, string> Trace;

    static void Tell(ToolStripDropDown d, string what)
    {
        var t = Trace;
        if (t == null) return;
        try { t(d, what); } catch (Exception fx) { Fault.Note("menu motion trace", fx); }
    }

    // liquid motion (LiquidGhost): true = a ghost pours the menu in; it stays at Start until it lands
    static bool Pour(ToolStripDropDown d)
    {
        if (!Liquid.On || d.Width <= 0 || d.Height <= 0) return false;
        try
        {
            double t0 = clock.Elapsed.TotalMilliseconds;
            float s = TrayMenu.ScaleOf(d);
            var at = d.Bounds;
            bool leadX;
            var drop = DropOf(d, at, s, out leadX);
            bool ok;
            using (var face = new Bitmap(at.Width, at.Height, PixelFormat.Format32bppArgb))
            {
                d.DrawToBitmap(face, new Rectangle(0, 0, at.Width, at.Height));
                if (PourInvisible) LastFaceBlank = WindowPour.Blank(face);
                ok = LiquidGhost.Open(d, at, drop, TrayMenu.Radius * s, s, face, leadX, delegate { Land(d); });
            }
            if (ok) LiquidGhost.Follow(d, d.Handle);      // on top for now; directly above d once it has been raised (Raised)
            LastPourMs = clock.Elapsed.TotalMilliseconds - t0;
            return ok;
        }
        catch (Exception ex)
        {
            Liquid.Trouble("menu: " + ex.Message);
            return false;
        }
    }

    // the pour landed: the real menu on, under the ghost that fades off it
    static void Land(ToolStripDropDown d)
    {
        try
        {
            if (d.IsDisposed) return;
            Tell(d, "land");
            if (d.Opacity == 0) return;
            d.Opacity = Resting;
            if (d.Visible) MenuShadow.Refresh(d);
        }
        catch (Exception ex) { Fail("open", ex); }
    }

    /// One frame of the open fades; false when none is left.
    static bool Tick()
    {
        try
        {
            double now = clock.Elapsed.TotalMilliseconds;
            for (int i = fades.Count - 1; i >= 0; i--)
            {
                var f = fades[i];
                if (f.D.IsDisposed || !f.D.Visible) { fades.RemoveAt(i); continue; }
                if (f.T0 < 0) f.T0 = now - 8;             // the clock starts with the first frame (the window is up now), one frame in
                double o = OpenOpacity(now - f.T0, f.Ms);
                f.D.Opacity = o;
                MenuShadow.Refresh(f.D);
                if (o >= Resting) fades.RemoveAt(i);
            }
            return fades.Count > 0;
        }
        catch (Exception ex) { Fail("open", ex); return false; }
    }

    // closed (hidden): whatever the fade was doing, the next show starts from a whole menu
    static void End(ToolStripDropDown d)
    {
        try
        {
            Drop(d);
            LiquidGhost.Forget(d);
            if (!d.IsDisposed && d.Opacity != 0 && d.Opacity < Resting) d.Opacity = Resting;
        }
        catch (Exception ex) { Fail("close", ex); }
    }

    static void Fail(string what, Exception ex)
    {
        // never in the way of a menu: one log line, then menus simply snap as they did
        if (!broken) Log.Write("app", "menu motion (" + what + "): " + ex.Message);
        broken = true;
        var all = fades.ToArray();
        fades.Clear();
        foreach (var f in all)
            try { if (!f.D.IsDisposed && f.D.Opacity != 0) f.D.Opacity = Resting; }
            catch (Exception fx) { Fault.Note("menu motion opacity", fx); }                         // each menu on its own: one that throws does not leave the rest see-through
    }

    // about to hide: leave its picture behind, fading
    static void Leave(ToolStripDropDown d)
    {
        if (broken || !Theme.AnimationsOnCached || d.IsDisposed || !d.IsHandleCreated || !d.Visible || d.Width <= 0 || d.Height <= 0) return;
        bool unseen = d.Opacity == 0 && PourInvisible;
        if ((d.Opacity != 0 || unseen) && LiquidGhost.Reverse(d)) return;      // still pouring in: the pour turns round
        if (d.Opacity < 0.5 && !unseen) return;           // a harness's invisible menu, or one that had barely begun to show
        try
        {
            float s = TrayMenu.ScaleOf(d);
            int w = d.Width, h = d.Height;
            Point off;
            using (var face = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                d.DrawToBitmap(face, new Rectangle(0, 0, w, h));
                if (LiquidGhost.Close(d, d.Bounds, TrayMenu.Radius * s, s, face))             // liquid: it drains away
                {
                    // the drain follows the menu d hung off (d itself is hidden now and may be anywhere in
                    // the stack): if another menu of the tree opens meanwhile, that one's pour plays over
                    // this drain, not under it; a root menu's drain stays on top
                    var parent = ParentOf(d);
                    LiquidGhost.Follow(d, parent != null && parent.IsHandleCreated && parent.Visible ? parent.Handle : IntPtr.Zero);
                    return;
                }
                if (unseen) return;
                using (var pic = Picture(face, TrayMenu.EdgeOf(d, w, h), s, out off))
                {
                    IntPtr hbmp = pic.GetHbitmap(Color.FromArgb(0));
                    MenuGhosts.Show(hbmp, new Rectangle(d.Left + off.X, d.Top + off.Y, pic.Width, pic.Height),
                                    (byte)Math.Max(0, Math.Min(255, (int)Math.Round(d.Opacity * 255))));
                }
            }
        }
        catch (Exception ex) { Fail("close", ex); }
    }

    /// The menu as it is on screen, as one picture with real alpha: its shadow, the glass's partly
    /// covered corner pixels, and its own drawing (face, w x h, any alpha) inside its shape.
    /// off: where the picture's top-left sits relative to the menu window's.
    internal static Bitmap Picture(Bitmap face, TrayMenu.Edge edge, float s, out Point off)
    {
        int w = face.Width, h = face.Height;
        var im = MenuShadow.ImageFor(w, h, s);
        off = im.Offset;
        var pic = MenuShadow.WithEdge(im, edge);
        // the menu's own pixels are opaque, whatever GDI left in their alpha
        var r = new Rectangle(0, 0, w, h);
        var fd = face.LockBits(r, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            var row = new int[w];
            for (int y = 0; y < h; y++)
            {
                IntPtr p = fd.Scan0 + y * fd.Stride;
                Marshal.Copy(p, row, 0, w);
                for (int x = 0; x < w; x++) row[x] |= unchecked((int)0xFF000000);
                Marshal.Copy(row, 0, p, w);
            }
        }
        finally { face.UnlockBits(fd); }
        using (var g = Graphics.FromImage(pic))
        using (var rgn = TrayMenu.ShapeRegion(w, h, s))
        {
            rgn.Translate(-off.X, -off.Y);
            g.Clip = rgn;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImageUnscaled(face, -off.X, -off.Y);
        }
        return pic;
    }
}

/// The pictures closing menus leave behind: click-through layered windows on a thread of their own,
/// each fading out and then destroyed. The UI thread hands a picture over and waits (a few ms at most)
/// until it is up, so there is no frame without the menu between the real window and its picture.
static class MenuGhosts
{
    sealed class Req { public IntPtr Hbmp; public Rectangle At; public byte Alpha; public double Asked; }
    /// A picture that could not go up within this long of its menu closing is dropped, not shown late.
    const double LateMs = 120;
    static Door doorWindow;                                      // held: WinForms keeps a NativeWindow only weakly

    sealed class Ghost : NativeWindow
    {
        public double T0;
        public byte From, Shown;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021 /*WM_MOUSEACTIVATE*/) { m.Result = (IntPtr)3 /*MA_NOACTIVATE*/; return; }
            if (m.Msg == 0x0084 /*WM_NCHITTEST*/) { m.Result = (IntPtr)(-1) /*HTTRANSPARENT*/; return; }
            base.WndProc(ref m);
        }
    }

    sealed class Door : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_GO)
            {
                // sent, so handled inside GetMessage: post something to make it return and the fade run
                Take();
                PostMessage(Handle, 0 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero);
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }
    }

    const int WM_GO = 0x8000 + 71, MaxLive = 6;
    static readonly Queue<Req> queue = new Queue<Req>();
    static readonly List<Ghost> live = new List<Ghost>();        // the ghost thread's own
    static readonly ManualResetEvent ready = new ManualResetEvent(false);
    static readonly Stopwatch clock = Stopwatch.StartNew();
    static Thread thread;
    static volatile IntPtr door;
    static volatile bool dead;

    /// Diagnostics (self-test): pictures shown, fades finished (window destroyed), calls Windows refused.
    internal static volatile int Shown, Finished, Refused;
    internal static int Live { get { return live.Count; } }

    /// Takes ownership of hbmp (32-bit, premultiplied alpha). at: screen px.
    public static void Show(IntPtr hbmp, Rectangle at, byte alpha)
    {
        if (hbmp == IntPtr.Zero) return;
        if (dead || at.Width <= 0 || at.Height <= 0 || alpha == 0) { Native.DeleteObject(hbmp); return; }
        if (thread == null)
        {
            thread = new Thread(Run) { IsBackground = true, Name = "octo-menu-fade" };
            thread.Start();
            ready.WaitOne(1000);
        }
        IntPtr to = door;
        if (to == IntPtr.Zero) { Native.DeleteObject(hbmp); return; }
        lock (queue) queue.Enqueue(new Req { Hbmp = hbmp, At = at, Alpha = alpha, Asked = clock.Elapsed.TotalMilliseconds });
        IntPtr res;
        SendMessageTimeout(to, WM_GO, IntPtr.Zero, IntPtr.Zero, 0x0002 /*ABORTIFHUNG*/, 80, out res);
        if (dead) Drain();                                       // the thread went away meanwhile: nothing left waiting
    }

    // frees every picture still waiting
    static void Drain()
    {
        lock (queue)
            while (queue.Count > 0) Native.DeleteObject(queue.Dequeue().Hbmp);
    }

    // ghost thread: every waiting picture goes up now
    static void Take()
    {
        while (true)
        {
            Req r;
            lock (queue) { if (queue.Count == 0) return; r = queue.Dequeue(); }
            try { if (clock.Elapsed.TotalMilliseconds - r.Asked <= LateMs) Open(r); }
            catch (Exception ex) { Log.Write("app", "menu fade: " + ex.Message); }
            finally { Native.DeleteObject(r.Hbmp); }
        }
    }

    static void Open(Req r)
    {
        while (live.Count >= MaxLive) Close(0);
        var g = new Ghost();
        g.CreateHandle(new CreateParams
        {
            Caption = "",
            Style = unchecked((int)0x80000000) /*WS_POPUP*/,
            ExStyle = 0x80000 /*LAYERED*/ | 0x20 /*TRANSPARENT*/ | 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/ | 0x8 /*TOPMOST*/,
            X = r.At.X, Y = r.At.Y, Width = r.At.Width, Height = r.At.Height,
        });
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), old = SelectObject(mem, r.Hbmp);
        bool ok;
        try
        {
            var pos = new POINT { X = r.At.X, Y = r.At.Y };
            var size = new SIZE { cx = r.At.Width, cy = r.At.Height };
            var src = new POINT();
            var blend = new BLEND { Op = 0, Flags = 0, Alpha = r.Alpha, Format = 1 /*AC_SRC_ALPHA*/ };
            ok = UpdateLayeredWindow(g.Handle, screen, ref pos, ref size, mem, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
        }
        finally
        {
            SelectObject(mem, old);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
        if (!ok) { Refused++; g.DestroyHandle(); return; }
        ShowWindow(g.Handle, 4 /*SW_SHOWNOACTIVATE*/);
        g.T0 = clock.Elapsed.TotalMilliseconds;
        g.From = g.Shown = r.Alpha;
        live.Add(g);
        Shown++;
    }

    static void Close(int i)
    {
        var g = live[i];
        live.RemoveAt(i);
        try { g.DestroyHandle(); } catch (Exception fx) { Fault.Note("menu ghost destroy", fx); }
        Finished++;
    }

    static void Step()
    {
        double now = clock.Elapsed.TotalMilliseconds;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var g = live[i];
            double t = now - g.T0;
            byte a = MenuMotion.GhostAlpha(t, MenuMotion.CloseMs, g.From);
            if (t >= MenuMotion.CloseMs || a == 0) { Close(i); continue; }
            if (a == g.Shown) continue;
            var blend = new BLEND { Op = 0, Flags = 0, Alpha = a, Format = 1 };
            if (!UpdateLayeredAlpha(g.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref blend, 2 /*ULW_ALPHA*/)) { Refused++; Close(i); continue; }
            g.Shown = a;
        }
    }

    static void Run()
    {
        try
        {
            var d = new Door();
            d.CreateHandle(new CreateParams { Caption = "", Parent = (IntPtr)(-3) /*HWND_MESSAGE*/ });
            doorWindow = d;
            door = d.Handle;
            ready.Set();
            MSG m;
            while (true)
            {
                if (live.Count == 0)
                {
                    int got = GetMessage(out m, IntPtr.Zero, 0, 0);
                    if (got <= 0) break;
                    TranslateMessage(ref m);
                    DispatchMessage(ref m);
                }
                while (PeekMessage(out m, IntPtr.Zero, 0, 0, 1 /*PM_REMOVE*/))
                {
                    TranslateMessage(ref m);
                    DispatchMessage(ref m);
                }
                Take();
                Step();
                // one step per composed frame; a plain short sleep if the compositor will not say
                if (live.Count > 0 && DwmFlush() != 0) Thread.Sleep(7);
            }
        }
        catch (Exception ex)
        {
            Log.Write("app", "menu fade thread: " + ex.Message);
        }
        finally
        {
            // whatever happened, no picture stays on the screen
            dead = true;
            door = IntPtr.Zero;
            try { while (live.Count > 0) Close(0); } catch (Exception fx) { Fault.Note("menu fade shutdown", fx); }
            try { Drain(); } catch (Exception fx) { Fault.Note("menu fade shutdown", fx); }
            ready.Set();
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow")] static extern bool UpdateLayeredAlpha(IntPtr h, IntPtr dst, IntPtr pos, IntPtr size, IntPtr src, IntPtr srcPos, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
}
