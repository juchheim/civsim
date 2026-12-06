using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>WAR-19 staffed intelligence and its E9 counter-intelligence hook (docs/MVP/42 §5.8).</summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>True when a WAR-19 service has a dedicated, locally assigned Operator after higher-priority Modern works are staffed.</summary>
    public bool HasStaffedModernIntelligenceService(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount || !Done(civ, "WAR-19")) return false;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ && ModernIntelligenceServiceStaffedAt(settlement)) return true;
        return false;
    }

    private bool ModernIntelligenceServiceStaffedAt(SettlementState settlement)
    {
        int civ = settlement.Civilization;
        if (!ModernChain || !Done(civ, "WAR-19") || IntelligenceServiceCount(settlement) == 0) return false;
        int higherPriorityWorks = PowerStationCount(settlement) + HydroDamCount(settlement) + NuclearReactorCount(settlement) +
            OilWellCount(settlement) + RefineryCount(settlement) + AirfieldCount(settlement) + BroadcastStudioCount(settlement) +
            EnrichmentWorksCount(settlement) * ModernEnrichmentOperators;
        return OperatorsHeld(settlement) > higherPriorityWorks;
    }

    /// <summary>Odds multiplier for an E9 sabotage attempt against this civilization; WAR-19 halves it while its service is staffed.</summary>
    public Fix64 ModernSabotageOddsFactor(int targetCiv)
        => HasStaffedModernIntelligenceService(targetCiv) ? Fix64.Half : Fix64.One;
}
