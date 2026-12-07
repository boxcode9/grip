// Grip - Buttons module: what the Keychron M6 side buttons do, per app in front.
// The mouse sends plain Back/Forward; this module swallows them and runs the mode's action.
//   UI thread      : rules, app changes, Insert flip, pin, tray state
//   hook thread    : OnSide() - O(1), reads the volatile current mode, queues work
//   injector thread: Press()/Release() - SendInput and Hex CLI calls, strictly in order
using System;
using System.Drawing;

sealed class Buttons
{
    readonly Osd osd;
    readonly string iniPath;
    ButtonRules rules;
    volatile ModeDef current;
    volatile bool paused, debug;
    string appPath = "", appName = "", why = "";
    string overrideApp, overrideMode;

    // Pin undo. Ctrl+Shift+Insert saves the mode that is showing: right after a flip that is the point
    // ("keep it"), but pressed while flipped by accident it used to save the wrong mode for good (the
    // README had a WARNING for it). Now the toast says what was there before, and for UndoMs the same
    // hotkey again (or the tray's Undo line) puts the rule and the mode back exactly as they were.
    public const int UndoMs = 5000;
    internal static Func<int> Clock = delegate { return Environment.TickCount; };
    string undoApp, undoMode, undoPrev, undoOverride, undoKept;
    int undoUntil;
    bool undoArmed;
    /// The pin hotkey's name for the toasts ("Ctrl+Shift+Insert"); set from [general] pin_key.
    public string PinKey = "Ctrl+Shift+Insert";
    /// The last mode of each app without a preset (#8); null = flips last until you switch apps (old way).
    public KeptModes Kept;

    // hook-thread state
    readonly ButtonAction[] active = new ButtonAction[3];
    readonly uint[] downAt = new uint[3];

    /// UI thread: something the tray should show changed.
    public event Action Changed;

    public Buttons(Osd osd, string iniPath)
    {
        this.osd = osd;
        this.iniPath = iniPath;
    }

    public ButtonRules Rules { get { return rules; } }
    public string Mode { get { var c = current; return c == null ? null : c.Name; } }
    public string AppName { get { return appName; } }
    public string Why { get { return why; } }
    public bool IsOverride { get { return overrideMode != null; } }
    /// The app in front as H9 reads it ("Claude", "Notepad"), #6.
    public string ShownName { get { return AppNames.For(appPath.Length > 0 ? appPath : appName); } }
    /// The app in front has a preset ([apps] in grip.ini).
    public bool HasPreset { get { return rules != null && appName.Length > 0 && rules.Apps.ContainsKey(appName); } }
    /// Why this mode, in one word for the cards: "Preset", "For Now" (a flip in an app with a preset),
    /// "Auto" (an app without one, #8) or "Default".
    public string Source
    {
        get
        {
            if (overrideMode != null) return "For Now";
            if (HasPreset) return "Preset";
            if (why == KeptWhy) return "Auto";
            return "Default";
        }
    }
    /// Save would change something: no preset yet, or the preset says another mode (#9).
    public bool CanSave
    {
        get
        {
            if (rules == null || appName.Length == 0 || Mode == null) return false;
            string p;
            return !rules.Apps.TryGetValue(appName, out p) || !string.Equals(p, Mode, StringComparison.OrdinalIgnoreCase);
        }
    }
    const string KeptWhy = "kept";

    public bool Paused
    {
        get { return paused; }
        set
        {
            paused = value;
            Log.Write("buttons", value ? "paused (side buttons pass through)" : "resumed");
            if (value) Injector.Enqueue(HexPtt.EndHandsFree);     // a paused button can no longer end it
            Fire();
        }
    }

    // ------------------------------------------------------------------ UI thread
    public void Load(Ini ini)
    {
        rules = ButtonRules.From(ini);
        int cancelMs = ini.GetInt("general", "hex_cancel_ms", 250, 0, 3000);
        Injector.Enqueue(delegate { HexPtt.CancelMs = cancelMs; });
        debug = ini.GetBool("general", "debug", false);
        foreach (string e in rules.Errors) Log.Write("buttons", "config: " + e);
        if (rules.Errors.Count > 0)
            osd.Say("Settings Problem", rules.Errors[0] + (rules.Errors.Count > 1 ? "  (+" + (rules.Errors.Count - 1) + " More in the Log)" : ""), TrayArt.Paused, 6000);
        if (overrideMode != null && !rules.Modes.ContainsKey(overrideMode)) { overrideMode = null; overrideApp = null; }
        if (Kept != null)
            foreach (string app in Kept.Apps)
                if (rules.Apps.ContainsKey(app)) Kept.Set(app, null, null);   // saved as a preset meanwhile (Settings): the preset rules
        Log.Write("buttons", "rules loaded: modes " + string.Join("/", rules.Order.ToArray()) + ", " + rules.Apps.Count +
                  " app rule(s), default " + rules.DefaultMode + (rules.GamesMode != null ? ", games " + rules.GamesMode : ""));
        Recompute();
    }

    public void OnApp(string path)
    {
        string name = System.IO.Path.GetFileName(path ?? "");
        if (overrideMode != null && !string.Equals(name, overrideApp, StringComparison.OrdinalIgnoreCase))
        {
            Log.Write("buttons", "manual " + overrideMode + " for " + overrideApp + " ended (switched to " + name + ")");
            overrideMode = null;
            overrideApp = null;
        }
        appPath = path ?? "";
        appName = name;
        if (debug) Log.Write("fg", "app " + Display(name));
        Recompute();
    }

    void Recompute()
    {
        if (rules == null) return;
        string w = "manual (Insert)";
        string m = overrideMode ?? rules.Resolve(appPath, out w);
        if (overrideMode == null && !HasPreset && Kept != null)
        {
            string k = Kept.Get(appName);
            if (k != null && rules.Modes.ContainsKey(k)) { m = k; w = KeptWhy; }
        }
        var def = rules.Modes[m];
        var prev = current;
        current = def;
        why = w;
        if (prev == null || prev.Name != def.Name) Log.Write("buttons", "mode " + def.Name + " for " + (appName.Length > 0 ? appName : "?") + " (" + w + ")");
        Fire();
    }

    void Fire()
    {
        var ev = Changed;
        if (ev != null) ev();
    }

    /// Insert / L+R chord / tray click: next mode for the app in front, until you switch apps.
    public void Flip()
    {
        if (rules == null) return;
        SetHere(rules.Next(Mode));
    }

    public void SetHere(string mode)
    {
        if (rules == null || mode == null || !rules.Modes.ContainsKey(mode)) return;
        string name = rules.Modes[mode].Name;
        if (Kept != null && appName.Length > 0 && !HasPreset)
        {
            // no preset: the app keeps this mode, also next time and after a restart (#8)
            overrideMode = null;
            overrideApp = null;
            Kept.Set(appName, name, ShownName);
            Recompute();
            osd.Say(Title(name), Shown() + "  \u00B7  Auto", TrayArt.For(name), 2200);
            return;
        }
        overrideMode = name;
        overrideApp = appName;
        Recompute();
        osd.Say(Title(overrideMode), Shown() + "  \u00B7  For Now", TrayArt.For(overrideMode), 2200);
    }

    string Shown() { string s = ShownName; return s.Length > 0 ? s : "This App"; }

    /// Settings' Kept list: forget an app's kept mode (it goes back to the default).
    public void Forget(string app)
    {
        if (Kept == null || string.IsNullOrEmpty(app)) return;
        Kept.Set(app, null, null);
        Log.Write("buttons", "kept mode forgotten for " + app);
        Recompute();
    }

    /// Ctrl+Shift+Insert (mode null) / tray (a mode): save that mode for this app in the ini.
    /// The hotkey again within UndoMs, for the same app, undoes it instead.
    public void Pin(string mode) { Pin(mode, false); }

    /// quiet: no popup (the left-click card shows "Saved" itself).
    public void Pin(string mode, bool quiet)
    {
        if (rules == null) return;
        if (mode == null && CanUndo && string.Equals(appName, undoApp, StringComparison.OrdinalIgnoreCase)) { UndoPin(); return; }
        if (mode == null) mode = Mode;
        if (appName.Length == 0) { osd.Say("No App in Front", "Click Into the App First", TrayArt.Paused, 2500); return; }
        try
        {
            string prev;
            if (!rules.Apps.TryGetValue(appName, out prev)) prev = null;
            string w;
            string natural = rules.Resolve(appPath, out w);         // what this app gets without the flip
            string before = overrideMode;
            Ini.SetInFile(iniPath, "apps", appName, mode);
            rules.Apps[appName] = mode;
            // a second pick for the same app inside the window keeps the first one's "before": undo goes all the way back
            bool chain = CanUndo && string.Equals(appName, undoApp, StringComparison.OrdinalIgnoreCase);
            string keptBefore = Kept != null ? Kept.Get(appName) : null;
            if (!chain) { undoPrev = prev; undoOverride = before; undoKept = keptBefore; }
            if (keptBefore != null) Kept.Set(appName, null, null);         // the preset rules now
            undoApp = appName; undoMode = mode;
            undoUntil = unchecked(Clock() + UndoMs); undoArmed = true;
            overrideMode = null;
            overrideApp = null;
            Log.Write("buttons", "pinned " + appName + " = " + mode + (prev != null ? " (was " + prev + ")" : ""));
            Recompute();
            if (!quiet) osd.Say("Saved", Shown() + "  \u00B7  Always " + Title(mode), TrayArt.For(mode), UndoMs);
        }
        catch (Exception ex)
        {
            Log.Write("buttons", "pin failed: " + ex.Message);
            osd.Say("Couldn't Save", ex.Message, TrayArt.Paused, 4000);
        }
    }

    /// The last pin can still be taken back (UndoMs after it).
    public bool CanUndo { get { return undoArmed && unchecked(Clock() - undoUntil) < 0; } }

    /// The tray's line while CanUndo ("Undo Save"); null otherwise.
    public string UndoText { get { return CanUndo ? "Undo Save" : null; } }
    /// The app the last save was for (exe name), while CanUndo.
    public string UndoApp { get { return CanUndo ? undoApp : null; } }

    /// Put the rule (and the mode showing) back as they were before the last pin.
    public void UndoPin() { UndoPin(false); }

    public void UndoPin(bool quiet)
    {
        if (!CanUndo || rules == null) return;      // a tray menu left open past the 5 s does nothing
        undoArmed = false;
        try
        {
            Ini.SetInFile(iniPath, "apps", undoApp, undoPrev);         // null removes the line again
            if (undoPrev == null) rules.Apps.Remove(undoApp); else rules.Apps[undoApp] = undoPrev;
            if (undoKept != null && Kept != null) Kept.Set(undoApp, undoKept, AppNames.FromExe(undoApp));
            if (undoOverride != null && string.Equals(appName, undoApp, StringComparison.OrdinalIgnoreCase))
            {
                overrideMode = undoOverride;
                overrideApp = appName;
            }
            Log.Write("buttons", "pin undone: " + undoApp + (undoPrev != null ? " = " + undoPrev + " again" : " has no rule again"));
            Recompute();
            if (!quiet) osd.Say("Undone", (string.Equals(appName, undoApp, StringComparison.OrdinalIgnoreCase) ? Shown() : AppNames.FromExe(undoApp)) + "  \u00B7  " + Title(Mode), TrayArt.For(Mode), 2200);
        }
        catch (Exception ex)
        {
            Log.Write("buttons", "undo pin failed: " + ex.Message);
            osd.Say("Couldn't Undo", ex.Message, TrayArt.Paused, 4000);
        }
    }

    public void ClearRule()
    {
        if (rules == null || appName.Length == 0 || !rules.Apps.ContainsKey(appName)) return;
        try
        {
            Ini.SetInFile(iniPath, "apps", appName, null);
            rules.Apps.Remove(appName);
            Log.Write("buttons", "rule removed for " + appName);
            Recompute();
            osd.Say("Preset Removed", Shown() + "  \u00B7  " + Title(Mode), TrayArt.For(Mode), 2200);
        }
        catch (Exception ex) { Log.Write("buttons", "clear rule failed: " + ex.Message); }
    }

    /// A mode's name in the UI, Title Case and without "mode" (12-06, #3): "Dictation", "Pass-Through".
    public static string Title(string mode)
    {
        if (string.IsNullOrEmpty(mode)) return "";
        return TitleCase(Label(mode));
    }

    /// "pass-through" -> "Pass-Through", "my mode" -> "My Mode".
    public static string TitleCase(string s)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        var c = s.ToCharArray();
        bool start = true;
        for (int i = 0; i < c.Length; i++)
        {
            if (start && char.IsLetter(c[i])) c[i] = char.ToUpperInvariant(c[i]);
            start = c[i] == ' ' || c[i] == '-' || c[i] == '_';
        }
        return new string(c);
    }

    /// A mode's name as the UI shows it. A mode named "off" is not off (Grip still runs it and it has
    /// its own two rows), it passes the buttons through: so it reads "pass-through". The ini key stays.
    public static string Label(string mode)
    {
        if (string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase)) return "pass-through";
        return mode ?? "";
    }

    static string Display(string app) { return app.Length > 0 ? app : "this app"; }

    // ------------------------------------------------------------------ hook thread
    /// btn 1 = back, 2 = forward. Returns true to swallow the event.
    public bool OnSide(int btn, bool down, uint time)
    {
        if (down)
        {
            // A press while the previous one is still "held" means its release was lost
            // (hook dropped, secure desktop, ...): release that first so nothing stays stuck.
            var stale = active[btn];
            if (stale != null)
            {
                active[btn] = null;
                Injector.Enqueue(delegate { Release(stale, 0); });
                Log.Write("buttons", "release of button " + btn + " was lost; released it now");
            }
            var m = current;
            ButtonAction act = (paused || m == null) ? null : (btn == 2 ? m.Forward : m.Back);
            if (debug)
                Log.Write("btn", (btn == 2 ? "forward" : "back") + " down in " + Display(appName) + " [" + (m == null ? "?" : m.Name) + "] -> " +
                          (paused ? "paused, pass through" : act == null ? "pass through" : act.What == ButtonAction.Kind.Native ? "native" : act.Text));
            if (act == null || act.What == ButtonAction.Kind.Native) return false;
            active[btn] = act;
            downAt[btn] = time;
            var a = act;
            Injector.Enqueue(delegate { Press(a); });
            return true;
        }
        else
        {
            var act = active[btn];
            if (act == null) return false;   // its press went through untouched, so does the release
            active[btn] = null;
            uint held = unchecked(time - downAt[btn]);
            if (debug) Log.Write("btn", (btn == 2 ? "forward" : "back") + " up after " + held + " ms");
            var a = act;
            Injector.Enqueue(delegate { Release(a, held); });
            return true;
        }
    }

    // ------------------------------------------------------------------ injector thread
    void Press(ButtonAction a)
    {
        switch (a.What)
        {
            case ButtonAction.Kind.Tap:
                HexPtt.BeforeTap();   // never let Enter (= send) land before Hex has pasted
                Injector.Tap(a.Vks);
                break;
            case ButtonAction.Kind.Hold:
                Injector.Down(a.Vks);
                break;
            case ButtonAction.Kind.HexHold:
                HexPtt.Start();
                break;
        }
    }

    void Release(ButtonAction a, uint heldMs)
    {
        switch (a.What)
        {
            case ButtonAction.Kind.Hold:
                Injector.Up(a.Vks);
                break;
            case ButtonAction.Kind.HexHold:
                HexPtt.Stop(heldMs);
                break;
        }
    }

    /// Exit path: release anything still held and make sure Hex isn't left recording.
    public void Shutdown()
    {
        for (int b = 1; b <= 2; b++)
        {
            var a = active[b];
            active[b] = null;
            if (a != null) Injector.Enqueue(delegate { Release(a, 0); });
        }
        Injector.Enqueue(HexPtt.EndHandsFree);
        Injector.Enqueue(Injector.ReleaseAll);
    }

}
