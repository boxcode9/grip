// LiquidTrial - one keyboard canvas on the GPU: the backdrop (sharp), its blur and smoothed
// luminance, the atlas, and the frame (scene constants -> glass shader -> a target).
using System;

sealed class Engine : IDisposable
{
    public readonly Gpu G;
    public readonly Scene Sc;
    public readonly int CW, CH;
    public readonly float K;
    public Tex Sharp, Snap, Half, Quarter, HA, HB, QA, QB, LumT, AtlasT;
    Tex blurred;
    public Tex BlurredTex { get { return blurred; } }
    readonly float[] cb = new float[Scene.NC * 4];
    bool dirty = true, lumFresh = true;
    float blurredLevel = -1;
    double lastBackdrop = -10, lastFrame;

    public Engine(IntPtr monitor, Scene sc, int cw, int ch)
    {
        Sc = sc;
        K = sc.K;
        CW = cw; CH = ch;
        G = new Gpu(monitor);
        Sharp = G.Texture(cw, ch, Dx.FMT_B8G8R8A8, false, true, Dx.USAGE_DEFAULT, 0, IntPtr.Zero, 0);
        Snap = G.Texture(cw, ch, Dx.FMT_B8G8R8A8, false, true, Dx.USAGE_DEFAULT, 0, IntPtr.Zero, 0);
        int hw = (cw + 1) / 2, hh = (ch + 1) / 2, qw = (hw + 1) / 2, qh = (hh + 1) / 2;
        Half = G.Target(hw, hh); HA = G.Target(hw, hh); HB = G.Target(hw, hh);
        Quarter = G.Target(qw, qh); QA = G.Target(qw, qh); QB = G.Target(qw, qh);
        LumT = G.Target((cw + 15) / 16, (ch + 15) / 16);
        var a = sc.Atlas;
        unsafe
        {
            fixed (byte* p = a.Px)
                AtlasT = G.Texture(Atlas.Width, a.Height, Dx.FMT_R8G8_UNORM, false, true, Dx.USAGE_IMMUTABLE, 0, (IntPtr)p, Atlas.Width * 2);
        }
    }

    /// A still backdrop (snapshot / test picture): becomes both the snapshot and the current backdrop.
    public void SetSnapshot(int[] px)
    {
        G.Upload(Snap, px);
        G.Copy(Sharp, Snap);
        dirty = true;
        lumFresh = true;
    }

    /// The live source wrote new pixels into Sharp.
    public void BackdropChanged(double now) { dirty = true; lastBackdrop = now; }

    /// The smoothed tint still catching up with a backdrop change (keep drawing a little longer).
    public bool Settling(double now) { return now - lastBackdrop < 0.8; }

    /// Blur radius (sigma, px) for a glass level: nearly clear at 0, soft colour and shapes at 0.35, frosted at 1.
    public static float BlurPx(float level, float k) { return k * (1.6f + 9 * level + 9 * level * level); }

    /// Backdrop passes (only when the backdrop or the blur changed), then the glass into target.
    public void Render(Tex target, double now, float dt, Gpu.Stamps stamps)
    {
        float level = Sc.LevelNow;
        if (stamps != null) stamps(1);
        if (dirty || Math.Abs(level - blurredLevel) > 1e-4f)
        {
            float sigma = BlurPx(level, K);
            G.Down(Sharp, Half);
            if (sigma >= 12 * K)
            {
                G.Down(Half, Quarter);
                G.Blur(Quarter, QA, QB, sigma / 4f * Quarter.W / (CW / 4f));
                blurred = QB;
            }
            else
            {
                G.Blur(Half, HA, HB, sigma / 2f);
                blurred = HB;
            }
            dirty = false;
            blurredLevel = level;
            float blend = lumFresh ? 1f : (float)(1 - Math.Exp(-Math.Max(dt, 1e-3) / 0.22));
            G.Lum(blurred, LumT, CW, CH, blend);
            lumFresh = false;
        }
        else if (Settling(now))
        {
            G.Lum(blurred, LumT, CW, CH, (float)(1 - Math.Exp(-Math.Max(dt, 1e-3) / 0.22)));
        }
        if (stamps != null) stamps(2);
        Sc.Fill(cb, CW, CH);
        G.SetMain(cb);
        G.Glass(target, Sharp, blurred, LumT, AtlasT);
        if (stamps != null) stamps(3);
        lastFrame = now;
    }

    public int Release() { return G.Dispose2(); }
    public void Dispose() { Release(); }
}
