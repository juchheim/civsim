using System;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>Modern consumer demand, food logistics and the effects of powered planning (docs/MVP/42 §§5.2–5.4).</summary>
public sealed partial class LivingEconomyModel
{
    private static readonly Fix64 ModernFoodConsumerGoodsPerPerson = Fix64.FromRatio(1, 100);
    private static readonly Fix64 ModernConsumerGoodsCohesion = Fix64.FromInt(3);

    /// <summary>
    /// Refrigerated supermarket deliveries travel on a running rail line or in fueled trucks.
    /// Truck fuel includes the return leg; railway cargo consumes no additional fuel beyond its train burn.
    /// </summary>
    private bool ModernFreshFoodRoute(SettlementState donor, SettlementState receiver, out Fix64 fuelPerRation)
    {
        fuelPerRation = Fix64.Zero;
        if (!ModernChain || !Done(donor.Civilization, "FOD-12") || !Done(donor.Civilization, "FOD-13") ||
            donor.Civilization != receiver.Civilization || !LandConnected(donor.SiteTile, receiver.SiteTile)) return false;
        int capital = CapitalOf(donor.Civilization);
        bool donorRail = donor.Id == capital || RailRunning(donor);
        bool receiverRail = receiver.Id == capital || RailRunning(receiver);
        if (donorRail && receiverRail) return true;
        if (!ModernTrucksRunning(donor)) return false;
        int distance = Math.Max(1, WalkingTiles(donor.SiteTile, receiver.SiteTile));
        // Distribution work has no resident job bucket in the economy model, so the supermarket's 50% handling saving is
        // represented as half the haul input. The transfer still needs real food, a legal route and the return-leg fuel.
        fuelPerRation = ModernTruckFuelPerLitreTile * Fix64.FromInt(distance * 2) * Fix64.Half * ModernLogisticsFuelFactor(donor.Civilization);
        return fuelPerRation > Fix64.Zero && ModernStock(donor, ModernGood.Fuel) > Fix64.Zero;
    }

    /// <summary>How much of a settlement's current consumer-goods reserve is being delivered this season.</summary>
    private Fix64 ModernConsumerGoodsDelivery(SettlementState s)
    {
        if (!ModernChain || !Done(s.Civilization, "MEC-12")) return Fix64.Zero;
        return ModernStock(s, ModernGood.ConsumerGoods);
    }

    private bool ModernConsumerGoodsProsperity(SettlementState s)
        => ModernConsumerGoodsDelivery(s) >= ModernFoodConsumerGoodsPerPerson * Fix64.FromInt(Math.Max(1, Population(s.Id)));

    /// <summary>Consumer goods are a recurring delivery, so the Cohesion effect is earned from stock actually on hand.</summary>
    private void ConsumeModernConsumerGoods()
    {
        if (!ModernChain) return;
        foreach (SettlementState s in _settlements)
        {
            if (!ModernConsumerGoodsProsperity(s)) continue;
            Fix64 use = ModernFoodConsumerGoodsPerPerson * Fix64.FromInt(Math.Max(1, Population(s.Id)));
            AddStock(s, ModernSlot(ModernGood.ConsumerGoods), -use);
        }
    }

    /// <summary>Staffed R&D planning reduces the fuel burden of long-distance truck haul by a quarter.</summary>
    private Fix64 ModernLogisticsFuelFactor(int civ)
        => ModernChain && ModernComputingCenterStaffed(civ) ? Fix64.FromRatio(3, 4) : Fix64.One;

    private bool ModernBauxiteDepositInReach(SettlementState s)
    {
        if (!ModernChain || !Done(s.Civilization, "MET-16")) return false;
        foreach (int tile in ReachTiles(s.SiteTile, MiningReach(s.Civilization, s.SiteTile)))
            if (_world.Deposit(tile).Kind == DepositKind.Bauxite && DepositWorkable(s.Civilization, tile) &&
                IsOwnTile(s.Civilization, tile) && !IsRivalTile(s.Civilization, tile)) return true;
        return false;
    }

    private int BestModernBauxiteDeposit(SettlementState s, out Fix64 rate)
    {
        rate = Fix64.Zero;
        int best = -1;
        if (!ModernBauxiteDepositInReach(s)) return best;
        foreach (int tile in ReachTiles(s.SiteTile, MiningReach(s.Civilization, s.SiteTile)))
        {
            if (_world.Deposit(tile).Kind != DepositKind.Bauxite || !DepositWorkable(s.Civilization, tile) ||
                !IsOwnTile(s.Civilization, tile) || IsRivalTile(s.Civilization, tile)) continue;
            Fix64 candidate = MineRate(s.Civilization, tile, HasMineHead(s, tile), out _);
            if (candidate > rate) { best = tile; rate = candidate; }
        }
        return best;
    }

    private Fix64 DigModernBauxite(SettlementState s, int tile, Fix64 rate, Fix64 productive, Fix64 want)
    {
        if (!ModernChain || _world.Deposit(tile).Kind != DepositKind.Bauxite || !DepositWorkable(s.Civilization, tile)) return Fix64.Zero;
        Fix64 dug = Fix64.Min(want, Fix64.Min(_ore[tile], productive * rate));
        if (dug <= Fix64.Zero) return Fix64.Zero;
        _ore[tile] -= dug;
        MarkModernOpenPitScar(s.Civilization, tile);
        EmitModernMinePollution(s, tile, dug);
        AddStock(s, ModernSlot(ModernGood.Bauxite), dug);
        return dug;
    }

    private void EmitModernMinePollution(SettlementState s, int tile, Fix64 extracted)
    {
        if (!ModernChain || !Done(s.Civilization, "MIN-14") || !PollutionOn(s.Civilization) ||
            _world.Deposit(tile).Depth > 1 || extracted <= Fix64.Zero) return;
        Fix64 site = extracted / 10;
        _pollution ??= new Fix64[_world.TileCount];
        AddPollution(tile, site);
        AccumulateModernClimateEmissions(s, site);
        Fix64 neighbor = site / 2;
        foreach (int adjacent in RangeTiles(tile))
            if (HexGrid.Distance(tile, adjacent, _world.Width) == 1) AddPollution(adjacent, neighbor);
    }

    /// <summary>
    /// Reservoir water occupies land within two tiles of a staffed or idle dam site. Population remains attached to its settlement hub because
    /// people are not tile-resident in this model; fields, orchard plots, terraces and their canals are removed from the flooded footprint.
    /// </summary>
    private bool ModernReservoirTile(int tile)
    {
        if (!ModernChain) return false;
        foreach (SettlementState dam in _settlements)
            if (HydroDamCount(dam) > 0 && HexGrid.Distance(dam.SiteTile, tile, _world.Width) <= 2) return true;
        return false;
    }

    /// <summary>Current visible flood footprint, excluding land occupied by settlement hubs.</summary>
    internal bool ModernReservoirVisibleAt(int tile)
        => ModernReservoirTile(tile) && !IsSettlementSite(tile);

    private void ApplyModernReservoirFlooding()
    {
        if (!ModernChain) return;
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState s = _settlements[i];
            for (int p = s.FieldTiles.Count - 1; p >= 0; p--)
            {
                int tile = s.FieldTiles[p];
                if (!ModernReservoirTile(tile) || IsSettlementSite(tile)) continue;
                s.FieldTiles.RemoveAt(p);
                if (_fieldOwner[tile] == s.Id) _fieldOwner[tile] = -1;
                _tendedStandYieldBonus[tile] = false;
                s.Civic?.Canals.Remove(tile);
                if (s.Metal?.IronTerraces is { } terraces && terraces.Remove(tile))
                {
                    if (terraces.Count == 0) s.Metal.IronTerraces = null;
                    if (s.Metal.IronWorks is { } works)
                        works[(int)IronStructure.Terrace] = Math.Max(0, works[(int)IronStructure.Terrace] - 1);
                }
                else s.Structures[(int)Structure.Field] = Math.Max(0, s.Structures[(int)Structure.Field] - 1);
            }
            for (int p = s.OrchardPlots.Count - 1; p >= 0; p--)
            {
                int tile = s.OrchardPlots[p].Tile;
                if (!ModernReservoirTile(tile) || IsSettlementSite(tile)) continue;
                s.OrchardPlots.RemoveAt(p);
                s.Structures[(int)Structure.Orchard] = Math.Max(0, s.Structures[(int)Structure.Orchard] - 1);
            }
        }
    }

}
