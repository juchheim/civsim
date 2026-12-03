namespace CivSim.Sim.View;

/// <summary>Read-only Modern chapter information for the viewer's own civilization.</summary>
public sealed class ModernFrame
{
    public bool Active;
    /// <summary>Completed E8 rows on the documented KEY-10 preparation list; populated only for the viewer.</summary>
    public int ApexPreparationDone;
    public const int ApexPreparationTotal = 14;
}
