using System.Text.Json;

namespace Multiball.Prototype;

// Milestone 0 only: reads the cabinet's existing "Tables 10.9" layout (VPX tables and the ExternalApps
// placeholders) so the prototype has real games and media. The real product uses data-only recipes.
sealed class Game
{
    public required string Title { get; init; }
    public required string Folder { get; init; }
    public required string Kind { get; init; } // "VPX" or an ExternalApps profile name
    public required string Target { get; init; }
    public required string Arguments { get; init; }
    public string? WorkingDirectory { get; init; }
    public string? WatchProcess { get; init; } // null: watch the started process
    public int StartTimeout { get; init; } = 60;
    public Dictionary<string, string> Media { get; } = new(StringComparer.OrdinalIgnoreCase);
}

static class Library
{
    public static List<Game> Load(Config cfg)
    {
        var apps = LoadApps(Path.Combine(cfg.TablesRoot, "ExternalApps.json"));
        var games = new List<Game>();
        foreach (var dir in Directory.EnumerateDirectories(cfg.TablesRoot, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith('_') || name.StartsWith("medias", StringComparison.OrdinalIgnoreCase) || dir.Contains("\\_"))
                continue;
            var vpx = Directory.EnumerateFiles(dir, "*.vpx").FirstOrDefault();
            if (vpx == null) continue;
            var baseName = Path.GetFileNameWithoutExtension(vpx);
            var infoPath = Path.Combine(dir, baseName + ".info");
            string title = baseName;
            Game? game = null;
            if (File.Exists(infoPath))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(infoPath), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                    var root = doc.RootElement;
                    if (root.TryGetProperty("Info", out var info) && info.TryGetProperty("Title", out var t) && t.ValueKind == JsonValueKind.String)
                        title = t.GetString()!;
                    if (root.TryGetProperty("ExternalApp", out var ext) && ext.TryGetProperty("App", out var appName)
                        && apps.TryGetValue(appName.GetString()!, out var app))
                    {
                        var args = app.GetProperty("Arguments").GetString()!;
                        foreach (var p in ext.EnumerateObject())
                            if (p.Value.ValueKind == JsonValueKind.String)
                                args = args.Replace("{" + p.Name + "}", p.Value.GetString());
                        args = args.Replace("{Mode}", "").Trim();
                        game = new Game
                        {
                            Title = title, Folder = dir, Kind = appName.GetString()!,
                            Target = app.GetProperty("Target").GetString()!,
                            Arguments = args,
                            WorkingDirectory = app.TryGetProperty("WorkingDirectory", out var wd) ? wd.GetString() : null,
                            WatchProcess = app.TryGetProperty("WatchProcess", out var wp) ? wp.GetString() : null,
                            StartTimeout = app.TryGetProperty("StartTimeout", out var st) ? st.GetInt32() : 120,
                        };
                    }
                }
                catch (Exception e) { Log.Write($"info unreadable: {infoPath}: {e.Message}"); }
            }
            game ??= new Game
            {
                Title = title, Folder = dir, Kind = "VPX",
                Target = cfg.VpxExe,
                Arguments = $"-PrefPath \"{cfg.VpxPrefs}\" -Play \"{vpx}\"",
                WorkingDirectory = Path.GetDirectoryName(cfg.VpxExe),
                StartTimeout = 60,
            };
            var medias = Path.Combine(dir, "medias");
            if (Directory.Exists(medias))
                foreach (var f in Directory.EnumerateFiles(medias))
                {
                    var fn = Path.GetFileName(f);
                    if (!fn.StartsWith('(')) continue;
                    var type = fn[1..fn.IndexOf(')')];
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext is ".png" or ".jpg" or ".jpeg") game.Media.TryAdd(type, f);
                }
            games.Add(game);
        }
        games.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
        return games;
    }

    static Dictionary<string, JsonElement> LoadApps(string path)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return result;
        var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var p in doc.RootElement.GetProperty("Apps").EnumerateObject())
            result[p.Name] = p.Value.Clone();
        return result;
    }
}
