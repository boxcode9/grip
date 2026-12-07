// LiquidTrial - everything that runs without a window on screen:
//   --record <dir> [--fps N]  a scripted 12 s demo over a synthetic desktop -> demo.mp4 + key frames
//   --still <dir>   still frames at 1x / 1.5x and glass levels 0 / 35 / 100
//   --bench         GPU / CPU ms per frame at 1x and 1.5x
//   --probe         adapter, shaders, a hidden composition swap chain, window capture of our own
//                   off-screen test window, desktop duplication, a device rebuild (leak check)
//   --selfcheck     only when the PC has been idle >= 2 min: the real overlay for < 5 s, snapshot
//                   mode, never activated, one screenshot, closed again
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

static class Log
{
    static StreamWriter file;
    public static void To(string path) { try { file = new StreamWriter(path, false, Encoding.UTF8) { AutoFlush = true }; } catch (Exception) { } }
    public static void Line(string s)
    {
        try { Console.WriteLine(s); } catch (Exception) { }
        if (file != null) file.WriteLine(s);
    }
    public static void Close() { if (file != null) { file.Dispose(); file = null; } }
}

/// The synthetic desktop: colourful wallpaper, a browser-like window with a scrolling text page
/// (white paper: the hardest backdrop for white text) and a moving video-like card.
sealed class Desk
{
    public readonly int DW, DH, KX, KY, CW, CH;
    public readonly float K;
    public readonly float[] PageRect = new float[4], Card = new float[4];
    public readonly Tex Page;

    public Desk(Gpu g, float k)
    {
        K = k;
        DW = (int)Math.Round(1280 * k); DH = (int)Math.Round(720 * k);
        CW = (int)Math.Round(Scene.LW * k); CH = (int)Math.Round(Scene.LH * k);
        KX = (DW - CW) / 2; KY = DH - CH;
        PageRect[0] = KX + 82 * k; PageRect[1] = KY - 114 * k; PageRect[2] = (float)Math.Round(640 * k); PageRect[3] = (float)Math.Round(640 * k);
        int pw = (int)PageRect[2], ph = (int)Math.Round(2400 * k);
        Page = g.FromPixels(PagePixels(pw, ph, k), pw, ph);
    }

    public float Scroll(double t) { return (float)(46 * K * t + 30 * K * Math.Sin(t * 0.9)); }

    public void Draw(Gpu g, Tex target, double t)
    {
        Card[2] = 210 * K; Card[3] = 132 * K;
        Card[0] = (float)(-260 * K + (DW + 320 * K) * (t / 12.0));
        Card[1] = KY + 120 * K + (float)(18 * K * Math.Sin(t * 1.3));
        g.Synth(target, Page, (float)t, Scroll(t), PageRect, Card);
    }

    // ---------------------------------------------------------------- the page (GDI+, once)
    static readonly string[] Paras =
    {
        "Glass that bends the light behind it reads as a real object: the edge is thicker, so it shifts what is under it, and the middle stays calm and flat.",
        "Tuesday notes. Ship the keyboard trial, measure the frame cost at both scales, then compare it side by side with the current software renderer.",
        "Petals are grouped by four letters, one per face button. Aim with the left stick, press the button that matches the letter's position.",
        "A good material never fights the content. White labels must stay readable over a white page, which is why the tint adapts to what is behind it.",
        "Motion should feel physical: springs that settle quickly, a little overshoot when something appears, and nothing that keeps moving for no reason.",
        "Checklist: device loss rebuilds in place, every COM object released, no allocations per frame, idle means the GPU does nothing at all.",
        "The selection lens slides around the ring and merges with the petal under it, magnifying the letters exactly where they already are.",
    };

    internal static int[] PagePixels(int w, int h, float k)
    {
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var gr = Graphics.FromImage(bmp))
            {
                gr.Clear(Color.White);
                gr.SmoothingMode = SmoothingMode.AntiAlias;
                gr.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (var h1 = new Font("Segoe UI Semibold", 26 * k, GraphicsUnit.Pixel))
                using (var h2 = new Font("Segoe UI Semibold", 18 * k, GraphicsUnit.Pixel))
                using (var body = new Font("Segoe UI", 15 * k, GraphicsUnit.Pixel))
                using (var mono = new Font("Consolas", 13 * k, GraphicsUnit.Pixel))
                using (var ink = new SolidBrush(Color.FromArgb(34, 34, 38)))
                using (var grey = new SolidBrush(Color.FromArgb(110, 110, 118)))
                using (var link = new SolidBrush(Color.FromArgb(10, 102, 220)))
                using (var code = new SolidBrush(Color.FromArgb(244, 244, 247)))
                {
                    float x = 34 * k, y = 26 * k, tw = w - 68 * k;
                    int n = 0;
                    var fmt = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.Word };
                    while (y < h - 220 * k)
                    {
                        gr.DrawString(n % 2 == 0 ? "Liquid glass, field notes " + (n / 2 + 1) : "Reading list", h1, ink, x, y);
                        y += 44 * k;
                        gr.DrawString("Updated today  ·  4 min read", body, grey, x, y);
                        y += 34 * k;
                        for (int i = 0; i < 3; i++)
                        {
                            string p = Paras[(n * 3 + i) % Paras.Length];
                            var size = gr.MeasureString(p, body, (int)tw, fmt);
                            gr.DrawString(p, body, i == 1 && n % 3 == 1 ? link : ink, new RectangleF(x, y, tw, size.Height + 4), fmt);
                            y += size.Height + 16 * k;
                        }
                        // a picture block
                        var r = new RectangleF(x, y, tw, 120 * k);
                        using (var lg = new LinearGradientBrush(r, HueColor(n * 0.37f), HueColor(n * 0.37f + 0.3f), 20f))
                        using (var path = Round(r, 14 * k))
                            gr.FillPath(lg, path);
                        gr.DrawString("Figure " + (n + 1), h2, Brushes.White, x + 16 * k, y + 84 * k);
                        y += 140 * k;
                        // a code block
                        var cr = new RectangleF(x, y, tw, 64 * k);
                        using (var path = Round(cr, 10 * k)) gr.FillPath(code, path);
                        gr.DrawString("spring.response = 0.30;  spring.damping = 0.78;\nlens.magnify = 1.10;   tint.level = 0.35;", mono, ink, x + 14 * k, y + 12 * k);
                        y += 84 * k;
                        n++;
                    }
                }
            }
            var px = new int[w * h];
            var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(bd.Scan0, px, 0, px.Length);
            bmp.UnlockBits(bd);
            return px;
        }
    }

    static Color HueColor(float h)
    {
        h = h - (float)Math.Floor(h);
        float r = Math.Abs(h * 6 - 3) - 1, g = 2 - Math.Abs(h * 6 - 2), b = 2 - Math.Abs(h * 6 - 4);
        Func<float, int> c = v => (int)(255 * Math.Max(0, Math.Min(1, 0.35f + 0.6f * Math.Max(0, Math.Min(1, v)))));
        return Color.FromArgb(c(r), c(g), c(b));
    }

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

static class Offline
{
    // ---------------------------------------------------------------- helpers
    public static void SavePng(byte[] bgra, int w, int h, int sx, int sy, int cw, int ch, string path)
    {
        using (var bmp = new Bitmap(cw, ch, PixelFormat.Format32bppArgb))
        {
            var bd = bmp.LockBits(new Rectangle(0, 0, cw, ch), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var row = new byte[cw * 4];
            for (int y = 0; y < ch; y++)
            {
                Buffer.BlockCopy(bgra, ((sy + y) * w + sx) * 4, row, 0, row.Length);
                for (int i = 3; i < row.Length; i += 4) row[i] = 255;
                Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, row.Length);
            }
            bmp.UnlockBits(bd);
            bmp.Save(path, ImageFormat.Png);
        }
    }

    public static void SavePng(int[] px, int w, int h, string path)
    {
        var b = new byte[px.Length * 4];
        Buffer.BlockCopy(px, 0, b, 0, b.Length);
        SavePng(b, w, h, 0, 0, w, h, path);
    }

    static Scene NewScene(float k)
    {
        var sc = new Scene { K = k };
        sc.Atlas = Atlas.Build(k);
        sc.Mode = "live"; sc.LiveDot = true;
        return sc;
    }

    static float Ease(double u) { u = Math.Max(0, Math.Min(1, u)); return (float)(u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(-2 * u + 2, 3) / 2); }
    static float Deg(double d) { return (float)(d * Math.PI / 180); }

    // ---------------------------------------------------------------- the demo script

    /// Where the stick points at time t (degrees, screen), or NaN when centred.
    static double AimAt(double t)
    {
        if (t < 1.0) return double.NaN;
        if (t < 3.4) return -90 + 360 * Ease((t - 1.0) / 2.4);          // a full turn round the ring
        if (t < 3.8) return 270 + (315 - 270) * Ease((t - 3.4) / 0.4);   // to petal 1 (efgh)
        if (t < 4.3) return 315;                                          // g
        if (t < 4.65) return 315 + (360 - 315) * Ease((t - 4.3) / 0.35);  // petal 2 (ijkl)
        if (t < 4.95) return 360;                                         // l
        if (t < 5.35) return 360 - 90 * Ease((t - 4.95) / 0.4);           // back up to petal 0 (abcd)
        if (t < 5.6) return 270;                                          // a
        if (t < 6.1) return 270 + (450 - 270) * Ease((t - 5.6) / 0.5);    // round to petal 4 (qrst)
        if (t < 6.9) return 450;                                          // s s
        if (t < 10.0) return double.NaN;                                  // centred: hub lens; glass level sweep
        if (t < 10.5) return 180 + 20 * Math.Sin((t - 10.0) * 9);        // a little wiggle on petal 6
        return double.NaN;
    }

    static readonly double[] PressT = { 4.05, 4.80, 5.45, 6.30, 6.62 };
    static readonly int[] PressF = { 2, 3, 0, 2, 2 };                     // g, l, a, s, s

    static float LevelAt(double t)
    {
        if (t < 7.1) return 0.35f;
        if (t < 7.5) return 0.35f * (1 - Ease((t - 7.1) / 0.4));
        if (t < 9.0) return Ease((t - 7.5) / 1.5);
        if (t < 9.5) return 1f;
        return 1f - 0.65f * Ease((t - 9.5) / 0.4);
    }

    /// Applies the script between (prev, t].
    static void Script(Scene sc, double prev, double t)
    {
        if (prev < 0.3 && t >= 0.3) sc.OpenNow(0.3);
        double a = AimAt(t);
        if (double.IsNaN(a)) { if (sc.Aiming) sc.Aim(false, sc.AimAngle, t); }
        else sc.Aim(true, Deg(a), t);
        for (int i = 0; i < PressT.Length; i++)
            if (prev < PressT[i] && t >= PressT[i]) sc.Face(PressF[i], t);
        sc.LevelTarget = LevelAt(t);
        if (prev < 10.8 && t >= 10.8) sc.CloseNow(10.8);
    }

    // ---------------------------------------------------------------- --record
    public const int DefaultRecordFps = 60;
    public static int Record(string dir) { return Record(dir, null); }

    /// at: null = the demo video + its key frames; else only PNGs of the keyboard at these times.
    public static int Record(string dir, double[] at, int fps = DefaultRecordFps)
    {
        Directory.CreateDirectory(dir);
        const float k = 1;
        var sc = NewScene(k);
        var eng = new Engine(W.PrimaryMonitor(), sc, (int)Math.Round(Scene.LW * k), (int)Math.Round(Scene.LH * k));
        var g = eng.G;
        var desk = new Desk(g, k);
        Tex deskT = g.Target(desk.DW, desk.DH), frame = g.Target(desk.DW, desk.DH), kbT = g.Target(eng.CW, eng.CH), st = g.Staging(desk.DW, desk.DH);
        var buf = new byte[desk.DW * desk.DH * 4];
        string mp4 = Path.Combine(dir, "demo.mp4");
        Process ff = null;
        var err = new StringBuilder();
        var keys = new Dictionary<int, string>();
        int frames = 12 * fps;
        if (at != null)
        {
            foreach (double t in at) keys[(int)Math.Round(t * fps)] = "t" + t.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            frames = 0;
            foreach (int f in keys.Keys) frames = Math.Max(frames, f + 1);
        }
        else
        {
            keys[(int)Math.Round(0.55 * fps)] = "1-materialise";
            keys[(int)Math.Round(2.3 * fps)] = "2-aim-lens";
            keys[(int)Math.Round(4.1 * fps)] = "3-press";
            keys[(int)Math.Round(8.8 * fps)] = "4-glass-100";
            var psi = new ProcessStartInfo(@"C:\ytdlp\ffmpeg.exe",
                "-y -loglevel error -f rawvideo -pix_fmt bgra -s " + desk.DW + "x" + desk.DH + " -r " + fps + " -i - -c:v libx264 -preset slow -crf 15 -pix_fmt yuv420p -movflags +faststart \"" + mp4 + "\"")
            { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardError = true, CreateNoWindow = true };
            ff = Process.Start(psi);
            ff.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
            ff.BeginErrorReadLine();
        }
        double prev = -1;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < frames; i++)
        {
            double t = i / (double)fps;
            Script(sc, prev, t);
            prev = t;
            desk.Draw(g, deskT, t);
            g.CopyRegion(eng.Sharp.T, 0, 0, deskT.T, desk.KX, desk.KY, eng.CW, eng.CH);
            if (i == 0) g.CopyRegion(eng.Snap.T, 0, 0, deskT.T, desk.KX, desk.KY, eng.CW, eng.CH);
            eng.BackdropChanged(t);
            sc.Step(t, i == 0 ? 0 : 1f / fps);
            if (t >= 0.3 && !sc.Closed) eng.Render(kbT, t, 1f / fps, null);
            else g.Clear(kbT, 0, 0, 0, 0);
            g.Over(frame, deskT, kbT, desk.KX, desk.KY);
            string name;
            bool key = keys.TryGetValue(i, out name);
            if (ff == null && !key) continue;
            g.Copy(st, frame);
            g.Read(st, buf, true);
            if (ff != null) ff.StandardInput.BaseStream.Write(buf, 0, buf.Length);
            if (key)
            {
                if (ff != null) SavePng(buf, desk.DW, desk.DH, 0, 0, desk.DW, desk.DH, Path.Combine(dir, name + ".png"));
                SavePng(buf, desk.DW, desk.DH, desk.KX, desk.KY, eng.CW, eng.CH, Path.Combine(dir, name + "-keyboard-1to1.png"));
            }
        }
        int left = eng.Release();
        if (ff == null) { Log.Line("frames: " + keys.Count + " PNGs, device refs left " + left); return 0; }
        ff.StandardInput.Close();
        ff.WaitForExit();
        Log.Line("record: " + frames + " frames in " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s, ffmpeg exit " + ff.ExitCode + ", device refs left " + left + " -> " + mp4);
        if (err.Length > 0) Log.Line("ffmpeg: " + err.ToString().Trim());
        Log.Line("typed: \"" + sc.Text + "\"");
        return ff.ExitCode;
    }

    // ---------------------------------------------------------------- --still
    public static int Still(string dir)
    {
        Directory.CreateDirectory(dir);
        int bad = 0;
        foreach (float k in new[] { 1f, 1.5f, 2f, 2.5f })
        {
            var sc = NewScene(k);
            bad += StillShots(dir, sc, k == 1 || k == 1.5f ? StillAll : new[] { "glass35" }, ScaleName(k));
        }
        // a display / DPI change (stream makes a 250 % virtual display primary): built at 1x, then the
        // Overlay.Relayout path: new K, new atlas, new engine. Panels and caption must follow the new atlas.
        {
            var sc = NewScene(1);
            OpenWithPanels(sc, 0.35f);
            var c = new float[Scene.NC * 4];
            sc.Fill(c, (int)Math.Round(Scene.LW * 1f), (int)Math.Round(Scene.LH * 1f));      // caches filled from the 1x atlas
            sc.K = 2.5f; sc.Atlas = Atlas.Build(2.5f);
            bad += StillShots(dir, sc, new[] { "glass35" }, "relayout-1x-to-2.5x");
        }
        Log.Line(bad == 0 ? "still: all glyph checks OK" : "still: " + bad + " glyph check problem(s)");
        return bad;
    }

    static string ScaleName(float k) { return k.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "x"; }

    static readonly string[] StillAll = { "glass0", "glass35", "glass100", "compare-white-page", "compare-wallpaper", "compare-figure" };

    /// Renders the named variants for a scene at its K; returns the glyph-check failures.
    static int StillShots(string dir, Scene sc, string[] names, string prefix)
    {
        float k = sc.K;
        int bad = 0;
        var eng = new Engine(W.PrimaryMonitor(), sc, (int)Math.Round(Scene.LW * k), (int)Math.Round(Scene.LH * k));
        var g = eng.G;
        var desk = new Desk(g, k);
        Tex deskT = g.Target(desk.DW, desk.DH), frame = g.Target(desk.DW, desk.DH), kbT = g.Target(eng.CW, eng.CH), st = g.Staging(desk.DW, desk.DH);
        var buf = new byte[desk.DW * desk.DH * 4];
        float pageX = desk.PageRect[0];
        var cb = new float[Scene.NC * 4];
        foreach (string name in names)
        {
            int v = Array.IndexOf(StillAll, name);
            // the three levels over the page, then level 35 over: white text page, bare wallpaper, red/green figure
            float level = new[] { 0, 0.35f, 1, 0.35f, 0.35f, 0.35f }[v];
            desk.PageRect[0] = new[] { pageX, pageX, pageX, desk.KX + 72 * k, desk.DW + 10, desk.KX + 72 * k }[v];
            desk.Draw(g, deskT, new[] { 5.2, 5.2, 5.2, 5.2, 5.2, 0.62 }[v]);
            g.CopyRegion(eng.Snap.T, 0, 0, deskT.T, desk.KX, desk.KY, eng.CW, eng.CH);
            g.Copy(eng.Sharp, eng.Snap);
            OpenWithPanels(sc, level);
            eng.BackdropChanged(8.4);
            eng.Render(kbT, 8.4, 1 / 60f, null);
            g.Over(frame, deskT, kbT, desk.KX, desk.KY);
            g.Copy(st, frame);
            g.Read(st, buf, true);
            string file = "still-" + prefix + "-" + name;
            SavePng(buf, desk.DW, desk.DH, desk.KX, desk.KY, eng.CW, eng.CH, Path.Combine(dir, file + ".png"));
            // the glyph rects this frame drew with, against the atlas the engine uploaded
            string msg;
            sc.Fill(cb, eng.CW, eng.CH);
            int b = sc.GlyphCheck(cb, out msg);
            if (eng.AtlasT.W != Atlas.Width || eng.AtlasT.H != sc.Atlas.Height) { b++; msg = "engine atlas texture " + eng.AtlasT.W + "x" + eng.AtlasT.H + " != atlas " + Atlas.Width + "x" + sc.Atlas.Height; }
            bad += b;
            Log.Line("still: " + file + ".png  (glyphs: " + msg + ")");
        }
        eng.Release();
        return bad;
    }

    /// Replays the typing part of the demo, then holds on petal 1 with the lens on it (panels + caption up).
    static void OpenWithPanels(Scene sc, float level)
    {
        sc.Enter(0);
        double prev = -1;
        for (double t = 0; t <= 6.9; t += 1 / 60.0) { Script(sc, prev, t); prev = t; sc.LevelTarget = level; sc.Step(t, 1 / 60f); }
        for (double t = 6.9; t <= 8.4; t += 1 / 60.0) { sc.Aim(true, Deg(315), t); sc.LevelTarget = level; sc.Step(t, 1 / 60f); }
    }

    /// --bench: atlas / glyph-rect checks at high scales, built directly and through a 1x -> 2.5x
    /// display-change rebuild, plus a negative control (the old stale-cache behaviour must be flagged).
    static int GlyphChecks()
    {
        int bad = 0;
        var c = new float[Scene.NC * 4];
        string msg;
        foreach (float k in new[] { 1f, 1.5f, 1.75f, 2f, 2.25f, 2.5f, 3f })
        {
            var sw = Stopwatch.StartNew();
            var sc = NewScene(k);
            long ms = sw.ElapsedMilliseconds;
            OpenWithPanels(sc, 0.35f);
            sc.Fill(c, (int)Math.Round(Scene.LW * k), (int)Math.Round(Scene.LH * k));
            int b = sc.GlyphCheck(c, out msg);
            bad += b;
            Log.Line("  glyph check " + ScaleName(k) + " (atlas " + Atlas.Width + "x" + sc.Atlas.Height + ", built in " + ms + " ms): " + msg);
        }
        for (int control = 0; control < 2; control++)
        {
            var sc = NewScene(1);
            OpenWithPanels(sc, 0.35f);
            sc.Fill(c, (int)Math.Round(Scene.LW * 1f), (int)Math.Round(Scene.LH * 1f));
            sc.K = 2.5f;
            var a = Atlas.Build(2.5f);
            if (control == 0) sc.Atlas = a;
            else typeof(Scene).GetField("atlas", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(sc, a);   // the old code: caches kept
            OpenWithPanels(sc, 0.35f);
            sc.Fill(c, (int)Math.Round(Scene.LW * 2.5f), (int)Math.Round(Scene.LH * 2.5f));
            int b = sc.GlyphCheck(c, out msg);
            if (control == 0) { bad += b; Log.Line("  glyph check relayout 1x -> 2.5x: " + msg); }
            else { if (b == 0) bad++; Log.Line("  glyph check negative control (stale caches = the old bug): " + (b > 0 ? "flagged as expected: " + msg : "NOT flagged - the check is blind")); }
        }
        return bad;
    }

    // ---------------------------------------------------------------- blur check
    /// Blurs one bright dot and compares its spread across and down (must match within 10 %).
    public static bool BlurCheck(Gpu g, float sigma, out string msg)
    {
        const int n = 129;
        var px = new int[n * n];
        for (int i = 0; i < px.Length; i++) px[i] = unchecked((int)0xFF000000);
        int half = sigma > 6 ? 3 : 0;                                        // wide blurs: a 7x7 dot, so 8-bit output keeps it
        for (int y = 64 - half; y <= 64 + half; y++) for (int x = 64 - half; x <= 64 + half; x++) px[y * n + x] = -1;
        Tex src = g.FromPixels(px, n, n), tmp = g.Target(n, n), dst = g.Target(n, n), st = g.Staging(n, n);
        g.Blur(src, tmp, dst, sigma);
        var b = new byte[n * n * 4];
        g.Copy(st, dst);
        g.Read(st, b, true);
        g.Free(st); g.Free(dst); g.Free(tmp); g.Free(src);
        double sum = 0, mx = 0, my = 0;
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { double v = b[(y * n + x) * 4 + 1]; sum += v; mx += v * x; my += v * y; }
        if (sum <= 0) { msg = "blur check: nothing came out"; return false; }
        mx /= sum; my /= sum;
        double vx = 0, vy = 0;
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { double v = b[(y * n + x) * 4 + 1]; vx += v * (x - mx) * (x - mx); vy += v * (y - my) * (y - my); }
        double sx = Math.Sqrt(vx / sum), sy = Math.Sqrt(vy / sum);
        bool ok = Math.Abs(sx / sy - 1) < 0.10;
        msg = string.Format("blur check (sigma {0}): spread across {1:0.00} px, down {2:0.00} px -> {3}", sigma, sx, sy, ok ? "isotropic OK" : "ANISOTROPIC");
        return ok;
    }

    /// The same through the engine's own path (snapshot -> half / quarter -> blur), with a white square.
    public static bool EngineBlurCheck(Engine eng, out string msg)
    {
        int cw = eng.CW, ch = eng.CH;
        var px = new int[cw * ch];
        for (int i = 0; i < px.Length; i++) px[i] = unchecked((int)0xFF000000);
        for (int y = ch / 2 - 6; y < ch / 2 + 6; y++) for (int x = cw / 2 - 6; x < cw / 2 + 6; x++) px[y * cw + x] = -1;
        eng.SetSnapshot(px);
        var kb = eng.G.Target(cw, ch);
        eng.Render(kb, 0, 1 / 60f, null);
        var bt = eng.BlurredTex;
        var st = eng.G.Staging(bt.W, bt.H);
        eng.G.Copy(st, bt);
        var b = new byte[bt.W * bt.H * 4];
        eng.G.Read(st, b, true);
        eng.G.Free(st); eng.G.Free(kb);
        double sum = 0, mx = 0, my = 0;
        for (int y = 0; y < bt.H; y++) for (int x = 0; x < bt.W; x++) { double v = b[(y * bt.W + x) * 4 + 1]; sum += v; mx += v * x; my += v * y; }
        if (sum <= 0) { msg = "engine blur check: nothing came out"; return false; }
        mx /= sum; my /= sum;
        double vx = 0, vy = 0;
        for (int y = 0; y < bt.H; y++) for (int x = 0; x < bt.W; x++) { double v = b[(y * bt.W + x) * 4 + 1]; vx += v * (x - mx) * (x - mx); vy += v * (y - my) * (y - my); }
        double sx = Math.Sqrt(vx / sum), sy = Math.Sqrt(vy / sum);
        bool ok = Math.Abs(sx / sy - 1) < 0.10;
        msg = string.Format("engine blur check (level {0:0.00}, {1}x{2} texture): spread across {3:0.00}, down {4:0.00} texels -> {5}", eng.Sc.LevelNow, bt.W, bt.H, sx, sy, ok ? "isotropic OK" : "ANISOTROPIC");
        return ok;
    }

    // ---------------------------------------------------------------- --bench
    public static int Bench()
    {
        int bad = 0;
        foreach (float k in new[] { 1f, 1.5f })
        {
            var sc = NewScene(k);
            var eng = new Engine(W.PrimaryMonitor(), sc, (int)Math.Round(Scene.LW * k), (int)Math.Round(Scene.LH * k));
            var g = eng.G;
            var desk = new Desk(g, k);
            Tex deskT = g.Target(desk.DW, desk.DH), kbT = g.Target(eng.CW, eng.CH);
            sc.OpenNow(0);
            for (int pass = 0; pass < 2; pass++)
            {
                bool live = pass == 0;
                const int warm = 90, n = 600;
                var gpuB = new List<double>(); var gpuG = new List<double>(); var cpu = new List<double>();
                var ms = new double[3];
                int gc0 = GC.CollectionCount(0);
                var sw = new Stopwatch();
                for (int i = 0; i < warm + n; i++)
                {
                    double t = 1 + i / 120.0;
                    sc.Aim(true, (float)(t * 1.7), t);                       // the lens keeps travelling round the ring
                    if (i % 40 == 0) sc.Face(i / 40 % 4, t);                 // and presses keep blooming
                    g.TimingBegin();
                    g.Stamp(0);
                    if (live || i == 0)
                    {
                        desk.Draw(g, deskT, t);
                        g.CopyRegion(eng.Sharp.T, 0, 0, deskT.T, desk.KX, desk.KY, eng.CW, eng.CH);
                        eng.BackdropChanged(t);
                    }
                    sw.Restart();
                    sc.Step(t, 1 / 120f);
                    eng.Render(kbT, t, 1 / 120f, g.Stamp);
                    sw.Stop();
                    g.TimingEnd();
                    if (i >= warm)
                    {
                        cpu.Add(sw.Elapsed.TotalMilliseconds);
                        if (g.Timings(3, ms)) { gpuB.Add(ms[1]); gpuG.Add(ms[2]); }
                    }
                    if (sc.Text.Length > 40) sc.Enter(t);
                }
                int gcs = GC.CollectionCount(0) - gc0;
                Log.Line(string.Format("bench {0}x {1}: GPU backdrop {2:0.000} ms + glass {3:0.000} ms = {4:0.000} ms (p95 {5:0.000}); CPU {6:0.000} ms (p95 {7:0.000}); gen0 GCs {8}; canvas {9}x{10}",
                    k, live ? "live backdrop every frame" : "still backdrop          ", Median(gpuB), Median(gpuG), MedianSum(gpuB, gpuG), P95Sum(gpuB, gpuG), Median(cpu), P95(cpu), gcs, eng.CW, eng.CH));
            }
            Log.Line("  adapter: " + g.AdapterName.Trim());
            foreach (float sg in new[] { 2f, 5f, 9f })
            {
                string bm;
                if (!BlurCheck(g, sg, out bm)) bad++;
                Log.Line("  " + bm);
            }
            foreach (float lv in new[] { 0f, 0.35f, 1f })
            {
                string bm;
                sc.LevelTarget = lv;
                for (int i = 0; i < 120; i++) sc.Step(10 + i / 60.0, 1 / 60f);
                if (!EngineBlurCheck(eng, out bm)) bad++;
                Log.Line("  " + bm);
            }
            eng.Release();
        }
        bad += GlyphChecks();
        Log.Line(bad == 0 ? "bench: all checks OK" : "bench: " + bad + " problem(s)");
        return bad;
    }

    static double Median(List<double> v) { if (v.Count == 0) return double.NaN; var a = v.ToArray(); Array.Sort(a); return a[a.Length / 2]; }
    static double P95(List<double> v) { if (v.Count == 0) return double.NaN; var a = v.ToArray(); Array.Sort(a); return a[(int)(a.Length * 0.95)]; }
    static double MedianSum(List<double> a, List<double> b) { var s = new List<double>(); for (int i = 0; i < Math.Min(a.Count, b.Count); i++) s.Add(a[i] + b[i]); return Median(s); }
    static double P95Sum(List<double> a, List<double> b) { var s = new List<double>(); for (int i = 0; i < Math.Min(a.Count, b.Count); i++) s.Add(a[i] + b[i]); return P95(s); }

    // ---------------------------------------------------------------- --probe
    static int probeFrame = -1;

    static IntPtr ProbeWndProc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        if (m == W.WM_PAINT && probeFrame >= 0)
        {
            // the live-pipeline test picture: a moving gradient, stripes and text (System.Drawing)
            var ps = Marshal.AllocHGlobal(128);
            IntPtr dc = W.BeginPaint(h, ps);
            W.RECT r;
            W.GetWindowRect(h, out r);
            using (var g = Graphics.FromHdc(dc))
            {
                var rc = new Rectangle(0, 0, r.W, r.H);
                using (var lg = new LinearGradientBrush(rc, Color.FromArgb(255, 250, 120, 40), Color.FromArgb(255, 40, 120, 250), 30f + probeFrame * 4))
                    g.FillRectangle(lg, rc);
                for (int i = 0; i < 9; i++)
                    using (var br = new SolidBrush(Color.FromArgb(255, 255, 255, 255)))
                        g.FillRectangle(br, (i * 110 + probeFrame * 9) % (r.W + 110) - 110, 0, 34, r.H);
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (var f = new Font("Segoe UI Semibold", 40, GraphicsUnit.Pixel))
                    g.DrawString("live window capture  " + probeFrame, f, Brushes.Black, 40, r.H / 2 - 30);
            }
            W.EndPaint(h, ps);
            Marshal.FreeHGlobal(ps);
            return IntPtr.Zero;
        }
        if (m == W.WM_PAINT)
        {
            var ps = Marshal.AllocHGlobal(128);
            IntPtr dc = W.BeginPaint(h, ps);
            W.RECT r;
            W.GetWindowRect(h, out r);
            uint[] cols = { 0x0000D0FF, 0x00FF6020, 0x0040C040 };                    // COLORREF = 0x00BBGGRR
            for (int i = 0; i < 3; i++)
            {
                var band = new W.RECT { L = 0, T = i * r.H / 3, R = r.W, B = (i + 1) * r.H / 3 };
                IntPtr br = W.CreateSolidBrush(cols[i]);
                W.FillRect(dc, ref band, br);
                W.DeleteObject(br);
            }
            W.EndPaint(h, ps);
            Marshal.FreeHGlobal(ps);
            return IntPtr.Zero;
        }
        if (m == W.WM_MOUSEACTIVATE) return (IntPtr)W.MA_NOACTIVATE;
        return W.DefWindowProc(h, m, w, l);
    }
    static W.WndProc probeProc;

    public static int Probe(string dir)
    {
        int fails = 0;
        var mon = W.PrimaryMonitor();
        W.RECT full;
        var wa = W.WorkArea(mon, out full);
        float k = W.DpiScale(mon);
        Log.Line("monitor: " + full.W + "x" + full.H + " at " + full.L + "," + full.T + ", work " + wa.W + "x" + wa.H + ", Windows scaling " + k + ", keyboard size " + Overlay.ScaleFor(mon, 1) + "x after the 90 % x 60 % fit, canvas at Windows scaling " +
                 Math.Round(Scene.LW * k) + "x" + Math.Round(Scene.LH * k) + ", animations " + (W.AnimationsOn() ? "on" : "off"));

        // 1. device + shaders + engine + one frame
        var sw = Stopwatch.StartNew();
        var sc = NewScene(1);
        Log.Line("atlas: " + Atlas.Width + "x" + sc.Atlas.Height + " in " + sw.ElapsedMilliseconds + " ms, Inter " + (Atlas.InterLoaded ? "loaded" : "MISSING (fallback font)"));
        sw.Restart();
        Gpu.CompileMs = 0;
        var eng = new Engine(mon, sc, 784, 576);
        var g = eng.G;
        Log.Line("adapter: " + g.AdapterName.Trim() + ", output " + g.OutputRect.W + "x" + g.OutputRect.H + "; engine up in " + sw.ElapsedMilliseconds + " ms (shader compile " + Gpu.CompileMs.ToString("0") + " ms, 0 = cached)");
        var kb = g.Target(784, 576);
        sc.OpenNow(0);
        for (int i = 0; i < 30; i++) { sc.Step(i / 60.0, 1 / 60f); eng.Render(kb, i / 60.0, 1 / 60f, null); }
        g.Flush();

        // 2. Run the live loop against a composition swap chain on a window that stays hidden.
        var tsc = NewScene(1);
        var paceOverlay = new Overlay(tsc, mon, Backdrop.Snapshot, false);
        try
        {
            Log.Line("composition: running the " + paceOverlay.CW + "x" + paceOverlay.CH + " hidden overlay with scripted stick input for 2 s plus its close animation");
            paceOverlay.Run(t => t < 2, t => (float)(t * 3));
        }
        finally
        {
            int left = paceOverlay.Dispose2();
            Log.Line("composition teardown: device refs left " + left + (left == 0 ? " (clean)" : " (LEAK)"));
            if (left != 0) fails++;
        }

        // 3. window capture of a window of our own that never shows a pixel: off every screen, then
        //    cloaked by DWM, then fully transparent + click-through (each verified before it is shown)
        probeProc = ProbeWndProc;
        var wc = new W.WNDCLASSEX { cbSize = Marshal.SizeOf(typeof(W.WNDCLASSEX)), lpfnWndProc = probeProc, hInstance = W.GetModuleHandle(IntPtr.Zero), lpszClassName = "LiquidTrialProbe" };
        W.RegisterClassEx(ref wc);
        bool wgcOk = false;
        foreach (string variant in new[] { "off-screen", "cloaked", "transparent" })
        {
            string res = CaptureTest(g, variant, wc.hInstance, wa);
            Log.Line("window capture (" + variant + " test window): " + res);
            if (res.StartsWith("OK")) { wgcOk = true; break; }
        }
        if (!wgcOk) fails++;
        // 3a. the overlay window itself (layered + click-through + composition swap chain), cloaked so
        //     it never shows, captured through Windows.Graphics.Capture: does the glass reach DWM?
        try { Log.Line("overlay window: " + OverlaySelfCapture(mon, dir)); }
        catch (Exception ex) { Log.Line("overlay window: FAILED " + ex.Message); fails++; }

        // 3a2. the resize / DPI-change rebuild on a hidden overlay
        try
        {
            using (var ov = new Overlay(NewScene(W.DpiScale(mon)), mon, Backdrop.Snapshot, false))
            {
                string r = ov.TestResize(2.5f);
                Log.Line("resize / display-change rebuild: " + r);
                if (!r.StartsWith("OK")) fails++;
            }
        }
        catch (Exception ex) { Log.Line("resize / display-change rebuild: FAILED " + ex.Message); fails++; }

        // 3b. the live pipeline end to end, offscreen: a hidden overlay (never shown) following a
        //     cloaked, animated test window that sits exactly under it -> the glass -> a PNG
        try { Log.Line("live pipeline: " + LivePipeline(mon, wc.hInstance, dir)); }
        catch (Exception ex) { Log.Line("live pipeline: FAILED " + ex.Message); fails++; }
        IntPtr under = WindowCapture.WindowUnder(wa.L + wa.W / 2, wa.B - 300, IntPtr.Zero);
        Log.Line("window under the keyboard now: " + (under == IntPtr.Zero ? "desktop (snapshot would be used)" : "class " + W.ClassOf(under)) + " (not captured)");

        W.UnregisterClass("LiquidTrialProbe", wc.hInstance);

        // 4. desktop duplication (acquire only; pixels never leave the GPU)
        var dd = new DesktopDup();
        if (!dd.Start(g)) { Log.Line("desktop duplication: FAILED " + dd.Error); fails++; }
        else
        {
            var dst = g.Texture(64, 64, Dx.FMT_B8G8R8A8, false, true, Dx.USAGE_DEFAULT, 0, IntPtr.Zero, 0);
            var r = new W.RECT { L = g.OutputRect.L, T = g.OutputRect.T, R = g.OutputRect.L + 64, B = g.OutputRect.T + 64 };
            bool lost = false;
            var w0 = Stopwatch.StartNew();
            while (w0.ElapsedMilliseconds < 300) { dd.Poll(g, dst, r, g.OutputRect, out lost); if (lost) break; System.Threading.Thread.Sleep(15); }
            Log.Line("desktop duplication: started OK, " + dd.Frames + " frame(s) touching a 64 px corner in 0.3 s" + (lost ? ", access lost" : "") + " (pixels not saved)");
        }
        dd.Dispose();

        // 5. GDI snapshot path (16x16, not saved)
        Log.Line("gdi snapshot: " + (W.Grab(wa.L, wa.T, 16, 16, true) != null ? "OK" : "FAILED"));

        // 6. device loss: tear everything down and build it again
        int refs = eng.Release();
        Log.Line("teardown: device refs left " + refs + (refs == 0 ? " (clean)" : " (LEAK)"));
        if (refs != 0) fails++;
        sw.Restart();
        var eng2 = new Engine(mon, sc, 784, 576);
        var kb2 = eng2.G.Target(784, 576);
        eng2.Render(kb2, 1, 1 / 60f, null);
        eng2.G.Flush();
        int refs2 = eng2.Release();
        Log.Line("rebuild (device-lost path): " + sw.ElapsedMilliseconds + " ms, refs left " + refs2);
        if (refs2 != 0) fails++;
        Log.Line(fails == 0 ? "probe: all OK" : "probe: " + fails + " problem(s)");
        return fails;
    }

    static string CaptureTest(Gpu g, string variant, IntPtr inst, W.RECT wa)
    {
        int tw = 360, th = 240, tx, ty;
        int ex = W.WS_EX_TOOLWINDOW | W.WS_EX_NOACTIVATE;
        if (variant == "off-screen")
        {
            tx = W.GetSystemMetrics(W.SM_XVIRTUALSCREEN) + W.GetSystemMetrics(W.SM_CXVIRTUALSCREEN) + 400;
            ty = W.GetSystemMetrics(W.SM_YVIRTUALSCREEN) + 100;
        }
        else { tx = wa.L + 40; ty = wa.B - th - 40; }
        if (variant == "transparent") ex |= W.WS_EX_LAYERED | W.WS_EX_TRANSPARENT;
        IntPtr test = W.CreateWindowEx(ex, "LiquidTrialProbe", "LiquidTrial probe", W.WS_POPUP, tx, ty, tw, th, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
        var cap = new WindowCapture();
        try
        {
            // never show anything: verify the invisibility before the window is shown
            if (variant == "cloaked")
            {
                int on = 1, cloaked = 0;
                W.DwmSetWindowAttribute(test, 13 /*DWMWA_CLOAK*/, ref on, 4);
                if (W.DwmGetWindowAttribute(test, 14 /*DWMWA_CLOAKED*/, out cloaked, 4) != 0 || cloaked == 0) return "skipped (could not cloak)";
            }
            if (variant == "transparent")
            {
                W.SetLayeredWindowAttributes(test, 0, 0, 2 /*LWA_ALPHA*/);
                uint key, flags; byte alpha;
                if (!W.GetLayeredWindowAttributes(test, out key, out alpha, out flags) || alpha != 0 || (flags & 2) == 0) return "skipped (could not make it transparent)";
            }
            W.ShowWindow(test, W.SW_SHOWNOACTIVATE);
            W.UpdateWindow(test);
            string why;
            if (!WindowCapture.Supported(out why)) return "unsupported " + why;
            if (!cap.Start(g, test)) return "start FAILED " + cap.Error;
            var sharp = g.Texture(tw, th, Dx.FMT_B8G8R8A8, false, true, Dx.USAGE_DEFAULT, 0, IntPtr.Zero, 0);
            var snap = g.Texture(tw, th, Dx.FMT_B8G8R8A8, false, true, Dx.USAGE_DEFAULT, 0, IntPtr.Zero, 0);
            var stg = g.Staging(tw, th);
            try
            {
                var rect = new W.RECT { L = tx, T = ty, R = tx + tw, B = ty + th };
                bool got = false, lost;
                var w0 = Stopwatch.StartNew();
                while (w0.ElapsedMilliseconds < 500 || (!got && w0.ElapsedMilliseconds < 1500))
                {
                    W.MSG msg;
                    while (W.PeekMessage(out msg, IntPtr.Zero, 0, 0, W.PM_REMOVE)) { W.TranslateMessage(ref msg); W.DispatchMessage(ref msg); }
                    got |= cap.Poll(g, sharp, snap, rect, out lost);
                    System.Threading.Thread.Sleep(10);
                }
                if (!got) return "no frame in 1.5 s";
                var px = new byte[tw * th * 4];
                g.Copy(stg, sharp);
                g.Read(stg, px, true);
                int ok = 0;
                string detail = "";
                int[] ys = { th / 6, th / 2, th * 5 / 6 };
                uint[] want = { 0xFFD000, 0x2060FF, 0x40C040 };                        // RGB of the painted bands
                for (int i = 0; i < 3; i++)
                {
                    int o = (ys[i] * tw + tw / 2) * 4;
                    int r = px[o + 2], gg = px[o + 1], b = px[o];
                    int wr = (int)(want[i] >> 16) & 255, wg = (int)(want[i] >> 8) & 255, wb = (int)want[i] & 255;
                    if (Math.Abs(r - wr) < 12 && Math.Abs(gg - wg) < 12 && Math.Abs(b - wb) < 12) ok++;
                    else detail += " band" + i + "=" + r + "," + gg + "," + b;
                }
                return (ok == 3 ? "OK" : "pixels wrong (" + ok + "/3" + detail + ")") + ", " + cap.Frames + " frame(s), content " + cap.LastW + "x" + cap.LastH + ", border off " + cap.BorderOff;
            }
            finally { g.Free(stg); g.Free(snap); g.Free(sharp); }
        }
        catch (Exception e) { return "FAILED " + e.Message; }
        finally { cap.Dispose(); W.DestroyWindow(test); }
    }
    static string OverlaySelfCapture(IntPtr mon, string dir)
    {
        var sc = NewScene(W.DpiScale(mon));
        using (var ov = new Overlay(sc, mon, Backdrop.Snapshot, false))
        {
            if (!ov.ShowCloaked()) return "skipped (could not cloak)";
            ov.DrawFor(0.9, t => { if (t > 0.5) sc.Aim(true, Deg(315), t); });
            var g = ov.Eng.G;
            var cap = new WindowCapture();
            try
            {
                if (!cap.Start(g, ov.Hwnd)) return "capture start failed: " + cap.Error;
                Tex sharp = g.Texture(ov.CW, ov.CH, Dx.FMT_B8G8R8A8, false, true, Dx.USAGE_DEFAULT, 0, IntPtr.Zero, 0);
                Tex snap = g.Texture(ov.CW, ov.CH, Dx.FMT_B8G8R8A8, false, true, Dx.USAGE_DEFAULT, 0, IntPtr.Zero, 0);
                var rect = new W.RECT { L = ov.X, T = ov.Y, R = ov.X + ov.CW, B = ov.Y + ov.CH };
                bool got = false, lost;
                var sw = Stopwatch.StartNew();
                while (!got && sw.ElapsedMilliseconds < 1500)
                {
                    ov.DrawFor(0.05, null);
                    got = cap.Poll(g, sharp, snap, rect, out lost);
                }
                if (!got) return "no frame of the overlay window";
                var st = g.Staging(ov.CW, ov.CH);
                g.Copy(st, sharp);
                var px = new byte[ov.CW * ov.CH * 4];
                g.Read(st, px, true);
                int lit = 0;
                for (int i = 0; i < px.Length; i += 4 * 7) if (px[i] + px[i + 1] + px[i + 2] > 60) lit++;
                string png = Path.Combine(dir, "probe-overlay-window.png");
                SavePng(px, ov.CW, ov.CH, 0, 0, ov.CW, ov.CH, png);
                return (lit > 1000 ? "OK, the glass reaches DWM on the layered click-through window" : "window captured but nearly empty (" + lit + ")") + " -> " + png;
            }
            finally { cap.Dispose(); }
        }
    }

    static string LivePipeline(IntPtr mon, IntPtr inst, string dir)
    {
        var sc = NewScene(W.DpiScale(mon));
        using (var ov = new Overlay(sc, mon, Backdrop.Window, false))
        {
            IntPtr test = W.CreateWindowEx(W.WS_EX_TOOLWINDOW | W.WS_EX_NOACTIVATE, "LiquidTrialProbe", "LiquidTrial live probe", W.WS_POPUP, ov.X, ov.Y, ov.CW, ov.CH, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
            try
            {
                int on = 1, cloaked = 0;
                W.DwmSetWindowAttribute(test, 13, ref on, 4);
                if (W.DwmGetWindowAttribute(test, 14, out cloaked, 4) != 0 || cloaked == 0) return "skipped (could not cloak the test window)";
                probeFrame = 0;
                W.ShowWindow(test, W.SW_SHOWNOACTIVATE);
                W.UpdateWindow(test);
                if (!ov.Pin(test)) return "capture start failed";
                var sw = Stopwatch.StartNew();
                int fresh = 0;
                double last = 0;
                sc.OpenNow(0);
                while (sw.Elapsed.TotalSeconds < 1.5)
                {
                    W.MSG msg;
                    for (int nm = 0; nm < 256 && W.PeekMessage(out msg, IntPtr.Zero, 0, 0, W.PM_REMOVE); nm++) { W.TranslateMessage(ref msg); W.DispatchMessage(ref msg); }
                    double t = sw.Elapsed.TotalSeconds;
                    if (t - last > 0.033) { last = t; probeFrame++; W.InvalidateRect(test, IntPtr.Zero, false); W.UpdateWindow(test); }
                    if (ov.PollOnce()) fresh++;
                    if (t > 0.5) sc.Aim(true, Deg(315), t);
                    sc.Step(t, 1 / 60f);
                    System.Threading.Thread.Sleep(5);
                }
                var g = ov.Eng.G;
                Tex kb = g.Target(ov.CW, ov.CH), frame = g.Target(ov.CW, ov.CH), st = g.Staging(ov.CW, ov.CH);
                ov.Eng.Render(kb, sw.Elapsed.TotalSeconds, 1 / 60f, null);
                g.Over(frame, ov.Eng.Sharp, kb, 0, 0);
                g.Copy(st, frame);
                var px = new byte[ov.CW * ov.CH * 4];
                g.Read(st, px, true);
                string png = Path.Combine(dir, "probe-live-window-capture.png");
                SavePng(px, ov.CW, ov.CH, 0, 0, ov.CW, ov.CH, png);
                return (fresh > 10 ? "OK" : "few frames") + ": " + fresh + " live frames in 1.5 s from " + probeFrame + " repaints, glass rendered over them -> " + png;
            }
            finally { probeFrame = -1; W.DestroyWindow(test); }
        }
    }

    // ---------------------------------------------------------------- --selfcheck
    static Bitmap contentPic;
    static W.WndProc contentProc;

    static IntPtr ContentProc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        if (m == W.WM_PAINT)
        {
            var ps = Marshal.AllocHGlobal(128);
            IntPtr dc = W.BeginPaint(h, ps);
            if (contentPic != null) using (var g = Graphics.FromHdc(dc)) g.DrawImageUnscaled(contentPic, 0, 0);
            W.EndPaint(h, ps);
            Marshal.FreeHGlobal(ps);
            return IntPtr.Zero;
        }
        if (m == W.WM_MOUSEACTIVATE) return (IntPtr)3;                     // MA_NOACTIVATE
        return W.DefWindowProc(h, m, w, l);
    }

    /// A plain non-activating, non-topmost popup showing `pic`; shown without activation and painted now.
    static IntPtr ContentWindow(Bitmap pic, int x, int y)
    {
        contentPic = pic;
        contentProc = ContentProc;
        var wc = new W.WNDCLASSEX { cbSize = Marshal.SizeOf(typeof(W.WNDCLASSEX)), lpfnWndProc = contentProc, hInstance = W.GetModuleHandle(IntPtr.Zero), lpszClassName = "LiquidTrialContent" };
        W.RegisterClassEx(ref wc);
        IntPtr h = W.CreateWindowEx(W.WS_EX_TOOLWINDOW | W.WS_EX_NOACTIVATE, "LiquidTrialContent", "LiquidTrial selfcheck backdrop", W.WS_POPUP, x, y, pic.Width, pic.Height, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        if (h == IntPtr.Zero) return h;
        W.ShowWindow(h, W.SW_SHOWNOACTIVATE);
        W.UpdateWindow(h);
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 250)                                 // let DWM put it on screen before the grab
        {
            W.MSG msg;
            while (W.PeekMessage(out msg, IntPtr.Zero, 0, 0, W.PM_REMOVE)) { W.TranslateMessage(ref msg); W.DispatchMessage(ref msg); }
            System.Threading.Thread.Sleep(10);
        }
        return h;
    }

    /// Wallpaper gradient + a white page with text and the red/green figure, sized to the overlay.
    static Bitmap SelfCheckPicture(int w, int h, float k)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            using (var lg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(255, 245, 140, 60), Color.FromArgb(255, 60, 110, 245), 35f))
            {
                var cb = new ColorBlend(3);
                cb.Colors = new[] { Color.FromArgb(255, 245, 140, 60), Color.FromArgb(255, 200, 60, 170), Color.FromArgb(255, 60, 110, 245) };
                cb.Positions = new[] { 0f, 0.5f, 1f };
                lg.InterpolationColors = cb;
                g.FillRectangle(lg, 0, 0, w, h);
            }
            int pw = (int)Math.Round(640 * k), ph = (int)Math.Round(900 * k);
            var page = Desk.PagePixels(pw, ph, k);
            using (var pb = new Bitmap(pw, ph, PixelFormat.Format32bppArgb))
            {
                var bd = pb.LockBits(new Rectangle(0, 0, pw, ph), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(page, 0, bd.Scan0, page.Length);
                pb.UnlockBits(bd);
                // page from x = 82k; scrolled so the first figure sits behind the left half of the disc
                g.DrawImage(pb, new Rectangle((int)(82 * k), 0, pw, h), new Rectangle(0, (int)(150 * k), pw, h), GraphicsUnit.Pixel);
            }
        }
        return bmp;
    }

    public static int SelfCheck(string dir)
    {
        double idle = W.IdleSeconds();
        if (idle < 120 && Environment.GetEnvironmentVariable("LT_FORCE") != "1") { Log.Line("selfcheck: skipped, the PC is in use (idle " + idle.ToString("0") + " s < 120 s)"); return 2; }
        Directory.CreateDirectory(dir);
        var mon = W.PrimaryMonitor();
        var sc = NewScene(W.DpiScale(mon));
        int[] shot = null;
        bool aborted = false;
        // put it over a real window (content behind the glass), not the bare desktop
        int cw = (int)Math.Round(Scene.LW * sc.K), ch = (int)Math.Round(Scene.LH * sc.K), ax = int.MinValue, ay = int.MinValue;
        W.RECT full, wr;
        var wa = W.WorkArea(mon, out full);
        string over = "bottom centre";
        for (int gy = 1; gy < 6 && ax == int.MinValue; gy++)
            for (int gx = 1; gx < 6 && ax == int.MinValue; gx++)
            {
                IntPtr hw = WindowCapture.WindowUnder(wa.L + wa.W * gx / 6, wa.T + wa.H * gy / 6, IntPtr.Zero);
                if (hw == IntPtr.Zero || !W.GetWindowRect(hw, out wr) || wr.W < cw / 2 || wr.H < ch / 2) continue;
                ax = (wr.L + wr.R) / 2 - cw / 2; ay = (wr.T + wr.B) / 2 - ch / 2;
                over = "centred on a " + wr.W + "x" + wr.H + " window";
            }
        IntPtr own = IntPtr.Zero;
        Bitmap pic = null;
        if (ax == int.MinValue)
        {
            // nothing open on screen: show our own content (wallpaper + page + figure) under the overlay,
            // non-activating and not topmost, for the ~3 s of the check only
            ax = wa.L + (wa.W - cw) / 2; ay = wa.B - ch;
            pic = SelfCheckPicture(cw, ch, sc.K);
            own = ContentWindow(pic, ax, ay);
            over = own != IntPtr.Zero ? "over our own content window (nothing else open)" : "bottom centre (no content)";
        }
        try
        {
        using (var ov = new Overlay(sc, mon, Backdrop.Snapshot, true, ax, ay))
        {
            ov.Run(t =>
            {
                if (W.IdleSeconds() < 3) { aborted = true; W.ShowWindow(ov.Hwnd, W.SW_HIDE); return false; }   // someone is back: vanish
                if (t > 0.8 && !sc.Aiming) sc.Aim(true, Deg(315), 0.8);
                if (shot == null && t > 1.7) shot = ov.GrabSelf();
                return t < 2.3;
            });
            if (shot != null && !aborted) SavePng(shot, ov.CW, ov.CH, Path.Combine(dir, "selfcheck-onscreen.png"));
            Log.Line("selfcheck: placed " + over + " at " + ov.X + "," + ov.Y);
            Log.Line("selfcheck: " + (aborted ? "aborted (input detected), window hidden" : "overlay shown ~2.6 s, never activated") + (shot != null && !aborted ? ", screenshot " + Path.Combine(dir, "selfcheck-onscreen.png") : "") + ", rebuilds " + ov.Rebuilds);
            Log.Line("selfcheck: foreground window unchanged: " + (W.GetForegroundWindow() != ov.Hwnd && W.GetForegroundWindow() != own));
        }
        }
        finally
        {
            if (own != IntPtr.Zero) { W.DestroyWindow(own); W.UnregisterClass("LiquidTrialContent", W.GetModuleHandle(IntPtr.Zero)); }
            if (pic != null) pic.Dispose();
        }
        return aborted ? 3 : 0;
    }
}
