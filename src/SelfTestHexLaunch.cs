// Octo - Hex launcher checks with fake installs and a stub process start.
using System;
using System.IO;

static partial class SelfTest
{
    static partial void ChecksHexLaunch()
    {
        Check("hex launch: default override is blank", Ini.Parse(DefaultIni.Text).Get("general", "hex_exe", null) == "", null);

        string scratch = Path.Combine(Path.GetTempPath(), "octo-hex-launch-" + Guid.NewGuid().ToString("N"));
        try { CheckHexLauncherPaths(scratch); }
        finally { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); }

        var guard = new Hex.LaunchGuard();
        int attempts = 0;
        Func<string, bool> start = delegate { return ++attempts > 1; };
        string title, sub;

        HexPtt.UnavailableNotice(guard.TryLaunch(null, 0, start), out title, out sub);
        Check("hex launch: missing launcher keeps the old notice", attempts == 0 &&
            title == "Hex Not Running" && sub == "Start Hex First", title);
        Check("hex launch: first attempt can fail immediately", !guard.TryLaunch("hex.exe", 0, start) && attempts == 1, null);
        Check("hex launch: failed attempt is throttled through 9999 ms", !guard.TryLaunch("hex.exe", 9999, start) && attempts == 1, null);
        HexPtt.UnavailableNotice(guard.TryLaunch("hex.exe", 10000, start), out title, out sub);
        Check("hex launch: retries at 10000 ms and shows the startup notice", attempts == 2 &&
            title == "Starting Hex" && sub == "", title);
        Check("hex launch: repeat press after success makes no new attempt", guard.TryLaunch("hex.exe", 10001, start) && attempts == 2, null);
    }

    static void CheckHexLauncherPaths(string scratch)
    {
        string root = Path.Combine(scratch, "hex");
        string binCli = WriteHexFixture(Path.Combine(root, "bin", "hex.com"), "");
        string missing = Path.Combine(scratch, "absent.exe");
        Func<string> shortcut = delegate { return null; };
        Check("hex launch: CLI alone is not a launcher", File.Exists(binCli) &&
            Hex.ResolveLauncher(missing, missing, root, shortcut) == null, null);

        string configured = WriteHexFixture(Path.Combine(scratch, "custom", "hex.exe"), "");
        string cached = WriteHexFixture(Path.Combine(scratch, "previous", "hex.exe"), "");
        string bin = WriteHexFixture(Path.Combine(root, "bin", "hex.exe"), "");
        string version = WriteHexFixture(Path.Combine(root, "versions", "3.5.2", "hex.exe"), "");
        string marker = WriteHexFixture(Path.Combine(root, "current-version"), "3.5.2\r\n");
        Check("hex launch: override beats cached process and install",
            Hex.ResolveLauncher(configured, cached, root, shortcut) == configured, null);
        Check("hex launch: cached process beats install if override is missing",
            Hex.ResolveLauncher(missing, cached, root, shortcut) == cached, null);
        Check("hex launch: falls back to current-version if both higher paths are missing",
            Hex.ResolveLauncher(missing, missing, root, shortcut) == version, null);
        Check("hex launch: Start menu bin target beats current-version",
            Hex.ResolveLauncher(null, null, root, delegate { return bin; }) == bin, null);

        File.WriteAllText(marker, "3.5.3");
        Check("hex launch: versioned shortcut covers a missing active version",
            Hex.ResolveLauncher(null, null, root, delegate { return version; }) == version, null);
        Check("hex launch: bin fallback ignores a shortcut outside the install",
            Hex.ResolveLauncher(null, null, root, delegate { return configured; }) == bin, null);
    }

    static string WriteHexFixture(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content);
        return path;
    }
}
