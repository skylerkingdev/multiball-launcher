namespace Multiball.App;

// The button hints under the wheel and the menus, in the words of what was pressed last: the cabinet's buttons
// (keyboard encoders and other controllers), the keyboard's keys in desktop mode, the gamepad's own labels
// ("A" or "Cross", "LB" or "L1"), or the mouse.
static partial class Program
{
    /// <summary>A button's name in the hints for the device used last.</summary>
    static string HintName(Act a)
    {
        var device = _input.LastDevice;
        if (device == Device.Pad)
        {
            var first = (_settings.Pad.GetValueOrDefault(a.ToString()) ?? new()).FirstOrDefault(n => n.StartsWith("Pad ", StringComparison.OrdinalIgnoreCase));
            if (first != null && Controllers.Label(first) is { } label) return label;
        }
        if (device == Device.Keys && _settings.Desktop)
        {
            var keys = _settings.Keys.GetValueOrDefault(a.ToString()) ?? new();
            var key = keys.FirstOrDefault(k => k is "Return" or "Escape" or "Backspace" or "Left" or "Right" or "Up" or "Down" or "PageUp" or "PageDown")
                      ?? keys.FirstOrDefault();
            if (key != null) return key switch { "Return" => "Enter", "Escape" => "Esc", _ => key };
        }
        return a switch
        {
            Act.Left or Act.Right => "Flippers",
            Act.PrevPage or Act.NextPage => "Magna saves",
            Act.Start => "Start",
            Act.Exit => "Exit",
            Act.Up or Act.Down => "Up/down",
            _ => "Menu",
        };
    }

    /// <summary>How to move along the wheel (left/right) or through a menu (up/down) with the device used last.</summary>
    static string MoveHint(bool menu) => _input.LastDevice switch
    {
        Device.Pad when _settings.Desktop => "D-pad",
        Device.Mouse => "Scroll",
        Device.Keys when _settings.Desktop => menu ? "Arrows" : "Left/right",
        _ => "Flippers",
    };

    static string WheelHints()
    {
        if (_input.LastDevice == Device.Mouse)
            return "Click the middle one: play   ·   hold: options   ·   click another or scroll: move   ·   right-click: playlists   ·   " + SystemHint();
        string start = HintName(Act.Start), exit = HintName(Act.Exit);
        return $"{start}: play   ·   hold {start}: options   ·   {exit}: playlists   ·   {SystemHint()}";
    }

    /// <summary>
    /// How the System menu opens with the device used last. It opens the same way from the wheel and from the lists
    /// (what to play, the playlists), so both hint lines end with it.
    /// </summary>
    static string SystemHint() => _input.LastDevice switch
    {
        Device.Mouse => "hold right-click: system",
        Device.Pad when Bindings(Act.Menu).Count > 0 => $"{HintName(Act.Menu)}: system",
        _ => $"hold {HintName(Act.Exit)}: system",
    };

    static string MenuHints(bool top)
    {
        if (_input.LastDevice == Device.Mouse)
            return (top ? "Click one: open   ·   scroll: move   ·   right-click: back to the games" : "Click one: open   ·   scroll: move   ·   right-click: up")
                + $"   ·   {SystemHint()}";
        string move = MoveHint(menu: true), start = HintName(Act.Start), exit = HintName(Act.Exit);
        return (top ? $"{move}: move   ·   {start}: open   ·   {exit}: back to the games"
                    : $"{move}: move   ·   {HintName(Act.PrevPage)}: other kind   ·   {start}: open   ·   {exit}: up")
            + $"   ·   {SystemHint()}";
    }
}
