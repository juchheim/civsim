using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;

namespace CivSim.Sim.Politics;

/// <summary>Modern self-determination partnerships with former overseas colonies (docs/MVP/42 §5.7).</summary>
public sealed partial class PoliticsSystem
{
    private readonly List<(int Civ, int Settlement)> _modernAutonomousColonyAllies = new();

    /// <summary>Whether a still-free former colony has a TER-14 partnership with its former civilization.</summary>
    public bool IsModernAutonomousColonyAlly(int civ, int settlement)
    {
        if (!_economy.ModernChain || (uint)civ >= (uint)_civs || (uint)settlement >= (uint)_sCount ||
            !_free[settlement] || _sCiv[settlement] != civ) return false;
        return _modernAutonomousColonyAllies.Contains((civ, settlement));
    }

    /// <summary>
    /// TER-14 recognizes already-seceded colonies as well as new ones. They remain Free Folk, while their former
    /// civilization opens a friendly trade relationship at the ordinary alliance floor. Free Folk do not contribute
    /// to a civilization's territory, Dominion or research Legacy.
    /// </summary>
    private void RefreshModernAutonomousColonyAllies()
    {
        if (!_economy.ModernChain || _p.Ter14 < 0) return;

        for (int i = _modernAutonomousColonyAllies.Count - 1; i >= 0; i--)
        {
            (int civ, int settlement) = _modernAutonomousColonyAllies[i];
            if ((uint)settlement >= (uint)_sCount || !_free[settlement] || _sCiv[settlement] != civ)
                _modernAutonomousColonyAllies.RemoveAt(i);
        }

        for (int settlement = 0; settlement < _sCount; settlement++)
        {
            if (!_free[settlement]) continue;
            int civ = _sCiv[settlement];
            if ((uint)civ >= (uint)_civs || !_research.IsDone(civ, _p.Ter14) ||
                !_economy.IsBreakawayColony(settlement, civ)) continue;

            (int Civ, int Settlement) ally = (civ, settlement);
            if (_modernAutonomousColonyAllies.Contains(ally)) continue;
            if (FolkTieOf(civ, settlement, create: true) is { } tie)
                tie.Relations = Math.Max(tie.Relations, Diplomacy.AllianceFloor);
            _modernAutonomousColonyAllies.Add(ally);
            _modernAutonomousColonyAllies.Sort(static (a, b) =>
            {
                int civOrder = a.Civ.CompareTo(b.Civ);
                return civOrder != 0 ? civOrder : a.Settlement.CompareTo(b.Settlement);
            });
            _events.Add(new PoliticsEvent(_tick, (byte)civ, PoliticsEventKind.AutonomousColonyAllyFormed,
                -1, settlement, _sPop[settlement]));
        }
    }

    private void HashModernAutonomousColonyAllies(ref StateHasher hash)
    {
        hash.Add(_modernAutonomousColonyAllies.Count);
        foreach ((int civ, int settlement) in _modernAutonomousColonyAllies)
        {
            hash.Add(civ);
            hash.Add(settlement);
        }
    }

    private void WriteModernAutonomousColonyAlliesSnapshot(BinaryWriter writer)
    {
        writer.Write(_modernAutonomousColonyAllies.Count);
        foreach ((int civ, int settlement) in _modernAutonomousColonyAllies)
        {
            writer.Write(civ);
            writer.Write(settlement);
        }
    }

    private void ReadModernAutonomousColonyAlliesSnapshot(BinaryReader reader)
    {
        _modernAutonomousColonyAllies.Clear();
        int count = reader.ReadInt32();
        if (count < 0 || count > (long)_civs * _sCount)
            throw new InvalidDataException("The snapshot contains an invalid autonomous-colony ally count.");
        for (int i = 0; i < count; i++)
        {
            int civ = reader.ReadInt32(), settlement = reader.ReadInt32();
            if ((uint)civ >= (uint)_civs || (uint)settlement >= (uint)_sCount ||
                !_free[settlement] || _sCiv[settlement] != civ ||
                _modernAutonomousColonyAllies.Contains((civ, settlement)))
                throw new InvalidDataException("The snapshot contains an invalid autonomous-colony ally.");
            _modernAutonomousColonyAllies.Add((civ, settlement));
        }
    }
}
