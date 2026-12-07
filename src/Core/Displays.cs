// Octo - which screen is a game-streaming virtual display (Rubylight, Parsec): the phone or tablet
// is looking at it, so overlays there use their own, bigger size.
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Displays
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string device, uint index, ref DISPLAY_DEVICE dd, uint flags);

    /// The graphics adapter's name for a screen ("\\.\DISPLAY3" -> "Rubylight Virtual Display"), or "".
    public static string AdapterOf(string deviceName)
    {
        var dd = new DISPLAY_DEVICE();
        dd.cb = Marshal.SizeOf(dd);
        for (uint i = 0; i < 32 && EnumDisplayDevices(null, i, ref dd, 0); i++)
        {
            if (string.Equals(dd.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase)) return dd.DeviceString ?? "";
            dd.cb = Marshal.SizeOf(dd);
        }
        return "";
    }

    /// Pure (self-tested): is this adapter a streaming virtual display?
    public static bool IsStreamAdapter(string adapter)
    {
        if (string.IsNullOrEmpty(adapter)) return false;
        return adapter.IndexOf("Rubylight", StringComparison.OrdinalIgnoreCase) >= 0
            || adapter.IndexOf("Parsec Virtual", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool IsStream(Screen s)
    {
        try { return s != null && IsStreamAdapter(AdapterOf(s.DeviceName)); }
        catch (Exception) { return false; }
    }
}
