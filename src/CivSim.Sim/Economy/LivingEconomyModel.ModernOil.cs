using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>Non-authoritative seasonal flow counters used by the Modern live-match diagnostic.</summary>
internal readonly record struct ModernEconomyFlowSnapshot(
    Fix64 CrudePumped,
    Fix64 FuelRefined,
    Fix64 StationFuelTransferred,
    Fix64 MotorFuelUsed,
    Fix64 SiliconGrown,
    Fix64 TransistorsMade,
    Fix64 BauxiteMined,
    Fix64 AluminiumSmelted,
    Fix64 AlloyMade);

/// <summary>The Modern oil and refined-fuel chain (docs/MVP/42 §5.2, WP-E8-6). State is isolated to Modern saves.</summary>
public sealed partial class LivingEconomyModel
{
    private const int MaxModernOilWells = 3;
    private const int MaxModernRefineries = 3;
    private int[]? _modernOilSeepTiles;
    private int[]? _modernOilSeepDepositTiles;
    private int[] _modernTransistorReceiverSettlement = Array.Empty<int>();
    private int[] _modernTransistorProducerSettlement = Array.Empty<int>();
    private int[] _modernTransistorTargetSeason = Array.Empty<int>();
    private int[] _modernComputingCenterLabTargetSettlement = Array.Empty<int>();
    private int[] _modernComputingCenterLabTargetSeason = Array.Empty<int>();
    private int[] _modernBuildBlockReceiverSettlement = Array.Empty<int>();
    private int[] _modernBuildBlockProducerSettlement = Array.Empty<int>();
    private int[] _modernBuildBlockTargetSeason = Array.Empty<int>();
    private int[] _modernAluminiumProducerSettlement = Array.Empty<int>();
    private int[] _modernAluminiumTargetSeason = Array.Empty<int>();
    private int[] _modernAluminiumReceiverSettlement = Array.Empty<int>();
    private int[] _modernAluminiumTargetStructure = Array.Empty<int>();
    private bool[] _modernAluminiumTargetIsAlloy = Array.Empty<bool>();
    private int[] _modernAluminiumExportProducerSettlement = Array.Empty<int>();
    private int[] _modernAlloyExportProducerSettlement = Array.Empty<int>();
    private int[] _modernMaterialExportTargetSeason = Array.Empty<int>();

    // Append only: v57 added plastics/silicon/consumer goods; v59 bauxite/aluminium/alloy; v60 transistors; v62 warheads; v68 scrap.
    private enum ModernGood : byte { Crude, Fuel, Plastic, Sand, Silicon, ConsumerGoods, Bauxite, Aluminium, Alloy, Transistor, Warhead, Scrap, Count }

    private static string ModernGoodId(ModernGood good) => good switch
    {
        ModernGood.Crude => "G-CRUDE",
        ModernGood.Fuel => "G-FUEL",
        ModernGood.Plastic => "G-PLASTIC",
        ModernGood.Sand => "G-SAND",
        ModernGood.Silicon => "G-SILICON",
        ModernGood.ConsumerGoods => "G-CONSUMER",
        ModernGood.Bauxite => "G-BAUXITE",
        ModernGood.Aluminium => "G-ALUMINIUM",
        ModernGood.Alloy => "G-ALLOY",
        ModernGood.Transistor => "G-TRANSISTOR",
        ModernGood.Warhead => "G-WARHEAD",
        ModernGood.Scrap => "G-SCRAP",
        _ => "",
    };

    private static int ModernSlotBase => IndustrySlotBase + (int)IndustryGood.Count;
    private static int ModernSlot(ModernGood good) => ModernSlotBase + (int)good;

    private const uint ModernOilSnapshotMagic = 0x4C49_4F4D; // "MOIL" little-endian
    private const ulong ModernOilHashTag = 0x4D4F_444F_494C_3031; // "MODOIL01"
    private static readonly Fix64 ModernOilWellYield = Fix64.FromInt(5);
    private ModernEconomyFlowSnapshot[] _modernSeasonFlows = Array.Empty<ModernEconomyFlowSnapshot>();

    private enum ModernFlowKind : byte { CrudePumped, FuelRefined, StationFuelTransferred, MotorFuelUsed, SiliconGrown, TransistorsMade, BauxiteMined, AluminiumSmelted, AlloyMade }

    private void ResetModernSeasonFlows()
    {
        if (!ModernChain) return;
        foreach (SettlementState settlement in _settlements) settlement.ModernMotorFuelUsed = Fix64.Zero;
        if (_modernSeasonFlows.Length != CivilizationCount)
            _modernSeasonFlows = new ModernEconomyFlowSnapshot[CivilizationCount];
        else Array.Clear(_modernSeasonFlows);
    }

    /// <summary>
    /// Clears derived seasonal production plans after a snapshot restore or clone. These caches are intentionally not
    /// snapshot state; keeping a plan from the destination's previous timeline could route E8 materials using stale
    /// ownership, construction, or stock data.
    /// </summary>
    private void InvalidateModernEconomyPlanCaches()
    {
        if (!ModernChain) return;

        EnsureModernTransistorTargetCapacity();
        Array.Fill(_modernTransistorReceiverSettlement, -1);
        Array.Fill(_modernTransistorProducerSettlement, -1);
        Array.Fill(_modernTransistorTargetSeason, -1);

        EnsureModernBuildBlockTargetCapacity();
        Array.Fill(_modernBuildBlockReceiverSettlement, -1);
        Array.Fill(_modernBuildBlockProducerSettlement, -1);
        Array.Fill(_modernBuildBlockTargetSeason, -1);

        EnsureModernAluminiumTargetCapacity();
        Array.Fill(_modernAluminiumProducerSettlement, -1);
        Array.Fill(_modernAluminiumTargetSeason, -1);
        Array.Fill(_modernAluminiumReceiverSettlement, -1);
        Array.Fill(_modernAluminiumTargetStructure, -1);
        Array.Clear(_modernAluminiumTargetIsAlloy);

        EnsureModernMaterialExportTargetCapacity();
        Array.Fill(_modernAluminiumExportProducerSettlement, -1);
        Array.Fill(_modernAlloyExportProducerSettlement, -1);
        Array.Fill(_modernMaterialExportTargetSeason, -1);

        EnsureModernGlassBuildTargetCapacity();
        Array.Fill(_modernGlassBuildTargetSettlement, -1);
        Array.Fill(_modernGlassBuildProducerSettlement, -1);
        Array.Clear(_modernGlassBuildTargetNeed);
        ResetModernSeasonFlows();
    }

    private void RecordModernFlow(int civ, ModernFlowKind kind, Fix64 amount)
    {
        if (!ModernChain || amount <= Fix64.Zero || (uint)civ >= (uint)_modernSeasonFlows.Length) return;
        ModernEconomyFlowSnapshot flow = _modernSeasonFlows[civ];
        _modernSeasonFlows[civ] = kind switch
        {
            ModernFlowKind.CrudePumped => flow with { CrudePumped = flow.CrudePumped + amount },
            ModernFlowKind.FuelRefined => flow with { FuelRefined = flow.FuelRefined + amount },
            ModernFlowKind.StationFuelTransferred => flow with { StationFuelTransferred = flow.StationFuelTransferred + amount },
            ModernFlowKind.MotorFuelUsed => flow with { MotorFuelUsed = flow.MotorFuelUsed + amount },
            ModernFlowKind.SiliconGrown => flow with { SiliconGrown = flow.SiliconGrown + amount },
            ModernFlowKind.TransistorsMade => flow with { TransistorsMade = flow.TransistorsMade + amount },
            ModernFlowKind.BauxiteMined => flow with { BauxiteMined = flow.BauxiteMined + amount },
            ModernFlowKind.AluminiumSmelted => flow with { AluminiumSmelted = flow.AluminiumSmelted + amount },
            ModernFlowKind.AlloyMade => flow with { AlloyMade = flow.AlloyMade + amount },
            _ => flow,
        };
    }

    internal ModernEconomyFlowSnapshot ModernEconomyFlowFor(int civ)
        => (uint)civ < (uint)_modernSeasonFlows.Length ? _modernSeasonFlows[civ] : default;

    private void EnsureModernTransistorTargetCapacity()
    {
        if (_modernTransistorReceiverSettlement.Length == CivilizationCount) return;
        _modernTransistorReceiverSettlement = new int[CivilizationCount];
        _modernTransistorProducerSettlement = new int[CivilizationCount];
        _modernTransistorTargetSeason = new int[CivilizationCount];
        Array.Fill(_modernTransistorReceiverSettlement, -1);
        Array.Fill(_modernTransistorProducerSettlement, -1);
        Array.Fill(_modernTransistorTargetSeason, -1);
    }

    private void RefreshModernTransistorTarget(int civ)
    {
        EnsureModernTransistorTargetCapacity();
        int season = checked((int)_seasonsCompleted);
        if ((uint)civ >= (uint)CivilizationCount || _modernTransistorTargetSeason[civ] == season) return;
        _modernTransistorTargetSeason[civ] = season;
        _modernTransistorReceiverSettlement[civ] = -1;
        _modernTransistorProducerSettlement[civ] = -1;
        if (!ModernChain || !Done(civ, "MEC-13") || !Done(civ, "INQ-18") ||
            CivWorksCount(civ, IronStructure.ComputingCenter) > 0) return;

        var target = ModernBuildMaterialPriority(civ, ModernSlot(ModernGood.Transistor));
        if (target is not { } selected) return;
        SettlementState receiver = selected.Settlement;
        _modernTransistorReceiverSettlement[civ] = receiver.Id;

        bool sharedSilicaFeedstock = false;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ && !IsFreeFolk(settlement) &&
                (Stock(settlement, (int)Good.Stone) > Fix64.Zero || ModernSilicaStoneInReach(settlement)))
            {
                sharedSilicaFeedstock = true;
                break;
            }

        SettlementState? bestWithLocalSilica = null;
        Fix64 bestLocalSilicaCoverage = Fix64.Zero;
        int bestLocalSilicaPopulation = 0;
        SettlementState? bestWithSharedStone = null;
        Fix64 bestSharedStoneCoverage = Fix64.Zero;
        int bestSharedStonePopulation = 0;
        foreach (SettlementState candidate in _settlements)
        {
            if (candidate.Civilization != civ || IsFreeFolk(candidate) || Population(candidate.Id) == 0 ||
                FactoryCount(candidate) == 0) continue;
            Fix64 coverage = FactoryCoverage(candidate);
            if (coverage <= Fix64.Zero) continue;
            int population = Population(candidate.Id);
            bool hasLocalSilicaFeedstock = Stock(candidate, (int)Good.Stone) > Fix64.Zero ||
                ModernSilicaStoneInReach(candidate);
            if (hasLocalSilicaFeedstock && (bestWithLocalSilica is null || coverage > bestLocalSilicaCoverage ||
                (coverage == bestLocalSilicaCoverage && (population > bestLocalSilicaPopulation ||
                    (population == bestLocalSilicaPopulation && candidate.Id < bestWithLocalSilica.Id)))))
            {
                bestWithLocalSilica = candidate;
                bestLocalSilicaCoverage = coverage;
                bestLocalSilicaPopulation = population;
            }
            else if (sharedSilicaFeedstock && (bestWithSharedStone is null || coverage > bestSharedStoneCoverage ||
                (coverage == bestSharedStoneCoverage && (population > bestSharedStonePopulation ||
                    (population == bestSharedStonePopulation && candidate.Id < bestWithSharedStone.Id)))))
            {
                bestWithSharedStone = candidate;
                bestSharedStoneCoverage = coverage;
                bestSharedStonePopulation = population;
            }
        }
        // Prefer a powered factory that can quarry its own silica. If none can, a powered factory can draw directly
        // from another own, non-rival quarry in the civilization's supply network.
        SettlementState? producer = bestWithLocalSilica ?? bestWithSharedStone;
        if (producer is not null) _modernTransistorProducerSettlement[civ] = producer.Id;
    }

    internal int ModernTransistorProducerFor(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return -1;
        RefreshModernTransistorTarget(civ);
        return _modernTransistorProducerSettlement[civ];
    }

    /// <summary>Stable, read-only explanation of the transistor target selector for diagnostic traces.</summary>
    internal string ModernTransistorTargetDiagnostic(int civ)
    {
        if (!ModernChain) return "chain_off";
        if ((uint)civ >= (uint)CivilizationCount) return "invalid_civ";
        if (!Done(civ, "MEC-13")) return "needs_MEC-13";
        if (!Done(civ, "INQ-18")) return "needs_INQ-18";
        if (CivWorksCount(civ, IronStructure.ComputingCenter) > 0) return "center_exists";
        // The trace queries ModernTransistorProducerFor first; do not refresh from diagnostics, which must not mutate simulation state.
        bool sharedStone = false;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ && !IsFreeFolk(settlement) &&
                (Stock(settlement, (int)Good.Stone) > Fix64.Zero || ModernSilicaStoneInReach(settlement)))
            {
                sharedStone = true;
                break;
            }
        if (_modernTransistorReceiverSettlement[civ] < 0) return "no_transistor_build_target";
        var reasons = new List<string>();
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || IsFreeFolk(s)) continue;
            int pop = Population(s.Id);
            int factories = FactoryCount(s);
            Fix64 coverage = FactoryCoverage(s);
            bool localStone = Stock(s, (int)Good.Stone) > Fix64.Zero;
            bool reachableStone = ModernSilicaStoneInReach(s);
            var blocked = new List<string>();
            if (pop == 0) blocked.Add("empty");
            if (factories == 0) blocked.Add("no_factory");
            if (coverage <= Fix64.Zero) blocked.Add("unpowered");
            if (!localStone && !reachableStone && !sharedStone) blocked.Add("no_silica_stone_in_civ");
            reasons.Add($"{s.Id}:{(blocked.Count == 0 ? "eligible" : string.Join("+", blocked))}:p{pop}:f{factories}:g{coverage.ToDoubleForDisplay().ToString("F3", CultureInfo.InvariantCulture)}:stone{Stock(s, (int)Good.Stone).ToDoubleForDisplay().ToString("F2", CultureInfo.InvariantCulture)}");
        }
        return _modernTransistorProducerSettlement[civ] >= 0
            ? $"producer={_modernTransistorProducerSettlement[civ]};receiver={_modernTransistorReceiverSettlement[civ]}"
            : $"no_producer;receiver={_modernTransistorReceiverSettlement[civ]};candidates={string.Join("|", reasons)}";
    }

    private bool ModernTransistorInputsWanted(SettlementState s)
    {
        EnsureModernTransistorTargetCapacity();
        int civ = s.Civilization;
        RefreshModernTransistorTarget(civ);
        return ModernChain && (uint)civ < (uint)_modernTransistorProducerSettlement.Length &&
            _modernTransistorProducerSettlement[civ] == s.Id && _modernTransistorReceiverSettlement[civ] >= 0 &&
            ModernTransistorNeedRemaining(civ) > Fix64.Zero;
    }

    private Fix64 ModernCivilizationTransistorStock(int civ)
    {
        Fix64 stock = Fix64.Zero;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ && !IsFreeFolk(settlement)) stock += ModernStock(settlement, ModernGood.Transistor);
        return stock;
    }

    private Fix64 ModernTransistorNeedRemaining(int civ)
        => ModernChain && (uint)civ < (uint)CivilizationCount &&
            CivWorksCount(civ, IronStructure.ComputingCenter) == 0
            ? Fix64.Max(Fix64.Zero,
                ModernComputingTransistorNeed(IronSpecs[(int)IronStructure.ComputingCenter]) - ModernCivilizationTransistorStock(civ))
            : Fix64.Zero;

    private void EnsureModernBuildBlockTargetCapacity()
    {
        if (_modernBuildBlockReceiverSettlement.Length == CivilizationCount) return;
        _modernBuildBlockReceiverSettlement = new int[CivilizationCount];
        _modernBuildBlockProducerSettlement = new int[CivilizationCount];
        _modernBuildBlockTargetSeason = new int[CivilizationCount];
        Array.Fill(_modernBuildBlockReceiverSettlement, -1);
        Array.Fill(_modernBuildBlockProducerSettlement, -1);
        Array.Fill(_modernBuildBlockTargetSeason, -1);
    }

    private Fix64 ModernQuarryStoneInReach(SettlementState s)
    {
        Fix64 available = Fix64.Zero;
        foreach (int tile in ReachTiles(s.SiteTile, 8))
            if (!IsRivalTile(s.Civilization, tile)) available += _stoneStock[tile];
        return available;
    }

    private void RefreshModernBuildBlockTarget(int civ)
    {
        EnsureModernBuildBlockTargetCapacity();
        if ((uint)civ >= (uint)CivilizationCount) return;
        int season = checked((int)_seasonsCompleted);
        if (_modernBuildBlockTargetSeason[civ] == season) return;
        _modernBuildBlockTargetSeason[civ] = season;
        _modernBuildBlockReceiverSettlement[civ] = -1;
        _modernBuildBlockProducerSettlement[civ] = -1;
        if (!ModernChain || !Done(civ, "MIN-03")) return;

        int blockSlot = MetalSlot(MetalGood.Block);
        var target = ModernBuildMaterialPriority(civ, blockSlot);
        if (target is not { } selected || selected.Spec.Name != "computing_center") return;
        SettlementState receiver = selected.Settlement;
        Fix64 need = Fix64.Max(Fix64.Zero,
            ModernBuildMaterialNeed(receiver, selected.Spec, blockSlot) - Stock(receiver, blockSlot));
        if (need <= Fix64.Zero) return;

        SettlementState? producer = null;
        Fix64 bestStone = Fix64.Zero;
        Fix64 receiverStone = ModernQuarryStoneInReach(receiver);
        if (receiver.Metal is not null && receiverStone > Fix64.Zero)
        {
            producer = receiver;
        }
        else
        {
            foreach (SettlementState candidate in _settlements)
            {
                if (candidate.Civilization != civ || candidate.Metal is null || IsFreeFolk(candidate) || Population(candidate.Id) == 0) continue;
                Fix64 stone = ModernQuarryStoneInReach(candidate);
                if (stone <= bestStone) continue;
                producer = candidate;
                bestStone = stone;
            }
        }
        if (producer is null) return;
        _modernBuildBlockReceiverSettlement[civ] = receiver.Id;
        _modernBuildBlockProducerSettlement[civ] = producer.Id;
    }

    private int ModernBuildBlockProducerFor(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return -1;
        RefreshModernBuildBlockTarget(civ);
        return _modernBuildBlockProducerSettlement[civ];
    }

    private int ModernBuildBlockReceiverFor(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return -1;
        RefreshModernBuildBlockTarget(civ);
        return _modernBuildBlockReceiverSettlement[civ];
    }

    private void EnsureModernAluminiumTargetCapacity()
    {
        if (_modernAluminiumProducerSettlement.Length == CivilizationCount) return;
        _modernAluminiumProducerSettlement = new int[CivilizationCount];
        _modernAluminiumTargetSeason = new int[CivilizationCount];
        _modernAluminiumReceiverSettlement = new int[CivilizationCount];
        _modernAluminiumTargetStructure = new int[CivilizationCount];
        _modernAluminiumTargetIsAlloy = new bool[CivilizationCount];
        Array.Fill(_modernAluminiumProducerSettlement, -1);
        Array.Fill(_modernAluminiumTargetSeason, -1);
        Array.Fill(_modernAluminiumReceiverSettlement, -1);
        Array.Fill(_modernAluminiumTargetStructure, -1);
    }

    private void EnsureModernMaterialExportTargetCapacity()
    {
        if (_modernAluminiumExportProducerSettlement.Length == CivilizationCount) return;
        _modernAluminiumExportProducerSettlement = new int[CivilizationCount];
        _modernAlloyExportProducerSettlement = new int[CivilizationCount];
        _modernMaterialExportTargetSeason = new int[CivilizationCount];
        Array.Fill(_modernAluminiumExportProducerSettlement, -1);
        Array.Fill(_modernAlloyExportProducerSettlement, -1);
        Array.Fill(_modernMaterialExportTargetSeason, -1);
    }

    /// <summary>Assigns one powered, bauxite-reachable factory to supply each active outbound Modern material Compact.</summary>
    private void RefreshModernMaterialExportTargets(int civ)
    {
        EnsureModernMaterialExportTargetCapacity();
        int season = checked((int)_seasonsCompleted);
        if ((uint)civ >= (uint)CivilizationCount || _modernMaterialExportTargetSeason[civ] == season) return;
        _modernMaterialExportTargetSeason[civ] = season;
        _modernAluminiumExportProducerSettlement[civ] = -1;
        _modernAlloyExportProducerSettlement[civ] = -1;
        if (!ModernChain || !Done(civ, "MET-16")) return;

        bool wantsAluminium = (TradeRoutes?.ModernExportReserve(civ, "G-ALUMINIUM") ?? Fix64.Zero) > Fix64.Zero;
        bool wantsAlloy = Done(civ, "MET-17") &&
            (TradeRoutes?.ModernExportReserve(civ, "G-ALLOY") ?? Fix64.Zero) > Fix64.Zero;
        if (!wantsAluminium && !wantsAlloy) return;

        SettlementState? best = null;
        Fix64 bestCoverage = Fix64.Zero;
        int bestPopulation = 0;
        foreach (SettlementState candidate in _settlements)
        {
            if (candidate.Civilization != civ || IsFreeFolk(candidate) || Population(candidate.Id) == 0 ||
                FactoryCount(candidate) == 0 || !ModernBauxiteDepositInReach(candidate)) continue;
            Fix64 coverage = FactoryCoverage(candidate);
            if (coverage <= Fix64.Zero) continue;
            int population = Population(candidate.Id);
            if (best is null || coverage > bestCoverage ||
                (coverage == bestCoverage && (population > bestPopulation ||
                    (population == bestPopulation && candidate.Id < best.Id))))
            {
                best = candidate;
                bestCoverage = coverage;
                bestPopulation = population;
            }
        }
        if (best is null) return;
        if (wantsAluminium) _modernAluminiumExportProducerSettlement[civ] = best.Id;
        if (wantsAlloy) _modernAlloyExportProducerSettlement[civ] = best.Id;
    }

    private Fix64 ModernExportReserve(int civ, ModernGood good)
        => TradeRoutes?.ModernExportReserve(civ, ModernGoodId(good)) ?? Fix64.Zero;

    /// <summary>
    /// Selects a powered factory with local bauxite to make the aluminium needed by the civilization's highest-priority
    /// Modern construction. The finished aluminium is pooled through the existing construction-material router.
    /// </summary>
    private void RefreshModernAluminiumTarget(int civ)
    {
        EnsureModernAluminiumTargetCapacity();
        int season = checked((int)_seasonsCompleted);
        if ((uint)civ >= (uint)CivilizationCount || _modernAluminiumTargetSeason[civ] == season) return;
        _modernAluminiumTargetSeason[civ] = season;
        _modernAluminiumProducerSettlement[civ] = -1;
        _modernAluminiumReceiverSettlement[civ] = -1;
        _modernAluminiumTargetStructure[civ] = -1;
        _modernAluminiumTargetIsAlloy[civ] = false;
        if (!ModernChain || !Done(civ, "MET-16")) return;

        var target = ModernAluminiumConstructionTarget(civ);
        if (target is not { } selected) return;
        SettlementState receiver = selected.Settlement;
        int structure = -1;
        for (int i = 0; i < IronSpecs.Length; i++)
            if (IronSpecs[i].Name == selected.Spec.Name) { structure = i; break; }
        if (structure < 0) return;
        _modernAluminiumReceiverSettlement[civ] = receiver.Id;
        _modernAluminiumTargetStructure[civ] = structure;
        _modernAluminiumTargetIsAlloy[civ] = selected.IsAlloy;
        Fix64 need = ModernAluminiumNeedRemaining(civ);
        if (need <= Fix64.Zero) return; // Keep the receiver so existing civilization stock can still be routed there.

        SettlementState? best = null;
        Fix64 bestCoverage = Fix64.Zero;
        int bestPopulation = 0;
        foreach (SettlementState candidate in _settlements)
        {
            if (candidate.Civilization != civ || IsFreeFolk(candidate) || Population(candidate.Id) == 0 ||
                FactoryCount(candidate) == 0 || !ModernBauxiteDepositInReach(candidate)) continue;
            Fix64 coverage = FactoryCoverage(candidate);
            if (coverage <= Fix64.Zero) continue;
            int population = Population(candidate.Id);
            if (candidate.Id == receiver.Id)
            {
                best = candidate;
                break;
            }
            if (best is null || coverage > bestCoverage ||
                (coverage == bestCoverage && (population > bestPopulation ||
                    (population == bestPopulation && candidate.Id < best.Id))))
            {
                best = candidate;
                bestCoverage = coverage;
                bestPopulation = population;
            }
        }
        if (best is not null) _modernAluminiumProducerSettlement[civ] = best.Id;
    }

    private Fix64 ModernCivilizationAluminiumStock(int civ)
    {
        Fix64 stock = Fix64.Zero;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ && !IsFreeFolk(settlement)) stock += ModernStock(settlement, ModernGood.Aluminium);
        return stock;
    }

    private Fix64 ModernCivilizationAlloyStock(int civ)
    {
        Fix64 stock = Fix64.Zero;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ && !IsFreeFolk(settlement)) stock += ModernStock(settlement, ModernGood.Alloy);
        return stock;
    }

    private (SettlementState Settlement, IronSpec Spec, bool IsAlloy)? ModernAluminiumConstructionTarget(int civ)
    {
        var direct = ModernBuildMaterialPriority(civ, ModernSlot(ModernGood.Aluminium));
        var alloy = ModernBuildMaterialPriority(civ, ModernSlot(ModernGood.Alloy));
        if (direct is null) return alloy is { } onlyAlloy ? (onlyAlloy.Settlement, onlyAlloy.Spec, true) : null;
        if (alloy is null) return (direct.Value.Settlement, direct.Value.Spec, false);
        return ModernBuildMaterialPriorityRank(civ, direct.Value.Spec.Name) <= ModernBuildMaterialPriorityRank(civ, alloy.Value.Spec.Name)
            ? (direct.Value.Settlement, direct.Value.Spec, false)
            : (alloy.Value.Settlement, alloy.Value.Spec, true);
    }

    private Fix64 ModernAluminiumTargetDemand(int civ)
    {
        if ((uint)civ >= (uint)_modernAluminiumReceiverSettlement.Length) return Fix64.Zero;
        int settlementId = _modernAluminiumReceiverSettlement[civ];
        int structure = _modernAluminiumTargetStructure[civ];
        if (settlementId < 0 || (uint)structure >= (uint)IronSpecs.Length) return Fix64.Zero;
        SettlementState receiver = _settlements[settlementId];
        IronSpec spec = IronSpecs[structure];
        if (!_modernAluminiumTargetIsAlloy[civ])
            return ModernBuildMaterialNeed(receiver, spec, ModernSlot(ModernGood.Aluminium));
        Fix64 alloyDeficit = Fix64.Max(Fix64.Zero,
            ModernBuildMaterialNeed(receiver, spec, ModernSlot(ModernGood.Alloy)) - ModernCivilizationAlloyStock(civ));
        return alloyDeficit * Fix64.Parse("0.2");
    }

    private Fix64 ModernAlloyTargetDemand(int civ)
    {
        if ((uint)civ >= (uint)_modernAluminiumReceiverSettlement.Length || !_modernAluminiumTargetIsAlloy[civ]) return Fix64.Zero;
        int settlementId = _modernAluminiumReceiverSettlement[civ];
        int structure = _modernAluminiumTargetStructure[civ];
        if (settlementId < 0 || (uint)structure >= (uint)IronSpecs.Length) return Fix64.Zero;
        return ModernBuildMaterialNeed(_settlements[settlementId], IronSpecs[structure], ModernSlot(ModernGood.Alloy));
    }

    /// <summary>Splits an active construction reserve across civilization stock and leaves its unmet amount at the target town for imports.</summary>
    private Fix64 ModernConstructionTradeNeed(SettlementState settlement, ModernGood good)
    {
        int civ = settlement.Civilization;
        RefreshModernAluminiumTarget(civ);
        int receiver = _modernAluminiumReceiverSettlement[civ];
        if (receiver < 0) return Fix64.Zero;
        Fix64 required = good == ModernGood.Aluminium ? ModernAluminiumTargetDemand(civ) : ModernAlloyTargetDemand(civ);
        if (required <= Fix64.Zero) return Fix64.Zero;

        Fix64 totalStock = good == ModernGood.Aluminium
            ? ModernCivilizationAluminiumStock(civ)
            : ModernCivilizationAlloyStock(civ);
        Fix64 earlierStock = Fix64.Zero;
        foreach (SettlementState other in _settlements)
        {
            if (other.Civilization != civ || IsFreeFolk(other) || other.Id >= settlement.Id) continue;
            earlierStock += ModernStock(other, good);
        }
        Fix64 localStock = ModernStock(settlement, good);
        Fix64 protectedLocal = Fix64.Min(localStock, Fix64.Max(Fix64.Zero, required - earlierStock));
        Fix64 unmet = Fix64.Max(Fix64.Zero, required - totalStock);
        return protectedLocal + (settlement.Id == receiver ? unmet : Fix64.Zero);
    }

    private Fix64 ModernAluminiumNeedRemaining(int civ)
    {
        if (!ModernChain) return Fix64.Zero;
        return Fix64.Max(Fix64.Zero, ModernAluminiumTargetDemand(civ) - ModernCivilizationAluminiumStock(civ));
    }

    /// <summary>Whether an active Modern build has an aluminium deficit that can be met by an external Compact.</summary>
    internal bool NeedsModernAluminiumImport(int civ)
    {
        if (!ModernChain || !Done(civ, "MET-16")) return false;
        RefreshModernAluminiumTarget(civ);
        return !_modernAluminiumTargetIsAlloy[civ] && ModernAluminiumNeedRemaining(civ) > Fix64.Zero;
    }

    /// <summary>Whether an active alloy-using Modern build lacks alloy and has no local powered aluminium supply chain.</summary>
    internal bool NeedsModernAlloyImport(int civ)
    {
        if (!ModernChain || !Done(civ, "MET-17")) return false;
        RefreshModernAluminiumTarget(civ);
        return _modernAluminiumTargetIsAlloy[civ] &&
            ModernAlloyTargetDemand(civ) > ModernCivilizationAlloyStock(civ);
    }

    private bool ModernSilicaStoneInReach(SettlementState s)
    {
        // Silicon feedstock follows the existing eight-tile quarry reach rather than the three-tile hand-gather radius.
        foreach (int tile in ReachTiles(s.SiteTile, 8))
            if (!IsRivalTile(s.Civilization, tile) && _stoneStock[tile] > Fix64.Zero) return true;
        return false;
    }

    private Fix64 ModernSilicaStoneAvailable(SettlementState s)
    {
        Fix64 available = Stock(s, (int)Good.Stone);
        var visited = new bool[_world.TileCount];
        foreach (SettlementState quarryTown in _settlements)
        {
            if (quarryTown.Civilization != s.Civilization || IsFreeFolk(quarryTown)) continue;
            foreach (int tile in ReachTiles(quarryTown.SiteTile, 8))
            {
                if (visited[tile]) continue;
                visited[tile] = true;
                if (!IsRivalTile(s.Civilization, tile)) available += _stoneStock[tile];
            }
        }
        return available;
    }

    private bool ModernPoweredSilicaProducerAvailable(int civ)
    {
        if (!ModernChain || !Done(civ, "CER-14") || !Done(civ, "INQ-18")) return false;
        bool sharedSilicaFeedstock = false;
        foreach (SettlementState quarryTown in _settlements)
            if (quarryTown.Civilization == civ && !IsFreeFolk(quarryTown) &&
                (Stock(quarryTown, (int)Good.Stone) > Fix64.Zero || ModernSilicaStoneInReach(quarryTown)))
            {
                sharedSilicaFeedstock = true;
                break;
            }
        foreach (SettlementState candidate in _settlements)
        {
            if (candidate.Civilization != civ || IsFreeFolk(candidate) || Population(candidate.Id) == 0 ||
                FactoryCount(candidate) == 0 || FactoryCoverage(candidate) <= Fix64.Zero) continue;
            if (ModernStock(candidate, ModernGood.Silicon) > Fix64.Zero ||
                Stock(candidate, (int)Good.Stone) > Fix64.Zero || ModernSilicaStoneInReach(candidate) ||
                sharedSilicaFeedstock) return true;
        }
        return false;
    }

    private Fix64 ModernGlassStoneNeed(SettlementState s)
    {
        int civ = s.Civilization;
        if (!ModernChain || (uint)civ >= (uint)_modernGlassBuildProducerSettlement.Length ||
            _modernGlassBuildProducerSettlement[civ] != s.Id || _modernGlassBuildTargetNeed[civ] <= Fix64.Zero) return Fix64.Zero;
        Fix64 glassNeed = _modernGlassBuildTargetNeed[civ];
        Fix64 limeNeed = Fix64.Max(Fix64.Zero, glassNeed / 5 - Stock(s, MetalSlot(MetalGood.Lime)));
        return glassNeed / 2 + limeNeed;
    }

    private bool ModernGlassStoneInReach(SettlementState s)
    {
        foreach (int tile in ReachTiles(s.SiteTile, 8))
            if (!IsRivalTile(s.Civilization, tile) && _stoneStock[tile] > Fix64.Zero) return true;
        return false;
    }

    private int OilWellCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.OilWell) : 0;
    private int RefineryCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.Refinery) : 0;

    private int ModernOilOperators(SettlementState s)
    {
        int available = Math.Max(0, OperatorsHeld(s) - PowerStationCount(s) - HydroDamCount(s) - NuclearReactorCount(s));
        return Math.Min(OilWellCount(s), available);
    }

    private int ModernRefineryOperators(SettlementState s)
    {
        int available = Math.Max(0, OperatorsHeld(s) - PowerStationCount(s) - HydroDamCount(s) - NuclearReactorCount(s) - OilWellCount(s));
        return Math.Min(RefineryCount(s), available);
    }

    private bool HasOilSeepEvidenceNear(int tile)
    {
        if (_modernOilSeepTiles is null)
        {
            var clues = new List<int>();
            for (int clue = 0; clue < _world.TileCount; clue++)
                if (_world.SurfaceEvidenceAt(clue) == SurfaceEvidence.OilSeep) clues.Add(clue);
            _modernOilSeepTiles = clues.ToArray();
        }
        foreach (int clue in _modernOilSeepTiles)
            if (HexGrid.Distance(tile, clue, _world.Width) <= 10) return true;
        return false;
    }

    private int[] ModernOilSeepDepositTiles()
    {
        if (_modernOilSeepDepositTiles is not null) return _modernOilSeepDepositTiles;
        var candidates = new List<int>();
        for (int tile = 0; tile < _world.TileCount; tile++)
        {
            WorldDeposit deposit = _world.Deposit(tile);
            if (deposit.Kind == DepositKind.Oil && deposit.Depth == 3 && HasOilSeepEvidenceNear(tile)) candidates.Add(tile);
        }
        _modernOilSeepDepositTiles = candidates.ToArray();
        return _modernOilSeepDepositTiles;
    }

    /// <summary>Read-only oil-field ownership and mining-reach summary for the Modern live-match diagnostic.</summary>
    internal string ModernOilReachFor(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return "inactive";
        int[] candidates = ModernOilSeepDepositTiles();
        var reachable = new bool[_world.TileCount];
        int eligibleTowns = 0;
        foreach (SettlementState settlement in _settlements)
        {
            if (settlement.Civilization != civ || IsFreeFolk(settlement) || Population(settlement.Id) == 0) continue;
            if (ModernOilDepositInReach(settlement)) eligibleTowns++;
            int reach = MiningReach(civ, settlement.SiteTile);
            foreach (int tile in candidates)
                if (_ore[tile] > Fix64.Zero && HexGrid.Distance(settlement.SiteTile, tile, _world.Width) <= reach) reachable[tile] = true;
        }
        int reachableCount = 0, ownedReach = 0, neutralReach = 0, rivalReach = 0;
        for (int tile = 0; tile < reachable.Length; tile++)
        {
            if (!reachable[tile]) continue;
            reachableCount++;
            if (IsOwnTile(civ, tile) && !IsRivalTile(civ, tile)) ownedReach++;
            else if (IsRivalTile(civ, tile)) rivalReach++;
            else neutralReach++;
        }
        int ownedAnywhere = 0;
        foreach (int tile in candidates)
            if (_ore[tile] > Fix64.Zero && IsOwnTile(civ, tile) && !IsRivalTile(civ, tile)) ownedAnywhere++;
        return $"tech={Done(civ, "MIN-13")};seepFields={candidates.Length};owned={ownedAnywhere};reachable={reachableCount};" +
               $"reachableOwned={ownedReach};reachableNeutral={neutralReach};reachableRival={rivalReach};eligibleTowns={eligibleTowns}";
    }

    private bool ModernOilDepositWorkable(int civ, int tile)
    {
        WorldDeposit deposit = _world.Deposit(tile);
        return ModernChain && Done(civ, "MIN-13") && deposit.Kind == DepositKind.Oil &&
               deposit.Depth == 3 && _ore[tile] > Fix64.Zero && IsOwnTile(civ, tile) && !IsRivalTile(civ, tile) &&
               HasOilSeepEvidenceNear(tile);
    }

    private bool ModernOilDepositInReach(SettlementState s)
    {
        if (!ModernChain || !Done(s.Civilization, "MIN-13")) return false;
        foreach (int tile in ReachTiles(s.SiteTile, MiningReach(s.Civilization, s.SiteTile)))
            if (ModernOilDepositWorkable(s.Civilization, tile)) return true;
        return false;
    }

    private bool ModernOilCanBeProduced(SettlementState s)
        => ModernOilDepositInReach(s) && ModernOilOperators(s) > 0;

    private bool ModernRefineryRunning(SettlementState s)
        => ModernChain && Done(s.Civilization, "MIN-13") && RefineryCount(s) > 0 && ModernRefineryOperators(s) > 0;

    private bool ModernPowerFuelObtainable(SettlementState s)
        => ModernPowerFuelSupplyExists(s.Civilization);

    private bool ModernOilWellWanted(SettlementState s)
    {
        if (!ModernOilDepositInReach(s) || OilWellCount(s) != 0) return false;
        int wellKind = (int)IronStructure.OilWell;
        bool projectAtSite = s.Metal is { } metal &&
            (metal.IronBuildKind == wellKind ||
             metal.IronShelf is { } shelf && (uint)wellKind < (uint)shelf.Length && shelf[wellKind] > Fix64.Zero);
        if (projectAtSite) return true;
        int civilizationWells = CivModernStructureSlotsInUse(s.Civilization, IronStructure.OilWell);
        int civilizationRefineries = CivWorksCount(s.Civilization, IronStructure.Refinery);
        // Finish one well/refinery pair before opening more well sites. Otherwise the per-town plan can
        // scatter all three wells across the realm while none can refine the crude they pump.
        return civilizationWells < MaxModernOilWells && civilizationWells <= civilizationRefineries;
    }

    /// <summary>Counts completed works and active or shelved projects reserving a civilization-wide Modern structure cap.</summary>
    private int CivModernStructureSlotsInUse(int civ, IronStructure structure, int excludedSettlement = -1)
    {
        int kind = (int)structure;
        int count = CivWorksCount(civ, structure);
        foreach (SettlementState settlement in _settlements)
        {
            if (settlement.Civilization != civ || settlement.Id == excludedSettlement || settlement.Metal is not { } metal) continue;
            bool active = metal.IronBuildKind == kind;
            bool shelved = metal.IronShelf is { } shelf && (uint)kind < (uint)shelf.Length && shelf[kind] > Fix64.Zero;
            if (!(active || shelved) || !IronBuildFeasible(settlement, structure)) continue;
            count++;
        }
        return count;
    }

    /// <summary>Counts completed centers, active feasible projects, and shelved projects that still have a local researcher to resume.</summary>
    private int CivModernComputingCenterSlotsInUse(int civ, int excludedSettlement = -1)
    {
        const IronStructure structure = IronStructure.ComputingCenter;
        int kind = (int)structure;
        int count = CivWorksCount(civ, structure);
        foreach (SettlementState settlement in _settlements)
        {
            if (settlement.Civilization != civ || settlement.Id == excludedSettlement || settlement.Metal is not { } metal) continue;
            bool active = metal.IronBuildKind == kind;
            bool shelved = metal.IronShelf is { } shelf && (uint)kind < (uint)shelf.Length && shelf[kind] > Fix64.Zero;
            if (!(active || shelved)) continue;
            if (!ModernComputingCenterSiteGate(settlement).Open) continue;
            if (active || ResearcherHeadsAt(settlement.Id) > 0) count++;
        }
        return count;
    }

    private bool ModernRefineryWanted(SettlementState s)
        => ModernChain && OilWellCount(s) > 0 && RefineryCount(s) == 0 &&
           CivWorksCount(s.Civilization, IronStructure.Refinery) < MaxModernRefineries;

    private bool ModernOilFuelWanted(SettlementState s)
    {
        if (!ModernChain || RefineryCount(s) == 0 || !ModernRefineryRunning(s) || OilWellCount(s) == 0) return false;
        int capital = CapitalOf(s.Civilization);
        int stations = capital >= 0 ? PowerStationCount(_settlements[capital]) : 0;
        int target = stations > 0 ? 20 * stations : 10;
        return ModernStock(s, ModernGood.Fuel) < Fix64.FromInt(target);
    }

    private void ModernOilWants(SettlementState s, MetalPlan plan)
    {
        if (!ModernOilFuelWanted(s)) return;
        int capital = CapitalOf(s.Civilization);
        int stations = capital >= 0 ? PowerStationCount(_settlements[capital]) : 0;
        int target = stations > 0 ? 20 * stations : 10;
        int slot = ModernSlot(ModernGood.Fuel);
        plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.FromInt(target));
    }

    /// <summary>Move refined fuel to the capital's starter or power-station buffer before the next grid dispatch.</summary>
    private Fix64 ShareModernStationFuel(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return Fix64.Zero;
        int capital = CapitalOf(civ);
        if (capital < 0) return Fix64.Zero;
        SettlementState receiver = _settlements[capital];
        int stations = PowerStationCount(receiver);
        int target = stations > 0 ? 20 * stations : 10;

        int slot = ModernSlot(ModernGood.Fuel);
        Fix64 need = Fix64.Max(Fix64.Zero, Fix64.FromInt(target) - ModernStock(receiver, ModernGood.Fuel));
        Fix64 moved = Fix64.Zero;
        for (int i = 0; i < _settlements.Count && need > Fix64.Zero; i++)
        {
            SettlementState donor = _settlements[i];
            if (donor.Id == capital || donor.Civilization != civ || IsFreeFolk(donor)) continue;

            // Leave one season of local vehicle fuel in each town that has Modern transport or farming enabled.
            Fix64 reserve = Fix64.Zero;
            if (StaffedAirfieldCount(donor) > 0 || Done(civ, "TRN-13")) reserve += Fix64.One;
            if (Done(civ, "AGR-14") && donor.FieldTiles.Count > 0) reserve += Fix64.One;
            Fix64 surplus = Fix64.Max(Fix64.Zero, ModernStock(donor, ModernGood.Fuel) - reserve);
            Fix64 take = Fix64.Min(need, surplus);
            if (take <= Fix64.Zero) continue;
            AddStock(donor, slot, -take);
            AddStock(receiver, slot, take);
            RecordSupplyTransfer(donor.Id, receiver.Id, ModernGoodId(ModernGood.Fuel), take);
            moved += take;
            need -= take;
        }
        RecordModernFlow(civ, ModernFlowKind.StationFuelTransferred, moved);
        return moved;
    }

    /// <summary>Coal a non-capital settlement must retain for its own existing engines, heating and industrial works.</summary>
    private Fix64 ModernStationCoalLocalReserve(SettlementState settlement, int reserveSeasons)
    {
        int engines = EngineCount(settlement);
        Fix64 reserve = Fix64.Zero;
        if (engines > 0 && Done(settlement.Civilization, "NRG-06"))
            reserve += WattCount(settlement) == 0
                ? Fix64.FromInt(engines * EngineUnitsPerEngine * reserveSeasons) * EngineCoalPerUnit
                : EngineCoalFor(settlement, AtmosphericCount(settlement), WattCount(settlement)) * reserveSeasons;
        reserve += CoalHeatNeed(settlement, winter: true) * reserveSeasons;

        if (IndustryChain)
        {
            (int puddling, int converters, _) = MillsRunning(settlement);
            int works = puddling + converters;
            if (works > 0 && Done(settlement.Civilization, "MET-14"))
                reserve = Fix64.Max(reserve, Fix64.FromInt(20 * works));
            if (Done(settlement.Civilization, "SEA-14") &&
                (CoalingStationCount(settlement) > 0 || IronWorksCount(settlement, IronStructure.Harbor) > 0))
                reserve = Fix64.Max(reserve, Fix64.FromInt(8));
        }
        return reserve;
    }

    /// <summary>Pool surplus coal into the capital's two-season buffer for staffed, grid-connected power stations.</summary>
    private Fix64 ShareModernStationCoal(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return Fix64.Zero;
        int capital = CapitalOf(civ);
        if (capital < 0) return Fix64.Zero;
        SettlementState receiver = _settlements[capital];
        int staffedStations = 0;
        foreach (SettlementState settlement in _settlements)
        {
            if (settlement.Civilization != civ || !ModernGridConnected(settlement)) continue;
            staffedStations += Math.Min(PowerStationCount(settlement), OperatorsHeld(settlement));
        }
        if (staffedStations <= 0) return Fix64.Zero;
        int slot = DiscoverySlot(DiscoveryGood.Coal);
        Fix64 target = ModernStationCoalPerSeason * Fix64.FromInt(staffedStations * 2);
        Fix64 oneSeasonStationFuel = ModernStationCoalPerSeason * Fix64.FromInt(staffedStations);
        Fix64 capitalStationFuel = Stock(receiver, slot) + ModernStock(receiver, ModernGood.Fuel);
        bool emergencyBuffer = staffedStations > 0 &&
            ModernGridDemandAtSource(civ) > Fix64.Zero && capitalStationFuel < oneSeasonStationFuel &&
            receiver.ModernGridCoverage < Fix64.One;
        Fix64 need = Fix64.Max(Fix64.Zero, target - Stock(receiver, slot) -
            (emergencyBuffer ? ModernStock(receiver, ModernGood.Fuel) : Fix64.Zero));
        // When a staffed, undercovered grid is about to run dry, relax only local heating/engine buffers from two seasons to one.
        // The industrial reserve below remains unchanged; existing capital fuel counts toward this emergency coal top-up.
        int localReserveSeasons = emergencyBuffer ? 1 : 2;
        Fix64 moved = Fix64.Zero;
        for (int i = 0; i < _settlements.Count && need > Fix64.Zero; i++)
        {
            SettlementState donor = _settlements[i];
            if (donor.Id == capital || donor.Civilization != civ || IsFreeFolk(donor)) continue;
            Fix64 surplus = Fix64.Max(Fix64.Zero,
                Stock(donor, slot) - ModernStationCoalLocalReserve(donor, localReserveSeasons));
            Fix64 take = Fix64.Min(need, surplus);
            if (take <= Fix64.Zero) continue;
            AddStock(donor, slot, -take);
            AddStock(receiver, slot, take);
            RecordSupplyTransfer(donor.Id, receiver.Id, "G-COAL", take);
            moved += take;
            need -= take;
        }
        return moved;
    }

    /// <summary>Bounded local buffers for Modern manufactured goods; recipe expansion supplies the raw inputs.</summary>
    private void ModernGoodsWants(SettlementState s, MetalPlan plan)
    {
        if (!ModernChain) return;
        int civ = s.Civilization;
        RefreshModernTransistorTarget(civ);
        RefreshModernAluminiumTarget(civ);
        RefreshModernMaterialExportTargets(civ);
        int blockSlot = MetalSlot(MetalGood.Block);
        int blockReceiver = ModernBuildBlockReceiverFor(civ);
        if (blockReceiver >= 0 && ModernBuildBlockProducerFor(civ) == s.Id)
        {
            SettlementState receiver = _settlements[blockReceiver];
            IronSpec centerSpec = IronSpecs[(int)IronStructure.ComputingCenter];
            Fix64 blockNeed = Fix64.Max(Fix64.Zero,
                ModernBuildMaterialNeed(receiver, centerSpec, blockSlot) - Stock(receiver, blockSlot));
            plan.Terminal[blockSlot] = Fix64.Max(plan.Terminal[blockSlot], Stock(s, blockSlot) + blockNeed);
        }
        Fix64 buffer = Fix64.FromInt(Math.Max(1, (Population(s.Id) + 19) / 20));
        if (Done(civ, "CHM-13"))
        {
            int slot = ModernSlot(ModernGood.Plastic);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], buffer);
        }
        if (Done(civ, "MEC-12") && FactoryCoverage(s) > Fix64.Zero)
        {
            int slot = ModernSlot(ModernGood.ConsumerGoods);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], buffer);
        }
        if (Done(civ, "MET-17") && FactoryCoverage(s) > Fix64.Zero)
        {
            int slot = ModernSlot(ModernGood.Alloy);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.FromInt(Math.Max(1, Population(s.Id) / 40)));
        }
        if (ModernArcFurnaceCount(s) > 0)
        {
            int slot = ModernSlot(ModernGood.Scrap);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.FromInt(8 * ModernArcFurnaceCount(s)));
        }
        if (Done(civ, "MET-17") && FactoryCoverage(s) > Fix64.Zero && ModernStock(s, ModernGood.Warhead) > Fix64.Zero)
        {
            int slot = ModernSlot(ModernGood.Alloy);
            Fix64 upkeepFactor = ModernWarheadUpkeepFactor?.Invoke(civ) ?? Fix64.One;
            Fix64 upkeepBuffer = ModernStock(s, ModernGood.Alloy) + ModernStock(s, ModernGood.Warhead) * upkeepFactor;
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], upkeepBuffer);
        }
        if (s.Id == CapitalOf(civ) && ModernReactorWanted(civ))
        {
            int slot = ModernSlot(ModernGood.Alloy);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], ModernReactorAlloyNeed(IronSpecs[(int)IronStructure.NuclearReactor]));
        }
        if (ModernHighwayWanted(s))
        {
            int slot = IndustrySlot(IndustryGood.Cement);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], ModernHighwayCementNeed(s, IronSpecs[(int)IronStructure.Highway]));
        }
        if (ModernAirfieldWanted(s))
        {
            int slot = IndustrySlot(IndustryGood.Cement);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.FromInt(20));
        }
        if (_modernTransistorProducerSettlement[civ] == s.Id && _modernTransistorReceiverSettlement[civ] >= 0)
        {
            int slot = ModernSlot(ModernGood.Transistor);
            Fix64 remaining = ModernTransistorNeedRemaining(civ);
            if (remaining > Fix64.Zero)
            {
                plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Stock(s, slot) + remaining);
                int siliconSlot = ModernSlot(ModernGood.Silicon);
                Fix64 siliconNeed = remaining * Fix64.Parse("0.025");
                plan.Terminal[siliconSlot] = Fix64.Max(plan.Terminal[siliconSlot],
                    ModernStock(s, ModernGood.Silicon) + siliconNeed);
            }
        }
        if ((uint)civ < (uint)_modernAluminiumProducerSettlement.Length && _modernAluminiumProducerSettlement[civ] == s.Id)
        {
            Fix64 remaining = ModernAluminiumNeedRemaining(civ);
            if (remaining > Fix64.Zero)
            {
                int slot = ModernSlot(ModernGood.Aluminium);
                plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], ModernStock(s, ModernGood.Aluminium) + remaining);
            }
        }
        if (_modernAluminiumExportProducerSettlement[civ] == s.Id)
            AddModernExportWant(ModernGood.Aluminium, ModernExportReserve(civ, ModernGood.Aluminium),
                ModernCivilizationAluminiumStock(civ), ModernAluminiumTargetDemand(civ));
        if (_modernAlloyExportProducerSettlement[civ] == s.Id)
            AddModernExportWant(ModernGood.Alloy, ModernExportReserve(civ, ModernGood.Alloy),
                ModernCivilizationAlloyStock(civ), ModernAlloyTargetDemand(civ));

        void AddModernExportWant(ModernGood good, Fix64 reserve, Fix64 civilizationStock, Fix64 constructionNeed)
        {
            Fix64 availableForExport = Fix64.Max(Fix64.Zero, civilizationStock - constructionNeed);
            Fix64 remaining = Fix64.Max(Fix64.Zero, reserve - availableForExport);
            if (remaining <= Fix64.Zero) return;
            int slot = ModernSlot(good);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], ModernStock(s, good) + remaining);
        }
    }

    /// <summary>Draw crude from the nearest owned, seep-signaled field, finite reserve first; wells require one assigned operator each.</summary>
    private Fix64 PumpModernOil(SettlementState s, MetalPlan plan)
    {
        int operators = ModernOilOperators(s);
        if (operators <= 0) return Fix64.Zero;
        int crudeSlot = ModernSlot(ModernGood.Crude);
        Fix64 wanted = Fix64.Max(Fix64.Zero, plan.Want[crudeSlot] - ModernStock(s, ModernGood.Crude));
        Fix64 left = Fix64.Min(wanted, ModernOilWellYield * Fix64.FromInt(operators));
        Fix64 before = left;
        foreach (int tile in ReachTiles(s.SiteTile, MiningReach(s.Civilization, s.SiteTile)))
        {
            if (left <= Fix64.Zero || !ModernOilDepositWorkable(s.Civilization, tile)) continue;
            Fix64 take = Fix64.Min(left, _ore[tile]);
            _ore[tile] -= take;
            left -= take;
        }
        Fix64 pumped = before - left;
        if (pumped > Fix64.Zero)
        {
            AddStock(s, crudeSlot, pumped);
            RecordModernFlow(s.Civilization, ModernFlowKind.CrudePumped, pumped);
        }
        return pumped;
    }

    private Fix64 ModernStock(SettlementState s, ModernGood good) => Stock(s, ModernSlot(good));

    private static bool HasModernGoods(SettlementState s)
    {
        if (s.ModernGoods is not { } goods) return false;
        foreach (Fix64 amount in goods) if (amount != Fix64.Zero) return true;
        return false;
    }

    private void HashModernOilGoods(ref StateHasher hash)
    {
        if (!ModernChain) return;
        bool any = false;
        for (int i = 0; i < _settlements.Count; i++)
        {
            if (!HasModernGoods(_settlements[i])) continue;
            if (!any) { hash.Add(ModernOilHashTag); any = true; }
            hash.Add(i);
            hash.Add(_settlements[i].ModernGoods!);
        }
    }

    private void WriteModernOilGoods(BinaryWriter writer)
    {
        if (!ModernChain) return;
        writer.Write(ModernOilSnapshotMagic);
        int count = 0;
        for (int i = 0; i < _settlements.Count; i++) if (_settlements[i].ModernGoods is not null) count++;
        writer.Write(count);
        for (int i = 0; i < _settlements.Count; i++)
        {
            if (_settlements[i].ModernGoods is not { } goods) continue;
            writer.Write(i);
            WriteFixArray(writer, goods);
        }
    }

    private void ReadModernOilGoods(BinaryReader reader)
    {
        if (!ModernChain) return;
        if (reader.ReadUInt32() != ModernOilSnapshotMagic) throw new InvalidDataException("Modern snapshot has no oil-goods tail.");
        int count = reader.ReadInt32();
        if (count < 0 || count > _settlements.Count) throw new InvalidDataException("Invalid Modern-goods settlement count.");
        int previous = -1;
        for (int n = 0; n < count; n++)
        {
            int index = reader.ReadInt32();
            if (index <= previous || index >= _settlements.Count) throw new InvalidDataException("Invalid Modern-goods settlement index.");
            previous = index;
            var goods = new Fix64[(int)ModernGood.Count];
            int storedLength = reader.ReadInt32();
            // v53-v56 stored crude/fuel; v57-v58 six goods; v59 nine; v60-v61 ten; v62-v67 eleven; v68 adds scrap.
            if (storedLength != 2 && storedLength != 6 && storedLength != 9 && storedLength != 10 && storedLength != 11 && storedLength != (int)ModernGood.Count) throw new InvalidDataException("Invalid Modern-goods array length.");
            for (int i = 0; i < storedLength; i++) goods[i] = Fix64.FromRaw(reader.ReadInt64());
            foreach (Fix64 amount in goods) if (amount < Fix64.Zero) throw new InvalidDataException("Snapshot contains a negative Modern good stock.");
            _settlements[index].ModernGoods = goods;
        }
    }

    /// <summary>Litres of crude oil in a settlement (zero outside Modern).</summary>
    public Fix64 CrudeOilLitres(int settlementIndex)
        => ModernChain && (uint)settlementIndex < (uint)_settlements.Count ? ModernStock(_settlements[settlementIndex], ModernGood.Crude) : Fix64.Zero;

    /// <summary>Litres of refined fuel in a settlement (zero outside Modern).</summary>
    public Fix64 RefinedFuelLitres(int settlementIndex)
        => ModernChain && (uint)settlementIndex < (uint)_settlements.Count ? ModernStock(_settlements[settlementIndex], ModernGood.Fuel) : Fix64.Zero;
}
