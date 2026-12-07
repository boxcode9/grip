// Grip - the card a left click on the tray icon shows (#7, 12-06: a left click used to flip the mode,
// and H9 sometimes clicked it by accident). It only shows the mode and the app in front. When the
// app has no preset (or its preset says another mode) it carries Save (#9); right after a save, Undo
// for 5 s (E4). The card takes clicks but is never activated, so the app in front keeps the keyboard
// focus. It goes after HoldMs (not while the pointer is on it), or after a click.
// UI THREAD ONLY.
using System;
using System.Drawing;
using System.Windows.Forms;

sealed class ModeCard : HudWindow
{
    public const int HoldMs = 4000;
    protected override bool ClearGlass { get { return true; } }      // round 7: as clear as the quick menu's beads
    readonly Timer life = new Timer();
    HudArt.Card card;
    SizeF cap;
    float k = 1;
    Bitmap octo;
    Action onButton;

    public ModeCard()
    {
        Morph = true;                         // round 8: a drop out of the taskbar (TrayTip.DropEdge), not a spring
        life.Tick += delegate
        {
            if (Visible && Bounds.Contains(Cursor.Position)) return;     // being read or about to be clicked
            life.Stop();
            Dismiss();
        };
    }

    protected override bool Clickable { get { return true; } }
    protected override bool ClicksOnGpu { get { return true; } }      // round 8: it drops out of the taskbar too

    // GPU window: clicks go through except while the pointer is over the capsule (polled: a click-through
    // window hears nothing of the mouse)
    readonly Timer hover = new Timer { Interval = 30 };
    bool hoverWired;

    void Hover()
    {
        if (!Visible || !GpuWindow) { hover.Stop(); ClickThrough(true); return; }
        var r = CapIn();
        var p = PointToClient(Cursor.Position);
        ClickThrough(!r.Contains(p.X, p.Y));
    }

    /// button null = no button. click runs on the UI thread when the button is clicked.
    public void ShowFor(NotifyIcon tray, string title, string sub, Color modeDot, bool sleep, string button, bool blue, Action click)
    {
        Rectangle near;
        int hr;
        if (!TrayTip.ShellRect(tray, out near, out hr))
        {
            var p = Cursor.Position;
            near = TrayTip.Fallback(p, Screen.FromPoint(p).WorkingArea, UiScale.DpiAt(p));
        }
        var scr = Screen.FromRectangle(near);
        k = UiScale.DpiAt(new Point(near.X + near.Width / 2, near.Y + near.Height / 2));
        Bitmap o;
        var c = TrayTip.Card(title, sub, modeDot, sleep, k, out o);
        c.Button = button;
        c.ButtonBlue = blue;
        cap = HudArt.Measure(c, k, Math.Min(scr.WorkingArea.Width - 24 * k, 480 * k));
        PointF anchor;
        Rectangle w = TrayTip.Place(near, scr.WorkingArea, cap, k, out anchor);
        TrayTip.DropEdge(near, scr.WorkingArea, out DropFromY, out DropUp);
        card = c;
        onButton = click;
        Present(c, cap, k, w, anchor, 0.92f);
        if (!hoverWired) { hoverWired = true; hover.Tick += delegate { Hover(); }; }
        if (GpuWindow) { ClickThrough(true); hover.Start(); } else hover.Stop();
        if (octo != null) octo.Dispose();
        octo = o;
        life.Stop();
        life.Interval = HoldMs;
        life.Start();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || card == null) return;
        RectangleF br = HudArt.ButtonRect(card, CapIn(), k);               // (the GPU window may have rows above it)
        Action act = onButton;
        if (act != null && br.Contains(e.Location)) { onButton = null; act(); }
        else { life.Stop(); Dismiss(); }                              // anywhere else on the card closes it
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            life.Dispose();
            hover.Dispose();
            if (octo != null) { octo.Dispose(); octo = null; }
        }
        base.Dispose(disposing);
    }
}
