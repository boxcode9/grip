// Octo - --gpulive <dir>: proof run of the GPU keyboard on the real screen, for the things a hidden
// window cannot show: that the DirectComposition window is really on screen and click-through, that it
// takes no focus, whether a plain screen grab leaves it out (the snapshot taken while it is visible
// depends on that), and whether the live backdrop (Windows.Graphics.Capture) runs.
// Only when nobody is at the PC: no keyboard / mouse input for 2 minutes and no full-screen app in
// front; any input while it runs hides it at once. About 2 seconds on screen. Screenshots stay local.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static partial class Preview
{
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out GpuW.RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int n);

    /// 0 = ran; 3 = somebody is at the PC (nothing shown); 4 = no GPU.
    public static int GpuLive(string outDir, int needIdle) { return GpuLive(outDir, needIdle, true); }

    /// liveGlass = false: the still-snapshot path ([general] glass_live = off), where a re-placed
    /// keyboard must not find itself in its own new backdrop.
    public static int GpuLive(string outDir, int needIdle, bool liveGlass)
    {
        GpuHost.LiveBackdrop = liveGlass;
        Directory.CreateDirectory(outDir);
        var rep = new StringBuilder();
        string file = Path.Combine(outDir, "gpulive.txt");
        double idle = GpuW.IdleSeconds();
        if (idle < needIdle) { File.WriteAllText(file, "not run: last input " + (int)idle + " s ago (needs " + needIdle + ")" + Environment.NewLine); return 3; }
        IntPtr fg = GetForegroundWindow();
        if (FullScreen(fg)) { File.WriteAllText(file, "not run: a full-screen window is in front" + Environment.NewLine); return 3; }
        GpuHost.Configure(true);
        if (!GpuHost.Available) { File.WriteAllText(file, "not run: GPU not available: " + GpuHost.Status + Environment.NewLine); return 4; }
        KeyboardOverlay.NoHintCount = true;
        var kb = new KeyboardOverlay();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int step = 0;
        bool aborted = false;
        var t = new Timer { Interval = 50 };
        t.Tick += delegate
        {
            double now = clock.Elapsed.TotalSeconds;
            if (!aborted && step < 9 && GpuW.IdleSeconds() < now - 0.3)
            {
                aborted = true;                                  // somebody is back: gone at once
                rep.AppendLine("ABORTED at " + now.ToString("0.0") + " s: input");
                kb.HideAnimated();
                step = 9;
                clock.Restart();
                return;
            }
            switch (step)
            {
                case 0:
                    kb.Target = new KbView { Petal = 1, Echo = "hello wor" };
                    kb.ShowAt();
                    rep.AppendLine("window " + kb.Bounds + "  gpu " + kb.GpuActive + "  live glass " + (liveGlass ? "on" : "off (still snapshot)"));
                    step = 1;
                    break;
                case 1:
                    if (now < 1.0) break;
                    Proof(kb, outDir, "1-petals", rep);
                    kb.Target = new KbView { Petal = 1, Echo = "hello worf" };       // a key: the bloom
                    step = 2;
                    break;
                case 2:
                    if (now < 1.12) break;
                    Proof(kb, outDir, "2-press", rep);
                    kb.Target = new KbView { Petal = 5, Echo = "hello worf" };       // the lens moves
                    step = 3;
                    break;
                case 3:
                    if (now < 1.9) break;
                    Proof(kb, outDir, "3-other-petal", rep);
                    rep.AppendLine("foreground window unchanged: " + (GetForegroundWindow() == fg));
                    rep.AppendLine("capture border: " + (!liveGlass ? "not used" : GpuWindowCapture.BorderStuck ? "COULD NOT BE TURNED OFF (live glass off)" : "turned off"));
                    kb.HideAnimated();
                    step = 9;
                    clock.Restart();
                    break;
                case 9:
                    if (clock.Elapsed.TotalSeconds < 0.6) break;
                    t.Stop();
                    Application.ExitThread();
                    break;
            }
        };
        t.Start();
        Application.Run();
        kb.Dispose();
        KeyboardOverlay.NoHintCount = false;
        File.WriteAllText(file, rep.ToString());
        return 0;
    }

    static bool FullScreen(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        var sb = new StringBuilder(64);
        GetClassName(h, sb, 64);
        string cls = sb.ToString();
        if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;      // the desktop itself
        GpuW.RECT r;
        if (!GetWindowRect(h, out r)) return false;
        var b = Screen.FromHandle(h).Bounds;
        return r.L <= b.Left && r.T <= b.Top && r.R >= b.Right && r.B >= b.Bottom;
    }

    // two grabs of the keyboard's area: with layered windows (what is on screen) and plain (what a
    // snapshot taken now would see); and the GPU link's numbers
    static void Proof(KeyboardOverlay kb, string outDir, string name, StringBuilder rep)
    {
        try
        {
            var r = kb.Bounds;
            using (var with = Glass.Grab(r, 1, true))
            using (var plain = Glass.Grab(r, 1, false))
            {
                if (with == null || plain == null) { rep.AppendLine(name + ": grab failed"); return; }
                with.Save(Path.Combine(outDir, "gpulive-" + name + ".png"), ImageFormat.Png);
                plain.Save(Path.Combine(outDir, "gpulive-" + name + "-plain.png"), ImageFormat.Png);
                int[] a = Glass.Pixels(with, PixelFormat.Format32bppArgb), b = Glass.Pixels(plain, PixelFormat.Format32bppArgb);
                int differ = 0;
                for (int i = 0; i < a.Length; i += 3)
                {
                    int dr = Math.Abs((a[i] >> 16 & 255) - (b[i] >> 16 & 255)), dg = Math.Abs((a[i] >> 8 & 255) - (b[i] >> 8 & 255)), db = Math.Abs((a[i] & 255) - (b[i] & 255));
                    if (dr + dg + db > 36) differ++;
                }
                double part = differ * 3.0 / a.Length;
                var ov = kb.GpuLink;
                rep.AppendLine(name + ": " + r.Width + "x" + r.Height + "  plain grab differs from the screen in " + (part * 100).ToString("0.0") + " % of the area"
                    + (part > 0.15 ? " (the window is left out of a plain grab)" : " (THE WINDOW IS IN A PLAIN GRAB)")
                    + (ov == null ? "  cpu path" : "  presented " + ov.Presented + "  frame " + ov.LastFrameMs.ToString("0.00") + " ms  first picture after " + ov.FirstFrameMs.ToString("0") + " ms  live frames " + ov.LiveFrames
                       + "  live start " + ov.LiveStartMs.ToString("0") + " ms  live: " + (ov.LiveStatus == "" ? "ok" : ov.LiveStatus) + (ov.Failed ? "  FAILED " + ov.Error : "")));
            }
        }
        catch (Exception ex) { rep.AppendLine(name + ": " + ex.Message); }
    }
}
