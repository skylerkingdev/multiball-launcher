using Multiball.Core;

namespace Multiball.Tests;

// Programs a profile brings along when they are on the PC (DOFLinx with the Pinball FX games).
public class ProfileHelperTests
{
    const string Field = "DofLinx";
    static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>A profile with an optional program that is looked for in one folder.</summary>
    static Profile Fx(string usual) => new()
    {
        Id = "fx", Name = "FX", Recipe = new Recipe { Target = "x" },
        Fields = { new ProfileField { Id = Field, Label = "DOFLinx", Kind = "file", Find = new() { new FieldSource { Path = usual } } } },
        Helpers = new() { new Helper { Name = "DOFLinx", Target = $"%{Field}%", CloseTarget = $@"%{Field}%\..\DOFLinxMsg.exe", CloseArguments = "QUIT" } },
    };

    [Fact]
    public void A_program_that_is_there_is_added_once_with_its_close_command()
    {
        using var t = new TempDir();
        var exe = t.File(@"DOFLinx\DOFLinx.exe");
        var msg = t.File(@"DOFLinx\DOFLinxMsg.exe");
        var lib = new LibraryData();
        var p = Fx(exe);
        var list = ProfileSync.Create(lib, p, null);
        var h = Assert.Single(list.Helpers);
        Assert.Equal(("DOFLinx", exe, msg, "QUIT", false), (h.Name, h.Target, h.CloseTarget, h.CloseArguments, h.KeepRunning));
        Assert.False(ProfileSync.Sync(lib, list, p, Now).Any);

        list.Helpers.Clear(); // the owner does not want it: it does not come back
        Assert.False(ProfileSync.Sync(lib, list, p, Now).Any);
        Assert.Empty(list.Helpers);
    }

    [Fact]
    public void A_game_that_is_there_already_gets_it_when_it_is_installed_later()
    {
        using var t = new TempDir();
        var exe = Path.Combine(t.Path, "DOFLinx", "DOFLinx.exe");
        var lib = new LibraryData();
        var p = Fx(exe);
        var list = ProfileSync.Create(lib, p, null);
        Assert.Empty(list.Helpers);
        Assert.False(ProfileSync.Sync(lib, list, p, Now).Any);
        t.File(@"DOFLinx\DOFLinx.exe"); // without DOFLinxMsg.exe: closed like any other program
        Assert.Equal(new[] { "DOFLinx" }, ProfileSync.Sync(lib, list, p, Now).Helpers);
        var h = Assert.Single(list.Helpers);
        Assert.Equal((exe, null, ""), (h.Target, h.CloseTarget, h.CloseArguments));
    }

    [Theory]
    [InlineData(@"D:\Other\doflinx.exe", "")]
    [InlineData(@"C:\DOFLinx\DOFLinx.vbs", "")]
    [InlineData(@"C:\Windows\System32\cmd.exe", @"/c start C:\DOFLinx\DOFLinx.exe")]
    public void The_owners_own_setup_is_left_alone(string target, string arguments)
    {
        using var t = new TempDir();
        var p = Fx(t.File(@"DOFLinx\DOFLinx.exe"));
        var lib = new LibraryData();
        var list = new GameList { Id = "fx", Name = "FX", Recipe = "fx", Profile = "fx" };
        list.Helpers.Add(new Helper { Name = "Lights", Target = target, Arguments = arguments, KeepRunning = true });
        lib.Lists.Add(list);
        Assert.Null(ProfileSync.Sync(lib, list, p, Now).Helpers is { Count: > 0 } added ? added : null);
        var h = Assert.Single(list.Helpers);
        Assert.Equal(("Lights", target, arguments, true), (h.Name, h.Target, h.Arguments, h.KeepRunning));
    }

    [Fact]
    public void One_set_up_for_some_tables_only_stays_with_those()
    {
        using var t = new TempDir();
        var exe = t.File(@"DOFLinx\DOFLinx.exe");
        var p = Fx(exe);
        var lib = new LibraryData();
        var list = new GameList { Id = "fx", Name = "FX", Recipe = "fx", Profile = "fx" };
        lib.Lists.Add(list);
        lib.Games.Add(new Game { Id = "fx:1", List = "fx", Name = "One", Override = new RecipeOverride { Helpers = new() { new Helper { Name = "DOFLinx", Target = exe } } } });
        ProfileSync.Sync(lib, list, p, Now);
        Assert.Empty(list.Helpers);
    }

    [Fact]
    public void Clearing_its_field_means_no_and_filling_it_in_means_yes()
    {
        using var t = new TempDir();
        var exe = t.File(@"DOFLinx\DOFLinx.exe");
        var lib = new LibraryData();
        var p = Fx(exe);
        var list = ProfileSync.Create(lib, p, new Dictionary<string, string> { [Field] = "" });
        ProfileSync.Sync(lib, list, p, Now);
        ProfileSync.Sync(lib, list, p, Now);
        Assert.Empty(list.Helpers);
        ProfileSync.Link(lib, list, p, new Dictionary<string, string> { [Field] = exe });
        Assert.Equal(new[] { "DOFLinx" }, ProfileSync.Sync(lib, list, p, Now).Helpers);

        // cleared on a form that found nothing: it still comes when it is installed later
        var later = Path.Combine(t.Path, "Later", "DOFLinx.exe");
        var second = ProfileSync.Create(lib, Fx(later), new Dictionary<string, string> { [Field] = "" }, "Second");
        t.File(@"Later\DOFLinx.exe");
        ProfileSync.Sync(lib, second, Fx(later), Now);
        Assert.Equal(later, Assert.Single(second.Helpers).Target);
    }

    [Fact]
    public void An_entry_of_the_owners_own_does_not_follow()
    {
        using var t = new TempDir();
        var old = t.File(@"DOFLinx\DOFLinx.exe");
        var p = Fx(old);
        var lib = new LibraryData();
        var list = new GameList { Id = "fx", Name = "FX", Recipe = "fx", Profile = "fx", Helpers = { new Helper { Name = "Lights", Target = old } } };
        lib.Lists.Add(list);
        ProfileSync.Sync(lib, list, p, Now);
        File.Delete(old);
        p.Fields[0].Find!.Add(new FieldSource { Path = t.File(@"Tools\DOFLinx.exe") });
        ProfileSync.Sync(lib, list, p, Now);
        Assert.Equal(old, Assert.Single(list.Helpers).Target);
    }

    [Fact]
    public void It_follows_the_program_when_it_moves()
    {
        using var t = new TempDir();
        var old = t.File(@"DOFLinx\DOFLinx.exe");
        t.File(@"DOFLinx\DOFLinxMsg.exe");
        var lib = new LibraryData();
        var p = Fx(old);
        var list = ProfileSync.Create(lib, p, null);
        list.Helpers[0].KeepRunning = true; // the owner's choice stays
        var now = t.File(@"Tools\DOFLinx.exe");
        var msg = t.File(@"Tools\DOFLinxMsg.exe");
        File.Delete(old);
        p.Fields[0].Find!.Add(new FieldSource { Path = now });
        Assert.True(ProfileSync.Sync(lib, list, p, Now).Any);
        var h = Assert.Single(list.Helpers);
        Assert.Equal((now, msg, true), (h.Target, h.CloseTarget, h.KeepRunning));
        Assert.False(ProfileSync.Sync(lib, list, p, Now).Any);
    }

    [Fact]
    public void The_Pinball_FX_profiles_find_DOFLinx_wherever_it_was_started_from()
    {
        using var t = new TempDir();
        var exe = t.File(@"Games\Lights\DOFLinx.exe");
        var before = ProfileSync.StartedPrograms;
        try
        {
            ProfileSync.StartedPrograms = () => new[] { @"C:\Gone\DOFLinx.exe", @"C:\Windows\notepad.exe", exe };
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(dir!.FullName, "Multiball.sln"))) dir = dir.Parent;
            var bundle = ProfileBundle.FromFolder(Path.Combine(dir.FullName, "profiles"), 1);
            foreach (var id in new[] { "pinball-fx", "pinball-fx-classic", "pinball-fx-midnight" })
            {
                var p = bundle.Get(id)!;
                p.Fields.Single(f => f.Id == Field).Find!.RemoveAll(s => s.Path != null); // whatever the PC the test runs on has
                Assert.Equal(exe, Assert.Single(ProfileSync.Create(new LibraryData(), p, null).Helpers).Target);
            }
            Assert.Null(bundle.Get("vpx")!.Helpers);
        }
        finally { ProfileSync.StartedPrograms = before; }
    }

    [Fact]
    public void What_Windows_remembers_can_be_read() => Assert.DoesNotContain(ProfileSync.StartedPrograms(), p => string.IsNullOrWhiteSpace(p));
}