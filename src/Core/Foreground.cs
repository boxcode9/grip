// Octo - which real app is in front. Event-driven plus a 1 s poll (the event misses
// F11 fullscreen and some Store-app windows). Shell windows (Start, Alt-Tab, taskbar, tray,
// desktop, menus, our own popup) never count as an app change.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

sealed class Foreground : IDisposable
{
    static readonly HashSet<string> ShellExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "StartMenuExperienceHost.exe", "SearchHost.exe", "SearchApp.exe", "ShellExperienceHost.exe",
        "ShellHost.exe", "LockApp.exe", "TextInputHost.exe", "consent.exe", "CredentialUIBroker.exe",
        "ScreenClippingHost.exe", "Widgets.exe", "WidgetBoard.exe", "OpenWith.exe"
    };
    static readonly HashSet<string> ShellClasses = new HashSet<string>(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        "Progman", "WorkerW", "MultitaskingViewFrame", "XamlExplorerHostIslandWindow", "ForegroundStaging",
        "TaskListThumbnailWnd", "#32768"
    };

    /// Raised on the UI thread with the new app's full exe path.
    public event Action<string> AppChanged;

    public string AppPath { get; private set; }
    volatile bool fullscreen;
    public bool Fullscreen { get { return fullscreen; } }

    readonly Native.WinEventProc proc;   // field: must outlive the hook
    readonly IntPtr hook;
    readonly Timer poll = new Timer();
    readonly uint myPid = (uint)Process.GetCurrentProcess().Id;

    public Foreground()
    {
        AppPath = "";
        proc = delegate { Check(); };
        hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
        if (hook == IntPtr.Zero) Log.Write("fg", "SetWinEventHook failed; relying on the 1 s poll");
        poll.Interval = 1000;
        poll.Tick += delegate { Check(); };
        poll.Start();
    }

    public void Check()
    {
        try
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero) return;
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (pid == 0 || pid == myPid) return;
            string cls = ClassOf(h);
            if (cls == "ApplicationFrameWindow") pid = StoreAppPid(h, pid);   // Store apps: the real app, not the frame host
            string exe = ExePath(pid);
            if (exe.Length == 0) return;          // unreadable: not an app change
            if (IsShell(cls, exe)) return;
            fullscreen = IsFullscreen(h);
            if (!string.Equals(exe, AppPath, StringComparison.OrdinalIgnoreCase))
            {
                AppPath = exe;
                var ev = AppChanged;
                if (ev != null) ev(exe);
            }
        }
        catch (Exception ex) { Log.Write("fg", "check failed: " + ex.Message); }
    }

    public static bool IsShell(string cls, string exe)
    {
        if (ShellClasses.Contains(cls ?? "")) return true;
        return ShellExes.Contains(Path.GetFileName(exe ?? ""));
    }

    static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(256);
        Native.GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    /// Exe path with PROCESS_QUERY_LIMITED_INFORMATION only. "" if it can't be read.
    public static string ExePath(uint pid)
    {
        IntPtr hp = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hp == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return Native.QueryFullProcessImageName(hp, 0, sb, ref size) ? sb.ToString(0, size) : "";
        }
        finally { Native.CloseHandle(hp); }
    }

    /// A Store app's frame belongs to ApplicationFrameHost; the app itself owns a child window.
    static uint StoreAppPid(IntPtr frame, uint framePid)
    {
        uint found = framePid;
        Native.EnumChildWindows(frame, delegate(IntPtr c, IntPtr l)
        {
            uint p;
            Native.GetWindowThreadProcessId(c, out p);
            if (p != 0 && p != framePid) { found = p; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    static bool IsFullscreen(IntPtr h)
    {
        // Maximised or captioned windows are not fullscreen (a maximised window's rect spills
        // 8 px past the monitor, which would otherwise look fullscreen with an auto-hide taskbar).
        if (Native.IsZoomed(h)) return false;
        long style = Native.GetWindowLongPtr(h, Native.GWL_STYLE).ToInt64();
        if ((style & Native.WS_CAPTION) == Native.WS_CAPTION) return false;
        Native.RECT r;
        if (!Native.GetWindowRect(h, out r)) return false;
        Rectangle b = Screen.FromHandle(h).Bounds;
        return r.L <= b.Left && r.T <= b.Top && r.R >= b.Right && r.B >= b.Bottom;
    }

    public void Dispose()
    {
        poll.Stop();
        poll.Dispose();
        if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
    }
}
