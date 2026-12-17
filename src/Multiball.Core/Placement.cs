using System.Text;
using System.Text.RegularExpressions;

namespace Multiball.Core;

/// <summary>
/// File placement (R-REM-8), generic: rules are data on each list (the library setup writes a kind's starting rules).
/// Also the name, maker and year guessed from a file name, and the folders a game owns.
/// </summary>
public static class Placement
{
    public static PlacementRule? Match(GameList list, string fileName) =>
        list.Placement.FirstOrDefault(r => Matches(r.Pattern, fileName));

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
    /// list's source folders and holds no other game of the list. Null otherwise: then only the game's own files count.
    /// </summary>
    public static string? GameFolder(Library lib, Game game)
    {
        if (game.File == null) return null;
        var list = lib.GetList(game.List);
        if (list == null) return null;
        var dir = Path.GetDirectoryName(Path.GetFullPath(game.File))!;
        bool below = list.Sources.Any(s => IsBelow(dir, s.Folder));
        if (!below) return null;
        bool shared = lib.Data.Games.Any(g => g != game && g.File != null && g.List == game.List &&
            IsBelowOrSame(Path.GetDirectoryName(Path.GetFullPath(g.File))!, dir));
        return shared ? null : dir;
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
