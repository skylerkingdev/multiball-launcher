using System.IO.Compression;
using System.Text;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.App;

/// <summary>
/// One-file report (R-DIAG-2): recent logs, settings, library, stats, health, crash records and versions of Windows,
/// GPU drivers and Multiball. No secrets are kept by Multiball, so nothing needs removing. Written to the data
/// folder's reports\ and copied to the desktop.
/// </summary>
static class Report
{
    public static string Write(DataFolder f)
    {
        var dir = Path.Combine(f.Root, "reports");
        Directory.CreateDirectory(dir);
        var zipPath = Path.Combine(dir, $"multiball-report-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            if (Directory.Exists(f.Logs))
                foreach (var log in new DirectoryInfo(f.Logs).GetFiles("*.log").OrderByDescending(x => x.LastWriteTime).Take(4))
                    Add(zip, log.FullName, "logs/" + log.Name);
            foreach (var name in new[] { "settings.json", "library.json", "stats.json", "health.json", "crashes.txt" })
                Add(zip, Path.Combine(f.Root, name), name);
            var e = zip.CreateEntry("system.txt");
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(SystemText(f));
        }
        try
        {
            var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.GetFileName(zipPath));
            File.Copy(zipPath, desktop, overwrite: true);
            Log.Info($"report written: {zipPath} (copy on the desktop)");
        }
        catch (Exception ex) { Log.Info($"report written: {zipPath} (no desktop copy: {ex.Message})"); }
        return zipPath;
    }

    static void Add(ZipArchive zip, string path, string name)
    {
        if (!File.Exists(path)) return;
        try
        {
            // Logs are open for writing: read them shared instead of ZipFile's exclusive read.
            using var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var dst = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            src.CopyTo(dst);
        }
        catch (IOException) { }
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
        sb.AppendLine($"Auto-logon {(SystemInfo.AutoLogonEnabled() ? "on" : "off")}, starts at sign-in {(File.Exists(Commands.StartupShortcut) ? "yes" : "no")}");
        sb.AppendLine($"Installed {Commands.ResolveJunction(Commands.CurrentDir(f)) ?? "no"}");
        return sb.ToString();
    }
}
