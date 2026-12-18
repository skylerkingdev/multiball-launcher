using System.IO.MemoryMappedFiles;
using System.Runtime.Versioning;

namespace Multiball.Platform;

/// <summary>Exit codes the app uses to tell the supervisor what happened.</summary>
public static class ExitCodes
{
    /// <summary>The user chose Exit Multiball: the supervisor stops too.</summary>
    public const int UserExit = 0;
    /// <summary>A start problem the user must fix (no games, no screens): counted like a crash.</summary>
    public const int Setup = 1;
    /// <summary>The --test self-test failed.</summary>
    public const int TestFailed = 2;
    /// <summary>Another Multiball is already running: this one did nothing.</summary>
    public const int AlreadyRunning = 3;
    /// <summary>Restart or shut down was chosen: the supervisor stops (Windows is going down).</summary>
    public const int Power = 10;
    /// <summary>Asked to stop through the stop signal (an update or the installer).</summary>
    public const int Stopped = 11;
    /// <summary>Restart Multiball now (asked from the companion); the supervisor starts it again at once.</summary>
    public const int Restart = 12;
    /// <summary>A version just installed by an update does not work here (its wheel drew nothing): roll it back.</summary>
    public const int UpdateFailed = 13;
}

/// <summary>
/// One running copy and the signals between the app, the supervisor and installers, all per Windows
/// session: a mutex per role, a stop event, and a heartbeat (the app's last frame time) the supervisor reads to
/// notice a frozen app.
/// </summary>
[SupportedOSPlatform("windows")]
public static class Instance
{
    public const string AppMutex = @"Local\Multiball.app";
    public const string WatchMutex = @"Local\Multiball.watch";
    public const string StopEvent = @"Local\Multiball.stop";
    const string HeartbeatName = @"Local\Multiball.heartbeat";

    /// <summary>Owns the named mutex, waiting up to <paramref name="wait"/> for a previous owner to exit. Null if another keeps it.</summary>
    public static IDisposable? Claim(string name, TimeSpan wait = default)
    {
        var m = new Mutex(false, name);
        try
        {
            if (m.WaitOne(wait)) return new Owned(m);
        }
        catch (AbandonedMutexException) { return new Owned(m); } // the previous owner died holding it: ours now
        m.Dispose();
        return null;
    }

    public static bool IsRunning(string name)
    {
        if (!Mutex.TryOpenExisting(name, out var m)) return false;
        m.Dispose();
        return true;
    }

    /// <summary>A signal another process sets to ask the app to stop (when no game runs).</summary>
    public static EventWaitHandle StopSignal() => new(false, EventResetMode.ManualReset, StopEvent);

    /// <summary>Asks a running app to stop and waits for it. True when none runs afterwards.</summary>
    public static bool RequestStop(TimeSpan wait)
    {
        if (!IsRunning(AppMutex)) return true;
        using var e = StopSignal();
        e.Set();
        var until = DateTime.UtcNow + wait;
        while (IsRunning(AppMutex) && DateTime.UtcNow < until) Thread.Sleep(200);
        e.Reset();
        return !IsRunning(AppMutex);
    }

    /// <summary>
    /// Written by the app every frame; read by the supervisor. Bytes 8-15 hold the beat's time on Windows' unbiased
    /// interrupt clock (100 ns since boot, not counting sleep), which a clock change or a time sync cannot move. Bytes
    /// 0-7 keep the wall-clock time for supervisors of 0.9.50 and earlier, which read only that (one is still running
    /// while an update starts the new app); a supervisor reading an app of 0.9.50 or earlier falls back to it.
    /// </summary>
    public sealed class Heartbeat : IDisposable
    {
        readonly MemoryMappedFile _map;
        readonly MemoryMappedViewAccessor _view;

        Heartbeat(MemoryMappedFile map) { _map = map; _view = map.CreateViewAccessor(0, 16); }

        public static Heartbeat Create(string name = HeartbeatName) => new(MemoryMappedFile.CreateOrOpen(name, 16));

        /// <summary>Null when no app has created the heartbeat yet.</summary>
        public static Heartbeat? Open(string name = HeartbeatName)
        {
            try { return new Heartbeat(MemoryMappedFile.OpenExisting(name)); }
            catch (FileNotFoundException) { return null; }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool QueryUnbiasedInterruptTime(out long time);

        /// <summary>Windows' unbiased interrupt time: 100 ns units since boot, sleep left out, never set back.</summary>
        static long Clock() => QueryUnbiasedInterruptTime(out var t) ? t : 0;

        public void Beat()
        {
            _view.Write(0, DateTime.UtcNow.Ticks);
            _view.Write(8, Clock());
        }

        /// <summary>Time since the last beat; null if the app never beat.</summary>
        public TimeSpan? Age()
        {
            long beat = _view.ReadInt64(8);
            if (beat != 0 && Clock() is var now and not 0) return TimeSpan.FromTicks(Math.Max(0, now - beat));
            long ticks = _view.ReadInt64(0);
            return ticks == 0 ? null : DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc);
        }

        public void Dispose() { _view.Dispose(); _map.Dispose(); }
    }

    sealed class Owned(Mutex m) : IDisposable
    {
        public void Dispose()
        {
            try { m.ReleaseMutex(); } catch (ApplicationException) { }
            m.Dispose();
        }
    }
}
