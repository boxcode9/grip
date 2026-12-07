// Grip - the app's own names, and the move from the old ones (H9 12-08: "even though I renamed the
// project to grip the exe file is still named octo ... you need to fix that").
// Until 12-08 the plumbing kept the name Octo: Octo.exe, octo.ini, the "Octo" scheduled task,
// HKCU\Software\Octo, %LOCALAPPDATA%\Octo, the Local\Octo mutex. Grip.exe moves a folder over on its
// first start (GripMigration.Run) and Grip.exe --rollback to a build from before the rename moves it
// back (GripMigration.Undo), so the old build finds its settings and its task again.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

static class GripName
{
    public const string Exe = "Grip.exe", Ini = "grip.ini", Task = "Grip", RegKey = @"Software\Grip";
    public const string Mutex = "Local\\Grip", Quit = "Local\\GripQuit";
    public const string Shortcut = "Grip.lnk";

    // the names before 12-08
    public const string OldExe = "Octo.exe", OldIni = "octo.ini", OldTask = "Octo", OldRegKey = @"Software\Octo";
    public const string OldMutex = "Local\\Octo", OldQuit = "Local\\OctoQuit";
    public const string OldShortcut = "Octo.lnk";

    /// The settings file to read in this folder: grip.ini, or octo.ini while the folder has not been
    /// moved over yet (a --settings window opened before the first start of Grip.exe).
    public static string IniPath(string dir)
    {
        string now = Path.Combine(dir, Ini), old = Path.Combine(dir, OldIni);
        return !File.Exists(now) && File.Exists(old) ? old : now;
    }

    /// The app's own folder: it has a grip.ini (or, before the move, an octo.ini).
    public static bool IsAppFolder(string dir)
    {
        return File.Exists(Path.Combine(dir, Ini)) || File.Exists(Path.Combine(dir, OldIni));
    }

    /// %LOCALAPPDATA%\Grip
    public static string DataDir
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Grip"); }
    }
}

static class GripMigration
{
    /// Tests point these elsewhere (temp folders, a throwaway key).
    internal static string RegKey = GripName.RegKey, OldRegKey = GripName.OldRegKey;
    internal static string TaskName = GripName.Task, OldTaskName = GripName.OldTask;
    internal static string DataDir = GripName.DataDir;
    internal static string OldDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Octo");
    internal static string Programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);

    /// Values that describe the moment, not a setting: never carried over.
    static readonly string[] Transient = { Awake.StateValue };

    /// The first start of Grip.exe in `dir` (exe = its full path): every step is idempotent, logged, and
    /// on its own (one failing does not stop the others).
    public static void Run(string dir, string exe)
    {
        Step("settings", delegate { return MoveIni(dir); });
        Step("registry", delegate { return CopyKey(OldRegKey, RegKey); });
        Step("shader cache", delegate { return MoveDir(OldDataDir, DataDir); });
        Step("scheduled task", delegate { return MoveTask(dir, OldTaskName, GripName.OldExe, TaskName, exe); });
        Step("Start menu", delegate { return MoveShortcut(dir, GripName.OldShortcut, GripName.OldExe, GripName.Shortcut, exe); });
    }

    /// Grip.exe --rollback put a build from before the rename back (dir now has Octo.exe): give it its
    /// octo.ini, HKCU\Software\Octo, its "Octo" task and its Start menu shortcut again. Moved, not copied:
    /// grip.ini and the Grip key go, so the next swap-in carries over what was changed under Octo.
    public static void Undo(string dir)
    {
        string oldExe = Path.Combine(dir, GripName.OldExe);
        Step("settings back", delegate
        {
            string now = Path.Combine(dir, GripName.Ini), old = Path.Combine(dir, GripName.OldIni);
            if (!File.Exists(now)) return null;
            File.Copy(now, old, true);
            File.Delete(now);
            return "grip.ini is octo.ini again";
        });
        Step("registry back", delegate { return MoveKeyBack(RegKey, OldRegKey); });
        Step("scheduled task back", delegate { return MoveTask(dir, TaskName, GripName.Exe, OldTaskName, oldExe); });
        Step("Start menu back", delegate { return MoveShortcut(dir, GripName.Shortcut, GripName.Exe, GripName.OldShortcut, oldExe); });
    }

    delegate string Work();

    static void Step(string what, Work w)
    {
        try { string done = w(); if (done != null) Log.Write("rename", what + ": " + done); }
        catch (Exception ex) { Fault.Note("rename " + what, ex); }
    }

    // ------------------------------------------------------------------ the pure steps (self-tested)
    /// octo.ini -> grip.ini when only the old one is there. null when there was nothing to do.
    internal static string MoveIni(string dir)
    {
        string now = Path.Combine(dir, GripName.Ini), old = Path.Combine(dir, GripName.OldIni);
        if (File.Exists(now) || !File.Exists(old)) return null;
        File.Move(old, now);
        return "octo.ini is now grip.ini";
    }

    /// Copy every value of HKCU\<from> to HKCU\<to> that <to> does not have yet (the old key stays, for a
    /// rollback), then drop the old key's transient values so nothing reads a stale one there.
    internal static string CopyKey(string from, string to)
    {
        using (var src = Registry.CurrentUser.OpenSubKey(from, true))
        {
            if (src == null) return null;
            int n = 0;
            using (var dst = Registry.CurrentUser.CreateSubKey(to))
                foreach (string v in src.GetValueNames())
                {
                    if (Array.IndexOf(Transient, v) >= 0 || dst.GetValue(v) != null) continue;
                    dst.SetValue(v, src.GetValue(v), src.GetValueKind(v));
                    n++;
                }
            foreach (string v in Transient) if (src.GetValue(v) != null) src.DeleteValue(v, false);
            return n == 0 ? null : n + " value(s) copied from HKCU\\" + from;
        }
    }

    /// Undo's half of CopyKey: every value of HKCU\<from> (the newer ones) over HKCU\<to>, transient ones
    /// left out, then HKCU\<from> is deleted.
    internal static string MoveKeyBack(string from, string to)
    {
        int n = 0;
        using (var src = Registry.CurrentUser.OpenSubKey(from, false))
        {
            if (src == null) return null;
            using (var dst = Registry.CurrentUser.CreateSubKey(to))
                foreach (string v in src.GetValueNames())
                {
                    if (Array.IndexOf(Transient, v) >= 0) continue;
                    dst.SetValue(v, src.GetValue(v), src.GetValueKind(v));
                    n++;
                }
        }
        Registry.CurrentUser.DeleteSubKeyTree(from, false);
        return n + " value(s) back in HKCU\\" + to + "; HKCU\\" + from + " removed";
    }

    /// %LOCALAPPDATA%\Octo -> Grip (only the shader cache lives there; it rebuilds itself if this fails).
    internal static string MoveDir(string from, string to)
    {
        if (!Directory.Exists(from) || Directory.Exists(to)) return null;
        Directory.Move(from, to);
        return from + " moved to " + to;
    }

    /// A Start menu shortcut named oldName (or the new name) that points at dir\oldExe: now named newName
    /// and pointing at newExe. Shortcuts that point anywhere else are not ours and stay.
    internal static string MoveShortcut(string dir, string oldName, string oldExe, string newName, string newExe)
    {
        string target = Path.Combine(dir, oldExe), done = null;
        foreach (string name in new[] { oldName, newName })
        {
            string lnk = Path.Combine(Programs, name);
            if (!File.Exists(lnk) || !SamePath(ShortcutTarget(lnk), target)) continue;
            string dest = Path.Combine(Programs, newName);
            WriteShortcut(dest, newExe);
            if (!string.Equals(lnk, dest, StringComparison.OrdinalIgnoreCase)) File.Delete(lnk);
            done = name + " -> " + newName + " (" + Path.GetFileName(newExe) + ")";
        }
        return done;
    }

    static bool SamePath(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
    }

    static object Shell() { return Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); }

    internal static string ShortcutTarget(string lnk)
    {
        object sh = Shell(), sc = null;
        try
        {
            sc = sh.GetType().InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
            return (string)sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, sc, null);
        }
        finally { Release(sc); Release(sh); }
    }

    internal static void WriteShortcut(string lnk, string exe)
    {
        object sh = Shell(), sc = null;
        try
        {
            sc = sh.GetType().InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
            var t = sc.GetType();
            t.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { exe });
            t.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exe) });
            t.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "Grip: the gamepad and mouse buttons run the PC" });
            t.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
        }
        finally { Release(sc); Release(sh); }
    }

    static void Release(object o)
    {
        if (o != null && System.Runtime.InteropServices.Marshal.IsComObject(o)) System.Runtime.InteropServices.Marshal.ReleaseComObject(o);
    }

    // ------------------------------------------------------------------ the scheduled task
    /// The task that starts the app at sign-in (+15 s), on every unlock and every 5 minutes if it is not
    /// running (extra starts exit). The same as install.ps1 writes.
    internal static string TaskXml(string exe, string user)
    {
        Func<string, string> x = System.Security.SecurityElement.Escape;
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
"<Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
"  <RegistrationInfo>\r\n" +
"    <Description>Grip tray app. Starts at sign-in (+15 s), on every unlock, and every 5 minutes if it is not running; extra starts exit (single instance).</Description>\r\n" +
"  </RegistrationInfo>\r\n" +
"  <Principals>\r\n" +
"    <Principal id=\"Author\">\r\n" +
"      <UserId>" + x(user) + "</UserId>\r\n" +
"      <LogonType>InteractiveToken</LogonType>\r\n" +
"    </Principal>\r\n" +
"  </Principals>\r\n" +
"  <Settings>\r\n" +
"    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
"    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
"    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
"    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
"    <Priority>4</Priority>\r\n" +
"    <RestartOnFailure>\r\n" +
"      <Count>5</Count>\r\n" +
"      <Interval>PT1M</Interval>\r\n" +
"    </RestartOnFailure>\r\n" +
"    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
"    <IdleSettings>\r\n" +
"      <StopOnIdleEnd>false</StopOnIdleEnd>\r\n" +
"      <RestartOnIdle>false</RestartOnIdle>\r\n" +
"    </IdleSettings>\r\n" +
"  </Settings>\r\n" +
"  <Triggers>\r\n" +
"    <LogonTrigger>\r\n" +
"      <Delay>PT15S</Delay>\r\n" +
"      <UserId>" + x(user) + "</UserId>\r\n" +
"      <Repetition>\r\n" +
"        <Interval>PT5M</Interval>\r\n" +
"        <StopAtDurationEnd>false</StopAtDurationEnd>\r\n" +
"      </Repetition>\r\n" +
"    </LogonTrigger>\r\n" +
"    <SessionStateChangeTrigger>\r\n" +
"      <StateChange>SessionUnlock</StateChange>\r\n" +
"      <UserId>" + x(user) + "</UserId>\r\n" +
"    </SessionStateChangeTrigger>\r\n" +
"  </Triggers>\r\n" +
"  <Actions Context=\"Author\">\r\n" +
"    <Exec>\r\n" +
"      <Command>" + x(exe) + "</Command>\r\n" +
"      <Arguments>--quiet</Arguments>\r\n" +
"      <WorkingDirectory>" + x(Path.GetDirectoryName(exe)) + "</WorkingDirectory>\r\n" +
"    </Exec>\r\n" +
"  </Actions>\r\n" +
"</Task>\r\n";
    }

    /// If task `from` starts dir\fromExe, make task `to` start newExe (same triggers) and delete `from`, so
    /// two never run. A task that starts something else is not ours and stays. null when nothing to do.
    internal static string MoveTask(string dir, string from, string fromExe, string to, string newExe)
    {
        string xml = Schtasks("/Query /TN \"" + from + "\" /XML");
        if (xml == null) return null;                                              // no such task
        var cmd = System.Text.RegularExpressions.Regex.Match(xml, "<Command>([^<]*)</Command>");
        if (!cmd.Success || !SamePath(cmd.Groups[1].Value.Trim().Trim('"'), Path.Combine(dir, fromExe))) return null;  // someone else's
        string user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        string tmp = Path.Combine(Path.GetTempPath(), "grip-task-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            File.WriteAllText(tmp, TaskXml(newExe, user), Encoding.Unicode);
            if (Schtasks("/Create /TN \"" + to + "\" /XML \"" + tmp + "\" /F") == null)
            {
                // never leave sign-in starting nothing: point the old task at the new exe instead
                if (Schtasks("/Change /TN \"" + from + "\" /TR \"\\\"" + newExe + "\\\" --quiet\"") != null)
                    return "could not make task " + to + "; task " + from + " now starts " + Path.GetFileName(newExe);
                throw new IOException("schtasks could not create the " + to + " task nor change " + from);
            }
        }
        finally { try { File.Delete(tmp); } catch (Exception) { } }
        if (Schtasks("/Delete /TN \"" + from + "\" /F") == null) return "task " + to + " made (starts " + Path.GetFileName(newExe) + "); could NOT delete task " + from;
        return "task " + from + " -> " + to + " (starts " + Path.GetFileName(newExe) + ")";
    }

    /// Does a task of this name exist? (self-test)
    internal static bool TaskExists(string name) { return Schtasks("/Query /TN \"" + name + "\"") != null; }

    internal static bool DeleteTask(string name) { return Schtasks("/Delete /TN \"" + name + "\" /F") != null; }

    /// schtasks.exe's output, or null when it failed (exit code not 0).
    static string Schtasks(string args)
    {
        var psi = new ProcessStartInfo("schtasks.exe", args);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        using (var p = Process.Start(psi))
        {
            var err = p.StandardError.ReadToEndAsync();
            string o = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(15000)) { try { p.Kill(); } catch (Exception) { } return null; }
            GC.KeepAlive(err);
            return p.ExitCode == 0 ? o : null;
        }
    }
}
