using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Seeded M-T7 cases for the Modern World Assembly and collective-security pacts (docs/MVP/42 §8).</summary>
public sealed class ModernWorldOrderTests
{
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Fact]
    public void Assembly_majority_applies_an_embargo_to_every_voting_delegate()
    {
        const ulong seed = 20261216;
        (MatchModel match, SimRunner runner) = NewMatch(seed);
        GrantEverySeat(match, runner, "KEY-8", "DIP-12");
        for (int civ = 0; civ < 4; civ++)
            if (civ != 1) match.Politics.ForceContact(1, civ);
        match.Politics.Diplomacy.Set(0, 1, 10);
        match.Politics.Diplomacy.Set(2, 1, -30);
        match.Politics.Diplomacy.Set(3, 1, 0);

        Assert.True(match.Politics.OrderAssemblyVote(0, 1, TradeGood.Salt));
        WorldAssemblyMotion proposal = Assert.IsType<WorldAssemblyMotion>(match.Politics.PendingAssemblyMotion);
        Assert.Equal(WorldAssemblyMotionKind.Embargo, proposal.Kind);
        Assert.InRange(proposal.MeetingSeason, 1, 4);

        int seasons = 0;
        while (match.Politics.PendingAssemblyMotion is not null && seasons++ < 8)
            runner.Advance(ResearchSystem.SeasonTicks);

        Assert.Null(match.Politics.PendingAssemblyMotion);
        Assert.True(match.Politics.Embargoes(0, 1, TradeGood.Salt));
        Assert.True(match.Politics.Embargoes(2, 1, TradeGood.Salt));
        Assert.True(match.Politics.Embargoes(3, 1, TradeGood.Salt));
        var voters = match.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.AssemblyVoteCast && e.Civ == 0)
            .Select(e => e.A).OrderBy(civ => civ).ToArray();
        Assert.Equal(new[] { 0, 2, 3 }, voters);
    }

    [Fact]
    public void Assembly_rejection_does_not_apply_an_embargo()
    {
        const ulong seed = 20261218;
        (MatchModel match, SimRunner runner) = NewMatch(seed);
        GrantEverySeat(match, runner, "KEY-8", "DIP-12");
        for (int civ = 0; civ < 4; civ++)
            if (civ != 1) match.Politics.ForceContact(1, civ);
        match.Politics.Diplomacy.Set(2, 1, 0);
        match.Politics.Diplomacy.Set(3, 1, 0);

        Assert.True(match.Politics.OrderAssemblyVote(0, 1, TradeGood.Salt));

        int seasons = 0;
        while (match.Politics.PendingAssemblyMotion is not null && seasons++ < 8)
            runner.Advance(ResearchSystem.SeasonTicks);

        Assert.Null(match.Politics.PendingAssemblyMotion);
        Assert.False(match.Politics.Embargoes(0, 1, TradeGood.Salt));
        Assert.False(match.Politics.Embargoes(2, 1, TradeGood.Salt));
        Assert.False(match.Politics.Embargoes(3, 1, TradeGood.Salt));
        Assert.Contains(match.Politics.Events, e => e.Kind == PoliticsEventKind.AssemblyVoteResolved && e.Other == 1);
    }

    [Fact]
    public void Concord_offensive_war_needs_and_consumes_an_assembly_authorization()
    {
        const ulong seed = 20261219;
        CivControl[] controls =
        {
            CivControl.Council,
            CivControl.Ai(Difficulty.Warlord, Seats[1]),
            CivControl.Ai(Difficulty.Warlord, Seats[2]),
            CivControl.Ai(Difficulty.Warlord, Seats[3]),
        };
        MatchModel match = MatchModel.Create(seed, TestPack.WithNumeric("GOV-17"), WorldGenerator.Generate(seed),
            Seats, controls, playerCouncil: false, rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8", "DIP-12");
        Grant(match, runner, 0, "GOV-17");
        runner.Submit(PlayerCommands.ChooseWorldCharter(runner.Tick, 0, WorldCharter.Concord));
        runner.Advance(1);

        for (int civ = 0; civ < 4; civ++)
            if (civ != 1) match.Politics.ForceContact(1, civ);
        match.Politics.Diplomacy.Set(2, 1, -30);
        match.Politics.Diplomacy.Set(3, 1, -30);

        Assert.Equal(WorldCharter.Concord, match.Politics.CharterOf(0));
        Assert.False(match.Politics.OrderWar(0, 1));
        Assert.True(match.Politics.OrderAssemblyWarAuthorization(0, 1));

        int seasons = 0;
        while (match.Politics.PendingAssemblyMotion is not null && seasons++ < 8)
            runner.Advance(ResearchSystem.SeasonTicks);

        Assert.Null(match.Politics.PendingAssemblyMotion);
        Assert.True(match.Politics.HasAssemblyWarAuthorization(0, 1));
        Assert.True(match.Politics.OrderWar(0, 1));
        Assert.True(match.Politics.Diplomacy.AtWar(0, 1));
        Assert.False(match.Politics.HasAssemblyWarAuthorization(0, 1));
    }

    [Fact]
    public void Collective_pact_shares_embargo_and_leaving_pays_relations()
    {
        const ulong seed = 20261217;
        (MatchModel match, SimRunner runner) = NewMatch(seed);
        GrantEverySeat(match, runner, "KEY-8", "KEY-3");
        Grant(match, runner, 0, "DIP-16");
        Grant(match, runner, 1, "DIP-16");
        Grant(match, runner, 2, "DIP-16");
        match.Politics.ForceContact(0, 1);
        match.Politics.ForceContact(0, 2);
        match.Politics.ForceContact(1, 2);
        match.Politics.ForceContact(0, 3);
        match.Politics.ForceContact(1, 3);
        match.Politics.ForceContact(2, 3);

        Assert.True(match.Politics.OrderLeague(0, 1));
        Assert.True(match.Politics.OrderLeague(2, 0));
        Assert.True(match.Politics.AreCollectiveSecurityPartners(0, 1));
        Assert.True(match.Politics.AreCollectiveSecurityPartners(1, 2));
        Assert.True(match.Politics.OrderEmbargo(0, 3, TradeGood.Salt, on: true));
        Assert.True(match.Politics.Embargoes(1, 3, TradeGood.Salt));
        Assert.True(match.Politics.Embargoes(2, 3, TradeGood.Salt));

        int relationsBeforeExit = match.Politics.Diplomacy.Relations(0, 1);
        Assert.True(match.Politics.OrderLeaveCollectiveSecurity(0));
        Assert.False(match.Politics.InCollectiveSecurityPact(0));
        Assert.True(match.Politics.AreCollectiveSecurityPartners(1, 2));
        Assert.True(match.Politics.Diplomacy.Relations(0, 1) < relationsBeforeExit);
    }

    private static (MatchModel Match, SimRunner Runner) NewMatch(ulong seed)
    {
        var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), Seats, controls,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        return (match, new SimRunner(match));
    }

    private static void GrantEverySeat(MatchModel match, SimRunner runner, params string[] projects)
    {
        for (int civ = 0; civ < 4; civ++) Grant(match, runner, civ, projects);
    }

    private static void Grant(MatchModel match, SimRunner runner, int civ, params string[] projects)
    {
        foreach (string project in projects)
            runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject,
                match.Research.Catalog.IndexOf(project), 0, 0));
        runner.Advance(1);
    }
}
