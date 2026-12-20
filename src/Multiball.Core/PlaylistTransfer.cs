using System.Text.Json;
using System.Text.Json.Serialization;

namespace Multiball.Core;

/// <summary>
/// A playlist as a file, to take to another cabinet: its settings and its tables by what identifies them anywhere
/// (name, maker, year, the table file's name), never by this cabinet's ids or paths.
/// </summary>
public sealed class PlaylistFile
{
    /// <summary>The format's version; also how a Multiball playlist file is recognized.</summary>
    public int MultiballPlaylist { get; set; } = 1;
    /// <summary>
    /// A GUID written when the file is saved: the same playlist whatever the file or the playlist is called later.
    /// Null in files from versions up to 0.9.55; such a file is known by its game and file name.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    public string? Color { get; set; }
    public bool? InAttract { get; set; }
    /// <summary>In a playlist that comes with a game's profile: it starts turned off on the cabinet. Not used elsewhere.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Off { get; set; }
    /// <summary>The game (list) it is under; null: across all games.</summary>
    public PlaylistFileList? List { get; set; }
    public List<PlaylistFileGame> Games { get; set; } = new();
}

public sealed class PlaylistFileList
{
    public string Name { get; set; } = "";
    /// <summary>The profile the game follows ("vpx", "pinball-fx"...): the same game on another cabinet, whatever it is called there.</summary>
    public string? Profile { get; set; }
}

public sealed class PlaylistFileGame
{
    public string Name { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Manufacturer { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Year { get; set; }
    /// <summary>The table file's name only (no folder), when the table is a file.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? File { get; set; }
    /// <summary>
    /// The table's code in its game (the Pinball FX family), in a playlist that comes with that game's profile. The
    /// name is always written too.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }
}

/// <param name="Playlist">the playlist to add (not yet in the library), or null with Error</param>
/// <param name="Missing">the file's tables this cabinet does not have</param>
public sealed record PlaylistImport(Playlist? Playlist, int Matched, List<string> Missing, string? Error = null);

public static class PlaylistTransfer
{
    /// <summary>How a playlist file's name ends ("Williams.multiball-playlist.json").</summary>
    public const string FileSuffix = ".multiball-playlist.json";

    /// <summary>How the id of a playlist that comes from a file in a tables folder starts.</summary>
    public const string FilePrefix = "file:";

    /// <summary>A playlist that comes from a file in a tables folder: it follows the file and cannot be edited.</summary>
    public static bool IsFromFile(Playlist p) => p.Id.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>How the id of a playlist that comes with a game's profile starts ("profile:list:id").</summary>
    public const string ProfilePrefix = "profile:";

    /// <summary>A playlist that comes with its game's profile: its name and tables follow the profile.</summary>
    public static bool IsFromProfile(Playlist p) => p.Id.StartsWith(ProfilePrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Its name and tables are not this cabinet's to change (a copy of it is).</summary>
    public static bool IsReadOnly(Playlist p) => IsFromFile(p) || IsFromProfile(p);

    static readonly JsonSerializerOptions FileJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>A playlist file's text as a playlist file; null when it is not one (or is from a newer version).</summary>
    public static PlaylistFile? Parse(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize<PlaylistFile>(json, FileJson);
            return file is { MultiballPlaylist: 1 } && !string.IsNullOrWhiteSpace(file.Name) ? file : null;
        }
        catch (JsonException) { return null; }
    }

    public static string ToJson(PlaylistFile file) => JsonSerializer.Serialize(file, FileJson);

    /// <summary>The file's id as it is compared and kept ("d" format, lower case); null when it has none or it is no GUID.</summary>
    public static string? IdOf(PlaylistFile file) => Guid.TryParse(file.Id, out var g) ? g.ToString("D") : null;

    public static PlaylistFile Export(LibraryData lib, Playlist p)
    {
        var list = p.List == null ? null : lib.Lists.FirstOrDefault(l => l.Id.Equals(p.List, StringComparison.OrdinalIgnoreCase));
        var games = lib.Games.ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
        return new PlaylistFile
        {
            // A playlist from a file keeps the file's id; one made here has the id it was saved with, if it was.
            Id = IsFromFile(p) ? (Guid.TryParse(p.Id[FilePrefix.Length..], out var g) ? g.ToString("D") : null) : IsFromProfile(p) ? null : p.FileId,
            Name = p.Name,
            Color = p.Color,
            InAttract = p.InAttract,
            List = list == null ? null : new PlaylistFileList { Name = list.Name, Profile = list.Profile },
            Games = p.Games.Where(games.ContainsKey).Select(id => games[id]).Select(g => new PlaylistFileGame
            {
                Name = g.Name,
                Manufacturer = g.Manufacturer,
                Year = g.Year,
                File = string.IsNullOrEmpty(g.File) ? null : Path.GetFileName(g.File),
            }).ToList(),
        };
    }

    /// <summary>
    /// Matches a file's tables to these games, each game once: a table by its file name, else its name and year, else
    /// its name (letters and digits only, any case). strictYear: a match by name alone must not contradict a year
    /// (a table and a game that both have one must have the same), as for playlists matched without anyone looking.
    /// codeOf: a game's code in its game, for entries that name a table by code; such an entry matches by its code
    /// only. Returns the ids in the file's order, and the file's tables that were not found.
    /// </summary>
    public static (List<string> Picked, List<string> Missing) Match(IReadOnlyList<Game> pool, PlaylistFile file, bool strictYear) =>
        Match(pool, file.Games, strictYear, null);

    public static (List<string> Picked, List<string> Missing) Match(IReadOnlyList<Game> pool, IReadOnlyList<PlaylistFileGame> entries, bool strictYear, Func<Game, string?>? codeOf)
    {
        var keys = pool.Select(g => Key(g.Name)).ToArray();
        var names = pool.Select(g => string.IsNullOrEmpty(g.File) ? null : Path.GetFileName(g.File)).ToArray();
        var taken = new bool[pool.Count];
        var picked = new List<string>();
        var missing = new List<string>();
        int First(Func<int, bool> fits)
        {
            for (int i = 0; i < pool.Count; i++)
                if (!taken[i] && fits(i)) return i;
            return -1;
        }
        foreach (var fg in entries)
        {
            var key = Key(fg.Name);
            bool coded = codeOf != null && !string.IsNullOrWhiteSpace(fg.Code);
            int at = coded ? First(i => fg.Code!.Equals(codeOf!(pool[i]), StringComparison.OrdinalIgnoreCase))
                : fg.File == null ? -1 : First(i => names[i] != null && names[i]!.Equals(fg.File, StringComparison.OrdinalIgnoreCase));
            if (at < 0 && !coded && fg.Year != null) at = First(i => keys[i] == key && pool[i].Year == fg.Year);
            if (at < 0 && !coded) at = First(i => keys[i] == key && (!strictYear || fg.Year == null || pool[i].Year == null || pool[i].Year == fg.Year));
            if (at >= 0) { taken[at] = true; picked.Add(pool[at].Id); }
            else missing.Add(fg.Year is { } y ? $"{fg.Name} ({y})" : fg.Name);
        }
        return (picked, missing);
    }

    /// <summary>
    /// Matches a playlist file to this cabinet's tables: under the game that follows the same profile (or has the same
    /// name), each table as <see cref="Match"/> does. The playlist gets a new id and, if one of that name is already
    /// there, a name of its own.
    /// </summary>
    public static PlaylistImport Import(LibraryData lib, PlaylistFile file)
    {
        if (file.MultiballPlaylist < 1 || string.IsNullOrWhiteSpace(file.Name))
            return new(null, 0, new(), "This is not a Multiball Launcher playlist file.");
        if (file.MultiballPlaylist > 1)
            return new(null, 0, new(), "This playlist file is from a newer Multiball Launcher: update this one first.");

        GameList? list = null;
        if (file.List is { } fl)
        {
            list = (fl.Profile == null ? null : lib.Lists.Where(l => fl.Profile.Equals(l.Profile, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(l => l.Name.Equals(fl.Name, StringComparison.OrdinalIgnoreCase)).FirstOrDefault())
                ?? lib.Lists.FirstOrDefault(l => l.Name.Equals(fl.Name, StringComparison.OrdinalIgnoreCase));
            if (list == null) return new(null, 0, new(), $"There is no {fl.Name} here: add that game first.");
        }

        var pool = lib.Games.Where(g => !g.Missing && (list == null || g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase))).ToList();
        var (picked, missing) = Match(pool, file, strictYear: false);

        var playlist = new Playlist
        {
            Id = "",
            Name = FreeName(lib, file.Name.Trim(), list?.Id, "imported"),
            List = list?.Id,
            Color = ColorOf(file),
            InAttract = file.InAttract,
            Games = picked,
        };
        playlist.Id = NewId(lib, playlist.Name);
        return new(playlist, picked.Count, missing);
    }

    /// <summary>
    /// A copy of a playlist that can be edited: the way to change one that comes from a file. Not yet in the library.
    /// </summary>
    public static Playlist Copy(LibraryData lib, Playlist p)
    {
        var name = FreeName(lib, p.Name, p.List, "copy");
        return new Playlist { Id = NewId(lib, name), Name = name, List = p.List, Color = p.Color, InAttract = p.InAttract, Games = p.Games.ToList() };
    }

    /// <summary>The name, or "name (why)", "name (why) 2"... when a playlist of the same game already has it.</summary>
    static string FreeName(LibraryData lib, string name, string? listId, string why)
    {
        bool Taken(string n) => lib.Playlists.Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase) && string.Equals(p.List, listId, StringComparison.OrdinalIgnoreCase));
        if (!Taken(name)) return name;
        var baseName = $"{name} ({why})";
        name = baseName;
        for (int n = 2; Taken(name); n++) name = $"{baseName} {n}";
        return name;
    }

    /// <summary>The file's color when it is one ("#rrggbb"), else none.</summary>
    public static string? ColorOf(PlaylistFile file) =>
        file.Color is { } c && System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$") ? c.ToLowerInvariant() : null;

    /// <summary>An id from the name, unused in the library ("williams", "williams-2"...).</summary>
    public static string NewId(LibraryData lib, string name)
    {
        var baseId = System.Text.RegularExpressions.Regex.Replace(
            new string(name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()), "-{2,}", "-").Trim('-');
        if (baseId.Length == 0) baseId = "playlist";
        var id = baseId;
        for (int n = 2; lib.Playlists.Any(x => x.Id == id); n++) id = $"{baseId}-{n}";
        return id;
    }

    /// <summary>
    /// Writes a playlist's file into a tables folder (file IO only, any thread) and returns where. It goes over the
    /// file it was saved to before when that is still there, so a renamed playlist keeps its file; else it is named
    /// after the playlist, and next to another playlist's file of that name it gets a number. Never left half-written.
    /// </summary>
    public static string SaveToFolder(string folder, string? savedBefore, PlaylistFile file)
    {
        string? IdAt(string path)
        {
            try { return Parse(File.ReadAllText(path)) is { } there ? IdOf(there) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
        var id = IdOf(file);
        string path;
        if (savedBefore != null && File.Exists(savedBefore) && id != null && IdAt(savedBefore) == id) path = savedBefore;
        else
        {
            var name = Placement.SafeName(file.Name);
            path = Path.Combine(folder, name + FileSuffix);
            for (int n = 2; File.Exists(path) && (id == null || IdAt(path) != id); n++) path = Path.Combine(folder, $"{name} ({n}){FileSuffix}");
        }
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, ToJson(file), new System.Text.UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
        return path;
    }

    static string Key(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
