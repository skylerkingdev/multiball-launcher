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
            games = playlist.Tag != null
                ? games.Where(g => g.Tags.Contains(playlist.Tag, StringComparer.OrdinalIgnoreCase))
                : games.Where(g => playlist.Games.Contains(g.Id));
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
                        Data.Games.Add(new Game { Id = id, List = list.Id, Name = Path.GetFileNameWithoutExtension(file), File = file });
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

    /// <summary>Forget cached media lookups (after a scan, an upload or a capture).</summary>
    public void ClearMediaCache() => _mediaCache.Clear();

    /// <summary>
    /// Media for a game and type (see MediaTypes): the user's media from the list's rules first, then a captured
    /// still. Null: draw a generated card. Cached.
    /// </summary>
    public string? FindMedia(Game game, string type)
    {
        if (_mediaCache.TryGetValue((game.Id, type), out var cached)) return cached;
        var found = FindUserMedia(game, type);
        found ??= FindCapture(game, type);
        return _mediaCache[(game.Id, type)] = found;
    }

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

    /// <summary>Screens that should get a captured still the next time this game runs.</summary>
    public List<string> CaptureNeeded(Game game)
    {
        var list = GetList(game.List);
        if (CaptureFolder == null || list == null || !list.Capture || game.NoCapture) return new();
        // Captured once per screen even when the user has pictures: the generated look uses only captures.
        return MediaTypes.Screens.Where(t => FindCapture(game, t) == null).ToList();
    }

    /// <summary>The captured still of this type for the game, if one was taken and the game uses captures.</summary>
    public string? FindCapture(Game game, string type) => !game.NoCapture && CapturePath(game, type) is { } p && File.Exists(p) ? p : null;

    /// <summary>
    /// Multiball's own media: one folder per game holding only pictures named by type (Wheel.png, Backglass.jpg).
    /// Looked at before the list's rules. Null: not set (tests).
    /// </summary>
    public string? MediaFolder { get; set; }

    /// <summary>The game's folder in Multiball's media folder (it may not exist yet).</summary>
    public string? MediaDir(Game game) => MediaFolder == null ? null : Path.Combine(MediaFolder, SafeName(game.Id));

    /// <summary>The game's own picture of this type in Multiball's media folder, if any.</summary>
    public string? OwnMedia(Game game, string type)
    {
        var dir = MediaDir(game);
        if (dir == null || !Directory.Exists(dir)) return null;
        return Directory.EnumerateFiles(dir, type + ".*").FirstOrDefault(IsImage);
    }

    /// <summary>The user's media (Multiball's media folder, then the list's rules), never a capture.</summary>
    public string? FindUserMedia(Game game, string type)
    {
        if (OwnMedia(game, type) is { } own) return own;
        var list = GetList(game.List);
        if (list == null) return null;
        Recipe? recipe = Data.Recipes.GetValueOrDefault(list.Recipe);
        var v = recipe != null ? ValuesFor(game, recipe) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Name"] = game.Name };
        var rules = list.Media.Select(p => new MediaRule { Pattern = p }).Concat(list.MediaRules);
        foreach (var rule in rules)
        {
            v["Type"] = rule.Types.TryGetValue(type, out var alias) ? alias : type;
            string resolved;
            try { resolved = Placeholders.Apply(rule.Pattern, v); } catch (PlaceholderException) { continue; }
            var dir = Path.GetDirectoryName(resolved);
            var name = Path.GetFileName(resolved);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            if (!name.Contains('*'))
            {
                if (File.Exists(resolved)) return resolved;
                continue;
            }
            // "*" stands for the extension (or any text); escape glob characters that come from game names.
            var match = Directory.EnumerateFiles(dir).FirstOrDefault(f => WildcardMatch(Path.GetFileName(f), name) && IsImage(f));
            if (match != null) return match;
        }
        return null;
    }

    static bool IsImage(string f) => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp";

    static bool WildcardMatch(string text, string pattern)
    {
        int star = pattern.IndexOf('*');
        if (star < 0) return text.Equals(pattern, StringComparison.OrdinalIgnoreCase);
        var pre = pattern[..star];
        var post = pattern[(star + 1)..];
        return text.Length >= pre.Length + post.Length
            && text.StartsWith(pre, StringComparison.OrdinalIgnoreCase)
            && text.EndsWith(post, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Records a finished play or a failure. Returns true if the game just hid itself.</summary>
    public bool Record(string gameId, LaunchResult result)
    {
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

public enum LaunchOutcome { Played, FailedToStart, StartTimeout, Crashed, Hung, ForceClosed }

public sealed record LaunchResult(LaunchOutcome Outcome, double Seconds, string Message, int? ExitCode = null)
{
    /// <summary>A forced close by the player is still a play; only start problems, crashes and hangs count as failures.</summary>
    public bool Success => Outcome is LaunchOutcome.Played or LaunchOutcome.ForceClosed;
}
