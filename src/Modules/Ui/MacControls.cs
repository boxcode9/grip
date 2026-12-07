// Octo - macOS Tahoe (System Settings, dark, Liquid Glass) controls for the Settings window: switch,
// capsule push button, capsule pop-up button, combo box, text field, number field + capsule stepper,
// remove button. Controls are capsules lit like glass (a soft fill, a top-left specular rim, a faint
// sheen); a switch knob turns into a clear glass lens while it is held. Everything is custom-drawn
// from the Theme.Mac tokens, works from the keyboard, and shows a soft blue focus ring (keyboard
// focus; text fields while editing). Sizes are logical px (96 dpi); each control keeps the scale
// WinForms applied to it (ScaleControl), so it is crisp at 100/150/200 % and after a DPI change.
// Pop-up lists are ContextMenuStrips styled by TrayMenu.Apply (flagged as Settings menus: words
// only, a tick column, the control's own text size). Also the "save changes?" glass sheet (MacSheet).
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// A control that knows the scale it was given and the size it wants at that scale.
interface IMacScaled
{
    float UiScale { get; }
    Size Preferred { get; }
}

/// The window that decides when focus rings show (once the keyboard is used to move around) and
/// whether selections are drawn emphasized (blue, window active) or not (grey, window inactive).
interface IMacCues
{
    bool KeyboardCues { get; }
    bool WindowActive { get; }
}

/// A surface that paints what is behind its child controls (glass): children ask it instead of
/// filling their BackColor.
interface IMacBackdrop
{
    /// Paints the surface into g, for something whose top-left corner is at `at` in the surface's
    /// own coordinates (g's origin is that corner; g is already clipped to it).
    void PaintBackdrop(Graphics g, Point at);
}

static class MacUi
{
    public const float Ring = 4;     // room around a control's shape for its focus ring (logical px)
    public const float H = 26;       // THE control height: fields, pop-ups, combos, push buttons (logical px)
    public const float FieldRadius = 8;   // text fields (and the number field); everything else is a capsule
    public const string HeadMark = "\u0001";   // a pop-up list item starting with this is a section header
    const TextFormatFlags Base = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    /// --render only: draw every glass surface solid (Reduce Transparency) whatever Windows says.
    internal static bool SolidOverride;

    /// Glass must be drawn solid (Windows transparency off and followed, or the render override).
    public static bool Solid { get { return Glass.Solid || SolidOverride; } }

    /// Glass.Liquid, honouring SolidOverride (same cache, same look).
    public static void Liquid(Graphics g, GraphicsPath path, Bitmap backdrop, float lum, float k, LiquidOptions o)
    {
        if (!SolidOverride) { Glass.Liquid(g, path, backdrop, lum, k, o); return; }
        LiquidEngine.Draw(g, path, backdrop, lum, k, o ?? LiquidOptions.Regular, 0.95f, true);
    }

    /// A continuous-corner (squircle) fill.
    public static void FillSq(Graphics g, RectangleF r, float radius, Color c)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using (var p = Glass.Squircle(r, radius))
        using (var b = new SolidBrush(c))
            g.FillPath(b, p);
    }

    /// The shape of a control: a capsule when radius reaches half its height, else a squircle.
    public static GraphicsPath Shape(RectangleF r, float radius)
    {
        return radius * 2 >= Math.Min(r.Width, r.Height) - 0.01f ? Glass.Capsule(r) : Glass.Squircle(r, radius);
    }

    /// Liquid Glass bezel on an opaque surface (pop-ups, buttons, steppers): a soft white fill, a
    /// faint top sheen, a specular rim brightest at the top-left with a fainter back-rim, a soft
    /// contact shadow. state: 0 rest, 1 hover, 2 pressed. tint: Color.Empty = neutral glass.
    public static void Bezel(Graphics g, RectangleF r, float radius, float s, int state, Color tint)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using (var sh = Shape(new RectangleF(r.X, r.Y + 0.8f * s, r.Width, r.Height), radius))
        using (var b = new SolidBrush(Color.FromArgb(tint.IsEmpty ? 46 : 60, 0, 0, 0)))
            g.FillPath(b, sh);
        using (var p = Shape(r, radius))
        {
            Color fill = tint.IsEmpty
                ? Color.FromArgb(state == 2 ? 58 : state == 1 ? 40 : 30, 255, 255, 255)
                : (state == 2 ? Theme.Mix(tint, Color.Black, 0.16f) : state == 1 ? Theme.Mix(tint, Color.White, 0.12f) : tint);
            using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            using (var sheen = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height / 2f + 2), Color.FromArgb(tint.IsEmpty ? 16 : 34, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
            {
                var st = g.Save();
                g.SetClip(p, CombineMode.Intersect);
                g.FillRectangle(sheen, r.X, r.Y, r.Width, r.Height / 2f);
                g.Restore(st);
            }
            Rim(g, r, radius, s, tint.IsEmpty ? 1f : 1.3f);
        }
    }

    /// The specular rim alone: a hairline just inside the shape, bright at the top-left, a fainter
    /// back-rim at the bottom-right, quiet in between (Liquid Glass light from the top-left).
    public static void Rim(Graphics g, RectangleF r, float radius, float s, float strength)
    {
        float w = Math.Max(1f, 1f * s);
        var i = RectangleF.Inflate(r, -w / 2, -w / 2);
        if (i.Width <= 0 || i.Height <= 0) return;
        using (var p = Shape(i, Math.Max(0.5f, radius - w / 2)))
        using (var lg = new LinearGradientBrush(RectangleF.Inflate(r, 1, 1), Color.White, Color.White, 50f))
        {
            lg.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(A(105 * strength), 255, 255, 255), Color.FromArgb(A(18 * strength), 255, 255, 255), Color.FromArgb(A(14 * strength), 255, 255, 255), Color.FromArgb(A(46 * strength), 255, 255, 255) },
                Positions = new[] { 0f, 0.42f, 0.62f, 1f }
            };
            using (var pen = new Pen(lg, w)) g.DrawPath(pen, p);
        }
    }

    static int A(float v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5f); }

    /// Fills c's background: the glass of the nearest surface above it that paints one (a card, the
    /// page's backdrop, a sheet), else its BackColor.
    public static void PaintBehind(Control c, Graphics g)
    {
        // The Frost container predates IMacPaint and paints only its backdrop. Route that one
        // through the same DIB boundary without changing its controls or GPU-menu ownership.
        if (c is MacFrostPicker && !MacAlpha.Now && MacAlpha.For(c))
            using (var e = new PaintEventArgs(g, Rectangle.Ceiling(g.VisibleClipBounds)))
                if (MacAlpha.Paint(c, e)) return;
        var st = g.Save();
        g.SetClip(new Rectangle(0, 0, c.Width, c.Height), CombineMode.Intersect);
        if (!PaintUnder(c, g, 0, 0))
            using (var b = new SolidBrush(c.BackColor)) g.FillRectangle(b, c.ClientRectangle);
        g.Restore(st);
    }

    /// What is behind the point (x, y) of c and on from there, painted at g's origin: asks the nearest
    /// IMacBackdrop above c. False when there is none (nothing painted).
    public static bool PaintUnder(Control c, Graphics g, int x, int y)
    {
        for (Control p = c; p != null && p.Parent != null; p = p.Parent)
        {
            x += p.Left; y += p.Top;
            var bd = p.Parent as IMacBackdrop;
            if (bd == null) continue;
            var st = g.Save();
            bd.PaintBackdrop(g, new Point(x, y));
            g.Restore(st);
            return true;
        }
        return false;
    }

    /// GDI+ text (grayscale anti-aliased) for alpha surfaces, where GDI text would punch holes.
    public static void TextA(Graphics g, string text, Font f, RectangleF r, Color c, bool vcentre)
    {
        if (string.IsNullOrEmpty(text) || r.Width <= 0 || r.Height <= 0) return;
        using (var sf = new StringFormat(StringFormat.GenericTypographic))
        using (var b = new SolidBrush(c))
        {
            sf.FormatFlags |= StringFormatFlags.NoWrap;
            sf.Trimming = StringTrimming.EllipsisCharacter;
            sf.LineAlignment = vcentre ? StringAlignment.Center : StringAlignment.Near;
            var old = g.TextRenderingHint;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString(text, f, b, r, sf);
            g.TextRenderingHint = old;
        }
    }

    /// A coloured squircle icon tile with a white Fluent glyph: lighter at the top, a glassy top-left rim.
    public static void Tile(Graphics g, RectangleF tr, Color tile, string glyph, float s, bool big)
    {
        float rad = tr.Width * 0.27f;
        TileBody(g, tr, rad, tile, s, big);
        if (string.IsNullOrEmpty(glyph)) return;
        using (var f = new Font(Theme.FontIcons, tr.Width * 0.62f, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            var old = g.TextRenderingHint;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            // the symbol sits in the glass: a soft shade under it, then the white
            using (var sh = new SolidBrush(Color.FromArgb(big ? 56 : 44, Theme.Mix(tile, Color.Black, 0.72f))))
                g.DrawString(glyph, f, sh, new RectangleF(tr.X, tr.Y + (big ? 1.6f : 1.1f) * s, tr.Width, tr.Height), sf);
            g.DrawString(glyph, f, Brushes.White, new RectangleF(tr.X, tr.Y + 0.5f * s, tr.Width, tr.Height), sf);
            g.TextRenderingHint = old;
        }
    }

    /// An icon tile's body, as a piece of coloured glass: a soft shadow under the big ones, the colour
    /// lighter towards the top and deeper below, a gloss across the upper half, light gathered again
    /// along the bottom, and the rim.
    public static void TileBody(Graphics g, RectangleF tr, float rad, Color tile, float s, bool big)
    {
        if (big)
            for (int i = 3; i >= 1; i--)
                using (var sp = Glass.Squircle(new RectangleF(tr.X - i * 0.6f * s, tr.Y + (0.8f + i * 1.3f) * s, tr.Width + i * 1.2f * s, tr.Height), rad + i * 0.6f * s))
                using (var sb = new SolidBrush(Color.FromArgb(22 - i * 4, 0, 0, 0)))
                    g.FillPath(sb, sp);
        using (var path = Glass.Squircle(tr, rad))
        {
            using (var lg = new LinearGradientBrush(new RectangleF(tr.X, tr.Y - 1, tr.Width, tr.Height + 2), Color.White, Color.Black, 90f))
            {
                lg.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Theme.Mix(tile, Color.White, 0.30f), Theme.Mix(tile, Color.White, 0.08f), Theme.Mix(tile, Color.Black, 0.14f) },
                    Positions = new[] { 0f, 0.48f, 1f }
                };
                g.FillPath(lg, path);
            }
            var st = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            // gloss: a wide soft highlight bulging down from the top edge
            var gl = new RectangleF(tr.X - tr.Width * 0.25f, tr.Y - tr.Height * 0.62f, tr.Width * 1.5f, tr.Height * 1.14f);
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(gl);
                using (var pg = new PathGradientBrush(gp))
                {
                    pg.CenterPoint = new PointF(gl.X + gl.Width / 2, gl.Y + gl.Height * 0.42f);
                    pg.CenterColor = Color.FromArgb(big ? 74 : 62, 255, 255, 255);
                    pg.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                    g.FillPath(pg, gp);
                }
            }
            // light gathered along the bottom edge
            using (var bl = new LinearGradientBrush(new RectangleF(tr.X, tr.Bottom - tr.Height * 0.34f - 1, tr.Width, tr.Height * 0.34f + 2), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(30, 255, 255, 255), 90f))
                g.FillRectangle(bl, tr.X, tr.Bottom - tr.Height * 0.34f, tr.Width, tr.Height * 0.34f);
            g.Restore(st);
        }
        Rim(g, tr, rad, s * (big ? 1.4f : 1f), 1.0f);
    }

    /// The icon tile on an accent-blue selection (a selected sidebar row): its colour would melt into
    /// the blue, so like macOS it turns to a frosted white tile with a white glyph and a light rim.
    public static void TileOnAccent(Graphics g, RectangleF tr, string glyph, float s)
    {
        float rad = tr.Width * 0.27f;
        using (var path = Glass.Squircle(tr, rad))
        using (var lg = new LinearGradientBrush(new RectangleF(tr.X, tr.Y - 1, tr.Width, tr.Height + 2), Color.FromArgb(78, 255, 255, 255), Color.FromArgb(46, 255, 255, 255), 90f))
            g.FillPath(lg, path);
        Rim(g, tr, rad, s, 1.25f);
        if (string.IsNullOrEmpty(glyph)) return;
        using (var f = new Font(Theme.FontIcons, tr.Width * 0.62f, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            var old = g.TextRenderingHint;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.DrawString(glyph, f, Brushes.White, new RectangleF(tr.X, tr.Y + 0.5f * s, tr.Width, tr.Height), sf);
            g.TextRenderingHint = old;
        }
    }

    /// A section header for a pop-up list ("Mouse", "Keys", ...).
    public static string Head(string title) { return HeadMark + title; }
    public static bool IsHead(string item) { return item != null && item.StartsWith(HeadMark, StringComparison.Ordinal); }

    /// Segoe UI Variable at px (logical) for scale s. Cached by Fonts; never dispose it.
    public static Font Font(float px, int weight, float s) { return Fonts.UiScaled(px, weight, s); }
    public static Font Body(float s) { return Fonts.UiScaled(13, 400, s); }

    public static float Factor(SizeF f) { return Math.Abs(f.Height - 1f) > 0.0001f ? f.Height : f.Width; }

    public static void Text(Graphics g, string text, Font f, Rectangle r, Color c, TextFormatFlags flags)
    {
        if (string.IsNullOrEmpty(text) || r.Width <= 0 || r.Height <= 0) return;
        if (MacAlpha.Now) { MacGlassText.Draw(g, text, f, r, c, flags, r, false); return; }
        // the system's own text smoothing (ClearType), as the clipped overload below draws: one look
        // for every Windows-drawn line in the window, whatever GDI+ hint the caller left on g
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SystemDefault;
        try { TextRenderer.DrawText(g, text, f, r, c, flags | Base); }
        finally { g.TextRenderingHint = hint; }
    }

    sealed class HdcOnly : IDeviceContext
    {
        public IntPtr Hdc;
        public IntPtr GetHdc() { return Hdc; }
        public void ReleaseHdc() { }
        public void Dispose() { }
    }
    static readonly HdcOnly hdcOnly = new HdcOnly();          // UI thread only
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern int SaveDC(IntPtr hdc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool RestoreDC(IntPtr hdc, int saved);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern int IntersectClipRect(IntPtr hdc, int l, int t, int r, int b);

    /// Text that must not leave `clip` (whole pixels, the Graphics' own coordinates without its
    /// transform). NOT TextFormatFlags.PreserveGraphicsClipping: GDI+ turns its clip into a GDI region
    /// with the pixel offset mode of that moment, and when the mode changed since the clip was set, every
    /// band of a repaint loses a pixel row of text. A page that scrolls smoothly repaints in bands of
    /// 1 to 3 px, so whole lines of text went missing (the "stripes" in Settings, 12-05). Here the clip is
    /// set on the device context itself, in whole pixels.
    public static void Text(Graphics g, string text, Font f, Rectangle r, Color c, TextFormatFlags flags, Rectangle clip)
    {
        if (string.IsNullOrEmpty(text) || r.Width <= 0 || r.Height <= 0 || clip.Width <= 0 || clip.Height <= 0) return;
        if (MacAlpha.Now) { MacGlassText.Draw(g, text, f, r, c, flags, clip, true); return; }
        IntPtr hdc = g.GetHdc();
        try
        {
            int saved = SaveDC(hdc);
            try
            {
                IntersectClipRect(hdc, clip.Left, clip.Top, clip.Right, clip.Bottom);
                hdcOnly.Hdc = hdc;
                TextRenderer.DrawText(hdcOnly, text, f, r, c, (flags & ~TextFormatFlags.PreserveGraphicsClipping) | Base);
            }
            finally { RestoreDC(hdc, saved); }
        }
        finally { g.ReleaseHdc(hdc); }
    }

    // ---- one line with pad symbols in it (round 5: "Hold View", "View+Start" drawn as the buttons).
    // Text parts are drawn by Windows like every other line; the symbols come from the icon font
    // (Lg.PadView / Lg.PadStart chars), 1.2x the text size, RunGap px either side.
    const float RunGap = 2f;

    /// Width of a line that may hold pad symbols (Measure when it holds none).
    public static int RunWidth(string text, Font f, float s)
    {
        if (!Lg.HasPadGlyph(text)) return Measure(text, f).Width;
        float w = 0;
        int i = 0;
        while (i < text.Length)
        {
            if (Lg.IsPadGlyph(text[i])) { w += Lg.GlyphInk(text[i] == Lg.PadView ? Lg.PadViewS : Lg.PadStartS, f.Size * 1.2f).Width + 2 * RunGap * s; i++; continue; }
            int j = i;
            while (j < text.Length && !Lg.IsPadGlyph(text[j])) j++;
            w += SpanWidth(text.Substring(i, j - i), f);
            i = j;
        }
        return (int)Math.Ceiling(w);
    }

    // TextRenderer drops spaces at the ends of a part: count them back in
    static int SpanWidth(string part, Font f)
    {
        string t = part.Trim();
        int sp = part.Length - t.Length;
        int w = t.Length > 0 ? Measure(t, f).Width : 0;
        if (sp > 0) w += sp * (Measure("a a", f).Width - Measure("aa", f).Width);
        return w;
    }

    /// Draws a line that may hold pad symbols in r, vertically centred (centre: also horizontally).
    /// Plain lines go to Text.
    public static void TextRun(Graphics g, string text, Font f, Rectangle r, Color c, float s, bool centre)
    {
        if (!Lg.HasPadGlyph(text))
        {
            Text(g, text, f, r, c, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | (centre ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
            return;
        }
        float x = centre ? r.X + Math.Max(0, (r.Width - RunWidth(text, f, s)) / 2f) : r.X, end = r.Right, mid = r.Y + r.Height / 2f + 0.5f * s;
        Color gc = Color.FromArgb(Math.Min(255, (int)(c.A * 1.25f)), c.R, c.G, c.B);
        int i = 0;
        while (i < text.Length && x < end)
        {
            if (Lg.IsPadGlyph(text[i]))
            {
                string gl = text[i] == Lg.PadView ? Lg.PadViewS : Lg.PadStartS;
                float px = f.Size * 1.2f, gw = Lg.GlyphInk(gl, px).Width;
                Lg.Glyph(g, gl, px, new PointF(x + RunGap * s + gw / 2f, mid), gc);
                x += gw + 2 * RunGap * s;
                i++;
                continue;
            }
            int j = i;
            while (j < text.Length && !Lg.IsPadGlyph(text[j])) j++;
            string part = text.Substring(i, j - i);
            int lead = part.Length - part.TrimStart().Length;
            float sw = lead > 0 ? lead * (Measure("a a", f).Width - Measure("aa", f).Width) : 0;
            string t = part.Trim();
            if (t.Length > 0)
                Text(g, t, f, new Rectangle((int)Math.Round(x + sw), r.Y, Math.Max(1, (int)(end - x - sw)), r.Height), t == "+" ? Color.FromArgb(c.A * 3 / 5, c.R, c.G, c.B) : c,
                     TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            x += SpanWidth(part, f);
            i = j;
        }
    }

    public static Size Measure(string text, Font f)
    {
        if (string.IsNullOrEmpty(text)) return new Size(0, f.Height);
        return TextRenderer.MeasureText(text, f, new Size(int.MaxValue, int.MaxValue), Base | TextFormatFlags.SingleLine);
    }

    public static int WrapHeight(string text, Font f, int width)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        return TextRenderer.MeasureText(text, f, new Size(Math.Max(1, width), int.MaxValue),
                                        Base | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color c)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using (var p = Theme.Rounded(r, radius))
        using (var b = new SolidBrush(c))
            g.FillPath(b, p);
    }

    /// A crisp edge of width w just inside r.
    public static void Stroke(Graphics g, RectangleF r, float radius, Color c, float w)
    {
        var i = new RectangleF(r.X + w / 2, r.Y + w / 2, r.Width - w, r.Height - w);
        if (i.Width <= 0 || i.Height <= 0) return;
        using (var p = Theme.Rounded(i, Math.Max(0.5f, radius - w / 2)))
        using (var pen = new Pen(c, w))
            g.DrawPath(pen, p);
    }

    /// macOS focus ring: a soft 3 px blue band hugging the shape from outside, concentric with it
    /// (capsules stay capsules).
    public static void FocusRing(Graphics g, RectangleF shape, float radius, float s)
    {
        float w = 3 * s, grow = w / 2 - 0.5f * s;
        var r = RectangleF.Inflate(shape, grow, grow);
        bool capsule = radius * 2 >= Math.Min(shape.Width, shape.Height) - 0.01f;
        using (var p = capsule ? Glass.Capsule(r) : Glass.Squircle(r, radius + grow))
        using (var pen = new Pen(Theme.Mac.FocusRing, w))
            g.DrawPath(pen, p);
    }

    /// A chevron centred on c: angle 0 points right, 90 down, -90 up. arm = half its height.
    public static void Chevron(Graphics g, PointF c, float arm, float angle, Color col, float width)
    {
        var st = g.Save();
        g.TranslateTransform(c.X, c.Y);
        g.RotateTransform(angle);
        using (var pen = new Pen(col, width))
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen, new[] { new PointF(-arm * 0.5f, -arm), new PointF(arm * 0.5f, 0), new PointF(-arm * 0.5f, arm) });
        }
        g.Restore(st);
    }

    /// The pop-up button's stacked up/down chevrons.
    public static void UpDown(Graphics g, PointF c, float s, Color col)
    {
        Chevron(g, new PointF(c.X, c.Y - 3.2f * s), 3f * s, -90, col, 1.5f * s);
        Chevron(g, new PointF(c.X, c.Y + 3.2f * s), 3f * s, 90, col, 1.5f * s);
    }

    /// True when c's window wants keyboard focus rings (Tab / arrow keys used); true outside such a window.
    public static bool Cues(Control c)
    {
        var f = c.FindForm() as IMacCues;
        return f == null || f.KeyboardCues;
    }

    /// True while c's window is the active one (selections in accent blue); grey when it isn't.
    /// True when c is really on screen and Windows' animation effects are on: only then do the
    /// Settings window's own transitions run (a window never shown, or one a harness keeps invisible
    /// at opacity 0, changes at once).
    public static bool Moving(Control c)
    {
        if (c == null || !c.IsHandleCreated || !Theme.AnimationsOnCached) return false;
        var f = c.FindForm();
        return f != null && f.Visible && f.Opacity > 0;
    }

    public static bool WindowActive(Control c)
    {
        var f = c.FindForm() as IMacCues;
        return f == null || f.WindowActive;
    }

    /// Pixels between a text box's edge and its first character (the edit control's left margin).
    public static int EditMargin(TextBox b)
    {
        try { if (b.IsHandleCreated) return (int)SendMessage(b.Handle, 0x00D4 /*EM_GETMARGINS*/, IntPtr.Zero, IntPtr.Zero) & 0xFFFF; }
        catch (Exception fx) { Fault.Note("edit margin", fx); }
        return 1;
    }

    /// Deletes the selection the way the Delete key does (undoable, unlike SelectedText = "").
    public static void ClearSelection(TextBox b)
    {
        try { SendMessage(b.Handle, 0x0303 /*WM_CLEAR*/, IntPtr.Zero, IntPtr.Zero); } catch (Exception fx) { Fault.Note("edit clear", fx); }
    }

    /// Sets the screen-reader name / description on a control and on the editor inside it.
    public static void Name(Control c, string name, string desc)
    {
        c.AccessibleName = name;
        if (desc != null) c.AccessibleDescription = desc;
        var f = c as MacTextField;
        if (f != null)
        {
            f.Editor.AccessibleName = name;
            if (desc != null) f.Editor.AccessibleDescription = desc;
        }
    }

    /// Scales c (made at 96 dpi) to scale s, like the form does for the controls it holds.
    public static void Adopt(Control c, float s)
    {
        var m = c as IMacScaled;
        float cur = m != null ? m.UiScale : 1f;
        float f = s / cur;
        if (Math.Abs(f - 1) > 0.001f) c.Scale(new SizeF(f, f));
    }

    public static Size PreferredOf(Control c)
    {
        var m = c as IMacScaled;
        return m != null ? m.Preferred : c.Size;
    }

    /// A Settings pop-up list: the app's menu look, but words only (no tray icons, a tick column),
    /// in the control's own text size (13 px at scale s); a check on `current`. Items made with
    /// Head() become quiet section headers (a hairline above each but the first). The list comes
    /// back decorated and laid out, so item positions are final before it is placed.
    public static ContextMenuStrip Menu(ContextMenuStrip menu, IList<string> items, string current, float s)
    {
        if (menu == null)
        {
            menu = new ContextMenuStrip();
            TrayMenu.Apply(menu);
        }
        TrayMenu.MarkSettings(menu, s);
        menu.Font = Body(s);
        var old = new ToolStripItem[menu.Items.Count];
        menu.Items.CopyTo(old, 0);
        menu.Items.Clear();
        foreach (var it in old) it.Dispose();
        string cur = current != null ? current.Trim() : null;
        for (int i = 0; i < items.Count; i++)
        {
            string it = items[i];
            if (IsHead(it))
            {
                if (i > 0) menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(new ToolStripMenuItem(it.Substring(HeadMark.Length)) { Enabled = false, Tag = TrayMenu.HeaderTag });
                continue;
            }
            var mi = new ToolStripMenuItem(it);
            mi.Checked = cur != null && string.Equals(it, cur, StringComparison.OrdinalIgnoreCase);
            menu.Items.Add(mi);
        }
        TrayMenu.Decorate(menu);                 // idempotent; Opening runs it again with the same scale
        menu.PerformLayout();
        return menu;
    }

    /// Makes a laid-out pop-up list at least `width` px wide, items included. WinForms stretches the
    /// items of a drop-down only to its widest item, so a MinimumSize alone would leave the blue
    /// highlight (and the hint column) short of the right edge: the items get a fixed width instead.
    public static void Widen(ToolStripDropDownMenu menu, int width)
    {
        menu.MinimumSize = Size.Empty;
        menu.PerformLayout();
        int extra = width - menu.GetPreferredSize(Size.Empty).Width;
        if (extra > 0)
        {
            int col = 0;
            foreach (ToolStripItem it in menu.Items) if (it is ToolStripMenuItem) col = Math.Max(col, it.Width);
            foreach (ToolStripItem it in menu.Items)
            {
                if (!(it is ToolStripMenuItem)) continue;
                int h = it.Height;
                it.AutoSize = false;
                it.Size = new Size(col + extra, h);
            }
        }
        menu.MinimumSize = new Size(Math.Max(0, width), 0);
        menu.PerformLayout();
    }

    /// The checked item of a pop-up list, or null.
    public static ToolStripItem CheckedItem(ToolStrip menu)
    {
        foreach (ToolStripItem it in menu.Items)
        {
            var mi = it as ToolStripMenuItem;
            if (mi != null && mi.Checked) return mi;
        }
        return null;
    }

    static PropertyInfo layoutProp;

    /// Where item text starts, in menu px (after layout). Pop-ups line it up with their own text.
    public static int MenuTextX(ToolStrip menu, float s)
    {
        ToolStripItem item = null;
        foreach (ToolStripItem it in menu.Items)
            if (it is ToolStripMenuItem && !TrayMenu.IsHeader(it)) { item = it; break; }
        if (item == null) return 0;
        try
        {
            // ToolStripItem.InternalLayout.TextRectangle: the text box the renderer is handed (item px)
            if (layoutProp == null) layoutProp = typeof(ToolStripItem).GetProperty("InternalLayout", BindingFlags.NonPublic | BindingFlags.Instance);
            object lay = layoutProp != null ? layoutProp.GetValue(item, null) : null;
            var tp = lay != null ? lay.GetType().GetProperty("TextRectangle", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
            if (tp != null)
            {
                var tr = (Rectangle)tp.GetValue(lay, null);
                if (tr.Width > 0) return item.Bounds.X + tr.X;
            }
        }
        catch (Exception fx) { Fault.Note("menu text layout (private WinForms API)", fx); }
        return item.Bounds.X + menu.ImageScalingSize.Width + (int)Math.Round(14 * s);   // image margin + text padding
    }

    public static int IndexOf(IList<string> items, string v)
    {
        if (v == null) return -1;
        v = v.Trim();
        for (int i = 0; i < items.Count; i++) if (string.Equals(items[i], v, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}

/// Every running animation in the Settings window (switch knobs, disclosure, scrolling, page changes):
/// stepped once per composed frame by FrameClock, at the display's own rate.
static class MacAnim
{
    /// step(dt) is called every frame until it returns false.
    public static void Run(Func<float, bool> step) { FrameClock.Run(step); }
}

/// Base for the custom-drawn controls: scale, surface colour, hover/press, focus cues, red "invalid" state.
abstract class MacControl : Control, IMacScaled, IMacPaint
{
    protected float S = 1;
    bool invalid, hot, pressed;

    protected MacControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Mac.Group;     // the surface it sits on (a card)
        ForeColor = Theme.Mac.Label;
    }

    public float UiScale { get { return S; } }
    public abstract Size Preferred { get; }

    /// Red edge / text: the value failed validation on Save.
    public bool Invalid
    {
        get { return invalid; }
        set { if (invalid == value) return; invalid = value; OnInvalidChanged(); Invalidate(); }
    }
    protected virtual void OnInvalidChanged() { }

    protected int Px(float logical) { return (int)Math.Round(logical * S); }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; OnRescaled(); }
    }
    protected virtual void OnRescaled() { Invalidate(); }

    protected bool Hot { get { return hot; } }

    /// After a pop-up menu closed (it swallowed the mouse-up / leave): back to the real hover state.
    protected void ResetMouse()
    {
        pressed = false;
        hot = IsHandleCreated && ClientRectangle.Contains(PointToClient(Cursor.Position));
        Invalidate();
    }
    protected bool Pressed { get { return pressed; } }
    protected bool KeyboardFocus { get { return Focused && MacUi.Cues(this); } }

    int closedAt;
    bool closedOnce;

    /// The control's pop-up list just closed (call from its Closed event).
    protected void NoteMenuClosed() { closedAt = Environment.TickCount; closedOnce = true; }

    /// A click that closed the list is passed through to the control: don't let it re-open the list.
    protected bool JustClosed { get { return closedOnce && unchecked(Environment.TickCount - closedAt) < 200; } }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (pressed) { pressed = false; Invalidate(); } }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnChangeUICues(UICuesEventArgs e) { base.OnChangeUICues(e); Invalidate(); }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }

    /// The control's visible shape (inside the focus-ring room).
    protected RectangleF Shape
    {
        get { float r = MacUi.Ring * S; return new RectangleF(r, r, Width - 2 * r, Height - 2 * r); }
    }

    protected void PaintSurface(Graphics g)
    {
        MacUi.PaintBehind(this, g);
        Theme.Smooth(g);
    }

    /// 0 rest, 1 hover, 2 pressed (for MacUi.Bezel).
    protected int State { get { return pressed ? 2 : hot ? 1 : 0; } }
}

// ====================================================================== text field
/// A rounded macOS text field holding a borderless TextBox. Text, ForeColor and focus go to the box.
class MacTextField : MacControl
{
    protected readonly TextBox Box = new EditBox();
    protected readonly float FieldW;      // logical width of the field shape

    /// The field's editor: a borderless TextBox that opens the shared edit menu itself (right-click,
    /// Shift+F10, the menu key). The menu is never assigned to ContextMenuStrip: that property hooks
    /// the box into the menu's Disposed event, and the one static menu then kept every closed
    /// Settings window alive.
    sealed class EditBox : TextBox
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x007B /*WM_CONTEXTMENU*/)
            {
                Point at;
                if (unchecked((int)(long)m.LParam) == -1)
                {
                    // from the keyboard: under the caret
                    int i = SelectionStart, n = TextLength;
                    int x = n == 0 ? MacUi.EditMargin(this)
                          : i < n ? GetPositionFromCharIndex(i).X
                          : GetPositionFromCharIndex(n - 1).X + (int)Math.Round(6 * DeviceDpi / 96f);
                    at = new Point(Math.Max(0, Math.Min(Width - 1, x)), Height);
                }
                else at = PointToClient(MacChrome.PointFrom(m.LParam));
                ShowEditMenu(this, at);
                return;
            }
            base.WndProc(ref m);
            // in a glass window: Windows draws this box with GDI (alpha 0), at a paint and straight
            // away as one types or selects; whatever it just drew becomes opaque
            if (Draws(ref m) && MacAlpha.For(this)) MacAlpha.Opaque(this);
        }

        /// Can the edit control have drawn while it handled this message?
        static bool Draws(ref Message m)
        {
            int msg = m.Msg;
            if (msg >= 0xC000) return false;
            switch (msg)
            {
                case 0x0084: /*WM_NCHITTEST*/
                case 0x0020: /*WM_SETCURSOR*/
                case 0x000D: /*WM_GETTEXT*/
                case 0x000E: /*WM_GETTEXTLENGTH*/
                case 0x0087: /*WM_GETDLGCODE*/
                case 0x003D: /*WM_GETOBJECT*/
                case 0x00A0: /*WM_NCMOUSEMOVE*/
                case 0x0002: /*WM_DESTROY*/
                case 0x0082: /*WM_NCDESTROY*/
                case 0x0046: /*WM_WINDOWPOSCHANGING*/
                    return false;
                case 0x0200: /*WM_MOUSEMOVE*/
                    return ((long)m.WParam & 0x0001 /*MK_LBUTTON*/) != 0;      // a selection being dragged
            }
            return true;
        }
    }

    public MacTextField(string text, float width)
    {
        FieldW = width;
        SetStyle(ControlStyles.Selectable, false);   // Tab goes straight to the box
        TabStop = false;
        Cursor = Cursors.IBeam;
        Box.BorderStyle = BorderStyle.None;
        Box.BackColor = Theme.Mac.Field;
        Box.ForeColor = Theme.Mac.Label;
        Box.Text = text ?? "";
        Box.GotFocus += delegate { Invalidate(); };
        Box.LostFocus += delegate { Invalidate(); };
        Box.TextChanged += delegate { OnTextChanged(EventArgs.Empty); };
        Box.KeyDown += delegate(object s, KeyEventArgs e) { OnBoxKeyDown(e); };
        Controls.Add(Box);                          // its context menu: the dark macOS-style edit menu (EditBox)
        Box.Font = MacUi.Body(S);
        Size = Preferred;
    }

    public TextBox Editor { get { return Box; } }

    // ------------------------------------------------------------------ the text-field context menu
    // One menu shared by every field (made once, lives for the run): flagged as a Settings menu, so
    // it has the Settings pop-up look; items enable / disable from the field it was opened on.
    // Shown by hand (ShowEditMenu), never assigned to a box: see EditBox.
    static ContextMenuStrip editMenu;
    static ToolStripMenuItem eUndo, eCut, eCopy, ePaste, eDelete, eAll;

    /// Opens the edit menu on box b at p (box px).
    internal static void ShowEditMenu(TextBox b, Point p)
    {
        if (b == null || b.IsDisposed || !b.IsHandleCreated) return;
        try { EditMenu.Show(b, p); }
        catch (Exception ex) { Log.Write("settings", "edit menu: " + ex.Message); }
    }

    /// The menu remembers the box it last opened on (SourceControl, no way to clear it): when that
    /// box goes, the menu goes too (made again on the next right-click), so it never keeps a closed
    /// window alive.
    static void ForgetEditMenu(TextBox b)
    {
        if (editMenu == null || editMenu.IsDisposed || !ReferenceEquals(editMenu.SourceControl, b)) return;
        var m = editMenu;
        editMenu = null;
        try { if (m.Visible) m.Close(); m.Dispose(); } catch (Exception fx) { Fault.Note("pop-up menu close", fx); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ForgetEditMenu(Box);
        base.Dispose(disposing);
    }

    internal static ContextMenuStrip EditMenu
    {
        get
        {
            if (editMenu != null && !editMenu.IsDisposed) return editMenu;
            var m = new ContextMenuStrip();
            m.Opening += delegate(object s, CancelEventArgs e)
            {
                // runs before TrayMenu's own Opening handler, which then decorates at this scale
                var b = m.SourceControl as TextBox;
                if (b == null) { e.Cancel = true; return; }
                var field = b.Parent as IMacScaled;
                float sc = field != null ? field.UiScale : b.DeviceDpi / 96f;
                TrayMenu.MarkSettings(m, sc);
                m.Font = MacUi.Body(sc);
                if (!b.Focused) b.Focus();
                UpdateEditMenu(b);
            };
            TrayMenu.Apply(m);
            TrayMenu.MarkSettings(m, 1f);
            eUndo = EditItem(m, "Undo  (Ctrl+Z)", delegate(TextBox b) { b.Undo(); });
            m.Items.Add(new ToolStripSeparator());
            eCut = EditItem(m, "Cut  (Ctrl+X)", delegate(TextBox b) { b.Cut(); });
            eCopy = EditItem(m, "Copy  (Ctrl+C)", delegate(TextBox b) { b.Copy(); });
            ePaste = EditItem(m, "Paste  (Ctrl+V)", delegate(TextBox b) { b.Paste(); });
            eDelete = EditItem(m, "Delete", delegate(TextBox b) { MacUi.ClearSelection(b); });
            m.Items.Add(new ToolStripSeparator());
            eAll = EditItem(m, "Select All  (Ctrl+A)", delegate(TextBox b) { b.SelectAll(); });
            editMenu = m;
            return m;
        }
    }

    static ToolStripMenuItem EditItem(ContextMenuStrip m, string text, Action<TextBox> act)
    {
        var it = new ToolStripMenuItem(text);
        it.AccessibleName = text.Split(new[] { "  (" }, StringSplitOptions.None)[0];
        it.Click += delegate
        {
            var b = m.SourceControl as TextBox;
            if (b != null && !b.IsDisposed) act(b);
        };
        m.Items.Add(it);
        return it;
    }

    /// Enabled states for the field b: Undo if it can, Cut / Copy / Delete with a selection, Paste
    /// with text on the clipboard, Select All unless everything is selected already.
    internal static void UpdateEditMenu(TextBox b)
    {
        var m = EditMenu;
        bool sel = b.SelectionLength > 0, ro = b.ReadOnly, clip = true;
        try { clip = Clipboard.ContainsText(); } catch (Exception fx) { Fault.Note("clipboard", fx); }
        eUndo.Enabled = b.CanUndo && !ro;
        eCut.Enabled = sel && !ro;
        eCopy.Enabled = sel;
        ePaste.Enabled = clip && !ro;
        eDelete.Enabled = sel && !ro;
        eAll.Enabled = b.TextLength > 0 && b.SelectionLength < b.TextLength;
        GC.KeepAlive(m);
    }

    public override string Text
    {
        get { return Box == null ? "" : Box.Text; }
        set { if (Box != null) Box.Text = value ?? ""; }
    }

    public override Size Preferred { get { return new Size(Px(FieldW + 2 * MacUi.Ring), Px(MacUi.H + 2 * MacUi.Ring)); } }

    /// Where the field is drawn (the number field keeps room for its stepper).
    protected virtual RectangleF FieldShape { get { return Shape; } }
    /// Logical px at the field's right that the text must not cover (the combo's button).
    protected virtual float RightChrome { get { return 0; } }

    protected override void OnRescaled()
    {
        Box.Font = MacUi.Body(S);
        PerformLayout();
        base.OnRescaled();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var f = FieldShape;
        int x = (int)Math.Round(f.X + 9 * S);
        int w = (int)Math.Round(f.Right - (RightChrome > 0 ? RightChrome + 5 : 9) * S) - x;
        int h = Box.Height;
        Box.SetBounds(x, (int)Math.Round(f.Y + (f.Height - h) / 2f), Math.Max(4, w), h);
    }

    protected override void OnForeColorChanged(EventArgs e)
    {
        base.OnForeColorChanged(e);
        if (!Invalid) Box.ForeColor = ForeColor;
    }

    protected override void OnInvalidChanged() { Box.ForeColor = Invalid ? Theme.Mac.Red : ForeColor; }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Box.Focus(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && FieldShape.Contains(e.Location) && !Box.Focused)
        {
            Box.Focus();
            Box.SelectionStart = Box.TextLength;
        }
    }

    protected virtual void OnBoxKeyDown(KeyEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        PaintSurface(g);
        PaintField(g);
    }

    protected void PaintField(Graphics g)
    {
        var f = FieldShape;
        float rad = MacUi.FieldRadius * S;
        if (Box.Focused) MacUi.FocusRing(g, f, rad, S);
        MacUi.FillSq(g, f, rad, Theme.Mac.Field);
        // inset: a faint inner shade along the top, a quiet edge all round (lighter at the bottom)
        using (var p = Glass.Squircle(f, rad))
        {
            var st = g.Save();
            g.SetClip(p, CombineMode.Intersect);
            using (var sh = new LinearGradientBrush(new RectangleF(f.X, f.Y - 1, f.Width, 3 * S + 2), Color.FromArgb(46, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
                g.FillRectangle(sh, f.X, f.Y, f.Width, 3 * S);
            g.Restore(st);
        }
        PaintChrome(g, f, rad);
        float w = Invalid ? Math.Max(1f, 1.5f * S) : 1f;
        var i = RectangleF.Inflate(f, -w / 2, -w / 2);
        using (var p = Glass.Squircle(i, Math.Max(0.5f, rad - w / 2)))
        {
            if (Invalid) using (var pen = new Pen(Theme.Mac.Red, w)) g.DrawPath(pen, p);
            else
                using (var lg = new LinearGradientBrush(RectangleF.Inflate(f, 1, 1), Theme.Mac.FieldEdge, Theme.Mix(Theme.Mac.FieldEdge, Color.White, 0.10f), 90f))
                using (var pen = new Pen(lg, w)) g.DrawPath(pen, p);
        }
    }

    protected virtual void PaintChrome(Graphics g, RectangleF field, float radius) { }
}

// ====================================================================== combo box
/// An editable list: a text field with an attached chevron button that opens the presets.
/// Typing your own value is fine; picking a preset fills the text. Alt+Down / F4 opens the list,
/// Up / Down step through the presets (on a value of your own they open the list instead).
/// Items made with MacUi.Head() are section headers in the list (not values).
sealed class MacCombo : MacTextField
{
    public readonly List<string> Items = new List<string>();      // the presets (no headers)
    readonly List<string> listed = new List<string>();            // what the list shows (with headers)
    ContextMenuStrip menu;
    bool btnHot, open;

    public MacCombo(IEnumerable<string> items, string text, float width) : base(text, width)
    {
        foreach (string it in items)
        {
            listed.Add(it);
            if (!MacUi.IsHead(it)) Items.Add(it);
        }
        Box.MouseEnter += delegate { if (btnHot) { btnHot = false; Invalidate(); } };
    }

    /// Up / Down: the next / previous preset; -1 when text isn't a preset (then the list opens, so
    /// a value of your own is never replaced by a keystroke).
    internal static int StepPreset(IList<string> items, string text, bool down)
    {
        int i = MacUi.IndexOf(items, text);
        if (i < 0 || items.Count == 0) return -1;
        return Math.Max(0, Math.Min(items.Count - 1, i + (down ? 1 : -1)));
    }

    protected override float RightChrome { get { return 26; } }

    /// The hit area of the list button (the field's right end).
    RectangleF Button
    {
        get { var f = FieldShape; float w = RightChrome * S; return new RectangleF(f.Right - w, f.Y, w, f.Height); }
    }

    /// The small glass capsule drawn inside the field's right end.
    RectangleF Knob
    {
        get { var f = FieldShape; float m = 3 * S, w = 22 * S; return new RectangleF(f.Right - m - w, f.Y + m, w, f.Height - 2 * m); }
    }

    protected override void PaintChrome(Graphics g, RectangleF field, float radius)
    {
        var b = Knob;
        MacUi.Bezel(g, b, b.Height / 2f, S, open ? 2 : btnHot ? 1 : 0, Color.Empty);
        MacUi.Chevron(g, new PointF(b.X + b.Width / 2f, b.Y + b.Height / 2f + 0.4f * S), 3.0f * S, 90, Theme.Mac.Label, 1.5f * S);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool h = Button.Contains(e.Location);
        if (h != btnHot) { btnHot = h; Cursor = h ? Cursors.Default : Cursors.IBeam; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { btnHot = false; base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Button.Contains(e.Location))
        {
            Box.Focus();
            if (!JustClosed) OpenMenu(false);       // the click that closed the list doesn't re-open it
            return;
        }
        base.OnMouseDown(e);
    }

    protected override void OnBoxKeyDown(KeyEventArgs e)
    {
        if ((e.Alt && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)) || e.KeyCode == Keys.F4)
        {
            OpenMenu(true);
            e.Handled = e.SuppressKeyPress = true;
        }
        else if (!e.Alt && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) && Items.Count > 0)
        {
            int i = StepPreset(Items, Box.Text, e.KeyCode == Keys.Down);
            if (i < 0) OpenMenu(true);
            else
            {
                Box.Text = Items[i];
                Box.SelectAll();
            }
            e.Handled = e.SuppressKeyPress = true;
        }
    }

    /// Builds the list and works out where it goes (client px): just under the field, its item text
    /// lined up with the field's text, at least as wide as the field.
    internal ContextMenuStrip PrepareMenu(out Point at)
    {
        menu = MacUi.Menu(menu, listed, Box.Text, S);
        if (menu.Tag == null)
        {
            menu.Tag = this;
            menu.ItemClicked += delegate(object s, ToolStripItemClickedEventArgs e)
            {
                if (TrayMenu.IsHeader(e.ClickedItem) || e.ClickedItem is ToolStripSeparator) return;
                Box.Text = e.ClickedItem.Text;
                Box.Focus();
                Box.SelectionStart = Box.TextLength;
            };
            menu.Closed += delegate
            {
                open = false;
                NoteMenuClosed();
                btnHot = IsHandleCreated && Button.Contains(PointToClient(Cursor.Position));
                ResetMouse();
            };
        }
        var f = FieldShape;
        int x = Box.Left + MacUi.EditMargin(Box) - MacUi.MenuTextX(menu, S);
        MacUi.Widen(menu, (int)Math.Ceiling(f.Right) - x);
        at = new Point(x, (int)Math.Ceiling(f.Bottom + 3 * S));
        return menu;
    }

    void OpenMenu(bool keyboard)
    {
        Point at;
        PrepareMenu(out at);
        open = true;
        Invalidate();
        menu.Show(this, at);
        if (keyboard)
        {
            var cur = MacUi.CheckedItem(menu);
            if (cur != null) cur.Select();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && menu != null) { menu.Dispose(); menu = null; }
        base.Dispose(disposing);
    }
}

// ====================================================================== number field + stepper
/// A number: a right-aligned text field plus the macOS stepper. Up/Down keys and the stepper step
/// it (PageUp/PageDown by ten steps); it is clamped to Minimum..Maximum. Whole numbers, or decimals
/// with DecimalPlaces digits after a "." (invariant, whatever the PC's region says). The mouse
/// wheel always scrolls the page, never the value.
sealed class MacNumber : MacTextField
{
    const float StepW = 16, Gap = 6;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    decimal value, min, max, inc;
    readonly int places;
    int half;                 // stepper half under the mouse: +1 up, -1 down, 0 none
    int held;                 // half being held down
    Timer repeat;

    public MacNumber(int value, int min, int max, int step, float fieldWidth) : this(value, min, max, Math.Max(1, step), 0, fieldWidth) { }

    /// places = digits after the point (0 = whole numbers), e.g. 1 for "2.2".
    public MacNumber(decimal value, decimal min, decimal max, decimal step, int places, float fieldWidth) : base("", fieldWidth)
    {
        this.places = Math.Max(0, Math.Min(4, places));
        this.min = min; this.max = max; inc = step > 0 ? step : 1;
        this.value = Clamp(value);
        Box.Text = Format(this.value, this.places);
        Box.TextAlign = HorizontalAlignment.Right;
        Box.KeyPress += delegate(object s, KeyPressEventArgs e)
        {
            char c = e.KeyChar;
            if (char.IsControl(c) || char.IsDigit(c) || (c == '-' && this.min < 0)) return;
            // one point at most (none yet, or the one there is being typed over), always "." (the ini's spelling)
            if ((c == '.' || c == ',') && this.places > 0 && (Box.Text.IndexOf('.') < 0 || Box.SelectedText.IndexOf('.') >= 0))
            {
                e.KeyChar = '.';
                return;
            }
            e.Handled = true;
        };
        Box.Leave += delegate { Commit(true); };
        Size = Preferred;
    }

    public decimal Minimum { get { return min; } set { min = value; } }
    public decimal Maximum { get { return max; } set { max = value; } }
    public decimal Increment { get { return inc; } set { inc = value > 0 ? value : inc; } }
    public int DecimalPlaces { get { return places; } }

    /// The value (what's typed, clamped and rounded to DecimalPlaces).
    public decimal Number
    {
        get { Commit(false); return value; }
        set { this.value = Clamp(value); Box.Text = Format(this.value, places); }
    }

    /// The value as a whole number (whole-number fields).
    public int Value
    {
        get { return (int)Math.Round(Number, MidpointRounding.AwayFromZero); }
        set { Number = value; }
    }

    /// The value as octo.ini spells it: "." as the point, DecimalPlaces digits ("2.2", "1.0", "1600").
    public string ValueText { get { return Format(Number, places); } }

    internal static string Format(decimal v, int places)
    {
        v = Math.Round(v, places, MidpointRounding.AwayFromZero);
        return v.ToString(places > 0 ? "0." + new string('0', places) : "0", Inv);
    }

    /// "2.2", " 2,2 " and "2" all parse; anything else doesn't.
    internal static bool TryParse(string s, out decimal v)
    {
        return decimal.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Inv, out v);
    }

    /// Digits after the point as written ("2.25" -> 2, "1" -> 0).
    internal static int PlacesIn(string s)
    {
        s = (s ?? "").Trim().Replace(',', '.');
        int dot = s.IndexOf('.');
        return dot < 0 ? 0 : s.Length - dot - 1;
    }

    decimal Clamp(decimal v)
    {
        v = Math.Round(v, places, MidpointRounding.AwayFromZero);
        return Math.Max(min, Math.Min(max, v));
    }

    void Commit(bool rewrite)
    {
        decimal v;
        if (TryParse(Box.Text, out v)) value = Clamp(v);
        string t = Format(value, places);
        if (rewrite && Box.Text != t) Box.Text = t;
    }

    void StepBy(int steps)
    {
        Commit(false);
        Number = value + steps * inc;
        Box.SelectionStart = Box.TextLength;
    }

    public override Size Preferred
    {
        get { return new Size(Px(FieldW + Gap + StepW + 2 * MacUi.Ring), Px(MacUi.H + 2 * MacUi.Ring)); }
    }

    protected override RectangleF FieldShape
    {
        get { var s = Shape; return new RectangleF(s.X, s.Y, FieldW * S, s.Height); }
    }

    RectangleF Stepper
    {
        get { var s = Shape; float w = StepW * S; return new RectangleF(s.Right - w, s.Y, w, s.Height); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        PaintSurface(g);
        PaintField(g);
        // the stepper: a vertical glass capsule, its top / bottom half lit under the pointer
        var r = Stepper;
        float rad = r.Width / 2f, mid = r.Y + r.Height / 2f;
        MacUi.Bezel(g, r, rad, S, 0, Color.Empty);
        using (var clip = Glass.Capsule(r))
        {
            var st = g.Save();
            g.SetClip(clip, CombineMode.Intersect);
            int lit = held != 0 ? held : half;
            if (lit != 0)
                using (var b = new SolidBrush(Color.FromArgb(held != 0 ? 40 : 20, 255, 255, 255)))
                    g.FillRectangle(b, r.X, lit > 0 ? r.Y : mid, r.Width, r.Height / 2f);
            g.Restore(st);
        }
        using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillRectangle(b, r.X + 3 * S, (float)Math.Round(mid - 0.5f), r.Width - 6 * S, 1);
        float cx = r.X + r.Width / 2f;
        MacUi.Chevron(g, new PointF(cx, r.Y + r.Height * 0.29f), 2.4f * S, -90, Theme.Mac.Label, 1.4f * S);
        MacUi.Chevron(g, new PointF(cx, r.Y + r.Height * 0.71f), 2.4f * S, 90, Theme.Mac.Label, 1.4f * S);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var r = Stepper;
        int h = r.Contains(e.Location) ? (e.Y < r.Y + r.Height / 2f ? 1 : -1) : 0;
        if (h != half) { half = h; Cursor = h != 0 ? Cursors.Default : Cursors.IBeam; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { half = 0; StopRepeat(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        var r = Stepper;
        if (e.Button == MouseButtons.Left && r.Contains(e.Location))
        {
            Box.Focus();
            held = e.Y < r.Y + r.Height / 2f ? 1 : -1;
            StepBy(held);
            if (repeat == null)
            {
                repeat = new Timer();
                repeat.Tick += delegate { repeat.Interval = 60; if (held != 0) StepBy(held); else repeat.Stop(); };
            }
            repeat.Interval = 400;
            repeat.Start();
            Invalidate();
            return;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e) { StopRepeat(); base.OnMouseUp(e); }

    /// Capture lost without a mouse-up (Alt+Tab, a dialog, a menu): stop the auto-repeat too.
    protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) StopRepeat(); base.OnMouseCaptureChanged(e); }

    void StopRepeat()
    {
        if (repeat != null) repeat.Stop();
        if (held != 0) { held = 0; Invalidate(); }
    }

    // The wheel is never handled here: unhandled, WinForms passes it up to the page, which scrolls.

    protected override void OnBoxKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) { StepBy(e.KeyCode == Keys.Up ? 1 : -1); e.Handled = e.SuppressKeyPress = true; }
        else if (e.KeyCode == Keys.PageUp || e.KeyCode == Keys.PageDown) { StepBy(e.KeyCode == Keys.PageUp ? 10 : -10); e.Handled = e.SuppressKeyPress = true; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && repeat != null) { repeat.Dispose(); repeat = null; }
        base.Dispose(disposing);
    }
}

// ====================================================================== pop-up button
/// A fixed choice list: macOS pop-up button. Click / Space / Enter / Alt+Down opens the menu
/// (current item checked, laid over the button); Up / Down change the value without opening.
sealed class MacPopup : MacControl
{
    public readonly List<string> Items = new List<string>();
    readonly float minW;
    int index = -1;
    ContextMenuStrip menu;
    bool open;

    public event EventHandler SelectedIndexChanged;

    public MacPopup(IEnumerable<string> items, float minWidth)
    {
        minW = minWidth;
        Items.AddRange(items);
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.ComboBox;
        Size = Preferred;
    }

    public int SelectedIndex
    {
        get { return index; }
        set
        {
            int v = Items.Count == 0 ? -1 : Math.Max(-1, Math.Min(Items.Count - 1, value));
            if (v == index) return;
            index = v;
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            Invalidate();
            if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }
    }

    public string SelectedItem
    {
        get { return index >= 0 && index < Items.Count ? Items[index] : null; }
        set { SelectedIndex = MacUi.IndexOf(Items, value); }
    }

    /// Width that fits the longest item (all pop-ups in a column can share it).
    public int ContentWidth
    {
        get
        {
            var f = MacUi.Body(S);
            int w = 0;
            foreach (string it in Items) w = Math.Max(w, MacUi.Measure(it, f).Width);
            return w;
        }
    }

    public float MinWidth { get { return minW; } }

    public override Size Preferred
    {
        get
        {
            int w = Math.Max(Px(minW), ContentWidth + Px(TextInset + 8 + 18));
            return new Size(w + Px(2 * MacUi.Ring), Px(MacUi.H + 2 * MacUi.Ring));
        }
    }

    protected override bool IsInputKey(Keys k)
    {
        Keys code = k & Keys.KeyCode;
        if (code == Keys.Up || code == Keys.Down || code == Keys.Enter || code == Keys.Space || code == Keys.F4) return true;
        return base.IsInputKey(k);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if ((e.Alt && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)) || e.KeyCode == Keys.F4 || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
        { OpenMenu(true); e.Handled = true; }
        else if (e.KeyCode == Keys.Up) { if (index > 0) SelectedIndex = index - 1; e.Handled = true; }
        else if (e.KeyCode == Keys.Down) { if (index < Items.Count - 1) SelectedIndex = index + 1; e.Handled = true; }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        if (!JustClosed) OpenMenu(false);            // the click that closed the menu doesn't re-open it
    }

    const float TextInset = 13;                      // logical px from the capsule's left edge to the text

    /// Builds the menu and works out where it goes (client px), like macOS: the checked item's text
    /// lands exactly on the button's text (the tick hangs to its left); the menu reaches at least to
    /// the button's right edge. (WinForms keeps it on screen when it shows it.)
    internal ContextMenuStrip PrepareMenu(out Point at)
    {
        menu = MacUi.Menu(menu, Items, SelectedItem, S);
        if (menu.Tag == null)
        {
            menu.Tag = this;
            menu.ItemClicked += delegate(object s, ToolStripItemClickedEventArgs e)
            {
                int i = MacUi.IndexOf(Items, e.ClickedItem.Text);
                if (i >= 0) SelectedIndex = i;
            };
            menu.Closed += delegate { open = false; NoteMenuClosed(); ResetMouse(); };
        }
        var sh = Shape;
        int x = (int)Math.Round(sh.X + TextInset * S) - MacUi.MenuTextX(menu, S);
        MacUi.Widen(menu, (int)Math.Ceiling(sh.Right) - x);
        int y = (int)Math.Ceiling(sh.Bottom + 3 * S);
        var chk = MacUi.CheckedItem(menu);
        if (chk != null) y = (int)Math.Round(sh.Y + sh.Height / 2f - (chk.Bounds.Y + chk.Bounds.Height / 2f));
        at = new Point(x, y);
        return menu;
    }

    /// --render: draw as open (its list showing).
    internal void OpenForRender(bool on) { open = on; Invalidate(); }

    void OpenMenu(bool keyboard)
    {
        if (Items.Count == 0) return;
        Point at;
        PrepareMenu(out at);
        open = true;
        Invalidate();
        menu.Show(this, at);
        if (keyboard)
        {
            var chk = MacUi.CheckedItem(menu);
            if (chk != null) chk.Select();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        PaintSurface(g);
        var r = Shape;
        float rad = r.Height / 2f;                                   // Tahoe: a capsule
        if (KeyboardFocus) MacUi.FocusRing(g, r, rad, S);
        MacUi.Bezel(g, r, rad, S, Pressed || open ? 2 : Hot ? 1 : 0, Color.Empty);
        if (Invalid)
            using (var p = Glass.Capsule(RectangleF.Inflate(r, -0.75f * S, -0.75f * S)))
            using (var pen = new Pen(Theme.Mac.Red, Math.Max(1f, 1.5f * S)))
                g.DrawPath(pen, p);
        var f = MacUi.Body(S);
        var tr = Rectangle.Round(new RectangleF(r.X + TextInset * S, r.Y, r.Width - (TextInset + 8 + 18) * S, r.Height));
        MacUi.Text(g, SelectedItem ?? "", f, tr, Invalid ? Theme.Mac.Red : Theme.Mac.Label,
                   TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        MacUi.UpDown(g, new PointF(r.Right - 14 * S, r.Y + r.Height / 2f), S, Theme.Mac.Label2);
    }

    protected override AccessibleObject CreateAccessibilityInstance() { return new Acc(this); }

    sealed class Acc : ControlAccessibleObject
    {
        readonly MacPopup p;
        public Acc(MacPopup p) : base(p) { this.p = p; }
        public override string Value { get { return p.SelectedItem ?? ""; } set { p.SelectedItem = value; } }
        public override AccessibleRole Role { get { return AccessibleRole.ComboBox; } }
        public override string DefaultAction { get { return "Open"; } }
        public override void DoDefaultAction() { p.OpenMenu(false); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && menu != null) { menu.Dispose(); menu = null; }
        base.Dispose(disposing);
    }
}

// ====================================================================== switch
/// On/Off: a Tahoe switch. Still a CheckBox (Checked, Space toggles, screen readers see a check
/// box). The knob is a white capsule that glides with a spring; while it is held it swells into a
/// clear glass lens that magnifies the track under it (Liquid Glass). No motion when Windows
/// animations are off.
sealed class MacSwitch : CheckBox, IMacScaled, IMacPaint
{
    public const float W = 44, Hh = 24, Inset = 2, KnobW = 26, KnobH = 20;
    float S = 1;
    bool hot, down;
    readonly Spring knob, press;
    readonly Func<float, bool> step;

    public MacSwitch(bool on)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        Text = "";
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        BackColor = Theme.Mac.Group;
        Checked = on;
        knob = new Spring(on ? 1 : 0) { Stiffness = 430, Damping = 34 };      // a touch of overshoot
        press = new Spring(0) { Stiffness = 520, Damping = 36 };
        step = delegate(float dt)
        {
            if (IsDisposed) return false;
            bool a = knob.Step(dt), b = press.Step(dt);
            Invalidate();
            return a || b;
        };
        Size = Preferred;
    }

    public float UiScale { get { return S; } }
    public Size Preferred { get { return new Size(Px(W + 2 * MacUi.Ring), Px(Hh + 2 * MacUi.Ring)); } }
    int Px(float v) { return (int)Math.Round(v * S); }

    /// --render: draw the knob held (glass lens).
    internal void HoldForRender(bool held) { press.Snap(held ? 1 : 0); Invalidate(); }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; Invalidate(); }
    }

    void Animate()
    {
        if (IsHandleCreated && Visible && Theme.AnimationsOnCached) MacAnim.Run(step);
        else { knob.Snap(knob.Target); press.Snap(press.Target); Invalidate(); }
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        if (knob == null) return;
        knob.Target = Checked ? 1 : 0;
        Animate();
    }

    void Hold(bool on) { if (down == on) return; down = on; press.Target = on ? 1 : 0; Animate(); }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Hold(false); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) Hold(true); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Hold(false); }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) Hold(false); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    /// The track (capsule) inside the control.
    RectangleF Track { get { float ring = MacUi.Ring * S; return new RectangleF(ring, ring, Width - 2 * ring, Height - 2 * ring); } }

    /// The knob's centre for position t (0 off .. 1 on).
    internal static float KnobCentre(RectangleF track, float t, float s)
    {
        float kw = KnobW * s, inset = Inset * s, travel = track.Width - 2 * inset - kw;
        return track.X + inset + kw / 2f + travel * t;
    }

    void PaintTrack(Graphics g, RectangleF track, Color col)
    {
        using (var p = Glass.Capsule(track))
        {
            using (var b = new SolidBrush(col)) g.FillPath(b, p);
            // inset: a soft shade along the top inside edge
            var st = g.Save();
            g.SetClip(p, CombineMode.Intersect);
            using (var sh = new LinearGradientBrush(new RectangleF(track.X, track.Y - 1, track.Width, track.Height * 0.5f + 2), Color.FromArgb(50, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
                g.FillRectangle(sh, track.X, track.Y, track.Width, track.Height * 0.5f);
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
        var track = Track;
        float t = knob.Value, tc = Theme.Clamp01(t), p = Theme.Clamp01(press.Value);
        if (Focused && MacUi.Cues(this)) MacUi.FocusRing(g, track, track.Height / 2f, S);
        Color off = hot ? Theme.Mix(Theme.Mac.SwitchOff, Color.White, 0.06f) : Theme.Mac.SwitchOff;
        Color on = hot ? Theme.Mac.BlueHot : Theme.Mac.Blue;
        Color col = Theme.Mix(off, on, tc);
        PaintTrack(g, track, col);

        // knob: a white capsule; held, it swells (a little over the track) and turns to clear glass
        float cx = KnobCentre(track, Math.Max(-0.08f, Math.Min(1.08f, t)), S), cy = track.Y + track.Height / 2f;
        float kw = KnobW * S * (1 + 0.34f * p), kh = KnobH * S * (1 + 0.30f * p);
        var k = new RectangleF(cx - kw / 2f, cy - kh / 2f, kw, kh);
        using (var sh = Glass.Capsule(new RectangleF(k.X - 0.5f * S, k.Y + 0.6f * S, k.Width + 1f * S, k.Height + 1.2f * S)))
        using (var sb = new SolidBrush(Color.FromArgb((int)(36 + 20 * p), 0, 0, 0)))
            g.FillPath(sb, sh);
        using (var kp = Glass.Capsule(k))
        {
            if (p > 0.01f)
            {
                // the lens: the track under the knob, magnified about its centre
                var st = g.Save();
                g.SetClip(kp, CombineMode.Intersect);
                float m = 1 + 0.22f * p;
                g.TranslateTransform(cx, cy);
                g.ScaleTransform(m, m);
                g.TranslateTransform(-cx, -cy);
                if (!MacUi.PaintUnder(this, g, 0, 0))
                    using (var bb = new SolidBrush(BackColor)) g.FillRectangle(bb, track.X - 4 * S, track.Y - 4 * S, track.Width + 8 * S, track.Height + 8 * S);
                PaintTrack(g, track, col);
                g.Restore(st);
            }
            int solidA = (int)Math.Round(255 * (1 - p));
            if (solidA > 0) using (var b = new SolidBrush(Color.FromArgb(solidA, 255, 255, 255))) g.FillPath(b, kp);
            if (p > 0.01f)
            {
                using (var b = new SolidBrush(Color.FromArgb((int)(34 * p), 255, 255, 255))) g.FillPath(b, kp);
                MacUi.Rim(g, k, kh / 2f, S, 1.9f * p);
            }
        }
    }
}
// ====================================================================== push button
/// macOS push button: rounded, Control fill (hover ControlHot); the primary one is Blue with white text.
sealed class MacButton : Button, IMacScaled, IMacPaint
{
    float S = 1;
    bool hot, down;
    readonly bool primary;
    readonly float minW, shapeH;

    public MacButton(string text, bool primary, float minWidth, float height)
    {
        this.primary = primary;
        minW = minWidth;
        shapeH = height;
        Text = text;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        BackColor = Theme.Mac.Group;
        AccessibleName = text;
        Size = Preferred;
    }

    public float UiScale { get { return S; } }
    int Px(float v) { return (int)Math.Round(v * S); }

    public Size Preferred
    {
        get
        {
            int tw = MacUi.Measure(Text, MacUi.Font(13, primary ? 600 : 500, S)).Width;
            int w = Math.Max(Px(minW), tw + Px(32));
            return new Size(w + Px(2 * MacUi.Ring), Px(shapeH + 2 * MacUi.Ring));
        }
    }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    /// --render: draw as hovered.
    internal void HotForRender(bool on) { hot = on; Invalidate(); }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        MacUi.PaintBehind(this, g);
        Theme.Smooth(g);
        float ring = MacUi.Ring * S;
        var r = new RectangleF(ring, ring, Width - 2 * ring, Height - 2 * ring);
        float rad = r.Height / 2f;                                   // Tahoe: push buttons are capsules
        if (Focused && MacUi.Cues(this)) MacUi.FocusRing(g, r, rad, S);
        MacUi.Bezel(g, r, rad, S, down ? 2 : hot ? 1 : 0, primary ? Theme.Mac.Blue : Color.Empty);
        MacUi.Text(g, Text, MacUi.Font(13, primary ? 600 : 500, S), Rectangle.Round(r), primary ? Color.White : Theme.Mac.Label,
                   TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

// ====================================================================== save-changes sheet
enum MacSheetChoice { Save, DontSave, Cancel }

/// The "Do you want to save the changes you made?" sheet, in Liquid Glass: a small modal over its
/// window whose surface is regular glass made from a snapshot of what is behind it (taken while it
/// is still hidden), rounded by Windows 11. App icon on the left, the question in bold, the
/// explanation in grey; Don't Save on the left, Cancel and Save (blue) on the right, all capsules.
/// Return / Enter = Save (whatever has focus, like macOS), Esc = Cancel, Ctrl+D = Don't Save.
/// The glass is never clearer than an alert needs to stay readable, whatever the glass level.
sealed class MacSheet : Form, IMacCues, IMacBackdrop
{
    const float W = 420, Pad = 22, IconSz = 56, Gap = 16, ButtonGap = 10, Corner = 8;
    readonly float S;
    readonly string title, info;
    readonly MacButton dontSave, cancel, save;
    readonly Font uiFont = Fonts.UiPt(9.75f, 400);
    Rectangle iconRect, titleRect, infoRect;
    Bitmap icon;
    bool cues;
    GlassSource src;           // what is behind the sheet (screen, or a picture for --render)
    Bitmap under;              // src cut to the sheet's bounds
    Rectangle underAt;
    float lum = 0.2f;

    public MacSheetChoice Choice = MacSheetChoice.Cancel;

    public MacSheet(string title, string info, float scale)
    {
        S = Math.Max(0.5f, scale);
        this.title = title;
        this.info = info;
        Text = title;                                  // never shown; screen readers / Alt+Tab
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;            // built at the owner's scale directly
        MinimizeBox = MaximizeBox = false;
        KeyPreview = true;
        BackColor = Theme.Mac.Group;
        ForeColor = Theme.Mac.Label;
        Font = uiFont;
        AccessibleRole = AccessibleRole.Dialog;
        AccessibleName = title;
        AccessibleDescription = info;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        dontSave = Btn("Don't Save", false, MacSheetChoice.DontSave);
        cancel = Btn("Cancel", false, MacSheetChoice.Cancel);
        save = Btn("Save", true, MacSheetChoice.Save);
        dontSave.TabIndex = 2; cancel.TabIndex = 1; save.TabIndex = 0;
        AcceptButton = save;
        CancelButton = cancel;
        Arrange();
        ActiveControl = save;
        Glass.Changed += OnGlass;
    }

    int Px(float v) { return (int)Math.Round(v * S); }

    MacButton Btn(string text, bool primary, MacSheetChoice choice)
    {
        var b = new MacButton(text, primary, 84, MacUi.H);
        MacUi.Adopt(b, S);
        b.BackColor = BackColor;
        b.Click += delegate { Choice = choice; DialogResult = choice == MacSheetChoice.Cancel ? DialogResult.Cancel : DialogResult.OK; };
        Controls.Add(b);
        return b;
    }

    public bool KeyboardCues { get { return cues; } }
    public bool WindowActive { get { return true; } }

    void Arrange()
    {
        int w = Px(W), pad = Px(Pad), ring = Px(MacUi.Ring);
        iconRect = new Rectangle(pad, pad, Px(IconSz), Px(IconSz));
        int tx = iconRect.Right + Px(Gap), tw = w - tx - pad;
        int th = MacUi.WrapHeight(title, TitleFont, tw), ih = MacUi.WrapHeight(info, InfoFont, tw);
        titleRect = new Rectangle(tx, pad + Px(3), tw, th);
        infoRect = new Rectangle(tx, titleRect.Bottom + Px(5), tw, ih);
        int shapeTop = Math.Max(iconRect.Bottom, infoRect.Bottom) + Px(20);
        // Save at the right edge, Cancel left of it; Don't Save under the text's left edge
        Size ss = save.Preferred, cs = cancel.Preferred, ds = dontSave.Preferred;
        save.SetBounds(w - pad + ring - ss.Width, shapeTop - ring, ss.Width, ss.Height);
        cancel.SetBounds(save.Left + 2 * ring - Px(ButtonGap) - cs.Width, shapeTop - ring, cs.Width, cs.Height);
        dontSave.SetBounds(tx - ring, shapeTop - ring, ds.Width, ds.Height);
        ClientSize = new Size(w, shapeTop + Px(MacUi.H) + pad);
    }

    Font TitleFont { get { return MacUi.Font(13, 700, S); } }
    Font InfoFont { get { return MacUi.Font(12, 400, S); } }

    // ------------------------------------------------------------------ glass
    /// Snapshots the screen behind where the sheet will open. Call while it is hidden.
    public void CaptureGlass()
    {
        DropGlass();
        if (MacUi.Solid) return;
        var area = Rectangle.Inflate(Bounds, Px(40), Px(40));
        src = GlassSource.FromScreen(area, 26f * S);
    }

    /// --render: the glass from a picture standing in for the screen (the sheet keeps it).
    internal void UseGlass(GlassSource source) { DropGlass(); src = source; }

    void DropGlass()
    {
        if (under != null) { LiquidEngine.Release(under); under.Dispose(); under = null; }
        if (src != null) { src.Dispose(); src = null; }
    }

    Bitmap Under()
    {
        if (src == null) return null;
        var at = Bounds;
        if (under == null || at != underAt)
        {
            if (under != null) { LiquidEngine.Release(under); under.Dispose(); }
            under = src.Under(at);
            underAt = at;
            lum = src.Lum(at);
        }
        return under;
    }

    void OnGlass()
    {
        if (InvokeRequired) { try { BeginInvoke((Action)OnGlass); } catch (InvalidOperationException) { } catch (Exception fx) { Fault.Note("control glass change", fx); } return; }   // (closing: no handle left to post to)
        Invalidate(true);
    }

    /// The sheet's glass at (0, 0) in g: regular Liquid Glass over what is behind it.
    void PaintGlass(Graphics g)
    {
        using (var path = Glass.Squircle(new RectangleF(0, 0, Width, Height), Corner * S))
        {
            var bd = Under();
            float ta = Glass.TintAlpha(lum);
            var o = new LiquidOptions { TintScale = ta > 0.01f ? Math.Max(1f, 0.74f / ta) : 1f, Tint = Color.FromArgb(30, 30, 33), Bezel = 16 };
            MacUi.Liquid(g, path, bd, lum, S, o);
        }
    }

    public void PaintBackdrop(Graphics g, Point at)
    {
        g.TranslateTransform(-at.X, -at.Y);
        using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, 0, 0, Width, Height);
        PaintGlass(g);
    }

    /// Where the sheet goes over owner: centred on its content area (where it is restored to, if it is
    /// minimised: a minimised window's client sits far off-screen), kept inside that monitor's work area.
    internal static Point PlaceOver(Form owner, Size sheet)
    {
        Rectangle o;
        if (owner.WindowState == FormWindowState.Minimized || !owner.IsHandleCreated) o = owner.WindowState == FormWindowState.Normal ? owner.Bounds : owner.RestoreBounds;
        else o = owner.RectangleToScreen(owner.ClientRectangle);
        var p = new Point(o.X + (o.Width - sheet.Width) / 2, o.Y + (o.Height - sheet.Height) / 2);
        try
        {
            var work = Screen.FromRectangle(o).WorkingArea;      // nearest monitor, even for a rect off every screen
            p.X = Math.Max(work.X, Math.Min(work.Right - sheet.Width, p.X));
            p.Y = Math.Max(work.Y, Math.Min(work.Bottom - sheet.Height, p.Y));
        }
        catch (Exception fx) { Fault.Note("sheet placement", fx); }
        return p;
    }

    /// Centred over owner's content area, kept on its screen.
    public void CentreOver(Form owner) { Location = PlaceOver(owner, Size); }

    /// The save-changes sheet at that scale.
    public static MacSheet ForSave(float scale)
    {
        return new MacSheet("Do you want to save the changes you made?", "Your changes will be lost if you don't save them.", scale);
    }

    /// Shows the sheet over owner and waits for the answer (Cancel if it is closed any other way). A
    /// minimised owner is restored first (Alt+F4 / the taskbar's Close / the tray while minimised),
    /// so the question shows over the window it is about.
    public MacSheetChoice Ask(Form owner)
    {
        if (owner.WindowState == FormWindowState.Minimized)
        {
            owner.WindowState = FormWindowState.Normal;
            owner.Update();
        }
        CentreOver(owner);
        CaptureGlass();
        ShowDialog(owner);
        return Choice;
    }

    /// Answers from code (the app is exiting while the sheet is up): closes it with that choice.
    public void Answer(MacSheetChoice choice)
    {
        Choice = choice;
        if (IsHandleCreated && Visible) DialogResult = choice == MacSheetChoice.Cancel ? DialogResult.Cancel : DialogResult.OK;
    }

    /// Asks over owner; Cancel if the sheet is closed any other way.
    public static MacSheetChoice AskSave(Form owner)
    {
        using (var sh = ForSave(owner.DeviceDpi / 96f)) return sh.Ask(owner);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000;               // CS_DROPSHADOW (Windows 11 rounds it with the window)
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        MacChrome.SetAttr(Handle, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, 1);
        MacChrome.SetAttr(Handle, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, 2 /*DWMWCP_ROUND*/);
        MacChrome.SetAttr(Handle, 34 /*DWMWA_BORDER_COLOR*/, 84 | (84 << 8) | (90 << 16));   // glass edge catching light
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys k = keyData & Keys.KeyCode;
        if (!cues && (msg.Msg == 0x0100 || msg.Msg == 0x0104) && (k == Keys.Tab || k == Keys.Left || k == Keys.Right))
        {
            cues = true;
            Invalidate(true);
        }
        if (keyData == Keys.Enter || keyData == Keys.Return) { save.PerformClick(); return true; }   // macOS: Return = the blue button
        if (keyData == (Keys.Control | Keys.D)) { dontSave.PerformClick(); return true; }            // ⌘D
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);
        Theme.Smooth(g);
        PaintGlass(g);
        if (icon == null)
        {
            try { icon = GripLogo.At(Math.Max(16, iconRect.Width)); }
            catch (Exception) { icon = null; }
        }
        if (icon != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(icon, iconRect);
        }
        MacUi.Text(g, title, TitleFont, titleRect, Color.White, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        MacUi.Text(g, info, InfoFont, infoRect, Color.FromArgb(178, 178, 184), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        if (Environment.OSVersion.Version.Build < 22000)   // no DWM edge before Windows 11: a faint hairline
            using (var p = new Pen(Color.FromArgb(60, 255, 255, 255))) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Glass.Changed -= OnGlass;
        base.Dispose(disposing);
        if (disposing)
        {
            uiFont.Dispose();
            if (icon != null) { icon.Dispose(); icon = null; }
            DropGlass();
        }
    }
}
// ====================================================================== remove button
/// A small circular remove button: a quiet × on a glass disc that turns red (destructive) on hover.
sealed class MacRemoveButton : Button, IMacScaled, IMacPaint
{
    const float D = 20;
    float S = 1;
    bool hot, down;

    public MacRemoveButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        BackColor = Theme.Mac.Group;
        Text = "";
        Size = Preferred;
    }

    public float UiScale { get { return S; } }
    public Size Preferred { get { int v = (int)Math.Round((D + 2 * MacUi.Ring) * S); return new Size(v, v); } }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        float f = MacUi.Factor(factor);
        if (f > 0 && Math.Abs(f - 1) > 0.0001f) { S *= f; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaint(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (MacAlpha.Paint(this, e)) return;
        var g = e.Graphics;
        MacUi.PaintBehind(this, g);
        Theme.Smooth(g);
        float d = D * S;
        var r = new RectangleF((Width - d) / 2f, (Height - d) / 2f, d, d);
        if (Focused && MacUi.Cues(this)) MacUi.FocusRing(g, r, d / 2f, S);
        bool lit = hot || down || (Focused && MacUi.Cues(this));
        // a small glass disc; red (destructive) under the pointer or with keyboard focus
        MacUi.Bezel(g, r, d / 2f, S, down ? 2 : 0, lit ? Theme.Mac.Red : Color.Empty);
        float a = 3.2f * S, cx = r.X + d / 2f, cy = r.Y + d / 2f;
        using (var pen = new Pen(lit ? Color.White : Theme.Mac.Label2, 1.6f * S))
        {
            pen.StartCap = pen.EndCap = LineCap.Round;
            g.DrawLine(pen, cx - a, cy - a, cx + a, cy + a);
            g.DrawLine(pen, cx - a, cy + a, cx + a, cy - a);
        }
    }
}
