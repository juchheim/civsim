using System;
using System.Globalization;
using System.IO;
using System.Text;
using CivSim.Sim.Ai;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>
/// Plays a bounded Modern-mode match and reports the live economy and electronics state once a year.
/// <c>--grant-e8</c> is a diagnostic convenience: each civilization receives its regular E8 rows after its own KEY-8,
/// while KEY-9 remains a live research goal. It does not change the content pack or world generation.
/// </summary>
internal static class ModernMatchCommand
{
    private const int TicksPerSeason = 150;
    private const int TicksPerMinute = 600;
    private static readonly EconomyArchetype[] Archetypes =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    private const string Header = "seed,civ,tick,season,era,key8,key9,e8ProjectsDone,insightPerYear,settlements,population," +
        "researcherHeads,labs,computingCenters,computingCenterStaffed,gridCoverage,crudeLitres,fuelLitres,e8Granted";
    private const string LedgerHeader = "seed,civ,tick,season,loadDemand,sourceDemand,availableCapacity,hydroOutput,reactorOutput,fossilOutput," +
        "deliveredPower,lineLoss,fuelUsed,conservationError,coverage,connectedSettlements,connectedLines,cutLines";

    public static int Run(string[] args) => Run(args, ledgerOnly: false);

    public static int RunLedger(string[] args) => Run(args, ledgerOnly: true);

    private static int Run(string[] args, bool ledgerOnly)
    {
        string? packPath = null, csvPath = null;
        ulong firstSeed = 20261204;
        int seeds = 1, minutes = 220;
        bool grantE8 = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = Next(args, ref i); break;
                case "--seed": firstSeed = ulong.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seeds": seeds = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--minutes": minutes = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--grant-e8": grantE8 = true; break;
                case "--csv": csvPath = Next(args, ref i); break;
                default: throw new ArgumentException($"Unknown modern-match option '{args[i]}'.");
            }
        }
        if (packPath is null) throw new ArgumentException("modern-match needs --pack FILE.");
        if (seeds < 1) throw new ArgumentOutOfRangeException(nameof(seeds), "The seed count must be positive.");
        if (minutes < 1) throw new ArgumentOutOfRangeException(nameof(minutes), "The match horizon must be positive.");
        _ = checked(firstSeed + (ulong)(seeds - 1));

        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        var report = new StringBuilder(ledgerOnly ? LedgerHeader : Header).Append('\n');
        for (int i = 0; i < seeds; i++)
            Play(firstSeed + (ulong)i, pack, minutes, grantE8, ledgerOnly, report);
        if (csvPath is null) Console.Write(report);
        else File.WriteAllText(csvPath, report.ToString());
        return 0;
    }

    private static void Play(ulong seed, ContentPack pack, int minutes, bool grantE8, bool ledgerOnly, StringBuilder report)
    {
        GeneratedWorld world = WorldGenerator.Generate(seed);
        var controls = new[]
        {
            CivControl.Council,
            CivControl.Ai(Difficulty.Warlord, Archetypes[1]),
            CivControl.Ai(Difficulty.Warlord, Archetypes[2]),
            CivControl.Ai(Difficulty.Warlord, Archetypes[3]),
        };
        MatchModel match = MatchModel.Create(seed, pack, world, Archetypes, controls, playerCouncil: true, rules: ChapterRules.Modern);
        ResearchSystem research = match.Research;
        research.DiagnosticDraftProjectGrantsEnabled = grantE8;
        int key8 = research.Catalog.IndexOf("KEY-8");
        int key9 = research.Catalog.IndexOf("KEY-9");
        if (key8 < 0 || key9 < 0) throw new InvalidDataException("The content pack must contain KEY-8 and KEY-9.");

        var runner = new SimRunner(match);
        var granted = new bool[research.CivCount];
        long horizon = checked((long)minutes * TicksPerMinute);
        while (runner.Tick < horizon)
        {
            if (grantE8)
            {
                for (int civ = 0; civ < research.CivCount; civ++)
                {
                    if (granted[civ] || !research.IsDone(civ, key8)) continue;
                    granted[civ] = true;
                    foreach (ProjectDef project in research.Catalog.Projects)
                        if (project.Era == 8 && project.Index != key9)
                            runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject, project.Index, 0, 0));
                }
            }

            long step = Math.Min(TicksPerSeason, horizon - runner.Tick);
            runner.Advance(step);
            if (runner.Tick % (TicksPerSeason * 4) == 0 || runner.Tick == horizon)
                Capture(seed, runner.Tick, match, key8, key9, granted, ledgerOnly, report);

            MatchEnd end = match.EndOfMatch(humanSeat: 0);
            if (end.IsOver(runner.Tick)) break;
        }
    }

    private static void Capture(ulong seed, long tick, MatchModel match, int key8, int key9, bool[] granted, bool ledgerOnly, StringBuilder report)
    {
        LivingEconomyModel economy = match.Economy;
        ResearchSystem research = match.Research;
        int season = checked((int)(tick / TicksPerSeason));
        for (int civ = 0; civ < research.CivCount; civ++)
        {
            if (ledgerOnly)
            {
                ModernPowerLedgerSnapshot ledger = economy.ModernPowerLedgerFor(civ);
                report.Append(seed.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(civ.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(tick.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(season.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(Display(ledger.LoadDemand)).Append(',')
                    .Append(Display(ledger.SourceDemand)).Append(',')
                    .Append(Display(ledger.AvailableCapacity)).Append(',')
                    .Append(Display(ledger.HydroOutput)).Append(',')
                    .Append(Display(ledger.ReactorOutput)).Append(',')
                    .Append(Display(ledger.FossilOutput)).Append(',')
                    .Append(Display(ledger.DeliveredPower)).Append(',')
                    .Append(Display(ledger.LineLoss)).Append(',')
                    .Append(Display(ledger.FuelUsed)).Append(',')
                    .Append(Display(ledger.ConservationError)).Append(',')
                    .Append(ledger.Coverage.ToDoubleForDisplay().ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.ConnectedSettlements.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.ConnectedLines.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.CutLines.ToString(CultureInfo.InvariantCulture)).Append('\n');
                continue;
            }
            int settlements = 0, population = 0, labs = 0, computingCenters = 0;
            Fix64 weightedGrid = Fix64.Zero, crude = Fix64.Zero, fuel = Fix64.Zero;
            for (int i = 0; i < economy.SettlementCount; i++)
            {
                SettlementView settlement = economy.Settlement(i);
                if (settlement.Civilization != civ) continue;
                settlements++;
                population += settlement.Population;
                labs += economy.FixtureIronStructureCount(i, "research_laboratory");
                computingCenters += economy.FixtureIronStructureCount(i, "computing_center");
                (Fix64 coverage, _) = economy.ModernGridAt(i);
                weightedGrid += Fix64.FromInt(settlement.Population) * coverage;
                crude += economy.CrudeOilLitres(i);
                fuel += economy.RefinedFuelLitres(i);
            }
            Fix64 gridCoverage = population > 0 ? weightedGrid / Fix64.FromInt(population) : Fix64.Zero;
            report.Append(seed.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(civ.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(tick.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(season.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(research.Era(civ).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(research.IsDone(civ, key8) ? "true" : "false").Append(',')
                .Append(research.IsDone(civ, key9) ? "true" : "false").Append(',')
                .Append(research.DoneInEra(civ, 8).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(research.InsightPerYear(civ).ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(settlements.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(population.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(economy.ResearcherHeads(civ).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(labs.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(computingCenters.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(economy.ModernComputingCenterStaffed(civ) ? "true" : "false").Append(',')
                .Append(gridCoverage.ToDoubleForDisplay().ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                .Append(crude.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(fuel.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(granted[civ] ? "true" : "false").Append('\n');
        }
    }

    private static string Display(Fix64 value) => value.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture);

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"{args[i - 1]} needs a value.");
        return args[i];
    }
}
