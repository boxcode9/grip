// Grip GPU glass - the short-lived overlays as GpuFrames: the quick menu (disc, hub well, a liquid lens
// gliding round the ring), the status capsule shared by the popup and the tray hover card (HudWindow),
// and the pointer ring. As with the keyboards, the glass becomes shapes for shapes.hlsl and everything
// that is text or a symbol stays the overlay's own GDI+ drawing, as ink. Each overlay keeps its state,
// springs, timing and placement; only the last step differs. The CPU drawing is untouched and used for
// gpu = off, Reduce Transparency, shaders not ready, and after GPU failures.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

static class GpuLight
{
    /// The resting light pulled towards a direction (radians, screen coordinates): the glass answers
    /// where the user points, and the light still never comes from below (within ~40 degrees of rest).
    public static float Lean(double towards)
    {
        return (float)Math.Atan2(Math.Sin(GpuFrame.RestLight) + 0.55 * Math.Sin(towards), Math.Cos(GpuFrame.RestLight) + 0.55 * Math.Cos(towards));
    }
}

// ============================================================================ quick menu
sealed partial class QuickMenuOverlay
{
    readonly QuickGpu quickGpu = new QuickGpu();
    readonly QuickBeads beads = new QuickBeads();

    /// One frame on the GPU (Redraw has filled `motion`): round 7's beads.
    void FrameGpu(QuickView v, float opacity)
    {
        var ov = Gpu;
        if (ov == null) return;
        GpuShow(LiveGlass);
        quickGpu.Update(v, motion, Width, k, fx, opacity, beads);
        quickGpu.Frame.Animating = animating;
        quickGpu.Upload(ov);
        ov.Submit(quickGpu.Frame);
    }

    /// Self-test: the GPU side, and a step of the animation on a window that is never shown.
    internal QuickGpu GpuState { get { return quickGpu; } }
    internal QuickBeads BeadState { get { return beads; } }

    /// For QuickGpu: the labels and their sprites up to date (counts changes in fx.TextVersion).
    internal static void EnsureText(QuickFx fx, QuickView v, int size, float k) { Ensure(fx, v, size, k); }

    /// The beads' pictures at this oversampling (drawn larger than shown, so a swelling bead stays crisp).
    internal const float AtlasOver = 1.25f;
    internal const int CellRest = 0, CellHot = 8, CellTitle = 16, CellHint = 24, Cells = 25;

    /// Round 7: the quick menu's pictures in one texture (the lens-ink texture, as sprites): each action's
    /// icon at rest, the same icon on its soft dark cloud (picked), each action's name on a feathered dark
    /// pill (the centre, picked), and the hint. cells[i] = where each is (empty = none).
    internal static Bitmap BeadAtlas(QuickFx fx, float k, RectangleF[] cells)
    {
        float ko = k * AtlasOver;
        int rc = (int)Math.Ceiling(36 * ko), hc = (int)Math.Ceiling(84 * ko);
        int W = 8 * hc, gap = 2;
        var tf = Fonts.Art(14f * ko, 600, false);
        float lh = tf.GetHeight();
        var lines = new string[8][];
        var tsz = new Size[8];
        int pad = (int)Math.Ceiling((6 + 5 * 3 + 3) * ko);       // the cloud's spread, its feather (3 sigma), a margin
        for (int i = 0; i < 8; i++)
        {
            string label = fx.Labels[i] ?? "";
            if (label.Length == 0) continue;
            lines[i] = Lines(label, tf, 132 * ko);
            float tw = 0;
            foreach (string l in lines[i]) tw = Math.Max(tw, Lg.TextWidth(l, tf));
            tsz[i] = new Size((int)Math.Ceiling(tw + 18 * ko) + 2 * pad, (int)Math.Ceiling(lines[i].Length * lh + 4 * ko) + 2 * pad);
        }
        // the hint (nothing pointed), on the same pill as the names: grey text would vanish on clear glass
        var hf = Fonts.Art(12.5f * ko, 500, false);
        float hlh = hf.GetHeight();
        string[] hint = { "Point the", "right stick" };
        Size hsz = new Size((int)Math.Ceiling(Math.Max(Lg.TextWidth(hint[0], hf), Lg.TextWidth(hint[1], hf)) + 18 * ko) + 2 * pad,
                            (int)Math.Ceiling(2 * hlh + 4 * ko) + 2 * pad);
        // shelves: rest icons, picked icons, then the names and the hint as they fit
        for (int i = 0; i < Cells; i++) cells[i] = RectangleF.Empty;
        int x = 0, y = 0, row = 0;
        for (int i = 0; i < 8; i++) cells[CellRest + i] = new RectangleF(i * rc, 0, rc, rc);
        y = rc + gap;
        for (int i = 0; i < 8; i++) cells[CellHot + i] = new RectangleF(i * hc, y, hc, hc);
        y += hc + gap;
        for (int i = 0; i <= 8; i++)
        {
            Size z = i < 8 ? tsz[i] : hsz;
            if (z.Width <= 0) continue;
            if (z.Width > W) W = z.Width;
            if (x + z.Width > W) { x = 0; y += row + gap; row = 0; }
            cells[i < 8 ? CellTitle + i : CellHint] = new RectangleF(x, y, z.Width, z.Height);
            x += z.Width + gap;
            row = Math.Max(row, z.Height);
        }
        int H = Math.Max(1, y + row);
        var bmp = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var cloud = new SolidBrush(Color.FromArgb(128, 16, 16, 20)))
        using (var pill = new SolidBrush(Color.FromArgb(140, 16, 16, 20)))
        using (var rest = new SolidBrush(Color.White))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            for (int i = 0; i < 8; i++)
            {
                string label = fx.Labels[i] ?? "";
                if (label.Length == 0) { cells[CellRest + i] = cells[CellHot + i] = RectangleF.Empty; continue; }
                string glyph = Lg.GlyphFor(label);
                RectangleF r = cells[CellRest + i];
                Lg.Glyph(g, glyph, 24 * ko, new PointF(r.X + r.Width / 2, r.Y + r.Height / 2), Color.FromArgb(232, 236, 236, 242));
                // picked: the icon on a soft dark cloud (a disc with a feathered edge), pure white
                r = cells[CellHot + i];
                float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, R = 23 * ko, core = 17 * ko;
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(cx - R, cy - R, 2 * R, 2 * R);
                    using (var sh = Glass.Shadow(path, 5 * ko)) sh.Draw(g, 0, 0, 0.5f);
                }
                g.FillEllipse(cloud, cx - core, cy - core, 2 * core, 2 * core);
                Lg.Glyph(g, glyph, 24 * ko, new PointF(cx, cy), Color.White);
                // its name, for the centre: white on a feathered dark pill
                r = cells[CellTitle + i];
                if (r.Width <= 0) continue;
                var core2 = RectangleF.Inflate(r, -pad, -pad);
                using (var path = Pill(RectangleF.Inflate(core2, 6 * ko, 6 * ko)))
                using (var sh = Glass.Shadow(path, 5 * ko)) sh.Draw(g, 0, 0, 0.55f);
                using (var path = Pill(core2)) g.FillPath(pill, path);
                float ty = core2.Y + 2 * ko;
                for (int j = 0; j < lines[i].Length; j++)
                    g.DrawString(lines[i][j], tf, rest, new RectangleF(core2.X, ty + j * lh, core2.Width, lh + 2), Lg.Centre);
            }
            if (cells[CellHint].Width > 0)
            {
                var core2 = RectangleF.Inflate(cells[CellHint], -pad, -pad);
                using (var path = Pill(RectangleF.Inflate(core2, 6 * ko, 6 * ko)))
                using (var sh = Glass.Shadow(path, 5 * ko)) sh.Draw(g, 0, 0, 0.5f);
                using (var path = Pill(core2)) g.FillPath(pill, path);
                using (var hb = new SolidBrush(Color.FromArgb(225, 255, 255, 255)))
                    for (int j = 0; j < 2; j++)
                        g.DrawString(hint[j], hf, hb, new RectangleF(core2.X, core2.Y + 2 * ko + j * hlh, core2.Width, hlh + 2), Lg.Centre);
            }
        }
        return bmp;
    }

    static GraphicsPath Pill(RectangleF r)
    {
        float d = Math.Min(r.Height, 28 * Math.Max(0.5f, r.Height / 40f));
        d = Math.Min(d, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
    internal void StepForTest() { Step(); }

    /// The glass: the disc, the centre well, and the lens at m.Angle - a drop of clear glass that
    /// stretches into a tail while it glides (two circles fused) and rounds off when it lands.
    internal static void GpuShapes(GpuFrame f, QuickView v, QuickMotion m, int size, float k)
    {
        f.Clear();
        float c = size / 2f;
        var disc = GpuShape.Circle(c, c, DiscR * k).Glass(DiscGlass.Bezel * k, DiscGlass.Refract * k);
        disc.Amount = DiscGlass.TintScale;                    // a touch darker: white labels on it
        f.Base(disc);
        f.Fill(GpuShape.Circle(c, c, HubR * k).Glass(3 * k, 1 * k).Tinted(Color.Black, 0.09f));     // the centre well: a faint recess
        if (v.Sel < 0 || m.Lens <= 0.01f) return;
        float s = 0.62f + 0.38f * m.Lens, r = LensR * k * s, ring = SlotR * k;
        float presence = Math.Min(1f, m.Lens * 1.6f);
        if (Math.Abs(m.Trail) > 0.02f)
        {
            double ta = m.Angle - m.Trail;
            var tail = GpuShape.Circle(c + (float)Math.Cos(ta) * ring, c + (float)Math.Sin(ta) * ring, r * 0.84f).Glass(14 * k * s, 12 * k);
            tail.Magnify = 1.12f; tail.Strength = 0.18f; tail.Presence = presence; tail.Role = 1;
            f.Lens(tail);
        }
        var lens = GpuShape.Circle(c + (float)Math.Cos(m.Angle) * ring, c + (float)Math.Sin(m.Angle) * ring, r).Glass(16 * k * s, 12 * k);
        lens.Magnify = 1.12f; lens.Strength = 0.18f; lens.Presence = presence; lens.Role = 1;
        lens.Merge = 30 * k;                                  // fuses with its tail
        f.Lens(lens);
    }

    /// Base ink: every slot (symbol over label; the pointed one grows a touch and goes white) and the centre.
    internal static void DrawInk(Graphics g, QuickView v, QuickMotion m, int size, float k, QuickFx fx)
    {
        Ensure(fx, v, size, k);
        g.Clear(Color.Transparent);
        g.CompositingMode = CompositingMode.SourceOver;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        float c = size / 2f;
        for (int p = 0; p < 8; p++)
        {
            if (fx.Rest[p] == null) continue;
            float t = Math.Max(0, m.Pop[p]);
            Bitmap b = t >= 0.5f ? fx.Hot[p] : fx.Rest[p];
            float want = 1 + 0.07f * t, s = b == fx.Hot[p] ? want / 1.07f : want;
            float px = c + (float)Math.Cos(SlotAngle(p)) * SlotR * k, py = c + (float)Math.Sin(SlotAngle(p)) * SlotR * k;
            float w = b.Width * s, h = b.Height * s;
            if (Math.Abs(s - 1) < 0.002f) g.DrawImageUnscaled(b, (int)Math.Round(px - b.Width / 2f), (int)Math.Round(py - b.Height / 2f));
            else g.DrawImage(b, new RectangleF(px - w / 2, py - h / 2, w, h));
        }
        Bitmap hb = v.Sel >= 0 && v.Sel < 8 && !string.IsNullOrEmpty(fx.Labels[v.Sel]) ? HubFor(fx, v.Sel, k) : fx.Hint;
        if (hb != null)
        {
            float a = v.Sel >= 0 ? Theme.Clamp01(m.Hub) : 1f, hs = 0.94f + 0.06f * a;
            float w = hb.Width * hs, h = hb.Height * hs;
            Lg.DrawFaded(g, hb, new RectangleF(c - w / 2, c - h / 2, w, h), a);
        }
    }

    /// Lens ink: every slot as the lens shows it (white, LensMag x about its own centre), so a lens
    /// anywhere on the ring never needs new ink.
    internal static void DrawInkLens(Graphics g, QuickView v, int size, float k, QuickFx fx)
    {
        Ensure(fx, v, size, k);
        g.Clear(Color.Transparent);
        g.CompositingMode = CompositingMode.SourceOver;
        float c = size / 2f;
        for (int p = 0; p < 8; p++)
        {
            Bitmap b = MagFor(fx, p, true, k);
            if (b == null) continue;
            float px = c + (float)Math.Cos(SlotAngle(p)) * SlotR * k, py = c + (float)Math.Sin(SlotAngle(p)) * SlotR * k;
            g.DrawImageUnscaled(b, (int)Math.Round(px - b.Width / 2f), (int)Math.Round(py - b.Height / 2f));
        }
    }

    /// The menu as a picture, offscreen (previews, tests): backdrop = size x size BGRA pixels behind it
    /// (null = solid glass). Null when the GPU is not available.
    public static Bitmap RenderGpu(QuickView v, QuickMotion m, int size, float k, int[] backdrop, float opacity)
    {
        using (var fx = new QuickFx { NoGlass = true })
        using (var q = new QuickGpu())
        {
            q.Update(v, m, size, k, fx, opacity);
            return GpuCanvas.Offscreen(size, size, backdrop, Glass.Pixels(q.InkBase, PixelFormat.Format32bppPArgb), Glass.Pixels(q.InkLens, PixelFormat.Format32bppPArgb), q.Frame);
        }
    }

    /// Round 7: the beads as a picture, `seconds` after the menu opened with v.Sel pointed (null when the
    /// GPU is not available). The lens-ink texture is the atlas, so it goes in as the lens ink.
    public static Bitmap RenderBeads(QuickView v, int size, float k, int[] backdrop, float seconds)
    {
        using (var fx = new QuickFx { NoGlass = true })
        using (var q = new QuickGpu())
        {
            var b = new QuickBeads();
            b.Open(0, true);
            float t = 0;
            while (t < seconds) { float dt = Math.Min(1 / 60f, seconds - t); t += dt; b.Step(GlassValues.Menu, v.Sel, true, dt, t); }
            q.Update(v, new QuickMotion(), size, k, fx, 1, b);
            var ink = new int[size * size];
            return GpuCanvas.Offscreen(size, size, backdrop, ink, Glass.Pixels(q.InkLens, PixelFormat.Format32bppPArgb), new Rectangle(0, 0, q.InkLens.Width, q.InkLens.Height), q.Frame);
        }
    }
}

/// The quick menu's GPU state: its frame and the two ink bitmaps, redrawn only when what they show changes.
sealed class QuickGpu : IDisposable
{
    public readonly GpuFrame Frame = new GpuFrame();
    public Bitmap InkBase, InkLens;
    public bool BaseDirty, LensDirty;
    public int BaseDraws, LensDraws;
    object inkFx;
    int bSize = -1, bSel, bPop, bHub, bText = -1, lSize = -1, lText = -1, aSize = -1, aText = -1;
    float bK, lK, aK;
    public readonly RectangleF[] Cells = new RectangleF[QuickMenuOverlay.Cells];
    public int AtlasDraws;

    public void Update(QuickView v, QuickMotion m, int size, float k, QuickFx fx, float opacity, QuickBeads beads)
    {
        if (beads == null) { Update(v, m, size, k, fx, opacity); return; }
        var f = Frame;
        if (!ReferenceEquals(fx, inkFx)) { inkFx = fx; aSize = bSize = lSize = -1; }
        QuickMenuOverlay.EnsureText(fx, v, size, k);
        if (InkLens == null || aSize != size || aK != k || aText != fx.TextVersion)
        {
            if (InkLens != null) InkLens.Dispose();
            InkLens = QuickMenuOverlay.BeadAtlas(fx, k, Cells);
            aSize = size; aK = k; aText = fx.TextVersion;
            lSize = -1;                                  // the old lens ink is gone
            LensDirty = true;
            AtlasDraws++;
        }
        beads.Frame(f, size, k, GlassValues.Menu, Cells);
        f.K = k;
        f.Opacity = opacity;
        f.Materialise = opacity;
        f.Scale = 1;                                     // the drop is the opening
        f.AnchorX = f.AnchorY = size / 2f;
        f.LightAngle = beads.Sel >= 0 ? GpuLight.Lean(beads.Focus) : GpuFrame.RestLight;     // the light follows the glide
        f.LightIntensity = 1.1f;
        f.BloomAmount = 0;
        f.InkBase = false;
        f.InkLens = true;                                // the sprites come from it
        f.InkHalo = 0;
        f.Shadow = 0.25f;                                // crystal: lit from behind, hardly a shadow
    }

    public void Update(QuickView v, QuickMotion m, int size, float k, QuickFx fx, float opacity)
    {
        var f = Frame;
        QuickMenuOverlay.GpuShapes(f, v, m, size, k);
        f.Smoke = 0; f.Dusk = 0;                         // round 9's light-screen fix is the beads' only
        f.K = k;
        f.Opacity = opacity;
        f.Materialise = opacity;
        f.Scale = m.Scale;
        f.AnchorX = f.AnchorY = size / 2f;
        f.LightAngle = v.Sel >= 0 ? GpuLight.Lean(m.Angle) : GpuFrame.RestLight;
        f.LightIntensity = 1.1f;
        f.BloomAmount = 0;
        f.InkBase = true;
        f.InkLens = true;
        f.InkHalo = 0.5f;

        if (!ReferenceEquals(fx, inkFx)) { inkFx = fx; bSize = lSize = -1; }
        int pops = 0;
        for (int i = 0; i < 8; i++) pops = pops * 31 + (int)Math.Round(Math.Max(0, Math.Min(1.3f, m.Pop[i])) * 20);
        int hub = v.Sel >= 0 ? (int)Math.Round(Theme.Clamp01(m.Hub) * 24) : 24;
        if (InkBase == null || InkBase.Width != size) { if (InkBase != null) InkBase.Dispose(); InkBase = new Bitmap(size, size, PixelFormat.Format32bppPArgb); bSize = -1; }
        // labels can change under an open menu: Ensure (inside DrawInk) counts them in TextVersion
        if (bSize != size || bK != k || bSel != v.Sel || bPop != pops || bHub != hub || bText != fx.TextVersion || Changed(fx, v))
        {
            using (var g = Graphics.FromImage(InkBase)) QuickMenuOverlay.DrawInk(g, v, m, size, k, fx);
            bSize = size; bK = k; bSel = v.Sel; bPop = pops; bHub = hub; bText = fx.TextVersion;
            BaseDirty = true;
            BaseDraws++;
        }
        if (InkLens == null || InkLens.Width != size) { if (InkLens != null) InkLens.Dispose(); InkLens = new Bitmap(size, size, PixelFormat.Format32bppPArgb); lSize = -1; }
        if (lSize != size || lK != k || lText != fx.TextVersion)
        {
            using (var g = Graphics.FromImage(InkLens)) QuickMenuOverlay.DrawInkLens(g, v, size, k, fx);
            lSize = size; lK = k; lText = fx.TextVersion;
            LensDirty = true;
            LensDraws++;
        }
    }

    // a label differs from what the sprites were made for
    static bool Changed(QuickFx fx, QuickView v)
    {
        for (int i = 0; i < 8; i++)
        {
            string label = v.Labels != null && i < v.Labels.Length ? v.Labels[i] ?? "" : "";
            if (fx.Labels[i] != label) return true;
        }
        return false;
    }

    public void Upload(GpuOverlay ov)
    {
        if (BaseDirty) { Send(ov, InkBase, false); BaseDirty = false; }
        if (LensDirty) { Send(ov, InkLens, true); LensDirty = false; }
    }

    internal static void Send(GpuOverlay ov, Bitmap b, bool lens)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (lens) ov.SetInkLens(d.Scan0, d.Stride, new Rectangle(0, 0, b.Width, b.Height));
            else ov.SetInk(d.Scan0, d.Stride, b.Width, b.Height);
        }
        finally { b.UnlockBits(d); }
    }

    public void Dispose()
    {
        if (InkBase != null) { InkBase.Dispose(); InkBase = null; }
        if (InkLens != null) { InkLens.Dispose(); InkLens = null; }
        inkFx = null;
        bSize = lSize = aSize = -1;
    }
}

/// Round 7 (H9 12-06): the quick menu as liquid beads. No disc: each action is its own bead of clear glass
/// holding only its icon, in a ring round a plain centre bead that shows the picked action's name. It
/// opens from a drop - the centre first, then each bead squeezes out of it one after another (a neck that
/// shortens and pinches off) and wobbles into place. The picked bead swells and keeps jiggling, its icon
/// on a soft dark cloud; the others settle back a touch; the name bounces up in the centre. Everything
/// breathes. GPU only (the CPU path keeps the disc). Ported from design/round7-bead-mockup.html, look D
/// "Crystal"; the motion values are GlassValues.Menu.
sealed class QuickBeads
{
    // round 8 (H9 12-07): a wider ring (140 -> 168), a bigger centre for the name (46 -> 62), the picked bead
    // swells more (+24 % -> +38 %, its icon +18 % -> +30 %) and magnifies a touch more
    public const float RingR = 168, BeadR = 33, HubR = 62;    // logical px (k = 1)
    public const float Swell = 0.38f, IconSwell = 0.30f, PickMagnify = 0.10f;
    // round 9 (H9 12-07, approved mockup A + C): on a light screen the beads smoke and a soft dusk lies
    // under the menu, so the white symbols read on a white page; on a dark screen both are nothing
    public const float SmokeAmount = 0.62f, DuskAmount = 0.34f, DuskOuter = 252;    // DuskOuter: logical px, inside the 520 window
    public readonly GlassWob[] Wob = new GlassWob[9];          // 0..7 the slots, 8 the centre
    readonly GlassSpring[] slot = new GlassSpring[8], tail = new GlassSpring[8];
    // round 8: the highlight glides. A focus (an angle) follows the pick round the ring, leaning a little
    // toward where the stick points; every bead swells by how close the focus is, so the swell flows from
    // one bead to the next instead of jumping
    readonly GlassSpring focus = new GlassSpring(0, 230, 27), focusOn = new GlassSpring(0, 300, 30);
    readonly float[] pp = new float[8], near = new float[8];
    public const float Lean = 0.35f;                           // how far toward the stick (of the way to it)
    int titleOld = -2;
    float oldA;
    readonly GlassSpring drop = new GlassSpring(0, 150, 7.5f), title = new GlassSpring(0, 260, 10);
    readonly float[] sx = new float[8], sy = new float[8], so = new float[8];
    public float Bp;                                            // the breathing clock (radians)
    double openAt;
    bool open;
    int sel = -1, titleFor = int.MinValue;
    float held;

    public QuickBeads()
    {
        for (int i = 0; i < 9; i++) Wob[i] = new GlassWob(101 + i * 7);
        for (int i = 0; i < 8; i++) { slot[i] = new GlassSpring(0, 240, 13); tail[i] = new GlassSpring(0, 110, 13); }
    }

    public int Sel { get { return sel; } }
    public bool IsOpen { get { return open; } }
    /// 0 = a drop .. 1 = grown (may overshoot).
    public float Grown { get { return Math.Max(0, drop.X); } }
    public float Title { get { return title.X; } }
    public float SlotOut(int i) { return Math.Max(0, slot[i].X); }
    public float Pop(int i) { return pp[i]; }
    /// How picked bead i looks, 0..1 (the focus right on it = 1).
    public float Near(int i) { return near[i]; }
    /// Where the highlight is on the ring (radians, unwrapped).
    public float Focus { get { return focus.X; } }

    /// Opens (fresh: from a drop; otherwise a re-open mid close carries on from where it is).
    public void Open(double now, bool fresh)
    {
        var g = GlassValues.Menu;
        if (fresh || !open)
        {
            if (fresh)
            {
                for (int i = 0; i < 8; i++) { slot[i].Snap(0); tail[i].Snap(0); pp[i] = near[i] = 0; }
                focusOn.Snap(0);
                titleOld = -2; oldA = 0;
                for (int i = 0; i < 9; i++) Wob[i].Reset();
                drop.Snap(0.07f);
                title.Snap(0);
                sel = -1;
                titleFor = int.MinValue;
            }
            else if (drop.X < 0.07f) { drop.X = 0.07f; drop.V = 0; }
            openAt = now;
            Wob[8].Kick(g, 4, 0.8f);
        }
        open = true;
    }

    /// Closing: it draws back into the drop while the window fades.
    public void Close()
    {
        if (!open) return;
        open = false;
        Wob[8].Kick(GlassValues.Menu, 3, 0.5f);
    }

    /// One step: want = the pointed slot (-1 none).
    public void Step(GlassSet g, int want, bool isOpen, float dt, double now) { Step(g, want, float.NaN, isOpen, dt, now, false); }
    public void Step(GlassSet g, int want, bool isOpen, float dt, double now, bool still) { Step(g, want, float.NaN, isOpen, dt, now, still); }

    /// aim: where the stick points (screen radians, NaN = not known). still: Windows' animation effects
    /// are off - everything stands where it ends up, nothing moves.
    public void Step(GlassSet g, int want, float aim, bool isOpen, float dt, double now, bool still)
    {
        if (still)
        {
            open = isOpen;
            if (want < -1 || want > 7) want = -1;
            sel = titleFor = want;
            titleOld = -2; oldA = 0;
            held = 0;
            drop.Snap(open ? 1 : 0);
            title.Snap(1);
            focusOn.Snap(sel >= 0 ? 1 : 0);
            if (sel >= 0) focus.Snap(QuickMenuOverlay.SlotAngle(sel));
            for (int i = 0; i < 8; i++) { slot[i].Snap(open ? 1 : 0); tail[i].Snap(open ? 1 : 0); }
            Swells();
            for (int i = 0; i < 9; i++) Wob[i].Reset();
            return;
        }
        if (isOpen != open) { if (isOpen) Open(now, false); else Close(); }
        float jig = g.Jig, visc = g.Visc;
        if (want < -1 || want > 7) want = -1;
        if (want != sel)
        {
            if (want >= 0) Wob[want].Kick(g, 4.5f, 0.9f);
            if (sel >= 0) Wob[sel].Kick(g, 1.6f, 0.3f);              // the one let go wobbles as it settles back
            Wob[8].Kick(g, 1.6f, 0.35f);
            sel = want;
            held = 0;
        }
        if (sel >= 0)
        {
            // held: it keeps jiggling, so the pick stays obvious
            held += dt;
            float beat = GlassSet.Lerp(0.55f, 1.0f, visc);
            if (held > beat) { held -= beat; Wob[sel].Kick(g, 2.2f, 0.4f); title.V += 2.4f * jig * 2; }
        }
        if (sel != titleFor)
        {
            // a new pick: the old name fades up and away while the new one comes in from a little below
            if (titleFor != int.MinValue) { titleOld = titleFor; oldA = 1; }
            titleFor = sel; title.X = 0.35f; title.V = 0; title.To = 1;
        }
        oldA = Math.Max(0, oldA - dt / 0.13f);
        // the focus: to the pick, leaning toward the stick; a fresh pick (nothing lit) starts right there
        if (sel >= 0)
        {
            float home = QuickMenuOverlay.SlotAngle(sel);
            float to = home + (float.IsNaN(aim) ? 0 : Wrap(aim - home) * Lean);
            to = focus.X + Wrap(to - focus.X);
            if (focusOn.X < 0.05f) { focus.Snap(Wrap(to)); to = focus.X; }
            focus.To = to;
        }
        focusOn.To = sel >= 0 ? 1 : 0;
        // the drop: no bounce at low jiggle, a splashy overshoot at high; honey is slow
        float kk = GlassSet.Lerp(170, 70, visc);
        float zz = Math.Min(1.15f, Math.Max(0.12f, GlassSet.Lerp(1.0f, 0.2f, Math.Min(1, jig * g.V[GlassSet.Overshoot])) + 0.55f * visc));
        drop.K = kk; drop.D = 2 * zz * (float)Math.Sqrt(kk);
        float sk = kk * 1.5f, sd = 2 * Math.Min(1.15f, zz + 0.1f) * (float)Math.Sqrt(sk);
        drop.To = open ? 1 : 0;
        float gro = Math.Max(0, drop.X);
        for (int i = 0; i < 8; i++)
        {
            slot[i].K = sk; slot[i].D = sd;
            bool due = open && gro > 0.3f && now - openAt > 0.110 + i * 0.045;
            if (due && slot[i].To == 0) Wob[i].Kick(g, 3.6f, 0.8f);
            slot[i].To = tail[i].To = due ? 1 : 0;
        }
        // small pieces: the springs and the water stay stable at any frame rate
        int n = Math.Max(1, (int)Math.Ceiling(dt / 0.008f));
        float h = dt / n;
        for (int j = 0; j < n; j++)
        {
            drop.Step(h);
            title.Step(h);
            focus.Step(h); focusOn.Step(h);
            for (int i = 0; i < 8; i++) { slot[i].Step(h); tail[i].Step(h); }
            for (int i = 0; i < 9; i++) Wob[i].Step(g, h);
        }
        Swells();
        Bp = GlassBreath.Advance(g, Bp, dt);
    }

    /// Each bead's swell from how close the focus is: 1 under it, 0 a slot away; the rest settle back a touch.
    void Swells()
    {
        float on = Math.Max(0, Math.Min(1.15f, focusOn.X)), on1 = Math.Min(1, on);
        for (int i = 0; i < 8; i++)
        {
            float d = Math.Abs(Wrap(focus.X - QuickMenuOverlay.SlotAngle(i))) / (float)(Math.PI / 4);
            float x = Theme.Clamp01(1 - d), w = x * x * (3 - 2 * x) * on;
            near[i] = w;
            pp[i] = w - 0.22f * on1 * (1 - Math.Min(1, w));
        }
    }

    /// An angle brought to -pi..pi.
    static float Wrap(float a) { return (float)Math.IEEERemainder(a, 2 * Math.PI); }

    /// The frame: the centre bead, the eight beads (each squeezing out along its neck) and the sprites.
    public void Frame(GpuFrame f, int size, float k, GlassSet g, RectangleF[] cells)
    {
        f.Clear();
        float c = size / 2f, gro = Math.Max(0, drop.X);
        f.BeadIor = 1.54f; f.BeadShine = g.V[GlassSet.GlintSize]; f.BeadRim = g.V[GlassSet.RimGlint];
        f.RippleSpeed = g.RipSpeed; f.BeadRefl = 0.05f; f.LensGlint = 1;
        f.Smoke = SmokeAmount;
        f.Dusk = DuskAmount * Theme.Clamp01(gro);                          // comes and goes with the menu
        f.DuskX = c; f.DuskY = c; f.DuskR = Math.Min(DuskOuter * k, c - 2);
        float hR = Math.Max(1, HubR * k * Math.Min(1.12f, gro * 1.3f));
        Put(f, GpuShape.Circle(c, c, hR), Wob[8], hR, hR, k, g, true, 0);
        for (int i = 0; i < 8; i++)
        {
            float p = pp[i], o = Math.Max(0, slot[i].X), tl = Theme.Clamp01(tail[i].X);
            double a = QuickMenuOverlay.SlotAngle(i);
            float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            float head = RingR * k * Math.Min(1.08f, o), back = Math.Min(head, RingR * k * tl);
            float r = Math.Max(0.5f, BeadR * k * (1 + Swell * p) * Math.Min(1.1f, o * 1.4f));
            sx[i] = c + ca * head; sy[i] = c + sa * head; so[i] = o;
            if (r < 1f) continue;
            Put(f, GpuShape.StretchOf(sx[i], sy[i], c + ca * back, c + sa * back, r), Wob[i], r, r * 1.5f, k, g, false, PickMagnify * Math.Max(0, p));
        }
        if (cells == null) return;
        // the name first (it must never lose its place to the sprite cap): it starts low and small and
        // bounces up, tilting with the picked bead
        float tv = title.X;
        GlassWob tw = sel >= 0 ? Wob[sel] : null;
        int tc = sel >= 0 && cells[QuickMenuOverlay.CellTitle + sel].Width > 0 ? QuickMenuOverlay.CellTitle + sel : QuickMenuOverlay.CellHint;
        float ts = 1 / QuickMenuOverlay.AtlasOver;
        float tilt = tw != null ? Clamp(tw.X * 1.1f, 6) : 0, sway = tw != null ? Clamp(tw.X * 0.4f, 3) : 0;
        float shown = Theme.Clamp01((gro - 0.6f) * 2.5f), ta = shown * Theme.Clamp01(tv * 1.6f);
        if (cells[tc].Width > 0) f.Sprite(cells[tc], c + sway * k, c + (1 - tv) * 18 * k, ts * (0.72f + 0.28f * tv), tilt * Deg, ta);
        // the name it replaces, fading up and away (round 8: a cross-fade, not a swap)
        if (oldA > 0.01f && titleOld != -2)
        {
            int oc = titleOld >= 0 && titleOld < 8 && cells[QuickMenuOverlay.CellTitle + titleOld].Width > 0 ? QuickMenuOverlay.CellTitle + titleOld : QuickMenuOverlay.CellHint;
            if (oc != tc && cells[oc].Width > 0) f.Sprite(cells[oc], c, c - (1 - oldA) * 10 * k, ts * (0.9f + 0.1f * oldA), 0, shown * oldA);
        }
        // each icon in the middle of its bead, tilting and swaying with it; the picked one on its cloud
        for (int i = 0; i < 8; i++)
        {
            RectangleF rest = cells[QuickMenuOverlay.CellRest + i], hot = cells[QuickMenuOverlay.CellHot + i];
            if (rest.Width <= 0) continue;
            float p = pp[i], o = so[i], nw = Math.Min(1, near[i]);
            GlassWob w = Wob[i];
            float wx = (0.4f + 0.6f * nw) * w.X;
            float turn = Clamp(wx * 1.4f, 7) * Deg, dx = Clamp(wx * 0.5f, 4) * k;
            float sc = Math.Max(0.5f, Math.Min(1.35f, 1 + IconSwell * p)) * (1 + 0.6f * w.S) / QuickMenuOverlay.AtlasOver;
            float op = Theme.Clamp01((o - 0.45f) * 2.2f) * (sel < 0 ? 1 : 0.8f + 0.2f * nw);
            float hotA = Theme.Clamp01(p);
            if (hotA < 0.98f) f.Sprite(rest, sx[i] + dx, sy[i], sc, turn, op * (1 - hotA));
            if (hotA > 0.02f) f.Sprite(hot, sx[i] + dx, sy[i], sc, turn, op * hotA);
        }
    }

    const float Deg = (float)(Math.PI / 180);
    static float Clamp(float v, float m) { return v < -m ? -m : v > m ? m : v; }

    // one bead: breathing (a slow swell, the outline drifting through its modes), its touch wobble and
    // ripple, and the crystal glass from the value set
    void Put(GpuFrame f, GpuShape s, GlassWob w, float r, float size, float k, GlassSet g, bool circle, float magnify)
    {
        float scale, wobble, ripple;
        GlassBreath.Look(g, w, Bp, k, size, out scale, out wobble, out ripple);
        var b = Bead(s, w, r, k, g, circle, scale, wobble, ripple);
        b.Magnify += magnify;                             // the picked bead enlarges a touch more (round 8)
        f.Base(b);
    }

    static GpuShape Bead(GpuShape s, GlassWob w, float r, float k, GlassSet g, bool circle, float scale, float wobble, float ripple)
    {
        float rr = r * scale;
        s.Radius = rr;
        if (circle) { s.Hx = s.Hy = rr; }
        s.Bezel = rr;
        s.Refract = 10 * k;
        s.Profile = 1;
        s.Wobble = wobble;
        s.WobblePhase = w.Phase;
        s.Ripple = ripple;
        s.Glint = g.Glint;
        s.Back = g.V[GlassSet.Glow];
        s.Prism = g.V[GlassSet.Prism];
        s.Thick = 22 * k * g.V[GlassSet.Thickness];
        s.Magnify = g.V[GlassSet.Magnify];
        s.Amount = 0.15f;                                 // crystal: hardly any tint
        s.Merge = circle ? 0 : 14 * k;                    // a bead squeezing out fuses with the centre
        s.Role = 1;
        return s;
    }
}

// ============================================================================ pointer ring
sealed partial class PointerRing
{
    readonly GpuFrame ringFrame = new GpuFrame();

    void FrameGpu(float t)
    {
        var ov = Gpu;
        if (ov == null) return;
        GpuShow(LiveGlass);
        GpuShapes(ringFrame, Width, t, k);
        ringFrame.Animating = true;                           // every tick until the pulse ends
        ov.Submit(ringFrame);
    }

    protected override void OnGpuTick()
    {
        if (Visible || TestHidden) Frame();
        else if (Gpu != null) Gpu.TickDone();
    }

    protected override void OnGpuFailed() { anim.Stop(); if (Visible) Hide(); GpuHide(); DropGlass(); }

    /// The ring at time t (0..1 of the pulse): one annulus of clear glass, flying in thin and settling.
    internal static void GpuShapes(GpuFrame f, int size, float t, float k)
    {
        f.Clear();
        float r = Radius(t) * k, bw = Band(t) * k, c = size / 2f;
        var ring = GpuShape.RingOf(c, c, r + bw / 2, Math.Max(1, r - bw / 2)).Glass(Math.Min(5 * k, bw * 0.5f), 7 * k);
        ring.Amount = 0.5f;                                   // clear: it is a loupe, not a card
        f.Base(ring);
        f.K = k;
        f.Opacity = Alpha(t);
        f.Materialise = 1;
        f.Scale = 1;
        f.Shadow = 1.3f;                                      // it must read over any wallpaper
        f.LightIntensity = 1.25f;
        f.InkBase = f.InkLens = false;
    }

    /// The ring as a picture, offscreen (previews, tests); null without a GPU.
    public static Bitmap RenderGpu(int size, float t, float k, int[] backdrop)
    {
        var f = new GpuFrame();
        GpuShapes(f, size, t, k);
        return GpuCanvas.Offscreen(size, size, backdrop, null, null, f);
    }

    internal void FrameForTest() { Frame(); }
}

// ============================================================================ status capsule (popup, tray card)
static partial class HudArt
{
    /// The capsule and its chip as glass shapes (the shader adds the shadow).
    public static void GpuShapes(GpuFrame f, RectangleF cap, float k) { GpuShapes(f, cap, k, false); }

    /// clear (round 7, H9 12-06: the tray's cards): the capsule is crystal like the quick menu's beads -
    /// clear glass with hardly any tint or frost, a dome across its short side, its text kept readable
    /// by a stronger soft dark halo instead of a tint.
    public static void GpuShapes(GpuFrame f, RectangleF cap, float k, bool clear)
    {
        f.Clear();
        var body = GpuShape.Capsule(cap).Glass(Pill.Bezel * k, Pill.Refract * k);
        body.Amount = Pill.TintScale;                         // a touch darker: it carries text
        if (clear) ClearBody(ref body, cap, k);
        f.Base(body);
        float chip = cap.Height - 2 * Inset * k;
        var ch = GpuShape.Circle(cap.X + Inset * k + chip / 2, cap.Y + Inset * k + chip / 2, chip / 2).Glass(4 * k, 2 * k);
        ch.Strength = 0.13f;                                  // a small platter of lighter glass under the symbol
        f.Fill(ch);
        f.K = k;
        f.InkBase = true;
        f.InkLens = false;
        f.InkHalo = clear ? ClearHalo : 0.6f;
        f.Shadow = clear ? 0.45f : 1;
    }

    /// The soft dark halo behind a clear card's text (x the shader's halo).
    public const float ClearHalo = 1.15f;

    static void ClearBody(ref GpuShape s, RectangleF cap, float k)
    {
        var g = GlassValues.Menu;
        s.Profile = 1;
        s.Bezel = Math.Min(cap.Width, cap.Height) / 2;
        s.Amount = 0.3f;                                      // a breath of tint (the bright-backdrop floor, much reduced)
        s.Thick = 12 * k * g.V[GlassSet.Thickness];
        s.Magnify = 1;                                        // a card is read, not magnified
        s.Glint = g.Glint * 0.7f;
        s.Back = g.V[GlassSet.Glow] * 0.7f;
        s.Prism = g.V[GlassSet.Prism] * 0.5f;
    }

    /// The card as a picture, offscreen (previews, tests): backdrop = window-sized BGRA pixels or null.
    public static Bitmap RenderGpu(Card c, SizeF cap, float k, int[] backdrop, float opacity, float scale)
    {
        return RenderGpu(c, cap, k, backdrop, opacity, scale, cap.Width);
    }

    /// The same mid-morph: the capsule `width` px wide (the popup growing out of its symbol's circle).
    public static Bitmap RenderGpu(Card c, SizeF cap, float k, int[] backdrop, float opacity, float scale, float width)
    {
        return RenderGpu(c, cap, k, backdrop, opacity, scale, width, false);
    }

    public static Bitmap RenderGpu(Card c, SizeF cap, float k, int[] backdrop, float opacity, float scale, float width, bool clear)
    {
        var ws = WindowSize(cap, k);
        var capIn = CapsuleIn(cap, k);
        var now = HudWindow.MorphCapsule(capIn, Math.Max(cap.Height, Math.Min(cap.Width, width)));
        var f = new GpuFrame();
        GpuShapes(f, now, k, clear);
        f.Opacity = opacity; f.Materialise = opacity; f.Scale = scale;
        f.AnchorX = capIn.X + capIn.Width / 2; f.AnchorY = capIn.Y;
        using (var ink = new Bitmap(ws.Width, ws.Height, PixelFormat.Format32bppPArgb))
        using (var shown = new Bitmap(ws.Width, ws.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(ink)) { g.Clear(Color.Transparent); Draw(g, c, capIn, null, 0.35f, k, false); }
            bool whole = cap.Width - now.Width < 0.02f;
            if (!whole)
                using (var ia = new ImageAttributes())
                using (var g = Graphics.FromImage(shown))
                    RevealInk(g, ink, capIn, now, k, ia, new ColorMatrix(), new PointF[3]);
            return GpuCanvas.Offscreen(ws.Width, ws.Height, backdrop, Glass.Pixels(whole ? ink : shown, PixelFormat.Format32bppPArgb), null, f);
        }
    }

    /// ink (laid out for the full capsule) as it shows while the capsule is `now`: symbol and words ride
    /// the capsule's left end; the words fade in, uncovered as the right end moves out past them.
    /// ia / m / pts: the caller's own scratch objects (none are made here).
    internal static void RevealInk(Graphics g, Bitmap ink, RectangleF full, RectangleF now, float k, ImageAttributes ia, ColorMatrix m, PointF[] pts)
    {
        g.Clear(Color.Transparent);
        g.CompositingMode = CompositingMode.SourceOver;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        float h = full.Height, split = full.X + h + 1 * k;
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.DrawImage(ink, new RectangleF(now.X, 0, split - full.X, ink.Height), new RectangleF(full.X, 0, split - full.X, ink.Height), GraphicsUnit.Pixel);
        float a = HudWindow.WordsAlpha(now.Width, full.Width, h);
        float left = now.X + h + 1 * k, right = now.Right - 10 * k;
        if (a <= 0.003f || right <= left) return;
        g.SetClip(new RectangleF(left, 0, right - left, ink.Height));
        m.Matrix33 = a;
        ia.SetColorMatrix(m);
        float tw = ink.Width - split, dx = now.X - full.X;
        pts[0] = new PointF(split + dx, 0); pts[1] = new PointF(split + dx + tw, 0); pts[2] = new PointF(split + dx, ink.Height);
        g.DrawImage(ink, pts, new RectangleF(split, 0, tw, ink.Height), GraphicsUnit.Pixel, ia);
        g.ResetClip();
    }
}

abstract partial class HudWindow
{
    /// Round 7: clear crystal glass on the GPU (the tray's cards); the popup keeps its tinted capsule.
    protected virtual bool ClearGlass { get { return false; } }
    readonly GpuFrame hudFrame = new GpuFrame();
    Bitmap hudInk;
    Bitmap hudShown;                         // the ink as it shows mid-morph (symbol on the moving end, words uncovered)
    float hudShownW = -1;                    // the capsule width hudShown / the shapes were made for
    ImageAttributes hudFade;
    readonly ColorMatrix hudFadeM = new ColorMatrix();
    readonly PointF[] hudPts = new PointF[3];
    bool hudMoving;

    /// GPU: the capsule's shapes, its content as ink, and what is behind the window right now.
    void PresentGpu(HudArt.Card c, SizeF cap, float k, Rectangle win)
    {
        if (hudInk == null || hudInk.Width != win.Width || hudInk.Height != win.Height)
        {
            if (hudInk != null) hudInk.Dispose();
            hudInk = new Bitmap(win.Width, win.Height, PixelFormat.Format32bppPArgb);
        }
        RectangleF capIn = CapIn();                  // (win may have rows on top: a popup that drops)
        using (var g = Graphics.FromImage(hudInk))
        {
            g.Clear(Color.Transparent);
            HudArt.Draw(g, c, capIn, null, 0.35f, k, false);
        }
        HudArt.GpuShapes(hudFrame, capIn, k, ClearGlass);
        var ov = Gpu;
        if (ov == null) return;
        GpuBackdrop(win);                            // before SetBounds: a capsule still on screen is patched out of it
        QuickGpu.Send(ov, hudInk, false);
    }

    void FrameGpu()
    {
        var ov = Gpu;
        if (ov == null) return;
        GpuShow(LiveGlass);
        float a = closing ? alpha : Theme.EaseOutCubic(alpha);
        if (Morph && hudInk != null) MorphFrame(ov);
        hudFrame.Opacity = a;
        hudFrame.Materialise = a;
        hudFrame.Scale = scale.Value;
        hudFrame.AnchorX = anchor.X;
        hudFrame.AnchorY = anchor.Y + gpuRows;
        hudFrame.InkOpacity = inkIn;
        hudFrame.Animating = hudMoving;
        ov.Submit(hudFrame);
    }

    protected override void OnGpuTick()
    {
        if ((Visible || TestHidden) && dropPhase == 0) Step();
        else if (Gpu != null) Gpu.TickDone();
    }

    /// The GPU link failed: the same card again, drawn by the CPU.
    protected override void OnGpuFailed() { PresentAgain(); }

    /// The capsule at its width of the moment: shapes, and the ink that fits them. Nothing to do
    /// (and nothing allocated) once the width stands still.
    void MorphFrame(GpuOverlay ov)
    {
        float full = lastCap.Width, h = lastCap.Height;
        float w = widthFrom + (full - widthFrom) * grow.Value;
        w = Math.Max(h, Math.Min(w, lastWin.Width - 8 * lastK));
        widthNow = w;
        if (Math.Abs(w - hudShownW) < 0.02f) return;
        hudShownW = w;
        RectangleF capIn = CapIn();
        // liquid: while it spreads fast it is a little thinner (the same glass over more width), and
        // the spring carries it a touch past its width before it settles
        var now = MorphCapsule(capIn, w, Squash(grow.Velocity));
        HudArt.GpuShapes(hudFrame, now, lastK, ClearGlass);
        if (Math.Abs(w - full) < 0.02f) { QuickGpu.Send(ov, hudInk, false); return; }
        if (hudShown == null || hudShown.Width != hudInk.Width || hudShown.Height != hudInk.Height)
        {
            if (hudShown != null) hudShown.Dispose();
            hudShown = new Bitmap(hudInk.Width, hudInk.Height, PixelFormat.Format32bppPArgb);
        }
        if (hudFade == null) hudFade = new ImageAttributes();
        using (var g = Graphics.FromImage(hudShown)) HudArt.RevealInk(g, hudInk, capIn, now, lastK, hudFade, hudFadeM, hudPts);
        QuickGpu.Send(ov, hudShown, false);
    }

    /// The capsule w px wide, about the centre of where the full one sits.
    internal static RectangleF MorphCapsule(RectangleF full, float w)
    {
        return new RectangleF(full.X + (full.Width - w) / 2f, full.Y, w, full.Height);
    }

    /// The same, `squash` (0..) of its height thinner about its middle.
    internal static RectangleF MorphCapsule(RectangleF full, float w, float squash)
    {
        float h = full.Height * (1 - squash);
        return new RectangleF(full.X + (full.Width - w) / 2f, full.Y + (full.Height - h) / 2f, w, h);
    }

    /// How much thinner the capsule is while its width changes at `velocity` (of its way per second):
    /// nothing at rest, 7 % at most.
    internal static float Squash(float velocity)
    {
        return Math.Min(0.07f, Math.Abs(velocity) * 0.012f);
    }

    /// 0..1: how far the words have come in for a capsule w wide (of full; h = its height, a circle).
    internal static float WordsAlpha(float w, float full, float h)
    {
        if (full - h < 1) return 1;
        float r = Theme.Clamp01(((w - h) / (full - h) - 0.30f) / 0.60f);
        return r * r * (3 - 2 * r);
    }

    /// Self-test: the capsule's width now, and the ink showing for it (null = the full ink).
    internal float MorphWidthForTest { get { return widthNow; } }
    internal Bitmap ShownInkForTest { get { return hudShownW >= 0 && lastCap.Width - hudShownW > 0.02f ? hudShown : null; } }
    internal SizeF CapForTest { get { return lastCap; } }
    internal float ScaleForTest { get { return lastK; } }

    void DropHudInk()
    {
        if (hudInk != null) { hudInk.Dispose(); hudInk = null; }
        if (hudShown != null) { hudShown.Dispose(); hudShown = null; }
        if (hudFade != null) { hudFade.Dispose(); hudFade = null; }
        hudShownW = -1;
    }

    internal void StepForTest() { Step(); }
}
