// Grip self-test - the petal keyboard on the GPU (C2): the pure mapping (where a press blooms, where
// the light comes from, the picked petal's lens), the offscreen picture against the CPU keyboard's
// outline, and the real overlay path on a keyboard window that is never shown.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

static partial class SelfTest
{
    static partial void ChecksGpuKeyboards()
    {
        // ---------------------------------------------------------------- pure mapping
        float k = 1.25f;
        var pv = new KbView { Petal = 2, Echo = "x" };
        var mid = PetalArt.PetalCentre(2, k);
        bool faces = true;
        for (int f = 0; f < 4; f++)
        {
            var at = PetalArt.PressPoint(pv, KbLayout.PetalChar(2, f, false, false), k);
            float wantX = (f == 1 ? 29 : f == 3 ? -29 : 0) * k, wantY = (f == 0 ? -29 : f == 2 ? 29 : 0) * k;
            if (Math.Abs(at.X - mid.X - wantX) > 0.01f || Math.Abs(at.Y - mid.Y - wantY) > 0.01f) faces = false;
        }
        Check("gpu kb: a typed letter blooms at its own spot in the picked petal", faces, null);
        var up = PetalArt.PressPoint(pv, KbLayout.PetalChar(2, 0, false, true), k);
        Check("gpu kb: ... whatever its case", Math.Abs(up.Y - (mid.Y - 29 * k)) < 0.01f && Math.Abs(up.X - mid.X) < 0.01f, up.ToString());
        var hubAt = PetalArt.PressPoint(pv, " ", k);
        var delAt = PetalArt.PressPoint(pv, null, k);
        var noneAt = PetalArt.PressPoint(new KbView { Petal = -1 }, "a", k);
        Check("gpu kb: space, delete and the hub's own keys bloom at the hub",
              hubAt == new PointF(PetalArt.CX * k, PetalArt.CY * k) && delAt == hubAt && noneAt == hubAt, hubAt + " " + delAt + " " + noneAt);
        Check("gpu kb: what a change of the echo typed",
              KeyboardOverlay.Typed("hel", "hell") == "l" && KeyboardOverlay.Typed("hello", "hell") == null && KeyboardOverlay.Typed("", "") == null
              && KeyboardOverlay.Typed("", "A") == "A" && KeyboardOverlay.Typed("abcd", "bcde") == "e", null);
        bool above = true, differ = false;
        double first = 0;
        for (int p = 0; p < 8; p++)
        {
            double a = PetalArt.LightFor(new KbView { Petal = p });
            if (Math.Sin(a) > -0.3) above = false;
            if (p == 0) first = a; else if (Math.Abs(a - first) > 0.2) differ = true;
        }
        Check("gpu kb: the light leans to the picked petal, never from below", above && differ, null);
        Check("gpu kb: no petal picked = the resting light", PetalArt.LightFor(new KbView { Petal = -1 }) == GpuFrame.RestLight, null);
        var s0 = PetalArt.PickSector(3, 0, k);
        var s1 = PetalArt.PickSector(3, 1, k);
        float mr = (PetalArt.Ri + PetalArt.Ro) / 2 * k;
        double a3 = (-90 + 3 * 45) * Math.PI / 180;
        // FocusMatrix: scaled 1.1 about the petal's middle, 4 px further out
        float midOut = (float)((s1.Cx - PetalArt.CX * k) * Math.Cos(a3) + (s1.Cy - PetalArt.CY * k) * Math.Sin(a3)) + mr * 1.1f;
        Check("gpu kb: the pick lens is the resting petal at rest, 1.1x and 4 px out when picked",
              s0.Cx == PetalArt.CX * k && s0.Hx == PetalArt.Ro * k && Math.Abs(s1.Hx - PetalArt.Ro * k * 1.1f) < 0.01f && Math.Abs(midOut - (mr + 4 * k)) < 0.05f,
              s0.Cx + " " + s0.Hx + " " + s1.Hx + " " + midOut);

        // frame contents (no GPU needed: the frame is plain numbers)
        using (var st = new KbGpu())
        {
            var pop = new float[8];
            pop[2] = 1;
            var fx = new PetalFx { Hub = 0 };
            st.Settle(pv);
            st.Update(pv, pop, PetalArt.W, PetalArt.H, 1f, fx, 1, 1);
            int n0 = st.Frame.Count, b0 = st.BaseDraws, l0 = st.LensDraws;
            Check("gpu kb: petals = disc, panels, field, 8 petals, hub well, 1 lens", n0 == 4 + 9 + 1, n0.ToString());
            for (int i = 0; i < 30; i++)
            {
                pop[2] = 1 - i / 30f; pop[3] = i / 30f;
                st.Update(new KbView { Petal = 3, Echo = "x" }, pop, PetalArt.W, PetalArt.H, 1f, fx, 1, 1);
            }
            Check("gpu kb: petals popping redraw no ink", st.BaseDraws == b0 && st.LensDraws == l0, (st.BaseDraws - b0) + " + " + (st.LensDraws - l0));
            st.Update(new KbView { Petal = 3, Echo = "xy" }, pop, PetalArt.W, PetalArt.H, 1f, fx, 1, 1);
            Check("gpu kb: a typed letter redraws the base ink once, not the lens ink", st.BaseDraws == b0 + 1 && st.LensDraws == l0, null);
            st.PressAt(new PointF(100, 120));
            st.Update(new KbView { Petal = 3, Echo = "xy" }, pop, PetalArt.W, PetalArt.H, 1f, fx, 1, 1);
            bool lit = st.Frame.BloomAmount > 0.5f && st.Frame.BloomX == 100 && st.Frame.BloomY == 120;
            bool moved = false;
            for (int i = 0; i < 80; i++) moved |= st.Step(new KbView { Petal = 3, Echo = "xy" }, 0.016f);
            st.Update(new KbView { Petal = 3, Echo = "xy" }, pop, PetalArt.W, PetalArt.H, 1f, fx, 1, 1);
            // (round 7: the held pick keeps jiggling, so Step keeps asking for frames; the press itself is over)
            Check("gpu kb: a press blooms at its point and fades out", lit && moved && st.Frame.BloomAmount == 0 && st.Press == 0,
                  lit + " " + st.Frame.BloomAmount);
            st.Update(new KbView { Petal = -1, Moving = true }, pop, PetalArt.W, PetalArt.H, 1f, new PetalFx(), 1, 1);
            Check("gpu kb: move mode asks for solid glass (the snapshot is stale)", st.Frame.Solid, null);
        }

        if (!GpuHost.Available) { Check("gpu kb: (GPU not available here: picture and overlay checks skipped)", true, null); return; }

        // ---------------------------------------------------------------- pictures
        // the same outline as the CPU keyboard (solid glass both: alpha is the shape)
        var pkv = new KbView { Petal = 1, Echo = "hello" };
        {
            Size ls = KeyboardOverlay.LogicalSize;
            var pop = new float[8];
            pop[pkv.Petal] = 1;
            using (var cpu = KeyboardOverlay.Render(pkv, pop, ls.Width, ls.Height, 1f, null))
            using (var gpu = KbGpu.Render(pkv, pop, ls.Width, ls.Height, 1f, null, null, 0, null))
            {
                if (gpu == null) Check("gpu kb: petals renders", false, GpuHost.Status);
                else
                {
                    int[] a = Glass.Pixels(cpu, PixelFormat.Format32bppPArgb), b = Glass.Pixels(gpu, PixelFormat.Format32bppPArgb);
                    int inter = 0, union = 0, white = 0;
                    for (int i = 0; i < a.Length; i++)
                    {
                        bool x = (a[i] >> 24 & 255) >= 250, y = (b[i] >> 24 & 255) >= 250;
                        if (x && y) inter++;
                        if (x || y) union++;
                        if (y && (b[i] & 0xFFFFFF) == 0xFFFFFF) white++;
                    }
                    double iou = union == 0 ? 0 : inter / (double)union;
                    Check("gpu kb: petals has the CPU keyboard's outline (IoU >= 0.985)", iou >= 0.985, iou.ToString("0.0000"));
                    Check("gpu kb: petals shows its letters", white > 300, white.ToString());
                    Check("gpu kb: petals leaves the corners clear", (b[0] >> 24 & 255) == 0 && (b[b.Length - 1] >> 24 & 255) == 0, null);
                }
            }
        }
        // aim -> the petal that lights is the one picked
        {
            int w = PetalArt.W, h = PetalArt.H;
            var back = new int[w * h];
            for (int i = 0; i < back.Length; i++) back[i] = unchecked((int)0xFF707478);
            bool right = true;
            string got = "";
            for (int p = 0; p < 8; p++)
            {
                var pop = new float[8];
                pop[p] = 1;
                using (var b = KbGpu.Render(new KbView { Petal = p }, pop, w, h, 1f, new PetalFx { Hub = 0 }, back, 0, null))
                {
                    int best = -1;
                    double bestL = -1;
                    for (int q = 0; q < 8; q++)
                    {
                        var m = PetalArt.PetalCentre(q, 1f);
                        double l = Lum(b, (int)m.X, (int)m.Y, 3);
                        if (l > bestL) { bestL = l; best = q; }
                    }
                    got += best;
                    if (best != p) right = false;
                }
            }
            Check("gpu kb: aiming at a petal lights that petal (all 8)", right, got);
            // press -> light at the letter
            var pv1 = new KbView { Petal = 1, Echo = "h" };
            var pp = new float[8];
            pp[1] = 1;
            string ch = KbLayout.PetalChar(1, 2, false, false);
            var at = PetalArt.PressPoint(pv1, ch, 1f);
            using (var calm = KbGpu.Render(pv1, pp, w, h, 1f, new PetalFx { Hub = 0 }, back, 0, null))
            using (var hit = KbGpu.Render(pv1, pp, w, h, 1f, new PetalFx { Hub = 0 }, back, 0.9f, ch))
            {
                // beside the glyph (the letter itself is white either way)
                double l0 = Lum(calm, (int)at.X + 14, (int)at.Y + 12, 2), l1 = Lum(hit, (int)at.X + 14, (int)at.Y + 12, 2);
                var far = PetalArt.PetalCentre(5, 1f);
                double f0 = Lum(calm, (int)far.X, (int)far.Y, 2), f1 = Lum(hit, (int)far.X, (int)far.Y, 2);
                Check("gpu kb: a press lights the glass at the letter, not across the disc", l1 > l0 + 12 && Math.Abs(f1 - f0) < 4, l0.ToString("0") + " -> " + l1.ToString("0") + ", far " + f0.ToString("0") + " -> " + f1.ToString("0"));
            }
            // opening: half way in, the glass is not all there yet
            using (var st = new KbGpu())
            {
                st.Settle(pv1);
                st.Update(pv1, pp, w, h, 1f, new PetalFx { Hub = 0 }, 0.5f, 0.5f);
                using (var half = GpuCanvas.Offscreen(w, h, back, Glass.Pixels(st.InkBase, PixelFormat.Format32bppPArgb), Glass.Pixels(st.InkLens, PixelFormat.Format32bppPArgb), st.LensAt, st.Frame))
                {
                    int ca = half.GetPixel((int)PetalArt.CX, (int)PetalArt.CY).A;
                    Check("gpu kb: half-way through the open the glass is half there", ca > 40 && ca < 215, ca.ToString());
                }
            }
        }

        // ---------------------------------------------------------------- the overlay's own path, never shown
        KeyboardOverlay.NoHintCount = true;
        int tex0;
        // the CPU picture above left its lens glass's backdrop in the Liquid engine's shared GPU cache;
        // hiding the keyboard frees that (ReleaseGlass), so free it first: only the overlay's own count
        PetalArt.ReleaseGlass();
        lock (GpuHost.Sync) tex0 = GpuHost.Ensure().TextureCount;
        using (var kb = new KeyboardOverlay())
        {
            {
                var v = pkv;
                Size ls = KeyboardOverlay.LogicalSize;
                kb.CostSetup(ls.Width, ls.Height, 1f, true);
                if (!kb.GpuActive) Check("gpu kb: petals overlay runs on the GPU", false, GpuHost.Status);
                else
                {
                    var back = new int[ls.Width * ls.Height];
                    for (int i = 0; i < back.Length; i++) back[i] = unchecked((int)0xFF506070);
                    kb.GpuBackdropForTest(back);
                    var pop = new float[8];
                    pop[v.Petal] = 1;
                    var fx = new PetalFx();
                    long shown = kb.GpuLink.Presented;
                    kb.CostFrame(v, pop, fx);
                    bool presented = WaitFor(delegate { return kb.GpuLink.Presented > shown; }, 3000);
                    using (var shot = kb.GpuLink.Snapshot())
                    {
                        bool ok = shot != null && shot.Width == ls.Width && shot.GetPixel(ls.Width / 2, (int)PetalArt.CY + 100).A == 255 && shot.GetPixel(1, 1).A == 0;
                        Check("gpu kb: petals opens on the GPU overlay (presented, right picture)", presented && ok && !kb.GpuLink.Failed, presented + " " + ok + " " + kb.GpuLink.Error);
                    }
                    kb.GoneForTest();
                }
            }
            // the same window falls back to the CPU drawing when its GPU link fails
            var fv = pkv;
            kb.CostSetup(PetalArt.W, PetalArt.H, 1f, true);
            bool was = kb.GpuActive;
            kb.GpuFailedForTest();
            var fpop = new float[8];
            fpop[1] = 1;
            kb.CostFrame(fv, fpop, new PetalFx());
            var cv = kb.LastCanvas;
            Check("gpu kb: a failed GPU link = the CPU keyboard on the same window", was && !kb.GpuActive && cv != null && cv.GetPixel((int)PetalArt.CX, (int)PetalArt.CY + 100).A == 255, was + " " + kb.GpuActive);
            kb.GoneForTest();
        }
        int tex1;
        lock (GpuHost.Sync) tex1 = GpuHost.Ensure().TextureCount;
        Check("gpu kb: opening and closing the keyboard leaves no texture behind", tex1 == tex0, tex0 + " -> " + tex1);
        // gpu = off / ForceCpu: the CPU keyboard, as before
        using (var kb = new KeyboardOverlay())
        {
            kb.ForceCpu = true;
            kb.CostSetup(PetalArt.W, PetalArt.H, 1f, true);
            var pop = new float[8];
            pop[1] = 1;
            kb.CostFrame(pkv, pop, new PetalFx());
            var cv = kb.LastCanvas;
            Check("gpu kb: without the GPU the CPU keyboard draws", !kb.GpuActive && cv != null && cv.GetPixel((int)PetalArt.CX, (int)PetalArt.CY + 100).A == 255, null);
            kb.GoneForTest();
        }
        KeyboardOverlay.NoHintCount = false;
    }

    // mean luminance of a (2r+1)^2 block
    static double Lum(Bitmap b, int x, int y, int r)
    {
        double sum = 0;
        int n = 0;
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                var c = b.GetPixel(Math.Max(0, Math.Min(b.Width - 1, x + dx)), Math.Max(0, Math.Min(b.Height - 1, y + dy)));
                sum += 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
                n++;
            }
        return sum / n;
    }
}
