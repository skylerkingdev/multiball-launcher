using System.Text.Json;

namespace Multiball.Tests;

// NOTICE.md lists the software the download and the bot contain, and nothing else. It is written by hand, so this
// keeps it honest: every package a shipped project resolves (its packages.lock.json) is named there with that
// version, unless nothing of it is in the build, and then it is not named at all.
public class NoticeTests
{
    static readonly string Root = FindRoot();

    /// <summary>
    /// Packages a lock file names that put no file in the Windows build. This list is not taken on trust:
    /// tools\Publish.ps1 compares every package's files with the build it has just made, and stops when a package
    /// that NOTICE.md leaves out is in the build, or one it names is not.
    /// </summary>
    static readonly Dictionary<string, string> NotInTheBuild = new()
    {
        ["SkiaSharp.NativeAssets.macOS"] = "comes with SkiaSharp; it has no files for Windows",
        ["System.Drawing.Common"] = "asked for by QRCoder; the build has the newer file of the .NET Windows Desktop runtime instead",
        ["Microsoft.Win32.SystemEvents"] = "asked for by System.Drawing.Common; the same",
    };

    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Multiball.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("solution folder not found");
    }

    /// <summary>The packages (name, version) in a project's lock file; project references are left out.</summary>
    static IEnumerable<(string Name, string Version)> Packages(string project)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "src", project, "packages.lock.json")));
        foreach (var framework in doc.RootElement.GetProperty("dependencies").EnumerateObject())
            foreach (var package in framework.Value.EnumerateObject())
                if (package.Value.GetProperty("type").GetString() != "Project")
                    yield return (package.Name, package.Value.GetProperty("resolved").GetString()!);
    }

    [Theory]
    [InlineData("Multiball.App")]
    [InlineData("Multiball.Watch")]
    [InlineData("Multiball.Bot")]
    public void Every_package_a_shipped_project_uses_is_in_the_notices_with_its_version(string project)
    {
        string notice = File.ReadAllText(Path.Combine(Root, "NOTICE.md"));
        var packages = Packages(project).Distinct().ToList();
        Assert.NotEmpty(packages);
        var missing = packages.Where(p => !NotInTheBuild.ContainsKey(p.Name) && !notice.Contains($"{p.Name} {p.Version}", StringComparison.Ordinal)).ToList();
        Assert.True(missing.Count == 0, "not in NOTICE.md (name and version): " + string.Join(", ", missing.Select(p => $"{p.Name} {p.Version}")));
    }

    [Fact]
    public void The_notices_name_nothing_that_is_not_in_the_build()
    {
        string notice = File.ReadAllText(Path.Combine(Root, "NOTICE.md"));
        var named = NotInTheBuild.Keys.Where(name => notice.Contains(name, StringComparison.Ordinal)).ToList();
        Assert.True(named.Count == 0, "named in NOTICE.md but not shipped: " + string.Join(", ", named));
        // and the list itself is current: each entry is still a package of the app
        var app = Packages("Multiball.App").Select(p => p.Name).ToHashSet();
        Assert.All(NotInTheBuild.Keys, name => Assert.Contains(name, app));
    }

    [Fact]
    public void The_notices_give_the_licence_texts_they_refer_to()
    {
        string notice = File.ReadAllText(Path.Combine(Root, "NOTICE.md"));
        Assert.Contains("Permission is hereby granted, free of charge", notice);           // MIT
        Assert.Contains("This notice may not be removed or altered from any source distribution", notice); // zlib (SDL)
    }
}
