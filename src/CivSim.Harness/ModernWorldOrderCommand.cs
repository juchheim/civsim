using System;
using System.Globalization;
using System.IO;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>Reproducible M-T7 live diagnostic for assembly, collective defense, and Charter edge rules.</summary>
internal static class ModernWorldOrderCommand
{
    private const ulong DefaultSeed = 20261216;
    private static readonly EconomyArchetype[] Archetypes =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    public static int Run(string[] args)
    {
        string? packPath = null;
        ulong seed = DefaultSeed;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = Next(args, ref i); break;
                case "--seed": seed = ulong.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                default: throw new ArgumentException($"Unknown modern-world-order option '{args[i]}'.");
            }
        }
        if (packPath is null) throw new ArgumentException("modern-world-order requires --pack FILE.");

        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        GeneratedWorld world = WorldGenerator.Generate(seed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(seed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        ulong fingerprint = WorldEconomyInput.FromGeneratedWorld(world).Fingerprint;

        GrantEverySeat(match, runner, "KEY-8", "DIP-12");
        for (int civ = 0; civ < 4; civ++)
            if (civ != 1) match.Politics.ForceContact(1, civ);
        match.Politics.Diplomacy.Set(0, 1, 10);
        match.Politics.Diplomacy.Set(2, 1, -30);
        match.Politics.Diplomacy.Set(3, 1, 0);

        Submit(runner, 0, CommandKind.ProposeAssemblyVote, 1, (int)TradeGood.Salt);
        int seasons = 0;
        while (match.Politics.PendingAssemblyMotion is not null && seasons++ < 8)
            AdvanceToNextSeason(runner);

        PoliticsEvent[] resolutions = match.Politics.Events.Where(e => e.Kind == PoliticsEventKind.AssemblyVoteResolved && e.Other == 1)
            .OrderBy(e => e.Civ).ToArray();
        PoliticsEvent[] ballots = match.Politics.Events.Where(e => e.Kind == PoliticsEventKind.AssemblyVoteCast && e.Civ == 0 && e.Other == 1).ToArray();
        int[] resolutionObservers = resolutions.Select(e => (int)e.Civ).Distinct().OrderBy(civ => civ).ToArray();
        bool samePublicResult = resolutions.Length == 4 && resolutionObservers.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                                resolutions.All(e => e.A == resolutions[0].A && e.B == resolutions[0].B);
        int yesWeight = resolutions.Length == 0 ? 0 : resolutions[0].B & 0x3ff;
        int noWeight = resolutions.Length == 0 ? 0 : (resolutions[0].B >> 10) & 0x3ff;
        bool charterBlocked = resolutions.Length > 0 && (resolutions[0].B & (1 << 20)) != 0;
        bool embargoApplied = new[] { 0, 2, 3 }.All(civ => match.Politics.Embargoes(civ, 1, TradeGood.Salt));
        bool assemblyPassed = match.Politics.PendingAssemblyMotion is null && samePublicResult && ballots.Length == 3 &&
                              yesWeight > noWeight && !charterBlocked && embargoApplied;
        Console.WriteLine($"M-T7 assembly: {(assemblyPassed ? "PASS" : "FAIL")} seed={seed} world={fingerprint:x16} " +
                          $"meetingSeason={match.Politics.Season} yesWeight={yesWeight} noWeight={noWeight} publicResults={resolutions.Length} " +
                          $"resultObservers={string.Join(',', resolutionObservers)} ballots={ballots.Length} " +
                          $"saltEmbargoDelegates={string.Join(',', new[] { 0, 2, 3 }.Where(civ => match.Politics.Embargoes(civ, 1, TradeGood.Salt)))}");
        foreach (PoliticsEvent ballot in ballots.OrderBy(e => e.A))
            Console.WriteLine($"  public ballot observer={ballot.Civ} voter={ballot.A} weight={(ballot.B >> 8) & 0xff} yes={((ballot.B & (1 << 16)) != 0)}");

        bool assemblySnapshotPassed = RunAssemblySnapshotDiagnostic(pack, seed);

        GrantEverySeat(match, runner, "KEY-3");
        Grant(match, runner, 0, "DIP-16");
        Grant(match, runner, 1, "DIP-16");
        Grant(match, runner, 2, "DIP-16");
        for (int a = 0; a < 4; a++)
            for (int b = a + 1; b < 4; b++)
                match.Politics.ForceContact(a, b);

        match.Politics.Diplomacy.Set(0, 1, 0);
        match.Politics.Diplomacy.Set(2, 0, 0);
        match.Politics.Diplomacy.Set(2, 1, 0);
        Submit(runner, 0, CommandKind.FormLeague, 1);
        int firstJoin = match.Politics.Diplomacy.Relations(0, 1);
        match.Politics.Diplomacy.Set(2, 0, 0);
        match.Politics.Diplomacy.Set(2, 1, 0);
        Submit(runner, 2, CommandKind.FormLeague, 0);
        int secondJoinA = match.Politics.Diplomacy.Relations(2, 0);
        int secondJoinB = match.Politics.Diplomacy.Relations(2, 1);
        bool pactFormed = match.Politics.InCollectiveSecurityPact(0) && match.Politics.InCollectiveSecurityPact(1) &&
                          match.Politics.InCollectiveSecurityPact(2) && match.Politics.Leagues[match.Politics.LeagueOf(0)].Members.Count == 3;

        int beforeLeaveA = match.Politics.Diplomacy.Relations(0, 1);
        int beforeLeaveB = match.Politics.Diplomacy.Relations(0, 2);
        int reputationBeforeLeave = match.Politics.Diplomacy.Reputation(0);
        Submit(runner, 0, CommandKind.LeaveCollectiveSecurity);
        int afterLeaveA = match.Politics.Diplomacy.Relations(0, 1);
        int afterLeaveB = match.Politics.Diplomacy.Relations(0, 2);
        int reputationAfterLeave = match.Politics.Diplomacy.Reputation(0);
        bool pactCostsPassed = pactFormed && firstJoin == -10 && secondJoinA == -10 && secondJoinB == -10 &&
                               afterLeaveA == beforeLeaveA - 60 && afterLeaveB == beforeLeaveB - 60 &&
                               reputationAfterLeave == reputationBeforeLeave - 30 && !match.Politics.InCollectiveSecurityPact(0) &&
                               match.Politics.AreCollectiveSecurityPartners(1, 2);
        Console.WriteLine($"M-T7 pact costs: {(pactCostsPassed ? "PASS" : "FAIL")} seed={seed} " +
                          $"joinRelations=(c0→c1:{firstJoin}, c2→c0:{secondJoinA}, c2→c1:{secondJoinB}) " +
                          $"leaveRelations=(c0→c1:{beforeLeaveA}→{afterLeaveA}, c0→c2:{beforeLeaveB}→{afterLeaveB}) " +
                          $"leaveReputation={reputationBeforeLeave}→{reputationAfterLeave} remainingPact=1-2");

        bool pactDefensePassed = RunPactDefenseDiagnostic(pack, seed);
        bool pactWideDefensePassed = RunPactWideDefenseDiagnostic(pack, seed);
        bool crossPactDefensePassed = RunCrossPactDefenseDiagnostic(pack, seed);
        bool sharedEmbargoPassed = RunPactSharedEmbargoDiagnostic(pack, seed);
        bool assemblyTiePassed = RunWeightedAssemblyTieDiagnostic(pack, seed);
        bool warMandateSnapshotPassed = RunWarMandateSnapshotDiagnostic(pack, seed);
        bool charterEdgePassed = RunVoidedConcordVoteDiagnostic(pack, seed);
        Console.WriteLine($"diagnostic-run: ticks={runner.Tick} commands={runner.AppliedCommands.Count} checksum={runner.CurrentChecksum:x16}");
        return assemblyPassed && assemblySnapshotPassed && pactCostsPassed && pactDefensePassed &&
               pactWideDefensePassed && crossPactDefensePassed && assemblyTiePassed &&
               sharedEmbargoPassed &&
               warMandateSnapshotPassed && charterEdgePassed ? 0 : 1;
    }

    private static bool RunPactSharedEmbargoDiagnostic(ContentPack pack, ulong seed)
    {
        ulong embargoSeed = seed ^ 0x452821e638d01377UL;
        GeneratedWorld world = WorldGenerator.Generate(embargoSeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(embargoSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8", "KEY-3", "DIP-16");
        for (int a = 0; a < 4; a++)
            for (int b = a + 1; b < 4; b++)
                match.Politics.ForceContact(a, b);

        Submit(runner, 0, CommandKind.FormLeague, 1);
        bool pactFormed = match.Politics.AreCollectiveSecurityPartners(0, 1);
        bool setByFirst = match.Politics.OrderEmbargo(0, 2, TradeGood.Salt, on: true);
        bool sharedToPartner = match.Politics.Embargoes(1, 2, TradeGood.Salt);
        bool notAppliedToUnrelated = !match.Politics.Embargoes(3, 2, TradeGood.Salt);
        bool passed = pactFormed && setByFirst && sharedToPartner && notAppliedToUnrelated;
        Console.WriteLine($"M-T7 pact shared embargo: {(passed ? "PASS" : "FAIL")} seed={embargoSeed} " +
                          $"pact={pactFormed} issuerSet={setByFirst} partnerSees={sharedToPartner} " +
                          $"unrelatedUnaffected={notAppliedToUnrelated} checksum={runner.CurrentChecksum:x16}");
        return passed;
    }

    private static bool RunAssemblySnapshotDiagnostic(ContentPack pack, ulong seed)
    {
        ulong replaySeed = seed ^ 0x6a09e667f3bcc909UL;
        GeneratedWorld world = WorldGenerator.Generate(replaySeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel original = MatchModel.Create(replaySeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        original.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var originalRunner = new SimRunner(original);
        GrantEverySeat(original, originalRunner, "KEY-8", "DIP-12");
        for (int civ = 0; civ < 4; civ++)
            if (civ != 1) original.Politics.ForceContact(1, civ);
        original.Politics.Diplomacy.Set(0, 1, 10);
        original.Politics.Diplomacy.Set(2, 1, -30);
        original.Politics.Diplomacy.Set(3, 1, 0);
        Submit(originalRunner, 0, CommandKind.ProposeAssemblyVote, 1, (int)TradeGood.Salt);

        WorldAssemblyMotion? savedMotion = original.Politics.PendingAssemblyMotion;
        using var snapshot = new MemoryStream();
        using (var writer = new BinaryWriter(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            original.WriteSnapshot(writer);
            writer.Flush();
        }

        MatchModel restored = MatchModel.Create(replaySeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        restored.Research.DiagnosticDraftProjectGrantsEnabled = true;
        snapshot.Position = 0;
        using (var reader = new BinaryReader(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
            restored.ReadSnapshot(reader);
        var restoredRunner = new SimRunner(restored, startTick: originalRunner.Tick);

        bool roundTripPassed = savedMotion.HasValue && restored.Politics.PendingAssemblyMotion == savedMotion &&
                               originalRunner.CurrentChecksum == restoredRunner.CurrentChecksum;
        original.Politics.ClearEvents();
        restored.Politics.ClearEvents();
        int seasons = 0;
        while (original.Politics.PendingAssemblyMotion is not null && seasons++ < 8)
        {
            AdvanceToNextSeason(originalRunner);
            AdvanceToNextSeason(restoredRunner);
            roundTripPassed &= originalRunner.CurrentChecksum == restoredRunner.CurrentChecksum;
        }

        PoliticsEvent[] originalEvents = original.Politics.Events
            .Where(e => e.Kind is PoliticsEventKind.AssemblyVoteCast or PoliticsEventKind.AssemblyVoteResolved)
            .OrderBy(e => e.Tick).ThenBy(e => e.Kind).ThenBy(e => e.Civ).ThenBy(e => e.A).ThenBy(e => e.B).ToArray();
        PoliticsEvent[] restoredEvents = restored.Politics.Events
            .Where(e => e.Kind is PoliticsEventKind.AssemblyVoteCast or PoliticsEventKind.AssemblyVoteResolved)
            .OrderBy(e => e.Tick).ThenBy(e => e.Kind).ThenBy(e => e.Civ).ThenBy(e => e.A).ThenBy(e => e.B).ToArray();
        bool eventsMatch = originalEvents.SequenceEqual(restoredEvents) && originalEvents.Length > 0 &&
                           originalEvents.Any(e => e.Kind == PoliticsEventKind.AssemblyVoteCast) &&
                           originalEvents.Any(e => e.Kind == PoliticsEventKind.AssemblyVoteResolved);
        bool finalStateMatches = original.Politics.PendingAssemblyMotion is null && restored.Politics.PendingAssemblyMotion is null &&
                                 original.Politics.HasAssemblyWarAuthorization(0, 1) == restored.Politics.HasAssemblyWarAuthorization(0, 1) &&
                                 new[] { 0, 2, 3 }.All(civ =>
                                     original.Politics.Embargoes(civ, 1, TradeGood.Salt) == restored.Politics.Embargoes(civ, 1, TradeGood.Salt)) &&
                                 new[] { 0, 2, 3 }.All(civ => original.Politics.Embargoes(civ, 1, TradeGood.Salt));
        bool passed = roundTripPassed && eventsMatch && finalStateMatches;
        Console.WriteLine($"M-T7 Assembly snapshot replay: {(passed ? "PASS" : "FAIL")} seed={replaySeed} " +
                          $"restoredMotion={restored.Politics.PendingAssemblyMotion?.Kind ?? savedMotion?.Kind} " +
                          $"events={restoredEvents.Length} checksumsMatch={roundTripPassed} eventsMatch={eventsMatch} " +
                          $"embargoApplied={finalStateMatches} checksum={restoredRunner.CurrentChecksum:x16}");
        return passed;
    }

    private static bool RunPactDefenseDiagnostic(ContentPack pack, ulong seed)
    {
        ulong defenseSeed = seed ^ 0x9e3779b97f4a7c15UL;
        GeneratedWorld world = WorldGenerator.Generate(defenseSeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(defenseSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        ulong fingerprint = WorldEconomyInput.FromGeneratedWorld(world).Fingerprint;

        GrantEverySeat(match, runner, "KEY-8", "KEY-3");
        Grant(match, runner, 0, "GOV-17", "DIP-16");
        Grant(match, runner, 1, "DIP-16");
        for (int a = 0; a < 4; a++)
            for (int b = a + 1; b < 4; b++)
                match.Politics.ForceContact(a, b);

        runner.Submit(PlayerCommands.ChooseWorldCharter(runner.Tick, 0, WorldCharter.Concord));
        runner.Advance(1);
        bool charterSelected = match.Politics.CharterOf(0) == WorldCharter.Concord;

        // The attack predates the pact. Joining the pact must not turn a past attack into automatic war entry.
        Submit(runner, 3, CommandKind.DeclareWar, 1);
        bool externalAttack = match.Politics.Diplomacy.AtWar(3, 1);
        Submit(runner, 0, CommandKind.FormLeague, 1);
        bool pactFormed = match.Politics.InCollectiveSecurityPact(0) && match.Politics.InCollectiveSecurityPact(1);
        bool defensiveEntryVisible = match.Politics.CanEnterCollectiveDefense(0, 3) &&
                                     !match.Politics.Diplomacy.AtWar(0, 3);

        using var pactSnapshot = new MemoryStream();
        using (var writer = new BinaryWriter(pactSnapshot, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            match.WriteSnapshot(writer);
            writer.Flush();
        }
        MatchModel restored = MatchModel.Create(defenseSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        restored.Research.DiagnosticDraftProjectGrantsEnabled = true;
        pactSnapshot.Position = 0;
        using (var reader = new BinaryReader(pactSnapshot, System.Text.Encoding.UTF8, leaveOpen: true))
            restored.ReadSnapshot(reader);
        var restoredRunner = new SimRunner(restored, startTick: runner.Tick);
        bool pactRoundTripPassed = restoredRunner.CurrentChecksum == runner.CurrentChecksum &&
                                   restored.Politics.InCollectiveSecurityPact(0) && restored.Politics.InCollectiveSecurityPact(1) &&
                                   restored.Politics.Diplomacy.AtWar(3, 1) && !restored.Politics.Diplomacy.AtWar(0, 3) &&
                                   restored.Politics.CanEnterCollectiveDefense(0, 3);
        match.Politics.ClearEvents();
        restored.Politics.ClearEvents();
        Submit(runner, 0, CommandKind.DeclareWar, 3);
        Submit(restoredRunner, 0, CommandKind.DeclareWar, 3);
        PoliticsEvent[] originalDefenseEvents = match.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.WarDeclared && (e.Civ == 0 || e.Civ == 3))
            .OrderBy(e => e.Civ).ThenBy(e => e.Other).ThenBy(e => e.A).ThenBy(e => e.B).ToArray();
        PoliticsEvent[] restoredDefenseEvents = restored.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.WarDeclared && (e.Civ == 0 || e.Civ == 3))
            .OrderBy(e => e.Civ).ThenBy(e => e.Other).ThenBy(e => e.A).ThenBy(e => e.B).ToArray();
        pactRoundTripPassed &= originalDefenseEvents.SequenceEqual(restoredDefenseEvents) && originalDefenseEvents.Length == 2 &&
                               runner.CurrentChecksum == restoredRunner.CurrentChecksum &&
                               restored.Politics.Diplomacy.AtWar(0, 3) && restored.Politics.Diplomacy.AtWar(1, 3);
        bool concordDefensiveEntry = match.Politics.Diplomacy.AtWar(0, 3) &&
                                     !match.Politics.HasAssemblyWarAuthorization(0, 3);

        // A pact member's own offensive war is not collective; Concord's defense exception cannot authorize it.
        Submit(runner, 1, CommandKind.DeclareWar, 2);
        bool memberOffensiveWar = match.Politics.Diplomacy.AtWar(1, 2);
        bool memberWarStayedBilateral = match.Politics.Diplomacy.AtWar(1, 2) && !match.Politics.Diplomacy.AtWar(0, 2);
        Submit(runner, 0, CommandKind.DeclareWar, 2);
        bool concordOffensiveDenied = !match.Politics.HasAssemblyWarAuthorization(0, 2) &&
                                      !match.Politics.Diplomacy.AtWar(0, 2);

        bool passed = charterSelected && externalAttack && pactFormed && defensiveEntryVisible && pactRoundTripPassed && concordDefensiveEntry &&
                      memberOffensiveWar && memberWarStayedBilateral && concordOffensiveDenied;
        Console.WriteLine($"M-T7 pact defense: {(passed ? "PASS" : "FAIL")} seed={defenseSeed} world={fingerprint:x16} " +
                          $"charter={match.Politics.CharterOf(0)} pastAttack={externalAttack} pact={pactFormed} " +
                          $"defenseVisible={defensiveEntryVisible} concordDefenseEntry={concordDefensiveEntry} " +
                          $"snapshotReplay={pactRoundTripPassed} defenseEvents={restoredDefenseEvents.Length} " +
                          $"memberOffense={memberOffensiveWar} partnerDraggedIntoOffense={match.Politics.Diplomacy.AtWar(0, 2)} " +
                          $"concordOffenseWithoutMandateDenied={concordOffensiveDenied} checksum={runner.CurrentChecksum:x16}");
        return passed;
    }

    private static bool RunPactWideDefenseDiagnostic(ContentPack pack, ulong seed)
    {
        ulong defenseSeed = seed ^ 0x243f6a8885a308d3UL;
        GeneratedWorld world = WorldGenerator.Generate(defenseSeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(defenseSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        ulong fingerprint = WorldEconomyInput.FromGeneratedWorld(world).Fingerprint;

        GrantEverySeat(match, runner, "KEY-8", "KEY-3");
        Grant(match, runner, 0, "GOV-17", "DIP-16");
        Grant(match, runner, 1, "DIP-16");
        for (int a = 0; a < 4; a++)
            for (int b = a + 1; b < 4; b++)
                match.Politics.ForceContact(a, b);
        runner.Submit(PlayerCommands.ChooseWorldCharter(runner.Tick, 0, WorldCharter.Concord));
        runner.Advance(1);
        Submit(runner, 0, CommandKind.FormLeague, 1);
        bool pactFormed = match.Politics.InCollectiveSecurityPact(0) && match.Politics.InCollectiveSecurityPact(1) &&
                          match.Politics.AreCollectiveSecurityPartners(0, 1);
        bool peacefulBeforeAttack = Enumerable.Range(0, 4).All(a =>
            Enumerable.Range(a + 1, 3 - a).All(b => !match.Politics.Diplomacy.AtWar(a, b)));

        match.Politics.ClearEvents();
        Submit(runner, 3, CommandKind.DeclareWar, 1);
        bool pactWideDefense = match.Politics.Diplomacy.AtWar(3, 1) && match.Politics.Diplomacy.AtWar(3, 0) &&
                               match.Politics.Diplomacy.AtWar(0, 3) && match.Politics.Diplomacy.AtWar(1, 3) &&
                               match.Politics.AreCollectiveSecurityPartners(0, 1);
        PoliticsEvent[] defenseEvents = match.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.WarDeclared &&
                        (e.Civ == 0 || e.Civ == 1 || e.Civ == 3) && (e.Other == 0 || e.Other == 1 || e.Other == 3))
            .OrderBy(e => e.Civ).ThenBy(e => e.Other).ThenBy(e => e.A).ThenBy(e => e.B).ToArray();
        bool publicWarRecords = defenseEvents.Length == 4 &&
                                defenseEvents.Any(e => e.Civ == 3 && e.Other == 0 && e.A == 0) &&
                                defenseEvents.Any(e => e.Civ == 0 && e.Other == 3 && e.A == 1) &&
                                defenseEvents.Any(e => e.Civ == 3 && e.Other == 1 && e.A == 0) &&
                                defenseEvents.Any(e => e.Civ == 1 && e.Other == 3 && e.A == 1);
        bool passed = pactFormed && peacefulBeforeAttack && pactWideDefense && publicWarRecords;
        Console.WriteLine($"M-T7 pact-wide defense: {(passed ? "PASS" : "FAIL")} seed={defenseSeed} world={fingerprint:x16} " +
                          $"pactFormed={pactFormed} peacefulBeforeAttack={peacefulBeforeAttack} " +
                          $"bothDefendersEntered={pactWideDefense} warEvents={defenseEvents.Length} " +
                          $"checksum={runner.CurrentChecksum:x16}");
        return passed;
    }

    private static bool RunCrossPactDefenseDiagnostic(ContentPack pack, ulong seed)
    {
        ulong defenseSeed = seed ^ 0x13198a2e03707344UL;
        GeneratedWorld world = WorldGenerator.Generate(defenseSeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(defenseSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8", "KEY-3", "DIP-16");
        for (int a = 0; a < 4; a++)
            for (int b = a + 1; b < 4; b++)
                match.Politics.ForceContact(a, b);

        Submit(runner, 0, CommandKind.FormLeague, 1);
        Submit(runner, 2, CommandKind.FormLeague, 3);
        bool bothPactsFormed = match.Politics.AreCollectiveSecurityPartners(0, 1) &&
                                match.Politics.AreCollectiveSecurityPartners(2, 3);
        match.Politics.ClearEvents();
        Submit(runner, 0, CommandKind.DeclareWar, 2);

        bool victimPactEntered = match.Politics.Diplomacy.AtWar(0, 2) && match.Politics.Diplomacy.AtWar(0, 3);
        bool attackerPactStayedOut = !match.Politics.Diplomacy.AtWar(1, 2) && !match.Politics.Diplomacy.AtWar(1, 3);
        bool membershipsRemain = match.Politics.AreCollectiveSecurityPartners(0, 1) &&
                                 match.Politics.AreCollectiveSecurityPartners(2, 3);
        bool passed = bothPactsFormed && victimPactEntered && attackerPactStayedOut && membershipsRemain;
        Console.WriteLine($"M-T7 cross-pact defense: {(passed ? "PASS" : "FAIL")} seed={defenseSeed} " +
                          $"bothPacts={bothPactsFormed} victimPactEntered={victimPactEntered} " +
                          $"attackerPactStayedOut={attackerPactStayedOut} membershipsRemain={membershipsRemain} " +
                          $"checksum={runner.CurrentChecksum:x16}");
        return passed;
    }

    private static bool RunWeightedAssemblyTieDiagnostic(ContentPack pack, ulong seed)
    {
        ulong voteSeed = seed ^ 0x082efa98ec4e6c89UL;
        GeneratedWorld world = WorldGenerator.Generate(voteSeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(voteSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        GrantEverySeat(match, runner, "KEY-8", "DIP-12");
        GrantAndChooseCharter(match, runner, 0, WorldCharter.Concord);
        for (int a = 0; a < 4; a++)
            for (int b = a + 1; b < 4; b++)
                match.Politics.ForceContact(a, b);
        match.Politics.Diplomacy.Set(2, 1, 0);
        match.Politics.Diplomacy.Set(3, 1, 0);

        Submit(runner, 0, CommandKind.ProposeAssemblyVote, 1, (int)TradeGood.Salt);
        int seasons = 0;
        while (match.Politics.PendingAssemblyMotion is not null && seasons++ < 8)
            AdvanceToNextSeason(runner);
        PoliticsEvent[] resolutions = match.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.AssemblyVoteResolved && e.Other == 1)
            .OrderBy(e => e.Civ).ToArray();
        int yesWeight = resolutions.Length == 0 ? 0 : resolutions[0].B & 0x3ff;
        int noWeight = resolutions.Length == 0 ? 0 : (resolutions[0].B >> 10) & 0x3ff;
        bool publicResolution = resolutions.Length == 4 &&
            resolutions.Select(e => (int)e.Civ).Distinct().OrderBy(civ => civ).SequenceEqual(new[] { 0, 1, 2, 3 });
        bool embargoApplied = new[] { 0, 2, 3 }.Any(civ => match.Politics.Embargoes(civ, 1, TradeGood.Salt));
        bool passed = match.Politics.PendingAssemblyMotion is null && publicResolution &&
                      yesWeight == noWeight && yesWeight == 2 && noWeight == 2 && !embargoApplied;
        Console.WriteLine($"M-T7 weighted tie: {(passed ? "PASS" : "FAIL")} seed={voteSeed} " +
                          $"yesWeight={yesWeight} noWeight={noWeight} publicResults={resolutions.Length} " +
                          $"embargoApplied={embargoApplied} checksum={runner.CurrentChecksum:x16}");
        return passed;
    }

    private static bool RunVoidedConcordVoteDiagnostic(ContentPack pack, ulong seed)
    {
        ulong voteSeed = seed ^ 0xd1b54a32d192ed03UL;
        GeneratedWorld world = WorldGenerator.Generate(voteSeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(voteSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        ulong fingerprint = WorldEconomyInput.FromGeneratedWorld(world).Fingerprint;

        GrantEverySeat(match, runner, "KEY-8", "WAR-16", "DIP-12", "DIP-16");
        for (int a = 0; a < 4; a++)
            for (int b = a + 1; b < 4; b++)
                match.Politics.ForceContact(a, b);
        match.Politics.Diplomacy.Set(3, 1, -30);

        // Start the conventional war before GOV-17 so the case can isolate the Charter edge at the vote.
        Submit(runner, 1, CommandKind.FormLeague, 3);
        Submit(runner, 1, CommandKind.DeclareWar, 2);
        bool pactFormed = match.Politics.InCollectiveSecurityPact(1) && match.Politics.InCollectiveSecurityPact(3);
        bool targetWarStarted = match.Politics.Diplomacy.AtWar(1, 2);

        GrantAndChooseCharter(match, runner, 0, WorldCharter.Ascendancy);
        GrantAndChooseCharter(match, runner, 1, WorldCharter.Concord);
        GrantAndChooseCharter(match, runner, 3, WorldCharter.Concord);
        Grant(match, runner, 1, "INQ-17");
        bool chartersSelected = match.Politics.CharterOf(0) == WorldCharter.Ascendancy &&
                                match.Politics.CharterOf(1) == WorldCharter.Concord &&
                                match.Politics.CharterOf(3) == WorldCharter.Concord;

        int launch = SettlementOf(match, 1), target = SettlementOf(match, 2);
        int targetTile = match.Economy.SettlementLite(target).SiteTile;
        match.Economy.FixtureSetIronWork(launch, "enrichment_works", 1);
        match.Economy.FixtureStock(launch, "G-WARHEAD", Fix64.One);
        match.Economy.FixtureStock(launch, "G-ALLOY", Fix64.FromInt(10));
        match.Economy.FixtureStock(launch, "G-FUEL", Fix64.FromInt(10));
        match.Politics.FixtureReveal(1, targetTile);
        runner.Submit(PlayerCommands.Strike(runner.Tick, 1, target, launch, NuclearDelivery.Rocket));
        runner.Advance(1);
        bool firstUseVoidedButCharterStayedPublic = match.Politics.NuclearAggressorOf(1) &&
            match.Politics.CharterOf(1) == WorldCharter.Concord && match.Politics.CharterBenefitsVoided(1);
        bool pactDissolved = !match.Politics.InCollectiveSecurityPact(1) && !match.Politics.InCollectiveSecurityPact(3);
        WorldAssemblyMotion? queued = match.Politics.PendingAssemblyMotion;

        int seasons = 0;
        while (match.Politics.PendingAssemblyMotion is not null && seasons++ < 8)
            AdvanceToNextSeason(runner);

        PoliticsEvent[] resolutions = match.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.AssemblyVoteResolved && e.Other == 1)
            .OrderBy(e => e.Civ).ToArray();
        int[] observers = resolutions.Select(e => (int)e.Civ).Distinct().OrderBy(civ => civ).ToArray();
        bool publicResult = resolutions.Length == 4 && observers.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                            resolutions.All(e => e.A == resolutions[0].A && e.B == resolutions[0].B);
        int yesWeight = resolutions.Length == 0 ? 0 : resolutions[0].B & 0x3ff;
        int noWeight = resolutions.Length == 0 ? 0 : (resolutions[0].B >> 10) & 0x3ff;
        bool charterBlocked = resolutions.Length > 0 && (resolutions[0].B & (1 << 20)) != 0;
        PoliticsEvent[] activeConcordBallots = match.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.AssemblyVoteCast && e.Civ == 0 && e.Other == 1 && e.A == 3)
            .ToArray();
        bool activeConcordDoubleWeight = activeConcordBallots.Length == 1 &&
                                         ((activeConcordBallots[0].B >> 8) & 0xff) == 2;
        TradeGood[] embargoableGoods = Enumerable.Range((int)TradeGood.Tin,
            (int)TradeGood.Iron - (int)TradeGood.Tin).Select(value => (TradeGood)value).ToArray();
        bool sanctionsWithheld = new[] { 0, 2, 3 }.All(voter =>
            embargoableGoods.All(good => !match.Politics.Embargoes(voter, 1, good)));

        Submit(runner, 1, CommandKind.ProposeAssemblyVote, 2, (int)TradeGood.Salt);
        WorldAssemblyMotion? voidedConcordMotion = match.Politics.PendingAssemblyMotion;
        seasons = 0;
        while (match.Politics.PendingAssemblyMotion is not null && seasons++ < 8)
            AdvanceToNextSeason(runner);
        PoliticsEvent[] voidedConcordBallots = match.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.AssemblyVoteCast && e.Civ == 0 && e.Other == 2 && e.A == 1)
            .ToArray();
        bool voidedConcordNormalWeight = voidedConcordBallots.Length == 1 &&
                                          ((voidedConcordBallots[0].B >> 8) & 0xff) == 1 &&
                                          (voidedConcordBallots[0].B & (1 << 16)) != 0;
        PoliticsEvent[] voidedConcordResults = match.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.AssemblyVoteResolved && e.Other == 2)
            .OrderBy(e => e.Civ).ToArray();
        bool voidedConcordResultPublic = voidedConcordResults.Length == 4 &&
            voidedConcordResults.Select(e => (int)e.Civ).Distinct().OrderBy(civ => civ).SequenceEqual(new[] { 0, 1, 2, 3 });
        bool passed = pactFormed && targetWarStarted && chartersSelected && firstUseVoidedButCharterStayedPublic && pactDissolved &&
                      queued is { Proposer: 0, Target: 1, Kind: WorldAssemblyMotionKind.Sanctions } && publicResult &&
                      yesWeight > noWeight && charterBlocked && activeConcordDoubleWeight && sanctionsWithheld &&
                      voidedConcordMotion is { Proposer: 1, Target: 2, Kind: WorldAssemblyMotionKind.Embargo } &&
                      voidedConcordResultPublic && voidedConcordNormalWeight;

        Console.WriteLine($"M-T7 voided Concord vote: {(passed ? "PASS" : "FAIL")} seed={voteSeed} world={fingerprint:x16} " +
                          $"pactDissolved={pactDissolved} firstUseVoidedBenefits={firstUseVoidedButCharterStayedPublic} " +
                          $"queuedProposer={queued?.Proposer} queuedKind={queued?.Kind} yesWeight={yesWeight} noWeight={noWeight} " +
                          $"publicResults={resolutions.Length} charterBlocked={charterBlocked} activeConcordWeight2={activeConcordDoubleWeight} " +
                          $"sanctionsWithheld={sanctionsWithheld} voidedConcordWeight1={voidedConcordNormalWeight} " +
                          $"checksum={runner.CurrentChecksum:x16}");
        return passed;
    }

    private static bool RunWarMandateSnapshotDiagnostic(ContentPack pack, ulong seed)
    {
        ulong mandateSeed = seed ^ 0xa54ff53a5f1d36f1UL;
        GeneratedWorld world = WorldGenerator.Generate(mandateSeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel original = MatchModel.Create(mandateSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        original.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var originalRunner = new SimRunner(original);
        GrantEverySeat(original, originalRunner, "KEY-8", "DIP-12");
        GrantAndChooseCharter(original, originalRunner, 0, WorldCharter.Concord);
        for (int a = 0; a < 4; a++)
            for (int b = a + 1; b < 4; b++)
                original.Politics.ForceContact(a, b);
        original.Politics.Diplomacy.Set(2, 1, -30);
        original.Politics.Diplomacy.Set(3, 1, -30);

        Submit(originalRunner, 0, CommandKind.ProposeAssemblyWar, 1);
        int seasons = 0;
        while (original.Politics.PendingAssemblyMotion is not null && seasons++ < 8)
            AdvanceToNextSeason(originalRunner);
        PoliticsEvent[] results = original.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.AssemblyVoteResolved && e.Other == 1)
            .OrderBy(e => e.Civ).ToArray();
        int[] observers = results.Select(e => (int)e.Civ).Distinct().OrderBy(civ => civ).ToArray();
        bool publicVotePassed = results.Length == 4 && observers.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                                results.All(e => e.A == results[0].A && e.B == results[0].B) &&
                                (results[0].B & 0x3ff) > ((results[0].B >> 10) & 0x3ff);
        bool authorizationGranted = original.Politics.HasAssemblyWarAuthorization(0, 1);

        using var snapshot = new MemoryStream();
        using (var writer = new BinaryWriter(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            original.WriteSnapshot(writer);
            writer.Flush();
        }
        MatchModel restored = MatchModel.Create(mandateSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        restored.Research.DiagnosticDraftProjectGrantsEnabled = true;
        snapshot.Position = 0;
        using (var reader = new BinaryReader(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
            restored.ReadSnapshot(reader);
        var restoredRunner = new SimRunner(restored, startTick: originalRunner.Tick);
        bool restoredAuthorization = restored.Politics.HasAssemblyWarAuthorization(0, 1) &&
                                    originalRunner.CurrentChecksum == restoredRunner.CurrentChecksum;

        original.Politics.ClearEvents();
        restored.Politics.ClearEvents();
        Submit(originalRunner, 0, CommandKind.DeclareWar, 1);
        Submit(restoredRunner, 0, CommandKind.DeclareWar, 1);
        PoliticsEvent[] originalWarEvents = original.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.WarDeclared && (e.Civ == 0 || e.Civ == 1))
            .OrderBy(e => e.Civ).ThenBy(e => e.Other).ToArray();
        PoliticsEvent[] restoredWarEvents = restored.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.WarDeclared && (e.Civ == 0 || e.Civ == 1))
            .OrderBy(e => e.Civ).ThenBy(e => e.Other).ToArray();
        bool consumedOnce = original.Politics.Diplomacy.AtWar(0, 1) && restored.Politics.Diplomacy.AtWar(0, 1) &&
                            !original.Politics.HasAssemblyWarAuthorization(0, 1) && !restored.Politics.HasAssemblyWarAuthorization(0, 1) &&
                            originalWarEvents.SequenceEqual(restoredWarEvents) && originalWarEvents.Length == 2 &&
                            originalRunner.CurrentChecksum == restoredRunner.CurrentChecksum;
        Submit(originalRunner, 0, CommandKind.DeclareWar, 2);
        Submit(restoredRunner, 0, CommandKind.DeclareWar, 2);
        bool secondWarDenied = !original.Politics.Diplomacy.AtWar(0, 2) && !restored.Politics.Diplomacy.AtWar(0, 2) &&
                               originalRunner.CurrentChecksum == restoredRunner.CurrentChecksum;

        bool passed = publicVotePassed && authorizationGranted && restoredAuthorization && consumedOnce && secondWarDenied;
        Console.WriteLine($"M-T7 Concord mandate snapshot replay: {(passed ? "PASS" : "FAIL")} seed={mandateSeed} " +
                          $"publicResults={results.Length} authorizationGranted={authorizationGranted} " +
                          $"restoredAuthorization={restoredAuthorization} consumedOnce={consumedOnce} " +
                          $"secondWarDenied={secondWarDenied} checksum={restoredRunner.CurrentChecksum:x16}");
        return passed;
    }

    private static void GrantEverySeat(MatchModel match, SimRunner runner, params string[] projects)
    {
        for (int civ = 0; civ < 4; civ++) Grant(match, runner, civ, projects);
    }

    private static void Grant(MatchModel match, SimRunner runner, int civ, params string[] projects)
    {
        foreach (string project in projects)
        {
            int projectIndex = match.Research.Catalog.IndexOf(project);
            if (projectIndex < 0) throw new InvalidDataException($"Content pack is missing {project}.");
            Submit(runner, civ, CommandKind.CompleteProject, projectIndex);
            if (!match.Research.IsDone(civ, projectIndex))
                throw new InvalidOperationException($"Diagnostic project grant did not complete {project} for civ {civ}.");
        }
    }

    private static void GrantAndChooseCharter(MatchModel match, SimRunner runner, int civ, WorldCharter charter)
    {
        int projectIndex = match.Research.Catalog.IndexOf("GOV-17");
        if (projectIndex < 0) throw new InvalidDataException("Content pack is missing GOV-17.");
        runner.Submit(new Command(runner.Tick, checked((byte)civ), CommandKind.CompleteProject, projectIndex, 0, 0));
        runner.Submit(PlayerCommands.ChooseWorldCharter(runner.Tick, civ, charter));
        runner.Advance(1);
        if (!match.Research.IsDone(civ, projectIndex) || match.Politics.CharterOf(civ) != charter)
            throw new InvalidOperationException($"Diagnostic could not assign {charter} to civ {civ} at GOV-17 completion.");
    }

    private static int SettlementOf(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

    private static void Submit(SimRunner runner, int civ, CommandKind kind, int a = 0, int b = 0)
    {
        runner.Submit(new Command(runner.Tick, checked((byte)civ), kind, a, b, 0));
        runner.Advance(1);
    }

    private static void AdvanceToNextSeason(SimRunner runner)
    {
        long remainder = runner.Tick % ResearchSystem.SeasonTicks;
        runner.Advance(remainder == 0 ? ResearchSystem.SeasonTicks : ResearchSystem.SeasonTicks - remainder);
    }

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"Missing value after {args[i - 1]}.");
        return args[i];
    }
}
