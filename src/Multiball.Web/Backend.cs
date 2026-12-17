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
    Task<(string? Error, string? Id)> SavePlaylist(string? id, PlaylistDto playlist);
    Task<string?> DeletePlaylist(string id);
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
}

public sealed record StatusDto(
    string Version, string Cabinet, string Address, DateTime StartedAt,
    string State, GameRef? Game, DateTime? GameSince, string? PendingAction,
    int Games, int Lists, int Unseen, int NeedsUser, bool PowerActions, string? Toast);

public sealed record GameRef(string Id, string Name);

public sealed record LibraryDto(List<ListDto> Lists, List<GameDto> Games, List<PlaylistDto> Playlists);

public sealed record ListDto(string Id, string Name, bool Hidden, int Count, bool Capture);

public sealed record GameDto(
    string Id, string List, string Name, string? Manufacturer, int? Year, bool Hidden, bool Favorite,
    bool AutoHidden, bool Missing, bool NoCapture, int Plays, DateTime? LastPlayed, bool HasWheel, string? File);

public sealed class PlaylistDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? List { get; set; }
    public List<string> Games { get; set; } = new();
    public string? Tag { get; set; }
}

public sealed class GamePatch
{
    public string? Name { get; set; }
    public string? Manufacturer { get; set; }
    public int? Year { get; set; }
    public bool? Hidden { get; set; }
    public bool? Favorite { get; set; }
    public bool? NoCapture { get; set; }
    /// <summary>True clears the year/manufacturer when the value is empty (otherwise null means "unchanged").</summary>
    public bool ClearEmpty { get; set; }
}

public sealed class ListPatch
{
    public bool? Hidden { get; set; }
    public string? Name { get; set; }
    public bool? Capture { get; set; }
}

public sealed record ProblemDto(string Key, string Kind, string Title, string Detail, DateTime? At, bool Seen, string? GameId);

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

    public void Pump()
    {
        for (int i = 0; i < 50 && _queue.TryDequeue(out var a); i++) a();
    }
}
