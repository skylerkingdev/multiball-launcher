using SDL;
using static SDL.SDL3;

namespace Multiball.App;

/// <summary>
/// Gamepads and other game controllers on the wheel. They are read only while the wheel is up: while a game runs the
/// controller system is shut down entirely (no polling, no threads), so the game has them to itself.
/// </summary>
unsafe static class Controllers
{
    static readonly Dictionary<SDL_JoystickID, nint> _pads = new();
    static readonly Dictionary<SDL_JoystickID, nint> _sticks = new();
    /// <summary>Axis directions now past half way ("Pad leftx-"), to send each press and release once.</summary>
    static readonly HashSet<string> _axesDown = new();
    static readonly Dictionary<SDL_JoystickID, byte> _hats = new();
    static bool _on;

    /// <summary>Names of the connected controllers, for the companion.</summary>
    public static List<string> Connected()
    {
        var names = new List<string>();
        foreach (var p in _pads.Values) names.Add(SDL_GetGamepadName((SDL_Gamepad*)p) ?? "Gamepad");
        foreach (var j in _sticks.Values) names.Add(SDL_GetJoystickName((SDL_Joystick*)j) ?? "Controller");
        return names;
    }

    public static void Start()
    {
        if (_on) return;
        SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "0");
        _on = SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD);
        if (!_on) Multiball.Core.Log.Warn($"controllers: {SDL_GetError()}");
        // Devices already connected arrive as ADDED events.
    }

    /// <summary>A game starts: let go of every controller and stop the controller system.</summary>
    public static void Stop()
    {
        if (!_on) return;
        foreach (var p in _pads.Values) SDL_CloseGamepad((SDL_Gamepad*)p);
        foreach (var j in _sticks.Values) SDL_CloseJoystick((SDL_Joystick*)j);
        _pads.Clear(); _sticks.Clear(); _axesDown.Clear(); _hats.Clear();
        SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD);
        _on = false;
    }

    /// <summary>Handles a controller event; true if it was one.</summary>
    public static bool Handle(in SDL_Event e, Input input, double now, bool active)
    {
        switch (e.Type)
        {
            case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
                if (!_pads.ContainsKey(e.gdevice.which) && SDL_OpenGamepad(e.gdevice.which) is var g && g != null)
                {
                    _pads[e.gdevice.which] = (nint)g;
                    Multiball.Core.Log.Info($"controllers: gamepad {SDL_GetGamepadName(g)}");
                }
                return true;
            case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                if (_pads.Remove(e.gdevice.which, out var gp)) SDL_CloseGamepad((SDL_Gamepad*)gp);
                return true;
            case SDL_EventType.SDL_EVENT_JOYSTICK_ADDED:
                // Gamepads also arrive as joysticks: those are read as gamepads only.
                if (!SDL_IsGamepad(e.jdevice.which) && !_sticks.ContainsKey(e.jdevice.which) && SDL_OpenJoystick(e.jdevice.which) is var j && j != null)
                {
                    _sticks[e.jdevice.which] = (nint)j;
                    Multiball.Core.Log.Info($"controllers: {SDL_GetJoystickName(j)} (buttons {SDL_GetNumJoystickButtons(j)}, hats {SDL_GetNumJoystickHats(j)})");
                }
                return true;
            case SDL_EventType.SDL_EVENT_JOYSTICK_REMOVED:
                if (_sticks.Remove(e.jdevice.which, out var js)) SDL_CloseJoystick((SDL_Joystick*)js);
                return true;

            case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN:
            case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP:
                if (active && SDL_GetGamepadStringForButton((SDL_GamepadButton)e.gbutton.button) is { } b)
                    input.Named("Pad " + b, e.Type == SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN, now);
                return true;
            case SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION:
                if (active && SDL_GetGamepadStringForAxis((SDL_GamepadAxis)e.gaxis.axis) is { } a)
                {
                    int v = e.gaxis.value;
                    Axis(input, now, $"Pad {a}+", v > 16000, v < 12000);
                    Axis(input, now, $"Pad {a}-", v < -16000, v > -12000);
                }
                return true;
            case SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_DOWN:
            case SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_UP:
                if (active && _sticks.ContainsKey(e.jbutton.which))
                    input.Named($"Joy button {e.jbutton.button + 1}", e.Type == SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_DOWN, now);
                return true;
            case SDL_EventType.SDL_EVENT_JOYSTICK_HAT_MOTION:
                if (active && _sticks.ContainsKey(e.jhat.which))
                {
                    _hats.TryGetValue(e.jhat.which, out var was);
                    byte now8 = e.jhat.value;
                    foreach (var (bit, dir) in new[] { (SDL_HAT_UP, "up"), (SDL_HAT_DOWN, "down"), (SDL_HAT_LEFT, "left"), (SDL_HAT_RIGHT, "right") })
                        if (((was ^ now8) & bit) != 0) input.Named($"Joy hat {dir}", (now8 & bit) != 0, now);
                    _hats[e.jhat.which] = now8;
                }
                return true;
            case SDL_EventType.SDL_EVENT_JOYSTICK_AXIS_MOTION:
            case SDL_EventType.SDL_EVENT_JOYSTICK_BALL_MOTION:
                return true; // never read (nudge sensors and plungers on a cabinet)
        }
        return false;
    }

    /// <summary>An axis direction pressed past the press point and released below the release point (no chatter).</summary>
    static void Axis(Input input, double now, string name, bool press, bool release)
    {
        if (press && _axesDown.Add(name)) input.Named(name, true, now);
        else if (release && _axesDown.Remove(name)) input.Named(name, false, now);
    }
}
