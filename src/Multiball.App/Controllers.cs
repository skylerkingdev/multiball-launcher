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
    /// <summary>The gamepad pressed last: its buttons name the hints.</summary>
    static SDL_JoystickID _lastPad;

    /// <summary>
    /// A gamepad input's name on the pad pressed last: "A" or "Cross", "LB" or "L1", "Menu" or "Options", "D-pad".
    /// Null for names that are not a gamepad's.
    /// </summary>
    public static string? Label(string input)
    {
        if (!input.StartsWith("Pad ", StringComparison.OrdinalIgnoreCase)) return null;
        var p = input[4..].ToLowerInvariant();
        _pads.TryGetValue(_lastPad, out var handle);
        var pad = (SDL_Gamepad*)handle;
        var type = pad != null ? SDL_GetGamepadType(pad) : SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOXONE;
        bool old = type == SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOX360; // and most cabinet boards that present as a gamepad
        bool ps = type is SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5;
        bool nintendo = type.ToString().Contains("NINTENDO", StringComparison.Ordinal);
        if (p is "a" or "b" or "x" or "y")
        {
            var button = SDL_GetGamepadButtonFromString(p);
            var label = pad != null ? SDL_GetGamepadButtonLabel(pad, button) : SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_UNKNOWN;
            return label switch
            {
                SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_A => "A",
                SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_B => "B",
                SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_X => "X",
                SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_Y => "Y",
                SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_CROSS => "Cross",
                SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_CIRCLE => "Circle",
                SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_SQUARE => "Square",
                SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_TRIANGLE => "Triangle",
                _ => p.ToUpperInvariant(),
            };
        }
        return p switch
        {
            "start" => ps ? "Options" : nintendo ? "+" : old ? "Start" : "Menu",
            "back" => ps ? "Share" : nintendo ? "\u2212" : old ? "Back" : "View",
            "guide" => "Home",
            "leftshoulder" => ps ? "L1" : nintendo ? "L" : "LB",
            "rightshoulder" => ps ? "R1" : nintendo ? "R" : "RB",
            "lefttrigger+" => ps ? "L2" : nintendo ? "ZL" : "LT",
            "righttrigger+" => ps ? "R2" : nintendo ? "ZR" : "RT",
            "dpleft" or "dpright" or "dpup" or "dpdown" => "D-pad",
            _ when p.StartsWith("left", StringComparison.Ordinal) => "Left stick",
            _ when p.StartsWith("right", StringComparison.Ordinal) => "Right stick",
            _ => p,
        };
    }

    /// <summary>
    /// Whether any of these inputs is down now, read from the controllers' state (used while a game runs, when the
    /// wheel's events are not read).
    /// </summary>
    public static bool AnyDown(IEnumerable<string> inputs)
    {
        if (!_on) return false;
        foreach (var name in inputs)
        {
            if (name.StartsWith("Pad ", StringComparison.OrdinalIgnoreCase))
            {
                var b = SDL_GetGamepadButtonFromString(name[4..]);
                if (b != SDL_GamepadButton.SDL_GAMEPAD_BUTTON_INVALID)
                {
                    foreach (var p in _pads.Values) if (SDL_GetGamepadButton((SDL_Gamepad*)p, b)) return true;
                    continue;
                }
                var axis = SDL_GetGamepadAxisFromString(name[4..^1]); // "lefttrigger+": an axis and its direction
                if (axis == SDL_GamepadAxis.SDL_GAMEPAD_AXIS_INVALID) continue;
                int sign = name[^1] == '-' ? -1 : 1;
                foreach (var p in _pads.Values) if (sign * SDL_GetGamepadAxis((SDL_Gamepad*)p, axis) > 16000) return true;
            }
            else if (name.StartsWith("Joy hat ", StringComparison.OrdinalIgnoreCase))
            {
                uint bit = name[8..].ToLowerInvariant() switch { "up" => SDL_HAT_UP, "down" => SDL_HAT_DOWN, "left" => SDL_HAT_LEFT, "right" => SDL_HAT_RIGHT, _ => 0u };
                foreach (var j in _sticks.Values) if ((SDL_GetJoystickHat((SDL_Joystick*)j, 0) & bit) != 0) return true;
            }
            else if (name.StartsWith("Joy button ", StringComparison.OrdinalIgnoreCase) && int.TryParse(name[11..], out var n) && n > 0)
                foreach (var j in _sticks.Values) if (SDL_GetJoystickButton((SDL_Joystick*)j, n - 1)) return true;
        }
        return false;
    }

    /// <summary>Whether a controller that could press one of these inputs is connected.</summary>
    public static bool CanPress(IEnumerable<string> inputs) =>
        inputs.Any(n => n.StartsWith("Pad ", StringComparison.OrdinalIgnoreCase) ? _pads.Count > 0 : _sticks.Count > 0);

    /// <summary>Names of the connected controllers, for the companion.</summary>
    public static List<string> Connected()
    {
        var names = new List<string>();
        foreach (var p in _pads.Values) names.Add(SDL_GetGamepadName((SDL_Gamepad*)p) ?? "Gamepad");
        foreach (var j in _sticks.Values) names.Add(SDL_GetJoystickName((SDL_Joystick*)j) ?? "Controller");
        return names;
    }

    /// <param name="duringGames">controllers are also read while a game has the screen (a pad's Exit closes the game)</param>
    public static void Start(bool duringGames = false)
    {
        SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, duringGames ? "1" : "0"); // also takes effect while on
        if (_on) return;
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
                if (e.Type == SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN) _lastPad = e.gbutton.which;
                if (active && SDL_GetGamepadStringForButton((SDL_GamepadButton)e.gbutton.button) is { } b)
                    input.Named("Pad " + b, e.Type == SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN, now);
                return true;
            case SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION:
                if (Math.Abs((int)e.gaxis.value) > 16000) _lastPad = e.gaxis.which;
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
