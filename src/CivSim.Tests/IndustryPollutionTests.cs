using System;
using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>The factory town's pollution (M14 WP-E7-7 slice 1, docs/MVP/41 §5.3): written from a civilization's own KEY-7, felt as adult hazard and field yield, cut and moved by FIR-16. Industry only.</summary>
public class IndustryPollutionTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "MET-12", "MET-13", "MET-14", "FIR-12" };
    private static readonly Fix64 Tol = Fix64.FromRatio(1, 100);

    private static BronzeFixture Works(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        f.Economy.FixtureSetIronWork(0, "puddling_mill", 1);
        f.Economy.FixtureSetMetalFacilities(0, 0, 0);
        f.Economy.FixtureSetGoodStock(0, "G-IRON", Fix64.FromInt(400));
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(3000));
        f.RunSeasons(2);                                        // crews come into post and the engine fires
        return f;
    }

    private static int Site(BronzeFixture f) => f.Economy.SettlementLite(0).SiteTile;

    [Fact]
    public void A_civilization_with_its_own_KEY7_writes_pollution_to_its_site_and_half_as_much_beside_it()
    {
        BronzeFixture f = Works("KEY-7");
        Assert.True(f.Economy.FixturePollutionOn(0));
        Assert.True(f.Economy.FixturePollutionWorks(0) > Fix64.Zero, "a running mill and a fired engine smoke");
        f.Economy.FixtureClearPollution();
        f.Economy.FixtureEmitPollution(0);
        Fix64 site = f.Economy.FixturePollutionAt(Site(f));
        Fix64 works = f.Economy.FixturePollutionWorks(0);
        Assert.True(Fix64.Abs(site - works * 3) < Tol, $"site {site} for {works} works");
        Fix64 total = f.Economy.FixturePollutionTotal();
        Assert.True(total > site, "the ring beside the site is written too");
    }

    [Fact]
    public void Before_KEY7_the_E6_soot_rule_runs_and_no_pollution_is_written()
    {
        BronzeFixture f = Works();
        Assert.False(f.Economy.FixturePollutionOn(0));
        Assert.Equal(Fix64.Zero, f.Economy.FixturePollutionTotal());
        Assert.True(f.Economy.FixtureSootAt(Site(f)) > Fix64.Zero, "soot, not pollution");
        BronzeFixture later = Works("KEY-7");
        Assert.Equal(Fix64.Zero, later.Economy.FixtureSootAt(Site(later)));   // past KEY-7 the works write pollution instead
    }

    [Fact]
    public void Hazard_and_yield_follow_the_pollution_on_the_tile_and_Discovery_has_neither()
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, "KEY-7");
        int site = Site(f);
        Assert.Equal(Fix64.One, f.Economy.FixturePollutionHazardFactor(0));
        Assert.Equal(Fix64.One, f.Economy.FixturePollutionYieldFactor(site));
        f.Economy.FixtureSetPollution(site, Fix64.FromInt(100));
        Assert.True(Fix64.Abs(f.Economy.FixturePollutionHazardFactor(0) - Fix64.FromRatio(13, 10)) < Tol);
        Assert.True(Fix64.Abs(f.Economy.FixturePollutionYieldFactor(site) - Fix64.FromRatio(8, 10)) < Tol);
        f.Economy.FixtureSetPollution(site, Fix64.FromInt(50));
        Assert.True(Fix64.Abs(f.Economy.FixturePollutionHazardFactor(0) - Fix64.FromRatio(115, 100)) < Tol);

        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 120, "KEY-7");
        Assert.Equal(Fix64.One, d.Economy.FixturePollutionHazardFactor(0));
        Assert.Equal(Fix64.One, d.Economy.FixturePollutionYieldFactor(Site(d)));
        Assert.False(d.Economy.FixturePollutionOn(0));
    }

    [Fact]
    public void Pollution_fades_by_a_tenth_a_season()
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, "KEY-7");
        int site = Site(f);
        f.Economy.FixtureSetPollution(site, Fix64.FromInt(50));
        f.RunSeasons(1);
        Assert.True(Fix64.Abs(f.Economy.FixturePollutionAt(site) - Fix64.FromInt(45)) < Tol, $"{f.Economy.FixturePollutionAt(site)}");
        f.RunSeasons(1);
        Assert.True(Fix64.Abs(f.Economy.FixturePollutionAt(site) - Fix64.FromRatio(405, 10)) < Tol);
    }

    [Fact]
    public void FIR16_cuts_what_a_works_emits_by_forty_percent_and_moves_part_of_the_rest_two_tiles_away()
    {
        BronzeFixture plain = Works("KEY-7");
        BronzeFixture stacks = Works("KEY-7", "FIR-16");
        foreach (BronzeFixture f in new[] { plain, stacks }) { f.Economy.FixtureClearPollution(); f.Economy.FixtureEmitPollution(0); }
        Fix64 ratio = stacks.Economy.FixturePollutionTotal() / plain.Economy.FixturePollutionTotal();
        Assert.True(Fix64.Abs(ratio - Fix64.FromRatio(6, 10)) < Fix64.FromRatio(2, 100), $"total ratio {ratio}");
        Fix64 siteShare = stacks.Economy.FixturePollutionAt(Site(stacks)) / plain.Economy.FixturePollutionAt(Site(plain));
        Assert.True(siteShare < Fix64.FromRatio(6, 10), $"part of the site's emission moved away: {siteShare}");
        Assert.True(stacks.Economy.FixturePollutedTiles() > plain.Economy.FixturePollutedTiles(), "tiles two away now carry smoke");
    }
}
