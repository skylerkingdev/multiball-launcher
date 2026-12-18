using System.Text.RegularExpressions;

namespace Multiball.Core;

/// <summary>
/// Where Steam is on this PC: its program folder (from the registry, as Steam records it) and every library folder
/// it installs games to (steamapps\libraryfolders.vdf), so a profile written for the default folder also finds a game
/// on another drive. Paths only; nothing is started.
/// </summary>
public static partial class Steam
{
    public const string DefaultRoot = @"C:\Program Files (x86)\Steam";

    /// <summary>Tests replace these (no registry, no Steam).</summary>
    public static Func<string?> FindRoot = RootFromRegistry;
    public static Func<string, string?> ReadText = p => File.Exists(p) ? File.ReadAllText(p) : null;

    static string? RootFromRegistry()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var path = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                       ?? Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            return string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path.Replace('/', '\\'));
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or ArgumentException) { return null; }
    }

    /// <summary>Steam's folder here, or null when Steam is not installed (or not where it says).</summary>
    public static string? Root() => FindRoot();

    /// <summary>Every "steamapps\common" folder: the main one first, then the other libraries.</summary>
    public static List<string> GameFolders()
    {
        var list = new List<string>();
        var root = Root();
        if (root == null) return list;
        void Add(string lib)
        {
            var common = Path.Combine(lib.Replace(@"\\", @"\"), "steamapps", "common");
            if (!list.Contains(common, StringComparer.OrdinalIgnoreCase)) list.Add(common);
        }
        Add(root);
        if (ReadText(Path.Combine(root, "steamapps", "libraryfolders.vdf")) is { } vdf)
            foreach (Match m in LibraryPath().Matches(vdf)) Add(m.Groups[1].Value);
        return list;
    }

    /// <summary>A path under the default Steam folder, moved to where Steam really is here (unchanged otherwise).</summary>
    public static string Rebase(string path)
    {
        var norm = path.Replace('/', '\\');
        if (!norm.StartsWith(DefaultRoot, StringComparison.OrdinalIgnoreCase)) return path;
        var root = Root();
        if (root == null || root.Equals(DefaultRoot, StringComparison.OrdinalIgnoreCase)) return path;
        return root + norm[DefaultRoot.Length..];
    }

    /// <summary>Is this a Steam games folder path ("...\steamapps\common")?</summary>
    public static bool IsGameFolder(string path) =>
        path.Replace('/', '\\').TrimEnd('\\').EndsWith(@"\steamapps\common", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPath();
}
