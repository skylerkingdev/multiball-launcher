using System.Collections.Concurrent;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using Multiball.Core;
using Multiball.Launch;
using Multiball.Platform;
using Multiball.Web;
using SkiaSharp;

namespace Multiball.App;

/// <summary>The app's side of the companion: everything runs on the main thread, between frames.</summary>
unsafe static partial class Program
{
    static readonly MainThread _main = new();
    static CompanionServer? _companion;
    static readonly DateTime _startedAt = DateTime.Now;
    static DateTime? _gameSince;
    static string? _pendingAction;
    static HashSet<string> _seenProblems = new();
    static string SeenPath => Path.Combine(_folder.Root, "problems-seen.json");

    static void Changed(params string[] what)
    {
        if (_companion == null) return;
        foreach (var w in what) _companion.Hub.Changed(w);
    }

    static void StartCompanion()
    {
        try { _seenProblems = File.Exists(SeenPath) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(SeenPath)) ?? new() : new(); }
        catch (Exception e) when (e is JsonException or IOException) { _seenProblems = new(); }

        Health.ClearNotes("Companion");
        // Its port taken by another program: the next free one of the nine after it, said in Problems (bookmarks and
        // the Start menu link use the usual port).
        string? firstError = null;
        for (int port = Fixed.CompanionPort; port < Fixed.CompanionPort + 10 && port <= 65535; port++)
        {
            try
            {
                var pairing = new Pairing(Path.Combine(_folder.Root, "devices.json"));
                _companion = CompanionServer.Start(port, new Backend(), pairing, new LiveHub(), _uploads).GetAwaiter().GetResult();
                _companionPort = port;
                Log.Info($"companion: {CompanionAddress()} ({pairing.Devices().Count} paired devices)");
                if (port != Fixed.CompanionPort)
                    Health.Note("Companion", $"Port {Fixed.CompanionPort} is used by another program, so the companion is at {CompanionAddress()} for now. Close that program and restart Multiball Launcher to get the usual address back.");
                return;
            }
            catch (Exception e)
            {
                firstError ??= e.Message;
                Log.Warn($"companion could not start on port {port}: {e.Message}");
                _companion = null;
            }
        }
        Log.Error($"companion could not start: {firstError}");
        Health.Note("Companion", $"The companion could not start ({firstError}), so phones and computers can't manage the cabinet. Try System > Power > Restart Multiball Launcher; if it keeps happening, make a report (System > Status and upkeep).");
    }

    /// <summary>The port the companion runs on (its usual one unless that was taken).</summary>
    static int _companionPort;

    static void StopCompanion()
    {
        if (_companion == null) return;
        try { _companion.DisposeAsync().AsTask().Wait(4000); } catch { }
        _companion = null;
    }

    /// <summary>The address to type on a phone: this PC's address on the home network.</summary>
    static string CompanionAddress() => $"http://{LocalAddress() ?? Environment.MachineName}:{(_companionPort > 0 ? _companionPort : Fixed.CompanionPort)}";

    static string? _localAddress;
    static double _localAddressAt = double.NegativeInfinity;

    /// <summary>
    /// The address Windows would use to reach the internet (the adapter on the default route: no packet is sent),
    /// unless it is a VPN's; else the first private address of a real adapter. Kept for a minute.
    /// </summary>
    static string? LocalAddress()
    {
        if (Now - _localAddressAt < 60) return _localAddress;
        _localAddressAt = Now;
        try
        {
            var nics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)
                            && !Virtual(n.Description) && !Virtual(n.Name))
                .ToList();
            var real = nics.SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(a => (n, a.Address)))
                .Where(x => x.Address.AddressFamily == AddressFamily.InterNetwork && !x.Address.ToString().StartsWith("169.254."))
                .ToList();
            string? routed = null;
            try
            {
                using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                probe.Connect("192.0.2.1", 9); // a documentation address: only the route is looked up
                routed = (probe.LocalEndPoint as System.Net.IPEndPoint)?.Address.ToString();
            }
            catch (SocketException) { }
            _localAddress = real.Any(x => x.Address.ToString() == routed) ? routed
                : real.OrderByDescending(x => x.n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)))
                      .ThenByDescending(x => Private(x.Address))
                      .Select(x => x.Address.ToString()).FirstOrDefault();
        }
        catch (NetworkInformationException) { _localAddress = null; }
        return _localAddress;
    }

    static bool Virtual(string s) =>
        new[] { "virtual", "vpn", "hyper-v", "vethernet", "vmware", "virtualbox", "tap-", "wireguard", "tailscale", "zerotier", "wintun", "nordlynx", "loopback", "bluetooth" }
            .Any(k => s.Contains(k, StringComparison.OrdinalIgnoreCase));

    static bool Private(System.Net.IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    // ------------------------------------------------------------------ problems seen

    static List<ProblemDto> CurrentProblems()
    {
        var list = new List<ProblemDto>();
        foreach (var g in ProblemGames())
        {
            var s = _lib.StatsFor(g.Id);
            var key = "game:" + g.Id;
            list.Add(new(key, "game", $"{g.Name} is hidden after failing {_lib.AutoHideAfter} times", s.LastFailure ?? "", s.LastFailureAt, _seenProblems.Contains(key), g.Id));
        }
        if (Updater.LastProblem() is { } u)
        {
            var key = "update:" + u.Text;
            list.Add(new(key, "health", "Update", u.Text, u.At, _seenProblems.Contains(key), null));
        }
        foreach (var i in _health.Items.Where(i => i.Status != HealthStatus.Ok))
        {
            var key = $"health:{i.Area}:{i.Message}";
            list.Add(new(key, i.Status == HealthStatus.Repaired ? "repaired" : "health", i.Area, i.Message, _health.At, _seenProblems.Contains(key), null, i.MissingIn, i.EmptyArchive));
        }
        return list;
    }

    /// <summary>The wheel's problem badge: problems that need the user and were not seen in the companion yet.</summary>
    static int UnseenProblems() => CurrentProblems().Count(p => p.Kind != "repaired" && !p.Seen);

    static void UpdateProblemBadge()
    {
        _problemCount = UnseenProblems();
        Changed("problems", "status");
    }

    // ------------------------------------------------------------------ pairing on the wheel

    static Menu? _pairMenu;

    static void ShowPairing(string code, DateTime expiresUtc)
    {
        if (_pairMenu != null) _menus.Remove(_pairMenu);
        _pairMenu = null;
        if (string.IsNullOrEmpty(code)) return;
        if (_view == View.Attract) LeaveAttract();
        var items = new List<MenuItem>();
        // This PC's browser opens the companion with the code filled in: in a window, or on a cabinet with a keyboard
        // and mouse plugged in.
        items.Add(new MenuItem("Open in browser", () => { OpenCompanionHere(); _menus.Clear(); _pairMenu = null; }));
        items.Add(new MenuItem("Done", () => { _companion?.Pairing.CancelCode(); _menus.Clear(); _pairMenu = null; }));
        var m = new Menu("Pair a phone or computer", items);
        var address = CompanionAddress();
        m.Lines.Add("Scan this with a phone on the home network, or open");
        m.Lines.Add($"    {address}");
        m.Lines.Add($"and enter the code    {code[..3]} {code[3..]}");
        m.Lines.Add($"The code works once, until {expiresUtc.ToLocalTime():HH:mm}.");
        m.Qr = QrModules($"{address}/#pair={code}");
        _menus.Add(m);
        _pairMenu = m;
        _input.Reset(Now);
    }

    /// <summary>The QR code's modules for a link, quiet zone included; null if it cannot be made.</summary>
    static bool[,]? QrModules(string text)
    {
        try
        {
            using var gen = new QRCoder.QRCodeGenerator();
            using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
            var rows = data.ModuleMatrix;
            var m = new bool[rows.Count, rows.Count];
            for (int r = 0; r < rows.Count; r++)
                for (int c = 0; c < rows.Count; c++) m[r, c] = rows[r][c];
            return m;
        }
        catch (Exception e) { Log.Warn($"pairing QR code: {e.Message}"); return null; }
    }

    static void PairFromWheel()
    {
        if (_companion == null) { Toast("The companion could not start: try System > Power > Restart Multiball Launcher", error: true); return; }
        var code = _companion.Pairing.NewCode();
        ShowPairing(code, _companion.Pairing.CurrentCode!.Value.Expires);
    }

    // ------------------------------------------------------------------ actions that wait for the game to end

    static void RunPendingAction()
    {
        if (_pendingAction == null || _launcher.State != LaunchState.Idle) return;
        var a = _pendingAction;
        _pendingAction = null;
        DoAction(a);
    }

    static string? DoAction(string name)
    {
        bool playing = _launcher.State != LaunchState.Idle;
        switch (name)
        {
            case "close-game":
                if (!playing) return "No game is running.";
                Log.Info("companion: close the game");
                _launcher.RequestClose();
                return null;
            case "restart-multiball" or "restart" or "shutdown":
                if (name != "restart-multiball" && _noPower) return "Power actions are turned off in the cabinet's settings.";
                if (playing)
                {
                    Log.Info($"companion: {name} after closing the game");
                    _pendingAction = name;
                    _launcher.RequestClose();
                    Changed("status");
                    return null;
                }
                if (name == "restart-multiball") RestartSelf("from the companion");
                else PowerAction(restart: name == "restart");
                return null;
            default:
                return $"Unknown action '{name}'.";
        }
    }

    // ------------------------------------------------------------------ the backend


    sealed class Backend : ICompanionBackend
    {
        public Task<StatusDto> Status() => _main.Run(() =>
        {
            var state = _launcher.State switch
            {
                LaunchState.Idle => "wheel",
                LaunchState.Starting => "starting",
                _ => "playing",
            };
            var game = state != "wheel" && _lastGameId != null && _lib.GetGame(_lastGameId) is { } g ? new GameRef(g.Id, g.Name) : null;
            return new StatusDto(
                typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?", Environment.MachineName, CompanionAddress(), _startedAt,
                state, game, game != null ? _gameSince : null, _pendingAction,
                _lib.Visible().Count, _lib.Data.Lists.Count, UnseenProblems(), _health.NeedsUser, !_noPower,
                _jobs.ToList(), _trial, BatchInfo());
        });

        public Task<LibraryDto> Library() => _main.Run(() =>
        {
            var bundle = ProfileUpdates.Current;
            var lists = _lib.Data.Lists.Select(l =>
            {
                var p = bundle.Get(l.Profile);
                return new ListDto(l.Id, l.Name, l.Hidden, _lib.Data.Games.Count(g => g.List == l.Id && !g.Missing), l.Capture,
                    l.Sources.Count > 0, l.Placement.Select(r => new PlacementRuleDto(r.Pattern, r.Target, r.IfExists)).ToList(), l.Helpers, l.InAttract,
                    l.Profile, p?.Name, l.NewTables, p != null && ProfileSync.RecipeDiffers(_lib.Data, l, p), l.ProfileFields);
            }).ToList();
            var newSince = DateTime.UtcNow - ProfileSync.NewFor;
            var games = _lib.Data.Games.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Select(g =>
            {
                var s = _lib.Stats.Games.GetValueOrDefault(g.Id);
                return new GameDto(g.Id, g.List, g.Name, g.Manufacturer, g.Year, g.Hidden, g.Favorite, s?.AutoHidden ?? false, g.Missing,
                    g.NoCapture, s?.Plays ?? 0, s?.LastPlayed, _lib.FindCapture(g, MediaTypes.Playfield) != null, g.File, g.PlaylistsOnly, g.CaptureDelay, _lib.GetList(g.List)?.CaptureDelay ?? 12, g.Override?.Helpers,
                    g.Added is { } a && a > newSince);
            }).ToList();
            var playlists = _lib.Data.Playlists.Select(p => new PlaylistDto { Id = p.Id, Name = p.Name, List = p.List, Color = p.Color, InAttract = p.InAttract, StartHere = p.StartHere, Off = p.Off, Games = p.Games.ToList(), ReadOnly = PlaylistTransfer.IsReadOnly(p), Source = PlaylistTransfer.IsFromFile(p) ? "file" : PlaylistTransfer.IsFromProfile(p) ? "profile" : null, File = p.File }).ToList();
            return new LibraryDto(lists, games, playlists, _lib.Data.Wheel);
        });

        public Task<string?> SetWheel(WheelLayout w) => _main.Run<string?>(() =>
        {
            if (w.Menus is not ("levels" or "single")) return "Menus is levels or single.";
            if (w.StartOn is not ("last" or "top")) return "Start on is last or top.";
            if (string.IsNullOrWhiteSpace(w.AllLabel)) w.AllLabel = "All games";
            w.AllLabel = w.AllLabel.Trim();
            _lib.Data.Wheel = w;
            _folder.Save(_lib);
            Log.Info($"companion: wheel layout {w.Menus}, all = {w.AllLabel}, built-ins {w.Favorites}/{w.RecentlyPlayed}/{w.MostPlayed}, start on {w.StartOn}");
            _view = View.Wheel; // the menus may have changed shape under the cabinet
            Refresh();
            return null;
        });

        /// <summary>Puts lists (or playlists) in the order given; ids not named keep their place after them.</summary>
        public Task<string?> Order(string what, List<string> ids) => _main.Run<string?>(() =>
        {
            static List<T> Sort<T>(List<T> items, Func<T, string> id, List<string> order) =>
                items.OrderBy(x => { int i = order.FindIndex(o => o.Equals(id(x), StringComparison.OrdinalIgnoreCase)); return i < 0 ? int.MaxValue : i; }).ToList();
            if (what == "lists") _lib.Data.Lists = Sort(_lib.Data.Lists, l => l.Id, ids);
            else if (what == "playlists") _lib.Data.Playlists = Sort(_lib.Data.Playlists, p => p.Id, ids);
            else return "Order lists or playlists.";
            _folder.Save(_lib);
            Refresh();
            return null;
        });

        public Task<string?> UpdateGame(string id, GamePatch p) => _main.Run<string?>(() =>
        {
            var g = _lib.GetGame(id);
            if (g == null) return "No such game.";
            if (p.Name != null)
            {
                if (string.IsNullOrWhiteSpace(p.Name)) return "The name cannot be empty.";
                g.Name = p.Name.Trim();
            }
            if (p.Manufacturer != null || p.ClearEmpty) g.Manufacturer = string.IsNullOrWhiteSpace(p.Manufacturer) ? (p.ClearEmpty ? null : g.Manufacturer) : p.Manufacturer.Trim();
            if (p.Year != null) g.Year = p.Year is >= 1930 and <= 2100 ? p.Year : g.Year;
            else if (p.ClearEmpty) g.Year = null;
            if (p.Hidden != null) g.Hidden = p.Hidden.Value;
            if (p.Favorite != null) g.Favorite = p.Favorite.Value;
            if (p.CaptureDelay != null)
            {
                if (p.CaptureDelay < 0 || p.CaptureDelay > 120) return "The capture delay is 1 to 120 seconds.";
                g.CaptureDelay = p.CaptureDelay == 0 ? null : p.CaptureDelay;
            }
            if (p.NoCapture != null && g.NoCapture != p.NoCapture.Value) { g.NoCapture = p.NoCapture.Value; _lib.ClearMediaCache(); }
            if (p.UseListHelpers) { if (g.Override != null) g.Override.Helpers = null; }
            else if (p.Helpers != null)
            {
                if (CheckHelpers(p.Helpers) is { } bad) return bad;
                (g.Override ??= new RecipeOverride()).Helpers = p.Helpers;
            }
            if (p.PlaylistsOnly != null) g.PlaylistsOnly = p.PlaylistsOnly.Value;
            _folder.Save(_lib);
            Log.Info($"companion: {g.Name} changed");
            Refresh();
            return null;
        });

        /// <summary>Tidies helper programs in place; returns an error if one has no program.</summary>
        static string? CheckHelpers(List<Helper> helpers)
        {
            foreach (var h in helpers)
            {
                h.Target = h.Target?.Trim().Trim('"') ?? "";
                if (h.Target.Length == 0) return "Each program to run needs a program path.";
                h.Name = string.IsNullOrWhiteSpace(h.Name) ? Path.GetFileNameWithoutExtension(h.Target) : h.Name.Trim();
                h.Arguments = h.Arguments?.Trim() ?? "";
                h.CloseTarget = string.IsNullOrWhiteSpace(h.CloseTarget) ? null : h.CloseTarget.Trim().Trim('"');
                h.CloseArguments = h.CloseArguments?.Trim() ?? "";
                h.WorkingDirectory = string.IsNullOrWhiteSpace(h.WorkingDirectory) ? null : h.WorkingDirectory.Trim();
                h.CloseTimeout = Math.Clamp(h.CloseTimeout, 1, 60);
            }
            return null;
        }

        public Task<string?> UpdateList(string id, ListPatch p) => _main.Run<string?>(() =>
        {
            var l = _lib.GetList(id);
            if (l == null) return "No such game.";
            if (p.Hidden == true && !l.Hidden && _lib.Data.Lists.Count(x => !x.Hidden) <= 1) return "The last game on the wheel cannot be hidden.";
            if (p.Hidden != null) l.Hidden = p.Hidden.Value;
            if (!string.IsNullOrWhiteSpace(p.Name)) l.Name = p.Name.Trim();
            if (p.Capture != null) l.Capture = p.Capture.Value;
            if (p.InAttract != null) l.InAttract = p.InAttract.Value;
            if (p.NewTables != null)
            {
                if (p.NewTables is not ("show" or "hide")) return "New tables are show or hide.";
                l.NewTables = p.NewTables;
            }
            if (p.Helpers != null)
            {
                if (CheckHelpers(p.Helpers) is { } bad) return bad;
                l.Helpers = p.Helpers;
            }
            _folder.Save(_lib);
            Log.Info($"companion: list {l.Name} changed");
            Refresh();
            return null;
        });

        public Task<(string? Error, string? Id)> SavePlaylist(string? id, PlaylistDto dto) => _main.Run<(string?, string?)>(() =>
        {
            if (string.IsNullOrWhiteSpace(dto.Name)) return ("The playlist needs a name.", null);
            if (dto.List != null && _lib.GetList(dto.List) == null) return ("No such game.", null);
            var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in _lib.Data.Games) known.TryAdd(g.Id, g.Id);
            var games = dto.Games.Where(known.ContainsKey).Select(x => known[x]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Playlist? p;
            if (id == null)
            {
                p = new Playlist { Id = PlaylistTransfer.NewId(_lib.Data, dto.Name) };
                _lib.Data.Playlists.Add(p);
            }
            else
            {
                p = _lib.Data.Playlists.FirstOrDefault(x => x.Id == id);
                if (p == null) return ("No such playlist.", null);
            }
            if (!string.IsNullOrEmpty(dto.Color) && !System.Text.RegularExpressions.Regex.IsMatch(dto.Color, "^#[0-9a-fA-F]{6}$"))
                return ("A color is written #rrggbb.", null);
            // A playlist from a file in the tables folder, or one that comes with the game's profile: its name, game
            // and tables are the file's or the profile's. How it shows on this cabinet (on or off, color, attract
            // mode, start here) is set here.
            if (PlaylistTransfer.IsReadOnly(p))
            {
                if (dto.Name.Trim() != p.Name || !string.Equals(dto.List, p.List, StringComparison.OrdinalIgnoreCase) || !games.SequenceEqual(p.Games, StringComparer.OrdinalIgnoreCase))
                    return (PlaylistTransfer.IsFromFile(p) ? FromFile : "This playlist comes with the game, so its name and tables cannot be changed here. Make a copy to change it.", null);
                p.Color = string.IsNullOrEmpty(dto.Color) ? null : dto.Color.ToLowerInvariant();
                p.InAttract = dto.InAttract;
                _lib.SetStartHere(p, dto.StartHere ?? p.StartHere);
                p.Off = dto.Off ?? p.Off;
                _folder.Save(_lib);
                Log.Info($"companion: playlist {p.Name} ({p.Id}) set{(p.StartHere ? ", start here" : "")}{(p.Off ? ", off" : "")}");
                Refresh();
                return (null, p.Id);
            }
            p.Name = dto.Name.Trim();
            p.List = dto.List;
            p.Color = string.IsNullOrEmpty(dto.Color) ? null : dto.Color.ToLowerInvariant();
            p.InAttract = dto.InAttract;
            // Also when only the list changed: the mark does not follow a playlist to "all games", and a list has one.
            _lib.SetStartHere(p, dto.StartHere ?? p.StartHere);
            p.Off = dto.Off ?? p.Off;
            p.Games = games;
            _folder.Save(_lib);
            Log.Info($"companion: playlist {p.Name} saved ({p.Games.Count} games{(p.StartHere ? ", start here" : "")}{(p.Off ? ", off" : "")})");
            Refresh();
            return (null, p.Id);
        });

        const string FromFile = "This playlist comes from a file in the tables folder, so it cannot be changed here. Make a copy to change it.";

        public Task<PlaylistFile?> ExportPlaylist(string id) => _main.Run(() =>
        {
            if (_lib.Data.Playlists.FirstOrDefault(x => x.Id == id) is not { } p) return null;
            // The file carries an id, so that it is the same playlist wherever it ends up, this cabinet's tables folder included.
            if (!PlaylistTransfer.IsReadOnly(p) && p.FileId == null)
            {
                p.FileId = Guid.NewGuid().ToString("D");
                _folder.Save(_lib);
            }
            return PlaylistTransfer.Export(_lib.Data, p);
        });

        public Task<(string? Error, string? Path)> SavePlaylistToFolder(string id) => Program.SavePlaylistToFolder(id);

        public Task<(string? Error, string? Id)> CopyPlaylist(string id) => _main.Run<(string?, string?)>(() =>
        {
            if (_lib.Data.Playlists.FirstOrDefault(x => x.Id == id) is not { } p) return ("No such playlist.", null);
            var copy = PlaylistTransfer.Copy(_lib.Data, p);
            _lib.Data.Playlists.Insert(_lib.Data.Playlists.IndexOf(p) + 1, copy);
            _folder.Save(_lib);
            Log.Info($"companion: playlist {p.Name} copied as {copy.Name}");
            Refresh();
            return (null, copy.Id);
        });

        public Task<PlaylistImport> ImportPlaylist(PlaylistFile file) => _main.Run(() =>
        {
            var r = PlaylistTransfer.Import(_lib.Data, file);
            if (r.Playlist is not { } p) return r;
            _lib.Data.Playlists.Add(p);
            _folder.Save(_lib);
            Log.Info($"companion: playlist {p.Name} imported ({r.Matched} tables found, {r.Missing.Count} not here)");
            Refresh();
            return r;
        });

        public Task<string?> DeletePlaylist(string id) => _main.Run<string?>(() =>
        {
            var p = _lib.Data.Playlists.FirstOrDefault(x => x.Id == id);
            if (p == null) return "No such playlist.";
            if (PlaylistTransfer.IsFromFile(p))
                return $"This playlist comes from a file in the tables folder{(p.File != null ? $" ({p.File})" : "")}, so it comes back as long as the file is there. Turn it off under Settings, or remove the file.";
            _lib.Data.Playlists.Remove(p);
            _folder.Save(_lib);
            Log.Info($"companion: playlist {p.Name} deleted{(PlaylistTransfer.IsFromProfile(p) ? " (it came with the game, and does not come back)" : "")}");
            Refresh();
            return null;
        });

        public Task<ProblemsDto> Problems() => _main.Run(() => new ProblemsDto(CurrentProblems(), HealthItems(), _health.At));

        static List<HealthItemDto> HealthItems() => _health.Items.Select(i => new HealthItemDto(i.Area, i.Status.ToString(), i.Message)).ToList();

        public Task MarkProblemsSeen() => _main.Run(() =>
        {
            _seenProblems = CurrentProblems().Select(p => p.Key).ToHashSet();
            try { AtomicFile.WriteAllText(SeenPath, JsonSerializer.Serialize(_seenProblems)); } catch (IOException) { }
            _problemCount = UnseenProblems();
        });

        public Task<string?> ShowAgain(string gameId) => _main.Run<string?>(() =>
        {
            var g = _lib.GetGame(gameId);
            if (g == null) return "No such game.";
            var s = _lib.StatsFor(g.Id);
            s.AutoHidden = false;
            s.FailuresInARow = 0;
            _folder.SaveStats(_lib);
            Log.Info($"{g.Name} shown again from the companion");
            Refresh();
            return null;
        });

        public Task<ProblemsDto> RunHealth() => _main.Run(() =>
        {
            Program.RunHealth();
            _problemCount = UnseenProblems();
            return new ProblemsDto(CurrentProblems(), HealthItems(), _health.At);
        });

        static string? ScreenType(string type) => MediaTypes.Screens.FirstOrDefault(x => x.Equals(type, StringComparison.OrdinalIgnoreCase));

        public Task<byte[]?> Thumbnail(string gameId, string type, int width) =>
            Thumbs.Get(_main.Run(() => _lib.GetGame(gameId) is { } g && ScreenType(type) is { } t ? _lib.FindCapture(g, t) : null), width,
                type.Equals(MediaTypes.Playfield, StringComparison.OrdinalIgnoreCase) && !_settings.Desktop ? (360 - _settings.PlayfieldRotation % 360) % 360 : 0);

        public Task<string?> Retake(string id, string type) => _main.Run<string?>(() =>
        {
            var g = _lib.GetGame(id);
            if (g == null) return "No such game.";
            if (ScreenType(type) is not { } t) return "The picture is Playfield, Backglass or ScoreDisplay.";
            if (_lib.DeleteCapture(g, t)) Log.Info($"companion: {t} capture of {g.Name} reset");
            Refresh();
            return null;
        });

        public Task<string> WriteReport() => Task.Run(() => Report.Write(_folder, desktopCopy: false));

        public Task<string?> Action(string name) => _main.Run(() => DoAction(name));

        public void ShowPairingCode(string code, DateTime expiresUtc) => _main.Run(() => ShowPairing(code, expiresUtc));

        public Task<PlanDto> Plan(PlanRequest r) => PlanAsync(r);
        public Task<CommitResult> Commit(PlanRequest r) => CommitAsync(r);
        public Task<string?> AddRule(string listId, PlacementRuleDto rule) => _main.Run(() => Program.AddRule(listId, rule));
        public Task<string?> DeleteRule(string listId, int index) => _main.Run(() => Program.DeleteRule(listId, index));
        public Task<GameFilesDto?> GameFiles(string gameId) => _main.Run(() => Program.GameFiles(gameId));
        public Task<TableAboutDto?> TableAbout(string gameId) => App.TableAbout.Get(_folder.Root, _main.Run(() => _lib.GetGame(gameId)));
        public Task<List<NewerDto>> NewerTables() => App.TableAbout.Newer(_folder.Root, _main.Run(() => _lib.Data.Games.Where(g => !g.Missing).ToList()));
        public Task<CompetitionsDto> Competitions() => _main.Run(CompetitionsHere);
        public Task<string?> HaveVersion(string gameId, string? version) => App.TableAbout.Have(_folder.Root, gameId, version);
        public Task<string?> GameFilePath(string gameId, string path) => _main.Run(() => OwnedPath(gameId, path));
        public Task<string?> RemoveGameFile(string gameId, string path) => Program.RemoveGameFile(gameId, path);
        public Task<string?> RemoveGame(string gameId, bool missing = false) => Program.RemoveGame(gameId, missing);
        public Task<string?> TestLaunch(string gameId) => _main.Run(() => Program.TestLaunch(gameId));
        public Task<List<ProfileDto>> Profiles() =>
            _main.Run(() =>
            {
                var all = ProfileUpdates.Current.Profiles.Select(p =>
                    new ProfileDto(p.Id, p.Name, p.Description, ProfileSync.Found(p), p.Tables.Count, ProfileSync.FieldsHere(p),
                        _lib.Data.Lists.Where(l => p.Id.Equals(l.Profile, StringComparison.OrdinalIgnoreCase)).Select(l => l.Name).ToList())).ToList();
                // Where a found game's tables are files: the folders they would come from, to count below.
                var sources = ProfileUpdates.Current.Profiles.Where(p => p.Tables.Count == 0).ToDictionary(p => p.Id, ProfileSync.SourcesHere);
                return (all, sources);
            })
            // Counted off the main thread: the folder may be large, or on a drive that has to wake up.
            .ContinueWith(found => found.Result.all.Select(p =>
            {
                if (!p.Found || !found.Result.sources.TryGetValue(p.Id, out var sources) || sources.Count == 0) return p;
                var listing = Multiball.Core.Library.Enumerate(new[] { new ScanSource(p.Id, sources) });
                return p with { Tables = listing.Lists.Sum(l => l.Files.Count), TablesIn = string.Join(", ", sources.Select(s => s.Folder)) };
            }).ToList(), TaskScheduler.Default);

        public Task<string?> AddFromProfile(ProfileUse u) => _main.Run<string?>(() =>
        {
            if (ProfileUpdates.Current.Get(u.Profile) is not { } p) return "No such profile.";
            var list = ProfileSync.Create(_lib.Data, p, u.Fields, u.Name);
            int added = ScanNow().Added; // a game whose tables are files finds them now
            _folder.Save(_lib);
            Log.Info($"companion: {list.Name} added from the {p.Id} profile ({_lib.Data.Games.Count(g => g.List == list.Id)} tables, {added} found in folders)");
            Refresh();
            return null;
        });

        public Task<List<string>> AddFoundProfiles() => _main.Run(() =>
        {
            var made = ProfileSync.CreateFound(_lib.Data, ProfileUpdates.Current);
            if (made.Count == 0) return new List<string>();
            int added = ScanNow().Added; // games whose tables are files find them now
            _folder.Save(_lib);
            foreach (var list in made)
                Log.Info($"companion: {list.Name} added from the {list.Profile} profile, with every game found ({_lib.Data.Games.Count(g => g.List == list.Id)} tables)");
            Log.Info($"companion: {made.Count} games added as found, {added} tables found in folders");
            Refresh();
            return made.Select(l => l.Name).ToList();
        });

        public Task<string?> AddCustom(CustomGameSpec s) => _main.Run<string?>(() =>
        {
            if (CustomGames.Problem(s) is { } problem) return problem;
            if (CustomGames.Missing(s.Target, s.WorkingDirectory, s.Folder, File.Exists, Directory.Exists) is { } missing) return missing;
            if (CustomGames.NeedsWatch(s.Target, s.WatchProcess) is { } watch) return watch;
            var list = CustomGames.Create(_lib.Data, s);
            int added = ScanNow().Added;
            _folder.Save(_lib);
            Log.Info($"companion: {list.Name} set up by hand ({_lib.Data.Games.Count(g => g.List == list.Id)} entries, {added} found in folders)");
            Refresh();
            return null;
        });

        public Task<string?> RemoveList(string listId) => _main.Run<string?>(() =>
        {
            if (_lib.GetList(listId) is not { } list) return "No such game.";
            if (_launcher.State != LaunchState.Idle || _hidden) return "A game is running: try again when the cabinet is back on the wheel.";
            if (_batch != null) return "A picture run is going: try again after it.";
            int n = CustomGames.Remove(_lib.Data, list);
            _folder.Save(_lib);
            Log.Info($"companion: {list.Name} removed ({n} tables; no files deleted)");
            _view = View.Kinds; // the wheel may have been this game's
            Refresh();
            return null;
        });

        public Task<ControlsDto> Controls() => _main.Run(Program.ControlsDto);
        public Task<string?> SetControlOptions(ControlOptionsDto o) => _main.Run(() =>
            (o.PadExitInGames is { } pad ? Program.SetPadExitInGames(pad) : null)
            ?? (o.ExitTap is { } tap ? Program.SetExitTap(tap) : null));
        public Task<string?> LearnControl(string button) => _main.Run(() => Program.LearnFromCompanion(button));
        public Task<string?> RemoveControl(string button, string input) => _main.Run(() =>
            Enum.TryParse<Act>(button, true, out var a) ? Program.RemoveBinding(a, input) : "No such button.");
        public Task<string?> ResetControls() => _main.Run<string?>(() => { Program.ResetControls(); return null; });

        public Task<ScreensDto> Screens() => _main.Run(Program.ScreensDto);
        public Task<string?> SetScreen(string role, string? devicePath) => _main.Run(() =>
            Enum.TryParse<Role>(role, true, out var r) ? Program.SetScreen(r, string.IsNullOrEmpty(devicePath) ? null : devicePath) : "No such screen.");
        public Task<string?> SetScreenRotation(int degrees) => _main.Run(() => Program.SetRotation(degrees));
        public Task<string?> IdentifyScreens() => _main.Run(Program.Identify);
        public Task<string?> FindScreensAgain() => _main.Run(Program.FindScreensAgain);
        public Task<string?> SetScreenOptions(ScreenOptionsDto o) => _main.Run(() => o.Restore is { } r ? Program.SetRestoreScreens(r) : null);
        public Task<string?> RememberScreenSettings() => _main.Run(Program.RememberScreenSettings);

        public Task<ListSetup?> ListSetup(string listId) => _main.Run(() =>
            _lib.GetList(listId) is { } l ? CustomGames.Read(_lib.Data, l) : null);

        public Task<string?> SaveListSetup(string listId, ListSetup s) => _main.Run<string?>(() =>
        {
            if (_lib.GetList(listId) is not { } list) return "No such game.";
            if (CustomGames.Missing(s.Target, s.WorkingDirectory, s.Folder, File.Exists, Directory.Exists) is { } missing) return missing;
            if (CustomGames.NeedsWatch(s.Target, s.WatchProcess) is { } watch) return watch;
            if (CustomGames.Apply(_lib.Data, list, s, out var added) is { } problem) return problem;
            int found = ScanNow().Added;
            _folder.Save(_lib);
            Log.Info($"companion: {list.Name} setup changed ({added} entries added, {found} found in folders)");
            Refresh();
            return null;
        });

        public Task<string?> LinkProfile(string listId, ProfileUse u) => _main.Run<string?>(() =>
        {
            if (_lib.GetList(listId) is not { } list) return "No such game.";
            if (string.IsNullOrEmpty(u.Profile))
            {
                list.Profile = null;
                list.ProfileRecipeHash = null;
                list.ProfileFields.Clear();
                Log.Info($"companion: {list.Name} follows no profile now");
            }
            else
            {
                if (ProfileUpdates.Current.Get(u.Profile) is not { } p) return "No such profile.";
                ProfileSync.Link(_lib.Data, list, p, u.Fields);
                var r = ProfileSync.Sync(_lib.Data, list, p, DateTime.UtcNow);
                Log.Info($"companion: {list.Name} follows the {p.Id} profile ({r.Added.Count} tables added)");
            }
            _folder.Save(_lib);
            Refresh();
            return null;
        });

        public Task<string?> UseProfileSetup(string listId) => _main.Run<string?>(() =>
        {
            if (_lib.GetList(listId) is not { } list) return "No such game.";
            if (ProfileUpdates.Current.Get(list.Profile) is not { } p) return "It follows no profile this cabinet has.";
            ProfileSync.UseProfileRecipe(_lib.Data, list, p);
            _folder.Save(_lib);
            Log.Info($"companion: {list.Name} takes the {p.Id} profile's launch setup");
            return null;
        });

        public Task<List<PictureScopeDto>> PictureScopes() => _main.Run(Program.PictureScopes);
        public Task<string?> StartPictures(string scopeId, bool all) => _main.Run(() => Program.StartPictures(scopeId, all));
        public Task<string?> StopPictures() => _main.Run<string?>(() =>
        {
            if (_batch == null) return "No picture run is going.";
            StopBatch("stopped from the companion");
            return null;
        });
        public Task<UpdateDto> Update() => _main.Run(UpdateInfo);

        public Task<string?> SetUpdateRing(string ring) => _main.Run<string?>(() =>
        {
            ring = ring.Trim().ToLowerInvariant();
            if (ring is not ("stable" or "early" or "off")) return "The update ring is stable, early or off.";
            _settings.UpdateRing = ring;
            AppSettingsStore.Save(_folder, _settings);
            Log.Info($"companion: updates {ring}");
            if (ring != "off") Updater.CheckSoon(Now);
            return null;
        });

        public Task<string?> SetStartWithWindows(bool on) => _main.Run<string?>(() =>
        {
            if (!Updater.Installed) return "This copy runs from a build folder: install it first.";
            try { Commands.StartWithWindows(_folder, on); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { return $"Could not change it: {e.Message}"; }
            Log.Info($"companion: start with Windows {(on ? "on" : "off")}");
            Program.RunHealth();
            return null;
        });

        public Task<UpdateDto> CheckUpdates() => _main.Run(() =>
        {
            Updater.CheckSoon(Now, asked: true);
            ProfileUpdates.CheckSoon(Now);
            return UpdateInfo() with { Checking = Updater.Installed && Updater.Ring() != "off" };
        });

        static UpdateDto UpdateInfo()
        {
            var state = UpdateState.Load(_folder);
            return new UpdateDto(Updater.Current.ToString(3), Updater.Ring(), Updater.Installed, Updater.Checking, Updater.Ready,
                Updater.Available, state.LastCheckUtc, Updater.Message, state.LastProblem, File.Exists(Commands.StartupShortcut));
        }

        public Task<List<ArchiveEntryDto>> Archive() => Task.Run(() => _archive.Entries()
            .Select(e => new ArchiveEntryDto(e.Id, e.At, e.Reason, e.Size, e.Files.Select(f => f.Original).ToList())).ToList());
        public Task<string?> RestoreArchive(string id) => Program.RestoreArchive(id);
        public Task<string?> DeleteArchive(string id) => Task.Run<string?>(() =>
        {
            try { _archive.Delete(id); return null; }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException) { return e.Message; }
        });
    }
}

/// <summary>Small WebP copies of media for the companion, made off the main thread and kept in memory.</summary>
static class Thumbs
{
    static readonly ConcurrentDictionary<string, byte[]> Cache = new();

    /// <summary>turn: degrees to turn a landscape image (a playfield saved the way the rotated screen shows it).</summary>
    public static async Task<byte[]?> Get(Task<string?> pathTask, int width, int turn = 0)
    {
        var path = await pathTask;
        if (path == null || !File.Exists(path)) return null;
        var key = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|{width}|{turn}";
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var bytes = await Task.Run(() => Make(path, width, turn));
        if (bytes != null)
        {
            if (Cache.Count > 800) Cache.Clear();
            Cache[key] = bytes;
        }
        return bytes;
    }

    static byte[]? Make(string path, int width, int turn)
    {
        try
        {
            using var decoded = ImageLoader.DecodeFile(path);
            if (decoded == null) return null;
            using var turned = turn % 180 != 0 && decoded.Width > decoded.Height ? ImageLoader.Turn(decoded, turn) : null;
            var src = turned ?? decoded;
            int w = Math.Min(width, src.Width), h = Math.Max(1, (int)Math.Round(src.Height * (double)w / src.Width));
            using var scaled = src.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            using var img = SKImage.FromBitmap(scaled ?? src);
            using var data = img.Encode(SKEncodedImageFormat.Webp, 80);
            return data.ToArray();
        }
        catch (Exception e) { Log.Warn($"thumbnail of {path}: {e.Message}"); return null; }
    }
}