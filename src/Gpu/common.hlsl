// Grip GPU glass - shared HLSL: the full-screen vertex shader, the backdrop passes (1/2 downsample,
// separable Gaussian, smoothed luminance) and the optics every glass shader uses (Snell bend through a
// convex squircle bezel, the specular band, soft-shadow CDF, smooth union).
// The C# side puts #defines in front (THICK, BEND_MAX and each shader's constant slots), so layouts
// cannot drift between CPU and GPU. Units: pixels. Colour maths is in display (gamma) space, like the
// desktop it composes with; glass outputs are premultiplied.

cbuffer AUX : register(b1) { float4 A0; float4 A1; float4 AW[16]; };

Texture2D T0 : register(t0);
Texture2D T1 : register(t1);
Texture2D T2 : register(t2);
Texture2D T3 : register(t3);
Texture2D T4 : register(t4);
Texture2D T5 : register(t5);
SamplerState S : register(s0);     // bilinear, clamp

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

// luminance of a 16x16 canvas block (4x4 bilinear taps of the blurred backdrop): r = mean, g = max;
// blended over the previous value with a blend factor (exponential moving average = temporal
// smoothing of the tint)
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

// =====================================================================================  optics
#define PI 3.14159265
static const float3 LUMW = float3(0.2126, 0.7152, 0.0722);

float smin(float a, float b, float k)
{
    if (k < 0.01) return min(a, b);
    float h = saturate(0.5 + 0.5 * (b - a) / k);
    return lerp(b, a, h) - k * h * (1 - h);
}
// wa: how much of the result is `a` (1) rather than `b` (0)
float sminW(float a, float b, float k, out float wa)
{
    if (k < 0.01) { wa = a < b ? 1 : 0; return min(a, b); }
    float h = saturate(0.5 + 0.5 * (b - a) / k);
    wa = h;
    return lerp(b, a, h) - k * h * (1 - h);
}
float sdRoundBox(float2 p, float2 hb, float r) { float2 q = abs(p) - hb + r; return length(max(q, 0)) + min(max(q.x, q.y), 0) - r; }
float Phi(float x) { return 1 / (1 + exp(-1.702 * x)); }                     // normal CDF (logistic fit): soft shadows

// The bezel: a convex squircle y = (1 - (1 - x)^4)^(1/4), x = 0 at the rim .. 1 where it goes flat.
// Light through it bends by Snell's law (n = 1.5): the backdrop shifts by this much (0..1, normalised;
// BEND_MAX is computed on the CPU). slope: the surface slope (for Fresnel).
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

// Fresnel reflectance of the bezel at this slope (Schlick, F0 = 0.04 for n = 1.5)
float Fresnel(float slope)
{
    float cosT = rsqrt(1 + slope * slope);
    return 0.04 + 0.96 * pow(1 - cosT, 5);
}

// specular: a soft bright band just inside the edge that faces the light (falling off inward), a
// hairline at the very edge, a dimmer pair on the opposite side; follows the light direction L.
// nOut: outward edge normal, dIn: px inside the edge, bezelW: the bezel's width, k: UI scale.
float Specular(float2 nOut, float dIn, float bezelW, float strength, float2 L, float I, float k)
{
    float f = dot(nOut, L);
    float front = pow(saturate(0.5 + 0.5 * f), 4), back = pow(saturate(0.5 - 0.5 * f), 4);   // broad: curves round the edge
    float hair = exp(-max(0, dIn - 0.4 * k) / (0.9 * k));
    float bw = max(2.5 * k, bezelW * 0.22);
    float band = exp(-pow(max(0, dIn - 1.0 * k) / bw, 1.5));
    return strength * I * (front * (0.70 * hair + 0.50 * band) + back * (0.30 * hair + 0.16 * band) + 0.06 * hair);
}
