using System;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>What one town of the viewer's shows of the Industry chapter (WP-E7-12; docs/MVP/41 §9): smoke and unrest, the idle mill and the strike, the line and the wire, the lit city, the clean water, the institutes.</summary>
public readonly record struct IndustryTownReadout(
    int Pollution, int Unrest, bool Strike, int StrikeRun,
    byte Rail, byte Telegraph, byte Cable, bool Lit, bool Sewer, byte Waterworks, bool Terrace, byte Polytechnic, byte Museum,
    int WattEngines, int Mills, int Converters, int Generators, int Teachers, byte UnrestWhy = 0);

public sealed partial class LivingEconomyModel
{
    /// <summary>The Industry readout of a town (zero outside an Industry match). The view frame calls it for the viewer's own towns only.</summary>
    public IndustryTownReadout IndustryTown(int settlementIndex)
    {
        if (!IndustryChain || (uint)settlementIndex >= (uint)_settlements.Count) return default;
        SettlementState s = _settlements[settlementIndex];
        byte rail = RailCount(s) == 0 ? (byte)0 : RailCut(s) ? (byte)3 : RailRunning(s) ? (byte)2 : (byte)1;
        byte telegraph = TelegraphCount(s) == 0 ? (byte)0 : TelegraphRunning(s) ? (byte)2 : (byte)1;
        byte cable = CableCount(s) == 0 ? (byte)0 : CableRunning(s) ? (byte)2 : (byte)1;
        bool lit = GasworksCount(s) > 0 && s.Civic is { Tier: >= 2 } && Stock(s, DiscoverySlot(DiscoveryGood.Coal)) > Fix64.Zero;
        byte waterworks = WaterworksCount(s) == 0 ? (byte)0 : WaterworksRunning(s) ? (byte)2 : (byte)1;
        byte polytechnic = PolytechnicCount(s) == 0 ? (byte)0 : PolytechnicStaffed(s) ? (byte)2 : (byte)1;
        byte museum = MuseumCount(s) == 0 ? (byte)0 : MuseumStaffed(s) ? (byte)2 : (byte)1;
        (int puddling, int converters, int generators) = MillsRunning(s);
        return new IndustryTownReadout(
            Math.Clamp(PollutionAt(s.SiteTile).RoundToInt(), 0, 100), FactoryTown(s) ? Math.Clamp(UnrestOf(s), 0, 100) : 0, StrikeOn(s), StrikeRunOf(s),
            rail, telegraph, cable, lit, SewerStands(s), waterworks, TerraceBlockCount(s) > 0, polytechnic, museum,
            WattCount(s), puddling, converters, generators, TeachersHeld(s), FactoryTown(s) ? UnrestWhyOf(s) : (byte)0);
    }

    /// <summary>The civilization's built coal camps and how many of them have run their seam dry (N-T2, the coal budget): a diagnostic for the large sample.</summary>
    public (int Camps, int Exhausted) CoalCampStats(int civ)
    {
        int camps = 0, dry = 0;
        if (!DiscoveryChain) return (0, 0);
        foreach (MiningCampState camp in _camps)
        {
            if (!camp.Built || _settlements[camp.Parent].Civilization != civ || _world.Deposit(camp.Tile).Kind != DepositKind.Coal) continue;
            camps++;
            if (_ore[camp.Tile] <= Fix64.Zero) dry++;
        }
        return (camps, dry);
    }

    /// <summary>The pollution hazard factor of a town's adults (1 in clean air): the harness weighs pollution deaths with it (N-T5).</summary>
    public Fix64 PollutionFactorAt(int settlementIndex) => IndustryChain && (uint)settlementIndex < (uint)_settlements.Count ? PollutionHazardFactor(settlementIndex) : Fix64.One;

    /// <summary>A settlement's tier: 0 village, 1 Town, 2 City (the sample counts Cities).</summary>
    public int CivicTier(int settlementIndex) => (uint)settlementIndex < (uint)_settlements.Count && _settlements[settlementIndex].Civic is { } c ? c.Tier : 0;

    /// <summary>Whether the civilization is in a bust year now (TRD-12), for the view's trade card.</summary>
    public bool InBustYear(int civ) => IndustryChain && BustYear(civ);

    /// <summary>
    /// The offshore banks the civilization's fleets have fished out (HNT-13): water tiles in the range of one of its fleet towns whose bank holds almost nothing (under a twentieth
    /// of its cap). Fills <paramref name="tiles"/> in ascending tile order and returns the count; a fished-out bank is visible and recovers if left alone.
    /// </summary>
    public int FishedOutBanks(int civ, int[] tiles)
    {
        if (!IndustryChain) return 0;
        int n = 0;
        Fix64 low = BankFishCap / 20;
        var seen = new System.Collections.Generic.SortedSet<int>();
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || !OffshoreFleet(s)) continue;
            foreach (int tile in RangeTiles(s.SiteTile))
                if (FleetWater(s, tile) && IsFishBank(_world.Tile(tile)) && _fishStock[tile] < low) seen.Add(tile);
        }
        foreach (int tile in seen)
        {
            if (n >= tiles.Length) break;
            tiles[n++] = tile;
        }
        return n;
    }
}
