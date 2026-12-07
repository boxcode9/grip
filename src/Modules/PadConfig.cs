// Grip - Gamepad module settings: [gamepad] and [gamepad.map] in grip.ini.
using System;
using System.Collections.Generic;
using System.Globalization;

sealed class PadAction
{
    public enum Kind { None, Tap, Hold, Repeat, LeftClick, RightClick, MiddleClick, Keyboard, Precision, HexHold, Settings, Maximize, DisplayCycle, PadOff, Toggle,
                       Couch, KeepAwake, MuteMics, FindPointer, ShowDesktop, FlipMode, SaveMode }
    public Kind What;
    public ushort[] Vks;
    public string Text;

    /// Every action word, for the Settings dropdowns and error messages.
    public static readonly string[] Words =
    {
        "left-click", "right-click", "middle-click", "tap <keys>", "hold <keys>", "repeat <keys>", "keyboard", "precision",
        "hex-hold", "settings", "maximize", "display-cycle", "pad-off", "toggle", "couch", "keep-awake", "mute-mics", "find-pointer", "show-desktop", "flip-mode", "save-mode", "none"
    };

    public static PadAction Parse(string spec, out string error)
    {
        error = null;
        var a = new PadAction();
        a.Text = (spec ?? "").Trim();
        string s = a.Text.ToLowerInvariant();
        switch (s)
        {
            case "": case "none": a.What = Kind.None; return a;
            case "left-click": case "click": a.What = Kind.LeftClick; return a;
            case "right-click": a.What = Kind.RightClick; return a;
            case "middle-click": a.What = Kind.MiddleClick; return a;
            case "keyboard": a.What = Kind.Keyboard; return a;
            case "precision": a.What = Kind.Precision; return a;
            case "hex-hold": case "hex": a.What = Kind.HexHold; return a;
            case "settings": a.What = Kind.Settings; return a;
            case "maximize": a.What = Kind.Maximize; return a;
            case "display-cycle": a.What = Kind.DisplayCycle; return a;
            case "pad-off": a.What = Kind.PadOff; return a;
            case "toggle": a.What = Kind.Toggle; return a;
            case "couch": a.What = Kind.Couch; return a;
            case "keep-awake": a.What = Kind.KeepAwake; return a;
            case "mute-mics": a.What = Kind.MuteMics; return a;
            case "find-pointer": a.What = Kind.FindPointer; return a;
            case "show-desktop": a.What = Kind.ShowDesktop; return a;
            // 12-06 (E2): mode control without keyboard or tray, e.g. in a quick-menu slot
            case "flip-mode": a.What = Kind.FlipMode; return a;   // the next mode for the app in front (like Insert)
            case "save-mode": a.What = Kind.SaveMode; return a;   // save it for this app (like Ctrl+Shift+Insert; again within 5 s undoes)
        }
        int sp = a.Text.IndexOf(' ');
        string verb = sp > 0 ? s.Substring(0, sp) : s;
        string combo = sp > 0 ? a.Text.Substring(sp + 1).Trim() : "";
        if (verb == "tap" || verb == "hold" || verb == "repeat")
        {
            if (!KeyCombo.TryParse(combo, out a.Vks)) { error = "unknown keys \"" + combo + "\""; return null; }
            a.What = verb == "tap" ? Kind.Tap : verb == "hold" ? Kind.Hold : Kind.Repeat;
            return a;
        }
        error = "unknown action \"" + a.Text + "\" (use " + string.Join(", ", Words) + ")";
        return null;
    }
}

sealed class PadConfig
{
    // Button bits: XInput's 16 plus the two triggers as virtual buttons.
    public const uint LT = 0x10000, RT = 0x20000;
    public static readonly string[] Names = { "up", "down", "left", "right", "start", "view", "l3", "r3", "lb", "rb", "guide", "a", "b", "x", "y", "lt", "rt" };
    public static readonly uint[] Bits = { 0x1, 0x2, 0x4, 0x8, 0x10, 0x20, 0x40, 0x80, 0x100, 0x200, 0x400, 0x1000, 0x2000, 0x4000, 0x8000, LT, RT };

    public static uint BitOf(string name)
    {
        for (int i = 0; i < Names.Length; i++) if (Names[i] == name) return Bits[i];
        return 0;
    }

    public static string NameOf(uint bit)
    {
        for (int i = 0; i < Bits.Length; i++) if (Bits[i] == bit) return Names[i];
        return "?";
    }

    /// Default map, in Settings-window order. Bold rows in PLAN.md are Controller Companion's own defaults.
    public static readonly string[,] DefaultMap =
    {
        { "a", "left-click" }, { "b", "tap Escape" }, { "x", "right-click" }, { "y", "tap MediaPlayPause" },
        { "lb", "tap BrowserBack" }, { "rb", "tap BrowserForward" }, { "lt", "keyboard" }, { "rt", "hex-hold" },
        { "up", "repeat Up" }, { "down", "repeat Down" }, { "left", "repeat Left" }, { "right", "repeat Right" },
        { "l3", "none" }, { "r3", "none" }, { "view", "tap Win+Tab" }, { "start", "tap Ctrl+Escape" },
        { "guide+up", "repeat VolumeUp" }, { "guide+down", "repeat VolumeDown" }, { "guide+left", "tap MediaPreviousTrack" },
        { "guide+right", "tap MediaNextTrack" }, { "guide+x", "none" }, { "guide+y", "none" }, { "guide+a", "none" },
        { "guide+lb", "tap Win+Shift+Left" }, { "guide+rb", "tap Win+Shift+Right" }, { "guide+start", "settings" },
        { "guide+b", "none" }, { "guide+double", "couch" }
    };

    public bool Enabled = true, EdgeBoost = true, SmoothScroll = true, AutoOffFullscreen = true, Rumble = true, OffAtShutdown = true, Debug, FindPointer = true, QuickMenu = true;
    public int QuickHoldMs = 350;
    public float KbPosX = -1, KbPosY = -1, KbSize = 1f;   // keyboard spot (fraction of the screen; -1 = bottom-centre) + size
    public float KbStreamX = -1, KbStreamY = -1, KbStreamSize = 1.5f;   // the same on a streaming display (phone / tablet)
    /// Quick menu: 8 slots, 0 = up then clockwise. Label + action ("Screenshot | tap Win+Shift+S").
    public readonly string[] QuickLabel = new string[8];
    /// The labels as the menu shows them: Title Case (round 8, H9 12-06 #3), whatever case the ini has.
    public readonly string[] QuickShown = new string[8];
    public readonly PadAction[] QuickAction = new PadAction[8];
    public static readonly string[] QuickKeys = { "up", "up-right", "right", "down-right", "down", "down-left", "left", "up-left" };
    public static readonly string[] QuickDefaults =
    {
        "Screenshot | tap Win+Shift+S", "Record clip | tap Win+Alt+R", "Lossless Scaling | tap Ctrl+Alt+S", "Mute mics | mute-mics",
        "Close window | tap Alt+F4", "Show desktop | show-desktop", "Switch window | tap Alt+Tab", "Couch mode | couch"
    };
    public int Speed = 1600, PrecisionPct = 30, DeadzonePct = 22, ScrollSpeed = 14, RepeatDelay = 350, RepeatMs = 70;
    public double Accel = 2.2;
    public string KeyboardStyle = "petals", PauseKey = "Ctrl+Alt+G";
    public readonly HashSet<string> AutoOffApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> IgnorePads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, PadAction> Map = new Dictionary<string, PadAction>(StringComparer.OrdinalIgnoreCase);
    public readonly List<string> Errors = new List<string>();

    public static PadConfig From(Ini ini)
    {
        var c = new PadConfig();
        const string S = "gamepad";
        c.Enabled = ini.GetBool(S, "enabled", true);
        c.Debug = ini.GetBool("general", "debug", false);
        c.Speed = ini.GetInt(S, "speed", 1600, 200, 8000);
        c.Accel = GetDouble(ini, S, "accel", 2.2, 1.0, 4.0);
        c.PrecisionPct = ini.GetInt(S, "precision", 30, 5, 100);
        c.DeadzonePct = ini.GetInt(S, "deadzone", 22, 3, 60);
        c.ScrollSpeed = ini.GetInt(S, "scroll_speed", 14, 1, 80);
        c.SmoothScroll = ini.GetBool(S, "smooth_scroll", true);
        c.EdgeBoost = ini.GetBool(S, "edge_boost", true);
        c.AutoOffFullscreen = ini.GetBool(S, "auto_off_fullscreen", true);
        c.Rumble = ini.GetBool(S, "rumble", true);
        c.OffAtShutdown = ini.GetBool(S, "off_at_shutdown", true);
        c.RepeatDelay = ini.GetInt(S, "repeat_delay_ms", 350, 100, 2000);
        c.RepeatMs = ini.GetInt(S, "repeat_ms", 70, 15, 1000);
        c.PauseKey = ini.Get(S, "pause_key", "Ctrl+Alt+G");
        c.FindPointer = ini.GetBool(S, "find_pointer", true);
        ParseSpot(ini.Get(S, "keyboard_pos", ""), out c.KbPosX, out c.KbPosY);
        c.KbSize = (float)GetDouble(ini, S, "keyboard_size", 1.0, 0.4, 3.0);
        ParseSpot(ini.Get(S, "keyboard_pos_stream", ""), out c.KbStreamX, out c.KbStreamY);
        c.KbStreamSize = (float)GetDouble(ini, S, "keyboard_size_stream", 1.5, 0.4, 3.0);
        c.QuickMenu = ini.GetBool("quickmenu", "enabled", true);
        c.QuickHoldMs = ini.GetInt("quickmenu", "hold_ms", 350, 150, 1500);
        for (int q = 0; q < 8; q++)
        {
            string spec = ini.Get("quickmenu", QuickKeys[q], QuickDefaults[q]);
            string label, err;
            var qa = ParseQuick(spec, out label, out err);
            if (qa == null) { c.Errors.Add("[quickmenu] " + QuickKeys[q] + ": " + err); qa = ParseQuick(QuickDefaults[q], out label, out err); }
            c.QuickLabel[q] = label;
            c.QuickShown[q] = UiText.Title(label ?? "");
            c.QuickAction[q] = qa;
        }
        string style = ini.Get(S, "keyboard", "petals").ToLowerInvariant();
        // 12-06 (#15): Petals is the only on-screen keyboard H9 keeps; a saved spiral / qwerty opens Petals
        if (style == "spiral" || style == "qwerty") style = "petals";
        if (style != "petals") { c.Errors.Add("[gamepad] keyboard: \"" + style + "\" (use petals)"); style = "petals"; }
        c.KeyboardStyle = style;
        Split(ini.Get(S, "auto_off_apps", "Playnite.FullscreenApp.exe"), c.AutoOffApps);
        Split(ini.Get(S, "never", ""), c.Never);
        Split(ini.Get(S, "ignore_pads", "045E:028E"), c.IgnorePads);

        for (int i = 0; i < DefaultMap.GetLength(0); i++)
        {
            string key = DefaultMap[i, 0];
            string spec = ini.Get("gamepad.map", key, DefaultMap[i, 1]);
            string err;
            var a = PadAction.Parse(spec, out err);
            if (a == null)
            {
                c.Errors.Add("[gamepad.map] " + key + ": " + err);
                a = PadAction.Parse(DefaultMap[i, 1], out err);
            }
            c.Map[key] = a;
        }
        // Extra guide combos the defaults don't list (e.g. guide+y, guide+a).
        foreach (var kv in ini.Section("gamepad.map"))
        {
            if (c.Map.ContainsKey(kv.Key)) continue;
            string k = kv.Key.ToLowerInvariant();
            string ctl = k.StartsWith("guide+") ? k.Substring(6) : k;
            bool ok = ctl != "guide" && BitOf(ctl) != 0;
            if (!ok) { c.Errors.Add("[gamepad.map] unknown control \"" + kv.Key + "\""); continue; }
            string err;
            var a = PadAction.Parse(kv.Value, out err);
            if (a == null) c.Errors.Add("[gamepad.map] " + kv.Key + ": " + err); else c.Map[k] = a;
        }
        return c;
    }

    /// "Label | action" (label optional: then the action text is the label). null + error if the action is bad.
    public static PadAction ParseQuick(string spec, out string label, out string error)
    {
        spec = (spec ?? "").Trim();
        int bar = spec.IndexOf('|');
        string act = bar >= 0 ? spec.Substring(bar + 1).Trim() : spec;
        label = bar >= 0 ? spec.Substring(0, bar).Trim() : spec;
        if (label.Length == 0) label = act;
        return PadAction.Parse(act, out error);
    }

    public PadAction For(string key)
    {
        PadAction a;
        return Map.TryGetValue(key, out a) ? a : null;
    }

    /// "0.500,0.780" -> centre as a fraction of the screen; anything else -> -1 (bottom-centre).
    public static void ParseSpot(string s, out float x, out float y)
    {
        x = y = -1;
        var parts = (s ?? "").Split(',');
        double a, b;
        if (parts.Length == 2 && double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out a) &&
            double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out b) && a >= 0 && a <= 1 && b >= 0 && b <= 1)
        { x = (float)a; y = (float)b; }
    }

    static void Split(string list, HashSet<string> into)
    {
        foreach (string p in (list ?? "").Split('|'))
        {
            string t = p.Trim();
            if (t.Length > 0) into.Add(t);
        }
    }

    static double GetDouble(Ini ini, string sec, string key, double dflt, double min, double max)
    {
        double d;
        if (!double.TryParse(ini.Get(sec, key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return dflt;
        return Math.Max(min, Math.Min(max, d));
    }

    /// Appended to an ini that predates the Gamepad module, and part of the default ini.
    public const string DefaultIniText = DefaultGamepadText + DefaultMapText + DefaultQuickText;

    public const string DefaultQuickText =
@"
; Quick menu: HOLD View, point the RIGHT stick at a slot, let go of View to run it.
; Each slot = label | action (same actions as [gamepad.map], plus couch, keep-awake, mute-mics, find-pointer).
[quickmenu]
enabled = on
hold_ms = 350                     ; hold View this long to open it (a shorter press = Task View)
up = Screenshot | tap Win+Shift+S
up-right = Record clip | tap Win+Alt+R
right = Lossless Scaling | tap Ctrl+Alt+S
down-right = Mute mics | mute-mics
down = Close window | tap Alt+F4
down-left = Show desktop | show-desktop
left = Switch window | tap Alt+Tab
up-left = Couch mode | couch
";

    public const string DefaultGamepadText =
@"; Gamepad (Xbox-style pads through XInput). View + Start together turns the pad mouse on/off.
[gamepad]
enabled = on                      ; pad mouse on when the app starts
speed = 1600                      ; pointer speed at full tilt, pixels per second
accel = 2.2                       ; 1 = linear; higher = finer control near the centre
precision = 30                    ; R3 precision pointer, % of normal speed
deadzone = 22                     ; % of stick travel ignored around the centre
scroll_speed = 14                 ; right stick, wheel notches per second at full tilt
smooth_scroll = on                ; off = whole notches only (for old apps)
edge_boost = on                   ; holding the stick at the edge speeds the pointer up
auto_off_fullscreen = on          ; pad mouse pauses in fullscreen apps (games, video)
auto_off_apps = Playnite.FullscreenApp.exe   ; also pauses in these (exe names, separate with |)
never =                           ; never use the pad mouse in these (anti-cheat games)
ignore_pads = 045E:028E           ; pads to ignore (VID:PID, |): 045E:028E = streamed / virtual pads. Empty = use them
keyboard = petals                 ; on-screen keyboard: petals (spiral and qwerty were retired; they open petals)
rumble = on                       ; short buzz when the pad mouse turns on/off
off_at_shutdown = on              ; switch the pad off when the PC shuts down or sleeps
pause_key = Ctrl+Alt+G            ; keyboard hotkey: pad mouse on/off
find_pointer = on                 ; flash a ring round the pointer when the pad mouse wakes after 10 s idle
repeat_delay_ms = 350             ; repeat actions: first repeat after this long
repeat_ms = 70                    ; ... then every this many ms

";

    public const string DefaultMapText =
@"; What each pad control does while the pad mouse is on.
; Actions: left-click | right-click | middle-click | tap <keys> | hold <keys> | repeat <keys>
;          keyboard | precision | hex-hold | settings | maximize | display-cycle | pad-off | toggle
;          couch | keep-awake | mute-mics | find-pointer | show-desktop | none
; guide+<control> = hold the Guide (Xbox/home) button, then press the control.
[gamepad.map]
a = left-click
b = tap Escape
x = right-click
y = tap MediaPlayPause
lb = tap BrowserBack
rb = tap BrowserForward
lt = keyboard                     ; on-screen keyboard (LT again closes it)
rt = hex-hold                     ; hold to talk to Hex (also while the keyboard is open)
up = repeat Up
down = repeat Down
left = repeat Left
right = repeat Right
l3 = none                         ; stick clicks left free (they wear out)
r3 = none
view = tap Win+Tab                ; Task View (fires on release, so View + Start stays free)
start = tap Ctrl+Escape           ; Start menu (fires on release)
guide+up = repeat VolumeUp         ; media lives on the Guide layer
guide+down = repeat VolumeDown
guide+left = tap MediaPreviousTrack
guide+right = tap MediaNextTrack
; Guide + a face button needs both hands on one side, so those are free by default.
; Pick from: precision, maximize, display-cycle, pad-off, ... (Settings > Gamepad buttons)
guide+x = none
guide+y = none
guide+a = none
guide+lb = tap Win+Shift+Left     ; move window to the other screen
guide+rb = tap Win+Shift+Right
guide+start = settings
guide+b = none                    ; pad-off: the GameSir X5s ignores it
guide+double = couch              ; double-tap Guide: couch mode (Playnite Fullscreen + keep awake)
";
}
