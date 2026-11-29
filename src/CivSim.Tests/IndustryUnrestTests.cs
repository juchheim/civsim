using System;
using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>Unrest and strikes in the factory town (M14 WP-E7-7 slice 2, docs/MVP/41 §5.3): a reading, seeded strikes that idle the works, SOC-13, GOV-16 and GOV-13. Industry only.</summary>
public class IndustryUnrestTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "MET-12", "MET-13", "MET-14", "FIR-12", "MEC-10" };

    private static BronzeFixture Town(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        f.Economy.FixtureSetIronWork(0, "puddling_mill", 1);
        f.Economy.FixtureSetMetalFacilities(0, 0, 0);
        f.Economy.FixtureSetGoodStock(0, "G-IRON", Fix64.FromInt(400));
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(3000));
        f.RunSeasons(2);
        return f;
    }

    private static void Strain(BronzeFixture f)
    {
        f.Economy.FixtureSetFoodSecurity(0, Fix64.Zero);
        f.Economy.FixtureSetStoredCohesion(0, Fix64.FromRatio(6, 10));   // Cohesion 0
        f.Economy.FixtureSetPollution(f.Economy.SettlementLite(0).SiteTile, Fix64.FromInt(100));
    }

    [Fact]
    public void The_reading_sums_pollution_hunger_and_low_Cohesion_and_a_calm_town_reads_low()
    {
        BronzeFixture f = Town();
        int site = f.Economy.SettlementLite(0).SiteTile;
        f.Economy.FixtureSetPollution(site, Fix64.Zero);
        f.Economy.FixtureSetFoodSecurity(0, Fix64.One);
        f.Economy.FixtureSetStoredCohesion(0, Fix64.One);                 // Cohesion 67
        int calm = f.Economy.FixtureUnrest(0);
        Assert.True(calm <= 30, $"a calm factory town reads {calm}");
        Assert.Equal(0, f.Economy.FixtureStrikeOdds(0));
        f.Economy.FixtureSetPollution(site, Fix64.FromInt(100));
        Assert.Equal(calm + 25, f.Economy.FixtureUnrest(0));
        f.Economy.FixtureSetFoodSecurity(0, Fix64.Zero);
        Assert.Equal(calm + 25 + 30, f.Economy.FixtureUnrest(0));
    }

    [Fact]
    public void Odds_rise_eight_permille_a_point_over_thirty_and_SOC13_and_GOV16_halve_them_each()
    {
        BronzeFixture plain = Town(), soc = Town("SOC-13"), both = Town("SOC-13", "GOV-16");
        foreach (BronzeFixture f in new[] { plain, soc, both }) Strain(f);
        int u = plain.Economy.FixtureUnrest(0);
        Assert.True(u > 60, $"strained reading {u}");
        int expected = Math.Min(400, (u - 30) * 8);
        Assert.Equal(expected, plain.Economy.FixtureStrikeOdds(0));
        Assert.True(Math.Abs(soc.Economy.FixtureStrikeOdds(0) - expected / 2) <= 1, $"SOC-13 {soc.Economy.FixtureStrikeOdds(0)} of {expected}");
        Assert.True(Math.Abs(both.Economy.FixtureStrikeOdds(0) - expected / 4) <= 1, $"both {both.Economy.FixtureStrikeOdds(0)} of {expected}");
    }

    [Fact]
    public void A_strike_idles_the_mills_for_the_season_and_the_works_return_after_it()
    {
        BronzeFixture f = Town();
        Assert.True(f.Economy.FixtureMills(0).Puddling > 0, "the mill runs");
        f.Economy.FixtureSetStrike(0, true, 1);
        Assert.True(f.Economy.FixtureStrikeOn(0));
        Assert.Equal(0, f.Economy.FixtureMills(0).Puddling);
        f.Economy.FixtureSetStrike(0, false, 1);
        Assert.True(f.Economy.FixtureMills(0).Puddling > 0);
    }

    [Fact]
    public void Strikes_are_seeded_never_in_a_calm_town_and_the_same_in_a_replay()
    {
        bool[] Pattern()
        {
            BronzeFixture f = Town();
            var seen = new bool[12];
            for (int i = 0; i < seen.Length; i++) { Strain(f); f.RunSeasons(1); seen[i] = f.Economy.FixtureStrikeOn(0); }
            return seen;
        }
        bool[] a = Pattern(), b = Pattern();
        Assert.Equal(a, b);
        Assert.Contains(true, a);

        BronzeFixture calm = Town();
        for (int i = 0; i < 12; i++)
        {
            calm.Economy.FixtureSetPollution(calm.Economy.SettlementLite(0).SiteTile, Fix64.Zero);
            calm.Economy.FixtureSetFoodSecurity(0, Fix64.One);
            calm.Economy.FixtureSetStoredCohesion(0, Fix64.One);
            calm.RunSeasons(1);
            Assert.False(calm.Economy.FixtureStrikeOn(0), $"season {i}");
        }
    }

    [Fact]
    public void Factory_work_drains_Cohesion_and_SOC13_halves_it_and_a_run_of_strikes_feeds_secession_less_under_GOV13()
    {
        BronzeFixture f = Town();
        Assert.Equal(0, f.Economy.FixtureFactoryDrain(0));                // no factory: no drain
        BronzeFixture Factory(params string[] extra)
        {
            BronzeFixture g = Town(extra);
            g.Economy.FixtureSetIronWork(0, "factory", 1);
            g.RunSeasons(3);                                              // operatives take their posts
            return g;
        }
        BronzeFixture drained = Factory();
        Assert.Equal(6, drained.Economy.FixtureFactoryDrain(0));
        Assert.Equal(3, Factory("SOC-13").Economy.FixtureFactoryDrain(0));

        f.Economy.FixtureSetStrike(0, true, 2);
        Assert.True(f.Economy.FixtureStrikeFeeds(0, 20, 5), "a run of strikes with Cohesion 20 feeds the counter");
        Assert.False(f.Economy.FixtureStrikeFeeds(0, 40, 5), "not at Cohesion 40");
        f.Economy.FixtureSetStrike(0, false, 1);
        Assert.False(f.Economy.FixtureStrikeFeeds(0, 20, 5), "one strike is not a run");

        BronzeFixture gov = Town("GOV-13");
        gov.Economy.FixtureSetStrike(0, true, 3);
        int fed = Enumerable.Range(0, 400).Count(season => gov.Economy.FixtureStrikeFeeds(0, 20, season));
        Assert.InRange(fed, 240, 320);                                    // about 70% of the seasons count
    }

    [Fact]
    public void GOV16_caps_factory_coverage_at_eighty_five_percent_and_Discovery_has_no_strikes()
    {
        BronzeFixture capped = Town("GOV-16");
        capped.Economy.FixtureSetIronWork(0, "factory", 1);
        capped.RunSeasons(3);
        Assert.True(capped.Economy.FixtureFactoryCoverage(0) <= Fix64.FromRatio(85, 100));
        BronzeFixture free = Town();
        free.Economy.FixtureSetIronWork(0, "factory", 1);
        free.RunSeasons(3);
        Assert.True(free.Economy.FixtureFactoryCoverage(0) > Fix64.Zero, "the factory works");
        Assert.True(free.Economy.FixtureFactoryCoverage(0) >= capped.Economy.FixtureFactoryCoverage(0));

        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Kit);
        d.Economy.FixtureSetIronWork(0, "factory", 1);
        d.RunSeasons(3);
        Assert.False(d.Economy.FixtureStrikeOn(0));
        Assert.Equal(0, d.Economy.FixtureFactoryDrain(0));
    }

    [Fact]
    public void The_Council_sees_strikes_and_smoke_as_urgency()
    {
        BronzeFixture f = Town();
        int civ = f.Economy.FixtureCivOf(0);
        int site = f.Economy.SettlementLite(0).SiteTile;
        f.Economy.FixtureSetPollution(site, Fix64.Zero);
        f.Economy.FixtureSetFoodSecurity(0, Fix64.One);
        f.Economy.FixtureSetStoredCohesion(0, Fix64.One);
        Assert.Equal(Fix64.Zero, f.Economy.FactoryUnrestShare(civ));
        Assert.Equal(Fix64.Zero, f.Economy.SmokeShare(civ));
        Strain(f);
        Assert.True(Fix64.One == f.Economy.FactoryUnrestShare(civ), "the one factory town is restless");
        Assert.True(Fix64.One == f.Economy.SmokeShare(civ), "and its tile is smoky");

        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Kit);
        Assert.Equal(Fix64.Zero, d.Economy.FactoryUnrestShare(0));
        Assert.Equal(Fix64.Zero, d.Economy.SmokeShare(0));
    }
}
