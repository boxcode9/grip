// Grip - checks for the fixes from the 12-05 harsh review (errors, integrations, pin, rollback).
// Offline: fake clocks, captured log lines, temp folders. Never touches the live app or Hex.
using System;
using System.Collections.Generic;
using System.IO;

static partial class SelfTest
{
    static void ChecksReview()
    {
        ChecksFault();
        ChecksIntegrations();
        ChecksPinUndo();
        ChecksBuilds();
        ChecksRename();
        ChecksRound4();
        ChecksRound5();
        ChecksRound6();
        ChecksRound7();
        ChecksRound8();
        ChecksRound9();
    }

    // ---- #8 builds\ + --rollback: the file moves, on temp folders (never the live app)
    static string Pair(string dir, string content)
    {
        Directory.CreateDirectory(dir);
        return Pair(dir, content, Builds.Exe);
    }

    static string Pair(string dir, string content, string exe)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, exe), content);
        File.WriteAllText(Path.Combine(dir, exe + ".config"), "cfg-" + content);
        return dir;
    }

    static string Live(string live)
    {
        string exe = Path.Combine(live, Builds.Exe), cfg = Path.Combine(live, Builds.Config);
        return (File.Exists(exe) ? File.ReadAllText(exe) : "-") + "/" + (File.Exists(cfg) ? File.ReadAllText(cfg) : "-");
    }

    static string Filed(List<string> entries)
    {
        var parts = new List<string>();
        foreach (string e in entries) parts.Add(File.ReadAllText(Path.Combine(e, Builds.ExeIn(e))));
        return string.Join(",", parts.ToArray());
    }

    static void ChecksBuilds()
    {
        string root = Path.Combine(Path.GetTempPath(), "grip-builds-" + System.Diagnostics.Process.GetCurrentProcess().Id);
        string live = Path.Combine(root, "live"), stage = Path.Combine(root, "stage");
        var oldNow = Builds.Now;
        var t = new DateTime(2026, 12, 5, 12, 0, 0);
        Builds.Now = delegate { t = t.AddSeconds(1); return t; };
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(live);
            string why;
            Check("builds: nothing to roll back to = null + why, nothing touched", Builds.Restore(live, out why) == null && why.Contains("no earlier build") && Live(live) == "-/-", why);
            Check("builds: no live pair = nothing filed", Builds.Archive(live, null, false) == null, null);

            Check("builds: swap into an empty folder files nothing", Builds.SwapIn(live, Path.Combine(Pair(Path.Combine(stage, "A"), "A"), Builds.Exe)) == null && Live(live) == "A/cfg-A", Live(live));
            string filed = Builds.SwapIn(live, Path.Combine(Pair(Path.Combine(stage, "B"), "B"), Builds.Exe));
            Check("builds: a swap files the live exe + .config as a pair", filed != null && File.ReadAllText(Path.Combine(filed, Builds.Exe)) == "A" &&
                  File.ReadAllText(Path.Combine(filed, Builds.Config)) == "cfg-A" && Live(live) == "B/cfg-B", Live(live));
            Check("builds: the entry is named time + hash", System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(filed), @"^20261205-1200\d\d-[0-9A-F]{8}$"), Path.GetFileName(filed));
            foreach (string n in new[] { "C", "D", "E" }) Builds.SwapIn(live, Path.Combine(Pair(Path.Combine(stage, n), n), Builds.Exe));
            Check("builds: only the last 3 swapped-out builds are kept, newest first", Filed(Builds.Entries(live, false)) == "D,C,B" && Live(live) == "E/cfg-E", Filed(Builds.Entries(live, false)));

            string back = Builds.Restore(live, out why);
            Check("builds: rollback puts the previous pair back", back != null && Live(live) == "D/cfg-D", Live(live) + " " + why);
            Check("builds: ... files the bad one as rolled back", Filed(Builds.Entries(live, true)) == "E", Filed(Builds.Entries(live, true)));
            Check("builds: ... and the next rollback goes further back", Filed(Builds.Entries(live, false)) == "C,B", Filed(Builds.Entries(live, false)));
            Builds.Restore(live, out why);
            Check("builds: second rollback = C live, only the newest rolled-back pair kept", Live(live) == "C/cfg-C" && Filed(Builds.Entries(live, true)) == "D", Filed(Builds.Entries(live, true)));
            Check("builds: no temp files left beside the live pair", Directory.GetFiles(live, "*.tmp").Length == 0, null);

            Directory.CreateDirectory(Path.Combine(live, "builds", "29991231-235959-HALFPAIR"));
            File.WriteAllText(Path.Combine(live, "builds", "29991231-235959-HALFPAIR", Builds.Exe), "X");
            Check("builds: a half pair (exe without .config) is never restored", Filed(Builds.Entries(live, false)) == "B", Filed(Builds.Entries(live, false)));

            Directory.CreateDirectory(Path.Combine(stage, "F"));
            File.WriteAllText(Path.Combine(stage, "F", Builds.Exe), "F");
            bool threw = false;
            try { Builds.SwapIn(live, Path.Combine(stage, "F", Builds.Exe)); }
            catch (FileNotFoundException) { threw = true; }
            Check("builds: a new build without its .config is refused, live untouched", threw && Live(live) == "C/cfg-C", Live(live));

            // review fixes
            Directory.CreateDirectory(Path.Combine(live, "builds", "zz-my-copy"));
            Pair(Path.Combine(live, "builds", "zz-my-copy"), "HAND");
            Check("builds: a folder made by hand in builds\\ is never restored", Filed(Builds.Entries(live, false)) == "B", Filed(Builds.Entries(live, false)));
            Builds.SwapIn(live, Path.Combine(Pair(Path.Combine(stage, "G"), "G"), Builds.Exe));
            Builds.SwapIn(live, Path.Combine(stage, "G", Builds.Exe));              // a retry of the same swap
            Builds.SwapIn(live, Path.Combine(stage, "G", Builds.Exe));
            Check("builds: retried swaps file the old build once, not over and over", Filed(Builds.Entries(live, false)) == "C,B" && Live(live) == "G/cfg-G", Filed(Builds.Entries(live, false)));
            using (new FileStream(Path.Combine(live, Builds.Config), FileMode.Open, FileAccess.Read, FileShare.Read))   // held open: it cannot be moved
            {
                bool failed = false;
                try { Builds.Restore(live, out why); }
                catch (IOException) { failed = true; }
                Check("builds: a rollback that fails half way leaves the live pair in place", failed && Live(live) == "G/cfg-G" && Filed(Builds.Entries(live, false)) == "C,B", Live(live) + " " + Filed(Builds.Entries(live, false)));
            }
            Check("builds: ... and no temp files", Directory.GetFiles(live, "*.tmp").Length == 0, null);
            Check("builds: ... and the rollback works once the file is free", Builds.Restore(live, out why) != null && Live(live) == "C/cfg-C", Live(live));

            // 12-08 rename: a live Octo.exe (before the rename) is filed under its own name and leaves the folder;
            // rolling back puts it back as Grip.exe, and the next swap files that one again
            string old = Path.Combine(root, "old");
            Pair(old, "O", Builds.OldExe);
            string fo = Builds.SwapIn(old, Path.Combine(Pair(Path.Combine(stage, "N"), "N"), Builds.Exe));
            Check("rename: swapping Grip over a live Octo files Octo.exe as it was named",
                  fo != null && File.ReadAllText(Path.Combine(fo, Builds.OldExe)) == "O" && Builds.ExeIn(fo) == Builds.OldExe, fo);
            Check("rename: ... then only Grip.exe is live (the old exe and .config are gone)",
                  Live(old) == "N/cfg-N" && !File.Exists(Path.Combine(old, Builds.OldExe)) && !File.Exists(Path.Combine(old, Builds.OldExe + ".config")), Live(old));
            string rb = Builds.Restore(old, out why);
            Check("rename: rolling back to it puts Octo.exe + its .config back and files Grip.exe as rolled back",
                  rb != null && Builds.ExeIn(old) == Builds.OldExe && File.ReadAllText(Path.Combine(old, Builds.OldExe)) == "O" &&
                  File.ReadAllText(Path.Combine(old, Builds.OldExe + ".config")) == "cfg-O" && !File.Exists(Path.Combine(old, Builds.Exe)) &&
                  Filed(Builds.Entries(old, true)) == "N", Builds.ExeIn(old) + " " + Filed(Builds.Entries(old, true)));
            Builds.SwapIn(old, Path.Combine(stage, "N", Builds.Exe));
            Check("rename: ... and the next swap moves it over again", Live(old) == "N/cfg-N" && !File.Exists(Path.Combine(old, Builds.OldExe)) &&
                  Filed(Builds.Entries(old, false)) == "O", Filed(Builds.Entries(old, false)));
            Check("rename: no temp files", Directory.GetFiles(old, "*.tmp").Length == 0, null);
        }
        catch (Exception ex) { Check("builds: file logic ran", false, ex.GetType().Name + ": " + ex.Message); }
        finally
        {
            Builds.Now = oldNow;
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch (IOException) { }   // a test temp folder left in %TEMP% is harmless
        }
    }


    // ---- 12-08: Grip -> Grip in a folder, the registry, %LOCALAPPDATA% and the Start menu (temp places,
    // a throwaway key; the scheduled task only with GRIP_TASK_TEST=1, as it makes and deletes real tasks)
    static void ChecksRename()
    {
        string root = Path.Combine(Path.GetTempPath(), "grip-rename-" + System.Diagnostics.Process.GetCurrentProcess().Id);
        string oldKey = @"Software\Grip-SelfTest-OldKey", newKey = @"Software\Grip-SelfTest-NewKey";
        string progs = GripMigration.Programs;
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            string dir = Path.Combine(root, "app");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, GripName.OldIni), "[general]\r\nkeep_awake = on\r\n");
            Check("rename: before the move the settings are read from octo.ini", GripName.IniPath(dir) == Path.Combine(dir, GripName.OldIni) && GripName.IsAppFolder(dir), GripName.IniPath(dir));
            string m = GripMigration.MoveIni(dir);
            Check("rename: octo.ini becomes grip.ini, settings kept", m != null && File.ReadAllText(Path.Combine(dir, GripName.Ini)).Contains("keep_awake = on") &&
                  !File.Exists(Path.Combine(dir, GripName.OldIni)) && GripName.IniPath(dir) == Path.Combine(dir, GripName.Ini), m);
            File.WriteAllText(Path.Combine(dir, GripName.OldIni), "stale");
            Check("rename: an existing grip.ini is never overwritten", GripMigration.MoveIni(dir) == null && File.ReadAllText(Path.Combine(dir, GripName.Ini)).Contains("keep_awake"), null);

            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(oldKey))
            {
                k.SetValue("SettingsGroups", "a=1", Microsoft.Win32.RegistryValueKind.String);
                k.SetValue("KeyboardHintOpens", 2, Microsoft.Win32.RegistryValueKind.DWord);
                k.SetValue(Awake.StateValue, 1, Microsoft.Win32.RegistryValueKind.DWord);
            }
            string c = GripMigration.CopyKey(oldKey, newKey);
            object sg, kh, ka, oka;
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(newKey)) { sg = k.GetValue("SettingsGroups"); kh = k.GetValue("KeyboardHintOpens"); ka = k.GetValue(Awake.StateValue); }
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(oldKey)) oka = k.GetValue(Awake.StateValue);
            Check("rename: HKCU settings are copied to the Grip key, a stale KeepAwake is neither copied nor left in the old key",
                  Equals(sg, "a=1") && Equals(kh, 2) && ka == null && oka == null, c + " | " + sg + " " + kh + " " + ka + " " + oka);
            Check("rename: copying again changes nothing", GripMigration.CopyKey(oldKey, newKey) == null, null);

            // a rollback to Octo, then a swap back to Grip: what changed in between comes along each way
            string rk = GripMigration.RegKey, rok = GripMigration.OldRegKey, rt = GripMigration.TaskName;
            GripMigration.RegKey = newKey; GripMigration.OldRegKey = oldKey;
            GripMigration.TaskName = "GripSelfTest-NoSuchTask-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(newKey))
                {
                    k.SetValue("SettingsGroups", "b=2", Microsoft.Win32.RegistryValueKind.String);
                    k.SetValue(Awake.StateValue, 1, Microsoft.Win32.RegistryValueKind.DWord);
                }
                File.WriteAllText(Path.Combine(dir, GripName.Ini), "[general]\r\nkeep_awake = off\r\n");
                GripMigration.Undo(dir);
                object sg2, ka2; bool gone;
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(oldKey)) { sg2 = k.GetValue("SettingsGroups"); ka2 = k.GetValue(Awake.StateValue); }
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(newKey)) gone = k == null;
                Check("rename: a rollback moves grip.ini and the Grip key back (newer values win, no KeepAwake), none left behind",
                      File.ReadAllText(Path.Combine(dir, GripName.OldIni)).Contains("keep_awake = off") && !File.Exists(Path.Combine(dir, GripName.Ini)) &&
                      Equals(sg2, "b=2") && ka2 == null && gone, sg2 + " " + ka2 + " " + gone);
                File.WriteAllText(Path.Combine(dir, GripName.OldIni), "[general]\r\nkeep_awake = on\r\n");
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(oldKey)) k.SetValue("SettingsGroups", "c=3", Microsoft.Win32.RegistryValueKind.String);
                string m2 = GripMigration.MoveIni(dir), c2 = GripMigration.CopyKey(oldKey, newKey);
                object sg3;
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(newKey)) sg3 = k.GetValue("SettingsGroups");
                Check("rename: ... and the next swap-in carries over what was changed under Octo",
                      m2 != null && c2 != null && File.ReadAllText(Path.Combine(dir, GripName.Ini)).Contains("keep_awake = on") && Equals(sg3, "c=3"), m2 + " | " + c2 + " | " + sg3);
            }
            finally { GripMigration.RegKey = rk; GripMigration.OldRegKey = rok; GripMigration.TaskName = rt; }

            string d1 = Path.Combine(root, "Octo-data"), d2 = Path.Combine(root, "Grip-data");
            Directory.CreateDirectory(Path.Combine(d1, "shader-cache"));
            Check("rename: %LOCALAPPDATA%\\Octo moves to Grip", GripMigration.MoveDir(d1, d2) != null && Directory.Exists(Path.Combine(d2, "shader-cache")) && !Directory.Exists(d1), null);

            string pr = Path.Combine(root, "Programs");
            Directory.CreateDirectory(pr);
            GripMigration.Programs = pr;
            string other = Path.Combine(root, "elsewhere");
            Directory.CreateDirectory(other);
            GripMigration.WriteShortcut(Path.Combine(pr, GripName.OldShortcut), Path.Combine(dir, GripName.OldExe));
            string s1 = GripMigration.MoveShortcut(dir, GripName.OldShortcut, GripName.OldExe, GripName.Shortcut, Path.Combine(dir, GripName.Exe));
            Check("rename: the Start menu's Octo shortcut becomes Grip, pointing at Grip.exe",
                  s1 != null && !File.Exists(Path.Combine(pr, GripName.OldShortcut)) && File.Exists(Path.Combine(pr, GripName.Shortcut)) &&
                  string.Equals(GripMigration.ShortcutTarget(Path.Combine(pr, GripName.Shortcut)), Path.Combine(dir, GripName.Exe), StringComparison.OrdinalIgnoreCase), s1);
            File.Delete(Path.Combine(pr, GripName.Shortcut));
            GripMigration.WriteShortcut(Path.Combine(pr, GripName.OldShortcut), Path.Combine(other, GripName.OldExe));
            Check("rename: a shortcut to some other Octo.exe is not ours and stays",
                  GripMigration.MoveShortcut(dir, GripName.OldShortcut, GripName.OldExe, GripName.Shortcut, Path.Combine(dir, GripName.Exe)) == null &&
                  File.Exists(Path.Combine(pr, GripName.OldShortcut)), null);

            Check("rename: the task XML starts the exe from its folder, at sign-in, unlock and every 5 minutes",
                  GripMigration.TaskXml(@"C:\Tools\Grip\Grip.exe", "PC\\me").Contains("<Command>C:\\Tools\\Grip\\Grip.exe</Command>") &&
                  GripMigration.TaskXml(@"C:\Tools\Grip\Grip.exe", "PC\\me").Contains("<WorkingDirectory>C:\\Tools\\Grip</WorkingDirectory>") &&
                  GripMigration.TaskXml(@"C:\Tools\Grip\Grip.exe", "PC\\me").Contains("<Interval>PT5M</Interval>") &&
                  GripMigration.TaskXml(@"C:\Tools\Grip\Grip.exe", "PC\\me").Contains("SessionUnlock"), null);

            if (Environment.GetEnvironmentVariable("GRIP_TASK_TEST") == "1")
            {
                const string tOld = "GripSelfTest-Old", tNew = "GripSelfTest-New";
                try
                {
                    string mk = GripMigration.MoveTask(root, "no-such-task-" + Guid.NewGuid().ToString("N"), GripName.OldExe, tNew, Path.Combine(dir, GripName.Exe));
                    var x = GripMigration.TaskXml(Path.Combine(dir, GripName.OldExe), System.Security.Principal.WindowsIdentity.GetCurrent().Name);
                    string tmp = Path.Combine(root, "t.xml");
                    File.WriteAllText(tmp, x, System.Text.Encoding.Unicode);
                    var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/Create /TN " + tOld + " /XML \"" + tmp + "\" /F") { UseShellExecute = false, CreateNoWindow = true };
                    using (var pp = System.Diagnostics.Process.Start(psi)) pp.WaitForExit(15000);
                    bool made = GripMigration.TaskExists(tOld);
                    string other2 = GripMigration.MoveTask(other, tOld, GripName.OldExe, tNew, Path.Combine(other, GripName.Exe));
                    string mv = GripMigration.MoveTask(Path.Combine(dir.ToUpperInvariant(), "."), tOld, GripName.OldExe, tNew, Path.Combine(dir, GripName.Exe));
                    Check("rename (task): the old task becomes the new one, starting Grip.exe (the folder matched as a path, not as text); another folder's task is left alone",
                          mk == null && made && other2 == null && mv != null && !mv.Contains("NOT") && GripMigration.TaskExists(tNew) && !GripMigration.TaskExists(tOld), mv);
                    string back = GripMigration.MoveTask(dir, tNew, GripName.Exe, tOld, Path.Combine(dir, GripName.OldExe));
                    Check("rename (task): and back for a rollback", back != null && GripMigration.TaskExists(tOld) && !GripMigration.TaskExists(tNew), back);
                }
                finally { GripMigration.DeleteTask(tOld); GripMigration.DeleteTask(tNew); }
            }
            else Note("rename (task): skipped (set GRIP_TASK_TEST=1 to make and delete two throwaway scheduled tasks)");
        }
        catch (Exception ex) { Check("rename: checks ran", false, ex.GetType().Name + ": " + ex.Message); }
        finally
        {
            GripMigration.Programs = progs;
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(oldKey, false); } catch (Exception) { }
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(newKey, false); } catch (Exception) { }
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    // ---- #5 the pin trap: Ctrl+Shift+Insert while flipped; "off" mode naming
    static void ChecksPinUndo()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "octo-pin-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".ini");
        var oldClock = Buttons.Clock;
        int now = 5000000;
        Buttons.Clock = delegate { return now; };
        try
        {
            const string text = "[modes]\r\ndictation.forward = hex-hold\r\ndictation.back = tap Enter\r\nscaling.forward = tap Ctrl+Alt+S\r\nscaling.back = native\r\n" +
                                "off.forward = native\r\noff.back = native\r\n[apps]\r\nclaude.exe = dictation   ; keep this comment\r\n* = dictation\r\n";
            File.WriteAllText(tmp, text);
            using (var osd = new Osd())
            {
                var b = new Buttons(osd, tmp);
                b.Load(Ini.Parse(File.ReadAllText(tmp)));
                b.OnApp(@"C:\fixture\claude.exe");
                Check("pin: fixture starts in dictation for claude.exe", b.Mode == "dictation", b.Mode);

                b.SetHere("scaling");                                  // flipped by accident
                b.Pin(null);                                           // ... and Ctrl+Shift+Insert
                var ini = Ini.Parse(File.ReadAllText(tmp));
                Check("pin: saves the mode showing (claude.exe = scaling)", ini.Get("apps", "claude.exe", "") == "scaling" && b.Mode == "scaling", ini.Get("apps", "claude.exe", ""));
                Check("pin: can be undone for 5 s, tray says Undo Save for claude.exe", b.CanUndo && b.UndoText == "Undo Save" && b.UndoApp == "claude.exe", b.UndoText);

                now += Buttons.UndoMs - 100;
                b.Pin(null);                                           // the hotkey again, 4.9 s later
                ini = Ini.Parse(File.ReadAllText(tmp));
                string after = File.ReadAllText(tmp);
                Check("pin: the hotkey again within 5 s puts the old rule back", ini.Get("apps", "claude.exe", "") == "dictation" && after.Contains("; keep this comment"), after);
                Check("pin: ... and the flipped mode showing before, until you switch apps", b.Mode == "scaling" && b.IsOverride, b.Mode);
                Check("pin: ... once (no undo of the undo)", !b.CanUndo && b.UndoText == null, null);
                b.OnApp(@"C:\fixture\claude.exe");
                b.OnApp(@"C:\fixture\other.exe");
                b.OnApp(@"C:\fixture\claude.exe");
                Check("pin: after switching apps claude.exe is dictation again", b.Mode == "dictation", b.Mode);

                b.OnApp(@"C:\fixture\notepad.exe");
                b.Pin("scaling");                                      // from the tray: Always in > scaling
                Check("pin: an app with no rule gets one", Ini.Parse(File.ReadAllText(tmp)).Get("apps", "notepad.exe", "") == "scaling", null);
                b.Pin("scaling");                                      // the tray again is not an undo
                Check("pin: picking in the tray again is not an undo", Ini.Parse(File.ReadAllText(tmp)).Get("apps", "notepad.exe", "") == "scaling" && b.CanUndo, null);
                b.UndoPin();                                           // the tray's Undo line
                Check("pin: undo of a new rule removes the line", Ini.Parse(File.ReadAllText(tmp)).Get("apps", "notepad.exe", "(none)") == "(none)" && b.Mode == "dictation", b.Mode);

                b.Pin(null);
                now += Buttons.UndoMs + 1;
                Check("pin: after 5 s there is no undo", !b.CanUndo, null);
                b.Pin(null);
                Check("pin: ... and the hotkey pins again (the rule stays)", Ini.Parse(File.ReadAllText(tmp)).Get("apps", "notepad.exe", "") == "dictation", null);
                b.OnApp(@"C:\fixture\claude.exe");
                b.Pin(null);
                Check("pin: the hotkey in another app within 5 s pins there, never undoes the other", b.CanUndo && b.UndoApp == "claude.exe" &&
                      Ini.Parse(File.ReadAllText(tmp)).Get("apps", "notepad.exe", "") == "dictation", b.UndoText);
                now += Buttons.UndoMs + 1;
                b.UndoPin();                                           // the tray's Undo line, clicked in a menu left open
                Check("pin: Undo after the 5 s does nothing", Ini.Parse(File.ReadAllText(tmp)).Get("apps", "claude.exe", "") == "dictation" && b.UndoText == null, null);
            }
            Check("off mode: shown as Pass-Through", Buttons.Label("off") == "pass-through" && Buttons.Label("OFF") == "pass-through" && Buttons.Title("off") == "Pass-Through", Buttons.Title("off"));
            Check("off mode: other modes keep their names, Title Case without 'mode' (12-06)", Buttons.Label("scaling") == "scaling" && Buttons.Title("dictation") == "Dictation" && Buttons.Title("my mode") == "My Mode", Buttons.Title("dictation"));
            var r = ButtonRules.From(Ini.Parse("[modes]\noff.forward = native\noff.back = native\n[apps]\nx.exe = off\n"));
            Check("off mode: the ini key 'off' still works ([apps] x.exe = off)", r.Apps.ContainsKey("x.exe") && r.Apps["x.exe"] == "off" && r.Errors.Count == 0, string.Join(";", r.Errors.ToArray()));
        }
        finally
        {
            Buttons.Clock = oldClock;
            try { File.Delete(tmp); } catch (IOException) { }   // a test temp file left in %TEMP% is harmless
        }
    }


    // ---- #4 integrations: each outside app Grip leans on, green or red in the tray
    const string FixPlaynite = @"C:\fixture\Playnite.FullscreenApp.exe";

    static Integrations.Io GoodWorld(HashSet<string> files)
    {
        const string cfg = StreamMic.ConfigDir;
        files.Add(FixPlaynite);
        files.Add(Path.Combine(cfg, StreamMic.HistoryFile));
        files.Add(Path.Combine(cfg, StreamMic.StateFile));
        var io = new Integrations.Io();
        io.HexExe = delegate { return @"C:\fixture\hex\bin\hex.exe"; };
        io.PlayniteExe = delegate { return FixPlaynite; };
        io.FileExists = delegate(string p) { return files.Contains(p); };
        io.DirExists = delegate(string p) { return p == cfg; };
        io.AfterStreamMic = delegate { return "Condenser"; };
        io.Mics = delegate { return new[] { "Microphone (Steam Streaming Microphone)", "Microphone (USB/XLR Condenser Mic A04 Gen2)" }; };
        io.LosslessExe = delegate { return @"D:\SteamLibrary\steamapps\common\Lossless Scaling\LosslessScaling.exe"; };
        io.LosslessRunning = delegate { return false; };
        return io;
    }

    static string Show(Integrations.Line[] ls)
    {
        var parts = new List<string>();
        foreach (var l in ls) parts.Add(l.Mark + l.Name + ":" + l.Detail);
        return string.Join(" | ", parts.ToArray());
    }

    static Integrations.Line Find(Integrations.Line[] ls, string name)
    {
        foreach (var l in ls) if (l.Name == name) return l;
        return null;
    }

    static void ChecksIntegrations()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var io = GoodWorld(files);
        var all = Integrations.Probe(io);
        bool green = all.Length == 5;
        foreach (var l in all) if (l.Ok != true) green = false;
        Check("integrations: five lines, all green when everything is there", green, Show(all));
        Check("integrations: the after-stream mic line names the matched mic, not the stream mic",
              Find(all, "After-stream mic").Detail == "Microphone (USB/XLR Condenser Mic A04 Gen2)", Find(all, "After-stream mic").Detail);

        io.HexExe = delegate { return null; };
        var l1 = Find(Integrations.Probe(io), "Hex");
        Check("integrations: Hex not found = red line that says where Grip looks", l1.Ok == false && l1.Detail.Contains("Hex.lnk"), l1.Detail);
        io.HexExe = delegate { throw new UnauthorizedAccessException("fixture"); };
        var oldSink = Fault.Sink;
        Fault.Sink = delegate { };
        try { l1 = Find(Integrations.Probe(io), "Hex"); }
        finally { Fault.Sink = oldSink; Fault.Clear(); }
        Check("integrations: a lookup that throws = red, not a crash", l1.Ok == false, l1.Detail);
        io = GoodWorld(files);

        files.Remove(FixPlaynite);
        var l2 = Find(Integrations.Probe(io), "Playnite Fullscreen");
        Check("integrations: Playnite moved = red with the path it expected", l2.Ok == false && l2.Detail.Contains(FixPlaynite), l2.Detail);
        files.Add(FixPlaynite);

        files.Remove(Path.Combine(StreamMic.ConfigDir, StreamMic.StateFile));
        var l3 = Find(Integrations.Probe(io), "Rubylight");
        Check("integrations: a Rubylight file missing = red naming it", l3.Ok == false && l3.Detail.Contains(StreamMic.StateFile) && !l3.Detail.Contains(StreamMic.HistoryFile), l3.Detail);
        io.DirExists = delegate { return false; };
        l3 = Find(Integrations.Probe(io), "Rubylight");
        Check("integrations: no Rubylight config folder = red", l3.Ok == false && l3.Detail.Contains(StreamMic.ConfigDir), l3.Detail);
        io = GoodWorld(files);

        io.AfterStreamMic = delegate { return "Steam Streaming"; };
        var l4 = Find(Integrations.Probe(io), "After-stream mic");
        Check("integrations: an after-stream mic that only matches the stream mic = red", l4.Ok == false, l4.Detail);
        io.AfterStreamMic = delegate { return "Yeti"; };
        l4 = Find(Integrations.Probe(io), "After-stream mic");
        Check("integrations: an after-stream mic no device matches = red quoting the name", l4.Ok == false && l4.Detail.Contains("\"Yeti\""), l4.Detail);
        io.AfterStreamMic = delegate { return "none"; };
        l4 = Find(Integrations.Probe(io), "After-stream mic");
        Check("integrations: after_stream_mic = none = grey (off), never red", l4.Ok == null && l4.Mark == "\u2026", l4.Detail);
        io = GoodWorld(files);

        io.LosslessExe = delegate { return null; };
        var l5 = Find(Integrations.Probe(io), "Lossless Scaling");
        Check("integrations: Lossless Scaling not installed = red", l5.Ok == false, l5.Detail);
        io.LosslessRunning = delegate { return true; };
        l5 = Find(Integrations.Probe(io), "Lossless Scaling");
        Check("integrations: ... but running (portable copy) = green", l5.Ok == true && l5.Detail == "running", l5.Detail);

        string vdf = "\"libraryfolders\"\n{\n \"0\"\n {\n  \"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n }\n \"1\"\n {\n  \"path\"\t\t\"D:\\\\SteamLibrary\"\n }\n}";
        var libs = Integrations.SteamLibraries("c:/program files (x86)/steam", vdf);
        Check("integrations: Steam libraries from libraryfolders.vdf, no duplicate of the Steam folder",
              libs.Count == 2 && libs[0] == @"c:\program files (x86)\steam" && libs[1] == @"D:\SteamLibrary", string.Join(" ; ", libs.ToArray()));
        Check("integrations: no vdf = just the Steam folder", Integrations.SteamLibraries(@"C:\Steam", null).Count == 1, null);

        var said = new List<string>();
        var ig = new Integrations(GoodWorld(files));
        ig.Say = delegate(string s) { said.Add(s); };
        var bad = new[] { new Integrations.Line("Hex", false, "not found") };
        ig.Report(bad); ig.Report(bad); ig.Report(bad);
        Check("integrations: a missing one is logged once, not every check", said.Count == 1 && said[0] == "Hex missing: not found", string.Join(" ; ", said.ToArray()));
        ig.Report(new[] { new Integrations.Line("Hex", true, "hex.exe") });
        Check("integrations: ... and once more when it comes back", said.Count == 2 && said[1].StartsWith("Hex found again"), string.Join(" ; ", said.ToArray()));
        Check("integrations: Same() sees a changed detail", !Integrations.Same(bad, new[] { new Integrations.Line("Hex", false, "other") }) && Integrations.Same(bad, bad), null);
    }


    // ---- #1 swallowed errors: logged, rate-limited, backing off, shown in the tray
    static void ChecksFault()
    {
        var oldClock = Fault.Clock;
        var oldSink = Fault.Sink;
        int now = 1000000;
        var lines = new List<string>();
        int changed = 0;
        Action onChanged = delegate { changed++; };
        Fault.Clock = delegate { return now; };
        Fault.Sink = delegate(string tag, string l) { lines.Add(l); };
        try
        {
            Fault.Clear();
            lines.Clear();
            Fault.Changed += onChanged;
            Exception boom;
            try { throw new InvalidOperationException("fixture\r\nsecond line"); }
            catch (InvalidOperationException ex) { boom = ex; }

            Fault.Note("fixture", boom, true);
            Check("fault: one swallowed error = one log line with tag + type + message", lines.Count == 1 &&
                  lines[0].StartsWith("fixture: InvalidOperationException: fixture second line"), lines.Count > 0 ? lines[0] : "none");
            Check("fault: the first one carries its stack trace (stack asked)", lines[0].Contains("ChecksFault"), lines[0]);
            Check("fault: one error is not 'repeating' yet", !Fault.Repeating && !Fault.Resting("fixture") && Fault.Summary == "", Fault.Summary);

            for (int i = 0; i < 39; i++) { now += 100; Fault.Note("fixture", boom, true); }      // 40 in 4 s, like the 12-04 flood
            Check("fault: 40 of the same error in 4 s write at most 4 lines", lines.Count == Fault.Burst + 1, lines.Count + " lines");
            int stacks = 0;
            foreach (string l in lines) if (l.Contains("ChecksFault")) stacks++;
            Check("fault: only the first of a window carries a stack trace", stacks == 1, stacks.ToString());
            Check("fault: ... and it says it is repeating and backing off", lines[lines.Count - 1].Contains("repeating") && lines[lines.Count - 1].Contains("backing off"), lines[lines.Count - 1]);
            Check("fault: repeating error = Resting (the loop skips its step)", Fault.Resting("fixture"), null);
            Check("fault: another tag is not resting", !Fault.Resting("other"), null);
            Check("fault: tray sees it (dot + summary with the count)", Fault.Repeating && Fault.Summary.Contains("×40") && Fault.Summary.StartsWith("fixture InvalidOperationException"), Fault.Summary);
            Check("fault: Changed fired once when it started repeating", changed == 1, changed.ToString());

            now += Fault.WindowMs;                                     // a minute later it happens once more
            int before = lines.Count;
            Fault.Note("fixture", boom);
            Check("fault: next window says how many were left out", lines.Count == before + 2 && lines[before].Contains("37 more InvalidOperationException"), lines.Count > before ? lines[before] : "none");
            Check("fault: next window is no longer resting", !Fault.Resting("fixture"), null);
            Check("fault: the tray still shows it right after", Fault.Repeating, null);

            now += Fault.ShowMs;                                       // ten quiet minutes
            Fault.Sweep();
            Check("fault: after ShowMs of quiet the dot goes off", !Fault.Repeating && Fault.Summary == "" && changed == 2, changed.ToString());

            for (int i = 0; i < Fault.RepeatAt; i++) Fault.Note("fixture", new IOException("disk"));
            Check("fault: one tag, another exception type = counted on its own", Fault.Summary.StartsWith("fixture IOException") && Fault.Summary.Contains("×" + Fault.RepeatAt), Fault.Summary);
            Fault.Clear();
            Check("fault: Clear (tray line clicked) forgets it and logs that", !Fault.Repeating && lines[lines.Count - 1].Contains("cleared"), lines[lines.Count - 1]);

            Fault.Note("fixture", null);
            Check("fault: a null exception does not throw", lines[lines.Count - 1].StartsWith("fixture: ?"), lines[lines.Count - 1]);
            Check("fault: Where names Grip's own method nearest the throw", Fault.Where(boom) == "SelfTest.ChecksFault", Fault.Where(boom));
            Fault.Changed -= onChanged;
            Action bad = delegate { throw new Exception("handler"); };
            Fault.Changed += bad;
            bool threw = false;
            try { for (int i = 0; i < Fault.RepeatAt; i++) Fault.Note("fixture2", boom); }
            catch (Exception) { threw = true; }
            Fault.Changed -= bad;
            Check("fault: a throwing Changed handler never reaches the catch that reported", !threw, null);
        }
        finally
        {
            Fault.Changed -= onChanged;
            Fault.Clear();
            Fault.Clock = oldClock;
            Fault.Sink = oldSink;
        }
    }
}
