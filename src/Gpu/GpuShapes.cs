// Octo GPU glass - what a live overlay looks like on one frame: a list of glass shapes (GpuFrame) and
// the shader that draws it (GpuShapeScene, shapes.hlsl). An overlay fills a GpuFrame on the UI thread
// each tick (positions from its own springs) and hands it to its GpuOverlay; nothing here allocates
// after construction.
//
// Three layers (see shapes.hlsl): Base = glass bodies, Fill = glass on glass (key caps, slots, wedges
// of colour), Lens = clear selection lenses that magnify what is under them. Sizes are window pixels.
using System;
using System.Drawing;
using System.Globalization;
using System.Text;

/// One glass shape. Make it with a static helper, adjust fields, add it to a GpuFrame.
struct GpuShape
{
    public const int Box = 0, Squircle = 1, Ring = 2, Sector = 3, Stretch = 4;

    public float Cx, Cy, Hx, Hy;        // centre, half size (ring / sector: Hx = outer radius, Hy = inner)
    public float Radius;                // corner radius (sector: corner rounding)
    public int Kind;
    public float Merge;                 // > 0: fuses with its neighbours of the same layer within this many px
    public float Presence;              // 0 = not there .. 1 = fully formed (a shape buds in / melts away)
    public float Bezel, Refract;        // the curved edge band and how far the backdrop shifts in it (px)
    public float Role;                  // 0 = lit by the resting light .. 1 = by the active light (follows the stick)
    public float Lift;                  // -1..1: grows (or shrinks) 4 % about its centre (an aimed / pressed shape)
    public float AxisCos, AxisSin, SinHalf, CosHalf;   // sector: its axis and half-angle
    public bool ShowFills;              // lens: the fills under it show through (key caps); off = it clears them away (a picked petal)
    public float TintR, TintG, TintB;   // own colour 0..1 (TintR < 0: the frame's tint)
    public float Amount;                // base: x the adaptive tint (0 = clear). fill: how much of its colour shows
    public float SectorOff;             // sector: its straight sides sit this far inside the rays (half the gap)
    public float Magnify, InkMagnify;   // lens: enlarges the glass / the ink under it about its centre
    public float Strength;              // fill: white lift. lens: clear lift
    // round 7, liquid beads: the outline wobbles in its 2nd..4th modes (px, phase); Profile 1 = a dome
    // bead with its own Snell optics (Bezel = how far in the curve reaches, Thick = its height px);
    // Ripple bends the light in rings from the middle; Glint = the front highlight, Back = light from
    // behind gathering in the edges, Prism = rainbow at the rims
    public float Wobble, WobblePhase, Profile, Ripple, Glint, Back, Prism, Thick;

    static GpuShape Make(int kind, float cx, float cy, float hx, float hy, float radius)
    {
        var s = new GpuShape();
        s.Kind = kind; s.Cx = cx; s.Cy = cy; s.Hx = hx; s.Hy = hy; s.Radius = radius;
        s.Presence = 1; s.Bezel = 14; s.Refract = 10; s.TintR = -1; s.Amount = 1; s.Magnify = 1; s.InkMagnify = 1;
        return s;
    }

    /// A rounded rectangle (circular corners).
    public static GpuShape Rounded(RectangleF r, float radius) { return Make(Box, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width / 2, r.Height / 2, radius); }
    /// Apple's continuous corner (Glass.Squircle).
    public static GpuShape Squircled(RectangleF r, float radius) { return Make(Squircle, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width / 2, r.Height / 2, radius); }
    public static GpuShape Capsule(RectangleF r) { return Make(Box, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width / 2, r.Height / 2, Math.Min(r.Width, r.Height) / 2); }
    public static GpuShape Circle(float cx, float cy, float r) { return Make(Box, cx, cy, r, r, r); }
    public static GpuShape RingOf(float cx, float cy, float outer, float inner) { return Make(Ring, cx, cy, outer, inner, 0); }
    /// A drop stretched from its head (hx, hy) back to its tail (tx, ty): a capsule of radius r along any
    /// angle (round 7: a bead squeezing out of the centre). Its optics centre on the head.
    public static GpuShape StretchOf(float hx, float hy, float tx, float ty, float r) { return Make(Stretch, hx, hy, tx - hx, ty - hy, r); }

    /// A ring sector about (cx, cy): axis angle and half-angle in radians (screen coordinates, y down),
    /// straight sides `off` px inside the rays, corners rounded by rr.
    public static GpuShape SectorOf(float cx, float cy, float outer, float inner, float rr, double axis, double half, float off)
    {
        var s = Make(Sector, cx, cy, outer, inner, rr);
        s.AxisCos = (float)Math.Cos(axis); s.AxisSin = (float)Math.Sin(axis);
        s.SinHalf = (float)Math.Sin(half); s.CosHalf = (float)Math.Cos(half);
        s.SectorOff = off;
        return s;
    }

    public GpuShape Glass(float bezel, float refract) { Bezel = bezel; Refract = refract; return this; }
    public GpuShape Tinted(Color c, float amount) { TintR = c.R / 255f; TintG = c.G / 255f; TintB = c.B / 255f; Amount = amount; return this; }
}

/// One frame of a live overlay. Fill it on the UI thread, hand it to GpuOverlay.Submit (which copies it).
sealed class GpuFrame
{
    public const int MaxShapes = 72, ShapeFloats = 32, MaxSprites = 16, SpriteFloats = 12;

    internal readonly float[] Data = new float[3 * MaxShapes * ShapeFloats];   // base | fill | lens, MaxShapes each
    internal int NBase, NFill, NLens;

    public float K = 1;                          // UI scale (shadow sizes, rim widths)
    public float Opacity = 1;                    // the whole overlay
    public float Materialise = 1;                // 0 = flat and clear .. 1 = full lensing, tint and light (open / close)
    public float Scale = 1, Rise;                // the scene about its anchor (open: 0.96 -> 1), and px it sits lower
    public float AnchorX, AnchorY;
    public float LightAngle = RestLight;         // the active light (radians, towards the light), and its strength
    public float LightIntensity = 1;
    public float BloomX, BloomY, BloomRadius, BloomAmount;   // a press: light from inside the glass
    public float BrightTint = 1;                 // x the extra tint over bright backdrops (small text wants > 1)
    public float Shadow = 1;                     // x the drop shadow
    public float InkHalo = 1;                    // x the dark halo behind the ink
    public float InkOpacity = 1;
    public float TintR = 28 / 255f, TintG = 28 / 255f, TintB = 30 / 255f;
    public bool InkBase, InkLens;                // the ink layers to show (GpuOverlay.SetInk)
    // a pour (LiquidGhost): where the base ink is stretched to in the scene (InkW <= 0: its own size at
    // 0, 0), whether it is cut to the base glass's shape, and how much of the glass itself shows
    public float InkX, InkY, InkW, InkH;
    public float InkClip;
    public float GlassOpacity = 1;
    // an ink wipe (the popup's drop, Droplet): InkFeather > 0 turns it on. Left of InkSplit (scene px) the
    // base ink shows at InkLeft; right of it at InkRight, fading out over InkFeather px up to InkEdge
    public float InkSplit, InkEdge, InkFeather, InkLeft = 1, InkRight = 1;
    public bool Solid;                           // draw solid glass whatever is behind (move mode: the snapshot is stale)
    // round 7: the beads' optics (Profile >= 1 shapes) - refractive index, glint sharpness, rim glint,
    // ripple speed (rad/s), how much the rim mirrors its surroundings
    public float BeadIor = 1.54f, BeadShine = 85, BeadRim = 0.55f, RippleSpeed = 11, BeadRefl = 0.05f;
    // round 9 (light screens): beads smoke where they show something light (0 = clear as ever), and a soft
    // dusk under the scene, centred at DuskX/Y, gone at DuskR (px), its amount x how light the screen is
    public float Smoke, Dusk, DuskX, DuskY, DuskR;
    /// x the selection lenses' rim highlight (the keyboard's Highlight value; 1 = as before).
    public float LensGlint = 1;
    // the lens ink moves with a jiggling lens: offset px, scale and turn (radians) about the lens centre
    public float LensInkDx, LensInkDy, LensInkScale = 1, LensInkTurn;
    // sprites: pictures from the lens-ink texture used as an atlas (only in frames without lenses), each
    // placed, scaled, turned and faded on its own every frame (the quick menu's icons and title)
    internal readonly float[] Spr = new float[MaxSprites * SpriteFloats];
    internal int NSprites;
    /// The overlay is animating: the render thread asks for another frame after each one it shows.
    public bool Animating;

    /// The resting light: top-left (the trial's -2.21 rad; the CPU engine's (-0.6, -0.8)).
    public const float RestLight = -2.2143f;

    public void Clear() { NBase = NFill = NLens = 0; NSprites = 0; }

    /// A sprite: src = its cell in the atlas (px), drawn centred on (cx, cy) at `scale`, turned by
    /// `turn` radians, at `opacity`.
    public void Sprite(RectangleF src, float cx, float cy, float scale, float turn, float opacity)
    {
        if (NSprites >= MaxSprites || opacity <= 0.002f || scale <= 0.001f) return;
        int o = NSprites++ * SpriteFloats;
        var d = Spr;
        d[o] = cx; d[o + 1] = cy; d[o + 2] = src.Width / 2 * scale; d[o + 3] = src.Height / 2 * scale;
        d[o + 4] = (float)Math.Cos(turn); d[o + 5] = (float)Math.Sin(turn); d[o + 6] = Math.Min(1, opacity); d[o + 7] = 0;
        d[o + 8] = src.X; d[o + 9] = src.Y; d[o + 10] = src.Width; d[o + 11] = src.Height;
    }

    public void Base(GpuShape s) { if (Count < MaxShapes) Put(0, NBase++, ref s); }
    public void Fill(GpuShape s) { if (Count < MaxShapes) Put(1, NFill++, ref s); }
    public void Lens(GpuShape s) { if (Count < MaxShapes) Put(2, NLens++, ref s); }

    public int Count { get { return NBase + NFill + NLens; } }

    void Put(int layer, int i, ref GpuShape s)
    {
        int o = (layer * MaxShapes + i) * ShapeFloats;
        var d = Data;
        // the bezel never passes 70 % of the shape's half-thickness (as LiquidEngine.Geometry), so a
        // thin capsule keeps a flat strip down its middle; the refraction shrinks with it
        float half = s.Kind == GpuShape.Stretch ? s.Radius : s.Kind >= GpuShape.Ring ? (s.Hx - s.Hy) / 2 : Math.Min(s.Hx, s.Hy);
        float bezel = Math.Max(1.5f, Math.Min(s.Bezel, half * (s.Profile >= 0.5f ? 1f : 0.7f)));   // a bead curves all the way in
        float refract = s.Refract * Math.Min(1f, bezel / Math.Max(1f, s.Bezel));
        d[o] = s.Cx; d[o + 1] = s.Cy; d[o + 2] = s.Hx; d[o + 3] = s.Hy;
        d[o + 4] = s.Radius; d[o + 5] = s.Kind; d[o + 6] = s.Merge; d[o + 7] = s.Presence;
        d[o + 8] = bezel; d[o + 9] = refract; d[o + 10] = s.Role; d[o + 11] = s.Lift;
        d[o + 12] = s.AxisCos; d[o + 13] = s.AxisSin; d[o + 14] = s.SinHalf; d[o + 15] = s.CosHalf;
        d[o + 16] = s.TintR; d[o + 17] = s.TintG; d[o + 18] = s.TintB; d[o + 19] = layer == 2 ? (s.ShowFills ? 1f : 0f) : s.Amount;
        d[o + 20] = s.SectorOff; d[o + 21] = s.Magnify; d[o + 22] = s.InkMagnify; d[o + 23] = s.Strength;
        d[o + 24] = s.Wobble; d[o + 25] = s.WobblePhase; d[o + 26] = s.Profile; d[o + 27] = s.Ripple;
        d[o + 28] = s.Glint; d[o + 29] = s.Back; d[o + 30] = s.Prism; d[o + 31] = s.Thick;
    }

    /// Copies everything into `to` (no allocation).
    public void CopyTo(GpuFrame to)
    {
        Array.Copy(Data, 0, to.Data, 0, NBase * ShapeFloats);
        Array.Copy(Data, MaxShapes * ShapeFloats, to.Data, MaxShapes * ShapeFloats, NFill * ShapeFloats);
        Array.Copy(Data, 2 * MaxShapes * ShapeFloats, to.Data, 2 * MaxShapes * ShapeFloats, NLens * ShapeFloats);
        to.NBase = NBase; to.NFill = NFill; to.NLens = NLens;
        to.K = K; to.Opacity = Opacity; to.Materialise = Materialise; to.Scale = Scale; to.Rise = Rise;
        to.AnchorX = AnchorX; to.AnchorY = AnchorY; to.LightAngle = LightAngle; to.LightIntensity = LightIntensity;
        to.BloomX = BloomX; to.BloomY = BloomY; to.BloomRadius = BloomRadius; to.BloomAmount = BloomAmount;
        to.BrightTint = BrightTint; to.Shadow = Shadow; to.InkHalo = InkHalo; to.InkOpacity = InkOpacity;
        to.TintR = TintR; to.TintG = TintG; to.TintB = TintB; to.InkBase = InkBase; to.InkLens = InkLens; to.Solid = Solid;
        to.Animating = Animating;
        to.InkX = InkX; to.InkY = InkY; to.InkW = InkW; to.InkH = InkH; to.InkClip = InkClip; to.GlassOpacity = GlassOpacity;
        to.InkSplit = InkSplit; to.InkEdge = InkEdge; to.InkFeather = InkFeather; to.InkLeft = InkLeft; to.InkRight = InkRight;
        to.BeadIor = BeadIor; to.BeadShine = BeadShine; to.BeadRim = BeadRim; to.RippleSpeed = RippleSpeed; to.BeadRefl = BeadRefl;
        to.LensGlint = LensGlint; to.LensInkDx = LensInkDx; to.LensInkDy = LensInkDy; to.LensInkScale = LensInkScale; to.LensInkTurn = LensInkTurn;
        to.Smoke = Smoke; to.Dusk = Dusk; to.DuskX = DuskX; to.DuskY = DuskY; to.DuskR = DuskR;
        Array.Copy(Spr, 0, to.Spr, 0, NSprites * SpriteFloats);
        to.NSprites = NSprites;
    }
}

/// The shapes shader and its constants. One per device (GpuHost keeps the device; this follows its
/// generation). Call under GpuHost.Sync.
static class GpuShapeScene
{
    // constant slots (float4 each); the same numbers go to the shader as #defines
    const int S_Canvas = 0, S_Canvas2 = 1, S_Misc = 2, S_Level = 3, S_Light = 4, S_Bloom = 5, S_Xform = 6, S_Counts = 7,
              S_Ink = 8, S_InkSize = 9, S_Tint = 10, S_InkLens = 11, S_InkWipe = 12, S_Glass = 13, S_Glass2 = 14, S_LensInk = 15,
              S_Dusk = 16, S_Spr = 17, SprF4 = GpuFrame.SpriteFloats / 4, S_Shape = S_Spr + GpuFrame.MaxSprites * SprF4, ShapeF4 = GpuFrame.ShapeFloats / 4;
    const int NC = S_Shape + GpuFrame.MaxShapes * ShapeF4;

    /// Colour boost of the backdrop under glass, and the rim's colour split (the trial's values).
    public const float Vibrancy = 1.38f, Dispersion = 0.06f;

    static string header;
    static IntPtr ps, cb;
    static int gen = -1;
    static readonly float[] c = new float[NC * 4];

    static string Header()
    {
        if (header != null) return header;
        var sb = new StringBuilder();
        string[] names = { "S_Canvas", "S_Canvas2", "S_Misc", "S_Level", "S_Light", "S_Bloom", "S_Xform", "S_Counts", "S_Ink", "S_InkSize", "S_Tint", "S_InkLens", "S_InkWipe", "S_Glass", "S_Glass2", "S_LensInk", "S_Dusk", "S_Spr" };
        for (int i = 0; i < names.Length; i++) sb.Append("#define ").Append(names[i]).Append(' ').Append(i.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("#define S_Shape ").Append(S_Shape.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("#define SPR_F4 ").Append(SprF4).Append('\n');
        sb.Append("#define SHAPE_F4 ").Append(ShapeF4).Append('\n');
        sb.Append("#define NC ").Append(NC).Append('\n');
        header = sb.ToString();
        return header;
    }

    public static void Precompile() { GpuDevice.Bytecode("shapes.hlsl", Header(), "PS_Shapes", true); }

    static void Ensure(GpuDevice d)
    {
        if (gen == GpuHost.Generation && ps != IntPtr.Zero) return;
        ps = d.Shader("shapes.hlsl", Header(), "PS_Shapes", true);
        cb = d.ConstBuffer(NC * 16);
        gen = GpuHost.Generation;
    }

    /// The backdrop blur (Gaussian sigma, px) at a frost level 0..1: nearly sharp at 0, heavy at 1.
    public static float BlurPx(float frost, float k) { return k * (1.6f + 9f * frost + 9f * frost * frost); }

    /// Draws the frame into target (w x h pixels). sharp / blurred / lum: the backdrop chain (window-sized
    /// sharp copy, its blur at any size, the smoothed luminance); ink layers may be null.
    public static void Render(GpuDevice d, GpuFrame f, GpuTex target, int w, int h, GpuTex sharp, GpuTex blurred, GpuTex lum,
                              GpuTex inkBase, GpuTex inkLens, int inkW, int inkH, Rectangle lensAt, float level, bool solid, float time)
    {
        Ensure(d);
        var k = c;                                   // at most MaxShapes shapes in all (GpuFrame refuses more)
        Set(S_Canvas, w, h, 1f / w, 1f / h);
        Set(S_Canvas2, f.Opacity, f.InkClip, f.GlassOpacity, Math.Max(0, f.InkFeather));
        Set(S_InkWipe, f.InkSplit, f.InkEdge, f.InkLeft, f.InkRight);
        Set(S_Misc, f.K, time, f.Materialise, solid ? 1 : 0);
        Set(S_Level, level, f.BrightTint, Vibrancy, Dispersion);
        Set(S_Light, (float)Math.Cos(f.LightAngle), (float)Math.Sin(f.LightAngle), f.LightIntensity, GpuFrame.RestLight);
        Set(S_Bloom, f.BloomX, f.BloomY, Math.Max(1, f.BloomRadius), f.BloomAmount);
        Set(S_Xform, f.AnchorX, f.AnchorY, Math.Max(0.01f, f.Scale), f.Rise);
        Set(S_Counts, f.NBase, f.NFill, f.NLens, 64 * f.K);
        bool ib = f.InkBase && inkBase != null, il = f.InkLens && inkLens != null;
        Set(S_Ink, ib ? 1 : 0, il ? 1 : 0, f.InkHalo, f.InkOpacity);
        if (f.InkW > 0 && f.InkH > 0) Set(S_InkSize, f.InkX, f.InkY, f.InkW, f.InkH);
        else Set(S_InkSize, 0, 0, Math.Max(1, inkW), Math.Max(1, inkH));
        Set(S_InkLens, lensAt.X, lensAt.Y, Math.Max(1, lensAt.Width), Math.Max(1, lensAt.Height));
        Set(S_Tint, f.TintR, f.TintG, f.TintB, f.Shadow);
        Set(S_Glass, f.BeadIor, f.BeadShine, f.BeadRim, f.RippleSpeed);
        int ns = il ? f.NSprites : 0;                // sprites come from the lens-ink texture
        Set(S_Glass2, f.BeadRefl, f.LensGlint, ns, Math.Max(0, f.Smoke));
        Set(S_Dusk, f.DuskX, f.DuskY, Math.Max(1, f.DuskR), Math.Max(0, f.Dusk));
        Set(S_LensInk, f.LensInkDx, f.LensInkDy, Math.Max(0.05f, f.LensInkScale), f.LensInkTurn);
        if (ns > 0) Array.Copy(f.Spr, 0, k, S_Spr * 4, ns * GpuFrame.SpriteFloats);
        int at = S_Shape * 4, sf = GpuFrame.ShapeFloats, ms = GpuFrame.MaxShapes;
        Array.Copy(f.Data, 0, k, at, f.NBase * sf);
        Array.Copy(f.Data, ms * sf, k, at + f.NBase * sf, f.NFill * sf);
        Array.Copy(f.Data, 2 * ms * sf, k, at + (f.NBase + f.NFill) * sf, f.NLens * sf);
        d.SetConstants(cb, k, (S_Shape + (f.NBase + f.NFill + f.NLens) * ShapeF4) * 4);
        d.Pass(target, w, h, ps, cb, sharp, blurred, lum, ib ? inkBase : null, il ? inkLens : null, null);
    }

    static void Set(int slot, float x, float y, float z, float w)
    {
        int o = slot * 4;
        c[o] = x; c[o + 1] = y; c[o + 2] = z; c[o + 3] = w;
    }
}

/// A new screen grab for a GPU window that is on screen: the part the window covers is taken from the
/// backdrop it had (see LayeredOverlay.GpuBehind). Pure, self-tested.
static class BackdropPatch
{
    /// dst: the new grab of dstAt (screen px, row by row). covered: where the window is on screen.
    /// src / srcAt: the backdrop the window had (null = none). Returns how many covered pixels of
    /// dst no old backdrop knew (they stay as grabbed).
    public static int Apply(int[] dst, Rectangle dstAt, int[] src, Rectangle srcAt, Rectangle covered)
    {
        var hit = Rectangle.Intersect(dstAt, covered);
        if (hit.Width <= 0 || hit.Height <= 0) return 0;
        if (src == null || src.Length != srcAt.Width * srcAt.Height) return hit.Width * hit.Height;
        var from = Rectangle.Intersect(hit, srcAt);
        if (from.Width <= 0 || from.Height <= 0) return hit.Width * hit.Height;
        for (int y = from.Top; y < from.Bottom; y++)
            Array.Copy(src, (y - srcAt.Top) * srcAt.Width + (from.Left - srcAt.Left), dst, (y - dstAt.Top) * dstAt.Width + (from.Left - dstAt.Left), from.Width);
        return hit.Width * hit.Height - from.Width * from.Height;
    }
}
