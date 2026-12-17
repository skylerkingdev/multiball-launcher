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

    static LaunchSpec Spec(string args, string? watch = null, int startTimeout = 10, int closeTimeout = 2, int hangTimeout = 2, string? target = null) =>
        new("test:" + args, "fake " + args, target ?? FakeGame, args, Path.GetDirectoryName(FakeGame)!, watch, startTimeout, closeTimeout, hangTimeout, 5, Array.Empty<string>());

    sealed class Run
    {
        public readonly Launcher L = new(PlatformFactory.Create()) { PollMs = 20 };
        public readonly List<LaunchState> States = new();
        public LaunchResult? Result;
        public Run() { L.StateChanged += States.Add; L.Ended += r => Result = r; }

        public void Until(Func<bool> done, double seconds = 20)
        {
            var sw = Stopwatch.StartNew();
            while (!done())
            {
                if (sw.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"states: {string.Join(",", States)}");
                L.Tick();
                Thread.Sleep(10);
            }
        }
        public LaunchResult Finish(double seconds = 20) { Until(() => Result != null, seconds); return Result!; }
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
        var result = r.Finish(5);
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
        var result = r.Finish(10);
        Assert.Equal(LaunchOutcome.ForceClosed, result.Outcome);
        Assert.InRange(sw.Elapsed.TotalSeconds, 0.9, 5);
    }

    [Fact]
    public void Hung_game_is_ended()
    {
        var r = new Run();
        r.L.Start(Spec("hang 0.5", hangTimeout: 1));
        var result = r.Finish(30); // Windows reports "not responding" after ~5 s without messages
        Assert.Equal(LaunchOutcome.Hung, result.Outcome);
        Assert.False(result.Success);
    }

    [Fact]
    public void Quick_crash_is_a_failure()
    {
        var r = new Run();
        r.L.Start(Spec("crash 0.3"));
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
        var result = r.Finish(5);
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
        Assert.Equal(LaunchOutcome.ForceClosed, r.Finish(5).Outcome);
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
        while (child == 0 && sw.Elapsed.TotalSeconds < 10)
        {
            child = Process.GetProcessesByName("fakegame").Select(p => p.Id).FirstOrDefault(id => !before.Contains(id));
            Thread.Sleep(50);
        }
        Assert.NotEqual(0, child);
        helpers.CloseAll();
        sw.Restart();
        bool gone = false;
        while (!gone && sw.Elapsed.TotalSeconds < 15)
        {
            try { gone = Process.GetProcessById(child).HasExited; } catch (ArgumentException) { gone = true; }
            Thread.Sleep(100);
        }
        Assert.True(gone, "the program the helper started was left running");
    }}
