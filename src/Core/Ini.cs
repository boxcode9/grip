// Grip - minimal ini reader plus a text-level writer that keeps comments and order.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

sealed class Ini
{
    readonly Dictionary<string, List<KeyValuePair<string, string>>> data =
        new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);

    public static Ini Parse(string text)
    {
        var ini = new Ini();
        string sec = "";
        foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
            string header = SectionName(line);
            if (header != null) { sec = header; continue; }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string k = line.Substring(0, eq).Trim();
            string v = StripComment(line.Substring(eq + 1)).Trim();
            ini.List(sec, true).Add(new KeyValuePair<string, string>(k, v));
        }
        return ini;
    }

    /// "[apps]  ; note" -> "apps"; null if the (trimmed) line isn't a section header.
    static string SectionName(string trimmed)
    {
        if (trimmed.Length < 2 || trimmed[0] != '[') return null;
        int close = trimmed.IndexOf(']');
        if (close < 1) return null;
        string rest = trimmed.Substring(close + 1).Trim();
        if (rest.Length > 0 && rest[0] != ';' && rest[0] != '#') return null;
        return trimmed.Substring(1, close - 1).Trim();
    }

    /// "value   ; comment" -> "value". A ';' only starts a comment after whitespace.
    static string StripComment(string v)
    {
        for (int i = 1; i < v.Length; i++)
            if ((v[i] == ';' || v[i] == '#') && char.IsWhiteSpace(v[i - 1])) return v.Substring(0, i);
        return v;
    }

    List<KeyValuePair<string, string>> List(string sec, bool create)
    {
        List<KeyValuePair<string, string>> l;
        if (!data.TryGetValue(sec, out l) && create) { l = new List<KeyValuePair<string, string>>(); data[sec] = l; }
        return l;
    }

    public string Get(string sec, string key, string dflt)
    {
        var l = List(sec, false);
        if (l != null)
            for (int i = l.Count - 1; i >= 0; i--)
                if (string.Equals(l[i].Key, key, StringComparison.OrdinalIgnoreCase)) return l[i].Value;
        return dflt;
    }

    public bool GetBool(string sec, string key, bool dflt)
    {
        string v = Get(sec, key, null);
        if (v == null) return dflt;
        v = v.ToLowerInvariant();
        if (v == "on" || v == "true" || v == "yes" || v == "1") return true;
        if (v == "off" || v == "false" || v == "no" || v == "0") return false;
        return dflt;
    }

    public int GetInt(string sec, string key, int dflt, int min, int max)
    {
        int n;
        if (!int.TryParse(Get(sec, key, ""), out n)) return dflt;
        return Math.Max(min, Math.Min(max, n));
    }

    public List<KeyValuePair<string, string>> Section(string sec)
    {
        var l = List(sec, false);
        return l ?? new List<KeyValuePair<string, string>>();
    }

    // ------------------------------------------------------------------ writing
    /// Replace (or add) one key in one section; value null removes it. Everything else is kept.
    public static string SetInText(string text, string sec, string key, string value)
    {
        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = new List<string>(text.Replace("\r\n", "\n").Split('\n'));
        if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
        string newLine = value == null ? null : key + " = " + value;

        int head = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            string name = SectionName(lines[i].Trim());
            if (name != null && string.Equals(name, sec, StringComparison.OrdinalIgnoreCase)) { head = i; break; }
        }
        if (head < 0)
        {
            if (newLine == null) return text;
            if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add("");
            lines.Add("[" + sec + "]");
            lines.Add(newLine);
            return string.Join(nl, lines.ToArray()) + nl;
        }

        // Matching key lines (all of them: duplicates must not survive) and the last key line.
        var matches = new List<int>();
        int lastKey = head;
        for (int i = head + 1; i < lines.Count; i++)
        {
            string t = lines[i].Trim();
            if (SectionName(t) != null) break;
            if (t.Length == 0 || t[0] == ';' || t[0] == '#') continue;
            int eq = t.IndexOf('=');
            if (eq <= 0) continue;
            lastKey = i;
            if (string.Equals(t.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase)) matches.Add(i);
        }
        if (matches.Count > 0)
        {
            string comment = CommentOf(lines[matches[0]]);
            for (int j = matches.Count - 1; j >= 1; j--) lines.RemoveAt(matches[j]);   // drop duplicates
            if (newLine == null) lines.RemoveAt(matches[0]);
            else lines[matches[0]] = comment.Length == 0 ? newLine : newLine.PadRight(33) + " " + comment;   // keep the line's note
        }
        else if (newLine != null)
        {
            lines.Insert(lastKey + 1, newLine);   // after the last key, never under a trailing comment
        }
        return string.Join(nl, lines.ToArray()) + nl;
    }

    /// True if the text has a [sec] header (even an empty section).
    public static bool HasSection(string text, string sec)
    {
        foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            string name = SectionName(raw.Trim());
            if (name != null && string.Equals(name, sec, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// "key = value   ; note" -> "; note" (same rule as StripComment); "" if none.
    static string CommentOf(string line)
    {
        int eq = line.IndexOf('=');
        if (eq < 0) return "";
        for (int i = eq + 2; i < line.Length; i++)
            if ((line[i] == ';' || line[i] == '#') && char.IsWhiteSpace(line[i - 1])) return line.Substring(i).TrimEnd();
        return "";
    }

    static readonly object fileLock = new object();   // the UI and audio threads both write the ini

    public static void SetInFile(string path, string sec, string key, string value)
    {
        lock (fileLock)
        {
            string text = File.Exists(path) ? File.ReadAllText(path) : "";
            WriteFile(path, SetInText(text, sec, key, value));
        }
    }

    /// Atomic replace: write a temp file, then swap it in.
    public static void WriteFile(string path, string text)
    {
        lock (fileLock)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
    }
}
