using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Research;

/// <summary>How one civilization is controlled and tuned at the start of a match.</summary>
/// <param name="Leaning">Craft, Kin and Reach weights in percent.</param>
/// <param name="Council">The Council of Elders fills empty slots (always for AI; configurable for the human seat).</param>
/// <param name="CouncilDelayTicks">How long an empty slot waits before a pick: 30 ticks (3 game seconds) for AI, 150 (one season) for the player.</param>
public readonly record struct ResearchCivSetup(int LeaningCraft, int LeaningKin, int LeaningReach, bool Council, int CouncilDelayTicks)
{
    public static ResearchCivSetup Ai(int craft, int kin, int reach)
        => new(craft, kin, reach, true, ResearchSystem.AiResearchSelectionDelayTicks);
    public static ResearchCivSetup Player(int craft, int kin, int reach, bool council = true)
        => new(craft, kin, reach, council, ResearchSystem.SeasonTicks);
}

/// <summary>
/// The research rules (docs/MVP/02, 05 §16): Insight split 4 : 2 : 1 into three focus slots, queues, Know-how,
/// Glimpse and Hidden states, gates, diffusion, adoption, Keystones and eras, Firsts and the Council of
/// Elders. A pure function of its state, the tick, commands and what <see cref="IResearchSource"/> reports.
/// Completions are reported through <see cref="TakeCompletions"/> for the economy to apply.
/// </summary>
public sealed partial class ResearchSystem : IResearchView
{
    /// <summary>The shared civilization directions, null for standalone research fixtures that use Balanced defaults.</summary>
    internal CivilizationGuidance? Guidance { get; set; }
    /// <summary>Insight, Know-how and slot progress advance every 10 ticks (docs/MVP/05 §3.2).</summary>
    public const int StepTicks = 10;
    public const int SeasonTicks = 150;
    /// <summary>At 600 ticks per 60-second game year, there are 10 simulation ticks per game second.</summary>
    public const int TicksPerGameSecond = SeasonTicks * 4 / 60;
    /// <summary>AI waits three game seconds after a research slot opens before selecting its next project.</summary>
    public const int AiResearchSelectionDelayTicks = 3 * TicksPerGameSecond;
    private const int StepsPerYear = 60;
    private const int MaxQueue = 8;
    private const uint FiefInsightSnapshotMagic = 0x48434149; // "IACH" little-endian
    private const int FiefInsightSnapshotVersion = 1;

    private static readonly Fix64 PTeachBase = Fix64.FromRatio(25, 100);
    private static readonly Fix64 PTeachMax = Fix64.FromRatio(95, 100);
    private static readonly Fix64 KnowHowCostShare = Fix64.Half;
    private static readonly Fix64 ClimateDiscount = Fix64.FromRatio(7, 10);
    private static readonly Fix64 PioneerBonus = Fix64.FromRatio(11, 10);
    private const int MixingNeighbours = 12;

    /// <summary>
    /// The last era whose projects can be researched (docs/MVP/22 §3.1): Bronze. KEY-4 still completes and the civilization
    /// enters the Iron threshold (era 4), but E4 and later projects stay Hidden even if their content is made numeric.
    /// </summary>
    public const int LastResearchEra = 3;

    /// <summary>The chapter this match plays (docs/MVP/25 §3); Bronze unless the match was built with Iron rules.</summary>
    public ChapterRules Rules { get; }

    private readonly ResearchCatalog _catalog;
    private readonly IResearchSource _source;
    private readonly ulong _seed;
    private readonly CivResearch[] _civs;
    private readonly bool[] _contact;
    private readonly int[] _firstBy;
    private readonly List<ResearchEvent> _events = new();
    private readonly List<(int Civ, int Project)> _completions = new();
    private readonly List<(int Parent, int Daughter)> _fissions = new();
    private readonly Fix64[] _practiceWork;
    private readonly Fix64[][] _people;
    // Harness-only gross-generation counters. They are opt-in and never read by research decisions or snapshots.
    private Fix64[]? _diagnosticInsightGenerated;
    private Fix64[][]? _diagnosticKnowHowGenerated;
    // Harness-only switch used to exercise the draft Fief tree after KEY-5 without promoting its numeric rows.
    internal bool DiagnosticDraftProjectGrantsEnabled { get; set; }

    internal void FixtureSetInsightCache(int civ, Fix64 insight, Fix64 commons, Fix64 knowHow, bool dirty)
    {
        CivResearch state = _civs[civ];
        state.InsightPerYear = insight;
        state.CommonsPerYear = commons;
        state.KnowHowPerYear = knowHow;
        state.InsightDirty = dirty;
    }

    internal (Fix64 Insight, Fix64 Commons, Fix64 KnowHow, bool Dirty) FixtureInsightCache(int civ)
    {
        CivResearch state = _civs[civ];
        return (state.InsightPerYear, state.CommonsPerYear, state.KnowHowPerYear, state.InsightDirty);
    }

    private readonly Fix64 _commonsCoef, _commonsExp, _elderCommons, _knowHowOfCommons, _lowTies;
    private readonly Fix64 _eraLag, _diffusionStep, _diffusionFloor, _eraBoon, _calibration;
    private readonly int[] _slotWeight = new int[CivResearch.SlotCount];
    private readonly int _statCommons, _statElder, _roleElder, _rolePriest, _roleScribe, _statScribe, _statPriest, _statRoleInsight, _roleScholar, _roleResearcher, _statScholar, _statResearcherComputer, _statScribeLearning, _statMecNrgCost, _statWritingRoleOutput, _statDiffusionDiscount, _wonderLibrary;
    private readonly int _statProjectCost, _statInqProjectCost, _statInsightTotal, _statSchool, _statMassEducation, _statChmMetCost; // INQ-08, NUM-11 (Discovery), LRN-10 and LRN-11
    private readonly int _lrn09, _dip09, _gov14, _trd14;

    /// <summary>DIP-09: whether civilization <c>a</c> keeps a resident embassy with <c>b</c> (set by the match from diplomacy; null means every contacted rival counts, as before DIP-09 was modelled).</summary>
    public Func<int, int, bool>? EmbassyOracle { get; set; }
    /// <summary>Modern Charter research-cost factor, provided by the match's politics state.</summary>
    internal Func<int, string, Fix64>? ModernCharterResearchCostFactor { get; set; }
    /// <summary>Modern Orbital Launch's WAY-13 cost factor, provided by the living economy.</summary>
    internal Func<int, Fix64>? ModernSatelliteResearchCostFactor { get; set; }
    /// <summary>Modern LRN-12's post-KEY-8 research-cost factor, provided by the match.</summary>
    internal Func<int, Fix64>? ModernLrn12ResearchCostFactor { get; set; }
    /// <summary>Modern Charter Thriving-Legacy factor, provided by the match's politics state.</summary>
    internal Func<int, Fix64>? ModernCharterThrivingFactor { get; set; }
    /// <summary>LRN-09's typed Know-how spillover share (the row's know_how_spillover), read once from the catalog.</summary>
    private readonly Fix64 _societySpillover;
    private readonly int _soc03, _trd04, _bel05, _bld05, _bld07, _com09, _com10, _cer10, _roleMonk, _statMonasteryInsight, _statArtInsight, _statAdminCapacity;
    private readonly int _key8, _min12, _inq13;
    private long _tick;


    public ResearchSystem(ResearchCatalog catalog, IResearchSource source, ulong seed, ReadOnlySpan<ResearchCivSetup> setup,
        ChapterRules? rules = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(source);
        if (setup.Length != source.CivCount) throw new ArgumentException("One setup per civilization.", nameof(setup));
        _catalog = catalog;
        _source = source;
        _seed = seed;
        Rules = rules ?? ChapterRules.Bronze;
        _key8 = catalog.IndexOf("KEY-8");
        _min12 = catalog.IndexOf("MIN-12");
        _inq13 = catalog.IndexOf("INQ-13");
        _commonsCoef = catalog.Constant("CommonsCoef");
        _commonsExp = catalog.Constant("CommonsExp");
        _elderCommons = catalog.Constant("ElderCommons");
        _knowHowOfCommons = catalog.Constant("KHOfCommons");
        _lowTies = catalog.Constant("LowTiesShare");
        _eraLag = catalog.Constant("EraLag");
        _diffusionStep = catalog.Constant("DiffusionStep");
        _diffusionFloor = catalog.Constant("DiffusionFloor");
        _eraBoon = catalog.Constant("EraBoonPct");
        _calibration = catalog.Constant("InsightCalibration");
        _slotWeight[0] = catalog.Constant("SlotPrimary").FloorToInt();
        _slotWeight[1] = catalog.Constant("SlotSecondary").FloorToInt();
        _slotWeight[2] = catalog.Constant("SlotTertiary").FloorToInt();
        _statCommons = catalog.StatIndex("commons_insight");
        _statElder = catalog.StatIndex("elder_insight");
        _roleElder = catalog.RoleIndex("elder");
        _rolePriest = catalog.RoleIndex("priest");
        _roleScribe = catalog.RoleIndex("scribe");
        _statScribe = catalog.StatIndex("scribe_output");
        _statPriest = catalog.StatIndex("priest_insight");
        _statRoleInsight = catalog.StatIndex("role_insight");
        _roleScholar = catalog.RoleIndex("scholar");
        _roleResearcher = catalog.RoleIndex("researcher");
        _statScholar = catalog.StatIndex("scholar_insight");            // INQ-04, BEL-08, LRN-06 (Iron chapter)
        _statResearcherComputer = catalog.StatIndex("researcher_computer_insight"); // MEC-13 (Modern)
        _statScribeLearning = catalog.StatIndex("scribe_learning_output"); // COM-07
        _statMecNrgCost = catalog.StatIndex("mec_nrg_project_cost");     // INQ-05
        _statProjectCost = catalog.StatIndex("project_cost");            // INQ-08 (Discovery)
        _statInqProjectCost = catalog.StatIndex("inq_project_cost");     // NUM-11 (Discovery)
        _statInsightTotal = catalog.StatIndex("insight_total");          // INQ-08 (Discovery)
        _statChmMetCost = catalog.StatIndex("chm_met_research_cost");   // INQ-10 (Industry)
        _statSchool = catalog.StatIndex("school_commons_insight");       // LRN-10 (Industry): only in towns whose schools have their teachers
        _statMassEducation = catalog.StatIndex("mass_education_commons_insight"); // LRN-11 (Modern)
        _statWritingRoleOutput = catalog.StatIndex("writing_role_output"); // COM-09
        _statDiffusionDiscount = catalog.StatIndex("diffusion_discount"); // COM-10
        _wonderLibrary = catalog.IndexOf("LRN-06");
        _com09 = catalog.IndexOf("COM-09");
        _com10 = catalog.IndexOf("COM-10");
        _lrn09 = catalog.IndexOf("LRN-09");
        _dip09 = catalog.IndexOf("DIP-09");
        _gov14 = catalog.IndexOf("GOV-14");
        _trd14 = catalog.IndexOf("TRD-14");
        if (_lrn09 >= 0)
            foreach (EffectDef e in catalog.Projects[_lrn09].Effects)
                if (e.Kind == EffectKind.Mod && e.Stat == "know_how_spillover" && e.HasValue) _societySpillover = e.Value;
        _cer10 = catalog.IndexOf("CER-10");                               // spectacles gate its Elder Insight
        _roleMonk = catalog.RoleIndex("monk");
        _statMonasteryInsight = catalog.StatIndex("monastery_insight");   // ART-09
        _statArtInsight = catalog.StatIndex("art_insight");               // ART-10 (Discovery)
        _statAdminCapacity = catalog.StatIndex("admin_capacity");         // NUM-08
        _soc03 = catalog.IndexOf("SOC-03");
        _trd04 = catalog.IndexOf("TRD-04");
        _bel05 = catalog.IndexOf("BEL-05");
        _bld05 = catalog.IndexOf("BLD-05");
        _bld07 = catalog.IndexOf("BLD-07");

        int civs = source.CivCount;
        _civs = new CivResearch[civs];
        _contact = new bool[civs * civs];
        _firstBy = new int[catalog.Count];
        Array.Fill(_firstBy, -1);
        _practiceWork = new Fix64[catalog.PracticeIds.Count];
        _people = new Fix64[civs][];
        for (int c = 0; c < civs; c++)
        {
            var civ = new CivResearch(c, catalog.Count, catalog.LineageCodes.Count, catalog.StatNames.Count)
            {
                Council = setup[c].Council,
                CouncilDelay = setup[c].CouncilDelayTicks,
                ClimateTarget = source.ClimateTarget(c),
            };
            civ.Leaning[0] = Math.Clamp(setup[c].LeaningCraft, 0, 100);
            civ.Leaning[1] = Math.Clamp(setup[c].LeaningKin, 0, 100);
            civ.Leaning[2] = Math.Clamp(setup[c].LeaningReach, 0, 100);
            _civs[c] = civ;
            _people[c] = new Fix64[CivResearch.MaxSettlements];
        }
        for (int c = 0; c < civs; c++)
        {
            CivResearch civ = _civs[c];
            civ.SeenMask = source.SeenMask(c, this);
            RefreshPeople(c);
            RebuildDerived(c);
            RefreshInsight(c);
            RefreshStates(c, announce: true);
        }
        if (_source.HasSettlementKnowHowRetention)
        {
            _source.EnsureKnowHowRetention(catalog.LineageCodes.Count);
            _source.SetKnowHowDiscardHandler(OnKnowHowDiscarded);
        }
    }

    // ---- public surface -------------------------------------------------------------------

    public ResearchCatalog Catalog => _catalog;
    public int CivCount => _civs.Length;
    public long Tick => _tick;
    public IReadOnlyList<ResearchEvent> Events => _events;
    public void ClearEvents() => _events.Clear();

    public int Era(int civ) => _civs[civ].Era;
    public bool IsDone(int civ, int project) => _civs[civ].Done[project];
    public ProjectState State(int civ, int project) => _civs[civ].LastState[project];
    public int Slot(int civ, int slot) => _civs[civ].Slots[slot];
    public IReadOnlyList<int> Queue(int civ) => _civs[civ].Queue;
    public int DoneCount(int civ) { int n = 0; foreach (bool d in _civs[civ].Done) if (d) n++; return n; }
    public int DoneInEra(int civ, int era) => _civs[civ].DoneByEra[era];
    public Fix64 Progress(int civ, int project) => _civs[civ].Progress[project];
    internal void FixtureAddMasteryLegacy(int civ, Fix64 amount) => _civs[civ].MasteryLegacy += amount;
    internal void FixtureAddKnowHow(int civ, int lineage, Fix64 amount) => _civs[civ].KnowHow[lineage] += amount;
    public Fix64 KnowHow(int civ, int lineage) => _civs[civ].KnowHow[lineage];
    public Fix64 KnowHowApplied(int civ, int project) => _civs[civ].KnowHowApplied[project];
    public Fix64 InsightPerYear(int civ) => _civs[civ].InsightPerYear;
    public Fix64 CommonsPerYear(int civ) => _civs[civ].CommonsPerYear;
    public bool IsPioneer(int civ, int project) => _civs[civ].Pioneer[project];
    public int FirstBy(int project) => _firstBy[project];
    public long CompletedTick(int civ, int project) => _civs[civ].DoneTick[project];
    public Fix64 Legacy(int civ) => _civs[civ].MasteryLegacy + _civs[civ].ThrivingLegacy + _civs[civ].WondersLegacy;
    public Fix64 WondersLegacy(int civ) => _civs[civ].WondersLegacy;
    public Fix64 ThrivingLegacy(int civ) => _civs[civ].ThrivingLegacy;
    public Fix64 MasteryLegacy(int civ) => _civs[civ].MasteryLegacy;
    public void EnableDiagnosticGenerationCounters()
    {
        _diagnosticInsightGenerated ??= new Fix64[_civs.Length];
        _diagnosticKnowHowGenerated ??= new Fix64[_civs.Length][];
        for (int c = 0; c < _civs.Length; c++)
            _diagnosticKnowHowGenerated[c] ??= new Fix64[_catalog.LineageCodes.Count];
    }
    public Fix64 DiagnosticInsightGenerated(int civ) => _diagnosticInsightGenerated?[civ] ?? Fix64.Zero;
    public Fix64 DiagnosticKnowHowGenerated(int civ, int lineage) =>
        _diagnosticKnowHowGenerated is { } generated && (uint)lineage < (uint)generated[civ].Length
            ? generated[civ][lineage] : Fix64.Zero;
    public int BeaconBoons(int civ) => _civs[civ].BeaconBoons;
    public bool CouncilOn(int civ) => _civs[civ].Council;

    /// <summary>Marks a civilization as run by an AI Spark: its slots are its own plan, not the Council's ranking.</summary>
    public void SetAiControlled(int civ, bool on) => _civs[civ].AiControlled = on;
    public bool IsAiControlled(int civ) => _civs[civ].AiControlled;

    /// <summary>
    /// Applies a research command (SetSlot, QueueProject, DequeueProject, SetLeaning, SetCouncil) to its civilization now.
    /// The AI uses the same commands a player does (docs/MVP/14 §2).
    /// </summary>
    public void ApplyOrder(in Command command) => Apply(command, _tick);
    public int Leaning(int civ, int theme) => _civs[civ].Leaning[theme];
    public bool InContact(int a, int b) => _contact[a * _civs.Length + b];
    public ulong SeenMask(int civ) => _civs[civ].SeenMask;

    /// <summary>The civilization-wide share of people who know a completed method (docs/MVP/02 §10).</summary>
    public Fix64 AdoptionFraction(int civ, int project)
    {
        CivResearch c = _civs[civ];
        if (!c.Done[project]) return Fix64.Zero;
        if (!_catalog.Projects[project].SpreadsAsSkill) return Fix64.One;
        Fix64[]? arr = c.Adoption[project];
        if (arr is null) return Fix64.One;
        Fix64 total = Fix64.Zero, know = Fix64.Zero;
        for (int s = 0; s < CivResearch.MaxSettlements; s++)
        {
            total += _people[civ][s];
            know += arr[s] * _people[civ][s];
        }
        return total.Raw == 0 ? Fix64.Zero : Fix64.Min(Fix64.One, know / total);
    }

    /// <summary>Product of the civilization's multipliers on a named stat (percent and multiplier mods), adoption-scaled.</summary>
    public Fix64 ModifierMultiplier(int civ, string stat)
    {
        int i = _catalog.StatIndex(stat);
        return i < 0 ? Fix64.One : _civs[civ].ModMult[i];
    }

    public Fix64 ModifierFlat(int civ, string stat)
    {
        int i = _catalog.StatIndex(stat);
        return i < 0 ? Fix64.Zero : _civs[civ].ModFlat[i];
    }

    /// <summary>The population-average multiplier on one cause of death from completed projects (docs/MVP/11 §1).</summary>
    public Fix64 HazardMultiplier(int civ, string cause)
    {
        for (int i = 0; i < ResearchCatalog.HazardCauses.Length; i++)
            if (ResearchCatalog.HazardCauses[i] == cause) return _civs[civ].HazardMult[i];
        throw new ArgumentException($"Unknown cause {cause}.", nameof(cause));
    }

    /// <summary>Effective research cost now: list cost × Diffusion × EraLag × gate discounts (docs/MVP/02 §8.3).</summary>
    public Fix64 EffectiveCost(int civ, int project)
    {
        CivResearch c = _civs[civ];
        ProjectDef def = _catalog.Projects[project];
        Fix64 cost = def.Cost;
        int knowers = 0, embassyKnowers = 0;
        // DIP-09: its diffusion bonus is an embassy's, so it applies only to the rivals the civilization keeps an embassy with.
        bool embassyRule = Rules.IsDiscovery && _dip09 >= 0 && c.Done[_dip09] && EmbassyOracle is not null;
        for (int o = 0; o < _civs.Length; o++)
            if (o != civ && InContact(civ, o) && _civs[o].Done[project])
            {
                knowers++;
                if (embassyRule && EmbassyOracle!(civ, o)) embassyKnowers++;
            }
        // The Great Library (LRN-06, once built) doubles each knowing civilization's discount; the floor stays, so a cost never goes below it.
        Fix64 step = _wonderLibrary >= 0 && c.WondersBuilt.BinarySearch(_wonderLibrary) >= 0 ? _diffusionStep * 2 : _diffusionStep;
        if (Rules.IsFief && _com10 >= 0 && c.Done[_com10] && _statDiffusionDiscount >= 0)
        {
            step *= c.ModMult[_statDiffusionDiscount];
            // LRN-09's diffusion bonus is a society's: without a scholar at work in one, the row's share of the modifier is taken back out.
            if (Rules.IsDiscovery && _lrn09 >= 0 && c.Done[_lrn09] && !_source.SocietyStaffed(civ))
                step = step / ProjectModFactor(civ, _lrn09, "diffusion_discount");
        }
        if (Rules.IsModern && _trd14 >= 0 && c.Done[_trd14])
            step *= Fix64.FromRatio(13, 10); // TRD-14 global trade order: 30% stronger diffusion per contacted knower (P).
        Fix64 reduction = step * knowers;
        if (embassyRule && Rules.IsFief && _com10 >= 0 && c.Done[_com10] && _statDiffusionDiscount >= 0 && knowers > embassyKnowers)
            reduction = step * embassyKnowers + step / ProjectModFactor(civ, _dip09, "diffusion_discount") * (knowers - embassyKnowers);
        Fix64 discount = knowers > 0 ? Fix64.Max(_diffusionFloor, Fix64.One - reduction) : Fix64.One;
        if (Rules.IsDiscovery)
        {
            // INQ-08 (every project) and NUM-11 (INQ projects) are research-side cost modifiers: they share the diffusion discount's floor, so no stack reaches zero.
            Fix64 extra = Fix64.One;
            if (_statProjectCost >= 0) extra *= c.ModMult[_statProjectCost];
            if (_statInqProjectCost >= 0 && def.Id.StartsWith("INQ-", StringComparison.Ordinal)) extra *= c.ModMult[_statInqProjectCost];
            if (_statChmMetCost >= 0 && (def.Id.StartsWith("CHM-", StringComparison.Ordinal) || def.Id.StartsWith("MET-", StringComparison.Ordinal))) extra *= c.ModMult[_statChmMetCost]; // INQ-10
            if (extra != Fix64.One) discount = Fix64.Max(_diffusionFloor, discount * extra);
        }
        if (knowers > 0 || discount != Fix64.One) cost = cost * discount;
        int lag = c.Era - def.Era;
        if (lag > 0) cost = cost * FixMath.PowInt(_eraLag, lag);
        foreach (Gate g in def.Gates)
            if (g.Kind == GateKind.Climate && g.Target == c.ClimateTarget) cost = cost * ClimateDiscount;
        // INQ-05: machine (MEC) and energy (NRG) projects cost 10% less, applied to the current cost like every other discount (no credit for work already done).
        if (_statMecNrgCost >= 0 && (def.Id.StartsWith("MEC-", StringComparison.Ordinal) || def.Id.StartsWith("NRG-", StringComparison.Ordinal))) cost = cost * c.ModMult[_statMecNrgCost];
        if (Rules.IsModern && ModernCharterResearchCostFactor is { } charterFactor) cost *= charterFactor(civ, def.Id);
        if (Rules.IsModern && def.Id == "WAY-13" && ModernSatelliteResearchCostFactor is { } satelliteFactor) cost *= satelliteFactor(civ);
        if (Rules.IsModern && def.Id == "LRN-12" && ModernLrn12ResearchCostFactor is { } lrn12Factor) cost *= lrn12Factor(civ);
        return cost;
    }

    /// <summary>The factor a completed project contributes to a stat's multiplier, as <see cref="RebuildDerived"/> folds it in (1 when it has none).</summary>
    private Fix64 ProjectModFactor(int civ, int project, string stat)
    {
        CivResearch c = _civs[civ];
        ProjectDef def = _catalog.Projects[project];
        Fix64 adopted = def.SpreadsAsSkill ? AdoptionFraction(civ, project) : Fix64.One;
        Fix64 pioneer = c.Pioneer[project] ? PioneerBonus : Fix64.One;
        Fix64 factor = Fix64.One;
        foreach (EffectDef e in def.Effects)
            if (e.Kind == EffectKind.Mod && e.Stat == stat && e.HasValue && e.Op == "mult")
                factor *= Fix64.One + (e.Value - Fix64.One) * adopted * pioneer;
        return factor;
    }

    /// <summary>Completions since the last call, for the economy to apply as <see cref="CommandKind.CompleteProject"/>.</summary>
    public void TakeCompletions(List<(int Civ, int Project)> into)
    {
        into.AddRange(_completions);
        _completions.Clear();
    }

    /// <summary>
    /// Records that two civilizations met: each now knows what the other has completed (Glimpsed, and it satisfies
    /// their [Seen] gates), and Diffusion discounts apply (docs/MVP/02 §14). M5 calls this from first contact.
    /// </summary>
    public void RecordContact(int a, int b)
    {
        if (a == b || InContact(a, b)) return;
        _contact[a * _civs.Length + b] = true;
        _contact[b * _civs.Length + a] = true;
        Emit((byte)a, ResearchEventKind.ContactMade, -1, b, 0);
        Emit((byte)b, ResearchEventKind.ContactMade, -1, a, 0);
        for (int p = 0; p < _catalog.Count; p++)
        {
            if (_civs[a].Done[p]) _civs[b].KnownByContact[p] = true;
            if (_civs[b].Done[p]) _civs[a].KnownByContact[p] = true;
        }
        RefreshStates(a, announce: true);
        RefreshStates(b, announce: true);
    }

    /// <summary>
    /// Marks gate targets as seen (bit i = target i): traded goods satisfy [Seen] gates for those goods (docs/MVP/13 §4.2).
    /// </summary>
    public void AddSeen(int civ, ulong mask)
    {
        CivResearch c = _civs[civ];
        ulong fresh = mask & ~c.SeenMask;
        if (fresh == 0) return;
        c.SeenMask |= fresh;
        for (int t = 0; t < 64; t++)
            if ((fresh & (1UL << t)) != 0) Emit((byte)civ, ResearchEventKind.SeenResource, -1, t, 0);
        RefreshStates(civ, announce: true);
    }

    /// <summary>Sets whether access gate target i is available (own territory or trade). Cutting it makes dependent projects Dormant.</summary>
    public void SetAccess(int civ, int gateTarget, bool available)
    {
        CivResearch c = _civs[civ];
        ulong bit = 1UL << gateTarget;
        c.HasMask = available ? c.HasMask | bit : c.HasMask & ~bit;
        RefreshStates(civ, announce: true);
    }

    // ---- stepping -------------------------------------------------------------------------

    public void Step(long tick, ReadOnlySpan<Command> commands)
    {
        _tick = tick;
        foreach (Command command in commands) Apply(command, tick);
        for (int c = 0; c < _civs.Length; c++) FillEmptySlots(c, tick);
        if ((tick + 1) % StepTicks == 0)
            for (int c = 0; c < _civs.Length; c++) ResearchStep(c, tick);
    }

    /// <summary>Season-end bookkeeping, after the economy's own season update (call <see cref="IResearchSource.BeginSeason"/> first).</summary>
    public void OnSeasonEnd(long tick)
    {
        _tick = tick;
        for (int c = 0; c < _civs.Length; c++)
        {
            CivResearch civ = _civs[c];
            RefreshPeople(c);
            AccrueThriving(c);
            GenerateKnowHow(c);
            _fissions.Clear();
            _source.DrainFissions(c, _fissions);
            foreach ((int parent, int daughter) in _fissions) InheritAdoption(civ, parent, daughter);
            SpreadAdoption(c, tick);
            ulong seen = _source.SeenMask(c, this);
            if (seen != civ.SeenMask)
            {
                ulong fresh = seen & ~civ.SeenMask;
                civ.SeenMask |= seen;
                for (int t = 0; t < 64; t++)
                    if ((fresh & (1UL << t)) != 0) Emit((byte)c, ResearchEventKind.SeenResource, -1, t, 0);
            }
            civ.ClimateTarget = _source.ClimateTarget(c);
            if (_source.AccessMask(c, out ulong decided, out ulong available))
                civ.HasMask = (civ.HasMask & ~decided) | (available & decided);
            RebuildDerived(c);
            RechargeMandate(civ);
            RefreshInsight(c);
            RefreshStates(c, announce: true);
            FillEmptySlots(c, tick);
        }
    }

    /// <summary>
    /// One season of Mandate recharge (docs/MVP/22 §4.2): +1 every R seasons, R = 8 less what COM-05, COM-06 and BEL-07 give,
    /// never below MandateRechargeMin. A full Mandate does not accumulate: the counter waits at zero until a point is spent.
    /// </summary>
    private static void RechargeMandate(CivResearch civ)
    {
        if (!civ.MandateUnlocked) return;
        if (civ.Mandate >= civ.MandateCap) { civ.MandateCounter = 0; return; }
        civ.MandateCounter++;
        if (civ.MandateCounter < civ.MandateRecharge) return;
        civ.MandateCounter = 0;
        civ.Mandate++;
        civ.MandateEarned++;
    }

    private void Apply(Command command, long tick)
    {
        if (command.Civ >= _civs.Length) return;
        int c = command.Civ;
        CivResearch civ = _civs[c];
        switch (command.Kind)
        {
            case CommandKind.SetSlot:
                SetSlot(c, command.A, command.B, tick);
                break;
            case CommandKind.QueueProject:
                if ((uint)command.A < (uint)_catalog.Count && civ.Queue.Count < MaxQueue &&
                    !civ.Queue.Contains(command.A) && !civ.Done[command.A] && civ.LastState[command.A] >= ProjectState.Glimpsed)
                    civ.Queue.Add(command.A);
                break;
            case CommandKind.DequeueProject:
                if ((uint)command.A < (uint)civ.Queue.Count) civ.Queue.RemoveAt(command.A);
                break;
            case CommandKind.SetLeaning:
                if ((uint)command.A < 3u) civ.Leaning[command.A] = Math.Clamp(command.B, 0, 100);
                break;
            case CommandKind.SetCouncil:
                civ.Council = command.A != 0;
                break;
            case CommandKind.CompleteProject:
                // A grant (fixtures, debugging): complete without spending Insight. The economy receives the
                // same command from its caller, so it is not forwarded again.
                if ((uint)command.A < (uint)_catalog.Count && !civ.Done[command.A] &&
                    (_catalog.Projects[command.A].Numeric || DiagnosticDraftProjectGrantsEnabled &&
                        (Rules.IsFief && (_catalog.Projects[command.A].Era == Rules.LastResearchEra || Rules.IsDiscovery && _catalog.Projects[command.A].Era == 5) ||
                         Rules.IsModern && _catalog.Projects[command.A].Era == 8)))
                {
                    ProjectDef project = _catalog.Projects[command.A];
                    bool beforeOwnKey5 = Rules.IsFief && project.Era == Rules.LastResearchEra &&
                        !civ.Done[_catalog.KeystoneLeaving(Rules.LastResearchEra - 1)];
                    if (project.Era <= Rules.LastResearchEra && !beforeOwnKey5)
                        Complete(c, command.A, tick, forwardToEconomy: false);
                }
                break;
        }
    }

    private void SetSlot(int c, int slot, int project, long tick)
    {
        CivResearch civ = _civs[c];
        if ((uint)slot >= CivResearch.SlotCount) return;
        if (project < 0)
        {
            if (civ.Slots[slot] >= 0)
            {
                civ.Slots[slot] = -1;
                civ.SlotEmptySince[slot] = tick;
                RefreshStates(c, announce: false);
            }
            return;
        }
        // An AI may plan immediately, but it cannot commit a fresh project into an open slot until its selection
        // delay has elapsed. Its queued picks use the same gate in PickForSlot below.
        if (civ.AiControlled && civ.Slots[slot] < 0 && tick - civ.SlotEmptySince[slot] < civ.CouncilDelay) return;
        if ((uint)project >= (uint)_catalog.Count) return;
        ProjectState state = civ.LastState[project];
        if (state != ProjectState.Available && state != ProjectState.Slotted) return;
        int other = civ.SlotOf(project);
        if (other == slot) return;
        if (other >= 0)
        {
            // Dragging between slots re-ranks; progress is untouched.
            civ.Slots[other] = civ.Slots[slot];
            if (civ.Slots[other] < 0) civ.SlotEmptySince[other] = tick;
        }
        civ.Slots[slot] = project;
        civ.LastState[project] = ProjectState.Slotted;
        civ.Queue.Remove(project);
        Emit((byte)c, ResearchEventKind.SlotFilled, project, slot, 0);
        RefreshStates(c, announce: false);
    }

    private void ResearchStep(int c, long tick)
    {
        CivResearch civ = _civs[c];
        if (civ.InsightDirty) RefreshInsight(c);
        Fix64 perStep = civ.InsightPerYear / StepsPerYear;
        if (_diagnosticInsightGenerated is { } generatedInsight) generatedInsight[c] += perStep;
        int totalWeight = 0;
        for (int s = 0; s < CivResearch.SlotCount; s++) if (civ.Slots[s] >= 0) totalWeight += _slotWeight[s];
        if (totalWeight == 0) return;
        // Decide every slot's share before anything completes, so a cascade mid-step cannot change who gets what.
        Span<int> project = stackalloc int[CivResearch.SlotCount];
        Span<Fix64> amount = stackalloc Fix64[CivResearch.SlotCount];
        for (int s = 0; s < CivResearch.SlotCount; s++)
        {
            project[s] = civ.Slots[s];
            if (project[s] < 0) continue;
            // The 4:2:1 split among occupied slots; an empty slot's share goes to the others.
            amount[s] = perStep * _slotWeight[s] / totalWeight + civ.SlotCarry[s];
            civ.SlotCarry[s] = Fix64.Zero;
        }
        for (int s = 0; s < CivResearch.SlotCount; s++)
            // An earlier slot can overflow through a completed project after Cascade has
            // moved this slot's project forward. If that project also completes from the
            // overflow, do not apply its stale pre-cascade slot share a second time.
            if (project[s] >= 0 && !civ.Done[project[s]]) AddProgress(c, project[s], amount[s], tick);
        if (civ.CouncilDelay == 0 && civ.Council && !civ.AiControlled) RankByCouncil(c);
    }

    /// <summary>Adds Insight to a project, with Know-how, and completes it, passing the overflow on (docs/MVP/02 §8.2).</summary>
    private void AddProgress(int c, int p, Fix64 amount, long tick)
    {
        CivResearch civ = _civs[c];
        while (true)
        {
            ProjectDef def = _catalog.Projects[p];
            Fix64 cost = EffectiveCost(c, p);
            Fix64 progress = civ.Progress[p] + amount;
            if (def.Lineage >= 0)
            {
                // Know-how drains into a slotted project of its lineage at up to the slot's Insight rate,
                // and may cover at most half of the project's cost (docs/MVP/02 §9).
                Fix64 room = Fix64.Max(Fix64.Zero, cost * KnowHowCostShare - civ.KnowHowApplied[p]);
                Fix64 kh = Fix64.Min(civ.KnowHow[def.Lineage], Fix64.Min(amount, room));
                if (kh.Raw > 0)
                {
                    civ.KnowHow[def.Lineage] -= kh;
                    civ.KnowHowApplied[p] += kh;
                    if (_source.HasSettlementKnowHowRetention)
                        _source.DebitKnowHowBuckets(c, def.Lineage, kh);
                    progress += kh;
                }
                // LRN-09: a staffed society lets a share of the other lineages' Know-how count toward this project (the donors pay ten for each one given).
                if (Rules.IsDiscovery && _lrn09 >= 0 && civ.Done[_lrn09] && _societySpillover > Fix64.Zero && _source.SocietyStaffed(c))
                {
                    Fix64 want = Fix64.Min(amount - kh, Fix64.Max(Fix64.Zero, cost * KnowHowCostShare - civ.KnowHowApplied[p]));
                    for (int other = 0; other < civ.KnowHow.Length && want.Raw > 0; other++)
                    {
                        if (other == def.Lineage) continue;
                        Fix64 give = Fix64.Min(civ.KnowHow[other] * _societySpillover, want);
                        if (give.Raw <= 0) continue;
                        Fix64 paid = give / _societySpillover;
                        civ.KnowHow[other] -= paid;
                        civ.KnowHowApplied[p] += give;
                        if (_source.HasSettlementKnowHowRetention) _source.DebitKnowHowBuckets(c, other, paid);
                        progress += give;
                        want -= give;
                    }
                }
            }
            if (progress < cost) { civ.Progress[p] = progress; return; }
            amount = progress - cost;
            civ.Progress[p] = cost;
            int slot = civ.SlotOf(p);
            Complete(c, p, tick, forwardToEconomy: true);
            // Cascade: the others slide up, the queue or the Council fills the last slot (docs/MVP/08 §7). The overflow
            // goes to whichever project now holds the freed slot's place.
            Cascade(c, tick);
            int next = slot >= 0 ? civ.Slots[slot] : -1;
            if (next < 0)
            {
                if (slot >= 0) civ.SlotCarry[slot] += amount;
                return;
            }
            p = next;
        }
    }

    /// <summary>Slides slotted projects up to close gaps and fills what is left empty at the bottom.</summary>
    private void Cascade(int c, long tick)
    {
        CivResearch civ = _civs[c];
        int write = 0;
        for (int s = 0; s < CivResearch.SlotCount; s++)
            if (civ.Slots[s] >= 0) civ.Slots[write++] = civ.Slots[s];
        for (int s = write; s < CivResearch.SlotCount; s++) civ.Slots[s] = -1;
        if (write < CivResearch.SlotCount) civ.SlotEmptySince[write] = tick; // the slot that just opened at the bottom
        FillEmptySlots(c, tick);
    }

    /// <summary>Fills empty slots from the queue, then (after the grace period) from the Council.</summary>
    private void FillEmptySlots(int c, long tick)
    {
        CivResearch civ = _civs[c];
        for (int s = 0; s < CivResearch.SlotCount; s++)
            if (civ.Slots[s] < 0) PickForSlot(c, s, tick);
    }

    private int PickForSlot(int c, int slot, long tick)
    {
        CivResearch civ = _civs[c];
        // Queues are a plan, not an exemption from the AI's selection latency. Hold both queued and Council picks
        // until the newly opened slot has been empty for the configured delay.
        if (civ.AiControlled && tick - civ.SlotEmptySince[slot] < civ.CouncilDelay) return -1;
        for (int i = 0; i < civ.Queue.Count; i++)
        {
            int q = civ.Queue[i];
            if (civ.Done[q]) { civ.Queue.RemoveAt(i); i--; continue; }
            if (civ.LastState[q] != ProjectState.Available) continue;
            civ.Queue.RemoveAt(i);
            Place(c, slot, q, fromCouncil: false, CouncilReason.Cheap);
            return q;
        }
        if (!civ.Council || tick - civ.SlotEmptySince[slot] < civ.CouncilDelay) return -1;
        int pick = CouncilPick(c, out CouncilReason reason);
        if (pick < 0) return -1;
        Place(c, slot, pick, fromCouncil: true, reason);
        return pick;
    }

    private void Place(int c, int slot, int project, bool fromCouncil, CouncilReason reason)
    {
        CivResearch civ = _civs[c];
        civ.Slots[slot] = project;
        civ.LastState[project] = ProjectState.Slotted;
        Emit((byte)c, ResearchEventKind.SlotFilled, project, slot, fromCouncil ? 2 : 1);
        if (fromCouncil) Emit((byte)c, ResearchEventKind.CouncilPick, project, slot, (int)reason);
    }

    // ---- completion -----------------------------------------------------------------------

    private void Complete(int c, int p, long tick, bool forwardToEconomy)
    {
        CivResearch civ = _civs[c];
        ProjectDef def = _catalog.Projects[p];
        civ.Done[p] = true;
        civ.DoneTick[p] = tick;
        civ.Queue.Remove(p);
        int slot = civ.SlotOf(p);
        if (slot >= 0) { civ.Slots[slot] = -1; civ.SlotEmptySince[slot] = tick; }
        if (!def.IsKeystone) civ.DoneByEra[def.Era]++;

        int practice = def.Practice.Length > 0 ? _catalog.PracticeIndex(def.Practice[0].Action) : -1;
        long innovator = _source.ChooseInnovator(c, p, practice);
        bool inEra = def.Era >= civ.Era;
        Emit((byte)c, ResearchEventKind.Completed, p, (int)(innovator & 0x7fffffff), 0);
        // Backfills are cheap and numerous: they get no Moment, only a batched Chronicle line (docs/MVP/07 F8).
        Emit((byte)c, ResearchEventKind.Moment, p, inEra ? 1 : 0, 0);
        for (int e = 0; e < def.Effects.Length; e++)
        {
            VisibleChange visual = def.Effects[e].Visual;
            if (visual != VisibleChange.None) Emit((byte)c, ResearchEventKind.VisibleChange, p, (int)visual, e);
        }

        // Legacy units per era (docs/MVP/22 §3.3): Mastery 2 x (era + 1), First 3 x (era + 1), four times that for a Keystone or Wonder.
        civ.MasteryLegacy += _catalog.MasteryUnits(def);
        if (_firstBy[p] < 0)
        {
            _firstBy[p] = c;
            civ.Pioneer[p] = true;
            // Being first is a story, not a score (2026-11-06): it pays only what FirstUnits says, which the pack sets to zero.
            Fix64 points = _catalog.FirstUnits(def);
            Emit((byte)c, ResearchEventKind.FirstClaimed, p, points.FloorToInt(), 0);
        }

        if (def.SpreadsAsSkill)
        {
            var arr = new Fix64[CivResearch.MaxSettlements];
            Fix64 people = _people[c][0];
            arr[0] = people > Fix64.One ? Fix64.One / people : Fix64.One;
            civ.Adoption[p] = arr;
            civ.AdoptionAge[p] = 0;
        }

        for (int o = 0; o < _civs.Length; o++)
        {
            if (o == c || !InContact(c, o)) continue;
            _civs[o].KnownByContact[p] = true;
            RefreshStates(o, announce: true);
        }

        if (def.IsKeystone) AdvanceEra(c, p, def);
        if (forwardToEconomy) _completions.Add((c, p));
        RebuildDerived(c);
        // A `mandate` effect's `start` is a one-off grant when the project completes (KEY-3 gives the first point).
        int startGrant = 0;
        foreach (EffectDef e in def.Effects)
            if (e.Kind == EffectKind.Mandate) startGrant += e.MandateStart;
        if (startGrant != 0) civ.Mandate = Math.Clamp(civ.Mandate + startGrant, 0, Math.Max(0, civ.MandateCap));
        civ.InsightDirty = true;
        RefreshStates(c, announce: true);
    }

    private void AdvanceEra(int c, int keystone, ProjectDef def)
    {
        CivResearch civ = _civs[c];
        civ.Era = def.Enters;
        // Era Boon (docs/MVP/02 §13): +1 Beacon for a Reach-leaning civilization, otherwise +5% Insight.
        bool beacon = civ.Leaning[2] > civ.Leaning[0] && civ.Leaning[2] > civ.Leaning[1];
        if (beacon) civ.BeaconBoons++;
        else civ.EraBoonInsight = civ.EraBoonInsight * (Fix64.One + _eraBoon);
        Emit((byte)c, ResearchEventKind.EraAdvanced, keystone, def.Enters, beacon ? 1 : 0);
    }

    // ---- states, gates, glimpses ----------------------------------------------------------

    private bool SeenSatisfied(CivResearch civ, ProjectDef def)
    {
        foreach (Gate g in def.Gates)
        {
            if (g.Kind != GateKind.Seen) continue;
            if ((civ.SeenMask & (1UL << g.Target)) == 0 && !civ.KnownByContact[def.Index]) return false;
        }
        return true;
    }

    private bool AccessSatisfied(CivResearch civ, ProjectDef def)
    {
        foreach (Gate g in def.Gates)
            if (g.Kind == GateKind.Has && (civ.HasMask & (1UL << g.Target)) == 0) return false;
        return true;
    }

    private ProjectState ComputeState(CivResearch civ, ProjectDef def)
    {
        int p = def.Index;
        if (civ.Done[p]) return AccessSatisfied(civ, def) ? ProjectState.Completed : ProjectState.Dormant;
        if (!def.Numeric || def.Era > civ.Era || def.Era > Rules.LastResearchEra) return ProjectState.Hidden;
        if (!SeenSatisfied(civ, def)) return ProjectState.Hidden;
        int missing = 0;
        foreach (int r in def.Requires) if (!civ.Done[r]) missing++;
        if (Rules.IsModern && p == _key8)
        {
            if (_min12 >= 0 && !civ.Done[_min12]) missing++;
            if (_inq13 >= 0 && !civ.Done[_inq13]) missing++;
        }
        if (def.RequiresAny.Length > 0)
        {
            bool any = false;
            foreach (int r in def.RequiresAny) if (civ.Done[r]) { any = true; break; }
            if (!any) missing++;
        }
        if (def.IsKeystone && civ.DoneByEra[def.BreadthEra] < def.BreadthMin) missing++;
        if (missing == 0) return civ.SlotOf(p) >= 0 ? ProjectState.Slotted : ProjectState.Available;
        // A keystone is always on the horizon of its own era; others glimpse when one step away or known to a contact.
        if (missing == 1 || civ.KnownByContact[p] || def.IsKeystone) return ProjectState.Glimpsed;
        return ProjectState.Hidden;
    }

    private void RefreshStates(int c, bool announce)
    {
        CivResearch civ = _civs[c];
        for (int p = 0; p < _catalog.Count; p++)
        {
            ProjectState now = ComputeState(civ, _catalog.Projects[p]);
            ProjectState before = civ.LastState[p];
            if (now == before) continue;
            civ.LastState[p] = now;
            if (!announce) continue;
            if (now == ProjectState.Glimpsed && before == ProjectState.Hidden)
                Emit((byte)c, ResearchEventKind.Glimpsed, p, 0, 0);
            else if (now == ProjectState.Available && before is ProjectState.Hidden or ProjectState.Glimpsed)
                Emit((byte)c, ResearchEventKind.Unlocked, p, 0, 0);
            else if (now == ProjectState.Dormant) Emit((byte)c, ResearchEventKind.DormantChanged, p, 1, 0);
            else if (before == ProjectState.Dormant && now == ProjectState.Completed) Emit((byte)c, ResearchEventKind.DormantChanged, p, 0, 0);
        }
    }

    // ---- Insight and Know-how -------------------------------------------------------------

    /// <summary>
    /// Thriving Legacy (docs/MVP/22 §3.3): each season a civilization earns √people ÷ divisor, scaled by one minus its worst
    /// settlement's famine and by one minus its disease share. It pays for fixing a weakness as much as for any road through the
    /// tree, and the square root keeps a bigger civilization from simply outrunning a smaller one.
    /// </summary>
    private void AccrueThriving(int c)
    {
        Fix64 people = Fix64.Zero;
        for (int s = 0; s < CivResearch.MaxSettlements; s++) people += _people[c][s];
        if (people <= Fix64.Zero) return;
        UrgencySignals signals = _source.GetSignals(c);
        Fix64 wellbeing = (Fix64.One - Fix64.Clamp(signals.Famine, Fix64.Zero, Fix64.One)) * (Fix64.One - Fix64.Clamp(signals.Disease, Fix64.Zero, Fix64.One));
        Fix64 thriving = Fix64.Sqrt(people) * wellbeing / Fix64.FromInt(_catalog.LegacyThrivingDivisor);
        if (Rules.IsModern && ModernCharterThrivingFactor is { } charterFactor) thriving *= charterFactor(c);
        _civs[c].ThrivingLegacy += thriving;
    }

    private void RefreshPeople(int c)
    {
        int n = Math.Min(_source.SettlementCount(c), CivResearch.MaxSettlements);
        for (int s = 0; s < CivResearch.MaxSettlements; s++)
            _people[c][s] = s < n ? _source.SettlementPeople(c, s) : Fix64.Zero;
    }

    private void RefreshInsight(int c)
    {
        CivResearch civ = _civs[c];
        InsightInputs inputs = _source.GetInsightInputs(c);
        Fix64 lmCommons = civ.ModMult[_statCommons];
        // Hearth settlements only (FIR-03): scale the bonus by the share of Commons produced at hearths.
        lmCommons = Fix64.One + (lmCommons - Fix64.One) * inputs.HearthShare;
        Fix64 lmElder = civ.ModMult[_statElder];
        int settlements = Math.Max(1, inputs.Settlements);
        // Before SOC-03 daughter bands share Insight at half strength (docs/MVP/09 §7.4).
        Fix64 ties = civ.Done[_soc03] ? Fix64.One
            : (Fix64.One + _lowTies * (settlements - 1)) / settlements;
        // CER-10 (Fief): the spectacle bonus reaches only the elders who hold a pair, so it weights the elder head count rather than multiplying every elder.
        Fix64 spectacleShare = Rules.IsFief && inputs.Elders.Raw > 0 ? Fix64.Min(Fix64.One, inputs.SpectacleHolders / inputs.Elders) : Fix64.Zero;
        Fix64 spectacleLift = Fix64.One + (civ.SpectacleElderMult - Fix64.One) * spectacleShare;
        Fix64 effective = (inputs.Adults + _elderCommons * lmElder * spectacleLift * inputs.Elders) * ties;
        Fix64 commons = _commonsCoef * FixMath.Pow(effective, _commonsExp) * lmCommons;
        if (_statSchool >= 0) commons *= Fix64.One + (civ.ModMult[_statSchool] - Fix64.One) * inputs.TaughtShare;
        if (_statMassEducation >= 0) commons *= civ.ModMult[_statMassEducation];
        // GOV-14 (Modern): universal suffrage lifts Commons Insight by 10%; it does not multiply staffed roles.
        if (Rules.IsModern && _gov14 >= 0 && civ.Done[_gov14]) commons *= Fix64.FromRatio(11, 10);

        Fix64 roles = Fix64.Zero;
        for (int r = 0; r < _catalog.Roles.Count; r++)
        {
            RoleDef role = _catalog.Roles[r];
            if (role.Insight.Raw == 0 || role.UnlockedBy < 0 || !civ.Done[role.UnlockedBy]) continue;
            Fix64 heads = inputs.RoleHeads is { } h && r < h.Length ? h[r] : Fix64.Zero;
            Fix64 output = heads * role.Insight;
            if (r == _roleElder) output = output * lmElder * spectacleLift;
            // ART-09 (Fief): illuminated manuscripts lift only the Insight of monks at a staffed monastery, which is every monk head the economy reports.
            if (Rules.IsFief && r == _roleMonk && _statMonasteryInsight >= 0) output = output * civ.ModMult[_statMonasteryInsight];
            // ART-10 (Discovery): patron-funded masters, the monks of a staffed monastery, work a tenth better while a court or a Wonder stands.
            if (Rules.IsDiscovery && r == _roleMonk && inputs.PatronFundsMasters && _statArtInsight >= 0) output = output * civ.ModMult[_statArtInsight];
            // E3 roles by structure (docs/MVP/22 §8.4): COM-06 ×1.5 scribe output, NUM-06 +4 a Priest, SOC-08 +10% role Insight.
            if (r == _roleScribe && _statScribe >= 0) output = output * civ.ModMult[_statScribe];
            if (r == _rolePriest && _statPriest >= 0) output = output + heads * civ.ModFlat[_statPriest];
            // The Iron chapter's learning mods apply to one role each (docs/MVP/26 §2.3 "Insight +x%" names its pool): scholars, and the scribes' own output.
            if (r == _roleScholar && _statScholar >= 0) output = output * civ.ModMult[_statScholar];
            if (r == _roleResearcher && _statResearcherComputer >= 0 && inputs.ModernComputingCenterStaffed)
                output = output * civ.ModMult[_statResearcherComputer];
            if (r == _roleScribe && _statScribeLearning >= 0) output = output * civ.ModMult[_statScribeLearning];
            if (Rules.IsFief && _com09 >= 0 && civ.Done[_com09] && (r == _roleScribe || r == _roleScholar) && _statWritingRoleOutput >= 0)
                output = output * civ.ModMult[_statWritingRoleOutput];
            if ((r == _roleScribe || r == _rolePriest) && _statRoleInsight >= 0) output = output * civ.ModMult[_statRoleInsight];
            roles += output;
        }
        // InsightCalibration re-fits the whole formula to the live demography (docs/MVP/07c §7).
        Fix64 scale = inputs.InsightScale * _calibration * civ.EraBoonInsight;
        // INQ-08 (Discovery): the scientific method lifts the staffed Insight sources (roles and institutions), not the Commons.
        Fix64 staffed = roles * inputs.RolesScale + inputs.StructureOutput;
        if (Rules.IsDiscovery && _statInsightTotal >= 0) staffed *= civ.ModMult[_statInsightTotal];
        Fix64 year = (commons + staffed) * scale;
        civ.CommonsPerYear = commons * scale;
        civ.InsightPerYear = year;
        civ.InsightDirty = false;
    }

    private void GenerateKnowHow(int c)
    {
        CivResearch civ = _civs[c];
        Array.Clear(_practiceWork);
        _source.GetPractice(c, this, _practiceWork, out Fix64 practisingShare);
        Fix64 totalWork = Fix64.Zero;
        foreach (Fix64 w in _practiceWork) totalWork += w;
        if (totalWork.Raw == 0) return;
        InsightInputs inputs = _source.GetInsightInputs(c);
        // A practising figure generates Know-how worth 35% of its own Commons Insight (docs/MVP/07 F4), here the
        // season's Commons scaled by how much of the population is practising.
        Fix64 season = civ.CommonsPerYear / 4 * _knowHowOfCommons * practisingShare * inputs.KnowHowScale * civ.KnowHowGain;
        civ.KnowHowPerYear = season * 4;
        bool retainLocally = _source.HasSettlementKnowHowRetention;
        int settlementCount = retainLocally ? _source.RetentionSettlementCount(c) : 0;
        int[] settlementIds = retainLocally ? new int[settlementCount] : Array.Empty<int>();
        if (retainLocally && _source.CopyRetentionSettlementIds(c, settlementIds) != settlementCount)
            throw new InvalidOperationException("Fief Know-how settlement list changed during seasonal generation.");
        Fix64[] localPractice = retainLocally
            ? new Fix64[settlementCount * _practiceWork.Length]
            : Array.Empty<Fix64>();
        if (retainLocally) _source.GetPracticeBySettlement(c, this, localPractice);
        for (int a = 0; a < _practiceWork.Length; a++)
        {
            if (_practiceWork[a].Raw == 0) continue;
            Fix64 part = season * _practiceWork[a] / totalWork;
            foreach ((int lineage, int percent) in _catalog.PracticeSplit(a, civ.Era))
            {
                Fix64 generated = part * percent / 100 * civ.KnowHowLineageGain[lineage];
                civ.KnowHow[lineage] += generated;
                if (retainLocally && generated > Fix64.Zero)
                    AttributeKnowHow(c, lineage, a, generated, localPractice, settlementIds);
                if (_diagnosticKnowHowGenerated is { } diagnostic) diagnostic[c][lineage] += generated;
            }
        }
    }

    private void AttributeKnowHow(int civ, int lineage, int practice, Fix64 generated, Fix64[] localPractice, int[] settlementIds)
    {
        int settlementCount = settlementIds.Length;
        Fix64 total = Fix64.Zero;
        for (int s = 0; s < settlementCount; s++) total += localPractice[s * _practiceWork.Length + practice];
        if (total <= Fix64.Zero)
        {
            // No local provenance: retain the amount in the explicit civilization reserve.
            // The reserve is part of the same spendable pool, and is debited after settlement buckets.
            _source.AddKnowHowReserve(civ, lineage, generated);
            return;
        }
        Fix64 assigned = Fix64.Zero;
        int last = -1;
        for (int s = 0; s < settlementCount; s++)
            if (localPractice[s * _practiceWork.Length + practice] > Fix64.Zero) last = s;
        for (int s = 0; s < settlementCount; s++)
        {
            Fix64 work = localPractice[s * _practiceWork.Length + practice];
            if (work <= Fix64.Zero) continue;
            Fix64 remaining = Fix64.Max(Fix64.Zero, generated - assigned);
            Fix64 amount = s == last ? remaining : Fix64.Min(remaining, generated * work / total);
            assigned += amount;
            _source.AddKnowHowBucket(settlementIds[s], lineage, amount);
        }
    }

    private void OnKnowHowDiscarded(int civ, int lineage, Fix64 amount)
    {
        CivResearch research = _civs[civ];
        research.KnowHow[lineage] = Fix64.Max(Fix64.Zero, research.KnowHow[lineage] - amount);
    }

    // ---- derived effects (modifier registry) ----------------------------------------------

    private void RebuildDerived(int c)
    {
        CivResearch civ = _civs[c];
        Array.Fill(civ.ModMult, Fix64.One);
        Array.Clear(civ.ModFlat);
        Array.Fill(civ.HazardMult, Fix64.One);
        Array.Fill(civ.CapMult, Fix64.One);
        Array.Fill(civ.KnowHowLineageGain, Fix64.One);
        civ.AdoptMult = Fix64.One;
        civ.SpectacleElderMult = Fix64.One;
        civ.KnowHowGain = Fix64.One;
        civ.GroupCapValue = Fix64.Zero;
        civ.MandateUnlocked = false;
        civ.AdminSpan = 0;
        civ.AdminKeep = Fix64.One;
        int mandateCap = 0, mandateRecharge = 0;
        for (int p = 0; p < _catalog.Count; p++)
        {
            if (!civ.Done[p]) continue;
            ProjectDef def = _catalog.Projects[p];
            if (!def.Numeric) continue;
            // Skills spread person to person, so their numeric effects scale with adoption; structures,
            // roles, institutions and keystones land at once (docs/MVP/02 §10).
            Fix64 adopted = def.SpreadsAsSkill ? AdoptionFraction(c, p) : Fix64.One;
            Fix64 pioneer = civ.Pioneer[p] ? PioneerBonus : Fix64.One;
            foreach (EffectDef e in def.Effects)
            {
                switch (e.Kind)
                {
                    case EffectKind.Mod when e.Stat is not null && e.HasValue:
                        int s = _catalog.StatIndex(e.Stat);
                        if (Rules.IsFief && p == _cer10 && s == _statElder && e.Op == "mult")
                        {
                            civ.SpectacleElderMult = civ.SpectacleElderMult * (Fix64.One + (e.Value - Fix64.One) * adopted * pioneer);
                            break;
                        }
                        switch (e.Op)
                        {
                            case "pct": civ.ModMult[s] = civ.ModMult[s] * (Fix64.One + e.Value * adopted * pioneer); break;
                            case "mult": civ.ModMult[s] = civ.ModMult[s] * (Fix64.One + (e.Value - Fix64.One) * adopted * pioneer); break;
                            case "flat": civ.ModFlat[s] += e.Value * adopted; break;
                        }
                        break;
                    case EffectKind.Hazard when e.Cause is not null:
                        int cause = Array.IndexOf(ResearchCatalog.HazardCauses, e.Cause);
                        if (cause >= 0) civ.HazardMult[cause] = civ.HazardMult[cause] * (Fix64.One + (e.Value - Fix64.One) * adopted);
                        break;
                    // FOD-09's Population cap is not a multiplier: the Iron economy delivers it as physical public grain (docs/MVP/26 §5), so it is not applied here.
                    case EffectKind.Cap when e.Cap is CapKind.Population:
                        break;
                    case EffectKind.Cap when e.Cap is { } cap && cap != CapKind.Group:
                        civ.CapMult[(int)cap] = civ.CapMult[(int)cap] * FixMath.Pow(e.Value, e.Take);
                        break;
                    case EffectKind.Cap:
                        civ.GroupCapValue = Fix64.Max(civ.GroupCapValue, e.Value);
                        break;
                    case EffectKind.Adopt:
                        civ.AdoptMult = civ.AdoptMult * e.Value;
                        break;
                    case EffectKind.KnowHow when e.Text is not null:
                        ApplyKnowHow(civ, e.Text);
                        break;
                    case EffectKind.Mandate:
                        // Deltas summed from zero over completed projects (docs/MVP/23 §1.2); institutions, so no adoption scaling.
                        if (e.MandateStart != 0 || e.MandateCap != 0 || e.MandateRecharge != 0) civ.MandateUnlocked = true; // a Decree cost alone (DIP-04) unlocks nothing
                        mandateCap += e.MandateCap;
                        mandateRecharge += e.MandateRecharge;
                        break;
                    case EffectKind.Admin:
                        civ.AdminSpan += e.AdminSpan;
                        if (e.AdminOverreach.Raw > 0) civ.AdminKeep = civ.AdminKeep * (Fix64.One - Fix64.Min(Fix64.One, e.AdminOverreach));
                        break;
                }
            }
        }
        if (Rules.IsFief && _statAdminCapacity >= 0 && civ.AdminSpan > 0 && civ.ModMult[_statAdminCapacity] != Fix64.One)
            civ.AdminSpan = (Fix64.FromInt(civ.AdminSpan) * civ.ModMult[_statAdminCapacity] + Fix64.Half).FloorToInt(); // NUM-08, rounded as the economy does
        civ.MandateCap = Math.Max(0, mandateCap);
        civ.MandateRecharge = Math.Max(_catalog.MandateRechargeMin, mandateRecharge);
        if (civ.Mandate > civ.MandateCap) civ.Mandate = civ.MandateCap;
        civ.InsightDirty = true;
    }

    /// <summary>Parses the know_how effect text: "+20%" (all lineages) or "HNT, +10%" (one lineage).</summary>
    private void ApplyKnowHow(CivResearch civ, string text)
    {
        int percent = 0;
        bool seenDigit = false;
        foreach (char ch in text)
        {
            if (ch is >= '0' and <= '9') { percent = checked(percent * 10 + (ch - '0')); seenDigit = true; }
            else if (seenDigit) break;
        }
        if (!seenDigit) throw new InvalidDataException($"Unreadable know_how effect '{text}'.");
        Fix64 gain = Fix64.One + Fix64.FromRatio(percent, 100);
        int comma = text.IndexOf(',', StringComparison.Ordinal);
        if (comma > 0)
        {
            int lineage = _catalog.LineageIndex(text[..comma].Trim());
            if (lineage < 0) throw new InvalidDataException($"Unknown lineage in know_how effect '{text}'.");
            civ.KnowHowLineageGain[lineage] = civ.KnowHowLineageGain[lineage] * gain;
        }
        else civ.KnowHowGain = civ.KnowHowGain * gain;
    }

    // ---- adoption -------------------------------------------------------------------------

    private void InheritAdoption(CivResearch civ, int parent, int daughter)
    {
        if ((uint)parent >= CivResearch.MaxSettlements || (uint)daughter >= CivResearch.MaxSettlements) return;
        for (int p = 0; p < _catalog.Count; p++)
            if (civ.Adoption[p] is { } a) a[daughter] = a[parent];
    }

    private void SpreadAdoption(int c, long tick)
    {
        CivResearch civ = _civs[c];
        int settlements = Math.Min(_source.SettlementCount(c), CivResearch.MaxSettlements);
        Fix64 pTeach = Fix64.Min(PTeachMax, PTeachBase * civ.AdoptMult);
        Fix64 keep = Fix64.One - pTeach;
        Fix64 logKeep = FixMath.Log2(keep);
        for (int p = 0; p < _catalog.Count; p++)
        {
            if (!civ.Done[p] || civ.Adoption[p] is not { } arr || civ.AdoptionMilestone[p] >= 100) continue;
            civ.AdoptionAge[p]++;
            // A distant settlement hears of it after its lag, once some other settlement has half its people trained.
            for (int s = 0; s < settlements; s++)
            {
                if (arr[s].Raw != 0 || _people[c][s].Raw == 0) continue;
                if (civ.AdoptionAge[p] < _source.AdoptionLagSeasons(c, s)) continue;
                for (int o = 0; o < settlements; o++)
                    if (o != s && arr[o] >= Fix64.Half) { arr[s] = Fix64.One / Fix64.Max(Fix64.One, _people[c][s]); break; }
            }
            for (int s = 0; s < settlements; s++)
            {
                Fix64 f = arr[s];
                if (f.Raw == 0 || f >= Fix64.One) continue;
                Fix64 people = _people[c][s];
                // Each non-knower within three tiles meets about f x (co-workers) teachers; each teaches with p_teach.
                Fix64 neighbours = Fix64.Min(Fix64.Max(Fix64.Zero, people - Fix64.One), Fix64.FromInt(MixingNeighbours));
                Fix64 learn = Fix64.One - FixMath.Exp2(f * neighbours * logKeep);
                f = f + (Fix64.One - f) * learn;
                if (f >= Fix64.FromRatio(995, 1000)) f = Fix64.One;
                arr[s] = f;
            }
            Fix64 civWide = AdoptionFraction(c, p);
            int milestone = civWide >= Fix64.FromRatio(999, 1000) ? 100 : civWide >= Fix64.FromRatio(9, 10) ? 90 : civWide >= Fix64.Half ? 50 : 0;
            if (milestone > civ.AdoptionMilestone[p])
            {
                civ.AdoptionMilestone[p] = (byte)milestone;
                Emit((byte)c, ResearchEventKind.Adopted, p, milestone, settlements);
            }
        }
        _ = tick;
    }

    // ---- events, hashing, snapshots -------------------------------------------------------

    private void Emit(byte civ, ResearchEventKind kind, int project, int a, int b)
    {
        var e = new ResearchEvent(_tick, civ, kind, project, a, b);
        _events.Add(e);
        EventObserver?.Invoke(e);
    }

    /// <summary>A system that wants every research event as it happens (the Legend system reads innovators and Firsts), whatever the presentation does with <see cref="Events"/>. Not state.</summary>
    internal Action<ResearchEvent>? EventObserver { get; set; }

    /// <summary>The match seed (the Legend system draws its own random streams from it).</summary>
    internal ulong Seed => _seed;

    public void Hash(ref StateHasher h)
    {
        h.Add(_tick);
        if (Rules.HasMode) h.Add((int)Rules.Mode); // Bronze adds nothing, so legacy checksums are unchanged; Iron (1) and Fief (2) differ
        foreach (CivResearch civ in _civs) civ.Hash(ref h);
        // Fief can change living research inputs after the season-end Insight refresh. These cached outputs remain
        // authoritative until the next refresh, so include them in the Fief state checksum as well as its snapshot.
        if (Rules.IsFief)
            foreach (CivResearch civ in _civs)
            {
                h.Add(civ.InsightPerYear);
                h.Add(civ.CommonsPerYear);
                h.Add(civ.KnowHowPerYear);
                h.Add(civ.InsightDirty);
            }
        foreach (int f in _firstBy) h.Add(f);
        foreach (bool k in _contact) h.Add(k);
        _source.Hash(ref h);
    }

    public void WriteSnapshot(BinaryWriter w)
    {
        w.Write(_tick);
        w.Write(_civs.Length);
        w.Write(_catalog.Count);
        foreach (CivResearch civ in _civs) civ.Write(w);
        foreach (int f in _firstBy) w.Write(f);
        foreach (bool k in _contact) w.Write(k);
        _source.WriteSnapshot(w);
        if (Rules.IsFief)
        {
            w.Write(FiefInsightSnapshotMagic);
            w.Write(FiefInsightSnapshotVersion);
            w.Write(_civs.Length);
            foreach (CivResearch civ in _civs)
            {
                w.Write(civ.InsightPerYear.Raw);
                w.Write(civ.CommonsPerYear.Raw);
                w.Write(civ.KnowHowPerYear.Raw);
                w.Write(civ.InsightDirty);
            }
        }
    }

    public void ReadSnapshot(BinaryReader r)
    {
        _tick = r.ReadInt64();
        if (r.ReadInt32() != _civs.Length || r.ReadInt32() != _catalog.Count)
            throw new InvalidDataException("Research snapshot does not match this match or content pack.");
        foreach (CivResearch civ in _civs) civ.Read(r);
        for (int i = 0; i < _firstBy.Length; i++) _firstBy[i] = r.ReadInt32();
        for (int i = 0; i < _contact.Length; i++) _contact[i] = r.ReadBoolean();
        _source.ReadSnapshot(r);
        (Fix64 Insight, Fix64 Commons, Fix64 KnowHow, bool Dirty)[]? fiefInsightCache = ReadFiefInsightSnapshot(r);
        if (_source.NeedsKnowHowMigration)
            _source.MigrateKnowHow(_catalog.LineageCodes.Count, (civ, lineage) => _civs[civ].KnowHow[lineage]);
        _events.Clear();
        _completions.Clear();
        for (int c = 0; c < _civs.Length; c++)
        {
            RefreshPeople(c);
            RebuildDerived(c);
            if (fiefInsightCache is null)
                RefreshInsight(c);
            else
            {
                _civs[c].InsightPerYear = fiefInsightCache[c].Insight;
                _civs[c].CommonsPerYear = fiefInsightCache[c].Commons;
                _civs[c].KnowHowPerYear = fiefInsightCache[c].KnowHow;
                _civs[c].InsightDirty = fiefInsightCache[c].Dirty;
            }
        }
        if (Rules.IsModern) RefreshModernProjectStatesAfterRestore();
    }

    /// <summary>Project states are derived from the current chapter rules. Revalidate Modern slots on restore so an older snapshot cannot research KEY-8 under the prior closure.</summary>
    private void RefreshModernProjectStatesAfterRestore()
    {
        for (int c = 0; c < _civs.Length; c++)
        {
            CivResearch civ = _civs[c];
            RefreshStates(c, announce: false);
            for (int slot = 0; slot < CivResearch.SlotCount; slot++)
            {
                int project = civ.Slots[slot];
                if (project < 0 || civ.LastState[project] == ProjectState.Slotted) continue;
                civ.Slots[slot] = -1;
                civ.SlotEmptySince[slot] = _tick;
            }
            RefreshStates(c, announce: false);
        }
    }

    private (Fix64 Insight, Fix64 Commons, Fix64 KnowHow, bool Dirty)[]? ReadFiefInsightSnapshot(BinaryReader r)
    {
        if (!Rules.IsFief) return null;
        Stream stream = r.BaseStream;
        if (!stream.CanSeek) throw new InvalidDataException("Fief snapshots require a seekable stream for the optional research-cache trailer.");
        if (stream.Length - stream.Position < sizeof(uint)) return null;
        long start = stream.Position;
        if (r.ReadUInt32() != FiefInsightSnapshotMagic)
        {
            stream.Position = start;
            return null; // Older Fief snapshot; retain the historical rebuild behavior.
        }
        if (r.ReadInt32() != FiefInsightSnapshotVersion)
            throw new InvalidDataException("The snapshot has an unsupported Fief research-cache trailer.");
        if (r.ReadInt32() != _civs.Length)
            throw new InvalidDataException("Fief research-cache snapshot civilization count differs from the match.");
        var cache = new (Fix64 Insight, Fix64 Commons, Fix64 KnowHow, bool Dirty)[_civs.Length];
        for (int c = 0; c < cache.Length; c++)
            cache[c] = (Fix64.FromRaw(r.ReadInt64()), Fix64.FromRaw(r.ReadInt64()), Fix64.FromRaw(r.ReadInt64()), r.ReadBoolean());
        return cache;
    }
}
