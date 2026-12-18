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

/// <summary>
/// A game's launch setup and entry source as the companion edits it after setup. Entries: the entries typed in
/// ("Name = value" lines) for a game whose entries do not come from a folder; null leaves them as they are.
/// </summary>
public sealed record ListSetup(
    string Target, string? Arguments = null, string? WorkingDirectory = null, string? WatchProcess = null,
    int StartTimeout = 60, string? Folder = null, string? Pattern = null, string? Entries = null);

public static class CustomGames
{
    /// <summary>The list's current setup (its first folder source, and its typed entries when it has no folder).</summary>
    public static ListSetup Read(LibraryData lib, GameList list)
    {
        lib.Recipes.TryGetValue(list.Recipe, out var r);
        r ??= new Recipe();
        var src = list.Sources.FirstOrDefault();
        string? entries = null;
        if (src == null)
            entries = string.Join("\n", lib.Games.Where(g => g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase) && g.File == null)
                .Select(g => g.Values.TryGetValue("Value", out var v) ? $"{g.Name} = {v}" : g.Name));
        return new ListSetup(r.Target, r.Arguments, r.WorkingDirectory, r.WatchProcess, r.StartTimeout, src?.Folder, src?.Pattern, entries);
    }

    /// <summary>
    /// Saves an edited setup. The recipe gets its own copy first if other lists share it. Typed entries are added or
    /// get their new value (matched by name); entries left out of the text stay (they are removed on their own page).
    /// Returns what to fix, or null; added: the number of entries added.
    /// </summary>
    public static string? Apply(LibraryData lib, GameList list, ListSetup s, out int added)
    {
        added = 0;
        if (string.IsNullOrWhiteSpace(s.Target)) return "Say which program starts it.";
        if (s.StartTimeout is < 5 or > 600) return "The start wait is 5 to 600 seconds.";
        if (!Blank(s.Folder) && !Blank(s.Entries)) return "Use a folder or a list of entries, not both.";

        if (lib.Lists.Any(l => l != list && l.Recipe.Equals(list.Recipe, StringComparison.OrdinalIgnoreCase)) || !lib.Recipes.ContainsKey(list.Recipe))
        {
            var copy = lib.Recipes.TryGetValue(list.Recipe, out var shared) ? Clone(shared) : new Recipe();
            list.Recipe = Unique(list.Id, id => lib.Recipes.ContainsKey(id));
            lib.Recipes[list.Recipe] = copy;
        }
        var r = lib.Recipes[list.Recipe];
        r.Target = Unquote(s.Target);
        r.Arguments = s.Arguments?.Trim() ?? "";
        r.WorkingDirectory = Blank(s.WorkingDirectory) ? null : Unquote(s.WorkingDirectory!);
        r.WatchProcess = Blank(s.WatchProcess) ? null : Path.GetFileName(Unquote(s.WatchProcess!));
        r.StartTimeout = s.StartTimeout;

        if (Blank(s.Folder)) { if (list.Sources.Count > 0) list.Sources.RemoveAt(0); }
        else
        {
            if (list.Sources.Count == 0) list.Sources.Add(new FolderSource());
            list.Sources[0].Folder = Unquote(s.Folder!);
            list.Sources[0].Pattern = Blank(s.Pattern) ? "*.*" : s.Pattern!.Trim();
        }

        if (s.Entries != null && list.Sources.Count == 0)
        {
            var mine = lib.Games.Where(g => g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase) && g.File == null).ToList();
            var ids = new HashSet<string>(lib.Games.Select(g => g.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in ParseEntries(s.Entries))
            {
                var g = mine.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (g == null)
                {
                    var id = Unique($"{list.Id}:{Slug(name)}", ids.Contains);
                    ids.Add(id);
                    g = new Game { Id = id, List = list.Id, Name = name };
                    lib.Games.Add(g);
                    added++;
                }
                if (value != null) g.Values["Value"] = value; else g.Values.Remove("Value");
            }
        }
        return null;
    }

    /// <summary>
    /// Takes a game (list) out of the library: its entries, its own playlists, its entries in other playlists, and its
    /// launch setup unless another game uses it. Files on disk are never touched. Returns the number of entries removed.
    /// </summary>
    public static int Remove(LibraryData lib, GameList list)
    {
        var ids = lib.Games.Where(g => g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase)).Select(g => g.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        lib.Games.RemoveAll(g => ids.Contains(g.Id));
        lib.Playlists.RemoveAll(p => p.List != null && p.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase));
        foreach (var p in lib.Playlists) p.Games.RemoveAll(ids.Contains);
        lib.Lists.Remove(list);
        if (!lib.Lists.Any(l => l.Recipe.Equals(list.Recipe, StringComparison.OrdinalIgnoreCase))) lib.Recipes.Remove(list.Recipe);
        return ids.Count;
    }

    static Recipe Clone(Recipe r) =>
        System.Text.Json.JsonSerializer.Deserialize<Recipe>(System.Text.Json.JsonSerializer.Serialize(r))!;

    /// <summary>Checks the spec; null if it can be added, else what to fix (in words for the user).</summary>
    public static string? Problem(CustomGameSpec s)
    {
        if (string.IsNullOrWhiteSpace(s.Name)) return "Give it a name.";
        if (string.IsNullOrWhiteSpace(s.Target)) return "Say which program starts it.";
        if (s.StartTimeout is < 5 or > 600) return "The start wait is 5 to 600 seconds.";
        if (!string.IsNullOrWhiteSpace(s.Folder) && !string.IsNullOrWhiteSpace(s.Entries)) return "Use a folder or a list of entries, not both.";
        return null;
    }

    /// <summary>
    /// A program or folder that is written as a full path but is not on this PC: the typo shows when saving, not as a
    /// failed launch later. Bare names ("notepad"), URLs (steam://...) and paths with placeholders ({File}) are not
    /// checked: Windows or the game resolves those.
    /// </summary>
    public static string? Missing(string? target, string? workingDirectory, string? folder, Func<string, bool> fileExists, Func<string, bool> dirExists)
    {
        static bool Checkable(string? p) => !Blank(p) && !p!.Contains('{') && !p.Contains("://", StringComparison.Ordinal) && Path.IsPathRooted(Unquote(p));
        if (Checkable(target) && !fileExists(Unquote(target!)) && !dirExists(Unquote(target!)))
            return $"There is no {Unquote(target!)} on this PC. Check the program's path.";
        if (Checkable(workingDirectory) && !dirExists(Unquote(workingDirectory!)))
            return $"There is no folder {Unquote(workingDirectory!)} on this PC.";
        if (Checkable(folder) && !dirExists(Unquote(folder!)))
            return $"There is no folder {Unquote(folder!)} on this PC.";
        return null;
    }

    /// <summary>
    /// A link or a launcher (steam://, a shortcut, a .bat) only hands the start to another program and ends: without
    /// that program to watch, Multiball cannot tell when the game runs or ends. Null, or what to fill in.
    /// </summary>
    public static string? NeedsWatch(string? target, string? watchProcess)
    {
        if (Blank(target) || !Blank(watchProcess)) return null;
        var t = Unquote(target!);
        bool handsOff = t.Contains("://", StringComparison.Ordinal)
                        || Path.GetExtension(t).ToLowerInvariant() is ".lnk" or ".url" or ".bat" or ".cmd";
        return handsOff
            ? "This starts the game through a link or a launcher. Under More, fill in the process to watch: the program that is the game (for example game.exe, as Task Manager shows it)."
            : null;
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
