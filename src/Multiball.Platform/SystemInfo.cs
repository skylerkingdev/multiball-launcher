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
    /// <summary>
    /// Whether Windows signs in by itself after a restart: the auto-logon switch (Autologon, netplwiz), or a cabinet
    /// whose only enabled local account is this one and has no password (Windows then signs it in on its own).
    /// </summary>
    public static bool AutoLogonEnabled()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon");
        if ((k?.GetValue("AutoAdminLogon") as string) == "1") return true;
        try { return OnlyEnabledLocalAccount(Environment.UserName) && HasBlankPassword(Environment.UserName); }
        catch (Exception) { return false; }
    }

    static bool OnlyEnabledLocalAccount(string user)
    {
        using var q = new ManagementObjectSearcher("SELECT Name FROM Win32_UserAccount WHERE LocalAccount = TRUE AND Disabled = FALSE");
        var names = q.Get().Cast<ManagementObject>().Select(o => o["Name"] as string).ToList();
        return names.Count == 1 && string.Equals(names[0], user, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tries an interactive logon with an empty password. Success, or "account restriction" (blank passwords are only
    /// allowed at the console), means the password is blank; a wrong password fails with "logon failure".
    /// </summary>
    static bool HasBlankPassword(string user)
    {
        const int Interactive = 2, Default = 0, AccountRestriction = 1327;
        if (LogonUser(user, ".", "", Interactive, Default, out var token)) { CloseHandle(token); return true; }
        return System.Runtime.InteropServices.Marshal.GetLastWin32Error() == AccountRestriction;
    }

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool LogonUser(string user, string domain, string password, int type, int provider, out IntPtr token);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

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
