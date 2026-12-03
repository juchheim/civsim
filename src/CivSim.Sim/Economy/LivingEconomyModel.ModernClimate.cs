using System;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>
/// First E8 climate slice (docs/MVP/42 §5.8; WP-E8-11): emissions from civilizations that have reached KEY-8 feed one bounded world stress value.
/// Each year stress decays 1%, then adds pollution emitted / 10,000. Stress raises existing seeded regional drought and river-flood odds by up to 50%.
/// The 10,000 threshold and event response are provisional pending a live climate fit; this slice does not yet model storms or emissions before KEY-8.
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

    internal Fix64 ModernClimateStress => ModernChain ? _modernClimateStress : Fix64.Zero;

    private void AccumulateModernClimateEmissions(SettlementState settlement, Fix64 emissions)
    {
        if (!ModernChain || emissions <= Fix64.Zero || !Done(settlement.Civilization, "KEY-8")) return;
        _modernClimateAnnualEmissions += emissions;
    }

    private void AdvanceModernClimate(int season)
    {
        if (!ModernChain || season % 4 != 3) return;
        _modernClimateStress = Fix64.Clamp(
            _modernClimateStress * (Fix64.One - ModernClimateAnnualDecay) + _modernClimateAnnualEmissions / ModernClimateEmissionThreshold,
            Fix64.Zero, Fix64.One);
        _modernClimateAnnualEmissions = Fix64.Zero;
    }

    private int ModernClimateChancePermille(int baselinePercent)
    {
        if (!ModernChain || _modernClimateStress <= Fix64.Zero) return baselinePercent * 10;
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
