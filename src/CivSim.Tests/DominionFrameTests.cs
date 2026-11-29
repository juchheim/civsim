using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>The Dominion block of the view frame (M14 WP-E7-4, docs/MVP/43 §8.1a): public, the same for every viewer, inactive outside the Industry chapter.</summary>
public sealed class DominionFrameTests
{
    private const ulong Seed = 20261024;
    private static readonly System.Lazy<GeneratedWorld> World = new(() => WorldGenerator.Generate(Seed));
    private static readonly EconomyArchetype[] Balanced =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };

    private static MatchModel Match(ChapterRules rules) => MatchModel.Create(Seed, TestPack.Pack, World.Value, Balanced, default, rules: rules);

    private static MatchFrame Frame(MatchModel match, int viewer)
    {
        var frame = new MatchFrame();
        new FrameBuilder(match, viewer).Build(match, frame);
        return frame;
    }

    [Fact]
    public void The_block_is_inactive_in_every_older_chapter_and_active_in_Industry()
    {
        foreach (ChapterRules rules in new[] { ChapterRules.Bronze, ChapterRules.Iron, ChapterRules.Fief, ChapterRules.Discovery })
        {
            MatchModel older = Match(rules);
            new SimRunner(older).Advance(5);
            DominionFrame f = Frame(older, 0).Dominion;
            Assert.False(f.Active);
            Assert.Equal(-1, f.ClockCiv);
            Assert.Equal(0, f.WarningMask);
        }
        MatchModel match = Match(ChapterRules.Industry);
        new SimRunner(match).Advance(5);
        DominionFrame d = Frame(match, 0).Dominion;
        Assert.True(d.Active);
        Assert.Equal(-1, d.Winner);
        Assert.Equal(0, d.YearsLeft);
    }

    [Fact]
    public void A_running_clock_and_a_win_reach_the_frame_the_same_for_every_viewer()
    {
        MatchModel match = Match(ChapterRules.Industry);
        new SimRunner(match).Advance(5);
        for (int season = 40; season < 47; season++) match.Dominion!.OnSeasonEnd(new[] { 5400, 2000, 1000, 500 }, season);
        foreach (int viewer in new[] { -1, 0, 2 })
        {
            DominionFrame d = Frame(match, viewer).Dominion;
            Assert.Equal((0, 7, 40), (d.ClockCiv, d.ClockSeasons, d.ClockStartSeason));
            Assert.Equal(4, d.YearsLeft);                 // 13 seasons left, rounded up to whole years
            Assert.Equal(-1, d.Winner);
        }
        for (int season = 47; season < 60; season++) match.Dominion!.OnSeasonEnd(new[] { 5400, 2000, 1000, 500 }, season);
        DominionFrame won = Frame(match, 1).Dominion;
        Assert.Equal((0, 59, 40), (won.Winner, won.WinSeason, won.WinnerRunStartSeason));
        Assert.Equal(MatchEndReason.Dominion, match.EndOfMatch(1).Reason);
    }

    [Fact]
    public void The_break_threshold_is_half_the_leaders_share()
    {
        var d = new DominionFrame { Active = true, Leader = 0, LeaderBasisPoints = 5200, RunnerUpBasisPoints = 2000 };
        Assert.Equal(2600, d.BreakRunnerUpBasisPoints);   // the doc's example: against a leader on 52% a runner-up above 26% breaks it
    }
}
