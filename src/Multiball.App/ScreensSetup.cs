using Multiball.Core;
using Multiball.Platform;

namespace Multiball.App;

// System → Settings → Screens (and the companion's Screens card): which monitor is the playfield, the backglass and the
// score display, how the wheel is turned on the playfield, a big label on each screen to tell them apart, and a fresh guess.
// A screen change restarts Multiball Launcher (its windows are made at the start); turning the wheel applies at once.
static partial class Program
{
    static readonly Role[] Roles = { Role.Playfield, Role.Backglass, Role.ScoreDisplay };
    static double _identifyUntil;
    const double IdentifySeconds = 8;

    static string RoleName(Role r) => r.Text();

    static Menu SettingsMenu()
    {
        var items = new List<MenuItem>
        {
            new(_settings.Desktop ? "Screens (cabinet mode only)" : "Screens", () => _menus.Add(ScreensMenu()), !_settings.Desktop),
            new("Controls", () => _menus.Add(ControlsMenu())),
        };
        // Only when the firewall is in the way: Windows asks for permission (a keyboard or mouse answers it).
        if (_companion != null && Environment.ProcessPath is { } exe && Firewall.Check(exe) is Firewall.State.Blocked or Firewall.State.NoRule)
            items.Add(new("Let phones connect (Windows asks for permission)", () => { _menus.Clear(); AllowThroughFirewall(exe); }));
        items.Add(new("Back", null));
        return new Menu("Settings", items);
    }

    static bool _firewallAsking;

    /// <summary>Asks Windows (UAC) to let the companion through the firewall, off the main thread: the prompt waits for a person.</summary>
    public static string? AllowThroughFirewall(string exe)
    {
        if (_firewallAsking) return "Windows is already asking for permission.";
        _firewallAsking = true;
        Log.Info("firewall: asking Windows to let the companion take connections");
        Task.Run(() =>
        {
            var error = Firewall.Allow(exe);
            _main.Run(() =>
            {
                _firewallAsking = false;
                Log.Info($"firewall: {error ?? "phones can connect now"}");
                Toast(error ?? "Phones and other computers can connect now", error: error != null);
                RunHealth();
                _problemCount = UnseenProblems();
            });
        });
        return null;
    }

    static Menu ScreensMenu()
    {
        var items = Roles.Select(r => new MenuItem(() => $"{RoleName(r)}:  {AssignedText(r)}", () => _menus.Add(ChooseScreenMenu(r)))).ToList();
        items.Add(new(() => $"Turn the wheel:  {_settings.PlayfieldRotation}°", () => SetRotation((_settings.PlayfieldRotation + 90) % 360)));
        items.Add(new("Show which screen is which", () => Identify()));
        items.Add(new(() => $"Put back resolution and refresh rate:  {(_settings.RestoreScreens ? "on" : "off")}", () => SetRestoreScreens(!_settings.RestoreScreens)));
        items.Add(new("Remember the screens' settings as they are now", () => Toast(RememberScreenSettings() ?? "Remembered: these resolutions and refresh rates are kept from now on", error: false)));
        items.Add(new("Find the screens again", () => _menus.Add(Menu.Confirm(
            "Forget the screens and guess again? The biggest screen becomes the playfield, then the backglass, then the score display. Multiball Launcher restarts.",
            "Yes, find them again", () => Toast(FindScreensAgain() ?? "", error: true)))));
        items.Add(new("Back", null));
        var m = new Menu("Screens", items);
        m.LiveLines = () => new[]
        {
            $"{Displays.Current().Count} screens connected. Each screen keeps its role even if Windows renumbers them.",
            "The score display is the DMD screen on many cabinets.",
            "Turn the wheel until it reads upright on the playfield.",
        };
        return m;
    }

    static Menu ChooseScreenMenu(Role role)
    {
        var items = Displays.Current().Select(d => new MenuItem(DisplayText(d, role), () =>
        {
            if (SetScreen(role, d.DevicePath) is { } why) Toast(why, error: true);
        })).ToList();
        if (role != Role.Playfield) items.Add(new("None", () => { if (SetScreen(role, null) is { } why) Toast(why, error: true); }));
        items.Add(new("Back", null));
        var m = new Menu($"Which screen is the {RoleName(role).ToLowerInvariant()}?", items);
        m.Lines.Add("Choosing a screen that has another role swaps the two. Multiball Launcher restarts.");
        return m;
    }

    static string DisplayText(DisplayInfo d, Role choosingFor)
    {
        var holder = HolderOf(d);
        return $"{d.FriendlyName}  {d.Width}x{d.Height}{(holder is { } h ? (h == choosingFor ? "  (now)" : $"  (now the {RoleName(h).ToLowerInvariant()})") : "")}";
    }

    /// <summary>The role a connected monitor has, if any.</summary>
    static Role? HolderOf(DisplayInfo d) =>
        Roles.Where(r => Recorded(r) is { } rec && Same(rec, d)).Select(r => (Role?)r).FirstOrDefault();

    static ScreenRecord? Recorded(Role r) =>
        _settings.Screens.FirstOrDefault(s => s.Role.Equals(r.ToString(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The same monitor: by device path, else by its EDID when only one connected monitor has it.</summary>
    static bool Same(ScreenRecord rec, DisplayInfo d) =>
        d.DevicePath.Equals(rec.DevicePath, StringComparison.OrdinalIgnoreCase)
        || (d.Edid == rec.Edid && Displays.Current().Count(x => x.Edid == rec.Edid) == 1);

    static string AssignedText(Role r)
    {
        if (Recorded(r) is not { } rec) return "none";
        var cur = Displays.Current().FirstOrDefault(d => Same(rec, d));
        return cur == null ? $"{rec.Name} (not connected)" : $"{cur.FriendlyName}  {cur.Width}x{cur.Height}";
    }

    static ScreenRecord Record(Role role, DisplayInfo d) => new()
    {
        Role = role.ToString(), Name = d.FriendlyName, DevicePath = d.DevicePath, Edid = d.Edid,
        X = d.X, Y = d.Y, Width = d.Width, Height = d.Height, RefreshHz = d.RefreshHz, Rotation = d.Rotation,
    };

    static string? ScreensBusy() =>
        _settings.Desktop ? "Screens are set in cabinet mode."
        : _launcher.State != Multiball.Launch.LaunchState.Idle || _hidden ? "A game is running: try again on the wheel."
        : _batch != null ? "A picture run is going: try again after it."
        : null;

    /// <summary>Gives a role a monitor (by device path), or none; a monitor that had another role swaps with it. Null, or why not.</summary>
    public static string? SetScreen(Role role, string? devicePath)
    {
        if (ScreensBusy() is { } busy) return busy;
        var current = Displays.Current();
        var d = devicePath == null ? null : current.FirstOrDefault(x => x.DevicePath.Equals(devicePath, StringComparison.OrdinalIgnoreCase));
        if (devicePath != null && d == null) return "That screen is not connected.";
        if (d == null && role == Role.Playfield) return "The playfield needs a screen.";
        var mine = Recorded(role);
        if (mine == null && d == null) return null; // already none
        if (d != null && HolderOf(d) == role) return null; // already so
        if (d != null && HolderOf(d) is { } other && Recorded(other) is { } theirs)
        {
            // Swap: the other role takes this role's monitor (if it is connected), or goes without.
            var mineNow = mine == null ? null : current.FirstOrDefault(x => Same(mine, x));
            if (other == Role.Playfield && mineNow == null) return "That screen is the playfield. Give the playfield another screen first.";
            _settings.Screens.Remove(theirs);
            if (mineNow != null) _settings.Screens.Add(Record(other, mineNow));
        }
        if (mine != null) _settings.Screens.Remove(mine);
        if (d != null) _settings.Screens.Add(Record(role, d));
        AppSettingsStore.Save(_folder, _settings);
        Log.Info($"screens: {role.Text()} is now {(d == null ? "none" : d.ToString())}");
        RestartForScreens();
        return null;
    }

    public static string? FindScreensAgain()
    {
        if (ScreensBusy() is { } busy) return busy;
        _settings.Screens.Clear(); // recorded again at the start, by size
        _settings.PlayfieldRotation = new AppSettings().PlayfieldRotation;
        _settings.PlayfieldRotationChosen = false;
        AppSettingsStore.Save(_folder, _settings);
        Log.Info("screens: forgotten, found again at the restart");
        RestartForScreens();
        return null;
    }

    static void RestartForScreens()
    {
        Changed("screens");
        Toast("Screens changed: restarting", error: false);
        RestartSelf("screens changed");
    }

    /// <summary>
    /// On (the default): a screen whose resolution, refresh rate, position or rotation Windows or a game changed is put
    /// back as recorded. Off: left as it is (for someone who changes them on purpose).
    /// </summary>
    public static string? SetRestoreScreens(bool on)
    {
        if (_settings.RestoreScreens == on) return null;
        _settings.RestoreScreens = on;
        AppSettingsStore.Save(_folder, _settings);
        Log.Info($"screens: {(on ? "put back when changed" : "left as they are")}");
        Changed("screens");
        return null;
    }

    /// <summary>Records each screen's current resolution, refresh rate, position and rotation as the ones to keep.</summary>
    public static string? RememberScreenSettings()
    {
        if (ScreensBusy() is { } busy) return busy;
        var current = Displays.Current();
        int n = 0;
        foreach (var rec in _settings.Screens.ToList())
            if (current.FirstOrDefault(d => Same(rec, d)) is { } d && Enum.TryParse<Role>(rec.Role, true, out var role))
            {
                _settings.Screens.Remove(rec);
                _settings.Screens.Add(Record(role, d));
                n++;
            }
        AppSettingsStore.Save(_folder, _settings);
        Log.Info($"screens: current settings of {n} screens recorded");
        Changed("screens");
        return null;
    }

    /// <summary>How the wheel is turned on the playfield (0, 90, 180 or 270 degrees); applies at once.</summary>
    public static string? SetRotation(int degrees)
    {
        if (degrees is not (0 or 90 or 180 or 270)) return "Turn by 0, 90, 180 or 270 degrees.";
        if (_settings.Desktop) return "Screens are set in cabinet mode.";
        _settings.PlayfieldRotation = degrees;
        _settings.PlayfieldRotationChosen = true;
        AppSettingsStore.Save(_folder, _settings);
        foreach (var s in _screens.Where(PlayfieldWithRenderer))
        {
            s.Rotation = degrees;
            ImageLoader.DropAll(s);
            s.UpdateSize();
        }
        Log.Info($"screens: wheel turned {degrees}°");
        Changed("screens");
        return null;
    }

    static unsafe bool PlayfieldWithRenderer(Screen s) => s.Role == Role.Playfield && s.Renderer != null;

    /// <summary>Puts a big label on each screen for a few seconds.</summary>
    public static string? Identify()
    {
        if (_settings.Desktop) return "Screens are set in cabinet mode.";
        if (_hidden) return "A game is running: try again on the wheel.";
        if (_view == View.Attract) LeaveAttract();
        _identifyUntil = Now + IdentifySeconds;
        return null;
    }

    static void DrawIdentify(Screen s)
    {
        if (Now >= _identifyUntil) return;
        float w = s.CanvasW, h = s.CanvasH;
        s.Fill(0, 0, w, h, 0, 0, 0, 210);
        float big = Math.Min(w, h) * 0.16f;
        Text(s, RoleName(s.Role), big, SkiaSharp.SKColors.White, 0, h * 0.30f, w, h * 0.25f);
        Text(s, $"{s.DisplayName}  {s.OutW}x{s.OutH}", big * 0.28f, Dim, 0, h * 0.58f, w, h * 0.1f);
    }

    // ------------------------------------------------------------------ screens that come and go

    static double _screensCheckedAt;
    static HashSet<Role> _present = new(), _missingAtStart = new();

    /// <summary>
    /// Every few seconds on the wheel (never during a game): a recorded screen that was off at the start and is on now
    /// restarts Multiball Launcher, so the wheel uses it; one that went off and came back gets its window put back.
    /// </summary>
    static void WatchScreens()
    {
        if (_settings.Desktop || _settings.Screens.Count == 0 || _hidden || _launcher.State != Multiball.Launch.LaunchState.Idle) return;
        if (Now - _screensCheckedAt < 5) return;
        _screensCheckedAt = Now;
        var current = Displays.Current();
        if (current.Count == 0) return; // Windows between modes
        var present = Roles.Where(r => Recorded(r) is { } rec && current.Any(d => Same(rec, d))).ToHashSet();
        // Only screens that were off at the start: one that was on but got no window would restart over and over.
        var back = _missingAtStart.Where(present.Contains).ToList();
        if (back.Count > 0 && _batch == null)
        {
            Log.Info($"screens: {string.Join(", ", back.Select(RoleName))} turned on: restarting to use {(back.Count == 1 ? "it" : "them")}");
            Health.ClearNotes("Screens");
            RestartSelf("a screen turned on");
            return;
        }
        // Turned off and on while on the wheel: Windows moved our windows away meanwhile.
        if (present.Except(_present).Any(r => _screens.Any(s => s.Role == r)))
        {
            CheckScreensQuietly("a screen came back");
            foreach (var s in _screens)
            {
                if (_bound.TryGetValue(s.Role, out var d)) s.Bounds = BoundsFor(d) ?? s.Bounds;
                s.Restore();
            }
        }
        _present = present;
    }

    public static Multiball.Web.ScreensDto ScreensDto()
    {
        var current = Displays.Current();
        return new(
            Roles.Select(r =>
            {
                var rec = Recorded(r);
                var cur = rec == null ? null : current.FirstOrDefault(d => Same(rec, d));
                return new Multiball.Web.ScreenRoleDto(r.ToString(), RoleName(r), cur?.DevicePath ?? rec?.DevicePath, rec?.Name, rec != null && cur != null);
            }).ToList(),
            current.Select(d => new Multiball.Web.DisplayDto(d.DevicePath, d.FriendlyName, d.Width, d.Height, d.RefreshHz)).ToList(),
            _settings.PlayfieldRotation, _settings.Desktop, _settings.RestoreScreens);
    }
}
