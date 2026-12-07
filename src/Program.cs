// Grip - one tray app for H9's small PC tools (called Octo until 12-06 on screen, 12-08 in its files).
// Phase 0: Keychron M6 side buttons per app (replaces the Keychron profile toggle).
// Phase 2: gamepad mouse, on-screen keyboard, Guide layer, Settings window.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Program
{
    const string MutexName = GripName.Mutex;
    const string OldMutexName = "Local\\KeychronToggleResident";
    const string OldQuitName = "Local\\KeychronToggleQuit";
    // Grip (then Octo) was called "H9 Control" until 2026-12-03: retire that one too and keep its name taken.
    const string PrevMutexName = "Local\\H9Control", PrevQuitName = "Local\\H9ControlQuit";
    static Mutex legacyMutex, prevMutex, octoMutex;   // held so neither the old Keychron toggle, H9 Control nor Octo can start alongside us

    [STAThread]
    static int Main(string[] args)
    {
        string dir = Path.GetDirectoryName(Application.ExecutablePath);
        string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        if (mode == "--selftest") return SelfTest.Run(dir);
        if (mode == "--integrations") return Integrations.Report(dir, args.Length > 1 ? args[1] : Path.Combine(dir, "integrations.txt"));
        if (mode == "--settings-offline")
        {
            Application.EnableVisualStyles();
            return PreviewSettingsRound3.Run(args.Length > 1 ? args[1] : Path.Combine(dir, "preview-settings-r3"));
        }

        Log.Init(dir);
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
        {
            Log.Write("app", "UNHANDLED (terminating=" + e.IsTerminating + "): " + e.ExceptionObject);
            Log.Flush(1000);
        };
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
        {
            Exception ex = e.Exception;     // BeginInvoke wraps the real error: tag and log that one
            while (ex is System.Reflection.TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            Fault.Note("UI exception (continuing) in " + Fault.Where(ex), ex, true);   // rate-limited: a throwing timer can't flood log.txt
        };   // rate-limited: a throwing timer can't flood log.txt
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Log.Write("app", "start '" + string.Join(" ", args) + "' pid " + Process.GetCurrentProcess().Id +
                  ", session " + Process.GetCurrentProcess().SessionId + ", uptime " + (Environment.TickCount / 1000) + " s");

        if (mode == "--after-stream")
        {
            // The automatic after-stream check, on demand: anything still on Rubylight's stream mic or
            // speakers goes back (see StreamMic). Exit code 0 = done or nothing to do, 1 = failed.
            string am = "";
            try { am = Ini.Parse(File.ReadAllText(GripName.IniPath(dir))).Get("general", "after_stream_mic", "none").Trim(); }
            catch (Exception fx) { Fault.Note("after-stream grip.ini", fx); }
            if (am.Length == 0 || am.Equals("none", StringComparison.OrdinalIgnoreCase))
            { Log.Write("stream", "--after-stream: after_stream_mic = none, nothing to do"); Log.Flush(1000); return 0; }
            string why = StreamMic.WhyNot(false);
            if (why != null) { Log.Write("stream", "--after-stream: not now, " + why); Log.Flush(1000); return 1; }
            string done = StreamMic.Run(am);
            Log.Flush(1000);
            return done == null ? 1 : 0;
        }
        if (mode == "--render")
        {
            Application.EnableVisualStyles();
            return Preview.Render(dir, args.Length > 1 ? args[1] : Path.Combine(dir, "preview"));
        }
        if (mode == "--gpulive")
        {
            // Proof run of the GPU keyboard on the real screen (~4 s), only when nobody is at the PC: see LiveGpu.cs.
            Application.EnableVisualStyles();
            // A third argument = seconds without input to ask for instead of 120 (H9 said go while at the PC); never under 2.
            int needIdle = 120, asked;
            if (args.Length > 2 && int.TryParse(args[2], out asked)) needIdle = Math.Max(2, asked);
            // A fourth argument "still" = live glass off (the snapshot path).
            int rc = Preview.GpuLive(args.Length > 1 ? args[1] : Path.Combine(dir, "scratch"), needIdle, !(args.Length > 3 && args[3] == "still"));
            GpuHost.Shutdown(true);
            Log.Flush(1000);
            return rc;
        }
        if (mode == "--uirender")
        {
            // Only the tray menu and Settings previews (menu-*.png, settings-lg-*.png): the part of --render C4 touches.
            Application.EnableVisualStyles();
            if (args.Length > 2 && args[2] == "cpu") GpuHost.Configure(false);     // the same pictures from the software renderer
            int rc = Preview.RenderUiOnly(args.Length > 1 ? args[1] : Path.Combine(dir, "preview"));
            GpuHost.Shutdown(true);
            Log.Flush(1000);
            return rc;
        }
        if (mode == "--gpurender")
        {
            // Only the GPU glass engine's own previews and timings (gpu-*.png, gpu-timing.txt).
            // A third argument "drop" = only the popup's drop strips (gpu-hud-drop*.png, gpu-hud-rise*.png).
            int rc = Preview.RenderGpuOnly(args.Length > 1 ? args[1] : Path.Combine(dir, "preview"), args.Length > 2 ? args[2] : null);
            GpuHost.Shutdown(true);
            Log.Flush(1000);
            return rc;
        }
        if (mode == "--menutest")
        {
            // Opens an invisible (opacity 0) menu at the primary screen's right edge, opens its submenus,
            // writes where they landed, closes. Proves submenus stay on the menu's own monitor.
            // A third argument "cpu" measures the software renderer instead ([general] gpu = off).
            bool cpu = args.Length > 2 && args[2] == "cpu";
            if (cpu) GpuHost.Configure(false);
            bool gpuUp = !cpu && GpuHost.Available;         // waits for the shaders, as a warmed-up resident app has them
            string menuReport = Preview.MenuTest();
            System.IO.File.WriteAllText(args.Length > 1 ? args[1] : "menutest.txt",
                "glass engine: " + (gpuUp ? "GPU (" + GpuHost.Status + ")" : "software" + (cpu ? "" : " (GPU not available: " + GpuHost.Status + ")")) + Environment.NewLine + menuReport);
            GpuHost.Shutdown(true);
            // (a script sees a failure without reading the report)
            foreach (string line in menuReport.Split('\n')) if (line.TrimStart().StartsWith("FAIL")) return 1;
            return 0;
        }
        if (mode == "--kbcost")
        {
            // Frame cost of the keyboards at size k, the real path (draw + push to a hidden window): --kbcost 1.5 out.txt
            float kk = args.Length > 1 ? float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 1f;
            File.WriteAllText(args.Length > 2 ? args[2] : Path.Combine(dir, "kbcost.txt"), Preview.KbCost(kk) + Environment.NewLine + Preview.KbCostGpu(kk));
            return 0;
        }
        if (mode == "--kbdemo")
        {
            // Proof run: the real keyboard overlay on screen for a few seconds, a screenshot per state.
            Application.EnableVisualStyles();
            return Preview.KeyboardDemo(args.Length > 1 ? args[1] : Path.Combine(dir, "preview"));
        }
        if (mode == "--settingsshot")
        {
            // Proof run: the real Settings window on screen ~3 s, screenshotted, closed (see LiveShot).
            Application.EnableVisualStyles();
            LiveShot.Go = args.Length > 2 && Array.IndexOf(args, "go", 2) >= 0;       // H9 said go: no wait for an idle PC
            LiveShot.OnPrimary = args.Length > 2 && Array.IndexOf(args, "primary", 2) >= 0;
            return LiveShot.Settings(GripName.IniPath(dir), args.Length > 1 ? args[1] : Path.Combine(dir, "preview"));
        }
        if (mode == "--settings")
        {
            // Standalone Settings window (Start Menu / shortcut); the running app reloads the ini on save.
            Application.EnableVisualStyles();
            string iniPath = GripName.IniPath(dir);
            Glass.BindUi();                    // first: the GPU engine coming up (warm-up thread) redraws the window on this thread
            GpuHost.Background = true;
            try
            {
                // the switches the resident app follows: gpu = off means the software renderer here too
                var sini = Ini.Parse(File.ReadAllText(iniPath));
                GpuHost.Configure(sini.GetBool("general", "gpu", true));
                GpuHost.LiveBackdrop = sini.GetBool("general", "glass_live", true);
            }
            catch (Exception fx) { Fault.Note("settings grip.ini", fx); }
            GpuHost.WarmAsync();
            SettingsWindow.Standalone = true;
            var swin = new SettingsWindow(iniPath);
            Application.Run(swin);
            GpuHost.Shutdown(true);
            return 0;
        }

        if (mode == "--stream")
        {
            // Phone-mic stream mode was removed 2026-12-03 (Nightjar + Rubylight carry the phone mic now).
            // Kept as a no-op so a leftover host prep command can never start a second copy.
            Log.Write("app", "--stream is no longer used (phone mic removed); ignoring");
            Log.Flush(500);
            return 0;
        }

        if (mode == "--rollback")
        {
            // Back to the build that was live before the last swap (builds\, see Builds.cs).
            int rc = Rollback(dir);
            Log.Flush(1000);
            return rc;
        }
        if (mode == "--swap-in")
        {
            // Run by a new build: file the live pair in builds\, quit the app, copy this build in, start the task.
            int rc = SwapIn(dir, args.Length > 1 ? args[1] : null);
            Log.Flush(1000);
            return rc;
        }

        if (mode == "--quit")
        {
            EventWaitHandle ev;
            if (EventWaitHandle.TryOpenExisting(Resident.QuitEventName, out ev)) { using (ev) ev.Set(); }
            Log.Flush(500);
            return 0;
        }

        bool quiet = mode == "--quiet";
        bool created;
        using (var mutex = new Mutex(true, MutexName, out created))
        {
            if (!created && mode == "--restart")
            {
                try { created = mutex.WaitOne(6000); } catch (AbandonedMutexException) { created = true; }
            }
            if (!created)
            {
                Log.Write("app", "already running -> exit");
                Log.Flush(300);
                return 0;
            }
            RetireOldToggle();
            RetirePrevious();
            RetireOcto();
            GripMigration.Run(dir, Application.ExecutablePath);   // grip.ini, HKCU\Software\Grip, the Grip task ... -> Grip (once)
            GpuHost.Background = true;          // shaders compile off the UI thread; glass is drawn on the CPU until they are ready
            Awake.Publish = true;               // HKCU\Software\Grip KeepAwake for idle-shutdown scripts
            var resident = new Resident(dir, quiet);
            GpuHost.WarmAsync();
            Application.Run(resident);
            GpuHost.Shutdown(true);
            Log.Write("app", "exited normally");
            Log.Flush(1000);
            GC.KeepAlive(mutex);
            GC.KeepAlive(legacyMutex);
            GC.KeepAlive(prevMutex);
            GC.KeepAlive(octoMutex);
        }
        return 0;
    }

    static int Rollback(string live)
    {
        // both modes quit the running app (its quit event is per session, not per folder): only from the app's own folder
        if (!GripName.IsAppFolder(live)) { Say("rollback: " + live + " has no grip.ini, so it is not Grip's folder; nothing changed"); return 2; }
        if (Builds.Entries(live, false).Count == 0)
        { Say("rollback: no earlier build in " + Path.Combine(live, Builds.Folder) + "; nothing changed"); return 2; }
        int rc = 0;
        if (!QuitAll(15000)) { Say("rollback: Grip did not quit within 15 s; nothing changed"); return 1; }
        Mutex[] hold = HoldInstance();     // the task (every 5 min) can't start a copy mid-move
        if (hold == null) { Say("rollback: another copy started meanwhile; nothing changed"); return 1; }
        try
        {
            string why;
            string back = Builds.Restore(live, out why);
            if (back == null) { Say("rollback: " + why); rc = 2; }
            else
            {
                Say("rollback: " + back + " is live again (the build it replaced is in builds\\...-rolledback)");
                if (Builds.ExeIn(live) == Builds.OldExe) GripMigration.Undo(live);   // a build from before the rename: its old names back
            }
        }
        catch (Exception ex) { Say("rollback failed: " + ex.GetType().Name + ": " + ex.Message); rc = 1; }
        finally { Release(hold); }
        Builds.StartLive(live);
        return rc;
    }

    /// The single-instance mutexes (Grip's and the old Grip's), owned by this command until it lets go;
    /// null if a running copy holds either.
    static Mutex[] HoldInstance()
    {
        bool a, b;
        var m = new Mutex(true, MutexName, out a);
        var o = new Mutex(true, GripName.OldMutex, out b);
        if (a && b) return new[] { m, o };
        if (a) m.ReleaseMutex();
        if (b) o.ReleaseMutex();
        m.Dispose(); o.Dispose();
        return null;
    }

    static void Release(Mutex[] held)
    {
        foreach (var m in held) { try { m.ReleaseMutex(); } catch (Exception) { } m.Dispose(); }
    }

    /// Quit the running Grip, and an Octo from before the rename (swap-in over it, or a copy its old task started).
    static bool QuitAll(int ms)
    {
        return Builds.QuitRunning(Resident.QuitEventName, MutexName, ms) && Builds.QuitRunning(GripName.OldQuit, GripName.OldMutex, ms);
    }

    static int SwapIn(string self, string live)
    {
        string me = Application.ExecutablePath;
        if (string.IsNullOrEmpty(live) || !Directory.Exists(live) || !GripName.IsAppFolder(live)) { Say("swap-in: give the live folder (the one with grip.ini), e.g. --swap-in C:\\Tools\\Grip"); return 2; }
        if (string.Equals(Path.GetFullPath(live).TrimEnd('\\'), Path.GetFullPath(self).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        { Say("swap-in: run it from the new build's folder, not the live one"); return 2; }
        if (!Builds.HasPair(me)) { Say("swap-in: " + me + ".config is missing; nothing changed"); return 2; }
        int rc = 0;
        if (!QuitAll(15000)) { Say("swap-in: the running copy did not quit within 15 s; nothing changed"); return 1; }
        Mutex[] hold = HoldInstance();     // the task (every 5 min) can't start the old copy mid-copy
        if (hold == null) { Say("swap-in: another copy started meanwhile; nothing changed"); return 1; }
        try
        {
            if (!Builds.WaitExit(Path.Combine(live, Builds.Exe), 5000) || !Builds.WaitExit(Path.Combine(live, Builds.OldExe), 5000))
            { Say("swap-in: the old build is still running; nothing changed"); rc = 1; }
            else
            {
                string filed = Builds.SwapIn(live, me);
                Say("swap-in: " + Path.GetFileName(me) + " (" + Builds.Hash8(me) + ") is live" + (filed != null ? "; the old build is in builds\\" + Path.GetFileName(filed) : ""));
            }
        }
        catch (Exception ex) { Say("swap-in failed: " + ex.GetType().Name + ": " + ex.Message); rc = 1; }
        finally { Release(hold); }
        Builds.StartLive(live);
        return rc;
    }

    /// A line for the log and, when run from a console, for the console too.
    static void Say(string line)
    {
        Log.Write("builds", line);
        if (Native.AttachConsole(-1)) { Console.WriteLine(); Console.WriteLine(line); }
    }

    /// Octo (this app's file name until 12-08): ask a running Octo.exe to quit (its own quit event), end it
    /// if it won't, then hold its mutex so its old scheduled task can't start it beside Grip.
    static void RetireOcto()
    {
        Mutex m;
        if (Mutex.TryOpenExisting(GripName.OldMutex, out m))
        {
            m.Dispose();
            Log.Write("app", "Octo (old name) is running; asking it to quit");
            EventWaitHandle ev;
            if (EventWaitHandle.TryOpenExisting(GripName.OldQuit, out ev)) { using (ev) ev.Set(); }
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 8000)
            {
                Mutex probe;
                if (!Mutex.TryOpenExisting(GripName.OldMutex, out probe)) break;
                probe.Dispose();
                Thread.Sleep(100);
            }
            // still holding its mutex after the wait: end the Octo.exe of this folder only (a --settings
            // window or a self-test of another copy is left alone)
            Mutex still;
            if (Mutex.TryOpenExisting(GripName.OldMutex, out still))
            {
                still.Dispose();
                string mine = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), GripName.OldExe);
                foreach (var p in Process.GetProcessesByName("Octo"))
                {
                    try
                    {
                        if (!string.Equals(p.MainModule.FileName, mine, StringComparison.OrdinalIgnoreCase)) continue;
                        p.Kill(); p.WaitForExit(2000); Log.Write("app", "Octo did not quit; ended pid " + p.Id);
                    }
                    catch (Exception fx) { Fault.Note("end old Octo", fx); }
                }
            }
        }
        bool created;
        octoMutex = new Mutex(true, GripName.OldMutex, out created);
    }

    /// "H9 Control" (this app before the rename): ask it to quit, wait for it to let go of its
    /// mutex, then hold that mutex so its old scheduled task can't bring it back.
    static void RetirePrevious()
    {
        Mutex m;
        if (Mutex.TryOpenExisting(PrevMutexName, out m))
        {
            m.Dispose();
            Log.Write("app", "H9 Control (old name) is running; asking it to quit");
            EventWaitHandle ev;
            if (EventWaitHandle.TryOpenExisting(PrevQuitName, out ev)) { using (ev) ev.Set(); }
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 6000)
            {
                Mutex probe;
                if (!Mutex.TryOpenExisting(PrevMutexName, out probe)) break;
                probe.Dispose();
                Thread.Sleep(100);
            }
            foreach (var p in Process.GetProcessesByName("H9Control"))
            {
                try { p.Kill(); p.WaitForExit(2000); Log.Write("app", "H9 Control did not quit; ended pid " + p.Id); }
                catch (Exception fx) { Fault.Note("end old H9 Control", fx); }
            }
        }
        bool created;
        prevMutex = new Mutex(true, PrevMutexName, out created);
    }

    /// The Keychron profile toggle is replaced: ask it to quit (its own quit event), then hold
    /// its single-instance mutex so its old autostart entries can't bring it back alongside us.
    static void RetireOldToggle()
    {
        Mutex m;
        if (Mutex.TryOpenExisting(OldMutexName, out m))
        {
            m.Dispose();
            Log.Write("app", "old Keychron toggle is running; asking it to quit");
            EventWaitHandle ev;
            if (EventWaitHandle.TryOpenExisting(OldQuitName, out ev)) { using (ev) ev.Set(); }
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 4000)
            {
                Mutex probe;
                if (!Mutex.TryOpenExisting(OldMutexName, out probe)) break;
                probe.Dispose();
                Thread.Sleep(100);
            }
            foreach (var p in Process.GetProcessesByName("KeychronToggle"))
            {
                try { p.Kill(); p.WaitForExit(2000); Log.Write("app", "old toggle did not quit; ended pid " + p.Id); }
                catch (Exception fx) { Fault.Note("end old toggle", fx); }
            }
        }
        bool created;
        legacyMutex = new Mutex(true, OldMutexName, out created);
        Log.Write("app", created ? "holding the old toggle's mutex (it can't start now)" : "could not take the old toggle's mutex");
    }
}

/// Hidden window that receives WM_HOTKEY.
sealed class HotWindow : NativeWindow
{
    public event Action<int> Pressed;
    public HotWindow() { CreateHandle(new CreateParams()); }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 /*WM_HOTKEY*/)
        {
            var ev = Pressed;
            if (ev != null) ev(m.WParam.ToInt32());
        }
        base.WndProc(ref m);
    }
}

sealed class Resident : ApplicationContext
{
    public const string QuitEventName = GripName.Quit;
    const int HK_FLIP = 1, HK_PIN = 2, HK_PAD = 3, HK_MUTE = 4;

    readonly string dir, iniPath;
    readonly Osd osd = new Osd();
    readonly HotWindow hot = new HotWindow();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly Foreground fg;
    readonly Buttons buttons;
    readonly Chord chord;
    readonly Gamepad gamepad;
    readonly KeyboardOverlay kb = new KeyboardOverlay();
    readonly QuickMenuOverlay quick = new QuickMenuOverlay();
    readonly PointerRing ring = new PointerRing();
    readonly Couch couch;
    readonly StatusChecks status = new StatusChecks();
    Integrations integrations;               // Hex, Playnite, Rubylight, after-stream mic, Lossless Scaling still there?
    StreamMic streamMic;
    volatile string afterStreamMic = "";     // [general] after_stream_mic, "" = leave the mics alone
    volatile bool hexFollowsStream;          // [general] hex_follows_stream (on unless turned off)
    readonly System.Windows.Forms.Timer lsTimer = new System.Windows.Forms.Timer();
    bool lsOn, lsReady;
    // Audio (COM) runs on its own MTA thread, one job at a time: a mute never waits behind a slow
    // Hex call, and a stuck audio service never blocks key releases on the injector thread.
    readonly System.Collections.Concurrent.BlockingCollection<Action> audioQ = new System.Collections.Concurrent.BlockingCollection<Action>();
    volatile int micState = -1;   // -1 unknown, 0 live, 1 muted (cached for the menu)
    SettingsWindow settings;
    readonly InputHook hook = new InputHook();
    readonly System.Windows.Forms.Timer watchdog = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer trayRetry = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer reload = new System.Windows.Forms.Timer();
    readonly EventWaitHandle quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
    readonly FileSystemWatcher watcher;
    RegisteredWaitHandle quitWait;
    Native.POINT lastCursor;
    int trayRetries;
    int lastReinstall = Environment.TickCount - 120000;
    bool hotkeysReady;
    string flipKey = "", pinKey = "", padKey = "", muteKey = "";

    public Resident(string dir, bool quiet)
    {
        this.dir = dir;
        Glass.BindUi();           // before the first glass is drawn (that starts the GPU warm-up, which ends with a redraw from its thread)
        var force = osd.Handle;   // popup window lives on the UI thread
        iniPath = Path.Combine(dir, GripName.Ini);
        EnsureIni();

        var force2 = kb.Handle;    // keyboard overlay too
        var force3 = quick.Handle;
        var force4 = ring.Handle;
        couch = new Couch(osd);
        couch.Changed += UpdateTray;
        HexPtt.Osd = osd;
        buttons = new Buttons(osd, iniPath);
        buttons.Changed += UpdateTray;
        fg = new Foreground();
        fg.AppChanged += buttons.OnApp;
        gamepad = new Gamepad(osd, Ui, delegate { return fg.Fullscreen; });
        gamepad.Overlay = kb;
        gamepad.Quick = quick;
        kb.Placed += delegate(float fx, float fy, float size, bool stream)
        {
            try
            {
                string text = File.ReadAllText(iniPath), sfx = stream ? "_stream" : "";   // the phone / tablet stream keeps its own spot + size
                text = Ini.SetInText(text, "gamepad", "keyboard_pos" + sfx, fx.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + "," + fy.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
                text = Ini.SetInText(text, "gamepad", "keyboard_size" + sfx, size.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                Ini.WriteFile(iniPath, text);
                Log.Write("app", "keyboard placed" + (stream ? " (stream)" : "") + " at " + fx.ToString("0.00") + "," + fy.ToString("0.00") + ", size " + size.ToString("0.00"));
            }
            catch (Exception ex) { Log.Write("app", "save keyboard spot failed: " + ex.Message); }
        };
        gamepad.AppAction = OnAppAction;
        gamepad.OpenSettings = ShowSettings;
        gamepad.Changed += UpdateTray;
        fg.AppChanged += gamepad.OnApp;
        chord = new Chord(delegate { Ui(buttons.Flip); }, delegate { return fg.Fullscreen; });
        LoadConfig();
        fg.Check();

        TrayMenu.Apply(menu);              // dark rounded menu, icons, accent checks (look only)
        // (the integration check first, waited for up to 250 ms, so the Status lines are this open's, not the last one's)
        menu.Opening += delegate { if (integrations != null) integrations.CheckSoon(250); BuildMenu(); status.CheckNow(); };
        BuildMenu();
        tray.ContextMenuStrip = menu;
        // a left click only shows the mode (#7); flipping stays on Insert, Left+Right click and the menu
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowModeCard(); };
        tray.Visible = true;
        TrayTip.Attach(tray);              // glass hover card instead of the stock tooltip
        Glass.BindUi();                    // glass changes reach the surfaces on this (UI) thread
        UpdateTray();

        Injector.Start();
        gamepad.Start();
        Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerMode;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreference;
        hook.OnLeftRight = chord.Handle;
        hook.OnSide = buttons.OnSide;
        hook.Start();
        if (!hook.Installed) osd.Say("Mouse Hook Failed", "Side Buttons Won't Work  ·  See Log", TrayArt.Paused, 5000);

        hot.Pressed += delegate(int id)
        {
            if (id == HK_FLIP) buttons.Flip();
            else if (id == HK_PIN) buttons.Pin(null);
            else if (id == HK_PAD) gamepad.Toggle();
            else if (id == HK_MUTE) ToggleMics();
        };
        RegisterHotkeys();
        hotkeysReady = true;

        // If Windows ever drops the hook (too slow, repeatedly), the pointer keeps moving but the
        // hook stops hearing about it: re-install it.
        Native.GetCursorPos(out lastCursor);
        watchdog.Interval = 2000;
        watchdog.Tick += delegate
        {
            Native.POINT p;
            if (!Native.GetCursorPos(out p)) return;
            bool moved = p.X != lastCursor.X || p.Y != lastCursor.Y;
            lastCursor = p;
            // (Over admin windows the hook legitimately hears nothing, so at most once a minute.)
            if (moved && unchecked(Environment.TickCount - hook.LastEventTick) > 3000 &&
                unchecked(Environment.TickCount - lastReinstall) > 60000)
            {
                lastReinstall = Environment.TickCount;
                Log.Write("hook", "no events while the pointer moves; re-installing the hook");
                hook.Reinstall();
            }
            Fault.Sweep();                   // the tray's error dot goes off after ShowMs of quiet
        };
        watchdog.Start();
        Fault.Changed += delegate { Ui(UpdateTray); };

        // Saved settings apply within a second.
        watcher = new FileSystemWatcher(dir, GripName.Ini);
        watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
        watcher.SynchronizingObject = osd;
        FileSystemEventHandler kick = delegate { reload.Stop(); reload.Start(); };
        watcher.Changed += kick;
        watcher.Created += kick;
        watcher.Renamed += delegate { reload.Stop(); reload.Start(); };
        watcher.EnableRaisingEvents = true;
        reload.Interval = 400;
        reload.Tick += delegate { reload.Stop(); LoadConfig(); };

        // At logon Explorer's tray may not take the icon yet (.NET ignores that silently).
        trayRetry.Interval = 10000;
        trayRetry.Tick += delegate
        {
            trayRetries++;
            tray.Visible = false;
            tray.Visible = true;
            trayRetry.Interval = trayRetries == 1 ? 20000 : 30000;
            if (trayRetries >= 3) trayRetry.Stop();
        };
        trayRetry.Start();

        quitWait = ThreadPool.RegisterWaitForSingleObject(quit, delegate
        {
            Log.Write("app", "quit requested");
            Ui(ExitThread);
        }, null, -1, true);

        lsTimer.Interval = 1500;
        lsTimer.Tick += delegate
        {
            bool on;
            try { on = LsWatch.IsOn(); } catch (Exception ex) { Log.Write("ls", "check failed: " + ex.Message); return; }
            if (on != lsOn)
            {
                lsOn = on;
                Log.Write("ls", "Lossless Scaling " + (on ? "on" : "off"));
                UpdateTray();
                if (lsReady) osd.Say(on ? "Lossless Scaling On" : "Lossless Scaling Off", "", on ? TrayArt.Scaling : TrayArt.Paused, 1200);
            }
            lsReady = true;
        };
        lsTimer.Start();
        status.Start();
        var iio = new Integrations.Io();
        iio.HexExe = Hex.LauncherForCheck;
        iio.PlayniteExe = delegate { return couch.Exe; };
        iio.FileExists = File.Exists;
        iio.DirExists = Directory.Exists;
        iio.AfterStreamMic = delegate { return afterStreamMic; };
        iio.Mics = AudioCtl.MicNames;
        iio.LosslessExe = Integrations.FindLossless;
        iio.LosslessRunning = Integrations.LosslessRunning;
        integrations = new Integrations(iio);
        SettingsWindow.Live = new SettingsWindow.LiveHooks
        {
            Paused = delegate { return buttons.Paused; },
            SetPaused = delegate(bool on) { buttons.Paused = on; },
            Kept = delegate { return buttons.Kept; },
            Forget = delegate(string app) { buttons.Forget(app); },
            Integrations = delegate { return integrations.Lines; }
        };
        integrations.CheckSoon();                // startup check; then again when the tray menu opens
        StartAudioThread();
        streamMic = new StreamMic(osd, delegate { return afterStreamMic; }, delegate { return hexFollowsStream; },
            delegate(Action a) { audioQ.Add(a); },
            delegate(string msg, bool ok)
            {
                osd.Say(ok ? "Audio Back" : "Audio Not Restored", ok ? "" : "See Log",
                        ok ? TrayArt.Pad : TrayArt.Paused, ok ? 2500 : 4000);
            },
            // Hex's mic followed the stream or came back ("Hex mic: stream"); why it failed is in log.txt
            delegate(string msg, bool ok) { osd.Say(msg, ok ? "" : "See Log", ok ? TrayArt.Dictation : TrayArt.Paused, ok ? 1800 : 3500); });
        HexPtt.BeforeStart = streamMic.PressCheck;

        Log.Write("app", "running");
        if (!quiet)
            osd.Say("Grip Running", Buttons.Title(buttons.Mode) + (buttons.ShownName.Length > 0 ? "  ·  " + buttons.ShownName : ""), TrayArt.For(buttons.Mode), 3000);
    }

    void Ui(Action a)
    {
        if (osd.IsDisposed || !osd.IsHandleCreated) return;
        try { osd.BeginInvoke((MethodInvoker)delegate { a(); }); } catch (InvalidOperationException) { }   // exiting: the popup handle went away between the check and the post
    }

    // ------------------------------------------------------------------ config
    void EnsureIni()
    {
        string old = Path.Combine(dir, "h9-control.ini");       // settings from before the rename
        if (!File.Exists(iniPath) && File.Exists(old))
        {
            try { File.Move(old, iniPath); Log.Write("app", "moved h9-control.ini to grip.ini"); }
            catch (Exception ex) { Log.Write("app", "could not move h9-control.ini: " + ex.Message); }
        }
        if (!File.Exists(iniPath))
        {
            File.WriteAllText(iniPath, DefaultIni.Text, new UTF8Encoding(false));
            Log.Write("app", "wrote default grip.ini");
            return;
        }
        // An ini from before the Gamepad module: add whichever of its sections is missing (with comments).
        try
        {
            string text = File.ReadAllText(iniPath);
            string add = "";
            if (!Ini.HasSection(text, "gamepad")) add += PadConfig.DefaultGamepadText;
            if (!Ini.HasSection(text, "gamepad.map")) add += (add.Length > 0 ? "" : "\r\n") + PadConfig.DefaultMapText;
            if (!Ini.HasSection(text, "quickmenu")) add += PadConfig.DefaultQuickText;
            if (!Ini.HasSection(text, "couch")) add += Couch.DefaultIniText;
            if (!Ini.HasSection(text, "status")) add += "\r\n" + StatusChecks.DefaultIniText;
            if (add.Length == 0) return;
            Ini.WriteFile(iniPath, text.TrimEnd() + "\r\n\r\n" + add.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            Log.Write("app", "added missing section(s) to grip.ini");
        }
        catch (Exception ex) { Log.Write("app", "could not add [gamepad] sections: " + ex.Message); }
    }

    void LoadConfig()
    {
        string text = null;
        for (int i = 0; i < 5 && text == null; i++)
        {
            try { text = File.ReadAllText(iniPath); }
            catch (IOException) { Thread.Sleep(80); }
        }
        if (text == null) { Log.Write("app", "could not read grip.ini"); return; }
        var ini = Ini.Parse(text);
        Hex.ExeOverride = ini.Get("general", "hex_exe", "");
        // before the first Load: the app in front at startup gets its kept mode, and kept entries that
        // now have a preset are dropped (review 12-06)
        if (buttons.Kept == null && Log.Folder != null) buttons.Kept = new KeptModes(Path.Combine(Log.Folder, KeptModes.FileName));
        buttons.Load(ini);
        var pad = PadConfig.From(ini);
        gamepad.Load(pad);
        couch.Load(ini);
        status.Load(ini);
        Awake.SetUser(ini.GetBool("general", "keep_awake", false));
        double us;
        UiScale.User = double.TryParse(ini.Get("general", "ui_scale", "1"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out us)
            ? (float)Math.Max(0.5, Math.Min(3, us)) : 1f;
        // (not while Settings shows an unsaved glass preview: the app's own ini writes would undo it)
        if (settings == null || settings.IsDisposed || !settings.GlassPreviewActive)
            Glass.Configure(ini.GetInt("general", "glass", Glass.DefaultLevel, 0, 100), ini.GetBool("general", "glass_follow_windows", true), Glass.ParseFrost(ini.Get("general", "frost", "auto")));
        // round 7: the quick menu's and the keyboard's glass motion ([glass]); not while Settings shows
        // unsaved values live (round 8)
        if (settings == null || settings.IsDisposed || !settings.GlassValuesLive) GlassValues.Load(ini);
        GpuHost.Configure(ini.GetBool("general", "gpu", true));
        GpuHost.LiveBackdrop = ini.GetBool("general", "glass_live", true);
        string mk = ini.Get("general", "mute_key", "none");
        string am = ini.Get("general", "after_stream_mic", "none").Trim();
        afterStreamMic = am.Equals("none", StringComparison.OrdinalIgnoreCase) ? "" : am;
        bool hexWas = hexFollowsStream;
        hexFollowsStream = ini.GetBool("general", "hex_follows_stream", true);
        // turned off: a stream mic Grip picked for Hex goes back now (nothing looks after it any more)
        if (hexWas && !hexFollowsStream && streamMic != null) streamMic.ReleaseHex();
        UpdateTray();                  // keep-awake / couch state in the tooltip after a reload
        chord.Enabled = ini.GetBool("general", "chord", true);
        chord.WindowMs = (uint)ini.GetInt("general", "chord_ms", 80, 20, 150);
        chord.InFullscreen = ini.GetBool("general", "chord_fullscreen", false);
        string f = ini.Get("general", "flip_key", "Insert"), p = ini.Get("general", "pin_key", "Ctrl+Shift+Insert");
        if (f != flipKey || p != pinKey || pad.PauseKey != padKey || mk != muteKey)
        {
            flipKey = f;
            pinKey = p;
            buttons.PinKey = p.Length > 0 && !p.Equals("none", StringComparison.OrdinalIgnoreCase) ? p : "the pin hotkey";
            padKey = pad.PauseKey;
            muteKey = mk;
            if (hotkeysReady) RegisterHotkeys();
        }
    }

    void RegisterHotkeys()
    {
        Native.UnregisterHotKey(hot.Handle, HK_FLIP);
        Native.UnregisterHotKey(hot.Handle, HK_PIN);
        Native.UnregisterHotKey(hot.Handle, HK_PAD);
        Native.UnregisterHotKey(hot.Handle, HK_MUTE);
        RegisterOne(HK_FLIP, flipKey);
        RegisterOne(HK_PIN, pinKey);
        RegisterOne(HK_PAD, padKey);
        RegisterOne(HK_MUTE, muteKey);
    }

    // ------------------------------------------------------------------ couch, keep awake, mics, pointer
    void OnAppAction(PadAction.Kind k)
    {
        if (k == PadAction.Kind.Couch) couch.Toggle();
        else if (k == PadAction.Kind.KeepAwake) SetKeepAwake(!Awake.User);
        else if (k == PadAction.Kind.MuteMics) ToggleMics();
        else if (k == PadAction.Kind.FindPointer) ring.Flash();
        else if (k == PadAction.Kind.ShowDesktop) ShowDesktop();
        else if (k == PadAction.Kind.FlipMode) buttons.Flip();
        else if (k == PadAction.Kind.SaveMode) buttons.Pin(null);
    }

    /// Explorer's own "show desktop" (the taskbar corner), asked over COM instead of pressing
    /// Win+D: injected keys are blocked while an admin window (Task Manager) is in front, this isn't.
    void ShowDesktop()
    {
        // One-way: ToggleDesktop would bring the windows back on every second press.
        IntPtr fgw = Native.GetForegroundWindow();
        var cls = new StringBuilder(64);
        if (fgw != IntPtr.Zero) Native.GetClassName(fgw, cls, cls.Capacity);
        string c = cls.ToString();
        if (c == "Progman" || c == "WorkerW") { Log.Write("app", "show desktop: already showing"); return; }
        object shell = null;
        try
        {
            var t = Type.GetTypeFromProgID("Shell.Application");
            shell = Activator.CreateInstance(t);
            t.InvokeMember("ToggleDesktop", System.Reflection.BindingFlags.InvokeMethod, null, shell, null);
            Log.Write("app", "show desktop (explorer)");
        }
        catch (Exception ex)
        {
            Log.Write("app", "show desktop failed: " + ex.Message);
            osd.Say("Couldn't Show the Desktop", ex.Message, TrayArt.Paused, 3000);
        }
        finally { if (shell != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
    }

    void SetKeepAwake(bool on)
    {
        Awake.SetUser(on);
        try { Ini.SetInFile(iniPath, "general", "keep_awake", on ? "on" : "off"); }
        catch (Exception ex) { Log.Write("app", "save keep_awake failed: " + ex.Message); }
        osd.Say(on ? "Keep Awake On" : "Keep Awake Off", "", on ? TrayArt.Pad : TrayArt.Paused, 1800);
        UpdateTray();
    }

    void StartAudioThread()
    {
        var t = new Thread(delegate()
        {
            foreach (var job in audioQ.GetConsumingEnumerable())
            {
                try { job(); } catch (Exception ex) { Log.Write("audio", "job failed: " + ex.Message); }
            }
        });
        t.IsBackground = true;
        t.Name = "audio";
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        RefreshMics();
    }

    void RefreshMics()
    {
        audioQ.Add(delegate { bool? m = AudioCtl.MicsMuted(); micState = m == null ? -1 : m.Value ? 1 : 0; });
    }

    /// Mute every mic if any is live, else unmute them all (audio thread).
    void ToggleMics()
    {
        audioQ.Add(delegate
        {
            int count = AudioCtl.CaptureCount();
            if (count < 0) { Log.Write("audio", "can't list microphones: " + AudioCtl.LastError); osd.Say("Couldn't Read the Mics", AudioCtl.LastError ?? "", TrayArt.Paused, 3000); return; }
            if (count == 0) { osd.Say("No Mics Found", "", TrayArt.Paused, 2000); return; }
            bool mute = AudioCtl.MicsMuted() != true;
            int n = AudioCtl.SetMicsMuted(mute);
            bool? after = AudioCtl.MicsMuted();
            micState = after == null ? -1 : after.Value ? 1 : 0;
            if (n < 0)
            {
                Log.Write("audio", (mute ? "mute" : "unmute") + " failed: " + AudioCtl.LastError);
                osd.Say(mute ? "Couldn't Mute Every Mic" : "Couldn't Unmute Every Mic", AudioCtl.LastError ?? "See Log", TrayArt.Paused, 3500);
            }
            else
            {
                Log.Write("audio", (mute ? "muted " : "unmuted ") + n + " mic(s)");
                osd.Say(mute ? "Mics Muted" : "Mics On", count + " Mic" + (count == 1 ? "" : "s"), mute ? TrayArt.Paused : TrayArt.Pad, 1800);
            }
        });
    }

    // ------------------------------------------------------------------ settings window, power
    ModeCard modeCard;

    /// The left-click card: mode + app, with Save when there's no preset, Undo right after a save.
    void ShowModeCard()
    {
        if (modeCard == null || modeCard.IsDisposed) modeCard = new ModeCard();
        string mode = buttons.Mode ?? "off";
        bool paused = buttons.Paused;
        string app = buttons.ShownName;
        Color dot = paused ? TrayArt.Paused : TrayArt.For(mode);
        string title = paused ? "Paused" : Buttons.Title(mode), sub = app, button = null;
        bool blue = false;
        Action click = null;
        if (buttons.CanUndo && string.Equals(buttons.UndoApp, buttons.AppName, StringComparison.OrdinalIgnoreCase))
        {
            title = "Saved";
            sub = app + "  ·  Always " + Buttons.Title(mode);
            button = "Undo";
            click = delegate { buttons.UndoPin(true); ShowModeCard(); };
        }
        else
        {
            if (!paused && app.Length > 0) sub = app + "  \u00B7  " + buttons.Source;
            if (!paused && buttons.CanSave)
            {
                button = "Save";
                blue = true;
                click = delegate { buttons.Pin(buttons.Mode, true); ShowModeCard(); };
            }
        }
        modeCard.ShowFor(tray, title, sub, dot, paused, button, blue, click);
    }

    void ShowSettings()
    {
        try
        {
            if (settings == null || settings.IsDisposed)
            {
                if (integrations != null) integrations.CheckSoon(0);
                settings = new SettingsWindow(iniPath);
                settings.FormClosed += delegate { settings = null; };
                settings.Pours = true;
                settings.Show();
            }
            if (settings.WindowState == FormWindowState.Minimized) settings.WindowState = FormWindowState.Normal;
            settings.TopMost = true;     // come to the front even when opened from the gamepad
            settings.TopMost = false;
            settings.Activate();
        }
        catch (Exception ex)
        {
            Log.Write("settings", "open failed: " + ex);
            osd.Say("Couldn't Open Settings", ex.Message, TrayArt.Paused, 4000);
        }
    }

    void OnSessionEnding(object s, Microsoft.Win32.SessionEndingEventArgs e) { gamepad.PowerOffAll(e.Reason.ToString().ToLowerInvariant()); }

    void OnPowerMode(object s, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend) gamepad.PowerOffAll("sleep");
    }

    /// Windows transparency effects or the light / dark taskbar changed: glass and tray icon follow.
    void OnUserPreference(object s, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category != Microsoft.Win32.UserPreferenceCategory.General && e.Category != Microsoft.Win32.UserPreferenceCategory.Color &&
            e.Category != Microsoft.Win32.UserPreferenceCategory.VisualStyle) return;
        Ui(delegate
        {
            Glass.Reconfigure();

            UpdateTray();
        });
    }

    void RegisterOne(int id, string text)
    {
        if (string.IsNullOrEmpty(text) || text.Equals("none", StringComparison.OrdinalIgnoreCase)) return;
        uint mods, vk;
        if (!KeyCombo.TryParseHotkey(text, out mods, out vk))
        {
            Log.Write("app", "bad hotkey \"" + text + "\"");
            osd.Say("Bad Hotkey", "\"" + text + "\"", TrayArt.Paused, 4000);
            return;
        }
        if (!Native.RegisterHotKey(hot.Handle, id, mods | KeyCombo.MOD_NOREPEAT, vk))
        {
            Log.Write("app", "RegisterHotKey(" + text + ") failed, error " + Marshal.GetLastWin32Error());
            osd.Say("Hotkey Taken", text, TrayArt.Paused, 5000);
            return;
        }
        Log.Write("app", "hotkey " + text + " registered");
    }

    // ------------------------------------------------------------------ tray
    void UpdateTray()
    {
        string mode = buttons.Mode ?? "off";
        bool paused = buttons.Paused;
        bool errors = Fault.Repeating;
        Color dot = errors ? TrayArt.Error : gamepad == null || !gamepad.Connected ? Color.Empty : gamepad.Active ? TrayArt.Pad : TrayArt.Paused;
        // the Grip logo with the mode dot, dimmed when paused; cross-fades on change (TrayFade owns the icons)
        TrayFade.Set(tray, paused ? TrayArt.Paused : TrayArt.For(mode), paused, dot);
        // the hover card (#6, #3): "Dictation" over "Claude · Keep Awake · Pad On"
        string shown = buttons.ShownName;
        string text = "Grip - " + (paused ? "Paused" : Buttons.Title(mode)) + (shown.Length > 0 ? " (" + shown + ")" : "") +
                      (gamepad != null && gamepad.Connected ? " · Pad " + (gamepad.Active ? "On" : "Paused") : "") +
                      (lsOn ? " · Lossless Scaling On" : "") + (couch != null && couch.On ? " · Couch Mode" : "") + (Awake.On ? " · Keep Awake" : "") + (errors ? " · Errors" : "");
        TrayTip.Set(text, paused ? TrayArt.Paused : TrayArt.For(mode), paused);
        // attached, TrayTip.Set keeps the accessible name (blank only while the pointer is on the icon)
        if (!TrayTip.Active) tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
    }

    void BuildMenu()
    {
        menu.SuspendLayout();              // one layout pass for the whole rebuild (~12 ms per open)
        var old = new ToolStripItem[menu.Items.Count];
        menu.Items.CopyTo(old, 0);
        menu.Items.Clear();
        foreach (var it in old) it.Dispose();
        var rules = buttons.Rules;

        // At most one red line on top, and only when something is wrong (12-06 #5, E6): errors that
        // keep coming (see Fault), else an app Grip needs that is missing, else a [status] check down.
        string faults = Fault.Summary;
        if (faults.Length > 0)
        {
            var err = new ToolStripMenuItem("\u2717  Errors Repeating");
            err.ToolTipText = faults;
            err.Click += delegate { Open(Path.Combine(dir, "log.txt")); Fault.Clear(); };
            menu.Items.Add(err);
        }
        else
        {
            Integrations.Line missing = null;
            if (integrations != null) foreach (var ln in integrations.Lines) if (ln.Ok == false) { missing = ln; break; }
            StatusChecks.Line down = null;
            if (missing == null) foreach (var ln in status.Lines) if (ln.Ok == false) { down = ln; break; }
            if (missing != null)
            {
                var it = new ToolStripMenuItem("\u2717  " + Buttons.TitleCase(missing.Name) + " Missing");
                it.ToolTipText = missing.Detail;
                it.Click += delegate { ShowSettings(); };
                menu.Items.Add(it);
            }
            else if (down != null)
            {
                var line = down;
                var it = new ToolStripMenuItem("\u2717  " + line.Name + " Down");
                if (line.Open != null) it.Click += delegate { StatusChecks.Launch(line); };
                menu.Items.Add(it);
            }
        }
        if (GameBarTakesGuide())
        {
            var gb = new ToolStripMenuItem("\u26A0  Game Bar Takes Guide");
            gb.ToolTipText = "Xbox Game Bar opens on the Guide button: turn it off";
            gb.Click += delegate { try { Process.Start("ms-settings:gaming-gamebar"); } catch (Exception fx) { Fault.Note("open Game Bar settings", fx); } };
            menu.Items.Add(gb);
        }
        if (buttons.Paused)
        {
            var p = new ToolStripMenuItem("Buttons Paused");      // only while paused; a click resumes
            p.Checked = true;
            p.Click += delegate { buttons.Paused = false; };
            menu.Items.Add(p);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());

        // The modes for the app in front (E3): a pick in an app without a preset is kept (#8), in an
        // app with one it lasts until you switch apps. Under them: Save (#9) or, for 5 s, Undo Save.
        if (rules != null)
        {
            foreach (string m in rules.Order)
            {
                string mode = m;
                var it = new ToolStripMenuItem(Buttons.Title(mode));
                it.Tag = TrayMenu.ModeTag + mode;
                it.Checked = string.Equals(buttons.Mode, mode, StringComparison.OrdinalIgnoreCase);
                it.Click += delegate { buttons.SetHere(mode); };
                menu.Items.Add(it);
            }
            if (buttons.UndoText != null && string.Equals(buttons.UndoApp, buttons.AppName, StringComparison.OrdinalIgnoreCase))
                menu.Items.Add(buttons.UndoText, null, delegate { buttons.UndoPin(); });
            else if (buttons.CanSave) menu.Items.Add("Save", null, delegate { buttons.Pin(buttons.Mode); });
            menu.Items.Add(new ToolStripSeparator());
        }

        // the everyday switches, two words each (#2); their shortcuts are listed in Settings (#4)
        var padOn = new ToolStripMenuItem("Pad Mouse");
        padOn.Checked = gamepad.EnabledByUser;
        padOn.Click += delegate { gamepad.Toggle(); };
        menu.Items.Add(padOn);
        var couchIt = new ToolStripMenuItem("Couch Mode");
        couchIt.Checked = couch.On;
        couchIt.Click += delegate { couch.Toggle(); };
        menu.Items.Add(couchIt);
        var awakeIt = new ToolStripMenuItem("Keep Awake");
        awakeIt.Checked = Awake.On;
        awakeIt.Click += delegate { SetKeepAwake(!Awake.User); };
        menu.Items.Add(awakeIt);
        RefreshMics();                                   // menu shows the cached state; this refreshes it for next time
        var micIt = new ToolStripMenuItem("Mute Mics");
        micIt.Checked = micState == 1;
        micIt.Click += delegate { ToggleMics(); };
        menu.Items.Add(micIt);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings", null, delegate { ShowSettings(); });
        var more = new ToolStripMenuItem("More");
        more.DropDownItems.Add("Edit Config", null, delegate { Open(iniPath); });
        more.DropDownItems.Add("Open Log", null, delegate { Open(Path.Combine(dir, "log.txt")); });
        menu.Items.Add(more);
        menu.Items.Add("Exit", null, delegate { Log.Write("app", "exit from tray menu"); ExitThread(); });
        menu.ResumeLayout(false);
        TrayMenu.Decorate(menu);           // icons + header/status styling by item text (handlers untouched)
    }

    /// Windows' "Open Xbox Game Bar using this button on a controller" (on unless turned off).
    static bool GameBarTakesGuide()
    {
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar"))
            {
                object v = k == null ? null : k.GetValue("UseNexusForGameBarEnabled");
                return v == null || Convert.ToInt32(v) != 0;
            }
        }
        catch (Exception) { return false; }
    }

    static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"")); }
        catch (Exception ex) { Log.Write("app", "open failed: " + ex.Message); }
    }

    protected override void ExitThreadCore()
    {
        watchdog.Stop();
        trayRetry.Stop();
        reload.Stop();
        watcher.EnableRaisingEvents = false;
        watcher.Dispose();
        hook.Stop();
        lsTimer.Stop();                // nothing new may start while we shut down
        couch.Dispose();
        Awake.Exit();                  // release the holds and publish KeepAwake = 0
        HexPtt.BeforeStart = null;
        if (streamMic != null) streamMic.Dispose();   // before the audio queue closes
        audioQ.CompleteAdding();
        Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerMode;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreference;
        gamepad.Dispose();           // stops polling; releases held clicks/keys, stops Hex
        buttons.Shutdown();          // release held keys, stop/cancel Hex
        Injector.Drain(2500);
        if (settings != null && !settings.IsDisposed) settings.CloseNoAsk();   // exiting: never the save sheet
        kb.Dispose();
        status.Dispose();
        quick.Dispose();
        ring.Dispose();
        fg.Dispose();
        if (quitWait != null) quitWait.Unregister(null);
        Native.UnregisterHotKey(hot.Handle, HK_FLIP);
        Native.UnregisterHotKey(hot.Handle, HK_PIN);
        Native.UnregisterHotKey(hot.Handle, HK_PAD);
        Native.UnregisterHotKey(hot.Handle, HK_MUTE);
        tray.Visible = false;
        tray.Dispose();
        TrayFade.Dispose();
        TrayTip.Dispose();
        if (modeCard != null) modeCard.Dispose();
        hot.DestroyHandle();
        osd.Dispose();
        quit.Dispose();
        base.ExitThreadCore();
    }
}

static class DefaultIni
{
    public const string Text =
@"; Grip settings. Saved changes apply within a second, no restart needed.
; Tray icon > Edit settings opens this file.

[general]
flip_key = Insert                 ; next mode for the app in front, until you switch apps
pin_key = Ctrl+Shift+Insert       ; keep the current mode for this app (writes [apps] below)
chord = on                        ; Left+Right click together = same as flip_key
chord_ms = 80                     ; how close together the two clicks must be (20-150)
chord_fullscreen = off            ; chord also in fullscreen apps (games, video)?
hex_cancel_ms = 250               ; a Hex press shorter than this cancels instead of pasting
hex_exe =                         ; optional full path to Hex's desktop executable, blank = auto
debug = off                       ; on = log every side-button press and app switch to log.txt
after_stream_mic = none           ; after a Rubylight stream, switch the default mic back to this one (part of its name)
hex_follows_stream = on           ; Hex follows the Rubylight stream mic while you stream and goes back to its own mic after
glass = 35                        ; Liquid Glass: 0 = clear (most see-through) .. 100 = tinted (most solid)
glass_follow_windows = on         ; Windows Transparency effects off = solid glass everywhere
frost = auto                      ; how blurred the backdrop is behind glass: auto (follows glass) or 0 (sharp) .. 100 (heavy)
gpu = on                          ; draw glass on the graphics card; off = the software renderer (also used when no GPU)
glass_live = on                   ; all glass (popups, tray card, quick menu, ring, keyboard) follows the window behind it live (video, scrolling); off = a still snapshot

; Back in every mode but pass-through (off): an action, or per-mode = each mode's own .back below
[buttons]
back = tap Enter

; What the side buttons do in each mode.
; Actions: hex-hold | tap <keys> | hold <keys> | native (normal Back/Forward) | none
[modes]
dictation.forward = hex-hold      ; Hex push-to-talk: talk while held, pastes on release
dictation.back = tap Enter        ; send (waits for Hex to finish pasting first)
scaling.forward = tap Ctrl+Alt+S  ; Lossless Scaling on/off
scaling.back = native             ; normal browser Back

; Which mode each app gets:  exe name = mode
; @games = anything inside a [games] folder,  * = everything else
[apps]
claude.exe = dictation
@games = scaling
* = dictation

; Folders that count as games (any drive). Separate with |
[games]
folders = steamapps\common | Epic Games | GOG Galaxy\Games | EA Games | Ubisoft Game Launcher\games | XboxGames
exclude = Epic Games\Launcher

" + PadConfig.DefaultIniText + Couch.DefaultIniText + "\r\n" + StatusChecks.DefaultIniText + "\r\n" + GlassValues.DefaultIniText;
}
