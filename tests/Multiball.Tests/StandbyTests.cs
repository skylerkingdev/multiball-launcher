using Multiball.Launch;

namespace Multiball.Tests;

public class StandbyTests
{
    static Standby Behind()
    {
        var s = new Standby();
        s.Step(0, covered: true, inFront: false, gameHasWindow: true);
        Assert.Equal(StandbyStep.PutBehind, s.Step(5, covered: true, inFront: false, gameHasWindow: true));
        return s;
    }

    [Fact]
    public void Waits_until_the_game_has_covered_the_screen_for_a_while()
    {
        var s = new Standby();
        Assert.Equal(StandbyStep.None, s.Step(0, true, false, true));
        Assert.Equal(StandbyStep.None, s.Step(4.9, true, false, true));
        Assert.Equal(StandbyStep.None, s.Step(5, false, false, true)); // another window of the game: start counting again
        Assert.Equal(StandbyStep.None, s.Step(6, true, false, true));
        Assert.Equal(StandbyStep.None, s.Step(10.9, true, false, true));
        Assert.Equal(StandbyStep.PutBehind, s.Step(11, true, false, true));
        Assert.Equal(StandbyStep.None, s.Step(12, true, false, true)); // once
    }

    [Fact]
    public void Never_behind_a_game_that_does_not_cover_the_screen()
    {
        var s = new Standby();
        for (int t = 0; t < 60; t++) Assert.Equal(StandbyStep.None, s.Step(t, false, false, true));
    }

    [Fact]
    public void Stays_in_front_when_the_game_has_no_window_left()
    {
        var s = Behind();
        for (int t = 6; t < 60; t++) Assert.Equal(StandbyStep.None, s.Step(t, false, true, false));
    }

    [Fact]
    public void Steps_away_when_it_comes_in_front_of_a_game_that_goes_on()
    {
        var s = Behind();
        Assert.Equal(StandbyStep.None, s.Step(6, false, true, true));
        Assert.Equal(StandbyStep.None, s.Step(6.9, false, true, true));
        Assert.Equal(StandbyStep.TakeAway, s.Step(7, false, true, true));
        Assert.False(s.Behind);
        Assert.Equal(StandbyStep.None, s.Step(8, true, false, true)); // and settles again first
        Assert.Equal(StandbyStep.PutBehind, s.Step(13, true, false, true));
    }

    [Fact]
    public void Another_program_in_front_changes_nothing()
    {
        var s = Behind();
        for (int t = 6; t < 60; t++) Assert.Equal(StandbyStep.None, s.Step(t, false, false, true));
        Assert.True(s.Behind);
    }
}
