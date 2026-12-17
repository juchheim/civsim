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
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;
using CivSim.Sim.View;

namespace CivSim.Harness;

/// <summary>
/// Plays a bounded Modern-mode match and reports the live economy and electronics state once a year.
/// <c>--grant-e8</c> is a diagnostic convenience: each civilization receives its regular E8 rows after its own KEY-8,
/// while KEY-9 stays draft and hidden from ordinary research selection. This mode cannot measure KEY-9 pacing. It does not
/// change the content pack or world generation. A grant-E8 trace runs to its requested horizon after a declared match end,
/// so its live-economy windows are not censored by an early victory. <c>--continue-after-end</c> keeps ordinary research pacing
/// while extending a diagnostic trace past a declared match end. <c>--baseline-climate</c> preserves emission/stress accounting
/// while forcing drought/flood chances to their pre-KEY-8 rates for a same-seed mortality comparison.
/// <c>--stream-csv-per-seed</c> writes each completed seed's rows to the CSV immediately, leaving a valid partial file while later seeds run.
/// <c>--stream-csv-per-season</c> appends each captured seasonal batch immediately, leaving partial rows available during a long seed.
/// </summary>
internal static class ModernMatchCommand
{
    private const int TicksPerSeason = 150;
    private const int TicksPerMinute = 600;
    private static readonly EconomyArchetype[] Archetypes =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
    private static readonly string[] ModernBuildKinds =
        { "power_station", "grid_line", "hydroelectric_dam", "oil_well", "refinery", "research_laboratory", "computing_center", "reactor", "highway", "airfield", "broadcast_studio", "enrichment_works", "radar_station", "launch_site", "orbital_launch", "intelligence_service" };

    private const string Header = "seed,civ,tick,season,era,key8,key9,apexPreparationDone,apexPreparationTotal,e8ProjectsDone,insightPerYear,settlements,population," +
        "towns80Plus,smelterTowns,smelters,seasonsSinceKey8,researcherHeads,researcherPosts,staffedResearcherPosts,labs,computingCenters,computingCenterStaffed,computingCenterStaffing,operatorHeads,factories,poweredFactories,transistorProducer,transistorProducerDiagnostic,activeModernBuilds,computingCenterSites,researchLaboratorySites," +
        "oilWells,refineries,powerStations,hydroDams,reactors,gridLines,launchSites,orbitalLaunches,intelligenceServices,intelligenceServiceStaffed,intelligenceOddsFactor,way13EffectiveCost,oilReach,min13State,min13SeepSeen,min13SeenBlocked,min13Progress,gridCoverage,climateActive,climateStress,climateLedgerStress,climateAnnualEmissions,climateEmissionsAppliedAtBoundary,climateNuclearPulseThisSeason,droughtChancePermille,floodChancePermille,droughtRegionsThisYear,eligibleDroughtRegionsThisYear,expectedDroughtRegionsThisYear,floodedRiverSystemsThisYear,eligibleRiverSystemsThisYear,expectedFloodedRiverSystemsThisYear,charter,charterBenefitsVoided,collectiveSecurityPact,pactMembers,broadcastStudios,staffedBroadcastStudios,softClaimedSettlements,maxSoftClaimPressure,assemblyMotionKind,assemblyProposer,assemblyTarget,assemblyMeetingSeason,legacy,crudeLitres,fuelLitres,crudePumpedThisSeason,fuelRefinedThisSeason,stationFuelTransferredThisSeason,motorFuelUsedThisSeason," +
        "siliconStock,transistorStock,siliconGrownThisSeason,transistorsMadeThisSeason,glassStock,steelStock,blockStock,aluminiumStock,bauxiteStock,bauxiteSurveyDone,bauxiteAccessibleDeposits,bauxiteRivalHeldDeposits,bauxitePoweredFactorySites,bauxiteMinedThisSeason,aluminiumSmeltedThisSeason,alloyStock,alloyMadeThisSeason,shareReach," +
        "modernMaterialTransfers,foodTransferredThisSeason,foodTransfers,foodGov04,foodFod12,foodFod13,foodTrn13,researchAgr14,researchAgr15,researchLrn12,researchMec13,researchInq18,foodRedistributionState,foodRedistributionDiag,modernMaterialStores,modernMaterialRoutes,modernMaterialImports,glassInputSites,e8Granted," +
        "mt4ShadowStartSeason,mt4ShadowLastSeason,mt4ShadowCohortWomen,mt4ShadowFertileWomanSeasons,mt4ShadowLiveConceptions,mt4ShadowE7Conceptions,mt4ShadowLiveDeliveries,mt4ShadowE7Deliveries," +
        "populationWindowSeasons,births,fertileWomanYears,birthsPerFertileWomanYear,childPersonYears,adultPersonYears,elderPersonYears," +
        "childNaturalDeaths,adultNaturalDeaths,elderNaturalDeaths,childNaturalDeathsPerPersonYear,adultNaturalDeathsPerPersonYear,elderNaturalDeathsPerPersonYear," +
        "deathsEndemic,deathsEpidemic,deathsStarvation,deathsExposure,deathsInjury,deathsPredators,deathsViolence,deathsSenescence,deathsNuclearStrike,deathsNuclearFallout," +
        "foodCapTotal,housingCapTotal,groupCapTotal,effectivePopCapTotal,foodBoundSettlements,housingBoundSettlements,groupBoundSettlements," +
        "foodStoresTotal,foodStorageCapacityTotal,populationWeightedFoodSecurity,populationWeightedLateWinterSecurity,foodSecurityBelow100Settlements,foodSecurityBelow80Settlements," +
        "foodGatheredThisSeason,foodEatenThisSeason,foodSpoiledThisSeason,foodLostToCapThisSeason,foodNeedThisSeason,foodWorkThisSeason,farmWorkThisSeason,farmFoodThisSeason," +
        "gridAvailableCapacity,gridHydroOutput,gridReactorOutput,gridFossilOutput,gridCoalFuelUsed,gridRefinedFuelUsed,capitalCoalStock,otherCoalStock,capitalFuelStock,otherFuelStock," +
        "expectedHazardEndemic,expectedHazardEpidemic,expectedHazardStarvation,expectedHazardExposure,expectedHazardInjury,expectedHazardPredators,expectedHazardViolence,expectedHazardSenescence,expectedHazardNuclearFallout,expectedHazardAllCause," +
        "expectedAllCauseChildByCiv,expectedAllCauseAdultByCiv,expectedAllCauseElderByCiv," +
        "overCapSettlements,populationOverCap,populationCapOverruns,settlementFoodCapLedger,expectedHazardAgeBandCauses,transistorsMadeRaw";
    private const string LedgerHeader = "seed,civ,tick,season,loadDemand,sourceDemand,availableCapacity,hydroOutput,reactorOutput,fossilOutput," +
        "deliveredPower,lineLoss,fuelUsed,conservationError,coverage,connectedSettlements,connectedLines,cutLines," +
        "loadDemandRaw,sourceDemandRaw,availableCapacityRaw,hydroOutputRaw,reactorOutputRaw,fossilOutputRaw," +
        "deliveredPowerRaw,lineLossRaw,fuelUsedRaw,conservationErrorRaw,coverageRaw";

    public static int Run(string[] args) => Run(args, ledgerOnly: false);

    public static int RunLedger(string[] args) => Run(args, ledgerOnly: true);

    private static int Run(string[] args, bool ledgerOnly)
    {
        string? packPath = null, csvPath = null, metalDebugPath = null, researchTracePath = null;
        ulong firstSeed = 20261204;
        int seeds = 1, minutes = 220;
        int metalDebugSettlement = -1, metalDebugFrom = int.MinValue, metalDebugThrough = int.MaxValue;
        bool grantE8 = false, seasonSamples = false, continueAfterEnd = false, baselineClimate = false, mt4FertilityShadow = false;
        bool streamCsvPerSeed = false, streamCsvPerSeason = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = Next(args, ref i); break;
                case "--seed": firstSeed = ulong.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seeds": seeds = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--minutes": minutes = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--grant-e8": grantE8 = true; break;
                case "--continue-after-end": continueAfterEnd = true; break;
                case "--baseline-climate": baselineClimate = true; break;
                case "--season-samples": seasonSamples = true; break;
                case "--mt4-fertility-shadow": mt4FertilityShadow = true; break;
                case "--stream-csv-per-seed": streamCsvPerSeed = true; break;
                case "--stream-csv-per-season": streamCsvPerSeason = true; break;
                case "--csv": csvPath = Next(args, ref i); break;
                case "--research-trace-file": researchTracePath = Next(args, ref i); break;
                case "--metal-debug-file": metalDebugPath = Next(args, ref i); break;
                case "--metal-debug-settlement": metalDebugSettlement = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--metal-debug-from": metalDebugFrom = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--metal-debug-through": metalDebugThrough = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                default: throw new ArgumentException($"Unknown modern-match option '{args[i]}'.");
            }
        }
        if (packPath is null) throw new ArgumentException("modern-match needs --pack FILE.");
        if (seeds < 1) throw new ArgumentOutOfRangeException(nameof(seeds), "The seed count must be positive.");
        if (researchTracePath is not null && seeds != 1) throw new ArgumentException("Research slot traces require one seed per file.");
        if (minutes < 1) throw new ArgumentOutOfRangeException(nameof(minutes), "The match horizon must be positive.");
        if (streamCsvPerSeed && csvPath is null) throw new ArgumentException("--stream-csv-per-seed needs --csv FILE.");
        if (streamCsvPerSeason && csvPath is null) throw new ArgumentException("--stream-csv-per-season needs --csv FILE.");
        if (streamCsvPerSeason && streamCsvPerSeed)
            throw new ArgumentException("--stream-csv-per-season and --stream-csv-per-seed are mutually exclusive.");
        if (mt4FertilityShadow && (!seasonSamples || ledgerOnly))
            throw new ArgumentException("--mt4-fertility-shadow needs modern-match --season-samples.");
        _ = checked(firstSeed + (ulong)(seeds - 1));

        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        var report = new StringBuilder(ledgerOnly ? LedgerHeader : Header).Append('\n');
        int flushedCharacters = report.Length;
        if (streamCsvPerSeed || streamCsvPerSeason) File.WriteAllText(csvPath!, report.ToString());
        if (streamCsvPerSeason) report.Clear();
        for (int i = 0; i < seeds; i++)
        {
            Play(firstSeed + (ulong)i, pack, minutes, grantE8, continueAfterEnd, baselineClimate, ledgerOnly, seasonSamples, mt4FertilityShadow, report,
                metalDebugPath, metalDebugSettlement, metalDebugFrom, metalDebugThrough,
                researchTracePath,
                streamCsvPerSeason ? batch => File.AppendAllText(csvPath!, batch) : null);
            if (streamCsvPerSeed)
            {
                File.AppendAllText(csvPath!, report.ToString(flushedCharacters, report.Length - flushedCharacters));
                flushedCharacters = report.Length;
            }
        }
        if (csvPath is null) Console.Write(report);
        else if (!streamCsvPerSeed && !streamCsvPerSeason) File.WriteAllText(csvPath, report.ToString());
        return 0;
    }

    private static void Play(ulong seed, ContentPack pack, int minutes, bool grantE8, bool continueAfterEnd, bool baselineClimate, bool ledgerOnly, bool seasonSamples, bool mt4FertilityShadow, StringBuilder report,
        string? metalDebugPath, int metalDebugSettlement, int metalDebugFrom, int metalDebugThrough,
        string? researchTracePath,
        Action<string>? appendCsvBatch)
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
        match.Economy.ModernFoodRedistributionDiagnosticsEnabled = seasonSamples && !ledgerOnly;
        match.Economy.ModernE7FertilityShadowDiagnosticsEnabled = mt4FertilityShadow && seasonSamples && !ledgerOnly;
        match.Economy.DiagnosticClimateEventsAtBaseline = baselineClimate;
        StringBuilder? metalDebug = metalDebugPath is null ? null : new StringBuilder();
        if (metalDebug is not null)
        {
            match.Economy.MetalDebug = metalDebug;
            match.Economy.MetalDebugSettlementId = metalDebugSettlement;
            match.Economy.MetalDebugSeasonFrom = metalDebugFrom;
            match.Economy.MetalDebugSeasonThrough = metalDebugThrough;
        }
        ResearchSystem research = match.Research;
        research.DiagnosticDraftProjectGrantsEnabled = grantE8;
        var populationWindow = new ModernPopulationWindow(research.CivCount);
        int key8 = research.Catalog.IndexOf("KEY-8");
        int key9 = research.Catalog.IndexOf("KEY-9");
        if (key8 < 0 || key9 < 0) throw new InvalidDataException("The content pack must contain KEY-8 and KEY-9.");

        int min13 = research.Catalog.IndexOf("MIN-13"), lrn12 = research.Catalog.IndexOf("LRN-12");
        using StreamWriter? researchTrace = researchTracePath is null ? null : new StreamWriter(researchTracePath);
        researchTrace?.WriteLine("seed,season,civ,project,state,slot0,slot1,slot2,progressRaw,progressDeltaRaw");
        var priorProgress = new long[research.CivCount, 2];

        var runner = new SimRunner(match);
        var granted = new bool[research.CivCount];
        var key8Season = new int[research.CivCount];
        Array.Fill(key8Season, -1);
        int climateCountsYear = -1;
        int flushedCsvCharacters = report.Length;
        (int DroughtRegions, int EligibleDroughtRegions, Fix64 ExpectedDroughtRegions,
            int FloodedRiverSystems, int EligibleRiverSystems, Fix64 ExpectedFloodedRiverSystems) climateCounts = default;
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
            ModernPopulationWindow.SeasonStart? populationBefore =
                !ledgerOnly && runner.Tick % TicksPerSeason == 0 && step == TicksPerSeason
                    ? populationWindow.BeginSeason(match.Economy)
                    : null;
            runner.Advance(step);
            if (researchTrace is not null && runner.Tick % TicksPerSeason == 0)
            {
                for (int civ = 0; civ < research.CivCount; civ++)
                for (int j = 0; j < 2; j++)
                {
                    int project = j == 0 ? min13 : lrn12;
                    if (project < 0) continue;
                    long progress = research.Progress(civ, project).Raw;
                    string slots = string.Join(',', Enumerable.Range(0, CivResearch.SlotCount)
                        .Select(slot => research.Slot(civ, slot) is int p && p >= 0 ? research.Catalog.Projects[p].Id : "-"));
                    researchTrace.WriteLine(FormattableString.Invariant(
                        $"{seed},{runner.Tick / TicksPerSeason},{civ},{research.Catalog.Projects[project].Id},{research.State(civ, project)},\"{slots}\",{progress},{progress - priorProgress[civ, j]}"));
                    priorProgress[civ, j] = progress;
                }
            }
            if (!ledgerOnly && populationBefore is not null && runner.Tick % TicksPerSeason == 0)
                populationWindow.CompleteSeason(match.Economy, populationBefore);
            if ((seasonSamples && runner.Tick % TicksPerSeason == 0) || runner.Tick % (TicksPerSeason * 4) == 0 || runner.Tick == horizon)
            {
                int year = checked((int)(runner.Tick / TicksPerSeason / 4));
                if (!ledgerOnly && climateCountsYear != year)
                {
                    climateCounts = match.Economy.ModernClimateEventCountsForYear(year);
                    climateCountsYear = year;
                }
                Capture(seed, runner.Tick, match, key8, key9, granted, key8Season, ledgerOnly, populationWindow, climateCounts, report);
                if (appendCsvBatch is not null)
                {
                    appendCsvBatch(report.ToString(flushedCsvCharacters, report.Length - flushedCsvCharacters));
                    report.Clear();
                    flushedCsvCharacters = 0;
                }
                if (!ledgerOnly && runner.Tick % TicksPerSeason == 0) populationWindow.Reset();
            }

            MatchEnd end = match.EndOfMatch(humanSeat: 0);
            if (!grantE8 && !continueAfterEnd && end.IsOver(runner.Tick)) break;
        }
        if (researchTracePath is not null)
        {
            using var events = new StreamWriter(researchTracePath + ".events.csv");
            events.WriteLine("seed,tick,civ,kind,project,slot,source");
            foreach (ResearchEvent e in research.Events)
            {
                if (e.Project != min13 && e.Project != lrn12 ||
                    e.Kind is not (ResearchEventKind.SlotFilled or ResearchEventKind.CouncilPick or
                        ResearchEventKind.Completed or ResearchEventKind.Unlocked)) continue;
                events.WriteLine(FormattableString.Invariant(
                    $"{seed},{e.Tick},{e.Civ},{e.Kind},{research.Catalog.Projects[e.Project].Id},{e.A},{e.B}"));
            }
        }
        if (metalDebugPath is not null) File.WriteAllText(metalDebugPath, metalDebug!.ToString());
    }

    private static void Capture(ulong seed, long tick, MatchModel match, int key8, int key9, bool[] granted, int[] key8Season,
        bool ledgerOnly, ModernPopulationWindow populationWindow,
        (int DroughtRegions, int EligibleDroughtRegions, Fix64 ExpectedDroughtRegions,
            int FloodedRiverSystems, int EligibleRiverSystems, Fix64 ExpectedFloodedRiverSystems) climateCounts, StringBuilder report)
    {
        LivingEconomyModel economy = match.Economy;
        ResearchSystem research = match.Research;
        Fix64 expectedHazardEndemic = ExpectedHazard(economy, EconomyDeathCause.Endemic);
        Fix64 expectedHazardEpidemic = ExpectedHazard(economy, EconomyDeathCause.Epidemic);
        Fix64 expectedHazardStarvation = ExpectedHazard(economy, EconomyDeathCause.Starvation);
        Fix64 expectedHazardExposure = ExpectedHazard(economy, EconomyDeathCause.Exposure);
        Fix64 expectedHazardInjury = ExpectedHazard(economy, EconomyDeathCause.Injury);
        Fix64 expectedHazardPredators = ExpectedHazard(economy, EconomyDeathCause.Predators);
        Fix64 expectedHazardViolence = ExpectedHazard(economy, EconomyDeathCause.Violence);
        Fix64 expectedHazardSenescence = ExpectedHazard(economy, EconomyDeathCause.Senescence);
        Fix64 expectedHazardNuclearFallout = ExpectedHazard(economy, EconomyDeathCause.NuclearFallout);
        Fix64 expectedHazardAllCause = expectedHazardEndemic + expectedHazardEpidemic + expectedHazardStarvation +
            expectedHazardExposure + expectedHazardInjury + expectedHazardPredators + expectedHazardViolence +
            expectedHazardSenescence + expectedHazardNuclearFallout;
        int season = checked((int)(tick / TicksPerSeason));
        int way13 = research.Catalog.IndexOf("WAY-13");
        int foodGov04 = research.Catalog.IndexOf("GOV-04");
        int foodFod12 = research.Catalog.IndexOf("FOD-12");
        int foodFod13 = research.Catalog.IndexOf("FOD-13");
        int foodTrn13 = research.Catalog.IndexOf("TRN-13");
        int foodAgr14 = research.Catalog.IndexOf("AGR-14");
        int foodAgr15 = research.Catalog.IndexOf("AGR-15");
        int electronicsLrn12 = research.Catalog.IndexOf("LRN-12");
        int electronicsMec13 = research.Catalog.IndexOf("MEC-13");
        int electronicsInq18 = research.Catalog.IndexOf("INQ-18");
        int min13 = research.Catalog.IndexOf("MIN-13");
        int met16 = research.Catalog.IndexOf("MET-16");
        int oilSeepGate = research.Catalog.GateTargetIndex("Oil seep");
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
                    .Append(ledger.CutLines.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.LoadDemand.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.SourceDemand.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.AvailableCapacity.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.HydroOutput.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.ReactorOutput.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.FossilOutput.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.DeliveredPower.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.LineLoss.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.FuelUsed.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.ConservationError.Raw.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ledger.Coverage.Raw.ToString(CultureInfo.InvariantCulture)).Append('\n');
                continue;
            }
            int settlements = 0, population = 0, towns80Plus = 0, smelterTowns = 0, smelters = 0, labs = 0, computingCenters = 0;
            int softClaimedSettlements = 0, maxSoftClaimPressure = 0;
            int oilWells = 0, refineries = 0, powerStations = 0, hydroDams = 0, reactors = 0, gridLines = 0;
            int launchSites = 0, orbitalLaunches = 0, intelligenceServices = 0;
            int operatorHeads = 0, factories = 0, poweredFactories = 0;
            Fix64 weightedGrid = Fix64.Zero, crude = Fix64.Zero, fuel = Fix64.Zero, silicon = Fix64.Zero, transistors = Fix64.Zero;
            Fix64 glass = Fix64.Zero, steel = Fix64.Zero, blocks = Fix64.Zero, aluminium = Fix64.Zero, bauxite = Fix64.Zero, alloy = Fix64.Zero;
            Fix64 foodCapTotal = Fix64.Zero, housingCapTotal = Fix64.Zero, groupCapTotal = Fix64.Zero, effectivePopCapTotal = Fix64.Zero;
            Fix64 populationOverCap = Fix64.Zero;
            Fix64 foodStoresTotal = Fix64.Zero, foodStorageCapacityTotal = Fix64.Zero;
            Fix64 populationWeightedFoodSecurity = Fix64.Zero, populationWeightedLateWinterSecurity = Fix64.Zero;
            Fix64 foodGatheredThisSeason = Fix64.Zero, foodEatenThisSeason = Fix64.Zero, foodSpoiledThisSeason = Fix64.Zero;
            Fix64 foodLostToCapThisSeason = Fix64.Zero, foodNeedThisSeason = Fix64.Zero, foodWorkThisSeason = Fix64.Zero;
            Fix64 farmWorkThisSeason = Fix64.Zero, farmFoodThisSeason = Fix64.Zero;
            int foodBoundSettlements = 0, housingBoundSettlements = 0, groupBoundSettlements = 0;
            int overCapSettlements = 0;
            var populationCapOverruns = new List<string>();
            var settlementFoodCapLedger = new List<string>();
            int foodSecurityBelow100Settlements = 0, foodSecurityBelow80Settlements = 0;
            var foodLedger = new Fix64[LivingEconomyModel.FoodLedgerLineCount];
            var laborLedger = new Fix64[LivingEconomyModel.LaborLineCount];
            var actionLedger = new Fix64[LivingEconomyModel.ActionLedgerLineCount];
            var activeModernBuilds = new List<string>();
            var computingCenterSites = new List<string>();
            var researchLaboratorySites = new List<string>();
            var glassInputSites = new List<string>();
            var modernMaterialStores = new List<string>();
            for (int i = 0; i < economy.SettlementCount; i++)
            {
                SettlementView settlement = economy.Settlement(i);
                if (settlement.Civilization != civ) continue;
                settlements++;
                population += settlement.Population;
                int softClaimPressure = economy.ModernSoftClaimPressureAtTile(civ, settlement.SiteTile);
                if (softClaimPressure > 0) softClaimedSettlements++;
                maxSoftClaimPressure = Math.Max(maxSoftClaimPressure, softClaimPressure);
                foodStoresTotal += settlement.FoodStores;
                foodStorageCapacityTotal += economy.FoodStorageCapacity(i);
                populationWeightedFoodSecurity += Fix64.FromInt(settlement.Population) * settlement.LastFoodSecurity;
                populationWeightedLateWinterSecurity += Fix64.FromInt(settlement.Population) * settlement.LastLateWinterFoodShare;
                if (settlement.Population > 0 && settlement.LastFoodSecurity < Fix64.One) foodSecurityBelow100Settlements++;
                if (settlement.Population > 0 && settlement.LastFoodSecurity < Fix64.FromRatio(8, 10)) foodSecurityBelow80Settlements++;
                foodCapTotal += settlement.FoodCap;
                housingCapTotal += settlement.HousingCap;
                groupCapTotal += settlement.GroupCap;
                effectivePopCapTotal += settlement.EffectivePopulationCap;
                bool hasFoodLedger = economy.FoodLedgerLines(i, foodLedger);
                if (hasFoodLedger)
                {
                    foodGatheredThisSeason += foodLedger[1];
                    foodEatenThisSeason += foodLedger[2];
                    foodSpoiledThisSeason += foodLedger[3];
                    foodLostToCapThisSeason += foodLedger[4];
                    foodNeedThisSeason += foodLedger[6];
                }
                Fix64 localFoodLostToCap = hasFoodLedger ? foodLedger[4] : Fix64.Zero;
                settlementFoodCapLedger.Add(string.Concat(
                    settlement.Id.ToString(CultureInfo.InvariantCulture), ":",
                    settlement.Population.ToString(CultureInfo.InvariantCulture), ":",
                    DisplayPrecise(settlement.EffectivePopulationCap), ":",
                    DisplayPrecise(settlement.FoodCap), ":",
                    DisplayPrecise(economy.FoodStorageCapacity(i)), ":",
                    DisplayPrecise(settlement.FoodStores), ":",
                    DisplayPrecise(localFoodLostToCap)));
                economy.LaborLines(i, laborLedger);
                foodWorkThisSeason += laborLedger[LivingEconomyModel.LaborFood];
                economy.ActionLedgerLines(i, actionLedger);
                int farm = LivingEconomyModel.ActionFarm * LivingEconomyModel.ActionLedgerFields;
                farmWorkThisSeason += actionLedger[farm + LivingEconomyModel.ActionApplied];
                farmFoodThisSeason += actionLedger[farm + LivingEconomyModel.ActionOutput];
                if (settlement.FoodCap == settlement.EffectivePopulationCap) foodBoundSettlements++;
                if (settlement.HousingCap == settlement.EffectivePopulationCap) housingBoundSettlements++;
                if (settlement.GroupCap == settlement.EffectivePopulationCap) groupBoundSettlements++;
                Fix64 localPopulation = Fix64.FromInt(settlement.Population);
                if (localPopulation > settlement.EffectivePopulationCap)
                {
                    Fix64 excess = localPopulation - settlement.EffectivePopulationCap;
                    overCapSettlements++;
                    populationOverCap += excess;
                    string bindingCap = economy.PopulationLimiter(i) switch
                    {
                        0 => "food",
                        1 => "housing",
                        2 => "group",
                        _ => "unknown",
                    };
                    populationCapOverruns.Add(string.Concat(
                        settlement.Id.ToString(CultureInfo.InvariantCulture), ":",
                        settlement.Population.ToString(CultureInfo.InvariantCulture), ":",
                        DisplayPrecise(settlement.EffectivePopulationCap), ":",
                        DisplayPrecise(excess), ":", bindingCap));
                }
                if (settlement.Population >= 80) towns80Plus++;
                int localSmelters = economy.FixtureSettlementSmelterCount(i);
                smelters += localSmelters;
                if (localSmelters > 0) smelterTowns++;
                if (localSmelters > 0)
                    glassInputSites.Add($"{settlement.Id}:{localSmelters}:{Display(economy.FiefStockPublic(i, "G-STONE"))}:" +
                        $"{Display(economy.FiefStockPublic(i, "G-LIME"))}:{Display(economy.FiefStockPublic(i, "G-CHAR"))}");
                labs += economy.FixtureIronStructureCount(i, "research_laboratory");
                computingCenters += economy.FixtureIronStructureCount(i, "computing_center");
                oilWells += economy.FixtureIronStructureCount(i, "oil_well");
                refineries += economy.FixtureIronStructureCount(i, "refinery");
                powerStations += economy.FixtureIronStructureCount(i, "power_station");
                hydroDams += economy.FixtureIronStructureCount(i, "hydroelectric_dam");
                reactors += economy.FixtureIronStructureCount(i, "reactor");
                gridLines += economy.FixtureIronStructureCount(i, "grid_line");
                launchSites += economy.FixtureIronStructureCount(i, "launch_site");
                orbitalLaunches += economy.FixtureIronStructureCount(i, "orbital_launch");
                intelligenceServices += economy.FixtureIronStructureCount(i, "intelligence_service");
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
                aluminium += economy.FiefStockPublic(i, "G-ALUMINIUM");
                bauxite += economy.FiefStockPublic(i, "G-BAUXITE");
                alloy += economy.FiefStockPublic(i, "G-ALLOY");
                Fix64 localGlass = economy.FiefStockPublic(i, "G-GLASS");
                Fix64 localSteel = economy.FiefStockPublic(i, "G-STEEL");
                Fix64 localCopper = economy.FiefStockPublic(i, "G-COPPER");
                Fix64 localCement = economy.FiefStockPublic(i, "G-CEMENT");
                Fix64 localAlloy = economy.FiefStockPublic(i, "G-ALLOY");
                Fix64 localTransistor = economy.FiefStockPublic(i, "G-TRANSISTOR");
                Fix64 localAluminium = economy.FiefStockPublic(i, "G-ALUMINIUM");
                if (localGlass > Fix64.Zero || localSteel > Fix64.Zero || localCopper > Fix64.Zero || localCement > Fix64.Zero ||
                    localAlloy > Fix64.Zero || localTransistor > Fix64.Zero || localAluminium > Fix64.Zero)
                    modernMaterialStores.Add($"{settlement.Id}:g{Display(localGlass)}:s{Display(localSteel)}:c{Display(localCopper)}:m{Display(localCement)}:a{Display(localAlloy)}:t{Display(localTransistor)}:al{Display(localAluminium)}");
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
                BuildOutlook buildOutlook = economy.BuildOutlookFor(i);
                BuildItem? computingCenter = buildOutlook.Items.FirstOrDefault(item =>
                    item.Track == BuildTrack.Iron && item.Id == "computing_center");
                if (computingCenter is not null)
                {
                    string needs = string.Join(";", computingCenter.Needs.Select(need =>
                        $"{LivingEconomyModel.StoreSlotId(need.Slot)}:{Display(need.Have)}/{Display(need.Need)}"));
                    computingCenterSites.Add($"{settlement.Id}:{computingCenter.Status}:{computingCenter.Gate.Cause}/{computingCenter.Gate.Why}:" +
                        $"{computingCenter.Verdict}:{Display(computingCenter.Progress)}/{Display(computingCenter.Labor)}:{needs}:" +
                        $"copper={Display(localCopper)}/6;steel={Display(localSteel)}/8;transistor={Display(localTransistor)}/4");
                }
                BuildItem? researchLaboratory = buildOutlook.Items.FirstOrDefault(item =>
                    item.Track == BuildTrack.Iron && item.Id == "research_laboratory");
                if (researchLaboratory is not null)
                {
                    string needs = string.Join(";", researchLaboratory.Needs.Select(need =>
                        $"{LivingEconomyModel.StoreSlotId(need.Slot)}:{Display(need.Have)}/{Display(need.Need)}"));
                    researchLaboratorySites.Add($"{settlement.Id}:{researchLaboratory.Status}:{researchLaboratory.Gate.Cause}/{researchLaboratory.Gate.Why}:" +
                        $"{researchLaboratory.Verdict}:{Display(researchLaboratory.Progress)}/{Display(researchLaboratory.Labor)}:{needs}:" +
                        $"block={Display(economy.FiefStockPublic(i, "G-BLOCK"))}/16;glass={Display(localGlass)}/8;steel={Display(localSteel)}/4");
                }
            }
            Fix64 gridCoverage = population > 0 ? weightedGrid / Fix64.FromInt(population) : Fix64.Zero;
            ModernPowerLedgerSnapshot gridLedger = economy.ModernPowerLedgerFor(civ);
            var gridFuelStocks = economy.ModernPowerFuelStocksFor(civ);
            int researcherHeads = economy.ResearcherHeads(civ);
            int researcherPosts = labs + computingCenters;
            ModernEconomyFlowSnapshot flow = economy.ModernEconomyFlowFor(civ);
            var bauxiteAccess = economy.ModernBauxiteAccessFor(civ);
            string oilReach = economy.ModernOilReachFor(civ);
            ProjectState min13State = min13 >= 0 ? research.State(civ, min13) : ProjectState.Hidden;
            ulong seenMask = research.SeenMask(civ);
            bool min13SeepSeen = oilSeepGate >= 0 && (seenMask & (1UL << oilSeepGate)) != 0;
            bool min13HasSeepGate = min13 >= 0 && oilSeepGate >= 0 &&
                research.Catalog.Projects[min13].Gates.Any(gate => gate.Kind == GateKind.Seen && gate.Target == oilSeepGate);
            bool min13SeenBlocked = min13HasSeepGate && !research.IsDone(civ, min13) &&
                min13State == ProjectState.Hidden && !min13SeepSeen;
            var modernMaterialTransfers = new List<string>();
            var foodTransfers = new List<string>();
            Fix64 foodTransferredThisSeason = Fix64.Zero;
            foreach (SettlementSupplyTransfer transfer in economy.SupplyTransfers)
            {
                SettlementView destination = economy.Settlement(transfer.ToSettlement);
                if (destination.Civilization != civ) continue;
                if (transfer.GoodId == "G-FOOD")
                {
                    foodTransferredThisSeason += transfer.Quantity;
                    foodTransfers.Add($"{transfer.FromSettlement}>{transfer.ToSettlement}:{Display(transfer.Quantity)}");
                    continue;
                }
                if (transfer.GoodId is not ("G-STONE" or "G-BLOCK" or "G-ASHLAR" or "G-GLASS" or "G-COPPER" or "G-STEEL" or "G-CEMENT" or "G-ALLOY" or "G-TRANSISTOR" or "G-ALUMINIUM" or "G-COAL" or "G-FUEL")) continue;
                modernMaterialTransfers.Add($"{transfer.FromSettlement}>{transfer.ToSettlement}:{transfer.GoodId}:{Display(transfer.Quantity)}");
            }
            int shareReach = economy.SettlementCount > 0 ? economy.FixtureSharing(civ, 0, 0).Reach : -1;
            bool hasFoodGov04 = foodGov04 >= 0 && research.IsDone(civ, foodGov04);
            bool hasFoodSupermarket = foodFod13 >= 0 && foodTrn13 >= 0 &&
                research.IsDone(civ, foodFod13) && research.IsDone(civ, foodTrn13);
            string foodRedistributionState = key8Season[civ] >= 0 && season >= key8Season[civ] && season < key8Season[civ] + 24
                ? FoodRedistributionState(economy, civ, hasFoodGov04, hasFoodSupermarket)
                : string.Empty;
            string foodRedistributionDiag = economy.ModernFoodRedistributionDiagnosticFor(civ);
            int league = match.Politics.LeagueOf(civ);
            int pactMembers = league >= 0 && match.Politics.InCollectiveSecurityPact(civ)
                ? match.Politics.Leagues[league].Members.Count
                : 0;
            int broadcastStudios = economy.ModernBroadcastStudioCountFor(civ);
            int staffedBroadcastStudios = economy.ModernStaffedBroadcastStudioCountFor(civ);
            WorldAssemblyMotion? pendingAssembly = match.Politics.PendingAssemblyMotion;
            Standing standing = Scoring.Of(match, civ);
            string materialRoutes = string.Join("|", new[] { "G-BLOCK", "G-ASHLAR", "G-GLASS", "G-COPPER", "G-STEEL", "G-CEMENT", "G-ALLOY", "G-TRANSISTOR", "G-ALUMINIUM" }
                .Select(good => economy.ModernBuildMaterialRouteFor(civ, good))) + "|glassProducer:" + economy.ModernBuildGlassRouteFor(civ);
            string materialImports = string.Join("|", match.Politics.Compacts
                .Where(compact => compact.BuyerCiv == civ && compact.Good is TradeGood.Aluminium or TradeGood.Alloy)
                .Select(compact => $"{compact.Id}:{DecreeArgs.GoodId(compact.Good)}:{compact.SellerCiv}:{compact.Deliveries}:{Display(compact.Delivered)}:{(compact.Active ? 1 : 0)}"));
            ModernE7FertilityShadowReadout mt4Shadow = economy.ModernE7FertilityShadowForDiagnostics(civ);
            report.Append(seed.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(civ.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(tick.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(season.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(research.Era(civ).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(research.IsDone(civ, key8) ? "true" : "false").Append(',')
                .Append(research.IsDone(civ, key9) ? "true" : "false").Append(',')
                .Append(ModernFrame.CountApexPreparationDone(research, civ).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(research.Catalog.ModernApexPreparationCount.ToString(CultureInfo.InvariantCulture)).Append(',')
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
                .Append('"').Append(economy.ModernComputingCenterStaffingDiagnostic(civ).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(operatorHeads.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(factories.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(poweredFactories.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(economy.ModernTransistorProducerFor(civ).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append('"').Append(economy.ModernTransistorTargetDiagnostic(civ).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(string.Join("|", activeModernBuilds).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(string.Join("|", computingCenterSites).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(string.Join("|", researchLaboratorySites).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(oilWells.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(refineries.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(powerStations.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(hydroDams.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(reactors.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(gridLines.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(launchSites.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(orbitalLaunches.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(intelligenceServices.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(economy.HasStaffedModernIntelligenceService(civ) ? "true" : "false").Append(',')
                .Append(economy.ModernSabotageOddsFactor(civ).ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(way13 >= 0 ? Display(research.EffectiveCost(civ, way13)) : "0").Append(',')
                .Append('"').Append(oilReach.Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(min13 >= 0 ? min13State.ToString() : "N/A").Append(',')
                .Append(min13SeepSeen ? "true" : "false").Append(',')
                .Append(min13SeenBlocked ? "true" : "false").Append(',')
                .Append(min13 >= 0 ? Display(research.Progress(civ, min13)) : "0").Append(',')
                .Append(gridCoverage.ToDoubleForDisplay().ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                .Append(economy.ModernClimateActive ? "true" : "false").Append(',')
                .Append(Display(economy.ModernClimateStress)).Append(',')
                .Append(DisplayPrecise(economy.ModernClimateLedgerStress)).Append(',')
                .Append(DisplayPrecise(economy.ModernClimateAnnualEmissions)).Append(',')
                .Append(DisplayPrecise(economy.ModernClimateEmissionsAppliedAtLastBoundary)).Append(',')
                .Append(DisplayPrecise(economy.ModernClimateNuclearPulseThisSeason)).Append(',')
                .Append(economy.ModernClimateDroughtChancePermille.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(economy.ModernClimateFloodChancePermille.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(climateCounts.DroughtRegions.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(climateCounts.EligibleDroughtRegions.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(climateCounts.ExpectedDroughtRegions)).Append(',')
                .Append(climateCounts.FloodedRiverSystems.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(climateCounts.EligibleRiverSystems.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(climateCounts.ExpectedFloodedRiverSystems)).Append(',')
                .Append(match.Politics.CharterOf(civ).ToString()).Append(',')
                .Append(match.Politics.CharterBenefitsVoided(civ) ? "true" : "false").Append(',')
                .Append(match.Politics.InCollectiveSecurityPact(civ) ? "true" : "false").Append(',')
                .Append(pactMembers.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(broadcastStudios.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(staffedBroadcastStudios.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(softClaimedSettlements.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(maxSoftClaimPressure.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(pendingAssembly is { } motion ? motion.Kind.ToString() : "None").Append(',')
                .Append(pendingAssembly is { } proposer ? proposer.Proposer.ToString(CultureInfo.InvariantCulture) : "-1").Append(',')
                .Append(pendingAssembly is { } target ? target.Target.ToString(CultureInfo.InvariantCulture) : "-1").Append(',')
                .Append(pendingAssembly is { } meeting ? meeting.MeetingSeason.ToString(CultureInfo.InvariantCulture) : "-1").Append(',')
                .Append(Display(standing.Legacy)).Append(',')
                .Append(crude.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(fuel.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(flow.CrudePumped)).Append(',')
                .Append(Display(flow.FuelRefined)).Append(',')
                .Append(Display(flow.StationFuelTransferred)).Append(',')
                .Append(Display(flow.MotorFuelUsed)).Append(',')
                .Append(silicon.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(transistors.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(flow.SiliconGrown)).Append(',')
                .Append(Display(flow.TransistorsMade)).Append(',')
                .Append(Display(glass)).Append(',')
                .Append(Display(steel)).Append(',')
                .Append(Display(blocks)).Append(',')
                .Append(Display(aluminium)).Append(',')
                .Append(Display(bauxite)).Append(',')
                .Append(met16 >= 0 && research.IsDone(civ, met16) ? "true" : "false").Append(',')
                .Append(bauxiteAccess.AccessibleDeposits.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(bauxiteAccess.RivalHeldDeposits.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(bauxiteAccess.PoweredFactorySites.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(flow.BauxiteMined)).Append(',')
                .Append(Display(flow.AluminiumSmelted)).Append(',')
                .Append(Display(alloy)).Append(',')
                .Append(Display(flow.AlloyMade)).Append(',')
                .Append(shareReach.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append('"').Append(string.Join("|", modernMaterialTransfers).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(Display(foodTransferredThisSeason)).Append(',')
                .Append('"').Append(string.Join("|", foodTransfers).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(foodGov04 >= 0 && research.IsDone(civ, foodGov04) ? "true" : "false").Append(',')
                .Append(foodFod12 >= 0 && research.IsDone(civ, foodFod12) ? "true" : "false").Append(',')
                .Append(foodFod13 >= 0 && research.IsDone(civ, foodFod13) ? "true" : "false").Append(',')
                .Append(foodTrn13 >= 0 && research.IsDone(civ, foodTrn13) ? "true" : "false").Append(',')
                .Append(foodAgr14 >= 0 && research.IsDone(civ, foodAgr14) ? "true" : "false").Append(',')
                .Append(foodAgr15 >= 0 && research.IsDone(civ, foodAgr15) ? "true" : "false").Append(',')
                .Append(electronicsLrn12 >= 0 && research.IsDone(civ, electronicsLrn12) ? "true" : "false").Append(',')
                .Append(electronicsMec13 >= 0 && research.IsDone(civ, electronicsMec13) ? "true" : "false").Append(',')
                .Append(electronicsInq18 >= 0 && research.IsDone(civ, electronicsInq18) ? "true" : "false").Append(',')
                .Append('"').Append(foodRedistributionState.Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(foodRedistributionDiag.Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(string.Join("|", modernMaterialStores).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(materialRoutes.Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(materialImports.Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(string.Join("|", glassInputSites).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(granted[civ] ? "true" : "false").Append(',')
                .Append(mt4Shadow.StartSeason.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(mt4Shadow.LastSeason.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(mt4Shadow.CohortWomen.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(mt4Shadow.FertileWomanSeasons.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(mt4Shadow.LiveConceptions.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(mt4Shadow.E7Conceptions.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(mt4Shadow.LiveDeliveries.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(mt4Shadow.E7Deliveries.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Seasons.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Births(civ).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(populationWindow.FertileWomanYears(civ))).Append(',')
                .Append(populationWindow.BirthsPerFertileWomanYear(civ)).Append(',')
                .Append(Display(populationWindow.PersonYears(civ, 0))).Append(',')
                .Append(Display(populationWindow.PersonYears(civ, 1))).Append(',')
                .Append(Display(populationWindow.PersonYears(civ, 2))).Append(',')
                .Append(populationWindow.NaturalDeaths(civ, 0).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.NaturalDeaths(civ, 1).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.NaturalDeaths(civ, 2).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.NaturalDeathsPerPersonYear(civ, 0)).Append(',')
                .Append(populationWindow.NaturalDeathsPerPersonYear(civ, 1)).Append(',')
                .Append(populationWindow.NaturalDeathsPerPersonYear(civ, 2)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.Endemic).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.Epidemic).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.Starvation).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.Exposure).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.Injury).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.Predators).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.Violence).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.Senescence).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.NuclearStrike).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(populationWindow.Deaths(civ, EconomyDeathCause.NuclearFallout).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(foodCapTotal)).Append(',')
                .Append(Display(housingCapTotal)).Append(',')
                .Append(Display(groupCapTotal)).Append(',')
                .Append(Display(effectivePopCapTotal)).Append(',')
                .Append(foodBoundSettlements.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(housingBoundSettlements.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(groupBoundSettlements.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(foodStoresTotal)).Append(',')
                .Append(Display(foodStorageCapacityTotal)).Append(',')
                .Append(Display(population > 0 ? populationWeightedFoodSecurity / Fix64.FromInt(population) : Fix64.Zero)).Append(',')
                .Append(Display(population > 0 ? populationWeightedLateWinterSecurity / Fix64.FromInt(population) : Fix64.Zero)).Append(',')
                .Append(foodSecurityBelow100Settlements.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(foodSecurityBelow80Settlements.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Display(foodGatheredThisSeason)).Append(',')
                .Append(Display(foodEatenThisSeason)).Append(',')
                .Append(Display(foodSpoiledThisSeason)).Append(',')
                .Append(Display(foodLostToCapThisSeason)).Append(',')
                .Append(Display(foodNeedThisSeason)).Append(',')
                .Append(Display(foodWorkThisSeason)).Append(',')
                .Append(Display(farmWorkThisSeason)).Append(',')
                .Append(Display(farmFoodThisSeason)).Append(',')
                .Append(Display(gridLedger.AvailableCapacity)).Append(',')
                .Append(Display(gridLedger.HydroOutput)).Append(',')
                .Append(Display(gridLedger.ReactorOutput)).Append(',')
                .Append(Display(gridLedger.FossilOutput)).Append(',')
                .Append(Display(gridLedger.CoalFuelUsed)).Append(',')
                .Append(Display(gridLedger.RefinedFuelUsed)).Append(',')
                .Append(Display(gridFuelStocks.CapitalCoal)).Append(',')
                .Append(Display(gridFuelStocks.OtherCoal)).Append(',')
                .Append(Display(gridFuelStocks.CapitalFuel)).Append(',')
                .Append(Display(gridFuelStocks.OtherFuel)).Append(',')
                // These expected hazards are whole-world season totals repeated on each seat row. Paired climate reports
                // deduplicate by seed/season; the starvation-hazard difference is a climate-mediated estimate, not a
                // claim that every starvation death was caused by climate stress.
                .Append(Display(expectedHazardEndemic)).Append(',')
                .Append(Display(expectedHazardEpidemic)).Append(',')
                .Append(Display(expectedHazardStarvation)).Append(',')
                .Append(Display(expectedHazardExposure)).Append(',')
                .Append(Display(expectedHazardInjury)).Append(',')
                .Append(Display(expectedHazardPredators)).Append(',')
                .Append(Display(expectedHazardViolence)).Append(',')
                .Append(Display(expectedHazardSenescence)).Append(',')
                .Append(Display(expectedHazardNuclearFallout)).Append(',')
                .Append(Display(expectedHazardAllCause)).Append(',')
                // Per-civilization expected hazard sums align with the age-specific person-time columns above.
                // They are expected events at risk during the just-completed seasonal mortality pass, not realized deaths.
                .Append(Display(economy.ModernExpectedAllCauseHazardByAgeBandForDiagnostics(civ, 0))).Append(',')
                .Append(Display(economy.ModernExpectedAllCauseHazardByAgeBandForDiagnostics(civ, 1))).Append(',')
                .Append(Display(economy.ModernExpectedAllCauseHazardByAgeBandForDiagnostics(civ, 2))).Append(',')
                .Append(overCapSettlements.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(DisplayPrecise(populationOverCap)).Append(',')
                .Append('"').Append(string.Join("|", populationCapOverruns).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(string.Join("|", settlementFoodCapLedger).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append('"').Append(ExpectedHazardsByAgeBandAndCause(economy, civ).Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(flow.TransistorsMade.Raw.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
    }

    private static Fix64 ExpectedHazard(LivingEconomyModel economy, EconomyDeathCause cause)
    {
        Fix64 total = Fix64.Zero;
        if (cause == EconomyDeathCause.NuclearFallout)
        {
            for (int ageBand = 0; ageBand < 3; ageBand++)
                total += economy.LastExpectedNuclearFalloutHazardByAgeBand(ageBand);
            return total;
        }
        if (cause is EconomyDeathCause.NuclearStrike) return total;
        for (int ageBand = 0; ageBand < 3; ageBand++)
        {
            ReadOnlySpan<Fix64> hazards = economy.LastExpectedHazardsByCauseAndAgeBand(ageBand);
            total += hazards[(int)cause];
        }
        return total;
    }

    /// <summary>
    /// Emits post-modifier expected hazard sums by civilization, age band, and cause for M-T4 attribution. Starvation
    /// includes winter shortfall, matching the aggregate expected-hazard ledger; nuclear-strike deaths are not hazards.
    /// </summary>
    private static string ExpectedHazardsByAgeBandAndCause(LivingEconomyModel economy, int civ)
    {
        string[] ageBands = { "child", "adult", "elder" };
        var values = new string[ageBands.Length];
        for (int ageBand = 0; ageBand < ageBands.Length; ageBand++)
        {
            var causes = new string[(int)EconomyDeathCause.NuclearFallout + 1];
            for (int cause = 0; cause < causes.Length; cause++)
            {
                EconomyDeathCause kind = (EconomyDeathCause)cause;
                causes[cause] = string.Concat(kind.ToString().ToLowerInvariant(), "=",
                    DisplayPrecise(economy.ModernExpectedHazardByAgeBandAndCauseForDiagnostics(civ, ageBand, kind)));
            }
            values[ageBand] = string.Concat(ageBands[ageBand], ":", string.Join("|", causes));
        }
        return string.Join(";", values);
    }

    /// <summary>Reports whether the current GOV-04 stock/reserve/reach rules could move food after this season.</summary>
    private static string FoodRedistributionState(LivingEconomyModel economy, int civ, bool hasGov04, bool hasModernSupermarkets)
    {
        if (!hasGov04 && !hasModernSupermarkets) return "inactive";
        if (hasModernSupermarkets) return "modern-supermarket-route-needs-live-transport-check";

        int first = -1;
        var surplus = new Dictionary<int, Fix64>();
        var deficits = new Dictionary<int, Fix64>();
        Fix64 totalSurplus = Fix64.Zero;
        Fix64 totalDeficit = Fix64.Zero;
        foreach (SettlementView settlement in Enumerable.Range(0, economy.SettlementCount).Select(economy.Settlement))
        {
            if (settlement.Civilization != civ || settlement.Population <= 0) continue;
            first = first < 0 ? settlement.Id : first;
            Fix64 need = economy.TradeNeed(settlement.Id, "G-FOOD", 1);
            Fix64 stores = economy.FoodStoresAt(settlement.Id);
            Fix64 reserveSurplus = stores - need * Fix64.FromInt(2);
            Fix64 deficit = need - stores;
            if (reserveSurplus > Fix64.Zero)
            {
                surplus[settlement.Id] = reserveSurplus;
                totalSurplus += reserveSurplus;
            }
            if (deficit > Fix64.Zero)
            {
                deficits[settlement.Id] = deficit;
                totalDeficit += deficit;
            }
        }
        if (first < 0) return "no-populated-towns";

        int reach = economy.FixtureSharing(civ, first, first).Reach;
        var remainingSurplus = new Dictionary<int, Fix64>(surplus);
        Fix64 potential = Fix64.Zero;
        int eligiblePairs = 0;
        foreach (KeyValuePair<int, Fix64> receiver in deficits)
        {
            Fix64 remainingDeficit = receiver.Value;
            foreach (KeyValuePair<int, Fix64> donor in surplus)
            {
                if (remainingDeficit <= Fix64.Zero) break;
                if (receiver.Key == donor.Key || remainingSurplus[donor.Key] <= Fix64.Zero) continue;
                (int _, int distance) = economy.FixtureSharing(civ, donor.Key, receiver.Key);
                if (distance > reach) continue;
                eligiblePairs++;
                Fix64 move = Fix64.Min(remainingDeficit, remainingSurplus[donor.Key]);
                remainingSurplus[donor.Key] -= move;
                remainingDeficit -= move;
                potential += move;
            }
        }

        return $"reach={reach};donors={surplus.Count};surplus={Display(totalSurplus)};" +
            $"hungry={deficits.Count};deficit={Display(totalDeficit)};pairs={eligiblePairs};potential={Display(potential)}";
    }

    private static string Display(Fix64 value) => value.ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture);
    private static string DisplayPrecise(Fix64 value) => value.ToDoubleForDisplay().ToString("F8", CultureInfo.InvariantCulture);

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"{args[i - 1]} needs a value.");
        return args[i];
    }

    /// <summary>Annual or seasonal person-time, birth, death-cause, and cap totals for M-T4/V15 review.</summary>
    private sealed class ModernPopulationWindow
    {
        private const int AgeBandCount = 3;
        private const int DeathCauseCount = (int)EconomyDeathCause.NuclearFallout + 1;
        private readonly long[] _births;
        private readonly long[] _fertileWomanPersonSeasons;
        private readonly long[,] _personSeasons;
        private readonly long[,] _naturalDeathsByAge;
        private readonly long[,] _deathsByCause;

        internal sealed class SeasonStart
        {
            internal required HashSet<long> FigureIds { get; init; }
        }

        public int Seasons { get; private set; }

        public ModernPopulationWindow(int civilizations)
        {
            _births = new long[civilizations];
            _fertileWomanPersonSeasons = new long[civilizations];
            _personSeasons = new long[civilizations, AgeBandCount];
            _naturalDeathsByAge = new long[civilizations, AgeBandCount];
            _deathsByCause = new long[civilizations, DeathCauseCount];
        }

        public SeasonStart BeginSeason(LivingEconomyModel economy)
        {
            var ids = new HashSet<long>(economy.FigureCount);
            for (int i = 0; i < economy.FigureCount; i++)
            {
                FigureView figure = economy.Figure(i);
                if ((uint)figure.Civilization >= (uint)_births.Length) continue;
                ids.Add(figure.Id);
                int band = AgeBand(figure.Age);
                _personSeasons[figure.Civilization, band]++;
                if (figure.Female && figure.Age is >= 14 and < 45)
                    _fertileWomanPersonSeasons[figure.Civilization]++;
            }
            return new SeasonStart { FigureIds = ids };
        }

        public void CompleteSeason(LivingEconomyModel economy, SeasonStart start)
        {
            Seasons++;
            for (int i = 0; i < economy.FigureCount; i++)
            {
                FigureView figure = economy.Figure(i);
                if ((uint)figure.Civilization < (uint)_births.Length &&
                    !start.FigureIds.Contains(figure.Id) && figure.Age == 0)
                    _births[figure.Civilization]++;
            }
            for (int i = 0; i < economy.LastDeathEventCount; i++)
            {
                EconomyDeathEvent death = economy.LastDeathEvent(i);
                int civ = death.Civilization;
                int cause = (int)death.Cause;
                if ((uint)civ >= (uint)_births.Length || (uint)cause >= DeathCauseCount) continue;
                _deathsByCause[civ, cause]++;
                if (death.Cause != EconomyDeathCause.NuclearStrike)
                    _naturalDeathsByAge[civ, AgeBand(death.Age)]++;
            }
        }

        public long Births(int civ) => _births[civ];
        public long Deaths(int civ, EconomyDeathCause cause) => _deathsByCause[civ, (int)cause];
        public long NaturalDeaths(int civ, int band) => _naturalDeathsByAge[civ, band];

        public Fix64 FertileWomanYears(int civ) => Fix64.FromRatio(_fertileWomanPersonSeasons[civ], 4);
        public string BirthsPerFertileWomanYear(int civ)
        {
            long denominator = _fertileWomanPersonSeasons[civ];
            return denominator == 0
                ? "n/a"
                : Fix64.FromRatio(_births[civ] * 4, denominator).ToDoubleForDisplay().ToString("F3", CultureInfo.InvariantCulture);
        }

        public Fix64 PersonYears(int civ, int band) => Fix64.FromRatio(_personSeasons[civ, band], 4);
        public string NaturalDeathsPerPersonYear(int civ, int band)
        {
            long denominator = _personSeasons[civ, band];
            return denominator == 0
                ? "n/a"
                : Fix64.FromRatio(_naturalDeathsByAge[civ, band] * 4, denominator).ToDoubleForDisplay().ToString("F6", CultureInfo.InvariantCulture);
        }

        public void Reset()
        {
            Seasons = 0;
            Array.Clear(_births);
            Array.Clear(_fertileWomanPersonSeasons);
            Array.Clear(_personSeasons);
            Array.Clear(_naturalDeathsByAge);
            Array.Clear(_deathsByCause);
        }

        private static int AgeBand(int age) => age < 14 ? 0 : age < 45 ? 1 : 2;
    }
}
