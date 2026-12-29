using System.Net.Http.Headers;
using System.Text.Json;
using Multiball.Core;
using Multiball.Platform;
using Multiball.Web;

namespace Multiball.App;

/// <summary>
/// "About this table" in the companion: what the installed .vpx says it is, and the tables of its game on the
/// Virtual Pinball Spreadsheet when it is found there; nothing depends on the spreadsheet. The spreadsheet is downloaded only when somebody looks, at most once a day; without
/// the internet the last copy is used. Which tables it may list a newer version of is worked out when the companion's
/// tables are looked at; it is only ever shown there, and nothing is downloaded or changed.
/// </summary>
static class TableAbout
{
    static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 64 << 20 };
    static readonly SemaphoreSlim One = new(1);
    static DateTime _tryAgain; // after a failed download: not again for every table that is opened

    public static async Task<TableAboutDto?> Get(string root, Task<Game?> asked)
    {
        if (await asked is not { File: { } path } g || !path.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
        var installed = await Task.Run(() => VpxFile.Read(path));
        await One.WaitAsync();
        try
        {
            if (await Copy(root) is not { } copy) return new(installed, null);
            return await Task.Run(() =>
            {
                using var sheet = Open(copy);
                var found = Find(sheet, g, path, installed);
                return new TableAboutDto(installed, found, found?.Newer is { } n && ReadHave(root).GetValueOrDefault(g.Id) == n.Version);
            });
        }
        catch (Exception e) // whatever is wrong with the spreadsheet, the file's own details are shown
        {
            Log.Warn($"spreadsheet: {e.Message}");
            return new(installed, null);
        }
        finally { One.Release(); }
    }

    // What each table file came to, for as long as neither it nor the spreadsheet changes.
    static readonly Dictionary<string, (DateTime File, DateTime Sheet, SheetUpdate? Newer)> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The tables with a version on the spreadsheet that may be newer, and that the user does not have already.</summary>
    public static async Task<List<NewerDto>> Newer(string root, Task<List<Game>> asked)
    {
        var games = (await asked).Where(g => g.File?.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase) == true).ToList();
        if (games.Count == 0) return []; // no Visual Pinball here: the spreadsheet is not even downloaded
        await One.WaitAsync();
        try
        {
            if (await Copy(root) is not { } copy) return [];
            return await Task.Run(() =>
            {
                var sheetDate = File.GetLastWriteTimeUtc(copy);
                JsonDocument? sheet = null;
                try
                {
                    var have = ReadHave(root);
                    var list = new List<NewerDto>();
                    foreach (var g in games)
                    {
                        var path = g.File!;
                        if (!File.Exists(path)) continue;
                        var date = File.GetLastWriteTimeUtc(path);
                        if (!Known.TryGetValue(path, out var k) || k.File != date || k.Sheet != sheetDate)
                            Known[path] = k = (date, sheetDate, Find(sheet ??= Open(copy), g, path, VpxFile.Read(path))?.Newer);
                        if (k.Newer is { } n && have.GetValueOrDefault(g.Id) != n.Version) list.Add(new(g.Id, n.Version, n.Yours));
                    }
                    return list;
                }
                finally { sheet?.Dispose(); }
            });
        }
        catch (Exception e)
        {
            Log.Warn($"spreadsheet: {e.Message}");
            return [];
        }
        finally { One.Release(); }
    }

    static SheetGame? Find(JsonDocument sheet, Game g, string path, TableInfo installed)
    {
        var found = TableSpreadsheet.Find(sheet, g.Name, g.Manufacturer, g.Year, installed, path);
        return found?.Newer is { } n && TableSpreadsheet.InNotes(VpxFile.Script(path), n.Version) ? found with { Newer = null } : found;
    }

    /// <summary>Remembers that the user has this version of the table (null: forgets it).</summary>
    public static async Task<string?> Have(string root, string gameId, string? version)
    {
        await One.WaitAsync();
        try
        {
            var have = ReadHave(root);
            if (string.IsNullOrWhiteSpace(version)) have.Remove(gameId); else have[gameId] = version;
            Directory.CreateDirectory(Path.Combine(root, "spreadsheet"));
            AtomicFile.WriteAllText(HavePath(root), JsonSerializer.Serialize(have));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"This could not be saved: {e.Message}"; }
        finally { One.Release(); }
    }

    static string HavePath(string root) => Path.Combine(root, "spreadsheet", "have.json");

    static Dictionary<string, string> ReadHave(string root)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(HavePath(root))) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); } // none yet
    }

    static JsonDocument Open(string copy)
    {
        using var s = File.OpenRead(copy);
        return JsonDocument.Parse(s);
    }

    /// <summary>The copy of the spreadsheet, at most a day old when the internet is there; null when there is none.</summary>
    static async Task<string?> Copy(string root)
    {
        var copy = Path.Combine(root, "spreadsheet", "vpsdb.json");
        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(copy) > TimeSpan.FromDays(1) && DateTime.UtcNow > _tryAgain) await Download(copy); // no copy: a date in 1601
        return File.Exists(copy) ? copy : null;
    }

    static async Task Download(string copy)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, TableSpreadsheet.Database);
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("multiball-launcher", Updater.Current.ToString(3)));
            using var resp = await Http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            using (var doc = JsonDocument.Parse(bytes)) // never replace a good copy with something else
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() < 1000) throw new JsonException("not the spreadsheet");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            await File.WriteAllBytesAsync(copy + ".new", bytes);
            File.Move(copy + ".new", copy, overwrite: true);
        }
        catch (Exception e) // the last copy, or none, is used
        {
            _tryAgain = DateTime.UtcNow.AddMinutes(10);
            Log.Warn($"spreadsheet not downloaded: {e.Message}");
        }
    }
}
