using System.Diagnostics;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.App;

// First run of the download (MultiballLauncher.exe), as Windows apps usually do it: it sets itself up for this user
// (no admin, no wizard) while its wheel is already up, then hands over to the installed copy: Start menu shortcuts
// (cabinet, desktop, companion), a desktop icon, an entry in Settings > Apps, self-updates, and on a cabinet the
// start with Windows. Run again later, the download just opens the installed copy. --portable skips all of it.
static partial class Program
{
    /// <summary>The one-file download: its code is inside the exe, so its .dll is not next to it (a folder build's is).</summary>
    static bool IsOneFile => !File.Exists(Path.Combine(AppContext.BaseDirectory, typeof(Program).Assembly.GetName().Name + ".dll"));

    static Task<string?>? _firstRun;

    static string ModeArg => _settings.Desktop ? "--desktop" : "--cabinet";

    /// <summary>The download run on a PC where Multiball Launcher is installed: opens that one. True if it did.</summary>
    static bool OpenInstalled(string[] args)
    {
        if (!IsOneFile || args.Contains("--portable")) return false;
        var watch = Path.Combine(Commands.CurrentDir(_folder), "multiball-watch.exe");
        if (!File.Exists(watch)) return false;
        if (Instance.IsRunning(Instance.AppMutex) || Instance.IsRunning(Instance.WatchMutex))
        {
            Log.Info("the download was run: Multiball Launcher is installed and already running");
            return true;
        }
        var mode = args.FirstOrDefault(a => a is "--desktop" or "--cabinet") ?? "";
        Process.Start(new ProcessStartInfo(watch, mode) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(watch) })?.Dispose();
        Log.Info("the download was run: started the installed Multiball Launcher");
        return true;
    }

    static void StartFirstRun(string[] args)
    {
        if (!IsOneFile || Updater.Installed || args.Contains("--portable") || _test != null) return;
        Log.Info($"first run of the download: setting up Multiball Launcher on this PC ({(_settings.Desktop ? "desktop" : "cabinet")} mode)");
        Toast("Setting up Multiball Launcher on this PC…", error: false);
        bool autostart = !_settings.Desktop; // a cabinet starts with Windows; a PC with a window does not
        _firstRun = Task.Run<string?>(() =>
        {
            try { return Commands.Install(_folder, autostart, start: false, fromSetup: true) == 0 ? null : "see the log"; }
            catch (Exception e) { return e.Message; }
        });
    }

    /// <summary>Set up: the installed copy takes over (it waits for this one to close), or the problem is shown.</summary>
    static void TickFirstRun()
    {
        if (_firstRun == null) return;
        if (!_firstRun.IsCompleted)
        {
            // It downloads this version's release (about 90 MB): keep saying so until it is done.
            if (Now - _toastAt > 3) Toast("Setting up Multiball Launcher on this PC… (a minute or two)", error: false);
            return;
        }
        var done = _firstRun;
        _firstRun = null;
        if (done.Result is { } problem)
        {
            Log.Warn($"setup failed: {problem}");
            Toast($"Could not set up Multiball Launcher ({problem}). It runs anyway; System > Status and upkeep > Updates > Install on this PC tries again.", error: true);
            return;
        }
        var watch = Path.Combine(Commands.CurrentDir(_folder), "multiball-watch.exe");
        try
        {
            Process.Start(new ProcessStartInfo(watch, $"{ModeArg} --restarting") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(watch) })?.Dispose();
            Log.Info("set up: the installed Multiball Launcher takes over");
            _exitCode = 0;
            _quit = true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Toast($"Set up, but could not start it: {e.Message}. Use the Multiball Launcher shortcut.", error: true);
        }
    }
}
