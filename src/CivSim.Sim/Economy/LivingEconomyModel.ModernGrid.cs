using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>Read-only per-civilization power allocation facts for the Modern ledger report.</summary>
internal readonly record struct ModernPowerLedgerSnapshot(
    Fix64 LoadDemand,
    Fix64 SourceDemand,
    Fix64 AvailableCapacity,
    Fix64 HydroOutput,
    Fix64 ReactorOutput,
    Fix64 FossilOutput,
    Fix64 DeliveredPower,
    Fix64 LineLoss,
    Fix64 FuelUsed,
    Fix64 CoalFuelUsed,
    Fix64 RefinedFuelUsed,
    Fix64 ConservationError,
    Fix64 Coverage,
    int ConnectedSettlements,
    int ConnectedLines,
    int CutLines);

/// <summary>
/// The first Modern grid slice (docs/MVP/42 §5.1; WP-E8-5). Staffed coal/oil stations and hydro dams feed connected towns through one shared capacity pool.
/// Capacity, fuel and line losses are conserved; short supply is rationed proportionally across connected population. The station input reuses the Industry
/// Watt engine's provisional 30 units per 10 L until an integrated E8 fit is available. Grid state runs only in Modern and has its own snapshot tail.
/// </summary>
public sealed partial class LivingEconomyModel
{
    private const int ModernAirSurveyRadius = 12;
    internal const ushort ModernWorkPowerStation = 1 << 0;
    internal const ushort ModernWorkPowerStationOil = 1 << 1;
    internal const ushort ModernWorkHydroDam = 1 << 2;
    internal const ushort ModernWorkOilWell = 1 << 3;
    internal const ushort ModernWorkRefinery = 1 << 4;
    internal const ushort ModernWorkReactor = 1 << 5;
    internal const ushort ModernWorkAirfield = 1 << 6;
    internal const ushort ModernWorkStudio = 1 << 7;
    internal const ushort ModernWorkLaboratory = 1 << 8;
    internal const ushort ModernWorkEnrichment = 1 << 9;
    internal const ushort ModernWorkRadar = 1 << 10;
    internal const ushort ModernWorkIntelligence = 1 << 11;
    internal const ushort ModernWorkArcFurnace = 1 << 12;
    internal const ushort ModernWorkComputingCenter = 1 << 13; // ModernFrame.OperatingComputingCenter
    private const int MaxModernPowerStations = 4;
    private const int MaxModernHydroDams = 3;
    private const int MaxModernReactors = 1;
    private const uint ModernGridSnapshotMagic = 0x4449_5247; // "GRID" little-endian
    private const uint ModernTerritoryCohesionSnapshotMagic = 0x4843_544D; // "MTCH" little-endian
    private const ulong ModernGridHashTag = 0x4D4F_4447_5249_4431; // "MODGRID1"
    private const ulong ModernReactorStream = 0x4D4F_4452_4541_4354;
    private static readonly Fix64 ModernStationPowerUnits = Fix64.FromInt(30);
    private static readonly Fix64 ModernHydroDamPowerUnits = Fix64.FromInt(45);
    private static readonly Fix64 ModernReactorPowerUnits = Fix64.FromInt(120);
    private static readonly Fix64 ModernStationCoalPerSeason = Fix64.FromInt(10);
    private static readonly Fix64 ModernGridUnitsPerResident = Fix64.FromRatio(1, 20);
    private static readonly Fix64 ModernGridLineLoss = Fix64.FromRatio(1, 10);
    private static readonly Fix64 ModernGridInsulatedLoss = Fix64.FromRatio(7, 100);
    private static readonly Fix64 ModernEmissionControlOutput = Fix64.FromRatio(9, 10);
    private static readonly Fix64 ModernDamFloodReduction = Fix64.Half;
    private bool[]? _modernDamRiverComponents;
    private ModernPowerLedgerSnapshot[] _modernPowerLedger = Array.Empty<ModernPowerLedgerSnapshot>();
    internal Func<int, Fix64>? ModernSoftClaimCharterRangeFactor { get; set; }

    private int PowerStationCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.PowerStation) : 0;
    private int GridLineCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.GridLine) : 0;
    private int HydroDamCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.HydroelectricDam) : 0;
    private int NuclearReactorCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.NuclearReactor) : 0;
    private int HighwayCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.Highway) : 0;
    private int AirfieldCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.Airfield) : 0;
    private int RadarStationCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.RadarStation) : 0;
    private int BroadcastStudioCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.BroadcastStudio) : 0;
    private int IntelligenceServiceCount(SettlementState s) => ModernChain ? IronWorksCount(s, IronStructure.IntelligenceService) : 0;

    internal bool ModernRadarCoversTile(int civ, int tile)
    {
        if (!ModernChain || !Done(civ, "DEF-13")) return false;
        foreach (SettlementState station in _settlements)
            if (station.Civilization == civ && RadarStationCount(station) > 0 &&
                HexGrid.Distance(station.SiteTile, tile, _world.Width) <= 12) return true;
        return false;
    }

    private int StaffedHydroDamCount(SettlementState s)
    {
        int operators = OperatorsHeld(s);
        int staffedStations = Math.Min(PowerStationCount(s), operators);
        return Math.Min(HydroDamCount(s), Math.Max(0, operators - staffedStations));
    }

    private int StaffedNuclearReactorCount(SettlementState s)
    {
        int operators = OperatorsHeld(s);
        int staffedStations = Math.Min(PowerStationCount(s), operators);
        int staffedDams = Math.Min(HydroDamCount(s), Math.Max(0, operators - staffedStations));
        return Math.Min(NuclearReactorCount(s), Math.Max(0, operators - staffedStations - staffedDams));
    }

    private int StaffedAirfieldCount(SettlementState s)
    {
        int operators = OperatorsHeld(s);
        int staffedGrid = Math.Min(PowerStationCount(s) + HydroDamCount(s) + NuclearReactorCount(s), operators);
        int staffedOil = Math.Min(OilWellCount(s) + RefineryCount(s), Math.Max(0, operators - staffedGrid));
        return Math.Min(AirfieldCount(s), Math.Max(0, operators - staffedGrid - staffedOil));
    }

    private int StaffedBroadcastStudioCount(SettlementState s)
    {
        int operators = OperatorsHeld(s);
        int staffedGrid = Math.Min(PowerStationCount(s) + HydroDamCount(s) + NuclearReactorCount(s), operators);
        int staffedOil = Math.Min(OilWellCount(s) + RefineryCount(s), Math.Max(0, operators - staffedGrid));
        int staffedAirfields = Math.Min(AirfieldCount(s), Math.Max(0, operators - staffedGrid - staffedOil));
        return Math.Min(BroadcastStudioCount(s), Math.Max(0, operators - staffedGrid - staffedOil - staffedAirfields));
    }

    internal int ModernBroadcastStudioCountFor(int civ)
        => ModernChain && (uint)civ < (uint)CivilizationCount
            ? CivWorksCount(civ, IronStructure.BroadcastStudio)
            : 0;

    internal int ModernStaffedBroadcastStudioCountFor(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return 0;
        int staffed = 0;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ) staffed += StaffedBroadcastStudioCount(settlement);
        return staffed;
    }

    private int ModernGridLineTiles(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        return capital < 0 || capital == s.Id ? 1 : Math.Max(1, WalkingTiles(_settlements[capital].SiteTile, s.SiteTile));
    }

    private int ModernHighwayTiles(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        return capital < 0 || capital == s.Id ? 0 : Math.Max(1, WalkingTiles(_settlements[capital].SiteTile, s.SiteTile));
    }

    private Fix64 ModernGridCopperNeed(SettlementState s, IronSpec spec)
        => ModernChain && spec.Name == "grid_line" ? Fix64.FromRatio(ModernGridLineTiles(s), 10) : Fix64.Zero;

    private Fix64 ModernGridSteelNeed(SettlementState s, IronSpec spec)
        => ModernChain && spec.Name == "grid_line" ? Fix64.FromRatio(ModernGridLineTiles(s), 10) :
           ModernChain && spec.Name == "highway" ? Fix64.FromRatio(ModernHighwayTiles(s), 10) : Fix64.Zero;

    private Fix64 ModernHighwayCementNeed(SettlementState s, IronSpec spec)
        => !ModernChain ? Fix64.Zero : spec.Name switch
        {
            "highway" => Fix64.FromInt(ModernHighwayTiles(s)),
            "airfield" => Fix64.FromInt(20),
            _ => Fix64.Zero,
        };

    private Fix64 ModernReactorAlloyNeed(IronSpec spec)
        => ModernChain && spec.Name == "reactor" ? Fix64.FromInt(20) : Fix64.Zero;

    private Fix64 ModernComputingTransistorNeed(IronSpec spec)
        => ModernChain && spec.Name == "computing_center" ? Fix64.FromInt(4) : Fix64.Zero;

    private int OperatorsHeld(SettlementState s)
    {
        int count = 0;
        foreach (FigureState figure in Residents(s.Id)) if (figure.Role == Role.Operator) count++;
        return count;
    }

    private int ModernOperatorsWanted(SettlementState s)
    {
        if (!ModernChain) return 0;
        int oilOperators = OilWellCount(s) + RefineryCount(s);
        if (!(Done(s.Civilization, "NRG-09") || Done(s.Civilization, "WAR-19"))) return oilOperators;
        return PowerStationCount(s) + HydroDamCount(s) + NuclearReactorCount(s) + oilOperators + AirfieldCount(s) + BroadcastStudioCount(s) +
            EnrichmentWorksCount(s) * ModernEnrichmentOperators + IntelligenceServiceCount(s) + ModernArcFurnaceCount(s);
    }

    /// <summary>Oil and refinery operators still needed after preserving the staff reserved for grid sources.</summary>
    private int ModernOilOperatorShortfall(SettlementState s, int operatorsWanted)
    {
        if (!ModernChain) return 0;
        bool allModernOperatorsUnlocked = Done(s.Civilization, "NRG-09") || Done(s.Civilization, "WAR-19");
        int oilInfrastructure = OilWellCount(s) + RefineryCount(s);
        if (oilInfrastructure == 0) return 0;
        int gridOperators = allModernOperatorsUnlocked ? PowerStationCount(s) + HydroDamCount(s) + NuclearReactorCount(s) : 0;
        int oilOperatorsWanted = allModernOperatorsUnlocked
            ? Math.Min(oilInfrastructure, Math.Max(0, operatorsWanted - gridOperators))
            : oilInfrastructure;
        int oilOperatorsHeld = Math.Min(oilOperatorsWanted, Math.Max(0, OperatorsHeld(s) - gridOperators));
        return Math.Max(0, oilOperatorsWanted - oilOperatorsHeld);
    }

    private int ModernBroadcastRange(int civ)
    {
        if (!ModernChain || !Done(civ, "ART-12") || !Done(civ, "COM-14")) return 0;
        Fix64 range = Fix64.FromInt(9); // E8 claim radius is the available map-scale broadcast range baseline.
        if (Done(civ, "ART-13")) range *= Fix64.FromInt(2);
        if (Done(civ, "COM-15")) range *= Fix64.FromRatio(3, 2);
        if (ModernSoftClaimCharterRangeFactor is { } charter)
        {
            Fix64 charterFactor = charter(civ);
            if (charterFactor <= Fix64.Zero) return 0;
            range *= charterFactor;
        }
        return Math.Max(1, range.RoundToInt());
    }

    private uint ModernSoftClaimProjectorsAt(int targetCiv, int tile)
    {
        if (!ModernChain || targetCiv < 0 || targetCiv >= CivilizationCount || tile < 0 || tile >= _world.TileCount ||
            !IsOwnTile(targetCiv, tile)) return 0;
        uint sources = 0;
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState source = _settlements[i];
            int civ = source.Civilization;
            if ((uint)civ >= (uint)CivilizationCount || civ == targetCiv || civ >= 32 ||
                !IsMember(source, civ) || StaffedBroadcastStudioCount(source) <= 0) continue;
            int range = ModernBroadcastRange(civ);
            if (range == 0 || HexGrid.Distance(source.SiteTile, tile, _world.Width) > range) continue;
            sources |= 1u << civ;
        }
        return sources;
    }

    internal uint ModernSoftClaimProjectorsAtTile(int targetCiv, int tile)
        => ModernSoftClaimProjectorsAt(targetCiv, tile);

    private int ModernSoftClaimPressureAt(int targetCiv, int tile)
    {
        uint sources = ModernSoftClaimProjectorsAt(targetCiv, tile);
        int count = 0;
        for (int civ = 0; civ < CivilizationCount && civ < 32; civ++)
            if ((sources & (1u << civ)) != 0) count++;
        return Math.Min(15, count * 5); // one five-point Cohesion pressure per projecting rival; bounded at three rivals.
    }

    internal int ModernSoftClaimPressureAtTile(int targetCiv, int tile) => ModernSoftClaimPressureAt(targetCiv, tile);

    /// <summary>Whether a staffed, live broadcast reaches any currently owned settlement of the target civilization.</summary>
    internal bool ModernSoftClaimPressuresCiv(int projectorCiv, int targetCiv)
    {
        if (!ModernChain || projectorCiv < 0 || projectorCiv >= CivilizationCount || projectorCiv >= 32 ||
            targetCiv < 0 || targetCiv >= CivilizationCount || projectorCiv == targetCiv) return false;
        foreach (SettlementState target in _settlements)
            if (target.Civilization == targetCiv && IsMember(target, targetCiv) &&
                (ModernSoftClaimProjectorsAt(targetCiv, target.SiteTile) & (1u << projectorCiv)) != 0) return true;
        return false;
    }

    private bool ModernBroadcastStudioWanted(SettlementState s)
    {
        int range = ModernBroadcastRange(s.Civilization);
        if (range == 0 || !IsMember(s, s.Civilization)) return false;
        foreach (SettlementState rival in _settlements)
            if (rival.Civilization != s.Civilization && IsMember(rival, rival.Civilization) &&
                IsOwnTile(rival.Civilization, rival.SiteTile) &&
                HexGrid.Distance(s.SiteTile, rival.SiteTile, _world.Width) <= range) return true;
        return false;
    }

    private int ModernResearcherSlots(SettlementState s)
        => ModernChain && Done(s.Civilization, "LRN-12")
            ? ResearchLaboratoryCount(s) + IronWorksCount(s, IronStructure.ComputingCenter) +
                (s.Metal is { IronBuildKind: (int)IronStructure.ComputingCenter } &&
                 IronBuildFeasible(s, IronStructure.ComputingCenter) ? 1 : 0)
            : 0;

    private int ResearchLaboratoryCount(SettlementState s)
        => ModernChain ? IronWorksCount(s, IronStructure.ResearchLaboratory) : 0;

    /// <summary>Researchers staffed across the civilization for LRN-12 Insight (docs/MVP/42 §5.4).</summary>
    public int ResearcherHeads(int civ)
    {
        if (!ModernChain) return 0;
        int count = 0;
        foreach (FigureState figure in _figures)
            if (figure.Role == Role.Researcher && figure.Civilization == civ) count++;
        return count;
    }

    private int ResearcherHeadsAt(int settlementId)
    {
        int count = 0;
        foreach (FigureState figure in Residents(settlementId)) if (figure.Role == Role.Researcher) count++;
        return count;
    }

    /// <summary>Whether a Modern computing center has its researcher post filled and can raise researcher Insight.</summary>
    internal bool ModernComputingCenterStaffed(int civ)
    {
        if (!ModernChain) return false;
        foreach (SettlementState s in _settlements)
            if (s.Civilization == civ && ModernComputingCenterStaffedAt(s.Id)) return true;
        return false;
    }

    /// <summary>Whether a settlement's Modern computing center has its researcher post filled.</summary>
    internal bool ModernComputingCenterStaffedAt(int settlementIndex)
    {
        if (!ModernChain || (uint)settlementIndex >= (uint)_settlements.Count) return false;
        SettlementState s = _settlements[settlementIndex];
        return IronWorksCount(s, IronStructure.ComputingCenter) > 0 &&
               ResearcherHeadsAt(s.Id) > ResearchLaboratoryCount(s);
    }

    /// <summary>Whether a settlement has a built Modern computing center, independent of researcher staffing.</summary>
    internal bool ModernComputingCenterBuiltAt(int settlementIndex)
    {
        if (!ModernChain || (uint)settlementIndex >= (uint)_settlements.Count) return false;
        return IronWorksCount(_settlements[settlementIndex], IronStructure.ComputingCenter) > 0;
    }

    /// <summary>Per-site center researcher staffing, adult availability, and operator demand for the Modern harness.</summary>
    internal string ModernComputingCenterStaffingDiagnostic(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return "inactive";
        var sites = new List<string>();
        foreach (SettlementState s in _settlements)
        {
            int centers = IronWorksCount(s, IronStructure.ComputingCenter);
            if (s.Civilization != civ || centers == 0) continue;
            int adults = 0, availableAdults = 0;
            foreach (FigureState figure in Residents(s.Id))
            {
                if (figure.Age is < 14 or >= 60 || figure.Camp >= 0) continue;
                adults++;
                if (figure.Role == Role.None) availableAdults++;
            }
            sites.Add($"{s.Id}:pop={Population(s.Id)}:live={CohesionLive(s)}:seceded={s.Civic?.Seceded ?? false}:freefolk={IsFreeFolk(s)}:" +
                      $"researchers={ResearcherHeadsAt(s.Id)}/{ResearchLaboratoryCount(s)}:" +
                      $"adults={adults}:unassignedAdults={availableAdults}:operators={OperatorsHeld(s)}/{ModernOperatorsWanted(s)}");
        }
        return sites.Count == 0 ? "none" : string.Join("|", sites);
    }

    private bool GridLineCut(SettlementState s) => GridLineCutTile(s) >= 0;

    /// <summary>First rival-owned tile on a town's capital grid line, if its line is physically cut.</summary>
    internal int ModernGridLineCutTileAt(int settlementIndex)
    {
        if ((uint)settlementIndex >= (uint)_settlements.Count) return -1;
        SettlementState s = _settlements[settlementIndex];
        if (!ModernChain || GridLineCount(s) <= 0) return -1;
        return GridLineCutTile(s);
    }

    private int GridLineCutTile(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id) return -1;
        var path = new ModernGridLinePath(_settlements[capital].SiteTile, s.SiteTile, _world.Width, _world.Height);
        for (int k = 0; k <= path.Steps; k++)
        {
            int tile = path.TileAt(k);
            if (IsRivalTile(s.Civilization, tile)) return tile;
        }
        return -1;
    }

    /// <summary>Deterministic straight capital link in odd-r hex coordinates, sampled once per crossed tile.</summary>
    private readonly struct ModernGridLinePath
    {
        private readonly int _fromQ, _fromRow, _steps, _width, _height;
        private readonly long _dq, _dr;

        public ModernGridLinePath(int fromTile, int toTile, int width, int height)
        {
            HexGrid.Coordinates(fromTile, width, out int fromX, out int fromY);
            HexGrid.Coordinates(toTile, width, out int toX, out int toY);
            _fromQ = fromX - (fromY - (fromY & 1)) / 2;
            int toQ = toX - (toY - (toY & 1)) / 2;
            _fromRow = fromY;
            _steps = Math.Max(1, HexGrid.Distance(fromTile, toTile, width));
            _dq = toQ - _fromQ;
            _dr = toY - fromY;
            _width = width;
            _height = height;
        }

        public int Steps => _steps;

        public int TileAt(int index)
        {
            long qNumerator = (long)_fromQ * _steps + _dq * index;
            long rNumerator = (long)_fromRow * _steps + _dr * index;
            long yNumerator = -qNumerator - rNumerator;
            long q = RoundGridLineCoordinate(qNumerator, _steps);
            long cubeY = RoundGridLineCoordinate(yNumerator, _steps);
            long r = RoundGridLineCoordinate(rNumerator, _steps);
            long qError = Math.Abs(q * _steps - qNumerator);
            long yError = Math.Abs(cubeY * _steps - yNumerator);
            long rError = Math.Abs(r * _steps - rNumerator);
            if (qError >= yError && qError >= rError) q = -cubeY - r;
            else if (yError >= rError) cubeY = -q - r;
            else r = -q - cubeY;

            int row = checked((int)r);
            int column = checked((int)(q + (row - (row & 1)) / 2));
            return HexGrid.Index(column, row, _width, _height);
        }
    }

    private static long RoundGridLineCoordinate(long numerator, int denominator)
    {
        long half = denominator / 2;
        return numerator >= 0
            ? (numerator + half) / denominator
            : -((-numerator + half) / denominator);
    }

    private int ModernGridRiversOnLink(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id) return 0;
        int rivers = 0;
        var path = new ModernGridLinePath(_settlements[capital].SiteTile, s.SiteTile, _world.Width, _world.Height);
        for (int k = 0; k <= path.Steps; k++)
            if (_world.Tile(path.TileAt(k)).River) rivers++;
        return rivers;
    }

    private bool ModernGridConnected(SettlementState s)
    {
        if (!ModernChain || !Done(s.Civilization, "NRG-09") || !IsMember(s, s.Civilization)) return false;
        int capital = CapitalOf(s.Civilization);
        if (capital < 0) return false;
        if (capital == s.Id) return true;
        return GridLineCount(s) > 0 && LandConnected(_settlements[capital].SiteTile, s.SiteTile) &&
               (ModernGridRiversOnLink(s) == 0 || IronWorksCount(s, IronStructure.Bridge) > 0) && !GridLineCut(s);
    }

    private bool ModernHighwayConnected(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        return ModernChain && Done(s.Civilization, "TRN-14") && capital >= 0 &&
               (s.Id == capital || HighwayCount(s) > 0 && LandConnected(_settlements[capital].SiteTile, s.SiteTile) &&
                (RiversOnLink(s) == 0 || IronWorksCount(s, IronStructure.Bridge) > 0));
    }

    internal bool ModernHighwayConnectedAt(int settlementIndex)
        => (uint)settlementIndex < (uint)_settlements.Count && ModernHighwayConnected(_settlements[settlementIndex]);

    internal int ModernHighwayMarch(int civ, int fromTile, int toTile, int walk)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return walk;
        int a = HighwayStop(civ, fromTile), b = HighwayStop(civ, toTile);
        if (a == -1 || b == -1 || a == b) return walk;
        int capital = CapitalOf(civ);
        if (capital < 0) return walk;
        int capitalTile = _settlements[capital].SiteTile;
        long linkedWalk = (long)WalkingTiles(fromTile, capitalTile) + WalkingTiles(capitalTile, toTile);
        if (linkedWalk >= int.MaxValue) return walk;
        int highway = Math.Max(1, (int)((linkedWalk + 1) / 2));
        return Math.Min(walk, highway);
    }

    internal int ModernAirTravelTiles(int civ, int fromTile, int toTile)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount || !Done(civ, "TRN-15") ||
            !ModernAirfieldOperationalAt(civ, fromTile) || !ModernAirfieldOperationalAt(civ, toTile)) return int.MaxValue;
        int direct = HexGrid.Distance(fromTile, toTile, _world.Width);
        int engineSpeed = Math.Max(1, (Fix64.FromInt(10) * ModernEngineOutputFactor(civ)).FloorToInt());
        return (direct + engineSpeed - 1) / engineSpeed; // provisional 10x speed, terrain-independent; NRG-17 cuts it to 9x.
    }

    private int HighwayStop(int civ, int tile)
    {
        int capital = CapitalOf(civ);
        if (capital < 0) return -1;
        if (_settlements[capital].SiteTile == tile) return -2;
        foreach (SettlementState s in _settlements)
            if (s.Civilization == civ && s.SiteTile == tile && ModernHighwayConnected(s)) return s.Id;
        return -1;
    }

    private bool ModernAirfieldOperational(SettlementState s)
        => ModernChain && Done(s.Civilization, "TRN-15") && AirfieldCount(s) > 0 &&
           StaffedAirfieldCount(s) > 0 && ModernStock(s, ModernGood.Fuel) >= Fix64.One;

    internal bool ModernAirfieldCanRaid(int civ, int settlementIndex)
        => ModernChain && (uint)settlementIndex < (uint)_settlements.Count &&
           _settlements[settlementIndex].Civilization == civ && !IsFreeFolk(_settlements[settlementIndex]) &&
           ModernAirfieldOperational(_settlements[settlementIndex]);

    private bool ModernAirfieldOperationalAt(int civ, int tile)
    {
        foreach (SettlementState s in _settlements)
            if (s.Civilization == civ && s.SiteTile == tile && ModernAirfieldOperational(s)) return true;
        return false;
    }

    internal bool ModernAirfieldOperationalAtSettlement(int civ, int settlementIndex)
        => (uint)settlementIndex < (uint)_settlements.Count && _settlements[settlementIndex].Civilization == civ &&
           ModernAirfieldOperational(_settlements[settlementIndex]);

    internal int ModernAirSurveyRadiusFor(int civ)
        => ModernChain && (uint)civ < (uint)CivilizationCount && Done(civ, "WAY-12") ? ModernAirSurveyRadius : 0;

    internal bool ModernAirfieldSurveyOperationalAtSettlement(int civ, int settlementIndex)
        => ModernAirSurveyRadiusFor(civ) > 0 && ModernAirfieldOperationalAtSettlement(civ, settlementIndex);

    private void ConsumeModernTransportFuel()
    {
        if (!ModernChain) return;
        foreach (SettlementState s in _settlements)
            if (StaffedAirfieldCount(s) > 0 && ModernStock(s, ModernGood.Fuel) >= Fix64.One)
            {
                AddStock(s, ModernSlot(ModernGood.Fuel), -Fix64.One);
                RecordModernMotorFuelUse(s, Fix64.One);
            }
    }

    private Fix64 ModernGridWorkFactor(SettlementState s)
        => Fix64.One + Fix64.FromRatio(2, 10) * s.ModernGridCoverage;

    /// <summary>Population-weighted grid Insight multiplier for Commons and role output in the research adapter.</summary>
    internal Fix64 ModernGridInsightFactor(int civ)
    {
        if (!ModernChain) return Fix64.One;
        Fix64 people = Fix64.Zero, covered = Fix64.Zero;
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || !IsMember(s, civ)) continue;
            Fix64 population = Fix64.FromInt(Population(s.Id));
            people += population;
            covered += population * s.ModernGridCoverage;
        }
        return people > Fix64.Zero ? Fix64.One + Fix64.FromRatio(1, 10) * covered / people : Fix64.One;
    }

    /// <summary>Fuel and share of grid load for the last completed season (harness diagnostics and pollution ledger).</summary>
    internal (Fix64 Coverage, Fix64 FuelUsed) ModernGridAt(int settlementIndex)
    {
        if (!ModernChain || (uint)settlementIndex >= (uint)_settlements.Count) return (Fix64.Zero, Fix64.Zero);
        SettlementState s = _settlements[settlementIndex];
        return (s.ModernGridCoverage, s.ModernGridFuelUsed);
    }

    internal ModernPowerLedgerSnapshot ModernPowerLedgerFor(int civ)
        => (uint)civ < (uint)_modernPowerLedger.Length ? _modernPowerLedger[civ] : default;

    /// <summary>Capital and non-capital coal/refined-fuel stocks for Modern grid-source diagnostics.</summary>
    internal (Fix64 CapitalCoal, Fix64 OtherCoal, Fix64 CapitalFuel, Fix64 OtherFuel) ModernPowerFuelStocksFor(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return default;
        int capital = CapitalOf(civ);
        int coalSlot = DiscoverySlot(DiscoveryGood.Coal);
        int fuelSlot = ModernSlot(ModernGood.Fuel);
        Fix64 capitalCoal = Fix64.Zero, otherCoal = Fix64.Zero;
        Fix64 capitalFuel = Fix64.Zero, otherFuel = Fix64.Zero;
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || IsFreeFolk(s)) continue;
            bool isCapital = s.Id == capital;
            if (isCapital)
            {
                capitalCoal += Stock(s, coalSlot);
                capitalFuel += Stock(s, fuelSlot);
            }
            else
            {
                otherCoal += Stock(s, coalSlot);
                otherFuel += Stock(s, fuelSlot);
            }
        }
        return (capitalCoal, otherCoal, capitalFuel, otherFuel);
    }

    /// <summary>Private operating state for the viewer's own Modern works, plus public radar state at a currently seen town.</summary>
    internal ushort ModernOperatingFlagsAt(int settlementIndex)
    {
        if (!ModernChain || (uint)settlementIndex >= (uint)_settlements.Count) return 0;
        SettlementState s = _settlements[settlementIndex];
        int civ = s.Civilization;
        if ((uint)civ >= (uint)CivilizationCount) return 0;
        ushort flags = 0;
        if (RadarStationCount(s) > 0 && Done(civ, "DEF-13")) flags |= ModernWorkRadar;

        if (IsFreeFolk(s)) return flags;
        ModernPowerLedgerSnapshot power = ModernPowerLedgerFor(civ);
        if (PowerStationCount(s) > 0)
        {
            if (s.Id == CapitalOf(civ) && power.FossilOutput > Fix64.Zero)
            {
                flags |= ModernWorkPowerStation;
                if (power.RefinedFuelUsed > Fix64.Zero) flags |= ModernWorkPowerStationOil;
            }
        }
        if (HydroDamCount(s) > 0 && StaffedHydroDamCount(s) > 0 && power.HydroOutput > Fix64.Zero) flags |= ModernWorkHydroDam;
        if (NuclearReactorCount(s) > 0 && StaffedNuclearReactorCount(s) > 0 && power.ReactorOutput > Fix64.Zero) flags |= ModernWorkReactor;
        if (OilWellCount(s) > 0 && ModernOilCanBeProduced(s)) flags |= ModernWorkOilWell;
        if (RefineryCount(s) > 0 && ModernRefineryRunning(s) && ModernStock(s, ModernGood.Crude) > Fix64.Zero) flags |= ModernWorkRefinery;
        if (AirfieldCount(s) > 0 && ModernAirfieldOperational(s)) flags |= ModernWorkAirfield;
        if (BroadcastStudioCount(s) > 0 && StaffedBroadcastStudioCount(s) > 0) flags |= ModernWorkStudio;
        if (ResearchLaboratoryCount(s) > 0 && ResearcherHeadsAt(s.Id) > 0) flags |= ModernWorkLaboratory;
        if (ModernComputingCenterStaffedAt(s.Id)) flags |= ModernWorkComputingCenter;
        if (EnrichmentWorksCount(s) > 0 && ModernEnrichmentWorksStaffed(s) && s.ModernGridCoverage > Fix64.Zero) flags |= ModernWorkEnrichment;
        if (IntelligenceServiceCount(s) > 0 && ModernIntelligenceServiceStaffedAt(s)) flags |= ModernWorkIntelligence;
        if (ModernArcFurnaceCount(s) > 0 && ModernArcFurnaceRunning(s)) flags |= ModernWorkArcFurnace;
        return flags;
    }

    /// <summary>
    /// Called once at season end, after production and staffing. It prepares power for the coming season and burns coal, then refined fuel, from the capital's stocks.
    /// A new station is staffed this season and starts contributing to the next; loading the saved coverage makes mid-season replays deterministic.
    /// </summary>
    private void PrepareModernGrid()
    {
        if (!ModernChain) return;
        if (_modernPowerLedger.Length != CivilizationCount) _modernPowerLedger = new ModernPowerLedgerSnapshot[CivilizationCount];
        Array.Clear(_modernPowerLedger, 0, _modernPowerLedger.Length);
        foreach (SettlementState s in _settlements)
        {
            s.ModernGridCoverage = Fix64.Zero;
            s.ModernGridFuelUsed = Fix64.Zero;
        }

        int coalSlot = DiscoverySlot(DiscoveryGood.Coal);
        int fuelSlot = ModernSlot(ModernGood.Fuel);
        for (int civ = 0; civ < CivilizationCount; civ++)
        {
            int capital = CapitalOf(civ);
            if (capital < 0) continue;
            SettlementState source = _settlements[capital];
            if (!Done(civ, "NRG-09")) continue;

            Fix64 stationFuelCapacity = Fix64.Zero;
            Fix64 hydroCapacity = Fix64.Zero;
            Fix64 reactorCapacity = Fix64.Zero;
            var connected = new List<(SettlementState Settlement, Fix64 Demand)>(_settlements.Count);
            Fix64 lineEfficiency = Fix64.One - (Done(civ, "CER-13") ? ModernGridInsulatedLoss : ModernGridLineLoss);
            Fix64 demandAtCapital = Fix64.Zero;
            Fix64 demandAtLoads = Fix64.Zero;
            int connectedLines = 0, cutLines = 0;
            foreach (SettlementState destination in _settlements)
            {
                if (destination.Civilization != civ) continue;
                if (destination.Id != capital && GridLineCount(destination) > 0 && GridLineCut(destination)) cutLines++;
                if (!ModernGridConnected(destination)) continue;
                int operators = OperatorsHeld(destination);
                int localStations = Math.Min(PowerStationCount(destination), operators);
                int localDams = StaffedHydroDamCount(destination);
                int localReactors = StaffedNuclearReactorCount(destination);
                stationFuelCapacity += ModernStationCoalPerSeason * Fix64.FromInt(localStations);
                hydroCapacity += ModernHydroDamPowerUnits * Fix64.FromInt(localDams);
                reactorCapacity += ModernReactorPowerUnits * Fix64.FromInt(localReactors);
                Fix64 localDemand = Fix64.FromInt(Population(destination.Id)) * ModernGridUnitsPerResident + ModernNuclearGridDemand(destination);
                Fix64 sourceDemand = destination.Id == capital ? localDemand : localDemand / lineEfficiency;
                if (sourceDemand <= Fix64.Zero) continue;
                demandAtCapital += sourceDemand;
                demandAtLoads += localDemand;
                if (destination.Id != capital) connectedLines += GridLineCount(destination);
                connected.Add((destination, localDemand));
            }

            Fix64 coalFuelAvailable = Fix64.Min(stationFuelCapacity, Stock(source, coalSlot));
            Fix64 refinedFuelAvailable = Fix64.Min(Fix64.Max(Fix64.Zero, stationFuelCapacity - coalFuelAvailable), Stock(source, fuelSlot));
            Fix64 outputFactor = Done(civ, "NRG-17") ? ModernEmissionControlOutput : Fix64.One;
            Fix64 outputPerFuel = ModernStationPowerUnits / ModernStationCoalPerSeason * outputFactor;
            Fix64 coalCapacity = coalFuelAvailable * outputPerFuel;
            Fix64 refinedFuelCapacity = refinedFuelAvailable * outputPerFuel;
            Fix64 fossilCapacity = coalCapacity + refinedFuelCapacity;
            Fix64 capacity = hydroCapacity + reactorCapacity + fossilCapacity;
            if (demandAtCapital <= Fix64.Zero || capacity <= Fix64.Zero)
            {
                _modernPowerLedger[civ] = new ModernPowerLedgerSnapshot(
                    demandAtLoads, demandAtCapital, capacity, Fix64.Zero, Fix64.Zero, Fix64.Zero,
                    Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero,
                    Fix64.Zero,
                    connected.Count, connectedLines, cutLines);
                continue;
            }

            Fix64 coverage = Fix64.Min(Fix64.One, capacity / demandAtCapital);
            Fix64 sourceUse = coverage * demandAtCapital;
            Fix64 hydroUsed = Fix64.Min(hydroCapacity, sourceUse);
            Fix64 reactorUsed = Fix64.Min(reactorCapacity, Fix64.Max(Fix64.Zero, sourceUse - hydroUsed));
            Fix64 fossilUsed = Fix64.Max(Fix64.Zero, sourceUse - hydroUsed - reactorUsed);
            Fix64 coalUsedOutput = Fix64.Min(coalCapacity, fossilUsed);
            Fix64 refinedFuelUsedOutput = Fix64.Min(refinedFuelCapacity, Fix64.Max(Fix64.Zero, fossilUsed - coalUsedOutput));
            Fix64 coalUsed = outputPerFuel <= Fix64.Zero ? Fix64.Zero : Fix64.Min(coalFuelAvailable, coalUsedOutput / outputPerFuel);
            Fix64 refinedFuelUsed = outputPerFuel <= Fix64.Zero ? Fix64.Zero : Fix64.Min(refinedFuelAvailable, refinedFuelUsedOutput / outputPerFuel);
            Fix64 delivered = coverage * demandAtLoads;
            // Use the source-side remainder after delivered load so the fixed-point ledger conserves exactly.
            // This differs from coverage * (source demand - load demand) by at most one raw unit from truncation.
            Fix64 lineLoss = sourceUse - delivered;
            Fix64 powerGenerated = hydroUsed + reactorUsed + fossilUsed;
            if (coalUsed > Fix64.Zero) AddStock(source, coalSlot, -coalUsed);
            if (refinedFuelUsed > Fix64.Zero) AddStock(source, fuelSlot, -refinedFuelUsed);
            source.ModernGridFuelUsed = coalUsed + refinedFuelUsed;
            foreach ((SettlementState destination, _) in connected) destination.ModernGridCoverage = coverage;
            _modernPowerLedger[civ] = new ModernPowerLedgerSnapshot(
                demandAtLoads, demandAtCapital, capacity, hydroUsed, reactorUsed, fossilUsed,
                delivered, lineLoss, coalUsed + refinedFuelUsed,
                coalUsed, refinedFuelUsed,
                powerGenerated - delivered - lineLoss, coverage, connected.Count, connectedLines, cutLines);
        }
    }

    /// <summary>Seeded annual reactor risk; a failure permanently idles that source and leaves decaying contamination (docs/MVP/42 §5.1).</summary>
    private void AdvanceModernReactorMeltdowns(int season)
    {
        if (!ModernChain || season % 4 != 3) return;
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState reactor = _settlements[i];
            if (NuclearReactorCount(reactor) == 0 || StaffedNuclearReactorCount(reactor) == 0) continue;
            int riskBasisPoints = 20; // 0.2% per reactor-year, P
            if (Done(reactor.Civilization, "INQ-16")) riskBasisPoints /= 2;
            if (Done(reactor.Civilization, "GOV-14")) riskBasisPoints /= 2;
            Pcg32 roll = Pcg32.ForStream(_seed, ModernReactorStream, (ulong)(uint)reactor.Id, season / 4);
            if (roll.NextBelow(10_000) >= (uint)riskBasisPoints) continue;
            if (reactor.Metal?.IronWorks is { } works) works[(int)IronStructure.NuclearReactor] = 0;
            _pollution ??= new Fix64[_world.TileCount];
            AddPollution(reactor.SiteTile, Fix64.FromInt(100));
            foreach (int tile in RangeTiles(reactor.SiteTile))
            {
                int distance = HexGrid.Distance(reactor.SiteTile, tile, _world.Width);
                if (distance == 1) AddPollution(tile, Fix64.FromInt(75));
                else if (distance == 2) AddPollution(tile, Fix64.FromInt(50));
            }
        }
    }

    private bool ModernPowerStationWanted(int civ)
    {
        int capital = CapitalOf(civ);
        if (capital < 0) return false;
        int stations = CivWorksCount(civ, IronStructure.PowerStation);
        int dams = CivWorksCount(civ, IronStructure.HydroelectricDam);
        int reactors = CivWorksCount(civ, IronStructure.NuclearReactor);
        if (stations == 0 && dams == 0 && reactors == 0) return true;
        if (stations >= MaxModernPowerStations) return false;
        SettlementState source = _settlements[capital];
        if (!ModernPowerFuelSupplyExists(civ)) return false;
        Fix64 output = ModernGridProjectedCapacity(civ);
        if (output <= Fix64.Zero) return stations == 0;
        // Supply the towns already connected before extending the network further. Otherwise each new line
        // adds load while generation stays fixed, leaving every factory at a fraction of its useful coverage.
        if (ModernGridDemandAtSource(civ) > output * Fix64.FromRatio(9, 10)) return true;
        foreach (SettlementState town in _settlements)
        {
            if (town.Civilization != civ || town.Id == capital || !IsMember(town, civ) || GridLineCount(town) > 0 || Population(town.Id) == 0) continue;
            if (LandConnected(source.SiteTile, town.SiteTile) && (ModernGridRiversOnLink(town) == 0 || IronWorksCount(town, IronStructure.Bridge) > 0) && !GridLineCut(town))
                return false; // expand the network while current capacity still has headroom
        }
        return false;
    }

    private bool ModernPowerFuelSupplyExists(int civ)
    {
        int capital = CapitalOf(civ);
        if (capital < 0) return false;
        SettlementState source = _settlements[capital];
        if (Stock(source, DiscoverySlot(DiscoveryGood.Coal)) > Fix64.Zero || CoalObtainable(source)) return true;
        if (ModernStock(source, ModernGood.Fuel) > Fix64.Zero) return true;

        foreach (SettlementState town in _settlements)
        {
            if (town.Civilization != civ || IsFreeFolk(town)) continue;
            if (Stock(town, DiscoverySlot(DiscoveryGood.Coal)) > Fix64.Zero ||
                ModernStock(town, ModernGood.Fuel) > Fix64.Zero) return true;
        }

        // A station may be built before its first fuel transfer. Once it exists, the season-start sharing pass
        // pools remote coal and refined fuel at the capital for the following grid dispatch.
        foreach (SettlementState town in _settlements)
            if (town.Civilization == civ && OilWellCount(town) > 0 && RefineryCount(town) > 0 && ModernOilDepositInReach(town))
                return true;
        return false;
    }

    private bool ModernHydroDamWanted(int civ)
    {
        if (!ModernChain || CivWorksCount(civ, IronStructure.HydroelectricDam) >= MaxModernHydroDams ||
            ModernGridDemandAtSource(civ) <= ModernGridProjectedCapacity(civ) * Fix64.FromRatio(9, 10)) return false;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ && settlement.Metal is { } metal &&
                metal.IronBuildKind == (int)IronStructure.HydroelectricDam) return false;
        return true;
    }

    private bool ModernReactorWanted(int civ)
        => ModernChain && Done(civ, "NRG-12") && CivWorksCount(civ, IronStructure.NuclearReactor) < MaxModernReactors &&
           ModernGridDemandAtSource(civ) > ModernGridProjectedCapacity(civ) * Fix64.FromRatio(9, 10);

    private bool ModernHighwayWanted(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        return ModernChain && Done(s.Civilization, "TRN-14") && s.Civic is { Tier: >= 1 } && Population(s.Id) >= 80 &&
               capital >= 0 && capital != s.Id && HighwayCount(s) == 0 && IsMember(s, s.Civilization) &&
               LandConnected(_settlements[capital].SiteTile, s.SiteTile) &&
               (RiversOnLink(s) == 0 || IronWorksCount(s, IronStructure.Bridge) > 0) && !GridLineCut(s);
    }

    private bool ModernAirfieldWanted(SettlementState s)
        => ModernChain && Done(s.Civilization, "TRN-15") && s.Civic is { Tier: >= 1 } && Population(s.Id) >= 80 && AirfieldCount(s) == 0;

    private Fix64 ModernGridProjectedCapacity(int civ)
    {
        int capital = CapitalOf(civ);
        if (capital < 0) return Fix64.Zero;
        // Compare only sources able to contribute through the current grid; an unstaffed or isolated work cannot block a needed source.
        int staffedCapitalStations = Math.Min(PowerStationCount(_settlements[capital]), OperatorsHeld(_settlements[capital]));
        Fix64 fossil = ModernPowerFuelSupplyExists(civ)
            ? ModernStationPowerUnits * Fix64.FromInt(staffedCapitalStations)
            : Fix64.Zero;
        Fix64 hydro = Fix64.Zero, reactor = Fix64.Zero;
        foreach (SettlementState source in _settlements)
        {
            if (source.Civilization != civ || (HydroDamCount(source) == 0 && NuclearReactorCount(source) == 0) ||
                !ModernGridConnected(source)) continue;
            hydro += ModernHydroDamPowerUnits * Fix64.FromInt(StaffedHydroDamCount(source));
            reactor += ModernReactorPowerUnits * Fix64.FromInt(StaffedNuclearReactorCount(source));
        }
        Fix64 output = fossil + hydro + reactor;
        return Done(civ, "NRG-17") ? output * ModernEmissionControlOutput : output;
    }

    private Fix64 ModernGridDemandAtSource(int civ)
    {
        int capital = CapitalOf(civ);
        if (capital < 0) return Fix64.Zero;
        Fix64 efficiency = Fix64.One - (Done(civ, "CER-13") ? ModernGridInsulatedLoss : ModernGridLineLoss);
        Fix64 demand = Fix64.Zero;
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || !ModernGridConnected(s)) continue;
            Fix64 local = Fix64.FromInt(Population(s.Id)) * ModernGridUnitsPerResident + ModernNuclearGridDemand(s);
            demand += s.Id == capital ? local : local / efficiency;
        }
        return demand;
    }

    private bool ModernGridLineWanted(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        return ModernChain && capital >= 0 && ModernPowerSourceCount(s.Civilization) > 0 && s.Id != capital &&
               IsMember(s, s.Civilization) && GridLineCount(s) == 0 && Population(s.Id) > 0;
    }

    private int ModernPowerSourceCount(int civ)
        => CivWorksCount(civ, IronStructure.PowerStation) + CivWorksCount(civ, IronStructure.HydroelectricDam) + CivWorksCount(civ, IronStructure.NuclearReactor);

    private bool ModernDamReducesFloods(int riverComponent)
    {
        if (!ModernChain || riverComponent < 0) return false;
        if (_modernDamRiverComponents is null)
        {
            int componentCount = 0;
            foreach (int component in _riverComponentByTile)
                if (component >= 0) componentCount = Math.Max(componentCount, component + 1);
            _modernDamRiverComponents = new bool[componentCount];
            for (int i = 0; i < _settlements.Count; i++)
            {
                SettlementState dam = _settlements[i];
                if (StaffedHydroDamCount(dam) == 0) continue;
                int nearestDistance = _civic.CanalRiverDist + 1;
                int nearestTile = int.MaxValue;
                int nearestComponent = -1;
                for (int tile = 0; tile < _world.TileCount; tile++)
                {
                    int component = _riverComponentByTile[tile];
                    if (component < 0 || !_world.Tile(tile).River) continue;
                    int distance = HexGrid.Distance(dam.SiteTile, tile, _world.Width);
                    if (distance > _civic.CanalRiverDist ||
                        distance > nearestDistance || distance == nearestDistance && tile >= nearestTile) continue;
                    nearestDistance = distance;
                    nearestTile = tile;
                    nearestComponent = component;
                }
                if (nearestComponent >= 0) _modernDamRiverComponents[nearestComponent] = true;
            }
        }
        return (uint)riverComponent < (uint)_modernDamRiverComponents.Length && _modernDamRiverComponents[riverComponent];
    }

    internal Fix64 FixtureModernGridWorkFactor(int settlementIndex)
        => ModernChain && (uint)settlementIndex < (uint)_settlements.Count ? ModernGridWorkFactor(_settlements[settlementIndex]) : Fix64.One;

    private void HashModernGrid(ref StateHasher hash)
    {
        if (!ModernChain) return;
        bool any = false;
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState s = _settlements[i];
            if (s.ModernGridCoverage == Fix64.Zero && s.ModernGridFuelUsed == Fix64.Zero) continue;
            if (!any) { hash.Add(ModernGridHashTag); any = true; }
            hash.Add(i); hash.Add(s.ModernGridCoverage); hash.Add(s.ModernGridFuelUsed);
        }
    }

    private void WriteModernGrid(BinaryWriter writer)
    {
        if (!ModernChain) return;
        writer.Write(ModernGridSnapshotMagic);
        writer.Write(_settlements.Count);
        foreach (SettlementState s in _settlements)
        {
            writer.Write(s.ModernGridCoverage.Raw);
            writer.Write(s.ModernGridFuelUsed.Raw);
        }
    }

    private void ReadModernGrid(BinaryReader reader)
    {
        if (!ModernChain) return;
        if (reader.ReadUInt32() != ModernGridSnapshotMagic) throw new InvalidDataException("Modern snapshot has no grid ledger tail.");
        int count = reader.ReadInt32();
        if (count != _settlements.Count) throw new InvalidDataException("Modern grid snapshot settlement count differs.");
        for (int i = 0; i < count; i++)
        {
            Fix64 coverage = Fix64.FromRaw(reader.ReadInt64());
            Fix64 fuelUsed = Fix64.FromRaw(reader.ReadInt64());
            if (coverage < Fix64.Zero || coverage > Fix64.One || fuelUsed < Fix64.Zero ||
                fuelUsed > ModernStationCoalPerSeason * Fix64.FromInt(CivWorksCount(_settlements[i].Civilization, IronStructure.PowerStation)))
                throw new InvalidDataException("Modern grid snapshot contains invalid coverage or fuel use.");
            _settlements[i].ModernGridCoverage = coverage;
            _settlements[i].ModernGridFuelUsed = fuelUsed;
        }
    }

    private void WriteModernTerritoryCohesion(BinaryWriter writer)
    {
        if (!ModernChain) return;
        writer.Write(ModernTerritoryCohesionSnapshotMagic);
        writer.Write(_settlements.Count);
        foreach (SettlementState settlement in _settlements) writer.Write(settlement.TerritoryCohesion.Raw);
    }

    private void ReadModernTerritoryCohesion(BinaryReader reader)
    {
        if (!ModernChain) return;
        if (reader.ReadUInt32() != ModernTerritoryCohesionSnapshotMagic)
            throw new InvalidDataException("Modern snapshot has no territory-cohesion tail.");
        int count = reader.ReadInt32();
        if (count != _settlements.Count) throw new InvalidDataException("Modern territory-cohesion settlement count differs.");
        for (int i = 0; i < count; i++)
        {
            Fix64 cohesion = Fix64.FromRaw(reader.ReadInt64());
            if (cohesion < Fix64.Parse("0.6") || cohesion > Fix64.Parse("1.2"))
                throw new InvalidDataException("Modern snapshot contains invalid territory Cohesion.");
            _settlements[i].TerritoryCohesion = cohesion;
        }
    }
}
