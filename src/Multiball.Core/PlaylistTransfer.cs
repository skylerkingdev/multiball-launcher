namespace Multiball.Core;

/// <summary>
/// A playlist as a file, to take to another cabinet: its settings and its tables by what identifies them anywhere
/// (name, maker, year, the table file's name), never by this cabinet's ids or paths.
/// </summary>
public sealed class PlaylistFile
{
    /// <summary>The format's version; also how a Multiball playlist file is recognized.</summary>
    public int MultiballPlaylist { get; set; } = 1;
    public string Name { get; set; } = "";
    public string? Color { get; set; }
    public bool? InAttract { get; set; }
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
    public string? Manufacturer { get; set; }
    public int? Year { get; set; }
    /// <summary>The table file's name only (no folder), when the table is a file.</summary>
    public string? File { get; set; }
}

/// <param name="Playlist">the playlist to add (not yet in the library), or null with Error</param>
/// <param name="Missing">the file's tables this cabinet does not have</param>
public sealed record PlaylistImport(Playlist? Playlist, int Matched, List<string> Missing, string? Error = null);

public static class PlaylistTransfer
{
    /// <summary>How a playlist file's name ends ("Williams.multiball-playlist.json").</summary>
    public const string FileSuffix = ".multiball-playlist.json";

    public static PlaylistFile Export(LibraryData lib, Playlist p)
    {
        var list = p.List == null ? null : lib.Lists.FirstOrDefault(l => l.Id.Equals(p.List, StringComparison.OrdinalIgnoreCase));
        var games = lib.Games.ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
        return new PlaylistFile
        {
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
    /// Matches a playlist file to this cabinet's tables: under the game that follows the same profile (or has the same
    /// name), each table by its file name, else its name and year, else its name (letters and digits only, any case).
    /// The playlist gets a new id and, if one of that name is already there, a name of its own.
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
        var picked = new List<string>();
        var missing = new List<string>();
        foreach (var fg in file.Games)
        {
            var free = pool.Where(g => !picked.Contains(g.Id)).ToList();
            var key = Key(fg.Name);
            var g = (fg.File == null ? null : free.FirstOrDefault(x => x.File != null && Path.GetFileName(x.File).Equals(fg.File, StringComparison.OrdinalIgnoreCase)))
                ?? free.FirstOrDefault(x => Key(x.Name) == key && fg.Year != null && x.Year == fg.Year)
                ?? free.FirstOrDefault(x => Key(x.Name) == key);
            if (g != null) picked.Add(g.Id);
            else missing.Add(fg.Year is { } y ? $"{fg.Name} ({y})" : fg.Name);
        }

        var name = file.Name.Trim();
        bool Taken(string n) => lib.Playlists.Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase) && string.Equals(p.List, list?.Id, StringComparison.OrdinalIgnoreCase));
        if (Taken(name))
        {
            var baseName = $"{name} (imported)";
            name = baseName;
            for (int n = 2; Taken(name); n++) name = $"{baseName} {n}";
        }
        var playlist = new Playlist
        {
            Id = NewId(lib, name),
            Name = name,
            List = list?.Id,
            Color = file.Color is { } c && System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$") ? c.ToLowerInvariant() : null,
            InAttract = file.InAttract,
            Games = picked,
        };
        return new(playlist, picked.Count, missing);
    }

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

    static string Key(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
