// Grip - macOS Tahoe System Settings layout pieces for the Settings window: the floating glass
// sidebar (traffic lights, identity row, nav rows), the toolbar band with the page title, the
// scrolling page (hero header + inset-grouped cards, overlay scroller that fades), the collapsible
// card and the bottom bar. Colours from Theme.Mac; logical px (96 dpi) times the scale each piece
// was given (ScaleControl), so a DPI change re-lays everything out crisply.
// The sidebar is the one see-through surface: over the window's live DWM backdrop it paints with
// premultiplied alpha (MacDib), so the desktop shows blurred through its tint; with Glass.Solid, no
// backdrop, or older Windows it paints the same panel solid.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

/// One row inside a card: a painted label (+ hint) on the left, a control on the right; or a
/// leading control in place of the label (app rules, action buttons). Trail = far right (remove).
sealed class MacRow
{
    public string Label, Hint;
    public Control Ctl, Lead, Trail;
    internal int Y, H;
    internal Rectangle LabelRect, HintRect;
}

/// A Tahoe "inset grouped" card with a disclosure header: title, summary, chevron. Open, the rows
/// follow in the same card, divided by hairlines inset from the left. Continuous (squircle) corners.
sealed class MacCard : Control, IMacScaled, IMacBackdrop, IMacPaint
{
    public const float HeadH = 44, PadX = 16, Radius = 14;
    /// Secondary text (row hints, the description, the footer): 12 px reads at 100 % (11 was faint).
    public const float HintPx = 12;
    float S = 1;
    readonly string title, description;
    string footer;
    public Func<string> Summary;
    public readonly List<MacRow> Rows = new List<MacRow>();
    readonly Spring open = new Spring(0) { Stiffness = 300, Damping = 27 };     // liquid: opens a touch past its height, then settles
    /// How far past its open height the pane may swing (share of its body).
    internal const float Swing = 1.06f;
    readonly Func<float, bool> step;
    bool isOpen, hotHead, downHead, childrenShown = true;
    int bodyH, shapeBodyH;           // open: everything under the header / the part inside the card's shape
    Rectangle descRect, footRect;

    public event EventHandler HeaderClick;          // the header was clicked / toggled from the keyboard
    public event EventHandler HeightChanged;        // height moved (opening / closing / re-layout)
    public event Action<Control> FocusInside;       // a control in this card got focus

    public MacCard(string title, string description)
    {
        this.title = title;
        this.description = description;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Theme.Mac.Group;
        ForeColor = Theme.Mac.Label;
        AccessibleRole = AccessibleRole.PushButton;
        step = delegate(float dt)
        {
            if (IsDisposed) return false;
            bool more = open.Step(dt);
            ApplyHeight();
            if (!more) { ShowChildren(isOpen); lastShape = ShapeHeight; if (!isOpen) DropBackdrop(); Invalidate(true); }
            return more;
        };
        GotFocus += delegate { if (FocusInside != null) FocusInside(this); };
    }

    public float UiScale { get { return S; } }
    public Size Preferred { get { return Size; } }
    public bool IsOpen { get { return isOpen; } }
    public string Title { get { return title; } }
    int Px(float v) { return (int)Math.Round(v * S); }

    /// Grey text under the card (macOS group footer): what the group's settings mean. Shown while open.
    public string Footer
    {
        get { return footer; }
        set { if (footer == value) return; footer = value; Relayout(); }
    }

    /// The footer's text box (card px; empty without a footer). Tests.
    internal Rectangle FooterRect { get { return footRect; } }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) S *= f;
    }

    // ------------------------------------------------------------------ rows
    public MacRow AddRow(string label, string hint, Control ctl) { return Insert(-1, new MacRow { Label = label, Hint = hint, Ctl = ctl }); }

    public MacRow Insert(int at, MacRow r)
    {
        foreach (var c in new[] { r.Lead, r.Ctl, r.Trail })
        {
            if (c == null) continue;
            MacUi.Adopt(c, S);
            c.BackColor = Theme.Mac.Group;
            c.Visible = childrenShown;
            Controls.Add(c);
            Control cc = c;
            cc.Enter += delegate { if (FocusInside != null) FocusInside(cc); };
        }
        if (at < 0 || at > Rows.Count) Rows.Add(r); else Rows.Insert(at, r);
        Relayout();
        return r;
    }

    public void Remove(MacRow r)
    {
        Rows.Remove(r);
        foreach (var c in new[] { r.Lead, r.Ctl, r.Trail })
            if (c != null) { Controls.Remove(c); c.Dispose(); }
        Relayout();
    }

    /// Re-measure at the current width (rows added / removed, text changed).
    public void Relayout() { Arrange(Width); }

    /// Lays out the rows for a card w px wide and sets the card's height.
    public void Arrange(int w)
    {
        if (w <= 0) return;
        var body = MacUi.Body(S);
        var small = MacUi.Font(HintPx, 400, S);
        int pad = Px(PadX), y = Px(HeadH);
        int trailW = 0;
        foreach (var r in Rows) if (r.Trail != null) trailW = Math.Max(trailW, MacUi.PreferredOf(r.Trail).Width);
        int ring = Px(MacUi.Ring);

        if (!string.IsNullOrEmpty(description))
        {
            int tw = w - 2 * pad;
            int th = MacUi.WrapHeight(description, small, tw);
            descRect = new Rectangle(pad, y + Px(12), tw, th);
            y += th + Px(24);
        }
        int tab = 0;
        foreach (var r in Rows)
        {
            // the right edge every right-hand control's shape lines up on (the same in every card);
            // a row with a trailing button (remove) moves its control left to make room for it
            int right = w - pad + ring;
            int ctlRight = r.Trail != null && r.Ctl != null ? right - trailW - Px(2) : right;
            Size cs = r.Ctl != null ? MacUi.PreferredOf(r.Ctl) : Size.Empty;
            int ctlX = r.Ctl != null ? ctlRight - cs.Width : right;
            // too narrow for label and control side by side (a small window at a big scale): the
            // control goes under its label, left-aligned with it, instead of covering it
            bool stack = r.Ctl != null && r.Label != null && ctlX < pad + Px(140);
            if (stack)
            {
                cs.Width = Math.Min(cs.Width, ctlRight - (pad - ring));
                ctlX = pad - ring;
            }
            int textR = stack ? w - pad : ctlX + ring - Px(16);
            Size ls = Size.Empty;
            if (r.Lead != null)
            {
                // a leading control (app exe name) never runs under the control beside it
                ls = MacUi.PreferredOf(r.Lead);
                int room = (r.Ctl != null ? ctlX + ring - Px(12) : (r.Trail != null ? right - trailW - Px(2) : right)) - (pad - ring);
                ls.Width = Math.Max(Math.Min(ls.Width, room), Math.Min(ls.Width, Px(96)));
            }
            int lw = Math.Max(Px(60), textR - pad);
            int lh = r.Label != null ? MacUi.WrapHeight(r.Label, body, lw) : 0;
            int hh = r.Hint != null ? MacUi.WrapHeight(r.Hint, small, lw) : 0;
            int content = lh + (hh > 0 ? Px(2) + hh : 0);
            int minH = Px(r.Hint != null ? 56 : 44);
            int h = Math.Max(minH, content + Px(24));
            if (stack) h = Px(12) + content + Px(6) + cs.Height + Px(12) - 2 * ring;
            else if (r.Ctl != null) h = Math.Max(h, cs.Height + Px(8));
            if (r.Lead != null) h = Math.Max(h, ls.Height + Px(8));
            r.Y = y;
            r.H = h;
            int ty = stack ? y + Px(12) : y + (h - content) / 2;
            r.LabelRect = new Rectangle(pad, ty, lw, lh);
            r.HintRect = new Rectangle(pad, ty + lh + Px(2), lw, hh);
            if (r.Lead != null) { r.Lead.SetBounds(pad - ring, y + (h - ls.Height) / 2, ls.Width, ls.Height); r.Lead.TabIndex = tab++; }
            if (r.Ctl != null)
            {
                int cy = stack ? ty + content + Px(6) - ring : y + (h - cs.Height) / 2;
                r.Ctl.SetBounds(ctlX, cy, cs.Width, cs.Height);
                r.Ctl.TabIndex = tab++;
            }
            if (r.Trail != null)
            {
                Size ts = MacUi.PreferredOf(r.Trail);
                r.Trail.SetBounds(right - trailW + (trailW - ts.Width) / 2, y + (h - ts.Height) / 2, ts.Width, ts.Height);
                r.Trail.TabIndex = tab++;
            }
            y += h;
        }
        y += Px(4);
        shapeBodyH = y - Px(HeadH);
        footRect = Rectangle.Empty;
        if (!string.IsNullOrEmpty(footer))
        {
            int tw = w - 2 * pad;
            footRect = new Rectangle(pad, y + Px(7), tw, MacUi.WrapHeight(footer, small, tw));
            y = footRect.Bottom + Px(2);
        }
        bodyH = y - Px(HeadH);
        ApplyHeight();
        Invalidate();
    }

    /// Height of the card's shape (the rest, below it, is the footer on the window's colour).
    int ShapeHeight
    {
        get
        {
            float t = Math.Max(0, Math.Min(Swing, open.Value));
            return Math.Min(Height, Px(HeadH) + (int)Math.Round(shapeBodyH * t));
        }
    }

    // ------------------------------------------------------------------ open / close
    public void SetOpen(bool value, bool animate)
    {
        isOpen = value;
        open.Target = value ? 1 : 0;
        if (value) ShowChildren(true);
        if (animate && IsHandleCreated && Visible && Theme.AnimationsOnCached) MacAnim.Run(step);
        else { open.Snap(open.Target); ShowChildren(value); }
        ApplyHeight();
        lastShape = ShapeHeight;
        Invalidate(true);
    }

    void ShowChildren(bool show)
    {
        if (childrenShown == show) return;
        childrenShown = show;
        foreach (Control c in Controls) c.Visible = show;
    }

    void ApplyHeight()
    {
        float t = Math.Max(0, Math.Min(Swing, open.Value));
        int h = Px(HeadH) + (int)Math.Round(bodyH * t);
        if (h != Height)
        {
            Height = h;
            // The gradient's stops depend on the WHOLE shape height, not only its moving bottom.
            // Retaining the upper/left antialiased edge leaves slices of the previous gradient.
            lastShape = ShapeHeight;
            backShape = -1; // invalidate the picture, retain its allocation while animating
            Invalidate(true);
            FrameClock.Paint(this);
            if (HeightChanged != null) HeightChanged(this, EventArgs.Empty);
        }
    }
    int lastShape;

    // ------------------------------------------------------------------ input
    Rectangle Head { get { return new Rectangle(0, 0, Width, Px(HeadH)); } }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool h = Head.Contains(e.Location);
        if (h != hotHead) { hotHead = h; Invalidate(Head); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hotHead = downHead = false; Invalidate(Head); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Head.Contains(e.Location)) { downHead = true; Invalidate(Head); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        bool was = downHead;
        downHead = false;
        if (was && e.Button == MouseButtons.Left && Head.Contains(e.Location) && HeaderClick != null) HeaderClick(this, EventArgs.Empty);
        Invalidate(Head);
    }

    protected override bool IsInputKey(Keys k)
    {
        Keys code = k & Keys.KeyCode;
        if (code == Keys.Enter || code == Keys.Space || code == Keys.Left || code == Keys.Right) return true;
        return base.IsInputKey(k);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (HeaderClick == null) return;
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space || (e.KeyCode == Keys.Right && !isOpen) || (e.KeyCode == Keys.Left && isOpen))
        {
            HeaderClick(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(Head); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(Head); }
    protected override void OnChangeUICues(UICuesEventArgs e) { base.OnChangeUICues(e); Invalidate(Head); }

    // ------------------------------------------------------------------ paint
    protected override void OnPaintBackground(PaintEventArgs e) { }

    /// Self-test: one paint with this clip (as a repaint of a band while the page scrolls).
    internal void PaintForTest(Graphics g, Rectangle clip) { using (var e = new PaintEventArgs(g, clip)) OnPaint(e); }

    /// The card's pane of glass (no text), in its own coordinates.
    void PaintPane(Graphics g)
    {
        MacGlassCard.Paint(g, new RectangleF(0, 0, Width, ShapeHeight), Radius * S, S, downHead ? 1.3f : hotHead ? 1f : 0f, new RectangleF(0, 0, Width, Px(HeadH)));
    }

    // ---- the card's backdrop as a picture. Every control in the card paints "what is behind me"
    // first: the page's colour, then this pane. Filling the pane's path once per control was most of
    // a page's first paint (12-05: 48 ms a page switch, 9 frames at 180 Hz); now the backdrop is
    // drawn once into a picture and each control copies its own part of it. The page's colour
    // scrolls with the card, so the picture only changes when the card does.
    internal static bool CacheBackdrop = true;
    /// Diagnostics: pictures drawn since the start (self-test, --uirender timing).
    internal static int BackdropBuilds;
    Bitmap back;
    int backW, backH, backShape, backHot = -1, backVersion = -1;
    Point backAt;
    bool backSolid, backAlpha;
    float backS;

    /// Where this card sits in the surface that paints the page's colour.
    Point InSurface()
    {
        int x = 0, y = 0;
        for (Control p = this; p != null && p.Parent != null; p = p.Parent)
        {
            x += p.Left; y += p.Top;
            if (p.Parent is IMacBackdrop) break;
        }
        return new Point(x, y);
    }

    void DropBackdrop()
    {
        if (back != null) { back.Dispose(); back = null; }
        backHot = -1;
    }

    /// The picture, up to date (null: draw directly).
    Bitmap Backdrop()
    {
        if (!CacheBackdrop || MacAlpha.ContentOnly || Width <= 0 || Height <= 0) return null;
        int hot = downHead ? 2 : hotHead ? 1 : 0, shape = ShapeHeight;
        // (real glass, or Settings' flat material: the same colour everywhere, so the picture does not
        // depend on where the card is; keyed on its place, every card below one that opens or closes
        // was drawn anew on each frame of the motion)
        bool alpha = MacAlpha.Now || MacAlpha.For(this);
        Point at = alpha || FindForm() is SettingsWindow ? Point.Empty : InSurface();
        bool solid = !MacAmbient.On;
        if (back != null && backW == Width && backH == Height && backShape == shape && backHot == hot && backAt == at && backSolid == solid && backAlpha == alpha && backS == S && backVersion == Glass.Version) return back;
        bool force = alpha && !MacAlpha.Now;
        if (force) MacAlpha.Force(true);
        try
        {
            // (kept across the frames of an opening: only a taller card gets a new bitmap)
            if (back == null || back.Width != Width || back.Height < Height)
            {
                DropBackdrop();
                int full = Px(HeadH) + (int)Math.Ceiling(bodyH * Swing) + 2;
                back = new Bitmap(Width, isOpen ? Math.Max(Height, full) : Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            }
            using (var bg = Graphics.FromImage(back))
            {
                bg.SetClip(new Rectangle(0, 0, Width, Height));
                var st = bg.Save();
                if (!MacUi.PaintUnder(this, bg, 0, 0)) bg.Clear(BackColor);
                bg.Restore(st);
                Theme.Smooth(bg);
                PaintPane(bg);
            }
            backW = Width; backH = Height; backShape = shape; backHot = hot; backAt = at; backSolid = solid; backAlpha = alpha; backS = S; backVersion = Glass.Version;
            BackdropBuilds++;
            return back;
        }
        catch (Exception) { DropBackdrop(); return null; }
        finally { if (force) MacAlpha.Force(false); }
    }

    /// Copies the part of the picture that g can show; (ox, oy) = where the card's corner is in g.
    static void Blit(Graphics g, Bitmap b, int ox, int oy, int w, int h)
    {
        var clip = Rectangle.Intersect(Rectangle.Ceiling(g.VisibleClipBounds), new Rectangle(ox, oy, w, h));
        if (clip.Width <= 0 || clip.Height <= 0) return;
        var st = g.Save();
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.None;
        g.DrawImage(b, clip, clip.X - ox, clip.Y - oy, clip.Width, clip.Height, GraphicsUnit.Pixel);
        g.Restore(st);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) DropBackdrop();                 // a page that is not shown keeps no pictures
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) DropBackdrop();
        base.Dispose(disposing);
    }

    /// Under a control in this card: the page's backdrop, then this pane.
    public void PaintBackdrop(Graphics g, Point at)
    {
        var b = Backdrop();
        if (b != null) { Blit(g, b, -at.X, -at.Y, Width, Height); return; }
        MacUi.PaintUnder(this, g, at.X, at.Y);
        g.TranslateTransform(-at.X, -at.Y);
        Theme.Smooth(g);
        PaintPane(g);
    }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        var pic = Backdrop();
        if (pic != null) Blit(g, pic, 0, 0, Width, Height);
        else MacUi.PaintBehind(this, g);
        Theme.Smooth(g);
        float rad = Radius * S;
        int headH = Px(HeadH), pad = Px(PadX), shapeH = ShapeHeight;
        Color headCol = downHead ? Theme.Mix(Theme.Mac.GroupHot, Color.White, 0.03f) : hotHead ? Theme.Mac.GroupHot : Theme.Mac.Group;
        if (pic == null) PaintPane(g);
        if (Focused && MacUi.Cues(this))
        {
            float w = 3 * S;
            var fr = new RectangleF(w / 2 + S, w / 2 + S, Width - w - 2 * S, Math.Min(headH, Height) - w - 2 * S);
            using (var p = Glass.Squircle(fr, rad - w / 2 - S))
            using (var pen = new Pen(Theme.Mac.FocusRing, w))
                g.DrawPath(pen, p);
        }

        // header: title · summary · chevron (right = closed, down = open). The summary ("4 settings")
        // is for a closed card only: it fades out as the card opens.
        var tf = MacUi.Font(13, 600, S);
        var bf = MacUi.Body(S);
        // 12-06 (#12): while the page scrolls a card is asked for a band a few px high at the page's
        // edges, every frame. Only what the band touches is drawn (all the row text was ~1 ms a band).
        Rectangle dirtyR = e.ClipRectangle;
        if (dirtyR.Top < headH)
        {
            int chevX = Width - pad - Px(4);
            float t = Theme.Clamp01(open.Value);
            string sum = Summary != null && t < 0.98f ? Summary() : null;
            int sumW = string.IsNullOrEmpty(sum) ? 0 : MacUi.Measure(sum, bf).Width;
            int sumR = chevX - Px(14);
            int titleR = sumW > 0 && t < 0.5f ? sumR - sumW - Px(12) : sumR;
            MacUi.Text(g, title, tf, new Rectangle(pad, 0, Math.Max(10, titleR - pad), headH), Theme.Mac.Label,
                       TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (sumW > 0)
            {
                // TextRenderer can't draw see-through text: fade by mixing into the header's own colour
                MacUi.Text(g, sum, bf, new Rectangle(sumR - sumW, 0, sumW, headH), Theme.Mix(headCol, Theme.Mac.Label2Glass, 1 - t),
                           TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine);
            }
            MacUi.Chevron(g, new PointF(chevX, headH / 2f), 4.2f * S, 90 * t, Theme.Mac.Label2, 1.7f * S);
        }

        if (Height <= headH || dirtyR.Bottom <= headH) return;
        // body: hairlines inset from the left, painted labels and hints
        var small = MacUi.Font(HintPx, 400, S);
        var stBody = g.Save();
        var bodyClip = new Rectangle(0, 0, Width, shapeH);       // text is clipped on the DC (MacUi.Text), never through GDI+
        g.SetClip(bodyClip, CombineMode.Intersect);
        using (var sep = new SolidBrush(MacGlassCard.Separator))
        {
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.FillRectangle(sep, pad, headH, Width - 2 * pad, 1);
            if (!string.IsNullOrEmpty(description) && dirtyR.Top <= descRect.Bottom)
            {
                MacUi.Text(g, description, small, descRect, Theme.Mac.Label2Glass, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl, bodyClip);
            }
            bool lineOverFirst = !string.IsNullOrEmpty(description);   // (drawn with row 0: a band may hold it and not the text)
            for (int i = 0; i < Rows.Count; i++)
            {
                var r = Rows[i];
                if (r.Y >= shapeH || r.Y >= dirtyR.Bottom) break;
                int rowEnd = i + 1 < Rows.Count ? Rows[i + 1].Y : shapeH;
                if (rowEnd < dirtyR.Top) continue;              // wholly above the band
                if (i > 0 || lineOverFirst) g.FillRectangle(sep, pad, r.Y, Width - 2 * pad, 1);
                if (r.Label != null)
                    MacUi.Text(g, r.Label, bf, r.LabelRect, Theme.Mac.Label, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl, bodyClip);
                if (r.Hint != null)
                    MacUi.Text(g, r.Hint, small, r.HintRect, Theme.Mac.Label2Glass, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl, bodyClip);
            }
        }
        g.Restore(stBody);
        // the footer, on the window's colour under the card (it slides in with the opening)
        if (!footRect.IsEmpty && Height > shapeH)
        {
            var fr = new Rectangle(footRect.X, footRect.Y - (Px(HeadH) + shapeBodyH - shapeH), footRect.Width, footRect.Height);
            var st2 = g.Save();
            g.SetClip(new Rectangle(0, shapeH, Width, Height - shapeH), CombineMode.Intersect);
            MacUi.Text(g, footer, small, fr, Theme.Mac.Label2Glass, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl, new Rectangle(0, shapeH, Width, Height - shapeH));
            g.Restore(st2);
        }
    }
}

/// The page's hero header (System Settings style): a card with the page's icon tile, its name and
/// what it is for, centred.
sealed class MacTitle : Control, IMacScaled, IMacPaint
{
    float S = 1;
    readonly string title, sub, glyph;
    readonly Color tile;

    public MacTitle(string title, string sub, string glyph, Color tile)
    {
        this.title = title;
        this.sub = sub;
        this.glyph = glyph;
        this.tile = tile;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Mac.Window;
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = title;
        if (sub != null) AccessibleDescription = sub.Replace(Lg.PadViewS, "View").Replace(Lg.PadStartS, "Start");
    }

    public float UiScale { get { return S; } }
    public Size Preferred { get { return Size; } }
    int Px(float v) { return (int)Math.Round(v * S); }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) S *= f;
    }

    const float Pad = 20, TileSz = 48, TextW = 480;
    Font TitleFont { get { return MacUi.Font(20, 600, S); } }
    Font SubFont { get { return MacUi.Font(12, 400, S); } }

    int TextWidth(int w) { return Math.Max(Px(120), Math.Min(Px(TextW), w - 2 * Px(Pad))); }

    int subFor = -1, subW;
    float subS;
    /// The subtitle's width for a card w px wide: as wide as allowed, then narrowed as far as it goes
    /// without adding a line, so wrapped lines come out even (no lone last word).
    internal int SubWidth(int w)
    {
        int max = TextWidth(w);
        if (sub == null) return max;
        if (max == subFor && subS == S) return subW;
        var f = SubFont;
        int h = MacUi.WrapHeight(sub, f, max), w1 = max;
        if (Lg.HasPadGlyph(sub)) h = MacUi.WrapHeight("Ag", f, max);          // a line with pad symbols: one line, drawn as a run
        else if (h > MacUi.WrapHeight("Ag", f, max))
        {
            int lo = max / 3, hi = max;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (MacUi.WrapHeight(sub, f, mid) <= h) hi = mid; else lo = mid + 1;
            }
            w1 = Math.Min(max, lo + Px(2));
        }
        subFor = max;
        subS = S;
        subW = w1;
        return w1;
    }

    public int HeightFor(int w)
    {
        int h = Px(Pad) + Px(TileSz) + Px(10) + TitleFont.Height;
        if (sub != null) h += Px(3) + (Lg.HasPadGlyph(sub) ? SubFont.Height : MacUi.WrapHeight(sub, SubFont, SubWidth(w)));
        return h + Px(Pad);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        MacUi.PaintBehind(this, g);
        Theme.Smooth(g);
        MacGlassCard.Paint(g, new RectangleF(0, 0, Width, Height), MacCard.Radius * S, S, 0, RectangleF.Empty);
        float ts = TileSz * S;
        var tr = new RectangleF((Width - ts) / 2f, Pad * S, ts, ts);
        MacUi.Tile(g, tr, tile, glyph, S, true);
        int y = (int)Math.Round(tr.Bottom + 10 * S), tw = TextWidth(Width), tx = (Width - tw) / 2;
        int th = TitleFont.Height;
        MacUi.Text(g, title, TitleFont, new Rectangle(tx, y, tw, th), Theme.Mac.Label, TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine);
        if (sub != null)
        {
            int sw = SubWidth(Width), sx = (Width - sw) / 2;
            if (Lg.HasPadGlyph(sub)) MacUi.TextRun(g, sub, SubFont, new Rectangle(sx, y + th + Px(3), sw, SubFont.Height), Theme.Mac.Label2Glass, S, true);
            else MacUi.Text(g, sub, SubFont, new Rectangle(sx, y + th + Px(3), sw, Height - (y + th + Px(3))), Theme.Mac.Label2Glass,
                       TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.HorizontalCenter);
        }
    }
}

/// A Panel that paints without flicker and lets the window's frame points through.
sealed class MacSurface : Panel, IMacBackdrop, IMacPaint
{
    /// The page's content: the coloured backdrop the glass cards float over (it scrolls with them).
    public bool Ambient;

    public MacSurface()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Theme.Mac.Window;
    }

    public void PaintBackdrop(Graphics g, Point at)
    {
        var area = Rectangle.Ceiling(g.VisibleClipBounds);
        if (Ambient || MacAlpha.Now || FindForm() is SettingsWindow) MacAmbient.Paint(g, area, -at.X, -at.Y, this);
        else using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, area);
    }

    // (the surface is painted in OnPaint, so that a glass window can run it against its alpha DIB)
    protected override void OnPaintBackground(PaintEventArgs e) { }
    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        if (Ambient || MacAlpha.Now || FindForm() is SettingsWindow) MacAmbient.Paint(e.Graphics, e.ClipRectangle, 0, 0, this);
        else using (var b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, e.ClipRectangle);
    }

    protected override void WndProc(ref Message m) { if (!MacChrome.Pass(this, ref m)) base.WndProc(ref m); }
}

/// One settings page: hero header + cards in a centred column, scrolled smoothly by the wheel, with
/// a thin overlay scroller at the right. Focus moving to a hidden control scrolls it into view.
sealed class MacPage : Control, IMacScaled, IMacPaint, IMacBackdrop
{
    // ThumbW: the scroller's strip at the right edge, over the content (the column's margin keeps the
    // cards clear of it); the scroller itself sits just inside the window's resize zone, not under it
    public const float MaxColumn = 640, MinMargin = 24, ThumbW = 20, TopPad = 4, Gap = 18;
    float S = 1;
    public readonly MacSurface Content = new MacSurface();
    readonly MacThumb thumb;
    MacTitle titleCtl;
    string title = "";
    readonly List<MacCard> cards = new List<MacCard>();
    // round 8 (H9 12-07): a slightly longer, smoother glide (was 260 / 32, ~0.25 s); still no overshoot
    public const float ScrollStiffness = 170, ScrollDamping = 26;
    readonly Spring scroll = new Spring(0) { Stiffness = ScrollStiffness, Damping = ScrollDamping };
    readonly Spring enter = new Spring(0) { Stiffness = 300, Damping = 30 };     // px the content sits low while the page comes in
    readonly Func<float, bool> step;
    int contentH;
    internal readonly MacEdgeFade Edges;

    /// The scroll position changed (the toolbar / bottom bar show their edge when content is under them).
    public event EventHandler Scrolled;

    public MacPage()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Mac.Window;
        thumb = new MacThumb(this);
        Content.Ambient = true;
        Controls.Add(Content);
        Controls.Add(thumb);
        Edges = new MacEdgeFade(this, Content, thumb);
        thumb.BringToFront();            // over content and fade strips
        step = delegate(float dt)
        {
            if (IsDisposed) return false;
            bool more = scroll.Step(dt), coming = Lg.Run(enter, dt);
            ApplyScroll();
            return more || coming;
        };
    }

    /// The page was just switched to: its content rises into place.
    public void ComeIn()
    {
        if (!MacUi.Moving(this)) { enter.Snap(0); ApplyScroll(); return; }
        enter.Snap(Px(EnterRise));
        enter.Target = 0;
        ApplyScroll();
        MacAnim.Run(step);
    }

    public const float EnterRise = 14;
    /// px the content sits below its place right now (tests).
    internal float EnterOffset { get { return enter.Value; } }

    public float UiScale { get { return S; } }
    public Size Preferred { get { return Size; } }
    public string Title { get { return title; } }
    public IList<MacCard> Cards { get { return cards; } }
    int Px(float v) { return (int)Math.Round(v * S); }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; scroll.Snap(scroll.Value * f); }
    }

    protected override void WndProc(ref Message m) { if (!MacChrome.Pass(this, ref m)) base.WndProc(ref m); }

    /// The card column for a content area w px wide (the toolbar and bottom bar line up on it too).
    public static void Column(int w, float s, out int x, out int cw)
    {
        int margin = (int)Math.Round(MinMargin * s);
        cw = Math.Max(1, Math.Min((int)Math.Round(MaxColumn * s), w - 2 * margin));
        x = Math.Max(margin, (w - cw) / 2);
    }

    /// The card column across the page's whole width (the scroller strip lies in its right margin).
    public void ColumnIn(int areaWidth, out int x, out int cw) { Column(areaWidth, S, out x, out cw); }

    public void SetTitle(string title, string sub, string glyph, Color tile)
    {
        this.title = title;
        titleCtl = new MacTitle(title, sub, glyph, tile);
        MacUi.Adopt(titleCtl, S);
        Content.Controls.Add(titleCtl);
    }

    public void AddCard(MacCard c)
    {
        MacUi.Adopt(c, S);
        Content.Controls.Add(c);
        cards.Add(c);
        c.HeightChanged += delegate { Stack(); };
        c.FocusInside += delegate(Control ctl) { if (Control.MouseButtons == MouseButtons.None) ScrollIntoView(ctl, false); };   // keyboard only
    }

    /// Full layout: widths, card rows, then the stack.
    public void Arrange()
    {
        if (Width <= 0 || Height <= 0) return;
        int x, cw;
        ColumnIn(Width, out x, out cw);
        if (titleCtl != null) titleCtl.SetBounds(x, Px(TopPad), cw, titleCtl.HeightFor(cw));
        foreach (var c in cards)
        {
            c.Left = x;
            c.Width = cw;
            c.Arrange(cw);
        }
        Stack();
    }

    /// Vertical positions only (cheap; runs every frame while a card opens).
    void Stack()
    {
        int x, cw;
        ColumnIn(Width, out x, out cw);
        int y = titleCtl != null ? titleCtl.Bottom + Px(Gap) : Px(TopPad);
        foreach (var c in cards)
        {
            if (c.Top != y || c.Left != x)
            {
                Rectangle old = c.Bounds;
                c.Location = new Point(x, y);
                Content.Invalidate(Rectangle.Union(old, c.Bounds), true);
            }
            y += c.Height + Px(Gap);
        }
        contentH = y - Px(Gap) + Px(24);
        int tw = Math.Min(Width, Px(ThumbW));
        Content.Size = new Size(Math.Max(1, Width), Math.Max(contentH, Height));
        thumb.SetBounds(Width - tw, 0, tw, Height);
        if (Edges != null) Edges.Layout();
        float max = MaxScroll;
        if (scroll.Target > max) scroll.Target = max;
        if (scroll.Value > max) scroll.Snap(Math.Min(scroll.Value, max));
        ApplyScroll();
    }

    public float MaxScroll { get { return Math.Max(0, contentH - Height); } }
    public float Offset { get { return scroll.Value; } }
    public int ContentHeight { get { return contentH; } }

    int lastY = int.MinValue;
    void ApplyScroll()
    {
        int lift = Math.Max(0, (int)Math.Round(enter.Value));
        int y = -(int)Math.Round(scroll.Value) + lift;
        // the strip above the content while it comes in is this control's own (the backdrop, carried on)
        if (Content.Top != y) { int gap = Math.Max(Content.Top, y); if (gap > 0) Invalidate(new Rectangle(0, 0, Width, gap)); Content.Top = y; FrameClock.Paint(this); }
        thumb.Moved();
        int sy = y - lift;                                   // the scroll position alone: a page coming in is not a scroll
        if (sy != lastY)
        {
            if (lastY != int.MinValue) thumb.Poke();
            lastY = sy;
        }
        if (Edges != null) Edges.Sync();
        if (Scrolled != null) Scrolled(this, EventArgs.Empty);
    }

    public void ScrollTo(float target, bool instant)
    {
        target = Math.Max(0, Math.Min(MaxScroll, target));
        scroll.Target = target;
        if (instant || !IsHandleCreated || !Theme.AnimationsOnCached) { scroll.Snap(target); ApplyScroll(); }
        else MacAnim.Run(step);
    }

    /// Scrolls so c (anywhere inside a card) is fully visible.
    public void ScrollIntoView(Control c, bool instant)
    {
        int top = 0;
        Control p = c;
        while (p != null && p != Content) { top += p.Top; p = p.Parent; }
        if (p == null) return;
        int h = c is MacCard ? Px(MacCard.HeadH) : c.Height;
        float view = Height, margin = Math.Min(Px(MacEdge.Band + 8), Math.Max(0, (Height - h) / 2)), cur = scroll.Target;
        if (top - margin < cur) ScrollTo(top - margin, instant);
        else if (top + h + margin > cur + view) ScrollTo(top + h + margin - view, instant);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Arrange();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        var h = e as HandledMouseEventArgs;
        if (MaxScroll > 0)
        {
            float lines = SystemInformation.MouseWheelScrollLines;
            if (lines <= 0) lines = 3;
            ScrollTo(scroll.Target - e.Delta / 120f * lines * 20 * S, false);
        }
        if (h != null) h.Handled = true;
        else base.OnMouseWheel(e);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        MacAmbient.Paint(e.Graphics, e.ClipRectangle, Content.Left, Content.Top, this);
    }

    public void PaintBackdrop(Graphics g, Point at)
    {
        MacAmbient.Paint(g, Rectangle.Ceiling(g.VisibleClipBounds), Content.Left - at.X, Content.Top - at.Y, this);
    }
}

/// The Tahoe overlay scroller: a thin capsule that shows while scrolling and fades away after a
/// moment; under the pointer it stays, widens and gets a faint track. Drag it, or click the track.
sealed class MacThumb : Control, IMacPaint
{
    readonly MacPage page;
    bool hot, drag;
    int grabY;
    float grabOffset;
    readonly Spring vis = new Spring(0) { Stiffness = 220, Damping = 30 };
    readonly Func<float, bool> step;
    Timer idle;

    public MacThumb(MacPage page)
    {
        this.page = page;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Mac.Window;
        step = delegate(float dt)
        {
            if (IsDisposed) return false;
            bool more = vis.Step(dt);
            Invalidate();
            return more;
        };
    }

    // where the capsule was last painted (thumb px); empty: the whole strip is due
    Rectangle drawn;

    /// The page scrolled or was laid out. 12-06 (#12): on Settings' flat material the strip's backdrop
    /// is the same wherever the content is, so only the capsule's old and new places are painted again
    /// (the whole strip, every frame, was ~0.6 ms of each scroll frame); elsewhere all of it.
    internal void Moved()
    {
        if (!IsHandleCreated) return;
        var r = Thumb;
        bool flat = MacUi.Solid || FindForm() is SettingsWindow;
        if (!flat || drawn.IsEmpty || r.IsEmpty) { Invalidate(); return; }
        var now = Capsule(r);
        if (now != drawn) Invalidate(Rectangle.Union(drawn, now));
        // the ends lie over the edge strips, whose pictures change as they grow in
        int band = MacEdge.BandPx(page.UiScale, page.Height);
        if (band > 0) { Invalidate(new Rectangle(0, 0, Width, band)); Invalidate(new Rectangle(0, Height - band, Width, band)); }
    }

    Rectangle Capsule(RectangleF r)
    {
        float s = page.UiScale;
        return Rectangle.Inflate(Rectangle.Round(new RectangleF(r.X - 2 * s, r.Y, r.Width + 4 * s, r.Height)), 2, 2);
    }

    /// Scrolled: show for a moment.
    public void Poke()
    {
        Show(1);
        if (idle == null)
        {
            idle = new Timer { Interval = 900 };
            idle.Tick += delegate { idle.Stop(); if (!hot && !drag) Show(0); };
        }
        idle.Stop();
        idle.Start();
    }

    void Show(float target)
    {
        if (Math.Abs(vis.Target - target) < 0.001f && Math.Abs(vis.Value - target) < 0.001f) return;
        vis.Target = target;
        if (IsHandleCreated && Theme.AnimationsOnCached) MacAnim.Run(step);
        else { vis.Snap(target); Invalidate(); }
    }

    /// Fully shown (renders and QA).
    internal void ShowNow() { vis.Snap(1); Invalidate(); }

    protected override void WndProc(ref Message m) { if (!MacChrome.Pass(this, ref m)) base.WndProc(ref m); }

    RectangleF Thumb
    {
        get
        {
            float total = page.ContentHeight, view = page.Height;
            if (total <= view || view <= 0) return RectangleF.Empty;
            float s = page.UiScale, inset = 4 * s;
            float track = Height - 2 * inset;
            float h = Math.Max(28 * s, track * view / total);
            float y = inset + (track - h) * (page.MaxScroll <= 0 ? 0 : page.Offset / page.MaxScroll);
            float w = (hot || drag ? 7 : 5) * s;
            return new RectangleF(Width - w - RightGap(s), y, w, h);
        }
    }

    /// Room between the scroller and the window's right edge (px at scale s): the resize zone and a
    /// little air, so the scroller is never under the resize edge and can always be grabbed.
    internal static float RightGap(float s) { return MacChrome.EdgePx(s) + 2 * s; }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        // the strip lies over the content's right margin: the same backdrop, where the content is now
        MacAmbient.Paint(g, e.ClipRectangle, page.Content.Left - Left, page.Content.Top - Top, this);
        page.Edges.PaintOver(g, this);
        var r = Thumb;
        float v = Theme.Clamp01(vis.Value);
        // what this paint leaves on screen: the capsule here (hot or dragged: the track, all of it)
        drawn = hot || drag || r.IsEmpty ? Rectangle.Empty : Capsule(r);
        if (r.IsEmpty || v < 0.01f) return;
        Theme.Smooth(g);
        float s = page.UiScale;
        if (hot || drag)
        {
            var track = new RectangleF(r.X - 1.5f * s, 2 * s, r.Width + 3 * s, Height - 4 * s);
            using (var p = Glass.Capsule(track))
            using (var b = new SolidBrush(Color.FromArgb((int)(16 * v), 255, 255, 255)))
                g.FillPath(b, p);
        }
        using (var p = Glass.Capsule(r))
        using (var b = new SolidBrush(Color.FromArgb((int)((hot || drag ? 150 : 105) * v), 255, 255, 255)))
            g.FillPath(b, p);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Show(1); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); if (!drag) Poke(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var r = Thumb;
        if (e.Button != MouseButtons.Left || r.IsEmpty) return;
        if (e.Y < r.Y || e.Y > r.Bottom)
        {
            // click in the track: a page up / down
            page.ScrollTo(page.Offset + (e.Y < r.Y ? -1 : 1) * page.Height * 0.9f, false);
            return;
        }
        drag = true;
        grabY = e.Y;
        grabOffset = page.Offset;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!drag) return;
        var r = Thumb;
        float inset = 4 * page.UiScale, track = Height - 2 * inset - r.Height;
        if (track <= 0) return;
        page.ScrollTo(grabOffset + (e.Y - grabY) * page.MaxScroll / track, true);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        drag = false;
        Capture = false;
        Invalidate();
    }

    /// Capture taken away mid-drag (Alt+Tab, a dialog, a menu): the drag is over.
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (drag && !Capture) { drag = false; Invalidate(); Poke(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && idle != null) { idle.Dispose(); idle = null; }
        base.Dispose(disposing);
    }
}

/// The status line: a Label (Text / ForeColor as usual) that draws its text with no GDI side
/// padding, so it starts exactly where it is put; one line, vertically centred, … when too long.
sealed class MacStatusLabel : Label, IMacPaint
{
    public MacStatusLabel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    float shown = 1;                                         // 0..1: a new message comes up into the bar
    Func<float, bool> step;
    public const float InSeconds = 0.20f;
    /// The bar's colour under the label (the message fades in from it); null = BackColor.
    public Func<Color> Under;

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        if (string.IsNullOrEmpty(Text) || !MacUi.Moving(this)) { shown = 1; Invalidate(); return; }
        shown = 0;
        if (step == null)
            step = delegate(float dt)
            {
                if (IsDisposed) return false;
                shown = Math.Min(1f, shown + dt / InSeconds);
                Invalidate();
                return shown < 1f;
            };
        MacAnim.Run(step);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        MacUi.PaintBehind(this, e.Graphics);
        const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        if (shown >= 1f) { MacUi.Text(e.Graphics, Text, Font, ClientRectangle, ForeColor, Flags); return; }
        float a = 1 - (1 - shown) * (1 - shown) * (1 - shown);
        Color under = Under != null ? Under() : BackColor;
        var r = ClientRectangle;
        r.Offset(0, (int)Math.Round((1 - a) * 0.22f * Height));
        MacUi.Text(e.Graphics, Text, Font, r, Theme.Mix(under, ForeColor, a), Flags, ClientRectangle);
    }
}

/// The bottom bar: the status line on the left, capsule buttons on the right — both lined up with
/// the page's card column. A hairline on top only while content continues under it.
sealed class MacBar : Control, IMacScaled, IMacBackdrop, IMacPaint
{
    public const float Hh = 56;
    float S = 1;
    float edge;
    public readonly Label Status = new MacStatusLabel();
    readonly List<Control> buttons = new List<Control>();   // left to right
    public Func<int, int[]> ColumnFor;                       // width -> { x, width } of the card column
    public Func<Point> ContentOrigin;                        // the page content's (0, 0) in the window (null: none)

    public MacBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Mac.Window;
        Status.AutoSize = false;
        Status.AutoEllipsis = true;
        Status.BackColor = Theme.Mac.Window;
        Status.ForeColor = Theme.Mac.Label2Glass;
        Status.TextAlign = ContentAlignment.MiddleLeft;
        Status.UseMnemonic = false;
        Status.TabStop = false;
        Status.Font = MacUi.Font(12, 400, S);
        ((MacStatusLabel)Status).Under = delegate
        {
            Point o = Origin();
            return MacGlassBar.ColourAt(o, Status.Left + Px(30), Status.Top + Status.Height / 2, edge, this);
        };
        Controls.Add(Status);
    }

    public float UiScale { get { return S; } }
    public Size Preferred { get { return Size; } }
    /// 0 = nothing under the bar .. 1 = content continues under it (a darker pane, a hairline).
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
    int Px(float v) { return (int)Math.Round(v * S); }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; Status.Font = MacUi.Font(12, 400, S); }
    }

    Point Origin()
    {
        if (ContentOrigin == null) return Point.Empty;
        Point o = ContentOrigin(), me = MacGlassBar.InWindow(this);
        return new Point(o.X - me.X, o.Y - me.Y);
    }

    public void PaintBackdrop(Graphics g, Point at)
    {
        g.TranslateTransform(-at.X, -at.Y);
        MacGlassBar.Paint(g, Rectangle.Ceiling(g.VisibleClipBounds), Origin(), edge, 0, Width, 0, this);
    }

    protected override void WndProc(ref Message m) { if (!MacChrome.Pass(this, ref m)) base.WndProc(ref m); }

    public void AddButton(Control b)
    {
        MacUi.Adopt(b, S);
        b.BackColor = Theme.Mac.Window;
        b.TabIndex = buttons.Count + 1;
        buttons.Add(b);
        Controls.Add(b);
        Arrange();
    }

    public void Arrange()
    {
        if (Width <= 0) return;
        int x = Px(MacPage.MinMargin), cw = Width - 2 * x;
        if (ColumnFor != null) { var c = ColumnFor(Width); x = c[0]; cw = c[1]; }
        int ring = Px(MacUi.Ring), right = x + cw + ring;
        int shapeY = 0, shapeH = Px(MacUi.H);
        for (int i = buttons.Count - 1; i >= 0; i--)
        {
            var b = buttons[i];
            Size s = MacUi.PreferredOf(b);
            b.SetBounds(right - s.Width, (Height - s.Height) / 2, s.Width, s.Height);
            shapeY = b.Top + ring;
            shapeH = s.Height - 2 * ring;
            right = b.Left + 2 * ring - Px(10);
        }
        if (buttons.Count == 0) shapeY = (Height - shapeH) / 2;
        // the status text starts where the cards' contents do, centred on the buttons' text line
        int sx = x + Px(MacCard.PadX);
        Status.SetBounds(sx, shapeY, Math.Max(Px(60), right - sx - Px(12)), shapeH);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        MacGlassBar.Paint(e.Graphics, e.ClipRectangle, Origin(), edge, 0, Width, 0, this);
    }
}
