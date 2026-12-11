using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

public sealed partial class LivingEconomyModel
{
    private const int ModernDiagnosticDeathCauseCount = (int)EconomyDeathCause.NuclearFallout + 1;

    // Transient Modern harness telemetry. Keep it out of canonical state, snapshots, and hashes: these
    // per-civilization expected-hazard sums are derived at the last seasonal mortality pass and never
    // participate in a simulation decision.
    private readonly Fix64[] _modernExpectedAllCauseHazardByCivilizationAndAgeBand = new Fix64[4 * 3];
    private readonly Fix64[] _modernExpectedHazardByCivilizationAgeBandAndCause = new Fix64[4 * 3 * ModernDiagnosticDeathCauseCount];

    private void ResetModernExpectedAgeBandHazardsForDiagnostics()
    {
        Array.Clear(_modernExpectedAllCauseHazardByCivilizationAndAgeBand);
        Array.Clear(_modernExpectedHazardByCivilizationAgeBandAndCause);
    }

    private void RecordModernExpectedAgeBandHazardForDiagnostics(FigureState figure, int ageBand, HazardBreakdown hazards)
    {
        if (!ModernChain) return;
        int index = checked(figure.Civilization * 3 + ageBand);
        _modernExpectedAllCauseHazardByCivilizationAndAgeBand[index] += hazards.Total;
        int causeOffset = checked(index * ModernDiagnosticDeathCauseCount);
        _modernExpectedHazardByCivilizationAgeBandAndCause[causeOffset + (int)EconomyDeathCause.Endemic] += hazards.Endemic;
        _modernExpectedHazardByCivilizationAgeBandAndCause[causeOffset + (int)EconomyDeathCause.Epidemic] += hazards.Epidemic;
        _modernExpectedHazardByCivilizationAgeBandAndCause[causeOffset + (int)EconomyDeathCause.Starvation] += hazards.Starvation + hazards.WinterShortfall;
        _modernExpectedHazardByCivilizationAgeBandAndCause[causeOffset + (int)EconomyDeathCause.Exposure] += hazards.Exposure;
        _modernExpectedHazardByCivilizationAgeBandAndCause[causeOffset + (int)EconomyDeathCause.Injury] += hazards.Injury;
        _modernExpectedHazardByCivilizationAgeBandAndCause[causeOffset + (int)EconomyDeathCause.Predators] += hazards.Predators;
        _modernExpectedHazardByCivilizationAgeBandAndCause[causeOffset + (int)EconomyDeathCause.Violence] += hazards.Violence;
        _modernExpectedHazardByCivilizationAgeBandAndCause[causeOffset + (int)EconomyDeathCause.Senescence] += hazards.Senescence;
        _modernExpectedHazardByCivilizationAgeBandAndCause[causeOffset + (int)EconomyDeathCause.NuclearFallout] += hazards.NuclearFallout;
    }

    /// <summary>Expected cause-hazard sum for one civilization's age band at the last Modern season boundary.</summary>
    public Fix64 ModernExpectedAllCauseHazardByAgeBandForDiagnostics(int civilization, int ageBand)
    {
        if ((uint)civilization >= (uint)CivilizationCount) throw new ArgumentOutOfRangeException(nameof(civilization));
        if ((uint)ageBand >= 3u) throw new ArgumentOutOfRangeException(nameof(ageBand));
        return _modernExpectedAllCauseHazardByCivilizationAndAgeBand[civilization * 3 + ageBand];
    }

    /// <summary>Expected hazard by cause for one civilization's age band at the last Modern season boundary.</summary>
    public Fix64 ModernExpectedHazardByAgeBandAndCauseForDiagnostics(int civilization, int ageBand, EconomyDeathCause cause)
    {
        if ((uint)civilization >= (uint)CivilizationCount) throw new ArgumentOutOfRangeException(nameof(civilization));
        if ((uint)ageBand >= 3u) throw new ArgumentOutOfRangeException(nameof(ageBand));
        if ((uint)cause >= (uint)ModernDiagnosticDeathCauseCount) throw new ArgumentOutOfRangeException(nameof(cause));
        int index = checked((civilization * 3 + ageBand) * ModernDiagnosticDeathCauseCount + (int)cause);
        return _modernExpectedHazardByCivilizationAgeBandAndCause[index];
    }
}
