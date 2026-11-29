using System;
using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>Boom and bust (TRD-12) and terraced housing (BLD-18) (M14 WP-E7-7 slice 3, docs/MVP/41 §5.3). Industry only.</summary>
public class IndustryTownTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "MET-12", "MET-13", "MET-14", "FIR-12", "MEC-10" };

    private static BronzeFixture Town(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(3000));
        f.RunSeasons(2);
        return f;
    }

    private static int FirstYear(BronzeFixture f, bool bust) => Enumerable.Range(0, 200).First(y => f.Economy.FixtureBustYearAt(0, y) == bust);

    [Fact]
    public void One_year_in_five_is_a_bust_seeded_and_only_with_TRD12_in_Industry()
    {
        BronzeFixture f = Town("TRD-12");
        bool[] a = Enumerable.Range(0, 400).Select(y => f.Economy.FixtureBustYearAt(0, y)).ToArray();
        bool[] b = Enumerable.Range(0, 400).Take(40).Select(y => Town("TRD-12").Economy.FixtureBustYearAt(0, y)).ToArray();
        Assert.Equal(a.Take(40), b);                                  // the same in a replay
        int busts = a.Count(x => x);
        Assert.InRange(busts, 55, 105);                                // about 80 in 400 years
        BronzeFixture none = Town();
        Assert.DoesNotContain(true, Enumerable.Range(0, 200).Select(y => none.Economy.FixtureBustYearAt(0, y)));
        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(new[] { "TRD-12" }).ToArray());
        Assert.DoesNotContain(true, Enumerable.Range(0, 200).Select(y => d.Economy.FixtureBustYearAt(0, y)));
    }

    [Fact]
    public void A_bust_runs_the_factory_at_four_fifths_and_stops_a_new_factory_from_starting()
    {
        BronzeFixture f = Town("TRD-12");
        f.Economy.FixtureYearOverride = FirstYear(f, bust: false);
        Assert.NotEqual(BuildWhy.BustNoStart, f.Economy.FixtureIronGate(0, "factory", false).Why);
        f.Economy.FixtureSetIronWork(0, "factory", 1);
        f.RunSeasons(3);                                              // operatives take their posts
        Fix64 boom = f.Economy.FixtureFactoryCoverage(0);
        Assert.True(boom > Fix64.Zero, "the factory works");
        f.Economy.FixtureYearOverride = FirstYear(f, bust: true);
        Fix64 bust = f.Economy.FixtureFactoryCoverage(0);
        Assert.True(Fix64.Abs(bust - boom * Fix64.FromRatio(8, 10)) < Fix64.FromRatio(1, 1000), $"boom {boom}, bust {bust}");

        BronzeFixture g = Town("TRD-12");
        g.Economy.FixtureYearOverride = FirstYear(g, bust: true);
        Assert.Equal(BuildWhy.BustNoStart, g.Economy.FixtureIronGate(0, "factory", false).Why);
    }

    [Fact]
    public void TRD12_halves_the_labor_of_a_factory_and_of_nothing_else()
    {
        BronzeFixture plain = Town(), capital = Town("TRD-12");
        Fix64 ratio = capital.Economy.FixtureIronLabor(0, "factory") / plain.Economy.FixtureIronLabor(0, "factory");
        Assert.True(Fix64.Abs(ratio - Fix64.Half) < Fix64.FromRatio(1, 100), $"factory labor ratio {ratio}");
        Assert.Equal(plain.Economy.FixtureIronLabor(0, "puddling_mill"), capital.Economy.FixtureIronLabor(0, "puddling_mill"));
    }

    [Fact]
    public void A_terrace_block_raises_the_housing_cap_by_three_tenths_and_brings_crowding_fever_without_clean_water()
    {
        BronzeFixture f = Town("BLD-18");
        Fix64 before = f.Economy.FixtureHousingCap(0);
        Assert.Equal(Fix64.One, f.Economy.FixtureTerraceFeverFactor(0));
        Assert.Equal(Fix64.One, f.Economy.FixtureTerraceHousingFactor(0));
        f.Economy.FixtureSetIronWork(0, "terrace_block", 1);
        Fix64 after = f.Economy.FixtureHousingCap(0);
        Assert.True(Fix64.Abs(after / before - Fix64.FromRatio(13, 10)) < Fix64.FromRatio(1, 100), $"{before} -> {after}");
        Assert.True(Fix64.Abs(f.Economy.FixtureTerraceFeverFactor(0) - Fix64.FromRatio(12, 10)) < Fix64.FromRatio(1, 1000));

        BronzeFixture unlearned = Town();                              // a block without BLD-18 does nothing
        unlearned.Economy.FixtureSetIronWork(0, "terrace_block", 1);
        Assert.Equal(Fix64.One, unlearned.Economy.FixtureTerraceHousingFactor(0));
        Assert.Equal(Fix64.One, unlearned.Economy.FixtureTerraceFeverFactor(0));
    }

    [Fact]
    public void The_terrace_block_gate_needs_BLD18_a_town_one_to_a_town_a_crowded_town_and_an_Industry_match()
    {
        BronzeFixture f = Town("BLD-18");
        Assert.True(f.Economy.FixtureIronGateOpen(0, "terrace_block", includeAppetite: false));
        f.Economy.FixtureSetIronWork(0, "terrace_block", 1);
        Assert.False(f.Economy.FixtureIronGateOpen(0, "terrace_block", includeAppetite: false), "one to a town");

        Assert.False(Town().Economy.FixtureIronGateOpen(0, "terrace_block", includeAppetite: false), "no BLD-18");
        BronzeFixture hamlet = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(new[] { "BLD-18" }).ToArray());
        Assert.False(hamlet.Economy.FixtureIronGateOpen(0, "terrace_block", includeAppetite: false), "a village is not a town");
        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(new[] { "BLD-18" }).ToArray());
        d.Economy.FixtureSetTier(0, 1);
        Assert.False(d.Economy.FixtureIronGateOpen(0, "terrace_block", includeAppetite: false));
    }
}
