// Grip - a pouring menu tree as Windows has it (diagnostics for --menutest): where each
// menu window, its shadow window and its ghost are, how they are stacked, who owns them, and how that
// changes while the pours play. Reads only; nothing here shows, moves or raises a window.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

sealed class MenuProbe : IDisposable
{
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();

    sealed class Level
    {
        public string Name;
        public ToolStripDropDown D;
        public string Seen = "";             // the sampler's last line for it
        // looks at it while a ghost stood for it; those in which the ghost was under a menu it hangs off
        // (the pour plays behind that menu) / over a menu that hangs off it (the ghost covers that menu)
        public int Samples, Under, Over;
        public string UnderWhat = "", OverWhat = "";
        public Rectangle AtBegin, GhostAtBegin;
        public RectangleF FromAtBegin, ToAtBegin;
        public int SlotAtBegin = -1;
        public string Began = "";            // "pour" / "fade" / "none"
        public double BeganMs = -1, LandedMs = -1;
        public bool Moved;                   // its bounds changed while a ghost poured it in
    }

    readonly List<Level> levels = new List<Level>();
    readonly StringBuilder log;
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Dictionary<IntPtr, int> depth = new Dictionary<IntPtr, int>();
    readonly Action<ToolStripDropDown, string> old;
    /// Every line as it happens (false: only the tallies the verdicts read are kept).
    public bool Verbose = true;
    /// What the other windows between two of the tree's are ("ours" = this process's, else the window
    /// class; (h) = hidden).
    public bool Detail;

    public MenuProbe(StringBuilder log)
    {
        this.log = log;
        old = MenuMotion.Trace;
        MenuMotion.Trace = Told;
    }

    public void Dispose() { MenuMotion.Trace = old; }

    double Ms { get { return clock.Elapsed.TotalMilliseconds; } }

    public void Note(string text)
    {
        if (Verbose) log.AppendLine("  [" + Ms.ToString("0").PadLeft(5) + "] " + text);
    }

    Level Of(object d)
    {
        foreach (var l in levels) if (ReferenceEquals(l.D, d)) return l;
        return null;
    }

    Level Named(string name)
    {
        foreach (var l in levels) if (l.Name == name) return l;
        return null;
    }

    /// Follows d as `name`: a line when it begins to show (still hidden), when it has opened (WinForms
    /// has raised it), when its pour lands, and when it closes.
    public void Add(string name, ToolStripDropDown d)
    {
        var l = new Level { Name = name, D = d };
        levels.Add(l);
        d.VisibleChanged += delegate
        {
            if (!d.Visible) return;
            var g = LiquidGhost.Of(d);
            l.AtBegin = d.Bounds;
            l.Moved = false;
            l.SlotAtBegin = g != null ? g.SlotForTest() : -1;
            l.GhostAtBegin = g != null ? g.Bounds : Rectangle.Empty;
            l.FromAtBegin = g != null ? g.PourForTest.From : RectangleF.Empty;
            l.ToAtBegin = g != null ? g.PourForTest.To : RectangleF.Empty;
            l.Seen = "";
            l.LandedMs = -1;
            Note(name + " begins (still hidden): " + Facts(l));
            Note("    " + Stack());
        };
        d.Opened += delegate
        {
            if (d.Bounds != l.AtBegin) l.Moved = true;
            Note(name + " opened (shown; WinForms has raised it): " + Facts(l));
            Note("    " + Stack());
        };
        d.LocationChanged += delegate
        {
            var g = LiquidGhost.Of(d);
            if (!d.Visible || g == null || g.PhaseForTest == 3 || d.Bounds == l.AtBegin) return;
            l.Moved = true;
            Note(name + " MOVED while its ghost plays: " + R(d.Bounds));
        };
        d.Closing += delegate(object s, ToolStripDropDownClosingEventArgs e) { if (!e.Cancel) Note(name + " closing (" + e.CloseReason + "): " + Facts(l)); };
        d.Closed += delegate { Note(name + " closed: " + Facts(l)); Note("    " + Stack()); };
    }

    void Told(ToolStripDropDown d, string what)
    {
        var l = Of(d);
        if (l == null) return;
        if (what == "land")
        {
            l.LandedMs = Ms;
            if (d.Bounds != l.AtBegin) l.Moved = true;
            Note(l.Name + " lands (the real menu is switched on now): " + Facts(l));
            Note("    " + Stack());
        }
        else { l.Began = what; l.BeganMs = Ms; }
    }

    static string R(Rectangle r) { return r.X + "," + r.Y + " " + r.Width + "x" + r.Height; }
    static string R(RectangleF r) { return r.X.ToString("0.#") + "," + r.Y.ToString("0.#") + " " + r.Width.ToString("0.#") + "x" + r.Height.ToString("0.#"); }
    static RectangleF Moved(RectangleF r, Rectangle win) { return new RectangleF(r.X + win.X, r.Y + win.Y, r.Width, r.Height); }

    string Facts(Level l)
    {
        var d = l.D;
        var g = LiquidGhost.Of(d);
        string s = "menu " + R(d.Bounds) + " opacity " + d.Opacity.ToString("0.0000");
        if (g == null) return s + ", no ghost";
        var p = g.PourForTest;
        var b = g.Bounds;
        return s + ", ghost slot " + g.SlotForTest() + " phase " + g.PhaseForTest + (g.Visible ? "" : " (hidden)") + " window " + R(b) +
               ", pour " + R(p.From) + " -> " + R(p.To) + " (on screen " + R(Moved(p.From, b)) + " -> " + R(Moved(p.To, b)) + ") " + (p.Sec * 1000).ToString("0") + " ms";
    }

    // ------------------------------------------------------------------ the stack
    // every top-level window's place from the top (0 = the top)
    void Walk()
    {
        depth.Clear();
        IntPtr any = IntPtr.Zero;
        foreach (var l in levels) if (!l.D.IsDisposed && l.D.IsHandleCreated) { any = l.D.Handle; break; }
        if (any == IntPtr.Zero) return;
        IntPtr h = GetWindow(any, 0 /*GW_HWNDFIRST*/);
        for (int i = 0; i < 20000 && h != IntPtr.Zero; i++)
        {
            depth[h] = i;
            h = GetWindow(h, 2 /*GW_HWNDNEXT*/);
        }
    }

    static bool Topmost(IntPtr h) { return (GetWindowLong(h, -20 /*GWL_EXSTYLE*/) & 0x8) != 0; }

    sealed class Win { public string Name; public IntPtr H; public int Z; }

    List<Win> Wins()
    {
        Walk();
        var v = new List<Win>();
        foreach (var l in levels)
        {
            if (l.D.IsDisposed || !l.D.IsHandleCreated) continue;
            Put(v, l.Name, l.D.Handle);
            Put(v, l.Name + ".shadow", MenuShadow.HandleOf(l.D));
        }
        for (int i = 0; i < LiquidGhost.SlotsForTest; i++)
        {
            var g = LiquidGhost.SlotForTest(i);
            if (g == null || g.IsDisposed || !g.IsHandleCreated || g.PhaseForTest == 0) continue;
            var o = Of(g.OwnerForTest);
            Put(v, "GHOST" + i + "(" + (o != null ? o.Name : "?") + ")", g.Handle);
        }
        v.Sort(delegate(Win a, Win b) { return a.Z.CompareTo(b.Z); });
        return v;
    }

    void Put(List<Win> v, string name, IntPtr h)
    {
        int z;
        if (h == IntPtr.Zero || !depth.TryGetValue(h, out z)) return;
        v.Add(new Win { Name = name, H = h, Z = z });
    }

    /// The tree's windows from the top down. (h) = hidden, (nt) = not in the topmost band; +n = other
    /// windows in between.
    public string Stack()
    {
        var v = Wins();
        var sb = new StringBuilder("stack, top first: ");
        for (int i = 0; i < v.Count; i++)
        {
            if (i > 0) sb.Append(v[i].Z - v[i - 1].Z > 1 ? " > +" + (v[i].Z - v[i - 1].Z - 1) + Between(v[i - 1].H, v[i].H) + " > " : " > ");
            sb.Append(v[i].Name);
            if (!IsWindowVisible(v[i].H)) sb.Append("(h)");
            if (!Topmost(v[i].H)) sb.Append("(nt)");
        }
        return sb.ToString();
    }

    string Between(IntPtr from, IntPtr to)
    {
        if (!Detail) return "";
        var sb = new StringBuilder("[");
        var name = new StringBuilder(64);
        IntPtr h = GetWindow(from, 2 /*GW_HWNDNEXT*/);
        for (int i = 0; i < 8 && h != IntPtr.Zero && h != to; i++)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            name.Length = 0;
            GetClassName(h, name, 64);
            string cls = name.ToString();
            if (sb.Length > 1) sb.Append(' ');
            sb.Append(pid == GetCurrentProcessId() ? "ours" : cls.Length > 22 ? cls.Substring(0, 22) : cls);
            if (!IsWindowVisible(h)) sb.Append("(h)");
            h = GetWindow(h, 2);
        }
        return sb.Append(']').ToString();
    }

    internal static IntPtr OwnerOf(IntPtr h) { return GetWindow(h, 4 /*GW_OWNER*/); }

    /// Who owns each menu window (WinForms: the window that was active when the tree opened).
    public string Owners(IntPtr anchor)
    {
        var sb = new StringBuilder("owners: ");
        foreach (var l in levels)
        {
            if (l.D.IsDisposed || !l.D.IsHandleCreated) continue;
            IntPtr o = OwnerOf(l.D.Handle);
            string who = o == IntPtr.Zero ? "nobody" : o == anchor ? "the anchor window" : "window 0x" + o.ToInt64().ToString("X");
            foreach (var x in levels) if (x.D.IsHandleCreated && x.D.Handle == o) who = x.Name;
            sb.Append(l.Name + " <- " + who + (o != IntPtr.Zero ? (Topmost(o) ? " (topmost)" : " (not topmost)") : "") + "; ");
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ over time
    static bool HangsOff(ToolStripDropDown d, ToolStripDropDown of)
    {
        int n = 0;
        for (var p = MenuMotion.ParentOf(d); p != null && n < 16; p = MenuMotion.ParentOf(p), n++)
            if (ReferenceEquals(p, of)) return true;
        return false;
    }

    /// One look at every level: a line when something changed (opacity, the ghost's phase, where the
    /// ghost is among the tree's menu windows), and the tallies the verdicts read.
    public void Sample()
    {
        var v = Wins();
        foreach (var l in levels)
        {
            if (l.D.IsDisposed) continue;
            var g = LiquidGhost.Of(l.D);
            string line = (l.D.Visible ? "shown" : "not shown") + " opacity " + l.D.Opacity.ToString("0.0000");
            if (g == null) line += ", no ghost";
            else
            {
                if (l.D.Visible && l.D.Bounds != l.AtBegin && g.PhaseForTest != 3) l.Moved = true;
                string under, over;
                Among(v, l, g, out under, out over);
                l.Samples++;
                if (under.Length > 0) { l.Under++; if (l.UnderWhat.Length == 0) l.UnderWhat = under; }
                if (over.Length > 0) { l.Over++; if (l.OverWhat.Length == 0) l.OverWhat = over; }
                line += ", ghost slot " + g.SlotForTest() + " phase " + g.PhaseForTest +
                        (under.Length > 0 ? ", UNDER " + under : ", above every menu it hangs off") + (over.Length > 0 ? ", OVER " + over : "");
            }
            if (line == l.Seen) continue;
            l.Seen = line;
            Note(l.Name + ": " + line);
        }
    }

    // l's ghost among the other levels' visible windows that lie over l's place: the menus l hangs off
    // (and their shadows) that are above it - the pour plays behind them - and, while it pours in or
    // fades off, the menus that hang off l that are below it - it covers them
    void Among(List<Win> v, Level l, LiquidGhost g, out string under, out string over)
    {
        under = ""; over = "";
        int zg = -1;
        foreach (var w in v) if (w.H == g.Handle) zg = w.Z;
        if (zg < 0) return;
        // where the pour is drawn: the menu's own place (the ghost's window is larger: room for the swing)
        var mine = l.D.Visible ? l.D.Bounds : l.AtBegin;
        foreach (var x in levels)
        {
            if (ReferenceEquals(x, l) || x.D.IsDisposed || !x.D.IsHandleCreated || !x.D.Visible) continue;
            if (!x.D.Bounds.IntersectsWith(mine)) continue;
            bool parent = HangsOff(l.D, x.D), child = HangsOff(x.D, l.D);
            IntPtr shadow = MenuShadow.HandleOf(x.D);
            foreach (var w in v)
            {
                if (parent && w.Z < zg && w.H == x.D.Handle) under += (under.Length > 0 ? ", " : "") + x.Name;
                if (parent && w.Z < zg && w.H == shadow && IsWindowVisible(shadow)) under += (under.Length > 0 ? ", " : "") + x.Name + ".shadow";
                if (child && w.Z > zg && w.H == x.D.Handle && g.PhaseForTest != 3) over += (over.Length > 0 ? ", " : "") + x.Name;
            }
        }
    }

    /// Pumps messages (looking at the tree each time round) until done() or ms have passed.
    public bool Watch(Func<bool> done, int ms)
    {
        var t = Stopwatch.StartNew();
        while (true)
        {
            Application.DoEvents();
            Sample();
            if (done != null && done()) return true;
            if (t.ElapsedMilliseconds >= ms) return false;
            System.Threading.Thread.Sleep(1);
        }
    }

    // ------------------------------------------------------------------ verdicts
    public string Began(string name) { var l = Named(name); return l != null ? l.Began : ""; }
    public int SlotOf(string name) { var l = Named(name); return l != null ? l.SlotAtBegin : -1; }
    public int Samples(string name) { var l = Named(name); return l != null ? l.Samples : 0; }
    public bool WasMoved(string name) { var l = Named(name); return l != null && l.Moved; }
    public double PourMs(string name) { var l = Named(name); return l != null && l.LandedMs >= 0 && l.BeganMs >= 0 ? l.LandedMs - l.BeganMs : -1; }

    /// Looks in which name's ghost was under a menu it hangs off ("under root" ...).
    public int Under(string name) { var l = Named(name); return l != null ? l.Under : 0; }
    /// Looks in which name's ghost (pouring in, fading off) covered a menu that hangs off it.
    public int Over(string name) { var l = Named(name); return l != null ? l.Over : 0; }

    /// "under root in 17 of 23 looks" / "above the menus it hangs off in all 23 looks" (+ what it covered).
    public string Where(string name)
    {
        var l = Named(name);
        if (l == null) return "?";
        string s = l.Under > 0 ? "its ghost UNDER " + l.UnderWhat + " in " + l.Under + " of " + l.Samples + " looks" : "its ghost above the menus it hangs off in all " + l.Samples + " looks";
        if (l.Over > 0) s += ", OVER " + l.OverWhat + " in " + l.Over;
        return s;
    }

    /// A new count for name (before its next show).
    public void Forget(string name)
    {
        var l = Named(name);
        if (l == null) return;
        l.Under = 0; l.Over = 0; l.Samples = 0; l.UnderWhat = ""; l.OverWhat = ""; l.Began = ""; l.LandedMs = -1; l.BeganMs = -1;
    }

    /// The pour that began for `name` was laid out for the place the menu has: the ghost's window holds
    /// the menu, the pour ends on the menu's rect, it starts as a slit (at most `slit` px wide) on the
    /// menu's edge that faces its parent (leftOfParent: the right edge), and the menu has not moved since.
    public bool Aimed(string name, bool leftOfParent, float slit, out string why)
    {
        var l = Named(name);
        why = "";
        if (l == null || l.SlotAtBegin < 0) { why = "no ghost"; return false; }
        var to = Moved(l.ToAtBegin, l.GhostAtBegin);
        var from = Moved(l.FromAtBegin, l.GhostAtBegin);
        var at = l.D.Visible ? l.D.Bounds : l.AtBegin;
        if (!l.GhostAtBegin.Contains(l.AtBegin)) why += "the ghost's window " + R(l.GhostAtBegin) + " does not hold the menu " + R(l.AtBegin) + "; ";
        if (to != (RectangleF)at) why += "the pour ends on " + R(to) + ", the menu is at " + R(at) + "; ";
        float edge = leftOfParent ? at.Right - from.Right : from.Left - at.Left;
        if (Math.Abs(edge) > 0.5f || from.Width > slit + 0.5f || from.Top < at.Top || from.Bottom > at.Bottom)
            why += "the drop " + R(from) + " is not a slit on the menu's " + (leftOfParent ? "right" : "left") + " edge; ";
        if (l.Moved) why += "the menu moved after its pour began; ";
        return why.Length == 0;
    }

    // ------------------------------------------------------------------ the tray's ownership, without the focus
    /// WinForms makes every drop-down of an open menu tree an owned window of the window that was
    /// active when the tree opened (ToolStripManager.ModalMenuFilter's ActiveHwnd; for a tray menu
    /// NotifyIcon's own hidden window, which it makes the foreground window first), and forgets it
    /// when the tree has closed. A harness that takes no focus has no active window and its menus are
    /// owned by nobody. This names h as that window for the next tree to open (no activation, no
    /// focus; zero: nobody). False: this Windows.Forms keeps it some other way.
    public static bool OwnMenusBy(IntPtr h)
    {
        try
        {
            var t = typeof(ToolStripManager).GetNestedType("ModalMenuFilter", BindingFlags.NonPublic);
            if (t == null) return false;
            var inst = t.GetProperty("Instance", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            var active = t.GetProperty("ActiveHwndInternal", BindingFlags.NonPublic | BindingFlags.Instance);
            if (inst == null || active == null) return false;
            object filter = inst.GetValue(null, null);
            active.SetValue(filter, new HandleRef(filter, h), null);
            return true;
        }
        catch (Exception) { return false; }
    }
}
