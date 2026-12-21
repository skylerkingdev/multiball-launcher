namespace Multiball.Core;

// Playlists that come from files in the tables folders. A "*.multiball-playlist.json" found in a list's folder is a
// playlist of that list: an ordinary playlist in the library whose id starts with "file:", whose name and tables are
// read from the file again at every scan, and whose other settings (on the cabinet, colour, attract mode, start here)
// are this cabinet's own.
public sealed partial class Library
{
    /// <summary>
    /// Brings the playlists that come from files in line with a listing. A file with an id (a GUID) is the playlist
    /// "file:id" wherever the file is and whatever it is called; one without is known by its list and file name. A file
    /// this cabinet saved itself (a playlist here has its id) is not shown a second time; that playlist remembers where
    /// the file is now, and forgets it when the file is gone. A playlist whose file is
    /// gone goes, unless its folder could not be reached or the file could not be read just now. Returns how
    /// many playlists arrived, changed or went.
    /// </summary>
    int ApplyPlaylistFiles(ScanListing listing)
    {
        var applied = listing.Lists.Where(s => GetList(s.Source.ListId) is { } l && SameSources(l.Sources, s.Source.Sources)).ToList();
        if (applied.Count == 0) return 0;
        bool Same(string? a, string? b) => a != null && b != null && a.Equals(b, StringComparison.OrdinalIgnoreCase);
        Playlist? ById(string id) => Data.Playlists.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

        // Each file once, with the lists whose folders hold it (two lists can share a folder).
        var files = new Dictionary<string, (ScannedPlaylist File, List<GameList> Lists)>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in applied)
            foreach (var f in s.Playlists)
            {
                if (!files.TryGetValue(f.Path, out var entry)) files[f.Path] = entry = (f, new List<GameList>());
                entry.Lists.Add(GetList(s.Source.ListId)!);
            }

        var mine = new HashSet<string>(Data.Playlists.Where(p => !PlaylistTransfer.IsFromFile(p) && p.FileId != null).Select(p => p.FileId!), StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Files that could not be read now (still being written, damaged, in use), and the lists they are in: the
        // playlist such a file made before stays as it is.
        var unread = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unsure = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int changed = 0;
        foreach (var (path, (file, lists)) in files.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (file.Content is not { } content)
            {
                unread.Add(path);
                foreach (var l in lists) unsure.Add(l.Id);
                continue;
            }
            List<Game> Pool(GameList l) => Data.Games.Where(g => !g.Missing && g.List.Equals(l.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            // The list it is a playlist of: the one whose folder holds it. Of two that share the folder, the one it
            // already belongs to, else the one with most of its tables, else the one that follows the profile it names.
            GameList Best() => lists.Count == 1 ? lists[0] : lists
                .OrderByDescending(l => PlaylistTransfer.Match(Pool(l), content, strictYear: true).Picked.Count)
                .ThenByDescending(l => Same(content.List?.Profile, l.Profile)).First();

            Playlist? p;
            GameList list;
            string id;
            if (PlaylistTransfer.IdOf(content) is { } guid)
            {
                if (mine.Contains(guid))
                {
                    // Saved from here: the playlist it was saved from is the one shown. It follows its file when the
                    // file (or the whole tables folder) moved.
                    var own = Data.Playlists.First(x => !PlaylistTransfer.IsFromFile(x) && Same(x.FileId, guid));
                    if (!Same(own.File, path) && (own.File == null || !files.ContainsKey(own.File))) { own.File = path; changed++; }
                    continue;
                }
                id = PlaylistTransfer.FilePrefix + guid;
                p = ById(id);
                list = p != null && lists.FirstOrDefault(l => Same(l.Id, p.List)) is { } had ? had : Best();
            }
            else
            {
                string IdIn(GameList l) => $"{PlaylistTransfer.FilePrefix}{l.Id}:{Path.GetFileName(path).ToLowerInvariant()}";
                p = lists.Select(l => ById(IdIn(l))).FirstOrDefault(x => x != null);
                list = p != null ? lists.First(l => Same(IdIn(l), p.Id)) : Best();
                id = IdIn(list);
            }
            if (!seen.Add(id)) continue; // a second copy of the same file: the first one counts

            var games = PlaylistTransfer.Match(Pool(list), content, strictYear: true).Picked;
            var name = content.Name.Trim();
            if (p == null)
            {
                Data.Playlists.Add(new Playlist
                {
                    Id = id, Name = name, List = list.Id, Games = games, File = path,
                    Color = PlaylistTransfer.ColorOf(content), InAttract = content.InAttract,
                });
                changed++;
                continue;
            }
            if (p.Name != name || !Same(p.List, list.Id) || !p.Games.SequenceEqual(games, StringComparer.OrdinalIgnoreCase)) changed++;
            if (!Same(p.List, list.Id)) p.StartHere = false; // one per list; it does not follow to another
            p.Name = name;
            p.List = list.Id;
            p.Games = games;
            p.File = path;
        }

        foreach (var p in Data.Playlists.Where(PlaylistTransfer.IsFromFile).ToList())
        {
            if (seen.Contains(p.Id) || p.List == null) continue;
            if (p.File != null ? unread.Contains(p.File) : unsure.Contains(p.List)) continue;
            if (!applied.Any(s => Same(s.Source.ListId, p.List))) continue; // its list was not scanned this time
            if (p.File != null ? listing.Unreachable.Any(u => Under(p.File, u)) : listing.Unreachable.Count > 0) continue;
            Data.Playlists.Remove(p);
            changed++;
        }
        // A playlist saved from here whose file is gone no longer names one (it is saved anew when asked to).
        foreach (var p in Data.Playlists.Where(p => !PlaylistTransfer.IsFromFile(p) && p.File != null && p.List != null))
        {
            if (files.ContainsKey(p.File!) || !applied.Any(s => Same(s.Source.ListId, p.List))) continue;
            if (listing.Unreachable.Any(u => Under(p.File!, u))) continue;
            p.File = null;
            changed++;
        }
        return changed;
    }
}
