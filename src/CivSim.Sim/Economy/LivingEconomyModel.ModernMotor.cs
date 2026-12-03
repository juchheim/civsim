using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>Modern motor transport costs and its interaction with the earlier rail network (docs/MVP/42 §5.2).</summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>Trucks use one litre per 100 litre-tiles hauled; provisional until the E8 balance pass.</summary>
    private static readonly Fix64 ModernTruckFuelPerLitreTile = Fix64.FromRatio(1, 100);

    /// <summary>Off-rail truck haul divisor; it replaces earlier carts and never stacks with a running railway.</summary>
    private static readonly Fix64 ModernTruckHaulDivisor = Fix64.FromInt(10);

    private bool ModernTrucksRunning(SettlementState s) => ModernChain && Done(s.Civilization, "TRN-13") && !RailRunning(s);

    /// <summary>Work-season cost per litre under trucks. A positive fuel cost is returned only for fueled, off-rail haul.</summary>
    private Fix64 ModernTruckHaul(SettlementState s, Fix64 walkingHaul, int distance, out Fix64 fuelPerLitre)
    {
        fuelPerLitre = Fix64.Zero;
        if (!ModernTrucksRunning(s) || distance <= 0) return walkingHaul;
        fuelPerLitre = ModernTruckFuelPerLitreTile * Fix64.FromInt(distance);
        Fix64 truckHaul = HaulPerLitreTile * Fix64.FromInt(distance) / ModernTruckHaulDivisor;
        return Fix64.Min(walkingHaul, truckHaul);
    }
}
