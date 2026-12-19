using System;
using CivSim.Sim.Research;

namespace CivSim.Sim.View;

/// <summary>Read-only Modern information for the viewer, including coarse public cues for currently visible settlements.</summary>
public sealed class ModernFrame
{
    public const byte SkylineStationWorking = 1 << 0;
    public const byte SkylineRefineryFlare = 1 << 1;
    public const byte SkylineSkyscraper = 1 << 2;
    public const byte SkylineAirfield = 1 << 3;
    public const byte SkylineBroadcastMast = 1 << 4;
    public const byte SkylineReactor = 1 << 5;
    public const byte SkylineLitGrid = 1 << 6;
    /// <summary>Visible Modern city has TER-13 suburbs replacing its terrace blocks.</summary>
    public const byte SkylineSuburb = 1 << 7;
    /// <summary>Bit in <see cref="SettlementOperatingFlags"/> for a staffed computing center; own live towns only.</summary>
    public const ushort OperatingComputingCenter = 1 << 13;

    public bool Active;
    /// <summary>Whether the viewer has a staffed WAR-19 service; its private intelligence readouts are then populated in MatchFrame.</summary>
    public bool IntelligenceStaffed;
    /// <summary>The viewer's public Modern Charter, or 0 before the GOV-17 choice.</summary>
    public byte Charter;
    /// <summary>True when the viewer's nuclear first use voided its Concord benefits.</summary>
    public bool CharterBenefitsVoided;
    /// <summary>True after the viewer has paid a nuclear first-use Legacy penalty.</summary>
    public bool NuclearAggressor;
    /// <summary>Arms-control treaty partner for the viewer, or -1.</summary>
    public int ArmsControlPartnerCiv = -1;
    /// <summary>The viewer's exact current warhead stock (Fix64 raw Q32.32).</summary>
    public long NuclearWarheadCountRaw;
    /// <summary>True while the viewer has GOV-17 and has not yet made the once-per-match Charter choice.</summary>
    public bool CharterPending;
    /// <summary>The Charter the Council would select from the viewer's current Leaning if the player leaves the choice open.</summary>
    public byte CharterRecommendation;
    /// <summary>Viewer's Modern standing order to answer nuclear strikes automatically.</summary>
    public bool NuclearRetaliation;
    /// <summary>Completed E8 rows on the documented KEY-10 preparation list; populated only for the viewer.</summary>
    public int ApexPreparationDone;
    /// <summary>Total E8 rows on the catalog-derived KEY-10 preparation list.</summary>
    public int ApexPreparationTotal;
    /// <summary>Completed immediate prerequisites of KEY-10's four prerequisite projects; populated only for the viewer.</summary>
    public int ApexReadinessDone;
    /// <summary>Distinct immediate prerequisites of KEY-10's four prerequisite projects.</summary>
    public int ApexReadinessTotal;
    /// <summary>True after any civilization reaches KEY-8 and shared climate effects begin.</summary>
    public bool ClimateActive;
    /// <summary>Shared bounded climate stress, 0–100 percent.</summary>
    public int ClimateStressPercent;
    /// <summary>Currently visible tiles with active Modern fallout; hidden tiles are omitted.</summary>
    public int FalloutTileCount;
    public int[] FalloutTile = Array.Empty<int>();
    /// <summary>Fallout level (1–100), aligned with <see cref="FalloutTile"/>.</summary>
    public byte[] FalloutLevel = Array.Empty<byte>();
    /// <summary>Currently visible land tiles covered by a Modern reservoir; hidden tiles are omitted.</summary>
    public int ReservoirTileCount;
    public int[] ReservoirTile = Array.Empty<int>();
    /// <summary>Viewer-visible soft-claim tile projections; each row names one projector and its bounded combined pressure.</summary>
    public int SoftClaimCount;
    public int[] SoftClaimTile = Array.Empty<int>();
    public byte[] SoftClaimProjectorCiv = Array.Empty<byte>();
    public byte[] SoftClaimStrength = Array.Empty<byte>();
    /// <summary>Whether the public World Assembly has a pending vote.</summary>
    public bool AssemblyVotePending;
    /// <summary>Proposer of the public pending assembly motion, or -1 when none.</summary>
    public int AssemblyProposerCiv = -1;
    /// <summary>Target of the public pending assembly motion, or -1 when none.</summary>
    public int AssemblyTargetCiv = -1;
    /// <summary>WorldAssemblyMotionKind enum value for the pending motion.</summary>
    public byte AssemblyMotionType;
    /// <summary>TradeGood enum value for the pending motion; 0 means broad sanctions.</summary>
    public byte AssemblyGood;
    /// <summary>Absolute season when the pending assembly vote resolves.</summary>
    public int AssemblyMeetingSeason = -1;
    /// <summary>Per-target war flags for the viewer: bit 0 a one-use Concord mandate, bit 1 a defensive pact entry is available.</summary>
    public byte[] AssemblyWarMandate = Array.Empty<byte>();
    /// <summary>Whether the viewer belongs to a live Modern collective-security pact.</summary>
    public bool OwnCollectiveSecurityPact;
    /// <summary>Member civilization ids in the viewer's live Modern collective-security pact, including the viewer.</summary>
    public int OwnCollectiveSecurityMemberCount;
    public byte[] OwnCollectiveSecurityMemberCiv = Array.Empty<byte>();
    /// <summary>Viewer's population-weighted share with any grid coverage, 0–100 percent.</summary>
    public int GridCoveragePercent;
    /// <summary>Viewer's last-season grid demand in raw Q32.32 power units.</summary>
    public long GridLoadDemandRaw;
    /// <summary>Viewer's last-season available grid capacity in raw Q32.32 power units.</summary>
    public long GridAvailableCapacityRaw;
    /// <summary>Viewer's last-season hydro output in raw Q32.32 power units.</summary>
    public long GridHydroOutputRaw;
    /// <summary>Viewer's last-season reactor output in raw Q32.32 power units.</summary>
    public long GridReactorOutputRaw;
    /// <summary>Viewer's last-season fossil output in raw Q32.32 power units.</summary>
    public long GridFossilOutputRaw;
    /// <summary>Viewer's last-season delivered grid power in raw Q32.32 power units.</summary>
    public long GridDeliveredPowerRaw;
    /// <summary>Viewer's last-season grid line loss in raw Q32.32 power units.</summary>
    public long GridLineLossRaw;
    /// <summary>Viewer's last-season coal burned by grid sources in raw Q32.32 stock units.</summary>
    public long GridCoalFuelUsedRaw;
    /// <summary>Viewer's last-season refined fuel burned by grid sources in raw Q32.32 stock units.</summary>
    public long GridRefinedFuelUsedRaw;
    /// <summary>Total crude-oil stock in the viewer's settlements, rounded to litres.</summary>
    public int CrudeOilLitres;
    /// <summary>Total refined-fuel stock in the viewer's settlements, rounded to litres.</summary>
    public int RefinedFuelLitres;
    /// <summary>Total silicon stock in the viewer's settlements, in raw Q32.32 units.</summary>
    public long SiliconStockRaw;
    /// <summary>Total transistor stock in the viewer's settlements, in raw Q32.32 units.</summary>
    public long TransistorStockRaw;
    /// <summary>Per-settlement grid coverage for the viewer's own live towns, aligned with the MatchFrame settlement block.</summary>
    public byte[] SettlementGridCoveragePercent = Array.Empty<byte>();
    /// <summary>Visible first rival tile interrupting each owned settlement's capital grid line, or -1 when uncut/unknown.</summary>
    public int[] SettlementGridLineCutTile = Array.Empty<int>();
    /// <summary>Per-settlement fuel burned by grid stations in raw Q32.32 stock units.</summary>
    public long[] SettlementGridFuelUsedRaw = Array.Empty<long>();
    /// <summary>Per-settlement crude-oil stock for the viewer's own live towns, rounded to litres and aligned with the MatchFrame settlement block.</summary>
    public int[] SettlementCrudeOilLitres = Array.Empty<int>();
    /// <summary>Per-settlement refined-fuel stock for the viewer's own live towns, rounded to litres and aligned with the MatchFrame settlement block.</summary>
    public int[] SettlementRefinedFuelLitres = Array.Empty<int>();
    /// <summary>Per-settlement silicon stock for the viewer's own live towns, raw Q32.32 units and aligned with the MatchFrame settlement block.</summary>
    public long[] SettlementSiliconStockRaw = Array.Empty<long>();
    /// <summary>Per-settlement transistor stock for the viewer's own live towns, raw Q32.32 units and aligned with the MatchFrame settlement block.</summary>
    public long[] SettlementTransistorStockRaw = Array.Empty<long>();
    /// <summary>Whether each of the viewer's own live towns has a built computing center, whether or not it is staffed.</summary>
    public byte[] SettlementComputingCenterBuilt = Array.Empty<byte>();
    /// <summary>Per-season site emissions by the viewer's own live towns, aligned with the MatchFrame settlement block.</summary>
    public int[] SettlementEmissions = Array.Empty<int>();
    /// <summary>Operational state for the viewer's live works plus public radar tells in currently visible towns; see <see cref="OperatingComputingCenter"/>.</summary>
    public ushort[] SettlementOperatingFlags = Array.Empty<ushort>();
    /// <summary>Coarse public skyline cues for the viewer's live towns and currently visible towns; contains no counts or stocks.</summary>
    public byte[] SettlementSkylineFlags = Array.Empty<byte>();
    /// <summary>Capital-to-town highway links that are connected for the viewer's civilization.</summary>
    public int HighwayRouteCount;
    public int[] HighwayRouteFromTile = Array.Empty<int>();
    public int[] HighwayRouteToTile = Array.Empty<int>();
    /// <summary>Renderer traffic tokens per connected highway (combined endpoint fuel, halved on a grid cut, rounded up, capped at 12).</summary>
    public byte[] HighwayTrafficVehicleCount = Array.Empty<byte>();
    /// <summary>Operational airfield links, shown as a capital hub or first operational hub to other fields.</summary>
    public int AirRouteCount;
    public int[] AirRouteFromTile = Array.Empty<int>();
    public int[] AirRouteToTile = Array.Empty<int>();
    /// <summary>Adjacent visible land-tile pairs marking a live DEF-12 front line.</summary>
    public int FrontEdgeCount;
    public int[] FrontEdgeTileA = Array.Empty<int>();
    public int[] FrontEdgeTileB = Array.Empty<int>();
    internal static int CountApexPreparationDone(ResearchSystem research, int civ)
    {
        int done = 0;
        for (int project = 0; project < research.Catalog.Count; project++)
            if (research.Catalog.IsModernApexPreparation(project) && research.IsDone(civ, project)) done++;
        return done;
    }

    internal void EnsureCivs(int count)
    {
        if (AssemblyWarMandate.Length >= count && OwnCollectiveSecurityMemberCiv.Length >= count) return;
        int size = Math.Max(count, Math.Max(4, AssemblyWarMandate.Length * 2));
        AssemblyWarMandate = new byte[size];
        if (OwnCollectiveSecurityMemberCiv.Length < size) OwnCollectiveSecurityMemberCiv = new byte[size];
    }

    internal void EnsureSettlements(int count)
    {
        if (SettlementGridCoveragePercent.Length >= count && SettlementGridLineCutTile.Length >= count && SettlementOperatingFlags.Length >= count && SettlementSkylineFlags.Length >= count &&
            SettlementGridFuelUsedRaw.Length >= count && SettlementSiliconStockRaw.Length >= count && SettlementTransistorStockRaw.Length >= count &&
            SettlementComputingCenterBuilt.Length >= count) return;
        int size = Math.Max(count, Math.Max(4, SettlementGridCoveragePercent.Length * 2));
        SettlementGridCoveragePercent = new byte[size];
        SettlementGridLineCutTile = new int[size];
        SettlementGridFuelUsedRaw = new long[size];
        SettlementCrudeOilLitres = new int[size];
        SettlementRefinedFuelLitres = new int[size];
        SettlementSiliconStockRaw = new long[size];
        SettlementTransistorStockRaw = new long[size];
        SettlementComputingCenterBuilt = new byte[size];
        SettlementEmissions = new int[size];
        SettlementOperatingFlags = new ushort[size];
        SettlementSkylineFlags = new byte[size];
    }

    internal void EnsureFallout(int count)
    {
        if (FalloutTile.Length >= count) return;
        FalloutTile = new int[count];
        FalloutLevel = new byte[count];
    }

    internal void EnsureReservoir(int count)
    {
        if (ReservoirTile.Length >= count) return;
        ReservoirTile = new int[count];
    }

    internal void EnsureSoftClaim(int count)
    {
        if (SoftClaimTile.Length >= count) return;
        int size = Math.Max(count, Math.Max(8, SoftClaimTile.Length * 2));
        Array.Resize(ref SoftClaimTile, size);
        Array.Resize(ref SoftClaimProjectorCiv, size);
        Array.Resize(ref SoftClaimStrength, size);
    }

    internal void EnsureRoutes(int count)
    {
        if (HighwayRouteFromTile.Length >= count && AirRouteFromTile.Length >= count && HighwayTrafficVehicleCount.Length >= count) return;
        int size = Math.Max(count, Math.Max(4, HighwayRouteFromTile.Length * 2));
        HighwayRouteFromTile = new int[size];
        HighwayRouteToTile = new int[size];
        HighwayTrafficVehicleCount = new byte[size];
        AirRouteFromTile = new int[size];
        AirRouteToTile = new int[size];
    }

    internal void EnsureFrontEdges(int count)
    {
        if (FrontEdgeTileA.Length >= count && FrontEdgeTileB.Length >= count) return;
        int size = Math.Max(count, Math.Max(8, FrontEdgeTileA.Length * 2));
        Array.Resize(ref FrontEdgeTileA, size);
        Array.Resize(ref FrontEdgeTileB, size);
    }
}
