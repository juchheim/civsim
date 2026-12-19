using System;
using System.Collections.Generic;

namespace CivSim.Sim.View;

/// <summary>Builds the stable renderer rows for recent resolved strikes from the viewer-filtered event stream.</summary>
public static class ModernStrikeView
{
    private const int MaxStrikes = 8;

    /// <summary>Flattens origin tile, target tile and simulation tick for each visible resolved strike.</summary>
    public static int[] ToRendererRows(MatchFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!frame.Modern.Active || frame.EventCount == 0) return Array.Empty<int>();

        var rows = new List<int>(MaxStrikes * 3);
        for (int i = 0; i < frame.EventCount; i++)
        {
            ViewEvent ev = frame.Events[i];
            // A resolved row with casualties identifies a real impact; intercepted launches and empty targets leave no crater.
            if (ev.Kind != ViewEventKind.NuclearStrikeResolved || ev.A <= 0 || ev.C < 0 || ev.Tile < 0) continue;
            // Omniscient gallery frames contain one resolution record for each side; draw one trail for each strike.
            if (frame.ViewerCiv < 0 && ev.Other >= 0 && ev.Civ > ev.Other) continue;
            rows.Add(ev.C);
            rows.Add(ev.Tile);
            rows.Add((int)Math.Clamp(ev.Tick, 0, int.MaxValue));
            if (rows.Count > MaxStrikes * 3) rows.RemoveRange(0, 3);
        }
        return rows.ToArray();
    }
}
