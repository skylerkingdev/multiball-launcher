using System.Text.Json;

namespace Multiball.Tests;

// NOTICE.md lists the software the download and the bot contain. It is written by hand, so this keeps it honest:
// every package a shipped project resolves (its packages.lock.json) is named there with that version.
public class NoticeTests
{
    static readonly string Root = FindRoot();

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
        var missing = packages.Where(p => !notice.Contains($"{p.Name} {p.Version}", StringComparison.Ordinal)).ToList();
        Assert.True(missing.Count == 0, "not in NOTICE.md (name and version): " + string.Join(", ", missing.Select(p => $"{p.Name} {p.Version}")));
    }

    [Fact]
    public void The_notices_give_the_licence_texts_they_refer_to()
    {
        string notice = File.ReadAllText(Path.Combine(Root, "NOTICE.md"));
        Assert.Contains("Permission is hereby granted, free of charge", notice);           // MIT
        Assert.Contains("This notice may not be removed or altered from any source distribution", notice); // zlib (SDL)
    }
}
