// Grip - the petal keyboard in Apple's Liquid Glass (iOS 26 / macOS Tahoe 26, dark appearance).
// A Liquid Glass disc with 8 petals, two floating glass side panels saying what the shoulder buttons
// do, and a glass capsule text field. The pick is a clear glass lens (iOS 26's selection lens): almost
// no tint, a strong specular rim, a lift shadow, what is under it a little magnified, white labels.
// Sizes are logical px at size 1.0 (k = 1); the canvas is 784 x 576.
// Cost: the glass (Glass.Liquid) is built once per open / size / glass setting into a cached chrome
// layer, the resting petals and their letters into a cached face layer, and each lens into a sprite
// the first time it shows. A frame only blits those and draws the few things that move.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

/// Per-frame look of the petal keyboard beyond KbView: animation values and the glass.
sealed class PetalFx
{
    public Bitmap Glass;                      // blurred backdrop under the window (window-sized); null = plain dark glass
    public Func<RectangleF, float> Lum;       // brightness 0..1 behind a window-space rect; null = 0.5
    public float Rise;                        // open / close animation: logical px below its spot (rises like the iOS keyboard)
    public float Hub = -1f;                   // 1 = hub lens target (stick centred); -1 = settled from the view
    public float Hints;                       // 0..1: Y/B/A/X map in the hub
    public float Listen = -1f;                // 0..1 listening look; -1 = settled from the view
    public float Caret = 1f;                  // caret opacity (blink)
    public double Time;                       // seconds: drives the listening glow and waveform
}

static partial class PetalArt
{
    public const int W = 784, H = 576;
    public const float CX = 392, CY = 252, R = 214;
    public const float Ri = 74, Ro = 196, Off = 4, Rr = 12;
    const float HubR = 60, HubOnR = 66, LetterD = 29, Gap = 20;
    const float PanelW = 140, Pad = 16, RowH = 40, RowGap = 8, FieldH = 60;
    /// Concentric corners: a lit row's capsule sits RowInset in from the panel edge, so the panel's
    /// radius is the capsule's (RowH / 2) plus that inset.
    public const float RowInset = 8, PanelRadius = RowH / 2 + RowInset;
    const float PickGrow = 0.1f, PickNudge = 4, PickLetters = 1.05f;    // the picked petal: 1.1x, 4 px out; its letters 1.05x more
    /// What a lens magnifies (the letters / keys under it), like the iOS 26 selection lens.
    public const float Magnify = 1.15f;
    const float FaceDim = 0.35f;                                         // listening: the letters recede to 35 %

    static readonly Color Label2 = Color.FromArgb(153, 235, 235, 245);     // secondaryLabel (dark)
    static readonly Color Label3 = Color.FromArgb(92, 235, 235, 245);      // placeholder
    static readonly Color RestFill = Color.FromArgb(82, 120, 120, 128);    // tertiary fill: resting petals and keys
    static readonly Color CaretBlue = Theme.Mac.Blue;
    const string SmallMarks = ".,'-:;";                                   // tiny marks: drawn 1.3x so they read

    // ------------------------------------------------------------------ geometry (self-tested)
    public static RectangleF FieldRect(float k) { return new RectangleF((CX - R - Gap) * k, (CY + R + Gap) * k, 2 * (R + Gap) * k, FieldH * k); }

    static RectangleF PanelRect(bool right, int rows, float k)
    {
        float ph = 2 * Pad + rows * RowH + (rows - 1) * RowGap;
        float x = right ? CX + R + Gap : CX - R - Gap - PanelW;
        return new RectangleF(x * k, (CY - ph / 2) * k, PanelW * k, ph * k);
    }

    /// The glass disc's bounds.
    static RectangleF MainRect(float k) { return new RectangleF((CX - R) * k, (CY - R) * k, 2 * R * k, 2 * R * k); }

    static GraphicsPath MainShape(float k)
    {
        var p = new GraphicsPath();
        p.AddEllipse(MainRect(k));
        return p;
    }

    /// The disc bends a wider band of its edge than the small pieces.
    static readonly LiquidOptions DiscGlass = new LiquidOptions { Bezel = 20, Refract = 14 };

    static string Placeholder(KbView v, bool listening)
    {
        if (listening) return "Listening";
        return v.Talk.Length > 0 ? "Type, or hold " + v.Talk + " to talk" : "Type with the petals";
    }

    /// Petal p (0 = up, clockwise), at rest, in pixels at scale k with the disc centre at (cx, cy).
    public static GraphicsPath PetalPath(float cx, float cy, int p, float k)
    {
        return PetalPath(cx, cy, Ri * k, Ro * k, -90 + p * 45, Off * k, Rr * k);
    }

    /// A ring sector whose straight sides are moved off the 45-degree boundary rays by `off` (so
    /// neighbours keep a constant 2*off gap, not a wedge-shaped one) with every corner rounded by rr.
    public static GraphicsPath PetalPath(float cx, float cy, float ri, float ro, double a, float off, float rr)
    {
        PointF oM, oP, iM, iP;
        double nM, nP;
        Corner(cx, cy, a, -1, ro - rr, off + rr, out oM, out nM);     // corner centres: the shape shrunk by rr
        Corner(cx, cy, a, +1, ro - rr, off + rr, out oP, out nP);
        Corner(cx, cy, a, -1, ri + rr, off + rr, out iM, out nM);
        Corner(cx, cy, a, +1, ri + rr, off + rr, out iP, out nP);
        double tOM = Ang(cx, cy, oM), tOP = Ang(cx, cy, oP), tIM = Ang(cx, cy, iM), tIP = Ang(cx, cy, iP);
        var path = new GraphicsPath();
        path.AddArc(cx - ro, cy - ro, 2 * ro, 2 * ro, (float)tOM, (float)Cw(tOP - tOM));          // outer edge
        Arc(path, oP, rr, tOP, Cw(nP - tOP));                                                      // outer corners, side, inner corners
        Arc(path, iP, rr, nP, Cw(tIP + 180 - nP));
        path.AddArc(cx - ri, cy - ri, 2 * ri, 2 * ri, (float)tIP, (float)-Cw(tIP - tIM));         // inner edge, backwards
        Arc(path, iM, rr, tIM + 180, Cw(nM - tIM - 180));
        Arc(path, oM, rr, nM, Cw(tOM - nM));
        path.CloseFigure();
        return path;
    }

    /// Centre of a rounded corner on side sd (-1 / +1) at distance r from the disc centre, the side
    /// offset by off; nAng = that side's outward normal (degrees, screen coordinates).
    static void Corner(float cx, float cy, double a, int sd, float r, float off, out PointF at, out double nAng)
    {
        double ua = (a + sd * 22.5) * Math.PI / 180, ma = a * Math.PI / 180;
        double ux = Math.Cos(ua), uy = Math.Sin(ua), mx = Math.Cos(ma), my = Math.Sin(ma);
        double dot = mx * ux + my * uy, nx = mx - dot * ux, ny = my - dot * uy, nl = Math.Sqrt(nx * nx + ny * ny);
        nx /= nl;
        ny /= nl;                                                       // points into the petal
        double t = Math.Sqrt(Math.Max(0, (double)r * r - (double)off * off));
        at = new PointF((float)(cx + t * ux + off * nx), (float)(cy + t * uy + off * ny));
        nAng = Math.Atan2(-ny, -nx) * 180 / Math.PI;
    }

    static double Ang(float cx, float cy, PointF p) { return Math.Atan2(p.Y - cy, p.X - cx) * 180 / Math.PI; }
    static double Cw(double d) { d %= 360; return d < 0 ? d + 360 : d; }
    static void Arc(GraphicsPath p, PointF c, float r, double start, double sweep) { p.AddArc(c.X - r, c.Y - r, 2 * r, 2 * r, (float)start, (float)sweep); }

    static PointF PetalMid(float cx, float cy, int p, float k)
    {
        double a = (-90 + p * 45) * Math.PI / 180;
        float mr = (Ri + Ro) / 2 * k;
        return new PointF(cx + (float)Math.Cos(a) * mr, cy + (float)Math.Sin(a) * mr);
    }

    /// The picked petal: same shape scaled up to 1.1 about its own centre and nudged 4 px outward (t = 0..1).
    static Matrix FocusMatrix(float cx, float cy, int p, float t, float k)
    {
        double a = (-90 + p * 45) * Math.PI / 180;
        var mid = PetalMid(cx, cy, p, k);
        float s = 1 + PickGrow * t, n = PickNudge * k * t;
        var m = new Matrix();
        m.Translate(mid.X + n * (float)Math.Cos(a), mid.Y + n * (float)Math.Sin(a));
        m.Scale(s, s);
        m.Translate(-mid.X, -mid.Y);
        return m;
    }

    // ------------------------------------------------------------------ sprites
    /// A pre-rendered piece (lens, face, symbol): drawn by moving it, never rebuilt per frame.
    sealed class Sprite : IDisposable
    {
        public Bitmap Img;
        public int X, Y;                       // top-left in window pixels (symbols: relative to their centre)
        int[] px;                              // premultiplied pixels with a transparent 1-px border (fast blits)

        public int[] Padded()
        {
            if (px != null) return px;
            int w = Img.Width, h = Img.Height, pw = w + 2;
            var src = Glass.Pixels(Img, PixelFormat.Format32bppPArgb);
            px = new int[pw * (h + 2)];
            for (int y = 0; y < h; y++) Array.Copy(src, y * w, px, (y + 1) * pw + 1, w);
            return px;
        }

        public void Dispose() { if (Img != null) { Img.Dispose(); Img = null; } px = null; }
    }

    static void Dispose(ref Sprite s) { if (s != null) { s.Dispose(); s = null; } }

    /// Draws s moved by (dx, dy) whole pixels, optionally through m (a uniform scale + move while it
    /// springs) and faded. Unscaled and opaque = GDI+'s fast path; anything else is resampled here
    /// (GDI+'s scaled or faded DrawImage costs several ms) and drawn with one unscaled blit.
    static void Blit(Graphics g, Sprite s, float dx, float dy, Matrix m, float alpha)
    {
        if (s == null || s.Img == null || alpha <= 0.004f) return;
        int x = s.X + (int)Math.Round(dx), y = s.Y + (int)Math.Round(dy);
        if (m == null && alpha >= 0.996f) { g.DrawImageUnscaled(s.Img, x, y); return; }
        float sc = 1, tx = (int)Math.Round(dx), ty = (int)Math.Round(dy);
        if (m != null)
        {
            var e = m.Elements;                                         // [sc 0 0 sc tx ty]
            sc = e[0];
            tx = e[0] * tx + e[4];
            ty = e[3] * ty + e[5];
        }
        BlitFast(g, s, sc, tx, ty, Math.Min(1, alpha));
    }

    static Bitmap scratch;
    static int[] scratchPx, colI, colF;

    /// s scaled by sc about the window origin, then moved by (tx, ty), at opacity alpha: bilinear on
    /// premultiplied pixels, two channels per multiply.
    static void BlitFast(Graphics g, Sprite s, float sc, float tx, float ty, float alpha)
    {
        int[] src = s.Padded();
        int sw = s.Img.Width, sh = s.Img.Height, pw = sw + 2;
        float x0 = s.X * sc + tx, y0 = s.Y * sc + ty;                   // where its top-left lands
        int ox = (int)Math.Floor(x0), oy = (int)Math.Floor(y0);
        int W = (int)Math.Ceiling(x0 + sw * sc) - ox + 1, H = (int)Math.Ceiling(y0 + sh * sc) - oy + 1;
        if (W <= 0 || H <= 0) return;
        if (scratch == null || scratch.Width < W || scratch.Height < H)
        {
            int nw = Math.Max(W, scratch == null ? 0 : scratch.Width) + 16, nh = Math.Max(H, scratch == null ? 0 : scratch.Height) + 16;
            if (scratch != null) scratch.Dispose();
            scratch = new Bitmap(nw, nh, PixelFormat.Format32bppPArgb);
            scratchPx = new int[nw * nh];
            colI = new int[nw];
            colF = new int[nw];
        }
        uint fa = (uint)Math.Round(alpha * 256);
        bool shift = Math.Abs(sc - 1) < 1e-4f && Math.Abs(x0 - ox) < 1e-3f && Math.Abs(y0 - oy) < 1e-3f;
        var o = scratchPx;
        if (shift)
        {
            // whole-pixel move: only the fade (the 1-px border makes W, H one larger)
            for (int y = 0; y < H; y++)
            {
                int so = (Math.Min(y, sh) + 1) * pw + 1, oo = y * W;
                for (int x = 0; x < W; x++)
                {
                    uint c = x < sw && y < sh ? (uint)src[so + x] : 0;
                    o[oo + x] = (int)(((((c & 0x00FF00FFu) * fa) >> 8) & 0x00FF00FFu) | ((((c >> 8) & 0x00FF00FFu) * fa) & 0xFF00FF00u));
                }
            }
        }
        else
        {
            float inv = 1 / sc;
            for (int x = 0; x < W; x++)
            {
                float u = (ox + x + 0.5f - x0) * inv - 0.5f;
                int i = (int)Math.Floor(u);
                colF[x] = (int)((u - i) * 256);
                colI[x] = Math.Max(-1, Math.Min(sw - 1, i)) + 1;          // padded column of the left sample
                if (i < -1 || i > sw - 1) { colI[x] = i < -1 ? 0 : sw; colF[x] = i < -1 ? 0 : 256; }
            }
            for (int y = 0; y < H; y++)
            {
                float v = (oy + y + 0.5f - y0) * inv - 0.5f;
                int j = (int)Math.Floor(v);
                uint fy = (uint)((v - j) * 256);
                if (j < -1) { j = -1; fy = 0; }
                else if (j > sh - 1) { j = sh - 1; fy = 256; }
                int r0 = (j + 1) * pw, r1 = r0 + pw, oo = y * W;
                for (int x = 0; x < W; x++)
                {
                    int ci = colI[x];
                    uint fx = (uint)colF[x];
                    uint a = Lerp((uint)src[r0 + ci], (uint)src[r0 + ci + 1], fx);
                    uint b = Lerp((uint)src[r1 + ci], (uint)src[r1 + ci + 1], fx);
                    uint c = Lerp(a, b, fy);
                    if (fa < 256) c = ((((c & 0x00FF00FFu) * fa) >> 8) & 0x00FF00FFu) | ((((c >> 8) & 0x00FF00FFu) * fa) & 0xFF00FF00u);
                    o[oo + x] = (int)c;
                }
            }
        }
        var d = scratch.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { for (int y = 0; y < H; y++) System.Runtime.InteropServices.Marshal.Copy(o, y * W, d.Scan0 + y * d.Stride, W); }
        finally { scratch.UnlockBits(d); }
        g.DrawImage(scratch, ox, oy, new Rectangle(0, 0, W, H), GraphicsUnit.Pixel);
    }

    /// a..b by f/256 (premultiplied ARGB, two channels at a time).
    static uint Lerp(uint a, uint b, uint f)
    {
        if (f == 0) return a;
        if (f >= 256) return b;
        uint g = 256 - f;
        uint rb = (((a & 0x00FF00FFu) * g + (b & 0x00FF00FFu) * f) >> 8) & 0x00FF00FFu;
        uint ag = (((a >> 8) & 0x00FF00FFu) * g + ((b >> 8) & 0x00FF00FFu) * f) & 0xFF00FF00u;
        return rb | ag;
    }

    /// The same sprite at opacity a (premultiplied, so every channel scales).
    static Sprite Faded(Sprite s, float a)
    {
        var px = Glass.Pixels(s.Img, PixelFormat.Format32bppPArgb);
        int f = (int)Math.Round(a * 256);
        for (int i = 0; i < px.Length; i++)
        {
            int c = px[i];
            if (c == 0) continue;
            px[i] = ((((c >> 24) & 255) * f >> 8) << 24) | ((((c >> 16) & 255) * f >> 8) << 16) | ((((c >> 8) & 255) * f >> 8) << 8) | ((c & 255) * f >> 8);
        }
        var img = new Bitmap(s.Img.Width, s.Img.Height, PixelFormat.Format32bppPArgb);
        Glass.Store(img, px, PixelFormat.Format32bppPArgb);
        return new Sprite { Img = img, X = s.X, Y = s.Y };
    }

    static int A(float v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5f); }

    static StringFormat Centred()
    {
        return new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
    }

    // ------------------------------------------------------------------ caches (UI thread)
    static Bitmap chrome, chromeBase, shadows;
    static string chromeKey, baseKey, shadowKey;
    static object chromeGlass;
    static readonly Dictionary<string, Sprite> lenses = new Dictionary<string, Sprite>();   // made from the chrome: cleared with it
    static readonly GraphicsPath[] restPaths = new GraphicsPath[8];
    static float restK = -1;
    static int lensBuilds;

    /// How many lens sprites were made so far (self-test: a popping lens makes none).
    internal static int LensBuilds { get { return lensBuilds; } }

    static GraphicsPath Rest(int p, float k)
    {
        if (restK != k)
        {
            for (int i = 0; i < 8; i++) { if (restPaths[i] != null) restPaths[i].Dispose(); restPaths[i] = PetalPath(CX * k, CY * k, i, k); }
            restK = k;
        }
        return restPaths[p];
    }

    static void ClearLenses()
    {
        foreach (var s in lenses.Values) s.Dispose();
        lenses.Clear();
    }

    static void DisposeBmp(ref Bitmap b) { if (b != null) { b.Dispose(); b = null; } }

    /// The keyboard hid: the engine's pieces built over the chrome (the lenses') go now. The sprites
    /// made from them stay until DropAll (a quick reopen over the same glass reuses them).
    public static void ReleaseGlass()
    {
        if (chromeBase != null) LiquidEngine.Release(chromeBase);
    }

    /// The keyboard has been hidden a while (KeyboardOverlay.DropAfterMs): every static layer and
    /// sprite goes, with the engine's pieces over them. They rebuild on the next open. UI thread.
    public static void DropAll()
    {
        ReleaseGlass();
        DisposeBmp(ref chrome);
        DisposeBmp(ref chromeBase);
        DisposeBmp(ref shadows);
        DisposeBmp(ref scratch);
        DisposeBmp(ref longText);
        scratchPx = colI = colF = null;
        chromeKey = baseKey = shadowKey = faceKey = glowKey = longKey = null;
        chromeGlass = null;
        ClearLenses();
        Dispose(ref face);
        Dispose(ref faceDim);
        Dispose(ref glow);
        Dispose(ref glint);
        rimPts = null;
        rimLen = null;
        foreach (var s in symbols.Values) s.Dispose();
        symbols.Clear();
        symbolK = -1;
        for (int i = 0; i < 8; i++) if (restPaths[i] != null) { restPaths[i].Dispose(); restPaths[i] = null; }
        restK = -1;
        ink.Clear();
    }

    /// Pixel bytes the static layers and sprites hold now (self-test: DropAll leaves none).
    internal static long HeldBytes
    {
        get
        {
            long n = Bytes(chrome) + Bytes(chromeBase) + Bytes(shadows) + Bytes(scratch) + Bytes(longText);
            n += Bytes(face) + Bytes(faceDim) + Bytes(glow) + Bytes(glint);
            foreach (var s in lenses.Values) n += Bytes(s);
            foreach (var s in symbols.Values) n += Bytes(s);
            return n;
        }
    }

    static long Bytes(Bitmap b) { return b == null ? 0 : 4L * b.Width * b.Height; }
    static long Bytes(Sprite s) { return s == null ? 0 : Bytes(s.Img); }

    // ------------------------------------------------------------------ material
    /// Glass for a piece: the Liquid Glass engine, or (move mode: the size changes every frame) flat
    /// glass drawn directly, like the engine's solid look.
    static void GlassPiece(Graphics g, GraphicsPath path, Bitmap backdrop, float lum, float k, LiquidOptions o, bool flat)
    {
        if (!flat) { Glass.Liquid(g, path, backdrop, lum, k, o); return; }
        using (var b = new SolidBrush(Color.FromArgb(36, 36, 40))) g.FillPath(b, path);
        Rim(g, path, k, 1f);
    }

    /// Specular rim drawn as a line: bright from the top-left, a fainter back-rim at the bottom-right.
    static void Rim(Graphics g, GraphicsPath path, float k, float s)
    {
        var r = path.GetBounds();
        using (var lg = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Color.White, Color.White, 45f))
        {
            lg.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(A(150 * s), 255, 255, 255), Color.FromArgb(A(22 * s), 255, 255, 255), Color.FromArgb(A(66 * s), 255, 255, 255) },
                Positions = new[] { 0f, 0.5f, 1f }
            };
            using (var pen = new Pen(lg, 1.1f * k)) g.DrawPath(pen, path);
        }
    }

    /// The clear lens (selection): almost no tint, a faint white lift, a strong rim and sheen, magnifying
    /// what is under it. lift: x the level's tint, in white. Reduce Transparency: a solid lighter grey.
    static LiquidOptions LensOptions(float lift)
    {
        var o = new LiquidOptions { Bezel = 9, Refract = 8, Magnify = Magnify, Rim = 2.2f, Sheen = 2f };
        if (Glass.Solid) o.Tint = Color.FromArgb(66, 66, 72);
        else { o.Tint = Color.White; o.TintScale = lift; }
        return o;
    }

    const float FullLift = 0.32f;

    /// The lens's white lift over the glass in r of under (the chrome): the full lift over dark glass;
    /// over light glass (a white window behind) only what keeps white letters on it at 4.5:1 (adaptive,
    /// like the glass's own tint).
    static float LensLift(Bitmap under, RectangleF r)
    {
        if (under == null || Glass.Solid) return FullLift;
        float v = MeanGrey(under, r), ta = Glass.TintAlpha(0f);
        if (v >= 254 || ta <= 0.001f) return 0;
        float room = (TextGrey + 3 - v) / (255 - v);                // white alpha that lifts v to just under 4.5:1
        return Math.Max(0, Math.Min(FullLift, room / ta));
    }

    /// Mean grey (0..255, luminance-weighted) of the opaque pixels of b inside r.
    static float MeanGrey(Bitmap b, RectangleF r)
    {
        var rc = Rectangle.Intersect(new Rectangle(0, 0, b.Width, b.Height), Rectangle.Round(r));
        if (rc.Width <= 0 || rc.Height <= 0) return 0;
        var d = b.LockBits(rc, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var row = new int[rc.Width];
        double sum = 0;
        int n = 0;
        try
        {
            for (int y = 0; y < rc.Height; y += 2)
            {
                System.Runtime.InteropServices.Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, rc.Width);
                for (int x = 0; x < rc.Width; x += 2)
                {
                    int c = row[x], a = (c >> 24) & 255;
                    if (a < 250) continue;
                    sum += 0.2126 * ((c >> 16) & 255) + 0.7152 * ((c >> 8) & 255) + 0.0722 * (c & 255);
                    n++;
                }
            }
        }
        finally { b.UnlockBits(d); }
        return n == 0 ? 0 : (float)(sum / n);
    }

    /// A lens that stays where it is made (a petal pick, the hub): the engine bends
    /// and magnifies the chrome under it; a lift shadow under it. One Liquid call, then a sprite.
    static Sprite LensSprite(GraphicsPath path, Bitmap backdrop, float k, float sigma, float dy, float opacity)
    {
        lensBuilds++;
        var b = path.GetBounds();
        float pad = sigma * 3 + dy + 3;
        int x0 = (int)Math.Floor(b.Left - pad), y0 = (int)Math.Floor(b.Top - pad);
        int x1 = (int)Math.Ceiling(b.Right + pad), y1 = (int)Math.Ceiling(b.Bottom + pad);
        var img = new Bitmap(x1 - x0, y1 - y0, PixelFormat.Format32bppPArgb);
        float lift = LensLift(backdrop, b);
        using (var g = Graphics.FromImage(img))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(-x0, -y0);
            using (var s = Glass.Shadow(path, sigma)) s.Draw(g, 0, dy, opacity);
            Glass.Liquid(g, path, backdrop, 0f, k, LensOptions(lift));
        }
        return new Sprite { Img = img, X = x0, Y = y0 };
    }

    /// Move mode: a lens drawn directly (flat), the size changes every frame.
    static void FlatLens(Graphics g, GraphicsPath path, float k, float alpha)
    {
        using (var b = new SolidBrush(Color.FromArgb(A(255 * alpha), 74, 74, 80))) g.FillPath(b, path);
        Rim(g, path, k, 1.6f * alpha);
    }

    // ------------------------------------------------------------------ controller symbols
    static readonly Dictionary<string, Sprite> symbols = new Dictionary<string, Sprite>();
    static float symbolK = -1;

    /// A controller-button symbol in SF Symbols' ".fill" style: a white shape with its label cut out,
    /// so the glass shows through. Centred on (0, 0); white at full opacity (draw it with an alpha).
    /// kind: trigger (LT/RT), bumper (LB/RB), circle (a face button), chip (any other label), view,
    /// menu, stick.
    static Sprite Symbol(string kind, string label, float k)
    {
        if (symbolK != k)
        {
            foreach (var old in symbols.Values) old.Dispose();
            symbols.Clear();
            symbolK = k;
        }
        string key = kind + "|" + label;
        Sprite s;
        if (symbols.TryGetValue(key, out s)) return s;
        float w = 26, h = 26;
        Font font = null;
        if (kind == "trigger" || kind == "bumper") { w = 34; h = 24; font = Fonts.Art(11 * k, 700, false); }
        else if (kind == "circle") font = Fonts.Art(14 * k, 700, false);
        else if (kind == "chip") { font = Fonts.Art(12 * k, 700, false); w = Math.Max(26, InkSize(label, font).Width / k + 14); }
        int iw = ((int)Math.Ceiling(w * k) + 5) / 2 * 2, ih = ((int)Math.Ceiling(h * k) + 5) / 2 * 2;   // even: the centre is a whole pixel
        float cx = iw / 2, cy = ih / 2;
        int[] fill, hole;
        using (var bmp = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = SymbolShape(kind, cx, cy, w * k, h * k, k)) g.FillPath(Brushes.White, p);
            }
            fill = Glass.Pixels(bmp, PixelFormat.Format32bppPArgb);
        }
        using (var bmp = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (font != null) HoleText(g, label, font, cx, cy + (kind == "trigger" ? 1f : kind == "bumper" ? -0.5f : 0) * k);
                else SymbolHoles(g, kind, cx, cy, k);
            }
            hole = Glass.Pixels(bmp, PixelFormat.Format32bppPArgb);
        }
        for (int i = 0; i < fill.Length; i++)
        {
            int a = ((fill[i] >> 24) & 255) * (255 - ((hole[i] >> 24) & 255)) / 255;
            fill[i] = (a << 24) | (a << 16) | (a << 8) | a;
        }
        var img = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb);
        Glass.Store(img, fill, PixelFormat.Format32bppPArgb);
        s = new Sprite { Img = img, X = -iw / 2, Y = -ih / 2 };
        symbols[key] = s;
        return s;
    }

    static GraphicsPath SymbolShape(string kind, float cx, float cy, float w, float h, float k)
    {
        float x = cx - w / 2, y = cy - h / 2;
        var p = new GraphicsPath();
        if (kind == "trigger" || kind == "bumper")
        {
            // a trigger is round on top, a bumper round underneath (like the controller)
            bool bump = kind == "bumper";
            float t = (bump ? 4 : 12) * k, b = (bump ? 12 : 4) * k;
            p.AddArc(x, y, 2 * t, 2 * t, 180, 90);
            p.AddArc(x + w - 2 * t, y, 2 * t, 2 * t, 270, 90);
            p.AddArc(x + w - 2 * b, y + h - 2 * b, 2 * b, 2 * b, 0, 90);
            p.AddArc(x, y + h - 2 * b, 2 * b, 2 * b, 90, 90);
            p.CloseFigure();
        }
        else if (kind == "chip") p.AddPath(Glass.Capsule(new RectangleF(x, y, w, h)), false);
        else p.AddEllipse(x, y, w, h);
        return p;
    }

    /// The cut-outs of the label-less symbols: View (two windows), Menu (three lines), a stick (a ring).
    static void SymbolHoles(Graphics g, string kind, float cx, float cy, float k)
    {
        using (var pen = new Pen(Color.White, 1.6f * k) { LineJoin = LineJoin.Round })
        {
            if (kind == "view")
            {
                var back = new RectangleF(cx - 6.5f * k, cy - 5.5f * k, 9 * k, 7 * k);
                var front = new RectangleF(cx - 2.5f * k, cy - 1.5f * k, 9 * k, 7 * k);
                using (var fp = Glass.Squircle(front, 1.6f * k))
                using (var bp = Glass.Squircle(back, 1.6f * k))
                {
                    var st = g.Save();
                    g.SetClip(fp, CombineMode.Exclude);
                    g.DrawPath(pen, bp);
                    g.Restore(st);
                    g.DrawPath(pen, fp);
                }
            }
            else if (kind == "menu")
            {
                for (int d = -4; d <= 4; d += 4)
                    using (var p = Glass.Capsule(new RectangleF(cx - 5.5f * k, cy + (d - 0.9f) * k, 11 * k, 1.8f * k))) g.FillPath(Brushes.White, p);
            }
            else if (kind == "stick")
                g.DrawEllipse(pen, cx - 6 * k, cy - 6 * k, 12 * k, 12 * k);
        }
    }

    static void HoleText(Graphics g, string text, Font f, float cx, float cy)
    {
        using (var p = TextPath(text, f))
        {
            var b = p.GetBounds();
            using (var m = new Matrix())
            {
                m.Translate(cx - (b.X + b.Width / 2), cy - (b.Y + b.Height / 2));     // centre the ink, not the line box
                p.Transform(m);
            }
            g.FillPath(Brushes.White, p);
        }
    }

    static GraphicsPath TextPath(string text, Font f)
    {
        var p = new GraphicsPath();
        using (var sf = new StringFormat(StringFormat.GenericTypographic))
            p.AddString(text, f.FontFamily, (int)f.Style, f.Size, PointF.Empty, sf);
        return p;
    }

    static SizeF InkSize(string text, Font f) { using (var p = TextPath(text, f)) { var b = p.GetBounds(); return b.Size; } }

    /// Self-test: a symbol's opacity (0..255) at (dx, dy) logical px from its centre.
    internal static int SymbolAlpha(string kind, string label, float k, float dx, float dy)
    {
        var s = Symbol(kind, label, k);
        int x = -s.X + (int)Math.Round(dx * k), y = -s.Y + (int)Math.Round(dy * k);
        if (x < 0 || y < 0 || x >= s.Img.Width || y >= s.Img.Height) return 0;
        return s.Img.GetPixel(x, y).A;
    }

    static void DrawSymbol(Graphics g, string kind, string label, float cx, float cy, float k, float alpha)
    {
        Blit(g, Symbol(kind, label, k), cx, cy, null, alpha);
    }

    /// Width of a symbol in px (for laying out rows of them).
    static float SymbolW(string kind, string label, float k) { return Symbol(kind, label, k).Img.Width - 5 * k; }

    // ------------------------------------------------------------------ panels
    sealed class Row
    {
        public string Kind, Label, Word;
        public Row(string kind, string label, string word) { Kind = kind; Label = label; Word = word; }
    }

    static Row ControlRow(string control, string word)
    {
        string c = (control ?? "").ToUpperInvariant();
        if (c == "LT" || c == "RT") return new Row("trigger", c, word);
        if (c == "LB" || c == "RB") return new Row("bumper", c, word);
        if (c == "VIEW") return new Row("view", "", word);
        if (c == "START") return new Row("menu", "", word);
        if (c == "A" || c == "B" || c == "X" || c == "Y") return new Row("circle", c, word);
        return new Row("chip", c, word);
    }

    static List<Row> LeftRows(KbView v)
    {
        return new List<Row>
        {
            ControlRow(v.Close.Length > 0 ? v.Close : "B", "close"),
            new Row("bumper", "LB", "delete"),
            new Row("view", "", v.Numbers ? "abc" : "123")
        };
    }

    static List<Row> RightRows(KbView v)
    {
        var rows = new List<Row>();
        if (v.Talk.Length > 0) rows.Add(ControlRow(v.Talk, "talk"));
        rows.Add(new Row("bumper", "RB", "space"));
        rows.Add(new Row("menu", "", "enter"));
        return rows;
    }

    static string RowsKey(List<Row> rows)
    {
        string s = "";
        foreach (var r in rows) s += r.Kind + ":" + r.Label + ":" + r.Word + ";";
        return s;
    }

    static void Panel(Graphics g, RectangleF r, List<Row> rows, float k, PetalFx fx, float lum, bool flat)
    {
        using (var path = Glass.Squircle(r, PanelRadius * k)) GlassPiece(g, path, fx.Glass, lum, k, Tinted(null, lum), flat);
        var word = Fonts.Art(20 * k, 500, false);
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            for (int i = 0; i < rows.Count; i++)
            {
                float cy = r.Y + (Pad + RowH / 2 + i * (RowH + RowGap)) * k, ix = r.X + (Pad + 17) * k;
                DrawSymbol(g, rows[i].Kind, rows[i].Label, ix, cy, k, 0.78f);
                g.DrawString(rows[i].Word, word, Brushes.White, new RectangleF(ix + 29 * k, cy - 20 * k, r.Right - ix - 29 * k, 40 * k), sf);
            }
    }

    // ------------------------------------------------------------------ the static layers
    /// Apple's floating glass shadow: a wide, soft ambient one and a tight contact one.
    static void DeepShadow(float[] acc, int w, int h, GraphicsPath path, float k, float size)
    {
        ShadowInto(acc, w, h, path, 22 * size * k, 14 * size * k, 0.24f);
        ShadowInto(acc, w, h, path, 3 * k, 2 * k, 0.10f);
    }

    static Bitmap Shadows(int w, int h, float k, KbView v, List<Row> left, List<Row> right)
    {
        string key = w + "x" + h + "@" + k.ToString("0.0000") + "|" + left.Count + "|" + right.Count + (v.Moving ? "|lift" : "");
        if (shadows != null && key == shadowKey) return shadows;
        if (shadows != null) shadows.Dispose();
        shadowKey = key;
        var acc = new float[w * h];
        using (var main = MainShape(k))
        {
            DeepShadow(acc, w, h, main, k, 1f);
            if (v.Moving) ShadowInto(acc, w, h, main, 24 * k, 22 * k, 0.30f);   // move mode: lifted
        }
        using (var p = Glass.Squircle(PanelRect(false, left.Count, k), PanelRadius * k)) DeepShadow(acc, w, h, p, k, 0.6f);
        using (var p = Glass.Squircle(PanelRect(true, right.Count, k), PanelRadius * k)) DeepShadow(acc, w, h, p, k, 0.6f);
        using (var p = Glass.Capsule(FieldRect(k))) DeepShadow(acc, w, h, p, k, 0.62f);
        var px = new int[w * h];
        for (int i = 0; i < px.Length; i++) px[i] = (int)(acc[i] * 255 + 0.5f) << 24;      // premultiplied black
        shadows = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        Glass.Store(shadows, px, PixelFormat.Format32bppPArgb);
        return shadows;
    }

    /// A drop shadow straight into an alpha field (0..1, composited "over"): the silhouette is drawn at
    /// 1/ds size, its alpha blurred, then scaled back up bilinearly. Wide shadows are cheap this way.
    static void ShadowInto(float[] acc, int w, int h, GraphicsPath path, float sigma, float dy, float opacity)
    {
        int ds = Math.Max(sigma >= 3 ? 2 : 1, (int)(sigma / 5));
        var b = path.GetBounds();
        float pad = sigma * 3 + 2;
        float x0 = (float)Math.Floor(b.X - pad), y0 = (float)Math.Floor(b.Y + dy - pad);
        int iw = (int)Math.Ceiling((b.Width + 2 * pad + 2) / ds), ih = (int)Math.Ceiling((b.Height + 2 * pad + 2) / ds);
        int[] a;
        using (var img = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(img))
            using (var p = (GraphicsPath)path.Clone())
            using (var m = new Matrix())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                m.Scale(1f / ds, 1f / ds);
                m.Translate(-x0, dy - y0);
                p.Transform(m);
                g.FillPath(Brushes.Black, p);
            }
            a = Glass.Pixels(img, PixelFormat.Format32bppPArgb);
        }
        for (int i = 0; i < a.Length; i++) a[i] = (a[i] >> 24) & 255;
        BlurAlpha(a, iw, ih, sigma / ds);
        float scale = opacity / 255f;
        int X0 = Math.Max(0, (int)x0), X1 = Math.Min(w, (int)(x0 + iw * ds)), Y0 = Math.Max(0, (int)y0), Y1 = Math.Min(h, (int)(y0 + ih * ds));
        for (int y = Y0; y < Y1; y++)
        {
            float v = (y + 0.5f - y0) / ds - 0.5f;
            int j = (int)Math.Floor(v);
            float fy = v - j;
            int j0 = Math.Max(0, Math.Min(ih - 1, j)), j1 = Math.Max(0, Math.Min(ih - 1, j + 1));
            int r0 = j0 * iw, r1 = j1 * iw, row = y * w;
            for (int x = X0; x < X1; x++)
            {
                float u = (x + 0.5f - x0) / ds - 0.5f;
                int i = (int)Math.Floor(u);
                float fx = u - i;
                int i0 = Math.Max(0, Math.Min(iw - 1, i)), i1 = Math.Max(0, Math.Min(iw - 1, i + 1));
                float top = a[r0 + i0] + (a[r0 + i1] - a[r0 + i0]) * fx, bot = a[r1 + i0] + (a[r1 + i1] - a[r1 + i0]) * fx;
                float s = (top + (bot - top) * fy) * scale;
                if (s <= 0) continue;
                float o = acc[row + x];
                acc[row + x] = o + s * (1 - o);
            }
        }
    }

    /// Three box passes (~Gaussian) over a single channel.
    static void BlurAlpha(int[] px, int w, int h, float sigma)
    {
        if (sigma < 0.5f || w < 2 || h < 2) return;
        int r = Math.Max(1, (int)Math.Round((Math.Sqrt(4.0 * sigma * sigma + 1) - 1) / 2));
        int win = 2 * r + 1, half = r;
        var tmp = new int[px.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int y = 0; y < h; y++)
            {
                int row = y * w, sum = 0;
                for (int i = -r; i <= r; i++) sum += px[row + Math.Min(w - 1, Math.Max(0, i))];
                for (int x = 0; x < w; x++)
                {
                    tmp[row + x] = (sum + half) / win;
                    sum += px[row + Math.Min(w - 1, x + r + 1)] - px[row + Math.Max(0, x - r)];
                }
            }
            for (int x = 0; x < w; x++)
            {
                int sum = 0;
                for (int i = -r; i <= r; i++) sum += tmp[Math.Min(h - 1, Math.Max(0, i)) * w + x];
                for (int y = 0; y < h; y++)
                {
                    px[y * w + x] = (sum + half) / win;
                    sum += tmp[Math.Min(h - 1, y + r + 1) * w + x] - tmp[Math.Max(0, y - r) * w + x];
                }
            }
        }
    }

    /// Shadows + the glass disc + side panels + field, in two layers: the base (shadows, disc glass,
    /// field) is rebuilt when the size, row counts, glass snapshot or glass setting change, and the
    /// lenses with it; a mode change that only relabels the panels (listen, 123) copies the base and
    /// redraws the two panels.
    static Bitmap Chrome(int w, int h, float k, KbView v, PetalFx fx)
    {
        var left = LeftRows(v);
        var right = RightRows(v);
        bool flat = v.Moving;
        string bkey = w + "x" + h + "@" + k.ToString("0.0000") + "|" + left.Count + "|" + right.Count + "|g" + Glass.Version + (flat ? "|flat" : "");
        string key = bkey + "|" + RowsKey(left) + "|" + RowsKey(right);
        if (chrome != null && key == chromeKey && ReferenceEquals(chromeGlass, fx.Glass)) return chrome;
        var tm = System.Diagnostics.Stopwatch.StartNew();
        var dr = MainRect(k);
        var lr = PanelRect(false, left.Count, k);
        var rr = PanelRect(true, right.Count, k);
        var fr = FieldRect(k);
        // each piece adapts to what is behind it (its brightest part: white text anywhere on it reads)
        float lumMain = BrightLum(fx, dr), lumField = BrightLum(fx, fr), lumL = BrightLum(fx, lr), lumR = BrightLum(fx, rr);
        string report = null;
        if (chromeBase == null || bkey != baseKey || !ReferenceEquals(chromeGlass, fx.Glass))
        {
            var sh = Shadows(w, h, k, v, left, right);
            double tShadow = tm.Elapsed.TotalMilliseconds;
            ClearLenses();
            if (chromeBase != null) { LiquidEngine.Release(chromeBase); chromeBase.Dispose(); }   // the old lenses' engine pieces go with it
            chromeBase = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            baseKey = bkey;
            using (var g = Graphics.FromImage(chromeBase))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.DrawImageUnscaled(sh, 0, 0);
                double t0 = tm.Elapsed.TotalMilliseconds;
                using (var main = MainShape(k)) GlassPiece(g, main, fx.Glass, lumMain, k, Tinted(DiscGlass, lumMain), flat);
                double t1 = tm.Elapsed.TotalMilliseconds;
                using (var field = Glass.Capsule(fr)) GlassPiece(g, field, fx.Glass, lumField, k, Tinted(FieldGlass, lumField), flat);
                report = "shadows " + tShadow.ToString("0") + ", main " + (t1 - t0).ToString("0") + ", field " + (tm.Elapsed.TotalMilliseconds - t1).ToString("0");
            }
        }
        chromeGlass = fx.Glass;
        if (chrome == null || chrome.Width != w || chrome.Height != h)
        {
            if (chrome != null) chrome.Dispose();
            chrome = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        }
        chromeKey = key;
        double tp = tm.Elapsed.TotalMilliseconds;
        using (var g = Graphics.FromImage(chrome))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImageUnscaled(chromeBase, 0, 0);
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            Panel(g, lr, left, k, fx, lumL, flat);
            Panel(g, rr, right, k, fx, lumR, flat);
        }
        if (MeasureBuilds)
            BuildReport += "k" + k + ": " + (report == null ? "base reused" : report) + ", copy+panels " + (tm.Elapsed.TotalMilliseconds - tp).ToString("0") + ", total " + tm.Elapsed.TotalMilliseconds.ToString("0") + Environment.NewLine;
        return chrome;
    }

    static readonly LiquidOptions FieldGlass = new LiquidOptions { Bezel = 12, Refract = 9 };

    // ------------------------------------------------------------------ tint
    /// The keyboard's glass lets more of the screen through than the regular tint (Apple's regular glass
    /// is lighter than Glass.TintAlpha at the default level): this x the level's tint...
    public const float KeyTint = 0.7f;
    /// ... but over a bright backdrop never lighter than this grey, so white text on the glass keeps
    /// WCAG AA (4.5:1; 4.95:1 at 112).
    internal const float TextGrey = 112;

    /// Tint scale of a keyboard piece whose backdrop's brightest part has brightness lum (0..1).
    internal static float TintScaleFor(float lum)
    {
        float ta = Glass.TintAlpha(lum);
        if (ta <= 0.001f) return KeyTint;
        float b = 255 * Math.Max(0, Math.Min(1, lum)), t = 29;                 // the backdrop's grey; the tint's (28, 28, 30)
        float need = b > TextGrey ? (b - TextGrey) / (b - t) : 0;               // tint alpha that brings b down to TextGrey
        return Math.Max(KeyTint, need / ta);
    }

    /// A keyboard piece's options (shape = its bezel / refraction, null = regular) with the keyboard tint.
    static LiquidOptions Tinted(LiquidOptions shape, float lum)
    {
        var s = shape ?? LiquidOptions.Regular;
        return new LiquidOptions { Bezel = s.Bezel, Refract = s.Refract, TintScale = TintScaleFor(lum) };
    }

    /// Brightness behind the brightest part of a piece (a 3 x 3 grid over its middle).
    static float BrightLum(PetalFx fx, RectangleF r)
    {
        if (fx.Lum == null) return 0.5f;
        float cw = r.Width * 0.76f / 3, chh = r.Height * 0.76f / 3, x0 = r.X + r.Width * 0.12f, y0 = r.Y + r.Height * 0.12f, m = 0;
        for (int j = 0; j < 3; j++)
            for (int i = 0; i < 3; i++) m = Math.Max(m, fx.Lum(new RectangleF(x0 + i * cw, y0 + j * chh, cw, chh)));
        return m;
    }

    // open-time cost breakdown, collected only by the preview harness
    internal static bool MeasureBuilds;
    internal static string BuildReport = "";

    static float Lum(PetalFx fx, RectangleF r) { return fx.Lum == null ? 0.5f : fx.Lum(r); }

    // the face: what sits on the glass and only changes with the mode (resting petals + letters)
    static Sprite face, faceDim;
    static string faceKey;

    static Sprite Face(KbView v, float k)
    {
        string key = k.ToString("0.0000") + (v.Numbers ? "N" : "") + (v.Caps ? "C" : "");
        if (face != null && key == faceKey) return face;
        Dispose(ref face);
        Dispose(ref faceDim);
        faceKey = key;
        var area = MainRect(k);
        int x0 = (int)Math.Floor(area.X) - 2, y0 = (int)Math.Floor(area.Y) - 2;
        int w = (int)Math.Ceiling(area.Right) + 2 - x0, h = (int)Math.Ceiling(area.Bottom) + 2 - y0;
        var img = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(img))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.TranslateTransform(-x0, -y0);
            PetalFace(g, v, k);
        }
        face = new Sprite { Img = img, X = x0, Y = y0 };
        return face;
    }

    /// The face, receding while listening (a faded copy at rest, so steady listening stays on the fast path).
    static void DrawFace(Graphics g, KbView v, float k, float listen)
    {
        var f = Face(v, k);
        if (listen <= 0.002f) Blit(g, f, 0, 0, null, 1);
        else if (listen >= 0.998f)
        {
            if (faceDim == null) faceDim = Faded(f, FaceDim);
            Blit(g, faceDim, 0, 0, null, 1);
        }
        else Blit(g, f, 0, 0, null, 1 - (1 - FaceDim) * listen);
    }

    static void PetalFace(Graphics g, KbView v, float k)
    {
        float cx = CX * k, cy = CY * k;
        using (var fill = new SolidBrush(RestFill))
            for (int p = 0; p < 8; p++)
            {
                g.FillPath(fill, Rest(p, k));
                Rim(g, Rest(p, k), k, 0.32f);               // a quiet edge light, the glass rim's little sibling
            }
        // the hub: a faint well in the middle
        float r = HubR * k;
        using (var b = new SolidBrush(Color.FromArgb(12, 255, 255, 255))) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
        using (var pen = new Pen(Color.FromArgb(34, 255, 255, 255), 1 * k)) g.DrawEllipse(pen, cx - r, cy - r, 2 * r, 2 * r);
        using (var sf = Centred())
            for (int p = 0; p < 8; p++) PetalLetters(g, v, p, cx, cy, k, Brushes.White, sf);
    }

    /// A petal's four characters: the face-button diamond (Y top, B right, A bottom, X left).
    static void PetalLetters(Graphics g, KbView v, int p, float cx, float cy, float k, Brush b, StringFormat sf)
    {
        var mid = PetalMid(cx, cy, p, k);
        float d = LetterD * k;
        PointF[] at = { new PointF(mid.X, mid.Y - d), new PointF(mid.X + d, mid.Y), new PointF(mid.X, mid.Y + d), new PointF(mid.X - d, mid.Y) };
        for (int f = 0; f < 4; f++)
        {
            string chr = KbLayout.PetalChar(p, f, v.Numbers, v.Caps);
            bool small = SmallMarks.IndexOf(chr, StringComparison.Ordinal) >= 0;
            var font = Fonts.Art(31 * k * (small ? 1.3f : 1f), 500, true);
            var off = char.IsLetterOrDigit(chr, 0) ? PointF.Empty : InkOffset(chr, font, sf);   // marks: centre what you see, not the line box
            g.DrawString(chr, font, b, new RectangleF(at[f].X - off.X - 40 * k, at[f].Y - off.Y - 40 * k, 80 * k, 80 * k), sf);
        }
    }

    // ------------------------------------------------------------------ listening glow
    // Siri-style: a soft colour glow round the disc with a crisp colour line on its rim, and
    // two soft glints running round it. Made once per size; a frame blits it and the glints.
    static Sprite glow, glint;
    static string glowKey;
    static PointF[] rimPts;
    static float[] rimLen;

    static readonly Color[] SiriColors = { Color.FromArgb(255, 159, 10), Color.FromArgb(255, 55, 95), Color.FromArgb(191, 90, 242), Color.FromArgb(10, 132, 255) };

    static Sprite Glow(KbView v, float k)
    {
        string key = k.ToString("0.0000");
        if (glow != null && key == glowKey) return glow;
        Dispose(ref glow);
        Dispose(ref glint);
        glowKey = key;
        float width = 12 * k, sigma = 10 * k, pad = width + sigma * 3 + 2;
        using (var path = MainShape(k))
        {
            var b = path.GetBounds();
            int x0 = (int)Math.Floor(b.X - pad), y0 = (int)Math.Floor(b.Y - pad);
            int w = (int)Math.Ceiling(b.Right + pad) - x0, h = (int)Math.Ceiling(b.Bottom + pad) - y0;
            var img = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(img))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(-x0, -y0);
                GlowStroke(g, b, width, 255);
            }
            var px = Glass.Pixels(img, PixelFormat.Format32bppPArgb);
            Glass.Blur(px, w, h, sigma);
            for (int i = 0; i < px.Length; i++)                            // bake in the 0.85 opacity (premultiplied)
            {
                int c = px[i];
                px[i] = ((int)(((c >> 24) & 255) * 0.85f) << 24) | ((int)(((c >> 16) & 255) * 0.85f) << 16) | ((int)(((c >> 8) & 255) * 0.85f) << 8) | (int)((c & 255) * 0.85f);
            }
            Glass.Store(img, px, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(img))                           // the crisp line where it meets the glass
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(-x0, -y0);
                GlowStroke(g, b, 2f * k, 170);
            }
            glow = new Sprite { Img = img, X = x0, Y = y0 };
            using (var flat = (GraphicsPath)path.Clone())
            {
                flat.Flatten(null, 0.5f);
                rimPts = flat.PathPoints;
                rimLen = new float[rimPts.Length + 1];
                for (int i = 0; i < rimPts.Length; i++)
                {
                    var p0 = rimPts[i];
                    var p1 = rimPts[(i + 1) % rimPts.Length];
                    rimLen[i + 1] = rimLen[i] + (float)Math.Sqrt((p1.X - p0.X) * (p1.X - p0.X) + (p1.Y - p0.Y) * (p1.Y - p0.Y));
                }
            }
        }
        // a glint: a small soft white light
        int gs = (int)Math.Ceiling(56 * k) / 2 * 2;
        var gi = new Bitmap(gs, gs, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(gi))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.White, gs / 2f - 8 * k, gs / 2f - 8 * k, 16 * k, 16 * k);
        }
        var gp = Glass.Pixels(gi, PixelFormat.Format32bppPArgb);
        Glass.Blur(gp, gs, gs, 6 * k);
        Glass.Store(gi, gp, PixelFormat.Format32bppPArgb);
        glint = Faded(new Sprite { Img = gi, X = -gs / 2, Y = -gs / 2 }, 0.75f);
        gi.Dispose();
        return glow;
    }

    /// Four colours round the disc (orange top-left, pink top-right, purple bottom-right, blue bottom-left).
    static void GlowStroke(Graphics g, RectangleF b, float width, int alpha)
    {
        for (int i = 0; i < 4; i++)
            using (var pen = new Pen(Color.FromArgb(alpha, SiriColors[i]), width))
                g.DrawArc(pen, b.X, b.Y, b.Width, b.Height, -150 + i * 90, 92);
    }

    static PointF RimAt(float u)
    {
        float total = rimLen[rimLen.Length - 1], want = (u - (float)Math.Floor(u)) * total;
        int lo = 0, hi = rimPts.Length - 1;
        while (lo < hi) { int mid = (lo + hi + 1) / 2; if (rimLen[mid] <= want) lo = mid; else hi = mid - 1; }
        var p0 = rimPts[lo];
        var p1 = rimPts[(lo + 1) % rimPts.Length];
        float seg = rimLen[lo + 1] - rimLen[lo], f = seg > 0 ? (want - rimLen[lo]) / seg : 0;
        return new PointF(p0.X + (p1.X - p0.X) * f, p0.Y + (p1.Y - p0.Y) * f);
    }

    static void DrawGlow(Graphics g, KbView v, float k, float listen, double time)
    {
        var gl = Glow(v, k);
        Blit(g, gl, 0, 0, null, listen);
        float u = (float)(time * 0.16 % 1.0);
        for (int i = 0; i < 2; i++)
        {
            var p = RimAt(u + i * 0.5f);
            Blit(g, glint, p.X, p.Y, null, listen);
        }
    }

    // ------------------------------------------------------------------ the frame
    public static void Draw(Graphics g, KbView v, float[] pop, int w, int h, float k, PetalFx fx)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;            // never ClearType on a layered / streamed window
        float cx = CX * k, cy = CY * k;
        float listen = fx.Listen >= 0 ? Math.Min(1, fx.Listen) : (v.Listening ? 1 : 0);
        float hub = fx.Hub >= 0 ? Math.Min(1, fx.Hub) : (v.Petal < 0 && !v.Listening ? 1 : 0);
        bool flat = v.Moving;
        float rise = (float)Math.Round(fx.Rise * k);                   // whole pixels: blits stay on GDI+'s fast path

        // glass disc, side panels and the field (cached). The chrome is the canvas size and is
        // copied, not blended, so it also wipes the last frame (no separate clear pass); risen, the
        // strip it leaves is cleared first.
        var ch = Chrome(w, h, k, v, fx);
        if (rise != 0)
        {
            g.Clear(Color.Transparent);
            g.TranslateTransform(0, rise);
        }
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImageUnscaled(ch, 0, 0);
        g.CompositingMode = CompositingMode.SourceOver;
        g.InterpolationMode = InterpolationMode.Bilinear;

        // listening: a soft colour glow round the glass (the waveform is what moves)
        if (listen > 0.01f) DrawGlow(g, v, k, listen, fx.Time);

        DrawFace(g, v, k, listen);
        // picks: the settling ones first, the current one last (on top)
        var order = new int[8];
        var keys = new float[8];
        for (int i = 0; i < 8; i++) { order[i] = i; keys[i] = pop[i]; }
        Array.Sort(keys, order);
        using (var sf = Centred())
            foreach (int p in order)
                if (pop[p] > 0.004f) DrawPick(g, v, p, Math.Min(1.1f, pop[p]), listen, cx, cy, k, flat, sf);
        DrawHub(g, v, hub, listen, fx, cx, cy, k, flat);
        DrawField(g, v, listen, fx, k);
        g.ResetTransform();
    }

    static Sprite PickLens(int p, float k)
    {
        Sprite s;
        string key = "p" + p;
        if (lenses.TryGetValue(key, out s)) return s;
        using (var path = (GraphicsPath)Rest(p, k).Clone())
        using (var m = FocusMatrix(CX * k, CY * k, p, 1, k))
        {
            path.Transform(m);
            s = LensSprite(path, chromeBase, k, 9 * k, 8 * k, 0.36f);
        }
        lenses[key] = s;
        return s;
    }

    /// The picked petal: a clear glass lens lifting out of the disc (springing to 1.1x), its letters
    /// white and magnified a little more.
    static void DrawPick(Graphics g, KbView v, int p, float t, float listen, float cx, float cy, float k, bool flat, StringFormat sf)
    {
        float tc = Math.Min(1, t), cover = Math.Min(1, 6 * tc);       // the lens hides the resting petal at once (no double letters)
        if (flat)
        {
            var st = g.Save();
            using (var m = FocusMatrix(cx, cy, p, t, k)) g.MultiplyTransform(m);
            FlatLens(g, Rest(p, k), k, cover);
            g.Restore(st);
        }
        else
        {
            // the sprite is made at t = 1: carry it to t (scale + nudge) while the spring runs
            Matrix rel = null;
            if (Math.Abs(t - 1) > 0.002f)
            {
                rel = FocusMatrix(cx, cy, p, t, k);
                using (var at1 = FocusMatrix(cx, cy, p, 1, k)) { at1.Invert(); rel.Multiply(at1, MatrixOrder.Prepend); }
            }
            Blit(g, PickLens(p, k), 0, 0, rel, cover);
            if (rel != null) rel.Dispose();
        }
        var st2 = g.Save();
        using (var m = FocusMatrix(cx, cy, p, t, k)) g.MultiplyTransform(m);
        var mid = PetalMid(cx, cy, p, k);
        float ls = 1 + (PickLetters - 1) * tc;
        g.TranslateTransform(mid.X, mid.Y);
        g.ScaleTransform(ls, ls);
        g.TranslateTransform(-mid.X, -mid.Y);
        int rest = (int)(255 * (1 - (1 - FaceDim) * listen));
        using (var b = new SolidBrush(Color.FromArgb(rest + (int)((255 - rest) * tc), 255, 255, 255))) PetalLetters(g, v, p, cx, cy, k, b, sf);
        g.Restore(st2);
    }

    static readonly Dictionary<string, PointF> ink = new Dictionary<string, PointF>();

    /// How far a glyph's visible ink sits from the centre of its (centred) text box.
    static PointF InkOffset(string ch, Font font, StringFormat sf)
    {
        string key = ch + "|" + font.FontFamily.Name + "|" + font.Size.ToString("0.00");
        PointF o;
        if (ink.TryGetValue(key, out o)) return o;
        if (ink.Count > 400) ink.Clear();
        using (var p = new GraphicsPath())
        {
            p.AddString(ch, font.FontFamily, (int)font.Style, font.Size, new RectangleF(-200, -200, 400, 400), sf);
            var b = p.GetBounds();
            o = b.Width > 0 || b.Height > 0 ? new PointF(b.X + b.Width / 2, b.Y + b.Height / 2) : PointF.Empty;
        }
        ink[key] = o;
        return o;
    }

    static Sprite HubLens(float k)
    {
        Sprite s;
        if (lenses.TryGetValue("hub", out s)) return s;
        using (var path = new GraphicsPath())
        {
            path.AddEllipse((CX - HubOnR) * k, (CY - HubOnR) * k, 2 * HubOnR * k, 2 * HubOnR * k);
            s = LensSprite(path, chromeBase, k, 9 * k, 8 * k, 0.36f);
        }
        lenses["hub"] = s;
        return s;
    }

    static void DrawHub(Graphics g, KbView v, float hub, float listen, PetalFx fx, float cx, float cy, float k, bool flat)
    {
        if (listen > 0.01f) Waveform(g, cx, cy, k, fx.Time, listen * (1 - hub), 1f);
        else if (fx.Hints > 0.01f && hub < 0.99f)
        {
            // first use / hesitation: which face button is which
            string[] names = { "Y", "B", "A", "X" };
            PointF[] at = { new PointF(cx, cy - 30 * k), new PointF(cx + 30 * k, cy), new PointF(cx, cy + 30 * k), new PointF(cx - 30 * k, cy) };
            float a = fx.Hints * (1 - hub);
            for (int i = 0; i < 4; i++) DrawSymbol(g, "circle", names[i], at[i].X, at[i].Y, k, 0.82f * a);
        }

        if (hub > 0.01f)
        {
            // stick centred: the hub is a clear lens; its glyphs say what Y / B / A / X do
            float hr = (HubR + (HubOnR - HubR) * hub) * k, a = Math.Min(1, hub), sc = hr / (HubOnR * k);
            if (flat)
                using (var p = new GraphicsPath())
                {
                    p.AddEllipse(cx - hr, cy - hr, 2 * hr, 2 * hr);
                    FlatLens(g, p, k, a);
                }
            else
            {
                Matrix m = null;
                if (Math.Abs(sc - 1) > 0.002f) { m = new Matrix(); m.Translate(cx, cy); m.Scale(sc, sc); m.Translate(-cx, -cy); }
                Blit(g, HubLens(k), 0, 0, m, Math.Min(1, 4 * a));
                if (m != null) m.Dispose();
            }
            var ink = Color.FromArgb(A(255 * a), 255, 255, 255);
            float o = 32 * k * sc;
            Glyph(g, v.Caps ? "shiftlock" : "shift", cx, cy - o, 28 * k, ink);
            Glyph(g, "dismiss", cx + o, cy, 28 * k, ink);
            Glyph(g, "space", cx, cy + o, 28 * k, ink);
            Glyph(g, "delete", cx - o, cy, 28 * k, ink);
        }
    }

    /// Live waveform (Hex gives no mic level, so it is a lively loop): white capsule bars.
    static void Waveform(Graphics g, float cx, float cy, float k, double time, float alpha, float scale)
    {
        if (alpha <= 0.01f) return;
        float[] bars = { 8, 20, 34, 40, 28, 16, 6 };
        float s = k * scale;
        using (var b = new SolidBrush(Color.FromArgb(A(255 * alpha), 255, 255, 255)))
            for (int i = 0; i < 7; i++)
            {
                float hgt = bars[i] * (0.55f + 0.45f * (float)Math.Abs(Math.Sin(time * 2 * Math.PI * 0.9 + i * 0.85))) * s;
                hgt = Math.Max(4 * s, hgt);
                using (var p = Glass.Capsule(new RectangleF(cx + ((i - 3) * 8 - 2) * s, cy - hgt / 2, 4 * s, hgt))) g.FillPath(b, p);
            }
    }

    /// Hub glyphs on a 24-unit grid, stroke 2.5 (SF Symbols-like): shift (outline = off,
    /// filled + bar = caps lock), dismiss chevron, space bracket, delete-left.
    static void Glyph(Graphics g, string name, float x, float y, float size, Color c)
    {
        float s = size / 24;
        var state = g.Save();
        g.TranslateTransform(x - 12 * s, y - 12 * s);
        g.ScaleTransform(s, s);
        using (var pen = new Pen(c, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        using (var fill = new SolidBrush(c))
        {
            if (name.StartsWith("shift"))
            {
                PointF[] arrow = { new PointF(12, 3.5f), new PointF(20.5f, 12.5f), new PointF(15.5f, 12.5f), new PointF(15.5f, 18), new PointF(8.5f, 18), new PointF(8.5f, 12.5f), new PointF(3.5f, 12.5f) };
                if (name == "shiftlock") { g.FillPolygon(fill, arrow); g.DrawLine(pen, 8.5f, 21.5f, 15.5f, 21.5f); }
                g.DrawPolygon(pen, arrow);
            }
            else if (name == "dismiss") g.DrawLines(pen, new[] { new PointF(6, 9.5f), new PointF(12, 15.5f), new PointF(18, 9.5f) });
            else if (name == "space") g.DrawLines(pen, new[] { new PointF(4, 10), new PointF(4, 15), new PointF(20, 15), new PointF(20, 10) });
            else if (name == "delete")
            {
                g.DrawPolygon(pen, new[] { new PointF(9, 5.5f), new PointF(20, 5.5f), new PointF(20, 18.5f), new PointF(9, 18.5f), new PointF(3.5f, 12) });
                g.DrawLine(pen, 12, 9.8f, 15.8f, 14.2f);
                g.DrawLine(pen, 15.8f, 9.8f, 12, 14.2f);
            }
        }
        g.Restore(state);
    }

    // ------------------------------------------------------------------ the text field
    /// Long text keeps its end in view and fades out at the left (no "...").
    public static bool Overflows(float textW, float fieldW, float k) { return textW > fieldW - (28 + 44) * k; }

    static Bitmap longText;
    static string longKey;

    static void DrawField(Graphics g, KbView v, float listen, PetalFx fx, float k)
    {
        var fr = FieldRect(k);
        float ty = fr.Y + fr.Height / 2, x0 = fr.X + 28 * k;
        if (v.Moving) { MoveHints(g, fr, k); return; }
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces })
        {
            var font = Fonts.Art(28 * k, 400, true);
            string text = v.Echo;
            bool listening = listen > 0.5f;
            if (text.Length == 0)
            {
                string ph = Placeholder(v, listening);
                using (var b = new SolidBrush(listening ? Label2 : Label3)) g.DrawString(ph, font, b, new RectangleF(x0, fr.Y, fr.Right - x0, fr.Height), sf);
                if (listening) Dots(g, x0 + g.MeasureString(ph, font, PointF.Empty, sf).Width + 8 * k, ty, k, fx.Time);
                else Caret(g, x0 - 5 * k, ty, k, fx.Caret);
                return;
            }
            float tw = g.MeasureString(text, font, PointF.Empty, sf).Width;
            bool over = Overflows(tw + (listening ? 40 * k : 0), fr.Width, k);
            if (!over)
            {
                g.DrawString(text, font, Brushes.White, new RectangleF(x0, fr.Y, fr.Right - x0, fr.Height), sf);
                if (listening) Dots(g, x0 + tw + 8 * k, ty, k, fx.Time);
                else Caret(g, x0 + tw + 1 * k, ty, k, fx.Caret);
                return;
            }
            // too long: keep the end in view, fade the left 32 px out (made once per text)
            float room = listening ? 84 * k : 44 * k;
            string key = text + "|" + k.ToString("0.0000") + "|" + listening + "|" + fr.Width.ToString("0.0");
            if (longText == null || key != longKey)
            {
                if (longText != null) longText.Dispose();
                int bw = (int)Math.Ceiling(fr.Width), bh = (int)Math.Ceiling(fr.Height);
                longText = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb);
                longKey = key;
                using (var tg = Graphics.FromImage(longText))
                using (var rf = new StringFormat(sf) { Alignment = StringAlignment.Far })
                {
                    tg.TextRenderingHint = TextRenderingHint.AntiAlias;
                    tg.DrawString(text, font, Brushes.White, new RectangleF(-4000, 0, 4000 + bw - room, bh), rf);
                }
                var px = Glass.Pixels(longText, PixelFormat.Format32bppPArgb);
                int f0 = (int)(14 * k), f1 = (int)(46 * k);
                for (int y = 0; y < bh; y++)
                    for (int x = 0; x < Math.Min(bw, f1); x++)
                    {
                        float m = x < f0 ? 0 : (x - f0) / (float)(f1 - f0);
                        int c = px[y * bw + x];
                        if (c == 0) continue;
                        px[y * bw + x] = ((int)(((c >> 24) & 255) * m) << 24) | ((int)(((c >> 16) & 255) * m) << 16) | ((int)(((c >> 8) & 255) * m) << 8) | (int)((c & 255) * m);
                    }
                Glass.Store(longText, px, PixelFormat.Format32bppPArgb);
            }
            g.DrawImageUnscaled(longText, (int)fr.X, (int)fr.Y);
            if (listening) Dots(g, fr.Right - room + 8 * k, ty, k, fx.Time);
            else Caret(g, fr.Right - 43 * k, ty, k, fx.Caret);
        }
    }

    /// Move mode: what the controls do, with their symbols:  (L) move   [LT][RT] size   (A) done.
    static void MoveHints(Graphics g, RectangleF fr, float k)
    {
        var f = Fonts.Art(19 * k, 500, false);
        string[][] items = { new[] { "stick", "" }, new[] { "trigger", "LT", "trigger", "RT" }, new[] { "circle", "A" } };
        string[] words = { "move", "size", "done" };
        float gapIn = 8 * k, gapItem = 26 * k, gapSym = 4 * k;
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            var widths = new float[3];
            float total = 0;
            for (int i = 0; i < 3; i++)
            {
                float sw = 0;
                for (int j = 0; j < items[i].Length; j += 2) sw += SymbolW(items[i][j], items[i][j + 1], k) + (j > 0 ? gapSym : 0);
                widths[i] = sw;
                total += sw + gapIn + g.MeasureString(words[i], f, PointF.Empty, sf).Width + (i > 0 ? gapItem : 0);
            }
            float x = fr.X + (fr.Width - total) / 2, cy = fr.Y + fr.Height / 2;
            using (var b = new SolidBrush(Color.FromArgb(235, 255, 255, 255)))
                for (int i = 0; i < 3; i++)
                {
                    if (i > 0) x += gapItem;
                    for (int j = 0; j < items[i].Length; j += 2)
                    {
                        if (j > 0) x += gapSym;
                        float sw = SymbolW(items[i][j], items[i][j + 1], k);
                        DrawSymbol(g, items[i][j], items[i][j + 1], x + sw / 2, cy, k, 0.78f);
                        x += sw;
                    }
                    x += gapIn;
                    g.DrawString(words[i], f, b, new RectangleF(x, fr.Y, fr.Right - x, fr.Height), sf);
                    x += g.MeasureString(words[i], f, PointF.Empty, sf).Width;
                }
        }
    }

    /// Listening: three dots after the text, pulsing one after another (60 % white at rest).
    static void Dots(Graphics g, float x, float cy, float k, double time)
    {
        for (int i = 0; i < 3; i++)
        {
            double ph = (time * 1.4 - i * 0.2) % 1.0;
            if (ph < 0) ph += 1;
            float a = 0.35f + 0.65f * (float)Math.Max(0, Math.Sin(ph * Math.PI));
            using (var b = new SolidBrush(Color.FromArgb((int)(153 * a + 40), 235, 235, 245)))
                g.FillEllipse(b, x + i * 10 * k, cy - 2.5f * k, 5 * k, 5 * k);
        }
    }

    static void Caret(Graphics g, float x, float cy, float k, float alpha)
    {
        if (alpha <= 0.01f) return;
        using (var b = new SolidBrush(Color.FromArgb((int)(255 * Math.Min(1, alpha)), CaretBlue)))
        using (var p = Glass.Capsule(new RectangleF(x, cy - 16 * k, 2.5f * k, 32 * k))) g.FillPath(b, p);
    }
}
