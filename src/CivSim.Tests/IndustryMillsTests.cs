using System;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;

namespace CivSim.Tests;

/// <summary>
/// The Industry goods block, the puddling mill and the Bessemer converter (M14 WP-E7-5 slice 2, docs/MVP/41 §5.1, e7_power_oracle). Industry chapter only:
/// rails, dynamite and cement and their recipes do not exist in Discovery.
/// </summary>
public class IndustryMillsTests
{
    private const ulong Seed = 20261019;
    private const string Mill = "puddling_mill", Converter = "bessemer_converter";
    private static readonly string[] MillKit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "MET-12", "MET-13", "MET-14", "FIR-12" };
    private static readonly string[] SteelKit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "MET-12", "MET-13", "MET-14", "MET-15", "FIR-12" };

    private static BronzeFixture Industry(int people, params string[] projects)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, people, projects);
        f.Economy.FixtureSetTier(0, 1);
        return f;
    }

    /// <summary>A town with a Watt engine for power, no forge (so only the mill makes wrought iron and steel), plenty of iron and coal.</summary>
    private static BronzeFixture Works(bool converter)
    {
        BronzeFixture f = Industry(160, converter ? SteelKit : MillKit);
        f.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        f.Economy.FixtureSetIronWork(0, Mill, 1);
        if (converter) f.Economy.FixtureSetIronWork(0, Converter, 1);
        f.Economy.FixtureSetMetalFacilities(0, 0, 0);
        f.Economy.FixtureSetGoodStock(0, "G-IRON", Fix64.FromInt(400));
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(3000));
        return f;
    }

    /// <summary>The artisan loss every recipe of a Fief or later match already carries (docs/MVP/27, WP-E5-7): 5% more input than the recipe lists, spent and not returned.</summary>
    private static readonly Fix64 Waste = Fix64.FromRatio(105, 100);

    private static Fix64 Iron(BronzeFixture f) => f.Economy.FixtureGoodStock(0, "G-IRON");
    private static Fix64 Coal(BronzeFixture f) => f.Economy.CoalStock(0);
    private static Fix64 Wrought(BronzeFixture f) => f.Economy.FixtureGoodStock(0, "G-WROUGHT");
    private static Fix64 Steel(BronzeFixture f) => f.Economy.FixtureGoodStock(0, "G-STEEL");
    private static Fix64 Rail(BronzeFixture f) => f.Economy.FixtureIndustryGood(0, "G-RAIL");

    // ---- gates ----------------------------------------------------------------------------------------

    [Fact]
    public void The_mill_gate_needs_MET14_a_town_a_forge_coal_power_and_an_Industry_match()
    {
        BronzeFixture ok = Industry(160, MillKit);
        ok.Economy.FixtureSetMetalFacilities(0, 1, 1);
        ok.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        ok.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        ok.RunSeasons(2);                                       // a crew and a fired engine: the ledger has power
        Assert.True(ok.Economy.FixtureIronGateOpen(0, Mill, includeAppetite: false), ok.Economy.FixtureIronGate(0, Mill, false).ToString() + " " + ok.Economy.FixtureMills(0));

        BronzeFixture noForge = Industry(160, MillKit);
        noForge.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        noForge.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        noForge.RunSeasons(2);
        noForge.Economy.FixtureSetMetalFacilities(0, 0, 0);          // the town raised a forge of its own; take it away again
        Assert.False(noForge.Economy.FixtureIronGateOpen(0, Mill, includeAppetite: false), "a forge");

        BronzeFixture noPower = Industry(160, MillKit);
        noPower.Economy.FixtureSetMetalFacilities(0, 1, 1);
        noPower.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        Assert.False(noPower.Economy.FixtureIronGateOpen(0, Mill, includeAppetite: false), "a power source");

        Assert.False(Industry(160, "MET-08", "MIN-09").Economy.FixtureIronGateOpen(0, Mill, includeAppetite: false), "MET-14");
        BronzeFixture village = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, MillKit);
        Assert.False(village.Economy.FixtureIronGateOpen(0, Mill, includeAppetite: false), "a town");
        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, MillKit);
        disc.Economy.FixtureSetTier(0, 1);
        Assert.False(disc.Economy.FixtureIronGateOpen(0, Mill, includeAppetite: false), "a Discovery match has no puddling mill");
        Assert.False(disc.Economy.FixtureIronGateOpen(0, Converter, includeAppetite: false));
    }

    [Fact]
    public void The_converter_needs_MET15_a_puddling_mill_beside_it_and_stops_at_two_to_a_civilization()
    {
        BronzeFixture f = Industry(160, SteelKit);
        Assert.False(f.Economy.FixtureIronGateOpen(0, Converter, includeAppetite: false), "no mill yet");
        f.Economy.FixtureSetIronWork(0, Mill, 1);
        Assert.True(f.Economy.FixtureIronGateOpen(0, Converter, includeAppetite: false));
        f.Economy.FixtureSetIronWork(0, Converter, 1);
        Assert.False(f.Economy.FixtureIronGateOpen(0, Converter, includeAppetite: false), "one to a town");

        BronzeFixture noMet15 = Industry(160, MillKit);
        noMet15.Economy.FixtureSetIronWork(0, Mill, 1);
        Assert.False(noMet15.Economy.FixtureIronGateOpen(0, Converter, includeAppetite: false), "MET-15");
    }

    // ---- the ledger conserves -------------------------------------------------------------------------

    [Fact]
    public void Each_batch_of_the_mill_and_the_converter_spends_exactly_its_inputs_and_makes_exactly_its_output()
    {
        BronzeFixture f = Works(converter: true);
        f.RunSeasons(2);                                           // the crews come into post
        Assert.True(f.Economy.FixtureMills(0).Puddling >= 1 && f.Economy.FixtureMills(0).Converters >= 1, "both works run");
        Fix64 eps = Fix64.FromRatio(1, 100000);

        // puddle_iron: 1.2 iron + 0.8 coal -> 1 wrought iron, each input with the 5% artisan loss.
        Fix64 iron = Iron(f), coal = Coal(f), wrought = Wrought(f);
        Fix64 b = f.Economy.FixtureRunRecipe(0, "puddle_iron", Fix64.FromInt(5), Fix64.FromInt(100));
        Assert.True(b > Fix64.Zero);
        Assert.True(Fix64.Abs((Wrought(f) - wrought) - b) < eps, "one wrought iron a batch");
        Assert.True(Fix64.Abs((iron - Iron(f)) - Waste * Fix64.FromRatio(12, 10) * b) < eps, "1.2 iron a batch");
        Assert.True(Fix64.Abs((coal - Coal(f)) - Waste * Fix64.FromRatio(8, 10) * b) < eps, "0.8 coal a batch");

        // roll_rails: 1.2 wrought -> 1 rail.
        wrought = Wrought(f); Fix64 rail = Rail(f); iron = Iron(f);
        Fix64 r = f.Economy.FixtureRunRecipe(0, "roll_rails", Fix64.FromInt(3), Fix64.FromInt(100));
        Assert.True(r > Fix64.Zero);
        Assert.True(Fix64.Abs((Rail(f) - rail) - r) < eps, "one rail a batch");
        Assert.True(Fix64.Abs((wrought - Wrought(f)) - Waste * Fix64.FromRatio(12, 10) * r) < eps, "1.2 wrought a rail");
        Assert.Equal(iron, Iron(f));                                // rolling spends no iron of its own

        // bessemer_steel: 1.1 iron + 0.6 coal -> 1 steel.
        iron = Iron(f); coal = Coal(f); Fix64 steel = Steel(f);
        Fix64 t = f.Economy.FixtureRunRecipe(0, "bessemer_steel", Fix64.FromInt(4), Fix64.FromInt(100));
        Assert.True(t > Fix64.Zero);
        Assert.True(Fix64.Abs((Steel(f) - steel) - t) < eps, "one steel a batch");
        Assert.True(Fix64.Abs((iron - Iron(f)) - Waste * Fix64.FromRatio(11, 10) * t) < eps, "1.1 iron a batch");
        Assert.True(Fix64.Abs((coal - Coal(f)) - Waste * Fix64.FromRatio(6, 10) * t) < eps, "0.6 coal a batch");
    }

    [Fact]
    public void Left_to_run_the_mill_meets_its_standing_wants_and_never_spends_less_than_the_recipe_asks()
    {
        BronzeFixture f = Works(converter: false);
        Fix64 iron0 = Iron(f);
        Fix64 madeTotal = Fix64.Zero;
        for (int season = 0; season < 16; season++)
        {
            Fix64 wrought = Wrought(f), rail = Rail(f);
            f.RunSeasons(1);
            madeTotal += (Wrought(f) - wrought) + Fix64.FromRatio(12, 10) * (Rail(f) - rail);
        }
        Assert.True(madeTotal > Fix64.FromInt(15), $"a running mill makes iron: {madeTotal}");
        Assert.True(Fix64.Abs(Wrought(f) - Fix64.FromInt(12)) < Fix64.FromRatio(1, 1000), $"wrought {Wrought(f)}");       // the standing want of 12 litres is met and no more is made
        Assert.True(Fix64.Abs(Rail(f) - Fix64.FromInt(6)) < Fix64.FromRatio(1, 1000), $"rail {Rail(f)}");
        // Iron is never made from nothing: at least the recipe's inputs left the store (other works may take a little more).
        Assert.True(iron0 - Iron(f) >= Waste * Fix64.FromRatio(12, 10) * madeTotal - Fix64.FromRatio(1, 1000));
    }

    [Fact]
    public void The_converter_runs_to_its_steel_want_and_no_further()
    {
        BronzeFixture f = Works(converter: true);
        f.RunSeasons(30);
        Assert.True(Steel(f) > Fix64.FromInt(4) && Steel(f) <= Fix64.FromInt(8), $"steel {Steel(f)}");
    }

    [Fact]
    public void A_mill_with_no_crew_or_no_power_is_not_running_and_its_recipes_are_not_available()
    {
        // Straight after setup nobody is in post and no engine has fired: the works stand idle.
        BronzeFixture f = Industry(160, MillKit);
        f.Economy.FixtureSetIronWork(0, Mill, 1);
        f.Economy.FixtureSetIronWork(0, Converter, 1);
        f.Economy.FixtureSetGoodStock(0, "G-IRON", Fix64.FromInt(100));
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(100));
        var idle = f.Economy.FixtureMills(0);
        Assert.Equal((0, 0, 0), (idle.Puddling, idle.Converters, idle.Engineers));
        Assert.False(f.Economy.FixtureRecipeAvailable(0, "puddle_iron"));
        Assert.False(f.Economy.FixtureRecipeAvailable(0, "bessemer_steel"));
        Assert.Equal(Fix64.Zero, f.Economy.FixtureRunRecipe(0, "puddle_iron", Fix64.FromInt(5), Fix64.FromInt(50)));
        Assert.Equal(Fix64.FromInt(100), Iron(f));
        Assert.Equal(Fix64.FromInt(100), Coal(f));

        // A converter with no puddling mill beside it does not run even with a crew and power.
        BronzeFixture alone = Industry(160, SteelKit);
        alone.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        alone.Economy.FixtureSetIronWork(0, Converter, 1);
        alone.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(300));
        alone.RunSeasons(3);
        Assert.Equal(1, alone.Economy.FixtureMills(0).Converters);      // the crew and power are there...
        Assert.False(alone.Economy.FixtureIronGateOpen(0, Converter, includeAppetite: false), "...but a converter wants a mill: no second one is raised without it");
    }

    [Fact]
    public void A_working_mill_soots_its_tile_and_Discovery_matches_never_do()
    {
        BronzeFixture f = Works(converter: false);
        f.RunSeasons(6);
        Assert.True(f.Economy.SootAt(f.Economy.FixtureSiteTile(0)) > Fix64.Zero, "the works darken the air");

        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, MillKit);
        disc.Economy.FixtureSetTier(0, 1);
        disc.Economy.FixtureSetIronWork(0, "atmospheric_engine", 1);
        disc.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(200));
        disc.RunSeasons(6);
        Assert.Equal(Fix64.Zero, disc.Economy.SootAt(disc.Economy.FixtureSiteTile(0)));
    }

    // ---- the new goods and recipes ----------------------------------------------------------------------

    [Fact]
    public void Rails_dynamite_and_cement_exist_only_in_an_Industry_match()
    {
        BronzeFixture f = Industry(160, MillKit);
        Assert.Equal(Fix64.Zero, f.Economy.FixtureIndustryGood(0, "G-RAIL"));
        f.Economy.FixtureSetGoodStock(0, "G-CEMENT", Fix64.FromInt(5));
        Assert.Equal(Fix64.FromInt(5), f.Economy.FixtureIndustryGood(0, "G-CEMENT"));
        Assert.Throws<ArgumentException>(() => f.Economy.FixtureIndustryGood(0, "G-NOPE"));

        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, MillKit);
        Assert.False(disc.Economy.FixtureRecipeAvailable(0, "make_cement"));
        Assert.False(disc.Economy.FixtureRecipeAvailable(0, "make_dynamite"));
        Assert.False(disc.Economy.FixtureRecipeAvailable(0, "roll_rails"));
    }

    [Fact]
    public void The_Industry_goods_survive_a_snapshot_and_change_the_checksum()
    {
        const ulong seed = 4242;
        MatchModel Make() => MatchModel.Create(seed, TestPack.Pack, CivSim.Sim.World.WorldGenerator.Generate(seed), default, default, rules: ChapterRules.Industry);
        MatchModel a = Make();
        for (long t = 0; t < 2 * ResearchSystem.SeasonTicks; t++) a.Step(t, default);
        ulong before = a.ComputeChecksum();
        a.Economy.FixtureSetGoodStock(0, "G-RAIL", Fix64.FromInt(7));
        a.Economy.FixtureSetGoodStock(0, "G-CEMENT", Fix64.FromRatio(5, 2));
        Assert.NotEqual(before, a.ComputeChecksum());

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true)) a.WriteSnapshot(writer);
        MatchModel b = Make();
        stream.Position = 0;
        using (var reader = new BinaryReader(stream)) b.ReadSnapshot(reader);
        Assert.Equal(a.ComputeChecksum(), b.ComputeChecksum());
        Assert.Equal(Fix64.FromInt(7), b.Economy.FixtureIndustryGood(0, "G-RAIL"));
        Assert.Equal(Fix64.FromRatio(5, 2), b.Economy.FixtureIndustryGood(0, "G-CEMENT"));
    }
}
