// Octo - the Tahoe slider and the glass picker of General > Appearance.
// MacSlider: a thin capsule track, accent fill up to the knob, a white capsule knob that turns into a
// clear glass lens (magnifying the track under it) while it is held, captions under the ends.
// Mouse (click anywhere to jump, drag), keyboard (arrows +-1, Page Up / Down +-10, Home / End) and
// screen readers (Slider role with a value). The wheel is left to the page (it scrolls). Disabled
// (glass is solid: Windows transparency effects are off), it is grey and takes no input.
// MacGlassPicker: the slider with a live swatch beside it, a piece of Liquid Glass at the current
// level over a colourful sample backdrop (Glass.Liquid over GlassSource.FromImage). The sample is made
// once per size / scale, its blur once per blur step; a slider step only rebuilds the glass piece.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

sealed class MacSlider : Control, IMacScaled, IMacPaint
{
    public const float TrackH = 5, KnobW = 26, KnobH = 17, Caption = 15, Swell = 3;
    float S = 1;
    readonly float width;
    int value, min, max;
    readonly Spring pos, press;
    readonly Func<float, bool> step;
    bool hot, drag;
    float grab;
    string minCaption, maxCaption;

    /// The value moved (by the user or in code).
    public event EventHandler ValueChanged;

    public MacSlider(int value, int min, int max, float width, string minCaption, string maxCaption)
    {
        this.min = min;
        this.max = Math.Max(min + 1, max);
        this.width = width;
        this.minCaption = minCaption;
        this.maxCaption = maxCaption;
        this.value = Clamp(value);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Theme.Mac.Group;
        ForeColor = Theme.Mac.Label;
        AccessibleRole = AccessibleRole.Slider;
        pos = new Spring(this.value) { Stiffness = 520, Damping = 40 };
        press = new Spring(0) { Stiffness = 520, Damping = 36 };
        step = delegate(float dt)
        {
            if (IsDisposed) return false;
            bool a = pos.Step(dt), b = press.Step(dt);
            Invalidate();
            return a || b;
        };
        Size = Preferred;
    }

    public float UiScale { get { return S; } }
    public Size Preferred
    {
        get { return new Size(Px(width + 2 * MacUi.Ring), Px(MacUi.Ring + Swell + KnobH + Swell + Caption)); }
    }
    int Px(float v) { return (int)Math.Round(v * S); }

    public int Minimum { get { return min; } }
    public int Maximum { get { return max; } }

    public int Value
    {
        get { return value; }
        set { Set(value, false); }
    }

    int Clamp(int v) { return Math.Max(min, Math.Min(max, v)); }

    /// Sets the value; animate = the knob glides there (a click on the track, the keyboard).
    void Set(int v, bool animate)
    {
        v = Clamp(v);
        pos.Target = v;
        if (animate && IsHandleCreated && Visible && Theme.AnimationsOnCached && !drag) MacAnim.Run(step);
        else pos.Snap(v);
        Invalidate();
        if (v == value) return;
        value = v;
        AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
    }

    /// --render: draw the knob held (glass lens).
    internal void HoldForRender(bool held) { press.Snap(held ? 1 : 0); Invalidate(); }

    /// Quiet: the filled part of the track has no accent (the value is not this slider's own: Frost
    /// on Auto shows the Glass level). The slider still works; moving it is how you take over.
    public bool Quiet
    {
        get { return quiet; }
        set { if (quiet == value) return; quiet = value; Invalidate(); }
    }
    bool quiet;

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; Invalidate(); }
    }

    // ------------------------------------------------------------------ geometry
    /// The track capsule (control px).
    internal RectangleF Track
    {
        get
        {
            float ring = MacUi.Ring * S, cy = (MacUi.Ring + Swell + KnobH / 2f) * S, th = TrackH * S;
            return new RectangleF(ring, cy - th / 2f, Width - 2 * ring, th);
        }
    }

    /// Knob centre x for value v (the knob stays inside the track's ends, like macOS).
    internal static float KnobX(RectangleF track, float v, int min, int max, float s)
    {
        float half = KnobW * s / 2f, t = (v - min) / (float)(max - min);
        return track.X + half + (track.Width - 2 * half) * Math.Max(0, Math.Min(1, t));
    }

    /// The value under knob centre x.
    internal static int ValueAt(RectangleF track, float x, int min, int max, float s)
    {
        float half = KnobW * s / 2f, span = track.Width - 2 * half;
        if (span <= 0) return min;
        float t = (x - track.X - half) / span;
        return min + (int)Math.Round(Math.Max(0, Math.Min(1, t)) * (max - min));
    }

    RectangleF KnobRect(float p)
    {
        var tr = Track;
        float cx = KnobX(tr, pos.Value, min, max, S), cy = tr.Y + tr.Height / 2f;
        float kw = KnobW * S * (1 + 0.30f * p), kh = KnobH * S * (1 + 0.30f * p);
        return new RectangleF(cx - kw / 2f, cy - kh / 2f, kw, kh);
    }

    // ------------------------------------------------------------------ input
    void Hold(bool on)
    {
        press.Target = on ? 1 : 0;
        if (IsHandleCreated && Visible && Theme.AnimationsOnCached) MacAnim.Run(step);
        else { press.Snap(press.Target); Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        var k = KnobRect(0);
        var tr = Track;
        if (k.Contains(e.Location)) grab = e.X - (k.X + k.Width / 2f);
        else
        {
            grab = 0;
            Set(ValueAt(tr, e.X, min, max, S), true);           // jump to the click, then follow the drag
        }
        drag = true;
        Capture = true;
        Hold(true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!drag) return;
        Set(ValueAt(Track, e.X - grab, min, max, S), false);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!drag) return;
        drag = false;
        Capture = false;
        Hold(false);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (drag && !Capture) { drag = false; Hold(false); }
    }

    protected override bool IsInputKey(Keys k)
    {
        Keys c = k & Keys.KeyCode;
        if (c == Keys.Left || c == Keys.Right || c == Keys.Up || c == Keys.Down || c == Keys.Home || c == Keys.End ||
            c == Keys.PageUp || c == Keys.PageDown) return true;
        return base.IsInputKey(k);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int v = value;
        switch (e.KeyCode)
        {
            case Keys.Left: case Keys.Down: v -= 1; break;
            case Keys.Right: case Keys.Up: v += 1; break;
            case Keys.PageDown: v -= 10; break;
            case Keys.PageUp: v += 10; break;
            case Keys.Home: v = min; break;
            case Keys.End: v = max; break;
            default: return;
        }
        Set(v, true);
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnChangeUICues(UICuesEventArgs e) { base.OnChangeUICues(e); Invalidate(); }

    // ------------------------------------------------------------------ paint
    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled && drag) { drag = false; Capture = false; Hold(false); }
        Invalidate();
    }

    void PaintTrack(Graphics g, RectangleF tr, float knobX)
    {
        bool on = Enabled, lit = hot && on;
        Color rest = lit ? Theme.Mix(Theme.Mac.SwitchOff, Color.White, 0.06f) : on ? Theme.Mac.SwitchOff : Theme.Mix(Theme.Mac.SwitchOff, BackColor, 0.45f);
        Color fill = !on ? Theme.Mix(Theme.Mac.Label3, BackColor, 0.25f) : lit ? Theme.Mac.BlueHot : Theme.Mac.Blue;   // unavailable: no accent
        if (on && quiet) fill = Theme.Mix(Theme.Mac.Label2, BackColor, lit ? 0.18f : 0.30f);
        using (var p = Glass.Capsule(tr))
        {
            using (var b = new SolidBrush(rest)) g.FillPath(b, p);
            var st = g.Save();
            g.SetClip(p, CombineMode.Intersect);
            g.SetClip(new RectangleF(tr.X - 1, tr.Y - 2, knobX - tr.X + 1, tr.Height + 4), CombineMode.Intersect);
            using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            g.Restore(st);
        }
    }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        MacUi.PaintBehind(this, g);
        Theme.Smooth(g);
        var tr = Track;
        float p = Theme.Clamp01(press.Value);
        float cx = KnobX(tr, pos.Value, min, max, S), cy = tr.Y + tr.Height / 2f;
        PaintTrack(g, tr, cx);

        // captions under the ends
        var cf = MacUi.Font(12, 400, S);
        Color capC = Enabled ? Theme.Mac.Label2Glass : Theme.Mac.Label3;
        var capR = new Rectangle((int)tr.X, (int)Math.Round(cy + (KnobH / 2f + Swell) * S), (int)tr.Width, Px(Caption));
        if (!string.IsNullOrEmpty(minCaption))
            MacUi.Text(g, minCaption, cf, capR, capC, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (!string.IsNullOrEmpty(maxCaption))
            MacUi.Text(g, maxCaption, cf, capR, capC, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

        var k = KnobRect(p);
        if (!Enabled)
        {
            // unavailable: a quiet grey knob, no shadow, no lens
            using (var kp = Glass.Capsule(k))
            using (var b = new SolidBrush(Theme.Mix(Theme.Mac.Label2, BackColor, 0.22f)))
                g.FillPath(b, kp);
            return;
        }
        if (Focused && MacUi.Cues(this)) MacUi.FocusRing(g, k, k.Height / 2f, S);
        using (var sh = Glass.Capsule(new RectangleF(k.X - 0.5f * S, k.Y + 0.7f * S, k.Width + 1f * S, k.Height + 1.2f * S)))
        using (var sb = new SolidBrush(Color.FromArgb((int)(40 + 20 * p), 0, 0, 0)))
            g.FillPath(sb, sh);
        using (var kp = Glass.Capsule(k))
        {
            if (p > 0.01f)
            {
                // the lens: the track under the knob, magnified about the knob's centre
                var st = g.Save();
                g.SetClip(kp, CombineMode.Intersect);
                float m = 1 + 0.28f * p;
                g.TranslateTransform(cx, cy);
                g.ScaleTransform(m, m);
                g.TranslateTransform(-cx, -cy);
                if (!MacUi.PaintUnder(this, g, 0, 0))
                    using (var bb = new SolidBrush(BackColor)) g.FillRectangle(bb, k.X - 4 * S, k.Y - 4 * S, k.Width + 8 * S, k.Height + 8 * S);
                PaintTrack(g, tr, cx);
                g.Restore(st);
            }
            int solidA = (int)Math.Round(255 * (1 - p));
            if (solidA > 0) using (var b = new SolidBrush(Color.FromArgb(solidA, 255, 255, 255))) g.FillPath(b, kp);
            if (p > 0.01f)
            {
                using (var b = new SolidBrush(Color.FromArgb((int)(30 * p), 255, 255, 255))) g.FillPath(b, kp);
                MacUi.Rim(g, k, k.Height / 2f, S, 1.9f * p);
            }
        }
    }

    protected override AccessibleObject CreateAccessibilityInstance() { return new Acc(this); }

    sealed class Acc : ControlAccessibleObject
    {
        readonly MacSlider s;
        public Acc(MacSlider s) : base(s) { this.s = s; }
        public override AccessibleRole Role { get { return AccessibleRole.Slider; } }
        public override string Value
        {
            get { return s.Value.ToString(); }
            set { int v; if (int.TryParse(value, out v)) s.Set(v, false); }
        }
    }
}

/// The Appearance › Glass control: a live swatch of the glass, then the Clear .. Tinted slider.
sealed class MacGlassPicker : Control, IMacScaled, IMacPaint
{
    public const float SwW = 96, SwH = 56, SwRadius = 12, Gap = 16, SliderW = 200;
    float S = 1;
    public readonly MacSlider Slider;
    Bitmap sample;                                     // the sample backdrop: by size and scale only
    string sampleKey;
    // the sample blurred, one per blur step (clear glass is sharp, tinted frosty): a few small bitmaps
    // kept while size and scale stay, so a slider step only rebuilds the glass piece itself
    readonly Dictionary<int, Bitmap> unders = new Dictionary<int, Bitmap>();
    readonly Dictionary<int, float> lums = new Dictionary<int, float>();
    /// The swatch's glass: a slim bezel for a small piece (the default 14 px would be all bezel at
    /// 26 px tall), so its flat middle shows Clear vs Tinted plainly.
    internal static readonly LiquidOptions SwatchGlass = new LiquidOptions { Bezel = 6, Refract = 3 };
    internal int Builds;                               // backdrops made (tests: a slider step makes none)

    public MacGlassPicker(int level)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Mac.Group;
        AccessibleRole = AccessibleRole.Grouping;
        Slider = new MacSlider(level, 0, 100, SliderW, "Clear", "Tinted");
        Slider.TabIndex = 0;
        Controls.Add(Slider);
        Size = Preferred;
        Arrange();
        Glass.Changed += OnGlass;
    }

    public float UiScale { get { return S; } }
    int Px(float v) { return (int)Math.Round(v * S); }

    public Size Preferred
    {
        get
        {
            Size s = Slider.Preferred;
            int ring = Px(MacUi.Ring);
            return new Size(ring + Px(SwW) + Px(Gap) - ring + s.Width, Math.Max(Px(SwH) + 2 * ring, s.Height));
        }
    }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; Drop(); }
    }

    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); Arrange(); }
    protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); if (Slider != null) Slider.BackColor = BackColor; }

    void Arrange()
    {
        Size s = Slider.Preferred;
        Slider.SetBounds(Width - s.Width, (Height - s.Height) / 2, s.Width, s.Height);
    }

    /// The swatch (control px).
    internal Rectangle Swatch
    {
        get { int ring = Px(MacUi.Ring), w = Px(SwW), h = Px(SwH); return new Rectangle(ring, (Height - h) / 2, w, h); }
    }

    void OnGlass()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke((Action)OnGlass); } catch (InvalidOperationException) { } catch (Exception fx) { Fault.Note("slider glass change", fx); } return; }   // (closing: no handle left to post to)
        Invalidate();
    }

    void Drop()
    {
        foreach (var b in unders.Values) { LiquidEngine.Release(b); b.Dispose(); }
        unders.Clear();
        lums.Clear();
        if (sample != null) { sample.Dispose(); sample = null; }
        sampleKey = null;
    }

    /// The sample backdrop: a wallpaper-like gradient with a warm glow, sharp light bars (they bend
    /// at the glass's edge, stay crisp under clear glass and fade under tinted), a yellow dot that
    /// sits wholly under the glass (bright through Clear, dim through Tinted) and a green one beside it.
    internal static Bitmap Sample(int w, int h, float s)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var lg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(30, 102, 226), Color.FromArgb(150, 52, 196), 30f))
                g.FillRectangle(lg, 0, 0, w, h);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(w * 0.42f, h * 0.18f, w * 0.85f, h * 1.15f);
                using (var pb = new PathGradientBrush(path) { CenterColor = Color.FromArgb(235, 255, 146, 48), SurroundColors = new[] { Color.FromArgb(0, 255, 146, 48) } })
                    g.FillPath(pb, path);
            }
            using (var white = new SolidBrush(Color.FromArgb(235, 255, 255, 255)))
            {
                float bh = 3.2f * s, x0 = 10 * s;
                float[] ys = { 0.30f, 0.44f, 0.58f, 0.72f };
                float[] ws = { 0.66f, 0.48f, 0.74f, 0.40f };
                for (int i = 0; i < ys.Length; i++)
                    using (var p = Glass.Capsule(new RectangleF(x0, h * ys[i] - bh / 2, w * ws[i], bh))) g.FillPath(white, p);
            }
            var piece = PieceIn(new Size(w, h), s);
            float yd = 12 * s, gd = 8 * s;
            using (var y = new SolidBrush(Color.FromArgb(255, 214, 10)))
                g.FillEllipse(y, piece.Right - piece.Height / 2f - 4 * s - yd, piece.Y + (piece.Height - yd) / 2f, yd, yd);
            using (var gr = new SolidBrush(Color.FromArgb(48, 209, 88)))
                g.FillEllipse(gr, w * 0.74f, piece.Bottom + (h - piece.Bottom - gd) / 2f, gd, gd);
        }
        return b;
    }

    /// The glass piece over the sample (swatch px): a wide capsule across the middle.
    internal static RectangleF PieceIn(Size sw, float s)
    {
        float ph = 26 * s, inset = 9 * s;
        return new RectangleF(inset, (sw.Height - ph) / 2f, sw.Width - 2 * inset, ph);
    }

    /// Blur step of the current level (Glass.BlurScale in tenths): backdrops are kept per step.
    static int BlurStep { get { return Math.Max(1, (int)Math.Round(Glass.BlurScale * 10)); } }

    /// The sample (made once per size / scale) and the blurred backdrop under the swatch's glass for
    /// the current level (made once per blur step; null = solid glass, no backdrop).
    Bitmap Build(Rectangle sw, out float lum)
    {
        lum = 0.4f;
        string k = sw.Width + "x" + sw.Height + "|" + S.ToString("0.000");
        if (k != sampleKey || sample == null)
        {
            Drop();
            sampleKey = k;
            sample = Sample(sw.Width, sw.Height, S);
        }
        if (MacUi.Solid) return null;
        int step = BlurStep;
        Bitmap u;
        if (unders.TryGetValue(step, out u)) { lum = lums[step]; return u; }
        var area = new Rectangle(0, 0, sw.Width, sw.Height);
        // the blur this step stands for, whatever the exact level (GlassSource multiplies by BlurScale)
        float blur = 9f * S * (step / 10f) / Math.Max(0.05f, Glass.BlurScale);
        var src = GlassSource.FromImage(sample, area, blur);
        if (src == null) return null;
        u = src.Under(area);
        lum = src.Lum(PieceIn(sw.Size, S));
        src.Dispose();
        unders[step] = u;
        lums[step] = lum;
        Builds++;
        return u;
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        MacUi.PaintBehind(this, g);
        Theme.Smooth(g);
        var sw = Swatch;
        if (sw.Width < 4 || sw.Height < 4) return;
        Bitmap under;
        float lum;
        try { under = Build(sw, out lum); }
        catch (Exception ex) { Log.Write("settings", "glass swatch: " + ex.Message); return; }
        float rad = SwRadius * S;
        using (var clip = Glass.Squircle(sw, rad))
        {
            var st = g.Save();
            g.SetClip(clip, CombineMode.Intersect);
            g.TranslateTransform(sw.X, sw.Y);
            g.DrawImageUnscaled(sample, 0, 0);
            var piece = PieceIn(sw.Size, S);
            using (var pp = Glass.Capsule(piece)) MacUi.Liquid(g, pp, under, lum, S, SwatchGlass);
            var f = MacUi.Font(12, 600, S);
            MacUi.TextA(g, "Aa", f, new RectangleF(piece.X + 11 * S, piece.Y, piece.Width / 2f, piece.Height), Color.White, true);
            g.Restore(st);
        }
        // a hairline edge like a thumbnail in System Settings
        float w = Math.Max(1f, S);
        using (var p = Glass.Squircle(RectangleF.Inflate(sw, -w / 2, -w / 2), rad - w / 2))
        using (var pen = new Pen(Color.FromArgb(46, 255, 255, 255), w))
            g.DrawPath(pen, p);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Glass.Changed -= OnGlass; Drop(); }
        base.Dispose(disposing);
    }
}
