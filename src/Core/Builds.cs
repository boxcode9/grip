// Octo - the last few swapped-in builds, and going back to one.
// builds\ beside Octo.exe (not in git) keeps the exe + .config pairs that were live before each swap:
//   builds\20261205-122217-BFF97BA7\Octo.exe + Octo.exe.config
// "Octo.new.exe --swap-in <live folder>" files the live pair there, quits the running copy, copies
// itself in and starts the Octo task. "Octo.exe --rollback" quits the running copy, puts the newest
// filed pair back (the current one is filed as ...-rolledback, so a bad build is kept to look at) and
// starts the Octo task. Only the newest Keep pairs and the newest rolled-back pair are kept.
// The file moves are here and pure (folder in, folder out) so the self-test runs them on temp folders.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

static class Builds
{
    public const int Keep = 3;
    public const string Folder = "builds", Exe = "Octo.exe", Config = "Octo.exe.config", RolledBack = "-rolledback";

    /// Tests set a fixed clock; the app uses local time (the folder names are for people to read).
    internal static Func<DateTime> Now = delegate { return DateTime.Now; };

    /// "20261205-122217-BFF97BA7" for an exe; the hash says which build it is, the time when it left.
    internal static string EntryName(string exe, string suffix)
    {
        return Now().ToString("yyyyMMdd-HHmmss") + "-" + Hash8(exe) + (suffix ?? "");
    }

    static readonly System.Text.RegularExpressions.Regex EntryRx = new System.Text.RegularExpressions.Regex(
        @"^\d{8}-\d{6}-[0-9A-F]{8}(-\d+)?(-rolledback)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    internal static string Hash8(string file)
    {
        using (var sha = SHA256.Create())
        using (var s = File.OpenRead(file))
            return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").Substring(0, 8);
    }

    /// The filed pairs, newest first (names sort by time). rolledBack: only those, else only the others.
    public static List<string> Entries(string live, bool rolledBack)
    {
        var all = new List<string>();
        string root = Path.Combine(live, Folder);
        if (!Directory.Exists(root)) return all;
        foreach (string d in Directory.GetDirectories(root))
        {
            if (!EntryRx.IsMatch(Path.GetFileName(d))) continue;          // only folders Octo named (time-hash), never one made by hand
            bool rb = d.EndsWith(RolledBack, StringComparison.OrdinalIgnoreCase);
            if (rb != rolledBack) continue;
            if (!File.Exists(Path.Combine(d, Exe)) || !File.Exists(Path.Combine(d, Config))) continue;   // half a pair is never used
            all.Add(d);
        }
        all.Sort(delegate(string a, string b) { return string.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)); });
        return all;
    }

    /// File the live pair under builds\. Copies (the live files stay) or, with move, moves them out
    /// (a .config may be missing then; the exe is required). Returns the entry, null if there is
    /// nothing to file. A move that fails half way is put back before the error goes up.
    public static string Archive(string live, string suffix, bool move)
    {
        string exe = Path.Combine(live, Exe), cfg = Path.Combine(live, Config);
        if (!File.Exists(exe) || !move && !File.Exists(cfg)) return null;
        string stem = Path.Combine(live, Folder, EntryName(exe, null));
        string dest = stem + suffix;
        for (int n = 2; Directory.Exists(dest); n++) dest = stem + "-" + n + suffix;   // the -rolledback mark stays last
        Directory.CreateDirectory(dest);
        if (move)
        {
            // the running image can be renamed (not overwritten): that is how --rollback replaces itself
            File.Move(exe, Path.Combine(dest, Exe));
            try { if (File.Exists(cfg)) File.Move(cfg, Path.Combine(dest, Config)); }
            catch (Exception)
            {
                File.Move(Path.Combine(dest, Exe), exe);                  // the exe goes back: live stays a pair
                Remove(dest);
                throw;
            }
        }
        else
        {
            File.Copy(exe, Path.Combine(dest, Exe));
            File.Copy(cfg, Path.Combine(dest, Config));
        }
        Prune(live);
        return dest;
    }

    /// Keep the newest Keep pairs and the newest rolled-back pair; delete the rest (what fails is logged).
    public static int Prune(string live)
    {
        int gone = 0;
        var keep = Entries(live, false);
        var rb = Entries(live, true);
        for (int i = Keep; i < keep.Count; i++) if (Remove(keep[i])) gone++;
        for (int i = 1; i < rb.Count; i++) if (Remove(rb[i])) gone++;
        return gone;
    }

    static bool Remove(string dir)
    {
        try { Directory.Delete(dir, true); return true; }
        catch (IOException ex) { Fault.Note("builds prune", ex); }
        catch (UnauthorizedAccessException ex) { Fault.Note("builds prune", ex); }
        return false;
    }

    /// The file half of --rollback (Octo already quit): newest filed pair back into live, the current
    /// pair filed as rolled back. Returns the restored entry's name, or null with why set.
    public static string Restore(string live, out string why)
    {
        why = null;
        var list = Entries(live, false);
        if (list.Count == 0) { why = "no earlier build in " + Path.Combine(live, Folder); return null; }
        string from = list[0];
        string name = Path.GetFileName(from);
        // copy the old pair in beside the live one first; if anything fails after that, a working
        // exe is put back before the error goes up (never a folder without Octo.exe)
        string liveExe = Path.Combine(live, Exe), liveCfg = Path.Combine(live, Config);
        string exeIn = liveExe + ".rollback.tmp", cfgIn = liveCfg + ".rollback.tmp";
        File.Copy(Path.Combine(from, Exe), exeIn, true);
        File.Copy(Path.Combine(from, Config), cfgIn, true);
        string filed = null;
        try
        {
            filed = Archive(live, RolledBack, true);              // the current pair (may be this very process: renamed)
            File.Move(exeIn, liveExe);
            File.Copy(cfgIn, liveCfg, true);
            File.Delete(cfgIn);
        }
        catch (Exception)
        {
            Recover(live, filed, exeIn, cfgIn);
            throw;
        }
        Remove(from);                                              // it is live again; the next rollback goes further back
        return name;
    }

    /// A rollback failed part way: make sure live has an Octo.exe (and a .config) again.
    static void Recover(string live, string filed, string exeIn, string cfgIn)
    {
        string liveExe = Path.Combine(live, Exe), liveCfg = Path.Combine(live, Config);
        try
        {
            bool restored = File.Exists(liveExe) && !File.Exists(exeIn);      // the old build already moved in
            if (!File.Exists(liveExe))
            {
                if (filed != null && File.Exists(Path.Combine(filed, Exe))) File.Move(Path.Combine(filed, Exe), liveExe);   // the one that was live
                else if (File.Exists(exeIn)) { File.Move(exeIn, liveExe); restored = true; }                          // the one we were restoring
            }
            if (!File.Exists(liveCfg))
            {
                // the .config that belongs to the exe now live
                if (restored && File.Exists(cfgIn)) File.Copy(cfgIn, liveCfg);
                else if (filed != null && File.Exists(Path.Combine(filed, Config))) File.Move(Path.Combine(filed, Config), liveCfg);
                else if (File.Exists(cfgIn)) File.Copy(cfgIn, liveCfg);
            }
        }
        catch (Exception ex) { Fault.Note("builds rollback recover", ex); }
        foreach (string t in new[] { exeIn, cfgIn })
            try { if (File.Exists(t)) File.Delete(t); }
            catch (Exception ex) { Fault.Note("builds rollback temp", ex); }
    }

    /// The new build and its .config are both there (checked before Octo is quit).
    public static bool HasPair(string exe) { return File.Exists(exe) && File.Exists(exe + ".config"); }

    /// The file half of --swap-in (Octo already quit): file the live pair, then copy newExe (+ its
    /// .config) in. Returns the filed entry (null when there was no live pair yet). The live build is
    /// filed once: a retry, or swapping in the same build, does not fill builds\ with copies of it.
    public static string SwapIn(string live, string newExe)
    {
        string newCfg = newExe + ".config";
        if (!HasPair(newExe)) throw new FileNotFoundException("the new build needs its .config beside it", newCfg);
        string liveExe = Path.Combine(live, Exe);
        string filed = null;
        var had = Entries(live, false);
        string liveHash = File.Exists(liveExe) ? Hash8(liveExe) : null;
        if (liveHash != null && had.Count > 0 && Path.GetFileName(had[0]).Substring(16, 8).Equals(liveHash, StringComparison.OrdinalIgnoreCase)) filed = had[0];
        else if (liveHash != null && liveHash == Hash8(newExe)) filed = null;
        else filed = Archive(live, null, false);
        File.Copy(newExe, Path.Combine(live, Exe), true);
        File.Copy(newCfg, Path.Combine(live, Config), true);
        return filed;
    }

    // ------------------------------------------------------------------ the live half (not self-tested)
    /// Wait until no other process runs this exe (the image is unmapped, so it can be replaced).
    public static bool WaitExit(string exe, int ms)
    {
        string full = Path.GetFullPath(exe);
        int me = Process.GetCurrentProcess().Id;
        var sw = Stopwatch.StartNew();
        while (true)
        {
            bool busy = false;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(full)))
            {
                try { if (p.Id != me && string.Equals(p.MainModule.FileName, full, StringComparison.OrdinalIgnoreCase)) busy = true; }
                catch (Exception) { }   // exited meanwhile, or another user's: not ours to wait for
                finally { p.Dispose(); }
            }
            if (!busy) return true;
            if (sw.ElapsedMilliseconds > ms) return false;
            Thread.Sleep(100);
        }
    }

    /// Ask the running Octo to quit and wait until it let go of its single-instance mutex.
    public static bool QuitRunning(string quitEvent, string mutex, int ms)
    {
        EventWaitHandle ev;
        if (EventWaitHandle.TryOpenExisting(quitEvent, out ev)) { using (ev) ev.Set(); }
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            Mutex probe;
            if (!Mutex.TryOpenExisting(mutex, out probe)) { Thread.Sleep(300); return true; }   // + a moment for the image to unmap
            probe.Dispose();
            Thread.Sleep(100);
        }
        return false;
    }

    /// Start Octo the way logon does: the Octo scheduled task; if that fails, the exe itself.
    public static void StartLive(string live)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", "/Run /TN Octo");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            using (var p = Process.Start(psi))
                if (p.WaitForExit(10000) && p.ExitCode == 0) { Log.Write("builds", "started the Octo task"); return; }
            Log.Write("builds", "the Octo task did not start; starting the exe");
        }
        catch (Exception ex) { Fault.Note("builds start task", ex); }
        try { Process.Start(new ProcessStartInfo(Path.Combine(live, Exe), "--quiet") { WorkingDirectory = live }); }
        catch (Exception ex) { Log.Write("builds", "could not start Octo: " + ex.Message); }
    }
}
