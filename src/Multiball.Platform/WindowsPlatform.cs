using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Multiball.Platform;

[SupportedOSPlatform("windows")]
public sealed class WindowsPlatform : IPlatform
{
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    const uint GW_OWNER = 4, WM_CLOSE = 0x0010;

    public IntPtr FindVisibleWindow(int pid)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var p);
            if (p == pid && IsWindowVisible(h) && GetWindow(h, GW_OWNER) == IntPtr.Zero) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public bool IsHung(IntPtr window) => window != IntPtr.Zero && IsHungAppWindow(window);

    // Visible windows first (what a player closes); hidden helper windows only if the game shows none, since closing
    // those can end a process abruptly instead of through its normal exit.
    public int RequestClose(int pid)
    {
        var visible = new List<IntPtr>();
        var hidden = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var p);
            if (p == pid && GetWindow(h, GW_OWNER) == IntPtr.Zero) (IsWindowVisible(h) ? visible : hidden).Add(h);
            return true;
        }, IntPtr.Zero);
        var targets = visible.Count > 0 ? visible : hidden;
        foreach (var h in targets) PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        return targets.Count;
    }

    public void AllowForeground() => AllowSetForegroundWindow(-1 /* ASFW_ANY */);

    // Another process may hold the foreground lock after a game: attach to its input queue, and fall back to an ALT
    // tap, which Windows treats as user input and which lifts the lock.
    public bool TakeForeground(IntPtr window)
    {
        if (GetForegroundWindow() == window) return true;
        var fg = GetForegroundWindow();
        uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _);
        uint me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        BringWindowToTop(window);
        SetForegroundWindow(window);
        if (attached) AttachThreadInput(me, fgThread, false);
        if (GetForegroundWindow() == window) return true;
        keybd_event(0x12, 0x38, 0, UIntPtr.Zero);
        keybd_event(0x12, 0x38, 2, UIntPtr.Zero);
        SetForegroundWindow(window);
        return GetForegroundWindow() == window;
    }

    public IntPtr ForegroundWindow() => GetForegroundWindow();

    public bool IsKeyDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    public string Describe(IntPtr window)
    {
        if (window == IntPtr.Zero) return "none";
        GetWindowThreadProcessId(window, out var pid);
        string name;
        try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; } catch { name = "?"; }
        return $"0x{window:X} ({name} {pid})";
    }

    public Process? FindProcess(string exeName)
    {
        var name = Path.GetFileNameWithoutExtension(exeName);
        var all = Process.GetProcessesByName(name);
        var first = all.OrderBy(p => { try { return p.StartTime; } catch { return DateTime.MaxValue; } }).FirstOrDefault();
        foreach (var p in all) if (p != first) p.Dispose();
        return first;
    }
}
