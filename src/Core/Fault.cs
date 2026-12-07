// Octo - swallowed errors, counted and logged without flooding log.txt.
// Every catch that keeps going after a failure reports it here: a short tag + the exception type.
// The same error (tag + type) is logged at most Burst times a minute; past that it is counted, and
// one line says how many were left out. One that comes RepeatAt times inside a minute is "repeating":
// Resting(tag) tells a loop to skip that step for the rest of the minute (back off), and the tray shows
// a red dot plus an "errors" line until it has been quiet for ShowMs.
// (12-04: a timer that threw every second wrote 34 full stack traces in a few seconds.)
// Thread-safe: callable from any thread, including the mouse-hook thread (Log.Write never touches disk).
using System;
using System.Collections.Generic;

static class Fault
{
    public const int Burst = 3;              // logged in full per error per window
    public const int WindowMs = 60000;       // the counting window
    public const int RepeatAt = 5;           // this many in one window = repeating: back off, tray dot
    public const int ShowMs = 10 * 60000;    // the tray keeps the dot this long after the last repeat

    sealed class Entry
    {
        public string Tag, Type;
        public int Start, Count, Quiet, Total, LastRepeat;
        public bool Repeated;                // reached RepeatAt at least once (LastRepeat is valid)
    }

    static readonly object gate = new object();
    static readonly Dictionary<string, Entry> map = new Dictionary<string, Entry>(StringComparer.Ordinal);
    static bool shown;                       // Repeating as last reported through Changed

    /// Tests swap these (a fake clock and a captured log); the app leaves them alone.
    internal static Func<int> Clock = delegate { return Environment.TickCount; };
    internal static Action<string, string> Sink = Log.Write;

    /// Raised (on the thread that noted the error) when Repeating turns on, or off after Clear/Sweep.
    public static event Action Changed;

    /// A swallowed error: logged (rate-limited) under tag, e.g. "hex", "tray", "gpu shader cache".
    public static void Note(string tag, Exception ex) { Note(tag, ex, false); }

    /// stack: the first one of a window is logged with its stack trace (the UI exception handler).
    public static void Note(string tag, Exception ex, bool stack)
    {
        string type = ex == null ? "?" : ex.GetType().Name;
        string msg = ex == null ? "" : OneLine(ex.Message);
        var lines = new List<string>(2);
        bool fire = false;
        lock (gate)
        {
            int now = Clock();
            string key = tag + "|" + type;
            Entry e;
            if (!map.TryGetValue(key, out e)) { e = new Entry { Tag = tag, Type = type, Start = now }; map[key] = e; }
            if (now - e.Start >= WindowMs)
            {
                if (e.Quiet > 0) lines.Add(tag + ": " + e.Quiet + " more " + type + " left out of the log (last minute)");
                e.Start = now; e.Count = 0; e.Quiet = 0;
            }
            e.Count++; e.Total++;
            if (e.Count <= Burst)
            {
                string line = tag + ": " + type + (msg.Length > 0 ? ": " + msg : "");
                if (e.Count == Burst) line += "  (again: further ones this minute are only counted)";
                if (stack && e.Count == 1 && ex != null) line += Environment.NewLine + ex;   // whole: inner exceptions + stack
                lines.Add(line);
            }
            else e.Quiet++;
            if (e.Count == RepeatAt)
                lines.Add(tag + ": " + type + " is repeating (" + RepeatAt + " within " + (WindowMs / 1000) + " s): backing off, tray shows errors");
            if (e.Count >= RepeatAt) { e.LastRepeat = now; e.Repeated = true; }
            bool rep = RepeatingLocked(now);
            if (rep != shown) { shown = rep; fire = true; }
        }
        foreach (string l in lines) Sink("fault", l);
        if (fire) Raise();
    }

    /// True while this tag's error is repeating in the current window: a loop skips its step (backs off).
    public static bool Resting(string tag)
    {
        lock (gate)
        {
            int now = Clock();
            foreach (var e in map.Values)
                if (e.Tag == tag && e.Count >= RepeatAt && now - e.Start < WindowMs) return true;
            return false;
        }
    }

    /// Any error repeated within the last ShowMs (the tray's red dot).
    public static bool Repeating { get { lock (gate) return RepeatingLocked(Clock()); } }

    static bool RepeatingLocked(int now)
    {
        foreach (var e in map.Values)
            if (e.Repeated && now - e.LastRepeat < ShowMs) return true;
        return false;
    }

    /// The tray menu line, e.g. "ui InvalidEnumArgumentException ×34"; "" when nothing repeats.
    public static string Summary
    {
        get
        {
            lock (gate)
            {
                int now = Clock();
                Entry worst = null;
                int n = 0;
                foreach (var e in map.Values)
                    if (e.Repeated && now - e.LastRepeat < ShowMs) { n++; if (worst == null || e.Total > worst.Total) worst = e; }
                if (worst == null) return "";
                return worst.Tag + " " + worst.Type + " ×" + worst.Total + (n > 1 ? "  (+" + (n - 1) + " more)" : "");
            }
        }
    }

    /// Re-checks the dot after time passed (a timer calls it); raises Changed when it went off.
    public static void Sweep()
    {
        bool fire = false;
        lock (gate)
        {
            bool rep = RepeatingLocked(Clock());
            if (rep != shown) { shown = rep; fire = true; }
        }
        if (fire) Raise();
    }

    /// The user looked (tray "errors" line clicked): forget everything, logging what was still pending.
    public static void Clear()
    {
        var lines = new List<string>();
        lock (gate)
        {
            foreach (var e in map.Values)
                if (e.Quiet > 0) lines.Add(e.Tag + ": " + e.Quiet + " more " + e.Type + " left out of the log");
            map.Clear();
            shown = false;
        }
        foreach (string l in lines) Sink("fault", l);
        Sink("fault", "errors cleared from the tray");
        Raise();
    }

    static void Raise()
    {
        var h = Changed;
        if (h == null) return;
        try { h(); }
        catch (Exception ex) { Sink("fault", "Changed handler threw " + ex.GetType().Name); }
    }

    /// Octo's own method nearest the throw ("Preview.Shoot"), so two different bugs of one exception
    /// type stay apart in the UI exception handler; "?" when none of the frames is ours.
    public static string Where(Exception ex)
    {
        try
        {
            var frames = new System.Diagnostics.StackTrace(ex, false).GetFrames();
            if (frames != null)
                foreach (var f in frames)
                {
                    var m = f.GetMethod();
                    if (m != null && m.DeclaringType != null && m.DeclaringType.Assembly == typeof(Fault).Assembly)
                        return m.DeclaringType.Name + "." + m.Name;
                }
        }
        catch (Exception) { }   // reflection on a broken trace: the tag just says "?"
        return "?";
    }

    static string OneLine(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
        return s.Length > 160 ? s.Substring(0, 160) + "…" : s;
    }
}
