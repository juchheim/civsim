using System;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>
/// First E8 climate slice (docs/MVP/42 §5.8; WP-E8-11): emissions from civilizations past KEY-7 feed one bounded world stress value, preserving E7's carry-over.
/// Stress decays 1% each year and adds pollution emitted / 10,000; event effects remain dormant until any civilization reaches KEY-8. Then stress raises
/// seeded regional drought and river-flood odds by up to 50%. The threshold and event response are provisional; storms remain pending.
/// </summary>
public sealed partial class LivingEconomyModel
{
    private static readonly Fix64 ModernClimateEmissionThreshold = Fix64.FromInt(10_000);
    private static readonly Fix64 ModernClimateAnnualDecay = Fix64.FromRatio(1, 100);
    private static readonly Fix64 ModernClimateFullEventBonus = Fix64.Half;
    private static readonly ulong ModernClimateHashTag = 0x4D4F_4443_4C49_4D31; // "MODCLIM1"
    private const uint ModernClimateSnapshotMagic = 0x4D49_4C43; // "CLIM" little-endian

    private Fix64 _modernClimateStress;
    private Fix64 _modernClimateAnnualEmissions;
    private Fix64 _modernClimateEmissionsAppliedAtLastBoundary;
    private Fix64 _modernClimateNuclearPulsePending;
    private Fix64 _modernClimateNuclearPulseThisSeason;
    private bool _modernClimateEffectsActive;

    /// <summary>Harness-only counterfactual: preserve stress accounting but keep drought/flood chances at pre-KEY-8 baseline.</summary>
    internal bool DiagnosticClimateEventsAtBaseline { get; set; }

    internal Fix64 ModernClimateStress => ModernClimateStarted ? _modernClimateStress : Fix64.Zero;
    internal Fix64 ModernClimateLedgerStress => ModernChain ? _modernClimateStress : Fix64.Zero;
    internal bool ModernClimateActive => ModernClimateStarted;
    internal Fix64 ModernClimateAnnualEmissions => ModernChain ? _modernClimateAnnualEmissions : Fix64.Zero;
    internal Fix64 ModernClimateEmissionsAppliedAtLastBoundary => ModernChain ? _modernClimateEmissionsAppliedAtLastBoundary : Fix64.Zero;
    internal Fix64 ModernClimateNuclearPulseThisSeason => ModernChain ? _modernClimateNuclearPulseThisSeason : Fix64.Zero;
    internal int ModernClimateDroughtChancePermille => ModernClimateChancePermille(8);
    internal int ModernClimateFloodChancePermille => ModernClimateChancePermille(5);

    /// <summary>Counts seeded drought regions and flooded river systems for a year without changing simulation state.</summary>
    internal (int DroughtRegions, int EligibleDroughtRegions, Fix64 ExpectedDroughtRegions,
        int FloodedRiverSystems, int EligibleRiverSystems, Fix64 ExpectedFloodedRiverSystems) ModernClimateEventCountsForYear(int year)
    {
        if (!ModernChain || year < 0) return (0, 0, Fix64.Zero, 0, 0, Fix64.Zero);

        int regionColumns = (_world.Width + NaturalRegionSize - 1) / NaturalRegionSize;
        int regionRows = (_world.Height + NaturalRegionSize - 1) / NaturalRegionSize;
        var checkedDroughtRegions = new bool[regionColumns * regionRows];
        int droughtCount = 0;
        int eligibleDroughtRegions = 0;
        Fix64 expectedDroughtRegions = Fix64.Zero;
        for (int tile = 0; tile < _world.TileCount; tile++)
        {
            ClimateBand climate = (ClimateBand)_world.Tile(tile).ClimateId;
            if (climate is not (ClimateBand.Warm or ClimateBand.Arid)) continue;
            HexGrid.Coordinates(tile, _world.Width, out int x, out int y);
            int regionIndex = (y / NaturalRegionSize) * regionColumns + x / NaturalRegionSize;
            if (checkedDroughtRegions[regionIndex]) continue;
            checkedDroughtRegions[regionIndex] = true;
            eligibleDroughtRegions++;
            expectedDroughtRegions += Fix64.FromRatio(ModernClimateChancePermille(8), 1000);
            if (IsDrought(tile, year)) droughtCount++;
        }

        int maxRiverComponent = -1;
        for (int tile = 0; tile < _riverComponentByTile.Length; tile++)
            maxRiverComponent = Math.Max(maxRiverComponent, _riverComponentByTile[tile]);
        if (maxRiverComponent < 0)
            return (droughtCount, eligibleDroughtRegions, expectedDroughtRegions, 0, 0, Fix64.Zero);

        var checkedRiverSystems = new bool[maxRiverComponent + 1];
        int floodCount = 0;
        int eligibleRiverSystems = 0;
        Fix64 expectedFloodedRiverSystems = Fix64.Zero;
        for (int tile = 0; tile < _riverComponentByTile.Length; tile++)
        {
            int component = _riverComponentByTile[tile];
            if (component < 0 || checkedRiverSystems[component] || !_world.Tile(tile).River) continue;
            checkedRiverSystems[component] = true;
            eligibleRiverSystems++;
            expectedFloodedRiverSystems += Fix64.FromRatio(ModernClimateFloodChanceForRiverPermille(component), 1000);
            if (IsSpringFlood(tile, year)) floodCount++;
        }

        return (droughtCount, eligibleDroughtRegions, expectedDroughtRegions,
            floodCount, eligibleRiverSystems, expectedFloodedRiverSystems);
    }

    private int ModernClimateFloodChanceForRiverPermille(int riverComponent)
    {
        int chancePermille = ModernClimateChancePermille(5);
        return ModernDamReducesFloods(riverComponent)
            ? (Fix64.FromInt(chancePermille) * ModernDamFloodReduction).FloorToInt()
            : chancePermille;
    }

    private bool ModernClimateStarted
    {
        get
        {
            if (_modernClimateEffectsActive) return true;
            if (!ModernChain) return false;
            for (int civ = 0; civ < CivilizationCount; civ++)
            {
                if (!Done(civ, "KEY-8")) continue;
                _modernClimateEffectsActive = true;
                return true;
            }
            return false;
        }
    }

    private void AccumulateModernClimateEmissions(SettlementState settlement, Fix64 emissions)
    {
        if (!ModernChain || emissions <= Fix64.Zero || !Done(settlement.Civilization, "KEY-7")) return;
        _modernClimateAnnualEmissions += emissions;
    }

    private void AdvanceModernClimate(int season)
    {
        if (!ModernChain) return;
        _modernClimateNuclearPulseThisSeason = _modernClimateNuclearPulsePending;
        _modernClimateNuclearPulsePending = Fix64.Zero;
        _modernClimateEmissionsAppliedAtLastBoundary = Fix64.Zero;
        AdvanceModernNuclearWorld(season);
        if (season % 4 != 3) return;
        _modernClimateEmissionsAppliedAtLastBoundary = _modernClimateAnnualEmissions;
        _modernClimateStress = Fix64.Clamp(
            _modernClimateStress * (Fix64.One - ModernClimateAnnualDecay) + _modernClimateAnnualEmissions / ModernClimateEmissionThreshold,
            Fix64.Zero, Fix64.One);
        _modernClimateAnnualEmissions = Fix64.Zero;
    }

    private void RecordModernNuclearClimatePulse(Fix64 requestedPulse)
    {
        if (!ModernChain || requestedPulse <= Fix64.Zero) return;
        Fix64 before = _modernClimateStress;
        _modernClimateStress = Fix64.Clamp(_modernClimateStress + requestedPulse, Fix64.Zero, Fix64.One);
        _modernClimateNuclearPulsePending += _modernClimateStress - before;
    }

    private int ModernClimateChancePermille(int baselinePercent)
    {
        if (!ModernClimateStarted || DiagnosticClimateEventsAtBaseline || _modernClimateStress <= Fix64.Zero)
            return baselinePercent * 10;
        Fix64 chance = Fix64.FromInt(baselinePercent * 10) *
            (Fix64.One + ModernClimateFullEventBonus * _modernClimateStress);
        return Math.Min(1000, chance.FloorToInt());
    }

    private void HashModernClimate(ref StateHasher hash)
    {
        if (!ModernChain || (_modernClimateStress == Fix64.Zero && _modernClimateAnnualEmissions == Fix64.Zero)) return;
        hash.Add(ModernClimateHashTag);
        hash.Add(_modernClimateStress);
        hash.Add(_modernClimateAnnualEmissions);
    }

    private void WriteModernClimate(BinaryWriter writer)
    {
        if (!ModernChain) return;
        writer.Write(ModernClimateSnapshotMagic);
        writer.Write(_modernClimateStress.Raw);
        writer.Write(_modernClimateAnnualEmissions.Raw);
    }

    private void ReadModernClimate(BinaryReader reader)
    {
        if (!ModernChain) return;
        if (reader.ReadUInt32() != ModernClimateSnapshotMagic)
            throw new InvalidDataException("Modern snapshot has no climate ledger tail.");
        _modernClimateStress = Fix64.FromRaw(reader.ReadInt64());
        _modernClimateAnnualEmissions = Fix64.FromRaw(reader.ReadInt64());
        if (_modernClimateStress < Fix64.Zero || _modernClimateStress > Fix64.One || _modernClimateAnnualEmissions < Fix64.Zero)
            throw new InvalidDataException("Modern climate snapshot contains invalid stress or emissions.");
    }

    internal (Fix64 Stress, Fix64 AnnualEmissions) FixtureModernClimateState()
        => (ModernClimateStress, _modernClimateAnnualEmissions);
}
