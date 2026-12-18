using System.Diagnostics;
using System.Text.Json;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.Watch;

/// <summary>
/// The supervisor: starts multiball.exe from its own folder and keeps it running. A crash or a frozen app
/// (no heartbeat for HangSeconds) gets a restart; 3 crashes within 10 minutes stop the loop and show the safe
/// screen (try again, restart the PC, Windows desktop, save a report). A user exit, a restart/shut down from the
/// System menu, or a stop request from the installer ends the supervisor too.
/// </summary>
static class Program
{
    const int HangSeconds = 45, StartGraceSeconds = 90, CrashLimit = 3;
    static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(10);
    static DataFolder _folder = null!;
    static string CrashFile => Path.Combine(_folder.Root, "crashes.txt");

    [STAThread]
    static int Main(string[] args)
    {
        _folder = new DataFolder(DataFolder.DefaultRoot());
        Log.Init(_folder.Logs, "watch");
        using var claim = Instance.Claim(Instance.WatchMutex, TimeSpan.FromSeconds(10));
        if (claim == null) { Log.Warn("another supervisor is running; this one exits"); return 0; }
        var app = Path.Combine(AppContext.BaseDirectory, "multiball.exe");
        if (!File.Exists(app)) { Log.Error($"{app} is missing"); return 1; }
        Log.Info($"supervisor {typeof(Program).Assembly.GetName().Version?.ToString(3)} starting {app}");
        using var stop = Instance.StopSignal();
        var extraArgs = string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));

        RepairCutShortSwitch();
        WaitForScreens(stop);
        bool afterCrash = false;
        while (true)
        {
            if (stop.WaitOne(0)) { Log.Info("asked to stop"); return 0; }
            var outcome = RunOnce(app, extraArgs + (afterCrash ? " --after-crash" : ""), stop);
            switch (outcome.Kind)
            {
                case Outcome.Done:
                    Log.Info($"app ended ({outcome.Text}); supervisor exits");
                    return 0;
                case Outcome.Restart:
                    Log.Info($"app ended ({outcome.Text}); starting it again");
                    afterCrash = false;
                    continue;
                case Outcome.Crashed:
                    if (RollBack(outcome.Text)) { afterCrash = true; continue; }
                    var recent = RecordCrash();
                    Log.Warn($"app {outcome.Text}; {recent} problem(s) in the last {CrashWindow.TotalMinutes:0} minutes");
                    if (recent >= CrashLimit)
                    {
                        Log.Error($"{CrashLimit} problems in {CrashWindow.TotalMinutes:0} minutes: not restarting; showing the safe screen");
                        var choice = SafeScreen.Show(outcome.Text, stop);
                        Log.Info($"safe screen: {choice}");
                        switch (choice)
                        {
                            case SafeChoice.TryAgain: ClearCrashes(); afterCrash = true; continue;
                            case SafeChoice.RestartPc: new WindowsPlatform().Power(restart: true); return 0;
                            default: return 0; // desktop, or asked to stop
                        }
                    }
                    afterCrash = true;
                    Thread.Sleep(2000);
                    continue;
            }
        }
    }

    enum Outcome { Done, Crashed, Restart }
    sealed record Result(Outcome Kind, string Text);

    static Result RunOnce(string app, string args, WaitHandle stop)
    {
        Process p;
        try { p = Process.Start(new ProcessStartInfo(app, args) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory })!; }
        catch (Exception e) { return new(Outcome.Crashed, $"could not be started: {e.Message}"); }
        using var _ = p;
        var started = Stopwatch.StartNew();
        Stopwatch? stopAsked = null;
        Instance.Heartbeat? beat = null;
        try
        {
            while (!p.WaitForExit(1000))
            {
                // The app stops by itself when asked (once no game runs); one that ignores it for long is frozen.
                if (stop.WaitOne(0)) stopAsked ??= Stopwatch.StartNew();
                if (stopAsked is { Elapsed.TotalSeconds: > 20 } && beat?.Age() is { TotalSeconds: > 10 })
                {
                    Log.Warn("app does not respond to the stop request: ending it");
                    try { p.Kill(entireProcessTree: false); } catch (Exception e) { Log.Warn($"kill failed: {e.Message}"); }
                    p.WaitForExit(10000);
                    return new(Outcome.Done, "ended for the stop request");
                }
                beat ??= Instance.Heartbeat.Open();
                var age = beat?.Age();
                bool hung = age == null ? started.Elapsed.TotalSeconds > StartGraceSeconds : age.Value.TotalSeconds > HangSeconds;
                if (!hung) continue;
                Log.Error(age == null ? $"app did not draw anything within {StartGraceSeconds} s: ending it" : $"app stopped responding ({age.Value.TotalSeconds:0} s without a frame): ending it");
                try { p.Kill(entireProcessTree: false); } catch (Exception e) { Log.Warn($"kill failed: {e.Message}"); } // never the game it started
                p.WaitForExit(10000);
                return new(Outcome.Crashed, "stopped responding");
            }
        }
        finally { beat?.Dispose(); }

        int code = p.ExitCode;
        // Windows ending the session (restart or shut down from the wheel, or anywhere else) ends the app before it can
        // say why: not a crash, nothing to restart and no update to roll back.
        if (EndedBySession(code)) return new(Outcome.Done, $"Windows is signing out or shutting down (0x{code:X8})");
        return code switch
        {
            ExitCodes.UserExit => new(Outcome.Done, "exit chosen in the System menu"),
            ExitCodes.Power => new(Outcome.Done, "restart or shut down chosen"),
            ExitCodes.Stopped => new(Outcome.Done, "stopped for an update or the installer"),
            ExitCodes.Restart => new(Outcome.Restart, "restart asked (from the companion, or for an update)"),
            ExitCodes.AlreadyRunning => new(Outcome.Done, "another Multiball Launcher was already running"),
            ExitCodes.Setup => new(Outcome.Crashed, "could not start (setup problem, see the log)"),
            ExitCodes.UpdateFailed => new(Outcome.Crashed, "could not show the wheel"),
            unchecked((int)0xE0434352) => new(Outcome.Crashed, "crashed (an error in Multiball Launcher, see the log)"),
            unchecked((int)0xC0000005) => new(Outcome.Crashed, "crashed (access violation, often a graphics driver)"),
            _ => new(Outcome.Crashed, $"ended unexpectedly (exit code 0x{code:X8})"),
        };
    }

    /// <summary>
    /// The app crashed or froze while an update was still unconfirmed (it confirms after a minute on the
    /// wheel). Point app\current back at the version that ran before, never install the failed one again, and say so on
    /// the companion's Problems page. True when it switched back.
    /// </summary>
    static bool RollBack(string what)
    {
        try
        {
            var state = UpdateState.Load(_folder);
            if (state.Pending is not { } p) return false;
            var appDir = Path.Combine(_folder.Root, "app");
            var previous = Path.Combine(appDir, p.Previous);
            var running = AppFolder.Active(appDir);
            // A switch cut short (app\current with no version marker) is repaired from the version before, or the
            // newest complete one.
            bool cut = running == null && AppFolder.NeedsRepair(appDir);
            var back = cut ? AppFolder.RepairSource(appDir, previous)
                : running != null && Path.GetFileName(running).Equals(p.Version, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(previous, "multiball.exe")) ? previous
                : null;
            if (back == null)
            {
                Log.Warn($"update {p.Version} unconfirmed but no way back to {p.Previous}; ignoring it");
                state.Pending = null;
                state.Save(_folder);
                return false;
            }
            AppFolder.Activate(appDir, back); // app\current holds the version before again (this supervisor's own files are set aside)
            // The data files as they were before the switch: the failed version may have saved them in a newer form,
            // which the version before would set aside and replace with empty ones.
            try
            {
                if (DataSnapshot.Restore(_folder, p.Version) is > 0 and var restored)
                    Log.Info($"put back {restored} data file(s) saved before the switch to {p.Version}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error($"data files from before {p.Version} not put back: {e.Message}"); }
            if (!state.Refused.Contains(p.Version)) state.Refused.Add(p.Version);
            state.Pending = null;
            var backName = Path.GetFileName(back.TrimEnd('\\'));
            state.LastProblem = cut
                ? $"The switch to {p.Version} was cut short and it {what}; Multiball Launcher repaired its program folder with {backName} and will not install {p.Version} again."
                : $"The update to {p.Version} {what}; Multiball Launcher went back to {p.Previous} and will not install {p.Version} again.";
            state.LastCheckUtc = DateTime.UtcNow;
            state.Save(_folder);
            ClearCrashes();
            Log.Error($"update {p.Version} {what}: rolled back to {backName}");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"rollback failed: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Before the app starts: an app\current left with no version marker (a switch cut short by a power cut or a
    /// crash) may hold files of two versions. It is made whole again from the version that ran before the switch, or
    /// the newest complete version, and the Problems page says so. Only for the installed copy.
    /// </summary>
    static void RepairCutShortSwitch()
    {
        try
        {
            var appDir = Path.Combine(_folder.Root, "app");
            var current = Path.GetFullPath(AppFolder.Current(appDir)).TrimEnd('\\');
            if (!Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\').Equals(current, StringComparison.OrdinalIgnoreCase)) return;
            if (!AppFolder.NeedsRepair(appDir)) return;
            var state = UpdateState.Load(_folder);
            var pending = state.Pending;
            var source = AppFolder.RepairSource(appDir, pending == null ? null : Path.Combine(appDir, pending.Previous));
            if (source == null) { Log.Error("app\\current is incomplete and no version folder can repair it"); return; }
            var name = Path.GetFileName(source.TrimEnd('\\'));
            Log.Warn($"app\\current was left half switched{(pending == null ? "" : $" (to {pending.Version})")}: repairing it from {name}");
            AppFolder.Activate(appDir, source);
            state.Pending = null; // the switch never finished: the update is not refused, it is installed again later
            state.LastProblem = pending == null
                ? $"Multiball Launcher's program folder was left incomplete; it was repaired with {name}."
                : $"The switch to {pending.Version} was cut short; Multiball Launcher repaired its program folder with {name} and will try the update again later.";
            state.LastCheckUtc = DateTime.UtcNow;
            state.Save(_folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"repairing app\\current failed: {e.Message}");
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

    /// <summary>
    /// The app was ended because Windows is shutting down or signing out: the exit codes Windows uses for that
    /// (0x40010004 ends processes at sign-out, 0xC000026B refuses to start one during it), or Windows says so.
    /// </summary>
    public static bool EndedBySession(int exitCode) =>
        exitCode is 0x40010004 or unchecked((int)0xC000026B) || GetSystemMetrics(0x2000 /* SM_SHUTTINGDOWN */) != 0;

    static int RecordCrash()
    {
        var now = DateTime.UtcNow;
        var recent = ReadCrashes().Where(t => now - t < CrashWindow).Append(now).ToList();
        try { File.WriteAllLines(CrashFile, recent.Select(t => t.ToString("O"))); } catch (IOException) { }
        return recent.Count;
    }

    static IEnumerable<DateTime> ReadCrashes()
    {
        if (!File.Exists(CrashFile)) return Array.Empty<DateTime>();
        return File.ReadAllLines(CrashFile)
            .Select(l => DateTime.TryParse(l, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.MinValue);
    }

    static void ClearCrashes()
    {
        try { File.Delete(CrashFile); } catch (IOException) { }
    }

    /// <summary>
    /// At sign-in a cabinet TV may still be waking up (e.g. by Wake-on-LAN). Starting before it is on the desktop puts
    /// the wheel on the wrong screens, so wait up to a minute for every recorded screen; then start with what there is.
    /// The app says which screen is missing and restarts by itself when it turns on.
    /// </summary>
    static void WaitForScreens(WaitHandle stop)
    {
        var wanted = RecordedScreens();
        if (wanted.Count == 0) return;
        var clock = Stopwatch.StartNew();
        bool told = false;
        while (clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            var current = Displays.Current();
            var present = current.Select(d => d.DevicePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = wanted.Where(w => !present.Contains(w.Path)).ToList();
            // As many screens as recorded also counts (a driver update can change the device paths).
            if (missing.Count == 0 || current.Count >= wanted.Count)
            {
                if (told) { Log.Info($"all {wanted.Count} screens there after {clock.Elapsed.TotalSeconds:0} s"); Thread.Sleep(3000); }
                return;
            }
            if (!told && clock.Elapsed.TotalSeconds >= 5)
            {
                Log.Info($"waiting for {string.Join(", ", missing.Select(m => m.Name))} before starting");
                told = true;
            }
            if (stop.WaitOne(1000)) return;
        }
        Log.Warn("missing screens after a minute; starting with what there is (the app restarts when they turn on)");
    }

    static List<(string Name, string Path)> RecordedScreens()
    {
        var list = new List<(string, string)>();
        try
        {
            var path = Path.Combine(_folder.Root, "settings.json");
            if (!File.Exists(path)) return list;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("desktop", out var desk) && desk.ValueKind == JsonValueKind.True) return list;
            if (doc.RootElement.TryGetProperty("screens", out var screens))
                foreach (var s in screens.EnumerateArray())
                    if (s.TryGetProperty("devicePath", out var p) && p.GetString() is { Length: > 0 } dp)
                        list.Add(($"{s.GetProperty("role").GetString()} ({s.GetProperty("name").GetString()})", dp));
        }
        catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { }
        return list;
    }

    /// <summary>The backglass screen from the app's settings (upright on a cabinet), else the primary screen.</summary>
    public static Rectangle SafeScreenBounds()
    {
        try
        {
            var path = Path.Combine(_folder.Root, "settings.json");
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("screens", out var screens))
                    foreach (var s in screens.EnumerateArray())
                        if (s.GetProperty("role").GetString() == "Backglass")
                            return new Rectangle(s.GetProperty("x").GetInt32(), s.GetProperty("y").GetInt32(), s.GetProperty("width").GetInt32(), s.GetProperty("height").GetInt32());
            }
        }
        catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { }
        return System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1280, 720);
    }
}
