// Octo - "--render" / "--gpurender": the GPU glass engine on its own (src\Gpu).
//   gpu-vs-cpu-<level>.png   the same static pieces from the software engine (left) and the GPU (right)
//   gpu-shapes-<level>.png   the live-overlay shader: every shape kind, resting vs active light, fills,
//                            a lens, a press bloom, a lifted shape - at glass 0 / 35 / 100
//   gpu-shapes-frost-*.png   glass 35 with the Frost slider at 0 and 100
//   gpu-timing.txt           build cost of a menu-sized piece on both engines, GPU time of a live frame
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

static partial class Preview
{
    public static int RenderGpuOnly(string outDir) { return RenderGpuOnly(outDir, null); }

    /// only = "drop": just the popup's drop strips (PreviewGpuOverlays.GpuHudDrops), at glass 35.
    public static int RenderGpuOnly(string outDir, string only)
    {
        Directory.CreateDirectory(outDir);
        if (only == "drop")
        {
            if (!GpuHost.Available) return 1;
            int lv0 = (int)Math.Round(Glass.Level * 100), fr0 = Glass.FrostPct;
            try { Glass.Configure(35, false, -1); GpuHudDrops(outDir); }
            catch (Exception ex) { Log.Write("app", "drop previews failed: " + ex); return 1; }
            finally { Glass.Configure(lv0, false, fr0); }
            return 0;
        }
        RenderGpu(outDir);
        return 0;
    }

    /// --uirender: the tray menu and the Settings window only.
    public static int RenderUiOnly(string outDir)
    {
        Directory.CreateDirectory(outDir);
        bool gpu = GpuHost.Available;          // tools wait for the shaders, so the pictures do not depend on timing
        File.WriteAllText(Path.Combine(outDir, "ui-render-engine.txt"), "GPU: " + (gpu ? GpuHost.Status : "not available (" + GpuHost.Status + ")"));
        RenderMenus(outDir);
        RenderSettings(outDir);
        // the glass logo at the sizes a window icon uses, on dark and on light
        try
        {
            int[] sizes = { 256, 64, 48, 32, 24 };
            using (var sheet = new Bitmap(2 * 470, 300, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(sheet))
            {
                for (int half = 0; half < 2; half++)
                {
                    using (var b = new SolidBrush(half == 0 ? Color.FromArgb(28, 30, 38) : Color.FromArgb(238, 238, 242))) g.FillRectangle(b, half * 470, 0, 470, 300);
                    int x = half * 470 + 16;
                    foreach (int sz in sizes)
                        using (var pic = GripLogo.At(sz)) { g.DrawImageUnscaled(pic, x, 22); x += sz + 14; }
                }
                sheet.Save(Path.Combine(outDir, "logo-grip.png"), ImageFormat.Png);
            }
        }
        catch (Exception ex) { Log.Write("app", "logo preview failed: " + ex.Message); }
        return 0;
    }

    static void RenderGpu(string outDir)
    {
        int lv0 = (int)Math.Round(Glass.Level * 100), fr0 = Glass.FrostPct;
        bool gpu0 = GpuHost.Enabled;
        var sb = new StringBuilder();
        try
        {
            GpuHost.Configure(true);
            sb.AppendLine("GPU: " + (GpuHost.Available ? GpuHost.Status : "not available (" + GpuHost.Status + ")"));
            foreach (int lv in new[] { 0, 35, 100 })
            {
                Glass.Configure(lv, false, -1);
                GpuVsCpu(outDir, "gpu-vs-cpu-" + lv, 1f);
                foreach (float k in new[] { 1f, 1.5f })
                    using (var b = GpuShapesDemo(k, 0)) if (b != null) b.Save(Path.Combine(outDir, "gpu-shapes-" + lv + (k == 1f ? "" : "-150") + ".png"), ImageFormat.Png);
            }
            Glass.Configure(35, false, 0);
            using (var b = GpuShapesDemo(1f, 0)) if (b != null) b.Save(Path.Combine(outDir, "gpu-shapes-frost-0.png"), ImageFormat.Png);
            Glass.Configure(35, false, 100);
            using (var b = GpuShapesDemo(1f, 0)) if (b != null) b.Save(Path.Combine(outDir, "gpu-shapes-frost-100.png"), ImageFormat.Png);
            Glass.Configure(35, false, -1);
            using (var b = GpuShapesDemo(1f, 0.5f)) if (b != null) b.Save(Path.Combine(outDir, "gpu-shapes-opening.png"), ImageFormat.Png);
            sb.Append(GpuTiming());
            RenderGpuKeyboards(outDir);
            RenderGpuOverlays(outDir);
            RenderGpuPour(outDir);
        }
        catch (Exception ex) { sb.AppendLine("FAILED: " + ex); }
        finally
        {
            GpuHost.Configure(gpu0);
            Glass.Configure(lv0, false, fr0);
        }
        File.WriteAllText(Path.Combine(outDir, "gpu-timing.txt"), sb.ToString());
    }

    // the same pieces twice: software engine | GPU
    static void GpuVsCpu(string outDir, string name, float k)
    {
        int w = (int)(720 * k), h = (int)(300 * k);
        using (var bg = GlassBackdrop(w, h, k))
        using (var src = GlassSource.FromImage(bg, new Rectangle(0, 0, w, h), 18f * k))
        using (var under = src.Under(new Rectangle(0, 0, w, h)))
        using (var both = new Bitmap(w * 2 + 8, h, PixelFormat.Format32bppArgb))
        {
            using (var g2 = Graphics.FromImage(both))
            {
                g2.Clear(Color.Black);
                for (int side = 0; side < 2; side++)
                {
                    GpuHost.Configure(side == 1);
                    LiquidEngine.Clear();
                    using (var outImg = (Bitmap)bg.Clone())
                    {
                        using (var g = Graphics.FromImage(outImg))
                        {
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            var card = new RectangleF(40 * k, 40 * k, 300 * k, 140 * k);
                            var pill = new RectangleF(40 * k, 206 * k, 300 * k, 54 * k);
                            var lens = new RectangleF(390 * k, 60 * k, 180 * k, 180 * k);
                            var knob = new RectangleF(606 * k, 110 * k, 80 * k, 50 * k);
                            using (var p = Glass.Squircle(card, 26 * k))
                            {
                                using (var s = Glass.Shadow(p, 12 * k)) s.Draw(g, 0, 8 * k, 0.25f);
                                Glass.Liquid(g, p, under, src.Lum(card), k);
                            }
                            using (var p = Glass.Capsule(pill)) Glass.Liquid(g, p, under, src.Lum(pill), k);
                            using (var p = new GraphicsPath())
                            {
                                p.AddEllipse(lens);
                                Glass.Liquid(g, p, under, src.Lum(lens), k, new LiquidOptions { TintScale = 0.12f, Magnify = 1.15f, Bezel = 22, Refract = 16 });
                            }
                            using (var p = Glass.Capsule(knob)) Glass.Liquid(g, p, under, src.Lum(knob), k, new LiquidOptions { TintScale = 0.2f, Bezel = 12, Refract = 9 });
                            using (var f = Fonts.UiPt(15f * k * 0.75f, 600))
                            {
                                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                                g.DrawString(side == 0 ? "Software" : "GPU", f, Brushes.White, card.X + 24 * k, card.Y + 40 * k);
                                g.DrawString("Settings", f, Brushes.White, pill.X + 24 * k, pill.Y + 15 * k);
                            }
                        }
                        g2.DrawImage(outImg, side * (w + 8), 0, w, h);
                    }
                }
            }
            GpuHost.Configure(true);
            LiquidEngine.Clear();
            both.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    /// A frame with one of everything the shapes shader does.
    internal static GpuFrame GpuDemoFrame(float k, int w, int h, float opening)
    {
        var f = new GpuFrame();
        f.K = k;
        float m = opening > 0 ? opening : 1;
        f.Materialise = m; f.Opacity = m; f.Scale = 0.96f + 0.04f * m; f.AnchorX = w / 2f; f.AnchorY = h / 2f;
        f.LightAngle = -0.6f;                               // the active light: from the top-right
        f.LightIntensity = 1.2f;
        // a card, a capsule, a disc, a ring
        f.Base(GpuShape.Squircled(new RectangleF(30 * k, 30 * k, 250 * k, 130 * k), 26 * k).Glass(14 * k, 10 * k));
        f.Base(GpuShape.Capsule(new RectangleF(30 * k, 184 * k, 250 * k, 50 * k)).Glass(14 * k, 10 * k));
        f.Base(GpuShape.Circle(360 * k, 96 * k, 62 * k).Glass(20 * k, 14 * k));
        f.Base(GpuShape.RingOf(360 * k, 250 * k, 60 * k, 34 * k).Glass(10 * k, 8 * k));
        // four petals: the top one lit by the active light and lifted, two fused, one alone
        for (int i = 0; i < 4; i++)
        {
            var s = GpuShape.SectorOf(590 * k, 150 * k, 128 * k, 48 * k, 10 * k, -Math.PI / 2 + i * Math.PI / 4 * 1.0, Math.PI / 8, 3 * k).Glass(14 * k, 10 * k);
            if (i == 0) { s.Role = 1; s.Lift = 1; }
            if (i == 1 || i == 2) s.Merge = 30 * k;
            f.Base(s);
        }
        // a board with key caps (fills), one coloured, and a lens over the middle key
        f.Base(GpuShape.Squircled(new RectangleF(30 * k, 262 * k, 250 * k, 78 * k), 20 * k).Glass(14 * k, 10 * k));
        for (int i = 0; i < 4; i++)
        {
            var key = GpuShape.Rounded(new RectangleF((44 + i * 58) * k, 276 * k, 50 * k, 50 * k), 12 * k).Glass(5 * k, 3 * k);
            key.Strength = 0.10f;
            if (i == 3) key = key.Tinted(Color.FromArgb(10, 132, 255), 0.85f);
            f.Fill(key);
        }
        var lens = GpuShape.Rounded(new RectangleF((44 + 58 - 5) * k, (276 - 5) * k, 60 * k, 60 * k), 15 * k).Glass(11 * k, 8 * k);
        lens.Magnify = 1.12f; lens.InkMagnify = 1.15f; lens.Strength = 0.10f; lens.ShowFills = true;
        f.Lens(lens);
        // a lens over the bare screen, and a press blooming inside the disc
        var loupe = GpuShape.Circle(470 * k, 290 * k, 44 * k).Glass(16 * k, 14 * k);
        loupe.Magnify = 1.25f; loupe.Strength = 0.06f;
        f.Lens(loupe);
        f.BloomX = 360 * k; f.BloomY = 96 * k; f.BloomRadius = 30 * k; f.BloomAmount = 0.8f;
        f.InkBase = true;
        return f;
    }

    static Bitmap GpuShapesDemo(float k, float opening)
    {
        int w = (int)(760 * k), h = (int)(370 * k);
        using (var bg = GlassBackdrop(w, h, k))
        using (var ink = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(ink))
            using (var f = Fonts.UiPt(15f * k * 0.75f, 600))
            using (var f2 = Fonts.UiPt(11f * k * 0.75f, 400))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString("Couch mode on", f, Brushes.White, 54 * k, 70 * k);
                using (var b2 = new SolidBrush(Theme.Mac.Label2))
                    g.DrawString("glass " + Math.Round(Glass.Level * 100) + "  ·  frost " + Math.Round(Glass.Frost * 100) + "  ·  k " + k, f2, b2, 54 * k, 100 * k);
                g.DrawString("Settings", f, Brushes.White, 54 * k, 199 * k);
                var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                string[] keys = { "q", "w", "e", "r" };
                for (int i = 0; i < 4; i++) g.DrawString(keys[i], f, Brushes.White, new RectangleF((44 + i * 58) * k, 276 * k, 50 * k, 50 * k), fmt);
            }
            var frame = GpuDemoFrame(k, w, h, opening);
            using (var glass = GpuCanvas.Offscreen(w, h, Glass.Pixels(bg, PixelFormat.Format32bppArgb), Glass.Pixels(ink, PixelFormat.Format32bppPArgb), null, frame))
            {
                if (glass == null) return null;
                var outImg = (Bitmap)bg.Clone();
                using (var g = Graphics.FromImage(outImg)) g.DrawImage(glass, 0, 0, w, h);
                return outImg;
            }
        }
    }

    /// Build cost of a 300 x 400 menu body on both engines, and a live frame's GPU time.
    internal static string GpuTiming()
    {
        var sb = new StringBuilder();
        foreach (float k in new[] { 1f, 1.5f })
        {
            int w = (int)(300 * k), h = (int)(400 * k), W = w + 40, H = h + 40;
            using (var bg = GlassBackdrop(W, H, k))
            using (var src = GlassSource.FromImage(bg, new Rectangle(0, 0, W, H), 20f * k))
            using (var under = src.Under(new Rectangle(0, 0, W, H)))
            using (var canvas = new Bitmap(W, H, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(canvas))
            using (var body = Glass.Squircle(new RectangleF(20, 20, w, h), 14 * k))
            {
                double[] ms = new double[2], warm = new double[2];
                for (int side = 0; side < 2; side++)
                {
                    GpuHost.Configure(side == 1);
                    if (side == 1 && !GpuHost.Available) { sb.AppendLine("no GPU"); break; }
                    LiquidEngine.Clear();
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Glass.Liquid(g, body, under, 0.5f, k);            // first: geometry (distance transform) + pixels
                    ms[side] = sw.Elapsed.TotalMilliseconds;
                    // again over a new snapshot: the shape is cached, only the pixels are redone (a reopened menu)
                    double best = 1e9;
                    for (int i = 0; i < 5; i++)
                        using (var under2 = src.Under(new Rectangle(0, 0, W, H)))
                        {
                            sw.Restart();
                            Glass.Liquid(g, body, under2, 0.5f, k);
                            best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                            LiquidEngine.Release(under2);
                        }
                    warm[side] = best;
                }
                sb.AppendLine("menu body " + w + "x" + h + " (k=" + k + "): software " + ms[0].ToString("0.0") + " ms first / " + warm[0].ToString("0.0") + " ms reopened;  GPU " +
                              ms[1].ToString("0.0") + " ms first / " + warm[1].ToString("0.0") + " ms reopened");
            }
        }
        GpuHost.Configure(true);
        LiquidEngine.Clear();
        // a live frame (the demo scene, keyboard-sized): GPU time, and CPU time of the draw calls
        foreach (float k in new[] { 1f, 1.5f })
        {
            int w = (int)(784 * k), h = (int)(576 * k);
            using (var bg = GlassBackdrop(w, h, k))
            {
                var frame = GpuDemoFrame(k, w, h, 0);
                lock (GpuHost.Sync)
                {
                    var d = GpuHost.Ensure();
                    if (d == null) { sb.AppendLine("live frame: no GPU"); break; }
                    var cv = new GpuCanvas();
                    cv.Size(d, w, h);
                    cv.SetBackdrop(Glass.Pixels(bg, PixelFormat.Format32bppArgb));
                    var target = d.Target(w, h);
                    cv.Render(frame, target, 0);
                    d.Flush();
                    d.TimeBegin();
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < 20; i++) cv.Render(frame, target, 0);
                    double cpu = sw.Elapsed.TotalMilliseconds / 20;
                    double gpu = d.TimeEnd() / 20;
                    d.Unbind();
                    d.Free(target);
                    cv.Free();
                    sb.AppendLine("live frame " + w + "x" + h + " (" + frame.Count + " shapes): GPU " + gpu.ToString("0.00") + " ms, CPU " + cpu.ToString("0.000") + " ms");
                }
            }
        }
        return sb.ToString();
    }
}
