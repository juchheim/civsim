using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>The Modern fertility transition starts at KEY-8, after Industry, rather than at match creation (docs/MVP/42 §6).</summary>
public sealed class ModernDemographicTransitionTests
{
    private const ulong Seed = 20261214;
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Fact]
    public void Fertility_transition_waits_for_key8()
    {
        var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel match = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);

        Fix64 beforeKey8 = match.Economy.FixtureFertilityMultiplier(0);
        match.Economy.FixtureComplete(0, "KEY-8");
        Fix64 afterKey8 = match.Economy.FixtureFertilityMultiplier(0);

        Assert.Equal(Fix64.One, beforeKey8);
        Assert.True(Fix64.Abs(afterKey8 - Fix64.Parse("0.715")) < Fix64.FromRatio(1, 1_000_000));
    }
}
