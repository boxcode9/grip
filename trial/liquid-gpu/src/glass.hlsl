// LiquidTrial - Liquid Glass petal keyboard, one pixel shader evaluating the whole keyboard as SDFs.
// The C# side prepends the slot map (#define NC, S_*, THICK, BEND_MAX ...) before compiling, so the
// constant layout cannot drift between CPU and GPU. Units: canvas pixels (logical size x k).
// Colour maths is in display (gamma) space, like the desktop it composes with; output is premultiplied.

cbuffer CB : register(b0) { float4 C[NC]; };
cbuffer AUX : register(b1) { float4 A0; float4 A1; float4 AW[16]; };

Texture2D T0 : register(t0);    // glass: sharp backdrop (window-sized)  | passes: source
Texture2D T1 : register(t1);    // glass: blurred backdrop (any res)     | synth: page text
Texture2D T2 : register(t2);    // glass: smoothed backdrop luminance    | over: keyboard (premultiplied)
Texture2D T3 : register(t3);    // glass: glyph atlas (r = coverage, g = soft halo)
SamplerState S : register(s0);

struct VO { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

VO VS(uint id : SV_VertexID)
{
    VO o;
    float2 uv = float2((id << 1) & 2, id & 2);
    o.pos = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
    o.uv = uv;
    return o;
}

// =====================================================================================  small passes
float4 PS_Down(VO i) : SV_Target { return T0.SampleLevel(S, i.uv, 0); }       // bilinear at a 2x2 block centre = box average

// separable Gaussian with linear-sampled pairs: A0.xy = uv step per texel along the axis, A0.z = pairs
float4 PS_Blur(VO i) : SV_Target
{
    float4 c = T0.SampleLevel(S, i.uv, 0) * AW[0].y;
    int n = (int)A0.z;
    [loop] for (int k = 1; k <= n; k++)
    {
        float2 o = A0.xy * AW[k].x;
        c += (T0.SampleLevel(S, i.uv + o, 0) + T0.SampleLevel(S, i.uv - o, 0)) * AW[k].y;
    }
    return c;
}

// luminance of a 16x16 canvas block (4x4 bilinear taps of the blurred backdrop); blended over the
// previous value with a blend factor (exponential moving average = temporal smoothing of the tint)
float4 PS_Lum(VO i) : SV_Target
{
    float l = 0, m = 0;
    [unroll] for (int y = 0; y < 4; y++)
        [unroll] for (int x = 0; x < 4; x++)
        {
            float3 c = T0.SampleLevel(S, i.uv + (float2(x, y) - 1.5) * A0.xy, 0).rgb;
            float v = dot(c, float3(0.2126, 0.7152, 0.0722));
            l += v;
            m = max(m, v);
        }
    l /= 16;
    return float4(l, m, 0, 1);
}

// final composite for the recorder (what DWM does with the premultiplied swap chain):
// T0 = desktop, T2 = keyboard canvas placed at A0.xy (px) with size A0.zw (px)
float4 PS_Over(VO i) : SV_Target
{
    float4 d = T0.SampleLevel(S, i.uv, 0);
    float2 kp = (i.pos.xy - A0.xy) / A0.zw;
    float4 kb = 0;
    if (all(kp >= 0) && all(kp <= 1)) kb = T2.Load(int3(i.pos.xy - A0.xy, 0));
    return float4(kb.rgb + d.rgb * (1 - kb.a), 1);
}

// change detector for an idle live backdrop: draws (and so counts, via an occlusion query) only
// pixels whose colour changed. T0 = new, T1 = current.
float4 PS_Diff(VO i) : SV_Target
{
    float3 a = T0.SampleLevel(S, i.uv, 0).rgb, b = T1.SampleLevel(S, i.uv, 0).rgb;
    float3 d = abs(a - b);
    if (max(d.r, max(d.g, d.b)) < 3.0 / 255) discard;
    return 1;
}

// =====================================================================================  synthetic desktop
// A0 = (time, scroll px, screen w, screen h), A1 = page rect (x, y, w, h); AW[0] = card (x, y, w, h),
// AW[1] = (page texture w, h, 0, 0). T1 = the page's text (opaque, white paper).
float3 Wallpaper(float2 p, float t)
{
    float2 uv = p / A0.zw;
    float3 c = float3(0.06, 0.07, 0.17);
    float2 b0 = float2(0.18 + 0.05 * sin(t * 0.31), 0.25 + 0.06 * cos(t * 0.23));
    float2 b1 = float2(0.82 + 0.04 * cos(t * 0.27), 0.30 + 0.05 * sin(t * 0.19));
    float2 b2 = float2(0.55 + 0.08 * sin(t * 0.17), 0.95 + 0.04 * cos(t * 0.29));
    float2 b3 = float2(0.10 + 0.05 * cos(t * 0.21), 0.85 + 0.05 * sin(t * 0.33));
    float2 b4 = float2(0.95 + 0.03 * sin(t * 0.25), 0.80 + 0.06 * cos(t * 0.18));
    float2 asp = float2(A0.z / A0.w, 1);
    c += float3(1.00, 0.52, 0.12) * exp(-dot((uv - b0) * asp, (uv - b0) * asp) / 0.10);
    c += float3(0.96, 0.22, 0.52) * exp(-dot((uv - b1) * asp, (uv - b1) * asp) / 0.12);
    c += float3(0.45, 0.28, 0.98) * exp(-dot((uv - b2) * asp, (uv - b2) * asp) / 0.16);
    c += float3(0.08, 0.62, 1.00) * exp(-dot((uv - b3) * asp, (uv - b3) * asp) / 0.10);
    c += float3(0.10, 0.85, 0.70) * exp(-dot((uv - b4) * asp, (uv - b4) * asp) / 0.07);
    float wave = sin((uv.x * 3.0 + uv.y * 2.0) * 3.1 + t * 0.4) * 0.5 + 0.5;
    c *= 0.85 + 0.15 * wave;
    return saturate(c);
}

float sdBox2(float2 p, float2 hb, float r) { float2 q = abs(p) - hb + r; return length(max(q, 0)) + min(max(q.x, q.y), 0) - r; }

float4 PS_Synth(VO i) : SV_Target
{
    float2 p = i.pos.xy;
    float t = A0.x;
    float3 c = Wallpaper(p, t);
    // the page window: drop shadow, title bar, scrolling text
    float4 R = A1;
    float dw = sdBox2(p - (R.xy + R.zw * 0.5), R.zw * 0.5, 12);
    float sh = 1 / (1 + exp(1.702 * (sdBox2(p - (R.xy + R.zw * 0.5) - float2(0, 10), R.zw * 0.5, 12)) / 18));
    c *= 1 - 0.45 * sh * saturate(dw);
    if (dw < 0.5)
    {
        float a = saturate(0.5 - dw);
        float3 w;
        float2 lp = p - R.xy;
        if (lp.y < 38)
        {
            w = float3(0.93, 0.93, 0.95);
            float2 d0 = lp - float2(22, 19), d1 = lp - float2(42, 19), d2 = lp - float2(62, 19);
            if (dot(d0, d0) < 36) w = float3(1, 0.37, 0.34);
            if (dot(d1, d1) < 36) w = float3(1, 0.74, 0.18);
            if (dot(d2, d2) < 36) w = float3(0.16, 0.78, 0.25);
        }
        else
        {
            float2 tp = float2(lp.x, fmod(lp.y - 38 + A0.y, AW[1].y));
            w = T1.Load(int3(tp, 0)).rgb;
        }
        c = lerp(c, w, a);
    }
    // a moving card (like a video): bright gradient with a white play mark
    float4 K = AW[0];
    float dk = sdBox2(p - (K.xy + K.zw * 0.5), K.zw * 0.5, 22);
    float ks = 1 / (1 + exp(1.702 * (sdBox2(p - (K.xy + K.zw * 0.5) - float2(0, 14), K.zw * 0.5, 22)) / 16));
    c *= 1 - 0.4 * ks * saturate(dk);
    if (dk < 0.5)
    {
        float2 u = (p - K.xy) / K.zw;
        float3 g = 0.5 + 0.5 * cos(6.2831 * (u.x * 0.8 + u.y * 0.3 + t * 0.35 + float3(0.0, 0.33, 0.67)));
        g = lerp(g, float3(1, 1, 1), 0.08);
        float stripe = step(0.5, frac(u.x * 6 - t * 1.5)) * 0.10;
        g = saturate(g + stripe);
        float2 pc = p - (K.xy + K.zw * 0.5);
        // play triangle
        float pa = saturate(0.5 - (max(abs(pc.y) * 1.2 + pc.x * 0.65, -pc.x) - 15));
        g = lerp(g, float3(1, 1, 1), pa * 0.95);
        c = lerp(c, g, saturate(0.5 - dk));
    }
    return float4(c, 1);
}

// =====================================================================================  the glass
#define PI 3.14159265
static const float2 PDIR[8] = { float2(0, -1), float2(0.70710678, -0.70710678), float2(1, 0), float2(0.70710678, 0.70710678),
                                float2(0, 1), float2(-0.70710678, 0.70710678), float2(-1, 0), float2(-0.70710678, -0.70710678) };
static const float3 LUMW = float3(0.2126, 0.7152, 0.0722);

float smin(float a, float b, float k)
{
    if (k < 0.01) return min(a, b);
    float h = saturate(0.5 + 0.5 * (b - a) / k);
    return lerp(b, a, h) - k * h * (1 - h);
}
float sminW(float a, float b, float k, out float wa)
{
    if (k < 0.01) { wa = a < b ? 1 : 0; return min(a, b); }
    float h = saturate(0.5 + 0.5 * (b - a) / k);
    wa = h;
    return lerp(b, a, h) - k * h * (1 - h);
}
float sdRoundBox(float2 p, float2 hb, float r) { float2 q = abs(p) - hb + r; return length(max(q, 0)) + min(max(q.x, q.y), 0) - r; }
float Phi(float x) { return 1 / (1 + exp(-1.702 * x)); }                     // normal CDF (logistic fit): soft shadows

float K1() { return C[S_Misc].x; }

// ---------------------------------------------------------------- petals
// A petal at rest in its own frame (+x = its axis, y folded): exact distance to a ring sector whose
// straight sides sit `off` inside the 45-degree rays, every corner rounded by rr (Octo's PetalPath).
float sdPetalRest(float2 l)
{
    float4 G = C[S_PetalGeom];        // ri, ro, off, rr
    float4 Q = C[S_PetalCorner];      // corner centres of the shape shrunk by rr: c1 (inner), c2 (outer)
    l.y = abs(l.y);
    float r1 = G.x + G.w, r2 = G.y - G.w, o = G.z + G.w;
    float len = length(l);
    float2 c1 = Q.xy, c2 = Q.zw;
    float dO = (c2.x * l.y - c2.y * l.x) <= 0 ? abs(len - r2) : length(l - c2);
    float dI = (c1.x * l.y - c1.y * l.x) <= 0 ? abs(len - r1) : length(l - c1);
    float2 e = c2 - c1, w = l - c1;
    float dS = length(w - e * saturate(dot(w, e) / dot(e, e)));
    float dm = min(dO, min(dI, dS));
    bool inside = len >= r1 && len <= r2 && dot(l, float2(SIN_PH, -COS_PH)) >= o;
    return (inside ? -dm : dm) - G.w;
}

// petal p moved by xf: x = radial scale, y = tangential scale (both about the petal's middle), z = radial shift (px)
float sdPetal(float2 q, int p, float4 xf)
{
    float2 d = PDIR[p];
    float m = C[S_PetalMisc].x;
    float2 l = float2(dot(q, d), d.x * q.y - d.y * q.x);
    l.x = m + (l.x - m - xf.z) / xf.x;
    l.y = l.y / xf.y;
    return sdPetalRest(l) * min(xf.x, xf.y);
}

// the same move, inverted: a point near petal p back to where it sits at rest (relative to the centre)
float2 PetalRestPoint(float2 q, int p, float4 xf)
{
    float2 d = PDIR[p];
    float m = C[S_PetalMisc].x;
    float2 l = float2(dot(q, d), d.x * q.y - d.y * q.x);
    l.x = m + (l.x - m - xf.z) / xf.x;
    l.y = l.y / xf.y;
    return d * l.x + float2(-d.y, d.x) * l.y;
}

int SectorOf(float2 q)
{
    float a = atan2(q.y, q.x);
    return ((int)floor((a + PI * 0.5) / (PI * 0.25) + 0.5) + 16) & 7;
}

// hub + petals (the fills on the disc), with gooey bridges while they bud; wHub = how much the hub owns this point
float FillSDF(float2 q, out float wHub, out int sp)
{
    int s = SectorOf(q);
    sp = s;
    float d = length(q) - C[S_Hub].x;
    wHub = 1;
    [unroll] for (int j = -1; j <= 1; j++)
    {
        int p = (s + j + 8) & 7;
        float4 xf = C[S_FillXf + p];
        float wa;
        d = sminW(d, sdPetal(q, p, xf), xf.w, wa);
        wHub *= wa;
    }
    return d;
}

// ---------------------------------------------------------------- the big glass pieces
// disc (a droplet while it opens) + text field + two side panels, fused by smooth union while they bud.
// w: weights of disc / field / panels (for their bezel sizes)
float BaseSDF(float2 p, out float3 w)
{
    float4 c = C[S_Center], wv = C[S_DiscWarp];
    float2 q = p - c.xy;
    float dd = (length(q / wv.xy) - c.z) * min(wv.x, wv.y);
    float4 F = C[S_Field], Ff = C[S_FieldFx];
    float df = sdRoundBox(p - (F.xy + F.zw * 0.5), F.zw * 0.5, min(F.z, F.w) * 0.5) + Ff.y;
    float4 L = C[S_PanelL], R = C[S_PanelR], Pf = C[S_PanelFx];
    float dl = sdRoundBox(p - (L.xy + L.zw * 0.5), L.zw * 0.5, min(Pf.x, min(L.z, L.w) * 0.5)) + Pf.w;
    float dr = sdRoundBox(p - (R.xy + R.zw * 0.5), R.zw * 0.5, min(Pf.x, min(R.z, R.w) * 0.5)) + Pf.w;
    float w1, w2, w3;
    float d = sminW(dd, df, Ff.x, w1);
    d = sminW(d, dl, Pf.y, w2);
    d = sminW(d, dr, Pf.z, w3);
    w = float3(w1 * w2 * w3, (1 - w1) * w2 * w3, 1 - w2 * w3);
    return d;
}
float BaseD(float2 p) { float3 w; return BaseSDF(p, w); }

// ---------------------------------------------------------------- the lens (selection)
// bulged petal(s) + a bead that follows the stick + the hub lens, fused (smooth union).
// lc: the lens's local centre (weighted), for magnifying what is under it.
float LensSDF(float2 p, out float2 lc)
{
    float2 c = C[S_Center].xy;
    float2 q = p - c;
    float kL = C[S_LensFx].z, erode = C[S_Misc].y;
    float d = 1e4;
    float3 acc = 0;
    // the bead: a drop riding the ring with the stick, stretched along its motion
    float4 B = C[S_Bead], T = C[S_BeadTail];
    bool bead = B.w > 0.002;
    float db = 1e4;
    if (bead)
    {
        float2 e = T.xy - B.xy, w = p - B.xy;
        db = length(w - e * saturate(dot(w, e) / max(dot(e, e), 1e-4))) - B.z * (0.35 + 0.65 * saturate(B.w));
        d = db;
        acc += float3(B.xy, 1) * exp(-max(db, 0) * 0.06) * saturate(B.w);
    }
    // a selected petal is the bead spreading into the petal's shape (SDF morph): it flows out of the
    // drop when the stick settles and drains back into it when the stick moves on
    float m = C[S_PetalMisc].x;
    [loop] for (int i = 0; i < 8; i++)
    {
        float4 lx = C[S_LensXf + i];
        if (lx.w > 0.002)
        {
            float t = saturate(lx.w);
            float dp = sdPetal(q, i, lx);
            float di = bead ? lerp(db, dp, t * t * (3 - 2 * t)) : dp + (1 - t) * erode;
            d = smin(d, di, kL);
            acc += float3(c + PDIR[i] * (m + lx.z), 1) * exp(-max(di, 0) * 0.06) * t;
        }
    }
    float4 H = C[S_Hub];
    if (H.y > 0.002)
    {
        float dh = length(q) - H.z + (1 - saturate(H.y)) * H.z * 1.05;
        d = smin(d, dh, kL);
        acc += float3(c, 1) * exp(-max(dh, 0) * 0.06) * saturate(H.y);
    }
    lc = acc.z > 1e-5 ? acc.xy / acc.z : c;
    return d;
}float LensD(float2 p) { float2 lc; return LensSDF(p, lc); }

// ---------------------------------------------------------------- optics
// The bezel: a convex squircle y = (1 - (1 - x)^4)^(1/4), x = 0 at the rim .. 1 where it goes flat.
// Light through it bends by Snell's law (n = 1.5): the backdrop shifts inward-outward by this much
// (0..1, normalised; BEND_MAX is computed on the CPU). slope: the surface slope (for Fresnel).
float Bend(float x, out float slope)
{
    x = saturate(x);
    float t = 1 - x, t4 = t * t * t * t;
    float base = max(1 - t4, 1e-5);
    float h = pow(base, 0.25);
    float dh = t * t * t * pow(base, -0.75);
    slope = THICK * dh;
    float th1 = atan(slope);
    float th2 = asin(sin(th1) / 1.5);
    return tan(th1 - th2) * (0.35 + THICK * h) / BEND_MAX;
}

float2 UV(float2 p) { return p * C[S_Canvas].zw; }

float3 Blurred(float2 p)
{
    float3 c = T1.SampleLevel(S, UV(p), 0).rgb;
    float l = dot(c, LUMW);
    return saturate(lerp(l.xxx, c, C[S_Level].z));          // vibrancy: a saturation lift
}

// adaptive tint: a light base that grows with the level, plus darkening only where the backdrop
// is bright (a white page), from the smoothed luminance (four taps ~24 px apart, so no blocks).
// bright (0..1) also strengthens the dark halo behind the white ink.
float TintAlpha(float2 p, out float bright)
{
    float2 o = 12 * K1() * C[S_Canvas].zw, uv = UV(p);
    float2 a = T2.SampleLevel(S, uv - o, 0).rg + T2.SampleLevel(S, uv + o, 0).rg
             + T2.SampleLevel(S, uv + float2(o.x, -o.y), 0).rg + T2.SampleLevel(S, uv + float2(-o.x, o.y), 0).rg;
    a *= 0.25;
    float lum = lerp(a.x, a.y, 0.25);
    bright = smoothstep(0.50, 0.92, lum);
    float lev = C[S_Level].x;
    float base = 0.02 + 0.80 * lev * lev;                                // near-zero global tint below ~50
    return min(0.94, base + (1 - base) * bright * C[S_Level].y);
}

// specular: a soft bright band just inside the edge that faces the light (falling off inward), a
// hairline at the very edge, a dimmer pair on the opposite side; follows the light angle.
float Specular(float2 nOut, float dIn, float bezelW, float strength, float2 L, float I)
{
    float k = K1();
    float f = dot(nOut, L);
    float front = pow(saturate(0.5 + 0.5 * f), 4), back = pow(saturate(0.5 - 0.5 * f), 4);   // broad: curves round the edge
    float hair = exp(-max(0, dIn - 0.4 * k) / (0.9 * k));
    float bw = max(2.5 * k, bezelW * 0.22);
    float band = exp(-pow(max(0, dIn - 1.0 * k) / bw, 1.5));
    return strength * I * (front * (0.70 * hair + 0.50 * band) + back * (0.30 * hair + 0.16 * band) + 0.06 * hair);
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

// ---------------------------------------------------------------- text
float2 Atlas(float2 texel) { return T3.SampleLevel(S, texel * C[S_Atlas].zw, 0).rg; }

// petal glyph g (0..31) at rest point rp (relative to the disc centre), magnified by mag about its own centre
float2 PetalGlyph(float2 rp, int g, float mag)
{
    float4 uv = C[S_Glyph + g];            // atlas x, y, w, h (texels)
    float4 gp = C[S_GlyphPos + g];         // top-left (rel. centre), box centre (rel. centre)
    float2 local = (rp - gp.zw) / mag + (gp.zw - gp.xy);
    if (local.x < 0 || local.y < 0 || local.x > uv.z || local.y > uv.w) return 0;
    return Atlas(uv.xy + local);
}

// the four letters of the petal whose sector holds lp (lp: canvas px), each magnified about itself
float2 PetalLetters(float2 lp, float mag)
{
    float2 q = lp - C[S_Center].xy;
    int s = SectorOf(q);
    float4 xf = C[S_LetterXf + s];
    if (xf.w <= 0.003) return 0;
    float2 rp = PetalRestPoint(q, s, xf);
    float4 pr = C[S_Press];                 // x = glyph index, y = its pulse scale
    float2 a = 0;
    [unroll] for (int f = 0; f < 4; f++)
    {
        int g = s * 4 + f;
        float sc = mag * (g == (int)pr.x ? pr.y : 1);
        a = max(a, PetalGlyph(rp, g, sc));
    }
    return a * xf.w;
}

// text instances of group gi (field text, caption, panel rows, hub glyphs, flyers)
float2 Group(float2 p, int gi)
{
    float4 bb = C[S_GroupB + gi];
    if (p.x < bb.x || p.y < bb.y || p.x > bb.z || p.y > bb.w) return 0;
    float4 gr = C[S_GroupR + gi];
    int s = (int)gr.x, n = (int)gr.y;
    float2 a = 0;
    [loop] for (int i = 0; i < n; i++)
    {
        float4 ia = C[S_Inst + 2 * (s + i)], ib = C[S_Inst + 2 * (s + i) + 1];
        float2 local = (p - ia.xy) / ia.z;
        if (local.x >= 0 && local.y >= 0 && local.x <= ib.z && local.y <= ib.w)
            a = max(a, Atlas(ib.xy + local) * ia.w);
    }
    return a;
}

float3 Over(float3 c, float3 ink, float a) { return c * (1 - a) + ink * a; }

// ---------------------------------------------------------------- one layer: everything but the lens
// gp: where geometry and backdrop are evaluated; lp: where labels are sampled; mag: label magnification.
// Returns premultiplied colour; .a = coverage of glass (+ its shadow outside).
float4 Layer(float2 gp, float2 lp, float mag, float lensShadow, bool fills)
{
    float k = K1();
    float3 w;
    float d = BaseSDF(gp, w);
    float4 mt = C[S_Center];
    float mat = C[S_DiscWarp].z;                                         // materialise: lensing ramps in
    // shadows: wide ambient + tight contact (Apple's floating glass)
    float sa = 0.20 * Phi(-BaseD(gp - float2(0, 12 * k)) / (20 * k));
    float sc = 0.10 * Phi(-BaseD(gp - float2(0, 2 * k)) / (3 * k));
    float shadow = (1 - (1 - sa) * (1 - sc)) * mat;
    float cov = saturate(0.5 - d);
    if (cov <= 0) return float4(0, 0, 0, shadow);

    // edge normal (outward) from the SDF gradient
    float e = 0.5;
    float2 g = float2(BaseD(gp + float2(e, 0)) - BaseD(gp - float2(e, 0)), BaseD(gp + float2(0, e)) - BaseD(gp - float2(0, e)));
    float2 nOut = g / max(length(g), 1e-5);
    float4 bz = C[S_Bezel];                                              // disc bezel, disc refract, field bezel, field refract (px)
    float4 bz2 = C[S_Bezel2];                                            // panel bezel, panel refract
    float bezel = dot(w, float3(bz.x, bz.z, bz2.x));
    float refr = dot(w, float3(bz.y, bz.w, bz2.y)) * mat;
    float x = saturate(-d / bezel), slope;
    float off = refr * Bend(x, slope);
    float2 sp = gp - nOut * off;                                         // the bent ray lands further inside

    // fills on the disc (petals + hub): glass on glass, a small bezel of their own
    float2 q = gp - mt.xy;
    float fillA = 0, fillRim = 0, wHub = 0, dfl = 1e4;
    float2 nf = 0;
    float xf = 1;
    int sp8 = 0;
    if (fills && w.x > 0.5 && length(q) < (C[S_PetalGeom].y + 12 * k) * max(C[S_DiscWarp].x, C[S_DiscWarp].y))
    {
        dfl = FillSDF(q, wHub, sp8);
        if (dfl < 2)
        {
            float hw, hw2; int s2, s3;
            float2 gf = float2(FillSDF(q + float2(e, 0), hw, s2) - FillSDF(q - float2(e, 0), hw, s2),
                               FillSDF(q + float2(0, e), hw2, s3) - FillSDF(q - float2(0, e), hw2, s3));
            nf = gf / max(length(gf), 1e-5);
            float alphaP = C[S_FillA + (sp8 >> 2)][sp8 & 3];
            float alpha = lerp(alphaP, C[S_Hub].w, wHub);
            fillA = saturate(0.5 - dfl) * alpha;
            xf = saturate(-dfl / bz2.z);
            float s2_;
            sp -= nf * (bz2.w * Bend(xf, s2_)) * alpha * mat;                // each key is a small lens of its own
            fillRim = alpha;
        }
    }

    // the backdrop through the glass, with dispersion (red bends more, blue less)
    float2 disp = nOut * off * C[S_Level].w;
    float3 col;
    col.r = Blurred(sp - disp).r;
    col.g = Blurred(sp).g;
    col.b = Blurred(sp + disp).b;
    col += (1 - col) * 0.05 * (1 - x) * mat;                             // light gathers in the curved band

    // tint: light, darker only over bright backdrops
    float bright;
    float ta = TintAlpha(gp, bright) * mat;
    col = lerp(col, float3(0.110, 0.110, 0.118), ta);

    // Fresnel: the steep rim reflects the surroundings and brightens (Schlick, F0 = 0.04 for n = 1.5)
    float cosT = rsqrt(1 + slope * slope);
    float F = 0.04 + 0.96 * pow(1 - cosT, 5);
    float3 env = saturate(Blurred(gp + nOut * (6 * k + 0.6 * bezel * (1 - x))) * 1.1 + 0.12);
    col = lerp(col, env, F * 0.35 * mat);
    col += (1 - col) * F * 0.16 * mat;

    // specular band + bloom catching the edge
    float2 Lact = C[S_Light].xy;
    float2 Lrest = float2(cos(C[S_Light].w), sin(C[S_Light].w));
    float2 L = lerp(Lrest, Lact, w.x);
    L = dot(L, L) > 1e-8 ? normalize(L) : Lrest;
    float I = lerp(1.0, C[S_Light].z, w.x);
    float spec = Specular(nOut, -d, bezel, 1.0, L, I) * mat;
    spec += Bloom(gp, 1.6) * 0.55 * exp(-max(0, -d) / (6 * k));
    col += (1 - col) * saturate(spec);

    // keys (glass on glass): a faint lift, their own lensing (above) and their own specular edge
    if (fillA > 0)
    {
        col = lerp(col, float3(1, 1, 1), fillA * lerp(0.07, 0.05, wHub));
        float fr = Specular(nf, -dfl, bz2.z, 0.55, Lact, C[S_Light].z) * fillRim;
        col += (1 - col) * saturate(fr) * saturate(0.5 - dfl);
    }
    // a soft glow from a press spreads into nearby glass
    col += float3(1, 0.97, 0.92) * Bloom(gp, 1.8) * 0.16;

    col *= 1 - lensShadow;

    // ink on the glass: petal letters (with a soft dark halo for busy backdrops), field text, panels, caption
    float2 t = PetalLetters(lp, mag);
    {
        float2 ft = Group(lp, 0);
        float4 fx = C[S_FieldText];
        if (fx.z > 0) ft *= saturate((lp.x - fx.x) / max(fx.y - fx.x, 1));
        t = max(t, ft);
        t = max(t, Group(lp, 2));
    }
    col *= 1 - t.g * lerp(0.30, 0.72, bright);                          // a soft local shadow behind the ink, deeper over white
    col = Over(col, float3(1, 1, 1), t.r);
    // caret
    float4 cr = C[S_Caret];
    if (cr.w > 0.002)
    {
        float dc = sdRoundBox(lp - cr.xy, float2(1.25 * k, 16 * k), 1.25 * k);
        col = Over(col, float3(0.039, 0.518, 1.0), saturate(0.5 - dc) * cr.w);
    }
    return float4(col * cov, cov + shadow * (1 - cov));
}

// the caption under the keyboard (mode + glass level) with its live / still dot, over premultiplied o
float4 Caption(float2 p, float4 o)
{
    float2 cap = Group(p, 1);
    float4 cd = C[S_CapDot];
    float da = saturate(0.5 - (length(p - cd.xy) - cd.z)) * cd.w;
    if (cap.r + cap.g + da <= 0) return o;
    float halo = cap.g * 0.30 * (1 - cap.r);                               // a soft dark halo keeps it legible
    o = float4(o.rgb * (1 - halo), o.a + (1 - o.a) * halo);
    float a = cap.r * 0.78;
    o = float4(o.rgb * (1 - a) + float3(0.94, 0.94, 0.97) * a, o.a + (1 - o.a) * a);
    o = float4(o.rgb * (1 - da) + C[S_CapColor].rgb * da, o.a + (1 - o.a) * da);
    return o;
}

// ---------------------------------------------------------------- the lens on top
float4 PS_Glass(VO i) : SV_Target
{
    float2 p = i.pos.xy;
    float k = K1();
    float d0 = BaseD(p);
    if (d0 > 80 * k) return Caption(p, 0);

    bool lensOn = C[S_Misc].w > 0.5;
    float dL = 1e4, lensShadow = 0;
    float2 lc = 0;
    if (lensOn)
    {
        dL = LensSDF(p, lc);
        if (dL < 45 * k)
            lensShadow = C[S_LensFx].y * Phi(-LensD(p - float2(0, 7 * k)) / (9 * k));
    }
    float lensCov = saturate(0.5 - dL);
#if DBG == 1
    { float3 dbg; float dq; float3 ww; float db0 = BaseSDF(p, ww); return float4(lensCov, frac(dL / 8) * 0.5, saturate(-db0 / 30) * 0.5, 1); }
#endif
    float4 o = 0;
    if (lensCov < 1) o = Layer(p, p, 1, lensShadow, true);
    if (lensCov > 0)
    {
        float e = 0.5;
        float2 g = float2(LensD(p + float2(e, 0)) - LensD(p - float2(e, 0)), LensD(p + float2(0, e)) - LensD(p - float2(0, e)));
        float2 nOut = g / max(length(g), 1e-5);
        float4 lf = C[S_LensOpt];                                      // bezel px, refract px, magnify, label magnify
        float x = saturate(-dL / lf.x), slope;
        float off = lf.y * Bend(x, slope);
        // under the lens: the keyboard's own layer, magnified about the lens's centre and bent at its rim
        float2 gq = lc + (p - lc) / lf.z - nOut * off;
        float2 lq = p - nOut * off;
        float4 u = Layer(gq, lq, lf.w, 0, false);              // one clear body: no petal / hub fills inside
        float3 col = u.a > 0 ? u.rgb / u.a : 0;
        // chromatic fringe on what the rim bends most (the white ink): red / blue ink sampled apart
        float dsp = off * C[S_Level].w * 2.2;
        float inkR = PetalLetters(lq + nOut * dsp, lf.w).r, inkB = PetalLetters(lq - nOut * dsp, lf.w).r, inkG = PetalLetters(lq, lf.w).r;
        col.r = saturate(col.r + (inkR - inkG) * 0.85);
        col.b = saturate(col.b + (inkB - inkG) * 0.85);
        // clear glass: a faint white lift, kept low enough for white letters on top
        float lu = dot(col, LUMW);
        float lift = min(C[S_LensFx].x, max(0, (0.44 - lu) / max(1 - lu, 0.05)));
        col = lerp(col, float3(1, 1, 1), lift);
        col += (1 - col) * 0.07 * (1 - x);
        // Fresnel and a strong rim
        float cosT = rsqrt(1 + slope * slope);
        float F = 0.04 + 0.96 * pow(1 - cosT, 5);
        float3 env = saturate(Blurred(p + nOut * (6 * k + 14 * k * (1 - x))) * 1.2 + 0.18);
        col = lerp(col, env, F * 0.45);
        col += (1 - col) * F * 0.18;
        float rim = Specular(nOut, -dL, lf.x, 1.5, C[S_Light].xy, C[S_Light].z);
        // press: light blooms from inside the lens at the press point
        float bl = Bloom(p, 1.0);
        rim += bl * 0.9 * exp(-max(0, -dL) / (5 * k));
        col += (1 - col) * saturate(rim);
        col += (1 - col) * float3(1, 0.97, 0.92) * (bl * 0.22 + Bloom(p, 0.45) * 0.10);
        o = lerp(o, float4(saturate(col), 1), lensCov);
    }
    // above the glass: hub glyphs (on the hub lens) and letters flying to the field
    float2 top = max(Group(p, 3), Group(p, 4));
    if (top.r + top.g > 0)
    {
        o.rgb *= 1 - 0.25 * top.g;
        o = float4(o.rgb * (1 - top.r) + top.r, o.a + (1 - o.a) * max(top.r, top.g * 0.25));
    }
    return Caption(p, o);
}
