using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
    private static readonly string[] ModernBuildKinds =
        { "power_station", "grid_line", "hydroelectric_dam", "oil_well", "refinery", "research_laboratory", "computing_center", "reactor", "highway", "airfield", "broadcast_studio", "enrichment_works", "radar_station" };

    private const string Header = "seed,civ,tick,season,era,key8,key9,e8ProjectsDone,insightPerYear,settlements,population," +
        "towns80Plus,smelterTowns,smelters,seasonsSinceKey8,researcherHeads,researcherPosts,staffedResearcherPosts,labs,computingCenters,computingCenterStaffed,operatorHeads,factories,poweredFactories,transistorProducer,activeModernBuilds," +
        "oilWells,refineries,powerStations,hydroDams,reactors,gridLines,oilReach,gridCoverage,crudeLitres,fuelLitres,crudePumpedThisSeason,fuelRefinedThisSeason,motorFuelUsedThisSeason," +
        "siliconStock,transistorStock,siliconGrownThisSeason,transistorsMadeThisSeason,glassStock,steelStock,blockStock,shareReach," +
        "modernMaterialTransfers,modernMaterialStores,modernMaterialRoutes,e8Granted";
    private const string LedgerHeader = "seed,civ,tick,season,loadDemand,sourceDemand,availableCapacity,hydroOutput,reactorOutput,fossilOutput," +
        "deliveredPower,lineLoss,fuelUsed,conservationError,coverage,connectedSettlements,connectedLines,cutLines";

    public static int Run(string[] args) => Run(args, ledgerOnly: false);

    public static int RunLedger(string[] args) => Run(args, ledgerOnly: true);

    private static int Run(string[] args, bool ledgerOnly)
    {
        string? packPath = null, csvPath = null;
        ulong firstSeed = 20261204;
        int seeds = 1, minutes = 220;
        bool grantE8 = false, seasonSamples = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = Next(args, ref i); break;
                case "--seed": firstSeed = ulong.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seeds": seeds = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--minutes": minutes = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--grant-e8": grantE8 = true; break;
                case "--season-samples": seasonSamples = true; break;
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
            Play(firstSeed + (ulong)i, pack, minutes, grantE8, ledgerOnly, seasonSamples, report);
        if (csvPath is null) Console.Write(report);
        else File.WriteAllText(csvPath, report.ToString());
        return 0;
    }

    private static void Play(ulong seed, ContentPack pack, int minutes, bool grantE8, bool ledgerOnly, bool seasonSamples, StringBuilder report)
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
        var key8Season = new int[research.CivCount];
        Array.Fill(key8Season, -1);
        long horizon = checked((long)minutes * TicksPerMinute);
        while (runner.Tick < horizon)
        {
            for (int civ = 0; civ < research.CivCount; civ++)
            {
                if (key8Season[civ] < 0 && research.IsDone(civ, key8))
                    key8Season[civ] = checked((int)(runner.Tick / TicksPerSeason));
                if (!grantE8 || granted[civ] || key8Season[civ] < 0) continue;
                granted[civ] = true;
                foreach (ProjectDef project in research.Catalog.Projects)
                    if (project.Era == 8 && project.Index != key9)
                        runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject, project.Index, 0, 0));
            }

            long step = Math.Min(TicksPerSeason, horizon - runner.Tick);
            runner.Advance(step);
            if ((seasonSamples && runner.Tick % TicksPerSeason == 0) || runner.Tick % (TicksPerSeason * 4) == 0 || runner.Tick == horizon)
                Capture(seed, runner.Tick, match, key8, key9, granted, key8Season, ledgerOnly, report);

            MatchEnd end = match.EndOfMatch(humanSeat: 0);
            if (end.IsOver(runner.Tick)) break;
        }
    }

    private static void Capture(ulong seed, long tick, MatchModel match, int key8, int key9, bool[] granted, int[] key8Season, bool ledgerOnly, StringBuilder report)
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
            int settlements = 0, population = 0, towns80Plus = 0, smelterTowns = 0, smelters = 0, labs = 0, computingCenters = 0;
            int oilWells = 0, refineries = 0, powerStations = 0, hydroDams = 0, reactors = 0, gridLines = 0;
            int operatorHeads = 0, factories = 0, poweredFactories = 0;
            Fix64 weightedGrid = Fix64.Zero, crude = Fix64.Zero, fuel = Fix64.Zero, silicon = Fix64.Zero, transistors = Fix64.Zero;
            Fix64 glass = Fix64.Zero, steel = Fix64.Zero, blocks = Fix64.Zero;
            var activeModernBuilds = new List<string>();
            var modernMaterialStores = new List<string>();
            for (int i = 0; i < economy.SettlementCount; i++)
            {
                SettlementView settlement = economy.Settlement(i);
                if (settlement.Civilization != civ) continue;
                settlements++;
                population += settlement.Population;
                if (settlement.Population >= 80) towns80Plus++;
                int localSmelters = economy.FixtureSettlementSmelterCount(i);
                smelters += localSmelters;
                if (localSmelters > 0) smelterTowns++;
                labs += economy.FixtureIronStructureCount(i, "research_laboratory");
                computingCenters += economy.FixtureIronStructureCount(i, "computing_center");
                oilWells += economy.FixtureIronStructureCount(i, "oil_well");
                refineries += economy.FixtureIronStructureCount(i, "refinery");
                powerStations += economy.FixtureIronStructureCount(i, "power_station");
                hydroDams += economy.FixtureIronStructureCount(i, "hydroelectric_dam");
                reactors += economy.FixtureIronStructureCount(i, "reactor");
                gridLines += economy.FixtureIronStructureCount(i, "grid_line");
                operatorHeads += economy.FixtureRoleCount(i, "operator");
                factories += economy.FixtureIronStructureCount(i, "factory");
                if (economy.FixtureFactoryCoverage(i) > Fix64.Zero) poweredFactories++;
                (Fix64 coverage, _) = economy.ModernGridAt(i);
                weightedGrid += Fix64.FromInt(settlement.Population) * coverage;
                crude += economy.CrudeOilLitres(i);
                fuel += economy.RefinedFuelLitres(i);
                silicon += economy.FiefStockPublic(i, "G-SILICON");
                transistors += economy.FiefStockPublic(i, "G-TRANSISTOR");
                glass += economy.FiefStockPublic(i, "G-GLASS");
                steel += economy.FiefStockPublic(i, "G-STEEL");
                blocks += economy.FiefStockPublic(i, "G-BLOCK");
                Fix64 localGlass = economy.FiefStockPublic(i, "G-GLASS");
                Fix64 localSteel = economy.FiefStockPublic(i, "G-STEEL");
                Fix64 localCopper = economy.FiefStockPublic(i, "G-COPPER");
                Fix64 localCement = economy.FiefStockPublic(i, "G-CEMENT");
                Fix64 localAlloy = economy.FiefStockPublic(i, "G-ALLOY");
                Fix64 localTransistor = economy.FiefStockPublic(i, "G-TRANSISTOR");
                if (localGlass > Fix64.Zero || localSteel > Fix64.Zero || localCopper > Fix64.Zero || localCement > Fix64.Zero ||
                    localAlloy > Fix64.Zero || localTransistor > Fix64.Zero)
                    modernMaterialStores.Add($"{settlement.Id}:g{Display(localGlass)}:s{Display(localSteel)}:c{Display(localCopper)}:m{Display(localCement)}:a{Display(localAlloy)}:t{Display(localTransistor)}");
                (int buildKind, int buildPermille) = economy.IronBuildAt(i);
                if (buildKind >= 0)
                {
                    string buildId = LivingEconomyModel.IronWorkId(buildKind);
                    if (Array.IndexOf(ModernBuildKinds, buildId) >= 0)
                    {
                        string shortages = economy.IronBuildShortages(i).Replace(',', ';');
                        activeModernBuilds.Add($"{settlement.Id}:{buildId}:{buildPermille}:{shortages}");
                    }
                }
            }
            Fix64 gridCoverage = population > 0 ? weightedGrid / Fix64.FromInt(population) : Fix64.Zero;
            int researcherHeads = economy.ResearcherHeads(civ);
            int researcherPosts = labs + computingCenters;
            ModernEconomyFlowSnapshot flow = economy.ModernEconomyFlowFor(civ);
            string oilReach = economy.ModernOilReachFor(civ);
            var modernMaterialTransfers = new List<string>();
            foreach (SettlementSupplyTransfer transfer in economy.SupplyTransfers)
            {
                SettlementView destination = economy.Settlement(transfer.ToSettlement);
                if (destination.Civilization != civ || transfer.GoodId is not ("G-BLOCK" or "G-ASHLAR" or "G-GLASS" or "G-COPPER" or "G-STEEL" or "G-CEMENT" or "G-ALLOY" or "G-TRANSISTOR")) continue;
                modernMaterialTransfers.Add($"{transfer.FromSettlement}>{transfer.ToSettlement}:{transfer.GoodId}:{Display(transfer.Quantity)}");
            }
            int shareReach = economy.SettlementCount > 0 ? economy.FixtureSharing(civ, 0, 0).Reach : -1;
            string materialRoutes = string.Join("|", new[] { "G-BLOCK", "G-ASHLAR", "G-GLASS", "G-COPPER", "G-STEEL", "G-CEMENT", "G-ALLOY", "G-TRANSISTOR" }
                .Select(good => economy.ModernBuildMaterialRouteFor(civ, good)));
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
                .Append(towns80Plus.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(smelterTowns.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(smelters.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(key8Season[civ] < 0 ? "-1" : (season - key8Season[civ]).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(researcherHeads.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(researcherPosts.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Math.Min(researcherPosts, researcherHeads).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(labs.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(computingCenters.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(economy.ModernComputingCenterStaffed(civ) ? "true" : "false").Append(',')
                .Append(operatorHeads.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(factories.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(poweredFactories.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(economy.ModernTransistorProducerFor(civ).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append('"').Append(string.Join("|", activeModernBuilds).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(oilWells.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(refineries.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(powerStations.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(hydroDams.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(reactors.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(gridLines.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append('"').Append(oilReach.Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(gridCoverage.ToDoubleForDisplay().ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                .Append(crude.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(fuel.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(flow.CrudePumped)).Append(',')
                .Append(Display(flow.FuelRefined)).Append(',')
                .Append(Display(flow.MotorFuelUsed)).Append(',')
                .Append(silicon.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(transistors.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(flow.SiliconGrown)).Append(',')
                .Append(Display(flow.TransistorsMade)).Append(',')
                .Append(Display(glass)).Append(',')
                .Append(Display(steel)).Append(',')
                .Append(Display(blocks)).Append(',')
                .Append(shareReach.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append('"').Append(string.Join("|", modernMaterialTransfers).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(string.Join("|", modernMaterialStores).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(materialRoutes.Replace("\"", "\"\"")).Append('"').Append(',')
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
