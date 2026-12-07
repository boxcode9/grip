// Octo - --render / --gpurender: the short-lived overlays drawn by the GPU, over the sample desktop:
// gpu-quick-*.png (the quick menu: empty, aimed, gliding with its liquid tail, opening), gpu-hud-*.png
// (the status capsule of the popup and the tray card) and gpu-ring-*.png (the pointer ring), at glass
// 0 / 35 / 100.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

static partial class Preview
{
    static void RenderGpuOverlays(string outDir)
    {
        if (!GpuHost.Available) return;
        int lv0 = (int)Math.Round(Glass.Level * 100), fr0 = Glass.FrostPct;
        try
        {
            string[] labels = QuickLabels();
            foreach (int lv in new[] { 0, 35, 100 })
            {
                Glass.Configure(lv, false, -1);
                foreach (float k in new[] { 1f, 1.5f })
                {
                    string at = "-g" + lv + (k == 1f ? "" : "@1.5x");
                    GpuQuick(outDir, "gpu-quick-aimed" + at, labels, 2, Settled(2), k, 1);
                    GpuHud(outDir, "gpu-hud" + at, Osd.Content("Couch mode on", "Playnite Fullscreen  ·  PC stays awake", TrayArt.Pad, null), k, 1, 1);
                }
                GpuRing(outDir, "gpu-ring-g" + lv, 1f);
            }
            Glass.Configure(35, false, -1);
            GpuQuick(outDir, "gpu-quick-empty", labels, -1, Settled(-1), 1f, 1);
            GpuQuick(outDir, "gpu-quick-aimed-up", labels, 0, Settled(0), 1f, 1);
            GpuQuick(outDir, "gpu-quick-aimed-upleft", labels, 7, Settled(7), 1f, 1);
            // gliding from slot 1 to slot 2: the lens is a drop with a tail
            var glide = Settled(2);
            glide.Angle = QuickMenuOverlay.SlotAngle(1) + 0.55f * (QuickMenuOverlay.SlotAngle(2) - QuickMenuOverlay.SlotAngle(1));
            glide.Trail = 0.30f; glide.Stretch = 0.16f; glide.Pop[2] = 0.6f; glide.Pop[1] = 0.3f; glide.Hub = 0.5f;
            GpuQuick(outDir, "gpu-quick-gliding", labels, 2, glide, 1f, 1);
            // opening: smaller, half there
            var open = Settled(2);
            open.Scale = 0.94f;
            GpuQuick(outDir, "gpu-quick-opening", labels, 2, open, 1f, 0.5f);
            GpuHud(outDir, "gpu-hud-one-line", Osd.Content("Saved", "", TrayArt.Pad, null), 1f, 1, 1);
            GpuHud(outDir, "gpu-hud-opening", Osd.Content("Couch mode on", "Playnite Fullscreen  ·  PC stays awake", TrayArt.Pad, null), 1f, 0.5f, 0.9f);
            GpuHudMorph(outDir, "gpu-hud-morph", Osd.Content("Couch mode on", "Playnite Fullscreen  ·  PC stays awake", TrayArt.Pad, null), 1f);
            GpuHudDrops(outDir);
        }
        catch (Exception ex) { Log.Write("app", "GPU overlay previews failed: " + ex); }
        finally { Glass.Configure(lv0, false, fr0); }
    }

    static QuickMotion Settled(int sel)
    {
        var m = new QuickMotion();
        if (sel >= 0) { m.Pop[sel] = 1; m.Angle = QuickMenuOverlay.SlotAngle(sel); m.Lens = 1; }
        return m;
    }

    static void GpuQuick(string outDir, string name, string[] labels, int sel, QuickMotion m, float k, float opacity)
    {
        int S = (int)(QuickMenuOverlay.Logical * k), W = (int)(620 * k), H = (int)(520 * k);
        var win = new Rectangle((W - S) / 2, (H - S) / 2, S, S);
        var v = new QuickView { Sel = sel };
        for (int i = 0; i < 8; i++) v.Labels[i] = labels[i];
        using (var screen = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, W, H, 14f * k);
            using (var menu = QuickMenuOverlay.RenderGpu(v, m, S, k, Cut(screen, win), opacity))
            {
                if (menu == null) return;
                using (var g = Graphics.FromImage(screen)) g.DrawImage(menu, win.X, win.Y, S, S);
            }
            screen.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    static void GpuHud(string outDir, string name, HudArt.Card c, float k, float opacity, float scale)
    {
        SizeF cap = HudArt.Measure(c, k, 560 * k);
        Size ws = HudArt.WindowSize(cap, k);
        int W = ws.Width + (int)(80 * k), H = ws.Height + (int)(40 * k);
        var win = new Rectangle((W - ws.Width) / 2, (int)(10 * k), ws.Width, ws.Height);
        using (var screen = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, W, H, 14f * k);
            using (var card = HudArt.RenderGpu(c, cap, k, Cut(screen, win), opacity, scale))
            {
                if (card == null) return;
                using (var g = Graphics.FromImage(screen)) g.DrawImage(card, win.X, win.Y, win.Width, win.Height);
            }
            screen.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    // the popup growing out of its symbol: six moments, one under the other
    static void GpuHudMorph(string outDir, string name, HudArt.Card c, float k)
    {
        SizeF cap = HudArt.Measure(c, k, 560 * k);
        Size ws = HudArt.WindowSize(cap, k);
        float[] ts = { 0.03f, 0.08f, 0.14f, 0.22f, 0.34f, 0.7f };          // seconds into the show
        int W = ws.Width + (int)(80 * k), rowH = (int)(cap.Height + 34 * k), H = rowH * ts.Length + (int)(40 * k);
        using (var screen = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, W, H, 14f * k);
            for (int i = 0; i < ts.Length; i++)
            {
                var win = new Rectangle((W - ws.Width) / 2, (int)(6 * k) + i * rowH, ws.Width, ws.Height);
                float grow = Lg.SpringStep(ts[i], 0.40f, 0.84f), a = Theme.EaseOutCubic(Math.Min(1f, ts[i] * 1000f / 120f));
                float sc = 0.84f + 0.16f * Lg.SpringStep(ts[i], 0.40f, 0.66f);
                using (var card = HudArt.RenderGpu(c, cap, k, Cut(screen, win), a, sc, cap.Height + (cap.Width - cap.Height) * grow))
                {
                    if (card == null) return;
                    using (var g = Graphics.FromImage(screen)) g.DrawImage(card, win.X, win.Y, win.Width, win.Height);
                }
            }
            screen.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    // the popup dropping from the top edge of the screen and going back up into it (Droplet): film
    // strips over the sample desktop. The top of every cell is the top of the monitor; each cell is one
    // frame of the frame program the render thread plays, at the time written under it.
    static void GpuHudDrops(string outDir)
    {
        var two = Osd.Content("Couch mode on", "Playnite Fullscreen", TrayArt.Pad, null);
        var one = Osd.Content("Mics muted", "", Color.Empty, null);
        float[] drop = { 0.03f, 0.08f, Droplet.SwellSec, 0.18f, 0.235f, Droplet.LandAt, Droplet.LandAt + 0.035f, Droplet.LandAt + 0.09f, Droplet.LandAt + 0.17f, 1f };
        float[] rise = { 0f, 0.03f, 0.07f, Droplet.LiftAt, 0.15f, 0.19f, 0.22f, 0.25f, Droplet.LeaveSec };
        GpuHudDrop(outDir, "gpu-hud-drop", two, 1f, DropPlay.Appear, drop, 5, 0, false);
        GpuHudDrop(outDir, "gpu-hud-rise", two, 1f, DropPlay.Leave, rise, 5, 0, false);
        GpuHudDrop(outDir, "gpu-hud-drop@1.5x", two, 1.5f, DropPlay.Appear, drop, 5, 0, false);
        GpuHudDrop(outDir, "gpu-hud-rise@1.5x", two, 1.5f, DropPlay.Leave, rise, 5, 0, false);
        GpuHudDrop(outDir, "gpu-hud-drop-one-line", one, 1f, DropPlay.Appear, drop, 5, 0, false);
        // the hard case for glass: a white page full of text behind it
        GpuHudDrop(outDir, "gpu-hud-drop-page", two, 1f, DropPlay.Appear, drop, 5, 0, true);
        GpuHudDrop(outDir, "gpu-hud-rise-page", two, 1f, DropPlay.Leave, rise, 5, 0, true);
        // every frame a 180 Hz display shows of the fall, the landing and the lift-off (cells cut to the drop)
        var each = new float[72];
        for (int i = 0; i < each.Length; i++) each[i] = i / 180f;
        GpuHudDrop(outDir, "gpu-hud-drop-180hz", two, 1.5f, DropPlay.Appear, each, 12, 150, false);
        var back = new float[50];
        for (int i = 0; i < back.Length; i++) back[i] = i / 180f;
        GpuHudDrop(outDir, "gpu-hud-rise-180hz", two, 1.5f, DropPlay.Leave, back, 10, 150, false);
    }

    // perRow cells a row; cut > 0: only the middle `cut` logical px of each cell (the drop itself);
    // page: over the white sample window instead of the colourful backdrop
    static void GpuHudDrop(string outDir, string name, HudArt.Card c, float k, int mode, float[] times, int perRow, int cut, bool page)
    {
        SizeF cap = HudArt.Measure(c, k, 560 * k);
        int rows = (int)Math.Round((Osd.TopGap - HudArt.MTop) * k);           // Osd.Place: the window starts this far under the edge
        Size ws = HudArt.DropWindow(cap, k, rows);
        int cw = cut > 0 ? Math.Min(ws.Width, (int)(cut * k)) : ws.Width, cx0 = (ws.Width - cw) / 2;
        int label = 20, gap = 2, n = times.Length, lines = (n + perRow - 1) / perRow;
        int W = perRow * (cw + gap) - gap, H = lines * (ws.Height + label + gap) - gap;
        float sec = mode == DropPlay.Appear ? Droplet.AppearSec(HudArt.DropCapsule(cap, k, rows)) : Droplet.LeaveSec;
        using (var sheet = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        using (var screen = new Bitmap(ws.Width, ws.Height, PixelFormat.Format32bppArgb))
        using (var font = new Font("Segoe UI", 11f, GraphicsUnit.Pixel))
        {
            using (var g = Graphics.FromImage(screen))
            {
                if (page) Desktop(g, ws.Width, ws.Height, 14f * k);
                else using (var busy = GlassBackdrop(ws.Width, ws.Height, k)) g.DrawImageUnscaled(busy, 0, 0);
            }
            int[] behind = Cut(screen, new Rectangle(0, 0, ws.Width, ws.Height));
            using (var g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.FromArgb(24, 24, 26));
                for (int i = 0; i < n; i++)
                {
                    int x = (i % perRow) * (cw + gap), y = (i / perRow) * (ws.Height + label + gap);
                    float t = Math.Min(times[i], sec);
                    using (var frame = HudArt.RenderDrop(c, cap, k, rows, behind, mode, t))
                    {
                        if (frame == null) return;
                        g.SetClip(new Rectangle(x, y, cw, ws.Height));
                        g.DrawImageUnscaled(screen, x - cx0, y);
                        g.DrawImageUnscaled(frame, x - cx0, y);
                        g.ResetClip();
                    }
                    string text = (int)Math.Round(t * 1000) + " ms" + (cut > 0 ? "" : mode == DropPlay.Appear && t >= sec ? "  at rest" : mode == DropPlay.Leave && t >= sec ? "  gone" : "");
                    g.DrawString(text, font, Brushes.White, x + 4, y + ws.Height + 3);
                }
            }
            sheet.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    // the pulse at four moments, side by side
    static void GpuRing(string outDir, string name, float k)
    {
        int S = (int)(PointerRing.Logical * k);
        float[] ts = { 0.06f, 0.16f, 0.4f, 0.8f };
        using (var screen = new Bitmap(S * ts.Length, S, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, screen.Width, S, 14f * k);
            for (int i = 0; i < ts.Length; i++)
            {
                var win = new Rectangle(i * S, 0, S, S);
                using (var ring = PointerRing.RenderGpu(S, ts[i], k, Cut(screen, win)))
                {
                    if (ring == null) return;
                    using (var g = Graphics.FromImage(screen)) g.DrawImage(ring, win.X, win.Y, S, S);
                }
            }
            screen.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    /// The pixels of a picture under a window (what GrabPixels would give on the real screen).
    static int[] Cut(Bitmap screen, Rectangle win)
    {
        using (var part = screen.Clone(win, PixelFormat.Format32bppArgb)) return Glass.Pixels(part, PixelFormat.Format32bppArgb);
    }
}
