// Grip GPU glass - the petal keyboard as a GpuFrame + ink.
// The glass that PetalArt builds with Glass.Liquid on the CPU (disc, side panels, text field, resting
// petals, the clear selection lenses, their shadows) becomes shapes for shapes.hlsl; everything that is
// text or a symbol is still drawn by PetalArt's own GDI+ code, into two transparent ink layers:
//   base - what sits on the glass: letters at rest, panel rows, the text field, hints, the listening glow
//   lens - what a selection lens shows: the same letters already magnified (all of them, so a lens that
//          pops never needs new ink), and the hub's glyphs
// So layout, fonts, the echo field, hints and the listening look are the CPU keyboard's, pixel for pixel;
// only the material is new. The CPU path (PetalArt.Draw) is untouched and still used for gpu = off,
// Reduce Transparency, and when the GPU is not ready.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

static partial class PetalArt
{
    // ---------------------------------------------------------------- pure mapping (self-tested)
    /// Where a press blooms: the middle of what was just typed, the letter's own spot in the picked
    /// petal's diamond (the hub if the character is not one of its four). Window pixels at scale k.
    public static PointF PressPoint(KbView v, string typed, float k)
    {
        float cx = CX * k, cy = CY * k;
        // not one of the picked petal's four (space, delete, enter...): the hub, where the stick rests
        if (v.Petal < 0 || v.Petal > 7 || string.IsNullOrEmpty(typed)) return new PointF(cx, cy);
        var mid = PetalMid(cx, cy, v.Petal, k);
        float d = LetterD * k;
        for (int f = 0; f < 4; f++)
            if (string.Equals(KbLayout.PetalChar(v.Petal, f, v.Numbers, v.Caps), typed, StringComparison.OrdinalIgnoreCase))
                return f == 0 ? new PointF(mid.X, mid.Y - d) : f == 1 ? new PointF(mid.X + d, mid.Y) : f == 2 ? new PointF(mid.X, mid.Y + d) : new PointF(mid.X - d, mid.Y);
        return new PointF(cx, cy);
    }

    /// The middle of petal p's face (window pixels at scale k): where its four letters sit around.
    public static PointF PetalCentre(int p, float k) { return PetalMid(CX * k, CY * k, p, k); }

    /// The direction the keyboard's active light comes from (radians, screen coordinates): from the
    /// picked petal's side, so the glass answers the stick; the resting top-left light otherwise.
    public static double LightFor(KbView v)
    {
        if (v.Petal >= 0 && v.Petal <= 7)
        {
            // the resting light leans towards the picked petal (never from below: it stays within ~40 degrees)
            double a = (-90 + v.Petal * 45) * Math.PI / 180;
            return Math.Atan2(Math.Sin(GpuFrame.RestLight) + 0.55 * Math.Sin(a), Math.Cos(GpuFrame.RestLight) + 0.55 * Math.Cos(a));
        }
        return GpuFrame.RestLight;
    }

    /// The picked petal's lens at pop t: the resting petal scaled 1 + PickGrow t about its own middle
    /// and nudged PickNudge t outward (FocusMatrix), as a sector again.
    public static GpuShape PickSector(int p, float t, float k) { return PickSector(p, t, k, 0, 1, 0); }

    /// Round 7: the same, jiggling - nudged `nudge` px further out, `grow` x larger and turned `turn`
    /// radians about its own middle (the picked petal's water, KbGpu).
    public static GpuShape PickSector(int p, float t, float k, float nudge, float grow, float turn)
    {
        double a = (-90 + p * 45) * Math.PI / 180;
        float s = (1 + PickGrow * t) * grow, mr = (Ri + Ro) / 2 * k, shift = mr * (1 - s) + PickNudge * k * t + nudge;
        float cx = CX * k + (float)Math.Cos(a) * shift, cy = CY * k + (float)Math.Sin(a) * shift;
        if (turn != 0)
        {
            // turned about the petal's middle: the middle stays, the ring's centre swings round it
            float mx = CX * k + (float)Math.Cos(a) * (shift + mr * s), my = CY * k + (float)Math.Sin(a) * (shift + mr * s);
            a += turn;
            cx = mx - (float)Math.Cos(a) * mr * s; cy = my - (float)Math.Sin(a) * mr * s;
        }
        return GpuShape.SectorOf(cx, cy, Ro * k * s, Ri * k * s, Rr * k * s, a, Math.PI / 8, Off * k * s);
    }

    // ---------------------------------------------------------------- the glass
    /// Fills f with the keyboard's shapes. pop: the petals' pop springs; hub / listen: 0..1;
    /// press: 0..1 (a key just typed: the lens dips and light blooms at f.Bloom*, set by the caller).
    public static void GpuShapes(GpuFrame f, KbView v, float[] pop, float k, float hub, float listen, float press)
    {
        GpuShapes(f, v, pop, k, hub, listen, press, null);
    }

    /// pick: the picked petal's water (round 7: it keeps jiggling; null = still).
    public static void GpuShapes(GpuFrame f, KbView v, float[] pop, float k, float hub, float listen, float press, KbJiggle pick)
    {
        f.Clear();
        List<Row> left, right;
        Rows(v, out left, out right);
        var lr = PanelRect(false, left.Count, k);
        var rr = PanelRect(true, right.Count, k);
        var fr = FieldRect(k);
        float rest = RestFill.A / 255f * 0.6f * (1 - (1 - FaceDim) * listen);      // resting petals: slots in the glass, a notch quieter than the lens
        Color restC = Color.FromArgb(RestFill.R, RestFill.G, RestFill.B);
        float dip = -1.2f * press;                                       // a press squeezes the lens for a moment (about 5 %)

        var disc = GpuShape.Circle(CX * k, CY * k, R * k).Glass(DiscGlass.Bezel * k, DiscGlass.Refract * k);
        disc.Role = 1;                                                    // the disc answers the stick's light
        f.Base(disc);
        f.Base(GpuShape.Squircled(lr, PanelRadius * k).Glass(14 * k, 10 * k));
        f.Base(GpuShape.Squircled(rr, PanelRadius * k).Glass(14 * k, 10 * k));
        f.Base(GpuShape.Capsule(fr).Glass(FieldGlass.Bezel * k, FieldGlass.Refract * k));

        for (int p = 0; p < 8; p++)
            f.Fill(GpuShape.SectorOf(CX * k, CY * k, Ro * k, Ri * k, Rr * k, (-90 + p * 45) * Math.PI / 180, Math.PI / 8, Off * k).Glass(5 * k, 3 * k).Tinted(restC, rest));
        var well = GpuShape.Circle(CX * k, CY * k, HubR * k).Glass(4 * k, 2 * k);
        well.Strength = 0.05f;
        f.Fill(well);
        // picks: the settling ones and the current one (each a clear lens lifting out of the disc)
        for (int p = 0; p < 8; p++)
        {
            if (pop[p] <= 0.004f) continue;
            float t = Math.Min(1.1f, pop[p]);
            bool jig = pick != null && p == v.Petal;
            var lens = (jig ? PickSector(p, t, k, pick.Nudge, pick.Grow, pick.Turn) : PickSector(p, t, k)).Glass(9 * k, 8 * k);
            lens.Presence = Math.Min(1, 6 * Math.Min(1, t));
            lens.Magnify = Magnify; lens.Strength = 0.18f; lens.Role = 1;
            lens.Lift = p == v.Petal ? dip : 0;
            if (jig)
            {
                lens.Wobble = pick.Wobble; lens.WobblePhase = pick.Phase;
                lens.Profile = 1;                                         // its ink follows the jiggle (Frame.LensInk*)
            }
            f.Lens(lens);
        }
        if (hub > 0.01f)
        {
            var lens = GpuShape.Circle(CX * k, CY * k, (HubR + (HubOnR - HubR) * hub) * k).Glass(9 * k, 8 * k);
            lens.Presence = Math.Min(1, 4 * hub);
            lens.Magnify = Magnify; lens.Strength = 0.18f; lens.Role = 1; lens.Lift = v.Petal < 0 ? dip : 0;
            f.Lens(lens);
        }
    }

    // the side panels' rows for this view, kept until what they show changes (no lists per frame)
    static List<Row> rowsL, rowsR;
    static bool rowsNumbers;
    static string rowsClose, rowsTalk;
    static void Rows(KbView v, out List<Row> left, out List<Row> right)
    {
        if (rowsL == null || rowsNumbers != v.Numbers || rowsClose != v.Close || rowsTalk != v.Talk)
        {
            rowsL = LeftRows(v); rowsR = RightRows(v);
            rowsNumbers = v.Numbers; rowsClose = v.Close; rowsTalk = v.Talk;
        }
        left = rowsL; right = rowsR;
    }

    // ---------------------------------------------------------------- the ink
    /// The part of the window the lens ink covers.
    public static Rectangle InkLensRect(float k)
    {
        RectangleF r = MainRect(k);
        r.Inflate(4 * k, 4 * k);
        return Rectangle.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top), (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));
    }

    /// Base ink into g (a transparent, window-sized surface).
    public static void DrawInk(Graphics g, KbView v, float k, PetalFx fx, float hub, float listen)
    {
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.InterpolationMode = InterpolationMode.Bilinear;
        float cx = CX * k, cy = CY * k;
        if (listen > 0.01f) DrawGlow(g, v, k, listen, fx.Time);
        var left = LeftRows(v);
        var right = RightRows(v);
        PanelInk(g, PanelRect(false, left.Count, k), left, k);
        PanelInk(g, PanelRect(true, right.Count, k), right, k);
        int faceA = A(255 * (1 - (1 - FaceDim) * listen));
        using (var sf = Centred())
        using (var b = new SolidBrush(Color.FromArgb(faceA, 255, 255, 255)))
            for (int p = 0; p < 8; p++) PetalLetters(g, v, p, cx, cy, k, b, sf);
        if (listen > 0.01f) Waveform(g, cx, cy, k, fx.Time, listen * (1 - hub), 1f);
        else if (fx.Hints > 0.01f && hub < 0.99f)
        {
            // first use / hesitation: which face button is which
            string[] names = { "Y", "B", "A", "X" };
            PointF[] at = { new PointF(cx, cy - 30 * k), new PointF(cx + 30 * k, cy), new PointF(cx, cy + 30 * k), new PointF(cx - 30 * k, cy) };
            float a = fx.Hints * (1 - hub);
            for (int i = 0; i < 4; i++) DrawSymbol(g, "circle", names[i], at[i].X, at[i].Y, k, 0.82f * a);
        }
        DrawField(g, v, listen, fx, k);
    }

    /// Lens ink into g (a transparent surface covering InkLensRect, whose top-left is `at`).
    public static void DrawInkLens(Graphics g, KbView v, float k, Rectangle at)
    {
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.TranslateTransform(-at.X, -at.Y);
        float cx = CX * k, cy = CY * k;
        using (var sf = Centred())
            for (int p = 0; p < 8; p++)
            {
                var st = g.Save();
                using (var m = FocusMatrix(cx, cy, p, 1, k)) g.MultiplyTransform(m);
                var mid = PetalMid(cx, cy, p, k);
                g.TranslateTransform(mid.X, mid.Y);
                g.ScaleTransform(PickLetters, PickLetters);
                g.TranslateTransform(-mid.X, -mid.Y);
                PetalLetters(g, v, p, cx, cy, k, Brushes.White, sf);
                g.Restore(st);
            }
        // the hub lens (stick centred): what Y / B / A / X do
        float o = 32 * k;
        Glyph(g, v.Caps ? "shiftlock" : "shift", cx, cy - o, 28 * k, Color.White);
        Glyph(g, "dismiss", cx + o, cy, 28 * k, Color.White);
        Glyph(g, "space", cx, cy + o, 28 * k, Color.White);
        Glyph(g, "delete", cx - o, cy, 28 * k, Color.White);
        g.ResetTransform();
    }

    // a side panel's rows without its glass (Panel draws both)
    static void PanelInk(Graphics g, RectangleF r, List<Row> rows, float k)
    {
        var word = Fonts.Art(20 * k, 500, false);
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            for (int i = 0; i < rows.Count; i++)
            {
                float cy = r.Y + (Pad + RowH / 2 + i * (RowH + RowGap)) * k, ix = r.X + (Pad + 17) * k;
                DrawSymbol(g, rows[i].Kind, rows[i].Label, ix, cy, k, 0.78f);
                g.DrawString(rows[i].Word, word, Brushes.White, new RectangleF(ix + 29 * k, cy - 20 * k, r.Right - ix - 29 * k, 40 * k), sf);
            }
    }
}

/// One keyboard's GPU state: its frame, its two ink surfaces (redrawn only when what they show changes),
/// the press bloom and the active light. Used by the live overlay and by the offscreen previews / tests.
/// The picked petal's jiggle this frame (round 7): px further out, x size, turn (radians), outline wobble.
sealed class KbJiggle
{
    public float Nudge, Grow = 1, Turn, Wobble, Phase;
}

sealed class KbGpu : IDisposable
{
    public readonly GpuFrame Frame = new GpuFrame();
    // round 7: each petal's water (GlassValues.Keyboard); the picked one swells, keeps jiggling, and its
    // letters move with it
    public readonly GlassWob[] Wob = new GlassWob[8];
    readonly KbJiggle jiggle = new KbJiggle();
    int jigSel = -1;
    float held;

    public KbGpu() { for (int i = 0; i < 8; i++) Wob[i] = new GlassWob(211 + i * 13); }
    public Bitmap InkBase, InkLens;
    public Rectangle LensAt;
    /// Set when Update redrew a layer (the overlay uploads it, then clears the flag).
    public bool BaseDirty, LensDirty;
    // what each layer was last drawn for (compared field by field: no key strings per frame)
    struct Ink
    {
        public bool Drawn, Numbers, Caps, Moving;
        public int W, H, Caret, Listen, Hints;
        public float K;
        public double Time;
        public string Echo, Close, Talk;
        public Rectangle At;
        public bool Same(ref Ink o)
        {
            return Drawn && o.Drawn && W == o.W && H == o.H && K == o.K && Numbers == o.Numbers && Caps == o.Caps
                && Moving == o.Moving && Caret == o.Caret && Listen == o.Listen && Hints == o.Hints && Time == o.Time
                && Echo == o.Echo && Close == o.Close && Talk == o.Talk && At == o.At;
        }
    }
    Ink baseInk, lensInk;
    /// Ink redraws so far (self-test: a popping petal redraws none).
    public int BaseDraws, LensDraws;

    // a press: light blooming from the key just typed, fading in ~0.3 s
    public float PressX, PressY, Press;
    // the active light, eased as a direction (no wrap-around jumps)
    float lightX = (float)Math.Cos(GpuFrame.RestLight), lightY = (float)Math.Sin(GpuFrame.RestLight);

    /// A character was typed (or an action taken): bloom from p.
    public void PressAt(PointF p) { PressX = p.X; PressY = p.Y; Press = 1; }

    /// Steps the press and the light; true while either still moves.
    public bool Step(KbView v, float dt)
    {
        bool moving = StepWater(v, dt);
        if (Press > 0)
        {
            Press = Press < 0.02f ? 0 : Press * (float)Math.Exp(-dt / 0.11);
            moving = true;
        }
        double want = PetalArt.LightFor(v);
        float tx = (float)Math.Cos(want), ty = (float)Math.Sin(want), e = 1 - (float)Math.Exp(-dt / 0.09);
        if (Math.Abs(tx - lightX) + Math.Abs(ty - lightY) > 0.002f) { lightX += (tx - lightX) * e; lightY += (ty - lightY) * e; moving = true; }
        else { lightX = tx; lightY = ty; }
        return moving;
    }

    /// Snaps the light to where it belongs (on open).
    public void Settle(KbView v)
    {
        double want = PetalArt.LightFor(v);
        lightX = (float)Math.Cos(want); lightY = (float)Math.Sin(want);
        Press = 0;
        for (int i = 0; i < 8; i++) Wob[i].Reset();
        jigSel = -1;
        held = 0;
    }

    static int Picked(KbView v) { return v.Petal >= 0 && v.Petal <= 7 && !v.Listening && !v.Moving ? v.Petal : -1; }

    /// The petals' water: a new pick is touched (the one let go wobbles as it settles), a held pick is
    /// touched again every beat. True while anything moves (a held pick always does).
    bool StepWater(KbView v, float dt)
    {
        var g = GlassValues.Keyboard;
        int want = Picked(v);
        if (want != jigSel)
        {
            if (want >= 0) Wob[want].Kick(g, 4.5f, 0.9f);
            if (jigSel >= 0) Wob[jigSel].Kick(g, 1.6f, 0.3f);
            jigSel = want;
            held = 0;
        }
        if (jigSel >= 0)
        {
            held += dt;
            float beat = GlassSet.Lerp(0.55f, 1.0f, g.Visc);
            if (held > beat) { held -= beat; Wob[jigSel].Kick(g, 2.2f, 0.4f); }
        }
        int n = Math.Max(1, (int)Math.Ceiling(dt / 0.008f));
        float h = dt / n;
        bool moving = jigSel >= 0;
        for (int i = 0; i < 8; i++)
        {
            for (int j = 0; j < n; j++) Wob[i].Step(g, h);
            moving |= Wob[i].Moving;
        }
        return moving;
    }

    /// The picked petal's jiggle for this frame (null = none), and the lens ink moved to match.
    KbJiggle Jiggle(KbView v, float k, GpuFrame f)
    {
        var g = GlassValues.Keyboard;
        f.LensGlint = g.Glint;
        f.LensInkDx = f.LensInkDy = 0; f.LensInkScale = 1; f.LensInkTurn = 0;
        int p = Picked(v);
        if (p < 0) return null;
        var w = Wob[p];
        const float deg = (float)(Math.PI / 180);
        var j = jiggle;
        j.Turn = Math.Max(-6, Math.Min(6, w.X * 1.1f)) * deg;
        j.Nudge = Math.Max(-6, Math.Min(6, w.X * 0.8f)) * k;
        j.Grow = Math.Max(0.8f, Math.Min(1.3f, 1 + 0.7f * w.S));
        j.Wobble = w.X * k * 0.5f;
        j.Phase = w.Phase;
        // the letters ride along: turned and scaled about the lens's middle, moved out with it
        double a = (-90 + p * 45) * Math.PI / 180;
        float nx = (float)Math.Cos(a) * j.Nudge * j.Grow, ny = (float)Math.Sin(a) * j.Nudge * j.Grow;
        float c = (float)Math.Cos(j.Turn), s = (float)Math.Sin(j.Turn);
        f.LensInkDx = c * nx - s * ny; f.LensInkDy = s * nx + c * ny;
        f.LensInkScale = j.Grow; f.LensInkTurn = j.Turn;
        return j;
    }

    /// The frame and (if they changed) the ink for this state. opacity / materialise: the open / close
    /// fade (0..1); rise: logical px below its spot.
    public void Update(KbView v, float[] pop, int w, int h, float k, PetalFx fx, float opacity, float materialise)
    {
        float listen = fx.Listen >= 0 ? Math.Min(1, fx.Listen) : (v.Listening ? 1 : 0);
        float hub = fx.Hub >= 0 ? Math.Min(1, fx.Hub) : (v.Petal < 0 && !v.Listening ? 1 : 0);
        var f = Frame;
        PetalArt.GpuShapes(f, v, pop, k, hub, listen, Press, Jiggle(v, k, f));
        f.K = k;
        f.Opacity = opacity;
        f.Materialise = materialise;
        f.Scale = 0.96f + 0.04f * materialise;
        f.Rise = fx.Rise * k;
        f.AnchorX = w / 2f; f.AnchorY = h / 2f;
        f.LightAngle = (float)Math.Atan2(lightY, lightX);
        f.LightIntensity = 1.15f;
        f.BloomX = PressX; f.BloomY = PressY; f.BloomRadius = 30 * k; f.BloomAmount = Press * 0.9f;
        f.InkBase = true; f.InkLens = true;
        f.InkHalo = 0.55f;
        f.Solid = v.Moving;                                   // dragging: the snapshot is stale, plain glass until the drop

        // base ink: everything it shows. Listening: the glow, the waveform and the dots move, so it is
        // drawn again every frame; a popping petal draws none.
        int lq = (int)Math.Round(listen * 60);
        var want = new Ink { Drawn = true, W = w, H = h, K = k, Numbers = v.Numbers, Caps = v.Caps, Moving = v.Moving,
                             Echo = v.Echo, Close = v.Close, Talk = v.Talk, Caret = (int)Math.Round(fx.Caret * 20), Listen = lq };
        if (listen > 0.01f) want.Time = fx.Time;
        want.Hints = fx.Hints > 0.01f ? (int)Math.Round(fx.Hints * (1 - hub) * 40) : 0;
        if (InkBase == null || InkBase.Width != w || InkBase.Height != h) { if (InkBase != null) InkBase.Dispose(); InkBase = new Bitmap(w, h, PixelFormat.Format32bppPArgb); baseInk.Drawn = false; }
        if (!want.Same(ref baseInk))
        {
            baseInk = want;
            using (var g = Graphics.FromImage(InkBase)) PetalArt.DrawInk(g, v, k, fx, hub, listen);
            BaseDirty = true;
            BaseDraws++;
        }
        var at = PetalArt.InkLensRect(k);
        var lw = new Ink { Drawn = true, K = k, Numbers = v.Numbers, Caps = v.Caps, At = at };
        if (InkLens == null || InkLens.Width != at.Width || InkLens.Height != at.Height) { if (InkLens != null) InkLens.Dispose(); InkLens = new Bitmap(at.Width, at.Height, PixelFormat.Format32bppPArgb); lensInk.Drawn = false; }
        if (!lw.Same(ref lensInk))
        {
            lensInk = lw;
            LensAt = at;
            using (var g = Graphics.FromImage(InkLens)) PetalArt.DrawInkLens(g, v, k, at);
            LensDirty = true;
            LensDraws++;
        }
    }

    GpuOverlay sentTo;

    /// Hands a dirty layer to the overlay (no copy on our side: the bitmap's own pixels). A link that
    /// has not had this keyboard's ink yet (a new one after a failure or a switch of engine) gets all of it.
    public void Upload(GpuOverlay ov)
    {
        if (!ReferenceEquals(ov, sentTo))
        {
            sentTo = ov;
            if (InkBase != null && baseInk.Drawn) BaseDirty = true;
            if (InkLens != null && lensInk.Drawn) LensDirty = true;
        }
        if (BaseDirty)
        {
            var d = InkBase.LockBits(new Rectangle(0, 0, InkBase.Width, InkBase.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { ov.SetInk(d.Scan0, d.Stride, InkBase.Width, InkBase.Height); } finally { InkBase.UnlockBits(d); }
            BaseDirty = false;
        }
        if (LensDirty)
        {
            var d = InkLens.LockBits(new Rectangle(0, 0, InkLens.Width, InkLens.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { ov.SetInkLens(d.Scan0, d.Stride, LensAt); } finally { InkLens.UnlockBits(d); }
            LensDirty = false;
        }
    }

    /// The whole keyboard as a picture, offscreen (previews, tests): backdrop = w x h BGRA pixels of
    /// what is behind it, or null for solid glass. Null when the GPU is not available.
    public static Bitmap Render(KbView v, float[] pop, int w, int h, float k, PetalFx fx, int[] backdrop, float press, string typed)
    {
        using (var kb = new KbGpu())
        {
            var f = fx ?? new PetalFx();
            kb.Settle(v);
            if (press > 0) { kb.PressAt(PetalArt.PressPoint(v, typed, k)); kb.Press = press; }
            kb.Update(v, pop, w, h, k, f, 1, 1);
            return GpuCanvas.Offscreen(w, h, backdrop, Glass.Pixels(kb.InkBase, PixelFormat.Format32bppPArgb), Glass.Pixels(kb.InkLens, PixelFormat.Format32bppPArgb), kb.LensAt, kb.Frame);
        }
    }

    public void Dispose()
    {
        if (InkBase != null) { InkBase.Dispose(); InkBase = null; }
        if (InkLens != null) { InkLens.Dispose(); InkLens = null; }
    }
}
