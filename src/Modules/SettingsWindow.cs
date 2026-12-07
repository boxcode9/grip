// Octo - Settings window. Every mapping is an editable list: pick a preset or type your own
// (e.g. "tap Ctrl+Shift+T"). Save writes only what changed into octo.ini (comments kept); the app
// reloads it within a second. Each page is a stack of collapsible groups; which groups are open
// is remembered (HKCU\Software\Octo, SettingsGroups).
// Look: opaque dark frosted material, one surface. No Windows caption: an internally shaded top bar with
// the Octo tile, the pages as tabs (the selection is a drop of glass that flows between them) and
// minimise / zoom / close on the right (12-05: the boxed sidebar and the left-hand traffic lights
// went); a hero card per page, inset-grouped cards with a disclosure header, capsule controls
// (src\Modules\Ui\Mac*.cs), colours from Theme.Mac. Windows behaviour stays: drag by the top bar,
// resize at every edge, Aero snap, the Windows 11 snap layouts on the zoom button, Alt+F4 / Esc,
// rounded corners and shadow. Built in 96-dpi units; the form scales it
// (AutoScaleMode.Dpi) and every piece re-lays itself out from the scale it was given. The window always
// fits its screen's work area; closing with unsaved edits asks first (glass sheet: Don't Save /
// Cancel / Save). General > Appearance sets the glass level (live while the slider moves; back to the
// saved level if the window closes without saving).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed class SettingsWindow : Form, IMacCues, IMacFrame, IMacGlassWindow, IMacPaint
{
    static readonly Color Fg = Theme.Mac.Label, Dim = Theme.Mac.Label2, Bad = Theme.Mac.Red, Good = Theme.Mac.Green;
    /// The window runs alone (--settings): no resident app in this process reloads the ini after a save.
    internal static bool Standalone;

    const string H = MacUi.HeadMark;                    // H + "Mouse" = a section header in a pop-up list
    static readonly string[] MousePresets = { "hex-hold", "tap Enter", "tap Ctrl+Alt+S", "hold Ctrl+Win", "tap Ctrl+Win", "native", "none" };
    // the same presets as the list shows them (12-06, #3); octo.ini keeps the words above
    static readonly string[] MouseShown = { "Hex Hold", "Tap Enter", "Tap Ctrl+Alt+S", "Hold Ctrl+Win", "Tap Ctrl+Win", "Native", "None" };

    /// octo.ini's action text -> what the list shows ("hex-hold" -> "Hex Hold"); a custom action as typed.
    internal static string MouseShow(string ini)
    {
        string v = (ini ?? "").Trim();
        for (int i = 0; i < MousePresets.Length; i++) if (string.Equals(v, MousePresets[i], StringComparison.OrdinalIgnoreCase)) return MouseShown[i];
        return v;
    }

    /// What the list shows (or a typed action) -> octo.ini's text ("Hex Hold" -> "hex-hold").
    internal static string MouseIni(string shown)
    {
        string v = (shown ?? "").Trim();
        for (int i = 0; i < MouseShown.Length; i++) if (string.Equals(v, MouseShown[i], StringComparison.OrdinalIgnoreCase)) return MousePresets[i];
        return v;
    }

    /// A pad action as the lists show it (12-06, #3): the action word in Title Case, a key name as it
    /// is ("left-click" -> "Left Click", "tap MediaPlayPause" -> "Tap MediaPlayPause").
    internal static string ActionShow(string ini)
    {
        string v = (ini ?? "").Trim();
        if (v.Length == 0) return v;
        int sp = v.IndexOf(' ');
        string head = sp < 0 ? v : v.Substring(0, sp), tail = sp < 0 ? "" : v.Substring(sp);
        var sb = new System.Text.StringBuilder(v.Length);
        foreach (string part in head.Split('-'))
        {
            if (part.Length == 0) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(char.ToUpperInvariant(part[0])).Append(part.Substring(1));
        }
        return sb.Append(tail).ToString();
    }

    /// What a pad list shows (or a typed action) -> octo.ini's text: a preset's own words, a verb in
    /// lower case ("Tap Escape" -> "tap Escape"), anything else as typed.
    internal static string ActionIni(string shown)
    {
        string v = (shown ?? "").Trim();
        foreach (string k in PadPresets)
            if (!k.StartsWith(H) && string.Equals(ActionShow(k), v, StringComparison.OrdinalIgnoreCase)) return k;
        int sp = v.IndexOf(' ');
        if (sp > 0)
        {
            string verb = v.Substring(0, sp).ToLowerInvariant();
            if (verb == "tap" || verb == "hold" || verb == "repeat") return verb + v.Substring(sp);
        }
        return v;
    }

    // the pad presets as the lists show them; headers in Title Case
    static string[] padShown;
    static string[] PadShown
    {
        get
        {
            if (padShown != null) return padShown;
            var t = new string[PadPresets.Length];
            for (int i = 0; i < t.Length; i++)
                t[i] = PadPresets[i].StartsWith(H) ? H + UiText.Title(PadPresets[i].Substring(H.Length)) : ActionShow(PadPresets[i]);
            return padShown = t;
        }
    }

    /// What Settings can see and do in the running app (set by Program; null in the self-test and
    /// --render): the Kept list, Pause, the integration checks. 12-06 (#5, E3, E5).
    internal sealed class LiveHooks
    {
        public Func<bool> Paused;
        public Action<bool> SetPaused;
        public Func<KeptModes> Kept;
        public Action<string> Forget;
        public Func<Integrations.Line[]> Integrations;
    }
    internal static LiveHooks Live;
    static readonly string[] PadPresets =
    {
        "none",
        H + "Mouse", "left-click", "right-click", "middle-click", "precision", "find-pointer",
        H + "Keys", "tap Enter", "tap Escape", "tap Space", "tap Tab", "tap Alt+Tab", "tap Win+Tab", "tap Win+D", "tap Ctrl+Escape",
        "tap BrowserBack", "tap BrowserForward", "tap Win+Shift+Left", "tap Win+Shift+Right",
        H + "Media and volume", "tap MediaPlayPause", "tap MediaPreviousTrack", "tap MediaNextTrack", "tap VolumeMute", "repeat VolumeDown", "repeat VolumeUp",
        H + "Repeat while held", "repeat Up", "repeat Down", "repeat Left", "repeat Right", "repeat PageUp", "repeat PageDown",
        H + "Grip", "keyboard", "hex-hold", "flip-mode", "save-mode", "settings", "toggle", "pad-off", "couch", "keep-awake", "mute-mics", "maximize", "display-cycle", "show-desktop"
    };
    static readonly string[] QuickPresets =
    {
        "Screenshot | tap Win+Shift+S", "Record clip | tap Win+Alt+R", "Lossless Scaling | tap Ctrl+Alt+S", "Mute mics | mute-mics",
        "Close window | tap Alt+F4", "Task Manager | tap Ctrl+Shift+Escape", "Switch window | tap Alt+Tab", "Couch mode | couch",
        "Keep awake | keep-awake", "Find pointer | find-pointer", "Settings | settings", "Maximize | maximize", "Display mode | display-cycle",
        "Task View | tap Win+Tab", "Show desktop | show-desktop", "Precision | precision", "Pad mouse on/off | toggle", "Keyboard | keyboard", "Flip mode | flip-mode", "Save mode | save-mode", "(empty) | none"
    };
    static readonly Dictionary<string, string> PadLabels = new Dictionary<string, string>
    {
        { "a", "A" }, { "b", "B" }, { "x", "X" }, { "y", "Y" }, { "lb", "LB (left bumper)" }, { "rb", "RB (right bumper)" },
        { "lt", "LT (left trigger)" }, { "rt", "RT (right trigger)" }, { "up", "D-pad up" }, { "down", "D-pad down" },
        { "left", "D-pad left" }, { "right", "D-pad right" }, { "l3", "L3 (click left stick)" }, { "r3", "R3 (click right stick)" },
        { "view", "View (fires on release)" }, { "start", "Start (fires on release)" }, { "guide+double", "Double-tap Guide" }
    };

    // control widths (logical px, the visible field / button shape)
    const float WMouse = 220, WPad = 240, WQuick = 300, WList = 280, WHotkey = 180, WNumber = 64, WExe = 200;
    // the smallest window (logical px at 96 dpi; times the screen's scale, and never more than its work area)
    const int MinW = 560, MinH = 460;

    sealed class Field
    {
        public string Sec, Key, Original;    // Original: what the file has (Save writes only differences)
        public string Baseline;              // the value when the window opened / last saved (unsaved edits = differs)
        public Control Ctl;
        public Func<string> Value;
        public Func<string, string> Check;   // error text or null
    }

    sealed class AppRow
    {
        public string Fixed;                 // "@games" / "*" (not editable), else null
        public string Shown;                 // value shown when the window opened
        public MacTextField Exe;
        public MacPopup Mode;
        public MacRow Row;
    }

    /// A collapsible group: a card with a disclosure header (title, summary, chevron) and its rows.
    sealed class Group
    {
        public string Id, Title;
        public bool Open, Default;
        public MacCard Body;
    }

    const string RegKey = @"Software\Octo", RegValue = "SettingsGroups";

    readonly string iniPath;
    readonly List<Field> fields = new List<Field>();
    readonly List<Group> groups = new List<Group>();
    readonly Dictionary<string, bool> savedOpen = LoadGroups();
    readonly List<AppRow> appRows = new List<AppRow>();
    readonly Dictionary<string, string> appsOriginal = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly List<string> modes = new List<string>();
    readonly MacSurface body = new MacSurface();
    readonly MacToolbar toolbar = new MacToolbar();
    readonly MacBar bar = new MacBar();
    readonly List<MacPage> pages = new List<MacPage>();
    readonly List<MacNavItem> navs = new List<MacNavItem>();
    readonly Label status;
    readonly Font uiFont = Fonts.UiPt(9.75f, 400);       // 13 px at 100 %; WinForms scales it per screen
    MacCard appsCard;                                      // "Which mode each app gets"
    MacRow addRow;
    bool cues;                                             // keyboard navigation used: show focus rings
    bool active = true;                                    // window active: selections blue (grey when not)
    string appsBaseline = "";                              // app rules when the window opened / last saved
    int page = -1;                                         // the page shown
    Timer lightsPoll;                                      // hover of the window buttons (client + frame parts)
    MacGlassPicker glassPicker;                            // General > Appearance
    MacSwitch glassFollow;
    Timer glassLive;                                       // live glass while the slider moves (throttled)
    bool glassTouched;                                     // Glass.Configure ran with unsaved values
    bool glassValuesTouched;                               // round 8: a glass motion value moved live, not saved
    // round 8 (H9 12-07): the real quick menu / keyboard beside Settings while its "glass, advanced"
    // card is open, moving by itself with the values as they are now
    Group menuAdv, kbAdv, lastAdv;
    int glassPage = -1;
    string[] quickShown;
    QuickMenuOverlay previewQuick;
    KeyboardOverlay previewKb;
    Timer previewLater;
    Field glassField, followField, frostField;             // the Appearance values (unsaved = differ from the file)
    MacFrostPicker frostPicker;
    MacCard appearance;
    bool noAsk;                                            // CloseNoAsk: close without the save sheet
    MacSheet sheet;                                        // the save sheet while it is up
    bool sizeMove, fitPending;                             // inside a move / size loop; a DPI re-fit waits for its end

    static readonly string[] PageNames = { "Mouse Buttons", "Gamepad", "Pad Buttons", "General" };
    static readonly string[] PageIcons = { Theme.IcoMouse, Theme.IcoGamepad, Theme.IcoApps, Theme.IcoSettings };
    static readonly Color[] PageTiles = { Theme.Mac.Blue, Theme.Mac.Green, Theme.Mac.Orange, Theme.Mac.Gray };
    /// The bottom bar's hint, per page (only pages with editable preset lists have one).
    static readonly string[] PageHints = { "Pick from a list or type your own, e.g. tap Ctrl+Shift+T", null, "Pick from a list or type your own, e.g. tap Ctrl+Shift+T", null };

    /// The window icon: made once for the run and shared (a Form never disposes its Icon, so one per
    /// window leaked its GDI handles).
    static Icon windowIcon;
    static Icon WindowIcon
    {
        get
        {
            if (windowIcon == null)
                try { windowIcon = GripLogo.WindowIcon(); }
                catch (Exception) { try { windowIcon = TrayArt.Octo(TrayArt.Dictation, false, Color.Empty); } catch (Exception fx) { Fault.Note("settings icon", fx); } }
            return windowIcon;
        }
    }

    /// --render / QA: live glass ignores "follow Windows transparency" (renders must not depend on
    /// this PC's Windows setting).
    internal static bool GlassIgnoresWindows;

    /// QA only (offscreen harness): answers the save-changes sheet instead of showing it.
    internal static Func<SettingsWindow, MacSheetChoice> ConfirmHook = null;

    public SettingsWindow(string iniPath)
    {
        this.iniPath = iniPath;
        Text = "Grip Settings";
        SuspendLayout();                 // everything below is in 96-dpi units; the form scales it all at ResumeLayout
        ClientSize = new Size(800, 700);
        MinimumSize = new Size(MinW, MinH);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = MacAmbient.SettingsMaterial;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        ForeColor = Fg;
        Font = uiFont;
        KeyPreview = true;
        KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };
        if (WindowIcon != null) Icon = WindowIcon;

        var ini = Ini.Parse(File.Exists(iniPath) ? File.ReadAllText(iniPath) : "");
        var rules = ButtonRules.From(ini);
        modes.AddRange(rules.Order);
        ConfigureGlass(ini);             // the saved glass (the standalone window has no app to do it)

        // the top bar (identity, tabs, window buttons), the pages, the bottom bar
        toolbar.Dock = DockStyle.Top;
        toolbar.Height = (int)MacToolbar.Hh;
        toolbar.TabIndex = 0;
        body.Dock = DockStyle.Fill;
        body.TabIndex = 1;
        bar.Dock = DockStyle.Bottom;
        bar.Height = (int)MacBar.Hh;
        bar.TabIndex = 2;
        Controls.Add(body);
        Controls.Add(toolbar);
        Controls.Add(bar);
        status = bar.Status;

        BuildMouse(ini, rules);
        BuildPad(ini);
        BuildPadMap(ini);
        BuildGeneral(ini);

        for (int i = 0; i < PageNames.Length; i++)
        {
            int idx = i;
            var n = toolbar.Add(PageNames[i], PageIcons[i], PageTiles[i]);
            n.Picked += delegate { ShowPage(idx); };
            navs.Add(n);
        }
        toolbar.MouseMove += delegate { PollLights(); };
        toolbar.MouseDown += delegate(object s, MouseEventArgs e)
        {
            int li = e.Button == MouseButtons.Left ? toolbar.LightAt(e.Location) : -1;
            if (li == 0 || li == 1) toolbar.LightsDown = li;
        };
        toolbar.MouseUp += delegate(object s, MouseEventArgs e)
        {
            int was = toolbar.LightsDown;
            toolbar.LightsDown = -1;
            if (was < 0 || was > 1 || toolbar.LightAt(e.Location) != was) return;
            if (was == 0) Close();
            else WindowState = FormWindowState.Minimized;
        };
        // capture lost without a mouse-up (Alt+Tab, a dialog, the Start menu): no button stays pressed
        toolbar.MouseCaptureChanged += delegate { if (!toolbar.Capture && toolbar.LightsDown >= 0 && toolbar.LightsDown <= 1) toolbar.LightsDown = -1; };

        var close = new MacButton("Close", false, 80, MacUi.H);
        close.Click += delegate { Close(); };
        var save = new MacButton("Save", true, 80, MacUi.H);
        save.Click += delegate { Save(); };
        bar.AddButton(close);
        bar.AddButton(save);
        Func<int, int[]> column = delegate(int w)
        {
            int x, cw;
            if (pages.Count > 0) pages[0].ColumnIn(w, out x, out cw);
            else MacPage.Column(w, 1, out x, out cw);
            return new[] { x, cw };
        };
        bar.ColumnFor = column;
        toolbar.ColumnFor = column;
        bar.ContentOrigin = ContentOrigin;
        toolbar.ContentOrigin = ContentOrigin;
        AcceptButton = save;
        ShowPage(0);
        ActiveControl = navs[0];
        UpdateGlassUi();
        Glass.Changed += OnGlassChanged;
        // Designer order: declare the 96-dpi design size only now, so the form scales every control it
        // holds. Set first, it scaled itself while still empty and the rows stayed at 96-dpi sizes.
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(false);
        PerformLayout();
        RelayoutAll();
        Rebaseline();                    // what's shown now is "no unsaved changes"
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // At 150 % on a 1080p screen the scaled window is taller than the work area and its bottom
        // bar (Save / Close) would sit under the taskbar: shrink it to fit, and re-centre it.
        // (A window the caller placed itself, e.g. offscreen for --render, is never moved.)
        FitInto(Screen.FromControl(this).WorkingArea, StartPosition != FormStartPosition.Manual);
        RelayoutAll();                   // the form has scaled everything by now
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        MinimumSize = Size.Empty;        // the old scale's minimum must not stop the new, smaller size
        base.OnDpiChanged(e);            // dragged to a screen with another scale: WinForms rescales the controls
        var work = Screen.FromControl(this).WorkingArea;
        SetMinimum(work);
        // Re-fit only a normal window that is not being dragged: maximised, Windows sizes it (the fit
        // shrank it inside its own frame); mid-drag, a nudge would fight the pointer. Those re-fit
        // once they are normal / the drag ends.
        if (WindowState == FormWindowState.Normal && !sizeMove) RefitAfterDpi(work);
        else fitPending = true;
        RelayoutAll();
    }

    /// After a DPI change: shrunk to fit the work area if it is now too big (then kept inside it);
    /// a window that still fits stays where it was put.
    void RefitAfterDpi(Rectangle work)
    {
        fitPending = false;
        if (work.Width <= 0 || work.Height <= 0) return;
        var b = Bounds;
        if (b.Width <= work.Width && b.Height <= work.Height) return;
        var r = new Rectangle(b.X, b.Y, Math.Min(b.Width, work.Width), Math.Min(b.Height, work.Height));
        r.X = Math.Max(work.X, Math.Min(work.Right - r.Width, r.X));
        r.Y = Math.Max(work.Y, Math.Min(work.Bottom - r.Height, r.Y));
        Bounds = r;
    }

    /// The minimum size for this screen's scale (WinForms doesn't rescale it), never above work.
    void SetMinimum(Rectangle work)
    {
        if (work.Width <= 0 || work.Height <= 0) return;
        float k = DeviceDpi / 96f;
        MinimumSize = new Size(Math.Min((int)Math.Round(MinW * k), work.Width), Math.Min((int)Math.Round(MinH * k), work.Height));
    }

    /// Minimum size for this screen's scale, then the window shrunk to fit work (and re-centred in it
    /// when recentre and it had to shrink; else nudged inside it unless the caller placed the window
    /// itself).
    internal void FitInto(Rectangle work, bool recentre)
    {
        if (work.Width <= 0 || work.Height <= 0) return;
        SetMinimum(work);
        if (WindowState != FormWindowState.Normal) return;     // maximised / minimised: Windows owns the bounds
        var b = Bounds;
        var r = new Rectangle(b.X, b.Y, Math.Min(b.Width, work.Width), Math.Min(b.Height, work.Height));
        bool shrunk = r.Size != b.Size;
        if (recentre && shrunk)
        {
            r.X = work.X + (work.Width - r.Width) / 2;
            r.Y = work.Y + (work.Height - r.Height) / 2;
        }
        else if (StartPosition != FormStartPosition.Manual)
        {
            r.X = Math.Max(work.X, Math.Min(work.Right - r.Width, r.X));
            r.Y = Math.Max(work.Y, Math.Min(work.Bottom - r.Height, r.Y));
        }
        if (r != b) Bounds = r;
    }

    // ------------------------------------------------------------------ active / inactive, unsaved edits
    public bool WindowActive { get { return active; } }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        SetActive(true);
        if (previewLater != null && !sizeMove) previewLater.Stop();   // back before the timer: no hide-and-show
        UpdatePreview();
    }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); SetActive(false); PreviewSoon(); }

    void SetActive(bool on)
    {
        if (active == on) return;
        active = on;
        toolbar.Invalidate(true);        // the selection drop and the window buttons are quieter in an inactive window
    }

    /// Something differs from what the window opened with (or last saved).
    internal bool Dirty
    {
        get
        {
            foreach (var f in fields) if (f.Value() != f.Baseline) return true;
            return AppsSignature() != appsBaseline;
        }
    }

    void Rebaseline()
    {
        foreach (var f in fields) f.Baseline = f.Value();
        appsBaseline = AppsSignature();
    }

    /// The app rules as shown (rows without an exe name aren't rules yet).
    string AppsSignature()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var r in appRows)
        {
            string key = r.Fixed ?? (r.Exe != null ? r.Exe.Text.Trim() : "");
            if (key.Length == 0) continue;
            sb.Append(key).Append('=').Append(ModeOf(r.Mode)).Append('\n');
        }
        return sb.ToString();
    }

    /// Esc, Close, the red light, Alt+F4 or the taskbar's Close with unsaved edits: Don't Save / Cancel /
    /// Save (a minimised window comes back first, so the sheet shows over it). Save that fails
    /// validation keeps the window open on the bad field. Never asked: CloseNoAsk (the app exiting or
    /// restarting), Windows shutting down, Task Manager, Application.Exit.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!e.Cancel && !noAsk && sheet == null && e.CloseReason == CloseReason.UserClosing && Dirty)
        {
            MacSheetChoice choice;
            if (ConfirmHook != null) choice = ConfirmHook(this);
            else
                using (var sh = MacSheet.ForSave(DeviceDpi / 96f))
                {
                    sheet = sh;
                    try { choice = sh.Ask(this); }
                    finally { sheet = null; }
                }
            if (noAsk) choice = MacSheetChoice.DontSave;    // the app exited while the sheet was up
            if (choice == MacSheetChoice.Cancel) e.Cancel = true;
            else if (choice == MacSheetChoice.Save && !Save()) e.Cancel = true;
        }
        else if (sheet != null)
        {
            // closed again while the sheet is up: the sheet answers (Windows shutting down: Don't Save),
            // and the close already under way finishes
            if (e.CloseReason != CloseReason.UserClosing) { noAsk = true; sheet.Answer(MacSheetChoice.DontSave); }
            e.Cancel = true;
        }
        base.OnFormClosing(e);
        // (the drain is in OnFormClosed: FormClosing is also raised for a shutdown that may be called
        // off, and a window cloaked for a close that never came would stay unseen)
    }

    /// Closes without the save sheet, dropping unsaved edits (the saved glass comes back). For the app
    /// exiting or restarting. If the sheet is up, it is answered Don't Save and that close finishes.
    internal void CloseNoAsk()
    {
        if (IsDisposed) return;
        noAsk = true;
        if (sheet != null) { sheet.Answer(MacSheetChoice.DontSave); return; }
        if (IsHandleCreated) Close();
        else Dispose();
    }

    /// True while the Appearance slider / switch hold live glass that isn't saved: Glass.Configure from
    /// the ini would undo the preview (the app skips its hot-reload of the glass while this is true).
    internal bool GlassPreviewActive
    {
        get
        {
            if (!glassTouched || IsDisposed || glassField == null || followField == null) return false;
            return glassField.Value() != glassField.Original || followField.Value() != followField.Original ||
                   (frostField != null && frostField.Value() != frostField.Original);
        }
    }

    void RelayoutAll()
    {
        toolbar.Arrange();
        foreach (var p in pages) p.Arrange();
        bar.Arrange();
        toolbar.Invalidate(true);
        Edges();
    }

    // ------------------------------------------------------------------ window chrome
    const int WM_NCCALCSIZE = 0x0083, WM_NCMOUSEMOVE = 0x00A0, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2, WM_NCLBUTTONDBLCLK = 0x00A3, WM_PRINT = 0x0317,
              WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);

    /// The window is all client (no Windows caption or frame): WinForms must not add one when it sizes
    /// the window from a client size.
    protected override void SetClientSizeCore(int x, int y) { Size = new Size(x, y); }
    protected override Size SizeFromClientSize(Size clientSize) { return clientSize; }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Windows 11: dark, rounded corners, a quiet edge. The window is one opaque surface: no
        // system backdrop and no frame extension (WS_CAPTION stays: snap, Win+arrows and the
        // minimise animation need it; WM_NCCALCSIZE takes the caption's pixels for the client).
        MacChrome.Frame(Handle, false);
        MacChrome.GlassBackdrop(Handle, MacChrome.GlassOff);     // DWM backdrop NONE (said, not left to AUTO), no accent, no extension
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);   // NOSIZE|NOMOVE|NOZORDER|NOACTIVATE|FRAMECHANGED
        // liquid opening: there but unseen until its pour lands (OnShown)
        // (once: a handle made again later belongs to a window that is already up)
        if (Pours && !pourTried) { pourTried = true; cloaked = Liquid.On && WindowPour.Cloak(Handle, true); }
    }

    /// Settings is never glass (opaque since 12-05: a see-through window smeared while it scrolled
    /// and showed white edges while it was resized).
    public bool GlassLive { get { return false; } }

    // (the form itself shows only where no child is: between layouts, at the edge while resizing)
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        MacAmbient.Paint(e.Graphics, e.ClipRectangle, 0, 0, this);
    }
    void IMacPaint.PaintNow(PaintEventArgs e) { OnPaintBackground(e); }

    // ---- liquid motion (LiquidGhost): the window pours open and drains shut (the ghost carries
    // the window's own opaque picture; the desktop behind only bends at its rim while it moves)
    /// Set before the handle is made: this window opens and closes with liquid motion. (Tools and
    /// tests that show the window themselves leave it off.)
    internal bool Pours;
    bool cloaked, pourTried;
    internal bool CloakedForTest { get { return cloaked; } }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (cloaked) WindowPour.Open(this, Uncloak);
    }

    void Uncloak()
    {
        if (!cloaked) return;
        cloaked = false;
        if (IsHandleCreated && !IsDisposed) WindowPour.Cloak(Handle, false);
    }
    /// Self-test: Windows asks whether the window can close (a shutdown that may yet be called off).
    internal bool ClosingForTest(CloseReason why)
    {
        var e = new FormClosingEventArgs(why, false);
        OnFormClosing(e);
        return !e.Cancel;
    }


    // (no frame extension: nothing of Windows' shows through the window)
    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_NCCALCSIZE:
                // client = the whole window; maximised, the window hangs over the screen edge by its
                // (invisible) frame, so the client is clipped back to the work area of the monitor the
                // proposed rect is on (rgrc[0]: maximising onto another monitor lands there)
                if (IsZoomed(m.HWnd) && m.LParam != IntPtr.Zero)
                {
                    var proposed = (MacChrome.RECT)Marshal.PtrToStructure(m.LParam, typeof(MacChrome.RECT));
                    MacChrome.RECT r;
                    if (MacChrome.MaximizedRect(proposed, out r)) Marshal.StructureToPtr(r, m.LParam, false);
                }
                m.Result = IntPtr.Zero;
                return;
            case WM_ENTERSIZEMOVE:
                sizeMove = true;
                break;
            case WM_EXITSIZEMOVE:
                sizeMove = false;
                if (fitPending && WindowState == FormWindowState.Normal)
                {
                    RefitAfterDpi(Screen.FromControl(this).WorkingArea);
                    RelayoutAll();
                }
                break;
            case MacChrome.WM_NCHITTEST:
                m.Result = (IntPtr)HitTest(MacChrome.PointFrom(m.LParam));
                return;
            case WM_NCMOUSEMOVE:
                PollLights();
                break;
            case WM_NCLBUTTONDOWN:
                if ((int)m.WParam == MacChrome.HTMAXBUTTON) { toolbar.LightsDown = 2; PollLights(); m.Result = IntPtr.Zero; return; }
                break;
            case WM_NCLBUTTONUP:
                if ((int)m.WParam == MacChrome.HTMAXBUTTON)
                {
                    bool was = toolbar.LightsDown == 2;
                    toolbar.LightsDown = -1;
                    if (was) ToggleMax();
                    m.Result = IntPtr.Zero;
                    return;
                }
                break;
            case WM_NCLBUTTONDBLCLK:
                if ((int)m.WParam == MacChrome.HTMAXBUTTON) { m.Result = IntPtr.Zero; return; }
                break;
            case WM_PRINT:
                // DrawToBitmap / PrintWindow: there is no Windows frame to print (Windows would draw a
                // classic caption over the content from the window's styles)
                m.LParam = (IntPtr)((long)m.LParam & ~0x02L /*PRF_NONCLIENT*/);
                break;
        }
        base.WndProc(ref m);
    }

    /// What the point (screen px) is: a resize edge, the caption (the top bar, apart from its tabs and
    /// buttons), the zoom button (Windows 11 shows its snap layouts there), or client.
    internal int HitTest(Point screen)
    {
        if (!IsHandleCreated) return MacChrome.HTCLIENT;
        Point p = PointToClient(screen);
        if (WindowState == FormWindowState.Normal)
        {
            int z = MacChrome.EdgeZone(ClientSize, p, DeviceDpi / 96f);
            if (z != MacChrome.HTCLIENT) return z;
        }
        if (toolbar.Bounds.Contains(p))
        {
            var sp = new Point(p.X - toolbar.Left, p.Y - toolbar.Top);
            int li = toolbar.LightAt(sp);
            if (li == 2) return MacChrome.HTMAXBUTTON;
            if (li >= 0) return MacChrome.HTCLIENT;           // close / minimise: the bar handles them
            foreach (var n in navs) if (n.Bounds.Contains(sp)) return MacChrome.HTCLIENT;     // a tab
            return MacChrome.HTCAPTION;
        }
        return MacChrome.HTCLIENT;
    }

    public bool OwnsPoint(Point screen) { return HitTest(screen) != MacChrome.HTCLIENT; }

    void ToggleMax() { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; }

    /// Window-button hover: close and minimise are client, the zoom button is frame, so a short poll
    /// follows the pointer across both.
    void PollLights()
    {
        if (lightsPoll == null)
        {
            lightsPoll = new Timer { Interval = 33 };
            lightsPoll.Tick += delegate { UpdateLights(); };
        }
        UpdateLights();
        if (toolbar.LightsHot || toolbar.LightsDown >= 0) lightsPoll.Start();
    }

    void UpdateLights()
    {
        int over = -1;
        if (hoverForRender >= -1) over = hoverForRender;
        else if (IsHandleCreated && Visible && WindowState != FormWindowState.Minimized)
            over = toolbar.LightAt(toolbar.PointToClient(Cursor.Position));
        toolbar.LightsHover = over;
        if (toolbar.LightsDown == 2 && (Control.MouseButtons & MouseButtons.Left) == 0) toolbar.LightsDown = -1;
        if (over < 0 && toolbar.LightsDown < 0 && lightsPoll != null) lightsPoll.Stop();
    }

    protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); PreviewMoved(); }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PreviewMoved();
        Invalidate(true); // repaint newly exposed child margins, never reuse a translucent frame
        if (toolbar.IsHandleCreated) toolbar.Invalidate(Rectangle.Inflate(toolbar.LightsRect, 8, 8));   // zoom glyph: zoom / restore
        // restored after the scale changed while it was maximised: the re-fit it skipped
        if (fitPending && !sizeMove && WindowState == FormWindowState.Normal && IsHandleCreated)
            BeginInvoke((Action)delegate
            {
                if (IsDisposed || !fitPending || sizeMove || WindowState != FormWindowState.Normal) return;
                RefitAfterDpi(Screen.FromControl(this).WorkingArea);
                RelayoutAll();
            });
    }

    /// --render / QA: a window button hovered (0 close, 1 minimise, 2 zoom; -1 none), optionally one pressed.
    internal void LightsForRender(int hot, int down) { hoverForRender = hot < 0 && down < 0 ? -2 : hot; toolbar.LightsHover = hot; toolbar.LightsDown = down; }
    int hoverForRender = -2;                               // -2: follow the pointer

    /// --render / QA: paint as the active (or inactive) window.
    internal void ActiveForRender(bool on) { SetActive(on); Invalidate(true); }

    /// --render: shown offscreen and see-through, the window must never take focus from the user.
    internal static bool RenderMode;
    protected override bool ShowWithoutActivation { get { return RenderMode || Opacity <= 0; } }

    /// --render / QA: full re-layout after a scale or size change.
    internal void RelayoutForRender() { RelayoutAll(); }

    internal MacToolbar Toolbar { get { return toolbar; } }
    internal MacNavItem NavForTest(int i) { return navs[i]; }
    /// Proof runs: a status message, as a save shows one.
    internal void Say(string text) { Say(text, Good); }
    internal MacBar Bar { get { return bar; } }
    internal MacSurface Body { get { return body; } }
    internal MacPage Page(int i) { return pages[i]; }
    internal bool LiveBackdrop { get { return false; } }
    public int PageCount { get { return pages.Count; } }

    public void ShowPage(int i)
    {
        if (i < 0 || i >= pages.Count) return;
        bool switched = page != i && page >= 0;
        page = i;
        bool navFocused = false;
        foreach (var n in navs) if (n.Focused) navFocused = true;
        for (int k = 0; k < pages.Count; k++) pages[k].Visible = k == i;
        if (switched) pages[i].ComeIn();
        toolbar.Title = pages[i].Title;
        Say(i < PageHints.Length ? PageHints[i] : null, Dim);     // a page's hint, or nothing (messages last until the next page)
        Edges();
        for (int k = 0; k < navs.Count; k++)
        {
            navs[k].Selected = k == i;
            navs[k].TabStop = k == i;            // the tabs are one tab stop; arrows move along them
        }
        toolbar.Select(i);
        if (navFocused && i < navs.Count && !navs[i].Focused) navs[i].Focus();
        UpdatePreview();
    }

    /// Focus rings are for keyboard use: hidden until Tab or an arrow key moves around this window.
    public bool KeyboardCues { get { return cues; } }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys k = keyData & Keys.KeyCode;
        if (!cues && (msg.Msg == 0x0100 || msg.Msg == 0x0104) &&
            (k == Keys.Tab || k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right))
        {
            cues = true;
            Invalidate(true);
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// Borderless bars; the page owns the progressively blurred edge strips.
    void Edges()
    {
        if (page < 0 || page >= pages.Count) return;
        // Content dissolves through the page's edge strips, not a separator or darker bar.
        toolbar.Edge = 0;
        bar.Edge = 0;
    }

    /// Where the page content's (0, 0) is in the window before any scrolling: the bars paint the same
    /// backdrop from there, so the window is one surface while the page is at its top. They do not
    /// follow the scroll. Opaque Settings uses the same fixed material everywhere; only content fades.
    Point ContentOrigin()
    {
        if (page < 0 || page >= pages.Count) return Point.Empty;
        return MacGlassBar.InWindow(pages[page]);
    }

    // ------------------------------------------------------------------ building blocks
    /// Page `index` (sidebar order): hero card with its icon tile, name and what it is for.
    MacPage NewPage(int index, string title, string sub)
    {
        var p = new MacPage { Dock = DockStyle.Fill, Visible = false };
        p.SetTitle(UiText.Title(title), Lg.HasPadGlyph(sub) ? sub : UiText.Sentence(sub), PageIcons[index], PageTiles[index]);   // a line starting with a pad symbol keeps its case
        p.Scrolled += delegate { if (pages.IndexOf(p) == page) Edges(); };
        body.Controls.Add(p);
        pages.Add(p);
        return p;
    }

    /// A collapsible group on page p. `open` is the default; a saved open/closed state wins.
    MacCard AddGroup(MacPage p, string page, string title, string sub, bool open)
    {
        var g = new Group { Id = page + "/" + title, Title = title, Default = open };
        bool saved;
        g.Open = savedOpen.TryGetValue(g.Id, out saved) ? saved : open;
        g.Body = new MacCard(UiText.Title(title), UiText.Sentence(sub));
        g.Body.Summary = delegate
        {
            int n = 0;
            foreach (var f in fields) if (g.Body.Contains(f.Ctl)) n++;
            return n == 0 ? null : n + (n == 1 ? " setting" : " settings");
        };
        g.Body.HeaderClick += delegate { SetOpen(g, !g.Open, true, true); };
        p.AddCard(g.Body);
        groups.Add(g);
        Apply(g, false);
        return g.Body;
    }

    void Apply(Group g, bool animate)
    {
        g.Body.SetOpen(g.Open, animate);
        g.Body.AccessibleName = g.Title + " group";
        g.Body.AccessibleDescription = g.Open ? "expanded" : "collapsed";
    }

    void SetOpen(Group g, bool open, bool remember) { SetOpen(g, open, remember, false); }

    void SetOpen(Group g, bool open, bool remember, bool animate)
    {
        if (g.Open == open) return;
        g.Open = open;
        Apply(g, animate);
        if (remember) SaveGroups();
        if (open && (g == menuAdv || g == kbAdv)) lastAdv = g;
        UpdatePreview();
    }

    /// Groups back to their defaults, not remembered (for --render).
    public void DefaultGroups() { foreach (var g in groups) SetOpen(g, g.Default, false); }

    /// Tests: Save, as the button does.
    internal bool SaveForTest() { return Save(); }

    /// Tests: the control bound to [sec] key, or null.
    internal Control ControlFor(string sec, string key)
    {
        foreach (var f in fields) if (f.Sec == sec && f.Key == key) return f.Ctl;
        return null;
    }

    /// --render / tests: one group open or closed (nothing remembered, no animation).
    internal void OpenGroupForRender(string title, bool open)
    {
        foreach (var g in groups) if (g.Title == title) SetOpen(g, open, false);
    }

    static Dictionary<string, bool> LoadGroups()
    {
        var d = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegKey))
            {
                string v = key == null ? null : key.GetValue(RegValue) as string;
                if (v != null)
                    foreach (string part in v.Split('|'))
                    {
                        int eq = part.LastIndexOf('=');
                        if (eq > 0) d[part.Substring(0, eq)] = part.Substring(eq + 1) == "1";
                    }
            }
        }
        catch (Exception fx) { Fault.Note("settings registry", fx); }
        return d;
    }

    void SaveGroups()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var g in groups) sb.Append(sb.Length > 0 ? "|" : "").Append(g.Id).Append('=').Append(g.Open ? "1" : "0");
        try { using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RegKey)) key.SetValue(RegValue, sb.ToString()); }
        catch (Exception ex) { Log.Write("settings", "couldn't remember groups: " + ex.Message); }
    }

    /// Brings a control into view: its page, its group opened, scrolled to, focused.
    void Reveal(Control c)
    {
        for (int i = 0; i < pages.Count; i++)
        {
            if (!pages[i].Contains(c)) continue;
            ShowPage(i);
            foreach (var g in groups) if (!g.Open && g.Body.Contains(c)) SetOpen(g, true, true);
            pages[i].ScrollIntoView(c, true);
        }
        c.Focus();
    }

    /// Red text / edge on a field that failed validation (or back to normal).
    static void Mark(Control c, bool bad)
    {
        var m = c as MacControl;
        if (m != null) m.Invalid = bad;
        else if (!(c is CheckBox)) c.ForeColor = bad ? Bad : Fg;
    }

    MacRow Row(MacCard card, string label, string hint, Control c)
    {
        label = UiText.Title(label);                // 12-06 (#3): Title Case labels, hints start with a capital
        hint = UiText.Sentence(hint);
        MacUi.Name(c, label, hint);                 // screen readers / Narrator read the row's label
        return card.AddRow(label, hint, c);
    }

    /// A row with a second control at the far right (round 8: a slider and its number).
    MacRow Row(MacCard card, string label, string hint, Control c, Control trail)
    {
        label = UiText.Title(label);
        hint = UiText.Sentence(hint);
        MacUi.Name(c, label, hint);
        MacUi.Name(trail, label + " value", null);
        return card.Insert(-1, new MacRow { Label = label, Hint = hint, Ctl = c, Trail = trail });
    }

    /// An editable preset list: pick one or type your own.
    MacCombo Presets(string[] items, string value, float width) { return new MacCombo(items, value, width); }

    /// A fixed choice list (a value the file has that isn't in the list is kept and shown).
    MacPopup Choice(string[] items, string value, float minWidth)
    {
        var p = new MacPopup(items, minWidth);
        int i = MacUi.IndexOf(p.Items, value);
        if (i < 0 && !string.IsNullOrEmpty(value)) { p.Items.Add(value); i = p.Items.Count - 1; }   // keep what the file says
        p.SelectedIndex = i >= 0 ? i : (items.Length > 0 ? 0 : -1);
        p.Size = p.Preferred;
        return p;
    }

    MacNumber Number(int value, int min, int max, int step) { return new MacNumber(value, min, max, step, WNumber); }

    MacTextField Box(string value, float width) { return new MacTextField(value, width); }

    /// An On/Off switch (a CheckBox underneath: same Checked value, Space toggles it).
    MacSwitch Check(bool value) { return new MacSwitch(value); }

    /// Every typed value (free text, presets, quick-menu slots) is also checked for " #" / " ;",
    /// which octo.ini would read back as the start of a comment.
    Field Bind(string sec, string key, string original, Control c, Func<string> value, Func<string, string> check)
    {
        if (c is MacTextField && !(c is MacNumber)) check = Both(CheckComment, check);
        var f = new Field { Sec = sec, Key = key, Original = original, Ctl = c, Value = value, Check = check };
        fields.Add(f);
        return f;
    }

    static Func<string, string> Both(Func<string, string> first, Func<string, string> then)
    {
        if (then == null) return first;
        return delegate(string v) { return first(v) ?? then(v); };
    }

    /// Error text when octo.ini would cut v short: a "#" or ";" at the start or after a space starts
    /// a comment there (Ini.StripComment), so "Headset Mic #2" would read back as "Headset Mic".
    internal static string CheckComment(string v)
    {
        if (string.IsNullOrEmpty(v)) return null;
        for (int i = 0; i < v.Length; i++)
            if ((v[i] == '#' || v[i] == ';') && (i == 0 || char.IsWhiteSpace(v[i - 1])))
                return (i == 0 ? "a leading \"" : "a space before \"") + v[i] + "\" starts a comment in octo.ini";
        return null;
    }

    static string OnOff(bool b) { return b ? "on" : "off"; }

    void BoolRow(MacCard p, Ini ini, string sec, string key, bool dflt, string label, string hint)
    {
        bool v = ini.GetBool(sec, key, dflt);
        var cb = Check(v);
        Bind(sec, key, OnOff(v), cb, delegate { return OnOff(cb.Checked); }, null);
        Row(p, label, hint, cb);
    }

    void IntRow(MacCard p, Ini ini, string sec, string key, int dflt, int min, int max, int step, string label, string hint)
    {
        int v = ini.GetInt(sec, key, dflt, min, max);
        var n = Number(v, min, max, step);
        Bind(sec, key, v.ToString(), n, delegate { return n.Value.ToString(); }, null);
        Row(p, label, hint, n);
    }

    void TextRow(MacCard p, Ini ini, string sec, string key, string dflt, float width, string label, string hint, Func<string, string> check)
    {
        string v = ini.Get(sec, key, dflt);
        var t = Box(v, width);
        Bind(sec, key, v, t, delegate { return t.Text.Trim(); }, check);
        Row(p, label, hint, t);
    }

    /// A decimal number with a stepper (0.1 a step; "." as the point, like the ini). Untouched, the
    /// file's own spelling is kept, so opening and saving never rewrites "2.25" as "2.3" or "1" as "1.0".
    void DecimalRow(MacCard p, Ini ini, string sec, string key, string dflt, decimal min, decimal max, string label, string hint)
    {
        string v = ini.Get(sec, key, dflt);
        decimal d;
        if (!MacNumber.TryParse(v, out d)) MacNumber.TryParse(dflt, out d);
        int places = Math.Max(1, Math.Min(2, MacNumber.PlacesIn(v)));
        var n = new MacNumber(d, min, max, 0.1m, places, WNumber);
        string shown = n.ValueText;
        Bind(sec, key, v, n, delegate { string now = n.ValueText; return now == shown ? v : now; }, null);
        Row(p, label, hint, n);
    }

    // ------------------------------------------------------------------ glass motion (round 7)
    static readonly string[][] GlassCaps = { new[] { "Still", "Splashy" }, new[] { "Water", "Honey" }, new[] { "None", "Bright" } };

    /// The value as the file has it, or its default, spelled as Settings writes it.
    static string GlassOriginal(Ini ini, GlassSet set, int i)
    {
        string raw = ini.Get("glass", set.Prefix + GlassValues.All[i].Key, null);
        return string.IsNullOrEmpty(raw) ? GlassSet.Format(i, GlassValues.All[i].Default) : raw.Trim();
    }

    /// Jiggle / Texture / Highlight for one set: sliders, saved to [glass] <prefix><key>.
    void GlassMain(MacCard card, Ini ini, GlassSet set, string who)
    {
        for (int i = 0; i < 3; i++)
        {
            var v = GlassValues.All[i];
            string original = GlassOriginal(ini, set, i);
            int now = (int)Math.Round(GlassValues.Parse(original, v));
            var sl = new MacSlider(now, (int)v.Min, (int)v.Max, MacGlassPicker.SliderW, GlassCaps[i][0], GlassCaps[i][1]);
            var n = new MacNumber(now, (int)v.Min, (int)v.Max, 1, WNumber);
            Bind("glass", set.Prefix + v.Key, original, sl, delegate { return sl.Value == now ? original : sl.Value.ToString(); }, null);
            Row(card, who + " " + v.Label.ToLowerInvariant(), v.Hint, sl, n);
            Pair(set, i, sl, n);
        }
    }

    /// Round 8 (H9 12-07): a glass value's slider and number move together (slider step = the value's
    /// step), and either one changes the live value at once: the quick menu and keyboard show it
    /// before Save (closing without saving puts the file's values back).
    void Pair(GlassSet set, int i, MacSlider sl, MacNumber n)
    {
        var v = GlassValues.All[i];
        bool sync = false;
        sl.ValueChanged += delegate
        {
            if (sync) return;
            sync = true;
            decimal d = (decimal)v.Min + sl.Value * (decimal)v.Step;
            n.Number = d;
            sync = false;
            LiveValue(set, i, (float)n.Number);
        };
        n.TextChanged += delegate
        {
            if (sync) return;
            decimal d = n.Number;                      // (what's typed, clamped; an empty box keeps the last value)
            sync = true;
            sl.Value = SliderStep(v, (float)d);
            sync = false;
            LiveValue(set, i, (float)d);
        };
    }

    /// A value as a slider position: steps of the value's own step from its minimum.
    internal static int SliderStep(GlassValue v, float x)
    {
        return (int)Math.Round((Math.Max(v.Min, Math.Min(v.Max, x)) - v.Min) / v.Step);
    }

    /// How many slider steps a value has.
    internal static int SliderSteps(GlassValue v) { return Math.Max(1, (int)Math.Round((v.Max - v.Min) / v.Step)); }

    void LiveValue(GlassSet set, int i, float x)
    {
        if (set.V[i] == x) return;
        set.V[i] = x;
        glassValuesTouched = true;
    }

    /// True while the glass motion values in use are Settings' unsaved ones (the app skips loading
    /// [glass] from the ini then, so its own ini writes don't undo the preview).
    internal bool GlassValuesLive { get { return glassValuesTouched && !IsDisposed; } }

    /// Back to the glass motion values octo.ini has.
    internal void RestoreGlassValues()
    {
        if (!glassValuesTouched) return;
        glassValuesTouched = false;
        try { GlassValues.Load(Ini.Parse(File.Exists(iniPath) ? File.ReadAllText(iniPath) : "")); }
        catch (Exception ex) { Log.Write("settings", "glass values restore: " + ex.Message); }
    }

    /// Every finer value of one set, in a collapsed card, with Reset (back to the mockup's defaults).
    Group GlassAdvanced(MacPage p, string P, Ini ini, GlassSet set, string title)
    {
        var b = AddGroup(p, P, title, "The values behind Jiggle, Texture and Highlight. Reset puts them all back. While this is open the real one shows beside Settings.", false);
        var g = groups[groups.Count - 1];
        var nums = new MacNumber[GlassValues.All.Length];
        string group = null;
        for (int i = 3; i < GlassValues.All.Length; i++)
        {
            var v = GlassValues.All[i];
            string original = GlassOriginal(ini, set, i);
            float now = GlassValues.Parse(original, v);
            var n = new MacNumber((decimal)now, (decimal)v.Min, (decimal)v.Max, (decimal)v.Step, v.Places, WNumber);
            var sl = new MacSlider(SliderStep(v, now), 0, SliderSteps(v), AdvSliderW, GlassSet.Format(i, v.Min), GlassSet.Format(i, v.Max));
            string shown = n.ValueText;
            nums[i] = n;
            Bind("glass", set.Prefix + v.Key, original, n, delegate { string t = n.ValueText; return t == shown ? original : t; }, null);
            Row(b, (v.Group != group ? v.Group + ": " : "") + v.Label, v.Hint, sl, n);
            Pair(set, i, sl, n);
            group = v.Group;
        }
        var reset = new MacButton("Reset", false, 0, MacUi.H);
        reset.Click += delegate
        {
            for (int i = 3; i < nums.Length; i++) nums[i].Number = (decimal)GlassValues.All[i].Default;
        };
        Row(b, "Reset to defaults", "Saved when you press Save", reset);
        return g;
    }

    /// The advanced cards' sliders (narrower than the main three: the number sits beside each).
    const float AdvSliderW = 170;

    // ------------------------------------------------------------------ live preview (round 8)
    /// Round 8 (H9 12-07): while a "glass, advanced" card is open on its page and Settings is the
    /// active window, the real quick menu / keyboard shows beside Settings (left of it when it fits),
    /// moving by itself with the values as they are now. The card opened last wins when both are open.
    void UpdatePreview()
    {
        if (IsDisposed || menuAdv == null || kbAdv == null) return;
        bool here = page == glassPage && Visible && WindowState != FormWindowState.Minimized && !sizeMove &&
                    (active || Form.ActiveForm != null) && (previewLater == null || !previewLater.Enabled);
        Group want = null;
        if (here)
        {
            if (lastAdv != null && lastAdv.Open) want = lastAdv;
            else if (menuAdv.Open) want = menuAdv;
            else if (kbAdv.Open) want = kbAdv;
            // no room beside Settings (maximised, or a wide window on a small screen): none, rather than
            // one over the very values being changed
            if (want != null && !RoomBeside(want == menuAdv ? QuickMenuOverlay.PreviewSize(Bounds) : KeyboardOverlay.PreviewSize(Bounds))) want = null;
        }
        try
        {
            if (want == menuAdv)
            {
                if (previewQuick == null || previewQuick.IsDisposed)
                {
                    previewQuick = new QuickMenuOverlay { Demo = true };
                    previewQuick.DemoLabels(quickShown ?? new string[8]);
                }
                previewQuick.Beside = Bounds;
                if (!previewQuick.Showing) previewQuick.ShowAt();
            }
            else if (previewQuick != null && previewQuick.Showing) previewQuick.HideAnimated();
            if (want == kbAdv)
            {
                if (previewKb == null || previewKb.IsDisposed) previewKb = new KeyboardOverlay { Demo = true };
                previewKb.Beside = Bounds;
                if (!previewKb.Showing) previewKb.ShowAt();
            }
            else if (previewKb != null && previewKb.Showing) previewKb.HideAnimated();
        }
        catch (Exception ex) { Fault.Note("settings preview", ex); }
    }

    /// Room for a preview this big left or right of Settings on its screen.
    bool RoomBeside(Size s)
    {
        if (WindowState != FormWindowState.Normal) return false;
        var wa = Screen.FromRectangle(Bounds).WorkingArea;
        return Bounds.Left - wa.Left >= s.Width || wa.Right - Bounds.Right >= s.Width;
    }

    /// Settings moved or changed size: the preview goes at once and comes back where it should be
    /// once the window has stood still a moment.
    void PreviewMoved()
    {
        if (menuAdv == null) return;
        bool up = (previewQuick != null && previewQuick.Showing) || (previewKb != null && previewKb.Showing);
        if (!up && (previewLater == null || !previewLater.Enabled)) return;
        if (previewQuick != null) previewQuick.HideNow();
        if (previewKb != null) previewKb.HideNow();
        PreviewSoon();
    }

    /// UpdatePreview a moment from now (after a move; after another window took the focus).
    void PreviewSoon()
    {
        if (menuAdv == null || IsDisposed) return;
        if (previewLater == null)
        {
            previewLater = new Timer { Interval = 300 };
            previewLater.Tick += delegate
            {
                if (sizeMove) return;                    // still being dragged: wait for it to stop
                previewLater.Stop();
                UpdatePreview();
            };
        }
        previewLater.Stop();
        previewLater.Start();
    }

    void ClosePreview()
    {
        if (previewLater != null) { previewLater.Stop(); previewLater.Dispose(); previewLater = null; }
        if (previewQuick != null) { previewQuick.HideNow(); previewQuick.Dispose(); previewQuick = null; }
        if (previewKb != null) { previewKb.HideNow(); previewKb.Dispose(); previewKb = null; }
    }

    /// Tests: the preview windows (null when never shown).
    internal QuickMenuOverlay PreviewQuick { get { return previewQuick; } }
    internal KeyboardOverlay PreviewKb { get { return previewKb; } }
    internal void UpdatePreviewForTest() { UpdatePreview(); }

    const string PerModeShown = "Per Mode";
    static string BackShow(string ini) { return string.Equals((ini ?? "").Trim(), ButtonRules.PerMode, StringComparison.OrdinalIgnoreCase) ? PerModeShown : MouseShow(ini); }
    static string BackIni(string shown) { return string.Equals((shown ?? "").Trim(), PerModeShown, StringComparison.OrdinalIgnoreCase) ? ButtonRules.PerMode : MouseIni(shown); }

    static string CheckButtonAction(string v) { string e; return ButtonAction.Parse(v, out e) == null ? e : null; }
    static string CheckPadAction(string v) { string e; return PadAction.Parse(v, out e) == null ? e : null; }
    static string CheckHotkey(string v)
    {
        if (v.Length == 0 || v.Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
        uint m, k;
        return KeyCombo.TryParseHotkey(v, out m, out k) ? null : "not a hotkey: \"" + v + "\"";
    }

    // ------------------------------------------------------------------ pages
    void BuildMouse(Ini ini, ButtonRules rules)
    {
        const string P = "Mouse buttons", G = "general";
        var p = NewPage(0, "Mouse buttons", "What the Keychron Forward and Back buttons do, and which app gets which mode.");
        var b = AddGroup(p, P, "Side buttons", "What Forward and Back do in each mode. Insert flips the mode for the app in front.", true);
        if (Live != null && Live.Paused != null)
        {
            // moved here from the tray (E3): applies at once, like the tray item did
            var pause = Check(Live.Paused());
            pause.CheckedChanged += delegate { if (Live != null && Live.SetPaused != null) Live.SetPaused(pause.Checked); };
            Row(b, "Pause side buttons", "Back and Forward do what the mouse sends. Applies at once", pause);
        }
        {
            // round 8 (H9 12-07): Back is Enter in every mode unless this says otherwise ("Per Mode" = the
            // rows below)
            string cur = ini.Get(ButtonRules.BackSection, ButtonRules.BackKey, ButtonRules.BackDefault);
            var items = new string[MouseShown.Length + 1];
            Array.Copy(MouseShown, items, MouseShown.Length);
            items[MouseShown.Length] = PerModeShown;
            string shownAtStart = BackShow(cur);
            var cb = Presets(items, shownAtStart, WMouse);
            Bind(ButtonRules.BackSection, ButtonRules.BackKey, cur, cb, delegate { string t = cb.Text.Trim(); return t == shownAtStart ? cur : BackIni(t); },
                 delegate(string v) { return string.Equals(v, ButtonRules.PerMode, StringComparison.OrdinalIgnoreCase) ? null : CheckButtonAction(v); });
            Row(b, "Back button", "In every mode but pass-through. Per Mode = each mode's own Back below", cb);
        }
        foreach (string m in rules.Order)
        {
            var def = rules.Modes[m];
            foreach (string which in new[] { "forward", "back" })
            {
                // a mode's own Back as the file has it (rules has it replaced by the Back button's action)
                string own = ini.Get("modes", m + "." + which, null);
                string cur = own ?? (which == "forward" ? def.Forward.Text : rules.BackAll != null && !ButtonRules.IsPassThrough(m) ? "native" : def.Back.Text);
                var cb = Presets(MouseShown, MouseShow(cur), WMouse);
                // shown friendly, saved as octo.ini's words; untouched, the file's own spelling stays
                string shownAtStart = MouseShow(cur);
                Bind("modes", m + "." + which, cur, cb, delegate { string t = cb.Text.Trim(); return t == shownAtStart ? cur : MouseIni(t); }, CheckButtonAction);
                // (a mode named "off" shows as Pass-through: the buttons do what the mouse sends unless you set them here)
                Row(b, Buttons.Title(m) + ": " + which, string.Equals(m, "off", StringComparison.OrdinalIgnoreCase) && which == "forward"
                    ? "Named \"off\" in octo.ini. Native = the mouse's own Back / Forward"
                    : which == "back" && !ButtonRules.IsPassThrough(m) ? "Used when Back button is Per Mode" : null, cb);
            }
        }

        appsCard = AddGroup(p, P, "Presets", "Which mode each app always gets. Games = anything in a game library folder. Everything else = the fallback.", true);
        appsCard.Summary = delegate { int n = appRows.Count; return n + (n == 1 ? " preset" : " presets"); };
        foreach (var kv in ini.Section("apps")) appsOriginal[kv.Key] = kv.Value;
        foreach (var kv in ini.Section("apps"))
            if (!IsFixed(kv.Key)) AddAppRow(kv.Key, kv.Value, null);
        AddAppRow("", ini.Get("apps", "@games", "scaling"), "@games");
        AddAppRow("", ini.Get("apps", "*", modes.Count > 0 ? modes[0] : "dictation"), "*");
        var add = new MacButton("+ Add App", false, 0, MacUi.H);
        add.AccessibleName = "Add app preset";
        add.Click += delegate
        {
            var r = AddAppRow("", modes.Count > 0 ? modes[0] : "", null, appRows.Count - 2);
            r.Exe.Focus();
        };
        addRow = appsCard.Insert(-1, new MacRow { Lead = add });
        BuildKept(p, P);

        b = AddGroup(p, P, "Hotkeys and click chord", null, false);
        TextRow(b, ini, G, "flip_key", "Insert", WHotkey, "Flip mode hotkey", "Next mode for the app in front", CheckHotkey);
        TextRow(b, ini, G, "pin_key", "Ctrl+Shift+Insert", WHotkey, "Save mode hotkey", "Saves the current mode for this app", CheckHotkey);
        BoolRow(b, ini, G, "chord", true, "Left+Right click flips mode", null);
        IntRow(b, ini, G, "chord_ms", 80, 20, 150, 5, "Left+Right window", "Milliseconds between the two clicks");
        BoolRow(b, ini, G, "chord_fullscreen", false, "Left+Right also in fullscreen apps", null);

        b = AddGroup(p, P, "Hex dictation", null, false);
        IntRow(b, ini, G, "hex_cancel_ms", 250, 0, 3000, 25, "Hex cancel threshold", "A shorter hold cancels, in milliseconds");
    }

    static bool IsFixed(string key) { return key == "*" || string.Equals(key, "@games", StringComparison.OrdinalIgnoreCase); }

    // the modes as the lists show them ("Dictation"); octo.ini keeps "dictation" (12-06, #3)
    string[] ModeTitles()
    {
        var t = new string[modes.Count];
        for (int i = 0; i < t.Length; i++) t[i] = Buttons.Title(modes[i]);
        return t;
    }

    string ModeTitle(string mode)
    {
        foreach (string m in modes) if (string.Equals(m, mode, StringComparison.OrdinalIgnoreCase)) return Buttons.Title(m);
        return mode;
    }

    /// The ini name of the mode a list shows ("Dictation" -> "dictation"); a value the file had that
    /// isn't a mode stays as it was.
    string ModeOf(MacPopup p)
    {
        string shown = p.SelectedItem ?? "";
        foreach (string m in modes) if (shown == Buttons.Title(m)) return m;
        return shown;
    }

    /// Mouse buttons > Kept (E5): apps without a preset and the mode they were last on (#8).
    /// Save adds a preset row (written with Save, like typing one); Forget drops it at once.
    void BuildKept(MacPage p, string P)
    {
        KeptModes kept = Live != null && Live.Kept != null ? Live.Kept() : null;
        if (kept == null || kept.Count == 0) return;
        var card = AddGroup(p, P, "Auto", "Apps without a preset get the mode they were last on.", true);
        card.Summary = delegate { int n = kept.Count; return n + (n == 1 ? " app" : " apps"); };
        foreach (string a in kept.Apps)
        {
            string app = a, mode = kept.Get(a);
            if (mode == null) continue;
            var row = new MacRow { Label = kept.NameOf(app), Hint = "Last on " + Buttons.Title(mode) };
            var save = new MacButton("Save", true, 0, MacUi.H);
            save.AccessibleName = "Save " + Buttons.Title(mode) + " for " + kept.NameOf(app);
            var forget = new MacButton("Forget", false, 0, MacUi.H);
            forget.AccessibleName = "Forget " + kept.NameOf(app);
            save.Click += delegate
            {
                var r = AddAppRow(app, mode, null, appRows.Count - 2);
                card.Remove(row);
                card.Invalidate();
                if (r.Mode != null) r.Mode.Focus();
            };
            forget.Click += delegate
            {
                if (Live != null && Live.Forget != null) Live.Forget(app);
                card.Remove(row);
                card.Invalidate();
            };
            row.Ctl = save;
            row.Trail = forget;
            card.Insert(-1, row);
        }
    }

    /// General > Shortcuts (#4) and Apps Octo Uses (#5): read-only lists, the first card on the page.
    void BuildShortcuts(MacPage p, string P, Ini ini)
    {
        var b = AddGroup(p, P, "Shortcuts", "Every shortcut in one place. Change one on its own page.", false);
        foreach (var s in Shortcuts.List(ini))
            b.AddRow(s.Name, null, new MacValue(s.Keys, Color.Empty));
        Integrations.Line[] lines = Live != null && Live.Integrations != null ? Live.Integrations() : null;
        if (lines == null || lines.Length == 0) return;
        b = AddGroup(p, P, "Apps Grip uses", "Checked when Settings opens and when the tray menu opens.", false);
        foreach (var ln in lines)
        {
            Color dot = ln.Ok == null ? Theme.Mac.Label3 : ln.Ok.Value ? Theme.Mac.Green : Theme.Mac.Red;
            string what = ln.Detail.Length > 0 ? ln.Detail : ln.Ok == null ? "Not in use" : ln.Ok.Value ? "Found" : "Missing";
            b.AddRow(UiText.Title(ln.Name), null, new MacValue(UiText.Sentence(what), dot));
        }
    }

    AppRow AddAppRow(string exe, string mode, string fixedKey) { return AddAppRow(exe, mode, fixedKey, -1); }

    AppRow AddAppRow(string exe, string mode, string fixedKey, int insertAt)
    {
        var r = new AppRow { Fixed = fixedKey };
        var row = new MacRow();
        if (fixedKey == null)
        {
            r.Exe = Box(exe, WExe);
            MacUi.Name(r.Exe, "App exe name", null);
            row.Lead = r.Exe;
            var del = new MacRemoveButton { AccessibleName = "Remove this app rule" };
            del.Click += delegate
            {
                appRows.Remove(r);
                appsCard.Remove(r.Row);
                if (addRow != null && addRow.Lead != null) addRow.Lead.Focus();
                appsCard.Invalidate();
            };
            row.Trail = del;
        }
        else row.Label = fixedKey == "@games" ? "Games (Game Library Folders)" : "Everything Else";
        r.Mode = Choice(ModeTitles(), ModeTitle(mode), 120);
        r.Mode.AccessibleName = fixedKey == "@games" ? "Mode for games" : fixedKey == "*" ? "Mode for everything else" : "Mode for this app";
        row.Ctl = r.Mode;
        r.Shown = ModeOf(r.Mode);
        r.Row = row;
        if (insertAt >= 0) appRows.Insert(insertAt, r); else appRows.Add(r);
        appsCard.Insert(insertAt, row);   // app rows come first in the card, in the same order
        appsCard.Invalidate();            // rule count
        return r;
    }

    void BuildPad(Ini ini)
    {
        const string S = "gamepad", P = "Gamepad";
        var p = NewPage(1, "Gamepad mouse", Lg.PadCombo + " turns it on or off. Pauses in fullscreen apps.");
        var b = AddGroup(p, P, "Pointer", null, false);
        BoolRow(b, ini, S, "enabled", true, "Pad mouse on at start", null);
        TextRow(b, ini, S, "pause_key", "Ctrl+Alt+G", WHotkey, "Keyboard hotkey: pad mouse on/off", null, CheckHotkey);
        IntRow(b, ini, S, "speed", 1600, 200, 8000, 100, "Pointer speed", "Pixels per second at full tilt");
        DecimalRow(b, ini, S, "accel", "2.2", 1m, 4m, "Acceleration curve", "1 is linear; higher is finer near the centre");
        IntRow(b, ini, S, "precision", 30, 5, 100, 5, "Precision pointer speed (R3)", "Percent of normal speed");
        IntRow(b, ini, S, "deadzone", 22, 3, 60, 1, "Stick deadzone", "Percent of travel ignored around the centre");
        IntRow(b, ini, S, "scroll_speed", 14, 1, 80, 1, "Scroll speed (right stick)", "Wheel notches per second at full tilt");
        BoolRow(b, ini, S, "smooth_scroll", true, "Smooth scrolling", "Off scrolls whole notches, for old apps");
        BoolRow(b, ini, S, "edge_boost", true, "Edge boost", "Holding the stick at the edge speeds up");
        BoolRow(b, ini, S, "find_pointer", true, "Find my pointer", "A ring round the pointer when the pad mouse wakes after 10 s");

        b = AddGroup(p, P, "When to pause", "The pad mouse steps aside so games and video get the pad.", false);
        BoolRow(b, ini, S, "auto_off_fullscreen", true, "Pause in fullscreen apps", "Games, video, Big Picture");
        TextRow(b, ini, S, "auto_off_apps", "Playnite.FullscreenApp.exe", WList, "Also pause in", "Exe names, separated by |", null);
        TextRow(b, ini, S, "never", "", WList, "Never use in", "Anti-cheat games; exe names, separated by |", null);
        TextRow(b, ini, S, "ignore_pads", "045E:028E", WList, "Ignore these pads", "VID:PID, separated by |. 045E:028E is the Xbox 360 type, which streamed and virtual pads show up as. Empty uses them all.", null);

        b = AddGroup(p, P, "Power and rumble", null, false);
        BoolRow(b, ini, S, "rumble", true, "Rumble on on/off", null);
        BoolRow(b, ini, S, "off_at_shutdown", true, "Switch the pad off at shutdown / sleep", "Only pads that support it");
    }

    void BuildPadMap(Ini ini)
    {
        const string P = "Pad buttons";
        var p = NewPage(2, "Pad buttons", "Used while the pad mouse is on. Left stick = pointer, right stick = scroll.");
        int n = PadConfig.DefaultMap.GetLength(0), split = 0;
        while (split < n && PadConfig.DefaultMap[split, 0] != "guide+up") split++;   // the Guide layer starts at guide+up
        var b = AddGroup(p, P, "Buttons", null, false);
        for (int i = 0; i < split; i++) MapRow(b, ini, i);
        IntRow(b, ini, "gamepad", "repeat_delay_ms", 350, 100, 2000, 25, "Repeat delay", "Milliseconds before a held repeat action repeats");
        IntRow(b, ini, "gamepad", "repeat_ms", 70, 15, 1000, 5, "Repeat rate", "Milliseconds between repeats");
        if (split < n)
        {
            b = AddGroup(p, P, "Guide layer", "Hold Guide (Xbox/home), then press. Needs Windows Game Bar's controller button turned off.", false);
            for (int i = split; i < n; i++) MapRow(b, ini, i);
        }

        b = AddGroup(p, P, "Quick menu", "HOLD View, point the RIGHT stick at a slot, let go of View to run it. Each slot = label | action.", false);
        BoolRow(b, ini, "quickmenu", "enabled", true, "Quick menu on", null);
        IntRow(b, ini, "quickmenu", "hold_ms", 350, 150, 1500, 25, "Hold time", "Milliseconds to hold View; a shorter press opens Task View");
        string[] dir = { "Up", "Up-right", "Right", "Down-right", "Down", "Down-left", "Left", "Up-left" };
        for (int q = 0; q < 8; q++)
        {
            string qk = PadConfig.QuickKeys[q];
            string cur = ini.Get("quickmenu", qk, PadConfig.QuickDefaults[q]);
            var cb = Presets(QuickPresets, cur, WQuick);
            Bind("quickmenu", qk, cur, cb, delegate { return cb.Text.Trim(); }, CheckQuick);
            Row(b, "Slot " + dir[q], null, cb);
        }
    }

    void MapRow(MacCard b, Ini ini, int i)
    {
        string key = PadConfig.DefaultMap[i, 0];
        string cur = ini.Get("gamepad.map", key, PadConfig.DefaultMap[i, 1]);
        var cb = Presets(PadShown, ActionShow(cur), WPad);
        // shown friendly, saved as octo.ini's words; untouched, the file's own spelling stays
        string shownAtStart = ActionShow(cur);
        Bind("gamepad.map", key, cur, cb, delegate { string t = cb.Text.Trim(); return t == shownAtStart ? cur : ActionIni(t); }, CheckPadAction);
        Row(b, Label(key), null, cb);
    }

    static string CheckQuick(string v) { string label, e; return PadConfig.ParseQuick(v, out label, out e) == null ? e : null; }

    static string Label(string key)
    {
        string l;
        if (PadLabels.TryGetValue(key, out l)) return l;
        if (!key.StartsWith("guide+")) return key;
        string rest = key.Substring(6);
        if (!PadLabels.TryGetValue(rest, out l)) return "Guide + " + rest.ToUpperInvariant();
        int paren = l.IndexOf(" (");
        return "Guide + " + (paren > 0 ? l.Substring(0, paren) : l);
    }

    void BuildGeneral(Ini ini)
    {
        const string G = "general", P = "General";
        var p = NewPage(3, "General", "Shortcuts, how Grip looks, couch mode, keeping the PC awake, overlay size, mics and the debug log.");
        BuildShortcuts(p, P, ini);

        // Appearance: the Liquid Glass level (Clear .. Tinted) with a live swatch, and whether glass
        // turns solid when Windows transparency effects are off
        var b = AddGroup(p, P, "Appearance", null, true);
        appearance = b;
        {
            int lv = ini.GetInt(G, "glass", Glass.DefaultLevel, 0, 100);
            bool fw = ini.GetBool(G, "glass_follow_windows", true);
            glassPicker = new MacGlassPicker(lv);
            var sl = glassPicker.Slider;
            glassField = Bind(G, "glass", lv.ToString(), sl, delegate { return sl.Value.ToString(); }, null);
            Row(b, "Glass", "How clear or tinted: menus, keyboards, overlays", glassPicker);
            MacUi.Name(sl, "Glass", "0 clear to 100 tinted");
            // Frost: how blurred the screen is behind the glass. Auto = it follows the Glass level.
            int fr = Glass.ParseFrost(ini.Get(G, "frost", "auto"));
            frostPicker = new MacFrostPicker(fr, lv);

            frostField = Bind(G, "frost", Glass.FrostText(fr), frostPicker, delegate { return Glass.FrostText(frostPicker.Frost); }, null);
            Row(b, "Frost", "How blurred the screen is behind it", frostPicker);
            MacUi.Name(frostPicker.Slider, "Frost", "0 sharp to 100 frosted");
            frostPicker.FrostChanged += delegate { LiveGlass(); };
            sl.ValueChanged += delegate { frostPicker.Follow(sl.Value); LiveGlass(); };
            glassFollow = Check(fw);
            followField = Bind(G, "glass_follow_windows", OnOff(fw), glassFollow, delegate { return OnOff(glassFollow.Checked); }, null);
            Row(b, "Follow Windows transparency", "Solid glass when transparency effects are off", glassFollow);
            glassFollow.CheckedChanged += delegate { ApplyLiveGlass(); };
        }
        // round 7 (H9 12-06): the liquid glass's motion, one set for the quick menu and one for the
        // keyboard - Jiggle / Texture / Highlight here, every finer value in a collapsed card below
        GlassMain(b, ini, GlassValues.Menu, "Quick menu");
        GlassMain(b, ini, GlassValues.Keyboard, "Keyboard");
        menuAdv = GlassAdvanced(p, P, ini, GlassValues.Menu, "Quick menu glass, advanced");
        kbAdv = GlassAdvanced(p, P, ini, GlassValues.Keyboard, "Keyboard glass, advanced");
        glassPage = pages.IndexOf(p);
        try { quickShown = PadConfig.From(ini).QuickShown; }
        catch (Exception ex) { Log.Write("settings", "preview labels: " + ex.Message); }

        b = AddGroup(p, P, "Couch mode", "Double-tap Guide: Playnite Fullscreen comes up and the PC stays awake.", true);
        TextRow(b, ini, "couch", "playnite", @"%LOCALAPPDATA%\Playnite\Playnite.FullscreenApp.exe", WList, "Playnite Fullscreen", "The app couch mode starts", null);

        b = AddGroup(p, P, "Keep awake", null, true);
        BoolRow(b, ini, G, "keep_awake", false, "Keep the PC awake", "Replaces PowerToys Awake; couch mode turns it on by itself");

        b = AddGroup(p, P, "Overlays", null, true);
        DecimalRow(b, ini, G, "ui_scale", "1.0", 0.5m, 3m, "Overlay size", "Keyboard, quick menu and popups, times the screen's own scaling");

        b = AddGroup(p, P, "Mics", null, true);
        TextRow(b, ini, G, "mute_key", "none", WHotkey, "Mute all mics hotkey", "For example Ctrl+Alt+M; none turns it off", CheckHotkey);
        TextRow(b, ini, G, "after_stream_mic", "none", WList, "Mic after a stream", "Back to this mic after a stream; none turns it off", null);
        BoolRow(b, ini, G, "hex_follows_stream", true, "Hex follows the stream", "Hex listens to the stream mic while you stream, and goes back after");

        // Advanced: how the glass is drawn (the graphics card by default)
        b = AddGroup(p, P, "Advanced", null, false);
        BoolRow(b, ini, G, "gpu", true, "GPU glass", "Off uses the software renderer");
        BoolRow(b, ini, G, "glass_live", true, "Live glass", "Popups, menus and the keyboard follow what moves behind them; off uses a still picture");

        b = AddGroup(p, P, "Debug log", null, true);
        BoolRow(b, ini, G, "debug", false, "Debug log", "Logs every button press to log.txt");
        var open = new MacButton("Open octo.ini", false, 0, MacUi.H);
        open.AccessibleName = "Open octo.ini in Notepad";
        open.Click += delegate { try { System.Diagnostics.Process.Start("notepad.exe", "\"" + iniPath + "\""); } catch (Exception fx) { Fault.Note("settings open octo.ini", fx); } };
        b.Insert(-1, new MacRow { Lead = open });
    }

    // ------------------------------------------------------------------ save
    /// "game" and "game.exe" are the same rule: the key an app row is saved under.
    internal static string ExeKey(string exe)
    {
        exe = (exe ?? "").Trim();
        if (exe.Length > 0 && !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
        return exe;
    }

    /// Index of the first app row that repeats an earlier one (same exe once ".exe" is added, any
    /// case), or -1. Rows without a name are skipped.
    internal static int DuplicateRule(IList<string> exes)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < exes.Count; i++)
        {
            string k = ExeKey(exes[i]);
            if (k.Length > 0 && !seen.Add(k)) return i;
        }
        return -1;
    }

    /// Checks every field, then writes what changed. True when saved (or there was nothing to
    /// save); false when a value is bad (it is shown, marked red, with the reason) or writing failed.
    bool Save()
    {
        foreach (var f in fields) Mark(f.Ctl, false);
        foreach (var r in appRows) if (r.Exe != null) Mark(r.Exe, false);
        foreach (var f in fields)
        {
            if (f.Check == null) continue;
            string err = f.Check(f.Value());
            if (err != null)
            {
                Mark(f.Ctl, true);
                Reveal(f.Ctl);
                Say(f.Key + ": " + err, Bad);
                return false;
            }
        }
        var desired = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rowFor = new Dictionary<string, AppRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in appRows)
        {
            string key = r.Fixed ?? (r.Exe.Text.Trim());
            if (key.Length == 0) continue;
            string sel = ModeOf(r.Mode);
            if (r.Fixed != null)
            {
                // A fallback row the file doesn't have (you deleted it) is written only if you change it.
                if (!appsOriginal.ContainsKey(r.Fixed) && sel == r.Shown) continue;
            }
            else
            {
                if (key.IndexOfAny(new[] { '=', '[', ']', '\\', '/', ';', '#' }) >= 0 || IsFixed(key))
                {
                    Mark(r.Exe, true);
                    Reveal(r.Exe);
                    Say("\"" + key + "\": just the exe name, e.g. game.exe", Bad);
                    return false;
                }
                key = ExeKey(key);
                AppRow first;
                if (rowFor.TryGetValue(key, out first))
                {
                    // "game" and "game.exe" would both become game.exe and one would silently win
                    Mark(first.Exe, true);
                    Mark(r.Exe, true);
                    Reveal(r.Exe);
                    Say("Two rules for " + key + ". Remove one, or change its name.", Bad);
                    return false;
                }
                rowFor[key] = r;
            }
            desired[key] = sel;
        }
        try
        {
            string text = File.Exists(iniPath) ? File.ReadAllText(iniPath) : DefaultIni.Text;
            int n = 0;
            foreach (var f in fields)
            {
                string v = f.Value();
                if (v == f.Original) continue;
                text = Ini.SetInText(text, f.Sec, f.Key, v);
                n++;
            }
            foreach (var kv in appsOriginal)
                if (!desired.ContainsKey(kv.Key)) { text = Ini.SetInText(text, "apps", kv.Key, null); n++; }
            foreach (var kv in desired)
            {
                string old;
                if (appsOriginal.TryGetValue(kv.Key, out old) && old == kv.Value) continue;
                text = Ini.SetInText(text, "apps", kv.Key, kv.Value);
                n++;
            }
            if (n == 0) { Say("Nothing changed", Dim); Rebaseline(); return true; }
            Ini.WriteFile(iniPath, text);
            if (Standalone)
            {
                // no resident app in this process to reload the ini: its own glass follows the switch now
                var saved = Ini.Parse(text);
                GpuHost.Configure(saved.GetBool("general", "gpu", true));
                GpuHost.LiveBackdrop = saved.GetBool("general", "glass_live", true);
            }
            foreach (var f in fields) f.Original = f.Value();
            glassValuesTouched = false;                  // the live glass values are the file's now
            appsOriginal.Clear();
            foreach (var kv in desired) appsOriginal[kv.Key] = kv.Value;
            Rebaseline();
            Log.Write("settings", "saved " + n + " change(s)");
            Say("Saved " + n + " change" + (n == 1 ? "" : "s") + ". Applies within a second.", Good);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("settings", "save failed: " + ex.Message);
            Say("Couldn't save: " + ex.Message, Bad);
            return false;
        }
    }

    void Say(string text, Color c)
    {
        status.Text = text;
        status.ForeColor = c;
    }

    // ------------------------------------------------------------------ live glass
    /// The glass from the ini (what is saved).
    static void ConfigureGlass(Ini ini)
    {
        Glass.Configure(ini.GetInt("general", "glass", Glass.DefaultLevel, 0, 100),
                        ini.GetBool("general", "glass_follow_windows", true) && !GlassIgnoresWindows,
                        Glass.ParseFrost(ini.Get("general", "frost", "auto")));
    }

    /// The slider moved: the glass follows it live, at most ~25 times a second.
    void LiveGlass()
    {
        if (glassLive == null)
        {
            glassLive = new Timer { Interval = 40 };
            glassLive.Tick += delegate { glassLive.Stop(); ApplyLiveGlass(); };
        }
        if (!glassLive.Enabled) glassLive.Start();
    }

    /// The unsaved Appearance values, applied app-wide now (Save keeps them; closing without saving
    /// puts the saved ones back).
    internal void ApplyLiveGlass()
    {
        if (glassPicker == null || glassFollow == null) return;
        if (glassLive != null) glassLive.Stop();
        glassTouched = true;
        Glass.Configure(glassPicker.Slider.Value, glassFollow.Checked && !GlassIgnoresWindows,
                        frostPicker != null ? frostPicker.Frost : Glass.FrostPct);
    }

    /// Back to the glass octo.ini has (after saving that is what was just saved).
    internal void RestoreGlass()
    {
        if (!glassTouched) return;
        glassTouched = false;
        if (glassLive != null) glassLive.Stop();
        try { ConfigureGlass(Ini.Parse(File.Exists(iniPath) ? File.ReadAllText(iniPath) : "")); }
        catch (Exception ex) { Log.Write("settings", "glass restore: " + ex.Message); }
    }

    internal MacGlassPicker GlassPicker { get { return glassPicker; } }
    internal MacSwitch GlassFollow { get { return glassFollow; } }
    internal MacFrostPicker FrostPicker { get { return frostPicker; } }

    void OnGlassChanged()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke((Action)OnGlassChanged); } catch (InvalidOperationException) { } catch (Exception fx) { Fault.Note("settings glass change", fx); } return; }   // (closing: no handle left to post to)
        Invalidate(true);                // swatches/controls preview global glass, not the Settings backdrop
        UpdateGlassUi();
    }

    const string FootClear = "Glass and Frost affect menus, keyboards and overlays. Settings stays opaque. Auto follows Glass.";
    const string FootSolid = "Windows transparency effects are off, so glass is drawn solid. Turn them on in Settings › Personalization › Colors, or turn off Follow Windows transparency.";

    /// The Appearance group follows the glass: solid (Windows transparency off and followed), the
    /// slider has nothing to change, so it is off and the group's footer says why.
    void UpdateGlassUi()
    {
        if (glassPicker == null || appearance == null) return;
        bool solid = MacUi.Solid;
        glassPicker.Slider.Enabled = !solid;
        glassPicker.Slider.AccessibleDescription = solid ? "Unavailable: Windows transparency effects are off" : "0 clear to 100 tinted";
        if (frostPicker != null)
        {
            frostPicker.SetAvailable(!solid);
            frostPicker.Slider.AccessibleDescription = solid ? "Unavailable: Windows transparency effects are off" : "0 sharp to 100 frosted";
        }
        appearance.Footer = solid ? FootSolid : FootClear;
    }

    /// --render / QA: the Appearance group again after MacUi.SolidOverride changed.
    internal void RefreshGlassUi() { UpdateGlassUi(); Invalidate(true); }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // drains shut: the ghost takes over the window's picture, then the window goes unseen
        // (not for Windows shutting down: nothing should hold up a shutdown)
        try { if (Pours && e.CloseReason != CloseReason.WindowsShutDown && WindowPour.Close(this)) cloaked = true; }
        catch (Exception ex) { Log.Write("app", "window drain: " + ex.Message); }
        RestoreGlass();
        ClosePreview();
        RestoreGlassValues();
        if (lightsPoll != null) lightsPoll.Stop();
        LiquidGhost.Forget(this);
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {

            Glass.Changed -= OnGlassChanged;
            RestoreGlass();
            ClosePreview();
            RestoreGlassValues();
            if (lightsPoll != null) { lightsPoll.Dispose(); lightsPoll = null; }
            if (glassLive != null) { glassLive.Dispose(); glassLive = null; }
        }
        base.Dispose(disposing);   // controls first (they reference the fonts)
        if (disposing) uiFont.Dispose();
    }
}
