// Octo - the mode each app without a preset was last on (#8, 12-06: "make sure any programs not
// saved with the preset remember which mode it was last on"). A flip in such an app is kept and comes
// back the next time it is in front, across restarts. Apps with a preset ([apps] in octo.ini) keep
// following it; a flip there stays "for now" as before.
// Stored in kept-modes.txt next to log.txt, not in octo.ini: the presets stay H9's own, and writing
// octo.ini reloads every setting. One line per app: exe, mode, the name shown (tab separated).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

sealed class KeptModes
{
    public const string FileName = "kept-modes.txt";
    public const int Max = 200;                 // oldest dropped first
    const string Header = "octo-kept-v1";

    readonly string path;                       // null = in memory only (self-test)
    readonly List<string> order = new List<string>();
    readonly Dictionary<string, string> modes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    bool frozen;                                // the file couldn't be read: never overwrite it

    public KeptModes(string path)
    {
        this.path = path;
        if (path == null) return;
        string text = null;
        for (int i = 0; i < 4 && text == null; i++)
        {
            try { if (!File.Exists(path)) return; text = File.ReadAllText(path, Encoding.UTF8); }
            catch (IOException ex) { if (i == 3) Log.Write("buttons", "can't read " + FileName + ": " + ex.Message); else System.Threading.Thread.Sleep(60); }
            catch (UnauthorizedAccessException ex) { Log.Write("buttons", "can't read " + FileName + ": " + ex.Message); break; }
        }
        // (review 12-06) locked by a scanner or backup: keep it, save nothing this run; not ours (another
        // header): set it aside as .bad, so the next save can't wipe what was in it
        if (text == null) { frozen = true; return; }
        if (!Parse(text) && text.Trim().Length > 0)
        {
            try { File.Copy(path, path + ".bad", true); Log.Write("buttons", FileName + " not understood: kept as " + FileName + ".bad"); }
            catch (Exception ex) { frozen = true; Log.Write("buttons", "can't keep " + FileName + ".bad (" + ex.Message + "): not saving this run"); }
        }
    }

    /// The kept mode for an exe name, or null.
    public string Get(string app)
    {
        string m;
        return app != null && modes.TryGetValue(app, out m) ? m : null;
    }

    /// The name shown for a kept app (what was on screen when it was kept), else the exe's own.
    public string NameOf(string app)
    {
        string n;
        return app != null && names.TryGetValue(app, out n) && n.Length > 0 ? n : AppNames.FromExe(app);
    }

    public int Count { get { return order.Count; } }

    /// Kept apps, the most recent first.
    public string[] Apps
    {
        get
        {
            var a = order.ToArray();
            Array.Reverse(a);
            return a;
        }
    }

    /// Keep a mode for an app (mode null = forget it). Saved at once.
    public void Set(string app, string mode, string shown)
    {
        if (string.IsNullOrEmpty(app) || app.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0) return;
        int i = IndexOf(app);
        if (i >= 0) order.RemoveAt(i);
        if (mode == null)
        {
            if (i < 0) return;
            modes.Remove(app);
            names.Remove(app);
        }
        else
        {
            if (mode.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0) return;
            order.Add(app);
            modes[app] = mode;
            names[app] = Clean(shown);
            while (order.Count > Max) { modes.Remove(order[0]); names.Remove(order[0]); order.RemoveAt(0); }
        }
        Save();
    }

    int IndexOf(string app)
    {
        for (int i = 0; i < order.Count; i++) if (string.Equals(order[i], app, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    static string Clean(string s)
    {
        if (s == null) return "";
        var sb = new StringBuilder();
        foreach (char c in s) if (!char.IsControl(c)) sb.Append(c);
        return sb.ToString().Trim();
    }

    internal string Text()
    {
        var sb = new StringBuilder(Header).Append('\n');
        foreach (string a in order) sb.Append(a).Append('\t').Append(modes[a]).Append('\t').Append(names[a]).Append('\n');
        return sb.ToString();
    }

    /// false: not a kept-modes file (nothing read).
    internal bool Parse(string text)
    {
        string[] lines = (text ?? "").Replace("\r", "").Split('\n');
        if (lines.Length == 0 || lines[0].Trim() != Header) return false;
        for (int i = 1; i < lines.Length; i++)
        {
            string[] p = lines[i].Split('\t');
            if (p.Length < 2 || p[0].Trim().Length == 0 || p[1].Trim().Length == 0) continue;
            string app = p[0].Trim();
            if (IndexOf(app) >= 0) order.RemoveAt(IndexOf(app));
            order.Add(app);
            modes[app] = p[1].Trim();
            names[app] = p.Length > 2 ? Clean(p[2]) : "";
        }
        while (order.Count > Max) { modes.Remove(order[0]); names.Remove(order[0]); order.RemoveAt(0); }
        return true;
    }

    void Save()
    {
        if (path == null || frozen) return;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, Text(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        catch (Exception ex) { Log.Write("buttons", "can't save " + FileName + ": " + ex.Message); }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (IOException fx) { Fault.Note("kept modes temp file", fx); }
            catch (UnauthorizedAccessException fx) { Fault.Note("kept modes temp file", fx); }
        }
    }
}
