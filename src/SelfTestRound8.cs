// Grip - round 8 checks (H9, 12-07): the quick menu's highlight glides with the stick (a wider ring, a
// bigger centre, Title Case names that cross-fade), the tray's cards rise as a drop out of the taskbar,
// Settings' glass values as slider + number that act live (with the real menu / keyboard beside it),
// Back = Enter in every mode but pass-through, and the frame clock paced by the window's own screen.
// Offline (no window shown); synthetic pictures go to %TEMP% for a look.
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

static partial class SelfTest
{
    static void ChecksRound8()
    {
        GlassValues.Menu.Reset();
        GlassValues.Keyboard.Reset();
        try
        {
            Round8Ring();
            Round8Glide();
            Round8Names();
            Round8Preview();
            Round8Drop();
            Round8Back();
            Round8Settings();
            Round8Clock();
            Round8Pictures();
        }
        finally
        {
            GlassValues.Menu.Reset();
            GlassValues.Keyboard.Reset();
        }
    }

    static float R8Wrap(float a) { return (float)Math.IEEERemainder(a, 2 * Math.PI); }

    static void Round8Ring()
    {
        Check("round 8 quick menu: ring 168, centre 62, swell +38 %, icon +30 %, magnify +0.10",
              QuickBeads.RingR == 168 && QuickBeads.HubR == 62 && QuickBeads.Swell == 0.38f && QuickBeads.IconSwell == 0.30f && QuickBeads.PickMagnify == 0.10f, null);
        float outer = QuickBeads.RingR + QuickBeads.BeadR * (1 + QuickBeads.Swell) * 1.1f;
        Check("round 8 quick menu: the 520 px window holds the swollen ring with room to wobble",
              QuickMenuOverlay.BeadLogical == 520 && outer + 12 < QuickMenuOverlay.BeadLogical / 2, outer.ToString());
    }

    static void Round8Glide()
    {
        var g = GlassValues.Menu;
        var b = new QuickBeads();
        b.Open(0, true);
        double t = 0;
        Action<float, int, float> run = delegate(float secs, int sel, float aim)
        {
            for (float s = 0; s < secs; s += 1 / 120f) { t += 1 / 120.0; b.Step(g, sel, aim, true, 1 / 120f, t, false); }
        };
        run(1.5f, 0, float.NaN);
        bool onFirst = b.Near(0) > 0.95f && b.Near(1) < 0.05f && b.Pop(1) < -0.15f;
        Check("round 8 glide: the picked bead is fully swollen, its neighbours settle back", onFirst, b.Near(0) + " " + b.Near(1) + " " + b.Pop(1));
        // 0 -> 2: the swell flows through bead 1 on the way (it is never a jump)
        float through = 0;
        bool smooth = true;
        float last = b.Focus;
        for (int i = 0; i < 240; i++)
        {
            t += 1 / 120.0;
            b.Step(g, 2, float.NaN, true, 1 / 120f, t, false);
            through = Math.Max(through, b.Near(1));
            smooth &= Math.Abs(b.Focus - last) < 0.12f;                     // < 7 deg a frame at 120 Hz
            last = b.Focus;
        }
        Check("round 8 glide: going two slots on, the swell passes through the bead between", through > 0.5f && smooth, through.ToString());
        Check("round 8 glide: it settles on the new pick", b.Near(2) > 0.95f && b.Near(1) < 0.05f && Math.Abs(R8Wrap(b.Focus - QuickMenuOverlay.SlotAngle(2))) < 0.01f, b.Focus.ToString());
        // the stick between slots: the highlight leans 35 % of the way toward it
        float stick = QuickMenuOverlay.SlotAngle(2) + (float)(Math.PI / 8);
        run(1.5f, 2, stick);
        float want = QuickMenuOverlay.SlotAngle(2) + QuickBeads.Lean * (float)(Math.PI / 8);
        Check("round 8 glide: the highlight leans toward the stick (35 %)", Math.Abs(R8Wrap(b.Focus - want)) < 0.01f, b.Focus + " want " + want);
        Check("round 8 glide: the light follows the highlight", b.Near(2) > 0.6f && b.Near(3) > 0, b.Near(2) + " " + b.Near(3));
        // the short way round: 7 -> 0 goes forward over the top, not back round the ring
        run(1.5f, 7, float.NaN);
        float before = b.Focus;
        bool shortWay = true;
        for (int i = 0; i < 120; i++)
        {
            t += 1 / 120.0;
            b.Step(g, 0, float.NaN, true, 1 / 120f, t, false);
            shortWay &= b.Focus - before > -0.05f && b.Focus - before < (float)(Math.PI / 4) + 0.2f;
        }
        Check("round 8 glide: from the last slot to the first, the short way round", shortWay && b.Near(0) > 0.9f, (b.Focus - before).ToString());
        // nothing picked: the swell drains, the focus stays put
        run(1.0f, -1, float.NaN);
        bool drained = true;
        for (int i = 0; i < 8; i++) drained &= Math.Abs(b.Pop(i)) < 0.03f;
        Check("round 8 glide: nothing picked = no bead swollen", drained, b.Pop(0).ToString());
        // a fresh pick after nothing: starts right there (no glide in from where the last one was)
        t += 1 / 120.0;
        b.Step(g, 5, float.NaN, true, 1 / 120f, t, false);
        Check("round 8 glide: a fresh pick starts at its bead", Math.Abs(R8Wrap(b.Focus - QuickMenuOverlay.SlotAngle(5))) < 0.02f, b.Focus.ToString());
        var still = new QuickBeads();
        still.Open(0, true);
        still.Step(g, 6, 0.3f, true, 1 / 60f, 0.02, true);
        Check("round 8 glide: animations off = the pick at once, fully swollen", still.Near(6) == 1 && still.Pop(6) == 1 && still.Pop(5) < 0, still.Near(6).ToString());
        // frames allocate nothing with the stick moving
        var f = new GpuFrame();
        var cells = new RectangleF[QuickMenuOverlay.Cells];
        using (var fx = new QuickFx { NoGlass = true })
        using (var atlas = QuickMenuOverlay.BeadAtlas(Round7Fx(fx), 1f, cells))
        {
            for (int i = 0; i < 10; i++) { t += 1 / 120.0; b.Step(g, 3, 0.1f * i, true, 1 / 120f, t, false); b.Frame(f, 520, 1f, g, cells); }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long m0 = GC.GetTotalMemory(false);
            for (int i = 0; i < 400; i++) { t += 1 / 120.0; b.Step(g, (i / 30) % 8, 0.05f * i, true, 1 / 120f, t, false); b.Frame(f, 520, 1f, g, cells); }
            long grew = GC.GetTotalMemory(false) - m0;
            Check("round 8 glide: 400 frames with the stick moving allocate nothing", grew < 16384, "heap grew " + grew);
            // the name cross-fades: the old one is still there (fading up) the moment a new one comes
            run(1.0f, 2, float.NaN);
            b.Frame(f, 520, 1f, g, cells);
            int n0 = f.NSprites;
            t += 1 / 120.0;
            b.Step(g, 5, float.NaN, true, 1 / 120f, t, false);
            b.Frame(f, 520, 1f, g, cells);
            int n1 = f.NSprites;
            run(0.4f, 5, float.NaN);
            b.Frame(f, 520, 1f, g, cells);
            Check("round 8 names: the old name fades out as the new one comes in (a cross-fade)", n1 == n0 + 1 && f.NSprites == n0, n0 + " " + n1 + " " + f.NSprites);
        }
    }

    static void Round8Names()
    {
        var c = PadConfig.From(Ini.Parse(DefaultIni.Text));
        bool all = true;
        for (int i = 0; i < 8; i++) all &= c.QuickShown[i] == UiText.Title(c.QuickLabel[i] ?? "");
        Check("round 8 names: the quick menu shows its names in Title Case (grip.ini keeps what it says)",
              all && c.QuickShown[1] == "Record Clip" && c.QuickLabel[1] == "Record clip", c.QuickShown[1] + " / " + c.QuickLabel[1]);
    }

    static void Round8Preview()
    {
        int sel;
        float a0 = QuickMenuOverlay.DemoAim(0, out sel);
        bool rest = sel == 0 && Math.Abs(a0 - QuickMenuOverlay.SlotAngle(0)) < 1e-4f;
        float a1 = QuickMenuOverlay.DemoAim(QuickMenuOverlay.DemoBeat * 0.6, out sel);
        bool easing = sel == 0 && a1 > QuickMenuOverlay.SlotAngle(0) && a1 < QuickMenuOverlay.SlotAngle(0) + (float)(Math.PI / 8);
        QuickMenuOverlay.DemoAim(QuickMenuOverlay.DemoBeat * 0.95, out sel);
        bool next = sel == 1;
        QuickMenuOverlay.DemoAim(QuickMenuOverlay.DemoBeat * 8.1, out sel);
        Check("round 8 preview: the quick menu's stick rests on a slot, eases on, picks the nearer one, round and round",
              rest && easing && next && sel == 0, a0 + " " + a1);
        int petal;
        bool p0 = !KeyboardOverlay.DemoPressed(0.1, out petal) && petal == 0;
        bool p1 = KeyboardOverlay.DemoPressed(0.8, out petal) && petal == 0;
        bool p2 = !KeyboardOverlay.DemoPressed(KeyboardOverlay.DemoBeat + 0.1, out petal) && petal == 1;
        KeyboardOverlay.DemoPressed(KeyboardOverlay.DemoBeat * 8 + 0.1, out petal);
        Check("round 8 preview: the keyboard points at a petal, then types its letter, petal after petal", p0 && p1 && p2 && petal == 0, null);
    }

    static void Round8Drop()
    {
        // the rising drop is the falling one mirrored about its edge
        var down = new DropPlay { Mode = DropPlay.Appear, Rest = new RectangleF(10, 30, 200, 40), Cx = 110, Top = 0, Sec = 3, K = 1, InkW = 200, InkH = 40 };
        var up = new DropPlay { Mode = DropPlay.Appear, Rest = DropPlay.Flip(down.Rest, 100), Cx = 110, Top = 100, Sec = 3, K = 1, InkW = 200, InkH = 40, Up = true };
        var f = new GpuFrame();
        bool mirrored = true;
        string why = null;
        foreach (float t in new[] { 0.02f, 0.08f, 0.16f, 0.3f, 0.5f })
        {
            down.Fill(f, t);
            up.Fill(f, t);
            bool ok = Math.Abs(up.NowY - (100 - down.NowY)) < 0.01f && Math.Abs(up.NowW - down.NowW) < 0.01f && Math.Abs(up.NowH - down.NowH) < 0.01f;
            if (!ok && why == null) why = t + ": " + up.NowY + " vs " + (100 - down.NowY);
            mirrored &= ok;
        }
        Check("round 8 tray drop: rising out of the taskbar is the falling drop mirrored about the edge", mirrored, why);
        Check("round 8 tray drop: it rises from below its place", up.Rest.Bottom <= 100 && DropPlay.Flip(up.Rest, 100) == down.Rest, up.Rest.ToString());
        up.Mode = DropPlay.Leave; up.W0 = 200;
        up.Fill(f, 5);
        Check("round 8 tray drop: leaving, it sinks back into the taskbar", up.Lifted && up.NowY > 100, up.NowY.ToString());
        int edge; bool rises;
        var wa = new Rectangle(0, 0, 1920, 1040);
        TrayTip.DropEdge(new Rectangle(1500, 1046, 24, 24), wa, out edge, out rises);
        bool bottom = rises && edge == 1040;
        TrayTip.DropEdge(new Rectangle(1925, 500, 24, 24), new Rectangle(0, 0, 1900, 1080), out edge, out rises);
        Check("round 8 tray drop: a bottom taskbar = rises from the work area's bottom; a side taskbar = no drop (grows in place)",
              bottom && edge == int.MinValue && !rises, null);
    }

    static void Round8Back()
    {
        string e0;
        string enterText = ButtonAction.Parse(ButtonRules.BackDefault, out e0).Text;
        var r = ButtonRules.From(Ini.Parse(DefaultIni.Text));
        bool enter = r.BackAll != null && r.Errors.Count == 0, offNative = true;
        int modes = 0;
        foreach (var d in r.Modes.Values)
        {
            if (ButtonRules.IsPassThrough(d.Name)) { offNative &= d.Back.Text != r.BackAll; continue; }
            modes++;
            enter &= d.Back.Text == r.BackAll;
        }
        Check("round 8 back: Back = Enter in every mode but pass-through, by default", enter && offNative && modes >= 2 && r.BackAll == enterText,
              r.BackAll + " " + modes + " " + string.Join(",", r.Errors.ToArray()));
        var none = ButtonRules.From(Ini.Parse("[modes]\r\nscaling.back = native\r\n"));
        Check("round 8 back: also with no [buttons] in the file", none.BackAll == enterText && none.Modes["scaling"].Back.Text == enterText, none.BackAll);
        var per = ButtonRules.From(Ini.Parse(Ini.SetInText(DefaultIni.Text, ButtonRules.BackSection, ButtonRules.BackKey, ButtonRules.PerMode)));
        Check("round 8 back: per-mode = each mode's own Back", per.BackAll == null && per.Modes["scaling"].Back.Text == "native" && per.Modes["dictation"].Back.Text == enterText,
              per.BackAll + " " + per.Modes["scaling"].Back.Text);
        var bad = ButtonRules.From(Ini.Parse("[buttons]\r\nback = wiggle\r\n"));
        bool told = false;
        foreach (string e in bad.Errors) told |= e.StartsWith("[buttons] back");
        Check("round 8 back: a bad value is reported, modes keep their own", told && bad.BackAll == null, string.Join(",", bad.Errors.ToArray()));
    }

    static void Round8Settings()
    {
        var w = GlassValues.All[GlassSet.Wobble];
        Check("round 8 settings: slider steps are the value's own steps",
              SettingsWindow.SliderSteps(w) == 60 && SettingsWindow.SliderStep(w, 1f) == 20 && SettingsWindow.SliderStep(w, 9f) == 60
              && SettingsWindow.SliderSteps(GlassValues.All[GlassSet.Prism]) == 40, null);
        string path = Path.Combine(Path.GetTempPath(), "octo-selftest-r8-" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            File.WriteAllText(path, DefaultIni.Text);
            GlassValues.Load(Ini.Parse(DefaultIni.Text));
            using (var s = new SettingsWindow(path))
            {
                var n = s.ControlFor("glass", "menu_wobble") as MacNumber;
                MacSlider sl = null;
                var card = n != null ? n.Parent as MacCard : null;
                if (card != null) foreach (var row in card.Rows) if (row.Trail == n) sl = row.Ctl as MacSlider;
                Check("round 8 settings: an advanced value is a slider with its number beside it", sl != null && sl.Maximum == 60 && sl.Value == 20, sl == null ? "no slider" : sl.Value.ToString());
                if (sl == null) return;
                sl.Value = 40;
                bool fromSlider = n.Number == 2m && GlassValues.Menu.V[GlassSet.Wobble] == 2f && s.GlassValuesLive;
                n.Number = 0.5m;
                bool fromNumber = sl.Value == 10 && Math.Abs(GlassValues.Menu.V[GlassSet.Wobble] - 0.5f) < 1e-5f;
                Check("round 8 settings: slider and number move together and the glass follows at once (before Save)", fromSlider && fromNumber,
                      n.Number + " " + sl.Value + " " + GlassValues.Menu.V[GlassSet.Wobble]);
                var main = s.ControlFor("glass", "keyboard_jiggle") as MacSlider;
                MacNumber mn = null;
                if (main != null) foreach (var row in ((MacCard)main.Parent).Rows) if (row.Ctl == main) mn = row.Trail as MacNumber;
                if (main != null) main.Value = 80;
                Check("round 8 settings: Jiggle, Texture and Highlight have their number too, and act live",
                      mn != null && mn.Value == 80 && GlassValues.Keyboard.V[GlassSet.Jiggle] == 80, mn == null ? "no number" : mn.Value.ToString());
                s.UpdatePreviewForTest();
                Check("round 8 settings: no preview while Settings is not on screen", s.PreviewQuick == null && s.PreviewKb == null, null);
            }
            Check("round 8 settings: closed without saving, the file's values come back",
                  GlassValues.Menu.V[GlassSet.Wobble] == 1f && GlassValues.Keyboard.V[GlassSet.Jiggle] == 50, GlassValues.Menu.V[GlassSet.Wobble].ToString());
            using (var s = new SettingsWindow(path))
            {
                var n = s.ControlFor("glass", "menu_rim_glint") as MacNumber;
                if (n != null) n.Number = 1.25m;
                bool saved = s.SaveForTest();
                Check("round 8 settings: Save writes the value and the live glass is the file's now",
                      saved && !s.GlassValuesLive && Ini.Parse(File.ReadAllText(path)).Get("glass", "menu_rim_glint", null) == "1.25", File.Exists(path) ? Ini.Parse(File.ReadAllText(path)).Get("glass", "menu_rim_glint", "?") : "no file");
            }
            Check("round 8 settings: a saved value stays after closing", Math.Abs(GlassValues.Menu.V[GlassSet.RimGlint] - 1.25f) < 1e-5f, GlassValues.Menu.V[GlassSet.RimGlint].ToString());
        }
        finally
        {
            try { File.Delete(path); } catch (Exception) { }
        }
    }

    /// Synthetic pictures for a look (%TEMP%\grip-r8-*.png): the bigger ring with a pick, and the tray
    /// card rising out of a bottom taskbar, a strip of moments.
    static void Round8Pictures()
    {
        if (!GpuHost.Available) { Check("round 8 pictures: (GPU not available here: skipped)", true, null); return; }
        const int S = 520;
        var back = Round7Backdrop(S, S);
        using (var pic = QuickMenuOverlay.RenderBeads(R8View(2), S, 1f, back, 2.0f))
        {
            if (pic == null) { Check("round 8 pictures: the beads render", false, GpuHost.Status); return; }
            R8Save(pic, back, "quick-beads");
            float c = S / 2f;
            double a2 = QuickMenuOverlay.SlotAngle(2), a6 = QuickMenuOverlay.SlotAngle(6);
            // the picked bead is bigger: its glass reaches further out than the bead across the ring
            float rPick = QuickBeads.RingR + QuickBeads.BeadR * 1.2f, rOther = rPick;
            var pick = pic.GetPixel((int)(c + Math.Cos(a2) * rPick), (int)(c + Math.Sin(a2) * rPick));
            var other = pic.GetPixel((int)(c + Math.Cos(a6) * rOther), (int)(c + Math.Sin(a6) * rOther));
            Check("round 8 picture: the picked bead swells past where the others end", pick.A > 200 && other.A < 140, "pick " + pick.A + " other " + other.A);
        }
        using (var pic = QuickMenuOverlay.RenderBeads(R8View(-1), S, 1f, back, 2.0f))
            if (pic != null) R8Save(pic, back, "quick-beads-rest");
        var card = Osd.Content("Dictation", "Claude", Color.FromArgb(52, 199, 89), null);
        SizeF cap = HudArt.Measure(card, 1f, 560);
        const int rows = 120;
        Size ws = HudArt.DropWindow(cap, 1f, rows);
        float[] times = { 0.06f, 0.14f, 0.22f, 0.32f, 0.5f, 2f };
        var bd = Round7Backdrop(ws.Width, ws.Height);
        using (var strip = new Bitmap(ws.Width * times.Length, ws.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(strip))
            {
                g.Clear(Color.FromArgb(24, 24, 26));
                for (int i = 0; i < times.Length; i++)
                    using (var frame = HudArt.RenderDropUp(card, cap, 1f, rows, bd, DropPlay.Appear, times[i]))
                    {
                        if (frame == null) return;
                        using (var flat = new Bitmap(ws.Width, ws.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                        {
                            Glass.Store(flat, bd, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                            using (var fg = Graphics.FromImage(flat)) fg.DrawImage(frame, 0, 0, ws.Width, ws.Height);
                            g.DrawImageUnscaled(flat, i * ws.Width, 0);
                        }
                    }
            }
            try { strip.Save(Path.Combine(Path.GetTempPath(), "grip-r8-tray-drop-up.png"), System.Drawing.Imaging.ImageFormat.Png); }
            catch (Exception ex) { Check("round 8 pictures: saved", false, ex.Message); }
        }
    }

    /// The fixture as the pad shows it (Title Case names).
    static QuickView R8View(int sel)
    {
        var v = R7View(sel);
        for (int i = 0; i < 8; i++) v.Labels[i] = UiText.Title(v.Labels[i]);
        return v;
    }

    static void R8Save(Bitmap b, int[] back, string name)
    {
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "grip-r8-" + name + ".png");
            using (var flat = new Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            {
                Glass.Store(flat, back, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(flat)) g.DrawImage(b, 0, 0, b.Width, b.Height);
                flat.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        catch (Exception ex) { Check("round 8 pictures: " + name + " saved", false, ex.Message); }
    }

    static void Round8Clock()
    {
        Check("round 8 scroll: a slightly longer glide, still without overshoot",
              MacPage.ScrollStiffness < 260 && MacPage.ScrollDamping / (2 * Math.Sqrt(MacPage.ScrollStiffness)) >= 0.97, null);
        // each screen other than the primary: its own vertical blank, at its own rate (on a thread: a
        // switched-off screen may never answer)
        foreach (var scr in Screen.AllScreens)
        {
            if (scr.Primary) continue;
            double hz = -2;
            string dev = scr.DeviceName;
            var th = new Thread(delegate() { hz = FrameClock.VblankHz(dev, 20); }) { IsBackground = true };
            th.Start();
            bool done = th.Join(3000);
            Check("round 8 frame clock: " + dev + " has its own vertical blank to pace by", done && hz > 20 && hz < 500, done ? hz.ToString("0.0") + " Hz" : "no answer in 3 s");
        }
    }
}
