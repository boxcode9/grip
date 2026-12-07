// Grip - key-combo text ("Ctrl+Alt+S", "Enter", "Ctrl+Win") to virtual-key codes.
using System;
using System.Collections.Generic;
using System.Windows.Forms;

static class KeyCombo
{
    public const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    public const uint MOD_ALT = 1, MOD_CTRL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

    /// Keys to press in order (modifiers first as written). Modifier-only combos are allowed.
    public static bool TryParse(string text, out ushort[] vks)
    {
        vks = null;
        if (string.IsNullOrEmpty(text)) return false;
        var list = new List<ushort>();
        foreach (string raw in text.Split('+'))
        {
            string t = raw.Trim();
            if (t.Length == 0) continue;
            switch (t.ToLowerInvariant())
            {
                case "ctrl": case "control": list.Add(VK_CONTROL); continue;
                case "alt": list.Add(VK_MENU); continue;
                case "shift": list.Add(VK_SHIFT); continue;
                case "win": case "windows": list.Add(VK_LWIN); continue;
            }
            int dummy;
            if (int.TryParse(t, out dummy) && t.Length > 1) return false;   // "13" is not a key name
            Keys k;
            if (!Enum.TryParse(t, true, out k)) return false;
            int code = (int)(k & Keys.KeyCode);
            if (code == 0) return false;
            list.Add((ushort)code);
        }
        if (list.Count == 0) return false;
        vks = list.ToArray();
        return true;
    }

    public static bool HasWin(ushort[] vks)
    {
        foreach (ushort v in vks) if (v == VK_LWIN || v == VK_RWIN) return true;
        return false;
    }

    public static bool IsExtended(ushort vk)
    {
        return vk == VK_LWIN || vk == VK_RWIN || (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E ||
               vk == 0xA3 || vk == 0xA5 || vk == 0x6F || vk == 0x90 || vk == 0x5D || vk == 0x2C ||
               (vk >= 0xA6 && vk <= 0xB7);   // PrintScreen, browser, volume and media keys
    }

    /// For RegisterHotKey: one non-modifier key plus MOD_* flags.
    public static bool TryParseHotkey(string text, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        if (string.IsNullOrEmpty(text)) return false;
        foreach (string raw in text.Split('+'))
        {
            string t = raw.Trim();
            if (t.Length == 0) continue;
            switch (t.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= MOD_CTRL; continue;
                case "alt": mods |= MOD_ALT; continue;
                case "shift": mods |= MOD_SHIFT; continue;
                case "win": case "windows": mods |= MOD_WIN; continue;
            }
            Keys k;
            if (!Enum.TryParse(t, true, out k)) return false;
            vk = (uint)(k & Keys.KeyCode);
        }
        return vk != 0;
    }
}
