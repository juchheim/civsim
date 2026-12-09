using System;
using System.IO;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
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
        match.Economy.FixtureComplete(0, "KEY-3");
        match.Economy.FixtureComplete(1, "KEY-3");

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
        Fix64 emissionScaleWithoutSoftClaim = ClaimEmissionScale(match, target);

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
        Assert.Equal(cohesionBefore - 5, match.Economy.FixtureCohesionTarget(target));
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));
        AssertClose(emissionScaleWithoutSoftClaim, ClaimEmissionScale(match, target));

        for (int season = 0; season < 8; season++)
            match.Economy.FixtureCivicSeasonEnd(season);

        Fix64 actualCohesion = match.Economy.SettlementCohesion(target);
        Fix64 territoryCohesion = match.Economy.FixtureTerritoryCohesion(target);
        var cohesionStatus = match.Economy.CohesionStatus(target);
        Assert.True(cohesionStatus.Live);
        Assert.True(actualCohesion < territoryCohesion,
            $"The broadcast should lower Cohesion while claims keep the no-broadcast trajectory (live={cohesionStatus.Live}, points={cohesionStatus.Points}, target={match.Economy.FixtureCohesionTarget(target)}, actual={actualCohesion.Raw}, claim={territoryCohesion.Raw}).");
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));
        AssertClose(emissionScaleWithoutSoftClaim, ClaimEmissionScale(match, target));

        Fix64 cadastre = match.Economy.CivHasProject(1, "TER-12") ? Fix64.FromRatio(12, 10) : Fix64.One;
        Fix64 noSoftClaimEmission = Fix64.Sqrt(Fix64.FromInt(Math.Max(1, match.Economy.Population(target)))) *
            emissionScaleWithoutSoftClaim * territoryCohesion * cadastre * match.Economy.ClaimMultiplier(target);
        var contestedBoundary = new[]
        {
            new ClaimSource(1, targetTile, 0, noSoftClaimEmission),
            new ClaimSource(0, targetTile, 0, noSoftClaimEmission * Fix64.FromRatio(83, 100)),
        };
        match.Politics.Territory.Update(contestedBoundary, Array.Empty<ClaimSource>());
        match.Politics.Territory.Update(contestedBoundary, Array.Empty<ClaimSource>());
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));

        ulong checksum = match.Economy.ComputeChecksum();
        using var snapshot = new MemoryStream();
        using (var writer = new BinaryWriter(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
            match.Economy.WriteSnapshot(writer);
        MatchModel resumed = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        snapshot.Position = 0;
        using (var reader = new BinaryReader(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
            resumed.Economy.ReadSnapshot(reader);
        Assert.Equal(territoryCohesion, resumed.Economy.FixtureTerritoryCohesion(target));
        Assert.Equal(checksum, resumed.Economy.ComputeChecksum());
        Assert.True(match.Economy.ModernSoftClaimPressuresCiv(0, 1));
        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));
        Assert.Equal(5, match.Economy.ModernSoftClaimPressureAtTile(1, targetTile));

        runner.Advance(ResearchSystem.SeasonTicks * 8);

        Assert.Equal(1, match.Politics.Territory.OwnerOf(targetTile));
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

    private static Fix64 ClaimEmissionScale(MatchModel match, int settlement)
    {
        int population = Math.Max(1, match.Economy.Population(settlement));
        int civ = match.Economy.SettlementLite(settlement).Civilization;
        Fix64 cadastre = match.Economy.CivHasProject(civ, "TER-12") ? Fix64.FromRatio(12, 10) : Fix64.One;
        return match.Politics.FixtureEmissionOf(settlement) /
            (Fix64.Sqrt(Fix64.FromInt(population)) * match.Economy.FixtureTerritoryCohesion(settlement) * cadastre);
    }

    private static void AssertClose(Fix64 expected, Fix64 actual)
        => Assert.True(Math.Abs(expected.Raw - actual.Raw) <= 256, $"Expected {expected.Raw}, got {actual.Raw} raw Q32.32.");
}
