// Grip - round 6 checks (H9, 12-06): every glass window on the desktop follows what is behind it live
// (popups, the tray card, the quick menu, the pointer ring, the keyboard), with no rate cap from
// Windows, so the glass keeps up with the display (H9: 120 Hz at least).
using System;
using System.Drawing;
using System.Windows.Forms;

static partial class SelfTest
{
    static void ChecksRound6()
    {
        bool live0 = GpuHost.LiveBackdrop;
        try
        {
            GpuHost.LiveBackdrop = true;
            Check("live glass: on by default for every glass window", LayeredOverlay.LiveGlass, null);

            using (var qm = new QuickMenuOverlay())
            {
                qm.TestHidden = true;
                var qv = new QuickView { Sel = 1 };
                for (int i = 0; i < 8; i++) qv.Labels[i] = "Slot " + i;
                qm.Target = qv;
                qm.ShowAt();
                if (qm.GpuActive)
                {
                    for (int i = 0; i < 3; i++) qm.StepForTest();
                    Check("live glass: the quick menu asks for it", qm.GpuLiveForTest, null);
                }
                else Check("live glass: quick menu on the GPU", false, GpuHost.Status);
                qm.HideNow();
            }

            using (var osd = new Osd())
            {
                osd.TestHidden = true;
                osd.Flash("Pad Mouse On", Lg.PadCombo + " to Turn Off", Color.FromArgb(52, 199, 89), 400);
                for (int i = 0; i < 60 && osd.GpuActive && !osd.GpuLiveForTest; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                if (osd.GpuActive) Check("live glass: popups and the tray card ask for it", osd.GpuLiveForTest, null);
                else Check("live glass: popup on the GPU", false, GpuHost.Status);
                osd.HideNow();
            }

            GpuHost.LiveBackdrop = false;
            using (var qm = new QuickMenuOverlay())
            {
                qm.TestHidden = true;
                var qv = new QuickView { Sel = 1 };
                for (int i = 0; i < 8; i++) qv.Labels[i] = "Slot " + i;
                qm.Target = qv;
                qm.ShowAt();
                if (qm.GpuActive)
                {
                    for (int i = 0; i < 3; i++) qm.StepForTest();
                    Check("live glass: off in Settings = a still picture", !qm.GpuLiveForTest, null);
                }
                qm.HideNow();
            }
            GpuHost.LiveBackdrop = true;

            // a real capture (of a window of ours, parked off every screen): Windows takes the 1 ms
            // minimum interval, so it sends every frame the window draws
            string why;
            if (GpuWindowCapture.Supported(out why))
            {
                using (var f = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                                          Location = new Point(-4000, -4000), Size = new Size(64, 64) })
                {
                    f.Show();
                    Application.DoEvents();
                    var cap = new GpuWindowCapture();
                    bool started;
                    lock (GpuHost.Sync) started = cap.Start(GpuHost.Ensure(), f.Handle);
                    Check("live glass: capture has no rate cap (every frame the window draws)", started && cap.Uncapped, started ? "uncapped " + cap.Uncapped : cap.Error);
                    lock (GpuHost.Sync) cap.Dispose();

                    // round 6b: the start runs on the starter thread; the render thread only picks it up
                    GpuCaptureStart st;
                    int render = 0;
                    lock (GpuHost.Sync) st = GpuCaptureStart.Begin(GpuHost.Ensure(), f.Handle);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (!st.Done && sw.ElapsedMilliseconds < 3000) { System.Threading.Thread.Sleep(2); render++; }
                    Check("live glass: a capture starts on its own thread", st.Done && st.Ok && st.Cap != null && st.Cap.Uncapped,
                          st.Done + " " + st.Ok + " " + st.Error + " " + st.Ms.ToString("0") + " ms");
                    st.Abandon();
                    Check("live glass: a capture no one wants any more is released", st.Cap == null, null);
                    GpuCaptureStart late;
                    lock (GpuHost.Sync) late = GpuCaptureStart.Begin(GpuHost.Ensure(), f.Handle);
                    late.Abandon();                                            // before (or while) it runs
                    sw.Restart();
                    while (!late.Done && sw.ElapsedMilliseconds < 3000) System.Threading.Thread.Sleep(2);
                    Check("live glass: a start abandoned early ends with nothing held", late.Done && late.Cap == null, late.Done.ToString());
                    f.Hide();
                }
            }
            else Check("live glass: capture supported here", false, why);
        }
        catch (Exception ex) { Check("live glass: round 6", false, ex.ToString()); }
        finally { GpuHost.LiveBackdrop = live0; }
    }
}
