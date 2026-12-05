using System;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;

namespace CivSim.Sim.Politics;

/// <summary>
/// The balance of power and the law of war (WP-E7-9 slice 3, docs/MVP/41 §5.5, decision D9). DIP-10: once a year, every civilization that has learned it sees its Relations with
/// whichever civilization leads in Legacy slip by 3, the human included (one symmetric rule, no seat is named), and two such civilizations that are neither the leader draw 1
/// closer: a coalition against the leader, not against the human. DIP-11 (international law): the war Cohesion cost of a civilization that has it is halved, and half of its civilians
/// who would have died in a battle are only wounded (a seeded coin a figure and season). Industry only.
/// </summary>
public sealed partial class PoliticsSystem
{
    private int _dip10 = -2, _dip11 = -2;
    private static readonly ulong LawStream = Hash64.OfString("politics.law");

    /// <summary>Relations lost a year against the Legacy leader, and gained between two civilizations that lean on each other (provisional).</summary>
    private const int BalanceDrift = -3, CoalitionDrift = 1;

    private bool HasDip10(int civ)
    {
        if (_dip10 == -2) _dip10 = _research.Catalog.IndexOf("DIP-10");
        return _dip10 >= 0 && (uint)civ < (uint)_civs && _research.IsDone(civ, _dip10);
    }

    private bool HasDip11(int civ)
    {
        if (_dip11 == -2) _dip11 = _research.Catalog.IndexOf("DIP-11");
        return _dip11 >= 0 && (uint)civ < (uint)_civs && _research.IsDone(civ, _dip11);
    }

    /// <summary>The civilization alone in the lead in Legacy, or -1 (a tie at the top, or nobody ahead of zero, has no leader to lean against).</summary>
    private int LegacyLeader()
    {
        int best = -1; Fix64 top = Fix64.Zero, second = Fix64.Zero;
        for (int c = 0; c < _civs; c++)
        {
            Fix64 legacy = (_research.Legacy(c) + _territory.Dominion(c)) * NuclearLegacyFactor(c);
            if (legacy > top) { second = top; top = legacy; best = c; }
            else if (legacy > second) second = legacy;
        }
        return top > second ? best : -1;
    }

    private readonly System.Collections.Generic.List<IndustryNote> _noteScratch = new();

    /// <summary>Tells the Chronicle what the Industry economy noted since the last step (a strike began, firedamp killed miners): politics events, never state of their own.</summary>
    private void DrainIndustryNotes()
    {
        if (!_economy.IndustryChain) return;
        _noteScratch.Clear();
        if (_economy.TakeIndustryNotes(_noteScratch) == 0) return;
        foreach (IndustryNote n in _noteScratch)
        {
            if ((uint)n.Settlement >= (uint)_sCount) continue;
            _events.Add(new PoliticsEvent(_tick, (byte)_sCiv[n.Settlement], n.Kind == IndustryNoteKind.Strike ? PoliticsEventKind.IndustryStrike : PoliticsEventKind.IndustryFiredamp, -1, n.Settlement, n.Kind == IndustryNoteKind.Strike ? n.Count | n.Why << 16 : n.Count)); // a strike packs its run (low 16 bits) and its cause (above)
        }
    }

    /// <summary>Yearly: a civilization whose year is a bust year is told so once, when it begins (TRD-12).</summary>
    private void AnnounceBust()
    {
        if (!_economy.IndustryChain) return;
        for (int c = 0; c < _civs; c++)
            if (_economy.InBustYear(c)) _events.Add(new PoliticsEvent(_tick, (byte)c, PoliticsEventKind.IndustryBust, -1, _season / 4, 0));
    }

    /// <summary>Yearly step (DIP-10): see the type summary.</summary>
    private void BalanceOfPower()
    {
        if (!_economy.IndustryChain) return;
        int leader = LegacyLeader();
        if (leader < 0) return;
        for (int x = 0; x < _civs; x++)
        {
            if (x == leader || !HasDip10(x)) continue;
            if (_dip.Contacted(x, leader) && !_dip.Allied(x, leader)) _dip.Shift(x, leader, BalanceDrift);
            for (int y = x + 1; y < _civs; y++)
                if (y != leader && HasDip10(y) && _dip.Contacted(x, y) && !_dip.AtWar(x, y)) _dip.Shift(x, y, CoalitionDrift);
        }
    }

    /// <summary>A war Cohesion change for a civilization's own town: DIP-11 halves losses, then Concord doubles its remaining military Cohesion cost.</summary>
    private Fix64 WarCohesion(int civ, Fix64 delta)
    {
        if (delta >= Fix64.Zero || !_economy.IndustryChain) return delta;
        delta *= _economy.CivModifier(civ, "war_cohesion_cost"); // WAR-14: casualties are high, a war costs half again as much (typed x1.5)
        if (HasDip11(civ)) delta /= 2;
        if (_economy.ModernChain && CharterOf(civ) == WorldCharter.Concord) delta *= 2;
        return delta;
    }

    /// <summary>Casualties after the law of war: a civilian of a DIP-11 civilization who would have died is, on a seeded coin, wounded instead (soldiers fall as before).</summary>
    private (System.Collections.Generic.List<long> Dead, System.Collections.Generic.List<long> Wounded) LawOfWar(System.Collections.Generic.List<long> dead, System.Collections.Generic.List<long> wounded)
    {
        if (!_economy.IndustryChain || dead.Count == 0) return (dead, wounded);
        var kept = new System.Collections.Generic.List<long>(dead.Count);
        var hurt = new System.Collections.Generic.List<long>(wounded);
        foreach (long id in dead)
        {
            int civ = _economy.CivilianCiv(id);
            if (civ >= 0 && HasDip11(civ) && Pcg32.ForStream(_seed, LawStream, (ulong)id, _season).NextBelow(2) == 0) hurt.Add(id);
            else kept.Add(id);
        }
        return (kept, hurt);
    }

    // ---- army supply and the rail march (WP-E7-10 slice 3, docs/MVP/41 §5.7) ----------------------------------------------

    /// <summary>How far from a town an army it supplies may fight: the base reach, doubled by canned food (FOD-11) where the town holds ten cans.</summary>
    private int SupplyReachOf(int civ, int supplier, bool fief)
    {
        int reach = Sieges.SupplyReach(fief);
        if (!_economy.IndustryChain || !_economy.ArmyRations(supplier)) return reach;
        return (Fix64.FromInt(reach) * _economy.ArmySupplyMultiplier(civ)).FloorToInt();
    }

    /// <summary>The settlement of a civilization on a tile whose rail line to the capital is running (-2 for the capital itself, -1 for none).</summary>
    private int RailStop(int civ, int tile)
    {
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] != civ || _free[s] || _sTile[s] != tile) continue;
            if (s == _economy.CapitalIndexOf(civ)) return -2;
            return _economy.RailTownRunning(s) ? s : -1;
        }
        return -1;
    }

    /// <summary>
    /// Tiles an army or a party takes on foot, with the rail line's help (TRN-12 rail_travel x5): from a rail town to the capital or back, five times as fast; between two rail towns by way of
    /// the capital, the two legs at x5. Anywhere else the walk is unchanged.
    /// </summary>
    private int RailMarch(int civ, int from, int to, int walk)
    {
        if ((uint)civ >= (uint)_civs) return walk;
        int a = RailStop(civ, from), b = RailStop(civ, to);
        if (a == -1 || b == -1 || a == b) return walk;
        const int Speed = 5;
        if (a == -2 || b == -2) return Math.Max(1, (walk + Speed - 1) / Speed);
        int capitalTile = _sTile[_economy.CapitalIndexOf(civ)];
        long legs = (long)WalkFrom(from)[capitalTile] + WalkFrom(capitalTile)[to];
        return (int)Math.Min(walk, Math.Max(1, (legs + Speed - 1) / Speed));
    }

    internal int FixtureSupplyReachOf(int civ, int supplier, bool fief) => SupplyReachOf(civ, supplier, fief);
    internal int FixtureWalkTiles(int fromSettlement, int toSettlement) => WalkFrom(_sTile[fromSettlement])[_sTile[toSettlement]];
    internal int FixtureRailMarch(int civ, int from, int to) => Travel(civ, from, to);

    /// <summary>The civilization that leads alone in Legacy (what DIP-10's balance of power leans against), or -1; public, for the view.</summary>
    public int LegacyLeaderOf() => LegacyLeader();

    internal void FixtureMarkContact(int a, int b) => _dip.MarkContacted(a, b);
    internal int FixtureRelations(int a, int b) => _dip.Relations(a, b);
    internal void FixtureSetRelations(int a, int b, int value) => _dip.Set(a, b, value);
    internal void FixtureBalanceOfPower() => BalanceOfPower();
    internal int FixtureLegacyLeader() => LegacyLeader();
    internal Fix64 FixtureWarCohesion(int civ, Fix64 delta) => WarCohesion(civ, delta);
    internal (System.Collections.Generic.List<long> Dead, System.Collections.Generic.List<long> Wounded) FixtureLawOfWar(System.Collections.Generic.List<long> dead, System.Collections.Generic.List<long> wounded) => LawOfWar(dead, wounded);
}
