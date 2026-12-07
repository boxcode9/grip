// Octo - keep the PC (and screen) awake. Replaces PowerToys Awake's tray icon; needs nothing from it.
// Three holds, so one failing alone cannot let the PC sleep (12-05: H9 saw the screen go off with the
// switch on and PowerToys Awake off):
//   1. a power request owned by the PROCESS (PowerCreateRequest: display + system). It does not depend
//      on which thread asked, and "powercfg /requests" names Octo with the reason below.
//   2. the UI thread's continuous execution state, as before.
//   3. a heartbeat every 30 s that resets Windows' idle timers (works from any thread), in case the
//      first two were dropped by something else in the process.
// 12-08: the holds stop Windows sleeping, but not a script that shuts the PC down after an hour without
// input (H9's AutoShutdown-IdleCheck, which only knew PowerToys Awake). So the resident app also publishes
// its hold as HKCU\Software\Octo "KeepAwake" (DWORD 1 = held, 0 = not) for such scripts. A reader must
// also check that Octo.exe is running: a crash leaves the last value behind.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

static class Awake
{
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct REASON_CONTEXT
    {
        public uint Version, Flags;
        [MarshalAs(UnmanagedType.LPWStr)] public string Reason;
        public IntPtr pad1, pad2, pad3;      // the union's larger (unused) member
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT ctx);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool PowerSetRequest(IntPtr h, int type);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool PowerClearRequest(IntPtr h, int type);
    const int DisplayRequired = 0, SystemRequired = 1;
    internal const int BeatMs = 30000;
    public const string StateValue = "KeepAwake";

    /// Only the resident app publishes (the self-test and --settings never touch the live value).
    internal static bool Publish;
    internal static string StateKey = @"Software\Octo";
    static int shown = -1;

    static readonly object gate = new object();
    static bool user, couch, applied;
    static IntPtr request = IntPtr.Zero;
    static bool requestTried, displayHeld, systemHeld;
    static Timer beat;
    static int beats;

    /// The tray switch / quick menu (saved in the ini).
    public static bool User { get { return user; } }
    public static bool On { get { return user || couch; } }

    public static void SetUser(bool on) { user = on; Apply(); }
    public static void SetCouch(bool on) { couch = on; Apply(); }

    /// Selftest / log: which holds are in place now.
    internal static bool RequestHeld { get { lock (gate) return displayHeld && systemHeld; } }
    internal static int Beats { get { return beats; } }

    /// On exit: release every hold and publish 0, so nothing reads a stale "on".
    public static void Exit() { user = false; couch = false; Apply(); }

    /// Selftest: publish to another key from a clean slate.
    internal static void UseStateKey(string key) { lock (gate) { StateKey = key; shown = -1; } }

    static void Apply()
    {
        bool on = On;
        PublishState(on);              // also at start-up, when nothing else changes: clears a crashed run's 1
        if (on == applied) return;
        applied = on;
        string how;
        lock (gate)
        {
            Request(on);
            how = displayHeld && systemHeld ? "power request held" : on ? "power request FAILED, execution state only" : "power request released";
        }
        try { SetThreadExecutionState(on ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED : ES_CONTINUOUS); } catch (Exception fx) { Fault.Note("keep awake", fx); }
        Heartbeat(on);
        Log.Write("awake", on ? "keeping the PC awake" + (couch ? " (couch mode)" : "") + " - " + how : "normal sleep allowed again - " + how);
    }

    static void PublishState(bool on)
    {
        if (!Publish) return;
        lock (gate)
        {
            int v = on ? 1 : 0;
            if (v == shown) return;
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(StateKey)) k.SetValue(StateValue, v, RegistryValueKind.DWord);
                shown = v;
            }
            catch (Exception fx) { Fault.Note("keep awake state", fx); }
        }
    }

    // gate held
    static void Request(bool on)
    {
        try
        {
            if (on && request == IntPtr.Zero && !requestTried)
            {
                requestTried = true;
                var ctx = new REASON_CONTEXT { Version = 0, Flags = 1 /*POWER_REQUEST_CONTEXT_SIMPLE_STRING*/, Reason = "Grip: Keep Awake is on" };
                IntPtr h = PowerCreateRequest(ref ctx);
                if (h != IntPtr.Zero && h != new IntPtr(-1)) request = h;
            }
            if (request == IntPtr.Zero) { displayHeld = systemHeld = false; return; }
            if (on)
            {
                if (!displayHeld) displayHeld = PowerSetRequest(request, DisplayRequired);
                if (!systemHeld) systemHeld = PowerSetRequest(request, SystemRequired);
            }
            else
            {
                if (displayHeld) { PowerClearRequest(request, DisplayRequired); displayHeld = false; }
                if (systemHeld) { PowerClearRequest(request, SystemRequired); systemHeld = false; }
            }
        }
        catch (Exception) { displayHeld = systemHeld = false; }       // an old Windows without the API: holds 2 and 3 remain
    }

    static void Heartbeat(bool on)
    {
        lock (gate)
        {
            if (on && beat == null) beat = new Timer(Beat, null, BeatMs, BeatMs);
            else if (!on && beat != null) { beat.Dispose(); beat = null; }
        }
    }

    static void Beat(object state)
    {
        if (!applied) return;
        try { SetThreadExecutionState(ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED); } catch (Exception fx) { Fault.Note("keep awake nudge", fx); }     // not continuous: only resets the idle timers
        Interlocked.Increment(ref beats);
    }
}
