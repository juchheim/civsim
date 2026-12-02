using CivSim.Sim.Politics;
using CivSim.Sim.Research;

namespace CivSim.Sim.View;

public sealed partial class FrameBuilder
{
    /// <summary>Fills the Dominion block from the match's clock (docs/MVP/43 §8.1a). Nothing is hidden: the whole world is told when a civilization nears or holds the land.</summary>
    private void FillDominion(MatchModel match, MatchFrame target)
    {
        DominionFrame d = target.Dominion;
        DominionClock? clock = match.Dominion;
        d.Active = clock is not null;
        d.Leader = -1; d.LeaderBasisPoints = 0; d.RunnerUpBasisPoints = 0; d.WarningMask = 0;
        d.ClockCiv = -1; d.ClockSeasons = 0; d.ClockStartSeason = -1; d.Winner = -1; d.WinSeason = -1; d.WinnerRunStartSeason = -1;
        if (clock is null) return;
        DominionClock.Standing(match.Politics.Territory, _civs, out d.Leader, out d.LeaderBasisPoints, out d.RunnerUpBasisPoints);
        for (int c = 0; c < _civs; c++)
            if (match.Politics.Territory.ShareBasisPoints(c) >= DominionClock.WarningShareBasisPoints) d.WarningMask |= 1 << c;
        d.ClockCiv = clock.Leader; d.ClockSeasons = clock.ClockSeasons; d.ClockStartSeason = clock.StartSeason;
        d.Winner = clock.Winner; d.WinSeason = clock.WinSeason; d.WinnerRunStartSeason = clock.WinnerRunStartSeason;
    }
}
