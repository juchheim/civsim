using System;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>The Modern world frame exposes soft claim only on rival-owned tiles inside the live broadcast range (E8 A-8).</summary>
public sealed class ModernSoftClaimViewTests
{
    private const ulong Seed = 20261207;
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Fact]
    public void Soft_claim_frame_uses_the_live_range_and_keeps_rival_ownership_unchanged()
    {
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, Seats.Length).ToArray();
        MatchModel match = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        var runner = new SimRunner(match);
        runner.Advance(5);
        match.Economy.FixtureComplete(0, "KEY-3");
        match.Economy.FixtureComplete(1, "KEY-3");

        int source = Home(match, 0), target = Home(match, 1);
        int sourceTile = match.Economy.SettlementLite(source).SiteTile;
        int targetTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount).First(tile =>
            tile != sourceTile && match.Economy.FixtureIsHabitableSite(tile) &&
            HexGrid.Distance(sourceTile, tile, match.Economy.FixtureWorldWidth) is >= 7 and <= 9 &&
            Enumerable.Range(0, match.Economy.SettlementCount)
                .All(settlement => match.Economy.SettlementLite(settlement).SiteTile != tile));
        match.Economy.FixtureMoveSite(target, targetTile);
        runner.Advance(ResearchSystem.SeasonTicks * 2);
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));

        int rangeTile = FindOwnedTileAtDistance(match, sourceTile, targetTile, 9);
        int outsideTile = FindOwnedTileAtDistance(match, sourceTile, targetTile, 10);
        match.Economy.FixtureAddPeople(source, 2, age: 20);
        match.Economy.FixtureComplete(0, "ART-12", "COM-14");
        match.Economy.FixtureSetIronWork(source, "broadcast_studio", 1);
        match.Economy.FixtureSetOperatorRoles(source, 1);

        Assert.Equal(1u, match.Economy.ModernSoftClaimProjectorsAtTile(1, rangeTile));
        Assert.Equal(0u, match.Economy.ModernSoftClaimProjectorsAtTile(1, outsideTile));
        Assert.Equal(1, match.Politics.Territory.OwnerOf(rangeTile));
        Assert.Equal(1, match.Politics.Territory.OwnerOf(outsideTile));

        foreach (int viewer in new[] { 0, 1 })
        {
            match.Politics.FixtureReveal(viewer, rangeTile);
            match.Politics.FixtureReveal(viewer, outsideTile);
            var frame = new MatchFrame();
            new FrameBuilder(match, viewer).Build(match, frame);

            Assert.True(frame.Modern.SoftClaimCount > 8); // Exercise the growing frame buffer.
            Assert.Contains(Enumerable.Range(0, frame.Modern.SoftClaimCount), row =>
                frame.Modern.SoftClaimTile[row] == rangeTile && frame.Modern.SoftClaimProjectorCiv[row] == 0);
            Assert.DoesNotContain(Enumerable.Range(0, frame.Modern.SoftClaimCount), row =>
                frame.Modern.SoftClaimTile[row] == outsideTile && frame.Modern.SoftClaimProjectorCiv[row] == 0);
            Assert.Equal((sbyte)1, frame.Owner[rangeTile]);
        }

        Assert.Equal(1, match.Politics.Territory.OwnerOf(rangeTile));
        Assert.Equal(1, match.Politics.Territory.OwnerOf(outsideTile));
    }

    private static int FindOwnedTileAtDistance(MatchModel match, int sourceTile, int targetTile, int distance)
        => Enumerable.Range(0, match.Economy.FixtureWorldTileCount).First(tile =>
            tile != sourceTile && HexGrid.Distance(sourceTile, tile, match.Economy.FixtureWorldWidth) == distance &&
            match.Politics.Territory.OwnerOf(tile) == 1 &&
            HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) <= 3);

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);
}
