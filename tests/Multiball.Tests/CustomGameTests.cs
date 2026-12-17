using Multiball.Core;

namespace Multiball.Tests;

public class CustomGameTests
{
    [Fact]
    public void A_program_by_itself_is_one_entry()
    {
        var lib = new LibraryData();
        var list = CustomGames.Create(lib, new CustomGameSpec("CoinOps Arcade", "\"D:\\CoinOps\\CoinOps.exe\"", WatchProcess: "D:\\CoinOps\\retroarch.exe"));
        Assert.Equal("coinops-arcade", list.Id);
        var r = lib.Recipes[list.Recipe];
        Assert.Equal("D:\\CoinOps\\CoinOps.exe", r.Target); // quotes from "Copy as path" are dropped
        Assert.Equal("retroarch.exe", r.WatchProcess);
        var g = Assert.Single(lib.Games);
        Assert.Equal("CoinOps Arcade", g.Name);
        Assert.False(list.Capture);
    }

    [Fact]
    public void Typed_entries_carry_their_value_and_a_second_game_gets_its_own_ids()
    {
        var lib = new LibraryData();
        var spec = new CustomGameSpec("My arcade", "C:\\arcade.exe", "--game {Value}", Entries: "Galaga = galaga\r\n\r\nPac-Man=pacman\nGalaga = again\nTest");
        CustomGames.Create(lib, spec);
        Assert.Equal(new[] { "my-arcade:galaga", "my-arcade:pac-man", "my-arcade:test" }, lib.Games.Select(g => g.Id));
        Assert.Equal("pacman", lib.Games[1].Values["Value"]);
        Assert.Empty(lib.Games[2].Values);
        var second = CustomGames.Create(lib, spec);
        Assert.Equal("my-arcade-2", second.Id);
        Assert.Equal("my-arcade-2", second.Recipe);
        Assert.Equal(6, lib.Games.Count);
    }

    [Fact]
    public void A_folder_game_gets_a_source_and_no_typed_entries()
    {
        var lib = new LibraryData();
        var list = CustomGames.Create(lib, new CustomGameSpec("Roms", "C:\\emu.exe", "\"{File}\"", Folder: "D:\\roms", Pattern: "*.zip"));
        var src = Assert.Single(list.Sources);
        Assert.Equal(("D:\\roms", "*.zip"), (src.Folder, src.Pattern));
        Assert.Empty(lib.Games); // the scan finds them
    }

    [Theory]
    [InlineData("", "x.exe", null, null)]
    [InlineData("A", " ", null, null)]
    [InlineData("A", "x.exe", "D:\\roms", "Game")]
    public void Incomplete_setups_are_refused(string name, string target, string? folder, string? entries)
    {
        var s = new CustomGameSpec(name, target, Folder: folder, Entries: entries);
        Assert.NotNull(CustomGames.Problem(s));
        Assert.Throws<ArgumentException>(() => CustomGames.Create(new LibraryData(), s));
    }
}
