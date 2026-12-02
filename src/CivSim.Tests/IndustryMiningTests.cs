using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>
/// Firedamp, the safety lamp and dynamite (M14 WP-E7-5 slice 3, docs/MVP/41 §5.1). Industry chapter only: a Discovery match has no firedamp and no dynamite blasting.
/// </summary>
public class IndustryMiningTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] DeepKit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "MIN-11" };
    private static readonly string[] LampKit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "MIN-11", "MIN-17" };

    /// <summary>A town with a Watt engine over a deep coal seam, run until the engine's coal want has opened and built a camp.</summary>
    private static (BronzeFixture Fixture, int Tile) DeepCamp(params string[] projects)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithDeepCoal(TestPack.Pack, Seed, 100, projects);
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        f.RunSeasons(8);
        int tile = f.Economy.FixtureCoalCampTile(0);
        Assert.True(tile >= 0 && f.Economy.FixtureCampBuilt(0, tile), "a built coal camp on the deep seam");
        return (f, tile);
    }

    private static int Strikes(BronzeFixture f, int tile, int seasons)
    {
        int n = 0;
        for (int season = 1000; season < 1000 + seasons; season++)
            if (f.Economy.FixtureFiredampStrikes(0, tile, season)) n++;
        f.Economy.FixtureClearFiredampVictims();
        return n;
    }

    [Fact]
    public void A_deep_camp_rolls_about_one_season_in_a_hundred_and_the_safety_lamp_cuts_that_by_four_fifths()
    {
        (BronzeFixture f, int tile) = DeepCamp(DeepKit);
        int plain = Strikes(f, tile, 20_000);
        Assert.InRange(plain, 140, 260);                       // 1%: 200 of 20,000 seasons, give or take the seeded draw
        Assert.Equal(plain, Strikes(f, tile, 20_000));         // the same seasons strike again: the roll is seeded, not random

        (BronzeFixture lamps, int lampTile) = DeepCamp(LampKit);
        int lit = Strikes(lamps, lampTile, 20_000);
        Assert.InRange(lit, 20, 70);                           // 0.2%: 40 of 20,000
        Assert.True(lit * 3 < plain, $"MIN-17 cuts firedamp by about 80%: {plain} -> {lit}");
    }

    [Fact]
    public void Firedamp_needs_an_Industry_match_MIN11_a_built_coal_camp_and_a_deep_seam()
    {
        (BronzeFixture f, int tile) = DeepCamp(DeepKit);
        Assert.True(Strikes(f, tile, 5_000) > 0);

        // No MIN-11: the deep seams are not opened.
        (BronzeFixture noMin, int t2) = DeepCamp(new[] { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07" });
        Assert.Equal(0, Strikes(noMin, t2, 5_000));

        // A shallow seam never has firedamp, even with MIN-11.
        BronzeFixture shallow = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, DeepKit);
        shallow.Economy.FixtureSetTier(0, 1);
        shallow.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        shallow.RunSeasons(8);
        int shallowTile = shallow.Economy.FixtureCoalCampTile(0);
        Assert.True(shallowTile >= 0);
        Assert.Equal(0, Strikes(shallow, shallowTile, 5_000));

        // Discovery has no firedamp at all.
        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithDeepCoal(TestPack.Pack, Seed, 100, DeepKit);
        disc.Economy.FixtureSetTier(0, 1);
        disc.Economy.FixtureSetIronWork(0, "atmospheric_engine", 1);
        disc.RunSeasons(8);
        int discTile = disc.Economy.FixtureCoalCampTile(0);
        Assert.True(discTile >= 0);
        Assert.Equal(0, Strikes(disc, discTile, 5_000));
    }

    [Fact]
    public void A_strike_kills_at_least_one_of_the_crew_in_that_seasons_death_pass_and_leaves_the_rest()
    {
        (BronzeFixture f, int tile) = DeepCamp(DeepKit);
        int crew = f.Economy.FixtureCampCrew(0, tile);
        Assert.True(crew >= 2, "a crew works the camp");
        int season = 5000;
        while (!f.Economy.FixtureFiredampStrikes(0, tile, season)) season++;      // the first striking season
        long[] victims = f.Economy.FixtureFiredampVictimIds();
        Assert.Equal(System.Math.Max(1, crew / 4), victims.Length);
        Assert.All(victims, id => Assert.True(f.Economy.FixtureFigureAlive(id)));

        f.RunSeasons(1);                                                          // the death pass of the next season takes them
        Assert.All(victims, id => Assert.False(f.Economy.FixtureFigureAlive(id), "a struck crew member is dead"));
        Assert.Equal(0, f.Economy.FixtureFiredampVictims);                       // and the list is empty again
    }

    [Fact]
    public void Dynamite_is_the_blasting_agent_where_it_is_in_store_and_is_paid_by_the_litre()
    {
        string[] kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "MIN-10", "NRG-06", "NRG-07", "MIN-11", "MIN-12", "CHM-11" };
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, kit);
        f.Economy.FixtureSetTier(0, 1);
        Assert.Equal(Fix64.One, f.Economy.FixtureBlastingOutput(0));                    // nothing in store: ordinary work
        f.Economy.FixtureSetGoodStock(0, "G-DYNAMITE", Fix64.FromInt(5));
        Fix64 blasting = f.Economy.FixtureBlastingOutput(0);
        Assert.Equal(Fix64.FromInt(4), blasting);        // at least MIN-12's own x2
        f.Economy.FixturePayBlasting(0, Fix64.FromInt(100));
        Assert.True(Fix64.Abs(f.Economy.FixtureIndustryGood(0, "G-DYNAMITE") - Fix64.FromInt(4)) < Fix64.FromRatio(1, 1000));  // 0.01 a litre: 100 litres cost 1

        // Powder is the fallback and is spent only when there is no dynamite.
        f.Economy.FixtureSetGoodStock(0, "G-DYNAMITE", Fix64.Zero);
        f.Economy.FixtureAddPowder(0, Fix64.FromInt(5));
        Assert.True(f.Economy.FixtureBlastingOutput(0) >= Fix64.FromInt(2));
        f.Economy.FixturePayBlasting(0, Fix64.FromInt(100));
        Assert.True(Fix64.Abs(f.Economy.FixturePowder(0) - Fix64.FromInt(3)) < Fix64.FromRatio(1, 1000));   // 0.02 a litre: 100 litres cost 2

        // Discovery has no dynamite blasting even with the same projects on the books.
        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 100, kit);
        disc.Economy.FixtureSetTier(0, 1);
        Assert.Equal(Fix64.One, disc.Economy.FixtureBlastingOutput(0));
    }
}
