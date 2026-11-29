using System;
using CivSim.Sim.Economy;
using CivSim.Sim.Research;

namespace CivSim.Sim.View;

public sealed partial class FrameBuilder
{
    /// <summary>Builds the Industry-only, privacy-filtered read model from existing simulation state (docs/MVP/41 §9).</summary>
    private void FillIndustry(MatchModel match, MatchFrame target)
    {
        IndustryFrame d = target.Industry;
        LivingEconomyModel eco = match.Economy;
        d.Active = eco.IndustryChain;
        int n = target.SettlementCount;
        d.EnsureSettlements(n);
        Array.Clear(d.Pollution, 0, n); Array.Clear(d.Unrest, 0, n); Array.Clear(d.Strike, 0, n); Array.Clear(d.StrikeRun, 0, n); Array.Clear(d.UnrestWhy, 0, n);
        Array.Clear(d.Rail, 0, n); Array.Clear(d.Telegraph, 0, n); Array.Clear(d.Cable, 0, n); Array.Clear(d.Lit, 0, n); Array.Clear(d.Sewer, 0, n); Array.Clear(d.Terrace, 0, n);
        Array.Clear(d.Waterworks, 0, n); Array.Clear(d.Polytechnic, 0, n); Array.Clear(d.Museum, 0, n);
        Array.Clear(d.WattEngines, 0, n); Array.Clear(d.Mills, 0, n); Array.Clear(d.Converters, 0, n); Array.Clear(d.Generators, 0, n); Array.Clear(d.Teachers, 0, n);
        d.BustYear = false; d.LegacyLeader = -1; d.FishedCount = 0;
        if (!d.Active || _viewer < 0) return; // a spectator owns no civilization, so there is no realm block and no own town to read

        d.BustYear = eco.InBustYear(_viewer);
        d.LegacyLeader = match.Politics.LegacyLeaderOf();
        d.FishedCount = eco.FishedOutBanks(_viewer, d.FishedTile);
        for (int w = 0; w < n; w++)
        {
            int settlement = target.SettlementIndex[w];
            SettlementViewFlags flags = (SettlementViewFlags)target.SettlementFlags[w];
            bool own = (flags & (SettlementViewFlags.Own | SettlementViewFlags.Remembered | SettlementViewFlags.FreeFolk)) == SettlementViewFlags.Own;
            if (!own || (uint)settlement >= (uint)_settlementCount) continue;
            IndustryTownReadout t = eco.IndustryTown(settlement);
            d.Pollution[w] = (byte)t.Pollution; d.Unrest[w] = (byte)t.Unrest; d.Strike[w] = (byte)(t.Strike ? 1 : 0); d.StrikeRun[w] = (byte)Math.Min(255, t.StrikeRun); d.UnrestWhy[w] = t.UnrestWhy;
            d.Rail[w] = t.Rail; d.Telegraph[w] = t.Telegraph; d.Cable[w] = t.Cable; d.Lit[w] = (byte)(t.Lit ? 1 : 0); d.Sewer[w] = (byte)(t.Sewer ? 1 : 0); d.Terrace[w] = (byte)(t.Terrace ? 1 : 0);
            d.Waterworks[w] = t.Waterworks; d.Polytechnic[w] = t.Polytechnic; d.Museum[w] = t.Museum;
            d.WattEngines[w] = (byte)Math.Min(255, t.WattEngines); d.Mills[w] = (byte)Math.Min(255, t.Mills); d.Converters[w] = (byte)Math.Min(255, t.Converters);
            d.Generators[w] = (byte)Math.Min(255, t.Generators); d.Teachers[w] = (byte)Math.Min(255, t.Teachers);
        }
    }
}
