using System.Runtime.InteropServices;
using Multiball.Platform;

namespace Multiball.Tests;

public class AppFolderTests : IDisposable
{
    readonly string _app = Path.Combine(Path.GetTempPath(), "mb-appfolder-" + Guid.NewGuid().ToString("N")[..8]);

    int _versions;

    public AppFolderTests() => Directory.CreateDirectory(_app);
    public void Dispose() { try { Directory.Delete(_app, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    string Version(string v, params (string Name, string Text)[] files)
    {
        var dir = Path.Combine(_app, v);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "multiball.exe"), "exe " + v);
        foreach (var (name, text) in files)
        {
            var p = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, text);
        }
        // AppFolder takes a file with the same size and write time for the same file. Versions written moments apart
        // can share a clock tick (they did on CI), so each version's files get a write time of their own, a minute
        // after the last version's: same-length files ("exe 1.0.0", "exe 1.0.1") then always count as changed.
        var written = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(_versions++);
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, written);
        return dir;
    }

    string Cur(string rel) => Path.Combine(AppFolder.Current(_app), rel);

    [Fact]
    public void SwitchesFilesInTheSameFolder()
    {
        var a = Version("1.0.0", ("same.dll", "x"), ("old.dll", "gone"), ("sub/a.txt", "1"));
        var b = Version("1.0.1", ("same.dll", "x"), ("new.dll", "n"), ("sub/a.txt", "2"));
        File.SetLastWriteTimeUtc(Path.Combine(b, "same.dll"), File.GetLastWriteTimeUtc(Path.Combine(a, "same.dll")));

        AppFolder.Activate(_app, a);
        Assert.Equal(a, AppFolder.Active(_app));
        Assert.False(AppFolder.IsLink(_app));
        AppFolder.Activate(_app, b);

        Assert.Equal(b, AppFolder.Active(_app));
        Assert.Equal("exe 1.0.1", File.ReadAllText(Cur("multiball.exe")));
        Assert.Equal("2", File.ReadAllText(Cur("sub/a.txt")));
        Assert.True(File.Exists(Cur("new.dll")));
        Assert.False(File.Exists(Cur("old.dll")));
        Assert.True(File.Exists(Path.Combine(a, "old.dll"))); // the version folder itself is untouched

        AppFolder.Activate(_app, a); // a rollback is the same switch
        Assert.Equal("exe 1.0.0", File.ReadAllText(Cur("multiball.exe")));
        Assert.False(File.Exists(Cur("new.dll")));
    }

    [Fact]
    public void FilesInUseAreSetAsideThenCleanedUp()
    {
        var sys = Path.Combine(Environment.SystemDirectory, "version.dll");
        var a = Version("1.0.0");
        var b = Version("1.0.1");
        File.Copy(sys, Path.Combine(a, "lib.dll"));
        File.WriteAllText(Path.Combine(b, "lib.dll"), "new");
        AppFolder.Activate(_app, a);

        var loaded = NativeLibrary.Load(Cur("lib.dll")); // like the running app's own libraries: cannot be deleted, can be renamed
        try
        {
            AppFolder.Activate(_app, b);
            Assert.Equal("new", File.ReadAllText(Cur("lib.dll")));
            Assert.Single(Directory.GetFiles(AppFolder.Current(_app), "lib.dll.mbold-*"));
            Assert.Equal(0, AppFolder.CleanUp(_app)); // still loaded
        }
        finally { NativeLibrary.Free(loaded); }
        Assert.Equal(1, AppFolder.CleanUp(_app));
        Assert.Empty(Directory.GetFiles(AppFolder.Current(_app), "*.mbold-*"));
    }

    [Fact]
    public void AnOldJunctionBecomesAFolder()
    {
        var a = Version("1.0.0", ("lib.dll", "a"));
        Junction.Set(AppFolder.Current(_app), a);
        Assert.True(AppFolder.IsLink(_app));
        Assert.Equal(a, AppFolder.Active(_app));

        AppFolder.ConvertLink(_app);

        Assert.False(AppFolder.IsLink(_app));
        Assert.Equal(a, AppFolder.Active(_app));
        Assert.Equal("a", File.ReadAllText(Cur("lib.dll")));
        Assert.True(File.Exists(Path.Combine(a, "lib.dll"))); // the version folder was not emptied through the link
    }

    [Fact]
    public void ARunningProgramSurvivesTheConversionAndAnUpdate()
    {
        var a = Version("1.0.0");
        var b = Version("1.0.1");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), Path.Combine(a, "multiball.exe"), overwrite: true);
        Junction.Set(AppFolder.Current(_app), a);
        System.Diagnostics.Process Run() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Cur("multiball.exe"), "-n 30 127.0.0.1")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, WorkingDirectory = AppFolder.Current(_app) })!;
        using var old = Run();
        Thread.Sleep(300);
        AppFolder.ConvertLink(_app); // the supervisor's case: running through the junction while it goes
        using var p = Run();
        try
        {
            Thread.Sleep(300);
            AppFolder.Activate(_app, b);  // an update while a program runs from the fixed folder: its exe is set aside
            Assert.False(old.HasExited);
            Assert.False(p.HasExited);
            Assert.Equal("exe 1.0.1", File.ReadAllText(Cur("multiball.exe")));
            Assert.Equal(0, AppFolder.CleanUp(_app)); // still running
        }
        finally { foreach (var x in new[] { old, p }) { x.Kill(); x.WaitForExit(5000); } }
        Assert.Equal(1, AppFolder.CleanUp(_app));
    }

    // A switch cut short: app\current holds files of both versions and no marker.
    void CutShortSwitch(string from, string to)
    {
        AppFolder.Activate(_app, from);
        File.Delete(Cur(".version"));
        File.Copy(Path.Combine(to, "multiball.exe"), Cur("multiball.exe"), overwrite: true);
        File.WriteAllText(Cur("half.dll"), "half");
    }

    [Fact]
    public void ACutShortSwitchIsRepairedFromTheVersionBefore()
    {
        var a = Version("1.0.0", ("lib.dll", "a"));
        var b = Version("1.0.1", ("lib.dll", "b"), ("half.dll", "b"));
        Version("1.0.2"); // newest, but the version before the switch wins
        CutShortSwitch(a, b);
        Assert.True(AppFolder.NeedsRepair(_app));
        Assert.Null(AppFolder.Active(_app));

        var source = AppFolder.RepairSource(_app, a);
        Assert.Equal(a, source);
        AppFolder.Activate(_app, source!);

        Assert.False(AppFolder.NeedsRepair(_app));
        Assert.Equal(a, AppFolder.Active(_app));
        Assert.Equal("exe 1.0.0", File.ReadAllText(Cur("multiball.exe")));
        Assert.Equal("a", File.ReadAllText(Cur("lib.dll")));
        Assert.False(File.Exists(Cur("half.dll")));
    }

    [Fact]
    public void WithoutAUsableVersionBeforeTheNewestCompleteVersionIsUsed()
    {
        var a = Version("1.0.0", ("lib.dll", "a"));
        var b = Version("1.0.9", ("lib.dll", "b"));
        var broken = Path.Combine(_app, "1.0.10"); // newest, but holds no multiball.exe
        Directory.CreateDirectory(broken);
        Directory.CreateDirectory(Path.Combine(_app, "1.0.11.installing"));
        CutShortSwitch(a, b);

        Assert.Equal(b, AppFolder.RepairSource(_app, Path.Combine(_app, "0.9.0"))); // the version before is gone
        Assert.Equal(b, AppFolder.RepairSource(_app, null));
    }

    [Fact]
    public void AFinishedSwitchNeedsNoRepair()
    {
        Assert.False(AppFolder.NeedsRepair(_app)); // no app\current at all
        AppFolder.Activate(_app, Version("1.0.0"));
        Assert.False(AppFolder.NeedsRepair(_app));
    }

    [Fact]
    public void AnUpdateFromAJunctionLeavesTheOldVersionAlone()
    {
        var a = Version("1.0.0", ("lib.dll", "a"));
        var b = Version("1.0.1", ("lib.dll", "b"));
        Junction.Set(AppFolder.Current(_app), a);

        AppFolder.Activate(_app, b);

        Assert.False(AppFolder.IsLink(_app));
        Assert.Equal("b", File.ReadAllText(Cur("lib.dll")));
        Assert.Equal("a", File.ReadAllText(Path.Combine(a, "lib.dll")));
    }

    [Fact]
    public void FoldersAVersionNoLongerHasGoWithTheirFiles()
    {
        var a = Version("1.0.0", ("de/res.dll", "de"), ("ja/res.dll", "ja"), ("deep/er/x.txt", "x"), ("kept/a.txt", "1"), ("kept/gone/b.txt", "2"));
        var b = Version("1.0.1", ("kept/a.txt", "1"));
        AppFolder.Activate(_app, a);
        AppFolder.Activate(_app, b);

        Assert.False(Directory.Exists(Cur("de")));
        Assert.False(Directory.Exists(Cur("ja")));
        Assert.False(Directory.Exists(Cur("deep"))); // the folder and the folder it was in
        Assert.False(Directory.Exists(Cur("kept/gone")));
        Assert.True(File.Exists(Cur("kept/a.txt")));
        Assert.True(Directory.Exists(Path.Combine(a, "de"))); // the version folder itself is untouched

        AppFolder.Activate(_app, a); // a rollback brings them back
        Assert.Equal("de", File.ReadAllText(Cur("de/res.dll")));
        Assert.Equal("x", File.ReadAllText(Cur("deep/er/x.txt")));
        Assert.Equal("2", File.ReadAllText(Cur("kept/gone/b.txt")));
    }

    [Fact]
    public void CleanUpRemovesFoldersAnEarlierSwitchLeftEmpty()
    {
        AppFolder.Activate(_app, Version("1.0.1", ("kept/a.txt", "1")));
        Directory.CreateDirectory(Cur("de"));       // left by a version whose switch removed files only
        Directory.CreateDirectory(Cur("zh/Hant"));
        Directory.CreateDirectory(Cur("fr"));       // held by a file that was in use during the switch
        File.WriteAllText(Cur("fr/res.dll.mbold-0123abcd"), "old");

        Assert.Equal(1, AppFolder.CleanUp(_app)); // files set aside, as before: folders are not counted

        Assert.False(Directory.Exists(Cur("de")));
        Assert.False(Directory.Exists(Cur("zh")));
        Assert.False(Directory.Exists(Cur("fr")));
        Assert.True(File.Exists(Cur("kept/a.txt")));
        Assert.True(File.Exists(Cur("multiball.exe")));
        Assert.Equal("1.0.1", File.ReadAllText(Cur(".version")));
    }

    [Fact]
    public void AFolderStillHoldingAFileInUseStays()
    {
        var a = Version("1.0.0");
        var b = Version("1.0.1");
        Directory.CreateDirectory(Path.Combine(a, "de"));
        File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), Path.Combine(a, "de", "lib.dll"));
        AppFolder.Activate(_app, a);

        var loaded = NativeLibrary.Load(Cur("de/lib.dll")); // like a language file the running supervisor has loaded
        try
        {
            AppFolder.Activate(_app, b);
            Assert.False(File.Exists(Cur("de/lib.dll")));
            Assert.Single(Directory.GetFiles(Cur("de"), "lib.dll.mbold-*")); // set aside: the folder is not empty yet
            Assert.Equal(0, AppFolder.CleanUp(_app));
            Assert.True(Directory.Exists(Cur("de")));
        }
        finally { NativeLibrary.Free(loaded); }
        Assert.Equal(1, AppFolder.CleanUp(_app));
        Assert.False(Directory.Exists(Cur("de")));
    }

    [Fact]
    public void ALinkInsideTheFolderIsNeitherFollowedNorRemoved()
    {
        var outside = Path.Combine(_app, "outside");
        Directory.CreateDirectory(Path.Combine(outside, "empty"));
        AppFolder.Activate(_app, Version("1.0.0"));
        Junction.Set(Cur("link"), outside);

        AppFolder.CleanUp(_app);
        AppFolder.Activate(_app, Version("1.0.1"));

        Assert.True(Directory.Exists(Path.Combine(outside, "empty"))); // not this folder's to remove
        Assert.True(Directory.Exists(Cur("link")));
    }
}
