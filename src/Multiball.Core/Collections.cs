namespace Multiball.Core;

public enum CollectionKind { Competitions, Favorites, Recent, MostPlayed, List, Playlist }

/// <summary>Something the wheel can show: a list, a playlist, or a built-in collection.</summary>
/// <param name="Count">how many games it held when <see cref="Library.Collections"/> made it</param>
public sealed record Collection(string Id, string Name, CollectionKind Kind, string? ListId, Playlist? Playlist, int Depth, int Count = 0);

public sealed partial class Library
{
    /// <summary>How many games the Recently played and Most played collections hold.</summary>
    public int TopCount { get; set; } = 25;

    /// <summary>The games a competition runs on now (ids); not saved. They make each list's Competitions collection.</summary>
    public HashSet<string> Competing { get; set; } = [];

    /// <summary>
    /// Everything the wheel can show, as two levels: each list (a kind of game: depth 0, its "All games") followed by
    /// its own collections (depth 1: Competitions, Favorites, Recently played, Most played, then its playlists), then playlists
    /// across lists (depth 0, opened directly). Empty collections and playlists turned off are left out.
    /// </summary>
    public List<Collection> Collections()
    {
        var all = new List<Collection>();
        foreach (var list in Data.Lists.Where(l => !l.Hidden))
        {
            var w = Data.Wheel;
            all.Add(new($"list:{list.Id}", list.Name, CollectionKind.List, list.Id, null, 0));
            all.Add(new($"builtin:competitions:{list.Id}", "Competitions", CollectionKind.Competitions, list.Id, null, 1));
            if (w.Favorites) all.Add(new($"builtin:favorites:{list.Id}", "Favorites", CollectionKind.Favorites, list.Id, null, 1));
            if (w.RecentlyPlayed) all.Add(new($"builtin:recent:{list.Id}", "Recently played", CollectionKind.Recent, list.Id, null, 1));
            if (w.MostPlayed) all.Add(new($"builtin:most:{list.Id}", "Most played", CollectionKind.MostPlayed, list.Id, null, 1));
            foreach (var p in Data.Playlists.Where(p => !p.Off && p.List != null && p.List.Equals(list.Id, StringComparison.OrdinalIgnoreCase)))
                all.Add(new($"playlist:{p.Id}", p.Name, CollectionKind.Playlist, list.Id, p, 1));
        }
        foreach (var p in Data.Playlists.Where(p => !p.Off && p.List == null))
            all.Add(new($"playlist:{p.Id}", p.Name, CollectionKind.Playlist, null, p, 0));
        return all.Select(c => c with { Count = GamesIn(c).Count }).Where(c => c.Count > 0).ToList();
    }

    /// <summary>
    /// Where the cursor starts when a list's playlists open: the index in <paramref name="all"/> of its playlist marked
    /// "start here", else of the list itself ("All games"); -1 when the list is not there. A marked playlist that is
    /// not shown (it is empty) does not count.
    /// </summary>
    public static int StartEntry(IReadOnlyList<Collection> all, string listId)
    {
        int list = -1;
        for (int i = 0; i < all.Count; i++)
        {
            var c = all[i];
            if (c.ListId == null || !c.ListId.Equals(listId, StringComparison.OrdinalIgnoreCase)) continue;
            if (c.Kind == CollectionKind.Playlist && c.Playlist!.StartHere) return i;
            if (c.Kind == CollectionKind.List) list = i;
        }
        return list;
    }

    /// <summary>Marks a playlist as its list's "start here" (taking the mark off the list's others), or takes it off.
    /// A playlist across lists never has it.</summary>
    public void SetStartHere(Playlist p, bool on)
    {
        on &= p.List != null;
        if (on)
            foreach (var other in Data.Playlists.Where(x => x != p && x.List != null && x.List.Equals(p.List, StringComparison.OrdinalIgnoreCase)))
                other.StartHere = false;
        p.StartHere = on;
    }

    /// <summary>The games of a collection in wheel order (by name; by recency or plays for those built-ins).</summary>
    public List<Game> GamesIn(Collection c)
    {
        switch (c.Kind)
        {
            case CollectionKind.Competitions:
                return Visible(c.ListId).Where(g => Competing.Contains(g.Id)).ToList();
            case CollectionKind.Favorites:
                return Visible(c.ListId).Where(g => g.Favorite).ToList();
            case CollectionKind.Recent:
                return Visible(c.ListId).Select(g => (g, s: Stats.Games.GetValueOrDefault(g.Id)))
                    .Where(x => x.s?.LastPlayed != null).OrderByDescending(x => x.s!.LastPlayed).Take(TopCount).Select(x => x.g).ToList();
            case CollectionKind.MostPlayed:
                return Visible(c.ListId).Select(g => (g, s: Stats.Games.GetValueOrDefault(g.Id)))
                    .Where(x => x.s is { Plays: > 0 }).OrderByDescending(x => x.s!.Plays).ThenByDescending(x => x.s!.PlaySeconds)
                    .Take(TopCount).Select(x => x.g).ToList();
            case CollectionKind.List:
                return Visible(c.ListId).Where(g => !g.PlaylistsOnly).ToList();
            default:
                return Visible(playlist: c.Playlist);
        }
    }

    /// <summary>The letter a game is filed under for letter jumps: A–Z, or '#' for anything else.</summary>
    public static char LetterOf(Game g)
    {
        var name = g.Name.TrimStart();
        if (name.StartsWith("The ", StringComparison.OrdinalIgnoreCase)) name = name[4..];
        var c = name.FirstOrDefault(char.IsLetterOrDigit);
        c = char.ToUpperInvariant(c);
        return c is >= 'A' and <= 'Z' ? c : '#';
    }

    /// <summary>
    /// The place <paramref name="d"/> games on from <paramref name="index"/>: a wheel that goes round carries on past
    /// its end, a row stops there.
    /// </summary>
    public static int Step(int index, int d, int count, bool round) =>
        round ? (index + d + count) % count : Math.Clamp(index + d, 0, count - 1);

    /// <summary>Index of the first game of the next (dir 1) or previous (dir -1) letter group, wrapping around.</summary>
    public static int JumpLetter(IReadOnlyList<Game> games, int index, int dir)
    {
        int n = games.Count;
        if (n == 0) return 0;
        char current = LetterOf(games[index]);
        if (dir > 0)
        {
            for (int k = 1; k < n; k++)
            {
                int i = (index + k) % n;
                if (LetterOf(games[i]) != current) return i;
            }
            return index;
        }
        // Back: first the start of the current group if not on it, else the start of the previous group.
        int start = index;
        while (LetterOf(games[(start - 1 + n) % n]) == current && (start - 1 + n) % n != index) start = (start - 1 + n) % n;
        if (start != index) return start;
        int prev = (index - 1 + n) % n;
        char pl = LetterOf(games[prev]);
        while (LetterOf(games[(prev - 1 + n) % n]) == pl && (prev - 1 + n) % n != index) prev = (prev - 1 + n) % n;
        return prev;
    }
}
