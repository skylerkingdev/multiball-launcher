using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Multiball.Core;

// Profiles: ready-made setups for well-known games (VPX, the Pinball FX family...), kept as text files in the repo's
// profiles\ folder and published as a signed bundle. The core still knows no game: a profile is only data that fills
// in a recipe, a list and (for games whose tables are codes, not files) a table list. Using a profile copies it into
// the library; after that two things follow the profile, and nothing else ever does:
//   - its table list: tables the profile gains are added to the list (shown or hidden, the list's choice); tables it
//     loses stay; what the user changed on a table (hidden, favorite, name, pictures) is never touched. An entry the
//     profile had wrong (a table's code, name, maker or year) is put right where the game still has the wrong value;
//   - its launch setup, only while the recipe is still exactly what the profile gave: once the user changes it, it is
//     theirs, and a newer setup is only offered.

/// <summary>Something the user fills in when using a profile (a program or folder); used in its texts as %Id%.</summary>
public sealed class ProfileField
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Default { get; set; } = "";
    /// <summary>"file", "folder" or "text".</summary>
    public string Kind { get; set; } = "text";
    /// <summary>Where to look for the value on this PC, tried in order before the default; null: nowhere.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<FieldSource>? Find { get; set; }
}

/// <summary>
/// One place a field's value can be found. A value counts when it is on this PC. The kinds:
///   - a registry value (Registry: the key, starting with HKCU or HKLM, read in the 64-bit and the 32-bit view;
///     Value: its name; several paths separated by ';' are tried in turn);
///   - a path made from other fields (Path: "%Program%\..\Tables"; "%Program:version%" is the major.minor version
///     of the file that field names, "10.9");
///   - a value in the game's own settings file (Ini: the file, a path as above; Section and Key: the value; several
///     paths separated by ';' are tried in turn; one that is not a full path does not count);
///   - a text that applies when something is there (IfExists: a path as above; Text: the value, in which {Path} is
///     that path and {Folder} the folder it is in), e.g. an argument a program needs when its settings are kept
///     in a place of their own.
/// </summary>
public sealed class FieldSource
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Registry { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Path { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ini { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Section { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Key { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IfExists { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
    /// <summary>With Registry, for a file: other names the file may have in the same folder, tried first, in order.
    /// With Log, for a file: the names it may have in the folder the log names.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Names { get; set; }
    /// <summary>The file name of a program Windows remembers having started, wherever it is ("DOFLinx.exe").</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Program { get; set; }
    /// <summary>A log file the game writes (one folder of the path may be "*"); the value is what follows After on a line.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Log { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? After { get; set; }
}

/// <summary>A profile's field as it stands on this PC, for the companion: Default is the value found (or the profile's
/// default), From says in words where it was found (null: it is the profile's default).</summary>
public sealed class FoundField
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Default { get; set; } = "";
    public string Kind { get; set; } = "text";
    public string? From { get; set; }
}

public sealed class ProfileTable
{
    /// <summary>The table's code in the game, stored in the game's values under the profile's TableValue.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Manufacturer { get; set; }
    public int? Year { get; set; }
    /// <summary>What this entry said before a correction (tables.json "was"); null: it was never corrected.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ProfileTableWas>? Was { get; set; }
}

/// <summary>
/// An entry as it was published before a correction: only what was wrong, the rest left out. A game that still has a
/// wrong value takes the entry's current one; a value the user changed matches nothing here and stays theirs.
/// </summary>
public sealed class ProfileTableWas
{
    /// <summary>The wrong code the table was listed under.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    /// <summary>"": there was none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Manufacturer { get; set; }
    /// <summary>0: there was none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Year { get; set; }
}

/// <summary>How a list made from the profile starts out (the user's to change afterwards).</summary>
public sealed class ProfileListDefaults
{
    public bool Capture { get; set; }
    public int CaptureDelay { get; set; } = 12;
    public bool InAttract { get; set; } = true;
    public List<FolderSource> Sources { get; set; } = new();
    public List<PlacementRule> Placement { get; set; } = new();
    /// <summary>
    /// Rule sets this profile published before (as they were then): a list made by a version that did not yet record
    /// which rules it took follows the profile's rules when its own are still one of these. Null: none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<List<PlacementRule>>? PlacementWas { get; set; }
}

/// <summary>
/// A playlist that comes with a profile (profiles\game\playlists\id.multiball-playlist.json): a game made from the
/// profile gets it as a playlist of its own, with the tables it has.
/// </summary>
public sealed class ProfilePlaylist
{
    /// <summary>Its file's name without the ending; with the list's id, the playlist's id in a library.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Color { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? InAttract { get; set; }
    /// <summary>It starts turned off on the cabinet (the owner turns it on in the companion).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Off { get; set; }
    /// <summary>Its tables: by code where the game's tables are codes, else by name, maker and year.</summary>
    public List<PlaylistFileGame> Games { get; set; } = new();
}

public sealed class Profile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<ProfileField> Fields { get; set; } = new();
    public Recipe Recipe { get; set; } = new();
    public ProfileListDefaults List { get; set; } = new();
    /// <summary>Paths (fields allowed) of which one existing means the game is installed here.</summary>
    public List<string> Detect { get; set; } = new();
    /// <summary>The game value a table's code goes in (e.g. "Table"); null when tables come from folders.</summary>
    public string? TableValue { get; set; }
    /// <summary>The game's tables (from tables.json next to profile.json).</summary>
    public List<ProfileTable> Tables { get; set; } = new();
    /// <summary>The playlists that come with the game (from the playlists folder next to profile.json); null: none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ProfilePlaylist>? Playlists { get; set; }
    /// <summary>
    /// Programs that run with the game when they are on this PC (fields allowed): a list gets each once, when the
    /// fields it uses have a value and the list does not run that program already. Null: none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Helper>? Helpers { get; set; }
}

/// <summary>All profiles, as published: Serial grows with every publication (yyyyMMddHHmm).</summary>
public sealed class ProfileBundle
{
    public long Serial { get; set; }
    public List<Profile> Profiles { get; set; } = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public Profile? Get(string? id) => id == null ? null : Profiles.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The repo's layout: one folder per profile with profile.json, for code tables tables.json, and the playlists
    /// that come with the game in playlists\*.multiball-playlist.json.
    /// </summary>
    public static ProfileBundle FromFolder(string dir, long serial)
    {
        var b = new ProfileBundle { Serial = serial };
        foreach (var sub in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var pf = Path.Combine(sub, "profile.json");
            if (!File.Exists(pf)) continue;
            var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(pf), Json) ?? throw new InvalidDataException($"{pf} is empty");
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Path.GetFileName(sub);
            var tf = Path.Combine(sub, "tables.json");
            if (File.Exists(tf)) p.Tables = JsonSerializer.Deserialize<List<ProfileTable>>(File.ReadAllText(tf), Json) ?? new();
            var dupes = p.Tables.GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (dupes.Count > 0) throw new InvalidDataException($"{p.Id}: table codes used twice: {string.Join(", ", dupes)}");
            // A former code that is some table's code now would move that table's game to another table.
            var codes = new HashSet<string>(p.Tables.Select(t => t.Code), StringComparer.OrdinalIgnoreCase);
            var reused = p.Tables.SelectMany(t => t.Was ?? new()).Select(w => w.Code).Where(c => !string.IsNullOrWhiteSpace(c) && codes.Contains(c!)).ToList();
            if (reused.Count > 0) throw new InvalidDataException($"{p.Id}: a former code (\"was\") is a table's code now: {string.Join(", ", reused)}");
            if (p.Tables.Count > 0 && string.IsNullOrWhiteSpace(p.TableValue)) throw new InvalidDataException($"{p.Id}: tables need a tableValue");
            p.Playlists = ReadPlaylists(p, Path.Combine(sub, "playlists"), codes);
            b.Profiles.Add(p);
        }
        return b;
    }

    /// <summary>A profile's playlist files, by file name; null when it has none. A mistake in one stops the build.</summary>
    static List<ProfilePlaylist>? ReadPlaylists(Profile p, string dir, HashSet<string> codes)
    {
        if (!Directory.Exists(dir)) return null;
        var all = new List<ProfilePlaylist>();
        foreach (var file in Directory.GetFiles(dir, "*" + PlaylistTransfer.FileSuffix).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(file);
            var id = name[..^PlaylistTransfer.FileSuffix.Length].ToLowerInvariant();
            if (id.Length == 0 || !id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
                throw new InvalidDataException($"{p.Id}: playlists\\{name}: the file name before {PlaylistTransfer.FileSuffix} is the playlist's id: letters, digits and - only");
            var content = PlaylistTransfer.Parse(File.ReadAllText(file)) ?? throw new InvalidDataException($"{p.Id}: playlists\\{name} is not a playlist file");
            if (content.Games.Count == 0) throw new InvalidDataException($"{p.Id}: playlists\\{name} has no tables");
            if (content.Games.Any(g => string.IsNullOrWhiteSpace(g.Name))) throw new InvalidDataException($"{p.Id}: playlists\\{name}: every table needs its name");
            var unknown = content.Games.Where(g => g.Code != null && !codes.Contains(g.Code)).Select(g => g.Code!).ToList();
            if (unknown.Count > 0) throw new InvalidDataException($"{p.Id}: playlists\\{name}: codes that are not in tables.json: {string.Join(", ", unknown)}");
            if (all.Any(x => x.Name.Equals(content.Name.Trim(), StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException($"{p.Id}: two playlists are called {content.Name}");
            all.Add(new ProfilePlaylist
            {
                Id = id, Name = content.Name.Trim(), Color = PlaylistTransfer.ColorOf(content), InAttract = content.InAttract,
                Off = content.Off == true, Games = content.Games,
            });
        }
        return all.Count == 0 ? null : all;
    }

    public static ProfileBundle Parse(string json) => JsonSerializer.Deserialize<ProfileBundle>(json, Json) ?? new();
    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>What is signed for a profiles bundle (multiball-profiles.sig.json next to multiball-profiles.json).</summary>
public sealed record ProfilesManifest(long Serial, long Size, string Sha256, string Signature);

public static class ProfileSigning
{
    public const string BundleName = "multiball-profiles.json", ManifestName = "multiball-profiles.sig.json";

    static byte[] Payload(long serial, long size, string sha256) =>
        Encoding.UTF8.GetBytes($"multiball-profiles|{serial}|{size}|{sha256.ToLowerInvariant()}");

    public static ProfilesManifest Sign(string privateKeyPem, long serial, string bundlePath)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        var size = new FileInfo(bundlePath).Length;
        var sha = UpdateSigning.Sha256Of(bundlePath);
        return new ProfilesManifest(serial, size, sha, Convert.ToBase64String(key.SignData(Payload(serial, size, sha), HashAlgorithmName.SHA256)));
    }

    /// <summary>True when the release key signed the manifest and <paramref name="bytes"/> are exactly the bundle it describes.</summary>
    public static bool Verify(ProfilesManifest m, byte[] bytes, string publicKeyBase64 = UpdateSigning.PublicKey)
    {
        try
        {
            if (bytes.LongLength != m.Size || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(m.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return key.VerifyData(Payload(m.Serial, m.Size, m.Sha256), Convert.FromBase64String(m.Signature), HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException) { return false; }
    }
}

/// <summary>What one sync changed, for the log and a toast.</summary>
/// <param name="PlacementUpdated">the list took the profile's newer placement rules</param>
/// <param name="Found">labels of profile fields that got a value found on this PC</param>
/// <param name="Playlists">names of the profile's playlists the list got</param>
/// <param name="PlaylistsChanged">a playlist of the profile changed (its name or tables), or one was noted as offered</param>
/// <param name="Helpers">names of the profile's programs the list got</param>
/// <param name="FieldsChanged">a field changed in another way: a found value whose folder is gone was dropped, or which values were found was noted</param>
public sealed record ProfileSyncResult(string List, List<string> Added, bool RecipeUpdated, List<string> Corrected,
    bool PlacementUpdated = false, List<string>? Found = null, List<string>? Playlists = null, bool PlaylistsChanged = false, bool FieldsChanged = false, List<string>? Helpers = null)
{
    public bool Any => Added.Count > 0 || RecipeUpdated || Corrected.Count > 0 || PlacementUpdated || Found is { Count: > 0 }
        || Playlists is { Count: > 0 } || PlaylistsChanged || FieldsChanged || Helpers is { Count: > 0 };
}

public static class ProfileSync
{
    /// <summary>How long a table a profile update brought is marked new.</summary>
    public static readonly TimeSpan NewFor = TimeSpan.FromDays(30);

    static string Fill(string s, IReadOnlyDictionary<string, string> fields)
    {
        foreach (var (k, v) in fields) s = s.Replace($"%{k}%", v, StringComparison.OrdinalIgnoreCase);
        return s;
    }

    /// <summary>The field values to use: the given ones, else what is found on this PC (<see cref="DefaultHere"/>).</summary>
    public static Dictionary<string, string> FieldsFor(Profile p, IReadOnlyDictionary<string, string>? given, Func<string, bool>? exists = null)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (given != null)
            foreach (var f in p.Fields)
                if (given.TryGetValue(f.Id, out var v)) d[f.Id] = v.Trim();
        foreach (var f in p.Fields) Resolve(p, f, d, exists, new(), null);
        return d;
    }

    /// <summary>
    /// A field's value on this PC: the first of its sources (<see cref="ProfileField.Find"/>) that is here, else its
    /// default (<see cref="PlainDefault"/>).
    /// </summary>
    public static string DefaultHere(Profile p, ProfileField f, Func<string, bool>? exists = null) =>
        Resolve(p, f, new(StringComparer.OrdinalIgnoreCase), exists, new(), null);

    /// <summary>Reads a registry value (key starting with HKCU or HKLM, value name); tests replace it.</summary>
    public static Func<string, string, string?> ReadRegistry = RegistryValue;

    static string? RegistryValue(string key, string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        int cut = key.IndexOf('\\');
        if (cut <= 0) return null;
        Microsoft.Win32.RegistryHive hive;
        switch (key[..cut].ToUpperInvariant())
        {
            case "HKCU" or "HKEY_CURRENT_USER": hive = Microsoft.Win32.RegistryHive.CurrentUser; break;
            case "HKLM" or "HKEY_LOCAL_MACHINE": hive = Microsoft.Win32.RegistryHive.LocalMachine; break;
            default: return null;
        }
        // Both views: a 32-bit program (VPinMAME) may have written where a 64-bit one does not look.
        var values = new List<string>();
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            try
            {
                using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, view);
                using var sub = root.OpenSubKey(key[(cut + 1)..]);
                if (sub?.GetValue(name) is string s && !string.IsNullOrWhiteSpace(s) && !values.Contains(s, StringComparer.OrdinalIgnoreCase)) values.Add(s);
            }
            catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return values.Count == 0 ? null : string.Join(';', values);
    }

    /// <summary>A field's value, found once and kept in <paramref name="known"/>; from: where each found value came from, in words.</summary>
    static string Resolve(Profile p, ProfileField f, Dictionary<string, string> known, Func<string, bool>? exists, HashSet<string> busy, Dictionary<string, string>? from)
    {
        if (known.TryGetValue(f.Id, out var have)) return have;
        busy.Add(f.Id);
        string value;
        if (Find(p, f, known, exists, busy, from) is { } found)
        {
            value = found.Value;
            if (from != null) from[f.Id] = found.From;
        }
        else value = PlainDefault(p, f, exists);
        busy.Remove(f.Id);
        return known[f.Id] = value;
    }

    /// <param name="fromOthersOnly">
    /// only the sources that start from another field of this game (a file next to its program, a value in its
    /// settings file): what Windows or a log says may be about another install of the game
    /// </param>
    static (string Value, string From)? Find(Profile p, ProfileField f, Dictionary<string, string> known, Func<string, bool>? exists, HashSet<string> busy, Dictionary<string, string>? from, bool fromOthersOnly = false)
    {
        if (f.Find == null) return null;
        bool Here(string path) => path.Length > 0 && (exists != null ? exists(path) : f.Kind == "folder" ? Directory.Exists(path) : f.Kind != "file" || File.Exists(path));
        static string Tidy(string path)
        {
            path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            try { if (Path.IsPathRooted(path)) path = Path.GetFullPath(path); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { }
            return path.Length > 3 ? path.TrimEnd('\\', '/') : path;
        }
        // A path with other fields filled in; null when one of them has no value. via: the label of the first one used.
        string? Filled(string path, out string? via)
        {
            via = null;
            foreach (var other in p.Fields)
            {
                bool plain = path.Contains($"%{other.Id}%", StringComparison.OrdinalIgnoreCase);
                bool version = path.Contains($"%{other.Id}:version%", StringComparison.OrdinalIgnoreCase);
                if (!plain && !version) continue;
                // a field found from this one (or from itself) says nothing new
                var v = other == f || busy.Contains(other.Id) ? "" : Resolve(p, other, known, exists, busy, from);
                if (string.IsNullOrWhiteSpace(v)) return null;
                if (version)
                {
                    if (VersionOf(v) is not { } number) return null;
                    path = path.Replace($"%{other.Id}:version%", number, StringComparison.OrdinalIgnoreCase);
                }
                path = path.Replace($"%{other.Id}%", v, StringComparison.OrdinalIgnoreCase);
                via ??= other.Label;
            }
            return Tidy(path);
        }
        bool There(string path) => path.Length > 0 && (exists != null ? exists(path) : File.Exists(path) || Directory.Exists(path));
        bool FromAnother(string? path) => path != null && p.Fields.Any(o => o != f &&
            (path.Contains($"%{o.Id}%", StringComparison.OrdinalIgnoreCase) || path.Contains($"%{o.Id}:version%", StringComparison.OrdinalIgnoreCase)));
        foreach (var s in f.Find)
        {
            if (fromOthersOnly && !FromAnother(s.Path) && !FromAnother(s.Ini) && !FromAnother(s.IfExists)) continue;
            if (!string.IsNullOrWhiteSpace(s.Registry))
            {
                string? raw;
                try { raw = ReadRegistry(s.Registry, s.Value ?? ""); }
                catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException or ArgumentException) { raw = null; }
                foreach (var part in (raw ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    // A command ("C:\...\program.exe" -play "%1") names its program.
                    var path = Tidy(f.Kind == "file" && part.StartsWith('"') && part.IndexOf('"', 1) is > 1 and var end ? part[1..end] : part);
                    if (Here(path)) return (path, "Found on this PC, in the Windows registry");
                    if (f.Kind == "file" && s.Names != null && System.IO.Path.IsPathRooted(path) && System.IO.Path.GetDirectoryName(path) is { } dir)
                        foreach (var name in s.Names)
                            if (System.IO.Path.Combine(dir, name) is var other && Here(other)) return (other, "Found on this PC, in the Windows registry");
                }
            }
            else if (!string.IsNullOrWhiteSpace(s.Path))
            {
                if (Filled(s.Path, out var via) is { } there && Here(there))
                    return (there, string.IsNullOrWhiteSpace(via) ? "Found on this PC" : $"Found on this PC, from where the {via} is");
            }
            else if (!string.IsNullOrWhiteSpace(s.Ini))
            {
                if (Filled(s.Ini, out _) is not { } file || IniValue(file, s.Section ?? "", s.Key ?? "") is not { } raw) continue;
                foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (Tidy(part) is var path && System.IO.Path.IsPathRooted(path) && Here(path)) return (path, "Found on this PC, in the game's own settings");
            }
            else if (!string.IsNullOrWhiteSpace(s.IfExists) && s.Text != null)
            {
                if (Filled(s.IfExists, out _) is { } there && There(there))
                    return (s.Text.Replace("{Path}", there).Replace("{Folder}", System.IO.Path.GetDirectoryName(there) ?? there), "Found on this PC");
            }
            else if (!string.IsNullOrWhiteSpace(s.Program))
            {
                foreach (var started in StartedPrograms())
                    if (System.IO.Path.GetFileName(started).Equals(s.Program, StringComparison.OrdinalIgnoreCase) && Here(started)) return (started, "Found on this PC, among the programs that were started on it");
            }
            else if (!string.IsNullOrWhiteSpace(s.Log) && !string.IsNullOrEmpty(s.After))
            {
                // What the game wrote about itself.
                if (ReadLog(Environment.ExpandEnvironmentVariables(s.Log), s.After) is not { } said || Tidy(said) is not { Length: > 0 } path || !System.IO.Path.IsPathRooted(path)) continue;
                if (f.Kind == "file" && s.Names != null)
                {
                    foreach (var name in s.Names)
                        if (System.IO.Path.Combine(path, name) is var program && Here(program)) return (program, "Found on this PC, in the game's own log");
                }
                else if (Here(path)) return (path, "Found on this PC, in the game's own log");
            }
        }
        return null;
    }

    /// <summary>The programs Windows remembers having started for this user (full paths, some long gone); tests replace it.</summary>
    public static Func<IReadOnlyList<string>> StartedPrograms = ShellPrograms;

    static List<string> ShellPrograms()
    {
        if (!OperatingSystem.IsWindows()) return new();
        try
        {
            // Windows keeps the names it shows for programs here, as "C:\folder\program.exe.FriendlyAppName".
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache");
            const string Ending = ".FriendlyAppName";
            return (key?.GetValueNames() ?? Array.Empty<string>()).Where(n => n.EndsWith(Ending, StringComparison.OrdinalIgnoreCase)).Select(n => n[..^Ending.Length]).ToList();
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return new(); }
    }

    /// <summary>What follows a text in a log the game writes (the newest log that has it); tests replace it.</summary>
    public static Func<string, string, string?> ReadLog = (path, after) => LogFiles(path).Select(file => LineAfter(file, after)).FirstOrDefault(said => said != null);

    /// <summary>The files a log path names, newest first; one folder of the path may be "*" (any folder there).</summary>
    static List<string> LogFiles(string path)
    {
        try
        {
            int star = path.IndexOf(@"\*\", StringComparison.Ordinal);
            var files = star < 0 ? new List<string> { path }
                : Directory.Exists(path[..star]) ? Directory.GetDirectories(path[..star]).Select(d => d + path[(star + 2)..]).ToList() : new();
            return files.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return new(); }
    }

    /// <summary>What follows a text on the first line that has it, among a file's first lines (the game may be writing it now).</summary>
    static string? LineAfter(string file, string after)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            for (int i = 0; i < 200 && reader.ReadLine() is { } line; i++)
                if (line.IndexOf(after, StringComparison.OrdinalIgnoreCase) is >= 0 and var at) return line[(at + after.Length)..].Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>The major.minor version of a program file ("10.9"); null when it has none or cannot be read.</summary>
    static string? VersionOf(string file)
    {
        try
        {
            var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(Environment.ExpandEnvironmentVariables(file));
            return v.FileMajorPart == 0 && v.FileMinorPart == 0 ? null : $"{v.FileMajorPart}.{v.FileMinorPart}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// A value from a settings file of the usual kind ("[Section]" lines, "Key = value" lines, ';' and '#' comments),
    /// any letter case; null when the file, the section or the key is not there or the value is empty.
    /// </summary>
    public static string? IniValue(string file, string section, string key)
    {
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 8 * 1024 * 1024) return null;
            bool inside = section.Length == 0;
            foreach (var raw in File.ReadLines(file))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] is ';' or '#') continue;
                if (line[0] == '[') { inside = line.TrimEnd().EndsWith(']') && line[1..^1].Trim().Equals(section, StringComparison.OrdinalIgnoreCase); continue; }
                if (!inside) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0 || !line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                var value = line[(eq + 1)..].Trim().Trim('"').Trim();
                return value.Length == 0 ? null : value;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>
    /// A field's default without its sources. A file field the profile detects the game by ("%Program%" in Detect)
    /// whose default is not here takes the first other detect path that is (e.g. another build of the same program);
    /// otherwise the profile's default.
    /// </summary>
    static string PlainDefault(Profile p, ProfileField f, Func<string, bool>? exists = null)
    {
        // Steam installed somewhere else, or the game in another Steam library (another drive): the profile is written
        // for the default folders, so a default there is moved to where Steam really is.
        if (f.Kind == "folder" && Steam.IsGameFolder(f.Default))
        {
            var dirExists = exists ?? (path => Directory.Exists(path) || File.Exists(path));
            if (dirExists(Environment.ExpandEnvironmentVariables(f.Default)) && DetectsIn(p, f, f.Default, dirExists)) return f.Default;
            var folders = Steam.GameFolders();
            return folders.FirstOrDefault(lib => DetectsIn(p, f, lib, dirExists)) ?? folders.FirstOrDefault() ?? f.Default;
        }
        exists ??= File.Exists;
        if (f.Kind == "file" && Steam.Rebase(f.Default) is var rebased && rebased != f.Default && !exists(Environment.ExpandEnvironmentVariables(f.Default)) && exists(rebased))
            return rebased;
        if (f.Kind != "file" || !p.Detect.Any(d => d.Equals($"%{f.Id}%", StringComparison.OrdinalIgnoreCase))) return f.Default;
        if (exists(Environment.ExpandEnvironmentVariables(f.Default))) return f.Default;
        return p.Detect.Where(d => !d.Contains('%')).FirstOrDefault(d => exists(Environment.ExpandEnvironmentVariables(d))) ?? f.Default;
    }

    /// <summary>Does a detect path that uses this folder field find the game when the field is this folder?</summary>
    static bool DetectsIn(Profile p, ProfileField f, string folder, Func<string, bool> exists)
    {
        var uses = p.Detect.Where(d => d.Contains($"%{f.Id}%", StringComparison.OrdinalIgnoreCase)).ToList();
        if (uses.Count == 0) return true;
        return uses.Any(d => exists(Environment.ExpandEnvironmentVariables(d.Replace($"%{f.Id}%", folder, StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>The profile's fields with their values for this PC and where each was found, for the companion's form.</summary>
    public static List<FoundField> FieldsHere(Profile p, Func<string, bool>? exists = null)
    {
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var from = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in p.Fields) Resolve(p, f, known, exists, new(), from);
        return p.Fields.Select(f => new FoundField
        {
            Id = f.Id, Label = f.Label, Kind = f.Kind, Default = known[f.Id],
            From = from.GetValueOrDefault(f.Id) ?? (f.Find is { Count: > 0 } && f.Kind != "text" && string.IsNullOrWhiteSpace(known[f.Id]) ? "Not found on this PC" : null),
        }).ToList();
    }

    /// <summary>
    /// The profile's placement rules with the fields filled in (a copy). A rule that needs a field with no value (a
    /// folder that was not found) is left out, so its files are asked about instead of going nowhere.
    /// </summary>
    public static List<PlacementRule> PlacementFor(Profile p, IReadOnlyDictionary<string, string> fields)
    {
        bool Blank(string? s) => s != null && fields.Any(kv => string.IsNullOrWhiteSpace(kv.Value) && s.Contains($"%{kv.Key}%", StringComparison.OrdinalIgnoreCase));
        return p.List.Placement.Where(r => !Blank(r.Target) && !Blank(r.IfExists))
            .Select(r => new PlacementRule { Pattern = r.Pattern, Target = Fill(r.Target, fields), IfExists = r.IfExists == null ? null : Fill(r.IfExists, fields) }).ToList();
    }

    /// <summary>A hash of placement rules, any letter case; conditions: with each rule's IfExists.</summary>
    public static string HashRules(IEnumerable<PlacementRule> rules, bool conditions = true)
    {
        var sb = new StringBuilder();
        foreach (var r in rules) sb.Append(r.Pattern).Append('\n').Append(r.Target).Append('\n').Append(conditions ? r.IfExists ?? "" : "").Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString().ToLowerInvariant())))[..16].ToLowerInvariant();
    }

    /// <summary>
    /// The list takes the profile's fields it lacks, with the values found on this PC, and looks again for those that
    /// were not found before. A value that was found (not filled in by the owner) and whose file or folder is gone is
    /// looked for again too, and is dropped if it is nowhere: except what the game is started with, which stays so
    /// that the health check can name it, and where the tables are, which is the owner's to change. A drive that is
    /// not there now (unplugged, a share that is off) is not taken for a folder that is gone. A found value also
    /// follows the game's other values when they lead to another place that is there; it never moves to what Windows
    /// or a log says while its own place is there.
    /// Returns the labels of the fields that got a value, and whether anything else changed.
    /// </summary>
    static (List<string> Found, bool Changed) FindFields(GameList list, Profile p, Func<string, bool>? exists = null)
    {
        bool changed = false;
        static bool Same(string? a, string? b) => SamePlace(a, b);
        bool Has(ProfileField f) => list.ProfileFound!.Contains(f.Id, StringComparer.OrdinalIgnoreCase);
        bool IsPath(ProfileField f) => f.Kind is "file" or "folder" && f.Find is { Count: > 0 };
        bool IsText(ProfileField f) => f.Kind == "text" && f.Find is { Count: > 0 };
        bool There(string path) => exists != null ? exists(path) : File.Exists(path) || Directory.Exists(path);
        if (list.ProfileFound == null)
        {
            // From before this was kept: found is what would be found today.
            var today = FieldsFor(p, null, exists);
            list.ProfileFound = p.Fields.Where(f => (IsPath(f) || IsText(f)) && list.ProfileFields.TryGetValue(f.Id, out var v) && !string.IsNullOrWhiteSpace(v) && Same(v, today[f.Id]))
                .Select(f => f.Id).ToList();
            changed = true;
        }
        // Lists from versions that kept only the found files and folders (0.9.56, 0.9.57): a text that is what would
        // be found today was found, and follows from now on.
        foreach (var f in p.Fields.Where(f => IsText(f) && !Has(f)))
        {
            if (!list.ProfileFields.TryGetValue(f.Id, out var v) || string.IsNullOrWhiteSpace(v)) continue;
            var others = new Dictionary<string, string>(list.ProfileFields, StringComparer.OrdinalIgnoreCase);
            others.Remove(f.Id);
            if (v != Resolve(p, f, others, exists, new(), null)) continue;
            list.ProfileFound.Add(f.Id);
            changed = true;
        }
        bool Gone(ProfileField f)
        {
            if (!IsPath(f) || !Has(f) || !list.ProfileFields.TryGetValue(f.Id, out var v) || string.IsNullOrWhiteSpace(v)) return false;
            if (p.List.Sources.Any(s => s.Folder.Contains($"%{f.Id}%", StringComparison.OrdinalIgnoreCase))) return false;
            var path = Environment.ExpandEnvironmentVariables(v);
            return System.IO.Path.IsPathRooted(path) && System.IO.Path.GetPathRoot(path) is { Length: > 0 } root && There(root) && !There(path);
        }
        var gone = p.Fields.Where(Gone).ToList();
        var startsWith = JsonSerializer.Serialize(p.Recipe, ProfileBundle.Json);
        var known = new Dictionary<string, string>(list.ProfileFields, StringComparer.OrdinalIgnoreCase);
        foreach (var f in gone) known.Remove(f.Id);
        foreach (var f in gone)
        {
            var v = Resolve(p, f, known, exists, new(), null);
            if (string.IsNullOrWhiteSpace(v) && startsWith.Contains($"%{f.Id}%", StringComparison.OrdinalIgnoreCase))
            {
                known[f.Id] = list.ProfileFields[f.Id]; // nothing better: the health check names what is missing
                continue;
            }
            if (v == list.ProfileFields[f.Id]) continue; // nowhere else either (the profile's own default): nothing changed
            list.ProfileFields[f.Id] = v;
            if (string.IsNullOrWhiteSpace(v)) list.ProfileFound.RemoveAll(x => Same(x, f.Id));
            changed = true;
        }
        // A found value follows the game it belongs to, also while the old place is still there: a new version's
        // settings folder, say. Only by the sources that start from the game's other values. What stands on its own
        // (the program, from what Windows opens the game's files with or from a log) stays while it is there: another
        // install of the game on this PC, used once, must not take its place.
        bool followed = false;
        foreach (var f in p.Fields.Where(f => IsPath(f) && Has(f) && !gone.Contains(f)))
        {
            if (!list.ProfileFields.TryGetValue(f.Id, out var old) || string.IsNullOrWhiteSpace(old)) continue;
            if (p.List.Sources.Any(s => s.Folder.Contains($"%{f.Id}%", StringComparison.OrdinalIgnoreCase))) continue;
            known.Remove(f.Id);
            var v = Find(p, f, known, exists, new() { f.Id }, null, fromOthersOnly: true)?.Value;
            if (string.IsNullOrWhiteSpace(v) || Same(v, old)) { known[f.Id] = old; continue; }
            list.ProfileFields[f.Id] = known[f.Id] = v;
            changed = followed = true;
        }
        // A text that was found from where those were (an argument naming a folder next to the program) goes with them.
        if ((changed && gone.Count > 0) || followed)
            foreach (var f in p.Fields.Where(f => IsText(f) && Has(f)))
            {
                known.Remove(f.Id);
                var v = Resolve(p, f, known, exists, new(), null);
                if (v == list.ProfileFields.GetValueOrDefault(f.Id)) continue;
                list.ProfileFields[f.Id] = v;
                if (string.IsNullOrWhiteSpace(v)) list.ProfileFound.RemoveAll(x => Same(x, f.Id));
            }
        // An empty text field is a choice (no extra arguments), not something that was not found: it is left alone.
        // (By the list's own values: one looked up on the way above, for another field, is not kept yet.)
        var open = p.Fields.Where(f => !list.ProfileFields.TryGetValue(f.Id, out var v) || (string.IsNullOrWhiteSpace(v) && f.Find is { Count: > 0 } && f.Kind != "text")).ToList();
        foreach (var f in open) known.Remove(f.Id);
        var found = new List<string>();
        foreach (var f in open)
        {
            var v = Resolve(p, f, known, exists, new(), null);
            if (list.ProfileFields.TryGetValue(f.Id, out var old) && old == v) continue;
            list.ProfileFields[f.Id] = v;
            if (string.IsNullOrWhiteSpace(v)) continue;
            found.Add(f.Label);
            if (IsPath(f) && !Has(f)) list.ProfileFound.Add(f.Id);
        }
        return (found, changed);
    }

    /// <summary>The same value, or the same file or folder written another way (letter case, / for \, a \ at the end).</summary>
    static bool SamePlace(string? a, string? b)
    {
        static string Plain(string? s)
        {
            s = (s ?? "").Trim();
            try { if (s.Length > 0 && System.IO.Path.IsPathRooted(s)) s = System.IO.Path.GetFullPath(s).TrimEnd('\\'); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { }
            return s;
        }
        return string.Equals(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Notes which of a new list's values are the ones found on this PC (the owner did not fill in another).</summary>
    static void NoteFound(GameList list, Profile p)
    {
        var today = FieldsFor(p, null);
        list.ProfileFound = p.Fields.Where(f => f.Find is { Count: > 0 } && list.ProfileFields.TryGetValue(f.Id, out var v)
            && !string.IsNullOrWhiteSpace(v) && SamePlace(v, today[f.Id])).Select(f => f.Id).ToList();
    }

    /// <summary>
    /// The list's placement rules follow the profile's while they are still the ones it gave (the hash kept with the
    /// list). A list from before that hash was kept follows when its rules are the profile's, or a set the profile
    /// published earlier, whatever became of their conditions (an older version drops them). True: the rules changed.
    /// </summary>
    static bool FollowPlacement(GameList list, Profile p)
    {
        if (list.ProfilePlacementHash == null && p.List.Placement.Count == 0) return false;
        var theirs = PlacementFor(p, list.ProfileFields);
        var theirHash = HashRules(theirs);
        var mine = HashRules(list.Placement);
        bool follows;
        if (list.ProfilePlacementHash != null) follows = mine == list.ProfilePlacementHash;
        else
        {
            var plain = HashRules(list.Placement, conditions: false);
            follows = plain == HashRules(theirs, conditions: false)
                || (p.List.PlacementWas ?? new()).Append(p.List.Placement).Any(set =>
                    plain == HashRules(set.Select(r => new PlacementRule { Pattern = r.Pattern, Target = Fill(r.Target, list.ProfileFields) }), conditions: false));
        }
        if (!follows) return false;
        list.ProfilePlacementHash = theirHash;
        if (mine == theirHash) return false;
        list.Placement = theirs;
        return true;
    }

    /// <summary>The profile's launch setup with the fields filled in (a copy).</summary>
    public static Recipe RecipeFor(Profile p, IReadOnlyDictionary<string, string> fields)
    {
        var node = JsonSerializer.SerializeToNode(p.Recipe, ProfileBundle.Json)!;
        FillNode(node, fields);
        var r = node.Deserialize<Recipe>(ProfileBundle.Json)!;
        r.Arguments = r.Arguments.Trim();
        r.Defaults = new(r.Defaults, StringComparer.OrdinalIgnoreCase);
        foreach (var o in r.Options) o.Values = new(o.Values, StringComparer.OrdinalIgnoreCase);
        return r;
    }

    static void FillNode(JsonNode node, IReadOnlyDictionary<string, string> fields)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(kv => kv.Key).ToList())
                {
                    if (o[key] is JsonValue v && v.TryGetValue<string>(out var s)) o[key] = Fill(s, fields);
                    else if (o[key] is { } child) FillNode(child, fields);
                }
                break;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++)
                {
                    if (a[i] is JsonValue v && v.TryGetValue<string>(out var s)) a[i] = Fill(s, fields);
                    else if (a[i] is { } child) FillNode(child, fields);
                }
                break;
        }
    }

    /// <summary>A hash of a recipe that ignores key order and letter case of keys.</summary>
    public static string Hash(Recipe r)
    {
        var node = JsonSerializer.SerializeToNode(r, ProfileBundle.Json)!;
        var sb = new StringBuilder();
        Canon(node, sb);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16].ToLowerInvariant();
    }

    static void Canon(JsonNode? n, StringBuilder sb)
    {
        switch (n)
        {
            case JsonObject o:
                sb.Append('{');
                foreach (var kv in o.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)) { sb.Append(kv.Key.ToLowerInvariant()).Append(':'); Canon(kv.Value, sb); sb.Append(','); }
                sb.Append('}');
                break;
            case JsonArray a:
                sb.Append('[');
                foreach (var x in a) { Canon(x, sb); sb.Append(','); }
                sb.Append(']');
                break;
            default:
                sb.Append(n?.ToJsonString() ?? "null");
                break;
        }
    }

    static string Unique(string id, Func<string, bool> taken)
    {
        if (!taken(id)) return id;
        for (int i = 2; ; i++) if (!taken($"{id}-{i}")) return $"{id}-{i}";
    }

    /// <summary>A new game (list) made from a profile: its recipe, its list, and its tables (shown, not marked new).</summary>
    public static GameList Create(LibraryData lib, Profile p, IReadOnlyDictionary<string, string>? given, string? name = null)
    {
        var fields = FieldsFor(p, given);
        var recipe = RecipeFor(p, fields);
        var recipeId = Unique(p.Id, id => lib.Recipes.ContainsKey(id));
        lib.Recipes[recipeId] = recipe;
        var list = new GameList
        {
            Id = Unique(p.Id, id => lib.Lists.Any(l => l.Id.Equals(id, StringComparison.OrdinalIgnoreCase))),
            Name = string.IsNullOrWhiteSpace(name) ? p.Name : name.Trim(),
            Recipe = recipeId,
            Capture = p.List.Capture,
            CaptureDelay = p.List.CaptureDelay,
            InAttract = p.List.InAttract,
            Sources = p.List.Sources.Select(s => new FolderSource { Folder = Fill(s.Folder, fields), Pattern = s.Pattern, Exclude = s.Exclude.ToList() }).ToList(),
            Placement = PlacementFor(p, fields),
            Profile = p.Id,
            ProfileFields = fields,
            ProfileRecipeHash = Hash(recipe),
        };
        list.ProfilePlacementHash = HashRules(list.Placement);
        NoteFound(list, p);
        lib.Lists.Add(list);
        NoteHelperChoice(list, p, given);
        SyncHelpers(lib, list, p);
        AddTables(lib, list, p, null);
        SyncPlaylists(lib, list, p, fresh: true);
        return list;
    }

    /// <summary>
    /// What the owner's form said about the profile's programs: a field cleared although the program is here means it is
    /// not wanted (one that was not found stays open, for when it is installed later); a field filled in asks for it.
    /// </summary>
    static void NoteHelperChoice(GameList list, Profile p, IReadOnlyDictionary<string, string>? given)
    {
        if (given == null || p.Helpers is not { Count: > 0 }) return;
        var here = FieldsFor(p, null);
        foreach (var h in p.Helpers)
            foreach (var f in p.Fields.Where(f => h.Target.Contains($"%{f.Id}%", StringComparison.OrdinalIgnoreCase)))
            {
                if (!given.TryGetValue(f.Id, out var v)) continue;
                if (!string.IsNullOrWhiteSpace(v)) { if (list.ProfileHelpers?.GetValueOrDefault(h.Name) == "") list.ProfileHelpers.Remove(h.Name); }
                else if (!string.IsNullOrWhiteSpace(here[f.Id])) (list.ProfileHelpers ??= new(StringComparer.OrdinalIgnoreCase))[h.Name] = "";
            }
    }

    /// <summary>
    /// The profile's programs that are on this PC, in the list's programs. Each is offered once, and not added when the
    /// list, or one of its tables, already runs that program (the owner set it up). When the program moved, an entry
    /// added here that still has the old place follows it. Everything else about the list's programs is the owner's.
    /// Returns the names of the programs added, and whether anything else changed.
    /// </summary>
    static (List<string> Added, bool Changed) SyncHelpers(LibraryData lib, GameList list, Profile p)
    {
        var added = new List<string>();
        bool changed = false;
        foreach (var theirs in p.Helpers ?? new())
        {
            bool Blank(string s) => p.Fields.Any(f => s.Contains($"%{f.Id}%", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(list.ProfileFields.GetValueOrDefault(f.Id)));
            string Place(string s)
            {
                s = Fill(s, list.ProfileFields).Trim().Trim('"');
                try { return System.IO.Path.IsPathRooted(s) ? System.IO.Path.GetFullPath(s) : s; }
                catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return s; }
            }
            if (string.IsNullOrWhiteSpace(theirs.Name) || string.IsNullOrWhiteSpace(theirs.Target) || Blank(theirs.Target)) continue;
            var target = Place(theirs.Target);
            // A version of the program without its close command is closed like any other program.
            var close = theirs.CloseTarget is { Length: > 0 } c && Place(c) is var there && File.Exists(there) ? there : null;
            var before = list.ProfileHelpers?.GetValueOrDefault(theirs.Name);
            if (before == "" || (before != null && SamePlace(before, target))) continue;
            // Set up by the owner already: itself, a script of its name next to it, or named in what another program starts.
            bool Runs(Helper h) => ProgramName(h.Target).Equals(ProgramName(target), StringComparison.OrdinalIgnoreCase)
                || h.Arguments.Contains(System.IO.Path.GetFileName(target), StringComparison.OrdinalIgnoreCase);
            bool owners = before == null && (list.Helpers.Any(Runs)
                || lib.Games.Any(g => g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase) && g.Override?.Helpers?.Any(Runs) == true));
            (list.ProfileHelpers ??= new(StringComparer.OrdinalIgnoreCase))[theirs.Name] = owners ? "" : target;
            changed = true;
            if (owners) continue;
            if (before != null)
            {
                foreach (var mine in list.Helpers.Where(h => SamePlace(h.Target, before)))
                {
                    // its close command, when it was the one next to the old place
                    if (mine.CloseTarget is { Length: > 0 } old && SamePlace(System.IO.Path.GetDirectoryName(old), System.IO.Path.GetDirectoryName(before))) mine.CloseTarget = close;
                    mine.Target = target;
                }
                continue;
            }
            list.Helpers.Add(new Helper
            {
                Name = theirs.Name, Target = target, Arguments = Fill(theirs.Arguments, list.ProfileFields), KeepRunning = theirs.KeepRunning,
                CloseTarget = close, CloseArguments = close == null ? "" : Fill(theirs.CloseArguments, list.ProfileFields), CloseTimeout = theirs.CloseTimeout,
            });
            added.Add(theirs.Name);
        }
        return (added, changed);

        static string ProgramName(string path) => System.IO.Path.GetFileNameWithoutExtension(path.Trim().Trim('"'));
    }

    /// <summary>
    /// The profile's playlists in a list that follows it. Each is an ordinary playlist with the id
    /// "profile:list:id", whose name and tables follow the profile (the tables the list has, matched again here);
    /// what the owner sets on it (on the cabinet, colour, attract mode, start here) is never touched.
    /// A playlist is offered to a list once: a new game (fresh) gets it on or off as the profile says; a game the
    /// cabinet already had gets it turned off, and not at all when it has a playlist of that name, so an update never
    /// changes what the menus show. One the owner removed does not come back. add: false only matches again.
    /// A playlist file in the tables folder takes the place of the profile's playlist of the same name: while the
    /// list has one from a file, the profile's is not added, and one that is there and still as it arrived (turned
    /// off, not the one the game starts on) goes. It is offered again, turned off, once the file is gone. One the
    /// owner turned on stays next to the file's.
    /// Returns the names of the playlists added, and whether anything else changed.
    /// </summary>
    static (List<string> Added, bool Changed) SyncPlaylists(LibraryData lib, GameList list, Profile p, bool fresh, bool add = true)
    {
        var added = new List<string>();
        bool changed = false;
        if (p.Playlists is not { Count: > 0 } theirs) return (added, false);
        bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        var pool = lib.Games.Where(g => !g.Missing && Same(g.List, list.Id)).ToList();
        Func<Game, string?>? codeOf = p.TableValue is { Length: > 0 } key ? g => g.Values.TryGetValue(key, out var c) ? c : null : null;
        foreach (var theirOne in theirs)
        {
            var id = $"{PlaylistTransfer.ProfilePrefix}{list.Id}:{theirOne.Id}";
            var mine = lib.Playlists.FirstOrDefault(x => Same(x.Id, id));
            bool fromFile = lib.Playlists.Any(x => PlaylistTransfer.IsFromFile(x) && Same(x.List, list.Id) && Same(x.Name, theirOne.Name));
            if (fromFile && mine is { Off: true, StartHere: false })
            {
                lib.Playlists.Remove(mine);
                list.ProfilePlaylists?.RemoveAll(x => Same(x, theirOne.Id)); // not removed by the owner: it may come back when the file goes
                changed = true;
                continue;
            }
            if (mine == null && (!add || fromFile || list.ProfilePlaylists?.Contains(theirOne.Id, StringComparer.OrdinalIgnoreCase) == true)) continue;
            var games = PlaylistTransfer.Match(pool, theirOne.Games, strictYear: true, codeOf).Picked;
            if (mine != null)
            {
                if (mine.Name != theirOne.Name || !mine.Games.SequenceEqual(games, StringComparer.OrdinalIgnoreCase)) changed = true;
                mine.Name = theirOne.Name;
                mine.Games = games;
                continue;
            }
            (list.ProfilePlaylists ??= new()).Add(theirOne.Id);
            changed = true;
            if (!fresh && lib.Playlists.Any(x => Same(x.List, list.Id) && Same(x.Name, theirOne.Name))) continue;
            lib.Playlists.Add(new Playlist
            {
                Id = id, Name = theirOne.Name, List = list.Id, Games = games,
                Color = theirOne.Color, InAttract = theirOne.InAttract, Off = !fresh || theirOne.Off,
            });
            added.Add(theirOne.Name);
        }
        return (added, changed);
    }

    /// <summary>
    /// The profiles' playlists matched again to the tables their lists have now (after a scan found or lost tables).
    /// Returns how many lists had a playlist change.
    /// </summary>
    public static int MatchPlaylists(LibraryData lib, ProfileBundle bundle) =>
        lib.Lists.Count(list => bundle.Get(list.Profile) is { } p && SyncPlaylists(lib, list, p, fresh: false, add: false).Changed);

    /// <summary>
    /// Adds every profile's game that is installed here (<see cref="Found"/>) and that no list follows yet, each as
    /// <see cref="Create"/> does with nothing filled in: the values found on this PC. Returns the lists made.
    /// </summary>
    public static List<GameList> CreateFound(LibraryData lib, ProfileBundle bundle, Func<Profile, bool>? found = null)
    {
        var made = new List<GameList>();
        foreach (var p in bundle.Profiles)
        {
            if (lib.Lists.Any(l => p.Id.Equals(l.Profile, StringComparison.OrdinalIgnoreCase))) continue;
            if (!(found ?? Found)(p)) continue;
            made.Add(Create(lib, p, null));
        }
        return made;
    }

    /// <summary>
    /// An existing game (list) starts following a profile. Its recipe stays as it is: if it differs from the profile's,
    /// the profile's is only offered (RecipeDiffers).
    /// </summary>
    public static void Link(LibraryData lib, GameList list, Profile p, IReadOnlyDictionary<string, string>? given)
    {
        list.Profile = p.Id;
        list.ProfileFields = FieldsFor(p, given);
        NoteFound(list, p);
        NoteHelperChoice(list, p, given);
        list.ProfileRecipeHash = Hash(RecipeFor(p, list.ProfileFields));
    }

    /// <summary>The list's launch setup is not the profile's current one (the user changed it, or kept an older one).</summary>
    public static bool RecipeDiffers(LibraryData lib, GameList list, Profile p) =>
        !lib.Recipes.TryGetValue(list.Recipe, out var mine) || Hash(mine) != Hash(RecipeFor(p, list.ProfileFields));

    /// <summary>The user asked for the profile's launch setup: it replaces the recipe (which then follows the profile).</summary>
    public static void UseProfileRecipe(LibraryData lib, GameList list, Profile p)
    {
        var r = RecipeFor(p, list.ProfileFields);
        lib.Recipes[list.Recipe] = r;
        list.ProfileRecipeHash = Hash(r);
    }

    /// <summary>
    /// Brings a list up to date with its profile: fields the profile gained (with the values found here), its
    /// corrections, new tables, and the launch setup and the placement rules if the user never changed them.
    /// </summary>
    public static ProfileSyncResult Sync(LibraryData lib, GameList list, Profile p, DateTime nowUtc)
    {
        var (found, fieldsChanged) = FindFields(list, p);
        var (helpers, helpersChanged) = SyncHelpers(lib, list, p);
        bool placementUpdated = FollowPlacement(list, p);
        bool recipeUpdated = false;
        var theirs = RecipeFor(p, list.ProfileFields);
        var theirHash = Hash(theirs);
        if (lib.Recipes.TryGetValue(list.Recipe, out var mine) && list.ProfileRecipeHash != null
            && Hash(mine) == list.ProfileRecipeHash && theirHash != list.ProfileRecipeHash)
        {
            lib.Recipes[list.Recipe] = theirs;
            list.ProfileRecipeHash = theirHash;
            recipeUpdated = true;
        }
        var corrected = Correct(lib, list, p); // first: a table whose code was wrong is not added a second time
        var tables = AddTables(lib, list, p, nowUtc);
        var (playlists, playlistsChanged) = SyncPlaylists(lib, list, p, fresh: false); // last: they hold the tables the list has now
        return new ProfileSyncResult(list.Name, tables, recipeUpdated, corrected, placementUpdated, found, playlists, playlistsChanged, fieldsChanged || helpersChanged, helpers);
    }

    /// <summary>
    /// Puts right what the profile had wrong (its tables' "was"), in the games that still have the wrong value:
    ///   - a wrong code: the game takes the right one and stays the same game (its id, pictures, plays, playlists).
    ///     If the list already has the table under its right code too (a version that did not know corrections added
    ///     it), that one stays, takes over what the user chose for the wrong one (favorite, hidden, playlists, their
    ///     own name), and the wrong one goes; its pictures and plays, which were of no table, are not carried over;
    ///   - a wrong name, maker or year: replaced, each on its own, where the game still has exactly the wrong value.
    /// Returns the names of the tables that changed.
    /// </summary>
    static List<string> Correct(LibraryData lib, GameList list, Profile p)
    {
        var names = new List<string>();
        if (p.TableValue is not { Length: > 0 } key) return names;
        string CodeOf(Game g) => g.Values.TryGetValue(key, out var c) ? c : "";
        bool Mine(Game g) => g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase);
        foreach (var t in p.Tables)
        {
            if (t.Was is not { Count: > 0 } was || string.IsNullOrWhiteSpace(t.Code)) continue;
            bool changed = false;
            foreach (var w in was.Where(w => !string.IsNullOrWhiteSpace(w.Code)))
                foreach (var wrong in lib.Games.Where(g => Mine(g) && CodeOf(g).Equals(w.Code, StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    changed = true;
                    if (lib.Games.FirstOrDefault(g => g != wrong && Mine(g) && CodeOf(g).Equals(t.Code, StringComparison.OrdinalIgnoreCase)) is not { } right)
                    {
                        wrong.Values[key] = t.Code;
                        continue;
                    }
                    right.Favorite |= wrong.Favorite;
                    right.Hidden = wrong.Hidden;
                    right.PlaylistsOnly = wrong.PlaylistsOnly;
                    right.NoCapture |= wrong.NoCapture;
                    right.Override ??= wrong.Override;
                    right.CaptureDelay ??= wrong.CaptureDelay;
                    right.Added = wrong.Added;
                    if (wrong.Name != t.Name && was.All(x => x.Name != wrong.Name)) right.Name = wrong.Name; // the user's own name
                    foreach (var pl in lib.Playlists)
                    {
                        int at = pl.Games.FindIndex(id => id.Equals(wrong.Id, StringComparison.OrdinalIgnoreCase));
                        if (at < 0) continue;
                        if (pl.Games.Contains(right.Id, StringComparer.OrdinalIgnoreCase)) pl.Games.RemoveAt(at);
                        else pl.Games[at] = right.Id;
                    }
                    lib.Games.Remove(wrong);
                }
            foreach (var g in lib.Games.Where(g => Mine(g) && CodeOf(g).Equals(t.Code, StringComparison.OrdinalIgnoreCase)))
                foreach (var w in was)
                {
                    if (w.Name != null && g.Name == w.Name && g.Name != t.Name) { g.Name = t.Name; changed = true; }
                    if (w.Manufacturer != null && (g.Manufacturer ?? "") == w.Manufacturer && (g.Manufacturer ?? "") != (t.Manufacturer ?? "")) { g.Manufacturer = t.Manufacturer; changed = true; }
                    if (w.Year != null && (g.Year ?? 0) == w.Year && (g.Year ?? 0) != (t.Year ?? 0)) { g.Year = t.Year; changed = true; }
                }
            if (changed) names.Add(t.Name);
        }
        return names;
    }

    /// <summary>Adds the profile's tables the list lacks (matched by code); added: when, to mark them new (null: not).</summary>
    static List<string> AddTables(LibraryData lib, GameList list, Profile p, DateTime? added)
    {
        var names = new List<string>();
        if (p.TableValue is not { Length: > 0 } key || p.Tables.Count == 0) return names;
        var mine = lib.Games.Where(g => g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        var have = new HashSet<string>(mine.Select(g => g.Values.TryGetValue(key, out var c) ? c : ""), StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(lib.Games.Select(g => g.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var t in p.Tables)
        {
            if (string.IsNullOrWhiteSpace(t.Code) || have.Contains(t.Code)) continue;
            var id = Unique($"{list.Id}:{t.Code}", ids.Contains);
            ids.Add(id);
            lib.Games.Add(new Game
            {
                Id = id, List = list.Id, Name = t.Name, Manufacturer = t.Manufacturer, Year = t.Year,
                Values = new(StringComparer.OrdinalIgnoreCase) { [key] = t.Code },
                Hidden = added != null && list.NewTables == "hide",
                Added = added,
            });
            names.Add(t.Name);
        }
        return names;
    }

    /// <summary>Lists that follow a profile, synced with the bundle. Only lists whose profile is in it are touched.</summary>
    public static List<ProfileSyncResult> SyncAll(LibraryData lib, ProfileBundle bundle, DateTime nowUtc)
    {
        var results = new List<ProfileSyncResult>();
        foreach (var list in lib.Lists)
            if (bundle.Get(list.Profile) is { } p)
            {
                var r = Sync(lib, list, p, nowUtc);
                if (r.Any) results.Add(r);
            }
        return results;
    }

    /// <summary>
    /// The folders a game made from the profile now would take its tables from, with the values found on this PC
    /// (for a profile whose tables are files; empty for one whose tables are codes).
    /// </summary>
    public static List<FolderSource> SourcesHere(Profile p)
    {
        var fields = FieldsFor(p, null);
        return p.List.Sources.Select(s => new FolderSource { Folder = Fill(s.Folder, fields), Pattern = s.Pattern, Exclude = s.Exclude.ToList() })
            .Where(s => !string.IsNullOrWhiteSpace(s.Folder)).ToList();
    }

    /// <summary>Is the game installed here: one of the profile's Detect paths (fields filled with defaults) exists.</summary>
    public static bool Found(Profile p)
    {
        var fields = FieldsFor(p, null);
        return p.Detect.Any(d => { var path = Environment.ExpandEnvironmentVariables(Fill(d, fields)); return File.Exists(path) || Directory.Exists(path); });
    }
}
