using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Multiball.Core;
using Multiball.Launch;
using Multiball.Platform;
using SDL;
using static SDL.SDL3;

namespace Multiball.App;

/// <summary>
/// How the wheel behaves, the same on every PC. These were settings without a control until 0.9.58; what an owner
/// decides has one (which tables attract mode shows is each game's and playlist's "In attract mode").
/// </summary>
static class Fixed
{
    /// <summary>Seconds Start or Exit must be held to open the options or the System menu.</summary>
    public const double HoldSeconds = 0.8;
    /// <summary>Seconds Exit must be held during a game to end it at once.</summary>
    public const double ForceCloseSeconds = 3;
    /// <summary>Idle seconds on the wheel before the wheel and its text fade away to show the playfield.</summary>
    public const double WheelFadeSeconds = 5;
    /// <summary>Idle seconds before attract mode, and before a menu left open is closed.</summary>
    public const int AttractAfterSeconds = 180;
    public const int AttractSecondsPerGame = 12;
    /// <summary>How dark attract mode is, 0 (not dimmed) to 255.</summary>
    public const byte AttractDim = 70;
    /// <summary>Port of the companion web page on the home network; the next free one when another program has it.</summary>
    public const int CompanionPort = 8642;
}

/// <summary>Cabinet settings kept next to the library (settings.json).</summary>
sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    /// <summary>How the wheel is turned on the playfield screen (degrees): 270 for a landscape screen lying in the cabinet.</summary>
    public int PlayfieldRotation { get; set; } = 270;
    /// <summary>The rotation was set in Screens; otherwise it is guessed when the screens are recorded.</summary>
    public bool PlayfieldRotationChosen { get; set; }
    public bool Desktop { get; set; }
    /// <summary>The mode was set: by the first start's guess (from the screens) or a shortcut.</summary>
    public bool ModeChosen { get; set; }
    /// <summary>Key names (SDL names, e.g. "Left Shift") per button: Left, Right, PrevPage, NextPage, Start, Exit.</summary>
    public Dictionary<string, List<string>> Keys { get; set; } = Input.DefaultBindings();
    /// <summary>Controller inputs per button ("Pad a", "Joy button 3"...): see Input.</summary>
    public Dictionary<string, List<string>> Pad { get; set; } = Input.DefaultPadBindings();
    /// <summary>Which defaults Keys and Pad were last brought up to (Input.Migrate); 0 in settings from before 0.9.22.</summary>
    public int ControlsVersion { get; set; }
    /// <summary>
    /// Gamepads are read while a game runs, so holding the pad's Exit closes the game as holding the Exit key does. On by
    /// default (0.9.65): some cabinets have only a gamepad. Off, or with no such controller connected, nothing of ours
    /// touches the controllers during a game.
    /// </summary>
    public bool PadExitInGames { get; set; } = true;
    /// <summary>A tap of Exit closes a running game. Off (the default): Exit is held to close it, and a tap is the game's.</summary>
    public bool ExitTapClosesGames { get; set; }
    /// <summary>The companion was opened in the browser at a first desktop start (done once).</summary>
    public bool CompanionOpened { get; set; }
    /// <summary>Windows virtual-key code of the Exit button, watched while a game runs (27 = Esc).</summary>
    public int ExitVirtualKey { get; set; } = 0x1B;
    /// <summary>
    /// Virtual-key code that takes the running game's pictures when held; 0 = none. Default "5", the usual coin key: every
    /// cabinet has a button for it, and a tap stays a coin.
    /// </summary>
    public int CaptureVirtualKey { get; set; } = 0x35;
    /// <summary>A controller button that takes the pictures instead of the key ("Joy button 3", "Pad y"); null = the key.</summary>
    public string? CapturePad { get; set; }
    /// <summary>Restart and shut down in the System menu really do it.</summary>
    public bool PowerActions { get; set; } = true;
    /// <summary>"stable" (a release installs once it has been out 48 hours), "early" (at once) or "off".</summary>
    public string UpdateRing { get; set; } = "stable";
    /// <summary>Where releases are listed: the project's GitHub Releases, or a folder (tests).</summary>
    public string UpdateFeed { get; set; } = Updater.GitHubFeed;
    /// <summary>Where the signed game profiles are published: a URL folder (the "profiles" GitHub release), or a folder (tests).</summary>
    public string ProfilesFeed { get; set; } = ProfileUpdates.GitHubFeed;
    /// <summary>The monitors of each screen role, recorded at the first start. Empty: record now.</summary>
    public List<ScreenRecord> Screens { get; set; } = new();
    /// <summary>Put a recorded screen back when Windows changed its position, size, refresh rate or rotation.</summary>
    public bool RestoreScreens { get; set; } = true;

}

sealed class ScreenRecord
{
    public string Role { get; set; } = "";
    public string Name { get; set; } = "";
    public string DevicePath { get; set; } = "";
    public string Edid { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double RefreshHz { get; set; }
    public int Rotation { get; set; }
}


static class AppSettingsStore
{
    public static JsonStore<AppSettings> Store(DataFolder f) => new(Path.Combine(f.Root, "settings.json"), 1);
    public static AppSettings Load(DataFolder f) => Store(f).Load();
    /// <summary>Saves; a full disk or a locked file is noted (Problems) rather than ending the program.</summary>
    public static void Save(DataFolder f, AppSettings s)
    {
        try { Store(f).Save(s); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"settings could not be saved: {e.Message}");
            Health.Note("Disk", $"Settings could not be saved ({e.Message}). Is the disk full?");
        }
    }
}

enum View { Wheel, Collections, Kinds, Attract }

/// <summary>
/// The cabinet UI: collections (lists, their playlists, built-ins) → games on a wheel, held-button menus, attract
/// mode, generated cards for games without media, and still capture on first play. Games are started and followed
/// by the Launcher; the wheel comes back with verified focus, also after games in exclusive full screen.
/// </summary>
unsafe static partial class Program
{
    static DataFolder _folder = null!;
    static Library _lib = null!;
    static AppSettings _settings = null!;
    static IPlatform _platform = null!;
    static Launcher _launcher = null!;
    static HelperRunner _helpers = null!;
    static Input _input = null!;
    static readonly List<Screen> _screens = new();
    static ImageLoader _images = null!;
    static readonly Stopwatch _clock = Stopwatch.StartNew();
    static double Now => _clock.Elapsed.TotalSeconds;

    static List<Collection> _collections = new();
    static int _col;
    static List<Game> _games = new();
    static int _sel;
    static float _pos;
    static readonly Dictionary<string, string> _lastGameIn = new();
    static View _view = View.Wheel;
    static int _colSel;
    static float _colPos;
    static readonly List<Menu> _menus = new();

    static bool _hidden, _quit, _noPower, _modeFromShortcut;
    /// <summary>Frames per second in the playfield's corner (--fps, for checking performance).</summary>
    static bool _showFps;
    static int _exitCode;
    static string? _toast;
    static double _toastAt, _letterAt;
    static char _letter;
    static string? _lastGameId;
    static LaunchOption? _lastOption;
    static CaptureJob? _capture;

    static Game? _attractGame, _attractPrev;
    static double _attractAt;
    static readonly Random _random = new();

    // Exit while a game runs (our windows are hidden, so the physical key state is read).
    static bool _gameExitWasDown;
    static readonly Stopwatch _gameExitHeld = new();

    static int _frames;
    static double _fps, _fpsAt;
    static SelfTest? _test;

    static int Main(string[] args)
    {
        _folder = new DataFolder(DataFolder.DefaultRoot());
        Log.Init(_folder.Logs);
        if (args.Length > 0 && !args[0].StartsWith("--")) return Commands.Run(args, _folder);

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error($"CRASH: {e.ExceptionObject}");
        bool afterCrash = args.Contains("--after-crash");
        using var instance = Instance.Claim(Instance.AppMutex, afterCrash || args.Contains("--restarting") ? TimeSpan.FromSeconds(30) : TimeSpan.Zero);
        if (instance == null) { Log.Warn("Multiball Launcher is already running; this copy exits"); return ExitCodes.AlreadyRunning; }
        using var heartbeat = Instance.Heartbeat.Create();
        using var stop = Instance.StopSignal();
        stop.Reset(); // a stale request from before this start does not count
        Log.Info($"Multiball Launcher {typeof(Program).Assembly.GetName().Version} starting, data {_folder.Root}{(afterCrash ? " (restarted after a problem)" : "")}");
        if (afterCrash) Toast("Multiball Launcher restarted after a problem", error: true);
        int code = Run(args, heartbeat, stop);
        Log.Info($"Multiball Launcher exit (code {code})");
        return code;
    }

    static int Run(string[] args, Instance.Heartbeat heartbeat, EventWaitHandle stop)
    {
        // A settings file that could not be read (a mistake made by hand, a full disk) was set aside and its last good copy
        // or the defaults used: say so, as screens and controls may be back to how they were at the first start.
        var settingsStore = AppSettingsStore.Store(_folder);
        _settings = settingsStore.Load();
        foreach (var p in settingsStore.Problems)
        {
            Log.Warn($"settings: {p}");
            Health.Note("Settings", $"settings.json: {p}. Screens and controls may need setting again (System > Settings).");
        }
        AppSettingsStore.Save(_folder, _settings); // writes settings added by this version, with their defaults
        // The Start menu shortcuts say the mode (--cabinet, --desktop): it holds through restarts and updates, as the
        // supervisor passes it on, and becomes the mode a plain start uses.
        _modeFromShortcut = args.Contains("--desktop") || args.Contains("--cabinet");
        if (args.Contains("--desktop")) _settings.Desktop = true;
        else if (args.Contains("--cabinet")) _settings.Desktop = false;
        if (_modeFromShortcut) { _settings.ModeChosen = true; AppSettingsStore.Save(_folder, _settings); }
        _noPower = args.Contains("--no-power") || !_settings.PowerActions;
        _showFps = args.Contains("--fps");
        Updater.Init(_folder, _settings);
        ProfileUpdates.Init(_folder, _settings);
        int ti = Array.IndexOf(args, "--test");
        if (ti >= 0 && ti + 1 < args.Length)
        {
            int ci = Array.IndexOf(args, "--close-after");
            _test = new SelfTest(args[ti + 1], ci >= 0 && ci + 1 < args.Length ? double.Parse(args[ci + 1], System.Globalization.CultureInfo.InvariantCulture) : 20);
        }

        _lib = _folder.Load();
        foreach (var p in _folder.LibraryStore.Problems.Concat(_folder.StatsStore.Problems))
            Health.Note("Library", $"{p}. If tables are missing, the file set aside has them: make a report (System > Status and upkeep) and ask for help.");
        var scan = ScanNow(leaveSettling: true);
        Log.Info($"library: {_lib.Data.Games.Count} games in {_lib.Data.Lists.Count} lists ({scan.Added} new, {scan.Missing} missing, {scan.Moved.Count} moved)");
        SyncProfiles(ProfileUpdates.Current, toast: false); // this version's built-in profiles may be newer
        SaveLibrary();
        ReadCompetitions();
        _collections = _lib.Collections();
        // No games yet (a first start): the wheel says how to add them from the companion.
        if (_collections.Count == 0) Log.Warn("no games yet: add them in the companion (Games → Add a game)");

        _platform = PlatformFactory.Create();
        // Screens first (before any window exists), then the rest of the health check.
        var screenCheck = ScreenCheck.Check(_settings, repair: true);
        _bound = screenCheck.Bound;
        AppSettingsStore.Save(_folder, _settings); // keeps the screens recorded at a first start
        // Copies of game settings files that versions up to 0.9.57 kept and put back before each launch: not done any more.
        try { if (Directory.Exists(Path.Combine(_folder.Root, "protected"))) Multiball.Core.Folders.Delete(Path.Combine(_folder.Root, "protected")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _launcher = new Launcher(_platform);
        _helpers = new HelperRunner(_platform);
        _launcher.StateChanged += OnLaunchState;
        _launcher.Ended += OnLaunchEnded;
        if (Input.Migrate(_settings.Keys, _settings.Pad, _settings.ControlsVersion))
        {
            // Version 3 (0.9.63): the Take pictures key was the media "next track" key when a press was enough; it is held now.
            if (_settings.ControlsVersion < 3 && _settings.CaptureVirtualKey == 0xB0) _settings.CaptureVirtualKey = new AppSettings().CaptureVirtualKey;
            // Version 4 (0.9.65): a gamepad's Exit closes games without a setting to find.
            _settings.PadExitInGames = true;
            Log.Info($"controls: brought up to date (from version {_settings.ControlsVersion} to {Input.ControlsVersion}); take pictures key: {KeyNames.Name(_settings.CaptureVirtualKey)}");
            _settings.ControlsVersion = Input.ControlsVersion;
            AppSettingsStore.Save(_folder, _settings);
        }
        _input = new Input(_settings.Keys, _settings.Pad) { HoldSeconds = Fixed.HoldSeconds };
        _uploads = new Multiball.Web.Uploads(Path.Combine(_folder.Root, "uploads"));
        _archive = new FileArchive(Path.Combine(_folder.Root, "archive"));
        StartCompanion();
        RunHealth(screenCheck.Items); // after the companion, so its notes (another port) are listed

        SDL_SetHint(SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "0");
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO)) { Log.Error("SDL_Init: " + SDL_GetError()); return ExitCodes.Setup; }
        // First start: desktop mode (a window) unless the PC has three screens (playfield, backglass, score display). Two screens
        // are as often a desk as a cabinet, and a window on a cabinet does no harm where taking over a desk's monitors
        // does: a two-screen cabinet uses the cabinet shortcut.
        // An install from before ModeChosen existed keeps the mode it runs in (a cabinet waking a screen late at boot
        // must not become a window).
        if (!_settings.ModeChosen)
        {
            _settings.ModeChosen = true;
            // An install that has been updated before (more than one version folder) keeps its mode; a fresh install or
            // a portable copy guesses it.
            bool updated = Updater.Installed && Directory.GetDirectories(Commands.AppDir(_folder))
                .Count(d => !Path.GetFileName(d).Equals("current", StringComparison.OrdinalIgnoreCase)) > 1;
            if (!updated)
            {
                int n;
                var ids = SDL_GetDisplays(&n);
                SDL_free(ids);
                _settings.Desktop = n < 3;
                Log.Info($"first start on a PC with {n} screen{(n == 1 ? "" : "s")}: {(_settings.Desktop ? "desktop" : "cabinet")} mode (the other Start menu shortcut changes it)");
            }
            AppSettingsStore.Save(_folder, _settings);
        }
        Controllers.Start(PadsInGames); // stopped while games run, unless pads may close games or take pictures
        _input.DeviceChanged += () => _hintsAt = Now; // the hints come back in the new device's words
        CreateScreens();
        _images = new ImageLoader();
        // Open on the first list (not a built-in collection), as the wheel did before.
        OpenStartWheel();
        _problemCount = UnseenProblems();
        StartupNotice();
        _gameExitWasDown = ExitKeyDown(); // a key stuck down at start is not a press
        _input.Reset(Now);
        if (Updater.Installed) Commands.InstalledStart(_folder);
        if (_test == null) _ = Task.Run(StartPinBot);
        // Desktop mode with no games: the companion is where they are added, so it opens in the browser, once ever.
        if (_settings.Desktop && _collections.Count == 0 && !_settings.CompanionOpened && _companion != null)
        {
            _settings.CompanionOpened = true;
            AppSettingsStore.Save(_folder, _settings);
            OpenCompanionHere();
        }

        var frameClock = Stopwatch.StartNew();
        double rested = 0;
        while (!_quit)
        {
            float dt = (float)(frameClock.Elapsed.TotalSeconds - rested); // a rest is no part of the frame: the first step after it is as small as any
            rested = 0;
            frameClock.Restart();
            heartbeat.Beat();
            TestFaults();
            PollEvents();
            _main.Pump();
            RunPendingAction();
            TickTest();
            TickBatch();
            RunWaitingSetups();
            TickRescan();
            TickCompetitions();
            if (_launcher.State == LaunchState.Idle && stop.WaitOne(0))
            {
                Log.Info("asked to stop (update or installer)");
                _exitCode = ExitCodes.Stopped;
                break;
            }
            _input.Update(Now);
            TickMouse();
            WatchGameExit();
            _launcher.Tick();
            WatchScreens();
            _capture?.Tick(loading: _platform.IsHung(_launcher.GameWindow));
            if (_test != null && _test.Step()) { _exitCode = _test.Passed ? 0 : 2; _quit = true; }
            // A game is running: stay out of its way (below-normal priority, set when hiding), waking only often enough
            // to catch a tap of Exit and the game's end.
            if (_hidden) { TickStandby(); _input.Events.Clear(); SDL_Delay(50); continue; }

            if (CaptureJob.CapturesSaved)
            {
                CaptureJob.CapturesSaved = false;
                _lib.ClearMediaCache();
                // New pictures are saved under the same names: drop the textures made from the old ones, or the
                // wheel keeps showing those until a restart. They are made again when next drawn.
                if (_lib.CaptureFolder is { } captures)
                    foreach (var s in _screens) _images.Forget(s, captures);
            }
            HandleInput();
            NoWheelOfOne();
            UpdateAttract();
            TickLearning();
            if (Updater.ProblemsChanged()) RunHealth();
            if (_test == null && Updater.Tick(Now, IdleFor))
            {
                _exitCode = ExitCodes.Restart; // the supervisor starts app\current again: the new version
                break;
            }
            if (Updater.Unhealthy) { _exitCode = ExitCodes.UpdateFailed; break; } // the supervisor rolls the update back
            if (_test == null && ProfileUpdates.Tick(Now) is { } profiles && SyncProfiles(profiles, toast: true))
            {
                SaveLibrary();
                Refresh();
                Changed("library");
            }
            _images.Pump(_screens);
            _pos += (_sel - _pos) * Math.Min(1f, dt * 14f);
            if (Math.Abs(_sel - _pos) < 0.001f) _pos = _sel;
            if (_view is View.Collections or View.Kinds) _colPos += (SelRow() - _colPos) * Math.Min(1f, dt * 14f);
            bool still = StandsStill(); // asked before drawing, so the frame that rests is the finished picture
            if (_launcher.State == LaunchState.Idle) Draw(); else foreach (var s in _screens) s.Black();
            _frames++;
            if (Now - _fpsAt >= 1) { _fps = _frames / (Now - _fpsAt); _frames = 0; _fpsAt = Now; }
            if (still && !_images.Busy) rested = Rest();
        }
        SaveStats();
        SaveWheelState();
        StopCompanion();
        _images.Dispose();
        SDL_Quit();
        return _exitCode;
    }

    /// <summary>
    /// Nothing on the screens moves: the wheel has faded and stands on its table, or attract mode has finished its
    /// change to the next one. Most of a cabinet's day, so it is not drawn at the full rate then.
    /// </summary>
    static bool StandsStill() =>
        _launcher.State == LaunchState.Idle && _menus.Count == 0 && _batch == null && _test == null && !_showFps && !_standingsMove && _pos == _sel
        && (_toast == null || Now - _toastAt >= ToastSeconds)
        && (_view == View.Attract ? Now - _attractAt >= AttractFadeSeconds : _view == View.Wheel && WheelShown() <= 0);

    /// <summary>
    /// A short wait between two frames of a still picture. Input ends it at once and is looked for at least as often
    /// as when drawing; so does work for the main thread (the companion). Returns the seconds waited.
    /// </summary>
    static double Rest()
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 30 && !_main.HasWork)
        {
            SDL_PumpEvents();
            if (SDL_HasEvents((uint)SDL_EventType.SDL_EVENT_FIRST, (uint)SDL_EventType.SDL_EVENT_LAST)) break;
            SDL_Delay(4);
        }
        return clock.Elapsed.TotalSeconds;
    }

    static void PollEvents()
    {
        SDL_Event e;
        while (SDL_PollEvent(&e))
        {
            switch (e.Type)
            {
                case SDL_EventType.SDL_EVENT_QUIT:
                    _quit = true; break;
                case SDL_EventType.SDL_EVENT_KEY_DOWN:
                case SDL_EventType.SDL_EVENT_KEY_UP:
                    if (_launcher.State == LaunchState.Idle && !_hidden) _input.Key(e.key.scancode, e.Type == SDL_EventType.SDL_EVENT_KEY_DOWN, Now);
                    break;
                case var _ when Controllers.Handle(e, _input, Now, _launcher.State == LaunchState.Idle && !_hidden):
                    break;
                case SDL_EventType.SDL_EVENT_RENDER_DEVICE_RESET:
                case SDL_EventType.SDL_EVENT_RENDER_DEVICE_LOST:
                    // Typical after a game used exclusive full screen: every texture is gone.
                    Log.Warn($"GPU {(e.Type == SDL_EventType.SDL_EVENT_RENDER_DEVICE_LOST ? "device lost" : "device reset")}: rebuilding renderers and images");
                    foreach (var s in _screens) s.RecreateRenderer();
                    break;
                case SDL_EventType.SDL_EVENT_RENDER_TARGETS_RESET:
                    foreach (var s in _screens) s.UpdateSize();
                    break;
                case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED:
                    WindowFocused();
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_MOTION when (e.motion.xrel != 0 || e.motion.yrel != 0) && Now >= _ignoreMouseUntil:
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
                    if (_hidden) break; // a game is running: the pointer is the game's business
                    MouseEvent(e);
                    if (e.Type == SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP) break;
                    _mouseAt = Now;
                    if (!_cursorShown) { SDL_ShowCursor(); _cursorShown = true; }
                    break;
            }
        }
        // The mouse pointer stays hidden on the cabinet; moving the mouse shows it until it is left alone.
        if (_cursorShown && Now - _mouseAt > CursorIdleSeconds) { SDL_HideCursor(); _cursorShown = false; }
    }

    const double CursorIdleSeconds = 3;
    static double _mouseAt = double.NegativeInfinity;
    static bool _cursorShown = true;

    // ---------------------------------------------------------------- screens

    static void CreateScreens()
    {
        var displays = SdlDisplays();
        foreach (var d in displays) Log.Info($"display {d.name} {d.r.w}x{d.r.h} at {d.r.x},{d.r.y} ({d.gdi})");
        if (_settings.Desktop)
        {
            // A portrait window (the wheel's shape) that fits the main screen, centred on it.
            var d = displays.Count > 0 ? displays[0].r : new SDL_Rect { w = 1920, h = 1080 };
            int wh = Math.Min(1280, (int)(d.h * 0.85)), ww = wh * 9 / 16;
            _screens.Add(Screen.Create(Role.Playfield, new SDL_Rect { x = d.x + (d.w - ww) / 2, y = d.y + (d.h - wh) / 2, w = ww, h = wh }, "window", 0, true));
            return;
        }
        // Roles come from the recorded monitors (by identity); a missing playfield monitor falls back to the biggest
        // screen left, so the wheel keeps working on what is there.
        var used = new HashSet<int>();
        foreach (var role in new[] { Role.Playfield, Role.Backglass, Role.ScoreDisplay })
        {
            int idx = -1;
            if (_bound.TryGetValue(role, out var info))
            {
                // By the monitor's Windows name (right at any DPI scaling), else by position.
                idx = displays.FindIndex(d => d.gdi != null && d.gdi.Equals(info.GdiName, StringComparison.OrdinalIgnoreCase) && !used.Contains(displays.IndexOf(d)));
                if (idx < 0) idx = displays.FindIndex(d => d.r.x == info.X && d.r.y == info.Y && !used.Contains(displays.IndexOf(d)));
            }
            if (idx < 0 && role == Role.Playfield)
                idx = displays.Select((d, i) => (d, i)).Where(x => !used.Contains(x.i)).OrderByDescending(x => (long)x.d.r.w * x.d.r.h).Select(x => x.i).DefaultIfEmpty(-1).First();
            if (idx < 0) { Log.Warn($"no screen for the {role.Text().ToLowerInvariant()}"); continue; }
            used.Add(idx);
            var s = Screen.Create(role, displays[idx].r, displays[idx].name, role == Role.Playfield ? _settings.PlayfieldRotation : 0, false);
            Log.Info($"{role.Text()} on {displays[idx].name} ({s.OutW}x{s.OutH})");
            _screens.Add(s);
        }
        // Which recorded screens were off at the start (WatchScreens restarts when one turns on) and which are on now.
        var now = Displays.Current();
        _missingAtStart = Roles.Where(r => Recorded(r) is { } rec && !now.Any(d => Same(rec, d))).ToHashSet();
        _present = Roles.Where(r => Recorded(r) is { } rec && now.Any(d => Same(rec, d))).ToHashSet();
        TakeFocus("start");
    }

    /// <summary>SDL's displays: bounds in SDL's (and this process's) coordinates, with each one's Windows monitor name.</summary>
    static List<(SDL_Rect r, string name, string? gdi)> SdlDisplays()
    {
        int count;
        var ids = SDL_GetDisplays(&count);
        var list = new List<(SDL_Rect, string, string?)>();
        for (int i = 0; i < count; i++)
        {
            SDL_Rect r;
            SDL_GetDisplayBounds(ids[i], &r);
            list.Add((r, SDL_GetDisplayName(ids[i]) ?? "?", Displays.GdiNameAt(r.x + r.w / 2, r.y + r.h / 2)));
        }
        SDL_free(ids);
        return list;
    }

    /// <summary>Where a monitor is in SDL's coordinates (matched by its Windows name); null if SDL does not list it.</summary>
    static SDL_Rect? BoundsFor(DisplayInfo d)
    {
        foreach (var (r, _, gdi) in SdlDisplays())
            if (gdi != null && gdi.Equals(d.GdiName, StringComparison.OrdinalIgnoreCase)) return r;
        return null;
    }

    /// <summary>
    /// Hides the pointer and moves it to the bottom-right corner of the playfield screen, so it neither shows on the
    /// wheel nor flashes over a game while windows change hands. Done at start, at each launch and after each game.
    /// </summary>
    static void ParkCursor()
    {
        if (_settings.Desktop) return; // a window on someone's desktop: their pointer stays where they left it
        SDL_HideCursor();
        _cursorShown = false;
        if (_screens.Count > 0)
        {
            var b = _screens[0].Bounds;
            SDL_WarpMouseGlobal(b.x + b.w - 1, b.y + b.h - 1);
        }
        _ignoreMouseUntil = Now + 0.5; // the move above is not the player touching the mouse
    }

    static double _ignoreMouseUntil;

    static void TakeFocus(string why)
    {
        ParkCursor();
        _hintsAt = Now;
        var pf = _screens[0];
        var clock = Stopwatch.StartNew();
        for (int attempt = 1; attempt <= 40; attempt++)
        {
            SDL_RaiseWindow(pf.Window);
            bool fg = _platform.TakeForeground(pf.Hwnd);
            SDL_PumpEvents();
            if (fg && SDL_GetKeyboardFocus() == pf.Window)
            {
                Log.Info($"focus OK ({why}), attempt {attempt}, {clock.ElapsedMilliseconds} ms");
                return;
            }
            SDL_Delay(100);
        }
        Log.Warn($"FOCUS FAILED ({why}): foreground {_platform.Describe(_platform.ForegroundWindow())}");
    }

    // ---------------------------------------------------------------- collections and selection

    static Game? Current => _games.Count > 0 ? _games[Math.Clamp(_sel, 0, _games.Count - 1)] : null;

    static void OpenCollection(int idx, string? selectId = null)
    {
        if (_collections.Count == 0) { _games = new(); return; }
        _col = Math.Clamp(idx, 0, _collections.Count - 1);
        var c = _collections[_col];
        _games = _lib.GamesIn(c);
        selectId ??= _lastGameIn.GetValueOrDefault(c.Id);
        int keep = selectId != null ? _games.FindIndex(g => g.Id.Equals(selectId, StringComparison.OrdinalIgnoreCase)) : -1;
        _sel = Math.Max(0, keep);
        _pos = _sel;
    }

    /// <summary>After stats, favorites or hiding changed: rebuild the collections, staying on the same game if possible.</summary>
    static void Refresh()
    {
        var (colId, listId) = _collections.Count > 0 ? (_collections[_col].Id, _collections[_col].ListId) : (null, null);
        var menu = _view is View.Collections or View.Kinds && _colSel < _collections.Count ? _collections[_colSel] : null;
        var gameId = Current?.Id;
        _collections = _lib.Collections();
        _problemCount = UnseenProblems();
        Changed("library", "status", "problems");
        int idx = _collections.FindIndex(c => c.Id == colId);
        if (idx < 0) idx = _collections.FindIndex(c => c.Kind == CollectionKind.List && c.ListId == listId); // its list, all games
        if (idx < 0) idx = Math.Max(0, _collections.FindIndex(c => c.Kind == CollectionKind.List));
        float keepPos = _pos - _sel;
        OpenCollection(idx, gameId);
        _pos = _sel + keepPos;
        if (menu != null)
        {
            _colSel = _collections.FindIndex(c => c.Id == menu.Id);
            if (_colSel < 0) _colSel = Math.Max(0, _collections.FindIndex(c => c.Kind == CollectionKind.List && c.ListId == menu.ListId)); // gone: its list, all games
        }
    }

    static void Move(int d)
    {
        int n = _games.Count;
        if (n == 0) return;
        _sel = Library.Step(_sel, d, n, WheelGoesRound);
        if (WheelGoesRound)
        {
            if (_sel - _pos > n / 2f) _pos += n;
            else if (_pos - _sel > n / 2f) _pos -= n;
        }
        Remember();
    }

    static void Remember()
    {
        if (Current is { } g && _collections.Count > 0) _lastGameIn[_collections[_col].Id] = g.Id;
    }

    static void JumpLetter(int dir)
    {
        if (_games.Count == 0) return;
        int target = Library.JumpLetter(_games, _sel, dir);
        Move(target - _sel);
        _letter = Library.LetterOf(_games[_sel]);
        _letterAt = Now;
    }

    // ---------------------------------------------------------------- input

    static void HandleInput()
    {
        var events = _input.Events.ToList();
        _input.Events.Clear();
        foreach (var (pressed, g) in events)
        {
            var act = pressed;
            // A picture run owns the cabinet: Exit stops it, other buttons do nothing (they could start a game).
            if (_batch != null)
            {
                if (act == Act.Exit && g is Gesture.Tap or Gesture.Press or Gesture.Hold) StopBatch("Exit pressed");
                continue;
            }
            if (_view == View.Attract)
            {
                if (g == Gesture.Press) { LeaveAttract(); _input.Swallow(); break; }
                continue;
            }
            if (act == Act.Exit && g == Gesture.Hold)
            {
                if (!(_menus.Count > 0 && _menus[0].Title == "System")) { _menus.Clear(); OpenSystemMenu(); }
                continue;
            }
            if (act == Act.Menu)
            {
                // A gamepad's Menu button: the System menu, or closes the menus when one is open.
                if (g == Gesture.Tap) { if (_menus.Count > 0) _menus.Clear(); else OpenSystemMenu(); }
                continue;
            }
            // Up and down move in the menus (vertical lists); on the wheel (horizontal) they page.
            bool menuShown = _menus.Count > 0 || _view is View.Collections or View.Kinds;
            if (act == Act.Up) act = menuShown ? Act.Left : Act.PrevPage;
            else if (act == Act.Down) act = menuShown ? Act.Right : Act.NextPage;
            if (_menus.Count > 0) MenuInput(_menus[^1], act, g);
            else if (_view is View.Collections or View.Kinds) MenuLevelInput(act, g);
            else WheelInput(act, g);
        }
    }

    static bool IsMove(Gesture g) => g is Gesture.Press or Gesture.Repeat;

    static void WheelInput(Act act, Gesture g)
    {
        if (Current == null) return; // no games yet: only the System menu (held Exit) does anything
        switch (act)
        {
            case Act.Left when IsMove(g): Move(-1); break;
            case Act.Right when IsMove(g): Move(1); break;
            case Act.PrevPage when IsMove(g): JumpLetter(-1); break;
            case Act.NextPage when IsMove(g): JumpLetter(1); break;
            case Act.Start when g == Gesture.Tap: if (Current is { } game) Launch(game, null); break;
            case Act.Start when g == Gesture.Hold: if (Current is { } og) OpenGameMenu(og); break;
            case Act.Exit when g == Gesture.Tap: WheelUp(); break;
        }
    }

    static void MenuInput(Menu m, Act act, Gesture g)
    {
        switch (act)
        {
            case Act.Left when IsMove(g): m.Move(-1); break;
            case Act.Right when IsMove(g): m.Move(1); break;
            case Act.Start when g == Gesture.Tap:
                if (m.Items.Count == 0) { _menus.Remove(m); break; }
                var item = m.Items[m.Selected];
                if (!item.Enabled) break;
                if (item.Run == null) _menus.Remove(m);
                else item.Run();
                break;
            case Act.Exit when g == Gesture.Tap:
                _menus.Remove(m);
                break;
        }
    }

    // ---------------------------------------------------------------- menus

    static void OpenGameMenu(Game game)
    {
        var items = new List<MenuItem> { new("Play", () => { _menus.Clear(); Launch(game, null); }) };
        try
        {
            foreach (var o in _lib.RecipeFor(game).Options)
                items.Add(new($"Play: {o.Name}", () => { _menus.Clear(); Launch(game, o); }));
        }
        catch (Exception e) { Log.Warn($"options for {game.Name}: {e.Message}"); }
        AddChallengeItems(game, items);
        items.Add(new(() => game.Favorite ? "Remove from Favorites" : "Add to Favorites", () =>
        {
            game.Favorite = !game.Favorite;
            SaveLibrary();
            Toast(game.Favorite ? $"{game.Name} added to Favorites" : $"{game.Name} removed from Favorites", error: false);
            _menus.Clear();
            Refresh();
        }));
        // Captured stills can catch a flipper up or a ball in play: remove them (back to the plain look). Whether new ones
        // come by themselves depends on the game's capture setting, so the note says which.
        if (MediaTypes.Screens.Any(t => _lib.FindCapture(game, t) != null))
            items.Add(new("Reset pictures", () => _menus.Add(Menu.Confirm("Remove this table's pictures? It shows its plain look until new ones are taken.", "Yes, reset", () =>
            {
                foreach (var t in MediaTypes.Screens) _lib.DeleteCapture(game, t);
                bool auto = _lib.GetList(game.List)?.Capture == true && !game.NoCapture;
                Log.Info($"{game.Name}: media reset from the menu{(auto ? ", taken again next play" : "")}");
                Toast(auto ? $"{game.Name}: pictures reset; new ones are taken next play"
                           : $"{game.Name}: pictures reset; hold the Take pictures button during play for new ones", error: false);
                _menus.Clear();
                Refresh();
            }))));
        items.Add(new("Back", null));
        _menus.Add(new Menu(game.Name, items));
    }

    static void OpenSystemMenu()
    {
        // What is used often first (volume, pictures), then what wants a look (upkeep), the set-once things (settings,
        // pairing), and power last. Everything else is in the companion. The mode is not here: it is the shortcut
        // Multiball Launcher was started with (cabinet or desktop), as the installer made them.
        _menus.Add(new Menu("System", new List<MenuItem>
        {
            new("Back to the games", () => _menus.Clear()),
            new(() => $"Volume  {VolumeText()}", () => _menus.Add(VolumeMenu()), _platform.GetVolume() != null),
            new("Pictures", () => _menus.Add(PicturesMenu())),
            new(() => $"Status and upkeep{UpkeepNote()}", () => _menus.Add(UpkeepMenu())),
            new("Settings", () => _menus.Add(SettingsMenu())),
            new("Pair a phone or computer", () => { _menus.Clear(); PairFromWheel(); }),
            new("Power", () => _menus.Add(PowerMenu())),
        }));
    }

    /// <summary>What in Status and upkeep wants a look, shown on the System menu so it is not missed.</summary>
    static string UpkeepNote()
    {
        var notes = new List<string>();
        if (ProblemGames().Count is > 0 and var n) notes.Add($"{n} hidden after failing");
        if (_health.NeedsUser > 0) notes.Add($"{_health.NeedsUser} need you");
        if (Updater.Ready is { } v) notes.Add($"{v} ready");
        return notes.Count == 0 ? "" : $"  ({string.Join(", ", notes)})";
    }

    static Menu UpkeepMenu()
    {
        // the status is shown on this menu itself (it used to be one more screen down)
        var items = new List<MenuItem>
        {
            new(() => Updater.Ready is { } v ? $"Updates  ({v} is ready)" : "Updates", () => _menus.Add(UpdatesMenu())),
            new(() => _health.NeedsUser > 0 ? $"Health check  ({_health.NeedsUser} need you)" : "Health check", () => _menus.Add(HealthMenu())),
        };
        var problems = ProblemGames();
        if (problems.Count > 0) items.Add(new($"Tables hidden after failing  ({problems.Count})", () => _menus.Add(ProblemsMenu())));
        items.Add(new("Make a report", () =>
        {
            try { var zip = Report.Write(_folder); Toast($"Report saved on the desktop: {Path.GetFileName(zip)}. Attach it to an issue at {Report.SendTo}", error: false); }
            catch (Exception e) { Toast($"Could not write the report: {e.Message}", error: true); }
            _menus.Clear();
        }));
        items.Add(new("Back", null));
        var address = CompanionAddress();
        return new Menu("Status and upkeep", items) { LiveLines = () => StatusLines(address) };
    }

    static Menu PowerMenu()
    {
        // As Big Picture does, both modes offer the PC's power; desktop mode says "this PC".
        var pc = _settings.Desktop ? "this PC" : "the cabinet";
        return new Menu("Power", new List<MenuItem>
        {
            new($"Restart {pc}", () => _menus.Add(Menu.Confirm($"Restart {pc}?", "Yes, restart", () => PowerAction(restart: true)))),
            new($"Shut down {pc}", () => _menus.Add(Menu.Confirm($"Shut down {pc}?", "Yes, shut down", () => PowerAction(restart: false)))),
            new("Restart Multiball Launcher", () => RestartSelf("from the System menu")),
            new("Exit Multiball Launcher", () => _menus.Add(Menu.Confirm("Exit Multiball Launcher?", "Yes, exit", () => { Log.Info("exit from the System menu"); _quit = true; }))),
            new("Back", null),
        });
    }

    /// <summary>
    /// Starts Multiball Launcher again: the supervisor does it when installed; a copy that is not installed (the
    /// portable zip, a build folder) starts a new copy of itself, which waits for this one to finish.
    /// </summary>
    static void RestartSelf(string why)
    {
        Log.Info($"restarting ({why})");
        _menus.Clear();
        if (!Updater.Installed && Environment.ProcessPath is { } exe)
        {
            try { Process.Start(new ProcessStartInfo(exe, "--restarting") { UseShellExecute = false })?.Dispose(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Toast($"Could not restart: {e.Message}", error: true); return; }
        }
        _exitCode = ExitCodes.Restart;
        _quit = true;
    }

    static string VolumeText() => _platform.GetVolume() is { } v ? $"{Math.Round(v * 100)}%" : "n/a";

    static Menu VolumeMenu() => new("Volume", new[]
    {
        new MenuItem(() => $"Louder  ({VolumeText()})", () => _platform.SetVolume((_platform.GetVolume() ?? 0) + 0.05f)),
        new MenuItem(() => $"Quieter  ({VolumeText()})", () => _platform.SetVolume((_platform.GetVolume() ?? 0) - 0.05f)),
        new MenuItem("Back", null),
    });

    static List<Game> ProblemGames() => _lib.Data.Games
        .Where(g => _lib.Stats.Games.TryGetValue(g.Id, out var s) && s.AutoHidden).OrderBy(g => g.Name).ToList();

    static Menu ProblemsMenu()
    {
        var m = new Menu("Hidden after failing", ProblemGames().Select(g => new MenuItem(g.Name, () =>
            _menus.Add(Menu.Confirm($"Show {g.Name} again?", "Yes, show it", () =>
            {
                var s = _lib.StatsFor(g.Id);
                s.AutoHidden = false; s.FailuresInARow = 0;
                SaveStats();
                Log.Info($"{g.Name} shown again from the System menu");
                _menus.Clear();
                Refresh();
            })))).Append(new MenuItem("Back", null)));
        m.Lines.Add("These tables failed 3 times in a row:");
        foreach (var g in ProblemGames().Take(6)) m.Lines.Add($"{g.Name}: {_lib.StatsFor(g.Id).LastFailure}");
        return m;
    }

    static Menu HealthMenu()
    {
        var m = new Menu("Health check", new[]
        {
            new MenuItem("Check again", () =>
            {
                RunHealth();
                _problemCount = UnseenProblems();
                _menus.RemoveAt(_menus.Count - 1);
                _menus.Add(HealthMenu());
            }),
            new MenuItem("Back", null),
        });
        m.Lines.Add($"Checked {_health.At:HH:mm}: {_health.Items.Count(i => i.Status == HealthStatus.Ok)} fine, " +
                    $"{_health.Items.Count(i => i.Status == HealthStatus.Repaired)} repaired, {_health.NeedsUser} need you");
        foreach (var i in _health.Items.Where(i => i.Status != HealthStatus.Ok).Take(8))
            m.Lines.Add($"{(i.Status == HealthStatus.Repaired ? "Repaired" : "Needs you")}: {i.Message}");
        if (_health.NeedsUser == 0 && !_health.Items.Any(i => i.Status == HealthStatus.Repaired)) m.Lines.Add("Everything is fine.");
        return m;
    }

    /// <summary>The lines at the top of Status and upkeep: version, games, the address, how long it has run.</summary>
    static IReadOnlyList<string> StatusLines(string address) => new[]
    {
        $"Multiball Launcher {typeof(Program).Assembly.GetName().Version?.ToString(3)}: " +
        $"{_lib.Visible().Count} tables in {_lib.Data.Lists.Count} games",
        $"Companion: {address}",
        $"Running for {TimeSpan.FromSeconds(Now):h\\:mm}, {_fps:0} fps",
    };

    /// <summary>System → Status and upkeep → Updates: what is running and what is coming; check now, or install a ready version now.</summary>
    static Menu UpdatesMenu()
    {
        bool can = Updater.Installed && Updater.Ring() != "off";
        var m = new Menu("Updates", new[]
        {
            new MenuItem(() => Updater.Ready is { } v
                ? (Updater.WaitBeforeInstall(Now) is > 0 and var w ? $"Install {v} (in {w} s)" : $"Install {v} now")
                : Updater.Checking ? "Checking…" : "Check now", () =>
            {
                if (Updater.Ready is { } ready)
                {
                    Updater.InstallNow = true;
                    _menus.Clear();
                    // Just after a start the install waits for this version's one-minute check: say so, or nothing seems to happen.
                    if (Updater.WaitBeforeInstall(Now) is > 0 and var w)
                        Toast($"{ready} installs in {w} seconds, once Multiball Launcher has finished checking itself after starting", error: false);
                }
                else if (!Updater.Checking) { Updater.CheckSoon(Now, asked: true); ProfileUpdates.CheckSoon(Now); }
            }, can),
            new MenuItem("Back", null),
        });
        if (!Updater.Installed && Environment.ProcessPath is { } exe)
            m.Items.Insert(0, new MenuItem("Install on this PC", () => _menus.Add(Menu.Confirm(
                _settings.Desktop
                    ? "Install Multiball Launcher? It gets Start menu and desktop shortcuts and updates itself; your games and settings stay."
                    : "Install Multiball Launcher? It starts with Windows and updates itself; your games and settings stay.", "Install", () =>
                {
                    _menus.Clear();
                    Toast("Installing: Multiball Launcher restarts when it is done (a minute or two)", error: false);
                    Log.Info("installing from the System menu");
                    // A cabinet starts it with Windows; a PC in desktop mode only gets the shortcuts.
                    try { Process.Start(new ProcessStartInfo(exe, _settings.Desktop ? "install --mode desktop --no-autostart" : "install --mode cabinet") { UseShellExecute = false, CreateNoWindow = true })?.Dispose(); }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Toast($"Could not start the install: {e.Message}", error: true); }
                }))));
        if (!Updater.Installed) m.Selected = 0; // the choice was made before this one was put on top
        var problem = Updater.LastProblem();
        m.LiveLines = () =>
        {
            var lines = new List<string> { $"Running version {Updater.Current.ToString(3)}" };
            lines.Add(Updater.Ring() switch
            {
                "early" => "Early: new versions install as soon as they are out",
                "off" => "Off: no updates (change it in the companion, Cabinet page)",
                _ => "Stable: new versions install once they have been out for 2 days (Check now gets the newest)",
            });
            if (Updater.Message is { } msg) lines.Add(msg);
            if (problem is { } p) lines.Add($"Problem: {p.Text}");
            return lines;
        };
        return m;
    }

    static void PowerAction(bool restart)
    {
        _menus.Clear();
        if (_noPower)
        {
            Log.Info($"{(restart ? "restart" : "shut down")} chosen, but power actions are off");
            Toast("Power actions are turned off in the settings", error: true);
            return;
        }
        Log.Info(restart ? "restarting the cabinet" : "shutting down the cabinet");
        SaveStats();
        _platform.Power(restart);
        _exitCode = ExitCodes.Power;
        _quit = true;
    }

    /// <summary>
    /// Saves on the main thread that a full or locked disk must not crash: the error is logged and shown on the
    /// Problems page, and the next save tries again.
    /// </summary>
    static bool SaveSafely(Action save, string what)
    {
        try { save(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"{what} could not be saved: {e.Message}");
            Health.Note("Disk", $"The {what} could not be saved ({e.Message}). Is the disk full?");
            return false;
        }
    }

    static bool SaveLibrary() => SaveSafely(() => _folder.Save(_lib), "library");
    static bool SaveStats() => SaveSafely(() => _folder.SaveStats(_lib), "play counts");

    const double ToastSeconds = 6;
    static void Toast(string text, bool error) { _toast = (error ? "!" : "") + text; _toastAt = Now; }

    // ---------------------------------------------------------------- attract mode

    /// <summary>How long one table's picture takes to fade into the next.</summary>
    const double AttractFadeSeconds = 1.5;

    static void UpdateAttract()
    {
        if (_view == View.Attract)
        {
            if (Now - _attractAt >= Fixed.AttractSecondsPerGame) NextAttractGame();
            return;
        }
        if (_games.Count == 0 || _batch != null) return;
        if (Now - _input.LastInput < Fixed.AttractAfterSeconds) return;
        if (_menus.Count > 0)
        {
            // The pairing screen says how long its code works, and nobody touches the cabinet while pairing: it stays
            // until the code has been used or has run out.
            if (_pairMenu != null && _menus.Contains(_pairMenu) && _companion?.Pairing.CurrentCode != null) return;
            // A menu left open on an unattended cabinet (a picture run's summary, say) is a still picture for hours:
            // TVs dim it or start their own screensaver, and it can burn in. Close it as Exit would.
            Log.Info($"closing the {_menus[^1].Title} menu after {Fixed.AttractAfterSeconds} s without input");
            if (_pairMenu != null) { _companion?.Pairing.CancelCode(); _pairMenu = null; }
            _menus.Clear();
        }
        var games = AttractGames();
        if (games.Count == 0) return; // nothing is set to show: stay on the wheel
        Log.Info($"attract mode ({games.Count} tables)");
        _view = View.Attract;
        _attractGame = games.Contains(Current!) ? Current : null; // fade from the wheel's table only if it belongs
        NextAttractGame();
    }

    /// <summary>
    /// The games attract mode cycles through: those of the lists with "In attract mode" on, plus those of playlists that
    /// opted in. Nothing else: a playlist never takes tables away (decided 2026-12-17).
    /// </summary>
    static List<Game> AttractGames() =>
        _lib.Data.Lists.Where(l => !l.Hidden && l.InAttract).SelectMany(l => _lib.Visible(l.Id).Where(g => !g.PlaylistsOnly))
            .Concat(_lib.Data.Playlists.Where(p => p.InAttract == true && !p.Off).SelectMany(p => _lib.Visible(p.List, p)))
            .Distinct().ToList();

    static void NextAttractGame()
    {
        _attractPrev = _attractGame;
        // Attract mode shows only playfields: prefer games with a captured one (else every game's plain backdrop looks alike).
        var all = AttractGames();
        if (all.Count == 0) { LeaveAttract(); return; } // turned off from the companion while showing
        var shown = all.Where(g => _lib.FindCapture(g, MediaTypes.Playfield) != null).ToList();
        if (shown.Count == 0) shown = all;
        var pool = shown.Count > 1 ? shown.Where(g => g != _attractGame).ToList() : shown;
        _attractGame = pool[_random.Next(pool.Count)];
        _attractAt = Now;
    }

    static void LeaveAttract()
    {
        _view = View.Wheel;
        _hintsAt = Now;
        if (_attractGame != null)
        {
            int idx = _games.IndexOf(_attractGame);
            if (idx >= 0) { _sel = idx; _pos = idx; Remember(); }
        }
        _attractGame = _attractPrev = null;
    }

    // ---------------------------------------------------------------- launching

    static void Launch(Game game, LaunchOption? option)
    {
        // Files moved for the companion (a table added, removed or put back) must not change under a running game.
        if (FileWorkBusy)
        {
            Toast("Moving table files from the companion: try again in a moment", error: true);
            Log.Info($"launch of {game.Name} refused: files are being moved");
            return;
        }
        _lastGameId = game.Id;
        _launchedAt = DateTime.Now.AddSeconds(-2);
        _captureKeyNote = null;
        _captureKeyPresses = 0;
        _lastOption = option;
        Remember();
        LaunchSpec spec;
        try { spec = _lib.Resolve(game, option); }
        catch (Exception e) { Toast($"{game.Name}: {e.Message}", error: true); Log.Error($"cannot resolve {game.Name}: {e.Message}"); return; }
        CheckScreensQuietly("before the launch");
        if (!_settings.Desktop)
        {
            var list = _lib.GetList(game.List);
            _capture = new CaptureJob(_platform, _lib, game, _screens, game.CaptureDelay ?? list?.CaptureDelay ?? 12, anyList: _batch != null, retake: _batch is { All: true });
            if (_capture.Done) _capture = null;
        }
        foreach (var s in _screens) s.Black(); // curtain while the game starts
        _input.Learner = null;
        // The game has the controllers to itself (and nothing of ours polls them), unless one of them can close it or
        // take its pictures.
        if (!PadsInGames || !Controllers.CanPress(PadGameInputs())) Controllers.Stop();
        _padExitFired = false;
        ParkCursor();
        _gameSince = DateTime.Now;
        _launchClock = Now;
        SaveWheelState();
        _helpers.StartAll(spec.Helpers);
        _launcher.Start(spec);
        Changed("status");
    }

    static void OnLaunchState(LaunchState state)
    {
        Changed("status");
        OnTestState(state);
        // Hide once the game shows a window, while the game is taking the foreground: while it starts, our windows
        // must never be what Windows returns focus to, and a game switching to exclusive full screen must own its
        // screen. Once it has settled, the playfield window waits behind it (TickStandby).
        if (state == LaunchState.Playing && !_hidden)
        {
            Log.Info($"hiding wheel; foreground {_platform.Describe(_platform.ForegroundWindow())}");
            foreach (var s in _screens) s.Hide();
            _hidden = true;
            _standby.Reset();
            _capture?.Start();
            StayInBackground(true);
        }
    }

    static readonly Standby _standby = new();

    /// <summary>The black playfield window behind a settled game, so its end doesn't show the desktop and taskbar.</summary>
    static void TickStandby()
    {
        if (_settings.Desktop || _launcher.State != LaunchState.Playing) return;
        var s = _screens[0];
        int pid = _launcher.GamePid;
        var game = _standby.Behind ? IntPtr.Zero : _platform.CoveringWindow(pid, s.Bounds.x, s.Bounds.y, s.Bounds.w, s.Bounds.h);
        var step = _standby.Step(Now, game != IntPtr.Zero,
            _platform.ForegroundWindow() == s.Hwnd, _platform.FindVisibleWindow(pid) != IntPtr.Zero);
        if (step == StandbyStep.PutBehind) _platform.ShowBehind(s.Hwnd, game, s.Bounds.x, s.Bounds.y, s.Bounds.w, s.Bounds.h);
        else if (step == StandbyStep.TakeAway)
        {
            Log.Info("the wheel came in front of a running game: hidden again");
            _platform.Hide(s.Hwnd);
        }
    }

    static void OnLaunchEnded(LaunchResult r)
    {
        var id = _lastGameId!;
        StayInBackground(false);
        _helpers.CloseAll();
        var took = _capture?.Finish() ?? new List<string>();
        _capture = null;
        // A batch capture run or a companion test launch is not play: no play counts, and its failures never hide a
        // table (they are listed, or shown as the test's result).
        bool testing = _trial is { Phase: not "done" } t && t.GameId.Equals(id, StringComparison.OrdinalIgnoreCase);
        bool hid = _batch == null && !testing && _lib.Record(id, r);
        SaveStats();
        var clock = Stopwatch.StartNew();
        LogDisplays();
        CheckScreensQuietly("after the game"); // a game in exclusive full screen may have left a different mode
        foreach (var s in _screens)
        {
            if (_bound.TryGetValue(s.Role, out var d)) s.Bounds = BoundsFor(d) ?? new SDL_Rect { x = d.X, y = d.Y, w = d.Width, h = d.Height };
            s.Restore();
            s.Black();
        }
        _hidden = false;
        _gameExitHeld.Reset();
        _input.Reset(Now);
        Controllers.Start(PadsInGames);
        TakeFocus($"return, shown in {clock.ElapsedMilliseconds} ms");
        EndTest(r);
        if (_batch != null) { BatchTableEnded(id, r, took); Refresh(); return; }
        if (r.Outcome == LaunchOutcome.Cancelled) Toast($"{_lib.GetGame(id)?.Name ?? id}: start cancelled", error: false);
        else if (!r.Success)
        {
            var name = _lib.GetGame(id)?.Name ?? id;
            Toast(hid ? $"{name} failed 3 times and is hidden: {r.Message}. The companion's Problems tab shows it again." : $"{name}: {r.Message}", error: true);
        }
        else if (CaptureKeyToast() is { } note) Toast(note.Text, note.Error);
        _captureKeyNote = null;
        Refresh(); // Recently played, Most played and hidden games change after a play
        RequestRescan(); // tables copied in, renamed or moved while the game ran
    }

    /// <summary>
    /// While a game runs Multiball must cost it nothing: below-normal priority (the game always wins the CPU), no
    /// video memory at all, and memory it no longer needs given back once. All back when the game ends.
    /// </summary>
    static void StayInBackground(bool on)
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            me.PriorityClass = on ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Warn($"priority: {e.Message}"); }
        if (on)
        {
            // All our video memory goes back to the game (renderers, swap chains, pictures); made again when it ends.
            long freed = _screens.Sum(s => s.ReleaseRenderer());
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            Log.Info($"in the background while the game runs ({GC.GetTotalMemory(false) / (1 << 20)} MB managed, renderers released with {freed >> 20} MB of pictures and canvases)");
        }
        else
        {
            var clock = Stopwatch.StartNew();
            bool made = false;
            foreach (var s in _screens) { made |= s.Renderer == null; s.CreateRenderer(); }
            if (made) Log.Info($"renderers made again in {clock.ElapsedMilliseconds} ms");
        }
    }

    // Exit during a game: held ExitHoldSeconds (or tapped, if set so) it asks the game to close (WM_CLOSE, forced
    // after the recipe's CloseTimeout); held ForceCloseSeconds more, it ends the game at once.
    const double CaptureHoldSeconds = 3;
    static readonly Stopwatch _captureHeld = new();
    static bool _captureFired;
    static DateTime _launchedAt;
    // What the capture key did during this play (the last press), told back on the wheel: nothing can be shown over a
    // running game without risking its focus.
    static (string Game, List<string> Kept, List<string> Blank)? _captureKeyNote;
    static int _captureKeyPresses;

    /// <summary>"X-Men: pictures taken (playfield, backglass, score display)", or why nothing was kept.</summary>
    static (string Text, bool Error)? CaptureKeyToast()
    {
        if (_captureKeyNote is not { } n) return null;
        static string Names(IEnumerable<string> types) => string.Join(", ", types.Select(t => MediaTypes.Text(t).ToLowerInvariant()));
        if (n.Kept.Count == 0)
            return ($"{n.Game}: no pictures taken{(n.Blank.Count > 0 ? $" ({Names(n.Blank)} showed black)" : "")}", true);
        var text = $"{n.Game}: pictures taken ({Names(n.Kept)})";
        if (n.Blank.Count > 0) text += $"; {Names(n.Blank)} showed black, kept the old one";
        if (_captureKeyPresses > 1) text += $"; last of {_captureKeyPresses} times";
        return (text, false);
    }

    /// <summary>The controller buttons that close a game when held (with "Gamepad closes games" on).</summary>
    static List<string> PadExitInputs() => Input.PadExit(_settings.Pad);

    /// <summary>Whether controllers are read while a game runs: to close it, or to take its pictures.</summary>
    static bool PadsInGames => _settings.PadExitInGames || _settings.CapturePad != null;

    static IEnumerable<string> PadGameInputs() =>
        (_settings.PadExitInGames ? PadExitInputs() : new()).Concat(_settings.CapturePad is { } c ? new[] { c } : Array.Empty<string>());

    static string PadExitName() => PadExitInputs().FirstOrDefault() is { } first ? Controllers.Label(first) ?? Input.Pretty(first) : "Exit: none set";

    const double PadExitHoldSeconds = 1.5;
    const double ExitHoldSeconds = 1;
    static bool _exitFired;
    static readonly Stopwatch _padExitHeld = new();
    static bool _padExitFired;

    static void WatchGameExit()
    {
        bool down = ExitKeyDown();
        bool active = _launcher.State != LaunchState.Idle;
        // A gamepad closes the game with a hold (a tap of View is often the game's own menu): asked to close after
        // PadExitHoldSeconds, forced as with the key after ForceCloseSeconds more.
        if (_settings.PadExitInGames && active)
        {
            bool pad = Controllers.AnyDown(PadExitInputs());
            if (!pad) { _padExitHeld.Reset(); _padExitFired = false; }
            else if (!_padExitHeld.IsRunning) _padExitHeld.Restart();
            else if (!_padExitFired && _padExitHeld.Elapsed.TotalSeconds >= PadExitHoldSeconds)
            {
                _padExitFired = true;
                Log.Info($"gamepad {PadExitName()} held: closing the game");
                _launcher.RequestClose();
                if (_batch != null) StopBatch("Exit held on a gamepad during a table");
            }
            else if (_padExitFired && _padExitHeld.Elapsed.TotalSeconds >= PadExitHoldSeconds + Fixed.ForceCloseSeconds)
            {
                _launcher.ForceClose($"gamepad {PadExitName()} held");
                _padExitHeld.Reset();
            }
        }
        // The Exit key: held for ExitHoldSeconds it asks the game to close (a tap is left to the game: Esc is often its
        // menu), or at once if a tap closes games; held ForceCloseSeconds more, the game is ended.
        if (active && down && !_gameExitWasDown) { _gameExitHeld.Restart(); _exitFired = false; }
        double needed = _settings.ExitTapClosesGames ? 0 : ExitHoldSeconds;
        if (active && down && !_exitFired && _gameExitHeld.IsRunning && _gameExitHeld.Elapsed.TotalSeconds >= needed)
        {
            _exitFired = true;
            Log.Info(needed > 0 ? $"Exit held {needed:0.#} s: closing the game" : "Exit pressed: closing the game");
            _launcher.RequestClose();
            if (_batch != null) StopBatch("Exit pressed during a table");
        }
        if (!down) { _gameExitHeld.Reset(); _exitFired = false; }
        // The capture key or controller button, held: this game's pictures, taken now (the user picks a moment with the lights on and no ball
        // in a strange place). It replaces the game's pictures and any capture still planned for this play. A hold, so
        // that a button the game has too can do it: a coin button's tap stays a coin.
        bool cap = _settings.CapturePad is { } button ? Controllers.AnyDown(new[] { button })
            : _settings.CaptureVirtualKey != 0 && _platform.IsKeyDown(_settings.CaptureVirtualKey);
        if (!cap || !_hidden) { _captureHeld.Reset(); _captureFired = false; }
        else if (!_captureHeld.IsRunning) _captureHeld.Restart();
        else if (!_captureFired && _captureHeld.Elapsed.TotalSeconds >= CaptureHoldSeconds && _lastGameId != null && _lib.GetGame(_lastGameId) is { } playing)
        {
            _captureFired = true;
            var (kept, blank) = CaptureJob.TakeNow(_platform, _lib, playing, _screens, _launchedAt);
            if (kept.Count > 0) _capture?.Cancel(); // nothing usable now: the planned one still gets its chance
            _captureKeyPresses++;
            _captureKeyNote = (playing.Name, kept, blank);
            if (kept.Count > 0) Sounds.Shutter(); else Sounds.Nothing();
        }
        _gameExitWasDown = down;
        if (active && _exitFired && _gameExitHeld.IsRunning && _gameExitHeld.Elapsed.TotalSeconds > needed + Fixed.ForceCloseSeconds)
        {
            _launcher.ForceClose($"Exit held {Fixed.ForceCloseSeconds} s");
            _gameExitHeld.Reset();
        }
    }

    // Supervisor tests: MULTIBALL_TEST_CRASH=<s> throws on the main thread after s seconds; MULTIBALL_TEST_HANG=<s>
    // freezes it (no more frames, so no heartbeat).
    static readonly double? _testCrash = EnvSeconds("MULTIBALL_TEST_CRASH"), _testHang = EnvSeconds("MULTIBALL_TEST_HANG");
    static double? EnvSeconds(string name) =>
        double.TryParse(Environment.GetEnvironmentVariable(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
    /// <summary>
    /// Nobody has used the cabinet for this long and nothing is going on (no game, menu, test launch, capture or file
    /// work waiting): a good moment for an update's restart.
    /// </summary>
    static bool IdleFor(double seconds) =>
        _launcher.State == LaunchState.Idle && !_hidden && _menus.Count == 0 && _pendingAction == null
        && Now - _input.LastInput >= seconds && _waiting.Count == 0 && _capture is null or { Done: true }
        && _trial is null or { Phase: "done" } && _batch == null;

    /// <summary>Games that follow a profile take its new tables and its corrections (and its launch setup while theirs is unchanged). True: something changed.</summary>
    static bool SyncProfiles(ProfileBundle bundle, bool toast)
    {
        var results = ProfileSync.SyncAll(_lib.Data, bundle, DateTime.UtcNow);
        foreach (var r in results)
            Log.Info($"profiles {bundle.Serial}: {r.List}: {r.Added.Count} new tables{(r.Added.Count > 0 ? $" ({string.Join(", ", r.Added.Take(10))})" : "")}{(r.Corrected.Count > 0 ? $", {r.Corrected.Count} corrected ({string.Join(", ", r.Corrected.Take(10))})" : "")}{(r.RecipeUpdated ? ", launch setup updated" : "")}{(r.PlacementUpdated ? ", placement rules updated" : "")}{(r.Found is { Count: > 0 } ? $", found: {string.Join(", ", r.Found)}" : "")}{(r.FieldsChanged ? ", folders that were found before checked" : "")}{(r.Helpers is { Count: > 0 } ? $", now runs with it: {string.Join(", ", r.Helpers)}" : "")}{(r.Playlists is { Count: > 0 } ? $", playlists that come with the game: {string.Join(", ", r.Playlists)}" : "")}");
        if (toast && results.Where(r => r.Added.Count > 0).ToList() is { Count: > 0 } added)
            Toast(string.Join("; ", added.Select(r => r.Added.Count == 1 ? $"{r.List}: new table {r.Added[0]}" : $"{r.List}: {r.Added.Count} new tables")), error: false);
        return results.Count > 0;
    }

    static void TestFaults()
    {
        if (_testCrash is { } c && Now > c) throw new InvalidOperationException("MULTIBALL_TEST_CRASH: test crash");
        if (_testHang is { } h && Now > h) { Log.Warn("MULTIBALL_TEST_HANG: freezing"); Thread.Sleep(Timeout.Infinite); }
    }

    static Dictionary<Role, DisplayInfo> _bound = new();
    static HealthResult _health = new();

    /// <summary>Puts drifted screens back; only says something when it changed or could not change anything.</summary>
    static void CheckScreensQuietly(string when)
    {
        if (_settings.Desktop || _settings.Screens.Count == 0) return;
        var r = ScreenCheck.Check(_settings, repair: true);
        foreach (var kv in r.Bound) _bound[kv.Key] = kv.Value;
        foreach (var i in r.Items.Where(i => i.Status != HealthStatus.Ok)) Log.Warn($"screens {when}: {i.Message}");
    }

    static void RunHealth(IEnumerable<HealthItem>? screens = null)
    {
        // A running game may have changed its screen on purpose: it is not put back under it, and what the last check
        // said about the screens stands.
        screens ??= _hidden || _launcher.State != LaunchState.Idle
            ? _health.Items.Where(i => i.Area == "Screens").ToList()
            : ScreenCheck.Check(_settings, repair: true).Items;
        _health = Health.Run(_lib, _settings, screens);
        SaveSafely(() => Health.Save(_folder, _health), "health check");
        Changed("problems", "status");
        foreach (var i in _health.Items.Where(i => i.Status != HealthStatus.Ok)) Log.Warn($"health: {i.Status} {i.Area}: {i.Message}");
        Log.Info($"health check: {_health.Items.Count(i => i.Status == HealthStatus.Ok)} ok, " +
                 $"{_health.Items.Count(i => i.Status == HealthStatus.Repaired)} repaired, {_health.NeedsUser} need you");
    }

    static void LogDisplays()
    {
        int count;
        var ids = SDL_GetDisplays(&count);
        for (int i = 0; i < count; i++)
        {
            var mode = SDL_GetCurrentDisplayMode(ids[i]);
            if (mode != null) Log.Info($"display {SDL_GetDisplayName(ids[i])}: {mode->w}x{mode->h} @ {mode->refresh_rate:0.##} Hz");
        }
        SDL_free(ids);
    }
}
