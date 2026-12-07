// Octo - the popup falls from the top of the screen like a droplet (12-05, H9: "The notifications
// should look like it appeared from the top of the screen to say from the very top, and it should drop
// down like a droplet, and then expand").
// - Appearing: glass wells over the very top edge of the monitor, a bead swells out of it, hangs,
//   stretches into a teardrop as it lets go (the neck back to the edge thins and pinches off), falls
//   with gravity to the popup's own place, lands with a short squash (flatter and wider, then back),
//   and spreads sideways into the capsule while its symbol and words come in.
// - Leaving: the short way back. The capsule draws back into a bead, which lifts off, is taken up by
//   the edge and is gone.
// - A message that changes while the popup is up does not drop again: it keeps the width spring and
//   the small bump it always had (HudWindow.Present, MorphFrame).
// The motion is a frame program (GpuOverlay.Play): the render thread works each frame out from the time
// alone, at the display's own rate, with no UI thread in between and nothing allocated; when it ends
// the last frame - exactly the capsule at rest - stays up and nothing is drawn any more.
// To draw the fall, the popup's GPU window reaches up to the monitor's top edge (Droplet.Rows): at
// 100 % and no taskbar on top that is 2 more rows of window and of backdrop grab.
// Without the GPU, with solid glass or with animations off, the popup is what it was (Osd.cs).
using System;
using System.Drawing;
using System.Drawing.Imaging;

/// The maths of the drop. Pure, self-tested. Lengths are window px; "of R" = of the resting capsule's
/// half height (the radius of the circle it lands as).
static class Droplet
{
    // ---------------------------------------------------------------- appearing (seconds)
    /// The bead forms at the edge and swells until it lets go.
    internal const float SwellSec = 0.12f;
    /// Letting go -> landing: constant acceleration from rest (gravity).
    internal const float FallSec = 0.15f;
    internal const float LandAt = SwellSec + FallSec;
    /// The squash comes first: the capsule starts to spread this long after the landing.
    internal const float SpreadDelay = 0.055f;
    /// The sideways spring: it carries the capsule a touch past its width (~1.5 %) and settles.
    internal const float SpreadResponse = 0.30f, SpreadDamping = 0.80f;
    /// The landing: the height swings about its rest (flatter, then a touch taller, then still). The
    /// bottom has stopped; the top keeps coming down at SquashKick (of R per second).
    internal const float SquashResponse = 0.17f, SquashDamping = 0.50f, SquashKick = 6f;
    /// The landed drop fills out to the capsule's own roundness (no swing).
    internal const float FillResponse = 0.09f;
    /// After the landing: when the symbol and its chip start to come in, and for how long.
    internal const float SymbolFrom = 0.03f, SymbolSec = 0.10f;
    /// The program ends when the spread swings less than this (px); never later than MaxAppearSec.
    internal const float LandPx = 0.4f, MaxAppearSec = 0.95f, SquashSettleSec = 0.32f;

    // ---------------------------------------------------------------- sizes (of R)
    /// The drop's radius when it lets go, and when it lands.
    internal const float BeadR = 0.52f, LandR = 0.80f;
    /// The bead's centre below the edge, of its own radius: behind the edge at first, hanging at the end.
    internal const float HangFrom = -0.35f, Hang = 0.80f;
    /// At landing speed the drop is this much taller, and Narrow times that narrower (little: the
    /// teardrop is the round body and its tip, not a stretched pill).
    internal const float Stretch = 0.06f, Narrow = 0.2f;
    /// The teardrop's tip: a small circle above the body (of the body's radius), how far it stands
    /// out (of its own radius) and how far the two fuse (of the body's radius).
    internal const float TailSize = 0.42f, TailLift = 0.55f, TailReach = 0.9f;
    /// The glass welling over the edge, a shallow cap of a circle that sits behind the edge: the
    /// circle's radius at first / when it lets go, how far the cap hangs below the edge, and how far
    /// it fuses with the drop (the neck).
    internal const float PoolWide = 1.7f, PoolNarrow = 0.9f, PoolBulge = 0.20f, PoolReach = 0.60f;

    // ---------------------------------------------------------------- leaving (seconds, of R)
    /// The capsule draws back into a bead (no swing), a little thinner on the way.
    internal const float DrawResponse = 0.13f, DrawThin = 0.12f;
    /// The bead lifts off this long after the leaving began, and takes this long to be gone.
    internal const float LiftAt = 0.10f, RiseSec = 0.17f, LeaveSec = LiftAt + RiseSec;
    /// The bead as it goes into the edge, and how much taller it is at its fastest.
    internal const float LeaveR = 0.50f, RiseStretch = 0.22f;
    /// Ink easing back in after a program handed over mid-fade (a new message while the popup leaves).
    internal const float InkBackSec = 0.09f;

    // ---------------------------------------------------------------- the window
    /// A program that has not ended this long after its time is cut off (the render thread is stuck).
    internal const float LateSec = 0.40f;

    /// After repeated trouble the popup grows out of its symbol's circle again, as before, for a
    /// while (not for the rest of the run: a monitor asleep or a locked session also stops the
    /// compositor, and three popups then would otherwise have cost the drop until a restart).
    /// Self-tests set it to force the old way.
    internal static bool Off
    {
        get { return offForced || DateTime.UtcNow < offUntil; }
        set { offForced = value; if (!value) offUntil = DateTime.MinValue; }
    }
    static bool offForced;
    static DateTime offUntil = DateTime.MinValue;
    internal const int OffMinutes = 10;
    /// Plays in a row that did not finish (a play that lands sets it back to 0).
    internal static int Late;

    internal static void Trouble(string what)
    {
        Late++;
        Log.Write("app", "popup drop: " + what + (Late >= 3 ? " (off for " + OffMinutes + " minutes)" : ""));
        if (Late >= 3) { offUntil = DateTime.UtcNow.AddMinutes(OffMinutes); Late = 0; }
    }

    /// A play landed (or left) as it should.
    internal static void Played() { Late = 0; }

    /// Rows the popup's GPU window has above its plain place, so that it starts at the monitor's top
    /// edge (edgeY, screen px; int.MinValue = no drop).
    internal static int Rows(int winTop, int edgeY, float k)
    {
        if (edgeY == int.MinValue) return 0;
        // Screen coordinates already include DPI; a cap here invents an edge below the monitor top.
        return Math.Max(0, winTop - edgeY);
    }

    internal static float Clamp01(float x) { return x < 0 ? 0 : x > 1 ? 1 : x; }
    static float Smooth(float x) { return Liquid.Smooth(x); }
    static float EaseOut(float x) { x = Clamp01(x); return 1 - (1 - x) * (1 - x); }

    /// A spring let go x0 from its rest at velocity v0: where it is (from its rest) after sec seconds.
    internal static float SpringFree(float sec, float response, float damping, float x0, float v0)
    {
        if (sec <= 0) return x0;
        double w0 = 2 * Math.PI / response, z = Math.Max(0.05, Math.Min(0.999, damping)), wd = w0 * Math.Sqrt(1 - z * z);
        return (float)(Math.Exp(-z * w0 * sec) * (x0 * Math.Cos(wd * sec) + (v0 + z * w0 * x0) / wd * Math.Sin(wd * sec)));
    }

    /// The speed of Lg.SpringStep (of its way per second).
    internal static float SpringVel(float sec, float response, float damping)
    {
        if (sec <= 0) return 0;
        double w0 = 2 * Math.PI / response, z = Math.Max(0.05, Math.Min(0.999, damping)), wd = w0 * Math.Sqrt(1 - z * z);
        return (float)(w0 * w0 / wd * Math.Exp(-z * w0 * sec) * Math.Sin(wd * sec));
    }

    /// The drop's radius t seconds into the appearance, of R (until it lands): it swells at the edge,
    /// and goes on growing a little while it falls.
    internal static float Radius(float t)
    {
        float from = SwellSec * 0.6f;
        return BeadR * EaseOut(t / SwellSec) + (LandR - BeadR) * Smooth((t - from) / (LandAt - from));
    }

    /// How long the appearance of this capsule takes: until the spread has settled.
    internal static float AppearSec(RectangleF rest)
    {
        float span = Math.Max(0, (rest.Width - rest.Height) / 2);
        float spread = SpreadDelay + Liquid.Settle(span, SpreadResponse, SpreadDamping, LandPx);
        return Math.Min(MaxAppearSec, LandAt + Math.Max(SquashSettleSec, spread));
    }

    /// When the words are readable (their opacity reaches 0.8): seconds into the appearance.
    internal static float ReadableAt(RectangleF rest)
    {
        var p = new DropPose();
        float end = AppearSec(rest);
        for (float t = LandAt; t < end; t += 0.002f)
        {
            Appear(t, rest.X + rest.Width / 2, 0, rest, p);
            if (p.Words >= 0.8f) return t;
        }
        return end;
    }

    /// The appearance t seconds in, for a capsule that rests at `rest` under an edge at y = top
    /// (cx = its centre line). Arithmetic only: the render thread calls it for every frame.
    internal static void Appear(float t, float cx, float top, RectangleF rest, DropPose p)
    {
        float R = rest.Height / 2, cy = rest.Y + R, half = Math.Max(R, rest.Width / 2);
        if (t < 0) t = 0;
        p.Reset();
        p.Cx = cx;
        // how it lands: LandR across, stretched by its speed, its bottom on the capsule's own bottom line
        float rL = R * LandR, hyL = rL * (1 + Stretch), hxL = rL * (1 - Narrow * Stretch);
        if (t < LandAt)
        {
            float x = Math.Min(1f, t / SwellSec), u = Clamp01((t - SwellSec) / FallSec);
            float r = R * Radius(t);
            float st = Stretch * u;                               // taller with its speed (which grows with u)
            p.Hy = r * (1 + st);
            p.Hx = r * (1 - Narrow * st);
            // hanging: its centre comes out from behind the edge as it swells. Falling: u * u, constant
            // acceleration from rest
            float hang = top + r * (HangFrom + (Hang - HangFrom) * Smooth(x));
            p.Cy = hang + (cy + R - hyL - (top + rL * Hang)) * u * u;
            // the teardrop's tip: what is left of the neck, taken up by the drop before it lands
            float tl = Smooth((u - 0.10f) / 0.35f) * (1 - Smooth((u - 0.80f) / 0.20f));
            if (tl > 0.02f)
            {
                // as it goes, the tip sinks into the body while the two stay fused (a tip that only
                // shrank in place stood out as a separate knob just before the landing)
                p.TailR = r * TailSize * tl;
                p.TailY = p.Cy - p.Hy - p.TailR * TailLift * tl;
                p.TailMerge = r * TailReach * Math.Min(1f, 2.5f * tl);
            }
            // the glass at the edge: wells up with the bead, holds on to it (the neck), lets go and
            // draws back behind the edge
            float up = Smooth(t / (SwellSec * 0.6f)), down = Smooth((u - 0.45f) / 0.45f);
            if (up > 0 && down < 1)
            {
                p.PoolR = R * (PoolWide - (PoolWide - PoolNarrow) * Smooth(u / 0.7f));
                p.PoolY = top - p.PoolR + R * PoolBulge * up * (1 - down) - (R * 0.15f + 2) * down;
                p.PoolMerge = R * PoolReach * up * (1 - down);
            }
            p.Shadow = Smooth((r / R - 0.15f) / 0.6f);
            return;
        }
        float s = t - LandAt;
        p.Landed = true;
        // the landing: the bottom stands, the height swings (flatter first); what it loses in height
        // it gains in width while it fills out to the full circle
        float q = 1 + SpringFree(s, SquashResponse, SquashDamping, hyL / R - 1, -SquashKick);
        float a0 = hxL * hyL / (R * R), area = a0 + (1 - a0) * Lg.SpringStep(s, FillResponse, 0.999f);
        // then it spreads sideways into the capsule, a little thinner while it is fast (as it always was)
        float spread = Lg.SpringStep(s - SpreadDelay, SpreadResponse, SpreadDamping);
        float thin = HudWindow.Squash(SpringVel(s - SpreadDelay, SpreadResponse, SpreadDamping));
        p.Hx = R * area / q + (half - R) * spread;
        p.Hy = R * q * (1 - thin);
        p.Cy = cy + R * (1 - q);
        p.Symbol = p.Chip = Smooth((s - SymbolFrom) / SymbolSec);
        p.Words = HudWindow.WordsAlpha(2 * p.Hx, rest.Width, rest.Height);
        p.Shadow = 1;
    }

    /// The leaving t seconds in, from a capsule w0 wide at its place.
    internal static void Leave(float t, float cx, float top, RectangleF rest, float w0, DropPose p)
    {
        float R = rest.Height / 2, cy = rest.Y + R, half0 = Math.Max(R, w0 / 2);
        if (t < 0) t = 0;
        p.Reset();
        p.Cx = cx;
        p.Landed = true;
        // the capsule draws back into a bead ...
        float back = Lg.SpringStep(t, DrawResponse, 0.999f);
        float thin = DrawThin * Smooth(t / 0.035f) * (1 - back);
        // ... which lifts off and goes up into the edge, quicker and quicker, smaller as it goes
        float v = Clamp01((t - LiftAt) / RiseSec);
        float r = R * (1 - (1 - LeaveR) * Smooth(v));
        float st = RiseStretch * v;
        p.Hy = r * (1 + st) * (1 - thin);
        p.Hx = r * (1 - Narrow * st) + (half0 - R) * (1 - back);
        float gone = top - R * LeaveR * (1 + RiseStretch) - R * 0.1f - 2;      // out of sight behind the edge
        p.Cy = cy + (gone - cy) * v * v;
        p.Lifted = v > 0;
        // the edge reaches down for it, takes it up and is flat again
        float up = Smooth((v - 0.25f) / 0.35f), down = Smooth((v - 0.80f) / 0.20f);
        if (up > 0 && down < 1)
        {
            p.PoolR = R * (PoolNarrow + (PoolWide - PoolNarrow) * 0.5f * up);
            p.PoolY = top - p.PoolR + R * PoolBulge * up * (1 - down) - (R * 0.15f + 2) * down;
            p.PoolMerge = R * PoolReach * up * (1 - down);
        }
        p.Symbol = p.Chip = 1 - Smooth((t - 0.02f) / 0.07f);
        p.Words = HudWindow.WordsAlpha(2 * p.Hx, rest.Width, rest.Height) * (1 - Smooth(t / 0.06f));
        p.Shadow = 1 - Smooth((v - 0.15f) / 0.6f);
    }

    /// The moment of the fall at which the drop's centre is at y (a bead on its way up that turns
    /// round for a new message): 0 .. LandAt.
    internal static float AppearTimeAt(float y, float cx, float top, RectangleF rest)
    {
        var p = new DropPose();
        float lo = 0, hi = LandAt;
        for (int i = 0; i < 24; i++)
        {
            float mid = (lo + hi) / 2;
            Appear(mid, cx, top, rest, p);
            if (p.Cy < y) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    /// The same, for a bead at height y that is hy tall (half): the moment of the fall nearest to
    /// both (matching the height alone made the bead shrink by a third in one frame when it turned
    /// round right after lifting off). Size counts double: a jump in size reads worse than one in place.
    internal static float AppearTimeAt(float y, float hy, float cx, float top, RectangleF rest)
    {
        if (hy <= 0) return AppearTimeAt(y, cx, top, rest);
        var p = new DropPose();
        float best = 0, err = float.MaxValue;
        const int N = 96;
        for (int i = 0; i <= N; i++)
        {
            float t = LandAt * i / N;
            Appear(t, cx, top, rest, p);
            float e = Math.Abs(p.Cy - y) + 2 * Math.Abs(p.Hy - hy);
            if (e < err) { err = e; best = t; }
        }
        // then finer, around the best sample (a 96th of the fall is a few px at full speed)
        float lo = Math.Max(0, best - LandAt / N), hi = Math.Min(LandAt, best + LandAt / N);
        for (int i = 0; i < 20; i++)
        {
            float a = lo + (hi - lo) / 3, b = hi - (hi - lo) / 3;
            Appear(a, cx, top, rest, p); float ea = Math.Abs(p.Cy - y) + 2 * Math.Abs(p.Hy - hy);
            Appear(b, cx, top, rest, p); float eb = Math.Abs(p.Cy - y) + 2 * Math.Abs(p.Hy - hy);
            if (ea < eb) hi = b; else lo = a;
        }
        float tf = (lo + hi) / 2;
        Appear(tf, cx, top, rest, p);
        return Math.Abs(p.Cy - y) + 2 * Math.Abs(p.Hy - hy) <= err ? tf : best;
    }
}

/// Where the drop is at one moment (Droplet.Appear / Leave fill it).
sealed class DropPose
{
    public float Cx, Cy, Hx, Hy;             // the body: centre and half size (a capsule: as round as its smaller half)
    public float TailY, TailR, TailMerge;    // the teardrop's tip, a circle above the body (TailR = 0: none)
    public float PoolY, PoolR, PoolMerge;    // the glass at the edge: a circle's centre y and radius (PoolR = 0: none)
    public float Shadow;                     // 0..1 of the popup's own shadow
    public float Symbol, Words, Chip;        // content: opacity of the symbol / the words, how far the chip has budded
    public bool Landed, Lifted;              // at its place (landing, spreading, drawing back) / on its way up

    public void Reset()
    {
        Cx = Cy = Hx = Hy = TailY = TailR = TailMerge = PoolY = PoolR = PoolMerge = Shadow = Symbol = Words = Chip = 0;
        Landed = Lifted = false;
    }

    public RectangleF Body { get { return new RectangleF(Cx - Hx, Cy - Hy, 2 * Hx, 2 * Hy); } }
}

/// One play of the drop: what the render thread turns into a frame for a time. Filled by the UI
/// thread before it is played, then left alone (a new message or a turn-round plays another one).
sealed class DropPlay
{
    public const int Appear = 0, Leave = 1;
    public int Mode;
    /// Window px: the capsule at rest, its centre line, the edge it drops from.
    public RectangleF Rest;
    public float Cx, Top, K = 1;
    /// Round 8 (H9 12-07, the tray's cards): the drop rises out of an edge BELOW the capsule (Top is that
    /// edge, the window's bottom row) - Droplet's motion turned upside down, so the glass wells up out of
    /// the taskbar, rises, lands against its place and spreads.
    public bool Up;
    /// Clear crystal glass (HudWindow.ClearGlass) instead of the popup's tinted capsule.
    public bool Clear;
    /// Seconds: where in the motion the first frame is (a drop that goes on as another message), and its end.
    public float T0, Sec;
    /// Leave: the width the capsule draws back from.
    public float W0;
    /// The ink picture's size (laid out for the capsule at rest; see HudArt.DropFrame).
    public float InkW, InkH;
    // where it is (the render thread writes, the UI thread reads for a handover: a frame late is fine)
    public volatile float NowT, NowW, NowY, NowH, NowInk;
    public volatile bool Landed, Lifted;
    public readonly Func<GpuFrame, double, bool> Step;
    readonly DropPose pose = new DropPose();

    public DropPlay() { Step = Run; }

    bool Run(GpuFrame f, double seconds) { return Fill(f, (float)seconds); }

    /// The frame t seconds after the play began. False = this was the last one. Arithmetic only.
    internal bool Fill(GpuFrame f, float t)
    {
        t += T0;
        bool more = t < Sec;
        NowT = t;
        if (Mode == Appear)
        {
            if (!more)
            {
                // exactly the capsule at rest: this frame stays up, and nothing is drawn after it
                HudArt.RestFrame(f, Rest, K, Clear);
                NowW = Rest.Width; NowY = Rest.Y + Rest.Height / 2; NowH = Rest.Height / 2; NowInk = 1; Landed = true;
                return false;
            }
            if (Up) { Droplet.Appear(t, Cx, 0, Flip(Rest, Top), pose); Flip(pose, Top); }
            else Droplet.Appear(t, Cx, Top, Rest, pose);
        }
        else
        {
            if (!more)
            {
                HudArt.Neutral(f);
                f.Clear();
                f.K = K;
                f.Opacity = 0;
                // gone behind the edge (a new message now drops from the very start)
                NowW = Rest.Height; NowY = Up ? Top + Rest.Height : Top - Rest.Height; NowH = 0; NowInk = 0; Lifted = true;
                return false;
            }
            if (Up) { Droplet.Leave(t, Cx, 0, Flip(Rest, Top), W0, pose); Flip(pose, Top); }
            else Droplet.Leave(t, Cx, Top, Rest, W0, pose);
        }
        HudArt.DropFrame(f, pose, Rest, K, InkW, InkH, Clear);
        NowW = 2 * pose.Hx; NowY = pose.Cy; NowH = pose.Hy; NowInk = pose.Symbol; Landed = pose.Landed; Lifted = pose.Lifted;
        return true;
    }

    /// A rectangle upside down about y = m / 2 (the rising drop works in a world where its edge is y = 0).
    internal static RectangleF Flip(RectangleF r, float m) { return new RectangleF(r.X, m - r.Bottom, r.Width, r.Height); }

    /// The pose of the upside-down world brought back (sizes stand; heights are mirrored).
    internal static void Flip(DropPose p, float m)
    {
        p.Cy = m - p.Cy;
        if (p.TailR > 0) p.TailY = m - p.TailY;
        if (p.PoolR > 0) p.PoolY = m - p.PoolY;
    }

    /// Where in the appearance a bead at height y (window px), hy tall (half), is: for a turn-round.
    internal float AppearTimeAt(float y, float hy, RectangleF rest)
    {
        if (Up) return Droplet.AppearTimeAt(Top - y, hy, rest.X + rest.Width / 2, 0, Flip(rest, Top));
        return Droplet.AppearTimeAt(y, hy, rest.X + rest.Width / 2, 0, rest);
    }
}

static partial class HudArt
{
    /// Every setting of a frame that is not its shapes, as a popup at rest has it.
    internal static void Neutral(GpuFrame f)
    {
        f.K = 1; f.Opacity = 1; f.Materialise = 1; f.Scale = 1; f.Rise = 0; f.AnchorX = 0; f.AnchorY = 0;
        f.LightAngle = GpuFrame.RestLight; f.LightIntensity = 1;
        f.BloomX = 0; f.BloomY = 0; f.BloomRadius = 0; f.BloomAmount = 0;
        f.BrightTint = 1; f.Shadow = 1; f.InkHalo = 1; f.InkOpacity = 1;
        f.TintR = 28 / 255f; f.TintG = 28 / 255f; f.TintB = 30 / 255f;
        f.InkBase = false; f.InkLens = false;
        f.InkX = 0; f.InkY = 0; f.InkW = 0; f.InkH = 0; f.InkClip = 0; f.GlassOpacity = 1;
        f.InkSplit = 0; f.InkEdge = 0; f.InkFeather = 0; f.InkLeft = 1; f.InkRight = 1;
        f.Solid = false; f.Animating = false;
        f.Smoke = 0; f.Dusk = 0;
    }

    /// The popup at rest, whatever the frame held before: the last frame of its drop.
    internal static void RestFrame(GpuFrame f, RectangleF rest, float k) { RestFrame(f, rest, k, false); }

    internal static void RestFrame(GpuFrame f, RectangleF rest, float k, bool clear)
    {
        Neutral(f);
        GpuShapes(f, rest, k, clear);
    }

    /// One frame of the drop: the body (the capsule's own glass), its tip and the glass at the edge,
    /// fused; the chip budding under the symbol; and the ink. The ink picture is laid out for the
    /// capsule at rest: it rides the body's left end and follows its height, the symbol left of the
    /// split shows at pose.Symbol, and the words right of it at pose.Words, uncovered as the body's
    /// right end moves out past them (GpuFrame.InkSplit ...). Nothing is allocated.
    internal static void DropFrame(GpuFrame f, DropPose p, RectangleF rest, float k, float inkW, float inkH)
    {
        DropFrame(f, p, rest, k, inkW, inkH, false);
    }

    /// clear: the tray's cards - every piece of the drop is clear crystal like the card at rest.
    internal static void DropFrame(GpuFrame f, DropPose p, RectangleF rest, float k, float inkW, float inkH, bool clear)
    {
        Neutral(f);
        f.Clear();
        f.K = k;
        float bezel = Pill.Bezel * k, refract = Pill.Refract * k;
        var body = GpuShape.Capsule(p.Body).Glass(bezel, refract);
        body.Amount = Pill.TintScale;
        if (clear) ClearBody(ref body, p.Body, k);
        f.Base(body);
        if (p.TailR > 0)
        {
            var tail = GpuShape.Circle(p.Cx, p.TailY, p.TailR).Glass(bezel, refract);
            tail.Amount = Pill.TintScale;
            if (clear) ClearBody(ref tail, new RectangleF(p.Cx - p.TailR, p.TailY - p.TailR, 2 * p.TailR, 2 * p.TailR), k);
            tail.Merge = p.TailMerge;
            f.Base(tail);
        }
        if (p.PoolR > 0)
        {
            var pool = GpuShape.Circle(p.Cx, p.PoolY, p.PoolR).Glass(bezel, refract);
            pool.Amount = Pill.TintScale;
            if (clear) ClearBody(ref pool, new RectangleF(p.Cx - p.PoolR, p.PoolY - p.PoolR, 2 * p.PoolR, 2 * p.PoolR), k);
            pool.Merge = p.PoolMerge;
            f.Base(pool);
        }
        float left = p.Cx - p.Hx, chip = rest.Height - 2 * Inset * k;
        if (p.Chip > 0.01f)
        {
            var ch = GpuShape.Circle(left + Inset * k + chip / 2, p.Cy, chip / 2).Glass(4 * k, 2 * k);
            ch.Strength = 0.13f;
            ch.Presence = p.Chip;
            f.Fill(ch);
        }
        f.Shadow = p.Shadow * (clear ? 0.45f : 1);
        f.InkBase = inkW > 0 && (p.Symbol > 0.003f || p.Words > 0.003f);
        f.InkLens = false;
        f.InkHalo = clear ? ClearHalo : 0.6f;
        f.InkX = left - rest.X; f.InkY = p.Cy - (rest.Y + rest.Height / 2); f.InkW = inkW; f.InkH = inkH;
        f.InkSplit = left + rest.Height + 1 * k;
        f.InkEdge = p.Cx + p.Hx - 10 * k;
        f.InkFeather = 8 * k;
        f.InkLeft = p.Symbol;
        f.InkRight = p.Words;
    }

    /// The popup's window with `rows` more rows on top (the monitor's top edge is its first row), and
    /// the capsule's place in it.
    internal static Size DropWindow(SizeF cap, float k, int rows)
    {
        var ws = WindowSize(cap, k);
        return new Size(ws.Width, ws.Height + rows);
    }

    internal static RectangleF DropCapsule(SizeF cap, float k, int rows)
    {
        var r = CapsuleIn(cap, k);
        r.Y += rows;
        return r;
    }

    /// A play for this card in a window of DropWindow's size (previews, tests; the popup makes its own).
    internal static DropPlay DropFor(SizeF cap, float k, int rows, int mode, float w0)
    {
        var ws = DropWindow(cap, k, rows);
        var p = new DropPlay();
        p.Mode = mode;
        p.K = k;
        p.Rest = DropCapsule(cap, k, rows);
        p.Cx = p.Rest.X + p.Rest.Width / 2;
        p.Top = 0;
        p.W0 = w0 > 0 ? w0 : cap.Width;
        p.InkW = ws.Width; p.InkH = ws.Height;
        p.Sec = mode == DropPlay.Appear ? Droplet.AppearSec(p.Rest) : Droplet.LeaveSec;
        return p;
    }

    /// One frame of the drop as a picture, offscreen (previews, tests): the window of DropWindow's
    /// size over backdrop (its BGRA pixels, or null = solid glass). Null when the GPU is not available.
    public static Bitmap RenderDrop(Card c, SizeF cap, float k, int rows, int[] backdrop, int mode, float t)
    {
        var ws = DropWindow(cap, k, rows);
        var play = DropFor(cap, k, rows, mode, 0);
        var f = new GpuFrame();
        play.Fill(f, t);
        using (var ink = new Bitmap(ws.Width, ws.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(ink)) { g.Clear(Color.Transparent); Draw(g, c, play.Rest, null, 0.35f, k, false); }
            return GpuCanvas.Offscreen(ws.Width, ws.Height, backdrop, Glass.Pixels(ink, PixelFormat.Format32bppPArgb), null, f);
        }
    }

    /// Round 8 (previews, tests): the same, rising out of an edge below the card (a bottom taskbar):
    /// the window upside down, its extra rows under the capsule, clear glass as the tray's cards have it.
    public static Bitmap RenderDropUp(Card c, SizeF cap, float k, int rows, int[] backdrop, int mode, float t)
    {
        var ws = DropWindow(cap, k, rows);
        var play = DropFor(cap, k, rows, mode, 0);
        play.Rest = DropPlay.Flip(play.Rest, ws.Height);
        play.Top = ws.Height;
        play.Up = true;
        play.Clear = true;
        var f = new GpuFrame();
        play.Fill(f, t);
        using (var ink = new Bitmap(ws.Width, ws.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(ink)) { g.Clear(Color.Transparent); Draw(g, c, play.Rest, null, 0.35f, k, false); }
            return GpuCanvas.Offscreen(ws.Width, ws.Height, backdrop, Glass.Pixels(ink, PixelFormat.Format32bppPArgb), null, f);
        }
    }
}

abstract partial class HudWindow
{
    /// The monitor's top edge the popup drops from (screen px y; the popup sets it before Present).
    /// int.MinValue = this window does not drop (the tray card).
    protected int DropFromY = int.MinValue;
    /// Round 8: DropFromY is an edge BELOW the card (a bottom taskbar's top): the drop rises out of it.
    protected bool DropUp;
    int gpuRows;                             // rows the GPU window has above its plain place (Droplet.Rows)
    int gpuEdge = -1;                        // DropUp: the edge's row in the GPU window (its last row + 1)
    DropPlay play;                           // the program that plays (dropPhase != 0)
    int dropPhase;                           // 0 = none, 1 = dropping in, 2 = on its way out
    double playStart;                        // clock seconds at the program's t = 0
    bool dismissWaits;                       // Dismiss came while it was dropping in: it leaves once it has landed
    bool upHidden;                           // self-test (TestHidden): a card is "up" though the window never shows
    float inkIn = 1;                         // the ink's opacity after a program handed over mid-fade (eases back to 1)
    Rectangle playMonitor;                   // the monitor the program plays on (a message on another one starts afresh)

    /// On screen (or, in a self-test, as good as).
    bool Up { get { return Visible || TestHidden && upHidden; } }

    /// The capsule's place in the window as it is shown (the GPU window has gpuRows on top).
    protected RectangleF CapIn()
    {
        var r = HudArt.CapsuleIn(lastCap, lastK);
        r.Y += gpuRows;
        return r;
    }

    /// How a message comes up on the GPU. 1 = as a drop, from t0 seconds into its fall. 0 = the way it
    /// always did (grows from the width that is up, or snaps): a program that was playing has been
    /// ended, and widthNow / inkIn say where it was.
    int DropHow(bool up, bool animate, float from, out float t0)
    {
        t0 = 0;
        int was = dropPhase;
        var old = play;
        var ov = Gpu;
        bool can = Morph && DropFromY != int.MinValue && (!DropUp || gpuEdge > 0) && animate && from < 1f && ov != null && !ov.Failed && !Droplet.Off;
        // a message on another monitor while one plays: that drop is not carried over (it would
        // appear half fallen, in mid-air, on the new monitor)
        bool here = was == 0 || System.Windows.Forms.Screen.FromRectangle(lastWin).Bounds == playMonitor;
        if (can && here)
        {
            if (was == 0 && (!up || closing && alpha <= 0.02f)) return 1;      // not there: it drops
            if (was == 1 && !old.Landed) { t0 = Math.Min(old.NowT, Droplet.LandAt); return 1; }     // still falling: the same drop lands as the new message
            if (was == 2 && old.Lifted)
            {
                // on its way up: it turns round where it is, at its size
                t0 = old.AppearTimeAt(old.NowY, old.NowH, CapIn());
                return 1;
            }
        }
        if (can && !here && was != 0)
        {
            EndPlay();
            HideNow();                       // gone from the old monitor; the new message drops from the start
            return 1;
        }
        if (was != 0)
        {
            EndPlay();
            widthNow = Math.Max(lastCap.Height, old.NowW);
            inkIn = animate ? Droplet.Clamp01(old.NowInk) : 1;
            alpha = 1f;
            scale.Snap(1f);
            closing = false;
        }
        return 0;
    }

    /// Plays the appearance (the ink staged by PresentGpu goes up with its first frame).
    void DropIn(float t0)
    {
        var ov = Gpu;
        if (ov == null) return;
        GpuShow(LiveGlass);
        var p = new DropPlay();              // a new one for every play: the render thread may still be inside a step of the one before
        p.Mode = DropPlay.Appear;
        p.K = lastK;
        p.Rest = CapIn();
        p.Cx = p.Rest.X + p.Rest.Width / 2;
        Edge(p);
        p.T0 = t0;
        p.W0 = lastCap.Width;
        p.InkW = hudInk.Width; p.InkH = hudInk.Height;
        p.Sec = Droplet.AppearSec(p.Rest);
        play = p;
        playMonitor = System.Windows.Forms.Screen.FromRectangle(lastWin).Bounds;
        dropPhase = 1;
        dismissWaits = false;
        inkIn = 1;
        playStart = clock.Elapsed.TotalSeconds - t0;
        playPresented = System.Threading.Interlocked.Read(ref ov.Presented);
        hudMoving = false;
        ov.Play(p.Step);
        anim.Start();                        // while a program plays the timer is only its watchdog (DropWatch)
    }

    /// Plays the leaving, from the capsule as wide as it is now. False: not possible, leave the old way.
    bool DropOut()
    {
        var ov = Gpu;
        if (ov == null || ov.Failed || hudInk == null || !Morph || DropFromY == int.MinValue || DropUp && gpuEdge <= 0 || Droplet.Off) return false;
        GpuShow(LiveGlass);
        var p = new DropPlay();
        p.Mode = DropPlay.Leave;
        p.K = lastK;
        p.Rest = CapIn();
        p.Cx = p.Rest.X + p.Rest.Width / 2;
        Edge(p);
        p.W0 = Math.Max(lastCap.Height, Math.Min(widthNow > 0 ? widthNow : lastCap.Width, lastWin.Width - 8 * lastK));
        p.InkW = hudInk.Width; p.InkH = hudInk.Height;
        p.Sec = Droplet.LeaveSec;
        playMonitor = System.Windows.Forms.Screen.FromRectangle(lastWin).Bounds;
        closing = true;
        alphaWant = 0f;
        alpha = 1f;
        scale.Snap(1f);
        grow.Snap(1f);
        hudMoving = false;
        // the program lays out the whole ink itself; mid-morph the GPU has a cut of it (MorphFrame)
        QuickGpu.Send(ov, hudInk, false);
        hudShownW = -1;
        play = p;
        dropPhase = 2;
        dismissWaits = false;
        playStart = clock.Elapsed.TotalSeconds;
        playPresented = System.Threading.Interlocked.Read(ref ov.Presented);
        ov.Play(p.Step);
        anim.Start();
        return true;
    }

    /// Where the play's edge is: the window's first row (a drop from the top), or the row under its last
    /// (a drop that rises out of the taskbar); and its glass.
    void Edge(DropPlay p)
    {
        p.Up = DropUp && gpuEdge > 0;
        p.Top = p.Up ? gpuEdge : 0;
        p.Clear = ClearGlass;
    }

    /// Ends the program that plays (its last frame stays up until the next Submit).
    void EndPlay()
    {
        var ov = Gpu;
        if (dropPhase != 0 && ov != null) ov.StopPlay();
        dropPhase = 0;
        play = null;
        dismissWaits = false;
    }

    /// The render thread played a program's last frame.
    protected override void OnGpuPlayed()
    {
        var ov = Gpu;
        if (dropPhase == 0 || ov == null || ov.Playing) return;          // from a program this one took over from
        int was = dropPhase;
        bool leave = dismissWaits;
        dropPhase = 0;
        play = null;
        dismissWaits = false;
        Droplet.Played();
        if (was == 2) { HideNow(); return; }
        // landed: the capsule at rest is up; nothing moves and nothing is drawn from here
        anim.Stop();
        hudMoving = false;
        if (leave) Withdraw();
    }

    /// The timer while a program plays: the render thread never said "played" (a stuck GPU, a hidden
    /// compositor). The popup is never left half way: it ends at rest, or is gone.
    void DropWatch()
    {
        if (play == null) { dropPhase = 0; return; }
        if (clock.Elapsed.TotalSeconds - playStart < play.Sec + Droplet.LateSec) return;
        int was = dropPhase;
        bool leave = dismissWaits;
        var ov = Gpu;
        bool drew = ov != null && !ov.Failed && System.Threading.Interlocked.Read(ref ov.Presented) != playPresented;
        if (drew) Log.Write("app", "popup drop: a play ran late (phase " + was + "), cut short");
        else if (ov == null || ov.Failed) Log.Write("app", "popup drop: the GPU link failed during a play (phase " + was + ")");   // the GPU's own fallback deals with that
        else Droplet.Trouble("a play did not finish in time (phase " + was + ")");
        EndPlay();
        if (was == 2 || leave) { HideNow(); return; }
        anim.Stop();
        hudMoving = false;
        Frame();                             // the capsule at rest, by the UI thread's own frame
    }
    long playPresented;                      // the link's frame count when the program began (did it draw at all?)

    // ---- self-test
    internal bool DroppingForTest { get { return dropPhase == 1; } }
    internal bool LeavingForTest { get { return dropPhase == 2; } }
    internal DropPlay PlayForTest { get { return play; } }
    internal int RowsForTest { get { return gpuRows; } }
    internal RectangleF CapsuleForTest { get { return CapIn(); } }
    internal bool UpHiddenForTest { get { return Up; } }

    /// How much later than its "shown" moment a message that is dropping in can be read (ms): its
    /// display time counts from there, or a short message left the moment it landed.
    protected int ReadableDelayMs()
    {
        var p = play;
        if (dropPhase != 1 || p == null) return 0;
        return (int)Math.Max(0, (Droplet.ReadableAt(p.Rest) - p.T0) * 1000);
    }
    /// Dismiss() for a window that a test keeps off the screen.
    internal void DismissForTest() { if (Up) Withdraw(); }
}
