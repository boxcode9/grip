// Octo - every menu's look, Apple-style (macOS Tahoe "Liquid Glass" menus, dark): a floating glass
// panel (the screen behind it, blurred, bent at the curved rim, tinted by Glass.Level, lit by a
// specular rim), a large continuous-corner shape, Segoe UI Variable text, 24 px rows, an Apple-blue selection
// that is concentric with the panel's corners, a drawn check mark, quiet section headers, shortcut
// hints in grey on the right, thin inset separators and a deep, soft shadow.
// Window shape: a menu is a real popup window. DWM can only round it to a fixed 8 px (and only then
// draws its own shadow), so the window gets an exact region instead: the pixels the shape fully
// covers. The shadow is a separate click-through layered window just under the menu (the legacy
// CS_DROPSHADOW is a hard 5 px offset and DWM's shadow only exists with DWM's rounding); it also
// carries the glass's partly covered corner pixels with their real alpha, so the live screen shows
// through them (smooth corners at any radius, no halo from the snapshot, even over video).
// Glass: the screen behind the menu tree is snapshotted once per open, just before the root shows:
// only the area the tree can reach (the root plus its submenus on the side they open, plus the
// blur's reach), on the menu's own monitor at that monitor's scale. A submenu that opens outside
// it gets its own small snapshot. Glass.Solid takes no snapshot at all. The panel follows
// Glass.Level (blur and tint); behind the rows the backdrop is kept frosted and dim enough for white
// text (a contrast floor where text sits, not over the lensing rim).
// Submenus open on the side that fits on the SAME monitor as the menu they hang off (never onto the
// next display), continue the way their parent opened, and are kept inside that monitor's work area.
// Program.BuildMenu() builds the items as before; Decorate() then adds the icons/styles by item
// text, so every action and click handler stays exactly where it was.
// Settings pop-ups (MarkSettings) share the look but stay words only: no tray icons, a tick column,
// text at the Settings window's own size and scale.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class TrayMenu
{
    public const string ModeTag = "octo:mode:";              // + the mode's ini name: a mode item (icon by mode)
    public const string HeaderTag = "octo:header";      // BuildMenu tags section headers / explanation lines with this
    const string StatusTag = "octo:status";

    // ------------------------------------------------------------------ geometry (logical px, x the strip's scale)
    /// Corner radius of the menu panel (continuous corners), and the inset of the rows from its edge.
    /// The selection is concentric: its radius is Radius - Inset.
    internal const float Radius = 14, Inset = 5, RowPadY = 2, SeparatorH = 11, SeparatorInset = 12;
    internal static float SelectionRadius { get { return Radius - Inset; } }

    static Font menuFont;
    /// One menu font for every menu (points, so the same object serves every DPI); never disposed.
    static Font MenuFont { get { return menuFont ?? (menuFont = Fonts.UiPt(10f, 400)); } }

    static readonly ConditionalWeakTable<ToolStrip, object> settingsMenus = new ConditionalWeakTable<ToolStrip, object>();

    /// Flags m as a Settings pop-up (pop-up button, combo list, text-field menu) drawn at scale s:
    /// Decorate then gives it no icons and no icon column (just the tick column), whatever its words.
    public static void MarkSettings(ToolStrip m, float s)
    {
        settingsMenus.Remove(m);
        settingsMenus.Add(m, (object)Math.Max(0.5f, s));
    }

    public static bool IsSettings(ToolStrip t) { object o; return t != null && settingsMenus.TryGetValue(t, out o); }

    /// The scale a strip is laid out and drawn at: a Settings pop-up's own, else its screen's.
    internal static float ScaleOf(ToolStrip t)
    {
        object o;
        if (t != null && settingsMenus.TryGetValue(t, out o)) return (float)o;
        if (PreviewScale > 0) return PreviewScale;
        return t == null ? 1f : t.DeviceDpi / 96f;
    }

    /// --render: a stand-in screen and where each (never shown) menu sits on it.
    public static GlassSource PreviewGlass;
    public static Func<ToolStrip, Rectangle> PreviewRect;
    public static ToolStripItem PreviewHot;              // --render: draw this item as hovered
    /// --render: draw as if Windows transparency were off (Glass.Solid), and tray menus at this scale (0 = the screen's).
    internal static bool PreviewSolid;
    internal static float PreviewScale;

    static GlassSource glass;                            // the screen behind the open menu tree (its reach)
    static readonly Dictionary<ToolStrip, GlassSource> extra = new Dictionary<ToolStrip, GlassSource>();   // submenus outside it
    static readonly Dictionary<ToolStrip, KeyValuePair<Rectangle, Bitmap>> under = new Dictionary<ToolStrip, KeyValuePair<Rectangle, Bitmap>>();
    static bool glassHooked;

    /// Once, when the menu is created: renderer, colours, font, spacing, glass, shape, shadow.
    public static void Apply(ContextMenuStrip m)
    {
        m.Renderer = new OctoMenuRenderer();
        m.BackColor = Theme.Mac.MenuTint;
        m.ForeColor = Theme.Mac.Label;
        m.Font = MenuFont;                                // points, so it follows the screen's DPI (shared, never disposed)
        m.ShowImageMargin = true;
        m.ShowCheckMargin = false;
        m.DropShadowEnabled = false;                      // our own shadow window instead (see the top of the file)
        Hook(m);
        m.Opening += delegate { Decorate(m); StartEarly(m); };   // menus built once (Settings pop-ups) get the full look too
        m.Opened += delegate { KeepRootOnScreen(m); if (NeedsScroll(m)) TintScrollButtons(m); };
        m.Closed += delegate { Release(); DropEarly(); };
        if (!glassHooked)
        {
            glassHooked = true;
            Glass.Changed += delegate
            {
                // the glass setting changed while a menu is open: rebuild its chrome on the next paint
                foreach (var t in new List<ToolStrip>(chrome.Keys))
                    if (!t.IsDisposed && t.IsHandleCreated && t.Visible) t.Invalidate();
            };
        }
    }

    /// Window shape + shadow for a menu window (root or submenu).
    static void Hook(ToolStripDropDown d)
    {
        d.HandleCreated += delegate { Round(d); };
        // raised while the window is still hidden (WM_SHOWWINDOW), before the shadow window's handler
        // below: place it, shape it, snapshot what is behind it, build its glass
        d.VisibleChanged += delegate { if (d.Visible) BeforeShow(d); };
        d.SizeChanged += delegate { if (d.Visible) ApplyShape(d); };   // hidden: shaped once, just before it shows
        MenuMotion.Attach(d);                         // before the shadow: it shows with the menu's opacity
        MenuShadow.Attach(d);
    }

    /// What the renderer draws in the left columns of a row: a tick column, then an icon column.
    sealed class Art
    {
        public string Glyph;                 // Fluent icon, or null
        public Color Dot = Color.Empty;      // status dot instead of an icon
    }

    static readonly ConditionalWeakTable<ToolStripItem, Art> arts = new ConditionalWeakTable<ToolStripItem, Art>();
    static readonly ConditionalWeakTable<ToolStripItem, object> hooked = new ConditionalWeakTable<ToolStripItem, object>();
    static readonly ConditionalWeakTable<ToolStrip, object> stripIcons = new ConditionalWeakTable<ToolStrip, object>();

    internal static string GlyphOf(ToolStripItem it, out Color dot)
    {
        Art a;
        dot = Color.Empty;
        if (!arts.TryGetValue(it, out a)) return null;
        dot = a.Dot;
        return a.Glyph;
    }

    /// True when the strip's rows have icons (then ticks get their own column left of them).
    internal static bool HasIcons(ToolStrip t) { object o; return t != null && stripIcons.TryGetValue(t, out o); }

    /// Tick and icon columns (logical px at 96 dpi; scaled by the strip's DPI).
    internal const float TickX = 8, TickW = 16, IconW = 16, IconGap = -2;   // WinForms adds its own gap after the margin

    /// 12-06 (#10): WinForms' own room around a tray row's text and the submenu arrow (logical px; its
    /// defaults are text 8 left / 9 right, arrow 10 wide plus 8). The arrow is drawn by the renderer
    /// at a fixed place from the edge, so its column only has to keep the text clear of it.
    internal const float TextPadL = 7, TextPadR = 4, ArrowPadR = 2, ArrowW = 7;

    static FieldInfo textPadField, arrowPadField, arrowSizeField;
    static bool metricsTried;

    /// Tighter text and arrow room for a tray menu (never a Settings pop-up). Private fields of
    /// ToolStripDropDownMenu (.NET Framework names); if they are not there the stock room stays.
    internal static void Tighten(ToolStrip strip, float s)
    {
        var m = strip as ToolStripDropDownMenu;
        if (m == null || IsSettings(m)) return;
        try
        {
            if (!metricsTried)
            {
                metricsTried = true;
                const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
                var t = typeof(ToolStripDropDownMenu);
                textPadField = t.GetField("scaledTextPadding", F);
                arrowPadField = t.GetField("scaledArrowPadding", F);
                arrowSizeField = t.GetField("scaledArrowSize", F);
                if (textPadField == null || textPadField.FieldType != typeof(Padding) || arrowPadField == null || arrowPadField.FieldType != typeof(Padding)
                    || arrowSizeField == null || arrowSizeField.FieldType != typeof(int)) textPadField = arrowPadField = arrowSizeField = null;
            }
            if (textPadField == null) return;
            var tp = (Padding)textPadField.GetValue(m);
            var tw = new Padding((int)Math.Round(TextPadL * s), tp.Top, (int)Math.Round(TextPadR * s), tp.Bottom);
            if (tp != tw) textPadField.SetValue(m, tw);
            var ap = (Padding)arrowPadField.GetValue(m);
            var aw = new Padding(ap.Left, ap.Top, (int)Math.Round(ArrowPadR * s), ap.Bottom);
            if (ap != aw) arrowPadField.SetValue(m, aw);
            int asz = (int)Math.Round(ArrowW * s);
            if ((int)arrowSizeField.GetValue(m) != asz) arrowSizeField.SetValue(m, asz);
        }
        catch (Exception ex) { textPadField = null; Log.Write("app", "menu metrics: " + ex.Message); }
    }

    /// After every BuildMenu() (and on every open): icons by item text, header / status styling,
    /// spacing, submenu placement. Safe to call again on the same items.
    public static void Decorate(ToolStrip strip)
    {
        // one layout at the end instead of one per property set (it was ~20 ms per open)
        strip.SuspendLayout();
        try { DecorateCore(strip); }
        finally { strip.ResumeLayout(true); }
    }

    static void DecorateCore(ToolStrip strip)
    {
        bool plain = IsSettings(strip);                 // Settings pop-up: words only, tick column only
        float s = ScaleOf(strip);
        Tighten(strip, s);
        int px = Math.Max(12, (int)Math.Round(IconW * s));
        bool icons = false;
        ToolStripItem prev = null;
        int pad = (int)Math.Round(RowPadY * s);
        var rowPad = new Padding(0, pad, (int)Math.Round(2 * s), pad);
        foreach (ToolStripItem item in strip.Items)
        {
            if (item.Margin != Padding.Empty) item.Margin = Padding.Empty;
            if (item is ToolStripSeparator)
            {
                if (item.AutoSize) item.AutoSize = false;
                int sh = Math.Max(5, (int)Math.Round(SeparatorH * s));
                if (item.Height != sh) item.Height = sh;
                if (prev != null && IsHeader(prev)) item.Visible = false;   // macOS section headers have no rule under them
                prev = item;
                continue;
            }
            prev = item;
            var mi = item as ToolStripMenuItem;
            if (mi == null) continue;
            if (mi.Padding != rowPad) mi.Padding = rowPad;
            if (mi.HasDropDownItems)
            {
                // submenus get the same surface, renderer, glass, shape, shadow and icons, and open on the side that fits
                var dd = mi.DropDown;
                if (dd.BackColor != Theme.Mac.MenuTint) dd.BackColor = Theme.Mac.MenuTint;
                if (dd.ForeColor != Theme.Mac.Label) dd.ForeColor = Theme.Mac.Label;
                if (!ReferenceEquals(dd.Renderer, strip.Renderer)) dd.Renderer = strip.Renderer;
                if (dd.DropShadowEnabled) dd.DropShadowEnabled = false;
                if (PreviewScale > 0 && !plain && !ReferenceEquals(dd.Font, strip.Font)) dd.Font = strip.Font;
                var ddm = dd as ToolStripDropDownMenu;
                if (ddm != null)
                {
                    if (!ddm.ShowImageMargin) ddm.ShowImageMargin = true;
                    if (ddm.ShowCheckMargin) ddm.ShowCheckMargin = false;
                }
                object seen;
                if (!hooked.TryGetValue(mi, out seen))
                {
                    hooked.Add(mi, true);
                    Hook(dd);
                    var owner = mi;
                    mi.DropDownOpening += delegate { Decorate(owner.DropDown); Aim(owner); };
                    mi.DropDownOpened += delegate { KeepOnScreen(owner); if (NeedsScroll(owner.DropDown)) TintScrollButtons(owner.DropDown); };
                }
                Decorate(dd);
            }
            if (IsHeader(mi))
            {
                // quiet section header / explanation line: small, grey, semibold, no icon
                var hf = plain ? Fonts.Ui(11 * s, 600) : HeaderFont;
                if (!hf.Equals(mi.Font)) mi.Font = hf;
                continue;
            }
            if (plain)
            {
                arts.Remove(mi);                            // a preset called "Settings | settings" is not the Settings item
                continue;
            }
            string text = mi.Text ?? "";
            char first = text.Length > 0 ? text[0] : ' ';
            Art art = null;
            if (first == '✓' || first == '✗' || first == '…' || first == '◐')
            {
                // status line "✓  Web UI  ·  4 ms": the mark becomes a coloured dot (◐ = some up, some down)
                mi.Tag = StatusTag;
                mi.Text = text.Substring(1).TrimStart();
                art = new Art { Dot = first == '✓' ? Theme.Mac.Green : first == '✗' ? Theme.Mac.Red : first == '◐' ? Theme.Mac.Orange : Theme.Mac.Label3 };
            }
            else
            {
                if (first == '⚠') { mi.Text = text.Substring(1).TrimStart(); }   // the warning icon replaces the ⚠ character
                string glyph = first == '⚠' ? Theme.IcoWarning : GlyphFor(mi.Text, mi.Tag as string);
                if (glyph != null) art = new Art { Glyph = glyph };
            }
            if (art == null)
            {
                Art had;
                if (arts.TryGetValue(mi, out had)) art = had;               // decorated before: keep its icon
            }
            else
            {
                arts.Remove(mi);
                arts.Add(mi, art);
            }
            if (art != null) icons = true;
        }
        // the panel's inset: the first and last rows sit Inset from the top and bottom edges, so the
        // selection on them is concentric with the corners (the drop-down's own padding is fixed at 2)
        ToolStripItem firstRow = null, lastRow = null;
        foreach (ToolStripItem item in strip.Items)
        {
            if (!item.Available) continue;
            if (firstRow == null) firstRow = item;
            lastRow = item;
        }
        int inset = (int)Math.Round(Inset * s);
        if (firstRow != null)
        {
            var m0 = firstRow.Margin;
            var n0 = new Padding(m0.Left, Math.Max(0, inset - strip.Padding.Top), m0.Right, m0.Bottom);
            if (m0 != n0) firstRow.Margin = n0;
            var m1 = lastRow.Margin;
            var n1 = new Padding(m1.Left, m1.Top, m1.Right, Math.Max(0, inset - strip.Padding.Bottom));
            if (m1 != n1) lastRow.Margin = n1;
        }
        // the left margin: a tick column, plus an icon column when any row has an icon. WinForms sizes
        // the margin from the rows' images, so each row carries a blank spacer that wide.
        stripIcons.Remove(strip);
        if (icons) stripIcons.Add(strip, true);
        int w = (int)Math.Round((TickW + (icons ? IconW + IconGap : 2)) * s);
        if (strip.ImageScalingSize != new Size(w, px)) strip.ImageScalingSize = new Size(w, px);
        var spacer = Spacer(w, px);
        foreach (ToolStripItem item in strip.Items)
        {
            var mi = item as ToolStripMenuItem;
            if (mi == null) continue;
            if (mi.ImageScaling != ToolStripItemImageScaling.None) mi.ImageScaling = ToolStripItemImageScaling.None;
            if (!ReferenceEquals(mi.Image, spacer)) mi.Image = spacer;
        }
        // the scroll arrows exist only on a menu taller than its screen (asking for them makes them):
        // tinted when it opens (Opened), or here if they are already there
        if (NeedsScroll(strip)) TintScrollButtons(strip);
    }

    static PropertyInfo needsScrollProp;

    /// True when a drop-down shows scroll arrows (too tall for its screen).
    static bool NeedsScroll(ToolStrip strip)
    {
        var m = strip as ToolStripDropDownMenu;
        if (m == null) return false;
        try
        {
            if (needsScrollProp == null) needsScrollProp = typeof(ToolStripDropDownMenu).GetProperty("RequiresScrollButtons", BindingFlags.NonPublic | BindingFlags.Instance);
            return needsScrollProp != null && (bool)needsScrollProp.GetValue(m, null);
        }
        catch (Exception) { return false; }
    }

    // ------------------------------------------------------------------ scroll arrows of a too-tall menu
    // WinForms puts stock black-arrow buttons at the top and bottom of a menu taller than the screen
    // (ToolStripDropDownMenu.UpScrollButton / DownScrollButton, internal). Make them see-through (the
    // glass shows through) with a grey chevron. Reflection; if it ever stops working the stock arrows stay.
    static PropertyInfo upProp, downProp;
    static bool scrollLooked;
    static readonly Dictionary<int, Bitmap> chevrons = new Dictionary<int, Bitmap>();

    internal static void TintScrollButtons(ToolStrip strip)
    {
        var m = strip as ToolStripDropDownMenu;
        if (m == null) return;
        try
        {
            if (!scrollLooked)
            {
                scrollLooked = true;
                var bf = BindingFlags.NonPublic | BindingFlags.Instance;
                upProp = typeof(ToolStripDropDownMenu).GetProperty("UpScrollButton", bf);
                downProp = typeof(ToolStripDropDownMenu).GetProperty("DownScrollButton", bf);
            }
            float s = ScaleOf(m);
            TintScroll(upProp, m, true, s);
            TintScroll(downProp, m, false, s);
        }
        catch (Exception ex) { Log.Write("app", "menu scroll arrows: " + ex.Message); }
    }

    static void TintScroll(PropertyInfo p, ToolStripDropDownMenu m, bool up, float s)
    {
        if (p == null) return;
        var host = p.GetValue(m, null) as ToolStripControlHost;
        var c = host != null ? host.Control : null;
        if (c == null) return;
        if (c.BackColor != Color.Transparent) c.BackColor = Color.Transparent;     // the menu's glass shows through
        var lab = c as Label;
        if (lab == null) return;
        var img = ScrollChevron(up, s);
        if (!ReferenceEquals(lab.Image, img)) { lab.Image = img; lab.ImageAlign = ContentAlignment.MiddleCenter; }
    }

    /// A grey (secondaryLabel) chevron, up or down, for the scroll buttons. Cached per size.
    internal static Bitmap ScrollChevron(bool up, float s)
    {
        int key = (up ? 1 : 0) | ((int)Math.Round(s * 100) << 1);
        Bitmap b;
        if (chevrons.TryGetValue(key, out b)) return b;
        int w = Math.Max(10, (int)Math.Round(16 * s)), h = Math.Max(6, (int)Math.Round(10 * s));
        b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b))
        {
            Theme.Smooth(g);
            MacUi.Chevron(g, new PointF(w / 2f, h / 2f), 3.8f * s, up ? -90 : 90, Theme.Mac.Label2, 1.6f * s);
        }
        chevrons[key] = b;
        return b;
    }

    static readonly Dictionary<long, Bitmap> spacers = new Dictionary<long, Bitmap>();

    static Bitmap Spacer(int w, int h)
    {
        long key = ((long)w << 32) | (uint)h;
        Bitmap b;
        if (!spacers.TryGetValue(key, out b)) spacers[key] = b = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppArgb);
        return b;
    }

    static Font headerFont, previewFont, previewHeader;
    static float previewFontS;
    static Font HeaderFont
    {
        get
        {
            if (PreviewScale > 0) { PreviewFonts(); return previewHeader; }
            return headerFont ?? (headerFont = Fonts.UiPt(8.5f, 600));
        }
    }

    /// --render: the tray menu's fonts as they'd be on a screen at PreviewScale.
    internal static Font PreviewMenuFont { get { PreviewFonts(); return previewFont; } }

    static void PreviewFonts()
    {
        if (previewFont != null && previewFontS == PreviewScale) return;
        float k = PreviewScale > 0 ? PreviewScale : 1f;
        previewFont = Fonts.UiPt(10f * k, 400);
        previewHeader = Fonts.UiPt(8.5f * k, 600);
        previewFontS = PreviewScale;
    }

    internal static string GlyphFor(string text, string tag)
    {
        if (tag != null && tag.StartsWith(ModeTag, StringComparison.Ordinal))
        {
            string m = tag.Substring(ModeTag.Length).ToLowerInvariant();
            if (m.Contains("dict") || m.Contains("voice") || m.Contains("talk")) return Theme.IcoMic;
            if (m == "off") return Theme.IcoPause;
            return Theme.IcoMouse;
        }
        // round 4 labels (12-06): short, Title Case
        if (text == "Save") return Theme.IcoPin;
        if (text == "Undo Save") return Lg.IcoUndo;
        if (text == "Pad Mouse") return Theme.IcoGamepad;
        if (text == "Couch Mode") return Theme.IcoTv;
        if (text == "Keep Awake") return Theme.IcoSun;
        if (text == "Mute Mics") return Theme.IcoMicOff;
        if (text == "Buttons Paused") return Theme.IcoPause;
        if (text == "Edit Config") return Theme.IcoEdit;
        if (text == "Open Log") return Theme.IcoLog;
        if (text == "Mouse buttons") return Theme.IcoMouse;
        if (text == "Gamepad") return Theme.IcoGamepad;
        if (text == "More") return Theme.IcoMore;
        if (text.StartsWith("Use ")) return Theme.IcoMouse;
        if (text.StartsWith("Always in")) return Theme.IcoPin;
        if (text.StartsWith("Remove rule")) return Theme.IcoDelete;
        if (text.StartsWith("Pad mouse")) return Theme.IcoGamepad;
        if (text.StartsWith("On-screen keyboard")) return Theme.IcoKeyboard;
        if (text.StartsWith("Couch mode")) return Theme.IcoTv;
        if (text.StartsWith("Keep the PC awake")) return Theme.IcoSun;
        if (text.StartsWith("Mute all mics")) return Theme.IcoMicOff;
        if (text.StartsWith("⚠")) return Theme.IcoWarning;
        if (text.StartsWith("Pause side buttons")) return Theme.IcoPause;
        if (text.StartsWith("Left+Right")) return Theme.IcoMouse;
        if (text.StartsWith("Settings")) return Theme.IcoSettings;
        if (text.StartsWith("Edit settings")) return Theme.IcoEdit;
        if (text.StartsWith("Open log")) return Theme.IcoLog;
        if (text.StartsWith("Exit")) return Theme.IcoExit;
        return null;
    }

    public static bool IsHeader(ToolStripItem item) { return HeaderTag.Equals(item.Tag); }

    /// "Couch mode  (double-tap Guide)" -> "Couch mode" + the hint shown in grey on the right.
    public static void SplitHint(string text, out string main, out string hint)
    {
        main = text ?? "";
        hint = null;
        int i = main.IndexOf("  (", StringComparison.Ordinal);
        if (i <= 0 || !main.EndsWith(")")) return;
        hint = main.Substring(i + 3, main.Length - i - 4).Trim();
        main = main.Substring(0, i).TrimEnd();
    }

    // ------------------------------------------------------------------ submenu placement (same monitor only)
    /// Which side a submenu of size sub opens on, next to its parent menu, inside work (one monitor's
    /// work area). The parent's side is kept when it fits (a cascade keeps going one way); otherwise
    /// the side that fits; if neither fits, the roomier side.
    public static ToolStripDropDownDirection Side(Rectangle parent, Size sub, Rectangle work, bool preferLeft)
    {
        int roomRight = work.Right - parent.Right, roomLeft = parent.Left - work.Left;
        bool fitsRight = sub.Width <= roomRight, fitsLeft = sub.Width <= roomLeft;
        bool left;
        if (preferLeft) left = fitsLeft || (!fitsRight && roomLeft >= roomRight);
        else left = !fitsRight && (fitsLeft || roomLeft > roomRight);
        return left ? ToolStripDropDownDirection.Left : ToolStripDropDownDirection.Right;
    }

    /// Where an open submenu should be so it stays on its parent's monitor: flipped beside the parent
    /// if it ran off one side, then nudged inside the work area top/bottom.
    public static Rectangle Fit(Rectangle sub, Rectangle parent, Rectangle work)
    {
        var r = sub;
        if (r.Right > work.Right) r.X = parent.Left - r.Width;          // ran off the right: hang it on the left instead
        else if (r.Left < work.Left) r.X = parent.Right;                 // ran off the left: hang it on the right
        if (r.Right > work.Right) r.X = work.Right - r.Width;            // still too wide either way: just keep it inside
        if (r.Left < work.Left) r.X = work.Left;
        if (r.Bottom > work.Bottom) r.Y = work.Bottom - r.Height;
        if (r.Top < work.Top) r.Y = work.Top;
        return r;
    }

    static void Aim(ToolStripMenuItem mi)
    {
        try
        {
            var parent = mi.Owner as ToolStripDropDown;
            if (parent == null || !parent.Visible) return;
            var work = Screen.FromRectangle(parent.Bounds).WorkingArea;
            Size size = mi.DropDown.GetPreferredSize(Size.Empty);
            var up = parent.OwnerItem as ToolStripDropDownItem;
            var grand = up != null ? up.Owner as ToolStripDropDown : null;
            bool preferLeft = grand != null && grand.Visible && parent.Bounds.Left < grand.Bounds.Left;   // where it really opened
            mi.DropDownDirection = Side(parent.Bounds, size, work, preferLeft);
        }
        catch (Exception ex) { Log.Write("app", "menu side: " + ex.Message); }
    }

    static void KeepOnScreen(ToolStripMenuItem mi)
    {
        try
        {
            var dd = mi.DropDown;
            if (!dd.Visible) return;
            var f = SubTarget(mi);
            if (f.Location != dd.Location) dd.Location = f.Location;
        }
        catch (Exception ex) { Log.Write("app", "menu fit: " + ex.Message); }
    }

    /// Where mi's submenu belongs: its first row level with mi, on mi's monitor (see Fit).
    static Rectangle SubTarget(ToolStripMenuItem mi)
    {
        var parent = mi.Owner as ToolStripDropDown;
        var dd = mi.DropDown;
        var b = dd.Bounds;
        if (parent == null) return b;
        var work = Screen.FromRectangle(parent.Bounds).WorkingArea;
        b.Y = AlignedTop(parent.Bounds.Y + mi.Bounds.Y, dd);             // its first row level with the item it hangs off
        return Fit(b, parent.Bounds, work);
    }

    /// Top of a submenu whose first row lines up with the row it hangs off (at screen y itemTop),
    /// like macOS: the panel's inset sits above it.
    internal static int AlignedTop(int itemTop, ToolStrip sub)
    {
        foreach (ToolStripItem it in sub.Items)
            if (it.Available) return itemTop - it.Bounds.Y;
        return itemTop;
    }

    /// The monitor a menu belongs to: the one with the control it was opened from, else the pointer's.
    static Screen HomeScreen(ContextMenuStrip m)
    {
        try { if (m.SourceControl != null && m.SourceControl.IsHandleCreated) return Screen.FromControl(m.SourceControl); }
        catch (Exception fx) { Fault.Note("menu screen", fx); }
        return Screen.FromPoint(Cursor.Position);
    }

    /// WinForms pushes a menu opened near a monitor's edge onto the next display. Pull it back onto
    /// the home monitor: beside the pointer on the side that fits, inside the work area.
    static void KeepRootOnScreen(ContextMenuStrip m)
    {
        try
        {
            var r = RootTarget(m);
            if (r.Location != m.Location) m.Location = r.Location;
        }
        catch (Exception ex) { Log.Write("app", "menu place: " + ex.Message); }
    }

    /// Where a root menu belongs: on its home monitor (see KeepRootOnScreen).
    static Rectangle RootTarget(ToolStripDropDown d)
    {
        var b = d.Bounds;
        var m = d as ContextMenuStrip;
        if (m == null) return b;
        var home = HomeScreen(m);
        return RootFit(b, home.Bounds, home.WorkingArea, Cursor.Position);
    }

    /// A root menu at b, pulled back onto its home monitor (screen / work area) beside the pointer p.
    internal static Rectangle RootFit(Rectangle b, Rectangle screen, Rectangle work, Point p)
    {
        if (screen.Contains(b)) return b;                // overlapping the taskbar is how a tray menu opens: leave it
        var r = b;
        if (r.Right > work.Right) r.X = Math.Min(work.Right, p.X) - r.Width;
        if (r.Left < work.Left) r.X = work.Left;
        if (r.Bottom > work.Bottom) r.Y = Math.Min(work.Bottom, p.Y) - r.Height;
        if (r.Top < work.Top) r.Y = work.Top;
        if (r.Right > work.Right) r.X = work.Right - r.Width;
        return r;
    }

    // ------------------------------------------------------------------ glass
    /// Blur of the menu snapshot at scale k: Gaussian sigma in screen px BEFORE Glass.BlurScale (the
    /// snapshot applies it), so Glass.Level drives it, from a sharp lens (Clear) to frost (Tinted).
    internal static float SnapshotBlur(float k) { return k * WantBlur; }
    // round 7 (H9 12-06): the tray menu is as clear as the quick menu's beads - a quarter of the old
    // frost (it still follows Frost), hardly any tint, and its text kept readable by dimming only
    // where the screen behind is bright
    const float WantBlur = 5f;

    /// The panel's blur on screen at scale k (screen px): what the level gives.
    internal static float PanelBlur(float k) { return SnapshotBlur(k) * Glass.BlurScale; }

    /// The blur behind menu text at scale k (screen px): the panel's, but never under 8 px, so text
    /// behind a menu never competes with its own (Clear glass stays frosted behind the rows).
    internal static float TextBlur(float k) { return Math.Max(PanelBlur(k), TextFrost * k); }
    /// The least blur behind menu text (px at 100 %): enough that busy detail never fights the words.
    public const float TextFrost = 3f;
    /// The menu's tint as a share of the level's (round 7: clear).
    public const float ClearTint = 0.3f;

    /// Brightest the glass may be behind white menu text (sRGB 0..1; about 6:1 contrast or better),
    /// and the brightness of the tint colour (28,28,30).
    const float TextMaxLum = 0.36f, TintLum = 0.11f;

    /// The tint behind menu text over a backdrop of brightness lum (0..1): the level's tint, or more
    /// over bright screens (the contrast floor, only where text sits).
    internal static float TextTint(float lum)
    {
        return Math.Max(Glass.TintAlpha(lum), FloorTint(lum));
    }

    static float FloorTint(float l)
    {
        l = Math.Max(0, Math.Min(1, l));
        return l <= TextMaxLum ? 0 : Math.Min(0.97f, (l - TextMaxLum) / Math.Max(0.05f, l - TintLum));
    }

    /// The screen area to snapshot for a menu tree that can reach `reach` (screen px), blurred for
    /// scale k, kept inside clip (its monitor): the reach plus the blur's own (3 sigma). Empty = take
    /// none (solid glass). minDiv: stored at least 4x smaller when the blur is big (it hides detail).
    internal static Rectangle SnapshotArea(Rectangle reach, float k, Rectangle clip, bool solid, out int minDiv)
    {
        minDiv = 1;
        if (solid || reach.Width <= 0 || reach.Height <= 0) return Rectangle.Empty;
        float sigma = PanelBlur(k);
        if (sigma >= 6f) minDiv = 4;
        int m = BlurReach(k);
        var a = Rectangle.Intersect(Rectangle.Inflate(reach, m, m), clip);
        return a.Width > 0 && a.Height > 0 ? a : Rectangle.Empty;
    }

    /// How far (screen px) the panel's blur gathers from: 3 sigma.
    static int BlurReach(float k) { return (int)Math.Ceiling(3 * PanelBlur(k)) + 2; }

    /// The screen area a menu tree can cover when its root sits at r: the root, plus every submenu
    /// beside the row it hangs off, on the side it will open (Side) inside work (Fit), and theirs.
    internal static Rectangle Reach(ToolStrip strip, Rectangle r, Rectangle work)
    {
        return Reach(strip, r, work, false, 0);
    }

    static Rectangle Reach(ToolStrip strip, Rectangle r, Rectangle work, bool cameLeft, int depth)
    {
        var u = r;
        if (depth >= 4) return u;
        foreach (ToolStripItem it in strip.Items)
        {
            var mi = it as ToolStripMenuItem;
            if (mi == null || !mi.Available || !mi.Enabled || !mi.HasDropDownItems) continue;
            var dd = mi.DropDown;
            Size z = dd.Visible ? dd.Size : dd.GetPreferredSize(Size.Empty);
            bool left = Side(r, z, work, cameLeft) == ToolStripDropDownDirection.Left;
            var sub = new Rectangle(left ? r.Left - z.Width : r.Right, AlignedTop(r.Y + mi.Bounds.Y, dd), z.Width, z.Height);
            u = Rectangle.Union(u, Reach(dd, Fit(sub, r, work), work, left, depth + 1));
        }
        return u;
    }

    /// The monitors a window at r touches (their bounding box), else the nearest one's.
    static Rectangle MonitorsAround(Rectangle r)
    {
        var u = Rectangle.Empty;
        foreach (var scr in Screen.AllScreens)
            if (scr.Bounds.IntersectsWith(r)) u = u.IsEmpty ? scr.Bounds : Rectangle.Union(u, scr.Bounds);
        return u.IsEmpty ? Screen.FromRectangle(r).Bounds : u;
    }

    /// Diagnostics (--menutest, self-test): the last snapshot's screen area (empty = none taken), how
    /// long it took, the last chrome build (ms), and how many extra submenu snapshots were taken.
    internal static Rectangle LastSnapshotArea;
    internal static long LastSnapshotMs, LastChromeMs;
    internal static int ExtraSnapshots;
    static bool showing;                                 // inside BeforeShow (its shadow syncs right after)

    /// A menu window is about to show (still hidden, WM_SHOWWINDOW): put it where it belongs, shape it,
    /// snapshot what is behind it (a root: everything its tree can reach; a submenu: only what that
    /// missed) and build its glass, so the shadow window that shows next carries the glass's corners.
    static void BeforeShow(ToolStripDropDown d)
    {
        showing = true;
        try
        {
            var owner = d.OwnerItem as ToolStripMenuItem;
            bool root = owner == null;
            if (root) Release();                          // a new menu tree opens
            var t = root ? RootTarget(d) : SubTarget(owner);
            if (t.Location != d.Location) d.Location = t.Location;    // there before it shows: no jump
            ApplyShape(d);
            if (PreviewGlass == null) Shoot(d, d.Bounds, root);
            ChromeOf(d);
        }
        catch (Exception ex) { Log.Write("app", "menu show: " + ex.Message); }
        finally { showing = false; }
    }

    /// The snapshot behind a menu window about to show at t (screen px), at its own monitor's scale.
    static void Shoot(ToolStripDropDown d, Rectangle t, bool root)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        float k = UiScale.DpiAt(new Point(t.X + t.Width / 2, t.Y + t.Height / 2));
        int minDiv;
        if (root)
        {
            LastSnapshotArea = Rectangle.Empty;
            LastSnapshotMs = 0;
            ExtraSnapshots = 0;
            var scr = Screen.FromRectangle(t);
            var area = SnapshotArea(Reach(d, t, scr.WorkingArea), k, scr.Bounds, Glass.Solid, out minDiv);
            if (area.IsEmpty) { DropEarly(); return; }    // Reduce Transparency: solid glass, nothing to see
            glass = TakeEarly(area, SnapshotBlur(k), minDiv) ?? GlassSource.FromScreen(area, SnapshotBlur(k), minDiv);
            LastSnapshotArea = glass != null ? glass.Area : Rectangle.Empty;
            LastSnapshotMs = sw.ElapsedMilliseconds;
            return;
        }
        if (Glass.Solid) return;
        // covered by the tree's snapshot (or its own from before), give or take half the blur's reach at
        // the edge? Then nothing to take
        var clip = MonitorsAround(t);
        int half = BlurReach(k) / 2;
        var need = Rectangle.Intersect(Rectangle.Inflate(t, half, half), clip);
        GlassSource own;
        bool had = extra.TryGetValue(d, out own);
        if (glass != null && glass.Area.Contains(need))
        {
            // the tree's snapshot covers it now: an own one from an earlier spot would be stale
            if (had) { extra.Remove(d); own.Dispose(); DropBackdrop(d); }
            return;
        }
        if (had && own.Area.Contains(need)) return;
        var a = SnapshotArea(t, k, clip, false, out minDiv);
        if (a.IsEmpty) return;
        // the parent menus are on screen now: where the tree's snapshot reaches, its pixels stand in
        var src = GlassSource.FromScreen(a, SnapshotBlur(k), minDiv, glass);
        if (src == null) return;
        if (had) { own.Dispose(); DropBackdrop(d); }
        extra[d] = src;
        ExtraSnapshots++;
        LastSnapshotMs = sw.ElapsedMilliseconds;
    }

    // ---- early snapshot: most of a screen grab is waiting on the compositor, so a root menu's starts on
    // a worker at Opening (before the app builds its items and WinForms lays it out) and BeforeShow takes
    // it if it covers what the tree needs; else it grabs again (as before). Nothing of the tree is on
    // screen yet, and BeforeShow waits for it while the window is still hidden.
    static System.Threading.Tasks.Task<GlassSource> early;
    static float earlyBlur;
    static int earlyDiv;
    /// Diagnostics: root opens that used the early snapshot / had to grab again.
    internal static int EarlyHits, EarlyMisses;

    static void StartEarly(ToolStripDropDown d)
    {
        DropEarly();
        try
        {
            if (PreviewGlass != null || Glass.Solid || d.OwnerItem != null || !(d is ContextMenuStrip)) return;
            // where it will most likely show: where it is now, at its laid-out size, give or take a row
            var b = new Rectangle(d.Location, d.GetPreferredSize(Size.Empty));
            var home = HomeScreen((ContextMenuStrip)d);
            var t = RootFit(b, home.Bounds, home.WorkingArea, Cursor.Position);
            float k = UiScale.DpiAt(new Point(t.X + t.Width / 2, t.Y + t.Height / 2));
            var scr = Screen.FromRectangle(t);
            int slack = (int)Math.Ceiling(28 * k);
            int minDiv;
            var area = SnapshotArea(Rectangle.Inflate(Reach(d, t, scr.WorkingArea), slack, slack), k, scr.Bounds, false, out minDiv);
            if (area.IsEmpty) return;
            float blur = SnapshotBlur(k);
            earlyBlur = blur;
            earlyDiv = minDiv;
            int div = minDiv;
            early = System.Threading.Tasks.Task.Run<GlassSource>(() => GlassSource.FromScreen(area, blur, div));
        }
        catch (Exception ex) { Log.Write("app", "menu early snapshot: " + ex.Message); early = null; }
    }

    /// The early snapshot, if it covers area at this blur; else null (and it goes).
    static GlassSource TakeEarly(Rectangle area, float blur, int minDiv)
    {
        var task = early;
        early = null;
        if (task == null) return null;
        GlassSource got = null;
        try { got = task.Result; }                       // waits (most of it already done)
        catch (Exception) { got = null; }
        if (got != null && got.Area.Contains(area) && Math.Abs(earlyBlur - blur) < 0.01f && earlyDiv == minDiv) { EarlyHits++; return got; }
        if (got != null) got.Dispose();
        EarlyMisses++;
        return null;
    }

    /// An early snapshot nobody took (menu closed or cancelled): it goes when its grab is done.
    static void DropEarly()
    {
        var task = early;
        early = null;
        if (task == null) return;
        task.ContinueWith(delegate(System.Threading.Tasks.Task<GlassSource> x)
        {
            if (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && x.Result != null) x.Result.Dispose();
        });
    }

    /// The menu tree closed (or a new one opens): every snapshot, backdrop and chrome goes.
    static void Release()
    {
        ClearChrome();
        foreach (var kv in under) Drop(kv.Value.Value);
        under.Clear();
        if (glass != null) { glass.Dispose(); glass = null; }
        foreach (var x in extra.Values) x.Dispose();
        extra.Clear();
    }

    /// A backdrop bitmap is done with: the engine forgets the glass built over it, then it goes.
    static void Drop(Bitmap b)
    {
        if (b == null) return;
        LiquidEngine.Release(b);
        b.Dispose();
    }

    static void DropBackdrop(ToolStrip strip)
    {
        KeyValuePair<Rectangle, Bitmap> hit;
        if (under.TryGetValue(strip, out hit)) { under.Remove(strip); Drop(hit.Value); }
        Chrome c;
        if (chrome.TryGetValue(strip, out c)) { chrome.Remove(strip); Forget(c); }
        edges.Remove(strip);
    }

    /// The blurred backdrop under strip and how bright it is, or null (solid fallback).
    public static Bitmap Backdrop(ToolStrip strip, out float lum)
    {
        lum = 0.2f;
        var src = PreviewGlass;
        if (src == null)
        {
            GlassSource own;
            Rectangle now = strip.Bounds;
            bool hasOwn = extra.TryGetValue(strip, out own);
            // whichever snapshot holds where the menu is now (the tree's first, it's the older/cleaner)
            if (glass != null && glass.Area.Contains(now)) src = glass;
            else if (hasOwn && own.Area.Contains(now)) src = own;
            else src = hasOwn ? own : glass;
        }
        if (src == null) return null;
        Rectangle at = PreviewRect != null ? PreviewRect(strip) : strip.Bounds;
        if (at.Width <= 0 || at.Height <= 0 || !src.Area.IntersectsWith(at)) return null;
        lum = src.Lum(at);
        KeyValuePair<Rectangle, Bitmap> hit;
        if (under.TryGetValue(strip, out hit))
        {
            if (hit.Key == at) return hit.Value;
            under.Remove(strip);
            Chrome c;
            if (chrome.TryGetValue(strip, out c)) { chrome.Remove(strip); Forget(c); }
            Drop(hit.Value);
        }
        var bmp = src.Under(at);
        under[strip] = new KeyValuePair<Rectangle, Bitmap>(at, bmp);
        return bmp;
    }

    /// --render: an item whose submenu is placed in the picture (the open path stays lit, like macOS).
    internal static bool PreviewOpen(ToolStripItem it)
    {
        var mi = it as ToolStripMenuItem;
        if (PreviewRect == null || mi == null || !mi.HasDropDownItems) return false;
        return PreviewRect(mi.DropDown).Width > 0;
    }

    /// --render: forget preview backdrops.
    public static void ClearPreview()
    {
        ClearChrome();
        foreach (var kv in under) Drop(kv.Value.Value);
        under.Clear();
        PreviewGlass = null;
        PreviewRect = null;
        PreviewHot = null;
    }

    /// Menu glass: a slimmer bezel than the default (a menu is a big flat panel of text) and the
    /// level's own tint (Clear shows the screen, Tinted is dense); TextBed keeps the rows readable.
    internal static LiquidOptions MenuGlass(float lum)
    {
        return new LiquidOptions { Bezel = 12, Refract = 7, Rim = 1, Sheen = 0.8f, TintScale = ClearTint };
    }

    /// The backdrop with the rows' area made fit for white text: blurred to at least TextBlur, and
    /// dimmed per pixel to at least the contrast floor (TextTint) where the screen behind is bright.
    /// It fades in a few px inside the edge, so the lensing rim keeps the level's look. Returns back
    /// itself when nothing needed changing (dark screen, frosty level).
    internal static Bitmap TextBed(ToolStrip strip, Bitmap back, float s, float lum)
    {
        int W = back.Width, H = back.Height;
        float ta = Glass.TintAlpha(lum) * ClearTint;     // the tint the clear panel will add on top (MenuGlass)
        if (ta >= 0.97f) return back;
        // where the text sits: the rows, inside the panel's inset
        int y0 = int.MaxValue, y1 = int.MinValue;
        foreach (ToolStripItem it in strip.Items)
        {
            if (!it.Available || it is ToolStripSeparator) continue;
            y0 = Math.Min(y0, it.Bounds.Top);
            y1 = Math.Max(y1, it.Bounds.Bottom);
        }
        int ins = (int)Math.Round((Inset - 2) * s);
        if (y0 >= y1) { y0 = ins; y1 = H - ins; }
        y0 = Math.Max(ins, y0 - (int)Math.Round(2 * s));
        y1 = Math.Min(H - ins, y1 + (int)Math.Round(2 * s));
        int x0 = ins, x1 = W - ins;
        if (x1 - x0 < 4 || y1 - y0 < 4) return back;
        float fe = Math.Max(2f, 6 * s);                   // the fade-in, px
        var mx = Ramp(x0, x1, W, fe);
        var my = Ramp(y0, y1, H, fe);

        // contrast floor: extra dimming (0..256) a pixel of brightness L (0..255) needs on top of the level's tint
        var te = new int[256];
        bool any = false;
        for (int L = 0; L < 256; L++)
        {
            float need = FloorTint(L / 255f);
            if (need > ta) { te[L] = (int)Math.Round(256 * (1 - (1 - need) / (1 - ta))); any = true; }
        }
        float sp = PanelBlur(s), st = TextBlur(s);
        float add = st > sp + 0.5f ? (float)Math.Sqrt(st * st - sp * sp) : 0;   // frost to add behind the text
        if (!any && add <= 0) return back;
        var px = Glass.Pixels(back, PixelFormat.Format32bppPArgb);
        bool frosting = add > 0;
        // the frosted copy is made at 1/4 size (it is soft anyway) and sampled back up bilinearly
        int fw = 0, fh = 0;
        int[] fr = null;
        if (frosting)
        {
            fw = (W + 3) / 4; fh = (H + 3) / 4;
            fr = Shrink4(px, W, H, fw, fh);
            Glass.Blur(fr, fw, fh, add / 4f);
        }
        const int Tr = 28, Tg = 28, Tb = 30;
        bool changed = false;
        for (int y = y0; y < y1; y++)
        {
            int ay = my[y];
            if (ay <= 0) continue;
            int row = y * W;
            float v = (y + 0.5f) / 4f - 0.5f;
            int j0 = 0, j1 = 0, fy = 0;
            if (frosting)
            {
                int j = (int)Math.Floor(v);
                fy = (int)((v - j) * 256);
                j0 = Math.Max(0, Math.Min(fh - 1, j)) * fw;
                j1 = Math.Max(0, Math.Min(fh - 1, j + 1)) * fw;
            }
            for (int x = x0; x < x1; x++)
            {
                int m = (mx[x] * ay) >> 8;                   // 0..256
                if (m <= 0) continue;
                int c = px[row + x];
                int r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255;
                if (frosting)
                {
                    float u = (x + 0.5f) / 4f - 0.5f;
                    int i = (int)Math.Floor(u), fx = (int)((u - i) * 256);
                    int i0 = Math.Max(0, Math.Min(fw - 1, i)), i1 = Math.Max(0, Math.Min(fw - 1, i + 1));
                    int f = Bilerp(fr[j0 + i0], fr[j0 + i1], fr[j1 + i0], fr[j1 + i1], fx, fy);
                    r += ((((f >> 16) & 255) - r) * m) >> 8;
                    g += ((((f >> 8) & 255) - g) * m) >> 8;
                    b += (((f & 255) - b) * m) >> 8;
                }
                int e = (te[(54 * r + 183 * g + 19 * b) >> 8] * m) >> 8;
                if (e > 0)
                {
                    r += ((Tr - r) * e) >> 8;
                    g += ((Tg - g) * e) >> 8;
                    b += ((Tb - b) * e) >> 8;
                }
                int n = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
                if (n != c) { px[row + x] = n; changed = true; }
            }
        }
        if (!changed) return back;
        var bed = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        Glass.Store(bed, px, PixelFormat.Format32bppPArgb);
        return bed;
    }

    /// 0..256 across n: 0 outside [a, b), rising smoothly over fe px inside each end.
    static int[] Ramp(int a, int b, int n, float fe)
    {
        var o = new int[n];
        for (int i = Math.Max(0, a); i < Math.Min(n, b); i++)
        {
            float t = Math.Min(1f, Math.Min(i + 0.5f - a, b - i - 0.5f) / fe);
            t = t * t * (3 - 2 * t);
            o[i] = (int)Math.Round(256 * t);
        }
        return o;
    }

    /// px (w x h, opaque) averaged down 4x to fw x fh.
    static int[] Shrink4(int[] px, int w, int h, int fw, int fh)
    {
        var o = new int[fw * fh];
        for (int j = 0; j < fh; j++)
            for (int i = 0; i < fw; i++)
            {
                int sr = 0, sg = 0, sb = 0, n = 0;
                for (int y = j * 4; y < Math.Min(h, j * 4 + 4); y++)
                    for (int x = i * 4; x < Math.Min(w, i * 4 + 4); x++)
                    {
                        int c = px[y * w + x];
                        sr += (c >> 16) & 255; sg += (c >> 8) & 255; sb += c & 255; n++;
                    }
                o[j * fw + i] = unchecked((int)0xFF000000) | ((sr / n) << 16) | ((sg / n) << 8) | (sb / n);
            }
        return o;
    }

    static int Bilerp(int a, int b, int c, int d, int fx, int fy)
    {
        int r = Lerp2(Lerp2((a >> 16) & 255, (b >> 16) & 255, fx), Lerp2((c >> 16) & 255, (d >> 16) & 255, fx), fy);
        int g = Lerp2(Lerp2((a >> 8) & 255, (b >> 8) & 255, fx), Lerp2((c >> 8) & 255, (d >> 8) & 255, fx), fy);
        int bb = Lerp2(Lerp2(a & 255, b & 255, fx), Lerp2(c & 255, d & 255, fx), fy);
        return (r << 16) | (g << 8) | bb;
    }

    static int Lerp2(int a, int b, int f) { return a + (((b - a) * f) >> 8); }

    sealed class Chrome
    {
        public Bitmap Img;
        public Size Size;
        public Rectangle At;
        public Bitmap Under;
        public Bitmap Bed;            // what the glass was made from: Under, or its TextBed copy
        public int Version;
        public bool Solid;
        public float Scale;
        public Color Mean;            // the glass's average colour (secondary / disabled text adapts to it)
    }

    static readonly Dictionary<ToolStrip, Chrome> chrome = new Dictionary<ToolStrip, Chrome>();

    static void Forget(Chrome c)
    {
        if (c.Img != null) c.Img.Dispose();
        if (c.Bed != null && !ReferenceEquals(c.Bed, c.Under)) Drop(c.Bed);
    }

    static void ClearChrome()
    {
        foreach (var c in chrome.Values) Forget(c);
        chrome.Clear();
        edges.Clear();
    }

    // ------------------------------------------------------------------ corner pixels (the shadow window draws them)
    /// The glass's own pixels in the top and bottom rows that the window region leaves out (partly
    /// covered by the shape: premultiplied, alpha = coverage; 0 where the window itself paints).
    internal sealed class Edge
    {
        public int W, H, Band, Stamp;
        public int[] Top, Bottom;          // Band rows each, W wide: rows 0.. and H-Band..
    }

    static readonly Dictionary<ToolStrip, Edge> edges = new Dictionary<ToolStrip, Edge>();
    static int edgeStamp;

    /// The corner pixels of strip's glass as last built, if they match a w x h window.
    internal static Edge EdgeOf(ToolStrip strip, int w, int h)
    {
        Edge e;
        return strip != null && edges.TryGetValue(strip, out e) && e.W == w && e.H == h ? e : null;
    }

    static Edge MakeEdge(Bitmap pane, float s)
    {
        int W = pane.Width, H = pane.Height;
        var spans = RowSpans(W, H, s);
        int band = 0;
        for (int y = 0; y < (H + 1) / 2; y++) if (spans[2 * y] != 0 || spans[2 * y + 1] != W) band = y + 1;
        band = Math.Min(band, H / 2);
        if (band <= 0) return null;
        var e = new Edge { W = W, H = H, Band = band, Stamp = ++edgeStamp };
        e.Top = Rows(pane, 0, band, spans);
        e.Bottom = Rows(pane, H - band, band, spans);
        return e;
    }

    static int[] Rows(Bitmap pane, int y0, int rows, int[] spans)
    {
        int W = pane.Width;
        var px = new int[W * rows];
        var d = pane.LockBits(new Rectangle(0, y0, W, rows), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try { for (int y = 0; y < rows; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * W, W); }
        finally { pane.UnlockBits(d); }
        for (int y = 0; y < rows; y++)
        {
            int a = spans[2 * (y0 + y)], b = spans[2 * (y0 + y) + 1];
            for (int x = a; x < b; x++) px[y * W + x] = 0;      // the window paints these
        }
        return px;
    }

    /// The finished background of a menu window (its shadow and the glass panel, over the backdrop
    /// for renders that clip it themselves), built once per open / size / glass setting, then just
    /// copied on every repaint. Also keeps the glass's corner pixels for the shadow window (EdgeOf).
    internal static Bitmap ChromeOf(ToolStrip strip)
    {
        int W = Math.Max(1, strip.Width), H = Math.Max(1, strip.Height);
        float s = ScaleOf(strip), lum;
        var back = Backdrop(strip, out lum);
        bool solid = Glass.Solid || PreviewSolid || back == null;
        Rectangle at = PreviewRect != null ? PreviewRect(strip) : strip.Bounds;
        Chrome c;
        if (chrome.TryGetValue(strip, out c))
        {
            if (c.Size.Width == W && c.Size.Height == H && c.At == at && ReferenceEquals(c.Under, back) && c.Version == Glass.Version && c.Solid == solid && c.Scale == s)
                return c.Img;
            chrome.Remove(strip);
            Forget(c);
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Bitmap bed = solid ? null : TextBed(strip, back, s, lum);
        var img = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        using (var pane = new Bitmap(W, H, PixelFormat.Format32bppPArgb))
        {
            // the glass alone (its partly covered edge pixels go to the shadow window)
            using (var g = Graphics.FromImage(pane))
            using (var path = Shape(W, H, s))
            {
                Theme.Smooth(g);
                Glass.Liquid(g, path, bed, lum, s, MenuGlass(lum));
            }
            using (var g = Graphics.FromImage(img))
            {
                // under the partly covered corner pixels: the backdrop and this menu's shadow (only renders
                // that clip the window themselves show these; on screen the region leaves them out)
                if (back != null) g.DrawImageUnscaled(back, 0, 0);
                else g.Clear(Color.FromArgb(32, 32, 36));
                var sh = MenuShadow.ImageFor(W, H, s);
                g.DrawImageUnscaled(sh.Img, sh.Offset.X, sh.Offset.Y);
                g.DrawImageUnscaled(pane, 0, 0);
            }
            var e = MakeEdge(pane, s);
            if (e != null) edges[strip] = e; else edges.Remove(strip);
        }
        LastChromeMs = sw.ElapsedMilliseconds;
        chrome[strip] = new Chrome { Img = img, Size = new Size(W, H), At = at, Under = back, Bed = bed, Version = Glass.Version, Solid = solid, Scale = s, Mean = MeanOf(img, (int)Math.Ceiling(12 * s)) };
        // rebuilt while open (glass setting, size): the shadow window takes the new corner pixels
        var dd = strip as ToolStripDropDown;
        if (!showing && dd != null && !dd.IsDisposed && dd.IsHandleCreated && dd.Visible) MenuShadow.Refresh(dd);
        return img;
    }

    /// Average colour of the panel inside its rim (every 3rd pixel).
    static Color MeanOf(Bitmap img, int inset)
    {
        int W = img.Width, H = img.Height;
        var r = Rectangle.FromLTRB(Math.Min(inset, W / 2), Math.Min(inset, H / 2), Math.Max(W / 2 + 1, W - inset), Math.Max(H / 2 + 1, H - inset));
        var d = img.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            long sr = 0, sg = 0, sb = 0, n = 0;
            var row = new int[r.Width];
            for (int y = 0; y < r.Height; y += 3)
            {
                Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, r.Width);
                for (int x = 0; x < r.Width; x += 3) { int c = row[x]; sr += (c >> 16) & 255; sg += (c >> 8) & 255; sb += c & 255; n++; }
            }
            return n == 0 ? Theme.Mac.MenuTint : Color.FromArgb((int)(sr / n), (int)(sg / n), (int)(sb / n));
        }
        finally { img.UnlockBits(d); }
    }

    /// The average colour of a menu's glass (after its chrome is built), else the menu tint.
    internal static Color GlassMean(ToolStrip strip)
    {
        Chrome c;
        return strip != null && chrome.TryGetValue(strip, out c) ? c.Mean : Theme.Mac.MenuTint;
    }

    /// macOS label colours on this menu's glass (vibrancy, done by mixing with the glass's average):
    /// secondary (hints, headers, chevrons) and tertiary (disabled).
    internal static Color Secondary(ToolStrip strip) { return Theme.Mix(GlassMean(strip), Theme.Mac.Label, 0.56f); }
    internal static Color Tertiary(ToolStrip strip) { return Theme.Mix(GlassMean(strip), Theme.Mac.Label, 0.32f); }

    // ------------------------------------------------------------------ window shape
    /// The menu panel: a continuous-corner rounded rectangle filling the window.
    internal static GraphicsPath Shape(int w, int h, float s)
    {
        return Glass.Squircle(new RectangleF(0, 0, w, h), Math.Min(Radius * s, Math.Min(w, h) / 2f));
    }

    static readonly Dictionary<string, int[]> spanCache = new Dictionary<string, int[]>();

    /// Per row y: [2y] = first and [2y+1] = one past the last pixel the shape covers fully. The window
    /// region is exactly these pixels (so no window pixel ever shows the snapshot instead of the
    /// screen); the partly covered ones are drawn by the shadow window. Convex shape: one run per row.
    internal static int[] RowSpans(int w, int h, float s)
    {
        string key = w + "x" + h + "@" + s.ToString("0.000");
        int[] spans;
        if (spanCache.TryGetValue(key, out spans)) return spans;
        if (spanCache.Count > 64) spanCache.Clear();
        spans = new int[2 * h];
        for (int y = 0; y < h; y++) { spans[2 * y] = 0; spans[2 * y + 1] = w; }
        float rad = Math.Min(Radius * s, Math.Min(w, h) / 2f);
        int band = Math.Min(h, (int)Math.Ceiling(1.28f * rad) + 2);
        using (var path = Shape(w, h, s))
        using (var m = new Bitmap(w, band, PixelFormat.Format32bppPArgb))
        {
            for (int pass = 0; pass < 2; pass++)
            {
                int y0 = pass == 0 ? 0 : h - band;
                using (var g = Graphics.FromImage(m))
                using (var p = (GraphicsPath)path.Clone())
                using (var t = new Matrix())
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    t.Translate(0, -y0);
                    p.Transform(t);
                    g.FillPath(Brushes.White, p);
                }
                var px = Glass.Pixels(m, PixelFormat.Format32bppPArgb);
                for (int y = 0; y < band; y++)
                {
                    int a = -1, b = -1;
                    for (int x = 0; x < w; x++) if (((px[y * w + x] >> 24) & 255) == 255) { if (a < 0) a = x; b = x; }
                    int row = y0 + y;
                    if (a < 0) { spans[2 * row] = 0; spans[2 * row + 1] = 0; }
                    else { spans[2 * row] = a; spans[2 * row + 1] = b + 1; }
                }
            }
        }
        spanCache[key] = spans;
        return spans;
    }

    /// The window region for a w x h menu at scale s (rows with the same run merged).
    internal static Region ShapeRegion(int w, int h, float s)
    {
        var spans = RowSpans(w, h, s);
        var rgn = new Region(Rectangle.Empty);
        int y = 0;
        while (y < h)
        {
            int a = spans[2 * y], b = spans[2 * y + 1], y1 = y + 1;
            while (y1 < h && spans[2 * y1] == a && spans[2 * y1 + 1] == b) y1++;
            if (b > a) rgn.Union(new Rectangle(a, y, b - a, y1 - y));
            y = y1;
        }
        return rgn;
    }

    static void ApplyShape(ToolStrip t)
    {
        try
        {
            if (!t.IsHandleCreated || t.Width <= 0 || t.Height <= 0) return;
            float s = ScaleOf(t);
            object key;
            string want = t.Width + "x" + t.Height + "@" + s.ToString("0.000");
            if (shaped.TryGetValue(t, out key) && (string)key == want) return;
            shaped.Remove(t);
            shaped.Add(t, want);
            t.Region = ShapeRegion(t.Width, t.Height, s);      // the control owns (and disposes) its region
        }
        catch (Exception ex) { Log.Write("app", "menu shape: " + ex.Message); }
    }

    static readonly ConditionalWeakTable<ToolStrip, object> shaped = new ConditionalWeakTable<ToolStrip, object>();

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    /// No DWM rounding (the region is the shape) and no DWM edge colour (the glass has its own rim).
    static void Round(Control c)
    {
        int pref = 1; /*DWMWCP_DONOTROUND*/
        int edge = unchecked((int)0xFFFFFFFE); /*DWMWA_COLOR_NONE*/
        try { DwmSetWindowAttribute(c.Handle, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref pref, 4); } catch (Exception fx) { Fault.Note("menu corners", fx); }
        try { DwmSetWindowAttribute(c.Handle, 34 /*DWMWA_BORDER_COLOR*/, ref edge, 4); } catch (Exception fx) { Fault.Note("menu border", fx); }
    }
}

/// The deep, soft shadow under a menu: a click-through, never-activated layered window kept just
/// below the menu window in z-order, following it while it is open.
sealed class MenuShadow : NativeWindow
{
    // a wide soft key shadow dropped a little, plus a tight ambient one that defines the edge (logical px)
    internal const float KeySigma = 14, KeyDrop = 10, KeyAlpha = 0.50f, AmbSigma = 2.2f, AmbDrop = 1, AmbAlpha = 0.34f;

    internal sealed class Image
    {
        public Bitmap Img;
        public Point Offset;          // where its top-left sits, relative to the menu window's top-left
    }

    static readonly Dictionary<string, Image> images = new Dictionary<string, Image>();
    static readonly LinkedList<string> recent = new LinkedList<string>();     // most recently used first
    /// Shadow pictures kept (~1-2 MB each): a tree's menus plus a Settings pop-up or two.
    internal const int MaxImages = 6;

    /// Shadow pictures held now (tests).
    internal static int CachedImages { get { return images.Count; } }

    /// The shadow picture for a w x h menu at scale s (cached, the MaxImages most recently used; use
    /// it right away: an older one may be disposed by a later call).
    internal static Image ImageFor(int w, int h, float s)
    {
        string key = w + "x" + h + "@" + s.ToString("0.000");
        Image im;
        if (images.TryGetValue(key, out im))
        {
            if (recent.First.Value != key) { recent.Remove(key); recent.AddFirst(key); }
            return im;
        }
        while (images.Count >= MaxImages && recent.Count > 0)
        {
            string old = recent.Last.Value;
            recent.RemoveLast();
            Image gone;
            if (images.TryGetValue(old, out gone)) { images.Remove(old); gone.Img.Dispose(); }
        }
        int pad = (int)Math.Ceiling(3 * KeySigma * s + 2 * s);
        int drop = (int)Math.Ceiling(KeyDrop * s);
        var bmp = new Bitmap(w + 2 * pad, h + 2 * pad + drop, PixelFormat.Format32bppPArgb);
        // the wide key shadow is made at 1/f size (sigma ~7 there) and drawn scaled up: it has no detail
        // to lose, and this keeps a 1.5x menu's first open fast
        int f = Math.Max(1, (int)Math.Round(KeySigma * s / 7f));
        using (var path = TrayMenu.Shape(w, h, s))
        using (var small = TrayMenu.Shape(w, h, s))
        using (var m = new Matrix())
        using (var ms = new Matrix())
        {
            m.Translate(pad, pad);
            path.Transform(m);
            ms.Scale(1f / f, 1f / f);
            ms.Translate(pad, pad);
            small.Transform(ms);
            using (var key0 = Glass.Shadow(small, KeySigma * s / f))
            using (var amb = Glass.Shadow(path, AmbSigma * s))
            {
                // sampled up by hand and mixed in one pass (GDI+'s scaled / colour-matrix draws cost
                // ~25 ms at this size)
                int W = bmp.Width, H = bmp.Height;
                var k = Sample(key0, f, KeyDrop * s, W, H);
                var a = Sample(amb, 1, AmbDrop * s, W, H);
                int ka = (int)Math.Round(KeyAlpha * 256), aa = (int)Math.Round(AmbAlpha * 256);
                var px = new int[W * H];
                for (int i = 0; i < px.Length; i++)
                {
                    int x = (k[i] * ka) >> 8, y = (a[i] * aa) >> 8;
                    px[i] = (x + y - x * y / 255) << 24;                 // black, premultiplied: alpha only
                }
                Glass.Store(bmp, px, PixelFormat.Format32bppPArgb);
            }
        }
        im = new Image { Img = bmp, Offset = new Point(-pad, -pad) };
        images[key] = im;
        recent.AddFirst(key);
        return im;
    }

    /// The shadow picture with the glass's partly covered corner pixels laid over it (premultiplied
    /// "over"), as the shadow window shows them: they blend with the live screen behind. A new bitmap.
    internal static Bitmap WithEdge(Image im, TrayMenu.Edge e)
    {
        var bmp = im.Img.Clone(new Rectangle(0, 0, im.Img.Width, im.Img.Height), PixelFormat.Format32bppPArgb);
        if (e == null) return bmp;
        int ox = -im.Offset.X, oy = -im.Offset.Y;
        Over(bmp, e.Top, ox, oy, e.W, e.Band);
        Over(bmp, e.Bottom, ox, oy + e.H - e.Band, e.W, e.Band);
        return bmp;
    }

    static void Over(Bitmap bmp, int[] src, int x0, int y0, int w, int rows)
    {
        var r = Rectangle.Intersect(new Rectangle(x0, y0, w, rows), new Rectangle(0, 0, bmp.Width, bmp.Height));
        if (r.Width <= 0 || r.Height <= 0) return;
        var d = bmp.LockBits(r, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        try
        {
            var row = new int[r.Width];
            for (int y = 0; y < r.Height; y++)
            {
                IntPtr p = d.Scan0 + y * d.Stride;
                Marshal.Copy(p, row, 0, r.Width);
                int so = (r.Y - y0 + y) * w + (r.X - x0);
                bool any = false;
                for (int x = 0; x < r.Width; x++)
                {
                    int f = src[so + x];
                    int fa = (f >> 24) & 255;
                    if (fa == 0) continue;
                    int c = row[x], inv = 255 - fa;
                    int a = fa + (((c >> 24) & 255) * inv + 127) / 255;
                    int rr = ((f >> 16) & 255) + (((c >> 16) & 255) * inv + 127) / 255;
                    int gg = ((f >> 8) & 255) + (((c >> 8) & 255) * inv + 127) / 255;
                    int bb = (f & 255) + ((c & 255) * inv + 127) / 255;
                    row[x] = (Math.Min(255, a) << 24) | (Math.Min(255, rr) << 16) | (Math.Min(255, gg) << 8) | Math.Min(255, bb);
                    any = true;
                }
                if (any) Marshal.Copy(row, 0, p, r.Width);
            }
        }
        finally { bmp.UnlockBits(d); }
    }

    /// The alpha of a soft silhouette made at 1/f scale, bilinearly sampled onto a w x h grid at full
    /// scale and moved down by dy.
    static byte[] Sample(Glass.Soft sh, int f, float dy, int w, int h)
    {
        int sw = sh.Img.Width, shh = sh.Img.Height;
        var src = Glass.Pixels(sh.Img, PixelFormat.Format32bppPArgb);
        float step = sh.At.Width * f / sw;                 // full-scale pixels per source pixel
        float ox = sh.At.X * f, oy = sh.At.Y * f + dy;
        var x0 = new int[w];
        var fx = new int[w];
        for (int x = 0; x < w; x++)
        {
            float u = (x + 0.5f - ox) / step - 0.5f;
            int i = (int)Math.Floor(u);
            x0[x] = i;
            fx[x] = (int)((u - i) * 256);
        }
        var o = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f - oy) / step - 0.5f;
            int j = (int)Math.Floor(v), fy = (int)((v - j) * 256);
            if (j < -1 || j >= shh) continue;
            for (int x = 0; x < w; x++)
            {
                int i = x0[x];
                if (i < -1 || i >= sw) continue;
                int c = fx[x];
                int top = AlphaAt(src, sw, shh, i, j) * (256 - c) + AlphaAt(src, sw, shh, i + 1, j) * c;
                int bot = AlphaAt(src, sw, shh, i, j + 1) * (256 - c) + AlphaAt(src, sw, shh, i + 1, j + 1) * c;
                o[y * w + x] = (byte)((top * (256 - fy) + bot * fy) >> 16);
            }
        }
        return o;
    }

    static int AlphaAt(int[] px, int w, int h, int x, int y)
    {
        return x < 0 || y < 0 || x >= w || y >= h ? 0 : (px[y * w + x] >> 24) & 255;
    }

    static readonly ConditionalWeakTable<ToolStripDropDown, MenuShadow> of = new ConditionalWeakTable<ToolStripDropDown, MenuShadow>();

    readonly ToolStripDropDown menu;
    string shown;                     // the size key of the picture pushed last
    byte shownAlpha;                  // and the alpha it shows with

    MenuShadow(ToolStripDropDown m) { menu = m; }

    /// Gives d a shadow that shows, moves and hides with it.
    internal static void Attach(ToolStripDropDown d)
    {
        MenuShadow sh;
        if (of.TryGetValue(d, out sh)) return;
        sh = new MenuShadow(d);
        of.Add(d, sh);
        d.VisibleChanged += delegate { sh.Sync(); };
        d.LocationChanged += delegate { if (d.Visible) sh.Sync(); };
        d.SizeChanged += delegate { if (d.Visible) sh.Sync(); };
        d.Opened += delegate { sh.Sync(); };          // WinForms raises the menu (topmost) after VisibleChanged
        d.Disposed += delegate { sh.Destroy(); };
    }

    internal static bool IsAttached(ToolStripDropDown d) { MenuShadow sh; return of.TryGetValue(d, out sh); }

    /// d's glass was rebuilt while open: show its new corner pixels.
    internal static void Refresh(ToolStripDropDown d) { MenuShadow sh; if (of.TryGetValue(d, out sh)) sh.Sync(); }

    /// The shadow window of d, if it has one right now (diagnostics).
    internal static IntPtr HandleOf(ToolStripDropDown d) { MenuShadow sh; return of.TryGetValue(d, out sh) ? sh.Handle : IntPtr.Zero; }

    void Sync()
    {
        try
        {
            if (menu.IsDisposed || !menu.Visible || !menu.IsHandleCreated || menu.Width <= 0) { Hide(); return; }
            if (Handle == IntPtr.Zero)
            {
                var cp = new CreateParams
                {
                    Caption = "",
                    Style = unchecked((int)0x80000000) /*WS_POPUP*/,
                    ExStyle = 0x80000 /*LAYERED*/ | 0x20 /*TRANSPARENT*/ | 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/ | 0x8 /*TOPMOST*/,
                };
                CreateHandle(cp);
            }
            float s = TrayMenu.ScaleOf(menu);
            var im = ImageFor(menu.Width, menu.Height, s);
            var edge = TrayMenu.EdgeOf(menu, menu.Width, menu.Height);    // the glass's antialiased corners
            var b = menu.Bounds;
            var pos = new POINT { X = b.X + im.Offset.X, Y = b.Y + im.Offset.Y };
            // as see-through as the menu (an invisible menu, opacity 0 as in --menutest, casts no shadow)
            byte alpha = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(menu.Opacity * 255)));
            string key = menu.Width + "x" + menu.Height + "@" + s.ToString("0.000") + "/" + (edge != null ? edge.Stamp : 0);
            if (key != shown)
            {
                using (var pic = WithEdge(im, edge)) Push(pic, pos, alpha);
                shown = key;
                shownAlpha = alpha;
            }
            else
            {
                MoveTo(pos);
                if (alpha != shownAlpha)
                {
                    // the menu is fading in: the same picture, only its alpha
                    var blend = new BLEND { Op = 0, Flags = 0, Alpha = alpha, Format = 1 /*AC_SRC_ALPHA*/ };
                    if (!UpdateLayeredAlpha(Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref blend, 2 /*ULW_ALPHA*/))
                        using (var pic = WithEdge(im, edge)) Push(pic, pos, alpha);
                    shownAlpha = alpha;
                }
            }
            // just under the menu window, without activating anything: into the topmost band first when
            // the menu is there (placing it after a topmost window alone does not make it topmost)
            const uint Quiet = 0x0001 /*NOSIZE*/ | 0x0002 /*NOMOVE*/ | 0x0010 /*NOACTIVATE*/ | 0x0200 /*NOOWNERZORDER*/;
            if ((GetWindowLong(menu.Handle, -20 /*GWL_EXSTYLE*/) & 0x8 /*TOPMOST*/) != 0)
                SetWindowPos(Handle, (IntPtr)(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, Quiet);
            SetWindowPos(Handle, menu.Handle, 0, 0, 0, 0, Quiet | 0x0040 /*SHOWWINDOW*/);
        }
        catch (Exception ex) { Log.Write("app", "menu shadow: " + ex.Message); }
    }

    /// d's shadow window directly under d again, after something raised d without it (Windows raises
    /// every menu window of a tree with the one that opens when they share an owner; the shadow
    /// windows are nobody's). Nothing else about it changes.
    internal static void Under(ToolStripDropDown d)
    {
        MenuShadow sh;
        if (d == null || d.IsDisposed || !d.IsHandleCreated || !d.Visible || !of.TryGetValue(d, out sh)) return;
        if (sh.Handle == IntPtr.Zero || !IsWindowVisible(sh.Handle)) return;
        SetWindowPos(sh.Handle, d.Handle, 0, 0, 0, 0, 0x0001 /*NOSIZE*/ | 0x0002 /*NOMOVE*/ | 0x0010 /*NOACTIVATE*/ | 0x0200 /*NOOWNERZORDER*/);
    }

    void Hide()
    {
        if (Handle != IntPtr.Zero) ShowWindow(Handle, 0 /*SW_HIDE*/);
    }

    /// True while d's shadow window is showing (diagnostics, the menu harness).
    internal static bool Showing(ToolStripDropDown d)
    {
        MenuShadow sh;
        return of.TryGetValue(d, out sh) && sh.Handle != IntPtr.Zero && IsWindowVisible(sh.Handle);
    }

    void Destroy()
    {
        try { if (Handle != IntPtr.Zero) DestroyHandle(); } catch (Exception fx) { Fault.Note("menu handle", fx); }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0021 /*WM_MOUSEACTIVATE*/) { m.Result = (IntPtr)3 /*MA_NOACTIVATE*/; return; }
        if (m.Msg == 0x0084 /*WM_NCHITTEST*/) { m.Result = (IntPtr)(-1) /*HTTRANSPARENT*/; return; }
        base.WndProc(ref m);
    }

    void MoveTo(POINT pos)
    {
        SetWindowPos(Handle, IntPtr.Zero, pos.X, pos.Y, 0, 0, 0x0001 /*NOSIZE*/ | 0x0004 /*NOZORDER*/ | 0x0010 /*NOACTIVATE*/);
    }

    void Push(Bitmap bmp, POINT pos, byte alpha)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hbmp = bmp.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(mem, hbmp);
            var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
            var src = new POINT();
            var blend = new BLEND { Op = 0, Flags = 0, Alpha = alpha, Format = 1 /*AC_SRC_ALPHA*/ };
            UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (hbmp != IntPtr.Zero) Native.DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow")] static extern bool UpdateLayeredAlpha(IntPtr h, IntPtr dst, IntPtr pos, IntPtr size, IntPtr src, IntPtr srcPos, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
}

/// Draws the menu: the cached glass chrome, a concentric Apple-blue selection, drawn check marks,
/// icons, grey hints, headers, separators and submenu chevrons.
sealed class OctoMenuRenderer : ToolStripProfessionalRenderer
{
    public OctoMenuRenderer() : base(new OctoMenuColors()) { RoundedEdges = false; }

    static float S(ToolStrip t) { return TrayMenu.ScaleOf(t); }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        Bitmap c = null;
        try { c = TrayMenu.ChromeOf(e.ToolStrip); }
        catch (Exception ex) { Log.Write("app", "menu chrome: " + ex.Message); }
        if (c != null)
        {
            var oldComp = g.CompositingMode;
            g.CompositingMode = CompositingMode.SourceCopy;           // opaque: a straight copy is fastest
            g.DrawImageUnscaled(c, 0, 0);
            g.CompositingMode = oldComp;
        }
        else
            using (var b = new SolidBrush(Theme.Mac.MenuTint)) g.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }   // the glass has its own rim
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }        // one surface, no gutter

    static bool Hot(ToolStripItem it) { return (it.Selected || ReferenceEquals(it, TrayMenu.PreviewHot) || TrayMenu.PreviewOpen(it)) && it.Enabled && !TrayMenu.IsHeader(it); }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        Highlight(e);
        Columns(e);
    }

    static Font iconFont;
    static float fontS;

    /// The tick column and the icon column (macOS: ticks left of icons, both white on the selection).
    static void Columns(ToolStripItemRenderEventArgs e)
    {
        var it = e.Item as ToolStripMenuItem;
        if (it == null || TrayMenu.IsHeader(it) || !(it.Owner is ToolStripDropDownMenu)) return;
        float s = S(e.ToolStrip);
        if (fontS != s || iconFont == null)
        {
            if (iconFont != null) iconFont.Dispose();
            iconFont = new Font(Theme.FontIcons, TrayMenu.IconW * 0.82f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            fontS = s;
        }
        bool hot = Hot(it);
        var g = e.Graphics;
        int h = it.Height;
        float ox = -it.Bounds.X;                 // strip x -> item x
        if (it.Checked)
            Tick(g, new PointF(ox + (TrayMenu.TickX + TrayMenu.TickW / 2f) * s, h / 2f), s, hot ? Color.White : it.Enabled ? Theme.Mac.Label : TrayMenu.Tertiary(e.ToolStrip));
        Color dot;
        string glyph = TrayMenu.GlyphOf(it, out dot);
        if (glyph == null && dot.IsEmpty) return;
        var ir = new Rectangle((int)Math.Round(ox + (TrayMenu.TickX + TrayMenu.TickW) * s), 0, (int)Math.Round(TrayMenu.IconW * s), h);
        if (!dot.IsEmpty)
        {
            float d = 7 * s;
            Theme.Smooth(g);
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, ir.X + (ir.Width - d) / 2f, (h - d) / 2f, d, d);
            if (hot)
                using (var p = new Pen(Color.FromArgb(200, 255, 255, 255), Math.Max(1f, 1.2f * s)))
                    g.DrawEllipse(p, ir.X + (ir.Width - d) / 2f, (h - d) / 2f, d, d);
            return;
        }
        Color c = hot ? Color.White : it.Enabled ? Theme.Mac.Label : TrayMenu.Tertiary(e.ToolStrip);
        TextRenderer.DrawText(g, glyph, iconFont, ir, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    /// SF Symbols' "checkmark": a short and a long stroke with round ends, ~10 x 8 logical px.
    internal static void Tick(Graphics g, PointF c, float s, Color col)
    {
        var st = g.Save();
        Theme.Smooth(g);
        using (var pen = new Pen(col, 1.7f * s))
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen, new[]
            {
                new PointF(c.X - 4.4f * s, c.Y + 0.2f * s),
                new PointF(c.X - 1.3f * s, c.Y + 3.4f * s),
                new PointF(c.X + 4.4f * s, c.Y - 3.6f * s),
            });
        }
        g.Restore(st);
    }

    /// The selection: Apple blue, inset from the panel's sides and concentric with its corners.
    internal static RectangleF SelectionRect(ToolStrip strip, ToolStripItem item)
    {
        float s = S(strip), inset = TrayMenu.Inset * s;
        return new RectangleF(inset - item.Bounds.X, 0, strip.Width - 2 * inset, item.Height);
    }

    static void Highlight(ToolStripItemRenderEventArgs e)
    {
        if (!Hot(e.Item)) return;
        var g = e.Graphics;
        Theme.Smooth(g);
        float s = S(e.ToolStrip);
        var r = SelectionRect(e.ToolStrip, e.Item);
        using (var path = Glass.Squircle(r, Math.Min(TrayMenu.SelectionRadius * s, r.Height / 2f)))
        using (var b = new SolidBrush(Theme.Mac.Blue))
            g.FillPath(b, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var it = e.Item;
        bool hot = Hot(it);
        var flags = (e.TextFormat | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter) & ~TextFormatFlags.HidePrefix;
        if (TrayMenu.IsSettings(e.ToolStrip)) flags |= TextFormatFlags.NoPadding;   // text starts exactly at the text box: lines up with the button's
        if (TrayMenu.IsHeader(it))
        {
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, TrayMenu.Secondary(e.ToolStrip), flags);
            return;
        }
        Color main = hot ? Color.White : it.Enabled ? Theme.Mac.Label : TrayMenu.Tertiary(e.ToolStrip);
        Color dim = hot ? Theme.Mix(Theme.Mac.Blue, Color.White, 0.78f) : it.Enabled ? TrayMenu.Secondary(e.ToolStrip) : TrayMenu.Tertiary(e.ToolStrip);
        string text, hint;
        TrayMenu.SplitHint(e.Text, out text, out hint);
        // shortcut / hint text right-aligned in grey, like macOS key equivalents
        var tr = e.TextRectangle;
        if (it.Owner is ToolStripDropDownMenu)
        {
            float s = S(e.ToolStrip);
            bool sub = it is ToolStripMenuItem && ((ToolStripMenuItem)it).HasDropDownItems;
            int right = (int)Math.Round(e.ToolStrip.Width - (TrayMenu.Inset + 9) * s - (sub ? 13 * s : 0)) - it.Bounds.X;
            tr = new Rectangle(tr.X, 0, Math.Max(tr.Width, right - tr.X), it.Height);
        }
        TextRenderer.DrawText(e.Graphics, text, e.TextFont, tr, main, (flags & ~TextFormatFlags.Right) | TextFormatFlags.Left);
        if (hint != null)
            TextRenderer.DrawText(e.Graphics, hint, e.TextFont, tr, dim, (flags & ~TextFormatFlags.Left) | TextFormatFlags.Right);
    }

    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e) { }   // icons: Columns()
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }   // ticks: Columns()

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        float s = S(e.ToolStrip);
        int y = e.Item.Height / 2;
        float x0 = TrayMenu.SeparatorInset * s - e.Item.Bounds.X, x1 = e.ToolStrip.Width - TrayMenu.SeparatorInset * s - e.Item.Bounds.X;
        using (var b = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
            e.Graphics.FillRectangle(b, (float)Math.Round(x0), y, (float)Math.Round(x1 - x0), 1);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        // SF "chevron.right": small, grey (white on the selection)
        var it = e.Item;
        if (it == null) return;
        Color c = Hot(it) ? Color.White : !it.Enabled ? TrayMenu.Tertiary(it.Owner) : TrayMenu.Secondary(it.Owner);
        float s = S(it.Owner);
        var strip = it.Owner;
        float cx = strip != null ? strip.Width - (TrayMenu.Inset + 10.5f) * s - it.Bounds.X : e.ArrowRectangle.X + e.ArrowRectangle.Width / 2f;
        var g = e.Graphics;
        var st = g.Save();
        Theme.Smooth(g);
        MacUi.Chevron(g, new PointF(cx, it.Height / 2f), 3.6f * s, 0, c, 1.6f * s);
        g.Restore(st);
    }
}

/// Colours for anything the professional renderer still paints itself (no light-theme edges).
sealed class OctoMenuColors : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground { get { return Theme.Mac.MenuTint; } }
    public override Color ImageMarginGradientBegin { get { return Theme.Mac.MenuTint; } }
    public override Color ImageMarginGradientMiddle { get { return Theme.Mac.MenuTint; } }
    public override Color ImageMarginGradientEnd { get { return Theme.Mac.MenuTint; } }
    public override Color MenuBorder { get { return Theme.Mac.MenuTint; } }
    public override Color MenuItemBorder { get { return Theme.Mac.Blue; } }
    public override Color MenuItemSelected { get { return Theme.Mac.Blue; } }
    public override Color MenuItemSelectedGradientBegin { get { return Theme.Mac.Blue; } }
    public override Color MenuItemSelectedGradientEnd { get { return Theme.Mac.Blue; } }
    public override Color SeparatorDark { get { return Theme.Mac.Separator; } }
    public override Color SeparatorLight { get { return Theme.Mac.MenuTint; } }
    public override Color CheckBackground { get { return Color.Transparent; } }
    public override Color CheckSelectedBackground { get { return Color.Transparent; } }
    public override Color CheckPressedBackground { get { return Color.Transparent; } }
}
