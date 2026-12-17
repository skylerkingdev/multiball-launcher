using System.Diagnostics;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Multiball.Prototype;

// Milestone 0 prototype: wheel on all cabinet screens, launch any game, come back with focus.
// Keys: flippers (Shift / Ctrl) move, Enter or 1 launches, R turns the playfield, hold Esc 2 s to quit.
// While a game runs: hold Esc 3 s to force it closed.
unsafe static class Program
{
    enum State { Wheel, Launching, Running }

    static Config _cfg = null!;
    static List<Game> _games = null!;
    static readonly List<Screen> _screens = new();
    static ImageLoader _images = null!;
    static int _sel;
    static float _pos;
    static State _state = State.Wheel;
    static Process? _started, _watched;
    static Game? _current;
    static readonly Stopwatch _launchClock = new();
    static readonly Stopwatch _escHeld = new();
    static double _tRunning;
    static bool _hidden;
    static int _frames;
    static double _fps;
    static readonly Stopwatch _fpsClock = Stopwatch.StartNew();
    static long _lastPoll;

    static int Main(string[] args)
    {
        _cfg = Config.Load(args);
        Log.Write($"prototype start, tables {_cfg.TablesRoot}");
        _games = Library.Load(_cfg);
        Log.Write($"{_games.Count} games ({string.Join(", ", _games.GroupBy(g => g.Kind).Select(g => $"{g.Key} {g.Count()}"))})");
        if (_games.Count == 0) return 1;
        if (_cfg.StartWith != null)
            _sel = Math.Max(0, _games.FindIndex(g => g.Title.Contains(_cfg.StartWith, StringComparison.OrdinalIgnoreCase)));
        _pos = _sel;

        SDL_SetHint(SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "0");
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_GAMEPAD)) { Log.Write("SDL_Init: " + SDL_GetError()); return 1; }
        CreateScreens();
        _images = new ImageLoader();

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
                else if (e.Type == SDL_EventType.SDL_EVENT_KEY_DOWN && _state == State.Wheel) OnKey(e.key.scancode, e.key.repeat);
                else if (e.Type == SDL_EventType.SDL_EVENT_KEY_UP && e.key.scancode == SDL_Scancode.SDL_SCANCODE_ESCAPE) _escHeld.Reset();
            }
            if (_state == State.Wheel && _escHeld.IsRunning && _escHeld.Elapsed.TotalSeconds > 2) quit = true;

            UpdateLaunch();
            if (_cfg.Test && TestStep()) quit = true;
            if (_hidden) { SDL_Delay(50); continue; }

            _images.Pump();
            _pos += (_sel - _pos) * Math.Min(1f, dt * 14f);
            if (Math.Abs(_sel - _pos) < 0.001f) _pos = _sel;
            if (_state == State.Wheel) DrawWheel(); else foreach (var s in _screens) s.Black();

            _frames++;
            if (_fpsClock.Elapsed.TotalSeconds >= 1) { _fps = _frames / _fpsClock.Elapsed.TotalSeconds; _frames = 0; _fpsClock.Restart(); }
        }
        Log.Write("prototype exit");
        _images.Dispose();
        SDL_Quit();
        return _exitCode;
    }

    // Test mode: launch the selected game after 3 s, close it after CloseAfter s (Esc, then kill after 15 s more),
    // then press the right flipper (Right Shift) on the returned wheel and check that the selection moved.
    static int _testPhase, _exitCode, _selBefore;
    static readonly Stopwatch _testClock = Stopwatch.StartNew();
    static bool TestStep()
    {
        double t = _testClock.Elapsed.TotalSeconds;
        switch (_testPhase)
        {
            case 0 when t > 3 && _state == State.Wheel:
                Log.Write($"TEST launch {_games[_sel].Title}");
                Launch(_games[_sel]);
                _testPhase = 1; _testClock.Restart();
                break;
            case 1 when _state == State.Wheel:
                Log.Write("TEST game ended before the close step");
                _testPhase = 3; _testClock.Restart();
                break;
            case 1 when _state == State.Running && _hidden && t > _cfg.CloseAfter:
                if (_cfg.CloseWith == "esc")
                {
                    Log.Write($"TEST pressing Esc; foreground {Win32.Describe(Win32.GetForegroundWindow())}");
                    Win32.keybd_event(0x1B, 0x01, 0, UIntPtr.Zero); // released in phase 5, so the Exit watch sees it held
                    _testPhase = 5; _testClock.Restart();
                    return false;
                }
                else
                {
                    Log.Write("TEST killing the game");
                    try { _watched!.Kill(true); } catch (Exception e) { Log.Write($"kill failed: {e.Message}"); }
                }
                _testPhase = 2; _testClock.Restart();
                break;
            case 5 when t > 0.25:
                Win32.keybd_event(0x1B, 0x01, 2, UIntPtr.Zero);
                if (!_closeAsked.IsRunning && _state != State.Wheel) Log.Write("TEST note: the Exit watch did not see the Esc press");
                _testPhase = 2; _testClock.Restart();
                break;
            case 2 when _state == State.Wheel:
                Log.Write($"TEST back on the wheel {t:0.0} s after the close step");
                _testPhase = 3; _testClock.Restart();
                break;
            case 2 when t > 15:
                Log.Write("TEST game still running 15 s after Esc: killing");
                try { _watched!.Kill(true); } catch { }
                _testClock.Restart();
                break;
            case 3 when t > 1.5:
                _selBefore = _sel;
                Log.Write($"TEST pressing Right Shift; foreground {Win32.Describe(Win32.GetForegroundWindow())}, SDL keyboard focus {(SDL_GetKeyboardFocus() == _screens[0].Window ? "playfield" : "NOT playfield")}");
                Win32.TapKey(0xA1, 0x36);
                _testPhase = 4; _testClock.Restart();
                break;
            case 4 when t > 1:
                bool ok = _sel != _selBefore;
                Log.Write(ok ? $"TEST PASSED: wheel took input after the return ({_games[_selBefore].Title} -> {_games[_sel].Title})"
                             : "TEST FAILED: the wheel did not react to Right Shift after the return");
                _exitCode = ok ? 0 : 2;
                return true;
        }
        return false;
    }

    static void CreateScreens()
    {
        int count;
        var ids = SDL_GetDisplays(&count);
        var displays = new List<(SDL_DisplayID id, SDL_Rect r, string name)>();
        for (int i = 0; i < count; i++)
        {
            SDL_Rect r;
            SDL_GetDisplayBounds(ids[i], &r);
            displays.Add((ids[i], r, SDL_GetDisplayName(ids[i]) ?? "?"));
        }
        SDL_free(ids);
        foreach (var d in displays) Log.Write($"display {d.id}: {d.name} {d.r.w}x{d.r.h} at {d.r.x},{d.r.y}");

        if (_cfg.Desktop)
        {
            _screens.Add(Screen.Create(Role.Playfield, new SDL_Rect { x = 100, y = 100, w = 720, h = 1280 }, "window", 0, true));
            return;
        }
        // Largest display is the playfield, then backglass, then DMD (by pixel count).
        var ordered = displays.OrderByDescending(d => (long)d.r.w * d.r.h).ToList();
        var roles = new[] { Role.Playfield, Role.Backglass, Role.Dmd };
        for (int i = 0; i < ordered.Count && i < roles.Length; i++)
        {
            var s = Screen.Create(roles[i], ordered[i].r, ordered[i].name, roles[i] == Role.Playfield ? _cfg.PlayfieldRotation : 0, false);
            Log.Write($"{roles[i]} on {ordered[i].name}, output {s.OutW}x{s.OutH}, canvas {s.CanvasW}x{s.CanvasH}");
            _screens.Add(s);
        }
        TakeFocus("start");
    }

    static void OnKey(SDL_Scancode sc, bool repeat)
    {
        switch (sc)
        {
            case SDL_Scancode.SDL_SCANCODE_LSHIFT:
            case SDL_Scancode.SDL_SCANCODE_LCTRL:
                _sel = (_sel - 1 + _games.Count) % _games.Count; FixWrap(); break;
            case SDL_Scancode.SDL_SCANCODE_RSHIFT:
            case SDL_Scancode.SDL_SCANCODE_RCTRL:
                _sel = (_sel + 1) % _games.Count; FixWrap(); break;
            case SDL_Scancode.SDL_SCANCODE_RETURN:
            case SDL_Scancode.SDL_SCANCODE_1:
                if (!repeat) Launch(_games[_sel]); break;
            case SDL_Scancode.SDL_SCANCODE_R:
                if (!repeat) foreach (var s in _screens.Where(s => s.Role == Role.Playfield)) { s.Rotation = (s.Rotation + 90) % 360; s.UpdateSize(); s.Textures.Clear(); Log.Write($"rotation {s.Rotation}"); }
                break;
            case SDL_Scancode.SDL_SCANCODE_ESCAPE:
                if (!repeat) _escHeld.Restart(); break;
        }
    }

    // Keep the animated position next to the selection when the wheel wraps around.
    static void FixWrap()
    {
        int n = _games.Count;
        if (_sel - _pos > n / 2f) _pos += n;
        else if (_pos - _sel > n / 2f) _pos -= n;
    }

    static void DrawWheel()
    {
        var game = _games[_sel];
        foreach (var s in _screens)
        {
            s.Begin();
            float w = s.CanvasW, h = s.CanvasH;
            switch (s.Role)
            {
                case Role.Playfield:
                    if (game.Media.TryGetValue("Playfield", out var pf) && _images.Get(s, pf, s.CanvasW, s.CanvasH) is { } pt)
                    { s.Draw(pt, 0, 0, w, h, cover: true); s.Fill(0, 0, w, h, 0, 0, 0, 170); }
                    float baseSize = w * 0.30f, cy = h * 0.70f;
                    int span = 5;
                    for (int k = -span; k <= span; k++)
                    {
                        int idx = (int)Math.Round(_pos) + k;
                        float off = idx - _pos;
                        if (Math.Abs(off) > span) continue;
                        var g = _games[((idx % _games.Count) + _games.Count) % _games.Count];
                        float scale = Math.Max(0.35f, 1f - 0.22f * Math.Abs(off));
                        float size = baseSize * scale;
                        float x = w / 2 + off * baseSize * 0.78f - size / 2;
                        byte alpha = (byte)Math.Clamp(255 - 40 * Math.Abs(off), 60, 255);
                        if (g.Media.TryGetValue("Wheel", out var wp) && _images.Get(s, wp, 512, 512) is { } wt)
                            s.Draw(wt, x, cy - size / 2, size, size, alpha: alpha);
                        else if (_images.Text(s, g.Title, 40, SKColors.White) is { } tt)
                            s.Draw(tt, x, cy - size / 2, size, size, alpha: alpha);
                    }
                    if (_images.Text(s, game.Title, MathF.Round(h * 0.022f), SKColors.White) is { } title)
                        s.Draw(title, 0, h * 0.82f, w, h * 0.04f);
                    if (_images.Text(s, $"{game.Kind}  ·  {_sel + 1} / {_games.Count}", MathF.Round(h * 0.014f), new SKColor(180, 180, 180)) is { } sub)
                        s.Draw(sub, 0, h * 0.865f, w, h * 0.025f);
                    if (_images.Text(s, $"{_fps:0} fps", 28, new SKColor(120, 120, 120)) is { } fps)
                        s.Draw(fps, 10, 10, 160, 40);
                    break;
                case Role.Backglass:
                    if (game.Media.TryGetValue("Backglass", out var bg) && _images.Get(s, bg, s.CanvasW, s.CanvasH) is { } bt)
                        s.Draw(bt, 0, 0, w, h);
                    else if (_images.Text(s, game.Title, 64, SKColors.White) is { } bt2) s.Draw(bt2, 0, 0, w, h);
                    break;
                case Role.Dmd:
                    var dmdPath = game.Media.GetValueOrDefault("FullDMD") ?? game.Media.GetValueOrDefault("DMD") ?? game.Media.GetValueOrDefault("ScoreView");
                    if (dmdPath != null && _images.Get(s, dmdPath, s.CanvasW, s.CanvasH) is { } dt)
                        s.Draw(dt, 0, 0, w, h);
                    else if (_images.Text(s, game.Title, 48, new SKColor(255, 90, 40)) is { } dt2) s.Draw(dt2, 0, 0, w, h);
                    break;
            }
            s.End();
        }
    }

    static void Launch(Game game)
    {
        _current = game;
        Log.Write($"launch {game.Title} [{game.Kind}]: {game.Target} {game.Arguments}");
        foreach (var s in _screens) s.Black(); // curtain
        Win32.AllowSetForegroundWindow(Win32.ASFW_ANY);
        try
        {
            _started = Process.Start(new ProcessStartInfo(game.Target, game.Arguments)
            {
                UseShellExecute = false,
                WorkingDirectory = game.WorkingDirectory ?? Path.GetDirectoryName(game.Target) ?? "",
            });
        }
        catch (Exception e)
        {
            Log.Write($"launch failed: {e.Message}");
            _state = State.Wheel;
            return;
        }
        _watched = null;
        _tRunning = 0;
        _launchClock.Restart();
        _lastPoll = -1000;
        _state = State.Launching;
    }

    static void UpdateLaunch()
    {
        if (_state is State.Wheel) return;
        long now = _launchClock.ElapsedMilliseconds;
        bool poll = now - _lastPoll >= 100;
        if (poll) _lastPoll = now;
        var game = _current!;

        if (_state == State.Launching && poll)
        {
            if (game.WatchProcess == null) _watched = _started;
            else
            {
                var name = Path.GetFileNameWithoutExtension(game.WatchProcess);
                _watched = Process.GetProcessesByName(name).FirstOrDefault();
            }
            if (_watched != null)
            {
                _tRunning = now / 1000.0;
                Log.Write($"running after {_tRunning:0.0} s (pid {_watched.Id})");
                _state = State.Running;
            }
            else if (now > game.StartTimeout * 1000)
            {
                Log.Write($"FAILED: no {game.WatchProcess ?? "process"} within {game.StartTimeout} s");
                Return();
            }
        }
        else if (_state == State.Running)
        {
            if (!_hidden && poll)
            {
                var hwnd = Win32.FindVisibleWindow(_watched!.Id);
                if (hwnd != IntPtr.Zero || now / 1000.0 - _tRunning > 20)
                {
                    Log.Write($"game window {Win32.Describe(hwnd)} after {now / 1000.0:0.0} s; foreground {Win32.Describe(Win32.GetForegroundWindow())}; hiding wheel");
                    foreach (var s in _screens) s.Hide();
                    _hidden = true;
                }
            }
            // Exit button: a press asks the game to close (WM_CLOSE to its windows), force after 4 s;
            // holding it 3 s forces at once.
            bool esc = (Win32.GetAsyncKeyState(Win32.VK_ESCAPE) & 0x8000) != 0;
            if (esc && !_escHeld.IsRunning) { _escHeld.Restart(); RequestClose("Esc"); }
            if (!esc) _escHeld.Reset();
            if ((_escHeld.IsRunning && _escHeld.Elapsed.TotalSeconds > 3) || (_closeAsked.IsRunning && _closeAsked.Elapsed.TotalSeconds > 4))
            {
                Log.Write("force closing");
                try { _watched!.Kill(true); } catch (Exception e) { Log.Write($"kill failed: {e.Message}"); }
                _escHeld.Reset(); _closeAsked.Reset();
            }
            bool exited;
            try { exited = _watched!.HasExited; } catch { exited = true; }
            if (exited)
            {
                Log.Write($"game ended after {now / 1000.0:0.0} s");
                Return();
            }
        }
    }

    static readonly Stopwatch _closeAsked = new();
    static void RequestClose(string why)
    {
        if (_watched == null || _closeAsked.IsRunning) return;
        int n = Win32.PostClose(_watched.Id);
        Log.Write($"{why}: asked the game to close ({n} windows)");
        _closeAsked.Restart();
    }

    static void Return()
    {
        _closeAsked.Reset();
        var clock = Stopwatch.StartNew();
        foreach (var s in _screens) { s.Show(); s.Black(); }
        _hidden = false;
        _escHeld.Reset();
        _state = State.Wheel;
        TakeFocus($"return, windows shown in {clock.ElapsedMilliseconds} ms");
    }

    // Foreground + SDL keyboard focus on the playfield window, verified and retried.
    static void TakeFocus(string why)
    {
        var pf = _screens[0];
        var clock = Stopwatch.StartNew();
        for (int attempt = 1; attempt <= 30; attempt++)
        {
            SDL_RaiseWindow(pf.Window);
            bool fg = Win32.ForceForeground(pf.Hwnd);
            SDL_PumpEvents();
            bool kb = SDL_GetKeyboardFocus() == pf.Window;
            if (fg && kb)
            {
                Log.Write($"focus OK ({why}) attempt {attempt}, {clock.ElapsedMilliseconds} ms");
                return;
            }
            SDL_Delay(100);
        }
        Log.Write($"FOCUS FAILED ({why}): foreground {Win32.Describe(Win32.GetForegroundWindow())}, SDL keyboard focus {(SDL_GetKeyboardFocus() == null ? "none" : "other window")}");
    }
}
