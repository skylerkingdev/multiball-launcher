using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Multiball.Core;

/// <summary>
/// Describes one release (multiball-release.json, published next to multiball-&lt;version&gt;.zip). Signed with the
/// project's release key (the PinBot way), so a cabinet installs only builds that key signed: whoever controls the
/// download site or the network can withhold updates but cannot push one.
/// </summary>
/// <param name="Version">"0.9.1"; never installed unless newer than what runs</param>
/// <param name="File">the zip's file name next to the manifest</param>
/// <param name="Size">the zip's size in bytes</param>
/// <param name="Sha256">hex SHA-256 of the zip</param>
/// <param name="Notes">what changed, for people (not signed)</param>
/// <param name="Signature">base64 ECDSA P-256 / SHA-256 signature over <see cref="UpdateSigning.Payload"/></param>
public sealed record ReleaseManifest(string Version, string File, long Size, string Sha256, IReadOnlyList<string> Notes, string Signature);

public static class UpdateSigning
{
    /// <summary>
    /// The release key's public half (base64 SPKI), also in keys/update-signing.pub. A build trusts only releases signed
    /// by its private half. Losing that private key means every cabinet needs one manual install of a build with a new key.
    /// </summary>
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEL5RD4oVxrsnYI/phmPOFF+m94PTcB2EZ9HRf5XMh99oceh4tU/PFXfV6BF4PPHxNqO2SA0A2kfOgxkcTTgsQow==";

    /// <summary>What is signed: the version and the exact bytes of the zip.</summary>
    public static byte[] Payload(string version, long size, string sha256) =>
        Encoding.UTF8.GetBytes($"multiball-release|{version}|{size}|{sha256.ToLowerInvariant()}");

    public static ReleaseManifest Sign(string privateKeyPem, string version, string file, long size, string sha256, IReadOnlyList<string> notes)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        var signature = key.SignData(Payload(version, size, sha256), HashAlgorithmName.SHA256);
        return new ReleaseManifest(version, file, size, sha256.ToLowerInvariant(), notes, Convert.ToBase64String(signature));
    }

    /// <summary>True when the manifest was signed by the private key matching <paramref name="publicKeyBase64"/>.</summary>
    public static bool Verify(ReleaseManifest m, string publicKeyBase64 = PublicKey)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return key.VerifyData(Payload(m.Version, m.Size, m.Sha256), Convert.FromBase64String(m.Signature), HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException) { return false; }
    }

    /// <summary>True when the file is exactly the zip the manifest describes.</summary>
    public static bool Matches(ReleaseManifest m, string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != m.Size) return false;
        using var s = info.OpenRead();
        return Convert.ToHexString(SHA256.HashData(s)).Equals(m.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    public static string Sha256Of(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    public static string PublicKeyOf(string privateKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        return Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    /// <summary>A new key pair: (private key PEM, public key base64 SPKI).</summary>
    public static (string PrivatePem, string PublicBase64) NewKey()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key.ExportPkcs8PrivateKeyPem(), Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }
}

/// <summary>A published release as a feed lists it: its version, when it was published, and where its manifest is.</summary>
public sealed record PublishedRelease(Version Version, DateTime PublishedUtc, string ManifestUrl, string ZipUrl);

/// <summary>
/// Which release to install. "early" takes a release as soon as it is published; "stable" (the default) only once it
/// has been out for the delay (48 h), so a release pulled within that time never reaches it. Never older or equal to
/// what runs, never one this cabinet refused before (it failed to start here).
/// </summary>
public static class UpdateRing
{
    public static readonly TimeSpan StableDelay = TimeSpan.FromHours(48);

    public static PublishedRelease? Choose(IEnumerable<PublishedRelease> releases, bool early, DateTime nowUtc, Version current, IEnumerable<string> refused)
    {
        var skip = refused.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = releases.Where(r => r.Version > current && !skip.Contains(r.Version.ToString(3)))
            .OrderByDescending(r => r.Version).ToList();
        return early ? candidates.FirstOrDefault() : candidates.FirstOrDefault(r => nowUtc - r.PublishedUtc >= StableDelay);
    }

    /// <summary>"v0.9.1" → 0.9.1; anything else is not a Multiball release tag.</summary>
    public static Version? VersionOfTag(string? tag) =>
        tag is ['v', .. var rest] && System.Version.TryParse(rest, out var v) && rest.Count(c => c == '.') == 2 ? v : null;

    /// <summary>
    /// The list of releases; when it does not answer (GitHub allows only so many questions an hour from one address),
    /// the newest release from its own signed description instead.
    /// </summary>
    public static async Task<List<PublishedRelease>> ListOrNewest(Func<Task<List<PublishedRelease>>> list, Func<Task<List<PublishedRelease>>> newest, Action<string>? say = null)
    {
        try { return await list(); }
        catch (HttpRequestException e)
        {
            say?.Invoke($"the list of releases did not answer ({e.Message}); asking for the newest release itself");
            return await newest();
        }
    }

    /// <summary>
    /// The newest release, from its manifest as "releases/latest/download" gives it. Published when that file was
    /// last changed; without that time it counts as published now, so the stable ring waits for it.
    /// </summary>
    /// <param name="downloads">the address releases are under, e.g. https://github.com/owner/repo/releases</param>
    public static List<PublishedRelease> Newest(string manifestJson, DateTime? lastModifiedUtc, DateTime nowUtc, string downloads)
    {
        ReleaseManifest? manifest;
        try { manifest = System.Text.Json.JsonSerializer.Deserialize<ReleaseManifest>(manifestJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)); }
        catch (System.Text.Json.JsonException) { return new(); }
        if (VersionOfTag("v" + manifest?.Version) is not { } v) return new();
        var at = v.ToString(3);
        return new() { new(v, lastModifiedUtc ?? nowUtc, $"{downloads}/download/v{at}/multiball-release.json", $"{downloads}/download/v{at}/multiball-{at}.zip") };
    }

    public static readonly TimeSpan Overdue = TimeSpan.FromDays(30);

    /// <summary>
    /// When a check for updates last worked, if that is too long ago to be chance. Only once a check has been tried
    /// since the start: a PC that was switched off for a month has not failed at anything yet.
    /// </summary>
    public static DateTime? OverdueSince(DateTime? lastCheckUtc, bool triedSinceStart, DateTime nowUtc) =>
        triedSinceStart && lastCheckUtc is { } at && nowUtc - at > Overdue ? at : null;
}

/// <summary>
/// What the updater remembers (updates\state.json in the data folder), shared by the app and the supervisor:
/// the install waiting to prove itself, and the versions that failed here and are never tried again.
/// </summary>
public sealed class UpdateState
{
    /// <summary>A version just installed by an update, not yet healthy (the wheel drawn and the companion up).</summary>
    public PendingUpdate? Pending { get; set; }
    public List<string> Refused { get; set; } = new();
    /// <summary>The last rollback, for the companion to show.</summary>
    public string? LastProblem { get; set; }
    public DateTime? LastCheckUtc { get; set; }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string Folder(DataFolder f) => Path.Combine(f.Root, "updates");
    static string FileOf(DataFolder f) => Path.Combine(Folder(f), "state.json");

    public static UpdateState Load(DataFolder f)
    {
        try
        {
            var p = FileOf(f);
            if (File.Exists(p)) return JsonSerializer.Deserialize<UpdateState>(File.ReadAllText(p), Json) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Warn($"update state unreadable: {e.Message}"); }
        return new();
    }

    public void Save(DataFolder f)
    {
        Directory.CreateDirectory(Folder(f));
        var p = FileOf(f);
        File.WriteAllText(p + ".tmp", JsonSerializer.Serialize(this, Json));
        File.Move(p + ".tmp", p, overwrite: true);
    }
}

/// <summary>
/// The data files as they were before an update switched versions (updates\data-snapshot). A new version may write
/// them in a newer schema; if it is rolled back, the version before would set those aside and start empty, so the
/// supervisor puts these copies back. One snapshot is kept: each update replaces it.
/// </summary>
public static class DataSnapshot
{
    public static readonly string[] Names = { "settings.json", "library.json", "stats.json", "devices.json" };
    const string ForFile = "for-version.txt";

    public static string Dir(DataFolder f) => Path.Combine(UpdateState.Folder(f), "data-snapshot");

    /// <summary>Copies the data files, for a rollback from <paramref name="forVersion"/>. Throws when it cannot.</summary>
    public static void Take(DataFolder f, string forVersion)
    {
        var dir = Dir(f);
        var temp = dir + ".new";
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        foreach (var name in Names)
        {
            var src = Path.Combine(f.Root, name);
            if (File.Exists(src)) File.Copy(src, Path.Combine(temp, name));
        }
        File.WriteAllText(Path.Combine(temp, ForFile), forVersion);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.Move(temp, dir);
    }

    /// <summary>
    /// Puts the snapshot taken before switching to <paramref name="forVersion"/> back (the app must not be running).
    /// Returns how many files came back; 0 when there is no snapshot for that version.
    /// </summary>
    public static int Restore(DataFolder f, string forVersion)
    {
        var dir = Dir(f);
        var marker = Path.Combine(dir, ForFile);
        if (!File.Exists(marker) || File.ReadAllText(marker).Trim() != forVersion) return 0;
        int n = 0;
        foreach (var name in Names)
        {
            var copy = Path.Combine(dir, name);
            if (!File.Exists(copy)) continue;
            AtomicFile.WriteAllText(Path.Combine(f.Root, name), File.ReadAllText(copy));
            n++;
        }
        return n;
    }
}

/// <param name="Version">the version the update installed</param>
/// <param name="Previous">the version that ran before (still in app\), to go back to if this one fails</param>
public sealed record PendingUpdate(string Version, string Previous, DateTime AtUtc);
