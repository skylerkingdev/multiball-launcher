using Multiball.Core;

namespace Multiball.App;

// System → Settings → Controls → Buttons: which keys and controller buttons make each cabinet button. A button is learned by pressing it,
// which adds it (it never takes away the keys that already work, so the cabinet cannot be locked out).
static partial class Program
{
    static double _learnUntil;
    static Act? _learning;
    const double LearnSeconds = 10;

    /// <summary>System → Settings → Controls: the buttons (one level down), and how games are closed.</summary>
    static Menu ControlsMenu()
    {
        var m = new Menu("Controls", new List<MenuItem>
        {
            new("Buttons (keys and gamepad)", () => _menus.Add(ButtonsMenu())),
            new(() => $"Exit closes games:  {(_settings.ExitTapClosesGames ? "tap" : $"hold {ExitHoldSeconds:0} s")}",
                () => SetExitTap(!_settings.ExitTapClosesGames)),
            new(() => $"Gamepad closes games (hold {PadExitName()}):  {(_settings.PadExitInGames ? "on" : "off")}",
                () => SetPadExitInGames(!_settings.PadExitInGames)),
            new("Back", null),
        });
        m.LiveLines = () =>
        {
            var pads = Controllers.Connected();
            return new[] { pads.Count == 0 ? "No game controller connected" : $"Connected: {string.Join(", ", pads)}" };
        };
        return m;
    }

    static Menu ButtonsMenu()
    {
        var items = Enum.GetValues<Act>().Select(a => new MenuItem(() => $"{Input.ActName(a)}:  {BindingSummary(a)}", () => StartLearning(a))).ToList();
        items.Add(new MenuItem("Back to the original controls", () => _menus.Add(Menu.Confirm(
            "Go back to the original keys and gamepad buttons? Buttons you added are forgotten.", "Yes, go back", () =>
            {
                ResetControls();
                _menus.RemoveAt(_menus.Count - 1);
                Toast("Controls are back to the original ones", error: false);
            }))));
        items.Add(new MenuItem("Back", null));
        var m = new Menu("Buttons", items);
        m.Lines.Add("Choose a button, then press the key or controller button to add to it.");
        return m;
    }

    static string BindingSummary(Act a)
    {
        var names = Bindings(a);
        return names.Count == 0 ? "nothing" : string.Join(", ", names.Take(4).Select(Input.Pretty)) + (names.Count > 4 ? $" +{names.Count - 4}" : "");
    }

    /// <summary>The inputs that make a button: keys first, then controller buttons.</summary>
    public static List<string> Bindings(Act a) =>
        (_settings.Keys.GetValueOrDefault(a.ToString()) ?? new()).Concat(_settings.Pad.GetValueOrDefault(a.ToString()) ?? new()).ToList();

    static void StartLearning(Act a)
    {
        _learning = a;
        _learnUntil = Now + LearnSeconds;
        var m = new Menu($"Press a button for {Input.ActName(a)}", Array.Empty<MenuItem>());
        m.LiveLines = () => new[]
        {
            "Press the key or controller button to add.",
            $"Waiting {Math.Max(0, Math.Ceiling(_learnUntil - Now)):0} s (nothing changes if you wait)",
        };
        _menus.Add(m);
        _input.Learner = name =>
        {
            CloseLearning();
            var msg = AddBinding(a, name);
            Toast(msg ?? $"{Input.Pretty(name)} is now {Input.ActName(a)}", error: msg != null);
        };
        Changed("controls");
    }

    /// <summary>Called every frame: learning gives up after a while.</summary>
    static void TickLearning()
    {
        if (_learning == null || Now < _learnUntil) return;
        _input.Learner = null;
        CloseLearning();
        Toast("No button pressed: nothing changed", error: false);
    }

    static void CloseLearning()
    {
        if (_learning != null && _menus.Count > 0 && _menus[^1].Items.Count == 0) _menus.RemoveAt(_menus.Count - 1);
        _learning = null;
        Changed("controls");
    }

    /// <summary>Learning from the companion: the cabinet waits for the button (its menu shows it).</summary>
    public static string? LearnFromCompanion(string act)
    {
        if (!Enum.TryParse<Act>(act, true, out var a)) return "No such button.";
        if (_launcher.State != Multiball.Launch.LaunchState.Idle || _hidden) return "A game is running: try again on the wheel.";
        if (_batch != null) return "A picture run is going: try again after it.";
        _input.Learner = null;
        if (_learning != null) CloseLearning();
        if (_view == View.Attract) LeaveAttract();
        StartLearning(a);
        return null;
    }

    public static Multiball.Web.ControlsDto ControlsDto() => new(
        Enum.GetValues<Act>().Select(a => new Multiball.Web.ControlDto(a.ToString(), Input.ActName(a),
            Bindings(a).Select(n => new Multiball.Web.InputDto(n, Input.Pretty(n))).ToList())).ToList(),
        Controllers.Connected(), _learning?.ToString(), _settings.PadExitInGames, PadExitName(), _settings.ExitTapClosesGames);

    /// <summary>
    /// How Exit closes a running game: held for ExitHoldSeconds (the default: a tap is the game's own, Esc in VPX
    /// opens its menu) or tapped.
    /// </summary>
    public static string? SetExitTap(bool tap)
    {
        if (_settings.ExitTapClosesGames == tap) return null;
        _settings.ExitTapClosesGames = tap;
        SaveControls(tap ? "a tap of Exit closes games" : "holding Exit closes games (a tap is the game's)");
        return null;
    }

    /// <summary>
    /// Gamepads read during games (holding View/Back closes the game) or not. Applies at once, a running game
    /// included: on, the controllers open now; off, they are shut down if a game has the screen.
    /// </summary>
    public static string? SetPadExitInGames(bool on)
    {
        if (_settings.PadExitInGames == on) return null;
        _settings.PadExitInGames = on;
        Controllers.Stop();
        if (on || !_hidden) Controllers.Start(on);
        SaveControls(on ? "gamepads can close games (read while games run)" : "gamepads are not read while games run");
        return null;
    }

    /// <summary>Adds an input to a button (and takes it from any other button). Null, or why not.</summary>
    public static string? AddBinding(Act a, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "No button.";
        if (Bindings(a).Contains(name, StringComparer.OrdinalIgnoreCase)) return $"{Input.Pretty(name)} already is {Input.ActName(a)}";
        foreach (var other in Enum.GetValues<Act>().Where(x => x != a))
            if (Bindings(other).Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                if (Bindings(other).Count == 1 && Input.Required(other)) return $"{Input.Pretty(name)} is the only button for {Input.ActName(other)}: add another one to that first";
                Remove(other, name);
            }
        var set = Input.IsPadName(name) ? _settings.Pad : _settings.Keys;
        (set.TryGetValue(a.ToString(), out var list) ? list : set[a.ToString()] = new()).Add(name);
        SaveControls($"{name} added to {a}");
        return null;
    }

    /// <summary>Removes an input from a button; a button keeps at least one.</summary>
    public static string? RemoveBinding(Act a, string name)
    {
        if (!Bindings(a).Contains(name, StringComparer.OrdinalIgnoreCase)) return "That button has no such input.";
        if (Bindings(a).Count == 1 && Input.Required(a)) return $"{Input.ActName(a)} needs at least one key or button.";
        Remove(a, name);
        SaveControls($"{name} removed from {a}");
        return null;
    }

    static void Remove(Act a, string name)
    {
        foreach (var set in new[] { _settings.Keys, _settings.Pad })
            if (set.TryGetValue(a.ToString(), out var list)) list.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public static void ResetControls()
    {
        _settings.Keys = Input.DefaultBindings();
        _settings.Pad = Input.DefaultPadBindings();
        _settings.ControlsVersion = Input.ControlsVersion;
        SaveControls("back to the original controls");
    }

    static void SaveControls(string what)
    {
        _input.SetBindings(_settings.Keys, _settings.Pad);
        AppSettingsStore.Save(_folder, _settings);
        Log.Info($"controls: {what}");
        Changed("controls");
    }
}
