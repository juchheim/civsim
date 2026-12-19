using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>The public climate frame tracks KEY-8 activation and the bounded shared stress value (E8 A-9).</summary>
public sealed class ModernClimateFrameViewTests
{
    [Fact]
    public void Climate_gauge_frame_tracks_activation_and_stress_through_its_cap()
    {
        const ulong seed = 20261219;
        EconomyArchetype[] seats =
            { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, seats.Length).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), seats, controls,
            rules: ChapterRules.Modern);
        var runner = new SimRunner(match);
        var builder = new FrameBuilder(match, 0);
        var frame = new MatchFrame();

        builder.Build(match, frame);
        Assert.True(frame.Modern.Active);
        Assert.False(frame.Modern.ClimateActive);
        Assert.Equal(0, frame.Modern.ClimateStressPercent);

        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
            match.Research.Catalog.IndexOf("KEY-8"), 0, 0));
        runner.Advance(1);
        builder.Build(match, frame);
        Assert.True(match.Economy.ModernClimateActive);
        Assert.True(frame.Modern.ClimateActive);
        Assert.Equal(0, frame.Modern.ClimateStressPercent);

        match.Economy.ApplyModernNuclearFallout(0);
        builder.Build(match, frame);
        Assert.True(frame.Modern.ClimateActive);
        Assert.Equal(5, frame.Modern.ClimateStressPercent);

        for (int pulse = 1; pulse < 20; pulse++) match.Economy.ApplyModernNuclearFallout(0);
        builder.Build(match, frame);
        Assert.True(match.Economy.ModernClimateStress >= Fix64.FromRatio(99, 100) &&
            match.Economy.ModernClimateStress <= Fix64.One);
        Assert.Equal(100, frame.Modern.ClimateStressPercent);
    }
}
