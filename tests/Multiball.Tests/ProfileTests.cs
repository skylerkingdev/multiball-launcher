using Multiball.Core;

namespace Multiball.Tests;

public class ProfileTests
{
    static Profile Fx(params string[] codes) => new()
    {
        Id = "fx", Name = "Pinball FX", TableValue = "Table",
        Fields = { new ProfileField { Id = "Steam", Default = "C:/Steam/steam.exe" } },
        Recipe = new Recipe { Target = "%Steam%", Arguments = "-applaunch 1 -Table {Table} {Mode} ", Defaults = { ["Mode"] = "" } },
        Tables = codes.Select(c => new ProfileTable { Code = c, Name = $"Table {c}", Manufacturer = "Zen", Year = 2020 }).ToList(),
    };

    [Fact]
    public void A_new_game_from_a_profile_gets_its_setup_and_every_table()
    {
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, Fx("1", "2"), new Dictionary<string, string> { ["Steam"] = "D:/Steam/steam.exe" });
        Assert.Equal("fx", list.Id);
        Assert.Equal("D:/Steam/steam.exe", lib.Recipes["fx"].Target);
        Assert.Equal("-applaunch 1 -Table {Table} {Mode}", lib.Recipes["fx"].Arguments); // trimmed, placeholders kept
        Assert.Equal(new[] { "fx:1", "fx:2" }, lib.Games.Select(g => g.Id));
        Assert.All(lib.Games, g => { Assert.False(g.Hidden); Assert.Null(g.Added); });
        Assert.False(ProfileSync.RecipeDiffers(lib, list, Fx()));
    }

    [Fact]
    public void A_detected_program_field_defaults_to_the_build_found_here()
    {
        var p = new Profile
        {
            Id = "vpx",
            Fields = { new ProfileField { Id = "Program", Kind = "file", Default = "C:/v/X64.exe" }, new ProfileField { Id = "Tables", Kind = "folder", Default = "C:/v/Tables" } },
            Detect = { "%Program%", "C:/v/BGFX64.exe", "C:/v/GL64.exe" },
        };
        Assert.Equal("C:/v/GL64.exe", ProfileSync.FieldsFor(p, null, path => path == "C:/v/GL64.exe")["Program"]);
        Assert.Equal("C:/v/X64.exe", ProfileSync.FieldsFor(p, null, path => path is "C:/v/X64.exe" or "C:/v/GL64.exe")["Program"]); // the default when it is here
        Assert.Equal("C:/v/X64.exe", ProfileSync.FieldsFor(p, null, _ => false)["Program"]); // nothing here: the default
        Assert.Equal("C:/v/Tables", ProfileSync.FieldsFor(p, null, _ => false)["Tables"]);
        Assert.Equal("D:/mine.exe", ProfileSync.FieldsFor(p, new Dictionary<string, string> { ["Program"] = "D:/mine.exe" }, _ => true)["Program"]);
    }

    [Fact]
    public void A_profile_update_adds_new_tables_and_leaves_the_users_alone()
    {
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, Fx("1", "2"), null);
        var one = lib.Games[0];
        one.Name = "My name"; one.Hidden = true; one.Favorite = true;
        var now = new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc);

        var r = ProfileSync.Sync(lib, list, Fx("2", "3"), now); // 1 left the profile, 3 is new
        Assert.Equal(new[] { "Table 3" }, r.Added);
        Assert.Equal(3, lib.Games.Count); // 1 stays
        Assert.Equal("My name", one.Name);
        Assert.True(one.Hidden && one.Favorite);
        var three = lib.Games.Single(g => g.Id == "fx:3");
        Assert.Equal(now, three.Added);
        Assert.False(three.Hidden);
        Assert.Empty(ProfileSync.Sync(lib, list, Fx("2", "3"), now).Added); // nothing twice

        list.NewTables = "hide";
        ProfileSync.Sync(lib, list, Fx("4"), now);
        Assert.True(lib.Games.Single(g => g.Id == "fx:4").Hidden);
    }

    [Fact]
    public void Tables_match_by_code_whatever_their_id()
    {
        var lib = new LibraryData { Lists = { new GameList { Id = "pfx", Recipe = "r" } }, Recipes = { ["r"] = new Recipe() } };
        lib.Games.Add(new Game { Id = "hand-made", List = "pfx", Values = { ["Table"] = "1" } });
        ProfileSync.Link(lib, lib.Lists[0], Fx("1", "2"), null);
        var r = ProfileSync.Sync(lib, lib.Lists[0], Fx("1", "2"), DateTime.UtcNow);
        Assert.Equal(new[] { "Table 2" }, r.Added);
        Assert.Equal("pfx:2", lib.Games[1].Id);
    }

    [Fact]
    public void The_launch_setup_follows_the_profile_only_until_the_user_changes_it()
    {
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, Fx(), null);
        var v2 = Fx(); v2.Recipe.StartTimeout = 90;
        Assert.True(ProfileSync.Sync(lib, list, v2, DateTime.UtcNow).RecipeUpdated);
        Assert.Equal(90, lib.Recipes["fx"].StartTimeout);

        lib.Recipes["fx"].CloseTimeout = 9; // the user's change
        var v3 = Fx(); v3.Recipe.StartTimeout = 120;
        Assert.False(ProfileSync.Sync(lib, list, v3, DateTime.UtcNow).RecipeUpdated);
        Assert.Equal(9, lib.Recipes["fx"].CloseTimeout);
        Assert.True(ProfileSync.RecipeDiffers(lib, list, v3)); // offered, not forced
        ProfileSync.UseProfileRecipe(lib, list, v3);
        Assert.Equal(120, lib.Recipes["fx"].StartTimeout);
        Assert.False(ProfileSync.RecipeDiffers(lib, list, v3));
    }

    [Fact]
    public void Linking_keeps_a_different_recipe_and_only_offers_the_profiles()
    {
        var lib = new LibraryData { Lists = { new GameList { Id = "pfx", Recipe = "r" } }, Recipes = { ["r"] = new Recipe { Target = "mine" } } };
        ProfileSync.Link(lib, lib.Lists[0], Fx(), null);
        var v2 = Fx(); v2.Recipe.StartTimeout = 90;
        Assert.False(ProfileSync.Sync(lib, lib.Lists[0], v2, DateTime.UtcNow).RecipeUpdated);
        Assert.Equal("mine", lib.Recipes["r"].Target);
        Assert.True(ProfileSync.RecipeDiffers(lib, lib.Lists[0], v2));
    }

    [Fact]
    public void Bundles_are_read_from_the_repo_layout_and_signed()
    {
        using var t = new TempDir();
        var src = Path.Combine(t.Path, "profiles", "fx");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "profile.json"), """{ "name": "FX", "tableValue": "Table", "recipe": { "target": "x" } }""");
        File.WriteAllText(Path.Combine(src, "tables.json"), """[ { "code": "1", "name": "One" } ]""");
        var b = ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 202612170000);
        Assert.Equal("fx", b.Profiles.Single().Id);
        Assert.Equal("One", b.Profiles[0].Tables.Single().Name);

        var path = Path.Combine(t.Path, ProfileSigning.BundleName);
        File.WriteAllText(path, b.ToJson());
        var (pem, pub) = UpdateSigning.NewKey();
        var m = ProfileSigning.Sign(pem, b.Serial, path);
        var bytes = File.ReadAllBytes(path);
        Assert.True(ProfileSigning.Verify(m, bytes, pub));
        Assert.False(ProfileSigning.Verify(m, bytes)); // not the project's key
        bytes[^2] ^= 1;
        Assert.False(ProfileSigning.Verify(m, bytes, pub));
        Assert.False(ProfileSigning.Verify(m with { Serial = m.Serial + 1 }, File.ReadAllBytes(path), pub));

        File.WriteAllText(Path.Combine(src, "tables.json"), """[ { "code": "1" }, { "code": "1" } ]""");
        Assert.Throws<InvalidDataException>(() => ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 1));

        // corrections travel in the bundle, and only on the entries that have them
        File.WriteAllText(Path.Combine(src, "tables.json"), """[ { "code": "1", "name": "One" }, { "code": "201", "name": "Diner", "was": [ { "code": "1201", "year": 0 } ] } ]""");
        var again = ProfileBundle.Parse(ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 2).ToJson());
        Assert.Null(again.Profiles[0].Tables[0].Was);
        var was = again.Profiles[0].Tables[1].Was!.Single();
        Assert.Equal("1201", was.Code);
        Assert.Equal(0, was.Year);
        Assert.True(was.Name == null && was.Manufacturer == null); // left out: they were right
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 2).ToJson(), "\"was\""));

        // a former code that is another table's code now would move that table's game
        File.WriteAllText(Path.Combine(src, "tables.json"), """[ { "code": "1" }, { "code": "2", "was": [ { "code": "1" } ] } ]""");
        Assert.Throws<InvalidDataException>(() => ProfileBundle.FromFolder(Path.Combine(t.Path, "profiles"), 1));
    }

    static Profile Corrected() => new()
    {
        Id = "fx", Name = "Pinball FX", TableValue = "Table", Recipe = new Recipe { Target = "x" },
        Tables =
        {
            new ProfileTable { Code = "201", Name = "Diner", Manufacturer = "Williams", Year = 1990, Was = new() { new() { Code = "1201", Year = 2026 } } },
            new ProfileTable { Code = "197", Name = "Elvira", Manufacturer = "Bally", Year = 1989, Was = new() { new() { Name = "Scared Stiff", Manufacturer = "Williams", Year = 2025 } } },
            new ProfileTable { Code = "198", Name = "Scared Stiff", Manufacturer = "Bally", Year = 1996, Was = new() { new() { Name = "Elvira", Manufacturer = "Williams", Year = 2025 } } },
            new ProfileTable { Code = "126", Name = "Hurricane", Manufacturer = "Williams", Year = 1991, Was = new() { new() { Manufacturer = "", Year = 0 } } },
        },
    };

    static LibraryData Wrong()
    {
        var lib = new LibraryData { Lists = { new GameList { Id = "fx", Name = "Pinball FX", Recipe = "fx", Profile = "fx" } }, Recipes = { ["fx"] = new Recipe { Target = "x" } } };
        lib.Games.Add(new Game { Id = "fx:1201", List = "fx", Name = "Diner", Manufacturer = "Williams", Year = 2026, Values = { ["Table"] = "1201" }, Favorite = true, PlaylistsOnly = true });
        lib.Games.Add(new Game { Id = "fx:197", List = "fx", Name = "Scared Stiff", Manufacturer = "Williams", Year = 2025, Values = { ["Table"] = "197" } });
        lib.Games.Add(new Game { Id = "fx:198", List = "fx", Name = "Elvira", Manufacturer = "Williams", Year = 2025, Values = { ["Table"] = "198" } });
        lib.Games.Add(new Game { Id = "fx:126", List = "fx", Name = "Hurricane", Manufacturer = "", Values = { ["Table"] = "126" } });
        lib.Games.Add(new Game { Id = "other:1201", List = "other", Name = "Not FX", Values = { ["Table"] = "1201" } });
        lib.Playlists.Add(new Playlist { Id = "p", Name = "Williams", Games = { "fx:198", "fx:1201" } });
        return lib;
    }

    [Fact]
    public void What_a_profile_had_wrong_is_put_right_in_the_games_that_still_have_it()
    {
        var lib = Wrong();
        var r = ProfileSync.Sync(lib, lib.Lists[0], Corrected(), DateTime.UtcNow);
        Assert.Empty(r.Added); // Diner is the game it was, not a second one
        Assert.Equal(new[] { "Diner", "Elvira", "Scared Stiff", "Hurricane" }, r.Corrected);

        var diner = lib.Games.Single(g => g.Name == "Diner");
        Assert.Equal(("fx:1201", "201"), (diner.Id, diner.Values["Table"])); // the same game: its pictures, plays and playlists stay
        Assert.Equal(1990, diner.Year);
        Assert.True(diner.Favorite && diner.PlaylistsOnly && diner.Added == null);
        // the two names were swapped: each game keeps its code (what it starts, and its pictures) and takes the right name
        Assert.Equal(("Elvira", "Bally", 1989), Label(lib, "fx:197"));
        Assert.Equal(("Scared Stiff", "Bally", 1996), Label(lib, "fx:198"));
        Assert.Equal(("Hurricane", "Williams", 1991), Label(lib, "fx:126")); // "" and 0: there was none
        Assert.Equal("1201", lib.Games.Single(g => g.Id == "other:1201").Values["Table"]); // another list is not this profile's
        Assert.Equal(new[] { "fx:198", "fx:1201" }, lib.Playlists[0].Games);

        var twice = ProfileSync.Sync(lib, lib.Lists[0], Corrected(), DateTime.UtcNow);
        Assert.Empty(twice.Corrected);
        Assert.Empty(twice.Added);
        Assert.Empty(ProfileSync.SyncAll(lib, new ProfileBundle { Profiles = { Corrected() } }, DateTime.UtcNow));
    }

    static (string, string?, int?) Label(LibraryData lib, string id) => lib.Games.Single(g => g.Id == id) is var g ? (g.Name, g.Manufacturer, g.Year) : default;

    [Fact]
    public void A_correction_leaves_what_the_user_changed()
    {
        var lib = Wrong();
        var mine = lib.Games.Single(g => g.Id == "fx:197");
        mine.Name = "Elvira 1"; mine.Year = 1989; // the user saw it was wrong and fixed it their way
        lib.Games.Single(g => g.Id == "fx:126").Manufacturer = "Williams Electronics";
        ProfileSync.Sync(lib, lib.Lists[0], Corrected(), DateTime.UtcNow);
        Assert.Equal(("Elvira 1", "Bally", 1989), Label(lib, "fx:197")); // only the maker was still the wrong one
        Assert.Equal(("Hurricane", "Williams Electronics", 1991), Label(lib, "fx:126"));

        // a list made from the corrected profile has nothing to correct
        var fresh = new LibraryData();
        var list = ProfileSync.Create(fresh, Corrected(), null);
        Assert.Empty(ProfileSync.Sync(fresh, list, Corrected(), DateTime.UtcNow).Corrected);
        Assert.Equal(new[] { "201", "197", "198", "126" }, fresh.Games.Select(g => g.Values["Table"]));
    }

    [Fact]
    public void A_table_added_twice_by_a_version_without_corrections_becomes_one_again()
    {
        // 0.9.53 and older add the right code next to the wrong one: two Diners, the old one starting nothing.
        var lib = Wrong();
        var now = new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);
        lib.Games.Add(new Game { Id = "fx:201", List = "fx", Name = "Diner", Manufacturer = "Williams", Year = 1990, Values = { ["Table"] = "201" }, Added = now, Hidden = true });
        lib.Playlists.Add(new Playlist { Id = "both", Name = "Both", Games = { "fx:201", "fx:1201" } });
        var r = ProfileSync.Sync(lib, lib.Lists[0], Corrected(), now);
        Assert.Contains("Diner", r.Corrected);
        Assert.Empty(r.Added);

        var diner = lib.Games.Single(g => g.Name == "Diner");
        Assert.Equal(("fx:201", "201"), (diner.Id, diner.Values["Table"])); // the one that starts the table, with its plays and pictures
        Assert.True(diner.Favorite && diner.PlaylistsOnly && !diner.Hidden && diner.Added == null); // what the user chose for the old one
        Assert.Equal(new[] { "fx:198", "fx:201" }, lib.Playlists[0].Games);
        Assert.Equal(new[] { "fx:201" }, lib.Playlists[1].Games);

        // the old one under a name of the user's own: the name moves too
        lib = Wrong();
        lib.Games[0].Name = "Diner (1990)";
        lib.Games.Add(new Game { Id = "fx:201", List = "fx", Name = "Diner", Values = { ["Table"] = "201" } });
        ProfileSync.Sync(lib, lib.Lists[0], Corrected(), now);
        Assert.Equal("Diner (1990)", lib.Games.Single(g => g.Values["Table"] == "201").Name);
    }

    [Fact]
    public void Every_game_found_is_added_in_one_step_as_adding_each_would()
    {
        using var t = new TempDir();
        var here = Path.Combine(t.Path, "Here"); Directory.CreateDirectory(here);
        File.WriteAllText(Path.Combine(here, "game.exe"), "");
        Profile Make(string id, string folder) => new()
        {
            Id = id, Name = id.ToUpperInvariant(), TableValue = "Table", Tables = { new() { Code = "1", Name = "One" } },
            Fields = { new() { Id = "Program", Label = "Program", Kind = "file", Default = Path.Combine(folder, "game.exe") } },
            Detect = { "%Program%" }, Recipe = new() { Target = "%Program%" },
            Playlists = new() { new() { Id = "all", Name = "All", Games = { new() { Name = "One", Code = "1" } } } },
        };
        var bundle = new ProfileBundle { Profiles = { Make("a", here), Make("b", Path.Combine(t.Path, "NotHere")), Make("c", here), Make("d", here) } };
        var lib = new LibraryData();
        ProfileSync.Create(lib, bundle.Get("c")!, null, "Mine"); // added before, under the owner's name

        var made = ProfileSync.CreateFound(lib, bundle);
        Assert.Equal(new[] { "a", "d" }, made.Select(l => l.Id));  // found and not yet added; b is not on this PC
        Assert.Equal(new[] { "Mine", "A", "D" }, lib.Lists.Select(l => l.Name));

        // the same as adding each with nothing filled in
        var one = new LibraryData();
        var single = ProfileSync.Create(one, bundle.Get("a")!, null);
        var a = lib.Lists.Single(l => l.Id == "a");
        Assert.Equal((single.Name, single.Recipe, single.ProfileRecipeHash), (a.Name, a.Recipe, a.ProfileRecipeHash));
        Assert.Equal(single.ProfileFields, a.ProfileFields);
        Assert.Equal(Path.Combine(here, "game.exe"), lib.Recipes["a"].Target);
        Assert.Single(lib.Games, g => g.List == "a");
        Assert.False(lib.Playlists.Single(p => p.Id == "profile:a:all").Off); // a new game: its playlists as the profile says

        Assert.Empty(ProfileSync.CreateFound(lib, bundle)); // nothing twice
    }
}