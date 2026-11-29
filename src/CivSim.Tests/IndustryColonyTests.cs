using System;
using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>
/// Survey, cadastre and colonial administration (WAY-11, TER-12, TER-16; M14 WP-E7-6 slice 4, docs/MVP/41 §5.2): surveyed infrastructure is cheaper, a registry
/// strengthens every claim by a fifth, and a governed colony strains half as much again, sends sugar home and rolls independence by its size, less when cabled.
/// All Industry only: Discovery matches are untouched.
/// </summary>
public sealed class IndustryColonyTests
{
    private const ulong Seed = 20261020;
    private static readonly Lazy<CivSim.Sim.Content.ContentPack> Pack =
        new(() => TestPack.WithNumeric("KEY-6", "SEA-11", "SEA-12", "TER-11", "TER-12", "TER-16", "WAY-11"));
    private static readonly Lazy<GeneratedWorld> World = new(() => WorldGenerator.Generate(Seed));
    private static readonly EconomyArchetype[] Balanced =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };

    private static (MatchModel Match, SimRunner Runner, int Colony, int Capital) Start(ChapterRules rules)
    {
        MatchModel match = MatchModel.Create(Seed, Pack.Value, World.Value, Balanced, default, rules: rules);
        var runner = new SimRunner(match);
        int Home(int civ) => Enumerable.Range(0, match.Economy.SettlementCount).First(s => match.Economy.SettlementLite(s).Civilization == civ);
        int colony = Home(2);
        match.Economy.FixtureSetCivilizationAndResidents(colony, 0); // a rival's home village, now across the sea from civ 0's capital
        int capital = Enumerable.Range(0, match.Economy.SettlementCount).First(s => match.Economy.SettlementLite(s).Civilization == 0 && s != colony);
        return (match, runner, colony, capital);
    }

    private static void Grant(SimRunner runner, MatchModel match, int civ, params string[] projects)
    {
        foreach (string project in projects)
        {
            int index = match.Research.Catalog.IndexOf(project);
            Assert.True(index >= 0, $"{project} must exist in the test pack");
            runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject, index, 0, 0));
            runner.Advance(2);
        }
    }

    [Fact]
    public void A_cadastre_makes_a_claim_a_fifth_stronger_in_Industry_and_does_nothing_in_Discovery()
    {
        (MatchModel industry, SimRunner runner, _, int capital) = Start(ChapterRules.Industry);
        Grant(runner, industry, 0, "KEY-5", "SEA-04", "KEY-6");
        Fix64 before = industry.Politics.FixtureEmissionOf(capital);
        Assert.True(before > Fix64.Zero);
        industry.Economy.FixtureComplete(0, "TER-12");
        Fix64 after = industry.Politics.FixtureEmissionOf(capital);
        Fix64 ratio = after / before;
        Assert.True(Fix64.Abs(ratio - Fix64.FromRatio(12, 10)) < Fix64.FromRatio(3, 100), $"a registry lifts the claim by a fifth, not {ratio}");

        (MatchModel discovery, SimRunner runner2, _, int capital2) = Start(ChapterRules.Discovery);
        Grant(runner2, discovery, 0, "KEY-5", "SEA-04", "KEY-6");
        Fix64 d0 = discovery.Politics.FixtureEmissionOf(capital2);
        discovery.Economy.FixtureComplete(0, "TER-12");
        Fix64 d1 = discovery.Politics.FixtureEmissionOf(capital2);
        Assert.True(Fix64.Abs(d1 / d0 - Fix64.One) < Fix64.FromRatio(3, 100), "Discovery has no cadastre");
    }

    [Fact]
    public void A_survey_cuts_the_labor_of_roads_and_rail_lines_by_the_surveying_efficiency_and_leaves_other_works_alone()
    {
        string[] kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09" };
        BronzeFixture plain = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, kit);
        BronzeFixture surveyed = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, kit.Concat(new[] { "WAY-11" }).ToArray());
        foreach (string infra in new[] { "road", "railway", "navigation_canal" })
        {
            Fix64 ratio = surveyed.Economy.FixtureIronLabor(0, infra) / plain.Economy.FixtureIronLabor(0, infra);
            Assert.True(Fix64.Abs(ratio - Fix64.FromInt(1) / Fix64.FromRatio(115, 100)) < Fix64.FromRatio(2, 100), $"{infra}: ratio {ratio}");
        }
        Assert.Equal(plain.Economy.FixtureIronLabor(0, "puddling_mill"), surveyed.Economy.FixtureIronLabor(0, "puddling_mill"));
    }

    [Fact]
    public void A_governed_colony_strains_half_as_much_again_only_with_TER16()
    {
        BronzeFixture plain = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, "TER-11");
        BronzeFixture governed = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, "TER-11", "TER-16");
        plain.Economy.FixtureTreatTownsAsColonies = governed.Economy.FixtureTreatTownsAsColonies = true;
        Fix64 strain = Fix64.FromInt(20);
        Fix64 p = plain.Economy.FixtureColonyStrain(0, strain);
        Fix64 g = governed.Economy.FixtureColonyStrain(0, strain);
        Assert.True(Fix64.Abs(p - Fix64.FromInt(10)) < Fix64.FromRatio(1, 1000), $"the old sea share: {p}");
        Assert.True(Fix64.Abs(g - Fix64.FromInt(5)) < Fix64.FromRatio(1, 1000), $"governed: {g}");
    }

    [Fact]
    public void Independence_odds_follow_the_size_of_a_governed_colony_and_a_cable_cuts_them_to_a_third()
    {
        string[] kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "COM-12", "COM-19", "TER-11", "TER-16" };
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, kit);
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureTreatTownsAsColonies = true;
        int pop = f.Economy.Population(0);
        int expected = Math.Min(140, 20 + pop / 5);
        Assert.Equal(expected, f.Economy.FixtureGovernedOdds(0));
        Assert.True(expected < 60 || pop >= 200, "a small governed colony is steadier than the ungoverned 60 a thousand");

        f.Economy.FixtureSetIronWork(0, "harbor", 1);
        f.Economy.FixtureSetIronWork(0, "cable_station", 1);
        f.RunSeasons(2);
        Assert.True(f.Economy.FixtureCableRunning(0));
        int cabled = f.Economy.FixtureGovernedOdds(0);
        Assert.Equal(Math.Min(140, 20 + f.Economy.Population(0) / 5) / 3, cabled);
    }

    [Fact]
    public void A_governed_fed_colony_sends_a_tenth_of_its_grain_home_and_nothing_is_lost()
    {
        (MatchModel match, SimRunner runner, int colony, int capital) = Start(ChapterRules.Industry);
        Grant(runner, match, 0, "KEY-5", "SEA-04", "KEY-6", "TER-11");
        match.Economy.FixtureSetGrain(colony, Fix64.FromInt(100000));        // a full granary
        match.Economy.FixtureSendColonyStaple(colony);
        Assert.Equal(Fix64.FromInt(100000), match.Economy.FixtureGrain(colony));   // no TER-16 yet: nothing moves

        match.Economy.FixtureComplete(0, "TER-16");
        Assert.True(match.Economy.CivHasProject(0, "TER-16"));
        Fix64 stock = match.Economy.FixtureGrain(colony);
        Fix64 home = match.Economy.FixtureGrain(capital);
        match.Economy.FixtureSendColonyStaple(colony);
        Fix64 sent = stock * Fix64.FromRatio(1, 10);
        Assert.True(Fix64.Abs(match.Economy.FixtureGrain(colony) - (stock - sent)) < Fix64.FromRatio(1, 1000));
        Assert.True(Fix64.Abs(match.Economy.FixtureGrain(capital) - (home + sent)) < Fix64.FromRatio(1, 1000));

        match.Economy.FixtureSetGrain(colony, Fix64.One);                      // a colony with little in store keeps it
        Fix64 homeBefore = match.Economy.FixtureGrain(capital);
        match.Economy.FixtureSendColonyStaple(colony);
        Assert.Equal(Fix64.One, match.Economy.FixtureGrain(colony));
        Assert.Equal(homeBefore, match.Economy.FixtureGrain(capital));
    }
}
