using System;
using System.Globalization;
using System.IO;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>Checks the live trade consequences of a passed World Assembly embargo.</summary>
internal static class ModernAssemblyCompactConsequenceCommand
{
    private const ulong DefaultSeed = 20261211;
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
                default: throw new ArgumentException($"Unknown modern-assembly-compact-consequence option '{args[i]}'.");
            }
        }
        if (packPath is null) throw new ArgumentException("modern-assembly-compact-consequence needs --pack FILE.");

        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        GeneratedWorld world = WorldGenerator.Generate(seed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(seed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);

        GrantEverySeat(match, runner, "KEY-8", "DIP-12");
        for (int civ = 0; civ < 4; civ++)
            if (civ != 1) match.Politics.ForceContact(1, civ);
        match.Politics.Diplomacy.Set(0, 1, 10);
        match.Politics.Diplomacy.Set(2, 1, -30);
        match.Politics.Diplomacy.Set(3, 1, 0);

        Compact compact = match.Politics.FixtureAddCompact(0, 1, TradeGood.Salt);
        int relationBefore = match.Politics.Diplomacy.Relations(0, 1);
        int embargoRelations = match.Research.Catalog.Constant("EmbargoRelations").FloorToInt();
        runner.Submit(new Command(runner.Tick, 0, CommandKind.ProposeAssemblyVote, 1, (int)TradeGood.Salt, 0));
        runner.Advance(1);
        int elapsedSeasons = 0;
        while (match.Politics.PendingAssemblyMotion is not null && elapsedSeasons++ < 8)
            AdvanceToNextSeason(runner);

        PoliticsEvent[] results = match.Politics.Events
            .Where(e => e.Kind == PoliticsEventKind.AssemblyVoteResolved && e.Other == 1).ToArray();
        int yesWeight = results.Length == 0 ? 0 : results[0].B & 0x3ff;
        int noWeight = results.Length == 0 ? 0 : (results[0].B >> 10) & 0x3ff;
        bool assemblyPassed = match.Politics.PendingAssemblyMotion is null && results.Length == 4 &&
                              results.Select(e => e.Civ).Distinct().OrderBy(civ => civ).SequenceEqual(new byte[] { 0, 1, 2, 3 }) &&
                              yesWeight > noWeight && match.Politics.Embargoes(0, 1, TradeGood.Salt);
        bool compactEnded = !compact.Active && compact.EndReason == CompactEndReason.Embargo;
        int relationAfter = match.Politics.Diplomacy.Relations(0, 1);
        bool relationCostApplied = relationAfter == relationBefore + embargoRelations;
        PoliticsEvent[] endEvents = match.Politics.Events.Where(e => e.Kind == PoliticsEventKind.CompactEnded &&
            e.A == compact.Id && e.B == (int)CompactEndReason.Embargo).ToArray();
        bool bothPartiesSawEnd = endEvents.Any(e => e.Civ == 0 && e.Other == 1) &&
                                 endEvents.Any(e => e.Civ == 1 && e.Other == 0);

        bool passed = assemblyPassed && compactEnded && relationCostApplied && bothPartiesSawEnd;
        Console.WriteLine($"M-T7 assembly embargo Compact consequence: {(passed ? "PASS" : "FAIL")} seed={seed} " +
                          $"meetingSeason={match.Politics.Season} yesWeight={yesWeight} noWeight={noWeight} " +
                          $"publicResults={results.Length} embargo={match.Politics.Embargoes(0, 1, TradeGood.Salt)} " +
                          $"compactActive={compact.Active} compactEndReason={compact.EndReason} endObservers={endEvents.Length} " +
                          $"relations={relationBefore}->{relationAfter} expectedDelta={embargoRelations}");
        return passed ? 0 : 1;
    }

    private static void GrantEverySeat(MatchModel match, SimRunner runner, params string[] projects)
    {
        for (int civ = 0; civ < 4; civ++)
            foreach (string project in projects)
            {
                int index = match.Research.Catalog.IndexOf(project);
                if (index < 0) throw new InvalidDataException($"Content pack is missing {project}.");
                runner.Submit(new Command(runner.Tick, checked((byte)civ), CommandKind.CompleteProject, index, 0, 0));
                runner.Advance(1);
                if (!match.Research.IsDone(civ, index))
                    throw new InvalidOperationException($"Diagnostic project grant did not complete {project} for civ {civ}.");
            }
    }

    private static void AdvanceToNextSeason(SimRunner runner)
    {
        long remainder = runner.Tick % ResearchSystem.SeasonTicks;
        runner.Advance(remainder == 0 ? ResearchSystem.SeasonTicks : ResearchSystem.SeasonTicks - remainder);
    }

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"{args[i - 1]} needs a value.");
        return args[i];
    }
}
