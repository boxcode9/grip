// Octo - puts the mic and speakers back after a Rubylight stream.
// Rubylight switches Windows' default mic and speakers to its Steam Streaming devices for a stream
// and restores the old ones afterwards, but only if those still exist: a device that was disabled or
// removed meanwhile (2026-12-03: Voicemod's mic) leaves the stream devices on for good, so Hex and
// every other app hear nothing.
// Rubylight writes session-history.json when a session ends (mtime = that session's ended_unix_ms)
// and sunshine_state.json when one starts (mtime = its started_unix_ms). A few seconds after a
// session ends, if no new one has started since, any default still on a Steam Streaming device moves
// to [general] after_stream_mic (speakers: to a role that is not on the stream device).
//
// Hex follows the stream too ([general] hex_follows_stream, see HexMic.cs). A stream start is seen
// as a write to sunshine_state.json (2026-12-05: written 08:44:25.385, 9 ms after that session's
// started_unix_ms) or to microphone-recovery.json, which Rubylight rewrites when it takes or gives
// back Windows' default mic (its log: mic taken 08:44:25.720; given back 08:54:23.835 = that file's
// write time). The second file also catches the client's mic coming on later in a session. Two
// seconds after either, and once when Octo starts, the audio thread looks at what is true right then
// (is a session live, is Windows on the stream mic, what does Hex use) and only then touches Hex.
// Hex is put back in the after-stream check. Both run as jobs on the one audio thread, so they never
// overlap: a stream that ends inside the two seconds is no longer live when the start job looks, and
// a start job that was already switching is always followed by the end job, which finds Hex on the
// stream mic and puts it back.
// A coalesced 15-second poll retries unavailable Hex/devices/CLI calls and missed file notifications,
// but only while something is unfinished (HexMic.Reconcile, poll): an idle PC never starts hex.com.
// Unknown session state does not restore; HexMic rechecks ownership and session guards before writes.
// Hex jobs run on their own thread, never on the audio thread: one call can hang for 3 s, and a pad
// mute must not wait behind it.
using System;
using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;

sealed class StreamMic : IDisposable
{
    public const string ConfigDir = @"C:\ProgramData\Butterpollo\config";
    public const string HistoryFile = "session-history.json";
    public const string StateFile = "sunshine_state.json";
    public const string MicFile = "microphone-recovery.json"; // rewritten when Rubylight takes or returns the default mic
    public const string SessionFile = "session.json";         // there only while a session runs
    public const string StreamTag = "Steam Streaming";      // Rubylight's virtual mic and speakers
    const int SettleMs = 5000;                                // let Rubylight's own restore go first
    const long FreshMs = 120000;                              // a session must have ended this recently
    const int FollowSettleMs = 2000;                          // Rubylight takes the default mic ~0.35 s after a start
    // session.json is a heartbeat (Rubylight rewrites it about once a minute while a session runs);
    // one left behind by a crash or a power cut is not a live session
    const long SessionFreshMs = 180000;
    // sunshine_state.json is also written when Rubylight starts (12-06 08:34:26, after a stream cut off
    // by a power loss at 01:43) and for pairings/settings: a write after the last session ended means
    // "a stream is starting" only this long, after that session.json or an open history entry says it.
    const long StartWindowMs = 60000;
    public const int PressWaitMs = 700;                       // a dictation press waits this long at most (E1)

    readonly FileSystemWatcher fsw, fswStart;
    readonly System.Windows.Forms.Timer settle = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer follow = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer retry = new System.Windows.Forms.Timer();
    volatile bool disposed;
    int hexQueued;
    bool atStartup = true;                                    // the first Hex check after Octo started (UI thread)
    readonly Func<string> homeMic;                            // after_stream_mic, "" = off
    readonly Action<Action> runAudio;                         // queue onto the audio thread
    readonly Action<string, bool> report;                     // message, ok
    readonly Func<bool> hexFollows;                           // hex_follows_stream
    readonly HexMic.Io hex;                                   // the real Hex; its notices go to hexReport
    readonly System.Collections.Concurrent.BlockingCollection<Action> hexQ = new System.Collections.Concurrent.BlockingCollection<Action>();

    public StreamMic(ISynchronizeInvoke ui, Func<string> homeMic, Func<bool> hexFollows, Action<Action> runAudio,
                     Action<string, bool> report, Action<string, bool> hexReport)
    {
        this.homeMic = homeMic;
        this.hexFollows = hexFollows;
        this.runAudio = runAudio;
        this.report = report;
        hex = HexMic.Real(hexReport);
        hex.CanFollow = delegate { return !disposed && hexFollows() && WhyNotLive() == null; };
        hex.CanRestore = delegate { return !disposed && hexFollows() && WhyNot(false) == null && WhyNotLive() == "no stream is live"; };
        hex.CanLeave = delegate { return !disposed; };
        var t = new System.Threading.Thread(delegate()
        {
            foreach (Action a in hexQ.GetConsumingEnumerable())
            {
                try { a(); }
                catch (Exception ex) { Log.Write("stream", "Hex mic job failed: " + ex.Message); }
            }
        });
        t.IsBackground = true;
        t.Name = "hex-mic";
        t.SetApartmentState(System.Threading.ApartmentState.MTA);  // AudioCtl's COM calls (DefaultMicNames)
        t.Start();
        settle.Interval = SettleMs;
        settle.Tick += delegate { settle.Stop(); Check(); };
        follow.Interval = FollowSettleMs;
        follow.Tick += delegate { follow.Stop(); bool first = atStartup; atStartup = false; HexCheck(first ? "Octo start" : "stream file", false); };
        // Lost events and late Hex/device readiness get another coalesced job (quiet when idle).
        retry.Interval = 15000;
        retry.Tick += delegate { HexCheck("poll", true); };
        if (!Directory.Exists(ConfigDir)) { Log.Write("stream", "Rubylight config not found; after-stream check off"); return; }
        try
        {
            fsw = new FileSystemWatcher(ConfigDir, HistoryFile);
            fsw.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
            fsw.SynchronizingObject = ui;
            FileSystemEventHandler kick = delegate { settle.Stop(); settle.Start(); };
            fsw.Changed += kick;
            fsw.Created += kick;
            fsw.Renamed += delegate { settle.Stop(); settle.Start(); };
            fsw.EnableRaisingEvents = true;
            Log.Write("stream", "watching Rubylight sessions for the after-stream check");
        }
        catch (Exception ex) { Log.Write("stream", "can't watch Rubylight sessions: " + ex.Message); }
        try
        {
            fswStart = new FileSystemWatcher(ConfigDir, "*.json");
            fswStart.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
            fswStart.SynchronizingObject = ui;
            FileSystemEventHandler seen = delegate(object s, FileSystemEventArgs e) { if (IsStartFile(e.Name)) { follow.Stop(); follow.Start(); } };
            fswStart.Changed += seen;
            fswStart.Created += seen;
            fswStart.Renamed += delegate(object s, RenamedEventArgs e) { seen(s, e); };
            fswStart.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Write("stream", "can't watch Rubylight for stream starts: " + ex.Message); }
        follow.Start();                                       // Octo may have started in the middle of a stream
        retry.Start();
    }

    /// true for the two files whose writes mean "look at Hex's mic now" (see the top of this file).
    public static bool IsStartFile(string name)
    {
        return string.Equals(name, StateFile, StringComparison.OrdinalIgnoreCase) || string.Equals(name, MicFile, StringComparison.OrdinalIgnoreCase);
    }

    void Check()
    {
        if (disposed) return;
        string mic = homeMic();
        if (mic.Length == 0 && !hexFollows()) return;         // after_stream_mic = none, and Hex is left alone
        runAudio(delegate
        {
            // Decided on the audio thread right before acting, so a stream that started meanwhile wins.
            if (disposed) return;
            string why = WhyNot(true);
            if (why != null) { Log.Write("stream", "after-stream check skipped: " + why); return; }
            if (mic.Length > 0)
            {
                string done = Run(mic);
                if (done == null) report(AudioCtl.LastError ?? "See Log", false);
                else if (done.Length > 0) report(done, true);
            }
            // Hex goes back whatever the defaults needed: "already back" and a failed move included
            // (after the device move, on the Hex thread)
            if (hexFollows()) RunHex(delegate { HexMic.Restore(hex, hexFollows(), StreamTag, mic, false, "stream end"); });
        });
    }

    void RunHex(Action a)
    {
        if (disposed) return;
        try { hexQ.Add(a); }
        catch (InvalidOperationException) { }                // disposed meanwhile
    }

    /// hex_follows_stream was just turned off: a stream mic Octo picked for Hex goes back now, live
    /// session or not (else Hex would stay on it for good: nothing looks after it any more).
    public void ReleaseHex()
    {
        string mic = homeMic();
        RunHex(delegate { HexMic.Restore(hex, StreamTag, mic, false, "option turned off", hex.CanLeave); });
    }

    // Two seconds after a stream-start file was written, after Octo started, and on the poll.
    void HexCheck(string when, bool poll)
    {
        if (disposed || !hexFollows()) return;
        // the poll can't start anything without a live session: no state, no fresh session file =
        // nothing to look at (no history read, no hex.com)
        if (poll && !StateKept() && !SessionOpen()) return;
        if (System.Threading.Interlocked.CompareExchange(ref hexQueued, 1, 0) != 0) return;
        RunHex(delegate
        {
            // cleared first: a trigger that comes while this job runs queues the next one
            System.Threading.Interlocked.Exchange(ref hexQueued, 0);
            if (disposed || !hexFollows()) return;
            string unsure;
            bool? live = LiveState(out unsure);
            // never silent: on 12-06 an unknown state skipped every check without a line in log.txt
            if (live == null) { hex.Log("Hex mic, " + when + ": skipped: stream state unknown (" + unsure + ")"); return; }
            HexMic.Reconcile(hex, hexFollows(), live, homeMic(), when, poll);
        });
    }

    /// true = a stream is live, false = surely not, null = can't tell (unsure says why). Hex thread.
    static bool? LiveState(out string unsure)
    {
        unsure = null;
        string notLive = WhyNotLive();
        if (notLive == null) return true;
        if (notLive != "no stream is live") { unsure = notLive; return null; }
        string why = WhyNot(false);
        if (why == null) return false;
        unsure = why;
        return null;
    }

    /// E1: on every dictation press (injector thread), before Hex starts listening. Cheap facts first
    /// (no hex.com); only when they say Hex is probably on the wrong mic does the full check run. It
    /// runs on the Hex thread (one job at a time, COM-ready) and the press waits PressWaitMs at most.
    bool pressSettled;          // hex thread: this stream's press check found nothing to do

    public void PressCheck()
    {
        if (disposed || !hexFollows()) return;
        var done = new System.Threading.ManualResetEvent(false);
        RunHex(delegate
        {
            try
            {
                if (disposed || !hexFollows()) return;
                string unsure;
                bool? live = LiveState(out unsure);
                if (live != true) pressSettled = false;
                string[] d = live == true ? hex.DefaultMics() : null;
                bool onStream = d != null && HexMic.AnyHas(d, StreamTag);
                string rec = hex.Recall();
                // a full check that left nothing to remember (Hex follows Windows, is already on the
                // stream mic, or is on a mic it doesn't list) is not asked again on every press of the
                // same stream (review 12-06: hex.com on each press)
                if (live == true && rec.Length == 0 && pressSettled) return;
                if (HexMic.PressNeedsCheck(live, onStream, rec))
                {
                    HexMic.Reconcile(hex, true, live, homeMic(), "dictation press", false);
                    pressSettled = live == true && hex.Recall().Length == 0;
                }
            }
            finally { done.Set(); }
        });
        if (done.WaitOne(PressWaitMs)) done.Dispose();
        else Log.Write("stream", "Hex mic, dictation press: check still running; dictating anyway");
    }

    bool StateKept() { return hex.Recall().Length > 0; }

    /// session.json is there and fresh (see SessionFreshMs).
    public static bool SessionOpen()
    {
        try
        {
            string p = Path.Combine(ConfigDir, SessionFile);
            if (!File.Exists(p)) return false;
            return SessionFresh(Ms(File.GetLastWriteTimeUtc(p)), Ms(DateTime.UtcNow));
        }
        catch (Exception) { return false; }
    }

    internal static bool SessionFresh(long writeMs, long nowMs) { return nowMs - writeMs <= SessionFreshMs; }

    /// Moves anything still on the stream devices (audio thread). Also used by Octo.exe --after-stream.
    public static string Run(string mic)
    {
        string done = AudioCtl.LeaveStreamDevices(StreamTag, mic);
        if (done == null) Log.Write("stream", "after-stream check failed: " + AudioCtl.LastError);
        else Log.Write("stream", "after-stream check: " + (done.Length == 0 ? "defaults already back" : done));
        return done;
    }

    /// null if moving the devices is safe now, else why not. requireFresh: a session must also have
    /// ended within the last two minutes (the automatic check; --after-stream passes false).
    public static string WhyNot(bool requireFresh)
    {
        if (SessionOpen()) return "a session is still open";
        string json = Read(Path.Combine(ConfigDir, HistoryFile));
        if (json == null) return "can't read the session history";
        long end = NewestEnd(json);
        if (end == long.MaxValue) return "a session is still open";
        long now = Ms(DateTime.UtcNow);
        if (requireFresh && !(end >= 0 && now - end >= -5000 && now - end <= FreshMs)) return "no session just ended";
        long started = -1;
        try
        {
            string state = Path.Combine(ConfigDir, StateFile);
            if (File.Exists(state)) started = Ms(File.GetLastWriteTimeUtc(state));
        }
        catch (Exception) { return "can't read the stream state"; }
        if (StartLooksLive(end, started, now)) return "a stream is live (started after the last one ended)";
        return null;
    }

    /// null if a Rubylight session is live right now, else why not. Live = a fresh session.json
    /// (Rubylight keeps it, and rewrites it about once a minute, only while a session runs: seen during
    /// the 08:44-08:54 session on 2026-12-05, gone right after), or an open entry in the history.
    /// Not sunshine_state.json's write time: that file also changes for pairings and settings.
    public static string WhyNotLive()
    {
        try
        {
            if (SessionOpen()) return null;
            string history = Path.Combine(ConfigDir, HistoryFile);
            if (!File.Exists(history)) return "no stream is live";
            string json = Read(history);
            if (json == null) return "can't read the session history";
            long end = NewestEnd(json);
            if (end == -1 && json.Trim() != "[]") return "can't determine the session history";
            return LiveNow(end, -1) ? null : "no stream is live";
        }
        catch (Exception ex) { return "can't read the stream state (" + ex.Message + ")"; }
    }

    /// true if a session is open in the history, or the state file was written (= a session started)
    /// after the newest one ended. Unlike StartedSince, an empty history counts: the first stream ever.
    public static bool LiveNow(long newestEndMs, long stateWriteMs)
    {
        return newestEndMs == long.MaxValue || (stateWriteMs >= 0 && stateWriteMs > newestEndMs);
    }

    /// Newest ended_unix_ms in Rubylight's history; -1 if none, long.MaxValue if an entry is still open.
    public static long NewestEnd(string json)
    {
        long newest = -1;
        foreach (Match m in Regex.Matches(json, "\"ended_unix_ms\"\\s*:\\s*(null|\\d+)"))
        {
            if (m.Groups[1].Value == "null") return long.MaxValue;
            long v;
            if (long.TryParse(m.Groups[1].Value, out v) && v > newest) newest = v;
        }
        return newest;
    }

    /// true if the state file was written after the newest session ended, and recently (StartWindowMs).
    public static bool StartLooksLive(long newestEndMs, long stateWriteMs, long nowMs)
    {
        return StartedSince(newestEndMs, stateWriteMs) && nowMs - stateWriteMs <= StartWindowMs;
    }

    /// true if Rubylight's state file was written (= a session started) after the newest session ended.
    public static bool StartedSince(long newestEndMs, long stateWriteMs)
    {
        return newestEndMs >= 0 && stateWriteMs > newestEndMs;
    }

    static long Ms(DateTime utc)
    {
        return (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
    }

    static string Read(string path)
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs)) return r.ReadToEnd();
            }
            catch (IOException) { System.Threading.Thread.Sleep(100); }
            catch (Exception ex) { Log.Write("stream", "can't read session history: " + ex.Message); return null; }
        }
        return null;
    }

    public void Dispose()
    {
        disposed = true;
        hexQ.CompleteAdding();
        retry.Stop();
        retry.Dispose();
        settle.Stop();
        settle.Dispose();
        follow.Stop();
        follow.Dispose();
        if (fsw != null) { fsw.EnableRaisingEvents = false; fsw.Dispose(); }
        if (fswStart != null) { fswStart.EnableRaisingEvents = false; fswStart.Dispose(); }
    }
}
