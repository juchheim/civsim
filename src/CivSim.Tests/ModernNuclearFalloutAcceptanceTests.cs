using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Focused M-T11 coverage for the documented annual nuclear-fallout decay.</summary>
public sealed class ModernNuclearFalloutAcceptanceTests
{
    [Fact]
    public void Overlapping_strikes_cap_the_worldwide_field_loss_at_twenty_five_percent()
    {
        const ulong seed = 20261236;
        EconomyArchetype[] seats =
            { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, seats.Length).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), seats, controls,
            rules: ChapterRules.Modern);
        int center = 0;
        int remote = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .First(tile => HexGrid.Distance(center, tile, match.Economy.FixtureWorldWidth) >= 3);

        for (int strike = 0; strike < 6; strike++) match.Economy.ApplyModernNuclearFallout(center);

        Fix64 cappedWinterFactor = Fix64.One - Fix64.FromRatio(5, 100) * Fix64.FromInt(5);
        Assert.Equal(cappedWinterFactor, match.Economy.FixtureModernNuclearYieldFactor(remote));
    }

    [Fact]
    public void Detonation_fallout_stays_fixed_for_three_seasons_then_applies_the_annual_five_percent_factor()
    {
        const ulong seed = 20261221;
        EconomyArchetype[] seats =
            { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, seats.Length).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), seats, controls,
            rules: ChapterRules.Modern);
        var runner = new SimRunner(match);
        int center = 0;
        match.Economy.ApplyModernNuclearFallout(center);

        Assert.Equal(Fix64.FromInt(100), match.Economy.ModernFalloutAt(center));
        for (int season = 0; season < 3; season++)
        {
            runner.Advance(ResearchSystem.SeasonTicks);
            Assert.Equal(Fix64.FromInt(100), match.Economy.ModernFalloutAt(center));
        }

        runner.Advance(ResearchSystem.SeasonTicks);
        Assert.Equal(Fix64.FromInt(100) * Fix64.FromRatio(95, 100), match.Economy.ModernFalloutAt(center));
    }
}
