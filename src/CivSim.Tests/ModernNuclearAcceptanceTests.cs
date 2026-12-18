using System.Linq;
using System.IO;
using System;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Seeded E8 strike and treaty acceptance slices (docs/MVP/42 M-T11, docs/MVP/43 §6.5).</summary>
public sealed class ModernNuclearAcceptanceTests
{
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Fact]
    public void Radar_intercepts_a_seeded_bomber_strike_without_nuclear_casualties()
    {
        Assert.True(RadarInterceptsBomberStrike(20261219));
    }

    [Fact]
    public void Radar_bomber_interception_matches_the_fifty_percent_rule_across_seeded_worlds()
    {
        const int trials = 80;
        int intercepted = 0;
        for (ulong seed = 20262000; seed < 20262000 + trials; seed++)
        {
            try
            {
                if (RadarInterceptsBomberStrike(seed)) intercepted++;
            }
            catch (Exception error)
            {
                throw new Xunit.Sdk.XunitException($"Bomber interception fixture failed on seed {seed}: {error}");
            }
        }

        Assert.InRange(intercepted, 28, 52);
    }

    private static bool RadarInterceptsBomberStrike(ulong seed)
    {
        MatchModel match = NewMatch(seed);
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8", "WAR-16");
        Grant(match, runner, 0, "WAR-15", "TRN-15");
        Grant(match, runner, 1, "DEF-13");

        int launch = SettlementOf(match, 0);
        int target = SettlementOf(match, 1);
        int targetTile = match.Economy.SettlementLite(target).SiteTile;
        int launchTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => tile != targetTile && match.Economy.FixtureIsHabitableSite(tile) &&
                HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) is > 0 and <= 25 &&
                !Enumerable.Range(0, match.Economy.SettlementCount)
                    .Any(settlement => match.Economy.SettlementLite(settlement).SiteTile == tile))
            .OrderBy(tile => HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth))
            .ThenBy(tile => tile)
            .First();
        match.Economy.FixtureMoveSite(launch, launchTile);
        match.Economy.FixtureSetIronWork(launch, "enrichment_works", 1);
        match.Economy.FixtureSetIronWork(launch, "airfield", 1);
        match.Economy.FixtureAddPeople(launch, 30, age: 20);
        match.Economy.FixtureSetOperatorRoles(launch, match.Economy.Population(launch));
        match.Economy.FixtureStock(launch, "G-WARHEAD", Fix64.One);
        match.Economy.FixtureStock(launch, "G-FUEL", Fix64.One);
        match.Economy.FixtureSetIronWork(target, "radar_station", 1);
        match.Economy.FixtureAddPeople(target, 100, age: 30);

        match.Politics.ForceContact(0, 1);
        match.Politics.FixtureReveal(0, targetTile);
        Assert.True(match.Politics.OrderWar(0, 1));
        Assert.True(match.Economy.ModernRadarCoversTile(1, targetTile));
        Assert.True(match.Economy.ModernAirfieldCanRaid(0, launch));

        Assert.True(match.Politics.OrderModernStrikeFromAi(0, target, (int)NuclearDelivery.Bomber, launch));
        Assert.Equal(Fix64.Zero, match.Politics.NuclearWarheadCount(0));
        runner.Advance(ResearchSystem.SeasonTicks);

        bool intercepted = match.Politics.Events.Any(e =>
            e.Kind == PoliticsEventKind.NuclearStrikeIntercepted && e.Civ == 0 && e.Other == 1);
        if (intercepted)
        {
            Assert.Equal(0, match.Economy.LastDeathEventCountByCause(EconomyDeathCause.NuclearStrike));
            Assert.DoesNotContain(match.Politics.Events, e =>
                e.Kind == PoliticsEventKind.NuclearStrikeResolved && e.Civ == 0 && e.Other == 1);
        }
        else
        {
            Assert.Contains(match.Politics.Events, e =>
                e.Kind == PoliticsEventKind.NuclearStrikeResolved && e.Civ == 0 && e.Other == 1);
        }
        return intercepted;
    }

    [Fact]
    public void Rocket_strike_requires_war_and_resolves_deterministic_first_use_casualties()
    {
        const ulong seed = 20261219;
        (ulong Checksum, int Population, int NuclearDeaths) first = RunRocketStrike(seed);
        (ulong Checksum, int Population, int NuclearDeaths) replay = RunRocketStrike(seed);

        Assert.Equal(first, replay);
    }

    [Fact]
    public void Human_default_retaliation_answers_same_season_and_matches_snapshot_replay()
    {
        const ulong seed = 20261222;
        (MatchModel live, SimRunner liveRunner) = PrepareHumanRetaliationMatch(seed);
        Assert.False(live.Research.IsAiControlled(0)); // Council seat 0 is the human seat.
        Assert.True(live.Politics.NuclearRetaliationOf(0));
        Assert.True(live.Politics.OrderModernStrikeFromAi(1, SettlementOf(live, 0),
            (int)NuclearDelivery.Rocket, SettlementOf(live, 1)));

        byte[] pendingStrikeSnapshot = Snapshot(live);
        liveRunner.Advance(1);

        (MatchModel restored, _) = PrepareHumanRetaliationMatch(seed);
        using (var stream = new MemoryStream(pendingStrikeSnapshot))
        using (var reader = new BinaryReader(stream)) restored.ReadSnapshot(reader);
        var restoredRunner = new SimRunner(restored, startTick: restored.Economy.Tick);
        restoredRunner.Advance(1);

        Assert.Equal(live.ComputeChecksum(), restored.ComputeChecksum());
        int humanSettlement = SettlementOf(live, 0);
        int attackerSettlement = SettlementOf(live, 1);
        Assert.Contains(live.Politics.Events, e => e.Kind == PoliticsEventKind.NuclearStrikeLaunched &&
            e.Civ == 0 && e.Other == 1 && e.A == attackerSettlement);
        var incomingLaunch = live.Politics.Events.Single(e => e.Kind == PoliticsEventKind.NuclearStrikeLaunched &&
            e.Civ == 1 && e.Other == 0 && e.A == humanSettlement);
        var humanReply = live.Politics.Events.Single(e => e.Kind == PoliticsEventKind.NuclearStrikeLaunched &&
            e.Civ == 0 && e.Other == 1 && e.A == attackerSettlement);
        Assert.Equal(incomingLaunch.Tick / ResearchSystem.SeasonTicks, humanReply.Tick / ResearchSystem.SeasonTicks);
        Assert.Equal(Fix64.Zero, live.Politics.NuclearWarheadCount(0));

        (MatchModel optedOut, SimRunner optedOutRunner) = PrepareHumanRetaliationMatch(seed);
        Assert.True(optedOut.Politics.OrderModernStrikeFromAi(1, SettlementOf(optedOut, 0),
            (int)NuclearDelivery.Rocket, SettlementOf(optedOut, 1)));
        optedOutRunner.Submit(new Command(optedOutRunner.Tick, 0, CommandKind.SetNuclearRetaliation, 0, 0, 0));
        optedOutRunner.Advance(1);

        Assert.False(optedOut.Politics.NuclearRetaliationOf(0));
        Assert.DoesNotContain(optedOut.Politics.Events,
            e => e.Kind == PoliticsEventKind.NuclearStrikeLaunched && e.Civ == 0 && e.Other == 1 &&
                 e.A == SettlementOf(optedOut, 1));
        Assert.Equal(Fix64.One, optedOut.Politics.NuclearWarheadCount(0));
    }

    private static (ulong Checksum, int Population, int NuclearDeaths) RunRocketStrike(ulong seed)
    {
        MatchModel match = NewMatch(seed);
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8", "WAR-16");
        Grant(match, runner, 0, "INQ-17");

        int launch = SettlementOf(match, 0);
        int target = SettlementOf(match, 1);
        match.Economy.FixtureSetIronWork(launch, "enrichment_works", 1);
        match.Economy.FixtureStock(launch, "G-WARHEAD", Fix64.One);
        match.Economy.FixtureStock(launch, "G-ALLOY", Fix64.FromInt(10));
        match.Economy.FixtureStock(launch, "G-FUEL", Fix64.FromInt(10));
        match.Economy.FixtureAddPeople(target, 100, age: 30);
        match.Politics.ForceContact(0, 1);
        match.Politics.FixtureReveal(0, match.Economy.SettlementLite(target).SiteTile);

        Assert.False(match.Politics.OrderModernStrikeFromAi(0, target, (int)NuclearDelivery.Rocket, launch));
        Assert.Equal(Fix64.One, match.Politics.NuclearWarheadCount(0));

        Assert.True(match.Politics.OrderWar(0, 1));
        Assert.True(match.Politics.OrderModernStrikeFromAi(0, target, (int)NuclearDelivery.Rocket, launch));
        Assert.Equal(Fix64.Zero, match.Politics.NuclearWarheadCount(0));
        Assert.Equal(1, match.Politics.NuclearFirstUseStrikeCount(0));

        int populationBeforeResolution = match.Economy.Population(target);
        int expectedSurvivors = (Fix64.FromInt(populationBeforeResolution) * Fix64.FromRatio(2, 5) + Fix64.Half).FloorToInt();
        runner.Advance(ResearchSystem.SeasonTicks);

        Assert.True(match.Politics.NuclearAggressorOf(0));
        Assert.InRange(match.Economy.Population(target), 0, populationBeforeResolution - 1);
        Assert.Equal(populationBeforeResolution - expectedSurvivors,
            match.Economy.LastDeathEventCountByCause(EconomyDeathCause.NuclearStrike));
        Assert.Contains(match.Politics.Events, e => e.Kind == PoliticsEventKind.NuclearStrikeResolved && e.Civ == 0);
        return (match.ComputeChecksum(), match.Economy.Population(target),
            match.Economy.LastDeathEventCountByCause(EconomyDeathCause.NuclearStrike));
    }

    [Fact]
    public void Arms_control_requires_contact_and_honors_three_warhead_cap()
    {
        const ulong seed = 20261220;
        MatchModel match = NewMatch(seed);
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8", "WAR-16", "DIP-13");
        int first = SettlementOf(match, 0);
        int second = SettlementOf(match, 1);
        match.Economy.FixtureStock(first, "G-WARHEAD", Fix64.FromInt(4));
        match.Economy.FixtureStock(second, "G-WARHEAD", Fix64.FromInt(3));

        runner.Submit(new Command(runner.Tick, 0, CommandKind.SignArmsControlTreaty, 1, 0, 0));
        runner.Advance(1);
        Assert.Equal(-1, match.Politics.ArmsControlPartnerOf(0));

        match.Politics.ForceContact(0, 1);
        match.Politics.Diplomacy.Set(0, 1, 10);
        runner.Submit(new Command(runner.Tick, 0, CommandKind.SignArmsControlTreaty, 1, 0, 0));
        runner.Advance(1);
        Assert.Equal(-1, match.Politics.ArmsControlPartnerOf(0));

        match.Economy.FixtureStock(first, "G-WARHEAD", Fix64.FromInt(-1));
        runner.Submit(new Command(runner.Tick, 0, CommandKind.SignArmsControlTreaty, 1, 0, 0));
        runner.Advance(1);

        Assert.Equal(1, match.Politics.ArmsControlPartnerOf(0));
        Assert.Equal(0, match.Politics.ArmsControlPartnerOf(1));
        Assert.Equal(Fix64.FromRatio(4, 5), match.Politics.ModernWarheadUpkeepFactor(0));
    }

    private static MatchModel NewMatch(ulong seed)
    {
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, Seats.Length).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), Seats, controls,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        return match;
    }

    private static (MatchModel Match, SimRunner Runner) PrepareHumanRetaliationMatch(ulong seed)
    {
        MatchModel match = NewMatch(seed);
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8", "WAR-16", "INQ-17");

        int humanWorks = SettlementOf(match, 0);
        int attackerWorks = SettlementOf(match, 1);
        foreach (int settlement in new[] { humanWorks, attackerWorks })
        {
            match.Economy.FixtureSetIronWork(settlement, "enrichment_works", 1);
            match.Economy.FixtureStock(settlement, "G-WARHEAD", Fix64.One);
            match.Economy.FixtureStock(settlement, "G-ALLOY", Fix64.FromInt(10));
            match.Economy.FixtureStock(settlement, "G-FUEL", Fix64.FromInt(10));
        }

        match.Politics.ForceContact(0, 1);
        match.Politics.FixtureReveal(0, match.Economy.SettlementLite(attackerWorks).SiteTile);
        match.Politics.FixtureReveal(1, match.Economy.SettlementLite(humanWorks).SiteTile);
        Assert.True(match.Politics.OrderWar(1, 0));
        return (match, runner);
    }

    private static byte[] Snapshot(MatchModel match)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true)) match.WriteSnapshot(writer);
        return stream.ToArray();
    }

    private static int SettlementOf(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

    private static void GrantEverySeat(MatchModel match, SimRunner runner, params string[] projects)
    {
        for (int civ = 0; civ < Seats.Length; civ++) Grant(match, runner, civ, projects);
    }

    private static void Grant(MatchModel match, SimRunner runner, int civ, params string[] projects)
    {
        foreach (string project in projects)
            runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject,
                match.Research.Catalog.IndexOf(project), 0, 0));
        runner.Advance(1);
    }
}
