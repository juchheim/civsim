using System;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;
using Xunit.Abstractions;

namespace CivSim.Tests;

/// <summary>Live DEF-12 trench and WAR-15 tank interaction through the assault pipeline (M-T9, docs/MVP/42 §9).</summary>
public sealed class ModernCombatAcceptanceTests
{
    private readonly ITestOutputHelper _output;
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };

    public ModernCombatAcceptanceTests(ITestOutputHelper output) => _output = output;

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

    [Fact]
    public void Modern_live_combat_force_table_measures_the_400_stream_crossover()
    {
        const ulong seed = 20261105;
        const int trials = 400;
        const int defenderCount = 20;
        Fix64 drilledRifle = Combat.RifleStrength * Fix64.FromRatio(3, 2);
        Defenses trenches = Defenses.None with { Trenches = true };
        int[] rifleWins = MeasureWins(drilledRifle, drilledRifle, defenderCount,
            trenches, maxAttackers: 90, seed, trials);
        int[] tankWins = MeasureWins(Fix64.FromInt(9), drilledRifle, defenderCount,
            Defenses.None, maxAttackers: 40, seed, trials);

        int rifleThreshold = FirstAtLeastHalf(rifleWins);
        int tankThreshold = FirstAtLeastHalf(tankWins);
        _output.WriteLine($"live rifles: perFigure={drilledRifle.ToDoubleForDisplay():F2}, trenchDefense={trenches.Multiplier().ToDoubleForDisplay():F2}, " +
            $"20 defenders; threshold={rifleThreshold}, winsBelow={rifleWins[rifleThreshold - 2]}/400, winsAt={rifleWins[rifleThreshold - 1]}/400");
        _output.WriteLine($"live tanks: perFigure=9.00, defense=1.10, 20 defenders; " +
            $"threshold={tankThreshold}, winsBelow={tankWins[tankThreshold - 2]}/400, winsAt={tankWins[tankThreshold - 1]}/400");

        Assert.Equal(49, rifleThreshold);
        Assert.Equal(55, rifleWins[47]);
        Assert.Equal(246, rifleWins[48]);
        Assert.Equal(17, tankThreshold);
        Assert.Equal(47, tankWins[15]);
        Assert.Equal(400, tankWins[16]);
        Assert.InRange(rifleWins[rifleThreshold - 2], 0, 199);
        Assert.InRange(rifleWins[rifleThreshold - 1], 200, trials);
        Assert.InRange(tankWins[tankThreshold - 2], 0, 199);
        Assert.InRange(tankWins[tankThreshold - 1], 200, trials);
    }

    private static int[] MeasureWins(Fix64 attackerStrength, Fix64 defenderStrength, int defenderCount,
        Defenses defenses, int maxAttackers, ulong seed, int trials)
    {
        Fighter[] defenders = Enumerable.Range(0, defenderCount)
            .Select(i => new Fighter(5_000 + i, defenderStrength)).ToArray();
        var wins = new int[maxAttackers];
        for (int count = 1; count <= maxAttackers; count++)
        {
            Fighter[] attackers = Enumerable.Range(0, count)
                .Select(i => new Fighter(1_000 + i, attackerStrength)).ToArray();
            for (int stream = 0; stream < trials; stream++)
            {
                BattleResult fight = Captures.Assault(attackers, defenders, defenses,
                    childrenInside: true, seed, (ulong)stream);
                if (Captures.CanHold(fight)) wins[count - 1]++;
            }
        }
        return wins;
    }

    private static int FirstAtLeastHalf(int[] wins)
    {
        int index = Array.FindIndex(wins, value => value >= 200);
        Assert.True(index > 0, "force-table crossover must have a tested below-threshold count");
        return index + 1;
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
