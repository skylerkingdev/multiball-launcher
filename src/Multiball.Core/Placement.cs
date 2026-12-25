using System.Text.RegularExpressions;

namespace Multiball.Core;

/// <summary>
/// File placement, generic: rules are data on each list (the library setup writes a kind's starting rules).
/// Also the name, maker and year guessed from a file name, and the folders a game owns.
/// </summary>
public static class Placement
{
    public static PlacementRule? Match(GameList list, string fileName) =>
        list.Placement.FirstOrDefault(r => Matches(r.Pattern, fileName));

    /// <summary>The first rule whose pattern matches the file and whose condition holds (see <see cref="Holds"/>).</summary>
    public static PlacementRule? Match(GameList list, string fileName, Func<PlacementRule, bool> holds) =>
        list.Placement.FirstOrDefault(r => Matches(r.Pattern, fileName) && holds(r));

    /// <summary>
    /// Does a rule's condition hold: it has none, or its IfExists path is there for this game. For a game with a
    /// folder of its own (<paramref name="ownFolders"/>: the own folders of the list's other games; null when the game
    /// shares its folder) a condition its own folder does not meet, as with a new table whose folder is not made yet,
    /// holds when another table's own folder meets it: a new table is filed the way the others are.
    /// </summary>
    public static bool Holds(PlacementRule rule, IReadOnlyDictionary<string, string> values, IReadOnlyCollection<string>? ownFolders = null, Func<string, bool>? exists = null)
    {
        if (string.IsNullOrWhiteSpace(rule.IfExists)) return true;
        exists ??= p => Directory.Exists(p) || File.Exists(p);
        if (ResolveTarget(rule.IfExists, values) is { } path && exists(path)) return true;
        if (ownFolders == null || !rule.IfExists.Contains("{GameFolder}", StringComparison.OrdinalIgnoreCase)) return false;
        var other = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        foreach (var folder in ownFolders)
        {
            other["GameFolder"] = folder;
            if (ResolveTarget(rule.IfExists, other) is { } there && exists(there)) return true;
        }
        return false;
    }

    public static bool Matches(string patterns, string fileName) =>
        patterns.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(p => Regex.IsMatch(fileName, "^" + Regex.Escape(p).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase));

    /// <summary>The target folder of a rule with its placeholders filled in; null when a placeholder has no value.</summary>
    public static string? ResolveTarget(string target, IReadOnlyDictionary<string, string> values)
    {
        bool missing = false;
        var s = Regex.Replace(target, @"\{(\w+)\}", m =>
        {
            if (values.TryGetValue(m.Groups[1].Value, out var v) && !string.IsNullOrWhiteSpace(v)) return v;
            missing = true;
            return "";
        });
        if (missing) return null;
        return Path.GetFullPath(s.Replace('/', Path.DirectorySeparatorChar));
    }

    static readonly Regex NameMakerYear = new(@"^(?<name>.+?)\s*\((?<maker>[^()]*?)\s*(?<year>(19|20)\d\d)\)", RegexOptions.Compiled);

    /// <summary>"Medieval Madness (Williams 1997) VPW 1.2" → ("Medieval Madness", "Williams", 1997).</summary>
    public static (string Name, string? Manufacturer, int? Year) ParseName(string fileBase)
    {
        var m = NameMakerYear.Match(fileBase);
        if (!m.Success) return (fileBase.Replace('_', ' ').Trim(), null, null);
        var maker = m.Groups["maker"].Value.Trim().TrimEnd(',');
        return (m.Groups["name"].Value.Trim(), maker.Length > 0 ? maker : null, int.Parse(m.Groups["year"].Value));
    }

    /// <summary>
    /// The folder that belongs to this game alone: the folder of its file, if that is below (not equal to) one of the
    /// list's source folders, holds no other game of any list (in it or further down), is not and does not hold any
    /// list's tables folder, and holds no playlist file. Null otherwise: then only the game's own files count
    /// (<see cref="NamedLike"/>). Removing a game archives this folder whole, so the check is strict.
    /// </summary>
    public static string? GameFolder(Library lib, Game game)
    {
        if (game.File == null) return null;
        var list = lib.GetList(game.List);
        if (list == null) return null;
        var dir = Path.GetDirectoryName(Path.GetFullPath(game.File))!;
        if (!list.Sources.Any(s => Safe(() => IsBelow(dir, s.Folder)))) return null;
        if (lib.Data.Lists.Any(l => l.Sources.Any(s => !string.IsNullOrWhiteSpace(s.Folder) && Safe(() => IsBelowOrSame(s.Folder, dir))))) return null;
        if (lib.Data.Games.Any(g => g != game && g.File != null && Safe(() => IsBelowOrSame(Path.GetDirectoryName(Path.GetFullPath(g.File))!, dir)))) return null;
        try
        {
            if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*" + PlaylistTransfer.FileSuffix, SearchOption.AllDirectories).Any()) return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } // cannot tell: not its own
        return dir;
    }

    static bool Safe(Func<bool> test)
    {
        try { return test(); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>
    /// How a list's tables are laid out: each game that is alone in its folder (below the list's tables folder, no
    /// other game of any list in it or further down), with that folder. From the library alone, no file access.
    /// </summary>
    public static Dictionary<Game, string> OwnFolders(Library lib, GameList list)
    {
        static string Norm(string dir) => dir.TrimEnd('\\', '/').ToLowerInvariant();
        var count = new Dictionary<string, int>();
        var hasBelow = new HashSet<string>();
        var dirs = new Dictionary<Game, string>();
        foreach (var g in lib.Data.Games)
        {
            if (g.File == null) continue;
            string dir;
            try { dir = Path.GetDirectoryName(Path.GetFullPath(g.File)) ?? ""; }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (dir.Length == 0) continue;
            dirs[g] = dir;
            var key = Norm(dir);
            count[key] = count.GetValueOrDefault(key) + 1;
            for (var up = Path.GetDirectoryName(dir); !string.IsNullOrEmpty(up) && hasBelow.Add(Norm(up)); up = Path.GetDirectoryName(up)) { }
        }
        var own = new Dictionary<Game, string>();
        foreach (var (g, dir) in dirs)
        {
            if (g.Missing || !g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase)) continue;
            var key = Norm(dir);
            if (count[key] == 1 && !hasBelow.Contains(key) && list.Sources.Any(s => Safe(() => IsBelow(dir, s.Folder)))) own[g] = dir;
        }
        return own;
    }

    /// <summary>
    /// What the health check says when a list's table files are missing: which tables (the first three by name, then
    /// how many more) and what to do. Null when none is missing.
    /// </summary>
    public static string? MissingFiles(Library lib, GameList list)
    {
        var names = lib.Data.Games.Where(g => g.Missing && g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase))
            .Select(g => g.Year is { } y ? $"{g.Name} ({y})" : g.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (names.Count == 0) return null;
        var which = string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" and {names.Count - 3} more" : "");
        return names.Count == 1
            ? $"{list.Name}: the table file of {which} is missing. Put it back, or remove the table from the library in the companion (Problems)"
            : $"{list.Name}: {names.Count} table files are missing: {which}. Put them back, or remove the tables from the library in the companion (Problems)";
    }

    /// <summary>
    /// Taking a table whose file is missing out of the library: only its pictures go (to the archive). Files it had
    /// elsewhere (a ROM, its saves) stay: the same table under a new name may be using them. Null: the table's file
    /// is there (again), so nothing is to be removed this way.
    /// </summary>
    public static List<string>? RemovalOfMissing(Library lib, Game game, Func<string, bool>? exists = null)
    {
        if (!game.Missing || game.File == null || (exists ?? File.Exists)(game.File)) return null;
        return lib.CaptureDir(game) is { } pictures ? new() { pictures } : new();
    }

    /// <summary>
    /// Does a new table of the list get a folder of its own: when most of the list's tables have one, or the list
    /// has no table yet. Otherwise it goes next to the others.
    /// </summary>
    public static bool NewGameGetsFolder(Library lib, GameList list, int? ownFolders = null)
    {
        int tables = lib.Data.Games.Count(g => g.File != null && !g.Missing && g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase));
        return tables == 0 || (ownFolders ?? OwnFolders(lib, list).Count) * 2 > tables;
    }

    /// <summary>
    /// A table's files in a folder it shares with other tables: only those named exactly like the table, whatever
    /// their extension ("Table.vpx", "Table.directb2s"; not "Table 2.vpx" or "Table.v2.vpx").
    /// </summary>
    public static List<string> NamedLike(string tableFile)
    {
        var dir = Path.GetDirectoryName(tableFile);
        var stem = Path.GetFileNameWithoutExtension(tableFile);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return new();
        return Directory.EnumerateFiles(dir)
            .Where(f => Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// The files that take a table's new name when its file is replaced by one named differently: those beside it,
    /// named like it, of a kind its game's own rules put beside a table (a backglass, its settings). Never a file that
    /// is a table of any game, and never one its rules put elsewhere (a ROM that happens to have the table's name).
    /// None at all when a table of another game beside it has the same name: whose they are cannot be told.
    /// Not its script either: see <see cref="OldScript"/>.
    /// </summary>
    public static List<string> RenamedWith(Library lib, GameList list, string tableFile) =>
        OwnBeside(lib, list, tableFile).Where(f => !IsScript(f)).ToList();

    /// <summary>
    /// The script beside a table that gets a new version. It is the old version's code, and VPX runs it in place of
    /// the one inside a table of that name, so it leaves with the old file. Null: there is none.
    /// </summary>
    public static string? OldScript(Library lib, GameList list, string tableFile) => OwnBeside(lib, list, tableFile).FirstOrDefault(IsScript);

    /// <summary>
    /// The scripts that leave when an archive entry puts tables back: each belongs to the version that is there now
    /// (see <see cref="OldScript"/>). Not one the entry brings back itself.
    /// </summary>
    public static List<string> ScriptsLeaving(Library lib, ArchiveEntry entry)
    {
        var back = entry.Files.Select(f => f.Original).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return lib.Data.Games.Where(g => g.File != null && back.Contains(g.File))
            .Select(g => lib.GetList(g.List) is { } list ? OldScript(lib, list, g.File!) : null)
            .Where(f => f != null && !back.Contains(f)).Select(f => f!).ToList();
    }

    /// <summary>What a Mac adds to the zips it makes ("__MACOSX/Table/._Table.vpx"): never a file of a table.</summary>
    public static bool IsMacExtra(string zipPath) =>
        zipPath.Replace('\\', '/').Split('/').Contains("__MACOSX", StringComparer.OrdinalIgnoreCase);

    static bool IsScript(string file) => Path.GetExtension(file).Equals(".vbs", StringComparison.OrdinalIgnoreCase);

    static List<string> OwnBeside(Library lib, GameList list, string tableFile)
    {
        var like = NamedLike(tableFile).Where(f => !string.Equals(f, tableFile, StringComparison.OrdinalIgnoreCase)).ToList();
        var tables = lib.Data.Games.Where(g => g.File != null).Select(g => g.File!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (like.Any(tables.Contains)) return new();
        return like.Where(f => Match(list, Path.GetFileName(f))?.Target.Trim() is "{GameFolder}").ToList();
    }

    public static bool IsBelow(string path, string root)
    {
        var p = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return p.Length > r.Length && p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBelowOrSame(string path, string root) =>
        IsBelow(path, root) || string.Equals(Path.GetFullPath(path).TrimEnd('\\'), Path.GetFullPath(root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>A safe folder or file name: characters Windows refuses are dropped.</summary>
    public static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Where(c => !bad.Contains(c)).ToArray()).Trim().TrimEnd('.');
        return s.Length == 0 ? "Game" : s;
    }

    /// <summary>
    /// Moves a file into place without ever leaving a half-written file at the destination: a rename on the same
    /// drive, else a copy to a temporary name next to it and a rename.
    /// </summary>
    public static void MoveInto(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (string.Equals(Path.GetPathRoot(Path.GetFullPath(source)), Path.GetPathRoot(Path.GetFullPath(destination)), StringComparison.OrdinalIgnoreCase))
        {
            File.Move(source, destination);
            return;
        }
        var part = destination + ".mbpart";
        using (var src = new FileStream(source, FileMode.Open, FileAccess.Read))
        using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write))
        {
            src.CopyTo(dst, 1 << 20);
            dst.Flush(true);
        }
        File.Move(part, destination);
        File.Delete(source);
    }
}
