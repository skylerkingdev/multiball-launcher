using Multiball.Core;
using Xunit;

public class PlaylistTransferTests
{
    static LibraryData Cabinet(string listId, string listName, string? profile, params Game[] games)
    {
        var lib = new LibraryData();
        lib.Lists.Add(new GameList { Id = listId, Name = listName, Profile = profile });
        foreach (var g in games) { g.List = listId; lib.Games.Add(g); }
        return lib;
    }

    [Fact]
    public void A_playlist_goes_to_another_cabinet_by_profile_file_name_and_name()
    {
        var here = Cabinet("vpx", "Visual Pinball X", "vpx",
            new Game { Id = "vpx:a", Name = "Elvira and the Party Monsters", Manufacturer = "Bally", Year = 1989, File = @"C:\T\Elvira\Elvira and the Party Monsters (Bally 1989).vpx" },
            new Game { Id = "vpx:b", Name = "Medieval Madness", Year = 1997, File = @"C:\T\mm.vpx" },
            new Game { Id = "vpx:c", Name = "Attack from Mars", Year = 1995 });
        here.Playlists.Add(new Playlist { Id = "williams", Name = "Williams", List = "vpx", Color = "#aa0000", InAttract = true, Games = { "vpx:b", "vpx:c", "vpx:a" } });
        var file = PlaylistTransfer.Export(here, here.Playlists[0]);
        Assert.Equal("vpx", file.List!.Profile);
        Assert.Equal("mm.vpx", file.Games[0].File); // the file's name only: folders differ between cabinets

        // There: the game is named differently, the files are elsewhere and renamed, one table is missing.
        var there = Cabinet("x1", "VPX", "vpx",
            new Game { Id = "x1:1", Name = "Medieval Madness (Williams 1997)", Year = 1997, File = @"D:\Tables\MM\mm.vpx" },
            new Game { Id = "x1:2", Name = "elvira and the party monsters", Year = 1989, File = @"D:\Tables\other.vpx" });
        var r = PlaylistTransfer.Import(there, file);
        Assert.Null(r.Error);
        Assert.Equal("x1", r.Playlist!.List);
        Assert.Equal(new[] { "x1:1", "x1:2" }, r.Playlist.Games); // by file name, then by name and year
        Assert.Equal(new[] { "Attack from Mars (1995)" }, r.Missing);
        Assert.Equal("#aa0000", r.Playlist.Color);
        Assert.True(r.Playlist.InAttract);
    }

    [Fact]
    public void A_cabinet_without_the_game_says_so_and_a_name_already_used_gets_its_own()
    {
        var file = new PlaylistFile { Name = "Williams", List = new() { Name = "Pinball FX", Profile = "pinball-fx" }, Games = { new() { Name = "Fish Tales" } } };
        Assert.Equal("There is no Pinball FX here: add that game first.", PlaylistTransfer.Import(Cabinet("vpx", "VPX", "vpx"), file).Error);

        var lib = Cabinet("fx", "FX", "pinball-fx", new Game { Id = "fx:1", Name = "Fish Tales" });
        lib.Playlists.Add(new Playlist { Id = "williams", Name = "Williams", List = "fx" });
        var r = PlaylistTransfer.Import(lib, file);
        Assert.Equal("Williams (imported)", r.Playlist!.Name);
        Assert.Equal("williams-imported", r.Playlist.Id);
        Assert.Equal(new[] { "fx:1" }, r.Playlist.Games);

        Assert.NotNull(PlaylistTransfer.Import(lib, new PlaylistFile { MultiballPlaylist = 2, Name = "x" }).Error);
    }
}
