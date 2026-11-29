using System;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>
/// The railway (TRN-12; docs/MVP/41 §5.2, M14 WP-E7-6 slice 1): a link structure from a town to its capital on the same straight line the road, bridge and Cohesion rules use,
/// paid in rails (a rail a tile), labor and sleepers, and fed with a little coal every season for the trains that run on it. A running line moves the town's people and
/// armies five times faster along it (the Cohesion walk shrinks to a fifth), hauls its coal camps' goods twenty times as cheaply and shortens the legs of sharing between two
/// linked towns. A line through a tile of another civilization is cut and carries nothing; so is one with no coal for its trains. Everything here is inert unless the match
/// plays the Industry chapter (<see cref="IndustryChain"/>); the line is a structure count and the trains' coal is the Discovery coal stock, so there is no new state.
/// </summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>Coal a season per tile of line for the trains that run on it (P, e7_power_oracle Part C).</summary>
    private static readonly Fix64 RailCoalPerTileSeason = Fix64.FromRatio(1, 10);
    /// <summary>Haul divisor of a running line for everything its town's camps send home (docs/MVP/41 §5.2: x20, replacing the cart's x5 and the canal's x10).</summary>
    private static readonly Fix64 RailHaulDivisor = Fix64.FromInt(20);

    private int RailCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.Railway) : 0;

    /// <summary>Tiles of line from the capital to this town (the straight line of the road rule, at least one).</summary>
    private int RailTiles(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        return capital < 0 || capital == s.Id ? 1 : Math.Max(1, WalkingTiles(_settlements[capital].SiteTile, s.SiteTile));
    }

    private Fix64 RailBurn(SettlementState s) => RailCoalPerTileSeason * RailTiles(s);

    /// <summary>A line from a town to its capital is wanted where the walk beats the free Overreach distance, or where a coal camp lies three or more tiles out.</summary>
    private bool RailWanted(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id) return false;
        if (WalkingTiles(_settlements[capital].SiteTile, s.SiteTile) > _civic.OverreachFree) return true;
        return FarthestCoalCamp(s) >= 3;
    }

    /// <summary>The line stands and any river on it is bridged. (A cut line or one with no coal is a running question: see <see cref="RailRunning"/>.)</summary>
    private bool RailLinked(SettlementState s)
        => IndustryChain && Done(s.Civilization, "TRN-12") && IronWorksCount(s, IronStructure.Railway) > 0 &&
           (RiversOnLink(s) == 0 || IronWorksCount(s, IronStructure.Bridge) > 0);

    /// <summary>A line is cut where any tile on its straight line belongs to another civilization (a border crossed, an occupation or a siege front).</summary>
    private bool RailCut(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id) return false;
        HexGrid.Coordinates(_settlements[capital].SiteTile, _world.Width, out int fx, out int fy);
        HexGrid.Coordinates(s.SiteTile, _world.Width, out int tx, out int ty);
        int steps = Math.Max(1, HexGrid.Distance(_settlements[capital].SiteTile, s.SiteTile, _world.Width));
        for (int k = 0; k <= steps; k++)
            if (IsRivalTile(s.Civilization, HexGrid.Index(fx + (tx - fx) * k / steps, fy + (ty - fy) * k / steps, _world.Width, _world.Height))) return true;
        return false;
    }

    /// <summary>The line carries trains this season: it is linked, uncut, and the town holds the coal for them.</summary>
    private bool RailRunning(SettlementState s)
        => RailLinked(s) && !RailCut(s) && Stock(s, DiscoverySlot(DiscoveryGood.Coal)) >= RailBurn(s);

    /// <summary>The town's rail line to the capital carries trains this season (WP-E7-10: armies and parties march along it at x5).</summary>
    internal bool RailTownRunning(int settlementIndex) => IndustryChain && (uint)settlementIndex < (uint)_settlements.Count && RailRunning(_settlements[settlementIndex]);

    /// <summary>The capital's settlement index, or -1.</summary>
    internal int CapitalIndexOf(int civ) => CapitalOf(civ);

    /// <summary>Season step: a linked, uncut line burns its coal (nothing is burned, and the line stands idle, when the town has not enough).</summary>
    private void BurnRail(SettlementState s)
    {
        if (!RailLinked(s) || RailCut(s)) return;
        Fix64 burn = RailBurn(s);
        int slot = DiscoverySlot(DiscoveryGood.Coal);
        if (Stock(s, slot) >= burn) AddStock(s, slot, -burn);
    }

    /// <summary>The rails standing in the stores of all the civilization's towns: the line's rails are carried to it by the realm's roads, as the Palace's plate glass is (WP-E7-11).</summary>
    private Fix64 RealmRails(int civ)
    {
        if (!IndustryChain) return Fix64.Zero;
        int slot = IndustrySlot(IndustryGood.Rail);
        Fix64 total = Fix64.Zero;
        foreach (SettlementState o in _settlements) if (IsMember(o, civ)) total += Stock(o, slot);
        return total;
    }

    /// <summary>Pays the rails of a finished line (a rail a tile): the building town's own first, then the realm's other towns in ascending id; all there is, if the realm ran short.</summary>
    private void PayRails(SettlementState s, IronStructure kind)
    {
        if (kind != IronStructure.Railway) return;
        int slot = IndustrySlot(IndustryGood.Rail);
        Fix64 owed = Fix64.FromInt(RailTiles(s));
        Fix64 own = Fix64.Min(owed, Stock(s, slot));
        if (own > Fix64.Zero) { AddStock(s, slot, -own); owed -= own; }
        foreach (SettlementState o in _settlements)
        {
            if (owed <= Fix64.Zero) break;
            if (o.Id == s.Id || !IsMember(o, s.Civilization)) continue;
            Fix64 take = Fix64.Min(owed, Stock(o, slot));
            if (take > Fix64.Zero) { AddStock(o, slot, -take); owed -= take; }
        }
    }

    /// <summary>The longest line a civilization still wants to lay (tiles), for the rolling mills' want; zero when no town wants one.</summary>
    private int RailTilesNeeded(int civ)
    {
        if (!IndustryChain || !Done(civ, "TRN-12")) return 0;
        int capital = CapitalOf(civ), need = 0;
        if (capital < 0) return 0;
        foreach (SettlementState o in _settlements)
        {
            if (!IsMember(o, civ) || o.Id == capital || RailCount(o) > 0 || !RailWanted(o)) continue;
            if (!LandConnected(_settlements[capital].SiteTile, o.SiteTile)) continue;
            need = Math.Max(need, RailTiles(o));
        }
        return need;
    }

    internal Fix64 FixtureRealmRails(int civ) => RealmRails(civ);
    internal int FixtureRailTilesNeeded(int civ) => RailTilesNeeded(civ);
    internal bool FixtureRailRunning(int settlementIndex) => RailRunning(_settlements[settlementIndex]);
    internal bool FixtureRailCut(int settlementIndex) => RailCut(_settlements[settlementIndex]);
    internal int FixtureRailTiles(int settlementIndex) => RailTiles(_settlements[settlementIndex]);
    internal Fix64 FixtureRailHaulDivisor(int settlementIndex, Fix64 divisor)
        => IndustryChain && RailRunning(_settlements[settlementIndex]) ? Fix64.Max(divisor, RailHaulDivisor) : divisor;
    internal int FixtureCapitalOf(int civ) => CapitalOf(civ);
    /// <summary>Tests only: a settlement that is not its capital, is joined to it by land (a river on the line is bridged by the test).</summary>
    internal bool FixtureRailSite(int settlementIndex)
    {
        SettlementState s = _settlements[settlementIndex];
        int capital = CapitalOf(s.Civilization);
        return capital >= 0 && capital != s.Id && LandConnected(_settlements[capital].SiteTile, s.SiteTile);
    }
}
