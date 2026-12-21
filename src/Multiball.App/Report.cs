using System.IO.Compression;
using System.Text;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.App;

/// <summary>
/// One-file report: recent logs, settings, library, stats, health, crash records and versions of Windows,
/// GPU drivers and Multiball. Multiball keeps no passwords or tokens in these files, but they hold personal details:
/// in the zip the user's profile folder becomes %USERPROFILE%, network addresses become &lt;ip&gt; and the names of
/// paired devices and of the PC become &lt;device&gt; and &lt;pc&gt; (see <see cref="Redactor"/>). Table names, folders
/// outside the profile and settings stay. Written to the data folder's reports\ (the newest few are kept) and copied to the desktop.
/// </summary>
static class Report
{
    /// <summary>Where a report is sent: the project's issue form, which takes the zip as an attachment.</summary>
    public const string SendTo = "github.com/skylerkingdev/multiball-launcher/issues";

    /// <summary>How many reports stay in reports\; older ones go when a new one is written.</summary>
    const int Kept = 5;

    /// <param name="desktopCopy">also put it on the desktop, where the owner finds it (not for one a browser downloads)</param>
    public static string Write(DataFolder f, bool desktopCopy = true)
    {
        var dir = Path.Combine(f.Root, "reports");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "multiball-report-*.zip").OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).Skip(Kept - 1))
            try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var zipPath = Path.Combine(dir, $"multiball-report-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        var redactor = new Redactor(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DeviceNames(f), Environment.MachineName);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            // The newest files of the app and the supervisor, rolled-over parts of a busy day included.
            foreach (var log in Log.Newest(f.Logs, 6))
                Add(zip, log, "logs/" + Path.GetFileName(log), redactor);
            foreach (var name in new[] { "settings.json", "library.json", "stats.json", "health.json", "crashes.txt" })
                Add(zip, Path.Combine(f.Root, name), name, redactor);
            Add(zip, Path.Combine(UpdateState.Folder(f), "state.json"), "updates/state.json", redactor);
            var e = zip.CreateEntry("system.txt");
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(redactor.Redact(SystemText(f)));
        }
        if (!desktopCopy) { Log.Info($"report written: {zipPath}"); return zipPath; }
        try
        {
            var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.GetFileName(zipPath));
            File.Copy(zipPath, desktop, overwrite: true);
            Log.Info($"report written: {zipPath} (copy on the desktop)");
        }
        catch (Exception ex) { Log.Info($"report written: {zipPath} (no desktop copy: {ex.Message})"); }
        return zipPath;
    }

    static void Add(ZipArchive zip, string path, string name, Redactor redactor)
    {
        if (!File.Exists(path)) return;
        try
        {
            // Logs are open for writing: read them shared instead of ZipFile's exclusive read.
            string text;
            using (var src = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8))
                text = src.ReadToEnd();
            using var dst = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            dst.Write(redactor.Redact(text));
        }
        catch (IOException) { }
    }

    /// <summary>The names of paired devices (devices.json), to take out of the logs.</summary>
    static List<string> DeviceNames(DataFolder f)
    {
        var names = new List<string>();
        try
        {
            var path = Path.Combine(f.Root, "devices.json");
            if (!File.Exists(path)) return names;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            foreach (var root in doc.RootElement.EnumerateObject().Where(p => p.Name.Equals("devices", StringComparison.OrdinalIgnoreCase)))
                foreach (var d in root.Value.EnumerateArray())
                    foreach (var p in d.EnumerateObject().Where(p => p.Name.Equals("name", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == System.Text.Json.JsonValueKind.String))
                        names.Add(p.Value.GetString()!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { }
        return names;
    }

    public static string SystemText(DataFolder f)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Multiball Launcher {typeof(Report).Assembly.GetName().Version} ({AppContext.BaseDirectory})");
        sb.AppendLine($"Data {f.Root}");
        sb.AppendLine($"Windows {SystemInfo.WindowsVersion()}");
        sb.AppendLine($".NET {Environment.Version}, {(Environment.Is64BitProcess ? "64" : "32")}-bit");
        foreach (var g in SystemInfo.GpuDrivers()) sb.AppendLine($"GPU {g}");
        foreach (var d in Displays.Current()) sb.AppendLine($"Display {d} ({d.GdiName})");
        sb.AppendLine($"Auto-logon {(SystemInfo.AutoLogonEnabled(f.Root) ? "on" : "off")}, starts at sign-in {(File.Exists(Commands.StartupShortcut) ? "yes" : "no")}");
        sb.AppendLine($"Installed {AppFolder.Active(Commands.AppDir(f)) ?? "no"}");
        return sb.ToString();
    }
}
