// Grip - every face is Windows 11's own Segoe UI Variable (Segoe UI on Windows 10). Until round 5
// the popups and keyboards drew Inter from the fonts folder; H9 picked Segoe UI Variable from the
// round-5 mockup (12-06), so Grip now ships no font files. Fonts are cached per size: do not dispose.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;

static class Fonts
{
    static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();
    static readonly object gate = new object();

    // ---- the small text of Settings and the menus (12-05, after H9's first look at the GPU build).
    // Inter has no hinting, and Windows' own text drawing (GDI ClearType, which WinForms controls,
    // menus and TextRenderer use) makes it thin and uneven at 11-15 px: semibold reads as regular,
    // letters touch. Segoe UI Variable is Windows 11's UI face, drawn for exactly these sizes with
    // optical cuts (Small / Text / Display), and comes out crisp. So: Windows-drawn UI text = Segoe UI
    // Variable (Segoe UI on Windows 10). Round 5 moved the keyboards and popups onto it too (Art).
    static HashSet<string> installed;
    static bool Installed(string family)
    {
        if (installed == null)
        {
            installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { using (var all = new InstalledFontCollection()) foreach (var ff in all.Families) installed.Add(ff.Name); }
            catch (Exception fx) { Fault.Note("fonts list", fx); }
        }
        return installed.Contains(family);
    }

    /// The family for Windows-drawn UI text of that pixel size and weight (GDI lists a variable font's
    /// named instances as families, names cut to 31 characters), and the style to ask for.
    internal static string UiFamily(float px, int weight, out FontStyle style)
    {
        return UiFamily(px >= 20 ? 2 : px < 10.5f ? 0 : 1, weight, out style);
    }

    /// The same for an optical cut: 0 = Small, 1 = Text, 2 = Display.
    internal static string UiFamily(int cut, int weight, out FontStyle style)
    {
        style = weight >= 700 ? FontStyle.Bold : FontStyle.Regular;
        bool semi = weight >= 500 && weight < 700;
        string name = cut >= 2 ? (semi ? "Segoe UI Variable Display Semib" : "Segoe UI Variable Display")
                    : cut <= 0 ? (semi ? "Segoe UI Variable Small Semibol" : "Segoe UI Variable Small")
                    : (semi ? "Segoe UI Variable Text Semibold" : "Segoe UI Variable Text");
        if (Installed(name)) return name;
        return semi ? "Segoe UI Semibold" : "Segoe UI";
    }

    /// The optical cut for text designed at `logical` px (before the display's scale): Small under
    /// 13 (captions, hints: Windows 11's own Caption style), Text to 19, Display from 20. Chosen by the
    /// designed size, not the device's: the same line must not change cut between a 100 % and a 150 %
    /// monitor (12-05 type review: 12 px hints were drawn in Text, 14 px names turned Display at 150 %).
    internal static int CutFor(float logical) { return logical >= 20 ? 2 : logical < 13 ? 0 : 1; }

    /// UI text designed at `logical` px, drawn at scale s (whole device pixels, so layout and GDI
    /// agree on the size). Cached: do not dispose.
    public static Font UiScaled(float logical, int weight, float s)
    {
        float px = Math.Max(1f, (float)Math.Round(logical * s));
        int cut = CutFor(logical);
        lock (gate)
        {
            string key = "uis" + weight + "@" + px.ToString("0") + "c" + cut;
            Font f;
            if (cache.TryGetValue(key, out f)) return f;
            if (cache.Count > 160) cache.Clear();
            FontStyle style;
            string name = UiFamily(cut, weight, out style);
            try { f = new Font(name, px, style, GraphicsUnit.Pixel); }
            catch (ArgumentException) { f = new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel); }   // a family without that style
            cache[key] = f;
            return f;
        }
    }

    /// True when Windows 11's variable UI face is there (else Segoe UI stands in).
    public static bool UiVariable { get { lock (gate) return Installed("Segoe UI Variable Text"); } }

    /// UI text at px pixels (Settings rows, menu text drawn by hand). weight 400 / 500 / 600 / 700.
    /// Cached: do not dispose.
    public static Font Ui(float px, int weight)
    {
        px = Math.Max(1f, px);
        lock (gate)
        {
            string key = "ui" + weight + "@" + px.ToString("0.00");
            Font f;
            if (cache.TryGetValue(key, out f)) return f;
            if (cache.Count > 160) cache.Clear();
            FontStyle style;
            string name = UiFamily(px, weight, out style);
            try { f = new Font(name, px, style, GraphicsUnit.Pixel); }
            catch (ArgumentException) { f = new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel); }   // a family without that style
            cache[key] = f;
            return f;
        }
    }

    /// UI text in POINTS for WinForms controls and menus (so the form's DPI scaling keeps working).
    /// A new Font the caller owns. weight 400 / 500 / 600 / 700.
    public static Font UiPt(float pt, int weight)
    {
        lock (gate)
        {
            FontStyle style;
            string name = UiFamily(pt * 96f / 72f, weight, out style);
            return new Font(name, pt, style, GraphicsUnit.Point);
        }
    }

    /// The popups', cards' and keyboards' text (drawn with GDI+) at px pixels: Segoe UI Variable Text,
    /// or its Display cut for big text (display, or 20 px and up). weight: 400 / 500 / 600 / 700
    /// (500 and 600 are both Semibold: the font has no Medium).
    public static Font Art(float px, int weight, bool display)
    {
        px = Math.Max(1f, px);
        lock (gate)
        {
            string key = "art" + weight + (display ? "d@" : "@") + px.ToString("0.00");
            Font f;
            if (cache.TryGetValue(key, out f)) return f;
            if (cache.Count > 160) cache.Clear();          // sizes churn while resizing; finalizers free the dropped fonts
            FontStyle style;
            string name = UiFamily(display || px >= 20 ? 2 : 1, weight, out style);
            try { f = new Font(name, px, style, GraphicsUnit.Pixel); }
            catch (ArgumentException) { f = new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel); }   // a family without that style
            cache[key] = f;
            return f;
        }
    }
}
