using Multiball.Core;

namespace Multiball.Tests;

/// <summary>Scans while the wheel runs: folders that cannot be reached, files still being copied, ids in any case, and tables that move.</summary>
public class RescanTests
{
    static Library Make(params string[] folders)
    {
        var data = new LibraryData();
        data.Recipes["vpx"] = new Recipe { Target = @"C:\VPX\vpx.exe", Arguments = "-Play \"{File}\"" };
        var list = new GameList { Id = "vpx", Name = "VPX", Recipe = "vpx" };
        foreach (var f in folders) list.Sources.Add(new FolderSource { Folder = f, Pattern = "*.vpx" });
        data.Lists.Add(list);
        return new Library(data, new StatsData());
    }

    static ScanChanges Rescan(Library lib, DateTime? nowUtc = null) => lib.Apply(Library.Enumerate(lib.ScanSources(), nowUtc));

    static Game Named(Library lib, string name) => lib.Data.Games.Single(g => g.Name == name);

    /// <summary>What a player has on a table: a favorite, plays and a place in a playlist.</summary>
    static void Play(Library lib, Game g)
    {
        g.Favorite = true;
        lib.StatsFor(g.Id).Plays = 7;
        lib.Data.Playlists.Add(new Playlist { Id = "mine-" + lib.Data.Playlists.Count, Name = "Mine", List = "vpx", Games = { g.Id } });
    }

    static void AssertKept(Library lib, Game g, string file)
    {
        Assert.Equal(file, g.File);
        Assert.Equal("vpx:" + file, g.Id);
        Assert.False(g.Missing);
        Assert.True(g.Favorite);
        Assert.Equal(7, lib.StatsFor(g.Id).Plays);
        Assert.Contains(lib.Data.Playlists, p => p.Games.SequenceEqual(new[] { g.Id }));
    }

    // ------------------------------------------------------------------ item 1

    [Fact]
    public void A_folder_that_cannot_be_reached_marks_nothing_missing()
    {
        using var t = new TempDir();
        using var other = new TempDir();
        t.File(@"AC-DC\AC-DC.vpx");
        var kept = other.File(@"Whirlwind\Whirlwind.vpx");
        var lib = Make(t.Path, other.Path);
        Assert.Equal((2, 0), lib.Scan());

        Directory.Delete(t.Path, true); // a drive that sleeps or is unplugged looks like this
        var listing = Library.Enumerate(lib.ScanSources());
        Assert.Equal(new[] { t.Path }, listing.Unreachable);
        Assert.False(lib.Apply(listing).Any);
        Assert.All(lib.Data.Games, g => Assert.False(g.Missing));

        // The folder that can be reached is still followed.
        File.Delete(kept);
        Assert.Equal((0, 1), lib.Scan());
        Assert.True(Named(lib, "Whirlwind").Missing);
        Assert.False(Named(lib, "AC-DC").Missing);
    }

    [Fact]
    public void A_file_still_being_written_is_left_for_the_next_scan()
    {
        using var t = new TempDir();
        var old = t.File(@"AC-DC\AC-DC.vpx");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
        var lib = Make(t.Path);
        lib.Scan();

        var copying = t.File(@"Whirlwind\Whirlwind.vpx");
        var now = File.GetLastWriteTimeUtc(copying).AddSeconds(3);
        Assert.False(Rescan(lib, now).Any);
        Assert.Single(lib.Data.Games);

        // A table being replaced in place is not new, and is not gone either.
        File.SetLastWriteTimeUtc(old, now);
        Assert.False(Rescan(lib, now).Any);
        Assert.False(Named(lib, "AC-DC").Missing);

        var later = Rescan(lib, now.AddSeconds(11));
        Assert.Equal(1, later.Added);
        Assert.Equal(2, lib.Data.Games.Count);
    }

    [Fact]
    public void A_table_that_moves_while_its_new_file_is_still_being_written_is_followed_by_the_next_scan()
    {
        using var t = new TempDir();
        var v1 = t.File(@"Medieval Madness (Williams 1997) 1.0.vpx");
        var lib = Make(t.Path);
        lib.Scan();
        var game = lib.Data.Games.Single();
        Play(lib, game);

        File.Delete(v1);
        var v2 = t.File(@"Medieval Madness (Williams 1997) VPW 1.2.vpx");
        var now = File.GetLastWriteTimeUtc(v2).AddSeconds(3);
        Assert.False(Rescan(lib, now).Any); // not Missing yet: the file being written may be where it went
        Assert.False(game.Missing);

        var later = Rescan(lib, now.AddSeconds(11));
        Assert.Equal((0, 0, 1), (later.Added, later.Missing, later.Moved.Count));
        AssertKept(lib, game, v2);
    }

    [Fact]
    public void Ids_that_differ_only_in_case_are_the_same_game()
    {
        using var t = new TempDir();
        var file = t.File(@"AC-DC\AC-DC.vpx");
        var data = new LibraryData();
        data.Lists.Add(new GameList { Id = "vpx", Name = "VPX", Recipe = "vpx", Sources = { new FolderSource { Folder = t.Path, Pattern = "*.vpx" } } });
        // As an older version saved them: the id in one case, the playlist and the play counts in another.
        var id = "vpx:" + file;
        data.Games.Add(new Game { Id = id.ToUpperInvariant(), List = "vpx", Name = "AC-DC", File = file });
        var playlist = new Playlist { Id = "rock", Name = "Rock", List = "vpx", Games = { id.ToLowerInvariant() } };
        data.Playlists.Add(playlist);
        var stats = new StatsData();
        stats.Games[id.ToLowerInvariant()] = new GameStats { Plays = 4 };
        var lib = new Library(data, stats);

        Assert.Equal((0, 0), lib.Scan()); // the file on disk is the game there is, not a second one
        Assert.Single(lib.Data.Games);
        Assert.NotNull(lib.GetGame(id));
        Assert.Single(lib.Visible(playlist: playlist));
        Assert.Equal(4, lib.StatsFor(id).Plays);
        Assert.Equal(4, lib.StatsFor(id.ToUpperInvariant()).Plays);
        Assert.Single(lib.Stats.Games);
        Assert.Single(lib.Collections(), c => c.Kind == CollectionKind.MostPlayed);
    }

    [Fact]
    public void Play_counts_saved_under_two_cases_of_one_id_keep_the_higher()
    {
        var stats = new StatsData();
        stats.Games[@"vpx:C:\T\A.vpx"] = new GameStats { Plays = 2 };
        stats.Games[@"vpx:c:\t\a.vpx"] = new GameStats { Plays = 9 };
        var lib = new Library(new LibraryData(), stats);
        Assert.Equal(9, lib.StatsFor(@"VPX:C:\T\A.VPX").Plays);
        Assert.Single(lib.Stats.Games);
    }

    [Fact]
    public void A_listing_made_before_a_lists_folders_changed_is_not_applied()
    {
        using var t = new TempDir();
        using var other = new TempDir();
        t.File(@"AC-DC\AC-DC.vpx");
        var lib = Make(t.Path);
        var listing = Library.Enumerate(lib.ScanSources());
        lib.Data.Lists[0].Sources[0].Folder = other.Path;
        Assert.False(lib.Apply(listing).Any);
        Assert.Empty(lib.Data.Games);
    }

    // ------------------------------------------------------------------ item 2

    [Fact]
    public void A_table_whose_folder_is_renamed_keeps_what_is_its_own()
    {
        using var t = new TempDir();
        t.File(@"EM\Mata Hari\Mata Hari.vpx");
        t.File(@"SS\AC-DC\AC-DC.vpx");
        var lib = Make(t.Path);
        lib.CaptureFolder = Path.Combine(t.Path, "_captures");
        lib.Scan();
        var game = Named(lib, "Mata Hari");
        Play(lib, game);
        var picture = lib.CapturePath(game, "Playfield")!;
        Directory.CreateDirectory(Path.GetDirectoryName(picture)!);
        File.WriteAllText(picture, "png");
        var oldId = game.Id;

        Directory.Move(Path.Combine(t.Path, @"EM\Mata Hari"), Path.Combine(t.Path, @"EM\Mata Hari (Bally 1977)"));
        var changes = Rescan(lib);

        var moved = Path.Combine(t.Path, @"EM\Mata Hari (Bally 1977)\Mata Hari.vpx");
        Assert.Equal((0, 0, 0), (changes.Added, changes.Missing, changes.Returned));
        Assert.Equal(new[] { (oldId, "vpx:" + moved) }, changes.Moved);
        Assert.Equal(2, lib.Data.Games.Count);
        AssertKept(lib, game, moved);
        Assert.False(lib.Stats.Games.ContainsKey(oldId));
        Assert.True(File.Exists(lib.CapturePath(game, "Playfield")));
    }

    [Fact]
    public void A_new_version_under_another_file_name_in_the_same_folder_is_the_same_table()
    {
        using var t = new TempDir();
        var v1 = t.File(@"Medieval Madness\medieval_madness (Williams 1997) 1.0.vpx");
        t.File(@"AC-DC\AC-DC.vpx");
        var lib = Make(t.Path);
        lib.Scan();
        var game = lib.Data.Games.Single(g => g.File == v1);
        Play(lib, game);

        File.Delete(v1);
        var v2 = t.File(@"Medieval Madness\Medieval Madness (Williams 1997) VPW 1.2.vpx");
        var changes = Rescan(lib);

        Assert.Equal((0, 0, 1), (changes.Added, changes.Missing, changes.Moved.Count));
        Assert.Equal(2, lib.Data.Games.Count);
        AssertKept(lib, game, v2);
    }

    [Fact]
    public void In_a_flat_folder_a_deleted_table_and_an_unrelated_new_one_stay_two_tables()
    {
        using var t = new TempDir();
        var afm = t.File(@"Attack from Mars (Bally 1995).vpx");
        t.File(@"AC-DC (Stern 2012).vpx");
        var lib = Make(t.Path);
        lib.Scan();
        var game = Named(lib, "Attack from Mars");
        Play(lib, game);

        File.Delete(afm);
        t.File(@"Whirlwind (Williams 1990).vpx");
        var changes = Rescan(lib);

        Assert.Equal((1, 1, 0), (changes.Added, changes.Missing, changes.Moved.Count));
        Assert.True(game.Missing);
        Assert.Equal(afm, game.File);
        var whirlwind = Named(lib, "Whirlwind");
        Assert.False(whirlwind.Favorite);
        Assert.False(lib.Stats.Games.ContainsKey(whirlwind.Id));
    }

    [Fact]
    public void Two_tables_with_one_file_name_that_both_move_are_not_guessed()
    {
        using var t = new TempDir();
        t.File(@"A\Table.vpx");
        t.File(@"B\Table.vpx");
        var lib = Make(t.Path);
        lib.Scan();

        Directory.Move(Path.Combine(t.Path, "A"), Path.Combine(t.Path, "C"));
        Directory.Move(Path.Combine(t.Path, "B"), Path.Combine(t.Path, "D"));
        var changes = Rescan(lib);

        Assert.Equal((2, 2, 0), (changes.Added, changes.Missing, changes.Moved.Count));
        Assert.Equal(4, lib.Data.Games.Count);
    }

    [Fact]
    public void Two_new_versions_arriving_in_a_folder_are_not_guessed()
    {
        using var t = new TempDir();
        var v1 = t.File(@"Medieval Madness (Williams 1997) 1.0.vpx");
        var lib = Make(t.Path);
        lib.Scan();
        var game = lib.Data.Games.Single();

        File.Delete(v1);
        t.File(@"Medieval Madness (Williams 1997) 1.1.vpx");
        t.File(@"Medieval Madness (Williams 1997) 1.2.vpx");
        var changes = Rescan(lib);

        Assert.Equal((2, 1, 0), (changes.Added, changes.Missing, changes.Moved.Count));
        Assert.True(game.Missing);
    }

    [Fact]
    public void A_table_that_fits_two_new_files_is_not_guessed()
    {
        using var t = new TempDir();
        var old = t.File(@"A\Medieval Madness (Williams 1997).vpx");
        var lib = Make(t.Path);
        lib.Scan();
        var game = lib.Data.Games.Single();

        // The same file name turns up in another folder, and a new version turns up in its own folder.
        File.Delete(old);
        t.File(@"B\Medieval Madness (Williams 1997).vpx");
        t.File(@"A\Medieval Madness (Williams 1997) 2.0.vpx");
        var changes = Rescan(lib);

        Assert.Equal((2, 1, 0), (changes.Added, changes.Missing, changes.Moved.Count));
        Assert.True(game.Missing);
        Assert.Equal(old, game.File);
    }

    [Fact]
    public void A_table_never_moves_onto_one_that_came_back()
    {
        using var t = new TempDir();
        var a = t.File(@"A\Table.vpx");
        var b = t.File(@"B\Table.vpx");
        var lib = Make(t.Path);
        lib.Scan();
        var gameA = lib.Data.Games.Single(g => g.File == a);
        var gameB = lib.Data.Games.Single(g => g.File == b);
        gameA.Name = "Mine";
        File.Delete(a);
        lib.Scan();
        Assert.True(gameA.Missing);

        // A's file comes back in the scan that finds B's gone: both keep being themselves.
        t.File(@"A\Table.vpx");
        File.Delete(b);
        var changes = Rescan(lib);

        Assert.Equal((0, 1, 1, 0), (changes.Added, changes.Missing, changes.Returned, changes.Moved.Count));
        Assert.Equal(2, lib.Data.Games.Count);
        Assert.Equal(("Mine", a, false), (gameA.Name, gameA.File, gameA.Missing));
        Assert.Equal((b, true), (gameB.File, gameB.Missing));
    }

    [Fact]
    public void A_table_that_went_missing_in_an_earlier_scan_is_not_paired_later()
    {
        using var t = new TempDir();
        var old = t.File(@"A\Table.vpx");
        var lib = Make(t.Path);
        lib.Scan();
        File.Delete(old);
        lib.Scan();

        t.File(@"B\Table.vpx");
        var changes = Rescan(lib);
        Assert.Equal((1, 0, 0), (changes.Added, changes.Missing, changes.Moved.Count));
        Assert.Equal(2, lib.Data.Games.Count);
    }

    /// <summary>A table file with something in it, last changed on a day of its own.</summary>
    static string Table(TempDir t, string path, string content, int daysAgo)
    {
        var file = t.File(path);
        File.WriteAllText(file, content);
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(-daysAgo));
        return file;
    }

    static string MoveTo(TempDir t, string from, string path)
    {
        var to = Path.Combine(t.Path, path);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to);
        return to;
    }

    [Fact]
    public void A_table_whose_folder_and_file_name_both_change_is_followed()
    {
        using var t = new TempDir();
        var turtles = Table(t, @"Turtles 2.93 VPMU\Turtles 2.93 VPMU.vpx", "turtles", 1);
        var avengers = Table(t, @"Avengers_LE_Plus\Avengers_LE_Plus.vpx", "avengers", 2);
        var lib = Make(t.Path);
        lib.Scan();
        var games = new[] { turtles, avengers }.Select(f => lib.Data.Games.Single(g => g.File == f)).ToList();
        foreach (var g in games) Play(lib, g);

        turtles = MoveTo(t, turtles, @"_Spike 2\Teenage Mutant Ninja Turtles Pro (Stern 2020)\TMNT.vpx");
        avengers = MoveTo(t, avengers, @"_Spike 2\Avengers Infinity Quest LE (Stern 2020)\AIQ.vpx");
        var changes = Rescan(lib);

        Assert.Equal((0, 0, 2), (changes.Added, changes.Missing, changes.Moved.Count));
        AssertKept(lib, games[0], turtles);
        AssertKept(lib, games[1], avengers);
    }

    [Fact]
    public void A_missing_table_is_followed_when_its_very_file_turns_up_later()
    {
        using var t = new TempDir();
        using var away = new TempDir();
        var file = Table(t, @"A\Table.vpx", "table", 1);
        var lib = Make(t.Path);
        Assert.True(Rescan(lib).Stamped);
        Assert.False(Rescan(lib).Stamped); // nothing changed: nothing to save
        var game = lib.Data.Games.Single();
        Play(lib, game);
        var outside = MoveTo(away, file, "Table.vpx");
        Rescan(lib);
        Assert.True(game.Missing);

        var back = MoveTo(t, outside, @"B\Renamed.vpx");
        Assert.Equal((0, 0, 1), (Rescan(lib) is var c ? c.Added : 0, c.Missing, c.Moved.Count));
        AssertKept(lib, game, back);
    }

    [Fact]
    public void Two_copies_of_a_lost_file_or_another_file_are_not_guessed()
    {
        using var t = new TempDir();
        var file = Table(t, @"A\Table.vpx", "table", 1);
        var lib = Make(t.Path);
        lib.Scan();
        var game = lib.Data.Games.Single();
        File.Delete(file);
        Table(t, @"B\One.vpx", "table", 1);
        Table(t, @"C\Two.vpx", "table", 1);
        Table(t, @"D\Other day.vpx", "table", 5);
        Table(t, @"E\Other size.vpx", "a table", 1);
        var changes = Rescan(lib);

        Assert.Equal((4, 1, 0), (changes.Added, changes.Missing, changes.Moved.Count));
        Assert.Equal((file, true), (game.File, game.Missing));
    }

    [Fact]
    public void A_whole_tables_folder_moved_keeps_every_table()
    {
        using var t = new TempDir();
        using var other = new TempDir();
        t.File(@"Tables\EM\Mata Hari\Mata Hari.vpx");
        t.File(@"Tables\SS\AC-DC\AC-DC.vpx");
        t.File(@"Tables\Whirlwind (Williams 1990).vpx");
        var tables = Path.Combine(t.Path, "Tables");
        var lib = Make(tables);
        lib.Scan();
        var games = lib.Data.Games.ToList();
        foreach (var g in games) Play(lib, g);
        var places = games.ToDictionary(g => g, g => Path.GetRelativePath(tables, g.File!));

        // The folder goes to another place, and the list is pointed at it (as the companion does).
        var moved = Path.Combine(other.Path, "Pinball");
        foreach (var f in Directory.GetFiles(tables, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(moved, Path.GetRelativePath(tables, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(f, to);
        }
        Directory.Delete(tables, true);

        // While the list still points at the old place it cannot be reached: nothing is marked.
        Assert.False(Rescan(lib).Any);
        Assert.All(games, g => Assert.False(g.Missing));

        lib.Data.Lists[0].Sources[0].Folder = moved;
        var changes = Rescan(lib);

        Assert.Equal((0, 0, 3), (changes.Added, changes.Missing, changes.Moved.Count));
        Assert.Equal(games, lib.Data.Games);
        foreach (var g in games) AssertKept(lib, g, Path.Combine(moved, places[g]));
        Assert.Equal(3, lib.Stats.Games.Count);
    }

    // ------------------------------------------------------------------ a new PC

    [Fact]
    public void A_data_folder_copied_to_a_new_pc_keeps_plays_and_pictures_once_the_game_is_pointed_at_its_tables()
    {
        using var oldPc = new TempDir();
        using var newPc = new TempDir();
        oldPc.File(@"Tables\SS\AC-DC\AC-DC.vpx");
        oldPc.File(@"Tables\Whirlwind (Williams 1990).vpx");
        var tables = Path.Combine(oldPc.Path, "Tables");
        var was = new DataFolder(Path.Combine(oldPc.Path, "Multiball"));
        var lib = was.Load();
        var made = Make(tables).Data;
        lib.Data.Recipes["vpx"] = made.Recipes["vpx"];
        lib.Data.Lists.Add(made.Lists[0]);
        lib.Scan();
        foreach (var g in lib.Data.Games)
        {
            Play(lib, g);
            Directory.CreateDirectory(lib.CaptureDir(g)!);
            File.WriteAllText(lib.CapturePath(g, "Playfield")!, g.Name);
        }
        var places = lib.Data.Games.ToDictionary(g => g.Name, g => Path.GetRelativePath(tables, g.File!));
        was.Save(lib);

        // The new PC: the data folder copied as it is, the tables copied to another place.
        var data = Path.Combine(newPc.Path, "Multiball");
        var here = Path.Combine(newPc.Path, "Pinball", "Tables");
        foreach (var (from, to) in new[] { (was.Root, data), (tables, here) })
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var copy = Path.Combine(to, Path.GetRelativePath(from, f));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(f, copy);
            }
        Directory.Delete(oldPc.Path, true);

        var now = new DataFolder(data);
        var moved = now.Load();
        // Until the game is pointed at its tables nothing is lost: the old place cannot be reached.
        Assert.False(Rescan(moved).Any);
        Assert.All(moved.Data.Games, g => Assert.False(g.Missing));

        moved.Data.Lists[0].Sources[0].Folder = here; // Games > How it starts, in the companion
        var changes = Rescan(moved);
        Assert.Equal((0, 0, 2), (changes.Added, changes.Missing, changes.Moved.Count));
        foreach (var g in moved.Data.Games)
        {
            AssertKept(moved, g, Path.Combine(here, places[g.Name]));
            Assert.Equal(g.Name, File.ReadAllText(moved.CapturePath(g, "Playfield")!)); // its pictures came along
        }
        Assert.Equal(2, moved.Stats.Games.Count);
    }
}
