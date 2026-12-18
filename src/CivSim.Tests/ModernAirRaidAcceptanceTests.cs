using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Seeded E8 air-raid and radar casualty fixture (docs/MVP/42 M-T9).</summary>
public sealed class ModernAirRaidAcceptanceTests
{
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Theory]
    [InlineData(20261222UL)]
    [InlineData(20261223UL)]
    [InlineData(20261224UL)]
    [InlineData(20261225UL)]
    [InlineData(20261226UL)]
    [InlineData(20261227UL)]
    [InlineData(20261228UL)]
    [InlineData(20261229UL)]
    public void Radar_cuts_live_air_raid_casualties_from_ten_to_four_percent_across_seeds(ulong seed)
    {
        int unprotected = ResolveRaid(radar: false, seed);
        int withRadar = ResolveRaid(radar: true, seed);

        Assert.True(withRadar < unprotected);
    }

    private static int ResolveRaid(bool radar, ulong seed)
    {
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, Seats.Length).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), Seats, controls,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8");
        Grant(match, runner, 0, "WAR-15", "TRN-15");
        if (radar) Grant(match, runner, 1, "DEF-13");

        int launch = Home(match, 0);
        int target = Home(match, 1);
        int targetTile = match.Economy.SettlementLite(target).SiteTile;
        int launchTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount).First(tile =>
            tile != targetTile && match.Economy.FixtureIsHabitableSite(tile) &&
            HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) is > 0 and <= 25 &&
            !Enumerable.Range(0, match.Economy.SettlementCount)
                .Any(settlement => match.Economy.SettlementLite(settlement).SiteTile == tile));
        match.Economy.FixtureMoveSite(launch, launchTile);
        match.Economy.FixtureAddPeople(launch, 30, age: 20);
        match.Economy.FixtureSetIronWork(launch, "airfield", 1);
        match.Economy.FixtureSetOperatorRoles(launch, match.Economy.Population(launch));
        match.Economy.FixtureStock(launch, "G-FUEL", Fix64.One);
        match.Economy.FixtureAddPeople(target, 100, age: 30);
        if (radar) match.Economy.FixtureSetIronWork(target, "radar_station", 1);

        match.Politics.ForceContact(0, 1);
        match.Politics.FixtureReveal(0, targetTile);
        Assert.True(match.Politics.OrderWar(0, 1));

        int population = match.Economy.Population(target);
        int casualtyRatePercent = radar ? 4 : 10;
        int expected = (Fix64.FromInt(population) * Fix64.FromRatio(casualtyRatePercent, 100) + Fix64.Half).FloorToInt();
        Assert.True(match.Politics.OrderModernAirRaid(0, target, launch),
            $"seed={seed} radar={radar} launchTile={launchTile} targetTile={targetTile} " +
            $"range={HexGrid.Distance(launchTile, targetTile, match.Economy.FixtureWorldWidth)} " +
            $"airfield={match.Economy.ModernAirfieldCanRaid(0, launch)}");
        PoliticsEvent resolved = Assert.Single(match.Politics.Events, e =>
            e.Kind == PoliticsEventKind.AirRaidResolved && e.Civ == 0);
        Assert.Equal(expected, resolved.B);
        Assert.Equal(radar ? 1 : 0, resolved.Fight);
        return resolved.B;
    }

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

    private static void GrantEverySeat(MatchModel match, SimRunner runner, params string[] projects)
    {
        for (int civ = 0; civ < Seats.Length; civ++) Grant(match, runner, civ, projects);
    }

    private static void Grant(MatchModel match, SimRunner runner, int civ, params string[] projects)
    {
        foreach (string project in projects)
            runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject,
                match.Research.Catalog.IndexOf(project), 0, 0));
        runner.Advance(1);
    }
}
