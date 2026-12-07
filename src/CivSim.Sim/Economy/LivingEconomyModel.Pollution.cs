using System;
using System.IO;
using CivSim.Sim.Numerics;
using CivSim.Sim.Core;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>
/// The factory town's pollution (WP-E7-7 slice 1, docs/MVP/41 §5.3). From a civilization's own KEY-7 its works write to a per-tile pollution value, 0 to 100, at the
/// site and its neighbours, fading a tenth a season; before KEY-7 the E6 soot rule runs unchanged. Adults and elders on a polluted tile take more endemic, epidemic and
/// injury deaths (x(1 + 0.3 P / 100)) and the fields there yield less (-20% at 100). FIR-16 cuts what a works emits (typed <c>pollution_emitted</c> x0.6) and moves a part of what
/// remains to the tiles two away: moved, not erased. Nothing here runs outside the Industry chapter; the array is hashed and snapshotted only there.
/// </summary>
public sealed partial class LivingEconomyModel
{
    private static readonly Fix64 PollutionCap = Fix64.FromInt(100);
    /// <summary>Pollution a season per works at its own tile and at each tile beside it (provisional: a single works settles near 30, three near the cap).</summary>
    private static readonly Fix64 PollutionAtSite = Fix64.FromInt(3), PollutionAtNeighbor = Fix64.FromRatio(3, 2);
    /// <summary>FIR-16's tall stacks move this share of a site's emission to the tiles two away (provisional).</summary>
    private static readonly Fix64 StackSpreadShare = Fix64.FromRatio(3, 10);
    /// <summary>The hazard of an adult or elder rises by this share of the pollution (P / 100), and the yield of a field falls by this share (provisional).</summary>
    private static readonly Fix64 PollutionHazardShare = Fix64.FromRatio(3, 10), PollutionYieldLoss = Fix64.FromRatio(2, 10);
    /// <summary>A railway town writes half a works' worth of smoke for its line.</summary>
    private static readonly Fix64 RailSmokeWorks = Fix64.Half;

    private const uint PollutionSnapshotMagic = 0x4C4C_4F50; // "POLL" little-endian
    private const ulong PollutionTag = 0x504F_4C4C_5554_4531; // "POLLUTE1"

    private Fix64[]? _pollution;

    internal Fix64 PollutionAt(int tile) => _pollution is { } p && (uint)tile < (uint)p.Length ? p[tile] : Fix64.Zero;

    /// <summary>True once the civilization has its own KEY-7 in an Industry match: from then its works write pollution instead of soot.</summary>
    private bool PollutionOn(int civ) => IndustryChain && Done(civ, "KEY-7");

    /// <summary>The works a town is running that smoke: Industry plants and trains, Modern fossil power, and staffed oil wells and refineries.</summary>
    private Fix64 PollutionWorks(SettlementState s)
    {
        int n = (FactoryCoverage(s) > Fix64.Zero ? FactoryCount(s) : 0) + SootWorks(s);
        Fix64 engineWorks = SteamPowerHours(s) > Fix64.Zero ? Fix64.FromInt(EngineCount(s)) : Fix64.Zero;
        if (ModernChain && Done(s.Civilization, "NRG-17")) engineWorks *= Fix64.FromRatio(7, 10);
        if (ModernChain) n += ModernOilOperators(s) + ModernRefineryOperators(s);
        if (ModernChain && Done(s.Civilization, "HUS-13")) n += s.Structures[(int)Structure.Pasture];
        if (IronWorksCount(s, IronStructure.CokeOven) > 0 && Stock(s, DiscoverySlot(DiscoveryGood.Coal)) > Fix64.Zero) n += IronWorksCount(s, IronStructure.CokeOven);
        if (GasworksCount(s) > 0 && Stock(s, DiscoverySlot(DiscoveryGood.Coal)) > Fix64.Zero) n += GasworksCount(s);
        Fix64 reactorWorks = ModernChain ? Fix64.FromRatio(1, 20) * Fix64.FromInt(StaffedNuclearReactorCount(s)) : Fix64.Zero;
        Fix64 works = Fix64.FromInt(n) + engineWorks + reactorWorks;
        if (ModernChain && s.ModernGridFuelUsed > Fix64.Zero)
        {
            Fix64 stationWorks = s.ModernGridFuelUsed / ModernStationCoalPerSeason;
            if (Done(s.Civilization, "NRG-17")) stationWorks *= Fix64.FromRatio(7, 10);
            works += stationWorks;
        }
        if (RailRunning(s)) works += RailSmokeWorks;
        return works;
    }

    /// <summary>The settlement's per-season site emissions, using the same source and controls as the shared Modern climate ledger.</summary>
    internal Fix64 ModernSettlementEmissions(int settlementIndex)
    {
        if (!ModernChain || (uint)settlementIndex >= (uint)_settlements.Count) return Fix64.Zero;
        SettlementState s = _settlements[settlementIndex];
        if (!PollutionOn(s.Civilization)) return Fix64.Zero;
        return (PollutionWorks(s) + ModernMotorEmissionWorks(s, s.ModernMotorFuelUsed)) *
            PollutionAtSite * Modifier(s.Civilization, "pollution_emitted");
    }

    /// <summary>Season step: a civilization past its own KEY-7 writes pollution to the site, the ring beside it and, with tall stacks, the tiles two away.</summary>
    private void EmitPollution(SettlementState s)
    {
        if (!PollutionOn(s.Civilization)) return;
        Fix64 works = PollutionWorks(s);
        if (works <= Fix64.Zero) return;
        Fix64 scale = Modifier(s.Civilization, "pollution_emitted");
        Fix64 site = works * PollutionAtSite * scale, ring = works * PollutionAtNeighbor * scale;
        AccumulateModernClimateEmissions(s, site);
        _pollution ??= new Fix64[_world.TileCount];
        Fix64 moved = Fix64.Zero;
        if (Done(s.Civilization, "FIR-16"))
        {
            int far = 0;
            foreach (int tile in RangeTiles(s.SiteTile)) if (HexGrid.Distance(s.SiteTile, tile, _world.Width) == 2) far++;
            if (far > 0) { moved = site * StackSpreadShare; site -= moved; moved /= far; }
        }
        AddPollution(s.SiteTile, site);
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            int d = HexGrid.Distance(s.SiteTile, tile, _world.Width);
            if (d == 1) AddPollution(tile, ring);
            else if (d == 2 && moved > Fix64.Zero) AddPollution(tile, moved);
        }
    }

    /// <summary>CHM-13 plastic conversion adds one standard works-unit of pollution per recipe batch.</summary>
    private void EmitModernPetrochemicalPollution(SettlementState s, Fix64 batches)
    {
        if (!ModernChain || !Done(s.Civilization, "CHM-13") || !PollutionOn(s.Civilization) || batches <= Fix64.Zero) return;
        Fix64 scale = Modifier(s.Civilization, "pollution_emitted");
        Fix64 site = batches * PollutionAtSite * scale;
        Fix64 neighbor = batches * PollutionAtNeighbor * scale;
        AccumulateModernClimateEmissions(s, site);
        _pollution ??= new Fix64[_world.TileCount];
        AddPollution(s.SiteTile, site);
        foreach (int tile in RangeTiles(s.SiteTile))
            if (HexGrid.Distance(s.SiteTile, tile, _world.Width) == 1) AddPollution(tile, neighbor);
    }

    /// <summary>Modern mobile engines use the same 10 L per works emission scale as fossil power stations.</summary>
    private void EmitModernMotorPollution(SettlementState s, Fix64 fuelUsed)
    {
        if (!ModernChain || !PollutionOn(s.Civilization) || fuelUsed <= Fix64.Zero) return;
        Fix64 works = ModernMotorEmissionWorks(s, fuelUsed) * Modifier(s.Civilization, "pollution_emitted");
        Fix64 site = works * PollutionAtSite, neighbor = works * PollutionAtNeighbor;
        AccumulateModernClimateEmissions(s, site);
        _pollution ??= new Fix64[_world.TileCount];
        AddPollution(s.SiteTile, site);
        foreach (int tile in RangeTiles(s.SiteTile))
            if (HexGrid.Distance(s.SiteTile, tile, _world.Width) == 1) AddPollution(tile, neighbor);
    }

    private Fix64 ModernMotorEmissionWorks(SettlementState s, Fix64 fuelUsed)
    {
        if (!ModernChain || !PollutionOn(s.Civilization) || fuelUsed <= Fix64.Zero) return Fix64.Zero;
        Fix64 works = fuelUsed / ModernStationCoalPerSeason;
        return Done(s.Civilization, "NRG-17") ? works * Fix64.FromRatio(7, 10) : works;
    }

    private void AddPollution(int tile, Fix64 amount) => _pollution![tile] = Fix64.Min(PollutionCap, _pollution[tile] + amount);

    /// <summary>The pollution of the whole map fades by a tenth each season (called from the per-tile season step).</summary>
    private void DecayPollution(int tile)
    {
        if (_pollution is not { } p || p[tile] == Fix64.Zero) return;
        Fix64 left = p[tile] - p[tile] / 10;
        p[tile] = left < Fix64.FromRatio(1, 100) ? Fix64.Zero : left;
    }

    /// <summary>The factor on the endemic, epidemic and injury hazards of an adult or elder in this settlement (exactly 1 outside Industry and in clean air).</summary>
    private Fix64 PollutionHazardFactor(int settlementId)
    {
        if (!IndustryChain || _pollution is null || (uint)settlementId >= (uint)_settlements.Count) return Fix64.One;
        Fix64 p = _pollution[_settlements[settlementId].SiteTile];
        return p <= Fix64.Zero ? Fix64.One : Fix64.One + PollutionHazardShare * p / PollutionCap;
    }

    private HazardBreakdown ScalePollutionHazards(HazardBreakdown h, Fix64 factor)
        => factor == Fix64.One ? h : h with { Endemic = h.Endemic * factor, Epidemic = h.Epidemic * factor, Injury = h.Injury * factor };

    /// <summary>The yield factor of a field on this tile: 1 in clean air, 0.8 at pollution 100 (exactly 1 outside Industry).</summary>
    private Fix64 PollutionYieldFactor(int tile)
    {
        if (!IndustryChain || _pollution is null) return Fix64.One;
        Fix64 p = _pollution[tile];
        return p <= Fix64.Zero ? Fix64.One : Fix64.One - PollutionYieldLoss * p / PollutionCap;
    }

    // ---- snapshot and hash ------------------------------------------------------------------------------

    private void HashPollution(ref StateHasher hash)
    {
        if (!IndustryChain || _pollution is not { } p) return;
        bool any = false;
        for (int t = 0; t < p.Length; t++)
        {
            if (p[t] == Fix64.Zero) continue;
            if (!any) { hash.Add(PollutionTag); any = true; }
            hash.Add(t);
            hash.Add(p[t]);
        }
    }

    private void WritePollution(BinaryWriter writer)
    {
        if (!IndustryChain) return;
        writer.Write(PollutionSnapshotMagic);
        int count = 0;
        if (_pollution is { } p) for (int t = 0; t < p.Length; t++) if (p[t] != Fix64.Zero) count++;
        writer.Write(count);
        if (_pollution is not { } q) return;
        for (int t = 0; t < q.Length; t++)
        {
            if (q[t] == Fix64.Zero) continue;
            writer.Write(t);
            writer.Write(q[t].Raw);
        }
    }

    private void ReadPollution(BinaryReader reader)
    {
        if (!IndustryChain) return;
        if (reader.ReadUInt32() != PollutionSnapshotMagic) throw new InvalidDataException("The snapshot has no Industry pollution section.");
        int count = reader.ReadInt32();
        if (count < 0 || count > _world.TileCount) throw new InvalidDataException("Invalid Industry pollution tile count.");
        _pollution = count == 0 ? null : new Fix64[_world.TileCount];
        int previous = -1;
        for (int n = 0; n < count; n++)
        {
            int tile = reader.ReadInt32();
            if (tile <= previous || tile >= _world.TileCount) throw new InvalidDataException("Invalid Industry pollution tile index.");
            previous = tile;
            Fix64 value = Fix64.FromRaw(reader.ReadInt64());
            if (value < Fix64.Zero || value > PollutionCap) throw new InvalidDataException("Invalid Industry pollution amount.");
            _pollution![tile] = value;
        }
    }

    // ---- fixtures ---------------------------------------------------------------------------------------

    internal Fix64 FixturePollutionAt(int tile) => PollutionAt(tile);
    internal void FixtureSetPollution(int tile, Fix64 value) { _pollution ??= new Fix64[_world.TileCount]; _pollution[tile] = Fix64.Clamp(value, Fix64.Zero, PollutionCap); }
    internal Fix64 FixturePollutionHazardFactor(int settlementIndex) => PollutionHazardFactor(settlementIndex);
    internal Fix64 FixturePollutionYieldFactor(int tile) => PollutionYieldFactor(tile);
    internal Fix64 FixturePollutionWorks(int settlementIndex) => PollutionWorks(_settlements[settlementIndex]);
    internal void FixtureEmitPollution(int settlementIndex) => EmitPollution(_settlements[settlementIndex]);
    internal void FixtureClearPollution() => _pollution = null;
    internal Fix64 FixturePollutionTotal() { Fix64 sum = Fix64.Zero; if (_pollution is { } p) foreach (Fix64 v in p) sum += v; return sum; }
    internal int FixturePollutedTiles() { int n = 0; if (_pollution is { } p) foreach (Fix64 v in p) if (v > Fix64.Zero) n++; return n; }
    internal bool FixturePollutionOn(int civ) => PollutionOn(civ);
}
