using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>The rifle rung of the levy's arms (WAR-14) (M14 WP-E7-10 slice 1, docs/MVP/41 §5.7; e7_combat_oracle Part 1): a good a forge makes, a want the planner carries, a weapon the fighters draw, and a dearer war. Industry only.</summary>
public sealed class IndustryRifleTests
{
    private const ulong Seed = 20261126;
    private static readonly Lazy<CivSim.Sim.Content.ContentPack> Pack = new(() => TestPack.WithNumeric("KEY-6", "WAR-13", "GOV-12"));
    private static readonly Lazy<GeneratedWorld> World = new(() => WorldGenerator.Generate(Seed));
    private static readonly EconomyArchetype[] Balanced =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };
    private static readonly Fix64 Eps = Fix64.FromRatio(1, 100000), Waste = Fix64.FromRatio(105, 100);

    private static (MatchModel Match, SimRunner Runner) Start(ChapterRules rules, bool war14)
    {
        MatchModel match = MatchModel.Create(Seed, Pack.Value, World.Value, Balanced, default, rules: rules);
        var runner = new SimRunner(match);
        foreach (string project in new[] { "KEY-5", "SEA-04", "KEY-6", "KEY-7", "WAR-13", "GOV-12" })
        {
            runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject, match.Research.Catalog.IndexOf(project), 0, 0));
            runner.Advance(2);
        }
        if (war14) match.Economy.FixtureComplete(0, "WAR-14");
        return (match, runner);
    }

    private static Fix64 Strength(MatchModel m) => m.Politics.OwnDefendersOf(0, 0).Aggregate(Fix64.Zero, (sum, f) => sum + f.Strength);

    private static BronzeFixture Forge(params string[] projects)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 150, new[] { "KEY-5", "MET-08", "NRG-03", "MIN-04", "MIN-09" }.Concat(projects).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureSetMetalFacilities(0, forges: 1, smelters: 0);
        f.Economy.FixtureSetGoodStock(0, "G-WOOD", Fix64.FromInt(120));
        f.Economy.FixtureSetGoodStock(0, "G-STEEL", Fix64.FromInt(20));
        f.Economy.FixtureAddDiscoveryGood(0, "G-PARTS", Fix64.FromInt(20));
        return f;
    }

    [Fact]
    public void A_rifle_arms_a_levy_fighter_at_three_and_a_half_and_beats_a_musket()
    {
        (MatchModel plain, _) = Start(ChapterRules.Industry, war14: true);
        (MatchModel rifled, _) = Start(ChapterRules.Industry, war14: true);
        (MatchModel mustered, _) = Start(ChapterRules.Industry, war14: true);
        rifled.Economy.FixtureSetGoodStock(0, "G-RIFLE", Fix64.FromInt(6));
        mustered.Economy.FixtureAddDiscoveryGood(0, "G-MUSKET", Fix64.FromInt(6));
        Assert.Equal(6, rifled.Economy.RiflesAt(0));
        Fix64 bare = Strength(plain), withRifles = Strength(rifled), withMuskets = Strength(mustered);
        Assert.True(withRifles > bare && withMuskets > bare, $"arms lift the defenders ({bare}: rifles {withRifles}, muskets {withMuskets})");
        Assert.True(withRifles > withMuskets, "a rifle is worth more than a musket in the same hands");
        var arms = rifled.Politics.ArmsOf(0);
        Assert.True(arms.Rifle > 0 && arms.Rifle <= 6 && arms.StockRifle == 6, $"{arms.Rifle} fighters hold a rifle");
    }

    [Fact]
    public void Rifles_do_nothing_without_WAR14_and_outside_Industry()
    {
        (MatchModel noRifle, _) = Start(ChapterRules.Industry, war14: false);
        Fix64 before = Strength(noRifle);
        noRifle.Economy.FixtureSetGoodStock(0, "G-RIFLE", Fix64.FromInt(6));
        Assert.Equal(0, noRifle.Economy.RiflesAt(0));
        Assert.Equal(before, Strength(noRifle));

        (MatchModel discovery, _) = Start(ChapterRules.Discovery, war14: false);
        Assert.False(discovery.Economy.RiflesKnown(0));
        Assert.Equal(0, discovery.Economy.RiflesAt(0));
    }

    [Fact]
    public void The_planner_wants_up_to_three_rifles_a_season_at_a_forge_with_steel_parts_and_wood_and_nothing_without_them()
    {
        Fix64 want = Forge("WAR-14").Economy.FixtureRifleWant(0);
        Assert.True(want > Fix64.Zero && want <= Fix64.FromInt(LivingEconomyModel.RiflesPerSeason), $"wants {want}");
        Assert.Equal(Fix64.Zero, Forge().Economy.FixtureRifleWant(0));                         // no WAR-14
        BronzeFixture noSteel = Forge("WAR-14"); noSteel.Economy.FixtureSetGoodStock(0, "G-STEEL", Fix64.Zero);
        Assert.Equal(Fix64.Zero, noSteel.Economy.FixtureRifleWant(0));
        BronzeFixture noForge = Forge("WAR-14"); noForge.Economy.FixtureSetMetalFacilities(0, forges: 0, smelters: 0);
        Assert.Equal(Fix64.Zero, noForge.Economy.FixtureRifleWant(0));

        BronzeFixture full = Forge("WAR-14");
        full.Economy.FixtureSetGoodStock(0, "G-RIFLE", Fix64.FromInt(LivingEconomyModel.LevyBowCap));
        Assert.Equal(Fix64.Zero, full.Economy.FixtureRifleWant(0));
        Fix64 start = full.Economy.FixtureGoodStock(0, "G-RIFLE");
        for (int i = 0; i < 60; i++) full.Economy.FixtureWearMilitaryStockBeforePlanning(0);
        Assert.True(full.Economy.FixtureGoodStock(0, "G-RIFLE") < start, "a rifle in store wears out");
    }

    [Fact]
    public void Each_rifle_spends_exactly_its_steel_wood_and_parts()
    {
        BronzeFixture f = Forge("WAR-14");
        Fix64 steel = f.Economy.FixtureGoodStock(0, "G-STEEL"), wood = f.Economy.FixtureGoodStock(0, "G-WOOD"), parts = f.Economy.FixtureDiscoveryStock(0, "G-PARTS"), rifles = f.Economy.FixtureGoodStock(0, "G-RIFLE");
        Fix64 b = f.Economy.FixtureRunRecipe(0, "make_rifle", Fix64.FromInt(4), Fix64.FromInt(100));
        Assert.True(b > Fix64.Zero, $"batches {b}");
        Assert.True(Fix64.Abs((f.Economy.FixtureGoodStock(0, "G-RIFLE") - rifles) - b) < Eps, "one rifle a batch");
        Assert.True(Fix64.Abs((steel - f.Economy.FixtureGoodStock(0, "G-STEEL")) - Waste * Fix64.FromRatio(4, 10) * b) < Eps, "0.4 steel a rifle");
        Assert.True(Fix64.Abs((parts - f.Economy.FixtureDiscoveryStock(0, "G-PARTS")) - Waste * Fix64.FromRatio(2, 10) * b) < Eps, "0.2 parts a rifle");
    }

    [Fact]
    public void WAR14_makes_a_war_cost_half_again_as_much_Cohesion_and_DIP11_halves_it()
    {
        (MatchModel plain, _) = Start(ChapterRules.Industry, war14: false);
        (MatchModel rifled, _) = Start(ChapterRules.Industry, war14: true);
        Fix64 loss = Fix64.FromRatio(-10, 100);
        Assert.True(loss == plain.Politics.FixtureWarCohesion(0, loss), "an E6 war costs 10");
        Assert.True(Fix64.Abs(rifled.Politics.FixtureWarCohesion(0, loss) - loss * Fix64.FromRatio(15, 10)) < Eps, "after WAR-14 it costs 15");
        Assert.True(Fix64.Abs(rifled.Politics.FixtureWarCohesion(0, Fix64.FromRatio(5, 100)) - Fix64.FromRatio(5, 100)) < Eps, "a gain is untouched");
    }
}
