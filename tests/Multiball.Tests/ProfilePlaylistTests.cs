using Multiball.Core;

namespace Multiball.Tests;

// Playlists that come with a game profile: profiles\game\playlists\*.multiball-playlist.json, folded into the bundle,
// and in a library ordinary playlists with the id "profile:list:id" that follow the profile.
public class ProfilePlaylistTests
{
    static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Multiball.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("solution folder not found");
    }

    static ProfileBundle Shipped() => ProfileBundle.FromFolder(Path.Combine(Root(), "profiles"), 1);

    /// <summary>A game whose tables are codes, with two playlists: Originals (on) and Williams (off).</summary>
    static ProfileBundle Fx(TempDir t, string williams = """{ "name": "Funhouse", "code": "3" }""")
    {
        var src = Path.Combine(t.Path, "profiles", "fx");
        Directory.CreateDirectory(Path.Combine(src, "playlists"));
        File.WriteAllText(Path.Combine(src, "profile.json"), """{ "name": "FX", "tableValue": "Table", "recipe": { "target": "x" } }""");
        File.WriteAllText(Path.Combine(src, "tables.json"), """[ { "code": "1", "name": "One" }, { "code": "2", "name": "Two" }, { "code": "3", "name": "Funhouse" }, { "code": "4", "name": "Whirlwind" } ]""");
        File.WriteAllText(Path.Combine(src, "playlists", "Originals.multiball-playlist.json"),
            """{ "multiballPlaylist": 1, "name": "Originals", "color": "#112233", "games": [ { "name": "Two", "code": "2" }, { "name": "One", "code": "1" } ] }""");
        File.WriteAllText(Path.Combine(src, "playlists", "williams.multiball-playlist.json"),
            $$"""{ "multiballPlaylist": 1, "name": "Williams", "off": true, "games": [ {{williams}} ] }""");
        return ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 1);
    }

    static Playlist? Of(LibraryData lib, string id) => lib.Playlists.SingleOrDefault(p => p.Id == id);
    static string[] Names(LibraryData lib, Playlist p) => p.Games.Select(id => lib.Games.Single(g => g.Id == id).Name).ToArray();

    [Fact]
    public void The_bundle_carries_the_playlists_and_older_versions_still_read_it()
    {
        using var t = new TempDir();
        var bundle = Fx(t);
        var json = bundle.ToJson();
        var again = ProfileBundle.Parse(json).Get("fx")!;
        Assert.Equal(new[] { "originals", "williams" }, again.Playlists!.Select(p => p.Id)); // the file name, lower case
        Assert.Equal(("Originals", "#112233", false), (again.Playlists![0].Name, again.Playlists[0].Color, again.Playlists[0].Off));
        Assert.True(again.Playlists[1].Off);
        Assert.Equal(new[] { "2", "1" }, again.Playlists[0].Games.Select(g => g.Code));
        LayoutTests.ReadAsOlderVersion(json, bundle); // a new optional property: skipped by a version that does not know it

        // a profile without playlists is written as before
        Directory.Delete(Path.Combine(t.Path, "profiles", "fx", "playlists"), true);
        Assert.DoesNotContain("playlists", ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 1).ToJson());
    }

    [Fact]
    public void A_mistake_in_a_profile_playlist_stops_the_build()
    {
        using var t = new TempDir();
        Assert.Throws<InvalidDataException>(() => Fx(t, """{ "name": "Funhouse", "code": "33" }"""));   // a code tables.json does not have
        Assert.Throws<InvalidDataException>(() => Fx(t, """{ "code": "3" }"""));                         // the name is always written too
        Fx(t);
        var dir = Path.Combine(t.Path, "profiles", "fx", "playlists");
        File.Copy(Path.Combine(dir, "williams.multiball-playlist.json"), Path.Combine(dir, "williams 2.multiball-playlist.json"));
        Assert.Throws<InvalidDataException>(() => ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 1)); // an id is letters, digits and -
        File.Move(Path.Combine(dir, "williams 2.multiball-playlist.json"), Path.Combine(dir, "williams-2.multiball-playlist.json"));
        Assert.Throws<InvalidDataException>(() => ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 1)); // two called Williams
    }

    [Fact]
    public void A_new_game_gets_them_on_or_off_as_the_profile_says()
    {
        using var t = new TempDir();
        var p = Fx(t).Get("fx")!;
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, p, null);

        var originals = Of(lib, "profile:fx:originals")!;
        Assert.Equal(("Originals", "fx", "#112233", false), (originals.Name, originals.List, originals.Color, originals.Off));
        Assert.Equal(new[] { "Two", "One" }, Names(lib, originals)); // by code, in the profile's order
        Assert.True(Of(lib, "profile:fx:williams")!.Off);
        Assert.True(PlaylistTransfer.IsReadOnly(originals));
        Assert.False(PlaylistTransfer.IsFromFile(originals));
        Assert.False(ProfileSync.Sync(lib, list, p, Now).Any); // nothing more to do

        // a second game made from the same profile has its own
        var second = ProfileSync.Create(lib, p, null, "FX again");
        Assert.Equal("fx-2", second.Id);
        Assert.Equal(new[] { "Two", "One" }, Names(lib, Of(lib, "profile:fx-2:originals")!));
        Assert.All(Of(lib, "profile:fx-2:originals")!.Games, id => Assert.StartsWith("fx-2:", id));
    }

    [Fact]
    public void On_a_game_the_cabinet_already_has_they_arrive_off_and_not_where_the_name_is_taken()
    {
        using var t = new TempDir();
        var bundle = Fx(t);
        var p = bundle.Get("fx")!;
        // The cabinet as a version without profile playlists left it: the game, and the owner's own "williams".
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, new Profile { Id = "fx", Name = "FX", TableValue = "Table", Tables = p.Tables, Recipe = p.Recipe }, null);
        Assert.Empty(lib.Playlists);
        Assert.Null(list.ProfilePlaylists);
        var own = new Playlist { Id = "williams", Name = "williams", List = "fx", Games = { "fx:4" } };
        lib.Playlists.Add(own);
        lib.Playlists.Add(new Playlist { Id = "originals", Name = "Originals" }); // across all games: another menu, so it does not count

        var r = ProfileSync.SyncAll(lib, bundle, Now).Single();
        Assert.Equal(new[] { "Originals" }, r.Playlists);
        Assert.True(Of(lib, "profile:fx:originals")!.Off);            // the menus show what they showed
        Assert.Null(Of(lib, "profile:fx:williams"));                  // the owner has one of that name
        Assert.Equal(new[] { "fx:4" }, own.Games);
        Assert.Equal(new[] { "originals", "williams" }, list.ProfilePlaylists);

        // The owner renames theirs: the profile's Williams still does not appear, it was offered once.
        own.Name = "My Williams";
        Assert.Empty(ProfileSync.SyncAll(lib, bundle, Now));
        Assert.Null(Of(lib, "profile:fx:williams"));
        Assert.Equal(3, lib.Playlists.Count);
    }

    [Fact]
    public void A_removed_one_stays_removed_and_what_the_owner_set_stays()
    {
        using var t = new TempDir();
        var bundle = Fx(t);
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, bundle.Get("fx")!, null);
        var originals = Of(lib, "profile:fx:originals")!;
        originals.Off = true; originals.Color = "#abcdef"; originals.StartHere = true; originals.InAttract = true;
        lib.Playlists.Remove(Of(lib, "profile:fx:williams")!); // deleted in the companion

        // A newer profile: Williams gains a table, Originals is renamed and gains one, and there is a new playlist.
        Fx(t, """{ "name": "Funhouse", "code": "3" }, { "name": "Whirlwind", "code": "4" }""");
        var dir = Path.Combine(t.Path, "profiles", "fx", "playlists");
        File.WriteAllText(Path.Combine(dir, "Originals.multiball-playlist.json"),
            """{ "multiballPlaylist": 1, "name": "Zen Originals", "color": "#000000", "off": true, "games": [ { "name": "Two", "code": "2" }, { "name": "One", "code": "1" }, { "name": "Five", "code": "5" } ] }""");
        File.WriteAllText(Path.Combine(dir, "z-new.multiball-playlist.json"), """{ "multiballPlaylist": 1, "name": "New", "games": [ { "name": "Five", "code": "5" } ] }""");
        File.WriteAllText(Path.Combine(t.Path, "profiles", "fx", "tables.json"),
            """[ { "code": "1", "name": "One" }, { "code": "2", "name": "Two" }, { "code": "3", "name": "Funhouse" }, { "code": "4", "name": "Whirlwind" }, { "code": "5", "name": "Five" } ]""");
        var newer = ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 2);
        var r = ProfileSync.SyncAll(lib, newer, Now).Single();
        Assert.Null(Of(lib, "profile:fx:williams"));                       // removed: not back
        Assert.Same(originals, Of(lib, "profile:fx:originals"));
        Assert.Equal("Zen Originals", originals.Name);                     // its name and tables follow the profile
        Assert.Equal(new[] { "Two", "One", "Five" }, Names(lib, originals)); // the table that arrived with this update included
        Assert.Equal(("#abcdef", true, true, (bool?)true), (originals.Color, originals.Off, originals.StartHere, originals.InAttract)); // the owner's
        Assert.Equal(new[] { "New" }, r.Playlists);
        Assert.True(Of(lib, "profile:fx:z-new")!.Off);                        // new on a game the cabinet has: off
        Assert.Empty(ProfileSync.SyncAll(lib, newer, Now));
        Assert.Equal(new[] { "originals", "williams", "z-new" }, list.ProfilePlaylists);
    }

    [Fact]
    public void Where_tables_are_files_they_hold_the_tables_the_cabinet_has_under_the_usual_names()
    {
        using var t = new TempDir();
        var bundle = Shipped();
        var tables = Path.Combine(t.Path, "Tables");
        Directory.CreateDirectory(Path.Combine(tables, "Medieval Madness (Williams 1997)"));
        foreach (var name in new[] { @"Medieval Madness (Williams 1997)\Medieval Madness (Williams 1997) VPW 1.2.vpx", "Attack from Mars (Bally 1995).vpx", "My Own Table (Original 2024).vpx" })
            File.WriteAllText(Path.Combine(tables, name), "table");
        var lib = new Library(new LibraryData(), new StatsData());
        var list = ProfileSync.Create(lib.Data, bundle.Get("vpx")!, new Dictionary<string, string> { ["Tables"] = tables, ["Program"] = @"C:\none\vpx.exe" });

        var dmd = Of(lib.Data, "profile:vpx:dmd")!;
        Assert.True(dmd.Off);
        Assert.Empty(dmd.Games); // no table is known before the first scan
        lib.Scan();
        Assert.Equal(1, ProfileSync.MatchPlaylists(lib.Data, bundle));
        Assert.Equal(0, ProfileSync.MatchPlaylists(lib.Data, bundle));
        var inAny = new[] { "dmd", "em", "ss" }.SelectMany(id => Names(lib.Data, Of(lib.Data, $"profile:vpx:{id}")!)).ToList();
        Assert.Contains("Attack from Mars", inAny);
        Assert.Contains(inAny, n => n.StartsWith("Medieval Madness"));
        Assert.DoesNotContain("My Own Table", inAny);
        Assert.Equal(2, inAny.Count);

        // a table that goes missing leaves them, one that arrives joins them
        File.Delete(Path.Combine(tables, "Attack from Mars (Bally 1995).vpx"));
        lib.Scan();
        ProfileSync.MatchPlaylists(lib.Data, bundle);
        Assert.Single(new[] { "dmd", "em", "ss" }.SelectMany(id => Of(lib.Data, $"profile:vpx:{id}")!.Games));
        Assert.Equal(new[] { "dmd", "em", "ss" }, list.ProfilePlaylists);
    }

    [Fact]
    public void The_shipped_profiles_carry_exactly_these_playlists()
    {
        var bundle = Shipped();
        string[] Have(string id) => (bundle.Get(id)!.Playlists ?? new()).Select(p => $"{p.Name}:{(p.Off ? "off" : "on")}").ToArray();
        Assert.Equal(new[] { "Originals:on", "Williams:on" }, Have("pinball-fx"));
        Assert.Equal(new[] { "Exclusives:on", "Originals:on", "Williams:on" }, Have("pinball-fx-classic"));
        Assert.Empty(Have("pinball-fx-midnight"));
        Assert.Equal(new[] { "DMD:off", "EM:off", "SS:off" }, Have("vpx"));
        LayoutTests.ReadAsOlderVersion(bundle.ToJson(), bundle);

        foreach (var p in bundle.Profiles)
            foreach (var playlist in p.Playlists ?? new())
            {
                Assert.NotEmpty(playlist.Games);
                // code-based games name every table by a code the profile has; file-based ones by name and year
                if (p.TableValue != null) Assert.All(playlist.Games, g => Assert.Contains(p.Tables, tb => tb.Code == g.Code));
                else Assert.All(playlist.Games, g => Assert.True(g.Code == null && g.File == null && g.Year != null && !string.IsNullOrWhiteSpace(g.Name)));
            }

        // A new Pinball FX: both playlists on the wheel, every table of theirs found.
        var lib = new LibraryData();
        ProfileSync.Create(lib, bundle.Get("pinball-fx")!, null);
        foreach (var playlist in bundle.Get("pinball-fx")!.Playlists!)
            Assert.Equal(playlist.Games.Count, Of(lib, $"profile:pinball-fx:{playlist.Id}")!.Games.Count);
    }
}
