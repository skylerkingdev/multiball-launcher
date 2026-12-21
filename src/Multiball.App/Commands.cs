using System.Diagnostics;
using System.Runtime.InteropServices;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.App;

/// <summary>
/// Command-line verbs (multiball.exe &lt;verb&gt;), the PinBot way: per-user install with no admin and no installer.
///   install [--no-autostart] [--no-start]   copy this build to app\&lt;version&gt;, point app\current at it,
///                                           Start menu and desktop shortcuts, start with Windows (Startup folder), start it
///   uninstall [--quiet]                     stop, remove shortcuts and app\ (library, media and logs stay); says so in a box
///   status                                  installed version, running, autostart, auto-logon
///   health                                  run the health check and print it
///   report                                  write a report zip (logs, settings, health, versions; no secrets)
/// </summary>
static class Commands
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    public static int Run(string[] args, DataFolder folder)
    {
        AttachConsole(-1); // print into the console we were started from (the app itself has no console window)
        Log.Written += line => Console.WriteLine(line);
        Console.WriteLine();
        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "install" => Install(folder, autostart: !args.Contains("--no-autostart"), start: !args.Contains("--no-start"),
                    desktop: ModeFrom(args), desktopIcon: !args.Contains("--no-desktop-icon")),
                "uninstall" => Uninstall(folder, args),
                "status" => Status(folder),
                "health" => HealthCommand(folder),
                "report" => ReportCommand(folder),
                _ => Usage(),
            };
        }
        catch (Exception e)
        {
            Log.Error($"{args[0]} failed: {e.Message}");
            return 1;
        }
    }

    static int Usage()
    {
        Console.WriteLine("multiball [--desktop] [--no-power] [--fps]  run the frontend");
        Console.WriteLine("multiball install [--mode cabinet|desktop] [--no-autostart] [--no-desktop-icon] [--no-start]");
        Console.WriteLine("multiball uninstall | status | health | report");
        return 1;
    }

    public static string AppDir(DataFolder f) => Path.Combine(f.Root, "app");
    public static string CurrentDir(DataFolder f) => Path.Combine(AppDir(f), "current");
    public static string StartupShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Multiball Launcher.lnk");
    public static string MenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Multiball Launcher (cabinet).lnk");
    public static string MenuDesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Multiball Launcher (desktop).lnk");
    public static string CompanionShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Multiball Launcher companion.url");
    /// <summary>On the desktop, to start Multiball again after closing it (Exit Multiball in the System menu).</summary>
    public static string DesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Multiball Launcher.lnk");
    static string Version => typeof(Commands).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>"--mode cabinet|desktop" from the install command line, or null.</summary>
    static bool? ModeFrom(string[] args)
    {
        int i = Array.IndexOf(args, "--mode");
        return i >= 0 && i + 1 < args.Length ? args[i + 1].ToLowerInvariant() switch { "desktop" => true, "cabinet" => false, _ => null } : null;
    }

    /// <param name="desktop">desktop mode (a window) or cabinet mode; null keeps the PC's mode</param>
    public static int Install(DataFolder f, bool autostart, bool start, bool? desktop = null, bool desktopIcon = true)
    {
        var source = AppContext.BaseDirectory.TrimEnd('\\');
        if (!File.Exists(Path.Combine(source, "multiball-watch.exe")))
        {
            Log.Error("install from the folder build (the setup or the portable zip): multiball-watch.exe is not next to this copy");
            return 1;
        }
        if (desktop is { } d)
        {
            var settings = AppSettingsStore.Load(f);
            settings.Desktop = d;
            settings.ModeChosen = true;
            AppSettingsStore.Save(f, settings);
            Log.Info($"mode: {(d ? "desktop" : "cabinet")}");
        }
        return InstallFrom(f, source, autostart, start, desktopIcon);
    }

    static int InstallFrom(DataFolder f, string source, bool autostart, bool start, bool desktopIcon = true)
    {
        var target = Path.Combine(AppDir(f), Version);
        bool Is(string? a, string b) => a != null && string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        bool fromCurrent = Is(source, CurrentDir(f));
        bool fromInstalled = fromCurrent || Is(source, target) || Is(AppFolder.Active(AppDir(f)), source);

        if (!StopAll()) { Log.Error("Multiball Launcher is busy (a game is running): try again when it is back on the wheel"); return 1; }
        if (!fromInstalled)
        {
            // Copy into a temporary folder first, then move it in place: a half copy never becomes a version.
            var temp = target + ".installing";
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
            CopyDir(source, temp);
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(temp, target);
            Log.Info($"copied version {Version} to {target}");
        }
        // The program runs from app\current, a fixed folder (see AppFolder); app\<version> stays as the copy to go back to.
        if (!fromCurrent) { AppFolder.Activate(AppDir(f), target); AppFolder.CleanUp(AppDir(f)); }
        var watch = Path.Combine(CurrentDir(f), "multiball-watch.exe");
        MakeShortcuts(f, autostart, desktopIcon);
        RegisterApp(f, Version);
        Log.Info($"installed Multiball Launcher {Version}");
        if (start)
        {
            Process.Start(new ProcessStartInfo(watch) { UseShellExecute = true, WorkingDirectory = CurrentDir(f) })?.Dispose();
            Log.Info("started");
        }
        return 0;
    }

    static int Uninstall(DataFolder f, string[] args)
    {
        if (!StopAll())
        {
            Log.Error("Multiball Launcher is busy (a game is running): try again when it is back on the wheel");
            if (!args.Contains("--quiet"))
                MessageBoxW(IntPtr.Zero, "Multiball Launcher is busy: a game is running. Close the game, then uninstall again.", "Multiball Launcher", 0x30 /* MB_ICONWARNING */);
            return 1;
        }
        foreach (var s in new[] { StartupShortcut, MenuShortcut, MenuDesktopShortcut, CompanionShortcut, DesktopShortcut })
            if (File.Exists(s)) { File.Delete(s); Log.Info($"removed {s}"); }
        RemoveOldShortcuts();
        try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); } catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        RemoveFirewallRule(quiet: args.Contains("--quiet"));
        var running =Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\');
        if (Directory.Exists(AppDir(f)))
        {
            if (AppFolder.IsLink(AppDir(f)) && !running.StartsWith(Path.GetFullPath(CurrentDir(f)), StringComparison.OrdinalIgnoreCase))
                Directory.Delete(CurrentDir(f)); // an older install's junction: the link only
            if (running.StartsWith(Path.GetFullPath(AppDir(f)), StringComparison.OrdinalIgnoreCase))
            {
                // Settings > Apps runs this copy, from the folder being removed: it goes once this copy has ended.
                AppFolder.DeleteAfterExit(AppDir(f), Environment.ProcessId);
                Log.Info($"{AppDir(f)} is removed once this copy has closed");
            }
            else
            {
                Directory.Delete(AppDir(f), recursive: true);
                Log.Info($"removed {AppDir(f)}");
            }
        }
        Log.Info($"uninstalled; the library, media, captures and logs are still in {f.Root}");
        if (!args.Contains("--quiet"))
            MessageBoxW(IntPtr.Zero, $"Multiball Launcher is uninstalled.\n\nYour games, pictures and settings are kept in\n{f.Root}\nso a new install picks them up. Delete that folder to remove them too.",
                "Multiball Launcher", 0x40 /* MB_ICONINFORMATION */);
        return 0;
    }

    /// <summary>
    /// The firewall rule the setup or "Let phones connect" made: removing it needs admin, so Windows asks once (UAC).
    /// Declining only leaves the rule; quiet uninstalls never ask.
    /// </summary>
    static void RemoveFirewallRule(bool quiet)
    {
        const string rule = "Multiball Launcher";
        if (!Firewall.HasRule(rule)) return;
        if (quiet) { Log.Info($"the firewall rule \"{rule}\" is left (a quiet uninstall does not ask Windows for permission)"); return; }
        var error = Firewall.Remove(rule);
        Log.Info(error == null ? $"removed the firewall rule \"{rule}\"" : $"the firewall rule \"{rule}\" is left: {error}");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    static int Status(DataFolder f)
    {
        var current = AppFolder.Active(AppDir(f));
        Console.WriteLine($"installed:      {(current != null ? Path.GetFileName(current) + "  (" + current + ")" : "no")}");
        Console.WriteLine($"this copy:      {Version}  ({AppContext.BaseDirectory.TrimEnd('\\')})");
        Console.WriteLine($"running:        app {(Instance.IsRunning(Instance.AppMutex) ? "yes" : "no")}, supervisor {(Instance.IsRunning(Instance.WatchMutex) ? "yes" : "no")}");
        Console.WriteLine($"start at login: {(File.Exists(StartupShortcut) ? "yes" : "no")}");
        Console.WriteLine($"auto-logon:     {(SystemInfo.AutoLogonEnabled(f.Root) ? "on" : "off (Windows waits at the sign-in screen after a restart)")}");
        Console.WriteLine($"data:           {f.Root}");
        return 0;
    }

    static int HealthCommand(DataFolder f)
    {
        var lib = f.Load();
        var settings = AppSettingsStore.Load(f);
        var result = Health.Run(lib, settings);
        Health.Save(f, result);
        foreach (var item in result.Items) Console.WriteLine($"{item.Status,-9} {item.Area,-10} {item.Message}");
        return result.Items.Any(i => i.Status == HealthStatus.NeedsUser) ? 2 : 0;
    }

    static int ReportCommand(DataFolder f)
    {
        var zip = Report.Write(f);
        Console.WriteLine($"report written: {zip}");
        return 0;
    }

    /// <summary>Stops the supervisor and the app (each finishes cleanly). False if the app is busy with a game.</summary>
    public static bool StopAll()
    {
        if (!Instance.IsRunning(Instance.AppMutex) && !Instance.IsRunning(Instance.WatchMutex)) return true;
        Log.Info("stopping the running Multiball Launcher");
        // The signal stays set until both are gone: the supervisor (also in its safe screen) and the app watch it.
        using var e = Instance.StopSignal();
        e.Set();
        var until = DateTime.UtcNow.AddSeconds(15);
        while ((Instance.IsRunning(Instance.AppMutex) || Instance.IsRunning(Instance.WatchMutex)) && DateTime.UtcNow < until) Thread.Sleep(200);
        e.Reset();
        return !Instance.IsRunning(Instance.AppMutex) && !Instance.IsRunning(Instance.WatchMutex);
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(from, file);
            if (rel.StartsWith("logs", StringComparison.OrdinalIgnoreCase)) continue;
            var dest = Path.Combine(to, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    /// <summary>
    /// Shortcuts named "Multiball.lnk" by versions before 0.6.4, and the Start menu's "Multiball Launcher.lnk" from
    /// before 0.9.29 (now "Multiball Launcher (cabinet)" beside "(desktop)").
    /// </summary>
    static void RemoveOldShortcuts()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
        {
            var old = Path.Combine(Environment.GetFolderPath(folder), "Multiball.lnk");
            if (File.Exists(old)) { File.Delete(old); Log.Info($"removed the old shortcut {old}"); }
        }
        var menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Multiball Launcher.lnk");
        if (File.Exists(menu)) { File.Delete(menu); Log.Info($"removed the old shortcut {menu}"); }
    }

    /// <summary>
    /// Two ways to start it, as Big Picture has: cabinet mode (full screen on the cabinet's screens) and desktop mode
    /// (a window), plus the companion. The desktop icon and the start with Windows use this PC's mode.
    /// </summary>
    /// <param name="autostart">start with Windows; null leaves it as it is</param>
    /// <param name="desktopIcon">the desktop icon; null keeps it if there is one</param>
    static void MakeShortcuts(DataFolder f, bool? autostart, bool? desktopIcon = null)
    {
        var watch = Path.Combine(CurrentDir(f), "multiball-watch.exe");
        RemoveOldShortcuts();
        var settings = AppSettingsStore.Load(f);
        CreateShortcut(MenuShortcut, watch, "Multiball Launcher in cabinet mode: full screen on the cabinet's screens", "--cabinet");
        CreateShortcut(MenuDesktopShortcut, watch, "Multiball Launcher in desktop mode: the wheel in a window", "--desktop");
        CreateCompanionLink(CompanionShortcut, Fixed.CompanionPort, Path.Combine(CurrentDir(f), "multiball.exe"));
        // The desktop icon opens it the way it was last used (no mode of its own); starting with Windows is for a
        // cabinet, so that one is cabinet mode.
        if (desktopIcon == true || (desktopIcon == null && File.Exists(DesktopShortcut))) CreateShortcut(DesktopShortcut, watch, "Start Multiball Launcher");
        else if (desktopIcon == false && File.Exists(DesktopShortcut)) File.Delete(DesktopShortcut);
        if (autostart == true) { CreateShortcut(StartupShortcut, watch, "Multiball Launcher: starts the cabinet frontend at sign-in", "--cabinet"); Log.Info("Multiball Launcher starts in cabinet mode when Windows signs in (Startup folder)"); }
        else if (autostart == false && File.Exists(StartupShortcut)) { File.Delete(StartupShortcut); Log.Info("start with Windows: off"); }
        // Left as it is: brought up to this install, with the mode it names (none when the companion's switch made it).
        else if (autostart == null && File.Exists(StartupShortcut)) CreateShortcut(StartupShortcut, watch, "Multiball Launcher: starts at sign-in", ShortcutArguments(StartupShortcut) ?? "--cabinet");
    }

    /// <summary>What a shortcut passes to its program; null when it cannot be read.</summary>
    internal static string? ShortcutArguments(string path)
    {
        try
        {
            if (Type.GetTypeFromProgID("WScript.Shell") is not { } type) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            try { return (string?)shell.CreateShortcut(path).Arguments; }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return null; }
    }

    /// <summary>Starts in cabinet mode when Windows signs in, or no longer does.</summary>
    /// <param name="shortcut">the shortcut in the Startup folder (another place in tests)</param>
    public static void StartWithWindows(DataFolder f, bool on, string? shortcut = null)
    {
        shortcut ??= StartupShortcut;
        // No mode is named: it starts in the mode it was last used in (the setup's own choice names cabinet mode).
        if (on) CreateShortcut(shortcut, Path.Combine(CurrentDir(f), "multiball-watch.exe"), "Multiball Launcher: starts at sign-in", "");
        else if (File.Exists(shortcut)) File.Delete(shortcut);
    }

    /// <summary>
    /// An installed copy starting: keeps its Settings → Apps entry on this version, and gives installs from before
    /// 0.9.29 (one Start menu shortcut, or a cabinet one without "(cabinet)") the current shortcuts once.
    /// </summary>
    public static void InstalledStart(DataFolder f)
    {
        RegisterApp(f, Version);
        if (!File.Exists(MenuShortcut) || !File.Exists(MenuDesktopShortcut))
        {
            try { MakeShortcuts(f, autostart: null); Log.Info("added the cabinet, desktop and companion shortcuts"); }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or COMException) { Log.Warn($"shortcuts: {e.Message}"); }
        }
    }

    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MultiballLauncher";

    /// <summary>
    /// The entry in Settings → Apps (per user, no admin): name, version, icon, and Uninstall running
    /// "multiball.exe uninstall" (the library, media and settings stay). Updated with each version that starts.
    /// </summary>
    public static void RegisterApp(DataFolder f, string version)
    {
        try
        {
            var current = CurrentDir(f);
            var exe = Path.Combine(current, "multiball.exe");
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(UninstallKey);
            k.SetValue("DisplayName", "Multiball Launcher");
            k.SetValue("DisplayVersion", version);
            k.SetValue("Publisher", "Multiball Launcher");
            k.SetValue("DisplayIcon", exe + ",0");
            k.SetValue("InstallLocation", AppDir(f));
            k.SetValue("UninstallString", $"\"{exe}\" uninstall");
            k.SetValue("URLInfoAbout", "https://github.com/skylerkingdev/multiball-launcher");
            k.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
            if (k.GetValue("InstallDate") == null) k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Log.Warn($"could not list Multiball Launcher in Settings > Apps: {e.Message}");
        }
    }

    /// <summary>
    /// A Start menu link that opens the companion in the browser on this PC (paired like any other device: the code
    /// shows on the wheel). Not made when the companion is off.
    /// </summary>
    static void CreateCompanionLink(string path, int port, string iconExe)
    {
        if (port <= 0) { if (File.Exists(path)) File.Delete(path); return; }
        File.WriteAllText(path, $"[InternetShortcut]\r\nURL=http://localhost:{port}/\r\n" +
            (File.Exists(iconExe) ? $"IconFile={iconExe}\r\nIconIndex=0\r\n" : ""));
    }

    static void CreateShortcut(string path, string target, string description, string arguments = "")
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is not available");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = target;
            link.Arguments = arguments;
            link.WorkingDirectory = Path.GetDirectoryName(target);
            link.Description = description;
            var exe = Path.Combine(Path.GetDirectoryName(target)!, "multiball.exe");
            if (File.Exists(exe)) link.IconLocation = exe + ",0";
            link.Save();
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}
