// Octo - is every outside app Octo leans on still where Octo expects it?
// Octo hard-codes a few integrations: Hex (found through its Start-menu shortcut / install folder),
// Playnite Fullscreen (couch mode), Rubylight's config files (the stream mic), the after-stream mic
// by name, and Lossless Scaling (Ctrl+Alt+S + its overlay window). When one moves or is uninstalled the
// feature just stops; this says so in the tray's Status submenu (one green / red line each) and in the
// log, once per change. Checked at startup and when the tray menu opens (at most every 5 s): file
// lookups and one audio enumeration, on a background thread. No polling loop.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

sealed class Integrations
{
    public const int MinGapMs = 5000;

    /// One tray line (immutable snapshot).
    public sealed class Line
    {
        public readonly string Name, Detail;
        public readonly bool? Ok;            // null = not in use (shown grey), never a failure
        public Line(string name, bool? ok, string detail) { Name = name; Ok = ok; Detail = detail ?? ""; }
        /// The tray's status mark: \u2713 green, \u2717 red, \u2026 grey.
        public string Mark { get { return Ok == null ? "\u2026" : Ok.Value ? "\u2713" : "\u2717"; } }
    }

    /// What a check looks at; the app wires the real world, the self-test a fixture.
    public sealed class Io
    {
        public Func<string> HexExe;                  // the launcher Hex.cs would start, null = none found
        public Func<string> PlayniteExe;             // [couch] playnite, expanded
        public Func<string, bool> FileExists;
        public Func<string, bool> DirExists;
        public Func<string> AfterStreamMic;          // [general] after_stream_mic, "" = off
        public Func<string[]> Mics;                  // active capture endpoints (friendly names)
        public Func<string> LosslessExe;             // installed LosslessScaling.exe, null = none found
        public Func<bool> LosslessRunning;
    }

    /// The lines for this state of the world. Pure: everything comes through io.
    public static Line[] Probe(Io io)
    {
        var lines = new List<Line>();

        string hex = Safe(io.HexExe);
        lines.Add(hex != null ? new Line("Hex", true, Path.GetFileName(hex))
                              : new Line("Hex", false, "not found (Start menu Hex.lnk, %LOCALAPPDATA%\\hex)"));

        string pn = Safe(io.PlayniteExe) ?? "";
        lines.Add(pn.Length > 0 && io.FileExists(pn) ? new Line("Playnite Fullscreen", true, "couch mode")
                                                      : new Line("Playnite Fullscreen", false, "not found: " + (pn.Length > 0 ? pn : "[couch] playnite is empty")));

        if (!io.DirExists(StreamMic.ConfigDir))
            lines.Add(new Line("Rubylight", false, "no " + StreamMic.ConfigDir));
        else
        {
            var missing = new List<string>();
            foreach (string f in new[] { StreamMic.HistoryFile, StreamMic.StateFile })
                if (!io.FileExists(Path.Combine(StreamMic.ConfigDir, f))) missing.Add(f);
            lines.Add(missing.Count == 0 ? new Line("Rubylight", true, "stream files")
                                         : new Line("Rubylight", false, "missing " + string.Join(", ", missing.ToArray())));
        }

        string mic = (Safe(io.AfterStreamMic) ?? "").Trim();
        if (mic.Length == 0 || mic.Equals("none", StringComparison.OrdinalIgnoreCase))
            lines.Add(new Line("After-stream mic", null, "off"));
        else
        {
            string[] mics = Safe(io.Mics) ?? new string[0];
            string hit = MatchMic(mics, mic);
            lines.Add(hit != null ? new Line("After-stream mic", true, hit)
                                  : new Line("After-stream mic", false, "no connected mic matches \"" + mic + "\""));
        }

        string ls = Safe(io.LosslessExe);
        bool lsRun = io.LosslessRunning != null && SafeBool(io.LosslessRunning);
        lines.Add(ls != null || lsRun ? new Line("Lossless Scaling", true, lsRun ? "running" : "installed")
                                      : new Line("Lossless Scaling", false, "not found in the Steam libraries"));
        return lines.ToArray();
    }

    /// The same match the after-stream switch uses (AudioCtl.FindActive): name contains it, not the stream mic.
    internal static string MatchMic(string[] mics, string want)
    {
        foreach (string n in mics)
            if (n != null && n.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0 &&
                n.IndexOf(StreamMic.StreamTag, StringComparison.OrdinalIgnoreCase) < 0) return n;
        return null;
    }

    /// Steam library folders from libraryfolders.vdf ("path" "D:\\SteamLibrary"), the Steam folder itself first.
    internal static List<string> SteamLibraries(string steamDir, string vdf)
    {
        var all = new List<string>();
        if (!string.IsNullOrEmpty(steamDir)) all.Add(steamDir.Replace('/', '\\'));
        if (vdf != null)
            foreach (Match m in Regex.Matches(vdf, "\"path\"\\s*\"((?:[^\"\\\\]|\\\\.)*)\""))
            {
                string p = m.Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\');
                bool seen = false;
                foreach (string a in all) if (string.Equals(a.TrimEnd('\\'), p.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) seen = true;
                if (!seen) all.Add(p);
            }
        return all;
    }

    static T Safe<T>(Func<T> f) where T : class
    {
        if (f == null) return null;
        try { return f(); }
        catch (Exception ex) { Fault.Note("integration check", ex); return null; }
    }

    static bool SafeBool(Func<bool> f)
    {
        try { return f(); }
        catch (Exception ex) { Fault.Note("integration check", ex); return false; }
    }

    // ------------------------------------------------------------------ running it
    readonly Io io;
    readonly object gate = new object();
    Line[] lines = new Line[0];
    readonly Dictionary<string, bool?> logged = new Dictionary<string, bool?>();
    int lastStart = Environment.TickCount - MinGapMs;
    bool running, everRan;
    readonly ManualResetEvent idle = new ManualResetEvent(true);   // no check running

    /// Raised on the worker thread after a check changed a line. Marshal to the UI before touching it.
    public event Action Changed;

    public Integrations(Io io) { this.io = io; }

    /// The last results; empty before the first check finished.
    public Line[] Lines { get { lock (gate) return lines; } }

    /// Start a check in the background unless one is running or one started under MinGapMs ago.
    public void CheckSoon() { CheckSoon(0); }

    /// The same, then wait up to waitMs for it (or for one already running) to finish.
    public void CheckSoon(int waitMs)
    {
        bool start = false;
        lock (gate)
        {
            if (!running && !(everRan && unchecked(Environment.TickCount - lastStart) < MinGapMs))
            {
                running = true; everRan = true;
                lastStart = Environment.TickCount;
                idle.Reset();
                start = true;
            }
        }
        if (start)
        {
            var t = new Thread(Run);
            t.IsBackground = true;
            t.Name = "integrations";
            t.SetApartmentState(ApartmentState.MTA);   // AudioCtl's COM enumeration
            t.Start();
        }
        if (waitMs > 0) idle.WaitOne(waitMs);
    }

    void Run()
    {
        Line[] fresh = null;
        try { fresh = Probe(io); }
        catch (Exception ex) { Fault.Note("integration check", ex); }
        bool changed = false;
        if (fresh != null) Report(fresh);              // before running goes false: one worker at a time touches `logged`
        lock (gate)
        {
            running = false;
            if (fresh != null)
            {
                changed = !Same(lines, fresh);
                lines = fresh;
            }
        }
        idle.Set();
        if (fresh == null) return;
        if (changed)
        {
            var h = Changed;
            if (h != null)
                try { h(); }
                catch (Exception ex) { Fault.Note("integration changed handler", ex); }
        }
    }

    /// Where Report writes (tests capture it).
    internal Action<string> Say = delegate(string s) { Log.Write("integrations", s); };

    /// Log a line when it first goes red, and when a red one comes back (not every check).
    internal void Report(Line[] now)
    {
        foreach (var l in now)
        {
            bool? was;
            bool had = logged.TryGetValue(l.Name, out was);
            if (l.Ok == false && (!had || was != false)) Say(l.Name + " missing: " + l.Detail);
            else if (l.Ok == true && had && was == false) Say(l.Name + " found again: " + l.Detail);
            logged[l.Name] = l.Ok;
        }
    }

    internal static bool Same(Line[] a, Line[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i].Name != b[i].Name || a[i].Ok != b[i].Ok || a[i].Detail != b[i].Detail) return false;
        return true;
    }

    // ------------------------------------------------------------------ the real world
    /// LosslessScaling.exe in any Steam library, or null.
    public static string FindLossless()
    {
        string steam = null;
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
            if (k != null) steam = k.GetValue("SteamPath") as string;
        if (string.IsNullOrEmpty(steam))
            steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        string vdf = null;
        string vdfPath = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath)) vdf = File.ReadAllText(vdfPath);
        foreach (string lib in SteamLibraries(steam, vdf))
        {
            string exe = Path.Combine(lib, "steamapps", "common", "Lossless Scaling", "LosslessScaling.exe");
            if (File.Exists(exe)) return exe;
        }
        return null;
    }

    /// --integrations [file]: the tray's integration lines for this PC, written to a text file (no window,
    /// changes nothing). Reads octo.ini beside the exe for the Playnite path and the after-stream mic.
    public static int Report(string dir, string outFile)
    {
        Ini ini = null;
        try { string p = Path.Combine(dir, "octo.ini"); if (File.Exists(p)) ini = Ini.Parse(File.ReadAllText(p)); }
        catch (Exception ex) { Fault.Note("integrations octo.ini", ex); }
        string dflt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite", "Playnite.FullscreenApp.exe");
        string playnite = Environment.ExpandEnvironmentVariables(ini != null ? ini.Get("couch", "playnite", dflt) : dflt);
        string mic = ini != null ? ini.Get("general", "after_stream_mic", "none").Trim() : "none";
        var io = new Io();
        io.HexExe = Hex.LauncherForCheck;
        io.PlayniteExe = delegate { return playnite; };
        io.FileExists = File.Exists;
        io.DirExists = Directory.Exists;
        io.AfterStreamMic = delegate { return mic; };
        io.Mics = AudioCtl.MicNames;
        io.LosslessExe = FindLossless;
        io.LosslessRunning = LosslessRunning;
        Line[] got = null;
        var t = new Thread(delegate()
        {
            try { got = Probe(io); }
            catch (Exception ex) { got = new[] { new Line("Check", false, ex.GetType().Name + ": " + ex.Message) }; }
        });
        t.SetApartmentState(ApartmentState.MTA);       // AudioCtl's COM enumeration
        t.Start();
        t.Join();
        var sb = new System.Text.StringBuilder();
        int red = 0;
        foreach (var l in got) { sb.AppendLine((l.Ok == null ? "off " : l.Ok.Value ? "ok  " : "RED ") + l.Name + "  -  " + l.Detail); if (l.Ok == false) red++; }
        File.WriteAllText(outFile, sb.ToString());
        return red;
    }

    public static bool LosslessRunning()
    {
        var ps = System.Diagnostics.Process.GetProcessesByName("LosslessScaling");
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }
}
