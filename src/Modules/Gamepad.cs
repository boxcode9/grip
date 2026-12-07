// Octo - Gamepad module: the pad drives the mouse, Controller Companion style.
//   - View + Start turns the pad mouse on/off (one global switch, works in games too)
//   - the physical mouse keeps working: the pointer position re-syncs whenever something else moved it
//   - pauses itself in fullscreen apps and Playnite Fullscreen; View + Start overrides for that app
//   - Guide (Xbox/home) button layer, double-tap Guide, petals on-screen keyboard
// Threads: "pad" polls XInput on a high-resolution timer and sends pointer moves itself;
// key actions go through the injector queue; anything visual is marshalled to the UI thread.
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

sealed class Gamepad : IDisposable
{
    const int N = 17;   // PadConfig.Bits
    const uint VIEW = 0x20, START = 0x10, GUIDE = 0x400, L3 = 0x40, R3 = 0x80, LB = 0x100, RB = 0x200,
               UP = 0x1, DOWN = 0x2, LEFT = 0x4, RIGHT = 0x8, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
    static readonly ushort[] VkBack = { 0x08 }, VkSpace = { 0x20 }, VkEnter = { 0x0D }, VkLeft = { 0x25 }, VkRight = { 0x27 };

    sealed class Slot
    {
        public uint Index;
        public bool Present, Ignored;
        public string VidPid = "";
        public uint Prev, Consumed, KbPending;
        public long ViewDownAt;
        public bool RsMuted;          // right stick does nothing until it returns to centre (quick menu gesture)
        public long PowerOffCheck;
        public long NextProbe, GuideDownAt, LastGuideTap, RumbleOff, RsNext;
        public bool VsLatched, GuideUsed;
        public int RsDir;
        public uint KbHoldBit;        // keyboard: the button holding Backspace down (repeats while held)
        public long KbHoldAt, KbHoldNext;
        public readonly PadAction[] Active = new PadAction[N];
        public readonly PadAction[] Pending = new PadAction[N];   // View / Start fire on release
        public readonly long[] DownAt = new long[N];
        public readonly long[] RepeatAt = new long[N];
    }

    readonly Osd osd;
    readonly Action<Action> ui;
    readonly Func<bool> fullscreen;
    readonly Slot[] slots = new Slot[4];
    readonly ConcurrentQueue<Action> requests = new ConcurrentQueue<Action>();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly long tps = Stopwatch.Frequency;
    readonly PadAction hexAction;
    Thread thread;
    volatile bool stop;
    IntPtr timer;
    volatile PadConfig cfg = new PadConfig();
    volatile string app = "";

    // published for the UI
    volatile bool connected, active, enabledUser = true, overrideOn;
    volatile string padInfo = "";
    volatile int presentMask;
    public event Action Changed;          // raised on the UI thread
    public Action OpenSettings;           // UI thread
    public KeyboardOverlay Overlay;       // UI thread
    public QuickMenuOverlay Quick;        // UI thread
    public Action<PadAction.Kind> AppAction;   // couch / keep-awake / mute-mics / find-pointer, run on the UI thread

    // pad-thread state
    bool lastCfgEnabled = true, wasActive, precision, kbOpen, kbShift, caps;
    string overrideApp, lastApp = "";
    PadConfig lastCfgSeen;
    bool qmOpen;
    int qmSel = -1;
    Slot qmOwner;
    long lastPadMove;
    int kbPetal = -1;
    bool kbListening;                  // the talk button is held while the keyboard is open
    string echo = "";
    double posX, posY, accX, accY;
    bool kbMove;
    double tickDt = 0.004;
    int sentX = int.MinValue, sentY;
    long lastMove, edgeSince, lastTick, lastInput;
    int vx0, vy0, vw = 1, vh = 1;

    public Gamepad(Osd osd, Action<Action> ui, Func<bool> fullscreen)
    {
        this.osd = osd;
        this.ui = ui;
        this.fullscreen = fullscreen;
        for (uint i = 0; i < 4; i++) slots[i] = new Slot { Index = i };
        string e;
        hexAction = PadAction.Parse("hex-hold", out e);
    }

    public bool Connected { get { return connected; } }
    public bool Active { get { return active; } }
    public bool EnabledByUser { get { return enabledUser; } }
    public bool OverrideOn { get { return overrideOn; } }
    public string PadInfo { get { return padInfo; } }
    public string KeyboardStyle { get { return cfg.KeyboardStyle; } }

    // ------------------------------------------------------------------ UI thread
    public void Load(PadConfig c)
    {
        if (thread == null) { enabledUser = c.Enabled; lastCfgEnabled = c.Enabled; }
        cfg = c;
        foreach (string e in c.Errors) Log.Write("pad", "config: " + e);
        if (c.Errors.Count > 0)
            osd.Say("Gamepad Settings Problem", c.Errors[0] + (c.Errors.Count > 1 ? "  (+" + (c.Errors.Count - 1) + " More in the Log)" : ""), TrayArt.Paused, 6000);
    }

    public void OnApp(string path) { app = Path.GetFileName(path ?? ""); }

    /// Hotkey / tray: same as View + Start.
    public void Toggle() { requests.Enqueue(delegate { ToggleEmu(); }); }

    public void Start()
    {
        timer = Native.CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, Native.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Native.TIMER_ALL_ACCESS);
        if (timer == IntPtr.Zero)
        {
            Log.Write("pad", "no high-resolution timer (error " + Marshal.GetLastWin32Error() + "); using a normal one");
            timer = Native.CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, 0, Native.TIMER_ALL_ACCESS);
        }
        thread = new Thread(Run);
        thread.IsBackground = true;
        thread.Name = "pad";
        thread.Priority = ThreadPriority.AboveNormal;
        thread.Start();
    }

    /// Shutdown / sleep: switch the pads off (only works on pads that support it).
    public void PowerOffAll(string why)
    {
        if (!cfg.OffAtShutdown) return;
        int mask = presentMask;
        for (uint i = 0; i < 4; i++)
            if ((mask & (1 << (int)i)) != 0)
                Log.Write("pad", "power off pad " + (i + 1) + " (" + why + "): result " + XInput.PowerOff(i));
    }

    public void Dispose()
    {
        stop = true;
        if (thread != null && !thread.Join(2000)) Log.Write("pad", "pad thread did not stop in time");
    }

    // ------------------------------------------------------------------ pad thread
    void Run()
    {
        Log.Write("pad", "polling started" + (XInput.HasGuide ? "" : " (no Guide button)"));
        lastTick = clock.ElapsedTicks;
        int interval = 16;
        try
        {
            while (!stop)
            {
                Wait(interval);
                long now = clock.ElapsedTicks;
                double dt = Math.Min(0.05, (now - lastTick) / (double)tps);
                lastTick = now;
                tickDt = dt;
                interval = Tick(now, dt);
            }
        }
        catch (Exception ex)
        {
            Log.Write("pad", "pad thread died: " + ex);
            osd.Say("Gamepad Stopped Working", "Restart to Bring It Back  ·  See Log", TrayArt.Paused, 6000);
        }
        finally
        {
            ReleaseAll();
            CloseKeyboard();
            CloseQuick();
            foreach (var s in slots) if (s.Present) XInput.Rumble(s.Index, 0, 0);
            connected = false;
            active = false;
            Publish();
            if (timer != IntPtr.Zero) { Native.CloseHandle(timer); timer = IntPtr.Zero; }   // closed here, never under a running thread
            Log.Write("pad", "polling stopped");
        }
    }

    int Tick(long now, double dt)
    {
        Action r;
        while (requests.TryDequeue(out r)) r();
        var c = cfg;
        if (!ReferenceEquals(c, lastCfgSeen)) { lastCfgSeen = c; if (kbOpen) PushKb(); }   // e.g. keyboard style switched from the tray
        if (c.Enabled != lastCfgEnabled) { lastCfgEnabled = c.Enabled; enabledUser = c.Enabled; Publish(); }
        string a = app;
        if (a != lastApp)
        {
            lastApp = a;
            if (overrideApp != null && !Same(overrideApp, a)) { overrideApp = null; overrideOn = false; Publish(); }
        }
        bool act = IsActive(c, a);
        if (act != wasActive)
        {
            wasActive = act;
            active = act;
            if (!act) { ReleaseAll(); CloseKeyboard(); CloseQuick(); }
            if (c.Debug) Log.Write("pad", "pad mouse " + (act ? "active" : "inactive") + " in " + (a.Length > 0 ? a : "?"));
            Publish();
        }
        bool any = false, input = false;
        double mvx = 0, mvy = 0, sx = 0, sy = 0;
        int mask = 0;
        foreach (var s in slots)
        {
            if (!s.Present && now < s.NextProbe) continue;
            XInput.State st;
            if (XInput.Get(s.Index, out st) != XInput.ERROR_SUCCESS)
            {
                if (s.Present) Lost(s);
                s.NextProbe = now + tps;   // empty slots are slow to query: once a second
                continue;
            }
            if (!s.Present) Found(s, st, c);
            bool ign = c.IgnorePads.Contains(s.VidPid);
            if (ign != s.Ignored)
            {
                s.Ignored = ign;
                if (ign) ReleaseSlot(s, now);
                else { s.Prev = ButtonBits(st.Pad, 0); s.Consumed = 0; }   // held buttons don't fire on un-ignore
                Publish();
            }
            if (s.Ignored) continue;
            any = true;
            mask |= 1 << (int)s.Index;
            if (PadStep(s, st.Pad, c, now, act, ref mvx, ref mvy, ref sx, ref sy)) input = true;
            if (s.RumbleOff != 0 && now >= s.RumbleOff) { XInput.Rumble(s.Index, 0, 0); s.RumbleOff = 0; }
        }
        if (mask != presentMask) { presentMask = mask; Publish(); }
        if (!any) { if (kbOpen) CloseKeyboard(); CloseQuick(); }
        foreach (var s in slots)
        {
            if (s.PowerOffCheck == 0 || now < s.PowerOffCheck) continue;
            s.PowerOffCheck = 0;
            if (!s.Present) continue;
            Log.Write("pad", "pad " + (s.Index + 1) + " is still on 2.5 s after power-off: it ignores the PC's request");
            osd.Say("Pad Stayed On", "Hold Its Home Button", TrayArt.Paused, 3500);
        }    // pad gone (switched off, asleep): don't leave the keyboard up
        if (act)
        {
            Move(mvx, mvy, now, dt);
            Scroll(sx, sy, dt, c);
            Repeats(now, c);
        }
        if (input) lastInput = now;
        if (!any) return 500;
        if (!act) return 16;                                   // only View + Start / Guide matter
        return now - lastInput < 2 * tps ? 4 : 16;            // 250 Hz while used, 60 Hz when idle
    }

    void Wait(int ms)
    {
        if (timer == IntPtr.Zero) { Thread.Sleep(ms); return; }
        long due = -(long)ms * 10000;                          // relative, 100 ns units
        if (!Native.SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) { Thread.Sleep(ms); return; }
        Native.WaitForSingleObject(timer, 1000);
    }

    bool IsActive(PadConfig c, string a)
    {
        if (!enabledUser || c.Never.Contains(a)) return false;
        if (AutoOff(c, a) && !(overrideApp != null && Same(overrideApp, a))) return false;
        return true;
    }

    bool AutoOff(PadConfig c, string a)
    {
        return (c.AutoOffFullscreen && fullscreen()) || c.AutoOffApps.Contains(a);
    }

    static bool Same(string x, string y) { return string.Equals(x, y, StringComparison.OrdinalIgnoreCase); }

    void Found(Slot s, XInput.State st, PadConfig c)
    {
        s.Present = true;
        s.Prev = ButtonBits(st.Pad, 0);    // a button or trigger already held doesn't fire
        s.Consumed = 0;
        s.VidPid = XInput.VidPid(s.Index) ?? "";
        s.Ignored = c.IgnorePads.Contains(s.VidPid);
        Log.Write("pad", "pad " + (s.Index + 1) + " connected: " + (s.VidPid.Length > 0 ? s.VidPid : "VID:PID unknown") +
                  (s.Ignored ? " (ignored: in ignore_pads)" : ""));
        if (!s.Ignored && !connected && clock.ElapsedMilliseconds > 8000)   // not at every app start
            osd.Say("Gamepad Connected", (enabledUser ? "Pad Mouse On  ·  " : "Pad Mouse Off  ·  ") + Lg.PadCombo, TrayArt.Pad, 2500);
        Publish();
    }

    void Lost(Slot s)
    {
        ReleaseSlot(s, clock.ElapsedTicks);
        s.Present = false;
        s.Prev = 0;
        s.PowerOffCheck = 0;
        Log.Write("pad", "pad " + (s.Index + 1) + " disconnected");
        Publish();
    }

    // ------------------------------------------------------------------ one pad, one tick
    bool PadStep(Slot s, XInput.Gamepad g, PadConfig c, long now, bool act, ref double mvx, ref double mvy, ref double sx, ref double sy)
    {
        uint cur = ButtonBits(g, s.Prev);
        uint pressed = cur & ~s.Prev, released = s.Prev & ~cur;
        bool input = cur != 0;

        // View + Start: the global on/off switch (also in games, like Controller Companion).
        if ((cur & (VIEW | START)) == (VIEW | START))
        {
            if (!s.VsLatched)
            {
                s.VsLatched = true;
                s.Consumed |= VIEW | START;
                if (qmOpen) CloseQuick();
                s.Prev = cur;
                ToggleEmu();
                return true;
            }
        }
        else if ((cur & (VIEW | START)) == 0) s.VsLatched = false;

        // Guide: a layer while held; double-tap = its own action (global).
        if ((pressed & GUIDE) != 0) { s.GuideDownAt = now; s.GuideUsed = false; }
        if ((cur & GUIDE) != 0 && (pressed & ~GUIDE) != 0) s.GuideUsed = true;
        if ((released & GUIDE) != 0 && !s.GuideUsed && now - s.GuideDownAt < tps * 4 / 10)
        {
            if (s.LastGuideTap != 0 && now - s.LastGuideTap < tps * 4 / 10)
            {
                s.LastGuideTap = 0;
                var d = c.For("guide+double");
                if (d != null && d.What != PadAction.Kind.None) { if (c.Debug) Log.Write("pad", "guide double-tap -> " + d.Text); Fire(d, s, now); }
            }
            else s.LastGuideTap = now;
        }
        bool guide = (cur & GUIDE) != 0;

        // Releases first: an action always ends on the control that started it.
        for (int i = 0; i < N; i++)
        {
            uint bit = PadConfig.Bits[i];
            if (bit == GUIDE || (released & bit) == 0) continue;
            if (bit == VIEW)
            {
                s.ViewDownAt = 0;
                if (qmOpen && qmOwner == s)
                {
                    int sel = qmSel;
                    bool run = sel >= 0 && (s.Consumed & VIEW) == 0;
                    CloseQuick(run);
                    if (run) RunQuick(sel, s, now, c);
                }
            }
            if ((s.KbPending & bit) != 0)
            {
                s.KbPending &= ~bit;
                if (kbOpen && (s.Consumed & bit) == 0) KbPress(bit, s, i, now, c);
            }
            if (s.Active[i] != null) { var a = s.Active[i]; s.Active[i] = null; Release(a, s, i, now); }
            else if (s.Pending[i] != null)
            {
                var a = s.Pending[i];
                s.Pending[i] = null;
                if (act && (s.Consumed & bit) == 0) Fire(a, s, now);
            }
            s.Consumed &= ~bit;
        }

        if (act)
        {
            for (int i = 0; i < N; i++)
            {
                uint bit = PadConfig.Bits[i];
                if (bit == GUIDE || (pressed & bit) == 0 || (s.Consumed & bit) != 0) continue;
                string name = PadConfig.Names[i];
                if (qmOpen && qmOwner == s)
                {
                    if (bit == B) { if (c.Debug) Log.Write("pad", "quick menu cancelled"); CloseQuick(); }
                    continue;                                          // nothing else fires under the menu
                }
                if (guide)
                {
                    var ga = c.For("guide+" + name);
                    if (c.Debug) Log.Write("pad", "guide+" + name + " -> " + (ga == null ? "none" : ga.Text));
                    if (ga != null && ga.What != PadAction.Kind.None) { s.Active[i] = ga; s.DownAt[i] = now; Press(ga, s, i, now, c); }
                    continue;
                }
                if (kbOpen)
                {
                    if (bit == VIEW || bit == START) s.KbPending |= bit;   // on release: View + Start must never type
                    else KbPress(bit, s, i, now, c);
                    continue;
                }
                if (bit == VIEW) s.ViewDownAt = now;                  // (before the "none" check: the quick menu works anyway)
                var a = c.For(name);
                if (c.Debug) Log.Write("pad", name + " down in " + (lastApp.Length > 0 ? lastApp : "?") + " -> " + (a == null ? "none" : a.Text));
                if (a == null || a.What == PadAction.Kind.None) continue;
                if (bit == VIEW || bit == START) { s.Pending[i] = a; continue; }
                s.Active[i] = a;
                s.DownAt[i] = now;
                Press(a, s, i, now, c);
            }

            if (!qmOpen && !kbOpen && c.QuickMenu && s.ViewDownAt != 0 && (cur & VIEW) != 0 && (s.Consumed & VIEW) == 0 &&
                now - s.ViewDownAt >= tps * c.QuickHoldMs / 1000)
                OpenQuick(s, c);
            if (qmOpen && qmOwner == s)
            {
                int qs = KbLayout.PetalPick(Math.Max(-1, g.RX / 32767.0), Math.Max(-1, g.RY / 32767.0));
                if (qs >= 0 && qs != qmSel) { qmSel = qs; PushQuick(c); }   // centred stick keeps the last slot; B cancels
                // round 8: where the stick points (screen radians, y down), so the highlight can glide with it
                if (qs >= 0) { var qo = Quick; if (qo != null) qo.Aim = (float)Math.Atan2(-g.RY / 32767.0, g.RX / 32767.0); }
            }

            double lx, ly, lm, rx, ry, rm;
            Stick(g.LX, g.LY, c.DeadzonePct / 100.0, out lx, out ly, out lm);
            Stick(g.RX, g.RY, c.DeadzonePct / 100.0, out rx, out ry, out rm);
            if (lm > 0 || rm > 0) input = true;
            if ((c.QuickMenu && s.ViewDownAt != 0) || (qmOpen && qmOwner == s)) s.RsMuted = true;
            else if (rm == 0) s.RsMuted = false;
            if (kbOpen)
            {
                KbStick(Math.Max(-1, g.LX / 32767.0), Math.Max(-1, g.LY / 32767.0), now, c);
                if (!kbMove) KbArrows(s, rx * rm, now, c);
                KbHoldRepeat(s, cur, now, c);
            }
            else
            {
                s.KbHoldBit = 0;
                if (lm > 0)
                {
                    double boost = 1;
                    if (c.EdgeBoost && lm >= 0.97)
                    {
                        if (edgeSince == 0) edgeSince = now;
                        double t = (now - edgeSince) / (double)tps;
                        if (t > 0.4) boost = 1 + Math.Min(1, (t - 0.4) / 0.8);
                    }
                    else edgeSince = 0;
                    double speed = c.Speed * Math.Pow(lm, c.Accel) * (precision ? c.PrecisionPct / 100.0 : 1) * boost;
                    mvx += lx * speed;
                    mvy -= ly * speed;                 // stick up = screen up
                }
                if (rm > 0 && !s.RsMuted)
                {
                    double units = c.ScrollSpeed * rm * rm * 120;
                    sx += rx * units;
                    sy += ry * units;                  // stick up = wheel away = scroll up
                }
            }
        }
        s.Prev = cur;
        return input;
    }

    /// XInput buttons plus the triggers as virtual buttons (with hysteresis against the previous state).
    static uint ButtonBits(XInput.Gamepad g, uint prev)
    {
        uint cur = g.Buttons;
        if (g.LT > 40 || ((prev & PadConfig.LT) != 0 && g.LT > 20)) cur |= PadConfig.LT;
        if (g.RT > 40 || ((prev & PadConfig.RT) != 0 && g.RT > 20)) cur |= PadConfig.RT;
        return cur;
    }

    /// Radial deadzone; (ux, uy) unit direction, m = 0..1 past the deadzone.
    public static void Stick(short sx, short sy, double dz, out double ux, out double uy, out double m)
    {
        double x = Math.Max(-1, sx / 32767.0), y = Math.Max(-1, sy / 32767.0);
        double len = Math.Sqrt(x * x + y * y);
        if (len <= dz || len == 0) { ux = uy = m = 0; return; }
        ux = x / len;
        uy = y / len;
        m = Math.Min(1, (len - dz) / (1 - dz));
    }

    // ------------------------------------------------------------------ actions
    void Press(PadAction a, Slot s, int i, long now, PadConfig c)
    {
        switch (a.What)
        {
            case PadAction.Kind.Tap: { var v = a.Vks; Injector.Enqueue(delegate { HexPtt.BeforeTap(); Injector.Tap(v); }); break; }
            case PadAction.Kind.Hold: { var v = a.Vks; Injector.Enqueue(delegate { Injector.Down(v); }); break; }
            case PadAction.Kind.Repeat: { var v = a.Vks; Injector.Enqueue(delegate { Injector.Tap(v); }); s.RepeatAt[i] = now + tps * c.RepeatDelay / 1000; break; }
            case PadAction.Kind.LeftClick: Click(Native.MOUSEEVENTF_LEFTDOWN); break;
            case PadAction.Kind.RightClick: Click(Native.MOUSEEVENTF_RIGHTDOWN); break;
            case PadAction.Kind.MiddleClick: Click(Native.MOUSEEVENTF_MIDDLEDOWN); break;
            case PadAction.Kind.Keyboard:
                if (kbOpen) CloseKeyboard();
                else if (wasActive && !qmOpen) OpenKeyboard();    // never while the pad mouse is off (its keys would do nothing)
                break;
            case PadAction.Kind.Precision:
                precision = !precision;
                osd.Say(precision ? "Precision Pointer" : "Normal Pointer", precision ? c.PrecisionPct + "% Speed" : "", TrayArt.Pad, 1200);
                break;
            case PadAction.Kind.HexHold: Injector.Enqueue(HexPtt.Start); break;
            case PadAction.Kind.Settings: { var o = OpenSettings; if (o != null) ui(o); break; }
            case PadAction.Kind.Maximize:
            {
                IntPtr h = Native.GetForegroundWindow();
                if (h != IntPtr.Zero) Native.ShowWindowAsync(h, Native.IsZoomed(h) ? Native.SW_RESTORE : Native.SW_MAXIMIZE);
                break;
            }
            case PadAction.Kind.DisplayCycle: DisplayCycle(); break;
            case PadAction.Kind.PadOff:
            {
                int r = XInput.PowerOff(s.Index);
                Log.Write("pad", "power off pad " + (s.Index + 1) + ": result " + r);
                if (r == 0) s.PowerOffCheck = now + tps * 25 / 10;
                if (r != 0) osd.Say("Can't Switch This Pad Off", r == -1 ? "XInput Has No Power-Off" : "XInput Error " + r, TrayArt.Paused, 3000);
                break;
            }
            case PadAction.Kind.Toggle: ToggleEmu(); break;
            case PadAction.Kind.Couch:
            case PadAction.Kind.KeepAwake:
            case PadAction.Kind.MuteMics:
            case PadAction.Kind.FindPointer:
            case PadAction.Kind.ShowDesktop:
            case PadAction.Kind.FlipMode:
            case PadAction.Kind.SaveMode:
            {
                var cb = AppAction;
                var kind = a.What;
                if (cb != null) ui(delegate { cb(kind); });
                break;
            }
        }
    }

    // ------------------------------------------------------------------ quick menu (hold View)
    void OpenQuick(Slot s, PadConfig c)
    {
        qmOpen = true;
        qmOwner = s;
        qmSel = -1;
        s.Pending[Array.IndexOf(PadConfig.Bits, VIEW)] = null;   // held long: no Task View on release
        if (c.Debug) Log.Write("pad", "quick menu open");
        var q = Quick;
        if (q != null) q.Aim = float.NaN;
        if (q != null) q.Target = QuickViewOf(c);
        ui(delegate { if (Quick != null) Quick.ShowAt(); });
    }

    void CloseQuick() { CloseQuick(false); }

    /// instant = a slot is about to run (hide before its keys land); otherwise fade out.
    void CloseQuick(bool instant)
    {
        if (!qmOpen) return;
        qmOpen = false;
        qmOwner = null;
        if (instant) ui(delegate { if (Quick != null) Quick.HideNow(); });
        else ui(delegate { if (Quick != null) Quick.HideAnimated(); });
    }

    void PushQuick(PadConfig c)
    {
        var o = Quick;
        if (o != null) o.Target = QuickViewOf(c);
    }

    QuickView QuickViewOf(PadConfig c)
    {
        var v = new QuickView { Sel = qmSel };
        for (int i = 0; i < 8; i++) v.Labels[i] = c.QuickShown[i];
        return v;
    }

    void RunQuick(int sel, Slot s, long now, PadConfig c)
    {
        var a = c.QuickAction[sel];
        Log.Write("pad", "quick menu: " + c.QuickLabel[sel] + " -> " + (a == null ? "none" : a.Text));
        // let the UI thread take the menu off screen first (a Screenshot slot must not capture it):
        // queued keys and clicks wait behind this short pause
        Injector.Enqueue(delegate { Thread.Sleep(80); });
        if (a != null && a.What != PadAction.Kind.None) Fire(a, s, now);
    }

    void Release(PadAction a, Slot s, int i, long now)
    {
        switch (a.What)
        {
            case PadAction.Kind.Hold: { var v = a.Vks; Injector.Enqueue(delegate { Injector.Up(v); }); break; }
            case PadAction.Kind.HexHold:
            {
                uint held = (uint)Math.Max(0, (now - s.DownAt[i]) * 1000 / tps);
                Injector.Enqueue(delegate { HexPtt.Stop(held); });
                if (kbListening)
                {
                    kbListening = false;
                    if (held >= HexPtt.CancelMs) echo = "";   // the dictated words went straight into the app: start the field afresh
                    PushKb();
                }
                break;
            }
            case PadAction.Kind.LeftClick: Click(Native.MOUSEEVENTF_LEFTUP); break;
            case PadAction.Kind.RightClick: Click(Native.MOUSEEVENTF_RIGHTUP); break;
            case PadAction.Kind.MiddleClick: Click(Native.MOUSEEVENTF_MIDDLEUP); break;
        }
    }

    /// Clicks go out at once unless key actions are still queued (e.g. Enter waiting for a Hex
    /// paste): then behind them, so a click never lands before an earlier key.
    static void Click(uint flags)
    {
        if (Injector.Idle) Injector.Mouse(flags, 0, 0, 0);
        else Injector.Enqueue(delegate { Injector.Mouse(flags, 0, 0, 0); });
    }

    /// Press + release at once (View/Start on release, Guide double-tap).
    void Fire(PadAction a, Slot s, long now)
    {
        if (a.What == PadAction.Kind.Repeat) { var v = a.Vks; Injector.Enqueue(delegate { Injector.Tap(v); }); return; }
        if (a.What == PadAction.Kind.Hold) { var v = a.Vks; Injector.Enqueue(delegate { Injector.Tap(v); }); return; }
        if (a.What == PadAction.Kind.HexHold) return;          // a hold needs a held control
        Press(a, s, 0, now, cfg);
        Release(a, s, 0, now);
    }

    void Repeats(long now, PadConfig c)
    {
        long step = Math.Max(1, tps * c.RepeatMs / 1000);
        foreach (var s in slots)
        {
            if (!s.Present || s.Ignored) continue;
            for (int i = 0; i < N; i++)
            {
                var a = s.Active[i];
                if (a == null || a.What != PadAction.Kind.Repeat || now < s.RepeatAt[i]) continue;
                var v = a.Vks;
                if (Injector.Pending < 8) Injector.Enqueue(delegate { Injector.Tap(v); });   // skip while the queue is stalled
                s.RepeatAt[i] += step;
                if (s.RepeatAt[i] < now) s.RepeatAt[i] = now + step;
            }
        }
    }

    void ReleaseSlot(Slot s, long now)
    {
        for (int i = 0; i < N; i++)
        {
            var a = s.Active[i];
            s.Active[i] = null;
            s.Pending[i] = null;
            if (a != null) Release(a, s, i, now);
        }
        s.RsDir = 0;
        s.KbPending = 0;
        s.ViewDownAt = 0;
        if (qmOwner == s) CloseQuick();
    }

    void ReleaseAll()
    {
        long now = clock.ElapsedTicks;
        foreach (var s in slots) ReleaseSlot(s, now);
    }

    void ToggleEmu()
    {
        var c = cfg;
        string a = app;
        string shown = a.Length > 0 ? a : "This App";
        if (c.Never.Contains(a))
        {
            osd.Say("Pad Mouse Off Here", shown + " Is on the Never List", TrayArt.Paused, 2500);
            return;
        }
        bool auto = AutoOff(c, a), on;
        string sub;
        if (auto)
        {
            bool overridden = overrideApp != null && Same(overrideApp, a);
            if (enabledUser && overridden) { overrideApp = null; on = false; sub = shown + "  ·  Paused Again"; }
            else { enabledUser = true; overrideApp = a; on = true; sub = shown + "  ·  For Now"; }
        }
        else
        {
            enabledUser = !enabledUser;
            on = enabledUser;
            sub = Lg.PadCombo + (on ? " to Turn Off" : " to Turn On");
        }
        overrideOn = overrideApp != null;
        Log.Write("pad", "pad mouse " + (on ? "on" : "off") + (auto ? " (override in " + shown + ")" : ""));
        osd.Say(on ? "Pad Mouse On" : "Pad Mouse Off", sub, on ? TrayArt.Pad : TrayArt.Paused, 1800);
        if (c.Rumble)
        {
            long until = clock.ElapsedTicks + tps * (on ? 140 : 70) / 1000;
            foreach (var s in slots)
                if (s.Present && !s.Ignored) { XInput.Rumble(s.Index, on ? (ushort)26000 : (ushort)14000, on ? (ushort)26000 : (ushort)14000); s.RumbleOff = until; }
        }
        Publish();
    }

    void Publish()
    {
        bool any = false;
        string info = "";
        foreach (var s in slots)
            if (s.Present && !s.Ignored) { any = true; if (info.Length == 0) info = "pad " + (s.Index + 1) + (s.VidPid.Length > 0 ? " · " + s.VidPid : ""); }
        connected = any;
        padInfo = info;
        var ev = Changed;
        if (ev != null) ui(delegate { ev(); });
    }

    // ------------------------------------------------------------------ pointer + scroll
    void ReadScreens()
    {
        vx0 = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN);
        vy0 = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
        vw = Math.Max(1, Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN));
        vh = Math.Max(1, Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));
    }

    void Move(double mvx, double mvy, long now, double dt)
    {
        if (mvx == 0 && mvy == 0) return;
        if (cfg.FindPointer && (lastPadMove == 0 || now - lastPadMove > 10 * tps))
        {
            var cb = AppAction;
            if (cb != null) ui(delegate { cb(PadAction.Kind.FindPointer); });
        }
        lastPadMove = now;
        ReadScreens();                     // every move: a display change must never scale with stale sizes
        Native.POINT cp;
        if (!Native.GetCursorPos(out cp)) return;
        bool fresh = sentX == int.MinValue || now - lastMove > tps * 15 / 100;
        if (fresh) { posX = cp.X; posY = cp.Y; }
        else
        {
            // The real mouse moved too: add its motion instead of overwriting it, so both work together.
            if (Math.Abs(cp.X - sentX) > 1) posX += cp.X - sentX;
            if (Math.Abs(cp.Y - sentY) > 1) posY += cp.Y - sentY;
        }
        double dx = mvx * dt, dy = mvy * dt;
        posX = Math.Max(vx0, Math.Min(vx0 + vw - 1, posX + dx));
        posY = Math.Max(vy0, Math.Min(vy0 + vh - 1, posY + dy));
        lastMove = now;
        int nx = (int)Math.Floor(posX + 0.5), ny = (int)Math.Floor(posY + 0.5);
        if (nx == sentX && ny == sentY) return;
        sentX = nx;
        sentY = ny;
        Injector.Mouse(Native.MOUSEEVENTF_MOVE | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK,
                       ToAbsolute(nx, vx0, vw), ToAbsolute(ny, vy0, vh), 0);
    }

    /// Pixel -> 0..65535 so that Windows maps it back to exactly that pixel.
    public static int ToAbsolute(int px, int origin, int size)
    {
        double a = Math.Ceiling((px - origin) * 65536.0 / size);
        return (int)Math.Max(0, Math.Min(65535, a));
    }

    void Scroll(double sx, double sy, double dt, PadConfig c)
    {
        if (sy == 0) accY = 0; else accY += sy * dt;
        if (sx == 0) accX = 0; else accX += sx * dt;
        int chunk = c.SmoothScroll ? 24 : 120;               // smooth: ~quarter notches, not 250 tiny events a second
        if (Math.Abs(accY) >= chunk) { int d = c.SmoothScroll ? (int)accY : Math.Sign(accY) * 120; Injector.Mouse(Native.MOUSEEVENTF_WHEEL, 0, 0, d); accY -= d; }
        if (Math.Abs(accX) >= chunk) { int d = c.SmoothScroll ? (int)accX : Math.Sign(accX) * 120; Injector.Mouse(Native.MOUSEEVENTF_HWHEEL, 0, 0, d); accX -= d; }
    }

    // ------------------------------------------------------------------ on-screen keyboard
    void OpenKeyboard()
    {
        kbOpen = true;
        kbPetal = -1;
        kbMove = false;
        kbListening = false;
        caps = false;
        kbShift = false;
        echo = "";
        var o = Overlay;
        if (o != null) o.Target = View();
        ui(delegate { if (Overlay != null) Overlay.ShowAt(); });
    }

    void CloseKeyboard()
    {
        if (!kbOpen) return;
        kbOpen = false;
        kbMove = false;
        kbListening = false;
        ui(delegate { if (Overlay != null) Overlay.HideAnimated(); });
    }

    KbView View()
    {
        return new KbView { Numbers = kbShift, Caps = caps, Petal = kbPetal, Echo = echo,
                            Moving = kbMove, PosX = cfg.KbPosX, PosY = cfg.KbPosY, Size = cfg.KbSize, Listening = kbListening,
                            StreamX = cfg.KbStreamX, StreamY = cfg.KbStreamY, StreamSize = cfg.KbStreamSize,
                            Close = ControlFor(PadAction.Kind.Keyboard), Talk = ControlFor(PadAction.Kind.HexHold) };
    }

    /// Which pad control (outside the Guide layer) has this action: "LT", "RT" ... or "".
    string ControlFor(PadAction.Kind k)
    {
        var c = cfg;
        for (int i = 0; i < PadConfig.DefaultMap.GetLength(0); i++)
        {
            string key = PadConfig.DefaultMap[i, 0];
            if (key.StartsWith("guide")) continue;
            var a = c.For(key);
            if (a != null && a.What == k) return key.ToUpperInvariant();
        }
        return "";
    }

    void PushKb()
    {
        var o = Overlay;
        if (o != null) o.Target = View();    // the overlay animates towards it on its own 15 ms timer
    }

    void KbStick(double x, double y, long now, PadConfig c)
    {
        if (kbMove)
        {
            // move mode: the left stick drags the keyboard (outside a small deadzone)
            double ml = Math.Sqrt(x * x + y * y);
            if (ml < 0.18) return;
            double m = Math.Min(1, (ml - 0.18) / 0.82), speed = 1400 * m * m * UiScale.DpiAt(UiScale.Cursor);
            var o = Overlay;
            if (o != null) o.AddMove((float)(x / ml * speed * tickDt), (float)(-y / ml * speed * tickDt));
            return;
        }
        // petals: the stick points at a petal (none near the centre)
        int p = KbLayout.PetalPick(x, y);
        if (p != kbPetal) { kbPetal = p; PushKb(); }
    }
    /// Right stick left/right = text cursor, with repeat.
    void KbArrows(Slot s, double x, long now, PadConfig c)
    {
        int dir = x > 0.5 ? 1 : x < -0.5 ? -1 : 0;
        if (dir != s.RsDir)
        {
            s.RsDir = dir;
            if (dir != 0) { TapKey(dir > 0 ? VkRight : VkLeft); s.RsNext = now + tps * c.RepeatDelay / 1000; }
        }
        else if (dir != 0 && now >= s.RsNext)
        {
            TapKey(dir > 0 ? VkRight : VkLeft);
            s.RsNext = now + tps * c.RepeatMs / 1000;
        }
    }

    void KbPress(uint bit, Slot s, int i, long now, PadConfig c)
    {
        if (c.Debug) Log.Write("pad", "keyboard " + PadConfig.NameOf(bit));
        // Whatever opens the keyboard closes it, and the Hex control still talks (by default LT / RT).
        // Click a stick (L3 / R3): move mode on/off. While moving: LT / RT resize, A / B drop.
        if (kbMove)
        {
            var o = Overlay;
            if (bit == L3 || bit == R3 || bit == A || bit == B) { kbMove = false; PushKb(); }
            else if (bit == PadConfig.LT) { if (o != null) o.AddScale(1 / 1.12f); }
            else if (bit == PadConfig.RT) { if (o != null) o.AddScale(1.12f); }
            return;
        }
        if (bit == L3 || bit == R3) { kbMove = true; PushKb(); if (c.Debug) Log.Write("pad", "keyboard move mode"); return; }
        var mapped = c.For(PadConfig.Names[i]);
        if (mapped != null && mapped.What == PadAction.Kind.Keyboard) { CloseKeyboard(); return; }
        if (mapped != null && mapped.What == PadAction.Kind.HexHold) { s.Active[i] = hexAction; s.DownAt[i] = now; Press(hexAction, s, i, now, c); kbListening = true; PushKb(); return; }
        if (bit == A || bit == B || bit == X || bit == Y)
        {
            int face = bit == Y ? 0 : bit == B ? 1 : bit == A ? 2 : 3;
            if (kbPetal >= 0) { Type(KbLayout.PetalChar(kbPetal, face, kbShift, caps)); return; }
            if (bit == A) Space();
            else if (bit == X) { Backspace(); HoldBackspace(s, bit, now, c); }
            else if (bit == Y) { caps = !caps; PushKb(); }
            else CloseKeyboard();
            return;
        }
        switch (bit)
        {
            case LB: Backspace(); HoldBackspace(s, bit, now, c); break;
            case RB: Space(); break;
            case START:                        // (arrives on release)
                echo = "";
                Injector.Enqueue(delegate { HexPtt.BeforeTap(); Injector.Tap(VkEnter); });
                PushKb();
                break;
            case VIEW: kbShift = !kbShift; PushKb(); break;   // (arrives on release) numbers / symbols page
        }
    }

    /// Backspace keeps deleting while its button is held: after the usual repeat delay at the
    /// repeat rate, and twice as fast after a second (to clear a whole sentence quickly).
    void HoldBackspace(Slot s, uint bit, long now, PadConfig c)
    {
        s.KbHoldBit = bit;
        s.KbHoldAt = now;
        s.KbHoldNext = now + tps * c.RepeatDelay / 1000;
    }

    void KbHoldRepeat(Slot s, uint cur, long now, PadConfig c)
    {
        if (s.KbHoldBit == 0) return;
        if ((cur & s.KbHoldBit) == 0 || kbMove) { s.KbHoldBit = 0; return; }
        if (now < s.KbHoldNext) return;
        Backspace();
        int ms = now - s.KbHoldAt > tps * 1400 / 1000 ? Math.Max(20, c.RepeatMs / 2) : c.RepeatMs;
        s.KbHoldNext = now + tps * ms / 1000;
    }

    void Type(string ch)
    {
        if (string.IsNullOrEmpty(ch)) return;
        Injector.Enqueue(delegate { Injector.Text(ch); });
        echo = Tail(echo + ch);
        PushKb();
    }

    void Backspace()
    {
        TapKey(VkBack);
        if (echo.Length > 0) echo = echo.Substring(0, echo.Length - 1);
        PushKb();
    }

    void Space()
    {
        TapKey(VkSpace);
        echo = Tail(echo + " ");
        PushKb();
    }

    static string Tail(string s) { return s.Length > 48 ? s.Substring(s.Length - 48) : s; }   // the petal field fades long text out at the left

    static void TapKey(ushort[] vk) { Injector.Enqueue(delegate { Injector.Tap(vk); }); }

    // ------------------------------------------------------------------ display mode cycle
    void DisplayCycle()
    {
        uint topo = DisplayTopology.Current();
        // internal (1) -> extend (4) -> external (8) -> internal; clone (2) / unknown -> extend
        string arg, name;
        if (topo == 1) { arg = "/extend"; name = "Extend"; }
        else if (topo == 4) { arg = "/external"; name = "Second screen only"; }
        else if (topo == 8) { arg = "/internal"; name = "PC screen only"; }
        else { arg = "/extend"; name = "Extend"; }
        Log.Write("pad", "display mode " + topo + " -> " + arg);
        osd.Say("Display: " + name, "", TrayArt.Pad, 2500);
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "DisplaySwitch.exe"), arg) { UseShellExecute = false }); }
            catch (Exception ex) { Log.Write("pad", "DisplaySwitch failed: " + ex.Message); }
        });
    }
}

static class DisplayTopology
{
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, IntPtr pathArray, ref uint modes, IntPtr modeArray, out uint topology);
    const uint QDC_DATABASE_CURRENT = 4;

    /// DISPLAYCONFIG_TOPOLOGY_ID: 1 internal, 2 clone, 4 extend, 8 external; 0 if unknown.
    public static uint Current()
    {
        uint np, nm;
        if (GetDisplayConfigBufferSizes(QDC_DATABASE_CURRENT, out np, out nm) != 0) return 0;
        IntPtr p = Marshal.AllocHGlobal((int)Math.Max(1, np) * 72), m = Marshal.AllocHGlobal((int)Math.Max(1, nm) * 64);
        try
        {
            uint topo;
            return QueryDisplayConfig(QDC_DATABASE_CURRENT, ref np, p, ref nm, m, out topo) == 0 ? topo : 0;
        }
        finally { Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(m); }
    }
}
