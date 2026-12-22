using System.Diagnostics;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.Launch;

public enum LaunchState { Idle, Starting, Running, Playing }

/// <summary>
/// Starts one game and follows it to the end. Driven by Tick() from the UI thread (no threads of its own), so all
/// callbacks arrive on the caller's thread. Every path ends in Ended with a result: the wheel always comes back.
///   Starting  the target was started; waiting for the watched process (StartTimeout)
///   Running   the game process exists; waiting for its window
///   Playing   the game window is up (the UI hides itself here)
/// </summary>
public sealed class Launcher
{
    readonly IPlatform _platform;
    readonly Stopwatch _clock = new();
    readonly Stopwatch _closeAsked = new();
    readonly Stopwatch _hung = new();
    long _lastPoll = -1000;
    Process? _started, _watched;
    LaunchSpec? _spec;
    bool _forced, _hangKilled;
    double _runningAt;

    public LaunchState State { get; private set; } = LaunchState.Idle;
    public LaunchSpec? Current => _spec;
    public IntPtr GameWindow { get; private set; }
    /// <summary>The running game's process, or 0.</summary>
    public int GamePid => _watched?.Id ?? 0;
    public double Elapsed => _clock.Elapsed.TotalSeconds;
    /// <summary>Poll interval; tests use a shorter one.</summary>
    public int PollMs { get; set; } = 100;

    public event Action<LaunchState>? StateChanged;
    public event Action<LaunchResult>? Ended;

    public Launcher(IPlatform platform) => _platform = platform;

    public void Start(LaunchSpec spec)
    {
        if (State != LaunchState.Idle) throw new InvalidOperationException("A game is already running");
        _lateName = null; // a new start: nothing cancelled is waited for any more
        _spec = spec;
        _forced = _hangKilled = false;
        _watched = null;
        GameWindow = IntPtr.Zero;
        _closeAsked.Reset(); _hung.Reset();
        _clock.Restart();
        _lastPoll = -1000;
        Log.Info($"launch {spec.GameName}: {spec.Target} {spec.Arguments}");
        _platform.AllowForeground();
        try
        {
            _started = Process.Start(new ProcessStartInfo(spec.Target, spec.Arguments)
            {
                UseShellExecute = !IsExecutable(spec.Target), // URLs and documents go through the shell
                WorkingDirectory = Directory.Exists(spec.WorkingDirectory) ? spec.WorkingDirectory : "",
            });
        }
        catch (Exception e)
        {
            Finish(new LaunchResult(LaunchOutcome.FailedToStart, 0, $"could not start {spec.Target}: {e.Message}"));
            return;
        }
        SetState(LaunchState.Starting);
    }

    static bool IsExecutable(string target) => Path.GetExtension(target).ToLowerInvariant() is ".exe" or ".com";

    /// <summary>Exit pressed: ask the game to close, force it after the recipe's CloseTimeout.</summary>
    public void RequestClose()
    {
        if (State == LaunchState.Idle || _closeAsked.IsRunning) return;
        if (State == LaunchState.Starting) { Cancel(); return; }
        if (_watched == null) { ForceClose("closed before the game was running"); return; }
        int n = _platform.RequestClose(_watched.Id);
        Log.Info($"asked {_spec!.GameName} to close ({n} windows)");
        _closeAsked.Restart();
    }

    /// <summary>Exit held: end the game now.</summary>
    public void ForceClose(string why = "force closed")
    {
        if (State == LaunchState.Idle) return;
        if (State == LaunchState.Starting) { Cancel(); return; }
        Log.Info($"{why}: ending {_spec!.GameName}");
        _forced = true;
        Kill(_watched ?? _started);
    }

    // After a cancel the store (Steam) may still start the game: it is ended when it shows up, until the start timeout.
    string? _lateName;
    double _lateUntil;
    readonly Stopwatch _lateClock = new();

    /// <summary>
    /// Exit before the game was running (a store still starting it, a login or update dialog in the way): back to the
    /// wheel now. Our own program is ended; a store that was handed the start is left alone, and the game it starts
    /// late is ended when it appears.
    /// </summary>
    void Cancel()
    {
        var spec = _spec!;
        Log.Info($"{spec.GameName}: start cancelled after {Elapsed:0.0} s");
        if (spec.WatchProcess == null) Kill(_started);
        else { _lateName = spec.WatchProcess; _lateUntil = spec.StartTimeout; _latePolled = -1000; _lateClock.Restart(); }
        Finish(new LaunchResult(LaunchOutcome.Cancelled, Elapsed, "start cancelled"));
    }

    long _latePolled = -1000;

    void EndLateStart()
    {
        if (_lateName == null || _lateClock.ElapsedMilliseconds - _latePolled < 1000) return;
        _latePolled = _lateClock.ElapsedMilliseconds;
        if (_lateClock.Elapsed.TotalSeconds > _lateUntil) { _lateName = null; return; }
        if (_platform.FindProcess(_lateName) is { } p)
        {
            Log.Info($"{_lateName} started after its start was cancelled: ending it");
            Kill(p);
            p.Dispose();
            _lateName = null;
        }
    }

    static void Kill(Process? p)
    {
        try { if (p != null && !p.HasExited) p.Kill(entireProcessTree: true); } catch (Exception e) { Log.Warn($"kill failed: {e.Message}"); }
    }

    public void Tick()
    {
        if (State == LaunchState.Idle) { EndLateStart(); return; }
        if (_spec == null) return;
        long now = _clock.ElapsedMilliseconds;
        if (now - _lastPoll < PollMs) return;
        _lastPoll = now;
        var spec = _spec;

        if (State == LaunchState.Starting)
        {
            _watched = spec.WatchProcess == null ? _started : _platform.FindProcess(spec.WatchProcess);
            if (_watched != null && !SafeHasExited(_watched))
            {
                _runningAt = Elapsed;
                Log.Info($"{spec.GameName} running after {_runningAt:0.0} s (pid {_watched.Id})");
                SetState(LaunchState.Running);
            }
            else if (spec.WatchProcess == null && _started != null && SafeHasExited(_started))
            {
                Finish(Result(_started));
                return;
            }
            else if (Elapsed > spec.StartTimeout)
            {
                Kill(_started is { } s && spec.WatchProcess == null ? s : null);
                Finish(new LaunchResult(LaunchOutcome.StartTimeout, Elapsed, $"{spec.WatchProcess ?? spec.Target} did not start within {spec.StartTimeout} s"));
                return;
            }
            if (State == LaunchState.Starting) return;
        }

        var w = _watched!;
        if (SafeHasExited(w)) { Finish(Result(w)); return; }

        if (State == LaunchState.Running)
        {
            var hwnd = _platform.FindVisibleWindow(w.Id);
            if (hwnd != IntPtr.Zero)
            {
                GameWindow = hwnd;
                Log.Info($"{spec.GameName} window {_platform.Describe(hwnd)} after {Elapsed:0.0} s");
                SetState(LaunchState.Playing);
            }
        }
        else if (State == LaunchState.Playing && GameWindow != IntPtr.Zero)
        {
            if (_platform.IsHung(GameWindow))
            {
                if (!_hung.IsRunning) { _hung.Restart(); Log.Warn($"{spec.GameName} is not responding"); }
                else if (_hung.Elapsed.TotalSeconds > spec.HangTimeout && !_hangKilled)
                {
                    _hangKilled = true;
                    Log.Warn($"{spec.GameName} not responding for {spec.HangTimeout} s: ending it");
                    Kill(w);
                }
            }
            else _hung.Reset();
        }

        if (_closeAsked.IsRunning && _closeAsked.Elapsed.TotalSeconds > spec.CloseTimeout && !_forced)
            ForceClose($"still running {spec.CloseTimeout} s after the close request");
    }

    LaunchResult Result(Process p)
    {
        int? code = null;
        try { code = p.ExitCode; } catch { }
        double secs = Elapsed;
        if (_hangKilled) return new LaunchResult(LaunchOutcome.Hung, secs, $"not responding for {_spec!.HangTimeout} s, ended", code);
        if (_forced) return new LaunchResult(LaunchOutcome.ForceClosed, secs, "force closed", code);
        double ran = secs - _runningAt;
        if (code is { } c && c != 0 && ran < _spec!.MinRunTime && !_closeAsked.IsRunning)
            return new LaunchResult(LaunchOutcome.Crashed, secs, $"ended after {ran:0.0} s with exit code {c}", code);
        // Gone within seconds and never a window: not a game that was played. Usually a launcher that starts the real
        // program and exits (a store link, a .bat), which needs that program named as the one to watch.
        if (GameWindow == IntPtr.Zero && ran < _spec!.MinRunTime && !_closeAsked.IsRunning)
            return new LaunchResult(LaunchOutcome.ClosedAtOnce, secs,
                $"closed after {ran:0.0} s without showing a window. If it starts another program, name that program as the one to watch (the game's setup in the companion)", code);
        return new LaunchResult(LaunchOutcome.Played, secs, "played", code);
    }

    static bool SafeHasExited(Process p)
    {
        try { return p.HasExited; } catch { return true; }
    }

    void Finish(LaunchResult r)
    {
        var name = _spec?.GameName ?? "?";
        if (r.Success) Log.Info($"{name} ended: {r.Message} ({r.Seconds:0.0} s)");
        else Log.Warn($"{name} FAILED: {r.Outcome}: {r.Message}");
        _started?.Dispose();
        if (_watched != _started) _watched?.Dispose();
        _started = _watched = null;
        _closeAsked.Reset();
        SetState(LaunchState.Idle);
        Ended?.Invoke(r);
    }

    void SetState(LaunchState s)
    {
        State = s;
        StateChanged?.Invoke(s);
    }
}
