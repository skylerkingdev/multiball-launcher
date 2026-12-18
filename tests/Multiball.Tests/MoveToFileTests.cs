using Multiball.Core;
using Xunit;

public class MoveToFileTests
{
    [Fact]
    public void A_table_updated_under_a_new_file_name_keeps_its_pictures_plays_and_playlists()
    {
        var root = Path.Combine(Path.GetTempPath(), "mb-move-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var lib = new Library(new LibraryData(), new StatsData()) { CaptureFolder = Path.Combine(root, "captures") };
            var game = new Game { Id = @"vpx:C:\T\Elvira\Elvira v1.vpx", List = "vpx", Name = "Elvira", File = @"C:\T\Elvira\Elvira v1.vpx", Favorite = true };
            lib.Data.Games.Add(game);
            lib.Data.Playlists.Add(new Playlist { Id = "bally", Name = "Bally", Games = { game.Id } });
            lib.StatsFor(game.Id).Plays = 7;
            var picture = lib.CapturePath(game, "Playfield")!;
            Directory.CreateDirectory(Path.GetDirectoryName(picture)!);
            File.WriteAllText(picture, "png");

            lib.MoveToFile(game, @"C:\T\Elvira\Elvira v2.vpx");

            Assert.Equal(@"vpx:C:\T\Elvira\Elvira v2.vpx", game.Id);
            Assert.Equal(@"C:\T\Elvira\Elvira v2.vpx", game.File);
            Assert.True(game.Favorite);
            Assert.Equal(new[] { game.Id }, lib.Data.Playlists[0].Games);
            Assert.Equal(7, lib.StatsFor(game.Id).Plays);
            Assert.False(lib.Stats.Games.ContainsKey(@"vpx:C:\T\Elvira\Elvira v1.vpx"));
            Assert.True(File.Exists(lib.CapturePath(game, "Playfield")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
