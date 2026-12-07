// Octo - self-test checks for the GPU glass engine (src\Gpu): availability and fallback, static pieces
// against the software engine, the Frost setting, device loss, leaks, per-frame allocations, and a live
// overlay on a window that is never shown. On a PC without a hardware GPU the GPU-only checks pass as
// "fallback in use" (the software renderer is the product there).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

static partial class SelfTest
{
    /// A window like the overlays' (no redirection surface, click-through), never shown.
    sealed class GpuTestWindow : Form
    {
        public int Ticks, Failures;
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x08000000 | 0x80 | 0x20 | 0x00200000;     // LAYERED | NOACTIVATE | TOOLWINDOW | TRANSPARENT | NOREDIRECTIONBITMAP
                return cp;
            }
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == GpuOverlay.WM_TICK) Ticks++;
            else if (m.Msg == GpuOverlay.WM_FAILED) Failures++;
            base.WndProc(ref m);
        }
    }

    static Bitmap GpuTestPiece(GraphicsPath p, Bitmap under, int w, int h, LiquidOptions o)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b)) Glass.Liquid(g, p, under, 0.5f, 1f, o);
        return b;
    }

    static bool WaitFor(Func<bool> done, int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (done()) return true;
            Application.DoEvents();
            System.Threading.Thread.Sleep(2);
        }
        return done();
    }

    static partial void ChecksGpu()
    {
        int lv0 = (int)Math.Round(Glass.Level * 100), fr0 = Glass.FrostPct;
        bool gpu0 = GpuHost.Enabled;
        try
        {
            // ---- the Frost setting
            Check("frost: auto / blank / words = Auto", Glass.ParseFrost("auto") == -1 && Glass.ParseFrost("") == -1 && Glass.ParseFrost(null) == -1 && Glass.ParseFrost("Auto ") == -1, null);
            Check("frost: numbers 0..100, clamped", Glass.ParseFrost("0") == 0 && Glass.ParseFrost(" 55 ") == 55 && Glass.ParseFrost("100") == 100 && Glass.ParseFrost("250") == 100 && Glass.ParseFrost("-3") == 0, null);
            Check("frost: text round-trips", Glass.ParseFrost(Glass.FrostText(-1)) == -1 && Glass.ParseFrost(Glass.FrostText(0)) == 0 && Glass.ParseFrost(Glass.FrostText(55)) == 55 && Glass.ParseFrost(Glass.FrostText(100)) == 100, null);
            Glass.Configure(35, false, -1);
            float autoBlur = Glass.BlurScale;
            Check("frost: Auto follows the glass level", Math.Abs(Glass.Frost - 0.35f) < 1e-4, "frost " + Glass.Frost);
            int v = Glass.Version;
            Glass.Configure(35, false, 0);
            float sharp = Glass.BlurScale;
            Check("frost: a change bumps Version", Glass.Version != v && Glass.FrostPct == 0, null);
            Glass.Configure(35, false, 100);
            float heavy = Glass.BlurScale;
            Check("frost: 0 is sharper than Auto, 100 heavier", sharp < autoBlur && heavy > autoBlur, sharp + " " + autoBlur + " " + heavy);
            Check("frost: the tint does not move with frost", Math.Abs(Glass.Level - 0.35f) < 1e-4, null);
            Glass.Configure(35, false);
            Check("frost: Configure without frost keeps it", Glass.FrostPct == 100, null);
            Check("frost: GPU blur grows with frost", GpuShapeScene.BlurPx(0, 1) < 2.5f && GpuShapeScene.BlurPx(1, 1) > 15 && GpuShapeScene.BlurPx(0.5f, 1.5f) > GpuShapeScene.BlurPx(0.5f, 1f), null);
            Glass.Configure(35, false, -1);
            var dini = Ini.Parse(DefaultIni.Text);
            Check("defaults: frost = auto, gpu = on", Glass.ParseFrost(dini.Get("general", "frost", "x")) == -1 && dini.GetBool("general", "gpu", false), null);

            // ---- availability / fallback
            GpuHost.Configure(true);
            bool gpu = GpuHost.Available;
            Check("gpu: a device, or a stated reason for the software renderer", gpu || (GpuHost.Status != null && GpuHost.Status.Length > 5), GpuHost.Status);
            report.AppendLine("      (gpu: " + GpuHost.Status + ")");

            const int W = 260, H = 200;
            using (var bg = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bg))
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, W, H), Color.FromArgb(30, 60, 160), Color.FromArgb(250, 200, 90), 30f))
                {
                    g.FillRectangle(br, 0, 0, W, H);
                    g.FillEllipse(Brushes.White, 40, 30, 70, 70);
                }
                using (var src = GlassSource.FromImage(bg, new Rectangle(0, 0, W, H), 12f))
                using (var under = src.Under(new Rectangle(0, 0, W, H)))
                {
                    var shapes = new GraphicsPath[] { Glass.Squircle(new RectangleF(20, 20, 200, 150), 26), Glass.Capsule(new RectangleF(30, 60, 190, 44)), new GraphicsPath() };
                    shapes[2].AddEllipse(50, 20, 150, 150);
                    string[] names = { "squircle", "capsule", "disc" };
                    var lens = new LiquidOptions { TintScale = 0.12f, Magnify = 1.15f, Bezel = 22, Refract = 16 };
                    for (int i = 0; i < shapes.Length; i++)
                    {
                        GpuHost.Configure(false);
                        LiquidEngine.Clear();
                        int cpu0 = LiquidEngine.BuiltCpu, g0 = GpuGlass.Built;
                        using (var cpuImg = GpuTestPiece(shapes[i], under, W, H, i == 2 ? lens : null))
                        {
                            if (i == 0) Check("gpu = off: pieces come from the software engine", LiquidEngine.BuiltCpu == cpu0 + 1 && GpuGlass.Built == g0, null);
                            GpuHost.Configure(true);
                            LiquidEngine.Clear();
                            g0 = GpuGlass.Built;
                            using (var gpuImg = GpuTestPiece(shapes[i], under, W, H, i == 2 ? lens : null))
                            {
                                if (!gpu) { Check("gpu piece " + names[i] + ": software fallback draws it", Alpha(gpuImg, W / 2, H / 2) > 200, null); continue; }
                                Check("gpu piece " + names[i] + ": built on the GPU", GpuGlass.Built == g0 + 1, "built " + (GpuGlass.Built - g0));
                                int[] a = Glass.Pixels(cpuImg, PixelFormat.Format32bppPArgb), b = Glass.Pixels(gpuImg, PixelFormat.Format32bppPArgb);
                                long inter = 0, union = 0, maxDa = 0, dRgb = 0, n = 0;
                                for (int j = 0; j < a.Length; j++)
                                {
                                    int aa = (a[j] >> 24) & 255, ab = (b[j] >> 24) & 255;
                                    inter += Math.Min(aa, ab); union += Math.Max(aa, ab);
                                    maxDa = Math.Max(maxDa, Math.Abs(aa - ab));
                                    if (aa == 255 && ab == 255)
                                    {
                                        dRgb += Math.Abs(((a[j] >> 16) & 255) - ((b[j] >> 16) & 255)) + Math.Abs(((a[j] >> 8) & 255) - ((b[j] >> 8) & 255)) + Math.Abs((a[j] & 255) - (b[j] & 255));
                                        n += 3;
                                    }
                                }
                                double iou = union == 0 ? 0 : (double)inter / union, mean = n == 0 ? 999 : (double)dRgb / n;
                                Check("gpu piece " + names[i] + ": same shape as the software piece (IoU >= 0.98)", iou >= 0.98, "IoU " + iou.ToString("0.0000"));
                                Check("gpu piece " + names[i] + ": identical alpha", maxDa <= 1, "max alpha difference " + maxDa);
                                Check("gpu piece " + names[i] + ": the same glass, new light (mean colour within 24)", mean < 24, "mean abs difference " + mean.ToString("0.0"));
                            }
                        }
                    }
                    foreach (var p in shapes) p.Dispose();

                    if (gpu)
                    {
                        // ---- device loss: everything goes, nothing leaks, the next piece rebuilds on a new device
                        int gen = GpuHost.Generation;
                        GpuHost.SimulateLoss();
                        Check("gpu loss: no COM reference outlives the device", GpuHost.LastTeardownRefs == 0, "device refcount after teardown " + GpuHost.LastTeardownRefs);
                        LiquidEngine.Clear();
                        int g1 = GpuGlass.Built;
                        using (var p = Glass.Squircle(new RectangleF(20, 20, 200, 150), 26))
                        using (var img = GpuTestPiece(p, under, W, H, null))
                            Check("gpu loss: the next piece is built on a new device", GpuGlass.Built == g1 + 1 && GpuHost.Generation != gen && Alpha(img, W / 2, H / 2) == 255, "built " + (GpuGlass.Built - g1) + ", generation " + gen + " -> " + GpuHost.Generation);
                    }
                    LiquidEngine.Release(under);
                }

                if (gpu)
                {
                    // ---- the live-overlay shader, offscreen
                    var frame = Preview.GpuDemoFrame(1f, 760, 370, 0);
                    using (var big = new Bitmap(760, 370, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(big)) g.Clear(Color.FromArgb(60, 90, 160));
                        int[] bpx = Glass.Pixels(big, PixelFormat.Format32bppArgb);
                        using (var img = GpuCanvas.Offscreen(760, 370, bpx, null, null, frame))
                        {
                            Check("gpu scene: draws offscreen", img != null, GpuHost.Status);
                            if (img != null)
                            {
                                Check("gpu scene: glass is opaque inside a shape, clear far outside", Alpha(img, 150, 95) == 255 && Alpha(img, 745, 360) == 0, Alpha(img, 150, 95) + " / " + Alpha(img, 745, 360));
                                Check("gpu scene: a soft shadow under the glass", Alpha(img, 150, 166) > 8 && Alpha(img, 150, 166) < 200, "alpha below the card " + Alpha(img, 150, 166));
                                Check("gpu scene: sector, ring and lens are drawn", Alpha(img, 590, 62) == 255 && Alpha(img, 360, 203) == 255 && Alpha(img, 360, 250) < 255 && Alpha(img, 470, 290) == 255,
                                      Alpha(img, 590, 62) + " " + Alpha(img, 360, 203) + " " + Alpha(img, 360, 250) + " " + Alpha(img, 470, 290));
                            }
                        }
                        var half = Preview.GpuDemoFrame(1f, 760, 370, 0.5f);
                        using (var img = GpuCanvas.Offscreen(760, 370, bpx, null, null, half))
                            Check("gpu scene: opening = fading in", img != null && Alpha(img, 150, 95) > 90 && Alpha(img, 150, 95) < 170, img == null ? "null" : "alpha " + Alpha(img, 150, 95));
                        using (var img = GpuCanvas.Offscreen(760, 370, null, null, null, frame))
                            Check("gpu scene: no backdrop = solid glass, still drawn", img != null && Alpha(img, 150, 95) == 255, null);

                        // ---- 300 frames: no managed allocation on the frame path (fill, hand over, draw)
                        lock (GpuHost.Sync)
                        {
                            var d = GpuHost.Ensure();
                            var cv = new GpuCanvas();
                            cv.Size(d, 760, 370);
                            cv.SetBackdrop(bpx);
                            var target = d.Target(760, 370);
                            var f = new GpuFrame();
                            var live = new GpuFrame();
                            for (int i = 0; i < 5; i++) { GpuFill(f, i); f.CopyTo(live); cv.Render(live, target, i); }      // warm: JIT, first-use buffers
                            d.Flush();
                            int tex = d.TextureCount;
                            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                            int c0 = GC.CollectionCount(0);
                            long m0 = GC.GetTotalMemory(false);
                            for (int i = 0; i < 300; i++) { GpuFill(f, i); f.CopyTo(live); cv.Render(live, target, i * 0.016f); }
                            long grew = GC.GetTotalMemory(false) - m0;
                            int c1 = GC.CollectionCount(0);
                            d.Flush();
                            Check("gpu frames: 300 frames allocate nothing", c1 == c0 && grew < 16384, "gen0 collections " + (c1 - c0) + ", heap grew " + grew + " bytes");
                            Check("gpu frames: no texture is made per frame", d.TextureCount == tex, tex + " -> " + d.TextureCount);
                            d.Unbind();
                            d.Free(target);
                            cv.Free();
                        }
                    }

                    // ---- a live overlay on a window that is never shown: swap chain, composition target, ticks
                    int texBefore;
                    lock (GpuHost.Sync) texBefore = GpuHost.Ensure().TextureCount;
                    using (var win = new GpuTestWindow())
                    {
                        win.StartPosition = FormStartPosition.Manual;
                        win.Bounds = new Rectangle(-32000, -32000, 320, 200);
                        IntPtr hwnd = win.Handle;                    // created, not shown
                        var ov = new GpuOverlay(hwnd, "selftest");
                        var f = new GpuFrame();
                        GpuFill(f, 0);
                        f.Animating = true;
                        var bd = new int[320 * 200];
                        for (int i = 0; i < bd.Length; i++) bd[i] = unchecked((int)0xFF2A4C9A);
                        ov.Show(320, 200);
                        ov.SetBackdrop(bd);
                        ov.Submit(f);
                        bool shown = WaitFor(delegate { return ov.Presented >= 1 || ov.Failed; }, 3000);
                        Check("gpu overlay: presents through DirectComposition on its own window", shown && !ov.Failed && ov.Presented >= 1, ov.Failed ? ov.Error : "presented " + ov.Presented);
                        bool ticked = WaitFor(delegate { return win.Ticks >= 1; }, 1500);
                        Check("gpu overlay: asks for the next frame while animating", ticked, "ticks " + win.Ticks);
                        long p0 = ov.Presented;
                        for (int i = 1; i <= 5; i++) { GpuFill(f, i); f.Animating = i < 5; ov.Submit(f); WaitFor(delegate { return ov.Presented >= p0 + i; }, 500); }
                        Check("gpu overlay: one frame per submit", ov.Presented == p0 + 5, "presented " + (ov.Presented - p0) + " of 5");
                        System.Threading.Thread.Sleep(120);
                        long idle = ov.Presented;
                        System.Threading.Thread.Sleep(250);
                        Check("gpu overlay: idle = no frames", ov.Presented == idle, "presented " + (ov.Presented - idle) + " while idle");
                        using (var snap = ov.Snapshot())
                            Check("gpu overlay: snapshot of the current frame", snap != null && snap.Width == 320 && Alpha(snap, 100, 60) == 255, snap == null ? "null" : "alpha " + Alpha(snap, 100, 60));
                        // resize, then a device loss while it is live
                        ov.Show(400, 240);
                        ov.SetBackdrop(new int[400 * 240]);
                        long p1 = ov.Presented;
                        ov.Submit(f);
                        Check("gpu overlay: resizes", WaitFor(delegate { return ov.Presented > p1; }, 1500) && !ov.Failed, ov.Error);
                        GpuHost.SimulateLoss();
                        Check("gpu overlay: device loss releases everything", GpuHost.LastTeardownRefs == 0, "refcount " + GpuHost.LastTeardownRefs);
                        long p2 = ov.Presented;
                        ov.Submit(f);
                        Check("gpu overlay: draws again on the new device", WaitFor(delegate { return ov.Presented > p2; }, 3000) && !ov.Failed, ov.Failed ? ov.Error : "no frame");
                        ov.Hide();
                        System.Threading.Thread.Sleep(80);
                        ov.Dispose();
                        Check("gpu overlay: never failed over to software", win.Failures == 0 && !ov.Failed, ov.Error);
                    }
                    int texAfter;
                    lock (GpuHost.Sync) texAfter = GpuHost.Ensure().TextureCount;
                    Check("gpu overlay: open / close leaves no texture behind", texAfter <= texBefore, texBefore + " -> " + texAfter);
                    GpuHost.SimulateLoss();
                    Check("gpu: clean teardown after everything", GpuHost.LastTeardownRefs == 0, "refcount " + GpuHost.LastTeardownRefs);
                }
            }
        }
        finally
        {
            GpuHost.Configure(gpu0);
            Glass.Configure(lv0, false, fr0);
            LiquidEngine.Clear();
        }
    }

    // a few shapes that move with i (what an overlay does each tick)
    static void GpuFill(GpuFrame f, int i)
    {
        f.Clear();
        f.Base(GpuShape.Squircled(new RectangleF(20 + i % 7, 20, 200, 110), 22).Glass(14, 10));
        f.Base(GpuShape.Capsule(new RectangleF(20, 140, 200, 40)).Glass(14, 10));
        var key = GpuShape.Rounded(new RectangleF(40, 40, 44, 44), 10).Glass(5, 3);
        key.Strength = 0.1f;
        f.Fill(key);
        var lens = GpuShape.Circle(240 + i % 5, 100, 30).Glass(12, 10);
        lens.Magnify = 1.15f;
        f.Lens(lens);
        f.LightAngle = -0.6f + i * 0.01f;
    }

    static int Alpha(Bitmap b, int x, int y) { return b.GetPixel(x, y).A; }
}
