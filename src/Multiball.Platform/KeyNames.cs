using System.Runtime.InteropServices;
using System.Text;

namespace Multiball.Platform;

/// <summary>Names for Windows virtual-key codes, for the Take pictures key (read with GetAsyncKeyState during games).</summary>
public static class KeyNames
{
    static readonly Dictionary<int, string> Known = new()
    {
        [0xB0] = "Media next track", [0xB1] = "Media previous track", [0xB2] = "Media stop", [0xB3] = "Media play/pause",
        [0xAD] = "Mute", [0xAE] = "Volume down", [0xAF] = "Volume up",
        [0x13] = "Pause", [0x91] = "Scroll Lock", [0x2C] = "Print Screen", [0x90] = "Num Lock",
        [0x2D] = "Insert", [0x2E] = "Delete", [0x24] = "Home", [0x23] = "End", [0x21] = "Page Up", [0x22] = "Page Down",
        [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down", [0x20] = "Space", [0x0D] = "Enter",
        [0x08] = "Backspace", [0x09] = "Tab", [0x1B] = "Esc",
    };

    /// <summary>"Media next track", "F9", "Scroll Lock", "Q"; "none" for 0.</summary>
    public static string Name(int vk)
    {
        if (vk == 0) return "none";
        if (Known.TryGetValue(vk, out var known)) return known;
        if (vk is >= 0x70 and <= 0x87) return $"F{vk - 0x6F}";
        if (vk is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69) return $"Keypad {vk - 0x60}";
        uint scan = MapVirtualKeyW((uint)vk, 0);
        if (scan != 0)
        {
            var sb = new StringBuilder(64);
            if (GetKeyNameTextW((int)(scan << 16), sb, sb.Capacity) > 0) return sb.ToString();
        }
        return $"Key {vk:X2}";
    }

    /// <summary>
    /// Keys that cannot be the Take pictures key: mouse buttons, and Shift, Ctrl and Alt (flippers and magna saves on
    /// most cabinets, pressed all game long).
    /// </summary>
    public static bool Usable(int vk) => vk is > 0x07 and not (>= 0x10 and <= 0x12) and not (>= 0xA0 and <= 0xA5) and not 0x5B and not 0x5C;

    static readonly Dictionary<string, int> FromSdl = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Escape"] = 0x1B, ["Backspace"] = 0x08, ["Return"] = 0x0D, ["Space"] = 0x20, ["Tab"] = 0x09,
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
        ["Left Shift"] = 0xA0, ["Right Shift"] = 0xA1, ["Left Ctrl"] = 0xA2, ["Right Ctrl"] = 0xA3, ["Left Alt"] = 0xA4, ["Right Alt"] = 0xA5,
        ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Home"] = 0x24, ["End"] = 0x23, ["Insert"] = 0x2D, ["Delete"] = 0x2E,
        ["CapsLock"] = 0x14, ["ScrollLock"] = 0x91, ["Pause"] = 0x13, ["PrintScreen"] = 0x2C, ["Numlock"] = 0x90, ["NumLockClear"] = 0x90,
        ["Keypad Enter"] = 0x0D, ["Keypad +"] = 0x6B, ["Keypad -"] = 0x6D, ["Keypad *"] = 0x6A, ["Keypad /"] = 0x6F, ["Keypad ."] = 0x6E,
        ["-"] = 0xBD, ["="] = 0xBB, ["["] = 0xDB, ["]"] = 0xDD, [";"] = 0xBA, ["'"] = 0xDE, [","] = 0xBC, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0, ["\\"] = 0xDC,
        ["Menu"] = 0x5D, ["Application"] = 0x5D,
        ["AudioNext"] = 0xB0, ["AudioPrev"] = 0xB1, ["AudioStop"] = 0xB2, ["AudioPlay"] = 0xB3, ["Mute"] = 0xAD, ["VolumeDown"] = 0xAE, ["VolumeUp"] = 0xAF,
    };

    /// <summary>The Windows virtual-key code for an SDL key name ("Left Shift", "Q", "F5", "Keypad 7"); 0 if unknown.</summary>
    public static int FromSdlName(string name)
    {
        if (FromSdl.TryGetValue(name, out var vk)) return vk;
        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0])) return char.ToUpperInvariant(name[0]);
        if (name.Length is 2 or 3 && (name[0] is 'F' or 'f') && int.TryParse(name[1..], out var f) && f is >= 1 and <= 24) return 0x6F + f;
        if (name.StartsWith("Keypad ", StringComparison.OrdinalIgnoreCase) && name.Length == 8 && char.IsAsciiDigit(name[7])) return 0x60 + (name[7] - '0');
        return 0;
    }

    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint mapType);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameTextW(int lParam, StringBuilder name, int size);
}
