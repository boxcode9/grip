// Grip self-test - the short-lived overlays on the GPU (C3): quick menu, status capsule (popup and
// tray card), pointer ring. Frame contents, offscreen pictures against the CPU overlays' outlines, and
// each overlay's own show / step / hide path on a window that is never shown.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

static partial class SelfTest
{
    static partial void ChecksGpuOverlays()
    {
        string[] labels = { "Screenshot", "Record clip", "Lossless Scaling", "Mute mics", "Close window", "Show desktop", "Switch window", "Couch mode" };
        int S = (int)QuickMenuOverlay.Logical;
        float c = S / 2f;

        // ---------------------------------------------------------------- frames (plain numbers, no GPU)
        var f = new GpuFrame();
        var none = new QuickView { Sel = -1 };
        var aimed = new QuickView { Sel = 2 };
        for (int i = 0; i < 8; i++) { none.Labels[i] = labels[i]; aimed.Labels[i] = labels[i]; }
        var m = new QuickMotion();
        QuickMenuOverlay.GpuShapes(f, none, m, S, 1f);
        int n0 = f.Count;
        m.Pop[2] = 1; m.Lens = 1; m.Angle = QuickMenuOverlay.SlotAngle(2);
        QuickMenuOverlay.GpuShapes(f, aimed, m, S, 1f);
        int n1 = f.Count;
        m.Trail = 0.3f;
        QuickMenuOverlay.GpuShapes(f, aimed, m, S, 1f);
        Check("gpu quick: disc + well; a lens when aimed; a tail while it glides", n0 == 2 && n1 == 3 && f.Count == 4, n0 + " " + n1 + " " + f.Count);
        m.Trail = 0;
        using (var fx = new QuickFx { NoGlass = true })
        using (var q = new QuickGpu())
        {
            q.Update(aimed, m, S, 1f, fx, 1);
            int b0 = q.BaseDraws, l0 = q.LensDraws;
            for (int i = 0; i < 20; i++) { m.Angle += 0.02f; m.Trail = 0.2f; q.Update(aimed, m, S, 1f, fx, 1); }
            Check("gpu quick: the lens gliding redraws no ink, and builds no CPU glass", q.BaseDraws == b0 && q.LensDraws == l0 && fx.Chrome == null && fx.Lens[2] == null, (q.BaseDraws - b0) + " " + (q.LensDraws - l0));
            var other = new QuickView { Sel = 5 };
            for (int i = 0; i < 8; i++) other.Labels[i] = labels[i];
            m.Pop[2] = 0; m.Pop[5] = 1;
            q.Update(other, m, S, 1f, fx, 1);
            Check("gpu quick: a new pick redraws the base ink once, never the lens ink", q.BaseDraws == b0 + 1 && q.LensDraws == l0, null);
            var renamed = new QuickView { Sel = 5 };
            for (int i = 0; i < 8; i++) renamed.Labels[i] = i == 1 ? "Save replay" : labels[i];
            q.Update(renamed, m, S, 1f, fx, 1);
            Check("gpu quick: a renamed slot redraws both ink layers", q.BaseDraws == b0 + 2 && q.LensDraws == l0 + 1, (q.BaseDraws - b0) + " " + (q.LensDraws - l0));
            Check("gpu quick: the light leans to the aimed slot, from above", Math.Sin(q.Frame.LightAngle) < -0.3 && q.Frame.LightAngle != GpuFrame.RestLight, q.Frame.LightAngle.ToString());
        }
        var rf = new GpuFrame();
        PointerRing.GpuShapes(rf, 220, 0.5f, 1f);
        Check("gpu ring: one annulus, its opacity the pulse's", rf.Count == 1 && Math.Abs(rf.Opacity - PointerRing.Alpha(0.5f)) < 1e-5, rf.Count + " " + rf.Opacity);
        var card = Osd.Content("Couch mode on", "Playnite Fullscreen", Color.FromArgb(52, 199, 89), null);
        SizeF cap = HudArt.Measure(card, 1f, 560);
        Size ws = HudArt.WindowSize(cap, 1f);
        RectangleF capIn = HudArt.CapsuleIn(cap, 1f);
        var hf = new GpuFrame();
        HudArt.GpuShapes(hf, capIn, 1f);
        Check("gpu hud: a capsule and its chip", hf.Count == 2 && hf.InkBase && !hf.InkLens, hf.Count.ToString());
        using (var ink = new Bitmap(ws.Width, ws.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(ink)) { g.Clear(Color.Transparent); HudArt.Draw(g, card, capIn, null, 0.35f, 1f, false); }
            // right end of the capsule: glass on the CPU card, nothing in the ink
            int ex = (int)(capIn.Right - 8), ey = (int)(capIn.Y + capIn.Height / 2);
            int tx = (int)(capIn.X + capIn.Height + 14), white = 0;
            for (int x = tx; x < tx + 120; x++) for (int y = (int)capIn.Y + 6; y < (int)capIn.Bottom - 6; y++) if (ink.GetPixel(x, y).A > 200) white++;
            Check("gpu hud: the ink is the content alone (no glass, no chip)", ink.GetPixel(ex, ey).A == 0 && ink.GetPixel((int)capIn.X + 3, ey).A == 0 && white > 60, white.ToString());
        }

        if (!GpuHost.Available) { Check("gpu overlays: (GPU not available here: picture and overlay checks skipped)", true, null); return; }

        // ---------------------------------------------------------------- pictures
        var grey = new int[S * S];
        for (int i = 0; i < grey.Length; i++) grey[i] = unchecked((int)0xFF707478);
        m = new QuickMotion();
        using (var cpu = QuickMenuOverlay.Render(none, new float[8], S, 1f))
        using (var gpu = QuickMenuOverlay.RenderGpu(none, m, S, 1f, null, 1))
        {
            double iou = SolidIoU(cpu, gpu);
            Check("gpu quick: the CPU menu's outline (IoU >= 0.985)", iou >= 0.985, iou.ToString("0.0000"));
        }
        {
            bool right = true;
            string got = "";
            using (var empty = QuickMenuOverlay.RenderGpu(none, m, S, 1f, grey, 1))
                for (int p = 0; p < 8; p++)
                {
                    var v = new QuickView { Sel = p };
                    for (int i = 0; i < 8; i++) v.Labels[i] = labels[i];
                    var mm = new QuickMotion();
                    mm.Pop[p] = 1; mm.Lens = 1; mm.Angle = QuickMenuOverlay.SlotAngle(p);
                    using (var b = QuickMenuOverlay.RenderGpu(v, mm, S, 1f, grey, 1))
                    {
                        int best = -1;
                        double bestD = -1;
                        for (int s = 0; s < 8; s++)
                        {
                            // beside the label, inside where the lens would be
                            int x = (int)(c + Math.Cos(QuickMenuOverlay.SlotAngle(s)) * QuickMenuOverlay.SlotR), y = (int)(c + Math.Sin(QuickMenuOverlay.SlotAngle(s)) * QuickMenuOverlay.SlotR) - 34;
                            double d = Lum(b, x, y, 3) - Lum(empty, x, y, 3);
                            if (d > bestD) { bestD = d; best = s; }
                        }
                        got += best;
                        if (best != p || bestD < 6) right = false;
                    }
                }
            Check("gpu quick: aiming at a slot puts the lens on that slot (all 8)", right, got);
        }
        using (var half = QuickMenuOverlay.RenderGpu(none, new QuickMotion { Scale = 0.94f }, S, 1f, grey, 0.5f))
        {
            int a = half.GetPixel(S / 2, S / 2 + 150).A, edge = half.GetPixel(S / 2, (int)(c + QuickMenuOverlay.DiscR - 3)).A;
            Check("gpu quick: opening = half there and a little smaller", a > 40 && a < 215 && edge < 30, a + " " + edge);
        }
        var bw = new int[ws.Width * ws.Height];
        for (int i = 0; i < bw.Length; i++) bw[i] = unchecked((int)0xFF707478);
        using (var cpu = HudArt.Render(card, cap, 1f, (Bitmap)null, 0.35f))
        using (var gpu = HudArt.RenderGpu(card, cap, 1f, null, 1, 1))
        {
            double iou = SolidIoU(cpu, gpu);
            Check("gpu hud: the CPU capsule's outline (IoU >= 0.97)", iou >= 0.97, iou.ToString("0.0000"));
        }
        using (var gpu = HudArt.RenderGpu(card, cap, 1f, bw, 1, 1))
        {
            int white = 0;
            for (int x = 0; x < gpu.Width; x++) for (int y = 0; y < gpu.Height; y++) { var px = gpu.GetPixel(x, y); if (px.A == 255 && px.R > 240 && px.G > 240 && px.B > 240) white++; }
            Check("gpu hud: its title is on the glass", white > 60, white.ToString());
        }
        using (var ring = PointerRing.RenderGpu(220, 0.5f, 1f, null))
        {
            float r = PointerRing.Radius(0.5f);
            Check("gpu ring: glass on the band, clear inside and outside", ring.GetPixel(110 + (int)r, 110).A > 200 && ring.GetPixel(110, 110).A < 40 && ring.GetPixel(4, 4).A == 0,
                  ring.GetPixel(110 + (int)r, 110).A + " " + ring.GetPixel(110, 110).A);
        }

        // ---------------------------------------------------------------- the overlays' own paths, never shown
        int tex0;
        lock (GpuHost.Sync) tex0 = GpuHost.Ensure().TextureCount;
        using (var qm = new QuickMenuOverlay())
        {
            qm.TestHidden = true;
            qm.Target = aimed;
            qm.ShowAt();
            bool active = qm.GpuActive;
            if (active)
            {
                qm.GpuLink.SetBackdrop(new int[qm.Width * qm.Height]);
                long shown = qm.GpuLink.Presented;
                for (int i = 0; i < 40; i++) { qm.StepForTest(); System.Threading.Thread.Sleep(8); }     // through the open (fade + spring)
                bool presented = WaitFor(delegate { return qm.GpuLink.Presented > shown; }, 3000);
                using (var shot = qm.GpuLink.Snapshot())
                    Check("gpu quick: the menu runs on its GPU window (presented, right picture)",
                          presented && shot != null && shot.Width == qm.Width && shot.GetPixel(qm.Width / 2, qm.Height / 2).A > 200 && shot.GetPixel(1, 1).A == 0 && !qm.GpuLink.Failed,
                          presented + " " + qm.GpuLink.Error + " " + (shot == null ? "null" : shot.Width + "/" + qm.Width + " a " + shot.GetPixel(qm.Width / 2, qm.Height / 2).A + " " + shot.GetPixel(1, 1).A + " op " + qm.GpuState.Frame.Opacity));
                qm.Target = new QuickView { Sel = 4, Labels = aimed.Labels };
                for (int i = 0; i < 3; i++) qm.StepForTest();
                // round 7: the GPU menu is beads (the pick is in their motion, its pictures are sprites)
                Check("gpu quick: a new pick reaches the GPU frame (beads)", qm.BeadState.Sel == 4 && qm.GpuState.Frame.NBase >= 1 && qm.GpuState.Frame.NSprites >= 1,
                      qm.BeadState.Sel + " " + qm.GpuState.Frame.NBase + " " + qm.GpuState.Frame.NSprites);
            }
            else Check("gpu quick: the menu runs on its GPU window", false, GpuHost.Status);
            qm.HideNow();
        }
        using (var qm = new QuickMenuOverlay())
        {
            qm.TestHidden = true;
            qm.ForceCpu = true;
            qm.Target = aimed;
            qm.ShowAt();
            qm.StepForTest();
            Check("gpu quick: without the GPU the CPU menu draws", !qm.GpuActive && qm.GpuState.BaseDraws == 0, null);
            qm.HideNow();
        }
        using (var osd = new Osd())
        {
            osd.TestHidden = true;
            // Keep the fixture alive beyond the bounded appearance wait. A 400 ms lifetime and
            // 40 sleeps sampled a moving drop (or its dismissal), not the resting capsule.
            osd.Flash("Couch mode on", "Playnite Fullscreen", Color.FromArgb(52, 199, 89), 5000);
            if (osd.GpuActive)
            {
                long shown = osd.GpuLink.Presented;
                osd.StepForTest();
                bool presented = WaitFor(delegate { return osd.GpuLink.Presented > shown; }, 3000);
                bool settled = WaitFor(delegate
                {
                    osd.StepForTest();
                    return !osd.GpuLink.Playing && !osd.DroppingForTest && !osd.LeavingForTest && osd.UpForTest &&
                           Math.Abs(osd.MorphWidthForTest-osd.CapForTest.Width)<0.5f;
                },3000);
                Check("gpu hud: sample only after appearance completes", settled, "playing="+osd.GpuLink.Playing+" dropping="+osd.DroppingForTest);
                Point probe = HudFixtureProbe(osd.CapForTest,osd.ScaleForTest,osd.RowsForTest);
                using (var shot = osd.GpuLink.Snapshot())
                {
                    var actual = HudArt.DropCapsule(osd.CapForTest,osd.ScaleForTest,osd.RowsForTest);
                    Note("HUD DPI context: scale="+osd.ScaleForTest+" rows="+osd.RowsForTest+" rest="+actual+" probe="+probe+" playing="+osd.GpuLink.Playing+" expected-probe-alpha="+(shot==null?-1:shot.GetPixel((int)(actual.X+actual.Width/2),(int)Math.Round(actual.Top+6*osd.ScaleForTest)).A));
                    Check("gpu hud: the popup runs on its GPU window (presented, right picture)",
                          presented && settled && shot != null && shot.GetPixel(probe.X, probe.Y).A > 200 && shot.GetPixel(1, 1).A < 8 && !osd.GpuLink.Failed,
                          presented + " " + osd.GpuLink.Error + " " + (shot == null ? "null" : shot.Width + "x" + shot.Height + " probe " + probe + " a " + shot.GetPixel(probe.X,probe.Y).A + " " + shot.GetPixel(1, 1).A));
                }
            }
            else Check("gpu hud: the popup runs on its GPU window", false, GpuHost.Status);
            osd.HideNow();
        }
        using (var osd = new Osd())
        {
            osd.TestHidden = true;
            osd.ForceCpu = true;
            osd.Flash("Couch mode on", "Playnite Fullscreen", Color.FromArgb(52, 199, 89), 400);
            Check("gpu hud: without the GPU the CPU card draws", !osd.GpuActive, null);
            osd.HideNow();
        }
        using (var ring = new PointerRing())
        {
            ring.TestHidden = true;
            ring.Flash();
            if (ring.GpuActive)
            {
                long shown = ring.GpuLink.Presented;
                ring.FrameForTest();
                bool presented = WaitFor(delegate { return ring.GpuLink.Presented > shown + 2; }, 3000);     // it keeps animating by itself (WM_TICK)
                Check("gpu ring: the pulse runs on its GPU window at the compositor's rate", presented && !ring.GpuLink.Failed, presented + " " + ring.GpuLink.Error);
            }
            else Check("gpu ring: the pulse runs on its GPU window", false, GpuHost.Status);
        }
        int tex1;
        lock (GpuHost.Sync) tex1 = GpuHost.Ensure().TextureCount;
        Check("gpu overlays: showing and hiding each leaves no texture behind", tex1 == tex0, tex0 + " -> " + tex1);
    }

    // IoU of the fully opaque parts (the glass bodies) of two pictures of the same size
    static double SolidIoU(Bitmap x, Bitmap y)
    {
        if (x == null || y == null || x.Width != y.Width || x.Height != y.Height) return 0;
        int[] a = Glass.Pixels(x, PixelFormat.Format32bppPArgb), b = Glass.Pixels(y, PixelFormat.Format32bppPArgb);
        int inter = 0, union = 0;
        for (int i = 0; i < a.Length; i++)
        {
            bool p = (a[i] >> 24 & 255) >= 250, q = (b[i] >> 24 & 255) >= 250;
            if (p && q) inter++;
            if (p || q) union++;
        }
        return union == 0 ? 0 : inter / (double)union;
    }
}
