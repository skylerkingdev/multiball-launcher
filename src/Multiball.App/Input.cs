using SDL;
using static SDL.SDL3;

namespace Multiball.App;

/// <summary>Cabinet buttons. Defaults follow VPX's keys; desktop keys (arrows, Enter, Backspace) work too.</summary>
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

sealed class Input
{
    readonly Dictionary<SDL_Scancode, Act> _map = new();
    readonly bool[] _down = new bool[6];
    readonly double[] _downAt = new double[6];
    readonly double[] _nextRepeat = new double[6];
    readonly bool[] _holdFired = new bool[6];
    readonly bool[] _swallowed = new bool[6];
    public readonly List<(Act Act, Gesture Gesture)> Events = new();
    public double HoldSeconds { get; set; } = 0.8;
    public double LastInput { get; private set; }

    public Input(Dictionary<string, List<string>> bindings)
    {
        foreach (var (actName, keys) in bindings)
        {
            if (!Enum.TryParse<Act>(actName, true, out var act)) { Multiball.Core.Log.Warn($"unknown action in key settings: {actName}"); continue; }
            foreach (var k in keys)
            {
                var sc = SDL_GetScancodeFromName(k);
                if (sc == SDL_Scancode.SDL_SCANCODE_UNKNOWN) Multiball.Core.Log.Warn($"unknown key name in key settings: {k}");
                else _map[sc] = act;
            }
        }
    }

    public static Dictionary<string, List<string>> DefaultBindings() => new()
    {
        ["Left"] = new() { "Left Shift", "Left" },
        ["Right"] = new() { "Right Shift", "Right" },
        ["PrevPage"] = new() { "Left Ctrl", "Up", "PageUp" },
        ["NextPage"] = new() { "Right Ctrl", "Down", "PageDown" },
        ["Start"] = new() { "1", "Return" },
        ["Exit"] = new() { "Escape", "Backspace" },
    };

    static bool Repeats(Act a) => a is Act.Left or Act.Right or Act.PrevPage or Act.NextPage;

    public void Key(SDL_Scancode sc, bool down, double now)
    {
        if (!_map.TryGetValue(sc, out var act)) return;
        int i = (int)act;
        if (down)
        {
            if (_down[i]) return; // OS key repeat: we make our own
            _down[i] = true; _downAt[i] = now; _holdFired[i] = false; _swallowed[i] = false;
            _nextRepeat[i] = now + 0.42;
            LastInput = now;
            Events.Add((act, Gesture.Press));
        }
        else
        {
            if (!_down[i]) return; // released after a Reset: ignore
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
        Events.Clear();
        LastInput = now;
    }

    public bool IsDown(Act a) => _down[(int)a];
}
