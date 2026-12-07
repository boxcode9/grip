// Octo - Buttons module: parsing [modes] / [apps] / [games] into rules.
using System;
using System.Collections.Generic;
using System.IO;

sealed class ButtonAction
{
    public enum Kind { Native, None, Tap, Hold, HexHold }
    public Kind What;
    public ushort[] Vks;
    public string Text;

    public static ButtonAction Parse(string spec, out string error)
    {
        error = null;
        var a = new ButtonAction();
        a.Text = (spec ?? "").Trim();
        string s = a.Text.ToLowerInvariant();
        if (s.Length == 0 || s == "native") { a.What = Kind.Native; return a; }
        if (s == "none") { a.What = Kind.None; return a; }
        if (s == "hex-hold" || s == "hex") { a.What = Kind.HexHold; return a; }
        int sp = a.Text.IndexOf(' ');
        string verb = sp > 0 ? s.Substring(0, sp) : s;
        string combo = sp > 0 ? a.Text.Substring(sp + 1).Trim() : "";
        if (verb == "tap" || verb == "hold")
        {
            if (!KeyCombo.TryParse(combo, out a.Vks)) { error = "unknown keys \"" + combo + "\""; return null; }
            a.What = verb == "tap" ? Kind.Tap : Kind.Hold;
            return a;
        }
        error = "unknown action \"" + a.Text + "\" (use native, none, hex-hold, tap <keys>, hold <keys>)";
        return null;
    }
}

sealed class ModeDef
{
    public string Name;
    public ButtonAction Forward, Back;
}

sealed class ButtonRules
{
    public readonly List<string> Order = new List<string>();
    public readonly Dictionary<string, ModeDef> Modes = new Dictionary<string, ModeDef>(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, string> Apps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public readonly List<string> GameFolders = new List<string>();
    public readonly List<string> GameExclude = new List<string>();
    public readonly List<string> Errors = new List<string>();
    public string GamesMode;
    public string DefaultMode;
    /// Round 8 (H9 12-07: "it should be always Enter"): [buttons] back - what Back does in every mode but
    /// pass-through ("off"), whatever the mode's own .back says. "per-mode" = each mode's own .back.
    public const string BackSection = "buttons", BackKey = "back", BackDefault = "tap Enter", PerMode = "per-mode";
    /// The action Back has in every mode (its ini text), or null when each mode has its own.
    public string BackAll;

    /// The pass-through mode keeps the mouse's own buttons (games, apps that use Back themselves).
    public static bool IsPassThrough(string mode) { return string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase); }

    public static ButtonRules From(Ini ini)
    {
        var r = new ButtonRules();
        foreach (var kv in ini.Section("modes"))
        {
            int dot = kv.Key.LastIndexOf('.');
            if (dot <= 0) { r.Errors.Add("[modes] " + kv.Key + ": expected <mode>.forward or <mode>.back"); continue; }
            string mode = kv.Key.Substring(0, dot).Trim();
            string btn = kv.Key.Substring(dot + 1).Trim().ToLowerInvariant();
            if (btn != "forward" && btn != "back") { r.Errors.Add("[modes] " + kv.Key + ": button must be forward or back"); continue; }
            string err;
            var act = ButtonAction.Parse(kv.Value, out err);
            if (act == null) { r.Errors.Add("[modes] " + kv.Key + ": " + err); continue; }
            ModeDef def;
            if (!r.Modes.TryGetValue(mode, out def))
            {
                def = new ModeDef();
                def.Name = mode;
                r.Modes[mode] = def;
                r.Order.Add(mode);
            }
            if (btn == "forward") def.Forward = act; else def.Back = act;
        }
        if (r.Order.Count == 0)
        {
            r.Errors.Add("[modes] is empty; side buttons pass through");
            var d = new ModeDef();
            d.Name = "off";
            r.Modes[d.Name] = d;
            r.Order.Add(d.Name);
        }
        foreach (var def in r.Modes.Values)
        {
            if (def.Forward == null) { string e; def.Forward = ButtonAction.Parse("native", out e); }
            if (def.Back == null) { string e; def.Back = ButtonAction.Parse("native", out e); }
        }
        string all = (ini.Get(BackSection, BackKey, BackDefault) ?? "").Trim();
        if (all.Length > 0 && !string.Equals(all, PerMode, StringComparison.OrdinalIgnoreCase))
        {
            string err;
            var act = ButtonAction.Parse(all, out err);
            if (act == null) r.Errors.Add("[" + BackSection + "] " + BackKey + ": " + err);
            else
            {
                r.BackAll = act.Text;
                foreach (var def in r.Modes.Values) if (!IsPassThrough(def.Name)) def.Back = act;
            }
        }

        foreach (var kv in ini.Section("apps"))
        {
            string mode = kv.Value.Trim();
            if (!r.Modes.ContainsKey(mode)) { r.Errors.Add("[apps] " + kv.Key + ": no mode named \"" + mode + "\""); continue; }
            mode = r.Modes[mode].Name;
            if (kv.Key == "*") r.DefaultMode = mode;
            else if (kv.Key.Equals("@games", StringComparison.OrdinalIgnoreCase)) r.GamesMode = mode;
            else r.Apps[kv.Key.Trim()] = mode;
        }
        if (r.DefaultMode == null) r.DefaultMode = r.Order[0];

        foreach (string f in Split(ini.Get("games", "folders", ""))) r.GameFolders.Add(f);
        foreach (string f in Split(ini.Get("games", "exclude", ""))) r.GameExclude.Add(f);
        return r;
    }

    /// "a | b |c" -> normalised "\a\" tokens for substring matching on lower-cased paths.
    /// ('|' not ';' because ';' after a space starts an ini comment.)
    static IEnumerable<string> Split(string list)
    {
        foreach (string raw in (list ?? "").Split('|'))
        {
            string t = raw.Trim().Replace('/', '\\').Trim('\\').ToLowerInvariant();
            if (t.Length > 0) yield return "\\" + t + "\\";
        }
    }

    public bool IsGame(string exePath)
    {
        if (string.IsNullOrEmpty(exePath)) return false;
        string p = exePath.ToLowerInvariant();
        foreach (string x in GameExclude) if (p.Contains(x)) return false;
        foreach (string f in GameFolders) if (p.Contains(f)) return true;
        return false;
    }

    public string Resolve(string exePath, out string why)
    {
        string name = Path.GetFileName(exePath ?? "");
        string mode;
        if (name.Length > 0 && Apps.TryGetValue(name, out mode)) { why = "rule for " + name; return mode; }
        if (GamesMode != null && IsGame(exePath)) { why = "game folder"; return GamesMode; }
        why = "default";
        return DefaultMode;
    }

    public string Next(string mode)
    {
        int i = Order.FindIndex(delegate(string m) { return string.Equals(m, mode, StringComparison.OrdinalIgnoreCase); });
        return Order[(i + 1) % Order.Count];
    }
}
