using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>
/// The first Modern grid slice (docs/MVP/42 §5.1; WP-E8-5). The capital's staffed coal stations feed connected towns through one shared capacity pool.
/// Capacity, fuel and line losses are conserved; short supply is rationed proportionally across connected population. The station input reuses the Industry
/// Watt engine's provisional 30 units per 10 L until an integrated E8 fit is available. Grid state runs only in Modern and has its own snapshot tail.
/// </summary>
public sealed partial class LivingEconomyModel
{
    private const int MaxModernPowerStations = 4;
    private const uint ModernGridSnapshotMagic = 0x4449_5247; // "GRID" little-endian
    private const ulong ModernGridHashTag = 0x4D4F_4447_5249_4431; // "MODGRID1"
    private static readonly Fix64 ModernStationPowerUnits = Fix64.FromInt(30);
    private static readonly Fix64 ModernStationCoalPerSeason = Fix64.FromInt(10);
    private static readonly Fix64 ModernGridUnitsPerResident = Fix64.FromRatio(1, 5);
    private static readonly Fix64 ModernGridLineLoss = Fix64.FromRatio(1, 10);
    private static readonly Fix64 ModernGridInsulatedLoss = Fix64.FromRatio(7, 100);
    private static readonly Fix64 ModernEmissionControlOutput = Fix64.FromRatio(9, 10);

    private int PowerStationCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.PowerStation) : 0;
    private int GridLineCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.GridLine) : 0;

    private int ModernGridLineTiles(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        return capital < 0 || capital == s.Id ? 1 : Math.Max(1, WalkingTiles(_settlements[capital].SiteTile, s.SiteTile));
    }

    private Fix64 ModernGridCopperNeed(SettlementState s, IronSpec spec)
        => ModernChain && spec.Name == "grid_line" ? Fix64.FromRatio(ModernGridLineTiles(s), 10) : Fix64.Zero;

    private Fix64 ModernGridSteelNeed(SettlementState s, IronSpec spec)
        => ModernChain && spec.Name == "grid_line" ? Fix64.FromRatio(ModernGridLineTiles(s), 10) : Fix64.Zero;

    private int OperatorsHeld(SettlementState s)
    {
        int count = 0;
        foreach (FigureState figure in Residents(s.Id)) if (figure.Role == Role.Operator) count++;
        return count;
    }

    private int ModernOperatorsWanted(SettlementState s)
        => ModernChain && Done(s.Civilization, "NRG-09") && CapitalOf(s.Civilization) == s.Id ? PowerStationCount(s) : 0;

    private bool GridLineCut(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id) return false;
        HexGrid.Coordinates(_settlements[capital].SiteTile, _world.Width, out int fx, out int fy);
        HexGrid.Coordinates(s.SiteTile, _world.Width, out int tx, out int ty);
        int steps = Math.Max(1, HexGrid.Distance(_settlements[capital].SiteTile, s.SiteTile, _world.Width));
        for (int k = 0; k <= steps; k++)
        {
            int tile = HexGrid.Index(fx + (tx - fx) * k / steps, fy + (ty - fy) * k / steps, _world.Width, _world.Height);
            if (IsRivalTile(s.Civilization, tile)) return true;
        }
        return false;
    }

    private bool ModernGridConnected(SettlementState s)
    {
        if (!ModernChain || !Done(s.Civilization, "NRG-09") || !IsMember(s, s.Civilization)) return false;
        int capital = CapitalOf(s.Civilization);
        if (capital < 0) return false;
        if (capital == s.Id) return true;
        return GridLineCount(s) > 0 && LandConnected(_settlements[capital].SiteTile, s.SiteTile) &&
               (RiversOnLink(s) == 0 || IronWorksCount(s, IronStructure.Bridge) > 0) && !GridLineCut(s);
    }

    private Fix64 ModernGridWorkFactor(SettlementState s)
        => Fix64.One + Fix64.FromRatio(2, 10) * s.ModernGridCoverage;

    /// <summary>Population-weighted grid Insight multiplier for Commons and role output in the research adapter.</summary>
    internal Fix64 ModernGridInsightFactor(int civ)
    {
        if (!ModernChain) return Fix64.One;
        Fix64 people = Fix64.Zero, covered = Fix64.Zero;
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || !IsMember(s, civ)) continue;
            Fix64 population = Fix64.FromInt(Population(s.Id));
            people += population;
            covered += population * s.ModernGridCoverage;
        }
        return people > Fix64.Zero ? Fix64.One + Fix64.FromRatio(1, 10) * covered / people : Fix64.One;
    }

    /// <summary>Fuel and share of grid load for the last completed season (harness diagnostics and pollution ledger).</summary>
    internal (Fix64 Coverage, Fix64 FuelUsed) ModernGridAt(int settlementIndex)
    {
        if (!ModernChain || (uint)settlementIndex >= (uint)_settlements.Count) return (Fix64.Zero, Fix64.Zero);
        SettlementState s = _settlements[settlementIndex];
        return (s.ModernGridCoverage, s.ModernGridFuelUsed);
    }

    /// <summary>
    /// Called once at season end, after production and staffing. It prepares power for the coming season and burns its coal from the capital's one fuel stock.
    /// A new station is staffed this season and starts contributing to the next; loading the saved coverage makes mid-season replays deterministic.
    /// </summary>
    private void PrepareModernGrid()
    {
        if (!ModernChain) return;
        foreach (SettlementState s in _settlements)
        {
            s.ModernGridCoverage = Fix64.Zero;
            s.ModernGridFuelUsed = Fix64.Zero;
        }

        int coalSlot = DiscoverySlot(DiscoveryGood.Coal);
        for (int civ = 0; civ < CivilizationCount; civ++)
        {
            int capital = CapitalOf(civ);
            if (capital < 0) continue;
            SettlementState source = _settlements[capital];
            int stations = PowerStationCount(source);
            int staffed = Math.Min(stations, OperatorsHeld(source));
            if (staffed == 0 || !Done(civ, "NRG-09")) continue;

            Fix64 fullFuel = ModernStationCoalPerSeason * Fix64.FromInt(staffed);
            Fix64 fuelAvailable = Fix64.Min(fullFuel, Stock(source, coalSlot));
            Fix64 outputFactor = Done(civ, "NRG-17") ? ModernEmissionControlOutput : Fix64.One;
            Fix64 fullCapacity = ModernStationPowerUnits * Fix64.FromInt(staffed) * outputFactor;
            Fix64 capacity = fullCapacity * fuelAvailable / fullFuel;
            Fix64 demandAtCapital = Fix64.Zero;
            var connected = new List<(SettlementState Settlement, Fix64 Demand)>(_settlements.Count);
            Fix64 lineEfficiency = Fix64.One - (Done(civ, "CER-13") ? ModernGridInsulatedLoss : ModernGridLineLoss);
            foreach (SettlementState destination in _settlements)
            {
                if (destination.Civilization != civ || !ModernGridConnected(destination)) continue;
                Fix64 localDemand = Fix64.FromInt(Population(destination.Id)) * ModernGridUnitsPerResident;
                Fix64 sourceDemand = destination.Id == capital ? localDemand : localDemand / lineEfficiency;
                if (sourceDemand <= Fix64.Zero) continue;
                demandAtCapital += sourceDemand;
                connected.Add((destination, localDemand));
            }
            if (demandAtCapital <= Fix64.Zero || capacity <= Fix64.Zero) continue;

            Fix64 coverage = Fix64.Min(Fix64.One, capacity / demandAtCapital);
            Fix64 fuelUsed = Fix64.Min(fuelAvailable, fullFuel * Fix64.Min(Fix64.One, demandAtCapital / fullCapacity));
            if (fuelUsed > Fix64.Zero) AddStock(source, coalSlot, -fuelUsed);
            source.ModernGridFuelUsed = fuelUsed;
            foreach ((SettlementState destination, _) in connected) destination.ModernGridCoverage = coverage;
        }
    }

    private bool ModernPowerStationWanted(int civ)
    {
        int capital = CapitalOf(civ);
        if (capital < 0) return false;
        int stations = CivWorksCount(civ, IronStructure.PowerStation);
        if (stations == 0) return true;
        if (stations >= MaxModernPowerStations) return false;
        SettlementState source = _settlements[capital];
        if (Stock(source, DiscoverySlot(DiscoveryGood.Coal)) <= Fix64.Zero) return false;
        foreach (SettlementState town in _settlements)
        {
            if (town.Civilization != civ || town.Id == capital || !IsMember(town, civ) || GridLineCount(town) > 0 || Population(town.Id) == 0) continue;
            if (LandConnected(source.SiteTile, town.SiteTile) && (RiversOnLink(town) == 0 || IronWorksCount(town, IronStructure.Bridge) > 0) && !GridLineCut(town))
                return false; // connect another settlement before adding generation capacity
        }
        Fix64 demand = Fix64.Zero;
        Fix64 efficiency = Fix64.One - (Done(civ, "CER-13") ? ModernGridInsulatedLoss : ModernGridLineLoss);
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || !ModernGridConnected(s)) continue;
            Fix64 local = Fix64.FromInt(Population(s.Id)) * ModernGridUnitsPerResident;
            demand += s.Id == capital ? local : local / efficiency;
        }
        Fix64 output = ModernStationPowerUnits * Fix64.FromInt(stations) * (Done(civ, "NRG-17") ? ModernEmissionControlOutput : Fix64.One);
        return demand > output * Fix64.FromRatio(9, 10);
    }

    private bool ModernGridLineWanted(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        return ModernChain && capital >= 0 && PowerStationCount(_settlements[capital]) > 0 && s.Id != capital &&
               IsMember(s, s.Civilization) && GridLineCount(s) == 0 && Population(s.Id) > 0;
    }

    internal Fix64 FixtureModernGridWorkFactor(int settlementIndex)
        => ModernChain && (uint)settlementIndex < (uint)_settlements.Count ? ModernGridWorkFactor(_settlements[settlementIndex]) : Fix64.One;

    private void HashModernGrid(ref StateHasher hash)
    {
        if (!ModernChain) return;
        bool any = false;
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState s = _settlements[i];
            if (s.ModernGridCoverage == Fix64.Zero && s.ModernGridFuelUsed == Fix64.Zero) continue;
            if (!any) { hash.Add(ModernGridHashTag); any = true; }
            hash.Add(i); hash.Add(s.ModernGridCoverage); hash.Add(s.ModernGridFuelUsed);
        }
    }

    private void WriteModernGrid(BinaryWriter writer)
    {
        if (!ModernChain) return;
        writer.Write(ModernGridSnapshotMagic);
        writer.Write(_settlements.Count);
        foreach (SettlementState s in _settlements)
        {
            writer.Write(s.ModernGridCoverage.Raw);
            writer.Write(s.ModernGridFuelUsed.Raw);
        }
    }

    private void ReadModernGrid(BinaryReader reader)
    {
        if (!ModernChain) return;
        if (reader.ReadUInt32() != ModernGridSnapshotMagic) throw new InvalidDataException("Modern snapshot has no grid ledger tail.");
        int count = reader.ReadInt32();
        if (count != _settlements.Count) throw new InvalidDataException("Modern grid snapshot settlement count differs.");
        for (int i = 0; i < count; i++)
        {
            Fix64 coverage = Fix64.FromRaw(reader.ReadInt64());
            Fix64 fuelUsed = Fix64.FromRaw(reader.ReadInt64());
            if (coverage < Fix64.Zero || coverage > Fix64.One || fuelUsed < Fix64.Zero ||
                fuelUsed > ModernStationCoalPerSeason * Fix64.FromInt(CivWorksCount(_settlements[i].Civilization, IronStructure.PowerStation)))
                throw new InvalidDataException("Modern grid snapshot contains invalid coverage or fuel use.");
            _settlements[i].ModernGridCoverage = coverage;
            _settlements[i].ModernGridFuelUsed = fuelUsed;
        }
    }
}
