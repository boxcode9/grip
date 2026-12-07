// Octo - round 4 checks (H9's 12-06 requests): kept modes (#8), Save / Undo state (#9, E4), friendly
// app names (#6), Title Case (#3), the left-click card's button. Fixtures only, never octo.ini.
using System;
using System.Drawing;
using System.IO;

static partial class SelfTest
{
    static void ChecksRound4()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "octo-kept-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".ini");
        string keptFile = Path.Combine(Path.GetTempPath(), "octo-kept-" + Guid.NewGuid().ToString("N") + ".txt");
        var oldClock = Buttons.Clock;
        int now = 7000000;
        Buttons.Clock = delegate { return now; };
        try
        {
            const string text = "[modes]\r\ndictation.forward = hex-hold\r\ndictation.back = tap Enter\r\nscaling.forward = tap Ctrl+Alt+S\r\nscaling.back = native\r\n" +
                                "[apps]\r\nclaude.exe = dictation\r\n* = dictation\r\n";
            File.WriteAllText(tmp, text);
            using (var osd = new Osd())
            {
                var b = new Buttons(osd, tmp);
                b.Kept = new KeptModes(keptFile);
                b.Load(Ini.Parse(File.ReadAllText(tmp)));

                b.OnApp(@"C:\fixture\notepad.exe");
                Check("kept: an app without a preset starts on the default", b.Mode == "dictation" && b.Source == "Default" && b.CanSave, b.Source);
                b.SetHere("scaling");
                Check("kept: a pick there is kept, not 'for now'", b.Mode == "scaling" && !b.IsOverride && b.Source == "Auto", b.Source);
                b.OnApp(@"C:\fixture\other.exe");
                Check("kept: another app is not affected", b.Mode == "dictation", b.Mode);
                b.OnApp(@"C:\fixture\notepad.exe");
                Check("kept: back in the app, its kept mode is back", b.Mode == "scaling" && b.Source == "Auto", b.Mode);
                Check("kept: Save is offered (no preset yet)", b.CanSave, null);

                var reread = new KeptModes(keptFile);
                Check("kept: survives a restart (kept-modes.txt)", reread.Get("notepad.exe") == "scaling" && reread.Count == 1, reread.Get("notepad.exe"));

                b.OnApp(@"C:\fixture\claude.exe");
                Check("kept: an app with a preset shows Preset, nothing to save", b.Source == "Preset" && !b.CanSave, b.Source);
                b.SetHere("scaling");
                Check("kept: a pick in an app with a preset is for now", b.IsOverride && b.Source == "For Now" && b.CanSave && b.Kept.Get("claude.exe") == null, b.Source);
                b.OnApp(@"C:\fixture\other.exe");
                b.OnApp(@"C:\fixture\claude.exe");
                Check("kept: ... and the preset is back after switching apps", b.Mode == "dictation" && b.Source == "Preset", b.Mode);

                b.OnApp(@"C:\fixture\notepad.exe");
                b.Pin(b.Mode, true);
                Check("save: makes the kept mode the preset and drops it from Kept", Ini.Parse(File.ReadAllText(tmp)).Get("apps", "notepad.exe", "") == "scaling" &&
                      b.Kept.Get("notepad.exe") == null && b.Source == "Preset" && !b.CanSave, b.Source);
                Check("save: Undo is offered for this app", b.CanUndo && b.UndoApp == "notepad.exe" && b.UndoText == "Undo Save", b.UndoText);
                b.UndoPin(true);
                Check("undo: no preset again and the kept mode is back", Ini.Parse(File.ReadAllText(tmp)).Get("apps", "notepad.exe", "(none)") == "(none)" &&
                      b.Kept.Get("notepad.exe") == "scaling" && b.Mode == "scaling" && b.Source == "Auto", b.Source);
                b.Forget("notepad.exe");
                Check("kept: Forget sends the app back to the default", b.Mode == "dictation" && b.Source == "Default" && b.Kept.Count == 0, b.Mode);
                Check("kept: ... and the file says so", new KeptModes(keptFile).Count == 0, null);
                Check("names: the app in front reads without .exe", b.ShownName == "Notepad", b.ShownName);
            }

            var k = new KeptModes(null);
            for (int i = 0; i < KeptModes.Max + 5; i++) k.Set("app" + i + ".exe", "scaling", "App " + i);
            Check("kept: at most " + KeptModes.Max + " apps, the oldest go first", k.Count == KeptModes.Max && k.Get("app0.exe") == null && k.Get("app" + (KeptModes.Max + 4) + ".exe") == "scaling", k.Count.ToString());
            Check("kept: the newest is listed first", k.Apps[0] == "app" + (KeptModes.Max + 4) + ".exe", k.Apps[0]);
            k.Set("bad\tname.exe", "scaling", "x");
            Check("kept: a name with a tab never enters the file", k.Get("bad\tname.exe") == null, null);
            k.Set("tabby.exe", "scaling", "Tab\tby");
            Check("kept: the name shown is cleaned of control characters", k.NameOf("tabby.exe") == "Tabby", k.NameOf("tabby.exe"));
            var k2 = new KeptModes(null);
            k2.Parse(k.Text());
            Check("kept: the file text round-trips", k2.Count == k.Count && k2.Get("tabby.exe") == "scaling" && k2.NameOf("tabby.exe") == "Tabby", k2.Count.ToString());
            var k3 = new KeptModes(null);
            k3.Parse("not-ours\nx.exe\tscaling\tX\n");
            Check("kept: a file without the header is ignored", k3.Count == 0, null);

            Check("names: notepad.exe -> Notepad", AppNames.FromExe("notepad.exe") == "Notepad", AppNames.FromExe("notepad.exe"));
            Check("names: no .exe stays as is, capitalized", AppNames.FromExe("steam") == "Steam", null);
            Check("names: a version description is used as written", AppNames.Pick("Google Chrome") == "Google Chrome", null);
            Check("names: trademark marks are dropped", AppNames.Pick("Claude\u00AE") == "Claude", AppNames.Pick("Claude\u00AE"));
            Check("names: a generic OS label is not a name", AppNames.Pick("Microsoft\u00AE Windows\u00AE Operating System") == null, null);
            Check("names: an over-long description falls back to the file name", AppNames.Pick("A Very Long Product Description Of Something") == null, null);
            Check("names: an unknown path reads as its file name", AppNames.For(@"C:\no such folder\lossless.exe") == "Lossless", AppNames.For(@"C:\no such folder\lossless.exe"));

            Check("title case: hyphenated words", Buttons.TitleCase("pass-through") == "Pass-Through", Buttons.TitleCase("pass-through"));
            Check("title case: empty stays empty", Buttons.TitleCase("") == "" && Buttons.TitleCase(null) == "", null);

            var card = new HudArt.Card { Title = "Scaling", Sub = "Notepad  \u00B7  Auto" };
            SizeFCheck(card);
            ChecksRound4Text();
            ChecksBandPaint();
            ChecksTrayWidth();
        }
        finally
        {
            Buttons.Clock = oldClock;
            try { File.Delete(tmp); } catch (IOException) { }
            try { File.Delete(keptFile); } catch (IOException) { }
        }
    }

    static void ChecksRound4Text()
    {
        Check("casing: a label gets Title Case", UiText.Title("Pause in fullscreen apps") == "Pause in Fullscreen Apps", UiText.Title("Pause in fullscreen apps"));
        Check("casing: the first and last words always", UiText.Title("in front of") == "In Front Of", UiText.Title("in front of"));
        Check("casing: after a colon a new phrase starts", UiText.Title("Dictation: forward") == "Dictation: Forward", UiText.Title("Dictation: forward"));
        Check("casing: hyphen and slash parts", UiText.Title("pass-through on/off") == "Pass-Through On/Off", UiText.Title("pass-through on/off"));
        Check("casing: names and code keep their spelling", UiText.Title("edit octo.ini via QWERTY and Ctrl+Alt+S") == "Edit octo.ini via QWERTY and Ctrl+Alt+S", UiText.Title("edit octo.ini via QWERTY and Ctrl+Alt+S"));
        Check("casing: words in brackets", UiText.Title("Games (game library folders)") == "Games (Game Library Folders)", UiText.Title("Games (game library folders)"));
        Check("casing: numbers stay", UiText.Title("hex cancel 250 ms") == "Hex Cancel 250 Ms" || UiText.Title("hex cancel 250 ms") == "Hex Cancel 250 ms", UiText.Title("hex cancel 250 ms"));
        Check("casing: a hint starts with a capital", UiText.Sentence("milliseconds between the two clicks") == "Milliseconds between the two clicks", null);
        Check("casing: a hint that starts with code stays", UiText.Sentence("octo.ini keeps it") == "octo.ini keeps it", null);
        Check("casing: empty and null are safe", UiText.Title("") == "" && UiText.Title(null) == "" && UiText.Sentence(null) == null, null);

        Check("settings: a mouse action shows friendly", SettingsWindow.MouseShow("hex-hold") == "Hex Hold" && SettingsWindow.MouseShow("tap Enter") == "Tap Enter" && SettingsWindow.MouseShow("NATIVE") == "Native", SettingsWindow.MouseShow("hex-hold"));
        Check("settings: ... and saves octo.ini's words", SettingsWindow.MouseIni("Hex Hold") == "hex-hold" && SettingsWindow.MouseIni("None") == "none" && SettingsWindow.MouseIni("tap Enter") == "tap Enter", SettingsWindow.MouseIni("Hex Hold"));
        Check("settings: a pad action shows friendly", SettingsWindow.ActionShow("left-click") == "Left Click" && SettingsWindow.ActionShow("tap MediaPlayPause") == "Tap MediaPlayPause" && SettingsWindow.ActionShow("display-cycle") == "Display Cycle" && SettingsWindow.ActionShow("none") == "None", SettingsWindow.ActionShow("left-click"));
        Check("settings: ... and saves octo.ini's words", SettingsWindow.ActionIni("Left Click") == "left-click" && SettingsWindow.ActionIni("Tap Escape") == "tap Escape" && SettingsWindow.ActionIni("Hex Hold") == "hex-hold" && SettingsWindow.ActionIni("Pad Off") == "pad-off", SettingsWindow.ActionIni("Left Click"));
        Check("settings: a typed pad action passes through", SettingsWindow.ActionIni("Tap Ctrl+F5") == "tap Ctrl+F5" && SettingsWindow.ActionIni("macro x") == "macro x" && SettingsWindow.ActionIni(SettingsWindow.ActionShow("repeat VolumeUp")) == "repeat VolumeUp", null);
        Check("settings: every pad preset survives the round trip", PadRoundTrip(), null);
        Check("settings: a typed custom action passes through both ways", SettingsWindow.MouseIni(SettingsWindow.MouseShow("tap Ctrl+F5")) == "tap Ctrl+F5", null);

        string e;
        Check("pad: flip-mode is an action (E2)", PadAction.Parse("flip-mode", out e).What == PadAction.Kind.FlipMode && e == null, e);
        Check("pad: save-mode is an action (E2)", PadAction.Parse("Save-Mode", out e).What == PadAction.Kind.SaveMode && e == null, e);
        Check("pad: both are offered in the Settings lists", Array.IndexOf(PadAction.Words, "flip-mode") >= 0 && Array.IndexOf(PadAction.Words, "save-mode") >= 0, null);
        Check("pad: a quick-menu slot named Flip mode gets a symbol", Lg.GlyphFor("Flip mode") == Theme.IcoRefresh && Lg.GlyphFor("Save mode") == Theme.IcoPin, null);

        var list = Shortcuts.List(Ini.Parse(DefaultIni.Text));
        string all = "";
        foreach (var s in list) all += s.Name + "=" + s.Keys + "\n";
        Check("shortcuts: Flip Mode lists Insert and the click chord", all.Contains("Flip Mode=Insert  \u00B7  Left+Right Click\n"), all);
        Check("shortcuts: Save Mode for App", all.Contains("Save Mode for App=Ctrl+Shift+Insert\n"), all);
        Check("shortcuts: Talk to Hex names the mouse button and RT", all.Contains("Talk to Hex=Hold or Double-Tap Forward (Dictation)") && all.Contains("RT"), all);
        Check("shortcuts: the on-screen keyboard is on LT", all.Contains("On-Screen Keyboard=LT\n"), all);
        Check("shortcuts: couch mode is a double-tap on Guide", all.Contains("Couch Mode=Double-Tap Guide"), all);
        Check("shortcuts: pad mouse on/off", all.Contains("Pad Mouse On/Off=" + Lg.PadCombo + "  \u00B7  Ctrl+Alt+G"), all);
        Check("shortcuts: quick menu", all.Contains("Quick Menu=Hold " + Lg.PadViewS + "\n"), all);
        Check("shortcuts: no name twice", NoDup(list), all);
        var custom = Shortcuts.List(Ini.Parse("[general]\nchord = off\nflip_key = F9\nmute_key = ctrl+alt+m\n[gamepad.map]\nguide+start = settings\na = left-click\n"));
        string c2 = "";
        foreach (var s in custom) c2 += s.Name + "=" + s.Keys + "\n";
        Check("shortcuts: follow the file (F9, no chord, Ctrl+Alt+M, Guide+Start)", c2.Contains("Flip Mode=F9\n") && c2.Contains("Mute Mics=Ctrl+Alt+M\n") && c2.Contains("Settings=Guide+" + Lg.PadStartS + "\n") && !c2.Contains("Left+Right"), c2);
        Check("shortcuts: plain clicks are not listed", !c2.Contains("=A\n"), c2);
        Check("shortcuts: one changed pad key keeps the other defaults (review)", c2.Contains("On-Screen Keyboard=LT") && c2.Contains("Couch Mode=Double-Tap Guide") && c2.Contains("RT"), c2);
        string kf = Path.Combine(Path.GetTempPath(), "octo-kept-bad-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            File.WriteAllText(kf, "something else\nnotepad.exe\tscaling\n");
            var kb = new KeptModes(kf);
            kb.Set("claude.exe", "dictation", "Claude");
            Check("kept: a file Octo doesn't understand is set aside before the first save (review)", File.Exists(kf + ".bad") && File.ReadAllText(kf + ".bad").StartsWith("something else") && new KeptModes(kf).Get("claude.exe") == "dictation", null);
        }
        finally { try { File.Delete(kf); File.Delete(kf + ".bad"); } catch (IOException) { } }
    }

    /// #12: a card asked for a band (as when the page scrolls) draws only the rows the band touches;
    /// inside the band the pixels must be the same as a full paint's, at every band position.
    static void ChecksBandPaint()
    {
        using (var card = new MacCard("Band card", "Rows for the band paint check") { Width = 360 })
        {
            for (int i = 0; i < 6; i++) card.AddRow("Row " + i, i % 2 == 0 ? "A hint under row " + i : null, new MacSwitch(i % 3 == 0));
            card.SetOpen(true, false);
            card.Arrange(360);
            int w = card.Width, h = card.Height;
            bool same = h > 200;
            string where = "height " + h;
            using (var full = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            using (var band = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(full)) card.PaintForTest(g, new Rectangle(0, 0, w, h));
                for (int y0 = 0; same && y0 + 6 <= h; y0 += 23)
                {
                    var r = new Rectangle(0, y0, w, 6);
                    using (var g = Graphics.FromImage(band))
                    {
                        g.Clear(Color.Transparent);
                        g.SetClip(r);
                        card.PaintForTest(g, r);
                    }
                    for (int y = r.Top; same && y < r.Bottom; y++)
                        for (int x = 0; x < w; x += 3)
                            if (full.GetPixel(x, y) != band.GetPixel(x, y)) { same = false; where = "band at " + y0 + ", px " + x + "," + y; break; }
                }
            }
            Check("scroll (#12): a card's band repaint matches its full paint", same, where);
        }
    }

    /// #10: the tray menu keeps less room around its text and arrow than WinForms' default.
    static void ChecksTrayWidth()
    {
        using (var plain = new System.Windows.Forms.ContextMenuStrip())
        using (var tray = new System.Windows.Forms.ContextMenuStrip())
        {
            foreach (var m in new[] { plain, tray })
            {
                TrayMenu.Apply(m);
                m.Items.Add("Couch Mode");
                var more = new System.Windows.Forms.ToolStripMenuItem("More");
                more.DropDownItems.Add("Open Log");
                m.Items.Add(more);
            }
            TrayMenu.Decorate(tray);
            TrayMenu.Decorate(plain);
            // plain: the same menu with WinForms' own room put back
            const System.Reflection.BindingFlags NI = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var tt = typeof(System.Windows.Forms.ToolStripDropDownMenu);
            var f = tt.GetField("scaledTextPadding", NI);
            var fa = tt.GetField("scaledArrowPadding", NI);
            var fs = tt.GetField("scaledArrowSize", NI);
            if (f != null && fa != null && fs != null)
            {
                f.SetValue(plain, new System.Windows.Forms.Padding(8, 1, 9, 1));
                fa.SetValue(plain, new System.Windows.Forms.Padding(0, 0, 8, 0));
                fs.SetValue(plain, 10);
            }
            bool fieldOk = f != null && ((System.Windows.Forms.Padding)f.GetValue(tray)).Right < ((System.Windows.Forms.Padding)f.GetValue(plain)).Right;
            Check("tray (#10): less room right of the text than WinForms gives", fieldOk, f == null ? "no field" : f.GetValue(tray) + " vs " + f.GetValue(plain));
            tray.PerformLayout(); plain.PerformLayout();
            Check("tray (#10): the menu comes out narrower", tray.PreferredSize.Width < plain.PreferredSize.Width - 8, tray.PreferredSize.Width + " vs " + plain.PreferredSize.Width);
        }
    }

    static bool PadRoundTrip()
    {
        foreach (string w in new[] { "none", "left-click", "right-click", "middle-click", "precision", "find-pointer", "tap Win+Shift+Left", "repeat PageDown", "keyboard", "hex-hold", "settings", "toggle", "pad-off", "couch", "keep-awake", "mute-mics", "maximize", "display-cycle", "show-desktop" })
            if (SettingsWindow.ActionIni(SettingsWindow.ActionShow(w)) != w) return false;
        return true;
    }

    static bool NoDup(System.Collections.Generic.List<Shortcuts.Item> list)
    {
        var seen = new System.Collections.Generic.HashSet<string>();
        foreach (var s in list) if (!seen.Add(s.Name)) return false;
        return true;
    }

    /// The card on a Settings page with this title (pages gained cards in round 4; never by index).
    static MacCard CardTitled(MacPage page, string title)
    {
        foreach (var c in page.Cards) if (c.Title == title) return c;
        throw new InvalidOperationException("no card '" + title + "' on the page");
    }

    static void SizeFCheck(HudArt.Card card)
    {
        float k = 1.5f;
        var plain = HudArt.Measure(card, k, 2000);
        Check("card: no button, no button rect", HudArt.ButtonRect(card, HudArt.CapsuleIn(plain, k), k).IsEmpty, null);
        card.Button = "Save";
        var with = HudArt.Measure(card, k, 2000);
        var cap = HudArt.CapsuleIn(with, k);
        var br = HudArt.ButtonRect(card, cap, k);
        Check("card: a button makes the capsule wider", with.Width > plain.Width, with.Width + " vs " + plain.Width);
        Check("card: the button sits inside the capsule's right end", br.Width > 0 && br.Right <= cap.Right && br.X > cap.X + cap.Height && br.Y >= cap.Y && br.Bottom <= cap.Bottom,
              br.ToString() + " in " + cap.ToString());
        using (var bmp = HudArt.Render(card, with, k, null, 0.35f))
        {
            var mid = bmp.GetPixel((int)(br.X + br.Width / 2), (int)(br.Y + 2 * k));
            Check("card: the button is drawn (opaque there)", mid.A > 0, mid.ToString());
        }
    }
}
