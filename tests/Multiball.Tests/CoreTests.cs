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
            Media = { @"{Folder}\medias\({Type}) {FileName}.*" },
        });
        data.Lists.Add(new GameList { Id = "fx", Name = "Pinball FX", Recipe = "fx", Media = { System.IO.Path.Combine(t.Path, "fxmedia", "({Type}) {Name}.*") } });
        data.Games.Add(new Game { Id = "fx:181", List = "fx", Name = "A Charlie Brown Christmas Pinball", Values = { ["Table"] = "181" } });
        return new Library(data, new StatsData());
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
    public void Finds_media_by_pattern()
    {
        using var t = new TempDir();
        t.File(@"EM\4 Queens\4 Queens.vpx");
        var wheel = t.File(@"EM\4 Queens\medias\(Wheel) 4 Queens.png");
        var fxWheel = t.File(@"fxmedia\(Wheel) A Charlie Brown Christmas Pinball.jpg");
        var lib = Make(t);
        lib.Scan();
        Assert.Equal(wheel, lib.FindMedia(lib.Visible("vpx").Single(), "Wheel"));
        Assert.Null(lib.FindMedia(lib.Visible("vpx").Single(), "Backglass"));
        Assert.Equal(fxWheel, lib.FindMedia(lib.GetGame("fx:181")!, "Wheel"));
    }

    [Fact]
    public void Playlists_mix_lists_and_follow_tags()
    {
        using var t = new TempDir();
        t.File(@"EM\4 Queens\4 Queens.vpx");
        var lib = Make(t);
        lib.Scan();
        var queens = lib.Visible("vpx").Single();
        queens.Tags.Add("EM");
        var favorites = new Playlist { Name = "Favorites", Games = { queens.Id, "fx:181" } };
        Assert.Equal(2, lib.Visible(playlist: favorites).Count);
        Assert.Single(lib.Visible(playlist: new Playlist { Name = "EM", List = "vpx", Tag = "em" }));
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
    public void Collections_list_builtins_lists_and_playlists_and_skip_empty_ones()
    {
        var lib = Make("One", "Two", "Three");
        lib.Data.Games.Add(new Game { Id = "b:x", List = "b", Name = "Other", Tags = { "EM" } });
        lib.Data.Playlists.Add(new Playlist { Id = "em", Name = "EM", List = "b", Tag = "EM" });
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

        // A playlists-only game leaves its list's own entry but stays in its playlists.
        var mix = lib.Collections().First(c => c.Name == "Mix");
        var one = lib.GetGame("a:One")!;
        one.PlaylistsOnly = true;
        Assert.DoesNotContain(one, lib.GamesIn(lib.Collections().First(c => c.Name == "List A")));
        Assert.Contains(one, lib.GamesIn(mix));
    }

    [Fact]
    public void OwnMediaComesBeforeListRules()
    {
        var root = Path.Combine(Path.GetTempPath(), "mb-media-" + Guid.NewGuid().ToString("N"));
        try
        {
            var data = new LibraryData();
            data.Recipes["r"] = new Recipe { Target = "x.exe" };
            data.Lists.Add(new GameList { Id = "l", Name = "L", Recipe = "r", MediaRules = { new MediaRule { Pattern = Path.Combine(root, "rules", "{Name}.*") } } });
            var g = new Game { Id = "l:Some Game", List = "l", Name = "Some Game" };
            data.Games.Add(g);
            var lib = new Library(data, new StatsData()) { MediaFolder = Path.Combine(root, "media") };
            Directory.CreateDirectory(Path.Combine(root, "rules"));
            File.WriteAllBytes(Path.Combine(root, "rules", "Some Game.png"), new byte[] { 1 });
            Assert.EndsWith(Path.Combine("rules", "Some Game.png"), lib.FindMedia(g, MediaTypes.Wheel));
            Directory.CreateDirectory(lib.MediaDir(g)!);
            File.WriteAllBytes(Path.Combine(lib.MediaDir(g)!, "Wheel.jpg"), new byte[] { 1 });
            lib.ClearMediaCache();
            Assert.Equal(Path.Combine(lib.MediaDir(g)!, "Wheel.jpg"), lib.FindMedia(g, MediaTypes.Wheel));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Media_rules_alias_types_and_captures_come_after_user_media()
    {
        using var t = new TempDir();
        var lib = Make("Game");
        var game = lib.GetGame("a:Game")!;
        lib.Data.Lists[0].MediaRules.Add(new MediaRule { Pattern = System.IO.Path.Combine(t.Path, "pop", "{Type}", "{Name}.*"), Types = { ["Dmd"] = "Menu" } });
        lib.CaptureFolder = System.IO.Path.Combine(t.Path, "captures");
        var dmd = t.File(@"pop\Menu\Game.png");
        Assert.Equal(dmd, lib.FindMedia(game, MediaTypes.Dmd));
        // Every screen is captured once, even one the user has a picture for: the generated look shows only captures.
        Assert.Equal(new[] { "Playfield", "Backglass", "Dmd" }, lib.CaptureNeeded(game));

        var cap = lib.CapturePath(game, MediaTypes.Playfield)!;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cap)!);
        File.WriteAllText(cap, "png");
        lib.ClearMediaCache();
        Assert.Equal(cap, lib.FindMedia(game, MediaTypes.Playfield));
        Assert.Null(lib.FindUserMedia(game, MediaTypes.Playfield));
        Assert.Equal(new[] { "Backglass", "Dmd" }, lib.CaptureNeeded(game));
        Assert.Equal(cap, lib.FindCapture(game, MediaTypes.Playfield));
        Assert.Null(lib.FindCapture(game, MediaTypes.Dmd));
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
