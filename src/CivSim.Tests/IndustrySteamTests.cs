using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>
/// The Watt engine and INQ-12 in the shared power ledger (M14 WP-E7-5 slice 1, docs/MVP/41 §5.1, e7_power_oracle Part A). Industry chapter only:
/// every Discovery behaviour of the atmospheric engine is untouched (DiscoverySteamTests).
/// </summary>
public class IndustrySteamTests
{
    private const ulong Seed = 20261019;
    private const string Watt = "watt_engine", Atmospheric = "atmospheric_engine";
    private static readonly string[] SteamKit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06" };
    private static readonly string[] WattKit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07" };

    private static BronzeFixture Industry(params string[] projects) => BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, projects);
    private static BronzeFixture Discovery(params string[] projects) => BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 100, projects);

    private static BronzeFixture Town(BronzeFixture f)
    {
        f.Economy.FixtureSetTier(0, 1);
        return f;
    }

    [Fact]
    public void The_Watt_gate_needs_NRG07_a_town_coal_an_Industry_match_and_counts_both_engine_kinds_against_two()
    {
        Assert.True(Town(Industry(WattKit)).Economy.FixtureIronGateOpen(0, Watt, includeAppetite: false));
        Assert.False(Town(Industry(SteamKit)).Economy.FixtureIronGateOpen(0, Watt, includeAppetite: false), "NRG-07 not learned");
        Assert.False(Industry(WattKit).Economy.FixtureIronGateOpen(0, Watt, includeAppetite: false), "a village is not a town");
        Assert.False(Town(Discovery(WattKit)).Economy.FixtureIronGateOpen(0, Watt, includeAppetite: false), "a Discovery match has no Watt engine");

        BronzeFixture mixed = Town(Industry(WattKit));
        mixed.Economy.FixtureSetIronWork(0, Atmospheric, 1);
        Assert.True(mixed.Economy.FixtureIronGateOpen(0, Watt, includeAppetite: false), "one atmospheric engine leaves room for one Watt engine");
        mixed.Economy.FixtureSetIronWork(0, Watt, 1);
        Assert.False(mixed.Economy.FixtureIronGateOpen(0, Watt, includeAppetite: false), "two engines of either kind fill the town");

        BronzeFixture two = Town(Industry(WattKit));
        two.Economy.FixtureSetIronWork(0, Watt, 2);
        Assert.False(two.Economy.FixtureIronGateOpen(0, Watt, includeAppetite: false));
    }

    [Fact]
    public void Once_NRG07_is_learned_the_Watt_engine_takes_over_from_new_atmospheric_builds()
    {
        Assert.True(Town(Industry(SteamKit)).Economy.FixtureIronGateOpen(0, Atmospheric, includeAppetite: false));
        Assert.False(Town(Industry(WattKit)).Economy.FixtureIronGateOpen(0, Atmospheric, includeAppetite: false), "no new atmospheric engine beside a Watt one");
        Assert.True(Town(Discovery(WattKit)).Economy.FixtureIronGateOpen(0, Atmospheric, includeAppetite: false), "Discovery keeps the atmospheric engine even with NRG-07 on the books");
    }

    [Fact]
    public void A_staffed_Watt_engine_gives_thirty_units_on_ten_litres_and_INQ12_cuts_the_coal_by_a_seventh_of_a_seventh()
    {
        BronzeFixture f = Town(Industry(WattKit));
        f.Economy.FixtureSetIronWork(0, Watt, 1);
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        f.Economy.FixtureStaffAndBurnEngines(0, engineers: 2);
        var fired = f.Economy.SteamReadout(0);
        Assert.Equal((1, 1), (fired.Engines, fired.Staffed));
        Assert.Equal(Fix64.FromInt(30), fired.Units);                                   // three times the atmospheric engine
        Assert.Equal(Fix64.FromInt(40), f.Economy.CoalStock(0));                        // on the same 10 L
        Assert.Equal(Fix64.FromInt(30), f.Economy.FixtureMillPowerLedger(0).AvailablePowerHours);

        BronzeFixture thermo = Town(Industry(new[] { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "INQ-12" }));
        thermo.Economy.FixtureSetIronWork(0, Watt, 1);
        thermo.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        thermo.Economy.FixtureStaffAndBurnEngines(0, engineers: 2);
        Assert.Equal(Fix64.FromInt(30), thermo.Economy.SteamReadout(0).Units);          // INQ-12 adds no power...
        Fix64 burned = Fix64.FromInt(50) - thermo.Economy.CoalStock(0);
        Assert.True(burned < Fix64.FromInt(8) && burned > Fix64.FromInt(7), $"...it burns 10 x 5/7 = 7.14 L, not 10: burned {burned}");
    }

    [Fact]
    public void A_part_fed_Watt_engine_gives_part_power_in_proportion_and_a_coalless_or_crewless_one_idles()
    {
        BronzeFixture some = Town(Industry(WattKit));
        some.Economy.FixtureSetIronWork(0, Watt, 1);
        some.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(5));
        some.Economy.FixtureStaffAndBurnEngines(0, engineers: 2);
        Assert.Equal(Fix64.FromInt(15), some.Economy.SteamReadout(0).Units);            // half the coal, half the units
        Assert.Equal(Fix64.Zero, some.Economy.CoalStock(0));

        BronzeFixture dry = Town(Industry(WattKit));
        dry.Economy.FixtureSetIronWork(0, Watt, 1);
        dry.Economy.FixtureStaffAndBurnEngines(0, engineers: 2);
        Assert.Equal(Fix64.Zero, dry.Economy.SteamReadout(0).Units);

        BronzeFixture crewless = Town(Industry(WattKit));
        crewless.Economy.FixtureSetIronWork(0, Watt, 1);
        crewless.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        crewless.Economy.FixtureStaffAndBurnEngines(0, engineers: 1);
        Assert.Equal(Fix64.Zero, crewless.Economy.SteamReadout(0).Units);
        Assert.Equal(Fix64.FromInt(50), crewless.Economy.CoalStock(0));
    }

    [Fact]
    public void Mixed_engines_fire_the_Watt_engine_first_and_the_ledger_adds_them_without_a_stacking_multiplier()
    {
        BronzeFixture f = Town(Industry(WattKit));
        f.Economy.FixtureSetIronWork(0, Watt, 1);
        f.Economy.FixtureSetIronWork(0, Atmospheric, 1);
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        f.Economy.FixtureStaffAndBurnEngines(0, engineers: 2);              // one crew: the Watt engine is fired
        Assert.Equal(Fix64.FromInt(30), f.Economy.SteamReadout(0).Units);
        f.Economy.FixtureStaffAndBurnEngines(0, engineers: 2);              // a second crew: the atmospheric engine joins
        var both = f.Economy.SteamReadout(0);
        Assert.Equal((2, 2), (both.Engines, both.Staffed));
        Assert.Equal(Fix64.FromInt(40), both.Units);                          // 30 + 10, one ledger
        Assert.Equal(Fix64.FromInt(40), f.Economy.FixtureMillPowerLedger(0).AvailablePowerHours);
    }

    [Fact]
    public void A_Watt_engine_pumps_a_flooded_seam_like_an_atmospheric_one_and_Discovery_bytes_do_not_know_the_Watt_engine()
    {
        BronzeFixture f = Town(BronzeFixture.CreateIndustryWithDeepCoal(TestPack.Pack, Seed, 100, WattKit));
        f.Economy.FixtureSetIronWork(0, Watt, 1);
        f.RunSeasons(6);
        int tile = f.Economy.FixtureCoalCampTile(0);
        Assert.True(tile >= 0, "the engine's coal want opened a coal camp");
        Assert.Equal(1, f.Economy.SteamReadout(0).Staffed);

        // The snapshot of a Discovery economy carries exactly the kinds up to the Renaissance Palace; Industry adds the E7 works.
        Assert.True(Industry(WattKit).Economy.FixtureIronKindCount > Discovery(WattKit).Economy.FixtureIronKindCount);
    }

    [Fact]
    public void MIN11_doubles_a_pumped_deep_seam_but_only_where_an_engine_pumps_it_and_only_in_Industry()
    {
        string[] kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "MIN-11" };
        BronzeFixture f = Town(BronzeFixture.CreateIndustryWithDeepCoal(TestPack.Pack, Seed, 100, kit));
        f.Economy.FixtureSetIronWork(0, Watt, 1);
        f.RunSeasons(6);
        int tile = f.Economy.FixtureCoalCampTile(0);
        Assert.True(tile >= 0);

        f.Economy.FixtureSetIronWork(0, Watt, 0);
        f.Economy.FixtureStaffAndBurnEngines(0, engineers: 0);
        Assert.Equal(Fix64.Half, f.Economy.FixtureFloodedSeamFactor(0, tile));          // flooded: MIN-11 does not help a seam nothing pumps
        f.Economy.FixtureSetIronWork(0, Watt, 1);
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        f.Economy.FixtureStaffAndBurnEngines(0, engineers: 2);
        Assert.True(f.Economy.SteamReadout(0).Pumping);
        Assert.Equal(Fix64.FromInt(2), f.Economy.FixtureFloodedSeamFactor(0, tile));     // pumped and MIN-11: twice a dry seam

        BronzeFixture noMin = Town(BronzeFixture.CreateIndustryWithDeepCoal(TestPack.Pack, Seed, 100, WattKit));
        noMin.Economy.FixtureSetIronWork(0, Watt, 1);
        noMin.RunSeasons(6);
        int t2 = noMin.Economy.FixtureCoalCampTile(0);
        noMin.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        noMin.Economy.FixtureStaffAndBurnEngines(0, engineers: 2);
        Assert.Equal(Fix64.One, noMin.Economy.FixtureFloodedSeamFactor(0, t2));          // pumped, no MIN-11: a dry seam's yield

        // Discovery never doubles, whatever it has on the books.
        BronzeFixture disc = Town(BronzeFixture.CreateDiscoveryWithDeepCoal(TestPack.Pack, Seed, 100, kit));
        disc.Economy.FixtureSetIronWork(0, Atmospheric, 1);
        disc.RunSeasons(6);
        int t3 = disc.Economy.FixtureCoalCampTile(0);
        disc.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        disc.Economy.FixtureStaffAndBurnEngines(0, engineers: 2);
        Assert.Equal(Fix64.One, disc.Economy.FixtureFloodedSeamFactor(0, t3));
    }
}
