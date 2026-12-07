// Octo - the ONE low-level mouse hook, on its own thread with its own message loop, so
// popups, menus and the app watcher can never make it slow. The callback does O(1) work: no
// file I/O and no SendInput (both go through queues). Injected events are always passed on.
using System;
using System.Runtime.InteropServices;
using System.Threading;

sealed class InputHook
{
    /// Left/right button event. Return true to swallow it.
    public Func<int, bool, uint, bool> OnLeftRight;   // (button 1=left 2=right, down, time)
    /// Side button event. Return true to swallow it.
    public Func<int, bool, uint, bool> OnSide;        // (button 1=back 2=forward, down, time)

    const uint MSG_REINSTALL = Native.WM_APP + 1;

    readonly Native.LowLevelProc proc;   // field: must outlive the hook (GC)
    readonly ManualResetEvent ready = new ManualResetEvent(false);
    Thread thread;
    uint tid;
    IntPtr hook;
    int lastEventTick;

    public InputHook() { proc = Callback; }

    public bool Installed { get { return hook != IntPtr.Zero; } }
    public int LastEventTick { get { return Volatile.Read(ref lastEventTick); } }

    public void Start()
    {
        thread = new Thread(Run);
        thread.IsBackground = true;
        thread.Name = "mouse-hook";
        thread.Start();
        ready.WaitOne(3000);
    }

    void Run()
    {
        try
        {
            tid = Native.GetCurrentThreadId();
            Install();
            ready.Set();
            Native.MSG m;
            while (Native.GetMessage(out m, IntPtr.Zero, 0, 0) > 0)
            {
                if (m.message == MSG_REINSTALL) { Uninstall(); Install(); continue; }
                Native.TranslateMessage(ref m);
                Native.DispatchMessage(ref m);
            }
        }
        catch (Exception ex) { Log.Write("hook", "hook thread died: " + ex); }
        finally { Uninstall(); ready.Set(); }
    }

    void Install()
    {
        hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, proc, Native.GetModuleHandle(null), 0);
        Volatile.Write(ref lastEventTick, Environment.TickCount);
        if (hook == IntPtr.Zero) Log.Write("hook", "SetWindowsHookEx FAILED, error " + Marshal.GetLastWin32Error());
        else Log.Write("hook", "mouse hook installed");
    }

    void Uninstall()
    {
        if (hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
    }

    public void Reinstall() { if (tid != 0) Native.PostThreadMessage(tid, MSG_REINSTALL, IntPtr.Zero, IntPtr.Zero); }

    public void Stop()
    {
        if (tid != 0) Native.PostThreadMessage(tid, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        if (thread != null) thread.Join(1500);
    }

    IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        Volatile.Write(ref lastEventTick, Environment.TickCount);
        bool swallow = false;
        try
        {
            int msg = wParam.ToInt32();
            if (code >= 0 && msg != Native.WM_MOUSEMOVE)
            {
                bool lr = msg == Native.WM_LBUTTONDOWN || msg == Native.WM_LBUTTONUP || msg == Native.WM_RBUTTONDOWN || msg == Native.WM_RBUTTONUP;
                bool side = msg == Native.WM_XBUTTONDOWN || msg == Native.WM_XBUTTONUP;
                if (lr || side)
                {
                    var ms = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    bool injected = (ms.flags & (Native.LLMHF_INJECTED | Native.LLMHF_LOWER_IL_INJECTED)) != 0;
                    if (!injected)
                    {
                        if (lr)
                        {
                            var f = OnLeftRight;
                            int btn = (msg == Native.WM_LBUTTONDOWN || msg == Native.WM_LBUTTONUP) ? 1 : 2;
                            bool down = msg == Native.WM_LBUTTONDOWN || msg == Native.WM_RBUTTONDOWN;
                            if (f != null) swallow = f(btn, down, ms.time);
                        }
                        else
                        {
                            var f = OnSide;
                            int btn = (int)((ms.mouseData >> 16) & 0xFFFF);   // 1 = XBUTTON1 (back), 2 = XBUTTON2 (forward)
                            if (f != null && (btn == 1 || btn == 2)) swallow = f(btn, msg == Native.WM_XBUTTONDOWN, ms.time);
                        }
                    }
                }
            }
        }
        catch (Exception ex) { Log.Write("hook", "callback error: " + ex.Message); swallow = false; }
        return swallow ? new IntPtr(1) : Native.CallNextHookEx(hook, code, wParam, lParam);
    }
}
