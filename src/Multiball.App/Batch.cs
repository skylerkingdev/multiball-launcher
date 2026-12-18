using Multiball.Core;
using Multiball.Launch;
using Multiball.Web;
using SkiaSharp;

namespace Multiball.App;

// System → Pictures: a picture run over the wheel that is open (a game's tables or a playlist). Each table is
// started, its pictures are taken the way an automatic capture takes them, and it is closed; then the next. A run is
// not play: no play counts, and a table that fails is listed at the end instead of counting towards hiding it.
static partial class Program
{
    sealed class BatchRun
    {
        public required string Scope;
        public required List<string> Ids;
        public bool All;
        public int Index = -1, Started, WithPictures;
        public double NextAt, CloseAt;
        public bool CloseAsked, Stop;
        public string? Current;
        public readonly List<string> Failed = new();
    }

    static BatchRun? _batch;
    /// <summary>Rough time a table takes in a run: loading, the capture delay, 20 s of frames, closing.</summary>
    const double BatchSecondsPerTable = 45;
    /// <summary>Longest a table may run once its window is up; then it is closed whatever was taken.</summary>
    const double BatchMaxSeconds = 120;

    /// <summary>The wheel that is open, as a name and its tables that may have pictures.</summary>
    static (string Name, List<Game> Games) BatchScope()
    {
        if (_collections.Count == 0) return ("", new());
        var c = _collections[Math.Clamp(_col, 0, _collections.Count - 1)];
        return (ScopeName(c), BatchScope(c));
    }

    static List<Game> BatchScope(Collection c) => _lib.GamesIn(c).Where(g => !g.Missing && !g.NoCapture).ToList();

    static bool HasPictures(Game g) => MediaTypes.Screens.Any(t => _lib.FindCapture(g, t) != null);
    static bool MissingPictures(Game g) => _lib.CaptureNeeded(g, anyList: true).Count > 0;

    static string About(int tables)
    {
        var minutes = Math.Max(1, (int)Math.Round(tables * BatchSecondsPerTable / 60));
        return minutes < 90 ? $"about {minutes} minutes" : $"about {minutes / 60.0:0.#} hours";
    }

    static Menu PicturesMenu()
    {
        var (scope, games) = BatchScope();
        var missing = games.Where(MissingPictures).ToList();
        var have = games.Where(HasPictures).ToList();
        bool canRun = !_settings.Desktop && _lib.CaptureFolder != null;
        var items = new List<MenuItem>
        {
            new($"Take missing pictures  ({missing.Count} tables)", () => _menus.Add(BatchConfirm(scope, missing, all: false)), canRun && missing.Count > 0),
            new($"Retake all pictures  ({games.Count} tables)", () => _menus.Add(BatchConfirm(scope, games, all: true)), canRun && games.Count > 0),
            new($"Reset pictures  ({have.Count} tables)", () => _menus.Add(ResetConfirm(scope, have)), have.Count > 0),
            new("Back", null),
        };
        var m = new Menu("Pictures", items);
        m.Lines.Add($"For the wheel that is open, {scope}.");
        m.Lines.Add("Open another game or playlist first to work on that one.");
        return m;
    }

    static Menu BatchConfirm(string scope, List<Game> games, bool all)
    {
        var m = new Menu(all ? "Retake all pictures" : "Take missing pictures", new[]
        {
            new MenuItem("Back", null),
            new MenuItem("Start", () => { _menus.Clear(); StartBatch(scope, games, all); }),
        });
        m.Lines.Add($"{scope}: {games.Count} tables, {About(games.Count)}.");
        m.Lines.Add("Each table starts, its pictures are taken, and it closes again.");
        if (all) m.Lines.Add("Old pictures are replaced; a table that shows black keeps its old ones.");
        m.Lines.Add("Press Exit at any time to stop after the table that is running.");
        return m;
    }

    static Menu ResetConfirm(string scope, List<Game> games) => Menu.Confirm(
        $"Remove the pictures of {games.Count} tables in {scope}?", "Yes, reset them", () =>
        {
            foreach (var g in games) foreach (var t in MediaTypes.Screens) _lib.DeleteCapture(g, t);
            Log.Info($"utilities: pictures reset for {games.Count} tables in {scope}");
            Toast($"Pictures reset for {games.Count} tables; Take missing pictures takes new ones", error: false);
            _menus.Clear();
            Refresh();
            Changed("library");
        });

    /// <summary>Starts a run; null, or why it cannot start.</summary>
    static string? StartBatch(string scope, List<Game> games, bool all)
    {
        if (_batch != null) return "A picture run is already going.";
        if (_launcher.State != LaunchState.Idle) return "A game is running on the cabinet.";
        if (_settings.Desktop || _lib.CaptureFolder == null) return "Pictures are not taken in desktop mode.";
        if (games.Count == 0) return "No tables to work on.";
        if (_view == View.Attract) LeaveAttract();
        _menus.Clear();
        _batch = new BatchRun { Scope = scope, Ids = games.Select(g => g.Id).ToList(), All = all, NextAt = Now + 2 };
        Log.Info($"picture run started: {scope}, {games.Count} tables, {(all ? "all retaken" : "missing only")}");
        Changed("status");
        return null;
    }

    static void StopBatch(string why)
    {
        if (_batch is not { Stop: false } b) return;
        b.Stop = true;
        Log.Info($"picture run: stopping ({why})");
        Changed("status");
    }

    /// <summary>Every frame: start the next table when the last one is done; close a table once its frames are taken.</summary>
    static void TickBatch()
    {
        if (_batch is not { } b) return;
        if (_launcher.State == LaunchState.Idle)
        {
            if (b.Stop) { FinishBatch(); return; }
            if (Now < b.NextAt || FileWorkBusy) return; // the next table waits for files the companion is moving
            while (++b.Index < b.Ids.Count)
            {
                var g = _lib.GetGame(b.Ids[b.Index]);
                if (g == null || g.Missing || g.NoCapture) continue;
                if (!b.All && !MissingPictures(g)) continue; // got them meanwhile
                b.Current = g.Name;
                b.CloseAsked = false;
                b.CloseAt = 0;
                b.Started++;
                Log.Info($"picture run {b.Index + 1} of {b.Ids.Count}: {g.Name}");
                Launch(g, null);
                if (_launcher.State == LaunchState.Idle)
                {
                    b.Failed.Add($"{g.Name}: could not be started");
                    b.NextAt = Now + 1;
                }
                Changed("status");
                return;
            }
            FinishBatch();
            return;
        }
        if (b.CloseAsked || _launcher.State != LaunchState.Playing) return;
        if (b.CloseAt == 0) b.CloseAt = Now + BatchMaxSeconds;
        if (_capture is null or { Done: true } || Now > b.CloseAt)
        {
            b.CloseAsked = true;
            _launcher.RequestClose();
        }
    }

    /// <summary>From OnLaunchEnded: one table of the run is done.</summary>
    static void BatchTableEnded(string id, LaunchResult r, List<string> took)
    {
        if (_batch is not { } b) return;
        var name = _lib.GetGame(id)?.Name ?? id;
        if (!r.Success) b.Failed.Add($"{name}: {r.Message}");
        else if (took.Count == 0) b.Failed.Add($"{name}: no usable pictures (black or still loading)");
        else b.WithPictures++;
        b.NextAt = Now + 3;
        Changed("status");
    }

    static void FinishBatch()
    {
        if (_batch is not { } b) return;
        _batch = null;
        var m = new Menu(b.Stop ? "Picture run stopped" : "Picture run done", new[] { new MenuItem("Done", null) });
        m.Lines.Add($"{b.Scope}: {b.WithPictures} of {b.Started} {(b.Started == 1 ? "table" : "tables")} got new pictures.");
        if (b.Stop && b.Index < b.Ids.Count - 1) m.Lines.Add($"{b.Ids.Count - b.Index - 1} tables were not reached.");
        foreach (var f in b.Failed.Take(6)) m.Lines.Add(f);
        if (b.Failed.Count > 6) m.Lines.Add($"…and {b.Failed.Count - 6} more (see the log).");
        _menus.Clear();
        _menus.Add(m);
        _input.Reset(Now);
        Log.Info($"picture run {(b.Stop ? "stopped" : "done")}: {b.WithPictures} of {b.Started} tables got pictures, {b.Failed.Count} problems");
        foreach (var f in b.Failed) Log.Warn($"picture run: {f}");
        // The summary closes by itself on an unattended cabinet: what went wrong stays under Problems until the next run.
        Health.ClearNotes("Pictures");
        if (b.Failed.Count > 0)
            Health.Note("Pictures", $"Picture run ({b.Scope}): {b.Failed.Count} {(b.Failed.Count == 1 ? "table" : "tables")} got no pictures. "
                + string.Join("; ", b.Failed.Take(3)) + (b.Failed.Count > 3 ? $"; and {b.Failed.Count - 3} more (see the log)." : "."));
        RunHealth();
        Changed("status", "library");
    }

    /// <summary>Between tables of a run: where it is, and how to stop.</summary>
    static void DrawBatch(Screen s)
    {
        if (_batch is not { } b) return;
        float w = s.CanvasW, h = s.CanvasH;
        s.Fill(0, h * 0.36f, w, h * 0.16f, 0, 0, 0, 225);
        Text(s, b.Stop ? "Stopping the picture run…" : $"Taking pictures: {Math.Min(b.Index + 1, b.Ids.Count)} of {b.Ids.Count}", h * 0.024f, SKColors.White, w * 0.05f, h * 0.375f, w * 0.9f, h * 0.04f);
        Text(s, b.Scope, h * 0.016f, Dim, w * 0.05f, h * 0.42f, w * 0.9f, h * 0.03f);
        Text(s, "Press Exit to stop", h * 0.014f, Dim, w * 0.05f, h * 0.46f, w * 0.9f, h * 0.03f);
    }

    static string ScopeName(Collection c) => c.Kind == CollectionKind.List ? $"{c.Name}, {_lib.Data.Wheel.AllLabel}" : c.Name;

    /// <summary>For the companion: each game's tables and each playlist (built-ins like Favorites left out).</summary>
    static List<PictureScopeDto> PictureScopes() => _lib.Collections()
        .Where(c => c.Kind is CollectionKind.List or CollectionKind.Playlist)
        .Select(c => { var g = BatchScope(c); return new PictureScopeDto(c.Id, ScopeName(c), g.Count, g.Count(MissingPictures)); })
        .ToList();

    static string? StartPictures(string scopeId, bool all)
    {
        var c = _lib.Collections().FirstOrDefault(x => x.Id == scopeId);
        if (c == null) return "No such game or playlist.";
        var games = BatchScope(c);
        if (!all) games = games.Where(MissingPictures).ToList();
        if (games.Count == 0) return all ? "No tables to work on." : "Every table there has its pictures.";
        Log.Info("companion: picture run asked for");
        return StartBatch(ScopeName(c), games, all);
    }

    /// <summary>For the companion's status.</summary>
    static BatchDto? BatchInfo() => _batch is { } b
        ? new BatchDto(b.Scope, Math.Min(b.Index + 1, b.Ids.Count), b.Ids.Count, b.Current, b.WithPictures, b.Failed.Count, b.Stop)
        : null;
}
