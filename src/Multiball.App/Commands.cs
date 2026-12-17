using System.Diagnostics;
using System.Runtime.InteropServices;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.App;

/// <summary>
/// Command-line verbs (multiball.exe &lt;verb&gt;), the PinBot way: per-user install with no admin and no installer.
///   install [--no-autostart] [--no-start]   copy this build to app\&lt;version&gt;, point app\current at it,
///                                           Start menu and desktop shortcuts, start with Windows (Startup folder), start it
///   uninstall                               stop, remove shortcuts and app\ (library, media and logs stay)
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
                "install" => Install(folder, autostart: !args.Contains("--no-autostart"), start: !args.Contains("--no-start")),
                "uninstall" => Uninstall(folder),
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
        Console.WriteLine("multiball [--desktop] [--no-power]       run the frontend");
        Console.WriteLine("multiball install [--no-autostart] [--no-start]");
        Console.WriteLine("multiball uninstall | status | health | report");
        return 1;
    }

    public static string AppDir(DataFolder f) => Path.Combine(f.Root, "app");
    public static string CurrentDir(DataFolder f) => Path.Combine(AppDir(f), "current");
    public static string StartupShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Multiball Launcher.lnk");
    public static string MenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Multiball Launcher.lnk");
    /// <summary>On the desktop, to start Multiball again after closing it (Exit Multiball in the System menu).</summary>
    public static string DesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Multiball Launcher.lnk");
    static string Version => typeof(Commands).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    static int Install(DataFolder f, bool autostart, bool start)
    {
        var source = AppContext.BaseDirectory.TrimEnd('\\');
        if (!File.Exists(Path.Combine(source, "multiball-watch.exe")))
            throw new InvalidOperationException($"{source} has no multiball-watch.exe: install from a published build (tools\\Publish.ps1)");
        var target = Path.Combine(AppDir(f), Version);
        bool fromInstalled = string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)
                             || string.Equals(ResolveJunction(CurrentDir(f)), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase);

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
        SetJunction(CurrentDir(f), target);
        var watch = Path.Combine(CurrentDir(f), "multiball-watch.exe");
        RemoveOldShortcuts();
        CreateShortcut(MenuShortcut, watch, "Multiball Launcher: pinball cabinet frontend");
        CreateShortcut(DesktopShortcut, watch, "Start Multiball Launcher (the pinball cabinet frontend)");
        if (autostart) { CreateShortcut(StartupShortcut, watch, "Multiball Launcher: starts the cabinet frontend at sign-in"); Log.Info("Multiball Launcher starts when Windows signs in (Startup folder)"); }
        else if (File.Exists(StartupShortcut)) { File.Delete(StartupShortcut); Log.Info("start with Windows: off"); }
        Log.Info($"installed Multiball Launcher {Version}");
        if (start)
        {
            Process.Start(new ProcessStartInfo(watch) { UseShellExecute = true, WorkingDirectory = CurrentDir(f) })?.Dispose();
            Log.Info("started");
        }
        return 0;
    }

    static int Uninstall(DataFolder f)
    {
        if (!StopAll()) { Log.Error("Multiball Launcher is busy (a game is running): try again when it is back on the wheel"); return 1; }
        foreach (var s in new[] { StartupShortcut, MenuShortcut, DesktopShortcut })
            if (File.Exists(s)) { File.Delete(s); Log.Info($"removed {s}"); }
        RemoveOldShortcuts();
        var running = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\');
        if (Directory.Exists(AppDir(f)))
        {
            if (running.StartsWith(Path.GetFullPath(AppDir(f)), StringComparison.OrdinalIgnoreCase))
                Log.Warn($"run uninstall from a copy outside {AppDir(f)} to remove the program files (this one is running from there)");
            else
            {
                if (Directory.Exists(CurrentDir(f))) Directory.Delete(CurrentDir(f)); // the junction only, not its target
                Directory.Delete(AppDir(f), recursive: true);
                Log.Info($"removed {AppDir(f)}");
            }
        }
        Log.Info($"uninstalled; the library, media, captures and logs are still in {f.Root}");
        return 0;
    }

    static int Status(DataFolder f)
    {
        var current = ResolveJunction(CurrentDir(f));
        Console.WriteLine($"installed:      {(current != null ? Path.GetFileName(current) + "  (" + current + ")" : "no")}");
        Console.WriteLine($"this copy:      {Version}  ({AppContext.BaseDirectory.TrimEnd('\\')})");
        Console.WriteLine($"running:        app {(Instance.IsRunning(Instance.AppMutex) ? "yes" : "no")}, supervisor {(Instance.IsRunning(Instance.WatchMutex) ? "yes" : "no")}");
        Console.WriteLine($"start at login: {(File.Exists(StartupShortcut) ? "yes" : "no")}");
        Console.WriteLine($"auto-logon:     {(SystemInfo.AutoLogonEnabled() ? "on" : "off (Windows waits at the sign-in screen after a restart)")}");
        Console.WriteLine($"data:           {f.Root}");
        return 0;
    }

    static int HealthCommand(DataFolder f)
    {
        var lib = f.Load();
        var settings = AppSettingsStore.Load(f);
        var result = Health.Run(lib, settings, PlatformFactory.Create(), repair: false);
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

    /// <summary>The folder a junction points to (null if there is none).</summary>
    public static string? ResolveJunction(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists) return null;
        return info.LinkTarget is { } t ? Path.GetFullPath(t) : info.FullName;
    }

    // A directory junction needs no admin rights (unlike a symbolic link), and replacing it is one quick step.
    static void SetJunction(string link, string target)
    {
        if (Directory.Exists(link)) Directory.Delete(link); // removes the junction, never the target's files
        var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        if (p.ExitCode != 0 || !Directory.Exists(link)) throw new IOException($"could not link {link} to {target}");
    }

    /// <summary>Shortcuts named "Multiball.lnk" by versions before 0.6.4, now "Multiball Launcher.lnk".</summary>
    static void RemoveOldShortcuts()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
        {
            var old = Path.Combine(Environment.GetFolderPath(folder), "Multiball.lnk");
            if (File.Exists(old)) { File.Delete(old); Log.Info($"removed the old shortcut {old}"); }
        }
    }

    static void CreateShortcut(string path, string target, string description)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is not available");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = target;
            link.WorkingDirectory = Path.GetDirectoryName(target);
            link.Description = description;
            var exe = Path.Combine(Path.GetDirectoryName(target)!, "multiball.exe");
            if (File.Exists(exe)) link.IconLocation = exe + ",0";
            link.Save();
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}
