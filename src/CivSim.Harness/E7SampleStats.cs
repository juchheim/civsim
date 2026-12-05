using System;
using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;

namespace CivSim.Harness;

/// <summary>
/// The Industry sample's acceptance readout (WP-E7-14, docs/MVP/41 §8 and §11): fed once a tick by the discovery-match harness with <c>--e7-stats</c>, printed once at the
/// end as lines the sample driver parses. Reads only; nothing here touches the simulation.
/// </summary>
internal sealed class E7SampleStats
{
    private readonly int _civs;
    private readonly int[,] _deaths;                      // civilization x cause
    private readonly double[] _pollutionExcess;           // expected deaths the smoke caused, by civilization (N-T5)
    private readonly int[] _adultDeathsOfPollutedCauses;
    private int _maxFigures;
    private long _signature = long.MinValue;           // the death list stays up until the next season's pass: it is counted once, when it changes

    public E7SampleStats(int civs)
    {
        _civs = civs;
        _deaths = new int[civs, Enum.GetValues<EconomyDeathCause>().Length];
        _pollutionExcess = new double[civs];
        _adultDeathsOfPollutedCauses = new int[civs];
    }

    public void Observe(MatchModel match)
    {
        LivingEconomyModel eco = match.Economy;
        _maxFigures = Math.Max(_maxFigures, eco.FigureCount);
        int n = eco.LastDeathEventCount;
        if (n == 0) return;
        long signature = eco.LastDeathEvent(0).FigureId * 1_000_003L + eco.LastDeathEvent(n - 1).FigureId * 31L + n;
        if (signature == _signature) return;
        _signature = signature;
        for (int i = 0; i < eco.LastDeathEventCount; i++)
        {
            EconomyDeathEvent d = eco.LastDeathEvent(i);
            if ((uint)d.Civilization >= (uint)_civs) continue;
            _deaths[d.Civilization, (int)d.Cause]++;
            if (d.Age >= 14 && d.Cause is EconomyDeathCause.Endemic or EconomyDeathCause.Epidemic or EconomyDeathCause.Injury)
            {
                _adultDeathsOfPollutedCauses[d.Civilization]++;
                Fix64 f = eco.PollutionFactorAt(d.SettlementId);
                if (f > Fix64.One) _pollutionExcess[d.Civilization] += ((f - Fix64.One) / f).ToDoubleForDisplay();
            }
        }
    }

    public void Print(MatchModel match, int civs, long ticks, double elapsedMs)
    {
        LivingEconomyModel eco = match.Economy;
        var events = match.Politics.Events;
        Console.WriteLine($"  e7stats perf: ticks={ticks} ms={elapsedMs:F0} msPerTick={elapsedMs / Math.Max(1, ticks):F3} gc0={GC.CollectionCount(0)} gc1={GC.CollectionCount(1)} gc2={GC.CollectionCount(2)} maxFigures={_maxFigures} figures={eco.FigureCount}");
        for (int c = 0; c < civs; c++)
        {
            int total = 0;
            for (int k = 0; k < Enum.GetValues<EconomyDeathCause>().Length; k++) total += _deaths[c, k];
            string byCause = string.Join(" ", Enumerable.Range(0, Enum.GetValues<EconomyDeathCause>().Length).Select(k => $"{(EconomyDeathCause)k}={_deaths[c, k]}"));
            int strikes = 0, firedamp = 0, busts = 0, seceded = 0, blockades = 0;
            foreach (PoliticsEvent e in events)
            {
                if (e.Civ != c) continue;
                switch (e.Kind)
                {
                    case PoliticsEventKind.IndustryStrike: strikes++; break;
                    case PoliticsEventKind.IndustryFiredamp: firedamp++; break;
                    case PoliticsEventKind.IndustryBust: busts++; break;
                    case PoliticsEventKind.Seceded: seceded++; break;
                    case PoliticsEventKind.BlockadeBegan: blockades++; break;
                }
            }
            (int camps, int dry) = eco.CoalCampStats(c);
            int towns = 0, cities = 0;
            for (int s = 0; s < eco.SettlementCount; s++)
            {
                if (eco.SettlementLite(s).Civilization != c) continue;
                towns++;
                if (eco.CivicTier(s) >= 2) cities++;
            }
            double excessShare = total == 0 ? 0 : _pollutionExcess[c] / total;
            Console.WriteLine($"  e7stats civ{c}: deaths={total} {byCause} | pollutionExcess={_pollutionExcess[c]:F1} share={excessShare:P2} adultPollutedCauseDeaths={_adultDeathsOfPollutedCauses[c]} | strikes={strikes} firedamp={firedamp} busts={busts} secessions={seceded} blockades={blockades} | coalCamps={camps} dry={dry} | towns={towns} cities={cities} landBp={match.Politics.Territory.ShareBasisPoints(c)}");
        }
        DominionClock? clock = match.Dominion;
        Console.WriteLine($"  e7stats dominion: winner={clock?.Winner ?? -1} clockCiv={clock?.Leader ?? -1} clockSeasons={clock?.ClockSeasons ?? 0}");
    }
}
