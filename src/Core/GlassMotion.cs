// Grip - the liquid glass's motion values (round 7, H9 12-06): how jiggly, how watery, how bright the
// glint, plus every finer value behind them. Two separate sets, one for the quick menu and one for the
// keyboard, kept in octo.ini [glass] as menu_<key> / keyboard_<key>. Settings > General > Appearance
// shows Jiggle / Texture / Highlight for each, the rest in a collapsed Advanced card with Reset.
//
// GlassWob is one element's water: a damped oscillator for its outline (x), one for its swell (s), the
// outline's phase and a ripple that dies away. Ported from design/round7-bead-mockup.html, which H9
// tuned: the numbers below are its defaults.
using System;
using System.Globalization;

/// One value: its ini key, label, range, step, default and the card it sits in.
sealed class GlassValue
{
    public readonly string Key, Label, Group, Hint;
    public readonly float Min, Max, Step, Default;
    public GlassValue(string key, string label, float min, float max, float step, float dflt, string group, string hint)
    {
        Key = key; Label = label; Min = min; Max = max; Step = step; Default = dflt; Group = group; Hint = hint;
    }
    public int Places { get { return Step >= 1 ? 0 : Step >= 0.1f ? 1 : Step >= 0.01f ? 2 : 3; } }
}

/// One set of values (the quick menu's or the keyboard's). Read on the UI thread.
sealed class GlassSet
{
    public readonly string Prefix;
    public readonly float[] V;

    public GlassSet(string prefix)
    {
        Prefix = prefix;
        V = new float[GlassValues.All.Length];
        Reset();
    }

    public void Reset() { for (int i = 0; i < V.Length; i++) V[i] = GlassValues.All[i].Default; }

    // the indices, in the order of GlassValues.All
    public const int Jiggle = 0, Texture = 1, Highlight = 2, Wobble = 3, Splash = 4, Overshoot = 5, WaterHz = 6, HoneyHz = 7,
                     WaterSettle = 8, HoneySettle = 9, BreathSec = 10, BreathSize = 11, Drift = 12, RippleSpeed = 13, RippleSize = 14,
                     RestRipple = 15, GlintSize = 16, RimGlint = 17, Magnify = 18, Prism = 19, Glow = 20, Thickness = 21;

    /// 0..1: how far a touch moves things (low = a quiver, high = a splash).
    public float Jig { get { return V[Jiggle] / 100f; } }
    /// 0 = watery .. 1 = honey.
    public float Visc { get { return V[Texture] / 100f; } }
    /// The front glint's strength: 1 at the default 60.
    public float Glint { get { return V[Highlight] / 60f; } }

    public static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
    /// Angular frequency of a wobble (rad/s).
    public float Omega { get { return (float)(2 * Math.PI) * Lerp(V[WaterHz], V[HoneyHz], Visc); } }
    /// Damping ratio of a wobble.
    public float Zeta { get { return Lerp(V[WaterSettle], V[HoneySettle], Visc); } }
    /// How fast ripples run out (rad/s of phase).
    public float RipSpeed { get { return V[RippleSpeed] * Lerp(1, 0.36f, Visc); } }
    /// How much an element breathes at this jiggle.
    public float BreathAmount { get { return 0.25f + 1.5f * Jig; } }

    /// The set as one line for octo.ini / a log: "jiggle=50 texture=20 ..."
    public string Text()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < V.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(GlassValues.All[i].Key).Append('=').Append(Format(i, V[i]));
        }
        return sb.ToString();
    }

    public static string Format(int i, float v) { return Math.Round(v, GlassValues.All[i].Places).ToString(CultureInfo.InvariantCulture); }
}

static class GlassValues
{
    public static readonly GlassValue[] All =
    {
        new GlassValue("jiggle",       "Jiggle",          0,    100, 1,     50,   "main",      "How far things move: low a quiver, high a splash"),
        new GlassValue("texture",      "Texture",         0,    100, 1,     20,   "main",      "Watery to thick like honey"),
        new GlassValue("highlight",    "Highlight",       0,    100, 1,     60,   "main",      "The glint on the front, so you can see it move"),
        new GlassValue("wobble",       "Wobble size",     0,    3,   0.05f, 1,    "Motion",    "How far the outline moves when touched (x)"),
        new GlassValue("splash",       "Splash size",     0,    3,   0.05f, 1,    "Motion",    "How much it swells on a touch at high Jiggle (x)"),
        new GlassValue("overshoot",    "Open overshoot",  0,    2,   0.05f, 1,    "Motion",    "How far it overshoots as it grows from the drop (x)"),
        new GlassValue("water_hz",     "Bounce, watery",  0.5f, 6,   0.1f,  2.7f, "Motion",    "Wobbles per second at Texture 0"),
        new GlassValue("honey_hz",     "Bounce, honey",   0.2f, 3,   0.05f, 0.9f, "Motion",    "Wobbles per second at Texture 100"),
        new GlassValue("water_settle", "Settle, watery",  0.02f, 1,  0.01f, 0.13f, "Motion",   "Damping at Texture 0 (low rings on)"),
        new GlassValue("honey_settle", "Settle, honey",   0.1f, 1.5f, 0.01f, 0.85f, "Motion",  "Damping at Texture 100"),
        new GlassValue("breath_sec",   "Breath length",   1,    8,   0.1f,  3.1f, "Breathing", "Seconds per breath"),
        new GlassValue("breath_size",  "Breath size",     0,    6,   0.1f,  1.8f, "Breathing", "Percent it swells per breath (at Jiggle 50)"),
        new GlassValue("drift",        "Outline drift",   0,    3,   0.05f, 1,    "Breathing", "How much the outline drifts at rest (x)"),
        new GlassValue("ripple_speed", "Ripple speed",    1,    20,  0.5f,  11,   "Ripples",   "How fast ripples run out (watery)"),
        new GlassValue("ripple_size",  "Ripple strength", 0,    3,   0.05f, 1,    "Ripples",   "How much a ripple bends the light (x)"),
        new GlassValue("rest_ripple",  "Ripple at rest",  0,    3,   0.05f, 1,    "Ripples",   "The faint ripple that keeps moving (x)"),
        new GlassValue("glint_size",   "Glint sharpness", 10,   200, 1,     85,   "Glass",     "Higher is a smaller, sharper spot"),
        new GlassValue("rim_glint",    "Rim glint",       0,    2,   0.05f, 0.55f, "Glass",    "The bright line on the lit edge"),
        new GlassValue("magnify",      "Magnify",         1,    1.6f, 0.01f, 1.2f, "Glass",    "How much the beads enlarge what is behind them"),
        new GlassValue("prism",        "Prism colour",    0,    0.2f, 0.005f, 0.08f, "Glass",  "Rainbow at the rims"),
        new GlassValue("glow",         "Edge glow",       0,    1.5f, 0.05f, 0.55f, "Glass",   "Light from behind gathering in the edges"),
        new GlassValue("thickness",    "Thickness",       0.3f, 2.5f, 0.05f, 1,   "Glass",     "How strongly the glass bends what is behind (x)"),
    };

    public static readonly GlassSet Menu = new GlassSet("menu_"), Keyboard = new GlassSet("keyboard_");

    /// octo.ini's [glass] as a new file has it: the three main values of each set (the rest are in
    /// Settings > General > the "glass, advanced" cards, written only when changed).
    public const string DefaultIniText =
@"; The liquid glass's motion: the quick menu and the keyboard each have their own.
; jiggle 0 (a quiver) .. 100 (a splash), texture 0 (water) .. 100 (honey), highlight 0 (no glint) .. 100
[glass]
menu_jiggle = 50
menu_texture = 20
menu_highlight = 60
keyboard_jiggle = 50
keyboard_texture = 20
keyboard_highlight = 60
";
    /// Counts loads (an open overlay picks up new values on its next frame anyway; tests read it).
    public static int Version;

    /// Reads both sets from octo.ini [glass]; a missing or bad value is its default, clamped to range.
    public static void Load(Ini ini)
    {
        Read(ini, Menu);
        Read(ini, Keyboard);
        Version++;
    }

    static void Read(Ini ini, GlassSet s)
    {
        for (int i = 0; i < All.Length; i++) s.V[i] = Parse(ini.Get("glass", s.Prefix + All[i].Key, null), All[i]);
    }

    /// A value as typed (InvariantCulture, "." point), clamped to its range; its default when bad.
    public static float Parse(string text, GlassValue v)
    {
        float f;
        if (string.IsNullOrEmpty(text) || !float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f) || float.IsNaN(f) || float.IsInfinity(f))
            return v.Default;
        return Math.Max(v.Min, Math.Min(v.Max, f));
    }

    public static int IndexOf(string key)
    {
        for (int i = 0; i < All.Length; i++) if (All[i].Key == key) return i;
        return -1;
    }
}

/// One element's water. Allocate once per element; Step every frame; Kick on a touch.
sealed class GlassWob
{
    public float X, V, S, SV, Phase, Spin, Rip, Seed;

    public GlassWob(int seed)
    {
        // fixed per element (no Random per open): each one breathes on its own phase
        uint h = (uint)(seed * 2654435761u + 0x9E3779B9u);
        Seed = (h % 1000) / 100f;
        Phase = ((h >> 10) % 628) / 100f;
        Spin = ((h >> 20) % 2 == 0 ? -1 : 1) * (1.2f + ((h >> 3) % 100) / 100f);
    }

    public void Reset() { X = V = S = SV = Rip = 0; }

    /// A touch: amp ~ px of outline at the middle Jiggle; rip = a ripple's strength.
    public void Kick(GlassSet g, float amp, float rip)
    {
        float om = g.Omega, jig = g.Jig;
        V += amp * 1.6f * om * jig * 2 * g.V[GlassSet.Wobble];
        SV += amp * 0.006f * om * (float)Math.Pow(jig, 2.2) * 4 * g.V[GlassSet.Splash];   // the splash: barely any at low jiggle
        if (rip > 0) Rip = Math.Max(Rip, rip * jig * 2 * (1 - 0.75f * g.Visc) * g.V[GlassSet.RippleSize]);
    }

    public void Step(GlassSet g, float dt)
    {
        float om = g.Omega, z = g.Zeta, om2 = om * 0.75f, visc = g.Visc;
        V += (-om * om * X - 2 * z * om * V) * dt; X += V * dt;
        SV += (-om2 * om2 * S - 2 * z * om2 * SV) * dt; S += SV * dt;
        // a wobble that has run wild (a huge dt, bad values) settles instead of blowing up
        if (float.IsNaN(X) || Math.Abs(X) > 200) { X = V = 0; }
        if (float.IsNaN(S) || Math.Abs(S) > 2) { S = SV = 0; }
        Phase += Spin * dt * GlassSet.Lerp(1, 0.35f, visc);
        Rip *= (float)Math.Exp(-2.6 * (1 + 3 * visc) * dt);
    }

    /// Still moving visibly (the render thread may rest once everything is under this).
    public bool Moving { get { return Math.Abs(X) > 0.02f || Math.Abs(V) > 0.2f || Math.Abs(S) > 0.0005f || Rip > 0.004f; } }
}

/// The breathing clock and what an element looks like at this instant: size, outline wobble and ripple.
static class GlassBreath
{
    /// Element look at breath phase bp (radians): its scale (breath + splash), outline wobble px
    /// (drift + touch, at scale k), the wobble phase and the ripple. size: the element's own size (px).
    public static void Look(GlassSet g, GlassWob w, float bp, float k, float size, out float scale, out float wobble, out float ripple)
    {
        float ba = g.BreathAmount;
        float br = (float)Math.Sin(bp + w.Seed), br2 = (float)Math.Sin(bp * 0.64f + w.Seed * 1.7f);
        scale = 1 + g.V[GlassSet.BreathSize] / 100f * br * ba + w.S;
        float idle = k * ba * g.V[GlassSet.Drift] * (0.9f * br2 + 0.5f * (float)Math.Sin(bp * 0.405f + w.Seed * 2.3f));
        wobble = (idle + w.X * k) * Math.Min(1, size / (30 * k));
        ripple = Math.Max(w.Rip, (0.06f + 0.04f * br) * ba * (1 - 0.7f * g.Visc) * g.V[GlassSet.RestRipple]);
    }

    /// Advances the breath phase (honey breathes slower).
    public static float Advance(GlassSet g, float bp, float dt)
    {
        bp += dt * (float)(2 * Math.PI) / Math.Max(0.5f, g.V[GlassSet.BreathSec]) * GlassSet.Lerp(1, 0.6f, g.Visc);
        // wrapped by 2 pi x 200, a whole number of turns for every rate Look uses (1, 0.64, 0.405): no jump
        return bp > 2000 ? bp - (float)(2 * Math.PI * 200) : bp;
    }
}

/// A spring as the mockup has them: a = (To - X) * K - V * D (semi-implicit Euler; step it in small pieces).
sealed class GlassSpring
{
    public float X, V, To, K, D;
    public GlassSpring(float x, float k, float d) { X = To = x; K = k; D = d; }
    public void Step(float dt)
    {
        V += ((To - X) * K - V * D) * dt;
        X += V * dt;
        if (float.IsNaN(X) || Math.Abs(X) > 100) { X = To; V = 0; }
    }
    public void Snap(float x) { X = To = x; V = 0; }
}
