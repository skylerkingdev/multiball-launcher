using System.Text.Json;
using Multiball.Core;

namespace Multiball.Tests;

/// <summary>Tests never read a game's real log or the real registry of the PC they run on (a VPX or a Steam installed here would be "found").</summary>
static class NoRealLogs
{
    public static Func<string, string, string?> Real = null!;

    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init()
    {
        Real = ProfileSync.ReadLog;
        ProfileSync.ReadLog = (_, _) => null;
        RealRegistry = ProfileSync.ReadRegistry;
        ProfileSync.ReadRegistry = (_, _) => null;
        Steam.FindRoot = () => null; // nor a Steam that is installed here
    }

    public static Func<string, string, string?> RealRegistry = null!;
}

// VPX without a fixed layout, and profiles that find their game: placement rules with a condition, tables in folders
// of their own or next to each other, what a game's own folder is, and where a profile field's value is found.
public class LayoutTests
{
    static readonly string Root = FindRoot();

    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Multiball.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("solution folder not found");
    }

    static ProfileBundle Shipped() => ProfileBundle.FromFolder(Path.Combine(Root, "profiles"), 1);
    static Profile Vpx() => Shipped().Get("vpx")!;

    // ------------------------------------------------------------------ what installed older versions can read

    // The profile bundle's classes as 0.9.55 has them. Installed copies of that version receive new signed bundles and
    // read them with these: a property they do not know is skipped, one that changed its type makes the whole bundle
    // unreadable. So bundles only ever gain new optional properties.
    sealed class OldBundle { public long Serial { get; set; } public List<OldProfile> Profiles { get; set; } = new(); }
    sealed class OldProfile
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public List<OldField> Fields { get; set; } = new();
        public OldRecipe Recipe { get; set; } = new();
        public OldListDefaults List { get; set; } = new();
        public List<string> Detect { get; set; } = new();
        public string? TableValue { get; set; }
        public List<OldTable> Tables { get; set; } = new();
    }
    sealed class OldField { public string Id { get; set; } = ""; public string Label { get; set; } = ""; public string Default { get; set; } = ""; public string Kind { get; set; } = "text"; }
    sealed class OldRecipe
    {
        public string Target { get; set; } = "";
        public string Arguments { get; set; } = "";
        public string? WorkingDirectory { get; set; }
        public string? WatchProcess { get; set; }
        public int StartTimeout { get; set; } = 60;
        public int CloseTimeout { get; set; } = 4;
        public int HangTimeout { get; set; } = 30;
        public int MinRunTime { get; set; } = 5;
        public List<OldOption> Options { get; set; } = new();
        public Dictionary<string, string> Defaults { get; set; } = new();
        public List<string> ProtectedFiles { get; set; } = new();
    }
    sealed class OldOption { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public Dictionary<string, string> Values { get; set; } = new(); }
    sealed class OldListDefaults
    {
        public bool Capture { get; set; }
        public int CaptureDelay { get; set; } = 12;
        public bool InAttract { get; set; } = true;
        public List<OldSource> Sources { get; set; } = new();
        public List<OldRule> Placement { get; set; } = new();
    }
    sealed class OldSource { public string Folder { get; set; } = ""; public string Pattern { get; set; } = "*.*"; public List<string> Exclude { get; set; } = new(); }
    sealed class OldRule { public string Pattern { get; set; } = ""; public string Target { get; set; } = ""; }
    sealed class OldTable
    {
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Manufacturer { get; set; }
        public int? Year { get; set; }
        public List<OldWas>? Was { get; set; }
    }
    sealed class OldWas { public string? Code { get; set; } public string? Name { get; set; } public string? Manufacturer { get; set; } public int? Year { get; set; } }

    internal static void ReadAsOlderVersion(string bundleJson, ProfileBundle now)
    {
        var old = JsonSerializer.Deserialize<OldBundle>(bundleJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(now.Serial, old.Serial);
        Assert.Equal(now.Profiles.Select(p => p.Id), old.Profiles.Select(p => p.Id));
        foreach (var (o, n) in old.Profiles.Zip(now.Profiles))
        {
            Assert.Equal(n.Name, o.Name);
            Assert.Equal(n.Recipe.Target, o.Recipe.Target);
            Assert.Equal(n.Recipe.Arguments, o.Recipe.Arguments);
            Assert.Equal(n.Fields.Select(f => (f.Id, f.Default, f.Kind)), o.Fields.Select(f => (f.Id, f.Default, f.Kind)));
            Assert.Equal(n.Detect, o.Detect);
            Assert.Equal(n.TableValue, o.TableValue);
            Assert.Equal(n.Tables.Select(t => (t.Code, t.Name)), o.Tables.Select(t => (t.Code, t.Name)));
            Assert.Equal(n.List.Sources.Select(s => (s.Folder, s.Pattern)), o.List.Sources.Select(s => (s.Folder, s.Pattern)));
            Assert.Equal(n.List.Placement.Select(r => (r.Pattern, r.Target)), o.List.Placement.Select(r => (r.Pattern, r.Target)));
        }
    }

    [Fact]
    public void The_shipped_bundle_is_read_by_an_older_version()
    {
        var bundle = Shipped();
        var json = bundle.ToJson();
        Assert.Contains("\"ifExists\"", json);
        Assert.Contains("\"find\"", json);
        Assert.Contains("\"placementWas\"", json);
        ReadAsOlderVersion(json, bundle);

        // An older version takes the first rule whose pattern matches, whatever its condition: for VPX that must be
        // the rule it always had (the table's own pinmame folder), so the rules with a condition come first.
        var rules = JsonSerializer.Deserialize<OldBundle>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Profiles.Single(p => p.Id == "vpx").List.Placement;
        string First(string file) => rules.First(r => Placement.Matches(r.Pattern, file)).Target;
        Assert.Equal(@"{GameFolder}\pinmame\roms", First("mm_109c.zip"));
        Assert.Equal(@"{GameFolder}\pinmame\nvram", First("mm_109c.nv"));
        Assert.Equal(@"{GameFolder}\serum\{Rom}", First("mm_109c.cRZ"));
        Assert.Equal(@"{GameFolder}\pinmame\altcolor\{Rom}", First("pin2dmd.pal"));
    }

    // ------------------------------------------------------------------ placement

    sealed class Cabinet : IDisposable
    {
        public readonly TempDir Dir = new();
        public readonly Library Lib = new(new LibraryData(), new StatsData());
        public readonly GameList List;
        public string Tables => Path.Combine(Dir.Path, "Tables");
        public string PinMame => Path.Combine(Dir.Path, "VPinMAME");

        public Cabinet(bool pinmame = true)
        {
            Directory.CreateDirectory(Tables);
            var fields = new Dictionary<string, string> { ["Program"] = Path.Combine(Dir.Path, "VPinballX64.exe"), ["Tables"] = Tables, ["ExtraArguments"] = "" };
            foreach (var (id, sub) in new[] { ("Roms", "roms"), ("Nvram", "nvram"), ("AltColor", "altcolor") })
            {
                if (pinmame) Directory.CreateDirectory(Path.Combine(PinMame, sub));
                fields[id] = pinmame ? Path.Combine(PinMame, sub) : "";
            }
            List = ProfileSync.Create(Lib.Data, Vpx(), fields);
        }

        public Game Table(string relative, bool onDisk = true)
        {
            var file = Path.Combine(Tables, relative);
            if (onDisk)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "table");
            }
            var g = new Game { Id = $"{List.Id}:{file}", List = List.Id, Name = Path.GetFileNameWithoutExtension(file), File = file };
            Lib.Data.Games.Add(g);
            return g;
        }

        /// <summary>Where a file for this game goes, as file transfer decides it; null: no rule holds, so it is asked.</summary>
        public string? PlaceFor(Game? game, string gameFolder, bool ownFolder, string file)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["GameFolder"] = gameFolder, ["Rom"] = "mm_109c" };
            var own = Placement.OwnFolders(Lib, List);
            var others = ownFolder ? own.Where(kv => kv.Key != game).Select(kv => kv.Value).ToList() : null;
            var rule = Placement.Match(List, file, r => Placement.Holds(r, values, others));
            return rule == null ? null : Placement.ResolveTarget(rule.Target, values);
        }

        public void Dispose() => Dir.Dispose();
    }

    [Fact]
    public void A_table_with_a_pinmame_folder_keeps_its_rom_there()
    {
        using var c = new Cabinet();
        var mm = c.Table(@"Medieval Madness\Medieval Madness.vpx");
        var folder = Path.Combine(c.Tables, "Medieval Madness");
        Directory.CreateDirectory(Path.Combine(folder, "pinmame"));
        Assert.Equal(Path.Combine(folder, "pinmame", "roms"), c.PlaceFor(mm, folder, true, "mm_109c.zip"));
        Assert.Equal(Path.Combine(folder, "pinmame", "nvram"), c.PlaceFor(mm, folder, true, "mm_109c.nv"));
        Assert.Equal(Path.Combine(folder, "serum", "mm_109c"), c.PlaceFor(mm, folder, true, "mm_109c.cRZ"));
        Assert.Equal(Path.Combine(folder, "pinmame", "altcolor", "mm_109c"), c.PlaceFor(mm, folder, true, "pin2dmd.pal"));
        Assert.Equal(folder, c.PlaceFor(mm, folder, true, "Medieval Madness.directb2s"));
    }

    [Fact]
    public void Tables_that_share_a_folder_use_pinmames_folders()
    {
        using var c = new Cabinet();
        var mm = c.Table("Medieval Madness.vpx");
        c.Table("Attack from Mars.vpx");
        Assert.Equal(Path.Combine(c.PinMame, "roms"), c.PlaceFor(mm, c.Tables, false, "mm_109c.zip"));
        Assert.Equal(Path.Combine(c.PinMame, "nvram"), c.PlaceFor(mm, c.Tables, false, "mm_109c.nv"));
        Assert.Equal(Path.Combine(c.PinMame, "altcolor", "mm_109c"), c.PlaceFor(mm, c.Tables, false, "mm_109c.cRZ"));
        Assert.Equal(Path.Combine(c.PinMame, "altcolor", "mm_109c"), c.PlaceFor(mm, c.Tables, false, "pin2dmd.pal"));
        Assert.Equal(c.Tables, c.PlaceFor(mm, c.Tables, false, "Medieval Madness.directb2s")); // next to the table, as always
        // a new table goes next to the others, and so does not get a pinmame folder of its own
        Assert.False(Placement.NewGameGetsFolder(c.Lib, c.List));
    }

    [Fact]
    public void Without_a_pinmame_folder_anywhere_the_owner_is_asked()
    {
        using var c = new Cabinet(pinmame: false);
        Assert.DoesNotContain(c.List.Placement, r => r.Target.Length > 0 && !r.Target.StartsWith("{GameFolder}")); // no rule into a folder that was not found
        var mm = c.Table("Medieval Madness.vpx");
        Assert.Null(c.PlaceFor(mm, c.Tables, false, "mm_109c.zip"));
        Assert.Null(c.PlaceFor(mm, c.Tables, false, "pin2dmd.pal"));
        Assert.Equal(c.Tables, c.PlaceFor(mm, c.Tables, false, "Medieval Madness.directb2s"));
    }

    [Fact]
    public void A_new_table_is_filed_the_way_the_other_tables_are()
    {
        using var c = new Cabinet();
        Assert.True(Placement.NewGameGetsFolder(c.Lib, c.List)); // no table yet: a folder of its own, as before

        c.Table(@"Attack from Mars\Attack from Mars.vpx");
        c.Table(@"Elvira\Elvira.vpx");
        c.Table("Loose.vpx");
        Directory.CreateDirectory(Path.Combine(c.Tables, "Attack from Mars", "pinmame"));
        Assert.Equal(2, Placement.OwnFolders(c.Lib, c.List).Count);
        Assert.True(Placement.NewGameGetsFolder(c.Lib, c.List)); // two of three have their own folder

        // Its folder is not made yet: the other tables keep their ROMs in their own pinmame folder, so this one does too.
        var folder = Path.Combine(c.Tables, "Medieval Madness");
        Assert.Equal(Path.Combine(folder, "pinmame", "roms"), c.PlaceFor(null, folder, true, "mm_109c.zip"));
        // A table whose own folder has no pinmame folder yet (its ROM comes later) is filed the same way.
        var elvira = c.Lib.Data.Games[1];
        Assert.Equal(Path.Combine(c.Tables, "Elvira", "pinmame", "roms"), c.PlaceFor(elvira, Path.Combine(c.Tables, "Elvira"), true, "elvira.zip"));

        // Own folders, but no table keeps a pinmame folder: PinMAME's folders.
        Directory.Delete(Path.Combine(c.Tables, "Attack from Mars", "pinmame"));
        Assert.Equal(Path.Combine(c.PinMame, "roms"), c.PlaceFor(null, folder, true, "mm_109c.zip"));

        c.Table("Loose 2.vpx");
        c.Table("Loose 3.vpx");
        Assert.False(Placement.NewGameGetsFolder(c.Lib, c.List)); // two of five: next to the others
    }

    // ------------------------------------------------------------------ a game's own folder

    [Fact]
    public void A_folder_is_a_games_own_only_when_nothing_else_is_in_it()
    {
        using var c = new Cabinet();
        var alone = c.Table(@"Alone\Alone.vpx");
        Assert.Equal(Path.Combine(c.Tables, "Alone"), Placement.GameFolder(c.Lib, alone));

        // another list's game in the same folder, its path written in another case
        c.Lib.Data.Lists.Add(new GameList { Id = "fp", Recipe = "fp", Sources = { new FolderSource { Folder = c.Tables.ToUpperInvariant(), Pattern = "*.fpt" } } });
        var mixed = c.Table(@"Mixed\Mixed.vpx");
        c.Lib.Data.Games.Add(new Game { Id = "fp:x", List = "fp", File = Path.Combine(c.Tables.ToUpperInvariant(), "MIXED", "Other.fpt") });
        Assert.Null(Placement.GameFolder(c.Lib, mixed));
        Assert.DoesNotContain(mixed, Placement.OwnFolders(c.Lib, c.List).Keys);

        // a game further down
        var upper = c.Table(@"Group\Upper.vpx");
        c.Table(@"Group\Lower\Lower.vpx");
        Assert.Null(Placement.GameFolder(c.Lib, upper));

        // a playlist file
        var shared = c.Table(@"WithPlaylist\Table.vpx");
        File.WriteAllText(Path.Combine(c.Tables, "WithPlaylist", "Williams.Multiball-Playlist.json"), "{}");
        Assert.Null(Placement.GameFolder(c.Lib, shared));

        // a folder that is another list's tables folder
        var other = Path.Combine(c.Tables, "Other game");
        c.Lib.Data.Lists.Add(new GameList { Id = "other", Recipe = "other", Sources = { new FolderSource { Folder = other, Pattern = "*.xyz" } } });
        var inOther = c.Table(@"Other game\Table.vpx");
        Assert.Null(Placement.GameFolder(c.Lib, inOther));

        Assert.Equal(Path.Combine(c.Tables, "Alone"), Placement.GameFolder(c.Lib, alone)); // still its own
    }

    [Fact]
    public void In_a_shared_folder_only_files_named_exactly_like_the_table_are_its_own()
    {
        using var c = new Cabinet();
        var t = c.Table("Elvira.vpx");
        foreach (var name in new[] { "Elvira.directb2s", "ELVIRA.ini", "Elvira.v2.vpx", "Elvira 2.vpx", "Elvira and the Party Monsters.vpx", "Other.vbs" })
            File.WriteAllText(Path.Combine(c.Tables, name), "x");
        Assert.Equal(new[] { "Elvira.directb2s", "ELVIRA.ini", "Elvira.vpx" },
            Placement.NamedLike(t.File!).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ existing lists follow the profile

    static List<PlacementRule> RulesOf0955() => new()
    {
        new() { Pattern = "*.directb2s;*.vbs;*.ini;*.txt;*.pdf;*.md;*.xml", Target = "{GameFolder}" },
        new() { Pattern = "*.bak;*.log;*.dmp;Thumbs.db;desktop.ini", Target = "" },
        new() { Pattern = "*.zip", Target = @"{GameFolder}\pinmame\roms" },
        new() { Pattern = "*.nv", Target = @"{GameFolder}\pinmame\nvram" },
        new() { Pattern = "*.cRZ;*.cROM", Target = @"{GameFolder}\serum\{Rom}" },
        new() { Pattern = "*.pal;*.pac;*.vni", Target = @"{GameFolder}\pinmame\altcolor\{Rom}" },
    };

    static LibraryData Existing(string tables, List<PlacementRule> rules) => new()
    {
        Recipes = { ["vpx"] = new Recipe { Target = "x" } },
        Lists =
        {
            new GameList
            {
                Id = "vpx", Name = "Visual Pinball X", Recipe = "vpx", Profile = "vpx", Placement = rules,
                Sources = { new FolderSource { Folder = tables, Pattern = "*.vpx" } },
                ProfileFields = { ["Program"] = @"C:\none\VPinballX64.exe", ["Tables"] = tables, ["ExtraArguments"] = "" },
            },
        },
    };

    [Fact]
    public void An_existing_list_takes_the_profiles_new_fields_and_rules_until_its_owner_changes_them()
    {
        using var t = new TempDir();
        var roms = Path.Combine(t.Path, "VPinMAME", "roms");
        Directory.CreateDirectory(roms);
        Directory.CreateDirectory(Path.Combine(t.Path, "VPinMAME", "altcolor"));
        var before = ProfileSync.ReadRegistry;
        try
        {
            // the registry names two ROM folders; the first is not on this PC
            ProfileSync.ReadRegistry = (key, value) => key.EndsWith(@"Visual PinMame\globals") && value == "rompath" ? $@"Q:\gone\roms;{roms}\" : null;
            var lib = Existing(t.Path, RulesOf0955());
            var list = lib.Lists[0];
            var r = ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
            Assert.True(r.PlacementUpdated);
            Assert.Equal(roms, list.ProfileFields["Roms"]);
            Assert.Equal(Path.Combine(t.Path, "VPinMAME", "altcolor"), list.ProfileFields["AltColor"]); // next to the ROM folder
            Assert.Equal("", list.ProfileFields["Nvram"]); // not in the registry, no folder: not found
            Assert.Equal(@"C:\none\VPinballX64.exe", list.ProfileFields["Program"]); // what the list had stays
            Assert.Contains(list.Placement, x => x.Pattern == "*.zip" && x.IfExists == @"{GameFolder}\pinmame");
            Assert.Contains(list.Placement, x => x.Pattern == "*.zip" && x.Target == roms);
            Assert.DoesNotContain(list.Placement, x => x.Pattern == "*.nv" && x.IfExists == null); // no NVRAM folder: no rule into nowhere
            Assert.NotNull(list.ProfilePlacementHash);
            Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any); // nothing twice

            // a folder that turns up later is found at the next sync, and the rules follow
            Directory.CreateDirectory(Path.Combine(t.Path, "VPinMAME", "nvram"));
            Assert.True(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).PlacementUpdated);
            Assert.Contains(list.Placement, x => x.Pattern == "*.nv" && x.Target == Path.Combine(t.Path, "VPinMAME", "nvram"));

            // an older version saved the library in between: the conditions and the hash are gone, the rules still follow
            foreach (var rule in list.Placement) rule.IfExists = null;
            list.ProfilePlacementHash = null;
            Assert.True(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).PlacementUpdated);
            Assert.Contains(list.Placement, x => x.IfExists != null);

            // the owner's own rule: theirs from then on
            list.Placement.Add(new PlacementRule { Pattern = "*.rtf", Target = "{GameFolder}" });
            var mine = list.Placement.Count;
            var changed = Vpx();
            changed.List.Placement.RemoveAt(0);
            Assert.False(ProfileSync.Sync(lib, list, changed, DateTime.UtcNow).PlacementUpdated);
            Assert.Equal(mine, list.Placement.Count);

            // rules that were never the profile's stay too
            var own = Existing(t.Path, new() { new() { Pattern = "*.zip", Target = @"C:\PinMAME\roms" } });
            Assert.False(ProfileSync.Sync(own, own.Lists[0], Vpx(), DateTime.UtcNow).PlacementUpdated);
            Assert.Equal(@"C:\PinMAME\roms", own.Lists[0].Placement.Single().Target);
            Assert.Null(own.Lists[0].ProfilePlacementHash);
        }
        finally { ProfileSync.ReadRegistry = before; }
    }

    [Fact]
    public void A_found_value_whose_folder_is_gone_is_looked_for_again_and_the_owners_own_stays()
    {
        using var t = new TempDir();
        var mame = Path.Combine(t.Path, "VPinMAME");
        var roms = Path.Combine(mame, "roms");
        foreach (var d in new[] { "roms", "nvram", "altcolor" }) Directory.CreateDirectory(Path.Combine(mame, d));
        var exe = Path.Combine(t.Path, "VPinballX64.exe");
        File.WriteAllText(exe, "");
        var tables = Path.Combine(t.Path, "Tables");
        Directory.CreateDirectory(tables);
        var before = ProfileSync.ReadRegistry;
        try
        {
            string where = roms;
            ProfileSync.ReadRegistry = (key, value) => key.EndsWith(@"Visual PinMame\globals") && value == "rompath" ? where : key.EndsWith(@"VPX_auto_file\shell\open\command") ? $"\"{exe}\" -play \"%1\"" : null;
            var lib = new LibraryData();
            // the owner's own colour folder; everything else as found
            var mine = Path.Combine(t.Path, "my colours");
            var list = ProfileSync.Create(lib, Vpx(), new Dictionary<string, string> { ["AltColor"] = mine, ["Tables"] = tables, ["ExtraArguments"] = "" });
            Assert.Equal((exe, roms, mine), (list.ProfileFields["Program"], list.ProfileFields["Roms"], list.ProfileFields["AltColor"]));
            Assert.Contains("Roms", list.ProfileFound!);
            Assert.DoesNotContain("AltColor", list.ProfileFound!);
            Assert.Contains(list.Placement, x => x.Pattern == "*.zip" && x.Target == roms);
            Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);

            // PinMAME's folder is removed: its found folders are dropped, and the rules into them with them
            Directory.Delete(mame, recursive: true);
            var r = ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
            Assert.True(r.FieldsChanged && r.PlacementUpdated);
            Assert.Equal(("", ""), (list.ProfileFields["Roms"], list.ProfileFields["Nvram"]));
            Assert.Equal(mine, list.ProfileFields["AltColor"]);                       // the owner's, there or not
            Assert.DoesNotContain(list.Placement, x => x.Pattern == "*.zip" && x.IfExists == null);
            Assert.Contains(list.Placement, x => x.Pattern == "*.zip" && x.IfExists == @"{GameFolder}\pinmame");
            Assert.Equal(exe, list.ProfileFields["Program"]);
            Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);

            // it turns up somewhere else: found there
            var moved = Path.Combine(t.Path, "Emulators", "roms");
            Directory.CreateDirectory(moved);
            where = moved;
            ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
            Assert.Equal(moved, list.ProfileFields["Roms"]);
            Directory.Delete(moved);
            where = roms;
            Directory.CreateDirectory(roms);
            ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
            Assert.Equal(roms, list.ProfileFields["Roms"]);                           // and followed when it moves again

            // the program is gone and nowhere else: its name stays, so the health check can say what is missing
            File.Delete(exe);
            ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
            Assert.Equal(exe, list.ProfileFields["Program"]);
            // another build of it is there: that one, and the game starts with it
            var other = Path.Combine(t.Path, "VPinballX_GL64.exe");
            File.WriteAllText(other, "");
            Assert.True(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).RecipeUpdated);
            Assert.Equal(other, list.ProfileFields["Program"]);
            Assert.Equal(other, lib.Recipes[list.Recipe].Target);

            // a drive that is not there is not a folder that is gone
            list.ProfileFields["Roms"] = where = @"Q:\not plugged in\roms";
            ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
            Assert.Equal(@"Q:\not plugged in\roms", list.ProfileFields["Roms"]);
            where = roms;
            // the tables folder is the owner's to change
            Directory.Delete(tables);
            ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
            Assert.Equal(tables, list.ProfileFields["Tables"]);

            // a list from before this was noted: what is where it would be found today counts as found
            var old = Existing(tables, new());
            old.Lists[0].ProfileFields["Roms"] = roms;
            old.Lists[0].ProfileFields["Nvram"] = Path.Combine(t.Path, "typed", "nvram");
            Assert.True(ProfileSync.Sync(old, old.Lists[0], Vpx(), DateTime.UtcNow).FieldsChanged);
            Assert.Equal(new[] { "Roms" }, old.Lists[0].ProfileFound);
            Directory.Delete(roms);
            ProfileSync.Sync(old, old.Lists[0], Vpx(), DateTime.UtcNow);
            Assert.Equal("", old.Lists[0].ProfileFields["Roms"]);
            Assert.Equal(Path.Combine(t.Path, "typed", "nvram"), old.Lists[0].ProfileFields["Nvram"]);
        }
        finally { ProfileSync.ReadRegistry = before; }
    }

    // ------------------------------------------------------------------ finding the game

    [Fact]
    public void A_program_is_found_from_the_command_windows_opens_its_files_with()
    {
        var names = new List<string> { "game_new.exe", "game.exe" };
        var p = new Profile
        {
            Id = "game",
            Fields = { new ProfileField { Id = "Program", Kind = "file", Default = "", Find = new() { new() { Registry = @"HKCU\Software\Classes\Game\shell\open\command", Value = "", Names = names } } } },
        };
        var before = ProfileSync.ReadRegistry;
        try
        {
            ProfileSync.ReadRegistry = (key, value) => key.EndsWith(@"\command") && value == "" ? "\"D:\\Pin ball\\game.exe\" -play \"%1\"" : null;
            var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\Pin ball\game.exe" };
            Assert.Equal(@"D:\Pin ball\game.exe", ProfileSync.FieldsFor(p, null, here.Contains)["Program"]);
            // another build of the program in the same folder: the one the command names is the owner's choice
            here.Add(@"D:\Pin ball\game_new.exe");
            Assert.Equal(@"D:\Pin ball\game.exe", ProfileSync.FieldsFor(p, null, here.Contains)["Program"]);
            // the program the command names is gone, a build beside it is not
            here.Remove(@"D:\Pin ball\game.exe");
            Assert.Equal(@"D:\Pin ball\game_new.exe", ProfileSync.FieldsFor(p, null, here.Contains)["Program"]);
            Assert.Equal("", ProfileSync.FieldsFor(p, null, _ => false)["Program"]);
        }
        finally { ProfileSync.ReadRegistry = before; }
    }

    // ------------------------------------------------------------------ whole PCs

    /// <summary>
    /// A PC as discovery sees it: a registry of its own and an AppData folder of its own, so the shipped profile is
    /// set up against fake folders only. Nothing of the PC the tests run on is read.
    /// </summary>
    sealed class FakePc : IDisposable
    {
        public readonly TempDir Dir = new();
        public readonly Dictionary<(string Key, string Value), string> Registry = new();
        readonly Func<string, string, string?> _registry = ProfileSync.ReadRegistry, _log = ProfileSync.ReadLog;
        readonly string? _appData = Environment.GetEnvironmentVariable("APPDATA");
        public const string Mame = @"HKCU\Software\Freeware\Visual PinMame\globals", Opens = @"HKCU\Software\Classes\VPX_auto_file\shell\open\command";
        /// <summary>The VPX program: a copy of any program with a version, as VPX keeps its settings by version.</summary>
        public readonly string Program;
        public readonly string Prefs;

        public FakePc()
        {
            Environment.SetEnvironmentVariable("APPDATA", Folder("AppData", "Roaming"));
            ProfileSync.ReadRegistry = (key, value) => Registry.TryGetValue((key, value), out var v) ? v : null;
            ProfileSync.ReadLog = (path, after) => path.StartsWith(Dir.Path, StringComparison.OrdinalIgnoreCase) ? NoRealLogs.Real(path, after) : null;
            var host = Environment.ProcessPath!;
            var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(host);
            Program = Path.Combine(Folder("VPX"), "VPinballX_BGFX64.exe");
            System.IO.File.Copy(host, Program);
            Prefs = Folder("AppData", "Roaming", "VPinballX", $"{v.FileMajorPart}.{v.FileMinorPart}");
            // Windows opens .vpx files with a program of that folder, though not the build that is there now
            Registry[(Opens, "")] = "\"" + Path.Combine(Dir.Path, "VPX", "VPinballX.exe") + "\" -play \"%1\"";
        }

        public string Folder(params string[] parts) { var d = Path.Combine(new[] { Dir.Path }.Concat(parts).ToArray()); Directory.CreateDirectory(d); return d; }
        public string File(string content, params string[] parts)
        {
            var f = Path.Combine(new[] { Dir.Path }.Concat(parts).ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            System.IO.File.WriteAllText(f, content);
            return f;
        }

        /// <summary>VPX's settings file, as VPX writes it: where its tables are and which PinMAME folder all tables share.</summary>
        public string Settings(string tables, string pinMame = "", string? folder = null) =>
            File($"[Frontend]\nTableFolders = {tables}\n[Plugin.PinMAME]\nEnable = \nPinMAMEPath = {pinMame}\n[RecentDir]\nLoadDir = \n", folder ?? Prefs, "VPinballX.ini");

        /// <summary>Where a file for a table goes, as file transfer decides it; null: no rule holds, so it is asked.</summary>
        public static string? PlaceFor(Library lib, GameList list, Game? game, string gameFolder, bool ownFolder, string file)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["GameFolder"] = gameFolder, ["Rom"] = "mm_109c" };
            var others = ownFolder ? Placement.OwnFolders(lib, list).Where(kv => kv.Key != game).Select(kv => kv.Value).ToList() : null;
            var rule = Placement.Match(list, file, r => Placement.Holds(r, values, others));
            return rule == null ? null : Placement.ResolveTarget(rule.Target, values);
        }

        public void Dispose()
        {
            ProfileSync.ReadRegistry = _registry;
            ProfileSync.ReadLog = _log;
            Environment.SetEnvironmentVariable("APPDATA", _appData);
            Dir.Dispose();
        }
    }

    [Fact]
    public void A_vpx_as_it_sets_itself_up_is_found_whole_and_a_rom_goes_to_the_tables_own_folder()
    {
        using var pc = new FakePc();
        var tables = pc.Folder("Tables");
        foreach (var t in new[] { "Medieval Madness (Williams 1997)", "Attack from Mars (Bally 1995)" })
        {
            pc.File("table", "Tables", t, t + ".vpx");
            pc.Folder("Tables", t, "pinmame", "roms");
        }
        var ini = pc.Settings(tables);

        // found, with nothing typed
        Assert.True(ProfileSync.Found(Vpx()));
        var lib = new Library(new LibraryData(), new StatsData());
        var list = Assert.Single(ProfileSync.CreateFound(lib.Data, Shipped(), x => x.Id == "vpx" && ProfileSync.Found(x)));
        var f = list.ProfileFields;
        Assert.Equal(pc.Program, f["Program"]);          // the build that is in the folder Windows opens .vpx files from
        Assert.Equal(tables, f["Tables"]);               // Table folders in VPX's settings
        Assert.Equal(ini, f["Settings"]);                // the settings folder of this VPX version
        Assert.Equal("", f["ExtraArguments"]);           // no -PrefPath
        Assert.Equal(("", "", "", ""), (f["PinMame"], f["Roms"], f["Nvram"], f["AltColor"])); // no PinMAME folder shared by all tables
        Assert.DoesNotContain(list.Placement, r => r.Target.Length > 0 && !r.Target.StartsWith("{GameFolder}"));
        var recipe = lib.Data.Recipes[list.Recipe];
        Assert.Equal((pc.Program, "-Play \"{File}\""), (recipe.Target, recipe.Arguments));

        Assert.Equal(2, lib.Scan().Added);
        Assert.True(Placement.NewGameGetsFolder(lib, list));
        var mm = lib.Data.Games.First(g => g.Name.StartsWith("Medieval"));
        var folder = Path.GetDirectoryName(mm.File)!;
        Assert.Equal(Path.Combine(folder, "pinmame", "roms"), FakePc.PlaceFor(lib, list, mm, folder, true, "mm_109c.zip"));
        Assert.Equal(Path.Combine(folder, "pinmame", "nvram"), FakePc.PlaceFor(lib, list, mm, folder, true, "mm_109c.nv"));
        Assert.Equal(Path.Combine(folder, "serum", "mm_109c"), FakePc.PlaceFor(lib, list, mm, folder, true, "mm_109c.cRZ"));
        Assert.Equal(folder, FakePc.PlaceFor(lib, list, mm, folder, true, "Medieval Madness (Williams 1997).directb2s"));
        // a new table, its folder not made yet: filed as the others are
        var fresh = Path.Combine(tables, "Genesis (Gottlieb 1986)");
        Assert.Equal(Path.Combine(fresh, "pinmame", "roms"), FakePc.PlaceFor(lib, list, null, fresh, true, "genesis.zip"));

        // a sync changes none of it (the first one after the scan fills the playlists that come with the profile)
        var synced = ProfileSync.Sync(lib.Data, list, Vpx(), DateTime.UtcNow);
        Assert.False(synced.FieldsChanged || synced.PlacementUpdated || synced.RecipeUpdated || synced.Found is { Count: > 0 });
        Assert.False(ProfileSync.Sync(lib.Data, list, Vpx(), DateTime.UtcNow).Any);
    }

    [Fact]
    public void A_vpx_set_up_another_way_is_followed()
    {
        // Settings in a prefs folder next to the program, tables next to each other, one PinMAME folder for all tables
        using (var pc = new FakePc())
        {
            var tables = pc.Folder("Flat");
            pc.File("table", "Flat", "Medieval Madness.vpx");
            pc.File("table", "Flat", "Attack from Mars.vpx");
            var mame = pc.Folder("Shared", "pinmame");
            foreach (var d in new[] { "roms", "nvram", "altcolor" }) pc.Folder("Shared", "pinmame", d);
            pc.Settings("Q:\\not here");                                              // the usual settings folder is not the one in use
            var ini = pc.Settings(tables, mame, Path.Combine(pc.Dir.Path, "VPX", "prefs"));
            var lib = new Library(new LibraryData(), new StatsData());
            var list = ProfileSync.Create(lib.Data, Vpx(), null);
            var f = list.ProfileFields;
            Assert.Equal((pc.Program, ini, tables), (f["Program"], f["Settings"], f["Tables"]));
            Assert.Equal($"-PrefPath \"{Path.GetDirectoryName(ini)}\"", f["ExtraArguments"]);
            Assert.Equal((mame, Path.Combine(mame, "roms"), Path.Combine(mame, "nvram"), Path.Combine(mame, "altcolor")), (f["PinMame"], f["Roms"], f["Nvram"], f["AltColor"]));
            Assert.Equal(2, lib.Scan().Added);
            Assert.False(Placement.NewGameGetsFolder(lib, list));
            var mm = lib.Data.Games.First(g => g.Name.StartsWith("Medieval"));
            Assert.Equal(Path.Combine(mame, "roms"), FakePc.PlaceFor(lib, list, mm, tables, false, "mm_109c.zip"));
            Assert.Equal(Path.Combine(mame, "roms"), FakePc.PlaceFor(lib, list, null, tables, false, "genesis.zip"));
            Assert.Equal(Path.Combine(mame, "nvram"), FakePc.PlaceFor(lib, list, mm, tables, false, "mm_109c.nv"));
            Assert.Equal(Path.Combine(mame, "altcolor", "mm_109c"), FakePc.PlaceFor(lib, list, mm, tables, false, "pin2dmd.pal"));
            Assert.Equal(tables, FakePc.PlaceFor(lib, list, mm, tables, false, "Medieval Madness.directb2s"));
        }
        // No folder named in VPX's settings: VPX then uses the folders of an installed PinMAME, and so does a new ROM.
        // The settings file next to the program is the one in use when the settings folder has none.
        using (var pc = new FakePc())
        {
            var tables = pc.Folder("Flat");
            var ini = pc.Settings(tables, folder: Path.Combine(pc.Dir.Path, "VPX"));
            var mame = pc.Folder("VPinMAME");
            foreach (var d in new[] { "roms", "nvram", "altcolor" }) pc.Folder("VPinMAME", d);
            pc.Registry[(FakePc.Mame, "rompath")] = Path.Combine(mame, "roms");
            pc.Registry[(FakePc.Mame, "nvram_directory")] = Path.Combine(mame, "nvram");
            var f = ProfileSync.FieldsFor(Vpx(), null);
            Assert.Equal((ini, tables, ""), (f["Settings"], f["Tables"], f["PinMame"]));
            Assert.Equal((Path.Combine(mame, "roms"), Path.Combine(mame, "nvram"), Path.Combine(mame, "altcolor")), (f["Roms"], f["Nvram"], f["AltColor"]));
        }
        // Windows opens .vpx files with nothing: the program is the one VPX's own log names
        using (var pc = new FakePc())
        {
            pc.Registry.Clear();
            Assert.False(ProfileSync.Found(Vpx()));                                   // nothing points at it: not found, nothing guessed
            pc.File("x INFO Application path: " + Path.GetDirectoryName(pc.Program) + "\\\n", pc.Prefs, "vpinball.log");
            Assert.Equal(pc.Program, ProfileSync.FieldsFor(Vpx(), null)["Program"]);
        }
        // What an older VPX left behind is not read: its settings file, its registry entry, a Tables folder next to the program
        using (var pc = new FakePc())
        {
            var old = pc.Folder("VPX", "Tables");
            pc.File("[RecentDir]\nLoadDir = " + old + "\\\n", "AppData", "Roaming", "VPinballX", "VPinballX.ini");
            pc.Registry[(@"HKCU\Software\Visual Pinball\VP10\RecentDir", "LoadDir")] = old + "\\";
            var f = ProfileSync.FieldsFor(Vpx(), null);
            Assert.Equal((pc.Program, "", ""), (f["Program"], f["Settings"], f["Tables"]));
        }
    }

    [Fact]
    public void Layouts_of_the_owners_own_making_are_followed()
    {
        // Tables grouped in folders by maker, some in a folder of their own and some next to each other, in a path with
        // spaces and letters beyond ASCII; ROMs in one shared folder though most tables have a folder of their own.
        using (var pc = new FakePc())
        {
            var tables = pc.Folder("Flipper Tische (März)");
            pc.File("table", "Flipper Tische (März)", "Williams", "Medieval Madness", "Medieval Madness.vpx");
            pc.File("table", "Flipper Tische (März)", "Williams", "Funhouse", "Funhouse.vpx");
            pc.File("table", "Flipper Tische (März)", "Bally", "1995", "Attack from Mars", "Attack from Mars.vpx");
            pc.File("table", "Flipper Tische (März)", "Originals", "One.vpx");
            pc.File("table", "Flipper Tische (März)", "Originals", "Two.vpx");
            var mame = pc.Folder("Geräte", "pinmame");
            pc.Folder("Geräte", "pinmame", "roms");
            pc.Settings(tables, mame);
            var lib = new Library(new LibraryData(), new StatsData());
            var list = ProfileSync.Create(lib.Data, Vpx(), null);
            Assert.Equal((tables, Path.Combine(mame, "roms")), (list.ProfileFields["Tables"], list.ProfileFields["Roms"]));
            Assert.Equal(5, lib.Scan().Added);
            Assert.True(Placement.NewGameGetsFolder(lib, list));                      // three of five have a folder of their own
            var mm = lib.Data.Games.First(g => g.Name == "Medieval Madness");
            var folder = Path.GetDirectoryName(mm.File)!;
            // no table has a pinmame folder of its own: the ROM goes to the shared folder, the backglass next to the table
            Assert.Equal(Path.Combine(mame, "roms"), FakePc.PlaceFor(lib, list, mm, folder, true, "mm_109c.zip"));
            Assert.Equal(folder, FakePc.PlaceFor(lib, list, mm, folder, true, "Medieval Madness.directb2s"));
            var one = lib.Data.Games.First(g => g.Name == "One");
            Assert.Equal(Path.Combine(mame, "roms"), FakePc.PlaceFor(lib, list, one, Path.GetDirectoryName(one.File)!, false, "one.zip"));
            // one table keeps its ROM with itself: that table does, the tables next to each other still use the shared folder
            Directory.CreateDirectory(Path.Combine(folder, "pinmame"));
            Assert.Equal(Path.Combine(folder, "pinmame", "roms"), FakePc.PlaceFor(lib, list, mm, folder, true, "mm_109c.zip"));
            Assert.Equal(Path.Combine(mame, "roms"), FakePc.PlaceFor(lib, list, one, Path.GetDirectoryName(one.File)!, false, "one.zip"));
        }
        // A VPX that was only unpacked: Windows knows nothing of it and it keeps its settings with itself. The owner
        // names the program; its settings, its tables and how it is started follow from that. A second VPX beside the
        // first is added the same way and keeps its own.
        using (var pc = new FakePc())
        {
            pc.Registry.Clear();
            pc.Settings(pc.Folder("Stable tables"));
            var lib = new LibraryData();
            foreach (var name in new[] { "Portable Ünïcode VPX", "Beta" })
            {
                var exe = Path.Combine(pc.Folder("Sticks", name), "VPinballX_BGFX64.exe");
                File.Copy(pc.Program, exe);
                var tables = pc.Folder("Sticks", name, "My tables");
                var ini = name == "Beta" ? pc.Settings(tables, folder: Path.Combine(pc.Dir.Path, "Sticks", name, "prefs")) : pc.Settings(tables, folder: Path.Combine(pc.Dir.Path, "Sticks", name));
                File.Delete(Path.Combine(pc.Prefs, "VPinballX.ini"));                 // the portable one has no settings folder; put back below
                if (name == "Beta") pc.Settings(pc.Folder("Stable tables"));
                var list = ProfileSync.Create(lib, Vpx(), new Dictionary<string, string> { ["Program"] = exe }, name);
                Assert.Equal((exe, ini, tables), (list.ProfileFields["Program"], list.ProfileFields["Settings"], list.ProfileFields["Tables"]));
                Assert.Equal(name == "Beta" ? $"-PrefPath \"{Path.GetDirectoryName(ini)}\"" : "", list.ProfileFields["ExtraArguments"]);
                Assert.Equal(exe, lib.Recipes[list.Recipe].Target);
            }
            Assert.Equal(2, lib.Lists.Count);
            Assert.NotEqual(lib.Lists[0].Recipe, lib.Lists[1].Recipe);
        }
    }

    [Fact]
    public void Steam_is_found_where_windows_says_it_is_and_followed_when_it_moves()
    {
        using var t = new TempDir();
        var steam = t.File(@"Steam\steam.exe");
        var before = ProfileSync.ReadRegistry;
        try
        {
            // Steam writes its path in lower case with forward slashes
            string says = steam.ToLowerInvariant().Replace('\\', '/');
            ProfileSync.ReadRegistry = (key, value) => key == @"HKCU\Software\Valve\Steam" && value == "SteamExe" ? says : null;
            var p = Shipped().Get("pinball-fx")!;
            // a game from before Steam was looked up: its value is the same place written another way, so it counts as found
            var lib = new LibraryData();
            var list = ProfileSync.Create(lib, p, new Dictionary<string, string> { ["Steam"] = steam });
            list.ProfileFound = null;
            ProfileSync.Sync(lib, list, p, DateTime.UtcNow);
            Assert.Contains("Steam", list.ProfileFound!);
            Assert.Equal(steam, list.ProfileFields["Steam"]);
            Assert.False(ProfileSync.Sync(lib, list, p, DateTime.UtcNow).Any);

            // Steam is installed again somewhere else: the game is started with the one that is there
            var moved = t.File(@"Games\Steam\steam.exe");
            File.Delete(steam);
            says = moved;
            Assert.True(ProfileSync.Sync(lib, list, p, DateTime.UtcNow).RecipeUpdated);
            Assert.Equal(moved, lib.Recipes[list.Recipe].Target);
        }
        finally { ProfileSync.ReadRegistry = before; }
    }

    [Fact]
    public void A_game_made_by_an_older_version_follows_a_profile_that_no_longer_protects_files()
    {
        // The Pinball FX profile as it was up to 0.9.57: its recipe named a file to keep a copy of.
        // On a PC without Steam where the profile expects it, whatever the PC the test runs on has.
        using var t = new TempDir();
        var now = Shipped().Get("pinball-fx")!;
        now.Fields.Single(f => f.Id == "Steam").Default = Path.Combine(t.Path, "Steam", "steam.exe");
        now.Fields.Single(f => f.Id == "SteamGames").Default = Path.Combine(t.Path, "Steam", "steamapps", "common");
        var was = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(now, ProfileBundle.Json), ProfileBundle.Json)!;
        was.Recipe.ProtectedFiles = new() { @"%SteamGames%\Pinball FX\PinballFX\Mods\Cabinet\Settings.ini" };
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, was, null);
        var mine = ProfileSync.Create(lib, was, null, "Mine");
        lib.Recipes[mine.Recipe].StartTimeout = 300; // the owner changed how this one starts
        Assert.NotEmpty(lib.Recipes[list.Recipe].ProtectedFiles);

        Assert.True(ProfileSync.Sync(lib, list, now, DateTime.UtcNow).RecipeUpdated);
        Assert.Empty(lib.Recipes[list.Recipe].ProtectedFiles);
        Assert.Equal(now.Recipe.Arguments, lib.Recipes[list.Recipe].Arguments);
        Assert.False(ProfileSync.Sync(lib, list, now, DateTime.UtcNow).Any);      // and it keeps following
        Assert.False(ProfileSync.Sync(lib, mine, now, DateTime.UtcNow).RecipeUpdated);
        Assert.Equal(300, lib.Recipes[mine.Recipe].StartTimeout);                 // the owner's own stays
    }

    [Fact]
    public void A_found_argument_of_a_game_made_by_an_older_version_follows_too()
    {
        using var pc = new FakePc();
        var tables = pc.Folder("Tables");
        var prefs = Path.Combine(pc.Dir.Path, "VPX", "prefs");
        pc.Settings(tables, folder: prefs);
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, Vpx(), null);
        var mine = ProfileSync.Create(lib, Vpx(), new Dictionary<string, string> { ["ExtraArguments"] = "-Minimized" }, "Mine");
        // 0.9.56 and 0.9.57 kept only the found files and folders
        list.ProfileFound!.Remove("ExtraArguments");
        ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
        ProfileSync.Sync(lib, mine, Vpx(), DateTime.UtcNow);
        Assert.Contains("ExtraArguments", list.ProfileFound);
        Assert.DoesNotContain("ExtraArguments", mine.ProfileFound!);
        Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);

        var moved = Path.Combine(pc.Dir.Path, "Pinball", "VPX");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(Path.Combine(pc.Dir.Path, "VPX"), moved);
        pc.Registry[(FakePc.Opens, "")] = "\"" + Path.Combine(moved, "VPinballX_BGFX64.exe") + "\" -play \"%1\"";
        ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
        ProfileSync.Sync(lib, mine, Vpx(), DateTime.UtcNow);
        Assert.Equal($"-PrefPath \"{Path.Combine(moved, "prefs")}\"", list.ProfileFields["ExtraArguments"]);
        Assert.Equal("-Minimized", mine.ProfileFields["ExtraArguments"]);
    }

    [Fact]
    public void Another_vpx_on_the_pc_that_is_used_once_does_not_take_the_place_of_the_one_the_tables_start_with()
    {
        using var pc = new FakePc();
        pc.Registry.Clear(); // Windows names no program for .vpx files: the program is found from VPX's own log
        var tables = pc.Folder("Tables");
        var mame = pc.Folder("PinMAME"); pc.Folder("PinMAME", "roms");
        var ini = pc.Settings(tables, mame);
        pc.File($"INFO  Application path: {Path.GetDirectoryName(pc.Program)}\\\n", pc.Prefs, "vpinball.log");
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, Vpx(), null);
        Assert.Equal((pc.Program, ini), (list.ProfileFields["Program"], list.ProfileFields["Settings"]));
        var before = new Dictionary<string, string>(list.ProfileFields);

        // A second VPX, with its own settings next to it and its own PinMAME folder, is run once by hand: its log is the newest.
        var other = Path.Combine(pc.Folder("VPX beta"), "VPinballX_BGFX64.exe");
        File.Copy(pc.Program, other);
        var otherMame = pc.Folder("VPX beta", "pinmame"); pc.Folder("VPX beta", "pinmame", "roms");
        pc.Settings(pc.Folder("Beta tables"), otherMame, Path.Combine(pc.Dir.Path, "VPX beta", "prefs"));
        var log = pc.File($"INFO  Application path: {Path.GetDirectoryName(other)}\\\n", "AppData", "Roaming", "VPinballX", "99.9", "vpinball.log");
        File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddMinutes(5));
        Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);
        // nor when Windows is told to open .vpx files with it
        pc.Registry[(FakePc.Opens, "")] = "\"" + other + "\" -play \"%1\"";
        Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);
        Assert.Equal(before, list.ProfileFields);
        Assert.Equal(pc.Program, lib.Recipes[list.Recipe].Target);

        // Only when the program the tables start with is gone is it looked for again, and its values go with it.
        File.Delete(pc.Program);
        Assert.True(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).RecipeUpdated);
        Assert.Equal(other, list.ProfileFields["Program"]);
        Assert.Equal(Path.Combine(pc.Dir.Path, "VPX beta", "prefs", "VPinballX.ini"), list.ProfileFields["Settings"]);
        Assert.Equal(Path.Combine(otherMame, "roms"), list.ProfileFields["Roms"]);
        Assert.Equal(tables, list.ProfileFields["Tables"]); // where the tables are stays the owner's
    }

    [Fact]
    public void A_vpx_upgraded_where_it_is_takes_its_new_settings()
    {
        using var pc = new FakePc();
        var tables = pc.Folder("Tables");
        var mame = pc.Folder("PinMAME"); pc.Folder("PinMAME", "roms");
        var newMame = pc.Folder("PinMAME new"); pc.Folder("PinMAME new", "roms");
        var ini = pc.Settings(tables, mame);
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, Vpx(), null);
        Assert.Equal((pc.Program, ini, Path.Combine(mame, "roms")), (list.ProfileFields["Program"], list.ProfileFields["Settings"], list.ProfileFields["Roms"]));

        // The new version is put over the old one. VPX keeps its settings by version: the old folder stays.
        var newer = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(newer);
        var version = $"{v.FileMajorPart}.{v.FileMinorPart}";
        Assert.NotEqual(Path.GetFileName(pc.Prefs), version);
        File.Copy(newer, pc.Program, overwrite: true);
        var newIni = pc.Settings(tables, newMame, pc.Folder("AppData", "Roaming", "VPinballX", version));

        var r = ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
        Assert.True(r.FieldsChanged);
        Assert.Equal(pc.Program, list.ProfileFields["Program"]);
        Assert.Equal((newIni, newMame, Path.Combine(newMame, "roms")), (list.ProfileFields["Settings"], list.ProfileFields["PinMame"], list.ProfileFields["Roms"]));
        Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);
    }

    [Fact]
    public void A_field_first_looked_up_for_another_one_is_kept()
    {
        using var pc = new FakePc();
        var tables = pc.Folder("Tables");
        var mame = pc.Folder("PinMAME"); pc.Folder("PinMAME", "roms");
        pc.Settings(tables, mame);
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, Vpx(), null);
        // a game from before the profile had the PinMAME folder: the ROM folder was found another way
        list.ProfileFields.Remove("PinMame");
        list.ProfileFields["Roms"] = pc.Folder("Old roms");
        ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
        Assert.Equal(mame, list.ProfileFields["PinMame"]);
        Assert.Equal(Path.Combine(mame, "roms"), list.ProfileFields["Roms"]);
        Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);
    }

    [Fact]
    public void A_new_table_file_takes_only_the_old_tables_own_files_to_its_name()
    {
        using var c = new Cabinet();
        var t = c.Table("Whirlwind.vpx");
        foreach (var name in new[] { "Whirlwind.directb2s", "Whirlwind.ini", "Whirlwind.vbs", "Whirlwind 2.vbs", "Whirlwind.zip", "Whirlwind.nv", "Whirlwind.fpt", "Whirlwind.pal", "Whirlwind 2.directb2s" })
            File.WriteAllText(Path.Combine(c.Tables, name), "x");
        // a ROM, a save and colors of the same name are placed elsewhere by the game's rules, and a kind it has no rule for is not its own
        Assert.Equal(new[] { "Whirlwind.directb2s", "Whirlwind.ini" },
            Placement.RenamedWith(c.Lib, c.List, t.File!).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));

        // Its script is the old version's code: VPX would run it in place of the new table's own.
        Assert.Equal("Whirlwind.vbs", Path.GetFileName(Placement.OldScript(c.Lib, c.List, t.File!)));

        // Another game keeps its tables in the same folder and has one of that name: whose the backglass is cannot be told.
        c.Lib.Data.Lists.Add(new GameList { Id = "fp", Recipe = "fp", Sources = { new FolderSource { Folder = c.Tables, Pattern = "*.fpt" } } });
        c.Lib.Data.Games.Add(new Game { Id = "fp:whirlwind", List = "fp", Name = "Whirlwind", File = Path.Combine(c.Tables, "Whirlwind.fpt") });
        Assert.Empty(Placement.RenamedWith(c.Lib, c.List, t.File!));
        Assert.Null(Placement.OldScript(c.Lib, c.List, t.File!));
    }

    [Fact]
    public void Putting_an_old_table_back_takes_the_new_versions_script_away()
    {
        using var c = new Cabinet();
        var t = c.Table("Whirlwind.vpx");
        var script = Path.Combine(c.Tables, "Whirlwind.vbs");
        var archive = new FileArchive(Path.Combine(c.Tables, "..", "archive"));
        File.WriteAllText(t.File!, "v1");
        var old = archive.Stash([t.File!], "replaced by new files")!;
        File.WriteAllText(t.File!, "v2");
        File.WriteAllText(script, "v2's");

        Assert.Equal([script], Placement.ScriptsLeaving(c.Lib, old), StringComparer.OrdinalIgnoreCase);
        archive.Restore(old.Id, Placement.ScriptsLeaving(c.Lib, old));
        Assert.Equal("v1", File.ReadAllText(t.File!));
        Assert.False(File.Exists(script));

        // Back to the new version: its script comes with it, so nothing leaves.
        var newer = Assert.Single(archive.Entries());
        Assert.Equal(2, newer.Files.Count);
        archive.Restore(newer.Id, Placement.ScriptsLeaving(c.Lib, newer));
        Assert.Equal("v2", File.ReadAllText(t.File!));
        Assert.Equal("v2's", File.ReadAllText(script));
        Assert.Empty(Placement.ScriptsLeaving(c.Lib, newer));

        // An entry without a table (a backglass that was removed) leaves the script alone.
        var glass = Path.Combine(c.Tables, "Whirlwind.directb2s");
        File.WriteAllText(glass, "x");
        Assert.Empty(Placement.ScriptsLeaving(c.Lib, archive.Stash([glass], "removed")!));
    }

    [Fact]
    public void A_found_value_follows_its_source_while_the_old_place_is_still_there()
    {
        using var pc = new FakePc();
        var tables = pc.Folder("Tables");
        var oldMame = pc.Folder("Old", "pinmame"); pc.Folder("Old", "pinmame", "roms");
        var newMame = pc.Folder("New", "pinmame"); pc.Folder("New", "pinmame", "roms");
        var mine = pc.Folder("Mine", "nvram");
        // VPX as it was: its settings next to the program
        var oldIni = pc.Settings(tables, oldMame, Path.Combine(pc.Dir.Path, "VPX"));
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, Vpx(), new Dictionary<string, string> { ["Nvram"] = mine });
        Assert.Equal((oldIni, Path.Combine(oldMame, "roms")), (list.ProfileFields["Settings"], list.ProfileFields["Roms"]));
        Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);

        // A newer VPX keeps its settings in a folder of its version, and names another PinMAME folder; the old file stays.
        var newIni = pc.Settings(pc.Folder("Other tables"), newMame);
        var r = ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
        Assert.True(r.FieldsChanged && r.PlacementUpdated);
        Assert.Equal((newIni, newMame, Path.Combine(newMame, "roms")), (list.ProfileFields["Settings"], list.ProfileFields["PinMame"], list.ProfileFields["Roms"]));
        Assert.Contains(list.Placement, x => x.Pattern == "*.zip" && x.Target == Path.Combine(newMame, "roms"));
        Assert.Equal(mine, list.ProfileFields["Nvram"]);          // the owner's own stays
        Assert.Equal(tables, list.ProfileFields["Tables"]);       // and so does where the tables are
        Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);
    }

    [Fact]
    public void An_argument_found_from_where_the_program_was_follows_the_program()
    {
        using var pc = new FakePc();
        var tables = pc.Folder("Tables");
        pc.Settings(tables);
        var prefs = Path.Combine(pc.Dir.Path, "VPX", "prefs");
        pc.Settings(tables, folder: prefs);
        var lib = new LibraryData();
        var list = ProfileSync.Create(lib, Vpx(), null);
        var mine = ProfileSync.Create(lib, Vpx(), new Dictionary<string, string> { ["ExtraArguments"] = "-Minimized" }, "Mine");
        Assert.Equal($"-PrefPath \"{prefs}\"", list.ProfileFields["ExtraArguments"]);
        Assert.Contains("ExtraArguments", list.ProfileFound!);
        Assert.DoesNotContain("ExtraArguments", mine.ProfileFound!);

        // the owner moves the VPX folder: the program is found there, and the argument names the folder that is there
        var moved = Path.Combine(pc.Dir.Path, "Pinball", "VPX");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(Path.Combine(pc.Dir.Path, "VPX"), moved);
        pc.Registry[(FakePc.Opens, "")] = "\"" + Path.Combine(moved, "VPinballX_BGFX64.exe") + "\" -play \"%1\"";
        Assert.True(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).RecipeUpdated);
        ProfileSync.Sync(lib, mine, Vpx(), DateTime.UtcNow);
        Assert.Equal(Path.Combine(moved, "VPinballX_BGFX64.exe"), list.ProfileFields["Program"]);
        Assert.Equal($"-PrefPath \"{Path.Combine(moved, "prefs")}\"", list.ProfileFields["ExtraArguments"]);
        Assert.Equal($"-PrefPath \"{Path.Combine(moved, "prefs")}\" -Play \"{{File}}\"", lib.Recipes[list.Recipe].Arguments);
        Assert.Equal("-Minimized", mine.ProfileFields["ExtraArguments"]);            // the owner's own stays
        Assert.Equal(Path.Combine(moved, "VPinballX_BGFX64.exe"), mine.ProfileFields["Program"]);
        Assert.False(ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow).Any);

        // the prefs folder is removed: VPX is back on its usual settings, and is no longer started with a folder that is gone
        Directory.Delete(Path.Combine(moved, "prefs"), recursive: true);
        ProfileSync.Sync(lib, list, Vpx(), DateTime.UtcNow);
        Assert.Equal(Path.Combine(pc.Prefs, "VPinballX.ini"), list.ProfileFields["Settings"]);
        Assert.Equal("", list.ProfileFields["ExtraArguments"]);
        Assert.Equal("-Play \"{File}\"", lib.Recipes[list.Recipe].Arguments);
    }

    [Fact]
    public void The_program_windows_opens_the_games_files_with_comes_before_another_build_next_to_it()
    {
        using var pc = new FakePc();
        var gl = pc.File("", "VPX", "VPinballX_GL64.exe");
        Assert.Equal(pc.Program, ProfileSync.FieldsFor(Vpx(), null)["Program"]);     // the one named is not there: the build that is
        pc.Registry[(FakePc.Opens, "")] = "\"" + gl + "\" -play \"%1\"";
        Assert.Equal(gl, ProfileSync.FieldsFor(Vpx(), null)["Program"]);
        // what VPX's own log names comes before a leftover entry for a program that is somewhere else
        pc.Registry.Clear();
        var old = pc.File("", "Old", "VPinballX64.exe");
        pc.Registry[(@"HKCU\Software\Classes\Applications\VPinballX64.exe\shell\open\command", "")] = "\"" + old + "\" -play \"%1\"";
        Assert.Equal(old, ProfileSync.FieldsFor(Vpx(), null)["Program"]);
        pc.File("x INFO Application path: " + Path.GetDirectoryName(pc.Program) + "\\\n", pc.Prefs, "vpinball.log");
        Assert.Equal(pc.Program, ProfileSync.FieldsFor(Vpx(), null)["Program"]);
    }

    [Fact]
    public void Removing_a_table_whose_file_is_missing_takes_its_pictures_only_and_not_a_table_that_is_back()
    {
        using var c = new Cabinet();
        c.Lib.CaptureFolder = Path.Combine(c.Dir.Path, "captures");
        var old = c.Table("Medieval Madness 1.0.vpx", onDisk: false);
        old.Missing = true;
        var rom = Path.Combine(c.PinMame, "roms", "mm_109c.zip");
        File.WriteAllText(rom, "rom");
        old.Files.Add(rom);
        c.Table("Medieval Madness 1.1.vpx");                                         // the same table under a new name, not paired: it uses that ROM

        Assert.Equal(new[] { c.Lib.CaptureDir(old)! }, Placement.RemovalOfMissing(c.Lib, old));

        // its file is there again (a drive that came back) before the scan saw it: not removed this way
        File.WriteAllText(old.File!, "table");
        Assert.Null(Placement.RemovalOfMissing(c.Lib, old));
        // and a table that is not missing never is
        old.Missing = false;
        File.Delete(old.File!);
        Assert.Null(Placement.RemovalOfMissing(c.Lib, old));
    }

    [Fact]
    public void The_health_check_names_the_tables_whose_files_are_missing()
    {
        using var c = new Cabinet();
        var list = c.Lib.Data.Lists.Single(l => l.Id == c.Table("Whirlwind (Williams 1990).vpx").List);
        Assert.Null(Placement.MissingFiles(c.Lib, list));

        void Gone(string file, string name, int? year)
        {
            var g = c.Table(file, onDisk: false);
            (g.Name, g.Year, g.Missing) = (name, year, true);
        }
        Gone("a.vpx", "Taxi", 1988);
        Assert.Contains("the table file of Taxi (1988) is missing", Placement.MissingFiles(c.Lib, list));
        Gone("b.vpx", "Avengers LE", 2020);
        Assert.Contains("2 table files are missing: Avengers LE (2020), Taxi (1988). Put", Placement.MissingFiles(c.Lib, list));
        Gone("c.vpx", "Meteor", null);
        Gone("d.vpx", "Xenon", 1980);
        Assert.Contains("4 table files are missing: Avengers LE (2020), Meteor, Taxi (1988) and 1 more. Put", Placement.MissingFiles(c.Lib, list));
    }

    [Fact]
    public void A_program_is_found_from_what_the_game_wrote_in_its_own_log()
    {
        using var t = new TempDir();
        var app = Path.Combine(t.Path, "Visual Pinball");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "game64.exe"), "");
        var logs = Path.Combine(t.Path, "AppData", "Game");
        void Log(string version, string says, DateTime at)
        {
            Directory.CreateDirectory(Path.Combine(logs, version));
            var file = Path.Combine(logs, version, "game.log");
            File.WriteAllText(file, $"2026-12-20 22:39:56.101 INFO  [Main] starting\n2026-12-20 22:39:56.101 INFO  [Main] Application path: {says}\nmore\n");
            File.SetLastWriteTimeUtc(file, at);
        }
        var p = new Profile
        {
            Id = "game",
            Fields = { new ProfileField { Id = "Program", Kind = "file", Default = "", Find = new() { new() { Log = Path.Combine(logs, "*", "game.log"), After = "Application path: ", Names = new() { "game_new.exe", "game64.exe" } } } } },
        };
        var before = ProfileSync.ReadLog;
        try
        {
            ProfileSync.ReadLog = (path, after) => path.StartsWith(t.Path, StringComparison.OrdinalIgnoreCase) ? NoRealLogs.Real(path, after) : null;
            Assert.Equal("", ProfileSync.FieldsFor(p, null)["Program"]);                 // no log: not found
            Log("1.0", Path.Combine(t.Path, "old place") + @"\", new DateTime(2026, 1, 1));
            Assert.Equal("", ProfileSync.FieldsFor(p, null)["Program"]);                 // it names a folder that is gone
            Log("1.1", app + @"\", new DateTime(2026, 6, 1));
            Assert.Equal(Path.Combine(app, "game64.exe"), ProfileSync.FieldsFor(p, null)["Program"]); // the newest log
            Assert.Equal("Found on this PC, in the game's own log", ProfileSync.FieldsHere(p).Single().From);
            File.WriteAllText(Path.Combine(app, "game_new.exe"), "");
            Assert.Equal(Path.Combine(app, "game_new.exe"), ProfileSync.FieldsFor(p, null)["Program"]); // the name listed first
        }
        finally { ProfileSync.ReadLog = before; }
    }

    [Fact]
    public void The_vpx_profile_names_no_folder_of_its_own()
    {
        // Everything is found on the PC; nothing is assumed to be at a path the profile wrote down.
        var p = Vpx();
        Assert.All(p.Fields, f => Assert.Equal("", f.Default));
        Assert.Equal(new[] { "%Program%" }, p.Detect);
        var before = ProfileSync.ReadRegistry;
        try
        {
            ProfileSync.ReadRegistry = (_, _) => null;
            Assert.False(ProfileSync.Found(p)); // nothing points at a VPX: not found, rather than guessed
        }
        finally { ProfileSync.ReadRegistry = before; }
    }

    [Fact]
    public void A_field_is_found_in_the_registry_or_from_another_field_before_its_default()
    {
        var p = new Profile
        {
            Id = "game",
            Fields =
            {
                new ProfileField { Id = "Program", Label = "program", Kind = "file", Default = @"C:\default\game.exe", Find = new() { new() { Path = @"%Roms%\..\..\game.exe" } } },
                new ProfileField { Id = "Tables", Label = "tables folder", Kind = "folder", Default = @"C:\default\Tables", Find = new() { new() { Path = @"%Program%\..\Tables" }, new() { Registry = @"HKCU\Software\Game", Value = "LoadDir" } } },
                new ProfileField { Id = "Roms", Label = "ROM folder", Kind = "folder", Default = "", Find = new() { new() { Registry = @"HKCU\Software\Mame", Value = "rompath" } } },
                new ProfileField { Id = "Loop", Kind = "folder", Default = @"C:\default\loop", Find = new() { new() { Path = @"%Loop%\x" }, new() { Path = @"%Back%\x" } } },
                new ProfileField { Id = "Back", Kind = "folder", Default = "", Find = new() { new() { Path = @"%Loop%\..\back" } } },
            },
        };
        var before = ProfileSync.ReadRegistry;
        try
        {
            ProfileSync.ReadRegistry = (key, value) => (key, value) switch
            {
                (@"HKCU\Software\Mame", "rompath") => @"D:\Pinball\VPinMAME\roms",
                (@"HKCU\Software\Game", "LoadDir") => @"E:\Tables\",
                _ => null,
            };
            var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\Pinball\VPinMAME\roms", @"D:\Pinball\game.exe", @"E:\Tables" };
            var f = ProfileSync.FieldsFor(p, null, here.Contains);
            Assert.Equal(@"D:\Pinball\VPinMAME\roms", f["Roms"]);
            Assert.Equal(@"D:\Pinball\game.exe", f["Program"]); // next to PinMAME's folder
            Assert.Equal(@"E:\Tables", f["Tables"]); // no Tables next to the program: the registry
            Assert.Equal(@"C:\default\loop", f["Loop"]); // fields that point at each other fall back to their default
            Assert.Equal("", f["Back"]);

            here.Add(@"D:\Pinball\Tables");
            Assert.Equal(@"D:\Pinball\Tables", ProfileSync.FieldsFor(p, null, here.Contains)["Tables"]); // the first source that is here
            // what the owner filled in is used as it is, and other fields are found from it
            var given = ProfileSync.FieldsFor(p, new Dictionary<string, string> { ["Program"] = @"E:\game.exe" }, here.Contains);
            Assert.Equal(@"E:\game.exe", given["Program"]);
            Assert.Equal(@"E:\Tables", given["Tables"]);

            var shown = ProfileSync.FieldsHere(p, here.Contains);
            Assert.Equal("Found on this PC, in the Windows registry", shown.Single(x => x.Id == "Roms").From);
            Assert.Equal("Found on this PC, from where the program is", shown.Single(x => x.Id == "Tables").From);
            Assert.Equal("Not found on this PC", shown.Single(x => x.Id == "Back").From);

            // nothing here: the defaults, as before
            var none = ProfileSync.FieldsFor(p, null, _ => false);
            Assert.Equal((@"C:\default\game.exe", @"C:\default\Tables", ""), (none["Program"], none["Tables"], none["Roms"]));
        }
        finally { ProfileSync.ReadRegistry = before; }
    }

    // ------------------------------------------------------------------ the game's own settings

    [Fact]
    public void A_field_is_found_in_the_games_own_settings_file()
    {
        using var t = new TempDir();
        var app = Path.Combine(t.Path, "Game"); Directory.CreateDirectory(app);
        var exe = Path.Combine(app, "game.exe"); File.WriteAllText(exe, "");
        var beside = Path.Combine(app, "Tables"); Directory.CreateDirectory(beside);
        var real = Path.Combine(t.Path, "My Tables"); Directory.CreateDirectory(real);
        var second = Path.Combine(t.Path, "More"); Directory.CreateDirectory(second);
        var settings = Path.Combine(t.Path, "Settings"); Directory.CreateDirectory(settings);
        var ini = Path.Combine(settings, "game.ini");
        var p = new Profile
        {
            Id = "game",
            Fields =
            {
                new ProfileField { Id = "Program", Label = "program", Kind = "file", Default = exe },
                new ProfileField { Id = "Settings", Label = "settings file", Kind = "file", Default = "", Find = new() { new() { Path = @"%Program%\..\prefs\game.ini" }, new() { Path = ini } } },
                new ProfileField { Id = "Tables", Label = "tables folder", Kind = "folder", Default = @"C:\default\Tables", Find = new()
                {
                    new() { Ini = "%Settings%", Section = "Frontend", Key = "TableFolders" },
                    new() { Path = @"%Program%\..\Tables" },
                } },
                new ProfileField { Id = "Extra", Label = "extra arguments", Kind = "text", Default = "", Find = new() { new() { IfExists = @"%Program%\..\prefs\game.ini", Text = "-PrefPath \"{Folder}\"" } } },
            },
        };
        string Tables() => ProfileSync.FieldsFor(p, null)["Tables"];

        // no settings file: the folder beside the program, as before
        Assert.Equal(beside, Tables());
        Assert.Equal("", ProfileSync.FieldsFor(p, null)["Settings"]);

        // the settings name the folder the game really uses (any case, with a comment and another section's key of that name)
        File.WriteAllText(ini, $"; settings\n[Player]\nTableFolders = Q:\\wrong\n[FRONTEND]\nSetupDone = 1\ntablefolders = {real}\\ \nLastTable = x\n");
        Assert.Equal(real, Tables());
        Assert.Equal("Found on this PC, in the game's own settings", ProfileSync.FieldsHere(p).Single(f => f.Id == "Tables").From);

        // several folders: the first that is on this PC; one that is not a full path does not count
        File.WriteAllText(ini, $"[Frontend]\nTableFolders = Q:\\gone ; Tables;\"{second}\";{real}\n");
        Assert.Equal(second, Tables());
        // names nothing that exists, or nothing at all: the folder beside the program again
        File.WriteAllText(ini, "[Frontend]\nTableFolders = Q:\\gone\n");
        Assert.Equal(beside, Tables());
        File.WriteAllText(ini, "[Frontend]\nTableFolders = \n");
        Assert.Equal(beside, Tables());
        Assert.Null(ProfileSync.IniValue(ini, "Frontend", "TableFolders"));
        Assert.Null(ProfileSync.IniValue(Path.Combine(settings, "none.ini"), "Frontend", "TableFolders"));

        // Settings kept in a folder of their own beside the program: those are the ones read, and the game is
        // started with that folder.
        Assert.Equal("", ProfileSync.FieldsFor(p, null)["Extra"]);
        File.WriteAllText(ini, $"[Frontend]\nTableFolders = {second}\n");
        var prefs = Path.Combine(app, "prefs"); Directory.CreateDirectory(prefs);
        File.WriteAllText(Path.Combine(prefs, "game.ini"), $"[Frontend]\nTableFolders = {real}\n");
        var found = ProfileSync.FieldsFor(p, null);
        Assert.Equal((Path.Combine(prefs, "game.ini"), real, $"-PrefPath \"{prefs}\""), (found["Settings"], found["Tables"], found["Extra"]));
        // what the owner fills in counts, and the rest is found from it
        var given = ProfileSync.FieldsFor(p, new Dictionary<string, string> { ["Settings"] = ini, ["Extra"] = "" });
        Assert.Equal((second, ""), (given["Tables"], given["Extra"]));
    }

    [Fact]
    public void A_path_can_use_the_version_of_a_program()
    {
        var program = Environment.ProcessPath!; // any program with a version: the one running the tests
        var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(program);
        using var t = new TempDir();
        var folder = Path.Combine(t.Path, $"{v.FileMajorPart}.{v.FileMinorPart}"); Directory.CreateDirectory(folder);
        var p = new Profile
        {
            Id = "game",
            Fields =
            {
                new ProfileField { Id = "Program", Kind = "file", Default = program },
                new ProfileField { Id = "Prefs", Kind = "folder", Default = "", Find = new() { new() { Path = Path.Combine(t.Path, "%Program:version%") } } },
                new ProfileField { Id = "Plain", Kind = "file", Default = Path.Combine(t.Path, "none.exe") },
                new ProfileField { Id = "None", Kind = "folder", Default = "", Find = new() { new() { Path = Path.Combine(t.Path, "%Plain:version%") } } },
            },
        };
        var f = ProfileSync.FieldsFor(p, null);
        Assert.Equal(folder, f["Prefs"]);
        Assert.Equal("", f["None"]); // a file without a version: not found
    }

    [Fact]
    public void An_existing_list_keeps_its_tables_folder_and_its_arguments()
    {
        using var t = new TempDir();
        var app = Path.Combine(t.Path, "VisualPinball"); Directory.CreateDirectory(Path.Combine(app, "prefs"));
        var exe = Path.Combine(app, "VPinballX64.exe"); File.WriteAllText(exe, "");
        var mine = Path.Combine(app, "Tables"); Directory.CreateDirectory(mine);
        var theirs = Path.Combine(t.Path, "Tables 10.9"); Directory.CreateDirectory(theirs);
        File.WriteAllText(Path.Combine(app, "prefs", "VPinballX.ini"), $"[Frontend]\nTableFolders = {theirs}\n");
        var before = ProfileSync.ReadRegistry;
        try
        {
            ProfileSync.ReadRegistry = (_, _) => null;
            var vpx = Vpx();

            // A new game: what VPX's own settings say, and VPX started with the settings that were read.
            var fresh = ProfileSync.FieldsFor(vpx, new Dictionary<string, string> { ["Program"] = exe });
            Assert.Equal(theirs, fresh["Tables"]);
            Assert.Equal($"-PrefPath \"{Path.Combine(app, "prefs")}\"", fresh["ExtraArguments"]);
            Assert.Equal(Path.Combine(app, "prefs", "VPinballX.ini"), fresh["Settings"]);
            var made = new LibraryData();
            var list = ProfileSync.Create(made, vpx, new Dictionary<string, string> { ["Program"] = exe });
            Assert.Equal(theirs, list.Sources.Single().Folder);
            Assert.Equal($"-PrefPath \"{Path.Combine(app, "prefs")}\" -Play \"{{File}}\"", made.Recipes[list.Recipe].Arguments);

            // A game the cabinet already has, set up for the folder beside the program and no extra arguments.
            var lib = new LibraryData();
            var old = ProfileSync.Create(lib, vpx, new Dictionary<string, string> { ["Program"] = exe, ["Tables"] = mine, ["ExtraArguments"] = "" });
            old.ProfileFields.Remove("Settings"); // as a version before this field left it
            var args = lib.Recipes[old.Recipe].Arguments;
            var r = ProfileSync.Sync(lib, old, vpx, DateTime.UtcNow);
            Assert.Equal(mine, old.ProfileFields["Tables"]);
            Assert.Equal(mine, old.Sources.Single().Folder);
            Assert.Equal("", old.ProfileFields["ExtraArguments"]);
            Assert.Equal(args, lib.Recipes[old.Recipe].Arguments);
            Assert.False(r.RecipeUpdated);
            Assert.Equal(Path.Combine(app, "prefs", "VPinballX.ini"), old.ProfileFields["Settings"]); // the new field arrives, and changes nothing
        }
        finally { ProfileSync.ReadRegistry = before; }
    }
}