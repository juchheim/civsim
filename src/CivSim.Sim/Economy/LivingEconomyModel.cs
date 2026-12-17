using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>
/// Deterministic E0–E2 settlement simulation. M2 supplies the immutable generated map; this model owns
/// its changing resource stocks, people, stores, jobs, structures, seasonal hazards and fission.
/// </summary>
public sealed partial class LivingEconomyModel : ISimModel
{
    /// <summary>Optional read-only harness observer for WP7 exposure rows; it is not simulation state.</summary>
    public Action<string>? FiefWp7TraceObserverForDiagnostics { get; set; }
    /// <summary>Paired WP7 counterfactual only: suppresses the GOV-11 growth multiplier without changing research or keyed rolls.</summary>
    internal bool FiefWp7SuppressGov11GrowthForDiagnostics { get; set; }
    /// <summary>The shared civilization directions, null for standalone economy fixtures that use Balanced defaults.</summary>
    internal CivilizationGuidance? Guidance { get; set; }
    private static readonly Fix64 B28EstimatedWoodPerChopWork = Fix64.FromRatio(9, 5);
    internal bool ProactiveBronzeDefenseForDiagnostics { get; set; }
    private readonly List<int> _b28ProactiveDefenseSettlements = new();
    internal readonly List<string> B28DefenseBuildRows = new();
    internal readonly List<string> B28DefenseWorkRows = new();
    internal bool B28PreparedDefenseTraceEnabled { get; set; }
    internal readonly List<string> B28PreparedDefenseWorkRows = new();
    private readonly List<int> _b28PreparedDefenseTraceSettlements = new(8);
    private readonly SortedList<int, B28PreparedDefenseLedger> _b28PreparedDefenseLedgers = new();
    private sealed class B28PreparedDefenseLedger
    {
        public int Season;
        public Fix64 Opening, ChopIn, CivicIn, OtherIn, Fire, Fuel, Metal, Goods, Civic, Structure, OtherUse;
        public Fix64 Food, Build, Material, WoodShortWork, ChopWork, EffectiveChopWork;
        public bool Proactive;
    }
    internal string? B28DefenseWorkTrace { get; private set; }
    private sealed class B28LocalWoodLedger
    {
        public int Season;
        public Fix64 Opening, ChopInflows, OtherInflows, EffectiveChopWork, HearthFire, E3Fuel, Metal, Goods, Civic, Structure;
        public Fix64 BuildProgressStart;
    }
    private B28LocalWoodLedger? _b28LocalWoodLedger;
    internal readonly List<string> B28LocalWoodLedgerRows = new();
    internal bool B28AffordabilityTimelineEnabled { get; set; }
    private sealed class B28AffordabilityLedger
    {
        public int Season;
        public Fix64 Opening, ChopInflows, CivicInflows, OtherInflows, HearthFire, OtherUses, BuildProgressStart;
        public Structure BuildTargetStart;
    }
    private readonly SortedList<int, B28AffordabilityLedger> _b28AffordabilityLedgers = new();
    private readonly SortedList<int, List<string>> _b28AffordabilityRowsBySettlement = new();

    internal IReadOnlyList<string> B28AffordabilityTimelineRows(int settlementId)
        => _b28AffordabilityRowsBySettlement.TryGetValue(settlementId, out List<string>? rows) ? rows : Array.Empty<string>();

    private void BeginB28AffordabilityLedgers(int season)
    {
        _b28AffordabilityLedgers.Clear();
        if (!B28AffordabilityTimelineEnabled) return;
        foreach (SettlementState s in _settlements)
            _b28AffordabilityLedgers[s.Id] = new B28AffordabilityLedger
            {
                Season = season,
                Opening = s.Stores[(int)Good.Wood],
                BuildTargetStart = s.BuildTarget,
                BuildProgressStart = s.BuildProgress,
            };
    }

    private void FinishB28AffordabilityLedgers()
    {
        if (!B28AffordabilityTimelineEnabled) return;
        foreach ((int settlementId, B28AffordabilityLedger l) in _b28AffordabilityLedgers)
        {
            if ((uint)settlementId >= (uint)_settlements.Count) continue;
            SettlementState s = _settlements[settlementId];
            Fix64 wood = s.Stores[(int)Good.Wood];
            int tier = (int)Tier(settlementId);
            Fix64 palisadeCost = PalisadeWoodCost(tier);
            Fix64 palisadeRequired = RequiredPalisadeWood(s, l.Season);
            bool palisadeUnlocked = CanBuild(s.Civilization, Structure.Palisade);
            bool palisadeLegal = palisadeUnlocked && s.Structures[(int)Structure.Palisade] == 0 && !HasPhysicalDefense(s);
            string row = $"season={l.Season} open={l.Opening.ToDoubleForDisplay():F3} close={wood.ToDoubleForDisplay():F3} " +
                $"inflow[chop={l.ChopInflows.ToDoubleForDisplay():F3},civic={l.CivicInflows.ToDoubleForDisplay():F3},other={l.OtherInflows.ToDoubleForDisplay():F3}] " +
                $"use[hearth/fire={l.HearthFire.ToDoubleForDisplay():F3},other={l.OtherUses.ToDoubleForDisplay():F3}] " +
                $"build[start={l.BuildTargetStart}:{l.BuildProgressStart.ToDoubleForDisplay():F3},end={s.BuildTarget}:{s.BuildProgress.ToDoubleForDisplay():F3}] " +
                $"palisade[unlocked={palisadeUnlocked},built={s.Structures[(int)Structure.Palisade]},wood={wood.ToDoubleForDisplay():F3},cost={palisadeCost.ToDoubleForDisplay():F0},required={palisadeRequired.ToDoubleForDisplay():F0},queueLegal={palisadeLegal},affordable={wood >= palisadeRequired}]";
            if (!_b28AffordabilityRowsBySettlement.TryGetValue(settlementId, out List<string>? rows))
                _b28AffordabilityRowsBySettlement[settlementId] = rows = new List<string>(30);
            rows.Add(row);
            if (rows.Count > 30) rows.RemoveAt(0);
        }
        _b28AffordabilityLedgers.Clear();
    }

    private void BeginB28WoodLedger(int season)
    {
        _b28PreparedDefenseLedgers.Clear();
        if (B28PreparedDefenseTraceEnabled)
            foreach (int id in _b28PreparedDefenseTraceSettlements)
                if ((uint)id < (uint)_settlements.Count)
                {
                    SettlementState preparedSettlement = _settlements[id];
                    _b28PreparedDefenseLedgers[id] = new B28PreparedDefenseLedger
                    {
                        Season = season,
                        Opening = preparedSettlement.Stores[(int)Good.Wood],
                    };
                }
        if (season is < 201 or > 233 || _settlements.Count <= 35) return;
        SettlementState s = _settlements[35];
        _b28LocalWoodLedger = new B28LocalWoodLedger
        {
            Season = season,
            Opening = s.Stores[(int)Good.Wood],
            BuildProgressStart = s.BuildProgress
        };
    }

    private void FinishB28WoodLedger()
    {
        FinishB28PreparedDefenseLedgers();
        B28LocalWoodLedger? l = _b28LocalWoodLedger;
        if (l is null || _settlements.Count <= 35) return;
        SettlementState s = _settlements[35];
        Fix64 closing = s.Stores[(int)Good.Wood];
        Fix64 inflows = l.ChopInflows + l.OtherInflows;
        Fix64 uses = l.HearthFire + l.E3Fuel + l.Metal + l.Goods + l.Civic + l.Structure;
        Fix64 residual = l.Opening + inflows - uses - closing;
        B28LocalWoodLedgerRows.Add($"season={l.Season} open={l.Opening.ToDoubleForDisplay():F3} chopIn={l.ChopInflows.ToDoubleForDisplay():F3} otherIn={l.OtherInflows.ToDoubleForDisplay():F3} " +
            $"effectiveChopWork={l.EffectiveChopWork.ToDoubleForDisplay():F3} hearthFire={l.HearthFire.ToDoubleForDisplay():F3} e3Fuel={l.E3Fuel.ToDoubleForDisplay():F3} " +
            $"metal={l.Metal.ToDoubleForDisplay():F3} goods={l.Goods.ToDoubleForDisplay():F3} civic={l.Civic.ToDoubleForDisplay():F3} structure={l.Structure.ToDoubleForDisplay():F3} " +
            $"close={closing.ToDoubleForDisplay():F3} residual={residual.ToDoubleForDisplay():F3} buildProgressDelta={(s.BuildProgress-l.BuildProgressStart).ToDoubleForDisplay():F3}");
        _b28LocalWoodLedger = null;
    }

    private void FinishB28PreparedDefenseLedgers()
    {
        if (!B28PreparedDefenseTraceEnabled) return;
        foreach ((int id, B28PreparedDefenseLedger l) in _b28PreparedDefenseLedgers)
        {
            if (l.Season % 8 != 0 || (uint)id >= (uint)_settlements.Count) continue;
            SettlementState s = _settlements[id];
            Fix64 close = s.Stores[(int)Good.Wood];
            Fix64 inflow = l.ChopIn + l.CivicIn + l.OtherIn;
            Fix64 use = l.Fire + l.Fuel + l.Metal + l.Goods + l.Civic + l.Structure + l.OtherUse;
            Fix64 residual = l.Opening + inflow - use - close;
            B28PreparedDefenseWorkRows.Add($"season={l.Season} settlement=s{id} target={s.BuildTarget} progress={s.BuildProgress.ToDoubleForDisplay():F2} " +
                $"proactive={l.Proactive} food={l.Food.ToDoubleForDisplay():F2} build={l.Build.ToDoubleForDisplay():F2} " +
                $"material={l.Material.ToDoubleForDisplay():F2} woodShortWork={l.WoodShortWork.ToDoubleForDisplay():F2} chopWork={l.ChopWork.ToDoubleForDisplay():F2}/{l.EffectiveChopWork.ToDoubleForDisplay():F2} " +
                $"wood={l.Opening.ToDoubleForDisplay():F2}->{close.ToDoubleForDisplay():F2} " +
                $"in[chop={l.ChopIn.ToDoubleForDisplay():F2},civic={l.CivicIn.ToDoubleForDisplay():F2},other={l.OtherIn.ToDoubleForDisplay():F2}] " +
                $"out[fire={l.Fire.ToDoubleForDisplay():F2},fuel={l.Fuel.ToDoubleForDisplay():F2},metal={l.Metal.ToDoubleForDisplay():F2},goods={l.Goods.ToDoubleForDisplay():F2},civic={l.Civic.ToDoubleForDisplay():F2},structure={l.Structure.ToDoubleForDisplay():F2},other={l.OtherUse.ToDoubleForDisplay():F2}] residual={residual.ToDoubleForDisplay():F2}");
        }
        _b28PreparedDefenseLedgers.Clear();
    }

    private void RecordLocalWoodUse(SettlementState s, Fix64 amount, string category)
    {
        RecordB13LocalWoodUse(s, amount, category);
        if (B28AffordabilityTimelineEnabled && _b28AffordabilityLedgers.TryGetValue(s.Id, out B28AffordabilityLedger? affordabilityLedger) && amount > Fix64.Zero)
        {
            if (category == "fire") affordabilityLedger.HearthFire += amount;
            else affordabilityLedger.OtherUses += amount;
        }
        if (_b28PreparedDefenseLedgers.TryGetValue(s.Id, out B28PreparedDefenseLedger? prepared) && amount > Fix64.Zero)
            switch (category)
            {
                case "fire": prepared.Fire += amount; break;
                case "fuel": prepared.Fuel += amount; break;
                case "metal": prepared.Metal += amount; break;
                case "goods": prepared.Goods += amount; break;
                case "civic": prepared.Civic += amount; break;
                case "structure": prepared.Structure += amount; break;
                default: prepared.OtherUse += amount; break;
            }
        B28LocalWoodLedger? l = _b28LocalWoodLedger;
        if (s.Id != 35 || l is null || amount <= Fix64.Zero) return;
        switch (category)
        {
            case "fire": l.HearthFire += amount; break;
            case "fuel": l.E3Fuel += amount; break;
            case "metal": l.Metal += amount; break;
            case "goods": l.Goods += amount; break;
            case "civic": l.Civic += amount; break;
            case "structure": l.Structure += amount; break;
        }
    }

    private void RecordLocalWoodInflow(SettlementState s, Fix64 amount, bool chop, bool civic = false)
    {
        RecordB13LocalWoodInflow(s, amount, chop, civic);
        if (B28AffordabilityTimelineEnabled && _b28AffordabilityLedgers.TryGetValue(s.Id, out B28AffordabilityLedger? affordabilityLedger) && amount > Fix64.Zero)
        {
            if (chop) affordabilityLedger.ChopInflows += amount;
            else if (civic) affordabilityLedger.CivicInflows += amount;
            else affordabilityLedger.OtherInflows += amount;
        }
        if (_b28PreparedDefenseLedgers.TryGetValue(s.Id, out B28PreparedDefenseLedger? prepared) && amount > Fix64.Zero)
        {
            if (chop) prepared.ChopIn += amount;
            else if (civic) prepared.CivicIn += amount;
            else prepared.OtherIn += amount;
        }
        B28LocalWoodLedger? l = _b28LocalWoodLedger;
        if (s.Id != 35 || l is null || amount <= Fix64.Zero) return;
        if (chop) l.ChopInflows += amount; else l.OtherInflows += amount;
    }
    public const int SeasonTicks = 150;
    public const int SnapshotVersion = 30;
    /// <summary>The non-Fief Iron chapter's snapshot version: 31 added the tool-work tail (<see cref="WriteToolWorkFlags"/>); Bronze keeps <see cref="SnapshotVersion"/> unchanged.</summary>
    public const int IronSnapshotVersion = 31;
    private const int FiefSnapshotVersion = 50;
    private const int ModernGridSnapshotVersion = 51;
    private const int ModernClimateSnapshotVersion = 52;
    private const int ModernOilSnapshotVersion = 53;
    private const int ModernResearchLabSnapshotVersion = 54;
    private const int ModernPreOpenPitSnapshotVersion = 55;
    private const int ModernPreviousSnapshotVersion = 56;
    private const int ModernReactorSnapshotVersion = 57;
    private const int ModernTransportSnapshotVersion = 58;
    private const int ModernMaterialsSnapshotVersion = 59;
    private const int ModernAirfieldSnapshotVersion = 60;
    private const int ModernNuclearWorldSnapshotVersion = 63;
    private const int ModernPreLaunchSnapshotVersion = 63;
    private const int ModernPreBauxiteReserveSnapshotVersion = 64;
    private const int ModernPreFalloutMortalitySnapshotVersion = 65;
    private const int ModernPreAquacultureSnapshotVersion = 66;
    private const int ModernPreArcFurnaceSnapshotVersion = 67;
    private const int ModernPreTerritoryCohesionSnapshotVersion = 68;
    private const int ModernPreNuclearWinterDurationSnapshotVersion = 69;
    private const int ModernSnapshotVersion = 70;
    internal int FiefSnapshotVersionForRestore { get; private set; } = FiefSnapshotVersion;
    private bool _fiefCraftNeedsMigration;
    private bool _toolWorkTailPresent;
    private bool _fiefBowGoodsNeedRead;
    private const int Radius = 3;
    /// <summary>The Bronze value of <see cref="MaxEra"/>: a civilization past KEY-4 stays at era 3 here (docs/MVP/22 §3.1).</summary>
    private const int BronzeMaxEra = 3;

    /// <summary>
    /// The last era whose projects the economy applies. Bronze unless the match carries chapter rules that say otherwise
    /// (docs/MVP/25 §3); the research system holds the matching ceiling and both are set together by <c>MatchModel</c>.
    /// </summary>
    public int MaxEra { get; init; } = BronzeMaxEra;

    private static readonly ulong ClimateStream = Hash64.OfString("economy.climate");
    private static readonly ulong BirthStream = Hash64.OfString("economy.birth");
    private static readonly ulong MortalityStream = Hash64.OfString("economy.mortality");
    private static readonly ulong DeathCauseStream = Hash64.OfString("economy.death-cause");
    // The fixed hazard ledgers cover the original age-related and seasonal causes. Direct nuclear casualties and
    // fallout-attributed deaths are recorded separately so old snapshot counter layouts stay readable.
    private const int DeathCauseCount = (int)EconomyDeathCause.Senescence + 1;
    private static readonly ulong IllnessStream = Hash64.OfString("economy.illness");
    private static readonly ulong WoundStream = Hash64.OfString("economy.wound");
    private static readonly ulong HuntingWoundStream = Hash64.OfString("economy.hunting-wound");
    private static readonly ulong FissionStream = Hash64.OfString("economy.fission");
    private static readonly ulong DroughtStream = Hash64.OfString("economy.drought");
    private static readonly ulong FloodStream = Hash64.OfString("economy.flood");
    private static readonly ulong HerdCrashStream = Hash64.OfString("economy.herd-crash");
    private static readonly ulong HerdBehaviorStream = Hash64.OfString("economy.herd-behavior");
    private static readonly ulong WildfireStream = Hash64.OfString("economy.wildfire");
    private const int NaturalRegionSize = 8;
    private static readonly Fix64[] WinterMultipliers =
    {
        Fix64.FromInt(2), Fix64.Parse("1.7"), Fix64.Parse("1.4"), Fix64.Parse("1.25"),
        Fix64.Parse("1.2"), Fix64.Parse("1.15"), Fix64.Parse("1.1"), Fix64.Parse("1.08"),
        Fix64.Parse("1.05"), Fix64.Parse("1.05"),
    };
    private const int CauseCount = 8;
    // Provisional E0–E2 episode assumptions: two seasons untreated, 16% onset per available
    // season. Treated illness lasts one season (16% coverage gives MED-01's mean ×0.96);
    // two-season wounds reach about 28% coverage (MED-02's mean approximately ×0.92).
    // These are visible care episodes; the baseline hazards also include acute unobserved cases.
    private static readonly Fix64 HealthEpisodeChance = Fix64.Parse("0.16");
    private static readonly Fix64 CarePatientWork = Fix64.Parse("0.1");
    // Maximum base adult work at high Cohesion, including the Fief Clock Tower's 5% multiplier.
    private static readonly Fix64 MaximumCareWork = Fix64.FromRatio(115, 100) * Fix64.FromRatio(105, 100);
    private const byte HealerRole = 1;
    private const byte MidwifeRole = 2;
    // §10.9 specifies the ten-tick loss condition, but no fuel or work rate. The
    // deterministic E0–E2 implementation uses 1 wood per season and 0.1 ws per keeper.
    private static readonly Fix64 FireFuelPerTick = Fix64.One / SeasonTicks;
    private static readonly Fix64 HearthFuelPerTick = Fix64.Parse("1.5") / SeasonTicks;
    private static readonly Fix64 WinterHearthFuelPerTick = Fix64.FromInt(3) / SeasonTicks;
    private static readonly Fix64 FireKeepingWork = Fix64.Parse("0.1");
    private static readonly Fix64 DaughterShare = Fix64.Parse("0.4");
    private static readonly Fix64 MinimumDaughterPopulation = Fix64.FromInt(6);
    private static readonly Fix64 SustainableFishTakeShare = Fix64.Parse("0.6");

    private enum Good : byte
    {
        Plant, Meat, Roots, Nuts, WildGrain, Grain, Fish, DriedFood,
        Wood, Stone, Flint, Clay, Fiber, Hide, Bone, Cord, Leather, Wrap, Tailored, ClothGarment,
        Stick, Club, Spear, Basket, Sickle, Tool1, Tool2, Tool3, Tool4, Tool5, Tool6, Tool7,
        Fruit, Straw, Sapling, Mudbrick, SpearThrower, Bow, Harpoon, FishingKit, Net,
        Count
    }

    private enum Structure : byte
    {
        Hearth, LeanTo, HideTent, PitHouse, WattleHouse, MudbrickHouse, Longhouse,
        StoragePit, DryingRack, Granary, Kiln, Quern, ThornBarrier, Lookout, Weir,
        Field, Pasture, Orchard, Hillfort, StoneWalls, Palisade,
        // Appended for the unlocks that did nothing (docs/MVP/29). Hashed only while non-zero; the no-build sentinel stays at StructureNoneHashed.
        Totem, Marker, Shrine, SignalPost, PottersWorkshop, Count
    }

    /// <summary>The value the checksum has always written for "nothing queued" (Structure.Count before the appended kinds).</summary>
    private const byte StructureNoneHashed = 21;
    private const int StructureKindsFirst = (int)Structure.Palisade + 1;

    private enum SkillFamily : byte { Forage, Hunt, Fish, Farm, Chop, Gather, Herd, Count }

    private const int MaxSkillLevel = 10;
    private static readonly Fix64 SkillWorkPerLevel = Fix64.FromInt(4);
    private static readonly Fix64 VeteranSkillWorkPerLevel = Fix64.FromInt(8);

    private readonly record struct HazardBreakdown(
        Fix64 Endemic, Fix64 Epidemic, Fix64 Starvation, Fix64 Exposure,
        Fix64 Injury, Fix64 Predators, Fix64 Violence, Fix64 Senescence, Fix64 WinterShortfall,
        Fix64 NuclearFallout)
    {
        public Fix64 Total => Endemic + Epidemic + Starvation + WinterShortfall + Exposure + Injury + Predators + Violence + Senescence + NuclearFallout;
    }

    private readonly record struct ScoutPlan(int FirstFigure, int SecondFigure, Fix64 Work)
    {
        public static ScoutPlan Empty => new(-1, -1, Fix64.Zero);
        public bool Contains(int figureIndex) => figureIndex == FirstFigure || figureIndex == SecondFigure;
    }

    private sealed class FigureState
    {
        public long Id;
        /// <summary>Current position in the canonical global figure list; rebuilt after compaction and restore.</summary>
        public int Index;
        public int Civilization;
        public int SettlementId;
        public int Age;
        public bool Female;
        /// <summary>Whether the figure used any metal-tool work in the preceding completed season.</summary>
        public bool WorkedWithToolLastSeason;
        public Fix64 Health = Fix64.One;
        public Fix64 Hunger;
        public Fix64 Warmth = Fix64.One;
        public Fix64 Rest = Fix64.One;
        public Fix64 Belonging = Fix64.FromRatio(7, 10);
        public byte PregnancySeasons;
        public EconomyJob Job;
        public Fix64 WorkThisSeason;
        public Fix64 HuntWorkThisSeason;
        public Fix64 HuntingInjuryHazard;
        public byte IllnessSeasons;
        public byte WoundSeasons;
        public bool DiseaseTreated;
        public bool WoundTreated;
        public bool MidwifeAttended;
        public byte CareRolesThisSeason;
        public Fix64 CareWorkThisSeason;
        public Fix64 FireWorkThisSeason;
        public byte[] SkillLevels = new byte[(int)SkillFamily.Count];
        public Fix64[] SkillPractice = new Fix64[(int)SkillFamily.Count];
        /// <summary>The metal tool kit in hand: 0 none (the settlement's stone tools), 8, 9 or 10 (docs/MVP/23 §4.1).</summary>
        public byte Kit;
        /// <summary>Work-seasons of tool work left before the kit is due for replacement; negative in the dormancy tail.</summary>
        public Fix64 KitLeft;
        /// <summary>The metal or craft task done this season (<see cref="MetalTask"/>), which research reads as practice.</summary>
        public byte Task;
        /// <summary>The mining camp the figure works at, or -1 (docs/MVP/22 §5.2).</summary>
        public int Camp = -1;
        /// <summary>The E3 role the figure holds (<see cref="Role"/>): a Priest or a Scribe works it all season (docs/MVP/23 §9).</summary>
        public byte Role;
        /// <summary>Caught this season's outbreak (docs/MVP/09 §10.3); set at the season start.</summary>
        public bool Infected;
    }

    private sealed class FoodNeedPrefix
    {
        public int Version = -1;
        public Fix64[] Normal = Array.Empty<Fix64>();
        public Fix64[] Cold = Array.Empty<Fix64>();
    }

    private sealed class SettlementState
    {
        public int Id;
        /// <summary>Invalidates derived resident-age demand prefixes; never serialized or hashed.</summary>
        public int ResidentVersion;
        public int Civilization;
        public int SiteTile;
        /// <summary>Ochre collected before the Bronze goods store is activated.</summary>
        public Fix64 SurfaceOchre;
        /// <summary>Faith &amp; Fief chapter's crossbows and longbows (docs/MVP/36); null until a levy arm is stocked.</summary>
        public Fix64[]? FiefGoods;
        /// <summary>Discovery chapter's coal and coke (docs/MVP/38); null until one is stocked, and never set outside a Discovery match.</summary>
        public Fix64[]? DiscoveryGoods;
        /// <summary>Industry chapter's rails, dynamite and cement (docs/MVP/41 §5.1); null until one is stocked, and never set outside an Industry match.</summary>
        public Fix64[]? IndustryGoods;
        /// <summary>Modern crude oil and refined fuel (docs/MVP/42 §5.2); null until one is stocked, and never set outside a Modern match.</summary>
        public Fix64[]? ModernGoods;
        /// <summary>Modern grid coverage last prepared for the next season; absent from all non-Modern hashes and snapshots.</summary>
        public Fix64 ModernGridCoverage;
        /// <summary>Coal and refined fuel consumed by this settlement's power stations while preparing the current grid allocation.</summary>
        public Fix64 ModernGridFuelUsed;
        /// <summary>Motor fuel burned by this settlement this season, for the Modern pollution and emissions readout.</summary>
        public Fix64 ModernMotorFuelUsed;
        /// <summary>Power units this town's atmospheric engines delivered to the shared ledger in the latest season, after pumping (docs/MVP/38 §5.1); zero outside Discovery.</summary>
        public Fix64 EngineUnits;
        /// <summary>Whether the engines drained this town's flooded coal seams in the latest season.</summary>
        public bool EnginePumping;
        public readonly Fix64[] Stores = new Fix64[(int)Good.Count];
        /// <summary>Stock of every store slot at the last season end, for the era report's goods-gained readout (never hashed).</summary>
        public Fix64[]? GainBaseline;
        // Remaining work capacity across each fractional inventory of tools.
        public readonly Fix64[] ToolRemainingWork = new Fix64[(int)Good.Count];
        public readonly int[] Structures = new int[(int)Structure.Count];
        public readonly List<int> FieldTiles = new();
        public readonly List<OrchardPlot> OrchardPlots = new();
        public Fix64 FoodSecurity = Fix64.One;
        // Diagnostic snapshot taken at the same point FoodSecurity is computed.
        // This does not participate in simulation decisions.
        public Fix64 LastSeasonFoodStoresBeforeConsumption;
        // Diagnostic food ledger of the last completed season, for the player's Stores view (LivingEconomyModel.Readouts.cs).
        // Never hashed, snapshotted or read by a decision.
        public readonly Fix64[] LedgerStartStores = new Fix64[FoodGoodCount];
        public readonly Fix64[] LedgerGathered = new Fix64[FoodGoodCount];
        public Fix64 LedgerStart, LedgerBeforeEat, LedgerNeed, LedgerEaten, LedgerAfterSpoil, LedgerEnd;
        /// <summary>Net late food transfers after LedgerAfterSpoil; readout-only, never hashed or snapshotted.</summary>
        public Fix64 LedgerModernFoodTransfers;
        /// <summary>Whether this town's food ledger has been finalized in the current Modern season; readout-only and transient.</summary>
        public bool LedgerFoodFinalizedThisSeason;
        public bool LedgerValid;
        // Per action (forage, hunt, fish, farm, chop): work assigned and applied after tools, output asked for and taken (units),
        // and the food (rations) or wood the action added; plus the labor split, the food-share rule that fired, rations eaten
        // by food good, and the expected deaths by cause.
        public readonly Fix64[] LedgerAssigned = new Fix64[ActionLedgerKinds];
        public readonly Fix64[] LedgerApplied = new Fix64[ActionLedgerKinds];
        public readonly Fix64[] LedgerRequested = new Fix64[ActionLedgerKinds];
        public readonly Fix64[] LedgerHarvested = new Fix64[ActionLedgerKinds];
        public readonly Fix64[] LedgerOutput = new Fix64[ActionLedgerKinds];
        public readonly Fix64[] LedgerEatenByGood = new Fix64[FoodGoodCount];
        public readonly Fix64[] LedgerHazard = new Fix64[DeathCauseCount];
        public Fix64 LedgerCapacity, LedgerPlannable, LedgerFoodWork, LedgerBuildWork, LedgerMaterialWork, LedgerHerdWork, LedgerCivicWork;
        public byte LedgerFoodShareRule;
        public Fix64 LateWinterForecast = Fix64.One;
        public Fix64 LateWinterFoodShare = Fix64.One;
        public Fix64 FarmWorkThisYear;
        public Fix64 BuildProgress;
        public Fix64 DryingMudbrick;
        public Structure BuildTarget;
        public int Fissions;
        public int LastFissionSeason = -1000;
        public int LastIronHolderShareSeason = -1000;
        public Fix64 Cohesion = Fix64.One;
        /// <summary>Counterfactual Cohesion used for territory claims, without Modern soft-claim pressure.</summary>
        public Fix64 TerritoryCohesion = Fix64.One;
        public Fix64 DomesticSmallStock;
        public Fix64 DomesticCattle;
        public Fix64 DomesticPigs;
        public bool FissionPending;
        /// <summary>A walled settlement's field and pasture output is cut while it is under investment (22 §7.4).</summary>
        public bool UnderInvestment;
        public ScoutPolicy ScoutPolicy = ScoutPolicy.Auto;
        public bool FireLit;
        public long FireKeeperId = -1;
        public byte UnattendedFireTicks;
        /// <summary>The Bronze Age economy of the settlement (metal stores and structures), null before its civilization's KEY-3.</summary>
        public MetalState? Metal;
        /// <summary>The early state of the settlement (tier, civic structures, Cohesion terms, outbreaks), null before its civilization's KEY-3.</summary>
        public CivicState? Civic;
    }

    private sealed class WildHerdState
    {
        public int Id;
        public HerdSpecies Species;
        public int HomeTile;
        public int CurrentTile;
        public Fix64 CurrentAnimals;
        public Fix64 Fear;
        public int AwaySeasons;
        public int LastHuntCrashCivilization = -1;
        public int TamingYear;
        public Fix64 TamingLimitThisYear;
        public Fix64 TamedThisYear;
    }

    private sealed class OrchardPlot
    {
        public int Tile;
        public int AgeSeasons;
    }

    private readonly record struct ArchetypeProfile(
        Fix64 Fertility,
        Fix64 FoodCapacity,
        Fix64 AdultMortality,
        Fix64 LeanShareAdjustment);

    private readonly ulong _seed;
    private readonly EconomyContent _content;
    private readonly EconomyEffect[][] _methodEffectsByAction;
    private readonly WorldEconomyInput _world;
    private readonly ulong _contentFingerprint;
    private readonly ChapterMode _contentFingerprintMode;
    private readonly Fix64[] _forageStock;
    private readonly Fix64[] _herdFoodStock;
    // Derived from individual herd state in herd-id order alongside _herdFoodStock.
    private readonly Fix64[] _wildHerdFoodGrowthPerYear;
    private readonly Fix64[] _wildHerdFoodGrowthWithWildfirePerYear;
    private readonly Fix64[] _woodStock;
    private readonly Fix64[] _fishStock;
    private readonly Fix64[] _stoneStock;
    private readonly Fix64[] _clayStock;
    private readonly Fix64[] _flintStock;
    private readonly Fix64[] _ochreStock;
    private readonly Fix64[] _soil;
    private readonly byte[] _wildfireSeasonsRemaining;
    private readonly WildHerdState[] _wildHerds;
    private readonly bool _hasIndividualHerds;
    private readonly int[][] _rangeTiles;
    private readonly int[][] _fortificationRangeTiles;
    private readonly List<int>?[] _settlementSitesWithinTwoByTile;
    private readonly int[] _settlementAtTile;
    private readonly int[] _settlementTooCloseStamp;
    private int _settlementExclusionGeneration;
    private readonly List<int> _fissionCandidateTilesScratch = new(768);
    /// <summary>The reserved core radius (content <c>SettlementCoreRadius</c>, docs/MVP/31 §3.1), below the working range.</summary>
    private readonly int _coreRadius;
    /// <summary>Per tile: no valuable deposit lies in the core a settlement on it would have (docs/MVP/31 §3.3, WP4).</summary>
    private readonly bool[] _coreClean;
    /// <summary>Static gate direction and ring-two usability, derived from immutable world geography (docs/MVP/31b §2.2).</summary>
    private readonly byte[] _coreFront;
    private readonly bool[] _outerUsable;
    private readonly int _coreHomesFirst;
    private readonly int _coreHomesStep;
    // Derived from settlement sites in list order. A tile keeps the same first owner as new settlements append.
    private int[]? _forageSettlementByTile;
    private int _forageSettlementCountAtBuild = -1;
    private readonly Fix64[] _siteFoodScores;
    private readonly int[] _fieldOwner;
    private readonly bool[] _tendedStandYieldBonus;
    private readonly int[] _riverComponentByTile;
    // Derived from structure counts in settlement-id order; one river tile can host one weir.
    private readonly int[] _weirOwner;
    private readonly bool[][] _completedProjects;
    // Derived from completed projects and immutable content effects. Lazy so snapshots need not serialize it.
    private Fix64[]? _reachableForageShareCache;
    private bool[]? _reachableForageShareCacheValid;
    private readonly EconomyArchetype[] _archetypes;
    private readonly bool _gentleStart;
    private readonly List<SettlementState> _settlements = new();
    private readonly List<FigureState> _figures = new();
    private readonly List<int> _pendingDeathIndexes = new();
    // The global figure list remains the canonical id-ordered serialization/checksum sequence. These derived,
    // id-ordered resident lists make settlement-local work proportional to that settlement's population instead
    // of repeatedly filtering every person in the world.
    private readonly List<List<FigureState>> _residentsBySettlement = new();
    private readonly List<FoodNeedPrefix> _foodNeedPrefixes = new();
    // Scratch work matrix used by PlanAndWork. Values are cleared for the previous
    // settlement's rows before the matrix is reused; this is derived state and is
    // intentionally absent from snapshots.
    private Fix64[,] _actionWorkScratch = new Fix64[0, (int)SkillFamily.Count];
    private Fix64[] _toolWorkScratch = Array.Empty<Fix64>();
    private readonly List<int> _actionWorkTouchedRows = new();
    private readonly List<long> _seasonDeathIdsScratch = new();
    private readonly List<FigureState> _seasonBirthMothersScratch = new();
    // Harness-only fixed-world counterfactual. The shadow pregnancies are intentionally not
    // serialized or hashed; they never add people or alter live fertility and mortality.
    private sealed class ModernE7FertilityShadowState
    {
        public int StartSeason;
        public int LastSeason;
        public long FigureIdExclusive;
        public int CohortWomen;
        public long FertileWomanSeasons;
        public long LiveConceptions;
        public long E7Conceptions;
        public long LiveDeliveries;
        public long E7Deliveries;
        public readonly Dictionary<long, byte> PregnancySeasonsByFigure = new();
    }
    private readonly Dictionary<int, ModernE7FertilityShadowState> _modernE7FertilityShadowByCiv = new();
    private readonly int[] _lastDeathsByCause = new int[DeathCauseCount];
    private readonly int[] _lastDeathsByCauseAndAgeBand = new int[DeathCauseCount * 3];
    private readonly Fix64[] _lastExpectedHazardsByCauseAndAgeBand = new Fix64[DeathCauseCount * 3];
    private readonly Fix64[] _lastExpectedHazardsByExactAgeAndCause = new Fix64[DeathCauseCount * 100];
    private readonly Fix64[] _lastExpectedWinterShortfallByExactAge = new Fix64[100];
    private readonly int[] _lastNuclearFalloutDeathsByAgeBand = new int[3];
    private readonly Fix64[] _lastExpectedNuclearFalloutHazardsByAgeBand = new Fix64[3];
    private readonly Fix64[] _lastExpectedNuclearFalloutHazardsByExactAge = new Fix64[100];
    // A7 telemetry sampled after GOV-04 redistribution and before seasonal production/consumption.
    // This is diagnostic-only state and does not affect simulation decisions or outcomes.
    private Fix64[] _lastSeasonReachableFoodStores = Array.Empty<Fix64>();
    private Fix64[] _lastSeasonFoodNeed = Array.Empty<Fix64>();
    private readonly List<EconomyDeathEvent> _lastDeathEvents = new();
    private readonly List<string> _deathStateTraces = new();
    internal bool[]? DeathStateTraceCivsForDiagnostics { get; set; }
    internal IReadOnlyList<string> DeathStateTraces => _deathStateTraces;
    private readonly List<string> _scoutDecisionTraces = new();
    internal bool[]? ScoutDecisionTraceCivsForDiagnostics { get; set; }
    internal IReadOnlyList<string> ScoutDecisionTraces => _scoutDecisionTraces;
    // Per-season report-only attribution, intentionally excluded from snapshots and checksums.
    private readonly SortedList<int, FoodWorkAttribution> _foodWorkAttribution = new();
    private readonly SortedList<int, FertilityAttribution> _fertilityAttribution = new();
    public bool FoodWorkAttributionTraceEnabled { get; set; }
    /// <summary>Harness-only E7 fertility shadow, using the same women, world conditions and keyed rolls.</summary>
    public bool ModernE7FertilityShadowDiagnosticsEnabled { get; set; }
    /// <summary>Report-only estimate at pending fissions; never serialized, hashed, or read by simulation decisions.</summary>
    public bool FissionOperatingFoodMarginTraceEnabled { get; set; }
    /// <summary>Controlled candidate: preserve last-season active Iron-kit coverage on both sides of settlement fission.</summary>
    internal bool IronFissionCoveragePreservingForDiagnostics { get; set; }
    public int[]? FissionOperatingFoodMarginCivsForDiagnostics { get; set; }
    private readonly List<string> _fissionOperatingFoodMarginTraces = new();
    public IReadOnlyList<string> FissionOperatingFoodMarginTraces => _fissionOperatingFoodMarginTraces;
    public bool[]? SkipScoutsWhenFoodShortForCivsForDiagnostics { get; set; }
    public Fix64?[]? PreE3FissionThresholdScaleOverridesForDiagnostics { get; set; }
    public bool PreE3FissionThresholdOverrideInitialSettlementsOnlyForDiagnostics { get; set; }
    public bool PreE3FissionThresholdOverrideFirstGenerationDaughtersOnlyForDiagnostics { get; set; }
    private readonly SortedSet<int> _firstGenerationDaughterSettlementIdsForDiagnostics = new();
    internal Fix64? BuilderFertilityMultiplierForDiagnostics { get; set; }
    internal Fix64? GrowerFertilityMultiplierForDiagnostics { get; set; }
    /// <summary>Harness-only Warlord famine-work counterfactual; leaves ordinary food shares unchanged.</summary>
    public bool[]? FullFoodWorkWhenShortForCivsForDiagnostics { get; set; }
    // Harness-only counterfactual control. Intentionally excluded from model state,
    // snapshots, and checksums; unset unless a bounded diagnostic explicitly opts in.
    private int _deferredFissionCivForDiagnostics = -1;
    private int _deferredFissionSettlementForDiagnostics = -1;
    private int _deferredFissionUntilSeasonForDiagnostics = -1;

    public void DeferFissionForDiagnostics(int civ, int settlementId, int firstAllowedSeason)
    {
        if (civ < 0 || settlementId < 0 || firstAllowedSeason < 0)
            throw new ArgumentOutOfRangeException(nameof(firstAllowedSeason));
        _deferredFissionCivForDiagnostics = civ;
        _deferredFissionSettlementForDiagnostics = settlementId;
        _deferredFissionUntilSeasonForDiagnostics = firstAllowedSeason;
    }
    private long _tick;
    private long _seasonsCompleted;
    // Derived within one season end: forest stands whose deadwood a settlement has burned this season.
    private bool[]? _deadwoodUsed;
    private long _nextFigureId;
    private bool _lastWinterWasHarsh;
    private Fix64 _winterForageMultiplier = Fix64.Parse("1.08");

    public LivingEconomyModel(ulong seed, EconomyContent content, WorldEconomyInput world)
        : this(seed, content, world, ReadOnlySpan<EconomyArchetype>.Empty)
    {
    }

    public LivingEconomyModel(ulong seed, EconomyContent content, WorldEconomyInput world,
        ReadOnlySpan<EconomyArchetype> archetypes, bool gentleStart = false,
        ChapterMode contentFingerprintMode = ChapterMode.Bronze)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(world);
        if (world.CivilizationCount != 4)
            throw new ArgumentException("The current M2 world and M3 economy support four civilizations.", nameof(world));
        if (!archetypes.IsEmpty && archetypes.Length != world.CivilizationCount)
            throw new ArgumentException("An archetype must be supplied for each civilization.", nameof(archetypes));

        _seed = seed;
        _gentleStart = gentleStart;
        _content = content;
        _contentFingerprintMode = contentFingerprintMode;
        // The chapter is already known when MatchModel constructs the economy. Set the backing
        // mode flags before InitializeBronze seeds chapter-specific ore; init-property setters
        // run only after this constructor returns and would otherwise leave Fief deposits empty.
        // Keep the signed-off Iron initialization order unchanged; Fief needs its containing chain
        // active from initialization because its additional ores/state are seeded at construction.
        _ironChain = contentFingerprintMode is ChapterMode.Fief or ChapterMode.Discovery or ChapterMode.Industry or ChapterMode.Modern;
        _fiefChain = contentFingerprintMode is ChapterMode.Fief or ChapterMode.Discovery or ChapterMode.Industry or ChapterMode.Modern;
        _discoveryChain = contentFingerprintMode is ChapterMode.Discovery or ChapterMode.Industry or ChapterMode.Modern;
        _industryChain = contentFingerprintMode is ChapterMode.Industry or ChapterMode.Modern;
        _modernChain = contentFingerprintMode == ChapterMode.Modern;
        _methodEffectsByAction = BuildMethodEffectsByAction(content);
        _world = world;
        _archetypes = new EconomyArchetype[world.CivilizationCount];
        if (archetypes.IsEmpty) Array.Fill(_archetypes, EconomyArchetype.Balanced);
        else archetypes.CopyTo(_archetypes);
        for (int i = 0; i < _archetypes.Length; i++)
            if (!Enum.IsDefined(_archetypes[i]))
                throw new ArgumentOutOfRangeException(nameof(archetypes), $"Unknown archetype value {(byte)_archetypes[i]}.");
        _contentFingerprint = FingerprintContent(content, contentFingerprintMode);
        _forageStock = new Fix64[world.TileCount];
        _herdFoodStock = new Fix64[world.TileCount];
        _wildHerdFoodGrowthPerYear = new Fix64[world.TileCount];
        _wildHerdFoodGrowthWithWildfirePerYear = new Fix64[world.TileCount];
        _woodStock = new Fix64[world.TileCount];
        _fishStock = new Fix64[world.TileCount];
        _stoneStock = new Fix64[world.TileCount];
        _clayStock = new Fix64[world.TileCount];
        _flintStock = new Fix64[world.TileCount];
        _ochreStock = new Fix64[world.TileCount];
        _soil = new Fix64[world.TileCount];
        _wildfireSeasonsRemaining = new byte[world.TileCount];
        _hasIndividualHerds = world.Herds.Length > 0;
        _wildHerds = new WildHerdState[world.Herds.Length];
        for (int i = 0; i < _wildHerds.Length; i++)
        {
            WorldHerd input = world.Herd(i);
            Fix64 animals = Fix64.FromInt(input.InitialAnimalCount);
            _wildHerds[i] = new WildHerdState
            {
                Id = input.Id, Species = input.Species, HomeTile = input.Tile, CurrentTile = input.Tile,
                CurrentAnimals = animals, TamingYear = 0,
                TamingLimitThisYear = animals * Fix64.Parse("0.2"),
            };
        }
        _fieldOwner = new int[world.TileCount];
        Array.Fill(_fieldOwner, -1);
        _tendedStandYieldBonus = new bool[world.TileCount];
        _riverComponentByTile = BuildRiverComponents(world);
        _weirOwner = new int[world.TileCount];
        Array.Fill(_weirOwner, -1);
        for (int tile = 0; tile < world.TileCount; tile++)
        {
            WorldEconomyTile input = world.Tile(tile);
            _forageStock[tile] = input.InitialForage / Fix64.Parse("0.4");
            _herdFoodStock[tile] = input.InitialHerdFood;
            _woodStock[tile] = input.InitialWood;
            _fishStock[tile] = input.InitialFish;
            _stoneStock[tile] = input.InitialStoneStock;
            _clayStock[tile] = input.InitialClayStock;
            _flintStock[tile] = input.InitialFlintStock;
            WorldDeposit deposit = world.Deposit(tile);
            if (deposit.Kind == DepositKind.Ochre) _ochreStock[tile] = Fix64.FromInt(deposit.Tier);
            _soil[tile] = input.SoilFertility;
        }
        if (_hasIndividualHerds) RebuildWildHerdFoodStock();
        _rangeTiles = BuildRangeTiles(world, Radius);
        _fortificationRangeTiles = BuildRangeTiles(world, 4);
        _settlementSitesWithinTwoByTile = new List<int>?[world.TileCount];
        _settlementAtTile = new int[world.TileCount];
        Array.Fill(_settlementAtTile, -1);
        _settlementTooCloseStamp = new int[world.TileCount];
        _coreRadius = Math.Clamp(content.Constant("SettlementCoreRadius", Fix64.FromInt(DefaultSettlementCoreRadius)).FloorToInt(), 0, Radius - 1);
        _coreClean = BuildCoreClean(world, BuildRangeTiles(world, _coreRadius));
        _coreFront = BuildCoreFront(world);
        _outerUsable = BuildOuterUsable(world);
        _coreHomesFirst = Math.Max(0, content.Constant("SettlementCoreHomesFirst", Fix64.FromInt(120)).FloorToInt());
        _coreHomesStep = Math.Max(0, content.Constant("SettlementCoreHomesStep", Fix64.FromInt(60)).FloorToInt());
        _siteFoodScores = new Fix64[world.TileCount];
        for (int tile = 0; tile < world.TileCount; tile++) _siteFoodScores[tile] = SiteFoodScore(tile);

        int projectCount = ProjectArrayLength(content);
        _completedProjects = new bool[world.CivilizationCount][];
        for (int civ = 0; civ < _completedProjects.Length; civ++)
        {
            _completedProjects[civ] = new bool[projectCount];
            var settlement = NewSettlement(civ, world.StartingTile(civ));
            _settlements.Add(settlement);
            IndexSettlementSite(settlement);
            SeedPopulation(settlement);
            settlement.Stores[(int)Good.Plant] = Fix64.FromInt(3);
            settlement.Stores[(int)Good.Meat] = Fix64.FromInt(2);
            settlement.Stores[(int)Good.Nuts] = Fix64.FromInt(5);
        }
        InitializeBronze();
        // Recipe tables are compiled during InitializeBronze, so select the appropriate table
        // only after compilation has populated the chapter-specific arrays.
        if (_fiefChain) _compiledRecipes = _allRecipes;
        else if (_ironChain) _compiledRecipes = _ironChainRecipes;
        ConfigureMetalRecipeExecutionOrder();
    }

    public long Tick => _tick;
    public long SeasonsCompleted => _seasonsCompleted;
    public int CivilizationCount => _completedProjects.Length;
    public int SettlementCount => _settlements.Count;
    public int FigureCount => _figures.Count;
    public int WildHerdCount => _wildHerds.Length;
    public bool LastWinterWasHarsh => _lastWinterWasHarsh;
    /// <summary>Seasonal mortality counts by underlying health hazard; direct strikes and fallout deaths are represented separately.</summary>
    public ReadOnlySpan<int> LastDeathsByCause => _lastDeathsByCause;
    public int LastDeathEventCount => _lastDeathEvents.Count;
    public EconomyDeathEvent LastDeathEvent(int index) => _lastDeathEvents[index];
    public int LastDeathEventCountByCause(EconomyDeathCause cause)
    {
        int count = 0;
        foreach (EconomyDeathEvent death in _lastDeathEvents)
            if (death.Cause == cause) count++;
        return count;
    }

    /// <summary>Seasonal deaths attributed to local nuclear fallout, by child/adult/elder age band.</summary>
    public int LastNuclearFalloutDeathsByAgeBand(int ageBand)
    {
        if (ageBand < 0 || ageBand >= 3) throw new ArgumentOutOfRangeException(nameof(ageBand));
        return _lastNuclearFalloutDeathsByAgeBand[ageBand];
    }

    /// <summary>Expected fallout-attributed hazard summed over figures at risk in an age band at the last season boundary.</summary>
    public Fix64 LastExpectedNuclearFalloutHazardByAgeBand(int ageBand)
    {
        if (ageBand < 0 || ageBand >= 3) throw new ArgumentOutOfRangeException(nameof(ageBand));
        return _lastExpectedNuclearFalloutHazardsByAgeBand[ageBand];
    }

    /// <summary>Expected fallout-attributed hazard summed over figures of an exact age at the last season boundary.</summary>
    public Fix64 LastExpectedNuclearFalloutHazardByExactAge(int age)
    {
        if (age < 0 || age >= 100) throw new ArgumentOutOfRangeException(nameof(age));
        return _lastExpectedNuclearFalloutHazardsByExactAge[age];
    }

    /// <summary>
    /// Whether the deterministic cause-selection draw for a last-season death landed in the conditional Winter shortfall
    /// hazard, rather than the unconditional baseline starvation hazard. This replays the cause stream and does not
    /// change simulation state or the random sequence.
    /// </summary>
    public bool IsLastDeathAttributedToWinterShortfall(int index)
    {
        if ((uint)index >= (uint)_lastDeathEvents.Count || _seasonsCompleted <= 0) return false;
        EconomyDeathEvent death = _lastDeathEvents[index];
        if (death.Cause != EconomyDeathCause.Starvation || death.WinterShortfallHazard <= Fix64.Zero) return false;
        Pcg32 selection = Pcg32.ForStream(_seed, DeathCauseStream, (ulong)death.FigureId, _seasonsCompleted - 1);
        return IsWinterShortfallCauseDraw(death, selection.NextFix01() * death.TotalHazard);
    }

    internal static bool IsWinterShortfallCauseDraw(EconomyDeathEvent death, Fix64 target)
    {
        if (death.Cause != EconomyDeathCause.Starvation || death.WinterShortfallHazard <= Fix64.Zero) return false;
        target -= death.EndemicHazard;
        target -= death.EpidemicHazard;
        Fix64 baselineStarvation = death.StarvationHazard - death.WinterShortfallHazard;
        return target >= baselineStarvation && target < death.StarvationHazard;
    }

    /// <summary>Food inventory immediately before ration consumption in the last completed season.</summary>
    public Fix64 LastSeasonFoodStoresBeforeConsumption(int settlementIndex)
        => _settlements[settlementIndex].LastSeasonFoodStoresBeforeConsumption;

    /// <summary>Food stores after season-start redistribution, before work and consumption.</summary>
    public Fix64 LastSeasonReachableFoodStores(int settlementIndex)
        => (uint)settlementIndex < (uint)_lastSeasonReachableFoodStores.Length
            ? _lastSeasonReachableFoodStores[settlementIndex]
            : Fix64.Zero;

    /// <summary>Exact seasonal food need at season start, including the under-investment adjustment.</summary>
    public Fix64 LastSeasonFoodNeed(int settlementIndex)
        => (uint)settlementIndex < (uint)_lastSeasonFoodNeed.Length
            ? _lastSeasonFoodNeed[settlementIndex]
            : Fix64.Zero;
    public ReadOnlySpan<int> LastDeathsByCauseAndAgeBand(int ageBand)
    {
        if (ageBand < 0 || ageBand >= 3) throw new ArgumentOutOfRangeException(nameof(ageBand));
        return _lastDeathsByCauseAndAgeBand.AsSpan(ageBand * DeathCauseCount, DeathCauseCount);
    }

    /// <summary>Expected cause-specific seasonal hazard summed over figures at risk at the last season boundary.</summary>
    public ReadOnlySpan<Fix64> LastExpectedHazardsByCauseAndAgeBand(int ageBand)
    {
        if (ageBand < 0 || ageBand >= 3) throw new ArgumentOutOfRangeException(nameof(ageBand));
        return _lastExpectedHazardsByCauseAndAgeBand.AsSpan(ageBand * DeathCauseCount, DeathCauseCount);
    }

    /// <summary>Expected seasonal cause hazards summed over figures of an exact age at the last season boundary.</summary>
    public ReadOnlySpan<Fix64> LastExpectedHazardsByExactAgeAndCause(int age)
    {
        if (age < 0 || age >= 100) throw new ArgumentOutOfRangeException(nameof(age));
        return _lastExpectedHazardsByExactAgeAndCause.AsSpan(age * DeathCauseCount, DeathCauseCount);
    }

    /// <summary>Expected winter food-shortfall surcharge summed over figures of an exact age at the last season boundary.</summary>
    public Fix64 LastExpectedWinterShortfallByExactAge(int age)
    {
        if (age < 0 || age >= 100) throw new ArgumentOutOfRangeException(nameof(age));
        return _lastExpectedWinterShortfallByExactAge[age];
    }

    public bool TryGetFoodWorkAttribution(int settlementIndex, out FoodWorkAttribution attribution)
    {
        if ((uint)settlementIndex >= (uint)_settlements.Count)
        {
            attribution = default;
            return false;
        }
        return _foodWorkAttribution.TryGetValue(_settlements[settlementIndex].Id, out attribution);
    }

    public bool TryGetFertilityAttribution(int settlementIndex, out FertilityAttribution attribution)
    {
        if ((uint)settlementIndex >= (uint)_settlements.Count)
        {
            attribution = default;
            return false;
        }
        return _fertilityAttribution.TryGetValue(_settlements[settlementIndex].Id, out attribution);
    }

    public int AgeBandPopulation(int settlementIndex, int ageBand)
    {
        if (ageBand < 0 || ageBand >= 3) throw new ArgumentOutOfRangeException(nameof(ageBand));
        List<FigureState> residents = Residents(_settlements[settlementIndex].Id);
        int count = 0;
        for (int i = 0; i < residents.Count; i++)
        {
            FigureState figure = residents[i];
            bool matches = ageBand == 0 ? figure.Age < 14 : ageBand == 1 ? figure.Age is >= 14 and < 45 : figure.Age >= 45;
            if (matches) count++;
        }
        return count;
    }

    /// <summary>Effective figure work capacity attached to a settlement, for report-only harness diagnostics.</summary>
    public Fix64 DiagnosticEffectiveWorkCapacity(int settlementIndex)
    {
        List<FigureState> residents = Residents(_settlements[settlementIndex].Id);
        Fix64 total = Fix64.Zero;
        foreach (FigureState figure in residents) total += WorkCapacity(figure);
        return total;
    }

    public SettlementView Settlement(int index)
    {
        SettlementState s = _settlements[index];
        Fix64 foodCap = FoodCap(s);
        Fix64 housingCap = HousingCap(s);
        Fix64 groupCap = GroupCap(s);
        Fix64 leanFoodCapacity = foodCap * LeanFoodShare(s.Civilization);
        return new SettlementView(s.Id, s.Civilization, s.SiteTile, Population(s.Id), FoodStores(s),
            foodCap, housingCap, groupCap, Fix64.Min(foodCap, Fix64.Min(housingCap, groupCap)),
            s.FoodSecurity, s.LateWinterFoodShare, s.LateWinterForecast, C2LateWinterCapacityShare(s),
            leanFoodCapacity, leanFoodCapacity * Fix64.Clamp(s.LateWinterFoodShare, Fix64.Zero, Fix64.One), s.FissionPending, s.Fissions,
            s.Structures[(int)Structure.StoragePit], s.Structures[(int)Structure.DryingRack],
            s.FieldTiles.Count, WarmthTier(s));
    }

    /// <summary>The scouting policy stored for a settlement.</summary>
    public ScoutPolicy SettlementScoutPolicy(int index) => _settlements[index].ScoutPolicy;

    /// <summary>Hearths built at a settlement (FIR-03), for research's hearth Insight bonus.</summary>
    public int HearthCount(int settlementIndex) => _settlements[settlementIndex].Structures[(int)Structure.Hearth];

    public FigureView Figure(int index)
    {
        FigureState f = _figures[index];
        return new FigureView(f.Id, f.Civilization, f.SettlementId, f.Age, f.Female, f.Health,
            f.Hunger, f.Warmth, f.Rest, f.Belonging, f.PregnancySeasons, f.Job, f.WorkThisSeason, f.Task);
    }

    public WildHerdView WildHerd(int index)
    {
        WildHerdState herd = _wildHerds[index];
        return new WildHerdView(herd.Id, herd.Species, herd.HomeTile, herd.CurrentTile,
            herd.CurrentAnimals, herd.Fear, herd.AwaySeasons, herd.LastHuntCrashCivilization);
    }

    public DomesticHerdView DomesticHerd(int settlementIndex)
    {
        SettlementState settlement = _settlements[settlementIndex];
        return new DomesticHerdView(settlement.DomesticSmallStock, settlement.DomesticCattle, settlement.DomesticPigs);
    }

    public int Population(int settlementId)
        => (uint)settlementId < (uint)_settlements.Count ? Residents(settlementId).Count : 0;

    private List<FigureState> Residents(int settlementId)
    {
        if ((uint)settlementId >= (uint)_settlements.Count)
            throw new ArgumentOutOfRangeException(nameof(settlementId));
        while (_residentsBySettlement.Count <= settlementId)
        {
            _residentsBySettlement.Add(new List<FigureState>());
            _foodNeedPrefixes.Add(new FoodNeedPrefix());
        }
        return _residentsBySettlement[settlementId];
    }

    private void InvalidateResidentDerived(int settlementId)
    {
        SettlementState settlement = _settlements[settlementId];
        unchecked { settlement.ResidentVersion++; }
    }

    private void AddResident(FigureState figure, int settlementId)
    {
        List<FigureState> residents = Residents(settlementId);
        if (residents.Count == 0) InvalidateIronOreSupplierAssignments();
        if (residents.Count == 0 || residents[^1].Id < figure.Id)
        {
            residents.Add(figure);
        }
        else
        {
            int low = 0, high = residents.Count;
            while (low < high)
            {
                int middle = low + ((high - low) >> 1);
                if (residents[middle].Id < figure.Id) low = middle + 1;
                else high = middle;
            }
            residents.Insert(low, figure);
        }
        InvalidateResidentDerived(settlementId);
    }

    private void RemoveResident(FigureState figure)
    {
        int settlementId = figure.SettlementId;
        List<FigureState> residents = Residents(settlementId);
        int at = residents.IndexOf(figure);
        if (at < 0) throw new InvalidOperationException($"Figure {figure.Id} is missing from settlement {settlementId}'s resident census.");
        residents.RemoveAt(at);
        if (residents.Count == 0) InvalidateIronOreSupplierAssignments();
        InvalidateResidentDerived(settlementId);
    }

    private void MoveResident(FigureState figure, int settlementId)
    {
        if (figure.SettlementId == settlementId) return;
        RemoveResident(figure);
        figure.SettlementId = settlementId;
        figure.Camp = -1;
        AddResident(figure, settlementId);
    }

    private void RemoveFigureAt(int index)
    {
        FigureState figure = _figures[index];
        RemoveResident(figure);
        _figures.RemoveAt(index);
        for (int i = index; i < _figures.Count; i++) _figures[i].Index = i;
    }

    private void CompactPendingDeaths()
    {
        if (_pendingDeathIndexes.Count == 0) return;
        _pendingDeathIndexes.Sort();
        int write = 0, deadIndex = 0;
        for (int read = 0; read < _figures.Count; read++)
        {
            if (deadIndex < _pendingDeathIndexes.Count && _pendingDeathIndexes[deadIndex] == read)
            {
                deadIndex++;
                continue;
            }
            FigureState figure = _figures[read];
            figure.Index = write;
            _figures[write++] = figure;
        }
        if (write < _figures.Count) _figures.RemoveRange(write, _figures.Count - write);
        _pendingDeathIndexes.Clear();
    }

    private void RebuildResidentCensus()
    {
        _pendingDeathIndexes.Clear();
        _residentsBySettlement.Clear();
        _foodNeedPrefixes.Clear();
        for (int i = 0; i < _settlements.Count; i++)
        {
            _residentsBySettlement.Add(new List<FigureState>());
            _foodNeedPrefixes.Add(new FoodNeedPrefix());
            _settlements[i].ResidentVersion = 0;
        }
        for (int i = 0; i < _figures.Count; i++)
        {
            FigureState figure = _figures[i];
            figure.Index = i;
            if ((uint)figure.SettlementId >= (uint)_settlements.Count)
                throw new InvalidOperationException($"Figure {figure.Id} references missing settlement {figure.SettlementId}.");
            _residentsBySettlement[figure.SettlementId].Add(figure);
        }
    }

    public Fix64 FoodStores(int settlementIndex) => FoodStores(_settlements[settlementIndex]);

    public bool HasCompletedProject(int civilization, string projectId)
    {
        int index = ProjectIndex(projectId);
        return index >= 0 && _completedProjects[civilization][index];
    }

    internal void ConfigureC1ReferenceFixture(int civilization, IReadOnlyList<string> projectIds,
        ReadOnlySpan<int> fieldTiles, bool seedHarpoon)
    {
        if (_tick != 0 || _seasonsCompleted != 0)
            throw new InvalidOperationException("C1 reference fixture state must be configured before the first simulation step.");
        if ((uint)civilization >= (uint)_settlements.Count)
            throw new ArgumentOutOfRangeException(nameof(civilization));

        foreach (string projectId in projectIds)
        {
            int projectIndex = ProjectIndex(projectId);
            if (projectIndex < 0) throw new ArgumentException($"Unknown C1 reference project '{projectId}'.", nameof(projectIds));
            CompleteProject(civilization, projectIndex);
        }

        SettlementState settlement = _settlements[civilization];
        foreach (int tile in fieldTiles)
        {
            if (!IsWithinRange(settlement.SiteTile, tile) || _world.Tile(tile).FieldYieldPerYear <= Fix64.Zero ||
                _fieldOwner[tile] >= 0 || IsOrchardOccupied(tile))
                throw new ArgumentException($"Tile {tile} is not an eligible C1 reference field.", nameof(fieldTiles));
            _fieldOwner[tile] = settlement.Id;
            _tendedStandYieldBonus[tile] = HasProject(civilization, "FOR-06") && _world.Tile(tile).WildGrainStand;
            settlement.FieldTiles.Add(tile);
            settlement.Structures[(int)Structure.Field]++;
        }
        if (seedHarpoon && HasProject(civilization, "HNT-07"))
            settlement.Stores[(int)Good.Harpoon] = Fix64.One;
    }

    public Fix64 SustainableFoodCapacity(int settlementIndex)
    {
        return SustainableFoodCapacity(_settlements[settlementIndex]);
    }

    public FoodIncomeBreakdown SustainableFoodIncomeBreakdown(int settlementIndex)
    {
        SettlementState settlement = _settlements[settlementIndex];
        _ = SustainableFoodIncome(settlement, out _, out Fix64 plants, out Fix64 meat,
            out Fix64 grain, out Fix64 fish);
        Fix64 fruit = OrchardAnnualRations(settlement) * FoodValue(Good.Fruit, settlement);
        return new FoodIncomeBreakdown(plants, meat, fish, grain, fruit, AnnualFoodNeedPerPerson(settlement));
    }

    private Fix64 SustainableFoodCapacity(SettlementState settlement)
    {
        Fix64 annualNeedPerPerson = AnnualFoodNeedPerPerson(settlement);
        return annualNeedPerPerson <= Fix64.Zero
            ? Fix64.Zero
            : SustainableFoodIncome(settlement, out _, out _, out _, out _, out _) / annualNeedPerPerson;
    }

    public void Step(long tick, ReadOnlySpan<Command> commands)
    {
        if (tick != _tick) throw new InvalidOperationException($"Expected tick {_tick}, got {tick}.");
        if (_tick % SeasonTicks == 0)
        {
            int season = checked((int)(_tick / SeasonTicks));
            BeginB28WoodLedger(season);
            BeginB28AffordabilityLedgers(season);
        }
        if (_tick != 0 && _tick % SeasonTicks == 0)
            ResolvePendingFissions(checked((int)_seasonsCompleted));
        foreach (Command command in commands) Apply(command);
        AdvanceCampFires();
        _tick++;
        if (_tick % SeasonTicks == 0)
        {
            EndSeason(checked((int)_seasonsCompleted));
            TrackGoodsGained();
            FinishB28WoodLedger();
            FinishB28AffordabilityLedgers();
            _seasonsCompleted++;
        }
    }

    private void Apply(Command command)
    {
        if (command.Civ >= _completedProjects.Length) return;
        if (command.Kind == CommandKind.SetScoutPolicy)
        {
            if ((uint)command.A >= (uint)_settlements.Count || command.B < (int)ScoutPolicy.Auto || command.B > (int)ScoutPolicy.Two)
                return;
            SettlementState settlement = _settlements[command.A];
            if (settlement.Civilization == command.Civ &&
                (command.B != (int)ScoutPolicy.Two || HasProject(command.Civ, "WAY-01")))
                settlement.ScoutPolicy = (ScoutPolicy)command.B;
            return;
        }
        if (command.Kind == CommandKind.SetBuildFocus)
        {
            ApplyBuildFocus(command);
            return;
        }
        if (command.Kind != CommandKind.CompleteProject) return;
        int index = command.A;
        if (index < 0 || index >= _completedProjects[command.Civ].Length) return;
        EconomyProject project = _content.Projects[index];
        if (project.Era <= ProjectCeiling) CompleteProject(command.Civ, index);
    }

    private void CompleteProject(int civ, int index)
    {
        if (_completedProjects[civ][index]) return;
        _completedProjects[civ][index] = true;
        InvalidateIronOreSupplierAssignments();
        ClearModifierCache(civ);
        InvalidateReachableForageShare(civ);
        if (index == _key3) _bronzeActive = true;
        BuildHousingPrototype(civ, index);
        if (_content.Projects[index].Id is "FIR-01" or "FIR-02")
        {
            // Discovering fire keeping supplies the initial embers; completing it again
            // cannot restore an extinguished fire because completed projects return above.
            foreach (SettlementState settlement in _settlements)
            {
                if (settlement.Civilization != civ) continue;
                settlement.FireLit = true;
                settlement.UnattendedFireTicks = 0;
                settlement.FireKeeperId = FindFireKeeper(settlement);
            }
        }
        // Cohesion effects of E0-E2 projects nudge the stored factor once. From E3 they are terms of a Cohesion target
        // with scopes (docs/MVP/23 §1.2), which a later work package owns; applying them as one-off nudges would be wrong.
        foreach (EconomyEffect effect in _content.Effects)
        {
            if (effect.ProjectIndex != index || effect.Kind != "cohesion" || effect.Value is not { } value) continue;
            if (_content.Projects[index].Era > 2) continue;
            Fix64 change = value / Fix64.FromInt(100);
            for (int i = 0; i < _settlements.Count; i++)
                if (_settlements[i].Civilization == civ)
                    AdjustBothCohesions(_settlements[i], change);
        }
    }

    /// <summary>Research supplies one free prototype of each newly unlocked dwelling at the civilization's oldest inhabited settlement.</summary>
    private void BuildHousingPrototype(int civ, int projectIndex)
    {
        int oldest = OldestOf(civ);
        if (oldest < 0) return;

        SettlementState settlement = _settlements[oldest];
        EconomyProject project = _content.Projects[projectIndex];
        for (int i = project.EffectStart; i < project.EffectStart + project.EffectCount; i++)
        {
            EconomyEffect effect = _content.Effects[i];
            if (effect.Kind != "build") continue;

            int kind = StructureIndex(effect.Structure ?? string.Empty);
            if (kind >= 0 && IsDwelling((Structure)kind))
            {
                settlement.Structures[kind] = checked(settlement.Structures[kind] + 1);
                continue;
            }

            if (CivicOf(effect.Structure) == CivicBuild.Hall)
                AddBuilt(EnsureCivic(settlement), CivicBuild.Hall);
        }
    }

    private static bool IsDwelling(Structure structure)
        => structure is Structure.LeanTo or Structure.HideTent or Structure.PitHouse or Structure.WattleHouse or
            Structure.MudbrickHouse or Structure.Longhouse;

    private long FindFireKeeper(SettlementState settlement)
    {
        foreach (FigureState figure in Residents(settlement.Id))
        {
            if (CanKeepFire(figure)) return figure.Id;
        }
        return -1;
    }

    private bool CanKeepFire(FigureState figure)
        => figure.Age >= 14 && figure.IllnessSeasons == 0 && figure.WoundSeasons == 0 &&
            figure.PregnancySeasons != 1 && WorkCapacity(figure) >= FireKeepingWork;

    private Fix64 AssignFireKeeper(SettlementState settlement)
    {
        if (!settlement.FireLit || HasProject(settlement.Civilization, "FIR-02") ||
            settlement.Structures[(int)Structure.Hearth] > 0)
        {
            settlement.FireKeeperId = -1;
            return Fix64.Zero;
        }

        FigureState? keeper = null;
        if (settlement.FireKeeperId >= 0)
        {
            int index = FigureIndex(settlement.FireKeeperId);
            if (index >= 0)
            {
                FigureState candidate = _figures[index];
                if (candidate.SettlementId == settlement.Id && CanKeepFire(candidate)) keeper = candidate;
            }
        }
        if (keeper is null)
        {
            settlement.FireKeeperId = FindFireKeeper(settlement);
            if (settlement.FireKeeperId < 0) return Fix64.Zero;
            int index = FigureIndex(settlement.FireKeeperId);
            if (index >= 0) keeper = _figures[index];
        }
        if (keeper is null) return Fix64.Zero;

        keeper.Job = EconomyJob.TendFire;
        keeper.WorkThisSeason += FireKeepingWork;
        keeper.FireWorkThisSeason = FireKeepingWork;
        return FireKeepingWork;
    }

    private void AdvanceCampFires()
    {
        bool winter = (_tick / SeasonTicks) % 4 == 3;
        for (int s = 0; s < _settlements.Count; s++)
        {
            SettlementState settlement = _settlements[s];
            bool hearth = settlement.Structures[(int)Structure.Hearth] > 0;
            bool fireMaking = HasProject(settlement.Civilization, "FIR-02");
            if (hearth)
            {
                Fix64 fuel = winter ? WinterHearthFuelPerTick : HearthFuelPerTick;
                if (settlement.Stores[(int)Good.Wood] >= fuel)
                {
                    RecordLocalWoodUse(settlement, fuel, "fire");
                    settlement.Stores[(int)Good.Wood] -= fuel;
                    settlement.FireLit = true;
                    settlement.UnattendedFireTicks = 0;
                    settlement.FireKeeperId = -1;
                }
                else settlement.FireLit = false;
                continue;
            }
            if (fireMaking)
            {
                settlement.FireLit = true;
                settlement.UnattendedFireTicks = 0;
                settlement.FireKeeperId = -1;
                continue;
            }
            if (!settlement.FireLit) continue;

            int keeperIndex = FigureIndex(settlement.FireKeeperId);
            bool keeperPresent = keeperIndex >= 0 && _figures[keeperIndex].SettlementId == settlement.Id &&
                CanKeepFire(_figures[keeperIndex]);
            if (keeperPresent)
            {
                settlement.UnattendedFireTicks = 0;
                continue;
            }
            if (settlement.Stores[(int)Good.Wood] > Fix64.Zero)
            {
                Fix64 burned = Fix64.Min(settlement.Stores[(int)Good.Wood], FireFuelPerTick);
                RecordLocalWoodUse(settlement, burned, "fire");
                settlement.Stores[(int)Good.Wood] -= burned;
                settlement.UnattendedFireTicks = 0;
                continue;
            }
            if (settlement.UnattendedFireTicks < 10) settlement.UnattendedFireTicks++;
            if (settlement.UnattendedFireTicks >= 10)
            {
                settlement.FireLit = false;
                settlement.FireKeeperId = -1;
            }
        }
    }

    private void EndSeason(int season)
    {
        // Dam flood mitigation depends on the current Operator assignments. Roles are refreshed at the
        // season start below, so do not carry the derived river-component cache across this boundary.
        if (ModernChain) _modernDamRiverComponents = null;
        _supplyTransfers.Clear();
        if (ModernChain) ResetModernSeasonFlows();
        if (FoodWorkAttributionTraceEnabled)
        {
            _foodWorkAttribution.Clear();
            _fertilityAttribution.Clear();
        }
        EnsureSeasonFoodTelemetryCapacity();
        Array.Clear(_lastSeasonReachableFoodStores);
        Array.Clear(_lastSeasonFoodNeed);
        // Births are added after seasonal mortality. Keep this boundary so Winter's
        // age pass advances only people who existed before the season update.
        long firstFigureIdBornThisSeason = _nextFigureId;
        Array.Clear(_lastDeathsByCause);
        Array.Clear(_lastDeathsByCauseAndAgeBand);
        Array.Clear(_lastExpectedHazardsByCauseAndAgeBand);
        ResetModernExpectedAgeBandHazardsForDiagnostics();
        Array.Clear(_lastExpectedHazardsByExactAgeAndCause);
        Array.Clear(_lastExpectedWinterShortfallByExactAge);
        Array.Clear(_lastNuclearFalloutDeathsByAgeBand);
        Array.Clear(_lastExpectedNuclearFalloutHazardsByAgeBand);
        Array.Clear(_lastExpectedNuclearFalloutHazardsByExactAge);
        _lastDeathEvents.Clear();
        bool winter = season % 4 == 3;
        _lastWinterWasHarsh = false;
        if (winter)
        {
            Pcg32 climate = Pcg32.ForStream(_seed, ClimateStream, 0, season);
            uint roll = climate.NextBelow(100);
            bool protectedWinter = _gentleStart && season < 12;
            _lastWinterWasHarsh = !protectedWinter && roll < 30;
            _winterForageMultiplier = protectedWinter ? Fix64.Parse("1.08") : _lastWinterWasHarsh ? Fix64.Parse("0.6") :
                roll < 55 ? Fix64.Parse("1.15") : Fix64.Parse("1.08");
        }

        ReleaseCorePlots();
        AdvanceWildfires(season);
        RegrowResources(season % 4);
        if (_hasIndividualHerds) AdvanceWildHerdBehavior(season);
        if (ModernChain)
            for (int s = 0; s < _settlements.Count; s++) _settlements[s].LedgerFoodFinalizedThisSeason = false;
        if (_bronzeActive)
        {
            BronzeSeasonStart(season);
            CivicSeasonStart(season);
            _deadwoodUsed = new bool[_world.TileCount];
        }
        // Keep A7's season-start stock snapshot available for all eras. Before E3,
        // no food redistribution runs, so the snapshot is the settlement's own stores.
        CaptureSeasonStartFoodAvailability(winter);
        for (int s = 0; s < _settlements.Count; s++)
        {
            SettlementState settlement = _settlements[s];
            BeginFoodLedger(settlement);
            AdvanceMudbrickDrying(settlement);
            Fix64 orchardFruitBefore = settlement.Stores[(int)Good.Fruit];
            AdvanceOrchards(settlement, season);
            Fix64 orchardFruitYield = Fix64.Max(Fix64.Zero, settlement.Stores[(int)Good.Fruit] - orchardFruitBefore);
            AdvanceDomesticHerds(settlement, season);
            AdvanceBuildFocus(settlement, season);
            PlanAndWork(settlement, season);
            if (FoodWorkAttributionTraceEnabled && _foodWorkAttribution.TryGetValue(settlement.Id, out FoodWorkAttribution workTrace))
                _foodWorkAttribution[settlement.Id] = workTrace with { OrchardFruitYield = orchardFruitYield };
            // §09 §3.2 conception uses the fed share from the completed prior season.
            Fix64 priorSeasonFoodSecurity = settlement.FoodSecurity;
            ConsumeFood(settlement, winter, season);
            SpoilFood(settlement);
            BuildIfReady(settlement, season);
            if (!_holdPopulation) UpdateNeedsAndPopulation(settlement, season, winter, priorSeasonFoodSecurity);
            if (season % 4 == 2) settlement.LateWinterForecast = ForecastWinterFood(settlement, ScoutPlan.Empty);
        }

        if (ModernChain) ApplyModernReservoirFlooding();

        ShareFinishedMilitaryGoods(season);
        ShareMilitaryProductionInputs(season + 1);

        CompactPendingDeaths();
        _firedampVictims.Clear();
        if (!_holdPopulation && season % 4 == 3) AgePopulationByOneYear(firstFigureIdBornThisSeason);
        if (_bronzeActive) CivicSeasonEnd(season);
        if (ModernChain) ConsumeModernConsumerGoods();
        if (ModernChain) ConsumeModernTransportFuel();
        _deadwoodUsed = null;
        for (int s = 0; s < _settlements.Count; s++)
            TryFission(_settlements[s], season);
        if (ModernChain) AdvanceModernReactorMeltdowns(season);
        if (ModernChain)
        {
            // Coal is pooled after local engine/rail/steam/heating use so it remains available for this season's grid dispatch.
            for (int civ = 0; civ < CivilizationCount; civ++) ShareModernStationCoal(civ);
            PrepareModernGrid();
        }
        AdvanceModernClimate(season);
        RotateMetalOutputSeason();
    }

    private void EnsureSeasonFoodTelemetryCapacity()
    {
        if (_lastSeasonReachableFoodStores.Length == _settlements.Count) return;
        Array.Resize(ref _lastSeasonReachableFoodStores, _settlements.Count);
        Array.Resize(ref _lastSeasonFoodNeed, _settlements.Count);
    }

    private void CaptureSeasonStartFoodAvailability(bool winter)
    {
        EnsureSeasonFoodTelemetryCapacity();
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState settlement = _settlements[i];
            Fix64 need = FoodNeed(settlement, winter);
            if (settlement.UnderInvestment) need *= Fix64.FromRatio(75, 100);
            _lastSeasonReachableFoodStores[i] = FoodStores(settlement);
            _lastSeasonFoodNeed[i] = need;
        }
    }

    private void RegrowResources(int seasonOfYear)
    {
        int year = checked((int)(_seasonsCompleted / 4));
        if (_hasIndividualHerds && seasonOfYear == 0) AdvanceWildHerdGrowth(year);
        if (_bronzeActive) RefreshCoppicing();
        for (int tile = 0; tile < _world.TileCount; tile++)
        {
            WorldEconomyTile input = _world.Tile(tile);
            if (!_hasIndividualHerds && seasonOfYear == 0 && input.HerdFoodGrowthPerYear > Fix64.Zero && IsHerdCrash(tile, year))
                _herdFoodStock[tile] *= Fix64.Half;

            Fix64 forageRegrowth = SeasonalForageRegrowth(tile, seasonOfYear, year);
            if (seasonOfYear == 3) forageRegrowth *= _winterForageMultiplier;
            Fix64 forageCapacity = ForageStockCapacity(tile, seasonOfYear, year);
            _forageStock[tile] = Fix64.Min(_forageStock[tile] + forageRegrowth, forageCapacity);
            if (!_hasIndividualHerds)
            {
                Fix64 herdGrowth = input.HerdFoodGrowthPerYear;
                if (_wildfireSeasonsRemaining[tile] > 0) herdGrowth *= Fix64.Parse("1.3");
                _herdFoodStock[tile] = Fix64.Min(_herdFoodStock[tile] + herdGrowth / 4,
                    input.InitialHerdFood + herdGrowth);
            }
            if (DiscoveryChain) DecaySoot(tile);
            if (IndustryChain) DecayPollution(tile);
            Fix64 woodBeforeRegrowth = _woodStock[tile];
            _woodStock[tile] = Fix64.Min(_woodStock[tile] + WoodRegrowth(tile, input.WoodGrowthPerYear / 4), input.InitialWood);
            RecordB13WoodRegrowth(tile, _woodStock[tile] - woodBeforeRegrowth);
            if (_bronzeActive) UpdateForestState(tile);
            _fishStock[tile] = Fix64.Min(_fishStock[tile] + SeasonalFishRegrowth(tile, seasonOfYear, year),
                DiscoveryChain && IsFishBank(input) ? BankFishCap : input.InitialFish + input.TotalFishGrowthPerYear);
        }
        if (_hasIndividualHerds) RebuildWildHerdFoodStock();
    }

    private void AdvanceWildHerdGrowth(int year)
    {
        for (int i = 0; i < _wildHerds.Length; i++)
        {
            WildHerdState herd = _wildHerds[i];
            WorldHerd source = _world.Herd(i);
            if (IsIndividualHerdCrash(herd.Id, year)) herd.CurrentAnimals *= Fix64.Half;
            Fix64 growthRate = Fix64.FromRatio(source.AnnualGrowthPercent, 100);
            if (_wildfireSeasonsRemaining[herd.CurrentTile] > 0) growthRate *= Fix64.Parse("1.3");
            Fix64 carryingCapacity = WildHerdCarryingCapacity(herd);
            herd.CurrentAnimals = Fix64.Min(carryingCapacity,
                herd.CurrentAnimals + herd.CurrentAnimals * growthRate);
            if (FiefGameReserveOwner(herd.CurrentTile) >= 0)
                herd.CurrentAnimals = Fix64.Max(herd.CurrentAnimals, carryingCapacity * Fix64.Half);
            herd.TamingYear = year;
            herd.TamingLimitThisYear = herd.CurrentAnimals * Fix64.Parse("0.2");
            herd.TamedThisYear = Fix64.Zero;
        }
    }

    private void AdvanceWildHerdBehavior(int season)
    {
        for (int i = 0; i < _wildHerds.Length; i++)
        {
            WildHerdState herd = _wildHerds[i];
            // Fear gain and the displacement threshold are unspecified. Fear is measured in
            // normalized herd units: one kill adds 0.1, while a drive adds three times that.
            Fix64 decay = Fix64.Parse("0.25");
            if (HasHerdFollowingNear(herd)) decay *= 2;
            herd.Fear = Fix64.Max(Fix64.Zero, herd.Fear - decay);
            if (herd.AwaySeasons > 0)
            {
                herd.AwaySeasons--;
                if (herd.AwaySeasons == 0) herd.CurrentTile = herd.HomeTile;
            }
        }
        RebuildWildHerdFoodStock();
        _ = season;
    }

    private bool HasHerdFollowingNear(WildHerdState herd)
    {
        foreach (SettlementState settlement in _settlements)
            if (HasProject(settlement.Civilization, "HUS-02") &&
                HexGrid.Distance(settlement.SiteTile, herd.HomeTile, _world.Width) <= Radius)
                return true;
        return false;
    }

    private void DisplaceHerdIfAfraid(WildHerdState herd, bool cooperativeDrive, int season, SettlementState hunter)
    {
        if (herd.Fear < Fix64.One || herd.AwaySeasons > 0) return;
        bool following = HasProject(hunter.Civilization, "HUS-02");
        if (cooperativeDrive && following) return;
        Pcg32 displacement = Pcg32.ForStream(_seed, HerdBehaviorStream, (ulong)herd.Id, season);
        int distance = following ? 1 + (int)displacement.NextBelow((uint)Radius) :
            cooperativeDrive ? 4 + (int)displacement.NextBelow(3) : 3 + (int)displacement.NextBelow(4);
        var candidates = new List<int>();
        for (int tile = 0; tile < _world.TileCount; tile++)
            if (HexGrid.Distance(herd.HomeTile, tile, _world.Width) == distance && IsLandBiome(_world.Tile(tile).BiomeId))
                candidates.Add(tile);
        if (candidates.Count == 0) return;
        Pcg32 random = Pcg32.ForStream(_seed, HerdBehaviorStream, (ulong)herd.Id, season ^ 0x5A5A);
        herd.CurrentTile = candidates[(int)random.NextBelow((uint)candidates.Count)];
        // Behavior advances before the next seasonal hunt. Two countdowns keep the herd away
        // through one complete hunting season rather than returning immediately before it.
        herd.AwaySeasons = 2;
    }

    private void RebuildWildHerdFoodStock()
    {
        Array.Clear(_herdFoodStock);
        Array.Clear(_wildHerdFoodGrowthPerYear);
        Array.Clear(_wildHerdFoodGrowthWithWildfirePerYear);
        for (int i = 0; i < _wildHerds.Length; i++)
        {
            WildHerdState herd = _wildHerds[i];
            if (herd.CurrentAnimals <= Fix64.Zero) continue;
            _herdFoodStock[herd.CurrentTile] += herd.CurrentAnimals * MeatPerAnimal(herd.Species);
            Fix64 annualRate = Fix64.FromRatio(_world.Herd(i).AnnualGrowthPercent, 100);
            _wildHerdFoodGrowthPerYear[herd.CurrentTile] +=
                herd.CurrentAnimals * annualRate * MeatPerAnimal(herd.Species);
            Fix64 wildfireAnnualRate = annualRate * Fix64.Parse("1.3");
            _wildHerdFoodGrowthWithWildfirePerYear[herd.CurrentTile] +=
                herd.CurrentAnimals * wildfireAnnualRate * MeatPerAnimal(herd.Species);
        }
    }

    private static Fix64 MeatPerAnimal(HerdSpecies species) => species switch
    {
        HerdSpecies.Deer => Fix64.FromInt(4),
        HerdSpecies.Aurochs or HerdSpecies.Bison => Fix64.FromInt(15),
        HerdSpecies.WildBoar => Fix64.FromInt(5),
        HerdSpecies.Horse => Fix64.FromInt(10),
        HerdSpecies.Reindeer => Fix64.FromInt(5),
        HerdSpecies.WildGoatSheep or HerdSpecies.GazelleAntelope => Fix64.FromInt(3),
        HerdSpecies.CamelLlama => Fix64.FromInt(8),
        _ => Fix64.One,
    };

    private static Fix64 HidePerAnimal(HerdSpecies species) => species switch
    {
        HerdSpecies.Aurochs or HerdSpecies.Bison => Fix64.FromInt(3),
        HerdSpecies.SmallGame => Fix64.Zero,
        _ => Fix64.Parse("1.5"),
    };

    private Fix64 HerdFoodGrowthPerYear(int tile, bool includeTransientEvents = true)
    {
        if (!_hasIndividualHerds) return _world.Tile(tile).HerdFoodGrowthPerYear;
        return includeTransientEvents && _wildfireSeasonsRemaining[tile] > 0
            ? _wildHerdFoodGrowthWithWildfirePerYear[tile]
            : _wildHerdFoodGrowthPerYear[tile];
    }

    private Fix64 HerdFoodStockCapacity(int tile)
    {
        WorldEconomyTile input = _world.Tile(tile);
        Fix64 growth = input.HerdFoodGrowthPerYear;
        if (_wildfireSeasonsRemaining[tile] > 0) growth *= Fix64.Parse("1.3");
        return _hasIndividualHerds
            ? _herdFoodStock[tile] + HerdFoodGrowthPerYear(tile)
            : input.InitialHerdFood + growth;
    }

    private Fix64 DomesticSmallStockCapacity(SettlementState settlement)
        => Fix64.FromInt(settlement.Structures[(int)Structure.Pasture] * 6);

    private Fix64 DomesticLargeAnimalCapacity(SettlementState settlement)
        => Fix64.FromInt(settlement.Structures[(int)Structure.Pasture] * 2);

    private static Fix64 DomesticHerdWorkNeed(SettlementState settlement)
        => settlement.DomesticSmallStock / Fix64.FromInt(10) * Fix64.Parse("0.1") +
            (settlement.DomesticCattle + settlement.DomesticPigs) / Fix64.FromInt(4) * Fix64.Parse("0.1");

    private void AdvanceDomesticHerds(SettlementState settlement, int season)
    {
        int seasonOfYear = season % 4;
        Fix64 smallCapacity = DomesticSmallStockCapacity(settlement);
        Fix64 largeCapacity = DomesticLargeAnimalCapacity(settlement);
        if (seasonOfYear == 0)
        {
            // Domestic herds grow 25% yearly, limited by the documented per-pasture capacity.
            settlement.DomesticSmallStock = Fix64.Min(smallCapacity, settlement.DomesticSmallStock * Fix64.Parse("1.25"));
            Fix64 largeTotal = settlement.DomesticCattle + settlement.DomesticPigs;
            if (largeTotal > Fix64.Zero)
            {
                Fix64 allowed = Fix64.Min(largeCapacity, largeTotal * Fix64.Parse("1.25"));
                Fix64 scale = allowed / largeTotal;
                settlement.DomesticCattle *= scale;
                settlement.DomesticPigs *= scale;
            }
        }
        _ = season;
    }

    private void ConsumeStoredFoodValue(SettlementState settlement, Fix64 amount)
    {
        Fix64 remaining = amount;
        for (int i = 0; i < FoodGoods.Length && remaining > Fix64.Zero; i++)
        {
            Good good = FoodGoods[i];
            Fix64 value = FoodValue(good, settlement);
            if (value <= Fix64.Zero) continue;
            Fix64 available = settlement.Stores[(int)good] * value;
            Fix64 consumed = Fix64.Min(remaining, available);
            settlement.Stores[(int)good] -= consumed / value;
            remaining -= consumed;
        }
    }

    private Fix64 SeasonalFishRegrowth(int tile, int season, int? year = null)
    {
        WorldEconomyTile input = _world.Tile(tile);
        Fix64 growth = input.FishGrowthPerYear / 4 + (season == 2 ? input.SalmonAutumnGrowth : Fix64.Zero);
        if (DiscoveryChain && IsFishBank(input)) growth = BankFishGrowthPerYear / 4;
        return IsDrought(tile, year ?? checked((int)(_seasonsCompleted / 4)))
            ? growth * Fix64.Parse("0.7")
            : growth;
    }

    // Resource stocks are shared world state. The first settlement range owns local improvements;
    // the same selection is used by live replenishment and capacity/forecast calculations.
    private Fix64 SeasonalForageRegrowth(int tile, int season, int? year = null,
        bool includeTransientEvents = true)
    {
        if (_fieldOwner[tile] >= 0) return Fix64.Zero;
        WorldEconomyTile input = _world.Tile(tile);
        Fix64 growth = season switch
        {
            0 => input.SpringForage,
            1 => input.SummerForage,
            2 => input.AutumnForage,
            _ => input.WinterForage,
        };
        // M2 inputs retain the original 40%-accessible representation; stocks here are total plants.
        growth /= Fix64.Parse("0.4");
        if (_forestState.Length > 0 && _forestState[tile] != 0) growth *= ClearedForageFactor(tile);
        int owner = FirstSettlementForageOwner(tile);
        if (owner >= 0)
        {
            SettlementState settlement = _settlements[owner];
            int civ = settlement.Civilization;
            if (season == 3) growth *= Modifier(civ, "winter_forage_stock");
            if (season == 2) growth *= Modifier(civ, "autumn_forage");
            Biome biome = (Biome)input.BiomeId;
            if ((season == 1 || season == 2) && HasProject(civ, "FOR-04") &&
                (biome == Biome.OpenWoodland || biome == Biome.GrasslandSteppe || biome == Biome.Savanna))
                growth *= Fix64.Parse("1.6");
            if (HasProject(civ, "FOR-06") && input.WildGrainStand)
                growth *= Fix64.FromInt(2);
        }
        if (includeTransientEvents)
        {
            if (IsDrought(tile, year ?? checked((int)(_seasonsCompleted / 4)))) growth *= Fix64.Parse("0.6");
            if (_wildfireSeasonsRemaining[tile] > 0) growth *= Fix64.Parse("1.4");
        }
        return growth;
    }

    private int FirstSettlementForageOwner(int tile)
    {
        if (_forageSettlementByTile is null || _forageSettlementByTile.Length != _world.TileCount ||
            _forageSettlementCountAtBuild != _settlements.Count)
        {
            int[] owners = new int[_world.TileCount];
            Array.Fill(owners, -1);
            for (int settlementIndex = 0; settlementIndex < _settlements.Count; settlementIndex++)
                foreach (int rangeTile in RangeTiles(_settlements[settlementIndex].SiteTile))
                    if (owners[rangeTile] < 0) owners[rangeTile] = settlementIndex;
            _forageSettlementByTile = owners;
            _forageSettlementCountAtBuild = _settlements.Count;
        }
        return _forageSettlementByTile[tile];
    }

    private void InvalidateForageSettlementOwners()
    {
        _forageSettlementByTile = null;
        _forageSettlementCountAtBuild = -1;
    }

    private Fix64 ForageStockCapacity(int tile, int currentSeason, int year)
    {
        int nextSeason = (currentSeason + 1) % 4;
        Fix64 current = SeasonalForageRegrowth(tile, currentSeason, year);
        if (currentSeason == 3) current *= _winterForageMultiplier;
        Fix64 next = SeasonalForageRegrowth(tile, nextSeason, year);
        if (nextSeason == 3) next *= _winterForageMultiplier;
        return current + next;
    }

    private bool IsDrought(int tile, int year)
    {
        WorldEconomyTile input = _world.Tile(tile);
        ClimateBand climate = (ClimateBand)input.ClimateId;
        if (climate is not (ClimateBand.Warm or ClimateBand.Arid)) return false;

        HexGrid.Coordinates(tile, _world.Width, out int x, out int y);
        int regionX = x / NaturalRegionSize;
        int regionY = y / NaturalRegionSize;
        ulong region = Hash64.Combine((ulong)(uint)regionX, (ulong)(uint)regionY);
        Pcg32 rng = Pcg32.ForStream(_seed, DroughtStream, region, year);
        int chancePermille = ModernClimateChancePermille(8);
        if (chancePermille != 80) return rng.NextBelow(1000) < (uint)chancePermille;
        return rng.NextBelow(100) < 8;
    }

    private bool IsSpringFlood(int riverTile, int year)
    {
        if (!_world.Tile(riverTile).River) return false;
        int component = _riverComponentByTile[riverTile];
        if (component < 0) return false;
        Pcg32 rng = Pcg32.ForStream(_seed, FloodStream, (ulong)(uint)component, year);
        int chancePermille = ModernClimateFloodChanceForRiverPermille(component);
        if (chancePermille != 50) return rng.NextBelow(1000) < (uint)chancePermille;
        return rng.NextBelow(100) < 5;
    }

    private bool IsFieldFlooded(int fieldTile, int year)
    {
        if (_world.Tile(fieldTile).River && IsSpringFlood(fieldTile, year)) return true;
        Span<int> neighbors = stackalloc int[6];
        int count = HexGrid.Neighbors(fieldTile, _world.Width, _world.Height, neighbors);
        for (int i = 0; i < count; i++)
            if (IsSpringFlood(neighbors[i], year)) return true;
        return false;
    }

    private void AdvanceWildfires(int season)
    {
        for (int tile = 0; tile < _wildfireSeasonsRemaining.Length; tile++)
            if (_wildfireSeasonsRemaining[tile] > 0) _wildfireSeasonsRemaining[tile]--;

        int seasonOfYear = season % 4;
        if (seasonOfYear is not (1 or 2)) return;
        int year = checked((int)(_seasonsCompleted / 4));
        int regionRows = (_world.Height + NaturalRegionSize - 1) / NaturalRegionSize;
        int regionColumns = (_world.Width + NaturalRegionSize - 1) / NaturalRegionSize;
        for (int regionY = 0; regionY < regionRows; regionY++)
        for (int regionX = 0; regionX < regionColumns; regionX++)
        {
            var combustible = new List<int>();
            int yEnd = Math.Min(_world.Height, (regionY + 1) * NaturalRegionSize);
            int xEnd = Math.Min(_world.Width, (regionX + 1) * NaturalRegionSize);
            for (int y = regionY * NaturalRegionSize; y < yEnd; y++)
            for (int x = regionX * NaturalRegionSize; x < xEnd; x++)
            {
                int tile = y * _world.Width + x;
                if (IsWildfireBiome((Biome)_world.Tile(tile).BiomeId)) combustible.Add(tile);
            }
            if (combustible.Count == 0) continue;

            ulong region = Hash64.Combine((ulong)(uint)regionX, (ulong)(uint)regionY);
            Pcg32 random = Pcg32.ForStream(_seed, WildfireStream, region, season);
            int chance = IsDrought(combustible[0], year) ? 6 : 3;
            if (random.NextBelow(100) >= chance) continue;
            int start = combustible[(int)random.NextBelow((uint)combustible.Count)];
            int target = 5 + (int)random.NextBelow(26);
            BurnWildfireCluster(start, target, regionX, regionY);
        }
    }

    private void BurnWildfireCluster(int startTile, int target, int regionX, int regionY)
    {
        var burned = new List<int>(target);
        var queued = new bool[_world.TileCount];
        queued[startTile] = true;
        var frontier = new Queue<int>();
        frontier.Enqueue(startTile);
        Span<int> neighbors = stackalloc int[6];
        while (frontier.Count > 0 && burned.Count < target)
        {
            int tile = frontier.Dequeue();
            burned.Add(tile);
            int count = HexGrid.Neighbors(tile, _world.Width, _world.Height, neighbors);
            for (int i = 0; i < count; i++)
            {
                int next = neighbors[i];
                HexGrid.Coordinates(next, _world.Width, out int x, out int y);
                if (x / NaturalRegionSize != regionX || y / NaturalRegionSize != regionY ||
                    !IsWildfireBiome((Biome)_world.Tile(next).BiomeId) || queued[next]) continue;
                queued[next] = true;
                frontier.Enqueue(next);
            }
        }

        foreach (int tile in burned)
        {
            _wildfireSeasonsRemaining[tile] = 12;
            DamageUnprotectedStructure(tile);
            RelightNearbyFire(tile);
        }
    }

    private static bool IsWildfireBiome(Biome biome)
        => biome is Biome.OpenWoodland or Biome.GrasslandSteppe or Biome.Savanna;

    private void DamageUnprotectedStructure(int tile)
    {
        int ownerId = _fieldOwner[tile];
        if (ownerId >= 0)
        {
            SettlementState owner = _settlements[ownerId];
            owner.FieldTiles.Remove(tile);
            owner.Structures[(int)Structure.Field] = Math.Max(0, owner.Structures[(int)Structure.Field] - 1);
            _fieldOwner[tile] = -1;
            _tendedStandYieldBonus[tile] = false;
        }

        foreach (SettlementState settlement in _settlements)
            for (int plot = settlement.OrchardPlots.Count - 1; plot >= 0; plot--)
                if (settlement.OrchardPlots[plot].Tile == tile)
                {
                    settlement.OrchardPlots.RemoveAt(plot);
                    settlement.Structures[(int)Structure.Orchard] = Math.Max(0, settlement.Structures[(int)Structure.Orchard] - 1);
                }

        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState settlement = _settlements[i];
            if (settlement.SiteTile != tile) continue;

            Structure[] vulnerable =
            {
                Structure.LeanTo, Structure.HideTent, Structure.PitHouse, Structure.WattleHouse,
                Structure.Longhouse, Structure.MudbrickHouse, Structure.StoragePit, Structure.DryingRack,
                Structure.Granary, Structure.Kiln, Structure.Quern, Structure.ThornBarrier,
                Structure.Lookout, Structure.Hearth, Structure.Palisade,
            };
            foreach (Structure structure in vulnerable)
            {
                if (structure == Structure.MudbrickHouse && HasProject(settlement.Civilization, "BLD-05") ||
                    settlement.Structures[(int)structure] <= 0) continue;
                settlement.Structures[(int)structure]--;
                if (structure == Structure.Hearth && settlement.Structures[(int)structure] == 0)
                    settlement.FireLit = false;
                return;
            }
        }
    }

    private void RelightNearbyFire(int burnedTile)
    {
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState settlement = _settlements[i];
            if (settlement.FireLit || HasProject(settlement.Civilization, "FIR-02") ||
                settlement.Structures[(int)Structure.Hearth] > 0 ||
                HexGrid.Distance(settlement.SiteTile, burnedTile, _world.Width) > 1) continue;
            settlement.FireLit = true;
            settlement.UnattendedFireTicks = 0;
            settlement.FireKeeperId = FindFireKeeper(settlement);
        }
    }

    private bool IsHerdCrash(int tile, int year)
    {
        Pcg32 rng = Pcg32.ForStream(_seed, HerdCrashStream, (ulong)tile, year);
        return rng.NextBelow(100) < 2;
    }

    private bool IsIndividualHerdCrash(int herdId, int year)
    {
        Pcg32 rng = Pcg32.ForStream(_seed, HerdCrashStream, (ulong)herdId, year);
        return rng.NextBelow(100) < 2;
    }

    private Fix64 ReachableForageShare(int civ)
    {
        _reachableForageShareCache ??= new Fix64[_completedProjects.Length];
        _reachableForageShareCacheValid ??= new bool[_completedProjects.Length];
        if (_reachableForageShareCacheValid[civ]) return _reachableForageShareCache[civ];

        Fix64 share = Fix64.Parse("0.4");
        foreach (EconomyEffect effect in _content.Effects)
        {
            if (effect.Kind != "mod" || effect.Stat != "forage.reachable_stock" ||
                effect.Value is not { } value || !_completedProjects[civ][effect.ProjectIndex]) continue;
            share = effect.Operation switch
            {
                "set" => value,
                "pct" => share * (Fix64.One + value),
                "mult" => share * value,
                "flat" => share + value,
                _ => share,
            };
        }
        share = Fix64.Clamp(share, Fix64.Zero, Fix64.One);
        _reachableForageShareCache[civ] = share;
        _reachableForageShareCacheValid[civ] = true;
        return share;
    }

    private Fix64 ReachableForageStock(SettlementState settlement)
    {
        Fix64 share = ReachableForageShare(settlement.Civilization);
        Fix64 stock = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile))
            stock += _forageStock[tile] * share;
        return stock;
    }

    private void InvalidateReachableForageShare(int civ)
    {
        if (_reachableForageShareCacheValid is not null) _reachableForageShareCacheValid[civ] = false;
    }

    private Fix64 SeasonalForageFoodValue(SettlementState settlement, int season)
    {
        Fix64 freshValue = FoodValue(Good.Plant, settlement);
        Fix64 value = freshValue;
        if (season == 3 && HasProject(settlement.Civilization, "FOR-02"))
            value += Fix64.Parse("0.3") * (FoodValue(Good.Roots, settlement) - freshValue);
        if (season == 2 && HasProject(settlement.Civilization, "FOR-03"))
            value += Fix64.Parse("0.4") * (FoodValue(Good.Nuts, settlement) - freshValue);
        if (season == 2 && HasProject(settlement.Civilization, "FOR-04"))
            value += Fix64.Parse("0.2") * (FoodValue(Good.WildGrain, settlement) - freshValue);
        return value;
    }

    private void PlanAndWork(SettlementState settlement, int season)
    {
        // Stock that survived the last season pays its age-wear before current-season demand is planned.
        // Goods made below therefore stay whole through the season in which they are produced.
        WearLevyArms(settlement);
        if (settlement.Metal is not null && CivInBronze(settlement.Civilization))
            WearMilitaryGoodsBeforePlanning(settlement);
        MetalStatistics traceStatsBefore = settlement.Id == 35 ? MetalStats(settlement.Civilization) : default;
        Fix64[,] actionWork = _actionWorkScratch;
        foreach (int row in _actionWorkTouchedRows)
            for (int column = 0; column < (int)SkillFamily.Count; column++)
                actionWork[row, column] = Fix64.Zero;
        _actionWorkTouchedRows.Clear();
        if (actionWork.GetLength(0) < _figures.Count)
        {
            int capacity = Math.Max(16, actionWork.GetLength(0));
            while (capacity < _figures.Count) capacity *= 2;
            actionWork = new Fix64[capacity, (int)SkillFamily.Count];
            _actionWorkScratch = actionWork;
        }
        Fix64 totalWork = Fix64.Zero, baseCapacity = Fix64.Zero;
        List<FigureState> residents = Residents(settlement.Id);
        for (int r = 0; r < residents.Count; r++)
        {
            FigureState figure = residents[r];
            _actionWorkTouchedRows.Add(figure.Index);
            figure.Job = EconomyJob.None;
            figure.WorkThisSeason = Fix64.Zero;
            figure.HuntWorkThisSeason = Fix64.Zero;
            figure.HuntingInjuryHazard = Fix64.Zero;
            figure.FireWorkThisSeason = Fix64.Zero;
            figure.Task = 0;
            BeginHealthSeason(figure, season);
            baseCapacity += BaseWorkCapacity(figure);
            totalWork += WorkCapacity(figure);
        }
        settlement.LedgerCapacity = totalWork;
        Fix64 effectiveCapacity = totalWork;

        Fix64 fireWork = AssignFireKeeper(settlement);
        totalWork -= fireWork;
        Fix64 careWork = AllocateCare(settlement);
        totalWork -= careWork;
        Fix64 staffWork = settlement.Civic is not null ? StaffRoles(settlement) : Fix64.Zero;
        totalWork -= staffWork;
        if (IndustryChain) RollStrike(settlement); // before any works are used this season
        if (DiscoveryChain) { BurnEngines(settlement); EmitSoot(settlement); }
        if (IndustryChain) { BurnRail(settlement); BurnSteamBase(settlement); SendColonyStaple(settlement); EmitPollution(settlement); }
        Fix64 openingFoodStores = Fix64.Zero, openingFoodNeed = Fix64.Zero;
        bool openingFoodShort = false;
        bool skipScoutsWhenFoodShort = SkipScoutsWhenFoodShortForCivsForDiagnostics is { } skipForCiv &&
            (uint)settlement.Civilization < (uint)skipForCiv.Length && skipForCiv[settlement.Civilization];
        if (FoodWorkAttributionTraceEnabled || skipScoutsWhenFoodShort)
        {
            openingFoodStores = FoodStores(settlement);
            openingFoodNeed = FoodNeed(settlement, season % 4 == 3);
            if (settlement.UnderInvestment) openingFoodNeed *= Fix64.Parse("0.75");
            openingFoodShort = openingFoodStores < openingFoodNeed;
        }
        Fix64 scoutWork = skipScoutsWhenFoodShort && openingFoodShort
            ? Fix64.Zero : AssignScouts(settlement, season);
        totalWork -= scoutWork;
        Fix64 upkeepBudget = WeirUpkeepBudget(settlement, totalWork);
        totalWork -= upkeepBudget;
        Fix64 orchardUpkeep = OrchardUpkeepBudget(settlement, totalWork);
        totalWork -= orchardUpkeep;
        Fix64 b28AvailableWork = settlement.Id == 35 ? totalWork : Fix64.Zero;
        // The Bronze Age metal chain reserves its labor first, at most MetalPushLaborCap of the work (docs/MVP/23 §7.3).
        MetalPlan? metalPlan = null;
        Fix64[]? toolWork = null;
        if (settlement.Metal is not null && CivInBronze(settlement.Civilization))
        {
            metalPlan = PlanMetal(settlement, totalWork);
            if (_toolWorkScratch.Length < _figures.Count)
            {
                int capacity = Math.Max(16, _toolWorkScratch.Length);
                while (capacity < _figures.Count) capacity *= 2;
                _toolWorkScratch = new Fix64[capacity];
            }
            foreach (FigureState figure in residents) _toolWorkScratch[figure.Index] = Fix64.Zero;
            toolWork = _toolWorkScratch;
            // Mining-camp crews dig first (docs/MVP/22 §5.2); what the face does not need of them works at home this season.
            metalPlan.CampWork = WorkCamps(settlement, metalPlan, toolWork, season);
            totalWork -= metalPlan.CampWork;
            totalWork -= metalPlan.Budget;
        }
        // Civic construction (docs/MVP/23 §8): canals, then Markets, Temples, the Palace and the rest, at most CivicLaborShare.
        Fix64 civicWork = Fix64.Zero, civicCanals = Fix64.Zero, civicHousing = Fix64.Zero;
        if (settlement.Civic is { } civicState && CohesionLive(settlement))
        {
            Fix64 canalUpkeep = Fix64.Min(totalWork, Fix64.FromInt(civicState.Canals.Count) / 40); // 0.1 ws a canal a year
            totalWork -= canalUpkeep;
            (civicWork, civicCanals, civicHousing) = PlanCivic(settlement, totalWork);
        }
        if (settlement.Civic is { } civicTraceRequest) civicTraceRequest.TraceCivicRequested = civicWork;
        Fix64 civicAssigned = Fix64.Zero;
        Fix64 upkeepRemaining = upkeepBudget;
        settlement.LedgerPlannable = totalWork;
        Fix64 need = FoodNeed(settlement, season % 4 == 3);
        if (settlement.UnderInvestment) need *= Fix64.FromRatio(75, 100);
        Fix64 stores = FoodStores(settlement);
        Fix64 foodShare = stores < need ? Fix64.Parse("0.85") : stores < need * 2 ? Fix64.Parse("0.70") : Fix64.Parse("0.48");
        if (settlement.FoodSecurity < Fix64.Parse("0.9")) foodShare = Fix64.Parse("0.9");
        settlement.LedgerFoodShareRule = settlement.FoodSecurity < Fix64.Parse("0.9") ? (byte)1
            : stores < need ? (byte)2 : stores < need * 2 ? (byte)3 : (byte)4;
        if (ShouldPreserveCityTown(settlement))
        {
            if (foodShare > Fix64.FromRatio(75, 100)) settlement.LedgerFoodShareRule = 5;
            foodShare = Fix64.Min(foodShare, Fix64.FromRatio(75, 100));
        }
        bool emergencyFoodWork = FullFoodWorkWhenShortForCivsForDiagnostics is { } emergencyFoodCivs &&
            (uint)settlement.Civilization < (uint)emergencyFoodCivs.Length && emergencyFoodCivs[settlement.Civilization] &&
            EmergencyFoodWorkEligibleForDiagnostics(season, settlement.FoodSecurity, stores, need, enabled: true);
        // Construction labor floor: once the metal age has begun, food may not take more than FoodShareCapOutsideHunger of the plannable
        // work unless the settlement is actually short of food (rule 1). The rest stays for building, materials and civic works, which
        // otherwise got 2-3% of a settlement's labor and starved every late structure of its stone and hands (docs/MVP/28).
        Fix64 capWithheldShare = Fix64.Zero;
        if (metalPlan is not null && settlement.LedgerFoodShareRule != 1)
        {
            Fix64 capped = Fix64.Min(foodShare, _civic.FoodShareCap);
            capWithheldShare = foodShare - capped;
            foodShare = capped;
        }
        foodShare = EmergencyFoodWorkShare(foodShare, emergencyFoodWork);
        if (foodShare >= Fix64.One) capWithheldShare = Fix64.Zero;
        if (settlement.Civic is { } civicTraceFood) civicTraceFood.TraceFoodShare = foodShare;
        Fix64 foodWork = totalWork * foodShare;
        Fix64 capWithheld = totalWork * capWithheldShare;
        Fix64 foodWorkRequested = foodWork;
        // Civic labor comes out of what food leaves, never out of the food work (docs/MVP/23 §8 structures are built in plenty).
        // A queued Palisade keeps its urgent build labor ahead of civic work: a daughter with less than a season of stores
        // spends 85% on food, and the civic builders took the whole remainder (07d, B28 labor reservation).
        Fix64 palisadeReserve = Fix64.Zero;
        if (settlement.BuildTarget == Structure.Palisade && !HasPhysicalDefense(settlement) && CanBuild(settlement.Civilization, Structure.Palisade))
            palisadeReserve = Fix64.Min(Fix64.Min(Fix64.FromInt(3), totalWork * Fix64.FromRatio(25, 100)),
                Fix64.Max(Fix64.Zero, StructureBuildLabor(settlement, Structure.Palisade) - settlement.BuildProgress));
        civicWork = Fix64.Min(civicWork, Fix64.Max(Fix64.Zero, totalWork - foodWork - palisadeReserve));
        if (settlement.Civic is { } civicTraceAssigned) civicTraceAssigned.TraceCivicAssigned = civicWork;
        totalWork -= civicWork;
        foodWork = Fix64.Min(foodWork, totalWork);
        Fix64 buildBudget = Fix64.Max(Fix64.Zero, totalWork - foodWork);
        Fix64 civicRemaining = civicWork;
        bool proactivePalisade = settlement.BuildTarget == Structure.Palisade && !HasPhysicalDefense(settlement);
        // A Market town builds housing ahead, up to three dwellings' labor a season (07d R2); villages build one at a time.
        Fix64 buildCeiling = IsMarketTown(settlement) ? Fix64.FromInt(3) : Fix64.FromInt(1);
        Fix64 ordinaryBuildWork = HasBuildCandidate(settlement, season)
            ? Fix64.Min(buildBudget, Fix64.Min(buildCeiling, totalWork * Fix64.Parse("0.12")))
            : Fix64.Zero;
        Fix64 fuelTarget = PalisadeFuelTarget(settlement, season, metalPlan is not null);
        Fix64 woodTarget = proactivePalisade
            ? ProactivePalisadeWoodTarget(settlement, season, metalPlan is not null)
            : metalPlan is not null ? fuelTarget : SeasonalFuelReserveTarget(settlement, season);
        // Build procurement is separate from build-slot selection: a wanted structure can ask for timber before it is affordable,
        // while foundation ordering and the affordability gate still decide what is actually built.
        Fix64 buildWoodNeed = BasicBuildWoodProcurementNeed(settlement, season);
        // A player's build focus and the autonomous planner both ask for timber on top of the fuel buffer.
        Fix64 focusWoodNeed = BuildFocusWoodNeed(settlement, season);
        Fix64 constructionWoodNeed = Fix64.Max(Fix64.Max(buildWoodNeed, focusWoodNeed), IronBuildWoodProcurementNeed(settlement));
        woodTarget += constructionWoodNeed;
        Fix64 woodStock = settlement.Stores[(int)Good.Wood];
        bool proactiveWoodShortfall = proactivePalisade && woodStock < woodTarget;
        Fix64 ordinaryMaterialWork = B28MaterialWork(totalWork, foodWork, ordinaryBuildWork, proactive: false);
        Fix64 herdMaintenanceWork = DomesticHerdWorkNeed(settlement);
        Fix64 herdWork = CanTameFromRange(settlement) ? ordinaryMaterialWork * Fix64.Half : Fix64.Zero;
        herdWork = Fix64.Min(ordinaryMaterialWork, Fix64.Max(herdWork, herdMaintenanceWork));
        Fix64 materialBudgetBeforeUrgentBuild = B28MaterialWork(totalWork, foodWork, ordinaryBuildWork, proactive: true);
        Fix64 materialAfterHerd = Fix64.Max(Fix64.Zero, materialBudgetBeforeUrgentBuild - herdWork);
        Fix64 protectedWoodWork = proactiveWoodShortfall
            ? B28WoodShortWork(materialAfterHerd, woodStock, woodTarget, metalPlan is not null, proactivePalisade)
            : Fix64.Zero;
        Fix64 protectedMaterial = B28ProtectedMaterial(herdWork, protectedWoodWork, proactiveWoodShortfall);
        Fix64 buildWork = ordinaryBuildWork;
        if (proactivePalisade && ordinaryBuildWork > Fix64.Zero)
            buildWork = B28UrgentPalisadeBuildWork(ordinaryBuildWork, buildBudget, totalWork,
                settlement.BuildProgress, StructureBuildLabor(settlement, Structure.Palisade),
                materialBudgetBeforeUrgentBuild, protectedMaterial);
        if (settlement.BuildTarget == Structure.Palisade && !CanBuild(settlement.Civilization, Structure.Palisade))
            buildWork = B28LockedDefenseBuildWork(buildWork, settlement.BuildProgress,
                StructureBuildLabor(settlement, Structure.Palisade));
        // A queued Palisade may use otherwise unassigned labor, but only after ordinary herd
        // upkeep and the required Chop quota are protected. This preserves wood readiness.
        Fix64 materialWork = proactiveWoodShortfall
            ? B28MaterialWork(totalWork, foodWork, buildWork, proactive: true)
            : B28MaterialWork(totalWork, foodWork, buildWork, proactive: false);
        materialWork -= herdWork;
        // The cap above reserves labor for building, materials and civic works. Building takes at most a few percent and material work 18%, so labor the
        // cap withheld from food that nothing else wants goes back to food rather than standing idle (A7 idle labor, docs/MVP/28 §11).
        // It is taken last, after every other use of a figure's capacity, so it never crowds out the building the cap exists for.
        Fix64 foodOverflow = capWithheld > Fix64.Zero
            ? Fix64.Min(capWithheld, Fix64.Max(Fix64.Zero, totalWork - foodWork - buildWork - materialWork - herdWork)) : Fix64.Zero;
        Fix64 foodOverflowStart = foodOverflow;
        settlement.LedgerFoodWork = foodWork;
        settlement.LedgerBuildWork = buildWork;
        settlement.LedgerMaterialWork = materialWork;
        settlement.LedgerHerdWork = herdWork;
        settlement.LedgerCivicWork = civicWork;
        Fix64 farmWork = Fix64.Zero;
        Fix64 fishWork = Fix64.Zero;
        Fix64 forageWork = Fix64.Zero;
        Fix64 huntWork = Fix64.Zero;
        Fix64 chopWork = Fix64.Zero;
        Fix64 gatherWork = Fix64.Zero;
        Fix64 craftWork = Fix64.Zero;
        Fix64 preserveWork = Fix64.Zero;
        int huntPartyTarget = PlannedHuntPartySize(settlement);
        int huntersAssigned = 0;
        // Reserve Chop work for the hearth fuel buffer and Bronze wood needs. The ordinary
        // and proactive paths use the traced effective yield (~1.8 L/work); metal-plan estimates stay unchanged.
        Fix64 woodShortWork = Fix64.Zero;
        bool constructionWoodShortfall = constructionWoodNeed > Fix64.Zero;
        // A small timber quota must take only its own fraction of a worker; the balance remains available for gathering or craft.
        woodShortWork = B28WoodShortWork(materialWork, settlement.Stores[(int)Good.Wood], woodTarget,
            metalPlan is not null, proactivePalisade, seasonalFuelReserve: metalPlan is null && !proactivePalisade,
            constructionWoodShortfall: constructionWoodShortfall);
        if (!HasResourceInRange(settlement, _woodStock)) woodShortWork = Fix64.Zero;
        bool otherGatherDemand = HasGatherableMaterialDemand(settlement);
        Fix64 modernStoneNeed = ModernSilicaStoneNeed(settlement, metalPlan) + ModernGlassStoneNeed(settlement);
        bool modernStoneGatherDemand = modernStoneNeed > Fix64.Zero &&
            (ModernSilicaStoneInReach(settlement) || ModernGlassStoneInReach(settlement));
        bool gatherDemand = otherGatherDemand || modernStoneGatherDemand;
        bool militaryAssemblyDemand = metalPlan is not null && metalPlan.MilitaryAssemblyNeed > Fix64.Zero &&
            settlement.FoodSecurity >= Fix64.FromRatio(8, 10);
        bool craftToolDemand = HasCraftableToolDemand(settlement) || militaryAssemblyDemand;
        // When the town can also gather inputs or replace tools, keep half of the material budget moving those chains.
        // An isolated construction-wood gap can still use the full share and clear more quickly.
        if (constructionWoodShortfall && (gatherDemand || craftToolDemand))
            woodShortWork = Fix64.Min(woodShortWork, materialWork * Fix64.Half);
        if (_b28PreparedDefenseLedgers.TryGetValue(settlement.Id, out B28PreparedDefenseLedger? preparedWork))
        {
            preparedWork.Food = foodWork;
            preparedWork.Build = buildWork;
            preparedWork.Material = materialWork;
            preparedWork.WoodShortWork = woodShortWork;
            preparedWork.Proactive = proactiveWoodShortfall;
        }

        Fix64 foodRemaining = foodWork;
        Fix64 buildRemaining = buildWork;
        Fix64 materialRemaining = materialWork;
        Fix64 herdRemaining = herdWork;
        Fix64 assignedHerdWork = Fix64.Zero;
        Fix64 assignedBuildWork = Fix64.Zero;
        int foodOrdinal = 0;
        for (int r = 0; r < residents.Count; r++)
        {
            FigureState figure = residents[r];
            int i = figure.Index;
            if (figure.Job == EconomyJob.Scout) continue;
            if (figure.Role != Role.None && figure.Task is MetalTask.Ritual or MetalTask.Records or MetalTask.Administer or MetalTask.Drill or MetalTask.Preach) continue;
            Fix64 available = WorkCapacity(figure) - figure.CareWorkThisSeason - figure.FireWorkThisSeason;
            if (figure.Camp >= 0 && toolWork is not null) available -= toolWork[i];
            if (available <= Fix64.Zero) { figure.Job = EconomyJob.Rest; continue; }
            if (upkeepRemaining > Fix64.Zero)
            {
                Fix64 upkeep = Fix64.Min(available, upkeepRemaining);
                Assign(figure, EconomyJob.Fish, upkeep);
                available -= upkeep;
                upkeepRemaining -= upkeep;
            }
            // Civic builders are adults, taken before the food work so the children's share goes to food (docs/MVP/23 §8).
            if (available > Fix64.Zero && civicRemaining > Fix64.Zero && figure.Age >= 14)
            {
                Fix64 amount = Fix64.Min(available, civicRemaining);
                Assign(figure, EconomyJob.Build, amount);
                if (figure.Task == 0) figure.Task = MetalTask.Build;
                civicAssigned += amount;
                if (toolWork is not null) toolWork[i] += amount;
                available -= amount;
                civicRemaining -= amount;
            }
            // The metal budget was taken out of the settlement's work as a lump, but only adults can spend it. Adults taking food
            // first leave it as children's idle capacity (B12), so an adult takes its share of the reserve ahead of food.
            if (AdultsTakeMetalReserveFirst && metalPlan is not null && toolWork is not null && available > Fix64.Zero && figure.Age >= 14)
            {
                Fix64 open = Unassigned(metalPlan);
                if (open > Fix64.Zero)
                {
                    Fix64 amount = Fix64.Min(available, open);
                    AssignMetalWork(figure, i, amount, metalPlan, toolWork);
                    available -= amount;
                }
            }
            if (foodRemaining > Fix64.Zero && available > Fix64.Zero)
            {
                Fix64 amount = Fix64.Min(available, foodRemaining);
                EconomyJob job = PickFoodJob(settlement, season, foodOrdinal++, figure,
                    huntPartyTarget, ref huntersAssigned);
                Assign(figure, job, amount);
                if (job == EconomyJob.Hunt) figure.HuntWorkThisSeason += amount;
                SkillFamily? foodSkill = SkillForJob(job);
                if (foodSkill.HasValue) actionWork[i, (int)foodSkill.Value] += amount;
                AccumulateJob(job, amount, ref forageWork, ref huntWork, ref fishWork, ref farmWork, ref preserveWork);
                if (toolWork is not null && job == EconomyJob.Farm) toolWork[i] += amount;
                available -= amount;
                foodRemaining -= amount;
            }
            if (available > Fix64.Zero && buildRemaining > Fix64.Zero)
            {
                Fix64 amount = Fix64.Min(available, buildRemaining);
                Assign(figure, EconomyJob.Build, amount);
                assignedBuildWork += amount;
                if (toolWork is not null)
                {
                    toolWork[i] += amount;
                    assignedBuildWork += KitBuildBonus(settlement, figure, amount);
                }
                available -= amount;
                buildRemaining -= amount;
            }
            if (metalPlan is not null && toolWork is not null && available > Fix64.Zero && figure.Age >= 14)
            {
                Fix64 open = Unassigned(metalPlan);
                if (open > Fix64.Zero)
                {
                    Fix64 amount = Fix64.Min(available, open);
                    AssignMetalWork(figure, i, amount, metalPlan, toolWork);
                    available -= amount;
                }
            }
            if (available > Fix64.Zero && herdRemaining > Fix64.Zero && figure.Age >= 14 &&
                (herdMaintenanceWork > Fix64.Zero || HasTameableHerdInRange(settlement)))
            {
                Fix64 amount = Fix64.Min(available, herdRemaining);
                Assign(figure, EconomyJob.Herd, amount);
                actionWork[i, (int)SkillFamily.Herd] += amount;
                available -= amount;
                herdRemaining -= amount;
                assignedHerdWork += amount;
            }
            if (available > Fix64.Zero && materialRemaining > Fix64.Zero)
            {
                Fix64 amount = Fix64.Min(available, materialRemaining);
                // Figure IDs keep attribution stable, but rotate the residual worker's fallback job each season so a small
                // settlement cannot permanently omit gathering or crafting. A wood quota is consumed only by the exact
                // fraction it needs; excess labor on that same worker still enters the fallback pool.
                Fix64 chopAmount = Fix64.Min(woodShortWork, amount);
                if (chopAmount > Fix64.Zero)
                {
                    Assign(figure, EconomyJob.Chop, chopAmount);
                    chopWork += chopAmount;
                    actionWork[i, (int)SkillFamily.Chop] += chopAmount;
                    woodShortWork -= chopAmount;
                }
                Fix64 fallbackAmount = amount - chopAmount;
                if (fallbackAmount > Fix64.Zero)
                {
                    Fix64 gatherAmount = Fix64.Zero;
                    Fix64 craftAmount = Fix64.Zero;
                    if (gatherDemand && craftToolDemand)
                    {
                        gatherAmount = fallbackAmount * Fix64.Half;
                        craftAmount = fallbackAmount - gatherAmount;
                    }
                    else if (gatherDemand) gatherAmount = fallbackAmount;
                    else if (craftToolDemand) craftAmount = fallbackAmount;
                    else
                    {
                        // When no concrete demand is visible, deterministic seasonal rotation prevents permanent job lock-in.
                        long rotation = ((figure.Id % 3) + (season % 3) + (settlement.Id % 3)) % 3;
                        if (rotation == 0) craftAmount = fallbackAmount;
                        else if (rotation == 1)
                        {
                            Assign(figure, EconomyJob.Chop, fallbackAmount);
                            chopWork += fallbackAmount;
                            actionWork[i, (int)SkillFamily.Chop] += fallbackAmount;
                        }
                        else gatherAmount = fallbackAmount;
                    }
                    if (gatherAmount > Fix64.Zero)
                    {
                        Assign(figure, EconomyJob.Gather, gatherAmount);
                        gatherWork += gatherAmount;
                        actionWork[i, (int)SkillFamily.Gather] += gatherAmount;
                    }
                    if (craftAmount > Fix64.Zero)
                    {
                        Assign(figure, EconomyJob.Craft, craftAmount);
                        craftWork += craftAmount;
                        TraceWp7CraftAssignment(figure, craftAmount, "general_craft");
                    }
                }
                if (toolWork is not null) toolWork[i] += amount;
                available -= amount;
                materialRemaining -= amount;
            }
            if (foodOverflow > Fix64.Zero && available > Fix64.Zero)
            {
                Fix64 amount = Fix64.Min(available, foodOverflow);
                EconomyJob job = PickFoodJob(settlement, season, foodOrdinal++, figure,
                    huntPartyTarget, ref huntersAssigned);
                Assign(figure, job, amount);
                if (job == EconomyJob.Hunt) figure.HuntWorkThisSeason += amount;
                SkillFamily? foodSkill = SkillForJob(job);
                if (foodSkill.HasValue) actionWork[i, (int)foodSkill.Value] += amount;
                AccumulateJob(job, amount, ref forageWork, ref huntWork, ref fishWork, ref farmWork, ref preserveWork);
                if (toolWork is not null && job == EconomyJob.Farm) toolWork[i] += amount;
                available -= amount;
                foodOverflow -= amount;
            }
            if (figure.WorkThisSeason <= Fix64.Zero) figure.Job = EconomyJob.Rest;
        }
        foodWork += foodOverflowStart - foodOverflow;
        settlement.LedgerFoodWork = foodWork;
        Fix64 foodWorkAssigned = foodWork - foodRemaining;

        // The baseline food mix assumes roughly 70% forage and 30% scavenging. Keep
        // scavenging work within that budget; assigning a fixed three-person hunting
        // party otherwise consumes 40–60% of early food labor at the lower rung-0 rate.
        Fix64 scavengingBudget = foodWork * Fix64.Parse("0.30");
        Fix64 excessScavengingWork = Fix64.Max(Fix64.Zero, huntWork - scavengingBudget);
        for (int ordinal = residents.Count - 1; ordinal >= 0 && excessScavengingWork > Fix64.Zero; ordinal--)
        {
            FigureState figure = residents[ordinal];
            int i = figure.Index;
            if (figure.HuntWorkThisSeason <= Fix64.Zero) continue;
            Fix64 shifted = Fix64.Min(figure.HuntWorkThisSeason, excessScavengingWork);
            figure.HuntWorkThisSeason -= shifted;
            actionWork[i, (int)SkillFamily.Hunt] -= shifted;
            actionWork[i, (int)SkillFamily.Forage] += shifted;
            huntWork -= shifted;
            forageWork += shifted;
            excessScavengingWork -= shifted;
            if (figure.HuntWorkThisSeason <= Fix64.Zero && figure.Job == EconomyJob.Hunt)
                figure.Job = EconomyJob.Forage;
        }

        ReplaceWornTools(settlement);
        WearLevyArms(settlement);
        Fix64 forageMod = Modifier(settlement.Civilization, "forage.yield");
        Fix64 appliedForageWork = LimitActionWorkByTool(settlement, "forage", forageWork);
        ScaleSkillWork(actionWork, SkillFamily.Forage, forageWork, appliedForageWork);
        Fix64 productiveForageWork = SkillWeightedWork(actionWork, SkillFamily.Forage);
        Fix64 forageRate = ActionRate("forage", Fix64.Parse("3.2"), settlement, "forage",
            toolWork: appliedForageWork);
        Fix64 foragePotentialYield = productiveForageWork * forageRate * forageMod;
        Fix64 forageStockBeforeHarvest = FoodWorkAttributionTraceEnabled ? ReachableForageStock(settlement) : Fix64.Zero;
        Fix64 foodBeforeForage = FoodStores(settlement);
        Fix64 foraged = Harvest(settlement, EconomyJob.Forage, productiveForageWork, forageRate * forageMod, Good.Plant, _forageStock, 1);
        WearActionTool(settlement, "forage", appliedForageWork, Fix64.Parse("3.2"), forageMod);
        PracticeSkill(actionWork, SkillFamily.Forage);
        ReclassifyForage(settlement, foraged, season % 4);
        RecordAction(settlement, ActionForage, forageWork, appliedForageWork, productiveForageWork * forageRate * forageMod, foraged,
            FoodStores(settlement) - foodBeforeForage);

        Fix64 foodBeforeHunt = FoodStores(settlement);
        Fix64 huntedUnits = Fix64.Zero;
        Fix64 appliedHuntWork = LimitActionWorkByTool(settlement, "hunt", huntWork, huntersAssigned);
        Fix64 huntBase = ScavengeRate(settlement, huntersAssigned, appliedHuntWork);
        bool hasHunt = HasResourceInRange(settlement, _herdFoodStock) || CanBowHuntSmallGame(settlement, huntersAssigned);
        Fix64 rate = ActionRate("hunt", huntBase, settlement, "hunt", huntersAssigned, appliedHuntWork);
        ScaleHuntWork(settlement, huntWork, appliedHuntWork);
        ScaleSkillWork(actionWork, SkillFamily.Hunt, huntWork, appliedHuntWork);
        Fix64 productiveHuntWork = SkillWeightedWork(actionWork, SkillFamily.Hunt);
        Fix64 huntedYield = Fix64.Zero;
        Fix64 huntInjuryRate = HuntInjuryRate(settlement, huntersAssigned);
        foreach (FigureState figure in Residents(settlement.Id))
        {
            if (figure.HuntWorkThisSeason > Fix64.Zero)
                figure.HuntingInjuryHazard = figure.HuntWorkThisSeason * huntInjuryRate;
        }
        if (hasHunt)
        {
            bool cooperativeDrive = huntersAssigned >= 6 && HasProject(settlement.Civilization, "HNT-04");
            huntedYield = _hasIndividualHerds
                ? HuntIndividualHerds(settlement, productiveHuntWork, rate, season, cooperativeDrive, huntersAssigned: huntersAssigned)
                : Harvest(settlement, EconomyJob.Hunt, productiveHuntWork, rate, Good.Meat, _herdFoodStock, 2,
                    SustainableHuntLimit(settlement));
            huntedUnits = huntedYield;
            if (!_hasIndividualHerds) AddAggregateHuntByproducts(settlement, huntedYield, FiefChain);
        }
        else if (huntWork > Fix64.Zero)
            Harvest(settlement, EconomyJob.Hunt, productiveHuntWork, rate, Good.Meat, _herdFoodStock, 2, Fix64.Zero);
        WearActionTool(settlement, "hunt", appliedHuntWork, huntBase, Fix64.One, huntersAssigned);
        PracticeSkill(actionWork, SkillFamily.Hunt);
        RecordAction(settlement, ActionHunt, huntWork, appliedHuntWork, productiveHuntWork * rate, huntedUnits,
            FoodStores(settlement) - foodBeforeHunt);

        Fix64 weirFishYield = WeirCatch(settlement, upkeepBudget - upkeepRemaining, season % 4, false);
        settlement.Stores[(int)Good.Fish] += ModernAquacultureFishPerSeason(settlement);
        Fix64 fishYield = Fix64.Zero;
        if (fishWork > Fix64.Zero)
        {
            Fix64 appliedFishWork = LimitActionWorkByTool(settlement, "fish", fishWork);
            ScaleSkillWork(actionWork, SkillFamily.Fish, fishWork, appliedFishWork);
            Fix64 fishRate = ActionRate("fish", Fix64.One, settlement, "fish", toolWork: appliedFishWork);
            Fix64 foodBeforeFish = FoodStores(settlement);
            Fix64 fishWorkDone = SkillWeightedWork(actionWork, SkillFamily.Fish);
            Fix64 fished = HarvestFish(settlement, fishWorkDone, appliedFishWork, fishRate, season % 4);
            fishYield = fished;
            RecordAction(settlement, ActionFish, fishWork, appliedFishWork, fishWorkDone * fishRate, fished, FoodStores(settlement) - foodBeforeFish);
            PracticeSkill(actionWork, SkillFamily.Fish);
        }

        Fix64 foodBeforeFields = FoodStores(settlement);
        Fix64 grainBeforeHarvest = settlement.Stores[(int)Good.Grain];
        if (farmWork > Fix64.Zero)
        {
            Fix64 productiveFarmWork = SkillWeightedWork(actionWork, SkillFamily.Farm);
            if (metalPlan is not null) productiveFarmWork += KitFarmBonus(settlement, actionWork);
            productiveFarmWork = ModernTractorFarmWork(settlement, productiveFarmWork);
            settlement.FarmWorkThisYear += productiveFarmWork;
            PracticeSkill(actionWork, SkillFamily.Farm);
            if (season % 4 == 2) HarvestFields(settlement, season / 4);
        }
        else if (season % 4 == 2) HarvestFields(settlement, season / 4);
        Fix64 fieldFood = FoodStores(settlement) - foodBeforeFields;
        RecordAction(settlement, ActionFarm, farmWork, farmWork, fieldFood, fieldFood, fieldFood);
        Fix64 grainYield = Fix64.Max(Fix64.Zero, settlement.Stores[(int)Good.Grain] - grainBeforeHarvest);

        Fix64 woodBeforeChop = settlement.Stores[(int)Good.Wood];
        Fix64 chopApplied = chopWork;
        if (chopWork > Fix64.Zero && metalPlan is not null && AnyMetalChopper(settlement, actionWork))
            ChopWithKits(settlement, actionWork, chopWork, WoodChopLimit(settlement, metalPlan) + E3FuelNeed(settlement, season % 4 == 3));
        else if (chopWork > Fix64.Zero)
        {
            Fix64 appliedChopWork = LimitActionWorkByTool(settlement, "chop", chopWork);
            if (_b28PreparedDefenseLedgers.TryGetValue(settlement.Id, out B28PreparedDefenseLedger? preparedChop))
            {
                preparedChop.ChopWork = chopWork;
                preparedChop.EffectiveChopWork = appliedChopWork;
            }
            chopApplied = appliedChopWork;
            if (settlement.Id == 35 && _b28LocalWoodLedger is { } chopLedger) chopLedger.EffectiveChopWork += appliedChopWork;
            ScaleSkillWork(actionWork, SkillFamily.Chop, chopWork, appliedChopWork);
            Fix64 chopRate = ActionRate("chop", Fix64.FromInt(3), settlement, "chop",
                toolWork: appliedChopWork) * Modifier(settlement.Civilization, "wood_yield");
            if (metalPlan is not null)
                AddMetalStat(settlement.Civilization, StatChopWood, HarvestWoodSpread(settlement,
                    Fix64.Min(SkillWeightedWork(actionWork, SkillFamily.Chop) * chopRate, WoodChopLimit(settlement, metalPlan) + E3FuelNeed(settlement, season % 4 == 3))));
            else
                Harvest(settlement, EconomyJob.Chop, SkillWeightedWork(actionWork, SkillFamily.Chop), chopRate, Good.Wood, _woodStock, 4);
            WearActionTool(settlement, "chop", appliedChopWork, Fix64.FromInt(2), Modifier(settlement.Civilization, "wood_yield"));
            PracticeSkill(actionWork, SkillFamily.Chop);
        }
        Fix64 choppedWood = Fix64.Max(Fix64.Zero, settlement.Stores[(int)Good.Wood] - woodBeforeChop);
        RecordAction(settlement, ActionChop, chopWork, chopApplied, choppedWood, choppedWood, choppedWood);
        if (gatherWork > Fix64.Zero)
        {
            Fix64 gatherUsed = GatherMaterials(settlement, gatherWork, SkillWeightedWork(actionWork, SkillFamily.Gather), modernStoneNeed,
                otherGatherDemand);
            ScaleSkillWork(actionWork, SkillFamily.Gather, gatherWork, gatherUsed);
            // If the requested raw inputs were fulfilled or unavailable, give the unused share to the craft bucket.
            // Crafting has no skill attribution, so this can be redirected without changing figure-level skill state.
            craftWork += Fix64.Max(Fix64.Zero, gatherWork - gatherUsed);
            PracticeSkill(actionWork, SkillFamily.Gather);
        }
        Fix64 craftLeft = Fix64.Zero;
        if (craftWork > Fix64.Zero)
        {
            Fix64 assemblyReserve = Fix64.Zero;
            if (militaryAssemblyDemand && metalPlan is not null)
                assemblyReserve = Fix64.Min(metalPlan.MilitaryAssemblyNeed, craftWork);
            if (metalPlan is not null) metalPlan.CraftWorkBeforeTools = craftWork;
            craftLeft = CraftTools(settlement, craftWork, assemblyReserve, out Fix64 protectedAssembly);
            if (metalPlan is not null)
            {
                metalPlan.MilitaryAssemblyReserved = protectedAssembly;
                metalPlan.CraftWorkAfterTools = craftLeft;
            }
        }
        if (preserveWork > Fix64.Zero) Preserve(settlement, preserveWork);
        if (assignedHerdWork > Fix64.Zero)
        {
            HerdAnimals(settlement, assignedHerdWork, SkillWeightedWork(actionWork, SkillFamily.Herd), season / 4);
            PracticeSkill(actionWork, SkillFamily.Herd);
        }
        if (assignedBuildWork > Fix64.Zero)
        {
            // A walls Corvée feeds the defensive construction queue (22 §4.3, §7.2); other targets
            // accelerate civic works in WorkCivic.
            if (CorveeAt(settlement.Id) == CorveeTarget.Walls) assignedBuildWork *= Fix64.FromRatio(3, 2);
            settlement.BuildProgress += assignedBuildWork;
        }
        if (metalPlan is not null && toolWork is not null)
        {
            civicAssigned -= TransferCivicWorkToMetalCompletion(settlement, metalPlan, civicAssigned, civicCanals, civicHousing);
            TraceB12MiningPlanIfNeeded(settlement, metalPlan, season);
            CaptureB12T18Snapshot(settlement, metalPlan, season, fireWork, careWork, staffWork, scoutWork,
                upkeepBudget, orchardUpkeep, foodWorkRequested, foodWorkAssigned, civicAssigned, buildWork - buildRemaining,
                assignedHerdWork, materialWork - materialRemaining);
            RunMetal(settlement, metalPlan, craftLeft, toolWork, season);
        }
        if (civicAssigned > Fix64.Zero) WorkCivic(settlement, civicAssigned, civicCanals, civicHousing);
        TryCompleteCivic(settlement);
        if (_deadwoodUsed is not null && settlement.Civic is not null) BurnE3Fuel(settlement, season % 4 == 3, _deadwoodUsed);
        if (ProactiveBronzeDefenseForDiagnostics && season % 8 == 0 && _b28ProactiveDefenseSettlements.Contains(settlement.Id) &&
            SettlementHasQueuedPhysicalDefenseBuild(settlement.Id))
        {
            B28DefenseWorkRows.Add($"season={season} settlement=s{settlement.Id} available={b28AvailableWork.ToDoubleForDisplay():F2} food={foodWork.ToDoubleForDisplay():F2} " +
                $"material={materialWork.ToDoubleForDisplay():F2} chop={chopWork.ToDoubleForDisplay():F2} wood={settlement.Stores[(int)Good.Wood].ToDoubleForDisplay():F1} " +
                $"target={settlement.BuildTarget} progress={settlement.BuildProgress.ToDoubleForDisplay():F2}");
        }
        if (settlement.Id == 35 && SettlementHasQueuedPhysicalDefenseBuild(35))
        {
            MetalStatistics traceStatsAfter = MetalStats(settlement.Civilization);
            Fix64 assignedMetal = metalPlan is null ? Fix64.Zero : metalPlan.BuildAssigned + metalPlan.MineAssigned + metalPlan.CharcoalAssigned + metalPlan.SmeltAssigned;
            B28DefenseWorkTrace = $"season={season} available={b28AvailableWork.ToDoubleForDisplay():F2} food={foodWork.ToDoubleForDisplay():F2} " +
                $"metal={assignedMetal.ToDoubleForDisplay():F2} civic={civicAssigned.ToDoubleForDisplay():F2} " +
                $"chop={chopWork.ToDoubleForDisplay():F2} build={assignedBuildWork.ToDoubleForDisplay():F2} " +
                $"wood={settlement.Stores[(int)Good.Wood].ToDoubleForDisplay():F1} harvested={(traceStatsAfter.ChopWood - traceStatsBefore.ChopWood).ToDoubleForDisplay():F1} " +
                $"fuel={(traceStatsAfter.OtherWood - traceStatsBefore.OtherWood).ToDoubleForDisplay():F1} forest={StandingWoodInRange(settlement.SiteTile).ToDoubleForDisplay():F1} " +
                $"target={settlement.BuildTarget} progress={settlement.BuildProgress.ToDoubleForDisplay():F2}";
        }
        if (FoodWorkAttributionTraceEnabled)
        {
            _foodWorkAttribution[settlement.Id] = new FoodWorkAttribution(openingFoodStores, openingFoodNeed, baseCapacity, effectiveCapacity,
                fireWork, careWork, staffWork, scoutWork, upkeepBudget, upkeepBudget - upkeepRemaining, orchardUpkeep,
                foodWorkRequested, foodWorkAssigned, forageWork, huntWork, fishWork, farmWork, preserveWork,
                foragePotentialYield, forageStockBeforeHarvest, foraged, huntedYield, fishYield, weirFishYield, grainYield, Fix64.Zero);
        }
    }

    private void TraceWp7CraftAssignment(FigureState figure, Fix64 work, string activity)
    {
        if (!FiefChain || work <= Fix64.Zero || FiefWp7TraceObserverForDiagnostics is not { } observer) return;
        bool guilds = HasProject(figure.Civilization, "SOC-11");
        Fix64 speed = guilds ? Fix64.Parse("1.5") : Fix64.One;
        observer($"wp7-soc11-training seed={_seed} season={_seasonsCompleted} civ={figure.Civilization} settlement={figure.SettlementId} figure={figure.Id} activity={activity} assignedWork={work.Raw} trainingExposure={ (work * speed).Raw} soc11={guilds.ToString().ToLowerInvariant()} event=non_recipe_role_season");
    }

    private void BeginHealthSeason(FigureState figure, int season)
    {
        figure.DiseaseTreated = false;
        figure.WoundTreated = false;
        figure.MidwifeAttended = false;
        figure.CareRolesThisSeason = 0;
        figure.CareWorkThisSeason = Fix64.Zero;
        if (figure.IllnessSeasons == 0 &&
            Pcg32.ForStream(_seed, IllnessStream, (ulong)figure.Id, season).NextFix01() < HealthEpisodeChance)
            figure.IllnessSeasons = 2;
        if (figure.WoundSeasons == 0 &&
            Pcg32.ForStream(_seed, WoundStream, (ulong)figure.Id, season).NextFix01() < HealthEpisodeChance)
            figure.WoundSeasons = 2;
        UpdateFigureHealth(figure);
    }

    private static void UpdateFigureHealth(FigureState figure)
    {
        // 09 §3.2: a sick woman's fertility contribution is halved. The same health
        // multiplier limits work; wounds and accumulated hunger also reduce capacity.
        Fix64 episodeHealth = figure.IllnessSeasons > 0 ? Fix64.Half : Fix64.One;
        if (figure.WoundSeasons > 0) episodeHealth = Fix64.Min(episodeHealth, Fix64.Parse("0.75"));
        figure.Health = Fix64.Clamp(episodeHealth * (Fix64.One - figure.Hunger * Fix64.Half),
            Fix64.Parse("0.3"), Fix64.One);
    }

    private Fix64 AllocateCare(SettlementState settlement)
    {
        bool remedies = HasProject(settlement.Civilization, "MED-01");
        bool woundCare = HasProject(settlement.Civilization, "MED-02");
        bool midwives = HasProject(settlement.Civilization, "MED-03");
        Fix64 spent = Fix64.Zero;
        // Give time-sensitive births/infants priority, then tend illness and wounds.
        // Patient and provider ties are resolved in stable ascending figure-id order.
        for (int priority = 0; priority < 2; priority++)
        {
            foreach (FigureState patient in Residents(settlement.Id))
            {
                if (priority == 0)
                {
                    if (midwives && (patient.Age == 0 || patient.PregnancySeasons == 1) &&
                        TryAssignCare(patient, MidwifeRole))
                    {
                        patient.MidwifeAttended = true;
                        spent += CarePatientWork;
                    }
                    continue;
                }
                if (remedies && patient.IllnessSeasons > 0 && TryAssignCare(patient, HealerRole))
                {
                    patient.DiseaseTreated = true;
                    spent += CarePatientWork;
                }
                if (woundCare && patient.WoundSeasons > 0 && TryAssignCare(patient, HealerRole))
                {
                    patient.WoundTreated = true;
                    spent += CarePatientWork;
                }
            }
        }
        return spent;
    }

    /// <summary>Reserves eligible adults for scouting under the settlement's scouting policy.</summary>
    private Fix64 AssignScouts(SettlementState settlement, int season)
    {
        int unlockedCount = HasProject(settlement.Civilization, "WAY-01") ? 2 : 1;
        int count = settlement.ScoutPolicy switch
        {
            ScoutPolicy.Zero => 0,
            ScoutPolicy.One => Math.Min(1, unlockedCount),
            ScoutPolicy.Two => Math.Min(2, unlockedCount),
            _ => unlockedCount,
        };
        int requestedCount = count;
        ScoutPlan plan = SelectScouts(settlement, count);
        Fix64 requestedPlanForecast = Fix64.Zero;
        Fix64 noScoutForecast = Fix64.Zero;
        bool traceDecision = ScoutDecisionTraceCivsForDiagnostics is { } traceCivs &&
            (uint)settlement.Civilization < (uint)traceCivs.Length && traceCivs[settlement.Civilization] &&
            season is >= 48 and <= 60;
        if (traceDecision)
        {
            requestedPlanForecast = ForecastWinterFood(settlement, plan);
            noScoutForecast = ForecastWinterFood(settlement, ScoutPlan.Empty);
        }
        string reductionReason = "none";
        if (settlement.ScoutPolicy == ScoutPolicy.Auto && count > 0)
        {
            bool winterShortage = settlement.FoodSecurity >= Fix64.One && season % 4 == 2 &&
                ForecastWinterFood(settlement, plan) < Fix64.One;
            if (settlement.FoodSecurity < Fix64.One || winterShortage)
            {
                reductionReason = settlement.FoodSecurity < Fix64.One ? "food-security" : "winter-forecast";
                plan = SelectScouts(settlement, --count);
            }

            // A queued Palisade can wait indefinitely when hearth fuel consumes each
            // season's small wood inflow. Temporarily release Auto scouts to normal
            // allocation, but only while the winter forecast still covers need.
            bool hasMetalPlan = settlement.Metal is not null && CivInBronze(settlement.Civilization);
            Fix64 palisadeWood = ProactivePalisadeWoodTarget(settlement, season, hasMetalPlan);
            if (settlement.BuildTarget == Structure.Palisade && !HasPhysicalDefense(settlement) &&
                settlement.Stores[(int)Good.Wood] < palisadeWood)
            {
                while (count > 0)
                {
                    ScoutPlan reducedPlan = SelectScouts(settlement, count - 1);
                    if (ForecastWinterFood(settlement, reducedPlan) < Fix64.One) break;
                    plan = reducedPlan;
                    count--;
                    reductionReason = "palisade-wood";
                }
            }
        }
        if (traceDecision)
        {
            Fix64 need = FoodNeed(settlement, season % 4 == 3);
            if (settlement.UnderInvestment) need *= Fix64.Parse("0.75");
            _scoutDecisionTraces.Add(
                $"SCOUT_DECISION civ={settlement.Civilization} settlement=s{settlement.Id} season={season} " +
                $"foodSecurity={settlement.FoodSecurity.ToDoubleForDisplay():F3} opening/need={FoodStores(settlement).ToDoubleForDisplay():F2}/{need.ToDoubleForDisplay():F2} " +
                $"policy={settlement.ScoutPolicy} requested={requestedCount} selected={((plan.FirstFigure >= 0 ? 1 : 0) + (plan.SecondFigure >= 0 ? 1 : 0))} " +
                $"work={plan.Work.ToDoubleForDisplay():F2} reduction={reductionReason} " +
                $"winterForecast(requested/noScout/final)={requestedPlanForecast.ToDoubleForDisplay():F3}/{noScoutForecast.ToDoubleForDisplay():F3}/{ForecastWinterFood(settlement, plan).ToDoubleForDisplay():F3}");
        }
        if (plan.FirstFigure >= 0) AssignScout(plan.FirstFigure);
        if (plan.SecondFigure >= 0) AssignScout(plan.SecondFigure);
        return plan.Work;
    }

    private ScoutPlan SelectScouts(SettlementState settlement, int count)
    {
        int first = -1, second = -1;
        Fix64 work = Fix64.Zero;
        for (int slot = 0; slot < count; slot++)
        {
            int chosen = FindScoutCandidate(settlement, first, second);
            if (chosen < 0) break;
            FigureState figure = _figures[chosen];
            Fix64 available = WorkCapacity(figure) - figure.CareWorkThisSeason - figure.FireWorkThisSeason;
            if (available <= Fix64.Zero) break;
            if (first < 0) first = chosen;
            else second = chosen;
            work += available;
        }
        return new ScoutPlan(first, second, work);
    }

    private int FindScoutCandidate(SettlementState settlement, int excludedFirst, int excludedSecond)
    {
        FigureState? chosen = null;
        int chosenIndex = -1;
        foreach (FigureState figure in Residents(settlement.Id))
        {
            if (figure.Index == excludedFirst || figure.Index == excludedSecond) continue;
            if (figure.Job != EconomyJob.None || figure.Age is < 14 or >= 45 ||
                figure.Role != Role.None || figure.Camp >= 0 || figure.IllnessSeasons > 0 || figure.WoundSeasons > 0 ||
                figure.PregnancySeasons > 0 || WorkCapacity(figure) <= figure.CareWorkThisSeason + figure.FireWorkThisSeason)
                continue;
            if (chosen is null || figure.Health > chosen.Health || figure.Health == chosen.Health && figure.Id < chosen.Id)
            {
                chosen = figure;
                chosenIndex = figure.Index;
            }
        }
        return chosenIndex;
    }

    private void AssignScout(int figureIndex)
    {
        FigureState figure = _figures[figureIndex];
        Fix64 available = WorkCapacity(figure) - figure.CareWorkThisSeason - figure.FireWorkThisSeason;
        if (available > Fix64.Zero) Assign(figure, EconomyJob.Scout, available);
    }

    private bool TryAssignCare(FigureState patient, byte role)
    {
        // MED-01 specifies 0.1 ws per patient-season. Wound care and midwifery use
        // that same provisional cost until their own work rates are specified.
        foreach (FigureState provider in Residents(patient.SettlementId))
        {
            if (provider.Id == patient.Id ||
                provider.Age < 14 || provider.IllnessSeasons > 0 || provider.WoundSeasons > 0 ||
                provider.PregnancySeasons == 1 ||
                WorkCapacity(provider) - provider.CareWorkThisSeason - provider.FireWorkThisSeason < CarePatientWork) continue;
            provider.CareRolesThisSeason |= role;
            provider.CareWorkThisSeason += CarePatientWork;
            provider.WorkThisSeason += CarePatientWork;
            return true;
        }
        return false;
    }

    private EconomyJob PickFoodJob(SettlementState settlement, int season, int ordinal, FigureState figure,
        int huntPartyTarget, ref int huntersAssigned)
    {
        bool fishAvailable = HasAccessibleFishInRange(settlement);
        bool fieldAvailable = settlement.FieldTiles.Count > 0 && HasProject(settlement.Civilization, "AGR-01");
        bool hasHunt = HasResourceInRange(settlement, _herdFoodStock) || CanBowHuntSmallGame(settlement, huntPartyTarget);
        if (hasHunt && figure.Age >= 14 && figure.IllnessSeasons == 0 && figure.WoundSeasons == 0 &&
            WorkCapacity(figure) > Fix64.Zero &&
            huntersAssigned < huntPartyTarget)
        {
            huntersAssigned++;
            return EconomyJob.Hunt;
        }
        int farmInterval = ModernTractorsRunning(settlement) ? 48 : 4;
        if (season % 4 <= 2 && fieldAvailable && ordinal % farmInterval == 0) return EconomyJob.Farm;
        if (fishAvailable && ordinal % 5 == 0) return EconomyJob.Fish;
        if (HasProject(settlement.Civilization, "FOD-02") && settlement.Structures[(int)Structure.DryingRack] > 0 &&
            settlement.Stores[(int)Good.Meat] > Fix64.FromInt(3) && ordinal % 7 == 0) return EconomyJob.Preserve;
        return EconomyJob.Forage;
    }

    private bool CanTameFromRange(SettlementState settlement)
        => settlement.Structures[(int)Structure.Pasture] > 0 && HasTameableHerdInRange(settlement);

    private bool HasTameableHerdInRange(SettlementState settlement)
    {
        bool smallEnabled = HasProject(settlement.Civilization, "HUS-03") &&
            settlement.DomesticSmallStock < DomesticSmallStockCapacity(settlement);
        bool largeEnabled = HasProject(settlement.Civilization, "HUS-04") &&
            settlement.DomesticCattle + settlement.DomesticPigs < DomesticLargeAnimalCapacity(settlement);
        if (!smallEnabled && !largeEnabled) return HasTameableHorses(settlement);
        int year = checked((int)(_seasonsCompleted / 4));
        foreach (WildHerdState herd in _wildHerds)
        {
            if (herd.CurrentAnimals <= Fix64.Zero || herd.TamingYear != year ||
                herd.TamedThisYear >= herd.TamingLimitThisYear ||
                FiefWildHarvestable(herd, settlement.Civilization) <= Fix64.Zero ||
                !IsWithinRange(settlement.SiteTile, herd.CurrentTile)) continue;
            if (smallEnabled && herd.Species == HerdSpecies.WildGoatSheep) return true;
            if (largeEnabled && (herd.Species is HerdSpecies.Aurochs or HerdSpecies.Bison or HerdSpecies.WildBoar)) return true;
        }
        return HasTameableHorses(settlement);
    }

    private void HerdAnimals(SettlementState settlement, Fix64 work, Fix64 productiveWork, int year)
    {
        if (work <= Fix64.Zero || settlement.UnderInvestment || settlement.Structures[(int)Structure.Pasture] <= 0) return;
        Fix64 maintenanceNeed = DomesticHerdWorkNeed(settlement);
        Fix64 maintenanceWork = Fix64.Min(work, maintenanceNeed);
        Fix64 maintenanceShare = maintenanceNeed <= Fix64.Zero ? Fix64.Zero : maintenanceWork / maintenanceNeed;
        Fix64 herdYield = FiefHerdYield(settlement);
        Fix64 meatThisSeason = (settlement.DomesticSmallStock * Fix64.Parse("0.8") +
            settlement.DomesticCattle * Fix64.Parse("2.5") + settlement.DomesticPigs * Fix64.Parse("1.2")) / 4 * maintenanceShare * herdYield;
        settlement.Stores[(int)Good.Meat] += meatThisSeason * ModernFeedlotMeatMultiplier(settlement);
        Fix64 fiefHideYield = FiefChain ? Fix64.FromRatio(3, 2) : Fix64.One;
        settlement.Stores[(int)Good.Hide] += settlement.DomesticSmallStock * Fix64.Parse("0.3") / 4 * maintenanceShare * fiefHideYield;
        settlement.Stores[(int)Good.Hide] += settlement.DomesticCattle * Fix64.Parse("0.45") / 4 * maintenanceShare * fiefHideYield;
        if (settlement.Civic is not null) Milk(settlement, meatThisSeason);
        // No separate waste inventory exists. Approximate pig waste as stored-food consumption.
        ConsumeStoredFoodValue(settlement,
            settlement.DomesticPigs * Fix64.Parse("0.5") / 4 * maintenanceShare);
        // Maintenance is a fixed physical-work obligation; skills increase the remaining
        // taming effort only after that obligation has been met.
        Fix64 tamingWork = Fix64.Max(Fix64.Zero, productiveWork - maintenanceWork);
        Fix64 animalsToTame = tamingWork / Fix64.Parse("0.5");
        if (HasProject(settlement.Civilization, "HUS-01")) animalsToTame *= Fix64.Parse("1.5");
        Fix64 smallRoom = Fix64.Max(Fix64.Zero, DomesticSmallStockCapacity(settlement) - settlement.DomesticSmallStock);
        Fix64 largeRoom = Fix64.Max(Fix64.Zero, DomesticLargeAnimalCapacity(settlement) - settlement.DomesticCattle - settlement.DomesticPigs);
        for (int i = 0; i < _wildHerds.Length && animalsToTame > Fix64.Zero; i++)
        {
            WildHerdState herd = _wildHerds[i];
            if (herd.CurrentAnimals <= Fix64.Zero || herd.TamingYear != year ||
                FiefWildHarvestable(herd, settlement.Civilization) <= Fix64.Zero ||
                !IsWithinRange(settlement.SiteTile, herd.CurrentTile)) continue;
            bool small = herd.Species == HerdSpecies.WildGoatSheep && HasProject(settlement.Civilization, "HUS-03");
            bool cattle = (herd.Species is HerdSpecies.Aurochs or HerdSpecies.Bison) && HasProject(settlement.Civilization, "HUS-04");
            bool pig = herd.Species == HerdSpecies.WildBoar && HasProject(settlement.Civilization, "HUS-04");
            if ((!small && !cattle && !pig) || herd.TamedThisYear >= herd.TamingLimitThisYear) continue;
            Fix64 room = small ? smallRoom : largeRoom;
            Fix64 tame = Fix64.Min(animalsToTame,
                Fix64.Min(room, Fix64.Min(FiefWildHarvestable(herd, settlement.Civilization), herd.TamingLimitThisYear - herd.TamedThisYear)));
            if (tame <= Fix64.Zero) continue;
            herd.CurrentAnimals -= tame;
            herd.TamedThisYear += tame;
            animalsToTame -= tame;
            if (small)
            {
                settlement.DomesticSmallStock += tame;
                smallRoom -= tame;
            }
            else if (cattle)
            {
                settlement.DomesticCattle += tame;
                largeRoom -= tame;
            }
            else
            {
                settlement.DomesticPigs += tame;
                largeRoom -= tame;
            }
        }
        if (settlement.Civic is not null)
            TameHorses(settlement, animalsToTame * Fix64.Half / (HasProject(settlement.Civilization, "HUS-01") ? Fix64.Parse("1.5") : Fix64.One), year);
        RebuildWildHerdFoodStock();
    }

    private static void AccumulateJob(EconomyJob job, Fix64 amount, ref Fix64 forage, ref Fix64 hunt,
        ref Fix64 fish, ref Fix64 farm, ref Fix64 preserve)
    {
        switch (job)
        {
            case EconomyJob.Forage: forage += amount; break;
            case EconomyJob.Hunt: hunt += amount; break;
            case EconomyJob.Fish: fish += amount; break;
            case EconomyJob.Farm: farm += amount; break;
            case EconomyJob.Preserve: preserve += amount; break;
        }
    }

    private static SkillFamily? SkillForJob(EconomyJob job) => job switch
    {
        EconomyJob.Forage => SkillFamily.Forage,
        EconomyJob.Hunt => SkillFamily.Hunt,
        EconomyJob.Fish => SkillFamily.Fish,
        EconomyJob.Farm => SkillFamily.Farm,
        _ => null,
    };

    private Fix64 SkillWeightedWork(Fix64[,] actionWork, SkillFamily family)
    {
        Fix64 work = Fix64.Zero;
        int column = (int)family;
        foreach (int i in _actionWorkTouchedRows)
        {
            Fix64 assignedWork = actionWork[i, column];
            if (assignedWork == Fix64.Zero) continue;
            work += assignedWork * SkillMultiplier(_figures[i], family);
        }
        return work;
    }

    private void ScaleSkillWork(Fix64[,] actionWork, SkillFamily family, Fix64 assignedWork, Fix64 appliedWork)
    {
        if (assignedWork <= Fix64.Zero || appliedWork >= assignedWork) return;
        Fix64 scale = appliedWork / assignedWork;
        int column = (int)family;
        foreach (int i in _actionWorkTouchedRows) actionWork[i, column] *= scale;
    }

    private void PracticeSkill(Fix64[,] actionWork, SkillFamily family)
    {
        int column = (int)family;
        foreach (int i in _actionWorkTouchedRows)
        {
            Fix64 work = actionWork[i, column];
            if (work <= Fix64.Zero) continue;
            FigureState figure = _figures[i];
            int level = figure.SkillLevels[column];
            if (level >= MaxSkillLevel) continue;
            Fix64 progress = figure.SkillPractice[column] + SkillSpreadWork(figure, work);
            while (level < MaxSkillLevel)
            {
                Fix64 threshold = level < 6 ? SkillWorkPerLevel : VeteranSkillWorkPerLevel;
                if (progress < threshold) break;
                progress -= threshold;
                level++;
            }
            figure.SkillLevels[column] = (byte)level;
            figure.SkillPractice[column] = level == MaxSkillLevel ? Fix64.Zero : progress;
        }
    }

    private static Fix64 SkillMultiplier(FigureState figure, SkillFamily family) =>
        Fix64.Parse("0.8") + Fix64.Parse("0.08") * Fix64.FromInt(figure.SkillLevels[(int)family]);

    private Fix64 Harvest(SettlementState settlement, EconomyJob job, Fix64 work, Fix64 rate, Good output,
        Fix64[] stock, int resourceKind, Fix64 maximum = default)
    {
        if (work <= Fix64.Zero || rate <= Fix64.Zero) return Fix64.Zero;
        Fix64 remaining = work * rate;
        if (maximum > Fix64.Zero) remaining = Fix64.Min(remaining, maximum);
        Fix64 harvested = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            if (remaining <= Fix64.Zero) break;
            Fix64 available = stock[tile];
            if (resourceKind == 1) available *= ReachableForageShare(settlement.Civilization);
            if (resourceKind == 2 && available > Fix64.Zero)
            {
                Fix64 limit = _world.Tile(tile).HerdFoodGrowthPerYear * HuntShare(settlement.Civilization) / 4;
                available = Fix64.Min(available, limit);
            }
            Fix64 take = Fix64.Min(remaining, available);
            if (output == Good.Wood) RecordB13StandingWoodRemoval(tile, take, "chop", stock[tile]);
            stock[tile] -= take;
            settlement.Stores[(int)output] += take;
            if (output == Good.Wood) RecordLocalWoodInflow(settlement, take, chop: true);
            remaining -= take;
            harvested += take;
        }
        _ = job;
        return harvested;
    }

    private static void AddAggregateHuntByproducts(SettlementState settlement, Fix64 meatYield, bool fiefChain)
    {
        Fix64 hideYield = fiefChain ? Fix64.FromRatio(3, 2) : Fix64.One;
        settlement.Stores[(int)Good.Hide] += meatYield * Fix64.Parse("0.075") * hideYield;
        settlement.Stores[(int)Good.Bone] += meatYield * Fix64.Parse("0.03");
    }

    private Fix64 HuntIndividualHerds(SettlementState settlement, Fix64 work, Fix64 rate, int season, bool cooperativeDrive,
        bool enforceSustainableLimit = true, int huntersAssigned = 0)
    {
        if (work <= Fix64.Zero || rate <= Fix64.Zero) return Fix64.Zero;
        Fix64 remainingWork = work;
        Fix64 remainingSustainableHarvest = enforceSustainableLimit ? SustainableHuntLimit(settlement) : Fix64.MaxValue;
        Fix64 meat = Fix64.Zero;
        for (int i = 0; i < _wildHerds.Length && remainingWork > Fix64.Zero; i++)
        {
            WildHerdState herd = _wildHerds[i];
            if (herd.CurrentAnimals <= Fix64.Zero || !IsWithinRange(settlement.SiteTile, herd.CurrentTile)) continue;
            int reserveOwner = FiefGameReserveOwner(herd.CurrentTile);
            if (reserveOwner >= 0 && (reserveOwner != settlement.Civilization || !FiefReserveHuntReady(herd, settlement.Civilization, huntersAssigned))) continue;
            bool largeGame = IsLargeGame(herd.Species);
            bool drive = cooperativeDrive && largeGame;
            Fix64 herdRate = cooperativeDrive && !largeGame ? rate * Fix64.Parse("0.6875") : rate;
            Fix64 perAnimal = MeatPerAnimal(herd.Species);
            Fix64 take = Fix64.Min(remainingWork * herdRate, FiefWildHarvestable(herd, settlement.Civilization) * perAnimal);
            if (enforceSustainableLimit)
            {
                take = Fix64.Min(take, remainingSustainableHarvest);
                take = Fix64.Min(take, SustainableHuntLimit(herd, settlement.Civilization));
            }
            Fix64 kills = take / perAnimal;
            herd.CurrentAnimals -= kills;
            if (herd.CurrentAnimals == Fix64.Zero) herd.LastHuntCrashCivilization = settlement.Civilization;
            Fix64 fearGain = kills * Fix64.Parse("0.1") * (drive ? Fix64.FromInt(3) : Fix64.One);
            herd.Fear = Fix64.Min(Fix64.FromInt(4), herd.Fear + fearGain);
            DisplaceHerdIfAfraid(herd, drive, season, settlement);
            settlement.Stores[(int)Good.Meat] += take;
            // Large bovids yield three hides, other game 1.5; Fief improves usable hide recovery by 50%.
            if (herd.Species != HerdSpecies.SmallGame)
            {
                Fix64 hideYield = HidePerAnimal(herd.Species);
                if (FiefChain) hideYield *= Fix64.FromRatio(3, 2);
                settlement.Stores[(int)Good.Hide] += kills * hideYield;
            }
            settlement.Stores[(int)Good.Bone] += kills * Fix64.Parse("0.3");
            remainingWork -= take / herdRate;
            if (enforceSustainableLimit) remainingSustainableHarvest -= take;
            meat += take;
        }
        if (remainingWork > Fix64.Zero && CanBowHuntSmallGame(settlement, PlannedHuntPartySize(settlement)))
        {
            Fix64 available = Fix64.Zero;
            foreach (int tile in RangeTiles(settlement.SiteTile))
            {
                if (!IsLandBiome(_world.Tile(tile).BiomeId)) continue;
                int reserveOwner = FiefGameReserveOwner(tile);
                if (reserveOwner >= 0 && (reserveOwner != settlement.Civilization || huntersAssigned < 2)) continue;
                available += Fix64.One;
            }
            Fix64 smallGameRate = rate;
            Fix64 take = Fix64.Min(remainingWork * smallGameRate, available);
            settlement.Stores[(int)Good.Meat] += take;
            settlement.Stores[(int)Good.Bone] += take * Fix64.Parse("0.3");
            meat += take;
        }
        RebuildWildHerdFoodStock();
        return meat;
    }

    private bool CanBowHuntSmallGame(SettlementState settlement, int huntPartySize)
        => BestActionRung(settlement, "hunt", huntPartySize) == 5;

    private static bool IsLargeGame(HerdSpecies species)
        => species is HerdSpecies.Aurochs or HerdSpecies.Bison or HerdSpecies.Horse or HerdSpecies.Reindeer;

    private Fix64 HarvestFish(SettlementState settlement, Fix64 productiveWork, Fix64 physicalWork, Fix64 rate, int season)
    {
        if (productiveWork <= Fix64.Zero || rate <= Fix64.Zero) return Fix64.Zero;
        Fix64 remainingWork = productiveWork;
        Fix64 harvested = Fix64.Zero;
        int passes = season == 2 ? 2 : 1;
        for (int pass = 0; pass < passes && remainingWork > Fix64.Zero; pass++)
        {
            bool salmonTile = season == 2 && pass == 0;
            foreach (int tile in RangeTiles(settlement.SiteTile))
            {
                WorldEconomyTile input = _world.Tile(tile);
                if (!CanFishTile(settlement, tile) ||
                    season == 2 && input.SalmonRun != salmonTile) continue;
                // Salmon season triples tile stock growth, not labor rate. Boats add
                // their separate 50% rate only on deeper water.
                Fix64 tileRate = FishTileRate(settlement, tile, rate);
                Fix64 take = Fix64.Min(remainingWork * tileRate, _fishStock[tile]);
                if (take <= Fix64.Zero) continue;
                _fishStock[tile] -= take;
                settlement.Stores[(int)Good.Fish] += take;
                harvested += take;
                remainingWork -= take / tileRate;
                if (remainingWork <= Fix64.Zero) break;
            }
        }
        WearActionTool(settlement, "fish", physicalWork, Fix64.One);
        return harvested;
    }

    private void ReclassifyForage(SettlementState settlement, Fix64 harvested, int seasonOfYear)
    {
        if (harvested <= Fix64.Zero) return;
        if (seasonOfYear == 3 && HasProject(settlement.Civilization, "FOR-02"))
        {
            Fix64 roots = harvested * Fix64.Parse("0.3");
            settlement.Stores[(int)Good.Plant] -= roots;
            settlement.Stores[(int)Good.Roots] += roots;
        }
        if (seasonOfYear == 2 && HasProject(settlement.Civilization, "FOR-03"))
        {
            Fix64 nuts = harvested * Fix64.Parse("0.4");
            settlement.Stores[(int)Good.Plant] -= nuts;
            settlement.Stores[(int)Good.Nuts] += nuts;
        }
        if (seasonOfYear == 2 && HasProject(settlement.Civilization, "FOR-04"))
        {
            Fix64 wildGrain = harvested * Fix64.Parse("0.2");
            settlement.Stores[(int)Good.Plant] -= wildGrain;
            settlement.Stores[(int)Good.WildGrain] += wildGrain;
        }
    }

    private void HarvestFields(SettlementState settlement, int year)
    {
        if (settlement.UnderInvestment) return;
        if (settlement.FieldTiles.Count == 0 || !HasProject(settlement.Civilization, "AGR-01"))
        {
            if (FiefChain) settlement.Stores[(int)Good.Grain] += FiefWildernessFarmYield(settlement);
            return;
        }
        Fix64 required = settlement.Civic is not null ? FieldLaborNeed(settlement) : Fix64.FromInt(settlement.FieldTiles.Count);
        Fix64 factor = required <= Fix64.Zero ? Fix64.One : Fix64.Min(Fix64.One, settlement.FarmWorkThisYear / required);
        Fix64 yield = Fix64.Zero;
        Fix64 claimedYield = Fix64.Zero;
        Fix64 soilLossMod = settlement.Civic is not null ? SoilLossModifier(settlement) : Modifier(settlement.Civilization, "soil_fertility_loss");
        for (int fieldIndex = 0; fieldIndex < settlement.FieldTiles.Count; fieldIndex++)
        {
            int tile = settlement.FieldTiles[fieldIndex];
            bool claimedTile = FiefE5Policy(settlement) && TileOwnership?.OwnerOf(tile) == settlement.Civilization;
            if (!FiefFieldCropped(settlement, fieldIndex, year))
            {
                WorldEconomyTile fallow = _world.Tile(tile);
                _soil[tile] = Fix64.Min(fallow.SoilFertility, _soil[tile] + Fix64.Parse("0.10"));
                continue;
            }
            // A terraced hillside plot (Iron chapter): built-up soil, a fixed yield, never flooded.
            if (IronChain && IsIronTerrace(settlement, tile))
            {
                Fix64 terraceYield = TerraceYield * FiefFieldYield(settlement) * PollutionYieldFactor(tile) * ModernNuclearYieldFactor(tile);
                yield += terraceYield;
                if (claimedTile) claimedYield += terraceYield;
                continue;
            }
            WorldEconomyTile input = _world.Tile(tile);
            Fix64 soilRatio = input.SoilFertility <= Fix64.Zero
                ? Fix64.Parse("0.3")
                : Fix64.Clamp(_soil[tile] / input.SoilFertility, Fix64.Parse("0.3"), Fix64.One);
            Fix64 irrigation = Fix64.One;
            if (settlement.Civic is not null)
            {
                irrigation = IrrigationFactor(settlement, tile, out bool fullSoil);
                if (fullSoil) soilRatio = Fix64.One;
            }
            if (IsFieldFlooded(tile, year))
            {
                _soil[tile] = Fix64.Min(input.SoilFertility, _soil[tile] + Fix64.Parse("0.10"));
                // AGR-06's canals and NUM-06's calendar halve what a flood takes (E2: the whole harvest).
                if (settlement.Civic is not null)
                {
                    Fix64 floodedYield = FieldBaseYield(settlement.Civilization, input) * soilRatio * irrigation *
                        (Fix64.One - FloodLoss(settlement)) * FiefFieldYield(settlement) * PollutionYieldFactor(tile) * ModernNuclearYieldFactor(tile);
                    yield += floodedYield;
                    if (claimedTile) claimedYield += floodedYield;
                }
            }
            else
            {
                Fix64 fieldYield = FieldBaseYield(settlement.Civilization, input) * soilRatio;
                if (irrigation != Fix64.One) fieldYield *= irrigation;
                fieldYield *= FiefFieldYield(settlement);
                if (IndustryChain) fieldYield *= PollutionYieldFactor(tile);
                fieldYield *= ModernNuclearYieldFactor(tile);
                if (_tendedStandYieldBonus[tile] && factor > Fix64.Zero)
                {
                    fieldYield *= Fix64.Parse("1.25");
                    _tendedStandYieldBonus[tile] = false;
                }
                yield += fieldYield;
                if (claimedTile) claimedYield += fieldYield;
                _soil[tile] = factor > Fix64.Zero
                    ? Fix64.Max(Fix64.Zero, _soil[tile] - factor * Fix64.Parse("0.06") * soilLossMod)
                    : Fix64.Min(input.SoilFertility, _soil[tile] + Fix64.Parse("0.10"));
            }
        }
        if (IndustryChain) SpendFertilizer(settlement); // AGR-18: what was spread this year leaves the store
        Fix64 realizedYieldFactor = factor * Modifier(settlement.Civilization, "field_yield");
        yield *= realizedYieldFactor;
        claimedYield *= realizedYieldFactor;
        if (HasProject(settlement.Civilization, "AGR-02"))
        {
            yield *= Fix64.FromInt(2); // preserve the pre-Fief operation order for Bronze and Iron determinism
            claimedYield *= Fix64.FromInt(2);
        }
        // Monastery assignments are separate derived wilderness plots; they never enter FieldTiles or claim upkeep.
        yield += FiefWildernessFarmYield(settlement);
        settlement.Stores[(int)Good.Grain] += yield;
        FiefClaimUpkeep(settlement, claimedYield);
        if (HasProject(settlement.Civilization, "BLD-05"))
            settlement.Stores[(int)Good.Straw] += yield;
        settlement.FarmWorkThisYear = Fix64.Zero;
        bool afterKey8 = ModernChain && Done(settlement.Civilization, "KEY-8");
        bool govFoodSharing = afterKey8 && HasProject(settlement.Civilization, "GOV-04");
        bool modernSupermarkets = afterKey8 && Done(settlement.Civilization, "FOD-13") && Done(settlement.Civilization, "TRN-13");
        if (modernSupermarkets)
            RedistributeFood(settlement.Civilization); // Move the fresh annual harvest before local store-cap trimming can discard its surplus.
        else if (govFoodSharing)
            RedistributeModernGov04Food(settlement);
    }

    /// <summary>The E0–E2 craft step; returns the craft work it left unused, which the Bronze craft step may take.</summary>
    private Fix64 CraftTools(SettlementState settlement, Fix64 work)
        => CraftTools(settlement, work, Fix64.Zero, out _);

    private Fix64 CraftTools(SettlementState settlement, Fix64 work, Fix64 assemblyReserve, out Fix64 protectedAssembly)
    {
        protectedAssembly = Fix64.Zero;
        if (work <= Fix64.Zero) return Fix64.Zero;
        Fix64 remaining = work;
        int civ = settlement.Civilization;
        // Working tools keep the settlement's other production productive, so maintain them before optional equipment and stockpiles.
        if (HasProject(civ, "STN-08"))
            MakeGoods(settlement, ref remaining, Good.Tool7, Fix64.Parse("0.3"), Good.Stone, Fix64.Parse("0.4"), targetStock: Fix64.FromInt(2));
        if (HasProject(civ, "STN-06"))
            MakeGoods(settlement, ref remaining, Good.Tool6, Fix64.Parse("0.09"), Good.Flint, Fix64.Parse("0.2"), Good.Wood, Fix64.Parse("0.1"), Fix64.FromInt(2));
        if (HasProject(civ, "STN-05"))
            MakeGoods(settlement, ref remaining, Good.Tool5, Fix64.Parse("0.07"), Good.Flint, Fix64.Parse("0.25"), targetStock: Fix64.FromInt(2));
        if (HasProject(civ, "STN-04"))
            MakeGoods(settlement, ref remaining, Good.Tool4, Fix64.Parse("0.12"), Good.Stone, Fix64.Parse("0.3"), Good.Wood, Fix64.Parse("0.1"), Fix64.FromInt(2));
        if (HasProject(civ, "STN-03"))
            MakeGoods(settlement, ref remaining, Good.Tool3, Fix64.Parse("0.08"), Good.Stone, Fix64.Parse("0.28"), targetStock: Fix64.FromInt(2));
        if (HasProject(civ, "STN-02"))
            MakeGoods(settlement, ref remaining, Good.Tool2, Fix64.Parse("0.08"), Good.Stone, Fix64.Parse("0.4"), targetStock: Fix64.FromInt(2));
        if (HasProject(civ, "STN-01"))
            MakeGoods(settlement, ref remaining, Good.Tool1, Fix64.Parse("0.05"), Good.Stone, Fix64.Parse("0.3"), targetStock: Fix64.FromInt(2));

        // Levy arms are military equipment, so make their season-limited bow allocation before the forge reserve can
        // consume all remaining craft work. This keeps WAR-03's three-per-season pace in Iron and Fief alike.
        if (HasProject(civ, "HNT-06") && HasProject(civ, "WAR-03"))
            MakeLevyBows(settlement, ref remaining);
        else if (HasProject(civ, "HNT-06"))
            MakeGoods(settlement, ref remaining, Good.Bow, Fix64.FromInt(10), Good.Wood,
                Fix64.Parse("0.3"), Good.Flint, Fix64.Parse("0.1"), Fix64.One);

        // Hold a bounded share of post-food material work for finishing military recipes. Core tool replacement above keeps first claim;
        // the protected share then survives optional craft stockpiles and is returned to the metal recipe pass.
        // Military weapons and vehicles outrank optional stockpiles once core tool repair is done.
        // The plan already bounds assemblyReserve to the labor needed by currently feasible recipes.
        protectedAssembly = Fix64.Min(remaining, assemblyReserve);
        remaining -= protectedAssembly;

        if (HasProject(civ, "FOR-07"))
            MakeGoods(settlement, ref remaining, Good.Sapling, Fix64.Parse("0.1"), Good.Wood,
                Fix64.Parse("0.1"), targetStock: Fix64.One);
        if (HasProject(civ, "WOD-01"))
        {
            MakeGoods(settlement, ref remaining, Good.Stick, Fix64.Parse("0.03"), Good.Wood, Fix64.Parse("0.1"), targetStock: Fix64.FromInt(2));
            MakeGoods(settlement, ref remaining, Good.Club, Fix64.Parse("0.04"), Good.Wood, Fix64.Parse("0.2"), targetStock: Fix64.FromInt(3));
        }
        if (HasProject(civ, "HNT-02"))
            MakeGoods(settlement, ref remaining, Good.Spear, Fix64.Parse("0.08"), Good.Wood, Fix64.Parse("0.2"), Good.Stone, Fix64.Parse("0.1"), Fix64.FromInt(3));
        if (HasProject(civ, "HNT-05"))
            MakeGoods(settlement, ref remaining, Good.SpearThrower, Fix64.FromInt(8), Good.Wood,
                Fix64.Parse("0.5"), Good.Cord, Fix64.Parse("0.1"), Fix64.One);
        if (HasProject(civ, "STN-07"))
            MakeGoods(settlement, ref remaining, Good.Harpoon, Fix64.Parse("0.1"), Good.Bone, Fix64.Parse("0.3"), targetStock: Fix64.One);
        if (HasProject(civ, "HNT-08"))
            MakeGoods(settlement, ref remaining, Good.FishingKit, Fix64.FromInt(8), Good.Bone,
                Fix64.Parse("0.1"), Good.Cord, Fix64.Parse("0.1"), Fix64.One);
        if (HasProject(civ, "FOR-04"))
            MakeGoods(settlement, ref remaining, Good.Sickle, Fix64.Parse("0.08"), Good.Stone, Fix64.Parse("0.2"), Good.Wood, Fix64.Parse("0.05"), targetStock: Fix64.One);
        if (HasProject(civ, "FIB-01"))
        {
            Fix64 cordBatches = Fix64.Min(remaining / Fix64.Parse("0.1"),
                Fix64.Min(settlement.Stores[(int)Good.Fiber] / Fix64.Half,
                    Fix64.Max(Fix64.Zero, Fix64.FromInt(20) - settlement.Stores[(int)Good.Cord]) / Fix64.FromInt(10)));
            settlement.Stores[(int)Good.Fiber] -= cordBatches * Fix64.Half;
            settlement.Stores[(int)Good.Cord] += cordBatches * Fix64.FromInt(10);
            remaining -= cordBatches * Fix64.Parse("0.1");
        }
        if (HasProject(civ, "FIB-05"))
        {
            MakeGoods(settlement, ref remaining, Good.Basket, Fix64.Parse("0.15"), Good.Fiber, Fix64.Half, targetStock: Fix64.FromInt(2));
            MakeGoods(settlement, ref remaining, Good.Net, Fix64.FromInt(12), Good.Cord, Fix64.FromInt(20), targetStock: Fix64.One);
        }
        if (HasProject(civ, "FIB-02"))
            MakeGoods(settlement, ref remaining, Good.Wrap, Fix64.Parse("0.1"), Good.Hide, Fix64.FromInt(2), targetStock: Fix64.FromInt(2));
        if (HasProject(civ, "FIB-03"))
            MakeGoods(settlement, ref remaining, Good.Leather, Fix64.Parse("0.2"), Good.Hide, Fix64.One, targetStock: Fix64.FromInt(6));
        if (HasProject(civ, "FIB-04"))
            MakeGoods(settlement, ref remaining, Good.Tailored, Fix64.Parse("0.3"), Good.Leather, Fix64.FromInt(3), Good.Bone, Fix64.Parse("0.3"), Fix64.One);

        if (HasProject(civ, "BLD-05") && remaining > Fix64.Zero)
        {
            // One recipe batch makes ten bricks from one clay and one straw; bricks dry for a season.
            Fix64 stockRoom = Fix64.Max(Fix64.Zero,
                (settlement.Civic is null ? Fix64.FromInt(200) : MudbrickTarget(settlement)) - settlement.Stores[(int)Good.Mudbrick] - settlement.DryingMudbrick);
            Fix64 batches = Fix64.Min(remaining / Fix64.Parse("0.3"),
                Fix64.Min(settlement.Stores[(int)Good.Clay],
                    Fix64.Min(settlement.Stores[(int)Good.Straw], stockRoom / Fix64.FromInt(10))));
            if (batches > Fix64.Zero)
            {
                settlement.Stores[(int)Good.Clay] -= batches;
                settlement.Stores[(int)Good.Straw] -= batches;
                settlement.DryingMudbrick += batches * Fix64.FromInt(10);
                remaining -= batches * Fix64.Parse("0.3");
            }
        }
        return Fix64.Max(Fix64.Zero, remaining) + protectedAssembly;
    }

    private static void AdvanceMudbrickDrying(SettlementState settlement)
    {
        if (settlement.DryingMudbrick <= Fix64.Zero) return;
        settlement.Stores[(int)Good.Mudbrick] += settlement.DryingMudbrick;
        settlement.DryingMudbrick = Fix64.Zero;
    }

    private void AdvanceOrchards(SettlementState settlement, int season)
    {
        for (int i = 0; i < settlement.OrchardPlots.Count; i++)
        {
            OrchardPlot orchard = settlement.OrchardPlots[i];
            if (orchard.AgeSeasons < 224) orchard.AgeSeasons++;
            if (season % 4 == 2 && orchard.AgeSeasons is >= 24 and < 224)
                settlement.Stores[(int)Good.Fruit] += Fix64.FromInt(3) * GraftedOrchardFactor(settlement, i);
            if (season % 4 == 2 && orchard.AgeSeasons is >= 24 and < 224) HarvestGrafted(settlement, orchard, i);
        }
    }

    private void MakeGoods(SettlementState settlement, ref Fix64 work, Good output, Fix64 workPerUnit,
        Good inputA, Fix64 amountA, Good inputB = Good.Count, Fix64 amountB = default, Fix64 targetStock = default)
    {
        if (workPerUnit <= Fix64.Zero || amountA <= Fix64.Zero || work <= Fix64.Zero) return;
        Fix64 durability = ToolDurability(settlement, output);
        if (durability > Fix64.Zero && settlement.Stores[(int)output] > Fix64.Zero &&
            ToolQuality(settlement, output) <= Fix64.Parse("0.7")) targetStock += Fix64.One;
        Fix64 batch = Fix64.Min(work / workPerUnit,
            Fix64.Max(Fix64.Zero, targetStock - settlement.Stores[(int)output]));
        batch = Fix64.Min(batch, settlement.Stores[(int)inputA] / amountA);
        if (inputB != Good.Count && amountB > Fix64.Zero)
            batch = Fix64.Min(batch, settlement.Stores[(int)inputB] / amountB);
        if (batch <= Fix64.Zero) return;
        settlement.Stores[(int)inputA] -= batch * amountA;
        if (inputA == Good.Wood) RecordLocalWoodUse(settlement, batch * amountA, "goods");
        if (inputB != Good.Count && amountB > Fix64.Zero) settlement.Stores[(int)inputB] -= batch * amountB;
        if (inputB == Good.Wood) RecordLocalWoodUse(settlement, batch * amountB, "goods");
        settlement.Stores[(int)output] += batch;
        if (durability > Fix64.Zero) settlement.ToolRemainingWork[(int)output] += batch * durability;
        work -= batch * workPerUnit;
    }

    /// <summary>Whether gathering can satisfy a live construction input or a missing tool's immediate raw-material input.</summary>
    private bool HasGatherableMaterialDemand(SettlementState settlement)
    {
        int civ = settlement.Civilization;
        BasicCtx ctx = MakeBasicCtx(settlement, checked((int)_seasonsCompleted));
        for (int rule = 0; rule < (int)BasicRule.Count; rule++)
        {
            Structure kind = BasicRuleKind(rule);
            if (!BasicGate(settlement, kind).Open || !BasicRuleWanted(settlement, rule, ref ctx)) continue;
            int count = BasicNeeds(settlement, kind, checked((int)_seasonsCompleted), out BuildNeed first, out BuildNeed second);
            if (GatherableBasicNeed(settlement, first)) return true;
            if (count > 1 && GatherableBasicNeed(settlement, second)) return true;
        }

        if (HasProject(civ, "STN-08") && settlement.Stores[(int)Good.Tool7] < Fix64.FromInt(2) &&
            settlement.Stores[(int)Good.Stone] < Fix64.Parse("0.4") && HasResourceInRange(settlement, _stoneStock)) return true;
        if (HasProject(civ, "STN-06") && HasProject(civ, "MIN-01") && settlement.Stores[(int)Good.Tool6] < Fix64.FromInt(2) &&
            settlement.Stores[(int)Good.Flint] < Fix64.Parse("0.2") && HasResourceInRange(settlement, _flintStock)) return true;
        if (HasProject(civ, "STN-05") && HasProject(civ, "MIN-01") && settlement.Stores[(int)Good.Tool5] < Fix64.FromInt(2) &&
            settlement.Stores[(int)Good.Flint] < Fix64.Parse("0.25") && HasResourceInRange(settlement, _flintStock)) return true;
        if (HasProject(civ, "STN-04") && settlement.Stores[(int)Good.Tool4] < Fix64.FromInt(2) &&
            settlement.Stores[(int)Good.Stone] < Fix64.Parse("0.3") && HasResourceInRange(settlement, _stoneStock)) return true;
        if (HasProject(civ, "STN-03") && settlement.Stores[(int)Good.Tool3] < Fix64.FromInt(2) &&
            settlement.Stores[(int)Good.Stone] < Fix64.Parse("0.28") && HasResourceInRange(settlement, _stoneStock)) return true;
        if (HasProject(civ, "STN-02") && settlement.Stores[(int)Good.Tool2] < Fix64.FromInt(2) &&
            settlement.Stores[(int)Good.Stone] < Fix64.Parse("0.4") && HasResourceInRange(settlement, _stoneStock)) return true;
        return HasProject(civ, "STN-01") && settlement.Stores[(int)Good.Tool1] < Fix64.FromInt(2) &&
            settlement.Stores[(int)Good.Stone] < Fix64.Parse("0.3") && HasResourceInRange(settlement, _stoneStock);
    }

    private Fix64 ModernSilicaStoneNeed(SettlementState settlement, MetalPlan? plan)
    {
        if (!ModernChain || plan is null || !Done(settlement.Civilization, "CER-14") ||
            !ModernTransistorInputsWanted(settlement)) return Fix64.Zero;
        return Fix64.Max(Fix64.Zero, plan.Want[(int)Good.Stone] - settlement.Stores[(int)Good.Stone]);
    }

    private bool GatherableBasicNeed(SettlementState settlement, BuildNeed need)
    {
        if (!need.Short || need.Slot < 0) return false;
        return (need.Slot == (int)Good.Stone && HasResourceInRange(settlement, _stoneStock)) ||
            (need.Slot == (int)Good.Clay && (HasProject(settlement.Civilization, "CER-01") || HasProject(settlement.Civilization, "BLD-05")) &&
             HasResourceInRange(settlement, _clayStock));
    }

    /// <summary>Whether the craft step has enough input to replace a missing basic tool in the near term.</summary>
    private bool HasCraftableToolDemand(SettlementState settlement)
    {
        int civ = settlement.Civilization;
        Fix64 wood = settlement.Stores[(int)Good.Wood], stone = settlement.Stores[(int)Good.Stone], flint = settlement.Stores[(int)Good.Flint];
        if (HasProject(civ, "STN-08") && settlement.Stores[(int)Good.Tool7] < Fix64.FromInt(2) && stone >= Fix64.Parse("0.4")) return true;
        if (HasProject(civ, "STN-06") && settlement.Stores[(int)Good.Tool6] < Fix64.FromInt(2) && flint >= Fix64.Parse("0.2") && wood >= Fix64.Parse("0.1")) return true;
        if (HasProject(civ, "STN-05") && settlement.Stores[(int)Good.Tool5] < Fix64.FromInt(2) && flint >= Fix64.Parse("0.25")) return true;
        if (HasProject(civ, "STN-04") && settlement.Stores[(int)Good.Tool4] < Fix64.FromInt(2) && stone >= Fix64.Parse("0.3") && wood >= Fix64.Parse("0.1")) return true;
        if (HasProject(civ, "STN-03") && settlement.Stores[(int)Good.Tool3] < Fix64.FromInt(2) && stone >= Fix64.Parse("0.28")) return true;
        if (HasProject(civ, "STN-02") && settlement.Stores[(int)Good.Tool2] < Fix64.FromInt(2) && stone >= Fix64.Parse("0.4")) return true;
        return HasProject(civ, "STN-01") && settlement.Stores[(int)Good.Tool1] < Fix64.FromInt(2) && stone >= Fix64.Parse("0.3");
    }

    private Fix64 GatherMaterials(SettlementState settlement, Fix64 work, Fix64 productiveWork,
        Fix64 modernStoneNeed, bool otherGatherDemand)
    {
        int civ = settlement.Civilization;
        Fix64 remaining = work;
        Fix64 remainingProductive = productiveWork;
        Fix64 startingRemaining = remaining;
        Fix64 stoneAtGatherStart = settlement.Stores[(int)Good.Stone];
        if (HasProject(civ, "MIN-01"))
        {
            Fix64 flintNeed = Fix64.Max(Fix64.Zero, Fix64.FromInt(6) - settlement.Stores[(int)Good.Flint]);
            Fix64 ochreNeed = Fix64.Max(Fix64.Zero, Fix64.FromInt(6) - Stock(settlement, MetalSlot(MetalGood.Ochre)));
            Fix64 flintAvailable = ResourceInRange(settlement, _flintStock, flintNeed);
            Fix64 ochreAvailable = ResourceInRange(settlement, _ochreStock, ochreNeed);
            bool flintInRange = flintAvailable > Fix64.Zero;
            bool ochreInRange = ochreAvailable > Fix64.Zero;
            Fix64 neededWork = Fix64.Max(flintAvailable, ochreAvailable * Fix64.FromInt(2));
            Fix64 surfaceWork = Fix64.Min(remaining * Fix64.Parse("0.4"), neededWork);
            if (surfaceWork > Fix64.Zero && (flintInRange || ochreInRange))
            {
                Fix64 productive = remaining <= Fix64.Zero ? Fix64.Zero : remainingProductive * surfaceWork / remaining;
                Fix64 rate = GatherRate(settlement,
                    ActionRate("collect_flint_ochre", Fix64.Parse("1.5"), settlement, "collect_flint_ochre"), surfaceWork);
                if (flintInRange)
                    Harvest(settlement, EconomyJob.Gather, productive, rate, Good.Flint, _flintStock, 7, flintNeed);
                if (ochreInRange)
                    HarvestSurfaceOchre(settlement, productive, rate * Fix64.Half, ochreNeed);
                WearGatherTool(settlement, surfaceWork);
                remaining -= surfaceWork;
                remainingProductive -= productive;
            }
        }
        if (HasProject(civ, "CER-01") || HasProject(civ, "BLD-05"))
        {
            Fix64 clayNeed = Fix64.Max(Fix64.Zero, Fix64.FromInt(10) - settlement.Stores[(int)Good.Clay]);
            Fix64 clayAvailable = ResourceInRange(settlement, _clayStock, clayNeed);
            Fix64 clayWork = Fix64.Min(remaining * Fix64.Parse("0.4"), Fix64.Min(clayNeed, clayAvailable) / Fix64.FromInt(3));
            if (clayWork > Fix64.Zero)
            {
                Fix64 productive = remaining <= Fix64.Zero ? Fix64.Zero : remainingProductive * clayWork / remaining;
                Fix64 rate = GatherRate(settlement,
                    ActionRate("gather_clay", Fix64.Parse("4.5"), settlement, "gather_clay"), clayWork);
                Fix64 gathered = Harvest(settlement, EconomyJob.Gather, productive,
                    rate, Good.Clay, _clayStock, 6, clayNeed);
                WearGatherTool(settlement, clayWork);
                remaining -= clayWork;
                remainingProductive -= productive;
            }
            else if (settlement.Civic is not null && CivInBronze(civ))
            {
                // From KEY-3 clay is dug where there is no deposit, as for the metal structures (WP6 decision 4): 1 L a
                // work-season at a riverbank, lake or wetland, 0.5 from subsoil; up to 20 L, the bricks of a town's buildings.
                Fix64 rate = ClayRate(settlement, out _);
                Fix64 digWork = Fix64.Min(remaining * Fix64.Parse("0.4"), Fix64.Max(Fix64.Zero, Fix64.FromInt(20) - settlement.Stores[(int)Good.Clay]) / rate);
                if (digWork > Fix64.Zero)
                {
                    Fix64 productive = remaining <= Fix64.Zero ? Fix64.Zero : remainingProductive * digWork / remaining;
                    settlement.Stores[(int)Good.Clay] += productive * rate;
                    remaining -= digWork;
                    remainingProductive -= productive;
                }
            }
        }
        if (HasProject(civ, "FIB-01"))
        {
            Fix64 fiberNeed = Fix64.Max(Fix64.Zero, Fix64.FromInt(6) - settlement.Stores[(int)Good.Fiber]);
            Fix64 fiberAvailable = ResourceInRange(settlement, _forageStock, fiberNeed);
            Fix64 fiberWork = Fix64.Min(remaining * Fix64.Parse("0.4"), Fix64.Min(fiberNeed, fiberAvailable) / Fix64.Parse("0.5"));
            if (fiberWork > Fix64.Zero)
            {
                Fix64 productive = remaining <= Fix64.Zero ? Fix64.Zero : remainingProductive * fiberWork / remaining;
                Fix64 rate = GatherRate(settlement, Fix64.Parse("0.5"), fiberWork);
                Fix64 gathered = Harvest(settlement, EconomyJob.Gather, productive, rate, Good.Fiber, _forageStock, 1, fiberNeed);
                WearGatherTool(settlement, fiberWork);
                remaining -= fiberWork;
                remainingProductive -= productive;
            }
        }
        if (remaining > Fix64.Zero)
        {
            Fix64 stoneNeed = Fix64.Max(Fix64.Zero, Fix64.FromInt(20) - settlement.Stores[(int)Good.Stone]);
            if (!otherGatherDemand && modernStoneNeed > Fix64.Zero)
                stoneNeed = Fix64.Min(stoneNeed, modernStoneNeed);
            if (stoneNeed > Fix64.Zero && HasResourceInRange(settlement, _stoneStock))
            {
                Fix64 rate = GatherRate(settlement, Fix64.One, remaining);
                Fix64 availableStone = ResourceInRange(settlement, _stoneStock, stoneNeed);
                Fix64 stoneWork = Fix64.Min(remaining, availableStone / Fix64.Max(rate, Fix64.FromRatio(1, 100)));
                Fix64 productive = remaining <= Fix64.Zero ? Fix64.Zero : remainingProductive * stoneWork / remaining;
                Fix64 gathered = Harvest(settlement, EconomyJob.Gather, productive, rate, Good.Stone, _stoneStock, 5, stoneNeed);
                if (stoneWork > Fix64.Zero)
                {
                    WearGatherTool(settlement, stoneWork);
                    remaining -= stoneWork;
                }
            }
        }
        if (remaining > Fix64.Zero && modernStoneNeed > Fix64.Zero)
        {
            Fix64 gatheredLocally = Fix64.Max(Fix64.Zero, settlement.Stores[(int)Good.Stone] - stoneAtGatherStart);
            Fix64 quarryNeed = Fix64.Min(
                Fix64.Max(Fix64.Zero, Fix64.FromInt(20) - settlement.Stores[(int)Good.Stone]),
                Fix64.Max(Fix64.Zero, modernStoneNeed - gatheredLocally));
            if (quarryNeed > Fix64.Zero)
            {
                Fix64 availableStone = Fix64.Zero;
                foreach (int tile in ReachTiles(settlement.SiteTile, 8))
                {
                    if (IsRivalTile(civ, tile)) continue;
                    availableStone += _stoneStock[tile];
                    if (availableStone >= quarryNeed) { availableStone = quarryNeed; break; }
                }
                Fix64 rate = GatherRate(settlement, Fix64.One, remaining);
                Fix64 stoneWork = Fix64.Min(remaining, Fix64.Min(availableStone, quarryNeed) /
                    Fix64.Max(rate, Fix64.FromRatio(1, 100)));
                Fix64 productive = remaining <= Fix64.Zero ? Fix64.Zero : remainingProductive * stoneWork / remaining;
                Fix64 toGather = stoneWork * rate;
                foreach (int tile in ReachTiles(settlement.SiteTile, 8))
                {
                    if (toGather <= Fix64.Zero) break;
                    if (IsRivalTile(civ, tile)) continue;
                    Fix64 take = Fix64.Min(toGather, _stoneStock[tile]);
                    if (take <= Fix64.Zero) continue;
                    _stoneStock[tile] -= take;
                    settlement.Stores[(int)Good.Stone] += take;
                    toGather -= take;
                }
                if (stoneWork > Fix64.Zero)
                {
                    WearGatherTool(settlement, stoneWork);
                    remaining -= stoneWork;
                    remainingProductive -= productive;
                }
            }
        }
        return startingRemaining - remaining;
    }

    private Fix64 HarvestSurfaceOchre(SettlementState settlement, Fix64 work, Fix64 rate, Fix64 maximum)
    {
        if (work <= Fix64.Zero || rate <= Fix64.Zero || maximum <= Fix64.Zero) return Fix64.Zero;
        Fix64 remaining = Fix64.Min(work * rate, maximum);
        Fix64 harvested = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            if (remaining <= Fix64.Zero) break;
            Fix64 take = Fix64.Min(remaining, _ochreStock[tile]);
            if (take <= Fix64.Zero) continue;
            _ochreStock[tile] -= take;
            AddStock(settlement, MetalSlot(MetalGood.Ochre), take);
            remaining -= take;
            harvested += take;
        }
        return harvested;
    }

    private Fix64 ResourceInRange(SettlementState settlement, Fix64[] stock, Fix64 maximum)
    {
        if (maximum <= Fix64.Zero) return Fix64.Zero;
        Fix64 available = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            available += stock[tile];
            if (available >= maximum) return maximum;
        }
        return available;
    }

    private static void Preserve(SettlementState settlement, Fix64 work)
    {
        Fix64 capacity = work * Fix64.FromInt(80);
        Fix64 converted = Fix64.Min(capacity, settlement.Stores[(int)Good.Meat]);
        settlement.Stores[(int)Good.Meat] -= converted;
        settlement.Stores[(int)Good.DriedFood] += converted;
    }

    private void BuildIfReady(SettlementState settlement, int season)
    {
        // A settlement has one basic build target at a time, but accumulated work left over after a completion
        // can carry into the next wanted structure in the same season. The bound prevents a malformed zero-labor
        // rule or fixture state from looping forever.
        for (int completed = 0; completed < (int)Structure.Count && settlement.BuildProgress > Fix64.Zero; completed++)
        {
            Structure candidate = settlement.BuildTarget;
            if (candidate != Structure.Count && IsPhysicalDefense(candidate) && !CanBuild(settlement.Civilization, candidate))
            {
                // An AI-prepared defense stays queued until its public technology unlocks, holding the labor already done for it. That wait
                // can last many seasons, so it must not starve the foundation (food storage, shelter, hearth, first fields): when one of
                // those is paid for it is built first, from the same accumulated labor, and the AI queues the defense again afterwards.
                BasicCtx foundationCtx = MakeBasicCtx(settlement, season);
                Structure foundation = SelectFoundationCandidate(settlement, season, ref foundationCtx);
                // A field with no free plot is no use to it either; building one would only drop the queued defense.
                if (foundation == Structure.Count || (foundation == Structure.Field && !CanPlaceField(settlement))) return;
                settlement.BuildTarget = foundation;
                continue;
            }
            if (candidate == Structure.Count || !CanBuild(settlement.Civilization, candidate))
            {
                candidate = SelectBuildCandidate(settlement, season);
                settlement.BuildTarget = candidate;
            }
            if (candidate == Structure.Count) return;
            if (candidate == Structure.Orchard && !CanPlaceOrchard(settlement))
            {
                settlement.BuildTarget = Structure.Count;
                return;
            }
            if (candidate == Structure.Weir && !CanPlaceWeir(settlement))
            {
                settlement.BuildTarget = Structure.Count;
                return;
            }
            if (candidate == Structure.Field && !CanPlaceField(settlement))
            {
                settlement.BuildTarget = Structure.Count;
                return;
            }
            Fix64 labor = StructureBuildLabor(settlement, candidate);
            if (labor <= Fix64.Zero || settlement.BuildProgress < labor || !CanPayStructure(settlement, candidate, season)) return;
            Fix64 woodBeforePayment = settlement.Stores[(int)Good.Wood];
            PayStructure(settlement, candidate);
            RecordLocalWoodUse(settlement, woodBeforePayment - settlement.Stores[(int)Good.Wood], "structure");
            settlement.Structures[(int)candidate]++;
            if (ProactiveBronzeDefenseForDiagnostics && candidate == Structure.Palisade)
                B28DefenseBuildRows.Add($"season={_tick / SeasonTicks} civ={settlement.Civilization} settlement=s{settlement.Id} palisade-built");
            if (candidate == Structure.Palisade) _b28ProactiveDefenseSettlements.Remove(settlement.Id);
            settlement.BuildProgress -= labor;
            settlement.BuildTarget = Structure.Count;
            if (candidate == Structure.Field) PlaceField(settlement);
            else if (candidate == Structure.Orchard) PlaceOrchard(settlement);
            else if (candidate == Structure.Weir) RebuildWeirOwnership();
            else if (candidate == Structure.Totem) NudgeCohesion(settlement, TotemCohesion / 100);
            else if (candidate == Structure.Shrine) NudgeCohesionNear(settlement, ShrineReach, ShrineCohesion / 100);
        }
    }

    /// <summary>Wood-pole and pilgrimage constants (docs/MVP/29; provisional): a totem steadies its own camp, a shrine every own settlement within twenty tiles (BEL-05).</summary>
    private static readonly Fix64 TotemCohesion = Fix64.FromInt(2), ShrineCohesion = Fix64.FromInt(2);
    private const int ShrineReach = 20, ShrineSpacing = 6, MarkersPerSettlement = 2, PottersMinPop = 25;
    private static readonly Fix64 PotterySpoilage = Fix64.Parse("0.8");

    private void NudgeCohesion(SettlementState s, Fix64 change)
        => AdjustBothCohesions(s, change);

    // Before KEY-3 the stored factor is the Cohesion; from then on the target model takes over and the nudge washes out (the same rule as the E0-E2 research effects).
    private void NudgeCohesionNear(SettlementState shrine, int reach, Fix64 change)
    {
        foreach (SettlementState o in _settlements)
            if (o.Civilization == shrine.Civilization && HexGrid.Distance(o.SiteTile, shrine.SiteTile, _world.Width) <= reach) NudgeCohesion(o, change);
    }

    /// <summary>True when another settlement of the same civilization has a shrine within <paramref name="tiles"/> tiles (or this one has).</summary>
    private bool OwnShrineWithin(SettlementState s, int tiles)
    {
        foreach (SettlementState o in _settlements)
            if (o.Civilization == s.Civilization && o.Structures[(int)Structure.Shrine] > 0 && HexGrid.Distance(o.SiteTile, s.SiteTile, _world.Width) <= tiles) return true;
        return false;
    }

    private bool HasBuildCandidate(SettlementState settlement, int season)
    {
        if (IsPriorityDefenseTarget(settlement)) return true;
        Structure candidate = SelectBuildCandidate(settlement, season);
        if (candidate == Structure.Count) return false;
        settlement.BuildTarget = candidate;
        return true;
    }

    private bool IsPriorityDefenseTarget(SettlementState settlement)
        => !HasPhysicalDefense(settlement) && IsPhysicalDefense(settlement.BuildTarget) &&
           (settlement.BuildTarget == Structure.Palisade || CanBuild(settlement.Civilization, settlement.BuildTarget)) &&
           (settlement.BuildTarget != Structure.Hillfort || HasHillfortSite(settlement));

    /// <summary>Exact own-state read for AI views; does not expose the queued structure kind.</summary>
    internal bool HasQueuedPhysicalDefenseBuild(int settlementIndex)
        => (uint)settlementIndex < (uint)_settlements.Count &&
           !HasPhysicalDefense(_settlements[settlementIndex]) &&
           IsPhysicalDefense(_settlements[settlementIndex].BuildTarget);

    /// <summary>
    /// Starts the next eligible physical defense at an exposed settlement identified from an AI's belief state.
    /// An existing construction job is allowed to finish before the priority is applied.
    /// </summary>
    internal bool PrioritizePhysicalDefenseBuild(int settlementIndex, bool proactiveDiagnostic = false)
        => PrioritizePhysicalDefenseBuildCore(settlementIndex, proactiveDiagnostic, preparation: false, urgentPreparation: false);

    /// <summary>
    /// Starts an early Palisade at an exposed settlement. It may replace a non-defense project
    /// that has accumulated no more than a quarter work-season; the accumulated labor follows
    /// the new target rather than being discarded.
    /// </summary>
    internal bool PreparePhysicalDefenseBuild(int settlementIndex)
        => PreparePhysicalDefenseBuild(settlementIndex, urgent: false);

    internal bool PreparePhysicalDefenseBuild(int settlementIndex, bool urgent)
        => PrioritizePhysicalDefenseBuildCore(settlementIndex, proactiveDiagnostic: false, preparation: true, urgentPreparation: urgent);

    private bool PrioritizePhysicalDefenseBuildCore(int settlementIndex, bool proactiveDiagnostic, bool preparation, bool urgentPreparation)
    {
        if ((uint)settlementIndex >= (uint)_settlements.Count) return false;
        SettlementState settlement = _settlements[settlementIndex];
        if (HasPhysicalDefense(settlement)) return false;
        bool hasActiveBuild = settlement.BuildTarget != Structure.Count;
        if (hasActiveBuild)
        {
            if (IsPhysicalDefense(settlement.BuildTarget) ||
                (!urgentPreparation && settlement.BuildProgress > Fix64.FromRatio(1, 4))) return false;
        }
        else if (settlement.BuildProgress > Fix64.Zero && !proactiveDiagnostic && !preparation)
            return false;

        int season = checked((int)_seasonsCompleted);
        Structure candidate = SelectPhysicalDefenseCandidate(settlement, season);
        if (preparation && settlement.Structures[(int)Structure.Palisade] == 0)
            candidate = Structure.Palisade;
        else if (proactiveDiagnostic && CanBuild(settlement.Civilization, Structure.Palisade) &&
                 settlement.Structures[(int)Structure.Palisade] == 0)
            candidate = Structure.Palisade;
        if (candidate == Structure.Count || settlement.BuildTarget == candidate) return false;
        settlement.BuildTarget = candidate;
        if (preparation && B28PreparedDefenseTraceEnabled &&
            !_b28PreparedDefenseTraceSettlements.Contains(settlementIndex) && _b28PreparedDefenseTraceSettlements.Count < 5)
            _b28PreparedDefenseTraceSettlements.Add(settlementIndex);
        if (proactiveDiagnostic)
        {
            ProactiveBronzeDefenseForDiagnostics = true;
            _b28ProactiveDefenseSettlements.Add(settlementIndex);
        }
        return true;
    }

    /// <summary>Read-only explanation of the physical-defense priority order's current refusal gates.</summary>
    internal string DescribePrioritizePhysicalDefenseBuild(int settlementIndex)
    {
        if ((uint)settlementIndex >= (uint)_settlements.Count) return "order refusal=invalid-settlement";
        SettlementState s = _settlements[settlementIndex];
        int tier = (int)Tier(s.Id);
        Fix64 wood = s.Stores[(int)Good.Wood];
        int season = checked((int)_seasonsCompleted);
        Fix64 palisadeCost = PalisadeWoodCost(tier);
        Fix64 palisadeWood = RequiredPalisadeWood(s, season);
        bool palisadeUnlocked = CanBuild(s.Civilization, Structure.Palisade);
        bool palisadeLegal = palisadeUnlocked && s.Structures[(int)Structure.Palisade] == 0;
        bool palisadeAffordable = wood >= palisadeWood;
        bool hillfortUnlocked = CanBuild(s.Civilization, Structure.Hillfort);
        bool hillfortSite = HasHillfortSite(s);
        bool hillfortLegal = hillfortUnlocked && s.Structures[(int)Structure.Hillfort] == 0 && hillfortSite;
        bool hillfortAffordable = wood >= ModernTimberCost(s, Fix64.FromInt(10));
        bool wallsUnlocked = CanBuild(s.Civilization, Structure.StoneWalls);
        bool wallsBelowCap = s.Structures[(int)Structure.StoneWalls] < tier + 1;
        bool wallsAffordable = CanPayStructure(s, Structure.StoneWalls, season);
        bool wallsLegal = wallsUnlocked && wallsBelowCap;
        Structure candidate = SelectPhysicalDefenseCandidate(s, season);
        string refusal = HasPhysicalDefense(s) ? "already-defended"
            : candidate == Structure.Count ? "no-legal-defense-candidate"
            : s.BuildTarget == candidate ? "already-targeting-candidate"
            : "none-order-should-accept";
        return $"order refusal={refusal} buildTarget={s.BuildTarget} buildProgress={s.BuildProgress.ToDoubleForDisplay():F2} " +
            $"tier={tier} candidate={candidate} wood={wood.ToDoubleForDisplay():F1} " +
            $"palisade[unlocked={palisadeUnlocked},built={s.Structures[(int)Structure.Palisade]},costWood={palisadeCost.ToDoubleForDisplay():F0},hearthReserve={PalisadeHearthReserve(season).ToDoubleForDisplay():F0},requiredWood={palisadeWood.ToDoubleForDisplay():F0},affordable={palisadeAffordable},queueLegal={palisadeLegal}] " +
            $"hillfort[unlocked={hillfortUnlocked},built={s.Structures[(int)Structure.Hillfort]},site={hillfortSite},requiredWood=10,affordable={hillfortAffordable},queueLegal={hillfortLegal}] " +
            $"walls[unlocked={wallsUnlocked},built={s.Structures[(int)Structure.StoneWalls]},capOK={wallsBelowCap},affordable={wallsAffordable},queueLegal={wallsLegal}]";
    }

    private Structure SelectPhysicalDefenseCandidate(SettlementState settlement, int season)
    {
        if (CanBuild(settlement.Civilization, Structure.Palisade) &&
            settlement.Structures[(int)Structure.Palisade] == 0 &&
            settlement.Stores[(int)Good.Wood] >= RequiredPalisadeWood(settlement, season))
            return Structure.Palisade;
        if (CanBuild(settlement.Civilization, Structure.Hillfort) &&
            settlement.Structures[(int)Structure.Hillfort] == 0 && HasHillfortSite(settlement) &&
            settlement.Stores[(int)Good.Wood] >= ModernTimberCost(settlement, Fix64.FromInt(10)))
            return Structure.Hillfort;
        if (CanBuild(settlement.Civilization, Structure.StoneWalls) &&
            settlement.Structures[(int)Structure.StoneWalls] < (int)Tier(settlement.Id) + 1 &&
            CanPayStructure(settlement, Structure.StoneWalls, season))
            return Structure.StoneWalls;
        return Structure.Count;
    }

    internal static Fix64 B28WoodShortWork(Fix64 materialWork, Fix64 woodStock, Fix64 woodTarget,
        bool metalPlanAvailable, bool proactivePalisade, bool seasonalFuelReserve = false,
        bool constructionWoodShortfall = false)
    {
        if (!metalPlanAvailable && !proactivePalisade && !seasonalFuelReserve && !constructionWoodShortfall) return Fix64.Zero;
        Fix64 cap = proactivePalisade || constructionWoodShortfall ? materialWork : materialWork * Fix64.Half;
        Fix64 yieldEstimate = proactivePalisade || seasonalFuelReserve || constructionWoodShortfall
            ? B28EstimatedWoodPerChopWork : Fix64.FromInt(8);
        return Fix64.Min(cap, Fix64.Max(Fix64.Zero, woodTarget - woodStock) / yieldEstimate);
    }

    internal static Fix64 B28LockedDefenseBuildWork(Fix64 requestedWork, Fix64 buildProgress, Fix64 palisadeLabor)
        => Fix64.Min(requestedWork, Fix64.Max(Fix64.Zero, palisadeLabor - buildProgress));

    internal static Fix64 B28UrgentPalisadeBuildWork(Fix64 ordinaryBuildWork, Fix64 buildBudget,
        Fix64 totalWork, Fix64 buildProgress, Fix64 palisadeLabor, Fix64 materialBudget, Fix64 protectedMaterial)
    {
        Fix64 remainingLabor = Fix64.Max(Fix64.Zero, palisadeLabor - buildProgress);
        Fix64 urgentCeiling = Fix64.Min(Fix64.FromInt(3), totalWork * Fix64.FromRatio(25, 100));
        Fix64 materialSurplus = Fix64.Max(Fix64.Zero, materialBudget - protectedMaterial);
        Fix64 availableBuildWork = ordinaryBuildWork + materialSurplus;
        return Fix64.Min(buildBudget, Fix64.Min(Fix64.Min(urgentCeiling, availableBuildWork), remainingLabor));
    }

    internal static Fix64 B28ProtectedMaterial(Fix64 herdWork, Fix64 protectedWoodWork, bool woodShortfall)
        => herdWork + (woodShortfall ? protectedWoodWork : Fix64.Zero);

    internal static Fix64 B28MaterialWork(Fix64 totalWork, Fix64 foodWork, Fix64 buildWork, bool proactive)
    {
        Fix64 available = Fix64.Max(Fix64.Zero, totalWork - foodWork - buildWork);
        return proactive ? available : Fix64.Min(available, totalWork * Fix64.Parse("0.18"));
    }

    internal static bool EmergencyFoodWorkEligibleForDiagnostics(int season, Fix64 foodSecurity,
        Fix64 foodStores, Fix64 seasonalNeed, bool enabled)
        => enabled && season >= 0 && season < 64 &&
           (foodSecurity < Fix64.Parse("0.6") || foodStores < seasonalNeed * Fix64.FromRatio(1, 4));

    internal static Fix64 EmergencyFoodWorkShare(Fix64 ordinaryShare, bool eligible)
        => eligible ? Fix64.One : ordinaryShare;

    private static bool IsPhysicalDefense(Structure structure)
        => structure is Structure.Palisade or Structure.Hillfort or Structure.StoneWalls;

    private static bool HasPhysicalDefense(SettlementState settlement)
        => settlement.Structures[(int)Structure.Palisade] > 0 || settlement.Structures[(int)Structure.Hillfort] > 0 ||
           settlement.Structures[(int)Structure.StoneWalls] > 0;

    /// <summary>Walls are researched and the settlement has not yet built its tier's allowance of them.</summary>
    /// <summary>Cut stone one wall ring takes: <c>StoneWallsCutStonePerRing</c> per ring (a Town's ring is twice the Village's, a City's three times).</summary>
    /// <summary>Build labor of a Village wall ring (<c>StoneWallsLaborPerRing</c>), quarrying and dressing included, for forecasts.</summary>
    internal int WallRingWork => _civic.WallLabor;

    private int WallCutStoneCost(SettlementState s) => _civic.WallCutStone * ((int)Tier(s.Id) + 1);

    /// <summary>Stone a wall ring can be raised from: dressed ashlar in hand plus the quarryable stone within 8 tiles.</summary>
    private Fix64 WallStoneAvailable(SettlementState s)
    {
        Fix64 total = CutStoneHeld(s, blocksToo: false);
        foreach (int tile in ReachTiles(s.SiteTile, 8))
            if (_stoneStock[tile] > Fix64.Zero && !IsRivalTile(s.Civilization, tile)) total += _stoneStock[tile];
        return total;
    }

    /// <summary>Quarries up to <paramref name="amount"/> litres from the stone within 8 tiles that no rival holds; returns what it took.</summary>
    private Fix64 TakeReachStone(SettlementState s, Fix64 amount)
    {
        Fix64 left = amount;
        foreach (int tile in ReachTiles(s.SiteTile, 8))
        {
            if (left <= Fix64.Zero) break;
            if (_stoneStock[tile] <= Fix64.Zero || IsRivalTile(s.Civilization, tile)) continue;
            Fix64 take = Fix64.Min(left, _stoneStock[tile]);
            _stoneStock[tile] -= take;
            left -= take;
        }
        return amount - left;
    }

    /// <summary>
    /// A wall ring uses dressed ashlar first and is raised from stone quarried and dressed on site for the rest, as civic
    /// buildings gather their own stone. The ring's build labor (<c>StoneWallsLaborPerRing</c>) covers that quarrying, hauling and
    /// dressing; the ashlar craft step runs on leftover labor and never fed walls.
    /// </summary>
    private void PayWallStone(SettlementState s)
    {
        Fix64 left = Fix64.FromInt(WallCutStoneCost(s));
        foreach (int tile in ReachTiles(s.SiteTile, 8))
        {
            if (left <= Fix64.Zero) break;
            if (_stoneStock[tile] <= Fix64.Zero || IsRivalTile(s.Civilization, tile)) continue;
            Fix64 take = Fix64.Min(left, _stoneStock[tile]);
            _stoneStock[tile] -= take;
            left -= take;
        }
        // Ashlar already dressed is the last resort: Iron works and civic buildings need it and it costs craft labor to make.
        if (left > Fix64.Zero && s.Metal is { } metal)
            metal.Goods[(int)MetalGood.Ashlar] -= Fix64.Min(left, metal.Goods[(int)MetalGood.Ashlar]);
    }

    private bool WallsAreWanted(SettlementState settlement)
        => CanBuild(settlement.Civilization, Structure.StoneWalls) &&
           settlement.Structures[(int)Structure.StoneWalls] < (int)Tier(settlement.Id) + 1;

    private bool CanBuild(int civ, Structure structure)
    {
        string id = StructureId(structure);
        for (int i = 0; i < _content.Effects.Length; i++)
        {
            EconomyEffect effect = _content.Effects[i];
            if (effect.Kind == "build" && effect.Structure == id && _completedProjects[civ][effect.ProjectIndex]) return true;
        }
        return false;
    }

    private static string StructureId(Structure structure) => structure switch
    {
        Structure.Hearth => "hearth", Structure.LeanTo => "lean_to", Structure.HideTent => "hide_tent",
        Structure.PitHouse => "pit_house", Structure.WattleHouse => "wattle_daub_house",
        Structure.MudbrickHouse => "mudbrick_house", Structure.Longhouse => "longhouse",
        Structure.StoragePit => "storage_pit", Structure.DryingRack => "drying_rack", Structure.Granary => "granary",
        Structure.Kiln => "kiln", Structure.Quern => "quern", Structure.ThornBarrier => "thorn_barrier",
        Structure.Lookout => "lookout_post", Structure.Weir => "weir", Structure.Field => "field",
        Structure.Pasture => "pasture", Structure.Orchard => "orchard", Structure.Hillfort => "hillfort",
        Structure.StoneWalls => "stone_walls", Structure.Palisade => "palisade",
        Structure.Totem => "totem", Structure.Marker => "marker", Structure.Shrine => "shrine", Structure.SignalPost => "signal_post",
        Structure.PottersWorkshop => "potters_workshop", _ => "",
    };

    private static Fix64 BuildLabor(Structure structure) => structure switch
    {
        Structure.Hearth => Fix64.Parse("0.2"), Structure.LeanTo => Fix64.Parse("0.3"),
        Structure.HideTent => Fix64.Parse("0.4"), Structure.PitHouse => Fix64.FromInt(2),
        Structure.WattleHouse => Fix64.Parse("2.5"), Structure.MudbrickHouse => Fix64.FromInt(3),
        Structure.Longhouse => Fix64.FromInt(8), Structure.StoragePit => Fix64.Parse("0.5"),
        Structure.DryingRack => Fix64.Parse("0.2"), Structure.Granary => Fix64.FromInt(4),
        Structure.Kiln => Fix64.FromInt(2), Structure.Quern => Fix64.Parse("0.5"),
        Structure.ThornBarrier => Fix64.Parse("0.6"), Structure.Lookout => Fix64.Parse("0.5"),
        Structure.Weir => Fix64.Parse("1.5"), Structure.Pasture => Fix64.Parse("0.2"), Structure.Orchard => Fix64.One,
        Structure.Field => Fix64.One,
        // Registry labor (structures.yaml); the totem and the signal post list none, so they take the lookout's order of cost (provisional, docs/MVP/29).
        Structure.Totem => Fix64.Parse("0.3"), Structure.Marker => Fix64.Parse("0.3"), Structure.Shrine => Fix64.FromInt(2),
        Structure.SignalPost => Fix64.Parse("0.5"), Structure.PottersWorkshop => Fix64.FromInt(2), _ => Fix64.One,
    };

    private Fix64 StructureBuildLabor(SettlementState settlement, Structure structure)
    {
        if (structure == Structure.StoneWalls) return Fix64.FromInt(_civic.WallLabor * ((int)Tier(settlement.Id) + 1)) * CityBuildLaborFactor(settlement);
        if (structure == Structure.Palisade) return Fix64.FromInt(6 * ((int)Tier(settlement.Id) + 1)) * CityBuildLaborFactor(settlement);
        return BuildLabor(structure) * CityBuildLaborFactor(settlement); // BLD-13 (Discovery): a City builds faster; exactly 1 elsewhere
    }

    internal static Fix64 PalisadeWoodCost(int tier)
        => Fix64.FromInt(8 * (tier + 1));

    internal static Fix64 PalisadeHearthReserve(int season)
        => season >= 0 && season % 4 == 2 ? Fix64.FromInt(3) : Fix64.Zero;

    internal static Fix64 PalisadeRequiredWood(int tier, int season)
        => PalisadeWoodCost(tier) + PalisadeHearthReserve(season);

    private Fix64 PalisadeFuelTarget(SettlementState settlement, int season, bool metalPlanAvailable)
    {
        return metalPlanAvailable
            ? E3FuelNeed(settlement, season % 4 == 3) + Fix64.FromInt(6)
            : Fix64.Zero;
    }

    private Fix64 ProactivePalisadeWoodTarget(SettlementState settlement, int season, bool metalPlanAvailable)
    {
        Fix64 fuelTarget = metalPlanAvailable
            ? PalisadeFuelTarget(settlement, season, metalPlanAvailable: true)
            : SeasonalFuelReserveTarget(settlement, season);
        return Fix64.Max(fuelTarget, RequiredPalisadeWood(settlement, season) + fuelTarget);
    }

    /// <summary>
    /// Wood target after this season's work: cover E3 fuel drawn at the season boundary, then keep enough for
    /// the next two seasons of hearth use. The existing material-work budget still limits how much can be cut.
    /// </summary>
    private Fix64 SeasonalFuelReserveTarget(SettlementState settlement, int season)
    {
        Fix64 target = E3FuelNeed(settlement, season % 4 == 3);
        if (settlement.Structures[(int)Structure.Hearth] <= 0) return target;
        for (int seasonsAhead = 1; seasonsAhead <= 2; seasonsAhead++)
            target += (season + seasonsAhead) % 4 == 3 ? Fix64.FromInt(3) : Fix64.Parse("1.5");
        return target;
    }

    /// <summary>DEF-04: a settlement can raise one hillfort when a high, non-mountain tile lies within four hexes.</summary>
    private bool HasHillfortSite(SettlementState settlement)
    {
        foreach (int tile in _fortificationRangeTiles[settlement.SiteTile])
        {
            WorldEconomyTile candidate = _world.Tile(tile);
            if (candidate.Elevation >= 150 && (Biome)candidate.BiomeId is not (Biome.Mountain or Biome.Peak or Biome.Ocean or Biome.Coast))
                return true;
        }
        return false;
    }

    private bool CanPayStructure(SettlementState s, Structure structure)
        => CanPayStructure(s, structure, checked((int)_seasonsCompleted));

    private bool CanPayStructure(SettlementState s, Structure structure, int season) => structure switch
    {
        Structure.Hearth => s.Stores[(int)Good.Stone] >= Fix64.Half,
        Structure.LeanTo => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.One),
        Structure.HideTent => s.Stores[(int)Good.Hide] >= Fix64.FromInt(3) && s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.One),
        Structure.PitHouse => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.FromInt(4)),
        Structure.WattleHouse => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.FromInt(3)) && s.Stores[(int)Good.Clay] >= Fix64.FromInt(2),
        Structure.Longhouse => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.FromInt(12)) && s.Stores[(int)Good.Clay] >= Fix64.FromInt(4),
        Structure.Kiln => s.Stores[(int)Good.Clay] >= Fix64.FromInt(3) && s.Stores[(int)Good.Stone] >= Fix64.FromInt(2),
        Structure.Quern => s.Stores[(int)Good.Stone] >= Fix64.One,
        Structure.ThornBarrier => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.FromInt(2)),
        Structure.Lookout => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.One),
        Structure.Weir => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.FromInt(3)) && s.Stores[(int)Good.Stone] >= Fix64.FromInt(2),
        Structure.Pasture => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.One),
        Structure.MudbrickHouse => s.Stores[(int)Good.Mudbrick] >= Fix64.FromInt(60),
        Structure.Granary => s.Stores[(int)Good.Mudbrick] >= Fix64.FromInt(80),
        Structure.Orchard => s.Stores[(int)Good.Sapling] >= Fix64.One,
        Structure.Hillfort => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.FromInt(10)),
        Structure.StoneWalls => WallStoneAvailable(s) >= Fix64.FromInt(WallCutStoneCost(s)),
        Structure.Palisade => s.Stores[(int)Good.Wood] >= RequiredPalisadeWood(s, season),
        Structure.StoragePit or Structure.Field => true,
        Structure.DryingRack => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.Half),
        Structure.Totem or Structure.SignalPost => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.One),
        Structure.Marker => s.Stores[(int)Good.Stone] >= Fix64.One || s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.One),
        Structure.Shrine => s.Stores[(int)Good.Stone] >= Fix64.FromInt(4),
        Structure.PottersWorkshop => s.Stores[(int)Good.Wood] >= ModernTimberCost(s, Fix64.FromInt(3)) && s.Stores[(int)Good.Clay] >= Fix64.FromInt(2),
        _ => false,
    };

    private void PayStructure(SettlementState s, Structure structure)
    {
        Fix64 timberCost(Fix64 amount) => ModernTimberCost(s, amount);
        switch (structure)
        {
            case Structure.Hearth: s.Stores[(int)Good.Stone] -= Fix64.Half; break;
            case Structure.LeanTo: s.Stores[(int)Good.Wood] -= timberCost(Fix64.One); break;
            case Structure.HideTent:
                s.Stores[(int)Good.Hide] -= Fix64.FromInt(3); s.Stores[(int)Good.Wood] -= timberCost(Fix64.One); break;
            case Structure.PitHouse: s.Stores[(int)Good.Wood] -= timberCost(Fix64.FromInt(4)); break;
            case Structure.WattleHouse:
                s.Stores[(int)Good.Wood] -= timberCost(Fix64.FromInt(3)); s.Stores[(int)Good.Clay] -= Fix64.FromInt(2); break;
            case Structure.Longhouse:
                s.Stores[(int)Good.Wood] -= timberCost(Fix64.FromInt(12)); s.Stores[(int)Good.Clay] -= Fix64.FromInt(4); break;
            case Structure.Kiln:
                s.Stores[(int)Good.Clay] -= Fix64.FromInt(3); s.Stores[(int)Good.Stone] -= Fix64.FromInt(2); break;
            case Structure.Quern: s.Stores[(int)Good.Stone] -= Fix64.One; break;
            case Structure.ThornBarrier: s.Stores[(int)Good.Wood] -= timberCost(Fix64.FromInt(2)); break;
            case Structure.Lookout: s.Stores[(int)Good.Wood] -= timberCost(Fix64.One); break;
            case Structure.Weir:
                s.Stores[(int)Good.Wood] -= timberCost(Fix64.FromInt(3)); s.Stores[(int)Good.Stone] -= Fix64.FromInt(2); break;
            case Structure.Pasture: s.Stores[(int)Good.Wood] -= timberCost(Fix64.One); break;
            case Structure.MudbrickHouse: s.Stores[(int)Good.Mudbrick] -= Fix64.FromInt(60); break;
            case Structure.Granary: s.Stores[(int)Good.Mudbrick] -= Fix64.FromInt(80); break;
            case Structure.Orchard: s.Stores[(int)Good.Sapling] -= Fix64.One; break;
            case Structure.Hillfort: s.Stores[(int)Good.Wood] -= timberCost(Fix64.FromInt(10)); break;
            case Structure.Palisade: s.Stores[(int)Good.Wood] -= timberCost(PalisadeWoodCost((int)Tier(s.Id))); break;
            case Structure.StoneWalls:
                PayWallStone(s);
                break;
            case Structure.DryingRack: s.Stores[(int)Good.Wood] -= timberCost(Fix64.Half); break;
            case Structure.Totem: case Structure.SignalPost: s.Stores[(int)Good.Wood] -= timberCost(Fix64.One); break;
            case Structure.Marker:
                if (s.Stores[(int)Good.Stone] >= Fix64.One) s.Stores[(int)Good.Stone] -= Fix64.One; else s.Stores[(int)Good.Wood] -= timberCost(Fix64.One);
                break;
            case Structure.Shrine: s.Stores[(int)Good.Stone] -= Fix64.FromInt(4); break;
            case Structure.PottersWorkshop: s.Stores[(int)Good.Wood] -= timberCost(Fix64.FromInt(3)); s.Stores[(int)Good.Clay] -= Fix64.FromInt(2); break;
        }
    }

    private bool CanPlaceOrchard(SettlementState settlement)
    {
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            if (tile != settlement.SiteTile && !ModernReservoirTile(tile) && _fieldOwner[tile] < 0 && !IsOrchardOccupied(tile) && IsOrchardGround(tile) &&
                IsPlotTile(settlement, tile))
                return true;
        }
        return false;
    }

    private bool PlaceOrchard(SettlementState settlement)
    {
        int best = -1;
        Fix64 bestScore = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            if (tile == settlement.SiteTile || ModernReservoirTile(tile) || _fieldOwner[tile] >= 0 || !IsOrchardGround(tile)) continue;
            if (IsOrchardOccupied(tile) || !IsPlotTile(settlement, tile)) continue;
            WorldEconomyTile input = _world.Tile(tile);
            Fix64 score = input.SoilFertility + input.SpringForage + input.SummerForage + input.AutumnForage;
            if (best < 0 || score > bestScore || score == bestScore && tile < best)
            {
                best = tile;
                bestScore = score;
            }
        }
        if (best < 0) return false;
        settlement.OrchardPlots.Add(new OrchardPlot { Tile = best, AgeSeasons = 0 });
        return true;
    }

    private bool IsOrchardOccupied(int tile)
    {
        foreach (SettlementState settlement in _settlements)
            foreach (OrchardPlot orchard in settlement.OrchardPlots)
                if (orchard.Tile == tile) return true;
        return false;
    }

    private bool IsOrchardGround(int tile)
    {
        Biome biome = (Biome)_world.Tile(tile).BiomeId;
        return biome is not (Biome.Ocean or Biome.Coast or Biome.Ice or Biome.Peak);
    }

    private void PlaceField(SettlementState settlement)
    {
        int best = -1;
        Fix64 bestScore = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            if (_fieldOwner[tile] >= 0 || ModernReservoirTile(tile) || IsOrchardOccupied(tile) || _world.Tile(tile).FieldYieldPerYear <= Fix64.Zero) continue;
            if (!IsPlotTile(settlement, tile)) continue; // the settlement core holds the village only (docs/MVP/31 §3.3)
            Fix64 score = _world.Tile(tile).FieldYieldPerYear + _soil[tile];
            if (score > bestScore || score == bestScore && tile < best)
            {
                best = tile;
                bestScore = score;
            }
        }
        if (best < 0) return;
        _fieldOwner[best] = settlement.Id;
        _tendedStandYieldBonus[best] = HasProject(settlement.Civilization, "FOR-06") &&
            _world.Tile(best).WildGrainStand;
        settlement.FieldTiles.Add(best);
    }

    private int FieldLimit(SettlementState settlement)
        // C1 limits fields to one quarter of the full range. Cultivability is checked
        // separately when a field is placed; barren/orchard tiles still count toward the limit.
        => E3FieldLimit(settlement, RangeTiles(settlement.SiteTile).Length / 4) + (IronChain ? IronTerraceCount(settlement) : 0); // terraces add plots, not take them

    private void ConsumeFood(SettlementState settlement, bool winter, int season)
    {
        Fix64 need = FoodNeed(settlement, winter);
        if (settlement.UnderInvestment) need *= Fix64.FromRatio(75, 100);
        if (winter && DiscoveryChain) need *= GreenhouseNeedFactor(settlement); // CER-11 greenhouse
        Fix64 available = FoodStores(settlement);
        settlement.LastSeasonFoodStoresBeforeConsumption = available;
        RecordFoodLedgerBeforeEating(settlement, available, need);
        Fix64 security = need <= Fix64.Zero ? Fix64.One : Fix64.Min(Fix64.One, available / need);
        ConsumeFoodStocks(settlement, Fix64.Min(available, need));
        settlement.FoodSecurity = security;
        if (winter) settlement.LateWinterFoodShare = security;

        Fix64 unmet = Fix64.One - security;
        foreach (FigureState figure in Residents(settlement.Id))
        {
            figure.Hunger = Fix64.Clamp(figure.Hunger + unmet * Fix64.Parse("0.45") - security * Fix64.Parse("0.18"),
                Fix64.Zero, Fix64.One);
            figure.Rest = Fix64.Clamp(figure.Rest + Fix64.Parse("0.25") - figure.WorkThisSeason * Fix64.Parse("0.35"),
                Fix64.Zero, Fix64.One);
            figure.Belonging = Fix64.Clamp(figure.Belonging + Fix64.Parse("0.03") - unmet * Fix64.Parse("0.08"),
                Fix64.Zero, Fix64.One);
        }
        _ = season;
    }

    private void ConsumeFoodStocks(SettlementState s, Fix64 amount)
    {
        Good[] order = { Good.Fish, Good.Meat, Good.Plant, Good.Grain, Good.WildGrain, Good.DriedFood, Good.Roots, Good.Nuts };
        for (int i = 0; i < order.Length && amount > Fix64.Zero; i++)
        {
            int good = (int)order[i];
            Fix64 value = FoodValue(order[i], s);
            if (value <= Fix64.Zero) continue;
            Fix64 take = Fix64.Min(amount / value, s.Stores[good]);
            s.Stores[good] -= take;
            amount -= take * value;
            s.LedgerEatenByGood[FoodIndexOf(order[i])] += take * value;
        }
        if (amount > Fix64.Zero) ConsumeMetalFood(s, amount);
    }

    /// <summary>How much of a season's spoilage stored food suffers: a granary 0.25, a pit 0.5, and a potter's workshop (CER-04: jars for the whole store) a further 0.8.</summary>
    private Fix64 StorageFactor(SettlementState settlement)
    {
        Fix64 factor = settlement.Structures[(int)Structure.Granary] > 0
            ? Fix64.Parse("0.25")
            : settlement.Structures[(int)Structure.StoragePit] > 0 ? Fix64.Half : Fix64.One;
        return settlement.Structures[(int)Structure.PottersWorkshop] > 0 ? factor * PotterySpoilage : factor;
    }

    private void SpoilFood(SettlementState settlement)
    {
        Fix64 storageFactor = StorageFactor(settlement);
        Fix64 modifier = Modifier(settlement.Civilization, "spoilage_of_stored_food");
        Fix64 refrigeration = RefrigerationSpoilageFactor(settlement);
        for (int i = 0; i < FoodGoods.Length; i++)
        {
            Good good = FoodGoods[i];
            Fix64 spoilage = SpoilageFor(good);
            if (good == Good.Plant || good == Good.Fruit || good == Good.Meat || good == Good.Fish || good == Good.Grain || good == Good.DriedFood)
                spoilage *= modifier;
            spoilage *= refrigeration;
            settlement.Stores[(int)good] *= Fix64.One - Fix64.Clamp(spoilage * storageFactor, Fix64.Zero, Fix64.One);
        }
        SpoilMetalFood(settlement, storageFactor, refrigeration);
        settlement.LedgerAfterSpoil = FoodStores(settlement);
        Fix64 capacity = FoodStorageCapacity(settlement);
        if (ModernChain && Done(settlement.Civilization, "KEY-8") && FoodStores(settlement) > capacity)
        {
            bool modernSupermarkets = Done(settlement.Civilization, "FOD-13") && Done(settlement.Civilization, "TRN-13");
            if (modernSupermarkets)
                RedistributeFood(settlement.Civilization, settlement);
            else if (HasProject(settlement.Civilization, "GOV-04"))
                RedistributeModernGov04Food(settlement, 'T');
        }
        TrimFoodToCapacity(settlement, capacity);
        settlement.LedgerEnd = FoodStores(settlement);
        settlement.LedgerFoodFinalizedThisSeason = ModernChain;
        settlement.LedgerValid = true;
    }

    private static readonly Good[] FoodGoods =
    {
        Good.Plant, Good.Fruit, Good.Meat, Good.Roots, Good.Nuts, Good.WildGrain, Good.Grain, Good.Fish, Good.DriedFood
    };

    private Fix64 SpoilageFor(Good good)
    {
        string id = GoodId(good);
        for (int i = 0; i < _content.Goods.Length; i++)
            if (_content.Goods[i].Id == id) return _content.Goods[i].Spoilage;
        return good switch
        {
            Good.Meat => Fix64.Parse("0.6"), Good.Plant => Fix64.Parse("0.4"), Good.Roots => Fix64.Parse("0.15"),
            Good.Nuts => Fix64.Parse("0.05"), Good.WildGrain => Fix64.Parse("0.08"), Good.Grain => Fix64.Parse("0.05"),
            Good.Fish => Fix64.Parse("0.7"), Good.DriedFood => Fix64.Parse("0.1"), Good.Fruit => Fix64.Parse("0.4"), _ => Fix64.Zero,
        };
    }

    private void TrimFoodToCapacity(SettlementState settlement, Fix64 capacity)
    {
        ModernFoodShareDiagnostic? diagnostic = ModernChain && ModernFoodRedistributionDiagnosticsEnabled &&
            _modernFoodShareDiagnosticSeason >= 0 ? FoodTrimDiagnostic(settlement) : null;
        Fix64 beforeTrim = diagnostic is not null ? FoodStores(settlement) : Fix64.Zero;
        Fix64 excess = (diagnostic is not null ? beforeTrim : FoodStores(settlement)) - capacity;
        ModernFoodTrimSnapshot? trimSnapshot = null;
        if (diagnostic is not null)
        {
            Fix64 need = FoodNeed(settlement, false);
            bool supermarkets = Done(settlement.Civilization, "FOD-13") && Done(settlement.Civilization, "TRN-13");
            Fix64 reserve = need * Fix64.FromInt(supermarkets ? 1 : HasProject(settlement.Civilization, "GOV-04") ? 2 : 0);
            trimSnapshot = RecordModernFoodTrimSnapshot(diagnostic, settlement, beforeTrim, need, reserve, capacity,
                Fix64.Max(Fix64.Zero, excess));
        }
        Good[] order = { Good.Plant, Good.Fruit, Good.Meat, Good.Fish, Good.WildGrain, Good.Grain, Good.Roots, Good.Nuts, Good.DriedFood };
        for (int i = 0; i < order.Length && excess > Fix64.Zero; i++)
        {
            int good = (int)order[i];
            Fix64 value = FoodValue(order[i], settlement);
            if (value <= Fix64.Zero) continue;
            Fix64 discard = Fix64.Min(excess / value, settlement.Stores[good]);
            settlement.Stores[good] -= discard;
            excess -= discard * value;
        }
        if (diagnostic is not null)
        {
            Fix64 foodLostToCap = Fix64.Max(Fix64.Zero, beforeTrim - FoodStores(settlement));
            diagnostic.FoodLostToCap += foodLostToCap;
            if (trimSnapshot is not null)
            {
                trimSnapshot.FoodLostToCap = foodLostToCap;
                trimSnapshot.FeasibleCapLossOverlap = Fix64.Min(trimSnapshot.FeasibleMovable, foodLostToCap);
            }
        }
    }

    private void UpdateNeedsAndPopulation(SettlementState settlement, int season, bool winter,
        Fix64 priorSeasonFoodSecurity)
    {
        int era = CurrentEra(settlement.Civilization);
        Fix64 winterMultiplier = winter ? WinterMultiplier(era) : Fix64.One;
        ClimateBand climate = (ClimateBand)_world.Tile(settlement.SiteTile).ClimateId;
        int populationAtStart = Population(settlement.Id);
        int requiredWarmth = WarmthRequirement(climate, winter);
        if (winter && _lastWinterWasHarsh && requiredWarmth > 0) requiredWarmth++;
        int fertileWomen = 0, women14To24 = 0, women25To34 = 0, women35To44 = 0;
        int pregnantWomen = 0, sickFertileWomen = 0, woundedFertileWomen = 0;
        List<FigureState> residents = Residents(settlement.Id);
        ModernE7FertilityShadowState? modernE7Shadow = null;
        if (ModernE7FertilityShadowDiagnosticsEnabled && ModernChain && Done(settlement.Civilization, "KEY-8"))
        {
            if (!_modernE7FertilityShadowByCiv.TryGetValue(settlement.Civilization, out modernE7Shadow))
            {
                modernE7Shadow = new ModernE7FertilityShadowState
                {
                    StartSeason = season,
                    LastSeason = season - 1,
                    FigureIdExclusive = _nextFigureId,
                };
                _modernE7FertilityShadowByCiv.Add(settlement.Civilization, modernE7Shadow);
            }
            modernE7Shadow.LastSeason = season;
            foreach (FigureState figure in residents)
            {
                if (!figure.Female || figure.Id >= modernE7Shadow.FigureIdExclusive ||
                    !modernE7Shadow.PregnancySeasonsByFigure.TryAdd(figure.Id, figure.PregnancySeasons)) continue;
                modernE7Shadow.CohortWomen++;
            }
        }
        for (int i = 0; i < residents.Count; i++)
        {
            FigureState figure = residents[i];
            if (!figure.Female || figure.Age is < 14 or >= 45) continue;
            fertileWomen++;
            if (figure.Age < 25) women14To24++;
            else if (figure.Age < 35) women25To34++;
            else women35To44++;
            if (figure.PregnancySeasons > 0) pregnantWomen++;
            if (figure.IllnessSeasons > 0) sickFertileWomen++;
            if (figure.WoundSeasons > 0) woundedFertileWomen++;
        }
        Fix64 sickShare = fertileWomen == 0 ? Fix64.Zero : Fix64.FromInt(sickFertileWomen) / Fix64.FromInt(fertileWomen);
        Fix64 fertilityHealth = Fix64.One - Fix64.Half * sickShare;
        int eligibleAttempts = 0, conceptions = 0, fertileWomenDeaths = 0, pregnantWomenDeaths = 0;
        Fix64 trackedFoodCap = Fix64.Zero, trackedHousingCap = Fix64.Zero, trackedDensity = Fix64.Zero;
        Fix64 trackedCrowding = Fix64.Zero, trackedBaseChance = Fix64.Zero, trackedChance = Fix64.Zero;
        List<long> deadIds = _seasonDeathIdsScratch;
        deadIds.Clear();
        List<FigureState> birthMothers = _seasonBirthMothersScratch;
        birthMothers.Clear();
        // The food and housing caps do not change during the pass over the settlement's figures, so work them out once,
        // when the first fertile woman needs them.
        Fix64 conceptionCap = Fix64.Zero;
        bool conceptionCapKnown = false;
        Fix64 cityGrowthMultiplierCache = Fix64.Zero;
        bool cityGrowthMultiplierKnown = false;
        Fix64 EnsureConceptionCap()
        {
            if (!conceptionCapKnown)
            {
                trackedFoodCap = FoodCap(settlement);
                trackedHousingCap = HousingCap(settlement);
                conceptionCap = Fix64.Min(trackedFoodCap, trackedHousingCap);
                conceptionCapKnown = true;
            }
            return conceptionCap;
        }
        Fix64 EnsureCityGrowthMultiplier()
        {
            if (!cityGrowthMultiplierKnown)
            {
                cityGrowthMultiplierCache = FiefCityGrowthMultiplier(settlement);
                cityGrowthMultiplierKnown = true;
            }
            return cityGrowthMultiplierCache;
        }

        int warmthOrdinal = 0;
        for (int i = 0; i < residents.Count; i++)
        {
            FigureState figure = residents[i];
            if (figure.HuntingInjuryHazard > Fix64.Zero && figure.WoundSeasons == 0 &&
                Pcg32.ForStream(_seed, HuntingWoundStream, (ulong)figure.Id, season).NextFix01() < figure.HuntingInjuryHazard)
                figure.WoundSeasons = 2;
            int warmth = FigureWarmthTier(settlement, figure, populationAtStart, warmthOrdinal++);
            int warmthDeficit = Math.Max(0, requiredWarmth - warmth);
            Fix64 exposure = Fix64.Zero;
            if (winter && warmthDeficit > 0 && requiredWarmth > 0)
            {
                // Exposure is a cause in the Mort* annual hazard budget (§09 §4.1–4.3),
                // not an extra per-winter rate on top of that budget. Allocate its effective
                // annual share to the winter in proportion to the figure's warmth deficit.
                // Cold climates double the exposure load, as specified in §4.3. Fire, shelter,
                // and clothing reduce the active fraction by raising the figure's warmth tier.
                Fix64 exposureShare = CauseShare(IsChild(figure), "exposure", era);
                Fix64 effectiveAnnualMultiplier = (Fix64.FromInt(3) + WinterMultiplier(era)) / Fix64.FromInt(4);
                Fix64 deficitShare = Fix64.FromInt(warmthDeficit) / Fix64.FromInt(requiredWarmth);
                if (climate == ClimateBand.Cold) deficitShare = Fix64.Min(Fix64.FromInt(2), deficitShare * Fix64.FromInt(2));
                exposure = BaseHazard(figure, era) * exposureShare * CauseModifier(settlement.Civilization, "exposure") *
                    effectiveAnnualMultiplier * deficitShare;
            }
            figure.Warmth = requiredWarmth == 0 ? Fix64.One : Fix64.Min(Fix64.One,
                Fix64.FromRatio(Math.Max(0, warmth), requiredWarmth));
            // The extra shortfall surcharge applies when Winter ends underfed;
            // baseline starvation mortality remains in the seasonal hazard budget.
            Fix64 starvation = winter
                ? Fix64.Max(Fix64.Zero, Fix64.One - settlement.FoodSecurity)
                : Fix64.Zero;
            UpdateFigureHealth(figure);
            Fix64 starvationHazard = starvation * (IsChild(figure) || figure.Age >= 45 ? Fix64.Parse("0.25") : Fix64.Parse("0.1"));
            HazardBreakdown hazards = SeasonalHazards(settlement.Civilization, figure, era, winter,
                starvationHazard, exposure);
            RecordExpectedHazards(figure, hazards);
            RecordSettlementHazards(settlement, hazards);

            Pcg32 mortality = Pcg32.ForStream(_seed, MortalityStream, (ulong)figure.Id, season);
            bool firedamp = IndustryChain && _firedampVictims.Count > 0 && _firedampVictims.Contains(figure.Id);
            if (firedamp)
            {
                // Firedamp (docs/MVP/41 §5.1): a crew member struck this season dies of injury whatever the ordinary roll says.
                RecordDeath(figure, EconomyDeathCause.Injury, hazards, season);
                deadIds.Add(figure.Id);
                AdjustBothCohesions(settlement, -Fix64.Parse("0.002"));
                continue;
            }
            if (mortality.NextFix01() < Fix64.Clamp(hazards.Total, Fix64.Zero, Fix64.One))
            {
                RecordDeathCause(figure, hazards, season);
                if (FoodWorkAttributionTraceEnabled && figure.Female && figure.Age is >= 14 and < 45)
                {
                    fertileWomenDeaths++;
                    if (figure.PregnancySeasons > 0) pregnantWomenDeaths++;
                }
                deadIds.Add(figure.Id);
                modernE7Shadow?.PregnancySeasonsByFigure.Remove(figure.Id);
                AdjustBothCohesions(settlement, -Fix64.Parse("0.002"));
                continue;
            }

            if (modernE7Shadow is not null && figure.Female &&
                modernE7Shadow.PregnancySeasonsByFigure.TryGetValue(figure.Id, out byte shadowPregnancySeasons))
            {
                bool shadowFertile = figure.Age is >= 14 and < 45;
                if (shadowFertile) modernE7Shadow.FertileWomanSeasons++;
                if (shadowPregnancySeasons > 0)
                {
                    shadowPregnancySeasons--;
                    modernE7Shadow.PregnancySeasonsByFigure[figure.Id] = shadowPregnancySeasons;
                    if (shadowPregnancySeasons == 0) modernE7Shadow.E7Deliveries++;
                }
                else if (shadowFertile)
                {
                    Fix64 cap = EnsureConceptionCap();
                    Fix64 density = cap <= Fix64.Zero ? Fix64.One : Fix64.Min(Fix64.One, Fix64.FromInt(populationAtStart) / cap);
                    Fix64 shadowCrowding = Fix64.One;
                    for (int power = 0; power < 6; power++) shadowCrowding *= density;
                    Fix64 e7TargetFertility = Fix64.Parse("0.13") * Profile(settlement.Civilization).Fertility;
                    Fix64 e7BaseConceptionChance = Fix64.One / (Fix64.One / e7TargetFertility - Fix64.FromInt(3));
                    Fix64 e7ConceptionChance = e7BaseConceptionChance * priorSeasonFoodSecurity * fertilityHealth *
                        (Fix64.One - shadowCrowding) * EnsureCityGrowthMultiplier();
                    Pcg32 shadowBirth = Pcg32.ForStream(_seed, BirthStream, (ulong)figure.Id, season);
                    if (shadowBirth.NextFix01() < Fix64.Clamp(e7ConceptionChance, Fix64.Zero, Fix64.One))
                    {
                        modernE7Shadow.E7Conceptions++;
                        modernE7Shadow.PregnancySeasonsByFigure[figure.Id] = 3;
                    }
                }
            }

            if (figure.PregnancySeasons > 0)
            {
                figure.PregnancySeasons--;
                if (figure.PregnancySeasons == 0) birthMothers.Add(figure);
            }
            else if (figure.Female && figure.Age is >= 14 and < 45)
            {
                Fix64 targetFertility = Fix64.Parse("0.13") * FertilityMultiplier(settlement.Civilization);
                Fix64 cityGrowthMultiplier = EnsureCityGrowthMultiplier();
                Fix64 baseConceptionChance = Fix64.One / (Fix64.One / targetFertility - Fix64.FromInt(3));
                Fix64 cap = EnsureConceptionCap();
                Fix64 density = cap <= Fix64.Zero ? Fix64.One : Fix64.Min(Fix64.One, Fix64.FromInt(populationAtStart) / cap);
                Fix64 crowding = Fix64.One;
                for (int power = 0; power < 6; power++) crowding *= density;
                Fix64 conceptionChance = baseConceptionChance * priorSeasonFoodSecurity * fertilityHealth *
                    (Fix64.One - crowding) * cityGrowthMultiplier;
                if (FoodWorkAttributionTraceEnabled)
                {
                    eligibleAttempts++;
                    trackedDensity = density;
                    trackedCrowding = crowding;
                    trackedBaseChance = baseConceptionChance;
                    trackedChance = conceptionChance;
                }
                Pcg32 birth = Pcg32.ForStream(_seed, BirthStream, (ulong)figure.Id, season);
                Fix64 birthRoll = birth.NextFix01();
                bool conceived = birthRoll < Fix64.Clamp(conceptionChance, Fix64.Zero, Fix64.One);
                if (FiefWp7TraceObserverForDiagnostics is not null && settlement.Civic is { Tier: (byte)SettlementTier.City })
                {
                    bool charter = HasProject(settlement.Civilization, "GOV-11");
                    Fix64 controlFertility = Fix64.Parse("0.13") * FertilityMultiplier(settlement.Civilization);
                    Fix64 controlChance = Fix64.One / (Fix64.One / controlFertility - Fix64.FromInt(3));
                    controlChance *= priorSeasonFoodSecurity * fertilityHealth * (Fix64.One - crowding);
                    Fix64 treatmentChance = controlChance * FiefCityGrowthMultiplierTreatment(settlement);
                    bool controlConceived = birthRoll < Fix64.Clamp(controlChance, Fix64.Zero, Fix64.One);
                    bool treatmentConceived = birthRoll < Fix64.Clamp(treatmentChance, Fix64.Zero, Fix64.One);
                    FiefWp7TraceObserverForDiagnostics($"wp7-gov11-growth seed={_seed} season={season} civ={settlement.Civilization} settlement={settlement.Id} figure={figure.Id} city=true gov11={charter.ToString().ToLowerInvariant()} actualMode={(FiefWp7SuppressGov11GrowthForDiagnostics ? "control_suppressed" : "treatment")} growthMultiplier={cityGrowthMultiplier.Raw} actualConceptionChance={conceptionChance.Raw} actualOutcome={(conceived ? "conception" : "no_conception")} fertilityInput={controlFertility.Raw} controlConceptionChance={controlChance.Raw} treatmentConceptionChance={treatmentChance.Raw} keyedRoll={birthRoll.Raw} controlOutcome={(controlConceived ? "conception" : "no_conception")} treatmentOutcome={(treatmentConceived ? "conception" : "no_conception")} pairedBasis=same_figure_same_state_same_keyed_roll");
                }
                if (conceived)
                {
                    figure.PregnancySeasons = 3;
                    if (FoodWorkAttributionTraceEnabled) conceptions++;
                    if (modernE7Shadow is not null && modernE7Shadow.PregnancySeasonsByFigure.ContainsKey(figure.Id))
                        modernE7Shadow.LiveConceptions++;
                }
            }
            // A treated two-season illness recovers one season sooner; the bonus is
            // consumed by this episode, rather than permanently changing the figure.
            if (figure.IllnessSeasons > 0)
                figure.IllnessSeasons = (byte)Math.Max(0, figure.IllnessSeasons - (figure.DiseaseTreated ? 2 : 1));
            if (figure.WoundSeasons > 0) figure.WoundSeasons--;
            UpdateFigureHealth(figure);
        }

        int deathsHere = deadIds.Count;
        if (deathsHere > 0)
        {
            int residentWrite = 0, residentDeadIndex = 0;
            for (int read = 0; read < residents.Count; read++)
            {
                FigureState figure = residents[read];
                if (residentDeadIndex < deathsHere && deadIds[residentDeadIndex] == figure.Id)
                {
                    residentDeadIndex++;
                    _pendingDeathIndexes.Add(figure.Index);
                    if (figure.Id == settlement.FireKeeperId) settlement.FireKeeperId = -1;
                    continue;
                }
                residents[residentWrite++] = figure;
            }
            if (residentWrite < residents.Count) residents.RemoveRange(residentWrite, residents.Count - residentWrite);

            InvalidateResidentDerived(settlement.Id);
        }
        if (settlement.FireKeeperId >= 0)
        {
            int keeperIndex = FigureIndex(settlement.FireKeeperId);
            if (keeperIndex < 0 || _figures[keeperIndex].SettlementId != settlement.Id)
                settlement.FireKeeperId = -1;
        }
        foreach (FigureState mother in birthMothers)
        {
            if (modernE7Shadow is not null && modernE7Shadow.PregnancySeasonsByFigure.ContainsKey(mother.Id))
                modernE7Shadow.LiveDeliveries++;
            AddBirth(settlement, mother);
        }
        if (FoodWorkAttributionTraceEnabled)
            _fertilityAttribution[settlement.Id] = new FertilityAttribution(
                season + 1, populationAtStart, fertileWomen, women14To24, women25To34, women35To44,
                pregnantWomen, sickFertileWomen, woundedFertileWomen, eligibleAttempts, conceptions,
                fertileWomenDeaths, pregnantWomenDeaths, birthMothers.Count,
                priorSeasonFoodSecurity, fertilityHealth, trackedFoodCap, trackedHousingCap,
                trackedDensity, trackedCrowding, trackedBaseChance, trackedChance);
        if (settlement.Civic is { } civicDeaths) civicDeaths.DeathsThisYear += deathsHere;

        if (season % 4 == 3) RebuildCohortAgeState(settlement);
    }

    private Fix64 FertilityHealthFactor(SettlementState settlement)
    {
        int fertileWomen = 0;
        int sickFertileWomen = 0;
        foreach (FigureState figure in Residents(settlement.Id))
        {
            if (!figure.Female || figure.Age is < 14 or >= 45) continue;
            fertileWomen++;
            if (figure.IllnessSeasons > 0) sickFertileWomen++;
        }

        if (fertileWomen == 0) return Fix64.One;
        Fix64 sickShare = Fix64.FromInt(sickFertileWomen) / Fix64.FromInt(fertileWomen);
        return Fix64.One - Fix64.Half * sickShare;
    }

    private void AddBirth(SettlementState settlement, FigureState mother)
    {
        bool female = Pcg32.ForStream(_seed, BirthStream ^ 0x71UL, (ulong)mother.Id, _seasonsCompleted).NextBelow(2) == 0;
        AddFigure(settlement.Civilization, settlement.Id, 0, female);
    }

    private void AgePopulationByOneYear(long firstFigureIdBornThisSeason)
    {
        bool aged = false;
        for (int i = 0; i < _figures.Count; i++)
            if (_figures[i].Id < firstFigureIdBornThisSeason && _figures[i].Age < 99)
            {
                _figures[i].Age++;
                aged = true;
            }
        if (aged)
            foreach (SettlementState settlement in _settlements) InvalidateResidentDerived(settlement.Id);
    }

    private void RebuildCohortAgeState(SettlementState settlement)
    {
        // Figures are the exact 1:1 E0–E2 cohort representation; aging above advances every cohort member.
        _ = settlement;
    }

    private Fix64 BaseHazard(FigureState figure, int era)
    {
        Fix64 total;
        if (figure.Age >= 45)
        {
            // h45 by era (docs/MVP/09 §4.1): 0.023 E0, 0.021 E1–E2, 0.018 E3 (e45 17).
            Fix64 baseElder = era switch { 0 => Fix64.Parse("0.023"), 1 => Fix64.Parse("0.021"), 2 => Fix64.Parse("0.021"), _ => Fix64.Parse("0.018") };
            for (int age = 45; age < figure.Age; age++) baseElder *= Fix64.Parse("1.08872");
            total = Fix64.Min(Fix64.FromInt(4), baseElder);
        }
        else if (figure.Age == 0)
        {
            // Child and adult E0 hazards are the live baseline. E1/E2 mortality targets
            // are produced by completed-project mechanisms below; switching this base to
            // the target Mort* value as well would count the era shift twice.
            total = Fix64.Parse("0.036") * Fix64.Parse("2.333333333");
        }
        else if (figure.Age < 5)
        {
            total = Fix64.Parse("0.036") * Fix64.Parse("1.166666667");
        }
        else if (IsChild(figure))
        {
            total = Fix64.Parse("0.036") * Fix64.Parse("0.777777778");
        }
        else
        {
            total = Fix64.Parse("0.012");
        }
        return total;
    }

    private HazardBreakdown SeasonalHazards(int civ, FigureState figure, int era, bool winter,
        Fix64 starvationHazard, Fix64 exposureHazard)
    {
        Fix64 annual = BaseHazard(figure, era);
        Fix64 winterMultiplier = WinterMultiplier(era);
        // BaseHazard is the annual hazard outside winter. The population-health spec applies h/4
        // in each non-winter season and h*WinterMultiplier/4 in winter, so the effective annual
        // hazard is h*(3 + WinterMultiplier)/4.
        Fix64 seasonalScale = (winter ? winterMultiplier : Fix64.One) / Fix64.FromInt(4);
        bool child = IsChild(figure);
        Fix64 injuryShare = CauseShare(child, "injury", era);
        bool adult = figure.Age is >= 14 and < 45;
        // Childbirth is part of injury in 09 §4.2. Reserve the existing 6 percentage
        // points of adult mortality for actual deliveries, not every adult each season.
        if (adult) injuryShare -= Fix64.Parse("0.06");
        Fix64 injury = annual * injuryShare * CauseModifier(civ, "injury", adultExposure: !child) * seasonalScale;
        if (figure.WoundTreated) injury *= WoundCareFactor(figure);
        // MET-04's arsenic (docs/MVP/23 §15): a per-figure risk for those who co-smelted arsenical bronze this season.
        if (figure.Task == MetalTask.SmeltArsenic) injury *= ArsenicInjury;
        if (adult && figure.Female && figure.PregnancySeasons == 1)
        {
            // Normalize to a 1:1 sex ratio and the uncrowded seasonal delivery rate.
            Fix64 deliveriesPerAdult = Fix64.Half * Fix64.Parse("0.13") * FertilityMultiplier(civ) * FiefCityGrowthMultiplier(_settlements[figure.SettlementId]);
            Fix64 maternal = annual * Fix64.Parse("0.06") * seasonalScale / deliveriesPerAdult;
            maternal *= CauseModifier(civ, "maternal");
            if (figure.MidwifeAttended) maternal *= CareFor(figure, Fix64.Parse("0.6"));
            injury += maternal;
        }
        Fix64 diseaseCare = figure.DiseaseTreated ? CareFor(figure, Fix64.Parse("0.75")) : Fix64.One;
        // E3: epidemics come as discrete outbreaks (docs/MVP/09 §10); the continuous budget is then zero, so they do not count twice.
        bool discrete = DiscreteEpidemics(figure);
        // GOV-04: local famine deaths −50% (docs/MVP/23 §16), half of starvation being local famine (check_e3.py).
        Fix64 famine = discrete && HasProject(civ, "GOV-04") ? Fix64.FromRatio(3, 4) : Fix64.One;
        HazardBreakdown hazards = new(
            annual * CauseShare(child, "endemic", era) * CauseModifier(civ, "endemic") * ExchangeFeverFactor(civ) * SootFeverFactor(figure.SettlementId) * seasonalScale * diseaseCare,
            discrete ? Fix64.Zero : annual * CauseShare(child, "epidemic", era) * CauseModifier(civ, "epidemic") * seasonalScale * diseaseCare,
            annual * CauseShare(child, "starvation", era) * CauseModifier(civ, "starvation") * seasonalScale * famine,
            Fix64.Zero,
            injury,
            annual * CauseShare(child, "predators", era) * CauseModifier(civ, "predators") * seasonalScale,
            annual * CauseShare(child, "violence", era) * CauseModifier(civ, "violence") * seasonalScale,
            Fix64.Zero,
            Fix64.Zero,
            Fix64.Zero);

        if (figure.Age >= 45)
            hazards = Scale(hazards, Fix64.Parse("0.6")) with { Senescence = annual * Fix64.Parse("0.4") * seasonalScale * CauseModifier(civ, "senescence") };
        if (child)
        {
            hazards = Scale(hazards, CauseModifier(civ, "child"));
            if (figure.Age == 0) hazards = Scale(hazards, CauseModifier(civ, "age0"));
        }
        else if (adult) hazards = Scale(hazards, Profile(civ).AdultMortality);
        if (IndustryChain) { Fix64 germ = GermTheoryFactor(figure.Civilization); if (germ != Fix64.One) hazards = hazards with { Endemic = hazards.Endemic * germ, Epidemic = hazards.Epidemic * germ }; Fix64 canned = CannedFamineFactor(figure.SettlementId); if (canned != Fix64.One) hazards = hazards with { Starvation = hazards.Starvation * canned, WinterShortfall = hazards.WinterShortfall * canned }; } // FOD-11
        if (IndustryChain && figure.Age >= 14) hazards = ScalePollutionHazards(hazards, PollutionHazardFactor(figure.SettlementId));
        if (IndustryChain) hazards = hazards with { Endemic = hazards.Endemic * TerraceFeverFactor(figure.SettlementId) * WaterworksEndemicFactor(figure.SettlementId) }; // BLD-18 crowding disease, MED-16 waterworks

        hazards = hazards with
        {
            Exposure = exposureHazard,
            WinterShortfall = (famine == Fix64.One ? starvationHazard : starvationHazard * Fix64.Half) * CauseModifier(civ, "starvation"),
        };
        if (discrete && figure.Infected) hazards = hazards with { Epidemic = hazards.Epidemic + InfectedHazard(figure) };
        if (ModernChain && figure.Age >= 14)
        {
            Fix64 falloutHazard = ModernFalloutAdultHazardFactor(figure.SettlementId);
            if (falloutHazard > Fix64.One)
            {
                Fix64 baseHazard = hazards.Total;
                Fix64 falloutAdjustedHazard = Scale(hazards, falloutHazard).Total;
                hazards = hazards with { NuclearFallout = falloutAdjustedHazard - baseHazard };
            }
        }
        return figure.Age == 0 && figure.MidwifeAttended ? Scale(hazards, Fix64.Parse("0.75")) : hazards;
    }

    private static HazardBreakdown Scale(HazardBreakdown hazards, Fix64 multiplier) => new(
        hazards.Endemic * multiplier, hazards.Epidemic * multiplier, hazards.Starvation * multiplier,
        hazards.Exposure * multiplier, hazards.Injury * multiplier, hazards.Predators * multiplier,
        hazards.Violence * multiplier, hazards.Senescence * multiplier, hazards.WinterShortfall * multiplier,
        hazards.NuclearFallout * multiplier);

    private Fix64 CauseModifier(int civ, string cause, bool adultExposure = false)
    {
        int slot = CauseModifierSlot(cause, adultExposure);
        if (slot < 0) return ComputeCauseModifier(civ, cause, adultExposure);
        _causeModifierValues ??= new Fix64[_completedProjects.Length][];
        _causeModifierValid ??= new bool[_completedProjects.Length][];
        Fix64[] values = _causeModifierValues[civ] ??= new Fix64[22];
        bool[] valid = _causeModifierValid[civ] ??= new bool[22];
        if (valid[slot]) return values[slot];
        values[slot] = ComputeCauseModifier(civ, cause, adultExposure);
        valid[slot] = true;
        return values[slot];
    }

    private Fix64 ComputeCauseModifier(int civ, string cause, bool adultExposure)
    {
        Fix64 modifier = Fix64.One;
        for (int i = 0; i < _content.Effects.Length; i++)
        {
            EconomyEffect effect = _content.Effects[i];
            if (effect.Kind != "hazard" || effect.Cause != cause || effect.Mult is not { } mult ||
                !_completedProjects[civ][effect.ProjectIndex]) continue;
            // E0–E2 exposure Hazard values are population-average equivalents of warmth
            // mechanisms. The live exposure budget is allocated from each figure's warmth
            // deficit above, so multiplying it here would apply the same project twice.
            if (cause == "exposure") continue;
            if (IndustryChain && _content.Projects[effect.ProjectIndex].Id == "MED-11" && (cause is "endemic" or "epidemic")) continue; // germ theory needs a microscope: applied where held (GermTheoryFactor)
            if (effect.Scope == "waterborne_and_crowding") continue; // MED-16 acts only in a town with a working pump house (WaterworksEndemicFactor)
            if (cause == "epidemic" && (effect.Scope is "local" or "pox_class" or "flux_plague"))
                continue; // discrete outbreaks apply these scopes by hospital and class below
            // MED catalog hazards are population-average checks. Actual reductions require
            // an assigned provider and paid care for this patient in SeasonalHazards.
            string projectId = _content.Projects[effect.ProjectIndex].Id;
            if (projectId is "MED-01" or "MED-02" or "MED-03") continue;
            if (effect.Scope == "hunters")
            {
                // Catalog values are population averages. HNT injury effects cover the documented 60%
                // hunting share of adult injury; they do not affect child injury or other injury causes.
                if (cause != "injury" || !adultExposure) continue;
                mult = Fix64.One + Fix64.Parse("0.6") * (mult - Fix64.One);
            }
            modifier *= mult;
        }
        return modifier;
    }

    internal static Fix64 CauseShare(bool child, string cause, int era)
    {
        // 09 §4.2 specifies checkpoint mixes. Hold E6 through E8 and E3 through E5;
        // the existing E0/E2 behavior below preserves the early farming epidemic onset.
        if (era >= 9)
        {
            return child
                ? cause switch
                {
                    "endemic" => Fix64.Parse("0.40"), "epidemic" => Fix64.Parse("0.02"),
                    "starvation" => Fix64.Parse("0.01"), "exposure" => Fix64.Parse("0.02"),
                    "injury" => Fix64.Parse("0.50"), "predators" => Fix64.Zero,
                    "violence" => Fix64.Parse("0.05"), _ => Fix64.Zero,
                }
                : cause switch
                {
                    "endemic" => Fix64.Parse("0.30"), "epidemic" => Fix64.Parse("0.02"),
                    "starvation" => Fix64.Parse("0.01"), "exposure" => Fix64.Parse("0.02"),
                    "injury" => Fix64.Parse("0.40"), "predators" => Fix64.Zero,
                    "violence" => Fix64.Parse("0.25"), _ => Fix64.Zero,
                };
        }
        if (era >= 6)
        {
            return child
                ? cause switch
                {
                    "endemic" => Fix64.Parse("0.50"), "epidemic" => Fix64.Parse("0.17"),
                    "starvation" => Fix64.Parse("0.10"), "exposure" => Fix64.Parse("0.08"),
                    "injury" => Fix64.Parse("0.10"), "predators" => Fix64.Zero,
                    "violence" => Fix64.Parse("0.05"), _ => Fix64.Zero,
                }
                : cause switch
                {
                    "endemic" => Fix64.Parse("0.30"), "epidemic" => Fix64.Parse("0.17"),
                    "starvation" => Fix64.Parse("0.08"), "exposure" => Fix64.Parse("0.08"),
                    "injury" => Fix64.Parse("0.20"), "predators" => Fix64.Zero,
                    "violence" => Fix64.Parse("0.17"), _ => Fix64.Zero,
                };
        }
        if (child)
        {
            if (era >= 3)
            {
                return cause switch
                {
                    "endemic" => Fix64.Parse("0.50"), "epidemic" => Fix64.Parse("0.10"),
                    "starvation" => Fix64.Parse("0.15"), "exposure" => Fix64.Parse("0.10"),
                    "injury" => Fix64.Parse("0.10"), "predators" => Fix64.Zero,
                    "violence" => Fix64.Parse("0.05"), _ => Fix64.Zero,
                };
            }
            return cause switch
            {
                "endemic" => era >= 2 ? Fix64.Parse("0.42") : Fix64.Parse("0.45"),
                "epidemic" => era >= 2 ? Fix64.Parse("0.03") : Fix64.Zero,
                "starvation" => Fix64.Parse("0.20"), "exposure" => Fix64.Parse("0.20"),
                "injury" => Fix64.Parse("0.10"), "predators" => Fix64.Parse("0.05"), _ => Fix64.Zero,
            };
        }
        if (era >= 3)
        {
            return cause switch
            {
                "endemic" => Fix64.Parse("0.35"), "epidemic" => Fix64.Parse("0.10"),
                "starvation" => Fix64.Parse("0.10"), "exposure" => Fix64.Parse("0.10"),
                "injury" => Fix64.Parse("0.20"), "predators" => Fix64.Zero,
                "violence" => Fix64.Parse("0.15"), _ => Fix64.Zero,
            };
        }
        return cause switch
        {
            "endemic" => era >= 2 ? Fix64.Parse("0.27") : Fix64.Parse("0.30"),
            "epidemic" => era >= 2 ? Fix64.Parse("0.03") : Fix64.Zero,
            "starvation" => Fix64.Parse("0.15"), "exposure" => Fix64.Parse("0.15"),
            "injury" => Fix64.Parse("0.25"), "predators" => Fix64.Parse("0.05"),
            "violence" => Fix64.Parse("0.10"), _ => Fix64.Zero,
        };
    }

    private void RecordDeathCause(FigureState figure, HazardBreakdown hazards, int season)
    {
        Fix64 total = hazards.Total;
        if (total <= Fix64.Zero)
        {
            RecordDeath(figure, EconomyDeathCause.Endemic, hazards, season);
            return;
        }
        Pcg32 selection = Pcg32.ForStream(_seed, DeathCauseStream, (ulong)figure.Id, season);
        Fix64 target = selection.NextFix01() * total;
        if ((target -= hazards.Endemic) < Fix64.Zero) { RecordDeath(figure, EconomyDeathCause.Endemic, hazards, season); return; }
        if ((target -= hazards.Epidemic) < Fix64.Zero) { RecordDeath(figure, EconomyDeathCause.Epidemic, hazards, season); return; }
        if ((target -= hazards.Starvation + hazards.WinterShortfall) < Fix64.Zero) { RecordDeath(figure, EconomyDeathCause.Starvation, hazards, season); return; }
        if ((target -= hazards.Exposure) < Fix64.Zero) { RecordDeath(figure, EconomyDeathCause.Exposure, hazards, season); return; }
        if ((target -= hazards.Injury) < Fix64.Zero) { RecordDeath(figure, EconomyDeathCause.Injury, hazards, season); return; }
        if ((target -= hazards.Predators) < Fix64.Zero) { RecordDeath(figure, EconomyDeathCause.Predators, hazards, season); return; }
        if ((target -= hazards.Violence) < Fix64.Zero) { RecordDeath(figure, EconomyDeathCause.Violence, hazards, season); return; }
        if ((target -= hazards.NuclearFallout) < Fix64.Zero) { RecordDeath(figure, EconomyDeathCause.NuclearFallout, hazards, season); return; }
        RecordDeath(figure, EconomyDeathCause.Senescence, hazards, season);
    }

    private void RecordExpectedHazards(FigureState figure, HazardBreakdown hazards)
    {
        int ageBand = figure.Age < 14 ? 0 : figure.Age < 45 ? 1 : 2;
        RecordModernExpectedAgeBandHazardForDiagnostics(figure, ageBand, hazards);
        int offset = ageBand * DeathCauseCount;
        int exactAgeOffset = figure.Age * DeathCauseCount;
        _lastExpectedHazardsByCauseAndAgeBand[offset + (int)EconomyDeathCause.Endemic] += hazards.Endemic;
        _lastExpectedHazardsByCauseAndAgeBand[offset + (int)EconomyDeathCause.Epidemic] += hazards.Epidemic;
        _lastExpectedHazardsByCauseAndAgeBand[offset + (int)EconomyDeathCause.Starvation] += hazards.Starvation + hazards.WinterShortfall;
        _lastExpectedHazardsByCauseAndAgeBand[offset + (int)EconomyDeathCause.Exposure] += hazards.Exposure;
        _lastExpectedHazardsByCauseAndAgeBand[offset + (int)EconomyDeathCause.Injury] += hazards.Injury;
        _lastExpectedHazardsByCauseAndAgeBand[offset + (int)EconomyDeathCause.Predators] += hazards.Predators;
        _lastExpectedHazardsByCauseAndAgeBand[offset + (int)EconomyDeathCause.Violence] += hazards.Violence;
        _lastExpectedHazardsByCauseAndAgeBand[offset + (int)EconomyDeathCause.Senescence] += hazards.Senescence;
        _lastExpectedHazardsByExactAgeAndCause[exactAgeOffset + (int)EconomyDeathCause.Endemic] += hazards.Endemic;
        _lastExpectedHazardsByExactAgeAndCause[exactAgeOffset + (int)EconomyDeathCause.Epidemic] += hazards.Epidemic;
        _lastExpectedHazardsByExactAgeAndCause[exactAgeOffset + (int)EconomyDeathCause.Starvation] += hazards.Starvation + hazards.WinterShortfall;
        if (FiefHealthTraceEnabledForDiagnostics) RecordFiefExpectedHazardsForDiagnostics(figure, hazards);
        _lastExpectedWinterShortfallByExactAge[figure.Age] += hazards.WinterShortfall;
        _lastExpectedHazardsByExactAgeAndCause[exactAgeOffset + (int)EconomyDeathCause.Exposure] += hazards.Exposure;
        _lastExpectedHazardsByExactAgeAndCause[exactAgeOffset + (int)EconomyDeathCause.Injury] += hazards.Injury;
        _lastExpectedHazardsByExactAgeAndCause[exactAgeOffset + (int)EconomyDeathCause.Predators] += hazards.Predators;
        _lastExpectedHazardsByExactAgeAndCause[exactAgeOffset + (int)EconomyDeathCause.Violence] += hazards.Violence;
        _lastExpectedHazardsByExactAgeAndCause[exactAgeOffset + (int)EconomyDeathCause.Senescence] += hazards.Senescence;
        _lastExpectedNuclearFalloutHazardsByAgeBand[ageBand] += hazards.NuclearFallout;
        _lastExpectedNuclearFalloutHazardsByExactAge[figure.Age] += hazards.NuclearFallout;
    }

    private void RecordDeath(FigureState figure, EconomyDeathCause cause, HazardBreakdown hazards, int season)
    {
        if (FiefHealthTraceEnabledForDiagnostics) RecordFiefDeathForDiagnostics(figure, cause);
        RecordIT6IronKitRetired(figure.Civilization, figure.SettlementId, figure.Kit, Fix64.One, $"natural-death:{cause}");
        int band = figure.Age < 14 ? 0 : figure.Age < 45 ? 1 : 2;
        if (cause == EconomyDeathCause.NuclearFallout)
            _lastNuclearFalloutDeathsByAgeBand[band]++;
        else
        {
            _lastDeathsByCause[(int)cause]++;
            _lastDeathsByCauseAndAgeBand[band * DeathCauseCount + (int)cause]++;
        }
        bool[]? traceCivs = DeathStateTraceCivsForDiagnostics;
        if (traceCivs is not null && (uint)figure.Civilization < (uint)traceCivs.Length && traceCivs[figure.Civilization])
        {
            static string F(Fix64 value) => value.ToDoubleForDisplay().ToString("F3", CultureInfo.InvariantCulture);
            _deathStateTraces.Add(
                $"DEATH_STATE civ={figure.Civilization} settlement=s{figure.SettlementId} season={season} figure={figure.Id} age={figure.Age} sex={(figure.Female ? "female" : "male")} pregnant={figure.PregnancySeasons > 0} " +
                $"cause={cause} hazards(total/endemic/epidemic/starvation/winterShortfall/exposure/injury/predators/violence/senescence/nuclearFallout)=" +
                $"{F(hazards.Total)}/{F(hazards.Endemic)}/{F(hazards.Epidemic)}/{F(hazards.Starvation)}/{F(hazards.WinterShortfall)}/{F(hazards.Exposure)}/{F(hazards.Injury)}/{F(hazards.Predators)}/{F(hazards.Violence)}/{F(hazards.Senescence)}/{F(hazards.NuclearFallout)} " +
                $"state(health/hunger/rest/warmth/work/job/illness/wound/huntWork/huntInjuryHazard)=" +
                $"{F(figure.Health)}/{F(figure.Hunger)}/{F(figure.Rest)}/{F(figure.Warmth)}/{F(figure.WorkThisSeason)}/{figure.Job}/{figure.IllnessSeasons}/{figure.WoundSeasons}/{F(figure.HuntWorkThisSeason)}/{F(figure.HuntingInjuryHazard)} " +
                $"treated(disease/wound)={figure.DiseaseTreated}/{figure.WoundTreated}");
        }
        _lastDeathEvents.Add(new EconomyDeathEvent(
            figure.Id, figure.Civilization, figure.SettlementId, figure.Age, figure.Female,
            figure.PregnancySeasons, cause, hazards.Total, hazards.Endemic, hazards.Epidemic,
            hazards.Starvation + hazards.WinterShortfall, hazards.Exposure, hazards.Injury, hazards.Predators,
            hazards.Violence, hazards.Senescence, hazards.WinterShortfall, hazards.NuclearFallout));
    }

    private Fix64 FertilityMultiplier(int civ)
    {
        int era = CurrentEra(civ);
        if (ModernChain)
        {
            // Modern follows 09 §3.3's era row: Industry/E7 remains at 1.0 until this
            // civilization completes KEY-8, then E8 is 0.55. Keep this branch local to
            // Modern so earlier chapter checksums and fertility pacing remain unchanged.
            Fix64 modernEraMultiplier = era switch
            {
                0 => Fix64.One,
                1 => Fix64.Parse("1.15"),
                2 => Fix64.Parse("1.3"),
                3 => Fix64.Parse("1.25"),
                4 => Fix64.Parse("1.2"),
                5 or 6 => Fix64.Parse("1.1"),
                _ => Fix64.One,
            };
            if (Done(civ, "KEY-8")) modernEraMultiplier = Fix64.Parse("0.55");
            return modernEraMultiplier * Profile(civ).Fertility;
        }

        Fix64 eraMultiplier = era switch { 0 => Fix64.One, 1 => Fix64.Parse("1.15"), _ => Fix64.Parse("1.3") };
        return eraMultiplier * Profile(civ).Fertility;
    }

    // Grower fertility 1.12 to 1.03 and food capacity 1.11 to 1.03, Sage fertility 1.05 to 1.0 and adult mortality 0.95 to 1.0 (docs/MVP/28 §14): with Firsts paying
    // nothing, the Grower's extra towns won 36% of free-for-alls on 288 appearances; with the slower E0-E3 pacing of §16 and the defense projects at their derived
    // cost, 1.03 gives every archetype 21.9 to 28.5% on 288 appearances (1.06 gave Grower 34.0%, 1.0 gave 20.8%).
    // The Warlord's adult mortality is ×1.0, not 07's ×1.3: the balance model had no war and stood war deaths in with
    // mortality; since M5 raids and assaults kill fighters in the simulation itself (docs/MVP/14 §17).
    // Fief A5 fit removes Builder's 5% food-capacity edge at the longer Fief horizon; preserve the earlier-era value.
    private ArchetypeProfile Profile(int civ) => _archetypes[civ] switch
    {
        EconomyArchetype.Grower => new ArchetypeProfile(GrowerFertilityMultiplierForDiagnostics ?? Fix64.Parse("1.03"), Fix64.Parse("1.03"), Fix64.One, Fix64.Zero),
        EconomyArchetype.Builder => new ArchetypeProfile(BuilderFertilityMultiplierForDiagnostics ?? Fix64.Parse("1.00"), FiefChain ? Fix64.One : Fix64.Parse("1.05"), Fix64.One, Fix64.Parse("-0.02")),
        EconomyArchetype.Wanderer => new ArchetypeProfile(Fix64.One, Fix64.One, Fix64.One, Fix64.Zero),
        EconomyArchetype.Warlord => new ArchetypeProfile(Fix64.One, Fix64.One, Fix64.One, Fix64.Zero),
        EconomyArchetype.Sage => new ArchetypeProfile(Fix64.One, Fix64.One, Fix64.One, Fix64.Zero),
        _ => new ArchetypeProfile(Fix64.One, Fix64.One, Fix64.One, Fix64.Zero),
    };

    private static bool IsChild(FigureState figure) => figure.Age < 14;

    private int CurrentEra(int civ)
    {
        int era = 0;
        for (int i = 0; i < _content.Projects.Length; i++)
        {
            EconomyProject project = _content.Projects[i];
            if (_completedProjects[civ][project.Index] && project.EnterEra > era)
                era = project.EnterEra;
        }
        return Math.Min(era, MaxEra);
    }

    private static Fix64 WinterMultiplier(int era)
        => WinterMultipliers[Math.Clamp(era, 0, WinterMultipliers.Length - 1)];

    private void TryFission(SettlementState parent, int season)
    {
        if (_holdSettlements) return;
        if (ShouldPreserveCityTown(parent)) { parent.FissionPending = false; return; }
        if (parent.FissionPending || parent.Fissions > 0 && season - parent.LastFissionSeason < 4) return;
        // Free Folk (refugee camps, seceded towns, Tin Folk) grow to their cap but do not bud: a daughter would join the
        // civilization whose id the camp still carries (docs/MVP/22 §6.4).
        if (IsFreeFolk(parent)) return;
        int population = Population(parent.Id);
        Fix64 foodCap = FoodCap(parent);
        // A Market town is food-bound: it buds at 85% of min(FoodCap, GroupCap), not of its housing (07d R2).
        Fix64 effectiveCap = IsMarketTown(parent) ? Fix64.Min(foodCap, GroupCap(parent))
            : Fix64.Min(foodCap, Fix64.Min(HousingCap(parent), GroupCap(parent)));
        effectiveCap = Fix64.Min(effectiveCap, WaterCap(parent)); // Iron chapter, after the civilization's own KEY-4; otherwise no limit
        // Below C 35 volunteers leave sooner: the trigger drops to 75% (docs/MVP/22 §8.3).
        Fix64 trigger = CohesionLive(parent) && CohesionPoints(parent.Cohesion) < _civic.FissionBelow ? _civic.FissionTrigger : Fix64.Parse("0.85");
        bool capPressure = Fix64.FromInt(population) >= effectiveCap * trigger * FissionScaleOf(parent.Civilization, parent.Id);
        // Live fission follows the settlement's current world-derived FoodCap. Lean-season
        // project effects set the share of that capacity available in winter, then actual
        // winter security scales the threshold as described in §09 §7.2.
        Fix64 leanFoodCapacity = foodCap * LeanFoodShare(parent.Civilization);
        bool lateWinterPressure = season % 4 == 3 &&
            Fix64.FromInt(population) >= leanFoodCapacity * Fix64.Clamp(parent.LateWinterFoodShare, Fix64.Zero, Fix64.One);
        if ((!capPressure && !lateWinterPressure) ||
            Fix64.FromInt(population) * DaughterShare < MinimumDaughterPopulation) return;
        parent.FissionPending = true;
    }

    /// <summary>Keep a viable Temple-bound Town intact until it can become a City (07d F4); hunger and low Cohesion still split it.</summary>
    private bool ShouldPreserveCityTown(SettlementState settlement)
    {
        // The Palace site keeps its people once it is a Town, whether or not its Temple is under way: capitals that split
        // while waiting for BEL-06 rarely reached 90 by the chapter end (07d, B17 City share, 2026-11-01).
        if (settlement.Civic is not { } civic || civic.Tier < (byte)SettlementTier.Town ||
            PalaceSite(settlement.Civilization) != settlement.Id) return false;
        Fix64 cityPopulation = Fix64.FromInt(_civic.CityMinPop);
        return FoodCap(settlement) >= cityPopulation && HousingCap(settlement) >= cityPopulation &&
            settlement.FoodSecurity >= Fix64.Parse("0.8") &&
            CohesionLive(settlement) && CohesionPoints(settlement.Cohesion) >= _civic.FissionBelow;
    }

    /// <summary>
    /// Keep a Strategist's early frontier Found from splitting a leading City-growth settlement before it reaches Town.
    /// The rank and capacity checks are own-state only; they cover a healthy Market-bound village such as a future City site.
    /// </summary>
    internal bool ShouldProtectStrategistFoundDonor(int settlementIndex, Fix64 foundShare)
    {
        if (unchecked((uint)settlementIndex) >= unchecked((uint)_settlements.Count)) return false;
        SettlementState settlement = _settlements[settlementIndex];
        int population = Population(settlement.Id);
        int daughterPopulation = (Fix64.FromInt(population) * foundShare).RoundToInt();
        return ShouldProtectFoundingCityProspect(
            cityTrack: IsCityTrack(settlement),
            capacity: CityProspectCapacity(settlement),
            minimumCapacity: Fix64.FromRatio(_civic.CityMinPop, 2),
            healthy: settlement.FoodSecurity >= Fix64.FromRatio(8, 10) && CohesionLive(settlement) &&
                CohesionPoints(settlement.Cohesion) >= _civic.FissionBelow,
            capacityRank: CityProspectRank(settlement),
            remainingPopulation: population - daughterPopulation,
            cityMinPop: _civic.CityMinPop);
    }

    internal static bool ShouldProtectFoundingCityProspect(bool cityTrack, Fix64 capacity, Fix64 minimumCapacity,
        bool healthy, int capacityRank, int remainingPopulation, int cityMinPop)
        => cityTrack && capacity >= minimumCapacity && healthy && capacityRank < 3 && remainingPopulation < cityMinPop;

    private int CityProspectRank(SettlementState settlement)
    {
        Fix64 capacity = CityProspectCapacity(settlement);
        Fix64 minimumCapacity = Fix64.FromRatio(_civic.CityMinPop, 2);
        int higherRanked = 0;
        for (int i = 0; i < _settlements.Count; i++)
        {
            if (i == settlement.Id) continue;
            SettlementState other = _settlements[i];
            if (other.Civilization != settlement.Civilization || !IsCityTrack(other) ||
                other.FoodSecurity < Fix64.FromRatio(8, 10) || !CohesionLive(other) ||
                CohesionPoints(other.Cohesion) < _civic.FissionBelow || CityProspectCapacity(other) < minimumCapacity) continue;
            Fix64 otherCapacity = CityProspectCapacity(other);
            if (otherCapacity > capacity || otherCapacity == capacity && other.Id < settlement.Id) higherRanked++;
        }
        return higherRanked;
    }

    private bool IsCityTrack(SettlementState settlement)
    {
        if (settlement.Civic is not { } civic || Population(settlement.Id) <= 0) return false;
        return civic.Tier >= (byte)SettlementTier.Town || civic.Markets > 0 ||
            civic.BuildKind is CivicBuild.Market or CivicBuild.Temple || civic.Temples > 0;
    }

    private Fix64 CityProspectCapacity(SettlementState settlement)
        => Fix64.Min(FoodCap(settlement), HousingCap(settlement));

    private Fix64 LeanFoodCapacity(SettlementState settlement)
    {
        return FoodCap(settlement) * LeanFoodShare(settlement.Civilization);
    }

    private Fix64 LeanFoodShare(int civ)
    {
        Fix64 leanShare = Fix64.Parse("0.77") + Profile(civ).LeanShareAdjustment;
        foreach (EconomyCapCalibration effect in EconomyBalanceCalibration.E0ToE2FoodAndLeanCaps)
        {
            if (!HasProject(civ, effect.ProjectId)) continue;
            leanShare *= effect.LeanMultiplier;
        }
        return Fix64.Min(Fix64.One, leanShare);
    }

    private void ResolvePendingFissions(int season)
    {
        _ironFissionFuelScoreGeneration = unchecked(_ironFissionFuelScoreGeneration + 1);
        if (_ironFissionFuelScoreGeneration == 0)
        {
            _ironFissionFuelScores.Clear();
            _ironFissionFuelScoreGeneration = 1;
        }
        for (int s = 0; s < _settlements.Count; s++)
        {
            SettlementState parent = _settlements[s];
            if (!parent.FissionPending) continue;
            if (parent.Civilization == _deferredFissionCivForDiagnostics &&
                parent.Id == _deferredFissionSettlementForDiagnostics &&
                season < _deferredFissionUntilSeasonForDiagnostics) continue;
            FissionSiteDiagnostics? diagnostics = FissionSiteDiagnosticsForDiagnostics;
            int population = Population(parent.Id);
            string cohortSummary = diagnostics is null ? string.Empty : FissionCohortSummary(parent);
            string daughterCohortSummary = string.Empty;
            void Record(string result, int site = -1, int daughterCount = 0)
            {
                if (diagnostics is null) return;
                diagnostics.RecordResolution(parent.Civilization,
                    $"FISSION_RESOLUTION civ={parent.Civilization} parent=s{parent.Id} season={season} population={population} " +
                    $"daughterCount={daughterCount} selectedSite={site} {cohortSummary} {daughterCohortSummary} result={result}");
            }
            if (ShouldPreserveCityTown(parent)) { parent.FissionPending = false; Record("cancelled:preserveCityTown"); continue; }
            if (parent.Fissions > 0 && season - parent.LastFissionSeason < 4)
            { parent.FissionPending = false; Record("cancelled:cooldown"); continue; }
            if (Fix64.FromInt(population) * DaughterShare < MinimumDaughterPopulation)
            { parent.FissionPending = false; Record("cancelled:belowMinimumDaughterPopulation"); continue; }
            int daughterCount = (Fix64.FromInt(population) * DaughterShare).RoundToInt();
            if (daughterCount >= population) daughterCount = population - 1;
            if (daughterCount < 6) { parent.FissionPending = false; Record("cancelled:belowSixDaughterMembers", daughterCount: daughterCount); continue; }
            int site = ChooseFissionSite(parent, season, reuseIronFuelScores: true);
            if (site < 0) { Record("noSite:pendingRetained", daughterCount: daughterCount); continue; }
            if (SiteAdvisor is not null && SiteAdvisor.VoyageLost(parent.Civilization, parent.SiteTile, site, season))
            { parent.FissionPending = false; Record("cancelled:voyageLost", site, daughterCount); continue; }
            FissionCohortSample cohort = SelectFissionCohort(parent, daughterCount, season, FissionStream);
            if (diagnostics is not null && cohort.Success)
                daughterCohortSummary = FissionSelectedCohortSummary(parent, cohort.DaughterFigures);
            if (FissionOperatingFoodMarginTraceEnabled && AppliesToFissionOperatingFoodMarginDiagnostic(parent.Civilization))
                RecordFissionOperatingFoodMargin(parent, site, season, daughterCount, cohort);
            if (!cohort.Success)
            {
                parent.FissionPending = false;
                Record($"cancelled:{cohort.Result}", site, daughterCount);
                continue;
            }
            SettlementState? daughter = SplitSettlement(parent, site, daughterCount, season, cohort.DaughterFigures, out string cohortResult);
            if (daughter is not null && PreE3FissionThresholdOverrideFirstGenerationDaughtersOnlyForDiagnostics &&
                parent.Id == parent.Civilization)
                _firstGenerationDaughterSettlementIdsForDiagnostics.Add(daughter.Id);
            if (daughter is null) parent.FissionPending = false;
            Record(daughter is null ? $"cancelled:{cohortResult};sample={cohort.Result}" :
                $"splitSuccess:daughter=s{daughter.Id};{cohortResult};sample={cohort.Result}", site, daughterCount);
        }
    }

    private string FissionCohortSummary(SettlementState parent)
    {
        int children = 0, adultWomen = 0, adultMen = 0, elders = 0, skilledAdults = 0;
        int lastSeasonToolWorkers = 0, ironKitHolders = 0, activeIronKitWorkers = 0;
        foreach (FigureState figure in Residents(parent.Id))
        {
            if (figure.WorkedWithToolLastSeason && figure.Age >= 14) lastSeasonToolWorkers++;
            if (figure.Kit is 11 or 12) ironKitHolders++;
            if (figure.WorkedWithToolLastSeason && figure.Age >= 14 && figure.Kit is 11 or 12) activeIronKitWorkers++;
            if (figure.Age < 14) children++;
            else if (figure.Age < 45)
            {
                if (figure.Female) adultWomen++; else adultMen++;
                if (IsSkilled(figure)) skilledAdults++;
            }
            else elders++;
        }
        return $"cohort(children={children},adultWomen14to44={adultWomen},adultMen14to44={adultMen},elders45plus={elders},skilledAdults14to44={skilledAdults},lastSeasonToolWorkers={lastSeasonToolWorkers},ironKitHolders={ironKitHolders},activeIronKitWorkers={activeIronKitWorkers})";
    }

    private string FissionSelectedCohortSummary(SettlementState parent, bool[] selectedFigures)
    {
        int children = 0, adultWomen = 0, adultMen = 0, elders = 0;
        int lastSeasonToolWorkers = 0, ironKitHolders = 0, activeIronKitWorkers = 0;
        foreach (FigureState figure in Residents(parent.Id))
        {
            int i = figure.Index;
            if (!selectedFigures[i]) continue;
            if (figure.WorkedWithToolLastSeason && figure.Age >= 14) lastSeasonToolWorkers++;
            if (figure.Kit is 11 or 12) ironKitHolders++;
            if (figure.WorkedWithToolLastSeason && figure.Age >= 14 && figure.Kit is 11 or 12) activeIronKitWorkers++;
            if (figure.Age < 14) children++;
            else if (figure.Age < 45)
            {
                if (figure.Female) adultWomen++; else adultMen++;
            }
            else elders++;
        }
        return $"daughterSample(children={children},adultWomen14to44={adultWomen},adultMen14to44={adultMen},elders45plus={elders},lastSeasonToolWorkers={lastSeasonToolWorkers},ironKitHolders={ironKitHolders},activeIronKitWorkers={activeIronKitWorkers})";
    }

    private FissionCohortSample SelectFissionCohort(SettlementState parent, int daughterCount, int season, ulong stream)
    {
        var candidates = new List<FissionFigureCandidate>();
        foreach (FigureState figure in Residents(parent.Id))
        {
            candidates.Add(new FissionFigureCandidate(figure.Index, figure.Id, figure.Age, figure.Female, IsSkilled(figure),
                figure.Kit, figure.WorkedWithToolLastSeason));
        }
        return FissionCohortSampler.Select(_seed, stream, parent.Id, season, _figures.Count,
            daughterCount, candidates, IronFissionCoveragePreservingForDiagnostics);
    }

    private bool AppliesToFissionOperatingFoodMarginDiagnostic(int civ)
    {
        int[]? civs = FissionOperatingFoodMarginCivsForDiagnostics;
        if (civs is null || civs.Length == 0) return false;
        for (int i = 0; i < civs.Length; i++) if (civs[i] == civ) return true;
        return false;
    }

    private void RecordFissionOperatingFoodMargin(SettlementState parent, int daughterSite, int season,
        int daughterCount, FissionCohortSample cohort)
    {
        if (!cohort.Success) return;
        int parentCount = Population(parent.Id) - daughterCount;
        SettlementState projectedParent = ProjectFissionSettlement(parent, parent.SiteTile, daughter: false);
        SettlementState projectedDaughter = ProjectFissionSettlement(parent, daughterSite, daughter: true);
        FissionOperatingStats parentStats = FissionOperatingStatsFor(parent, cohort.DaughterFigures,
            inDaughter: false, parentCount);
        FissionOperatingStats daughterStats = FissionOperatingStatsFor(parent, cohort.DaughterFigures,
            inDaughter: true, daughterCount);
        bool hasRecentYield = _foodWorkAttribution.TryGetValue(parent.Id, out FoodWorkAttribution recent) &&
            recent.FoodWorkAssigned > Fix64.Zero && recent.EffectiveCapacity > Fix64.Zero;
        Fix64 recentFoodYield = hasRecentYield
            ? recent.ForageYield + recent.MeatYield + recent.FishYield + recent.WeirFishYield + recent.GrainYield + recent.OrchardFruitYield
            : Fix64.Zero;
        Fix64 yieldPerWork = hasRecentYield ? recentFoodYield / recent.FoodWorkAssigned : Fix64.Zero;
        Fix64 foodWorkShare = hasRecentYield
            ? Fix64.Clamp(recent.FoodWorkAssigned / recent.EffectiveCapacity, Fix64.Zero, Fix64.One)
            : Fix64.Zero;
        Fix64 parentAnnualSustainable = SustainableFoodIncome(projectedParent, out _, out _, out _, out _, out _);
        Fix64 daughterAnnualSustainable = SustainableFoodIncome(projectedDaughter, out _, out _, out _, out _, out _);
        Fix64 parentQuarterOutput = FissionCohortSampler.EstimatedQuarterFoodOutput(
            parentStats.AdultWork, yieldPerWork, foodWorkShare, parentAnnualSustainable);
        Fix64 daughterQuarterOutput = FissionCohortSampler.EstimatedQuarterFoodOutput(
            daughterStats.AdultWork, yieldPerWork, foodWorkShare, daughterAnnualSustainable);
        Fix64 parentFourSeasonNeed = FourSeasonSelectedFoodNeed(projectedParent, parent.Id, cohort.DaughterFigures,
            inDaughter: false, parentCount, season);
        Fix64 daughterFourSeasonNeed = FourSeasonSelectedFoodNeed(projectedDaughter, parent.Id, cohort.DaughterFigures,
            inDaughter: true, daughterCount, season);
        Fix64 parentAnnualNeedPerPerson = parentFourSeasonNeed / Fix64.FromInt(Math.Max(1, parentCount));
        Fix64 daughterAnnualNeedPerPerson = daughterFourSeasonNeed / Fix64.FromInt(Math.Max(1, daughterCount));
        Fix64 parentSustainableCapacity = parentAnnualNeedPerPerson <= Fix64.Zero
            ? Fix64.Zero : parentAnnualSustainable / parentAnnualNeedPerPerson;
        Fix64 daughterSustainableCapacity = daughterAnnualNeedPerPerson <= Fix64.Zero
            ? Fix64.Zero : daughterAnnualSustainable / daughterAnnualNeedPerPerson;
        Fix64 parentMargin = FoodStores(projectedParent) + parentQuarterOutput * Fix64.FromInt(4) - parentFourSeasonNeed;
        Fix64 daughterMargin = FoodStores(projectedDaughter) + daughterQuarterOutput * Fix64.FromInt(4) - daughterFourSeasonNeed;

        static string F(Fix64 value) => value.ToDoubleForDisplay().ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        string yield = hasRecentYield ? F(yieldPerWork) : "unavailable";
        string workShare = hasRecentYield ? F(foodWorkShare) : "unavailable";
        _fissionOperatingFoodMarginTraces.Add(
            $"FISSION_OPERATING_FOOD_MARGIN civ={parent.Civilization} parent=s{parent.Id} daughterSite={daughterSite} season={season} horizon=4 " +
            $"recentYieldPerFoodWork={yield} observedFoodWorkShare={workShare} yieldBasis={(hasRecentYield ? "last-season-total-food-yield/divided-by-assigned-food-work;average-not-marginal" : "unavailable-no-attribution-row")} " +
            $"parent[pop={parentStats.Population} children={parentStats.Children} adults={parentStats.Adults} elders={parentStats.Elders} stores={F(FoodStores(projectedParent))} fourSeasonNeed={F(parentFourSeasonNeed)} adultWork={F(parentStats.AdultWork)} localSustainableAnnual={F(parentAnnualSustainable)} localSustainableCapacity={F(parentSustainableCapacity)} estimatedQuarterOutput={F(parentQuarterOutput)} margin4={F(parentMargin)}] " +
            $"daughter[pop={daughterStats.Population} children={daughterStats.Children} adults={daughterStats.Adults} elders={daughterStats.Elders} stores={F(FoodStores(projectedDaughter))} fourSeasonNeed={F(daughterFourSeasonNeed)} adultWork={F(daughterStats.AdultWork)} localSustainableAnnual={F(daughterAnnualSustainable)} localSustainableCapacity={F(daughterSustainableCapacity)} estimatedQuarterOutput={F(daughterQuarterOutput)} margin4={F(daughterMargin)}] " +
            "assumptions=constant_recent_average_yield_per_work_and_work_share_four_seasons;output_capped_at_local_sustainable_income_per_quarter;no_births_deaths_spoilage_harsh_winter_or_seasonal_yield_adjustment");
    }

    private SettlementState ProjectFissionSettlement(SettlementState parent, int site, bool daughter)
    {
        var projected = NewSettlement(parent.Civilization, site);
        projected.FireLit = parent.FireLit;
        projected.FoodSecurity = daughter ? Fix64.One : parent.FoodSecurity;
        projected.UnderInvestment = parent.UnderInvestment;
        projected.Civic = daughter ? null : parent.Civic;
        if (!daughter)
        {
            Array.Copy(parent.Structures, projected.Structures, parent.Structures.Length);
            projected.FieldTiles.AddRange(parent.FieldTiles);
            projected.OrchardPlots.AddRange(parent.OrchardPlots);
        }
        for (int good = 0; good < parent.Stores.Length; good++)
        {
            Fix64 amount = parent.Stores[good];
            Fix64 transfer = FissionCohortSampler.StoreTransfer(amount, ToolDurability(parent, (Good)good));
            projected.Stores[good] = daughter ? transfer : amount - transfer;
        }
        Fix64 smallStockTransfer = parent.DomesticSmallStock * Fix64.FromRatio(2, 5);
        Fix64 cattleTransfer = parent.DomesticCattle * Fix64.FromRatio(2, 5);
        Fix64 pigTransfer = parent.DomesticPigs * Fix64.FromRatio(2, 5);
        projected.DomesticSmallStock = daughter ? smallStockTransfer : parent.DomesticSmallStock - smallStockTransfer;
        projected.DomesticCattle = daughter ? cattleTransfer : parent.DomesticCattle - cattleTransfer;
        projected.DomesticPigs = daughter ? pigTransfer : parent.DomesticPigs - pigTransfer;
        if (daughter && (projected.DomesticSmallStock > Fix64.Zero || projected.DomesticCattle + projected.DomesticPigs > Fix64.Zero))
        {
            int smallPastures = (projected.DomesticSmallStock / Fix64.FromInt(6)).FloorToInt();
            if (Fix64.FromInt(smallPastures * 6) < projected.DomesticSmallStock) smallPastures++;
            int largePastures = ((projected.DomesticCattle + projected.DomesticPigs) / Fix64.FromInt(2)).FloorToInt();
            if (Fix64.FromInt(largePastures * 2) < projected.DomesticCattle + projected.DomesticPigs) largePastures++;
            projected.Structures[(int)Structure.Pasture] = Math.Max(1, Math.Max(smallPastures, largePastures));
        }
        if (parent.Metal is { } parentMetal)
        {
            projected.Metal = new MetalState();
            for (int good = 0; good < parentMetal.Goods.Length; good++)
            {
                Fix64 transfer = parentMetal.Goods[good] * Fix64.FromRatio(2, 5);
                projected.Metal.Goods[good] = daughter ? transfer : parentMetal.Goods[good] - transfer;
            }
        }
        return projected;
    }

    private readonly record struct FissionOperatingStats(int Population, int Children, int Adults, int Elders, Fix64 AdultWork);

    private FissionOperatingStats FissionOperatingStatsFor(SettlementState parent,
        bool[] daughterFigures, bool inDaughter, int population)
    {
        int children = 0, adults = 0, elders = 0;
        Fix64 adultWork = Fix64.Zero;
        foreach (FigureState figure in Residents(parent.Id))
        {
            int i = figure.Index;
            if (daughterFigures[i] != inDaughter) continue;
            if (figure.Age < 14) children++;
            else if (figure.Age < 45)
            {
                adults++;
                adultWork += Fix64.Max(Fix64.Zero,
                    WorkCapacity(figure) - figure.CareWorkThisSeason - figure.FireWorkThisSeason);
            }
            else elders++;
        }
        return new FissionOperatingStats(population, children, adults, elders, adultWork);
    }

    private Fix64 FourSeasonSelectedFoodNeed(SettlementState projected, int sourceParentId,
        bool[] daughterFigures, bool inDaughter, int population, int startSeason)
    {
        Fix64 total = Fix64.Zero;
        for (int offset = 0; offset < 4; offset++)
            total += SelectedCohortFoodNeed(projected, sourceParentId, daughterFigures, inDaughter, population,
                winter: (startSeason + offset) % 4 == 3);
        return total;
    }

    private Fix64 SelectedCohortFoodNeed(SettlementState projected, int sourceParentId,
        bool[] daughterFigures, bool inDaughter, int population, bool winter)
    {
        Fix64 total = Fix64.Zero;
        ClimateBand climate = (ClimateBand)_world.Tile(projected.SiteTile).ClimateId;
        int requiredWarmth = WarmthRequirement(climate, winter);
        int warmthOrdinal = 0;
        foreach (FigureState figure in Residents(sourceParentId))
        {
            int i = figure.Index;
            if (daughterFigures[i] != inDaughter) continue;
            Fix64 need = figure.Age < 14 ? Fix64.Parse("0.6") : figure.Age >= 45 ? Fix64.Parse("0.8") : Fix64.One;
            if (requiredWarmth > FigureWarmthTier(projected, figure, population, warmthOrdinal)) need *= Fix64.Parse("1.15");
            total += need;
            warmthOrdinal++;
        }
        return total;
    }

    /// <summary>
    /// Splits <paramref name="daughterCount"/> people off <paramref name="parent"/> into a new settlement on <paramref name="site"/>
    /// (docs/MVP/09 §7.1): a cross-section drawn on <paramref name="stream"/> keyed by the parent and season, with a woman of
    /// childbearing age and an elder or skilled adult, 40% of the stores and herds. Records the parent's fission and returns the
    /// daughter, or null (nothing changed) when the cohort lacks the two representatives or six people.
    /// </summary>
    private SettlementState? SplitSettlement(SettlementState parent, int site, int daughterCount, int season, bool[] selected,
        out string cohortResult)
    {
        int existingSite = SettlementAtSite(site);
        SettlementState daughter;
        if (existingSite >= 0)
        {
            int abandonedSite = FindAbandonedSettlement(parent.Civilization, site);
            if (abandonedSite != existingSite)
            {
                cohortResult = "siteAlreadySettled";
                return null;
            }
            daughter = _settlements[existingSite];
            // Keep the site's surviving land, buildings and stock, while giving its new community a fresh start.
            daughter.Fissions = 0;
            daughter.LastFissionSeason = season;
            daughter.FissionPending = false;
            daughter.UnderInvestment = false;
            daughter.FoodSecurity = Fix64.One;
            daughter.LastSeasonFoodStoresBeforeConsumption = Fix64.Zero;
            daughter.LateWinterForecast = Fix64.One;
            daughter.LateWinterFoodShare = Fix64.One;
            daughter.FarmWorkThisYear = Fix64.Zero;
            SetBothCohesions(daughter, Fix64.One);
            daughter.LastIronHolderShareSeason = -1000;
            daughter.UnattendedFireTicks = 0;
            daughter.LedgerValid = false;
            Array.Clear(daughter.LedgerStartStores);
            Array.Clear(daughter.LedgerGathered);
            Array.Clear(daughter.LedgerAssigned);
            Array.Clear(daughter.LedgerApplied);
            Array.Clear(daughter.LedgerRequested);
            Array.Clear(daughter.LedgerHarvested);
            Array.Clear(daughter.LedgerOutput);
            Array.Clear(daughter.LedgerEatenByGood);
            Array.Clear(daughter.LedgerHazard);
            daughter.LedgerStart = daughter.LedgerBeforeEat = daughter.LedgerNeed = daughter.LedgerEaten =
                daughter.LedgerAfterSpoil = daughter.LedgerEnd = daughter.LedgerCapacity = daughter.LedgerPlannable =
                daughter.LedgerFoodWork = daughter.LedgerBuildWork = daughter.LedgerMaterialWork = daughter.LedgerHerdWork =
                daughter.LedgerCivicWork = Fix64.Zero;
            daughter.LedgerFoodShareRule = 0;
            if (daughter.Civic is { } civic)
            {
                civic.Tier = 0;
                civic.DemoteSeasons = 0;
                civic.WorkMult = Fix64.One;
                civic.FoodValueMult = Fix64.One;
                civic.BakeryShare = Fix64.Zero;
                civic.LowSeasons = 0;
                civic.RaidedSeason = -1000;
                civic.ConqueredTerm = 0;
                civic.DeathsThisYear = civic.DeathsLastYear = civic.PeopleLastYear = 0;
                civic.Target = -1;
            }
        }
        else
        {
            daughter = NewSettlement(parent.Civilization, site);
            _settlements.Add(daughter);
            IndexSettlementSite(daughter);
        }
        daughter.LastFissionSeason = season;
        if (IronHubFuelSharingEnabled) daughter.LastIronHolderShareSeason = season;
        if (CivilizationHasPhysicalDefensePlan(parent.Civilization))
            daughter.BuildTarget = Structure.Palisade;
        List<FigureState> parentResidents = Residents(parent.Id);
        List<FigureState> daughterResidents = Residents(daughter.Id);
        int originalResidents = parentResidents.Count;
        int parentWrite = 0;
        bool movedAny = false;
        FigureState? founder = null; // the oldest adult who leaves leads the new settlement (docs/MVP/40 §3)
        for (int residentIndex = 0; residentIndex < originalResidents; residentIndex++)
        {
            FigureState figure = parentResidents[residentIndex];
            if (!selected[figure.Index])
            {
                parentResidents[parentWrite++] = figure;
                continue;
            }
            RecordIT6KitRelocation(parent.Id, daughter.Id, figure.Kit, Fix64.One);
            if (figure.Age is >= 14 and < 60 && (founder is null || figure.Age > founder.Age)) founder = figure;
            figure.SettlementId = daughter.Id;
            figure.Camp = -1;
            figure.Role = 0;
            if (daughterResidents.Count == 0 || daughterResidents[^1].Id < figure.Id)
                daughterResidents.Add(figure);
            else
                AddResident(figure, daughter.Id);
            movedAny = true;
        }
        if (parentWrite < parentResidents.Count) parentResidents.RemoveRange(parentWrite, parentResidents.Count - parentWrite);
        if (founder is not null) LegendDeedObserver?.Invoke(founder.Id, 2, CivSim.Sim.Legends.LegendSystem.FounderPoints, daughter.Id); // scored at once: no queue to lose across a save
        if (movedAny)
        {
            InvalidateResidentDerived(parent.Id);
            InvalidateResidentDerived(daughter.Id);
        }
        SplitMetal(parent, daughter);
        for (int good = 0; good < parent.Stores.Length; good++)
        {
            Good item = (Good)good;
            Fix64 quantity = parent.Stores[good];
            // Durable tools move as whole units. A fractional recipe batch stays with
            // the parent until it can form a usable tool; each band keeps a whole unit.
            Fix64 transfer = FissionCohortSampler.StoreTransfer(quantity, ToolDurability(parent, item));

            if (transfer <= Fix64.Zero) continue;
            parent.Stores[good] -= transfer;
            daughter.Stores[good] += transfer;
            Fix64 durability = ToolDurability(parent, item);
            Fix64 retainedCapacity = (quantity - transfer) * durability;
            Fix64 toolTransfer = Fix64.Clamp(parent.ToolRemainingWork[good] - retainedCapacity,
                Fix64.Zero, transfer * durability);
            parent.ToolRemainingWork[good] -= toolTransfer;
            daughter.ToolRemainingWork[good] += toolTransfer;
        }
        Fix64 surfaceOchreTransfer = parent.SurfaceOchre * Fix64.FromRatio(2, 5);
        parent.SurfaceOchre -= surfaceOchreTransfer;
        daughter.SurfaceOchre += surfaceOchreTransfer;
        TransferDomesticHerds(parent, daughter);
        parent.Fissions++;
        parent.LastFissionSeason = season;
        parent.FissionPending = false;
        AdjustBothCohesions(parent, -Fix64.Parse("0.05"));
        daughter.FireLit = parent.FireLit;
        parent.FireKeeperId = FindFireKeeper(parent);
        daughter.FireKeeperId = daughter.FireLit ? FindFireKeeper(daughter) : -1;
        RebuildWeirOwnership();
        cohortResult = "selectedRequiredWomanAndElderOrSkilledAdult";
        return daughter;
    }

    private bool CivilizationHasPhysicalDefensePlan(int civilization)
    {
        foreach (SettlementState settlement in _settlements)
        {
            if (settlement.Civilization != civilization) continue;
            if (HasPhysicalDefense(settlement) || IsPhysicalDefense(settlement.BuildTarget)) return true;
        }
        return false;
    }

    private static bool IsSkilled(FigureState figure)
    {
        foreach (byte level in figure.SkillLevels)
            if (level > 0) return true;
        return false;
    }

    private static void TransferDomesticHerds(SettlementState parent, SettlementState daughter)
    {
        Fix64 small = parent.DomesticSmallStock * Fix64.FromRatio(2, 5);
        Fix64 cattle = parent.DomesticCattle * Fix64.FromRatio(2, 5);
        Fix64 pigs = parent.DomesticPigs * Fix64.FromRatio(2, 5);
        parent.DomesticSmallStock -= small; daughter.DomesticSmallStock += small;
        parent.DomesticCattle -= cattle; daughter.DomesticCattle += cattle;
        parent.DomesticPigs -= pigs; daughter.DomesticPigs += pigs;
        Fix64 daughterLargeAnimals = daughter.DomesticCattle + daughter.DomesticPigs;
        if (daughter.DomesticSmallStock > Fix64.Zero || daughterLargeAnimals > Fix64.Zero)
        {
            int smallPastures = (daughter.DomesticSmallStock / Fix64.FromInt(6)).FloorToInt();
            if (Fix64.FromInt(smallPastures * 6) < daughter.DomesticSmallStock) smallPastures++;
            int largePastures = (daughterLargeAnimals / Fix64.FromInt(2)).FloorToInt();
            if (Fix64.FromInt(largePastures * 2) < daughterLargeAnimals) largePastures++;
            // A fission may reuse an abandoned site whose buildings and herds survived. Keep its
            // pasture capacity and add enough for the combined retained and transferred herds.
            int requiredPastures = Math.Max(1, Math.Max(smallPastures, largePastures));
            daughter.Structures[(int)Structure.Pasture] = Math.Max(
                daughter.Structures[(int)Structure.Pasture], requiredPastures);
        }
    }

    private void MoveFigure(long figureId, int settlementId)
    {
        int index = FigureIndex(figureId);
        if (index >= 0) MoveResident(_figures[index], settlementId);
    }

    private int ChooseFissionSite(SettlementState parent, int season, int previewBeaconTile = -1, int replacedBeaconIndex = -1,
        bool recordDiagnostics = true, bool reuseIronFuelScores = false)
    {
        int[] populations = FillSettlementPopulationScratch();
        int best = -1;
        Fix64 bestScore = Fix64.MinValue;
        int bestAbandonedSite = -1;
        Fix64 bestAbandonedScore = Fix64.MinValue;
        int bestAbandonedFuelSite = -1;
        Fix64 bestAbandonedFuelScore = Fix64.MinValue;
        Fix64 bestAbandonedRawFood = Fix64.Zero, bestAbandonedMultiplier = Fix64.Zero, bestAbandonedFuelMultiplier = Fix64.Zero;
        int bestFuelSite = -1;
        Fix64 bestFuelSiteScore = Fix64.MinValue;
        Fix64 bestFuelSiteRawFood = Fix64.Zero, bestFuelSiteMultiplier = Fix64.Zero;
        bool ironSiting = IronFuelHubsEnabled(parent.Civilization);
        int reach = Math.Max(14, SiteAdvisor?.SettleReach(parent.Civilization) ?? 14);
        FissionSiteDiagnostics? diagnostics = recordDiagnostics ? FissionSiteDiagnosticsForDiagnostics : null;
        int[]? rejections = diagnostics is null ? null : new int[(int)FissionSiteRejectionReason.Count];
        List<(int Tile, Fix64 Food)>? legalRawFood = diagnostics is null ? null : new List<(int Tile, Fix64 Food)>();
        int legalSites = 0;
        int rawBestTile = -1;
        Fix64 rawBestFood = Fix64.MinValue, rawBestMultiplier = Fix64.Zero, rawBestScore = Fix64.Zero;
        Fix64 selectedRawFood = Fix64.Zero, selectedMultiplier = Fix64.Zero;
        int exclusionGeneration = 0;
        if (diagnostics is null)
        {
            BuildFissionCandidateTiles(parent.SiteTile, reach, _fissionCandidateTilesScratch);
            exclusionGeneration = unchecked(++_settlementExclusionGeneration);
            if (exclusionGeneration == 0)
            {
                Array.Clear(_settlementTooCloseStamp);
                exclusionGeneration = _settlementExclusionGeneration = 1;
            }
            for (int s = 0; s < _settlements.Count; s++)
                if (populations[s] > 0) MarkSettlementExclusion(_settlements[s].SiteTile, exclusionGeneration);
        }
        int scanCount = diagnostics is null ? _fissionCandidateTilesScratch.Count : _world.TileCount;
        for (int candidateIndex = 0; candidateIndex < scanCount; candidateIndex++)
        {
            int tile = diagnostics is null ? _fissionCandidateTilesScratch[candidateIndex] : candidateIndex;
            if (!IsHabitable(tile))
            {
                if (rejections is not null) rejections[(int)FissionSiteRejectionReason.Uninhabitable]++;
                continue;
            }
            if (!_coreClean[tile])
            {
                if (rejections is not null) rejections[(int)FissionSiteRejectionReason.CoreDeposit]++;
                continue;
            }
            int existingSite = SettlementAtSite(tile);
            bool abandonedSite = existingSite >= 0 && IsAbandonedSiteFor(parent.Civilization, tile);
            if (existingSite >= 0 && !abandonedSite) continue;
            int parentDistance = HexGrid.Distance(tile, parent.SiteTile, _world.Width);
            if (parentDistance < Radius * 2 + 1)
            {
                if (rejections is not null) rejections[(int)FissionSiteRejectionReason.ParentDistanceBelowMinimum]++;
                continue;
            }
            if (parentDistance > reach)
            {
                if (rejections is not null) rejections[(int)FissionSiteRejectionReason.BeyondReach]++;
                continue;
            }
            bool farEnough = diagnostics is null ? _settlementTooCloseStamp[tile] != exclusionGeneration : true;
            if (diagnostics is not null)
                for (int s = 0; s < _settlements.Count; s++)
                    if (populations[s] > 0 && HexGrid.Distance(tile, _settlements[s].SiteTile, _world.Width) < Radius * 2 + 1)
                    { farEnough = false; break; }
            if (!farEnough)
            {
                if (rejections is not null) rejections[(int)FissionSiteRejectionReason.TooCloseToAnotherSettlement]++;
                continue;
            }
            if (SiteAdvisor is not null && !SiteAdvisor.Reachable(parent.Civilization, parent.SiteTile, tile))
            {
                if (rejections is not null) rejections[(int)FissionSiteRejectionReason.Unreachable]++;
                continue;
            }
            if (SiteAdvisor is not null && !SiteAdvisor.Allows(parent.Civilization, tile))
            {
                if (rejections is not null) rejections[(int)FissionSiteRejectionReason.DisallowedByAdvisor]++;
                continue;
            }
            legalSites++;
            Fix64 rawFood = _siteFoodScores[tile];
            Fix64 multiplier = SiteAdvisor is null ? Fix64.One : previewBeaconTile >= 0
                ? SiteAdvisor.PreviewMultiplier(parent.Civilization, tile, previewBeaconTile, replacedBeaconIndex)
                : SiteAdvisor.Multiplier(parent.Civilization, tile);
            Fix64 ironFuelScore = Fix64.Zero;
            if (ironSiting)
            {
                var fuelScores = IronFuelFissionCatchmentScores(parent.Civilization, tile, reuseIronFuelScores);
                ironFuelScore = fuelScores.Local;
                multiplier *= Fix64.One + Fix64.Min(Fix64.FromRatio(3, 10), fuelScores.Shared / Fix64.FromInt(100));
            }
            Fix64 score = rawFood * multiplier;
            if (abandonedSite)
            {
                if (score > bestAbandonedScore || score == bestAbandonedScore &&
                    (bestAbandonedSite < 0 || PreferFissionTieCandidate(parent.SiteTile, tile, bestAbandonedSite, _world.Width, _world.Height)))
                {
                    bestAbandonedSite = tile;
                    bestAbandonedScore = score;
                    bestAbandonedRawFood = rawFood;
                    bestAbandonedMultiplier = multiplier;
                }
                if (ironSiting && ironFuelScore > Fix64.Zero &&
                    (score > bestAbandonedFuelScore || score == bestAbandonedFuelScore &&
                        (bestAbandonedFuelSite < 0 || PreferFissionTieCandidate(parent.SiteTile, tile, bestAbandonedFuelSite, _world.Width, _world.Height))))
                {
                    bestAbandonedFuelSite = tile;
                    bestAbandonedFuelScore = score;
                    bestAbandonedFuelMultiplier = multiplier;
                }
            }
            if (ironSiting && ironFuelScore > Fix64.Zero &&
                (score > bestFuelSiteScore || score == bestFuelSiteScore &&
                    (bestFuelSite < 0 || PreferFissionTieCandidate(parent.SiteTile, tile, bestFuelSite, _world.Width, _world.Height))))
            {
                bestFuelSite = tile;
                bestFuelSiteScore = score;
                bestFuelSiteRawFood = rawFood;
                bestFuelSiteMultiplier = multiplier;
            }
            if (legalRawFood is not null)
            {
                legalRawFood.Add((tile, rawFood));
                if (rawBestTile < 0 || rawFood > rawBestFood)
                {
                    rawBestTile = tile;
                    rawBestFood = rawFood;
                    rawBestMultiplier = multiplier;
                    rawBestScore = score;
                }
            }
            if (score > bestScore)
            {
                best = tile;
                bestScore = score;
                selectedRawFood = rawFood;
                selectedMultiplier = multiplier;
            }
            else if (score == bestScore)
            {
                if (best < 0 || PreferFissionTieCandidate(parent.SiteTile, tile, best, _world.Width, _world.Height))
                {
                    best = tile;
                    selectedRawFood = rawFood;
                    selectedMultiplier = multiplier;
                }
            }
        }
        // When the map offers one, a post-KEY-4 fission must settle within productive standing or growing forest at charcoal range.
        // Keep the food-scored fallback only for maps with no legal fuel site in this parent's frontier.
        if (bestAbandonedSite >= 0)
        {
            if (bestAbandonedFuelSite >= 0)
            {
                best = bestAbandonedFuelSite;
                bestScore = bestAbandonedFuelScore;
                selectedRawFood = _siteFoodScores[best];
                selectedMultiplier = bestAbandonedFuelMultiplier;
            }
            else
            {
                best = bestAbandonedSite;
                bestScore = bestAbandonedScore;
                selectedRawFood = bestAbandonedRawFood;
                selectedMultiplier = bestAbandonedMultiplier;
            }
        }
        else if (bestFuelSite >= 0)
        {
            best = bestFuelSite;
            bestScore = bestFuelSiteScore;
            selectedRawFood = bestFuelSiteRawFood;
            selectedMultiplier = bestFuelSiteMultiplier;
        }
        if (diagnostics is not null)
        {
            int rawRank = 0;
            if (best >= 0)
            {
                rawRank = 1;
                foreach ((int tile, Fix64 food) in legalRawFood!)
                    if (food > selectedRawFood || (food == selectedRawFood && tile < best)) rawRank++;
            }
            diagnostics.RecordAttempt(parent.Civilization, parent.Id, season, _world.TileCount, legalSites, best, rejections!,
                selectedRawFood, selectedMultiplier, bestScore, rawBestTile, rawBestFood, rawBestMultiplier, rawBestScore,
                rawRank, rawBestTile < 0 || best < 0 ? Fix64.Zero : rawBestFood - selectedRawFood);
        }
        return best;
    }

    private void BuildFissionCandidateTiles(int center, int radius, List<int> into)
    {
        into.Clear();
        int width = _world.Width, height = _world.Height;
        int centerX = center % width, centerY = center / width;
        int centerQ = centerX - (centerY - (centerY & 1)) / 2;
        for (int y = Math.Max(0, centerY - radius); y <= Math.Min(height - 1, centerY + radius); y++)
        {
            int dr = y - centerY;
            int dqMin = Math.Max(-radius, -radius - dr);
            int dqMax = Math.Min(radius, radius - dr);
            int rowOffset = (y - (y & 1)) / 2;
            int firstX = Math.Max(0, centerQ + dqMin + rowOffset);
            int lastX = Math.Min(width - 1, centerQ + dqMax + rowOffset);
            for (int x = firstX; x <= lastX; x++) into.Add(y * width + x);
        }
    }

    private void MarkSettlementExclusion(int center, int generation)
    {
        const int exclusionRadius = Radius * 2;
        int width = _world.Width, height = _world.Height;
        int centerX = center % width, centerY = center / width;
        int centerQ = centerX - (centerY - (centerY & 1)) / 2;
        for (int y = Math.Max(0, centerY - exclusionRadius); y <= Math.Min(height - 1, centerY + exclusionRadius); y++)
        {
            int dr = y - centerY;
            int dqMin = Math.Max(-exclusionRadius, -exclusionRadius - dr);
            int dqMax = Math.Min(exclusionRadius, exclusionRadius - dr);
            int rowOffset = (y - (y & 1)) / 2;
            int firstX = Math.Max(0, centerQ + dqMin + rowOffset);
            int lastX = Math.Min(width - 1, centerQ + dqMax + rowOffset);
            for (int x = firstX; x <= lastX; x++) _settlementTooCloseStamp[y * width + x] = generation;
        }
    }

    // The generated map is point-symmetric. Resolve equal food scores in the same parent-relative direction,
    // so mirrored parents with mirrored candidate sets choose mirrored fission sites.
    internal static bool PreferFissionTieCandidate(int parentTile, int candidateTile, int currentBestTile, int width, int height)
    {
        int rotatedParent = HexGrid.Rotate180(parentTile, width, height);
        return parentTile <= rotatedParent ? candidateTile < currentBestTile : candidateTile > currentBestTile;
    }

    private Fix64 SiteFoodScore(int center)
    {
        Fix64 score = Fix64.Zero;
        foreach (int tile in RangeTiles(center))
        {
            WorldEconomyTile input = _world.Tile(tile);
            score += input.SpringForage + input.SummerForage + input.AutumnForage + input.WinterForage;
            score += HerdFoodGrowthPerYear(tile) * Fix64.FromRatio(2, 5);
            score += input.TotalFishGrowthPerYear;
        }
        return score;
    }

    private bool IsHabitable(int tile)
    {
        Biome biome = (Biome)_world.Tile(tile).BiomeId;
        return !ModernTileBlockedByFallout(tile) && biome is not (Biome.Ocean or Biome.Coast or Biome.Ice or Biome.Peak);
    }

    private SettlementState NewSettlement(int civ, int site)
    {
        var settlement = new SettlementState
        {
            Id = _settlements.Count,
            Civilization = civ,
            SiteTile = site,
            BuildTarget = Structure.Count,
        };
        return settlement;
    }

    private void SeedPopulation(SettlementState settlement)
    {
        AddFigure(settlement.Civilization, settlement.Id, 6, true);
        AddFigure(settlement.Civilization, settlement.Id, 9, false);
        AddFigure(settlement.Civilization, settlement.Id, 18, true);
        AddFigure(settlement.Civilization, settlement.Id, 20, false);
        AddFigure(settlement.Civilization, settlement.Id, 22, true);
        AddFigure(settlement.Civilization, settlement.Id, 24, false);
        AddFigure(settlement.Civilization, settlement.Id, 26, true);
        AddFigure(settlement.Civilization, settlement.Id, 28, false);
        AddFigure(settlement.Civilization, settlement.Id, 30, true);
        AddFigure(settlement.Civilization, settlement.Id, 32, false);
        AddFigure(settlement.Civilization, settlement.Id, 50, true);
        AddFigure(settlement.Civilization, settlement.Id, 55, false);

    }

    private void AddFigure(int civ, int settlementId, int age, bool female)
    {
        var figure = new FigureState
        {
            Id = _nextFigureId++, Index = _figures.Count, Civilization = civ, SettlementId = settlementId, Age = age, Female = female
        };
        _figures.Add(figure);
        AddResident(figure, settlementId);
    }

    private int ProjectIndex(string projectId)
    {
        // Packs list projects in ordinal id order, so look the id up by bisection (every HasProject call comes here).
        int low = 0, high = _content.Projects.Length - 1;
        while (low <= high)
        {
            int mid = (low + high) >> 1;
            int order = string.CompareOrdinal(_content.Projects[mid].Id, projectId);
            if (order == 0) return _content.Projects[mid].Index;
            if (order < 0) low = mid + 1; else high = mid - 1;
        }
        return -1;
    }

    private bool HasProject(int civ, string id)
    {
        int index = ProjectIndex(id);
        return index >= 0 && _completedProjects[civ][index];
    }

    private static int ProjectArrayLength(EconomyContent content)
    {
        int length = 0;
        for (int i = 0; i < content.Projects.Length; i++) length = Math.Max(length, content.Projects[i].Index + 1);
        return length;
    }

    private Fix64 FoodCap(SettlementState settlement)
    {
        Fix64 annual = SustainableFoodIncome(settlement, out _, out _, out _, out _, out _);
        Fix64 annualNeedPerPerson = AnnualFoodNeedPerPerson(settlement);
        if (annualNeedPerPerson <= Fix64.Zero) return Fix64.Zero;
        Fix64 capacity = (annual + FoodStores(settlement)) / annualNeedPerPerson;
        return capacity * ModernFoodCapMultiplier(settlement.Civilization);
    }

    /// <summary>Modern food-cap steps that are not already reflected by sustainable field yield (doc 09 §5).</summary>
    private Fix64 ModernFoodCapMultiplier(int civilization)
    {
        if (!ModernChain) return Fix64.One;
        Fix64 multiplier = Fix64.One;
        for (int p = 0; p < _content.Projects.Length; p++)
        {
            EconomyProject project = _content.Projects[p];
            if (project.Era != 8 || !_completedProjects[civilization][project.Index] ||
                project.Id is not ("FOD-12" or "AGR-14" or "FOD-13")) continue;
            for (int i = project.EffectStart; i < project.EffectStart + project.EffectCount; i++)
            {
                EconomyEffect effect = _content.Effects[i];
                if (effect.Kind == "cap" && effect.Cap == "food" && effect.Mult is { } value)
                    multiplier *= FixMath.Pow(value, effect.Take ?? Fix64.One);
            }
        }
        return multiplier;
    }

    private Fix64 AnnualFoodNeedPerPerson(SettlementState settlement)
    {
        int population = Population(settlement.Id);
        return population == 0
            ? Fix64.Parse("3.6")
            : (FoodNeed(settlement, false) * Fix64.FromInt(3) +
               FoodNeed(settlement, true, includeHarshWinter: false)) / Fix64.FromInt(population);
    }

    private Fix64 SustainableFoodIncome(SettlementState settlement, out Fix64 winterIncome,
        out Fix64 plantIncome, out Fix64 meatIncome, out Fix64 grainIncome, out Fix64 fishIncome)
    {
        int civ = settlement.Civilization;
        plantIncome = Fix64.Zero;
        winterIncome = Fix64.Zero;
        meatIncome = Fix64.Zero;
        grainIncome = Fix64.Zero;
        fishIncome = Fix64.Zero;
        Fix64 meatValue = FoodValue(Good.Meat, settlement);
        Fix64 fishValue = Fix64.Zero;
        bool hasFishValue = false;
        Fix64 reachableForageShare = ReachableForageShare(civ);
        Fix64 springForageValue = SeasonalForageFoodValue(settlement, 0);
        Fix64 summerForageValue = SeasonalForageFoodValue(settlement, 1);
        Fix64 autumnForageValue = SeasonalForageFoodValue(settlement, 2);
        Fix64 winterForageValue = SeasonalForageFoodValue(settlement, 3);
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            WorldEconomyTile input = _world.Tile(tile);
            for (int season = 0; season < 4; season++)
            {
                // FoodCap is based on normal renewable yield. Droughts and the short-lived
                // +40% wildfire pulse change this year's harvest, not a settlement's
                // sustainable population capacity.
                Fix64 foodValue = season switch
                {
                    0 => springForageValue,
                    1 => summerForageValue,
                    2 => autumnForageValue,
                    _ => winterForageValue,
                };
                Fix64 plants = SeasonalForageRegrowth(tile, season, includeTransientEvents: false) *
                    reachableForageShare * foodValue;
                plantIncome += plants;
                if (season == 3) winterIncome += plants;
            }

            Fix64 sustainableHerd = HerdFoodGrowthPerYear(tile, includeTransientEvents: false) * HuntShare(civ);
            meatIncome += sustainableHerd * meatValue;
            winterIncome += sustainableHerd / Fix64.FromInt(4) * meatValue;

            if (input.FishGrowthPerYear > Fix64.Zero)
            {
                if (!hasFishValue)
                {
                    fishValue = FoodValue(Good.Fish, settlement);
                    hasFishValue = true;
                }
                if (CanFishTile(settlement, tile))
                {
                    // HNT-07's sustainable take is 0.6 of regrowth. Reach is tile-based:
                    // CanFishTile admits shore tiles and the later techs open deeper water.
                    fishIncome += input.TotalFishGrowthPerYear * SustainableFishTakeShare * fishValue;
                    winterIncome += input.FishGrowthPerYear / Fix64.FromInt(4) * SustainableFishTakeShare * fishValue;
                }
                if (CanUseWeir(settlement) && IsServicedWeirTile(settlement, tile))
                {
                    // A serviced weir yields 2 R each season; Autumn salmon adds two
                    // extra yields on a run tile, matching WeirCatch's live production.
                    Fix64 annualWeirCatch = Fix64.FromInt(8);
                    if (input.SalmonRun) annualWeirCatch += Fix64.FromInt(4);
                    fishIncome += annualWeirCatch * fishValue;
                    winterIncome += Fix64.FromInt(2) * fishValue;
                }
            }
        }

        Fix64 farmedFish = ModernAquacultureFishPerYear(settlement);
        if (farmedFish > Fix64.Zero)
        {
            if (!hasFishValue)
            {
                fishValue = FoodValue(Good.Fish, settlement);
                hasFishValue = true;
            }
            fishIncome += farmedFish * fishValue;
            winterIncome += farmedFish / Fix64.FromInt(4) * fishValue;
        }

        Fix64 domesticAnnualMeat = DomesticAnnualMeat(settlement);
        meatIncome += domesticAnnualMeat * meatValue;
        winterIncome += domesticAnnualMeat / Fix64.FromInt(4) * meatValue;
        if (settlement.Civic is not null)
        {
            Fix64 dairy = DairyIncome(settlement);
            meatIncome += dairy;
            winterIncome += dairy / 4;
        }

        if (HasProject(civ, "AGR-01"))
        {
            foreach (int tile in settlement.FieldTiles)
            {
                WorldEconomyTile input = _world.Tile(tile);
                Fix64 soilRatio = input.SoilFertility <= Fix64.Zero
                    ? Fix64.Parse("0.3")
                    : Fix64.Clamp(_soil[tile] / input.SoilFertility, Fix64.Parse("0.3"), Fix64.One);
                if (settlement.Civic is not null)
                {
                    Fix64 irrigation = IrrigationFactor(settlement, tile, out bool fullSoil);
                    if (fullSoil) soilRatio = Fix64.One;
                    soilRatio *= irrigation;
                }
                Fix64 yield = input.FieldYieldPerYear * soilRatio * Modifier(civ, "field_yield") *
                    FiefFieldCropShare(settlement) * FiefFieldYield(settlement) * PollutionYieldFactor(tile) * ModernNuclearYieldFactor(tile);
                if (HasProject(civ, "AGR-02")) yield *= Fix64.FromInt(2);
                grainIncome += yield * FoodValue(Good.Grain, settlement);
            }
        }

        return plantIncome + meatIncome + fishIncome + grainIncome +
            OrchardAnnualRations(settlement) * FoodValue(Good.Fruit, settlement);
    }

    private static Fix64 OrchardAnnualRations(SettlementState settlement)
    {
        int mature = 0;
        foreach (OrchardPlot orchard in settlement.OrchardPlots)
            if (orchard.AgeSeasons is >= 24 and < 224) mature++;
        return Fix64.FromInt(3 * mature);
    }

    /// <summary>Meat-equivalent herd yield before the Modern feedlot multiplier; dairy remains based on this value.</summary>
    private Fix64 DomesticAnnualHerdMeat(SettlementState settlement)
        => (settlement.DomesticSmallStock * Fix64.Parse("0.8") +
            settlement.DomesticCattle * Fix64.Parse("2.5") +
            settlement.DomesticPigs * Fix64.Parse("1.2")) * FiefHerdYield(settlement);

    /// <summary>HUS-13 feedlots triple Modern meat output while leaving dairy output unchanged.</summary>
    private Fix64 ModernFeedlotMeatMultiplier(SettlementState settlement)
        => ModernChain && Done(settlement.Civilization, "HUS-13") ? Fix64.FromInt(3) : Fix64.One;

    private Fix64 DomesticAnnualMeat(SettlementState settlement)
        => DomesticAnnualHerdMeat(settlement) * ModernFeedlotMeatMultiplier(settlement);

    // The C2 diagnostic is a sustainable late-winter share at the settlement's food capacity.
    // It is intentionally separate from LateWinterFoodShare, which records actual winter security
    // for starvation and fission decisions and therefore depends on the current population.
    private Fix64 C2LateWinterCapacityShare(SettlementState settlement)
    {
        Fix64 annual = SustainableFoodIncome(settlement, out Fix64 winterIncome,
            out _, out Fix64 meatIncome, out Fix64 grainIncome, out Fix64 fishIncome);
        if (annual <= Fix64.Zero) return Fix64.Zero;

        int population = Population(settlement.Id);
        Fix64 annualNeedPerPerson = population == 0
            ? Fix64.Parse("3.6")
            : (FoodNeed(settlement, false) * Fix64.FromInt(3) + FoodNeed(settlement, true, includeHarshWinter: false)) / Fix64.FromInt(population);
        Fix64 winterNeedPerPerson = population == 0
            ? Fix64.Parse("0.9")
            : FoodNeed(settlement, true, includeHarshWinter: false) / Fix64.FromInt(population);
        if (annualNeedPerPerson <= Fix64.Zero || winterNeedPerPerson <= Fix64.Zero) return Fix64.Zero;

        Fix64 foodCapacity = annual / annualNeedPerPerson;
        Fix64 winterNeedAtCapacity = foodCapacity * winterNeedPerPerson;
        if (winterNeedAtCapacity <= Fix64.Zero) return Fix64.Zero;
        Fix64 winterProductionShare = Fix64.Clamp(winterIncome / winterNeedAtCapacity, Fix64.Zero, Fix64.One);

        Fix64 storageFactor = StorageFactor(settlement);
        Fix64 retainedFood = Fix64.Zero;
        Fix64 carryoverFood = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            // Only Spring–Autumn production is carry-over surplus. Winter production is
            // already represented by w and must not be counted again as stored food.
            for (int season = 0; season < 3; season++)
            {
                Fix64 raw = SeasonalForageRegrowth(tile, season) * ReachableForageShare(settlement.Civilization);
                if (raw <= Fix64.Zero) continue;
                Fix64 nuts = season == 2 && HasProject(settlement.Civilization, "FOR-03")
                    ? raw * Fix64.Parse("0.4") : Fix64.Zero;
                Fix64 wildGrain = season == 2 && HasProject(settlement.Civilization, "FOR-04")
                    ? raw * Fix64.Parse("0.2") : Fix64.Zero;
                Fix64 fresh = raw - nuts - wildGrain;
                AddCarryover(ref carryoverFood, Good.Plant, fresh, settlement);
                AddCarryover(ref carryoverFood, Good.Nuts, nuts, settlement);
                AddCarryover(ref carryoverFood, Good.WildGrain, wildGrain, settlement);
                AddRetention(ref retainedFood, Good.Plant, fresh, settlement, storageFactor);
                AddRetention(ref retainedFood, Good.Nuts, nuts, settlement, storageFactor);
                AddRetention(ref retainedFood, Good.WildGrain, wildGrain, settlement, storageFactor);
            }
        }

        Fix64 meatValue = FoodValue(Good.Meat, settlement);
        Fix64 meatRations = meatValue <= Fix64.Zero ? Fix64.Zero : meatIncome / meatValue;
        bool canDry = HasProject(settlement.Civilization, "FOD-02") &&
            settlement.Structures[(int)Structure.DryingRack] > 0;
        Fix64 driedMeat = canDry ? meatRations * Fix64.Parse("0.075") : Fix64.Zero;
        Fix64 storedMeat = Fix64.Max(Fix64.Zero, meatRations * Fix64.Parse("0.75") - driedMeat);
        AddCarryover(ref carryoverFood, Good.Meat, storedMeat, settlement);
        AddCarryover(ref carryoverFood, Good.DriedFood, driedMeat, settlement);
        AddRetention(ref retainedFood, Good.Meat, storedMeat,
            settlement, storageFactor);
        // FOD-02 preserves 30% of Autumn's quarter, or 7.5% of annual meat.
        AddRetention(ref retainedFood, Good.DriedFood, driedMeat,
            settlement, storageFactor);
        Fix64 fishValue = FoodValue(Good.Fish, settlement);
        Fix64 carriedFishRations = Fix64.Zero;
        Fix64 autumnFishRations = Fix64.Zero;
        if (fishValue > Fix64.Zero)
        {
            Fix64 winterFishFood = Fix64.Zero;
            foreach (int tile in RangeTiles(settlement.SiteTile))
            {
                WorldEconomyTile input = _world.Tile(tile);
                if (input.FishGrowthPerYear <= Fix64.Zero ||
                    !(CanFishTile(settlement, tile) || CanUseWeir(settlement) && IsServicedWeirTile(settlement, tile))) continue;
                if (CanFishTile(settlement, tile))
                {
                    winterFishFood += input.FishGrowthPerYear / Fix64.FromInt(4) * SustainableFishTakeShare * fishValue;
                    autumnFishRations += (input.FishGrowthPerYear / Fix64.FromInt(4) + input.SalmonAutumnGrowth) * SustainableFishTakeShare;
                }
                if (CanUseWeir(settlement) && IsServicedWeirTile(settlement, tile))
                {
                    winterFishFood += Fix64.FromInt(2) * fishValue;
                    autumnFishRations += Fix64.FromInt(input.SalmonRun ? 6 : 2);
                }
            }
            Fix64 farmedFish = ModernAquacultureFishPerYear(settlement);
            winterFishFood += farmedFish / Fix64.FromInt(4) * fishValue;
            autumnFishRations += farmedFish / Fix64.FromInt(4);
            carriedFishRations = Fix64.Max(Fix64.Zero, fishIncome - winterFishFood) / fishValue;
        }
        Fix64 driedFish = canDry
            ? Fix64.Min(carriedFishRations, autumnFishRations * Fix64.Parse("0.3"))
            : Fix64.Zero;
        Fix64 freshFish = Fix64.Max(Fix64.Zero, carriedFishRations - driedFish);
        AddCarryover(ref carryoverFood, Good.Fish, freshFish, settlement);
        AddCarryover(ref carryoverFood, Good.DriedFood, driedFish, settlement);
        AddRetention(ref retainedFood, Good.Fish, freshFish, settlement, storageFactor);
        AddRetention(ref retainedFood, Good.DriedFood, driedFish, settlement, storageFactor);
        Fix64 grainValue = FoodValue(Good.Grain, settlement);
        Fix64 grainRations = grainValue <= Fix64.Zero ? Fix64.Zero : grainIncome / grainValue;
        Fix64 fruitRations = OrchardAnnualRations(settlement);
        AddCarryover(ref carryoverFood, Good.Grain, grainRations, settlement);
        AddCarryover(ref carryoverFood, Good.Fruit, fruitRations, settlement);
        AddRetention(ref retainedFood, Good.Grain, grainRations, settlement, storageFactor);
        AddRetention(ref retainedFood, Good.Fruit, fruitRations, settlement, storageFactor);

        // C2 assumes carry-over is the proportional Spring–Autumn mix above; keep is the
        // survival ratio of that raw mix after 1.5 seasons, not a share of annual production.
        Fix64 keep = carryoverFood <= Fix64.Zero ? Fix64.Zero :
            Fix64.Clamp(retainedFood / carryoverFood, Fix64.Zero, Fix64.One);
        return Fix64.Clamp(winterProductionShare + (Fix64.One - winterProductionShare) * keep,
            Fix64.Zero, Fix64.One);
    }

    private void AddRetention(ref Fix64 retainedFood, Good good, Fix64 amount,
        SettlementState settlement, Fix64 storageFactor)
    {
        Fix64 food = amount * FoodValue(good, settlement);
        retainedFood += food * RetentionAfterOneAndHalfSeasons(good, storageFactor, settlement.Civilization);
    }

    private void AddCarryover(ref Fix64 carryoverFood, Good good, Fix64 amount, SettlementState settlement)
        => carryoverFood += amount * FoodValue(good, settlement);

    private Fix64 HousingCap(SettlementState settlement)
    {
        Fix64 capacity = Fix64.FromInt(40);
        capacity += Fix64.FromInt(4 * settlement.Structures[(int)Structure.LeanTo]);
        capacity += Fix64.FromInt(5 * settlement.Structures[(int)Structure.HideTent]);
        capacity += Fix64.FromInt(6 * settlement.Structures[(int)Structure.PitHouse]);
        capacity += Fix64.FromInt(8 * settlement.Structures[(int)Structure.WattleHouse]);
        capacity += Fix64.FromInt(8 * settlement.Structures[(int)Structure.MudbrickHouse]);
        capacity += Fix64.FromInt(25 * settlement.Structures[(int)Structure.Longhouse]);
        if (settlement.Civic is null) return capacity * ModernHousingCapMultiplier(settlement.Civilization);
        Fix64 housing = CivicHousing(settlement, capacity);
        Fix64 glazed = DiscoveryChain ? housing * GlazedHousingFactor(settlement) : housing; // CER-11 glazed windows
        Fix64 civic = IndustryChain ? glazed * TerraceHousingFactor(settlement) * SewerHousingFactor(settlement) : glazed; // BLD-18 terrace blocks, MED-12 sewers
        return civic * ModernHousingCapMultiplier(settlement.Civilization);
    }

    /// <summary>Modern housing-cap steps in doc 09 §5 are project effects on every settlement's cap, separate from structures built.</summary>
    private Fix64 ModernHousingCapMultiplier(int civilization)
    {
        if (!ModernChain) return Fix64.One;
        Fix64 multiplier = Fix64.One;
        foreach (EconomyProject project in _content.Projects)
        {
            if (project.Era != 8 || !_completedProjects[civilization][project.Index]) continue;
            for (int i = project.EffectStart; i < project.EffectStart + project.EffectCount; i++)
            {
                EconomyEffect effect = _content.Effects[i];
                if (effect.Kind != "cap" || effect.Cap != "housing" || effect.Mult is not { } value) continue;
                multiplier *= FixMath.Pow(value, effect.Take ?? Fix64.One);
            }
        }
        return multiplier;
    }

    private Fix64 GroupCap(SettlementState settlement)
    {
        Fix64 capacity = Fix64.FromInt(25);
        for (int i = 0; i < _content.Effects.Length; i++)
        {
            EconomyEffect effect = _content.Effects[i];
            if (effect.Kind == "cap" && effect.Cap == "group" && effect.Value is not null &&
                _completedProjects[settlement.Civilization][effect.ProjectIndex])
                capacity = Fix64.Max(capacity, effect.Value.Value);
        }
        if (IronChain && IronWorksCount(settlement, IronStructure.Harbor) > 0) capacity *= PortGroupCapMult; // SEA-07 port city support, Iron chapter only
        return capacity * Fix64.Clamp(settlement.Cohesion, Fix64.Parse("0.6"), Fix64.Parse("1.2"));
    }

    private Fix64 FoodStores(SettlementState settlement)
    {
        Fix64 total = Fix64.Zero;
        for (int i = 0; i < FoodGoods.Length; i++)
            total += settlement.Stores[(int)FoodGoods[i]] * FoodValue(FoodGoods[i], settlement);
        if (settlement.Metal is not null) total += MetalFoodStores(settlement);
        return total;
    }

    private Fix64 FoodValue(Good good, SettlementState settlement)
        => settlement.Civic is null ? FoodValue(good, settlement.Civilization, settlement.FireLit)
            : FoodValue(good, settlement.Civilization, settlement.FireLit) * SettlementFoodValueMult(settlement, good);

    private Fix64 FoodValue(Good good, int civ)
        => FoodValue(good, civ, hasFire: true);

    private Fix64 FoodValue(Good good, int civ, bool hasFire)
    {
        // Archetypes change usable food consistently in stores, consumption and derived income.
        Fix64 value = Modifier(civ, "food_value") * Profile(civ).FoodCapacity;
        if (good is Good.Meat or Good.Roots or Good.WildGrain or Good.Grain)
        {
            Fix64 cooking = Modifier(civ, "food_value_of_meat_roots_cereals");
            if (!hasFire && HasProject(civ, "FOD-01")) cooking /= Fix64.Parse("1.3");
            value *= cooking;
        }
        if (good is Good.Grain or Good.WildGrain) value *= Modifier(civ, "cereal_food_value");
        return Fix64.Max(Fix64.Zero, value);
    }

    private Fix64 FoodNeed(SettlementState settlement, bool winter)
        => FoodNeed(settlement, winter, includeHarshWinter: true);

    private Fix64 FoodNeed(SettlementState settlement, bool winter, bool includeHarshWinter)
        => FoodNeed(settlement, winter, includeHarshWinter, byAgeBand: null);

    private Fix64 FoodNeed(SettlementState settlement, bool winter, bool includeHarshWinter, Fix64[]? byAgeBand)
    {
        List<FigureState> residents = Residents(settlement.Id);
        int population = residents.Count;
        Fix64 total = Fix64.Zero;
        ClimateBand climate = (ClimateBand)_world.Tile(settlement.SiteTile).ClimateId;
        int requiredWarmth = WarmthRequirement(climate, winter);
        if (winter && includeHarshWinter && _lastWinterWasHarsh && requiredWarmth > 0) requiredWarmth++;

        // Shelter and clothing seats are assigned by figure-id ordinal. Their warmth is therefore a
        // non-increasing step function over this ordered census. Prefix sums let capacity, palace-site,
        // fission and forecast queries reuse exact per-person fixed-point needs without rescanning people.
        if (byAgeBand is null)
        {
            EnsureFoodNeedPrefixes(settlement, residents);
            FoodNeedPrefix prefix = _foodNeedPrefixes[settlement.Id];
            int firstCold = FirstColdResident(settlement, population, requiredWarmth);
            return prefix.Normal[firstCold] + prefix.Cold[population] - prefix.Cold[firstCold];
        }

        int warmthOrdinal = 0;
        for (int i = 0; i < population; i++)
        {
            FigureState figure = residents[i];
            Fix64 need = BaseFoodNeed(figure);
            if (requiredWarmth > FigureWarmthTier(settlement, figure, population, warmthOrdinal)) need *= Fix64.Parse("1.15");
            if (byAgeBand is not null)
            {
                int ageBand = figure.Age switch { <= 5 => 0, <= 9 => 1, <= 13 => 2, < 45 => 3, _ => 4 };
                byAgeBand[ageBand] += need;
            }
            total += need;
            warmthOrdinal++;
        }
        return total;
    }

    private void EnsureFoodNeedPrefixes(SettlementState settlement, List<FigureState> residents)
    {
        FoodNeedPrefix prefix = _foodNeedPrefixes[settlement.Id];
        int count = residents.Count;
        if (prefix.Version == settlement.ResidentVersion && prefix.Normal.Length >= count + 1 && prefix.Cold.Length >= count + 1)
            return;

        if (prefix.Normal.Length < count + 1) Array.Resize(ref prefix.Normal, count + 1);
        if (prefix.Cold.Length < count + 1) Array.Resize(ref prefix.Cold, count + 1);
        prefix.Normal[0] = Fix64.Zero;
        prefix.Cold[0] = Fix64.Zero;
        Fix64 coldMultiplier = Fix64.Parse("1.15");
        for (int i = 0; i < count; i++)
        {
            Fix64 normalNeed = BaseFoodNeed(residents[i]);
            prefix.Normal[i + 1] = prefix.Normal[i] + normalNeed;
            prefix.Cold[i + 1] = prefix.Cold[i] + normalNeed * coldMultiplier;
        }
        prefix.Version = settlement.ResidentVersion;
    }

    private static Fix64 BaseFoodNeed(FigureState figure)
        => figure.Age < 14 ? Fix64.Parse("0.6") : figure.Age >= 45 ? Fix64.Parse("0.8") : Fix64.One;

    private int FirstColdResident(SettlementState settlement, int population, int requiredWarmth)
    {
        int low = 0, high = population;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (WarmthTierAtOrdinal(settlement, population, middle) < requiredWarmth) high = middle;
            else low = middle + 1;
        }
        return low;
    }

    private Fix64 ForecastWinterFood(SettlementState settlement, ScoutPlan plannedScouts)
    {
        Fix64 need = FoodNeed(settlement, true);
        if (need <= Fix64.Zero) return Fix64.One;
        Fix64 storageFactor = settlement.Structures[(int)Structure.Granary] > 0
            ? Fix64.Parse("0.25")
            : settlement.Structures[(int)Structure.StoragePit] > 0 ? Fix64.Half : Fix64.One;
        Fix64 retained = Fix64.Zero;
        foreach (Good good in FoodGoods)
            retained += settlement.Stores[(int)good] * FoodValue(good, settlement) *
                RetentionAfterOneAndHalfSeasons(good, storageFactor, settlement.Civilization);

        Fix64 winterProduction = ForecastWinterProduction(settlement, retained, need, plannedScouts);
        return Fix64.Clamp((retained + winterProduction) / need, Fix64.Zero, Fix64.One);
    }

    private Fix64 ForecastWinterProduction(SettlementState settlement, Fix64 retainedFood, Fix64 need, ScoutPlan plannedScouts)
    {
        int civ = settlement.Civilization;
        Fix64 plants = Fix64.Zero, meat = Fix64.Zero;
        // Expected value of the live winter climate draw: 30% harsh, 25% good, 45% mild.
        Fix64 winterClimate = Fix64.Parse("0.9535");
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            WorldEconomyTile input = _world.Tile(tile);
            Fix64 winterRegrowth = SeasonalForageRegrowth(tile, 3) * winterClimate;
            Fix64 forageLimit = winterRegrowth + SeasonalForageRegrowth(tile, 0);
            plants += Fix64.Min(_forageStock[tile] + winterRegrowth, forageLimit) * ReachableForageShare(civ);
            Fix64 herdGrowth = HerdFoodGrowthPerYear(tile);
            Fix64 herdAvailable = Fix64.Min(_herdFoodStock[tile] + herdGrowth / 4, HerdFoodStockCapacity(tile));
            meat += Fix64.Min(herdAvailable, herdGrowth * HuntShare(civ) / 4);
        }

        Fix64 totalWork = Fix64.Zero;
        Fix64 unavailableWork = plannedScouts.Work;
        foreach (FigureState figure in Residents(settlement.Id))
        {
            totalWork += WorkCapacity(figure);
            if (figure.Job == EconomyJob.Scout)
            {
                // WorkThisSeason includes any care already assigned to a scout.
                unavailableWork += figure.WorkThisSeason;
                continue;
            }
            Fix64 careAndFire = figure.CareWorkThisSeason + figure.FireWorkThisSeason;
            unavailableWork += careAndFire;
            if (figure.Task is MetalTask.Ritual or MetalTask.Records)
                unavailableWork += Fix64.Max(Fix64.Zero, WorkCapacity(figure) - careAndFire);
        }
        totalWork = Fix64.Max(Fix64.Zero, totalWork - unavailableWork);
        Fix64 upkeep = WeirUpkeepBudget(settlement, totalWork);
        totalWork -= upkeep;
        totalWork -= OrchardUpkeepBudget(settlement, totalWork);
        Fix64 upkeepRemaining = upkeep;
        Fix64 weirFish = WeirCatch(settlement, upkeep, 3, true);
        int weirs = UsableWeirCount(settlement);
        Fix64 weirShare = weirs > 0
            ? Fix64.Min(Fix64.One, upkeep / (Fix64.FromInt(weirs) * Fix64.Parse("0.1")))
            : Fix64.Zero;
        bool fishAvailable = false;
        foreach (int tile in RangeTiles(settlement.SiteTile))
            if (CanFishTile(settlement, tile) && ForecastFishAfterWeir(settlement, tile, weirShare) > Fix64.Zero)
            { fishAvailable = true; break; }
        Fix64 foodShare = retainedFood < need ? Fix64.Parse("0.85") :
            retainedFood < need * 2 ? Fix64.Parse("0.70") : Fix64.Parse("0.48");
        if (settlement.FoodSecurity < Fix64.Parse("0.9")) foodShare = Fix64.Parse("0.9");
        Fix64 foodRemaining = totalWork * foodShare;
        Fix64 forageWork = Fix64.Zero, huntWork = Fix64.Zero, fishWork = Fix64.Zero;
        Fix64 forageSkillWork = Fix64.Zero, huntSkillWork = Fix64.Zero, fishSkillWork = Fix64.Zero;
        int ordinal = 0;
        foreach (FigureState figure in Residents(settlement.Id))
        {
            int figureIndex = figure.Index;
            if (figure.Job == EconomyJob.Scout ||
                figure.Task is MetalTask.Ritual or MetalTask.Records ||
                plannedScouts.Contains(figureIndex) || foodRemaining <= Fix64.Zero) continue;
            Fix64 available = WorkCapacity(figure) - figure.CareWorkThisSeason - figure.FireWorkThisSeason;
            Fix64 paidUpkeep = Fix64.Min(available, upkeepRemaining);
            available -= paidUpkeep;
            upkeepRemaining -= paidUpkeep;
            Fix64 amount = Fix64.Min(available, foodRemaining);
            if (amount <= Fix64.Zero) continue;
            if (CanFish(settlement) && fishAvailable && ordinal % 5 == 0)
            {
                fishWork += amount;
                fishSkillWork += amount * SkillMultiplier(figure, SkillFamily.Fish);
            }
            else if (meat > Fix64.Zero && ordinal % 3 == 0)
            {
                huntWork += amount;
                huntSkillWork += amount * SkillMultiplier(figure, SkillFamily.Hunt);
            }
            else if (!(HasProject(civ, "FOD-02") && settlement.Structures[(int)Structure.DryingRack] > 0 &&
                settlement.Stores[(int)Good.Meat] > Fix64.FromInt(3) && ordinal % 7 == 0))
            {
                forageWork += amount;
                forageSkillWork += amount * SkillMultiplier(figure, SkillFamily.Forage);
            }
            // Preserving transfers existing food, so it adds no newly produced rations here.
            foodRemaining -= amount;
            ordinal++;
        }

        Fix64 forageRate = ActionRate("forage", Fix64.Parse("3.2"), settlement, "forage") * Modifier(civ, "forage.yield");
        int huntParty = PlannedHuntPartySize(settlement);
        Fix64 scavengeRate = ScavengeRate(settlement, huntParty);
        Fix64 huntRate = ActionRate("hunt", scavengeRate, settlement, "hunt", huntParty);
        Fix64 fishRate = ActionRate("fish", Fix64.One, settlement, "fish");
        Fix64 appliedForageWork = LimitActionWorkByTool(settlement, "forage", forageWork);
        Fix64 appliedHuntWork = LimitActionWorkByTool(settlement, "hunt", huntWork, huntParty);
        Fix64 appliedFishWork = LimitActionWorkByTool(settlement, "fish", fishWork);
        Fix64 productiveForageWork = forageWork <= Fix64.Zero ? Fix64.Zero :
            forageSkillWork * appliedForageWork / forageWork;
        Fix64 productiveHuntWork = huntWork <= Fix64.Zero ? Fix64.Zero :
            huntSkillWork * appliedHuntWork / huntWork;
        Fix64 productiveFishWork = fishWork <= Fix64.Zero ? Fix64.Zero :
            fishSkillWork * appliedFishWork / fishWork;
        Fix64 produced = Fix64.Min(plants, productiveForageWork * forageRate) * SeasonalForageFoodValue(settlement, 3) +
            Fix64.Min(meat, productiveHuntWork * huntRate) * FoodValue(Good.Meat, settlement) +
            ForecastFishHarvest(settlement, productiveFishWork, fishRate, weirShare) * FoodValue(Good.Fish, settlement);
        produced += weirFish * FoodValue(Good.Fish, settlement);
        Fix64 maintenanceNeed = DomesticHerdWorkNeed(settlement);
        if (maintenanceNeed > Fix64.Zero)
        {
            Fix64 buildReserve = Fix64.Min(Fix64.One, totalWork * Fix64.Parse("0.12"));
            Fix64 materialBudget = Fix64.Min(totalWork * Fix64.Parse("0.18"),
                Fix64.Max(Fix64.Zero, totalWork * (Fix64.One - foodShare) - buildReserve));
            Fix64 herdBudget = CanTameFromRange(settlement) ? materialBudget * Fix64.Half : Fix64.Zero;
            herdBudget = Fix64.Min(materialBudget, Fix64.Max(herdBudget, maintenanceNeed));
            // Clamp before dividing. A newly tamed, tiny herd can have a positive maintenance
            // need close to one raw Q32.32 unit while the budget is ordinary-sized; computing
            // that ratio first can overflow even though the intended share is simply one.
            Fix64 maintenanceShare = herdBudget >= maintenanceNeed
                ? Fix64.One
                : herdBudget / maintenanceNeed;
            produced += DomesticAnnualMeat(settlement) / Fix64.FromInt(4) *
                FoodValue(Good.Meat, settlement) * maintenanceShare;
        }
        return produced;
    }

    private Fix64 ForecastFishAfterWeir(SettlementState settlement, int tile, Fix64 weirShare)
    {
        WorldEconomyTile input = _world.Tile(tile);
        Fix64 available = Fix64.Min(_fishStock[tile] + SeasonalFishRegrowth(tile, 3),
            input.InitialFish + input.TotalFishGrowthPerYear);
        if (_weirOwner[tile] == settlement.Id)
            available -= Fix64.Min(available, Fix64.FromInt(2) * weirShare);
        return available;
    }

    private Fix64 ForecastFishHarvest(SettlementState settlement, Fix64 work, Fix64 baseRate, Fix64 weirShare)
    {
        if (work <= Fix64.Zero || baseRate <= Fix64.Zero) return Fix64.Zero;
        Fix64 remainingWork = work;
        Fix64 caught = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            if (remainingWork <= Fix64.Zero) break;
            if (!CanFishTile(settlement, tile)) continue;
            Fix64 rate = FishTileRate(settlement, tile, baseRate);
            Fix64 take = Fix64.Min(remainingWork * rate, ForecastFishAfterWeir(settlement, tile, weirShare));
            if (take <= Fix64.Zero) continue;
            caught += take;
            remainingWork -= take / rate;
        }
        return caught;
    }

    private Fix64 RetentionAfterOneAndHalfSeasons(Good good, Fix64 storageFactor, int civ)
    {
        Fix64 spoilage = SpoilageFor(good);
        if (good is Good.Plant or Good.Fruit or Good.Meat or Good.Fish or Good.Grain or Good.DriedFood)
            spoilage *= Modifier(civ, "spoilage_of_stored_food");
        spoilage = Fix64.Clamp(spoilage * storageFactor, Fix64.Zero, Fix64.One);
        Fix64 perSeasonKeep = Fix64.One - spoilage;
        return perSeasonKeep * Fix64.Sqrt(perSeasonKeep);
    }

    private int WarmthTier(SettlementState settlement)
    {
        int population = Population(settlement.Id);
        int total = 0;
        int warmthOrdinal = 0;
        foreach (FigureState figure in Residents(settlement.Id))
        {
            total += FigureWarmthTier(settlement, figure, population, warmthOrdinal++);
        }
        return population == 0 ? 0 : total / population;
    }

    private int FigureWarmthTier(SettlementState settlement, FigureState figure, int population, int ordinal)
        => WarmthTierAtOrdinal(settlement, population, ordinal);

    private int WarmthTierAtOrdinal(SettlementState settlement, int population, int ordinal)
    {
        int warmShelterSeats = 6 * settlement.Structures[(int)Structure.PitHouse] +
            8 * settlement.Structures[(int)Structure.WattleHouse] +
            8 * settlement.Structures[(int)Structure.MudbrickHouse] +
            25 * settlement.Structures[(int)Structure.Longhouse];
        int basicShelterSeats = 4 * settlement.Structures[(int)Structure.LeanTo] +
            5 * settlement.Structures[(int)Structure.HideTent];
        int shelter = ordinal < warmShelterSeats ? 2 : ordinal < warmShelterSeats + basicShelterSeats ? 1 : 0;

        int tailoredSeats = Math.Min(population, Math.Max(0, settlement.Stores[(int)Good.Tailored].FloorToInt()));
        int basicClothingSeats = Math.Min(population,
            Math.Max(0, settlement.Stores[(int)Good.Wrap].FloorToInt()) +
            Math.Max(0, settlement.Stores[(int)Good.ClothGarment].FloorToInt()));
        int clothing = ordinal < tailoredSeats ? 2 : ordinal < tailoredSeats + basicClothingSeats ? 1 : 0;
        int fire = settlement.FireLit ? 1 : 0;
        return fire + shelter + clothing;
    }

    private static int WarmthRequirement(ClimateBand climate, bool winter) => climate switch
    {
        ClimateBand.Cold => winter ? 3 : 1,
        ClimateBand.Temperate => winter ? 2 : 0,
        ClimateBand.Warm or ClimateBand.Arid => winter ? 1 : 0,
        _ => 0,
    };

    private int WarmthDeficit(SettlementState settlement, bool winter, bool includeHarshWinter = true)
    {
        int population = Population(settlement.Id);
        ClimateBand climate = (ClimateBand)_world.Tile(settlement.SiteTile).ClimateId;
        int required = WarmthRequirement(climate, winter);
        if (includeHarshWinter && winter && _lastWinterWasHarsh && required > 0) required++;
        if (required == 0) return 0;
        int deficit = 0;
        int warmthOrdinal = 0;
        foreach (FigureState figure in Residents(settlement.Id))
        {
            deficit += Math.Max(0, required - FigureWarmthTier(settlement, figure, population, warmthOrdinal++));
        }
        return deficit;
    }

    private int PlannedHuntPartySize(SettlementState settlement)
    {
        int hunters = 0;
        foreach (FigureState figure in Residents(settlement.Id))
        {
            if (figure.Age >= 14 &&
                figure.IllnessSeasons == 0 && figure.WoundSeasons == 0 && WorkCapacity(figure) > Fix64.Zero)
                hunters++;
        }
        if (hunters == 0) return 0;

        int civ = settlement.Civilization;
        if (HasProject(civ, "HNT-06") && HasGood(settlement, "G-BOW")) return Math.Min(2, hunters);
        if (HasProject(civ, "HNT-05") && HasGood(settlement, "G-ATLATL") && hunters >= 2) return Math.Min(4, hunters);
        if (HasProject(civ, "HNT-04") && HasGood(settlement, "G-TOOL4") && hunters >= 6) return 6;
        if (HasProject(civ, "HNT-03") && HasGood(settlement, "G-TOOL4") && hunters >= 2) return Math.Min(4, hunters);
        if (HasProject(civ, "HNT-02") && HasGood(settlement, "G-SPEAR") && hunters >= 2) return Math.Min(4, hunters);
        if (HasProject(civ, "HNT-01") && HasGood(settlement, "G-CLUB") && hunters >= 3) return 3;
        return Math.Min(3, hunters);
    }

    private bool HuntPartyMatches(string methodAction, int rung, int partySize)
    {
        if (methodAction == "scavenge" && rung == 1) return partySize >= 3;
        if (methodAction != "hunt") return true;
        return rung switch
        {
            1 or 2 => partySize is >= 2 and <= 4,
            3 => partySize >= 6,
            4 => partySize is >= 2 and <= 4,
            5 => partySize is >= 1 and <= 2,
            _ => true,
        };
    }

    private Fix64 HuntInjuryRate(SettlementState settlement, int partySize)
    {
        int rung = -1;
        foreach (EconomyEffect effect in MethodEffectsFor("hunt"))
        {
            if (effect.Rung is null || !_completedProjects[settlement.Civilization][effect.ProjectIndex] ||
                !HuntPartyMatches("hunt", effect.Rung.Value, partySize) ||
                !HasRequiredTool(settlement, "hunt", effect.Rung.Value) || effect.Rung.Value <= rung) continue;
            rung = effect.Rung.Value;
        }
        if (rung < 0 && HasProject(settlement.Civilization, "HNT-01") &&
            HuntPartyMatches("scavenge", 1, partySize) && HasRequiredTool(settlement, "scavenge", 1))
            return Fix64.Parse("0.015");
        return rung switch
        {
            1 => Fix64.Parse("0.02"),
            2 or 3 => Fix64.Parse("0.016"),
            4 => Fix64.Parse("0.011"),
            5 => Fix64.Parse("0.008"),
            _ => Fix64.Parse("0.01"),
        };
    }

    private Fix64 ActionRate(string baseAction, Fix64 fallback, SettlementState settlement, string methodAction,
        int huntPartySize = int.MaxValue, Fix64 toolWork = default)
    {
        Fix64 baseRate = ActionBaseRate(baseAction, fallback);
        Fix64 rate;
        if (toolWork > Fix64.Zero)
            rate = BlendedActionRate(settlement, baseRate, methodAction, huntPartySize, toolWork);
        else
        {
            int bestRung = BestActionRung(settlement, methodAction, huntPartySize);
            rate = MethodRateAtRung(settlement, baseRate, methodAction, huntPartySize, bestRung, Fix64.Zero);
        }
        return methodAction == "chop" ? rate * ModernChainsawChopMultiplier(settlement.Civilization) : rate;
    }

    private Fix64 ActionBaseRate(string baseAction, Fix64 fallback)
    {
        for (int i = 0; i < _content.Actions.Length; i++)
            if (_content.Actions[i].Id == baseAction && _content.Actions[i].BaseRate is { } rate) return rate;
        return fallback;
    }

    /// <summary>
    /// Uses the best method while its tools have service remaining, then falls through lower methods. A worn tool's
    /// remaining service is only one tranche; the rest of the assigned work keeps producing at the next method rate.
    /// </summary>
    private Fix64 BlendedActionRate(SettlementState settlement, Fix64 baseRate, string action, int huntPartySize, Fix64 work)
    {
        Fix64 totalWork = work;
        Fix64 remainingWork = work;
        Fix64 totalYield = Fix64.Zero;
        int highestRung = int.MaxValue;
        Fix64[] usedService = new Fix64[(int)Good.Count];
        while (remainingWork > Fix64.Zero)
        {
            int rung = BestActionRungWithService(settlement, action, huntPartySize, highestRung, usedService);
            if (rung < 0)
            {
                totalYield += remainingWork * ActionFallbackRate(settlement, action, huntPartySize, baseRate, remainingWork);
                break;
            }

            Fix64 service = MethodToolService(settlement, action, rung, usedService);
            if (service <= Fix64.Zero)
            {
                highestRung = rung - 1;
                continue;
            }
            Fix64 tranche = Fix64.Min(remainingWork, service);
            Fix64 methodRate = MethodRateAtRung(settlement, baseRate, action, huntPartySize, rung, tranche);
            Fix64 fallbackRate = ActionFallbackRate(settlement, action, huntPartySize, baseRate, tranche);
            // A worn or inferior tool must never make this tranche worse than its no-tool fallback.
            if (methodRate <= fallbackRate)
            {
                highestRung = rung - 1;
                continue;
            }
            totalYield += tranche * methodRate;
            remainingWork -= tranche;
            AddMethodToolService(usedService, action, rung, tranche);
            highestRung = rung - 1;
        }
        return totalYield / totalWork;
    }

    private Fix64 ActionFallbackRate(SettlementState settlement, string action, int huntPartySize,
        Fix64 suppliedFallback, Fix64 work)
        => action == "hunt"
            ? ScavengeRate(settlement, huntPartySize, work)
            : suppliedFallback;

    private Fix64 MethodRateAtRung(SettlementState settlement, Fix64 baseRate, string action, int huntPartySize,
        int rung, Fix64 toolWork)
    {
        if (rung < 0) return baseRate;
        Fix64 methodRate = baseRate;
        foreach (EconomyEffect effect in MethodEffectsFor(action))
        {
            if (effect.Rung == rung && _completedProjects[settlement.Civilization][effect.ProjectIndex])
            {
                methodRate = effect.Rate ?? (effect.Mult is { } mult ? baseRate * mult : baseRate);
                break;
            }
        }

        Fix64 quality = toolWork > Fix64.Zero
            ? AverageMethodToolQuality(settlement, action, rung, toolWork)
            : MethodToolQuality(settlement, action, rung);
        Fix64 result = methodRate * quality;
        if (action is "hunt" or "scavenge")
        {
            result *= HuntRateModifier(settlement.Civilization, huntPartySize);
            if (action == "hunt" && rung == 1) result *= Modifier(settlement.Civilization, "hunt_r1");
        }
        return result;
    }

    private int BestActionRung(SettlementState settlement, string action, int huntPartySize)
    {
        int bestRung = -1;
        foreach (EconomyEffect effect in MethodEffectsFor(action))
        {
            if (effect.Rung is not { } rung || !_completedProjects[settlement.Civilization][effect.ProjectIndex] ||
                !HasRequiredTool(settlement, action, rung) || !HuntPartyMatches(action, rung, huntPartySize)) continue;
            if (rung > bestRung) bestRung = rung;
        }
        return bestRung;
    }

    private ReadOnlySpan<EconomyEffect> MethodEffectsFor(string action)
    {
        ReadOnlySpan<EconomyAction> actions = _content.Actions;
        for (int i = 0; i < actions.Length; i++)
            if (actions[i].Id == action) return _methodEffectsByAction[i];
        return ReadOnlySpan<EconomyEffect>.Empty;
    }

    private static EconomyEffect[][] BuildMethodEffectsByAction(EconomyContent content)
    {
        ReadOnlySpan<EconomyAction> actions = content.Actions;
        ReadOnlySpan<EconomyEffect> effects = content.Effects;
        int[] counts = new int[actions.Length];
        for (int i = 0; i < effects.Length; i++)
        {
            EconomyEffect effect = effects[i];
            if (effect.Kind != "method" || effect.Action is not { } action) continue;
            int actionIndex = FindActionIndex(actions, action);
            if (actionIndex >= 0) counts[actionIndex]++;
        }

        EconomyEffect[][] grouped = new EconomyEffect[actions.Length][];
        for (int i = 0; i < grouped.Length; i++) grouped[i] = new EconomyEffect[counts[i]];
        Array.Clear(counts);
        for (int i = 0; i < effects.Length; i++)
        {
            EconomyEffect effect = effects[i];
            if (effect.Kind != "method" || effect.Action is not { } action) continue;
            int actionIndex = FindActionIndex(actions, action);
            if (actionIndex >= 0) grouped[actionIndex][counts[actionIndex]++] = effect;
        }
        return grouped;
    }

    private static int FindActionIndex(ReadOnlySpan<EconomyAction> actions, string action)
    {
        for (int i = 0; i < actions.Length; i++)
            if (actions[i].Id == action) return i;
        return -1;
    }

    private int BestActionRungWithService(SettlementState settlement, string action, int huntPartySize, int belowRung,
        Fix64[]? usedService = null)
    {
        int bestRung = -1;
        foreach (EconomyEffect effect in MethodEffectsFor(action))
        {
            if (effect.Rung is not { } rung || rung >= belowRung || !_completedProjects[settlement.Civilization][effect.ProjectIndex] ||
                !HasRequiredTool(settlement, action, rung) || !HuntPartyMatches(action, rung, huntPartySize) ||
                MethodToolService(settlement, action, rung, usedService) <= Fix64.Zero) continue;
            if (rung > bestRung) bestRung = rung;
        }
        return bestRung;
    }

    private Fix64 MethodToolService(SettlementState settlement, string action, int rung, Fix64[]? usedService = null)
    {
        Good tool = ToolForMethod(action, rung);
        if (tool == Good.Count) return Fix64.MaxValue;
        Fix64 available = Fix64.Max(Fix64.Zero, AvailableToolWork(settlement, tool) - (usedService?[(int)tool] ?? Fix64.Zero));
        if (action == "fish" && rung == 2)
            available = Fix64.Min(available, Fix64.Max(Fix64.Zero,
                AvailableToolWork(settlement, Good.Net) - (usedService?[(int)Good.Net] ?? Fix64.Zero)));
        return available;
    }

    private static void AddMethodToolService(Fix64[] usedService, string action, int rung, Fix64 work)
    {
        Good tool = ToolForMethod(action, rung);
        if (tool != Good.Count) usedService[(int)tool] += work;
        if (action == "fish" && rung == 2) usedService[(int)Good.Net] += work;
    }

    private Fix64 HuntRateModifier(int civ, int partySize)
    {
        Fix64 modifier = Modifier(civ, "hunt");
        if (partySize < 2 && HasProject(civ, "COM-01"))
            modifier /= Fix64.Parse("1.1");
        return modifier;
    }

    private Fix64 ScavengeRate(SettlementState settlement, int partySize, Fix64 toolWork = default)
    {
        Fix64 rate = ActionRate("scavenge", Fix64.Parse("0.9"), settlement, "scavenge", partySize, toolWork);
        return HasProject(settlement.Civilization, "HUS-01") ? rate * Fix64.Parse("1.3") : rate;
    }

    private Fix64 LimitActionWorkByTool(SettlementState settlement, string action, Fix64 work,
        int huntPartySize = int.MaxValue)
    {
        // Tool service changes the rate after its supply is spent; it does not erase the rest of the assigned work.
        return Fix64.Max(Fix64.Zero, work);
    }

    private Fix64 AvailableToolWork(SettlementState settlement, Good good)
    {
        Fix64 quantity = settlement.Stores[(int)good];
        if (quantity < Fix64.One) return Fix64.Zero;
        Fix64 durability = ToolDurability(settlement, good);
        int wholeUnits = quantity.FloorToInt();
        Fix64 fractionalReserve = (quantity - Fix64.FromInt(wholeUnits)) * durability;
        Fix64 usableRemainder = settlement.ToolRemainingWork[(int)good] - fractionalReserve;
        return Fix64.Clamp(usableRemainder, Fix64.Zero, Fix64.FromInt(wholeUnits) * durability);
    }

    private void ScaleHuntWork(SettlementState settlement, Fix64 assignedWork, Fix64 appliedWork)
    {
        if (assignedWork <= Fix64.Zero || appliedWork >= assignedWork) return;
        Fix64 scale = appliedWork / assignedWork;
        foreach (FigureState figure in Residents(settlement.Id))
        {
            figure.HuntWorkThisSeason *= scale;
        }
    }

    private Fix64 ToolDurability(SettlementState settlement, Good good)
    {
        Fix64 durability = good switch
        {
        Good.Stick or Good.Club => Fix64.FromInt(4),
        Good.Basket or Good.FishingKit or Good.SpearThrower => Fix64.FromInt(8),
        Good.Spear => Fix64.FromInt(5),
        Good.Sickle or Good.Harpoon => Fix64.FromInt(6),
        Good.Bow or Good.Tool7 => Fix64.FromInt(10),
        Good.Net => Fix64.FromInt(12),
        Good.Tool1 => Fix64.One,
        Good.Tool2 or Good.Tool3 => Fix64.FromInt(2),
        Good.Tool4 => Fix64.FromInt(3),
        Good.Tool5 => Fix64.Parse("4.5"),
        Good.Tool6 => Fix64.FromInt(4),
        _ => Fix64.Zero,
        };
        if (durability > Fix64.Zero && HasProject(settlement.Civilization, "FIR-04") &&
            good is Good.Stick or Good.Club or Good.Spear or Good.Tool1 or Good.Tool2 or Good.Tool3 or Good.Tool4)
            durability *= Modifier(settlement.Civilization, "wooden_tool_durability");
        if (durability > Fix64.Zero && good is Good.Tool4 or Good.Spear)
            durability *= Modifier(settlement.Civilization, "hafted_tool_durability");
        if (durability > Fix64.Zero && good == Good.Tool5)
            durability *= Modifier(settlement.Civilization, "tool_durability");
        return durability;
    }

    private Fix64 ToolQuality(SettlementState settlement, Good good)
    {
        Fix64 quantity = settlement.Stores[(int)good];
        Fix64 durability = ToolDurability(settlement, good);
        if (quantity <= Fix64.Zero || durability <= Fix64.Zero) return Fix64.One;
        Fix64 activeQuantity = Fix64.Min(Fix64.One, quantity);
        Fix64 capacity = activeQuantity * durability;
        Fix64 untouched = (quantity - activeQuantity) * durability;
        Fix64 remaining = Fix64.Clamp(settlement.ToolRemainingWork[(int)good] - untouched,
            Fix64.Zero, capacity);
        return Fix64.Half + Fix64.Parse("0.7") * remaining / capacity;
    }

    private Fix64 AverageMethodToolQuality(SettlementState settlement, string action, int rung, Fix64 work)
    {
        Good primary = ToolForMethod(action, rung);
        if (primary == Good.Count) return Fix64.One;
        Span<Good> tools = stackalloc Good[2];
        tools[0] = primary;
        int toolCount = 1;
        if (action == "fish" && rung == 2) tools[toolCount++] = Good.Net;

        Fix64 available = work;
        Span<Fix64> quantities = stackalloc Fix64[2];
        Span<Fix64> remaining = stackalloc Fix64[2];
        Span<Fix64> durability = stackalloc Fix64[2];
        Span<Fix64> active = stackalloc Fix64[2];
        for (int i = 0; i < toolCount; i++)
        {
            Good good = tools[i];
            quantities[i] = settlement.Stores[(int)good];
            remaining[i] = settlement.ToolRemainingWork[(int)good];
            durability[i] = ToolDurability(settlement, good);
            available = Fix64.Min(available, AvailableToolWork(settlement, good));
        }
        if (available <= Fix64.Zero) return Fix64.One;

        Fix64 qualityWork = Fix64.Zero;
        Fix64 workRemaining = available;
        while (workRemaining > Fix64.Zero)
        {
            Fix64 segment = workRemaining;
            for (int i = 0; i < toolCount; i++)
            {
                active[i] = ActiveToolRemaining(quantities[i], remaining[i], durability[i]);
                while (quantities[i] >= Fix64.One && active[i] <= Fix64.Zero)
                {
                    quantities[i] -= Fix64.One;
                    active[i] = ActiveToolRemaining(quantities[i], remaining[i], durability[i]);
                }
                if (active[i] <= Fix64.Zero) return Fix64.One;
                segment = Fix64.Min(segment, active[i]);
            }

            Fix64 startA = QualityFromRemaining(active[0], durability[0]);
            Fix64 endA = QualityFromRemaining(active[0] - segment, durability[0]);
            Fix64 start = startA;
            Fix64 end = endA;
            if (toolCount == 2)
            {
                Fix64 startB = QualityFromRemaining(active[1], durability[1]);
                Fix64 endB = QualityFromRemaining(active[1] - segment, durability[1]);
                start = startA <= startB ? startA : startB;
                end = endA <= endB ? endA : endB;
                Fix64 differenceStart = startA - startB;
                Fix64 differenceEnd = endA - endB;
                if ((differenceStart < Fix64.Zero && differenceEnd > Fix64.Zero) ||
                    (differenceStart > Fix64.Zero && differenceEnd < Fix64.Zero))
                {
                    Fix64 crossingFraction = Fix64.Abs(differenceStart) /
                        (Fix64.Abs(differenceStart) + Fix64.Abs(differenceEnd));
                    Fix64 crossing = startA + (endA - startA) * crossingFraction;
                    Fix64 firstLower = differenceStart < Fix64.Zero ? startA : startB;
                    Fix64 secondLower = differenceEnd < Fix64.Zero ? endA : endB;
                    qualityWork += segment * crossingFraction * (firstLower + crossing) / Fix64.FromInt(2);
                    qualityWork += segment * (Fix64.One - crossingFraction) * (crossing + secondLower) / Fix64.FromInt(2);
                }
                else qualityWork += segment * (start + end) / Fix64.FromInt(2);
            }
            else qualityWork += segment * (start + end) / Fix64.FromInt(2);

            workRemaining -= segment;
            for (int i = 0; i < toolCount; i++)
            {
                remaining[i] -= segment;
                active[i] -= segment;
                if (active[i] <= Fix64.Zero) quantities[i] -= Fix64.One;
            }
        }
        return qualityWork / available;
    }

    private static Fix64 ActiveToolRemaining(Fix64 quantity, Fix64 remainingWork, Fix64 durability)
    {
        if (quantity < Fix64.One || durability <= Fix64.Zero) return Fix64.Zero;
        Fix64 untouched = (quantity - Fix64.One) * durability;
        return Fix64.Clamp(remainingWork - untouched, Fix64.Zero, durability);
    }

    private static Fix64 QualityFromRemaining(Fix64 remainingWork, Fix64 durability)
        => Fix64.Half + Fix64.Parse("0.7") * Fix64.Clamp(remainingWork, Fix64.Zero, durability) / durability;

    private void WearTool(SettlementState settlement, Good good, Fix64 work)
    {
        Fix64 durability = ToolDurability(settlement, good);
        if (durability <= Fix64.Zero || work <= Fix64.Zero) return;
        int index = (int)good;
        while (work > Fix64.Zero && settlement.Stores[index] >= Fix64.One)
        {
            Fix64 quantity = settlement.Stores[index];
            Fix64 activeQuantity = Fix64.Min(Fix64.One, quantity);
            Fix64 untouched = (quantity - activeQuantity) * durability;
            Fix64 remaining = Fix64.Clamp(settlement.ToolRemainingWork[index] - untouched,
                Fix64.Zero, activeQuantity * durability);
            Fix64 used = Fix64.Min(work, remaining);
            settlement.ToolRemainingWork[index] -= used;
            work -= used;
            if (remaining > used) break;
            settlement.Stores[index] -= activeQuantity;
            settlement.ToolRemainingWork[index] = Fix64.Max(Fix64.Zero, settlement.ToolRemainingWork[index]);
        }
    }

    private void ReplaceWornTools(SettlementState settlement)
    {
        for (int i = 0; i < (int)Good.Count; i++)
        {
            Good good = (Good)i;
            Fix64 durability = ToolDurability(settlement, good);
            if (durability <= Fix64.Zero || settlement.Stores[i] < Fix64.FromInt(2) ||
                ToolQuality(settlement, good) > Fix64.Parse("0.7")) continue;
            Fix64 untouched = (settlement.Stores[i] - Fix64.One) * durability;
            Fix64 wornRemaining = Fix64.Max(Fix64.Zero, settlement.ToolRemainingWork[i] - untouched);
            settlement.Stores[i] -= Fix64.One;
            settlement.ToolRemainingWork[i] -= wornRemaining;
        }
    }

    private static Good ToolForMethod(string action, int rung) => action switch
    {
        "forage" when rung == 1 => Good.Stick,
        "forage" when rung == 2 => Good.Basket,
        "forage" when rung == 3 => Good.Sickle,
        "scavenge" when rung == 1 => Good.Club,
        "hunt" when rung == 1 => Good.Spear,
        "hunt" when rung is 2 or 3 => Good.Tool4,
        "hunt" when rung == 4 => Good.SpearThrower,
        "hunt" when rung == 5 => Good.Bow,
        "fish" when rung == 1 => Good.Harpoon,
        "fish" when rung == 2 => Good.FishingKit,
        "chop" when rung == 1 => Good.Tool1,
        "chop" when rung == 2 => Good.Tool2,
        "chop" when rung == 3 => Good.Tool4,
        "chop" when rung == 4 => Good.Tool7,
        _ => Good.Count,
    };

    private Fix64 MethodToolQuality(SettlementState settlement, string action, int rung)
    {
        Good tool = ToolForMethod(action, rung);
        if (tool == Good.Count) return Fix64.One;
        Fix64 quality = ToolQuality(settlement, tool);
        if (action == "fish" && rung == 2)
            quality = Fix64.Min(quality, ToolQuality(settlement, Good.Net));
        return quality;
    }

    private void WearActionTool(SettlementState settlement, string action, Fix64 actionWork,
        Fix64 methodBaseRate, Fix64 outputModifier = default, int huntPartySize = int.MaxValue)
    {
        if (actionWork <= Fix64.Zero) return;
        if (outputModifier <= Fix64.Zero) outputModifier = Fix64.One;
        Fix64 remainingWork = actionWork;
        int highestRung = int.MaxValue;
        while (remainingWork > Fix64.Zero)
        {
            int rung = BestActionRungWithService(settlement, action, huntPartySize, highestRung);
            if (rung < 0)
            {
                if (action == "hunt")
                    WearActionTool(settlement, "scavenge", remainingWork, ActionBaseRate("scavenge", Fix64.Parse("0.9")),
                        HasProject(settlement.Civilization, "HUS-01") ? Fix64.Parse("1.3") : Fix64.One, huntPartySize);
                break;
            }
            Fix64 tranche = Fix64.Min(remainingWork, MethodToolService(settlement, action, rung));
            Fix64 methodRate = MethodRateAtRung(settlement, methodBaseRate, action, huntPartySize, rung, tranche) * outputModifier;
            Fix64 fallbackRate = ActionFallbackRate(settlement, action, huntPartySize, methodBaseRate, tranche) * outputModifier;
            if (methodRate <= fallbackRate)
            {
                highestRung = rung - 1;
                continue;
            }
            Good tool = ToolForMethod(action, rung);
            if (tool != Good.Count) WearTool(settlement, tool, tranche);
            if (action == "fish" && rung == 2) WearTool(settlement, Good.Net, tranche);
            remainingWork -= tranche;
            highestRung = rung - 1;
        }
    }

    private Fix64 GatherRate(SettlementState settlement, Fix64 baseRate, Fix64 toolWork = default)
    {
        if (toolWork <= Fix64.Zero || settlement.Stores[(int)Good.Tool1] < Fix64.One) return baseRate;
        Fix64 usefulToolWork = UsefulGatherToolWork(settlement, toolWork);
        if (usefulToolWork <= Fix64.Zero) return baseRate;
        Fix64 toolRate = baseRate * AverageMethodToolQuality(settlement, "chop", 1, usefulToolWork);
        return (toolRate * usefulToolWork + baseRate * (toolWork - usefulToolWork)) / toolWork;
    }

    private Fix64 UsefulGatherToolWork(SettlementState settlement, Fix64 work)
    {
        if (work <= Fix64.Zero || settlement.Stores[(int)Good.Tool1] < Fix64.One) return Fix64.Zero;
        Fix64 service = Fix64.Min(work, AvailableToolWork(settlement, Good.Tool1));
        return service > Fix64.Zero && AverageMethodToolQuality(settlement, "chop", 1, service) > Fix64.One
            ? service
            : Fix64.Zero;
    }

    private void WearGatherTool(SettlementState settlement, Fix64 work)
    {
        Fix64 usefulToolWork = UsefulGatherToolWork(settlement, work);
        if (usefulToolWork > Fix64.Zero) WearTool(settlement, Good.Tool1, usefulToolWork);
    }

    private bool HasRequiredTool(SettlementState settlement, string action, int rung)
    {
        // Chop rungs 5 and 6 (copper and bronze axes) are per-figure kits, never a settlement tool (docs/MVP/23 §1.3, §6.2).
        if (action == "chop" && rung >= 5) return false;
        if (action == "fish" && rung == 2)
            return HasGood(settlement, "G-FISHKIT") && HasGood(settlement, "G-NET");
        string? good = action switch
        {
            "forage" when rung == 1 => "G-STICK",
            "forage" when rung == 2 => "G-BASKET",
            "forage" when rung == 3 => "G-SICKLE",
            "scavenge" when rung == 1 => "G-CLUB",
            "hunt" when rung == 1 => "G-SPEAR",
            "hunt" when rung is 2 or 3 => "G-TOOL4",
            "hunt" when rung == 4 => "G-ATLATL",
            "hunt" when rung == 5 => "G-BOW",
            "fish" when rung == 1 => "G-HARPOON",
            "chop" when rung == 1 => "G-TOOL1",
            "chop" when rung == 2 => "G-TOOL2",
            "chop" when rung == 3 => "G-TOOL4",
            "chop" when rung == 4 => "G-TOOL7",
            _ => null,
        };
        if (good is null) return true;
        return HasGood(settlement, good);
    }

    private bool HasGood(SettlementState settlement, string id)
    {
        int index = GoodIndex(id);
        if (index < 0) return false;
        Fix64 minimum = ToolDurability(settlement, (Good)index) > Fix64.Zero ? Fix64.One : Fix64.Zero;
        return minimum > Fix64.Zero ? settlement.Stores[index] >= minimum : settlement.Stores[index] > Fix64.Zero;
    }

    private bool CanFish(SettlementState settlement)
        => HasProject(settlement.Civilization, "HNT-07") &&
           HasWaterAtSettlement(settlement) &&
           (HasRequiredTool(settlement, "fish", 1) ||
            HasProject(settlement.Civilization, "HNT-08") && HasRequiredTool(settlement, "fish", 2));

    private bool HasWaterAtSettlement(SettlementState settlement)
    {
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            if (HexGrid.Distance(settlement.SiteTile, tile, _world.Width) > 1) continue;
            WorldEconomyTile input = _world.Tile(tile);
            if (input.River || input.Lake || input.Coast || input.FreshWater) return true;
        }
        return false;
    }

    private bool CanFishTile(SettlementState settlement, int tile)
    {
        if (DiscoveryChain && OffshoreFleet(settlement) && FleetWater(settlement, tile)) return true;
        if (!CanFish(settlement) || _world.Tile(tile).FishGrowthPerYear <= Fix64.Zero) return false;
        WorldEconomyTile input = _world.Tile(tile);
        int distance = HexGrid.Distance(settlement.SiteTile, tile, _world.Width);
        if (input.Lake) return HasProject(settlement.Civilization, "SEA-02") && distance <= 2;
        if (distance <= 1) return true;
        return distance == 2 && input.Coast && HasProject(settlement.Civilization, "SEA-03");
    }

    private Fix64 FishTileRate(SettlementState settlement, int tile, Fix64 baseRate)
        => DiscoveryChain && OffshoreFleet(settlement) && FleetWater(settlement, tile) ? baseRate * FleetFishRate * TrawlerFactor(settlement) :
           CanFishTile(settlement, tile) && HexGrid.Distance(settlement.SiteTile, tile, _world.Width) > 1
            ? baseRate * Fix64.Parse("1.5")
            : baseRate;

    private bool HasAccessibleFishInRange(SettlementState settlement)
    {
        foreach (int tile in RangeTiles(settlement.SiteTile))
            if (_fishStock[tile] > Fix64.Zero && CanFishTile(settlement, tile)) return true;
        return false;
    }

    private static bool IsLandBiome(int biomeId)
        => biomeId != (int)Biome.Ocean && biomeId != (int)Biome.Coast;

    // Modifier(civ, stat) multiplies every completed project's effect on a stat. It is asked for thousands of times a
    // season and only changes when a project completes, so each civilization keeps the answers it has worked out.
    private string?[][]? _modifierKeys;
    private Fix64[][]? _modifierValues;
    private int[]? _modifierCounts;
    // Hazard modifiers are keyed by the fixed set of causes used in seasonal mortality.
    // Injury has a separate adult-exposure slot because hunter effects apply only there.
    private Fix64[][]? _causeModifierValues;
    private bool[][]? _causeModifierValid;
    private Fix64[][]? _outbreakHazardModifierValues;
    private bool[][]? _outbreakHazardModifierValid;

    private static int CauseModifierSlot(string cause, bool adultExposure)
    {
        int causeSlot = cause switch
        {
            "exposure" => 0,
            "injury" => 1,
            "maternal" => 2,
            "endemic" => 3,
            "epidemic" => 4,
            "starvation" => 5,
            "predators" => 6,
            "violence" => 7,
            "child" => 8,
            "age0" => 9,
            "senescence" => 10,
            _ => -1,
        };
        return causeSlot < 0 ? -1 : causeSlot * 2 + (adultExposure ? 1 : 0);
    }

    private void ClearModifierCache(int civ)
    {
        if (_modifierCounts is not null) _modifierCounts[civ] = 0;
        if (_methodMultCache is not null) _methodMultCache[civ] = null;
        if (_causeModifierValid is not null && _causeModifierValid[civ] is { } causeValid) Array.Clear(causeValid);
        if (_outbreakHazardModifierValid is not null && _outbreakHazardModifierValid[civ] is { } outbreakValid)
            Array.Clear(outbreakValid);
    }

    private Fix64 Modifier(int civ, string stat)
    {
        _modifierKeys ??= new string?[_completedProjects.Length][];
        _modifierValues ??= new Fix64[_completedProjects.Length][];
        _modifierCounts ??= new int[_completedProjects.Length];
        string?[] keys = _modifierKeys[civ] ??= new string?[64];
        Fix64[] values = _modifierValues[civ] ??= new Fix64[64];
        int count = _modifierCounts[civ];
        int low = 0, high = count - 1;
        while (low <= high)
        {
            int mid = (low + high) >> 1;
            int order = string.CompareOrdinal(keys[mid], stat);
            if (order == 0) return values[mid];
            if (order < 0) low = mid + 1; else high = mid - 1;
        }
        Fix64 computed = ComputeModifier(civ, stat);
        if (count == keys.Length)
        {
            Array.Resize(ref keys, count * 2);
            Array.Resize(ref values, count * 2);
            _modifierKeys[civ] = keys;
            _modifierValues[civ] = values;
        }
        for (int i = count; i > low; i--) { keys[i] = keys[i - 1]; values[i] = values[i - 1]; }
        keys[low] = stat;
        values[low] = computed;
        _modifierCounts[civ] = count + 1;
        return computed;
    }

    private Fix64 ComputeModifier(int civ, string stat)
    {
        Fix64 multiplier = Fix64.One;
        Fix64 newton = NewtonStrength(civ); // INQ-09 (Discovery): exactly 1 everywhere else
        Fix64 breeding = BreedingStrength(civ); // INQ-13 (Industry): exactly 1 everywhere else
        for (int i = 0; i < _content.Effects.Length; i++)
        {
            EconomyEffect effect = _content.Effects[i];
            if (effect.Kind != "mod" || effect.Stat != stat || effect.Value is null || !_completedProjects[civ][effect.ProjectIndex]) continue;
            Fix64 value = effect.Value.Value;
            if (newton != Fix64.One) value = NewtonLift(newton, _content.Projects[effect.ProjectIndex].Id, effect.Operation, value);
            if (breeding != Fix64.One) value = BreedingLift(breeding, _content.Projects[effect.ProjectIndex].Id, effect.Operation, value);
            multiplier *= effect.Operation switch
            {
                "pct" => Fix64.One + value,
                "mult" or "set" => value,
                _ => Fix64.One,
            };
        }
        return Fix64.Max(Fix64.Zero, multiplier);
    }

    private Fix64 SustainableHuntLimit(SettlementState settlement)
    {
        Fix64 annual = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile)) annual += HerdFoodGrowthPerYear(tile);
        Fix64 share = HuntShare(settlement.Civilization);
        return annual * share / 4;
    }

    private Fix64 SustainableHuntLimit(WildHerdState herd, int civ)
    {
        Fix64 annualRate = Fix64.FromRatio(_world.Herd(herd.Id).AnnualGrowthPercent, 100);
        if (_wildfireSeasonsRemaining[herd.CurrentTile] > 0) annualRate *= Fix64.Parse("1.3");
        return herd.CurrentAnimals * annualRate * MeatPerAnimal(herd.Species) * HuntShare(civ) / 4;
    }

    private Fix64 HuntShare(int civ)
    {
        Fix64 share = HasProject(civ, "HNT-04") ? Fix64.Parse("0.48") :
            HasProject(civ, "HNT-03") ? Fix64.Parse("0.44") :
            HasProject(civ, "HNT-02") ? Fix64.Parse("0.42") : Fix64.FromRatio(2, 5);
        if (HasProject(civ, "HUS-01")) share *= Fix64.Parse("1.1");
        return Fix64.Min(Fix64.One, share);
    }

    private bool HasResourceInRange(SettlementState settlement, Fix64[] stock)
    {
        foreach (int tile in RangeTiles(settlement.SiteTile)) if (stock[tile] > Fix64.Zero) return true;
        return false;
    }

    private Fix64 WeirUpkeepBudget(SettlementState settlement, Fix64 totalWork)
        => CanUseWeir(settlement)
            ? Fix64.Min(totalWork, Fix64.FromInt(UsableWeirCount(settlement)) * Fix64.Parse("0.1"))
            : Fix64.Zero;

    private bool CanUseWeir(SettlementState settlement)
        => HasProject(settlement.Civilization, "HNT-09") && UsableWeirCount(settlement) > 0;

    private int UsableWeirCount(SettlementState settlement)
    {
        if (!HasProject(settlement.Civilization, "HNT-09")) return 0;
        return CountOwnedWeirs(settlement);
    }

    private bool HasUnownedRiverTileInRange(SettlementState settlement)
    {
        foreach (int tile in RangeTiles(settlement.SiteTile))
            if (_weirOwner[tile] < 0 && _world.Tile(tile).River &&
                _world.Tile(tile).FishGrowthPerYear > Fix64.Zero) return true;
        return false;
    }

    private bool CanPlaceWeir(SettlementState settlement)
    {
        if (!HasUnownedRiverTileInRange(settlement)) return false;
        // Rebuilds always assign tiles in settlement-id order. Check the resulting
        // global assignment before accepting a new weir, so no existing structure
        // loses its river tile when settlement ranges overlap.
        settlement.Structures[(int)Structure.Weir]++;
        RebuildWeirOwnership();
        bool allPlaced = true;
        foreach (SettlementState existing in _settlements)
            if (CountOwnedWeirs(existing) != existing.Structures[(int)Structure.Weir])
            { allPlaced = false; break; }
        settlement.Structures[(int)Structure.Weir]--;
        RebuildWeirOwnership();
        return allPlaced;
    }

    private int CountOwnedWeirs(SettlementState settlement)
    {
        int count = 0;
        foreach (int tile in RangeTiles(settlement.SiteTile))
            if (_weirOwner[tile] == settlement.Id) count++;
        return count;
    }

    private void RebuildWeirOwnership()
    {
        Array.Fill(_weirOwner, -1);
        foreach (SettlementState settlement in _settlements)
        {
            int remaining = settlement.Structures[(int)Structure.Weir];
            if (remaining <= 0) continue;
            foreach (int tile in RangeTiles(settlement.SiteTile))
            {
                WorldEconomyTile input = _world.Tile(tile);
                if (_weirOwner[tile] >= 0 || !input.River || input.FishGrowthPerYear <= Fix64.Zero) continue;
                _weirOwner[tile] = settlement.Id;
                if (--remaining == 0) break;
            }
        }
    }

    private bool IsServicedWeirTile(SettlementState settlement, int targetTile)
        => _weirOwner[targetTile] == settlement.Id;

    private static Fix64 OrchardUpkeepBudget(SettlementState settlement, Fix64 totalWork)
        => Fix64.Min(totalWork, Fix64.FromInt(settlement.OrchardPlots.Count) * Fix64.FromRatio(1, 40));

    private Fix64 WeirCatch(SettlementState settlement, Fix64 upkeepWork, int season, bool forecast)
    {
        int weirs = UsableWeirCount(settlement);
        if (weirs == 0 || upkeepWork <= Fix64.Zero) return Fix64.Zero;
        Fix64 upkeepShare = Fix64.Min(Fix64.One, upkeepWork / (Fix64.FromInt(weirs) * Fix64.Parse("0.1")));
        Fix64 caught = Fix64.Zero;
        foreach (int tile in RangeTiles(settlement.SiteTile))
        {
            WorldEconomyTile input = _world.Tile(tile);
            if (_weirOwner[tile] != settlement.Id) continue;
            Fix64 target = Fix64.FromInt(2) * upkeepShare;
            if (season == 2 && input.SalmonRun) target *= Fix64.FromInt(3);
            Fix64 available = forecast
                ? Fix64.Min(_fishStock[tile] + SeasonalFishRegrowth(tile, season), input.InitialFish + input.TotalFishGrowthPerYear)
                : _fishStock[tile];
            Fix64 take = Fix64.Min(target, available);
            if (!forecast) _fishStock[tile] -= take;
            caught += take;
            if (--weirs == 0) break;
        }
        if (!forecast) settlement.Stores[(int)Good.Fish] += caught;
        return caught;
    }

    private ReadOnlySpan<int> RangeTiles(int center) => _rangeTiles[center];

    private bool IsWithinRange(int center, int target)
    {
        foreach (int tile in RangeTiles(center))
            if (tile == target) return true;
        return false;
    }

    private static int[] BuildRiverComponents(WorldEconomyInput world)
    {
        int[] componentByTile = new int[world.TileCount];
        Array.Fill(componentByTile, -1);
        var queue = new Queue<int>();
        Span<int> neighbors = stackalloc int[6];
        for (int tile = 0; tile < world.TileCount; tile++)
        {
            if (!world.Tile(tile).River || componentByTile[tile] >= 0) continue;
            int component = tile; // ascending scan makes this the stable minimum tile id
            componentByTile[tile] = component;
            queue.Enqueue(tile);
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                int count = HexGrid.Neighbors(current, world.Width, world.Height, neighbors);
                for (int i = 0; i < count; i++)
                {
                    int next = neighbors[i];
                    if (!world.Tile(next).River || componentByTile[next] >= 0) continue;
                    componentByTile[next] = component;
                    queue.Enqueue(next);
                }
            }
        }
        return componentByTile;
    }

    private static int[][] BuildRangeTiles(WorldEconomyInput world, int radius)
    {
        var ranges = new int[world.TileCount][];
        var visited = new int[world.TileCount];
        int[] queue = new int[1 + 3 * radius * (radius + 1)];
        Span<int> neighbors = stackalloc int[6];
        for (int center = 0; center < world.TileCount; center++)
        {
            int marker = center + 1;
            int head = 0, tail = 1;
            queue[0] = center;
            visited[center] = marker;
            while (head < tail)
            {
                int tile = queue[head++];
                if (HexGrid.Distance(center, tile, world.Width) == radius) continue;
                int count = HexGrid.Neighbors(tile, world.Width, world.Height, neighbors);
                for (int i = 0; i < count; i++)
                {
                    int next = neighbors[i];
                    if (visited[next] == marker) continue;
                    visited[next] = marker;
                    queue[tail++] = next;
                }
            }
            Array.Sort(queue, 0, tail);
            ranges[center] = new int[tail];
            Array.Copy(queue, ranges[center], tail);
        }
        return ranges;
    }

    private Fix64 WorkCapacity(FigureState figure)
    {
        // A levy host stands and does no work (docs/MVP/22 §4.3).
        if (_idle.Count > 0 && IsIdle(figure.Id)) return Fix64.Zero;
        Fix64 work = BaseWorkCapacity(figure);
        // From KEY-3 Cohesion sets the pace: ×(1 + 0.15 (C − 65) ÷ 35), 0.85–1.15 (docs/MVP/22 §8.3); exactly 1 before it.
        if ((uint)figure.SettlementId < (uint)_settlements.Count && _settlements[figure.SettlementId].Civic is { } c && c.WorkMult != Fix64.One)
            work *= c.WorkMult;
        if ((uint)figure.SettlementId < (uint)_settlements.Count)
        {
            SettlementState settlement = _settlements[figure.SettlementId];
            work *= ClockTowerWorkFactor(settlement);
            if (ModernChain) work *= ModernGridWorkFactor(settlement);
        }
        return work;
    }

    private static Fix64 BaseWorkCapacity(FigureState figure)
    {
        if (figure.Age < 10) return Fix64.Zero;
        if (figure.Age < 14) return Fix64.Parse("0.3") * figure.Health;
        if (figure.Age >= 45) return Fix64.Half * figure.Health;
        return figure.Health;
    }

    private static void Assign(FigureState figure, EconomyJob job, Fix64 work)
    {
        if (figure.Job == EconomyJob.None) figure.Job = job;
        figure.WorkThisSeason += work;
    }

    private static string GoodId(Good good) => good switch
    {
        Good.Plant => "G-PLANT", Good.Meat => "G-MEAT", Good.Roots => "G-ROOT", Good.Nuts => "G-NUTS",
        Good.WildGrain => "G-WGRAIN", Good.Grain => "G-GRAIN", Good.Fish => "G-FISH", Good.DriedFood => "G-DRIED",
        Good.Wood => "G-WOOD", Good.Stone => "G-STONE", Good.Flint => "G-FLINT", Good.Clay => "G-CLAY", Good.Fiber => "G-FIBER",
        Good.Hide => "G-HIDE", Good.Bone => "G-BONE", Good.Cord => "G-CORD", Good.Leather => "G-LEATHER",
        Good.Wrap => "G-WRAP", Good.Tailored => "G-TAILORED",
        Good.ClothGarment => "G-GARMENT",
        Good.Fruit => "G-FRUIT", Good.Straw => "G-STRAW", Good.Sapling => "G-SAPLING", Good.Mudbrick => "G-BRICK",
        Good.Stick => "G-STICK", Good.Club => "G-CLUB", Good.Spear => "G-SPEAR", Good.Basket => "G-BASKET",
        Good.Sickle => "G-SICKLE", Good.Tool1 => "G-TOOL1", Good.Tool2 => "G-TOOL2", Good.Tool3 => "G-TOOL3",
        Good.Tool4 => "G-TOOL4", Good.Tool5 => "G-TOOL5", Good.Tool6 => "G-TOOL6", Good.Tool7 => "G-TOOL7",
        Good.SpearThrower => "G-ATLATL", Good.Bow => "G-BOW", Good.Harpoon => "G-HARPOON",
        Good.FishingKit => "G-FISHKIT", Good.Net => "G-NET",
        _ => "",
    };

    private int GoodIndex(string id)
    {
        for (int i = 0; i < (int)Good.Count; i++) if (GoodId((Good)i) == id) return i;
        return -1;
    }

    public ulong ComputeChecksum()
    {
        var hash = new StateHasher();
        if (_gentleStart) hash.Add(0x47454E544C455354UL); // Keep the legacy default-false checksum stream unchanged.
        if (_holdSettlements) hash.Add(0x484F4C4446495854UL); // fixtures only
        if (_holdPopulation) hash.Add(0x484F4C44504F5055UL); // fixtures only
        hash.Add(_seed); hash.Add(_tick); hash.Add(_seasonsCompleted); hash.Add(_nextFigureId);
        hash.Add(_world.Fingerprint); hash.Add(_contentFingerprint); hash.Add(_lastWinterWasHarsh); hash.Add(_winterForageMultiplier);
        hash.Add(_archetypes.Length); foreach (EconomyArchetype archetype in _archetypes) hash.Add((byte)archetype);
        hash.Add(_forageStock); hash.Add(_herdFoodStock); hash.Add(_woodStock); hash.Add(_fishStock);
        hash.Add(_stoneStock); hash.Add(_clayStock); hash.Add(_flintStock);
        bool surfaceMineralsUnlocked = false;
        for (int civ = 0; civ < _completedProjects.Length; civ++)
            if (HasProject(civ, "MIN-01")) { surfaceMineralsUnlocked = true; break; }
        if (surfaceMineralsUnlocked) { hash.Add(0x4F4348524553544FUL); hash.Add(_ochreStock); }
        hash.Add(_soil);
        foreach (byte seasons in _wildfireSeasonsRemaining) hash.Add(seasons);
        hash.Add(_wildHerds.Length);
        foreach (WildHerdState herd in _wildHerds)
        {
            hash.Add(herd.Id); hash.Add((byte)herd.Species); hash.Add(herd.HomeTile); hash.Add(herd.CurrentTile);
            hash.Add(herd.CurrentAnimals); hash.Add(herd.Fear); hash.Add(herd.AwaySeasons);
            hash.Add(herd.LastHuntCrashCivilization);
            hash.Add(herd.TamingYear); hash.Add(herd.TamingLimitThisYear); hash.Add(herd.TamedThisYear);
        }
        foreach (int owner in _fieldOwner) hash.Add(owner);
        foreach (bool pending in _tendedStandYieldBonus) hash.Add(pending);
        for (int civ = 0; civ < _completedProjects.Length; civ++)
            for (int i = 0; i < _completedProjects[civ].Length; i++) hash.Add(_completedProjects[civ][i]);
        hash.Add(_settlements.Count);
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState s = _settlements[i];
            hash.Add(s.Id); hash.Add(s.Civilization); hash.Add(s.SiteTile); hash.Add(s.FoodSecurity);
            hash.Add(s.LateWinterForecast); hash.Add(s.LateWinterFoodShare); hash.Add(s.FarmWorkThisYear);
            // Keep the pre-Bronze checksum stream stable. Fortification slots extend the structure
            // array, and the appended enum members move Count (the old no-build sentinel).
            // They are unreachable until KEY-3, so hash them only once the Bronze simulation is live.
            byte buildTarget = s.BuildTarget == Structure.Count
                ? (_bronzeActive ? StructureNoneHashed : (byte)Structure.Hillfort) : (byte)s.BuildTarget;
            hash.Add(s.BuildProgress); hash.Add(s.DryingMudbrick); hash.Add(buildTarget); hash.Add(s.Fissions); hash.Add(s.LastFissionSeason);
            if (s.LastIronHolderShareSeason != -1000)
            { hash.Add(0x49524F4E53484152UL); hash.Add(s.LastIronHolderShareSeason); }
            hash.Add(s.Cohesion);
            if (ModernChain) hash.Add(s.TerritoryCohesion);
            hash.Add(s.Stores);
            if (HasProject(s.Civilization, "MIN-01")) { hash.Add(0x535552464F434852UL); hash.Add(s.SurfaceOchre); }
            int hashedStructures = _bronzeActive ? StructureKindsFirst : (int)Structure.Hillfort;
            for (int structure = 0; structure < hashedStructures; structure++) hash.Add(s.Structures[structure]);
            // Kinds added after the first checksums were fixed enter the stream only while they stand, so a match that raises none keeps its checksum.
            for (int structure = StructureKindsFirst; structure < s.Structures.Length; structure++)
                if (s.Structures[structure] > 0) { hash.Add(structure); hash.Add(s.Structures[structure]); }
            if (!_bronzeActive && s.Structures[(int)Structure.Palisade] > 0)
            { hash.Add((int)Structure.Palisade); hash.Add(s.Structures[(int)Structure.Palisade]); }
            hash.Add(s.DomesticSmallStock); hash.Add(s.DomesticCattle); hash.Add(s.DomesticPigs);
            hash.Add(s.ToolRemainingWork);
            hash.Add(s.FissionPending); hash.Add(s.FireLit); hash.Add(s.FireKeeperId); hash.Add(s.UnattendedFireTicks);
            if (_bronzeActive) hash.Add(s.UnderInvestment);
            hash.Add(s.FieldTiles.Count); foreach (int tile in s.FieldTiles) hash.Add(tile);
            hash.Add(s.OrchardPlots.Count);
            foreach (OrchardPlot orchard in s.OrchardPlots) { hash.Add(orchard.Tile); hash.Add(orchard.AgeSeasons); }
        }
        bool hasScoutPolicyOverride = false;
        foreach (SettlementState settlement in _settlements)
            if (settlement.ScoutPolicy != ScoutPolicy.Auto) { hasScoutPolicyOverride = true; break; }
        if (hasScoutPolicyOverride)
        {
            hash.Add(0x53434F5554504F4CUL); // "SCOUTPOL"
            foreach (SettlementState settlement in _settlements) hash.Add((byte)settlement.ScoutPolicy);
        }
        hash.Add(_figures.Count);
        for (int i = 0; i < _figures.Count; i++)
        {
            FigureState f = _figures[i];
            hash.Add(f.Id); hash.Add(f.Civilization); hash.Add(f.SettlementId); hash.Add(f.Age); hash.Add(f.Female);
            hash.Add(f.Health); hash.Add(f.Hunger); hash.Add(f.Warmth); hash.Add(f.Rest); hash.Add(f.Belonging);
            hash.Add(f.PregnancySeasons); hash.Add((byte)f.Job); hash.Add(f.WorkThisSeason);
            hash.Add(f.HuntWorkThisSeason); hash.Add(f.HuntingInjuryHazard);
            hash.Add(f.IllnessSeasons); hash.Add(f.WoundSeasons); hash.Add(f.DiseaseTreated);
            hash.Add(f.WoundTreated); hash.Add(f.MidwifeAttended); hash.Add(f.CareRolesThisSeason);
            hash.Add(f.CareWorkThisSeason); hash.Add(f.FireWorkThisSeason);
            hash.Add(f.SkillLevels.Length); foreach (byte level in f.SkillLevels) hash.Add(level);
            hash.Add(f.SkillPractice.Length); foreach (Fix64 practice in f.SkillPractice) hash.Add(practice);
        }
        bool nonDefaultFissionScale = false;
        foreach (Fix64 scale in _fissionThresholdScale)
            if (scale != Fix64.One) { nonDefaultFissionScale = true; break; }
        if (FiefChain && nonDefaultFissionScale)
        {
            hash.Add(0x46495353494F4E53UL); // FISSIONS
            hash.Add(_fissionThresholdScale.Length);
            foreach (Fix64 scale in _fissionThresholdScale) hash.Add(scale);
        }
        foreach (int deaths in _lastDeathsByCause) hash.Add(deaths);
        hash.Add(_lastDeathsByCauseAndAgeBand);
        hash.Add(_lastExpectedHazardsByCauseAndAgeBand);
        hash.Add(_lastExpectedHazardsByExactAgeAndCause);
        hash.Add(_lastExpectedWinterShortfallByExactAge);
        HashBronze(ref hash);
        HashIron(ref hash);
        HashFiefKnowHow(ref hash);
        HashFiefGoods(ref hash);
        HashDiscoveryGoods(ref hash);
        HashSteam(ref hash);
        HashSoot(ref hash);
        HashIndustryGoods(ref hash);
        HashPollution(ref hash);
        HashUnrest(ref hash);
        HashDecrees(ref hash);
        HashBuildFocus(ref hash);
        HashModernGrid(ref hash);
        HashModernClimate(ref hash);
        HashModernOilGoods(ref hash);
        HashModernOpenPitScars(ref hash);
        HashModernNuclearWorld(ref hash);
        HashModernFalloutMortality(ref hash);
        return hash.Finish();
    }

    public void WriteSnapshot(BinaryWriter writer)
    {
        writer.Write(0x45434F4E); writer.Write(ModernChain ? ModernSnapshotVersion : FiefChain ? FiefSnapshotVersion : IronChain ? IronSnapshotVersion : SnapshotVersion); writer.Write(_seed);
        writer.Write(_world.Fingerprint); writer.Write(_world.DepositFingerprint); writer.Write(_contentFingerprint);
        writer.Write(_gentleStart);
        writer.Write(_archetypes.Length); foreach (EconomyArchetype archetype in _archetypes) writer.Write((byte)archetype);
        writer.Write(_tick);
        writer.Write(_seasonsCompleted); writer.Write(_nextFigureId); writer.Write(_lastWinterWasHarsh); writer.Write(_winterForageMultiplier.Raw);
        WriteFixArray(writer, _forageStock); WriteFixArray(writer, _herdFoodStock); WriteFixArray(writer, _woodStock);
        WriteFixArray(writer, _fishStock); WriteFixArray(writer, _stoneStock); WriteFixArray(writer, _clayStock);
        WriteFixArray(writer, _flintStock); WriteFixArray(writer, _ochreStock); WriteFixArray(writer, _soil);
        writer.Write(_wildfireSeasonsRemaining.Length);
        foreach (byte seasons in _wildfireSeasonsRemaining) writer.Write(seasons);
        writer.Write(_wildHerds.Length);
        foreach (WildHerdState herd in _wildHerds)
        {
            writer.Write(herd.Id); writer.Write((byte)herd.Species); writer.Write(herd.HomeTile); writer.Write(herd.CurrentTile);
            writer.Write(herd.CurrentAnimals.Raw); writer.Write(herd.Fear.Raw); writer.Write(herd.AwaySeasons);
            writer.Write(herd.LastHuntCrashCivilization);
            writer.Write(herd.TamingYear); writer.Write(herd.TamingLimitThisYear.Raw); writer.Write(herd.TamedThisYear.Raw);
        }
        writer.Write(_fieldOwner.Length); foreach (int owner in _fieldOwner) writer.Write(owner);
        writer.Write(_tendedStandYieldBonus.Length);
        foreach (bool pending in _tendedStandYieldBonus) writer.Write(pending);
        writer.Write(_completedProjects.Length);
        for (int civ = 0; civ < _completedProjects.Length; civ++)
        {
            writer.Write(_completedProjects[civ].Length);
            foreach (bool completed in _completedProjects[civ]) writer.Write(completed);
        }
        writer.Write(_settlements.Count);
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState s = _settlements[i];
            writer.Write(s.Id); writer.Write(s.Civilization); writer.Write(s.SiteTile); WriteFixArray(writer, s.Stores);
            writer.Write(s.SurfaceOchre.Raw);
            WriteFixArray(writer, s.ToolRemainingWork);
            foreach (int count in s.Structures) writer.Write(count);
            writer.Write(s.FieldTiles.Count); foreach (int tile in s.FieldTiles) writer.Write(tile);
            writer.Write(s.OrchardPlots.Count);
            foreach (OrchardPlot orchard in s.OrchardPlots) { writer.Write(orchard.Tile); writer.Write(orchard.AgeSeasons); }
            writer.Write(s.FoodSecurity.Raw); writer.Write(s.LastSeasonFoodStoresBeforeConsumption.Raw);
            writer.Write(s.LateWinterForecast.Raw); writer.Write(s.LateWinterFoodShare.Raw);
            writer.Write(s.FarmWorkThisYear.Raw); writer.Write(s.BuildProgress.Raw); writer.Write(s.DryingMudbrick.Raw); writer.Write((byte)s.BuildTarget);
            writer.Write(s.Fissions); writer.Write(s.LastFissionSeason); writer.Write(s.Cohesion.Raw); writer.Write(s.FissionPending);
            writer.Write(s.LastIronHolderShareSeason);
            writer.Write(s.DomesticSmallStock.Raw); writer.Write(s.DomesticCattle.Raw); writer.Write(s.DomesticPigs.Raw);
            writer.Write(s.FireLit); writer.Write(s.FireKeeperId); writer.Write(s.UnattendedFireTicks);
            writer.Write(s.UnderInvestment);
            writer.Write((byte)s.ScoutPolicy);
        }
        writer.Write(_figures.Count);
        for (int i = 0; i < _figures.Count; i++)
        {
            FigureState f = _figures[i];
            writer.Write(f.Id); writer.Write(f.Civilization); writer.Write(f.SettlementId); writer.Write(f.Age); writer.Write(f.Female);
            writer.Write(f.Health.Raw); writer.Write(f.Hunger.Raw); writer.Write(f.Warmth.Raw); writer.Write(f.Rest.Raw);
            writer.Write(f.Belonging.Raw); writer.Write(f.PregnancySeasons); writer.Write((byte)f.Job); writer.Write(f.WorkThisSeason.Raw);
            writer.Write(f.HuntWorkThisSeason.Raw); writer.Write(f.HuntingInjuryHazard.Raw);
            writer.Write(f.IllnessSeasons); writer.Write(f.WoundSeasons); writer.Write(f.DiseaseTreated);
            writer.Write(f.WoundTreated); writer.Write(f.MidwifeAttended); writer.Write(f.CareRolesThisSeason);
            writer.Write(f.CareWorkThisSeason.Raw); writer.Write(f.FireWorkThisSeason.Raw);
            writer.Write(f.SkillLevels.Length);
            for (int skill = 0; skill < f.SkillLevels.Length; skill++)
            {
                writer.Write(f.SkillLevels[skill]);
                writer.Write(f.SkillPractice[skill].Raw);
            }
        }
        foreach (int deaths in _lastDeathsByCause) writer.Write(deaths);
        foreach (int deaths in _lastDeathsByCauseAndAgeBand) writer.Write(deaths);
        foreach (Fix64 hazard in _lastExpectedHazardsByCauseAndAgeBand) writer.Write(hazard.Raw);
        foreach (Fix64 hazard in _lastExpectedHazardsByExactAgeAndCause) writer.Write(hazard.Raw);
        foreach (Fix64 hazard in _lastExpectedWinterShortfallByExactAge) writer.Write(hazard.Raw);
        // Last season's deaths, which research reads as the disease signal until the next season end: without them a
        // resumed match's Council picks differently for the rest of the season.
        writer.Write(_lastDeathEvents.Count);
        foreach (EconomyDeathEvent d in _lastDeathEvents)
        {
            writer.Write(d.FigureId); writer.Write(d.Civilization); writer.Write(d.SettlementId); writer.Write(d.Age);
            writer.Write(d.Female); writer.Write(d.PregnancySeasons); writer.Write((int)d.Cause);
            writer.Write(d.TotalHazard.Raw); writer.Write(d.EndemicHazard.Raw); writer.Write(d.EpidemicHazard.Raw);
            writer.Write(d.StarvationHazard.Raw); writer.Write(d.ExposureHazard.Raw); writer.Write(d.InjuryHazard.Raw);
            writer.Write(d.PredatorsHazard.Raw); writer.Write(d.ViolenceHazard.Raw); writer.Write(d.SenescenceHazard.Raw);
            writer.Write(d.WinterShortfallHazard.Raw);
            if (ModernChain) writer.Write(d.NuclearFalloutHazard.Raw);
        }
        WriteBronze(writer);
        WriteBuildFocus(writer); // before the Iron block, so a Bronze economy reading an Iron snapshot still ends with unread bytes
        WriteIron(writer);
        WriteFiefKnowHow(writer);
        WriteFiefGoods(writer);
        WriteDiscoveryGoods(writer);
        WriteSteam(writer);
        WriteSoot(writer);
        WriteIndustryGoods(writer);
        WritePollution(writer);
        WriteUnrest(writer);
        WriteToolWorkFlags(writer);
        if (FiefChain)
        {
            writer.Write(0x53495346); // FISS
            writer.Write(_fissionThresholdScale.Length);
            foreach (Fix64 scale in _fissionThresholdScale) writer.Write(scale.Raw);
        }
        WriteModernGrid(writer);
        WriteModernClimate(writer);
        WriteModernOilGoods(writer);
        WriteModernOpenPitScars(writer);
        WriteModernNuclearWorld(writer);
        WriteModernFalloutMortality(writer);
        if (ModernChain) WriteModernTerritoryCohesion(writer);
    }

    public void ReadSnapshot(BinaryReader reader)
    {
        // Parse and validate off to the side so malformed snapshots cannot leave this model half-mutated.
        var candidate = new LivingEconomyModel(_seed, _content, _world, _archetypes, _gentleStart, _contentFingerprintMode) { MaxEra = MaxEra, IronChain = IronChain, FiefChain = FiefChain, DiscoveryChain = DiscoveryChain, IndustryChain = IndustryChain, ModernChain = ModernChain };
        candidate.ReadSnapshotCore(reader);
        CopySnapshotStateFrom(candidate);
    }

    private void ReadSnapshotCore(BinaryReader reader)
    {
        int magic = reader.ReadInt32();
        int version = reader.ReadInt32();
        if (magic != 0x45434F4E || (FiefChain ? version != ModernSnapshotVersion && version != ModernPreNuclearWinterDurationSnapshotVersion && version != ModernPreTerritoryCohesionSnapshotVersion && version != ModernPreArcFurnaceSnapshotVersion && version != ModernPreAquacultureSnapshotVersion && version != ModernPreFalloutMortalitySnapshotVersion && version != ModernPreBauxiteReserveSnapshotVersion && version != ModernPreLaunchSnapshotVersion && version != 62 && version != ModernAirfieldSnapshotVersion && version != ModernMaterialsSnapshotVersion && version != ModernTransportSnapshotVersion && version != ModernReactorSnapshotVersion && version != ModernPreviousSnapshotVersion && version != ModernPreOpenPitSnapshotVersion && version != ModernResearchLabSnapshotVersion && version != ModernOilSnapshotVersion && version != 52 && version != ModernGridSnapshotVersion && version != FiefSnapshotVersion && version != 49 && version != 48 && version != 47 && version != 46 && version != 45 && version != 44 && version != 43 && version != 42 && version != 41 && version != 40 && version != 61 : version != SnapshotVersion && version != IronSnapshotVersion)) // a Bronze economy may read an Iron save's Bronze prefix (tested); MatchModel rejects the cross-mode save
            throw new InvalidDataException("Unsupported living-economy snapshot.");
        if (FiefChain) FiefSnapshotVersionForRestore = version;
        _toolWorkTailPresent = FiefChain ? version >= 49 : IronChain && version >= IronSnapshotVersion;
        _fiefKnowHowNeedsMigration = FiefChain && version == 40;
        _fiefCraftNeedsMigration = FiefChain && version < 42;
        _fiefBowGoodsNeedRead = FiefChain && version >= 43;
        ulong snapshotSeed = reader.ReadUInt64();
        ulong snapshotWorld = reader.ReadUInt64();
        ulong snapshotDeposits = reader.ReadUInt64();
        ulong snapshotContent = reader.ReadUInt64();
        bool bronzeReadingIronPrefix = !IronChain && !FiefChain && !DiscoveryChain && !IndustryChain && !ModernChain &&
            version == IronSnapshotVersion && snapshotContent == FingerprintContent(_content, ChapterMode.Iron);
        if (snapshotSeed != _seed || snapshotWorld != _world.Fingerprint || snapshotDeposits != _world.DepositFingerprint ||
            (snapshotContent != _contentFingerprint && !bronzeReadingIronPrefix))
            throw new InvalidDataException("Snapshot seed, world or content does not match this model.");
        if (reader.ReadBoolean() != _gentleStart) throw new InvalidDataException("Snapshot start settings differ.");
        if (reader.ReadInt32() != _archetypes.Length) throw new InvalidDataException("Snapshot archetype count differs.");
        for (int i = 0; i < _archetypes.Length; i++)
            if (reader.ReadByte() != (byte)_archetypes[i]) throw new InvalidDataException("Snapshot archetypes differ.");
        _tick = reader.ReadInt64(); _seasonsCompleted = reader.ReadInt64(); _nextFigureId = reader.ReadInt64();
        _lastWinterWasHarsh = reader.ReadBoolean(); _winterForageMultiplier = Fix64.FromRaw(reader.ReadInt64());
        ReadFixArray(reader, _forageStock); ReadFixArray(reader, _herdFoodStock); ReadFixArray(reader, _woodStock);
        ReadFixArray(reader, _fishStock); ReadFixArray(reader, _stoneStock); ReadFixArray(reader, _clayStock);
        ReadFixArray(reader, _flintStock); ReadFixArray(reader, _ochreStock); ReadFixArray(reader, _soil);
        if (reader.ReadInt32() != _wildfireSeasonsRemaining.Length)
            throw new InvalidDataException("Snapshot wildfire tile count differs.");
        for (int i = 0; i < _wildfireSeasonsRemaining.Length; i++)
        {
            byte seasons = reader.ReadByte();
            if (seasons > 12) throw new InvalidDataException("Snapshot contains an invalid burned-tile recovery timer.");
            _wildfireSeasonsRemaining[i] = seasons;
        }
        if (reader.ReadInt32() != _wildHerds.Length) throw new InvalidDataException("Snapshot wild-herd count differs.");
        foreach (WildHerdState herd in _wildHerds)
        {
            int id = reader.ReadInt32(); HerdSpecies species = (HerdSpecies)reader.ReadByte();
            int home = reader.ReadInt32(); int current = reader.ReadInt32();
            Fix64 animals = Fix64.FromRaw(reader.ReadInt64()); Fix64 fear = Fix64.FromRaw(reader.ReadInt64());
            int away = reader.ReadInt32(); int lastHuntCrashCivilization = reader.ReadInt32();
            int tamingYear = reader.ReadInt32();
            Fix64 tamingLimit = Fix64.FromRaw(reader.ReadInt64()); Fix64 tamed = Fix64.FromRaw(reader.ReadInt64());
            if (id != herd.Id || species != herd.Species || home != herd.HomeTile)
                throw new InvalidDataException("Snapshot wild-herd identity differs from world input.");
            herd.CurrentTile = current; herd.CurrentAnimals = animals; herd.Fear = fear;
            herd.AwaySeasons = away; herd.TamingYear = tamingYear;
            herd.LastHuntCrashCivilization = lastHuntCrashCivilization;
            herd.TamingLimitThisYear = tamingLimit; herd.TamedThisYear = tamed;
        }
        if (reader.ReadInt32() != _fieldOwner.Length) throw new InvalidDataException("Snapshot world tile count differs.");
        for (int i = 0; i < _fieldOwner.Length; i++) _fieldOwner[i] = reader.ReadInt32();
        if (reader.ReadInt32() != _tendedStandYieldBonus.Length)
            throw new InvalidDataException("Snapshot tended-stand tile count differs.");
        for (int i = 0; i < _tendedStandYieldBonus.Length; i++)
            _tendedStandYieldBonus[i] = reader.ReadBoolean();
        if (reader.ReadInt32() != _completedProjects.Length) throw new InvalidDataException("Snapshot civilization count differs.");
        for (int civ = 0; civ < _completedProjects.Length; civ++)
        {
            if (reader.ReadInt32() != _completedProjects[civ].Length) throw new InvalidDataException("Snapshot project count differs.");
            for (int i = 0; i < _completedProjects[civ].Length; i++) _completedProjects[civ][i] = reader.ReadBoolean();
            ClearModifierCache(civ);
            InvalidateReachableForageShare(civ);
        }
        _settlements.Clear();
        int settlementCount = ReadCount(reader, 100_000);
        for (int i = 0; i < settlementCount; i++)
        {
            var s = new SettlementState { Id = reader.ReadInt32(), Civilization = reader.ReadInt32(), SiteTile = reader.ReadInt32() };
            ReadFixArray(reader, s.Stores);
            s.SurfaceOchre = Fix64.FromRaw(reader.ReadInt64());
            ReadFixArray(reader, s.ToolRemainingWork);
            for (int j = 0; j < s.Structures.Length; j++) s.Structures[j] = reader.ReadInt32();
            int fields = ReadCount(reader, _world.TileCount);
            for (int j = 0; j < fields; j++) s.FieldTiles.Add(reader.ReadInt32());
            int orchards = ReadCount(reader, _world.TileCount);
            for (int j = 0; j < orchards; j++)
                s.OrchardPlots.Add(new OrchardPlot { Tile = reader.ReadInt32(), AgeSeasons = reader.ReadInt32() });
            s.FoodSecurity = Fix64.FromRaw(reader.ReadInt64());
            s.LastSeasonFoodStoresBeforeConsumption = Fix64.FromRaw(reader.ReadInt64());
            s.LateWinterForecast = Fix64.FromRaw(reader.ReadInt64());
            s.LateWinterFoodShare = Fix64.FromRaw(reader.ReadInt64()); s.FarmWorkThisYear = Fix64.FromRaw(reader.ReadInt64());
            s.BuildProgress = Fix64.FromRaw(reader.ReadInt64()); s.DryingMudbrick = Fix64.FromRaw(reader.ReadInt64());
            s.BuildTarget = (Structure)reader.ReadByte();
            s.Fissions = reader.ReadInt32(); s.LastFissionSeason = reader.ReadInt32(); s.Cohesion = Fix64.FromRaw(reader.ReadInt64()); s.TerritoryCohesion = s.Cohesion;
            s.FissionPending = reader.ReadBoolean();
            s.LastIronHolderShareSeason = reader.ReadInt32();
            s.DomesticSmallStock = Fix64.FromRaw(reader.ReadInt64());
            s.DomesticCattle = Fix64.FromRaw(reader.ReadInt64()); s.DomesticPigs = Fix64.FromRaw(reader.ReadInt64());
            s.FireLit = reader.ReadBoolean(); s.FireKeeperId = reader.ReadInt64(); s.UnattendedFireTicks = reader.ReadByte();
            s.UnderInvestment = reader.ReadBoolean();
            byte scoutPolicy = reader.ReadByte();
            if (scoutPolicy > (byte)ScoutPolicy.Two) throw new InvalidDataException("Snapshot contains an invalid settlement scout policy.");
            s.ScoutPolicy = (ScoutPolicy)scoutPolicy;
            _settlements.Add(s);
        }
        RebuildSettlementSiteIndex();
        _figures.Clear();
        int figureCount = ReadCount(reader, 2_000_000);
        for (int i = 0; i < figureCount; i++)
        {
            var figure = new FigureState
            {
                Id = reader.ReadInt64(), Civilization = reader.ReadInt32(), SettlementId = reader.ReadInt32(),
                Age = reader.ReadInt32(), Female = reader.ReadBoolean(), Health = Fix64.FromRaw(reader.ReadInt64()),
                Hunger = Fix64.FromRaw(reader.ReadInt64()), Warmth = Fix64.FromRaw(reader.ReadInt64()),
                Rest = Fix64.FromRaw(reader.ReadInt64()), Belonging = Fix64.FromRaw(reader.ReadInt64()),
                PregnancySeasons = reader.ReadByte(), Job = (EconomyJob)reader.ReadByte(),
                WorkThisSeason = Fix64.FromRaw(reader.ReadInt64()),
                HuntWorkThisSeason = Fix64.FromRaw(reader.ReadInt64()), HuntingInjuryHazard = Fix64.FromRaw(reader.ReadInt64()),
                IllnessSeasons = reader.ReadByte(), WoundSeasons = reader.ReadByte(), DiseaseTreated = reader.ReadBoolean(),
                WoundTreated = reader.ReadBoolean(), MidwifeAttended = reader.ReadBoolean(), CareRolesThisSeason = reader.ReadByte(),
                CareWorkThisSeason = Fix64.FromRaw(reader.ReadInt64()), FireWorkThisSeason = Fix64.FromRaw(reader.ReadInt64()),
            };
            int skillCount = ReadCount(reader, (int)SkillFamily.Count);
            if (skillCount != (int)SkillFamily.Count) throw new InvalidDataException("Snapshot action-skill count differs.");
            for (int skill = 0; skill < skillCount; skill++)
            {
                figure.SkillLevels[skill] = reader.ReadByte();
                figure.SkillPractice[skill] = Fix64.FromRaw(reader.ReadInt64());
            }
            _figures.Add(figure);
        }
        RebuildResidentCensus();
        for (int i = 0; i < _lastDeathsByCause.Length; i++) _lastDeathsByCause[i] = reader.ReadInt32();
        for (int i = 0; i < _lastDeathsByCauseAndAgeBand.Length; i++)
            _lastDeathsByCauseAndAgeBand[i] = reader.ReadInt32();
        for (int i = 0; i < _lastExpectedHazardsByCauseAndAgeBand.Length; i++)
            _lastExpectedHazardsByCauseAndAgeBand[i] = Fix64.FromRaw(reader.ReadInt64());
        for (int i = 0; i < _lastExpectedHazardsByExactAgeAndCause.Length; i++)
            _lastExpectedHazardsByExactAgeAndCause[i] = Fix64.FromRaw(reader.ReadInt64());
        for (int i = 0; i < _lastExpectedWinterShortfallByExactAge.Length; i++)
            _lastExpectedWinterShortfallByExactAge[i] = Fix64.FromRaw(reader.ReadInt64());
        _lastDeathEvents.Clear();
        int deathEvents = ReadCount(reader, 1_000_000);
        for (int i = 0; i < deathEvents; i++)
        {
            long id = reader.ReadInt64(); int civ = reader.ReadInt32(), settlement = reader.ReadInt32(), age = reader.ReadInt32();
            bool female = reader.ReadBoolean(); byte pregnancy = reader.ReadByte(); var cause = (EconomyDeathCause)reader.ReadInt32();
            EconomyDeathCause maxCause = ModernChain && version >= ModernPreAquacultureSnapshotVersion
                ? EconomyDeathCause.NuclearFallout : EconomyDeathCause.NuclearStrike;
            if ((uint)cause > (uint)maxCause)
                throw new InvalidDataException("Snapshot contains an invalid death cause.");
            Fix64 F() => Fix64.FromRaw(reader.ReadInt64());
            Fix64 total = F(), endemic = F(), epidemic = F(), starvation = F(), exposure = F(), injury = F(), predators = F(),
                violence = F(), senescence = F(), winterShortfall = F();
            Fix64 falloutHazard = ModernChain && version >= ModernPreAquacultureSnapshotVersion ? F() : Fix64.Zero;
            _lastDeathEvents.Add(new EconomyDeathEvent(id, civ, settlement, age, female, pregnancy, cause, total, endemic, epidemic,
                starvation, exposure, injury, predators, violence, senescence, winterShortfall, falloutHazard));
        }
        ReadBronze(reader);
        if (ModernChain && version <= ModernPreBauxiteReserveSnapshotVersion) MigrateModernBauxiteReserves();
        ReadBuildFocus(reader);
        ReadIron(reader);
        if (FiefChain && !_fiefKnowHowNeedsMigration) ReadFiefKnowHow(reader);
        else if (FiefChain && reader.BaseStream.CanSeek && reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(uint))
        {
            long position = reader.BaseStream.Position;
            if (reader.ReadUInt32() == 0x48574F4B) throw new InvalidDataException("Fief Know-how tail requires snapshot version 41.");
            reader.BaseStream.Position = position;
        }
        ReadFiefGoods(reader);
        ReadDiscoveryGoods(reader);
        ReadSteam(reader);
        ReadSoot(reader);
        ReadIndustryGoods(reader);
        ReadPollution(reader);
        ReadUnrest(reader);
        ReadToolWorkFlags(reader);
        if (FiefChain && FiefSnapshotVersionForRestore >= 50)
        {
            if (reader.ReadInt32() != 0x53495346) throw new InvalidDataException("Fief snapshot has an invalid fission-scale tail.");
            if (reader.ReadInt32() != _fissionThresholdScale.Length) throw new InvalidDataException("Fief snapshot civilization count differs in its fission-scale tail.");
            for (int civ = 0; civ < _fissionThresholdScale.Length; civ++)
            {
                Fix64 scale = Fix64.FromRaw(reader.ReadInt64());
                if (scale <= Fix64.Zero) throw new InvalidDataException("Fief snapshot contains an invalid fission scale.");
                _fissionThresholdScale[civ] = scale;
            }
        }
        if (ModernChain && version >= ModernGridSnapshotVersion) ReadModernGrid(reader);
        if (ModernChain && version >= ModernClimateSnapshotVersion) ReadModernClimate(reader);
        if (ModernChain && version >= ModernOilSnapshotVersion) ReadModernOilGoods(reader);
        if (ModernChain && version >= ModernPreviousSnapshotVersion) ReadModernOpenPitScars(reader);
        if (ModernChain && version >= ModernNuclearWorldSnapshotVersion) ReadModernNuclearWorld(reader);
        if (ModernChain && version >= ModernPreAquacultureSnapshotVersion) ReadModernFalloutMortality(reader);
        if (ModernChain && version >= ModernPreNuclearWinterDurationSnapshotVersion) ReadModernTerritoryCohesion(reader);
        RefreshBronzeActive();
        RebuildWeirOwnership();
        ValidateSnapshotState();
        ValidateBronze();
        if (ModernChain && version < ModernSnapshotVersion) FiefSnapshotVersionForRestore = ModernSnapshotVersion;
        InvalidateModernEconomyPlanCaches();
    }

    private void ValidateSnapshotState()
    {
        if (_tick < 0 || _seasonsCompleted < 0 || _seasonsCompleted != _tick / SeasonTicks || _nextFigureId < 0)
            throw new InvalidDataException("Snapshot tick or season counters are inconsistent.");
        if (_settlements.Count < CivilizationCount)
            throw new InvalidDataException("Snapshot omits an initial civilization settlement.");

        ValidateNonnegative(_forageStock); ValidateNonnegative(_herdFoodStock); ValidateNonnegative(_woodStock);
        ValidateNonnegative(_fishStock); ValidateNonnegative(_stoneStock); ValidateNonnegative(_clayStock);
        ValidateNonnegative(_flintStock); ValidateNonnegative(_ochreStock); ValidateNonnegative(_soil);
        for (int i = 0; i < _wildHerds.Length; i++)
        {
            WildHerdState herd = _wildHerds[i];
            WorldHerd inputHerd = _world.Herd(i);
            Fix64 carryingCapacity = Fix64.FromInt(inputHerd.InitialAnimalCount) *
                (Fix64.One + Fix64.FromRatio(inputHerd.AnnualGrowthPercent, 100) * Fix64.Parse("1.3"));
            if (herd.Id != _world.Herd(i).Id || herd.Species != _world.Herd(i).Species ||
                herd.HomeTile != _world.Herd(i).Tile || herd.CurrentTile < 0 || herd.CurrentTile >= _world.TileCount ||
                herd.CurrentAnimals < Fix64.Zero || herd.CurrentAnimals > carryingCapacity ||
                herd.Fear < Fix64.Zero || herd.Fear > Fix64.FromInt(4) ||
                herd.AwaySeasons is < 0 or > 2 || herd.TamingYear < 0 || herd.TamingYear > _seasonsCompleted / 4 ||
                herd.LastHuntCrashCivilization < -1 || herd.LastHuntCrashCivilization >= CivilizationCount ||
                herd.TamingLimitThisYear < Fix64.Zero || herd.TamedThisYear < Fix64.Zero ||
                herd.TamedThisYear > herd.TamingLimitThisYear)
                throw new InvalidDataException("Snapshot contains invalid wild-herd state.");
        }
        if (_hasIndividualHerds)
        {
            var expectedHerdFood = new Fix64[_world.TileCount];
            foreach (WildHerdState herd in _wildHerds)
                expectedHerdFood[herd.CurrentTile] += herd.CurrentAnimals * MeatPerAnimal(herd.Species);
            for (int tile = 0; tile < _world.TileCount; tile++)
                if (_herdFoodStock[tile] != expectedHerdFood[tile])
                    throw new InvalidDataException("Snapshot herd-food stocks disagree with wild-herd state.");
        }

        var fieldTileOwners = new int[_world.TileCount];
        Array.Fill(fieldTileOwners, -1);
        var orchardTileOwners = new int[_world.TileCount];
        Array.Fill(orchardTileOwners, -1);
        var settlementSites = new bool[_world.TileCount];
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState s = _settlements[i];
            if (s.Id != i || s.Civilization < 0 || s.Civilization >= CivilizationCount ||
                // A founding settlement may belong to another civilization: capitals can be captured (docs/MVP/13 §8.3).
                s.SiteTile < 0 || s.SiteTile >= _world.TileCount || settlementSites[s.SiteTile])
                throw new InvalidDataException("Snapshot contains an invalid settlement identity or reference.");
            settlementSites[s.SiteTile] = true;
            if (s.Fissions < 0 || s.BuildProgress < Fix64.Zero || s.DryingMudbrick < Fix64.Zero || s.FarmWorkThisYear < Fix64.Zero ||
                s.FoodSecurity < Fix64.Zero || s.FoodSecurity > Fix64.One ||
                s.LastSeasonFoodStoresBeforeConsumption < Fix64.Zero ||
                s.LateWinterForecast < Fix64.Zero || s.LateWinterForecast > Fix64.One ||
                s.LateWinterFoodShare < Fix64.Zero || s.LateWinterFoodShare > Fix64.One ||
                s.Cohesion < Fix64.Parse("0.6") || s.Cohesion > Fix64.Parse("1.2") ||
                s.TerritoryCohesion < Fix64.Parse("0.6") || s.TerritoryCohesion > Fix64.Parse("1.2") ||
                (uint)s.BuildTarget > (uint)Structure.Count || s.FireKeeperId < -1 || s.UnattendedFireTicks > 10)
                throw new InvalidDataException("Snapshot contains invalid settlement state.");
            if (s.DomesticSmallStock < Fix64.Zero || s.DomesticSmallStock > DomesticSmallStockCapacity(s) ||
                s.DomesticCattle < Fix64.Zero || s.DomesticPigs < Fix64.Zero ||
                s.DomesticCattle + s.DomesticPigs > DomesticLargeAnimalCapacity(s))
                throw new InvalidDataException("Snapshot contains domestic herds beyond pasture capacity.");
            if (s.Structures[(int)Structure.Orchard] != s.OrchardPlots.Count)
                throw new InvalidDataException("Snapshot orchard count differs from its orchard plots.");
            if (s.SurfaceOchre < Fix64.Zero || s.Metal is not null && s.SurfaceOchre != Fix64.Zero)
                throw new InvalidDataException("Snapshot contains invalid pre-Bronze ochre stock.");
            for (int good = 0; good < s.Stores.Length; good++)
                if (s.Stores[good] < Fix64.Zero) throw new InvalidDataException("Snapshot contains a negative store.");
            for (int good = 0; good < s.ToolRemainingWork.Length; good++)
            {
                Fix64 durability = ToolDurability(s, (Good)good);
                if (s.ToolRemainingWork[good] < Fix64.Zero ||
                    s.ToolRemainingWork[good] > s.Stores[good] * durability ||
                    durability == Fix64.Zero && s.ToolRemainingWork[good] != Fix64.Zero)
                    throw new InvalidDataException($"Snapshot contains invalid tool durability for settlement {s.Id}, {(Good)good}: " +
                        $"remaining work {s.ToolRemainingWork[good]}, store {s.Stores[good]}, durability {durability}.");
            }
            for (int structure = 0; structure < s.Structures.Length; structure++)
                if (s.Structures[structure] < 0) throw new InvalidDataException("Snapshot contains a negative structure count.");
            if (s.Structures[(int)Structure.Weir] != CountOwnedWeirs(s))
                throw new InvalidDataException("Snapshot contains a weir without a unique river tile.");
            for (int j = 0; j < s.FieldTiles.Count; j++)
            {
                int tile = s.FieldTiles[j];
                if (tile < 0 || tile >= _world.TileCount || fieldTileOwners[tile] >= 0)
                    throw new InvalidDataException("Snapshot contains an invalid or duplicate field tile.");
                fieldTileOwners[tile] = s.Id;
            }
            for (int j = 0; j < s.OrchardPlots.Count; j++)
            {
                OrchardPlot orchard = s.OrchardPlots[j];
                if (orchard.Tile < 0 || orchard.Tile >= _world.TileCount || orchard.AgeSeasons < 0 || orchard.AgeSeasons > 224 ||
                    orchard.Tile == s.SiteTile || orchardTileOwners[orchard.Tile] >= 0 || !IsOrchardGround(orchard.Tile) ||
                    !IsWithinRange(s.SiteTile, orchard.Tile))
                    throw new InvalidDataException("Snapshot contains an invalid or duplicate orchard plot.");
                orchardTileOwners[orchard.Tile] = s.Id;
            }
        }
        for (int tile = 0; tile < _fieldOwner.Length; tile++)
        {
            if (fieldTileOwners[tile] >= 0 && orchardTileOwners[tile] >= 0)
                throw new InvalidDataException("Snapshot field and orchard plots overlap.");
            if (_fieldOwner[tile] < -1 || _fieldOwner[tile] >= _settlements.Count ||
                _fieldOwner[tile] != fieldTileOwners[tile])
                throw new InvalidDataException("Snapshot field ownership is inconsistent.");
            if (_tendedStandYieldBonus[tile] &&
                (fieldTileOwners[tile] < 0 || !_world.Tile(tile).WildGrainStand ||
                 !HasProject(_settlements[fieldTileOwners[tile]].Civilization, "FOR-06")))
                throw new InvalidDataException("Snapshot has a tended-stand yield bonus without its field and project.");
        }

        long previousFigureId = -1;
        for (int i = 0; i < _figures.Count; i++)
        {
            FigureState f = _figures[i];
            if (f.Id <= previousFigureId || f.Id < 0 || f.Id >= _nextFigureId || f.Age < 0 || f.Age > 99 ||
                f.Civilization < 0 || f.Civilization >= CivilizationCount || f.SettlementId < 0 || f.SettlementId >= _settlements.Count ||
                _settlements[f.SettlementId].Civilization != f.Civilization || f.PregnancySeasons > 3 ||
                (uint)f.Job > (uint)EconomyJob.Scout || f.Health < Fix64.Zero || f.Health > Fix64.One ||
                f.Hunger < Fix64.Zero || f.Hunger > Fix64.One || f.Warmth < Fix64.Zero || f.Warmth > Fix64.One ||
                f.Rest < Fix64.Zero || f.Rest > Fix64.One || f.Belonging < Fix64.Zero || f.Belonging > Fix64.One ||
                f.WorkThisSeason < Fix64.Zero || f.HuntWorkThisSeason < Fix64.Zero ||
                f.HuntWorkThisSeason > f.WorkThisSeason || f.HuntingInjuryHazard < Fix64.Zero ||
                f.HuntingInjuryHazard > Fix64.Parse("0.03"))
                throw new InvalidDataException("Snapshot contains an invalid figure or settlement reference.");
            Fix64 effectiveWorkCapacity = WorkCapacity(f);
            if (f.IllnessSeasons > 2 || f.WoundSeasons > 2 || f.CareRolesThisSeason > (HealerRole | MidwifeRole) ||
                f.CareWorkThisSeason < Fix64.Zero || f.CareWorkThisSeason > MaximumCareWork ||
                f.CareWorkThisSeason + f.FireWorkThisSeason > f.WorkThisSeason ||
                f.CareWorkThisSeason > f.WorkThisSeason ||
                f.FireWorkThisSeason < Fix64.Zero || f.FireWorkThisSeason > FireKeepingWork ||
                f.FireWorkThisSeason > f.WorkThisSeason ||
                ((f.Job == EconomyJob.TendFire) != (f.FireWorkThisSeason > Fix64.Zero)) ||
                ((f.CareRolesThisSeason == 0) != (f.CareWorkThisSeason == Fix64.Zero)) ||
                (f.CareRolesThisSeason != 0 && f.Age < 14) ||
                (f.DiseaseTreated && !HasProject(f.Civilization, "MED-01")) ||
                (f.WoundTreated && !HasProject(f.Civilization, "MED-02")) ||
                ((f.MidwifeAttended || (f.CareRolesThisSeason & MidwifeRole) != 0) && !HasProject(f.Civilization, "MED-03")) ||
                ((f.CareRolesThisSeason & HealerRole) != 0 && !HasProject(f.Civilization, "MED-01") &&
                    !HasProject(f.Civilization, "MED-02")))
                throw new InvalidDataException($"Snapshot contains invalid health or care state (figure {f.Id}: age {f.Age}, illness {f.IllnessSeasons}, wound {f.WoundSeasons}, care {f.CareRolesThisSeason}/{f.CareWorkThisSeason}, fire {f.FireWorkThisSeason}, capacity {effectiveWorkCapacity}, diseaseTreated {f.DiseaseTreated}, woundTreated {f.WoundTreated}, midwifeAttended {f.MidwifeAttended}, MED-01 {HasProject(f.Civilization, "MED-01")}, MED-02 {HasProject(f.Civilization, "MED-02")}, MED-03 {HasProject(f.Civilization, "MED-03")}, job {f.Job}, work {f.WorkThisSeason}).");
            if (f.SkillLevels.Length != (int)SkillFamily.Count || f.SkillPractice.Length != (int)SkillFamily.Count)
                throw new InvalidDataException("Snapshot action-skill state has an invalid length.");
            for (int skill = 0; skill < (int)SkillFamily.Count; skill++)
            {
                int level = f.SkillLevels[skill];
                Fix64 practice = f.SkillPractice[skill];
                Fix64 threshold = level < 6 ? SkillWorkPerLevel : VeteranSkillWorkPerLevel;
                if (level > MaxSkillLevel || practice < Fix64.Zero ||
                    (level == MaxSkillLevel ? practice != Fix64.Zero : practice >= threshold))
                    throw new InvalidDataException("Snapshot contains invalid action-skill progress.");
            }
            previousFigureId = f.Id;
        }
        for (int i = 0; i < _settlements.Count; i++)
        {
            long keeperId = _settlements[i].FireKeeperId;
            if (keeperId < 0) continue;
            int keeperIndex = FigureIndex(keeperId);
            if (keeperIndex < 0 || _figures[keeperIndex].SettlementId != _settlements[i].Id)
                throw new InvalidDataException("Snapshot firekeeper is missing from its settlement.");
        }
        for (int i = 0; i < _lastDeathsByCause.Length; i++)
            if (_lastDeathsByCause[i] < 0) throw new InvalidDataException("Snapshot contains a negative death count.");
        for (int i = 0; i < _lastDeathsByCauseAndAgeBand.Length; i++)
            if (_lastDeathsByCauseAndAgeBand[i] < 0) throw new InvalidDataException("Snapshot contains a negative age-band death count.");
        ValidateNonnegative(_lastExpectedHazardsByCauseAndAgeBand);
        ValidateNonnegative(_lastExpectedHazardsByExactAgeAndCause);
        ValidateNonnegative(_lastExpectedWinterShortfallByExactAge);
        ValidateNonnegative(_lastExpectedNuclearFalloutHazardsByAgeBand);
        ValidateNonnegative(_lastExpectedNuclearFalloutHazardsByExactAge);
        foreach (int deaths in _lastNuclearFalloutDeathsByAgeBand)
            if (deaths < 0) throw new InvalidDataException("Snapshot contains a negative fallout death count.");
        for (int cause = 0; cause < _lastDeathsByCause.Length; cause++)
        {
            long byAge = 0;
            for (int ageBand = 0; ageBand < 3; ageBand++)
                byAge += _lastDeathsByCauseAndAgeBand[ageBand * _lastDeathsByCause.Length + cause];
            if (byAge != _lastDeathsByCause[cause])
                throw new InvalidDataException("Snapshot death-cause and age-band counts are inconsistent.");
        }
    }

    private void CopySnapshotStateFrom(LivingEconomyModel source)
    {
        InvalidateForageSettlementOwners();
        _soot = source._soot is null ? null : (Fix64[])source._soot.Clone();
        _pollution = source._pollution is null ? null : (Fix64[])source._pollution.Clone();
        _modernOpenPitScars = source._modernOpenPitScars is null ? null : (bool[])source._modernOpenPitScars.Clone();
        CopyUnrestFrom(source);
        FiefSnapshotVersionForRestore = source.FiefSnapshotVersionForRestore;
        Array.Copy(source._fissionThresholdScale, _fissionThresholdScale, _fissionThresholdScale.Length);
        _tick = source._tick;
        _seasonsCompleted = source._seasonsCompleted;
        _nextFigureId = source._nextFigureId;
        _lastWinterWasHarsh = source._lastWinterWasHarsh;
        _fiefKnowHowNeedsMigration = source._fiefKnowHowNeedsMigration;
        _fiefCraftNeedsMigration = source._fiefCraftNeedsMigration;
        _fiefKnowHowBuckets.Clear();
        foreach (Fix64[]? bucket in source._fiefKnowHowBuckets)
            _fiefKnowHowBuckets.Add(bucket is null ? null : (Fix64[])bucket.Clone());
        _fiefKnowHowReserve = source._fiefKnowHowReserve is null ? null :
            Array.ConvertAll(source._fiefKnowHowReserve, static reserve => (Fix64[])reserve.Clone());
        _winterForageMultiplier = source._winterForageMultiplier;
        Array.Copy(source._forageStock, _forageStock, _forageStock.Length);
        Array.Copy(source._herdFoodStock, _herdFoodStock, _herdFoodStock.Length);
        Array.Copy(source._woodStock, _woodStock, _woodStock.Length);
        Array.Copy(source._fishStock, _fishStock, _fishStock.Length);
        Array.Copy(source._stoneStock, _stoneStock, _stoneStock.Length);
        Array.Copy(source._clayStock, _clayStock, _clayStock.Length);
        Array.Copy(source._flintStock, _flintStock, _flintStock.Length);
        Array.Copy(source._ochreStock, _ochreStock, _ochreStock.Length);
        Array.Copy(source._soil, _soil, _soil.Length);
        Array.Copy(source._wildfireSeasonsRemaining, _wildfireSeasonsRemaining, _wildfireSeasonsRemaining.Length);
        _modernClimateStress = source._modernClimateStress;
        _modernClimateAnnualEmissions = source._modernClimateAnnualEmissions;
        _modernNuclearFallout = source._modernNuclearFallout is null ? null : (Fix64[])source._modernNuclearFallout.Clone();
        Array.Copy(source._modernNuclearWinterDurationCounts, _modernNuclearWinterDurationCounts,
            _modernNuclearWinterDurationCounts.Length);
        for (int i = 0; i < _wildHerds.Length; i++) CopyWildHerdState(source._wildHerds[i], _wildHerds[i]);
        if (_hasIndividualHerds) RebuildWildHerdFoodStock();
        Array.Copy(source._fieldOwner, _fieldOwner, _fieldOwner.Length);
        Array.Copy(source._tendedStandYieldBonus, _tendedStandYieldBonus, _tendedStandYieldBonus.Length);
        for (int civ = 0; civ < _completedProjects.Length; civ++)
        {
            Array.Copy(source._completedProjects[civ], _completedProjects[civ], _completedProjects[civ].Length);
            ClearModifierCache(civ);
            InvalidateReachableForageShare(civ);
        }
        _settlements.Clear();
        foreach (SettlementState settlement in source._settlements)
            _settlements.Add(CloneSettlement(settlement));
        RebuildSettlementSiteIndex();
        RebuildWeirOwnership();
        _figures.Clear();
        foreach (FigureState figure in source._figures) _figures.Add(CloneFigure(figure));
        RebuildResidentCensus();
        Array.Copy(source._lastDeathsByCause, _lastDeathsByCause, _lastDeathsByCause.Length);
        Array.Copy(source._lastDeathsByCauseAndAgeBand, _lastDeathsByCauseAndAgeBand, _lastDeathsByCauseAndAgeBand.Length);
        Array.Copy(source._lastExpectedHazardsByCauseAndAgeBand, _lastExpectedHazardsByCauseAndAgeBand,
            _lastExpectedHazardsByCauseAndAgeBand.Length);
        Array.Copy(source._lastExpectedHazardsByExactAgeAndCause, _lastExpectedHazardsByExactAgeAndCause,
            _lastExpectedHazardsByExactAgeAndCause.Length);
        Array.Copy(source._lastExpectedWinterShortfallByExactAge, _lastExpectedWinterShortfallByExactAge,
            _lastExpectedWinterShortfallByExactAge.Length);
        Array.Copy(source._lastNuclearFalloutDeathsByAgeBand, _lastNuclearFalloutDeathsByAgeBand,
            _lastNuclearFalloutDeathsByAgeBand.Length);
        Array.Copy(source._lastExpectedNuclearFalloutHazardsByAgeBand, _lastExpectedNuclearFalloutHazardsByAgeBand,
            _lastExpectedNuclearFalloutHazardsByAgeBand.Length);
        Array.Copy(source._lastExpectedNuclearFalloutHazardsByExactAge, _lastExpectedNuclearFalloutHazardsByExactAge,
            _lastExpectedNuclearFalloutHazardsByExactAge.Length);
        _lastDeathEvents.Clear();
        _lastDeathEvents.AddRange(source._lastDeathEvents);
        CopyBronzeFrom(source);
        CopyDecreesFrom(source);
        CopyBuildFocusFrom(source);
        // Climate activation is derived from KEY-8 completion. A snapshot can rewind that completion,
        // so discard the monotonic runtime cache and let ModernClimateStarted recompute it.
        _modernClimateEffectsActive = false;
        InvalidateModernEconomyPlanCaches();
    }

    private static FigureState CloneFigure(FigureState source) => new()
    {
        Id = source.Id, Civilization = source.Civilization, SettlementId = source.SettlementId,
        Age = source.Age, Female = source.Female, Health = source.Health, Hunger = source.Hunger,
        Warmth = source.Warmth, Rest = source.Rest, Belonging = source.Belonging,
        PregnancySeasons = source.PregnancySeasons, Job = source.Job, WorkThisSeason = source.WorkThisSeason,
        HuntWorkThisSeason = source.HuntWorkThisSeason, HuntingInjuryHazard = source.HuntingInjuryHazard,
        IllnessSeasons = source.IllnessSeasons, WoundSeasons = source.WoundSeasons,
        DiseaseTreated = source.DiseaseTreated, WoundTreated = source.WoundTreated,
        MidwifeAttended = source.MidwifeAttended, CareRolesThisSeason = source.CareRolesThisSeason,
        CareWorkThisSeason = source.CareWorkThisSeason, FireWorkThisSeason = source.FireWorkThisSeason,
        SkillLevels = (byte[])source.SkillLevels.Clone(), SkillPractice = (Fix64[])source.SkillPractice.Clone(),
        Kit = source.Kit, KitLeft = source.KitLeft, Task = source.Task, Camp = source.Camp, Role = source.Role, Infected = source.Infected,
        WorkedWithToolLastSeason = source.WorkedWithToolLastSeason,
    };

    private static void CopyWildHerdState(WildHerdState source, WildHerdState target)
    {
        target.Id = source.Id; target.Species = source.Species; target.HomeTile = source.HomeTile;
        target.CurrentTile = source.CurrentTile; target.CurrentAnimals = source.CurrentAnimals;
        target.Fear = source.Fear; target.AwaySeasons = source.AwaySeasons;
        target.LastHuntCrashCivilization = source.LastHuntCrashCivilization;
        target.TamingYear = source.TamingYear; target.TamingLimitThisYear = source.TamingLimitThisYear;
        target.TamedThisYear = source.TamedThisYear;
    }

    private static SettlementState CloneSettlement(SettlementState source)
    {
        var copy = new SettlementState
        {
            Id = source.Id,
            Civilization = source.Civilization,
            SiteTile = source.SiteTile,
            SurfaceOchre = source.SurfaceOchre,
            FiefGoods = source.FiefGoods is null ? null : (Fix64[])source.FiefGoods.Clone(),
            DiscoveryGoods = source.DiscoveryGoods is null ? null : (Fix64[])source.DiscoveryGoods.Clone(),
            IndustryGoods = source.IndustryGoods is null ? null : (Fix64[])source.IndustryGoods.Clone(),
            ModernGoods = source.ModernGoods is null ? null : (Fix64[])source.ModernGoods.Clone(),
            ModernGridCoverage = source.ModernGridCoverage,
            ModernGridFuelUsed = source.ModernGridFuelUsed,
            ModernMotorFuelUsed = source.ModernMotorFuelUsed,
            EngineUnits = source.EngineUnits,
            EnginePumping = source.EnginePumping,
            FoodSecurity = source.FoodSecurity,
            LastSeasonFoodStoresBeforeConsumption = source.LastSeasonFoodStoresBeforeConsumption,
            LateWinterForecast = source.LateWinterForecast,
            LateWinterFoodShare = source.LateWinterFoodShare,
            FarmWorkThisYear = source.FarmWorkThisYear,
            BuildProgress = source.BuildProgress,
            DryingMudbrick = source.DryingMudbrick,
            BuildTarget = source.BuildTarget,
            Fissions = source.Fissions,
            LastFissionSeason = source.LastFissionSeason,
            LastIronHolderShareSeason = source.LastIronHolderShareSeason,
            Cohesion = source.Cohesion,
            TerritoryCohesion = source.TerritoryCohesion,
            DomesticSmallStock = source.DomesticSmallStock,
            DomesticCattle = source.DomesticCattle,
            DomesticPigs = source.DomesticPigs,
            FissionPending = source.FissionPending,
            FireLit = source.FireLit,
            FireKeeperId = source.FireKeeperId,
            UnattendedFireTicks = source.UnattendedFireTicks,
            UnderInvestment = source.UnderInvestment,
            ScoutPolicy = source.ScoutPolicy,
            Metal = CloneMetal(source.Metal),
            Civic = CloneCivic(source.Civic),
        };
        Array.Copy(source.Stores, copy.Stores, source.Stores.Length);
        Array.Copy(source.ToolRemainingWork, copy.ToolRemainingWork, source.ToolRemainingWork.Length);
        Array.Copy(source.Structures, copy.Structures, source.Structures.Length);
        copy.FieldTiles.AddRange(source.FieldTiles);
        foreach (OrchardPlot orchard in source.OrchardPlots)
            copy.OrchardPlots.Add(new OrchardPlot { Tile = orchard.Tile, AgeSeasons = orchard.AgeSeasons });
        return copy;
    }

    private static void ValidateNonnegative(Fix64[] values)
    {
        for (int i = 0; i < values.Length; i++)
            if (values[i] < Fix64.Zero) throw new InvalidDataException("Snapshot contains a negative resource stock.");
    }

    private static int ReadCount(BinaryReader reader, int maximum)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > maximum) throw new InvalidDataException("Invalid snapshot collection length.");
        return count;
    }

    private static void WriteFixArray(BinaryWriter writer, Fix64[] values)
    {
        writer.Write(values.Length);
        for (int i = 0; i < values.Length; i++) writer.Write(values[i].Raw);
    }

    private static void ReadFixArray(BinaryReader reader, Fix64[] values)
    {
        if (reader.ReadInt32() != values.Length) throw new InvalidDataException("Snapshot array length differs.");
        for (int i = 0; i < values.Length; i++) values[i] = Fix64.FromRaw(reader.ReadInt64());
    }

    private static ulong FingerprintContent(EconomyContent content, ChapterMode mode)
    {
        var hash = new StateHasher();
        hash.Add(content.Projects.Length);
        foreach (EconomyProject project in content.Projects)
        { hash.Add(project.Index); hash.Add(Hash64.OfString(project.Id)); hash.Add(project.Era); hash.Add(project.EnterEra); }
        // Bronze and Iron retain the legacy placeholder slots for future E4/E5 rows. Numeric E5 rows remain
        // unavailable outside Fief, so their draft values must not alter legacy-mode checksums. Fief fingerprints
        // typed E4/E5 effects because both eras are playable there.
        // Discovery (docs/MVP/38) does the same for E6: its rows stay one prose placeholder in every other mode, so typing them (WP-E6-2)
        // cannot move a Bronze, Iron or Fief checksum. Today every E6 row has exactly one prose effect, so this is byte-neutral.
        bool fingerprintEraFour = mode is ChapterMode.Fief or ChapterMode.Discovery or ChapterMode.Industry or ChapterMode.Modern;
        bool fingerprintEraFive = mode is ChapterMode.Fief or ChapterMode.Discovery or ChapterMode.Industry or ChapterMode.Modern;
        bool fingerprintEraSix = mode is ChapterMode.Discovery or ChapterMode.Industry or ChapterMode.Modern;
        bool fingerprintEraEight = mode == ChapterMode.Modern;
        bool legacyProject(EconomyProject project) =>
            project.Era == 4 ? !fingerprintEraFour : project.Era == 5 ? !fingerprintEraFive : project.Era == 6 ? !fingerprintEraSix : project.Era == 8 && !fingerprintEraEight;
        int effectCount = 0;
        foreach (EconomyProject project in content.Projects) effectCount += legacyProject(project) ? 1 : project.EffectCount;
        hash.Add(effectCount);
        foreach (EconomyProject project in content.Projects)
        {
            if (legacyProject(project))
            {
                AddEffectFingerprint(ref hash, project.Index, "prose");
                continue;
            }
            for (int i = project.EffectStart; i < project.EffectStart + project.EffectCount; i++)
            {
                EconomyEffect effect = content.Effects[i];
                AddEffectFingerprint(ref hash, effect.ProjectIndex, effect.Kind, effect.Action, effect.Stat,
                    effect.Operation, effect.Cap, effect.Good, effect.Structure, effect.Cause, effect.Scope,
                    effect.Rung, effect.Value, effect.Mult, effect.Take, effect.Rate, effect.Unit);
            }
        }
        int registryEraCeiling = mode switch
        {
            ChapterMode.Modern => ChapterRules.Modern.LastResearchEra,
            ChapterMode.Industry => ChapterRules.Industry.LastResearchEra,
            ChapterMode.Discovery => ChapterRules.Discovery.LastResearchEra,
            ChapterMode.Fief => ChapterRules.Fief.LastResearchEra,
            ChapterMode.Iron => ChapterRules.Iron.LastResearchEra,
            _ => 3,
        };
        int actionCount = 0;
        foreach (EconomyAction action in content.Actions) if (action.IntroducedEra <= registryEraCeiling) actionCount++;
        hash.Add(actionCount);
        foreach (EconomyAction action in content.Actions)
        {
            if (action.IntroducedEra > registryEraCeiling) continue;
            hash.Add(Hash64.OfString(action.Id)); AddOptional(ref hash, action.BaseRate);
            hash.Add(Hash64.OfString(action.Unit ?? ""));
        }
        int goodCount = 0;
        foreach (EconomyGood good in content.Goods) if (good.IntroducedEra <= registryEraCeiling) goodCount++;
        hash.Add(goodCount);
        foreach (EconomyGood good in content.Goods)
        {
            if (good.IntroducedEra > registryEraCeiling) continue;
            hash.Add(Hash64.OfString(good.Id)); hash.Add(good.Spoilage);
        }
        return hash.Finish();
    }

    private static void AddEffectFingerprint(ref StateHasher hash, int projectIndex, string kind,
        string? action = null, string? stat = null, string? operation = null, string? cap = null,
        string? good = null, string? structure = null, string? cause = null, string? scope = null,
        int? rung = null, Fix64? value = null, Fix64? mult = null, Fix64? take = null, Fix64? rate = null,
        string? unit = null)
    {
        hash.Add(projectIndex); hash.Add(Hash64.OfString(kind));
        hash.Add(Hash64.OfString(action ?? "")); hash.Add(Hash64.OfString(stat ?? ""));
        hash.Add(Hash64.OfString(operation ?? "")); hash.Add(Hash64.OfString(cap ?? ""));
        hash.Add(Hash64.OfString(good ?? "")); hash.Add(Hash64.OfString(structure ?? ""));
        hash.Add(Hash64.OfString(cause ?? "")); hash.Add(Hash64.OfString(scope ?? ""));
        AddOptional(ref hash, rung); AddOptional(ref hash, value); AddOptional(ref hash, mult);
        AddOptional(ref hash, take); AddOptional(ref hash, rate); hash.Add(Hash64.OfString(unit ?? ""));
    }

    private static void AddOptional(ref StateHasher hash, int? value)
    {
        hash.Add(value.HasValue);
        if (value.HasValue) hash.Add(value.Value);
    }

    private static void AddOptional(ref StateHasher hash, Fix64? value)
    {
        hash.Add(value.HasValue);
        if (value.HasValue) hash.Add(value.Value);
    }
}
