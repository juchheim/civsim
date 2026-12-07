using System.IO;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>A snapshot rewind before the first KEY-8 must clear Modern climate activation cache (docs/MVP/42 §5.8).</summary>
public sealed class ModernClimateSnapshotTests
{
    private const ulong Seed = 20261218;
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Fact]
    public void Rewinding_before_key8_reverts_shared_climate_activation()
    {
        var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel match = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        Assert.False(match.Economy.ModernClimateActive);
        Assert.Equal(80, match.Economy.ModernClimateDroughtChancePermille);
        Assert.Equal(50, match.Economy.ModernClimateFloodChancePermille);

        using var snapshot = new MemoryStream();
        using (var writer = new BinaryWriter(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
            match.WriteSnapshot(writer);

        var runner = new SimRunner(match);
        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
            match.Research.Catalog.IndexOf("KEY-8"), 0, 0));
        runner.Advance(1);
        Assert.True(match.Economy.ModernClimateActive);

        snapshot.Position = 0;
        MatchModel resumed = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        using (var reader = new BinaryReader(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
            resumed.ReadSnapshot(reader);

        Assert.False(resumed.Economy.ModernClimateActive);
        Assert.Equal(80, resumed.Economy.ModernClimateDroughtChancePermille);
        Assert.Equal(50, resumed.Economy.ModernClimateFloodChancePermille);
    }
}
