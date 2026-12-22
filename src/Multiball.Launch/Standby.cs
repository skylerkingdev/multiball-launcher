namespace Multiball.Launch;

public enum StandbyStep { None, PutBehind, TakeAway }

/// <summary>
/// When the wheel's black playfield window waits right behind a running game, so that Windows lands on it when the
/// game's window goes. With nothing of ours there Windows brings up the desktop, and with it a taskbar that hides
/// itself, until the wheel is back.
/// Only behind a game that has covered the screen for a while: while a game still starts, its windows come and go
/// and focus must stay among them. Should our window come to the front while the game still has one, it steps away.
/// </summary>
public sealed class Standby
{
    public const double SettleSeconds = 5, FrontSeconds = 1;

    double? _coveredSince, _frontSince;
    public bool Behind { get; private set; }

    /// <summary>A game starts or has ended: our window is no longer (or not yet) behind one.</summary>
    public void Reset() { Behind = false; _coveredSince = _frontSince = null; }

    /// <param name="now">Seconds on any steady clock.</param>
    /// <param name="covered">The game is in front and one of its windows covers the playfield screen.</param>
    /// <param name="inFront">Our own window is the one in front.</param>
    /// <param name="gameHasWindow">The game still has a visible window.</param>
    public StandbyStep Step(double now, bool covered, bool inFront, bool gameHasWindow)
    {
        if (!Behind)
        {
            if (!covered) { _coveredSince = null; return StandbyStep.None; }
            _coveredSince ??= now;
            if (now - _coveredSince < SettleSeconds) return StandbyStep.None;
            Behind = true;
            _frontSince = null;
            return StandbyStep.PutBehind;
        }
        if (!inFront || !gameHasWindow) { _frontSince = null; return StandbyStep.None; }
        _frontSince ??= now;
        if (now - _frontSince < FrontSeconds) return StandbyStep.None;
        Reset();
        return StandbyStep.TakeAway;
    }
}
