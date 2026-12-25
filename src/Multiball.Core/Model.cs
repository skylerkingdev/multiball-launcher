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
    /// <summary>Not used any more. It stays because a recipe's hash is taken with it and installed older versions read it.</summary>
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
    /// <summary>Programs to run with this game instead of its list's (an empty list: none).</summary>
    public List<Helper>? Helpers { get; set; }
}

/// <summary>
/// A program that runs alongside a game (e.g. a feedback or lighting tool): started before the game, and closed after
/// it unless it was already running or KeepRunning is set. Placeholders like {Name} or {Table} come from the game.
/// </summary>
public sealed class Helper
{
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string? WorkingDirectory { get; set; }
    /// <summary>Leave it running after the game (it is never closed by Multiball Launcher).</summary>
    public bool KeepRunning { get; set; }
    /// <summary>Optional program to run to close it nicely (e.g. a "quit" command); otherwise its windows are asked to close.</summary>
    public string? CloseTarget { get; set; }
    public string CloseArguments { get; set; } = "";
    /// <summary>Seconds to wait for it to close before it is ended.</summary>
    public int CloseTimeout { get; set; } = 5;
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
    /// <summary>Programs to run alongside every game of this list (a game can replace them).</summary>
    public List<Helper> Helpers { get; set; } = new();
    public List<FolderSource> Sources { get; set; } = new();
    /// <summary>Capture a still for each screen the first time a game without one is played. Off unless the user turns it on.</summary>
    public bool Capture { get; set; }
    /// <summary>Seconds after the game window appears before the first capture frame.</summary>
    public int CaptureDelay { get; set; } = 12;
    public bool Hidden { get; set; }
    /// <summary>Where uploaded files go, by name pattern; first match wins. Unmatched files are asked about once.</summary>
    public List<PlacementRule> Placement { get; set; } = new();
    /// <summary>Its games cycle in attract mode, unless a playlist they are in says otherwise.</summary>
    public bool InAttract { get; set; } = true;
    /// <summary>The profile this game follows (see Profiles.cs): its table list keeps this list's tables up to date,
    /// and its launch setup replaces the recipe while the user has not changed it. Null: none.</summary>
    public string? Profile { get; set; }
    /// <summary>The values filled in for the profile's fields (program and tables folders...).</summary>
    public Dictionary<string, string> ProfileFields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// The profile fields whose value was found on this PC, not filled in by the owner. Such a value is looked for
    /// again when its file or folder is gone. Null: not noted yet (a list from before this was kept).
    /// </summary>
    public List<string>? ProfileFound { get; set; }
    /// <summary>Hash of the profile's launch setup last taken; the recipe is still the user's own while it matches.</summary>
    public string? ProfileRecipeHash { get; set; }
    /// <summary>Hash of the profile's placement rules last taken; the rules follow the profile while they still match.
    /// Null: never taken (a list from before rules followed, or rules of the owner's own).</summary>
    public string? ProfilePlacementHash { get; set; }
    /// <summary>
    /// The profile's playlists this list was offered (their ids in the profile), whether they were added, left out
    /// because the list had a playlist of that name, or removed since: none of them comes a second time. Null: none yet.
    /// </summary>
    public List<string>? ProfilePlaylists { get; set; }
    /// <summary>
    /// The programs this list was offered by its profile: name, and the program file it had then. Each is added once:
    /// one the owner removed does not come back, and one still at that place follows it when it moves.
    /// "": the owner set that program up themselves, or did not want it. Null: none yet.
    /// </summary>
    public Dictionary<string, string>? ProfileHelpers { get; set; }
    /// <summary>Tables a profile update brings: "show" on the wheel, or "hide" until turned on.</summary>
    public string NewTables { get; set; } = "show";
}

/// <summary>
/// A file placement rule: files matching Pattern ("*.zip", several separated by ';') go to Target, a folder that may
/// use {GameFolder} (the game's own folder), {Rom}, {Name} and the game's values. An empty Target means "skip".
/// With IfExists the rule only counts when that path (same placeholders) is there; the first rule whose pattern
/// matches and whose condition holds wins.
/// </summary>
public sealed class PlacementRule
{
    public string Pattern { get; set; } = "";
    public string Target { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? IfExists { get; set; }
}

/// <summary>Captured still types, one per screen role.</summary>
public static class MediaTypes
{
    public const string Playfield = "Playfield", Backglass = "Backglass", ScoreDisplay = "ScoreDisplay";
    public static readonly string[] Screens = { Playfield, Backglass, ScoreDisplay };

    /// <summary>A screen or picture type as it is written for people ("Score display").</summary>
    public static string Text(string type) => type.Equals(ScoreDisplay, StringComparison.OrdinalIgnoreCase) ? "Score display" : type;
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
    public bool Hidden { get; set; }
    public bool Favorite { get; set; }
    /// <summary>Per-game recipe overrides, e.g. a longer StartTimeout. Unset fields keep the recipe's value.</summary>
    public RecipeOverride? Override { get; set; }
    /// <summary>Set when a folder source no longer finds the file; kept so stats and edits survive a moved file.</summary>
    public bool Missing { get; set; }
    /// <summary>The file's size and time as the last scan saw them: a moved or renamed file is recognized by them.</summary>
    public string? Stamp { get; set; }
    /// <summary>Never capture stills for this game.</summary>
    public bool NoCapture { get; set; }
    /// <summary>Seconds after the table has loaded before its pictures are taken; null: the list's CaptureDelay.</summary>
    public int? CaptureDelay { get; set; }
    /// <summary>Left out of its list's All games but shown in the playlists it is in (e.g. FX tables also played in VPX).</summary>
    public bool PlaylistsOnly { get; set; }
    /// <summary>Files placed for this game outside its own folder (e.g. its ROM), so they can be listed and archived.</summary>
    public List<string> Files { get; set; } = new();
    /// <summary>When a profile update brought this table (shown as new for a while); null: it was there before.</summary>
    public DateTime? Added { get; set; }
}

public sealed class Playlist
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Null: playlist across all lists (e.g. Favorites).</summary>
    public string? List { get; set; }
    /// <summary>Badge color while this playlist is shown ("#rrggbb"); null: the near-black default.</summary>
    public string? Color { get; set; }
    /// <summary>True: its games join attract mode (on top of the lists with attract on). Null or false: it adds nothing
    /// (false was "never" before 0.9.5; a playlist no longer takes tables away).</summary>
    public bool? InAttract { get; set; }
    /// <summary>The playlist the cursor is on when its game's playlists open (one per list at most; none: "All games").
    /// Means nothing on a playlist across lists.</summary>
    public bool StartHere { get; set; }
    /// <summary>Turned off: kept with its games, but not on the cabinet's menus and adding nothing to attract mode.</summary>
    public bool Off { get; set; }
    /// <summary>Games picked from All games (a playlist adds to All games, it never takes away).</summary>
    public List<string> Games { get; set; } = new();
    /// <summary>
    /// For a playlist that comes from a file in a tables folder (its id starts with "file:"): that file. Its name and
    /// tables follow the file at every scan, and it cannot be edited. For a playlist made here: the file it was last
    /// saved to in its game's tables folder. Null: neither.
    /// </summary>
    public string? File { get; set; }
    /// <summary>The id written into this playlist's saved or exported file (a GUID): a file with it is this playlist, not another one.</summary>
    public string? FileId { get; set; }
}

public sealed class LibraryData
{
    public const int CurrentSchema = 1;
    public int SchemaVersion { get; set; } = CurrentSchema;
    public Dictionary<string, Recipe> Recipes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<GameList> Lists { get; set; } = new();
    public List<Game> Games { get; set; } = new();
    public List<Playlist> Playlists { get; set; } = new();
    /// <summary>How the cabinet presents lists and playlists (set from the companion).</summary>
    public WheelLayout Wheel { get; set; } = new();
}

/// <summary>
/// The cabinet's menus. The order of lists and playlists is the order in the library; these say what else shows.
/// </summary>
public sealed class WheelLayout
{
    /// <summary>"levels": what to play → its playlists → games. "single": one menu with lists and playlists together.</summary>
    public string Menus { get; set; } = "levels";
    /// <summary>What a list's own entry ("all its games") is called among its playlists.</summary>
    public string AllLabel { get; set; } = "All games";
    public bool Favorites { get; set; } = true;
    public bool RecentlyPlayed { get; set; } = true;
    public bool MostPlayed { get; set; } = true;
    /// <summary>"last": reopen the wheel used last. "top": start on the first menu.</summary>
    public string StartOn { get; set; } = "last";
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
