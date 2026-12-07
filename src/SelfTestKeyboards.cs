// Octo - self-test checks for the Liquid Glass petal keyboard (PetalArt).
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

static partial class SelfTest
{
    static partial void ChecksKeyboards()
    {
        // concentric corners: inner radius = outer radius - padding
        Check("lg keyboard: panel radius = lit row capsule + inset", Math.Abs(PetalArt.PanelRadius - PetalArt.RowInset - 20) < 1e-4, PetalArt.PanelRadius.ToString());
        Check("lg keyboard: lens magnifies like Apple's (1.12-1.18x)", PetalArt.Magnify >= 1.12f && PetalArt.Magnify <= 1.18f, PetalArt.Magnify.ToString());

        // controller symbols: the label / detail is cut out of the shape (SF Symbols ".fill" style)
        int mid = PetalArt.SymbolAlpha("stick", "", 1f, 0, 0), ring = PetalArt.SymbolAlpha("stick", "", 1f, 6, 0), rim = PetalArt.SymbolAlpha("stick", "", 1f, 10, 0);
        Check("lg keyboard: symbols are knocked out", mid > 200 && ring < 80 && rim > 200, mid + "/" + ring + "/" + rim);

        // a frame over a white window: lenses are made once and moved, the pick's white letters read
        using (var white = new Bitmap(PetalArt.W, PetalArt.H, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(white)) g.Clear(Color.White);
            var fx = new PetalFx { Glass = white, Lum = delegate(RectangleF r) { return 1f; } };
            var v = new KbView { Petal = 1, Echo = "hi" };
            var pop = new float[8];
            pop[1] = 1;
            Color inLens;
            using (var bmp = KeyboardOverlay.Render(v, pop, PetalArt.W, PetalArt.H, 1f, fx))
            {
                double a = (-90 + 45) * Math.PI / 180, mr = (PetalArt.Ri + PetalArt.Ro) / 2 + 4;
                inLens = bmp.GetPixel((int)(PetalArt.CX + Math.Cos(a) * mr), (int)(PetalArt.CY + Math.Sin(a) * mr));
            }
            double contrast = 1.05 / (Luminance(inLens) + 0.05);
            Check("lg keyboard: white letters read on the lens over a white window", inLens.A == 255 && contrast >= 4.5, inLens + " contrast " + contrast.ToString("0.0"));
            int built = PetalArt.LensBuilds;
            for (int n = 0; n <= 10; n++)
            {
                pop[1] = n / 10f;
                pop[2] = 1 - n / 10f;
                using (KeyboardOverlay.Render(v, pop, PetalArt.W, PetalArt.H, 1f, new PetalFx { Glass = white, Lum = fx.Lum, Hub = 0 })) { }
            }
            int petalBuilds = PetalArt.LensBuilds - built;          // petal 2's lens, once
            Check("lg keyboard: lenses are made once, then only moved", petalBuilds <= 1, petalBuilds.ToString());

            // tint: ~0.7x the regular tint, but never so light that white text loses 4.5:1
            KbTint(white);
        }
        KbFrames();
    }

    /// The keyboard glass is ~0.7x the regular tint over a mid-grey screen, and white text on it still
    /// reads (4.5:1) over a white one. Sampled inside the text field, clear of its text and bezel.
    static void KbTint(Bitmap white)
    {
        var v = new KbView { Petal = -1 };
        var fr = PetalArt.FieldRect(1f);
        int sx = (int)(fr.Right - 44), sy = (int)(fr.Y + fr.Height / 2);
        Color onGrey, onWhite;
        using (var grey = new Bitmap(PetalArt.W, PetalArt.H, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(grey)) g.Clear(Color.FromArgb(128, 128, 128));
            using (var bmp = KeyboardOverlay.Render(v, new float[8], PetalArt.W, PetalArt.H, 1f, new PetalFx { Glass = grey, Lum = delegate(RectangleF r) { return 128 / 255f; } }))
                onGrey = bmp.GetPixel(sx, sy);
            LiquidEngine.Release(grey);
        }
        using (var bmp = KeyboardOverlay.Render(v, new float[8], PetalArt.W, PetalArt.H, 1f, new PetalFx { Glass = white, Lum = delegate(RectangleF r) { return 1f; } }))
            onWhite = bmp.GetPixel(sx, sy);
        if (Glass.Solid)
        {
            Check("lg keyboard: glass ~0.7x the regular tint (solid: n/a)", true, "Reduce Transparency is on");
        }
        else
        {
            float reg = 128 + (28 - 128) * Glass.TintAlpha(128 / 255f);
            float ratio = (128 - onGrey.G) / (128 - reg);
            Check("lg keyboard: glass ~0.7x the regular tint over a mid-grey screen", Math.Abs(ratio - PetalArt.KeyTint) <= 0.08f, onGrey + " vs regular " + reg.ToString("0") + ", x" + ratio.ToString("0.00"));
        }
        double contrast = 1.05 / (Luminance(onWhite) + 0.05);
        Check("lg keyboard: white text reads on the keyboard glass over a white window", onWhite.A == 255 && contrast >= 4.5, onWhite + " contrast " + contrast.ToString("0.0"));
    }

    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flags);

    /// The overlay's real frame path on a keyboard window that is never shown: one canvas for every
    /// frame (no bitmap made or converted per frame), no GDI objects leaked; a drop re-snapshots; hiding
    /// arms the cache drop, which frees every static layer and the engine's pieces over them.
    static void KbFrames()
    {
        using (var white = new Bitmap(PetalArt.W, PetalArt.H, PixelFormat.Format32bppPArgb))
        using (var kb = new KeyboardOverlay())
        {
            using (var g = Graphics.FromImage(white)) g.Clear(Color.White);
            kb.CostSetup(PetalArt.W, PetalArt.H, 1f);
            var fx = new PetalFx { Glass = white, Lum = delegate(RectangleF r) { return 1f; }, Hub = 0 };
            var pop = new float[8];
            var views = new[] {
                new KbView { Petal = 2, Echo = "hi" },
                new KbView { Petal = -1, Listening = true, Echo = "hi" } };
            for (int n = 0; n < 4; n++) { pop[2] = 1; fx.Listen = n % 2; kb.CostFrame(views[n % 2], pop, fx); }
            var canvas = kb.LastCanvas;
            IntPtr me = System.Diagnostics.Process.GetCurrentProcess().Handle;
            int gdi0 = GetGuiResources(me, 0);
            bool same = canvas != null;
            for (int n = 0; n < 20; n++)
            {
                pop[2] = (n % 10) / 9f;
                fx.Listen = n % 2;
                fx.Time = n * 0.016;
                kb.CostFrame(views[n % 2], pop, fx);
                same &= ReferenceEquals(kb.LastCanvas, canvas);
            }
            int gdi1 = GetGuiResources(me, 0);
            Check("lg keyboard: frames reuse one canvas (no bitmap per frame), no GDI objects leak", same && gdi1 <= gdi0, "canvas reused " + same + ", GDI objects " + gdi0 + " -> " + gdi1);

            int snaps = kb.Snapshots;
            kb.DragForTest(new KbView { Moving = true });
            kb.DragForTest(new KbView());
            Check("lg keyboard: dropped after a drag = a new glass snapshot", kb.Snapshots == snaps + 1, (kb.Snapshots - snaps).ToString());

            long held = PetalArt.HeldBytes, engine = LiquidEngine.CachedBytes;
            kb.GoneForTest();
            Check("lg keyboard: hiding arms the cache drop (" + KeyboardOverlay.DropAfterMs / 1000 + " s)", kb.DropPending && KeyboardOverlay.DropAfterMs == 30000, null);
            LiquidEngine.Release(white);
            PetalArt.DropAll();
            Check("lg keyboard: the cache drop frees every static layer and their glass pieces", held > 0 && PetalArt.HeldBytes == 0 && LiquidEngine.CachedBytes < engine,
                  "held " + held / 1024 + " -> " + PetalArt.HeldBytes / 1024 + " KB, engine " + engine / 1024 + " -> " + LiquidEngine.CachedBytes / 1024 + " KB");
        }
    }

    /// WCAG relative luminance.
    static double Luminance(Color c)
    {
        Func<int, double> lin = delegate(int v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); };
        return 0.2126 * lin(c.R) + 0.7152 * lin(c.G) + 0.0722 * lin(c.B);
    }
}
