// Grip - an app's name the way H9 reads it (#6, 12-06: "just name the program, .exe not needed"):
// the exe's own description from its version info ("Claude", "Google Chrome"), else the file name
// without ".exe", capitalized ("notepad.exe" -> "Notepad"). Shown in the hover card, the left-click
// card, the tray and popups. grip.ini keeps the exe names: that's how the presets match.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

static class AppNames
{
    const int MaxLen = 24;
    static readonly Dictionary<string, string> cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// UI thread. path = the full exe path if known (version info), else just a name.
    public static string For(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        string n;
        lock (cache) if (cache.TryGetValue(path, out n)) return n;
        n = null;
        try
        {
            if (Path.IsPathRooted(path) && File.Exists(path))
            {
                var v = FileVersionInfo.GetVersionInfo(path);
                n = Pick(v.FileDescription) ?? Pick(v.ProductName);
            }
        }
        catch (Exception) { n = null; }       // no access, odd file: the file name will do
        if (n == null) n = FromExe(Path.GetFileName(path));
        lock (cache) { if (cache.Count > 500) cache.Clear(); cache[path] = n; }
        return n;
    }

    /// "notepad.exe" -> "Notepad", "LosslessScaling.exe" -> "LosslessScaling". Never empty for a name.
    public static string FromExe(string exe)
    {
        if (string.IsNullOrEmpty(exe)) return "";
        string s = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe.Substring(0, exe.Length - 4) : exe;
        if (s.Length == 0) return exe;
        return char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    /// A version-info string fit to show: marks stripped, not too long, not a generic OS label.
    internal static string Pick(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var sb = new StringBuilder();
        foreach (char c in s) if (c != '®' && c != '™' && c != '©' && !char.IsControl(c)) sb.Append(c);
        string t = sb.ToString().Trim();
        while (t.Contains("  ")) t = t.Replace("  ", " ");
        if (t.Length == 0 || t.Length > MaxLen) return null;
        if (t.IndexOf("Operating System", StringComparison.OrdinalIgnoreCase) >= 0) return null;
        return t;
    }
}
