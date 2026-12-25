using Multiball.Core;
using Multiball.Launch;

namespace Multiball.App;

// Finding tables again while the wheel runs: when a game ends, and every two minutes while the wheel shows and is not used,
// the lists' folders are listed on a worker thread and the result is applied here, on the main thread. A table that
// was copied in shows without a restart, and one that was renamed or moved keeps its plays, playlists and pictures.
static partial class Program
{
    static Task<ScanListing>? _rescan;
    /// <summary>Counts what makes a listing in flight out of date: a scan made at once, file work from the companion.</summary>
    static int _scanEpoch;
    static int _rescanEpoch;
    /// <summary>
    /// When the folders were last listed for a scan in the background. While the wheel shows and nobody uses it, they
    /// are listed again this long after, so a table another program copies in appears on an untouched wheel.
    /// </summary>
    static double _rescanAt = double.NegativeInfinity;
    const double RescanIdleSeconds = 120;
    /// <summary>Games that followed their file since the start, old id to new: what was remembered under the old id follows.</summary>
    static readonly Dictionary<string, string> _movedIds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Not during a test start (--test), a picture run, a test launch or file work from the companion.</summary>
    static bool RescanAllowed => _test == null && _batch == null && !FileWorkBusy && _waiting.Count == 0 && _trial is null or { Phase: "done" };

    /// <summary>
    /// Scans now, on the main thread: at the start and after changes made from the companion.
    /// <paramref name="leaveSettling"/>: a new file changed in the last seconds is left for the next scan (it may still
    /// be being copied); not for files Multiball has just placed itself.
    /// </summary>
    static ScanChanges ScanNow(bool leaveSettling = false)
    {
        _scanEpoch++;
        var listing = Library.Enumerate(_lib.ScanSources(), leaveSettling ? DateTime.UtcNow : null);
        var changes = WithProfilePlaylists(_lib.Apply(listing));
        NoteUnreachable(listing);
        FollowMoves(changes);
        return changes;
    }

    static void NoteUnreachable(ScanListing listing)
    {
        foreach (var folder in listing.Unreachable) Log.Info($"library: {folder} could not be reached; its tables are left as they are");
    }

    /// <summary>Starts listing the folders on a worker thread, unless that is going on or must wait.</summary>
    static void RequestRescan()
    {
        if (_rescan != null || !RescanAllowed) return;
        var sources = _lib.ScanSources();
        if (sources.Count == 0) return;
        _rescanEpoch = _scanEpoch;
        _rescanAt = Now;
        var now = DateTime.UtcNow;
        _rescan = Task.Run(() => Library.Enumerate(sources, now));
    }

    /// <summary>Every frame: starts the idle scan, and applies a listing that is ready.</summary>
    static void TickRescan()
    {
        if (_rescan == null)
        {
            // Not while a game runs, the wheel is hidden or a menu is open (IdleFor). A scan that finds nothing new
            // saves and redraws nothing.
            if (Now - _rescanAt >= RescanIdleSeconds && IdleFor(RescanIdleSeconds)) RequestRescan();
            return;
        }
        if (!_rescan.IsCompleted) return;
        var task = _rescan;
        _rescan = null;
        if (!task.IsCompletedSuccessfully)
        {
            Log.Warn($"tables not looked for again: {task.Exception?.GetBaseException().Message}");
            return;
        }
        // Something else changed the library or its files meanwhile, or a game runs: this listing is out of date. The
        // next return to the wheel looks again.
        if (_rescanEpoch != _scanEpoch || !RescanAllowed || _launcher.State != LaunchState.Idle || _hidden) return;
        _scanEpoch++;
        var changes = WithProfilePlaylists(_lib.Apply(task.Result));
        NoteUnreachable(task.Result);
        if (!changes.Any)
        {
            if (changes.Stamped) SaveLibrary();
            return;
        }
        FollowMoves(changes);
        Log.Info($"library: {changes.Added} new, {changes.Missing} missing, {changes.Returned} back, {changes.Moved.Count} moved{(changes.Playlists > 0 ? $", {changes.Playlists} playlist file(s) changed" : "")}");
        SaveLibrary();
        Refresh();
        if (changes.Moved.Count > 0) SaveWheelState(); // the wheel's game is remembered by its id
    }

    /// <summary>After a scan, the playlists that come with the games' profiles hold the tables the lists have now.</summary>
    static ScanChanges WithProfilePlaylists(ScanChanges changes) =>
        changes with { Playlists = changes.Playlists + ProfileSync.MatchPlaylists(_lib.Data, ProfileUpdates.Current) };

    /// <summary>Whatever remembers a game by its id follows a game that moved.</summary>
    static void FollowMoves(ScanChanges changes)
    {
        foreach (var (from, to) in changes.Moved)
        {
            static bool Is(string? id, string other) => id != null && id.Equals(other, StringComparison.OrdinalIgnoreCase);
            Log.Info($"library: {_lib.GetGame(to)?.Name ?? to} moved, and keeps its plays, playlists and pictures ({from} is now {to})");
            foreach (var kv in _movedIds.Where(kv => Is(kv.Value, from)).ToList()) _movedIds[kv.Key] = to;
            _movedIds[from] = to;
            _movedIds.Remove(to);
            if (Is(_lastGameId, from)) _lastGameId = to;
            foreach (var kv in _lastGameIn.Where(kv => Is(kv.Value, from)).ToList()) _lastGameIn[kv.Key] = to;
            if (_batch is { } b)
                for (int i = 0; i < b.Ids.Count; i++)
                    if (Is(b.Ids[i], from)) b.Ids[i] = to;
            if (_trial is { } t && Is(t.GameId, from)) _trial = t with { GameId = to };
            foreach (var (_, request) in _waiting)
                if (Is(request.GameId, from)) request.GameId = to;
            for (int i = 0; i < _jobs.Count; i++)
                if (Is(_jobs[i].GameId, from)) _jobs[i] = _jobs[i] with { GameId = to };
            if (_seenProblems.Remove("game:" + from)) _seenProblems.Add("game:" + to);
        }
    }

    /// <summary>The id a remembered game has now.</summary>
    static string? Followed(string? id) => id != null && _movedIds.TryGetValue(id, out var now) ? now : id;
}
