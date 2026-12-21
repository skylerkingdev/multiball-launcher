using Multiball.Core;

namespace Multiball.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "multiball-tests-" + Guid.NewGuid().ToString("N")[..8]);
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string rel, string content = "")
    {
        var p = System.IO.Path.Combine(Path, rel);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, content);
        return p;
    }
    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories)) System.IO.File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Path, true);
        }
        catch { }
    }
}

public class PlaceholderTests
{
    static readonly Dictionary<string, string> V = new(StringComparer.OrdinalIgnoreCase) { ["Table"] = "181", ["Mode"] = "" };

    [Fact] public void Replaces_case_insensitively() => Assert.Equal("-Table 181", Placeholders.Apply("-Table {table}", V));
    [Fact] public void Unknown_placeholder_throws() => Assert.Throws<PlaceholderException>(() => Placeholders.Apply("-Table {Tabel}", V));
    [Fact] public void Double_braces_are_literal() => Assert.Equal("{x} 181", Placeholders.Apply("{{x}} {Table}", V));
    [Fact] public void Empty_value_leaves_tidy_arguments() =>
        Assert.Equal("-applaunch 1 -Table 181 -GameMode", Placeholders.TidyArguments(Placeholders.Apply("-applaunch 1 -Table {Table} -GameMode {Mode}", V)));
}

public class LibraryTests
{
    static Library Make(TempDir t)
    {
        var data = new LibraryData();
        data.Recipes["vpx"] = new Recipe { Target = @"C:\VPX\vpx.exe", Arguments = "-Play \"{File}\"" };
        data.Recipes["fx"] = new Recipe
        {
            Target = "steam.exe", Arguments = "-applaunch 2328760 -Table {Table} -GameMode {Mode}",
            WatchProcess = "PinballFX-Win64-Shipping.exe", StartTimeout = 120, Defaults = { ["Mode"] = "" },
            Options = { new LaunchOption { Id = "pro", Name = "Pro", Values = { ["Mode"] = "Pro" } } },
        };
        data.Lists.Add(new GameList
        {
            Id = "vpx", Name = "VPX", Recipe = "vpx",
            Sources = { new FolderSource { Folder = t.Path, Pattern = "*.vpx", Exclude = { "_backup" } } },
        });
        data.Lists.Add(new GameList { Id = "fx", Name = "Pinball FX", Recipe = "fx" });
        data.Games.Add(new Game { Id = "fx:181", List = "fx", Name = "A Charlie Brown Christmas Pinball", Values = { ["Table"] = "181" } });
        return new Library(data, new StatsData());
    }

    [Fact]
    public void Scan_names_new_files_by_name_maker_and_year()
    {
        using var t = new TempDir();
        t.File(@"EM\Mata Hari (Bally 1977)\Mata Hari v2 (Bally 1977) VPW.vpx");
        var lib = Make(t);
        lib.Scan();
        var g = lib.Data.Games.Single(x => x.File != null);
        Assert.Equal(("Mata Hari v2", "Bally", 1977), (g.Name, g.Manufacturer, g.Year));
    }

    [Fact]
    public void Scan_finds_files_skips_excluded_and_marks_missing()
    {
        using var t = new TempDir();
        var a = t.File(@"EM\4 Queens\4 Queens.vpx");
        t.File(@"SS\AC-DC\AC-DC.vpx");
        t.File(@"_backup\Old\Old.vpx");
        var lib = Make(t);
        Assert.Equal((2, 0), lib.Scan());
        Assert.Equal(new[] { "4 Queens", "A Charlie Brown Christmas Pinball", "AC-DC" }, lib.Visible().Select(g => g.Name));
        lib.Data.Games.Single(g => g.Name == "4 Queens").Favorite = true; // user edit survives the rescan
        File.Delete(a);
        Assert.Equal((0, 1), lib.Scan());
        Assert.DoesNotContain(lib.Visible(), g => g.Name == "4 Queens");
        t.File(@"EM\4 Queens\4 Queens.vpx");
        lib.Scan();
        Assert.True(lib.Visible().Single(g => g.Name == "4 Queens").Favorite);
    }

    [Fact]
    public void Resolves_file_recipe()
    {
        using var t = new TempDir();
        var file = t.File(@"EM\4 Queens\4 Queens.vpx");
        var lib = Make(t);
        lib.Scan();
        var spec = lib.Resolve(lib.Visible("vpx").Single());
        Assert.Equal(@"C:\VPX\vpx.exe", spec.Target);
        Assert.Equal($"-Play \"{file}\"", spec.Arguments);
        Assert.Equal(@"C:\VPX", spec.WorkingDirectory);
        Assert.Null(spec.WatchProcess);
    }

    [Fact]
    public void Resolves_values_options_and_overrides()
    {
        using var t = new TempDir();
        var lib = Make(t);
        var game = lib.GetGame("fx:181")!;
        Assert.Equal("-applaunch 2328760 -Table 181 -GameMode", lib.Resolve(game).Arguments);
        var pro = lib.RecipeFor(game).Options.Single();
        Assert.Equal("-applaunch 2328760 -Table 181 -GameMode Pro", lib.Resolve(game, pro).Arguments);
        game.Override = new RecipeOverride { StartTimeout = 60 };
        Assert.Equal(60, lib.Resolve(game).StartTimeout);
        Assert.Equal("PinballFX-Win64-Shipping.exe", lib.Resolve(game).WatchProcess);
    }

    [Fact]
    public void Playlists_pick_from_all_games_and_hiding_takes_a_game_out_everywhere()
    {
        using var t = new TempDir();
        t.File(@"4 Queens\4 Queens.vpx");
        t.File(@"AC-DC\AC-DC.vpx");
        var lib = Make(t);
        lib.Scan();
        Assert.Equal(new[] { "4 Queens", "AC-DC" }, lib.Visible("vpx").Select(g => g.Name)); // All games: every table found
        var queens = lib.Visible("vpx").Single(g => g.Name == "4 Queens");
        var mix = new Playlist { Name = "Mix", Games = { queens.Id, "fx:181" } };
        Assert.Equal(2, lib.Visible(playlist: mix).Count);
        queens.Hidden = true;
        Assert.Single(lib.Visible("vpx"));
        Assert.Single(lib.Visible(playlist: mix));
    }
    [Fact]
    public void Three_failures_in_a_row_hide_a_game_and_a_play_resets_the_count()
    {
        using var t = new TempDir();
        var lib = Make(t);
        var fail = new LaunchResult(LaunchOutcome.Crashed, 1, "boom", 3);
        Assert.False(lib.Record("fx:181", fail));
        Assert.False(lib.Record("fx:181", new LaunchResult(LaunchOutcome.Played, 60, "played")));
        Assert.False(lib.Record("fx:181", fail));
        Assert.False(lib.Record("fx:181", fail));
        Assert.True(lib.Record("fx:181", fail));
        Assert.DoesNotContain(lib.Visible(), g => g.Id == "fx:181");
        Assert.Equal("boom", lib.StatsFor("fx:181").LastFailure);
    }
}

public class CollectionTests
{
    static Library Make(params string[] names)
    {
        var data = new LibraryData();
        data.Recipes["r"] = new Recipe { Target = "x.exe" };
        data.Lists.Add(new GameList { Id = "a", Name = "List A", Recipe = "r" });
        data.Lists.Add(new GameList { Id = "b", Name = "List B", Recipe = "r" });
        foreach (var n in names) data.Games.Add(new Game { Id = "a:" + n, List = "a", Name = n });
        return new Library(data, new StatsData());
    }

    [Fact]
    public void Helpers_come_from_the_list_unless_the_game_sets_its_own()
    {
        var lib = Make("Game");
        var game = lib.GetGame("a:Game")!;
        Assert.Empty(lib.Resolve(game).Helpers);
        lib.Data.Lists[0].Helpers.Add(new Helper { Target = @"C:\Tools\tool.exe", Arguments = "--table \"{Name}\"", CloseTarget = @"C:\Tools\quit.exe" });
        var h = Assert.Single(lib.Resolve(game).Helpers);
        Assert.Equal(("tool", @"C:\Tools\tool.exe", "--table \"Game\"", @"C:\Tools", @"C:\Tools\quit.exe"),
            (h.Name, h.Target, h.Arguments, h.WorkingDirectory, h.CloseTarget));
        Assert.False(h.KeepRunning);
        game.Override = new RecipeOverride { Helpers = new() }; // the game's own: none
        Assert.Empty(lib.Resolve(game).Helpers);
        game.Override.Helpers = null; // back to the list's
        Assert.Single(lib.Resolve(game).Helpers);
    }

    [Fact]
    public void Sorts_and_letters_ignore_a_leading_The()
    {
        var lib = Make("Zebra", "The Addams Family", "AC-DC", "1-2-3", "Black Knight");
        var games = lib.Visible();
        Assert.Equal(new[] { "1-2-3", "AC-DC", "The Addams Family", "Black Knight", "Zebra" }, games.Select(g => g.Name));
        Assert.Equal('#', Library.LetterOf(games[0]));
        Assert.Equal('A', Library.LetterOf(games[2]));
    }

    [Fact]
    public void Letter_jumps_move_by_group_and_wrap()
    {
        var lib = Make("Aa", "Ab", "Ba", "Bb", "Bc", "Ca");
        var g = lib.Visible();
        Assert.Equal(2, Library.JumpLetter(g, 0, 1));   // A -> B
        Assert.Equal(5, Library.JumpLetter(g, 3, 1));   // B -> C
        Assert.Equal(0, Library.JumpLetter(g, 5, 1));   // C -> A (wrap)
        Assert.Equal(2, Library.JumpLetter(g, 4, -1));  // inside B -> start of B
        Assert.Equal(0, Library.JumpLetter(g, 2, -1));  // start of B -> start of A
        Assert.Equal(5, Library.JumpLetter(g, 0, -1));  // start of A -> start of C (wrap)
    }

    [Fact]
    public void A_lists_playlists_open_on_its_start_here_playlist_or_on_all_games()
    {
        var lib = Make("One", "Two");
        lib.Data.Games.Add(new Game { Id = "b:x", List = "b", Name = "Other" });
        var first = new Playlist { Id = "p1", Name = "First", List = "a", Games = { "a:One" } };
        var second = new Playlist { Id = "p2", Name = "Second", List = "a", Games = { "a:Two" } };
        var inB = new Playlist { Id = "p3", Name = "In B", List = "b", Games = { "b:x" } };
        var across = new Playlist { Id = "mix", Name = "Mix", Games = { "a:One", "b:x" } };
        lib.Data.Playlists.AddRange(new[] { first, second, inB, across });
        string Start(string list) { var all = lib.Collections(); int i = Library.StartEntry(all, list); return i < 0 ? "" : all[i].Name; }

        // No playlist marked: All games.
        Assert.Equal("List A", Start("a"));
        Assert.Equal("List B", Start("b"));
        Assert.Equal("", Start("nope"));

        lib.SetStartHere(second, true);
        Assert.Equal("Second", Start("a"));
        Assert.Equal("List B", Start("b"));

        // One per list: marking another takes it off the first, and leaves other lists' alone.
        lib.SetStartHere(inB, true);
        lib.SetStartHere(first, true);
        Assert.True(first.StartHere);
        Assert.False(second.StartHere);
        Assert.True(inB.StartHere);
        Assert.Equal("First", Start("a"));
        Assert.Equal("In B", Start("b"));

        // A marked playlist that is not shown (nothing in it) does not count.
        first.Games.Clear();
        Assert.Equal("List A", Start("a"));

        lib.SetStartHere(inB, false);
        Assert.Equal("List B", Start("b"));

        // A playlist turned off is not on the menus, so the start is All games again; turned on, it is back.
        lib.SetStartHere(second, true);
        second.Off = true;
        Assert.DoesNotContain("Second", lib.Collections().Select(c => c.Name));
        Assert.Equal("List A", Start("a"));
        across.Off = true;
        Assert.DoesNotContain("Mix", lib.Collections().Select(c => c.Name));
        second.Off = across.Off = false;
        Assert.Equal("Second", Start("a"));
        Assert.Contains("Mix", lib.Collections().Select(c => c.Name));

        // A playlist across lists never has the mark.
        lib.SetStartHere(across, true);
        Assert.False(across.StartHere);
    }

    [Fact]
    public void Collections_list_builtins_lists_and_playlists_and_skip_empty_ones()
    {
        var lib = Make("One", "Two", "Three");
        lib.Data.Games.Add(new Game { Id = "b:x", List = "b", Name = "Other" });
        lib.Data.Playlists.Add(new Playlist { Id = "em", Name = "EM", List = "b", Games = { "b:x" } });
        lib.Data.Playlists.Add(new Playlist { Id = "mix", Name = "Mix", Games = { "a:One", "b:x" } });
        lib.Data.Playlists.Add(new Playlist { Id = "empty", Name = "Empty", Games = { "nope" } });
        Assert.Equal(new[] { "List A", "List B", "EM", "Mix" }, lib.Collections().Select(c => c.Name));

        lib.GetGame("a:Two")!.Favorite = true;
        lib.Record("a:One", new LaunchResult(LaunchOutcome.Played, 10, "played"));
        lib.Record("a:Three", new LaunchResult(LaunchOutcome.Played, 10, "played"));
        lib.Record("a:Three", new LaunchResult(LaunchOutcome.Played, 10, "played"));
        lib.GetGame("b:x")!.Favorite = true;
        var cols = lib.Collections();
        // Built-ins live inside each kind (list), and only hold that list's games.
        Assert.Equal(new[] { "List A", "Favorites", "Recently played", "Most played", "List B", "Favorites", "EM", "Mix" }, cols.Select(c => c.Name));
        Assert.Equal(new[] { "Two" }, lib.GamesIn(cols[1]).Select(g => g.Name));
        Assert.Equal(new[] { "Three", "One" }, lib.GamesIn(cols[3]).Select(g => g.Name));
        Assert.Equal(new[] { "Other" }, lib.GamesIn(cols[5]).Select(g => g.Name));
        Assert.Equal(new[] { 0, 1, 1, 1, 0, 1, 1, 0 }, cols.Select(c => c.Depth));
        Assert.All(cols.Where(c => c.Depth == 1), c => Assert.NotNull(c.ListId));

        // The layout can turn the built-ins off (as a cabinet that only wants its own playlists).
        lib.Data.Wheel.Favorites = lib.Data.Wheel.RecentlyPlayed = lib.Data.Wheel.MostPlayed = false;
        Assert.Equal(new[] { "List A", "List B", "EM", "Mix" }, lib.Collections().Select(c => c.Name));

        // A playlists-only game leaves its list's All games but stays in its playlists.
        var one = lib.GetGame("a:One")!;
        one.PlaylistsOnly = true;
        Assert.DoesNotContain(one, lib.GamesIn(lib.Collections().First(c => c.Name == "List A")));
        Assert.Contains(one, lib.GamesIn(lib.Collections().First(c => c.Name == "Mix")));
    }

    [Fact]
    public void Captures_are_the_only_pictures_and_can_be_retaken()
    {
        using var t = new TempDir();
        var lib = Make("Game");
        var game = lib.GetGame("a:Game")!;
        lib.CaptureFolder = System.IO.Path.Combine(t.Path, "captures");
        Assert.Empty(lib.CaptureNeeded(game)); // capturing is off until the user turns it on for the list
        lib.Data.Lists[0].Capture = true;
        Assert.Equal(new[] { "Playfield", "Backglass", "ScoreDisplay" }, lib.CaptureNeeded(game));
        Assert.Null(lib.FindCapture(game, MediaTypes.Playfield));

        var cap = lib.CapturePath(game, MediaTypes.Playfield)!;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cap)!);
        File.WriteAllText(cap, "png");
        lib.ClearMediaCache();
        Assert.Equal(cap, lib.FindCapture(game, MediaTypes.Playfield));
        Assert.Equal(new[] { "Backglass", "ScoreDisplay" }, lib.CaptureNeeded(game));
        // A picture run: retake asks for every screen; anyList works where the list has capture off.
        Assert.Equal(new[] { "Playfield", "Backglass", "ScoreDisplay" }, lib.CaptureNeeded(game, retake: true));
        lib.Data.Lists[0].Capture = false;
        Assert.Empty(lib.CaptureNeeded(game));
        Assert.Equal(new[] { "Backglass", "ScoreDisplay" }, lib.CaptureNeeded(game, anyList: true));
        lib.Data.Lists[0].Capture = true;

        game.NoCapture = true; // the game's switch hides its captures too
        lib.ClearMediaCache();
        Assert.Null(lib.FindCapture(game, MediaTypes.Playfield));
        Assert.Empty(lib.CaptureNeeded(game, anyList: true, retake: true)); // and is never captured, even by a run
        game.NoCapture = false;

        Assert.True(lib.DeleteCapture(game, MediaTypes.Playfield)); // retake
        Assert.False(File.Exists(cap));
        Assert.Null(lib.FindCapture(game, MediaTypes.Playfield));
        lib.Data.Lists[0].Capture = false;
        Assert.Empty(lib.CaptureNeeded(game));
    }
}
public class StoreTests
{
    [Fact]
    public void Round_trips_and_keeps_a_backup()
    {
        using var t = new TempDir();
        var folder = new DataFolder(t.Path);
        var lib = folder.Load();
        lib.Data.Lists.Add(new GameList { Id = "vpx", Name = "VPX", Recipe = "vpx" });
        folder.Save(lib);
        lib.Data.Lists[0].Name = "Visual Pinball";
        folder.Save(lib);
        Assert.Equal("Visual Pinball", new DataFolder(t.Path).Load().Data.Lists[0].Name);
        Assert.True(File.Exists(System.IO.Path.Combine(t.Path, "library.json.bak")));
    }

    [Fact]
    public void Corrupt_file_is_set_aside_and_the_backup_used()
    {
        using var t = new TempDir();
        var folder = new DataFolder(t.Path);
        var lib = folder.Load();
        lib.Data.Lists.Add(new GameList { Id = "vpx", Name = "First", Recipe = "vpx" });
        folder.Save(lib);
        lib.Data.Lists[0].Name = "Second";
        folder.Save(lib); // .bak now holds "First"
        File.WriteAllText(System.IO.Path.Combine(t.Path, "library.json"), "{ not json");
        var again = new DataFolder(t.Path);
        Assert.Equal("First", again.Load().Data.Lists[0].Name);
        Assert.Contains(again.LibraryStore.Problems, p => p.Contains("could not be used"));
        Assert.Single(Directory.GetFiles(t.Path, "library.json.bad-*"));
    }

    [Fact]
    public void Newer_schema_is_never_overwritten()
    {
        using var t = new TempDir();
        var path = System.IO.Path.Combine(t.Path, "library.json");
        File.WriteAllText(path, "{ \"schemaVersion\": 99, \"lists\": [] }");
        var folder = new DataFolder(t.Path);
        folder.Load();
        Assert.Single(Directory.GetFiles(t.Path, "library.json.newer-*"));
    }
}

public class ProtectedFileTests
{
    [Fact]
    public void Records_then_restores_and_keeps_read_only()
    {
        using var t = new TempDir();
        var ini = t.File(@"game\Settings.ini", "CabinetEnabled=True");
        File.SetAttributes(ini, FileAttributes.ReadOnly);
        var guard = new ProtectedFiles(System.IO.Path.Combine(t.Path, "protected"));
        Assert.Contains("recorded", guard.Check(new[] { ini }).Single());
        Assert.Empty(guard.Check(new[] { ini }));
        File.SetAttributes(ini, FileAttributes.Normal);
        File.WriteAllText(ini, "CabinetEnabled=False");
        File.SetAttributes(ini, FileAttributes.ReadOnly);
        Assert.Contains("restored", guard.Check(new[] { ini }).Single());
        Assert.Equal("CabinetEnabled=True", File.ReadAllText(ini));
        Assert.True(File.GetAttributes(ini).HasFlag(FileAttributes.ReadOnly));
    }
}
