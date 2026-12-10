using System;
using System.Collections.Generic;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>Modern consumer demand, food logistics and the effects of powered planning (docs/MVP/42 §§5.2–5.4).</summary>
public sealed partial class LivingEconomyModel
{
    private const int ModernBauxiteSurveyReach = 80;
    private int[] _modernBauxiteDepositTiles = Array.Empty<int>();
    private bool _modernBauxiteDepositTilesLoaded;
    private static readonly Fix64 ModernFoodConsumerGoodsPerPerson = Fix64.FromRatio(1, 100);
    private static readonly Fix64 ModernConsumerGoodsCohesion = Fix64.FromInt(3);
    private static readonly Fix64 ModernAquacultureFishPerFarmSeason = Fix64.FromInt(10);
    private static readonly Fix64 ModernArcFurnacePowerDemand = Fix64.FromInt(12);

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
        if (!ModernFoodTrucksRunning(donor)) return false;
        int distance = Math.Max(1, WalkingTiles(donor.SiteTile, receiver.SiteTile));
        // Distribution work has no resident job bucket in the economy model, so the supermarket's 50% handling saving is
        // represented as half the haul input. The transfer still needs real food, a legal route and the return-leg fuel.
        fuelPerRation = ModernTruckFuelPerLitreTile * Fix64.FromInt(distance * 2) * Fix64.Half * ModernLogisticsFuelFactor(donor.Civilization);
        return fuelPerRation > Fix64.Zero && ModernStock(donor, ModernGood.Fuel) > Fix64.Zero;
    }

    /// <summary>TRN-13 trucks cover a supermarket route when rail does not connect both endpoints.</summary>
    private bool ModernFoodTrucksRunning(SettlementState s) => ModernChain && Done(s.Civilization, "TRN-13");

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

    /// <summary>FIB-14's synthetic cloth source is active only at a powered, staffed factory with polymer or its crude feedstock.</summary>
    private bool ModernSyntheticClothFeedstockAvailable(SettlementState s)
        => ModernChain && Done(s.Civilization, "FIB-14") && FactoryCoverage(s) > Fix64.Zero &&
            (ModernStock(s, ModernGood.Plastic) > Fix64.Zero || ModernStock(s, ModernGood.Crude) > Fix64.Zero);

    /// <summary>HNT-14 farms add ten fish per season each without drawing down wild tile stocks; throughput is provisional.</summary>
    private Fix64 ModernAquacultureFishPerSeason(SettlementState s)
        => ModernChain && Done(s.Civilization, "HNT-14")
            ? ModernAquacultureFishPerFarmSeason * Fix64.FromInt(IronWorksCount(s, IronStructure.AquacultureFarm))
            : Fix64.Zero;

    private Fix64 ModernAquacultureFishPerYear(SettlementState s)
        => ModernAquacultureFishPerSeason(s) * Fix64.FromInt(4);

    private int ModernArcFurnaceCount(SettlementState s)
        => ModernChain ? IronWorksCount(s, IronStructure.ElectricArcFurnace) : 0;

    private bool ModernArcFurnaceStaffed(SettlementState s)
        => ModernChain && ModernArcFurnaceCount(s) > 0 && OperatorsHeld(s) >= ModernOperatorsWanted(s);

    private bool ModernArcFurnaceRunning(SettlementState s)
        => ModernArcFurnaceStaffed(s) && s.ModernGridCoverage > Fix64.Zero;

    private Fix64 ModernArcFurnaceGridDemand(SettlementState s)
        => ModernArcFurnaceStaffed(s) ? ModernArcFurnacePowerDemand * Fix64.FromInt(ModernArcFurnaceCount(s)) : Fix64.Zero;

    /// <summary>
    /// Modern strategic prospecting reaches the same 80-hex radius used by the E8 geography audit. Deposits remain finite,
    /// and rival-held land remains unavailable; the extraction work is charged to the producing settlement as for local mines.
    /// </summary>
    private bool ModernBauxiteDepositInReach(SettlementState s)
    {
        if (!ModernChain || !Done(s.Civilization, "MET-16")) return false;
        foreach (int tile in ModernBauxiteDeposits())
            if (HexGrid.Distance(s.SiteTile, tile, _world.Width) <= ModernBauxiteSurveyReach &&
                DepositWorkable(s.Civilization, tile) && !IsRivalTile(s.Civilization, tile)) return true;
        return false;
    }

    /// <summary>Harness diagnostic that separates live bauxite access from factory siting and production demand.</summary>
    internal (int AccessibleDeposits, int RivalHeldDeposits, int PoweredFactorySites) ModernBauxiteAccessFor(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount || !Done(civ, "MET-16")) return default;
        int accessible = 0, rivalHeld = 0, poweredFactorySites = 0;
        foreach (int tile in ModernBauxiteDeposits())
        {
            bool inReach = false;
            foreach (SettlementState settlement in _settlements)
            {
                if (settlement.Civilization != civ || IsFreeFolk(settlement) ||
                    HexGrid.Distance(settlement.SiteTile, tile, _world.Width) > ModernBauxiteSurveyReach) continue;
                inReach = true;
                break;
            }
            if (!inReach || !DepositWorkable(civ, tile)) continue;
            if (IsRivalTile(civ, tile)) rivalHeld++;
            else accessible++;
        }
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ && !IsFreeFolk(settlement) && Population(settlement.Id) > 0 &&
                FactoryCount(settlement) > 0 && FactoryCoverage(settlement) > Fix64.Zero && ModernBauxiteDepositInReach(settlement))
                poweredFactorySites++;
        return (accessible, rivalHeld, poweredFactorySites);
    }

    private ReadOnlySpan<int> ModernBauxiteDeposits()
    {
        if (_modernBauxiteDepositTilesLoaded) return _modernBauxiteDepositTiles;
        var deposits = new List<int>();
        for (int tile = 0; tile < _world.TileCount; tile++)
            if (_world.Deposit(tile).Kind == DepositKind.Bauxite) deposits.Add(tile);
        _modernBauxiteDepositTiles = deposits.ToArray();
        _modernBauxiteDepositTilesLoaded = true;
        return _modernBauxiteDepositTiles;
    }

    private int BestModernBauxiteDeposit(SettlementState s, out Fix64 rate)
    {
        rate = Fix64.Zero;
        int best = -1;
        if (!ModernBauxiteDepositInReach(s)) return best;
        foreach (int tile in ModernBauxiteDeposits())
        {
            if (HexGrid.Distance(s.SiteTile, tile, _world.Width) > ModernBauxiteSurveyReach ||
                !DepositWorkable(s.Civilization, tile) || IsRivalTile(s.Civilization, tile)) continue;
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
        RecordModernFlow(s.Civilization, ModernFlowKind.BauxiteMined, dug);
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
