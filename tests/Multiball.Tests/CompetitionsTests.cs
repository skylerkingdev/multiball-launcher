using Multiball.Core;

namespace Multiball.Tests;

/// <summary>PinBot's competitions.json: what the wheel shows of it.</summary>
public class CompetitionsTests
{
    static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    const string File = """
        {
          "format": 1, "somethingNew": true, "hours": [1, 24, 168],
          "competitions": [
            { "id": 52, "title": "AFM", "weekly": true, "mine": false, "startsUtc": "2026-12-22T00:00:00Z", "endsUtc": "2026-12-25T12:00:00Z", "players": 7,
              "top": [ { "rank": 1, "name": "Bob", "score": 1234567890 }, { "rank": 2, "name": "Ävery", "score": 900 } ],
              "me": { "rank": 6, "name": "Sky", "score": 100 }, "tables": [ "C:\\T\\AFM\\AFM.vpx" ] },
            { "id": 53, "title": "TZ", "weekly": false, "mine": true, "startsUtc": "2026-12-22T00:00:00Z", "endsUtc": "2026-12-23T11:59:00Z", "players": 0,
              "top": [], "me": null, "tables": [ "C:\\T\\TZ.vpx" ] }
          ],
          "tables": { "C:\\T\\AFM\\AFM.vpx": "afm_113b", "C:\\T\\TZ.vpx": "tz_94h" }
        }
        """;

    static Library Make()
    {
        var lib = new Library(new LibraryData(), new StatsData());
        lib.Data.Lists.Add(new GameList { Id = "vpx", Name = "Visual Pinball X", Recipe = "r" });
        lib.Data.Lists.Add(new GameList { Id = "fx", Name = "Pinball FX", Recipe = "r" });
        lib.Data.Games.AddRange(new[]
        {
            new Game { Id = "afm", List = "vpx", Name = "Attack from Mars", File = @"c:\t\afm\AFM.vpx" },
            new Game { Id = "tz", List = "vpx", Name = "Twilight Zone", File = @"C:\T\TZ.vpx" },
            new Game { Id = "em", List = "vpx", Name = "An EM", File = @"C:\T\EM.vpx" },
            new Game { Id = "fx1", List = "fx", Name = "Attack from Mars" },
        });
        return lib;
    }

    [Fact]
    public void Tables_with_a_running_competition_make_a_playlist_that_goes_with_the_last_one()
    {
        var lib = Make();
        var c = Competitions.Parse(File);
        lib.Competing = c.Games(lib.Data.Games, Now);
        var list = Assert.Single(lib.Collections(), x => x.Kind == CollectionKind.Competitions);
        Assert.Equal(("Competitions", "vpx", 1), (list.Name, list.ListId, list.Depth));
        Assert.Equal(["afm"], lib.GamesIn(list).Select(g => g.Id));

        lib.Competing = c.Games(lib.Data.Games, Now.AddDays(3)); // over, whether or not the file was written again
        Assert.DoesNotContain(lib.Collections(), x => x.Kind == CollectionKind.Competitions);
        lib.Competing = c.Games(lib.Data.Games, Now.AddDays(-1)); // both
        Assert.Equal(["afm", "tz"], lib.GamesIn(lib.Collections().Single(x => x.Kind == CollectionKind.Competitions)).Select(g => g.Id));
    }

    [Fact]
    public void Everything_shown_is_what_runs_then_what_just_ended_with_scores()
    {
        var c = Competitions.Parse(File);
        Assert.Equal([52L], c.Shown(Now).Select(x => x.Id)); // the ended challenge nobody played is left out
        Assert.Equal([53L, 52L], c.Shown(Now.AddMinutes(-2)).Select(x => x.Id)); // both run: the first to end first
        Assert.Equal([52L], c.Shown(Now.AddDays(2.5)).Select(x => x.Id)); // over since half a day
        Assert.Empty(c.Shown(Now.AddDays(4)));
        Assert.Empty(Competitions.None.Shown(Now));
    }

    [Fact]
    public void Standings_show_the_best_and_the_players_own_place()
    {
        var games = Make().Data.Games;
        var c = Competitions.Parse(File);
        var on = c.On(games[0], Now)!;
        Assert.Equal("Weekly competition", on.Kind);
        Assert.Equal([("1", "Bob", "1,234,567,890", false), ("2", "Ävery", "900", false), ("6", "Sky", "100", true)], Competitions.Rows(on));
        Assert.Equal([("1", "Bob", "1,234,567,890", true), ("2", "Ävery", "900", false)], Competitions.Rows(on with { Me = on.Top[0] }));

        // a challenge only where PinBot can score the table and nothing runs on it
        Assert.Equal([false, true, false, false], games.Select(g => c.CanStart(g, Now)));
        Assert.Null(c.On(games[3], Now));
    }

    [Fact]
    public void Every_line_of_the_cabinets_member_is_marked()
    {
        var on = Competitions.Parse(File.Replace("\"score\": 900 }", "\"score\": 900, \"mine\": true }")).On(Make().Data.Games[0], Now)!;
        Assert.Equal([false, true, true], Competitions.Rows(on).Select(r => r.Mine));
    }

    [Theory]
    [InlineData(100, 10, 0), InlineData(3, 14, 0), InlineData(4, 14, 0), InlineData(6, 14, 1), InlineData(12, 14, 4), InlineData(15.9, 14, 4), InlineData(16.5, 14, 2), InlineData(17, 14, 0), InlineData(23, 14, 1)]
    public void A_long_list_scrolls_down_waits_and_returns(double seconds, int rows, float moved) =>
        Assert.Equal(moved, Competitions.Scrolled(seconds, rows, 10), 0.001f);

    [Fact]
    public void Final_standings_show_for_a_day_until_something_new_runs_on_the_table()
    {
        var games = Make().Data.Games;
        var c = Competitions.Parse(File);
        var end = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        Assert.Null(c.EndedOn(games[0], end.AddSeconds(-1)));
        Assert.Equal(52, c.EndedOn(games[0], end)!.Id);
        Assert.Null(c.On(games[0], end));
        Assert.True(c.CanStart(games[0], end));
        Assert.NotNull(c.EndedOn(games[0], end.AddHours(23)));
        Assert.Null(c.EndedOn(games[0], end.AddDays(1)));
        Assert.Null(c.EndedOn(games[1], Now)); // nobody played
        Assert.Null(c.EndedOn(games[3], end));

        var again = Competitions.Parse(File.Replace("\"tables\": [ \"C:\\\\T\\\\TZ.vpx\" ]", "\"tables\": [ \"C:\\\\T\\\\AFM\\\\AFM.vpx\" ]")
            .Replace("\"2026-12-23T11:59:00Z\"", "\"2026-12-26T00:00:00Z\""));
        Assert.Equal(53, again.On(games[0], end)!.Id); // the new one's standings, not the old one's
        Assert.Null(again.EndedOn(games[0], end));
    }

    [Theory]
    [InlineData(0.5, "just ended"), InlineData(1, "ended 1 min ago"), InlineData(119, "ended 119 min ago"), InlineData(23 * 60, "ended 23 hours ago")]
    public void The_time_since_the_end_is_said_in_one_unit(double minutes, string expected) => Assert.Equal(expected, Competitions.Ended(Now.AddMinutes(-minutes), Now));

    [Theory]
    [InlineData(72 * 60, "3 days left"), InlineData(48 * 60 - 1, "47 hours left"), InlineData(120, "2 hours left"), InlineData(119, "119 min left"),
     InlineData(1, "1 min left"), InlineData(0.5, "ends in a moment")]
    public void Time_left_is_said_in_one_unit(double minutes, string expected) => Assert.Equal(expected, Competitions.TimeLeft(Now.AddMinutes(minutes), Now));

    [Theory]
    [InlineData(1, "1 hour"), InlineData(4, "4 hours"), InlineData(24, "1 day"), InlineData(168, "7 days")]
    public void Lengths_are_said_in_words(int hours, string expected) => Assert.Equal(expected, Competitions.Length(hours));

    [Theory]
    [InlineData(""), InlineData("[]"), InlineData("null"), InlineData("{"), InlineData("{}"), InlineData("""{"format":2,"hours":[1]}"""), InlineData("""{"format":1,"competitions":[null,{"id":1}],"tables":null}"""),
     InlineData("""{"format":1,"competitions":[{"title":"x","startsUtc":"2026-12-22T00:00:00Z","endsUtc":"2027-01-01T00:00:00Z","top":[null],"tables":["C:\\T\\TZ.vpx"]}]}""")]
    public void A_file_it_cannot_use_shows_nothing(string text)
    {
        var c = Competitions.Parse(text);
        Assert.All(Make().Data.Games, g => { Assert.Null(c.On(g, Now)); Assert.False(c.CanStart(g, Now)); });
    }
}