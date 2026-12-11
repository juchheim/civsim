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

/// <summary>Seeded M-T11 diagnostic for a pending strike snapshot and same-season AI retaliation.</summary>
internal static class ModernNuclearRetaliationReplayCommand
{
    private const ulong DefaultSeed = 20261720;
    private const int Attacker = 0;
    private const int Defender = 1;
    private static readonly EconomyArchetype[] Archetypes =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    private readonly record struct StrikeEvent(long Tick, byte Civ, PoliticsEventKind Kind, int Other,
        int Target, int Value, int Tile, int OriginTile);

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
                default: throw new ArgumentException($"Unknown modern-nuclear-retaliation-replay option '{args[i]}'.");
            }
        }
        if (packPath is null) throw new ArgumentException("modern-nuclear-retaliation-replay requires --pack FILE.");

        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        GeneratedWorld world = WorldGenerator.Generate(seed);
        MatchModel match = NewMatch(seed, pack, world);
        var runner = new SimRunner(match);
        AdvanceToTickModulo(runner, 147);
        if (!match.Research.IsAiControlled(Defender))
            throw new InvalidOperationException("The defender seat is not AI-controlled; automatic retaliation cannot be measured.");

        int attackerWorks = SettlementOf(match, Attacker);
        int defenderWorks = SettlementOf(match, Defender);
        match.Economy.FixtureAddPeople(attackerWorks, 100, age: 30);
        match.Economy.FixtureAddPeople(defenderWorks, 100, age: 30);
        match.Politics.ForceContact(Attacker, Defender);
        match.Politics.FixtureReveal(Attacker, match.Economy.SettlementLite(defenderWorks).SiteTile);
        match.Politics.FixtureReveal(Defender, match.Economy.SettlementLite(attackerWorks).SiteTile);

        for (int civ = 0; civ < 2; civ++)
        {
            int works = civ == Attacker ? attackerWorks : defenderWorks;
            match.Economy.FixtureSetIronWork(works, "enrichment_works", 1);
            foreach (int settlement in Enumerable.Range(0, match.Economy.SettlementCount)
                         .Where(id => match.Economy.SettlementLite(id).Civilization == civ))
                match.Economy.FixtureStock(settlement, "G-WARHEAD", -match.Economy.FixtureGoodStock(settlement, "G-WARHEAD"));
            match.Economy.FixtureStock(works, "G-WARHEAD", Fix64.One - match.Economy.FixtureGoodStock(works, "G-WARHEAD"));
            match.Economy.FixtureStock(works, "G-ALLOY", Fix64.FromInt(20));
            match.Economy.FixtureStock(works, "G-FUEL", Fix64.FromInt(20));
        }

        QueueNuclearPath(match, runner, Attacker);
        QueueNuclearPath(match, runner, Defender);
        if (!match.Politics.OrderWar(Attacker, Defender))
            throw new InvalidOperationException("The fixture's bilateral war order was refused.");
        runner.Advance(1);
        long launchTick = runner.Tick - 1;
        if (!match.Politics.OrderModernStrikeFromAi(Attacker, defenderWorks, (int)NuclearDelivery.Rocket, attackerWorks))
            throw new InvalidOperationException("The fixture's initial legal rocket strike was refused.");
        runner.Advance(1); // Politics queues the AI's retaliation; resolution remains at the next season boundary.
        if (!match.Politics.Diplomacy.AtWar(Attacker, Defender))
            throw new InvalidOperationException("The fixture's bilateral war ended before the strike snapshot.");
        if (match.Economy.SeasonsCompleted != 0 || runner.Tick % ResearchSystem.SeasonTicks != 149)
            throw new InvalidOperationException("Fixture did not stop after strike acceptance and before season-end resolution.");

        StrikeEvent[] launchesBeforeSnapshot = CanonicalStrikeEvents(match, NuclearEvents(match.Politics.Events))
            .Where(e => e.Kind == PoliticsEventKind.NuclearStrikeLaunched &&
                e.Tick / ResearchSystem.SeasonTicks == launchTick / ResearchSystem.SeasonTicks)
            .OrderBy(e => e.Civ).ThenBy(e => e.Other).ToArray();
        bool incomingAndRetaliationQueued = launchesBeforeSnapshot.Length == 2 &&
            launchesBeforeSnapshot.Any(e => e.Civ == Attacker && e.Other == Defender) &&
            launchesBeforeSnapshot.Any(e => e.Civ == Defender && e.Other == Attacker);
        if (!incomingAndRetaliationQueued)
        {
            Console.WriteLine($"setup state: war={match.Politics.Diplomacy.AtWar(Attacker, Defender)} " +
                $"attackerWar16={match.Research.IsDone(Attacker, match.Research.Catalog.IndexOf("WAR-16"))} " +
                $"attackerInq17={match.Research.IsDone(Attacker, match.Research.Catalog.IndexOf("INQ-17"))} " +
                $"defenderWar16={match.Research.IsDone(Defender, match.Research.Catalog.IndexOf("WAR-16"))} " +
                $"defenderInq17={match.Research.IsDone(Defender, match.Research.Catalog.IndexOf("INQ-17"))} " +
                $"works={match.Economy.ModernEnrichmentWorksSettlement(Attacker)}/{match.Economy.ModernEnrichmentWorksSettlement(Defender)} " +
                $"rocketReady={match.Economy.ModernNuclearRocketReadySettlement(Attacker)}/{match.Economy.ModernNuclearRocketReadySettlement(Defender)} " +
                $"materials={match.Economy.FixtureGoodStock(attackerWorks, "G-ALLOY")},{match.Economy.FixtureGoodStock(attackerWorks, "G-FUEL")},{match.Economy.FixtureGoodStock(attackerWorks, "G-WARHEAD")};" +
                $"{match.Economy.FixtureGoodStock(defenderWorks, "G-ALLOY")},{match.Economy.FixtureGoodStock(defenderWorks, "G-FUEL")},{match.Economy.FixtureGoodStock(defenderWorks, "G-WARHEAD")} " +
                $"warheads={match.Politics.NuclearWarheadCount(Attacker)}/{match.Politics.NuclearWarheadCount(Defender)} " +
                $"refusals={string.Join(';', match.Politics.Events.Where(e => e.Kind == PoliticsEventKind.OrderRefused).Select(e => $"c{e.Civ}:{e.Other}:{e.A}:{e.B}"))}");
        }
        ulong beforeSnapshotChecksum = runner.CurrentChecksum;

        using var snapshot = new MemoryStream();
        using (var writer = new BinaryWriter(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            match.WriteSnapshot(writer);
            writer.Flush();
        }

        MatchModel restored = NewMatch(seed, pack, world);
        snapshot.Position = 0;
        using (var reader = new BinaryReader(snapshot, System.Text.Encoding.UTF8, leaveOpen: true))
            restored.ReadSnapshot(reader);
        var restoredRunner = new SimRunner(restored, startTick: runner.Tick);
        bool snapshotRoundTrip = beforeSnapshotChecksum == restoredRunner.CurrentChecksum;

        match.Politics.ClearEvents();
        restored.Politics.ClearEvents();
        runner.Advance(1);
        restoredRunner.Advance(1);

        StrikeEvent[] originalResolved = CanonicalStrikeEvents(match, NuclearEvents(match.Politics.Events))
            .Where(e => e.Kind is PoliticsEventKind.NuclearStrikeResolved or PoliticsEventKind.NuclearStrikeIntercepted)
            .OrderBy(e => e.Civ).ThenBy(e => e.Other).ThenBy(e => e.Target).ToArray();
        StrikeEvent[] restoredResolved = CanonicalStrikeEvents(restored, NuclearEvents(restored.Politics.Events))
            .Where(e => e.Kind is PoliticsEventKind.NuclearStrikeResolved or PoliticsEventKind.NuclearStrikeIntercepted)
            .OrderBy(e => e.Civ).ThenBy(e => e.Other).ThenBy(e => e.Target).ToArray();
        int originalDeaths = match.Economy.LastDeathEventCountByCause(EconomyDeathCause.NuclearStrike);
        int restoredDeaths = restored.Economy.LastDeathEventCountByCause(EconomyDeathCause.NuclearStrike);
        Fix64 originalAttackerWarheads = match.Politics.NuclearWarheadCount(Attacker);
        Fix64 originalDefenderWarheads = match.Politics.NuclearWarheadCount(Defender);
        Fix64 restoredAttackerWarheads = restored.Politics.NuclearWarheadCount(Attacker);
        Fix64 restoredDefenderWarheads = restored.Politics.NuclearWarheadCount(Defender);
        bool exactlyTwoResolved = originalResolved.Length == 2 &&
            originalResolved.Count(e => e.Civ == Attacker && e.Other == Defender && e.Kind == PoliticsEventKind.NuclearStrikeResolved) == 1 &&
            originalResolved.Count(e => e.Civ == Defender && e.Other == Attacker && e.Kind == PoliticsEventKind.NuclearStrikeResolved) == 1 &&
            originalResolved.All(e => e.Tick / ResearchSystem.SeasonTicks == launchTick / ResearchSystem.SeasonTicks);
        bool equivalentResults = originalResolved.SequenceEqual(restoredResolved) && originalDeaths == restoredDeaths &&
            originalAttackerWarheads == restoredAttackerWarheads && originalDefenderWarheads == restoredDefenderWarheads &&
            runner.CurrentChecksum == restoredRunner.CurrentChecksum;
        bool warheadsExpected = originalAttackerWarheads == Fix64.Zero && originalDefenderWarheads == Fix64.Zero;
        bool passed = incomingAndRetaliationQueued && snapshotRoundTrip && exactlyTwoResolved && equivalentResults && warheadsExpected;

        Console.WriteLine($"M-T11 nuclear retaliation snapshot replay: {(passed ? "PASS" : "FAIL")} seed={seed} " +
            $"launchTick={launchTick} resolveTick={runner.Tick - 1} aiDefender={match.Research.IsAiControlled(Defender)} " +
            $"queuedLaunches={launchesBeforeSnapshot.Length} resolvedStrikes={originalResolved.Length} " +
            $"strikeDeaths={originalDeaths}/{restoredDeaths} warheads=({originalAttackerWarheads},{originalDefenderWarheads})/" +
            $"({restoredAttackerWarheads},{restoredDefenderWarheads}) snapshotChecksumMatch={snapshotRoundTrip} " +
            $"outcomeChecksumMatch={runner.CurrentChecksum == restoredRunner.CurrentChecksum} " +
            $"eventsMatch={originalResolved.SequenceEqual(restoredResolved)} checksum={runner.CurrentChecksum:x16}");
        foreach (StrikeEvent e in launchesBeforeSnapshot)
            Console.WriteLine($"  queued launch tick={e.Tick} attacker=c{e.Civ} targetCiv=c{e.Other} targetSettlement={e.Target} delivery={(NuclearDelivery)e.Value}");
        foreach (StrikeEvent e in originalResolved.Where(e => e.Civ == Attacker))
            Console.WriteLine($"  resolved tick={e.Tick} attacker=c{e.Civ} targetCiv=c{e.Other} targetSettlement={e.Target} casualties={e.Value}");
        return passed ? 0 : 1;
    }

    private static MatchModel NewMatch(ulong seed, ContentPack pack, GeneratedWorld world)
    {
        CivControl[] controls = Archetypes.Select((archetype, civ) => civ == Attacker
            ? CivControl.Council : CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel match = MatchModel.Create(seed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        return match;
    }

    private static void QueueNuclearPath(MatchModel match, SimRunner runner, int civ)
    {
        foreach (string project in new[] { "KEY-8", "WAR-16", "DEF-14", "INQ-17" })
        {
            int index = match.Research.Catalog.IndexOf(project);
            if (index < 0) throw new InvalidDataException($"Content pack is missing {project}.");
            runner.Submit(new Command(runner.Tick, checked((byte)civ), CommandKind.CompleteProject, index, 0, 0));
        }
    }

    private static int SettlementOf(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

    private static void AdvanceToTickModulo(SimRunner runner, int targetModulo)
    {
        int current = (int)(runner.Tick % ResearchSystem.SeasonTicks);
        int delta = (targetModulo - current + ResearchSystem.SeasonTicks) % ResearchSystem.SeasonTicks;
        if (delta > 0) runner.Advance(delta);
    }

    private static System.Collections.Generic.IEnumerable<PoliticsEvent> NuclearEvents(
        System.Collections.Generic.IReadOnlyList<PoliticsEvent> events)
        => events.Where(e => e.Kind is PoliticsEventKind.NuclearStrikeLaunched or PoliticsEventKind.NuclearStrikeResolved or
            PoliticsEventKind.NuclearStrikeIntercepted);

    private static StrikeEvent[] CanonicalStrikeEvents(MatchModel match, System.Collections.Generic.IEnumerable<PoliticsEvent> events)
        => events.GroupBy(e => (e.Tick, e.Kind, e.A, e.B, e.Tile, e.OriginTile))
            .Select(group =>
            {
                PoliticsEvent e = group.First();
                int attacker = Enumerable.Range(0, match.Economy.SettlementCount)
                    .Select(id => match.Economy.SettlementLite(id))
                    .First(settlement => settlement.SiteTile == e.OriginTile).Civilization;
                return new StrikeEvent(e.Tick, checked((byte)attacker), e.Kind, e.Civ == attacker ? e.Other : e.Civ,
                    e.A, e.B, e.Tile, e.OriginTile);
            }).ToArray();

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"Missing value after {args[i - 1]}.");
        return args[i];
    }
}
