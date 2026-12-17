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
    }
}
