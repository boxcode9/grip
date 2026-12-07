// Octo - talks to the Hex dictation app through its own CLI (hex.com), which drives the
// running Hex over its owner-only pipe. Measured 2026-12-02: start 51 ms, stop 74 ms.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static class Hex
{
    public const int KnownReplyVersion = 4;
    public const int ExitNotRunning = 3;

    public sealed class Reply
    {
        public int Exit;
        public string Out = "";
        public long Ms;
        public int Version = -1;
    }

    static readonly Regex VersionRx = new Regex("\"version\"\\s*:\\s*(\\d+)");
    static readonly Regex CaptureStateRx = new Regex("\"capture\"\\s*:\\s*\\{[^}]*?\"state\"\\s*:\\s*\"(\\w+)\"", RegexOptions.Singleline);
    static readonly Regex PendingRx = new Regex("\"pending_jobs\"\\s*:\\s*(\\d+)");

    static string InstallRoot()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "hex");
    }

    static string CurrentVersionPath(string root, string file)
    {
        string marker = Path.Combine(root, "current-version");
        try
        {
            string version = File.ReadAllText(marker).Trim();
            if (version.Length != 0 && version != "." && version != ".." &&
                version.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                return Path.Combine(root, "versions", version, file);
        }
        catch (FileNotFoundException) { }        // no marker: Hex is not installed that way, a normal "not found"
        catch (DirectoryNotFoundException) { }   // (same: no %APPDATA%\hex at all)
        catch (IOException fx) { Fault.Note("hex version marker", fx); }
        catch (UnauthorizedAccessException fx) { Fault.Note("hex version marker", fx); }
        return null;
    }

    public static string CliPath()
    {
        string root = InstallRoot();
        string bin = Path.Combine(root, "bin", "hex.com");
        if (File.Exists(bin)) return bin;
        string version = CurrentVersionPath(root, "hex.com");
        return File.Exists(version) ? version : null;
    }

    public static volatile string ExeOverride = "";
    static string runningExe;
    static readonly int sessionId = CurrentSessionId();
    static readonly Stopwatch launchClock = Stopwatch.StartNew();
    static readonly LaunchGuard launchGuard = new LaunchGuard();

    static int CurrentSessionId()
    {
        using (var process = Process.GetCurrentProcess()) return process.SessionId;
    }

    public static bool ObserveRunning()
    {
        if (ObserveRunning("hex", null)) return true;
        string configured = ConfiguredExe();
        if (configured == null) return false;
        string name = Path.GetFileNameWithoutExtension(configured);
        return !name.Equals("hex", StringComparison.OrdinalIgnoreCase) && ObserveRunning(name, configured);
    }

    static bool ObserveRunning(string name, string expectedPath)
    {
        var processes = Process.GetProcessesByName(name);
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (process.SessionId != sessionId) continue;
                    string path = process.MainModule.FileName;
                    // hex.com and hex.exe have the same process name. Cache only the desktop app.
                    if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (expectedPath != null && !SamePath(path, expectedPath)) continue;
                    runningExe = path;
                    return true;
                }
                catch (InvalidOperationException) { }   // the process can exit during enumeration
                catch (Win32Exception) { }   // access denied to an elevated or other-user process: it is not our Hex
            }
            return false;
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    static bool SamePath(string a, string b)
    {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    static string ConfiguredExe()
    {
        string path = Environment.ExpandEnvironmentVariables(ExeOverride.Trim('"'));
        if (!File.Exists(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetFullPath(path);
    }

    internal static string ResolveLauncher(string configured, string cached, string root, Func<string> shortcutTarget)
    {
        if (File.Exists(configured)) return configured;
        if (File.Exists(cached)) return cached;

        string bin = Path.Combine(root, "bin", "hex.exe");
        bool hasBin = File.Exists(bin);
        string shortcut = shortcutTarget();
        if (hasBin && SamePath(bin, shortcut)) return bin;

        // install.json describes the install root/channel. current-version selects its active app.
        string version = CurrentVersionPath(root, "hex.exe");
        if (File.Exists(version)) return version;
        if (File.Exists(shortcut) && SamePath(Path.GetFileName(shortcut), "hex.exe") &&
            SamePath(Path.GetDirectoryName(Path.GetDirectoryName(shortcut)), Path.Combine(root, "versions")))
            return shortcut;
        return hasBin ? bin : null;
    }

    static string StartMenuTarget()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            string programs = Environment.GetFolderPath(folder);
            if (programs.Length == 0) continue;
            string shortcut = Path.Combine(programs, "Hex.lnk");
            if (!File.Exists(shortcut)) continue;

            object shell = null, link = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return null;
                shell = Activator.CreateInstance(shellType);
                link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcut });
                // Reading TargetPath does not save or resolve the shortcut interactively.
                string target = (string)link.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null);
                if (File.Exists(target)) return target;
            }
            catch (Exception ex) { Log.Write("hex", "could not read Start menu shortcut: " + ex.Message); }
            finally
            {
                if (link != null) Marshal.ReleaseComObject(link);
                if (shell != null) Marshal.ReleaseComObject(shell);
            }
        }
        return null;
    }

    /// The Hex app Octo would start (tray integration check); null = Hex is not where Octo looks.
    internal static string LauncherForCheck() { return FindLauncher(); }

    static string FindLauncher()
    {
        return ResolveLauncher(ConfiguredExe(), runningExe, InstallRoot(), StartMenuTarget);
    }

    internal sealed class LaunchGuard
    {
        long nextAttemptMs;
        bool started;

        public bool TryLaunch(string path, long nowMs, Func<string, bool> start)
        {
            if (path == null) return false;
            if (nowMs < nextAttemptMs) return started;
            // Failed starts count too, so repeated presses cannot spin up a crash loop.
            nextAttemptMs = nowMs + 10000;
            started = start(path);
            return started;
        }
    }

    public static bool TryLaunch()
    {
        string path = FindLauncher();
        if (path == null) Log.Write("hex", "launch skipped: Hex launcher not found");
        return launchGuard.TryLaunch(path, launchClock.ElapsedMilliseconds, StartApp);
    }

    static bool StartApp(string path)
    {
        try
        {
            // The installer's shortcut uses the "app" subcommand and the executable's directory.
            var psi = new ProcessStartInfo(path, "app");
            psi.WorkingDirectory = Path.GetDirectoryName(path);
            psi.UseShellExecute = false;
            using (var process = Process.Start(psi))
            {
                Log.Write("hex", "launch '" + path + "': " + (process == null ? "no process returned" : "started (pid " + process.Id + ")"));
                return process != null;
            }
        }
        catch (Exception ex)
        {
            Log.Write("hex", "launch '" + path + "' failed: " + ex.Message);
            return false;
        }
    }

    public static Reply Run(string args, int timeoutMs)
    {
        var r = new Reply();
        string cli = CliPath();
        if (cli == null) { r.Exit = -1; r.Out = "hex.com not found"; return r; }
        var sw = Stopwatch.StartNew();
        try
        {
            var psi = new ProcessStartInfo(cli, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            // hex.com writes UTF-8 to a pipe. Read as the console's code page, a mic name with an accent
            // or non-Latin letters came back garbled, and such a name has to go back to Hex unchanged.
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            using (var p = Process.Start(psi))
            {
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); p.WaitForExit(500); } catch (Exception fx) { Fault.Note("hex kill after timeout", fx); }
                    r.Exit = -2;
                }
                else r.Exit = p.ExitCode;
                if (outTask.Wait(500)) r.Out = (outTask.Result ?? "").Trim();
                if (r.Out.Length == 0 && errTask.Wait(200)) r.Out = (errTask.Result ?? "").Trim();
                if (r.Exit == -2)
                {   // a child process may still hold the pipes: close our ends so nothing leaks
                    try { p.StandardOutput.Close(); } catch (Exception) { }   // a killed process: its pipe may already be closed
                    try { p.StandardError.Close(); } catch (Exception) { }   // a killed process: its pipe may already be closed
                }
            }
        }
        catch (Exception ex) { r.Exit = -3; r.Out = ex.Message; }
        r.Ms = sw.ElapsedMilliseconds;
        var m = VersionRx.Match(r.Out);
        if (m.Success) r.Version = int.Parse(m.Groups[1].Value);
        return r;
    }

    /// One command-line argument, quoted the way Windows programs split their command line
    /// (CommandLineToArgvW rules). Always in quotes, so the spaces and parentheses of a mic name stay
    /// one argument; a quote inside becomes \" and the backslashes right before a quote are doubled.
    internal static string Quote(string arg)
    {
        var sb = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in arg ?? "")
        {
            if (c == '\\') { slashes++; continue; }
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            sb.Append(c);
            slashes = 0;
        }
        sb.Append('\\', slashes * 2);     // or the closing quote would read as an escaped one
        return sb.Append('"').ToString();
    }

    /// True while Hex is recording or still transcribing/pasting.
    public static bool Busy(int timeoutMs)
    {
        var r = Run("status --json", Math.Max(200, timeoutMs));
        if (r.Exit != 0) return false;
        var s = CaptureStateRx.Match(r.Out);
        var p = PendingRx.Match(r.Out);
        bool idle = s.Success && s.Groups[1].Value == "idle";
        int pending = p.Success ? int.Parse(p.Groups[1].Value) : 0;
        return !(idle && pending == 0);
    }

    /// Wait (on the calling thread) until Hex has finished pasting, at most maxMs.
    public static void WaitIdle(int maxMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < maxMs)
        {
            if (!Busy((int)Math.Min(1000, maxMs - sw.ElapsedMilliseconds))) return;
            Thread.Sleep(120);
        }
        Log.Write("hex", "still busy after " + maxMs + " ms; sending the key anyway");
    }
}
