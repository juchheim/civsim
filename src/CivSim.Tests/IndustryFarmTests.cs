using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>Food in the Industry chapter (AGR-13, AGR-18, FOR-11, FOD-11, NUM-12) (M14 WP-E7-8 slice 2, docs/MVP/41 §5.6). Industry only.</summary>
public class IndustryFarmTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "AGR-01" };
    private static readonly Fix64 Tol = Fix64.FromRatio(5, 1000), Eps = Fix64.FromRatio(1, 100000), Waste = Fix64.FromRatio(105, 100);

    private static BronzeFixture Farm(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.RunSeasons(2);
        return f;
    }

    [Fact]
    public void The_yield_steps_stack_inside_one_budget_and_only_in_Industry()
    {
        Assert.Equal(Fix64.One, Farm().Economy.FixtureIndustryFieldYield(0));
        Assert.True(Fix64.Abs(Farm("AGR-13").Economy.FixtureIndustryFieldYield(0) - Fix64.FromRatio(1354, 1000)) < Tol);
        Assert.True(Fix64.Abs(Farm("FOR-11").Economy.FixtureIndustryFieldYield(0) - Fix64.FromRatio(13, 10)) < Tol);
        BronzeFixture both = Farm("AGR-13", "FOR-11");
        Fix64 two = both.Economy.FixtureIndustryFieldYield(0);
        Assert.True(Fix64.Abs(two - Fix64.FromRatio(1354, 1000) * Fix64.FromRatio(13, 10)) < Tol && two <= Fix64.FromRatio(18, 10), $"{two}");

        // AGR-18: x1.2 where superphosphate is spread, but inside the budget with the other two.
        BronzeFixture lone = Farm("AGR-18");
        Assert.False(lone.Economy.FixtureFertilized(0), "no superphosphate in store");
        lone.Economy.FixtureSetGoodStock(0, "G-FERT", Fix64.FromInt(50));
        Assert.True(lone.Economy.FixtureFertilized(0));
        Assert.True(Fix64.Abs(lone.Economy.FixtureIndustryFieldYield(0) - Fix64.FromRatio(12, 10)) < Tol);
        BronzeFixture all = Farm("AGR-13", "FOR-11", "AGR-18");
        all.Economy.FixtureSetGoodStock(0, "G-FERT", Fix64.FromInt(50));
        Assert.True(all.Economy.FixtureIndustryFieldYield(0) <= Fix64.FromRatio(18, 10) + Eps, "folded into the cap, not added to it");

        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 160, Kit.Concat(new[] { "AGR-13", "FOR-11" }).ToArray());
        Assert.Equal(Fix64.One, d.Economy.FixtureIndustryFieldYield(0));
    }

    [Fact]
    public void The_reaper_cuts_the_hands_the_fields_need_to_six_tenths_and_spread_superphosphate_is_spent()
    {
        BronzeFixture plain = Farm(), reaper = Farm("AGR-13");
        Fix64 need = plain.Economy.FixtureFieldLaborNeed(0);
        if (need > Fix64.Zero) Assert.True(Fix64.Abs(reaper.Economy.FixtureFieldLaborNeed(0) / need - Fix64.FromRatio(6, 10)) < Tol);
        Assert.Equal(Fix64.One, plain.Economy.FixtureFarmLaborFactor(0));
        Assert.True(Fix64.Abs(reaper.Economy.FixtureFarmLaborFactor(0) - Fix64.FromRatio(6, 10)) < Tol);

        BronzeFixture f = Farm("AGR-18");
        f.Economy.FixtureSetGoodStock(0, "G-FERT", Fix64.FromInt(50));
        Fix64 before = f.Economy.FixtureIndustryGood(0, "G-FERT");
        f.Economy.FixtureSpendFertilizer(0);
        Assert.True(f.Economy.FixtureIndustryGood(0, "G-FERT") < before, "a year's spreading uses some");
    }

    [Fact]
    public void Canned_food_is_food_and_halves_famine_deaths_only_with_FOD11_and_a_reserve()
    {
        BronzeFixture f = Farm("FOD-11");
        Fix64 stores = f.Economy.FixtureFoodStores(0);
        f.Economy.FixtureSetGoodStock(0, "G-CANNED", Fix64.FromInt(40));
        Assert.True(f.Economy.FixtureFoodStores(0) > stores, "canned food counts as food");
        Assert.True(Fix64.Abs(f.Economy.FixtureCannedFamineFactor(0) - Fix64.Half) < Tol, "40 cans keep 160 people at a tenth of a ration each");
        f.Economy.FixtureSetGoodStock(0, "G-CANNED", Fix64.FromInt(5));
        Assert.Equal(Fix64.One, f.Economy.FixtureCannedFamineFactor(0));

        BronzeFixture noProject = Farm();
        noProject.Economy.FixtureSetGoodStock(0, "G-CANNED", Fix64.FromInt(40));
        Assert.Equal(Fix64.One, noProject.Economy.FixtureCannedFamineFactor(0));
    }

    [Fact]
    public void Each_batch_of_superphosphate_and_canned_food_spends_exactly_its_inputs_and_NUM12_doubles_the_canned_reserve()
    {
        BronzeFixture f = Farm("AGR-18", "FOD-11");
        f.Economy.FixtureSetGoodStock(0, "G-BONE", Fix64.FromInt(30));
        f.Economy.FixtureAddDiscoveryGood(0, "G-ACID", Fix64.FromInt(30));
        Fix64 bone = f.Economy.FixtureGoodStock(0, "G-BONE"), fert = f.Economy.FixtureIndustryGood(0, "G-FERT");
        Fix64 b = f.Economy.FixtureRunRecipe(0, "make_fertilizer", Fix64.FromInt(4), Fix64.FromInt(100));
        Assert.True(b > Fix64.Zero, $"fertilizer batches {b}; available {f.Economy.FixtureRecipeAvailable(0, "make_fertilizer")}");
        Assert.True(Fix64.Abs((f.Economy.FixtureIndustryGood(0, "G-FERT") - fert) - Fix64.FromInt(3) * b) < Eps, "3 superphosphate a batch");
        Assert.True(Fix64.Abs((bone - f.Economy.FixtureGoodStock(0, "G-BONE")) - Waste * Fix64.FromInt(2) * b) < Eps, "2 bone a batch");

        f.Economy.FixtureSetGoodStock(0, "G-MEAT", Fix64.FromInt(40));
        f.Economy.FixtureSetGoodStock(0, "G-STEEL", Fix64.FromInt(5));
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        Fix64 canned = f.Economy.FixtureIndustryGood(0, "G-CANNED"), steel = f.Economy.FixtureGoodStock(0, "G-STEEL");
        Fix64 c = f.Economy.FixtureRunRecipe(0, "can_food", Fix64.FromInt(3), Fix64.FromInt(100));
        Assert.True(c > Fix64.Zero, $"can batches {c}; available {f.Economy.FixtureRecipeAvailable(0, "can_food")}");
        Assert.True(Fix64.Abs((f.Economy.FixtureIndustryGood(0, "G-CANNED") - canned) - Fix64.FromInt(4) * c) < Eps, "4 cans a batch");
        Assert.True(Fix64.Abs((steel - f.Economy.FixtureGoodStock(0, "G-STEEL")) - Waste * Fix64.FromRatio(5, 100) * c) < Eps, "0.05 steel a batch");

        int plain = Farm("FOD-11").Economy.FixtureFarmWants(0).Canned;
        int stats = Farm("FOD-11", "NUM-12").Economy.FixtureFarmWants(0).Canned;
        Assert.True(plain >= 8 && stats == plain * 2, $"{plain} then {stats}");
        Assert.Equal(0, Farm("AGR-18").Economy.FixtureFarmWants(0).Canned);
    }
}
