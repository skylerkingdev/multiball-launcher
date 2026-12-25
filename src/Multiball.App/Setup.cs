using System.IO.Compression;
using Multiball.Core;
using Multiball.Launch;
using Multiball.Web;

namespace Multiball.App;

/// <summary>
/// Game setup and files from the companion: uploaded files are placed by each list's rules,
/// anything replaced or removed goes to the archive, nothing is moved while a game runs, and a new game can be test
/// launched with the result shown in the companion.
/// </summary>
static partial class Program
{
    static Uploads _uploads = null!;
    static FileArchive _archive = null!;
    static readonly List<JobDto> _jobs = new();
    static readonly List<(string Id, PlanRequest Request)> _waiting = new();
    static TestDto? _trial;
    static bool _testCloseAsked;
    static double _testCloseAt;
    static double _launchClock;

    // ------------------------------------------------------------------ what the files are (off the main thread)

    sealed record Staged(string Key, string Name, long Size, string Path);

    /// <summary>
    /// The files of the uploads: a zip holding a game file of a list, or a file a list's rules place, is a bundle and is
    /// unpacked next to the upload; any other file (like a zip that a rule places as it is) is one item.
    /// </summary>
    static (List<Staged> Items, string? Error) StageUploads(IEnumerable<string> ids)
    {
        var items = new List<Staged>();
        foreach (var id in ids.Distinct())
        {
            var u = _uploads.Get(id);
            if (u == null) return (items, "One of the uploads is gone; upload it again.");
            if (u.State != "ready") return (items, $"{u.Name} has not finished uploading.");
            var data = _uploads.DataPath(id);
            if (u.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && IsBundle(data))
            {
                var dir = data + ".x";
                if (!Directory.Exists(dir))
                {
                    var tmp = dir + ".tmp";
                    if (Directory.Exists(tmp)) Multiball.Core.Folders.Delete(tmp);
                    using (var zip = ZipFile.OpenRead(data))
                        foreach (var e in zip.Entries.Where(e => e.Name.Length > 0 && !Placement.IsMacExtra(e.FullName)))
                        {
                            var rel = string.Join(Path.DirectorySeparatorChar, e.FullName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Placement.SafeName));
                            var dest = Path.GetFullPath(Path.Combine(tmp, rel));
                            if (!Placement.IsBelow(dest, tmp)) continue; // no paths out of the folder
                            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                            e.ExtractToFile(dest);
                        }
                    Directory.Move(tmp, dir);
                }
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    items.Add(new($"{id}/{Path.GetRelativePath(dir, f).Replace('\\', '/')}", Path.GetFileName(f), new FileInfo(f).Length, f));
            }
            else items.Add(new(id, u.Name, u.Size, data));
        }
        return (items, null);
    }

    static bool IsBundle(string zipPath)
    {
        // What the lists know as their files: game files (a list's folder pattern) and files their rules place, apart
        // from zips (a zip placed by a rule is placed whole).
        var patterns = _lib.Data.Lists.SelectMany(l => l.Sources.Select(s => s.Pattern)
                .Concat(l.Placement.Where(p => p.Target.Length > 0).Select(p => p.Pattern)))
            .SelectMany(p => p.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(p => !p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.Entries.Any(e => e.Name.Length > 0 && !Placement.IsMacExtra(e.FullName) && patterns.Any(p => Placement.Matches(p, e.Name)));
        }
        catch (InvalidDataException) { return false; }
    }

    // The {Rom} value some rules use: typed in the companion, else the name of the one zip among the files.
    static string? RomOf(IEnumerable<Staged> items)
    {
        var zips = items.Where(i => i.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        return zips.Count == 1 ? Path.GetFileNameWithoutExtension(zips[0].Name) : null;
    }

    // ------------------------------------------------------------------ the plan (main thread)

    sealed record Planned(PlanDto Dto, List<(Staged Item, string? Destination)> Moves, Game? Game, GameList? List, string? MainDestination)
    {
        /// <summary>The old table file the new one replaces (archived), when an update comes under another file name.</summary>
        public string? OldTable { get; init; }
        /// <summary>The script beside the table that belongs to the version being replaced (archived).</summary>
        public string? OldScript { get; init; }
        /// <summary>The table's pictures go to the archive and are taken again (a new table file was given).</summary>
        public bool NewPictures { get; init; }
    }

    static Planned MakePlan(PlanRequest r, List<Staged> staged, string? foundRom)
    {
        PlanDto Fail(string error) => new(error, false, null, r.List, null, null, null, null, null, null, new(), new(), new(), _launcher.State != LaunchState.Idle);
        Game? game = r.GameId != null ? _lib.GetGame(r.GameId) : null;
        if (r.GameId != null && game == null) return new(Fail("No such game."), new(), null, null, null);
        var list = _lib.GetList(game?.List ?? r.List ?? "");
        if (list == null) return new(Fail("Choose a game."), new(), null, null, null);
        if (list.Sources.Count == 0) return new(Fail($"{list.Name} has no folder on the cabinet, so tables cannot be added to it from files."), new(), null, null, null);
        if (staged.Count == 0) return new(Fail("Add some files first."), new(), null, null, null);

        var source = list.Sources[0];
        var mainItem = staged.FirstOrDefault(i => Placement.Matches(source.Pattern, i.Name));
        bool isNew = game == null;
        if (isNew && mainItem == null) return new(Fail($"No table file ({source.Pattern}) among the files."), new(), null, list, null);
        var mains = staged.Where(i => Placement.Matches(source.Pattern, i.Name)).ToList();
        if (mains.Count > 1)
            return new(Fail($"These files hold {mains.Count} tables ({string.Join(", ", mains.Select(m => m.Name))}): add one table at a time."), new(), null, list, null);
        // A new version of an existing table under another file name: it replaces the old file (archived), unless asked
        // to keep both.
        string? oldTable = !isNew && mainItem != null && game!.File != null
            && !string.Equals(Path.GetFileName(game.File), mainItem.Name, StringComparison.OrdinalIgnoreCase) ? game.File : null;
        bool replaceTable = oldTable != null && !r.KeepOldTable;

        // Where the game's own folder is.
        var parents = new List<string> { source.Folder };
        // Other places a game's folder can go: grouping folders (subfolders that hold no game of their own), never another
        // game's folder. A grouping folder holds games further down, or nothing yet; a folder of other files (a program's
        // own data folder, such as VPX's user folder) is not one.
        var gameDirs = _lib.Data.Games.Where(g => g.List == list.Id && g.File != null)
            .Select(g => Path.GetDirectoryName(Path.GetFullPath(g.File!))!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Grouping(string d)
        {
            var full = Path.GetFullPath(d).TrimEnd('\\') + "\\";
            return gameDirs.Any(g => g.StartsWith(full, StringComparison.OrdinalIgnoreCase)) || !Directory.EnumerateFileSystemEntries(d).Any();
        }
        try
        {
            parents.AddRange(Directory.GetDirectories(source.Folder)
                .Where(d => !source.Exclude.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase) && !gameDirs.Contains(Path.GetFullPath(d)) && Grouping(d))
                .OrderBy(d => d));
        }
        catch (IOException) { }
        string? gameFolder, parent = null;
        string name; string? maker; int? year;
        // How the list's tables are laid out: a new table gets a folder of its own when most of them have one (or
        // there are none yet), else it goes next to the others.
        var own = Placement.OwnFolders(_lib, list);
        bool ownFolder;
        if (isNew)
        {
            var guess = Placement.ParseName(Path.GetFileNameWithoutExtension(mainItem!.Name));
            name = string.IsNullOrWhiteSpace(r.Name) ? guess.Name : r.Name.Trim();
            maker = r.Manufacturer ?? guess.Manufacturer;
            year = r.Year ?? guess.Year;
            parent = r.Parent != null && parents.Contains(r.Parent, StringComparer.OrdinalIgnoreCase) ? r.Parent : parents[0];
            ownFolder = Placement.NewGameGetsFolder(_lib, list, own.Count);
            gameFolder = ownFolder ? Path.Combine(parent, Placement.SafeName(Path.GetFileNameWithoutExtension(mainItem.Name))) : parent;
        }
        else
        {
            name = game!.Name; maker = game.Manufacturer; year = game.Year;
            gameFolder = Path.GetDirectoryName(game.File!) ?? null;
            ownFolder = own.ContainsKey(game);
        }
        var rom = !string.IsNullOrWhiteSpace(r.Rom) ? r.Rom.Trim() : foundRom ?? game?.Values.GetValueOrDefault("Rom");

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (game != null) foreach (var kv in game.Values) values[kv.Key] = kv.Value;
        values["GameFolder"] = gameFolder ?? "";
        values["Name"] = Placement.SafeName(name);
        if (rom != null) values["Rom"] = rom;

        // A rule's condition (a path that must be there) is looked up once per plan. A table with a folder of its own
        // that does not meet it is filed like the list's other such tables.
        var others = ownFolder ? own.Where(kv => kv.Key != game).Select(kv => kv.Value).ToList() : null;
        var held = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool Holds(PlacementRule rule) => string.IsNullOrWhiteSpace(rule.IfExists)
            || (held.TryGetValue(rule.IfExists, out var h) ? h : held[rule.IfExists] = Placement.Holds(rule, values, others));

        var items = new List<PlanItem>();
        var moves = new List<(Staged, string?)>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? mainDest = null;
        foreach (var i in staged)
        {
            bool isMain = i == mainItem;
            var rule = isMain ? new PlacementRule { Pattern = source.Pattern, Target = "{GameFolder}" } : Placement.Match(list, i.Name, Holds);
            if (isMain && !isNew && !string.Equals(Path.GetFileName(game!.File), i.Name, StringComparison.OrdinalIgnoreCase))
                rule = new PlacementRule { Pattern = source.Pattern, Target = "{GameFolder}" }; // a second table file joins the game's folder
            if (rule == null) { items.Add(new(i.Key, i.Name, i.Size, null, null, false, false, true, false)); moves.Add((i, null)); continue; }
            if (rule.Target.Length == 0) { items.Add(new(i.Key, i.Name, i.Size, rule.Pattern, null, false, true, false, isMain)); continue; }
            var dir = Placement.ResolveTarget(rule.Target, values);
            if (dir == null)
            {
                items.Add(new(i.Key, i.Name, i.Size, rule.Pattern, null, false, false, false, isMain));
                moves.Add((i, null));
                continue;
            }
            var dest = Path.Combine(dir, i.Name);
            // A zip with the same file in two of its folders: the first is placed, the other left out. Never the table
            // file: there is one (two are refused above).
            if (!taken.Add(dest)) { items.Add(new(i.Key, i.Name, i.Size, rule.Pattern, null, false, true, false, isMain)); continue; }
            if (isMain) mainDest = isNew || replaceTable ? dest : game!.File;
            items.Add(new(i.Key, i.Name, i.Size, rule.Pattern, dest, File.Exists(dest) || (isMain && replaceTable), false, false, isMain));
            moves.Add((i, dest));
        }
        // Replacing: the old table's own files (named like it) that no new file replaces follow the new name, so VPX
        // still finds the backglass and the table's settings.
        var renamed = new List<string>();
        if (replaceTable && mainDest != null)
        {
            var newBase = Path.GetFileNameWithoutExtension(mainDest);
            var dir = Path.GetDirectoryName(oldTable!)!;
            foreach (var from in Placement.RenamedWith(_lib, list, oldTable!))
            {
                var to = Path.Combine(dir, newBase + Path.GetExtension(from));
                if (File.Exists(from) && !File.Exists(to) && !moves.Any(m => string.Equals(m.Item2, to, StringComparison.OrdinalIgnoreCase)))
                    renamed.Add(Path.GetFileName(from));
            }
        }
        // Any new version, under the old name or another: the old one's script does not stay for it.
        var oldScript = game?.File != null && mainDest != null && !(oldTable != null && r.KeepOldTable) ? Placement.OldScript(_lib, list, game.File) : null;
        var targets = list.Placement.Select(p => p.Target).Where(t => t.Length > 0).Append("{GameFolder}").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string? error = items.Any(i => i.Unknown) ? "Some files have no place yet: choose where they go."
            : items.Any(i => !i.Skip && i.Destination == null) ? (rom == null ? "The ROM name is needed for some files: type it in." : "Some files have no place.")
            : null;
        // A new table file (same name or not) for a table that has pictures: ask whether they are taken again. Not when
        // the new file becomes a table of its own: the old table keeps its pictures, the new one gets its own.
        bool hasPictures = !isNew && mainItem != null && !(oldTable != null && r.KeepOldTable)
            && MediaTypes.Screens.Any(t => _lib.FindCapture(game!, t) != null);
        bool newPictures = hasPictures && (r.NewPictures ?? true);
        var dto = new PlanDto(error, isNew, game?.Id, list.Id, name, maker, year, rom, gameFolder, parent, isNew ? parents : new(), items, targets, _launcher.State != LaunchState.Idle,
            oldTable == null ? null : Path.GetFileName(oldTable), oldTable != null && r.KeepOldTable, renamed, oldScript == null ? null : Path.GetFileName(oldScript), hasPictures, newPictures, ownFolder);
        return new(dto, moves, game, list, mainDest) { OldTable = replaceTable ? oldTable : null, OldScript = oldScript, NewPictures = newPictures };
    }


    static async Task<PlanDto> PlanAsync(PlanRequest r)
    {
        var (staged, error) = await Task.Run(() => StageUploads(r.Uploads));
        if (error != null) return new(error, false, null, r.List, null, null, null, null, null, null, new(), new(), new(), false);
        var rom = string.IsNullOrWhiteSpace(r.Rom) ? await Task.Run(() => RomOf(staged)) : r.Rom;
        return await _main.Run(() => MakePlan(r, staged, rom).Dto);
    }

    static async Task<CommitResult> CommitAsync(PlanRequest r)
    {
        var (staged, error) = await Task.Run(() => StageUploads(r.Uploads));
        if (error != null) return new(error, false, null, 0, 0);
        var rom = string.IsNullOrWhiteSpace(r.Rom) ? await Task.Run(() => RomOf(staged)) : r.Rom;
        var (early, plan, pictures) = await _main.Run<(CommitResult?, Planned?, string?)>(() =>
        {
            var p = MakePlan(r, staged, rom);
            if (p.Dto.Error != null) return (new CommitResult(p.Dto.Error, false, null, 0, 0), null, null);
            if (_launcher.State != LaunchState.Idle)
            {
                var id = Guid.NewGuid().ToString("N")[..8];
                _waiting.Add((id, r));
                AddJob(new JobDto(id, $"Place the files of {p.Dto.Name}", "waiting", "Waiting for the game on the cabinet to end", p.Dto.GameId, DateTime.Now));
                Log.Info($"setup of {p.Dto.Name} waits for the game to end");
                return (new CommitResult(null, true, null, 0, 0), null, null);
            }
            BeginFileWork();
            return (null, p, p.NewPictures && p.Game != null ? _lib.CaptureDir(p.Game) : null);
        });
        if (early != null) return early;
        return await WithFileWork(() => PlaceFiles(plan!, pictures), moved => moved.Error != null
            ? new CommitResult(moved.Error, false, null, moved.Placed, moved.Archived)
            : Placed(plan!, r, moved));
    }

    // ------------------------------------------------------------------ file work (off the main thread)

    // Moves for the companion (placing, removing, restoring) run on a worker thread, one at a time, so a big table
    // never stalls the wheel. While one runs no game may start (Launch says why); the library changes that follow
    // are made back on the main thread.
    static int _fileWork; // main thread only
    static readonly SemaphoreSlim _fileGate = new(1, 1);
    static bool FileWorkBusy => _fileWork > 0;

    /// <summary>Main thread: counts a file job before it is handed to <see cref="WithFileWork"/>.</summary>
    static void BeginFileWork() { _fileWork++; _scanEpoch++; } // a folder listing in flight is out of date now

    /// <summary>
    /// Runs <paramref name="work"/> on a worker thread (after <see cref="BeginFileWork"/> on the main thread), then
    /// <paramref name="then"/> on the main thread with its result. Returns when both are done.
    /// </summary>
    static async Task<T> WithFileWork<TWork, T>(Func<TWork> work, Func<TWork, T> then)
    {
        bool ended = false;
        try
        {
            TWork done;
            await _fileGate.WaitAsync();
            try { done = await Task.Run(work); }
            finally { _fileGate.Release(); }
            return await _main.Run(() => { _fileWork--; ended = true; return then(done); });
        }
        finally
        {
            if (!ended) _ = _main.Run(() => { _fileWork--; });
        }
    }

    sealed record Moved(string? Error, int Placed, int Archived, bool PicturesArchived);

    /// <summary>
    /// Moves the files into place (worker thread, no game running). Replaced files go to the archive first; with new
    /// pictures asked for, the table's old pictures (<paramref name="pictures"/>) go to the archive after the moves.
    /// </summary>
    static Moved PlaceFiles(Planned plan, string? pictures)
    {
        var dto = plan.Dto;
        var moves = plan.Moves.Where(m => m.Destination != null).ToList();
        int archived = 0, placed = 0;
        // The plan was made before this job's turn: another job for the same uploads (a second device, two setups
        // that waited for a game) may have placed them meanwhile. Then nothing is archived or moved, or the files it
        // just placed would go to the archive.
        var gone = moves.Where(m => !File.Exists(m.Item.Path)).Select(m => m.Item.Name).ToList();
        if (gone.Count > 0)
        {
            Log.Warn($"placing files for {dto.Name}: {gone.Count} upload(s) already gone ({string.Join(", ", gone)}); nothing moved");
            return new("These files were already placed (or removed) by another request; nothing was changed.", 0, 0, false);
        }
        try
        {
            var replaced = moves.Select(m => m.Destination!).Where(File.Exists).ToList();
            if (plan.OldTable != null && File.Exists(plan.OldTable)) replaced.Add(plan.OldTable);
            if (plan.OldScript != null && File.Exists(plan.OldScript) && !replaced.Contains(plan.OldScript, StringComparer.OrdinalIgnoreCase)) replaced.Add(plan.OldScript);
            // The old table's own files get the new name too (the plan listed them), before anything else moves. As
            // copies: the ones with the old name go to the archive with the old table, so Put back brings back both.
            if (plan.OldTable != null && dto.Renamed is { Count: > 0 } && plan.MainDestination != null)
            {
                var dir = Path.GetDirectoryName(plan.OldTable)!;
                var newBase = Path.GetFileNameWithoutExtension(plan.MainDestination);
                foreach (var name in dto.Renamed)
                {
                    var from = Path.Combine(dir, name);
                    var to = Path.Combine(dir, newBase + Path.GetExtension(name));
                    if (!File.Exists(from) || File.Exists(to)) continue;
                    File.Copy(from, to);
                    replaced.Add(from);
                }
            }
            if (replaced.Count > 0)
                archived = _archive.Stash(replaced, $"replaced by new files for {dto.Name}")?.Files.Count ?? 0;
            foreach (var (item, dest) in moves)
            {
                Placement.MoveInto(item.Path, dest!);
                placed++;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"placing files for {dto.Name}: {e.Message}");
            return new($"Could not place the files: {e.Message} ({placed} placed; replaced files are in the archive).", placed, archived, false);
        }
        // New pictures for the new version: the old ones go to the archive (restorable), the next play takes them.
        bool picturesArchived = false;
        if (pictures != null && Directory.Exists(pictures))
        {
            try
            {
                archived += _archive.Stash(new[] { pictures }, $"pictures of {dto.Name}, taken again after the update")?.Files.Count ?? 0;
                picturesArchived = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"pictures of {dto.Name} not archived: {e.Message}"); }
        }
        return new(null, placed, archived, picturesArchived);
    }

    /// <summary>After <see cref="PlaceFiles"/> (main thread): the library follows the new files.</summary>
    static CommitResult Placed(Planned plan, PlanRequest r, Moved moved)
    {
        var dto = plan.Dto;
        var moves = plan.Moves.Where(m => m.Destination != null).ToList();
        // The table follows its new file, with its plays and playlists (and its pictures, unless they were archived).
        if (plan.OldTable != null && plan.Game != null && plan.MainDestination != null)
        {
            _lib.MoveToFile(plan.Game, plan.MainDestination);
            Log.Info($"{dto.Name}: {Path.GetFileName(plan.OldTable)} replaced by {Path.GetFileName(plan.MainDestination)} (archived; renamed: {string.Join(", ", dto.Renamed ?? new())})");
        }
        if (moved.PicturesArchived)
        {
            _lib.ClearMediaCache();
            CaptureJob.CapturesSaved = true; // the wheel drops the old pictures it has loaded
        }

        ScanNow();
        var game = plan.Game ?? _lib.Data.Games.FirstOrDefault(g => g.File != null && string.Equals(Path.GetFullPath(g.File), Path.GetFullPath(plan.MainDestination!), StringComparison.OrdinalIgnoreCase));
        if (game != null)
        {
            if (plan.Game == null)
            {
                game.Name = dto.Name ?? game.Name;
                game.Manufacturer = dto.Manufacturer;
                game.Year = dto.Year;
            }
            if (dto.Rom != null) game.Values["Rom"] = dto.Rom;
            var folder = Path.GetDirectoryName(game.File!)!;
            foreach (var (_, dest) in moves)
                if (!Placement.IsBelowOrSame(Path.GetDirectoryName(dest!)!, folder) && !game.Files.Contains(dest!, StringComparer.OrdinalIgnoreCase))
                    game.Files.Add(dest!);
        }
        SaveLibrary(); // the files are in place: a full disk is noted, and the next save tries again
        foreach (var id in r.Uploads) _uploads.Delete(id);
        Log.Info($"{(plan.Game == null ? "added" : "updated")} {dto.Name}: {moved.Placed} file(s) placed, {moved.Archived} archived");
        Refresh();
        Changed("uploads", "archive");
        return new CommitResult(null, false, game?.Id, moved.Placed, moved.Archived);
    }

    static void AddJob(JobDto job)
    {
        _jobs.RemoveAll(j => j.Id == job.Id);
        _jobs.Insert(0, job);
        if (_jobs.Count > 8) _jobs.RemoveRange(8, _jobs.Count - 8);
        Changed("status");
    }

    /// <summary>Setups that waited for a game run once the wheel is back.</summary>
    static void RunWaitingSetups()
    {
        if (_waiting.Count == 0 || _launcher.State != LaunchState.Idle) return;
        var work = _waiting.ToList();
        _waiting.Clear();
        foreach (var (id, r) in work)
        {
            Task.Run(async () =>
            {
                CommitResult result;
                try { result = await CommitAsync(r); }
                catch (Exception e)
                {
                    Log.Error($"a setup that waited for the game failed: {e}");
                    result = new($"Could not place the files: {e.Message}", false, null, 0, 0);
                }
                await _main.Run(() => AddJob(new JobDto(id, _jobs.FirstOrDefault(j => j.Id == id)?.What ?? "Place files",
                    result.Error == null ? "done" : "failed", result.Error ?? $"{result.Placed} file(s) placed", result.GameId, DateTime.Now)));
            });
        }
    }

    // ------------------------------------------------------------------ rules

    static string? AddRule(string listId, PlacementRuleDto rule)
    {
        var list = _lib.GetList(listId);
        if (list == null) return "No such game.";
        var pattern = rule.Pattern.Trim();
        if (pattern.Length == 0 || pattern.Contains('\\') || pattern.Contains('/')) return "The pattern is a file name pattern like *.zip.";
        var target = rule.Target.Trim();
        if (target.Length > 0 && !target.StartsWith("{GameFolder}", StringComparison.OrdinalIgnoreCase) && !Path.IsPathRooted(target))
            return "The place must be the game's folder or a full folder path.";
        list.Placement.RemoveAll(p => p.Pattern.Equals(pattern, StringComparison.OrdinalIgnoreCase));
        list.Placement.Add(new PlacementRule { Pattern = pattern, Target = target });
        _folder.Save(_lib);
        Log.Info($"list {list.Name}: {pattern} → {(target.Length == 0 ? "skip" : target)}");
        return null;
    }

    static string? DeleteRule(string listId, int index)
    {
        var list = _lib.GetList(listId);
        if (list == null || index < 0 || index >= list.Placement.Count) return "No such rule.";
        list.Placement.RemoveAt(index);
        _folder.Save(_lib);
        return null;
    }

    // ------------------------------------------------------------------ a game's files

    /// <summary>The files a game owns: its own folder (when it has one), else its file and same-named files, plus files placed elsewhere.</summary>
    static List<string> OwnedFiles(Game game, out string? folder)
    {
        folder = Placement.GameFolder(_lib, game);
        var files = new List<string>();
        if (folder != null && Directory.Exists(folder)) files.AddRange(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
        else if (game.File != null) files.AddRange(Placement.NamedLike(game.File)); // a shared folder: only files named exactly like the table
        files.AddRange(game.Files.Where(File.Exists));
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static GameFilesDto? GameFiles(string id)
    {
        var g = _lib.GetGame(id);
        if (g == null) return null;
        var files = OwnedFiles(g, out var folder);
        var baseDir = folder ?? (g.File != null ? Path.GetDirectoryName(g.File) : null);
        return new GameFilesDto(g.Id, g.Name, baseDir, folder != null, files.Select(f =>
        {
            var fi = new FileInfo(f);
            bool outside = baseDir == null || !Placement.IsBelow(f, baseDir);
            return new GameFileDto(f, outside ? f : Path.GetRelativePath(baseDir!, f), fi.Length, fi.LastWriteTime, outside);
        }).OrderBy(f => f.Outside).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    static string? OwnedPath(string gameId, string path)
    {
        var g = _lib.GetGame(gameId);
        if (g == null) return null;
        var full = Path.GetFullPath(path);
        return OwnedFiles(g, out _).FirstOrDefault(f => string.Equals(Path.GetFullPath(f), full, StringComparison.OrdinalIgnoreCase));
    }

    const string GameRunning = "A game is running on the cabinet; try again once it has ended.";

    static async Task<string?> RemoveGameFile(string gameId, string path)
    {
        var (error, g, f) = await _main.Run<(string?, Game?, string?)>(() =>
        {
            if (_launcher.State != LaunchState.Idle) return (GameRunning, null, null);
            var game = _lib.GetGame(gameId);
            var file = OwnedPath(gameId, path);
            if (game == null || file == null) return ("That file does not belong to the game.", null, null);
            if (game.File != null && string.Equals(Path.GetFullPath(game.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
                return ("This is the game's own file: remove the game instead.", null, null);
            BeginFileWork();
            return (null, game, file);
        });
        if (error != null) return error;
        return await WithFileWork<string?, string?>(() =>
        {
            try { _archive.Stash(new[] { f! }, $"{Path.GetFileName(f)} removed from {g!.Name}"); return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"Could not move the file to the archive: {e.Message}"; }
        }, moveError =>
        {
            if (!File.Exists(f)) g!.Files.RemoveAll(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase));
            SaveLibrary();
            Refresh();
            Changed("archive");
            return moveError;
        });
    }

    /// <summary>missing: the caller removes it because its file is missing; refused when the file is there again.</summary>
    static async Task<string?> RemoveGame(string gameId, bool missing = false)
    {
        var (error, g, paths) = await _main.Run<(string?, Game?, List<string>?)>(() =>
        {
            if (_launcher.State != LaunchState.Idle) return (GameRunning, null, null);
            var game = _lib.GetGame(gameId);
            if (game == null) return ("No such game.", null, null);
            if (missing)
            {
                if (Placement.RemovalOfMissing(_lib, game) is not { } only) return ($"{game.Name} is there again; it stays in the library.", null, null);
                BeginFileWork();
                return (null, game, only);
            }
            var list = new List<string>();
            var folder = Placement.GameFolder(_lib, game);
            if (folder != null) list.Add(folder);
            else list.AddRange(OwnedFiles(game, out _).Where(x => !game.Files.Contains(x, StringComparer.OrdinalIgnoreCase)));
            // Files placed elsewhere go too, unless another game uses them (a ROM can be shared).
            list.AddRange(game.Files.Where(x => !_lib.Data.Games.Any(o => o != game && o.Files.Contains(x, StringComparer.OrdinalIgnoreCase))));
            // Its pictures go with it: back with the game if the entry is restored, gone if the entry is deleted.
            if (_lib.CaptureDir(game) is { } pictures) list.Add(pictures);
            BeginFileWork();
            return (null, game, list);
        });
        if (error != null) return error;
        var record = System.Text.Json.JsonSerializer.Serialize(g!, Json.Options);
        return await WithFileWork<string?, string?>(() =>
        {
            try { _archive.Stash(paths!, $"{g!.Name} removed", record); return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"Could not move the files to the archive: {e.Message}"; }
        }, moveError =>
        {
            if (moveError != null)
            {
                // What did move is in the archive (and can be put back); the game stays listed.
                Changed("archive");
                return moveError;
            }
            _lib.Data.Games.Remove(g!);
            foreach (var p in _lib.Data.Playlists) p.Games.RemoveAll(x => x.Equals(g!.Id, StringComparison.OrdinalIgnoreCase));
            SaveLibrary();
            Log.Info($"{g!.Name} removed (files archived)");
            Refresh();
            Changed("archive");
            return null;
        });
    }

    static async Task<string?> RestoreArchive(string id)
    {
        var entry = await Task.Run(() => _archive.Get(id));
        var scripts = new List<string>(); // of the versions there now: VPX would run them with the tables put back
        var busy = await _main.Run<string?>(() =>
        {
            if (_launcher.State != LaunchState.Idle) return GameRunning;
            if (entry != null) scripts = Placement.ScriptsLeaving(_lib, entry);
            BeginFileWork();
            return null;
        });
        if (busy != null) return busy;
        return await WithFileWork<(ArchiveEntry? Entry, string? Error), string?>(() =>
        {
            try { return (_archive.Restore(id, scripts), null); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return (null, e.Message); }
        }, done => done.Error ?? Restored(done.Entry!));
    }

    /// <summary>After an archive entry's files are back (main thread): the library finds them again.</summary>
    static string? Restored(ArchiveEntry entry)
    {
        ScanNow();
        if (entry.Game != null && System.Text.Json.JsonSerializer.Deserialize<Game>(entry.Game, Json.Options) is { } saved)
        {
            // The scan found the file again under the same id: bring back what the user had set.
            _lib.Data.Games.RemoveAll(x => x.Id.Equals(saved.Id, StringComparison.OrdinalIgnoreCase));
            saved.Missing = false;
            _lib.Data.Games.Add(saved);
            Log.Info($"{saved.Name} is back");
        }
        SaveLibrary();
        Refresh();
        return null;
    }

    // ------------------------------------------------------------------ a playlist's file in the tables folder

    /// <summary>
    /// Writes a playlist's file into its game's first tables folder, off the main thread. A folder that cannot be
    /// written is a message for the companion, nothing more.
    /// </summary>
    static async Task<(string? Error, string? Path)> SavePlaylistToFolder(string id)
    {
        var (error, file, folder, before) = await _main.Run<(string?, PlaylistFile?, string?, string?)>(() =>
        {
            if (_lib.Data.Playlists.FirstOrDefault(x => x.Id == id) is not { } p) return ("No such playlist.", null, null, null);
            if (PlaylistTransfer.IsFromFile(p)) return ("This playlist already comes from a file in the tables folder.", null, null, null);
        if (PlaylistTransfer.IsFromProfile(p)) return ("This playlist comes with the game, so other cabinets have it already. Make a copy to save one of your own.", null, null, null);
            var list = p.List == null ? null : _lib.GetList(p.List);
            if (list == null || list.Sources.Count == 0 || string.IsNullOrWhiteSpace(list.Sources[0].Folder))
                return ("Only a playlist of a game with a tables folder can be saved there. Use Export for this one.", null, null, null);
            // The id first: a scan that finds the file knows it is this playlist's, not a second one.
            if (p.FileId == null)
            {
                p.FileId = Guid.NewGuid().ToString("D");
                _folder.Save(_lib);
            }
            // The file it wrote before counts only while it is in one of the game's folders (the playlist may have moved to another game).
            var saved = p.File != null && list.Sources.Any(s => !string.IsNullOrWhiteSpace(s.Folder) && Placement.IsBelow(p.File, s.Folder)) ? p.File : null;
            return (null, PlaylistTransfer.Export(_lib.Data, p), list.Sources[0].Folder, saved);
        });
        if (error != null) return (error, null);
        string path;
        try { path = await Task.Run(() => PlaylistTransfer.SaveToFolder(folder!, before, file!)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn($"companion: playlist {file!.Name} not saved to {folder}: {e.Message}");
            return ($"The tables folder ({folder}) could not be written to, so the playlist was not saved there: {e.Message}", null);
        }
        await _main.Run(() =>
        {
            if (_lib.Data.Playlists.FirstOrDefault(x => x.Id == id) is not { } p) return;
            p.File = path;
            SaveLibrary();
            Log.Info($"companion: playlist {p.Name} saved to {path} ({file!.Games.Count} tables)");
        });
        return (null, path);
    }

    // ------------------------------------------------------------------ test launch

    static string? TestLaunch(string gameId)
    {
        if (_launcher.State != LaunchState.Idle) return "A game is already running on the cabinet.";
        if (FileWorkBusy) return "Files are still being moved on the cabinet; try again in a moment.";
        var g = _lib.GetGame(gameId);
        if (g == null) return "No such game.";
        if (g.Missing) return "The game's file is missing.";
        _menus.Clear();
        if (_view == View.Attract) LeaveAttract();
        _trial = new TestDto(g.Id, g.Name, "starting", null, null, null, DateTime.Now);
        _testCloseAsked = false;
        Log.Info($"companion: test launch of {g.Name}");
        Launch(g, null);
        if (_launcher.State == LaunchState.Idle && _trial.Phase == "starting")
            _trial = _trial with { Phase = "done", Clean = false, Message = "It could not be started. Check its program under Games > How it starts; the log in a report (Cabinet > Download a report) says why." };
        Changed("status");
        return null;
    }

    static void OnTestState(LaunchState state)
    {
        if (_trial == null || _trial.Phase == "done") return;
        if (state == LaunchState.Playing && _trial.WindowAfter == null)
        {
            var after = Math.Round(Now - _launchClock, 1);
            // Long enough for the first capture of games without pictures, then the game is asked to close.
            var tg = _lib.GetGame(_trial.GameId);
            var capture = _capture != null ? (tg?.CaptureDelay ?? _lib.GetList(tg?.List ?? "")?.CaptureDelay ?? 12) + 8 : 8;
            _testCloseAt = Now + capture;
            _trial = _trial with { Phase = "playing", WindowAfter = after, Message = $"Window up after {after} s; closing it in {capture} s" };
            Changed("status");
        }
    }

    static void TickTest()
    {
        if (_trial is not { Phase: "playing" } || _testCloseAsked || Now < _testCloseAt) return;
        // A game still being captured (it may have loaded slowly) runs until its frames are taken, a minute at most.
        if (_capture is { Done: false } && Now < _testCloseAt + 60) return;
        _testCloseAsked = true;
        _trial = _trial with { Phase = "closing" };
        _launcher.RequestClose();
        Changed("status");
    }

    static bool EndTest(LaunchResult r)
    {
        if (_trial == null || _trial.Phase == "done") return false;
        bool clean = r.Outcome == LaunchOutcome.Played && _testCloseAsked;
        var msg = r.Outcome switch
        {
            LaunchOutcome.Played when _testCloseAsked => $"Started, window up after {_trial.WindowAfter} s, closed cleanly.",
            LaunchOutcome.Played => $"It ended by itself after {r.Seconds:0} s: {r.Message}",
            LaunchOutcome.ForceClosed => $"Started, window up after {_trial.WindowAfter} s, but it had to be forced closed.",
            _ => $"Failed: {r.Message}",
        };
        _trial = _trial with { Phase = "done", Clean = clean, Message = msg };
        Log.Info($"test launch of {_trial.Name}: {msg}");
        Changed("status");
        return true;
    }
}
