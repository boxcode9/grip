// Octo - XInput through xinput1_4.dll (in Windows since 8). No SDL, no drivers.
// Hidden exports (by ordinal): 100 = state including the Guide button, 103 = power the pad off,
// 108 = capabilities including USB VID:PID. Each is probed once; missing ones are simply not used.
using System;
using System.Runtime.InteropServices;

static class XInput
{
    [StructLayout(LayoutKind.Sequential)] public struct Gamepad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)] public struct State { public uint Packet; public Gamepad Pad; }
    [StructLayout(LayoutKind.Sequential)] public struct Vibration { public ushort Left, Right; }
    [StructLayout(LayoutKind.Sequential)] public struct Caps { public byte Type, SubType; public ushort Flags; public Gamepad Pad; public Vibration Vib; }
    [StructLayout(LayoutKind.Sequential)] public struct CapsEx { public Caps C; public ushort Vid, Pid, Ver, U1; public uint U2; }

    [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint i, out State s);
    [DllImport("xinput1_4.dll", EntryPoint = "#100")] static extern uint XInputGetStateEx(uint i, out State s);
    [DllImport("xinput1_4.dll")] static extern uint XInputSetState(uint i, ref Vibration v);
    [DllImport("xinput1_4.dll", EntryPoint = "#103")] static extern uint XInputPowerOffController(uint i);
    [DllImport("xinput1_4.dll", EntryPoint = "#108")] static extern uint XInputGetCapabilitiesEx(uint one, uint i, uint flags, out CapsEx c);

    public const ushort DPAD_UP = 0x1, DPAD_DOWN = 0x2, DPAD_LEFT = 0x4, DPAD_RIGHT = 0x8, START = 0x10, BACK = 0x20,
                        LTHUMB = 0x40, RTHUMB = 0x80, LB = 0x100, RB = 0x200, GUIDE = 0x400, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
    public const uint ERROR_SUCCESS = 0, ERROR_DEVICE_NOT_CONNECTED = 1167;

    static bool noEx, noCapsEx, noPowerOff;

    /// Prefers ordinal 100 (adds the Guide bit). Returns 0 when connected.
    public static uint Get(uint slot, out State s)
    {
        if (!noEx)
        {
            try { return XInputGetStateEx(slot, out s); }
            catch (EntryPointNotFoundException) { noEx = true; Log.Write("pad", "XInput ordinal 100 missing: no Guide button"); }
        }
        return XInputGetState(slot, out s);
    }

    public static bool HasGuide { get { return !noEx; } }

    /// "VVVV:PPPP" or null if the hidden export isn't there.
    public static string VidPid(uint slot)
    {
        if (noCapsEx) return null;
        try
        {
            CapsEx c;
            if (XInputGetCapabilitiesEx(1, slot, 0, out c) != 0) return null;
            return c.Vid.ToString("X4") + ":" + c.Pid.ToString("X4");
        }
        catch (EntryPointNotFoundException) { noCapsEx = true; return null; }
    }

    public static void Rumble(uint slot, ushort left, ushort right)
    {
        if (Fault.Resting("xinput rumble")) return;      // failing every call (driver gone): back off for the minute
        var v = new Vibration { Left = left, Right = right };
        try { XInputSetState(slot, ref v); } catch (Exception fx) { Fault.Note("xinput rumble", fx); }
    }

    /// Returns the Win32 result (0 = the pad switched off); -1 if the export is missing.
    public static int PowerOff(uint slot)
    {
        if (noPowerOff) return -1;
        try { return (int)XInputPowerOffController(slot); }
        catch (EntryPointNotFoundException) { noPowerOff = true; return -1; }
    }
}
