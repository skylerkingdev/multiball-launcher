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
}

/// <summary>All profiles, as published: Serial grows with every publication (yyyyMMddHHmm).</summary>
public sealed class ProfileBundle
{
    public long Serial { get; set; }
    public List<Profile> Profiles { get; set; } = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public Profile? Get(string? id) => id == null ? null : Profiles.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The repo's layout: one folder per profile with profile.json and, for code tables, tables.json.</summary>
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
            b.Profiles.Add(p);
        }
        return b;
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
public sealed record ProfileSyncResult(string List, List<string> Added, bool RecipeUpdated, List<string> Corrected);

public static class ProfileSync
{
    /// <summary>How long a table a profile update brought is marked new.</summary>
    public static readonly TimeSpan NewFor = TimeSpan.FromDays(30);

    static string Fill(string s, IReadOnlyDictionary<string, string> fields)
    {
        foreach (var (k, v) in fields) s = s.Replace($"%{k}%", v, StringComparison.OrdinalIgnoreCase);
        return s;
    }

    /// <summary>The field values to use: the given ones, else the defaults for this PC (<see cref="DefaultHere"/>).</summary>
    public static Dictionary<string, string> FieldsFor(Profile p, IReadOnlyDictionary<string, string>? given, Func<string, bool>? exists = null)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in p.Fields) d[f.Id] = given != null && given.TryGetValue(f.Id, out var v) ? v.Trim() : DefaultHere(p, f, exists);
        return d;
    }

    /// <summary>
    /// A field's default on this PC. A file field the profile detects the game by ("%Program%" in Detect) whose default
    /// is not here takes the first other detect path that is (e.g. another build of the same program); otherwise the
    /// profile's default.
    /// </summary>
    public static string DefaultHere(Profile p, ProfileField f, Func<string, bool>? exists = null)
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

    /// <summary>The profile's fields with their defaults for this PC, for the companion's form.</summary>
    public static List<ProfileField> FieldsHere(Profile p) =>
        p.Fields.Select(f => new ProfileField { Id = f.Id, Label = f.Label, Kind = f.Kind, Default = DefaultHere(p, f) }).ToList();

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
            Placement = p.List.Placement.Select(r => new PlacementRule { Pattern = r.Pattern, Target = Fill(r.Target, fields) }).ToList(),
            Profile = p.Id,
            ProfileFields = fields,
            ProfileRecipeHash = Hash(recipe),
        };
        lib.Lists.Add(list);
        AddTables(lib, list, p, null);
        return list;
    }

    /// <summary>
    /// An existing game (list) starts following a profile. Its recipe stays as it is: if it differs from the profile's,
    /// the profile's is only offered (RecipeDiffers).
    /// </summary>
    public static void Link(LibraryData lib, GameList list, Profile p, IReadOnlyDictionary<string, string>? given)
    {
        list.Profile = p.Id;
        list.ProfileFields = FieldsFor(p, given);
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

    /// <summary>Brings a list up to date with its profile: its corrections, new tables, and the launch setup if the user never changed it.</summary>
    public static ProfileSyncResult Sync(LibraryData lib, GameList list, Profile p, DateTime nowUtc)
    {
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
        return new ProfileSyncResult(list.Name, AddTables(lib, list, p, nowUtc), recipeUpdated, corrected);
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
                if (r.Added.Count > 0 || r.RecipeUpdated || r.Corrected.Count > 0) results.Add(r);
            }
        return results;
    }

    /// <summary>Is the game installed here: one of the profile's Detect paths (fields filled with defaults) exists.</summary>
    public static bool Found(Profile p)
    {
        var fields = FieldsFor(p, null);
        return p.Detect.Any(d => { var path = Environment.ExpandEnvironmentVariables(Fill(d, fields)); return File.Exists(path) || Directory.Exists(path); });
    }
}
