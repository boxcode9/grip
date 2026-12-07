// Grip - every shortcut in one list, for Settings > General > Shortcuts (12-06, H9 #4: no hints in the
// tray menu; "if you need to list out all the shortcuts you can do them inside Settings"). Built from
// the live grip.ini, so it always says what the buttons really do. Pure: self-tested.
using System;
using System.Collections.Generic;
using System.Text;

static class Shortcuts
{
    public sealed class Item
    {
        public readonly string Name, Keys;
        public Item(string name, string keys) { Name = name; Keys = keys; }
    }

    public static List<Item> List(Ini ini)
    {
        var list = new List<Item>();
        var at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Action<string, string> add = delegate(string name, string keys)
        {
            if (string.IsNullOrEmpty(keys)) return;
            int i;
            if (at.TryGetValue(name, out i)) { list[i] = new Item(name, list[i].Keys + "  ·  " + keys); return; }
            at[name] = list.Count;
            list.Add(new Item(name, keys));
        };

        add("Flip Mode", Key(ini.Get("general", "flip_key", "Insert")));
        if (ini.GetBool("general", "chord", true)) add("Flip Mode", "Left+Right Click");
        add("Save Mode for App", Key(ini.Get("general", "pin_key", "Ctrl+Shift+Insert")));
        add("Mute Mics", Key(ini.Get("general", "mute_key", "none")));

        // the mouse side buttons that talk to Hex (hex-hold): hold, or double-tap for hands-free
        var rules = ButtonRules.From(ini);
        foreach (string m in rules.Order)
        {
            var def = rules.Modes[m];
            if (def.Forward.What == ButtonAction.Kind.HexHold) add("Talk to Hex", "Hold or Double-Tap Forward (" + Buttons.Title(m) + ")");
            if (def.Back.What == ButtonAction.Kind.HexHold) add("Talk to Hex", "Hold or Double-Tap Back (" + Buttons.Title(m) + ")");
        }

        // the pad: View + Start, the map (and its Guide layer), the quick menu
        add("Pad Mouse On/Off", Lg.PadCombo);
        add("Pad Mouse On/Off", Key(ini.Get("gamepad", "pause_key", "Ctrl+Alt+G")));
        // every default key with the file's value or the default (as PadConfig.From reads it), then the
        // extra combos the file adds
        var pairs = new List<KeyValuePair<string, string>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < PadConfig.DefaultMap.GetLength(0); i++)
        {
            string key = PadConfig.DefaultMap[i, 0];
            seen.Add(key);
            pairs.Add(new KeyValuePair<string, string>(key, ini.Get("gamepad.map", key, PadConfig.DefaultMap[i, 1])));
        }
        foreach (var kv in ini.Section("gamepad.map")) if (seen.Add(kv.Key)) pairs.Add(kv);
        bool doubleGuide = false;
        foreach (var kv in pairs)
        {
            string act = (kv.Value ?? "").Trim().ToLowerInvariant();
            string name = ActionName(act);
            if (name == null) continue;
            if (string.Equals(kv.Key, "guide+double", StringComparison.OrdinalIgnoreCase)) { doubleGuide = name == "Couch Mode"; add(name, "Double-Tap Guide"); continue; }
            add(name, PadKey(kv.Key));
        }
        if (ini.GetBool("quickmenu", "enabled", true)) add("Quick Menu", "Hold " + Lg.PadViewS);
        return list;
    }

    static int Count(IEnumerable<KeyValuePair<string, string>> e)
    {
        int n = 0;
        if (e != null) foreach (var kv in e) n++;
        return n;
    }

    /// What a pad action does, for the list; null for plain keys and clicks (not shortcuts to name).
    internal static string ActionName(string act)
    {
        switch (act)
        {
            case "keyboard": return "On-Screen Keyboard";
            case "hex-hold": case "hex": return "Talk to Hex";
            case "settings": return "Settings";
            case "couch": return "Couch Mode";
            case "keep-awake": return "Keep Awake";
            case "mute-mics": return "Mute Mics";
            case "pad-off": return "Pad Off";
            case "toggle": return "Pad Mouse On/Off";
            case "precision": return "Precision Pointer";
            case "find-pointer": return "Find Pointer";
            case "show-desktop": return "Show Desktop";
            case "maximize": return "Maximize Window";
            case "display-cycle": return "Next Display";
            case "flip-mode": return "Flip Mode";
            case "save-mode": return "Save Mode for App";
        }
        return null;
    }

    /// "lt" -> "LT", "guide+start" -> "Guide+Start", "up" -> "D-Pad Up".
    internal static string PadKey(string key)
    {
        var sb = new StringBuilder();
        foreach (string part in (key ?? "").Split('+'))
        {
            string p = part.Trim().ToLowerInvariant();
            string n;
            switch (p)
            {
                case "a": case "b": case "x": case "y": case "lt": case "rt": case "lb": case "rb": case "l3": case "r3": n = p.ToUpperInvariant(); break;
                case "up": case "down": case "left": case "right": n = "D-Pad " + char.ToUpperInvariant(p[0]) + p.Substring(1); break;
                case "view": n = Lg.PadViewS; break;             // drawn as the button (MacUi.TextRun)
                case "start": n = Lg.PadStartS; break;
                default: n = p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p.Substring(1); break;
            }
            if (sb.Length > 0) sb.Append('+');
            sb.Append(n);
        }
        return sb.ToString();
    }

    /// A hotkey as typed in grip.ini ("ctrl+alt+m") read back nicely; "" for none.
    internal static string Key(string v)
    {
        v = (v ?? "").Trim();
        if (v.Length == 0 || v.Equals("none", StringComparison.OrdinalIgnoreCase)) return "";
        var parts = v.Split('+');
        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i].Trim();
            if (p.Length > 0) parts[i] = p.Length <= 1 ? p.ToUpperInvariant() : char.ToUpperInvariant(p[0]) + p.Substring(1);
        }
        return string.Join("+", parts);
    }
}
