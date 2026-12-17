using System.Diagnostics;
using System.Management;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Multiball.Platform;

/// <summary>A USB device as Windows sees it.</summary>
public sealed record UsbDevice(string InstanceId, string Name, string Status);

/// <summary>Read-only facts about the machine for the health check and reports, plus USB device restarts.</summary>
[SupportedOSPlatform("windows")]
public static class SystemInfo
{
    public static bool AutoLogonEnabled()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon");
        return (k?.GetValue("AutoAdminLogon") as string) == "1";
    }

    public static string WindowsVersion()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return $"{k?.GetValue("ProductName")} {k?.GetValue("DisplayVersion")} build {k?.GetValue("CurrentBuild")}.{k?.GetValue("UBR")}";
    }

    public static List<string> GpuDrivers()
    {
        var list = new List<string>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController");
            foreach (var o in s.Get()) list.Add($"{o["Name"]} driver {o["DriverVersion"]}");
        }
        catch (ManagementException e) { list.Add($"(could not read: {e.Message})"); }
        return list;
    }

    /// <summary>Present USB devices whose instance id starts with "USB\VID_xxxx&amp;PID_yyyy" for any of the given ids.</summary>
    public static List<UsbDevice> FindUsb(IEnumerable<string> vidPids)
    {
        var wanted = vidPids.Select(v => @"USB\" + v.ToUpperInvariant()).ToList();
        var found = new List<UsbDevice>();
        using var s = new ManagementObjectSearcher(@"SELECT PNPDeviceID, Name, Status FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB\\VID_%'");
        foreach (var o in s.Get())
        {
            var id = (o["PNPDeviceID"] as string ?? "").ToUpperInvariant();
            // The parent device (USB\VID_x&PID_y\serial), not its interfaces (…&MI_00).
            if (wanted.Any(w => id.StartsWith(w + @"\", StringComparison.Ordinal)))
                found.Add(new UsbDevice(id, o["Name"] as string ?? "?", o["Status"] as string ?? "?"));
        }
        return found;
    }

    /// <summary>Restarts a device (pnputil). Needs administrator rights; false if that or the restart failed.</summary>
    public static bool RestartDevice(string instanceId)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("pnputil.exe", $"/restart-device \"{instanceId}\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            p.WaitForExit(20000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Free bytes on the drive holding the path; null if unknown.</summary>
    public static long? FreeSpace(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace; }
        catch (Exception) { return null; }
    }
}
