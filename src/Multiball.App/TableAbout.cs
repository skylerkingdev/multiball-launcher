using System.Net.Http.Headers;
using System.Text.Json;
using Multiball.Core;
using Multiball.Platform;
using Multiball.Web;

namespace Multiball.App;

/// <summary>
/// "About this table" in the companion: what the installed .vpx says it is, and the tables of its game on the
/// Virtual Pinball Spreadsheet when it is found there; nothing depends on the spreadsheet. The spreadsheet is downloaded only when somebody looks, at most once a day; without
/// the internet the last copy is used.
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
            var copy = Path.Combine(root, "spreadsheet", "vpsdb.json");
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(copy) > TimeSpan.FromDays(1) && DateTime.UtcNow > _tryAgain) await Download(copy); // no copy: a date in 1601
            if (!File.Exists(copy)) return new(installed, null);
            return await Task.Run(() =>
            {
                using var s = File.OpenRead(copy);
                return new TableAboutDto(installed, TableSpreadsheet.Find(s, g.Name, g.Manufacturer, g.Year, installed));
            });
        }
        catch (Exception e) // whatever is wrong with the spreadsheet, the file's own details are shown
        {
            Log.Warn($"spreadsheet: {e.Message}");
            return new(installed, null);
        }
        finally { One.Release(); }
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
