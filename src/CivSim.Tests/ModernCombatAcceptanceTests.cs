using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Live DEF-12 trench and WAR-15 tank interaction through the assault pipeline (M-T9, docs/MVP/42 §9).</summary>
public sealed class ModernCombatAcceptanceTests
{
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };

    [Theory]
    [InlineData(20261223UL)]
    [InlineData(20261224UL)]
    [InlineData(20261225UL)]
    [InlineData(20261226UL)]
    [InlineData(20261227UL)]
    [InlineData(20261228UL)]
    [InlineData(20261229UL)]
    [InlineData(20261230UL)]
    public void WAR15_tanks_bypass_the_live_trench_multiplier_across_seeded_assaults(ulong seed)
    {
        Assert.Equal(0, ResolveAssault(withTanks: false, seed));
        Assert.Equal(1, ResolveAssault(withTanks: true, seed));
    }

    private static int ResolveAssault(bool withTanks, ulong seed)
    {
        GeneratedWorld world = WorldGenerator.Generate(seed);
        var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        var match = MatchModel.Create(seed, TestPack.WithNumeric("KEY-8", "DEF-12", "WAR-15"), world,
            Seats, controls, rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        runner.Advance(5);
        Grant(match, runner, 0, "KEY-8");
        if (withTanks) Grant(match, runner, 0, "WAR-15");
        Grant(match, runner, 1, "KEY-8", "DEF-12");

        int home = Home(match, 0), target = Home(match, 1);
        int sourceTile = match.Economy.SettlementLite(home).SiteTile;
        WorldTile[] tiles = world.Tiles.ToArray();
        bool[] passable = HexGrid.BuildWalkingPassability(tiles, world.Width, world.Height);
        int[] distances = HexGrid.WalkingDistancesFrom(world.Width, world.Height, passable, sourceTile);
        int targetTile = Enumerable.Range(0, tiles.Length)
            .Where(tile => tile != sourceTile && tiles[tile].IsLand && tiles[tile].Biome != Biome.Peak &&
                distances[tile] is >= 5 and <= 7 &&
                !Enumerable.Range(0, match.Economy.SettlementCount)
                    .Any(settlement => match.Economy.SettlementLite(settlement).SiteTile == tile))
            .OrderBy(tile => distances[tile]).ThenBy(tile => tile)
            .First();
        match.Economy.FixtureMoveSite(target, targetTile);
        runner.Advance(ResearchSystem.SeasonTicks * 2);
        match.Economy.FixtureAddPeople(home, 240, age: 24);
        match.Economy.FixtureAddPeople(target, 220, age: 24);
        match.Politics.SetExternalMind(0, true);
        match.Politics.SetExternalMind(1, true);
        match.Politics.ForceContact(0, 1);
        match.Politics.SetWar(0, 1, true);

        Assert.True(match.Politics.FixtureDefensesOf(target, 0).Trenches);
        Assert.Equal(Fix64.FromRatio(5, 2), Defenses.ModernTrenchMultiplier);
        Assert.True(match.Politics.OrderAssault(0, target));
        Expedition assault = Assert.Single(match.Politics.Expeditions, item => item.Kind == ExpeditionKind.Assault);
        if (withTanks) Assert.All(assault.Strengths, strength => Assert.Equal(Fix64.FromInt(9), strength));
        else Assert.DoesNotContain(Fix64.FromInt(9), assault.Strengths);

        int arrival = assault.ArriveSeason;
        runner.Advance(ResearchSystem.SeasonTicks * (arrival - match.Politics.Season));
        return match.Politics.Events.Last(item => item.Kind == PoliticsEventKind.AssaultResolved &&
            item.Civ == 0 && item.Other == 1).A;
    }

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

    private static void Grant(MatchModel match, SimRunner runner, int civ, params string[] projects)
    {
        foreach (string project in projects)
            runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject,
                match.Research.Catalog.IndexOf(project), 0, 0));
        runner.Advance(1);
    }
}
