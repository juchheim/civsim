using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>Modern nuclear-arms production and maintenance (docs/MVP/43 §6.5.1).</summary>
public sealed partial class LivingEconomyModel
{
    private const int MaxModernEnrichmentWorks = 1;
    private const int ModernEnrichmentOperators = 6;
    private static readonly Fix64 ModernEnrichmentPowerDemand = Fix64.FromInt(40);
    private static readonly Fix64 ModernWarheadPowerUpkeep = Fix64.FromInt(2);
    private static readonly Fix64 ModernWarheadAlloyUpkeep = Fix64.One;
    private static readonly Fix64 ModernWarheadProductionPerSeason = Fix64.FromRatio(1, 8);

    private int EnrichmentWorksCount(SettlementState s)
        => ModernChain ? IronWorksCount(s, IronStructure.EnrichmentWorks) : 0;

    private bool ModernEnrichmentWorksStaffed(SettlementState s)
        => ModernChain && EnrichmentWorksCount(s) > 0 && Done(s.Civilization, "WAR-16") &&
           OperatorsHeld(s) >= ModernOperatorsWanted(s);

    private Fix64 ModernNuclearGridDemand(SettlementState s)
    {
        if (!ModernChain) return Fix64.Zero;
        Fix64 works = ModernEnrichmentWorksStaffed(s) ? ModernEnrichmentPowerDemand : Fix64.Zero;
        return works + ModernStock(s, ModernGood.Warhead) * ModernWarheadPowerUpkeep;
    }

    private Fix64 ModernEnrichmentAlloyNeed(IronSpec spec)
        => ModernChain && spec.Name == "enrichment_works" ? Fix64.FromInt(spec.Alloy) : Fix64.Zero;

    /// <summary>
    /// Pays warhead upkeep from the works city's alloy store and the delivered grid share. Any fraction that cannot be maintained is lost;
    /// new production begins after upkeep, so newly assembled warheads first pay next season.
    /// </summary>
    private void AdvanceModernNuclearWorks(SettlementState s)
    {
        if (!ModernChain || !Done(s.Civilization, "WAR-16")) return;

        Fix64 warheads = ModernStock(s, ModernGood.Warhead);
        if (warheads > Fix64.Zero)
        {
            Fix64 maintainable = Fix64.Min(warheads * s.ModernGridCoverage, ModernStock(s, ModernGood.Alloy) / ModernWarheadAlloyUpkeep);
            Fix64 alloyUsed = maintainable * ModernWarheadAlloyUpkeep;
            if (alloyUsed > Fix64.Zero) AddStock(s, ModernSlot(ModernGood.Alloy), -alloyUsed);
            if (maintainable < warheads) AddStock(s, ModernSlot(ModernGood.Warhead), maintainable - warheads);
        }

        if (!ModernEnrichmentWorksStaffed(s) || s.ModernGridCoverage <= Fix64.Zero) return;
        AddStock(s, ModernSlot(ModernGood.Warhead), ModernWarheadProductionPerSeason * s.ModernGridCoverage);
    }
}
