using System.Diagnostics;
using Multiball.Core;
using Multiball.Launch;
using Multiball.Platform;

namespace Multiball.Tests;

// Runs the real launcher against tests/Multiball.FakeGame on this machine (Windows).
public class LauncherTests
{
    static readonly string FakeGame = FindFakeGame();

    static string FindFakeGame()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Multiball.sln"))) dir = dir.Parent;
        var root = dir?.FullName ?? throw new InvalidOperationException("solution folder not found");
        return Directory.GetFiles(Path.Combine(root, "tests", "Multiball.FakeGame", "bin"), "fakegame.exe", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).First();
    }

    static LaunchSpec Spec(string args, string? watch = null, int startTimeout = 10, int closeTimeout = 2, int hangTimeout = 2, string? target = null, int minRunTime = 5) =>
        new("test:" + args, "fake " + args, target ?? FakeGame, args, Path.GetDirectoryName(FakeGame)!, watch, startTimeout, closeTimeout, hangTimeout, minRunTime);

    sealed class Run
    {
        public readonly Launcher L = new(PlatformFactory.Create()) { PollMs = 20 };
        public readonly List<LaunchState> States = new();
        public LaunchResult? Result;
        public Run() { L.StateChanged += States.Add; L.Ended += r => Result = r; }

        // The time limit only ends a test that would never end: no result depends on it, so it is generous (a build
        // server can stall for seconds while a freshly built fakegame.exe starts).
        public void Until(Func<bool> done, double seconds = 60)
        {
            var sw = Stopwatch.StartNew();
            while (!done())
            {
                if (sw.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"states: {string.Join(",", States)}");
                L.Tick();
                Thread.Sleep(10);
            }
        }
        public LaunchResult Finish(double seconds = 60) { Until(() => Result != null, seconds); return Result!; }
    }

    [Fact]
    public void Plays_and_ends_by_itself()
    {
        var r = new Run();
        r.L.Start(Spec("play 1.5"));
        var result = r.Finish();
        Assert.Equal(LaunchOutcome.Played, result.Outcome);
        Assert.Equal(new[] { LaunchState.Starting, LaunchState.Running, LaunchState.Playing, LaunchState.Idle }, r.States);
    }

    [Fact]
    public void Close_request_closes_the_game()
    {
        var r = new Run();
        r.L.Start(Spec("play"));
        r.Until(() => r.L.State == LaunchState.Playing);
        r.L.RequestClose();
        var result = r.Finish();
        Assert.Equal(LaunchOutcome.Played, result.Outcome);
    }

    [Fact]
    public void Game_ignoring_the_close_request_is_forced_after_the_timeout()
    {
        var r = new Run();
        r.L.Start(Spec("ignore-close", closeTimeout: 1));
        r.Until(() => r.L.State == LaunchState.Playing);
        var sw = Stopwatch.StartNew();
        r.L.RequestClose();
        var result = r.Finish();
        Assert.Equal(LaunchOutcome.ForceClosed, result.Outcome);
        // Not before the timeout. How long after it is this machine's speed, not the launcher's.
        Assert.True(sw.Elapsed.TotalSeconds >= 0.9, $"forced after {sw.Elapsed.TotalSeconds:0.00} s, before the 1 s timeout");
    }

    [Fact]
    public void Hung_game_is_ended()
    {
        var r = new Run();
        r.L.Start(Spec("hang 0.5", hangTimeout: 1));
        var result = r.Finish(); // Windows reports "not responding" after ~5 s without messages
        Assert.Equal(LaunchOutcome.Hung, result.Outcome);
        Assert.False(result.Success);
    }

    [Fact]
    public void Quick_crash_is_a_failure()
    {
        var r = new Run();
        // A crash is an early end (before MinRunTime) with an exit code. An hour here, so that a slow start of
        // fakegame.exe on a build server cannot turn it into a play.
        r.L.Start(Spec("crash 0.3", minRunTime: 3600));
        var result = r.Finish();
        Assert.Equal(LaunchOutcome.Crashed, result.Outcome);
        Assert.Equal(3, result.ExitCode);
    }

    [Fact]
    public void Missing_program_fails_to_start()
    {
        var r = new Run();
        r.L.Start(Spec("", target: @"C:\does\not\exist.exe"));
        Assert.Equal(LaunchOutcome.FailedToStart, r.Result!.Outcome);
        Assert.Equal(LaunchState.Idle, r.L.State);
    }

    [Fact]
    public void Watched_process_that_never_appears_times_out()
    {
        var r = new Run();
        r.L.Start(Spec("no-window 0.2", watch: "multiball-never-runs.exe", startTimeout: 1));
        var result = r.Finish();
        Assert.Equal(LaunchOutcome.StartTimeout, result.Outcome);
    }

    [Fact]
    public void Watches_a_named_process_started_by_a_launcher()
    {
        // The started process (cmd) only starts the game and exits at once, like steam.exe -applaunch.
        var r = new Run();
        r.L.Start(Spec($"/c start \"\" \"{FakeGame}\" play 1.5", watch: "fakegame.exe", target: Environment.GetEnvironmentVariable("ComSpec")));
        r.Until(() => r.L.State == LaunchState.Playing);
        Assert.Equal(LaunchOutcome.Played, r.Finish().Outcome);
    }

    [Fact]
    public void Force_close_ends_at_once()
    {
        var r = new Run();
        r.L.Start(Spec("ignore-close"));
        r.Until(() => r.L.State == LaunchState.Playing);
        r.L.ForceClose();
        Assert.Equal(LaunchOutcome.ForceClosed, r.Finish().Outcome);
    }

    [Fact]
    public void Closing_a_helper_ends_what_it_started()
    {
        // Like DOFLinx: the helper starts another program (a backglass) and quits on its close command without it.
        var before = Process.GetProcessesByName("fakegame").Select(p => p.Id).ToHashSet();
        // A copy of cmd under its own name: a helper whose program is already running is left alone.
        var cmd = Path.Combine(Path.GetTempPath(), "mb-helper-test.exe");
        File.Copy(Environment.GetEnvironmentVariable("ComSpec")!, cmd, overwrite: true);
        var helpers = new HelperRunner(PlatformFactory.Create());
        helpers.StartAll([new HelperSpec("tool", cmd, $"/c start \"\" \"{FakeGame}\" play 30 & ping -n 3 127.0.0.1 >nul", "", false, cmd, "/c exit", 5)]);
        int child = 0;
        var sw = Stopwatch.StartNew();
        while (child == 0 && sw.Elapsed.TotalSeconds < 60)
        {
            child = Process.GetProcessesByName("fakegame").Select(p => p.Id).FirstOrDefault(id => !before.Contains(id));
            Thread.Sleep(50);
        }
        Assert.NotEqual(0, child);
        helpers.CloseAll();
        sw.Restart();
        bool gone = false;
        while (!gone && sw.Elapsed.TotalSeconds < 60)
        {
            try { gone = Process.GetProcessById(child).HasExited; } catch (ArgumentException) { gone = true; }
            Thread.Sleep(100);
        }
        Assert.True(gone, "the program the helper started was left running");
    }

    [Fact]
    public void A_helper_still_closing_from_the_last_game_is_started_again_for_the_next()
    {
        const string name = "mb-helper-again";
        var cmd = Path.Combine(Path.GetTempPath(), name + ".exe");
        File.Copy(Environment.GetEnvironmentVariable("ComSpec")!, cmd, overwrite: true);
        // It takes its time to close after being asked: it ends by itself after about 2 seconds.
        var spec = new HelperSpec("tool", cmd, "/c ping -n 3 127.0.0.1 >nul", "", false, cmd, "/c exit", 30);
        var helpers = new HelperRunner(PlatformFactory.Create());
        helpers.StartAll([spec]);
        var first = Assert.Single(Running());
        helpers.CloseAll();
        helpers.StartAll([spec]); // the next game, at once
        Assert.NotEqual(first, Assert.Single(Running()));
        helpers.CloseAll();
        var sw = Stopwatch.StartNew();
        while (Running().Count > 0 && sw.Elapsed.TotalSeconds < 60) Thread.Sleep(50);
        Assert.Empty(Running());

        static List<int> Running() => Process.GetProcessesByName(name).Select(p => p.Id).ToList();
    }
}
