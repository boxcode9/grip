// Octo - --render / --gpurender: the petal keyboard drawn by the GPU (KbGpu: shapes + ink through
// shapes.hlsl), over the sample desktop: gpu-kb-<state>-g<glass>@<scale>.png. And the frame cost of the
// GPU path next to the CPU one (gpu-kb-frame-cost.txt, also printed by --kbcost).
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

static partial class Preview
{
    static void RenderGpuKeyboards(string outDir)
    {
        if (!GpuHost.Available) return;
        int lv0 = (int)Math.Round(Glass.Level * 100), fr0 = Glass.FrostPct;
        try
        {
            // the three glass levels, both scales
            foreach (int lv in new[] { 0, 35, 100 })
            {
                Glass.Configure(lv, false, -1);
                foreach (float k in new[] { 1f, 1.5f })
                {
                    GpuKb(outDir, "petals-pick-g" + lv, new KbView { Petal = 1, Echo = "hello wor" }, new PetalFx(), k, null, 0, null);
                }
            }
            // the other states at the default glass
            Glass.Configure(35, false, -1);
            foreach (float k in new[] { 1f, 1.5f })
            {
                var pv = new KbView { Petal = 1, Echo = "hello wor" };
                GpuKb(outDir, "petals-press", pv, new PetalFx(), k, null, 0.8f, KbLayout.PetalChar(1, 1, false, false));
                var pop = new float[8];
                pop[1] = 0.45f;
                pop[0] = 0.25f;
                GpuKb(outDir, "petals-popping", pv, new PetalFx { Hub = 0 }, k, pop, 0, null);
                GpuKb(outDir, "petals-centre", new KbView { Petal = -1, Caps = true, Echo = "Hello wor" }, new PetalFx(), k, null, 0, null);
                GpuKb(outDir, "petals-hints", new KbView { Petal = 3, Echo = "hello wor" }, new PetalFx { Hints = 1 }, k, null, 0, null);
                GpuKb(outDir, "petals-123", new KbView { Petal = 5, Numbers = true, Echo = "call me at 5" }, new PetalFx(), k, null, 0, null);
                GpuKb(outDir, "petals-listening", new KbView { Petal = -1, Listening = true, Echo = "hello " }, new PetalFx { Time = 0.3 }, k, null, 0, null);
                GpuKb(outDir, "petals-move", new KbView { Petal = -1, Moving = true, Echo = "hello" }, new PetalFx(), k, null, 0, null);
                GpuKb(outDir, "petals-empty", new KbView { Petal = -1 }, new PetalFx(), k, null, 0, null);
            }
            // frost at its two ends
            foreach (int fr in new[] { 0, 100 })
            {
                Glass.Configure(35, false, fr);
                GpuKb(outDir, "petals-pick-frost" + fr, new KbView { Petal = 1, Echo = "hello wor" }, new PetalFx(), 1f, null, 0, null);
            }
            Glass.Configure(35, false, -1);
            try { File.WriteAllText(Path.Combine(outDir, "gpu-kb-frame-cost.txt"), KbCostGpu(1f) + Environment.NewLine + KbCostGpu(1.5f)); }
            catch (Exception ex) { Log.Write("app", "GPU keyboard frame cost failed: " + ex.Message); }
        }
        catch (Exception ex) { Log.Write("app", "GPU keyboard previews failed: " + ex); }
        finally { Glass.Configure(lv0, false, fr0); }
    }

    /// One GPU keyboard at scale k over the sample desktop.
    static void GpuKb(string outDir, string name, KbView v, PetalFx fx, float k, float[] pop, float press, string typed)
    {
        Size ls = KeyboardOverlay.LogicalSize;
        int w = (int)(ls.Width * k), h = (int)(ls.Height * k);
        if (pop == null)
        {
            pop = new float[8];
            if (v.Petal >= 0 && v.Petal < 8) pop[v.Petal] = 1;
        }
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp)) Desktop(g, w, h, 14f * k);
            int[] back = Glass.Pixels(bmp, PixelFormat.Format32bppArgb);
            using (var kb = KbGpu.Render(v, pop, w, h, k, fx, back, press, typed))
            {
                if (kb == null) return;
                using (var g = Graphics.FromImage(bmp)) g.DrawImage(kb, new Rectangle(0, 0, w, h));
            }
            bmp.Save(Path.Combine(outDir, "gpu-kb-" + name + (k == 1f ? "@1x" : "@" + k.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "x") + ".png"), ImageFormat.Png);
        }
    }

    /// The same states as KbCost on the GPU path of a keyboard window that is never shown: what the UI
    /// thread spends per frame (shapes + ink if it changed + submit), and what the GPU spends drawing it.
    public static string KbCostGpu(float k)
    {
        var sb = new StringBuilder();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        sb.AppendLine("keyboard frame, GPU path (shapes + ink + submit; GPU draw), k=" + k.ToString("0.0#", inv) + ", ms");
        if (!GpuHost.Available) { sb.AppendLine("  GPU not available: " + GpuHost.Status); return sb.ToString(); }
        using (var kb = new KeyboardOverlay())
        {
            sb.AppendLine(GpuCost(kb, "petals settled  ", k, new KbView { Petal = 2, Echo = "hello world" }, delegate(PetalFx f, float[] pop, int n) { pop[2] = 1; f.Hub = 0; }));
            sb.AppendLine(GpuCost(kb, "petals popping  ", k, new KbView { Petal = 2, Echo = "hello world" }, delegate(PetalFx f, float[] pop, int n) { pop[2] = n / 59f * 1.08f; pop[1] = 1 - n / 59f; f.Hub = 0; }));
            sb.AppendLine(GpuCost(kb, "petals hub lens ", k, new KbView { Petal = -1, Echo = "hello world" }, delegate(PetalFx f, float[] pop, int n) { f.Hub = n / 59f; }));
            sb.AppendLine(GpuCost(kb, "petals listening", k, new KbView { Petal = -1, Listening = true, Echo = "hello" }, delegate(PetalFx f, float[] pop, int n) { f.Listen = 1; f.Hub = 0; f.Time = n * 0.016; }));
        }
        return sb.ToString();
    }

    static string GpuCost(KeyboardOverlay kb, string name, float k, KbView v, Action<PetalFx, float[], int> step)
    {
        Size ls = KeyboardOverlay.LogicalSize;
        int w = (int)(ls.Width * k), h = (int)(ls.Height * k);
        kb.CostSetup(w, h, k, true);
        if (!kb.GpuActive) return "  " + name + "  GPU path not active";
        using (var desk = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(desk)) Desktop(g, w, h, 14f * k);
            kb.GpuBackdropForTest(Glass.Pixels(desk, PixelFormat.Format32bppArgb));
        }
        var fx = new PetalFx();
        var pop = new float[8];
        var sw = Stopwatch.StartNew();
        step(fx, pop, 0);
        kb.CostFrame(v, pop, fx);
        double gpu0 = kb.GpuLink.MeasureFrame();                   // also waits for the first upload
        long first = sw.ElapsedMilliseconds;
        var t = new double[60];
        int ink0 = kb.GpuState.BaseDraws + kb.GpuState.LensDraws;
        for (int n = 0; n < t.Length; n++)
        {
            step(fx, pop, n);
            sw.Restart();
            kb.CostFrame(v, pop, fx);
            t[n] = sw.Elapsed.TotalMilliseconds;
        }
        int inks = kb.GpuState.BaseDraws + kb.GpuState.LensDraws - ink0;
        double gpu = kb.GpuLink.MeasureFrame();
        kb.GoneForTest();
        Array.Sort(t);
        return "  " + name + "  UI median " + t[30].ToString("0.00") + ", p90 " + t[54].ToString("0.00") + ", best " + t[0].ToString("0.00")
             + "   GPU draw " + (gpu < 0 ? "?" : gpu.ToString("0.00")) + "   ink redraws " + inks + "/60   (first frame " + first + ")";
    }
}
