using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>Sewers and waterworks (MED-12, MED-16) (M14 WP-E7-8 slice 1, docs/MVP/41 §5.4). Industry only.</summary>
public class IndustryHealthTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07" };
    private static readonly Fix64 Tol = Fix64.FromRatio(1, 1000);

    private static BronzeFixture Town(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(3000));
        return f;
    }

    [Fact]
    public void A_sewer_cuts_density_disease_by_sixty_percent_only_where_it_stands_and_lifts_the_housing_cap()
    {
        BronzeFixture f = Town("MED-12");
        f.RunSeasons(1);
        Assert.Equal(Fix64.Zero, f.Economy.FixtureSanitation(0));              // learned, not built
        Fix64 housing = f.Economy.FixtureHousingCap(0);
        f.Economy.FixtureSetIronWork(0, "sewer_system", 1);
        Assert.True(f.Economy.FixtureSewerStands(0));
        Assert.True(Fix64.Abs(f.Economy.FixtureSanitation(0) - Fix64.FromRatio(6, 10)) < Tol, $"{f.Economy.FixtureSanitation(0)}");
        Assert.True(Fix64.Abs(f.Economy.FixtureHousingCap(0) / housing - Fix64.FromRatio(1384, 1000)) < Fix64.FromRatio(1, 100));

        BronzeFixture village = Town("MED-12");
        village.Economy.FixtureSetTier(0, 0);
        village.Economy.FixtureSetIronWork(0, "sewer_system", 1);
        Assert.False(village.Economy.FixtureSewerStands(0), "a Town or City only");
        BronzeFixture unlearned = Town();
        unlearned.Economy.FixtureSetIronWork(0, "sewer_system", 1);
        Assert.Equal(Fix64.Zero, unlearned.Economy.FixtureSanitation(0));
    }

    [Fact]
    public void A_pump_house_needs_an_engineer_and_power_and_then_cuts_endemic_disease_by_forty_percent_and_adds_sanitation()
    {
        BronzeFixture f = Town("MED-16");
        f.Economy.FixtureSetIronWork(0, "waterworks", 1);
        Assert.False(f.Economy.FixtureWaterworksRunning(0), "nobody is in post before the first season");
        Assert.Equal(Fix64.One, f.Economy.FixtureWaterworksEndemicFactor(0));
        f.RunSeasons(3);
        Assert.True(f.Economy.FixtureWaterworksRunning(0), "a crew and spare power: it works");
        Assert.True(Fix64.Abs(f.Economy.FixtureWaterworksEndemicFactor(0) - Fix64.FromRatio(6, 10)) < Tol);
        Assert.True(Fix64.Abs(f.Economy.FixtureSanitation(0) - Fix64.FromRatio(24, 100)) < Tol, $"{f.Economy.FixtureSanitation(0)}");

        BronzeFixture noEngine = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(new[] { "MED-16" }).ToArray());
        noEngine.Economy.FixtureSetTier(0, 1);
        noEngine.Economy.FixtureSetIronWork(0, "waterworks", 1);
        noEngine.RunSeasons(3);
        Assert.False(noEngine.Economy.FixtureWaterworksRunning(0), "no power, no effect");
        Assert.Equal(Fix64.One, noEngine.Economy.FixtureWaterworksEndemicFactor(0));
    }

    [Fact]
    public void Together_they_stack_under_one_cap_and_either_lifts_the_terrace_fever()
    {
        BronzeFixture f = Town("MED-12", "MED-16", "BLD-18");
        f.Economy.FixtureSetIronWork(0, "terrace_block", 1);
        Assert.True(Fix64.Abs(f.Economy.FixtureTerraceFeverFactor(0) - Fix64.FromRatio(12, 10)) < Tol, "no clean water: fever");
        f.Economy.FixtureSetIronWork(0, "sewer_system", 1);
        Assert.True(f.Economy.FixtureCleanWater(0));
        Assert.Equal(Fix64.One, f.Economy.FixtureTerraceFeverFactor(0));
        f.Economy.FixtureSetIronWork(0, "waterworks", 1);
        f.RunSeasons(3);
        Assert.True(f.Economy.FixtureWaterworksRunning(0));
        Fix64 both = f.Economy.FixtureSanitation(0);
        Assert.True(Fix64.Abs(both - (Fix64.One - Fix64.FromRatio(4, 10) * Fix64.FromRatio(76, 100))) < Tol, $"{both}");
        Assert.True(both <= Fix64.FromRatio(88, 100), "the cap leaves 12%");
    }

    [Fact]
    public void The_gates_need_the_project_a_town_and_for_the_pump_house_power_and_Discovery_has_neither()
    {
        BronzeFixture f = Town("MED-12", "MED-16");
        Assert.True(f.Economy.FixtureIronGateOpen(0, "sewer_system", includeAppetite: true), "160 people want a sewer");
        Assert.False(f.Economy.FixtureIronGateOpen(0, "waterworks", includeAppetite: false), "no power hours before the engine has fired");
        f.RunSeasons(2);                                                        // a fired engine puts hours in the ledger
        Assert.True(f.Economy.FixtureIronGateOpen(0, "waterworks", includeAppetite: true));
        f.Economy.FixtureSetIronWork(0, "sewer_system", 1);
        Assert.False(f.Economy.FixtureIronGateOpen(0, "sewer_system", includeAppetite: false), "one to a town");

        Assert.False(Town().Economy.FixtureIronGateOpen(0, "sewer_system", includeAppetite: false), "no MED-12");
        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(new[] { "MED-12", "MED-16" }).ToArray());
        d.Economy.FixtureSetTier(0, 1);
        Assert.False(d.Economy.FixtureIronGateOpen(0, "sewer_system", includeAppetite: false));
        Assert.False(d.Economy.FixtureIronGateOpen(0, "waterworks", includeAppetite: false));
    }
}
