using System.Text.Json;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.App;

enum HealthStatus { Ok, Repaired, NeedsUser }

/// <param name="MissingIn">the list whose game files are missing, when that is what the item says</param>
sealed record HealthItem(string Area, HealthStatus Status, string Message, string? MissingIn = null, bool EmptyArchive = false);

sealed class HealthResult
{
    public DateTime At { get; set; } = DateTime.Now;
    public List<HealthItem> Items { get; set; } = new();
    public int NeedsUser => Items.Count(i => i.Status == HealthStatus.NeedsUser);
}

/// <summary>
/// The health check: screens, each list's recipe, disk space, starting at boot.
/// Runs at every start (so also after Windows, driver or game updates); repairs what it safely can and
/// says what needs the user.
/// </summary>
static class Health
{
    /// <summary>
    /// What went wrong outside the checks below (a settings file that could not be read, the companion on another port),
    /// listed with them: on the wheel's badge, in its startup notice and in the companion's Problems tab.
    /// </summary>
    static readonly List<HealthItem> Notes = new();

    public static void Note(string area, string message, HealthStatus status = HealthStatus.NeedsUser)
    {
        lock (Notes)
        {
            Notes.RemoveAll(n => n.Area == area && n.Message == message);
            Notes.Add(new(area, status, message));
        }
    }

    public static void ClearNotes(string area) { lock (Notes) Notes.RemoveAll(n => n.Area == area); }

    public static HealthResult Run(Library lib, AppSettings settings, IEnumerable<HealthItem>? screens = null)
    {
        var r = new HealthResult();
        lock (Notes) r.Items.AddRange(Notes);
        r.Items.AddRange(screens ?? ScreenCheck.Check(settings, repair: false).Items);
        if (Environment.ProcessPath is { } exe && Updater.Installed)
            r.Items.Add(Firewall.Check(exe) switch
            {
                Firewall.State.Blocked => new("Companion", HealthStatus.NeedsUser,
                    "Windows Firewall blocks the companion, so phones and other computers can't connect. Fix it on the cabinet: System > Settings > Let phones connect."),
                Firewall.State.NoRule => new("Companion", HealthStatus.NeedsUser,
                    "Windows Firewall may stop phones and other computers from connecting. Fix it on the cabinet: System > Settings > Let phones connect."),
                Firewall.State.Off => new("Companion", HealthStatus.Ok, "Windows Firewall is off"),
                Firewall.State.Allowed => new("Companion", HealthStatus.Ok, "Windows Firewall lets phones connect"),
                _ => new("Companion", HealthStatus.Ok, "Windows Firewall rules could not be read"),
            });

        foreach (var list in lib.Data.Lists.Where(l => !l.Hidden))
        {
            if (!lib.Data.Recipes.TryGetValue(list.Recipe, out var recipe))
            {
                r.Items.Add(new("Lists", HealthStatus.NeedsUser, $"{list.Name}: how it starts is not in the library any more ('{list.Recipe}'). Set it up again in the companion (Games > {list.Name} > How it starts); if that does not help, make a report (System > Status and upkeep > Make a report)"));
                continue;
            }
            if (Path.IsPathRooted(recipe.Target) && !File.Exists(recipe.Target) && !recipe.Target.Contains('{'))
                r.Items.Add(new("Lists", HealthStatus.NeedsUser, $"{list.Name}: its program {recipe.Target} is missing. Put it back, or say where it is now in the companion (Games > {list.Name} > How it starts)"));
            foreach (var src in list.Sources.Where(s => !Directory.Exists(s.Folder)))
                r.Items.Add(new("Lists", HealthStatus.NeedsUser, $"{list.Name}: its folder {src.Folder} is missing. If it is on a drive that is off, turn that on; if it moved, say where it is now in the companion (Games > {list.Name} > How it starts)"));
            int missing = lib.Data.Games.Count(g => g.List == list.Id && g.Missing);
            if (missing > 0) r.Items.Add(new("Lists", HealthStatus.NeedsUser, $"{list.Name}: {missing} table file(s) are missing. Put them back, or remove the tables from the library in the companion (Problems)", list.Id));
        }
        if (!r.Items.Any(i => i.Area == "Lists"))
            r.Items.Add(new("Lists", HealthStatus.Ok, $"{lib.Data.Lists.Count} lists, {lib.Visible().Count} games on the wheel"));

        var hidden = lib.Data.Games.Where(g => lib.Stats.Games.TryGetValue(g.Id, out var s) && s.AutoHidden).Select(g => g.Name).ToList();
        if (hidden.Count > 0) r.Items.Add(new("Games", HealthStatus.NeedsUser, $"hidden after failing 3 times: {string.Join(", ", hidden)}. Test one from the companion (Tables) to see why, then show it again under Problems"));

        var drives = lib.Data.Lists.SelectMany(l => l.Sources).Select(s => s.Folder).Append(DataFolder.DefaultRoot())
            .Select(p => Path.GetPathRoot(p)).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var d in drives)
        {
            var free = SystemInfo.FreeSpace(d!);
            if (free is not { } f) continue;
            if (f >= 2L << 30) { r.Items.Add(new("Disk", HealthStatus.Ok, $"{d} {f / (1L << 30)} GB free")); continue; }
            // The archive is the one thing of Multiball's that grows and that only the owner may empty.
            long archive = 0;
            var kept = Path.Combine(DataFolder.DefaultRoot(), "archive");
            try
            {
                if (string.Equals(Path.GetPathRoot(kept), d, StringComparison.OrdinalIgnoreCase) && Directory.Exists(kept))
                    archive = new DirectoryInfo(kept).EnumerateFiles("*", SearchOption.AllDirectories).Sum(x => x.Length);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            r.Items.Add(new("Disk", HealthStatus.NeedsUser, $"{d} has only {f / (1 << 20)} MB free: make room on it, or pictures, the archive and updates can fail."
                + (archive >= 100L << 20 ? $" The archive of replaced and removed files holds {archive / (1 << 20)} MB: the companion can empty it (here in Problems, or Cabinet > Archive)" : ""),
                EmptyArchive: archive >= 100L << 20));
        }

        if (Updater.OverdueSince() is { } checkedAt)
            r.Items.Add(new("Updates", HealthStatus.NeedsUser, $"No check for updates has worked since {checkedAt.ToLocalTime():d}. Check that the cabinet is on the internet; Check now in the companion (Cabinet) says what goes wrong"));

        // Starting with Windows is the owner's choice (the setup asks; the companion's Cabinet tab has the switch).
        // Only a cabinet that does start by itself needs Windows to sign in by itself too.
        if (!File.Exists(Commands.StartupShortcut))
            r.Items.Add(new("Startup", HealthStatus.Ok, "Multiball Launcher does not start with Windows (the companion's Cabinet tab has the switch)"));
        else
        {
            r.Items.Add(new("Startup", HealthStatus.Ok, "Multiball Launcher starts when Windows signs in"));
            if (!settings.Desktop)
                r.Items.Add(SystemInfo.AutoLogonEnabled(DataFolder.DefaultRoot())
                    ? new HealthItem("Startup", HealthStatus.Ok, "Windows signs in by itself")
                    : new HealthItem("Startup", HealthStatus.NeedsUser,
                        "auto-logon is off: after a restart Windows waits at the sign-in screen. Turn it on with Sysinternals Autologon or netplwiz (needs your Windows password)"));
        }
        return r;
    }

    public static string PathOf(DataFolder f) => Path.Combine(f.Root, "health.json");

    public static void Save(DataFolder f, HealthResult r) =>
        AtomicFile.WriteAllText(PathOf(f), JsonSerializer.Serialize(r, Json.Options));
}

static partial class Program
{
    /// <summary>
    /// At the start: the first thing that needs the user and was not seen in the companion yet, so it is not only a
    /// number in the corner. The rest are in the companion's Problems tab and System > Status and upkeep.
    /// </summary>
    static void StartupNotice()
    {
        if (_toast != null) return; // a restart after a problem says so already
        var unseen = CurrentProblems().Where(p => p.Kind != "repaired" && !p.Seen).ToList();
        if (unseen.Count == 0) return;
        var first = unseen[0];
        var text = first.Kind == "game" ? first.Title : $"{first.Title}: {first.Detail}";
        Toast(unseen.Count == 1 ? $"Needs you: {text}" : $"Needs you ({unseen.Count}): {text}  More in the companion's Problems tab.", error: true);
    }
}

/// <summary>Screen roles bound to monitors by identity, checked and put back when Windows changed them.</summary>
static class ScreenCheck
{
    public sealed record Result(List<HealthItem> Items, Dictionary<Role, DisplayInfo> Bound, bool Recorded);

    public static Result Check(AppSettings settings, bool repair)
    {
        var items = new List<HealthItem>();
        var bound = new Dictionary<Role, DisplayInfo>();
        if (settings.Desktop) return new(items, bound, false);
        var current = Displays.Current();
        if (current.Count == 0)
        {
            items.Add(new("Screens", HealthStatus.NeedsUser, "Windows reports no screens: check that the screens are on and their cables are in, then restart the cabinet"));
            return new(items, bound, false);
        }
        bool recorded = false;
        if (settings.Screens.Count == 0)
        {
            // First start: the biggest screen is the playfield, then the backglass, then the score display.
            var ordered = current.OrderByDescending(d => (long)d.Width * d.Height).ToList();
            var roles = new[] { Role.Playfield, Role.Backglass, Role.ScoreDisplay };
            for (int i = 0; i < ordered.Count && i < roles.Length; i++)
            {
                var d = ordered[i];
                settings.Screens.Add(new ScreenRecord
                {
                    Role = roles[i].ToString(), Name = d.FriendlyName, DevicePath = d.DevicePath, Edid = d.Edid,
                    X = d.X, Y = d.Y, Width = d.Width, Height = d.Height, RefreshHz = d.RefreshHz, Rotation = d.Rotation,
                });
                Log.Info($"recorded {roles[i].Text()} screen: {d}");
            }
            // A playfield already turned to portrait in Windows needs no turning of ours; a landscape one lying in
            // the cabinet is turned 270 degrees (the usual way). Either can be changed in Screens.
            if (!settings.PlayfieldRotationChosen && ordered.Count > 0)
            {
                settings.PlayfieldRotation = ordered[0].Height > ordered[0].Width ? 0 : 270;
                Log.Info($"wheel turned {settings.PlayfieldRotation}° (playfield screen is {(ordered[0].Height > ordered[0].Width ? "portrait" : "landscape")})");
            }
            recorded = true;
        }

        var drifted = new List<(ScreenRecord Rec, DisplayInfo Cur)>();
        foreach (var rec in settings.Screens)
        {
            if (!Enum.TryParse<Role>(rec.Role, true, out var role)) continue;
            var cur = current.FirstOrDefault(d => d.DevicePath.Equals(rec.DevicePath, StringComparison.OrdinalIgnoreCase))
                      ?? (current.Count(d => d.Edid == rec.Edid) == 1 ? current.First(d => d.Edid == rec.Edid) : null);
            if (cur == null)
            {
                items.Add(new("Screens", HealthStatus.NeedsUser, $"{role.Text()} screen {rec.Name} is not connected or is turned off. Turn it on, or choose another screen for it under System > Settings > Screens"));
                continue;
            }
            bound[role] = cur;
            if (Differs(rec, cur)) drifted.Add((rec, cur));
            else items.Add(new("Screens", HealthStatus.Ok, $"{role.Text()}: {cur}"));
        }

        if (drifted.Count > 0)
        {
            foreach (var (rec, cur) in drifted)
            {
                var was = $"{cur.Width}x{cur.Height} @ {cur.RefreshHz:0.##} Hz at {cur.X},{cur.Y} rotated {cur.Rotation}";
                var want = $"{rec.Width}x{rec.Height} @ {rec.RefreshHz:0.##} Hz at {rec.X},{rec.Y} rotated {rec.Rotation}";
                if (!repair || !settings.RestoreScreens)
                {
                    items.Add(new("Screens", HealthStatus.NeedsUser, $"{MediaTypes.Text(rec.Role)} {rec.Name} is {was}, recorded {want}. To keep it as it is now: System > Settings > Screens > Remember the screens' settings as they are now"));
                    continue;
                }
                var error = Displays.Apply(cur.GdiName, rec.X, rec.Y, rec.Width, rec.Height, rec.RefreshHz, rec.Rotation);
                Log.Warn($"{MediaTypes.Text(rec.Role)} {rec.Name} was {was}; putting back {want}: {error ?? "done"}");
                items.Add(error == null
                    ? new("Screens", HealthStatus.Repaired, $"{MediaTypes.Text(rec.Role)} {rec.Name} was {was}, set back to {want}")
                    : new("Screens", HealthStatus.NeedsUser, $"{MediaTypes.Text(rec.Role)} {rec.Name} is {was} and could not be set back: {error}. Set it in Windows' display settings, or keep it as it is now: System > Settings > Screens > Remember the screens' settings as they are now"));
            }
            if (repair && settings.RestoreScreens)
            {
                Thread.Sleep(1500); // let Windows settle, then bind to what it really is now
                var after = Displays.Current();
                foreach (var role in bound.Keys.ToList())
                    if (after.FirstOrDefault(d => d.DevicePath == bound[role].DevicePath) is { } d) bound[role] = d;
            }
        }
        return new(items, bound, recorded);
    }

    static bool Differs(ScreenRecord r, DisplayInfo d) =>
        r.X != d.X || r.Y != d.Y || r.Width != d.Width || r.Height != d.Height || Math.Abs(r.RefreshHz - d.RefreshHz) > 0.6 || r.Rotation != d.Rotation;
}
