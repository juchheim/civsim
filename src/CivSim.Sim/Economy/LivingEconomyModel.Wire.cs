using System;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>
/// The telegraph and the cable (COM-12, COM-19; docs/MVP/41 §5.2, M14 WP-E7-6 slice 2). A telegraph line is poles from a town to its capital over land; a cable station
/// at the harbor of an overseas colony does the same across the sea, paid in cable. Each is worked by one engineer. A line or cable that is crewed, uncut (no foreign tile on
/// the poles' line; no blockade of the colony's harbor) relieves the town's Overreach by 40%, and **under one cap with GOV-12**: the two together never take off more than 60%.
/// A cabled colony also carries half the sea share of its strain. Everything is inert unless the match plays the Industry chapter; there is no new state (structures and the
/// crews' roles carry it). The generator's electricity is not a precondition (a battery telegraph needs none); it is for the night lights.
/// </summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>Lengths of cable a station is paid in (registry: 4).</summary>
    private const int CableLengths = 4;

    /// <summary>The telegraph's own Overreach relief (the typed row: -40%).</summary>
    private static readonly Fix64 TelegraphRelief = Fix64.FromRatio(4, 10);

    private int TelegraphCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.TelegraphLine) : 0;
    private int CableCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.CableStation) : 0;

    /// <summary>Engineers the town's wire asks for: one for its telegraph end and one for its cable station.</summary>
    private int WireCrewsWanted(SettlementState s)
        => IndustryChain ? (Done(s.Civilization, "COM-12") ? TelegraphCount(s) : 0) + (Done(s.Civilization, "COM-19") ? CableCount(s) : 0) : 0;

    /// <summary>Engineers left for the wire after the engines and the running mills, converters and generators have their crews.</summary>
    private int WireCrewsAvailable(SettlementState s)
    {
        int held = EngineersHeld(s);
        (int p, int c, int g) = MillsRunning(s);
        return Math.Max(0, held - EngineersPerEngine * Math.Min(EngineCount(s), held / EngineersPerEngine) - MillCrewSize * (p + c + g));
    }

    /// <summary>A line of poles is cut where any tile on its line belongs to another civilization (the same rule as a railway's).</summary>
    private bool TelegraphRunning(SettlementState s)
        => IndustryChain && Done(s.Civilization, "COM-12") && TelegraphCount(s) > 0 && !RailCut(s) && WireCrewsAvailable(s) >= 1;

    /// <summary>A cabled colony: a station at its harbor, COM-19, a crew, and the sea not blockaded.</summary>
    private bool CableRunning(SettlementState s)
        => IndustryChain && Done(s.Civilization, "COM-19") && CableCount(s) > 0 && IsColony(s) && SiteAdvisor?.CutOffBySea(s.Id) != true &&
           WireCrewsAvailable(s) >= (Done(s.Civilization, "COM-12") && TelegraphCount(s) > 0 ? 2 : 1);

    private bool WireServes(SettlementState s) => TelegraphRunning(s) || CableRunning(s);

    /// <summary>
    /// The share of Overreach left by the telegraph: 0.6 alone. Together with GOV-12 (which already leaves 0.6) the pair may take off at most 60%, so the telegraph
    /// leaves 2/3 and the product is 0.4; nothing else changes.
    /// </summary>
    private Fix64 WireKeep(int civ)
        => DiscoveryChain && Done(civ, "GOV-12") ? Fix64.FromRatio(2, 3) : Fix64.One - TelegraphRelief;

    /// <summary>Pays the cable of a finished station (all there is, if the store ran short).</summary>
    private void PayCable(SettlementState s, IronStructure kind)
    {
        if (kind != IronStructure.CableStation) return;
        int slot = IndustrySlot(IndustryGood.Cable);
        Fix64 pay = Fix64.Min(Stock(s, slot), Fix64.FromInt(CableLengths));
        if (pay > Fix64.Zero) AddStock(s, slot, -pay);
    }

    internal bool FixtureTelegraphRunning(int settlementIndex) => TelegraphRunning(_settlements[settlementIndex]);
    internal bool FixtureCableRunning(int settlementIndex) => CableRunning(_settlements[settlementIndex]);
    internal Fix64 FixtureWireKeep(int civ) => WireKeep(civ);
    internal Fix64 FixtureAdminReductionAt(int settlementIndex) => AdminReductionAt(_settlements[settlementIndex]);
    internal int FixtureWireCrewsAvailable(int settlementIndex) => WireCrewsAvailable(_settlements[settlementIndex]);
}
