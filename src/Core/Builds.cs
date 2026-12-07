// Grip - the last few swapped-in builds, and going back to one.
// builds\ beside Grip.exe (not in git) keeps the exe + .config pairs that were live before each swap:
//   builds\20261208-122217-BFF97BA7\Grip.exe + Grip.exe.config
// "Grip.new.exe --swap-in <live folder>" files the live pair there, quits the running copy, copies
// itself in and starts the Grip task. "Grip.exe --rollback" quits the running copy, puts the newest
// filed pair back (the current one is filed as ...-rolledback, so a bad build is kept to look at) and
// starts its task. Only the newest Keep pairs and the newest rolled-back pair are kept.
// Builds from before 12-08 are Octo.exe pairs: they are filed and restored under that name.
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
    public const string Folder = "builds", Exe = GripName.Exe, Config = GripName.Exe + ".config", RolledBack = "-rolledback";
    public const string OldExe = GripName.OldExe;

    /// The exe a pair in `dir` uses: Grip.exe, or Octo.exe for a build from before the rename; null if neither.
    internal static string ExeIn(string dir)
    {
        if (File.Exists(Path.Combine(dir, Exe))) return Exe;
        if (File.Exists(Path.Combine(dir, OldExe))) return OldExe;
        return null;
    }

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
            if (!EntryRx.IsMatch(Path.GetFileName(d))) continue;          // only folders Grip named (time-hash), never one made by hand
            bool rb = d.EndsWith(RolledBack, StringComparison.OrdinalIgnoreCase);
            if (rb != rolledBack) continue;
            string x = ExeIn(d);
            if (x == null || !File.Exists(Path.Combine(d, x + ".config"))) continue;   // half a pair is never used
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
        string name = ExeIn(live) ?? Exe;
        string exe = Path.Combine(live, name), cfg = exe + ".config";
        if (!File.Exists(exe) || !move && !File.Exists(cfg)) return null;
        string stem = Path.Combine(live, Folder, EntryName(exe, null));
        string dest = stem + suffix;
        for (int n = 2; Directory.Exists(dest); n++) dest = stem + "-" + n + suffix;   // the -rolledback mark stays last
        Directory.CreateDirectory(dest);
        if (move)
        {
            // the running image can be renamed (not overwritten): that is how --rollback replaces itself
            File.Move(exe, Path.Combine(dest, name));
            try { if (File.Exists(cfg)) File.Move(cfg, Path.Combine(dest, name + ".config")); }
            catch (Exception)
            {
                File.Move(Path.Combine(dest, name), exe);                 // the exe goes back: live stays a pair
                Remove(dest);
                throw;
            }
        }
        else
        {
            File.Copy(exe, Path.Combine(dest, name));
            File.Copy(cfg, Path.Combine(dest, name + ".config"));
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

    /// The file half of --rollback (the app already quit): newest filed pair back into live, the current
    /// pair filed as rolled back. Returns the restored entry's name, or null with why set. A pair from
    /// before the rename comes back as Octo.exe (the caller then gives it its old names back).
    public static string Restore(string live, out string why)
    {
        why = null;
        var list = Entries(live, false);
        if (list.Count == 0) { why = "no earlier build in " + Path.Combine(live, Folder); return null; }
        string from = list[0];
        string name = Path.GetFileName(from);
        string x = ExeIn(from);
        // copy the old pair in beside the live one first; if anything fails after that, a working
        // exe is put back before the error goes up (never a folder without an exe)
        string liveExe = Path.Combine(live, x), liveCfg = liveExe + ".config";
        string exeIn = liveExe + ".rollback.tmp", cfgIn = liveCfg + ".rollback.tmp";
        File.Copy(Path.Combine(from, x), exeIn, true);
        File.Copy(Path.Combine(from, x + ".config"), cfgIn, true);
        string filed = null;
        try
        {
            filed = Archive(live, RolledBack, true);              // the current pair (may be this very process: renamed)
            // a leftover of the other name (a swap that could not delete Octo.exe) is a stale copy: the
            // filed pair is what comes back
            if (File.Exists(liveExe)) File.Delete(liveExe);
            File.Move(exeIn, liveExe);
            File.Copy(cfgIn, liveCfg, true);
            File.Delete(cfgIn);
        }
        catch (Exception)
        {
            Recover(live, x, filed, exeIn, cfgIn);
            throw;
        }
        Remove(from);                                              // it is live again; the next rollback goes further back
        return name;
    }

    /// A rollback failed part way: make sure live has an exe (and its .config) again. x = the restored
    /// pair's exe name; the filed (previously live) pair may use the other name.
    static void Recover(string live, string x, string filed, string exeIn, string cfgIn)
    {
        string liveExe = Path.Combine(live, x), liveCfg = liveExe + ".config";
        try
        {
            bool restored = File.Exists(liveExe) && !File.Exists(exeIn);      // the old build already moved in
            string was = filed != null ? ExeIn(filed) : null;                  // the one that was live, as it was named
            if (!restored && ExeIn(live) == null)
            {
                if (was != null) File.Move(Path.Combine(filed, was), Path.Combine(live, was));
                else if (File.Exists(exeIn)) { File.Move(exeIn, liveExe); restored = true; }
            }
            if (restored && !File.Exists(liveCfg) && File.Exists(cfgIn)) File.Copy(cfgIn, liveCfg);
            else if (!restored && was != null && !File.Exists(Path.Combine(live, was + ".config")) && File.Exists(Path.Combine(filed, was + ".config")))
                File.Move(Path.Combine(filed, was + ".config"), Path.Combine(live, was + ".config"));
        }
        catch (Exception ex) { Fault.Note("builds rollback recover", ex); }
        foreach (string t in new[] { exeIn, cfgIn })
            try { if (File.Exists(t)) File.Delete(t); }
            catch (Exception ex) { Fault.Note("builds rollback temp", ex); }
    }

    /// The new build and its .config are both there (checked before the app is quit).
    public static bool HasPair(string exe) { return File.Exists(exe) && File.Exists(exe + ".config"); }

    /// The file half of --swap-in (the app already quit): file the live pair, then copy newExe (+ its
    /// .config) in as Grip.exe. Returns the filed entry (null when there was no live pair yet). The live
    /// build is filed once: a retry, or swapping in the same build, does not fill builds\ with copies of
    /// it. A live Octo.exe (before the rename) is filed and then removed, so only Grip.exe is left.
    public static string SwapIn(string live, string newExe)
    {
        string newCfg = newExe + ".config";
        if (!HasPair(newExe)) throw new FileNotFoundException("the new build needs its .config beside it", newCfg);
        string liveExe = Path.Combine(live, ExeIn(live) ?? Exe);
        string filed = null;
        var had = Entries(live, false);
        string liveHash = File.Exists(liveExe) ? Hash8(liveExe) : null;
        if (liveHash != null && had.Count > 0 && Path.GetFileName(had[0]).Substring(16, 8).Equals(liveHash, StringComparison.OrdinalIgnoreCase)) filed = had[0];
        else if (liveHash != null && liveHash == Hash8(newExe)) filed = null;
        else filed = Archive(live, null, false);
        File.Copy(newExe, Path.Combine(live, Exe), true);
        File.Copy(newCfg, Path.Combine(live, Config), true);
        string old = Path.Combine(live, OldExe);
        if (File.Exists(old) && filed != null && File.Exists(Path.Combine(filed, OldExe)))
        {
            // filed: the old task can't start it any more. Grip.exe is already in, so a failure here (the
            // old task started it this very moment) is noted, not thrown: Grip retires it on its start
            try
            {
                File.Delete(old);
                if (File.Exists(old + ".config")) File.Delete(old + ".config");
            }
            catch (Exception ex) { Fault.Note("builds swap remove Octo.exe", ex); }
        }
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

    /// Ask the running copy to quit and wait until it let go of its single-instance mutex.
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

    /// Start the live build the way logon does: its scheduled task (Grip, or Octo for a build from before
    /// the rename); if that fails (the Grip task is made on Grip's first start), the exe itself.
    public static void StartLive(string live)
    {
        string exe = ExeIn(live) ?? Exe;
        string task = exe == OldExe ? GripName.OldTask : GripName.Task;
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", "/Run /TN " + task);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            using (var p = Process.Start(psi))
                if (p.WaitForExit(10000) && p.ExitCode == 0) { Log.Write("builds", "started the " + task + " task"); return; }
            Log.Write("builds", "the " + task + " task did not start; starting " + exe);
        }
        catch (Exception ex) { Fault.Note("builds start task", ex); }
        try { Process.Start(new ProcessStartInfo(Path.Combine(live, exe), "--quiet") { WorkingDirectory = live }); }
        catch (Exception ex) { Log.Write("builds", "could not start " + exe + ": " + ex.Message); }
    }
}
