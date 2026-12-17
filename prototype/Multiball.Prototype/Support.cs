using System.Runtime.InteropServices;
using System.Text.Json;

namespace Multiball.Prototype;

sealed class Config
{
    public string TablesRoot { get; set; } = @"C:\vPinball\Tables 10.9";
    public string VpxExe { get; set; } = @"C:\dev\vpx-cabinet-plugins\vpx-test\VPinballX_BGFX64.exe";
    public string VpxPrefs { get; set; } = @"C:\dev\vpx-cabinet-plugins\vpx-test\prefs";
    public int PlayfieldRotation { get; set; } = 270; // degrees the portrait wheel is turned on the playfield window
    public bool Desktop { get; set; } // one window instead of all screens
    public string? StartWith { get; set; } // title to select at start
    public bool Test { get; set; }            // launch StartWith, close it, check input on return, exit
    public int CloseAfter { get; set; } = 25; // seconds the game runs in test mode
    public string CloseWith { get; set; } = "esc"; // esc | kill

    public static Config Load(string[] args)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "prototype.json");
        var cfg = File.Exists(path) ? JsonSerializer.Deserialize<Config>(File.ReadAllText(path)) ?? new Config() : new Config();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--desktop": cfg.Desktop = true; break;
                case "--rotation": cfg.PlayfieldRotation = int.Parse(args[++i]); break;
                case "--select": cfg.StartWith = args[++i]; break;
                case "--test": cfg.Test = true; cfg.StartWith = args[++i]; break;
                case "--close-after": cfg.CloseAfter = int.Parse(args[++i]); break;
                case "--close-with": cfg.CloseWith = args[++i]; break;
            }
        }
        return cfg;
    }
}

static class Log
{
    static readonly object Gate = new();
    static readonly string FilePath;
    static Log()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "logs");
        Directory.CreateDirectory(dir);
        FilePath = Path.Combine(dir, $"proto-{DateTime.Now:yyyyMMdd}.log");
    }
    public static void Write(string msg)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {msg}";
        lock (Gate) File.AppendAllText(FilePath, line + Environment.NewLine);
        Console.WriteLine(line);
    }
}

static class Win32
{
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    public const int ASFW_ANY = -1;
    public const int VK_ESCAPE = 0x1B;

    // A visible top-level window of the process, or zero.
    public static IntPtr FindVisibleWindow(int pid)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var p);
            if (p == pid && IsWindowVisible(h)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

    // Ask a process to close the way Windows does: WM_CLOSE to each of its unowned top-level windows.
    public static int PostClose(int pid)
    {
        int n = 0;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var p);
            if (p == pid && GetWindow(h, 4 /* GW_OWNER */) == IntPtr.Zero) { PostMessage(h, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero); n++; }
            return true;
        }, IntPtr.Zero);
        return n;
    }

    // A real key press: virtual key + scan code, held ~200 ms (what VPX and most games need).
    public static void TapKey(byte vk, byte scan, bool extended = false)
    {
        uint ext = extended ? 1u : 0u;
        keybd_event(vk, scan, ext, UIntPtr.Zero);
        Thread.Sleep(200);
        keybd_event(vk, scan, ext | 2u, UIntPtr.Zero);
    }

    public static string Describe(IntPtr h)
    {
        if (h == IntPtr.Zero) return "none";
        GetWindowThreadProcessId(h, out var pid);
        string name;
        try { name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { name = "?"; }
        return $"0x{h:X} ({name} {pid})";
    }

    // Take the foreground from another process: attach to the foreground thread's input, ALT tap as fallback.
    public static bool ForceForeground(IntPtr hwnd)
    {
        if (GetForegroundWindow() == hwnd) return true;
        var fg = GetForegroundWindow();
        uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _);
        uint me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        BringWindowToTop(hwnd);
        SetForegroundWindow(hwnd);
        if (attached) AttachThreadInput(me, fgThread, false);
        if (GetForegroundWindow() == hwnd) return true;
        keybd_event(0x12, 0x38, 0, UIntPtr.Zero);       // ALT down (scan code 0x38)
        keybd_event(0x12, 0x38, 2, UIntPtr.Zero);       // ALT up
        SetForegroundWindow(hwnd);
        return GetForegroundWindow() == hwnd;
    }
}
