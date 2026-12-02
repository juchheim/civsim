using System;
using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Army supply and the rail march (FOD-11, TRN-12) (M14 WP-E7-10 slice 3, docs/MVP/41 §5.7): canned food doubles how far a town can supply a force, and a running line carries armies and parties five times faster. Industry only.</summary>
public sealed class IndustryMarchTests
{
    private const ulong Seed = 20261126;
    private static readonly Lazy<GeneratedWorld> World = new(() => WorldGenerator.Generate(Seed));
    private static readonly EconomyArchetype[] Balanced =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };

    private static MatchModel Start(ChapterRules rules) => MatchModel.Create(Seed, TestPack.Pack, World.Value, Balanced, default, rules: rules);

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount).First(s => match.Economy.SettlementLite(s).Civilization == civ);

    [Fact]
    public void Canned_food_in_a_town_doubles_its_supply_reach_and_the_realms_expedition_range_only_with_FOD11_and_ten_cans()
    {
        MatchModel match = Start(ChapterRules.Industry);
        int home = Home(match, 0);
        int baseReach = match.Politics.FixtureSupplyReachOf(0, home, fief: true);
        int baseRange = match.Politics.ExpeditionRange(0);
        Assert.Equal(10, baseReach);

        match.Economy.FixtureSetGoodStock(home, "G-CANNED", Fix64.FromInt(40));
        Assert.Equal(10, match.Politics.FixtureSupplyReachOf(0, home, fief: true));         // cans without FOD-11 do nothing
        match.Economy.FixtureComplete(0, "FOD-11");
        Assert.Equal(20, match.Politics.FixtureSupplyReachOf(0, home, fief: true));
        Assert.Equal(baseRange * 2, match.Politics.ExpeditionRange(0));

        match.Economy.FixtureSetGoodStock(home, "G-CANNED", Fix64.FromInt(9));
        Assert.Equal(10, match.Politics.FixtureSupplyReachOf(0, home, fief: true));         // nine cans are not a supply train
        Assert.Equal(baseRange, match.Politics.ExpeditionRange(0));

        MatchModel disc = Start(ChapterRules.Discovery);
        Assert.Equal(10, disc.Politics.FixtureSupplyReachOf(0, Home(disc, 0), fief: true));
    }

    [Fact]
    public void An_army_marches_a_running_line_at_five_times_the_speed_and_a_line_with_no_coal_gives_nothing()
    {
        // Find a rival home that the capital can walk to, and make it civilization 0's second town on a line.
        MatchModel match = Start(ChapterRules.Industry);
        int capital = Home(match, 0);
        int town = -1;
        for (int civ = 1; civ < 4 && town < 0; civ++)
        {
            int candidate = Home(match, civ);
            int walk = match.Politics.FixtureWalkTiles(capital, candidate);
            if (walk != int.MaxValue && walk >= 10) town = candidate;
        }
        Assert.True(town >= 0, "the test world has a walkable pair of start towns");
        match.Economy.FixtureSetCivilizationAndResidents(town, 0);
        new SimRunner(match).Advance(2);                                                  // politics notes the new owner at its next step
        int walkTiles = match.Politics.FixtureWalkTiles(capital, town);
        int from = match.Economy.SettlementLite(capital).SiteTile, to = match.Economy.SettlementLite(town).SiteTile;
        Assert.True(walkTiles == match.Politics.FixtureRailMarch(0, from, to), $"no line yet: walk {walkTiles}, march {match.Politics.FixtureRailMarch(0, from, to)}");

        match.Economy.FixtureComplete(0, "TRN-12");
        match.Economy.FixtureSetTier(town, 1);
        match.Economy.FixtureSetIronWork(town, "railway", 1);
        match.Economy.FixtureSetIronWork(town, "bridge", 1);                                 // any river on the line is bridged
        match.Economy.FixtureAddDiscoveryGood(town, "G-COAL", Fix64.FromInt(50));
        Assert.True(match.Economy.FixtureRailRunning(town), "the line runs");
        int expected = Math.Max(1, (walkTiles + 4) / 5);
        Assert.True(expected == match.Politics.FixtureRailMarch(0, from, to), $"walk {walkTiles}, expected {expected}, march {match.Politics.FixtureRailMarch(0, from, to)}");
        Assert.Equal(expected, match.Politics.FixtureRailMarch(0, to, from));              // and back

        match.Economy.FixtureAddDiscoveryGood(town, "G-COAL", -Fix64.FromInt(50));        // the coal runs out: the line idles
        Assert.False(match.Economy.FixtureRailRunning(town));
        Assert.Equal(walkTiles, match.Politics.FixtureRailMarch(0, from, to));

        MatchModel disc = Start(ChapterRules.Discovery);
        Assert.Equal(disc.Politics.FixtureWalkTiles(Home(disc, 0), Home(disc, 0)), disc.Politics.FixtureRailMarch(0, disc.Economy.SettlementLite(Home(disc, 0)).SiteTile, disc.Economy.SettlementLite(Home(disc, 0)).SiteTile));
    }

    [Fact]
    public void A_line_is_paid_from_the_whole_realms_rails_and_the_rolling_mills_want_what_it_needs()
    {
        MatchModel match = Start(ChapterRules.Industry);
        int capital = Home(match, 0);
        int town = -1;
        for (int civ = 1; civ < 4 && town < 0; civ++)
        {
            int candidate = Home(match, civ);
            int walk = match.Politics.FixtureWalkTiles(capital, candidate);
            if (walk != int.MaxValue && walk >= 10) town = candidate;
        }
        Assert.True(town >= 0);
        match.Economy.FixtureSetCivilizationAndResidents(town, 0);
        new SimRunner(match).Advance(2);
        match.Economy.FixtureComplete(0, "TRN-12");
        match.Economy.FixtureSetTier(town, 1);
        match.Economy.FixtureSetTier(capital, 1);
        match.Economy.FixtureSetIronWork(town, "bridge", 1);
        int tiles = match.Economy.FixtureRailTiles(town);
        Assert.False(match.Economy.FixtureIronGateOpen(town, "railway", includeAppetite: false), "no rails anywhere");
        Assert.Equal(BuildWhy.NeedsRails, match.Economy.FixtureIronGate(town, "railway", false).Why);

        match.Economy.FixtureSetGoodStock(capital, "G-RAIL", Fix64.FromInt(tiles + 5));      // the rails lie at the capital's mill, not in the town
        Assert.Equal(Fix64.FromInt(tiles + 5), match.Economy.FixtureRealmRails(0));
        Assert.True(match.Economy.FixtureIronGateOpen(town, "railway", includeAppetite: false), "the realm's rails will do");
        match.Economy.FixtureCompleteIron(town, "railway");
        Assert.Equal(Fix64.FromInt(5), match.Economy.FixtureRealmRails(0));                     // exactly a rail a tile left the capital's store
        Assert.Equal(Fix64.Zero, match.Economy.FixtureIndustryGood(town, "G-RAIL"));
    }
}
