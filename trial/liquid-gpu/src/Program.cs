// LiquidTrial - GPU Liquid Glass trial of Octo's petal keyboard.
//   LiquidTrial.exe                     the keyboard, live backdrop (window under it, via Windows.Graphics.Capture)
//   LiquidTrial.exe --live off          snapshot backdrop only
//   LiquidTrial.exe --live dda          desktop duplication (keyboard hidden from stream capture)
//   LiquidTrial.exe --scale 1.25        size multiplier on top of the screen's Windows scaling (default 1);
//                                       the result is clamped to fit 90 % of the work-area width / 60 % of its height
//   LiquidTrial.exe --record <dir> [--fps N]  offscreen 12 s demo -> demo.mp4 + key frames (default 60 fps)
//   LiquidTrial.exe --still <dir>       offscreen stills (1x, 1.5x: glass 0 / 35 / 100 + comparisons; 2x, 2.5x: glass 35;
//                                       a 1x -> 2.5x display-change rebuild), each with an atlas / glyph-rect check
//   LiquidTrial.exe --bench             offscreen GPU / CPU ms per frame
//   LiquidTrial.exe --probe             device, composition, capture paths, rebuild + leak check
//   LiquidTrial.exe --selfcheck <dir>   real overlay < 5 s, only if the PC has been idle >= 2 min
// Pad: left stick aim, A/B/X/Y letters, LB delete, RB space (on release), LT 123/abc, RT enter, Start live/still,
//      Back close, LB+RB held + right stick up/down = size.
// Mouse: hover aims, click picks (the "close" row closes), wheel = glass level, Ctrl+wheel = size,
//        right-click = live/still. The caption shows the size: "live · glass 35 · 1.75x".
// No keyboard hooks or polling. Only the glass takes the pointer; everything around it is click-through.
using System;
using System.IO;
using System.Reflection;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (!Console.IsOutputRedirected) W.AttachConsole(-1);
        W.PerMonitorDpi();
        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        Atlas.FontDir = Path.Combine(exeDir, "fonts");
        Gpu.CacheDir = Path.Combine(exeDir, "cache");
        Gpu.ShaderSource = ShaderText(exeDir);
        Gpu.ShaderHeader = Scene.Header();

        string mode = "run", dir = null, live = "wgc", times = null;
        float scale = 0;
        int recFps = Offline.DefaultRecordFps;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].ToLowerInvariant();
            if (a == "--record" || a == "--still" || a == "--selfcheck") { mode = a.Substring(2); dir = i + 1 < args.Length ? args[++i] : null; }
            else if (a == "--bench" || a == "--probe") mode = a.Substring(2);
            else if (a == "--frames" && i + 2 < args.Length) { mode = "frames"; dir = args[++i]; times = args[++i]; }
            else if (a == "--live" && i + 1 < args.Length) live = args[++i].ToLowerInvariant();
            else if (a == "--fps" && i + 1 < args.Length) { if (!int.TryParse(args[++i], out recFps) || recFps < 24 || recFps > 240) { Usage(); return 1; } }
            else if (a == "--scale" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scale);
            else { Usage(); return 1; }
        }
        if (dir == null) dir = Path.Combine(exeDir, "out");
        Directory.CreateDirectory(dir);
        Log.To(Path.Combine(dir, "log-" + mode + ".txt"));
        try
        {
            if (mode == "run")
            {
                Anim.On = W.AnimationsOn();
                var mon = W.PrimaryMonitor();
                float mult = scale > 0 ? scale : 1;
                var sc = new Scene { K = Overlay.ScaleFor(mon, mult) };
                sc.Atlas = Atlas.Build(sc.K);
                var src = live == "off" || live == "snapshot" ? Backdrop.Snapshot : live == "dda" ? Backdrop.Desktop : Backdrop.Window;
                using (var ov = new Overlay(sc, mon, src))
                {
                    ov.UserMult = mult;
                    ov.Run(null);
                    Log.Line("closed; typed \"" + sc.Text + "\"" + (ov.Status.Length > 0 ? "; " + ov.Status : "") + (ov.Rebuilds > 0 ? "; device rebuilds " + ov.Rebuilds : ""));
                }
                return 0;
            }
            Anim.On = true;
            if (mode == "record") return Offline.Record(dir, null, recFps);
            if (mode == "still") return Offline.Still(dir);
            if (mode == "frames") return Offline.Record(dir, Array.ConvertAll(times.Split(','), x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)));
            if (mode == "bench") return Offline.Bench();
            if (mode == "probe") return Offline.Probe(dir);
            if (mode == "selfcheck") return Offline.SelfCheck(dir);
            Usage();
            return 1;
        }
        catch (Exception ex)
        {
            Log.Line("error: " + ex);
            return 10;
        }
        finally { Log.Close(); }
    }

    /// glass.hlsl next to the exe (for tweaking) or the copy built into it.
    static string ShaderText(string exeDir)
    {
        string f = Path.Combine(exeDir, "glass.hlsl");
        if (File.Exists(f)) return File.ReadAllText(f);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("glass.hlsl"))
        using (var r = new StreamReader(s)) return r.ReadToEnd();
    }

    static void Usage()
    {
        Log.Line("LiquidTrial [--live wgc|dda|off] [--scale multiplier] | --record <dir> | --still <dir> | --bench | --probe | --selfcheck <dir>");
    }
}
