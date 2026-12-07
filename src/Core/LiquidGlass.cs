// Grip - the Liquid Glass engine (Apple's iOS 26 / macOS Tahoe material, done on the CPU).
// One glass piece = the blurred snapshot behind the window, bent at the curved edge (lensing),
// tinted by Glass.Level, lit by a specular rim from the top-left (plus a faint back-rim), with a
// faint top sheen. The bend follows Snell's law through a convex squircle bezel,
// y = (1 - (1 - x)^4)^(1/4), glass index 1.5: content from inside the shape is pulled out to the rim,
// so the edge magnifies like a thick lens. Red and blue bend a little more / less (dispersion).
// Each piece costs a distance transform + a remap of its pixels (~5-30 ms), so finished pieces are
// cached by shape, backdrop, level, brightness and options; redrawing one is a single DrawImage.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;

static class LiquidEngine
{
    sealed class Piece
    {
        public Bitmap Img;
        public Rectangle At;
        public WeakReference Backdrop;
        public bool HasBackdrop;          // built over a snapshot (dead once that snapshot is gone)
    }

    static readonly object gate = new object();
    static readonly Dictionary<string, Piece> cache = new Dictionary<string, Piece>();
    static readonly LinkedList<string> order = new LinkedList<string>();
    const long MaxBytes = 24L << 20;          // finished pieces kept, by pixel memory
    static long bytes;

    // one build at a time (they share the backdrop pixels below); drawing takes the cache gate
    static readonly object buildGate = new object();
    // backdrop pixels, read once per backdrop bitmap (dropped with it: Release, or when it dies)
    static WeakReference pxOf;
    static int[] px;
    static int pxW, pxH;

    // profile: displacement (0..1) by position across the bezel, x = 0 at the edge .. 1 where it goes flat
    const int Steps = 256;
    static readonly float[] bend = MakeBend();

    static float Height(float x) { x = Math.Max(0, Math.Min(1, x)); double t = 1 - x; return (float)Math.Pow(Math.Max(0, 1 - t * t * t * t), 0.25); }

    static float[] MakeBend()
    {
        var t = new float[Steps + 1];
        const double n = 1.5, thick = 0.6;      // glass index; bezel height / bezel width
        float max = 0;
        for (int i = 0; i <= Steps; i++)
        {
            double x = (double)i / Steps, dx = 0.001;
            double y0 = Height((float)Math.Max(0, x - dx)), y1 = Height((float)Math.Min(1, x + dx));
            double slope = thick * (y1 - y0) / (Math.Min(1, x + dx) - Math.Max(0, x - dx));
            double th1 = Math.Atan(slope), th2 = Math.Asin(Math.Sin(th1) / n);
            double off = Math.Tan(th1 - th2) * (0.35 + thick * Height((float)x));   // light travels through the glass above this point
            t[i] = (float)off;
            if (off > max) max = (float)off;
        }
        for (int i = 0; i <= Steps; i++) t[i] = max > 0 ? t[i] / max : 0;
        t[Steps] = 0;
        return t;
    }

    /// Draws one piece (see Glass.Liquid).
    public static void Draw(Graphics g, GraphicsPath path, Bitmap backdrop, float lum, float k, LiquidOptions o, float tintAlpha, bool solidGlass)
    {
        if (path == null || path.PointCount < 2) return;
        RectangleF b = path.GetBounds();
        if (b.Width < 1 || b.Height < 1) return;
        var R = Rectangle.FromLTRB((int)Math.Floor(b.Left) - 1, (int)Math.Floor(b.Top) - 1, (int)Math.Ceiling(b.Right) + 1, (int)Math.Ceiling(b.Bottom) + 1);
        string key = Key(path, R, backdrop, lum, k, o, tintAlpha, solidGlass);
        Piece p;
        lock (gate)
        {
            if (cache.TryGetValue(key, out p) && (backdrop == null || ReferenceEquals(p.Backdrop.Target, backdrop)))
            {
                order.Remove(key);
                order.AddFirst(key);
            }
            else p = null;
        }
        if (p == null)
        {
            p = new Piece { At = R, Backdrop = new WeakReference(backdrop), HasBackdrop = backdrop != null };
            try { lock (buildGate) p.Img = Build(path, R, backdrop, k, o, tintAlpha, solidGlass); }
            catch (Exception ex) { Log.Write("app", "liquid glass failed: " + ex.Message); return; }
            lock (gate)
            {
                Piece old;
                if (cache.TryGetValue(key, out old)) { order.Remove(key); bytes -= Size(old); if (old.Img != null) { old.Img.Dispose(); old.Img = null; } }
                cache[key] = p;
                order.AddFirst(key);
                bytes += Size(p);
                DropDead();
                while (bytes > MaxBytes && order.Count > 1) Evict(order.Last.Value);
            }
        }
        lock (gate)
        {
            if (p.Img == null) return;                          // evicted by another thread meanwhile
            var oldComp = g.CompositingMode;
            g.CompositingMode = CompositingMode.SourceOver;
            g.DrawImage(p.Img, new Rectangle(p.At.X, p.At.Y, p.At.Width, p.At.Height), 0, 0, p.At.Width, p.At.Height, GraphicsUnit.Pixel);
            g.CompositingMode = oldComp;
        }
    }

    // under gate
    static void Evict(string key)
    {
        Piece ev;
        if (!cache.TryGetValue(key, out ev)) { order.Remove(key); return; }
        cache.Remove(key);
        order.Remove(key);
        bytes -= Size(ev);
        if (ev.Img != null) { ev.Img.Dispose(); ev.Img = null; }
    }

    // under gate: pieces whose snapshot is gone can never be drawn again
    static void DropDead()
    {
        List<string> dead = null;
        foreach (var kv in cache)
            if (kv.Value.HasBackdrop && kv.Value.Backdrop.Target == null)
            {
                if (dead == null) dead = new List<string>();
                dead.Add(kv.Key);
            }
        if (dead != null) foreach (var key in dead) Evict(key);
    }

    /// A snapshot is done with (its overlay closed): drop every piece built over it, and its pixels.
    /// Call before disposing the backdrop bitmap.
    public static void Release(Bitmap backdrop)
    {
        if (backdrop == null) return;
        lock (gate)
        {
            List<string> mine = null;
            foreach (var kv in cache)
                if (kv.Value.HasBackdrop && ReferenceEquals(kv.Value.Backdrop.Target, backdrop))
                {
                    if (mine == null) mine = new List<string>();
                    mine.Add(kv.Key);
                }
            if (mine != null) foreach (var key in mine) Evict(key);
            DropDead();
        }
        GpuGlass.Release(backdrop);
        lock (buildGate)
            if (pxOf != null && (pxOf.Target == null || ReferenceEquals(pxOf.Target, backdrop))) { pxOf = null; px = null; }
    }

    /// Bytes of finished pieces held (tests).
    public static long CachedBytes { get { lock (gate) return bytes; } }

    /// Drops every cached piece (e.g. after a big change); they rebuild on the next draw.
    public static void Clear()
    {
        lock (gate)
        {
            foreach (var p in cache.Values) if (p.Img != null) { p.Img.Dispose(); p.Img = null; }
            cache.Clear();
            order.Clear();
            bytes = 0;
        }
        lock (buildGate) { pxOf = null; px = null; geos.Clear(); geoOrder.Clear(); geoBytes = 0; }
    }

    public static int Cached { get { lock (gate) return cache.Count; } }

    static long Size(Piece p) { return 4L * p.At.Width * p.At.Height; }

    static string Key(GraphicsPath path, Rectangle R, Bitmap backdrop, float lum, float k, LiquidOptions o, float ta, bool solidGlass)
    {
        // shape: point count + a hash of the points (sub-pixel, so moved shapes don't collide)
        string h = ShapeHash(path, 0, 0);
        return h + "|" + R.X + "," + R.Y + "," + R.Width + "," + R.Height + "|" +
               (backdrop == null ? "0" : RuntimeHelpers.GetHashCode(backdrop) + "x" + backdrop.Width + "x" + backdrop.Height) + "|" +
               Math.Round(lum * 50) + "|" + k.ToString("0.000") + "|" + ta.ToString("0.000") + "|" + (solidGlass ? "S" : GpuHost.Usable ? "H" : "G") + "|" +
               o.Bezel + "," + o.Refract + "," + o.TintScale + "," + o.Tint.ToArgb() + "," + o.Magnify + "," + o.Rim + "," + o.Sheen;
    }

    // under buildGate
    static void BackdropPixels(Bitmap backdrop)
    {
        if (pxOf != null && ReferenceEquals(pxOf.Target, backdrop) && px != null) return;
        px = Glass.Pixels(backdrop, PixelFormat.Format32bppArgb);
        pxW = backdrop.Width;
        pxH = backdrop.Height;
        pxOf = new WeakReference(backdrop);
    }

    sealed class Geo
    {
        public byte[] Cov;
        public float[] D, S;
        public float B;
        public long Bytes;
    }

    // shapes, by their points relative to their box (under buildGate)
    static readonly Dictionary<string, Geo> geos = new Dictionary<string, Geo>();
    static readonly LinkedList<string> geoOrder = new LinkedList<string>();
    static long geoBytes;
    const long MaxGeoBytes = 16L << 20;

    /// The shape's points (to 1/8 px, relative to ox, oy) and segment types, as two independent
    /// 64-bit hashes: different shapes don't share a key in practice.
    static string ShapeHash(GraphicsPath path, float ox, float oy)
    {
        PointF[] pts = path.PathPoints;
        byte[] types = path.PathTypes;
        unchecked
        {
            ulong a = 14695981039346656037UL, b = (ulong)pts.Length * 0x9E3779B97F4A7C15UL;
            for (int i = 0; i < pts.Length; i++)
            {
                long x = (long)Math.Round((pts[i].X - ox) * 8), y = (long)Math.Round((pts[i].Y - oy) * 8);
                ulong v = ((ulong)x << 32) ^ ((ulong)y & 0xFFFFFFFFUL);
                a = (a ^ v) * 1099511628211UL; a = (a ^ types[i]) * 1099511628211UL;
                b = (b + v + types[i] * 0x100000001B3UL) * 0xC2B2AE3D27D4EB4FUL; b ^= b >> 29;
            }
            return a.ToString("x16") + b.ToString("x16");
        }
    }

    static Geo Geometry(GraphicsPath path, Rectangle R, float k, float bezel)
    {
        int W = R.Width, H = R.Height, N = W * H;
        string hh = ShapeHash(path, R.X, R.Y);
        string key = hh + "|" + W + "x" + H + "|" + k.ToString("0.000") + "|" + bezel;
        Geo geo;
        if (geos.TryGetValue(key, out geo)) { geoOrder.Remove(key); geoOrder.AddFirst(key); return geo; }

        // 1. coverage mask of the shape (antialiased)
        int[] mask;
        using (var m = new Bitmap(W, H, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(m))
            using (var p = (GraphicsPath)path.Clone())
            using (var t = new Matrix())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                t.Translate(-R.X, -R.Y);
                p.Transform(t);
                g.FillPath(Brushes.White, p);
            }
            mask = Glass.Pixels(m, PixelFormat.Format32bppPArgb);
        }
        var cov = new byte[N];
        for (int i = 0; i < N; i++) cov[i] = (byte)((mask[i] >> 24) & 255);

        // 2. distance (px) from each inside pixel to the nearest outside pixel: exact Euclidean
        //    (Felzenszwalb-Huttenlocher; a chamfer's 8 directions made the rim's normals bead on curves)
        var d = Edt(cov, W, H);
        // sub-pixel: the edge row is partly covered; centre the distance on the antialiased edge
        float dmax = 0;
        for (int i = 0; i < N; i++)
        {
            if (d[i] > 0) d[i] = Math.Max(0.05f, d[i] - 0.5f + (cov[i] < 255 ? (cov[i] - 128) / 255f : 0));
            if (d[i] > dmax) dmax = d[i];
        }

        // 3. bezel width: thin shapes get a narrower bezel (at most 70% of their half-width, so even a
        //    small capsule keeps a flat strip down the middle)
        float B = Math.Max(1.5f, Math.Min(bezel * k, dmax * 0.7f));

        // 4. smoothed clamped distance for the normals (pixel steps are blocky)
        var s = new float[N];
        float cap = B + 3;
        for (int i = 0; i < N; i++) s[i] = Math.Min(d[i], cap);
        BoxBlur(s, W, H, Math.Max(1, (int)Math.Round(1.2f * k)));
        geo = new Geo { Cov = cov, D = d, S = s, B = B, Bytes = N * 9L };
        geos[key] = geo;
        geoOrder.AddFirst(key);
        geoBytes += geo.Bytes;
        while (geoBytes > MaxGeoBytes && geoOrder.Count > 1)
        {
            string last = geoOrder.Last.Value;
            geoOrder.RemoveLast();
            Geo ev;
            if (geos.TryGetValue(last, out ev)) { geos.Remove(last); geoBytes -= ev.Bytes; }
        }
        return geo;
    }

    static Bitmap Build(GraphicsPath path, Rectangle R, Bitmap backdrop, float k, LiquidOptions o, float ta, bool solidGlass)
    {
        int W = R.Width, H = R.Height, N = W * H;

        // 1-4. the shape: coverage, distance to the edge, bezel, smoothed distance (cached by shape:
        //      a menu or panel reopened over a new snapshot skips all of it)
        Geo geo = Geometry(path, R, k, o.Bezel);
        byte[] cov = geo.Cov;
        float[] d = geo.D, s = geo.S;
        float B = geo.B;
        float disp = o.Refract * k * Math.Min(1f, B / Math.Max(1f, o.Bezel * k));

        // 5. per pixel: sample the backdrop through the bent glass, tint, light
        bool glass = backdrop != null && !solidGlass;
        if (glass) BackdropPixels(backdrop);
        // on the GPU when there is one (src\Gpu\GpuGlass.cs: same shape and alpha, the new light);
        // solid glass has no backdrop to bend and stays here
        if (glass && GpuHost.Enabled)
        {
            Bitmap gpu = GpuGlass.Build(R, cov, d, s, B, disp, backdrop, px, pxW, pxH, k, o, ta, b_(path) * 0.38f, path.GetBounds().Top);
            if (gpu != null) return gpu;
        }
        BuiltCpu++;
        var outPx = new int[N];
        Color tc = o.Tint;
        float tintA = glass ? Math.Max(0, Math.Min(0.97f, ta * o.TintScale)) : 0.95f;
        float tr = tc.R, tg = tc.G, tb = tc.B;
        if (!glass) { tr = Math.Min(255, tr + 8); tg = Math.Min(255, tg + 8); tb = Math.Min(255, tb + 10); }
        // light from the top-left: direction towards the light, screen y down
        const float Lx = -0.6f, Ly = -0.8f;
        float cx = R.X + W / 2f, cy = R.Y + H / 2f, mag = Math.Max(0.5f, o.Magnify);
        float rimW = 0.9f * k, sheenH = b_(path) * 0.38f, top = path.GetBounds().Top;
        float rimK = o.Rim;

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                int i = y * W + x;
                int a = cov[i];
                if (a == 0) continue;
                float dist = d[i];
                float X = R.X + x + 0.5f, Y = R.Y + y + 0.5f;

                // inward normal from the smoothed distance
                float nx = 0, ny = 0, xr = 1;
                if (dist < B + 1)
                {
                    float gx = (x < W - 1 ? s[i + 1] : s[i]) - (x > 0 ? s[i - 1] : s[i]);
                    float gy = (y < H - 1 ? s[i + W] : s[i]) - (y > 0 ? s[i - W] : s[i]);
                    float len = (float)Math.Sqrt(gx * gx + gy * gy);
                    if (len > 1e-4f) { nx = gx / len; ny = gy / len; }
                    xr = Math.Min(1, dist / B);
                }

                float r, gg, bb;
                if (glass)
                {
                    float sx = X, sy = Y;
                    if (mag != 1) { sx = cx + (X - cx) / mag; sy = cy + (Y - cy) / mag; }
                    float off = xr < 1 ? disp * bend[(int)(xr * Steps)] : 0;
                    if (off > 0.05f)
                    {
                        // dispersion: red bends a little more, blue a little less
                        int cR = Sample(sx + nx * off * 1.07f, sy + ny * off * 1.07f);
                        int cG = Sample(sx + nx * off, sy + ny * off);
                        int cB = Sample(sx + nx * off * 0.93f, sy + ny * off * 0.93f);
                        r = (cR >> 16) & 255; gg = (cG >> 8) & 255; bb = cB & 255;
                        // light gathers in the curved band: a touch brighter
                        float lift = 0.05f * (1 - xr);
                        r += (255 - r) * lift; gg += (255 - gg) * lift; bb += (255 - bb) * lift;
                    }
                    else
                    {
                        int c = mag != 1 ? Sample(sx, sy) : Sample(X, Y);
                        r = (c >> 16) & 255; gg = (c >> 8) & 255; bb = c & 255;
                    }
                    r = r + (tr - r) * tintA; gg = gg + (tg - gg) * tintA; bb = bb + (tb - bb) * tintA;
                }
                else { r = tr; gg = tg; bb = tb; }

                // specular rim: bright where the edge faces the light, fainter on the opposite side
                float spec = 0;
                if (rimK > 0 && dist < B + 1)
                {
                    float ox = -nx, oy = -ny;                 // outward normal
                    float f = ox * Lx + oy * Ly;
                    float front = f > 0 ? f : 0, back = f < 0 ? -f : 0;
                    float line = (float)Math.Exp(-Math.Max(0, dist - 0.4f) / rimW);
                    float soft = (1 - xr) * (1 - xr) * (glass ? 1f : 0.25f);   // solid: a hairline, not an emboss
                    spec = rimK * (0.95f * front * front * line + 0.42f * back * back * line + 0.20f * front * soft + 0.09f * back * soft + 0.12f * line);
                }
                // faint top sheen
                if (o.Sheen > 0 && sheenH > 0)
                {
                    float t = (Y - top) / sheenH;
                    if (t < 1) spec += o.Sheen * 0.05f * (1 - t) * (1 - t);
                }
                if (spec > 0)
                {
                    if (spec > 1) spec = 1;
                    r += (255 - r) * spec; gg += (255 - gg) * spec; bb += (255 - bb) * spec;
                }

                // premultiplied output
                int ia = a;
                int R8 = (int)(r * ia / 255f + 0.5f), G8 = (int)(gg * ia / 255f + 0.5f), B8 = (int)(bb * ia / 255f + 0.5f);
                outPx[i] = (ia << 24) | (Clamp8(R8) << 16) | (Clamp8(G8) << 8) | Clamp8(B8);
            }
        }
        var img = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        Glass.Store(img, outPx, PixelFormat.Format32bppPArgb);
        return img;
    }

    static float b_(GraphicsPath p) { return p.GetBounds().Height; }

    /// Pieces whose pixels were computed here on the CPU since start (tests, perf notes).
    public static int BuiltCpu;

    static int Clamp8(int v) { return v < 0 ? 0 : v > 255 ? 255 : v; }

    /// Bilinear sample of the backdrop at window coordinates (pixel centres at +0.5).
    static int Sample(float fx, float fy)
    {
        float u = fx - 0.5f, v = fy - 0.5f;
        if (u < 0) u = 0; else if (u > pxW - 1) u = pxW - 1;
        if (v < 0) v = 0; else if (v > pxH - 1) v = pxH - 1;
        int x0 = (int)u, y0 = (int)v;
        int x1 = Math.Min(pxW - 1, x0 + 1), y1 = Math.Min(pxH - 1, y0 + 1);
        uint f = (uint)((u - x0) * 256), e = (uint)((v - y0) * 256);
        uint a = Lerp((uint)px[y0 * pxW + x0], (uint)px[y0 * pxW + x1], f);
        uint c = Lerp((uint)px[y1 * pxW + x0], (uint)px[y1 * pxW + x1], f);
        return (int)Lerp(a, c, e);
    }

    static uint Lerp(uint a, uint b, uint f)
    {
        uint g = 256 - f;
        uint rb = (((a & 0x00FF00FFu) * g + (b & 0x00FF00FFu) * f) >> 8) & 0x00FF00FFu;
        uint ag = (((a >> 8) & 0x00FF00FFu) * g + ((b >> 8) & 0x00FF00FFu) * f) & 0xFF00FF00u;
        return rb | ag;
    }

    /// Exact Euclidean distance (px) from each inside pixel (coverage >= 50 %) to the nearest outside
    /// pixel centre; 0 outside. Separable squared distance transform, columns then rows.
    static float[] Edt(byte[] cov, int W, int H)
    {
        int n = Math.Max(W, H);
        var f = new double[n];
        var dd = new double[n];
        var v = new int[n];
        var z = new double[n + 1];
        var sq = new double[W * H];
        for (int x = 0; x < W; x++)
        {
            for (int y = 0; y < H; y++) f[y] = cov[y * W + x] >= 128 ? Far : 0;
            Edt1(f, H, dd, v, z);
            for (int y = 0; y < H; y++) sq[y * W + x] = dd[y];
        }
        var outD = new float[W * H];
        for (int y = 0; y < H; y++)
        {
            int row = y * W;
            for (int x = 0; x < W; x++) f[x] = sq[row + x];
            Edt1(f, W, dd, v, z);
            for (int x = 0; x < W; x++) outD[row + x] = (float)Math.Sqrt(dd[x]);
        }
        return outD;
    }

    // large but finite, so the parabola intersections stay finite (no inf - inf)
    const double Far = 1e10;

    /// 1-D squared distance transform of f (lower envelope of parabolas).
    static void Edt1(double[] f, int n, double[] d, int[] v, double[] z)
    {
        int k = 0;
        v[0] = 0; z[0] = double.NegativeInfinity; z[1] = double.PositiveInfinity;
        for (int q = 1; q < n; q++)
        {
            double s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
            while (s <= z[k])
            {
                k--;
                s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
            }
            k++;
            v[k] = q; z[k] = s; z[k + 1] = double.PositiveInfinity;
        }
        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[k + 1] < q) k++;
            double dq = q - v[k];
            d[q] = Math.Min(Far, dq * dq + f[v[k]]);
        }
    }

    /// Two-pass box blur of a float field (radius r).
    static void BoxBlur(float[] f, int w, int h, int r)
    {
        var tmp = new float[f.Length];
        float inv = 1f / (2 * r + 1);
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            float sum = 0;
            for (int i = -r; i <= r; i++) sum += f[row + Math.Min(w - 1, Math.Max(0, i))];
            for (int x = 0; x < w; x++)
            {
                tmp[row + x] = sum * inv;
                sum += f[row + Math.Min(w - 1, x + r + 1)] - f[row + Math.Max(0, x - r)];
            }
        }
        for (int x = 0; x < w; x++)
        {
            float sum = 0;
            for (int i = -r; i <= r; i++) sum += tmp[Math.Min(h - 1, Math.Max(0, i)) * w + x];
            for (int y = 0; y < h; y++)
            {
                f[y * w + x] = sum * inv;
                sum += tmp[Math.Min(h - 1, y + r + 1) * w + x] - tmp[Math.Max(0, y - r) * w + x];
            }
        }
    }
}
