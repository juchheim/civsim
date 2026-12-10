using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

public sealed partial class LivingEconomyModel
{
    // Transient Modern harness telemetry. Keep it out of canonical state, snapshots, and hashes: these
    // per-civilization expected-hazard sums are derived at the last seasonal mortality pass and never
    // participate in a simulation decision.
    private readonly Fix64[] _modernExpectedAllCauseHazardByCivilizationAndAgeBand = new Fix64[4 * 3];

    private void ResetModernExpectedAgeBandHazardsForDiagnostics()
        => Array.Clear(_modernExpectedAllCauseHazardByCivilizationAndAgeBand);

    private void RecordModernExpectedAgeBandHazardForDiagnostics(FigureState figure, int ageBand, HazardBreakdown hazards)
    {
        if (!ModernChain) return;
        int index = checked(figure.Civilization * 3 + ageBand);
        _modernExpectedAllCauseHazardByCivilizationAndAgeBand[index] += hazards.Total;
    }

    /// <summary>Expected cause-hazard sum for one civilization's age band at the last Modern season boundary.</summary>
    public Fix64 ModernExpectedAllCauseHazardByAgeBandForDiagnostics(int civilization, int ageBand)
    {
        if ((uint)civilization >= (uint)CivilizationCount) throw new ArgumentOutOfRangeException(nameof(civilization));
        if ((uint)ageBand >= 3u) throw new ArgumentOutOfRangeException(nameof(ageBand));
        return _modernExpectedAllCauseHazardByCivilizationAndAgeBand[civilization * 3 + ageBand];
    }
}
