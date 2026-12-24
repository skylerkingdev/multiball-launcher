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
public sealed record SheetGame(string Title, string Url, List<SheetTable> Tables);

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
    public static SheetGame? Find(Stream database, string name, string? manufacturer, int? year, TableInfo installed)
    {
        using var doc = JsonDocument.Parse(database);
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
        var sameVersion = list.Where(t => SameVersion(t.Version, installed.Version)).OrderByDescending(t => t.Shared).ToList();
        if (sameVersion.Count > 0 && sameVersion[0].Shared > 0 && (sameVersion.Count == 1 || sameVersion[0].Shared > sameVersion[1].Shared))
            list[list.IndexOf(sameVersion[0])] = sameVersion[0] with { Installed = true };
        var by = string.Join(' ', new[] { Text(game, "manufacturer"), Year(game)?.ToString() }.OfType<string>());
        return new(by.Length > 0 ? $"{Text(game, "name")} ({by})" : Text(game, "name")!, Site + Uri.EscapeDataString(Text(game, "id")!),
            list.OrderByDescending(t => t.Installed).ThenByDescending(t => t.Shared).ThenByDescending(t => t.Updated).ToList());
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
