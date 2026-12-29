using System.Text.Json;

namespace Multiball.Core;

/// <summary>What a table file says about itself: its author's fields in the VPX editor's Table Info.</summary>
/// <param name="Released">as its author wrote it</param>
/// <param name="FileChanged">the file's own date</param>
public sealed record TableInfo(string? Name, string? Version, string? Authors, string? Released, DateTime FileChanged, string? Backglass, string? BackglassAuthor);

/// <param name="Shared">how many of its authors the installed table names too</param>
/// <param name="Installed">certainly the installed one: its version, and the most authors in common</param>
public sealed record SheetTable(string? Version, List<string> Authors, List<string> Features, string? Comment, DateTime? Updated, string? Url, int Shared, bool Installed);

/// <param name="Url">its page on the spreadsheet</param>
/// <param name="Tables">its VPX tables, those with the most authors in common first, then the newest</param>
/// <param name="Newer">what may be a newer version of the installed table; null: none, or it cannot be told</param>
public sealed record SheetGame(string Title, string Url, List<SheetTable> Tables, SheetUpdate? Newer = null);

/// <param name="Yours">the installed version it was compared with</param>
public sealed record SheetUpdate(string Version, string Yours, DateTime? Updated, string? Url);

/// <summary>
/// Finds an installed table on the Virtual Pinball Spreadsheet (vpsdb.json, a list of games with their files). For
/// looking things up only: unknown or malformed entries are skipped, only https links are kept, and a table that fits
/// several games equally well has none.
/// </summary>
public static class TableSpreadsheet
{
    public const string Database = "https://raw.githubusercontent.com/VirtualPinballSpreadsheet/vps-db/main/db/vpsdb.json";
    const string Site = "https://virtualpinballspreadsheet.github.io/tables?game=";

    /// <summary>The installed table's game; null when none fits, or several do. Throws <see cref="JsonException"/> when this is not the database.</summary>
    /// <param name="file">the table file's name: some authors give the version only there</param>
    public static SheetGame? Find(JsonDocument doc, string name, string? manufacturer, int? year, TableInfo installed, string? file = null)
    {
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("not a list of games");
        var names = new[] { name, installed.Name }.OfType<string>().Select(Core).Where(n => n.Length > 0).Distinct().ToList();
        var authors = Names(installed.Authors);
        var found = new List<(int Score, JsonElement Game, List<SheetTable> Tables)>();
        foreach (var g in doc.RootElement.EnumerateArray())
        {
            if (Text(g, "id") == null || Text(g, "name") is not { } title) continue;
            var core = Core(title);
            bool same = names.Contains(core), sameYear = year != null && Year(g) == year;
            if (!same && !sameYear) continue;
            var tables = Tables(g, authors);
            if (tables.Count == 0) continue;
            int shared = tables.Max(t => t.Shared);
            bool part = core.Length >= 3 && names.Any(n => n.Length >= 3 && (n.Contains(core) || core.Contains(n)));
            bool maker = manufacturer != null && Text(g, "manufacturer") is { } m && Norm(m) == Norm(manufacturer);
            if (same && shared == 0 && !maker && !sameYear && manufacturer != null && year != null) continue; // another game of that name
            // The same name; or else the same year, and part of the name or several of the same authors.
            if (!same && !(part && (maker || shared > 0)) && !(maker && shared >= 2)) continue;
            found.Add(((same ? 4 : part ? 2 : 0) + (sameYear ? 3 : 0) + (maker ? 2 : 0) + Math.Min(shared, 3), g, tables));
        }
        var best = found.OrderByDescending(f => f.Score).Take(2).ToList();
        if (best.Count == 0 || best.Count == 2 && best[0].Score == best[1].Score) return null;
        var (_, game, list) = best[0];
        var inName = VersionIn(Path.GetFileNameWithoutExtension(file));
        var sameVersion = list.Where(t => SameVersion(t.Version, installed.Version) || SameVersion(t.Version, inName)).OrderByDescending(t => t.Shared).ToList();
        if (sameVersion.Count > 0 && sameVersion[0].Shared > 0 && (sameVersion.Count == 1 || sameVersion[0].Shared > sameVersion[1].Shared))
            list[list.IndexOf(sameVersion[0])] = sameVersion[0] with { Installed = true };
        var by = string.Join(' ', new[] { Text(game, "manufacturer"), Year(game)?.ToString() }.OfType<string>());
        return new(by.Length > 0 ? $"{Text(game, "name")} ({by})" : Text(game, "name")!, Site + Uri.EscapeDataString(Text(game, "id")!),
            list.OrderByDescending(t => t.Installed).ThenByDescending(t => t.Shared).ThenByDescending(t => t.Updated).ToList(),
            Newer(list, authors, [VersionIn(installed.Version), inName]));
    }

    /// <summary>
    /// The highest version in the installed table's own line: the entries led by the same author, who is one of the
    /// installed table's. Others' mods of it have their own numbers and never count. Only plain version numbers are compared.
    /// </summary>
    static SheetUpdate? Newer(List<SheetTable> tables, List<string> authors, string?[] installed)
    {
        var yours = installed.Where(v => Number(v) != null).OrderByDescending(Number, ByVersion).FirstOrDefault();
        if (yours == null) return null;
        int Lead(SheetTable t) => t.Authors.Count == 0 ? -1 : authors.FindIndex(a => SameAuthor(a, Norm(t.Authors[0])));
        var line = tables.Find(t => t.Installed)
            ?? tables.Where(t => Lead(t) >= 0 && Number(t.Version) != null).OrderByDescending(t => t.Shared).ThenBy(Lead).FirstOrDefault();
        int lead = line == null ? -1 : Lead(line);
        if (lead < 0) return null;
        var top = tables.Where(t => Lead(t) == lead && Number(t.Version) != null).OrderByDescending(t => Number(t.Version), ByVersion).FirstOrDefault();
        return top != null && ByVersion.Compare(Number(top.Version), Number(yours)) > 0 ? new(top.Version!, yours, top.Updated, top.Url) : null;
    }

    /// <summary>
    /// Whether a table's script tells of this version in its change notes ("' v1.2 - Ann - new flippers"). Many authors write
    /// them and leave the version field as it was. "' 1.5 = louder" is about a setting, and does not count.
    /// </summary>
    public static bool InNotes(string script, string version) => System.Text.RegularExpressions.Regex.IsMatch(script,
        @"(?mi)^[ \t]*'['\s*\-]*(?:(?:version|ver|release|rev)\.?\s*:?\s*)?v?\.?\s*" + System.Text.RegularExpressions.Regex.Escape(version.Trim().TrimStart('v', 'V')) + @"(?![\w.]*\w)(?!\s*=)");

    /// <summary>"v1.2.3e" → 1, 2, 3 and "e"; null for anything that is not just a version.</summary>
    static (int[] Parts, string Letter)? Number(string? v)
    {
        var m = System.Text.RegularExpressions.Regex.Match(v?.Trim() ?? "", @"^[vV]*\s*(\d{1,6}(?:\.\d{1,6})*)([a-zA-Z]?)$");
        return m.Success ? (m.Groups[1].Value.Split('.').Select(int.Parse).ToArray(), m.Groups[2].Value.ToLowerInvariant()) : null;
    }

    /// <summary>A letter counts only between two versions that have one: "1.0f" is not newer than "1.0".</summary>
    static readonly Comparer<(int[] Parts, string Letter)?> ByVersion = Comparer<(int[] Parts, string Letter)?>.Create((x, y) =>
    {
        var (a, b) = (x!.Value, y!.Value);
        for (int i = 0; i < Math.Max(a.Parts.Length, b.Parts.Length); i++)
        {
            int c = (i < a.Parts.Length ? a.Parts[i] : 0).CompareTo(i < b.Parts.Length ? b.Parts[i] : 0);
            if (c != 0) return c;
        }
        return a.Letter.Length > 0 && b.Letter.Length > 0 ? string.CompareOrdinal(a.Letter, b.Letter) : 0;
    });

    /// <summary>A version as it stands, or the one inside a longer text ("VPW Mod v1.1", "TOTAN4k 1.5"); null when there is none.</summary>
    static string? VersionIn(string? text)
    {
        if (text == null || Number(text) != null) return text?.Trim().TrimStart('v', 'V').Trim();
        var m = System.Text.RegularExpressions.Regex.Match(System.Text.RegularExpressions.Regex.Replace(text, @"\([^)]*\)", " "), @"(?<![\d.])\d{1,6}(?:\.\d{1,6})+[a-zA-Z]?\b");
        return m.Success ? m.Value : null;
    }

    static List<SheetTable> Tables(JsonElement game, List<string> installedAuthors)
    {
        var list = new List<SheetTable>();
        foreach (var f in Items(game, "tableFiles"))
        {
            if (f.ValueKind != JsonValueKind.Object || Text(f, "tableFormat") is not (null or "VPX")) continue;
            var authors = Texts(f, "authors");
            DateTime? updated = f.TryGetProperty("updatedAt", out var u) && u.ValueKind == JsonValueKind.Number && u.TryGetInt64(out var ms) && ms is > 0 and < 4102444800000
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime : null;
            var url = Items(f, "urls").Select(x => Text(x, "url")).FirstOrDefault(IsWeb);
            var normal = authors.Select(Norm).ToList();
            list.Add(new(Text(f, "version"), authors, Texts(f, "features"), Text(f, "comment"), updated, url,
                installedAuthors.Count(a => normal.Any(n => SameAuthor(a, n))), false));
        }
        return list;
    }

    static bool IsWeb(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;

    static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } s ? s : null;

    static List<string> Texts(JsonElement e, string name) =>
        Items(e, name).Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(s => s.Length > 0).ToList();

    static int? Year(JsonElement g) => g.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number && y.TryGetInt32(out var n) ? n : null;

    static string Norm(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>The name without what stands in parentheses and a leading "The": "The Avengers (Pro)" → "avengers".</summary>
    static string Core(string s)
    {
        var n = System.Text.RegularExpressions.Regex.Replace(s, @"\([^)]*\)?", " ").Trim();
        return Norm(n.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? n[4..] : n);
    }

    /// <summary>"Cheese" and "Cheese3075" are one author; short names must be the same.</summary>
    static bool SameAuthor(string a, string b) => a == b || a.Length >= 5 && b.StartsWith(a) || b.Length >= 5 && a.StartsWith(b);

    static bool SameVersion(string? a, string? b) => a != null && b != null && Version(a) == Version(b);
    /// <summary>"v1.0", "1.0.0" and "1" are the same version.</summary>
    static string Version(string v) => System.Text.RegularExpressions.Regex.Replace(v.Trim().TrimStart('v', 'V').Trim().ToLowerInvariant(), @"(?<=^[\d.]*\d)(\.0+)+$", "");

    static List<string> Names(string? list) =>
        (list ?? "").Split([',', '&', '/', ';', '+'], StringSplitOptions.RemoveEmptyEntries).SelectMany(p => p.Split(" and "))
            .Select(Norm).Where(n => n.Length > 0).Distinct().ToList();
}
