using Multiball.Core;

namespace Multiball.Tests;

public class CustomGameTests
{
    [Fact]
    public void Full_paths_that_are_not_there_are_caught_but_names_urls_and_placeholders_are_left_alone()
    {
        static bool None(string _) => false;
        Assert.Contains(@"C:\Games\Typo.exe", CustomGames.Missing(@"""C:\Games\Typo.exe""", null, null, None, None));
        Assert.Contains(@"D:\Roms", CustomGames.Missing(null, null, @"D:\Roms", None, None));
        Assert.Null(CustomGames.Missing("notepad", null, null, None, None));
        Assert.Null(CustomGames.Missing("steam://rungameid/442120", null, null, None, None));
        Assert.Null(CustomGames.Missing(@"C:\Games\{Value}.exe", null, null, None, None));
        Assert.Null(CustomGames.Missing(@"C:\Windows\notepad.exe", @"C:\Windows", null, p => p.EndsWith(".exe"), p => p == @"C:\Windows"));
    }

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

    [Fact]
    public void A_game_can_be_edited_after_setup()
    {
        var lib = new LibraryData();
        var list = CustomGames.Create(lib, new CustomGameSpec("My arcade", "C:\\arcade.exe", "--game {Value}", Entries: "Galaga = galaga"));
        var read = CustomGames.Read(lib, list);
        Assert.Equal("Galaga = galaga", read.Entries);
        Assert.Null(CustomGames.Apply(lib, list, read with { Target = "\"D:\\new.exe\"", Entries = "galaga = gal2\nDig Dug = digdug" }, out var added));
        Assert.Equal(1, added);
        Assert.Equal("D:\\new.exe", lib.Recipes[list.Recipe].Target);
        Assert.Equal("gal2", lib.Games[0].Values["Value"]); // matched by name, any case
        Assert.Equal("Dig Dug", lib.Games[1].Name);
        Assert.NotNull(CustomGames.Apply(lib, list, read with { Target = "" }, out _));
    }

    [Fact]
    public void Editing_a_shared_recipe_gives_the_game_its_own()
    {
        var lib = new LibraryData();
        lib.Recipes["shared"] = new Recipe { Target = "a.exe" };
        var one = new GameList { Id = "one", Recipe = "shared" };
        var two = new GameList { Id = "two", Recipe = "shared" };
        lib.Lists.AddRange(new[] { one, two });
        Assert.Null(CustomGames.Apply(lib, one, new ListSetup("b.exe", Folder: "D:\\x"), out _));
        Assert.Equal("one", one.Recipe);
        Assert.Equal(("a.exe", "b.exe"), (lib.Recipes["shared"].Target, lib.Recipes["one"].Target));
        Assert.Equal("D:\\x", Assert.Single(one.Sources).Folder);
    }

    [Fact]
    public void Removing_a_game_takes_its_entries_playlists_and_own_setup()
    {
        var lib = new LibraryData();
        var a = CustomGames.Create(lib, new CustomGameSpec("A", "a.exe", Entries: "One\nTwo"));
        var b = CustomGames.Create(lib, new CustomGameSpec("B", "b.exe", Entries: "Three"));
        lib.Playlists.Add(new Playlist { Id = "mine", List = a.Id, Games = { "a:one" } });
        lib.Playlists.Add(new Playlist { Id = "across", Games = { "a:two", "b:three" } });
        Assert.Equal(2, CustomGames.Remove(lib, a));
        Assert.Equal(new[] { "b:three" }, lib.Games.Select(g => g.Id));
        Assert.Equal(new[] { "b:three" }, Assert.Single(lib.Playlists).Games);
        Assert.False(lib.Recipes.ContainsKey(a.Recipe));
        Assert.True(lib.Recipes.ContainsKey(b.Recipe));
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
