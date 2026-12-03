using CivSim.Sim.Research;

namespace CivSim.Sim.View;

public sealed partial class FrameBuilder
{
    // docs/MVP/42 §3.2.3: the E8 rows that prepare a civilization for KEY-10.
    private static readonly string[] ApexPreparationRows =
    {
        "ART-12", "CHM-12", "CHM-13", "COM-15", "INQ-14", "INQ-17", "MET-16",
        "MET-17", "MIN-13", "MIN-14", "NRG-10", "TRN-13", "TRN-15", "WAY-12",
    };

    private void FillModern(MatchModel match, MatchFrame target)
    {
        ModernFrame modern = target.Modern;
        modern.Active = match.Research.Rules.IsModern;
        modern.ApexPreparationDone = 0;
        if (!modern.Active || _viewer < 0) return;

        ResearchSystem research = match.Research;
        foreach (string id in ApexPreparationRows)
        {
            int project = research.Catalog.IndexOf(id);
            if (project >= 0 && research.IsDone(_viewer, project)) modern.ApexPreparationDone++;
        }
    }
}
