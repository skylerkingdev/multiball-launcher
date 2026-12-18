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

    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint mapType);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameTextW(int lParam, StringBuilder name, int size);
}
