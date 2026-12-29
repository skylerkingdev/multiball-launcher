using System.Globalization;
using System.Text.Json;

namespace Multiball.Core;

/// <summary>
/// What a score competition program on this PC says is running: which tables, until when, and how it stands. Multiball
/// only reads its file (PinBot's competitions.json, described in its docs/VPIN.md); without one nothing of this shows.
/// </summary>
public sealed class Competitions
{
    /// <param name="Mine">a line of the member this cabinet belongs to: one for each of their initials</param>
    public sealed record Standing(int Rank, string Name, long Score, bool Mine = false);

    /// <param name="Mine">started by the member this cabinet belongs to, so they may end it</param>
    /// <param name="Tables">the table files here it is played on</param>
    public sealed record Competition(long Id, string Title, bool Weekly, bool Mine, DateTime StartsUtc, DateTime EndsUtc, int Players,
        List<Standing> Top, Standing? Me, List<string> Tables)
    {
        public bool Running(DateTime now) => StartsUtc <= now && now < EndsUtc;
        public string Kind => Weekly ? "Weekly competition" : "Challenge";
    }

    sealed record Written(int Format, List<int>? Hours, List<Competition>? Competitions, Dictionary<string, string>? Tables);

    public static readonly Competitions None = new();

    /// <summary>The lengths a challenge can have, in hours.</summary>
    public IReadOnlyList<int> Hours { get; private init; } = [];
    readonly List<Competition> _all = [];
    readonly HashSet<string> _usable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The file's content; <see cref="None"/> for anything that is not a file this version understands.</summary>
    public static Competitions Parse(string text)
    {
        try
        {
            if (JsonSerializer.Deserialize<Written>(text, JsonSerializerOptions.Web) is not { Format: 1 } w) return None;
            var c = new Competitions { Hours = w.Hours ?? [] };
            c._all.AddRange((w.Competitions ?? []).Where(x => x is { Top: not null, Tables: not null, Title: not null } && x.Top.All(s => s != null)));
            c._usable.UnionWith((w.Tables ?? []).Keys);
            return c;
        }
        catch (JsonException) { return None; }
    }

    /// <summary>What runs on this game now; null: nothing.</summary>
    public Competition? On(Game g, DateTime now) =>
        g.File is { } file ? _all.FirstOrDefault(c => c.Running(now) && c.Tables.Contains(file, StringComparer.OrdinalIgnoreCase)) : null;

    /// <summary>What ended on this game within a day, when nothing runs on it now and somebody played: for its final standings.</summary>
    public Competition? EndedOn(Game g, DateTime now) =>
        g.File is not { } file || On(g, now) != null ? null
        : _all.Where(c => c.EndsUtc <= now && now < c.EndsUtc.AddDays(1) && c.Top.Count > 0 && c.Tables.Contains(file, StringComparer.OrdinalIgnoreCase)).MaxBy(c => c.EndsUtc);

    /// <summary>All there is to show: what runs now, the first to end first, then what ended within a day with scores, the newest first.</summary>
    public List<Competition> Shown(DateTime now) =>
        [.. _all.Where(c => c.Running(now)).OrderBy(c => c.EndsUtc),
         .. _all.Where(c => c.EndsUtc <= now && now < c.EndsUtc.AddDays(1) && c.Top.Count > 0).OrderByDescending(c => c.EndsUtc)];

    /// <summary>A challenge can be started on this game now.</summary>
    public bool CanStart(Game g, DateTime now) => Hours.Count > 0 && g.File is { } file && _usable.Contains(file) && On(g, now) == null;

    /// <summary>The ids of the games something runs on now.</summary>
    public HashSet<string> Games(IEnumerable<Game> games, DateTime now) =>
        _all.Any(c => c.Running(now)) ? games.Where(g => On(g, now) != null).Select(g => g.Id).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];

    public static string TimeLeft(DateTime endsUtc, DateTime now)
    {
        var left = endsUtc - now;
        return left.TotalDays >= 2 ? $"{(int)left.TotalDays} days left"
            : left.TotalHours >= 2 ? $"{(int)left.TotalHours} hours left"
            : left.TotalMinutes >= 1 ? $"{(int)left.TotalMinutes} min left" : "ends in a moment";
    }

    public static string Ended(DateTime endsUtc, DateTime now)
    {
        var ago = now - endsUtc;
        return ago.TotalHours >= 2 ? $"ended {(int)ago.TotalHours} hours ago" : ago.TotalMinutes >= 1 ? $"ended {(int)ago.TotalMinutes} min ago" : "just ended";
    }

    public static string Length(int hours) => hours % 24 != 0 ? hours == 1 ? "1 hour" : $"{hours} hours" : hours == 24 ? "1 day" : $"{hours / 24} days";

    /// <summary>The rows to show: everyone in the file, and the player's own place when an older PinBot sent only the best.</summary>
    public static IEnumerable<(string Rank, string Name, string Score, bool Mine)> Rows(Competition c)
    {
        static string Points(long score) => score.ToString("N0", CultureInfo.InvariantCulture);
        foreach (var s in c.Top) yield return ($"{s.Rank}", s.Name, Points(s.Score), s.Mine || s == c.Me);
        if (c.Me is { } me && !c.Top.Contains(me)) yield return ($"{me.Rank}", me.Name, Points(me.Score), true);
    }

    /// <summary>
    /// How many rows a list longer than its window has moved up, this long after it appeared: it waits at the top, goes
    /// slowly down to the last row, waits there, and returns to the top. A list that fits stays where it is.
    /// </summary>
    public static float Scrolled(double seconds, int rows, int window)
    {
        const double wait = 4, perRow = 2, back = 1;
        if (rows <= window) return 0;
        double far = rows - window, down = far * perRow, t = Math.Max(0, seconds) % (wait + down + wait + back);
        if (t < wait) return 0;
        if (t < wait + down) return (float)((t - wait) / perRow);
        if (t < wait + down + wait) return (float)far;
        double left = 1 - (t - wait - down - wait) / back;
        return (float)(far * left * left * (3 - 2 * left));
    }
}