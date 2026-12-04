using System;

namespace CivSim.Sim.View;

/// <summary>Read-only Modern chapter information for the viewer's own civilization.</summary>
public sealed class ModernFrame
{
    public bool Active;
    /// <summary>The viewer's public Modern Charter, or 0 before the GOV-17 choice.</summary>
    public byte Charter;
    /// <summary>True while the viewer has GOV-17 and has not yet made the once-per-match Charter choice.</summary>
    public bool CharterPending;
    /// <summary>Completed E8 rows on the documented KEY-10 preparation list; populated only for the viewer.</summary>
    public int ApexPreparationDone;
    /// <summary>Completed immediate prerequisites of KEY-10's four prerequisite projects; populated only for the viewer.</summary>
    public int ApexReadinessDone;
    /// <summary>Distinct immediate prerequisites of KEY-10's four prerequisite projects.</summary>
    public int ApexReadinessTotal;
    /// <summary>True after any civilization reaches KEY-8 and shared climate effects begin.</summary>
    public bool ClimateActive;
    /// <summary>Shared bounded climate stress, 0–100 percent.</summary>
    public int ClimateStressPercent;
    /// <summary>Viewer's population-weighted share with any grid coverage, 0–100 percent.</summary>
    public int GridCoveragePercent;
    /// <summary>Total crude-oil stock in the viewer's settlements, rounded to litres.</summary>
    public int CrudeOilLitres;
    /// <summary>Total refined-fuel stock in the viewer's settlements, rounded to litres.</summary>
    public int RefinedFuelLitres;
    /// <summary>Per-settlement grid coverage for the viewer's own live towns, aligned with the MatchFrame settlement block.</summary>
    public byte[] SettlementGridCoveragePercent = Array.Empty<byte>();
    /// <summary>Per-settlement crude-oil stock for the viewer's own live towns, rounded to litres and aligned with the MatchFrame settlement block.</summary>
    public int[] SettlementCrudeOilLitres = Array.Empty<int>();
    /// <summary>Per-settlement refined-fuel stock for the viewer's own live towns, rounded to litres and aligned with the MatchFrame settlement block.</summary>
    public int[] SettlementRefinedFuelLitres = Array.Empty<int>();
    /// <summary>Per-season site emissions by the viewer's own live towns, aligned with the MatchFrame settlement block.</summary>
    public int[] SettlementEmissions = Array.Empty<int>();
    public const int ApexPreparationTotal = 14;

    internal void EnsureSettlements(int count)
    {
        if (SettlementGridCoveragePercent.Length >= count) return;
        int size = Math.Max(count, Math.Max(4, SettlementGridCoveragePercent.Length * 2));
        SettlementGridCoveragePercent = new byte[size];
        SettlementCrudeOilLitres = new int[size];
        SettlementRefinedFuelLitres = new int[size];
        SettlementEmissions = new int[size];
    }
}
