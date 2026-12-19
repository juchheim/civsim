using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Sim.Politics;

public enum PoliticsEventKind : byte
{
    /// <summary>A figure saw the other civilization. Other = civ.</summary>
    Aware,
    /// <summary>First contact. Other = civ, A = this side's <see cref="Stance"/>, B = the other side's.</summary>
    Contact,
    /// <summary>First blood between meeting parties. A = this side's casualties, B = the other's.</summary>
    Skirmish,
    /// <summary>A gift party arrived. Other = recipient, A = value.</summary>
    Gift,
    /// <summary>A barter trip completed. Other = partner, A = value given.</summary>
    Barter,
    /// <summary>A raid set out. Other = target, A = party size, B = target settlement.</summary>
    RaidLaunched,
    /// <summary>A raid ended. Other = target, A = 1 if it succeeded, B = loot value (the raider's event reports the delivered share; the target's event, A = 2 or 3, reports the full loss).</summary>
    RaidResolved,
    WarDeclared,
    PeaceMade,
    /// <summary>An assault on a settlement was fought. Other = defender, A = 1 if the attackers won, B = settlement.</summary>
    AssaultResolved,
    Occupied,
    OccupationBroken,
    /// <summary>A settlement changed hands. Other = former owner, A = settlement, B = people who stayed.</summary>
    Captured,
    FreeFolkFounded,
    AllianceFormed,
    BeaconPlaced,
    /// <summary>A player order was refused. Other = target, A = command kind, B = refusal reason.</summary>
    OrderRefused,
    /// <summary>A voyage turned back (docs/MVP/21 §3). Other = target civilization or -1, A = open-sea tiles on the route, B = what sailed: 0 gift, 1 barter, 2 raid, 3 assault, 4 settlers.</summary>
    VoyageLost,
    /// <summary>A settlement seceded and became Free Folk (docs/MVP/22 §8.3). Other = -1, A = settlement, B = its people.</summary>
    Seceded,

    // ---- Bronze: Decrees and trade (docs/MVP/22 §4, §6; WP8a). Append only. ----
    /// <summary>A Decree was carried out. Other = civilization concerned or -1, A = <see cref="DecreeKind"/>, B = subject (Found: new settlement; Expedition and Mine: tile; Levy: target settlement; Corvée: settlement; Compact: compact id or -1 for a pact or treaty).</summary>
    DecreeResolved,
    /// <summary>A Decree was refused (nothing spent). Other = civilization concerned or -1, A = <see cref="DecreeKind"/>, B = <see cref="OrderRefusalReason"/>.</summary>
    DecreeRefused,
    /// <summary>An expedition came home (or reported, with WAY-04). Other = -1, A = tiles revealed, B = target tile.</summary>
    ExpeditionReturned,
    /// <summary>A compact began. Other = partner civilization or -1 (a Free Folk village), A = compact id, B = <see cref="TradeGood"/> (+100 when this side sells).</summary>
    CompactSigned,
    /// <summary>A compact ended. Other = partner or -1, A = compact id, B = <see cref="CompactEndReason"/>.</summary>
    CompactEnded,
    /// <summary>An embargo was set or lifted. Other = the civilization embargoed (or embargoing, on its record), A = <see cref="TradeGood"/>, B = 1 on, 0 off.</summary>
    EmbargoSet,
    /// <summary>A caravan was raided. Other = the raider (on the traders' records) or the seller (on the raider's), A = compact id, B = loot in the good's unit, permille.</summary>
    CaravanRaided,
    /// <summary>Tin Folk appeared (docs/MVP/22 §6.4). Other = -1, A = settlement, B = the placer tile. One record per civilization.</summary>
    TinFolkAppeared,
    /// <summary>A non-aggression pact or border treaty was signed. Other = partner, A = <see cref="CompactVariant"/>, B = seasons it runs.</summary>
    PactSigned,
    /// <summary>A pact was broken by war. Other = partner, A = <see cref="CompactVariant"/>, B = 1 on the breaker's record.</summary>
    PactBroken,
    /// <summary>A Free Folk village accepted an Invite and joined. Other = -1, A = settlement, B = people.</summary>
    VillageJoined,
    // Siege investment outcomes (docs/MVP/22 §7.4). Append only.
    InvestmentBegan,
    InvestmentRelieved,
    InvestmentCapitulated,
    InvestmentSally,
    /// <summary>Some besiegers deserted with no carried food. Other = target civilization, A = settlement, B = remaining members.</summary>
    InvestmentDeserted,
    /// <summary>An assault expedition launched. Other = target civilization, A = party size, B = target settlement.</summary>
    AssaultLaunched,
    /// <summary>Telemetry baseline for an investment. Other = target civilization, A = settlement, B = initial members.</summary>
    InvestmentTelemetryStarted,
    /// <summary>A raid on a mining camp set out. Other = target civilization, A = party size, B = target tile.</summary>
    MiningCampRaidLaunched,
    /// <summary>A galley took station off a harbor. Other = the harbor's civilization, A = harbor settlement, B = the blockader's origin settlement.</summary>
    BlockadeBegan,
    /// <summary>A blockade ended. Other = the other civilization, A = harbor settlement, B = 0 lifted (peace, harbor, galley or crew gone), 1 beaten by a relief galley, 2 wrecked.</summary>
    BlockadeEnded,
    /// <summary>Tributary terms were agreed. Other = the other civilization, A = 0 on the overlord's record and 1 on the subject's.</summary>
    TributeAgreed,
    /// <summary>Tributary terms ended. Other = the other civilization, A = 0 overlord and 1 subject, B = 0 war again, 1 the term ran out, 2 the subject outgrew its terms.</summary>
    TributeEnded,
    /// <summary>A league or pact was formed or joined. Other = the partner, A = members now, B = 2 for a collective-security pact, otherwise 0.</summary>
    LeagueJoined,
    /// <summary>A member left a league or pact. Other = -1 for the leaver or its civ id for remaining members, A = members before, B = 2 for a pact.</summary>
    LeagueEnded,
    /// <summary>A BEL-11 pilgrimage completed over connected roads. Other = destination settlement, A = origin settlement, B = food spent.</summary>
    PilgrimageCompleted,
    /// <summary>A Fief settlement suffered a crime or dispute incident. Other = -1, A = settlement.</summary>
    FiefLawIncident,

    // ---- Industry (docs/MVP/41 §9; M14 WP-E7-12). Append only. ----
    /// <summary>The mill hands of a town walked out. Other = -1, A = settlement, B = its run of strikes.</summary>
    IndustryStrike,
    /// <summary>Firedamp killed miners at a town's coal camp. Other = -1, A = settlement, B = miners killed.</summary>
    IndustryFiredamp,
    /// <summary>A bust year began for the civilization (TRD-12). Other = -1, A = the year.</summary>
    IndustryBust,
    /// <summary>A public motion was placed on the Modern assembly agenda. Other = target, A = proposer, B packs meeting season, motion kind and TradeGood.</summary>
    AssemblyMotionProposed,
    /// <summary>A public ballot. Other = target, A = voter, B packs TradeGood, weight, yes/no and motion kind.</summary>
    AssemblyVoteCast,
    /// <summary>A public result. Other = target, A packs TradeGood and motion kind, B packs weighted yes/no totals and a Charter block flag.</summary>
    AssemblyVoteResolved,
    /// <summary>A nuclear weapon was launched. Civ is the audience; Other is the opposing civ for a participant, or the launcher for a witness. A = target settlement, B = delivery, Tile = target, Fight = 1 for a third-party witness.</summary>
    NuclearStrikeLaunched,
    /// <summary>A nuclear strike was intercepted by the target's radar. Other = opposing civ, A = settlement, B = delivery, Tile = target.</summary>
    NuclearStrikeIntercepted,
    /// <summary>A nuclear strike resolved. Other = opposing civ, A = settlement, B = people killed, Tile = target.</summary>
    NuclearStrikeResolved,
    /// <summary>A public nuclear first-use penalty was applied. Other = aggressor, A = first-use strike count, B = Legacy penalty percent.</summary>
    NuclearFirstUse,
    /// <summary>A DIP-13 arms-control treaty began. Other = partner, A = 3-warhead cap.</summary>
    ArmsControlTreatySigned,
    /// <summary>A party built over the treaty's warhead cap. Other = former partner, A = warhead count.</summary>
    ArmsControlTreatyBroken,
    /// <summary>A seeded enrichment accident caused fallout without a detonation. Other = affected civilization, Tile = works tile.</summary>
    NuclearAccident,
    /// <summary>A conventional air raid hit a settlement. Other = opposing civilization, A = settlement, B = people killed, Tile = target.</summary>
    AirRaidResolved,
    /// <summary>A former overseas colony became a TER-14 autonomous ally. Other = -1, A = settlement, B = population.</summary>
    AutonomousColonyAllyFormed,
}

/// <summary>Diagnostic-only mining-camp claim-radius alternatives for frontier projection.</summary>
public enum MiningCampClaimRadiusProjection : byte
{
    Current,
    OneTileSmaller,
    RadiusZero,
    Omitted,
}

/// <summary>Stable reason codes for a rejected player order.</summary>
public enum OrderRefusalReason : byte
{
    InvalidTarget = 1, RequirementsNotMet = 2, InvalidState = 3,
    // Decrees (docs/MVP/22 §4.5); append only.
    NoMandate = 4, NoDonor = 5, NoSite = 6, OutOfReach = 7, Rejected = 8,
    /// <summary>A metal, salt or coal deposit lies in the village's core (docs/MVP/31 §3.3); the text names it only if the player knows it.</summary>
    CoreDeposit = 9,
}

/// <summary>
/// Something that happened between civilizations, for the Chronicle (docs/MVP/13 §10). <paramref name="Tile"/>,
/// <paramref name="Fight"/>, and <paramref name="OriginTile"/> are presentation-only locations/data.
/// </summary>
public readonly record struct PoliticsEvent(long Tick, byte Civ, PoliticsEventKind Kind, int Other, int A, int B,
    int Tile = -1, int Fight = 0, int OriginTile = -1)
{
    /// <summary>Head counts of a fight in one int: attackers, defenders, attackers down, defenders down (a byte each; the last capped at 127).</summary>
    public static int PackFight(int attackers, int defenders, int attackersDown, int defendersDown)
        => Math.Min(attackers, 255) | Math.Min(defenders, 255) << 8 | Math.Min(attackersDown, 255) << 16 | Math.Min(defendersDown, 127) << 24;
}

/// <summary>Private harness diagnostics captured at the tick of a first-use nuclear launch.</summary>
internal readonly record struct NuclearFirstUseSnapshot(int Attacker, int Target, long Tick,
    int TargetSettlement, byte TargetDef14, long TargetWarheadsRaw,
    byte TargetBomberResponseReady, byte TargetRocketResponseReady);

/// <summary>What a party on the road is doing. Explore is the Expedition Decree, Caravan a compact delivery (docs/MVP/22 §4.3, §6.3). Append only.</summary>
public enum ExpeditionKind : byte { Gift, Barter, Raid, Assault, Explore, Caravan }

/// <summary>A party on the road: it arrives at <see cref="ArriveSeason"/>.</summary>
public sealed class Expedition
{
    public ExpeditionKind Kind;
    public int Civ;
    public int TargetCiv;
    public int FromSettlement;
    public int ToSettlement;
    public int ArriveSeason;
    /// <summary>Barter: 0 outbound, 1 returning with the partner's goods.</summary>
    public int Leg;
    public Fix64 Value;
    public readonly List<long> Members = new();
    public readonly List<Fix64> Strengths = new();

    // Bronze fields (WP8a): default for the M5 kinds, so their hash and replay are unchanged.
    /// <summary>A stable id for caravans and explorers (-1 for the M5 kinds), what a raid on a caravan targets.</summary>
    public int Id = -1;
    /// <summary>An explorer's target tile, or the caravan a raid hunts (its id), else -1.</summary>
    public int TargetTile = -1;
    /// <summary>A raid on a caravan: the caravan's id (-1 for a raid on a settlement).</summary>
    public int TargetParty = -1;
    /// <summary>A raid on a mining camp: the camp's stable id, else -1.</summary>
    public int TargetCampId = -1;
    /// <summary>Goods carried: a caravan's or a goods-barter load (<see cref="TradeGood"/>), with <see cref="Cargo"/> in the good's unit.</summary>
    public TradeGood Good;
    public Fix64 Cargo;
    /// <summary>Fief-only seller book value per cargo unit, frozen when a caravan is loaded.</summary>
    public Fix64 SellerBookValue;
    /// <summary>Fief-only disease cargo: the caravan departed while its seller settlement had Plague.</summary>
    public bool CarriesPlague;
    /// <summary>The compact a caravan serves, else -1.</summary>
    public int CompactId = -1;
    /// <summary>A Free Folk village that sent the caravan (its seller), else -1; the buyer's village is <see cref="ToSettlement"/>.</summary>
    public int FolkSeller = -1;
    /// <summary>Additional warriors travelling with this caravan as escorts; the first two members are its carriers.</summary>
    public int EscortCount;
    /// <summary>Tiles an explorer has seen and will report on its return (sorted).</summary>
    public readonly List<int> Revealed = new();
    /// <summary>The target warned about this ordinary settlement raid, else -1.</summary>
    public int WarnedTargetCiv = -1;
    /// <summary>The settlement warned about for this ordinary raid, else -1.</summary>
    public int WarnedTargetSettlement = -1;
    /// <summary>The season the warning was visible, else -1.</summary>
    public int WarningSeason = -1;

    internal bool HasBronzeFields => Id >= 0 || TargetTile >= 0 || TargetParty >= 0 || TargetCampId >= 0 || Good != TradeGood.None || Cargo != Fix64.Zero ||
                                     CompactId >= 0 || FolkSeller >= 0 || EscortCount > 0 || Revealed.Count > 0 ||
                                     WarnedTargetCiv >= 0 || WarnedTargetSettlement >= 0 || WarningSeason >= 0;
}

/// <summary>Attackers holding a taken settlement tile until it is theirs (docs/MVP/13 §8.2).</summary>
public sealed class Occupation
{
    public int Civ;
    public int Settlement;
    public int SinceSeason;
    public int RequiredSeasons;
    public readonly List<long> Members = new();
    public readonly List<Fix64> Strengths = new();
}

/// <summary>
/// Territory, contact and conflict (M5; docs/MVP/05 §11 to §12, 07b, 13). Each tick it advances scout routes and direct
/// sighting contacts. Once a season it recomputes claims and ownership, notices rivals, moves parties on the road, and
/// lets each civilization's Civ Mind (a plain rule set until M6) choose gifts, barter, raids and wars. The same rules
/// run for every civilization; the player steers with Posture and Beacons.
/// </summary>
public sealed partial class PoliticsSystem : IFissionSiteAdvisor, IFreeFolkRegistry, ITileOwnership, IFreeFolkStatus, IIronTradeSource
{
    /// <summary>The shared civilization directions, null for standalone politics fixtures that use Balanced defaults.</summary>
    internal CivilizationGuidance? Guidance { get; set; }
    /// <summary>Optional output-only callback for resolved Found donor/child IDs; never consulted by simulation rules.</summary>
    internal Action<int, int, int>? FoundResolvedObserverForDiagnostics { get; set; }
    /// <summary>Optional output-only observer for combat casualties; never consulted by simulation rules.</summary>
    internal Action<FigureView, string, bool, int>? CombatCasualtyObserverForDiagnostics { get; set; }
    private static readonly ulong ContactStream = Hash64.OfString("politics.contact");
    private static readonly ulong SkirmishStream = Hash64.OfString("politics.skirmish");
    private static readonly ulong RaidStream = Hash64.OfString("politics.raid");
    private static readonly ulong ForecastStream = Hash64.OfString("politics.forecast");
    private static readonly ulong AssaultStream = Hash64.OfString("politics.assault");
    private static readonly ulong CaptureStream = Hash64.OfString("politics.capture");
    internal const uint ModernCharterSnapshotMagic = 0x52544843; // "CHTR"
    private const int ModernCharterSnapshotVersion = 12;
    private static readonly Fix64 ModernTankFigureStrength = Fix64.FromInt(9);

    /// <summary>Tiles a party covers in a season on foot.</summary>
    public const int TilesPerSeason = 10;
    /// <summary>Radius around a campaign's chosen origin from which settlements may contribute fighters.</summary>
    public const int CampaignGatherRange = 12;
    /// <summary>Fighters each settlement must keep home when contributing to a campaign.</summary>
    public const int CampaignHomeReserve = 4;
    /// <summary>Minimum field army size for a probability-gated campaign launch.</summary>
    public const int CampaignMinimumAttackers = 6;

    private readonly LivingEconomyModel _economy;
    private readonly ResearchSystem _research;
    private readonly ResearchCatalog _catalog;
    private readonly GeneratedWorld _generated;
    private readonly int _width, _height, _civs;
    private readonly ulong _seed;
    private readonly bool _gentleStart;
    private readonly bool[] _passable;
    private readonly WorldTile[] _tileArray;
    private readonly EconomyArchetype[] _archetypes;
    private readonly int[] _eraReach, _eraRadius;
    private readonly Fix64[] _eraClaimMult;
    private readonly Fix64[] _raidMargin;
    private readonly Territory _territory;
    private readonly Diplomacy _dip;
    private readonly byte[] _posture;
    private readonly int[] _modernNuclearRetaliatedSeason;
    private readonly bool[] _modernNuclearRetaliationOrder;
    private readonly bool[] _modernNuclearHasStruck;
    private readonly ushort[] _modernNuclearFirstUseStrikes;
    private readonly bool[] _modernNuclearPendingEmbargo;
    private readonly int[] _modernArmsControlPartner;
    private readonly Fix64?[] _warlordE3ExpandFissionThresholdOverride;
    private readonly bool[] _externalMind;
    private readonly bool[] _maxCampaignOriginForDiagnostics;
    private readonly List<int>[] _beacons;
    private readonly List<(int Tile, int Settlement, int Civ)> _camps = new();
    private readonly List<bool> _campsPlaced = new();
    private readonly List<bool> _free = new();
    private readonly List<Fix64> _cohesionDebt = new();
    private readonly List<Expedition> _expeditions = new();
    private readonly List<Occupation> _occupations = new();
    private readonly List<PoliticsEvent> _events = new();
    private readonly List<NuclearFirstUseSnapshot> _nuclearFirstUseSnapshots = new();
    private readonly int[] _failedCampaigns;
    private readonly int[] _warSince;
    // The initiating civilization for each pairwise war. A Modern defensive-entry exemption
    // must distinguish a pact member joining an outside attack from joining a partner's war.
    private readonly int[] _warInitiator;
    private readonly byte[] _worldCharters;
    private readonly int _gov17;
    private readonly P _p;
    private int _season;
    private long _tick;

    // Per-season caches of the economy's settlements.
    private int[] _sCiv = Array.Empty<int>(), _sTile = Array.Empty<int>(), _sPop = Array.Empty<int>();
    private int _sCount;

    public int RaidCount { get; private set; }
    public int RaidsSucceeded { get; private set; }
    public int Gifts { get; private set; }
    public int BarterTrips { get; private set; }
    public int CaptureCount { get; private set; }
    public int Skirmishes { get; private set; }
    public int Wars { get; private set; }

    /// <summary>The projects politics reads, resolved to dense indices once.</summary>
    private readonly struct P
    {
        public readonly int Way01, Way02, Way03, Trn02, Ter02, Trd01, Trd02, Dip01, Dip03, Com01, Com02, Com04,
            Def01, Def02, Def03, Hus01, War01, War02, War03, War04, War05, War06, War12, Def04, Def05,
            Hnt02, Hnt03, Hnt05, Hnt06, Gov02, Gov03, Art05, Bel01, Sea04, Fod07, Def06, Def07, Def08, Def09, War09, War11, Trd06, Trd07, Way06, Hus09, Sea07, Sea09, Dip06, Dip07, Dip12, Dip13, Dip16, Gov08, Gov09, Def10, War13, Gov12,
            Def12, War15, Ter14, Bel14;

        public P(ResearchCatalog c)
        {
            Way01 = c.IndexOf("WAY-01"); Way02 = c.IndexOf("WAY-02"); Way03 = c.IndexOf("WAY-03"); Trn02 = c.IndexOf("TRN-02");
            Ter02 = c.IndexOf("TER-02"); Trd01 = c.IndexOf("TRD-01"); Trd02 = c.IndexOf("TRD-02"); Dip01 = c.IndexOf("DIP-01");
            Dip03 = c.IndexOf("DIP-03"); Com01 = c.IndexOf("COM-01"); Com02 = c.IndexOf("COM-02"); Com04 = c.IndexOf("COM-04");
            Def01 = c.IndexOf("DEF-01"); Def02 = c.IndexOf("DEF-02"); Def03 = c.IndexOf("DEF-03"); Hus01 = c.IndexOf("HUS-01");
            War01 = c.IndexOf("WAR-01"); War02 = c.IndexOf("WAR-02"); War03 = c.IndexOf("WAR-03"); War04 = c.IndexOf("WAR-04");
            War12 = c.IndexOf("WAR-12");
            War05 = c.IndexOf("WAR-05"); War06 = c.IndexOf("WAR-06"); Def04 = c.IndexOf("DEF-04"); Def05 = c.IndexOf("DEF-05");
            Hnt02 = c.IndexOf("HNT-02"); Hnt03 = c.IndexOf("HNT-03"); Hnt05 = c.IndexOf("HNT-05"); Hnt06 = c.IndexOf("HNT-06");
            Gov02 = c.IndexOf("GOV-02"); Gov03 = c.IndexOf("GOV-03"); Art05 = c.IndexOf("ART-05"); Bel01 = c.IndexOf("BEL-01");
            Sea04 = c.IndexOf("SEA-04"); Fod07 = c.IndexOf("FOD-07");
            Trd06 = c.IndexOf("TRD-06"); Trd07 = c.IndexOf("TRD-07"); Way06 = c.IndexOf("WAY-06"); Hus09 = c.IndexOf("HUS-09"); Sea07 = c.IndexOf("SEA-07"); Sea09 = c.IndexOf("SEA-09"); Dip06 = c.IndexOf("DIP-06"); Dip07 = c.IndexOf("DIP-07"); Gov08 = c.IndexOf("GOV-08"); Gov09 = c.IndexOf("GOV-09");
            Dip12 = c.IndexOf("DIP-12"); Dip13 = c.IndexOf("DIP-13"); Dip16 = c.IndexOf("DIP-16");
            Def06 = c.IndexOf("DEF-06"); Def07 = c.IndexOf("DEF-07"); Def08 = c.IndexOf("DEF-08"); Def09 = c.IndexOf("DEF-09"); Def10 = c.IndexOf("DEF-10"); War13 = c.IndexOf("WAR-13"); Gov12 = c.IndexOf("GOV-12"); War09 = c.IndexOf("WAR-09"); War11 = c.IndexOf("WAR-11");
            Def12 = c.IndexOf("DEF-12"); War15 = c.IndexOf("WAR-15");
            Ter14 = c.IndexOf("TER-14");
            Bel14 = c.IndexOf("BEL-14");
        }
    }

    public PoliticsSystem(LivingEconomyModel economy, ResearchSystem research, GeneratedWorld generated,
        ReadOnlySpan<EconomyArchetype> archetypes, ulong seed, bool gentleStart = false)
    {
        _economy = economy;
        _research = research;
        _catalog = research.Catalog;
        _generated = generated;
        _width = generated.Width;
        _height = generated.Height;
        _civs = economy.CivilizationCount;
        _modernNuclearRetaliatedSeason = new int[_civs * _civs];
        Array.Fill(_modernNuclearRetaliatedSeason, -1);
        _modernNuclearRetaliationOrder = new bool[_civs];
        Array.Fill(_modernNuclearRetaliationOrder, true);
        _modernNuclearHasStruck = new bool[_civs];
        _modernNuclearFirstUseStrikes = new ushort[_civs];
        _modernNuclearPendingEmbargo = new bool[_civs];
        _modernArmsControlPartner = new int[_civs];
        Array.Fill(_modernArmsControlPartner, -1);
        _assemblyWarAuthorizations = new bool[_civs * _civs];
        _fiefTradeProfit = new Fix64[_civs];
        _seed = seed;
        _gentleStart = gentleStart;
        _archetypes = archetypes.ToArray();
        if (_archetypes.Length != _civs) throw new ArgumentException("One archetype per civilization.", nameof(archetypes));
        _p = new P(_catalog);
        _gov17 = _catalog.IndexOf("GOV-17");
        _worldCharters = new byte[_civs];
        _tileArray = generated.Tiles.ToArray();
        _passable = HexGrid.BuildWalkingPassability(_tileArray, _width, _height);
        InitVoyages();
        _territory = new Territory(generated, _civs) { FlipGuard = FrontierGuarded };
        _territory.ClaimBlock = _economy.ModernTileBlockedByFallout;
        _dip = new Diplomacy(_civs);
        _posture = new byte[_civs];
        _warlordE3ExpandFissionThresholdOverride = new Fix64?[_civs];
        _externalMind = new bool[_civs];
        _maxCampaignOriginForDiagnostics = new bool[_civs];
        _beacons = new List<int>[_civs];
        for (int c = 0; c < _civs; c++) _beacons[c] = new List<int>();
        _failedCampaigns = new int[_civs * _civs];
        _warSince = new int[_civs * _civs];
        _warInitiator = new int[_civs * _civs];
        Array.Fill(_warInitiator, -1);

        _eraReach = new int[ResearchCatalog.EraCount];
        _eraRadius = new int[ResearchCatalog.EraCount];
        _eraClaimMult = new Fix64[ResearchCatalog.EraCount];
        foreach (ContentValue era in _catalog.Pack.Root.Get("registries")!.Get("eras")!.Items)
        {
            int id = (int)era.GetInt("id")!;
            _eraReach[id] = (int)era.GetInt("reach")!;
            _eraRadius[id] = (int)era.GetInt("claim_radius")!;
            _eraClaimMult[id] = era.GetFix("claim_mult")!.Value;
        }
        _raidMargin = new Fix64[_civs];
        for (int c = 0; c < _civs; c++) _raidMargin[c] = MarginFor(_archetypes[c]);

        economy.SiteAdvisor = this;
        economy.TileOwnership = this;
        economy.FreeFolkStatus = this;
        economy.IronTrade = this;
        InitializeScoutSimulation();
        InitDecrees();
        RefreshSettlements();
        InitializeFiefLeadership();
        ApplyEconomyInputs();
    }

    /// <summary>The success share a civilization wants before it raids (13 §5.5; the archetypes registry's raid margin: high needs the best odds).</summary>
    private Fix64 MarginFor(EconomyArchetype archetype)
    {
        string id = archetype.ToString().ToLowerInvariant();
        foreach (ContentValue a in _catalog.Pack.Root.Get("registries")!.Get("archetypes")!.Items)
            if (a.GetString("id") == id)
                return a.GetString("raid_margin") switch
                {
                    "high" => Fix64.FromRatio(65, 100),
                    "low" => Fix64.FromRatio(35, 100),
                    _ => Fix64.FromRatio(50, 100),
                };
        return Fix64.FromRatio(50, 100);
    }

    // ---- public surface -------------------------------------------------------------------

    /// <summary>Optional diagnostic sink (the harness sets it); never read by the simulation.</summary>
    public Action<string>? Trace { get; set; }

    public Territory Territory => _territory;
    public Diplomacy Diplomacy => _dip;
    public IReadOnlyList<PoliticsEvent> Events => _events;
    internal IReadOnlyList<NuclearFirstUseSnapshot> NuclearFirstUseSnapshots => _nuclearFirstUseSnapshots;
    public void ClearEvents() => _events.Clear();

    /// <summary>The civilization's public Modern Charter, or <see cref="WorldCharter.None"/> before its choice.</summary>
    public WorldCharter CharterOf(int civ) => (uint)civ < (uint)_worldCharters.Length ? (WorldCharter)_worldCharters[civ] : WorldCharter.None;
    /// <summary>Whether a civilization's standing order answers a nuclear strike automatically; AI retaliation is unconditional.</summary>
    public bool NuclearRetaliationOf(int civ) => (uint)civ < (uint)_modernNuclearRetaliationOrder.Length && _modernNuclearRetaliationOrder[civ];
    /// <summary>Whether the civilization has publicly been marked a nuclear aggressor.</summary>
    public bool NuclearAggressorOf(int civ) => (uint)civ < (uint)_modernNuclearFirstUseStrikes.Length && _modernNuclearFirstUseStrikes[civ] > 0;
    /// <summary>Whether a civilization has launched any nuclear strike.</summary>
    public bool NuclearHasStruckOf(int civ) => (uint)civ < (uint)_modernNuclearHasStruck.Length && _modernNuclearHasStruck[civ];
    /// <summary>The civilization's exact count of nuclear first-use strikes (the count is public through the Aggressor record).</summary>
    public int NuclearFirstUseStrikeCount(int civ) => (uint)civ < (uint)_modernNuclearFirstUseStrikes.Length
        ? _modernNuclearFirstUseStrikes[civ] : 0;
    /// <summary>Arms-control treaty partner, or -1 when no treaty is active.</summary>
    public int ArmsControlPartnerOf(int civ) => (uint)civ < (uint)_modernArmsControlPartner.Length ? _modernArmsControlPartner[civ] : -1;
    public Fix64 NuclearWarheadCount(int civ) => _economy.ModernNuclearWarheadCount(civ);
    internal Fix64 ModernWarheadUpkeepFactor(int civ)
        => ArmsControlPartnerOf(civ) >= 0 ? Fix64.FromRatio(4, 5) : Fix64.One;
    /// <summary>Whether Concord's benefits were voided by its first use of a nuclear weapon.</summary>
    public bool CharterBenefitsVoided(int civ) => CharterOf(civ) == WorldCharter.Concord && NuclearAggressorOf(civ);
    internal bool ConcordCharterActive(int civ) => CharterOf(civ) == WorldCharter.Concord && !CharterBenefitsVoided(civ);

    /// <summary>Final-score factor after the documented nuclear first-use price.</summary>
    public Fix64 NuclearLegacyFactor(int civ)
    {
        if ((uint)civ >= (uint)_modernNuclearFirstUseStrikes.Length || _modernNuclearFirstUseStrikes[civ] == 0) return Fix64.One;
        return NuclearLegacyFactorForFirstUseCount(civ, _modernNuclearFirstUseStrikes[civ]);
    }

    /// <summary>Forecast score factor if this civilization makes one more first-use strike.</summary>
    public Fix64 NuclearLegacyFactorAfterFirstUse(int civ)
    {
        if ((uint)civ >= (uint)_modernNuclearFirstUseStrikes.Length || !_economy.ModernChain) return Fix64.One;
        ushort current = _modernNuclearFirstUseStrikes[civ];
        return current == ushort.MaxValue ? NuclearLegacyFactor(civ) : NuclearLegacyFactorForFirstUseCount(civ, current + 1);
    }

    private Fix64 NuclearLegacyFactorForFirstUseCount(int civ, int firstUses)
    {
        int percent = 15 + 10 * (firstUses - 1);
        if (_p.Bel14 >= 0 && _research.IsDone(civ, _p.Bel14)) percent += 10; // Human Rights raises the backlash for nuclear atrocities (P).
        Fix64 charterFactor = CharterOf(civ) switch
        {
            WorldCharter.Concord => Fix64.FromRatio(3, 2),
            WorldCharter.Ascendancy => Fix64.FromRatio(3, 4),
            WorldCharter.Renown => Fix64.FromInt(2),
            _ => Fix64.One,
        };
        Fix64 penalty = Fix64.FromRatio(percent, 100) * charterFactor;
        if (penalty > Fix64.One) penalty = Fix64.One;
        return Fix64.One - penalty;
    }

    /// <summary>GOV-17's 15% cost cut for the lineages favored by a civilization's Charter.</summary>
    internal Fix64 CharterResearchCostFactor(int civ, string projectId)
    {
        WorldCharter charter = CharterBenefitsVoided(civ) ? WorldCharter.None : CharterOf(civ);
        if (charter == WorldCharter.None || string.IsNullOrEmpty(projectId)) return Fix64.One;
        string prefix = projectId.Length >= 3 ? projectId[..3] : projectId;
        bool favored = charter switch
        {
            WorldCharter.Concord => prefix is "DIP" or "TRD",
            WorldCharter.Ascendancy => prefix is "WAR" or "DEF" or "MEC" or "NRG" or "MET" or "MIN" or "TRN" or "CHM" or "FIR" or "WOD" or "FIB",
            WorldCharter.Renown => prefix is "ART" or "COM" or "LRN" or "INQ",
            _ => false,
        };
        return favored ? Fix64.FromRatio(85, 100) : Fix64.One;
    }

    /// <summary>Renown's Legacy advantage uses the existing Thriving channel, not a new score (docs/MVP/42 §8.4).</summary>
    internal Fix64 CharterThrivingFactor(int civ)
        => _economy.ModernChain && CharterOf(civ) == WorldCharter.Renown && !NuclearAggressorOf(civ) ? Fix64.FromRatio(11, 10) : Fix64.One;

    /// <summary>Renown extends cultural broadcast range as a behavior modifier (docs/MVP/42 §8.4).</summary>
    internal Fix64 CharterSoftClaimRangeFactor(int civ)
        => _economy.ModernChain && CharterOf(civ) == WorldCharter.Renown
            ? NuclearAggressorOf(civ) ? Fix64.Zero : Fix64.FromRatio(3, 2)
            : Fix64.One;

    internal void UseMaxCampaignOriginForDiagnostics(int civ, bool enabled) => _maxCampaignOriginForDiagnostics[civ] = enabled;

    internal void SetWarlordE3ExpandFissionThresholdOverrideForDiagnostics(int civ, Fix64 threshold)
    {
        if ((uint)civ >= (uint)_civs) throw new ArgumentOutOfRangeException(nameof(civ));
        _warlordE3ExpandFissionThresholdOverride[civ] = threshold;
    }
    public int Season => _season;
    public Posture PostureOf(int civ) => (Posture)_posture[civ];
    public IReadOnlyList<int> BeaconsOf(int civ) => _beacons[civ];
    public IReadOnlyList<Expedition> Expeditions => _expeditions;
    public IReadOnlyList<Occupation> Occupations => _occupations;
    public bool IsFreeFolk(int settlementIndex) => settlementIndex < _free.Count && _free[settlementIndex];

    /// <summary>Beacons a civilization may hold: one from ART-05 Songlines, plus Era Boons (docs/MVP/05 §11.4).</summary>
    public int BeaconAllowance(int civ) => (_research.IsDone(civ, _p.Art05) ? 1 : 0) + _research.BeaconBoons(civ) + _economy.PatronBeaconSlots(civ); // ART-10: one more while a patron court stands (Discovery)

    /// <summary>Read-only estimate for placing at a tile, including the nearest-Beacon replacement used when slots are full.</summary>
    public BeaconSitePreview PreviewBeaconPlacement(int civ, int tile)
    {
        if ((uint)civ >= (uint)_civs) return new BeaconSitePreview(false, Fix64.Zero, 0, 0);
        return _economy.PreviewBeaconSite(civ, tile, BeaconToReplace(civ, tile));
    }

    /// <summary>Read-only site scores and blockers for explored tiles in a prospective Beacon's influence field.</summary>
    public BeaconSiteFieldPreview PreviewBeaconFieldPlacement(int civ, int tile)
    {
        if ((uint)civ >= (uint)_civs)
            return new BeaconSiteFieldPreview(new BeaconSitePreview(false, Fix64.Zero, 0, 0,
                BeaconSiteBlockReason.NoLivingSettlement), Array.Empty<BeaconSiteHeatmapCell>(), false);
        return _economy.PreviewBeaconField(civ, tile, BeaconToReplace(civ, tile));
    }

    private int BeaconToReplace(int civ, int tile)
    {
        IReadOnlyList<int> beacons = _beacons[civ];
        int replaced = -1;
        if (beacons.Count >= BeaconAllowance(civ) && beacons.Count > 0)
        {
            int nearestDistance = int.MaxValue;
            for (int i = 0; i < beacons.Count; i++)
            {
                int distance = HexGrid.Distance(beacons[i], tile, _width);
                if (distance >= nearestDistance) continue;
                nearestDistance = distance;
                replaced = i;
            }
        }
        return replaced;
    }

    /// <summary>First contact between two civilizations, whatever their reach (a test and scenario hook).</summary>
    public void ForceContact(int a, int b) => MakeContact(a, b);

    // ---- commands -------------------------------------------------------------------------

    public void Step(long tick, ReadOnlySpan<Command> commands)
    {
        _tick = tick;
        CheckModernArmsControlCaps();
        ApplyModernNuclearTestConsequences(tick);
        DrainIndustryNotes(); // what the economy noted last tick (a strike began, firedamp): told to the Chronicle (Industry)
        foreach (Command command in commands)
        {
            if (command.Civ >= _civs) continue;
            int civ = command.Civ;
            switch (command.Kind)
            {
                case CommandKind.SetPosture:
                    // The Posture lever comes with Chieftainship (GOV-02); before it, Balanced is the only option.
                    if (_research.IsDone(civ, _p.Gov02) && command.A is >= 0 and <= (int)Posture.Raid)
                    {
                        _posture[civ] = (byte)command.A;
                        ApplyEconomyInputs();
                    }
                    break;
                case CommandKind.PlaceBeacon:
                {
                    if (command.A < 0 || command.A >= _width || command.B < 0 || command.B >= _height) break;
                    int beaconTile = command.B * _width + command.A;
                    List<int> beacons = _beacons[civ];
                    if (beacons.Count < BeaconAllowance(civ))
                    {
                        beacons.Add(beaconTile);
                    }
                    else if (command.C == 1 && beacons.Count > 0)
                    {
                        int nearest = 0;
                        int nearestDistance = HexGrid.Distance(beacons[0], beaconTile, _width);
                        for (int i = 1; i < beacons.Count; i++)
                        {
                            int distance = HexGrid.Distance(beacons[i], beaconTile, _width);
                            if (distance >= nearestDistance) continue;
                            nearest = i;
                            nearestDistance = distance;
                        }
                        beacons[nearest] = beaconTile;
                    }
                    else break;
                    _events.Add(new PoliticsEvent(tick, (byte)civ, PoliticsEventKind.BeaconPlaced, -1, command.A, command.B));
                    break;
                }
                case CommandKind.RemoveBeacon:
                    if (command.A >= 0 && command.A < _beacons[civ].Count) _beacons[civ].RemoveAt(command.A);
                    break;
                case CommandKind.ChooseWorldCharter:
                    ApplyWorldCharterCommand(civ, (WorldCharter)command.A);
                    break;
                // A human player's politics orders: the AI's Order* rules, checked here (docs/MVP/18 §7).
                case CommandKind.SendGift:
                {
                    bool invalidCiv = command.A < 0 || command.A >= _civs;
                    int destination = -1;
                    bool validDestination = !invalidCiv && TryDecodeOrderDestination(command.B, command.A, out destination);
                    if (invalidCiv || !validDestination || !OrderGift(civ, command.A, destination))
                        Refused(command, command.A, invalidCiv || !validDestination ? OrderRefusalReason.InvalidTarget : OrderRefusalReason.RequirementsNotMet);
                    break;
                }
                case CommandKind.SendBarter:
                {
                    bool invalidCiv = command.A < 0 || command.A >= _civs;
                    int destination = -1;
                    bool validDestination = !invalidCiv && TryDecodeOrderDestination(command.B, command.A, out destination);
                    if (invalidCiv || !validDestination || !OrderBarter(civ, command.A, destination))
                        Refused(command, command.A, invalidCiv || !validDestination ? OrderRefusalReason.InvalidTarget : OrderRefusalReason.RequirementsNotMet);
                    break;
                }
                case CommandKind.LaunchRaid:
                    // A < 0 targets a caravan: −(caravan id + 1) (docs/MVP/22 §6.3).
                    if (command.A < 0 && _economy.BronzeActive)
                    {
                        if (!OrderRaidCaravan(civ, -command.A - 1, command.B)) Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    }
                    else if (command.A < 0 || command.A >= _sCount) Refused(command, command.A, OrderRefusalReason.InvalidTarget);
                    else if (!OrderRaid(civ, command.A, command.B)) Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.LaunchRaidAgainst:
                    if (command.A < 0 || command.A >= _civs) Refused(command, command.A, OrderRefusalReason.InvalidTarget);
                    else if (!OrderRaidAgainst(civ, command.A, command.B)) Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.LaunchMiningCampRaid:
                    if (command.A < 0) Refused(command, command.A, OrderRefusalReason.InvalidTarget);
                    else if (!OrderRaidMiningCamp(civ, command.A, command.B)) Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.LaunchAssault:
                    if (command.A == -1)
                    {
                        int targetCiv = command.B - 1;
                        if (command.B <= 0 || targetCiv >= _civs || targetCiv == civ)
                            Refused(command, command.A, OrderRefusalReason.InvalidTarget);
                        else if (!OrderAssaultAgainst(civ, targetCiv))
                            Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    }
                    else if (command.A < 0 || command.A >= _sCount) Refused(command, command.A, OrderRefusalReason.InvalidTarget);
                    else if (!OrderAssault(civ, command.A, command.B > 0 ? command.B - 1 : -1)) Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.DeclareWar:
                    if (command.A < 0 || command.A >= _civs || !OrderWar(civ, command.A))
                        Refused(command, command.A, command.A < 0 || command.A >= _civs ? OrderRefusalReason.InvalidTarget : OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.MakePeace:
                    if (command.A < 0 || command.A >= _civs || !OrderPeace(civ, command.A))
                        Refused(command, command.A, command.A < 0 || command.A >= _civs ? OrderRefusalReason.InvalidTarget : OrderRefusalReason.InvalidState);
                    break;
                case CommandKind.FormAlliance:
                    if (command.A < 0 || command.A >= _civs || !OrderAlliance(civ, command.A))
                        Refused(command, command.A, command.A < 0 || command.A >= _civs ? OrderRefusalReason.InvalidTarget : OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.RecallParty:
                    OrderRecallCommand(civ, command.A, command);
                    break;
                case CommandKind.SetRaidResponse:
                    ApplyRaidResponseCommand(command);
                    break;
                case CommandKind.Blockade:
                    if (command.A < 0 || command.A >= _sCount) Refused(command, command.A, OrderRefusalReason.InvalidTarget);
                    else if (!OrderBlockade(civ, command.A)) Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.ImposeTribute:
                    if (command.A < 0 || command.A >= _civs || command.A == civ) Refused(command, command.A, OrderRefusalReason.InvalidTarget);
                    else if (!OrderTribute(civ, command.A)) Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.FormLeague:
                    if (command.A < 0 || command.A >= _civs || command.A == civ) Refused(command, command.A, OrderRefusalReason.InvalidTarget);
                    else if (!OrderLeague(civ, command.A)) Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.LeaveCollectiveSecurity:
                    if (!OrderLeaveCollectiveSecurity(civ)) Refused(command, -1, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.IssueDecree:
                    QueueDecreeCommand(command);
                    break;
                case CommandKind.SetEmbargo:
                    if (!OrderEmbargo(civ, command.A, (TradeGood)Math.Clamp(command.B, 0, 255), command.C != 0))
                        Refused(command, command.A, command.A < 0 || command.A >= _civs || command.A == civ ? OrderRefusalReason.InvalidTarget : OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.ProposeAssemblyVote:
                    if (!OrderAssemblyVote(civ, command.A, (TradeGood)Math.Clamp(command.B, 0, 255)))
                        Refused(command, command.A, command.A < 0 || command.A >= _civs || command.A == civ ? OrderRefusalReason.InvalidTarget : OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.ProposeAssemblyWar:
                    if (!OrderAssemblyWarAuthorization(civ, command.A))
                        Refused(command, command.A, command.A < 0 || command.A >= _civs || command.A == civ ? OrderRefusalReason.InvalidTarget : OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.Strike:
                    OrderModernStrike(civ, command.A, command.B, command.C, command);
                    break;
                case CommandKind.AirRaid:
                    if ((uint)command.A >= (uint)_sCount || (uint)command.B >= (uint)_sCount)
                        Refused(command, command.A, OrderRefusalReason.InvalidTarget);
                    else if (!OrderModernAirRaid(civ, command.A, command.B))
                        Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.SetNuclearRetaliation:
                    if (_research.Rules.IsModern && !_research.IsAiControlled(civ) && command.A is 0 or 1)
                        _modernNuclearRetaliationOrder[civ] = command.A != 0;
                    break;
                case CommandKind.SignArmsControlTreaty:
                    if (!OrderModernArmsControlTreaty(civ, command.A, command))
                        Refused(command, command.A, OrderRefusalReason.RequirementsNotMet);
                    break;
                case CommandKind.Pilgrimage:
                    if (command.A < 0 || command.A >= _sCount || command.B < 0 || command.B >= _sCount)
                        Refused(command, command.B, OrderRefusalReason.InvalidTarget);
                    else if (!OrderPilgrimage(civ, command.A, command.B))
                        Refused(command, command.B, OrderRefusalReason.RequirementsNotMet);
                    break;
            }
        }
        QueueAiNuclearRetaliations(tick);
        ResolveUnchosenWorldCharters(tick);
        AdvanceScoutSimulation(tick);
    }

    private void ApplyWorldCharterCommand(int civ, WorldCharter charter)
    {
        if (!_research.Rules.IsModern || _gov17 < 0 || !_research.IsDone(civ, _gov17) ||
            CharterOf(civ) != WorldCharter.None || charter is < WorldCharter.Concord or > WorldCharter.Renown)
            return;
        SetWorldCharter(civ, charter);
    }

    private void ResolveUnchosenWorldCharters(long tick)
    {
        if (!_research.Rules.IsModern || _gov17 < 0) return;
        for (int civ = 0; civ < _civs; civ++)
        {
            if (CharterOf(civ) != WorldCharter.None || !_research.IsDone(civ, _gov17)) continue;
            bool ai = _research.IsAiControlled(civ);
            // AI Charters resolve immediately. A human always gets the documented one-season choice window,
            // even when the Council is enabled to fill research slots.
            long councilAt = _research.CompletedTick(civ, _gov17) + (ai ? 0 : ResearchSystem.SeasonTicks);
            if (tick < councilAt) continue;
            WorldCharter choice = ai ? AiWorldCharter(civ) : CouncilWorldCharter(civ);
            SetWorldCharter(civ, choice);
        }
    }

    internal WorldCharter CouncilWorldCharter(int civ)
    {
        int craft = _research.Leaning(civ, 0);
        int kin = _research.Leaning(civ, 1);
        int reach = _research.Leaning(civ, 2);
        if (Math.Max(craft, Math.Max(kin, reach)) - Math.Min(craft, Math.Min(kin, reach)) <= 1)
            return WorldCharter.Concord;
        return craft >= kin && craft >= reach ? WorldCharter.Ascendancy
            : kin >= reach ? WorldCharter.Renown : WorldCharter.Concord;
    }

    private WorldCharter AiWorldCharter(int civ)
    {
        int concord = _research.Leaning(civ, 2);
        int ascendancy = _research.Leaning(civ, 0);
        int renown = _research.Leaning(civ, 1);
        switch (_archetypes[civ])
        {
            case EconomyArchetype.Grower: concord += 12; break;
            case EconomyArchetype.Builder: ascendancy += 16; break;
            case EconomyArchetype.Wanderer: concord += 12; break;
            case EconomyArchetype.Warlord: ascendancy += 20; break;
            case EconomyArchetype.Sage: renown += 18; break;
        }
        concord += AiCharterResearchForecast(civ, WorldCharter.Concord);
        ascendancy += AiCharterResearchForecast(civ, WorldCharter.Ascendancy);
        renown += AiCharterResearchForecast(civ, WorldCharter.Renown);
        if (concord >= ascendancy && concord >= renown) return WorldCharter.Concord;
        return ascendancy >= renown ? WorldCharter.Ascendancy : WorldCharter.Renown;
    }

    /// <summary>
    /// A bounded forecast bonus from the AI's own slotted and queued E8 research. The current plan gets more weight than a civilization-wide
    /// project count, and only remaining cost in its live pipeline is considered; this reads no rival research state.
    /// </summary>
    private int AiCharterResearchForecast(int civ, WorldCharter charter)
    {
        var pipeline = new SortedSet<int>();
        for (int slot = 0; slot < CivResearch.SlotCount; slot++)
        {
            int project = _research.Slot(civ, slot);
            if (project >= 0) pipeline.Add(project);
        }
        foreach (int project in _research.Queue(civ)) pipeline.Add(project);

        Fix64 total = Fix64.Zero, favored = Fix64.Zero;
        foreach (int project in pipeline)
        {
            if ((uint)project >= (uint)_catalog.Projects.Count) continue;
            ProjectDef def = _catalog.Projects[project];
            if (def.Era != 8 || _research.IsDone(civ, project)) continue;
            Fix64 remaining = Fix64.Max(Fix64.Zero, _research.EffectiveCost(civ, project) - _research.Progress(civ, project));
            total += remaining;
            if (CharterFavorsProject(charter, def.Id)) favored += remaining;
        }
        return total > Fix64.Zero ? Math.Clamp((favored * Fix64.FromInt(20) / total).FloorToInt(), 0, 20) : 0;
    }

    private static bool CharterFavorsProject(WorldCharter charter, string projectId)
    {
        string prefix = projectId.Length >= 3 ? projectId[..3] : projectId;
        return charter switch
        {
            WorldCharter.Concord => prefix is "DIP" or "TRD",
            WorldCharter.Ascendancy => prefix is "WAR" or "DEF" or "MEC" or "NRG" or "MET" or "MIN" or "TRN" or "CHM" or "FIR" or "WOD" or "FIB",
            WorldCharter.Renown => prefix is "ART" or "COM" or "LRN" or "INQ",
            _ => false,
        };
    }

    private void SetWorldCharter(int civ, WorldCharter charter)
    {
        _worldCharters[civ] = (byte)charter;
        // Nuclear first use can precede GOV-17. CharterBenefitsVoided already treats a later Concord choice as void,
        // so its collective-security pact must also dissolve at the moment that Concord choice is recorded.
        if (charter == WorldCharter.Concord && NuclearAggressorOf(civ))
            DissolveCollectiveSecurityPactForNuclearUse(civ);
    }

    /// <summary>Expand lowers the threshold 20% before E3 and 17% in Bronze; Prosper raises it 20% (docs/MVP/05 §6.2; 07d B17).</summary>
    public void ApplyEconomyInputs()
    {
        for (int c = 0; c < _civs; c++)
        {
            int era = _research.Era(c);
            Fix64 expandScale = era == 3 ? Fix64.FromRatio(83, 100) : Fix64.FromRatio(8, 10);
            Posture posture = (Posture)_posture[c];
            if (era == 3 && posture == Posture.Expand && _warlordE3ExpandFissionThresholdOverride[c] is { } overrideScale)
                expandScale = overrideScale;
            _economy.SetFissionThresholdScale(c, posture switch
            {
                Posture.Expand => expandScale,
                Posture.Prosper => Fix64.FromRatio(12, 10),
                _ => Fix64.One,
            });
        }
    }

    // ---- fission site advice (IFissionSiteAdvisor) ---------------------------------------

    /// <summary>
    /// Rival-owned land is off limits, as is ground within the same 9-hex minimum distance used by Found a Village.
    /// Unclaimed frontier land beyond that distance remains eligible, with rival pressure still reducing its score
    /// nearby (docs/MVP/05 §9.4, 22 §4.3).
    /// </summary>
    /// <summary>The owner of a tile for the economy's camp planner (docs/MVP/23 §7.2), -1 when unowned.</summary>
    int ITileOwnership.OwnerOf(int tile) => _tinFolk.Count > 0 && FreeFolkOwns(tile) ? -2 : _territory.OwnerOf(tile);

    public bool Allows(int civ, int tile) => SiteBlockReason(civ, tile) == BeaconSiteBlockReason.None;

    public BeaconSiteBlockReason SiteBlockReason(int civ, int tile)
    {
        if (!_economy.IsCleanCoreSite(tile)) return BeaconSiteBlockReason.ValuableDeposit; // no village over a deposit (docs/MVP/31 §3.3)
        int owner = _territory.OwnerOf(tile);
        if (owner != -1 && owner != civ) return BeaconSiteBlockReason.RivalOwned;
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] == civ || _free[s] || _sPop[s] <= 0) continue;
            if (HexGrid.Distance(_sTile[s], tile, _width) < _rules.RivalMinDist)
                return BeaconSiteBlockReason.TooCloseToRivalSettlement;
        }
        // Tin Folk land is theirs: daughters keep the founding distance from a free village (docs/MVP/22 §4.3, §6.4).
        foreach (TinFolkVillage v in _tinFolk)
            if (v.Joined < 0 && (uint)v.Settlement < (uint)_sCount && _free[v.Settlement] &&
                HexGrid.Distance(_sTile[v.Settlement], tile, _width) < _rules.RivalMinDist)
                return BeaconSiteBlockReason.TooCloseToFreeFolk;
        return BeaconSiteBlockReason.None;
    }

    /// <summary>
    /// Site preference for a daughter band (docs/MVP/05 §9.4: "tile quality × distance fit × Beacon bias − rival pressure"):
    /// a Beacon within 15 tiles gains up to +50% by how close it is, and sites within 16 tiles of a rival settlement lose up
    /// to half, so bands do not wander into a neighbour's doorstep before contact.
    /// </summary>
    public Fix64 Multiplier(int civ, int tile)
        => MultiplierWithBeacon(civ, tile, -1, -1);

    public Fix64 PreviewMultiplier(int civ, int tile, int beaconTile, int replacedBeaconIndex)
        => MultiplierWithBeacon(civ, tile, beaconTile, replacedBeaconIndex);

    private Fix64 MultiplierWithBeacon(int civ, int tile, int beaconTile, int replacedBeaconIndex)
    {
        Fix64 best = Fix64.Zero;
        IReadOnlyList<int> beacons = _beacons[civ];
        for (int i = 0; i < beacons.Count; i++)
        {
            if (i == replacedBeaconIndex) continue;
            int d = HexGrid.Distance(beacons[i], tile, _width);
            if (d >= 15) continue;
            Fix64 pull = Fix64.FromRatio(15 - d, 15);
            if (pull > best) best = pull;
        }
        if (beaconTile >= 0)
        {
            int d = HexGrid.Distance(beaconTile, tile, _width);
            if (d < 15)
            {
                Fix64 pull = Fix64.FromRatio(15 - d, 15);
                if (pull > best) best = pull;
            }
        }
        Fix64 factor = Fix64.One + best / 2;
        int nearestRival = int.MaxValue;
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] == civ || _free[s]) continue;
            nearestRival = Math.Min(nearestRival, HexGrid.Distance(_sTile[s], tile, _width));
        }
        if (nearestRival < RivalPressureRange)
            factor = factor * (Fix64.Half + Fix64.FromRatio(nearestRival, 2 * RivalPressureRange));
        // an island nobody of ours holds yet is an early-reach prize (docs/MVP/12 §3.1, 21 §3)
        if (IsIsland(tile) && !HasVillageOnLandmass(civ, tile)) factor = factor * Fix64.FromRatio(3, 2);
        return factor;
    }

    private const int RivalPressureRange = 16;

    // ---- the season -----------------------------------------------------------------------

    /// <summary>Call after the economy and research have finished their season.</summary>
    public void OnSeasonEnd(long tick)
    {
        _tick = tick;
        _season = checked((int)_economy.SeasonsCompleted);
        ResolveModernNuclearCohesionEffects();
        ResolveModernNuclearStrikes();
        CheckModernArmsControlCaps();
        ResolveModernNuclearAccidents();
        ApplyPendingRaidResponses();
        RefreshSettlements();
        AdvanceFiefLeadership();
        TakeSecessions();
        RefreshModernAutonomousColonyAllies();
        SpawnTinFolk();
        PlaceCamps();
        UpdateTerritory();
        if (_season % 4 == 0)
        {
            AccrueDominionWithTribute();
            _dip.YearlyDrift();
            BalanceOfPower(); // DIP-10 (Industry)
            AdvanceWorldCharterYear();
            AnnounceBust();   // TRD-12 (Industry)
        }
        ResolveFiefLawEvents();
        DetectContacts();
        AdvanceWorldAssembly();
        RecordVisibleRaidWarningsForActiveWithdrawals();
        ResolveExpeditions();
        AdvanceInvestments();
        AdvanceBlockades();
        AdvanceFaith();
        _tributeTransfers.Clear();
        AdvanceTribute();
        AdvanceLeagues();
        AdvanceOccupations();
        RecoverCohesion();
        RunCivMinds();
        RunTrade();
        CollectFiefCreditClaims();
        ResolveDecrees();
        DriftOverlap();
        ApplyEconomyInputs();
        ClearCompletedPilgrimageRoutes();
    }

    private void RefreshSettlements()
    {
        _sCount = _economy.SettlementCount;
        if (_sCiv.Length < _sCount)
        {
            int size = Math.Max(_sCount, _sCiv.Length * 2);
            _sCiv = new int[size]; _sTile = new int[size]; _sPop = new int[size];
        }
        while (_free.Count < _sCount) _free.Add(false);
        while (_campsPlaced.Count < _sCount) _campsPlaced.Add(false);
        while (_cohesionDebt.Count < _sCount) _cohesionDebt.Add(Fix64.Zero);
        for (int i = 0; i < _sCount; i++)
        {
            var v = _economy.SettlementLite(i);
            _sCiv[i] = v.Civilization;
            _sTile[i] = v.SiteTile;
            _sPop[i] = 0;
        }
        for (int i = 0; i < _economy.FigureCount; i++)
        {
            FigureView figure = _economy.Figure(i);
            if ((uint)figure.SettlementId < (uint)_sCount) _sPop[figure.SettlementId]++;
        }
    }

    /// <summary>
    /// Routine reach in tiles: the era's value from the eras registry (6, 9, 12 ...). The table already folds in the
    /// scouting projects (WAY-01 to WAY-03, TRN-02), as the territory model that sets contact at the start of E2 assumes
    /// (docs/MVP/07b §2, 13 §2.2); adding them again would put first contact in E1.
    /// </summary>
    public int ReachOf(int civ) => _eraReach[Math.Min(_research.Era(civ), _eraReach.Length - 1)];

    private Fix64 EmissionOf(int settlement)
    {
        int civ = _sCiv[settlement];
        Fix64 cohesion = _economy.SettlementClaimCohesion(settlement);
        return Fix64.Sqrt(Fix64.FromInt(Math.Max(1, _sPop[settlement]))) * _eraClaimMult[Math.Min(_research.Era(civ), _eraClaimMult.Length - 1)] * cohesion * CadastreFactor(civ);
    }

    internal Fix64 FixtureEmissionOf(int settlement) => EmissionOf(settlement);

    private static readonly Fix64 CadastreClaim = Fix64.FromRatio(12, 10);

    /// <summary>TER-12 (Industry): a land registry makes every claim 20% stronger. Read from the economy's own project list (a draft row is not "done" for research).</summary>
    private Fix64 CadastreFactor(int civ) => _economy.IndustryChain && _economy.CivHasProject(civ, "TER-12") ? CadastreClaim : Fix64.One;

    private void PlaceCamps()
    {
        for (int s = 0; s < _sCount; s++)
        {
            int civ = _sCiv[s];
            if (_campsPlaced[s] || _free[s]) continue;
            int era = _research.Era(civ);
            if (era > 3 || !_research.IsDone(civ, _p.Way02)) continue;
            var own = new List<ClaimSource>();
            var rivals = new List<ClaimSource>();
            for (int i = 0; i < _sCount; i++)
            {
                if (_free[i]) continue;
                var source = new ClaimSource(_sCiv[i], _sTile[i], _eraRadius[Math.Min(_research.Era(_sCiv[i]), _eraRadius.Length - 1)], Fix64.Zero);
                if (_sCiv[i] == civ) own.Add(source); else rivals.Add(source);
            }
            var ownCamps = new List<ClaimSource>();
            foreach ((int tile, int _, int campCiv) in _camps) if (campCiv == civ) ownCamps.Add(new ClaimSource(civ, tile, Territory.CampRadius, Fix64.Zero));
            int radius = _eraRadius[Math.Min(era, _eraRadius.Length - 1)];
            foreach (int tile in _territory.ChooseCompactCampSites(civ, _sTile[s], radius, own, ownCamps, rivals, 2,
                excluded: _economy.IsReservedCoreTile))
                _camps.Add((tile, s, civ));
            _campsPlaced[s] = true;
        }
    }

    /// <summary>
    /// Projects whole-map claimed habitable weight from current settlement sources, then seasonal camps, then mining
    /// camps. Results omit ownership hysteresis and are intended for diagnostics; live ownership is unchanged.
    /// </summary>
    public (int SettlementsOnly, int WithSeasonalCamps, int WithMiningCamps) ProjectedClaimedLandWeights()
    {
        var settlements = new List<ClaimSource>();
        var seasonalCamps = new List<ClaimSource>();
        var miningCamps = new List<ClaimSource>();
        BuildTerritoryClaimSources(settlements, seasonalCamps, miningCamps);
        var withSeasonal = new List<ClaimSource>(seasonalCamps);
        var withMining = new List<ClaimSource>(seasonalCamps.Count + miningCamps.Count);
        withMining.AddRange(seasonalCamps);
        withMining.AddRange(miningCamps);
        return (
            _territory.ProjectedClaimedWeight(settlements, Array.Empty<ClaimSource>()),
            _territory.ProjectedClaimedWeight(settlements, withSeasonal),
            _territory.ProjectedClaimedWeight(settlements, withMining));
    }

    /// <summary>Minimum unowned habitable weight on a land-only path between the projected settlement borders.</summary>
    public (int Weight, int[] Path) ProjectedSettlementOnlyFrontier(int civA, int civB)
    {
        var settlements = new List<ClaimSource>();
        BuildTerritoryClaimSources(settlements, new List<ClaimSource>(), new List<ClaimSource>());
        var projection = _territory.ProjectedClaimedWeightAndFrontierCost(settlements, Array.Empty<ClaimSource>(), civA, civB);
        return (projection.FrontierConnectionWeight, projection.FrontierPath);
    }

    /// <summary>
    /// Read-only frontier audit for known Found sites that pass the live execution rules. It uses the Strategist donor floor
    /// (FoundCheck's 60% minimum), projects at most 32 route-adjacent sites per civilization, and includes the Council's current
    /// choice when it falls outside the shortlist. Founding reduces donor population and cohesion without changing live state;
    /// optional ownership updates use fixed projected sources to measure how hysteresis settles the candidate borders.
    /// </summary>
    public FoundFrontierAudit ProjectedFoundSiteFrontier(int civA, int civB,
        Func<int, int, bool>? strategistBeliefAllows = null, int ownershipUpdatesProjected = 0)
    {
        if (ownershipUpdatesProjected < 0) throw new ArgumentOutOfRangeException(nameof(ownershipUpdatesProjected));
        var settlements = new List<ClaimSource>();
        var seasonalCamps = new List<ClaimSource>();
        var miningCamps = new List<ClaimSource>();
        BuildTerritoryClaimSources(settlements, seasonalCamps, miningCamps);
        var baselineCamps = new List<ClaimSource>(seasonalCamps.Count + miningCamps.Count);
        baselineCamps.AddRange(seasonalCamps);
        baselineCamps.AddRange(miningCamps);
        var baseline = _territory.ProjectedClaimedWeightAndFrontierCost(settlements, baselineCamps, civA, civB);
        bool baselinePairTouching = ownershipUpdatesProjected == 0 ? baseline.PairOwnersTouching :
            _territory.ProjectedPairOwnersTouchingAfterUpdates(settlements, baselineCamps, civA, civB, ownershipUpdatesProjected);

        const int MaxNearbySitesPerCiv = 32;
        int maxClaimedWeight = (int)((long)_territory.TotalHabitableWeight * 42 / 100);
        var civSummaries = new List<FoundFrontierCivSummary>(2);
        var projections = new List<FoundFrontierCandidateProjection>(66);
        foreach (int civ in new[] { civA, civB })
        {
            int foundDecrees = DecreesDone(civ, DecreeKind.Found);
            int naturalFoundings = E3Foundings(civ) - foundDecrees;
            int mandate = _research.Mandate(civ);
            int mandateCap = _research.MandateCap(civ);
            int preferredTile = ChooseFoundSite(civ, CouncilDecreePolicy.FoundFill);
            bool aiGateOpen = _research.CouncilOn(civ) && _research.MandateUnlocked(civ) &&
                mandate >= mandateCap && DecreeCost(civ, DecreeKind.Found) <= mandate &&
                foundDecrees < CouncilDecreePolicy.MaxFoundsPerAge && naturalFoundings >= foundDecrees + 1;

            var legalSites = new List<(int Tile, int Donor, int DonorPopulation, int DaughterPopulation,
                Fix64 DonorFill, int PathDistance)>();
            int eraRadius = EraRadiusOf(civ);
            int executionLegalSiteCount = 0;
            for (int tile = 0; tile < _territory.TileCount; tile++)
            {
                if (!_economy.IsHabitableSite(tile) || !KnowsTile(civ, tile)) continue;
                if (FoundCheck(civ, tile, out int donor) != 0 || donor < 0) continue;
                executionLegalSiteCount++;
                if (strategistBeliefAllows is not null && !strategistBeliefAllows(civ, tile)) continue;
                Fix64 donorFill = _economy.PopulationFill(donor);
                int donorPopulation = _sPop[donor];
                int daughterPopulation = (Fix64.FromInt(donorPopulation) * _rules.FoundShare).RoundToInt();
                int pathDistance = DistanceToPath(tile, baseline.FrontierPath);
                legalSites.Add((tile, donor, donorPopulation, daughterPopulation, donorFill, pathDistance));
            }

            int relevantRadius = eraRadius + 1;
            var nearbySites = legalSites.Where(site => site.PathDistance <= relevantRadius)
                .OrderBy(site => site.PathDistance).ThenBy(site => site.Tile)
                .Take(MaxNearbySitesPerCiv).ToList();
            int relevantSiteCount = legalSites.Count(site => site.PathDistance <= relevantRadius);
            if (preferredTile >= 0 && legalSites.All(site => site.Tile != preferredTile) &&
                (strategistBeliefAllows is null || strategistBeliefAllows(civ, preferredTile)))
            {
                int donor = -1;
                if (FoundCheck(civ, preferredTile, out donor) == 0 && donor >= 0)
                {
                    int donorPopulation = _sPop[donor];
                    legalSites.Add((preferredTile, donor, donorPopulation,
                        (Fix64.FromInt(donorPopulation) * _rules.FoundShare).RoundToInt(),
                        _economy.PopulationFill(donor), DistanceToPath(preferredTile, baseline.FrontierPath)));
                }
            }
            if (preferredTile >= 0 && legalSites.FirstOrDefault(site => site.Tile == preferredTile) is var preferred &&
                preferred.Tile == preferredTile && nearbySites.All(site => site.Tile != preferredTile))
                nearbySites.Add(preferred);

            int projectedSiteCount = 0;
            foreach (var site in nearbySites.OrderBy(site => site.PathDistance).ThenBy(site => site.Tile))
            {
                if (site.DaughterPopulation < Math.Max(_rules.MinDaughter, 6) || site.DaughterPopulation >= site.DonorPopulation)
                    continue;
                var projection = ProjectFound(site.Donor, civ, site.Tile, site.DaughterPopulation,
                    settlements, seasonalCamps, miningCamps);
                projections.Add(new FoundFrontierCandidateProjection(civ, site.Tile, site.Donor,
                    site.DonorPopulation, site.DaughterPopulation, site.DonorFill, site.PathDistance,
                    projection.ClaimedWeight, projection.FrontierConnectionWeight,
                    projection.PairOwnersTouching, projection.ClaimedWeight <= maxClaimedWeight,
                    site.Tile == preferredTile));
                projectedSiteCount++;
            }
            civSummaries.Add(new FoundFrontierCivSummary(civ, executionLegalSiteCount, legalSites.Count,
                relevantSiteCount, projectedSiteCount, aiGateOpen, mandate, mandateCap, foundDecrees,
                naturalFoundings, preferredTile));
        }

        return new FoundFrontierAudit(baseline.ClaimedWeight, baseline.FrontierConnectionWeight,
            baselinePairTouching, ownershipUpdatesProjected, civSummaries.ToArray(), projections.ToArray());

        int DistanceToPath(int tile, IReadOnlyList<int> path)
        {
            int best = int.MaxValue;
            foreach (int pathTile in path)
                best = Math.Min(best, HexGrid.Distance(tile, pathTile, _width));
            return best;
        }

        (int ClaimedWeight, int FrontierConnectionWeight, bool PairOwnersTouching) ProjectFound(
            int donor, int civ, int siteTile, int daughterPopulation,
            IReadOnlyList<ClaimSource> baseSettlements, IReadOnlyList<ClaimSource> baseSeasonalCamps,
            IReadOnlyList<ClaimSource> baseMiningCamps)
        {
            int donorPopulationAfter = _sPop[donor] - daughterPopulation;
            Fix64 currentEmission = EmissionOf(donor);
            Fix64 parentCohesionAfter = Fix64.Max(Fix64.Parse("0.6"),
                _economy.SettlementCohesion(donor) - Fix64.Parse("0.05"));
            int era = Math.Min(_research.Era(civ), _eraClaimMult.Length - 1);
            Fix64 parentEmissionAfter = Fix64.Sqrt(Fix64.FromInt(Math.Max(1, donorPopulationAfter))) *
                _eraClaimMult[era] * parentCohesionAfter * CadastreFactor(civ);
            Fix64 parentEmissionScale = currentEmission > Fix64.Zero
                ? parentEmissionAfter / currentEmission : Fix64.Zero;

            var projectedSettlements = new List<ClaimSource>(baseSettlements.Count + 1);
            int donorTile = _sTile[donor];
            foreach (ClaimSource source in baseSettlements)
                projectedSettlements.Add(source.Civ == civ && source.Tile == donorTile
                    ? source with { Emission = source.Emission * parentEmissionScale }
                    : source);

            var projectedCamps = new List<ClaimSource>(baseSeasonalCamps.Count + baseMiningCamps.Count);
            int seasonalIndex = 0;
            foreach ((int tile, int settlement, int campCiv) in _camps)
            {
                if (settlement >= _sCount || _free[settlement] || _sCiv[settlement] != campCiv) continue;
                ClaimSource source = baseSeasonalCamps[seasonalIndex++];
                projectedCamps.Add(settlement == donor
                    ? source with { Emission = source.Emission * parentEmissionScale }
                    : source);
            }
            projectedCamps.AddRange(baseMiningCamps);

            Fix64 daughterCohesion = Fix64.Clamp(Fix64.Parse("0.6") +
                Fix64.FromRatio(6, 1000) * _rules.StartCohesion, Fix64.Parse("0.6"), Fix64.Parse("1.2"));
            Fix64 daughterEmission = Fix64.Sqrt(Fix64.FromInt(daughterPopulation)) *
                _eraClaimMult[era] * daughterCohesion * CadastreFactor(civ);
            if (Done(civ, _bp.Ter05)) daughterEmission *= _rules.ClaimBoost;
            projectedSettlements.Add(new ClaimSource(civ, siteTile, EraRadiusOf(civ), daughterEmission));

            var projection = _territory.ProjectedClaimedWeightAndFrontierCost(
                projectedSettlements, projectedCamps, civA, civB);
            return (projection.ClaimedWeight, projection.FrontierConnectionWeight,
                ownershipUpdatesProjected == 0 ? projection.PairOwnersTouching :
                    _territory.ProjectedPairOwnersTouchingAfterUpdates(projectedSettlements, projectedCamps,
                        civA, civB, ownershipUpdatesProjected));
        }
    }

    /// <summary>
    /// Diagnostic counterfactual: keeps settlement, hinterland, and mining-camp claims unchanged while overriding
    /// every seasonal camp's radius and emission scale. Uses current camp sites and the normal live-owner exclusion.
    /// </summary>
    public (int ClaimedWeight, int FrontierConnectionWeight, int[] FrontierPath) ProjectedSeasonalCampVariant(
        int radius, Fix64 emissionScale, int civA, int civB)
    {
        if (radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
        if (emissionScale < Fix64.Zero || emissionScale > Fix64.One)
            throw new ArgumentOutOfRangeException(nameof(emissionScale));

        var settlements = new List<ClaimSource>();
        var seasonalCamps = new List<ClaimSource>();
        var miningCamps = new List<ClaimSource>();
        BuildTerritoryClaimSources(settlements, seasonalCamps, miningCamps);
        var variantCamps = new List<ClaimSource>(seasonalCamps.Count + miningCamps.Count);
        foreach (ClaimSource camp in seasonalCamps)
            variantCamps.Add(new ClaimSource(camp.Civ, camp.Tile, radius, camp.Emission * emissionScale));
        variantCamps.AddRange(miningCamps);
        var projection = _territory.ProjectedClaimedWeightAndFrontierCost(settlements, variantCamps, civA, civB);
        return (projection.ClaimedWeight, projection.FrontierConnectionWeight, projection.FrontierPath);
    }

    /// <summary>
    /// Diagnostic counterfactual: replaces seasonal camp disks with one-tile claims along the settlement-only
    /// frontier path. Each half is assigned to its neighboring civilization and can be supported by that civ's
    /// nearest existing seasonal camp within <paramref name="supportRadius"/>. Mining-camp claims remain fixed.
    /// </summary>
    public (int ClaimedWeight, int FrontierConnectionWeight, int[] FrontierPath, int SupportedTiles,
        int UnsupportedTiles, int CorridorWeight) ProjectedSeasonalCampTrail(int supportRadius, int civA, int civB,
        MiningCampClaimRadiusProjection miningProjection = MiningCampClaimRadiusProjection.Current)
    {
        if (supportRadius < 0) throw new ArgumentOutOfRangeException(nameof(supportRadius));
        if (!Enum.IsDefined(miningProjection)) throw new ArgumentOutOfRangeException(nameof(miningProjection));

        var settlements = new List<ClaimSource>();
        var seasonalCamps = new List<ClaimSource>();
        var miningCamps = new List<ClaimSource>();
        BuildTerritoryClaimSources(settlements, seasonalCamps, miningCamps);
        var projectedMiningCamps = new List<ClaimSource>(miningCamps.Count);
        if (miningProjection != MiningCampClaimRadiusProjection.Omitted)
        foreach (ClaimSource camp in miningCamps)
        {
            int radius = miningProjection switch
            {
                MiningCampClaimRadiusProjection.Current => camp.Radius,
                MiningCampClaimRadiusProjection.OneTileSmaller => Math.Max(0, camp.Radius - 1),
                MiningCampClaimRadiusProjection.RadiusZero => 0,
                _ => throw new ArgumentOutOfRangeException(nameof(miningProjection)),
            };
            projectedMiningCamps.Add(new ClaimSource(camp.Civ, camp.Tile, radius, camp.Emission));
        }
        var trailClaims = new List<ClaimSource>();
        var trailMetrics = AddSeasonalCampTrailClaims(settlements, seasonalCamps, supportRadius, civA, civB, trailClaims);
        trailClaims.AddRange(projectedMiningCamps);
        var projection = _territory.ProjectedClaimedWeightAndFrontierCost(settlements, trailClaims, civA, civB);
        return (projection.ClaimedWeight, projection.FrontierConnectionWeight, projection.FrontierPath,
            trailMetrics.SupportedTiles, trailMetrics.UnsupportedTiles, trailMetrics.CorridorWeight);
    }

    /// <summary>
    /// Diagnostic snapshot counterfactual: relocates each existing seasonal camp group in settlement order using
    /// compact legal sites, while holding settlement claims, camp counts, emission, and mining claims fixed.
    /// </summary>
    public (int BaselineClaimedWeight, int CompactClaimedWeight, int BaselineFrontierConnectionWeight,
        int CompactFrontierConnectionWeight, int BaselineCampCount, int CompactCampCount, int ChangedSites,
        int SnapshotLegalOriginalSites, int ProtectedClaimedWeight, int ProtectedFrontierConnectionWeight,
        int ProtectedCampSites, int SearchClaimedWeight, int SearchFrontierConnectionWeight,
        int SearchChangedSites, int SearchSupportSlots, int SearchSupportPairEvaluations,
        int SearchOptimizedMoves, int SearchCoupledPairEvaluations, int SearchOptimizedPairs,
        int SearchEvaluations, bool SearchMeetsTargets, int RouteCandidateSlots, int RouteSingleEvaluations,
        int RoutePairEvaluations, int RouteBestClaimedWeight, int RouteBestFrontierConnectionWeight,
        bool RouteMeetsContactAndLandCap)
        ProjectedCompactCampPlacement(int civA, int civB)
    {
        var settlements = new List<ClaimSource>();
        var baselineSeasonalCamps = new List<ClaimSource>();
        var miningCamps = new List<ClaimSource>();
        BuildTerritoryClaimSources(settlements, baselineSeasonalCamps, miningCamps);

        var originalSites = new List<int>[_sCount];
        foreach ((int tile, int settlement, int civ) in _camps)
        {
            if (settlement >= _sCount || _free[settlement] || _sCiv[settlement] != civ) continue;
            (originalSites[settlement] ??= new List<int>()).Add(tile);
        }

        var compactSeasonalCamps = new List<ClaimSource>(baselineSeasonalCamps.Count);
        var compactSites = new List<int>[_sCount];
        for (int s = 0; s < _sCount; s++)
        {
            List<int>? existingSites = originalSites[s];
            if (existingSites is null || existingSites.Count == 0) continue;
            int civ = _sCiv[s];
            var own = new List<ClaimSource>();
            var rivals = new List<ClaimSource>();
            for (int i = 0; i < _sCount; i++)
            {
                if (_free[i]) continue;
                var source = new ClaimSource(_sCiv[i], _sTile[i],
                    _eraRadius[Math.Min(_research.Era(_sCiv[i]), _eraRadius.Length - 1)], Fix64.Zero);
                if (_sCiv[i] == civ) own.Add(source); else rivals.Add(source);
            }
            var ownCamps = new List<ClaimSource>();
            foreach (ClaimSource camp in compactSeasonalCamps)
                if (camp.Civ == civ) ownCamps.Add(camp);
            List<int> sites = _territory.ChooseCompactCampSites(civ, _sTile[s],
                _eraRadius[Math.Min(_research.Era(civ), _eraRadius.Length - 1)], own, ownCamps, rivals, existingSites.Count);
            compactSites[s] = sites;
            Fix64 share = _research.IsDone(civ, _p.Ter02) ? Fix64.FromRatio(3, 4) : Fix64.Half;
            Fix64 emission = EmissionOf(s) * share;
            foreach (int tile in sites)
                compactSeasonalCamps.Add(new ClaimSource(civ, tile, Territory.CampRadius, emission));
        }

        var baselineCamps = new List<ClaimSource>(baselineSeasonalCamps.Count + miningCamps.Count);
        baselineCamps.AddRange(baselineSeasonalCamps);
        baselineCamps.AddRange(miningCamps);
        var compactCamps = new List<ClaimSource>(compactSeasonalCamps.Count + miningCamps.Count);
        compactCamps.AddRange(compactSeasonalCamps);
        compactCamps.AddRange(miningCamps);
        var baseline = _territory.ProjectedClaimedWeightAndFrontierCost(settlements, baselineCamps, civA, civB);
        var compact = _territory.ProjectedClaimedWeightAndFrontierCost(settlements, compactCamps, civA, civB);

        var slots = new List<(int Settlement, int Civ, int OriginalTile, int CompactTile, Fix64 Emission)>(baselineSeasonalCamps.Count);
        var groupSlot = new int[_sCount];
        var snapshotLegalSlots = new List<bool>(baselineSeasonalCamps.Count);
        int snapshotLegalOriginalSites = 0;
        foreach ((int tile, int settlement, int civ) in _camps)
        {
            if (settlement >= _sCount || _free[settlement] || _sCiv[settlement] != civ) continue;
            int withinGroup = groupSlot[settlement]++;
            List<int>? replacements = compactSites[settlement];
            int compactTile = replacements is not null && withinGroup < replacements.Count
                ? replacements[withinGroup]
                : tile;
            Fix64 share = _research.IsDone(civ, _p.Ter02) ? Fix64.FromRatio(3, 4) : Fix64.Half;
            var slot = (settlement, civ, tile, compactTile, EmissionOf(settlement) * share);
            slots.Add(slot);

            var rivals = new List<ClaimSource>();
            for (int i = 0; i < _sCount; i++)
            {
                if (_free[i] || _sCiv[i] == civ) continue;
                rivals.Add(new ClaimSource(_sCiv[i], _sTile[i],
                    _eraRadius[Math.Min(_research.Era(_sCiv[i]), _eraRadius.Length - 1)], Fix64.Zero));
            }
            bool legal = _territory.IsCampSiteLegal(civ, _sTile[settlement], tile,
                _eraRadius[Math.Min(_research.Era(civ), _eraRadius.Length - 1)], rivals);
            snapshotLegalSlots.Add(legal);
            if (legal)
                snapshotLegalOriginalSites++;
        }

        bool[] supportsBaselinePath = _territory.ProjectedCampSupportsPairPath(
            settlements, baselineCamps, baseline.FrontierPath, civA, civB);
        var protectedSites = new int[slots.Count];
        var protectedSlots = new bool[slots.Count];
        int protectedCampSites = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            bool preserve = i < baselineSeasonalCamps.Count && i < supportsBaselinePath.Length &&
                supportsBaselinePath[i] && snapshotLegalSlots[i];
            protectedSites[i] = preserve ? slots[i].OriginalTile : slots[i].CompactTile;
            protectedSlots[i] = preserve;
            if (preserve) protectedCampSites++;
        }
        const int MaxSearchEvaluations = 200;
        const int MaxSupportCandidatesPerSlot = 8;
        const int MaxFullMovesPerPass = 24;
        int searchEvaluations = 2; // current and compact endpoint projections above
        int supportPairEvaluations = 0;
        int optimizedMoves = 0;
        int coupledPairEvaluations = 0;
        int optimizedPairs = 0;
        int landCap = (int)((long)_territory.TotalHabitableWeight * 42 / 100);
        int pathLimit = baseline.FrontierConnectionWeight >= 0
            ? Math.Min(600, baseline.FrontierConnectionWeight)
            : 600;
        bool PathIsAcceptable(int path) => path >= 0 && path <= pathLimit;

        var protectedProjection = ProjectSites(protectedSites);
        int[] bestSites = (int[])protectedSites.Clone();
        var bestProjection = PathIsAcceptable(protectedProjection.FrontierConnectionWeight)
            ? protectedProjection
            : (baseline.ClaimedWeight, baseline.FrontierConnectionWeight);
        if (!PathIsAcceptable(protectedProjection.FrontierConnectionWeight))
        {
            for (int i = 0; i < slots.Count; i++) bestSites[i] = slots[i].OriginalTile;
        }
        if (PathIsAcceptable(baseline.FrontierConnectionWeight) &&
            (baseline.ClaimedWeight < bestProjection.ClaimedWeight ||
                baseline.ClaimedWeight == bestProjection.ClaimedWeight && baseline.FrontierConnectionWeight < bestProjection.FrontierConnectionWeight))
        {
            bestProjection = (baseline.ClaimedWeight, baseline.FrontierConnectionWeight);
            for (int i = 0; i < slots.Count; i++) bestSites[i] = slots[i].OriginalTile;
        }
        var pairBaseSites = (int[])protectedSites.Clone();

        // Diagnostic only: test route-touching locations for any legal camp slot from the target pair.
        // This intentionally allows a small claim increase, provided the whole map remains under the 42% cap.
        const int MaxRouteCandidatesPerSlot = 4;
        const int MaxRouteSearchEvaluations = 180;
        const int MaxRouteSingleProbes = 48;
        int routeSearchEvaluations = 0, routeSingleEvaluations = 0, routePairEvaluations = 0;
        int routeBestClaimedWeight = baseline.ClaimedWeight;
        int routeBestFrontierConnectionWeight = baseline.FrontierConnectionWeight;
        var routeSlots = new List<(int Slot, List<(int Tile, int Delta)> Candidates, int BestClaimed, int BestPath)>();
        foreach (int slot in Enumerable.Range(0, slots.Count))
        {
            if (slots[slot].Civ != civA && slots[slot].Civ != civB) continue;
            List<(int Tile, int Delta)> candidates = LegalCampCandidates(slot, pairBaseSites,
                baseline.FrontierPath, routeOnly: true, MaxRouteCandidatesPerSlot);
            if (candidates.Count > 0) routeSlots.Add((slot, candidates, int.MaxValue, int.MaxValue));
        }
        var routeSingleProbes = new List<(int Slot, int Tile, int Delta)>();
        foreach (var candidateSlot in routeSlots)
            foreach ((int tile, int delta) in candidateSlot.Candidates)
                routeSingleProbes.Add((candidateSlot.Slot, tile, delta));
        routeSingleProbes.Sort(static (a, b) => a.Delta != b.Delta ? a.Delta.CompareTo(b.Delta) :
            a.Slot != b.Slot ? a.Slot.CompareTo(b.Slot) : a.Tile.CompareTo(b.Tile));
        if (routeSingleProbes.Count > MaxRouteSingleProbes)
            routeSingleProbes.RemoveRange(MaxRouteSingleProbes, routeSingleProbes.Count - MaxRouteSingleProbes);

        for (int i = 0; i < routeSingleProbes.Count && routeSearchEvaluations < MaxRouteSearchEvaluations; i++)
        {
            (int slot, int tile, _) = routeSingleProbes[i];
            int[] trialSites = (int[])pairBaseSites.Clone();
            trialSites[slot] = tile;
            var trial = ProjectRouteSites(trialSites);
            routeSingleEvaluations++;
            int routeSlotIndex = routeSlots.FindIndex(candidateSlot => candidateSlot.Slot == slot);
            routeSlots[routeSlotIndex] = BetterRouteSlot(routeSlots[routeSlotIndex], trial.ClaimedWeight, trial.FrontierConnectionWeight);
            UpdateRouteBest(trial.ClaimedWeight, trial.FrontierConnectionWeight);
            if (RouteMeetsTargets(trial.ClaimedWeight, trial.FrontierConnectionWeight)) break;
        }

        if (!RouteMeetsTargets(routeBestClaimedWeight, routeBestFrontierConnectionWeight))
        {
            var pairSlots = routeSlots.Where(candidateSlot => candidateSlot.BestPath != int.MaxValue)
                .OrderBy(candidateSlot => candidateSlot.BestPath).ThenBy(candidateSlot => candidateSlot.BestClaimed)
                .ThenBy(candidateSlot => candidateSlot.Slot).Take(10).ToArray();
            for (int firstIndex = 0; firstIndex < pairSlots.Length && routeSearchEvaluations < MaxRouteSearchEvaluations; firstIndex++)
            for (int secondIndex = firstIndex + 1; secondIndex < pairSlots.Length && routeSearchEvaluations < MaxRouteSearchEvaluations; secondIndex++)
            {
                var first = pairSlots[firstIndex];
                var second = pairSlots[secondIndex];
                foreach ((int firstTile, _) in first.Candidates)
                foreach ((int secondTile, _) in second.Candidates)
                {
                    if (routeSearchEvaluations >= MaxRouteSearchEvaluations) break;
                    if (firstTile == secondTile && slots[first.Slot].Settlement == slots[second.Slot].Settlement) continue;
                    int[] trialSites = (int[])pairBaseSites.Clone();
                    trialSites[first.Slot] = firstTile;
                    trialSites[second.Slot] = secondTile;
                    if (HasDuplicateParentCenters(trialSites)) continue;
                    var trial = ProjectRouteSites(trialSites);
                    routePairEvaluations++;
                    UpdateRouteBest(trial.ClaimedWeight, trial.FrontierConnectionWeight);
                    if (RouteMeetsTargets(trial.ClaimedWeight, trial.FrontierConnectionWeight)) break;
                }
                if (RouteMeetsTargets(routeBestClaimedWeight, routeBestFrontierConnectionWeight)) break;
            }
        }

        // Search at most two route-support camps together. Remaining support camps stay at their legal baseline sites.
        var supportSlots = new List<int>();
        for (int i = 0; i < protectedSlots.Length; i++) if (protectedSlots[i]) supportSlots.Add(i);
        if (supportSlots.Count > 2) supportSlots.RemoveRange(2, supportSlots.Count - 2);
        var supportCandidates = new List<(int Tile, int Delta)>[supportSlots.Count];
        for (int i = 0; i < supportSlots.Count; i++)
            supportCandidates[i] = LegalCampCandidates(supportSlots[i], pairBaseSites,
                baseline.FrontierPath, routeOnly: true, MaxSupportCandidatesPerSlot);

        if (supportSlots.Count == 1)
        {
            int slot = supportSlots[0];
            foreach ((int tile, _) in supportCandidates[0])
            {
                if (searchEvaluations >= MaxSearchEvaluations) break;
                int[] trialSites = (int[])pairBaseSites.Clone();
                trialSites[slot] = tile;
                EvaluateSupportPair(trialSites);
            }
        }
        else if (supportSlots.Count >= 2)
        {
            int first = supportSlots[0], second = supportSlots[1];
            for (int firstCandidate = 0; firstCandidate < supportCandidates[0].Count; firstCandidate++)
            {
                if (searchEvaluations >= MaxSearchEvaluations) break;
                int firstTile = supportCandidates[0][firstCandidate].Tile;
                foreach ((int secondTile, _) in supportCandidates[1])
                {
                    if (searchEvaluations >= MaxSearchEvaluations) break;
                    if (firstTile == secondTile && slots[first].Settlement == slots[second].Settlement) continue;
                    int[] trialSites = (int[])pairBaseSites.Clone();
                    trialSites[first] = firstTile;
                    trialSites[second] = secondTile;
                    EvaluateSupportPair(trialSites);
                }
            }
        }

        // Use exact local ownership deltas to screen legal moves, then spend whole-map projections only on the best
        // candidates. Recompute after each accepted move because camp claims overlap.
        while (searchEvaluations < MaxSearchEvaluations &&
            (bestProjection.ClaimedWeight > landCap || !PathIsAcceptable(bestProjection.FrontierConnectionWeight)))
        {
            List<(int Slot, int Tile, int Delta)> moves = RankedLocalMoves(bestSites, protectedSlots);
            if (moves.Count == 0) break;
            bool found = false;
            int[]? chosenSites = null;
            (int ClaimedWeight, int FrontierConnectionWeight) chosenProjection = bestProjection;
            int candidatesThisPass = Math.Min(MaxFullMovesPerPass, moves.Count);
            for (int i = 0; i < candidatesThisPass && searchEvaluations < MaxSearchEvaluations; i++)
            {
                (int slot, int tile, _) = moves[i];
                int[] trialSites = (int[])bestSites.Clone();
                trialSites[slot] = tile;
                var trial = ProjectSites(trialSites);
                if (!PathIsAcceptable(trial.FrontierConnectionWeight) ||
                    trial.ClaimedWeight >= bestProjection.ClaimedWeight)
                    continue;
                if (!found || trial.ClaimedWeight < chosenProjection.ClaimedWeight ||
                    trial.ClaimedWeight == chosenProjection.ClaimedWeight &&
                        trial.FrontierConnectionWeight < chosenProjection.FrontierConnectionWeight)
                {
                    found = true;
                    chosenSites = trialSites;
                    chosenProjection = trial;
                }
            }
            if (!found || chosenSites is null) break;
            bestSites = chosenSites;
            bestProjection = chosenProjection;
            optimizedMoves++;
        }

        // Greedy single moves can stop at a local minimum when two overlapping camp changes are jointly useful.
        // Rank those pairs by exact local ownership delta, then check final land and frontier with the whole-map projector.
        while (searchEvaluations < MaxSearchEvaluations &&
            (bestProjection.ClaimedWeight > landCap || !PathIsAcceptable(bestProjection.FrontierConnectionWeight)))
        {
            List<(int FirstSlot, int FirstTile, int SecondSlot, int SecondTile, int Delta)> movePairs =
                RankedLocalMovePairs(bestSites, protectedSlots);
            if (movePairs.Count == 0) break;
            bool found = false;
            int[]? chosenSites = null;
            (int ClaimedWeight, int FrontierConnectionWeight) chosenProjection = bestProjection;
            foreach ((int firstSlot, int firstTile, int secondSlot, int secondTile, _) in movePairs)
            {
                if (searchEvaluations >= MaxSearchEvaluations) break;
                int[] trialSites = (int[])bestSites.Clone();
                trialSites[firstSlot] = firstTile;
                trialSites[secondSlot] = secondTile;
                var trial = ProjectSites(trialSites);
                coupledPairEvaluations++;
                if (!PathIsAcceptable(trial.FrontierConnectionWeight) ||
                    trial.ClaimedWeight >= bestProjection.ClaimedWeight)
                    continue;
                if (!found || trial.ClaimedWeight < chosenProjection.ClaimedWeight ||
                    trial.ClaimedWeight == chosenProjection.ClaimedWeight &&
                        trial.FrontierConnectionWeight < chosenProjection.FrontierConnectionWeight)
                {
                    found = true;
                    chosenSites = trialSites;
                    chosenProjection = trial;
                }
                // Pair candidates are ordered by their exact local claimed-weight delta, which equals the
                // whole-map claimed-weight delta for the affected disks. The first passing target is sufficient.
                if (trial.ClaimedWeight <= landCap) break;
            }
            if (!found || chosenSites is null) break;
            bestSites = chosenSites;
            bestProjection = chosenProjection;
            optimizedPairs++;
            if (bestProjection.ClaimedWeight <= landCap &&
                bestProjection.FrontierConnectionWeight >= 0 && bestProjection.FrontierConnectionWeight <= 600)
                break;
        }

        int changedSites = 0;
        for (int s = 0; s < _sCount; s++)
        {
            List<int>? previous = originalSites[s];
            if (previous is null) continue;
            List<int> replacement = compactSites[s] ?? new List<int>();
            previous.Sort();
            replacement.Sort();
            int common = Math.Min(previous.Count, replacement.Count);
            for (int i = 0; i < common; i++) if (previous[i] != replacement[i]) changedSites++;
            changedSites += Math.Abs(previous.Count - replacement.Count);
        }
        int searchChangedSites = 0;
        for (int i = 0; i < slots.Count; i++)
            if (bestSites[i] != slots[i].OriginalTile) searchChangedSites++;
        return (baseline.ClaimedWeight, compact.ClaimedWeight, baseline.FrontierConnectionWeight,
            compact.FrontierConnectionWeight, baselineSeasonalCamps.Count, compactSeasonalCamps.Count, changedSites,
            snapshotLegalOriginalSites, protectedProjection.ClaimedWeight, protectedProjection.FrontierConnectionWeight,
            protectedCampSites, bestProjection.ClaimedWeight, bestProjection.FrontierConnectionWeight,
            searchChangedSites, supportSlots.Count, supportPairEvaluations, optimizedMoves,
            coupledPairEvaluations, optimizedPairs, searchEvaluations,
            bestProjection.ClaimedWeight <= landCap && bestProjection.FrontierConnectionWeight >= 0 &&
                bestProjection.FrontierConnectionWeight <= 600, routeSlots.Count, routeSingleEvaluations,
            routePairEvaluations, routeBestClaimedWeight, routeBestFrontierConnectionWeight,
            RouteMeetsTargets(routeBestClaimedWeight, routeBestFrontierConnectionWeight));

        bool RouteMeetsTargets(int claimedWeight, int frontierWeight)
            => claimedWeight <= landCap && frontierWeight == 0;

        void UpdateRouteBest(int claimedWeight, int frontierWeight)
        {
            if (frontierWeight < routeBestFrontierConnectionWeight ||
                frontierWeight == routeBestFrontierConnectionWeight && claimedWeight < routeBestClaimedWeight)
            {
                routeBestClaimedWeight = claimedWeight;
                routeBestFrontierConnectionWeight = frontierWeight;
            }
        }

        (int ClaimedWeight, int FrontierConnectionWeight) ProjectRouteSites(IReadOnlyList<int> campSites)
        {
            routeSearchEvaluations++;
            var camps = new List<ClaimSource>(campSites.Count + miningCamps.Count);
            for (int i = 0; i < slots.Count; i++)
                camps.Add(new ClaimSource(slots[i].Civ, campSites[i], Territory.CampRadius, slots[i].Emission));
            camps.AddRange(miningCamps);
            var projection = _territory.ProjectedClaimedWeightAndFrontierCost(settlements, camps, civA, civB);
            return (projection.ClaimedWeight, projection.FrontierConnectionWeight);
        }

        static (int Slot, List<(int Tile, int Delta)> Candidates, int BestClaimed, int BestPath) BetterRouteSlot(
            (int Slot, List<(int Tile, int Delta)> Candidates, int BestClaimed, int BestPath) current,
            int claimed, int path)
            => path < current.BestPath || path == current.BestPath && claimed < current.BestClaimed
                ? (current.Slot, current.Candidates, claimed, path)
                : current;

        (int ClaimedWeight, int FrontierConnectionWeight) ProjectSites(IReadOnlyList<int> campSites)
        {
            if (searchEvaluations >= MaxSearchEvaluations)
                return (int.MaxValue, int.MaxValue);
            searchEvaluations++;
            var camps = new List<ClaimSource>(campSites.Count + miningCamps.Count);
            for (int i = 0; i < slots.Count; i++)
                camps.Add(new ClaimSource(slots[i].Civ, campSites[i], Territory.CampRadius, slots[i].Emission));
            camps.AddRange(miningCamps);
            var projection = _territory.ProjectedClaimedWeightAndFrontierCost(settlements, camps, civA, civB);
            return (projection.ClaimedWeight, projection.FrontierConnectionWeight);
        }

        void EvaluateSupportPair(int[] trialSites)
        {
            var trial = ProjectSites(trialSites);
            supportPairEvaluations++;
            if (!PathIsAcceptable(trial.FrontierConnectionWeight)) return;
            if (trial.ClaimedWeight < bestProjection.ClaimedWeight ||
                trial.ClaimedWeight == bestProjection.ClaimedWeight &&
                    trial.FrontierConnectionWeight < bestProjection.FrontierConnectionWeight)
            {
                bestSites = trialSites;
                bestProjection = trial;
            }
        }

        List<(int Tile, int Delta)> LegalCampCandidates(int slotIndex, IReadOnlyList<int> currentSites,
            IReadOnlyList<int> route, bool routeOnly, int limit)
        {
            var candidates = new List<(int Tile, int Delta)>();
            var rivals = RivalSettlements(slots[slotIndex].Civ);
            int settlement = slots[slotIndex].Settlement;
            int radius = _eraRadius[Math.Min(_research.Era(slots[slotIndex].Civ), _eraRadius.Length - 1)];
            var camps = CampSources(currentSites);
            for (int tile = 0; tile < _territory.TileCount; tile++)
            {
                if (!CanUseCampSite(slotIndex, tile, currentSites, settlement, radius, rivals) ||
                    routeOnly && !CampTouchesPath(tile, route)) continue;
                int delta = _territory.ProjectedCampMoveClaimedWeightDelta(settlements, camps, slotIndex, tile);
                candidates.Add((tile, delta));
            }
            candidates.Sort(static (a, b) => a.Delta != b.Delta ? a.Delta.CompareTo(b.Delta) : a.Tile.CompareTo(b.Tile));
            int currentTile = currentSites[slotIndex];
            int currentIndex = candidates.FindIndex(candidate => candidate.Tile == currentTile);
            (int Tile, int Delta)? currentCandidate = currentIndex >= 0 ? candidates[currentIndex] : null;
            if (candidates.Count > limit) candidates.RemoveRange(limit, candidates.Count - limit);
            if (currentCandidate is { } retained && !candidates.Exists(candidate => candidate.Tile == currentTile))
            {
                if (candidates.Count == limit && candidates.Count > 0) candidates.RemoveAt(candidates.Count - 1);
                candidates.Add(retained);
                candidates.Sort(static (a, b) => a.Delta != b.Delta ? a.Delta.CompareTo(b.Delta) : a.Tile.CompareTo(b.Tile));
            }
            return candidates;
        }

        List<(int Slot, int Tile, int Delta)> RankedLocalMoves(IReadOnlyList<int> currentSites,
            IReadOnlyList<bool> protectedCampSlots)
        {
            var moves = new List<(int Slot, int Tile, int Delta)>();
            for (int slot = 0; slot < slots.Count; slot++)
            {
                if (protectedCampSlots[slot]) continue;
                var candidates = LegalCampCandidates(slot, currentSites, Array.Empty<int>(), routeOnly: false, limit: 4);
                foreach ((int tile, int delta) in candidates)
                {
                    if (tile == currentSites[slot] || delta >= 0) continue;
                    moves.Add((slot, tile, delta));
                }
            }
            moves.Sort(static (a, b) => a.Delta != b.Delta ? a.Delta.CompareTo(b.Delta) :
                a.Slot != b.Slot ? a.Slot.CompareTo(b.Slot) : a.Tile.CompareTo(b.Tile));
            return moves;
        }

        List<(int FirstSlot, int FirstTile, int SecondSlot, int SecondTile, int Delta)> RankedLocalMovePairs(
            IReadOnlyList<int> currentSites, IReadOnlyList<bool> protectedCampSlots)
        {
            var options = new List<(int Tile, int Delta)>[slots.Count];
            for (int slot = 0; slot < slots.Count; slot++)
            {
                List<(int Tile, int Delta)> candidates = LegalCampCandidates(slot, currentSites,
                    baseline.FrontierPath, routeOnly: protectedCampSlots[slot], limit: 4);
                options[slot] = new List<(int Tile, int Delta)>(3);
                foreach ((int tile, int delta) in candidates)
                {
                    if (tile == currentSites[slot]) continue;
                    options[slot].Add((tile, delta));
                    if (options[slot].Count == 3) break;
                }
            }

            var camps = CampSources(currentSites);
            var pairs = new List<(int FirstSlot, int FirstTile, int SecondSlot, int SecondTile, int Delta)>();
            for (int firstSlot = 0; firstSlot < slots.Count; firstSlot++)
            {
                for (int secondSlot = firstSlot + 1; secondSlot < slots.Count; secondSlot++)
                {
                    if (options[firstSlot].Count == 0 || options[secondSlot].Count == 0) continue;
                    bool sameParent = slots[firstSlot].Settlement == slots[secondSlot].Settlement;
                    foreach ((int firstTile, _) in options[firstSlot])
                    foreach ((int secondTile, _) in options[secondSlot])
                    {
                        if (firstTile == secondTile && sameParent) continue;
                        var trialSites = new int[currentSites.Count];
                        for (int i = 0; i < currentSites.Count; i++) trialSites[i] = currentSites[i];
                        trialSites[firstSlot] = firstTile;
                        trialSites[secondSlot] = secondTile;
                        if (HasDuplicateParentCenters(trialSites)) continue;
                        bool disksOverlap = CampMoveFootprintsOverlap(firstSlot, firstTile, secondSlot, secondTile, currentSites);
                        bool bothTouchRoute = CampTouchesPath(firstTile, baseline.FrontierPath) &&
                            CampTouchesPath(secondTile, baseline.FrontierPath);
                        if (!sameParent && !disksOverlap && !bothTouchRoute) continue;

                        int delta = _territory.ProjectedCampMovesClaimedWeightDelta(settlements, camps,
                            firstSlot, firstTile, secondSlot, secondTile);
                        if (delta < 0)
                            pairs.Add((firstSlot, firstTile, secondSlot, secondTile, delta));
                    }
                }
            }
            pairs.Sort(static (a, b) => a.Delta != b.Delta ? a.Delta.CompareTo(b.Delta) :
                a.FirstSlot != b.FirstSlot ? a.FirstSlot.CompareTo(b.FirstSlot) :
                a.SecondSlot != b.SecondSlot ? a.SecondSlot.CompareTo(b.SecondSlot) :
                a.FirstTile != b.FirstTile ? a.FirstTile.CompareTo(b.FirstTile) : a.SecondTile.CompareTo(b.SecondTile));
            return pairs;
        }

        bool HasDuplicateParentCenters(IReadOnlyList<int> sites)
        {
            for (int i = 0; i < slots.Count; i++)
            for (int j = i + 1; j < slots.Count; j++)
                if (slots[i].Settlement == slots[j].Settlement && sites[i] == sites[j]) return true;
            return false;
        }

        bool CampMoveFootprintsOverlap(int firstSlot, int firstTile, int secondSlot, int secondTile,
            IReadOnlyList<int> currentSites)
        {
            int firstOld = currentSites[firstSlot], secondOld = currentSites[secondSlot];
            int maxCenterDistance = Territory.CampRadius * 2;
            return HexGrid.Distance(firstOld, secondOld, _territory.Width) <= maxCenterDistance ||
                HexGrid.Distance(firstOld, secondTile, _territory.Width) <= maxCenterDistance ||
                HexGrid.Distance(firstTile, secondOld, _territory.Width) <= maxCenterDistance ||
                HexGrid.Distance(firstTile, secondTile, _territory.Width) <= maxCenterDistance;
        }

        bool CanUseCampSite(int slotIndex, int tile, IReadOnlyList<int> currentSites, int settlement,
            int radius, IReadOnlyList<ClaimSource> rivals)
        {
            if (!_territory.IsCampSiteLegal(slots[slotIndex].Civ, _sTile[settlement], tile, radius, rivals)) return false;
            for (int other = 0; other < slots.Count; other++)
                if (other != slotIndex && slots[other].Settlement == settlement && currentSites[other] == tile) return false;
            return true;
        }

        bool CampTouchesPath(int center, IReadOnlyList<int> path)
        {
            foreach (int tile in path)
                if (HexGrid.Distance(center, tile, _territory.Width) <= Territory.CampRadius) return true;
            return false;
        }

        List<ClaimSource> CampSources(IReadOnlyList<int> sites)
        {
            var camps = new List<ClaimSource>(sites.Count + miningCamps.Count);
            for (int i = 0; i < slots.Count; i++)
                camps.Add(new ClaimSource(slots[i].Civ, sites[i], Territory.CampRadius, slots[i].Emission));
            camps.AddRange(miningCamps);
            return camps;
        }

        List<ClaimSource> RivalSettlements(int civ)
        {
            var rivals = new List<ClaimSource>();
            for (int settlement = 0; settlement < _sCount; settlement++)
            {
                if (_free[settlement] || _sCiv[settlement] == civ) continue;
                rivals.Add(new ClaimSource(_sCiv[settlement], _sTile[settlement],
                    _eraRadius[Math.Min(_research.Era(_sCiv[settlement]), _eraRadius.Length - 1)], Fix64.Zero));
            }
            return rivals;
        }
    }

    private (int SupportedTiles, int UnsupportedTiles, int CorridorWeight) AddSeasonalCampTrailClaims(
        IReadOnlyList<ClaimSource> settlements, IReadOnlyList<ClaimSource> seasonalCamps, int supportRadius,
        int civA, int civB, List<ClaimSource> trailClaims)
    {
        var settlementProjection = _territory.ProjectedClaimedWeightAndFrontierCost(
            settlements, Array.Empty<ClaimSource>(), civA, civB);
        int[] corridor = settlementProjection.FrontierUnownedPath;
        int supported = 0, unsupported = 0, corridorWeight = 0;
        int firstHalf = (corridor.Length + 1) / 2;
        for (int i = 0; i < corridor.Length; i++)
        {
            int tile = corridor[i];
            corridorWeight += _territory.TileAt(tile).HabitableWeight;
            int civ = i < firstHalf ? civA : civB;
            int liveOwner = _territory.OwnerOf(tile);
            if (liveOwner >= 0 && liveOwner != civ) { unsupported++; continue; }
            ClaimSource nearest = default;
            int nearestDistance = int.MaxValue;
            foreach (ClaimSource camp in seasonalCamps)
            {
                if (camp.Civ != civ) continue;
                int campOwner = _territory.OwnerOf(camp.Tile);
                if (campOwner >= 0 && campOwner != civ) continue;
                int distance = HexGrid.Distance(tile, camp.Tile, _width);
                if (distance > supportRadius || distance > nearestDistance) continue;
                if (distance == nearestDistance && nearest.Tile <= camp.Tile) continue;
                nearest = camp;
                nearestDistance = distance;
            }
            if (nearestDistance == int.MaxValue) { unsupported++; continue; }
            supported++;
            trailClaims.Add(new ClaimSource(civ, tile, 0, nearest.Emission));
        }
        return (supported, unsupported, corridorWeight);
    }

    private void UpdateTerritory()
    {
        var settlements = new List<ClaimSource>();
        var camps = new List<ClaimSource>();
        BuildTerritoryClaimSources(settlements, camps);
        _territory.Update(settlements, camps);
    }

    private void BuildTerritoryClaimSources(List<ClaimSource> settlements, List<ClaimSource> camps)
    {
        BuildSettlementClaimSources(settlements);
        BuildSeasonalCampClaimSources(camps);
        BuildMiningCampClaimSources(camps);
    }

    private void BuildTerritoryClaimSources(List<ClaimSource> settlements, List<ClaimSource> seasonalCamps,
        List<ClaimSource> miningCamps)
    {
        BuildSettlementClaimSources(settlements);
        BuildSeasonalCampClaimSources(seasonalCamps);
        BuildMiningCampClaimSources(miningCamps);
    }

    private void BuildSettlementClaimSources(List<ClaimSource> settlements)
    {
        for (int s = 0; s < _sCount; s++)
        {
            if (_free[s]) continue;
            int civ = _sCiv[s];
            // Towns claim radius 5, Cities 6, a Palace capital ×1.25, a City's hinterland ring 7 at half (docs/MVP/22 §8.1, §11).
            int eraRadius = _eraRadius[Math.Min(_research.Era(civ), _eraRadius.Length - 1)];
            Fix64 emission = EmissionOf(s);
            Fix64 mult = _economy.ClaimMultiplier(s);
            // A village founded by Decree claims ×1.5 for two years (TER-05, docs/MVP/22 §4.3).
            if (_foundBoost.Count > 0) mult *= FoundBoost(s);
            settlements.Add(new ClaimSource(civ, _sTile[s], _economy.ClaimRadius(s, eraRadius), mult == Fix64.One ? emission : emission * mult));
            (int ring, Fix64 share) = _economy.Hinterland(s);
            if (ring > 0) settlements.Add(new ClaimSource(civ, _sTile[s], ring, emission * share));
            // A totem claims +0.3 around its camp (BEL-02, radius 2) and a shrine +0.5 (BEL-05, radius 3): absolute emissions, added to the settlement's own (docs/MVP/29).
            if (_totemKind >= 0 && _economy.StructureCount(s, _totemKind) > 0) settlements.Add(new ClaimSource(civ, _sTile[s], 2, TotemClaim));
            if (_shrineKind >= 0 && _economy.StructureCount(s, _shrineKind) > 0) settlements.Add(new ClaimSource(civ, _sTile[s], 3, ShrineClaim));
            // Paved roads (TRN-07): the linked town's own claim is 10% stronger on the tiles of its road, where they lie within its radius.
            if (_economy.IronChain)
            {
                var road = new List<int>();
                _economy.RoadClaimTiles(s, road);
                if (road.Count > 0)
                {
                    int radius = _economy.ClaimRadius(s, eraRadius);
                    foreach (int tile in road)
                    {
                        int d = HexGrid.Distance(_sTile[s], tile, _width);
                        Fix64 traveledBonus = _economy.FiefChain ? PilgrimageClaimBonusAt(civ, tile) : Fix64.Zero;
                        if (d <= radius) settlements.Add(new ClaimSource(civ, tile, 0, emission * (RoadClaimBonus + traveledBonus) * Fix64.FromInt(radius + 1 - d) / (radius + 1)));
                    }
                }
            }
            // A foreign faith spreading here adds a little claim pressure for the faith's civilization around the town (BEL-09), never a transfer of the town.
            if (_economy.IronChain)
                for (int faith = 0; faith < _civs; faith++)
                    if (faith != civ && _economy.FaithClaimShare(s, faith, _season) is { } pressure && pressure > Fix64.Zero)
                        settlements.Add(new ClaimSource(faith, _sTile[s], _economy.ClaimRadius(s, eraRadius), emission * pressure));
        }
    }

    private void BuildSeasonalCampClaimSources(List<ClaimSource> camps)
    {
        // Markers (TER-03) are cairns at a settlement's camps: each of the first camps of a settlement, in camp order, claims 30% stronger, one per marker; a settlement
        // with markers and no camp claims the same extra from home (docs/MVP/29).
        int[] markersLeft = _markerKind >= 0 ? new int[_sCount] : Array.Empty<int>();
        int[] campsOf = _markerKind >= 0 ? new int[_sCount] : Array.Empty<int>();
        if (_markerKind >= 0)
            for (int s = 0; s < _sCount; s++) if (!_free[s]) markersLeft[s] = _economy.StructureCount(s, _markerKind);
        foreach ((int tile, int settlement, int civ) in _camps)
        {
            if (settlement >= _sCount || _free[settlement] || _sCiv[settlement] != civ) continue;
            // A band's seasonal camp claims at half its emission, three quarters with Camp Circuits (07b §9.4).
            Fix64 share = _research.IsDone(civ, _p.Ter02) ? Fix64.FromRatio(3, 4) : Fix64.Half;
            Fix64 emission = EmissionOf(settlement) * share;
            if (_markerKind >= 0)
            {
                campsOf[settlement]++;
                if (markersLeft[settlement] > 0) { markersLeft[settlement]--; emission *= MarkerClaimMult; }
            }
            camps.Add(new ClaimSource(civ, tile, Territory.CampRadius, emission));
        }
        if (_markerKind < 0) return;
        for (int s = 0; s < _sCount; s++)
        {
            if (_free[s] || campsOf[s] > 0 || markersLeft[s] <= 0) continue;
            int civ = _sCiv[s];
            Fix64 share = _research.IsDone(civ, _p.Ter02) ? Fix64.FromRatio(3, 4) : Fix64.Half;
            for (int k = 0; k < markersLeft[s]; k++) camps.Add(new ClaimSource(civ, _sTile[s], Territory.CampRadius, EmissionOf(s) * share * (MarkerClaimMult - Fix64.One)));
        }
    }

    // Structure kinds of the early unlocks (docs/MVP/29), resolved once; -1 when the content does not name them.
    private static readonly int _totemKind = LivingEconomyModel.StructureIndex("totem"), _markerKind = LivingEconomyModel.StructureIndex("marker"),
        _shrineKind = LivingEconomyModel.StructureIndex("shrine"), _signalPostKind = LivingEconomyModel.StructureIndex("signal_post");

    /// <summary>Claim emission of a totem (BEL-02 +0.3, radius 2), of a shrine (BEL-05 +0.5, radius 3), and a marker's camp multiplier (TER-03 +30%).</summary>
    private static readonly Fix64 TotemClaim = Fix64.FromRatio(3, 10), ShrineClaim = Fix64.Half, MarkerClaimMult = Fix64.FromRatio(13, 10);

    /// <summary>Tiles within which a signal post raises the alarm of its civilization's settlements (COM-04: 20 tiles).</summary>
    private const int SignalReach = 20;

    private bool SignalPostNear(int settlement, int civ)
    {
        if (_signalPostKind < 0) return false;
        for (int other = 0; other < _sCount; other++)
            if (_sCiv[other] == civ && !_free[other] && _economy.StructureCount(other, _signalPostKind) > 0 &&
                HexGrid.Distance(_sTile[settlement], _sTile[other], _width) <= SignalReach) return true;
        return false;
    }

    private void BuildMiningCampClaimSources(List<ClaimSource> camps)
    {
        // Mining camps claim radius 1 (2 with TER-06) at 75% of a six-person band's emission (docs/MVP/22 §5.2).
        for (int i = 0; i < _economy.MiningCampCount; i++)
        {
            MiningCampView camp = _economy.MiningCamp(i);
            if (camp.ParentSettlementIndex >= _sCount || _free[camp.ParentSettlementIndex]) continue;
            camps.Add(new ClaimSource(camp.Civilization, camp.Tile, camp.ClaimRadius, camp.ClaimEmission));
        }
    }

    // ---- contact --------------------------------------------------------------------------

    private List<int> PresencePoints(int civ)
    {
        var points = new List<int>();
        for (int s = 0; s < _sCount; s++) if (_sCiv[s] == civ && !_free[s]) points.Add(_sTile[s]);
        // Figures range out from their settlements (13 §2.2); seasonal camps claim land but are not where scouts start.
        return points;
    }

    /// <summary>
    /// Walking distance between the nearest settlements of two civilizations in terrain-weighted tiles (forest 1.5, wetland
    /// 2, mountain 4: the same cost the start pairs are placed by, docs/MVP/12 §9.3), searched no further than
    /// <paramref name="limit"/> tiles. int.MaxValue when out of range.
    /// </summary>
    private int WalkingTilesBetween(int a, int b, int limit)
    {
        WorldTile[] tiles = _tileArray;
        int best = int.MaxValue;
        var targets = PresencePoints(b);
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] != a || _free[s]) continue;
            int[] cost = HexGrid.WalkingCostsFrom(tiles, _width, _height, _sTile[s], limit * 10);
            foreach (int tile in targets)
                if (cost[tile] != int.MaxValue) best = Math.Min(best, (cost[tile] + 9) / 10);
        }
        return best;
    }

    private int[] MultiSourceDistances(List<int> sources)
    {
        int[] distance = new int[_passable.Length];
        Array.Fill(distance, int.MaxValue);
        int[] queue = new int[_passable.Length];
        int head = 0, tail = 0;
        foreach (int source in sources)
            if (_passable[source] && distance[source] != 0) { distance[source] = 0; queue[tail++] = source; }
        Span<int> neighbors = stackalloc int[6];
        while (head < tail)
        {
            int tile = queue[head++];
            int count = HexGrid.Neighbors(tile, _width, _height, neighbors);
            for (int n = 0; n < count; n++)
            {
                int next = neighbors[n];
                if (!_passable[next] || distance[next] != int.MaxValue) continue;
                distance[next] = distance[tile] + 1;
                queue[tail++] = next;
            }
        }
        return distance;
    }

    private void DetectContacts()
    {
        for (int a = 0; a < _civs; a++)
            for (int b = a + 1; b < _civs; b++)
            {
                if (_dip.Contacted(a, b)) continue;
                if (_gentleStart && (a == 0 || b == 0) && _research.Era(0) < 1) continue;
                // Reach is counted in the terrain-weighted tiles the start pairs are placed by, with a tenth added for trails.
                int sight = (ReachOf(a) + ReachOf(b)) * 11 / 10;
                int d = WalkingTilesBetween(a, b, sight + 3);
                if (d == int.MaxValue && (CanSail(a) || CanSail(b))) d = SailTilesBetween(a, b, sight + 3);
                Trace?.Invoke($"season {_season}: civ{a}-civ{b} walking {d} sight {sight} eraA {_research.Era(a)}");
                if (d == int.MaxValue) continue;
                if (!_dip.Aware(a, b) && d <= sight + 3)
                {
                    _dip.MarkAware(a, b);
                    _events.Add(new PoliticsEvent(_tick, (byte)a, PoliticsEventKind.Aware, b, d, 0));
                    _events.Add(new PoliticsEvent(_tick, (byte)b, PoliticsEventKind.Aware, a, d, 0));
                }
                if (d <= sight + 2) MakeContact(a, b);
            }
    }

    private ContactModifiers ModifiersFor(int civ, int other)
    {
        Posture posture = (Posture)_posture[civ];
        bool hungry = false;
        for (int s = 0; s < _sCount; s++)
            if (_sCiv[s] == civ && !_free[s] && _economy.SettlementLite(s).LastFoodSecurity < Fix64.One) { hungry = true; break; }
        return new ContactModifiers(
            _research.IsDone(civ, _p.Dip01), _research.IsDone(civ, _p.Trd01), _research.IsDone(civ, _p.Com02),
            posture == Posture.Prosper, posture == Posture.Raid, hungry,
            PopulationOf(other) * 2 < PopulationOf(civ), _dip.Reputation(other));
    }

    private int PopulationOf(int civ)
    {
        int total = 0;
        for (int s = 0; s < _sCount; s++) if (_sCiv[s] == civ && !_free[s]) total += _sPop[s];
        return total;
    }

    private void MakeContact(int a, int b)
    {
        if (_dip.Contacted(a, b)) return;
        _dip.MarkContacted(a, b);
        Pcg32 rollA = Pcg32.ForStream(_seed, ContactStream, (ulong)(a * 16 + b), _season);
        Pcg32 rollB = Pcg32.ForStream(_seed, ContactStream, (ulong)(b * 16 + a), _season);
        Stance stanceA = FirstContact.Roll(ModifiersFor(a, b), ref rollA);
        Stance stanceB = FirstContact.Roll(ModifiersFor(b, a), ref rollB);
        (bool violence, int delta) = FirstContact.Combine(stanceA, stanceB);
        _dip.Set(a, b, delta);
        _events.Add(new PoliticsEvent(_tick, (byte)a, PoliticsEventKind.Contact, b, (int)stanceA, (int)stanceB));
        _events.Add(new PoliticsEvent(_tick, (byte)b, PoliticsEventKind.Contact, a, (int)stanceB, (int)stanceA));
        _research.RecordContact(a, b);
        if (violence) Skirmish(a, b);
    }

    /// <summary>First blood between the meeting parties (13 §3.1): two small parties fight until one breaks.</summary>
    /// <summary>A fighter rebuilt from a stored id and strength (an expedition, a siege, an occupation), steadying its group if the person is a living Legend.</summary>
    private Fighter FighterOf(long id, Fix64 strength) => new Fighter(id, strength) { Steady = Legends is not null && Legends.IsLivingLegend(id) };

    /// <summary>The Legend system, when the match has one (set by the match; not state). Battles tell it who won them (docs/MVP/40 §3).</summary>
    internal CivSim.Sim.Legends.LegendSystem? Legends { get; set; }

    /// <summary>
    /// A battle's victors score the Battle deed: every survivor of the winning side, and the strongest of them more. Only a real fight counts (there were fighters on both sides and
    /// somebody fell or was hurt), so an undefended settlement taken without a blow earns nothing. <paramref name="first"/> is the side the result calls the attacker.
    /// </summary>
    internal void NoteBattleDeeds(IReadOnlyList<Fighter> first, IReadOnlyList<Fighter> second, BattleResult r, int place)
    {
        if (Legends is null || r.Winner == BattleWinner.StandOff || first.Count == 0 || second.Count == 0) return;
        if (r.AttackerDead.Count + r.AttackerWounded.Count + r.DefenderDead.Count + r.DefenderWounded.Count == 0) return;
        bool firstWon = r.Winner == BattleWinner.Attacker;
        IReadOnlyList<Fighter> winners = firstWon ? first : second;
        List<long> dead = firstWon ? r.AttackerDead : r.DefenderDead;
        long best = -1;
        Fix64 bestStrength = Fix64.Zero;
        foreach (Fighter f in winners)
        {
            if (dead.Contains(f.Id)) continue;
            Legends.NoteDeed(f.Id, CivSim.Sim.Legends.LegendDeed.Battle, CivSim.Sim.Legends.LegendSystem.BattlePoints, place);
            if (best < 0 || f.Strength > bestStrength) { best = f.Id; bestStrength = f.Strength; }
        }
        if (best >= 0) Legends.NoteDeed(best, CivSim.Sim.Legends.LegendDeed.Battle, CivSim.Sim.Legends.LegendSystem.BattleBestBonus, place);
    }

    private void Skirmish(int a, int b)
    {
        int sa = NearestSettlement(a, b), sb = NearestSettlement(b, a);
        if (sa < 0 || sb < 0) return;
        List<Fighter> partyA = PickParty(sa, a, 4, attacking: true, out _);
        List<Fighter> partyB = PickParty(sb, b, 4, attacking: true, out _);
        if (partyA.Count == 0 || partyB.Count == 0) return;
        var setup = new BattleSetup(Fix64.One, Fix64.One, false, Fix64.FromRatio(4, 10), Fix64.FromRatio(4, 10), 6, false);
        BattleResult r = Combat.Fight(partyA, partyB, setup, _seed, SkirmishStream ^ (ulong)(a * 16 + b) ^ (ulong)_season);
        ApplyCasualties(r.AttackerDead, r.AttackerWounded, "skirmish");
        ApplyCasualties(r.DefenderDead, r.DefenderWounded, "skirmish");
        NoteBattleDeeds(partyA, partyB, r, sa);
        Skirmishes++;
        int hurtA = r.AttackerDead.Count + r.AttackerWounded.Count, hurtB = r.DefenderDead.Count + r.DefenderWounded.Count;
        _events.Add(new PoliticsEvent(_tick, (byte)a, PoliticsEventKind.Skirmish, b, hurtA, hurtB));
        _events.Add(new PoliticsEvent(_tick, (byte)b, PoliticsEventKind.Skirmish, a, hurtB, hurtA));
    }

    internal void ApplyCasualties(List<long> dead, List<long> wounded, string conflictKind)
    {
        if (_economy.IndustryChain) (dead, wounded) = LawOfWar(dead, wounded); // DIP-11: half of the civilians who would have died are wounded
        // whose people fell, so their bows are lost with them (docs/MVP/36 section 5)
        var fallen = new List<(int Settlement, int Dead)>();
        foreach (long id in dead)
        {
            if (!_economy.TryFigure(id, out FigureView who)) continue;
            int at = fallen.FindIndex(x => x.Settlement == who.SettlementId);
            if (at >= 0) fallen[at] = (who.SettlementId, fallen[at].Dead + 1);
            else fallen.Add((who.SettlementId, 1));
        }
        Action<FigureView, string, bool, int>? observer = CombatCasualtyObserverForDiagnostics;
        if (observer is null)
        {
            foreach (long id in dead) _economy.KillFigure(id);
            foreach (long id in wounded) _economy.WoundFigure(id, 2);
            LoseBowsOfTheFallen(fallen);
            return;
        }
        foreach (long id in dead)
            if (_economy.TryFigure(id, out FigureView figure) && _economy.KillFigure(id))
                observer(figure, conflictKind, true, _season);
        foreach (long id in wounded)
            if (_economy.TryFigure(id, out FigureView figure))
            {
                _economy.WoundFigure(id, 2);
                observer(figure, conflictKind, false, _season);
            }
        LoseBowsOfTheFallen(fallen);
    }

    /// <summary>
    /// A fighter who dies loses the bow they carried (docs/MVP/36 section 5), as a dead soldier loses an iron kit. The fight does not record which fighters held which
    /// bow, so the loss is the expected one: each death costs the settlement its stock's share of the fighters it could field, crossbows first, then longbows, then
    /// the war bow (the same order Fighters() draws them in), as a fraction of a bow. A war bow counts only from Archery Warfare (before it, the one bow in store is
    /// the hunter's tool); crossbows and longbows only in a Faith and Fief match. Wounded fighters keep their bows.
    /// </summary>
    private void LoseBowsOfTheFallen(List<(int Settlement, int Dead)> fallen)
    {
        foreach ((int settlement, int dead) in fallen)
        {
            if (unchecked((uint)settlement) >= unchecked((uint)_sCount)) continue;
            int civ = _sCiv[settlement];
            bool war11 = _economy.FiefChain && _research.IsDone(civ, _p.War11);
            int crossbows = war11 ? _economy.GoodStock(settlement, "G-CROSSBOW").FloorToInt() : 0;
            int longbows = war11 ? _economy.GoodStock(settlement, "G-LONGBOW").FloorToInt() : 0;
            int warBows = _research.IsDone(civ, _p.Hnt06) && _research.IsDone(civ, _p.War03) ? _economy.GoodStock(settlement, "G-BOW").FloorToInt() : 0;
            int muskets = _economy.MusketsAt(settlement), rifles = _economy.RiflesAt(settlement);
            if (rifles + muskets + crossbows + longbows + warBows == 0) continue;
            var records = new List<LivingEconomyModel.FighterRecord>();
            _economy.ListFightingAge(settlement, records);
            int able = dead;
            foreach (var r in records) if (!r.Wounded) able++;
            int room = able;
            int ofRifles = Math.Min(rifles, room); room -= ofRifles;
            int ofMuskets = Math.Min(muskets, room); room -= ofMuskets;
            int ofCrossbows = Math.Min(crossbows, room); room -= ofCrossbows;
            int ofLongbows = Math.Min(longbows, room); room -= ofLongbows;
            int ofWarBows = Math.Min(warBows, room);
            Fix64 fallenCount = Fix64.FromInt(dead), all = Fix64.FromInt(able);
            if (ofRifles > 0) _economy.LoseArms(settlement, "G-RIFLE", fallenCount * Fix64.FromInt(ofRifles) / all);
            if (ofMuskets > 0) _economy.LoseArms(settlement, "G-MUSKET", fallenCount * Fix64.FromInt(ofMuskets) / all);
            if (ofCrossbows > 0) _economy.LoseArms(settlement, "G-CROSSBOW", fallenCount * Fix64.FromInt(ofCrossbows) / all);
            if (ofLongbows > 0) _economy.LoseArms(settlement, "G-LONGBOW", fallenCount * Fix64.FromInt(ofLongbows) / all);
            if (ofWarBows > 0) _economy.LoseArms(settlement, "G-BOW", fallenCount * Fix64.FromInt(ofWarBows) / all);
        }
    }

    // ---- shared helpers -------------------------------------------------------------------

    private int NearestSettlement(int civ, int towardCiv)
    {
        int best = -1, bestDistance = int.MaxValue;
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] != civ || _free[s]) continue;
            for (int t = 0; t < _sCount; t++)
            {
                if (_sCiv[t] != towardCiv || _free[t]) continue;
                int d = HexGrid.Distance(_sTile[s], _sTile[t], _width);
                if (d < bestDistance) { bestDistance = d; best = s; }
            }
        }
        return best;
    }

    /// <summary>Weapon strength multiplier of the best weapon a civilization has, and whether it is ranged (13 §7.1). This is the weapon a civilization is believed to carry (the belief ladder), bows included.</summary>
    private Fix64 Weapon(int civ, out bool ranged)
    {
        ranged = false;
        // Metal arms are locally stocked kits, applied by Fighters below. This is the fallback
        // for parties that lack cast arms and for ranged weapon technology.
        if (_research.IsDone(civ, _p.Hnt06)) { ranged = true; return Fix64.FromRatio(18, 10) * (_research.IsDone(civ, _p.War03) ? Fix64.FromRatio(15, 10) : Fix64.One); }
        return FieldWeapon(civ, out ranged);
    }

    /// <summary>
    /// The weapon a fighter carries when no bow is drawn from a store: the same ladder as <see cref="Weapon"/> without the bow rung. The bow is a real arm in
    /// every chapter (docs/MVP/36), held in a settlement's store and given to one fighter each by Fighters(), so counting it here too would count it twice.
    /// </summary>
    private Fix64 FieldWeapon(int civ, out bool ranged)
    {
        ranged = _research.IsDone(civ, _p.Hnt06);
        if (_research.IsDone(civ, _p.Hnt05)) { ranged = true; return Fix64.FromRatio(17, 10); }
        if (_research.IsDone(civ, _p.Hnt03)) return Fix64.FromRatio(16, 10);
        if (_research.IsDone(civ, _p.Hnt02)) return Fix64.FromRatio(13, 10);
        if (_research.IsDone(civ, _p.War01)) return Fix64.One;
        return Fix64.FromRatio(6, 10);
    }

    /// <summary>Fighters a settlement can put up: adults and elders who are not laid up, with warriors first (13 §6.1, §7.1).</summary>
    private List<Fighter> Fighters(int settlement, bool attacking, out List<long> ids, int battleTile = -1)
    {
        var list = new List<Fighter>();
        ids = new List<long>();
        FightersInto(settlement, attacking, battleTile, new List<LivingEconomyModel.FighterRecord>(), list, ids);
        return list;
    }

    /// <summary>Stack-only selection state: the best combat exchange among the base weapon and available local kits.</summary>
    private struct FighterArmChoice
    {
        public int Kit { get; private set; }
        public Fix64 WeaponStrength { get; private set; }
        public Fix64 EffectiveStrength { get; private set; }
        public Fix64 CasualtyFactor { get; private set; }
        public bool Bolt { get; private set; }
        public bool LevyBow { get; private set; }

        public FighterArmChoice(Fix64 baselineStrength, Fix64 baselineTraining)
        {
            Kit = 0;
            WeaponStrength = baselineStrength;
            EffectiveStrength = baselineStrength * baselineTraining;
            CasualtyFactor = Fix64.One;
            Bolt = false;
            LevyBow = false;
        }

        public void Consider(int kit, Fix64 candidateStrength, Fix64 candidateCasualtyFactor,
            Fix64 training, bool bolt = false, bool levyBow = false)
        {
            Fix64 effective = candidateStrength * training;
            if (!Combat.ImprovesCombatExchange(effective, candidateCasualtyFactor, EffectiveStrength, CasualtyFactor)) return;
            Kit = kit;
            WeaponStrength = candidateStrength;
            EffectiveStrength = effective;
            CasualtyFactor = candidateCasualtyFactor;
            Bolt = bolt;
            LevyBow = levyBow;
        }
    }

    /// <summary>
    /// <see cref="Fighters"/> into caller-owned lists, so a per-frame readout can reuse them and allocate nothing. <paramref name="ids"/> may be null when only the
    /// strengths are wanted; the lists are cleared first.
    /// </summary>
    private void FightersInto(int settlement, bool attacking, int battleTile,
        List<LivingEconomyModel.FighterRecord> records, List<Fighter> list, List<long>? ids)
        => FightersInto(settlement, attacking, battleTile, records, list, ids, out _);

    private void FightersInto(int settlement, bool attacking, int battleTile,
        List<LivingEconomyModel.FighterRecord> records, List<Fighter> list, List<long>? ids, out ArmsIssueSummary issued)
    {
        issued = default;
        int civ = _sCiv[settlement];
        Fix64 weapon = FieldWeapon(civ, out _);
        bool warriors = _research.IsDone(civ, _p.War04);
        records.Clear(); list.Clear(); ids?.Clear();
        _economy.ListFightingAge(settlement, records);
        int adults = 0;
        foreach (var r in records) if (r.Age < 45) adults++;
        int warriorSlots = warriors ? adults / 5 : 0;
        // The Iron chapter's standing soldiers fight as professionals (training x1.5 in place of the warrior's x1.3, never both) with iron or steel-edge arms
        // when the settlement holds them, strongest first; the arms are theirs alone.
        int steelArms = _economy.IronChain ? _economy.GoodStock(settlement, "G-ARMS4").FloorToInt() : 0;
        int crucibleArms = _economy.FiefChain ? _economy.GoodStock(settlement, "G-ARMS5").FloorToInt() : 0;
        int ironArms = _economy.IronChain ? _economy.GoodStock(settlement, "G-ARMS3").FloorToInt() : 0;
        int tinArms = _economy.BronzeActive ? _economy.GoodStock(settlement, "G-ARMS2T").FloorToInt() : 0;
        int arsenicalArms = _economy.BronzeActive ? _economy.GoodStock(settlement, "G-ARMS2A").FloorToInt() : 0;
        int copperArms = _economy.BronzeActive ? _economy.GoodStock(settlement, "G-ARMS1").FloorToInt() : 0;
        int chariotCrew = _economy.BronzeActive && _research.IsDone(civ, _p.War06)
            ? _economy.GoodStock(settlement, "G-CHARIOT").FloorToInt() * 2 : 0;
        // Bows from stock (docs/MVP/36, docs/MVP/27 §5.6, e5_combat_oracle.py). Each weapon in a settlement's store arms one fighter, best first: a crossbow (WAR-11,
        // Faith & Fief only: 2.0, bolts ignore shields), a longbow (WAR-11: 2.0, arrows do not) or the war bow of HNT-06 (1.8, times 1.5 with WAR-03) in every chapter.
        // A levy needs no drilling for the crossbow or the longbow.
        bool fief = _economy.FiefChain;
        bool war11 = fief && _research.IsDone(civ, _p.War11);
        int crossbows = war11 ? _economy.GoodStock(settlement, "G-CROSSBOW").FloorToInt() : 0;
        int longbows = war11 ? _economy.GoodStock(settlement, "G-LONGBOW").FloorToInt() : 0;
        int warBows = _research.IsDone(civ, _p.Hnt06) ? _economy.GoodStock(settlement, "G-BOW").FloorToInt() : 0;
        // WAR-13 (Discovery): a musket, strength 2.8 that ignores shields, arms one levy fighter (docs/MVP/38 §5.6, e6_combat_oracle.py Part 4). The drill then multiplies it.
        int muskets = _economy.MusketsAt(settlement);
        int rifles = _economy.RiflesAt(settlement); // WAR-14 (Industry): a rifle, strength 3.5, in place of the musket (docs/MVP/41 §5.7, e7_combat_oracle Part 1)
        int soldiersLeft = 0;
        foreach (var r in records) if (r.Soldier && !r.Wounded) soldiersLeft++;
        Fix64 warBowStrength = Fix64.FromRatio(18, 10) * (_research.IsDone(civ, _p.War03) ? Fix64.FromRatio(15, 10) : Fix64.One);
        bool openTerrain = IsChariotOpenTerrain(battleTile);
        Defenses targetDefenses = DefensesAtTile(battleTile);
        // Tin Folk defend at 0.8 strength (docs/MVP/22 §6.4).
        bool tinFolk = _tinFolk.Count > 0 && IsTinFolk(settlement);
        int seaDuty = SeaDutySoldiers(settlement);
        // WAR-13 (Discovery, needs GOV-12): a drilled national levy fights at x1.5 (docs/MVP/38 §5.6, e6_combat_oracle.py Part 3). Only the levy: professionals and warriors are unchanged.
        Fix64 levyDrill = _economy.DiscoveryChain && _p.War13 >= 0 && _p.Gov12 >= 0 && _research.IsDone(civ, _p.War13) && _research.IsDone(civ, _p.Gov12) ? Fix64.FromRatio(3, 2) : Fix64.One;
        // GOV-17 Ascendancy further improves national levy drill; professional soldiers and warriors remain unchanged.
        if (_economy.ModernChain && CharterOf(civ) == WorldCharter.Ascendancy)
            levyDrill *= Fix64.FromRatio(12, 10);
        foreach (var r in records)
        {
            if (r.Wounded) continue;
            if (r.Soldier) soldiersLeft--;
            if (seaDuty > 0 && r.Soldier) { seaDuty--; continue; }
            bool warrior = r.Age < 45 && !r.Female && !r.Soldier && warriorSlots > 0;
            if (warrior) warriorSlots--;
            Fix64 weaponStrength = weapon;
            Fix64 casualtiesTaken = Fix64.One;
            Fix64 shieldFactor = Fix64.One;
            bool bolt = false, levyBow = false;
            // A living Legend (docs/MVP/40 §4): an adult who is not a paid soldier fights as a warrior at x1.5 in place of the warrior's x1.3, and any Legend steadies their group's line.
            bool livingLegend = Legends is not null && Legends.IsLivingLegend(r.Id);
            bool legendWarrior = livingLegend && r.Age < 45 && !r.Soldier;
            Fix64 regularTraining = r.Age >= 45 ? Fix64.FromRatio(3, 10)
                : r.Soldier ? Combat.ProfessionalTraining
                : legendWarrior ? Fix64.FromRatio(15, 10)
                : warrior ? Fix64.FromRatio(13, 10)
                : attacking ? Fix64.One : Fix64.FromRatio(6, 10);
            Fix64 levyTraining = r.Age < 45 && !r.Soldier && !warrior ? Fix64.One : regularTraining;
            var choice = new FighterArmChoice(weaponStrength, regularTraining);
            bool mayUseAdvanced = r.Soldier || crucibleArms + steelArms + ironArms > soldiersLeft;
            if (mayUseAdvanced && crucibleArms > 0) choice.Consider(1, Fix64.FromRatio(36, 10), Fix64.One, regularTraining);
            if (mayUseAdvanced && steelArms > 0) choice.Consider(2, Combat.IronWeaponStrength(steelEdge: true), Fix64.One, regularTraining);
            if (mayUseAdvanced && ironArms > 0) choice.Consider(3, Combat.IronWeaponStrength(steelEdge: false), Fix64.One, regularTraining);
            if (tinArms > 0) choice.Consider(4, Combat.E3WeaponStrength("tin"), Combat.ShieldCasualtyFactor(Fix64.One), regularTraining);
            if (arsenicalArms > 0) choice.Consider(5, Combat.E3WeaponStrength("arsenical"), Combat.ShieldCasualtyFactor(Fix64.One), regularTraining);
            if (crossbows > 0) choice.Consider(6, Combat.BoltStrength, Fix64.One, levyTraining, bolt: true, levyBow: true);
            if (longbows > 0) choice.Consider(7, Combat.BoltStrength, Fix64.One, levyTraining, levyBow: true);
            if (muskets > 0) choice.Consider(10, Combat.MusketStrength, Fix64.One, levyTraining, bolt: true, levyBow: true);
            if (rifles > 0) choice.Consider(11, Combat.RifleStrength, Fix64.One, levyTraining, bolt: true, levyBow: true);
            if (warBows > 0) choice.Consider(8, warBowStrength, Fix64.One, regularTraining);
            if (copperArms > 0) choice.Consider(9, Combat.E3WeaponStrength("copper"), Fix64.One, regularTraining);
            weaponStrength = choice.WeaponStrength;
            casualtiesTaken = choice.CasualtyFactor;
            shieldFactor = choice.CasualtyFactor;
            bolt = choice.Bolt;
            levyBow = choice.LevyBow;
            switch (choice.Kit)
            {
                case 1: crucibleArms--; issued = issued with { Crucible = issued.Crucible + 1 }; break;
                case 2: steelArms--; issued = issued with { Steel = issued.Steel + 1 }; break;
                case 3: ironArms--; issued = issued with { Iron = issued.Iron + 1 }; break;
                case 4: tinArms--; issued = issued with { Tin = issued.Tin + 1 }; break;
                case 5: arsenicalArms--; issued = issued with { Arsenical = issued.Arsenical + 1 }; break;
                case 6: crossbows--; issued = issued with { Crossbow = issued.Crossbow + 1 }; break;
                case 7: longbows--; issued = issued with { Longbow = issued.Longbow + 1 }; break;
                case 8: warBows--; issued = issued with { WarBow = issued.WarBow + 1 }; break;
                case 9: copperArms--; issued = issued with { Copper = issued.Copper + 1 }; break;
                case 10: muskets--; issued = issued with { Musket = issued.Musket + 1 }; break;
                case 11: rifles--; issued = issued with { Rifle = issued.Rifle + 1 }; break;
            }
            Fix64 strength;
            if (r.Age >= 45) strength = Fix64.FromRatio(3, 10) * weaponStrength;
            else if (r.Soldier) strength = weaponStrength * Combat.ProfessionalTraining;
            else if (legendWarrior)
            {
                strength = weaponStrength * Fix64.FromRatio(15, 10);
            }
            else if (warrior)
            {
                strength = weaponStrength * Fix64.FromRatio(13, 10);
            }
            else strength = (levyBow ? Fix64.One : attacking ? Fix64.One : Fix64.FromRatio(6, 10)) * weaponStrength * levyDrill;
            if (chariotCrew > 0)
            {
                chariotCrew--;
                issued = issued with { ChariotCrew = issued.ChariotCrew + 1 };
                casualtiesTaken *= Combat.ChariotCasualtyFactor;
                if (openTerrain && !targetDefenses.Hillfort && !targetDefenses.StoneWalls) strength *= Fix64.FromInt(2);
            }
            if (tinFolk) strength *= _trade.FolkDefense;
            list.Add(new Fighter(r.Id, strength) { CasualtiesTaken = casualtiesTaken, ShieldFactor = shieldFactor, Bolt = bolt, Steady = livingLegend });
            ids?.Add(r.Id);
        }
    }

    private bool IsChariotOpenTerrain(int tile)
    {
        if (unchecked((uint)tile) >= unchecked((uint)_tileArray.Length)) return false;
        return _tileArray[tile].Biome is Biome.GrasslandSteppe or Biome.Savanna or Biome.Desert;
    }

    private Defenses DefensesAtTile(int tile)
    {
        for (int s = 0; s < _sCount; s++) if (_sTile[s] == tile) return DefensesOf(s);
        return Defenses.None;
    }

    /// <summary>The adults who go: warriors and men first, never so many that fewer than four stay home (13 §5.2).</summary>
    private List<Fighter> PickParty(int settlement, int civ, int size, bool attacking, out List<long> ids, int stayHome = 4, int battleTile = -1)
    {
        List<Fighter> all = Fighters(settlement, attacking, out _, battleTile);
        var records = new List<LivingEconomyModel.FighterRecord>();
        _economy.ListFightingAge(settlement, records);
        var party = new List<Fighter>();
        ids = new List<long>();
        int available = 0;
        foreach (Fighter f in all) available++;
        int take = Math.Min(size, Math.Max(0, available - stayHome));
        // Strongest first, ties by id: the party is warriors, then the rest of the best-armed adults.
        var ordered = new List<Fighter>(all);
        ordered.Sort((x, y) => x.Strength != y.Strength ? y.Strength.CompareTo(x.Strength) : x.Id.CompareTo(y.Id));
        for (int i = 0; i < take; i++) { party.Add(ordered[i]); ids.Add(ordered[i].Id); }
        return party;
    }

    private Defenses DefensesOf(int settlement, int challenger = -1)
    {
        int civ = _sCiv[settlement];
        int palisadeKind = LivingEconomyModel.StructureIndex("palisade");
        bool palisade = palisadeKind >= 0 && _economy.StructureCount(settlement, palisadeKind) > 0 ||
                        _tinFolk.Count > 0 && IsTinFolk(settlement);
        bool watchers = _research.IsDone(civ, _p.Def02) || _economy.DefenseStructures(settlement, lookout: true) > 0;
        bool thorn = _economy.DefenseStructures(settlement, lookout: false) > 0;
        int hillfortKind = LivingEconomyModel.StructureIndex("hillfort");
        int wallsKind = LivingEconomyModel.StructureIndex("stone_walls");
        bool hillfort = hillfortKind >= 0 && _research.IsDone(civ, _p.Def04) && _economy.StructureCount(settlement, hillfortKind) > 0;
        bool walls = wallsKind >= 0 && _research.IsDone(civ, _p.Def05) && _economy.StructureCount(settlement, wallsKind) > 0;
        bool hillfortRefuge = false;
        if (hillfortKind >= 0 && _research.IsDone(civ, _p.Def04))
        {
            for (int other = 0; other < _sCount; other++)
            {
                if (_sCiv[other] != civ || _economy.StructureCount(other, hillfortKind) == 0) continue;
                if (HexGrid.Distance(_sTile[settlement], _sTile[other], _width) <= 6)
                {
                    hillfortRefuge = other != settlement;
                    if (hillfortRefuge) break;
                }
            }
        }
        return WithPostureDefenses(civ, new Defenses(thorn, palisade, watchers, _research.IsDone(civ, _p.Hus01), _research.IsDone(civ, _p.Com04) && SignalPostNear(settlement, civ),
            _research.IsDone(civ, _p.Com01), HillSite: false, _research.IsDone(civ, _p.War03), Night: false,
            RaidedRecently: _season - _dip.LastRaidOnAny(civ) <= 4, Hillfort: hillfort, StoneWalls: walls,
            HillfortRefuge: hillfortRefuge, BronzeRules: _economy.BronzeActive,
            Gatehouse: walls && _economy.IronChain && _research.IsDone(civ, _p.Def06) && _economy.HasGatehouse(settlement),
            Castle: _economy.IronChain && _research.IsDone(civ, _p.Def08) && _economy.CastleGarrisoned(settlement),
            ConcentricCastle: _economy.FiefChain && _research.IsDone(civ, _p.Def09) && _economy.ConcentricCastleBuilt(settlement) &&
                              _economy.CastleGarrisoned(settlement),
            Feudal: _economy.IronChain && _p.Gov09 >= 0 && _research.IsDone(civ, _p.Gov09) && _economy.UnderFeudalContractAt(settlement),
            BastionFort: _economy.DiscoveryChain && _p.Def10 >= 0 && _research.IsDone(civ, _p.Def10) && _economy.BastionFortBuilt(settlement) &&
                         _economy.CastleGarrisoned(settlement),
            Trenches: _economy.ModernChain && _p.Def12 >= 0 && challenger >= 0 && challenger != civ &&
                      _dip.AtWar(challenger, civ) && _research.IsDone(civ, _p.Def12)));
    }

    /// <summary>WAR-15 tanks bypass a DEF-12 line and use the oracle's provisional strength-9 tank figure.</summary>
    private void ApplyModernTankCounter(int attacker, List<Fighter> attackers, ref Defenses defenses)
    {
        if (!_economy.ModernChain || !defenses.Trenches || _p.War15 < 0 || !_research.IsDone(attacker, _p.War15)) return;
        defenses = defenses with { Trenches = false };
        for (int i = 0; i < attackers.Count; i++) attackers[i] = attackers[i] with { Strength = ModernTankFigureStrength };
    }

    /// <summary>
    /// True when the tile is within a frontier segment's reach of a settlement of its owner whose built segment faces the challenger (DEF-07): the border cannot be
    /// flipped across a wall that is not there, and never realm-wide.
    /// </summary>
    /// <summary>Paved-road claim bonus (TRN-07: +10% along built roads).</summary>
    private static readonly Fix64 RoadClaimBonus = Fix64.FromRatio(1, 10);

    internal int FixtureSettlementClaimSourceCount() { var list = new List<ClaimSource>(); BuildSettlementClaimSources(list); return list.Count; }

    private bool FrontierGuarded(int tile, int owner, int challenger)
    {
        if (!_economy.IronChain) return false;
        for (int s = 0; s < _sCount; s++)
        {
            if (_free[s] || _sCiv[s] != owner || !_research.IsDone(owner, _p.Def07) || !_economy.FrontierWallFacing(s, challenger)) continue;
            if (HexGrid.Distance(_sTile[s], tile, _width) <= FrontierGuardTiles) return true;
        }
        return false;
    }

    internal bool FixtureFrontierGuarded(int tile, int owner, int challenger) => FrontierGuarded(tile, owner, challenger);

    internal Defenses FixtureDefensesOf(int settlement) => DefensesOf(settlement);
    internal Defenses FixtureDefensesOf(int settlement, int challenger) => DefensesOf(settlement, challenger);

    internal List<ClaimSource> FixtureCampClaimSources() { var list = new List<ClaimSource>(); BuildSeasonalCampClaimSources(list); return list; }

    internal int FixtureCampCountOf(int settlement) { int n = 0; foreach ((int _, int s, int _) in _camps) if (s == settlement) n++; return n; }

    /// <summary>How far from its settlement a frontier segment guards the border (provisional).</summary>
    private const int FrontierGuardTiles = 6;

    private int ContestedOverlapTiles(int a, int b)
    {
        int count = 0;
        for (int t = 0; t < _territory.TileCount; t++)
            if (_territory.ClaimOf(a, t) >= Territory.OwnThresholdMilli && _territory.ClaimOf(b, t) >= Territory.OwnThresholdMilli) count++;
        return count;
    }

    /// <summary>Claim overlap sours neighbours: -2 Relations a season per five contested tiles (13 §3.2).</summary>
    private void DriftOverlap()
    {
        for (int a = 0; a < _civs; a++)
            for (int b = a + 1; b < _civs; b++)
            {
                if (!_dip.Contacted(a, b) || _dip.Allied(a, b)) continue;
                // A border treaty fixes the line: claims across it do not sour Relations (DIP-05).
                if (_pacts.Count > 0 && HasTreaty(a, b)) continue;
                int overlap = ContestedOverlapTiles(a, b);
                if (overlap >= 5) _dip.Shift(a, b, -2 * (overlap / 5));
            }
    }

    /// <summary>
    /// Settlements the economy reports as seceded (docs/MVP/22 §8.3) become Free Folk. WP8 owns what Free Folk do (claims,
    /// barter, Relations +20 with the old civilization, re-absorption); here they only leave their civilization.
    /// </summary>
    private readonly List<int> _secededScratch = new();

    private void TakeSecessions()
    {
        _secededScratch.Clear();
        _economy.DrainSecessions(_secededScratch);
        foreach (int s in _secededScratch)
        {
            if ((uint)s >= (uint)_sCount || _free[s]) continue;
            _free[s] = true;
            _cohesionDebt[s] = Fix64.Zero;
            _events.Add(new PoliticsEvent(_tick, (byte)_sCiv[s], PoliticsEventKind.Seceded, -1, s, _sPop[s]));
        }
    }

    /// <summary>Settlements that seceded in the match (docs/MVP/22 §15 T25), read from the economy's state.</summary>
    public int Secessions
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _economy.SettlementCount; i++) if (_economy.Civic(i).Seceded) n++;
            return n;
        }
    }

    private void RecoverCohesion()
    {
        for (int s = 0; s < _sCount; s++)
        {
            if (_cohesionDebt[s] <= Fix64.Zero) continue;
            Fix64 step = Fix64.Min(_cohesionDebt[s], Fix64.FromRatio(2, 100));
            _economy.AdjustCohesion(s, step);
            _cohesionDebt[s] -= step;
        }
    }

    // ---- hashing and snapshots ------------------------------------------------------------

    public void Hash(ref StateHasher h)
    {
        if (_gentleStart) h.Add(0x47454E544C455354UL);
        h.Add(_season);
        _territory.Hash(ref h);
        _dip.Hash(ref h);
        foreach (byte p in _posture) h.Add(p);
        for (int c = 0; c < _civs; c++) { h.Add(_beacons[c].Count); foreach (int b in _beacons[c]) h.Add(b); }
        h.Add(_camps.Count);
        foreach ((int tile, int settlement, int civ) in _camps) { h.Add(tile); h.Add(settlement); h.Add(civ); }
        // The per-settlement lists lag the economy until the next RefreshSettlements; a restore refreshes them at once, so
        // hash and snapshot both cover every settlement the economy has, with the defaults a refresh would add.
        int tracked = Math.Max(_free.Count, _economy.SettlementCount);
        for (int i = 0; i < tracked; i++) { h.Add(i < _free.Count && _free[i]); h.Add(i < _campsPlaced.Count && _campsPlaced[i]); h.Add(i < _cohesionDebt.Count ? _cohesionDebt[i] : Fix64.Zero); }
        h.Add(_expeditions.Count);
        foreach (Expedition e in _expeditions)
        {
            h.Add((int)e.Kind); h.Add(e.Civ); h.Add(e.TargetCiv); h.Add(e.FromSettlement); h.Add(e.ToSettlement);
            h.Add(e.ArriveSeason); h.Add(e.Leg); h.Add(e.Value);
            foreach (long m in e.Members) h.Add(m);
            foreach (Fix64 s in e.Strengths) h.Add(s);
            if (e.HasBronzeFields) HashExpeditionBronze(ref h, e);
        }
        h.Add(_occupations.Count);
        foreach (Occupation o in _occupations)
        {
            h.Add(o.Civ); h.Add(o.Settlement); h.Add(o.SinceSeason); h.Add(o.RequiredSeasons);
            foreach (long m in o.Members) h.Add(m);
            foreach (Fix64 s in o.Strengths) h.Add(s);
        }
        foreach (int v in _failedCampaigns) h.Add(v);
        foreach (int v in _warSince) h.Add(v);
        h.Add(RaidCount); h.Add(RaidsSucceeded); h.Add(Gifts); h.Add(BarterTrips); h.Add(CaptureCount); h.Add(Skirmishes); h.Add(Wars);
        HashBronze(ref h);
        if (_economy.FiefChain) HashPilgrimageState(ref h);
        HashScoutSimulation(ref h);
        HashRaidResponses(ref h);
        if (_research.Rules.IsModern)
        {
            h.Add(ModernCharterSnapshotMagic);
            foreach (byte charter in _worldCharters) h.Add(charter);
            HashLeagues(ref h);
            HashWorldAssembly(ref h);
            HashModernNuclearStrikes(ref h);
            foreach (int season in _modernNuclearRetaliatedSeason) h.Add(season);
            foreach (bool enabled in _modernNuclearRetaliationOrder) h.Add(enabled);
            HashModernNuclearUseState(ref h);
            HashModernArmsControlState(ref h);
            HashModernNuclearCohesionEffects(ref h);
            HashModernAutonomousColonyAllies(ref h);
        }
    }

    /// <summary>Writes the Modern Charter, pact and World Assembly tail after the match's existing optional snapshot trailers.</summary>
    internal void WriteWorldCharterSnapshot(BinaryWriter w)
    {
        if (!_research.Rules.IsModern) return;
        w.Write(ModernCharterSnapshotMagic);
        w.Write(ModernCharterSnapshotVersion);
        foreach (byte charter in _worldCharters) w.Write(charter);
        w.Write(_leagues.Count);
        foreach (League league in _leagues) w.Write(league.CollectiveSecurity);
        WriteWorldAssemblySnapshot(w);
        WriteModernNuclearStrikeSnapshot(w);
        WriteModernNuclearRetaliationSnapshot(w);
        WriteModernNuclearUseSnapshot(w);
        WriteModernArmsControlSnapshot(w);
        WriteModernNuclearCohesionSnapshot(w);
        WriteModernAutonomousColonyAlliesSnapshot(w);
    }

    /// <summary>Restores the Modern-only charter tail; absent tails are older E8 saves and mean no charter chosen yet.</summary>
    internal void ReadWorldCharterSnapshot(BinaryReader r)
    {
        Array.Clear(_worldCharters);
        _assemblyMotion = null;
        Array.Clear(_assemblyWarAuthorizations);
        _modernNuclearStrikes.Clear();
        _nextModernNuclearStrikeId = 0;
        Array.Fill(_modernNuclearRetaliatedSeason, -1);
        Array.Fill(_modernNuclearRetaliationOrder, true);
        Array.Clear(_modernNuclearHasStruck);
        Array.Clear(_modernNuclearFirstUseStrikes);
        Array.Clear(_modernNuclearPendingEmbargo);
        Array.Fill(_modernArmsControlPartner, -1);
        _modernNuclearCohesionEffects.Clear();
        _modernAutonomousColonyAllies.Clear();
        Array.Fill(_warInitiator, -1);
        if (!_research.Rules.IsModern || !r.BaseStream.CanSeek || r.BaseStream.Position >= r.BaseStream.Length) return;
        if (r.ReadUInt32() != ModernCharterSnapshotMagic)
            throw new InvalidDataException("The snapshot has an unsupported Modern Charter state.");
        int version = r.ReadInt32();
        if (version < 1 || version > ModernCharterSnapshotVersion)
            throw new InvalidDataException("The snapshot has an unsupported Modern Charter state.");
        for (int civ = 0; civ < _worldCharters.Length; civ++)
        {
            byte charter = r.ReadByte();
            if (charter > (byte)WorldCharter.Renown) throw new InvalidDataException("The snapshot contains an invalid Modern Charter.");
            _worldCharters[civ] = charter;
        }
        foreach (League league in _leagues) league.CollectiveSecurity = false;
        if (version >= 2)
        {
            int leagueCount = r.ReadInt32();
            if (leagueCount != _leagues.Count) throw new InvalidDataException("The Modern pact state does not match the saved league count.");
            foreach (League league in _leagues) league.CollectiveSecurity = r.ReadBoolean();
        }
        if (version >= 3) ReadWorldAssemblySnapshot(r, version);
        if (version >= 5) ReadModernNuclearStrikeSnapshot(r);
        if (version >= 6) ReadModernNuclearRetaliationSnapshot(r, version >= 7);
        if (version >= 8) ReadModernNuclearUseSnapshot(r);
        if (version >= 9) ReadModernArmsControlSnapshot(r);
        if (version >= 10) ReadModernNuclearCohesionSnapshot(r);
        if (version >= 11) ReadModernAutonomousColonyAlliesSnapshot(r);
    }

    public void WriteSnapshot(BinaryWriter w)
    {
        w.Write(_season);
        w.Write(_tick);
        _territory.Write(w);
        _dip.Write(w);
        foreach (byte p in _posture) w.Write(p);
        for (int c = 0; c < _civs; c++) { w.Write(_beacons[c].Count); foreach (int b in _beacons[c]) w.Write(b); }
        w.Write(_camps.Count);
        foreach ((int tile, int settlement, int civ) in _camps) { w.Write(tile); w.Write(settlement); w.Write(civ); }
        int tracked = Math.Max(_free.Count, _economy.SettlementCount);
        w.Write(tracked);
        for (int i = 0; i < tracked; i++)
        {
            w.Write(i < _free.Count && _free[i]);
            w.Write(i < _campsPlaced.Count && _campsPlaced[i]);
            w.Write((i < _cohesionDebt.Count ? _cohesionDebt[i] : Fix64.Zero).Raw);
        }
        w.Write(_expeditions.Count);
        foreach (Expedition e in _expeditions)
        {
            w.Write((byte)e.Kind); w.Write(e.Civ); w.Write(e.TargetCiv); w.Write(e.FromSettlement); w.Write(e.ToSettlement);
            w.Write(e.ArriveSeason); w.Write(e.Leg); w.Write(e.Value.Raw);
            w.Write(e.Members.Count);
            for (int i = 0; i < e.Members.Count; i++) { w.Write(e.Members[i]); w.Write(e.Strengths[i].Raw); }
        }
        w.Write(_occupations.Count);
        foreach (Occupation o in _occupations)
        {
            w.Write(o.Civ); w.Write(o.Settlement); w.Write(o.SinceSeason); w.Write(o.RequiredSeasons);
            w.Write(o.Members.Count);
            for (int i = 0; i < o.Members.Count; i++) { w.Write(o.Members[i]); w.Write(o.Strengths[i].Raw); }
        }
        foreach (int v in _failedCampaigns) w.Write(v);
        foreach (int v in _warSince) w.Write(v);
        w.Write(RaidCount); w.Write(RaidsSucceeded); w.Write(Gifts); w.Write(BarterTrips); w.Write(CaptureCount); w.Write(Skirmishes); w.Write(Wars);
        WriteBronze(w);
        if (_economy.FiefChain) WritePilgrimageState(w);
        WriteScoutSimulation(w);
        WriteRaidResponses(w);
    }

    public void ReadSnapshot(BinaryReader r)
    {
        _season = r.ReadInt32();
        _tick = r.ReadInt64();
        _territory.Read(r);
        _dip.Read(r);
        for (int c = 0; c < _civs; c++) _posture[c] = r.ReadByte();
        for (int c = 0; c < _civs; c++)
        {
            _beacons[c].Clear();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) _beacons[c].Add(r.ReadInt32());
        }
        _camps.Clear();
        int camps = r.ReadInt32();
        for (int i = 0; i < camps; i++) _camps.Add((r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
        _free.Clear(); _campsPlaced.Clear(); _cohesionDebt.Clear();
        int settlements = r.ReadInt32();
        for (int i = 0; i < settlements; i++)
        {
            _free.Add(r.ReadBoolean());
            _campsPlaced.Add(r.ReadBoolean());
            _cohesionDebt.Add(Fix64.FromRaw(r.ReadInt64()));
        }
        _expeditions.Clear();
        int expeditions = r.ReadInt32();
        for (int i = 0; i < expeditions; i++)
        {
            var e = new Expedition
            {
                Kind = (ExpeditionKind)r.ReadByte(), Civ = r.ReadInt32(), TargetCiv = r.ReadInt32(),
                FromSettlement = r.ReadInt32(), ToSettlement = r.ReadInt32(), ArriveSeason = r.ReadInt32(),
                Leg = r.ReadInt32(), Value = Fix64.FromRaw(r.ReadInt64()),
            };
            int members = r.ReadInt32();
            for (int m = 0; m < members; m++) { e.Members.Add(r.ReadInt64()); e.Strengths.Add(Fix64.FromRaw(r.ReadInt64())); }
            _expeditions.Add(e);
        }
        _occupations.Clear();
        int occupations = r.ReadInt32();
        for (int i = 0; i < occupations; i++)
        {
            var o = new Occupation { Civ = r.ReadInt32(), Settlement = r.ReadInt32(), SinceSeason = r.ReadInt32(), RequiredSeasons = r.ReadInt32() };
            int members = r.ReadInt32();
            for (int m = 0; m < members; m++) { o.Members.Add(r.ReadInt64()); o.Strengths.Add(Fix64.FromRaw(r.ReadInt64())); }
            _occupations.Add(o);
        }
        for (int i = 0; i < _failedCampaigns.Length; i++) _failedCampaigns[i] = r.ReadInt32();
        for (int i = 0; i < _warSince.Length; i++) _warSince[i] = r.ReadInt32();
        RaidCount = r.ReadInt32(); RaidsSucceeded = r.ReadInt32(); Gifts = r.ReadInt32(); BarterTrips = r.ReadInt32();
        CaptureCount = r.ReadInt32(); Skirmishes = r.ReadInt32(); Wars = r.ReadInt32();
        // Economy restoration happens before politics restoration and may change the settlement count. Refresh the
        // politics cache before Fief's serialized settlement-indexed state is read from the Bronze extension tail.
        RefreshSettlements();
        ReadBronze(r);
        if (_economy.FiefChain) ReadPilgrimageState(r);
        ReadScoutSimulation(r);
        ReadRaidResponses(r);
        _events.Clear();
        _nuclearFirstUseSnapshots.Clear();
        RefreshSettlements();
        // Fief snapshot v50 carries the exact posture-derived fission threshold. Recomputing it
        // here can change a restored checkpoint when the saved value is newer than the last
        // Politics update; older snapshot versions still derive it from their posture.
        if (!_economy.FiefChain || _economy.FiefSnapshotVersionForRestore < 50)
            ApplyEconomyInputs();
    }
}
