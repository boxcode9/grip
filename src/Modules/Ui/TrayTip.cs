// Octo - the tray hover card: Windows' stock NotifyIcon tooltip replaced by a small Liquid Glass card
// in the popup's style (the octopus in a glass chip, the mode as the title, the rest in grey), shown
// next to the tray icon once the pointer rests on it, gone as soon as the pointer leaves the icon.
//
// The icon keeps its text (tray.Text) as its accessible name, so Narrator and keyboard users (Win+B)
// hear "Octo - dictation ...". The stock tooltip is kept off by blanking that text only while the pointer
// is on the icon: the shell sends WM_MOUSEMOVE as the pointer arrives, and a tip changed then is what the
// tooltip shows (the classic "fresh tooltip on mouse move" pattern), so it has nothing to show.
// Why not NOTIFYICON_VERSION_4 (which hides the stock tip by itself): WinForms' NotifyIcon switches on
// the whole lParam of its tray message, and version 4 puts the icon id in its high word, so every click
// and the menu would be ignored (self-tested); translating them back can't be proved against the real
// shell without showing an icon and clicking it.
//
// Wiring (Program.cs): TrayTip.Attach(tray) once the icon is visible; TrayTip.Set(text, tint, paused) on
// every tray update (it sets tray.Text while attached); TrayTip.Dispose() at exit. UI THREAD ONLY.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class TrayTip
{
    const int ShowAfterMs = 420, PollMs = 50;
    /// The card is the popup's capsule a size down (a hover card, not an announcement).
    public const float Compact = 0.88f;
    static NotifyIcon icon;
    static TipWindow win;
    static Timer poll;
    static string text = "", name = "";
    static Color mode = Color.Empty;
    static bool paused, hovering, suppressed, shellRect;
    static int hoverAt;
    static Rectangle iconRect;                 // screen px: from the shell, or a box that follows the pointer

    /// True once attached: the card replaces the stock tooltip and TrayTip owns tray.Text.
    public static bool Active { get { return icon != null; } }

    public static void Attach(NotifyIcon ni)
    {
        if (icon != null || ni == null) return;
        icon = ni;
        ni.MouseMove += delegate { OnMove(); };
        ni.MouseDown += delegate { Suppress(); };                          // a click or the menu: card off until the pointer leaves
        if (ni.ContextMenuStrip != null) ni.ContextMenuStrip.Opening += delegate { Suppress(); };
        poll = new Timer { Interval = PollMs };
        poll.Tick += delegate { Poll(); };
        ApplyName();
    }

    /// What the stock tooltip would say ("Octo - dictation (claude.exe) · pad on"), the mode colour
    /// (Paused when paused) and the pause state. Sets the icon's accessible name; refreshes the card if up.
    public static void Set(string tooltip, Color tint, bool sleep)
    {
        string t = tooltip ?? "";
        Color m = sleep || tint.ToArgb() == TrayArt.Paused.ToArgb() ? Color.Empty : tint;
        bool changed = t != text || m.ToArgb() != mode.ToArgb() || sleep != paused;
        text = t;
        name = Name(t);
        mode = m;
        paused = sleep;
        ApplyName();
        if (changed && win != null && win.Showing) ShowCard();
    }

    /// Pure (self-tested): the accessible name for the tooltip text (NotifyIcon allows 63 characters).
    public static string Name(string tooltip)
    {
        string t = (tooltip ?? "").Trim();
        return t.Length > 63 ? t.Substring(0, 62).TrimEnd() + "…" : t;
    }

    /// What tray.Text should be now: the name, blank while the pointer is on the icon (pure for tests).
    public static string TextFor(string accessibleName, bool pointerOnIcon) { return pointerOnIcon ? "" : accessibleName ?? ""; }

    static void ApplyName()
    {
        if (icon == null) return;
        string want = TextFor(name, hovering);
        try { if (icon.Text != want) icon.Text = want; }
        catch (Exception ex) { Log.Write("app", "tray text: " + ex.Message); }
    }

    public static void Dispose()
    {
        if (poll != null) { poll.Stop(); poll.Dispose(); poll = null; }
        if (win != null) { win.Dispose(); win = null; }
        icon = null;
    }

    static void OnMove()
    {
        var p = Cursor.Position;
        if (hovering)
        {
            // no rect from the shell: the box follows the pointer while the icon still says it's on it
            if (!shellRect) iconRect = FallbackRect(p);
            return;
        }
        hovering = true;
        ApplyName();                                                       // stock tooltip: nothing to show
        hoverAt = Environment.TickCount;
        Rectangle r;
        shellRect = IconRect(icon, out r);
        iconRect = shellRect ? r : FallbackRect(p);
        poll.Start();
    }

    static void Suppress()
    {
        suppressed = true;
        if (win != null) win.HideNow();
    }

    static void Poll()
    {
        if (icon == null) return;
        if (!Rectangle.Inflate(iconRect, 1, 1).Contains(Cursor.Position))
        {
            hovering = suppressed = false;
            poll.Stop();
            ApplyName();                                                   // the name is back for Narrator
            if (win != null) win.Dismiss();
            return;
        }
        if (!suppressed && (win == null || !win.Showing) && unchecked(Environment.TickCount - hoverAt) >= ShowAfterMs) ShowCard();
    }

    static void ShowCard()
    {
        if (win == null || win.IsDisposed) win = new TipWindow();
        string title, sub;
        Split(text, out title, out sub);
        win.ShowFor(title, sub, mode, paused, iconRect);
    }

    /// Pure (self-tested): the tooltip text as the card's title and grey line.
    /// "Octo - dictation (claude.exe) · pad on · LS on" -> "Dictation mode", "claude.exe  ·  Pad on  ·  Lossless Scaling on".
    public static void Split(string tooltip, out string title, out string sub)
    {
        string t = (tooltip ?? "").Trim();
        if (t.StartsWith("Grip - ") || t.StartsWith("Octo - ")) t = t.Substring(7);
        string[] parts = t.Split(new[] { " · " }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) { title = "Grip"; sub = ""; return; }
        string head = parts[0].Trim(), app = "";
        int lp = head.IndexOf(" (");
        if (lp > 0 && head.EndsWith(")")) { app = head.Substring(lp + 2, head.Length - lp - 3); head = head.Substring(0, lp); }
        if (head == "paused" || head == "Paused") title = "Paused";
        else if (head == "off" || head.Length == 0) title = "Grip";
        else title = Buttons.TitleCase(head);                 // no "mode" (12-06, #3)
        var rest = new List<string>();
        if (app.Length > 0) rest.Add(app);
        for (int i = 1; i < parts.Length; i++)
        {
            string p = parts[i].Trim();
            if (p.Length == 0) continue;
            if (p.StartsWith("LS ")) p = "Lossless Scaling " + p.Substring(3);
            else if (p == "couch") p = "Couch Mode";
            else if (p == "awake") p = "Keep Awake";
            rest.Add(Buttons.TitleCase(p));
        }
        sub = string.Join("  ·  ", rest.ToArray());
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NOTIFYICONIDENTIFIER { public int cbSize; public IntPtr hWnd; public int uID; public Guid guidItem; }
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out Native.RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);

    /// The icon's own window and id inside WinForms' NotifyIcon (private fields; false if they ever move).
    /// The window only exists once the icon has been shown (or MakeWindow made it).
    public static bool IconIdentity(NotifyIcon ni, out IntPtr hwnd, out int id)
    {
        hwnd = IntPtr.Zero;
        id = 0;
        try
        {
            var nw = Window(ni);
            var fi = typeof(NotifyIcon).GetField("id", BindingFlags.NonPublic | BindingFlags.Instance);
            if (nw == null || fi == null) return false;
            hwnd = nw.Handle;
            id = (int)fi.GetValue(ni);
            return hwnd != IntPtr.Zero;
        }
        catch (Exception) { return false; }
    }

    static NativeWindow Window(NotifyIcon ni)
    {
        var fw = typeof(NotifyIcon).GetField("window", BindingFlags.NonPublic | BindingFlags.Instance);
        return fw == null ? null : fw.GetValue(ni) as NativeWindow;
    }

    /// Tests: makes the (hidden) message window of an icon that is not shown, so its messages can be
    /// sent to it without anything appearing in the tray. False if WinForms' internals moved.
    public static bool MakeWindow(NotifyIcon ni)
    {
        try
        {
            var nw = Window(ni);
            if (nw == null) return false;
            if (nw.Handle == IntPtr.Zero) nw.CreateHandle(new CreateParams());
            return nw.Handle != IntPtr.Zero;
        }
        catch (Exception) { return false; }
    }

    /// Where the shell has the icon (taskbar or the open overflow flyout). hr = the shell's answer
    /// (0 = S_OK); false without a shown icon or an empty rect.
    public static bool ShellRect(NotifyIcon ni, out Rectangle r, out int hr)
    {
        r = Rectangle.Empty;
        hr = -1;
        IntPtr h;
        int id;
        if (ni == null || !IconIdentity(ni, out h, out id)) return false;
        try
        {
            var nid = new NOTIFYICONIDENTIFIER { cbSize = Marshal.SizeOf(typeof(NOTIFYICONIDENTIFIER)), hWnd = h, uID = id };
            Native.RECT rc;
            hr = Shell_NotifyIconGetRect(ref nid, out rc);
            if (hr != 0) return false;
            r = Rectangle.FromLTRB(rc.L, rc.T, rc.R, rc.B);
            return r.Width > 0 && r.Height > 0;
        }
        catch (Exception) { return false; }
    }

    static bool IconRect(NotifyIcon ni, out Rectangle r)
    {
        int hr;
        return ShellRect(ni, out r, out hr);
    }

    /// No rect from the shell: a tray-button-wide box centred on the pointer (re-centred on every move
    /// the icon reports), as tall as the notification area when the pointer is in it, so resting or
    /// moving on the icon never makes the card flicker.
    static Rectangle FallbackRect(Point p)
    {
        float dpi = UiScale.DpiAt(p);
        Rectangle tray;
        if (NotifyArea(out tray) && tray.Contains(p)) return Fallback(p, tray, dpi);
        return Fallback(p, Rectangle.Empty, dpi);
    }

    /// Pure (self-tested): the fallback box for pointer p; area = the notification area (empty = unknown).
    public static Rectangle Fallback(Point p, Rectangle area, float dpi)
    {
        int half = (int)Math.Round(12 * dpi);
        var box = new Rectangle(p.X - half, p.Y - half, 2 * half, 2 * half);
        if (area.Width > 0 && area.Height > 0 && area.Contains(p))
        {
            if (area.Width >= area.Height) box = Rectangle.FromLTRB(box.Left, area.Top, box.Right, area.Bottom);   // horizontal taskbar
            else box = Rectangle.FromLTRB(area.Left, box.Top, area.Right, box.Bottom);                              // vertical one
        }
        return box;
    }

    /// Shell_TrayWnd -> TrayNotifyWnd: the notification area of the main taskbar (screen px).
    static bool NotifyArea(out Rectangle r)
    {
        r = Rectangle.Empty;
        try
        {
            IntPtr bar = FindWindow("Shell_TrayWnd", null);
            if (bar == IntPtr.Zero) return false;
            IntPtr area = FindWindowEx(bar, IntPtr.Zero, "TrayNotifyWnd", null);
            Native.RECT rc;
            if (!Native.GetWindowRect(area != IntPtr.Zero ? area : bar, out rc)) return false;
            r = Rectangle.FromLTRB(rc.L, rc.T, rc.R, rc.B);
            return r.Width > 0 && r.Height > 0;
        }
        catch (Exception) { return false; }
    }

    /// Pure (self-tested): the card's window for a capsule of size cap next to the icon at near: above a
    /// bottom taskbar (below a top one, beside a side one), centred on the icon, inside the working area.
    /// anchor = the capsule edge facing the icon (window px), where it springs from.
    public static Rectangle Place(Rectangle near, Rectangle wa, SizeF cap, float k, out PointF anchor)
    {
        Size ws = HudArt.WindowSize(cap, k);
        RectangleF ci = HudArt.CapsuleIn(cap, k);
        float gap = 8 * k, m = 6 * k;
        float cx = near.X + near.Width / 2f, cy = near.Y + near.Height / 2f;
        float x = Clamp(cx - cap.Width / 2, wa.Left + m, wa.Right - m - cap.Width), y;
        if (near.Top >= wa.Bottom - 2) { y = wa.Bottom - gap - cap.Height; anchor = new PointF(ci.X + ci.Width / 2, ci.Bottom); }
        else if (near.Bottom <= wa.Top + 2) { y = wa.Top + gap; anchor = new PointF(ci.X + ci.Width / 2, ci.Y); }
        else if (near.Left >= wa.Right - 2)
        {
            x = wa.Right - gap - cap.Width;
            y = Clamp(cy - cap.Height / 2, wa.Top + m, wa.Bottom - m - cap.Height);
            anchor = new PointF(ci.Right, ci.Y + ci.Height / 2);
        }
        else if (near.Right <= wa.Left + 2)
        {
            x = wa.Left + gap;
            y = Clamp(cy - cap.Height / 2, wa.Top + m, wa.Bottom - m - cap.Height);
            anchor = new PointF(ci.X, ci.Y + ci.Height / 2);
        }
        else
        {
            // the overflow flyout (above the taskbar): above the icon, or below it if there's no room
            y = near.Top - gap - cap.Height;
            anchor = new PointF(ci.X + ci.Width / 2, ci.Bottom);
            if (y < wa.Top + m) { y = near.Bottom + gap; anchor = new PointF(ci.X + ci.Width / 2, ci.Y); }
        }
        return new Rectangle((int)Math.Round(x - ci.X), (int)Math.Round(y - ci.Y), ws.Width, ws.Height);
    }

    static float Clamp(float v, float lo, float hi) { return hi < lo ? lo : Math.Max(lo, Math.Min(hi, v)); }

    /// Round 8 (H9 12-07: "like the liquid glass from a droplet expanding"): the edge a tray card's drop
    /// comes out of (screen y), as Place puts the card. A bottom taskbar: it rises out of the taskbar's top
    /// (up = true). A top one: it falls from the monitor's top, as the popup does. A side taskbar or the
    /// overflow flyout: none (int.MinValue) - the card grows out of its symbol's circle instead.
    public static void DropEdge(Rectangle near, Rectangle wa, out int edgeY, out bool up)
    {
        up = false;
        edgeY = int.MinValue;
        if (near.Top >= wa.Bottom - 2) { edgeY = wa.Bottom; up = true; }
        else if (near.Bottom <= wa.Top + 2) edgeY = Screen.FromRectangle(near).Bounds.Top;
    }

    /// The card's content (also --render): the template octopus in the chip, with the mode dot.
    public static HudArt.Card Card(string title, string sub, Color modeDot, bool sleep, float k, out Bitmap octo)
    {
        float chip = (float)Math.Round((string.IsNullOrEmpty(sub) ? HudArt.HOne : HudArt.HTwo) * k) - 2 * HudArt.Inset * k;
        int s = Math.Max(16, (int)Math.Round(chip * 0.62f));
        octo = GripLogo.Tray(s, modeDot, sleep, Color.Empty);
        return new HudArt.Card { Title = title ?? "", Sub = sub ?? "", Icon = octo };
    }

    sealed class TipWindow : HudWindow
    {
        Bitmap octo;
        protected override bool ClearGlass { get { return true; } }  // round 7: as clear as the quick menu's beads

        public TipWindow() { Morph = true; }                         // round 8: a drop out of the taskbar

        public void ShowFor(string title, string sub, Color modeDot, bool sleep, Rectangle near)
        {
            var scr = Screen.FromRectangle(near);
            float k = UiScale.DpiAt(new Point(near.X + near.Width / 2, near.Y + near.Height / 2)) * Compact;
            Bitmap o;
            var c = Card(title, sub, modeDot, sleep, k, out o);
            SizeF cap = HudArt.Measure(c, k, Math.Min(scr.WorkingArea.Width - 24 * k, 440 * k));
            PointF anchor;
            Rectangle w = Place(near, scr.WorkingArea, cap, k, out anchor);
            DropEdge(near, scr.WorkingArea, out DropFromY, out DropUp);
            Present(c, cap, k, w, anchor, 0.92f);
            if (octo != null) octo.Dispose();
            octo = o;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && octo != null) { octo.Dispose(); octo = null; }
            base.Dispose(disposing);
        }
    }
}
