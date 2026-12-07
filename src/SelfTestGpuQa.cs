// Octo - self-test checks for what the fresh-eyes review of the GPU port found (C5): a show right
// behind a hide, a failed GPU link, a device that is slow to come back, a damaged shader cache file,
// ink for a new link, the gpu switch at run time, and what the live capture must never do.
// No window is shown.
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

static partial class SelfTest
{
    static bool SameBytes(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static partial void ChecksGpuQa()
    {
        // ---------------------------------------------------------------- shader cache (no device needed)
        Check("shader cache: nothing, a short file and zeros are not bytecode",
              !GpuDevice.ValidDxbc(null) && !GpuDevice.ValidDxbc(new byte[10]) && !GpuDevice.ValidDxbc(new byte[64]), null);
        {
            string why;
            bool stuck0 = GpuWindowCapture.BorderStuck;
            GpuWindowCapture.BorderStuck = true;
            bool sup = GpuWindowCapture.Supported(out why);
            GpuWindowCapture.BorderStuck = stuck0;
            Check("live glass: off for good where the capture border cannot be turned off", !sup && why.Length > 0, why);
        }

        if (!GpuHost.Available) { Check("gpu qa: (GPU not available here: checks skipped)", true, null); return; }

        string cache0 = GpuDevice.CacheDir;
        string tmp = Path.Combine(Path.GetTempPath(), "octo-selftest-shaders-" + System.Diagnostics.Process.GetCurrentProcess().Id);
        try
        {
            GpuDevice.CacheDir = tmp;
            const string src = "float4 main() : SV_Target { return float4(1, 0.5, 0.25, 1); }";
            byte[] a = GpuDevice.CompileForTest(src, "selftest.hlsl", "main", "ps_5_0");
            string[] files = Directory.GetFiles(tmp, "selftest-main-*.cso");
            Check("shader cache: a compiled shader is whole bytecode, cached as one file with nothing left beside it",
                  GpuDevice.ValidDxbc(a) && files.Length == 1 && new FileInfo(files[0]).Length == a.Length && Directory.GetFiles(tmp).Length == 1,
                  a.Length + " bytes, " + Directory.GetFiles(tmp).Length + " files");
            if (files.Length == 1)
            {
                var half = new byte[a.Length / 2];
                Array.Copy(a, half, half.Length);
                File.WriteAllBytes(files[0], half);
                Check("shader cache: half a file is not bytecode", !GpuDevice.ValidDxbc(half), null);
                byte[] b = GpuDevice.CompileForTest(src, "selftest.hlsl", "main", "ps_5_0");
                Check("shader cache: a cut-off file is compiled again and replaced", SameBytes(a, b) && new FileInfo(files[0]).Length == a.Length, b.Length + " / " + new FileInfo(files[0]).Length);
                double ms0 = GpuDevice.CompileMs;
                byte[] c = GpuDevice.CompileForTest(src, "selftest.hlsl", "main", "ps_5_0");
                Check("shader cache: a whole file is read back, not compiled", SameBytes(a, c) && GpuDevice.CompileMs == ms0, null);
            }
        }
        catch (Exception ex) { Check("shader cache", false, ex.Message); }
        finally
        {
            GpuDevice.CacheDir = cache0;
            try { Directory.Delete(tmp, true); } catch (Exception) { }   // a test temp folder left in %TEMP% is harmless
        }

        // ---------------------------------------------------------------- a device slow to come back after a loss
        double delay0 = GpuHost.RebuildDelay;
        try
        {
            GpuHost.RebuildDelay = 0.2;
            GpuHost.SimulateLoss();
            GpuHost.FailCreatesForTest = 2;
            bool a1 = GpuHost.Available, r1 = GpuHost.Rebuilding;
            bool a1b = GpuHost.Available;                       // inside the wait: not even tried
            int left = GpuHost.FailCreatesForTest;
            System.Threading.Thread.Sleep(230);
            bool a2 = GpuHost.Available;                        // second try fails, the wait doubles
            System.Threading.Thread.Sleep(440);
            bool a3 = GpuHost.Available;
            Check("gpu: a device that is not back at once after a loss is tried again, further apart, not given up",
                  !a1 && r1 && !a1b && left == 1 && !a2 && a3 && !GpuHost.Rebuilding, a1 + " " + r1 + " " + a1b + " " + left + " " + a2 + " " + a3 + " " + GpuHost.Status);
        }
        finally { GpuHost.RebuildDelay = delay0; GpuHost.FailCreatesForTest = 0; }

        int retry0 = LayeredOverlay.GpuRetryMs;
        bool gpu0 = GpuHost.Enabled, bg0 = GpuHost.Background;
        try
        {
            // ------------------------------------------------------------ shown again right behind a hide
            using (var win = new GpuTestWindow())
            {
                win.StartPosition = FormStartPosition.Manual;
                win.Bounds = new Rectangle(-32000, -32000, 320, 200);
                var ov = new GpuOverlay(win.Handle, "selftest-qa");
                var f = new GpuFrame();
                GpuFill(f, 0);
                f.Animating = false;
                var bd = new int[320 * 200];
                for (int i = 0; i < bd.Length; i++) bd[i] = unchecked((int)0xFF2A4C9A);
                ov.Show(320, 200);
                ov.SetBackdrop(bd);
                ov.Submit(f);
                bool first = WaitFor(delegate { return ov.Presented >= 1 || ov.Failed; }, 3000);
                ov.Hide();                                       // and at once, before the render thread has seen the hide:
                ov.Show(320, 200);
                ov.SetBackdrop(new int[320 * 200]);
                long p = ov.Presented;
                System.Threading.Thread.Sleep(150);
                long stale = ov.Presented - p;
                ov.Submit(f);
                bool again = WaitFor(delegate { return ov.Presented > p || ov.Failed; }, 2000);
                Check("gpu overlay: shown again right behind a hide, nothing is drawn before its own first frame",
                      first && stale == 0 && again && !ov.Failed, first + " stale " + stale + " " + again + " " + ov.Error);
                ov.Hide();
                System.Threading.Thread.Sleep(60);
                ov.Dispose();
            }

            // ------------------------------------------------------------ a new link gets the keyboard's ink
            using (var w1 = new GpuTestWindow())
            using (var w2 = new GpuTestWindow())
            using (var st = new KbGpu())
            {
                var o1 = new GpuOverlay(w1.Handle, "selftest-qa-1");
                var o2 = new GpuOverlay(w2.Handle, "selftest-qa-2");
                var pv = new KbView { Petal = 1, Echo = "hi" };
                var pop = new float[8];
                var fx = new PetalFx { Hub = 0 };
                st.Settle(pv);
                st.Update(pv, pop, PetalArt.W, PetalArt.H, 1f, fx, 1, 1);
                st.Upload(o1);
                bool sent1 = o1.InkStagedForTest && o1.LensStagedForTest && !st.BaseDirty && !st.LensDirty;
                int d0 = st.BaseDraws + st.LensDraws;
                st.Update(pv, pop, PetalArt.W, PetalArt.H, 1f, fx, 1, 1);      // nothing changed: nothing redrawn
                st.Upload(o2);
                Check("gpu kb: a new GPU link gets the ink the old one had, without a redraw",
                      sent1 && o2.InkStagedForTest && o2.LensStagedForTest && st.BaseDraws + st.LensDraws == d0, sent1 + " " + o2.InkStagedForTest + " " + o2.LensStagedForTest);
                o1.Dispose();
                o2.Dispose();
            }

            // ------------------------------------------------------------ a failed link: same thing again on the CPU, a minute off, three = for good
            using (var qm = new QuickMenuOverlay())
            {
                qm.TestHidden = true;
                var qv = new QuickView { Sel = 2 };
                for (int i = 0; i < 8; i++) qv.Labels[i] = "Slot " + i;
                qm.Target = qv;
                qm.ShowAt();
                if (!qm.GpuActive) Check("gpu quick: on the GPU before its link fails", false, GpuHost.Status);
                else
                {
                    qm.FailGpuForTest();
                    Check("gpu quick: a failed GPU link shows the same menu again on the CPU", !qm.GpuActive && qm.UpForTest && qm.GpuFailsForTest == 1, qm.GpuActive + " " + qm.UpForTest + " " + qm.GpuFailsForTest);
                    qm.HideNow();
                    qm.ShowAt();
                    bool cool = !qm.GpuActive;
                    qm.HideNow();
                    LayeredOverlay.GpuRetryMs = 0;
                    qm.ShowAt();
                    bool back = qm.GpuActive;
                    Check("gpu quick: the CPU for a minute after a failure, then the GPU again", cool && back, cool + " " + back);
                    qm.FailGpuForTest();                        // (no wait in this test: straight back on the GPU)
                    bool second = qm.GpuActive && qm.GpuFailsForTest == 2;
                    qm.FailGpuForTest();
                    qm.HideNow();
                    qm.ShowAt();
                    Check("gpu quick: three failed links = the CPU from there", second && qm.GpuFailsForTest == 3 && !qm.GpuActive && qm.UpForTest, second + " " + qm.GpuFailsForTest + " " + qm.GpuActive);
                }
                qm.HideNow();
            }
            LayeredOverlay.GpuRetryMs = retry0;
            using (var osd = new Osd())
            {
                osd.TestHidden = true;
                osd.Flash("Saved", "", Color.FromArgb(52, 199, 89), 400);
                if (!osd.GpuActive) Check("gpu hud: on the GPU before its link fails", false, GpuHost.Status);
                else
                {
                    osd.FailGpuForTest();
                    Check("gpu hud: a failed GPU link shows the same card again on the CPU", !osd.GpuActive && osd.UpForTest && osd.CpuCardForTest, osd.GpuActive + " " + osd.UpForTest + " " + osd.CpuCardForTest);
                }
                osd.HideNow();
            }

            // ------------------------------------------------------------ gpu = off while something is up; the switch at run time
            using (var qm = new QuickMenuOverlay())
            {
                qm.TestHidden = true;
                var qv = new QuickView { Sel = 1 };
                for (int i = 0; i < 8; i++) qv.Labels[i] = "Slot " + i;
                qm.Target = qv;
                qm.ShowAt();
                if (!qm.GpuActive) Check("gpu quick: on the GPU before the switch", false, GpuHost.Status);
                else
                {
                    GpuHost.Configure(false);
                    bool went = WaitFor(delegate { return !qm.GpuActive; }, 2000);
                    Check("gpu = off while a menu is up: it carries on drawn by the CPU, and that is no failure of the window",
                          went && qm.UpForTest && qm.GpuFailsForTest == 0, went + " " + qm.UpForTest + " " + qm.GpuFailsForTest);
                    GpuHost.Configure(true);
                    qm.HideNow();
                    qm.ShowAt();
                    Check("gpu = on again: the next open is on the GPU", qm.GpuActive, GpuHost.Status);
                }
                qm.HideNow();
            }
            GpuHost.Background = true;
            int v0 = Glass.Version;
            GpuHost.Configure(false);
            int v1 = Glass.Version;
            GpuHost.Configure(true);
            int v2 = Glass.Version;
            GpuHost.Background = bg0;
            Check("gpu switch at run time: every surface redraws, both ways", v1 != v0 && v2 != v1 && GpuHost.Available, v0 + " " + v1 + " " + v2);

            // ------------------------------------------------------------ the live capture never takes a window of Octo itself
            using (var win = new GpuTestWindow())
                Check("live glass: Octo's own windows are told apart (never captured)", GpuWindowCapture.Ours(win.Handle) && !GpuWindowCapture.Ours(GpuW.GetShellWindow()), null);
        }
        catch (Exception ex) { Check("gpu qa", false, ex.ToString()); }
        finally
        {
            LayeredOverlay.GpuRetryMs = retry0;
            GpuHost.Background = bg0;
            GpuHost.Configure(gpu0);
        }
    }
}
