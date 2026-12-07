// Octo - Hex listens to the stream mic while a Rubylight stream is live, and goes back afterwards.
// Hex keeps its microphone as a setting: a mic by name, or "system-default" (or "none"), which
// follows Windows' default input. A named mic does not follow anything: on 2026-12-05 Hex kept
// listening to the desk mic while H9 was away on a stream, until he picked the stream mic by hand.
// So when a stream starts and Windows' default mic is Rubylight's Steam Streaming one, a named Hex
// mic is switched to it (Follow), and when the stream is over it is put back (Restore).
//
// The prior and applied mic names plus an ownership phase are kept in a versioned file next to log.txt
// (hex-mic-before-stream.txt), not in memory and not worked out again afterwards: Octo gets
// restarted in the middle of streams (new builds are swapped in), and after a restart Hex's own
// setting only says "the stream mic". Guessing from after_stream_mic would be wrong whenever that is
// "none" or Hex was on another mic than Windows. Not octo.ini: writing it reloads every setting.
//
// Everything that talks to Hex or to Windows audio sits behind the delegates in Io, so the decisions
// can be driven with fakes (SelfTestHexMic.cs). Hex's CLI answers in ~50 ms but can hang until its
// 3 s timeout: Follow and Restore run on StreamMic's own Hex thread (one job at a time), never on the
// UI thread and never on the audio thread (a mute must not wait behind a stuck Hex).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

static class HexMic
{
    public const string Key = "microphone";                 // Hex's setting
    public const string SystemDefault = "system-default";   // its value for "follow Windows"
    public const string StateName = "hex-mic-before-stream.txt";
    const int TimeoutMs = 3000;

    public sealed class Io
    {
        public Func<bool> CanFollow = delegate { return true; }; // recheck session/config just before writing
        public Func<bool> CanRestore = delegate { return true; };
        /// Putting Hex back while a session is still live (Windows left the stream mic, or the option
        /// was turned off): only Octo's own state is checked, not the session.
        public Func<bool> CanLeave = delegate { return true; };
        public Func<bool> Busy;                 // Hex is recording / transcribing (null = never asked)
        public Func<string[]> DefaultMics;      // Windows' default mic per role (null where none); null = no answer
        public Func<bool> Running;              // is the Hex app there?
        public Func<string> Get;                // Hex's microphone setting ("" = unset); null = no answer
        public Func<string[]> Devices;          // mic names the way Hex lists them; null = no answer
        public Func<string, string> Set;        // null = Hex took it, else why not
        public Func<string> Recall;             // versioned ownership record, "" = none
        public Action<string> Remember;         // "" = forget
        public Action<string> Log;
        public Action<string, bool> Report;     // on-screen notice: message, ok (may be null)
    }

    // A null session state means unreadable/uncertain, never "stream ended".
    internal static void Reconcile(Io io, bool on, bool? live, string homeMic, string when)
    {
        Reconcile(io, on, live, homeMic, when, false);
    }

    /// poll: the periodic retry. It only looks when something is unfinished (a remembered selection,
    /// or a live session Hex has not followed yet), so an idle PC never starts hex.com.
    internal static void Reconcile(Io io, bool on, bool? live, string homeMic, string when, bool poll)
    {
        if (!on || !live.HasValue) return;
        string rec = io.Recall();
        Memory saved = Memory.Parse(rec);
        if (!live.Value)
        {
            if (poll && saved == null) return;                // nothing of ours to put back
            Restore(io, on, StreamMic.StreamTag, homeMic, false, when);
            return;
        }
        if (saved != null && saved.Phase != "pending")
        {
            // Hex is on the stream mic for us (or the user took over). If Windows has gone back to a
            // desk mic in the middle of the session, Hex goes back with it (it would otherwise sit on
            // a silent virtual mic until the session ends: 10:33 to 11:34 on 2026-12-05).
            if (saved.Phase == "owned")
            {
                string[] d = io.DefaultMics();
                if (d != null && !AnyHas(d, StreamMic.StreamTag))
                {
                    Restore(io, StreamMic.StreamTag, homeMic, true, when + " (Windows left the stream mic)", io.CanLeave);
                    return;
                }
            }
            if (poll) return;                                 // still as we left it
        }
        Follow(io, on, StreamMic.StreamTag, when);
    }

    /// A stream is live: a Hex mic picked by name moves to the stream mic. True if Hex was changed.
    /// when = what set this off ("stream start", "Octo start"), for the log.
    public static bool Follow(Io io, bool on, string tag, string when)
    {
        lock (io)
        {
            try { return FollowCore(io, on, tag, when); }
            catch (Exception) { return Skip(io, when, "adapter failed; retained state for retry"); }
        }
    }

    static bool FollowCore(Io io, bool on, string tag, string when)
    {
        if (!on) return Skip(io, when, "hex_follows_stream is off");
        string[] defaults = io.DefaultMics();
        if (defaults == null) return Skip(io, when, "Windows didn't say which mic is its default");
        // A stream without the client's mic leaves Windows on the desk mic: Hex stays there too.
        if (!AnyHas(defaults, tag)) return Skip(io, when, "Windows' default mic is not the stream mic (" + Names(defaults) + ")");
        if (!io.Running()) return Skip(io, when, "Hex isn't running");
        string now = io.Get();
        if (now == null) return Skip(io, when, "Hex didn't say which mic it uses");
        Memory saved = Memory.Parse(io.Recall());
        if (saved != null)
        {
            if (saved.Phase == "yielded") return Skip(io, when, "user owns the selection until stream end");
            if (Same(now, saved.Stream))
            {
                if (saved.Phase == "pending") { saved.Phase = "owned"; io.Remember(saved.Text()); }
                return Skip(io, when, "owned stream mic is already selected");
            }
            if (saved.Phase != "pending" || !Same(now, saved.Before))
            {
                saved.Phase = "yielded"; io.Remember(saved.Text());
                return Skip(io, when, "user changed the selection; leaving it alone until stream end");
            }
        }
        if (FollowsSystem(now)) return Skip(io, when, "Hex follows Windows' default mic by itself ('" + now + "')");
        if (Has(now, tag)) return Skip(io, when, "Hex is already on the stream mic");
        string[] devices = io.Devices();
        if (devices == null) return Skip(io, when, "Hex didn't list its mics");
        if (!Sendable(now) || Exact(devices, now) == null) return Skip(io, when, "current setting is not a listed microphone");
        string stream = First(devices, tag, null);
        if (stream == null) return Skip(io, when, "Hex lists no '" + tag + "' mic");
        if (!Sendable(stream)) return Skip(io, when, "can't hand '" + stream + "' to Hex's command line");
        // Remembered before the switch, so a crash right after it still knows the way back. It also
        // stays if the switch fails: a call that timed out may have reached Hex all the same.
        saved = new Memory { Before = now, Stream = stream, Phase = "pending" };
        io.Remember(saved.Text());
        if (io.Recall() != saved.Text()) return Skip(io, when, "couldn't save recovery state");
        if (!Change(io, io.CanFollow, when, now, stream, "prior mic remembered", "Hex mic: stream", "Hex mic: couldn't switch to the stream mic")) return false;
        saved.Phase = "owned";
        io.Remember(saved.Text());
        return true;
    }

    /// Restore only our exact applied selection, never an unowned stream mic or a user's override.
    /// If the original device was removed, use system-default; a failed device query instead retries.
    /// windowsMustHaveLeft is an additional conservative guard for callers without a known end.
    /// No stream is live here, so a stream mic on Hex goes back even if Octo didn't put it there (or
    /// the user picked it by hand during the stream): it hears nothing once the stream is over.
    public static bool Restore(Io io, bool on, string tag, string homeMic, bool windowsMustHaveLeft, string when)
    {
        if (!on) return Skip(io, when, "hex_follows_stream is off");
        return Restore(io, tag, homeMic, windowsMustHaveLeft, when, io.CanRestore, true);
    }

    /// The same with its own guard (checked first and again right before the write): CanRestore after
    /// a session, CanLeave in the middle of one or when the option was just turned off.
    /// Mid-session (Windows left the stream mic, or the option was turned off): only Octo's own
    /// selection goes back, a stream mic the user picked stays.
    public static bool Restore(Io io, string tag, string homeMic, bool windowsMustHaveLeft, string when, Func<bool> guard)
    {
        return Restore(io, tag, homeMic, windowsMustHaveLeft, when, guard, false);
    }

    internal static bool Restore(Io io, string tag, string homeMic, bool windowsMustHaveLeft, string when, Func<bool> guard, bool offStream)
    {
        lock (io)
        {
            try { return RestoreCore(io, tag, homeMic, windowsMustHaveLeft, when, guard, offStream); }
            catch (Exception) { return Skip(io, when, "adapter failed; retained state for retry"); }
        }
    }

    static bool RestoreCore(Io io, string tag, string homeMic, bool windowsMustHaveLeft, string when, Func<bool> guard, bool offStream)
    {
        if (!guard()) return Skip(io, when, "session changed before restore");
        if (!io.Running()) return Skip(io, when, "Hex isn't running");
        string now = io.Get();
        if (now == null) return Skip(io, when, "Hex didn't say which mic it uses");
        Memory saved = Memory.Parse(io.Recall());
        bool ours = saved != null && saved.Phase != "yielded" && Same(now, saved.Stream);
        // After the stream (offStream), Hex on any stream mic goes back: H9 picked it by hand during a
        // stream, or Octo's record says "yielded" (12-06: he had to pick his USB mic by hand afterwards).
        bool orphan = !ours && offStream && Has(now, tag);
        if (!ours && !orphan)
        {
            if (saved == null) return Skip(io, when, "no owned stream selection");
            // Never switched, or changed by hand since: whatever is remembered no longer applies, unless
            // Hex is still on a stream mic (the user's pick mid-stream): the way back is needed afterwards.
            if (io.Recall().Length > 0 && !Has(now, tag)) io.Remember("");
            return Skip(io, when, "Hex is not on the stream mic ('" + now + "')");
        }
        if (windowsMustHaveLeft)
        {
            string[] defaults = io.DefaultMics();
            if (defaults == null || AnyHas(defaults, tag)) return Skip(io, when, "Windows' default mic is still the stream mic");
        }
        string[] devices = io.Devices();
        string old = saved != null ? saved.Before : null;
        if (devices == null) return Skip(io, when, "device list unavailable; will retry restore");
        string to = old == null ? null : Exact(devices, old);
        string note = "the mic from before the stream";
        if (to == null && !string.IsNullOrEmpty(homeMic) && !Has(homeMic, tag))
        {
            to = Exact(devices, homeMic) ?? First(devices, homeMic, tag);
            if (to != null) note = "after_stream_mic";
        }
        if (to == null) { to = SystemDefault; note = old == null ? "no mic remembered; Hex follows Windows" : "the original mic is no longer listed"; }
        if (!Sendable(to)) { note = "can't hand '" + to + "' to Hex's command line"; to = SystemDefault; }
        if (!Change(io, guard, when, now, to, note, "Hex mic: back to " + Short(to), "Hex mic: couldn't switch back")) return false;
        io.Remember("");
        return true;
    }

    /// E1, on every dictation press: from cheap facts only (is a stream live, is Windows' default mic
    /// the stream mic, Octo's record), is Hex probably on the wrong mic right now? Then the press runs
    /// the full check (which asks Hex) before dictating. A selection the user took over is left alone.
    internal static bool PressNeedsCheck(bool? live, bool windowsOnStream, string record)
    {
        if (!live.HasValue) return false;
        Memory m = Memory.Parse(record);
        if (!live.Value) return m != null;                    // stream over, Octo's selection still there
        if (m == null) return windowsOnStream;                // stream mic in use, Hex never followed
        if (m.Phase == "pending") return true;                // a switch that never confirmed
        return m.Phase == "owned" && !windowsOnStream;        // Windows went back to the desk mic
    }

    // Only two device names and an ownership phase, never a complete settings reply.
    sealed class Memory
    {
        public string Before, Stream, Phase;
        public string Text() { return "hex-mic-v1\n" + Phase + "\n" + Before + "\n" + Stream; }
        public static Memory Parse(string text)
        {
            string[] lines = (text ?? "").Replace("\r", "").TrimEnd('\n').Split('\n');
            if (lines.Length != 4 || lines[0] != "hex-mic-v1" ||
                (lines[1] != "pending" && lines[1] != "owned" && lines[1] != "yielded") || !Sendable(lines[2]) || !Sendable(lines[3])) return null;
            return new Memory { Phase = lines[1], Before = lines[2], Stream = lines[3] };
        }
    }

    static bool Change(Io io, Func<bool> allowed, string when, string from, string to, string note, string done, string failed)
    {
        // The CLI has no compare-and-set: narrow (but cannot eliminate) the external-user race.
        string before = io.Get();
        if (before == null || !Same(before, from)) return Skip(io, when, "selection changed before write");
        if (!allowed()) return Skip(io, when, "session or option changed before write");
        // never in the middle of a dictation: the next event or poll tries again
        if (io.Busy != null && io.Busy()) return Skip(io, when, "Hex is dictating; will try again");
        string why = io.Set(to);
        // Read it back: exit code 0 also means "nothing to change".
        string after = why == null ? io.Get() : null;
        if (why == null && after == null) why = "Hex didn't confirm the selection";
        if (after != null && !Same(after, to) && !(FollowsSystem(after) && FollowsSystem(to))) why = "Hex still says '" + after + "'";
        if (why != null)
        {
            io.Log("Hex mic, " + when + ": couldn't switch '" + from + "' -> '" + to + "': " + why);
            if (io.Report != null) io.Report(failed, false);
            return false;
        }
        io.Log("Hex mic, " + when + ": '" + from + "' -> '" + to + "' (" + note + (after == null ? "; Hex didn't confirm it" : "") + ")");
        if (io.Report != null) io.Report(done, true);
        return true;
    }

    static bool Skip(Io io, string when, string why)
    {
        io.Log("Hex mic, " + when + ": skipped: " + why);
        return false;
    }

    // ---- small pure helpers

    static bool Has(string name, string part)
    {
        return name != null && !string.IsNullOrEmpty(part) && name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal static bool AnyHas(string[] names, string part)
    {
        foreach (string n in names) if (Has(n, part)) return true;
        return false;
    }

    static bool Same(string a, string b)
    {
        return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// "system-default", "none" or unset: Hex uses whatever Windows' default input is.
    internal static bool FollowsSystem(string value)
    {
        return Same(value, "") || Same(value, SystemDefault) || Same(value, "none");
    }

    // First listed name containing want and not avoid (avoid null = no such limit).
    static string First(string[] names, string want, string avoid)
    {
        if (names != null)
            foreach (string n in names) if (Has(n, want) && !Has(n, avoid)) return n;
        return null;
    }

    // The listed name equal to want (in the list's own spelling), or null.
    static string Exact(string[] names, string want)
    {
        if (names != null)
            foreach (string n in names) if (Same(n, want)) return n;
        return null;
    }

    static string Names(string[] names)
    {
        var seen = new List<string>();
        foreach (string n in names) if (n != null && !seen.Contains(n)) seen.Add(n);
        return seen.Count == 0 ? "none" : string.Join(" | ", seen.ToArray());
    }

    /// Safe as one argument after `settings set microphone`: not empty, no line breaks or other
    /// control characters, and no leading '-' (Hex's CLI would read that as an option).
    internal static bool Sendable(string value)
    {
        if (string.IsNullOrEmpty(value) || value[0] == '-') return false;
        foreach (char c in value) if (char.IsControl(c)) return false;
        return true;
    }

    /// "Microphone (USB/XLR Condenser Mic A04 Gen2)" -> "USB/XLR Condenser Mic A04 Gen2" for the notice.
    internal static string Short(string name)
    {
        if (FollowsSystem(name)) return "the Windows default";
        var m = Regex.Match(name, @"^[^()]*\((.+)\)\s*$");
        return m.Success ? m.Groups[1].Value.Trim() : name.Trim();
    }

    /// The value of one setting in a `hex settings get <key> --json` reply: "" for JSON null, null
    /// if the reply has no such key or is not the shape we know ("key" right before "value").
    internal static string ParseSetting(string json, string key)
    {
        var m = Regex.Match(json ?? "",
            "\"key\"\\s*:\\s*\"" + Regex.Escape(key) + "\"\\s*,\\s*\"value\"\\s*:\\s*(null|\"((?:[^\"\\\\]|\\\\.)*)\")", RegexOptions.Singleline);
        if (!m.Success) return null;
        return m.Groups[1].Value == "null" ? "" : Unescape(m.Groups[2].Value);
    }

    static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
            char e = s[++i];
            int code;
            if (e == 'n') sb.Append('\n');
            else if (e == 'r') sb.Append('\r');
            else if (e == 't') sb.Append('\t');
            else if (e == 'b') sb.Append('\b');
            else if (e == 'f') sb.Append('\f');
            else if (e == 'u' && i + 4 < s.Length && int.TryParse(s.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
            { sb.Append((char)code); i += 4; }
            else sb.Append(e);                  // \" \\ \/
        }
        return sb.ToString();
    }

    /// `hex devices` prints one mic name per line.
    internal static string[] ParseDevices(string text)
    {
        var list = new List<string>();
        foreach (string line in (text ?? "").Split('\n'))
        {
            string t = line.Trim();
            if (t.Length > 0) list.Add(t);
        }
        return list.ToArray();
    }

    /// The remembered mic in the state file; "" if there is none (or no file, or path is null).
    internal static string ReadState(string path)
    {
        try
        {
            if (path == null || !File.Exists(path)) return "";
            string text = File.ReadAllText(path, Encoding.UTF8).TrimEnd('\r', '\n');
            return Memory.Parse(text) == null ? "" : text;
        }
        catch (Exception ex) { Log.Write("stream", "Hex mic: can't read " + StateName + ": " + ex.Message); return ""; }
    }

    /// Saves the remembered mic; "" deletes the file.
    internal static void WriteState(string path, string value)
    {
        if (path == null) return;
        if (!string.IsNullOrEmpty(value) && Memory.Parse(value) == null) return;
        string temp = null;
        try
        {
            if (string.IsNullOrEmpty(value)) File.Delete(path);      // no error if it isn't there
            else
            {
                // A crash during a phase update must not truncate the only copy of the prior mic.
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(temp, value + Environment.NewLine, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
        }
        catch (Exception ex) { Log.Write("stream", "Hex mic: can't save " + StateName + ": " + ex.Message); }
        finally { if (temp != null) { try { File.Delete(temp); } catch (IOException fx) { Fault.Note("hex mic temp file", fx); } catch (UnauthorizedAccessException fx) { Fault.Note("hex mic temp file", fx); } } }
    }

    // ---- the real Hex and the real Windows

    static string What(Hex.Reply r)
    {
        // Never persist a raw CLI reply: errors may contain settings or other private payloads.
        return "exit " + r.Exit + ", " + r.Ms + " ms";
    }

    /// Hex's CLI, Windows' audio and the state file next to log.txt. Call the delegates off the UI thread.
    public static Io Real(Action<string, bool> report)
    {
        var io = new Io();
        io.DefaultMics = delegate { return AudioCtl.DefaultMicNames(); };
        io.Running = delegate { return Hex.ObserveRunning(); };
        io.Recall = delegate { return ReadState(StatePath()); };
        io.Remember = delegate(string value) { WriteState(StatePath(), value); };
        io.Log = Quiet(delegate(string line) { Log.Write("stream", line); });
        io.Busy = delegate { return Hex.Busy(1000); };
        io.Report = report;
        AttachCli(io, Hex.Run);
        return io;
    }

    /// A log that drops a line saying the same as the one before (whatever set it off): a poll during
    /// a long stream says "skipped: ..." once, not every 15 s.
    internal static Action<string> Quiet(Action<string> sink)
    {
        string last = null;
        return delegate(string line)
        {
            int c = line.IndexOf(": ", StringComparison.Ordinal);
            string key = c < 0 ? line : line.Substring(c + 2);
            if (key == last) return;
            last = key;
            sink(line);
        };
    }

    // Tests inject the command runner, not a process or a path to an installed Hex.
    internal static void AttachCli(Io io, Func<string, int, Hex.Reply> run)
    {
        io.Get = delegate
        {
            var r = run("settings get " + Key + " --json", TimeoutMs);
            // exit 3 = Hex is not up (yet): the caller logs that as its reason for doing nothing
            if (r.Exit != 0) { io.Log("Hex mic: 'settings get' gave no answer (" + What(r) + ")"); return null; }
            string v = ParseSetting(r.Out, Key);
            if (v == null) io.Log("Hex mic: 'settings get' reply not understood (reply version " + r.Version + ")");
            return v;
        };
        io.Devices = delegate
        {
            var r = run("devices", TimeoutMs);
            if (r.Exit != 0) { io.Log("Hex mic: 'devices' gave no answer (" + What(r) + ")"); return null; }
            return ParseDevices(r.Out);
        };
        io.Set = delegate(string value)
        {
            var r = run("settings set " + Key + " " + Hex.Quote(value) + " --json", TimeoutMs);
            return r.Exit == 0 ? null : What(r);
        };
    }

    static string StatePath()
    {
        string dir = Log.Folder;
        return dir == null ? null : Path.Combine(dir, StateName);
    }
}
