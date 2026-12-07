// Grip - Settings > General > Appearance: the Frost control (how blurred the screen is behind glass).
// An "Auto" chip, then a Sharp .. Frosted slider in the Glass slider's own style, its track in line
// with the Glass slider's above it.
//   Auto (the default): frost follows the Glass level, as it always did. The slider shows that level,
//   drawn quiet (no accent), and moves with the Glass slider.
//   Moving the slider takes over (Auto goes off); the chip puts Auto back.
// [general] frost = auto | 0..100 (Glass.ParseFrost / Glass.FrostText).
using System;
using System.Drawing;
using System.Windows.Forms;

/// A small capsule that is on or off (a CheckBox underneath: Space toggles it, screen readers read a
/// check box). On = accent fill, white text; off = a quiet bezel.
sealed class MacChip : CheckBox, IMacScaled
{
    public const float Hh = 22, PadX = 11;
    float S = 1;
    bool hot, down;

    public MacChip(string text, bool on)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        Text = text;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        BackColor = Theme.Mac.Group;
        Checked = on;
        Size = Preferred;
    }

    public float UiScale { get { return S; } }
    int Px(float v) { return (int)Math.Round(v * S); }

    public Size Preferred
    {
        get
        {
            int tw = MacUi.Measure(Text, MacUi.Font(12, 600, S)).Width;
            return new Size(tw + Px(2 * PadX + 2 * MacUi.Ring), Px(Hh + 2 * MacUi.Ring));
        }
    }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; Invalidate(); }
    }

    protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        MacUi.PaintBehind(this, g);
        Theme.Smooth(g);
        float ring = MacUi.Ring * S;
        var r = new RectangleF(ring, ring, Width - 2 * ring, Height - 2 * ring);
        float rad = r.Height / 2f;
        bool on = Checked && Enabled;
        if (Focused && MacUi.Cues(this)) MacUi.FocusRing(g, r, rad, S);
        MacUi.Bezel(g, r, rad, S, !Enabled ? 0 : down ? 2 : hot ? 1 : 0, on ? Theme.Mac.Blue : Color.Empty);
        Color ink = !Enabled ? Theme.Mac.Label3 : on ? Color.White : Theme.Mac.Label2;
        MacUi.Text(g, Text, MacUi.Font(12, 600, S), Rectangle.Round(r), ink,
                   TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

/// The Appearance > Frost control: the Auto chip, then the Sharp .. Frosted slider.
sealed class MacFrostPicker : Control, IMacScaled
{
    public const float Gap = 12;
    float S = 1;
    public readonly MacSlider Slider;
    public readonly MacChip Auto;
    int glass;                 // the Glass slider's value: what Auto shows
    bool syncing;              // the slider is being moved by code (following Glass), not by the user

    /// Auto was switched, or the slider was moved by the user.
    public event EventHandler FrostChanged;

    /// frost: -1 = Auto, else 0..100. glassLevel: the Glass slider's value (what Auto follows).
    public MacFrostPicker(int frost, int glassLevel)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Mac.Group;
        AccessibleRole = AccessibleRole.Grouping;
        glass = glassLevel;
        Auto = new MacChip("Auto", frost < 0);
        Auto.TabIndex = 0;
        Slider = new MacSlider(frost < 0 ? glassLevel : frost, 0, 100, MacGlassPicker.SliderW, "Sharp", "Frosted");
        Slider.TabIndex = 1;
        Slider.Quiet = frost < 0;
        Controls.Add(Auto);
        Controls.Add(Slider);
        MacUi.Name(Auto, "Frost follows Glass", "On: the blur follows the Glass level");
        Auto.CheckedChanged += delegate
        {
            Slider.Quiet = Auto.Checked;
            if (Auto.Checked) Mirror(glass);
            Raise();
        };
        Slider.ValueChanged += delegate
        {
            if (syncing) return;
            if (Auto.Checked) Auto.Checked = false;       // the user took over (raises once, from the chip)
            else Raise();
        };
        Size = Preferred;
        Arrange();
    }

    void Raise() { if (FrostChanged != null) FrostChanged(this, EventArgs.Empty); }

    void Mirror(int v)
    {
        syncing = true;
        try { Slider.Value = v; }
        finally { syncing = false; }
    }

    /// The setting: -1 = Auto, else 0..100.
    public int Frost
    {
        get { return Auto.Checked ? -1 : Slider.Value; }
        set
        {
            if (value < 0) { Auto.Checked = true; return; }
            if (Auto.Checked)
            {
                // off Auto and onto the value in one change
                syncing = true;
                try { Slider.Value = value; }
                finally { syncing = false; }
                Auto.Checked = false;
            }
            else Slider.Value = value;
        }
    }

    /// The Glass slider moved: on Auto the frost slider goes with it.
    public void Follow(int glassLevel)
    {
        glass = glassLevel;
        if (Auto.Checked) Mirror(glassLevel);
    }

    /// Solid glass has no backdrop to blur: both parts off.
    public void SetAvailable(bool on) { Auto.Enabled = on; Slider.Enabled = on; }

    public float UiScale { get { return S; } }
    int Px(float v) { return (int)Math.Round(v * S); }

    public Size Preferred
    {
        get
        {
            Size s = Slider.Preferred, c = Auto.Preferred;
            return new Size(c.Width + Px(Gap) - Px(MacUi.Ring) + s.Width, Math.Max(s.Height, c.Height));
        }
    }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) S *= f;
    }

    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); Arrange(); }
    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        if (Slider != null) Slider.BackColor = BackColor;
        if (Auto != null) Auto.BackColor = BackColor;
    }

    void Arrange()
    {
        Size s = Slider.Preferred, c = Auto.Preferred;
        int sy = (Height - s.Height) / 2;
        Slider.SetBounds(Width - s.Width, sy, s.Width, s.Height);
        // the chip sits on the track's line, not on the middle of track + captions
        float line = sy + Slider.Track.Y + Slider.Track.Height / 2f;
        Auto.SetBounds(Width - s.Width - Px(Gap) + Px(MacUi.Ring) - c.Width, (int)Math.Round(line - c.Height / 2f), c.Width, c.Height);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { MacUi.PaintBehind(this, e.Graphics); }
}
