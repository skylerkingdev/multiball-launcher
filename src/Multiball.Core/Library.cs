namespace Multiball.Core;

/// <summary>What the launcher needs to start one game: the recipe with every placeholder filled in.</summary>
public sealed record LaunchSpec(
    string GameId, string GameName, string Target, string Arguments, string WorkingDirectory,
    string? WatchProcess, int StartTimeout, int CloseTimeout, int HangTimeout, int MinRunTime,
    IReadOnlyList<string> ProtectedFiles)
{
    /// <summary>Programs to run alongside the game, placeholders filled in.</summary>
    public IReadOnlyList<HelperSpec> Helpers { get; init; } = Array.Empty<HelperSpec>();
}

/// <summary>A helper program with its placeholders filled in.</summary>
public sealed record HelperSpec(string Name, string Target, string Arguments, string WorkingDirectory, bool KeepRunning,
    string? CloseTarget, string CloseArguments, int CloseTimeout);

public sealed partial class Library
{
    public LibraryData Data { get; }
    public StatsData Stats { get; }
    /// <summary>Consecutive failures after which a game hides itself from the wheel.</summary>
    public int AutoHideAfter { get; set; } = 3;

    public Library(LibraryData data, StatsData stats)
    {
        Data = data;
        Stats = stats;
    }

    public GameList? GetList(string id) => Data.Lists.FirstOrDefault(l => l.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    public Game? GetGame(string id) => Data.Games.FirstOrDefault(g => g.Id == id);
    public GameStats StatsFor(string gameId) => Stats.Games.TryGetValue(gameId, out var s) ? s : Stats.Games[gameId] = new GameStats();

    /// <summary>Games the wheel shows for a list or playlist: not hidden, not auto-hidden, not missing, sorted by name.</summary>
    public List<Game> Visible(string? listId = null, Playlist? playlist = null)
    {
        IEnumerable<Game> games = Data.Games.Where(g => !g.Hidden && !g.Missing && !(GetList(g.List)?.Hidden ?? true)
            && !(Stats.Games.TryGetValue(g.Id, out var s) && s.AutoHidden));
        if (listId != null) games = games.Where(g => g.List.Equals(listId, StringComparison.OrdinalIgnoreCase));
        if (playlist != null)
        {
            if (playlist.List != null) games = games.Where(g => g.List.Equals(playlist.List, StringComparison.OrdinalIgnoreCase));
            games = games.Where(g => playlist.Games.Contains(g.Id));
        }
        return games.OrderBy(g => SortKey(g.Name), StringComparer.OrdinalIgnoreCase).ToList();
    }

    // "The Addams Family" files under A, as on most pinball lists; letter jumps use the same rule (LetterOf).
    static string SortKey(string name)
    {
        name = name.TrimStart();
        return name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
    }

    /// <summary>
    /// Scans every list's folder sources: new files become games (named after the file), games whose file is gone are
    /// marked Missing (kept, so edits and stats survive), files that come back are un-marked. Returns (added, missing).
    /// </summary>
    public (int Added, int Missing) Scan()
    {
        int added = 0, missing = 0;
        _mediaCache.Clear();
        foreach (var list in Data.Lists)
        {
            if (list.Sources.Count == 0) continue;
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in list.Sources)
            {
                if (!Directory.Exists(src.Folder)) continue;
                foreach (var file in EnumerateFiles(src))
                {
                    found.Add(file);
                    var id = $"{list.Id}:{file}";
                    var game = Data.Games.FirstOrDefault(g => g.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                    if (game == null)
                    {
                        // "Medieval Madness (Williams 1997) VPW 1.2.vpx" → Medieval Madness, Williams, 1997, as Setup names them
                        var (name, maker, year) = Placement.ParseName(Path.GetFileNameWithoutExtension(file));
                        Data.Games.Add(new Game { Id = id, List = list.Id, Name = name, Manufacturer = maker, Year = year, File = file });
                        added++;
                    }
                    else game.Missing = false;
                }
            }
            foreach (var g in Data.Games.Where(g => g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase) && g.File != null && !found.Contains(g.File)))
            {
                if (!g.Missing) missing++;
                g.Missing = true;
            }
        }
        return (added, missing);
    }

    static IEnumerable<string> EnumerateFiles(FolderSource src)
    {
        var stack = new Stack<string>();
        stack.Push(src.Folder);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            string[] files, dirs;
            try { files = Directory.GetFiles(dir, src.Pattern); dirs = Directory.GetDirectories(dir); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { continue; }
            foreach (var f in files) yield return f;
            foreach (var d in dirs)
                if (!src.Exclude.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) stack.Push(d);
        }
    }

    /// <summary>All placeholder values for a game: recipe defaults, then built-ins, then the game's values, then the option.</summary>
    public Dictionary<string, string> ValuesFor(Game game, Recipe recipe, LaunchOption? option = null)
    {
        var v = new Dictionary<string, string>(recipe.Defaults, StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = game.Name,
            ["Id"] = game.Id,
        };
        if (game.File != null)
        {
            v["File"] = game.File;
            v["FileName"] = Path.GetFileNameWithoutExtension(game.File);
            v["Folder"] = Path.GetDirectoryName(game.File) ?? "";
        }
        foreach (var kv in game.Values) v[kv.Key] = kv.Value;
        if (option != null) foreach (var kv in option.Values) v[kv.Key] = kv.Value;
        return v;
    }

    public Recipe RecipeFor(Game game)
    {
        var list = GetList(game.List) ?? throw new InvalidOperationException($"Game {game.Name} is in unknown list {game.List}");
        if (!Data.Recipes.TryGetValue(list.Recipe, out var recipe))
            throw new InvalidOperationException($"List {list.Name} uses unknown recipe {list.Recipe}");
        return game.Override == null ? recipe : Merge(recipe, game.Override);
    }

    static Recipe Merge(Recipe b, RecipeOverride o)
    {
        var defaults = new Dictionary<string, string>(b.Defaults, StringComparer.OrdinalIgnoreCase);
        if (o.Defaults != null) foreach (var kv in o.Defaults) defaults[kv.Key] = kv.Value;
        return new Recipe
        {
            Target = o.Target ?? b.Target,
            Arguments = o.Arguments ?? b.Arguments,
            WorkingDirectory = o.WorkingDirectory ?? b.WorkingDirectory,
            WatchProcess = o.WatchProcess ?? b.WatchProcess,
            StartTimeout = o.StartTimeout ?? b.StartTimeout,
            CloseTimeout = o.CloseTimeout ?? b.CloseTimeout,
            HangTimeout = o.HangTimeout ?? b.HangTimeout,
            MinRunTime = o.MinRunTime ?? b.MinRunTime,
            Options = o.Options ?? b.Options,
            Defaults = defaults,
            ProtectedFiles = o.ProtectedFiles ?? b.ProtectedFiles,
        };
    }

    /// <summary>Fills in the recipe for a game. Throws PlaceholderException for unknown placeholders.</summary>
    public LaunchSpec Resolve(Game game, LaunchOption? option = null)
    {
        var recipe = RecipeFor(game);
        var v = ValuesFor(game, recipe, option);
        var target = Placeholders.Apply(recipe.Target, v);
        var wd = recipe.WorkingDirectory != null ? Placeholders.Apply(recipe.WorkingDirectory, v)
            : Path.IsPathRooted(target) ? Path.GetDirectoryName(target) ?? "" : "";
        return new LaunchSpec(game.Id, game.Name, target, Placeholders.TidyArguments(Placeholders.Apply(recipe.Arguments, v)), wd,
            string.IsNullOrWhiteSpace(recipe.WatchProcess) ? null : Placeholders.Apply(recipe.WatchProcess, v),
            recipe.StartTimeout, recipe.CloseTimeout, recipe.HangTimeout, recipe.MinRunTime,
            recipe.ProtectedFiles.Select(f => Placeholders.Apply(f, v)).ToList())
        {
            Helpers = HelpersFor(game).Where(h => !string.IsNullOrWhiteSpace(h.Target)).Select(h =>
            {
                var ht = Placeholders.Apply(h.Target, v);
                var hwd = h.WorkingDirectory != null ? Placeholders.Apply(h.WorkingDirectory, v)
                    : Path.IsPathRooted(ht) ? Path.GetDirectoryName(ht) ?? "" : "";
                return new HelperSpec(string.IsNullOrWhiteSpace(h.Name) ? Path.GetFileNameWithoutExtension(ht) : h.Name, ht,
                    Placeholders.TidyArguments(Placeholders.Apply(h.Arguments, v)), hwd, h.KeepRunning,
                    string.IsNullOrWhiteSpace(h.CloseTarget) ? null : Placeholders.Apply(h.CloseTarget, v),
                    Placeholders.TidyArguments(Placeholders.Apply(h.CloseArguments, v)), Math.Max(1, h.CloseTimeout));
            }).ToList(),
        };
    }

    /// <summary>The game's own helpers if it sets any (even none), else its list's.</summary>
    public List<Helper> HelpersFor(Game game) => game.Override?.Helpers ?? GetList(game.List)?.Helpers ?? new();

    readonly Dictionary<(string, string), string?> _mediaCache = new();

    /// <summary>Folder for captured stills (one subfolder per game). Null: capture is off.</summary>
    public string? CaptureFolder { get; set; }

    /// <summary>Forget cached picture lookups (after a capture or a change to a game's capture switch).</summary>
    public void ClearMediaCache() => _mediaCache.Clear();

    /// <summary>The folder of a game's captured stills (null: capture is off).</summary>
    public string? CaptureDir(Game game) => CaptureFolder == null ? null : Path.Combine(CaptureFolder, SafeName(game.Id));

    /// <summary>Where a captured still for this game and type is kept.</summary>
    public string? CapturePath(Game game, string type) =>
        CaptureFolder == null ? null : Path.Combine(CaptureFolder, SafeName(game.Id), type + ".png");

    static string SafeName(string id)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id.ToLowerInvariant())))[..10];
        var tail = new string(id.Split(':', '\\', '/').Last().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Trim();
        if (tail.Length > 40) tail = tail[..40];
        return $"{tail}-{hash}";
    }

    /// <summary>
    /// Screens that should get a captured still the next time this game runs. anyList: also where its list has
    /// capture off (a batch run the user started); retake: every screen, over the pictures it has (kept if no good
    /// frame comes). A game that opted out never captures.
    /// </summary>
    public List<string> CaptureNeeded(Game game, bool anyList = false, bool retake = false)
    {
        var list = GetList(game.List);
        if (CaptureFolder == null || list == null || (!list.Capture && !anyList) || game.NoCapture) return new();
        return MediaTypes.Screens.Where(t => retake || FindCapture(game, t) == null).ToList();
    }

    /// <summary>
    /// The captured still of this type for the game, if one was taken and the game uses captures. This is the only
    /// picture Multiball shows: without one the screen gets its generated card. Cached.
    /// </summary>
    public string? FindCapture(Game game, string type)
    {
        if (_mediaCache.TryGetValue((game.Id, type), out var cached)) return cached;
        var found = !game.NoCapture && CapturePath(game, type) is { } p && File.Exists(p) ? p : null;
        return _mediaCache[(game.Id, type)] = found;
    }

    /// <summary>Deletes the game's captured still of this type so it is taken again on the next play.</summary>
    public bool DeleteCapture(Game game, string type)
    {
        var p = CapturePath(game, type);
        ClearMediaCache();
        if (p == null || !File.Exists(p)) return false;
        File.Delete(p);
        return true;
    }

    /// <summary>
    /// A table replaced by a new version under another file name (table updates often carry the version in it): the
    /// game follows the new file and keeps what is its own: settings, pictures, plays, favorites and playlists. Its id
    /// is "list:file", so the id moves too, everywhere it is used.
    /// </summary>
    public void MoveToFile(Game game, string newFile)
    {
        var newId = $"{game.List}:{newFile}";
        var oldId = game.Id;
        if (newId.Equals(oldId, StringComparison.OrdinalIgnoreCase)) { game.File = newFile; return; }
        Data.Games.RemoveAll(g => g != game && g.Id.Equals(newId, StringComparison.OrdinalIgnoreCase));
        if (CaptureFolder != null)
        {
            var from = Path.Combine(CaptureFolder, SafeName(oldId));
            var to = Path.Combine(CaptureFolder, SafeName(newId));
            try { if (Directory.Exists(from) && !Directory.Exists(to)) Directory.Move(from, to); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"pictures of {game.Name} not moved: {e.Message}"); }
        }
        if (Stats.Games.Remove(oldId, out var stats)) Stats.Games[newId] = stats;
        foreach (var p in Data.Playlists)
            for (int i = 0; i < p.Games.Count; i++)
                if (p.Games[i].Equals(oldId, StringComparison.OrdinalIgnoreCase)) p.Games[i] = newId;
        game.Id = newId;
        game.File = newFile;
        game.Missing = false;
        ClearMediaCache();
    }

    /// <summary>Records a finished play or a failure. Returns true if the game just hid itself.</summary>
    public bool Record(string gameId, LaunchResult result)
    {
        if (result.Outcome == LaunchOutcome.Cancelled) return false; // the player changed their mind: neither a play nor a failure
        var s = StatsFor(gameId);
        if (result.Success)
        {
            s.Plays++;
            s.LastPlayed = DateTime.UtcNow;
            s.PlaySeconds += result.Seconds;
            s.FailuresInARow = 0;
            return false;
        }
        s.FailuresInARow++;
        s.LastFailure = result.Message;
        s.LastFailureAt = DateTime.UtcNow;
        if (s.FailuresInARow >= AutoHideAfter && !s.AutoHidden)
        {
            s.AutoHidden = true;
            return true;
        }
        return false;
    }
}

/// <summary>
/// How a launch ended. Cancelled: Exit pressed before the game was running (a store still starting it, say); it
/// counts neither as a play nor as a failure. ClosedAtOnce: it ended within seconds without ever showing a window,
/// usually a launcher handing over to another program that is not the one watched.
/// </summary>
public enum LaunchOutcome { Played, FailedToStart, StartTimeout, Crashed, Hung, ForceClosed, Cancelled, ClosedAtOnce }

public sealed record LaunchResult(LaunchOutcome Outcome, double Seconds, string Message, int? ExitCode = null)
{
    /// <summary>A forced close by the player is still a play; only start problems, crashes and hangs count as failures.</summary>
    public bool Success => Outcome is LaunchOutcome.Played or LaunchOutcome.ForceClosed;
}
