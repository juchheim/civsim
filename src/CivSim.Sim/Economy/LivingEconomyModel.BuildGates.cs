using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>The three parallel build slots of a settlement: the basic list (homes, stores, early works, defenses), the Iron works and the civic buildings.</summary>
public enum BuildTrack : byte { Basic = 0, Iron = 1, Civic = 2 }

/// <summary>The class of reason something is not being built (docs/MVP/30 §2). <see cref="None"/> means the way is clear.</summary>
public enum BuildCause : byte
{
    None = 0,
    /// <summary>Wanted and allowed, but a good is short.</summary>
    Materials,
    /// <summary>Everything is in hand; the building work itself is still to do.</summary>
    Labor,
    /// <summary>Wanted, allowed and paid for, but another structure holds the slot first.</summary>
    Ahead,
    /// <summary>Allowed, but the town sees no need for it now.</summary>
    NotNeeded,
    /// <summary>The project that unlocks it is not learned.</summary>
    Locked,
    /// <summary>Another structure, project or condition has to come first.</summary>
    Requires,
    /// <summary>The ground or the neighbours rule it out here.</summary>
    Site,
    /// <summary>The town is too small, or the wrong tier.</summary>
    Size,
    /// <summary>It stands already, or the limit is reached.</summary>
    Cap,
    /// <summary>Someone else holds the only one, or it is reserved for another town.</summary>
    Taken,
}

/// <summary>The specific reason, which the text layer turns into plain words. The argument and project id travel in <see cref="BuildGate"/>.</summary>
public enum BuildWhy : byte
{
    None = 0,
    NotLearned, NotYourTown, SkipNotOffered, NoSuchStructure, AlreadyFirstInLine, WonderNotRedirectable, OnTheWayToCity,
    AlreadyBuilt, AtLimit, FieldsFull,
    NeedsPopulation, NeedsTown, NeedsCity,
    NeedsKiln, NeedsWalls, NeedsHarbor, NeedsRoad, NeedsTemple, NeedsMarket, NeedsRoutes, NeedsProject, NeedsSoldiers, NeedsGraftedOrchard, NeedsFields,
    NoFreeGround, NoRiver, NoHillSite, ShrineSpacing, NoTerraceTile, NoRivalNear, NotCoast, NotCapitalSite, NoLandRoute, IsCapital, NoRiverOnRoad,
    OnePerCivilization, WonderHeldElsewhere, AcademyLimit, MarketsGoToLargest, NotLargestTown, NotMember,
    HousingEnough, PlannerOnlyOne, WaterNotLimiting, CraneNoLargeWork, FlatFieldsRemain, CloseToCapital,
    // Faith & Fief (appended).
    MillAlready, NeedsMill, NeedsForge, MonasteryLimit, NeedsCastle, MillCoverageMet, PowderNotNeeded, NeedsMasterMason,
    // Arsenal (appended): no saltpeter or sulfur source within its supply reach.
    NeedsOreSupply, ArsenalInProgressElsewhere, ArsenalPreferredElsewhere, ArsenalStoneSupply,
    // Discovery (appended): the atmospheric engine needs a coal supply and a use for its power.
    NeedsCoal, EngineNotNeeded, NeedsCoalCamp, CokeNotNeeded, NeedsPower, AlternativeBuilt, HospitalNotNeeded, NoScholarsHere,
    // Industry (appended): a mill or converter with no iron to work.
    MillNotNeeded,
    // Rail (appended): the line needs rails in store, a bridge over a river on it, and is not wanted near the capital.
    NeedsRails, NeedsBridge, RailNotNeeded,
    // Wire (appended): a cable station needs cable in store, a harbor and a colony to link; a telegraph is not wanted near the capital.
    NeedsCable, WireNotNeeded,
    // Sea (appended): a coaling station is wanted only at an overseas colony.
    StationNotNeeded,
    // The factory town (appended): no new factory starts in a bust year; a terrace block is wanted only in a crowded town.
    BustNoStart, HousingNotNeeded, GasNotNeeded,
    // Public health (appended): a sewer or a pump house is wanted where people are packed close.
    SanitationNotNeeded,
    // Mind and state (appended): a school or museum is wanted where its people are.
    InstituteNotNeeded,
    // War (appended): a battery or an ironclad needs a harbor and, for the ship, steel plate; neither is wanted in a small port.
    NeedsSteelPlate, PortNotNeeded,
    // Modern grid (appended).
    GridCapacityMet, GridLineNotNeeded, GridStationSite, GridNeedsConnection,
    // Modern oil (appended).
    NeedsModernFuel, NeedsOilEvidence, OilWellNotNeeded, NeedsOilWell, RefineryNotNeeded,
    // Modern research (appended).
    NeedsResearchLaboratory, NeedsResearchers, HighwayNotNeeded, AirfieldNotNeeded,
    SoftClaimNotNeeded,
    NeedsLaunchSite,
}

/// <summary>The first rule that stops a structure, with its number (people needed, tiles, routes) and the project that would lift it.</summary>
public readonly record struct BuildGate(BuildCause Cause, BuildWhy Why, int Arg = 0, string? Project = null)
{
    public static readonly BuildGate Pass = default;
    public bool Open => Cause == BuildCause.None;
}

/// <summary>A good a structure takes: its store slot (-1 for food), what the town holds and what it takes.</summary>
public readonly record struct BuildNeed(int Slot, Fix64 Have, Fix64 Need)
{
    public bool Short => Have < Need;
}

/// <summary>What stands between a town and a good it is short of.</summary>
public enum SupplyKind : byte
{
    /// <summary>The town already produces it; the shortage is a matter of time.</summary>
    Flowing = 0,
    /// <summary>A project has to be learned before anyone can make it (<see cref="GoodSupply.Project"/>).</summary>
    NeedsProject,
    /// <summary>There is none within the town's reach (the deposit, stand of timber or ore is not there or is used up).</summary>
    NoSource,
    /// <summary>Only a trade (compact) or a different town can bring it.</summary>
    NeedsOutside,
    /// <summary>Stone can be quarried in the Arsenal site's connected settlement network.</summary>
    Networked,
}

public readonly record struct GoodSupply(SupplyKind Kind, string? Project = null, int Reach = 0);

public sealed partial class LivingEconomyModel
{
    private static BuildGate Stop(BuildCause cause, BuildWhy why, int arg = 0, string? project = null) => new(cause, why, arg, project);

    /// <summary>The project whose completion unlocks the structure with this registry id ("" if none is listed).</summary>
    private string UnlockProjectOf(string structureId)
    {
        for (int i = 0; i < _content.Effects.Length; i++)
        {
            EconomyEffect effect = _content.Effects[i];
            if (effect.Kind == "build" && effect.Structure == structureId) return _content.Projects[effect.ProjectIndex].Id;
        }
        return "";
    }

    // ---- basic structures ---------------------------------------------------------------------------------

    /// <summary>
    /// The hard rules of a basic structure: learned, under its cap, big enough town, on suitable ground. The town's appetite (does it need the house now) is not
    /// part of this; <see cref="BasicRuleWanted"/> asks that. A gate that is open means the structure may be built here if the town (or the player) wants it.
    /// </summary>
    private BuildGate BasicGate(SettlementState s, Structure kind)
    {
        if (!CanBuild(s.Civilization, kind)) return Stop(BuildCause.Locked, BuildWhy.NotLearned, 0, UnlockProjectOf(StructureId(kind)));
        int pop = Population(s.Id);
        int built = s.Structures[(int)kind];
        BuildGate Built() => built > 0 ? Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt) : BuildGate.Pass;
        BuildGate Size(int people) => pop < people ? Stop(BuildCause.Size, BuildWhy.NeedsPopulation, people) : BuildGate.Pass;
        switch (kind)
        {
            case Structure.StoragePit: case Structure.DryingRack: case Structure.Granary: case Structure.Hearth: case Structure.Kiln:
            case Structure.Quern: case Structure.ThornBarrier: case Structure.Lookout: case Structure.HideTent: case Structure.Palisade:
                return Built();
            case Structure.Totem: return Built() is { Open: false } t ? t : Size(8);
            case Structure.SignalPost: return Built() is { Open: false } sp ? sp : Size(12);
            case Structure.Marker:
                return built >= MarkersPerSettlement ? Stop(BuildCause.Cap, BuildWhy.AtLimit, MarkersPerSettlement) : Size(10);
            case Structure.Shrine:
                if (Built() is { Open: false } sh) return sh;
                if (Size(20) is { Open: false } shs) return shs;
                return OwnShrineWithin(s, ShrineSpacing) ? Stop(BuildCause.Site, BuildWhy.ShrineSpacing, ShrineSpacing) : BuildGate.Pass;
            case Structure.PottersWorkshop:
                if (Built() is { Open: false } pw) return pw;
                if (s.Structures[(int)Structure.Kiln] == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsKiln);
                return Size(PottersMinPop);
            case Structure.Hillfort:
                if (Built() is { Open: false } hf) return hf;
                return HasHillfortSite(s) ? BuildGate.Pass : Stop(BuildCause.Site, BuildWhy.NoHillSite);
            case Structure.StoneWalls:
                return built >= (int)Tier(s.Id) + 1 ? Stop(BuildCause.Cap, BuildWhy.AtLimit, (int)Tier(s.Id) + 1) : BuildGate.Pass;
            case Structure.Weir:
                return CanPlaceWeir(s) ? BuildGate.Pass : Stop(BuildCause.Site, BuildWhy.NoRiver);
            case Structure.Pasture:
                return built >= PastureLimit(s) ? Stop(BuildCause.Cap, BuildWhy.AtLimit, PastureLimit(s)) : BuildGate.Pass;
            case Structure.Orchard:
                return CanPlaceOrchard(s) ? BuildGate.Pass : Stop(BuildCause.Site, BuildWhy.NoFreeGround);
            case Structure.Field:
                if (FieldLimit(s) <= s.FieldTiles.Count) return Stop(BuildCause.Cap, BuildWhy.FieldsFull, FieldLimit(s));
                return CanPlaceField(s) ? BuildGate.Pass : Stop(BuildCause.Site, BuildWhy.NoFreeGround);
            default: return BuildGate.Pass; // lean-to, pit house, wattle, mudbrick house, longhouse: as many as there is room and material for
        }
    }

    /// <summary>Whether any of the planner's rules for this structure calls for it now (the town's appetite, ignoring materials and whether it is learned).</summary>
    private bool BasicKindWanted(SettlementState s, Structure kind, ref BasicCtx ctx)
    {
        for (int r = 0; r < (int)BasicRule.Count; r++)
            if (BasicRuleKind(r) == kind && BasicRuleWanted(s, r, ref ctx)) return true;
        return false;
    }

    // ---- Iron works --------------------------------------------------------------------------------------

    /// <summary>
    /// The first rule that stops an Iron work here (not counting whether its project is learned), hard rules first. With <paramref name="includeAppetite"/> it also
    /// answers the planner's own question "does this town want one now"; <see cref="IronBuildWanted"/> is exactly "the gate is open with appetite included".
    /// </summary>
    private BuildGate IronGate(SettlementState s, IronStructure kind, bool includeAppetite)
    {
        int built = IronWorksCount(s, kind);
        bool town = s.Civic is { Tier: >= 1 };
        int pop = Population(s.Id);
        int civ = s.Civilization;
        BuildGate Built(int limit = 1) => built >= limit ? Stop(BuildCause.Cap, limit == 1 ? BuildWhy.AlreadyBuilt : BuildWhy.AtLimit, limit) : BuildGate.Pass;
        BuildGate Town() => town ? BuildGate.Pass : Stop(BuildCause.Size, BuildWhy.NeedsTown);
        BuildGate Size(int people) => pop < people ? Stop(BuildCause.Size, BuildWhy.NeedsPopulation, people) : BuildGate.Pass;
        bool WaterLimits() => WaterCapBase(s) <= Fix64.Min(FoodCap(s), Fix64.Min(HousingCap(s), GroupCap(s))) &&
                              Fix64.FromInt(pop) >= WaterCapBase(s) * Fix64.FromRatio(85, 100);
        BuildGate gate;
        switch (kind)
        {
            case IronStructure.Crane:
                if (!Built().Open) return Built();
                if (includeAppetite && !(IronGate(s, IronStructure.Aqueduct, true).Open || IronGate(s, IronStructure.Castle, true).Open))
                    return Stop(BuildCause.NotNeeded, BuildWhy.CraneNoLargeWork);
                return BuildGate.Pass;
            case IronStructure.WindlassWell:
                if (!Built(2).Open) return Built(2);
                if (!(gate = Town()).Open) return gate;
                if (includeAppetite && (!WaterLimits() || IronWorksCount(s, IronStructure.Aqueduct) != 0)) return Stop(BuildCause.NotNeeded, BuildWhy.WaterNotLimiting);
                return BuildGate.Pass;
            case IronStructure.Terrace:
                if (!(gate = Size(12)).Open) return gate;
                if (NextTerraceTile(s) < 0) return Stop(BuildCause.Site, BuildWhy.NoTerraceTile);
                if (includeAppetite && !NaturalFieldsFull(s)) return Stop(BuildCause.NotNeeded, BuildWhy.FlatFieldsRemain);
                return BuildGate.Pass;
            case IronStructure.Aqueduct:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (includeAppetite && !WaterLimits()) return Stop(BuildCause.NotNeeded, BuildWhy.WaterNotLimiting);
                return BuildGate.Pass;
            case IronStructure.Bathhouse:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                return Size(40);
            case IronStructure.Theatre:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                return Size(50);
            case IronStructure.Road:
            {
                if (!(gate = Built()).Open) return gate;
                if (!IsMember(s, civ)) return Stop(BuildCause.Taken, BuildWhy.NotMember);
                int capital = CapitalOf(civ);
                if (capital < 0 || capital == s.Id) return Stop(BuildCause.Site, BuildWhy.IsCapital);
                if (!LandConnected(_settlements[capital].SiteTile, s.SiteTile)) return Stop(BuildCause.Site, BuildWhy.NoLandRoute);
                if (includeAppetite && WalkingTiles(_settlements[capital].SiteTile, s.SiteTile) <= _civic.OverreachFree)
                    return Stop(BuildCause.NotNeeded, BuildWhy.CloseToCapital);
                return BuildGate.Pass;
            }
            case IronStructure.Bridge:
                if (!(gate = Built()).Open) return gate;
                if (IronWorksCount(s, IronStructure.Road) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsRoad);
                return RiversOnLink(s) > 0 ? BuildGate.Pass : Stop(BuildCause.Site, BuildWhy.NoRiverOnRoad);
            case IronStructure.Gatehouse:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                return HasStoneWalls(s) ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsWalls);
            case IronStructure.FrontierWall:
                if (!(gate = Built(2)).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                return NextFrontierFacing(s) >= 0 ? BuildGate.Pass : Stop(BuildCause.Site, BuildWhy.NoRivalNear, FrontierReach);
            case IronStructure.Harbor:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!IsPortSite(s.SiteTile)) return Stop(BuildCause.Site, BuildWhy.NotCoast);
                return Size(30);
            case IronStructure.Galley:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (IronWorksCount(s, IronStructure.Harbor) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsHarbor);
                if (!Done(civ, "WAR-07")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "WAR-07");
                return s.Metal is { } gm && gm.IronSoldiersSupplied >= GalleyCrew ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsSoldiers, GalleyCrew);
            case IronStructure.Academy:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(50)).Open) return gate;
                return CivWorksCount(civ, IronStructure.Academy) < MaxAcademies ? BuildGate.Pass : Stop(BuildCause.Taken, BuildWhy.AcademyLimit, MaxAcademies);
            case IronStructure.University:
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                return Town();
            case IronStructure.Monastery:
                // BEL-10's first implementation is bounded to three staffed monasteries per Fief civilization.
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(50)).Open) return gate;
                return CivWorksCount(civ, IronStructure.Monastery) < MaxMonasteries
                    ? BuildGate.Pass : Stop(BuildCause.Taken, BuildWhy.MonasteryLimit, MaxMonasteries);
            case IronStructure.Hospital:
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                return Size(50);
            case IronStructure.ConcentricCastle:
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (DiscoveryChain && IronWorksCount(s, IronStructure.BastionFort) > 0) return Stop(BuildCause.Taken, BuildWhy.AlternativeBuilt);
                if (!Done(civ, "DEF-09")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "DEF-09");
                if (IronWorksCount(s, IronStructure.Castle) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsCastle);
                return CastleGarrisoned(s.Id) ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsSoldiers, CastleGarrison);
            case IronStructure.PowderMill:
                // Retired: gunpowder is milled at the Arsenal (docs/MVP/37). The entry keeps its number so saved games and hashes stay valid.
                return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
            case IronStructure.PrintShop:
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                return Done(civ, "COM-10") ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "COM-10");
            case IronStructure.ClockTower:
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!Done(civ, "MEC-08")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "MEC-08");
                if (!(gate = Town()).Open) return gate;
                return Built();
            case IronStructure.GothicCathedral:
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "BLD-11")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "BLD-11");
                if (!Done(civ, "STN-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "STN-13");
                if (WonderOwnerCiv(kind) >= 0) return Stop(BuildCause.Taken, BuildWhy.WonderHeldElsewhere);
                if (!WonderWanted(s, kind)) return Stop(BuildCause.Taken, BuildWhy.NotLargestTown);
                return MasterMasonHeads(s.Id) > 0 ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsMasterMason);
            case IronStructure.RenaissancePalace:
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "BLD-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "BLD-13");
                if (!Done(civ, "STN-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "STN-13");
                if (WonderOwnerCiv(kind) >= 0) return Stop(BuildCause.Taken, BuildWhy.WonderHeldElsewhere);
                if (!WonderWanted(s, kind)) return Stop(BuildCause.Taken, BuildWhy.NotLargestTown);
                return MasterMasonHeads(s.Id) > 0 ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsMasterMason);
            case IronStructure.GreatExhibitionHall:
                // BLD-17 (docs/MVP/41 §5.5): a Wonder of plate glass and wrought iron; master labor (master masons, STN-13); one in the world, in the realm's largest Town.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "BLD-17")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "BLD-17");
                if (!Done(civ, "STN-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "STN-13");
                if (WonderOwnerCiv(kind) >= 0) return Stop(BuildCause.Taken, BuildWhy.WonderHeldElsewhere);
                if (!WonderWanted(s, kind)) return Stop(BuildCause.Taken, BuildWhy.NotLargestTown);
                return MasterMasonHeads(s.Id) > 0 ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsMasterMason);
            case IronStructure.CathedralSchool:
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                return Town();
            case IronStructure.Press:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "FOR-08")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "FOR-08");
                return s.OrchardPlots.Count > 0 ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsGraftedOrchard);
            case IronStructure.WaterMill:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!_nearRiver[s.SiteTile]) return Stop(BuildCause.Site, BuildWhy.NoRiver);
                return s.FieldTiles.Count >= MillFields ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsFields, MillFields);
            case IronStructure.Windmill:
                // Milling without a river (NRG-05): an additional source, including one beside a water mill, is wanted only while the existing mix misses the draft 60% grain-capacity screen. Built(2) caps windmills at two.
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built(2)).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (includeAppetite && IronWorksCount(s, IronStructure.WaterMill) + IronWorksCount(s, IronStructure.Windmill) > 0 &&
                    MillPower(s).GrainCoverage >= Fix64.FromRatio(60, 100))
                    return Stop(BuildCause.NotNeeded, BuildWhy.MillCoverageMet);
                return s.FieldTiles.Count >= MillFields ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsFields, MillFields);
            case IronStructure.Sawmill:
                // A water-powered sawmill (WOD-09) on a river, in a town big enough to saw planks for.
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!_nearRiver[s.SiteTile]) return Stop(BuildCause.Site, BuildWhy.NoRiver);
                return Size(60);
            case IronStructure.BlastFurnace:
                // A blast furnace (MET-12) works only in a smelting town with a forge and a mill to drive its bellows.
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!HasMill(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsMill);
                return s.Metal is { Forges: > 0, Smelters: > 0 } ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsForge);
            case IronStructure.Arsenal:
                // The player may choose any Town with a forge. Supply geography affects readiness, while the planner may prefer one site (docs/MVP/37).
                if (!FiefChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(_civic.TownMinPop)).Open) return gate;
                if (!Done(civ, "WAR-12")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "WAR-12");
                if (s.Metal is not { Forges: > 0 }) return Stop(BuildCause.Requires, BuildWhy.NeedsForge);
                if (s.Metal?.IronBuildKind != (int)IronStructure.Arsenal && !ArsenalConstructionStoneCanFinish(s))
                    return Stop(BuildCause.Materials, BuildWhy.ArsenalStoneSupply);
                if (CivWorksCount(civ, IronStructure.Arsenal) >= 1) return Stop(BuildCause.Taken, BuildWhy.OnePerCivilization);
                if (ArsenalInProgressElsewhere(civ, s.Id)) return Stop(BuildCause.Taken, BuildWhy.ArsenalInProgressElsewhere);
                if (includeAppetite && !ArsenalWantedFor(civ)) return Stop(BuildCause.NotNeeded, BuildWhy.PowderNotNeeded);
                if (includeAppetite && !IsPreferredArsenalSite(s)) return Stop(BuildCause.NotNeeded, BuildWhy.ArsenalPreferredElsewhere);
                return BuildGate.Pass;
            case IronStructure.WattEngine:
                // NRG-07 (docs/MVP/41 §5.1): an Industry-only engine; with the atmospheric engine at most two to a town in all; wanted like the first engine.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (EngineCount(s) >= MaxEnginesPerTown) return Stop(BuildCause.Cap, BuildWhy.AtLimit, MaxEnginesPerTown);
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "NRG-07")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "NRG-07");
                if (!(gate = Size(EngineMinPopulation)).Open) return gate;
                if (!CoalObtainable(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsCoal);
                if (includeAppetite && !EngineWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.EngineNotNeeded);
                return BuildGate.Pass;
            case IronStructure.CoalingStation:
            {
                // SEA-18 (docs/MVP/41 §5.2): a bunker at a harbor or an overseas colony, one to a town; a colony is where steamships have none of their own, so it is the one wanted.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!Done(civ, "SEA-18")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "SEA-18");
                if (IronWorksCount(s, IronStructure.Harbor) == 0 && !IsColony(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsHarbor);
                if (includeAppetite && !IsColony(s)) return Stop(BuildCause.NotNeeded, BuildWhy.StationNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.TerraceBlock:
            {
                // BLD-18 (docs/MVP/41 §5.3): one block of terraced housing to a Town or City; wanted when the town has filled its housing.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "BLD-18")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "BLD-18");
                if (includeAppetite && Population(s.Id) * 10 < HousingCap(s).FloorToInt() * 9) return Stop(BuildCause.NotNeeded, BuildWhy.HousingNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.Gasworks:
            {
                // FIR-13 (docs/MVP/41 §5.3): one gasworks to a town with coal to burn; wanted in a City or a town that already smokes with mills and factories.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "FIR-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "FIR-13");
                if (!CoalObtainable(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsCoal);
                if (includeAppetite && s.Civic is not { Tier: >= 2 } && FactoryCount(s) + PuddlingCount(s) + ConverterCount(s) == 0) return Stop(BuildCause.NotNeeded, BuildWhy.GasNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.SewerSystem:
            case IronStructure.Waterworks:
            {
                // MED-12 and MED-16 (docs/MVP/41 §5.4): one to a Town or City; a pump house also needs an engine with power to spare; both are wanted where people are packed close.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                bool sewer = kind == IronStructure.SewerSystem;
                string project = sewer ? "MED-12" : "MED-16";
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, project)) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, project);
                if (!sewer && (EngineCount(s) == 0 || SteamPowerHours(s) < WaterworksPower)) return Stop(BuildCause.Requires, BuildWhy.NeedsPower);
                if (includeAppetite && Population(s.Id) < SanitationAppetitePeople) return Stop(BuildCause.NotNeeded, BuildWhy.SanitationNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.Polytechnic:
            case IronStructure.Museum:
            {
                // LRN-15 and ART-11 (docs/MVP/41 §5.5): one to a Town (a museum to a City); wanted where there is a school's worth of people, and a polytechnic where engines or factories run.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                bool museum = kind == IronStructure.Museum;
                string project = museum ? "ART-11" : "LRN-15";
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, project)) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, project);
                if (museum && s.Civic is not { Tier: >= 2 }) return Stop(BuildCause.Size, BuildWhy.NeedsCity);
                if (includeAppetite && (museum ? Population(s.Id) < 200 : EngineCount(s) + FactoryCount(s) == 0)) return Stop(BuildCause.NotNeeded, BuildWhy.InstituteNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.CoastalBattery:
            case IronStructure.Ironclad:
            {
                // DEF-11 and SEA-17 (docs/MVP/41 §5.7): one to a harbor Town; the battery needs its four guns manned, the ship its crew of eight and steel plate in store.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                bool ship = kind == IronStructure.Ironclad;
                string project = ship ? "SEA-17" : "DEF-11";
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (IronWorksCount(s, IronStructure.Harbor) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsHarbor);
                if (!Done(civ, project)) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, project);
                int crew = ship ? IroncladCrew : BatteryCrew;
                if (s.Metal is not { } wm || wm.IronSoldiersSupplied < crew) return Stop(BuildCause.Requires, BuildWhy.NeedsSoldiers, crew);
                if (ship && Stock(s, SlotOf("G-STEEL")) < IroncladSteel) return Stop(BuildCause.Materials, BuildWhy.NeedsSteelPlate, IroncladSteel.FloorToInt());
                if (includeAppetite && Population(s.Id) < 120) return Stop(BuildCause.NotNeeded, BuildWhy.PortNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.TelegraphLine:
            {
                // COM-12 (docs/MVP/41 §5.2): poles from a town to its capital over land; one to a town, wanted where the walk beats the free Overreach distance.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!IsMember(s, civ)) return Stop(BuildCause.Taken, BuildWhy.NotMember);
                if (!Done(civ, "COM-12")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "COM-12");
                int capital = CapitalOf(civ);
                if (capital < 0 || capital == s.Id) return Stop(BuildCause.Site, BuildWhy.IsCapital);
                if (!LandConnected(_settlements[capital].SiteTile, s.SiteTile)) return Stop(BuildCause.Site, BuildWhy.NoLandRoute);
                if (includeAppetite && WalkingTiles(_settlements[capital].SiteTile, s.SiteTile) <= _civic.OverreachFree) return Stop(BuildCause.NotNeeded, BuildWhy.WireNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.CableStation:
            {
                // COM-19 (docs/MVP/41 §5.2): a station at the harbor of an overseas colony, paid in cable; one to a town.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!Done(civ, "COM-19")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "COM-19");
                if (IronWorksCount(s, IronStructure.Harbor) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsHarbor);
                if (!IsColony(s)) return Stop(BuildCause.Site, BuildWhy.WireNotNeeded);
                if (Stock(s, IndustrySlot(IndustryGood.Cable)) < Fix64.FromInt(CableLengths)) return Stop(BuildCause.Materials, BuildWhy.NeedsCable, CableLengths);
                return BuildGate.Pass;
            }
            case IronStructure.Railway:
            {
                // TRN-12 (docs/MVP/41 §5.2): a line from a town to its capital, paid in rails, one to a town.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!IsMember(s, civ)) return Stop(BuildCause.Taken, BuildWhy.NotMember);
                if (!Done(civ, "TRN-12")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "TRN-12");
                int capital = CapitalOf(civ);
                if (capital < 0 || capital == s.Id) return Stop(BuildCause.Site, BuildWhy.IsCapital);
                if (!LandConnected(_settlements[capital].SiteTile, s.SiteTile)) return Stop(BuildCause.Site, BuildWhy.NoLandRoute);
                if (RiversOnLink(s) > 0 && IronWorksCount(s, IronStructure.Bridge) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsBridge);
                int tiles = RailTiles(s);
                if (RealmRails(civ) < Fix64.FromInt(tiles)) return Stop(BuildCause.Materials, BuildWhy.NeedsRails, tiles);
                if (includeAppetite && !RailWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.RailNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.PowerStation:
            {
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built(MaxModernPowerStations)).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!Done(civ, "NRG-09")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "NRG-09");
                if (CapitalOf(civ) != s.Id) return Stop(BuildCause.Site, BuildWhy.GridStationSite);
                if (!ModernPowerFuelObtainable(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsModernFuel);
                if (includeAppetite && !ModernPowerStationWanted(civ)) return Stop(BuildCause.NotNeeded, BuildWhy.GridCapacityMet);
                return BuildGate.Pass;
            }
            case IronStructure.GridLine:
            {
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!IsMember(s, civ)) return Stop(BuildCause.Taken, BuildWhy.NotMember);
                if (!Done(civ, "NRG-09")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "NRG-09");
                int capital = CapitalOf(civ);
                if (capital < 0 || capital == s.Id) return Stop(BuildCause.Site, BuildWhy.IsCapital);
                if (!LandConnected(_settlements[capital].SiteTile, s.SiteTile)) return Stop(BuildCause.Site, BuildWhy.NoLandRoute);
                if (ModernGridRiversOnLink(s) > 0 && IronWorksCount(s, IronStructure.Bridge) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsBridge);
                if (includeAppetite && !ModernGridLineWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.GridLineNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.HydroelectricDam:
            {
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!Done(civ, "NRG-11")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "NRG-11");
                if (!_nearRiver[s.SiteTile]) return Stop(BuildCause.Site, BuildWhy.NoRiver);
                if (!ModernGridConnected(s) && ModernPowerSourceCount(civ) > 0)
                    return Stop(BuildCause.Requires, BuildWhy.GridNeedsConnection);
                if (includeAppetite && !ModernHydroDamWanted(civ)) return Stop(BuildCause.NotNeeded, BuildWhy.GridCapacityMet);
                return BuildGate.Pass;
            }
            case IronStructure.OilWell:
            {
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!Done(civ, "MIN-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "MIN-13");
                if (CivWorksCount(civ, kind) >= MaxModernOilWells ||
                    (includeAppetite && CivModernStructureSlotsInUse(civ, kind, s.Id) >= MaxModernOilWells))
                    return Stop(BuildCause.Cap, BuildWhy.AtLimit, MaxModernOilWells);
                if (!ModernOilDepositInReach(s)) return Stop(BuildCause.Site, BuildWhy.NeedsOilEvidence);
                if (includeAppetite && !ModernOilWellWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.OilWellNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.Refinery:
            {
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!Done(civ, "MIN-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "MIN-13");
                if (OilWellCount(s) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsOilWell);
                if (CivWorksCount(civ, kind) >= MaxModernRefineries ||
                    (includeAppetite && CivModernStructureSlotsInUse(civ, kind, s.Id) >= MaxModernRefineries))
                    return Stop(BuildCause.Cap, BuildWhy.AtLimit, MaxModernRefineries);
                if (includeAppetite && !ModernRefineryWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.RefineryNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.ResearchLaboratory:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (IronWorksCount(s, kind) >= 1) return Stop(BuildCause.Cap, BuildWhy.AtLimit, 1);
                return Done(civ, "LRN-12") ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "LRN-12");
            case IronStructure.ComputingCenter:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = ModernComputingCenterSiteGate(s)).Open) return gate;
                if (CivModernComputingCenterSlotsInUse(civ, s.Id) >= 1) return Stop(BuildCause.Taken, BuildWhy.OnePerCivilization);
                if (includeAppetite && ResearcherHeadsAt(s.Id) == 0) return Stop(BuildCause.NotNeeded, BuildWhy.NeedsResearchers);
                return BuildGate.Pass;
            case IronStructure.NuclearReactor:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!Done(civ, "NRG-12")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "NRG-12");
                if (CivWorksCount(civ, kind) >= MaxModernReactors) return Stop(BuildCause.Cap, BuildWhy.AtLimit, MaxModernReactors);
                if (CapitalOf(civ) != s.Id) return Stop(BuildCause.Site, BuildWhy.GridStationSite);
                if (includeAppetite && !ModernReactorWanted(civ)) return Stop(BuildCause.NotNeeded, BuildWhy.GridCapacityMet);
                return BuildGate.Pass;
            case IronStructure.EnrichmentWorks:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (CivWorksCount(civ, kind) >= MaxModernEnrichmentWorks ||
                    (includeAppetite && CivModernStructureSlotsInUse(civ, kind, s.Id) >= MaxModernEnrichmentWorks))
                    return Stop(BuildCause.Taken, BuildWhy.OnePerCivilization);
                if (s.Civic is not { Tier: >= 2 }) return Stop(BuildCause.Size, BuildWhy.NeedsCity);
                if (!Done(civ, "WAR-16")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "WAR-16");
                if (!Done(civ, "NRG-09")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "NRG-09");
                if (ModernPowerSourceCount(civ) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsPower);
                if (!ModernGridConnected(s)) return Stop(BuildCause.Requires, BuildWhy.GridNeedsConnection);
                return BuildGate.Pass;
            case IronStructure.RadarStation:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!Done(civ, "DEF-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "DEF-13");
                if (IronWorksCount(s, kind) > 0) return Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt);
                return BuildGate.Pass;
            case IronStructure.Highway:
            {
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!Done(civ, "TRN-14")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "TRN-14");
                if (IronWorksCount(s, kind) > 0) return Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt);
                int capital = CapitalOf(civ);
                if (capital < 0 || capital == s.Id) return Stop(BuildCause.Site, BuildWhy.IsCapital);
                if (!IsMember(s, civ)) return Stop(BuildCause.Taken, BuildWhy.NotMember);
                if (!LandConnected(_settlements[capital].SiteTile, s.SiteTile)) return Stop(BuildCause.Site, BuildWhy.NoLandRoute);
                if (RiversOnLink(s) > 0 && IronWorksCount(s, IronStructure.Bridge) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsBridge);
                if (includeAppetite && !ModernHighwayWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.HighwayNotNeeded);
                return BuildGate.Pass;
            }
            case IronStructure.Airfield:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!Done(civ, "TRN-15")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "TRN-15");
                if (IronWorksCount(s, kind) > 0) return Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt);
                if (includeAppetite && !ModernAirfieldWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.AirfieldNotNeeded);
                return BuildGate.Pass;
            case IronStructure.BroadcastStudio:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(80)).Open) return gate;
                if (!Done(civ, "ART-12")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "ART-12");
                if (includeAppetite && !ModernBroadcastStudioWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.SoftClaimNotNeeded);
                return BuildGate.Pass;
            case IronStructure.AquacultureFarm:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(40)).Open) return gate;
                if (!Done(civ, "HNT-14")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "HNT-14");
                if (!IsPortSite(s.SiteTile)) return Stop(BuildCause.Site, BuildWhy.NotCoast);
                if (IronWorksCount(s, IronStructure.Harbor) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsHarbor);
                return BuildGate.Pass;
            case IronStructure.ElectricArcFurnace:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "FIR-14")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "FIR-14");
                if (!Done(civ, "NRG-09")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "NRG-09");
                if (CivWorksCount(civ, IronStructure.ElectricArcFurnace) > 0) return Stop(BuildCause.Cap, BuildWhy.OnePerCivilization);
                if (!ModernGridConnected(s) || ModernPowerSourceCount(civ) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsPower);
                return BuildGate.Pass;
            case IronStructure.LaunchSite:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (s.Civic is not { Tier: >= 2 }) return Stop(BuildCause.Size, BuildWhy.NeedsCity);
                if (!Done(civ, "WAY-15")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "WAY-15");
                if (CivModernStructureSlotsInUse(civ, kind, s.Id) >= 1) return Stop(BuildCause.Taken, BuildWhy.OnePerCivilization);
                return BuildGate.Pass;
            case IronStructure.OrbitalLaunchWonder:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (s.Civic is not { Tier: >= 2 }) return Stop(BuildCause.Size, BuildWhy.NeedsCity);
                if (WonderOwnerCiv(kind) >= 0) return Stop(BuildCause.Taken, BuildWhy.WonderHeldElsewhere);
                if (IronWorksCount(s, IronStructure.LaunchSite) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsLaunchSite);
                return WonderWanted(s, kind) ? BuildGate.Pass : Stop(BuildCause.Taken, BuildWhy.NotLargestTown);
            case IronStructure.IntelligenceService:
                if (!ModernChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (s.Civic is not { Tier: >= 2 }) return Stop(BuildCause.Size, BuildWhy.NeedsCity);
                if (!Done(civ, "WAR-19")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "WAR-19");
                if (CivModernStructureSlotsInUse(civ, kind, s.Id) >= 1) return Stop(BuildCause.Taken, BuildWhy.OnePerCivilization);
                return BuildGate.Pass;
            case IronStructure.PuddlingMill:
                // MET-14 (docs/MVP/41 §5.1): an Industry-only mill in a Town with a forge, coal and a power source, wanted where iron is smelted or held.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "MET-14")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "MET-14");
                if (!(gate = Size(FactoryMinPopulation)).Open) return gate;
                if (s.Metal is not { Forges: > 0 }) return Stop(BuildCause.Requires, BuildWhy.NeedsForge);
                if (!CoalObtainable(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsCoal);
                if (MillPower(s).Available <= Fix64.Zero) return Stop(BuildCause.Requires, BuildWhy.NeedsPower);
                if (CivWorksCount(civ, IronStructure.PuddlingMill) >= MaxPuddlingMills) return Stop(BuildCause.Cap, BuildWhy.AtLimit, MaxPuddlingMills);
                if (includeAppetite && !PuddlingMillWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.MillNotNeeded);
                return BuildGate.Pass;
            case IronStructure.BessemerConverter:
                // MET-15 (docs/MVP/41 §5.1): beside a puddling mill, in an Industry match, at most two to a civilization.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "MET-15")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "MET-15");
                if (PuddlingCount(s) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsMill);
                if (!CoalObtainable(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsCoal);
                if (CivWorksCount(civ, IronStructure.BessemerConverter) >= MaxConverters) return Stop(BuildCause.Cap, BuildWhy.AtLimit, MaxConverters);
                if (includeAppetite && !ConverterWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.MillNotNeeded);
                return BuildGate.Pass;
            case IronStructure.SteamSawmill:
                // WOD-11 (docs/MVP/41 §5.1): an Industry-only sawmill driven by steam, so it needs no river; one to a town, wanted where no mill-driven sawmill stands.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "WOD-11")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "WOD-11");
                if (!(gate = Size(EngineMinPopulation)).Open) return gate;
                if (SteamPowerHours(s) <= Fix64.Zero) return Stop(BuildCause.Requires, BuildWhy.NeedsPower);
                if (includeAppetite && IronWorksCount(s, IronStructure.Sawmill) > 0) return Stop(BuildCause.NotNeeded, BuildWhy.MillNotNeeded);
                return BuildGate.Pass;
            case IronStructure.GeneratorHouse:
                // NRG-08 (docs/MVP/41 §5.1): a generator beside a fired engine; one to a town, three to a civilization; wanted wherever a running engine can spare the power.
                if (!IndustryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "NRG-08")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "NRG-08");
                if (EngineCount(s) == 0 || SteamPowerHours(s) < GeneratorPowerUnits) return Stop(BuildCause.Requires, BuildWhy.NeedsPower);
                if (!CoalObtainable(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsCoal);
                if (CivWorksCount(civ, IronStructure.GeneratorHouse) >= MaxGenerators) return Stop(BuildCause.Cap, BuildWhy.AtLimit, MaxGenerators);
                return BuildGate.Pass;
            case IronStructure.AtmosphericEngine:
                // NRG-06 (docs/MVP/38 §5.1): a Discovery-only engine, at most two to a town, wanted where coal can be had and the power or the pumping has a use.
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (IndustryChain && Done(civ, "NRG-07")) return Stop(BuildCause.NotNeeded, BuildWhy.EngineNotNeeded); // the Watt engine takes over (41 §5.1)
                if (!(gate = Built(MaxEnginesPerTown)).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "NRG-06")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "NRG-06");
                if (!(gate = Size(EngineMinPopulation)).Open) return gate;
                if (!CoalObtainable(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsCoal);
                if (includeAppetite && !EngineWanted(s)) return Stop(BuildCause.NotNeeded, BuildWhy.EngineNotNeeded);
                return BuildGate.Pass;
            case IronStructure.CokeOven:
                // FIR-12 (docs/MVP/38 §5.1): a Discovery-only oven, wanted where coke smelting runs on coal.
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "FIR-12")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "FIR-12");
                if (!CoalObtainable(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsCoal);
                if (includeAppetite && !CokeSmeltingActive(s)) return Stop(BuildCause.NotNeeded, BuildWhy.CokeNotNeeded);
                return BuildGate.Pass;
            case IronStructure.BastionFort:
                // DEF-10 (docs/MVP/38 §5.6): a star fort on a garrisoned castle. It may follow the concentric step (natural play always raises that first): it adds its wall, and the storm multiplier does not stack.
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "DEF-10")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "DEF-10");
                if (IronWorksCount(s, IronStructure.Castle) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsCastle);
                return CastleGarrisoned(s.Id) ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsSoldiers, CastleGarrison);
            case IronStructure.ExchangeHouse:
                // TRD-11 (docs/MVP/38 §5.2): one exchange house to a civilization, in a harbor town that can spare brokers.
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "TRD-11")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "TRD-11");
                if (IronWorksCount(s, IronStructure.Harbor) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsHarbor);
                if (!(gate = Size(ExchangeMinPopulation)).Open) return gate;
                return CivWorksCount(civ, IronStructure.ExchangeHouse) == 0 ? BuildGate.Pass : Stop(BuildCause.Taken, BuildWhy.OnePerCivilization);
            case IronStructure.BotanicalGarden:
                // FOR-09 (docs/MVP/38 §5.4): one garden to a town, wanted where a staffed hospital can use its medical bonus.
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "FOR-09")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "FOR-09");
                if (includeAppetite && !HospitalStaffed(s)) return Stop(BuildCause.NotNeeded, BuildWhy.HospitalNotNeeded);
                return BuildGate.Pass;
            case IronStructure.LearnedSociety:
                // LRN-09 (docs/MVP/38 §5.3): a town of scholars raises a society, at most MaxSocieties to a civilization.
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "LRN-09")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "LRN-09");
                if (CivWorksCount(civ, IronStructure.LearnedSociety) >= MaxSocieties) return Stop(BuildCause.Taken, BuildWhy.OnePerCivilization);
                if (includeAppetite && IronWorksCount(s, IronStructure.Academy) + IronWorksCount(s, IronStructure.University) == 0) return Stop(BuildCause.NotNeeded, BuildWhy.NoScholarsHere);
                return BuildGate.Pass;
            case IronStructure.Factory:
                // MEC-10 (docs/MVP/38 §5.7): a large town with a power source in its ledger raises one factory.
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "MEC-10")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "MEC-10");
                if (!(gate = Size(FactoryMinPopulation)).Open) return gate;
                if (BustYear(civ)) return Stop(BuildCause.NotNeeded, BuildWhy.BustNoStart); // TRD-12: no new factory starts in a bust
                return MillPower(s).Available > Fix64.Zero ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsPower);
            case IronStructure.Galleon:
                // SEA-13 (docs/MVP/38 §5.2): a harbor town with a crew of six fed soldiers lays down a galleon.
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (IronWorksCount(s, IronStructure.Harbor) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsHarbor);
                if (!Done(civ, "SEA-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "SEA-13");
                return s.Metal is { } gnm && gnm.IronSoldiersSupplied >= GalleonCrew ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsSoldiers, GalleonCrew);
            case IronStructure.NavigationCanal:
                // TRN-11: a canal from a coal camp three or more tiles away carries its coal home (docs/MVP/38 §5.1).
                if (!DiscoveryChain) return Stop(BuildCause.Requires, BuildWhy.NoSuchStructure);
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!Done(civ, "TRN-11")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "TRN-11");
                return FarthestCoalCamp(s) >= CanalMinDistance ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsCoalCamp, CanalMinDistance);
            case IronStructure.Colonnade:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                return s.Civic is { Temples: > 0 } ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsTemple);
            case IronStructure.GreatLibrary:
            case IronStructure.GreatDome:
            case IronStructure.GreatLighthouse:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (WonderOwnerCiv(kind) >= 0) return Stop(BuildCause.Taken, BuildWhy.WonderHeldElsewhere);
                if (kind == IronStructure.GreatLighthouse && IronWorksCount(s, IronStructure.Harbor) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsHarbor);
                return WonderWanted(s, kind) ? BuildGate.Pass : Stop(BuildCause.Taken, BuildWhy.NotLargestTown);
            case IronStructure.Castle:
                if (!(gate = Built()).Open) return gate;
                if (!(gate = Town()).Open) return gate;
                if (!(gate = Size(60)).Open) return gate;
                if (!HasStoneWalls(s)) return Stop(BuildCause.Requires, BuildWhy.NeedsWalls);
                return NearestForeignDistance(s) <= CastleReach ? BuildGate.Pass : Stop(BuildCause.Site, BuildWhy.NoRivalNear, CastleReach);
            default:
                return Built();
        }
    }

    /// <summary>Hard local prerequisites for a computing center, excluding the civilization-wide slot and researcher appetite.</summary>
    private BuildGate ModernComputingCenterSiteGate(SettlementState s)
    {
        int civ = s.Civilization;
        if (IronWorksCount(s, IronStructure.ComputingCenter) > 0) return Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt);
        if (s.Civic is not { Tier: >= 1 }) return Stop(BuildCause.Size, BuildWhy.NeedsTown);
        if (Population(s.Id) < 80) return Stop(BuildCause.Size, BuildWhy.NeedsPopulation, 80);
        if (!Done(civ, "MEC-13")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "MEC-13");
        if (!Done(civ, "INQ-18")) return Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "INQ-18");
        if (ResearchLaboratoryCount(s) == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsResearchLaboratory);
        return BuildGate.Pass;
    }

    /// <summary>Another town has reserved the civilization's single Arsenal while construction is underway.</summary>
    private bool ArsenalInProgressElsewhere(int civ, int settlement)
    {
        foreach (SettlementState other in _settlements)
            if (other.Id != settlement && other.Civilization == civ && other.Metal?.IronBuildKind == (int)IronStructure.Arsenal)
                return true;
        return false;
    }

    // ---- civic buildings ---------------------------------------------------------------------------------

    private static string CivicProject(CivicBuild b) => b switch
    {
        CivicBuild.Market => "TRD-04", CivicBuild.Temple => "BEL-06", CivicBuild.Palace => "GOV-05", CivicBuild.School => "LRN-04",
        CivicBuild.Bakery => "FOD-08", CivicBuild.Hall => "BLD-07", CivicBuild.Caravanserai => "TRD-05", CivicBuild.Ziggurat => "BLD-08", _ => "",
    };

    /// <summary>The structure id (registry) of a civic building.</summary>
    private static string CivicStructureId(CivicBuild b) => b switch
    {
        CivicBuild.Market => "market", CivicBuild.Temple => "temple", CivicBuild.Palace => "palace", CivicBuild.School => "school",
        CivicBuild.Bakery => "bakery", CivicBuild.Hall => "hall", CivicBuild.Caravanserai => "caravanserai", CivicBuild.Ziggurat => "ziggurat", _ => "",
    };

    /// <summary>The registry id of a civic building by its kind number ("" if none).</summary>
    public static string CivicStructureName(int kind) => CivicStructureId((CivicBuild)kind);

    /// <summary>The order the civic slot considers its candidates in (docs/MVP/23 §8).</summary>
    private static readonly CivicBuild[] CivicOrder =
    {
        CivicBuild.Market, CivicBuild.Palace, CivicBuild.Temple, CivicBuild.School, CivicBuild.Bakery, CivicBuild.Caravanserai, CivicBuild.Hall, CivicBuild.Ziggurat,
    };

    /// <summary>
    /// The first rule that stops a civic building here: its project, the tier, the one-per-town and one-per-civilization limits, and where the
    /// Market and Palace go. With <paramref name="includeAppetite"/> it also asks whether the Hall's housing is needed.
    /// </summary>
    private BuildGate CivicGate(SettlementState s, CivicState c, CivicBuild b, bool includeAppetite)
    {
        int civ = s.Civilization;
        string project = CivicProject(b);
        if (!Done(civ, project)) return Stop(BuildCause.Locked, BuildWhy.NotLearned, 0, project);
        bool townish = c.Tier >= (byte)SettlementTier.Town;
        BuildGate Town() => townish ? BuildGate.Pass : Stop(BuildCause.Size, BuildWhy.NeedsTown);
        BuildGate gate;
        switch (b)
        {
            case CivicBuild.Market:
                if (c.Markets > 0) return Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt);
                return AmongLargest(s, 1 + (MemberCount(civ) - 1) / Math.Max(1, _civic.MarketEvery)) ? BuildGate.Pass : Stop(BuildCause.Taken, BuildWhy.MarketsGoToLargest);
            case CivicBuild.Palace:
                if (CivHasPalace(civ)) return Stop(BuildCause.Taken, BuildWhy.OnePerCivilization);
                return PalaceSite(civ) == s.Id ? BuildGate.Pass : Stop(BuildCause.Site, BuildWhy.NotCapitalSite);
            case CivicBuild.Temple:
                if (!(gate = Town()).Open) return gate;
                return c.Temples == 0 ? BuildGate.Pass : Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt);
            case CivicBuild.School:
                if (!(gate = Town()).Open) return gate;
                return c.Schools == 0 ? BuildGate.Pass : Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt);
            case CivicBuild.Bakery:
                if (!(gate = Town()).Open) return gate;
                if (c.Bakeries != 0) return Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt);
                return HasProject(civ, "AGR-02") ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsProject, 0, "AGR-02");
            case CivicBuild.Caravanserai:
                if (!(gate = Town()).Open) return gate;
                if (c.Caravanserais != 0) return Stop(BuildCause.Cap, BuildWhy.AlreadyBuilt);
                return (TradeRoutes?.RoutesAt(s.Id) ?? 0) >= _civic.MarketTownRoutes ? BuildGate.Pass : Stop(BuildCause.Requires, BuildWhy.NeedsRoutes, _civic.MarketTownRoutes);
            case CivicBuild.Hall:
                if (c.Markets == 0) return Stop(BuildCause.Requires, BuildWhy.NeedsMarket);
                if (includeAppetite && HousingCap(s) >= HousingTarget(s)) return Stop(BuildCause.NotNeeded, BuildWhy.HousingEnough);
                return BuildGate.Pass;
            case CivicBuild.Ziggurat:
                if (c.Tier != (byte)SettlementTier.City) return Stop(BuildCause.Size, BuildWhy.NeedsCity);
                return CivHasZiggurat(civ) ? Stop(BuildCause.Taken, BuildWhy.OnePerCivilization) : BuildGate.Pass;
            default: return Stop(BuildCause.Locked, BuildWhy.NoSuchStructure);
        }
    }

    // ---- where a missing good comes from -----------------------------------------------------------------

    /// <summary>
    /// Whether the town can produce a good at all, from the same checks the gatherers make: the project that opens the work, and the deposit, forest or ore within reach.
    /// Read-only. The slot is a store slot (<see cref="StoreSlotId"/>), -1 for food.
    /// </summary>
    private GoodSupply SupplyOf(SettlementState s, int slot)
    {
        int civ = s.Civilization;
        if (slot < 0) return new GoodSupply(SupplyKind.Flowing);
        if (slot >= (int)Good.Count)
        {
            switch ((MetalGood)(slot - (int)Good.Count))
            {
                case MetalGood.Block:
                    if (!Done(civ, "MIN-03")) return new GoodSupply(SupplyKind.NeedsProject, "MIN-03");
                    if (ArsenalStoneNetworkApplies(s))
                        return ArsenalConstructionStoneCanFinish(s) ? new GoodSupply(SupplyKind.Networked) : new GoodSupply(SupplyKind.NoSource, null, 0);
                    return ReachStone(s) > Fix64.Zero ? new GoodSupply(SupplyKind.Flowing) : new GoodSupply(SupplyKind.NoSource, null, 8);
                case MetalGood.Ashlar:
                    if (!Done(civ, "MIN-03")) return new GoodSupply(SupplyKind.NeedsProject, "MIN-03");
                    if (!Done(civ, "STN-11")) return new GoodSupply(SupplyKind.NeedsProject, "STN-11");
                    if (ArsenalStoneNetworkApplies(s))
                        return ArsenalConstructionStoneCanFinish(s) ? new GoodSupply(SupplyKind.Networked) : new GoodSupply(SupplyKind.NoSource, null, 0);
                    return ReachStone(s) > Fix64.Zero || (s.Metal?.Goods[(int)MetalGood.Block] ?? Fix64.Zero) > Fix64.Zero
                        ? new GoodSupply(SupplyKind.Flowing) : new GoodSupply(SupplyKind.NoSource, null, 8);
                case MetalGood.Iron:
                    if (!Done(civ, "MET-09")) return new GoodSupply(SupplyKind.NeedsProject, "MET-09");
                    if (s.Metal is { } m && ((m.Access & (SourceIron | AccessIron)) != 0 || CanDig(s, MetalGood.IronOre))) return new GoodSupply(SupplyKind.Flowing);
                    return new GoodSupply(SupplyKind.NeedsOutside);
                case MetalGood.Wheel:
                    return new GoodSupply(SupplyKind.Flowing);
                default:
                    return new GoodSupply(SupplyKind.Flowing);
            }
        }
        switch ((Good)slot)
        {
            case Good.Wood:
            {
                Fix64 standing = Fix64.Zero;
                foreach (int tile in RangeTiles(s.SiteTile)) standing += _woodStock[tile];
                return standing > Fix64.Zero ? new GoodSupply(SupplyKind.Flowing) : new GoodSupply(SupplyKind.NoSource, null, 3);
            }
            case Good.Stone:
                return HasResourceInRange(s, _stoneStock) ? new GoodSupply(SupplyKind.Flowing) : new GoodSupply(SupplyKind.NoSource, null, 3);
            case Good.Clay:
                if (!HasProject(civ, "CER-01") && !HasProject(civ, "BLD-05")) return new GoodSupply(SupplyKind.NeedsProject, "CER-01");
                if (HasResourceInRange(s, _clayStock) || CivInBronze(civ)) return new GoodSupply(SupplyKind.Flowing);
                // No deposit in reach; from KEY-3 clay is dug from the ground anywhere, so that project is the way round it.
                return new GoodSupply(SupplyKind.NoSource, "KEY-3", 3);
            case Good.Mudbrick:
                if (!HasProject(civ, "BLD-05")) return new GoodSupply(SupplyKind.NeedsProject, "BLD-05");
                return SupplyOf(s, (int)Good.Clay);
            case Good.Sapling:
                return HasProject(civ, "FOR-07") ? new GoodSupply(SupplyKind.Flowing) : new GoodSupply(SupplyKind.NeedsProject, "FOR-07");
            default:
                return new GoodSupply(SupplyKind.Flowing);
        }
    }

    private Fix64 ReachStone(SettlementState s)
    {
        Fix64 total = Fix64.Zero;
        foreach (int tile in ReachTiles(s.SiteTile, 8))
            if (_stoneStock[tile] > Fix64.Zero && !IsRivalTile(s.Civilization, tile)) total += _stoneStock[tile];
        return total;
    }

    private bool ArsenalStoneNetworkApplies(SettlementState s)
        => FiefChain && (s.Metal?.IronBuildKind == (int)IronStructure.Arsenal || ArsenalRecommendedSiteFor(s.Civilization) == s.Id);
}
