using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Modern broadcasts create bounded Cohesion pressure on rival land, but never change tile ownership (M-T6, docs/MVP/42 §9).</summary>
public sealed class ModernSoftClaimTests
{
    private const ulong Seed = 20261207;
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Fact]
    public void A_staffed_broadcast_lowers_only_the_rival_Cohesion_target_and_leaves_ownership_alone()
    {
        var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel match = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        var runner = new SimRunner(match);
        runner.Advance(5);

        int source = Home(match, 0), target = Home(match, 1);
        int sourceTile = match.Economy.SettlementLite(source).SiteTile;
        int targetTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount).First(tile =>
            tile != sourceTile && match.Economy.FixtureIsHabitableSite(tile) &&
            HexGrid.Distance(sourceTile, tile, match.Economy.FixtureWorldWidth) is >= 7 and <= 9 &&
            !Enumerable.Range(0, match.Economy.SettlementCount)
                .Any(settlement => match.Economy.SettlementLite(settlement).SiteTile == tile));
        match.Economy.FixtureMoveSite(target, targetTile);
        runner.Advance(ResearchSystem.SeasonTicks * 2);
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));

        int cohesionBefore = match.Economy.FixtureCohesionTarget(target);
        Assert.Equal(0u, match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile));
        Assert.Equal(0, match.Economy.ModernSoftClaimPressureAtTile(1, targetTile));

        match.Economy.FixtureAddPeople(source, 2, age: 20);
        match.Economy.FixtureComplete(0, "ART-12", "COM-14");
        match.Economy.FixtureSetIronWork(source, "broadcast_studio", 1);
        match.Economy.FixtureSetOperatorRoles(source, 1);

        Assert.Equal(1, match.Economy.FixtureRoleCount(source, "operator"));
        Assert.Equal(1u, match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile));
        Assert.Equal(5, match.Economy.ModernSoftClaimPressureAtTile(1, targetTile));
        Assert.True(match.Economy.ModernSoftClaimPressuresCiv(0, 1));
        Assert.Equal(cohesionBefore - 5, match.Economy.FixtureCohesionTarget(target));
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));

        runner.Advance(ResearchSystem.SeasonTicks * 8);

        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));
        Assert.Equal(5, match.Economy.ModernSoftClaimPressureAtTile(1, targetTile));
    }

    [Fact]
    public void Overlapping_rival_broadcasts_stack_bounded_pressure_without_changing_ownership()
    {
        var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel match = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        var runner = new SimRunner(match);
        runner.Advance(5);

        int source = Home(match, 0), target = Home(match, 1), secondSource = Home(match, 2);
        int sourceTile = match.Economy.SettlementLite(source).SiteTile;
        int targetTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount).First(tile =>
            tile != sourceTile && match.Economy.FixtureIsHabitableSite(tile) &&
            HexGrid.Distance(sourceTile, tile, match.Economy.FixtureWorldWidth) is >= 7 and <= 9 &&
            !Enumerable.Range(0, match.Economy.SettlementCount)
                .Any(settlement => match.Economy.SettlementLite(settlement).SiteTile == tile));
        match.Economy.FixtureMoveSite(target, targetTile);
        runner.Advance(ResearchSystem.SeasonTicks * 2);
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));

        int secondSourceTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount).First(tile =>
            tile != targetTile && match.Economy.FixtureIsHabitableSite(tile) &&
            HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) is >= 5 and <= 9 &&
            match.Politics.Territory.OwnerOf(tile) != 1 &&
            !Enumerable.Range(0, match.Economy.SettlementCount)
                .Any(settlement => match.Economy.SettlementLite(settlement).SiteTile == tile));
        match.Economy.FixtureMoveSite(secondSource, secondSourceTile);
        runner.Advance(ResearchSystem.SeasonTicks * 2);
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));

        int cohesionBefore = match.Economy.FixtureCohesionTarget(target);
        foreach (int sourceCiv in new[] { 0, 2 })
        {
            int settlement = sourceCiv == 0 ? source : secondSource;
            match.Economy.FixtureAddPeople(settlement, 2, age: 20);
            match.Economy.FixtureComplete(sourceCiv, "ART-12", "COM-14");
            match.Economy.FixtureSetIronWork(settlement, "broadcast_studio", 1);
            match.Economy.FixtureSetOperatorRoles(settlement, 1);
        }

        Assert.Equal(5u, match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile));
        Assert.Equal(10, match.Economy.ModernSoftClaimPressureAtTile(1, targetTile));
        Assert.Equal(cohesionBefore - 10, match.Economy.FixtureCohesionTarget(target));
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));

        runner.Advance(ResearchSystem.SeasonTicks * 8);

        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));
    }

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);
}
