// Octo - self-test checks for the glass popups (Osd HUD, quick menu, pointer ring, tray icon, tray card).
// Offscreen only: nothing is shown, no input.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

static partial class SelfTest
{
    static partial void ChecksOverlays()
    {
        // ---- springs (pure)
        Check("overlays: spring starts at 0, settles at 1", Lg.SpringStep(0, 0.4f, 0.6f) == 0 && Math.Abs(Lg.SpringStep(3, 0.4f, 0.6f) - 1) < 0.002f, null);
        float peak = 0;
        for (int i = 1; i < 100; i++) peak = Math.Max(peak, Lg.SpringStep(i / 100f, 0.42f, 0.56f));
        Check("overlays: spring overshoots a little (Apple bounce)", peak > 1.04f && peak < 1.2f, peak.ToString("0.000"));

        // ---- symbols
        string[] defaults = new string[8];
        bool allMapped = true;
        for (int i = 0; i < 8; i++)
        {
            string label, err;
            PadConfig.ParseQuick(PadConfig.QuickDefaults[i], out label, out err);
            defaults[i] = label;
            if (Lg.GlyphFor(label) == Theme.IcoMore) allMapped = false;
        }
        Check("quick menu: every default slot has its own symbol", allMapped, string.Join(", ", defaults));
        Check("quick menu: symbols fit", Lg.GlyphFor("Screenshot") == Theme.IcoCamera && Lg.GlyphFor("Mute mics") == Theme.IcoMicOff &&
              Lg.GlyphFor("Couch mode") == Theme.IcoTv && Lg.GlyphFor("Lossless Scaling") == Theme.IcoScale &&
              Lg.GlyphFor("Close window") == Theme.IcoClose && Lg.GlyphFor("Switch window") == Lg.IcoTaskView, null);
        Check("quick menu: unknown label -> neutral symbol, empty -> none", Lg.GlyphFor("Frobnicate") == Theme.IcoMore && Lg.GlyphFor("  ") == null, null);
        Check("popup: symbol from the title", Osd.IconFor("Couch mode on") == Theme.IcoTv && Osd.IconFor("Mics muted") == Theme.IcoMicOff &&
              Osd.IconFor("Couldn't start Playnite") == Theme.IcoWarning && Osd.IconFor("Lossless Scaling on") == Theme.IcoScale, null);

        // ---- popup content + layout
        var on = Osd.Content("Couch mode on", "x", TrayArt.Pad, null);
        var off = Osd.Content("Couch mode off", "x", TrayArt.Paused, null);
        var err2 = Osd.Content("Couldn't start Playnite", "x", TrayArt.Paused, null);
        Check("popup: state colour is a dot on 'on' states only", on.Accent.ToArgb() == TrayArt.Pad.ToArgb() && off.Accent.A == 0 && err2.Accent.A == 0, null);
        Check("popup: symbols are white, errors orange", on.GlyphColor.ToArgb() == Color.White.ToArgb() && err2.GlyphColor.ToArgb() == Theme.Mac.Orange.ToArgb(), null);
        SizeF one = HudArt.Measure(Osd.Content("Lossless Scaling on", "", TrayArt.Scaling, null), 1f, 560);
        SizeF two = HudArt.Measure(on, 1f, 560);
        SizeF huge = HudArt.Measure(Osd.Content("A very long title " + new string('x', 200), "", TrayArt.Pad, null), 1f, 560);
        SizeF big = HudArt.Measure(Osd.Content("Lossless Scaling on", "", TrayArt.Scaling, null), 1.5f, 840);
        Check("popup: one line is a shorter capsule than two", one.Height < two.Height && one.Width >= HudArt.MinW, one + " " + two);
        Check("popup: width capped, scales with k", huge.Width <= 560 && Math.Abs(big.Height - one.Height * 1.5f) <= 1.01f && big.Width > one.Width * 1.4f, huge + " " + big);
        var wa = new Rectangle(1920, 0, 2560, 1400);
        Rectangle pw = Osd.Place(wa, two, 1f);
        RectangleF pc = HudArt.CapsuleIn(two, 1f);
        Check("popup: top-centre of the pointer's screen, clear of the taskbar", Math.Abs(pw.X + pc.X + two.Width / 2 - (wa.X + wa.Width / 2)) <= 1 &&
              Math.Abs(pw.Y + pc.Y - (wa.Y + Osd.TopGap)) <= 1 && pw.Y >= wa.Y && pw.Bottom < wa.Bottom - 1000, pw.ToString());
        using (var card = HudArt.Render(on, two, 1f, null, 0.5f))
        {
            Color mid = card.GetPixel((int)(pc.X + two.Width * 0.6f), (int)(pc.Y + 4)), corner = card.GetPixel(1, 1);
            Check("popup: glass capsule is opaque, its window corner clear", mid.A > 240 && corner.A < 8, mid + " " + corner);
        }

        // ---- quick menu
        var qv = new QuickView { Sel = 2 };
        for (int i = 0; i < 8; i++) qv.Labels[i] = defaults[i];
        var pop = new float[8];
        pop[2] = 1;
        using (var bmp = QuickMenuOverlay.Render(qv, pop, 460, 1f))
        {
            float c = 230;
            Color centre = bmp.GetPixel(230, 230), corner = bmp.GetPixel(2, 2);
            PointF lensAt = new PointF(c + QuickMenuOverlay.SlotR + 30, c);           // lens rim area, right slot (no label there)
            PointF restAt = new PointF(c - QuickMenuOverlay.SlotR - 30, c);           // same spot on the left slot
            float lensL = Bright(bmp.GetPixel((int)lensAt.X, (int)lensAt.Y)), restL = Bright(bmp.GetPixel((int)restAt.X, (int)restAt.Y));
            Check("quick menu: disc opaque, corners clear", centre.A > 240 && corner.A < 8, centre + " " + corner);
            Check("quick menu: the picked slot's lens is brighter glass", lensL > restL + 0.04f, lensL.ToString("0.00") + " vs " + restL.ToString("0.00"));
        }
        using (var a = QuickMenuOverlay.Render(new QuickView { Labels = qv.Labels, Sel = -1 }, new float[8], 460, 1.5f))
            Check("quick menu: renders at 150 % with nothing picked", a.Width == 460 && a.GetPixel(230, 230).A > 240, null);
        Check("quick menu: slot angles (0 = up, clockwise)", Math.Abs(QuickMenuOverlay.SlotAngle(0) + Math.PI / 2) < 1e-5 && Math.Abs(QuickMenuOverlay.SlotAngle(2)) < 1e-5, null);

        // ---- pointer ring
        float rIn = PointerRing.Radius(0.02f), rEnd = PointerRing.Radius(0.6f), rMin = 999;
        for (int i = 0; i <= 60; i++) rMin = Math.Min(rMin, PointerRing.Radius(i / 100f));
        Check("pointer ring: springs in onto the pointer with a little overshoot", rIn > 80 && Math.Abs(rEnd - 30) < 2.5f && rMin < 29, rIn + " " + rEnd + " " + rMin);
        Check("pointer ring: fades in fast, gone at the end", PointerRing.Alpha(0.1f) > 0.99f && PointerRing.Alpha(1f) < 0.01f && PointerRing.Alpha(0f) < 0.01f, null);
        using (var r = PointerRing.Render(220, 0.5f, 1f))
        {
            float rr = PointerRing.Radius(0.5f);
            Color band = r.GetPixel(110 + (int)Math.Round(rr), 110), hole = r.GetPixel(110, 110);
            Check("pointer ring: a ring round a clear centre", band.A > 200 && hole.A == 0, band + " " + hole);
        }
        using (var gl = RingGlass.Build(null, new Rectangle(0, 0, 220, 220), 220, 1f))
        using (var r = PointerRing.Render(220, 0.5f, 1f, gl))
        {
            Color band = r.GetPixel(110 + (int)Math.Round(PointerRing.Radius(0.5f)), 110);
            Check("pointer ring: settled ring is one cached glass piece, solid = opaque grey", band.A > 200 && band.R > 60 && band.R < 160 && gl.Settled != null && gl.Settled.Width < 110, band + " " + gl.Settled.Width);
        }
        int lv0 = (int)Math.Round(Glass.Level * 100);
        bool solid0 = Glass.Solid;
        using (var bright = Stripes(400, 400))
        {
            var win = new Rectangle(90, 90, 220, 220);
            float clearL, tintL;
            Glass.Configure(0, false);
            using (var src = GlassSource.FromImage(bright, new Rectangle(0, 0, 400, 400), 5f))
            using (var gl = RingGlass.Build(src, win, 220, 1f)) clearL = MeanLum(gl.Settled);
            Glass.Configure(100, false);
            using (var src = GlassSource.FromImage(bright, new Rectangle(0, 0, 400, 400), 5f))
            using (var gl = RingGlass.Build(src, win, 220, 1f)) tintL = MeanLum(gl.Settled);
            Glass.Configure(lv0, solid0);
            Check("pointer ring: Liquid glass, tint follows the glass level (clear lighter than tinted)", clearL > tintL + 0.04f, clearL.ToString("0.00") + " vs " + tintL.ToString("0.00"));

            // per pulse: the glass is made once; frames only draw it (no engine work, quick)
            using (var src = GlassSource.FromImage(bright, new Rectangle(0, 0, 400, 400), 5f))
            {
                long before = LiquidEngine.CachedBytes;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var gl = RingGlass.Build(src, win, 220, 1f))
                {
                    double build = sw.Elapsed.TotalMilliseconds;
                    long afterBuild = LiquidEngine.CachedBytes;
                    using (var cv = new Bitmap(220, 220, PixelFormat.Format32bppPArgb))
                    {
                        sw.Restart();
                        for (int i = 0; i < 30; i++)
                            using (var g = Graphics.FromImage(cv)) { g.Clear(Color.Transparent); PointerRing.Draw(g, 220, i / 30f, 1f, gl); }
                        double frame = sw.Elapsed.TotalMilliseconds / 30;
                        Check("pointer ring: glass built once per pulse, frames draw it (<= 5 ms, nothing left in the engine's cache)",
                              frame <= 5 && LiquidEngine.CachedBytes == afterBuild && afterBuild <= before,
                              "build " + build.ToString("0.0") + " ms, frame " + frame.ToString("0.00") + " ms, cache " + before + " -> " + afterBuild + " -> " + LiquidEngine.CachedBytes);
                    }
                }
            }

            // ---- the engine's cache gives back what each surface built over its snapshot
            var hc = Osd.Content("Couch mode on", "Playnite Fullscreen", TrayArt.Pad, null);
            SizeF hcap = HudArt.Measure(hc, 1f, 360);
            Size hws = HudArt.WindowSize(hcap, 1f);
            using (var src = GlassSource.FromImage(bright, new Rectangle(0, 0, 400, 400), 18f))
            using (HudArt.Render(hc, hcap, 1f, src, new Rectangle(0, 10, hws.Width, hws.Height))) { }
            long h0 = LiquidEngine.CachedBytes;
            for (int i = 0; i < 6; i++)
                using (var src = GlassSource.FromImage(bright, new Rectangle(0, 0, 400, 400), 18f))
                using (HudArt.Render(hc, hcap, 1f, src, new Rectangle(i, 10, hws.Width, hws.Height))) { }
            Check("popup / tray card: closing gives the glass back to the engine (cache doesn't grow)", LiquidEngine.CachedBytes <= h0, h0 + " -> " + LiquidEngine.CachedBytes);
            long r0 = LiquidEngine.CachedBytes;
            for (int i = 0; i < 6; i++)
                using (var src = GlassSource.FromImage(bright, new Rectangle(0, 0, 400, 400), 5f))
                using (RingGlass.Build(src, new Rectangle(80 + i, 80, 220, 220), 220, 1f)) { }
            Check("pointer ring: closing gives the glass back to the engine", LiquidEngine.CachedBytes <= r0, r0 + " -> " + LiquidEngine.CachedBytes);

            // ---- popup text floor: Clear glass over a bright screen only
            Check("popup: text floor only for Clear-ish glass over bright screens (~0.35 at Clear, 0 at the default)",
                  Math.Abs(HudArt.TextFloor(true, 0.95f, 0f) - 0.35f) < 0.01f && HudArt.TextFloor(true, 0.95f, Glass.DefaultLevel / 100f) == 0 &&
                  HudArt.TextFloor(true, 0.2f, 0f) == 0 && HudArt.TextFloor(false, 0.95f, 0f) == 0 && HudArt.TextFloor(true, 0.95f, 0.15f) > 0.1f,
                  HudArt.TextFloor(true, 0.95f, 0.15f).ToString("0.00"));
            Glass.Configure(0, false);
            float darkFloor, plain;
            using (var white = new Bitmap(400, 120, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(white)) g.Clear(Color.White);
                var wc = Osd.Content("Couch mode on", "Playnite Fullscreen  ·  PC stays awake", TrayArt.Pad, null);
                SizeF wcap = HudArt.Measure(wc, 1f, 360);
                Size wws = HudArt.WindowSize(wcap, 1f);
                RectangleF wci = HudArt.CapsuleIn(wcap, 1f);
                int sx = (int)(wci.X + wcap.Width - 30), sy = (int)(wci.Y + wcap.Height / 2);    // right end: glass, no text
                using (var src = GlassSource.FromImage(white, new Rectangle(0, 0, 400, 120), 18f))
                using (var card = HudArt.Render(wc, wcap, 1f, src, new Rectangle(0, 0, wws.Width, wws.Height))) darkFloor = Bright(card.GetPixel(sx, sy));
                using (var src = GlassSource.FromImage(white, new Rectangle(0, 0, 400, 120), 18f))
                using (var back = src.Under(new Rectangle(0, 0, wws.Width, wws.Height)))
                {
                    using (var card = HudArt.Render(wc, wcap, 1f, back, 0.2f)) plain = Bright(card.GetPixel(sx, sy));   // same glass, told it's dark behind
                    LiquidEngine.Release(back);
                }
            }
            Glass.Configure(lv0, solid0);
            Check("popup: Clear glass over a white screen is dimmed behind the text", darkFloor < plain - 0.05f, darkFloor.ToString("0.00") + " vs " + plain.ToString("0.00"));
        }

        // ---- quick menu lens: cross-fades between slots, shows the labels under it enlarged
        int ba, bb;
        float bf;
        QuickMenuOverlay.Between(QuickMenuOverlay.SlotAngle(2) + (float)(Math.PI / 8), out ba, out bb, out bf);
        bool half = ba == 2 && bb == 3 && Math.Abs(bf - 0.5f) < 0.001f;
        QuickMenuOverlay.Between(QuickMenuOverlay.SlotAngle(7) + (float)(Math.PI / 16), out ba, out bb, out bf);
        bool wrap = ba == 7 && bb == 0 && Math.Abs(bf - 0.25f) < 0.001f;
        QuickMenuOverlay.Between(QuickMenuOverlay.SlotAngle(0) - (float)(Math.PI / 16) + (float)(4 * Math.PI), out ba, out bb, out bf);
        bool unwrapped = ba == 7 && bb == 0 && Math.Abs(bf - 0.75f) < 0.001f;
        Check("quick menu: the lens sits between two slots by a fraction (wraps, any turn)", half && wrap && unwrapped, ba + " " + bb + " " + bf);
        Check("quick menu: the lens enlarges about 1.15x", QuickMenuOverlay.LensMag >= 1.12f && QuickMenuOverlay.LensMag <= 1.18f, null);
        using (var screen = Stripes(460, 460))
        using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, 460, 460), 22f))
        using (var fx = new QuickFx())
        {
            fx.Backdrop = src.Under(new Rectangle(0, 0, 460, 460));
            fx.Lum = 0.5f;
            var v = new QuickView { Sel = 2 };
            for (int i = 0; i < 8; i++) v.Labels[i] = defaults[i];
            var m = new QuickMotion { Lens = 1, Hub = 1 };
            m.Pop[2] = 1;
            m.Angle = QuickMenuOverlay.SlotAngle(2);
            using (QuickMenuOverlay.Render(v, m, 460, 1f, fx)) { }
            Check("quick menu: the label under the lens is drawn enlarged (its own sprite, ~1.15x)",
                  fx.MagHot[2] != null && Math.Abs(fx.MagHot[2].Width - fx.Hot[2].Width * QuickMenuOverlay.LensMag) <= 2,
                  fx.MagHot[2] == null ? "none" : fx.MagHot[2].Width + " vs " + fx.Hot[2].Width);
            // gliding from slot 2 to 3: the step across the halfway point changes the frame no more
            // than a step elsewhere (no snap from one lens sprite to the other)
            m.Pop[2] = 0;
            float step = (float)(Math.PI / 4) * 0.02f;
            float before = FrameStep(v, m, fx, QuickMenuOverlay.SlotAngle(2) + (float)(Math.PI / 4) * 0.30f, step);
            float across = FrameStep(v, m, fx, QuickMenuOverlay.SlotAngle(2) + (float)(Math.PI / 4) * 0.49f, step);
            Check("quick menu: lens cross-fades between slots (no snap at the halfway point)", across < before * 1.6f + 0.002f, across.ToString("0.0000") + " vs " + before.ToString("0.0000"));
        }
        using (var screen = Stripes(460, 460))
        using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, 460, 460), 22f))
        {
            var v = new QuickView { Sel = 2 };
            for (int i = 0; i < 8; i++) v.Labels[i] = defaults[i];
            var mq = new QuickMotion { Lens = 1, Hub = 1, Angle = QuickMenuOverlay.SlotAngle(2) };
            mq.Pop[2] = 1;
            using (var fx = new QuickFx())
            {
                fx.Backdrop = src.Under(new Rectangle(0, 0, 460, 460));
                using (QuickMenuOverlay.Render(v, mq, 460, 1f, fx)) { }
            }
            long q0 = LiquidEngine.CachedBytes;
            for (int n = 0; n < 4; n++)
                using (var fx = new QuickFx())
                {
                    fx.Backdrop = src.Under(new Rectangle(n, 0, 460, 460));
                    using (QuickMenuOverlay.Render(v, mq, 460, 1f, fx)) { }
                }
            Check("quick menu: closing gives the glass back to the engine", LiquidEngine.CachedBytes <= q0, q0 + " -> " + LiquidEngine.CachedBytes);
        }

        // ---- tray icon (template): reads as an octopus at 16 px, round dot clear of the arms
        using (var t = TrayArt.Template(16, TrayArt.Dictation, false, Color.Empty, false))
        {
            Color body = t.GetPixel(8, 3);
            bool holes = true;
            foreach (Point e in TrayArt.EyePixels(16, false)) holes &= t.GetPixel(e.X, e.Y).A == 0;
            Check("tray: white template octopus, 1 x 2 eyes cut out", body.A > 240 && body.R > 240 && body.G > 240 && holes && t.GetPixel(7, 5).A > 240 && t.GetPixel(8, 6).A > 240, body.ToString());
            Color inner = t.GetPixel(14, 14), corner = t.GetPixel(12, 12), edgeA = t.GetPixel(12, 14), edgeB = t.GetPixel(14, 12);
            Check("tray: mode dot bottom-right, 4 px, round and anti-aliased", TrayArt.DotSize(16) == 4 && inner.A > 240 && Math.Abs(inner.R - TrayArt.Dictation.R) < 4 &&
                  corner.A > 0 && corner.A < edgeA.A - 60 && edgeA.A == edgeB.A, inner + " corner " + corner.A + " edge " + edgeA.A + "/" + edgeB.A);
        }
        {
            float[] ink = TrayArt.TemplateInk(16);
            float left = 0, right = 0;
            for (int y = 8; y <= 11; y++) { left = Math.Max(left, ink[y * 16]); right = Math.Max(right, ink[y * 16 + 15]); }
            int runs = 0;
            for (int x = 0; x < 16; x++) if (ink[11 * 16 + x] > 0.3f && (x == 0 || ink[11 * 16 + x - 1] <= 0.3f)) runs++;
            Check("tray: 16 px arms splay to both edges and hang apart (an octopus, not a ghost or a jellyfish)", left > 0.4f && right > 0.4f && runs >= 3, left.ToString("0.00") + " " + right.ToString("0.00") + " " + runs + " arms");
        }
        string cutAt = "";
        foreach (int n in new[] { 16, 20, 24, 32 })
        {
            float[] ink = TrayArt.TemplateInk(n);
            float gap = n <= 20 ? 1f : 1.5f, d = TrayArt.DotSize(n);
            float[] ring = TrayArt.Disc(n, TrayArt.ModeDotCentre(n), d + 2 * gap);
            float cut = 0;
            for (int i = 0; i < ink.Length; i++) cut += ink[i] * ring[i];
            cutAt += n + ": " + cut.ToString("0.00") + "  ";
            if (cut > 0.35f) cutAt += "(cuts) ";
        }
        Check("tray: the mode dot and its clear ring cut no arm (16 / 20 / 24 / 32)", !cutAt.Contains("(cuts)"), cutAt);
        using (var t = TrayArt.Template(16, Color.Empty, true, Color.Empty, false))
        {
            Color body = t.GetPixel(8, 3), open = t.GetPixel(6, 5), dot = t.GetPixel(14, 14);
            bool lids = true;
            foreach (Point e in TrayArt.EyePixels(16, true)) lids &= t.GetPixel(e.X, e.Y).A == 0;
            Check("tray: paused = dimmed, eyes closed (lids), no dot", body.A > 100 && body.A < 160 && lids && open.A > 100 && dot.A == 0, body + " " + open + " " + dot);
        }
        using (var t = TrayArt.Template(16, TrayArt.Scaling, false, Color.Empty, true))
            Check("tray: black ink on a light taskbar", t.GetPixel(8, 3).R < 20 && t.GetPixel(8, 3).A > 200, t.GetPixel(8, 3).ToString());
        using (var t = TrayArt.Template(16, TrayArt.Scaling, false, TrayArt.Pad, false))
        {
            Color pad = t.GetPixel(14, 1), arm = t.GetPixel(4, 13);
            float[] ink = TrayArt.TemplateInk(16), gp = TrayArt.Disc(16, new PointF(14, 2), TrayArt.DotSize(16) + 2);
            int lowest = -1;
            for (int i = 0; i < ink.Length; i++) if (ink[i] * gp[i] > 0.05f) lowest = Math.Max(lowest, i / 16);
            Check("tray: gamepad badge top-right, its ring bites the head's shoulder only", pad.A > 150 && pad.G > pad.R + 60 && arm.A > 200 && lowest <= 5, pad + " " + arm + " lowest row cut " + lowest);
        }
        foreach (int n in new[] { 24, 32 })
            using (var t = TrayArt.Template(n, TrayArt.Dictation, false, Color.Empty, false))
            {
                int y = (int)(39 * n / 100f), xl = (int)(39 * n / 100f), xr = (int)(61 * n / 100f);
                Check("tray: " + n + " px eyes are holes in the head", t.GetPixel(xl, y).A < 100 && t.GetPixel(xr, y).A < 100 && t.GetPixel(n / 2, y).A > 200,
                      t.GetPixel(xl, y).A + " " + t.GetPixel(xr, y).A + " " + t.GetPixel(n / 2, y).A);
            }
        bool sizesOk = true;
        foreach (int n in new[] { 16, 20, 24, 32 })
            using (var t = TrayArt.TrayBitmap(n, TrayArt.Scaling, false, Color.Empty))
            {
                // the Grip logo: the violet screen in the middle, the amber mode dot bottom-right
                Color mid = t.GetPixel(n / 2, n / 2);
                PointF dc = TrayArt.ModeDotCentre(n);
                Color dot = t.GetPixel((int)dc.X, (int)dc.Y);
                sizesOk &= t.Width == n && mid.A > 200 && mid.B > mid.G && dot.R > 200 && dot.G > 120 && dot.B < 80;
            }
        Check("tray: renders at 16 / 20 / 24 / 32", sizesOk, null);
        using (var trayOn = TrayArt.TrayBitmap(16, TrayArt.Dictation, false, Color.Empty))
        using (var trayOff = TrayArt.TrayBitmap(16, TrayArt.Paused, true, Color.Empty))
            Check("tray: paused dims the logo", trayOff.GetPixel(8, 8).A < trayOn.GetPixel(8, 8).A * 0.7f, trayOn.GetPixel(8, 8).A + " vs " + trayOff.GetPixel(8, 8).A);
        using (var classic = TrayArt.OctoBitmap(16, TrayArt.Dictation, false, Color.Empty))
            Check("tray: classic art still there (TemplateIcon = false)", classic.GetPixel(8, 3).ToArgb() == TrayArt.Dictation.ToArgb(), classic.GetPixel(8, 3).ToString());

        // ---- tray card
        string title, sub;
        TrayTip.Split("Octo - Dictation (Claude) · Pad On · Lossless Scaling On · Couch Mode · Keep Awake", out title, out sub);
        Check("tray card: title + grey line from the tooltip, Title Case, no 'mode' (12-06)", title == "Dictation" && sub == "Claude  ·  Pad On  ·  Lossless Scaling On  ·  Couch Mode  ·  Keep Awake", title + " | " + sub);
        TrayTip.Split("Octo - dictation (claude.exe) · pad on · LS on · couch · awake", out title, out sub);
        Check("tray card: an old-style tooltip still reads Title Case", title == "Dictation" && sub == "claude.exe  ·  Pad On  ·  Lossless Scaling On  ·  Couch Mode  ·  Keep Awake", title + " | " + sub);
        TrayTip.Split("Octo - Paused · Pad Paused", out title, out sub);
        Check("tray card: paused", title == "Paused" && sub == "Pad Paused", title + " | " + sub);
        PointF anchor;
        var screenWa = new Rectangle(0, 0, 2560, 1392);
        Rectangle tw = TrayTip.Place(new Rectangle(2400, 1400, 32, 32), screenWa, new SizeF(300, 58), 1f, out anchor);
        RectangleF tc = HudArt.CapsuleIn(new SizeF(300, 58), 1f);
        Check("tray card: above a bottom taskbar, inside the screen", tw.Y + tc.Bottom <= screenWa.Bottom && tw.Y + tc.Bottom >= screenWa.Bottom - 12 &&
              tw.X + tc.Right <= screenWa.Right && anchor.Y == tc.Bottom, tw.ToString());
        Rectangle tt = TrayTip.Place(new Rectangle(2400, 4, 32, 32), new Rectangle(0, 44, 2560, 1396), new SizeF(300, 58), 1f, out anchor);
        Check("tray card: below a top taskbar", tt.Y + tc.Y >= 44, tt.ToString());
        string longTip = "Octo - dictation (claude.exe) · pad on · LS on · couch · awake · " + new string('x', 40);
        string nm = TrayTip.Name(longTip);
        Check("tray: accessible name kept (<= 63 chars), blank only while the pointer is on the icon",
              nm.Length <= 63 && nm.EndsWith("…") && TrayTip.Name(" Octo - paused ") == "Octo - paused" &&
              TrayTip.TextFor("Octo - paused", false) == "Octo - paused" && TrayTip.TextFor("Octo - paused", true) == "", nm.Length.ToString());
        Rectangle fb = TrayTip.Fallback(new Point(2400, 1420), new Rectangle(2200, 1392, 300, 48), 1f);
        Rectangle fv = TrayTip.Fallback(new Point(2530, 700), new Rectangle(2512, 0, 48, 1400), 1.5f);
        Rectangle fo = TrayTip.Fallback(new Point(100, 100), Rectangle.Empty, 1f);
        Check("tray card: no rect from the shell -> a box round the pointer, the notification area's height (width on a side taskbar)",
              fb == Rectangle.FromLTRB(2388, 1392, 2412, 1440) && fv == Rectangle.FromLTRB(2512, 682, 2560, 718) && fo == new Rectangle(88, 88, 24, 24), fb + " " + fv + " " + fo);
        using (var ni = new NotifyIcon())
        {
            int clicks = 0;
            ni.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) clicks++; };
            bool made = TrayTip.MakeWindow(ni);                              // the hidden message window only; nothing in the tray
            IntPtr h;
            int id;
            bool found = TrayTip.IconIdentity(ni, out h, out id);
            Check("tray card: finds the icon's window and id inside NotifyIcon (for the icon rect)", made && found && h != IntPtr.Zero && id > 0, h + " " + id);
            Rectangle r;
            int hr;
            bool got = TrayTip.ShellRect(ni, out r, out hr);
            // a shown icon must give S_OK and a real rect; this one is never shown, so the call must just say no
            Check(ni.Visible ? "tray card: the shell gives the icon's rect (S_OK, not empty)" : "tray card: icon rect skipped (no visible icon in a test); the call says no cleanly",
                  ni.Visible ? got && hr == 0 && r.Width > 0 && r.Height > 0 : !got, "hr 0x" + hr.ToString("X8") + " " + r);
            if (found)
            {
                SendMessage(h, 0x800, (IntPtr)id, (IntPtr)0x202);                // WM_LBUTTONUP as the shell sends it (version 0)
                int v0 = clicks;
                SendMessage(h, 0x800, (IntPtr)id, (IntPtr)((id << 16) | 0x202));  // the same in NOTIFYICON_VERSION_4's layout
                Check("tray: WinForms takes version-0 tray clicks and drops version-4 ones (why the icon stays on version 0)", v0 == 1 && clicks == 1, v0 + " " + clicks);
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    /// Mean change per channel (0..1) between the frames at angle a and a + step (lens gliding).
    static float FrameStep(QuickView v, QuickMotion m, QuickFx fx, float a, float step)
    {
        m.Angle = a;
        int[] p0, p1;
        using (var f0 = QuickMenuOverlay.Render(v, m, 460, 1f, fx)) p0 = Glass.Pixels(f0, PixelFormat.Format32bppArgb);
        m.Angle = a + step;
        using (var f1 = QuickMenuOverlay.Render(v, m, 460, 1f, fx)) p1 = Glass.Pixels(f1, PixelFormat.Format32bppArgb);
        long sum = 0;
        for (int i = 0; i < p0.Length; i++)
            for (int sh = 0; sh < 24; sh += 8) sum += Math.Abs(((p0[i] >> sh) & 255) - ((p1[i] >> sh) & 255));
        return sum / (p0.Length * 3f * 255f);
    }

    /// A bright, busy test screen: white with dark and coloured stripes.
    static Bitmap Stripes(int w, int h)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b))
        using (var ink = new SolidBrush(Color.FromArgb(40, 40, 44)))
        using (var blue = new SolidBrush(Color.FromArgb(60, 110, 190)))
        {
            g.Clear(Color.White);
            for (int x = 0; x < w; x += 24) g.FillRectangle(x % 72 == 0 ? blue : ink, x, 0, 6, h);
        }
        return b;
    }

    /// Mean brightness of a bitmap's opaque pixels.
    static float MeanLum(Bitmap b)
    {
        int[] px = Glass.Pixels(b, PixelFormat.Format32bppArgb);
        double s = 0;
        int n = 0;
        foreach (int c in px)
        {
            if (((c >> 24) & 255) < 240) continue;
            s += (0.2126 * ((c >> 16) & 255) + 0.7152 * ((c >> 8) & 255) + 0.0722 * (c & 255)) / 255.0;
            n++;
        }
        return n == 0 ? 0 : (float)(s / n);
    }

    static float Bright(Color c) { return (0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B) / 255f; }
}
