using System.Text;
using System.Text.Json;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.Tests;

public class TableSpreadsheetTests
{
    const string Sheet = """
        [ 5, {"id":"x"}, {"name":"no id"},
          {"id":"a1","name":"The Avengers (Pro)","manufacturer":"Stern","year":2012,"tableFiles":[
            {"id":"t1","tableFormat":"VPX","version":"1.1.0","authors":["Hanibal","GTXJoe","Retro27"],"updatedAt":1755302400000,"urls":[{"url":"https://example.org/1"}]},
            {"id":"t2","tableFormat":"VPX","version":"v1.4.2","authors":["Cheese3075","GTXJoe","Retro27"],"updatedAt":1794960000000,"comment":"4k Mod","features":["MOD"],"urls":[{"url":"javascript:alert(1)"}]},
            {"id":"t3","tableFormat":"FP","version":"1.3","authors":["Cheese"]}]},
          {"id":"a2","name":"The Avengers - TV Series","manufacturer":"Original","year":2023,"tableFiles":[{"id":"t4","tableFormat":"VPX","version":"1.3","authors":["GTXJoe"]}]},
          {"id":"i1","name":"Independence Day","manufacturer":"Sega","year":1996,"tableFiles":[{"id":"t5","tableFormat":"VPX","version":"2","authors":["Ann Other","Bob Writer"]}]},
          {"id":"s1","name":"Space Jam","manufacturer":"Sega","year":1996,"tableFiles":[{"id":"t6","tableFormat":"VPX","version":"2","authors":["Ann Other"]}]},
          {"id":"m1","name":"Twin","manufacturer":"Bally","year":1980,"tableFiles":[{"id":"t7","version":"1"}]},
          {"id":"m2","name":"Twin","manufacturer":"Bally","year":1980,"tableFiles":[{"id":"t8","version":"1"}]} ]
        """;

    static SheetGame? Find(string name, string? maker, int? year, string? version = null, string? authors = null, string? own = null, string? file = null)
    {
        using var sheet = JsonDocument.Parse(Sheet);
        return TableSpreadsheet.Find(sheet, name, maker, year, new(own, version, authors, null, default, null, null), file);
    }

    // One game with the original line (Ann), somebody's mods of it, and a line of the second author's own.
    static SheetUpdate? Newer(string? version, string? authors, string? file = null)
    {
        static string T(string v, params string[] by) => $$"""{"tableFormat":"VPX","version":"{{v}}","authors":["{{string.Join("\",\"", by)}}"],"urls":[{"url":"https://example.org/{{v}}"}]}""";
        using var sheet = JsonDocument.Parse($$"""
            [{"id":"g","name":"Genie Lamp","manufacturer":"Acme","year":1996,"tableFiles":[
              {{T("1.3", "Ann Other", "Bob Writer")}}, {{T("1.5", "Ann Other", "Bob Writer", "Cid")}}, {{T("1.10-2.6", "Ann Other")}},
              {{T("3.0", "Modder", "Ann Other", "Bob Writer")}}, {{T("1.2.3f", "Bob Writer")}}]}]
            """);
        return TableSpreadsheet.Find(sheet, "Genie Lamp", "Acme", 1996, new(null, version, authors, null, default, null, null), file)!.Newer;
    }

    [Theory]
    [InlineData("1.0", "Ann Other, Bob Writer", null, "1.5")] // not the mod's 3.0, nor what is no plain version
    [InlineData("1.3", "Ann Other", null, "1.5")]
    [InlineData("VPW Mod v1.4", "Ann Other", null, "1.5")]
    [InlineData("1.0", "Ann Other", @"C:\T\Genie4k 1.3.vpx", "1.5")]
    [InlineData("1.0", "Ann Other", @"C:\T\Genie4k 1.5.vpx", null)] // the author gave the version only in the file's name
    [InlineData("1.5.0", "Ann Other", null, null)]
    [InlineData("2", "Ann Other", null, null)]
    [InlineData("1.2.3e", "Bob Writer", null, "1.2.3f")]
    [InlineData("1.2.3", "Bob Writer", null, null)] // the letter alone tells nothing
    [InlineData("1.0", "Somebody Else", null, null)]
    [InlineData("1.0", null, null, null)]
    [InlineData(null, "Ann Other", null, null)]
    [InlineData("final", "Ann Other", @"C:\T\Genie (Acme 1996).vpx", null)]
    public void A_higher_version_by_the_same_first_author_may_be_newer(string? version, string? authors, string? file, string? newer) =>
        Assert.Equal(newer, Newer(version, authors, file)?.Version);

    [Theory]
    [InlineData("'v1.4 - Ann - new flippers", "1.4", true)]
    [InlineData("  ' 1.4 Release", "1.4", true)]
    [InlineData("' Version 1.4: lights", "v1.4", true)]
    [InlineData("'*** V1.4", "1.4", true)]
    [InlineData("'1.4.1 fixes", "1.4", false)]
    [InlineData("'1.4b fixes", "1.4", false)]
    [InlineData("' 1.4 = louder", "1.4", false)]
    [InlineData("Volume = 1.4", "1.4", false)]
    [InlineData("' needs core.vbs 1.4", "1.4", false)]
    [InlineData("", "1.4", false)]
    public void A_version_in_the_scripts_change_notes_is_installed(string line, string version, bool noted) =>
        Assert.Equal(noted, TableSpreadsheet.InNotes($"Option Explicit\r\n{line}\r\nDim x", version));

    [Fact]
    public void What_may_be_newer_says_what_it_was_compared_with()
    {
        var n = Newer("v1.0", "Ann Other", @"C:\T\Genie4k 1.3.vpx")!;
        Assert.Equal(("1.3", "https://example.org/1.5"), (n.Yours, n.Url)); // the higher of the two
    }

    [Fact]
    public void An_updated_table_finds_its_game_and_the_closest_entry_first()
    {
        var g = Find("Avengers", "Stern", 2012, "1.3", "Cheese, Hanhibal ,GTXJoe, Retro27", "Avengers Pro (Stern 2012)")!;
        Assert.Equal("The Avengers (Pro) (Stern 2012)", g.Title);
        Assert.Equal(["v1.4.2", "1.1.0"], g.Tables.Select(t => t.Version)); // VPX only
        Assert.Equal(3, g.Tables[0].Shared); // Cheese is Cheese3075
        Assert.DoesNotContain(g.Tables, t => t.Installed);
        Assert.Null(g.Tables[0].Url); // web links only
        Assert.Equal("https://example.org/1", g.Tables[1].Url);
    }

    [Fact]
    public void The_same_version_by_the_same_authors_is_the_installed_one()
    {
        var t = Find("Avengers", "Stern", 2012, "V1.1", "Hanibal & GTXJoe")!.Tables[0];
        Assert.True(t.Installed);
        Assert.Equal("1.1.0", t.Version);
        Assert.DoesNotContain(Find("Avengers", "Stern", 2012, "1.1.0", "Somebody Else")!.Tables, x => x.Installed); // the number alone proves nothing
    }

    [Fact]
    public void Another_name_is_found_by_year_and_authors_and_a_guess_is_never_made()
    {
        Assert.Equal("Independence Day (Sega 1996)", Find("ID4", "Sega", 1996, "2", "Ann Other, Bob Writer")?.Title);
        Assert.Null(Find("ID4", "Sega", 1996, "2", "Ann Other"));
        Assert.Null(Find("Twin", "Bally", 1980)); // two fit equally well
        Assert.Null(Find("Space Jam", "Bally", 1980)); // the name alone, by another maker in another year
        Assert.NotNull(Find("Space Jam", null, null));
        Assert.Null(Find("Unknown", null, null));
    }

    [Fact]
    public void A_file_that_is_no_table_has_only_its_date()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".vpx");
        File.WriteAllText(path, "not a table");
        File.WriteAllText(Path.ChangeExtension(path, ".directb2s"), "<?xml version=\"1.0\"?><DirectB2SData Version=\"1.2\"><Name Value=\"My glass\"/><Author Value=\"Ann\"/><Images><x/></Images></DirectB2SData>");
        try
        {
            var i = VpxFile.Read(path);
            Assert.Null(i.Version);
            Assert.Equal(File.GetLastWriteTimeUtc(path), i.FileChanged);
            Assert.Equal(("My glass", "Ann"), (i.Backglass, i.BackglassAuthor));
        }
        finally { File.Delete(path); File.Delete(Path.ChangeExtension(path, ".directb2s")); }
    }
}
