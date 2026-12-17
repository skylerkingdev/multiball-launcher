using System.Diagnostics;

namespace Multiball.Platform;

/// <summary>What differs per operating system. Windows is implemented first.</summary>
public interface IPlatform
{
    /// <summary>A visible top-level window of the process, or zero.</summary>
    IntPtr FindVisibleWindow(int pid);
    /// <summary>True if the window stopped processing messages ("not responding").</summary>
    bool IsHung(IntPtr window);
    /// <summary>Asks the process to close the normal way (WM_CLOSE to its top-level windows). Returns windows asked.</summary>
    int RequestClose(int pid);
    /// <summary>Lets a process we start take the foreground.</summary>
    void AllowForeground();
    /// <summary>Brings our window to the foreground; true if it is now the foreground window.</summary>
    bool TakeForeground(IntPtr window);
    IntPtr ForegroundWindow();
    /// <summary>Physical key state, also while our windows are hidden (virtual-key code on Windows).</summary>
    bool IsKeyDown(int key);
    /// <summary>"0x1234 (name pid)" for logs.</summary>
    string Describe(IntPtr window);
    Process? FindProcess(string exeName);
    /// <summary>Restarts or shuts down the machine now.</summary>
    void Power(bool restart);
    /// <summary>Master volume 0..1, or null if there is no audio device.</summary>
    float? GetVolume();
    void SetVolume(float level);
    /// <summary>Pixels of a screen area (desktop coordinates) as BGRA rows, top-down; null on failure.</summary>
    byte[]? CaptureScreen(int x, int y, int w, int h);
    /// <summary>When the process owning the visible window at a desktop point started; null if none or unknown.</summary>
    DateTime? WindowProcessStartedAt(int x, int y);
}

public static class PlatformFactory
{
    public static IPlatform Create() =>
        OperatingSystem.IsWindows() ? new WindowsPlatform() : throw new PlatformNotSupportedException("Only Windows is implemented so far");
}
