using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Focused M-T5 coverage for the documented shared nuclear climate pulse.</summary>
public sealed class ModernClimateStressAcceptanceTests
{
    [Fact]
    public void Nuclear_strike_adds_five_percent_stress_and_reports_the_pulse_next_season()
    {
        const ulong seed = 20261224;
        EconomyArchetype[] seats =
            { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        CivControl[] controls = seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), seats, controls,
            rules: ChapterRules.Modern);
        var runner = new SimRunner(match);

        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
            match.Research.Catalog.IndexOf("KEY-8"), 0, 0));
        runner.Advance(1);

        Assert.True(match.Economy.ModernClimateActive);
        Fix64 before = match.Economy.FixtureModernClimateState().Stress;
        match.Economy.ApplyModernNuclearFallout(0);
        Fix64 after = match.Economy.FixtureModernClimateState().Stress;
        Assert.Equal(Fix64.FromRatio(5, 100), after - before);

        runner.Advance(ResearchSystem.SeasonTicks);

        Assert.Equal(Fix64.FromRatio(5, 100), match.Economy.ModernClimateNuclearPulseThisSeason);
        Assert.Equal(after, match.Economy.FixtureModernClimateState().Stress);
    }
}
