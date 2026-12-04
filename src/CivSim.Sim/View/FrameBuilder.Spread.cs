using System;

namespace CivSim.Sim.View;

public sealed partial class FrameBuilder
{
    /// <summary>How long a jump of sickness stays on the map: three years, twelve seasons (docs/MVP/32 §8.4; view only).</summary>
    private const int SpreadSeasons = 12;

    private int _spreadCount;
    private readonly int[] _spreadFrom = new int[MatchFrame.SpreadCap], _spreadTo = new int[MatchFrame.SpreadCap], _spreadSince = new int[MatchFrame.SpreadCap];
    private readonly byte[] _spreadKind = new byte[MatchFrame.SpreadCap], _spreadClass = new byte[MatchFrame.SpreadCap];

    /// <summary>
    /// Remembers that sickness jumped to <paramref name="to"/> (from <paramref name="from"/>, or -1 when the source is not one the viewer may name) in the season it began. The same jump is
    /// told once however many frames see it. View only: a record of what the sim already did, never an input to it.
    /// </summary>
    private void NoteSpread(int from, int to, byte kind, byte cls, int since)
    {
        for (int i = 0; i < _spreadCount; i++)
            if (_spreadTo[i] == to && _spreadSince[i] == since) return;
        if (_spreadCount == MatchFrame.SpreadCap)
        {
            Array.Copy(_spreadFrom, 1, _spreadFrom, 0, _spreadCount - 1); Array.Copy(_spreadTo, 1, _spreadTo, 0, _spreadCount - 1);
            Array.Copy(_spreadSince, 1, _spreadSince, 0, _spreadCount - 1); Array.Copy(_spreadKind, 1, _spreadKind, 0, _spreadCount - 1);
            Array.Copy(_spreadClass, 1, _spreadClass, 0, _spreadCount - 1);
            _spreadCount--;
        }
        _spreadFrom[_spreadCount] = from; _spreadTo[_spreadCount] = to; _spreadSince[_spreadCount] = since; _spreadKind[_spreadCount] = kind; _spreadClass[_spreadCount] = cls;
        _spreadCount++;
    }

    /// <summary>Publishes the jumps of sickness of the last three years that name both towns (a jump from a town the viewer cannot name is still shown by its badge, not by a line), oldest first.</summary>
    private void FillSpreads(MatchFrame target, int season)
    {
        int kept = 0;
        for (int i = 0; i < _spreadCount; i++)
        {
            if (season - _spreadSince[i] > SpreadSeasons) continue;
            _spreadFrom[kept] = _spreadFrom[i]; _spreadTo[kept] = _spreadTo[i]; _spreadSince[kept] = _spreadSince[i]; _spreadKind[kept] = _spreadKind[i]; _spreadClass[kept] = _spreadClass[i];
            kept++;
        }
        _spreadCount = kept;
        int n = 0;
        for (int i = 0; i < _spreadCount; i++)
        {
            if (_spreadFrom[i] < 0) continue;
            target.SpreadFrom[n] = _spreadFrom[i]; target.SpreadTo[n] = _spreadTo[i]; target.SpreadKind[n] = _spreadKind[i]; target.SpreadClass[n] = _spreadClass[i];
            target.SpreadAge[n] = (short)Math.Clamp(season - _spreadSince[i], 0, SpreadSeasons);
            n++;
        }
        target.SpreadCount = n;
    }
}
