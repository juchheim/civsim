using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>Modern motor transport costs and its interaction with the earlier rail network (docs/MVP/42 §5.2).</summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>Trucks use one litre per 100 litre-tiles hauled; provisional until the E8 balance pass.</summary>
    private static readonly Fix64 ModernTruckFuelPerLitreTile = Fix64.FromRatio(1, 100);

    /// <summary>Off-rail truck haul divisor; it replaces earlier carts and never stacks with a running railway.</summary>
    private static readonly Fix64 ModernTruckHaulDivisor = Fix64.FromInt(10);
    /// <summary>One litre powers four work-seasons of mechanized field work; provisional until the E8 balance pass.</summary>
    private static readonly Fix64 ModernTractorFuelPerWork = Fix64.FromRatio(1, 4);

    /// <summary>NRG-17 trades ten percent of engine output for thirty percent lower emissions (docs/MVP/42 §5.1).</summary>
    private Fix64 ModernEngineOutputFactor(int civ)
        => ModernChain && Done(civ, "NRG-17") ? ModernEmissionControlOutput : Fix64.One;

    private void RecordModernMotorFuelUse(SettlementState s, Fix64 fuelUsed)
    {
        if (fuelUsed <= Fix64.Zero) return;
        s.ModernMotorFuelUsed += fuelUsed;
        RecordModernFlow(s.Civilization, ModernFlowKind.MotorFuelUsed, fuelUsed);
        EmitModernMotorPollution(s, fuelUsed);
    }

    /// <summary>WOD-13's chainsaw doubles chop output over the WOD-08 crosscut rate (docs/MVP/42 §5.2).</summary>
    private Fix64 ModernChainsawChopMultiplier(int civilization)
        => ModernChain && Done(civilization, "WOD-13") ? Fix64.FromInt(2) : Fix64.One;

    private bool ModernTrucksRunning(SettlementState s) => ModernChain && Done(s.Civilization, "TRN-13") && !RailRunning(s);

    private bool ModernTractorsRunning(SettlementState s)
        => ModernChain && Done(s.Civilization, "AGR-14") && ModernStock(s, ModernGood.Fuel) > Fix64.Zero;

    /// <summary>Four effective field-work units per fueled tractor work-unit; partial fuel only motorizes the paid share.</summary>
    private Fix64 ModernTractorFarmWork(SettlementState s, Fix64 manualWork)
    {
        if (manualWork <= Fix64.Zero || !ModernChain || !Done(s.Civilization, "AGR-14")) return manualWork;
        int slot = ModernSlot(ModernGood.Fuel);
        Fix64 motorized = Fix64.Min(manualWork, Stock(s, slot) / ModernTractorFuelPerWork);
        if (motorized <= Fix64.Zero) return manualWork;
        Fix64 fuelUsed = motorized * ModernTractorFuelPerWork;
        AddStock(s, slot, -fuelUsed);
        RecordModernMotorFuelUse(s, fuelUsed);
        return manualWork + motorized * Fix64.FromInt(3) * ModernEngineOutputFactor(s.Civilization);
    }

    /// <summary>Work-season cost per litre under trucks. A positive fuel cost is returned only for fueled, off-rail haul.</summary>
    private Fix64 ModernTruckHaul(SettlementState s, Fix64 walkingHaul, int distance, out Fix64 fuelPerLitre)
    {
        fuelPerLitre = Fix64.Zero;
        if (!ModernTrucksRunning(s) || distance <= 0) return walkingHaul;
        fuelPerLitre = ModernTruckFuelPerLitreTile * Fix64.FromInt(distance) * ModernLogisticsFuelFactor(s.Civilization);
        Fix64 truckHaul = HaulPerLitreTile * Fix64.FromInt(distance) / ModernTruckHaulDivisor * ModernEngineOutputFactor(s.Civilization);
        return Fix64.Min(walkingHaul, truckHaul);
    }
}
