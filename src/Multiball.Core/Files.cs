using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Multiball.Core;

public static class AtomicFile
{
    /// <summary>
    /// Writes to a temp file next to the target, flushes it to disk, then replaces the target, keeping the previous
    /// version as .bak. A crash at any point leaves either the old or the new file, never half of one.
    /// </summary>
    public static void WriteAllText(string path, string content)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var bytes = new UTF8Encoding(false).GetBytes(content);
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
                else File.Move(tmp, path);
                return;
            }
            catch (IOException) when (attempt < 20) { Thread.Sleep(50); } // a reader holds the file: retry briefly
        }
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }, // enums as names: readable and stable when reordered
    };
}

/// <summary>
/// Loads and saves a JSON document with a schema version. Migrations upgrade older files step by step; a file from
/// a newer version (after a rollback) or a corrupt file is set aside, never overwritten, and an empty or backup
/// document is used instead.
/// </summary>
public sealed class JsonStore<T> where T : class, new()
{
    readonly string _path;
    readonly int _current;
    readonly Dictionary<int, Func<JsonDocument, string>> _migrations;

    public string Path => _path;
    public List<string> Problems { get; } = new();

    public JsonStore(string path, int currentVersion, Dictionary<int, Func<JsonDocument, string>>? migrations = null)
    {
        _path = path; _current = currentVersion; _migrations = migrations ?? new();
    }

    public T Load()
    {
        if (!File.Exists(_path)) return new T();
        var loaded = TryLoad(_path, out var why);
        if (loaded != null) return loaded;
        var aside = $"{_path}.{(why == "newer" ? "newer" : "bad")}-{DateTime.Now:yyyyMMdd-HHmmss}";
        File.Copy(_path, aside, overwrite: true);
        Problems.Add($"{System.IO.Path.GetFileName(_path)} could not be used ({why}); kept as {System.IO.Path.GetFileName(aside)}");
        var bak = _path + ".bak";
        if (File.Exists(bak) && TryLoad(bak, out _) is { } fromBak)
        {
            Problems.Add($"restored {System.IO.Path.GetFileName(_path)} from its last good copy");
            return fromBak;
        }
        return new T();
    }

    T? TryLoad(string path, out string why)
    {
        why = "";
        try
        {
            var text = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            int v = doc.RootElement.TryGetProperty("schemaVersion", out var sv) && sv.TryGetInt32(out var n) ? n : 1;
            if (v > _current) { why = "newer"; return null; }
            while (v < _current)
            {
                if (!_migrations.TryGetValue(v, out var migrate)) { why = $"no migration from version {v}"; return null; }
                using var d = JsonDocument.Parse(text);
                text = migrate(d);
                v++;
            }
            var result = JsonSerializer.Deserialize<T>(text, Json.Options);
            if (result == null) { why = "empty"; return null; }
            return result;
        }
        catch (Exception e) { why = e.GetType().Name + ": " + e.Message; return null; }
    }

    public void Save(T data) => AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(data, Json.Options));
}

public static class Folders
{
    /// <summary>
    /// Deletes a folder of Multiball's own with all that is in it, read-only files too (Windows refuses those
    /// otherwise, and what is left stays for good). A link to another folder inside it is removed as a link: what it
    /// points at is not touched.
    /// </summary>
    public static void Delete(string dir)
    {
        var info = new DirectoryInfo(dir);
        if (!info.Exists) return;
        Clear(info);
        info.Delete(recursive: true);
    }

    static void Clear(DirectoryInfo dir)
    {
        if ((dir.Attributes & FileAttributes.ReadOnly) != 0) dir.Attributes &= ~FileAttributes.ReadOnly;
        if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) return;
        foreach (var f in dir.EnumerateFiles())
            if (f.IsReadOnly) f.IsReadOnly = false;
        foreach (var d in dir.EnumerateDirectories()) Clear(d);
    }
}
