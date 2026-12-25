using System.Text.Json;
using Multiball.Core;

namespace Multiball.App;

/// <summary>
/// Three levels on the cabinet: the kind of game (each list, plus playlists across lists) → that kind's playlists
/// ("All games", Favorites, Recently played, Most played, its playlists) → the game wheel. Exit goes up one level,
/// Start goes down. A kind's playlists open with the cursor on its "start here" playlist, or on "All games" when it
/// has none. The wheel last used (and its game) is kept across restarts.
/// </summary>
static partial class Program
{
    /// <summary>The list whose playlists the second level shows.</summary>
    static string? _kindList;
    static string WheelStatePath => Path.Combine(_folder.Root, "wheel.json");
    sealed record WheelState(string? Collection, string? Game);

    /// <summary>Indices into _collections shown by the current menu level.</summary>
    static List<int> MenuEntries()
    {
        var rows = new List<int>();
        for (int i = 0; i < _collections.Count; i++)
        {
            var c = _collections[i];
            bool show = SingleMenu ? true
                : _view == View.Kinds
                ? c.Depth == 0
                : c.ListId != null && c.ListId.Equals(_kindList, StringComparison.OrdinalIgnoreCase) && (c.Kind == CollectionKind.List || c.Depth == 1);
            if (show) rows.Add(i);
        }
        return rows;
    }

    static bool SingleMenu => _lib.Data.Wheel.Menus == "single";

    static int SelRow() => Math.Max(0, MenuEntries().IndexOf(_colSel));

    static void OpenKinds(int select)
    {
        _view = View.Kinds;
        _colSel = select;
        _colPos = SelRow();
    }

    static void OpenPlaylists(string listId, int? select = null)
    {
        _view = View.Collections;
        _kindList = listId;
        var rows = MenuEntries();
        int fallback = rows.Count > 0 ? rows[0] : 0;
        // Coming up from a wheel the cursor stays on that wheel's entry; coming down it starts on "start here".
        int start = Library.StartEntry(_collections, listId);
        _colSel = select is { } s && rows.Contains(s) ? s : rows.Contains(start) ? start : fallback;
        _colPos = SelRow();
    }

    /// <summary>Opens the wheel on a collection from a menu level.</summary>
    static void OpenWheel(int idx)
    {
        OpenCollection(idx);
        _view = View.Wheel;
        SaveWheelState();
    }

    /// <summary>
    /// Exit on the wheel: up to the kind's playlists, or straight to the kinds for a playlist across lists or a kind
    /// with nothing to choose between (only its own "All games").
    /// </summary>
    static void WheelUp()
    {
        if (_collections.Count == 0) return;
        var c = _collections[_col];
        if (c.ListId == null || SingleMenu) { OpenKinds(_col); return; }
        OpenPlaylists(c.ListId, _col);
        if (MenuEntries().Count <= 1)
            OpenKinds(Math.Max(0, _collections.FindIndex(x => x.Kind == CollectionKind.List && x.ListId == c.ListId)));
    }

    static void MenuLevelInput(Act act, Gesture g)
    {
        var rows = MenuEntries();
        if (rows.Count == 0) { _view = View.Wheel; return; }
        int row = Math.Max(0, rows.IndexOf(_colSel)), n = rows.Count;
        switch (act)
        {
            case Act.Left when IsMove(g): _colSel = rows[(row - 1 + n) % n]; break;
            case Act.Right when IsMove(g): _colSel = rows[(row + 1) % n]; break;
            case Act.PrevPage when IsMove(g) && _view == View.Collections: NextKind(-1); break;
            case Act.NextPage when IsMove(g) && _view == View.Collections: NextKind(1); break;
            case Act.PrevPage when IsMove(g): _colSel = rows[0]; break;
            case Act.NextPage when IsMove(g): _colSel = rows[^1]; break;
            case Act.Start when g == Gesture.Tap:
                var c = _collections[_colSel];
                if (_view == View.Kinds && DirectGame(c) is { } only)
                {
                    // A program with nothing to choose (one entry, no playlists) starts from here; no wheel of one.
                    Log.Info($"{only.Name}: started from the game menu (its only entry)");
                    Launch(only, null);
                }
                else if (_view == View.Kinds && c.Kind == CollectionKind.List && !SingleMenu)
                {
                    // A kind with nothing but "All games" goes straight to its wheel.
                    _kindList = c.ListId;
                    _view = View.Collections;
                    var inner = MenuEntries();
                    if (inner.Count <= 1) OpenWheel(_colSel);
                    else OpenPlaylists(c.ListId!);
                }
                else OpenWheel(_colSel);
                break;
            case Act.Exit when g == Gesture.Tap:
                if (_view == View.Collections)
                {
                    int kind = _collections.FindIndex(x => x.Kind == CollectionKind.List && x.ListId == _kindList);
                    OpenKinds(Math.Max(0, kind));
                }
                // The kinds are the top: Exit goes back to the wheel you came from (NoWheelOfOne keeps the menu when
                // that is a program started straight from here).
                else _view = View.Wheel;
                break;
        }
    }

    /// <summary>
    /// The game a menu entry stands for when there is nothing to choose: a game (list) with one entry on the wheel and
    /// no playlists of its own, such as a program added by itself. Null otherwise.
    /// </summary>
    static Game? DirectGame(Collection c)
    {
        if (c.Kind != CollectionKind.List || c.ListId == null) return null;
        // Its own playlists count; Favorites, Recently played and Most played of a single entry do not.
        if (_collections.Any(x => x.Kind == CollectionKind.Playlist && x.ListId != null && x.ListId.Equals(c.ListId, StringComparison.OrdinalIgnoreCase))) return null;
        var games = _lib.Visible(c.ListId);
        return games.Count == 1 ? games[0] : null;
    }

    /// <summary>
    /// A game started straight from the game menu has no wheel: whatever would show it (Exit from the menu, leaving
    /// attract mode, a layout change, the start) shows the game menu instead.
    /// </summary>
    static void NoWheelOfOne()
    {
        if (_view != View.Wheel || _games.Count != 1 || SingleMenu || _collections.Count == 0) return;
        if (DirectGame(_collections[_col]) != null) OpenKinds(_col);
    }

    /// <summary>Magna saves on the playlists level: the previous or next kind of game, on its "start here" playlist.</summary>
    static void NextKind(int dir)
    {
        var kinds = _collections.Select((c, i) => (c, i)).Where(x => x.c.Kind == CollectionKind.List).Select(x => x.c.ListId!).ToList();
        if (kinds.Count < 2) return;
        // Kinds with nothing to choose between are skipped (their wheel opens straight from the kinds level).
        string? old = _kindList;
        int k = kinds.FindIndex(x => x.Equals(old, StringComparison.OrdinalIgnoreCase));
        for (int step = 1; step < kinds.Count; step++)
        {
            OpenPlaylists(kinds[((k + dir * step) % kinds.Count + kinds.Count) % kinds.Count]);
            if (MenuEntries().Count > 1) return;
        }
        OpenPlaylists(old!);
    }

    static void SaveWheelState()
    {
        try
        {
            var c = _collections.Count > 0 ? _collections[_col].Id : null;
            AtomicFile.WriteAllText(WheelStatePath, JsonSerializer.Serialize(new WheelState(c, Current?.Id), Json.Options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"could not save the wheel position: {e.Message}"); }
    }

    /// <summary>The wheel to open at start: the one last used if it still exists, else the first kind's games.</summary>
    static void OpenStartWheel()
    {
        int idx = -1;
        string? game = null;
        try
        {
            if (File.Exists(WheelStatePath) && JsonSerializer.Deserialize<WheelState>(File.ReadAllText(WheelStatePath), Json.Options) is { } st)
            {
                idx = _collections.FindIndex(c => c.Id == st.Collection);
                // the competitions it was open on are over: their list, all games
                if (idx < 0) idx = _collections.FindIndex(c => c.Kind == CollectionKind.List && st.Collection == $"builtin:competitions:{c.ListId}");
                game = Followed(st.Game); // a table that moved while Multiball was off
            }
        }
        catch (Exception e) when (e is JsonException or IOException) { }
        if (idx < 0) idx = Math.Max(0, _collections.FindIndex(c => c.Kind == CollectionKind.List));
        OpenCollection(idx, game);
        var c = _collections.Count > 0 ? _collections[_col] : null;
        // Last used was a program started straight from the game menu: start on that menu, not on a wheel of one.
        if (c != null && DirectGame(c) != null && !SingleMenu) { OpenKinds(_col); return; }
        if (_lib.Data.Wheel.StartOn == "top" && c != null)
            OpenKinds(SingleMenu || c.ListId == null ? _col : Math.Max(0, _collections.FindIndex(x => x.Kind == CollectionKind.List && x.ListId == c.ListId)));
    }
}
