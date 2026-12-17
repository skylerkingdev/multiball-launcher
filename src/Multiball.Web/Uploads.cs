using System.Security.Cryptography;
using System.Text.Json;
using Multiball.Core;

namespace Multiball.Web;

public sealed class UploadInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public long Received { get; set; }
    public DateTime Created { get; set; }
    public DateTime Updated { get; set; }
    /// <summary>uploading, verifying, ready, failed</summary>
    public string State { get; set; } = "uploading";
    public string? Sha256 { get; set; }
    public string? Error { get; set; }
    public string? Device { get; set; }
}

/// <summary>
/// Resumable uploads (R-REM-10): a file arrives in chunks of up to 16 MB, each checked against its SHA-256, written
/// at its offset (a chunk sent again after a drop simply overwrites from there), and the finished file is checked
/// against the whole-file SHA-256 before it can be used. Parts live in uploads\ next to the library, so moving them
/// into place is a rename. Unfinished uploads are dropped after 3 days.
/// </summary>
public sealed class Uploads
{
    public const int MaxChunk = 16 << 20;
    readonly string _dir;
    readonly object _gate = new();
    readonly Dictionary<string, SemaphoreSlim> _locks = new();

    public Uploads(string dir)
    {
        _dir = dir;
        Directory.CreateDirectory(dir);
        Cleanup(TimeSpan.FromDays(3));
    }

    string InfoPath(string id) => Path.Combine(_dir, id + ".json");
    public string DataPath(string id) => Path.Combine(_dir, id + ".part");

    static bool ValidId(string id) => id.Length == 24 && id.All(char.IsAsciiHexDigitLower);

    public UploadInfo Create(string name, long size, string? device)
    {
        name = Path.GetFileName(name.Replace('\\', '/').Split('/').Last());
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("The file needs a name.");
        if (size < 0) throw new InvalidOperationException("Bad size.");
        var info = new UploadInfo
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(),
            Name = Placement.SafeName(name), Size = size, Created = DateTime.UtcNow, Updated = DateTime.UtcNow, Device = device,
        };
        File.WriteAllBytes(DataPath(info.Id), Array.Empty<byte>());
        Save(info);
        return info;
    }

    public UploadInfo? Get(string id)
    {
        if (!ValidId(id) || !File.Exists(InfoPath(id))) return null;
        try { return JsonSerializer.Deserialize<UploadInfo>(File.ReadAllText(InfoPath(id)), Json.Options); }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }

    public List<UploadInfo> All() =>
        Directory.GetFiles(_dir, "*.json").Select(f => Get(Path.GetFileNameWithoutExtension(f))).OfType<UploadInfo>()
            .OrderBy(u => u.Created).ToList();

    SemaphoreSlim LockFor(string id) { lock (_gate) return _locks.TryGetValue(id, out var s) ? s : _locks[id] = new SemaphoreSlim(1, 1); }

    /// <summary>Writes one chunk at offset. Returns the bytes received so far.</summary>
    public async Task<long> WriteChunk(string id, long offset, Stream body, string? sha256, CancellationToken ct)
    {
        var gate = LockFor(id);
        await gate.WaitAsync(ct);
        try
        {
            var info = Get(id) ?? throw new KeyNotFoundException("No such upload.");
            if (info.State != "uploading") throw new InvalidOperationException($"This upload is {info.State}.");
            if (offset < 0 || offset > info.Received) throw new InvalidOperationException($"Expected a chunk at {info.Received}, got {offset}.");
            using var ms = new MemoryStream();
            var buffer = new byte[81920];
            int n;
            while ((n = await body.ReadAsync(buffer, ct)) > 0)
            {
                if (ms.Length + n > MaxChunk) throw new InvalidOperationException("Chunk too big.");
                ms.Write(buffer, 0, n);
            }
            if (offset + ms.Length > info.Size) throw new InvalidOperationException("More data than the file's size.");
            if (sha256 != null && !Convert.ToHexString(SHA256.HashData(ms.GetBuffer().AsSpan(0, (int)ms.Length))).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The chunk arrived damaged; send it again.");
            using (var fs = new FileStream(DataPath(id), FileMode.Open, FileAccess.Write, FileShare.Read))
            {
                fs.SetLength(offset); // a chunk sent again replaces what came after it
                fs.Position = offset;
                ms.Position = 0;
                await ms.CopyToAsync(fs, ct);
                await fs.FlushAsync(ct);
            }
            info.Received = offset + ms.Length;
            info.Updated = DateTime.UtcNow;
            Save(info);
            return info.Received;
        }
        finally { gate.Release(); }
    }

    /// <summary>Checks the whole file against its SHA-256 (off the request thread for big files).</summary>
    public async Task<UploadInfo> Complete(string id, string sha256)
    {
        var gate = LockFor(id);
        await gate.WaitAsync();
        try
        {
            var info = Get(id) ?? throw new KeyNotFoundException("No such upload.");
            if (info.State == "ready") return info;
            if (info.Received != info.Size) throw new InvalidOperationException($"Only {info.Received} of {info.Size} bytes arrived.");
            info.State = "verifying";
            Save(info);
            string actual = await Task.Run(() =>
            {
                using var fs = new FileStream(DataPath(id), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
                return Convert.ToHexString(SHA256.HashData(fs));
            });
            if (!actual.Equals(sha256, StringComparison.OrdinalIgnoreCase))
            {
                info.State = "failed";
                info.Error = "The file arrived damaged (its checksum does not match). Upload it again.";
                File.Delete(DataPath(id));
                Save(info);
                Log.Warn($"upload {info.Name}: checksum mismatch");
                return info;
            }
            info.State = "ready";
            info.Sha256 = actual.ToLowerInvariant();
            Save(info);
            Log.Info($"upload {info.Name} ({info.Size / 1024} KB) received and verified");
            return info;
        }
        finally { gate.Release(); }
    }

    public void Delete(string id)
    {
        if (!ValidId(id)) return;
        try { File.Delete(DataPath(id)); } catch (IOException) { }
        try { File.Delete(InfoPath(id)); } catch (IOException) { }
        try { File.Delete(InfoPath(id) + ".bak"); } catch (IOException) { } // AtomicFile's previous copy
        try { if (Directory.Exists(DataPath(id) + ".x")) Directory.Delete(DataPath(id) + ".x", true); } catch (IOException) { }
    }

    void Save(UploadInfo info) => AtomicFile.WriteAllText(InfoPath(info.Id), JsonSerializer.Serialize(info, Json.Options));

    void Cleanup(TimeSpan age)
    {
        foreach (var u in All().Where(u => DateTime.UtcNow - u.Updated > age))
        {
            Log.Info($"dropping the old upload {u.Name}");
            Delete(u.Id);
        }
        foreach (var f in Directory.GetFiles(_dir, "*.json.bak"))
            if (!File.Exists(f[..^4])) try { File.Delete(f); } catch (IOException) { }
    }
}
