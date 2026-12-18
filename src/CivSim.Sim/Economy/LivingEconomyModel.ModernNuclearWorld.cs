using System;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>Persistent per-tile fallout and short nuclear-winter effects (docs/MVP/43 §6.5.3).</summary>
public sealed partial class LivingEconomyModel
{
    private static readonly Fix64 ModernNuclearFalloutAnnualDecay = Fix64.FromRatio(95, 100);
    private static readonly Fix64 ModernNuclearWinterStackLoss = Fix64.FromRatio(5, 100);
    private static readonly ulong ModernNuclearWorldHashTag = 0x4D4F_444E_554B_4531; // "MODNUKE1"
    private static readonly ulong ModernFalloutMortalityHashTag = 0x4D4F_444E_554B_4532; // "MODNUKE2"
    private const uint ModernNuclearWorldSnapshotMagic = 0x334B554E; // "NUK3" little-endian
    private const uint ModernNuclearWorldPackedSnapshotMagic = 0x324B554E; // "NUK2" little-endian
    private const uint ModernNuclearWorldLegacySnapshotMagic = 0x4E4B554E; // "NUKN" little-endian
    private const uint ModernFalloutMortalitySnapshotMagic = 0x4D4F_5246; // "FROM" little-endian

    private Fix64[]? _modernNuclearFallout;
    // Independent counts encode strike stacks with 1, 2, 3, or 4 seasons remaining.
    // The applied yield loss is capped separately, so later strikes still extend the winter.
    private readonly long[] _modernNuclearWinterDurationCounts = new long[4];

    internal Fix64 ModernFalloutAt(int tile)
        => ModernChain && _modernNuclearFallout is { } fallout && unchecked((uint)tile) < unchecked((uint)fallout.Length)
            ? fallout[tile] : Fix64.Zero;

    internal bool ModernTileBlockedByFallout(int tile) => ModernFalloutAt(tile) > Fix64.FromInt(50);

    private Fix64 ModernNuclearYieldFactor(int tile)
    {
        Fix64 falloutFactor = Fix64.One - ModernFalloutAt(tile) / Fix64.FromInt(100);
        Fix64 winterFactor = Fix64.One - ModernNuclearWinterStackLoss * Fix64.FromInt(ModernNuclearWinterStacks);
        return Fix64.Clamp(falloutFactor, Fix64.Zero, Fix64.One) * Fix64.Clamp(winterFactor, Fix64.FromRatio(3, 4), Fix64.One);
    }

    internal Fix64 FixtureModernNuclearYieldFactor(int tile) => ModernNuclearYieldFactor(tile);

    private int ModernNuclearWinterStacks
    {
        get
        {
            int cappedTotal = 0;
            foreach (long count in _modernNuclearWinterDurationCounts)
            {
                if (count >= 5 - cappedTotal) return 5;
                cappedTotal += (int)count;
            }
            return cappedTotal;
        }
    }

    private long ModernNuclearWinterCount(int seasonsRemaining)
        => _modernNuclearWinterDurationCounts[seasonsRemaining - 1];

    private void SetModernNuclearWinterCount(int seasonsRemaining, long count)
    {
        _modernNuclearWinterDurationCounts[seasonsRemaining - 1] = count;
    }

    private Fix64 ModernFalloutAdultHazardFactor(int settlementId)
    {
        if (!ModernChain || (uint)settlementId >= (uint)_settlements.Count) return Fix64.One;
        return Fix64.One + ModernFalloutAt(_settlements[settlementId].SiteTile) / Fix64.FromInt(200);
    }

    /// <summary>Applies one strike's local fallout, shared climate pulse and four-season yield penalty.</summary>
    internal void ApplyModernNuclearFallout(int centerTile)
    {
        if (!ModernChain || unchecked((uint)centerTile) >= unchecked((uint)_world.TileCount)) return;
        _modernNuclearFallout ??= new Fix64[_world.TileCount];
        SetFalloutAtLeast(centerTile, Fix64.FromInt(100));
        Span<int> neighbors = stackalloc int[6];
        Span<int> outer = stackalloc int[6];
        int count = HexGrid.Neighbors(centerTile, _world.Width, _world.Height, neighbors);
        for (int i = 0; i < count; i++) SetFalloutAtLeast(neighbors[i], Fix64.FromInt(50));
        for (int i = 0; i < count; i++)
        {
            int outerCount = HexGrid.Neighbors(neighbors[i], _world.Width, _world.Height, outer);
            for (int j = 0; j < outerCount; j++)
                if (outer[j] != centerTile && HexGrid.Distance(outer[j], centerTile, _world.Width) == 2)
                    SetFalloutAtLeast(outer[j], Fix64.FromInt(25));
        }
        RecordModernNuclearClimatePulse(Fix64.FromRatio(5, 100));
        long fourSeasonStacks = ModernNuclearWinterCount(4);
        if (fourSeasonStacks < long.MaxValue)
            SetModernNuclearWinterCount(4, fourSeasonStacks + 1);
    }

    /// <summary>Leaves the documented 50-point, works-tile fallout from an enrichment accident, with no detonation effects.</summary>
    internal void ApplyModernNuclearAccidentFallout(int tile)
    {
        if (!ModernChain || unchecked((uint)tile) >= unchecked((uint)_world.TileCount)) return;
        _modernNuclearFallout ??= new Fix64[_world.TileCount];
        SetFalloutAtLeast(tile, Fix64.FromInt(50));
    }

    private void SetFalloutAtLeast(int tile, Fix64 value)
    {
        if (_modernNuclearFallout![tile] < value) _modernNuclearFallout[tile] = value;
    }

    private void AdvanceModernNuclearWorld(int season)
    {
        if (!ModernChain) return;
        for (int remaining = 1; remaining < 4; remaining++)
            _modernNuclearWinterDurationCounts[remaining - 1] = ModernNuclearWinterCount(remaining + 1);
        _modernNuclearWinterDurationCounts[3] = 0;
        if (season % 4 != 3 || _modernNuclearFallout is not { } fallout) return;
        bool any = false;
        for (int tile = 0; tile < fallout.Length; tile++)
        {
            if (fallout[tile] <= Fix64.Zero) continue;
            fallout[tile] *= ModernNuclearFalloutAnnualDecay;
            if (fallout[tile] < Fix64.FromRatio(1, 100)) fallout[tile] = Fix64.Zero;
            any |= fallout[tile] > Fix64.Zero;
        }
        if (!any) _modernNuclearFallout = null;
    }

    private void HashModernNuclearWorld(ref StateHasher hash)
    {
        if (!ModernChain) return;
        bool any = false;
        foreach (long winterCount in _modernNuclearWinterDurationCounts) any |= winterCount != 0;
        if (_modernNuclearFallout is { } fallout)
            for (int tile = 0; tile < fallout.Length && !any; tile++) any = fallout[tile] > Fix64.Zero;
        if (!any) return;
        hash.Add(ModernNuclearWorldHashTag);
        foreach (long winterCount in _modernNuclearWinterDurationCounts) hash.Add(winterCount);
        if (_modernNuclearFallout is not { } values) { hash.Add(0); return; }
        int count = 0;
        foreach (Fix64 value in values) if (value > Fix64.Zero) count++;
        hash.Add(count);
        for (int tile = 0; tile < values.Length; tile++)
            if (values[tile] > Fix64.Zero) { hash.Add(tile); hash.Add(values[tile]); }
    }

    private void WriteModernNuclearWorld(BinaryWriter writer)
    {
        if (!ModernChain) return;
        writer.Write(ModernNuclearWorldSnapshotMagic);
        foreach (long winterCount in _modernNuclearWinterDurationCounts) writer.Write(winterCount);
        int falloutCount = 0;
        if (_modernNuclearFallout is { } fallout) foreach (Fix64 value in fallout) if (value > Fix64.Zero) falloutCount++;
        writer.Write(falloutCount);
        if (_modernNuclearFallout is not { } values) return;
        for (int tile = 0; tile < values.Length; tile++)
            if (values[tile] > Fix64.Zero) { writer.Write(tile); writer.Write(values[tile].Raw); }
    }

    private void ReadModernNuclearWorld(BinaryReader reader)
    {
        if (!ModernChain) return;
        uint magic = reader.ReadUInt32();
        Array.Clear(_modernNuclearWinterDurationCounts);
        if (magic == ModernNuclearWorldLegacySnapshotMagic)
        {
            byte seasonsRemaining = reader.ReadByte();
            byte stacks = reader.ReadByte();
            if (seasonsRemaining > 4 || stacks > 5 || (seasonsRemaining == 0) != (stacks == 0))
                throw new InvalidDataException("Modern snapshot contains invalid legacy nuclear-winter state.");
            if (stacks > 0) SetModernNuclearWinterCount(seasonsRemaining, stacks);
        }
        else if (magic == ModernNuclearWorldPackedSnapshotMagic)
        {
            ushort packedCounts = reader.ReadUInt16();
            int totalStacks = 0;
            for (int remaining = 1; remaining <= 4; remaining++)
            {
                int durationCount = (packedCounts >> ((remaining - 1) * 3)) & 7;
                if (durationCount > 5) throw new InvalidDataException("Modern snapshot contains invalid nuclear-winter state.");
                totalStacks += durationCount;
                SetModernNuclearWinterCount(remaining, durationCount);
            }
            if (totalStacks > 5 || (packedCounts & 0xF000) != 0)
                throw new InvalidDataException("Modern snapshot contains invalid nuclear-winter state.");
        }
        else if (magic == ModernNuclearWorldSnapshotMagic)
        {
            for (int remaining = 1; remaining <= 4; remaining++)
            {
                long durationCount = reader.ReadInt64();
                if (durationCount < 0)
                    throw new InvalidDataException("Modern snapshot contains invalid nuclear-winter state.");
                SetModernNuclearWinterCount(remaining, durationCount);
            }
        }
        else throw new InvalidDataException("Modern snapshot has no nuclear fallout tail.");
        int count = reader.ReadInt32();
        if (count < 0 || count > _world.TileCount) throw new InvalidDataException("Modern snapshot contains an invalid fallout count.");
        _modernNuclearFallout = count == 0 ? null : new Fix64[_world.TileCount];
        int previousTile = -1;
        for (int i = 0; i < count; i++)
        {
            int tile = reader.ReadInt32();
            Fix64 value = Fix64.FromRaw(reader.ReadInt64());
            if (tile <= previousTile || tile >= _world.TileCount || value <= Fix64.Zero || value > Fix64.FromInt(100))
                throw new InvalidDataException("Modern snapshot contains invalid fallout state.");
            _modernNuclearFallout![tile] = value;
            previousTile = tile;
        }
    }

    private void HashModernFalloutMortality(ref StateHasher hash)
    {
        if (!ModernChain) return;
        bool any = false;
        foreach (int deaths in _lastNuclearFalloutDeathsByAgeBand) any |= deaths != 0;
        foreach (Fix64 hazard in _lastExpectedNuclearFalloutHazardsByAgeBand) any |= hazard != Fix64.Zero;
        foreach (Fix64 hazard in _lastExpectedNuclearFalloutHazardsByExactAge) any |= hazard != Fix64.Zero;
        if (!any) return;
        hash.Add(ModernFalloutMortalityHashTag);
        hash.Add(_lastNuclearFalloutDeathsByAgeBand);
        hash.Add(_lastExpectedNuclearFalloutHazardsByAgeBand);
        hash.Add(_lastExpectedNuclearFalloutHazardsByExactAge);
    }

    private void WriteModernFalloutMortality(BinaryWriter writer)
    {
        if (!ModernChain) return;
        writer.Write(ModernFalloutMortalitySnapshotMagic);
        foreach (int deaths in _lastNuclearFalloutDeathsByAgeBand) writer.Write(deaths);
        foreach (Fix64 hazard in _lastExpectedNuclearFalloutHazardsByAgeBand) writer.Write(hazard.Raw);
        foreach (Fix64 hazard in _lastExpectedNuclearFalloutHazardsByExactAge) writer.Write(hazard.Raw);
    }

    private void ReadModernFalloutMortality(BinaryReader reader)
    {
        if (!ModernChain) return;
        if (reader.ReadUInt32() != ModernFalloutMortalitySnapshotMagic)
            throw new InvalidDataException("Modern snapshot has no fallout-mortality diagnostics tail.");
        for (int i = 0; i < _lastNuclearFalloutDeathsByAgeBand.Length; i++)
        {
            int deaths = reader.ReadInt32();
            if (deaths < 0) throw new InvalidDataException("Modern snapshot contains a negative fallout-death count.");
            _lastNuclearFalloutDeathsByAgeBand[i] = deaths;
        }
        for (int i = 0; i < _lastExpectedNuclearFalloutHazardsByAgeBand.Length; i++)
        {
            Fix64 hazard = Fix64.FromRaw(reader.ReadInt64());
            if (hazard < Fix64.Zero) throw new InvalidDataException("Modern snapshot contains a negative fallout hazard.");
            _lastExpectedNuclearFalloutHazardsByAgeBand[i] = hazard;
        }
        for (int i = 0; i < _lastExpectedNuclearFalloutHazardsByExactAge.Length; i++)
        {
            Fix64 hazard = Fix64.FromRaw(reader.ReadInt64());
            if (hazard < Fix64.Zero) throw new InvalidDataException("Modern snapshot contains a negative exact-age fallout hazard.");
            _lastExpectedNuclearFalloutHazardsByExactAge[i] = hazard;
        }
    }
}
