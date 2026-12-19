using System;
using System.Collections.Generic;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Sim.View;

public sealed partial class FrameBuilder
{
    private static int ModernIronWorkIndex(string id)
    {
        for (int k = 0; k < LivingEconomyModel.IronWorkKindCount; k++)
            if (LivingEconomyModel.IronWorkId(k) == id) return k;
        return -1;
    }

    private static readonly int AirfieldKind = ModernIronWorkIndex("airfield");
    private static readonly int TerraceBlockKind = ModernIronWorkIndex("terrace_block");

    private void FillModern(MatchModel match, MatchFrame target)
    {
        ModernFrame modern = target.Modern;
        modern.Active = match.Research.Rules.IsModern;
        modern.IntelligenceStaffed = false;
        modern.Charter = 0;
        modern.CharterBenefitsVoided = false;
        modern.NuclearAggressor = false;
        modern.ArmsControlPartnerCiv = -1;
        modern.NuclearWarheadCountRaw = 0;
        modern.CharterPending = false;
        modern.CharterRecommendation = 0;
        modern.NuclearRetaliation = false;
        modern.ApexPreparationDone = 0;
        modern.ApexPreparationTotal = 0;
        modern.ApexReadinessDone = 0;
        modern.ApexReadinessTotal = 0;
        modern.ClimateActive = false;
        modern.ClimateStressPercent = 0;
        modern.FalloutTileCount = 0;
        modern.ReservoirTileCount = 0;
        modern.SoftClaimCount = 0;
        modern.HighwayRouteCount = 0;
        modern.AirRouteCount = 0;
        modern.FrontEdgeCount = 0;
        modern.AssemblyVotePending = false;
        modern.AssemblyProposerCiv = -1;
        modern.AssemblyTargetCiv = -1;
        modern.AssemblyMotionType = 0;
        modern.AssemblyGood = 0;
        modern.AssemblyMeetingSeason = -1;
        modern.OwnCollectiveSecurityPact = false;
        modern.OwnCollectiveSecurityMemberCount = 0;
        modern.EnsureCivs(target.CivCount);
        Array.Clear(modern.AssemblyWarMandate, 0, target.CivCount);
        Array.Clear(modern.OwnCollectiveSecurityMemberCiv, 0, target.CivCount);
        modern.GridCoveragePercent = 0;
        modern.GridLoadDemandRaw = 0;
        modern.GridAvailableCapacityRaw = 0;
        modern.GridHydroOutputRaw = 0;
        modern.GridReactorOutputRaw = 0;
        modern.GridFossilOutputRaw = 0;
        modern.GridDeliveredPowerRaw = 0;
        modern.GridLineLossRaw = 0;
        modern.GridCoalFuelUsedRaw = 0;
        modern.GridRefinedFuelUsedRaw = 0;
        modern.CrudeOilLitres = 0;
        modern.RefinedFuelLitres = 0;
        modern.SiliconStockRaw = 0;
        modern.TransistorStockRaw = 0;
        int settlementRows = target.SettlementCount;
        modern.EnsureSettlements(settlementRows);
        Array.Clear(modern.SettlementGridCoveragePercent, 0, settlementRows);
        Array.Fill(modern.SettlementGridLineCutTile, -1, 0, settlementRows);
        Array.Clear(modern.SettlementGridFuelUsedRaw, 0, settlementRows);
        Array.Clear(modern.SettlementCrudeOilLitres, 0, settlementRows);
        Array.Clear(modern.SettlementRefinedFuelLitres, 0, settlementRows);
        Array.Clear(modern.SettlementSiliconStockRaw, 0, settlementRows);
        Array.Clear(modern.SettlementTransistorStockRaw, 0, settlementRows);
        Array.Clear(modern.SettlementComputingCenterBuilt, 0, settlementRows);
        Array.Clear(modern.SettlementEmissions, 0, settlementRows);
        Array.Clear(modern.SettlementOperatingFlags, 0, settlementRows);
        Array.Clear(modern.SettlementSkylineFlags, 0, settlementRows);
        if (!modern.Active) return;
        modern.EnsureFallout(_tileCount);
        modern.EnsureReservoir(_tileCount);
        for (int tile = 0; tile < _tileCount; tile++)
        {
            if (target.Visibility[tile] != (byte)TileVisibility.Visible) continue;
            if (_tiles[tile].IsLand && _economy.ModernReservoirVisibleAt(tile))
                modern.ReservoirTile[modern.ReservoirTileCount++] = tile;
            int level = _economy.ModernFalloutAt(tile).RoundToInt();
            if (level > 0)
            {
                int row = modern.FalloutTileCount++;
                modern.FalloutTile[row] = tile;
                modern.FalloutLevel[row] = (byte)Math.Clamp(level, 1, 100);
            }

            int targetCiv = target.Owner[tile];
            if (targetCiv < 0 || targetCiv >= target.CivCount) continue;
            uint projectors = _economy.ModernSoftClaimProjectorsAtTile(targetCiv, tile);
            if (projectors == 0) continue;
            int pressure = Math.Min(15, System.Numerics.BitOperations.PopCount(projectors) * 5);
            byte strength = (byte)Math.Clamp(pressure * 100 / 15, 1, 100);
            for (int projector = 0; projector < target.CivCount && projector < 32; projector++)
            {
                if ((projectors & (1u << projector)) == 0) continue;
                bool visibleToViewer = _omniscient || projector == _viewer || targetCiv == _viewer;
                if (!visibleToViewer)
                {
                    bool knowsProjector = ((CivViewFlags)target.CivFlags[projector] & CivViewFlags.Contacted) != 0;
                    bool knowsTarget = ((CivViewFlags)target.CivFlags[targetCiv] & CivViewFlags.Contacted) != 0;
                    visibleToViewer = knowsProjector && knowsTarget;
                }
                if (!visibleToViewer) continue;
                int row = modern.SoftClaimCount++;
                modern.EnsureSoftClaim(modern.SoftClaimCount);
                modern.SoftClaimTile[row] = tile;
                modern.SoftClaimProjectorCiv[row] = (byte)projector;
                modern.SoftClaimStrength[row] = strength;
            }
        }
        ResearchSystem research = match.Research;
        int trenchProject = research.Catalog.IndexOf("DEF-12");
        if (trenchProject >= 0)
        {
            Span<int> neighbors = stackalloc int[6];
            for (int tile = 0; tile < _tileCount; tile++)
            {
                if (!_omniscient && target.Visibility[tile] != (byte)TileVisibility.Visible) continue;
                if (!_tiles[tile].IsLand) continue;
                int owner = target.Owner[tile];
                if (owner < 0 || owner >= target.CivCount) continue;
                int count = HexGrid.Neighbors(tile, _width, _height, neighbors);
                for (int n = 0; n < count; n++)
                {
                    int neighbor = neighbors[n];
                    if (neighbor <= tile || !_tiles[neighbor].IsLand ||
                        !_omniscient && target.Visibility[neighbor] != (byte)TileVisibility.Visible) continue;
                    int other = target.Owner[neighbor];
                    if (other < 0 || other >= target.CivCount || other == owner) continue;
                    bool defendedFront = research.IsDone(owner, trenchProject) && match.Politics.Diplomacy.AtWar(owner, other) ||
                        research.IsDone(other, trenchProject) && match.Politics.Diplomacy.AtWar(other, owner);
                    if (!defendedFront) continue;
                    int edge = modern.FrontEdgeCount++;
                    modern.EnsureFrontEdges(modern.FrontEdgeCount);
                    modern.FrontEdgeTileA[edge] = tile;
                    modern.FrontEdgeTileB[edge] = neighbor;
                }
            }
        }
        modern.IntelligenceStaffed = _viewer >= 0 && match.Economy.HasStaffedModernIntelligenceService(_viewer);
        int skyscraperProject = research.Catalog.IndexOf("BLD-15");
        int suburbProject = research.Catalog.IndexOf("TER-13");
        for (int row = 0; row < settlementRows; row++)
        {
            SettlementViewFlags flags = (SettlementViewFlags)target.SettlementFlags[row];
            bool ownLive = (flags & (SettlementViewFlags.Own | SettlementViewFlags.Remembered | SettlementViewFlags.FreeFolk)) == SettlementViewFlags.Own;
            int settlement = target.SettlementIndex[row];
            if ((uint)settlement >= (uint)_economy.SettlementCount) continue;
            int tile = target.SettlementTile[row];
            bool isOwn = _omniscient || ownLive && target.SettlementCiv[row] == _viewer;
            bool isVisible = _omniscient || (uint)tile < (uint)_tileCount && target.Visibility[tile] == (byte)TileVisibility.Visible;
            if (!isOwn && !isVisible) continue;

            ushort operations = _economy.ModernOperatingFlagsAt(settlement);
            modern.SettlementOperatingFlags[row] = isOwn
                ? operations
                : (ushort)(operations & LivingEconomyModel.ModernWorkRadar);

            byte skyline = 0;
            if ((operations & LivingEconomyModel.ModernWorkPowerStation) != 0) skyline |= ModernFrame.SkylineStationWorking;
            if ((operations & LivingEconomyModel.ModernWorkRefinery) != 0) skyline |= ModernFrame.SkylineRefineryFlare;
            int civ = target.SettlementCiv[row];
            if ((uint)civ < (uint)target.CivCount && skyscraperProject >= 0 && research.IsDone(civ, skyscraperProject) && _economy.CivicTier(settlement) >= 2)
                skyline |= ModernFrame.SkylineSkyscraper;
            if ((uint)civ < (uint)target.CivCount && suburbProject >= 0 && research.IsDone(civ, suburbProject) &&
                _economy.CivicTier(settlement) >= 2 && TerraceBlockKind >= 0 && _economy.IronWorkAt(settlement, TerraceBlockKind) > 0)
                skyline |= ModernFrame.SkylineSuburb;
            if (AirfieldKind >= 0 && _economy.IronWorkAt(settlement, AirfieldKind) > 0) skyline |= ModernFrame.SkylineAirfield;
            if ((operations & LivingEconomyModel.ModernWorkStudio) != 0) skyline |= ModernFrame.SkylineBroadcastMast;
            if ((operations & LivingEconomyModel.ModernWorkReactor) != 0) skyline |= ModernFrame.SkylineReactor;
            if (_economy.ModernGridAt(settlement).Coverage > Fix64.Zero) skyline |= ModernFrame.SkylineLitGrid;
            modern.SettlementSkylineFlags[row] = skyline;
        }
        if (match.Politics.PendingAssemblyMotion is { } motion)
        {
            modern.AssemblyVotePending = true;
            modern.AssemblyProposerCiv = motion.Proposer;
            modern.AssemblyTargetCiv = motion.Target;
            modern.AssemblyMotionType = (byte)motion.Kind;
            modern.AssemblyGood = (byte)motion.Good;
            modern.AssemblyMeetingSeason = motion.MeetingSeason;
        }
        if (_viewer < 0) return;

        modern.ApexPreparationTotal = research.Catalog.ModernApexPreparationCount;
        modern.Charter = (byte)match.Politics.CharterOf(_viewer);
        modern.CharterBenefitsVoided = match.Politics.CharterBenefitsVoided(_viewer);
        modern.NuclearAggressor = match.Politics.NuclearAggressorOf(_viewer);
        modern.ArmsControlPartnerCiv = match.Politics.ArmsControlPartnerOf(_viewer);
        modern.NuclearWarheadCountRaw = match.Politics.NuclearWarheadCount(_viewer).Raw;
        modern.NuclearRetaliation = match.Politics.NuclearRetaliationOf(_viewer);
        for (int targetCiv = 0; targetCiv < target.CivCount; targetCiv++)
        {
            byte warFlags = match.Politics.HasAssemblyWarAuthorization(_viewer, targetCiv) ? (byte)1 : (byte)0;
            if (match.Politics.CanEnterCollectiveDefense(_viewer, targetCiv)) warFlags |= 2;
            modern.AssemblyWarMandate[targetCiv] = warFlags;
        }
        int viewerLeague = match.Politics.LeagueOf(_viewer);
        if (viewerLeague >= 0 && match.Politics.InCollectiveSecurityPact(_viewer))
        {
            var members = match.Politics.Leagues[viewerLeague].Members;
            modern.OwnCollectiveSecurityPact = true;
            foreach (int member in members)
            {
                if ((uint)member >= (uint)target.CivCount) continue;
                int memberRow = modern.OwnCollectiveSecurityMemberCount++;
                modern.OwnCollectiveSecurityMemberCiv[memberRow] = (byte)member;
            }
        }
        int gov17 = research.Catalog.IndexOf("GOV-17");
        modern.CharterPending = modern.Charter == 0 && gov17 >= 0 && research.IsDone(_viewer, gov17);
        if (modern.CharterPending)
            modern.CharterRecommendation = (byte)match.Politics.CouncilWorldCharter(_viewer);
        modern.ClimateActive = _economy.ModernClimateActive;
        modern.ClimateStressPercent = (_economy.ModernClimateStress * Fix64.FromInt(100)).RoundToInt();
        Fix64 population = Fix64.Zero, coveredPopulation = Fix64.Zero;
        Fix64 crude = Fix64.Zero, refinedFuel = Fix64.Zero, silicon = Fix64.Zero, transistors = Fix64.Zero;
        for (int settlement = 0; settlement < _economy.SettlementCount; settlement++)
        {
            if (_economy.SettlementLite(settlement).Civilization != _viewer) continue;
            crude += _economy.CrudeOilLitres(settlement);
            refinedFuel += _economy.RefinedFuelLitres(settlement);
            silicon += _economy.GoodStock(settlement, "G-SILICON");
            transistors += _economy.GoodStock(settlement, "G-TRANSISTOR");
            int residents = _economy.Population(settlement);
            if (residents <= 0) continue;
            population += Fix64.FromInt(residents);
            coveredPopulation += Fix64.FromInt(residents) * _economy.ModernGridAt(settlement).Coverage;
        }
        if (population > Fix64.Zero)
            modern.GridCoveragePercent = (coveredPopulation * Fix64.FromInt(100) / population).RoundToInt();
        var gridLedger = _economy.ModernPowerLedgerFor(_viewer);
        modern.GridLoadDemandRaw = gridLedger.LoadDemand.Raw;
        modern.GridAvailableCapacityRaw = gridLedger.AvailableCapacity.Raw;
        modern.GridHydroOutputRaw = gridLedger.HydroOutput.Raw;
        modern.GridReactorOutputRaw = gridLedger.ReactorOutput.Raw;
        modern.GridFossilOutputRaw = gridLedger.FossilOutput.Raw;
        modern.GridDeliveredPowerRaw = gridLedger.DeliveredPower.Raw;
        modern.GridLineLossRaw = gridLedger.LineLoss.Raw;
        modern.GridCoalFuelUsedRaw = gridLedger.CoalFuelUsed.Raw;
        modern.GridRefinedFuelUsedRaw = gridLedger.RefinedFuelUsed.Raw;
        modern.CrudeOilLitres = crude.RoundToInt();
        modern.RefinedFuelLitres = refinedFuel.RoundToInt();
        modern.SiliconStockRaw = silicon.Raw;
        modern.TransistorStockRaw = transistors.Raw;

        int capital = _economy.Capital(_viewer);
        int capitalTile = capital >= 0 ? _economy.SettlementLite(capital).SiteTile : -1;
        int routeCapacity = _economy.SettlementCount;
        modern.EnsureRoutes(routeCapacity);
        int airHubTile = -1;
        var operationalAirfields = new int[routeCapacity];
        int operationalAirfieldCount = 0;
        for (int settlement = 0; settlement < routeCapacity; settlement++)
        {
            var lite = _economy.SettlementLite(settlement);
            if (lite.Civilization != _viewer) continue;
            if (capitalTile >= 0 && lite.SiteTile != capitalTile && _economy.ModernHighwayConnectedAt(settlement))
            {
                int route = modern.HighwayRouteCount++;
                modern.HighwayRouteFromTile[route] = capitalTile;
                modern.HighwayRouteToTile[route] = lite.SiteTile;
                Fix64 routeFuel = _economy.RefinedFuelLitres(capital) + _economy.RefinedFuelLitres(settlement);
                if (_economy.ModernGridLineCutTileAt(settlement) >= 0) routeFuel *= Fix64.Half;
                modern.HighwayTrafficVehicleCount[route] = HighwayTrafficTokens(routeFuel);
            }
            if (!_economy.ModernAirfieldOperationalAtSettlement(_viewer, settlement)) continue;
            operationalAirfields[operationalAirfieldCount++] = lite.SiteTile;
            if (settlement == capital) airHubTile = lite.SiteTile;
        }
        if (airHubTile < 0 && operationalAirfieldCount > 0) airHubTile = operationalAirfields[0];
        for (int i = 0; i < operationalAirfieldCount; i++)
        {
            int tile = operationalAirfields[i];
            if (tile == airHubTile) continue;
            int route = modern.AirRouteCount++;
            modern.AirRouteFromTile[route] = airHubTile;
            modern.AirRouteToTile[route] = tile;
        }

        for (int row = 0; row < settlementRows; row++)
        {
            SettlementViewFlags flags = (SettlementViewFlags)target.SettlementFlags[row];
            bool ownLive = (flags & (SettlementViewFlags.Own | SettlementViewFlags.Remembered | SettlementViewFlags.FreeFolk)) == SettlementViewFlags.Own;
            if (!ownLive || target.SettlementCiv[row] != _viewer) continue;
            int settlement = target.SettlementIndex[row];
            if ((uint)settlement >= (uint)_economy.SettlementCount) continue;
            int cutTile = _economy.ModernGridLineCutTileAt(settlement);
            if (cutTile >= 0 && cutTile < target.Visibility.Length && target.Visibility[cutTile] == (byte)TileVisibility.Visible)
                modern.SettlementGridLineCutTile[row] = cutTile;
            modern.SettlementGridCoveragePercent[row] = (byte)Math.Clamp((_economy.ModernGridAt(settlement).Coverage * Fix64.FromInt(100)).RoundToInt(), 0, 100);
            modern.SettlementGridFuelUsedRaw[row] = _economy.ModernGridAt(settlement).FuelUsed.Raw;
            modern.SettlementCrudeOilLitres[row] = _economy.CrudeOilLitres(settlement).RoundToInt();
            modern.SettlementRefinedFuelLitres[row] = _economy.RefinedFuelLitres(settlement).RoundToInt();
            modern.SettlementSiliconStockRaw[row] = _economy.GoodStock(settlement, "G-SILICON").Raw;
            modern.SettlementTransistorStockRaw[row] = _economy.GoodStock(settlement, "G-TRANSISTOR").Raw;
            modern.SettlementComputingCenterBuilt[row] = _economy.ModernComputingCenterBuiltAt(settlement) ? (byte)1 : (byte)0;
            modern.SettlementEmissions[row] = _economy.ModernSettlementEmissions(settlement).RoundToInt();
        }

        modern.ApexPreparationDone = ModernFrame.CountApexPreparationDone(research, _viewer);

        int key10 = research.Catalog.IndexOf("KEY-10");
        if (key10 >= 0)
        {
            var parents = new bool[research.Catalog.Projects.Count];
            foreach (int prerequisite in research.Catalog.Projects[key10].Requires)
            {
                if ((uint)prerequisite >= (uint)research.Catalog.Projects.Count) continue;
                ProjectDef project = research.Catalog.Projects[prerequisite];
                foreach (int parent in project.Requires) parents[parent] = true;
                foreach (int parent in project.RequiresAny) parents[parent] = true;
            }
            for (int parent = 0; parent < parents.Length; parent++)
            {
                if (!parents[parent]) continue;
                modern.ApexReadinessTotal++;
                if (research.IsDone(_viewer, parent)) modern.ApexReadinessDone++;
            }
        }
    }

    /// <summary>Visual route budget only: at least one token with any fuel, increasing to the 12-token cap by stored litres.</summary>
    private static byte HighwayTrafficTokens(Fix64 fuel)
    {
        if (fuel <= Fix64.Zero) return 0;
        long wholeTokens = (fuel.Raw + Fix64.OneRaw - 1) / Fix64.OneRaw;
        return (byte)Math.Clamp(wholeTokens, 1, 12);
    }
}
