using System.Text;

namespace Multiball.Core;

/// <summary>
/// A game set up by hand, for anything without a profile (another emulator, an arcade frontend, any program).
/// Its entries come from a folder (every file matching Pattern; the recipe uses {File}), from lines typed in
/// ("Name" or "Name = value"; the recipe uses {Value}), or, with neither, it is one entry: the program itself.
/// </summary>
/// <param name="Name">The game's name on the cabinet.</param>
/// <param name="Target">Program, shortcut or URL to start.</param>
/// <param name="Entries">Lines "Name" or "Name = value".</param>
public sealed record CustomGameSpec(
    string Name, string Target, string? Arguments = null, string? WorkingDirectory = null, string? WatchProcess = null,
    int? StartTimeout = null, string? Folder = null, string? Pattern = null, string? Entries = null, bool Capture = false);

public static class CustomGames
{
    /// <summary>Checks the spec; null if it can be added, else what to fix (in words for the user).</summary>
    public static string? Problem(CustomGameSpec s)
    {
        if (string.IsNullOrWhiteSpace(s.Name)) return "Give it a name.";
        if (string.IsNullOrWhiteSpace(s.Target)) return "Say which program starts it.";
        if (s.StartTimeout is < 5 or > 600) return "The start wait is 5 to 600 seconds.";
        if (!string.IsNullOrWhiteSpace(s.Folder) && !string.IsNullOrWhiteSpace(s.Entries)) return "Use a folder or a list of entries, not both.";
        return null;
    }

    /// <summary>Adds the recipe, the list and (unless they come from a folder) its entries.</summary>
    public static GameList Create(LibraryData lib, CustomGameSpec s)
    {
        if (Problem(s) is { } p) throw new ArgumentException(p);
        var baseId = Slug(s.Name);
        var recipeId = Unique(baseId, id => lib.Recipes.ContainsKey(id));
        lib.Recipes[recipeId] = new Recipe
        {
            Target = Unquote(s.Target),
            Arguments = s.Arguments?.Trim() ?? "",
            WorkingDirectory = Blank(s.WorkingDirectory) ? null : Unquote(s.WorkingDirectory!),
            WatchProcess = Blank(s.WatchProcess) ? null : Path.GetFileName(Unquote(s.WatchProcess!)),
            StartTimeout = s.StartTimeout ?? 60,
        };
        var list = new GameList
        {
            Id = Unique(baseId, id => lib.Lists.Any(l => l.Id.Equals(id, StringComparison.OrdinalIgnoreCase))),
            Name = s.Name.Trim(),
            Recipe = recipeId,
            Capture = s.Capture,
        };
        if (!Blank(s.Folder))
            list.Sources.Add(new FolderSource { Folder = Unquote(s.Folder!), Pattern = Blank(s.Pattern) ? "*.*" : s.Pattern!.Trim() });
        lib.Lists.Add(list);

        if (Blank(s.Folder))
        {
            var entries = ParseEntries(s.Entries);
            if (entries.Count == 0) entries.Add((list.Name, null)); // just the program
            var ids = new HashSet<string>(lib.Games.Select(g => g.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in entries)
            {
                var id = Unique($"{list.Id}:{Slug(name)}", ids.Contains);
                ids.Add(id);
                var g = new Game { Id = id, List = list.Id, Name = name };
                if (value != null) g.Values["Value"] = value;
                lib.Games.Add(g);
            }
        }
        return list;
    }

    /// <summary>"Name" or "Name = value" per line; blank lines and duplicates of a name are skipped.</summary>
    public static List<(string Name, string? Value)> ParseEntries(string? text)
    {
        var result = new List<(string, string?)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var eq = line.IndexOf('=');
            var name = (eq < 0 ? line : line[..eq]).Trim();
            var value = eq < 0 ? null : line[(eq + 1)..].Trim();
            if (name.Length == 0 || !seen.Add(name)) continue;
            result.Add((name, string.IsNullOrEmpty(value) ? null : value));
        }
        return result;
    }

    static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);
    static string Unquote(string s) => s.Trim().Trim('"').Trim();

    static string Unique(string id, Func<string, bool> taken)
    {
        if (!taken(id)) return id;
        for (int i = 2; ; i++) if (!taken($"{id}-{i}")) return $"{id}-{i}";
    }

    static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s.Trim().ToLowerInvariant())
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        var slug = sb.ToString().Trim('-');
        return slug.Length == 0 ? "game" : slug.Length > 40 ? slug[..40].Trim('-') : slug;
    }
}
