using System;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Politics;

public sealed partial class PoliticsSystem
{
    private const ulong ModernAirRaidStream = 0x4D4F_444E_4149_5252; // "MODNAIRR"

    internal bool OrderModernAirRaid(int civ, int targetSettlement, int launchSettlement)
    {
        if (!_research.Rules.IsModern ||
            !Done(civ, _catalog.IndexOf("WAR-15")) || !Done(civ, _catalog.IndexOf("TRN-15")))
            return false;

        if ((uint)targetSettlement >= (uint)_sCount || (uint)launchSettlement >= (uint)_sCount)
            return false;

        var target = _economy.SettlementLite(targetSettlement);
        var launch = _economy.SettlementLite(launchSettlement);
        int defender = target.Civilization;
        if (defender < 0 || defender >= _civs || defender == civ || launch.Civilization != civ ||
            _economy.IsFreeFolkSettlement(targetSettlement) || _economy.IsFreeFolkSettlement(launchSettlement) ||
            _economy.Population(targetSettlement) <= 0)
            return false;

        if (!SightedRecently(civ, targetSettlement) || HexGrid.Distance(launch.SiteTile, target.SiteTile, _width) > 25) return false;
        if (!_dip.AtWar(civ, defender) || !_economy.ModernAirfieldCanRaid(civ, launchSettlement)) return false;

        int population = _economy.Population(targetSettlement);
        bool radar = _economy.ModernRadarCoversTile(defender, target.SiteTile);
        Fix64 casualtyRate = radar ? Fix64.FromRatio(1, 25) : Fix64.FromRatio(1, 10);
        int requestedCasualties = Math.Clamp(
            (Fix64.FromInt(population) * casualtyRate + Fix64.Half).FloorToInt(), 0, population);
        int casualties = _economy.ModernAirRaidKillFigures(targetSettlement, requestedCasualties, _seed, ModernAirRaidStream);
        int tile = target.SiteTile;
        _events.Add(new PoliticsEvent(_tick, (byte)civ, PoliticsEventKind.AirRaidResolved, defender, targetSettlement, casualties, tile, radar ? 1 : 0));
        _events.Add(new PoliticsEvent(_tick, (byte)defender, PoliticsEventKind.AirRaidResolved, civ, targetSettlement, casualties, tile, radar ? 1 : 0));
        return true;
    }
}
