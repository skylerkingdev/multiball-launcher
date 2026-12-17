using SDL;
using static SDL.SDL3;

namespace Multiball.App;

/// <summary>Cabinet buttons. Defaults follow VPX's keys; desktop keys (arrows, Enter, Backspace) and gamepads work too.</summary>
enum Act { Left, Right, PrevPage, NextPage, Start, Exit }

enum Gesture
{
    /// <summary>Button went down (flippers and magna saves act on this).</summary>
    Press,
    /// <summary>Held button auto-repeat (flippers and magna saves).</summary>
    Repeat,
    /// <summary>Released before the hold time (Start plays, Exit goes back).</summary>
    Tap,
    /// <summary>Held for the hold time (Start: options, Exit: System menu). Fires once; no Tap follows.</summary>
    Hold,
}

/// <summary>
/// Turns keys and controller buttons into cabinet buttons. Inputs have names, which the settings bind to buttons:
/// a key's SDL name ("Left Shift"), a gamepad's "Pad a", "Pad dpleft", "Pad leftx-" (stick or trigger past half
/// way), and for other controllers (arcade encoders) "Joy button 3" and "Joy hat left". Joystick axes are never read:
/// on a cabinet they are nudge sensors and plungers.
/// </summary>
sealed class Input
{
    readonly Dictionary<string, Act> _map = new(StringComparer.OrdinalIgnoreCase);
    readonly bool[] _down = new bool[6];
    readonly double[] _downAt = new double[6];
    readonly double[] _nextRepeat = new double[6];
    readonly bool[] _holdFired = new bool[6];
    readonly bool[] _swallowed = new bool[6];
    /// <summary>Inputs now down, by name (several inputs can make the same button).</summary>
    readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<(Act Act, Gesture Gesture)> Events = new();
    public double HoldSeconds { get; set; } = 0.8;
    public double LastInput { get; private set; }
    /// <summary>While set, the next input pressed goes here (by name) instead of being a button: learning a control.</summary>
    public Action<string>? Learner { get; set; }

    public Input(params Dictionary<string, List<string>>[] bindings) => SetBindings(bindings);

    public void SetBindings(params Dictionary<string, List<string>>[] bindings)
    {
        _map.Clear();
        foreach (var set in bindings)
            foreach (var (actName, names) in set)
            {
                if (!Enum.TryParse<Act>(actName, true, out var act)) { Multiball.Core.Log.Warn($"unknown action in control settings: {actName}"); continue; }
                foreach (var n in names)
                {
                    if (!IsPadName(n) && SDL_GetScancodeFromName(n) == SDL_Scancode.SDL_SCANCODE_UNKNOWN)
                        Multiball.Core.Log.Warn($"unknown key name in control settings: {n}");
                    else _map[n] = act;
                }
            }
    }

    public static bool IsPadName(string n) => n.StartsWith("Pad ", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Joy ", StringComparison.OrdinalIgnoreCase);

    public static Dictionary<string, List<string>> DefaultBindings() => new()
    {
        ["Left"] = new() { "Left Shift", "Left" },
        ["Right"] = new() { "Right Shift", "Right" },
        ["PrevPage"] = new() { "Left Ctrl", "Up", "PageUp" },
        ["NextPage"] = new() { "Right Ctrl", "Down", "PageDown" },
        ["Start"] = new() { "1", "Return" },
        ["Exit"] = new() { "Escape", "Backspace" },
    };

    /// <summary>
    /// Gamepads (Xbox, PlayStation, Switch, and cabinet boards that present as one). Buttons and d-pad only: on a cabinet
    /// board a "stick" may be the nudge sensor and a "trigger" the plunger, so those are only used when added by hand.
    /// </summary>
    public static Dictionary<string, List<string>> DefaultPadBindings() => new()
    {
        ["Left"] = new() { "Pad leftshoulder", "Pad dpleft" },
        ["Right"] = new() { "Pad rightshoulder", "Pad dpright" },
        ["PrevPage"] = new() { "Pad dpup" },
        ["NextPage"] = new() { "Pad dpdown" },
        ["Start"] = new() { "Pad a", "Pad start" },
        ["Exit"] = new() { "Pad b", "Pad back" },
    };

    /// <summary>Plain names for the buttons, for menus and the companion.</summary>
    public static string ActName(Act a) => a switch
    {
        Act.Left => "Left flipper (left)",
        Act.Right => "Right flipper (right)",
        Act.PrevPage => "Left magna save (page up)",
        Act.NextPage => "Right magna save (page down)",
        Act.Start => "Start (play; hold: options)",
        _ => "Exit (back; hold: System menu)",
    };

    /// <summary>An input name for people: "Gamepad left bumper", "Controller button 3", "Left Shift".</summary>
    public static string Pretty(string name)
    {
        if (name.StartsWith("Joy ", StringComparison.OrdinalIgnoreCase))
            return "Controller " + name[4..].Replace("hat", "d-pad", StringComparison.OrdinalIgnoreCase);
        if (!name.StartsWith("Pad ", StringComparison.OrdinalIgnoreCase)) return name;
        var p = name[4..].ToLowerInvariant();
        return "Gamepad " + p switch
        {
            "a" => "A (bottom)", "b" => "B (right)", "x" => "X (left)", "y" => "Y (top)",
            "start" => "Start/Menu",
            "back" => "Back/View",
            "guide" => "Home",
            "leftshoulder" => "left bumper",
            "rightshoulder" => "right bumper",
            "lefttrigger+" => "left trigger",
            "righttrigger+" => "right trigger",
            "leftstick" => "left stick press",
            "rightstick" => "right stick press",
            "dpup" => "d-pad up", "dpdown" => "d-pad down", "dpleft" => "d-pad left", "dpright" => "d-pad right",
            "leftx-" => "left stick left", "leftx+" => "left stick right", "lefty-" => "left stick up", "lefty+" => "left stick down",
            "rightx-" => "right stick left", "rightx+" => "right stick right", "righty-" => "right stick up", "righty+" => "right stick down",
            _ => p,
        };
    }

    static bool Repeats(Act a) => a is Act.Left or Act.Right or Act.PrevPage or Act.NextPage;

    public void Key(SDL_Scancode sc, bool down, double now)
    {
        var name = SDL_GetScancodeName(sc);
        if (!string.IsNullOrEmpty(name)) Named(name, down, now);
    }

    /// <summary>An input by name went down or up.</summary>
    public void Named(string name, bool down, double now)
    {
        if (down)
        {
            if (!_held.Add(name)) return; // OS key repeat: we make our own
            if (Learner is { } learn) { Learner = null; LastInput = now; learn(name); return; }
        }
        else if (!_held.Remove(name)) return;
        if (!_map.TryGetValue(name, out var act)) return;
        int i = (int)act;
        if (down)
        {
            if (_down[i]) return; // another input of the same button is already down
            _down[i] = true; _downAt[i] = now; _holdFired[i] = false; _swallowed[i] = false;
            _nextRepeat[i] = now + 0.42;
            LastInput = now;
            Events.Add((act, Gesture.Press));
        }
        else
        {
            if (!_down[i]) return; // released after a Reset: ignore
            if (_held.Any(h => _map.TryGetValue(h, out var a) && a == act)) return; // still held by another input
            _down[i] = false;
            LastInput = now;
            if (!_holdFired[i] && !_swallowed[i]) Events.Add((act, Gesture.Tap));
        }
    }

    public void Update(double now)
    {
        for (int i = 0; i < _down.Length; i++)
        {
            if (!_down[i] || _swallowed[i]) continue;
            var act = (Act)i;
            if (Repeats(act))
            {
                if (now >= _nextRepeat[i])
                {
                    double held = now - _downAt[i];
                    _nextRepeat[i] = now + (held > 2.0 ? 0.045 : held > 1.0 ? 0.07 : 0.11); // speeds up while held
                    Events.Add((act, Gesture.Repeat));
                }
            }
            else if (!_holdFired[i] && now - _downAt[i] >= HoldSeconds)
            {
                _holdFired[i] = true;
                Events.Add((act, Gesture.Hold));
            }
        }
    }

    /// <summary>Buttons now down produce nothing more until released (e.g. the press that ended attract mode).</summary>
    public void Swallow()
    {
        for (int i = 0; i < _down.Length; i++) if (_down[i]) _swallowed[i] = true;
    }

    /// <summary>Forget all state (key releases may have been missed while our windows were hidden).</summary>
    public void Reset(double now)
    {
        Array.Clear(_down); Array.Clear(_holdFired); Array.Clear(_swallowed);
        _held.Clear();
        Events.Clear();
        LastInput = now;
    }

    public bool IsDown(Act a) => _down[(int)a];
}
