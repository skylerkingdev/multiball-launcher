using Multiball.Core;
using SkiaSharp;

namespace Multiball.App;

// The built-in look. Everything is drawn on each screen's upright canvas; sizes are fractions of it.
static partial class Program
{
    // The theme is grey on near black: Accent fills the selection bars (white text on it), AccentText is for text.
    static readonly SKColor Accent = new(74, 74, 86);
    static readonly SKColor AccentText = new(205, 205, 215);
    static readonly SKColor Dim = new(160, 160, 170);
    static readonly SKColor LinkColor = new(130, 175, 255);
    static int _problemCount;

    static void Draw()
    {
        foreach (var s in _screens)
        {
            s.Begin();
            if (s.Role == Role.Playfield) DrawPlayfield(s); else DrawSide(s);
            DrawIdentify(s);
            s.End();
        }
    }

    static string? Details(Game g) =>
        string.Join("  ·  ", new[] { g.Manufacturer, g.Year?.ToString() }.Where(x => !string.IsNullOrEmpty(x))) is { Length: > 0 } d ? d : null;

    const double HintSeconds = 12;
    static double _hintsAt;

    /// <summary>A game's wheel entry: always the generated badge in its kind's color (no pictures: nothing to misalign).</summary>
    static Tex? Badge(Screen s, Game g, int size)
    {
        var color = BadgeColor();
        return _images.Make(s, $"badge|{g.Id}|{size}|{color}|{g.Name}|{Details(g)}", () => Cards.WheelBadge(size, g.Name, Details(g), color));
    }

    /// <summary>The look's color follows what is shown: the playlist's own color, else near black (All games and every list).</summary>
    static SKColor BadgeColor() =>
        Cards.ThemeColor(_collections.Count > 0 ? _collections[Math.Clamp(_col, 0, _collections.Count - 1)].Playlist?.Color : null);

    /// <summary>The picture for a game's screen: what Multiball captured from the game, else a generated card.</summary>
    static Tex? MediaOrCard(Screen s, Game g, string type, int w, int h)
    {
        var path = _lib.FindCapture(g, type);
        if (path != null && !_images.Failed(path, w, h)) return _images.Get(s, path, w, h, (360 - s.Rotation % 360) % 360);
        var color = Cards.ThemeColor(null); // playlist colors are for the wheel badges only
        // The playfield is the backdrop behind the wheel and the name: a plain backdrop, no text to collide with.
        if (type == MediaTypes.Playfield)
            return _images.Make(s, $"backdrop|{color}|{w}x{h}", () => Cards.Backdrop(w, h, color));
        return _images.Make(s, $"card|{type}|{g.Id}|{w}x{h}|{g.Name}", () =>
            Cards.Screen(w, h, g.Name, Details(g), _lib.GetList(g.List)?.Name, type == MediaTypes.ScoreDisplay, color));
    }

    /// <summary>One line of text in a box: native size, shrunk to fit; align 0 = left, 0.5 = center, 1 = right.</summary>
    /// <returns>where it was drawn (empty if nothing was)</returns>
    static SKRect Text(Screen s, string text, float size, SKColor color, float x, float y, float w, float h, float align = 0.5f, byte alpha = 255)
    {
        if (string.IsNullOrEmpty(text) || _images.Text(s, text, MathF.Round(size), color) is not { } t) return SKRect.Empty;
        float scale = Math.Min(1f, Math.Min(w / t.W, h / t.H));
        float dw = t.W * scale, dh = t.H * scale;
        float left = x + (w - dw) * align, top = y + (h - dh) / 2;
        s.Draw(t, left, top, dw, dh, alpha: alpha);
        return SKRect.Create(left, top, dw, dh);
    }

    static readonly Dictionary<(string, float, float), IReadOnlyList<string>> _wrapped = new();

    /// <summary>Text broken into lines that fit w at this size, so that long text stays readable (Text alone shrinks it).</summary>
    static IReadOnlyList<string> Wrapped(string text, float size, float w)
    {
        size = MathF.Round(size);
        if (_wrapped.TryGetValue((text, size, w), out var known)) return known;
        using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), size);
        w -= 8; // the margin a drawn text has
        IReadOnlyList<string> lines = font.MeasureText(text) <= w ? new[] { text } : Cards.Wrap(font, text, w);
        if (_wrapped.Count > 200) _wrapped.Clear();
        return _wrapped[(text, size, w + 8)] = lines;
    }

    static void DrawPlayfield(Screen s)
    {
        float w = s.CanvasW, h = s.CanvasH;
        _targets.Clear(); // what the mouse can point at is recorded again as it is drawn (Mouse.cs)
        switch (_view)
        {
            case View.Attract: DrawAttract(s); return;
            case View.Collections or View.Kinds: DrawCollections(s); break;
            default: DrawWheel(s); break;
        }
        DrawBatch(s);
        if (_menus.Count > 0) DrawMenu(s, _menus[^1]);
        if (_toast != null && Now - _toastAt < 6)
        {
            bool error = _toast.StartsWith('!');
            var lines = Wrapped(error ? _toast[1..] : _toast, h * 0.016f, w * 0.94f);
            float lineH = h * 0.025f, barH = h * 0.02f + lines.Count * lineH, y = h * 0.95f - barH; // grows upward
            s.Fill(0, y, w, barH, 0, 0, 0, 215);
            for (int i = 0; i < lines.Count; i++)
                Text(s, lines[i], h * 0.016f, error ? AccentText : SKColors.White, w * 0.03f, y + h * 0.01f + i * lineH, w * 0.94f, lineH);
        }
        if (_problemCount > 0)
        {
            float r = h * 0.03f;
            s.Fill(w - r * 3.2f, h * 0.012f, r * 2.8f, r * 1.3f, Accent.Red, Accent.Green, Accent.Blue, 230);
            Text(s, $"! {_problemCount}", h * 0.02f, SKColors.White, w - r * 3.2f, h * 0.012f, r * 2.8f, r * 1.3f);
        }
        if (_showFps) Text(s, $"{_fps:0} fps", h * 0.009f, new SKColor(90, 90, 90), w * 0.01f, h * 0.005f, w * 0.2f, h * 0.015f, align: 0);
    }

    /// <summary>
    /// How much of the wheel shows, 1 to 0: after WheelFadeSeconds without a button (and no menu open) the wheel, its
    /// text and the darkening fade away over a second, leaving the playfield picture clear. Any button brings it back.
    /// </summary>
    static float WheelShown()
    {
        if (_menus.Count > 0) return 1;
        double idle = Now - Math.Max(_input.LastInput, _hintsAt) - Fixed.WheelFadeSeconds;
        return (float)Math.Clamp(1 - idle, 0, 1);
    }

    /// <summary>Places on each side of the middle one.</summary>
    const int WheelSpan = 5;
    /// <summary>Enough games to fill every place: past the last one the first follows on. Fewer are a row with two ends.</summary>
    static bool WheelGoesRound => _games.Count > 2 * WheelSpan;

    static byte Faded(float shown, int alpha) => (byte)Math.Clamp(alpha * shown, 0, 255);

    static void DrawWheel(Screen s)
    {
        float w = s.CanvasW, h = s.CanvasH;
        var game = Current;
        if (game == null) { DrawFirstStart(s); return; }
        float shown = WheelShown();
        if (MediaOrCard(s, game, MediaTypes.Playfield, s.CanvasW, s.CanvasH) is { } bg)
        {
            s.Draw(bg, 0, 0, w, h, cover: true);
            if (shown > 0) s.Fill(0, 0, w, h, 0, 0, 0, Faded(shown, 175));
        }
        DrawStandings(s, game); // stays when the wheel fades: it belongs to the picture
        if (shown <= 0) return;
        var c = _collections[_col];
        var header = c.Depth > 0 && c.ListId != null && _lib.GetList(c.ListId) is { } parent ? $"{parent.Name}  ›  {c.Name}" : c.Name;

        float baseSize = w * 0.28f, cy = h * 0.70f;
        const int span = WheelSpan;
        // Wheels shrink with distance from the middle; each sits half its own size plus half its neighbour's away, with
        // a gap, so none touches the next. Along(a) is the size covered from the middle out to a (in base sizes).
        const float shrink = 0.22f, smallest = 0.35f, gap = 0.10f;
        const float knee = (1 - smallest) / shrink;
        static float Along(float a) => (a <= knee ? a - shrink / 2 * a * a : knee - shrink / 2 * knee * knee + smallest * (a - knee)) + gap * a;
        // Each game once: a wheel shorter than the 11 places is a row that slides, so no game jumps from side to side.
        int from = WheelGoesRound ? (int)Math.Round(_pos) - span : 0, to = WheelGoesRound ? from + 2 * span : _games.Count - 1;
        for (int idx = from; idx <= to; idx++)
        {
            float off = idx - _pos;
            if (Math.Abs(off) > span) continue;
            int gi = ((idx % _games.Count) + _games.Count) % _games.Count;
            var g = _games[gi];
            float size = baseSize * Math.Max(smallest, 1f - shrink * Math.Abs(off));
            float x = w / 2 + Math.Sign(off) * Along(Math.Abs(off)) * baseSize - size / 2;
            WheelTarget(s, gi, SKRect.Create(x, cy - size / 2, size, size));
            byte alpha = Faded(shown, (int)Math.Clamp(255 - 40 * Math.Abs(off), 60, 255));
            if (Badge(s, g, 512) is { } wt) s.Draw(wt, x, cy - size / 2, size, size, alpha: alpha);
            DrawCompetitionMark(s, g, x, cy - size / 2, size, alpha);
        }
        // The badge carries the game's name, maker and year: under it, the playlist and where in it this game is.
        byte textAlpha = Faded(shown, 255);
        Text(s, header, h * 0.022f, SKColors.White, w * 0.04f, h * 0.815f, w * 0.92f, h * 0.042f, alpha: textAlpha);
        Text(s, $"{_sel + 1} / {_games.Count}", h * 0.015f, Dim, 0, h * 0.862f, w, h * 0.028f, alpha: textAlpha);
        var notes = string.Join("   ·   ", new[] { game.Favorite ? "★ Favorite" : null, _competitions.CanStart(game, DateTime.UtcNow) ? "Competition eligible" : null }.Where(n => n != null));
        Text(s, notes, h * 0.013f, AccentText, 0, h * 0.89f, w, h * 0.022f, alpha: textAlpha);
        // The button hints show for a while when the wheel comes up (start, back from a game), then fade away.
        double hint = Now - _hintsAt;
        if (hint < HintSeconds)
            Text(s, WheelHints(), h * 0.0105f,
                new SKColor(130, 130, 140), 0, h * 0.962f, w, h * 0.02f, alpha: Faded(shown, (int)(255 * Math.Clamp((HintSeconds - hint) / 1.5, 0, 1))));

        double since = Now - _letterAt;
        if (since < 0.9)
        {
            byte a = (byte)(255 * Math.Clamp((0.9 - since) / 0.3, 0, 1));
            float box = w * 0.28f;
            s.Fill((w - box) / 2, h * 0.42f - box / 2, box, box, 0, 0, 0, (byte)(a * 0.8));
            Text(s, _letter.ToString(), box * 0.7f, SKColors.White, (w - box) / 2, h * 0.42f - box / 2, box, box, alpha: a);
        }
    }

    // The two menu levels above the wheel: kinds of game, then the chosen kind's playlists.
    /// <summary>No games yet: where to add them.</summary>
    static void DrawFirstStart(Screen s)
    {
        float w = s.CanvasW, h = s.CanvasH;
        s.Fill(0, 0, w, h, 8, 8, 12, 255);
        Text(s, "Multiball Launcher", h * 0.03f, SKColors.White, 0, h * 0.3f, w, h * 0.05f);
        Text(s, "No games yet", h * 0.02f, Dim, 0, h * 0.37f, w, h * 0.035f);
        if (_companion == null)
        {
            // Games are added in the companion: say so plainly when it is not running, rather than show an address that goes nowhere.
            Text(s, "The companion (where games are added) could not start.", h * 0.015f, AccentText, w * 0.05f, h * 0.45f, w * 0.9f, h * 0.028f);
            Text(s, "Hold Exit (Esc) for the System menu, then Power > Restart Multiball Launcher.", h * 0.012f, Dim, w * 0.05f, h * 0.49f, w * 0.9f, h * 0.025f);
            return;
        }
        Text(s, "On a phone or computer on this network, open", h * 0.015f, Dim, 0, h * 0.45f, w, h * 0.028f);
        if (_settings.Desktop)
        {
            // In a window the address is a link: a click opens the companion in this PC's browser (Mouse.cs).
            var r = Text(s, CompanionAddress(), h * 0.02f, LinkColor, 0, h * 0.485f, w, h * 0.035f);
            if (!r.IsEmpty) s.Fill(r.Left, r.Bottom - h * 0.002f, r.Width, Math.Max(1, h * 0.0015f), LinkColor.Red, LinkColor.Green, LinkColor.Blue, 255);
            _link = new(s, r, Now);
        }
        else Text(s, CompanionAddress(), h * 0.02f, SKColors.White, 0, h * 0.485f, w, h * 0.035f);
        Text(s, "and choose Games → Add a game", h * 0.015f, Dim, 0, h * 0.525f, w, h * 0.028f);
        Text(s, "Hold Exit (Esc) for the System menu: Pair a phone or computer shows a code to scan", h * 0.012f, Dim, w * 0.05f, h * 0.6f, w * 0.9f, h * 0.025f);
    }

    static void DrawCollections(Screen s)
    {
        float w = s.CanvasW, h = s.CanvasH;
        s.Fill(0, 0, w, h, 8, 8, 12, 255);
        bool kinds = _view == View.Kinds;
        bool single = SingleMenu;
        var title = single ? "Lists and playlists" : kinds ? "Choose what to play" : _lib.GetList(_kindList ?? "")?.Name ?? "Playlists";
        Text(s, title, h * 0.026f, SKColors.White, 0, h * 0.05f, w, h * 0.045f);
        if (!kinds && !single) Text(s, "Playlists", h * 0.015f, Dim, 0, h * 0.095f, w, h * 0.025f);
        var rows = MenuEntries();
        float rowH = h * 0.058f, cy = h * 0.5f;
        s.Fill(w * 0.05f, cy - rowH / 2, w * 0.9f, rowH, Accent.Red, Accent.Green, Accent.Blue, 200);
        for (int r = 0; r < rows.Count; r++)
        {
            float y = cy + (r - _colPos) * rowH - rowH / 2;
            if (y < h * 0.13f || y > h * 0.9f) continue;
            var c = _collections[rows[r]];
            bool sel = rows[r] == _colSel;
            ListRowTarget(s, rows[r], SKRect.Create(w * 0.05f, y, w * 0.9f, rowH));
            bool sub = single && c.Depth > 0;
            var name = !kinds && !single && c.Kind == CollectionKind.List ? _lib.Data.Wheel.AllLabel : sub ? "›  " + c.Name : c.Name;
            Text(s, name, h * (sub ? 0.018f : 0.021f), sel ? SKColors.White : sub ? Dim : new SKColor(225, 225, 230), w * (sub ? 0.16f : 0.09f), y + rowH * 0.12f, w * 0.62f, rowH * 0.76f, align: 0);
            Text(s, _lib.GamesIn(c).Count.ToString(), h * 0.016f, sel ? SKColors.White : Dim, w * 0.7f, y + rowH * 0.15f, w * 0.21f, rowH * 0.7f, align: 1);
        }
        Text(s, MenuHints(top: kinds || single), h * 0.0105f,
            new SKColor(110, 110, 120), 0, h * 0.962f, w, h * 0.02f);
    }

    static void DrawMenu(Screen s, Menu m)
    {
        float w = s.CanvasW, h = s.CanvasH;
        float pad = w * 0.05f, oneRow = h * 0.045f, twoRow = h * 0.064f, lineH = h * 0.026f, titleH = h * 0.06f;
        float qrSize = m.Qr == null ? 0 : w * 0.42f, qrGap = m.Qr == null ? 0 : pad * 0.5f;
        _targets.Clear(); // a menu covers what is under it
        float pw = w * 0.84f, titleSize = h * 0.024f;
        // Long text takes more lines; a question (the title of a yes/no menu) is also set a little smaller. Only a menu
        // that would not fit on the screen that way has its lines shrunk instead.
        var title = Wrapped(m.Title, titleSize, pw - 2 * pad);
        if (title.Count > 1) title = Wrapped(m.Title, titleSize = h * 0.019f, pw - 2 * pad);
        titleH += (title.Count - 1) * titleSize * 1.4f;
        var lines = m.CurrentLines.SelectMany(l => Wrapped(l, h * 0.0145f, pw - 2 * pad)).ToList();
        if (titleH + lines.Count * lineH + qrSize + m.Items.Count * twoRow > h * 0.9f) lines = m.CurrentLines.ToList();
        float ph = titleH + lines.Count * lineH + qrSize + qrGap * 2 + m.Items.Sum(i => i.Detail == null ? oneRow : twoRow) + pad * 1.6f;
        float px = (w - pw) / 2, py = (h - ph) / 2;
        s.Fill(0, 0, w, h, 0, 0, 0, 150);
        s.Fill(px, py, pw, ph, 20, 20, 28, 245);
        s.Fill(px, py, pw, h * 0.004f, Accent.Red, Accent.Green, Accent.Blue, 255);
        for (int i = 0; i < title.Count; i++)
            Text(s, title[i], titleSize, SKColors.White, px + pad, py + pad * 0.5f + i * titleSize * 1.4f, pw - 2 * pad, title.Count == 1 ? titleH * 0.8f : titleSize * 1.4f);
        float y = py + pad * 0.5f + titleH;
        foreach (var line in lines)
        {
            Text(s, line, h * 0.0145f, Dim, px + pad, y, pw - 2 * pad, lineH * 0.9f, align: 0);
            y += lineH;
        }
        if (lines.Count > 0) y += pad * 0.3f;
        if (m.Qr is { } qr)
        {
            y += qrGap;
            int n = qr.GetLength(0);
            float cell = MathF.Floor(qrSize / n), size = cell * n, qx = MathF.Round((w - size) / 2), qy = MathF.Round(y + (qrSize - size) / 2);
            s.Fill(qx, qy, size, size, 255, 255, 255, 255);
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                {
                    if (!qr[r, c]) continue;
                    int run = 1;
                    while (c + run < n && qr[r, c + run]) run++;
                    s.Fill(qx + c * cell, qy + r * cell, run * cell, cell, 0, 0, 0, 255);
                    c += run - 1;
                }
            y += qrSize + qrGap;
        }
        for (int i = 0; i < m.Items.Count; i++)
        {
            var item = m.Items[i];
            bool sel = i == m.Selected;
            float rowH = item.Detail == null ? oneRow : twoRow;
            if (sel) s.Fill(px + pad * 0.5f, y, pw - pad, rowH * 0.92f, Accent.Red, Accent.Green, Accent.Blue, 220);
            MenuRowTarget(s, m, i, SKRect.Create(px + pad * 0.5f, y, pw - pad, rowH * 0.92f));
            var color = !item.Enabled ? new SKColor(90, 90, 95) : sel ? SKColors.White : new SKColor(220, 220, 225);
            Text(s, item.Label(), h * 0.019f, color, px + pad, y + oneRow * (item.Detail == null ? 0.1f : 0.02f), pw - 2 * pad, oneRow * 0.72f, align: 0);
            if (item.Detail != null) Text(s, item.Detail(), h * 0.0155f, sel ? SKColors.White : Dim, px + pad, y + oneRow * 0.7f, pw - 2 * pad, oneRow * 0.55f, align: 0);
            y += rowH;
        }
    }

    static void DrawAttract(Screen s)
    {
        float w = s.CanvasW, h = s.CanvasH;
        float fade = (float)Math.Clamp((Now - _attractAt) / 1.5, 0, 1);
        if (_attractPrev != null && fade < 1 && MediaOrCard(s, _attractPrev, MediaTypes.Playfield, s.CanvasW, s.CanvasH) is { } prev)
            s.Draw(prev, 0, 0, w, h, cover: true);
        if (_attractGame != null && MediaOrCard(s, _attractGame, MediaTypes.Playfield, s.CanvasW, s.CanvasH) is { } cur)
            s.Draw(cur, 0, 0, w, h, cover: true, alpha: (byte)(255 * fade));
        s.Fill(0, 0, w, h, 0, 0, 0, Fixed.AttractDim);
        // Nothing on top but a running competition's standings: just each game's playfield, fading from one to the next.
        DrawStandings(s, _attractGame, (byte)(255 * fade));
    }

    static void DrawSide(Screen s)
    {
        string type = s.Role == Role.Backglass ? MediaTypes.Backglass : MediaTypes.ScoreDisplay;
        Game? game = _view switch { View.Attract => _attractGame, View.Collections or View.Kinds => null, _ => Current };
        Tex? t;
        if (game != null) t = MediaOrCard(s, game, type, s.CanvasW, s.CanvasH);
        else if (_collections.Count == 0) t = null; // no games yet: the playfield says what to do, the others stay dark
        else
        {
            var c = _collections[Math.Clamp(_colSel, 0, _collections.Count - 1)];
            int count = _lib.GamesIn(c).Count;
            int cw = s.CanvasW, ch = s.CanvasH;
            t = _images.Make(s, $"colcard|{type}|{c.Id}|{count}", () => Cards.Screen(cw, ch, c.Name, $"{count} games", null, type == MediaTypes.ScoreDisplay));
        }
        if (t != null) s.Draw(t, 0, 0, s.CanvasW, s.CanvasH);
    }
}
