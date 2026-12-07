// Octo - offline self-test: rules, actions, key parsing, ini editing, shell detection.
// Touches no input, shows no windows. Writes selftest.txt and uses temporary fixtures.
using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Text;

static partial class SelfTest
{
    // Liquid Glass overhaul: each surface adds its checks in its own file (SelfTestKeyboards.cs, ...).
    static partial void ChecksGlass();
    static partial void ChecksKeyboards();
    static partial void ChecksOverlays();
    static partial void ChecksMenus();
    static partial void ChecksSettings();
    static partial void ChecksHexLaunch();
    static partial void ChecksHexMic();
    static partial void ChecksGpu();
    static partial void ChecksGpuKeyboards();
    static partial void ChecksGpuOverlays();
    static partial void ChecksGpuMenus();
    static partial void ChecksGpuBackdrop();
    static partial void ChecksGpuQa();
    static partial void ChecksUiPolish();
    static partial void ChecksLiquid();
    static partial void ChecksDroplet();

    static readonly StringBuilder report = new StringBuilder();
    static int fails, passes;

    static void Check(string name, bool ok, string detail)
    {
        if (ok) passes++; else fails++;
        report.AppendLine((ok ? "PASS  " : "FAIL  ") + name + (ok || detail == null ? "" : "   -> " + detail));
    }

    static string Vk(ushort[] v)
    {
        if (v == null) return "null";
        var parts = new string[v.Length];
        for (int i = 0; i < v.Length; i++) parts[i] = "0x" + v[i].ToString("X2");
        return string.Join(",", parts);
    }

    public static int Run(string dir)
    {
        try
        {
            LiquidGhost.TestKeepHidden = true;          // liquid motion never puts a ghost on the screen here
            Body();
            ChecksGlass();
            ChecksKeyboards();
            ChecksOverlays();
            ChecksMenus();
            ChecksSettings();
            ChecksHexLaunch();
            ChecksHexMic();
            ChecksGpu();
            ChecksGpuKeyboards();
            ChecksGpuOverlays();
            ChecksGpuMenus();
            ChecksGpuBackdrop();
            ChecksGpuQa();
            ChecksUiPolish();
            ChecksLiquid();
            ChecksDroplet();
            ChecksSettingsRound3();
            ChecksDpiFixtures();
            ChecksReview();
        }
        catch (Exception ex) { fails++; report.AppendLine("CRASH " + ex); }
        report.AppendLine();
        report.AppendLine(passes + " passed, " + fails + " failed");
        string text = report.ToString();
        try { File.WriteAllText(Path.Combine(dir, "selftest.txt"), text); } catch (Exception) { }   // the exit code still carries pass/fail when the report cannot be written
        if (Native.AttachConsole(-1)) { Console.WriteLine(); Console.Write(text); }
        return fails;
    }

    static void Body()
    {
        // ---- default settings
        var ini = Ini.Parse(DefaultIni.Text);
        var r = ButtonRules.From(ini);
        Check("default ini has no errors", r.Errors.Count == 0, string.Join(" | ", r.Errors.ToArray()));
        Check("modes are dictation, scaling", string.Join(",", r.Order.ToArray()) == "dictation,scaling", string.Join(",", r.Order.ToArray()));

        string why;
        Check("Claude -> dictation", r.Resolve(@"C:\Users\x\AppData\Local\AnthropicClaude\app-1\claude.exe", out why) == "dictation" && why.StartsWith("rule"), why);
        Check("Steam game -> scaling", r.Resolve(@"D:\SteamLibrary\steamapps\common\Elden Ring\Game\eldenring.exe", out why) == "scaling", why);
        Check("Epic game -> scaling", r.Resolve(@"C:\Program Files\Epic Games\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe", out why) == "scaling", why);
        Check("Epic launcher -> dictation", r.Resolve(@"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe", out why) == "dictation", why);
        Check("Steam client -> dictation", r.Resolve(@"C:\Program Files (x86)\Steam\steam.exe", out why) == "dictation", why);
        Check("Xbox game -> scaling", r.Resolve(@"E:\XboxGames\Forza\Content\forza.exe", out why) == "scaling", why);
        Check("Notepad -> default dictation", r.Resolve(@"C:\Windows\notepad.exe", out why) == "dictation" && why == "default", why);
        Check("unknown app -> default", r.Resolve("", out why) == "dictation", why);
        Check("folder must match whole name", !r.IsGame(@"C:\MyXboxGamesBackup\x.exe"), null);

        var d = r.Modes["dictation"];
        var s = r.Modes["scaling"];
        Check("dictation.forward = hex-hold", d.Forward.What == ButtonAction.Kind.HexHold, d.Forward.What.ToString());
        Check("dictation.back = tap Enter", d.Back.What == ButtonAction.Kind.Tap && Vk(d.Back.Vks) == "0x0D", Vk(d.Back.Vks));
        Check("scaling.forward = tap Ctrl+Alt+S", s.Forward.What == ButtonAction.Kind.Tap && Vk(s.Forward.Vks) == "0x11,0x12,0x53", Vk(s.Forward.Vks));
        // round 8 (H9 12-07): [buttons] back = tap Enter wins over scaling.back = native (every mode but pass-through)
        Check("scaling.back = Enter (the Back button setting)", s.Back.What == ButtonAction.Kind.Tap && Vk(s.Back.Vks) == "0x0D", s.Back.What.ToString());
        Check("flip dictation -> scaling", r.Next("dictation") == "scaling", r.Next("dictation"));
        Check("flip scaling -> dictation", r.Next("scaling") == "dictation", r.Next("scaling"));
        Check("hex cancel default 250", ini.GetInt("general", "hex_cancel_ms", 0, 0, 3000) == 250, null);
        Check("flip key Insert", ini.Get("general", "flip_key", "") == "Insert", ini.Get("general", "flip_key", ""));

        // ---- key parsing
        ushort[] v;
        Check("Ctrl+Win", KeyCombo.TryParse("Ctrl+Win", out v) && Vk(v) == "0x11,0x5B", Vk(v));
        Check("Enter", KeyCombo.TryParse("Enter", out v) && Vk(v) == "0x0D", Vk(v));
        Check("bad key rejected", !KeyCombo.TryParse("Ctrl+Banana", out v), null);
        Check("numeric name rejected", !KeyCombo.TryParse("13", out v), null);
        Check("Win is extended", KeyCombo.IsExtended(0x5B) && !KeyCombo.IsExtended(0x0D), null);
        uint mods, vk;
        Check("hotkey Ctrl+Shift+Insert", KeyCombo.TryParseHotkey("Ctrl+Shift+Insert", out mods, out vk) && mods == 6 && vk == 0x2D, mods + "/" + vk);
        Check("hotkey Insert", KeyCombo.TryParseHotkey("Insert", out mods, out vk) && mods == 0 && vk == 0x2D, mods + "/" + vk);

        // ---- actions + bad config
        string err;
        Check("hold Ctrl+Win", ButtonAction.Parse("hold Ctrl+Win", out err).What == ButtonAction.Kind.Hold, err);
        Check("unknown action rejected", ButtonAction.Parse("jump", out err) == null && err != null, err);
        var bad = ButtonRules.From(Ini.Parse("[modes]\nx.forward = jump\nx.back = tap Enter\n[apps]\nfoo.exe = nosuchmode\n"));
        Check("bad config reports 2 errors", bad.Errors.Count == 2, string.Join(" | ", bad.Errors.ToArray()));
        Check("bad config still usable", bad.Order.Count == 1 && bad.Modes["x"].Forward.What == ButtonAction.Kind.Native, null);
        var empty = ButtonRules.From(Ini.Parse(""));
        Check("empty config passes buttons through", empty.Modes[empty.DefaultMode].Forward.What == ButtonAction.Kind.Native, null);

        // ---- ini comments + editing
        var c = Ini.Parse("[a]\nk = tap Enter   ; send\nj = x;y\n");
        Check("inline comment stripped", c.Get("a", "k", "") == "tap Enter", c.Get("a", "k", ""));
        Check("';' without space kept", c.Get("a", "j", "") == "x;y", c.Get("a", "j", ""));
        string t0 = "; top\r\n[apps]\r\nclaude.exe = dictation   ; keep\r\n* = dictation\r\n\r\n[games]\r\nfolders = a\r\n";
        string t1 = Ini.SetInText(t0, "apps", "chrome.exe", "scaling");
        Check("add rule lands in [apps]", Ini.Parse(t1).Get("apps", "chrome.exe", "") == "scaling" && t1.IndexOf("chrome.exe") < t1.IndexOf("[games]"), t1);
        Check("comments kept", t1.Contains("; top") && t1.Contains("; keep"), null);
        string t2 = Ini.SetInText(t1, "apps", "CHROME.EXE", "dictation");
        Check("replace is case-insensitive", Ini.Parse(t2).Get("apps", "chrome.exe", "") == "dictation" && Count(t2, "hrome.exe") == 1, t2);
        string t3 = Ini.SetInText(t2, "apps", "chrome.exe", null);
        Check("remove rule", Ini.Parse(t3).Get("apps", "chrome.exe", null) == null && t3.Contains("claude.exe"), t3);
        string t4 = Ini.SetInText("[a]\nx = 1\n", "general", "chord", "off");
        Check("new section appended", Ini.Parse(t4).Get("general", "chord", "") == "off" && Ini.Parse(t4).Get("a", "x", "") == "1", t4);
        // review fixes: never insert under a trailing comment; duplicates all go; header comments
        string t5 = Ini.SetInText(DefaultIni.Text, "apps", "game.exe", "scaling");
        int at = t5.IndexOf("game.exe = scaling"), star = t5.IndexOf("* = dictation"), gamesComment = t5.IndexOf("; Folders that count");
        Check("pin lands right after the last [apps] rule", at > star && at < gamesComment, t5.Substring(Math.Max(0, star), Math.Min(160, t5.Length - Math.Max(0, star))));
        string t6 = Ini.SetInText("[apps]\na.exe = x\nb.exe = y\nA.EXE = z\n", "apps", "a.exe", null);
        Check("remove drops every duplicate", Ini.Parse(t6).Get("apps", "a.exe", null) == null && t6.Contains("b.exe"), t6);
        string t7 = Ini.SetInText("[apps]\na.exe = x\nA.exe = z\n", "apps", "a.exe", "q");
        Check("set leaves one line", Count(t7, "a.exe") == 1 && Ini.Parse(t7).Get("apps", "a.exe", "") == "q", t7);
        var t8 = Ini.Parse("[apps]   ; rules\nclaude.exe = dictation\n");
        Check("header with comment", t8.Get("apps", "claude.exe", "") == "dictation", null);
        Check("writer finds header with comment", Ini.SetInText("[apps]  ; x\nk = 1\n", "apps", "j", "2").IndexOf("[apps]", 1) < 0, null);

        // ---- shell windows never count as an app change
        Check("taskbar is shell", Foreground.IsShell("Shell_TrayWnd", @"C:\Windows\explorer.exe"), null);
        Check("desktop is shell", Foreground.IsShell("Progman", @"C:\Windows\explorer.exe"), null);
        Check("Start menu is shell", Foreground.IsShell("Windows.UI.Core.CoreWindow", @"C:\Windows\SystemApps\StartMenuExperienceHost.exe"), null);
        Check("Alt-Tab is shell", Foreground.IsShell("XamlExplorerHostIslandWindow", @"C:\Windows\explorer.exe"), null);
        Check("Explorer folder window is an app", !Foreground.IsShell("CabinetWClass", @"C:\Windows\explorer.exe"), null);
        Check("Claude is an app", !Foreground.IsShell("Chrome_WidgetWin_1", @"C:\x\claude.exe"), null);

        // ---- ini: replacing a value keeps the line's note
        string k1 = Ini.SetInText("[a]\nk = 1          ; note here\n", "a", "k", "2");
        Check("replace keeps inline comment", Ini.Parse(k1).Get("a", "k", "") == "2" && k1.Contains("; note here"), k1);

        // ---- gamepad config
        var pc = PadConfig.From(ini);
        Check("default gamepad config has no errors", pc.Errors.Count == 0, string.Join(" | ", pc.Errors.ToArray()));
        Check("pad A = left-click", pc.For("a").What == PadAction.Kind.LeftClick, null);
        Check("guide+down = repeat VolumeDown", pc.For("guide+down").What == PadAction.Kind.Repeat && Vk(pc.For("guide+down").Vks) == "0xAE", Vk(pc.For("guide+down").Vks));
        Check("guide+right = next track", Vk(pc.For("guide+right").Vks) == "0xB0", Vk(pc.For("guide+right").Vks));
        Check("stick clicks unused (wear)", pc.For("l3").What == PadAction.Kind.None && pc.For("r3").What == PadAction.Kind.None, null);
        Check("pad Y = MediaPlayPause", pc.For("y").What == PadAction.Kind.Tap && Vk(pc.For("y").Vks) == "0xB3", Vk(pc.For("y").Vks));
        Check("pad LT = keyboard", pc.For("lt").What == PadAction.Kind.Keyboard, null);
        Check("pad RT = hex-hold", pc.For("rt").What == PadAction.Kind.HexHold, null);
        Check("guide + face buttons free", pc.For("guide+x").What == PadAction.Kind.None && pc.For("guide+b").What == PadAction.Kind.None, null);
        Check("view = Win+Tab", Vk(pc.For("view").Vks) == "0x5B,0x09", Vk(pc.For("view").Vks));
        Check("streamed pads ignored by default", pc.IgnorePads.Contains("045E:028E") && !pc.IgnorePads.Contains("3537:103E"), null);
        Check("Playnite Fullscreen pauses the pad", pc.AutoOffApps.Contains("playnite.fullscreenapp.exe"), null);
        var legacy = PadConfig.From(Ini.Parse("[general]\nflip_key = Insert\n"));
        Check("ini without [gamepad] uses defaults", legacy.Errors.Count == 0 && legacy.For("x").What == PadAction.Kind.RightClick && legacy.Speed == 1600, null);
        var badPad = PadConfig.From(Ini.Parse("[gamepad]\nkeyboard = dvorak\n[gamepad.map]\na = jump\nzz = tap Enter\nguide+y = tap Win+D\n"));
        Check("bad pad config reports 3 errors", badPad.Errors.Count == 3, string.Join(" | ", badPad.Errors.ToArray()));
        Check("bad pad config falls back", badPad.For("a").What == PadAction.Kind.LeftClick && badPad.KeyboardStyle == "petals", null);
        Check("extra guide combo accepted", badPad.For("guide+y") != null && badPad.For("guide+y").What == PadAction.Kind.Tap, null);
        Check("button bits round-trip", PadConfig.BitOf("rt") == PadConfig.RT && PadConfig.NameOf(0x1000) == "a", null);

        // ---- Phase 3: quick menu, couch, new actions
        Check("quick menu: 8 default slots", pc.QuickAction[0].What == PadAction.Kind.Tap && pc.QuickLabel[0] == "Screenshot" && pc.QuickAction[7].What == PadAction.Kind.Couch, pc.QuickLabel[0] + "/" + pc.QuickLabel[7]);
        Check("quick menu: mute-mics slot", pc.QuickAction[3].What == PadAction.Kind.MuteMics, null);
        Check("double-tap Guide = couch", pc.For("guide+double").What == PadAction.Kind.Couch, null);
        string ql, qe;
        Check("quick slot without label", PadConfig.ParseQuick("keep-awake", out ql, out qe).What == PadAction.Kind.KeepAwake && ql == "keep-awake", ql);
        Check("quick slot bad action rejected", PadConfig.ParseQuick("Oops | fly", out ql, out qe) == null && qe != null, null);
        var badQ = PadConfig.From(Ini.Parse("[quickmenu]\nup = Oops | fly\n"));
        Check("bad quick slot falls back", badQ.Errors.Count == 1 && badQ.QuickLabel[0] == "Screenshot", string.Join(" | ", badQ.Errors.ToArray()));
        Check("default ini has couch + quickmenu", ini.Section("couch").Count == 1 && ini.Section("quickmenu").Count == 10, ini.Section("couch").Count + "/" + ini.Section("quickmenu").Count);
        Check("find-pointer action", PadAction.Parse("find-pointer", out err).What == PadAction.Kind.FindPointer, err);
        Check("show-desktop action (no keys)", PadAction.Parse("show-desktop", out err).What == PadAction.Kind.ShowDesktop && pc.QuickAction[5].What == PadAction.Kind.ShowDesktop, err);

        // ---- on-screen keyboard layout
        Check("keyboard style: a saved QWERTY opens Petals, no error (12-06 #15)", PadConfig.From(Ini.Parse("[gamepad]\nkeyboard = QWERTY\n")).KeyboardStyle == "petals" && PadConfig.From(Ini.Parse("[gamepad]\nkeyboard = QWERTY\n")).Errors.Count == 0, null);
        Check("keyboard style: a saved spiral opens Petals too", PadConfig.From(Ini.Parse("[gamepad]\nkeyboard = spiral\n")).KeyboardStyle == "petals", null);
        Check("petals: up/right/down/left", KbLayout.PetalPick(0, 1) == 0 && KbLayout.PetalPick(1, 0) == 2 && KbLayout.PetalPick(0, -1) == 4 && KbLayout.PetalPick(-1, 0) == 6, null);
        Check("petals: centre = none", KbLayout.PetalPick(0.2, 0.1) == -1, null);
        Check("petals: A on first petal = c", KbLayout.PetalChar(0, 2, false, false) == "c" && KbLayout.PetalChar(0, 2, false, true) == "C", null);
        Check("petals: numbers page", KbLayout.PetalChar(0, 0, true, false) == "1", null);
        PetalArtChecks();
        MenuChecks();
        SettingsChecks();

        Check("'&' is on the keyboard", KbLayout.PetalsNum[3].Contains("&"), null);
        Check("ini: HasSection", Ini.HasSection("[a]\n[gamepad.map]  ; x\n", "gamepad.map") && !Ini.HasSection("[gamepad.mapx]\n", "gamepad.map"), null);
        Check("browser keys are extended", KeyCombo.IsExtended(0xA6) && KeyCombo.IsExtended(0xA7), null);
        Check("'guide' alone is not a control", PadConfig.From(Ini.Parse("[gamepad.map]\nguide = tap Enter\n")).Errors.Count == 1, null);
        {
            const string h = "{\"sessions\":[{\"started_unix_ms\": 1000, \"ended_unix_ms\": 90000},{\"ended_unix_ms\":50000}]}";
            Check("after-stream: newest end found", StreamMic.NewestEnd(h) == 90000, StreamMic.NewestEnd(h).ToString());
            Check("after-stream: open session = max", StreamMic.NewestEnd("[{\"ended_unix_ms\": 90000},{\"ended_unix_ms\": null}]") == long.MaxValue, null);
            Check("after-stream: no sessions = -1", StreamMic.NewestEnd("{\"sessions\":[]}") == -1, null);
            Check("after-stream: state written after the end = live", StreamMic.StartedSince(90000, 94900), null);
            Check("after-stream: state older than the end = not live", !StreamMic.StartedSince(90000, 82000), null);
            Check("after-stream: no history = not known live", !StreamMic.StartedSince(-1, 82000), null);
            Check("after-stream: default ini has after_stream_mic = none", Ini.Parse(DefaultIni.Text).Get("general", "after_stream_mic", "x") == "none", null);
        }
        Check("default ini text = gamepad + map sections", PadConfig.DefaultIniText.Contains("[gamepad]") && PadConfig.DefaultMapText.Contains("[gamepad.map]") && !PadConfig.DefaultGamepadText.Contains("[gamepad.map]"), null);

        // ---- UI scaling + keyboard spot
        Check("scale: 27in 1440p @100% = 1", Math.Abs(UiScale.Fit(1f, 2560, 1400, 460, 540, 0.96f) - 1f) < 0.001f, null);
        Check("scale: 4K @150% = 1.5", Math.Abs(UiScale.Fit(1.5f, 3840, 2100, 460, 540, 0.96f) - 1.5f) < 0.001f, null);
        float phone = UiScale.Fit(3f, 2400, 1080, 460, 540, 0.96f);
        Check("scale: phone @300% fits the screen", phone < 3f && 540 * phone <= 1080 * 0.96f + 0.5f, phone.ToString());
        Check("scale: never microscopic", UiScale.Fit(0.1f, 800, 600, 460, 540, 0.96f) >= 0.35f, null);
        float sx, sy;
        PadConfig.ParseSpot("0.500,0.780", out sx, out sy);
        Check("keyboard spot parses", Math.Abs(sx - 0.5f) < 1e-6 && Math.Abs(sy - 0.78f) < 1e-6, sx + "," + sy);
        PadConfig.ParseSpot("2,banana", out sx, out sy);
        Check("bad keyboard spot = bottom-centre", sx == -1 && sy == -1, null);

        // ---- pointer maths
        Check("absolute mapping lands on the pixel", AbsoluteOk(0, 2560) && AbsoluteOk(-1920, 4480) && AbsoluteOk(0, 7680), null);
        double ux, uy, m;
        Gamepad.Stick(0, 0, 0.22, out ux, out uy, out m);
        Check("stick at rest = no motion", m == 0, m.ToString());
        Gamepad.Stick(32767, 0, 0.22, out ux, out uy, out m);
        Check("stick full right = 1", Math.Abs(m - 1) < 1e-9 && Math.Abs(ux - 1) < 1e-9, m + "/" + ux);
        Gamepad.Stick(-32768, 0, 0.22, out ux, out uy, out m);
        Check("stick full left clamps", Math.Abs(m - 1) < 1e-9 && ux < 0, m.ToString());
        Gamepad.Stick(5000, 0, 0.22, out ux, out uy, out m);
        Check("small stick drift ignored", m == 0, m.ToString());

        // ---- default ini now carries the gamepad sections
        Check("default ini has [gamepad.map]", ini.Section("gamepad.map").Count >= 20, ini.Section("gamepad.map").Count.ToString());

        // ---- Hex CLI present (read-only check, does not start dictation)
        string cli = Hex.CliPath();
        Check("Hex CLI found", cli != null, "no hex.com under %APPDATA%\\hex");
    }

    /// Windows maps absolute 0..65535 back with floor(n * size / 65536): every pixel must round-trip.
    static bool AbsoluteOk(int origin, int size)
    {
        for (int px = origin; px < origin + size; px += 7)
        {
            int n = Gamepad.ToAbsolute(px, origin, size);
            if (origin + (int)Math.Floor(n * (double)size / 65536) != px) return false;
        }
        int last = Gamepad.ToAbsolute(origin + size - 1, origin, size);
        return origin + (int)Math.Floor(last * (double)size / 65536) == origin + size - 1;
    }

    static int Count(string s, string sub)
    {
        int n = 0, i = 0;
        while ((i = s.IndexOf(sub, i, StringComparison.OrdinalIgnoreCase)) >= 0) { n++; i += sub.Length; }
        return n;
    }

    // ---------------------------------------------------------------- Apple-style petal keyboard
    static void MenuChecks()
    {
        // two monitors side by side: 0..2560 and 2560..5120 (work areas end above the taskbar)
        var left = new Rectangle(0, 0, 2560, 1392);
        var dir = TrayMenu.Side(new Rectangle(2200, 900, 300, 400), new Size(320, 200), left, false);
        Check("submenu near a monitor's right edge opens left (not onto the next display)", dir == ToolStripDropDownDirection.Left, dir.ToString());
        dir = TrayMenu.Side(new Rectangle(1000, 900, 300, 400), new Size(320, 200), left, false);
        Check("submenu with room opens right", dir == ToolStripDropDownDirection.Right, dir.ToString());
        dir = TrayMenu.Side(new Rectangle(700, 900, 300, 400), new Size(320, 200), left, true);
        Check("a cascade that went left keeps going left", dir == ToolStripDropDownDirection.Left, dir.ToString());
        dir = TrayMenu.Side(new Rectangle(100, 900, 300, 400), new Size(320, 200), left, true);
        Check("...unless it doesn't fit there", dir == ToolStripDropDownDirection.Right, dir.ToString());
        var f = TrayMenu.Fit(new Rectangle(2497, 1200, 320, 300), new Rectangle(2200, 900, 300, 400), left);
        Check("an open submenu that ran onto the next monitor is moved back beside its parent", f.Right <= 2560 && f.X == 2200 - 320 && f.Bottom <= 1392, f.ToString());
        string main, hint;
        TrayMenu.SplitHint("Couch mode  (double-tap Guide)", out main, out hint);
        Check("menu hint split", main == "Couch mode" && hint == "double-tap Guide", main + " | " + hint);
        TrayMenu.SplitHint("Use dictation here (until you switch apps)", out main, out hint);
        Check("single-space brackets stay in the text", hint == null, main);
    }

    // ---------------------------------------------------------------- Settings window logic (no window made)
    static void SettingsChecks()
    {
        // free text the ini would cut at an inline comment is refused before it is written
        string[] risky = { "Headset Mic #2", "Slot #1 | tap Enter", "a ;b", "#x", ";x", "tab\t#x" };
        string[] fine = { "Mic#2", "x;y", "tap Ctrl+Shift+T", "Mute mics | mute-mics", "USB/XLR Condenser Mic A04 Gen2", "" };
        bool allRisky = true, allFine = true;
        string detail = "";
        foreach (string v in risky)
        {
            string back = Ini.Parse(Ini.SetInText("[a]\n", "a", "k", v)).Get("a", "k", null);
            if (SettingsWindow.CheckComment(v) == null || back == v) { allRisky = false; detail += " risky:" + v + "->" + back; }
        }
        foreach (string v in fine)
        {
            string back = Ini.Parse(Ini.SetInText("[a]\n", "a", "k", v)).Get("a", "k", null);
            if (SettingsWindow.CheckComment(v) != null || back != v) { allFine = false; detail += " fine:" + v + "->" + back; }
        }
        Check("settings: \" #\" / \" ;\" in a value is refused (the ini would cut it)", allRisky, detail);
        Check("settings: values the ini keeps whole are accepted", allFine, detail);

        // "game" and "game.exe" are one rule
        Check("settings: game = game.exe = GAME.EXE", SettingsWindow.ExeKey("game") == "game.exe" && SettingsWindow.ExeKey(" GAME.EXE ") == "GAME.EXE", SettingsWindow.ExeKey("game"));
        Check("settings: duplicate app rule found", SettingsWindow.DuplicateRule(new[] { "game", "other.exe", "Game.EXE" }) == 2, null);
        Check("settings: distinct app rules pass", SettingsWindow.DuplicateRule(new[] { "a.exe", "b", "", "" }) == -1, null);

        // decimal fields keep the ini's "." whatever the region, and step exactly
        decimal dv;
        Check("number: decimals format with a point", MacNumber.Format(2.2m, 1) == "2.2" && MacNumber.Format(1m, 1) == "1.0" && MacNumber.Format(2.25m, 1) == "2.3" && MacNumber.Format(1600m, 0) == "1600", MacNumber.Format(2.25m, 1));
        Check("number: '2,5' and ' 2.5 ' parse, words don't", MacNumber.TryParse("2,5", out dv) && dv == 2.5m && MacNumber.TryParse(" 2.5 ", out dv) && !MacNumber.TryParse("abc", out dv), null);
        Check("number: places as written", MacNumber.PlacesIn("2.25") == 2 && MacNumber.PlacesIn("1") == 0 && MacNumber.PlacesIn("1.0") == 1, null);

        // combo Up/Down: presets step, a value of your own opens the list instead of being replaced
        var presets = new[] { "a", "b", "c" };
        Check("combo: Down steps to the next preset", MacCombo.StepPreset(presets, "b", true) == 2 && MacCombo.StepPreset(presets, "c", true) == 2 && MacCombo.StepPreset(presets, "A", false) == 0, null);
        Check("combo: a custom value is never replaced by Up/Down", MacCombo.StepPreset(presets, "tap F13", true) == -1 && MacCombo.StepPreset(presets, "", false) == -1, null);

        // Settings pop-ups: words only, no tray icons; the tray menu keeps its icons
        using (var pop = new ContextMenuStrip())
        using (var tray = new ContextMenuStrip())
        {
            TrayMenu.Apply(pop);
            TrayMenu.Apply(tray);
            foreach (var m in new[] { pop, tray })
                foreach (string t in new[] { "Settings | settings", "Couch mode | couch", "Pad mouse on/off | toggle" })
                    m.Items.Add(new ToolStripMenuItem(t));
            TrayMenu.MarkSettings(pop, 1.5f);
            TrayMenu.Decorate(pop);
            TrayMenu.Decorate(tray);
            Color dot;
            Check("menus: a Settings pop-up gets no icons or icon column", !TrayMenu.HasIcons(pop) && TrayMenu.GlyphOf(pop.Items[0], out dot) == null, null);
            Check("menus: the tray menu keeps its icons", TrayMenu.HasIcons(tray) && TrayMenu.GlyphOf(tray.Items[0], out dot) == Theme.IcoSettings, null);
            Check("menus: a Settings pop-up uses its control's scale", Math.Abs(TrayMenu.ScaleOf(pop) - 1.5f) < 1e-4, TrayMenu.ScaleOf(pop).ToString());
            Check("menus: one shared menu font (no font per menu)", ReferenceEquals(pop.Font, tray.Font), null);
        }
        using (var hm = MacUi.Menu(null, new[] { "none", MacUi.Head("Mouse"), "left-click", MacUi.Head("Keys"), "tap Enter" }, "tap enter", 1f))
        {
            int heads = 0, seps = 0;
            foreach (ToolStripItem it in hm.Items) { if (TrayMenu.IsHeader(it)) heads++; if (it is ToolStripSeparator) seps++; }
            var chk = MacUi.CheckedItem(hm);
            Check("pop-up list: headers + a hairline before each, current item ticked", heads == 2 && seps == 2 && chk != null && chk.Text == "tap Enter" && !hm.Items[2].Enabled && hm.Items[1] is ToolStripSeparator, heads + "/" + seps);
            // widened to its button: the items (and so the blue highlight) reach the menu's right edge
            int want = hm.GetPreferredSize(Size.Empty).Width + 120;
            MacUi.Widen(hm, want);
            int narrowest = int.MaxValue;
            foreach (ToolStripItem it in hm.Items) if (it is ToolStripMenuItem) narrowest = Math.Min(narrowest, it.Bounds.Right);
            Check("pop-up list: widened items span the menu", hm.GetPreferredSize(Size.Empty).Width >= want && narrowest >= want - 4, narrowest + " vs " + want);
        }
    }

    static void PetalArtChecks()
    {
        // petal shape: inside the ring, constant 8 px gap to the next petal
        float cx = PetalArt.CX, cy = PetalArt.CY;
        using (var p0 = PetalArt.PetalPath(cx, cy, 0, 1f))
        using (var p1 = PetalArt.PetalPath(cx, cy, 1, 1f))
        {
            p0.Flatten(null, 0.05f);
            p1.Flatten(null, 0.05f);
            var a = p0.PathPoints;
            var b = p1.PathPoints;
            double rMin = 1e9, rMax = 0, gap = 1e9;
            foreach (var q in a)
            {
                double r = Math.Sqrt((q.X - cx) * (q.X - cx) + (q.Y - cy) * (q.Y - cy));
                rMin = Math.Min(rMin, r);
                rMax = Math.Max(rMax, r);
                foreach (var t in b) gap = Math.Min(gap, Math.Sqrt((q.X - t.X) * (q.X - t.X) + (q.Y - t.Y) * (q.Y - t.Y)));
            }
            Check("petal art: petal stays in its ring", rMin >= PetalArt.Ri - 0.6 && rMax <= PetalArt.Ro + 0.6, rMin.ToString("0.0") + ".." + rMax.ToString("0.0"));
            Check("petal art: 8 px gap between petals", gap > 7.4 && gap < 8.6, gap.ToString("0.00"));
        }
        // the canvas holds the disc, the side panels and the field with room for their shadows
        var field = PetalArt.FieldRect(1f);
        Check("petal art: field under the disc, inside the canvas", field.Top >= PetalArt.CY + PetalArt.R && field.Bottom + 20 <= PetalArt.H && field.Left >= 0 && field.Right <= PetalArt.W, field.ToString());
        Check("petal art: canvas size", KeyboardOverlay.LogicalSize ==new System.Drawing.Size(PetalArt.W, PetalArt.H), null);
        Check("petal art: long text fades instead of clipping", PetalArt.Overflows(500, 468, 1f) && !PetalArt.Overflows(300, 468, 1f), null);
        // glass: tint follows the brightness behind, blur keeps flat colour flat, an impulse spreads evenly
        var flat = new int[20 * 20];
        for (int i = 0; i < flat.Length; i++) flat[i] = unchecked((int)0xFF336699);
        Glass.Blur(flat, 20, 20, 3f);
        bool same = true;
        foreach (int c in flat) same &= c == unchecked((int)0xFF336699);
        Check("glass: blur keeps a flat colour", same, null);
        var dot = new int[41 * 41];
        for (int y = 18; y <= 22; y++) for (int x = 18; x <= 22; x++) dot[y * 41 + x] = unchecked((int)0xFFFFFFFF);
        Glass.Blur(dot, 41, 41, 3f);
        int left = dot[20 * 41 + 14] & 255, right = dot[20 * 41 + 26] & 255, up = dot[14 * 41 + 20] & 255, down = dot[26 * 41 + 20] & 255, mid = dot[20 * 41 + 20] & 255;
        Check("glass: blur spreads evenly", Math.Abs(left - right) <= 1 && Math.Abs(left - up) <= 1 && Math.Abs(up - down) <= 1 && mid > left && left > 0, mid + "/" + left + "/" + right + "/" + up + "/" + down);
        var grey = new[] { unchecked((int)0xFF808080) };
        Glass.Saturate(grey, 1.3f);
        Check("glass: saturation leaves grey grey", grey[0] == unchecked((int)0xFF808080), grey[0].ToString("X8"));
        // streaming display: its own size, smaller on a taller tablet stream
        Check("stream: adapters", Displays.IsStreamAdapter("Rubylight Virtual Display") && Displays.IsStreamAdapter("Parsec Virtual Display Adapter") && !Displays.IsStreamAdapter("NVIDIA GeForce RTX 4070") && !Displays.IsStreamAdapter(""), null);
        Check("stream: phone 1080p = 1, tablet 1504 = 0.8", Math.Abs(KeyboardOverlay.StreamFactor(1080) - 1f) < 1e-4 && Math.Abs(KeyboardOverlay.StreamFactor(1504) - 0.798f) < 0.002f, KeyboardOverlay.StreamFactor(1504).ToString());
        Check("stream: default ini size 1.5", Math.Abs(PadConfig.From(Ini.Parse("")).KbStreamSize - 1.5f) < 1e-4, null);
        // caret blink: solid while typing, then on / off
        Check("caret: solid after typing, blinks later", KeyboardOverlay.CaretAlpha(0.2) == 1f && KeyboardOverlay.CaretAlpha(0.6 + 0.7) == 0f && KeyboardOverlay.CaretAlpha(0.6 + 0.2) == 1f, null);
        // the real snapshot (taken each time the keyboard opens): works, and is quick enough not to delay the open
        var scr = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using (var shot = GlassSource.FromScreen(scr, 30f))
        {
            long ms = sw.ElapsedMilliseconds;
            Check("glass: screen snapshot works and is quick", shot != null && ms < 250, (shot == null ? "null" : "ok") + ", " + ms + " ms for " + scr.Width + "x" + scr.Height);
        }
        // round 5: the popups and keyboards use Windows 11's Segoe UI Variable (Segoe UI on Windows 10)
        string artFace = Fonts.Art(15, 600, false).FontFamily.Name, bigFace = Fonts.Art(31, 500, true).FontFamily.Name;
        Check("fonts: popups use Segoe UI", artFace.StartsWith("Segoe UI") && bigFace.StartsWith("Segoe UI"), artFace + " / " + bigFace);
        Check("fonts: Variable Text and Display cuts", !Fonts.UiVariable || (artFace == "Segoe UI Variable Text Semibold" && bigFace == "Segoe UI Variable Display Semib"), artFace + " / " + bigFace);
    }
}
