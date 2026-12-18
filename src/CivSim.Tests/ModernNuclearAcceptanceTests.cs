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
    public void First_use_applies_documented_strike_and_world_consequences_and_snapshot_replays_them()
    {
        const ulong seed = 20261235;
        (MatchModel live, SimRunner liveRunner, int target, int adjacent, int ringTwo, int remote,
            Fix64 attackerCohesionBeforeStrike, Fix64 attackerCohesionAfterStrike) =
            PrepareFirstUseConsequenceMatch(seed);
        int targetTile = live.Economy.SettlementLite(target).SiteTile;
        int adjacentTile = live.Economy.SettlementLite(adjacent).SiteTile;
        int remotePopulation = live.Economy.Population(target);
        int expectedSurvivors = (Fix64.FromInt(remotePopulation) * Fix64.FromRatio(2, 5) + Fix64.Half).FloorToInt();

        Assert.True(live.Politics.NuclearAggressorOf(0));
        Assert.Equal(1, live.Politics.NuclearFirstUseStrikeCount(0));
        Assert.Equal(Fix64.One - Fix64.FromRatio(15, 100), live.Politics.NuclearLegacyFactor(0));
        Assert.Equal(attackerCohesionBeforeStrike - Fix64.FromRatio(1, 10), attackerCohesionAfterStrike);
        Assert.Equal(-60, live.Politics.FixtureRelations(0, 1));
        Assert.Equal(-60, live.Politics.FixtureRelations(0, 2));
        Assert.Equal(-60, live.Politics.FixtureRelations(0, 3));
        Assert.Equal(WorldAssemblyMotionKind.Sanctions, live.Politics.PendingAssemblyMotion?.Kind);
        Assert.Equal(0, live.Politics.PendingAssemblyMotion?.Target);
        Assert.Contains(live.Politics.Events, e => e.Kind == PoliticsEventKind.NuclearFirstUse &&
            e.Civ == 3 && e.Other == 0 && e.B == 15);

        live.Politics.ClearEvents();
        byte[] pendingStrikeSnapshot = Snapshot(live);
        liveRunner.Advance(ResearchSystem.SeasonTicks);
        int nuclearDeaths = live.Economy.LastDeathEventCountByCause(EconomyDeathCause.NuclearStrike);
        liveRunner.Advance(ResearchSystem.SeasonTicks);

        (MatchModel restored, _, _, _, _, _, _, _) = PrepareFirstUseConsequenceMatch(seed);
        using (var stream = new MemoryStream(pendingStrikeSnapshot))
        using (var reader = new BinaryReader(stream)) restored.ReadSnapshot(reader);
        restored.Politics.ClearEvents();
        var restoredRunner = new SimRunner(restored, startTick: restored.Economy.Tick);
        restoredRunner.Advance(ResearchSystem.SeasonTicks);
        int replayNuclearDeaths = restored.Economy.LastDeathEventCountByCause(EconomyDeathCause.NuclearStrike);
        restoredRunner.Advance(ResearchSystem.SeasonTicks);

        Assert.Equal(live.ComputeChecksum(), restored.ComputeChecksum());
        Assert.Equal(live.Politics.Events, restored.Politics.Events);
        Assert.Equal(live.Politics.PendingAssemblyMotion, restored.Politics.PendingAssemblyMotion);
        Assert.Equal(remotePopulation - expectedSurvivors, nuclearDeaths);
        Assert.Equal(nuclearDeaths, replayNuclearDeaths);
        Assert.Equal(Fix64.FromInt(100), live.Economy.ModernFalloutAt(targetTile));
        Assert.Equal(Fix64.FromInt(50), live.Economy.ModernFalloutAt(adjacentTile));
        Assert.Equal(Fix64.FromInt(25), live.Economy.ModernFalloutAt(ringTwo));
        Assert.Equal(Fix64.Zero, live.Politics.NuclearWarheadCount(1));
        Assert.Equal(0, live.Economy.FixtureSettlementStructureCount(target, "granary"));
        Assert.Equal(0, live.Economy.FixtureIronStructureCount(target, "enrichment_works"));
        Assert.Equal(0, live.Economy.FixtureSettlementStructureCount(adjacent, "granary"));
        Fix64 winterFactor = Fix64.One - Fix64.FromRatio(5, 100);
        Assert.Equal(Fix64.Zero, live.Economy.FixtureModernNuclearYieldFactor(targetTile));
        Assert.Equal((Fix64.One - Fix64.FromInt(50) / Fix64.FromInt(100)) * winterFactor,
            live.Economy.FixtureModernNuclearYieldFactor(adjacentTile));
        Assert.Equal((Fix64.One - Fix64.FromInt(25) / Fix64.FromInt(100)) * winterFactor,
            live.Economy.FixtureModernNuclearYieldFactor(ringTwo));
        Assert.Equal(winterFactor, live.Economy.FixtureModernNuclearYieldFactor(remote));
        Assert.Equal(Fix64.FromRatio(5, 100), live.Economy.ModernClimateNuclearPulseThisSeason);
    }

    [Theory]
    [InlineData(WorldCharter.Concord)]
    [InlineData(WorldCharter.Ascendancy)]
    [InlineData(WorldCharter.Renown)]
    public void First_use_applies_each_charters_documented_legacy_backlash(WorldCharter charter)
    {
        (MatchModel match, _, _, _, _, _, _, _) = PrepareFirstUseConsequenceMatch(20261237 + (ulong)charter, charter);
        Fix64 charterScale = charter switch
        {
            WorldCharter.Concord => Fix64.FromRatio(3, 2),
            WorldCharter.Ascendancy => Fix64.FromRatio(3, 4),
            WorldCharter.Renown => Fix64.FromInt(2),
            _ => throw new ArgumentOutOfRangeException(nameof(charter)),
        };

        Assert.Equal(charter, match.Politics.CharterOf(0));
        Assert.Equal(Fix64.One - Fix64.FromRatio(15, 100) * charterScale,
            match.Politics.NuclearLegacyFactor(0));
        Assert.Equal(Fix64.One - Fix64.FromRatio(25, 100) * charterScale,
            match.Politics.NuclearLegacyFactorAfterFirstUse(0));
        if (charter == WorldCharter.Concord)
            Assert.True(match.Politics.CharterBenefitsVoided(0));
        if (charter == WorldCharter.Renown)
        {
            Assert.Equal(Fix64.One, match.Politics.CharterThrivingFactor(0));
            Assert.Equal(Fix64.Zero, match.Politics.CharterSoftClaimRangeFactor(0));
        }
    }

    [Fact]
    public void First_use_applies_bel14_surcharge_and_increases_later_first_use_penalty()
    {
        (MatchModel match, _, _, _, _, _, _, _) = PrepareFirstUseConsequenceMatch(20261241,
            attackerHasBel14: true);

        Assert.Equal(Fix64.One - Fix64.FromRatio(25, 100), match.Politics.NuclearLegacyFactor(0));
        Assert.Equal(Fix64.One - Fix64.FromRatio(35, 100), match.Politics.NuclearLegacyFactorAfterFirstUse(0));
        Assert.Contains(match.Politics.Events, e => e.Kind == PoliticsEventKind.NuclearFirstUse &&
            e.Civ == 3 && e.Other == 0 && e.B == 25);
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

    private static (MatchModel Match, SimRunner Runner, int Target, int Adjacent, int RingTwo, int Remote,
        Fix64 AttackerCohesionBeforeStrike, Fix64 AttackerCohesionAfterStrike)
        PrepareFirstUseConsequenceMatch(ulong seed, WorldCharter? attackerCharter = null,
            bool attackerHasBel14 = false)
    {
        MatchModel match = NewMatch(seed);
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8", "WAR-16", "DIP-12");
        if (attackerCharter is { } charter)
        {
            runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
                match.Research.Catalog.IndexOf("GOV-17"), 0, 0));
            runner.Submit(new Command(runner.Tick, 0, CommandKind.ChooseWorldCharter, (int)charter, 0, 0));
            runner.Advance(1);
        }
        Grant(match, runner, 0, "INQ-17");
        if (attackerHasBel14) Grant(match, runner, 0, "BEL-14");

        int launch = SettlementOf(match, 0);
        int target = SettlementOf(match, 1);
        int adjacent = SettlementOf(match, 2);
        int targetTile = match.Economy.SettlementLite(target).SiteTile;
        var occupied = Enumerable.Range(0, match.Economy.SettlementCount)
            .Select(settlement => match.Economy.SettlementLite(settlement).SiteTile).ToHashSet();
        int adjacentTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) == 1 &&
                match.Economy.FixtureIsHabitableSite(tile) && !occupied.Contains(tile))
            .OrderBy(tile => tile)
            .First();
        match.Economy.FixtureMoveSite(adjacent, adjacentTile);
        int ringTwo = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .First(tile => HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) == 2);
        int remote = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .First(tile => HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) >= 3);

        match.Economy.FixtureBuildStructure(target, "granary");
        match.Economy.FixtureSetIronWork(target, "enrichment_works", 1);
        match.Economy.FixtureStock(target, "G-WARHEAD", Fix64.One);
        match.Economy.FixtureAddPeople(target, 200, age: 30);
        match.Economy.FixtureBuildStructure(adjacent, "granary");
        match.Economy.FixtureSetStoredCohesion(target, Fix64.Half);
        match.Economy.FixtureSetIronWork(launch, "enrichment_works", 1);
        match.Economy.FixtureStock(launch, "G-WARHEAD", Fix64.One);
        match.Economy.FixtureStock(launch, "G-ALLOY", Fix64.FromInt(10));
        match.Economy.FixtureStock(launch, "G-FUEL", Fix64.FromInt(10));

        for (int first = 0; first < 4; first++)
        for (int second = first + 1; second < 4; second++)
            match.Politics.ForceContact(first, second);
        int launchTile = match.Economy.SettlementLite(launch).SiteTile;
        for (int civ = 0; civ < 4; civ++)
        {
            match.Politics.FixtureReveal(civ, launchTile);
            match.Politics.FixtureReveal(civ, targetTile);
        }
        for (int civ = 1; civ < 4; civ++) match.Politics.FixtureSetRelations(0, civ, 0);
        if (match.Politics.CharterOf(0) == WorldCharter.Concord)
        {
            match.Politics.FixtureSetRelations(2, 1, -30);
            match.Politics.FixtureSetRelations(3, 1, -30);
            Assert.True(match.Politics.OrderAssemblyWarAuthorization(0, 1));
            int seasons = 0;
            while (!match.Politics.HasAssemblyWarAuthorization(0, 1) && seasons++ < 8)
                runner.Advance(ResearchSystem.SeasonTicks);
            Assert.True(match.Politics.HasAssemblyWarAuthorization(0, 1));
        }
        Assert.True(match.Politics.OrderWar(0, 1));
        match.Economy.FixtureSetStoredCohesion(launch, Fix64.FromRatio(9, 10));
        Fix64 attackerCohesionBeforeStrike = match.Economy.FixtureTerritoryCohesion(launch);
        Assert.True(match.Politics.OrderModernStrikeFromAi(0, target, (int)NuclearDelivery.Rocket, launch));
        Fix64 attackerCohesionAfterStrike = match.Economy.FixtureTerritoryCohesion(launch);

        return (match, runner, target, adjacent, ringTwo, remote,
            attackerCohesionBeforeStrike, attackerCohesionAfterStrike);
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
