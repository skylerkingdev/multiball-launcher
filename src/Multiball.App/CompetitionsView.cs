using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Multiball.Core;
using Multiball.Launch;
using Multiball.Web;
using SkiaSharp;

namespace Multiball.App;

// Competitions from PinBot, when it is on this PC: a Competitions playlist, a mark on the table's wheel, the standings
// over its picture, and starting or ending a challenge from the options. Multiball reads PinBot's file and runs its
// "challenge" command; nothing here shows, or is needed, without PinBot.
static partial class Program
{
    static string PinBotFolder => Environment.GetEnvironmentVariable("PINBOT_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PinBot");

    static Competitions _competitions = Competitions.None;
    static DateTime _competitionsWritten;
    static double _competitionsAt = double.NegativeInfinity;

    /// <summary>Reads PinBot's file when it changed. True: another set of tables has a competition now (also as time passes).</summary>
    static bool ReadCompetitions()
    {
        try
        {
            var file = new FileInfo(Path.Combine(PinBotFolder, "competitions.json"));
            var written = file.Exists ? file.LastWriteTimeUtc : default;
            if (written != _competitionsWritten)
            {
                _competitions = file.Exists ? Competitions.Parse(File.ReadAllText(file.FullName)) : Competitions.None;
                _competitionsWritten = written;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // being replaced this instant: next time
        var now = _competitions.Games(_lib.Data.Games, DateTime.UtcNow);
        if (now.SetEquals(_lib.Competing)) return false;
        _lib.Competing = now;
        return true;
    }

    /// <summary>For the companion: read again each time, since the wheel does not look while a game runs.</summary>
    static CompetitionsDto CompetitionsHere()
    {
        var file = Path.Combine(PinBotFolder, "competitions.json");
        if (!File.Exists(file)) return new(false, []);
        var all = _competitions;
        try { all = Competitions.Parse(File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // being replaced this instant: what was read last
        var now = DateTime.UtcNow;
        return new(true, [.. all.Shown(now).Select(c => new CompetitionDto(c.Id, c.Kind, c.Title, !c.Running(now),
            c.Running(now) ? Competitions.TimeLeft(c.EndsUtc, now) : Competitions.Ended(c.EndsUtc, now), c.Players,
            [.. _lib.Data.Games.Where(g => g.File is { } f && c.Tables.Contains(f, StringComparer.OrdinalIgnoreCase)).Select(g => new GameRef(g.Id, g.Name))],
            [.. Competitions.Rows(c).Select(r => new StandingDto(r.Rank, r.Name, r.Score, r.Mine))]))]);
    }

    /// <summary>Every frame of the wheel: looks every two seconds, so a score just played shows once PinBot has its new place.</summary>
    static void TickCompetitions()
    {
        if (_hidden || _launcher.State != LaunchState.Idle) return;
        if (_pinBotSays is { } say) { _pinBotSays = null; say(); }
        if (Now - _competitionsAt < 2) return;
        _competitionsAt = Now;
        if (ReadCompetitions()) Refresh();
    }

    /// <summary>
    /// PinBot is set up on this PC but not running (someone who plays now and then may keep it from starting with
    /// Windows): it is started as Windows would, minimized, and stays when the wheel closes.
    /// </summary>
    static void StartPinBot()
    {
        try
        {
            // PinBot's own shortcut: there from its setup until it is removed
            var shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "PinBot.lnk");
            if (!File.Exists(shortcut)) return;
            if (Mutex.TryOpenExisting(@"Local\PinBot.watch", out var running)) { running.Dispose(); return; }
            Process.Start(new ProcessStartInfo(shortcut) { UseShellExecute = true })?.Dispose();
            Log.Info("PinBot was not running: started");
        }
        catch (Exception e) { Log.Warn($"PinBot not started: {e.Message}"); }
    }

    // ---------------------------------------------------------------- challenges

    static void AddChallengeItems(Game game, List<MenuItem> items)
    {
        var now = DateTime.UtcNow;
        if (_competitions.On(game, now) is { } running)
        {
            if (running.Mine)
                items.Add(new("End your challenge", () => _menus.Add(Menu.Confirm($"End your challenge on {game.Name} now?", "Yes, end it",
                    () => AskPinBot(["end", $"{running.Id}"])))));
        }
        else if (_competitions.CanStart(game, now))
            items.Add(new("Start a challenge", () => _menus.Add(new Menu("Start a challenge: how long?",
                _competitions.Hours.Select(h => new MenuItem(Competitions.Length(h), () => _menus.Add(Menu.Confirm(
                    $"Start a challenge on {game.Name} for {Competitions.Length(h)}? PinBot posts it in Discord, and everyone can play.", "Yes, start it",
                    () => AskPinBot(["start", game.File!, $"{h}"]))))).Append(new("Back", null))))));
    }

    /// <summary>PinBot's answer, shown once the wheel is there: a game may have been started before it came.</summary>
    static Action? _pinBotSays;

    sealed record PinBotAnswer(bool Ok, string? Message, bool Ask);

    /// <summary>Runs PinBot's challenge command in the background and shows its answer; a question gets a yes/no menu.</summary>
    static void AskPinBot(string[] args)
    {
        _menus.Clear();
        Toast("Asking PinBot…", error: false);
        _ = Task.Run(async () =>
        {
            PinBotAnswer? answer = null;
            try
            {
                var start = new ProcessStartInfo(Path.Combine(PinBotFolder, "pinbot.exe"))
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
                start.ArgumentList.Add("challenge");
                foreach (var a in args) start.ArgumentList.Add(a);
                using var p = Process.Start(start)!;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try { answer = JsonSerializer.Deserialize<PinBotAnswer>(await p.StandardOutput.ReadToEndAsync(timeout.Token), JsonSerializerOptions.Web); }
                finally { if (!p.HasExited && timeout.IsCancellationRequested) p.Kill(); }
            }
            catch (Exception e) { Log.Warn($"PinBot challenge: {e.Message}"); }
            await _main.Run(() =>
            {
                Log.Info($"PinBot challenge {args[0]}: {(answer == null ? "no answer" : answer.Message)}");
                _pinBotSays = answer is { Ask: true, Message: { } question }
                    ? () => { _toast = null; _menus.Add(Menu.Confirm(question, "Yes, start it", () => AskPinBot([.. args, "--anyway"]))); }
                    : () => Toast(answer?.Message ?? "PinBot did not answer. Try again in a moment.", error: answer is not { Ok: true });
            });
        });
    }

    // ---------------------------------------------------------------- drawing

    const int StandingsRows = 10; // more scroll
    static (string Game, long Competition)? _standingsOf;
    static double _standingsAt;
    static bool _standingsMove; // a scrolling list is no still picture

    /// <summary>
    /// The standings over the table's picture: what runs, how long still, and everyone's best score, with this cabinet's
    /// own marked. A long list scrolls slowly by itself. For a day after the end, the final ones.
    /// </summary>
    static void DrawStandings(Screen s, Game? game, byte alpha = 255)
    {
        _standingsMove = false;
        var now = DateTime.UtcNow;
        if (game == null || _batch != null || (_competitions.On(game, now) ?? _competitions.EndedOn(game, now)) is not { } c) { _standingsOf = null; return; }
        if (_standingsOf != (game.Id, c.Id)) (_standingsOf, _standingsAt) = ((game.Id, c.Id), Now); // another table: from the top
        bool over = c.EndsUtc <= now;
        float w = s.CanvasW, h = s.CanvasH;
        var rows = Competitions.Rows(c).ToList();
        float x = w * 0.08f, y = h * 0.06f, bw = w * 0.84f, pad = w * 0.035f, headH = h * 0.034f, rowH = h * 0.027f;
        s.Fill(x, y, bw, headH + Math.Clamp(rows.Count, 1, StandingsRows) * rowH + pad * 1.6f, 0, 0, 0, (byte)(alpha * 0.72));
        float left = x + pad, inner = bw - 2 * pad, top = y + pad * 0.6f;
        Text(s, over ? $"{c.Kind}: final" : c.Kind, h * 0.019f, SKColors.White, left, top, inner * 0.62f, headH * 0.85f, align: 0, alpha: alpha);
        Text(s, over ? Competitions.Ended(c.EndsUtc, now) : Competitions.TimeLeft(c.EndsUtc, now), h * 0.016f, Cards.MarkColor, left + inner * 0.62f, top, inner * 0.38f, headH * 0.85f, align: 1, alpha: alpha);
        top += headH + pad * 0.2f;
        if (rows.Count == 0) Text(s, "No scores yet: be the first", h * 0.015f, Dim, left, top, inner, rowH * 0.9f, align: 0, alpha: alpha);
        _standingsMove = rows.Count > StandingsRows;
        float moved = Competitions.Scrolled(Now - _standingsAt, rows.Count, StandingsRows);
        if (_standingsMove) s.Clip(x, top, bw, StandingsRows * rowH);
        top -= moved * rowH;
        for (int i = 0; i < rows.Count; i++, top += rowH)
        {
            if (i <= moved - 1 || i >= moved + StandingsRows) continue; // out of the window
            var (rank, name, score, mine) = rows[i];
            var color = mine ? Cards.MarkColor : new SKColor(225, 225, 230);
            Text(s, rank, h * 0.016f, color, left, top, inner * 0.09f, rowH * 0.9f, align: 0, alpha: alpha);
            Text(s, name, h * 0.016f, color, left + inner * 0.1f, top, inner * 0.46f, rowH * 0.9f, align: 0, alpha: alpha);
            Text(s, score, h * 0.016f, color, left + inner * 0.58f, top, inner * 0.42f, rowH * 0.9f, align: 1, alpha: alpha);
        }
        if (_standingsMove) s.Unclip();
    }

    /// <summary>The mark on a wheel whose table has a competition: PinBot's face, at the badge's top right.</summary>
    static void DrawCompetitionMark(Screen s, Game g, float x, float y, float size, byte alpha)
    {
        if (!_lib.Competing.Contains(g.Id) || _images.Make(s, "competition-mark", () => Cards.CompetitionMark(160)) is not { } mark) return;
        float m = size * 0.3f;
        s.Draw(mark, x + size * 0.72f, y - size * 0.02f, m, m, alpha: alpha);
    }
}