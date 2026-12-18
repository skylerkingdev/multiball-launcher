using System.Text.Json;

namespace Multiball.Core;

public sealed class ArchivedFile
{
    public string Original { get; set; } = "";
    /// <summary>Path inside the entry folder.</summary>
    public string Stored { get; set; } = "";
    public long Size { get; set; }
}

public sealed class ArchiveEntry
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public string Reason { get; set; } = "";
    public List<ArchivedFile> Files { get; set; } = new();
    /// <summary>The library record of a removed game (JSON), so putting it back restores its name, values and files.</summary>
    public string? Game { get; set; }
    public long Size => Files.Sum(f => f.Size);
}

/// <summary>
/// Nothing is overwritten or deleted outright: replaced and removed files are moved into a dated entry
/// under archive\ with a manifest of where they came from, can be put back, and are only deleted when the user
/// empties the archive.
/// </summary>
public sealed class FileArchive
{
    public string Root { get; }
    public FileArchive(string root) { Root = root; }

    /// <summary>Moves the files that exist (and folders, with their contents) into a new entry. Null when nothing existed.</summary>
    public ArchiveEntry? Stash(IEnumerable<string> paths, string reason, string? game = null)
    {
        var existing = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (existing.Count == 0) return null;
        var entry = new ArchiveEntry { Id = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}", At = DateTime.Now, Reason = reason, Game = game };
        var dir = Path.Combine(Root, entry.Id);
        Directory.CreateDirectory(dir);
        // The manifest is written before the first move and after each one, so an entry cut short (a file in use, a
        // full drive) lists exactly the files it holds and can be put back.
        SaveManifest(entry);
        int n = 0;
        try
        {
            foreach (var path in existing)
            {
                var files = Directory.Exists(path) ? Directory.GetFiles(path, "*", SearchOption.AllDirectories) : new[] { path };
                foreach (var f in files)
                {
                    var stored = Path.Combine($"{n++}", Path.GetFileName(f));
                    var target = Path.Combine(dir, stored);
                    var size = new FileInfo(f).Length;
                    Placement.MoveInto(f, target);
                    entry.Files.Add(new ArchivedFile { Original = f, Stored = stored, Size = size });
                    SaveManifest(entry);
                }
                if (Directory.Exists(path)) TryDeleteEmpty(path);
            }
        }
        catch (Exception e)
        {
            Log.Warn($"archiving ({reason}) stopped after {entry.Files.Count} file(s): {e.Message}");
            if (entry.Files.Count == 0) { try { Directory.Delete(dir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
            throw;
        }
        Log.Info($"archived {entry.Files.Count} file(s) ({reason}) to {dir}");
        return entry;
    }

    public List<ArchiveEntry> Entries()
    {
        if (!Directory.Exists(Root)) return new();
        var list = new List<ArchiveEntry>();
        foreach (var d in Directory.GetDirectories(Root))
        {
            try
            {
                var m = Path.Combine(d, "manifest.json");
                if (File.Exists(m) && JsonSerializer.Deserialize<ArchiveEntry>(File.ReadAllText(m), Json.Options) is { } e) list.Add(e);
            }
            catch (Exception ex) when (ex is JsonException or IOException) { }
        }
        return list.OrderByDescending(e => e.At).ToList();
    }

    public ArchiveEntry? Get(string id) => Entries().FirstOrDefault(e => e.Id == id);

    /// <summary>Puts an entry's files back; whatever is at those places now is archived first. Returns the paths restored.</summary>
    public ArchiveEntry Restore(string id)
    {
        var entry = Get(id) ?? throw new InvalidOperationException("No such archive entry.");
        var dir = Path.Combine(Root, entry.Id);
        Stash(entry.Files.Select(f => f.Original), $"replaced when restoring {entry.Reason}");
        var restored = new List<string>();
        foreach (var f in entry.Files)
        {
            var src = Path.Combine(dir, f.Stored);
            if (!File.Exists(src)) continue;
            Placement.MoveInto(src, f.Original);
            restored.Add(f.Original);
        }
        Directory.Delete(dir, recursive: true);
        Log.Info($"restored {restored.Count} file(s) from the archive ({entry.Reason})");
        return entry;
    }

    /// <summary>Deletes an entry for good (the user emptied it).</summary>
    public void Delete(string id)
    {
        if (id.Contains('/') || id.Contains('\\') || id.Contains("..")) throw new InvalidOperationException("Bad id.");
        var dir = Path.Combine(Root, id);
        if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); Log.Info($"archive entry {id} deleted for good"); }
    }

    /// <summary>The stored copy of an archived file, for download.</summary>
    public string? StoredPath(string id, string stored)
    {
        var e = Get(id);
        var f = e?.Files.FirstOrDefault(x => x.Stored == stored);
        return f == null ? null : Path.Combine(Root, id, f.Stored);
    }

    void SaveManifest(ArchiveEntry e) =>
        AtomicFile.WriteAllText(Path.Combine(Root, e.Id, "manifest.json"), JsonSerializer.Serialize(e, Json.Options));

    static void TryDeleteEmpty(string dir)
    {
        try
        {
            foreach (var d in Directory.GetDirectories(dir)) TryDeleteEmpty(d);
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
