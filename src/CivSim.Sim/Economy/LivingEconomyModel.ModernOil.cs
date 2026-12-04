using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>The Modern oil and refined-fuel chain (docs/MVP/42 §5.2, WP-E8-6). State is isolated to Modern saves.</summary>
public sealed partial class LivingEconomyModel
{
    private const int MaxModernOilWells = 3;
    private const int MaxModernRefineries = 3;
    private int[]? _modernOilSeepTiles;

    // Append only: v57 added plastics/silicon/consumer goods; v59 bauxite/aluminium/alloy; v60 transistors; v62 warheads.
    private enum ModernGood : byte { Crude, Fuel, Plastic, Sand, Silicon, ConsumerGoods, Bauxite, Aluminium, Alloy, Transistor, Warhead, Count }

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
        _ => "",
    };

    private static int ModernSlotBase => IndustrySlotBase + (int)IndustryGood.Count;
    private static int ModernSlot(ModernGood good) => ModernSlotBase + (int)good;

    private const uint ModernOilSnapshotMagic = 0x4C49_4F4D; // "MOIL" little-endian
    private const ulong ModernOilHashTag = 0x4D4F_444F_494C_3031; // "MODOIL01"
    private static readonly Fix64 ModernOilWellYield = Fix64.FromInt(5);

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
        => CoalObtainable(s) || ModernStock(s, ModernGood.Fuel) > Fix64.Zero ||
           (OilWellCount(s) > 0 && RefineryCount(s) > 0 && ModernOilDepositInReach(s));

    private bool ModernOilWellWanted(SettlementState s)
        => ModernOilDepositInReach(s) && OilWellCount(s) == 0 && CivWorksCount(s.Civilization, IronStructure.OilWell) < MaxModernOilWells;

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

    /// <summary>Bounded local buffers for Modern manufactured goods; recipe expansion supplies the raw inputs.</summary>
    private void ModernGoodsWants(SettlementState s, MetalPlan plan)
    {
        if (!ModernChain) return;
        int civ = s.Civilization;
        Fix64 buffer = Fix64.FromInt(Math.Max(1, (Population(s.Id) + 19) / 20));
        if (Done(civ, "CER-14") && s.ModernGridCoverage > Fix64.Zero)
        {
            int slot = ModernSlot(ModernGood.Silicon);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], buffer);
        }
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
        if (Done(civ, "MET-17") && FactoryCoverage(s) > Fix64.Zero && ModernStock(s, ModernGood.Warhead) > Fix64.Zero)
        {
            int slot = ModernSlot(ModernGood.Alloy);
            Fix64 upkeepBuffer = ModernStock(s, ModernGood.Alloy) + ModernStock(s, ModernGood.Warhead);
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
        if (Done(civ, "MEC-13") && ResearchLaboratoryCount(s) > 0 &&
            CivWorksCount(civ, IronStructure.ComputingCenter) == 0 && Done(civ, "INQ-18"))
        {
            int slot = ModernSlot(ModernGood.Transistor);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], ModernComputingTransistorNeed(IronSpecs[(int)IronStructure.ComputingCenter]));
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
        if (pumped > Fix64.Zero) AddStock(s, crudeSlot, pumped);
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
            // v53-v56 stored crude/fuel; v57-v58 six goods; v59 nine; v60-v61 ten; v62 adds warheads.
            if (storedLength != 2 && storedLength != 6 && storedLength != 9 && storedLength != 10 && storedLength != (int)ModernGood.Count) throw new InvalidDataException("Invalid Modern-goods array length.");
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
