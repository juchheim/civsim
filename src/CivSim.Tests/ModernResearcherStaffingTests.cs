using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Modern labs and computing centers each add a local Researcher post (docs/MVP/42 §5.4).</summary>
public sealed class ModernResearcherStaffingTests
{
    private const ulong Seed = 20261215;
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Fact]
    public void A_staffed_lab_and_center_fill_both_researcher_posts()
    {
        var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel match = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        int home = Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == 0);

        match.Economy.FixtureSetTier(home, 1);
        match.Economy.FixtureAddPeople(home, 12, age: 20);
        match.Economy.FixtureComplete(0, "KEY-3", "KEY-8", "LRN-11", "LRN-12", "MEC-13");
        match.Economy.FixtureSetIronWork(home, "research_laboratory", 1);
        match.Economy.FixtureSetIronWork(home, "computing_center", 1);

        new SimRunner(match).Advance(ResearchSystem.SeasonTicks);

        Assert.Equal(2, match.Economy.FixtureRoleCount(home, "researcher"));
        Assert.True(match.Economy.ModernComputingCenterStaffed(0));
    }
}
