using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>The gasworks (FIR-13) and coal-tar dyes (CHM-10) (M14 WP-E7-7 slice 4, docs/MVP/41 §5.3). Industry only.</summary>
public class IndustryGasTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "FIR-12", "FIR-13", "CHM-08", "SOC-12", "FIB-07", "MEC-10" };
    private static readonly Fix64 Waste = Fix64.FromRatio(105, 100), Eps = Fix64.FromRatio(1, 100000);

    private static BronzeFixture Town(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(3000));
        return f;
    }

    [Fact]
    public void The_gasworks_gate_needs_FIR13_a_town_coal_and_one_to_a_town_and_is_wanted_in_a_City_or_a_mill_town()
    {
        BronzeFixture f = Town();
        Assert.True(f.Economy.FixtureIronGateOpen(0, "gasworks", includeAppetite: false));
        Assert.False(f.Economy.FixtureIronGateOpen(0, "gasworks", includeAppetite: true), "a plain town does not need gas");
        f.Economy.FixtureSetTier(0, 2);
        Assert.True(f.Economy.FixtureIronGateOpen(0, "gasworks", includeAppetite: true), "a City does");
        f.Economy.FixtureSetIronWork(0, "gasworks", 1);
        Assert.False(f.Economy.FixtureIronGateOpen(0, "gasworks", includeAppetite: false), "one to a town");

        BronzeFixture unlearned = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, "MET-08", "NRG-03", "MIN-04", "MIN-09");
        unlearned.Economy.FixtureSetTier(0, 1);
        Assert.False(unlearned.Economy.FixtureIronGateOpen(0, "gasworks", includeAppetite: false), "no FIR-13");
        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Kit);
        d.Economy.FixtureSetTier(0, 1);
        Assert.False(d.Economy.FixtureIronGateOpen(0, "gasworks", includeAppetite: false), "Discovery has no gasworks");
    }

    [Fact]
    public void Each_batch_of_gas_tar_and_dye_spends_exactly_its_inputs_and_makes_exactly_its_output()
    {
        BronzeFixture f = Town("CHM-10");
        Assert.False(f.Economy.FixtureRecipeAvailable(0, "distil_coal"), "no gasworks yet");
        f.Economy.FixtureSetIronWork(0, "gasworks", 1);
        Assert.True(f.Economy.FixtureRecipeAvailable(0, "distil_coal"));

        // distil_coal: 3 coal -> 0.4 tar + 2 coke.
        Fix64 coal = f.Economy.CoalStock(0), tar = f.Economy.FixtureIndustryGood(0, "G-COALTAR"), coke = f.Economy.FixtureDiscoveryStock(0, "G-COKE");
        Fix64 b = f.Economy.FixtureRunRecipe(0, "distil_coal", Fix64.FromInt(5), Fix64.FromInt(100));
        Assert.True(b > Fix64.Zero);
        Assert.True(Fix64.Abs((f.Economy.FixtureIndustryGood(0, "G-COALTAR") - tar) - Fix64.FromRatio(4, 10) * b) < Eps, "0.4 tar a batch");
        Assert.True(Fix64.Abs((f.Economy.FixtureDiscoveryStock(0, "G-COKE") - coke) - Fix64.FromInt(2) * b) < Eps, $"2 coke a batch: made {f.Economy.FixtureDiscoveryStock(0, "G-COKE") - coke} for {b} batches");
        Assert.True(Fix64.Abs((coal - f.Economy.CoalStock(0)) - Waste * Fix64.FromInt(3) * b) < Eps, "3 coal a batch");

        // make_syndye: 1 tar + 0.5 acid + 0.5 alkali -> 2 dye; dye_cloth_syn: 1 cloth + 0.5 dye -> 1 dyed cloth.
        f.Economy.FixtureAddDiscoveryGood(0, "G-ACID", Fix64.FromInt(20));
        f.Economy.FixtureAddDiscoveryGood(0, "G-ALKALI", Fix64.FromInt(20));
        f.Economy.FixtureSetGoodStock(0, "G-COALTAR", Fix64.FromInt(10));
        Fix64 dye = f.Economy.FixtureIndustryGood(0, "G-SYNDYE"), tar0 = f.Economy.FixtureIndustryGood(0, "G-COALTAR");
        Fix64 d = f.Economy.FixtureRunRecipe(0, "make_syndye", Fix64.FromInt(3), Fix64.FromInt(100));
        Assert.True(d > Fix64.Zero);
        Assert.True(Fix64.Abs((f.Economy.FixtureIndustryGood(0, "G-SYNDYE") - dye) - Fix64.FromInt(2) * d) < Eps, "2 dye a batch");
        Assert.True(Fix64.Abs((tar0 - f.Economy.FixtureIndustryGood(0, "G-COALTAR")) - Waste * d) < Eps, "1 tar a batch");

        f.Economy.FixtureSetGoodStock(0, "G-CLOTH", Fix64.FromInt(10));
        Fix64 cloth = f.Economy.FixtureGoodStock(0, "G-CLOTH"), dyed = f.Economy.FixtureGoodStock(0, "G-DYEDCLOTH"), dye1 = f.Economy.FixtureIndustryGood(0, "G-SYNDYE");
        Fix64 c = f.Economy.FixtureRunRecipe(0, "dye_cloth_syn", Fix64.FromInt(4), Fix64.FromInt(100));
        Assert.True(c > Fix64.Zero);
        Assert.True(Fix64.Abs((f.Economy.FixtureGoodStock(0, "G-DYEDCLOTH") - dyed) - c) < Eps, "1 dyed cloth a batch");
        Assert.True(Fix64.Abs((cloth - f.Economy.FixtureGoodStock(0, "G-CLOTH")) - Waste * c) < Eps, "1 cloth a batch");
        Assert.True(Fix64.Abs((dye1 - f.Economy.FixtureIndustryGood(0, "G-SYNDYE")) - Waste * Fix64.Half * c) < Eps, "0.5 dye a batch");
    }

    [Fact]
    public void A_lit_City_crafts_ten_percent_better_on_winter_nights_and_nothing_else_does()
    {
        BronzeFixture city = Town();
        city.Economy.FixtureSetTier(0, 2);
        city.Economy.FixtureSetIronWork(0, "gasworks", 1);
        var seen = new Fix64[4];
        for (int i = 0; i < 4; i++) { seen[i] = city.Economy.FixtureGasLight(0, "weave_cloth"); city.RunSeasons(1); }
        Assert.Equal(1, seen.Count(x => x > Fix64.One));
        Assert.True(Fix64.Abs(seen.Max() - Fix64.FromRatio(11, 10)) < Fix64.FromRatio(1, 1000), $"{seen.Max()}");

        foreach (BronzeFixture other in new[] { Town(), Town() })
        {
            other.Economy.FixtureSetTier(0, 1);                       // a Town: not a city
            other.Economy.FixtureSetIronWork(0, "gasworks", 1);
            for (int i = 0; i < 4; i++) { Assert.Equal(Fix64.One, other.Economy.FixtureGasLight(0, "weave_cloth")); other.RunSeasons(1); }
        }
        BronzeFixture noWorks = Town();
        noWorks.Economy.FixtureSetTier(0, 2);
        for (int i = 0; i < 4; i++) { Assert.Equal(Fix64.One, noWorks.Economy.FixtureGasLight(0, "weave_cloth")); noWorks.RunSeasons(1); }
    }

    [Fact]
    public void Dyed_cloth_counts_a_fifth_more_as_a_luxury_with_CHM10_and_a_gasworks_smokes()
    {
        BronzeFixture plain = Town(), dyed = Town("CHM-10");
        foreach (BronzeFixture f in new[] { plain, dyed }) f.Economy.FixtureSetGoodStock(0, "G-DYEDCLOTH", Fix64.FromInt(50));
        Assert.InRange(dyed.Economy.FixtureLuxuryItems(0) - plain.Economy.FixtureLuxuryItems(0), 9, 10);   // 50 x 0.2

        BronzeFixture g = Town();
        Fix64 before = g.Economy.FixturePollutionWorks(0);
        g.Economy.FixtureSetIronWork(0, "gasworks", 1);
        Assert.Equal(before + Fix64.One, g.Economy.FixturePollutionWorks(0));
    }
}
