// Grip - casing for the words on screen (12-06, H9 #3: "where all words should start with Uppercase,
// do them uppercase"). Labels, rows, groups and menu items get Apple-style Title Case: every word
// capitalized except short joining words in the middle ("Pause in Fullscreen Apps"). Hints and other
// sentences start with a capital. Words that are names or code keep their own spelling: anything with
// a dot (grip.ini, .exe), a digit, or a capital letter already inside it (QWERTY, Ctrl+Alt+S, iPhone).
using System;
using System.Text;

static class UiText
{
    static readonly string[] Minor = { "a", "an", "and", "as", "at", "but", "by", "for", "in", "nor", "of", "on", "or", "per", "the", "to", "vs", "via", "with" };

    public static string Title(string s)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        string[] words = s.Split(' ');
        int first = -1, last = -1;
        for (int i = 0; i < words.Length; i++) if (words[i].Length > 0) { if (first < 0) first = i; last = i; }
        var sb = new StringBuilder(s.Length);
        bool afterBreak = false;
        for (int i = 0; i < words.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            string w = words[i];
            bool edge = i == first || i == last || afterBreak;
            sb.Append(Word(w, edge));
            // after ":" or "-" a new phrase starts ("Dictation: Forward")
            if (w.Length > 0) afterBreak = w.EndsWith(":") || w == "-" || w == "·" || w == "–";
        }
        return sb.ToString();
    }

    static string Word(string w, bool edge)
    {
        if (w.Length == 0 || !Plain(w)) return w;
        int start = 0;
        while (start < w.Length && !char.IsLetter(w[start])) start++;     // "(normal" -> "(Normal"
        if (start >= w.Length) return w;
        string core = w.Substring(start).TrimEnd(',', ')', ':', '.', ';', '?', '!');
        if (!edge && Array.IndexOf(Minor, core.ToLowerInvariant()) >= 0) return w;
        var c = w.ToCharArray();
        c[start] = char.ToUpperInvariant(c[start]);
        for (int i = start + 1; i < c.Length - 1; i++)
            if ((c[i] == '-' || c[i] == '/') && char.IsLetter(c[i + 1])) c[i + 1] = char.ToUpperInvariant(c[i + 1]);   // Pass-Through, On/Off
        return new string(c);
    }

    /// A word we may recase: no dot, digit or "=" in it, and no capital after its first letter.
    static bool Plain(string w)
    {
        bool seenLetter = false;
        foreach (char ch in w)
        {
            if (ch == '.' || ch == '=' || ch == '\\' || ch == '_' || char.IsDigit(ch)) return false;
            if (char.IsLetter(ch))
            {
                if (seenLetter && char.IsUpper(ch)) return false;
                seenLetter = true;
            }
        }
        return seenLetter;
    }

    /// A sentence (hint, description): its first letter a capital, the rest untouched.
    public static string Sentence(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsLetter(s[i]))
            {
                if (!char.IsLower(s[i])) return s;
                // a word that is code keeps its spelling ("grip.ini ...", "exe name")
                int end = s.IndexOf(' ', i);
                string word = end < 0 ? s.Substring(i) : s.Substring(i, end - i);
                if (word.IndexOf('.') >= 0) return s;
                return s.Substring(0, i) + char.ToUpperInvariant(s[i]) + s.Substring(i + 1);
            }
            if (char.IsDigit(s[i])) return s;
        }
        return s;
    }
}
