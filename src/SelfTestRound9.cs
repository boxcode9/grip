// Grip - round 9 checks (H9, 12-07): the quick menu on a light screen. On a white page the clear beads
// and their white symbols vanished; the approved fix (mockup A + C) smokes the beads where what they show
// is light and lays a soft dusk under the menu as much as the screen there is light. On a dark screen
// both are nothing, so the menu looks as it did. Offline (no window shown); pictures go to %TEMP%.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

static partial class SelfTest
{
    static void ChecksRound9()
    {
        GlassValues.Menu.Reset();
        try
        {
            Round9Frame();
            Round9Pictures();
        }
        finally { GlassValues.Menu.Reset(); }
    }

    // the frame values: off unless the quick menu sets them, and the popups put them back
    static void Round9Frame()
    {
        var f = new GpuFrame();
        Check("round 9: a new frame has no smoke and no dusk", f.Smoke == 0 && f.Dusk == 0, f.Smoke + " " + f.Dusk);
        f.Smoke = 1; f.Dusk = 1;
        HudArt.Neutral(f);
        Check("round 9: a popup's frame clears the smoke and the dusk", f.Smoke == 0 && f.Dusk == 0, f.Smoke + " " + f.Dusk);
        // the live overlay draws a copy of the frame (Submit -> staged -> cur): the values must survive it
        var src = new GpuFrame { Smoke = 0.62f, Dusk = 0.34f, DuskX = 260, DuskY = 250, DuskR = 252 };
        var dst = new GpuFrame();
        src.CopyTo(dst);
        Check("round 9: smoke and dusk survive the overlay's frame copy",
              dst.Smoke == 0.62f && dst.Dusk == 0.34f && dst.DuskX == 260 && dst.DuskY == 250 && dst.DuskR == 252,
              dst.Smoke + " " + dst.Dusk + " " + dst.DuskX + "," + dst.DuskY + " r " + dst.DuskR);

        const int S = 520;
        using (var fx = new QuickFx { NoGlass = true })
        using (var q = new QuickGpu())
        {
            var b = R9Open(-1, 2f);
            q.Update(R7View(-1), new QuickMotion(), S, 1f, fx, 1, b);
            var fr = q.Frame;
            Check("round 9: the open quick menu smokes its beads", Math.Abs(fr.Smoke - QuickBeads.SmokeAmount) < 1e-4, fr.Smoke.ToString());
            Check("round 9: the open quick menu has its full dusk", Math.Abs(fr.Dusk - QuickBeads.DuskAmount) < 0.01f, fr.Dusk.ToString());
            Check("round 9: the dusk is centred and gone before the window's edge",
                  fr.DuskX == S / 2f && fr.DuskY == S / 2f && fr.DuskR > QuickBeads.RingR + QuickBeads.BeadR && fr.DuskR <= S / 2f - 2,
                  fr.DuskX + "," + fr.DuskY + " r " + fr.DuskR);
        }
        // the dusk comes with the menu: at the very start of opening there is (almost) none
        using (var fx = new QuickFx { NoGlass = true })
        using (var q = new QuickGpu())
        {
            var b = R9Open(-1, 0.001f);
            q.Update(R7View(-1), new QuickMotion(), S, 1f, fx, 1, b);
            Check("round 9: the dusk grows in with the menu", q.Frame.Dusk < QuickBeads.DuskAmount * 0.5f, q.Frame.Dusk.ToString());
        }
    }

    static QuickBeads R9Open(int sel, float seconds)
    {
        var b = new QuickBeads();
        b.Open(0, true);
        float t = 0;
        while (t < seconds) { float dt = Math.Min(1 / 60f, seconds - t); t += dt; b.Step(GlassValues.Menu, sel, true, dt, t); }
        return b;
    }

    /// The beads over `back`, 2 s after opening; with fix = false the frame's smoke and dusk are cleared
    /// (the menu as round 8 drew it), so the two can be compared. Flattened over the backdrop.
    static Bitmap R9Render(int sel, int S, int[] back, bool fix)
    {
        using (var fx = new QuickFx { NoGlass = true })
        using (var q = new QuickGpu())
        {
            var b = R9Open(sel, 2f);
            q.Update(R7View(sel), new QuickMotion(), S, 1f, fx, 1, b);
            if (!fix) { q.Frame.Smoke = 0; q.Frame.Dusk = 0; }
            using (var pic = GpuCanvas.Offscreen(S, S, back, new int[S * S], Glass.Pixels(q.InkLens, PixelFormat.Format32bppPArgb),
                                                 new Rectangle(0, 0, q.InkLens.Width, q.InkLens.Height), q.Frame))
            {
                if (pic == null) return null;
                var flat = new Bitmap(S, S, PixelFormat.Format32bppPArgb);
                Glass.Store(flat, back, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(flat)) g.DrawImage(pic, 0, 0, S, S);
                return flat;
            }
        }
    }

    static int[] R9Fill(int w, int h, int rgb)
    {
        var px = new int[w * h];
        int v = unchecked((int)0xFF000000) | rgb;
        for (int i = 0; i < px.Length; i++) px[i] = v;
        return px;
    }

    // a white page with lines of dark "text", like a document
    static int[] R9Page(int w, int h)
    {
        var px = R9Fill(w, h, 0xFFFFFF);
        for (int y = 30; y < h - 10; y += 26)
            for (int yy = y; yy < y + 7; yy++)
                for (int x = 40; x < w - 40 - (y * 7 % 90); x++)
                    if ((x / 9) % 6 != 5) px[yy * w + x] = unchecked((int)0xFF3C3C43);
        return px;
    }

    static double R9Lum(Color c) { return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B; }

    // median luminance of the bead glass: the ring of beads, minus their symbols' brightest pixels
    static double R9BeadMedian(Bitmap b)
    {
        float c = b.Width / 2f;
        var v = new System.Collections.Generic.List<double>();
        for (int i = 0; i < 8; i++)
        {
            double a = QuickMenuOverlay.SlotAngle(i);
            float bx = c + (float)Math.Cos(a) * QuickBeads.RingR, by = c + (float)Math.Sin(a) * QuickBeads.RingR;
            for (int dy = -24; dy <= 24; dy += 3)
                for (int dx = -24; dx <= 24; dx += 3)
                    if (dx * dx + dy * dy <= 24 * 24) v.Add(R9Lum(b.GetPixel((int)(bx + dx), (int)(by + dy))));
        }
        v.Sort();
        return v[v.Count / 2];
    }

    static double R9Diff(Bitmap a, Bitmap b)
    {
        double m = 0;
        for (int y = 0; y < a.Height; y += 2)
            for (int x = 0; x < a.Width; x += 2)
            {
                Color p = a.GetPixel(x, y), q = b.GetPixel(x, y);
                m = Math.Max(m, Math.Max(Math.Abs(p.R - q.R), Math.Max(Math.Abs(p.G - q.G), Math.Abs(p.B - q.B))));
            }
        return m;
    }

    static void Round9Pictures()
    {
        if (!GpuHost.Available) { Check("round 9 pictures: (GPU not available here: skipped)", true, null); return; }
        const int S = 520;
        float c = S / 2f;
        var white = R9Fill(S, S, 0xFFFFFF);
        var dark = R9Fill(S, S, 0x141418);
        var page = R9Page(S, S);
        Bitmap wFix = null, wOld = null, dFix = null, dOld = null;
        try
        {
            wFix = R9Render(-1, S, white, true);
            wOld = R9Render(-1, S, white, false);
            dFix = R9Render(-1, S, dark, true);
            dOld = R9Render(-1, S, dark, false);
            if (wFix == null || wOld == null || dFix == null || dOld == null) { Check("round 9 pictures: the beads render", false, GpuHost.Status); return; }
            R9Save(wOld, "white-before");
            R9Save(wFix, "white");
            R9Save(dFix, "dark");

            double mOld = R9BeadMedian(wOld), mFix = R9BeadMedian(wFix);
            Check("round 9 picture: on white the beads are smoked (was near white)",
                  mOld > 200 && mFix < 150 && mOld - mFix > 70, "before " + mOld.ToString("0") + " after " + mFix.ToString("0"));

            // the white symbols stand out from their bead now: the bead's brightest pixels vs its glass
            double a2 = QuickMenuOverlay.SlotAngle(2);
            int sx = (int)(c + Math.Cos(a2) * QuickBeads.RingR), sy = (int)(c + Math.Sin(a2) * QuickBeads.RingR);
            double hi = 0;
            for (int dy = -14; dy <= 14; dy++)
                for (int dx = -14; dx <= 14; dx++) hi = Math.Max(hi, R9Lum(wFix.GetPixel(sx + dx, sy + dy)));
            Check("round 9 picture: on white a symbol reads against its bead", hi - mFix > 80, "symbol " + hi.ToString("0") + " glass " + mFix.ToString("0"));

            // the dusk: darker between the beads on white, nothing at the window's edge (never a square)
            double mid = (QuickMenuOverlay.SlotAngle(0) + QuickMenuOverlay.SlotAngle(1)) / 2;
            int gx = (int)(c + Math.Cos(mid) * QuickBeads.RingR), gy = (int)(c + Math.Sin(mid) * QuickBeads.RingR);
            double gOld = R9Lum(wOld.GetPixel(gx, gy)), gFix = R9Lum(wFix.GetPixel(gx, gy));
            Check("round 9 picture: on white the dusk lies between the beads", gOld - gFix > 12, "before " + gOld.ToString("0") + " after " + gFix.ToString("0"));
            Color e1 = wFix.GetPixel(0, 0), e2 = wFix.GetPixel(0, (int)c), e3 = wFix.GetPixel((int)c, S - 1);
            Check("round 9 picture: the dusk is gone at the window's edge", R9Lum(e1) > 252 && R9Lum(e2) > 252 && R9Lum(e3) > 252,
                  e1 + " " + e2 + " " + e3);

            double dd = R9Diff(dFix, dOld);
            Check("round 9 picture: a dark screen looks as before", dd <= 4, "max diff " + dd);
        }
        finally
        {
            foreach (var b in new[] { wFix, wOld, dFix, dOld }) if (b != null) b.Dispose();
        }
        using (var p = R9Render(-1, S, page, true)) if (p != null) R9Save(p, "page");
        using (var p = R9Render(2, S, page, true)) if (p != null) R9Save(p, "page-pick");
        using (var p = R9Render(-1, S, page, false)) if (p != null) R9Save(p, "page-before");
    }

    static void R9Save(Bitmap b, string name)
    {
        try { b.Save(Path.Combine(Path.GetTempPath(), "grip-r9-" + name + ".png"), ImageFormat.Png); }
        catch (Exception ex) { Check("round 9 pictures: " + name + " saved", false, ex.Message); }
    }
}
