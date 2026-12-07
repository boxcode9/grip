// Octo - the Settings window's top bar (12-05, H9: the boxed sidebar and the left-hand traffic lights
// are out; "focus on the liquid side").
// One band of the window's own glass across the top, and the window's caption (drag it, double-click
// to zoom):
//   left    the Octo tile and name;
//   centre  the pages as tabs in a recessed glass track. The selection is one drop of lighter glass
//           that FLOWS to the tab picked: its leading edge runs ahead, the trailing edge follows, so it
//           stretches and thins on the way and gathers again where it lands;
//   right   minimise, zoom, close, in Windows' order (MacChrome.Buttons).
// Text is drawn by Windows (ClearType, Segoe UI Variable) like the rest of the window: the old
// sidebar's text was GDI+ grey-scale over acrylic and read blurred.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed class MacToolbar : Control, IMacScaled, IMacBackdrop, IMacPaint
{
    public const float Hh = 58, TrackH = 36, TrackPad = 3, TabGap = 2, LogoX = 18, Logo = 28, SideGap = 14;
    float S = 1;
    string title = "";
    float edge;
    Bitmap logo;
    public readonly List<MacNavItem> Items = new List<MacNavItem>();
    public Func<int, int[]> ColumnFor;                       // width -> { x, width } of the card column (unused by the bar itself; kept for callers)
    public Func<Point> ContentOrigin;                        // the page content's (0, 0) in the window (null: none)

    // the selection drop: its left and right edges, each on a spring of its own
    readonly Spring selL = Lg.Springy(0, LeadResponse, LeadDamping), selR = Lg.Springy(0, LeadResponse, LeadDamping);
    public const float LeadResponse = 0.24f, LeadDamping = 0.86f, TrailResponse = 0.40f, TrailDamping = 0.80f;
    Func<float, bool> selStep;
    int selected = -1;
    bool compact, nameShown = true;
    Rectangle track;

    int hotBtn = -1, downBtn = -1;

    public MacToolbar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Mac.Window;
        AccessibleRole = AccessibleRole.TitleBar;
    }

    public float UiScale { get { return S; } }
    public Size Preferred { get { return Size; } }
    int Px(float v) { return (int)Math.Round(v * S); }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; DropLogo(); Arrange(); Invalidate(); }
    }

    protected override void WndProc(ref Message m) { if (!MacChrome.Pass(this, ref m)) base.WndProc(ref m); }

    void DropLogo() { if (logo != null) { logo.Dispose(); logo = null; } }

    /// The page shown (the window's accessible title; the tabs show which one it is).
    public string Title
    {
        get { return title; }
        set { title = value ?? ""; AccessibleName = title; }
    }

    // ------------------------------------------------------------------ tabs
    public MacNavItem Add(string name, string glyph, Color tile)
    {
        var it = new MacNavItem(name, glyph, tile);
        MacUi.Adopt(it, S);
        it.TabIndex = Items.Count;
        Items.Add(it);
        Controls.Add(it);
        Arrange();
        return it;
    }

    /// The recessed track the tabs sit in (bar px).
    public Rectangle TrackRect { get { return track; } }
    /// Tabs show their symbol only (the window is too narrow for the names).
    public bool Compact { get { return compact; } }

    /// Pure (self-tested): the track's left edge for a bar w wide: centred in the window, pushed aside
    /// only when the logo block (ends at leftEnd) or the buttons (start at rightStart) are in the way.
    internal static int TrackLeft(int w, int trackW, int leftEnd, int rightStart)
    {
        int x = (w - trackW) / 2;
        if (x + trackW > rightStart) x = rightStart - trackW;
        if (x < leftEnd) x = leftEnd;
        return x;
    }

    public void Arrange()
    {
        if (Width <= 0 || Height <= 0 || Items.Count == 0) { track = Rectangle.Empty; return; }
        var f = MacUi.Font(13, 600, S);
        int pad = Px(TrackPad), gap = Px(TabGap), th = Px(TrackH), tabH = th - 2 * pad;
        int nameW = MacUi.Measure("Grip", MacUi.Font(14, 600, S)).Width;
        int leftBare = Px(LogoX + Logo) + Px(SideGap), leftFull = Px(LogoX + Logo + 9) + nameW + Px(SideGap);
        int rightStart = MacChrome.ButtonsGroup(Width, Height, S).Left - Px(SideGap);
        var widths = new int[Items.Count];
        int total = 2 * pad + gap * (Items.Count - 1);
        for (int i = 0; i < Items.Count; i++)
        {
            widths[i] = Px(MacNavItem.PadL + MacNavItem.Tile + MacNavItem.Gap) + MacUi.Measure(Items[i].Text, f).Width + Px(MacNavItem.PadR);
            total += widths[i];
        }
        nameShown = true;
        compact = false;
        if (total > rightStart - leftFull)
        {
            nameShown = false;                                 // the name goes first, then the tabs' own names
            if (total > rightStart - leftBare)
            {
                compact = true;
                total = 2 * pad + gap * (Items.Count - 1);
                for (int i = 0; i < Items.Count; i++) { widths[i] = Px(MacNavItem.PadL + MacNavItem.Tile + MacNavItem.PadL); total += widths[i]; }
            }
        }
        int x0 = TrackLeft(Width, total, nameShown ? leftFull : leftBare, rightStart);
        track = new Rectangle(x0, (Height - th) / 2, total, th);
        int x = x0 + pad;
        for (int i = 0; i < Items.Count; i++)
        {
            Items[i].Compact = compact;
            Items[i].SetBounds(x, track.Y + pad, widths[i], tabH);
            x += widths[i] + gap;
        }
        if (selected >= 0 && selected < Items.Count)
        {
            selL.Snap(Items[selected].Left);
            selR.Snap(Items[selected].Right);
        }
        Invalidate(true);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

    /// The tab picked: the drop flows there (or is simply there, when nothing may move).
    public void Select(int i)
    {
        if (i < 0 || i >= Items.Count) return;
        bool first = selected < 0;
        selected = i;
        float l = Items[i].Left, r = Items[i].Right;
        if (first || !MacUi.Moving(this)) { selL.Snap(l); selR.Snap(r); Invalidate(true); return; }
        // the edge that leads the way is quick, the one behind is slow: the drop stretches, then gathers
        bool right = l + r > selL.Value + selR.Value;
        Tune(right ? selR : selL, LeadResponse, LeadDamping);
        Tune(right ? selL : selR, TrailResponse, TrailDamping);
        selL.Target = l;
        selR.Target = r;
        if (selStep == null)
            selStep = delegate(float dt)
            {
                if (IsDisposed) return false;
                bool a = Lg.Run(selL, dt), b = Lg.Run(selR, dt);
                if (!track.IsEmpty) Invalidate(Rectangle.Inflate(track, Px(4), Px(8)), true);
                FrameClock.Paint(this);
                return a || b;
            };
        MacAnim.Run(selStep);
    }

    static void Tune(Spring s, float response, float damping)
    {
        s.Stiffness = (float)Math.Pow(2 * Math.PI / response, 2);
        s.Damping = (float)(4 * Math.PI * damping / response);
    }

    /// The drop right now (bar px). Tests.
    internal RectangleF DropRect
    {
        get
        {
            int pad = Px(TrackPad);
            float l = Math.Min(selL.Value, selR.Value), r = Math.Max(selL.Value, selR.Value);
            float rest = selected >= 0 && selected < Items.Count ? Items[selected].Width : r - l;
            float h = (track.Height - 2 * pad) * Thin(r - l, rest);
            return new RectangleF(l, track.Y + pad + (track.Height - 2 * pad - h) / 2f, Math.Max(1, r - l), h);
        }
    }

    /// Pure (self-tested): how tall the drop is (x its resting height) while it is `width` wide and
    /// `rest` at rest: stretched it thins (the glass has to come from somewhere), never under 78 %;
    /// squeezed it stays whole.
    internal static float Thin(float width, float rest)
    {
        if (rest <= 0 || width <= rest) return 1f;
        float over = Math.Min(1.2f, (width - rest) / rest);
        return 1f - 0.22f * (over / 1.2f) * (2 - over / 1.2f);
    }

    // ------------------------------------------------------------------ window buttons
    /// The window button at p (bar px): 0 close, 1 minimise, 2 zoom, or -1.
    public int LightAt(Point p) { return MacChrome.ButtonAt(p, Width, Height, S); }
    public Rectangle LightsRect { get { return MacChrome.ButtonsGroup(Width, Height, S); } }
    /// The button under the pointer (-1 = none), and the one held down.
    public int LightsHover { get { return hotBtn; } set { if (hotBtn == value) return; hotBtn = value; InvalidateButtons(); } }
    public bool LightsHot { get { return hotBtn >= 0; } }
    public int LightsDown { get { return downBtn; } set { if (downBtn == value) return; downBtn = value; InvalidateButtons(); } }
    void InvalidateButtons() { if (IsHandleCreated) Invalidate(Rectangle.Inflate(LightsRect, Px(4), Px(4))); }

    // ------------------------------------------------------------------ the pane
    /// 0 = nothing under the bar .. 1 = content has scrolled under it (a darker pane, a hairline).
    /// Set on every scroll step: repaints only when the amount or the content's position changed.
    public float Edge
    {
        get { return edge; }
        set
        {
            float v = Theme.Clamp01(value);
            Point o = Origin();
            if (v == edge && o == paintedAt) return;
            edge = v;
            paintedAt = o;
            Invalidate(true);
        }
    }
    Point paintedAt = new Point(int.MinValue, int.MinValue);

    protected override void OnPaintBackground(PaintEventArgs e) { }

    Point Origin()
    {
        if (ContentOrigin == null) return Point.Empty;
        Point o = ContentOrigin(), me = MacGlassBar.InWindow(this);
        return new Point(o.X - me.X, o.Y - me.Y);
    }

    /// Under a tab: the bar's glass, the track and the drop.
    public void PaintBackdrop(Graphics g, Point at)
    {
        g.TranslateTransform(-at.X, -at.Y);
        MacGlassBar.Paint(g, Rectangle.Ceiling(g.VisibleClipBounds), Origin(), edge, 0, Width, Height - 1, this);
        PaintTrack(g);
    }

    void PaintTrack(Graphics g)
    {
        if (track.IsEmpty) return;
        var st = g.Save();
        Theme.Smooth(g);
        var tr = (RectangleF)track;
        // the track: a channel pressed into the pane (darker inside, a shade under its top lip, light
        // caught on the lower lip)
        using (var p = Glass.Capsule(tr))
        {
            using (var b = new SolidBrush(Color.FromArgb(MacAmbient.On ? 74 : 255, MacAmbient.On ? Color.FromArgb(6, 6, 10) : Theme.Mix(Theme.Mac.Window, Color.Black, 0.22f)))) g.FillPath(b, p);
            using (var lg = new LinearGradientBrush(RectangleF.Inflate(tr, 1, 1), Color.White, Color.White, 90f))
            {
                lg.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(70, 0, 0, 0), Color.FromArgb(14, 0, 0, 0), Color.FromArgb(14, 255, 255, 255), Color.FromArgb(40, 255, 255, 255) },
                    Positions = new[] { 0f, 0.35f, 0.7f, 1f }
                };
                using (var pen = new Pen(lg, Math.Max(1f, S)))
                using (var ip = Glass.Capsule(RectangleF.Inflate(tr, -0.5f * S, -0.5f * S)))
                    g.DrawPath(pen, ip);
            }
        }
        if (selected >= 0) PaintDrop(g, DropRect, MacUi.WindowActive(this));
        g.Restore(st);
    }

    /// The selection: a drop of lighter glass lying in the track.
    internal static void PaintDrop(Graphics g, RectangleF r, bool active, float s)
    {
        if (r.Width < 2 || r.Height < 2) return;
        // its shadow in the channel
        for (int i = 2; i >= 1; i--)
            using (var sp = Glass.Capsule(new RectangleF(r.X - i * 0.4f * s, r.Y + i * 0.9f * s, r.Width + i * 0.8f * s, r.Height + i * 0.2f * s)))
            using (var sb = new SolidBrush(Color.FromArgb(active ? 30 : 18, 0, 0, 0)))
                g.FillPath(sb, sp);
        using (var p = Glass.Capsule(r))
        {
            int top = active ? 58 : 34, bottom = active ? 30 : 20;
            using (var lg = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(top, 255, 255, 255), Color.FromArgb(bottom, 255, 255, 255), 90f))
                g.FillPath(lg, p);
            var st = g.Save();
            g.SetClip(p, CombineMode.Intersect);
            // light gathered along the lower edge (a drop is a lens: it throws its light down and forward)
            using (var bl = new LinearGradientBrush(new RectangleF(r.X, r.Bottom - r.Height * 0.42f - 1, r.Width, r.Height * 0.42f + 2), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(active ? 26 : 12, 255, 255, 255), 90f))
                g.FillRectangle(bl, r.X, r.Bottom - r.Height * 0.42f, r.Width, r.Height * 0.42f);
            g.Restore(st);
        }
        MacUi.Rim(g, r, r.Height / 2f, s, active ? 1.5f : 0.9f);
    }

    void PaintDrop(Graphics g, RectangleF r, bool active) { PaintDrop(g, r, active, S); }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        MacGlassBar.Paint(g, e.ClipRectangle, Origin(), edge, 0, Width, Height - 1, this);
        PaintTrack(g);
        Theme.Smooth(g);

        // identity: the Grip logo (the X5s's glass grips around a violet screen) and the name
        int lp = Px(Logo), lx = Px(LogoX), ly = (Height - lp) / 2;
        var lt = new RectangleF(lx, ly, lp, lp);
        if (e.ClipRectangle.IntersectsWith(Rectangle.Inflate(Rectangle.Round(lt), Px(8), Px(10))))
        {
            // (painted once into a picture of its own: the bar repaints as content scrolls under it)
            int lm = Px(10);
            if (logo == null)
            {
                try
                {
                    logo = new Bitmap(lp + 2 * lm, lp + 2 * lm, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (var lgx = Graphics.FromImage(logo)) GripLogo.Paint(lgx, new RectangleF(lm, lm, lp, lp));
                }
                catch (Exception) { DropLogo(); }
            }
            if (logo != null) g.DrawImage(logo, new Rectangle(lx - lm, ly - lm, logo.Width, logo.Height));     // (sized in px: a bitmap's own DPI must not scale it)
        }
        if (nameShown)
            MacUi.Text(g, "Grip", MacUi.Font(14, 600, S), new Rectangle(lx + lp + Px(9), 0, Math.Max(10, track.Left - (lx + lp + Px(9))), Height), Theme.Mac.Label,
                       TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

        var f = FindForm();
        MacChrome.Buttons(g, Width, Height, S, MacUi.WindowActive(this), hotBtn, downBtn, f != null && f.WindowState == FormWindowState.Maximized);
    }

    /// The whole bar with its tabs into g (renders; QA).
    internal void RenderTo(Graphics g)
    {
        using (var e = new PaintEventArgs(g, ClientRectangle)) OnPaint(e);
        foreach (var it in Items)
        {
            var st = g.Save();
            g.TranslateTransform(it.Left, it.Top);
            g.SetClip(new Rectangle(0, 0, it.Width, it.Height));
            it.PaintItem(g);
            g.Restore(st);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) DropLogo();
        base.Dispose(disposing);
    }
}

/// One page's tab in the top bar: its coloured glass tile and its name. The selection itself is the
/// bar's drop under it (MacToolbar); the tab's own part is its text, which lights up as the drop arrives.
sealed class MacNavItem : Control, IMacScaled, IMacPaint
{
    public const float Tile = 20, PadL = 8, Gap = 7, PadR = 13;
    float S = 1;
    readonly string glyph;
    readonly Color tile;
    bool selected, hot, compact;
    // the name lights up and dims (selection, hover) instead of switching
    readonly Spring selA = new Spring(0) { Stiffness = 520, Damping = 44 }, hotA = new Spring(0) { Stiffness = 640, Damping = 50 };
    Func<float, bool> glide;

    public event EventHandler Picked;

    public MacNavItem(string name, string glyph, Color tile)
    {
        this.glyph = glyph;
        this.tile = tile;
        Text = name;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Theme.Mac.Window;
        AccessibleRole = AccessibleRole.PageTab;
        AccessibleName = name + " page";
    }

    public float UiScale { get { return S; } }
    public Size Preferred { get { return Size; } }
    public string Glyph { get { return glyph; } }
    public Color TileColor { get { return tile; } }
    /// Symbol only (the bar is too narrow for names).
    public bool Compact { get { return compact; } set { if (compact == value) return; compact = value; Invalidate(); } }

    public bool Selected
    {
        get { return selected; }
        set { if (selected == value) return; selected = value; Glide(); AccessibilityNotifyClients(AccessibleEvents.StateChange, -1); }
    }

    void Glide()
    {
        selA.Target = selected ? 1 : 0;
        hotA.Target = hot ? 1 : 0;
        if (!MacUi.Moving(this)) { selA.Snap(selA.Target); hotA.Snap(hotA.Target); Invalidate(); return; }
        if (glide == null)
            glide = delegate(float dt)
            {
                if (IsDisposed) return false;
                bool a = Lg.Run(selA, dt), b = Lg.Run(hotA, dt);     // in small slices: stable however long the frame took
                Invalidate();
                return a || b;
            };
        MacAnim.Run(glide);
    }

    /// 0..1: how far the selection is in (tests).
    internal float SelectionShown { get { return selA.Value; } }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) S *= f;
    }

    void Pick() { if (Picked != null) Picked(this, EventArgs.Empty); }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Glide(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Glide(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        Pick();
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnChangeUICues(UICuesEventArgs e) { base.OnChangeUICues(e); Invalidate(); }

    protected override bool IsInputKey(Keys k)
    {
        Keys code = k & Keys.KeyCode;
        if (code == Keys.Up || code == Keys.Down || code == Keys.Left || code == Keys.Right || code == Keys.Enter || code == Keys.Space) return true;
        return base.IsInputKey(k);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { Pick(); e.Handled = true; return; }
        // the tabs are one tab stop: the arrows move along them (Up / Down too, as the old list did)
        int step = e.KeyCode == Keys.Right || e.KeyCode == Keys.Down ? 1 : e.KeyCode == Keys.Left || e.KeyCode == Keys.Up ? -1 : 0;
        if (step == 0) return;
        e.Handled = true;
        var bar = Parent as MacToolbar;
        if (bar == null) return;
        int i = bar.Items.IndexOf(this) + step;
        if (i < 0 || i >= bar.Items.Count) return;
        bar.Items[i].Focus();
        bar.Items[i].Pick();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        MacUi.PaintBehind(this, e.Graphics);
        PaintItem(e.Graphics);
    }

    /// The tab itself (tile, name, focus ring) at (0, 0), over whatever is already there.
    internal void PaintItem(Graphics g)
    {
        Theme.Smooth(g);
        bool active = MacUi.WindowActive(this);
        float sa = Theme.Clamp01(selA.Value), ha = Theme.Clamp01(hotA.Value) * (1 - sa);
        var shape = new RectangleF(0, 0, Width, Height);
        if (ha > 0.004f)
            using (var p = Glass.Capsule(shape))
            using (var b = new SolidBrush(Color.FromArgb((int)(16 * ha), 255, 255, 255)))
                g.FillPath(b, p);
        if (Focused && MacUi.Cues(this))
        {
            float w = Math.Max(1f, 1.5f * S), inset = 1.5f * S;
            using (var p = Glass.Capsule(RectangleF.Inflate(shape, -inset, -inset)))
            using (var pen = new Pen(Color.FromArgb(selected ? 190 : 130, 255, 255, 255), w))
                g.DrawPath(pen, p);
        }
        float ts = Tile * S;
        float tx = compact ? (Width - ts) / 2f : PadL * S;
        var tr = new RectangleF(tx, (Height - ts) / 2f, ts, ts);
        MacUi.Tile(g, tr, tile, glyph, S, false);
        if (compact) return;
        int x = (int)Math.Round(tr.Right + Gap * S);
        Color ink = Theme.Mix(Theme.Mix(Theme.Mac.Label2, Theme.Mac.Label, Math.Max(sa, 0.55f * Theme.Clamp01(hotA.Value))), Color.White, active ? 0.35f * sa : 0);
        MacUi.Text(g, Text, MacUi.Font(13, 600, S), new Rectangle(x, 0, Math.Max(4, Width - x), Height - (int)Math.Round(1 * S)), ink,
                   TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }

    protected override AccessibleObject CreateAccessibilityInstance() { return new Acc(this); }

    sealed class Acc : ControlAccessibleObject
    {
        readonly MacNavItem n;
        public Acc(MacNavItem n) : base(n) { this.n = n; }
        public override AccessibleRole Role { get { return AccessibleRole.PageTab; } }
        public override AccessibleStates State
        {
            get { var s = base.State | AccessibleStates.Selectable; if (n.selected) s |= AccessibleStates.Selected; return s; }
        }
        public override string DefaultAction { get { return "Select"; } }
        public override void DoDefaultAction() { n.Pick(); }
    }
}
