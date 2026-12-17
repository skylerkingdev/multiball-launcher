namespace Multiball.Core;

// Everything game-specific is data. The core never knows what a "VPX table" or "Pinball FX" is: a recipe says
// how to start, watch and close something, a list says where its games come from, a game supplies the values.

public sealed class Recipe
{
    /// <summary>Program, shortcut, URL or script to start. Placeholders like {File} or {Table} come from the game.</summary>
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string? WorkingDirectory { get; set; }
    /// <summary>Process to follow (file name, e.g. "PinballFX-Win64-Shipping.exe"); empty = the started process.</summary>
    public string? WatchProcess { get; set; }
    /// <summary>Seconds for the watched process to appear.</summary>
    public int StartTimeout { get; set; } = 60;
    /// <summary>Seconds between asking the game to close and forcing it.</summary>
    public int CloseTimeout { get; set; } = 4;
    /// <summary>Seconds a game window may stay "not responding" before it is ended.</summary>
    public int HangTimeout { get; set; } = 30;
    /// <summary>A game that ends sooner than this (seconds) with a non-zero exit code counts as a failed launch.</summary>
    public int MinRunTime { get; set; } = 5;
    /// <summary>Launch options chosen with a held Start; each sets placeholder values (e.g. Mode = Pro).</summary>
    public List<LaunchOption> Options { get; set; } = new();
    /// <summary>Default placeholder values (e.g. Mode = "").</summary>
    public Dictionary<string, string> Defaults { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Settings files to keep as they are (known-good copy restored before each launch).</summary>
    public List<string> ProtectedFiles { get; set; } = new();
}

public sealed class RecipeOverride
{
    public string? Target { get; set; }
    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public string? WatchProcess { get; set; }
    public int? StartTimeout { get; set; }
    public int? CloseTimeout { get; set; }
    public int? HangTimeout { get; set; }
    public int? MinRunTime { get; set; }
    public List<LaunchOption>? Options { get; set; }
    public Dictionary<string, string>? Defaults { get; set; }
    public List<string>? ProtectedFiles { get; set; }
}

public sealed class LaunchOption
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public Dictionary<string, string> Values { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Where a list's games come from: every file matching Pattern under Folder (recursive).</summary>
public sealed class FolderSource
{
    public string Folder { get; set; } = "";
    public string Pattern { get; set; } = "*.*";
    /// <summary>Folder names to skip (case-insensitive), e.g. backups.</summary>
    public List<string> Exclude { get; set; } = new();
}

public sealed class GameList
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Recipe { get; set; } = "";
    public List<FolderSource> Sources { get; set; } = new();
    /// <summary>Media file patterns, first match wins. Placeholders: {Type}, {Name}, {FileName}, {Folder}, plus game values.</summary>
    public List<string> Media { get; set; } = new();
    public bool Hidden { get; set; }
}

public sealed class Game
{
    /// <summary>Stable id: "list:path" for discovered games, "list:name" or a GUID for games added by hand.</summary>
    public string Id { get; set; } = "";
    public string List { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Manufacturer { get; set; }
    public int? Year { get; set; }
    /// <summary>Discovered file, if the game came from a folder source.</summary>
    public string? File { get; set; }
    /// <summary>Placeholder values for the recipe (e.g. Table = 181).</summary>
    public Dictionary<string, string> Values { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Tags { get; set; } = new();
    public bool Hidden { get; set; }
    public bool Favorite { get; set; }
    /// <summary>Per-game recipe overrides, e.g. a longer StartTimeout. Unset fields keep the recipe's value.</summary>
    public RecipeOverride? Override { get; set; }
    /// <summary>Set when a folder source no longer finds the file; kept so stats and edits survive a moved file.</summary>
    public bool Missing { get; set; }
}

public sealed class Playlist
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Null: playlist across all lists (e.g. Favorites).</summary>
    public string? List { get; set; }
    public List<string> Games { get; set; } = new();
    /// <summary>Rule instead of a fixed selection: games carrying this tag.</summary>
    public string? Tag { get; set; }
}

public sealed class LibraryData
{
    public const int CurrentSchema = 1;
    public int SchemaVersion { get; set; } = CurrentSchema;
    public Dictionary<string, Recipe> Recipes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<GameList> Lists { get; set; } = new();
    public List<Game> Games { get; set; } = new();
    public List<Playlist> Playlists { get; set; } = new();
}

public sealed class GameStats
{
    public int Plays { get; set; }
    public DateTime? LastPlayed { get; set; }
    public double PlaySeconds { get; set; }
    public int FailuresInARow { get; set; }
    public string? LastFailure { get; set; }
    public DateTime? LastFailureAt { get; set; }
    /// <summary>Hidden by the frontend after repeated failures (separate from the user's Hidden).</summary>
    public bool AutoHidden { get; set; }
}

public sealed class StatsData
{
    public int SchemaVersion { get; set; } = 1;
    public Dictionary<string, GameStats> Games { get; set; } = new();
}
