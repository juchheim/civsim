using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>The balance of power, international law, constitutional democracy and secular humanism (DIP-10, DIP-11, GOV-13, BEL-13) (M14 WP-E7-9 slice 3, docs/MVP/41 §5.5). Industry only.</summary>
public class IndustryLawTests
{
    private const ulong Seed = 20261019;
    private static readonly Lazy<CivSim.Sim.Content.ContentPack> Pack = new(() => TestPack.WithNumeric("DIP-10", "DIP-11"));
    private static readonly Lazy<GeneratedWorld> World = new(() => WorldGenerator.Generate(Seed));
    private static readonly EconomyArchetype[] Balanced =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };

    private static (MatchModel Match, SimRunner Runner) Start(ChapterRules rules)
    {
        MatchModel match = MatchModel.Create(Seed, Pack.Value, World.Value, Balanced, default, rules: rules);
        return (match, new SimRunner(match));
    }

    private static void Grant(SimRunner runner, MatchModel match, int civ, params string[] projects)
    {
        foreach (string project in projects)
        {
            runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject, match.Research.Catalog.IndexOf(project), 0, 0));
            runner.Advance(2);
        }
    }

    private static readonly string[] Ladder = { "KEY-5", "SEA-04", "KEY-6", "KEY-7" };

    [Fact]
    public void Every_civilization_with_DIP10_leans_against_the_Legacy_leader_the_human_included_and_two_followers_draw_together()
    {
        // The leader is the human seat (civ 0): the rule names no seat, so the AIs lean against it.
        (MatchModel match, SimRunner runner) = Start(ChapterRules.Industry);
        foreach (int civ in new[] { 1, 2 }) Grant(runner, match, civ, Ladder.Concat(new[] { "DIP-10" }).ToArray());
        match.Research.FixtureAddMasteryLegacy(0, Fix64.FromInt(1000));
        Assert.Equal(0, match.Politics.FixtureLegacyLeader());
        foreach ((int a, int b) in new[] { (0, 1), (0, 2), (1, 2) }) { match.Politics.FixtureMarkContact(a, b); match.Politics.FixtureSetRelations(a, b, 0); }
        match.Politics.FixtureBalanceOfPower();
        Assert.Equal(-3, match.Politics.FixtureRelations(1, 0));
        Assert.Equal(-3, match.Politics.FixtureRelations(2, 0));
        Assert.Equal(1, match.Politics.FixtureRelations(1, 2));

        // The same rule when an AI leads: the human leans against it just as the others do.
        (MatchModel m2, SimRunner r2) = Start(ChapterRules.Industry);
        foreach (int civ in new[] { 0, 1 }) Grant(r2, m2, civ, Ladder.Concat(new[] { "DIP-10" }).ToArray());
        m2.Research.FixtureAddMasteryLegacy(2, Fix64.FromInt(1000));
        Assert.Equal(2, m2.Politics.FixtureLegacyLeader());
        foreach ((int a, int b) in new[] { (0, 2), (1, 2) }) { m2.Politics.FixtureMarkContact(a, b); m2.Politics.FixtureSetRelations(a, b, 0); }
        m2.Politics.FixtureBalanceOfPower();
        Assert.Equal(-3, m2.Politics.FixtureRelations(0, 2));
        Assert.Equal(-3, m2.Politics.FixtureRelations(1, 2));
    }

    [Fact]
    public void No_leader_no_DIP10_or_no_contact_means_no_drift_and_Discovery_has_none()
    {
        (MatchModel match, SimRunner runner) = Start(ChapterRules.Industry);
        Grant(runner, match, 1, Ladder.Concat(new[] { "DIP-10" }).ToArray());
        match.Politics.FixtureMarkContact(1, 0); match.Politics.FixtureSetRelations(1, 0, 0);
        match.Politics.FixtureBalanceOfPower();                           // nobody leads yet
        Assert.Equal(0, match.Politics.FixtureRelations(1, 0));
        match.Research.FixtureAddMasteryLegacy(0, Fix64.FromInt(1000));
        match.Politics.FixtureBalanceOfPower();
        Assert.Equal(-3, match.Politics.FixtureRelations(1, 0));
        match.Politics.FixtureSetRelations(2, 0, 0);                      // civ 2 never learned DIP-10
        match.Politics.FixtureMarkContact(2, 0);
        match.Politics.FixtureBalanceOfPower();
        Assert.Equal(0, match.Politics.FixtureRelations(2, 0));

        (MatchModel d, SimRunner dr) = Start(ChapterRules.Discovery);
        d.Research.FixtureAddMasteryLegacy(0, Fix64.FromInt(1000));
        d.Politics.FixtureMarkContact(1, 0); d.Politics.FixtureSetRelations(1, 0, 0);
        d.Politics.FixtureBalanceOfPower();
        Assert.Equal(0, d.Politics.FixtureRelations(1, 0));
    }

    [Fact]
    public void International_law_halves_a_war_Cohesion_loss_and_half_the_civilians_who_would_die_are_only_wounded()
    {
        (MatchModel match, SimRunner runner) = Start(ChapterRules.Industry);
        Grant(runner, match, 0, Ladder.Concat(new[] { "DIP-11" }).ToArray());
        Fix64 loss = Fix64.FromRatio(-10, 100), gain = Fix64.FromRatio(5, 100);
        Assert.Equal(loss / 2, match.Politics.FixtureWarCohesion(0, loss));
        Assert.Equal(gain, match.Politics.FixtureWarCohesion(0, gain));
        Assert.True(loss == match.Politics.FixtureWarCohesion(1, loss), "a civilization without the law pays in full");

        // Civilians of civ 0 who would have died: about half are spared (seeded), none of civ 1's are.
        var fig = new List<FigureView>();
        for (int s = 0; s < match.Economy.SettlementCount; s++) match.Economy.ListFigures(s, fig);
        long[] own = fig.Where(f => f.Civilization == 0).Select(f => f.Id).ToArray(), other = fig.Where(f => f.Civilization == 1).Select(f => f.Id).ToArray();
        Assert.True(own.Length >= 8 && other.Length >= 8);
        (List<long> dead, List<long> hurt) = match.Politics.FixtureLawOfWar(own.ToList(), new List<long>());
        Assert.Equal(own.Length, dead.Count + hurt.Count);
        Assert.InRange(hurt.Count, own.Length / 4, own.Length * 3 / 4);
        (List<long> deadOther, List<long> hurtOther) = match.Politics.FixtureLawOfWar(other.ToList(), new List<long>());
        Assert.Equal(other.Length, deadOther.Count);
        Assert.Empty(hurtOther);

        (MatchModel d, SimRunner dr) = Start(ChapterRules.Discovery);
        Assert.Equal(loss, d.Politics.FixtureWarCohesion(0, loss));
    }

    [Fact]
    public void GOV13_lifts_Cohesion_by_four_everywhere_and_BEL13_takes_a_quarter_off_what_the_faith_rows_give()
    {
        string[] kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09" };
        BronzeFixture plain = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, kit);
        BronzeFixture gov = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, kit.Concat(new[] { "GOV-13" }).ToArray());
        plain.Economy.FixtureSetTier(0, 1); gov.Economy.FixtureSetTier(0, 1);
        Assert.True(plain.Economy.FixtureCohesionTarget(0) + 4 == gov.Economy.FixtureCohesionTarget(0), $"plain {plain.Economy.FixtureCohesionTarget(0)}, GOV-13 {gov.Economy.FixtureCohesionTarget(0)}");

        BronzeFixture faith = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, kit.Concat(new[] { "BEL-07" }).ToArray());
        BronzeFixture secular = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, kit.Concat(new[] { "BEL-07", "BEL-13" }).ToArray());
        faith.Economy.FixtureSetTier(0, 1); secular.Economy.FixtureSetTier(0, 1);
        int given = faith.Economy.FixtureCohesionTarget(0) - plain.Economy.FixtureCohesionTarget(0);
        int kept = secular.Economy.FixtureCohesionTarget(0) - plain.Economy.FixtureCohesionTarget(0);
        Assert.True(given > 0 && kept < given && kept >= given * 6 / 10, $"faith gives {given}, with BEL-13 {kept}");
    }
}
