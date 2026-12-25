namespace Multiball.Core;

/// <summary>What the launcher needs to start one game: the recipe with every placeholder filled in.</summary>
public sealed record LaunchSpec(
    string GameId, string GameName, string Target, string Arguments, string WorkingDirectory,
    string? WatchProcess, int StartTimeout, int CloseTimeout, int HangTimeout, int MinRunTime)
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
        // Game ids ignore case, as the Windows paths in them do. A stats file read from disk has a plain dictionary:
        // of two entries that differ only in case, the one with more plays is kept.
        if (!ReferenceEquals(stats.Games.Comparer, StringComparer.OrdinalIgnoreCase))
        {
            var games = new Dictionary<string, GameStats>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in stats.Games)
                if (!games.TryAdd(kv.Key, kv.Value) && kv.Value.Plays > games[kv.Key].Plays) games[kv.Key] = kv.Value;
            stats.Games = games;
        }
    }

    public GameList? GetList(string id) => Data.Lists.FirstOrDefault(l => l.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    public Game? GetGame(string id) => Data.Games.FirstOrDefault(g => g.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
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
            var picked = new HashSet<string>(playlist.Games, StringComparer.OrdinalIgnoreCase);
            games = games.Where(g => picked.Contains(g.Id));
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
    /// marked Missing (kept, so edits and stats survive), files that come back are un-marked, and a table that moved
    /// is followed (see <see cref="Apply"/>). Returns (added, missing).
    /// </summary>
    public (int Added, int Missing) Scan()
    {
        var changes = Apply(Enumerate(ScanSources()));
        return (changes.Added, changes.Missing);
    }

    /// <summary>The folders a scan lists, copied so that <see cref="Enumerate"/> can run on another thread.</summary>
    public List<ScanSource> ScanSources() => Data.Lists.Where(l => l.Sources.Count > 0)
        .Select(l => new ScanSource(l.Id, l.Sources.Select(s => new FolderSource { Folder = s.Folder, Pattern = s.Pattern, Exclude = s.Exclude.ToList() }).ToList()))
        .ToList();

    /// <summary>A file changed less than this long ago may still be being copied.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Lists the files of the folders: file IO only, nothing of the library is read, so it can run on any thread.
    /// With <paramref name="nowUtc"/> given, a file changed within <see cref="SettleTime"/> of it is marked as still
    /// settling. A folder that cannot be listed is noted as unreachable instead of looking empty.
    /// </summary>
    public static ScanListing Enumerate(IReadOnlyList<ScanSource> sources, DateTime? nowUtc = null)
    {
        var listing = new ScanListing();
        foreach (var source in sources)
        {
            var files = new List<ScannedFile>();
            var playlists = new List<ScannedPlaylist>();
            foreach (var src in source.Sources)
            {
                if (string.IsNullOrWhiteSpace(src.Folder)) continue;
                bool there;
                try { there = Directory.Exists(src.Folder); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { there = false; }
                if (!there) { listing.Unreachable.Add(src.Folder); continue; }
                var stack = new Stack<string>();
                stack.Push(src.Folder);
                while (stack.Count > 0)
                {
                    var dir = stack.Pop();
                    string[] found, dirs, lists;
                    try { found = Directory.GetFiles(dir, src.Pattern); lists = Directory.GetFiles(dir, "*" + PlaylistTransfer.FileSuffix); dirs = Directory.GetDirectories(dir); }
                    catch (Exception e) when (e is UnauthorizedAccessException or IOException) { listing.Unreachable.Add(dir); continue; }
                    foreach (var f in found) files.Add(new ScannedFile(f, nowUtc is { } now && Settling(f, now), StampOf(f)));
                    foreach (var f in lists)
                        if (!playlists.Any(p => p.Path.Equals(f, StringComparison.OrdinalIgnoreCase))) playlists.Add(ReadPlaylist(f, nowUtc));
                    foreach (var d in dirs)
                        if (!src.Exclude.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) stack.Push(d);
                }
            }
            listing.Lists.Add(new ScannedList(source, files) { Playlists = playlists });
        }
        return listing;
    }

    /// <summary>A playlist file as it is on disk: read here, off the main thread. One that cannot be read now has no content.</summary>
    static ScannedPlaylist ReadPlaylist(string file, DateTime? nowUtc)
    {
        if (nowUtc is { } now && Settling(file, now)) return new ScannedPlaylist(file, true, null);
        try
        {
            if (new FileInfo(file).Length > 4 * 1024 * 1024) return new ScannedPlaylist(file, false, null);
            return new ScannedPlaylist(file, false, PlaylistTransfer.Parse(File.ReadAllText(file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new ScannedPlaylist(file, false, null); }
    }

    static string? StampOf(string file)
    {
        try { var i = new FileInfo(file); return i.Length > 0 ? $"{i.Length}:{i.LastWriteTimeUtc.Ticks}" : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static bool Settling(string file, DateTime nowUtc)
    {
        try { return (nowUtc - File.GetLastWriteTimeUtc(file)).Duration() < SettleTime; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Brings the library in line with a listing made by <see cref="Enumerate"/>. New files become games, games whose
    /// file is gone are marked Missing, files that came back are un-marked, and a game whose file went away in this
    /// scan follows a file that is new in this scan when exactly one pairing fits (<see cref="PairMoves"/>). A new file
    /// with the size and time of a lost one is that file, moved or renamed: its game follows it wherever it went, also
    /// when it went missing in an earlier scan (<see cref="SameFiles"/>).
    /// A list whose folders changed since the listing was made is left alone. A game under a folder that could not be
    /// reached keeps its state. A new file that is still settling is left for the next scan, and so is marking the
    /// list's games Missing, as that file may be where one of them went.
    /// </summary>
    public ScanChanges Apply(ScanListing listing)
    {
        int added = 0, missing = 0, returned = 0;
        bool stamped = false;
        var moved = new List<(string From, string To)>();
        _mediaCache.Clear();
        var byId = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in Data.Games) byId.TryAdd(g.Id, g);
        foreach (var scanned in listing.Lists)
        {
            var list = GetList(scanned.Source.ListId);
            if (list == null || !SameSources(list.Sources, scanned.Source.Sources)) continue;
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fresh = new List<string>();
            var stamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool settling = false;
            foreach (var file in scanned.Files)
            {
                if (!found.Add(file.Path)) continue;
                if (!file.Settling && file.Stamp != null) stamps[file.Path] = file.Stamp;
                if (byId.TryGetValue($"{list.Id}:{file.Path}", out var game))
                {
                    if (game.Missing && !file.Settling) { game.Missing = false; returned++; }
                }
                else if (file.Settling) settling = true;
                else fresh.Add(file.Path);
            }
            var lost = Data.Games.Where(g => g.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase)
                && g.File != null && !found.Contains(g.File) && !listing.Unreachable.Any(u => Under(g.File, u))).ToList();
            var gone = settling ? new List<Game>() : lost.Where(g => !g.Missing).ToList();
            foreach (var (game, file) in SameFiles(lost, fresh, stamps)) Follow(game, file);
            foreach (var (game, file) in PairMoves(gone, fresh)) Follow(game, file);
            void Follow(Game game, string file)
            {
                var from = game.Id;
                byId.Remove(from);
                MoveToFile(game, file);
                byId[game.Id] = game;
                moved.Add((from, game.Id));
                gone.Remove(game);
                fresh.Remove(file);
            }
            foreach (var file in fresh)
            {
                // "Medieval Madness (Williams 1997) VPW 1.2.vpx" → Medieval Madness, Williams, 1997, as Setup names them
                var (name, maker, year) = Placement.ParseName(Path.GetFileNameWithoutExtension(file));
                var game = new Game { Id = $"{list.Id}:{file}", List = list.Id, Name = name, Manufacturer = maker, Year = year, File = file };
                Data.Games.Add(game);
                byId[game.Id] = game;
                added++;
            }
            foreach (var g in gone) { g.Missing = true; missing++; }
            foreach (var (file, stamp) in stamps)
                if (byId.TryGetValue($"{list.Id}:{file}", out var game) && game.Stamp != stamp) { game.Stamp = stamp; stamped = true; }
        }
        return new ScanChanges(added, missing, returned, moved, ApplyPlaylistFiles(listing)) { Stamped = stamped };
    }

    /// <summary>
    /// Lost games whose very file turned up elsewhere: the same size and time, and no other lost or new file has them.
    /// </summary>
    static List<(Game Game, string File)> SameFiles(List<Game> lost, List<string> fresh, Dictionary<string, string> stamps)
    {
        var lostByStamp = lost.Where(g => g.Stamp != null).ToLookup(g => g.Stamp!);
        return fresh.Where(stamps.ContainsKey).GroupBy(f => stamps[f])
            .Where(f => f.Count() == 1 && lostByStamp[f.Key].Count() == 1)
            .Select(f => (lostByStamp[f.Key].First(), f.First())).ToList();
    }

    /// <summary>
    /// Which games that lost their file follow which new file. A pair fits when (1) the file has the same name in
    /// another folder, and no other lost or new file of the list has that name; or (2) the game is the only one that
    /// left its folder, the file is the only one that arrived in that folder, and both names read the same
    /// (<see cref="Placement.ParseName"/>, letters and digits only). A game or file that fits more than one pair is
    /// left alone: one Missing game and one new game, as before.
    /// </summary>
    static List<(Game Game, string File)> PairMoves(List<Game> gone, List<string> fresh)
    {
        var pairs = new List<(Game Game, string File)>();
        if (gone.Count == 0 || fresh.Count == 0) return pairs;
        static string NameOf(string file) => Path.GetFileName(file);
        static string FolderOf(string file) => (Path.GetDirectoryName(file) ?? "").TrimEnd('\\', '/');
        static string TableOf(string file) =>
            new string(Placement.ParseName(Path.GetFileNameWithoutExtension(file)).Name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        var goneByName = gone.ToLookup(g => NameOf(g.File!), StringComparer.OrdinalIgnoreCase);
        foreach (var files in fresh.ToLookup(NameOf, StringComparer.OrdinalIgnoreCase))
            if (files.Count() == 1 && goneByName[files.Key].ToList() is { Count: 1 } one) pairs.Add((one[0], files.First()));

        var goneByFolder = gone.ToLookup(g => FolderOf(g.File!), StringComparer.OrdinalIgnoreCase);
        foreach (var files in fresh.ToLookup(FolderOf, StringComparer.OrdinalIgnoreCase))
            if (files.Count() == 1 && goneByFolder[files.Key].ToList() is { Count: 1 } one
                && TableOf(one[0].File!) is { Length: > 0 } table && table == TableOf(files.First()))
                pairs.Add((one[0], files.First()));

        return pairs.Where(p => pairs.Count(o => o.Game == p.Game) == 1
            && pairs.Count(o => o.File.Equals(p.File, StringComparison.OrdinalIgnoreCase)) == 1).ToList();
    }

    static bool SameSources(List<FolderSource> a, List<FolderSource> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Folder == p.Second.Folder && p.First.Pattern == p.Second.Pattern
            && p.First.Exclude.SequenceEqual(p.Second.Exclude));

    static bool Under(string file, string folder)
    {
        var root = folder.TrimEnd('\\', '/');
        return file.Length > root.Length + 1 && file.StartsWith(root, StringComparison.OrdinalIgnoreCase) && file[root.Length] is '\\' or '/';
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
            recipe.StartTimeout, recipe.CloseTimeout, recipe.HangTimeout, recipe.MinRunTime)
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

/// <summary>A list's folders as they were when a scan started.</summary>
public sealed record ScanSource(string ListId, List<FolderSource> Sources);

/// <summary>A file a scan found. Settling: changed moments ago, so it may still be being copied. Stamp: its size and time.</summary>
public sealed record ScannedFile(string Path, bool Settling, string? Stamp = null);

/// <summary>A playlist file a scan found in a list's folder. Content: null when it is settling, unreadable or not a playlist file.</summary>
public sealed record ScannedPlaylist(string Path, bool Settling, PlaylistFile? Content);

public sealed record ScannedList(ScanSource Source, List<ScannedFile> Files)
{
    public List<ScannedPlaylist> Playlists { get; init; } = new();
}

/// <summary>What <see cref="Library.Enumerate"/> found on disk.</summary>
public sealed class ScanListing
{
    public List<ScannedList> Lists { get; } = new();
    /// <summary>Folders that could not be listed (a drive that sleeps or is gone): nothing below them counts as gone.</summary>
    public List<string> Unreachable { get; } = new();
}

/// <summary>What a scan changed: games added, newly Missing, back from Missing, the ids of games that followed their file,
/// and how many playlists from files in the tables folders arrived, changed or went.</summary>
public sealed record ScanChanges(int Added, int Missing, int Returned, IReadOnlyList<(string From, string To)> Moved, int Playlists = 0)
{
    /// <summary>A file's remembered size and time changed: to be saved, but nothing on the wheel is different.</summary>
    public bool Stamped { get; init; }
    public bool Any => Added > 0 || Missing > 0 || Returned > 0 || Moved.Count > 0 || Playlists > 0;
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
