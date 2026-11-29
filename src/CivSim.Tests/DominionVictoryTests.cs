using System;
using System.IO;
using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;

namespace CivSim.Tests;

/// <summary>
/// The Dominion victory (docs/MVP/01 §7.2, docs/MVP/43 §8.1a; M14 WP-E7-4): at least 50% of habitable land and at least twice the runner-up for 20
/// consecutive season ends, a public warning at 40%, any civilization's win ends the match for everyone, and only the Industry chapter has it.
/// </summary>
public class DominionVictoryTests
{
    private const int Season = ResearchSystem.SeasonTicks;

    private static int[] Shares(params int[] bp) => bp;

    // ---- the qualifying test --------------------------------------------------------------------------

    [Theory]
    [InlineData(4999, 0, false)]     // just under half
    [InlineData(5000, 0, true)]      // exactly half, no rival
    [InlineData(5000, 2500, true)]   // exactly twice the runner-up
    [InlineData(5000, 2501, false)]  // a hair over half the leader's share breaks it
    [InlineData(5200, 2600, true)]   // the doc's example: a leader on 52% is broken by a runner-up above 26%
    [InlineData(5200, 2601, false)]
    [InlineData(9000, 4500, true)]
    [InlineData(9000, 4501, false)]
    public void Qualifies_needs_half_the_land_and_twice_the_runner_up(int leader, int runnerUp, bool expected)
        => Assert.Equal(expected, DominionClock.Qualifies(leader, runnerUp));

    [Fact]
    public void Standing_picks_the_largest_civilization_and_the_next_largest_and_gives_ties_to_the_lower_id()
    {
        DominionClock.Standing(Shares(1000, 5200, 2600, 100), out int leader, out int share, out int runner);
        Assert.Equal((1, 5200, 2600), (leader, share, runner));
        DominionClock.Standing(Shares(3000, 3000, 100, 0), out leader, out share, out runner);
        Assert.Equal((0, 3000, 3000), (leader, share, runner)); // a tie: the runner-up equals the leader, so 2x can never hold
        DominionClock.Standing(Shares(0, 0, 0, 0), out leader, out share, out runner);
        Assert.Equal(-1, leader);
    }

    [Fact]
    public void Free_Folk_and_unclaimed_land_are_in_the_denominator_but_never_the_runner_up()
    {
        // Shares are of ALL habitable land, so a leader on 52% with every rival on 5% has the rest as unclaimed or Free Folk land.
        var clock = new DominionClock(4);
        clock.OnSeasonEnd(Shares(5200, 500, 300, 200), 0);
        Assert.Equal(1, clock.ClockSeasons);
        Assert.Equal(0, clock.Leader);
    }

    // ---- the clock ------------------------------------------------------------------------------------

    [Fact]
    public void Twenty_consecutive_qualifying_season_ends_win_and_nineteen_do_not()
    {
        var clock = new DominionClock(4);
        for (int season = 100; season < 119; season++)
        {
            clock.OnSeasonEnd(Shares(5400, 2000, 1000, 500), season);
            Assert.False(clock.HasWinner);
        }
        Assert.Equal(19, clock.ClockSeasons);
        Assert.Equal(1, clock.SeasonsLeft);
        Assert.Equal(100, clock.StartSeason);

        clock.OnSeasonEnd(Shares(5400, 2000, 1000, 500), 119);
        Assert.True(clock.HasWinner);
        Assert.Equal((0, 119, 100), (clock.Winner, clock.WinSeason, clock.WinnerRunStartSeason));
        Assert.Equal(DominionEventKind.Won, clock.LastEvents[^1].Kind);
        Assert.Equal(0, clock.SeasonsLeft);

        // Once won, the clock is final: later seasons change nothing.
        clock.OnSeasonEnd(Shares(0, 9000, 0, 0), 120);
        Assert.Equal((0, 119), (clock.Winner, clock.WinSeason));
        Assert.Empty(clock.LastEvents);
    }

    [Fact]
    public void One_failed_season_end_resets_the_clock_to_zero_and_the_run_starts_over()
    {
        var clock = new DominionClock(4);
        for (int season = 0; season < 19; season++) clock.OnSeasonEnd(Shares(5400, 2000, 1000, 500), season);
        Assert.Equal(19, clock.ClockSeasons);

        clock.OnSeasonEnd(Shares(5400, 2800, 500, 100), 19); // the runner-up passes half the leader's share
        Assert.Equal(0, clock.ClockSeasons);
        Assert.Equal(-1, clock.Leader);
        Assert.Contains(clock.LastEvents, e => e.Kind == DominionEventKind.ClockBroken && e.Civ == 0);

        for (int season = 20; season < 39; season++) clock.OnSeasonEnd(Shares(5400, 2000, 1000, 500), season);
        Assert.False(clock.HasWinner);                       // 19 again, not 38
        Assert.Equal(20, clock.StartSeason);
        clock.OnSeasonEnd(Shares(5400, 2000, 1000, 500), 39);
        Assert.True(clock.HasWinner);
        Assert.Equal((39, 20), (clock.WinSeason, clock.WinnerRunStartSeason));
    }

    [Fact]
    public void Dropping_under_half_also_breaks_the_clock_and_a_different_leader_starts_its_own()
    {
        var clock = new DominionClock(4);
        for (int season = 0; season < 10; season++) clock.OnSeasonEnd(Shares(5400, 2000, 1000, 500), season);
        clock.OnSeasonEnd(Shares(4900, 2000, 1000, 500), 10);
        Assert.Equal(0, clock.ClockSeasons);
        clock.OnSeasonEnd(Shares(1000, 5400, 1000, 500), 11);   // civilization 1 now qualifies
        Assert.Equal((1, 1, 11), (clock.Leader, clock.ClockSeasons, clock.StartSeason));
        Assert.Contains(clock.LastEvents, e => e.Kind == DominionEventKind.ClockStarted && e.Civ == 1);
    }

    // ---- the 40% warning -------------------------------------------------------------------------------

    [Fact]
    public void The_public_warning_fires_once_on_crossing_40_percent_and_again_only_after_a_fall_under_35()
    {
        var clock = new DominionClock(4);
        clock.OnSeasonEnd(Shares(3999, 1000, 1000, 500), 0);
        Assert.Empty(clock.LastEvents);
        clock.OnSeasonEnd(Shares(4000, 1000, 1000, 500), 1);
        Assert.Equal(new DominionEvent(DominionEventKind.Warning, 0, 4000), Assert.Single(clock.LastEvents));
        clock.OnSeasonEnd(Shares(4300, 1000, 1000, 500), 2);   // still above: no repeat
        Assert.Empty(clock.LastEvents);
        clock.OnSeasonEnd(Shares(3800, 1000, 1000, 500), 3);   // between 35% and 40%: not re-armed
        clock.OnSeasonEnd(Shares(4100, 1000, 1000, 500), 4);
        Assert.Empty(clock.LastEvents);
        clock.OnSeasonEnd(Shares(3400, 1000, 1000, 500), 5);   // under 35%: re-armed
        clock.OnSeasonEnd(Shares(4100, 1000, 1000, 500), 6);
        Assert.Equal(DominionEventKind.Warning, Assert.Single(clock.LastEvents).Kind);
    }

    [Fact]
    public void A_civilization_that_jumps_straight_to_qualifying_gets_the_warning_and_the_clock_start_together()
    {
        var clock = new DominionClock(4);
        clock.OnSeasonEnd(Shares(5500, 1000, 1000, 500), 7);
        Assert.Equal(new[] { DominionEventKind.Warning, DominionEventKind.ClockStarted }, clock.LastEvents.Select(e => e.Kind).ToArray());
    }

    // ---- how it ends a match ---------------------------------------------------------------------------

    [Fact]
    public void A_rivals_Dominion_ends_the_match_for_everyone_including_the_human()
    {
        ResearchRig rig = new(civs: 4, rules: ChapterRules.Industry);
        var clock = WonClock(winner: 2, startSeason: 40, winSeason: 59);
        MatchEnd end = MatchEnd.Evaluate(rig.Research, humanSeat: 0, clock);
        Assert.Equal(MatchEndReason.Dominion, end.Reason);
        Assert.Equal((59, 2), (end.EndSeason, end.Civ));
        Assert.True(end.IsOver((59 + 1L) * Season));
        Assert.False(end.IsOver(59L * Season));

        // A headless match (no human seat) ends the same way.
        Assert.Equal(MatchEndReason.Dominion, MatchEnd.Evaluate(rig.Research, humanSeat: -1, clock).Reason);
        // The human's own win is a Dominion end too.
        Assert.Equal(0, MatchEnd.Evaluate(rig.Research, humanSeat: 0, WonClock(0, 10, 29)).Civ);
        // No winner yet: the match stays open.
        Assert.False(MatchEnd.Evaluate(rig.Research, humanSeat: 0, new DominionClock(4)).HasEnd);
        Assert.False(MatchEnd.Evaluate(rig.Research, humanSeat: 0, null).HasEnd);
    }

    [Fact]
    public void A_keystone_clause_that_closes_the_match_in_the_same_season_or_earlier_keeps_it()
    {
        var catalog = new CivSim.Sim.Research.ResearchCatalog(TestPack.Pack);
        ResearchRig rig = new(civs: 4, rules: ChapterRules.Bronze);
        // Bronze rules, human KEY-4 in season 30: a Dominion clock (which Bronze never has) completing in season 30 or later does not displace it.
        foreach (string key in new[] { "KEY-1", "KEY-2", "KEY-3", "KEY-4" })
        {
            rig.Tick = 30L * Season + 5;
            rig.Do(rig.Grant(0, key));
        }
        MatchEnd keystone = MatchEnd.Evaluate(rig.Research, humanSeat: 0);
        Assert.Equal(MatchEndReason.HumanKeystone, keystone.Reason);
        Assert.Equal(MatchEndReason.HumanKeystone, MatchEnd.Evaluate(rig.Research, 0, WonClock(2, 11, 30)).Reason);   // same season: keystone first
        Assert.Equal(MatchEndReason.HumanKeystone, MatchEnd.Evaluate(rig.Research, 0, WonClock(2, 26, 45)).Reason);   // later: keystone first
        MatchEnd earlier = MatchEnd.Evaluate(rig.Research, 0, WonClock(2, 5, 24));                                   // earlier: Dominion ends it
        Assert.Equal((MatchEndReason.Dominion, 24, 2), (earlier.Reason, earlier.EndSeason, earlier.Civ));
    }

    // ---- only the Industry chapter has it -----------------------------------------------------------------

    [Fact]
    public void Only_an_Industry_match_has_a_Dominion_clock_and_the_other_modes_never_end_by_Dominion()
    {
        const ulong seed = 4242;
        foreach (ChapterRules rules in new[] { ChapterRules.Bronze, ChapterRules.Iron, ChapterRules.Fief, ChapterRules.Discovery })
        {
            MatchModel m = MatchModel.Create(seed, TestPack.Pack, CivSim.Sim.World.WorldGenerator.Generate(seed), default, default, rules: rules);
            Assert.Null(m.Dominion);
            for (long t = 0; t < 4 * Season; t++) m.Step(t, default);
            Assert.NotEqual(MatchEndReason.Dominion, m.EndOfMatch(0).Reason);
        }
        MatchModel industry = MatchModel.Create(seed, TestPack.Pack, CivSim.Sim.World.WorldGenerator.Generate(seed), default, default, rules: ChapterRules.Industry);
        Assert.NotNull(industry.Dominion);
        for (long t = 0; t < 4 * Season; t++) industry.Step(t, default);
        Assert.False(industry.Dominion!.HasWinner);                       // four seasons into a real match nobody holds half the world
        Assert.False(industry.EndOfMatch(0).HasEnd);
    }

    [Fact]
    public void The_clock_is_part_of_the_Industry_checksum_and_survives_a_snapshot()
    {
        const ulong seed = 4242;
        MatchModel Make() => MatchModel.Create(seed, TestPack.Pack, CivSim.Sim.World.WorldGenerator.Generate(seed), default, default, rules: ChapterRules.Industry);
        MatchModel a = Make(), b = Make();
        for (long t = 0; t < 3 * Season; t++) { a.Step(t, default); b.Step(t, default); }
        Assert.Equal(a.ComputeChecksum(), b.ComputeChecksum());

        // Put a clock mid-run in one of them: the checksum must see it.
        ulong before = a.ComputeChecksum();
        for (int season = 100; season < 107; season++) a.Dominion!.OnSeasonEnd(Shares(5400, 2000, 1000, 500), season);
        Assert.NotEqual(before, a.ComputeChecksum());

        byte[] bytes = Snapshot(a);
        MatchModel restored = Make();
        for (long t = 0; t < 3 * Season; t++) restored.Step(t, default);   // some other state to overwrite
        using (var stream = new MemoryStream(bytes)) using (var reader = new BinaryReader(stream)) restored.ReadSnapshot(reader);
        Assert.Equal(a.ComputeChecksum(), restored.ComputeChecksum());
        Assert.Equal((0, 7, 100), (restored.Dominion!.Leader, restored.Dominion.ClockSeasons, restored.Dominion.StartSeason));

        // A Discovery snapshot has no clock to give an Industry match, and the reverse is refused too (their mode trailers differ).
        MatchModel discovery = MatchModel.Create(seed, TestPack.Pack, CivSim.Sim.World.WorldGenerator.Generate(seed), default, default, rules: ChapterRules.Discovery);
        byte[] discoveryBytes = Snapshot(discovery);
        Assert.ThrowsAny<Exception>(() => { using var s = new MemoryStream(discoveryBytes); using var r = new BinaryReader(s); Make().ReadSnapshot(r); });
        Assert.ThrowsAny<Exception>(() => { using var s = new MemoryStream(bytes); using var r = new BinaryReader(s); discovery.ReadSnapshot(r); });
    }

    // ---- helpers ---------------------------------------------------------------------------------------

    /// <summary>A clock that has already won, built through the public rule so no private state is faked.</summary>
    private static DominionClock WonClock(int winner, int startSeason, int winSeason)
    {
        var clock = new DominionClock(4);
        int[] shares = new int[4];
        shares[winner] = 5500;
        for (int season = startSeason; season <= winSeason; season++) clock.OnSeasonEnd(shares, season);
        Assert.True(clock.HasWinner);
        Assert.Equal(winSeason, clock.WinSeason);
        return clock;
    }

    private static byte[] Snapshot(MatchModel m)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true)) m.WriteSnapshot(writer);
        return stream.ToArray();
    }
}
