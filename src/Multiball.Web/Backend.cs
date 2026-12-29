using Multiball.Core;
using System.Collections.Concurrent;

namespace Multiball.Web;

/// <summary>
/// What the companion can see and do; implemented by the app, which owns the library and the launcher. Every call
/// may come from a web server thread; the app runs it on its own main thread (see <see cref="MainThread"/>).
/// Errors come back as a message (null = done).
/// </summary>
public interface ICompanionBackend
{
    Task<StatusDto> Status();
    Task<LibraryDto> Library();
    Task<string?> UpdateGame(string id, GamePatch patch);
    Task<string?> UpdateList(string id, ListPatch patch);
    /// <summary>How the cabinet presents lists and playlists.</summary>
    Task<string?> SetWheel(WheelLayout layout);
    /// <summary>Deletes a captured still so it is taken again on the next play.</summary>
    Task<string?> Retake(string id, string type);
    /// <summary>Orders "lists" or "playlists" by id.</summary>
    Task<string?> Order(string what, List<string> ids);
    Task<(string? Error, string? Id)> SavePlaylist(string? id, PlaylistDto playlist);
    Task<string?> DeletePlaylist(string id);
    /// <summary>The playlist as a file for another cabinet; null when there is no such playlist.</summary>
    Task<PlaylistFile?> ExportPlaylist(string id);
    /// <summary>Adds a playlist from a file, matched to this cabinet's tables.</summary>
    Task<PlaylistImport> ImportPlaylist(PlaylistFile file);
    /// <summary>Writes the playlist's file into its game's tables folder (again: over the file it wrote before). Path: where.</summary>
    Task<(string? Error, string? Path)> SavePlaylistToFolder(string id);
    /// <summary>Makes a copy that can be edited (of a playlist that comes from a file). Id: the copy's.</summary>
    Task<(string? Error, string? Id)> CopyPlaylist(string id);
    Task<ProblemsDto> Problems();
    Task MarkProblemsSeen();
    Task<string?> ShowAgain(string gameId);
    Task<ProblemsDto> RunHealth();
    /// <summary>A WebP image of the game's media of this type, at most this wide; null when there is none.</summary>
    Task<byte[]?> Thumbnail(string gameId, string type, int width);
    Task<string> WriteReport();
    /// <summary>close-game, restart-multiball, restart, shutdown.</summary>
    Task<string?> Action(string name);
    /// <summary>Shows a pairing code on the cabinet's screens.</summary>
    void ShowPairingCode(string code, DateTime expiresUtc);

    // Game setup and files
    Task<PlanDto> Plan(PlanRequest request);
    Task<CommitResult> Commit(PlanRequest request);
    Task<string?> AddRule(string listId, PlacementRuleDto rule);
    Task<string?> DeleteRule(string listId, int index);
    Task<GameFilesDto?> GameFiles(string gameId);
    /// <summary>What a Visual Pinball table is, and its game on the Virtual Pinball Spreadsheet; null for other games.</summary>
    Task<TableAboutDto?> TableAbout(string gameId);
    /// <summary>The Visual Pinball tables the spreadsheet may list a newer version of, without those the user has already.</summary>
    Task<List<NewerDto>> NewerTables();
    /// <summary>The score competitions PinBot says are running, when it is on this PC.</summary>
    Task<CompetitionsDto> Competitions();
    /// <summary>The user has this listed version already (null: not after all): it is not shown as newer again.</summary>
    Task<string?> HaveVersion(string gameId, string? version);
    /// <summary>The full path of a file the game owns (for download), or null.</summary>
    Task<string?> GameFilePath(string gameId, string path);
    Task<string?> RemoveGameFile(string gameId, string path);
    Task<string?> RemoveGame(string gameId, bool missing = false);
    Task<string?> TestLaunch(string gameId);
    Task<List<ArchiveEntryDto>> Archive();

    // Picture runs (System → Pictures on the cabinet)
    /// <summary>The wheels a run can work on, with how many tables miss pictures.</summary>
    Task<List<PictureScopeDto>> PictureScopes();
    Task<string?> StartPictures(string scopeId, bool all);
    Task<string?> StopPictures();

    // Game profiles
    Task<List<ProfileDto>> Profiles();
    /// <summary>A new game (list) from a profile: Profile, optional Name and Fields.</summary>
    Task<string?> AddFromProfile(ProfileUse use);
    /// <summary>Adds every profile's game that is found on this PC and not yet added, with the values found. Returns their names.</summary>
    Task<List<string>> AddFoundProfiles();
    /// <summary>A game set up by hand (no profile): see CustomGames.</summary>
    Task<string?> AddCustom(CustomGameSpec spec);
    /// <summary>A game's launch setup and entry source, to edit (null: no such game).</summary>
    Task<ListSetup?> ListSetup(string listId);

    // Controls: which keys and controller buttons make each cabinet button.
    Task<ControlsDto> Controls();
    /// <summary>Control options that are not buttons (a gamepad closing games).</summary>
    Task<string?> SetControlOptions(ControlOptionsDto options);
    /// <summary>The cabinet waits for the next key or button pressed and adds it to this button.</summary>
    Task<string?> LearnControl(string button);
    Task<string?> RemoveControl(string button, string input);
    Task<string?> ResetControls();

    // Screens: which monitor is the playfield, backglass and score display (cabinet mode).
    Task<ScreensDto> Screens();
    /// <summary>Gives a role a monitor (device path), or none (null); restarts Multiball Launcher.</summary>
    Task<string?> SetScreen(string role, string? devicePath);
    Task<string?> SetScreenRotation(int degrees);
    Task<string?> IdentifyScreens();
    Task<string?> FindScreensAgain();
    Task<string?> SetScreenOptions(ScreenOptionsDto options);
    Task<string?> RememberScreenSettings();
    Task<string?> SaveListSetup(string listId, ListSetup setup);
    /// <summary>Takes a game (list) and its tables out of Multiball; no files are deleted.</summary>
    Task<string?> RemoveList(string listId);
    /// <summary>An existing game follows a profile (Profile null: stops following).</summary>
    Task<string?> LinkProfile(string listId, ProfileUse use);
    /// <summary>The game takes its profile's current launch setup.</summary>
    Task<string?> UseProfileSetup(string listId);

    // Updates
    Task<UpdateDto> Update();
    /// <summary>"stable", "early" or "off".</summary>
    Task<string?> SetUpdateRing(string ring);
    /// <summary>Start in cabinet mode when Windows signs in, or not (an installed copy only).</summary>
    Task<string?> SetStartWithWindows(bool on);
    /// <summary>Starts a check now and returns the state.</summary>
    Task<UpdateDto> CheckUpdates();
    Task<string?> RestoreArchive(string id);
    Task<string?> DeleteArchive(string id);
}

public sealed class PlanRequest
{
    /// <summary>A new game in this list…</summary>
    public string? List { get; set; }
    /// <summary>…or files for this existing game.</summary>
    public string? GameId { get; set; }
    public List<string> Uploads { get; set; } = new();
    /// <summary>For a new game: the folder (below the list's source folder) its own folder goes in.</summary>
    public string? Parent { get; set; }
    public string? Name { get; set; }
    public string? Manufacturer { get; set; }
    public int? Year { get; set; }
    public string? Rom { get; set; }
    /// <summary>
    /// For an existing table given a table file with another name: keep the old table and add the new file as a table
    /// of its own. False (the default): the new file replaces the old one, and the table keeps its history.
    /// </summary>
    public bool KeepOldTable { get; set; }
    /// <summary>
    /// For an existing table given a new table file: its pictures go to the archive and are taken again on the next
    /// play (a new version often looks different). Null: the default, on.
    /// </summary>
    public bool? NewPictures { get; set; }
}

public sealed record PlanItem(string Key, string Name, long Size, string? Pattern, string? Destination, bool Replaces, bool Skip, bool Unknown, bool Main);

public sealed record PlanDto(
    string? Error, bool IsNew, string? GameId, string? List, string? Name, string? Manufacturer, int? Year, string? Rom,
    string? GameFolder, string? Parent, List<string> Parents, List<PlanItem> Items, List<string> Targets, bool GameRunning,
    /// <summary>An existing table's file that a new table file under another name replaces (or would, with KeepOldTable).</summary>
    string? OldTable = null, bool KeepOldTable = false,
    /// <summary>The old table's own files (backglass, settings...) renamed to go with the new table file.</summary>
    List<string>? Renamed = null,
    /// <summary>The old version's script beside the table: it goes to the archive, or it would run instead of the new version's own.</summary>
    string? OldScript = null,
    /// <summary>A new table file for a table with pictures: whether they are taken again (asked only then).</summary>
    bool HasPictures = false, bool NewPictures = false,
    /// <summary>A new table gets a folder of its own (false: it goes next to the other tables, in GameFolder).</summary>
    bool OwnFolder = true);

public sealed record CommitResult(string? Error, bool Queued, string? GameId, int Placed, int Archived);

/// <param name="IfExists">the rule only counts when this path is there (null: always)</param>
public sealed record PlacementRuleDto(string Pattern, string Target, string? IfExists = null);

public sealed record GameFileDto(string Path, string Name, long Size, DateTime Modified, bool Outside);

public sealed record GameFilesDto(string GameId, string Name, string? Folder, bool OwnFolder, List<GameFileDto> Files);

/// <param name="Game">null: not found on the spreadsheet, or it could not be reached</param>
/// <param name="Have">the user said that they have the version that may be newer</param>
public sealed record TableAboutDto(TableInfo Installed, SheetGame? Game, bool Have = false);

public sealed record NewerDto(string Id, string Version, string Yours);

public sealed record HaveDto(string? Version);

/// <param name="PinBot">PinBot is on this PC; without it the page has no tab for it</param>
public sealed record CompetitionsDto(bool PinBot, List<CompetitionDto> Items);

/// <param name="When">how long is left, or how long ago it ended</param>
/// <param name="Games">the tables here it is played on</param>
public sealed record CompetitionDto(long Id, string Kind, string Title, bool Over, string When, int Players, List<GameRef> Games, List<StandingDto> Rows);

public sealed record StandingDto(string Rank, string Name, string Score, bool Mine);

public sealed record ArchiveEntryDto(string Id, DateTime At, string Reason, long Size, List<string> Files);

public sealed record JobDto(string Id, string What, string State, string? Message, string? GameId, DateTime At);

public sealed record TestDto(string GameId, string Name, string Phase, double? WindowAfter, bool? Clean, string? Message, DateTime At);

public sealed record StatusDto(
    string Version, string Cabinet, string Address, DateTime StartedAt,
    string State, GameRef? Game, DateTime? GameSince, string? PendingAction,
    int Games, int Lists, int Unseen, int NeedsUser, bool PowerActions,
    List<JobDto> Jobs, TestDto? Test, BatchDto? Pictures = null);

/// <param name="At">1-based number of the table being worked on</param>
public sealed record BatchDto(string Scope, int At, int Total, string? Current, int WithPictures, int Problems, bool Stopping);

public sealed record PictureRunRequest(string? Scope, bool All);

public sealed record PictureScopeDto(string Id, string Name, int Tables, int Missing);

public sealed record GameRef(string Id, string Name);

/// <param name="Installed">false when running from a build folder (no updates)</param>
/// <param name="Ready">a downloaded version waiting for an idle wheel</param>
/// <param name="Available">the newest newer version the feed lists</param>
/// <param name="Message">the last outcome, for people</param>
/// <param name="Problem">the last update that failed here</param>
/// <param name="StartsWithWindows">it starts in cabinet mode when Windows signs in</param>
public sealed record UpdateDto(string Version, string Ring, bool Installed, bool Checking, string? Ready, string? Available, DateTime? LastCheck, string? Message, string? Problem, bool StartsWithWindows = false);

public sealed class UpdateRingDto { public string? Ring { get; set; } public bool? StartWithWindows { get; set; } }

public sealed record LibraryDto(List<ListDto> Lists, List<GameDto> Games, List<PlaylistDto> Playlists, WheelLayout Wheel);

/// <param name="Profile">the profile it follows (id), null: none</param>
/// <param name="ProfileName">that profile's name, or null when this cabinet does not have it</param>
/// <param name="NewTables">"show" or "hide": tables a profile update brings</param>
/// <param name="ProfileDiffers">its launch setup is not the profile's current one (offer it)</param>
public sealed record ListDto(string Id, string Name, bool Hidden, int Count, bool Capture, bool CanAdd, List<PlacementRuleDto> Placement, List<Helper> Helpers, bool InAttract,
    string? Profile = null, string? ProfileName = null, string NewTables = "show", bool ProfileDiffers = false, Dictionary<string, string>? ProfileFields = null);

/// <param name="Found">the game looks installed here</param>
/// <param name="UsedBy">names of the games (lists) that follow it</param>
/// <param name="Tables">the profile's tables; where they are files, how many the folders found on this PC hold now</param>
/// <param name="TablesIn">where the tables are files: the folders they were counted in</param>
public sealed record ProfileDto(string Id, string Name, string Description, bool Found, int Tables, List<FoundField> Fields, List<string> UsedBy, string? TablesIn = null);

/// <param name="Learning">the button the cabinet is waiting to learn, or null</param>
/// <param name="PadExitInGames">gamepads are read during games, and holding their Exit closes the game</param>
/// <param name="PadExitName">that button's name on the pad used last ("View", "Share"...)</param>
/// <param name="ExitTap">a tap of Exit closes a game (off: Exit must be held, and a tap is the game's)</param>
/// <param name="CaptureKey">the key or controller button that takes a table's pictures during a game; Learning is "Capture" while it is learned</param>
public sealed record ControlsDto(List<ControlDto> Buttons, List<string> Connected, string? Learning, bool PadExitInGames, string PadExitName, bool ExitTap,
    string CaptureKey);
/// <summary>The options to change; those left out stay as they are.</summary>
public sealed record ControlOptionsDto(bool? PadExitInGames, bool? ExitTap);
public sealed record ControlDto(string Id, string Name, List<InputDto> Inputs);

/// <param name="Rotation">how the wheel is turned on the playfield, in degrees</param>
/// <param name="Desktop">desktop mode: one window, no screens to set</param>
/// <param name="Restore">a screen's resolution and refresh rate are put back when Windows or a game changed them</param>
public sealed record ScreensDto(List<ScreenRoleDto> Roles, List<DisplayDto> Displays, int Rotation, bool Desktop, bool Restore);
public sealed record ScreenOptionsDto(bool? Restore);
/// <param name="DevicePath">the monitor that has the role (null: none)</param>
/// <param name="Connected">that monitor is connected now</param>
public sealed record ScreenRoleDto(string Id, string Name, string? DevicePath, string? MonitorName, bool Connected);
public sealed record DisplayDto(string DevicePath, string Name, int Width, int Height, double RefreshHz);
public sealed record ScreenChoiceDto(string? DevicePath);
public sealed record RotationDto(int Degrees);
public sealed record InputDto(string Name, string Label);

public sealed record ProfileUse(string? Profile, string? Name, Dictionary<string, string>? Fields);

public sealed record GameDto(
    string Id, string List, string Name, string? Manufacturer, int? Year, bool Hidden, bool Favorite,
    bool AutoHidden, bool Missing, bool NoCapture, int Plays, DateTime? LastPlayed, bool HasPicture, string? File, bool PlaylistsOnly, int? CaptureDelay, int ListCaptureDelay,
    /// <summary>The game's own helper programs; null: it uses its list's.</summary>
    List<Helper>? Helpers,
    /// <summary>A profile update brought it lately.</summary>
    bool New = false);

public sealed class PlaylistDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? List { get; set; }
    /// <summary>Badge color "#rrggbb" while the playlist is shown; null or "": none.</summary>
    public string? Color { get; set; }
    /// <summary>null follows the list, true always, false never.</summary>
    public bool? InAttract { get; set; }
    /// <summary>The playlist the cursor starts on when its game's playlists open. Saving: null leaves it as it is.</summary>
    public bool? StartHere { get; set; }
    /// <summary>Turned off: not on the cabinet's menus. Saving: null leaves it as it is.</summary>
    public bool? Off { get; set; }
    public List<string> Games { get; set; } = new();
    /// <summary>Its name and tables are not the cabinet's to change: they follow a file in its game's tables folder, or the game's profile.</summary>
    public bool ReadOnly { get; set; }
    /// <summary>Where a ReadOnly playlist comes from: "file" (a file in the tables folder) or "profile" (it comes with the game).</summary>
    public string? Source { get; set; }
    /// <summary>The file it comes from (ReadOnly), or the file in the tables folder it was last saved to; null: neither.</summary>
    public string? File { get; set; }
}

public sealed class GamePatch
{
    public string? Name { get; set; }
    public string? Manufacturer { get; set; }
    public int? Year { get; set; }
    public bool? Hidden { get; set; }
    public bool? Favorite { get; set; }
    public bool? NoCapture { get; set; }
    public bool? PlaylistsOnly { get; set; }
    /// <summary>Capture delay in seconds; 0 goes back to the list's.</summary>
    public int? CaptureDelay { get; set; }
    /// <summary>The game's own helper programs (an empty list: none). Ignored when UseListHelpers is set.</summary>
    public List<Helper>? Helpers { get; set; }
    /// <summary>Go back to the list's helper programs.</summary>
    public bool UseListHelpers { get; set; }
    /// <summary>True clears the year/manufacturer when the value is empty (otherwise null means "unchanged").</summary>
    public bool ClearEmpty { get; set; }
}

public sealed class ListPatch
{
    public bool? Hidden { get; set; }
    public string? Name { get; set; }
    public bool? Capture { get; set; }
    public bool? InAttract { get; set; }
    /// <summary>Programs to run alongside every game of the list.</summary>
    public List<Helper>? Helpers { get; set; }
    /// <summary>"show" or "hide": tables a profile update brings.</summary>
    public string? NewTables { get; set; }
}

/// <param name="MissingIn">the list whose game files are missing, when that is the problem: the page offers to remove them</param>
public sealed record ProblemDto(string Key, string Kind, string Title, string Detail, DateTime? At, bool Seen, string? GameId, string? MissingIn = null, bool EmptyArchive = false);

public sealed record HealthItemDto(string Area, string Status, string Message);

public sealed record ProblemsDto(List<ProblemDto> Problems, List<HealthItemDto> Health, DateTime? HealthAt);

/// <summary>Runs work queued from other threads on the app's main thread, which calls <see cref="Pump"/> every frame.</summary>
public sealed class MainThread
{
    readonly ConcurrentQueue<Action> _queue = new();

    public Task<T> Run<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Enqueue(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception e) { tcs.SetException(e); }
        });
        return tcs.Task;
    }

    public Task Run(Action work) => Run(() => { work(); return true; });

    /// <summary>Work is queued for the next <see cref="Pump"/>.</summary>
    public bool HasWork => !_queue.IsEmpty;

    public void Pump()
    {
        for (int i = 0; i < 50 && _queue.TryDequeue(out var a); i++) a();
    }
}
