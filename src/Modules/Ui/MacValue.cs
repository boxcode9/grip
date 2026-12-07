// Grip - a read-only value on a Settings row: grey text, with an optional status dot before it
// (green found / red missing). Used by the Shortcuts and Apps Grip Uses cards (12-06, #4, #5).
using System;
using System.Drawing;
using System.Windows.Forms;

sealed class MacValue : Control, IMacScaled, IMacPaint
{
    float S = 1;
    Color dot = Color.Empty;
    const float DotD = 8, DotGap = 7, MaxW = 330;

    public MacValue(string text, Color dot)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Mac.Group;
        Text = text ?? "";
        this.dot = dot;
        AccessibleName = Text.Replace(Lg.PadViewS, "View").Replace(Lg.PadStartS, "Start");
        Size = Preferred;
    }

    public float UiScale { get { return S; } }
    int Px(float v) { return (int)Math.Round(v * S); }
    Font TextFont { get { return MacUi.Font(13, 400, S); } }

    public Size Preferred
    {
        get
        {
            int tw = MacUi.RunWidth(Text, TextFont, S) + Px(2);
            int w = tw + (dot.A > 0 ? Px(DotD + DotGap) : 0);
            return new Size(Math.Min(w, Px(MaxW)), Px(28));
        }
    }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; Size = Preferred; Invalidate(); }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        MacUi.PaintBehind(this, g);
        int x = 0;
        if (dot.A > 0)
        {
            Theme.Smooth(g);
            float d = DotD * S;
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, 0.5f * S, (Height - d) / 2f, d, d);
            x = Px(DotD + DotGap);
        }
        MacUi.TextRun(g, Text, TextFont, new Rectangle(x, 0, Width - x, Height), Theme.Mac.Label2, S, false);
    }
}
