// Grip - round 7 checks (H9, 12-06): liquid glass. The quick menu as beads of clear crystal round a
// plain centre bead (opens from a drop, the picked one swells and keeps jiggling, its name bounces up in
// the centre), the keyboard's picked petal jiggling with its letters, two separate value sets in
// grip.ini [glass], and the tray's cards / menu as clear as the beads.
// Offline where it can be (no window shown); the pictures go to %TEMP% for a look, never the repo.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

static partial class SelfTest
{
    static void ChecksRound7()
    {
        GlassValues.Menu.Reset();
        GlassValues.Keyboard.Reset();
        try
        {
            Round7Values();
            Round7Water();
            Round7Frame();
            Round7Beads();
            Round7Keyboard();
            Round7Tray();
            Round7Pictures();
        }
        finally
        {
            GlassValues.Menu.Reset();
            GlassValues.Keyboard.Reset();
        }
    }

    static void Round7Values()
    {
        var jv = GlassValues.All[GlassSet.Jiggle];
        Check("glass values: 22 named values in the mockup's order and defaults",
              GlassValues.All.Length == 22 && GlassValues.IndexOf("ripple_speed") == GlassSet.RippleSpeed && GlassValues.IndexOf("thickness") == GlassSet.Thickness
              && jv.Default == 50 && GlassValues.All[GlassSet.Texture].Default == 20 && GlassValues.All[GlassSet.Highlight].Default == 60, null);
        Check("glass values: a bad value is its default, out of range is clamped",
              GlassValues.Parse("abc", jv) == 50 && GlassValues.Parse("250", jv) == 100 && GlassValues.Parse("-3", jv) == 0
              && GlassValues.Parse(" 12.5 ", jv) == 12.5f && GlassValues.Parse(null, jv) == 50 && GlassValues.Parse("NaN", jv) == 50, null);
        int v0 = GlassValues.Version;
        GlassValues.Load(Ini.Parse("[glass]\r\nmenu_jiggle = 90\r\nkeyboard_jiggle = 10\r\nkeyboard_texture = 300\r\nmenu_magnify = 1.4\r\n"));
        var m = GlassValues.Menu; var k = GlassValues.Keyboard;
        Check("glass values: the quick menu and the keyboard are separate sets",
              m.V[GlassSet.Jiggle] == 90 && k.V[GlassSet.Jiggle] == 10 && k.V[GlassSet.Texture] == 100 && m.V[GlassSet.Texture] == 20
              && Math.Abs(m.V[GlassSet.Magnify] - 1.4f) < 1e-5 && Math.Abs(k.V[GlassSet.Magnify] - 1.2f) < 1e-5 && GlassValues.Version == v0 + 1,
              m.Text() + " | " + k.Text());
        Check("glass values: derived values (glint 1 at Highlight 60, honey is slower and calmer)",
              Math.Abs(k.Glint - 1) < 1e-5 && k.Omega < m.Omega && k.Zeta > m.Zeta, k.Omega + " " + m.Omega);
        GlassValues.Load(Ini.Parse(""));
        Check("glass values: an empty file means every default", m.V[GlassSet.Jiggle] == 50 && k.V[GlassSet.Texture] == 20, null);
        Check("glass values: a new grip.ini has the [glass] section", DefaultIni.Text.Contains("[glass]") && DefaultIni.Text.Contains("keyboard_highlight = 60")
              && Ini.Parse(DefaultIni.Text).Get("glass", "menu_texture", null) == "20", null);
    }

    static void Round7Water()
    {
        var g = GlassValues.Menu;
        var w = new GlassWob(7);
        w.Kick(g, 6, 1);
        bool moved = w.Moving && Math.Abs(w.V) > 0;
        for (int i = 0; i < 600; i++) w.Step(g, 1 / 60f);
        Check("glass water: a touch wobbles, then settles in seconds", moved && !w.Moving, w.X + " " + w.V + " " + w.S + " " + w.Rip);
        w.Kick(g, 50, 5);
        w.Step(g, 10f);                                   // a wild step: settles instead of blowing up
        Check("glass water: no NaN, no blow-up on a wild step", !float.IsNaN(w.X) && !float.IsNaN(w.S) && Math.Abs(w.X) <= 200 && Math.Abs(w.S) <= 2, w.X + " " + w.S);
        var a = new GlassWob(1); var b = new GlassWob(2);
        Check("glass water: each element breathes on its own phase", a.Seed != b.Seed || a.Phase != b.Phase, null);
        float s1, wb, rp, s2;
        GlassBreath.Look(g, a, 0, 1, 40, out s1, out wb, out rp);
        GlassBreath.Look(g, a, 1.5f, 1, 40, out s2, out wb, out rp);
        Check("glass water: it breathes (a slow swell) and a faint ripple keeps moving", Math.Abs(s1 - s2) > 0.002f && rp > 0, s1 + " " + s2 + " " + rp);
        var sp = new GlassSpring(0, 260, 10) { To = 1 };
        for (int i = 0; i < 400; i++) sp.Step(0.008f);
        Check("glass springs: settle on their target", Math.Abs(sp.X - 1) < 0.01f, sp.X.ToString());
    }

    static void Round7Frame()
    {
        var f = new GpuFrame();
        f.Sprite(new RectangleF(10, 20, 30, 40), 100, 50, 2, 0, 0.5f);
        bool packed = f.NSprites == 1 && f.Spr[0] == 100 && f.Spr[1] == 50 && f.Spr[2] == 30 && f.Spr[3] == 40 && Math.Abs(f.Spr[4] - 1) < 1e-6
                      && f.Spr[6] == 0.5f && f.Spr[8] == 10 && f.Spr[9] == 20 && f.Spr[10] == 30 && f.Spr[11] == 40;
        f.Sprite(new RectangleF(0, 0, 10, 10), 0, 0, 1, 0, 0);       // invisible: skipped
        var to = new GpuFrame();
        f.BeadShine = 120; f.LensInkTurn = 0.2f;
        f.CopyTo(to);
        Check("gpu sprites: packed, invisible ones skipped, copied with the frame", packed && f.NSprites == 1 && to.NSprites == 1 && to.Spr[9] == 20 && to.BeadShine == 120 && to.LensInkTurn == 0.2f, null);
        for (int i = 0; i < 40; i++) f.Sprite(new RectangleF(0, 0, 10, 10), i, i, 1, 0, 1);
        Check("gpu sprites: capped", f.NSprites == GpuFrame.MaxSprites, f.NSprites.ToString());
        f.Clear();
        Check("gpu sprites: Clear empties them", f.NSprites == 0, null);
        var st = GpuShape.StretchOf(100, 100, 60, 90, 20);
        Check("gpu shapes: a stretched drop (head, tail, radius)", st.Kind == GpuShape.Stretch && st.Cx == 100 && st.Hx == -40 && st.Hy == -10 && st.Radius == 20, null);
        var bead = GpuShape.Circle(50, 50, 30);
        bead.Profile = 1; bead.Bezel = 30; bead.Wobble = 2; bead.Thick = 22;
        f.Base(bead);
        Check("gpu shapes: a bead keeps its curve all the way in, and its water reaches the GPU",
              f.Data[8] == 30 && f.Data[24] == 2 && f.Data[26] == 1 && f.Data[31] == 22, f.Data[8] + " " + f.Data[24]);
    }

    static QuickView R7View(int sel)
    {
        var v = new QuickView { Sel = sel };
        string[] labels = { "Screenshot", "Record", "Mute mic", "Desktop", "Couch mode", "Pad mouse", "Keyboard", "Settings" };
        for (int i = 0; i < 8; i++) v.Labels[i] = labels[i];
        return v;
    }

    static void Round7Beads()
    {
        var g = GlassValues.Menu;
        var b = new QuickBeads();
        var f = new GpuFrame();
        var cells = new RectangleF[QuickMenuOverlay.Cells];
        using (var fx = new QuickFx { NoGlass = true })
        using (var atlas = QuickMenuOverlay.BeadAtlas(Round7Fx(fx), 1f, cells))
        {
            b.Open(0, true);
            double t = 0;
            Action<float, int> run = delegate(float secs, int sel)
            {
                for (float s = 0; s < secs; s += 1 / 60f) { t += 1 / 60.0; b.Step(g, sel, true, 1 / 60f, t); }
            };
            run(0.05f, -1);
            bool early = b.Grown < 0.9f && b.SlotOut(0) == 0 && b.SlotOut(7) == 0;
            run(0.18f, -1);
            bool oneByOne = b.SlotOut(0) > b.SlotOut(7);
            run(1.2f, -1);
            bool allOut = true;
            for (int i = 0; i < 8; i++) allOut &= b.SlotOut(i) > 0.9f;
            Check("gpu beads: it opens from a drop, then the beads squeeze out one after another", early && oneByOne && allOut, b.Grown + " " + b.SlotOut(0) + " " + b.SlotOut(7));
            b.Frame(f, 460, 1f, g, cells);
            bool beads = f.NBase == 9 && f.NLens == 0 && f.NFill == 0;
            bool noDisc = true;
            for (int i = 0; i < f.NBase; i++)
            {
                int o = i * GpuFrame.ShapeFloats;
                noDisc &= f.Data[o + 26] == 1 && f.Data[o + 4] < QuickBeads.HubR * 1.15f;   // all beads, none larger than the centre (round 8: 62)
            }
            Check("gpu beads: nine beads (eight and the plain centre), no disc, no lens", beads && noDisc, f.NBase + " " + f.NFill + " " + f.NLens);
            Check("gpu beads: icons and the hint as sprites (no ink layer)", f.NSprites == 9, f.NSprites.ToString());
            run(1.5f, 3);
            bool swell = b.Pop(3) > 0.8f;
            for (int i = 0; i < 8; i++) if (i != 3) swell &= b.Pop(i) < 0;
            Check("gpu beads: the picked bead swells, the others settle back a touch", swell, b.Pop(3) + " " + b.Pop(0));
            Check("gpu beads: the picked name has bounced up in the centre", b.Title > 0.75f && b.Title < 1.35f, b.Title.ToString());
            run(1.3f, 3);
            Check("gpu beads: a held pick keeps jiggling", b.Wob[3].Moving, b.Wob[3].X + " " + b.Wob[3].V);
            b.Frame(f, 460, 1f, g, cells);
            int o3 = 4 * GpuFrame.ShapeFloats;                               // hub is shape 0, slot 3 is shape 4
            Check("gpu beads: the picked bead is the biggest, and it wobbles", f.Data[o3 + 4] > f.Data[1 * GpuFrame.ShapeFloats + 4] && Math.Abs(f.Data[o3 + 24]) > 0.01f,
                  f.Data[o3 + 4] + " " + f.Data[o3 + 24]);
            Check("gpu beads: the name sprite comes first", f.NSprites >= 9 && f.Spr[8] == cells[QuickMenuOverlay.CellTitle + 3].X && f.Spr[9] == cells[QuickMenuOverlay.CellTitle + 3].Y, null);
            // frames allocate nothing
            for (int i = 0; i < 10; i++) { t += 1 / 60.0; b.Step(g, 3, true, 1 / 60f, t); b.Frame(f, 460, 1f, g, cells); }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            int c0 = GC.CollectionCount(0);
            long m0 = GC.GetTotalMemory(false);
            for (int i = 0; i < 300; i++) { t += 1 / 60.0; b.Step(g, (i / 40) % 8, true, 1 / 60f, t); b.Frame(f, 460, 1f, g, cells); }
            long grew = GC.GetTotalMemory(false) - m0;
            // (heap growth only: another thread's allocation may run a gen0 collection meanwhile)
            Check("gpu beads: 300 frames allocate nothing", grew < 16384, "heap grew " + grew + ", gen0 " + (GC.CollectionCount(0) - c0));
            b.Close();
            for (int i = 0; i < 60; i++) { t += 1 / 60.0; b.Step(g, -1, false, 1 / 60f, t); }
            Check("gpu beads: closing draws them back into the drop", b.Grown < 0.3f && !b.IsOpen, b.Grown.ToString());
            b.Open(t, false);
            run(0.05f, -1);
            Check("gpu beads: a re-open mid close grows from where it is (no snap to a drop)", b.Grown > 0.07f && b.IsOpen, b.Grown.ToString());
            var sb = new QuickBeads();
            sb.Open(0, true);
            sb.Step(g, 4, true, 1 / 60f, 0.02, true);
            bool atRest = sb.Grown == 1 && sb.SlotOut(7) == 1 && sb.Title == 1 && sb.Pop(4) == 1 && !sb.Wob[4].Moving;
            Check("gpu beads: animations off = open at once, nothing moves", atRest, sb.Grown + " " + sb.SlotOut(7));
            // the atlas: each labelled slot has its icon, its icon on a cloud and its name; the hint too
            bool all = cells[QuickMenuOverlay.CellHint].Width > 0;
            for (int i = 0; i < 8; i++)
                all &= cells[QuickMenuOverlay.CellRest + i].Width > 0 && cells[QuickMenuOverlay.CellHot + i].Width > 0 && cells[QuickMenuOverlay.CellTitle + i].Width > 0;
            var hc = cells[QuickMenuOverlay.CellHot + 2];
            var cloud = atlas.GetPixel((int)(hc.X + hc.Width / 2 + 19), (int)(hc.Y + hc.Height / 2));
            var edge = atlas.GetPixel((int)hc.X + 1, (int)hc.Y + 1);
            Check("gpu beads: the atlas holds every picture; the picked icon sits on a soft dark cloud", all && cloud.A > 70 && cloud.R < 90 && edge.A < 10,
                  "cloud a" + cloud.A + " r" + cloud.R + ", edge a" + edge.A + ", " + atlas.Width + "x" + atlas.Height);
        }
        using (var fx = new QuickFx { NoGlass = true })
        {
            var v = R7View(-1);
            v.Labels[5] = "";
            var cells2 = new RectangleF[QuickMenuOverlay.Cells];
            QuickMenuOverlay.EnsureText(fx, v, 460, 1f);
            using (QuickMenuOverlay.BeadAtlas(fx, 1f, cells2))
                Check("gpu beads: an empty slot has no pictures (its bead stays, empty)", cells2[QuickMenuOverlay.CellRest + 5].Width == 0 && cells2[QuickMenuOverlay.CellTitle + 5].Width == 0 && cells2[QuickMenuOverlay.CellRest + 4].Width > 0, null);
        }
        using (var fx = new QuickFx { NoGlass = true })
        using (var q = new QuickGpu())
        {
            var bb = new QuickBeads();
            bb.Open(0, true);
            var v = R7View(1);
            for (int i = 0; i < 60; i++) bb.Step(g, 1, true, 1 / 60f, i / 60.0);
            q.Update(v, new QuickMotion(), 460, 1f, fx, 1, bb);
            int a0 = q.AtlasDraws;
            for (int i = 0; i < 30; i++) { bb.Step(g, i < 15 ? 1 : 6, true, 1 / 60f, 1 + i / 60.0); q.Update(v, new QuickMotion(), 460, 1f, fx, 1, bb); }
            Check("gpu beads: picking and jiggling never redraw the pictures", q.AtlasDraws == a0 && a0 == 1 && q.Frame.InkLens && !q.Frame.InkBase, a0 + " " + q.AtlasDraws);
            var renamed = R7View(6);
            renamed.Labels[2] = "Save replay";
            q.Update(renamed, new QuickMotion(), 460, 1f, fx, 1, bb);
            Check("gpu beads: a renamed slot redraws them once", q.AtlasDraws == a0 + 1, null);
        }
    }

    static QuickFx Round7Fx(QuickFx fx)
    {
        QuickMenuOverlay.EnsureText(fx, R7View(-1), 460, 1f);
        return fx;
    }

    static void Round7Keyboard()
    {
        Size ls = KeyboardOverlay.LogicalSize;
        using (var kb = new KbGpu())
        {
            var v = new KbView { Petal = 2 };
            var pop = new float[8];
            pop[2] = 1;
            kb.Settle(v);
            for (int i = 0; i < 8; i++) kb.Step(v, 1 / 60f);
            kb.Update(v, pop, ls.Width, ls.Height, 1f, new PetalFx(), 1, 1);
            var f = kb.Frame;
            int lens = -1;
            for (int j = 0; j < f.NLens; j++) if (f.Data[(2 * GpuFrame.MaxShapes + j) * GpuFrame.ShapeFloats + 26] == 1) lens = j;
            int o = (2 * GpuFrame.MaxShapes + Math.Max(0, lens)) * GpuFrame.ShapeFloats;
            bool moving = Math.Abs(f.LensInkTurn) > 1e-4 || Math.Abs(f.LensInkDx) + Math.Abs(f.LensInkDy) > 1e-3 || Math.Abs(f.LensInkScale - 1) > 1e-4;
            Check("gpu kb jiggle: the picked petal's lens wobbles and its letters move with it", lens >= 0 && Math.Abs(f.Data[o + 24]) > 0.01f && moving,
                  lens + " wob " + f.Data[o + 24] + " ink " + f.LensInkDx + "," + f.LensInkDy + " x" + f.LensInkScale + " " + f.LensInkTurn);
            bool keeps = true;
            for (int i = 0; i < 180; i++) keeps &= kb.Step(v, 1 / 60f);
            Check("gpu kb jiggle: a held pick keeps jiggling (the frames keep coming)", keeps && kb.Wob[2].Moving, null);
            GlassValues.Keyboard.V[GlassSet.Highlight] = 30;
            kb.Update(v, pop, ls.Width, ls.Height, 1f, new PetalFx(), 1, 1);
            Check("gpu kb jiggle: the keyboard's Highlight drives the lens rim, apart from the quick menu's", Math.Abs(f.LensGlint - 0.5f) < 1e-4 && Math.Abs(GlassValues.Menu.Glint - 1) < 1e-4, f.LensGlint.ToString());
            GlassValues.Keyboard.Reset();
            var none = new KbView { Petal = -1 };
            for (int i = 0; i < 2; i++) kb.Step(none, 1 / 60f);
            kb.Update(none, new float[8], ls.Width, ls.Height, 1f, new PetalFx(), 1, 1);
            Check("gpu kb jiggle: no pick, no jiggle (the hub lens is still)", f.LensInkScale == 1 && f.LensInkTurn == 0 && f.LensInkDx == 0, null);
            var still = new KbView { Petal = 2, Moving = true };
            kb.Update(still, pop, ls.Width, ls.Height, 1f, new PetalFx(), 1, 1);
            Check("gpu kb jiggle: none while the keyboard is dragged", f.LensInkScale == 1 && f.LensInkTurn == 0, null);
        }
    }

    static void Round7Tray()
    {
        var card = Osd.Content("Dictation", "Claude", Color.FromArgb(52, 199, 89), null);
        SizeF cap = HudArt.Measure(card, 1f, 560);
        RectangleF capIn = HudArt.CapsuleIn(cap, 1f);
        var hf = new GpuFrame();
        HudArt.GpuShapes(hf, capIn, 1f, true);
        Check("tray cards: clear crystal glass (a bead, hardly any tint) with a stronger text halo",
              hf.Count == 2 && hf.Data[26] == 1 && hf.Data[19] < 0.5f && hf.InkHalo == HudArt.ClearHalo, hf.Data[26] + " " + hf.Data[19] + " " + hf.InkHalo);
        HudArt.GpuShapes(hf, capIn, 1f);
        Check("tray cards: the popup keeps its tinted capsule", hf.Data[26] == 0 && hf.InkHalo < HudArt.ClearHalo, null);
        if (GpuHost.Available)
        {
            // a fill on a bead still shows (the clear card's symbol platter): the same bead with and without one
            const int W = 120;
            var flat = new int[W * W];
            for (int i = 0; i < flat.Length; i++) flat[i] = unchecked((int)0xFF404048);
            Func<bool, Color> centre = delegate(bool withFill)
            {
                var f = new GpuFrame();
                var bead = GpuShape.Circle(60, 60, 50);
                bead.Profile = 1; bead.Bezel = 50; bead.Thick = 12; bead.Magnify = 1; bead.Amount = 0.3f;
                f.Base(bead);
                if (withFill) { var ch = GpuShape.Circle(60, 60, 20).Glass(4, 2); ch.Strength = 0.13f; f.Fill(ch); }
                using (var pic = GpuCanvas.Offscreen(W, W, flat, null, null, f)) return pic == null ? Color.Empty : pic.GetPixel(60, 60);
            };
            Color on = centre(true), off = centre(false);
            Check("tray cards: a fill on a bead still shows (the symbol's platter)", on.A > 0 && on.R > off.R + 2, on + " vs " + off);
        }
        Check("tray menu: clear panel (a share of the level's tint), a thin frost floor behind its text",
              Math.Abs(TrayMenu.MenuGlass(0.5f).TintScale - TrayMenu.ClearTint) < 1e-5 && TrayMenu.TextBlur(1f) >= TrayMenu.TextFrost - 0.01f && TrayMenu.TextFrost <= 4, null);
    }

    static void Round7Pictures()
    {
        if (!GpuHost.Available) { Check("round 7 pictures: (GPU not available here: skipped)", true, null); return; }
        const int S = 460;
        var back = Round7Backdrop(S, S);
        var v = R7View(2);
        using (var pic = QuickMenuOverlay.RenderBeads(v, S, 1f, back, 2.0f))
        {
            if (pic == null) { Check("gpu beads: renders", false, GpuHost.Status); return; }
            Round7Save(pic, back, "quick-beads");
            float c = S / 2f;
            double a2 = QuickMenuOverlay.SlotAngle(2), mid = QuickMenuOverlay.SlotAngle(0) + Math.PI / 8;
            var hub = pic.GetPixel((int)c, (int)c);
            var bead = pic.GetPixel((int)(c + Math.Cos(a2) * QuickBeads.RingR * 1.0), (int)(c + Math.Sin(a2) * QuickBeads.RingR * 1.0));
            var gap = pic.GetPixel((int)(c + Math.Cos(mid) * 95), (int)(c + Math.Sin(mid) * 95));
            var corner = pic.GetPixel(2, 2);
            Check("gpu beads picture: glass in the centre and on the beads, the screen between them (no disc)",
                  hub.A > 200 && bead.A > 200 && gap.A < 140 && corner.A < 10, "hub " + hub.A + " bead " + bead.A + " gap " + gap.A + " corner " + corner.A);
        }
        using (var pic = QuickMenuOverlay.RenderBeads(R7View(-1), S, 1f, back, 0.12f))
            if (pic != null) Round7Save(pic, back, "quick-beads-opening");
        using (var pic = QuickMenuOverlay.RenderBeads(R7View(-1), S, 1f, back, 2.0f))
            if (pic != null) Round7Save(pic, back, "quick-beads-rest");
        var card = Osd.Content("Dictation", "Claude", Color.FromArgb(52, 199, 89), null);
        SizeF cap = HudArt.Measure(card, 1f, 560);
        Size ws = HudArt.WindowSize(cap, 1f);
        var cb = Round7Backdrop(ws.Width, ws.Height);
        using (var pic = HudArt.RenderGpu(card, cap, 1f, cb, 1, 1, cap.Width, true))
            if (pic != null) Round7Save(pic, cb, "tray-card-clear");
        using (var pic = HudArt.RenderGpu(card, cap, 1f, cb, 1, 1, cap.Width, false))
            if (pic != null) Round7Save(pic, cb, "tray-card-before");
        Size ls = KeyboardOverlay.LogicalSize;
        var pop = new float[8];
        pop[1] = 1;
        var kbk = Round7Backdrop(ls.Width, ls.Height);
        using (var pic = KbGpu.Render(new KbView { Petal = 1, Echo = "hello" }, pop, ls.Width, ls.Height, 1f, new PetalFx { Hub = 0 }, kbk, 0, null))
            if (pic != null) Round7Save(pic, kbk, "keyboard");
    }

    // a busy, bright and dark backdrop (stripes and a gradient), so the glass has something to bend
    static int[] Round7Backdrop(int w, int h)
    {
        var px = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int r = (int)(40 + 180.0 * x / w), g = (int)(60 + 120.0 * y / h), b = ((x / 18 + y / 18) & 1) == 0 ? 230 : 60;
                if ((x / 46) % 3 == 0) { r = 245; g = 245; }
                px[y * w + x] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
            }
        return px;
    }

    // the picture over the backdrop it was drawn for (what the screen would show)
    static void Round7Save(Bitmap b, int[] back, string name)
    {
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "grip-r7-" + name + ".png");
            using (var flat = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppPArgb))
            {
                Glass.Store(flat, back, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(flat)) g.DrawImage(b, 0, 0, b.Width, b.Height);
                flat.Save(path, ImageFormat.Png);
            }
            Log.Write("selftest", "round 7 picture: " + path);
        }
        catch (Exception ex) { Log.Write("selftest", "round 7 picture failed: " + ex.Message); }
    }
}
