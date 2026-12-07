// Octo GPU glass - one static Liquid Glass piece (menus, Settings, tray card, every cached piece that
// Glass.Liquid makes). The shape comes from the CPU exactly as the software engine has it: T1 holds, per
// pixel of the piece, r = distance to the edge (px, 0 outside), g = the smoothed distance (for normals),
// b = antialiased coverage. So GPU and CPU pieces have identical outlines; only the light differs:
// this is the approved trial's optics (Snell bend, dispersion, Fresnel rim, the specular band) with the
// tint evaluated per pixel instead of once per piece.
// T0 = the blurred backdrop, window-sized (GlassSource.Under).

cbuffer PB : register(b0) { float4 P[8]; };
// P0 = piece origin in the window (x, y), 1 / backdrop size
// P1 = bezel px, refraction px, k, magnify
// P2 = tint rgb, mean tint alpha
// P3 = mean backdrop luminance, tint slope per unit luminance, rim, sheen
// P4 = sheen height px, shape top (window y), piece centre (window px)
// P5 = light direction (towards the light), piece size
// P6 = dispersion, Fresnel amount, luminance tap spacing px, 0

float3 Bd(float2 w) { return T0.SampleLevel(S, w * P[0].zw, 0).rgb; }

float4 PS_Piece(VO i) : SV_Target
{
    int2 ip = int2(i.pos.xy);
    int2 last = int2(P[5].zw) - 1;
    float3 geo = T1.Load(int3(ip, 0)).rgb;
    float cov = geo.b;
    if (cov <= 0) return 0;
    float dist = geo.r, B = P[1].x, k = P[1].z;
    float2 w = P[0].xy + i.pos.xy;                         // this pixel's centre in window coordinates

    // inward normal from the smoothed distance (as the CPU engine: one-sided at the piece's border)
    float2 nIn = 0;
    float x = 1;
    if (dist < B + 1)
    {
        float gx = T1.Load(int3(min(ip.x + 1, last.x), ip.y, 0)).g - T1.Load(int3(max(ip.x - 1, 0), ip.y, 0)).g;
        float gy = T1.Load(int3(ip.x, min(ip.y + 1, last.y), 0)).g - T1.Load(int3(ip.x, max(ip.y - 1, 0), 0)).g;
        float len = length(float2(gx, gy));
        if (len > 1e-4) nIn = float2(gx, gy) / len;
        x = min(1, dist / B);
    }
    float2 nOut = -nIn;

    // the backdrop through the glass: magnified about the piece's centre, bent at the bezel
    float slope = 0;
    float off = x < 1 ? P[1].y * Bend(x, slope) : 0;
    float2 sp = P[4].zw + (w - P[4].zw) / P[1].w + nIn * off;
    float2 dv = nIn * off * P[6].x;                        // dispersion: red bends a little more, blue less
    float3 col;
    col.r = Bd(sp + dv).r;
    col.g = Bd(sp).g;
    col.b = Bd(sp - dv).b;
    col += (1 - col) * 0.05 * (1 - x) * step(0.05, off);   // light gathers in the curved band

    // tint: the piece's own (its caller picked it for readable text), darker where the backdrop behind
    // this pixel is brighter than the piece's mean and clearer where it is darker
    float t = P[6].z;
    float3 l5 = Bd(w) + Bd(w + float2(t, t)) + Bd(w - float2(t, t)) + Bd(w + float2(t, -t)) + Bd(w + float2(-t, t));
    float lum = dot(l5, LUMW) * 0.2;
    float ta = clamp(P[2].a + P[3].y * (lum - P[3].x), 0, 0.97);
    col = lerp(col, P[2].rgb, ta);

    // Fresnel: the steep rim reflects its surroundings and brightens
    if (x < 1)
    {
        float F = Fresnel(slope) * P[6].y;
        float3 env = saturate(Bd(w + nOut * (6 * k + 0.6 * B * (1 - x))) * 1.1 + 0.12);
        col = lerp(col, env, F * 0.35);
        col += (1 - col) * F * 0.16;
    }

    // specular band on the light-facing edge + the dimmer opposite pair, then the faint top sheen
    float spec = 0;
    if (P[3].z > 0 && dist < B + 1) spec = Specular(nOut, dist, B, P[3].z, P[5].xy, 1, k);
    if (P[3].w > 0 && P[4].x > 0)
    {
        float u = (w.y - P[4].y) / P[4].x;
        if (u < 1) spec += P[3].w * 0.05 * (1 - u) * (1 - u);
    }
    col += (1 - col) * saturate(spec);
    return float4(saturate(col) * cov, cov);
}
