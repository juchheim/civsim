namespace CivSim.Sim.View;

/// <summary>Read-only Modern chapter information for the viewer's own civilization.</summary>
public sealed class ModernFrame
{
    public bool Active;
    /// <summary>Completed E8 rows on the documented KEY-10 preparation list; populated only for the viewer.</summary>
    public int ApexPreparationDone;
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
    public const int ApexPreparationTotal = 14;
}
