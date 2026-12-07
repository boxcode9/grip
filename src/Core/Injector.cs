// Octo - the only place that sends input. Runs on its own thread, never inside a hook
// callback (SendInput from inside a low-level hook stalls until the hook times out).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

static class Injector
{
    /// Marker in dwExtraInfo so our own events are recognisable ("H9C0").
    public static readonly IntPtr Tag = new IntPtr(0x48394330);
    const ushort VK_MASK = 0xE8;   // unassigned key: stops Windows opening Start on a lone Win-up

    // Unbounded: a release (key up, Hex stop) must never be dropped, even behind a stalled Hex call.
    static readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
    static volatile bool busy;

    /// Nothing queued and nothing running.
    public static bool Idle { get { return !busy && queue.Count == 0; } }
    public static int Pending { get { return queue.Count + (busy ? 1 : 0); } }

    public static void Start()
    {
        var t = new Thread(Run);
        t.IsBackground = true;
        t.Name = "inject";
        t.Start();
    }

    public static void Enqueue(Action a)
    {
        queue.Add(a);
    }

    static void Run()
    {
        foreach (Action a in queue.GetConsumingEnumerable())
        {
            busy = true;
            try { a(); }
            catch (Exception ex) { Log.Write("inject", "action failed: " + ex.Message); }
            finally { busy = false; }
        }
    }

    static Native.INPUT Key(ushort vk, bool up)
    {
        var i = new Native.INPUT();
        i.type = Native.INPUT_KEYBOARD;
        i.vk = vk;
        i.scan = (ushort)Native.MapVirtualKey(vk, 0);
        i.flags = (up ? Native.KEYEVENTF_KEYUP : 0) | (KeyCombo.IsExtended(vk) ? Native.KEYEVENTF_EXTENDEDKEY : 0);
        i.extra = Tag;
        return i;
    }

    static void Send(List<Native.INPUT> list)
    {
        if (list.Count == 0) return;
        var arr = list.ToArray();
        uint n = Native.SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(Native.INPUT)));
        if (n != arr.Length)
            Log.Write("inject", "SendInput sent " + n + "/" + arr.Length + " (error " + Marshal.GetLastWin32Error() + ")");
    }

    // Keys we pressed and have not released yet (injector thread only).
    static readonly List<ushort> held = new List<ushort>();

    // The calls below must run on the injector thread (call them from an Enqueue'd action).
    public static void Down(ushort[] vks)
    {
        var l = new List<Native.INPUT>();
        foreach (ushort v in vks) { l.Add(Key(v, false)); held.Add(v); }
        Send(l);
    }

    public static void Up(ushort[] vks)
    {
        var l = new List<Native.INPUT>();
        if (KeyCombo.HasWin(vks)) { l.Add(Key(VK_MASK, false)); l.Add(Key(VK_MASK, true)); }
        for (int i = vks.Length - 1; i >= 0; i--) { l.Add(Key(vks[i], true)); held.Remove(vks[i]); }
        Send(l);
    }

    /// Release every key we still hold down (exit path).
    public static void ReleaseAll()
    {
        if (held.Count == 0) return;
        Log.Write("inject", "releasing " + held.Count + " held key(s) on exit");
        Up(held.ToArray());
        held.Clear();
    }

    /// Wait until everything queued so far has run (exit path).
    public static void Drain(int ms)
    {
        var done = new ManualResetEvent(false);
        if (!queue.TryAdd(delegate { done.Set(); })) return;
        done.WaitOne(ms);
    }

    public static void Tap(ushort[] vks)
    {
        Down(vks);
        Up(vks);
    }

    /// Types text as Unicode characters (no keyboard layout involved). Injector thread.
    public static void Text(string s)
    {
        var l = new List<Native.INPUT>();
        foreach (char c in s)
        {
            for (int up = 0; up < 2; up++)
            {
                var i = new Native.INPUT();
                i.type = Native.INPUT_KEYBOARD;
                i.scan = c;
                i.flags = Native.KEYEVENTF_UNICODE | (up == 1 ? Native.KEYEVENTF_KEYUP : 0);
                i.extra = Tag;
                l.Add(i);
            }
        }
        Send(l);
    }

    /// Mouse event, sent immediately from the CALLING thread (the gamepad thread): pointer
    /// moves can't wait behind a Hex call in the queue. SendInput itself is thread-safe.
    public static bool Mouse(uint flags, int dx, int dy, int data)
    {
        var arr = new Native.INPUT[1];
        arr[0].type = Native.INPUT_MOUSE;
        arr[0].mdx = dx;
        arr[0].mdy = dy;
        arr[0].mdata = unchecked((uint)data);
        arr[0].mflags = flags;
        arr[0].mextra = Tag;
        return Native.SendInput(1, arr, Marshal.SizeOf(typeof(Native.INPUT))) == 1;
    }
}
