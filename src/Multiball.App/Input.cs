using SDL;
using static SDL.SDL3;

namespace Multiball.App;

/// <summary>Cabinet buttons. Defaults follow VPX's keys; desktop keys (arrows, Enter, Backspace) and gamepads work too.</summary>
enum Act
{
    Left, Right, PrevPage, NextPage, Start, Exit,
    /// <summary>Directions (d-pad, arrow keys): up and down move in the menus (vertical lists); on the wheel they page.</summary>
    Up, Down,
    /// <summary>Opens the System menu with a tap (a gamepad's Menu button).</summary>
    Menu,
}

/// <summary>Kinds of input, for hints: keys (keyboards and keyboard encoders), gamepads, other controllers, the mouse.</summary>
enum Device { Keys, Pad, Joy, Mouse }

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
    static readonly int Acts = Enum.GetValues<Act>().Length;
    readonly bool[] _down = new bool[Acts];
    readonly double[] _downAt = new double[Acts];
    readonly double[] _nextRepeat = new double[Acts];
    readonly bool[] _holdFired = new bool[Acts];
    readonly bool[] _swallowed = new bool[Acts];
    /// <summary>Inputs now down, by name (several inputs can make the same button).</summary>
    readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<(Act Act, Gesture Gesture)> Events = new();
    public double HoldSeconds { get; set; } = 0.8;
    public double LastInput { get; private set; }
    /// <summary>While set, the next input pressed goes here (by name) instead of being a button: learning a control.</summary>
    public Action<string>? Learner { get; set; }
    /// <summary>What was pressed last, for the on-screen hints.</summary>
    public Device LastDevice { get; private set; } = Device.Keys;
    /// <summary>Set when the device pressed last changes (the hints show again).</summary>
    public event Action? DeviceChanged;

    void Used(Device d)
    {
        if (d == LastDevice) return;
        LastDevice = d;
        DeviceChanged?.Invoke();
    }

    /// <summary>Counts as activity without being a button (the mouse moving in desktop mode): brings a faded wheel back.</summary>
    public void Touch(double now) => LastInput = now;

    /// <summary>A gesture from outside the button inputs (the mouse in desktop mode).</summary>
    public void Inject(Act act, Gesture g, double now)
    {
        Used(Device.Mouse);
        LastInput = now;
        Events.Add((act, g));
    }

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
        ["PrevPage"] = new() { "Left Ctrl", "PageUp" },
        ["NextPage"] = new() { "Right Ctrl", "PageDown" },
        ["Start"] = new() { "1", "Return" },
        ["Exit"] = new() { "Escape", "Backspace" },
        ["Up"] = new() { "Up" },
        ["Down"] = new() { "Down" },
    };

    /// <summary>Buttons that must keep at least one key or controller button (the cabinet is unusable without them).</summary>
    public static bool Required(Act a) => a is Act.Left or Act.Right or Act.Start or Act.Exit;

    /// <summary>
    /// Settings from before Up, Down and Menu existed (0.9.20 and older) had the arrow keys and d-pad on the page
    /// buttons: move them. True if anything changed.
    /// </summary>
    /// <remarks>Version 3 (0.9.63): the Take pictures key became the coin key (see Program; nothing to do here). Version 4 (0.9.65):
    /// the gamepad's triggers are flippers too, as in Pinball FX, and its Start button is Start (it was Menu).</remarks>
    public const int ControlsVersion = 4;

    public static bool Migrate(Dictionary<string, List<string>> keys, Dictionary<string, List<string>> pad, int from)
    {
        if (from >= ControlsVersion) return false;
        // Always true below: even with nothing to move, the version is recorded.
        static void Move(Dictionary<string, List<string>> set, string fromAct, string name, string to, bool onlyNew)
        {
            if (onlyNew && set.ContainsKey(to)) return;
            if (!set.TryGetValue(fromAct, out var list) || list.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) == 0)
            {
                if (onlyNew && !set.ContainsKey(to)) set[to] = new();
                return;
            }
            (set.TryGetValue(to, out var dest) ? dest : set[to] = new()).Add(name);
        }
        Move(keys, "PrevPage", "Up", "Up", onlyNew: true);
        Move(keys, "NextPage", "Down", "Down", onlyNew: true);
        Move(pad, "PrevPage", "Pad dpup", "Up", onlyNew: true);
        Move(pad, "NextPage", "Pad dpdown", "Down", onlyNew: true);
        if (from < 2)
        {
            Move(pad, "Left", "Pad leftshoulder", "PrevPage", onlyNew: false);
            Move(pad, "Right", "Pad rightshoulder", "NextPage", onlyNew: false);
        }
        Move(pad, "Menu", "Pad start", "Start", onlyNew: false);
        foreach (var (flipper, trigger) in new[] { ("Left", "Pad lefttrigger+"), ("Right", "Pad righttrigger+") })
        {
            if (!pad.Values.Any(l => l.Contains(trigger, StringComparer.OrdinalIgnoreCase)))
                (pad.TryGetValue(flipper, out var list) ? list : pad[flipper] = new()).Add(trigger);
        }
        return true;
    }

    /// <summary>
    /// Gamepads (Xbox, PlayStation, Switch, and cabinet boards that present as one), named as on a cabinet: triggers are
    /// the flippers (as in Pinball FX), bumpers the magna saves, Start is Start and Back (View) is Exit. On a
    /// cabinet board a "stick" may be the nudge sensor: sticks are only used when added by hand.
    /// </summary>
    public static Dictionary<string, List<string>> DefaultPadBindings() => new()
    {
        ["Left"] = new() { "Pad dpleft", "Pad lefttrigger+" },
        ["Right"] = new() { "Pad dpright", "Pad righttrigger+" },
        ["PrevPage"] = new() { "Pad leftshoulder" },
        ["NextPage"] = new() { "Pad rightshoulder" },
        ["Start"] = new() { "Pad a", "Pad start" },
        ["Exit"] = new() { "Pad b", "Pad back" },
        ["Up"] = new() { "Pad dpup" },
        ["Down"] = new() { "Pad dpdown" },
        ["Menu"] = new(),
    };

    /// <summary>
    /// The controller inputs that close a game when held: those set for Exit, and View or Home when set for Menu. B, an
    /// original Exit button, is left to the game (many use it) unless it is the only one. Never another button's.
    /// </summary>
    public static List<string> PadExit(Dictionary<string, List<string>> pad)
    {
        static bool Is(string n, string name) => n.Equals(name, StringComparison.OrdinalIgnoreCase);
        var exit = pad.GetValueOrDefault("Exit") ?? new();
        var closes = exit.Where(n => !Is(n, "Pad b"))
            .Concat((pad.GetValueOrDefault("Menu") ?? new()).Where(n => Is(n, "Pad back") || Is(n, "Pad guide")))
            .OrderBy(n => Is(n, "Pad back")).ToList(); // a button the user added is the one to name
        return closes.Count > 0 ? closes : exit.ToList();
    }

    /// <summary>
    /// Whether a controller input can take pictures (held during a game): not one of the buttons games use all the time
    /// or hold, nor one that closes the game.
    /// </summary>
    public static bool CanTakePictures(Dictionary<string, List<string>> pad, string name) =>
        !PadExit(pad).Concat(new[] { "Left", "Right", "PrevPage", "NextPage", "Start", "Exit" }.SelectMany(a => pad.GetValueOrDefault(a) ?? new()))
            .Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Plain names for the buttons, for menus and the companion.</summary>
    public static string ActName(Act a) => a switch
    {
        Act.Left => "Left flipper (left)",
        Act.Right => "Right flipper (right)",
        Act.PrevPage => "Left magna save (page up)",
        Act.NextPage => "Right magna save (page down)",
        Act.Start => "Start (play; hold: options)",
        Act.Exit => "Exit (back; hold: System menu)",
        Act.Up => "Up (menus: up; wheel: page up)",
        Act.Down => "Down (menus: down; wheel: page down)",
        _ => "Menu (System menu)",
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
            // By position, as SDL reads them: Xbox letters, PlayStation symbols.
            "a" => "A / Cross (bottom)", "b" => "B / Circle (right)", "x" => "X / Square (left)", "y" => "Y / Triangle (top)",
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

    static bool Repeats(Act a) => a is Act.Left or Act.Right or Act.PrevPage or Act.NextPage or Act.Up or Act.Down;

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
            Used(name.StartsWith("Pad ", StringComparison.OrdinalIgnoreCase) ? Device.Pad
                : name.StartsWith("Joy ", StringComparison.OrdinalIgnoreCase) ? Device.Joy : Device.Keys);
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
