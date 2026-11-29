using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>
/// Public health in the Industry chapter (WP-E7-8 slice 1, docs/MVP/41 §5.4). MED-12's sewer system cuts density disease by 60% (the typed <c>sanitation</c> effect, which now counts only in
/// a town that has one) and lifts the housing cap of its Town or City by 1.5^0.8 (doc 09 §5). MED-16's waterworks, a pump house that needs an engineer and power hours from the ledger,
/// cut the endemic hazard of its town by 40% and, as a sanitation share, the waterborne and crowding part of its outbreaks (the typed civ-wide hazard is no longer applied everywhere).
/// Either one lifts BLD-18's crowding fever. All sanitation stacks under one cap: a town's density pressure never falls below 12% of its raw value, so no town reaches zero disease.
/// </summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>Power hours a pump house draws from the ledger a season (provisional).</summary>
    private static readonly Fix64 WaterworksPower = Fix64.FromInt(3);
    /// <summary>Waterworks cut the endemic hazard of their town to this share (MED-16: -40%).</summary>
    private static readonly Fix64 WaterworksEndemic = Fix64.FromRatio(6, 10);
    /// <summary>The share of outbreak pressure the waterworks remove as sanitation: 40% of the waterborne and crowding classes, which are 60% of epidemic loss (e7_health_oracle): 24%.</summary>
    private static readonly Fix64 WaterworksSanitation = Fix64.FromRatio(24, 100);
    /// <summary>Sanitation of every kind stacks only to this (so density disease keeps 12% of its raw size).</summary>
    private static readonly Fix64 SanitationCap = Fix64.FromRatio(88, 100);
    /// <summary>A sewered Town or City's housing cap: 1.5 to the power 0.8 (doc 09 §5 target).</summary>
    private static readonly Fix64 SewerHousing = Fix64.FromRatio(1384, 1000);

    /// <summary>A town of this many people or more wants a sewer and a pump house (density pressure is people / 50).</summary>
    private const int SanitationAppetitePeople = 150;

    private int SewerCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.SewerSystem) : 0;
    private int WaterworksCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.Waterworks) : 0;

    /// <summary>A Town or City with a sewer system, once MED-12 is learned.</summary>
    private bool SewerStands(SettlementState s)
        => SewerCount(s) > 0 && Done(s.Civilization, "MED-12") && s.Civic is { Tier: >= 1 };

    /// <summary>Crews the pump houses ask for (one each, from the engineer role) once MED-16 is learned.</summary>
    private int WaterworksCrewsWanted(SettlementState s)
        => IndustryChain && CoalObtainable(s) && Done(s.Civilization, "MED-16") ? WaterworksCount(s) : 0;

    /// <summary>
    /// Whether the pump house works: MED-16 learned, one engineer left over after the engines and the mills are crewed, and the ledger's leftover power after the mills and
    /// generators able to cover it. Without power or staff it has no effect.
    /// </summary>
    private bool WaterworksRunning(SettlementState s)
    {
        if (WaterworksCount(s) == 0 || !Done(s.Civilization, "MED-16")) return false;
        (int p, int c, int g) = MillsRunning(s);
        int held = EngineersHeld(s);
        int spare = Math.Max(0, held / MillCrewSize - Math.Min(EngineCount(s), held / EngineersPerEngine)) - (p + c + g);
        Fix64 unused = MillPower(s).Unused - MillPowerUnits * (p + c) - GeneratorPowerUnits * g;
        return spare >= 1 && unused >= WaterworksPower;
    }

    private Fix64 SewerHousingFactor(SettlementState s) => SewerStands(s) ? SewerHousing : Fix64.One;

    /// <summary>x0.6 on the endemic hazard of a town whose pump house works (MED-16); 1 elsewhere.</summary>
    private Fix64 WaterworksEndemicFactor(int settlementId)
        => IndustryChain && (uint)settlementId < (uint)_settlements.Count && WaterworksRunning(_settlements[settlementId]) ? WaterworksEndemic : Fix64.One;

    /// <summary>The town has the clean water that lifts BLD-18's crowding fever: a working pump house or a sewer.</summary>
    private bool CleanWaterIn(SettlementState s) => IndustryChain && (WaterworksRunning(s) || SewerStands(s));

    // ---- fixtures ---------------------------------------------------------------------------------------

    internal bool FixtureWaterworksRunning(int settlementIndex) => WaterworksRunning(_settlements[settlementIndex]);
    internal bool FixtureSewerStands(int settlementIndex) => SewerStands(_settlements[settlementIndex]);
    internal Fix64 FixtureSewerHousingFactor(int settlementIndex) => SewerHousingFactor(_settlements[settlementIndex]);
    internal Fix64 FixtureWaterworksEndemicFactor(int settlementIndex) => WaterworksEndemicFactor(settlementIndex);
    internal bool FixtureCleanWater(int settlementIndex) => CleanWaterIn(_settlements[settlementIndex]);
    internal Fix64 FixtureSanitation(int settlementIndex) { SettlementState s = _settlements[settlementIndex]; return ComputeSanitation(s, Population(s.Id)); }
}
