using Multiball.Core;

namespace Multiball.Tests;

// Playlist files in the tables folder: a "*.multiball-playlist.json" in a list's folder is a playlist of that list,
// matched to the cabinet's tables at every scan.
public class PlaylistFileTests
{
    sealed class Cabinet : IDisposable
    {
        public readonly TempDir Dir = new();
        public readonly Library Lib = new(new LibraryData(), new StatsData());
        public string Tables => Path.Combine(Dir.Path, "Tables");

        public Cabinet()
        {
            Directory.CreateDirectory(Tables);
            Lib.Data.Recipes["vpx"] = new Recipe { Target = "x" };
            Lib.Data.Lists.Add(new GameList { Id = "vpx", Name = "Visual Pinball X", Recipe = "vpx", Profile = "vpx", Sources = { new FolderSource { Folder = Tables, Pattern = "*.vpx" } } });
        }

        public string Table(string relative)
        {
            var file = Path.Combine(Tables, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "table");
            return file;
        }

        public string Write(string relative, PlaylistFile file)
        {
            var path = Path.Combine(Tables, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, PlaylistTransfer.ToJson(file));
            return path;
        }

        public Playlist? FromFile => Lib.Data.Playlists.SingleOrDefault(PlaylistTransfer.IsFromFile);
        public string[] Names(Playlist p) => p.Games.Select(id => Lib.GetGame(id)!.Name).ToArray();
        public void Dispose() => Dir.Dispose();
    }

    const string Id = "3f2b6c1e-9a4d-4e0b-8a57-0c1d2e3f4a5b";

    static PlaylistFile Williams(string? id = Id) => new()
    {
        Id = id, Name = "Williams", Color = "#AA0000", InAttract = true, List = new() { Name = "VPX", Profile = "vpx" },
        Games =
        {
            new() { Name = "Medieval Madness", Manufacturer = "Williams", Year = 1997, File = "mm.vpx" },       // by file name
            new() { Name = "Attack From Mars", Manufacturer = "Bally", Year = 1995, File = "afm other.vpx" },   // by name and year
            new() { Name = "Fish Tales", Manufacturer = "Williams", Year = 1992 },                             // not on this cabinet
            new() { Name = "Elvira", Year = 1996 },                                                            // the name fits, the year does not
            new() { Name = "my table" },                                                                       // by name alone
        },
    };

    static Cabinet WithTables()
    {
        var c = new Cabinet();
        c.Table(@"MM\mm.vpx");
        c.Table(@"Attack from Mars (Bally 1995).vpx");
        c.Table(@"Elvira (Bally 1989).vpx");
        c.Table(@"my_table.vpx");
        return c;
    }

    [Fact]
    public void A_file_in_the_tables_folder_is_a_playlist_of_that_game()
    {
        using var c = WithTables();
        var path = c.Write("Williams.multiball-playlist.json", Williams());
        c.Lib.Scan();

        var p = c.FromFile!;
        Assert.Equal("file:" + Id, p.Id);
        Assert.Equal(("Williams", "vpx", path), (p.Name, p.List, p.File));
        Assert.Equal(("#aa0000", true, false), (p.Color, p.InAttract, p.Off));
        // in the file's order; a table this cabinet lacks is left out, and so is a name whose year contradicts
        Assert.Equal(new[] { "mm", "Attack from Mars", "my table" }, c.Names(p));
        Assert.Contains(c.Lib.Collections(), col => col.Name == "Williams"); // on the wheel like any playlist

        // an import of the same file, where someone looks at the result, still takes the name alone
        var imported = PlaylistTransfer.Import(c.Lib.Data, Williams()).Playlist!;
        Assert.Equal(4, imported.Games.Count);
        Assert.Equal("Williams (imported)", imported.Name);
        Assert.False(PlaylistTransfer.IsFromFile(imported));

        // the file format is still version 1, and its id is the only new thing in it
        var json = PlaylistTransfer.ToJson(Williams());
        Assert.Contains("\"multiballPlaylist\": 1", json);
        Assert.Contains($"\"id\": \"{Id}\"", json);
        Assert.DoesNotContain("\"id\"", PlaylistTransfer.ToJson(Williams(id: null)));
    }

    [Fact]
    public void It_follows_the_file_at_every_scan_and_keeps_what_the_cabinet_set()
    {
        using var c = WithTables();
        var path = c.Write("Williams.multiball-playlist.json", Williams());
        c.Lib.Scan();
        var p = c.FromFile!;
        p.Off = true; p.Color = "#123456"; p.InAttract = null;
        c.Lib.SetStartHere(p, true);
        Assert.Equal(0, c.Lib.Apply(Library.Enumerate(c.Lib.ScanSources())).Playlists); // nothing changed: nothing to save

        // The file is renamed and moved, the playlist renamed, a table added: the same playlist, by its id.
        File.Delete(path);
        var changed = Williams();
        changed.Name = "Williams and Bally";
        changed.Color = "#ffffff";
        changed.Games.Add(new() { Name = "Elvira", Year = 1989 });
        var moved = c.Write(@"Lists\WB.multiball-playlist.json", changed);
        c.Table("Fish Tales (Williams 1992).vpx"); // and a table the cabinet did not have arrives
        var changes = c.Lib.Apply(Library.Enumerate(c.Lib.ScanSources()));
        Assert.Equal(1, changes.Playlists);
        Assert.Same(p, c.FromFile);
        Assert.Equal(("Williams and Bally", moved), (p.Name, p.File));
        Assert.Equal(new[] { "mm", "Attack from Mars", "Fish Tales", "my table", "Elvira" }, c.Names(p));
        Assert.Equal(("#123456", (bool?)null, true, true), (p.Color, p.InAttract, p.Off, p.StartHere)); // the cabinet's own

        // A second copy of the file is not a second playlist.
        c.Write(@"Lists\Copy.multiball-playlist.json", changed);
        c.Lib.Scan();
        Assert.Single(c.Lib.Data.Playlists);

        // The file goes away: so does the playlist.
        File.Delete(moved);
        File.Delete(Path.Combine(c.Tables, "Lists", "Copy.multiball-playlist.json"));
        Assert.Equal(1, c.Lib.Apply(Library.Enumerate(c.Lib.ScanSources())).Playlists);
        Assert.Empty(c.Lib.Data.Playlists);
    }

    [Fact]
    public void A_file_without_an_id_is_known_by_its_game_and_file_name()
    {
        using var c = WithTables();
        var path = c.Write("Old Export.multiball-playlist.json", Williams(id: null)); // as versions up to 0.9.55 export them
        c.Lib.Scan();
        var p = c.FromFile!;
        Assert.Equal("file:vpx:old export.multiball-playlist.json", p.Id);
        p.Off = true;

        // moved to another folder of the game, and edited: still that playlist
        File.Delete(path);
        var edited = Williams(id: null);
        edited.Name = "Renamed inside";
        c.Write(@"Sub\OLD EXPORT.multiball-playlist.json", edited);
        c.Lib.Scan();
        Assert.Same(p, c.FromFile);
        Assert.Equal("Renamed inside", p.Name);
        Assert.True(p.Off);

        // an id that is no GUID is no id (it never comes from a name)
        c.Write("Named.multiball-playlist.json", Williams(id: "williams"));
        c.Lib.Scan();
        Assert.Contains(c.Lib.Data.Playlists, x => x.Id == "file:vpx:named.multiball-playlist.json");
    }

    [Fact]
    public void Of_two_games_that_share_a_folder_it_goes_to_the_one_that_has_its_tables()
    {
        using var c = WithTables();
        c.Lib.Data.Recipes["fp"] = new Recipe { Target = "y" };
        c.Lib.Data.Lists.Insert(0, new GameList { Id = "fp", Name = "Future Pinball", Recipe = "fp", Sources = { new FolderSource { Folder = c.Tables, Pattern = "*.fpt" } } });
        File.WriteAllText(Path.Combine(c.Tables, "Sci-Fi Classic.fpt"), "table");
        c.Write("Williams.multiball-playlist.json", Williams());
        c.Write("Future.multiball-playlist.json", new PlaylistFile { Name = "Future", Games = { new() { Name = "Sci-Fi Classic" } } });
        c.Lib.Scan();

        Assert.Equal(2, c.Lib.Data.Playlists.Count); // one playlist per file, not one per game
        Assert.Equal("vpx", c.Lib.Data.Playlists.Single(p => p.Name == "Williams").List);
        var future = c.Lib.Data.Playlists.Single(p => p.Name == "Future");
        Assert.Equal(("fp", "file:fp:future.multiball-playlist.json"), (future.List, future.Id));

        // It stays with its game when the other game gets tables of those names later.
        File.WriteAllText(Path.Combine(c.Tables, "mm.fpt"), "table");
        File.WriteAllText(Path.Combine(c.Tables, "Attack from Mars (Bally 1995).fpt"), "table");
        File.WriteAllText(Path.Combine(c.Tables, "my table.fpt"), "table");
        File.WriteAllText(Path.Combine(c.Tables, "Fish Tales (Williams 1992).fpt"), "table");
        c.Lib.Scan();
        Assert.Equal("vpx", c.Lib.Data.Playlists.Single(p => p.Name == "Williams").List);
        Assert.Equal(2, c.Lib.Data.Playlists.Count);
    }

    [Fact]
    public void A_file_that_cannot_be_read_now_changes_nothing()
    {
        using var c = WithTables();
        var path = c.Write("Williams.multiball-playlist.json", Williams());

        // still being written: not a playlist yet
        c.Lib.Apply(Library.Enumerate(c.Lib.ScanSources(), DateTime.UtcNow));
        Assert.Empty(c.Lib.Data.Playlists);
        c.Lib.Apply(Library.Enumerate(c.Lib.ScanSources(), DateTime.UtcNow.AddMinutes(1)));
        var p = c.FromFile!;
        var games = p.Games.ToList();

        // half-written or damaged: the playlist stays as it was
        File.WriteAllText(path, "{ \"multiballPlaylist\": 1, \"name\": \"Willi");
        c.Lib.Scan();
        Assert.Same(p, c.FromFile);
        Assert.Equal(games, p.Games);

        // its folder cannot be reached: it stays too
        File.WriteAllText(path, PlaylistTransfer.ToJson(Williams()));
        c.Lib.Scan();
        var listing = Library.Enumerate(c.Lib.ScanSources());
        var away = new ScanListing();
        away.Lists.Add(new ScannedList(listing.Lists[0].Source, new()));
        away.Unreachable.Add(c.Tables);
        Assert.Equal(0, c.Lib.Apply(away).Playlists);
        Assert.Same(p, c.FromFile);

        // a file that is not a playlist file is no playlist
        c.Write("Notes.multiball-playlist.json", new PlaylistFile { Name = "" });
        File.WriteAllText(Path.Combine(c.Tables, "Newer.multiball-playlist.json"), "{ \"multiballPlaylist\": 2, \"name\": \"From the future\" }");
        c.Lib.Scan();
        Assert.Single(c.Lib.Data.Playlists);
    }

    [Fact]
    public void A_playlist_saved_to_the_tables_folder_is_not_shown_twice_here()
    {
        using var c = WithTables();
        c.Lib.Scan();
        var mine = new Playlist { Id = "favourites", Name = "My: favourites?", List = "vpx", FileId = Guid.NewGuid().ToString("D"), Games = c.Lib.Data.Games.Take(2).Select(g => g.Id).ToList() };
        c.Lib.Data.Playlists.Add(mine);

        var path = PlaylistTransfer.SaveToFolder(c.Tables, null, PlaylistTransfer.Export(c.Lib.Data, mine));
        Assert.Equal(Path.Combine(c.Tables, "My favourites.multiball-playlist.json"), path); // a name Windows takes
        mine.File = path;
        var written = PlaylistTransfer.Parse(File.ReadAllText(path))!;
        Assert.Equal(mine.FileId, written.Id);
        Assert.Equal(2, written.Games.Count);
        Assert.Empty(Directory.GetFiles(c.Tables, "*.tmp"));

        c.Lib.Scan();
        Assert.Same(mine, Assert.Single(c.Lib.Data.Playlists)); // its own playlist stays the one shown, and editable

        // renamed and changed, then saved again: the same file
        mine.Name = "Favourites";
        mine.Games.RemoveAt(0);
        Assert.Equal(path, PlaylistTransfer.SaveToFolder(c.Tables, mine.File, PlaylistTransfer.Export(c.Lib.Data, mine)));
        Assert.Equal(("Favourites", 1), (PlaylistTransfer.Parse(File.ReadAllText(path))!.Name, PlaylistTransfer.Parse(File.ReadAllText(path))!.Games.Count));

        // another cabinet (the same folder, its own library) shows it, and cannot be told it is its own
        var other = new Library(new LibraryData { Lists = { c.Lib.Data.Lists[0] }, Recipes = { ["vpx"] = new Recipe() } }, new StatsData());
        other.Scan();
        var theirs = Assert.Single(other.Data.Playlists);
        Assert.Equal(("file:" + mine.FileId, "Favourites", 1), (theirs.Id, theirs.Name, theirs.Games.Count));
        // their copy is theirs to change, under a name of its own
        var copy = PlaylistTransfer.Copy(other.Data, theirs);
        Assert.Equal(("Favourites (copy)", "favourites-copy", "vpx"), (copy.Name, copy.Id, copy.List));
        Assert.False(PlaylistTransfer.IsFromFile(copy));
        Assert.Null(copy.FileId);
        Assert.Equal(theirs.Games, copy.Games);
        // an export of the one from the file carries the file's id on
        Assert.Equal(mine.FileId, PlaylistTransfer.Export(other.Data, theirs).Id);

        // next to someone else's file of the same name, a file of its own
        var second = new Playlist { Id = "favourites-2", Name = "Favourites", List = "vpx", FileId = Guid.NewGuid().ToString("D") };
        File.Move(path, Path.Combine(c.Tables, "Favourites.multiball-playlist.json"));
        Assert.Equal(Path.Combine(c.Tables, "Favourites (2).multiball-playlist.json"), PlaylistTransfer.SaveToFolder(c.Tables, null, PlaylistTransfer.Export(c.Lib.Data, second)));

        // a folder that cannot be written throws what the companion turns into a message
        Assert.ThrowsAny<IOException>(() => PlaylistTransfer.SaveToFolder(Path.Combine(c.Tables, "none", "here"), null, PlaylistTransfer.Export(c.Lib.Data, second)));
    }

    [Fact]
    public void A_playlist_saved_to_the_tables_folder_knows_where_its_file_is_now()
    {
        using var c = WithTables();
        c.Lib.Scan();
        var mine = new Playlist { Id = "favourites", Name = "Favourites", List = "vpx", FileId = Guid.NewGuid().ToString("D"), Games = c.Lib.Data.Games.Take(2).Select(g => g.Id).ToList() };
        c.Lib.Data.Playlists.Add(mine);
        var path = PlaylistTransfer.SaveToFolder(c.Tables, null, PlaylistTransfer.Export(c.Lib.Data, mine))!;
        mine.File = Path.Combine(c.Dir.Path, "Old tables", Path.GetFileName(path)); // where it was before the tables folder moved

        c.Lib.Scan();
        Assert.Same(mine, Assert.Single(c.Lib.Data.Playlists));
        Assert.Equal(path, mine.File);                       // it follows its file

        var moved = Path.Combine(c.Tables, "Lists", Path.GetFileName(path));
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.Move(path, moved);
        c.Lib.Scan();
        Assert.Equal(moved, mine.File);

        File.Copy(moved, path);                              // a second copy: the one it knows stays
        c.Lib.Scan();
        Assert.Equal(moved, mine.File);

        File.Delete(moved);
        File.Delete(path);                                   // the file is gone: the playlist stays, and names no file
        c.Lib.Scan();
        Assert.Same(mine, Assert.Single(c.Lib.Data.Playlists));
        Assert.Null(mine.File);
        Assert.NotNull(mine.FileId);                         // saved again, it is the same playlist to other cabinets
    }

    [Fact]
    public void A_playlist_file_keeps_its_folder_from_being_one_tables_own()
    {
        using var c = new Cabinet();
        c.Table(@"MM\mm.vpx");
        c.Lib.Scan();
        var mm = c.Lib.Data.Games.Single();
        Assert.NotNull(Placement.GameFolder(c.Lib, mm));
        c.Write(@"MM\Williams.multiball-playlist.json", Williams());
        Assert.Null(Placement.GameFolder(c.Lib, mm)); // removing the table must not take the playlist with it
    }
}
