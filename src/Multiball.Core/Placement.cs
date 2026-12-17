using System.Text;
using System.Text.RegularExpressions;

namespace Multiball.Core;

/// <summary>
/// File placement (R-REM-8), generic: rules are data on each list. Also the name, maker and year guessed from a file
/// name, the ROM name found in a table's script, and the folders a game owns.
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

    static readonly Regex GameNameInScript = new(@"cGameName\s*=\s*""(?<rom>[A-Za-z0-9_\-]{2,20})""", RegexOptions.Compiled);

    /// <summary>
    /// The ROM a table asks for (its script's cGameName), from a .vbs or straight from the .vpx bytes, where the script
    /// is stored as plain text. Best effort: null when not found.
    /// </summary>
    public static string? FindRom(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[4 << 20];
            string carry = "";
            int read;
            while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
            {
                var text = carry + Encoding.Latin1.GetString(buffer, 0, read);
                var m = GameNameInScript.Match(text);
                if (m.Success) return m.Groups["rom"].Value;
                carry = text.Length > 200 ? text[^200..] : text;
            }
        }
        catch (IOException) { }
        return null;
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

    /// <summary>
    /// Starting rules for a list whose games are VPX tables (its recipe runs VPinballX*): table extras next to the
    /// table, ROMs and colour files under PinMAME when VPX's settings name its folder. Anything else is asked about.
    /// </summary>
    public static List<PlacementRule> VpxDefaults(Recipe recipe)
    {
        var rules = new List<PlacementRule>
        {
            new() { Pattern = "*.directb2s;*.vbs;*.ini;*.txt;*.pdf;*.md;*.xml", Target = "{GameFolder}" },
            new() { Pattern = "*.bak;*.log;*.dmp;Thumbs.db;desktop.ini", Target = "" },
        };
        var pinmame = PinMameFolder(recipe);
        if (pinmame != null)
        {
            rules.Add(new() { Pattern = "*.zip", Target = Path.Combine(pinmame, "roms") });
            rules.Add(new() { Pattern = "*.cRZ;*.cROM;*.pal;*.pac;*.vni", Target = Path.Combine(pinmame, "altcolor", "{Rom}") });
            rules.Add(new() { Pattern = "*.nv", Target = Path.Combine(pinmame, "nvram") });
        }
        return rules;
    }

    public static bool IsVpx(Recipe recipe) => Path.GetFileName(recipe.Target).StartsWith("VPinballX", StringComparison.OrdinalIgnoreCase);

    /// <summary>PinMAMEPath from the VPinballX.ini the recipe uses (-PrefPath folder, else next to the exe).</summary>
    public static string? PinMameFolder(Recipe recipe)
    {
        var candidates = new List<string>();
        var m = Regex.Match(recipe.Arguments, @"-PrefPath\s+(""(?<p>[^""]+)""|(?<p>\S+))", RegexOptions.IgnoreCase);
        if (m.Success) candidates.Add(Path.Combine(m.Groups["p"].Value, "VPinballX.ini"));
        try { candidates.Add(Path.Combine(Path.GetDirectoryName(recipe.Target) ?? "", "VPinballX.ini")); } catch (ArgumentException) { }
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VPinballX", "VPinballX.ini"));
        foreach (var ini in candidates)
        {
            try
            {
                if (!File.Exists(ini)) continue;
                foreach (var line in File.ReadLines(ini))
                {
                    var l = Regex.Match(line, @"^\s*PinMAMEPath\s*=\s*(?<v>.+?)\s*$", RegexOptions.IgnoreCase);
                    if (l.Success && Directory.Exists(l.Groups["v"].Value)) return l.Groups["v"].Value.TrimEnd('\\');
                }
            }
            catch (IOException) { }
        }
        return null;
    }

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
