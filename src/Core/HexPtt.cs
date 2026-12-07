// Octo - Hex push-to-talk shared by every input (mouse side button, gamepad).
// INJECTOR THREAD ONLY: every call here must run inside an Injector.Enqueue'd action.
// Two inputs holding at once (mouse + pad) count as one hold: Hex starts on the first press
// and stops on the last release.
// Hands-free (12-06, H9 #1): Hex's own hotkey keeps listening after a double tap. Through the CLI a
// double tap was just two short holds, both cancelled. Now a short tap followed within DoubleTapMs by
// a second short tap keeps the second dictation running after its release; the next press ends it
// (stop = paste, like a normal release) and that press's own release does nothing.
using System;

static class HexPtt
{
    static readonly ushort[] CtrlWin = { KeyCombo.VK_CONTROL, KeyCombo.VK_LWIN };

    public static Osd Osd;            // set once at startup, for Hex notices
    public static int CancelMs = 250; // a hold shorter than this cancels instead of pasting
    public static Action BeforeStart; // the Hex mic check on every press (StreamMic.PressCheck), may be null

    public static int DoubleTapMs = 400; // from the first tap's release to the second press

    // Seams for the self-test (never the live Hex there): the CLI, "is Hex up", the clock, notices.
    internal static Func<string, int, Hex.Reply> Run = Hex.Run;
    internal static Func<bool> Running = Hex.ObserveRunning;
    internal static Func<int> Clock = delegate { return Environment.TickCount; };
    internal static Action<string, string> Notice;   // title, sub; null = the Osd

    static int holders;
    static bool fallback, missing, stopPending;
    static int lastStop, startTick;
    static int lastTap;                 // when the last short tap was cancelled (0 = none pending)
    static bool secondTap;              // this hold began right after a short tap
    static bool handsFree;              // dictation keeps running with nothing held
    static bool endingPress;            // this press ended hands-free: its release does nothing

    /// true while a double tap keeps Hex listening (for the tray / hover card).
    public static bool HandsFree { get { return handsFree; } }

    public static void Start()
    {
        if (holders++ > 0) return;
        int now = Clock();
        startTick = now;
        if (handsFree)
        {
            // the press after a double tap ends it: paste now, ignore this press's release
            handsFree = false;
            endingPress = true;
            lastTap = 0;
            var s = Run("dictation stop --json", 3000);
            lastStop = Clock(); stopPending = true;
            Log.Write("hex", "hands-free ended (" + s.Ms + " ms, exit " + s.Exit + ")");
            return;
        }
        endingPress = false;
        secondTap = lastTap != 0 && unchecked(now - lastTap) <= DoubleTapMs;
        lastTap = 0;
        if (fallback) { Injector.Up(CtrlWin); fallback = false; }   // never leave a stale hold down
        missing = false;
        if (!Running())
        {
            Log.Write("hex", "start: Hex process not running");
            Unavailable(true);
            return;
        }
        var check = BeforeStart;
        if (check != null)
        {
            try { check(); }
            catch (Exception ex) { Fault.Note("hex mic press check", ex); }   // never costs the dictation
        }
        // the hold counts from here: the mic check's wait (up to 700 ms) made quick taps paste and
        // broke the double tap (review 12-06)
        startTick = Clock();
        var r = Run("dictation start --json", 3000);
        if (r.Exit == 0)
        {
            if (r.Version != Hex.KnownReplyVersion) Log.Write("hex", "note: reply version " + r.Version + " (expected " + Hex.KnownReplyVersion + ")");
            Log.Write("hex", "start (" + r.Ms + " ms)");
        }
        else if (r.Exit == Hex.ExitNotRunning || r.Exit == -1)
        {
            Log.Write("hex", "start: Hex not available (exit " + r.Exit + ": " + r.Out + ")");
            Unavailable(r.Exit == Hex.ExitNotRunning || !Hex.ObserveRunning());
        }
        else if (r.Exit == 1 || r.Exit == 2)
        {
            // Hex refused, or the CLI no longer understands us: use Hex's own hotkey instead.
            fallback = true;
            Injector.Down(CtrlWin);
            Log.Write("hex", "start refused (exit " + r.Exit + ", " + r.Ms + " ms): " + r.Out + " -> holding Ctrl+Win instead");
        }
        else
        {
            // Timeout/crash of the CLI: the request may still have reached Hex. Treat it as
            // started, so the release sends stop/cancel and nothing keeps recording.
            Log.Write("hex", "start uncertain (exit " + r.Exit + ", " + r.Ms + " ms): " + r.Out);
        }
    }

    static void Unavailable(bool launch)
    {
        // This hold belongs to startup. Its release must never stop a recording in the new process.
        missing = true;
        bool starting = launch && Hex.TryLaunch();
        if (Osd == null) return;
        string title, sub;
        UnavailableNotice(starting, out title, out sub);
        Osd.Say(title, sub, starting ? TrayArt.Dictation : TrayArt.Paused, starting ? 1800 : 3000);
    }

    static void Say(string title, string sub)
    {
        if (Notice != null) { Notice(title, sub); return; }
        if (Osd != null) Osd.Say(title, sub, TrayArt.Dictation, 1600);
    }

    internal static void UnavailableNotice(bool starting, out string title, out string sub)
    {
        title = starting ? "Starting Hex" : "Hex Not Running";
        sub = starting ? "" : "Start Hex First";
    }

    public static void Stop(uint heldMs)
    {
        if (holders == 0) return;
        if (--holders > 0) return;
        if (endingPress) { endingPress = false; return; }
        if (missing) { missing = false; return; }
        if (fallback) { Injector.Up(CtrlWin); fallback = false; return; }   // Hex's own hotkey does double taps itself
        int now = Clock();
        // Mouse + pad holding together: the whole hold counts, not just the last button released.
        heldMs = Math.Max(heldMs, (uint)Math.Max(0, unchecked(now - startTick)));
        bool cancel = heldMs < CancelMs;
        if (cancel && secondTap)
        {
            // second short tap: keep listening with nothing held
            secondTap = false;
            handsFree = true;
            Log.Write("hex", "hands-free (double tap; the next press stops)");
            Say("Hands-Free", "Press Again to Stop");
            return;
        }
        secondTap = false;
        var r = Run(cancel ? "dictation cancel --json" : "dictation stop --json", 3000);
        if (cancel) lastTap = now == 0 ? 1 : now;
        else { lastStop = Clock(); stopPending = true; }
        Log.Write("hex", (cancel ? "cancel (tap " + heldMs + " ms)" : "stop after " + heldMs + " ms") + " (" + r.Ms + " ms, exit " + r.Exit + ")");
    }

    /// Ends hands-free dictation if it is on (stop = paste, as the next press would). Exit, swap-in and
    /// Pause Side Buttons call it: nothing else would end it, and a new Octo knows nothing of it.
    public static void EndHandsFree()
    {
        if (!handsFree) return;
        handsFree = false;
        lastTap = 0;
        var s = Run("dictation stop --json", 3000);
        lastStop = Clock(); stopPending = true;
        Log.Write("hex", "hands-free ended by Octo (" + s.Ms + " ms, exit " + s.Exit + ")");
    }

    /// Call before tapping a key (e.g. Enter = send): never let it land before Hex has pasted.
    public static void BeforeTap()
    {
        if (stopPending && unchecked(Clock() - lastStop) < 8000) Hex.WaitIdle(3000);
        stopPending = false;
    }

    /// Self-test only: back to the state Octo starts in.
    internal static void ResetForTest()
    {
        holders = 0; fallback = missing = stopPending = handsFree = endingPress = secondTap = false;
        lastStop = startTick = lastTap = 0;
    }
}
