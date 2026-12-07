// Octo GPU glass - a live overlay as a list of glass shapes, evaluated per pixel as SDFs (the generic
// form of the approved petal trial's shader). Three layers, sorted by the C# side (GpuShapes.Pack):
//   base  - the glass bodies (cards, capsules, discs, boards). `merge` > 0 fuses neighbours (smooth union).
//   fill  - glass on glass (key caps, slots): a faint lift, a small lens and specular edge of their own.
//   lens  - clear selection lenses: what is under them (glass, fills, ink, or the bare screen) is
//           magnified about the lens centre and bent at its rim.
// Ink (the overlay's own GDI+ text / icons, premultiplied) goes over the glass: T3 everywhere, T4 inside
// lens coverage when the overlay supplies a pre-magnified copy (its own rectangle of the scene).
// T0 = sharp backdrop (window-sized), T1 = blurred backdrop, T2 = smoothed luminance.
// Coordinates: shapes and ink live in scene pixels; S_Xform maps the scene onto the window (the open /
// close spring: scale about an anchor + a rise), the backdrop is always sampled in window pixels.

cbuffer CB : register(b0) { float4 C[NC]; };

#define SH(i, n) C[S_Shape + SHAPE_F4 * (i) + (n)]

float K1() { return C[S_Misc].x; }
float Mat() { return C[S_Misc].z; }

float2 ToWindow(float2 q) { float4 x = C[S_Xform]; return x.xy + (q + float2(0, x.w) - x.xy) * x.z; }
float2 UV(float2 q) { return ToWindow(q) * C[S_Canvas].zw; }

float3 Blurred(float2 q)
{
    float3 c = T1.SampleLevel(S, UV(q), 0).rgb;
    float l = dot(c, LUMW);
    return saturate(lerp(l.xxx, c, C[S_Level].z));          // vibrancy: a saturation lift
}
float3 Sharp(float2 q) { return T0.SampleLevel(S, UV(q), 0).rgb; }

// ---------------------------------------------------------------- shapes
float sdSquircle(float2 q, float2 hb, float r)
{
    // Glass.Squircle: a corner ramp 1.28 r long, flatter than a circle (p-norm ~1.67 through its middle)
    float R = min(1.28 * r, min(hb.x, hb.y));
    float2 d = abs(q) - hb + R;
    float2 m = max(d, 0);
    float o = pow(pow(m.x, 1.674) + pow(m.y, 1.674) + 1e-9, 1 / 1.674);
    return o + min(max(d.x, d.y), 0) - R;
}

// ring sector in its own frame (axis = +x, y folded): straight sides `off` inside the half-angle rays,
// every corner rounded by rr (Octo's PetalPath; the trial's sdPetalRest with the angle as a parameter)
float sdSector(float2 q, float ro, float ri, float rr, float4 ax, float off)
{
    float2 l = float2(dot(q, ax.xy), abs(ax.x * q.y - ax.y * q.x));
    float r1 = ri + rr, r2 = ro - rr, o = off + rr;
    float2 n = float2(ax.z, -ax.w), u = float2(ax.w, ax.z);
    float2 c1 = o * n + sqrt(max(r1 * r1 - o * o, 0)) * u, c2 = o * n + sqrt(max(r2 * r2 - o * o, 0)) * u;
    float len = length(l);
    float dO = (c2.x * l.y - c2.y * l.x) <= 0 ? abs(len - r2) : length(l - c2);
    float dI = (c1.x * l.y - c1.y * l.x) <= 0 ? abs(len - r1) : length(l - c1);
    float2 e = c2 - c1, w = l - c1;
    float dS = length(w - e * saturate(dot(w, e) / max(dot(e, e), 1e-6)));
    float dm = min(dO, min(dI, dS));
    bool inside = len >= r1 && len <= r2 && dot(l, n) >= o;
    return (inside ? -dm : dm) - rr;
}

// distance to shape i (px, negative inside). presence < 1 erodes it (a shape buds in from nothing);
// lift grows it a little about its own centre.
float sdShape(float2 p, int i)
{
    float4 a = SH(i, 0), b = SH(i, 1);
    float grow = 1 + 0.04 * SH(i, 2).w;
    float2 q = (p - a.xy) / grow;
    int kind = (int)b.y;
    float d, size;
    if (kind == 0) { d = sdRoundBox(q, a.zw, min(b.x, min(a.z, a.w))); size = min(a.z, a.w); }
    else if (kind == 1) { d = sdSquircle(q, a.zw, b.x); size = min(a.z, a.w); }
    else if (kind == 2) { d = abs(length(q) - (a.z + a.w) * 0.5) - (a.z - a.w) * 0.5; size = (a.z - a.w) * 0.5; }
    else if (kind == 4)
    {
        // a stretched drop: head at the centre, tail at (a.z, a.w) from it, radius b.x
        float h = saturate(dot(q, a.zw) / max(dot(a.zw, a.zw), 1e-4));
        d = length(q - a.zw * h) - b.x; size = b.x;
    }
    else { d = sdSector(q, a.z, a.w, b.x, SH(i, 3), SH(i, 5).x); size = (a.z - a.w) * 0.5; }
    float4 w = SH(i, 6);
    if (abs(w.x) > 0.01)
    {
        // round 7: water - the outline wobbles about the shape's middle (a sector: its petal's middle)
        float2 v = q - (kind == 3 ? SH(i, 3).xy * (a.z + a.w) * 0.5 : float2(0, 0));
        float th = dot(v, v) > 1e-6 ? atan2(v.y, v.x) : 0, ph = w.y;      // atan2(0, 0) is NaN on some compilers
        d -= w.x * (0.55 * cos(2 * th + ph) + 0.3 * cos(3 * th - 1.7 * ph) + 0.15 * cos(4 * th + 2.3 * ph));
    }
    return d * grow + (1 - saturate(b.w)) * (size + 2);
}

// can shape i matter within `reach` px of p? (cheap box test before the SDF)
bool Near(float2 p, int i, float reach)
{
    float4 a = SH(i, 0);
    if (SH(i, 1).y > 3.5) return length(p - a.xy) <= length(a.zw) + SH(i, 1).x * 1.05 + reach + abs(SH(i, 6).x);
    float2 hb = SH(i, 1).y >= 2 ? a.zz : a.zw;
    float2 q = abs(p - a.xy) - hb * (1 + 0.04 * SH(i, 2).w);
    return max(q.x, q.y) <= reach + abs(SH(i, 6).x);
}

// ---------------------------------------------------------------- base layer
// par: bezel px, refraction px, role (0 = resting light .. 1 = follows the active light), tint scale
float BaseSDF(float2 p, out float4 par, out float4 tint, out int bi)
{
    float d = 1e4;
    par = 0; tint = float4(-1, 0, 0, 0); bi = -1;
    int n = (int)C[S_Counts].x;
    float reach = C[S_Counts].w;
    [loop] for (int i = 0; i < n; i++)
    {
        float m = SH(i, 1).z;
        if (!Near(p, i, reach + m)) continue;
        float wa;
        d = sminW(d, sdShape(p, i), m, wa);
        float4 c = SH(i, 2);
        par = lerp(float4(c.xyz, SH(i, 4).w), par, wa);
        if (wa < 0.5) { tint = float4(SH(i, 4).rgb, 1); bi = i; }
    }
    return d;
}
float BaseD(float2 p)
{
    float d = 1e4;
    int n = (int)C[S_Counts].x;
    float reach = C[S_Counts].w;
    [loop] for (int i = 0; i < n; i++)
    {
        float m = SH(i, 1).z;
        if (!Near(p, i, reach + m)) continue;
        d = smin(d, sdShape(p, i), m);
    }
    return d;
}

// ---------------------------------------------------------------- fills (glass on glass)
// fp: its bezel px, refraction px, strength (white lift), presence; ft: colour override (r < 0 = none) + amount
float FillSDF(float2 p, out float4 fp, out float4 ft)
{
    float d = 1e4;
    fp = 0; ft = float4(-1, 0, 0, 0);
    int n0 = (int)C[S_Counts].x, n = (int)C[S_Counts].y;
    [loop] for (int j = 0; j < n; j++)
    {
        int i = n0 + j;
        float m = SH(i, 1).z;
        if (!Near(p, i, 3 + m)) continue;
        float wa;
        d = sminW(d, sdShape(p, i), m, wa);
        fp = lerp(float4(SH(i, 2).xy, SH(i, 5).w, SH(i, 1).w), fp, wa);
        if (wa < 0.5) ft = SH(i, 4);
    }
    return d;
}
float FillD(float2 p)
{
    float d = 1e4;
    int n0 = (int)C[S_Counts].x, n = (int)C[S_Counts].y;
    [loop] for (int j = 0; j < n; j++)
    {
        int i = n0 + j;
        float m = SH(i, 1).z;
        if (!Near(p, i, 3 + m)) continue;
        d = smin(d, sdShape(p, i), m);
    }
    return d;
}

// ---------------------------------------------------------------- lenses
// lc: the lens's centre (weighted when several fuse); lp: bezel px, refraction px, magnify, ink magnify;
// lx: clear lift, show fills under it, presence, 0
float LensSDF(float2 p, out float2 lc, out float4 lp, out float4 lx)
{
    float d = 1e4;
    float3 acc = 0;
    lp = 0; lx = 0;
    int n0 = (int)(C[S_Counts].x + C[S_Counts].y), n = (int)C[S_Counts].z;
    [loop] for (int j = 0; j < n; j++)
    {
        int i = n0 + j;
        float m = SH(i, 1).z;
        if (!Near(p, i, 48 * K1() + m)) continue;
        float di = sdShape(p, i);
        float wa;
        d = sminW(d, di, m, wa);
        float pres = saturate(SH(i, 1).w);
        lp = lerp(float4(SH(i, 2).xy, SH(i, 5).yz), lp, wa);
        lx = lerp(float4(SH(i, 5).w, SH(i, 4).w, pres, SH(i, 6).z), lx, wa);     // w: its ink follows a jiggle
        // what it magnifies about: its centre (a sector: the middle of the petal, not the ring's centre)
        float4 a = SH(i, 0);
        float2 focus = SH(i, 1).y >= 3 ? a.xy + SH(i, 3).xy * (a.z + a.w) * 0.5 : a.xy;
        acc += float3(focus, 1) * exp(-max(di, 0) * 0.06) * max(pres, 1e-3);
    }
    lc = acc.z > 1e-6 ? acc.xy / acc.z : p;
    return d;
}
float LensD(float2 p)
{
    float d = 1e4;
    int n0 = (int)(C[S_Counts].x + C[S_Counts].y), n = (int)C[S_Counts].z;
    [loop] for (int j = 0; j < n; j++)
    {
        int i = n0 + j;
        float m = SH(i, 1).z;
        if (!Near(p, i, 48 * K1() + m)) continue;
        d = smin(d, sdShape(p, i), m);
    }
    return d;
}

// ---------------------------------------------------------------- tint, light
// adaptive tint: a light base that grows with the level, plus darkening only where the backdrop is
// bright (a white page), from the smoothed luminance (four taps ~24 px apart, so no blocks).
// bright (0..1) also strengthens the dark halo behind the ink.
float TintAlpha(float2 q, out float bright)
{
    // two rings of taps (~14 and ~44 px out): the tint follows broad areas of light, so a small bright
    // thing behind the glass dims its surroundings gently instead of stamping a dark blot
    float2 o = 14 * K1() * C[S_Canvas].zw, o2 = o * 3.2, uv = UV(q);
    float2 a = T2.SampleLevel(S, uv - o, 0).rg + T2.SampleLevel(S, uv + o, 0).rg
             + T2.SampleLevel(S, uv + float2(o.x, -o.y), 0).rg + T2.SampleLevel(S, uv + float2(-o.x, o.y), 0).rg;
    float2 b = T2.SampleLevel(S, uv - float2(o2.x, 0), 0).rg + T2.SampleLevel(S, uv + float2(o2.x, 0), 0).rg
             + T2.SampleLevel(S, uv - float2(0, o2.y), 0).rg + T2.SampleLevel(S, uv + float2(0, o2.y), 0).rg;
    a = a * 0.11 + b * 0.14;
    float lum = lerp(a.x, a.y, 0.2);
    bright = smoothstep(0.50, 0.92, lum);
    float lev = C[S_Level].x;
    float base = 0.02 + 0.80 * lev * lev;                                // near-zero global tint below ~50
    // clear glass stays see-through even over white (0.66 keeps white text readable with its halo);
    // tinted glass may go nearly solid
    return min(lerp(0.66, 0.90, lev), base + (1 - base) * bright * C[S_Level].y);
}

// ---------------------------------------------------------------- light screens (round 9)
// H9 12-07: on a white page the clear beads and their white symbols vanished. A + C: the beads smoke
// where what they show is light (S_Glass2.w), and a soft dusk lies under the menu (S_Dusk: centre,
// outer radius, amount) as much as the screen there is light, gone before the window's edge.

// how light the screen is under the menu, 0 dark .. 1 white: the smoothed luminance at its centre and
// 8 points round it (the same taps for every pixel, so one value for the whole menu)
float DuskBright()
{
    float4 d = C[S_Dusk];
    float r = d.z * 0.55, s = 0;
    [unroll] for (int i = 0; i < 9; i++)
    {
        float a = i * 0.7853982;
        float2 q = d.xy + (i == 8 ? float2(0, 0) : float2(cos(a), sin(a)) * r);
        float2 t = T2.SampleLevel(S, UV(q), 0).rg;
        s += lerp(t.x, t.y, 0.2);
    }
    return smoothstep(0.45, 0.85, s / 9);
}

// the dusk's opacity at scene point p (0 when the frame has none)
float DuskA(float2 p)
{
    float4 d = C[S_Dusk];
    if (d.w <= 0) return 0;
    return d.w * DuskBright() * (1 - smoothstep(d.z * 0.38, d.z, length(p - d.xy)));
}

// press bloom: light from inside at the press point
float Bloom(float2 p, float spread)
{
    float4 b = C[S_Bloom];
    if (b.w <= 0.001) return 0;
    float r = b.z * spread;
    float2 d = p - b.xy;
    return b.w * exp(-dot(d, d) / (2 * r * r));
}

// ---------------------------------------------------------------- ink
// r: where the layer sits in the scene (x, y, w, h)
float4 InkAt(Texture2D t, float2 q, float4 r)
{
    float2 l = q - r.xy;
    if (l.x < 0 || l.y < 0 || l.x > r.z || l.y > r.w) return 0;
    return t.SampleLevel(S, l / r.zw, 0);
}
// a soft dark halo under the ink (4 taps of its coverage ~1.5 px out), so white text holds over busy glass
float InkHalo(Texture2D t, float2 q, float4 r)
{
    float o = 1.6 * K1();
    return 0.25 * (InkAt(t, q + float2(o, o), r).a + InkAt(t, q + float2(-o, o), r).a + InkAt(t, q + float2(o, -o), r).a + InkAt(t, q + float2(-o, -o), r).a);
}
// an ink wipe (the popup's drop): left of the split the ink shows at one opacity, right of it at another,
// fading out towards an edge that moves (the words are uncovered as the capsule spreads). 1 = no wipe.
float InkWipe(float2 q)
{
    float fe = C[S_Canvas2].w;
    if (fe <= 0) return 1;
    float4 w = C[S_InkWipe];
    return q.x < w.x ? w.z : w.w * (1 - smoothstep(w.y - fe, w.y, q.x));
}
// a: extra opacity (the base glass's coverage when the frame clips its ink to the glass)
float4 OverInkA(float4 o, Texture2D t, float2 q, float bright, float4 r, float a)
{
    float4 ink = InkAt(t, q, r) * C[S_Ink].w * a;
    float halo = C[S_Ink].z > 0 ? InkHalo(t, q, r) * C[S_Ink].z * C[S_Ink].w * a * lerp(0.30, 0.72, bright) : 0;
    o.rgb *= 1 - halo * (1 - ink.a);
    return float4(o.rgb * (1 - ink.a) + ink.rgb, o.a + (1 - o.a) * ink.a);
}
float4 OverInk(float4 o, Texture2D t, float2 q, float bright, float4 r)
{
    float4 ink = InkAt(t, q, r) * C[S_Ink].w;
    float halo = InkHalo(t, q, r) * C[S_Ink].z * C[S_Ink].w * lerp(0.30, 0.72, bright);
    o.rgb *= 1 - halo * (1 - ink.a);
    return float4(o.rgb * (1 - ink.a) + ink.rgb, o.a + (1 - o.a) * ink.a);
}

// ---------------------------------------------------------------- beads (round 7)
// height (0..1) of a dome across the inward depth x (0 at the rim .. 1 in the middle), and its slope
float BeadProfile(float x, out float dh)
{
    x = clamp(x, 0.0015, 1);
    float t = 1 - x, b = max(1 - t * t, 1e-4);
    dh = t / sqrt(b);
    return sqrt(b);
}

// a liquid bead: Snell refraction through its dome, magnified, with dispersion, a rim that mirrors
// its surroundings, light from behind gathering in its edges, a front glint and a rim glint that bends
// with the wobbling outline, and ripples running out from its middle. Premultiplied, like Layer.
float4 Bead(float2 gp, int bi, float d, float2 nOut, float shadow, float cov, out float bright)
{
    float k = K1(), mat = Mat();
    float4 a = SH(bi, 0), g6 = SH(bi, 6), g7 = SH(bi, 7);
    float bez = max(SH(bi, 2).x, 1), thick = max(g7.w, 0.5) * mat;
    float x = saturate(-d / bez), dh;
    float h = BeadProfile(x, dh);
    float2 nxy = nOut * (thick * dh / bez);
    if (g6.w > 0.001)
    {
        float2 dv = gp - a.xy;
        float rr = length(dv), ph = rr * 0.115 / k - C[S_Misc].y * C[S_Glass].w;
        nxy += (dv / max(rr, 1e-3)) * g6.w * cos(ph) * exp(-rr / (bez * 1.1 + 20 * k)) * smoothstep(0.0, 0.08, x);
    }
    float3 n = normalize(float3(nxy, 1));
    float3 r = refract(float3(0, 0, -1), n, 1 / max(C[S_Glass].x, 1.01));
    float depth = thick * h + thick * 0.6;
    float2 off = r.xy / max(-r.z, 0.2) * depth;
    float mag = lerp(1, max(SH(bi, 5).y, 0.5), h * mat);
    float2 q = a.xy + (gp - a.xy) / mag + off;
    float2 dv2 = off * g7.z;
    float3 col = float3(Sharp(q + dv2).r, Sharp(q).g, Sharp(q - dv2).b);
    // tint: only what the glass level and a bright backdrop ask for, times the bead's own amount
    float ta = TintAlpha(gp, bright) * SH(bi, 4).w;
    col = lerp(col, C[S_Tint].rgb, min(0.9, ta) * mat);
    // round 9: smoked crystal where what the bead shows is light (a dark screen leaves it clear), and
    // the dusk under the menu seen through it
    float smoke = C[S_Glass2].w;
    if (smoke > 0) col = lerp(col, float3(0.07, 0.07, 0.09), smoke * smoothstep(0.45, 0.9, dot(Blurred(q), LUMW)) * mat);
    col *= 1 - DuskA(gp);
    // Fresnel: the curved rim mirrors the surroundings
    float F = 0.04 + 0.96 * pow(saturate(1 - n.z), 5);
    float refl = C[S_Glass2].x;
    float3 env = saturate(Blurred(gp - n.xy * 60 * k) * 1.15 + 0.10);
    col = lerp(col, env, F * refl * mat);
    col += (1 - col) * F * 0.25 * (refl / 0.35) * mat;
    // lit from behind: the curved edges gather the light coming through (strongest along the lower edges)
    if (g7.y > 0)
    {
        float edge = pow(saturate(1 - n.z), 0.8);
        float3 through = lerp(Blurred(q), float3(1, 1, 1), 0.45);
        float below = 0.55 + 0.45 * max(dot(nOut, float2(0, 1)), 0);
        col += (1 - col) * through * saturate(g7.y * edge * below) * mat;
    }
    // the glint: a spot from the light, a dimmer one opposite, and a bright line on the lit rim
    float2 L2 = C[S_Light].xy;
    L2 = dot(L2, L2) > 1e-8 ? normalize(L2) : float2(-0.6, -0.8);
    float3 L = normalize(float3(L2, 0.9)), H = normalize(L + float3(0, 0, 1));
    float3 Lb = normalize(float3(-L2, 0.9)), Hb = normalize(Lb + float3(0, 0, 1));
    float shine = max(C[S_Glass].y, 2), glint = g6.z > 0 ? g7.x : 0;
    float sp = pow(max(dot(n, H), 0), shine) * glint * C[S_Light].z;
    sp += pow(max(dot(n, Hb), 0), shine * 0.6) * glint * 0.25;
    sp += glint * C[S_Glass].z * exp(-max(-d - 0.6 * k, 0) / (1.4 * k)) * pow(max(dot(nOut, L2), 0), 1.5);
    col += (1 - col) * saturate(sp * mat);
    return float4(saturate(col) * cov, cov + shadow * (1 - cov));
}

// ---------------------------------------------------------------- base + fills at scene point gp
// Returns premultiplied colour; .a = glass coverage (+ its shadow outside). cov = the glass alone.
float4 Layer(float2 gp, float lensShadow, bool fills, out float cov, out float bright)
{
    float k = K1(), mat = Mat();
    float4 par, tint;
    int bi;
    float d = BaseSDF(gp, par, tint, bi);
    bright = 0; cov = 0;
    if (d > C[S_Counts].w) return 0;
    // shadows: wide ambient + tight contact (Apple's floating glass)
    float sa = 0.20 * Phi(-BaseD(gp - float2(0, 12 * k)) / (20 * k));
    float sc = 0.10 * Phi(-BaseD(gp - float2(0, 2 * k)) / (3 * k));
    float shadow = (1 - (1 - sa) * (1 - sc)) * mat * C[S_Tint].a;
    cov = saturate(0.5 - d);
    if (cov <= 0) return float4(0, 0, 0, shadow);

    // edge normal (outward) from the SDF gradient (forward differences: two more evaluations, not four)
    float e = 0.75;
    float2 g = float2(BaseD(gp + float2(e, 0)), BaseD(gp + float2(0, e))) - d;
    float2 nOut = g / max(length(g), 1e-5);
    bool solidGlass = C[S_Misc].w > 0.5;
    if (bi >= 0 && SH(bi, 6).z > 0.5 && !solidGlass)
    {
        // a bead: its own optics, then what sits on it as on any glass (a fill's lift - the tray card's
        // symbol platter - a press's glow, a lens's shadow)
        float4 bd = Bead(gp, bi, d, nOut, shadow, cov, bright);
        float3 bc = bd.rgb / max(cov, 1e-4);
        if (fills && C[S_Counts].y > 0)
        {
            float4 bfp, bft;
            float bdf = FillSDF(gp, bfp, bft);
            if (bdf < 2)
            {
                float bfa = saturate(0.5 - bdf) * saturate(bfp.w);
                bc = bft.r >= 0 ? lerp(bc, bft.rgb, bfa * bft.a) : lerp(bc, float3(1, 1, 1), bfa * bfp.z);
            }
        }
        bc += float3(1, 0.97, 0.92) * Bloom(gp, 1.8) * 0.16;
        bc *= 1 - lensShadow;
        return float4(saturate(bc) * cov, bd.a);
    }
    float bezel = max(par.x, 1), refr = par.y * mat;
    float x = saturate(-d / bezel), slope;
    float off = refr * Bend(x, slope);
    float2 sp = gp - nOut * off;                                         // the bent ray lands further inside

    // fills: each is a small lens of its own
    float fillA = 0, dfl = 1e4;
    float4 fp = 0, ft = float4(-1, 0, 0, 0);
    float2 nf = 0;
    if (fills && C[S_Counts].y > 0)
    {
        dfl = FillSDF(gp, fp, ft);
        if (dfl < 2)
        {
            float2 gf = float2(FillD(gp + float2(e, 0)), FillD(gp + float2(0, e))) - dfl;
            nf = gf / max(length(gf), 1e-5);
            fillA = saturate(0.5 - dfl) * saturate(fp.w);
            float s2;
            sp -= nf * (fp.y * Bend(saturate(-dfl / max(fp.x, 1)), s2)) * saturate(fp.w) * mat;
        }
    }

    float3 col;
    bool solid = C[S_Misc].w > 0.5;
    float ta = TintAlpha(gp, bright) * par.w;
    float3 tc = tint.r >= 0 ? tint.rgb : C[S_Tint].rgb;
    if (solid) { col = saturate(tc + float3(0.031, 0.031, 0.039)); bright = 0; }
    else
    {
        // the backdrop through the glass, with dispersion (red bends more, blue less)
        float2 disp = nOut * off * C[S_Level].w;
        col.r = Blurred(sp - disp).r;
        col.g = Blurred(sp).g;
        col.b = Blurred(sp + disp).b;
        col += (1 - col) * 0.05 * (1 - x) * mat;                         // light gathers in the curved band
        col = lerp(col, tc, min(0.97, ta) * mat);                        // tint: light, darker only over bright backdrops
        // Fresnel: the steep rim reflects the surroundings and brightens
        float F = Fresnel(slope);
        float3 env = saturate(Blurred(gp + nOut * (6 * k + 0.6 * bezel * (1 - x))) * 1.1 + 0.12);
        col = lerp(col, env, F * 0.35 * mat);
        col += (1 - col) * F * 0.16 * mat;
    }

    // specular band + bloom catching the edge
    float2 Lact = C[S_Light].xy;
    float2 Lrest = float2(cos(C[S_Light].w), sin(C[S_Light].w));
    float2 L = lerp(Lrest, Lact, par.z);
    L = dot(L, L) > 1e-8 ? normalize(L) : Lrest;
    float I = lerp(1.0, C[S_Light].z, par.z);
    float spec = Specular(nOut, -d, bezel, solid ? 0.45 : 1.0, L, I, k) * mat;
    spec += Bloom(gp, 1.6) * 0.55 * exp(-max(0, -d) / (6 * k));
    col += (1 - col) * saturate(spec);

    // fills: a faint lift (or their own colour) and their own specular edge
    if (fillA > 0)
    {
        if (ft.r >= 0) col = lerp(col, ft.rgb, fillA * ft.a);
        else col = lerp(col, float3(1, 1, 1), fillA * fp.z);
        float fr = Specular(nf, -dfl, max(fp.x, 1), 0.36, Lact, C[S_Light].z, k) * saturate(fp.w);
        col += (1 - col) * saturate(fr) * saturate(0.5 - dfl);
    }
    // a soft glow from a press spreads into nearby glass
    col += float3(1, 0.97, 0.92) * Bloom(gp, 1.8) * 0.16;
    col *= 1 - lensShadow;
    return float4(saturate(col) * cov, cov + shadow * (1 - cov));
}

// where the lens ink is read: the jiggle's offset, scale and turn undone about the lens centre
float2 LensInkAt(float2 p, float2 lc)
{
    float4 t = C[S_LensInk];
    float2 v = p - lc - t.xy;
    float c = cos(t.w), s = sin(t.w);
    v = float2(c * v.x + s * v.y, -s * v.x + c * v.y);
    return lc + v / max(t.z, 0.05);
}

// sprites (round 7): cells of the lens-ink texture drawn as pictures of their own, each placed, scaled,
// turned and faded (the quick menu's icons and its title)
float4 Sprites(float4 o, float2 p, int n)
{
    float2 inv = 1 / max(C[S_InkLens].zw, 1);
    [loop] for (int j = 0; j < n; j++)
    {
        float4 a = C[S_Spr + SPR_F4 * j], b = C[S_Spr + SPR_F4 * j + 1], c = C[S_Spr + SPR_F4 * j + 2];
        float2 v = p - a.xy;
        float rr = max(a.z, a.w) * 1.5;
        if (dot(v, v) > rr * rr) continue;
        float2 l = float2(b.x * v.x + b.y * v.y, -b.y * v.x + b.x * v.y);
        float2 u = l / max(a.zw, 1e-3) * 0.5 + 0.5;
        if (u.x < 0 || u.y < 0 || u.x > 1 || u.y > 1) continue;
        float4 t = T4.SampleLevel(S, (c.xy + u * c.zw) * inv, 0) * b.z;
        o = float4(o.rgb * (1 - t.a) + t.rgb, o.a + (1 - o.a) * t.a);
    }
    return o;
}

// ---------------------------------------------------------------- the frame
float4 PS_Shapes(VO i) : SV_Target
{
    float4 xf = C[S_Xform];
    float2 p = xf.xy + (i.pos.xy - xf.xy) / max(xf.z, 1e-3) - float2(0, xf.w);     // window px -> scene px
    float k = K1();
    bool inkOn = C[S_Ink].x > 0.5, inkLensOn = C[S_Ink].y > 0.5;

    float dL = 1e4, lensShadow = 0;
    float2 lc = p;
    float4 lp = 0, lx = 0;
    bool lensOn = C[S_Counts].z > 0;
    if (lensOn)
    {
        dL = LensSDF(p, lc, lp, lx);
        if (dL < 45 * k) lensShadow = 0.30 * lx.z * Phi(-LensD(p - float2(0, 7 * k)) / (9 * k));
    }
    float lensCov = saturate(0.5 - dL);

    float4 o = 0;
    float cov, bright;
    if (lensCov < 1)
    {
        o = Layer(p, lensShadow, true, cov, bright);
        if (cov <= 0) o.a = o.a + (1 - o.a) * lensShadow * 0.6;           // a lens over the bare screen still drops a shadow
        o.a = o.a + (1 - o.a) * DuskA(p);                                    // round 9: the dusk under the menu (black: alpha only)
        // a pour (LiquidGhost): the glass itself can be faded (its shadow stays), and the ink - a picture
        // stretched over its own rectangle - can be cut to the glass's shape
        float ga = C[S_Canvas2].z;
        if (ga < 1) { float sh = saturate(o.a - cov); o = float4(o.rgb * ga, cov * ga + sh); }
        if (inkOn) o = OverInkA(o, T3, p, bright, C[S_InkSize], lerp(1, cov, C[S_Canvas2].y) * InkWipe(p));
    }
    if (lensCov > 0)
    {
        float e = 0.75;
        float2 g = float2(LensD(p + float2(e, 0)), LensD(p + float2(0, e))) - dL;
        float2 nOut = g / max(length(g), 1e-5);
        float bezel = max(lp.x, 1);
        float x = saturate(-dL / bezel), slope;
        float off = lp.y * Bend(x, slope);
        // under the lens: the overlay's own layers (or the bare screen), magnified about the lens centre
        // and bent at its rim
        float2 gq = lc + (p - lc) / max(lp.z, 0.5) - nOut * off;
        float2 lq = p - nOut * off;
        float ucov, ubright;
        float4 u = Layer(gq, 0, lx.y > 0.5, ucov, ubright);
        float2 dv = nOut * off * C[S_Level].w * 2.2;
        float ushadow = saturate((u.a - ucov) / max(1 - ucov, 1e-3));      // the glass's own shadow falls on the bare screen too
        float3 bare = float3(Sharp(gq - dv).r, Sharp(gq).g, Sharp(gq + dv).b) * (1 - ushadow);
        float3 col = u.rgb + bare * (1 - ucov);                            // u.rgb is premultiplied by ucov
        // the ink sits on the lens, so the rim does not bend it (a letter near the edge stays whole)
        if (inkLensOn) { float4 t = OverInk(float4(col, 1), T4, lerp(p, LensInkAt(p, lc), saturate(lx.w)), ubright, C[S_InkLens]); col = t.rgb; }
        else if (inkOn) { float4 t = OverInk(float4(col, 1), T3, lc + (p - lc) / max(lp.w, 0.5), ubright, C[S_InkSize]); col = t.rgb; }
        // clear glass: a faint white lift, kept low enough for white ink on top
        float lu = dot(col, LUMW);
        float lift = min(lx.x, max(0, (0.54 - lu) / max(1 - lu, 0.05)));
        col = lerp(col, float3(1, 1, 1), lift);
        col += (1 - col) * 0.07 * (1 - x);
        // Fresnel and a strong rim
        float F = Fresnel(slope);
        float3 env = saturate(Blurred(p + nOut * (6 * k + 14 * k * (1 - x))) * 1.2 + 0.18);
        col = lerp(col, env, F * 0.45);
        col += (1 - col) * F * 0.18;
        float rim = Specular(nOut, -dL, bezel, 1.5 * C[S_Glass2].y, C[S_Light].xy, C[S_Light].z, k);
        rim += 0.30 * exp(-max(0, -dL - 0.4 * k) / (0.9 * k));               // a hairline all the way round: the lens reads on any side
        // press: light blooms from inside the lens at the press point
        float bl = Bloom(p, 1.0);
        rim += bl * 0.9 * exp(-max(0, -dL) / (5 * k));
        col += (1 - col) * saturate(rim);
        col += (1 - col) * float3(1, 0.97, 0.92) * (bl * 0.22 + Bloom(p, 0.45) * 0.10);
        o = lerp(o, float4(saturate(col), 1), lensCov * saturate(lx.z * 4));
    }
    int ns = (int)C[S_Glass2].z;
    if (ns > 0) o = Sprites(o, p, ns);
    return o * C[S_Canvas2].x;
}
