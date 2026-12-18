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
    /// <param name="cacheDir">
    /// Where the answer of the blank-password check is kept (the data folder): the logon attempt is made at most once
    /// per Windows start, since each one is a failed sign-in in the security log when the account has a password.
    /// </param>
    public static bool AutoLogonEnabled(string? cacheDir = null)
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon");
        if ((k?.GetValue("AutoAdminLogon") as string) == "1") return true;
        try { return OnlyEnabledLocalAccount(Environment.UserName) && BlankPasswordOncePerBoot(Environment.UserName, cacheDir); }
        catch (Exception) { return false; }
    }

    const string BlankPasswordCache = "blank-password-check.txt";

    /// <summary>When Windows last started, to the minute (from the time since boot, which sleep does not stop).</summary>
    public static DateTime BootTimeUtc()
    {
        var t = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
        return new DateTime(t.Ticks - t.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
    }

    static bool BlankPasswordOncePerBoot(string user, string? cacheDir)
    {
        var boot = BootTimeUtc();
        // The account by a hash of its name: the file says nothing about who uses the PC.
        var account = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(user.ToLowerInvariant())))[..16];
        var key = $"{boot:O}|{account}";
        var file = cacheDir == null ? null : Path.Combine(cacheDir, BlankPasswordCache);
        if (ReadCachedAnswer(file, key, boot) is { } cached) return cached;
        bool blank = HasBlankPassword(user);
        if (file != null)
            try { File.WriteAllText(file, $"{key}\n{(blank ? "blank" : "set")}\n"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return blank;
    }

    /// <summary>The cached answer for this boot and user; a boot time a minute off (rounding) still counts.</summary>
    public static bool? ReadCachedAnswer(string? file, string key, DateTime boot)
    {
        try
        {
            if (file == null || !File.Exists(file)) return null;
            var lines = File.ReadAllLines(file);
            if (lines.Length < 2) return null;
            var parts = lines[0].Split('|');
            var wanted = key.Split('|');
            if (parts.Length != 2 || parts[1] != wanted[1]) return null;
            if (!DateTime.TryParse(parts[0], null, System.Globalization.DateTimeStyles.RoundtripKind, out var at) || Math.Abs((at - boot).TotalMinutes) > 2) return null;
            return lines[1].Trim() switch { "blank" => true, "set" => false, _ => null };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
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
