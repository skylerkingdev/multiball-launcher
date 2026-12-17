using System.Diagnostics;
using Multiball.Core;
using Multiball.Launch;
using Multiball.Platform;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Multiball.App;

/// <summary>Cabinet settings kept next to the library (settings.json). Milestone 1: screens and keys are fixed defaults.</summary>
sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public int PlayfieldRotation { get; set; } = 270;
    public bool Desktop { get; set; }
}

/// <summary>
/// Milestone 1 app: the wheel on every cabinet screen, lists switched with the magna saves, any game launched from
/// its recipe and followed by the Launcher, focus verified on return. Keys (VPX defaults): flippers Left/Right Shift,
/// magna saves Left/Right Ctrl, Start 1 or Enter, Exit Esc (press closes a game, hold 3 s forces it; hold 2 s on the
/// wheel quits Multiball until the System menu exists).
/// </summary>
unsafe static class Program
{
    static DataFolder _folder = null!;
    static Library _lib = null!;
    static AppSettings _settings = null!;
    static IPlatform _platform = null!;
    static Launcher _launcher = null!;
    static ProtectedFiles _protected = null!;
    static readonly List<Screen> _screens = new();
    static ImageLoader _images = null!;
    static List<GameList> _lists = new();
    static int _listIdx;
    static List<Game> _games = new();
    static int _sel;
    static float _pos;
    static bool _hidden;
    static string? _toast;
    static readonly Stopwatch _toastClock = new();
    static readonly Stopwatch _escHeld = new();
    static bool _escWasDown;
    static int _frames;
    static double _fps;
    static readonly Stopwatch _fpsClock = Stopwatch.StartNew();
    static string? _lastGameId;

    static int Main(string[] args)
    {
        _folder = new DataFolder(DataFolder.DefaultRoot());
        Log.Init(_folder.Logs);
        Log.Info($"Multiball {typeof(Program).Assembly.GetName().Version} starting, data {_folder.Root}");
        var settingsStore = new JsonStore<AppSettings>(Path.Combine(_folder.Root, "settings.json"), 1, s => s.SchemaVersion);
        _settings = settingsStore.Load();
        if (!File.Exists(settingsStore.Path)) settingsStore.Save(_settings);
        if (args.Contains("--desktop")) _settings.Desktop = true;
        int ti = Array.IndexOf(args, "--test");
        if (ti >= 0 && ti + 1 < args.Length)
        {
            int ci = Array.IndexOf(args, "--close-after");
            _test = new SelfTest(args[ti + 1], ci >= 0 && ci + 1 < args.Length ? double.Parse(args[ci + 1], System.Globalization.CultureInfo.InvariantCulture) : 20);
        }

        _lib = _folder.Load();
        var (added, missing) = _lib.Scan();
        Log.Info($"library: {_lib.Data.Games.Count} games in {_lib.Data.Lists.Count} lists ({added} new, {missing} missing)");
        _folder.Save(_lib);
        _lists = _lib.Data.Lists.Where(l => !l.Hidden && _lib.Visible(l.Id).Count > 0).ToList();
        if (_lists.Count == 0) { Log.Error($"no games: add lists and recipes to {_folder.LibraryStore.Path}"); return 1; }

        _platform = PlatformFactory.Create();
        _protected = new ProtectedFiles(Path.Combine(_folder.Root, "protected"));
        _launcher = new Launcher(_platform);
        _launcher.StateChanged += OnLaunchState;
        _launcher.Ended += OnLaunchEnded;

        SDL_SetHint(SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "0");
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_GAMEPAD)) { Log.Error("SDL_Init: " + SDL_GetError()); return 1; }
        CreateScreens();
        _images = new ImageLoader();
        SelectList(0);
        // A key already down at start (or stuck down by a killed program) is not a press: wait for a release first.
        _escWasDown = _platform.IsKeyDown(0x1B);
        if (_escWasDown) Log.Warn("Exit is down at start; ignored until released");

        bool quit = false;
        var frameClock = Stopwatch.StartNew();
        while (!quit)
        {
            float dt = (float)frameClock.Elapsed.TotalSeconds;
            frameClock.Restart();
            SDL_Event e;
            while (SDL_PollEvent(&e))
            {
                if (e.Type == SDL_EventType.SDL_EVENT_QUIT) quit = true;
                else if (e.Type == SDL_EventType.SDL_EVENT_KEY_DOWN && _launcher.State == LaunchState.Idle) OnKey(e.key.scancode, e.key.repeat);
            }
            WatchExit(ref quit);
            _launcher.Tick();
            if (_test != null && _test.Step()) { _exitCode = _test.Passed ? 0 : 2; quit = true; }
            if (_hidden) { SDL_Delay(30); continue; }

            _images.Pump();
            _pos += (_sel - _pos) * Math.Min(1f, dt * 14f);
            if (Math.Abs(_sel - _pos) < 0.001f) _pos = _sel;
            if (_launcher.State == LaunchState.Idle) Draw(); else foreach (var s in _screens) s.Black();
            _frames++;
            if (_fpsClock.Elapsed.TotalSeconds >= 1) { _fps = _frames / _fpsClock.Elapsed.TotalSeconds; _frames = 0; _fpsClock.Restart(); }
        }
        Log.Info("Multiball exit");
        _folder.SaveStats(_lib);
        _images.Dispose();
        SDL_Quit();
        return _exitCode;
    }

    static int _exitCode;
    static SelfTest? _test;

    /// <summary>
    /// --test "name" [--close-after s]: selects the game, launches it, presses Exit after s seconds (the normal close
    /// path), then presses the right flipper on the returned wheel and checks that the selection moved.
    /// </summary>
    sealed class SelfTest(string name, double closeAfter)
    {
        int _phase;
        readonly Stopwatch _clock = Stopwatch.StartNew();
        string? _before;
        public bool Passed { get; private set; }

        public bool Step()
        {
            double t = _clock.Elapsed.TotalSeconds;
            switch (_phase)
            {
                case 0 when t > 2:
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => Key(0x1B, 0x01, down: false);
                    for (int i = 0; i < _lists.Count; i++)
                    {
                        var idx = _lib.Visible(_lists[i].Id).FindIndex(g => g.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
                        if (idx < 0) continue;
                        SelectList(i); _sel = idx; _pos = idx;
                        Log.Info($"TEST launch {_games[_sel].Name}");
                        Launch(_games[_sel]);
                        Next(); return false;
                    }
                    Log.Error($"TEST no game matching '{name}'");
                    return true;
                case 1 when _launcher.State == LaunchState.Idle:
                    Log.Warn("TEST the game ended before the Exit press");
                    _phase = 4; _clock.Restart(); break;
                case 1 when _launcher.State == LaunchState.Playing && t > closeAfter:
                    Log.Info($"TEST pressing Exit; foreground {_platform.Describe(_platform.ForegroundWindow())}");
                    Key(0x1B, 0x01, down: true);
                    Next(); break;
                case 2 when t > 0.25:
                    Key(0x1B, 0x01, down: false);
                    Next(); break;
                case 3 when _launcher.State == LaunchState.Idle:
                    Log.Info($"TEST back on the wheel {t:0.0} s after Exit");
                    Next(); break;
                case 3 when t > 20:
                    Log.Error("TEST game still running 20 s after Exit");
                    return true;
                case 4 when t > 1.5:
                    _before = _games[_sel].Id;
                    Key(0xA1, 0x36, down: true); Thread.Sleep(200); Key(0xA1, 0x36, down: false);
                    Next(); break;
                case 5 when t > 1:
                    Passed = _games[_sel].Id != _before;
                    if (Passed) Log.Info($"TEST PASSED: the wheel took input after the return");
                    else Log.Error("TEST FAILED: the wheel did not react to the right flipper after the return");
                    return true;
            }
            return false;
        }

        void Next() { _phase++; _clock.Restart(); }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        static void Key(byte vk, byte scan, bool down) => keybd_event(vk, scan, down ? 0u : 2u, UIntPtr.Zero);
    }

    // Exit (Esc) through the physical key state, so it works while our windows are hidden behind a game.
    static void WatchExit(ref bool quit)
    {
        bool down = _platform.IsKeyDown(0x1B);
        if (down && !_escWasDown)
        {
            _escHeld.Restart();
            if (_launcher.State != LaunchState.Idle) _launcher.RequestClose();
        }
        if (!down) _escHeld.Reset();
        _escWasDown = down;
        if (!_escHeld.IsRunning) return;
        if (_launcher.State != LaunchState.Idle && _escHeld.Elapsed.TotalSeconds > 3) { _launcher.ForceClose("Exit held 3 s"); _escHeld.Reset(); }
        // A press that closed a game is still held on return; it only counts once released and pressed again,
        // because _escHeld restarts on a new press only.
        else if (_launcher.State == LaunchState.Idle && _escHeld.Elapsed.TotalSeconds > 2) quit = true;
    }

    static void CreateScreens()
    {
        int count;
        var ids = SDL_GetDisplays(&count);
        var displays = new List<(SDL_Rect r, string name)>();
        for (int i = 0; i < count; i++)
        {
            SDL_Rect r;
            SDL_GetDisplayBounds(ids[i], &r);
            displays.Add((r, SDL_GetDisplayName(ids[i]) ?? "?"));
        }
        SDL_free(ids);
        foreach (var d in displays) Log.Info($"display {d.name} {d.r.w}x{d.r.h} at {d.r.x},{d.r.y}");
        if (_settings.Desktop)
        {
            _screens.Add(Screen.Create(Role.Playfield, new SDL_Rect { x = 100, y = 100, w = 720, h = 1280 }, "window", 0, true));
            return;
        }
        var ordered = displays.OrderByDescending(d => (long)d.r.w * d.r.h).ToList();
        var roles = new[] { Role.Playfield, Role.Backglass, Role.Dmd };
        for (int i = 0; i < ordered.Count && i < roles.Length; i++)
        {
            var s = Screen.Create(roles[i], ordered[i].r, ordered[i].name, roles[i] == Role.Playfield ? _settings.PlayfieldRotation : 0, false);
            Log.Info($"{roles[i]} on {ordered[i].name} ({s.OutW}x{s.OutH})");
            _screens.Add(s);
        }
        TakeFocus("start");
    }

    static void SelectList(int idx)
    {
        _listIdx = (idx % _lists.Count + _lists.Count) % _lists.Count;
        _games = _lib.Visible(_lists[_listIdx].Id);
        var keep = _lastGameId != null ? _games.FindIndex(g => g.Id == _lastGameId) : -1;
        _sel = Math.Max(0, keep);
        _pos = _sel;
    }

    static void OnKey(SDL_Scancode sc, bool repeat)
    {
        if (_games.Count == 0) return;
        switch (sc)
        {
            case SDL_Scancode.SDL_SCANCODE_LSHIFT:
            case SDL_Scancode.SDL_SCANCODE_LEFT:
                Move(-1); break;
            case SDL_Scancode.SDL_SCANCODE_RSHIFT:
            case SDL_Scancode.SDL_SCANCODE_RIGHT:
                Move(1); break;
            case SDL_Scancode.SDL_SCANCODE_LCTRL:
            case SDL_Scancode.SDL_SCANCODE_UP:
                if (!repeat) { _lastGameId = null; SelectList(_listIdx - 1); } break;
            case SDL_Scancode.SDL_SCANCODE_RCTRL:
            case SDL_Scancode.SDL_SCANCODE_DOWN:
                if (!repeat) { _lastGameId = null; SelectList(_listIdx + 1); } break;
            case SDL_Scancode.SDL_SCANCODE_1:
            case SDL_Scancode.SDL_SCANCODE_RETURN:
                if (!repeat) Launch(_games[_sel]); break;
        }
    }

    static void Move(int d)
    {
        int n = _games.Count;
        _sel = (_sel + d + n) % n;
        if (_sel - _pos > n / 2f) _pos += n;
        else if (_pos - _sel > n / 2f) _pos -= n;
    }

    static void Launch(Game game)
    {
        _lastGameId = game.Id;
        LaunchSpec spec;
        try { spec = _lib.Resolve(game); }
        catch (Exception e) { Toast($"{game.Name}: {e.Message}"); Log.Error($"cannot resolve {game.Name}: {e.Message}"); return; }
        foreach (var line in _protected.Check(spec.ProtectedFiles)) Log.Info(line);
        foreach (var s in _screens) s.Black(); // curtain
        _launcher.Start(spec);
    }

    static void OnLaunchState(LaunchState state)
    {
        // Hide once the game shows a window; the black curtain covers the time before.
        if (state == LaunchState.Playing && !_hidden)
        {
            Log.Info($"hiding wheel; foreground {_platform.Describe(_platform.ForegroundWindow())}");
            foreach (var s in _screens) s.Hide();
            _hidden = true;
        }
    }

    static void OnLaunchEnded(LaunchResult r)
    {
        var id = _lastGameId!;
        bool hid = _lib.Record(id, r);
        _folder.SaveStats(_lib);
        var clock = Stopwatch.StartNew();
        foreach (var s in _screens) { s.Show(); s.Black(); }
        _hidden = false;
        _escHeld.Reset();
        TakeFocus($"return, shown in {clock.ElapsedMilliseconds} ms");
        if (!r.Success)
        {
            var name = _lib.GetGame(id)?.Name ?? id;
            Toast(hid ? $"{name} failed 3 times and is hidden: {r.Message}" : $"{name}: {r.Message}");
            if (hid) SelectList(_listIdx);
        }
    }

    static void Toast(string text) { _toast = text; _toastClock.Restart(); }

    static void TakeFocus(string why)
    {
        var pf = _screens[0];
        var clock = Stopwatch.StartNew();
        for (int attempt = 1; attempt <= 30; attempt++)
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

    static void Draw()
    {
        if (_toast != null && _toastClock.Elapsed.TotalSeconds > 6) _toast = null;
        var list = _lists[_listIdx];
        var game = _games.Count > 0 ? _games[_sel] : null;
        foreach (var s in _screens)
        {
            s.Begin();
            float w = s.CanvasW, h = s.CanvasH;
            if (game == null) { s.End(); continue; }
            switch (s.Role)
            {
                case Role.Playfield:
                    if (_lib.FindMedia(game, "Playfield") is { } pf && _images.Get(s, pf, s.CanvasW, s.CanvasH) is { } pt)
                    { s.Draw(pt, 0, 0, w, h, cover: true); s.Fill(0, 0, w, h, 0, 0, 0, 170); }
                    if (_images.Text(s, list.Name, MathF.Round(h * 0.018f), new SKColor(200, 200, 200)) is { } lt)
                        s.Draw(lt, 0, h * 0.05f, w, h * 0.03f);
                    float baseSize = w * 0.30f, cy = h * 0.70f;
                    const int span = 5;
                    for (int k = -span; k <= span; k++)
                    {
                        int idx = (int)Math.Round(_pos) + k;
                        float off = idx - _pos;
                        if (Math.Abs(off) > span) continue;
                        var g = _games[((idx % _games.Count) + _games.Count) % _games.Count];
                        float size = baseSize * Math.Max(0.35f, 1f - 0.22f * Math.Abs(off));
                        float x = w / 2 + off * baseSize * 0.78f - size / 2;
                        byte alpha = (byte)Math.Clamp(255 - 40 * Math.Abs(off), 60, 255);
                        if (_lib.FindMedia(g, "Wheel") is { } wp && _images.Get(s, wp, 512, 512) is { } wt)
                            s.Draw(wt, x, cy - size / 2, size, size, alpha: alpha);
                        else if (_images.Text(s, g.Name, 40, SKColors.White) is { } tt)
                            s.Draw(tt, x, cy - size / 2, size, size, alpha: alpha);
                    }
                    if (_images.Text(s, game.Name, MathF.Round(h * 0.022f), SKColors.White) is { } title)
                        s.Draw(title, 0, h * 0.82f, w, h * 0.04f);
                    var sub = string.Join("  ·  ", new[] { game.Manufacturer, game.Year?.ToString(), $"{_sel + 1} / {_games.Count}" }.Where(x => !string.IsNullOrEmpty(x)));
                    if (_images.Text(s, sub, MathF.Round(h * 0.014f), new SKColor(180, 180, 180)) is { } st)
                        s.Draw(st, 0, h * 0.865f, w, h * 0.025f);
                    if (_toast != null && _images.Text(s, _toast, MathF.Round(h * 0.012f), new SKColor(255, 120, 90)) is { } tt2)
                    { s.Fill(0, h * 0.92f, w, h * 0.04f, 0, 0, 0, 200); s.Draw(tt2, w * 0.02f, h * 0.925f, w * 0.96f, h * 0.03f); }
                    if (_images.Text(s, $"{_fps:0} fps", 28, new SKColor(110, 110, 110)) is { } fps)
                        s.Draw(fps, 10, 10, 160, 40);
                    break;
                case Role.Backglass:
                    if (_lib.FindMedia(game, "Backglass") is { } bg && _images.Get(s, bg, s.CanvasW, s.CanvasH) is { } bt) s.Draw(bt, 0, 0, w, h);
                    else if (_images.Text(s, game.Name, 64, SKColors.White) is { } bt2) s.Draw(bt2, 0, 0, w, h);
                    break;
                case Role.Dmd:
                    var dmd = _lib.FindMedia(game, "ScoreView") ?? _lib.FindMedia(game, "FullDMD") ?? _lib.FindMedia(game, "DMD");
                    if (dmd != null && _images.Get(s, dmd, s.CanvasW, s.CanvasH) is { } dt) s.Draw(dt, 0, 0, w, h);
                    else if (_images.Text(s, game.Name, 48, new SKColor(255, 90, 40)) is { } dt2) s.Draw(dt2, 0, 0, w, h);
                    break;
            }
            s.End();
        }
    }
}
