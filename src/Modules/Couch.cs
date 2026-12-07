// Grip - couch mode: one switch (double-tap Guide, quick menu, tray) for the TV-style setup.
//   on : start/focus Playnite Fullscreen (it brings an already-running copy to the front), keep the PC awake.
//        The pad mouse pauses by itself there (Playnite Fullscreen is in [gamepad] auto_off_apps).
//   off: close Playnite Fullscreen, allow sleep again.
// If you quit Playnite Fullscreen yourself, couch mode notices and turns off.
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

sealed class Couch : IDisposable
{
    const string ProcName = "Playnite.FullscreenApp";
    readonly Osd osd;
    readonly Timer watch = new Timer();
    string exe = "";
    bool seen;
    int startedAt;

    public const string DefaultIniText =
@"
; Couch mode: double-tap Guide (or the quick menu / tray). Starts Playnite Fullscreen and keeps the PC awake;
; the same again closes it. The pad mouse pauses itself inside Playnite Fullscreen.
[couch]
playnite = %LOCALAPPDATA%\Playnite\Playnite.FullscreenApp.exe
";

    public bool On { get; private set; }
    public event Action Changed;     // UI thread

    public Couch(Osd osd)
    {
        this.osd = osd;
        watch.Interval = 3000;
        watch.Tick += delegate { Watch(); };
    }

    /// The Playnite Fullscreen exe couch mode starts (for the tray's integration check).
    public string Exe { get { return exe; } }

    public void Load(Ini ini)
    {
        string dflt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite", ProcName + ".exe");
        exe = Environment.ExpandEnvironmentVariables(ini.Get("couch", "playnite", dflt));
    }

    public void Toggle()
    {
        if (On && !Running()) { Stop(false, true); Start(); return; }   // closed by hand moments ago: start again, don't "turn off"
        if (On) Stop(true, false); else Start();
    }

    static bool Running()
    {
        var ps = Process.GetProcessesByName(ProcName);
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }

    void Start()
    {
        if (!File.Exists(exe))
        {
            osd.Say("Playnite Fullscreen Not Found", exe, TrayArt.Paused, 3500);
            Log.Write("couch", "not found: " + exe);
            return;
        }
        try { using (Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe) })) { } }
        catch (Exception ex)
        {
            osd.Say("Couldn't Start Playnite", ex.Message, TrayArt.Paused, 3500);
            Log.Write("couch", "start failed: " + ex.Message);
            return;
        }
        On = true;
        seen = false;
        startedAt = Environment.TickCount;
        Awake.SetCouch(true);
        watch.Start();
        Log.Write("couch", "on");
        osd.Say("Couch Mode On", "Playnite  ·  Stays Awake", TrayArt.Pad, 2600);
        Fire();
    }

    void Stop(bool closePlaynite, bool quiet)
    {
        On = false;
        watch.Stop();
        Awake.SetCouch(false);
        int found = 0, closed = 0;
        if (closePlaynite)
            foreach (var p in Process.GetProcessesByName(ProcName))
            {
                found++;
                try { if (p.CloseMainWindow()) closed++; } catch (Exception fx) { Fault.Note("couch close app", fx); }
                p.Dispose();
            }
        string sub = found > 0 && closed == 0 ? "Quit Playnite From Its Menu" : "";       // the one case that needs a step from you
        Log.Write("couch", "off" + (!closePlaynite ? " (Playnite was closed)" : found > 0 && closed == 0 ? " (Playnite has no window to close)" : " (Playnite closed)"));
        if (!quiet) osd.Say("Couch Mode Off", sub, TrayArt.Paused, 2600);
        Fire();
    }

    void Watch()
    {
        if (!On) return;
        var ps = Process.GetProcessesByName(ProcName);
        bool running = ps.Length > 0;
        foreach (var p in ps) p.Dispose();
        if (running) { seen = true; return; }
        // closed by hand (or never came up within 30 s): leave couch mode without touching anything
        if (seen || unchecked(Environment.TickCount - startedAt) > 30000) Stop(false, false);
    }

    void Fire()
    {
        var ev = Changed;
        if (ev != null) ev();
    }

    public void Dispose()
    {
        watch.Stop();
        watch.Dispose();
        if (On) Awake.SetCouch(false);   // the process exits anyway; this keeps the state honest
    }
}
