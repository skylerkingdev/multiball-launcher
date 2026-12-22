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

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    const uint GW_OWNER = 4, WM_CLOSE = 0x0010, GA_ROOT = 2;

    public DateTime? WindowProcessStartedAt(int x, int y)
    {
        var h = WindowFromPoint(new POINT { X = x, Y = y });
        if (h == IntPtr.Zero) return null;
        var root = GetAncestor(h, GA_ROOT);
        GetWindowThreadProcessId(root == IntPtr.Zero ? h : root, out var pid);
        try { using var p = Process.GetProcessById((int)pid); return p.StartTime; }
        catch { return null; } // gone, or a protected process
    }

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

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
    const uint SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr hWnd, int index);
    const int SW_HIDE = 0, GWL_EXSTYLE = -20, WS_EX_TOPMOST = 8;

    public IntPtr CoveringWindow(int pid, int x, int y, int w, int h)
    {
        var found = IntPtr.Zero;
        GetWindowThreadProcessId(GetForegroundWindow(), out var front);
        if (pid == 0 || front != pid) return found;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var p);
            if (p != pid || !IsWindowVisible(hwnd) || !GetWindowRect(hwnd, out var r)) return true;
            if (r.Left > x || r.Top > y || r.Right < x + w || r.Bottom < y + h) return true;
            found = hwnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    // Behind an always-on-top window ours would become always-on-top too: the top of the ordinary windows is behind it.
    public void ShowBehind(IntPtr window, IntPtr other, int x, int y, int w, int h)
    {
        bool onTop = (GetWindowLong(other, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        SetWindowPos(window, onTop ? IntPtr.Zero /* HWND_TOP */ : other, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public void Hide(IntPtr window) => ShowWindow(window, SW_HIDE);

    public bool IsKeyDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    public string Describe(IntPtr window)
    {
        if (window == IntPtr.Zero) return "none";
        GetWindowThreadProcessId(window, out var pid);
        string name;
        try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; } catch { name = "?"; }
        return $"0x{window:X} ({name} {pid})";
    }

    public void Power(bool restart)
    {
        // shutdown.exe enables the shutdown privilege itself; /f is not used so apps get to save.
        Process.Start(new ProcessStartInfo("shutdown.exe", restart ? "/r /t 0" : "/s /t 0") { UseShellExecute = false, CreateNoWindow = true });
    }

    public float? GetVolume()
    {
        try { var v = Endpoint(); if (v == null) return null; v.GetMasterVolumeLevelScalar(out var level); return level; }
        catch (Exception) { return null; }
    }

    public void SetVolume(float level)
    {
        try { Endpoint()?.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), Guid.Empty); } catch (Exception) { }
    }

    static IAudioEndpointVolume? Endpoint()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        if (enumerator.GetDefaultAudioEndpoint(0 /* render */, 1 /* multimedia */, out var device) != 0 || device == null) return null;
        var iid = typeof(IAudioEndpointVolume).GUID;
        device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var o);
        return o as IAudioEndpointVolume;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out uint count);
        int SetMasterVolumeLevel(float levelDb, Guid context);
        int SetMasterVolumeLevelScalar(float level, Guid context);
        int GetMasterVolumeLevel(out float levelDb);
        int GetMasterVolumeLevelScalar(out float level);
    }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bmi, uint usage);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
        public uint pad0, pad1, pad2, pad3; // room for the color table GetDIBits may write
    }

    public byte[]? CaptureScreen(int x, int y, int w, int h)
    {
        // A monitor in HDR: BitBlt would clip it at SDR white (blown-out pictures).
        if (HdrCapture.TryCapture(x, y, w, h) is { } hdr) return hdr;
        return CaptureScreenGdi(x, y, w, h);
    }

    /// <summary>The plain GDI capture (right for SDR monitors; clips an HDR one).</summary>
    public byte[]? CaptureScreenGdi(int x, int y, int w, int h)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            mem = CreateCompatibleDC(screen);
            bmp = CreateCompatibleBitmap(screen, w, h);
            old = SelectObject(mem, bmp);
            if (!BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020 /* SRCCOPY */ | 0x40000000 /* CAPTUREBLT */)) return null;
            SelectObject(mem, old); old = IntPtr.Zero;
            var bmi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            var bits = new byte[w * h * 4];
            return GetDIBits(screen, bmp, 0, (uint)h, bits, ref bmi, 0) == h ? bits : null;
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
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
