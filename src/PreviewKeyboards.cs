// Octo - --render: the Liquid Glass keyboards, every state at 100 % and 150 % (k = 1 and 1.5), over
// the sample desktop with real glass made from it; lg-kb-*.png. Also lg-kb-frame-cost.txt (and
// --kbcost, via KbCost): what a frame costs on the overlay's real path (drawn into its canvas and
// pushed with UpdateLayeredWindow, on a hidden off-screen keyboard window) in the animated states.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

static partial class Preview
{
    static partial void RenderKeyboards(string outDir)
    {
        foreach (float k in new[] { 1f, 1.5f })
        {
            // petals
            Kb(outDir, "petals-pick", new KbView { Petal = 1, Echo = "hello wor" }, new PetalFx(), k, null);
            Kb(outDir, "petals-pick-hints", new KbView { Petal = 3, Echo = "hello wor" }, new PetalFx { Hints = 1 }, k, null);
            Kb(outDir, "petals-centre", new KbView { Petal = -1, Caps = true, Echo = "Hello wor" }, new PetalFx(), k, null);
            Kb(outDir, "petals-123", new KbView { Petal = 5, Numbers = true, Echo = "call me at 5" }, new PetalFx(), k, null);
            Kb(outDir, "petals-listening", new KbView { Petal = -1, Listening = true, Echo = "hello " }, new PetalFx { Time = 0.3 }, k, null);
            Kb(outDir, "petals-long", new KbView { Petal = 6, Echo = "on the couch, typing on the phone" }, new PetalFx(), k, null);
            Kb(outDir, "petals-empty", new KbView { Petal = -1 }, new PetalFx(), k, null);
            Kb(outDir, "petals-move", new KbView { Petal = -1, Moving = true, Echo = "hello" }, new PetalFx(), k, null);
            var pop = new float[8];
            pop[1] = 0.45f;
            pop[0] = 0.25f;
            Kb(outDir, "petals-popping", new KbView { Petal = 1, Echo = "hello wor" }, new PetalFx { Hub = 0 }, k, pop);
        }
        // Apple's Clear / Tinted choice at the two ends
        int keep = (int)Math.Round(Glass.Level * 100);
        foreach (int level in new[] { 0, 100 })
        {
            Glass.Configure(level, false);
            Kb(outDir, "petals-pick-glass" + level, new KbView { Petal = 1, Echo = "hello wor" }, new PetalFx(), 1f, null);
        }
        Glass.Configure(keep, false);
        // streaming displays and a monitor (the whole screen, shrunk to 1200 px wide)
        Device(outDir, "lg-kb-device-phone-1920x1080", 1920, 1080, 1f, true, new KbView { Petal = 2, Echo = "hello from the phone" });
        Device(outDir, "lg-kb-device-tablet-2400x1504", 2400, 1504, 1f, true, new KbView { Petal = 2, Echo = "hello from the tablet" });
        Device(outDir, "lg-kb-device-monitor-2560x1440", 2560, 1440, 1f, false, new KbView { Petal = 2, Echo = "hello from the monitor" });
        PetalArt.MeasureBuilds = true;
        PetalArt.BuildReport = "";
        try { File.WriteAllText(Path.Combine(outDir, "lg-kb-frame-cost.txt"), KbCost(1f) + Environment.NewLine + KbCost(1.5f) + Environment.NewLine + "open-time glass build (ms):" + Environment.NewLine + PetalArt.BuildReport); }
        catch (Exception ex) { Log.Write("app", "keyboard frame cost failed: " + ex.Message); }
        PetalArt.MeasureBuilds = false;
    }

    /// One keyboard at scale k over the sample desktop: lg-kb-<name>@1x.png / @1.5x.png.
    static void Kb(string outDir, string name, KbView v, PetalFx fx, float k, float[] pop)
    {
        Size ls = KeyboardOverlay.LogicalSize;
        int w = (int)(ls.Width * k), h = (int)(ls.Height * k);
        using (var bmp = new Bitmap(w, h))
        {
            using (var g = Graphics.FromImage(bmp)) Desktop(g, w, h, 14f * k);
            using (var src = GlassSource.FromImage(bmp, new Rectangle(0, 0, w, h), 20f * k))
            using (var glass = src.Under(new Rectangle(0, 0, w, h)))
            {
                fx.Glass = glass;
                fx.Lum = src.Lum;
                Bitmap kb;
                if (pop == null) kb = KeyboardOverlay.Render(v, w, h, k, fx);
                else kb = KeyboardOverlay.Render(v, pop, w, h, k, fx);
                using (kb)
                using (var g = Graphics.FromImage(bmp))
                    g.DrawImage(kb, new Rectangle(0, 0, w, h));
                LiquidEngine.Release(glass);                         // like the overlay: its pieces go with the snapshot
            }
            bmp.Save(Path.Combine(outDir, "lg-kb-" + name + (k == 1f ? "@1x" : "@" + k.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "x") + ".png"), ImageFormat.Png);
        }
    }

    /// --kbcost and lg-kb-frame-cost.txt: what a frame costs on the overlay's real path (drawn into its
    /// persistent canvas, pushed with UpdateLayeredWindow) at scale k, on a keyboard window that is
    /// never shown (off-screen, hidden). Each state: warm-up frames build the layers and lenses, then
    /// 60 frames; the median (this PC may be busy), the 90th percentile and the best.
    public static string KbCost(float k)
    {
        var sb = new System.Text.StringBuilder();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        sb.AppendLine("keyboard frame, real path (canvas + UpdateLayeredWindow), k=" + k.ToString("0.0#", inv) + ", ms");
        // what an open or a drop costs once: the screen snapshot (grab + blur) for a window this size
        var win = new Rectangle(100, 100, (int)(PetalArt.W * k), (int)(PetalArt.H * k));
        var sw = Stopwatch.StartNew();
        using (GlassSource.FromScreen(Rectangle.Intersect(Screen.FromRectangle(win).Bounds, Rectangle.Inflate(win, win.Width / 3, win.Height / 3)), 20f * k)) { }
        sb.AppendLine("  snapshot (open / drop)  " + sw.ElapsedMilliseconds + " ms, once");
        int builds0 = PetalArt.LensBuilds;
        using (var kb = new KeyboardOverlay())
        {
            sb.AppendLine(RealCost(kb, "petals settled  ", k, new KbView { Petal = 2, Echo = "hello world" }, delegate(PetalFx f, float[] pop, int n) { pop[2] = 1; f.Hub = 0; }));
            sb.AppendLine(RealCost(kb, "petals popping  ", k, new KbView { Petal = 2, Echo = "hello world" }, delegate(PetalFx f, float[] pop, int n) { pop[2] = n / 59f * 1.08f; pop[1] = 1 - n / 59f; f.Hub = 0; }));
            sb.AppendLine(RealCost(kb, "petals hub lens ", k, new KbView { Petal = -1, Echo = "hello world" }, delegate(PetalFx f, float[] pop, int n) { f.Hub = n / 59f; }));
            sb.AppendLine(RealCost(kb, "petals listening", k, new KbView { Petal = -1, Listening = true, Echo = "hello" }, delegate(PetalFx f, float[] pop, int n) { f.Listen = 1; f.Hub = 0; f.Time = n * 0.016; }));
            sb.AppendLine(RealCost(kb, "petals listen in", k, new KbView { Petal = -1, Listening = true, Echo = "hello" }, delegate(PetalFx f, float[] pop, int n) { f.Listen = n / 59f; f.Hub = 0; f.Time = n * 0.016; }));
            sb.AppendLine(ToggleCost(kb, k));
        }
        sb.AppendLine("  lens sprites made " + (PetalArt.LensBuilds - builds0) + " (one per lens per glass build, none per frame)");
        return sb.ToString();
    }

    /// One state on the real path; step sets frame n's animation values.
    static string RealCost(KeyboardOverlay kb, string name, float k, KbView v, Action<PetalFx, float[], int> step)
    {
        Size ls = KeyboardOverlay.LogicalSize;
        int w = (int)(ls.Width * k), h = (int)(ls.Height * k);
        kb.CostSetup(w, h, k);
        using (var desk = new Bitmap(w, h))
        {
            using (var g = Graphics.FromImage(desk)) Desktop(g, w, h, 14f * k);
            using (var src = GlassSource.FromImage(desk, new Rectangle(0, 0, w, h), 20f * k))
            using (var glass = src.Under(new Rectangle(0, 0, w, h)))
            {
                var fx = new PetalFx { Glass = glass, Lum = src.Lum };
                var pop = new float[8];
                var sw = Stopwatch.StartNew();
                step(fx, pop, 0);
                kb.CostFrame(v, pop, fx);
                long build = sw.ElapsedMilliseconds;
                step(fx, pop, 59);                                   // the far end of the animation builds its lens too
                kb.CostFrame(v, pop, fx);
                var t = new double[60];
                for (int n = 0; n < t.Length; n++)
                {
                    step(fx, pop, n);
                    sw.Restart();
                    kb.CostFrame(v, pop, fx);
                    t[n] = sw.Elapsed.TotalMilliseconds;
                }
                LiquidEngine.Release(glass);
                Array.Sort(t);
                return "  " + name + "  median " + t[30].ToString("0.00") + ", p90 " + t[54].ToString("0.00") + ", best " + t[0].ToString("0.00") + "   (first frame + glass build " + build + ")";
            }
        }
    }

    /// The frame after a mode change (abc -> 123 -> listening -> abc ...) over the same glass: the panels
    /// relabel and the face redraws, the glass and the lenses are reused.
    static string ToggleCost(KeyboardOverlay kb, float k)
    {
        var views = new[] {
            new KbView { Petal = 2, Echo = "hello" },
            new KbView { Petal = 2, Numbers = true, Echo = "hello" },
            new KbView { Petal = -1, Listening = true, Echo = "hello" } };
        Size ls = KeyboardOverlay.LogicalSize;
        int w = (int)(ls.Width * k), h = (int)(ls.Height * k);
        kb.CostSetup(w, h, k);
        using (var desk = new Bitmap(w, h))
        {
            using (var g = Graphics.FromImage(desk)) Desktop(g, w, h, 14f * k);
            using (var src = GlassSource.FromImage(desk, new Rectangle(0, 0, w, h), 20f * k))
            using (var glass = src.Under(new Rectangle(0, 0, w, h)))
            {
                var fx = new PetalFx { Glass = glass, Lum = src.Lum, Hub = 0 };
                var pop = new float[8];
                pop[2] = 1;
                for (int n = 0; n < 3; n++)
                {
                    fx.Listen = views[n].Listening ? 1 : 0;
                    kb.CostFrame(views[n], pop, fx);
                }
                var t = new double[12];
                var sw = new Stopwatch();
                for (int n = 0; n < t.Length; n++)
                {
                    var v = views[n % 3];
                    fx.Listen = v.Listening ? 1 : 0;
                    sw.Restart();
                    kb.CostFrame(v, pop, fx);
                    t[n] = sw.Elapsed.TotalMilliseconds;
                }
                LiquidEngine.Release(glass);
                Array.Sort(t);
                return "  mode toggle       median " + t[6].ToString("0.00") + ", worst " + t[t.Length - 1].ToString("0.00");
            }
        }
    }
}
