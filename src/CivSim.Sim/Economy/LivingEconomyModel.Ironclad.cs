using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>
/// Coastal batteries and ironclads (DEF-11, SEA-17; WP-E7-10 slice 2, docs/MVP/41 §5.7, e7_combat_oracle Part 2). A coastal battery is a harbor structure of four rifled shore guns (strength
/// about 7, half as deadly to armor): while it is garrisoned (four supplied soldiers) the harbor cannot be blockaded by galleys or galleons, the oracle's "immune to unarmored fleets". An
/// ironclad is the armored ship: laid down at a harbor from iron and steel plate, crewed by eight supplied soldiers (out of the defense pool on station, like a galleon's six), and it blockades
/// like a galley; a battery harbor falls only to a fleet of <see cref="BatteryBreachFleet"/> of them (oracle Part 2b: 4 to 6 ironclads beat a 4-gun battery where 14 galleons would be needed).
/// There is no naval battle in the sim, so the fleet size is the rule and not a roll. Industry only.
/// </summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>Soldiers who crew an ironclad (eight, a third over a galleon; provisional) and who garrison a coastal battery's four guns.</summary>
    public const int IroncladCrew = 8, BatteryCrew = 4;
    /// <summary>Crewed ironclads a blockader needs to close a garrisoned battery's harbor (oracle Part 2b).</summary>
    public const int BatteryBreachFleet = 4;
    /// <summary>Steel plate an ironclad takes from its harbor town's store on completion.</summary>
    private static readonly Fix64 IroncladSteel = Fix64.FromInt(10);

    private int IroncladCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.Ironclad) : 0;
    private int BatteryCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.CoastalBattery) : 0;

    /// <summary>An ironclad lies at this harbor with its crew of eight supplied soldiers in post (SEA-17).</summary>
    public bool CrewedIronclad(int settlementIndex)
        => IndustryChain && (uint)settlementIndex < (uint)_settlements.Count && _settlements[settlementIndex] is { } s && IronWorksCount(s, IronStructure.Harbor) > 0 &&
           IroncladCount(s) > 0 && Done(s.Civilization, "SEA-17") && s.Metal is { } m && m.IronSoldiersSupplied >= IroncladCrew;

    /// <summary>A coastal battery stands here and its four guns are manned (DEF-11): the harbor cannot be blockaded by an unarmored fleet.</summary>
    public bool GarrisonedBattery(int settlementIndex)
        => IndustryChain && (uint)settlementIndex < (uint)_settlements.Count && _settlements[settlementIndex] is { } s && BatteryCount(s) > 0 &&
           Done(s.Civilization, "DEF-11") && IronWorksCount(s, IronStructure.Harbor) > 0 && s.Metal is { } m && m.IronSoldiersSupplied >= BatteryCrew;

    /// <summary>The civilization's crewed ironclad-equivalents against batteries; SEA-15 battleships count twice.</summary>
    public int IroncladFleet(int civ)
    {
        if (!IndustryChain) return 0;
        int n = 0;
        int strength = Done(civ, "SEA-15") ? 2 : 1;
        foreach (SettlementState s in _settlements)
            if (s.Civilization == civ && IsMember(s, civ) && CrewedIronclad(s.Id)) n += IroncladCount(s) * strength;
        return n;
    }

    /// <summary>Pays an ironclad's steel plate when it is finished (all there is, if the store ran short).</summary>
    private void PayIroncladSteel(SettlementState s, IronStructure kind)
    {
        if (kind != IronStructure.Ironclad) return;
        int slot = SlotOf("G-STEEL");
        if (slot < 0) return;
        Fix64 pay = Fix64.Min(Stock(s, slot), IroncladSteel);
        if (pay > Fix64.Zero) AddStock(s, slot, -pay);
    }

    private void IroncladWants(SettlementState s, Action<int, int> want)
    {
        if (!IndustryChain) return;
        if (Done(s.Civilization, "SEA-17") && IronWorksCount(s, IronStructure.Harbor) > 0 && IroncladCount(s) == 0 && Population(s.Id) >= 120) want(SlotOf("G-STEEL"), (int)IroncladSteel.FloorToInt());
    }

    // ---- fixtures ---------------------------------------------------------------------------------------

    internal static System.Collections.Generic.IEnumerable<(string Kind, string Spec)> FixtureIronKindSpecNames()
    {
        for (int k = (int)IronStructure.WattEngine; k < (int)IronStructure.Count; k++) yield return (((IronStructure)k).ToString(), k < IronSpecs.Length ? IronSpecs[k].Name : "(none)");
    }

    internal int FixtureIroncladFleet(int civ) => IroncladFleet(civ);
}
