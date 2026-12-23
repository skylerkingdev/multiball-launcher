using Multiball.Core;
using Multiball.Platform;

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
        var items = Enum.GetValues<Act>().Select(a => new MenuItem(Input.ActName(a), () => StartLearning(a)) { Detail = () => BindingSummary(a) }).ToList();
        items.Add(new MenuItem("Take pictures (hold 3 seconds in a game)", StartLearningCaptureKey) { Detail = CaptureName });
        items.Add(new MenuItem("Back to the original controls", () => _menus.Add(Menu.Confirm(
            "Go back to the original keys and gamepad buttons? Buttons you added are forgotten.", "Yes, go back", () =>
            {
                ResetControls();
                _menus.RemoveAt(_menus.Count - 1);
                Toast("Controls are back to the original ones", error: false);
            }))));
        items.Add(new MenuItem("Back", null));
        var m = new Menu("Buttons", items);
        m.Lines.Add("Choose a button, then press the key or button to add.");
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

    // ------------------------------------------------------------------ the Take pictures button

    // A key is read during games from Windows' own key state, so it is learned the same way: by watching for a key going
    // down. That also catches keys the wheel never sees as key events (media keys). Esc cancels. A controller button is
    // learned from its event, like the other buttons.
    static bool _learningCapture;
    static string? _capturePadPressed;

    static string CaptureName() => _settings.CapturePad is { } pad ? Input.Pretty(pad) : KeyNames.Name(_settings.CaptureVirtualKey);
    static HashSet<int> _downAtLearnStart = new();

    static void StartLearningCaptureKey()
    {
        _learningCapture = true;
        _capturePadPressed = null;
        _learnUntil = Now + LearnSeconds;
        _downAtLearnStart = Enumerable.Range(1, 254).Where(_platform.IsKeyDown).ToHashSet();
        var m = new Menu("Press the Take pictures button", Array.Empty<MenuItem>());
        m.LiveLines = () => new[]
        {
            "Press the key or controller button to hold for 3 seconds during a game.",
            "It replaces the one set now. The coin button works well.",
            "Not Start: holding it restarts many games. Esc cancels.",
            $"Waiting {Math.Max(0, Math.Ceiling(_learnUntil - Now)):0} s (nothing changes if you wait)",
        };
        _menus.Add(m);
        _input.Learner = LearnCapturePad; // the press is this button's, not a wheel button's
        Changed("controls");
    }

    static void LearnCapturePad(string name) { if (Input.IsPadName(name)) _capturePadPressed = name; }

    static void TickCaptureLearning()
    {
        if (!_learningCapture) return;
        _downAtLearnStart.RemoveWhere(vk => !_platform.IsKeyDown(vk));
        int pressed = Enumerable.Range(1, 254).FirstOrDefault(vk => !_downAtLearnStart.Contains(vk) && _platform.IsKeyDown(vk) && vk is not (>= 0x01 and <= 0x07));
        if (pressed == 0 && _capturePadPressed == null && Now < _learnUntil)
        {
            _input.Learner ??= LearnCapturePad;
            return;
        }
        _learningCapture = false;
        _input.Learner = null;
        if (_menus.Count > 0 && _menus[^1].Items.Count == 0) _menus.RemoveAt(_menus.Count - 1);
        if (_capturePadPressed == null && pressed is 0 or 0x1B) Toast("Nothing changed", error: false);
        else if ((_capturePadPressed is { } pad ? SetCapturePad(pad) : SetCaptureKey(pressed)) is { } why) Toast(why, error: true);
        else Toast($"Holding {CaptureName()} for 3 s in a game now takes the table's pictures", error: false);
        Changed("controls");
    }

    /// <summary>Sets the Take pictures key (a Windows virtual-key code). Null, or why not.</summary>
    public static string? SetCaptureKey(int vk)
    {
        if (!KeyNames.Usable(vk)) return $"{KeyNames.Name(vk)} can't take pictures: games use it all the time";
        _settings.CaptureVirtualKey = vk;
        _settings.CapturePad = null;
        SaveControls($"take pictures key: {KeyNames.Name(vk)}");
        return null;
    }

    /// <summary>Sets a controller button to take pictures, in place of the key. Null, or why not.</summary>
    static string? SetCapturePad(string name)
    {
        if (!Input.CanTakePictures(_settings.Pad, name)) return $"{Input.Pretty(name)} can't take pictures: it is a flipper, magna save, Start or Exit";
        _settings.CapturePad = name;
        Controllers.Start(PadsInGames);
        SaveControls($"take pictures button: {name}");
        return null;
    }

    /// <summary>Called every frame: learning gives up after a while.</summary>
    static void TickLearning()
    {
        TickCaptureLearning();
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
        bool capture = act.Equals("Capture", StringComparison.OrdinalIgnoreCase);
        if (!capture && !Enum.TryParse<Act>(act, true, out _)) return "No such button.";
        if (_launcher.State != Multiball.Launch.LaunchState.Idle || _hidden) return "A game is running: try again on the wheel.";
        if (_batch != null) return "A picture run is going: try again after it.";
        _input.Learner = null;
        if (_learning != null) CloseLearning();
        if (_learningCapture) { _learningCapture = false; if (_menus.Count > 0 && _menus[^1].Items.Count == 0) _menus.RemoveAt(_menus.Count - 1); }
        if (_view == View.Attract) LeaveAttract();
        if (capture) StartLearningCaptureKey();
        else StartLearning(Enum.Parse<Act>(act, true));
        return null;
    }

    public static Multiball.Web.ControlsDto ControlsDto() => new(
        Enum.GetValues<Act>().Select(a => new Multiball.Web.ControlDto(a.ToString(), Input.ActName(a),
            Bindings(a).Select(n => new Multiball.Web.InputDto(n, Input.Pretty(n))).ToList())).ToList(),
        Controllers.Connected(), _learningCapture ? "Capture" : _learning?.ToString(), _settings.PadExitInGames, PadExitName(), _settings.ExitTapClosesGames,
        CaptureName());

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
    /// Gamepads read during games (holding their Exit closes the game) or not. Applies at once, a running game
    /// included: on, the controllers open now; off, they are shut down if a game has the screen.
    /// </summary>
    public static string? SetPadExitInGames(bool on)
    {
        if (_settings.PadExitInGames == on) return null;
        _settings.PadExitInGames = on;
        Controllers.Stop();
        if (PadsInGames || !_hidden) Controllers.Start(PadsInGames);
        SaveControls(on ? "gamepads can close games (read while games run)" : "gamepads do not close games");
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
        if (name.Equals(_settings.CapturePad, StringComparison.OrdinalIgnoreCase)) _settings.CapturePad = null; // taken from Take pictures too: back to its key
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
        _settings.CaptureVirtualKey = new AppSettings().CaptureVirtualKey;
        _settings.CapturePad = null;
        SaveControls("back to the original controls");
    }

    /// <summary>
    /// The keys that close a game (read from Windows while it runs): Esc, and keys added to Exit in Controls (an
    /// encoder's button). The other original Exit key, Backspace, is for the wheel only: games may use it.
    /// </summary>
    static int[] ExitKeys()
    {
        var originals = Input.DefaultBindings()["Exit"];
        return (_settings.Keys.GetValueOrDefault("Exit") ?? new())
            .Where(n => !originals.Contains(n, StringComparer.OrdinalIgnoreCase))
            .Select(KeyNames.FromSdlName).Where(vk => vk != 0)
            .Prepend(_settings.ExitVirtualKey).Where(vk => vk != 0).Distinct().ToArray();
    }

    static int[]? _exitKeys;

    static bool ExitKeyDown() => (_exitKeys ??= ExitKeys()).Any(_platform.IsKeyDown);

    static void SaveControls(string what)
    {
        _exitKeys = null; // worked out again from the new controls
        _input.SetBindings(_settings.Keys, _settings.Pad);
        AppSettingsStore.Save(_folder, _settings);
        Log.Info($"controls: {what}");
        Changed("controls");
    }
}
