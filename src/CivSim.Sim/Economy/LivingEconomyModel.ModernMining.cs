using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>Persistent Modern mining scars (docs/MVP/42 §5.2). Visual overlays are supplied by the view layer.</summary>
public sealed partial class LivingEconomyModel
{
    private const uint ModernOpenPitSnapshotMagic = 0x5449_504F; // "OPIT" little-endian
    private const ulong ModernOpenPitHashTag = 0x4D4F_444F_5049_5431; // "MODOPIT1"
    private bool[]? _modernOpenPitScars;

    private void MarkModernOpenPitScar(int civilization, int tile)
    {
        if (!ModernChain || !Done(civilization, "MIN-14") || _world.Deposit(tile).Depth > 1) return;
        _modernOpenPitScars ??= new bool[_world.TileCount];
        _modernOpenPitScars[tile] = true;
    }

    internal bool ModernOpenPitScarAt(int tile)
        => ModernChain && _modernOpenPitScars is { } scars && (uint)tile < (uint)scars.Length && scars[tile];

    private void HashModernOpenPitScars(ref StateHasher hash)
    {
        if (!ModernChain || _modernOpenPitScars is not { } scars) return;
        bool any = false;
        for (int tile = 0; tile < scars.Length; tile++)
        {
            if (!scars[tile]) continue;
            if (!any) { hash.Add(ModernOpenPitHashTag); any = true; }
            hash.Add(tile);
        }
    }

    private void WriteModernOpenPitScars(BinaryWriter writer)
    {
        if (!ModernChain) return;
        writer.Write(ModernOpenPitSnapshotMagic);
        int count = 0;
        if (_modernOpenPitScars is { } scars) for (int tile = 0; tile < scars.Length; tile++) if (scars[tile]) count++;
        writer.Write(count);
        if (_modernOpenPitScars is not { } tiles) return;
        for (int tile = 0; tile < tiles.Length; tile++) if (tiles[tile]) writer.Write(tile);
    }

    private void ReadModernOpenPitScars(BinaryReader reader)
    {
        if (!ModernChain) return;
        if (reader.ReadUInt32() != ModernOpenPitSnapshotMagic) throw new InvalidDataException("Modern snapshot has no open-pit scar tail.");
        int count = reader.ReadInt32();
        if (count < 0 || count > _world.TileCount) throw new InvalidDataException("Invalid Modern open-pit scar count.");
        _modernOpenPitScars = count == 0 ? null : new bool[_world.TileCount];
        int previous = -1;
        for (int n = 0; n < count; n++)
        {
            int tile = reader.ReadInt32();
            if (tile <= previous || tile >= _world.TileCount)
                throw new InvalidDataException("Invalid Modern open-pit scar tile.");
            var deposit = _world.Deposit(tile);
            if (deposit.Kind == DepositKind.None || deposit.Depth > 1)
                throw new InvalidDataException("Invalid Modern open-pit scar tile.");
            previous = tile;
            _modernOpenPitScars![tile] = true;
        }
    }
}
