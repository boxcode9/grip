// Octo - synthetic Hex microphone checks. Never calls the live CLI or Windows audio.
using System;
using System.Collections.Generic;

static partial class SelfTest
{
    sealed class MicFake
    {
        public const string Desk = "Microphone (Fixture Desk)", Stream = "Microphone (Steam Streaming Fixture)";
        public string Now = Desk, Saved = "", Error;
        public bool NoReadback, Running = true;
        public int Sets, Gets;
        public readonly HexMic.Io Io = new HexMic.Io();
        public MicFake()
        {
            Io.DefaultMics = delegate { return new[] { Stream }; };
            Io.Running = delegate { return Running; };
            Io.Get = delegate { Gets++; return NoReadback && Sets > 0 ? null : Now; };
            Io.Devices = delegate { return new[] { Desk, Stream, "User choice" }; };
            Io.Set = delegate(string s) { Sets++; if (Error == null) Now = s; return Error; };
            Io.Recall = delegate { return Saved; };
            Io.Remember = delegate(string s) { Saved = s; };
            Io.Log = delegate { };
        }
        public bool Follow() { return HexMic.Follow(Io, true, "Steam Streaming", "fixture"); }
        public bool Restore() { return HexMic.Restore(Io, true, "Steam Streaming", "", false, "fixture"); }
    }

    static partial void ChecksHexMic()
    {
        var f = new MicFake();
        Check("hex mic: pinned selection follows stream", f.Follow() && f.Now == MicFake.Stream && f.Saved.Length > 0, null);
        Check("hex mic: restores prior selection", f.Restore() && f.Now == MicFake.Desk && f.Saved == "", null);
        f = new MicFake(); f.Now = MicFake.Stream;
        Check("hex mic: mid-stream, a stream mic Octo didn't pick is left alone", !HexMic.Restore(f.Io, "Steam Streaming", "", false, "fixture", f.Io.CanLeave) && f.Sets == 0, null);
        Check("hex mic: after the stream, a stream mic Octo didn't pick goes back too (Windows default)", f.Restore() && f.Now == HexMic.SystemDefault && f.Saved == "", f.Now);
        f = new MicFake(); f.Follow(); f.Now = "Microphone (Steam Streaming User Choice)";
        Check("hex mic: after the stream, another stream mic goes back to the mic from before", f.Restore() && f.Now == MicFake.Desk && f.Saved == "", f.Now);
        f = new MicFake(); f.Follow(); f.Now = "User choice";
        Check("hex mic: repeat start preserves manual override", !f.Follow() && f.Sets == 1, null);
        f = new MicFake(); f.Follow(); f.Now = MicFake.Desk;
        Check("hex mic: choosing original mic manually also wins", !f.Follow() && f.Sets == 1, null);
        f = new MicFake(); f.NoReadback = true;
        Check("hex mic: missing readback is not success", !f.Follow() && f.Saved.Length > 0, null);
        f = new MicFake(); f.Follow(); f.Io.Get = delegate { return f.Sets >= 2 ? null : f.Now; };
        Check("hex mic: failed restore readback retains recovery", !f.Restore() && f.Sets == 2 && f.Saved.Length > 0, null);
        f = new MicFake(); f.Follow(); f.Io.Devices = delegate { return null; };
        Check("hex mic: unavailable devices do not discard original", !f.Restore() && f.Now == MicFake.Stream && f.Saved.Length > 0, null);
        f = new MicFake(); f.Io.Remember = delegate { };
        Check("hex mic: failed persistence prevents switch", !f.Follow() && f.Sets == 0, null);
        f = new MicFake(); f.Io.Devices = delegate { f.Now = "User choice"; return new[] { MicFake.Desk, MicFake.Stream }; };
        Check("hex mic: prewrite compare preserves concurrent choice", !f.Follow() && f.Sets == 0, null);
        f = new MicFake(); f.Follow(); f.Io.Devices = delegate { f.Now = "User choice"; return new[] { MicFake.Desk, MicFake.Stream }; };
        Check("hex mic: restore compares again just before write", !f.Restore() && f.Sets == 1, null);
        f = new MicFake(); f.Error = "timeout";
        Check("hex mic: failed start retains recovery", !f.Follow() && f.Saved.Length > 0, null);
        f.Error = null;
        Check("hex mic: failed start retries without replacing original", f.Follow() && f.Restore() && f.Now == MicFake.Desk, null);
        f = new MicFake(); f.Follow(); f.Now = "User choice"; f.Follow(); f.Now = MicFake.Stream;
        Check("hex mic: observed user override relinquishes ownership mid-stream", !HexMic.Restore(f.Io, "Steam Streaming", "", false, "fixture", f.Io.CanLeave) && f.Sets == 1, null);
        Check("hex mic: a stream mic picked by hand during the stream still goes back after it", f.Restore() && f.Now == MicFake.Desk && f.Saved == "", f.Now);
        f = new MicFake(); f.NoReadback = true; f.Follow(); f.NoReadback = false; f.Follow(); f.Now = MicFake.Desk;
        Check("hex mic: later confirmation prevents overwriting original choice", !f.Follow() && f.Sets == 1, null);
        f = new MicFake(); f.Now = "unlisted synthetic setting";
        Check("hex mic: only listed device names enter state", !f.Follow() && f.Saved == "" && f.Sets == 0, null);
        Check("hex mic: on by default (H9 asked for it to happen by itself)", Ini.Parse(DefaultIni.Text).GetBool("general", "hex_follows_stream", false), null);
        string scratch = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "octo-hex-mic-" + Guid.NewGuid().ToString("N"));
        try
        {
            f = new MicFake(); f.Follow();
            HexMic.WriteState(scratch, f.Saved);
            Check("hex mic: ownership record survives restart", HexMic.ReadState(scratch) == f.Saved, null);
            var restarted = new MicFake(); restarted.Now = MicFake.Stream; restarted.Saved = HexMic.ReadState(scratch);
            Check("hex mic: restarted owner restores exact original", restarted.Restore() && restarted.Now == MicFake.Desk, null);
            string yielded = f.Saved.Replace("\nowned\n", "\nyielded\n");
            HexMic.WriteState(scratch, yielded);
            Check("hex mic: atomic phase update remains readable", HexMic.ReadState(scratch) == yielded, null);
            using (var locked = new System.IO.FileStream(scratch, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
                HexMic.WriteState(scratch, f.Saved);
            Check("hex mic: failed phase update preserves prior record", HexMic.ReadState(scratch) == yielded, null);
            HexMic.WriteState(scratch, "");
            Check("hex mic: successful recovery removes state", !System.IO.File.Exists(scratch), null);
        }
        finally { if (System.IO.File.Exists(scratch)) System.IO.File.Delete(scratch); }
        f = new MicFake(); f.Io.CanFollow = delegate { return false; };
        Check("hex mic: ended session cancels queued follow", !f.Follow() && f.Sets == 0, null);
        f = new MicFake(); f.Follow(); f.Io.CanRestore = delegate { return false; };
        Check("hex mic: new session cancels queued restore", !f.Restore() && f.Sets == 1 && f.Saved.Length > 0, null);
        f = new MicFake(); f.Io.Devices = delegate { throw new InvalidOperationException("synthetic failure"); };
        bool threw = false;
        try { f.Follow(); } catch { threw = true; }
        Check("hex mic: adapter failure is contained for retry", !threw && f.Sets == 0, null);
        f = new MicFake();
        var firstSet = new System.Threading.ManualResetEvent(false);
        var releaseSet = new System.Threading.ManualResetEvent(false);
        f.Io.Set = delegate(string value) { System.Threading.Interlocked.Increment(ref f.Sets); firstSet.Set(); releaseSet.WaitOne(2000); f.Now = value; return null; };
        var a = new System.Threading.Thread(delegate() { f.Follow(); });
        var b = new System.Threading.Thread(delegate() { f.Follow(); });
        a.Start(); firstSet.WaitOne(2000); b.Start(); System.Threading.Thread.Sleep(100); releaseSet.Set();
        a.Join(); b.Join(); firstSet.Dispose(); releaseSet.Dispose();
        Check("hex mic: concurrent start jobs serialize to one switch", f.Sets == 1 && f.Now == MicFake.Stream, null);
        f = new MicFake(); f.Running = false;
        HexMic.Reconcile(f.Io, true, true, "", "poll"); f.Running = true;
        HexMic.Reconcile(f.Io, true, true, "", "poll");
        Check("hex mic: periodic retry follows late Hex startup", f.Now == MicFake.Stream && f.Sets == 1, null);
        f.Error = "temporary failure"; f.Io.DefaultMics = delegate { return new[] { MicFake.Desk }; };
        HexMic.Reconcile(f.Io, true, false, "", "poll"); f.Error = null;
        HexMic.Reconcile(f.Io, true, false, "", "poll");
        Check("hex mic: periodic retry restores after transient failure", f.Now == MicFake.Desk && f.Saved == "" && f.Sets == 3, null);
        f = new MicFake(); f.Follow();
        HexMic.Reconcile(f.Io, true, null, "", "poll");
        Check("hex mic: unknown session state never restores", f.Sets == 1 && f.Saved.Length > 0, null);
        string diagnostics = "";
        f = new MicFake(); f.Io.Log = delegate(string s) { diagnostics += s; };
        HexMic.AttachCli(f.Io, delegate(string command, int timeout)
        { return new Hex.Reply { Exit = -2, Out = "synthetic-private-output", Ms = 3000 }; });
        f.Io.Get(); f.Io.Devices(); string setError = f.Io.Set(MicFake.Stream);
        Check("hex mic: CLI error payloads never enter diagnostics", !diagnostics.Contains("synthetic-private-output") && !setError.Contains("synthetic-private-output"), null);
        f = new MicFake(); f.Follow();
        f.Io.DefaultMics = delegate { return new[] { MicFake.Stream }; };
        HexMic.Reconcile(f.Io, true, false, "", "known end retry");
        Check("hex mic: known end retries pinned restore even if Windows stays streaming", f.Now == MicFake.Desk && f.Sets == 2, null);
        scratch = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "octo-hex-invalid-" + Guid.NewGuid().ToString("N"));
        try
        {
            HexMic.WriteState(scratch, "synthetic-private-output");
            Check("hex mic: malformed state is never persisted", !System.IO.File.Exists(scratch), null);
        }
        finally { if (System.IO.File.Exists(scratch)) System.IO.File.Delete(scratch); }
        Check("hex mic: DEL is not a sendable device name", !HexMic.Sendable("mic\u007f"), null);
        f = new MicFake();
        Check("hex mic: off performs no CLI reads or writes", !HexMic.Follow(f.Io, false, "Steam Streaming", "off") && !HexMic.Restore(f.Io, false, "Steam Streaming", "", false, "off") && f.Gets == 0 && f.Sets == 0, null);
        f.Now = HexMic.SystemDefault;
        Check("hex mic: system default needs no pin", !f.Follow() && f.Sets == 0 && f.Saved == "", null);
        f.Now = "none";
        Check("hex mic: none is already system following", !f.Follow() && f.Sets == 0, null);
        f = new MicFake(); f.Io.DefaultMics = delegate { return new[] { MicFake.Desk }; };
        Check("hex mic: stream without client mic leaves Hex alone", !f.Follow() && f.Gets == 0, null);
        f = new MicFake(); f.Io.Devices = delegate { return new[] { MicFake.Desk }; };
        Check("hex mic: absent stream device is a no-op", !f.Follow() && f.Sets == 0 && f.Saved == "", null);
        f = new MicFake(); f.Follow(); f.Io.Devices = delegate { return new[] { MicFake.Stream }; };
        Check("hex mic: removed original falls back to Windows default", f.Restore() && f.Now == HexMic.SystemDefault, null);
        Check("hex mic: JSON Unicode names decode", HexMic.ParseSetting("{\"key\":\"microphone\",\"value\":\"M\\u00edc\"}", "microphone") == "M\u00edc", null);
        Check("hex mic: JSON null means default", HexMic.ParseSetting("{\"key\":\"microphone\",\"value\":null}", "microphone") == "", null);
        Check("hex mic: unrelated setting rejected", HexMic.ParseSetting("{\"key\":\"other\",\"value\":\"fixture\"}", "microphone") == null, null);
        Check("hex mic: truncated reply rejected", HexMic.ParseSetting("{\"key\":\"microphone\",\"value\":", "microphone") == null, null);
        Check("hex mic: devices trim CRLF and blank lines", HexMic.ParseDevices(" \r\n" + MicFake.Stream + "\r\n\r\n").Length == 1, null);
        Check("hex mic: names with spaces are one CLI argument", Hex.Quote(MicFake.Desk) == "\"" + MicFake.Desk + "\"", null);
        Check("hex mic: embedded quotes escape", Hex.Quote("a\"b") == "\"a\\\"b\"", null);
        Check("hex mic: trailing slash doubles before closing quote", Hex.Quote("a\\") == "\"a\\\\\"", null);
        Check("hex mic: option-like names rejected", !HexMic.Sendable("--fixture"), null);
        Check("hex mic: multiline names rejected", !HexMic.Sendable("fixture\nother"), null);
        Check("hex mic: event filenames are case insensitive", StreamMic.IsStartFile("SUNSHINE_STATE.JSON") && StreamMic.IsStartFile(StreamMic.MicFile), null);
        Check("hex mic: unrelated file is not a start", !StreamMic.IsStartFile("other.json"), null);
        Check("hex mic: first live session without history", StreamMic.LiveNow(-1, 10), null);
        Check("hex mic: completed session is not live", !StreamMic.LiveNow(20, 10), null);
        Check("hex mic: a new stream wins over prior end", StreamMic.LiveNow(20, 30), null);
        Check("hex mic: open history entry stays live", StreamMic.LiveNow(long.MaxValue, 10), null);
        f = new MicFake(); var commands = new List<string>(); bool bounded = true;
        HexMic.AttachCli(f.Io, delegate(string command, int timeout)
        {
            commands.Add(command); bounded &= timeout == 3000;
            if (command == "devices") return new Hex.Reply { Exit = 0, Out = MicFake.Desk + "\r\n" + MicFake.Stream };
            if (command == "settings get microphone --json") return new Hex.Reply { Exit = 0, Out = "{\"key\":\"microphone\",\"value\":\"" + f.Now + "\"}" };
            if (command == "settings set microphone " + Hex.Quote(MicFake.Stream) + " --json") { f.Now = MicFake.Stream; return new Hex.Reply { Exit = 0 }; }
            if (command == "settings set microphone " + Hex.Quote(MicFake.Desk) + " --json") { f.Now = MicFake.Desk; return new Hex.Reply { Exit = 0 }; }
            throw new InvalidOperationException("unexpected synthetic command");
        });
        Check("hex mic: mock CLI end-to-end follows and restores", f.Follow() && f.Restore() && f.Now == MicFake.Desk && f.Saved == "", null);
        Check("hex mic: every CLI call has bounded timeout", bounded && commands.Count == 10, null);

        // ---- review fixes (12-05): the poll, Windows leaving mid-session, the option off, busy Hex
        f = new MicFake();
        HexMic.Reconcile(f.Io, true, false, "", "poll", true);
        Check("hex mic: an idle poll (no stream, nothing owned) asks Hex nothing", f.Gets == 0 && f.Sets == 0, "gets " + f.Gets);
        f = new MicFake(); f.Follow(); int g0 = f.Gets;
        HexMic.Reconcile(f.Io, true, true, "", "poll", true);
        Check("hex mic: a poll while Hex is on the stream mic for us asks Hex nothing", f.Gets == g0 && f.Sets == 1, "gets " + (f.Gets - g0));
        f = new MicFake(); f.Follow();
        f.Io.DefaultMics = delegate { return new[] { MicFake.Desk }; };
        f.Io.CanRestore = delegate { return false; };                 // the session is still live
        HexMic.Reconcile(f.Io, true, true, "", "poll", true);
        Check("hex mic: Windows back on the desk mic mid-session takes Hex back too", f.Now == MicFake.Desk && f.Saved == "", f.Now);
        f.Io.DefaultMics = delegate { return new[] { MicFake.Stream }; };
        HexMic.Reconcile(f.Io, true, true, "", "stream file", false);
        Check("hex mic: ... and Windows on the stream mic again takes it back to the stream", f.Now == MicFake.Stream && f.Saved.Length > 0, f.Now);
        f = new MicFake(); f.Follow(); f.Io.CanRestore = delegate { return false; };
        bool released = HexMic.Restore(f.Io, "Steam Streaming", "", false, "option turned off", f.Io.CanLeave);
        Check("hex mic: turning the option off mid-stream puts Hex back", released && f.Now == MicFake.Desk && f.Saved == "", f.Now);
        f = new MicFake(); f.Io.Busy = delegate { return true; };
        Check("hex mic: never switched in the middle of a dictation", !f.Follow() && f.Now == MicFake.Desk && f.Sets == 0, null);
        f.Io.Busy = delegate { return false; };
        Check("hex mic: ... and done once Hex is idle", f.Follow() && f.Now == MicFake.Stream, null);
        Check("hex mic: a session file rewritten within 3 min is live", StreamMic.SessionFresh(1000, 1000 + 179000), null);
        Check("hex mic: a session file left behind (crash, power cut) is not", !StreamMic.SessionFresh(1000, 1000 + 181000), null);
        var lines = new List<string>();
        var quiet = HexMic.Quiet(delegate(string l) { lines.Add(l); });
        quiet("Hex mic, poll: skipped: Windows' default mic is not the stream mic (Desk)");
        quiet("Hex mic, stream file: skipped: Windows' default mic is not the stream mic (Desk)");
        quiet("Hex mic, poll: skipped: Hex isn't running");
        quiet("Hex mic, poll: skipped: Windows' default mic is not the stream mic (Desk)");
        Check("hex mic: the same skip again is logged once; a new reason, and the old one after it, are logged", lines.Count == 3, lines.Count.ToString());

        // ---- 12-06 (#14): a stream cut off by a power loss, stream mics picked by hand, the press check
        Check("hex mic: Rubylight's state file written just now after the last session = a stream starting", StreamMic.StartLooksLive(1000, 2000, 2000 + 30000), null);
        Check("hex mic: ... but written a while ago (Rubylight starting after a reboot) is not a live stream", !StreamMic.StartLooksLive(1000, 2000, 2000 + 61000), null);
        Check("hex mic: ... and written before the last session ended never is", !StreamMic.StartLooksLive(3000, 2000, 2500), null);
        f = new MicFake(); f.Now = MicFake.Stream;
        Check("hex mic: no record after the stream: after_stream_mic is used when Hex lists it", f.Io != null && HexMic.Restore(f.Io, true, "Steam Streaming", "Fixture Desk", false, "fixture") && f.Now == MicFake.Desk, f.Now);
        f = new MicFake(); f.Now = MicFake.Stream;
        Check("hex mic: after_stream_mic naming a stream mic is never used as the way back", HexMic.Restore(f.Io, true, "Steam Streaming", "Steam Streaming", false, "fixture") && f.Now == HexMic.SystemDefault, f.Now);
        f = new MicFake(); f.Follow();                           // the 12-06 case: owned record, stream long over
        HexMic.Reconcile(f.Io, true, false, "", "Octo start");
        Check("hex mic: Octo start after a cut-off stream puts Hex back on the desk mic", f.Now == MicFake.Desk && f.Saved == "", f.Now);
        f = new MicFake(); f.Now = MicFake.Stream; int sets0 = f.Sets;
        HexMic.Reconcile(f.Io, true, false, "", "poll", true);
        Check("hex mic: the idle poll still never asks Hex (no record, no stream)", f.Gets == 0 && f.Sets == sets0, null);
        f = new MicFake(); f.Follow();
        string owned = f.Saved, yieldedRec = owned.Replace("\nowned\n", "\nyielded\n"), pendingRec = owned.Replace("\nowned\n", "\npending\n");
        Check("hex mic press: unknown stream state asks nothing", !HexMic.PressNeedsCheck(null, true, owned), null);
        Check("hex mic press: no stream, no record = nothing to do", !HexMic.PressNeedsCheck(false, false, ""), null);
        Check("hex mic press: no stream but Octo's selection still there = fix first", HexMic.PressNeedsCheck(false, false, owned), null);
        Check("hex mic press: stream mic in use, Hex never followed = fix first", HexMic.PressNeedsCheck(true, true, ""), null);
        Check("hex mic press: stream without the client's mic, nothing owned = nothing to do", !HexMic.PressNeedsCheck(true, false, ""), null);
        Check("hex mic press: followed and Windows still on the stream mic = nothing to do", !HexMic.PressNeedsCheck(true, true, owned), null);
        Check("hex mic press: followed but Windows went back to the desk mic = fix first", HexMic.PressNeedsCheck(true, false, owned), null);
        Check("hex mic press: the user's own pick during a stream is left alone", !HexMic.PressNeedsCheck(true, false, yieldedRec) && !HexMic.PressNeedsCheck(true, true, yieldedRec), null);
        Check("hex mic press: a switch that never confirmed is checked again", HexMic.PressNeedsCheck(true, true, pendingRec), null);
        Check("hex mic press: records are parsed (phase swap worked)", yieldedRec != owned && pendingRec != owned, null);
        ChecksHandsFree();
    }

    // #1 (12-06): a double tap on the Hex button keeps Hex listening; the next press stops it.
    static void ChecksHandsFree()
    {
        var cmds = new List<string>();
        int clock = 1000;
        string said = null;
        Action before = HexPtt.BeforeStart;
        HexPtt.ResetForTest();
        HexPtt.Run = delegate(string c, int t) { cmds.Add(c.Split(' ')[1]); return new Hex.Reply { Exit = 0 }; };
        HexPtt.Running = delegate { return true; };
        HexPtt.Clock = delegate { return clock; };
        HexPtt.Notice = delegate(string a, string b) { said = a; };
        HexPtt.BeforeStart = null;
        try
        {
            HexPtt.Start(); clock += 60; HexPtt.Stop(60); clock += 80; HexPtt.Start(); clock += 70; HexPtt.Stop(70);
            Check("hex ptt: a double tap keeps Hex listening (hands-free)", HexPtt.HandsFree && string.Join(",", cmds) == "start,cancel,start" && said == "Hands-Free", string.Join(",", cmds));
            clock += 5000; HexPtt.Start(); clock += 100; HexPtt.Stop(100);
            Check("hex ptt: the next press stops it (paste); its release does nothing", !HexPtt.HandsFree && string.Join(",", cmds) == "start,cancel,start,stop", string.Join(",", cmds));
            cmds.Clear(); clock += 2000;
            HexPtt.Start(); clock += 60; HexPtt.Stop(60); clock += 900; HexPtt.Start(); clock += 60; HexPtt.Stop(60);
            Check("hex ptt: two taps far apart are two cancels", !HexPtt.HandsFree && string.Join(",", cmds) == "start,cancel,start,cancel", string.Join(",", cmds));
            cmds.Clear(); clock += 2000;
            HexPtt.Start(); clock += 60; HexPtt.Stop(60); clock += 80; HexPtt.Start(); clock += 1500; HexPtt.Stop(1500);
            Check("hex ptt: a tap then a hold is a normal hold", !HexPtt.HandsFree && string.Join(",", cmds) == "start,cancel,start,stop", string.Join(",", cmds));
            cmds.Clear(); clock += 2000;
            HexPtt.Start(); clock += 1500; HexPtt.Stop(1500); clock += 100; HexPtt.Start(); clock += 60; HexPtt.Stop(60);
            Check("hex ptt: a hold then a quick tap is not a double tap", !HexPtt.HandsFree && string.Join(",", cmds) == "start,stop,start,cancel", string.Join(",", cmds));
            cmds.Clear(); clock += 2000;
            HexPtt.Start(); HexPtt.Start(); clock += 1000; HexPtt.Stop(1000); HexPtt.Stop(1000);
            Check("hex ptt: mouse and pad held together are one hold", string.Join(",", cmds) == "start,stop", string.Join(",", cmds));
            // review 12-06: the mic check before a press may wait up to 700 ms; that is not hold time
            cmds.Clear(); clock += 2000;
            HexPtt.BeforeStart = delegate { clock += 600; };
            HexPtt.Start(); clock += 60; HexPtt.Stop(60); clock += 80; HexPtt.Start(); clock += 70; HexPtt.Stop(70);
            Check("hex ptt: a slow mic check doesn't turn taps into pastes (double tap still works)", HexPtt.HandsFree && string.Join(",", cmds) == "start,cancel,start", string.Join(",", cmds));
            HexPtt.BeforeStart = null;
            HexPtt.EndHandsFree();
            Check("hex ptt: Octo can end hands-free (exit, pause): stop, then nothing pending", !HexPtt.HandsFree && string.Join(",", cmds) == "start,cancel,start,stop", string.Join(",", cmds));
            HexPtt.EndHandsFree();
            Check("hex ptt: ending hands-free when it is off sends nothing", string.Join(",", cmds) == "start,cancel,start,stop", string.Join(",", cmds));
        }
        finally
        {
            HexPtt.Run = Hex.Run;
            HexPtt.Running = Hex.ObserveRunning;
            HexPtt.Clock = delegate { return Environment.TickCount; };
            HexPtt.Notice = null;
            HexPtt.BeforeStart = before;
            HexPtt.ResetForTest();
        }
    }
}
