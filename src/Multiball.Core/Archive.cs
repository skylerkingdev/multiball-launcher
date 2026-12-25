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
            if (entry.Files.Count == 0) { try { Multiball.Core.Folders.Delete(dir); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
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

    const string Replaced = "replaced when restoring ";

    /// <summary>
    /// Puts an entry's files back; whatever is at those places now is archived first, and so are the files in
    /// <paramref name="leaving"/>. Returns the entry.
    /// </summary>
    public ArchiveEntry Restore(string id, IEnumerable<string>? leaving = null)
    {
        var entry = Get(id) ?? throw new InvalidOperationException("No such archive entry.");
        var dir = Path.Combine(Root, entry.Id);
        // Only the files the entry still holds: after a restore that stopped half way, the others are back already and
        // must not be archived as if they were the old ones.
        var held = entry.Files.Where(f => File.Exists(Path.Combine(dir, f.Stored))).ToList();
        Stash(held.Select(f => f.Original).Concat(leaving ?? []),
            entry.Reason.StartsWith(Replaced, StringComparison.Ordinal) ? entry.Reason : Replaced + entry.Reason);
        var restored = new List<string>();
        foreach (var f in held)
        {
            var src = Path.Combine(dir, f.Stored);
            Placement.MoveInto(src, f.Original);
            restored.Add(f.Original);
        }
        Multiball.Core.Folders.Delete(dir);
        Log.Info($"restored {restored.Count} file(s) from the archive ({entry.Reason})");
        return entry;
    }

    /// <summary>Deletes an entry for good (the user emptied it).</summary>
    public void Delete(string id)
    {
        if (id.Contains('/') || id.Contains('\\') || id.Contains("..")) throw new InvalidOperationException("Bad id.");
        var dir = Path.Combine(Root, id);
        if (Directory.Exists(dir)) { Multiball.Core.Folders.Delete(dir); Log.Info($"archive entry {id} deleted for good"); }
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
