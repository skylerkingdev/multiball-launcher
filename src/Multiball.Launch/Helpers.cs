using System.Diagnostics;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.Launch;

/// <summary>
/// Runs a game's helper programs (feedback, lighting or other tools set on its list or on the game): starts them before
/// the game and closes the ones it started once the game ends. A helper that was already running is left alone, both
/// ways. Closing runs on a worker thread so the wheel comes back at once.
/// </summary>
public sealed class HelperRunner
{
    readonly IPlatform _platform;
    readonly List<(HelperSpec Spec, Process Process)> _started = new();

    public HelperRunner(IPlatform platform) => _platform = platform;

    public void StartAll(IEnumerable<HelperSpec> helpers)
    {
        foreach (var h in helpers)
        {
            var exe = Path.GetFileNameWithoutExtension(h.Target);
            if (IsExecutable(h.Target) && Process.GetProcessesByName(exe).Length > 0)
            {
                Log.Info($"helper {h.Name}: already running, left as it is");
                continue;
            }
            try
            {
                var p = Process.Start(new ProcessStartInfo(h.Target, h.Arguments)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Directory.Exists(h.WorkingDirectory) ? h.WorkingDirectory : "",
                    WindowStyle = ProcessWindowStyle.Minimized,
                });
                Log.Info($"helper {h.Name}: started {h.Target} {h.Arguments}".TrimEnd());
                if (p != null && !h.KeepRunning) _started.Add((h, p));
                else p?.Dispose();
            }
            catch (Exception e) { Log.Warn($"helper {h.Name}: could not start {h.Target}: {e.Message}"); }
        }
    }

    /// <summary>Closes the helpers this runner started (in the background): their close command or a close request, then force.</summary>
    public void CloseAll()
    {
        if (_started.Count == 0) return;
        var list = _started.ToList();
        _started.Clear();
        Task.Run(() =>
        {
            foreach (var (h, p) in list)
            {
                try
                {
                    if (p.HasExited) { Log.Info($"helper {h.Name}: had already ended"); continue; }
                    if (h.CloseTarget != null)
                    {
                        using var c = Process.Start(new ProcessStartInfo(h.CloseTarget, h.CloseArguments) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                        Log.Info($"helper {h.Name}: asked to close with {h.CloseTarget} {h.CloseArguments}".TrimEnd());
                    }
                    else Log.Info($"helper {h.Name}: asked to close ({_platform.RequestClose(p.Id)} windows)");
                    if (!p.WaitForExit(h.CloseTimeout * 1000))
                    {
                        p.Kill(entireProcessTree: true);
                        Log.Warn($"helper {h.Name}: did not close within {h.CloseTimeout} s, ended");
                    }
                    else Log.Info($"helper {h.Name}: closed");
                }
                catch (Exception e) { Log.Warn($"helper {h.Name}: closing failed: {e.Message}"); }
                finally { p.Dispose(); }
            }
        });
    }

    static bool IsExecutable(string target) =>
        Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase) && !target.Contains("://");
}
