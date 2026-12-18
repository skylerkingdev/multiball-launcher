using System.Diagnostics;
using Multiball.Core;
using Multiball.Launch;
using Multiball.Platform;

namespace Multiball.Tests;

public class FirewallTests
{
    const string Exe = @"C:\Users\x\AppData\Local\Multiball\app\current\multiball.exe";
    static string Rule(string action, string profiles = "", string app = Exe, string active = "TRUE", string proto = "6") =>
        $"v2.30|Action={action}|Active={active}|Dir=In|Protocol={proto}|{profiles}App={app}|Name=multiball|";

    [Fact]
    public void No_rule_means_phones_may_be_blocked() =>
        Assert.Equal(Firewall.State.NoRule, Firewall.Evaluate(new[] { Rule("Allow", app: @"C:\other.exe") }, Exe));

    [Fact]
    public void An_allow_rule_for_every_network_is_enough()
    {
        Assert.Equal(Firewall.State.Allowed, Firewall.Evaluate(new[] { Rule("Allow") }, Exe)); // no profile: all
        Assert.Equal(Firewall.State.Allowed, Firewall.Evaluate(new[] { Rule("Allow", "Profile=Private|Profile=Public|") }, Exe));
        Assert.Equal(Firewall.State.Allowed, Firewall.Evaluate(new[] { Rule("Allow", "Profile=Private|"), Rule("Allow", "Profile=Public|") }, Exe));
    }

    [Fact]
    public void A_rule_limited_to_the_local_subnet_still_allows() =>
        Assert.Equal(Firewall.State.Allowed, Firewall.Evaluate(new[] { Rule("Allow", "RA4=LocalSubnet|RA6=LocalSubnet|") }, Exe));

    [Fact]
    public void Private_only_is_not_enough_because_new_networks_are_public() =>
        Assert.Equal(Firewall.State.NoRule, Firewall.Evaluate(new[] { Rule("Allow", "Profile=Private|") }, Exe));

    [Fact]
    public void A_block_rule_wins_and_inactive_or_udp_rules_do_not_count()
    {
        Assert.Equal(Firewall.State.Blocked, Firewall.Evaluate(new[] { Rule("Allow"), Rule("Block", "Profile=Public|") }, Exe));
        Assert.Equal(Firewall.State.Allowed, Firewall.Evaluate(new[] { Rule("Allow"), Rule("Block", active: "FALSE") }, Exe));
        Assert.Equal(Firewall.State.NoRule, Firewall.Evaluate(new[] { Rule("Allow", proto: "17") }, Exe));
        Assert.Equal(Firewall.State.Allowed, Firewall.Evaluate(new[] { Rule("Allow", app: Exe.ToUpperInvariant()) }, Exe));
    }
}

[Collection("Steam")] // replaces Steam's lookups while it runs
public class SteamTests : IDisposable
{
    readonly Func<string?> _root = Steam.FindRoot;
    readonly Func<string, string?> _read = Steam.ReadText;
    public void Dispose() { Steam.FindRoot = _root; Steam.ReadText = _read; }

    const string Vdf = """
        "libraryfolders"
        {
            "0" { "path"  "D:\\Steam"  "apps" { "228980" "1" } }
            "1" { "path"  "E:\\SteamLibrary" }
        }
        """;

    static Profile Fx() => new()
    {
        Id = "fx",
        Fields =
        {
            new ProfileField { Id = "Steam", Kind = "file", Default = "C:/Program Files (x86)/Steam/steam.exe" },
            new ProfileField { Id = "SteamGames", Kind = "folder", Default = @"C:\Program Files (x86)\Steam\steamapps\common" },
        },
        Detect = { @"%SteamGames%\Pinball FX" },
    };

    [Fact]
    public void Every_library_folder_is_found()
    {
        Steam.FindRoot = () => @"D:\Steam";
        Steam.ReadText = p => p == @"D:\Steam\steamapps\libraryfolders.vdf" ? Vdf : null;
        Assert.Equal(new[] { @"D:\Steam\steamapps\common", @"E:\SteamLibrary\steamapps\common" }, Steam.GameFolders());
    }

    [Fact]
    public void A_game_in_another_library_is_found_and_steam_moves_with_its_folder()
    {
        Steam.FindRoot = () => @"D:\Steam";
        Steam.ReadText = p => p == @"D:\Steam\steamapps\libraryfolders.vdf" ? Vdf : null;
        var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"E:\SteamLibrary\steamapps\common\Pinball FX", @"D:\Steam\steam.exe" };
        var fields = ProfileSync.FieldsFor(Fx(), null, here.Contains);
        Assert.Equal(@"E:\SteamLibrary\steamapps\common", fields["SteamGames"]);
        Assert.Equal(@"D:\Steam\steam.exe", fields["Steam"]);
    }

    [Fact]
    public void Defaults_stay_when_steam_is_where_the_profile_says_or_not_installed()
    {
        Steam.FindRoot = () => null;
        var fields = ProfileSync.FieldsFor(Fx(), null, _ => false);
        Assert.Equal(@"C:\Program Files (x86)\Steam\steamapps\common", fields["SteamGames"]);
        Assert.Equal("C:/Program Files (x86)/Steam/steam.exe", fields["Steam"]);
    }
}

public class SmallEdgeCaseTests
{
    [Fact]
    public void Sdl_key_names_become_windows_keys()
    {
        Assert.Equal(0x1B, KeyNames.FromSdlName("Escape"));
        Assert.Equal(0x51, KeyNames.FromSdlName("Q"));
        Assert.Equal(0x35, KeyNames.FromSdlName("5"));
        Assert.Equal(0x74, KeyNames.FromSdlName("F5"));
        Assert.Equal(0x87, KeyNames.FromSdlName("F24"));
        Assert.Equal(0x67, KeyNames.FromSdlName("Keypad 7"));
        Assert.Equal(0xA1, KeyNames.FromSdlName("Right Shift"));
        Assert.Equal(0, KeyNames.FromSdlName("Pad a"));
    }

    [Fact]
    public void Links_and_launchers_need_a_process_to_watch()
    {
        Assert.NotNull(CustomGames.NeedsWatch("steam://rungameid/123", null));
        Assert.NotNull(CustomGames.NeedsWatch(@"C:\Games\Start.bat", ""));
        Assert.NotNull(CustomGames.NeedsWatch(@"""C:\Users\x\Desktop\Game.lnk""", null));
        Assert.Null(CustomGames.NeedsWatch("steam://rungameid/123", "game.exe"));
        Assert.Null(CustomGames.NeedsWatch(@"C:\Games\game.exe", null));
    }

    [Fact]
    public void A_cancelled_start_is_neither_a_play_nor_a_failure()
    {
        var lib = new Library(new LibraryData(), new StatsData());
        Assert.False(lib.Record("g", new LaunchResult(LaunchOutcome.Cancelled, 3, "start cancelled")));
        Assert.False(lib.Stats.Games.TryGetValue("g", out var s) && (s.Plays > 0 || s.FailuresInARow > 0));
    }

    [Fact]
    public void A_folder_is_deleted_once_the_program_running_from_it_has_ended()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mb-uninstall-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "current"));
        File.WriteAllText(Path.Combine(dir, "current", "x.txt"), "x");
        using var running = Process.Start(new ProcessStartInfo("ping.exe", "-n 3 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        AppFolder.DeleteAfterExit(dir, running.Id);
        Thread.Sleep(500);
        Assert.True(Directory.Exists(dir), "deleted before the program ended");
        var sw = Stopwatch.StartNew();
        while (Directory.Exists(dir) && sw.Elapsed.TotalSeconds < 30) Thread.Sleep(200);
        Assert.False(Directory.Exists(dir));
    }
}

public class LauncherEdgeTests
{
    static string FakeGame()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Multiball.sln"))) dir = dir.Parent;
        return Directory.GetFiles(Path.Combine(dir!.FullName, "tests", "Multiball.FakeGame", "bin"), "fakegame.exe", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).First();
    }

    // The time limit only ends a test that would never end: no result here depends on it, so it is generous (a build
    // server can stall for seconds while a freshly built fakegame.exe starts).
    static LaunchResult RunUntilEnd(Launcher l, Func<LaunchResult?> result, Action? whileStarting = null, double seconds = 60)
    {
        var sw = Stopwatch.StartNew();
        bool acted = false;
        while (result() == null && sw.Elapsed.TotalSeconds < seconds)
        {
            if (!acted && whileStarting != null && l.State == LaunchState.Starting && sw.Elapsed.TotalSeconds > 0.5) { whileStarting(); acted = true; }
            l.Tick();
            Thread.Sleep(10);
        }
        return result() ?? throw new TimeoutException();
    }

    [Fact]
    public void Exit_while_a_store_is_still_starting_the_game_cancels_at_once()
    {
        var game = FakeGame();
        var l = new Launcher(PlatformFactory.Create()) { PollMs = 20 };
        LaunchResult? r = null;
        l.Ended += x => r = x;
        l.Start(new LaunchSpec("t", "t", game, "no-window 3", Path.GetDirectoryName(game)!, "multiball-never-runs.exe", 30, 2, 2, 5, Array.Empty<string>()));
        var result = RunUntilEnd(l, () => r, whileStarting: l.RequestClose);
        Assert.Equal(LaunchOutcome.Cancelled, result.Outcome);
        Assert.False(result.Success);
        Assert.Equal(LaunchState.Idle, l.State);
    }

    // "Within seconds" is the recipe's MinRunTime. Here it is an hour or nothing, so the result is the same however
    // long this machine takes to start fakegame.exe: with the usual 5 s, a slow start on a build server made the
    // first test below a play.
    static LaunchResult RunWithoutAWindow(int minRunTime)
    {
        var game = FakeGame();
        var l = new Launcher(PlatformFactory.Create()) { PollMs = 20 };
        LaunchResult? r = null;
        l.Ended += x => r = x;
        l.Start(new LaunchSpec("t", "t", game, "no-window 0.3", Path.GetDirectoryName(game)!, null, 60, 2, 2, minRunTime, Array.Empty<string>()));
        return RunUntilEnd(l, () => r);
    }

    [Fact]
    public void A_program_gone_within_seconds_without_a_window_is_not_a_play()
    {
        var result = RunWithoutAWindow(minRunTime: 3600);
        Assert.Equal(LaunchOutcome.ClosedAtOnce, result.Outcome);
        Assert.Contains("watch", result.Message);
    }

    [Fact]
    public void A_program_without_a_window_that_ran_its_minimum_time_is_a_play()
    {
        var result = RunWithoutAWindow(minRunTime: 0);
        Assert.Equal(LaunchOutcome.Played, result.Outcome);
    }
}
