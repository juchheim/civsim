using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>
/// The building and machining rows of system A (M14 WP-E7-5 slice 4, docs/MVP/41 §5.1): BLD-14 reinforced concrete and its cement, the steam sawmill (WOD-11),
/// MEC-11 machine tools on the factory ceiling, and the generator house (NRG-08). Industry chapter only.
/// </summary>
public class IndustryBuildingTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Steam = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07" };

    private static BronzeFixture Industry(int people, params string[] projects)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, people, projects);
        f.Economy.FixtureSetTier(0, 1);
        return f;
    }

    private static string[] Plus(params string[] extra) => Steam.Concat(extra).ToArray();

    /// <summary>A town whose Watt engine is fired (crew in post, coal in store), so the ledger holds steam power.</summary>
    private static BronzeFixture Fired(params string[] extra)
    {
        BronzeFixture f = Industry(160, Plus(extra));
        f.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(1000));
        f.RunSeasons(2);
        Assert.True(f.Economy.SteamReadout(0).Units > Fix64.Zero, "the engine is fired");
        return f;
    }

    // ---- BLD-14 ---------------------------------------------------------------------------------------

    [Fact]
    public void Reinforced_concrete_cuts_large_works_by_thirty_percent_only_while_cement_is_in_store_and_spends_it_on_completion()
    {
        BronzeFixture plain = Industry(160, Plus("BLD-10"));
        Fix64 baseline = plain.Economy.FixtureIronLabor(0, "aqueduct");

        BronzeFixture f = Industry(160, Plus("BLD-10", "BLD-14"));
        Assert.Equal(baseline, f.Economy.FixtureIronLabor(0, "aqueduct"));                 // learned, but no cement in store: no discount
        f.Economy.FixtureSetGoodStock(0, "G-CEMENT", Fix64.FromInt(10));
        Fix64 discounted = f.Economy.FixtureIronLabor(0, "aqueduct");
        Assert.True(Fix64.Abs(discounted - baseline * Fix64.FromRatio(7, 10)) < Fix64.FromRatio(1, 1000), $"{baseline} -> {discounted}");
        Assert.Equal(plain.Economy.FixtureIronLabor(0, "gatehouse"), f.Economy.FixtureIronLabor(0, "gatehouse"));   // a small work is not a concrete work
        Assert.True(f.Economy.FixtureIronLabor(0, "factory") < plain.Economy.FixtureIronLabor(0, "factory"));       // a factory is

        f.Economy.FixtureCompleteIron(0, "aqueduct");
        Assert.True(Fix64.Abs(f.Economy.FixtureIndustryGood(0, "G-CEMENT") - Fix64.FromInt(6)) < Fix64.FromRatio(1, 1000), "4 cement spent on completion");

        // Cement runs out: the next large work gets no discount.
        f.Economy.FixtureSetGoodStock(0, "G-CEMENT", Fix64.FromInt(3));
        Assert.Equal(baseline, f.Economy.FixtureIronLabor(0, "aqueduct"));

        // A Discovery match with BLD-14 on the books never discounts.
        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Plus("BLD-10", "BLD-14"));
        disc.Economy.FixtureSetTier(0, 1);
        Assert.Equal(baseline, disc.Economy.FixtureIronLabor(0, "aqueduct"));
    }

    // ---- MEC-11 ---------------------------------------------------------------------------------------

    [Fact]
    public void Machine_tools_raise_the_factory_ceiling_from_x2_to_x3_through_the_same_coverage_rule()
    {
        // The factory's labor factor is 1 / (1 + gain x coverage): x2 at full coverage with gain 1, x3 with gain 2.
        BronzeFixture f = Fired("MEC-10");
        f.Economy.FixtureSetIronWork(0, "factory", 1);
        f.RunSeasons(4);
        Fix64 coverage = f.Economy.FixtureFactoryCoverage(0);
        Assert.True(coverage > Fix64.Zero, "the factory works");
        Fix64 without = f.Economy.FixtureFactoryLaborFactor(0);
        Assert.True(Fix64.Abs(without - Fix64.One / (Fix64.One + coverage)) < Fix64.FromRatio(1, 100000));

        BronzeFixture g = Fired("MEC-10", "MEC-11");
        g.Economy.FixtureSetIronWork(0, "factory", 1);
        g.RunSeasons(4);
        Fix64 c2 = g.Economy.FixtureFactoryCoverage(0);
        Assert.True(c2 > Fix64.Zero);
        Assert.True(Fix64.Abs(g.Economy.FixtureFactoryLaborFactor(0) - Fix64.One / (Fix64.One + Fix64.FromInt(2) * c2)) < Fix64.FromRatio(1, 100000));
        Assert.True(g.Economy.FixtureFactoryLaborFactor(0) < without || c2 < coverage, "machine tools never make the labor dearer");

        // Discovery ignores MEC-11.
        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Plus("MEC-10", "MEC-11"));
        disc.Economy.FixtureSetTier(0, 1);
        disc.Economy.FixtureSetIronWork(0, "atmospheric_engine", 1);
        disc.Economy.FixtureSetIronWork(0, "factory", 1);
        disc.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(1000));
        disc.RunSeasons(6);
        Fix64 dc = disc.Economy.FixtureFactoryCoverage(0);
        if (dc > Fix64.Zero) Assert.True(Fix64.Abs(disc.Economy.FixtureFactoryLaborFactor(0) - Fix64.One / (Fix64.One + dc)) < Fix64.FromRatio(1, 100000));
    }

    // ---- WOD-11 ---------------------------------------------------------------------------------------

    [Fact]
    public void The_steam_sawmill_needs_WOD11_a_town_steam_power_and_no_river_sawmill_and_it_adds_sawing_demand_to_the_ledger()
    {
        BronzeFixture f = Fired("WOD-11");
        Assert.True(f.Economy.FixtureIronGateOpen(0, "steam_sawmill", includeAppetite: true));
        Assert.Equal(Fix64.Zero, f.Economy.FixtureMillPowerLedger(0).SawingDemand);          // no sawmill yet, no sawing share
        f.Economy.FixtureSetIronWork(0, "steam_sawmill", 1);
        Assert.True(f.Economy.FixtureMillPowerLedger(0).SawingDemand > Fix64.Zero, "a steam sawmill draws the sawing share from steam power");
        Assert.False(f.Economy.FixtureIronGateOpen(0, "steam_sawmill", includeAppetite: false), "one to a town");

        Assert.False(Industry(160, Plus()).Economy.FixtureIronGateOpen(0, "steam_sawmill", includeAppetite: false), "WOD-11");
        BronzeFixture noPower = Industry(160, Plus("WOD-11"));
        Assert.False(noPower.Economy.FixtureIronGateOpen(0, "steam_sawmill", includeAppetite: false), "steam power");
        BronzeFixture withRiverSaw = Fired("WOD-11", "WOD-09");
        withRiverSaw.Economy.FixtureSetIronWork(0, "sawmill", 1);
        Assert.False(withRiverSaw.Economy.FixtureIronGateOpen(0, "steam_sawmill", includeAppetite: true), "the water sawmill already saws here");
        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Plus("WOD-11"));
        disc.Economy.FixtureSetTier(0, 1);
        Assert.False(disc.Economy.FixtureIronGateOpen(0, "steam_sawmill", includeAppetite: false), "Discovery has no steam sawmill");
    }

    // ---- NRG-08 ---------------------------------------------------------------------------------------

    [Fact]
    public void A_generator_beside_a_fired_engine_draws_ten_units_and_gives_eight_of_electricity()
    {
        BronzeFixture f = Fired("NRG-08");
        Assert.True(f.Economy.FixtureIronGateOpen(0, "generator_house", includeAppetite: false));
        f.Economy.FixtureSetIronWork(0, "generator_house", 1);
        f.RunSeasons(3);                                                              // the crew comes into post
        Assert.Equal(1, f.Economy.FixtureMills(0).Generators);
        Assert.Equal(Fix64.FromInt(8), f.Economy.ElectricityUnits(0));
        Assert.False(f.Economy.FixtureIronGateOpen(0, "generator_house", includeAppetite: false), "one to a town");

        // No engine, no electricity and no gate.
        BronzeFixture none = Industry(160, Plus("NRG-08"));
        Assert.False(none.Economy.FixtureIronGateOpen(0, "generator_house", includeAppetite: false));
        none.Economy.FixtureSetIronWork(0, "generator_house", 1);
        none.RunSeasons(3);
        Assert.Equal(Fix64.Zero, none.Economy.ElectricityUnits(0));
        // Without NRG-08 nothing is made, and Discovery never has electricity.
        BronzeFixture unlearned = Fired();
        unlearned.Economy.FixtureSetIronWork(0, "generator_house", 1);
        unlearned.RunSeasons(2);
        Assert.Equal(Fix64.Zero, unlearned.Economy.ElectricityUnits(0));
        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Plus("NRG-08"));
        Assert.Equal(Fix64.Zero, disc.Economy.ElectricityUnits(0));
    }
}
