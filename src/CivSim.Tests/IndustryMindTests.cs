using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>The Great Exhibition Hall, the microscope, INQ-10's cost cut and INQ-13's breeding lift (M14 WP-E7-9 slice 2, docs/MVP/41 §5.5). Industry only.</summary>
public class IndustryMindTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09" };
    private static readonly Fix64 Tol = Fix64.FromRatio(2, 1000), Eps = Fix64.FromRatio(1, 100000), Waste = Fix64.FromRatio(105, 100);

    private static BronzeFixture Town(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 200, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        return f;
    }

    [Fact]
    public void The_Exhibition_Hall_is_a_Wonder_that_needs_BLD17_master_masons_and_the_largest_Town()
    {
        BronzeFixture f = Town("BLD-17", "STN-13", "BLD-11", "FIR-09");
        Assert.Equal(BuildWhy.NeedsMasterMason, f.Economy.FixtureIronGate(0, "great_exhibition_hall", false).Why);
        f.RunSeasons(3);                                            // the town trains a master mason for a Wonder it is to build
        Assert.True(f.Economy.FixtureRoleCount(0, "master_mason") > 0);
        Assert.True(f.Economy.FixtureIronGateOpen(0, "great_exhibition_hall", includeAppetite: false));
        Assert.False(f.Economy.HoldsWonder(0, "great_exhibition_hall"));
        f.Economy.FixtureSetIronWork(0, "great_exhibition_hall", 1);
        Assert.True(f.Economy.HoldsWonder(0, "great_exhibition_hall"));
        Assert.False(f.Economy.FixtureIronGateOpen(0, "great_exhibition_hall", includeAppetite: false), "one in the world");

        Assert.False(Town("STN-13").Economy.FixtureIronGateOpen(0, "great_exhibition_hall", includeAppetite: false), "no BLD-17");
        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 200, Kit.Concat(new[] { "BLD-17", "STN-13" }).ToArray());
        d.Economy.FixtureSetTier(0, 1);
        Assert.False(d.Economy.FixtureIronGateOpen(0, "great_exhibition_hall", includeAppetite: false));
    }

    [Fact]
    public void Germ_theory_cuts_disease_by_thirty_percent_only_with_a_microscope_and_each_microscope_costs_its_inputs()
    {
        BronzeFixture f = Town("MED-11", "CER-12");
        Assert.Equal(Fix64.One, f.Economy.FixtureGermTheoryFactor(0));
        Assert.False(f.Economy.MicroscopeHeld(0));
        f.Economy.FixtureSetGoodStock(0, "G-MICROSCOPE", Fix64.One);
        Assert.True(f.Economy.MicroscopeHeld(0));
        Assert.True(Fix64.Abs(f.Economy.FixtureGermTheoryFactor(0) - Fix64.FromRatio(7, 10)) < Tol);

        BronzeFixture noTheory = Town("CER-12");
        noTheory.Economy.FixtureSetGoodStock(0, "G-MICROSCOPE", Fix64.One);
        Assert.Equal(Fix64.One, noTheory.Economy.FixtureGermTheoryFactor(0));
        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 200, Kit.Concat(new[] { "MED-11" }).ToArray());
        Assert.Equal(Fix64.One, d.Economy.FixtureGermTheoryFactor(0));

        // make_microscope: 0.5 plate glass + 1 part + 0.2 bronze -> 1 microscope.
        BronzeFixture g = Town("CER-12");
        g.Economy.FixtureAddDiscoveryGood(0, "G-PLATEGLASS", Fix64.FromInt(10));
        g.Economy.FixtureAddDiscoveryGood(0, "G-PARTS", Fix64.FromInt(10));
        g.Economy.FixtureSetGoodStock(0, "G-BRONZE", Fix64.FromInt(10));
        Fix64 glass = g.Economy.FixtureDiscoveryStock(0, "G-PLATEGLASS"), scope = g.Economy.FixtureIndustryGood(0, "G-MICROSCOPE");
        Fix64 b = g.Economy.FixtureRunRecipe(0, "make_microscope", Fix64.FromInt(3), Fix64.FromInt(100));
        Assert.True(b > Fix64.Zero, $"batches {b}");
        Assert.True(Fix64.Abs((g.Economy.FixtureIndustryGood(0, "G-MICROSCOPE") - scope) - b) < Eps, "one microscope a batch");
        Assert.True(Fix64.Abs((glass - g.Economy.FixtureDiscoveryStock(0, "G-PLATEGLASS")) - Waste * Fix64.Half * b) < Eps, "0.5 plate glass a batch");
    }

    [Fact]
    public void INQ13_lifts_every_FOR_and_HUS_effect_by_a_tenth_and_nothing_else()
    {
        BronzeFixture plain = Town("HUS-12", "MEC-10"), lifted = Town("HUS-12", "MEC-10", "INQ-13");
        Fix64 a = plain.Economy.FixtureModifier(0, "herd_yield"), b = lifted.Economy.FixtureModifier(0, "herd_yield");
        Assert.True(Fix64.Abs(a - Fix64.FromRatio(11, 10)) < Tol, $"HUS-12 alone {a}");
        Assert.True(Fix64.Abs(b - Fix64.FromRatio(111, 100)) < Tol, $"with INQ-13 {b}");
        Assert.Equal(plain.Economy.FixtureModifier(0, "build_labor"), lifted.Economy.FixtureModifier(0, "build_labor"));
        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 200, Kit.Concat(new[] { "HUS-12", "INQ-13" }).ToArray());
        Assert.True(Fix64.Abs(d.Economy.FixtureModifier(0, "herd_yield") - Fix64.FromRatio(11, 10)) < Tol, "Discovery: no lift");
    }

    [Fact]
    public void INQ10_cuts_CHM_and_MET_project_costs_by_fifteen_percent_and_no_other()
    {
        var pack = TestPack.WithNumeric("INQ-10");                     // a draft row is inert; made numeric here, as WP-E7-13 will promote it
        var world = WorldGenerator.Generate(Seed);
        var balanced = new[] { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };
        MatchModel match = MatchModel.Create(Seed, pack, world, balanced, default, rules: ChapterRules.Industry);
        var runner = new SimRunner(match);
        int Index(string id) => match.Research.Catalog.IndexOf(id);
        void Grant(params string[] ids)
        {
            foreach (string id in ids)      // the Discovery keystones first: an E7 grant needs the age behind it
            {
                runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject, Index(id), 0, 0));
                runner.Advance(2);
            }
        }
        Grant("KEY-5", "SEA-04", "KEY-6", "KEY-7");
        Fix64 chm = match.Research.EffectiveCost(0, Index("CHM-05")), met = match.Research.EffectiveCost(0, Index("MET-05")), agr = match.Research.EffectiveCost(0, Index("AGR-05"));
        Grant("INQ-10");
        Assert.True(match.Research.IsDone(0, Index("INQ-10")), $"KEY-6 {match.Research.IsDone(0, Index("KEY-6"))} era {match.Research.Era(0)}");
        // The cut spreads in as a skill (adoption grows after the discovery), so right after it the ratio sits between 1 and 0.85; never past it.
        foreach ((string id, Fix64 before) in new[] { ("CHM-05", chm), ("MET-05", met) })
        {
            Fix64 ratio = match.Research.EffectiveCost(0, Index(id)) / before;
            Assert.True(ratio < Fix64.One && ratio >= Fix64.FromRatio(85, 100) - Tol, $"{id}: {before} -> ratio {ratio}");
        }
        Assert.Equal(agr, match.Research.EffectiveCost(0, Index("AGR-05")));
    }
}
