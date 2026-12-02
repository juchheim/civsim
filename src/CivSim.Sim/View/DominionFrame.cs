namespace CivSim.Sim.View;

/// <summary>
/// The Dominion victory as everyone sees it (docs/MVP/43 §8.1a; M14 WP-E7-4). Public information, the same for every viewer: shares of land are already
/// on the frame (<see cref="MatchFrame.CivLandBasisPoints"/>, of all habitable land). Inactive outside the Industry chapter.
/// </summary>
public sealed class DominionFrame
{
    public bool Active;
    /// <summary>The largest civilization now (-1 if none owns land), its share and the runner-up's, in basis points of all habitable land.</summary>
    public int Leader = -1, LeaderBasisPoints, RunnerUpBasisPoints;
    /// <summary>Bit <c>c</c> set while civilization <c>c</c> holds at least 40%: the public warning is up for it.</summary>
    public int WarningMask;
    /// <summary>The civilization whose five-year clock is running (-1 when none), seasons run of <see cref="WinSeasons"/>, and the season it began.</summary>
    public int ClockCiv = -1, ClockSeasons, ClockStartSeason = -1;
    /// <summary>A civilization has won by Dominion: the winner (-1 otherwise), the season whose end completed its clock and the season its run began.</summary>
    public int Winner = -1, WinSeason = -1, WinnerRunStartSeason = -1;

    public const int WinSeasons = Politics.DominionClock.WinSeasons;
    public const int QualifyBasisPoints = Politics.DominionClock.QualifyShareBasisPoints;
    public const int WarningBasisPoints = Politics.DominionClock.WarningShareBasisPoints;

    /// <summary>Years (rounded up) until the running clock completes if the leader keeps qualifying; 0 with no clock.</summary>
    public int YearsLeft => ClockCiv < 0 ? 0 : (WinSeasons - ClockSeasons + 3) / 4;
    /// <summary>The share the runner-up must pass to break a running clock: more than half the leader's.</summary>
    public int BreakRunnerUpBasisPoints => LeaderBasisPoints / Politics.DominionClock.RunnerUpMultiple;
}
