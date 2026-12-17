namespace Multiball.Core;

/// <summary>The data folder: library.json (the user's library), stats.json (plays, failures), logs.</summary>
public sealed class DataFolder
{
    public string Root { get; }
    public JsonStore<LibraryData> LibraryStore { get; }
    public JsonStore<StatsData> StatsStore { get; }
    public string Logs => Path.Combine(Root, "logs");

    public DataFolder(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
        LibraryStore = new JsonStore<LibraryData>(Path.Combine(root, "library.json"), LibraryData.CurrentSchema, d => d.SchemaVersion);
        StatsStore = new JsonStore<StatsData>(Path.Combine(root, "stats.json"), 1, d => d.SchemaVersion);
    }

    /// <summary>%LOCALAPPDATA%\Multiball unless MULTIBALL_HOME is set (tests, portable installs).</summary>
    public static string DefaultRoot()
    {
        var env = Environment.GetEnvironmentVariable("MULTIBALL_HOME");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Multiball");
    }

    public Library Load()
    {
        var lib = new Library(LibraryStore.Load(), StatsStore.Load()) { CaptureFolder = Path.Combine(Root, "captures"), MediaFolder = Path.Combine(Root, "media") };
        foreach (var p in LibraryStore.Problems.Concat(StatsStore.Problems)) Log.Warn(p);
        return lib;
    }

    public void Save(Library lib)
    {
        lib.Data.SchemaVersion = LibraryData.CurrentSchema;
        LibraryStore.Save(lib.Data);
        StatsStore.Save(lib.Stats);
    }

    public void SaveStats(Library lib) => StatsStore.Save(lib.Stats);
}
