// Grip GPU glass - one static Liquid Glass piece on the GPU (piece.hlsl): the per-pixel half of
// LiquidEngine.Build. The CPU engine still makes the shape (coverage mask, exact distance transform,
// smoothed distance - cached per shape) and still owns the piece cache; this only replaces the remap /
// tint / light loop, so a GPU piece has exactly the CPU piece's outline and alpha, and every caller of
// Glass.Liquid (menus, Settings, tray card, HUD, the CPU keyboards) gets the new light for free.
// Textures grow to the largest piece seen and are reused; the backdrop is uploaded once per snapshot.
using System;
using System.Drawing;
using System.Drawing.Imaging;

static unsafe class GpuGlass
{
    static int gen = -1;
    static IntPtr ps, cb;
    static GpuTex geoTex, target, stage;
    static float[] geoBuf = new float[0];
    static int[] outBuf = new int[0];
    static readonly float[] P = new float[8 * 4];

    // the last few backdrops, by bitmap identity (a menu and its submenu alternate)
    const int Backdrops = 4;
    static readonly GpuTex[] bdTex = new GpuTex[Backdrops];
    static readonly WeakReference[] bdOf = new WeakReference[Backdrops];
    static readonly long[] bdUsed = new long[Backdrops];
    static long tick;
    static bool loggedFail;

    /// Pieces built on the GPU since start (tests, perf notes).
    public static int Built;
    /// Milliseconds the last GPU piece took, start to finished bitmap.
    public static double LastMs;

    public static void Precompile() { GpuDevice.Bytecode("piece.hlsl", null, "PS_Piece", true); }

    static void Ensure(GpuDevice d)
    {
        if (gen == GpuHost.Generation && ps != IntPtr.Zero) return;
        DeviceGone();
        ps = d.Shader("piece.hlsl", null, "PS_Piece", true);
        cb = d.ConstBuffer(P.Length * 4);
        gen = GpuHost.Generation;
    }

    /// The device went away with everything made on it.
    internal static void DeviceGone()
    {
        ps = cb = IntPtr.Zero;
        geoTex = target = stage = null;
        for (int i = 0; i < Backdrops; i++) { bdTex[i] = null; bdOf[i] = null; }
        gen = -1;
    }

    /// A snapshot is done with: free its texture now rather than when its slot is reused.
    public static void Release(Bitmap backdrop)
    {
        if (backdrop == null || gen < 0) return;
        lock (GpuHost.Sync)
        {
            if (gen != GpuHost.Generation) return;
            var d = GpuHost.Ensure();
            for (int i = 0; i < Backdrops; i++)
                if (bdOf[i] != null && (bdOf[i].Target == null || ReferenceEquals(bdOf[i].Target, backdrop)))
                {
                    if (d != null) d.Free(bdTex[i]);
                    bdTex[i] = null; bdOf[i] = null;
                }
        }
    }

    static GpuTex Backdrop(GpuDevice d, Bitmap backdrop, int[] px, int w, int h)
    {
        int free = -1, oldest = 0;
        for (int i = 0; i < Backdrops; i++)
        {
            if (bdOf[i] != null && ReferenceEquals(bdOf[i].Target, backdrop) && bdTex[i] != null) { bdUsed[i] = ++tick; return bdTex[i]; }
            if (bdOf[i] == null || bdOf[i].Target == null) free = i;
            if (bdUsed[i] < bdUsed[oldest]) oldest = i;
        }
        int s = free >= 0 ? free : oldest;
        if (bdTex[s] != null && (bdTex[s].W != w || bdTex[s].H != h)) { d.Free(bdTex[s]); bdTex[s] = null; }
        if (bdTex[s] == null) bdTex[s] = d.Plain(w, h);
        d.Upload(bdTex[s], px);
        bdOf[s] = new WeakReference(backdrop);
        bdUsed[s] = ++tick;
        return bdTex[s];
    }

    /// The finished piece (W x H premultiplied ARGB), or null when the GPU can't make it (the caller
    /// then runs the CPU loop). cov / dist / smooth / B: LiquidEngine's geometry for the shape;
    /// px (pxW x pxH): the backdrop's pixels; R: the piece's box in the backdrop's coordinates;
    /// refractPx: the shift at the very edge; tintA: the tint alpha the caller chose for the piece.
    public static Bitmap Build(Rectangle R, byte[] cov, float[] dist, float[] smooth, float B, float refractPx,
                               Bitmap backdrop, int[] px, int pxW, int pxH, float k, LiquidOptions o, float tintA, float sheenH, float top)
    {
        if (!GpuHost.Ready) return null;
        int W = R.Width, H = R.Height, N = W * H;
        if (W > 8192 || H > 8192 || pxW > 8192 || pxH > 8192) return null;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();

        // the piece's own mean backdrop brightness (every 3rd pixel): the per-pixel tint swings around
        // the caller's alpha by how much brighter / darker each spot is than this
        double sum = 0;
        int n = 0;
        int x0 = Math.Max(0, R.X), y0 = Math.Max(0, R.Y), x1 = Math.Min(pxW, R.Right), y1 = Math.Min(pxH, R.Bottom);
        for (int y = y0; y < y1; y += 3)
        {
            int row = y * pxW;
            for (int x = x0; x < x1; x += 3)
            {
                int c = px[row + x];
                sum += 0.2126 * ((c >> 16) & 255) + 0.7152 * ((c >> 8) & 255) + 0.0722 * (c & 255);
                n++;
            }
        }
        float mean = n == 0 ? 0.5f : (float)(sum / n / 255);

        lock (GpuHost.Sync)
        {
            try
            {
                var d = GpuHost.Ensure();
                if (d == null) return null;
                Ensure(d);
                // geometry: r = distance, g = smoothed distance, b = coverage
                if (geoBuf.Length < N * 4) geoBuf = new float[N * 4];
                var gb = geoBuf;
                for (int i = 0, j = 0; i < N; i++, j += 4) { gb[j] = dist[i]; gb[j + 1] = smooth[i]; gb[j + 2] = cov[i] * (1f / 255f); }
                if (geoTex == null || geoTex.W < W || geoTex.H < H)
                {
                    int gw = Math.Max(W, geoTex == null ? 0 : geoTex.W), gh = Math.Max(H, geoTex == null ? 0 : geoTex.H);
                    d.Free(geoTex); d.Free(target); d.Free(stage);
                    geoTex = target = stage = null;
                    geoTex = d.Texture(gw, gh, GpuDevice.FMT_RGBA32F, false, true, GpuDx.USAGE_DEFAULT, 0, IntPtr.Zero, 0);
                    target = d.Target(gw, gh);
                    stage = d.Staging(gw, gh);
                }
                fixed (float* g = gb) d.UploadRows(geoTex, (IntPtr)g, W * 16, W, H);
                GpuTex bd = Backdrop(d, backdrop, px, pxW, pxH);

                float level = Glass.Level;
                float slope = (0.40f + (0.12f - 0.40f) * level) * o.TintScale;      // the slope of Glass.TintAlpha
                var p = P;
                p[0] = R.X; p[1] = R.Y; p[2] = 1f / pxW; p[3] = 1f / pxH;
                p[4] = B; p[5] = refractPx; p[6] = k; p[7] = Math.Max(0.5f, o.Magnify);
                p[8] = o.Tint.R / 255f; p[9] = o.Tint.G / 255f; p[10] = o.Tint.B / 255f; p[11] = Math.Max(0, Math.Min(0.97f, tintA * o.TintScale));
                p[12] = mean; p[13] = slope; p[14] = o.Rim; p[15] = o.Sheen;
                p[16] = sheenH; p[17] = top; p[18] = R.X + W / 2f; p[19] = R.Y + H / 2f;
                p[20] = (float)Math.Cos(GpuFrame.RestLight); p[21] = (float)Math.Sin(GpuFrame.RestLight); p[22] = W; p[23] = H;
                p[24] = GpuShapeScene.Dispersion; p[25] = Math.Min(1f, o.Rim); p[26] = 6 * k; p[27] = 0;
                d.SetConstants(cb, p, p.Length);
                d.Pass(target, W, H, ps, cb, bd, geoTex, null, null, null, null);
                d.Unbind();
                d.CopyRegion(stage.T, 0, 0, target.T, 0, 0, W, H);
                if (outBuf.Length < N) outBuf = new int[N];
                d.Read(stage, outBuf, W, H);
            }
            catch (Exception ex)
            {
                GpuHost.Failed(ex, "glass piece");
                if (!loggedFail) { loggedFail = true; Log.Write("gpu", "glass piece fell back to the software renderer: " + ex.Message); }
                return null;
            }
            var img = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
            var bits = img.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                if (bits.Stride == W * 4) System.Runtime.InteropServices.Marshal.Copy(outBuf, 0, bits.Scan0, N);
                else for (int y = 0; y < H; y++) System.Runtime.InteropServices.Marshal.Copy(outBuf, y * W, bits.Scan0 + y * bits.Stride, W);
            }
            finally { img.UnlockBits(bits); }
            Built++;
            LastMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            return img;
        }
    }
}
