using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Sim.Ai.Forecast;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Sim.Ai;

/// <summary>
/// The AI Spark (docs/MVP/14 §4): plans research with the forecast model. Each decision it projects the civilization
/// (<see cref="ResearchForecast"/>), models the Firsts race against a Council-like rival frontier built from public
/// knowledge (the Chronicle of Firsts and announced eras), and beam-searches the order of the next projects, starting from
/// the Council's prior. The best sequence becomes the slots (most valuable first, so Primary gets the time-critical
/// project) and the queue, written with the same commands a player has, so slots never idle and the Council only fills a
/// slot the plan leaves empty. Budgets are counted in rollouts, never in time (14 §12).
/// </summary>
public sealed class ResearchSpark : IResearchSpark, IResearchStepListener
{
    private const ulong StreamPart = 0x535041524BUL; // "SPARK": the Settler's and Chieftain's prior picks
    internal const int B29ReportHorizonSeasons = 360;
    private static readonly string[] FrontierDecisionPrerequisiteIds = { "MET-02", "SOC-07", "TRD-03", "NUM-03" };
    private static readonly Fix64 Third = Fix64.FromRatio(1, 3);

    private readonly AiSpec _spec;
    private readonly DifficultyProfile _profile;
    private readonly KnowHowTracker _tracker = new();
    private int _lastDecision = -1;
    internal Fix64? RivalPaceOverrideForDiagnostics { get; set; }
    internal bool B29ReportForecastEnabledForDiagnostics { get; set; }
    internal bool B29ReportForecastCapturedForDiagnostics => _b29ReportForecastCaptured;
    internal bool FrontierDecisionTraceEnabledForDiagnostics { get; set; }
    internal Action<string>? FrontierDecisionTraceSinkForDiagnostics { get; set; }
    internal Fix64? DefenseResearchBonusOverrideForDiagnostics { get; set; }
    internal Fix64? PostureUnlockBonusOverrideForDiagnostics { get; set; }
    internal Fix64? KeystoneTempoOverrideForDiagnostics { get; set; }
    internal bool E2ClosureSlotOverrideForDiagnostics { get; set; }
    internal bool DefenseUrgencyShadowDiagnosticForDiagnostics { get; set; }
    internal int DefenseUrgencyShadowHighDecisionsForDiagnostics { get; private set; }
    internal int DefenseUrgencyShadowSlotsChangedForDiagnostics { get; private set; }
    internal int DefenseUrgencyShadowDisplacedDefenseForDiagnostics { get; private set; }
    internal int[] DefenseUrgencyShadowHighDecisionsByEraForDiagnostics { get; } = new int[ResearchCatalog.EraCount];
    internal int FirstsEtaPessimismSeasonsForDiagnostics { get; set; }
    private Fix64? _defenseUrgencyForValuationOverrideForDiagnostics;
    private bool _suppressWriteForShadowDiagnostics;
    private ResearchSpark? _defenseUrgencyShadowSpark;
    private bool _b29ReportForecastCaptured;
    private readonly int[] _lastSlots = { -1, -1, -1 };
    /// <summary>Season each civilization was first seen in each era (civ × era), -1 if not yet: the public keystone record.</summary>
    private int[] _eraSeason = Array.Empty<int>();
    /// <summary>The Strategist's threat and war readings at the last decision: a sharp change lifts the commitment (14 §3.3).</summary>
    private Fix64 _lastDefense, _lastAttack;

    // Derived per catalog and rebuilt each decision; never part of the saved state.
    private ForecastCatalog? _fc;
    private ForecastStart _start = null!, _front = null!;
    private ResearchForecast _forecast = null!, _frontier = null!, _b29ReportForecast = null!;
    private ForecastValuation _value = null!;
    private Fix64[] _prior = Array.Empty<Fix64>();
    private Fix64[] _rank = Array.Empty<Fix64>();
    // Generic strategic capabilities inferred once from typed project effects.
    private Fix64[] _foodCapability = Array.Empty<Fix64>(), _leanCapability = Array.Empty<Fix64>();
    private Fix64[] _cohesionCapability = Array.Empty<Fix64>(), _combatCapability = Array.Empty<Fix64>();
    private Fix64[] _defenseCapability = Array.Empty<Fix64>(), _reachCapability = Array.Empty<Fix64>();
    private bool[] _militaryPath = Array.Empty<bool>(), _modernFoodPath = Array.Empty<bool>(),
        _modernColdStoragePath = Array.Empty<bool>(), _modernFoodProductionPath = Array.Empty<bool>(),
        _modernElectronicsPath = Array.Empty<bool>(), _modernLabPath = Array.Empty<bool>(),
        _modernEnergyPath = Array.Empty<bool>(), _modernBauxitePath = Array.Empty<bool>();
    private bool[] _modernApexPreparation = Array.Empty<bool>();
    private ProjectState[] _state = Array.Empty<ProjectState>();
    private string[] _lineageCode = Array.Empty<string>();
    private readonly List<int> _candidates = new();
    private readonly List<int> _plan = new();
    private readonly List<int> _current = new();
    private int[] _depth = Array.Empty<int>();
    private readonly List<int> _critical = new();
    private bool _lateClosureCatchup;
    private int _met03 = -1, _met04 = -1, _met05 = -1, _min04 = -1, _trn05 = -1, _sea05 = -1, _gov02 = -1,
        _fod12 = -1, _fod13 = -1, _agr15 = -1, _lrn12 = -1, _mec13 = -1, _inq18 = -1,
        _min13 = -1, _nrg09 = -1, _nrg10 = -1, _trn13 = -1, _met16 = -1;
    private int[] _frontierDecisionPrerequisites = Array.Empty<int>();
    private Fix64[] _frontierDecisionPreviousProgress = Array.Empty<Fix64>();
    private bool _frontierDecisionProgressCaptured;

    public ResearchSpark(AiSpec spec, DifficultyProfile profile)
    {
        _spec = spec;
        _profile = profile;
    }

    /// <summary>Forecast rollouts run so far (the planner's cost, counted in iterations).</summary>
    public long Rollouts => _fc is null ? 0 : _forecast.Rollouts + _frontier.Rollouts;
    public int Decisions { get; private set; }
    /// <summary>The last plan written (slots, then queue), for tests and the debug overlay.</summary>
    public IReadOnlyList<int> LastPlan => _plan;
    internal bool HorseBlockedForDiagnostics(int project) => (uint)project < (uint)_start.HorseBlocked.Length && _start.HorseBlocked[project];
    /// <summary>The forecast of the last decision's chosen plan.</summary>
    public ForecastResult LastForecast { get; private set; }
    internal ForecastResult? LastB29ReportForecastForDiagnostics { get; private set; }
    public ForecastResult LastBaseline { get; private set; }
    internal int LastDecisionSeasonForDiagnostics => _lastDecision;
    internal string LastForecastKey4BlockersForDiagnostics()
    {
        if (_fc is null) return "forecast not initialized";
        int key4 = _fc.Catalog.IndexOf("KEY-4");
        return _forecast.BlockerStateForDiagnostics(key4);
    }
    internal int RivalEtaStepsForDiagnostics(int project)
        => _fc is not null && (uint)project < (uint)_value.RivalEta.Length ? _value.RivalEta[project] : int.MaxValue;

    public void Decide(AiContext ctx)
    {
        if (!B29ReportForecastEnabledForDiagnostics)
        {
            LastB29ReportForecastForDiagnostics = null;
            _b29ReportForecastCaptured = false;
        }
        else if (!_b29ReportForecastCaptured)
        {
            LastB29ReportForecastForDiagnostics = null;
        }
        Ensure(ctx.Catalog, ctx.Research.Rules.LastResearchEra, ctx.Research.Rules.IsFief,
            ctx.Research.Rules.IsModern);
        ForecastCatalog fc = _fc!;
        AiResearchPort port = ctx.Research;
        var readout = new PortReadout(port);
        _tracker.Observe(readout, ctx.Season);
        KeepLeaning(ctx);

        byte[]? shadowState = DefenseUrgencyShadowDiagnosticForDiagnostics &&
            ctx.Intent.DefenseUrgency >= StrategistTuning.FortifyAt
                ? SaveStateForShadowDiagnostics()
                : null;

        PreparePlan(ctx, port, fc, readout);
        BuildCandidates(port);
        Search(ctx);
        TraceFrontierDecision(ctx);
        if (shadowState is not null) CompareDefenseUrgencyShadow(ctx, shadowState);
        if (!_suppressWriteForShadowDiagnostics) Write(ctx);
        _lastDecision = ctx.Season;
        Decisions++;
    }

    private void PreparePlan(AiContext ctx, AiResearchPort port, ForecastCatalog fc, PortReadout readout)
    {
        _start.CaptureResearch(readout, ctx.Civ, ctx.Spec.Archetype);
        _start.CaptureBronze(ctx.Own.Bronze);
        Array.Clear(_start.HorseBlocked);
        if (ctx.Own.FiefChapter && ctx.Belief.HorseSource != HorseSourceKnowledge.Seen)
        {
            int horse = fc.Catalog.IndexOf("HUS-07");
            if (horse >= 0)
            {
                for (int p = 0; p < fc.Count; p++)
                    if (!_start.Done[p] && IsHorseDependent(fc, p, horse)) _start.HorseBlocked[p] = true;
            }
        }
        _start.Season = ctx.Season;
        _start.People = _start.EstimatePeople(ctx.Own.Population, ctx.Own.Adults, ctx.Own.Settlements.Count);
        _tracker.Gain.CopyTo(_start.KnowHowGen);
        for (int p = 0; p < fc.Count; p++)
            _state[p] = !fc.IsNumeric[p] || _start.HorseBlocked[p] ? ProjectState.Hidden : port.State(p);
        int horizon = Math.Max(SparkTuning.MinHorizonSeasons, _profile.HorizonEras * ForecastTuning.SeasonsPerEra);
        _forecast.Prepare(_start, horizon);

        BuildRivalFrontier(ctx, horizon);
        BuildValuation(ctx);
    }

    private byte[] SaveStateForShadowDiagnostics()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true)) Write(writer);
        return stream.ToArray();
    }

    private void CompareDefenseUrgencyShadow(AiContext ctx, byte[] savedState)
    {
        ResearchSpark shadow = _defenseUrgencyShadowSpark ??= new ResearchSpark(_spec, _profile);
        using (var stream = new MemoryStream(savedState, writable: false))
        using (var reader = new BinaryReader(stream)) shadow.Read(reader);
        shadow.RivalPaceOverrideForDiagnostics = RivalPaceOverrideForDiagnostics;
        shadow.DefenseResearchBonusOverrideForDiagnostics = DefenseResearchBonusOverrideForDiagnostics;
        shadow.PostureUnlockBonusOverrideForDiagnostics = PostureUnlockBonusOverrideForDiagnostics;
        shadow.KeystoneTempoOverrideForDiagnostics = KeystoneTempoOverrideForDiagnostics;
        shadow.E2ClosureSlotOverrideForDiagnostics = E2ClosureSlotOverrideForDiagnostics;
        shadow.FirstsEtaPessimismSeasonsForDiagnostics = FirstsEtaPessimismSeasonsForDiagnostics;
        shadow._defenseUrgencyForValuationOverrideForDiagnostics = Fix64.Zero;
        shadow._suppressWriteForShadowDiagnostics = true;
        shadow.Decide(ctx);

        Span<int> liveSlots = stackalloc int[CivResearch.SlotCount];
        Span<int> shadowSlots = stackalloc int[CivResearch.SlotCount];
        FillPlannedSlots(liveSlots);
        shadow.FillPlannedSlots(shadowSlots);
        DefenseUrgencyShadowHighDecisionsForDiagnostics++;
        int era = Math.Clamp(_start.Era, 0, DefenseUrgencyShadowHighDecisionsByEraForDiagnostics.Length - 1);
        DefenseUrgencyShadowHighDecisionsByEraForDiagnostics[era]++;
        for (int slot = 0; slot < CivResearch.SlotCount; slot++)
        {
            int live = liveSlots[slot], withoutDefense = shadowSlots[slot];
            if (live != withoutDefense) DefenseUrgencyShadowSlotsChangedForDiagnostics++;
            if (IsDefenseResearchProject(live) && withoutDefense >= 0 && !IsDefenseResearchProject(withoutDefense))
                DefenseUrgencyShadowDisplacedDefenseForDiagnostics++;
        }
    }

    private void FillPlannedSlots(Span<int> target)
    {
        target.Fill(-1);
        int filled = 0;
        foreach (int p in _plan)
        {
            if (filled == CivResearch.SlotCount) break;
            if (_state[p] is ProjectState.Available or ProjectState.Slotted) target[filled++] = p;
        }
    }

    private bool IsDefenseResearchProject(int project)
        => project >= 0 && project < _lineageCode.Length && _lineageCode[project] is "DEF" or "WAR";

    private void Ensure(ResearchCatalog catalog, int ceilingEra, bool includeFiefDefenseBuilds,
        bool modernOilKey8Prerequisites)
    {
        if (_fc is not null && ReferenceEquals(_fc.Catalog, catalog) && _fc.CeilingEra == ceilingEra &&
            _fc.ModernOilKey8Prerequisites == modernOilKey8Prerequisites) return;
        _fc = new ForecastCatalog(catalog, ceilingEra, modernOilKey8Prerequisites);
        _start = new ForecastStart(_fc);
        _front = new ForecastStart(_fc);
        _forecast = new ResearchForecast(_fc, ForecastTuning.PlannerStepsPerSeason);
        _frontier = new ResearchForecast(_fc, ForecastTuning.PlannerStepsPerSeason);
        _b29ReportForecast = new ResearchForecast(_fc, ForecastTuning.PlannerStepsPerSeason);
        _value = new ForecastValuation(_fc.Count);
        _prior = new Fix64[_fc.Count];
        _rank = new Fix64[_fc.Count];
        _foodCapability = new Fix64[_fc.Count];
        _leanCapability = new Fix64[_fc.Count];
        _cohesionCapability = new Fix64[_fc.Count];
        _combatCapability = new Fix64[_fc.Count];
        _defenseCapability = new Fix64[_fc.Count];
        _reachCapability = new Fix64[_fc.Count];
        _militaryPath = new bool[_fc.Count];
        _modernFoodPath = new bool[_fc.Count];
        _modernColdStoragePath = new bool[_fc.Count];
        _modernFoodProductionPath = new bool[_fc.Count];
        _modernElectronicsPath = new bool[_fc.Count];
        _modernLabPath = new bool[_fc.Count];
        _modernEnergyPath = new bool[_fc.Count];
        _modernBauxitePath = new bool[_fc.Count];
        _modernApexPreparation = new bool[_fc.Count];
        _state = new ProjectState[_fc.Count];
        _depth = new int[_fc.Count];
        _lineageCode = new string[_fc.Count];
        for (int p = 0; p < _fc.Count; p++) _lineageCode[p] = _fc.Lineage[p] >= 0 ? catalog.LineageCodes[_fc.Lineage[p]] : "";
        for (int project = 0; project < _modernApexPreparation.Length; project++)
            _modernApexPreparation[project] = catalog.IsModernApexPreparation(project);
        _met03 = catalog.IndexOf("MET-03"); _met04 = catalog.IndexOf("MET-04"); _met05 = catalog.IndexOf("MET-05");
        _min04 = catalog.IndexOf("MIN-04"); _trn05 = catalog.IndexOf("TRN-05"); _sea05 = catalog.IndexOf("SEA-05");
        _gov02 = catalog.IndexOf("GOV-02"); _fod12 = catalog.IndexOf("FOD-12"); _fod13 = catalog.IndexOf("FOD-13"); _agr15 = catalog.IndexOf("AGR-15");
        _lrn12 = catalog.IndexOf("LRN-12"); _mec13 = catalog.IndexOf("MEC-13"); _inq18 = catalog.IndexOf("INQ-18");
        _min13 = catalog.IndexOf("MIN-13"); _nrg09 = catalog.IndexOf("NRG-09");
        _nrg10 = catalog.IndexOf("NRG-10"); _trn13 = catalog.IndexOf("TRN-13"); _met16 = catalog.IndexOf("MET-16");
        _frontierDecisionPrerequisites = new int[FrontierDecisionPrerequisiteIds.Length];
        for (int i = 0; i < _frontierDecisionPrerequisites.Length; i++)
            _frontierDecisionPrerequisites[i] = catalog.IndexOf(FrontierDecisionPrerequisiteIds[i]);
        _frontierDecisionPreviousProgress = new Fix64[_frontierDecisionPrerequisites.Length];
        _frontierDecisionProgressCaptured = false;
        CacheCapabilities(catalog, includeFiefDefenseBuilds);
    }

    /// <summary>The archetype's Leaning (14 §9.1, the archetypes registry): style, and which Era Boon the civilization takes.</summary>
    private static void KeepLeaning(AiContext ctx)
    {
        (int craft, int kin, int reach) = MatchModel.Leaning(ctx.Catalog.Pack, ctx.Spec.Archetype);
        if (ctx.Research.Leaning(0) != craft) ctx.Research.SetLeaning(0, craft);
        if (ctx.Research.Leaning(1) != kin) ctx.Research.SetLeaning(1, kin);
        if (ctx.Research.Leaning(2) != reach) ctx.Research.SetLeaning(2, reach);
    }

    // ---- the Firsts race ------------------------------------------------------------------

    /// <summary>
    /// When the fastest rival is believed to complete each project (14 §4.4). Firsts are public, so a project nobody has
    /// claimed is undone everywhere. The rival is modeled as a Council civilization (the Council's ranking, a ready keystone
    /// pulled into Primary) starting from our own state, or, when a rival has announced a later era, from everything anyone
    /// has done first; it researches at the pace of the fastest rival, read from the public keystone announcements: how
    /// long it took to reach its era against how long we took (or are forecast to take). A Settler models no one: rivals as
    /// average, our state and our pace.
    /// </summary>
    private void BuildRivalFrontier(AiContext ctx, int horizon)
    {
        ForecastCatalog fc = _fc!;
        ForecastStart s = _start, f = _front;
        bool model = _profile.Opponent != OpponentModel.None;
        RecordEras(ctx);
        int rivalEra = s.Era;
        Fix64 pace = Fix64.One;
        if (model)
        {
            // Most seasons the public era history already gives us both sides of every pace ratio.
            // Only roll our own forecast when a rival has reached an era whose date we have not
            // recorded yet; that rollout supplies the missing own ETA below.
            bool needsOwnEta = false;
            foreach (RivalBelief r in ctx.Belief.Rivals)
            {
                if (r.Civ == ctx.Civ) continue;
                int era = Math.Min(r.Era, ResearchCatalog.EraCount - 1);
                rivalEra = Math.Max(rivalEra, era);
                if (era < 1) continue;
                int theirs = EraSeason(r.Civ, era);
                if (theirs > 0 && EraSeason(ctx.Civ, era) < 0) needsOwnEta = true;
            }
            if (needsOwnEta) _forecast.Run(ReadOnlySpan<int>.Empty, null, promoteKeystone: true);
            foreach (RivalBelief r in ctx.Belief.Rivals)
            {
                if (r.Civ == ctx.Civ) continue;
                int era = Math.Min(r.Era, ResearchCatalog.EraCount - 1);
                if (era < 1) continue;
                int theirs = EraSeason(r.Civ, era);
                int ours = EraSeason(ctx.Civ, era);
                if (ours < 0)
                {
                    int key = fc.Catalog.KeystoneLeaving(era - 1);
                    int projectEta = key >= 0 ? _forecast.DoneAt[key] : -1;
                    ours = projectEta >= 0 ? s.Season + projectEta / _forecast.StepsPerSeason : s.Season + horizon;
                }
                if (theirs <= 0) continue;
                Fix64 ratio = Fix64.FromRatio(Math.Max(1, ours), theirs);
                if (ratio > pace) pace = ratio;
            }
            pace = Fix64.Clamp(pace, SparkTuning.RivalPaceMin, SparkTuning.RivalPaceMax);
        }
        if (RivalPaceOverrideForDiagnostics is { } overridePace)
            pace = Fix64.Clamp(overridePace, SparkTuning.RivalPaceMin, SparkTuning.RivalPaceMax);
        bool union = model && rivalEra > s.Era;
        int frontEra = union ? rivalEra : s.Era;
        f.Civ = -1;
        f.Season = s.Season;
        f.Era = frontEra;
        Array.Clear(f.DoneByEra);
        for (int p = 0; p < fc.Count; p++)
        {
            bool done = s.Done[p] || (union && s.FirstBy[p] >= 0 && fc.IsNumeric[p]);
            f.Done[p] = done;
            f.FirstBy[p] = s.FirstBy[p];
            f.SeenBlocked[p] = s.SeenBlocked[p];
            f.HorseBlocked[p] = s.HorseBlocked[p];
            f.Progress[p] = done ? Fix64.Zero : s.Progress[p];
            f.KnowHowApplied[p] = done ? Fix64.Zero : s.KnowHowApplied[p];
            Fix64 cost = s.Cost[p];
            if (!done && fc.IsNumeric[p] && frontEra > s.Era)
            {
                int extra = Math.Max(0, frontEra - fc.Era[p]) - Math.Max(0, s.Era - fc.Era[p]);
                if (extra > 0) cost = cost * FixMath.PowInt(fc.EraLag, extra);
            }
            f.Cost[p] = cost;
            if (done && fc.IsNumeric[p] && !fc.IsKeystone[p]) f.DoneByEra[fc.Era[p]]++;
        }
        Array.Copy(s.KnowHow, f.KnowHow, f.KnowHow.Length);
        for (int l = 0; l < f.KnowHowGen.Length; l++) f.KnowHowGen[l] = s.KnowHowGen[l] * pace;
        Array.Fill(f.Slots, -1);
        f.Queue.Clear();
        // Rivals are modeled as Balanced Council civilizations.
        f.Leaning[0] = 34; f.Leaning[1] = 33; f.Leaning[2] = 33;
        f.InsightPerYear = s.InsightPerYear * pace;
        f.CommonsPerYear = s.CommonsPerYear * pace;
        f.Scale = s.Scale * pace;
        f.LmCommons = s.LmCommons; f.LmElder = s.LmElder; f.RolesScale = s.RolesScale; f.People = s.People;
        RivalPace = pace;
        _frontier.Prepare(f, horizon);
        _frontier.Run(ReadOnlySpan<int>.Empty, null, null, keepLiveSlots: false, promoteKeystone: true);
        int[] eta = _value.RivalEta;
        for (int p = 0; p < fc.Count; p++) eta[p] = _frontier.DoneAt[p] >= 0 ? _frontier.DoneAt[p] : int.MaxValue;
    }

    /// <summary>The fastest rival's research pace relative to ours, as last estimated (1 when unknown).</summary>
    public Fix64 RivalPace { get; private set; } = Fix64.One;

    /// <summary>Notes the season each civilization was first seen in each era (public: keystones are announced).</summary>
    private void RecordEras(AiContext ctx)
    {
        int civs = ctx.Belief.Rivals.Length;
        if (_eraSeason.Length != civs * ResearchCatalog.EraCount)
        {
            _eraSeason = new int[civs * ResearchCatalog.EraCount];
            Array.Fill(_eraSeason, -1);
        }
        for (int c = 0; c < civs; c++)
        {
            int era = c == ctx.Civ ? ctx.Research.Era : ctx.Belief.Rivals[c].Era;
            for (int e = 1; e <= Math.Min(era, ResearchCatalog.EraCount - 1); e++)
                if (_eraSeason[c * ResearchCatalog.EraCount + e] < 0) _eraSeason[c * ResearchCatalog.EraCount + e] = ctx.Season;
        }
    }

    private int EraSeason(int civ, int era)
    {
        int i = civ * ResearchCatalog.EraCount + era;
        return i < _eraSeason.Length ? _eraSeason[i] : -1;
    }

    // ---- what a project is worth ----------------------------------------------------------

    private void BuildValuation(AiContext ctx)
    {
        ForecastCatalog fc = _fc!;
        _value.Milestones.Clear();
        StrategicIntent intent = ctx.Intent;
        bool[]? closure = fc.RemainingClosure(_start.Era, p => _start.Done[p]);
        Fix64 defenseBonus = DefenseResearchBonusOverrideForDiagnostics ?? SparkTuning.DefenseBonus;
        // A queued fortification makes defense research more valuable. Keep that planning signal separate from the
        // Strategist's actual conflict reading: a peaceful frontier should still value GOV-02's posture unlock.
        Fix64 postureDefenseUrgency = _defenseUrgencyForValuationOverrideForDiagnostics ?? intent.DefenseUrgency;
        Fix64 defenseUrgency = DefenseUrgencyForResearch(postureDefenseUrgency, ctx.Research.Rules.IsFief,
            ctx.Own.Settlements.Any(static settlement => settlement.PhysicalDefenseQueued));
        Fix64 defense = Fix64.Clamp(defenseUrgency, Fix64.Zero, Fix64.One) * defenseBonus;
        Fix64 foodNeedBonus = SparkTuning.FoodNeedBonus;
        Fix64 attack = Fix64.Clamp(intent.AttackReadiness, Fix64.Zero, Fix64.One) * SparkTuning.AttackBonus;
        Fix64 frontier = Fix64.Clamp(intent.FrontierValue, Fix64.Zero, Fix64.One) * SparkTuning.FrontierBonus;
        MarkMilitaryPath(_start.Era);
        GetSettlementNeeds(ctx.Own, out Fix64 foodNeed, out Fix64 leanNeed, out Fix64 cohesionNeed,
            populationWeightedFood: ctx.Research.Rules.IsModern && _start.Era >= 8);
        if (ctx.Research.Rules.IsModern && _start.Era >= 8 && foodNeed > Fix64.Zero)
        {
            MarkModernFoodPath();
            MarkModernColdStoragePath();
            MarkModernFoodProductionPath();
        }
        else
        {
            Array.Clear(_modernFoodPath);
            Array.Clear(_modernColdStoragePath);
            Array.Clear(_modernFoodProductionPath);
        }
        if (ctx.Research.Rules.IsModern && _start.Era >= 8)
        {
            MarkModernElectronicsPath();
            MarkModernLabPath();
        }
        else
        {
            Array.Clear(_modernElectronicsPath);
            Array.Clear(_modernLabPath);
        }
        if (ctx.Research.Rules.IsModern && _start.Era >= 8)
            MarkModernEnergyPath();
        else
            Array.Clear(_modernEnergyPath);
        if (ctx.Research.Rules.IsModern && _start.Era >= 8)
            MarkModernBauxitePath();
        else
            Array.Clear(_modernBauxitePath);
        AddModernMilestoneObjectives(_value, fc, ctx.Research.Rules.IsModern, _start.Era,
            EraSeason(ctx.Civ, 8), ctx.Season, _forecast.StepsPerSeason, _start.Done);
        bool met03Done = IsDone(_met03);
        bool mineReachBoost = IsDone(_trn05);
        bool waterMineReach = IsDone(_sea05);
        Fix64 tinAccessProbability = met03Done ? TinAccessProbability(ctx, mineReachBoost, waterMineReach) : Fix64.Zero;
        bool arsenicAccess = met03Done && IsDone(_min04) && HasKnownMineAccess(ctx, DepositKind.ArsenicalCopper, mineReachBoost, waterMineReach);
        _value.MarginSteps = SparkTuning.FirstMarginSeasons * _forecast.StepsPerSeason;
        _value.FirstsEtaPessimismSteps = Math.Max(0, FirstsEtaPessimismSeasonsForDiagnostics) * _forecast.StepsPerSeason;
        _value.EtaUncertainty = SparkTuning.RivalEtaUncertainty;
        _value.KeystoneTempo = KeystoneTempoOverrideForDiagnostics ?? SparkTuning.KeystoneTempo;
        _value.UrgencySteps = SparkTuning.UrgencySeasons * _forecast.StepsPerSeason;
        foreach (int p in fc.Numeric)
        {
            Theme theme = fc.Theme[p];
            _value.Weight[p] = theme == Theme.Keystone ? Fix64.One
                : Fix64.One + SparkTuning.StyleWeight * (Fix64.FromRatio(_start.Leaning[(int)theme], 100) - Third);
            Fix64 bonus = SparkTuning.HubBonus * fc.HubWeight[p];
            if (closure is not null && closure[p] && !_start.Done[p]) bonus += SparkTuning.ClosureBonus;
            if (ctx.Research.Rules.IsModern && _start.Era >= 8 && _modernApexPreparation[p] && !_start.Done[p])
            {
                bonus += SparkTuning.ApexPreparationBonus;
                if (_start.Era >= 9 && intent.Plan == GrandPlan.ApexRace)
                    bonus += SparkTuning.ApexRacePreparationBonus;
            }
            string code = _lineageCode[p];
            Fix64 foodValue = foodNeed * _foodCapability[p] * foodNeedBonus;
            Fix64 leanValue = leanNeed * _leanCapability[p] * SparkTuning.LeanNeedBonus;
            Fix64 cohesionValue = cohesionNeed * _cohesionCapability[p] * SparkTuning.CohesionNeedBonus;
            bonus += foodValue + leanValue + cohesionValue;
            // Intent values follow structured capabilities, so later catalogs can add relevant projects without teaching
            // the Spark new lineage codes. Reach is a standing aim; military and acute needs are time-sensitive.
            bonus += frontier * _reachCapability[p];
            Fix64 militaryPath = _militaryPath[p] ? (defense + attack) * Fix64.Half : Fix64.Zero;
            _value.Urgent[p] = defense * _defenseCapability[p] + attack * _combatCapability[p] + militaryPath
                + (foodNeed * _foodCapability[p] + leanNeed * _leanCapability[p]
                    + cohesionNeed * _cohesionCapability[p]) * SparkTuning.NeedUrgencyBonus;
            if (_modernFoodPath[p]) _value.Urgent[p] += foodNeed * SparkTuning.ModernFoodPathBonus;
            if (_modernColdStoragePath[p]) _value.Urgent[p] += foodNeed * SparkTuning.ModernColdStoragePathBonus;
            if (_modernFoodProductionPath[p]) _value.Urgent[p] += foodNeed * SparkTuning.ModernFoodProductionPathBonus;
            if (_modernElectronicsPath[p]) _value.Urgent[p] += SparkTuning.ModernElectronicsPathBonus;
            if (_modernLabPath[p]) _value.Urgent[p] += SparkTuning.ModernLabPathBonus;
            if (ctx.Research.Rules.IsModern && _start.Era >= 8 && p == _lrn12 && !_start.Done[p])
                _value.Urgent[p] += SparkTuning.ModernLrn12FinishBonus;
            if (_modernEnergyPath[p]) _value.Urgent[p] += SparkTuning.ModernEnergyPathBonus;
            if (_modernBauxitePath[p]) _value.Urgent[p] += SparkTuning.ModernBauxitePathBonus;
            if (IsSignature(_spec.Archetype, code)) bonus += SparkTuning.SignatureBonus;
            bonus += BronzeForkBonus(p, _met04, _met05, met03Done, IsDone(_min04), tinAccessProbability, arsenicAccess);
            if (p == _gov02 && !_start.Done[p])
            {
                Fix64 postureBonus = PostureUnlockBonusOverrideForDiagnostics
                    ?? (ctx.Own.FiefChapter ? LevelPostureUnlockBonus() : SparkTuning.PostureUnlockBonus);
                // The posture guards compare normalized intent with FortifyAt, not Legacy-equivalent bonuses.
                // Keep the older chapters' established valuation while correcting the Fief planner's units.
                bonus += ctx.Own.FiefChapter
                    ? PostureUnlockBonus(intent.FrontierValue, postureDefenseUrgency, intent.AttackReadiness, postureBonus)
                    : PostureUnlockBonus(frontier, defense, attack, postureBonus);
            }
            _value.Bonus[p] = bonus;
        }
    }

    /// <summary>
    /// Scores timely research toward Modern production gates. This is a soft planner objective only; the research rules,
    /// KEY-9 requirements, and economy gates remain unchanged.
    /// </summary>
    internal static void AddModernMilestoneObjectives(ForecastValuation value, ForecastCatalog fc, bool isModern,
        int era, int key8Season, int currentSeason, int stepsPerSeason, bool[] done)
    {
        if (!isModern || era != 8) return;
        int min13 = fc.Catalog.IndexOf("MIN-13");
        int key9 = fc.Catalog.IndexOf("KEY-9");
        if (min13 >= 0 && key9 >= 0 && fc.IsNumeric[min13] && fc.IsNumeric[key9] && !done[min13])
        {
            if (key8Season < 0) key8Season = currentSeason;
            int remainingOilWindow = key8Season + 24 - currentSeason;
            value.Milestones.Add(new ForecastMilestoneObjective(
                min13, DeadlineProject: -1, DeadlineOffsetSteps: remainingOilWindow * stepsPerSeason,
                DownstreamLeadSteps: SparkTuning.ModernOilMilestoneLeadSeasons * stepsPerSeason,
                FadeSteps: SparkTuning.ModernMilestoneFadeSeasons * stepsPerSeason,
                Value: SparkTuning.ModernMilestoneValue));
        }

        int lrn12 = fc.Catalog.IndexOf("LRN-12");
        if (lrn12 >= 0 && key9 >= 0 && fc.IsNumeric[lrn12] && fc.IsNumeric[key9] && !done[lrn12])
        {
            value.Milestones.Add(new ForecastMilestoneObjective(
                lrn12, DeadlineProject: key9, DeadlineOffsetSteps: 0,
                DownstreamLeadSteps: SparkTuning.ModernElectronicsMilestoneLeadSeasons * stepsPerSeason,
                FadeSteps: SparkTuning.ModernMilestoneFadeSeasons * stepsPerSeason,
                Value: SparkTuning.ModernMilestoneValue));
        }
    }

    /// <summary>Values Chieftainship's posture lever when open land makes Expand useful, but yields to active conflict.</summary>
    internal static Fix64 PostureUnlockBonus(Fix64 frontierValue, Fix64 defenseUrgency, Fix64 attackReadiness,
        Fix64? bonusOverride = null)
    {
        if (frontierValue < StrategistTuning.FrontierOpen ||
            defenseUrgency >= StrategistTuning.FortifyAt || attackReadiness >= StrategistTuning.FortifyAt)
            return Fix64.Zero;
        return Fix64.Clamp(frontierValue, Fix64.Zero, Fix64.One) * (bonusOverride ?? SparkTuning.PostureUnlockBonus);
    }

    internal static Fix64 DefenseUrgencyForResearch(Fix64 intentUrgency, bool isFief, bool physicalDefenseQueued)
        => isFief && physicalDefenseQueued ? Fix64.Max(intentUrgency, Fix64.One) : intentUrgency;

    private Fix64 LevelPostureUnlockBonus() => _spec.Level switch
    {
        Difficulty.Warlord => SparkTuning.WarlordPostureUnlockBonus,
        Difficulty.Legend => SparkTuning.LegendPostureUnlockBonus,
        _ => SparkTuning.PostureUnlockBonus,
    };

    private bool IsDone(int project) => project >= 0 && project < _start.Done.Length && _start.Done[project];

    /// <summary>Values MET-05 by expected tin access and MET-04 only after MIN-04 with a sighted reachable route (22 §13.2).</summary>
    internal static Fix64 BronzeForkBonus(int project, int met04, int met05, bool met03Done, bool min04Done, bool tinAccess, bool arsenicAccess)
        => BronzeForkBonus(project, met04, met05, met03Done, min04Done, tinAccess ? Fix64.One : Fix64.Zero, arsenicAccess);

    internal static Fix64 BronzeForkBonus(int project, int met04, int met05, bool met03Done, bool min04Done, Fix64 tinAccessProbability, bool arsenicAccess)
    {
        if (!met03Done) return Fix64.Zero;
        tinAccessProbability = Fix64.Clamp(tinAccessProbability, Fix64.Zero, Fix64.One);
        if (project == met05 && tinAccessProbability > Fix64.Zero)
            return SparkTuning.BronzeRouteBonus * tinAccessProbability
                + (arsenicAccess ? SparkTuning.TinRouteTieBreak * tinAccessProbability : Fix64.Zero);
        if (project == met04 && min04Done && arsenicAccess) return SparkTuning.BronzeRouteBonus;
        return Fix64.Zero;
    }

    /// <summary>
    /// Expected tin access from exact own access and sight/public evidence (22 §13.2). An open compact offer is not
    /// represented in Belief; a witnessed tin caravan proves a holder exists, but is not treated as an offer to us.
    /// </summary>
    internal static Fix64 TinAccessProbability(AiContext ctx, bool cartReach, bool waterReach)
    {
        if (ctx.Own.TinAccess || HasKnownMineAccess(ctx, DepositKind.Tin, cartReach, waterReach)) return Fix64.One;

        Fix64 probability = Fix64.Zero;
        MapKnowledge map = ctx.Belief.Map;
        int reach = cartReach ? 12 : 8;
        foreach (OwnSettlement settlement in ctx.Own.Settlements)
        {
            int localReach = reach;
            if (waterReach && map.TryTile(settlement.Tile, out WorldTile home) &&
                (home.Flags & (TileFlags.River | TileFlags.CoastAdjacent | TileFlags.Lake)) != 0)
                localReach = 16;
            foreach (BeliefTinFolk folk in ctx.Belief.TinFolkSeen)
                if (ctx.Season - folk.LastSeenSeason <= 12 &&
                    HexGrid.Distance(settlement.Tile, folk.Tile, map.Width) <= localReach)
                    probability = Fix64.Max(probability, Fix64.FromRatio(1, 2));
        }

        // Public sightings of tin kits, camps or caravans identify a holder. A known, contacted holder with open
        // relations is a plausible route within the horizon; no access is inferred from unobserved compact state.
        foreach (RivalBelief rival in ctx.Belief.Rivals)
        {
            if (rival.Civ == ctx.Civ) continue;
            bool holder = rival.TinAccessSeen ||
                (rival.SeenFlags & (SeenFlag.TinMineCamp | SeenFlag.TinBronzeKit)) != 0;
            if (!holder) continue;
            PairView pair = (uint)rival.Civ < (uint)ctx.Own.Others.Length ? ctx.Own.Others[rival.Civ] : null!;
            bool contacted = pair is not null && pair.Contacted || rival.Contacted;
            int relations = pair is not null && pair.Contacted ? pair.Relations : rival.Relations;
            bool embargoed = pair is not null && pair.TinEmbargoed;
            if (contacted && relations >= 0 && !embargoed)
                probability = Fix64.Max(probability, relations >= 30 ? Fix64.FromRatio(2, 5) : Fix64.FromRatio(1, 4));
        }
        return probability;
    }

    private static bool HasKnownMineAccess(AiContext ctx, DepositKind deposit, bool cartReach, bool waterReach)
    {
        MapKnowledge map = ctx.Belief.Map;
        foreach (OwnSettlement settlement in ctx.Own.Settlements)
        {
            int reach = cartReach ? 12 : 8;
            if (waterReach && map.TryTile(settlement.Tile, out WorldTile home) &&
                (home.Flags & (TileFlags.River | TileFlags.CoastAdjacent | TileFlags.Lake)) != 0)
                reach = 16;
            for (int tile = 0; tile < map.TileCount; tile++)
            {
                if (!map.TryTile(tile, out WorldTile seen) || seen.Deposit != deposit) continue;
                (int owner, int seenSeason) = map.OwnerSeen(tile);
                if (owner >= 0 && owner != ctx.Civ) continue;
                if (seenSeason < ctx.Season - 2) continue;
                if (HexGrid.Distance(settlement.Tile, tile, map.Width) <= reach) return true;
            }
        }
        return false;
    }

    /// <summary>Cache capability classes from structured effect fields; effect prose is deliberately not interpreted.</summary>
    private void CacheCapabilities(ResearchCatalog catalog, bool includeFiefDefenseBuilds)
    {
        Array.Clear(_foodCapability);
        Array.Clear(_leanCapability);
        Array.Clear(_cohesionCapability);
        Array.Clear(_combatCapability);
        Array.Clear(_defenseCapability);
        Array.Clear(_reachCapability);
        Array.Clear(_militaryPath);
        foreach (int p in _fc!.Numeric)
        {
            foreach (EffectDef effect in catalog.Projects[p].Effects)
            {
                switch (effect.Kind)
                {
                    case EffectKind.Cap when effect.Cap == CapKind.Food:
                        AddCapability(_foodCapability, p, Fix64.Clamp((effect.Value - Fix64.One) * 2, Fix64.Zero, Fix64.One) * effect.Take);
                        break;
                    case EffectKind.Cap when effect.Cap == CapKind.Lean:
                        AddCapability(_leanCapability, p, Fix64.Clamp((effect.Value - Fix64.One) * 2, Fix64.Zero, Fix64.One) * effect.Take);
                        break;
                    case EffectKind.Hazard:
                    {
                        Fix64 relief = Fix64.Clamp((Fix64.One - effect.Value) * 3, Fix64.Zero, Fix64.One);
                        if (effect.Cause is "starvation") AddCapability(_foodCapability, p, relief);
                        else if (effect.Cause is "exposure") AddCapability(_leanCapability, p, relief);
                        else if (effect.Cause is "predators" or "violence" or "injury")
                            AddCapability(_defenseCapability, p, relief);
                        break;
                    }
                    case EffectKind.Cohesion:
                        AddCapability(_cohesionCapability, p, Fix64.Clamp(effect.Value / 10, Fix64.Zero, Fix64.One));
                        break;
                    case EffectKind.Combat:
                        AddCapability(_combatCapability, p, Fix64.One);
                        break;
                    case EffectKind.Defense:
                        AddCapability(_defenseCapability, p, Fix64.One);
                        break;
                    case EffectKind.Build when includeFiefDefenseBuilds && IsPhysicalDefenseStructure(effect.Id):
                        AddCapability(_defenseCapability, p, Fix64.One);
                        break;
                    case EffectKind.Reach:
                        AddCapability(_reachCapability, p, Fix64.One);
                        break;
                    case EffectKind.Mod:
                        CacheModCapability(p, effect);
                        break;
                    case EffectKind.UnlockAction:
                        CacheActionCapability(p, effect.Action);
                        break;
                }
            }
        }
    }

    /// <summary>Carry urgency to prerequisites of military projects in the current era, so hidden options can be unlocked.</summary>
    private void MarkMilitaryPath(int era)
    {
        ForecastCatalog fc = _fc!;
        Array.Clear(_militaryPath);
        var pending = new Stack<int>();
        foreach (int p in fc.Numeric)
        {
            if (fc.Era[p] > era || _start.Done[p]) continue;
            if (_combatCapability[p] <= Fix64.Zero && _defenseCapability[p] <= Fix64.Zero) continue;
            foreach (int required in fc.Requires[p]) pending.Push(required);
            foreach (int required in fc.RequiresAny[p]) pending.Push(required);
        }
        while (pending.Count > 0)
        {
            int p = pending.Pop();
            if (_militaryPath[p]) continue;
            _militaryPath[p] = true;
            foreach (int required in fc.Requires[p]) pending.Push(required);
            foreach (int required in fc.RequiresAny[p]) pending.Push(required);
        }
    }

    /// <summary>When Modern towns are food-insecure, value the complete prerequisite path to FOD-13's supermarket redistribution.</summary>
    private void MarkModernFoodPath()
    {
        Array.Clear(_modernFoodPath);
        int target = _fod13 >= 0 ? _fod13 : _fod12;
        if (target < 0 || _start.Done[target]) return;
        ForecastCatalog fc = _fc!;
        var pending = new Stack<int>();
        pending.Push(target);
        while (pending.Count > 0)
        {
            int p = pending.Pop();
            if ((uint)p >= (uint)fc.Count || fc.Era[p] > _start.Era || _start.Done[p] || _modernFoodPath[p]) continue;
            _modernFoodPath[p] = true;
            foreach (int required in fc.Requires[p]) pending.Push(required);
            foreach (int required in fc.RequiresAny[p]) pending.Push(required);
        }
    }

    /// <summary>When Modern towns are food-insecure, value refrigeration alongside the full supermarket route.</summary>
    private void MarkModernColdStoragePath()
    {
        Array.Clear(_modernColdStoragePath);
        if (_fod12 < 0 || _start.Done[_fod12]) return;
        ForecastCatalog fc = _fc!;
        var pending = new Stack<int>();
        pending.Push(_fod12);
        while (pending.Count > 0)
        {
            int p = pending.Pop();
            if ((uint)p >= (uint)fc.Count || fc.Era[p] > _start.Era || _start.Done[p] || _modernColdStoragePath[p]) continue;
            _modernColdStoragePath[p] = true;
            foreach (int required in fc.Requires[p]) pending.Push(required);
            foreach (int required in fc.RequiresAny[p]) pending.Push(required);
        }
    }

    /// <summary>When Modern towns are food-insecure, value the tractor, fertilizer and Green Revolution yield path.</summary>
    private void MarkModernFoodProductionPath()
    {
        Array.Clear(_modernFoodProductionPath);
        if (_agr15 < 0 || _start.Done[_agr15]) return;
        ForecastCatalog fc = _fc!;
        var pending = new Stack<int>();
        pending.Push(_agr15);
        while (pending.Count > 0)
        {
            int p = pending.Pop();
            if ((uint)p >= (uint)fc.Count || fc.Era[p] > _start.Era || _start.Done[p] || _modernFoodProductionPath[p]) continue;
            _modernFoodProductionPath[p] = true;
            foreach (int required in fc.Requires[p]) pending.Push(required);
            foreach (int required in fc.RequiresAny[p]) pending.Push(required);
        }
    }

    /// <summary>In Modern, value the full research route to staffed labs and the computing-center electronics chain.</summary>
    private void MarkModernElectronicsPath()
    {
        Array.Clear(_modernElectronicsPath);
        ForecastCatalog fc = _fc!;
        var pending = new Stack<int>();
        if (_lrn12 >= 0 && !_start.Done[_lrn12]) pending.Push(_lrn12);
        if (_mec13 >= 0 && !_start.Done[_mec13]) pending.Push(_mec13);
        if (_inq18 >= 0 && !_start.Done[_inq18]) pending.Push(_inq18);
        while (pending.Count > 0)
        {
            int p = pending.Pop();
            if ((uint)p >= (uint)fc.Count || fc.Era[p] > _start.Era || _start.Done[p] || _modernElectronicsPath[p]) continue;
            _modernElectronicsPath[p] = true;
            foreach (int required in fc.Requires[p]) pending.Push(required);
            foreach (int required in fc.RequiresAny[p]) pending.Push(required);
        }
    }

    /// <summary>Give the laboratory route a smaller extra preference for its staffed Researcher feedback.</summary>
    private void MarkModernLabPath()
    {
        Array.Clear(_modernLabPath);
        if (_lrn12 < 0 || _start.Done[_lrn12]) return;
        ForecastCatalog fc = _fc!;
        var pending = new Stack<int>();
        pending.Push(_lrn12);
        while (pending.Count > 0)
        {
            int p = pending.Pop();
            if ((uint)p >= (uint)fc.Count || fc.Era[p] > _start.Era || _start.Done[p] || _modernLabPath[p]) continue;
            _modernLabPath[p] = true;
            foreach (int required in fc.Requires[p]) pending.Push(required);
            foreach (int required in fc.RequiresAny[p]) pending.Push(required);
        }
    }

    /// <summary>In Modern, value the grid, oil and motor routes that sustain capacity and transport fuel.</summary>
    private void MarkModernEnergyPath()
    {
        Array.Clear(_modernEnergyPath);
        ForecastCatalog fc = _fc!;
        var pending = new Stack<int>();
        if (_nrg09 >= 0 && !_start.Done[_nrg09]) pending.Push(_nrg09);
        if (_min13 >= 0 && !_start.Done[_min13]) pending.Push(_min13);
        if (_nrg10 >= 0 && !_start.Done[_nrg10]) pending.Push(_nrg10);
        if (_trn13 >= 0 && !_start.Done[_trn13]) pending.Push(_trn13);
        while (pending.Count > 0)
        {
            int p = pending.Pop();
            if ((uint)p >= (uint)fc.Count || fc.Era[p] > _start.Era || _start.Done[p] || _modernEnergyPath[p]) continue;
            _modernEnergyPath[p] = true;
            foreach (int required in fc.Requires[p]) pending.Push(required);
            foreach (int required in fc.RequiresAny[p]) pending.Push(required);
        }
    }

    /// <summary>In Modern, prioritize MET-16 and its prerequisite closure to make the guaranteed finite bauxite reachable.</summary>
    private void MarkModernBauxitePath()
    {
        Array.Clear(_modernBauxitePath);
        if (_met16 < 0 || _start.Done[_met16]) return;
        ForecastCatalog fc = _fc!;
        var pending = new Stack<int>();
        pending.Push(_met16);
        while (pending.Count > 0)
        {
            int p = pending.Pop();
            if ((uint)p >= (uint)fc.Count || fc.Era[p] > _start.Era || _start.Done[p] || _modernBauxitePath[p]) continue;
            _modernBauxitePath[p] = true;
            foreach (int required in fc.Requires[p]) pending.Push(required);
            foreach (int required in fc.RequiresAny[p]) pending.Push(required);
        }
    }

    private void CacheModCapability(int project, EffectDef effect)
    {
        string? stat = effect.Stat;
        if (HasAny(stat, "food", "farm", "forage", "hunt", "fish", "harvest", "spoilage"))
            AddCapability(_foodCapability, project, ModSignal(effect));
        if (HasAny(stat, "lean", "winter", "preserv", "storage"))
            AddCapability(_leanCapability, project, ModSignal(effect));
        if (HasAny(stat, "cohesion"))
            AddCapability(_cohesionCapability, project, ModSignal(effect));
        if (HasAny(stat, "combat", "raid", "weapon", "warrior", "fight"))
            AddCapability(_combatCapability, project, ModSignal(effect));
        if (HasAny(stat, "defense", "barrier", "wall", "guard", "raider"))
            AddCapability(_defenseCapability, project, ModSignal(effect));
        if (HasAny(stat, "reach", "scout", "explor", "claim", "travel", "camp_move"))
            AddCapability(_reachCapability, project, ModSignal(effect));
    }

    internal static bool IsPhysicalDefenseStructure(string? structure)
        => structure is "thorn_barrier" or "lookout_post" or "palisade" or "hillfort" or "stone_walls"
            or "gatehouse" or "frontier_wall_segment" or "castle" or "concentric_castle" or "bastion_fort"
            or "coastal_battery" or "trench" or "radar_station";

    private void CacheActionCapability(int project, string? action)
    {
        if (HasAny(action, "farm", "forage", "hunt", "fish", "herd", "preserv"))
            AddCapability(_foodCapability, project, Fix64.Half);
        if (HasAny(action, "preserv", "store")) AddCapability(_leanCapability, project, Fix64.Half);
        if (HasAny(action, "raid", "fight", "warrior")) AddCapability(_combatCapability, project, Fix64.Half);
        if (HasAny(action, "guard", "defend", "fortif")) AddCapability(_defenseCapability, project, Fix64.Half);
        if (HasAny(action, "scout", "explor", "claim", "expand", "settle", "raft", "cross"))
            AddCapability(_reachCapability, project, Fix64.Half);
    }

    private static Fix64 ModSignal(EffectDef effect)
        => Fix64.Half + Fix64.Clamp(Fix64.Abs(effect.Value), Fix64.Zero, Fix64.One) / 2;

    private static bool HasAny(string? value, params string[] terms)
    {
        if (value is null) return false;
        foreach (string term in terms)
            if (value.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static void AddCapability(Fix64[] values, int project, Fix64 amount)
        => values[project] = Fix64.Min(Fix64.One, values[project] + amount);

    private static void GetSettlementNeeds(OwnView own, out Fix64 food, out Fix64 lean, out Fix64 cohesion,
        bool populationWeightedFood = false)
    {
        food = lean = cohesion = Fix64.Zero;
        if (own.Settlements.Count == 0) return;
        Fix64 settlementCount = Fix64.FromInt(own.Settlements.Count);
        if (!populationWeightedFood)
        {
            foreach (OwnSettlement settlement in own.Settlements)
            {
                food += Fix64.Clamp((Fix64.FromRatio(9, 10) - settlement.FoodSecurity) * 3, Fix64.Zero, Fix64.One);
                lean += Fix64.Clamp((Fix64.FromRatio(9, 10) - settlement.LateWinterForecast) * 3, Fix64.Zero, Fix64.One);
                cohesion += Fix64.Clamp((Fix64.FromRatio(9, 10) - settlement.Cohesion) * 2, Fix64.Zero, Fix64.One);
            }
            food /= settlementCount;
            lean /= settlementCount;
            cohesion /= settlementCount;
            return;
        }

        Fix64 totalPopulation = Fix64.Zero;
        foreach (OwnSettlement settlement in own.Settlements)
            totalPopulation += Fix64.FromInt(Math.Max(0, settlement.Population));
        if (totalPopulation <= Fix64.Zero)
        {
            foreach (OwnSettlement settlement in own.Settlements)
            {
                food += Fix64.Clamp((Fix64.FromRatio(9, 10) - settlement.FoodSecurity) * 3, Fix64.Zero, Fix64.One);
                lean += Fix64.Clamp((Fix64.FromRatio(9, 10) - settlement.LateWinterForecast) * 3, Fix64.Zero, Fix64.One);
                cohesion += Fix64.Clamp((Fix64.FromRatio(9, 10) - settlement.Cohesion) * 2, Fix64.Zero, Fix64.One);
            }
            food /= settlementCount;
            lean /= settlementCount;
            cohesion /= settlementCount;
            return;
        }

        foreach (OwnSettlement settlement in own.Settlements)
        {
            Fix64 foodWeight = Fix64.FromInt(Math.Max(0, settlement.Population)) / totalPopulation;
            food += Fix64.Clamp((Fix64.FromRatio(9, 10) - settlement.FoodSecurity) * 3, Fix64.Zero, Fix64.One) * foodWeight;
            lean += Fix64.Clamp((Fix64.FromRatio(9, 10) - settlement.LateWinterForecast) * 3, Fix64.Zero, Fix64.One) * foodWeight;
            cohesion += Fix64.Clamp((Fix64.FromRatio(9, 10) - settlement.Cohesion) * 2, Fix64.Zero, Fix64.One);
        }
        cohesion /= settlementCount;
    }

    /// <summary>The lineages that carry an archetype's signature (docs/MVP/14 §9.1).</summary>
    private static bool IsSignature(EconomyArchetype archetype, string code) => archetype switch
    {
        EconomyArchetype.Warlord => code is "WAR" or "DEF",
        EconomyArchetype.Sage => code is "LRN" or "BEL",
        EconomyArchetype.Builder => code is "STN" or "BLD",
        EconomyArchetype.Grower => code is "SOC" or "FOD",
        EconomyArchetype.Wanderer => code is "WAY" or "SEA",
        _ => false,
    };

    // ---- search ---------------------------------------------------------------------------

    /// <summary>Projects the plan may name now (Glimpsed or better: the queue refuses Hidden ones), ordered by the prior.</summary>
    private void BuildCandidates(AiResearchPort port)
    {
        ForecastCatalog fc = _fc!;
        port.CouncilPrior(_prior);
        Fix64 maxPrior = Fix64.Epsilon, maxHeuristic = Fix64.Epsilon;
        _candidates.Clear();
        foreach (int p in fc.Numeric)
        {
            _rank[p] = Fix64.Zero;
            if (_start.Done[p] || _state[p] < ProjectState.Glimpsed || _state[p] > ProjectState.Slotted) continue;
            _candidates.Add(p);
            Fix64 cost = Fix64.Max(_start.Cost[p], Fix64.One);
            Fix64 first = _start.FirstBy[p] < 0 ? fc.FirstPoints[p] : Fix64.Zero;
            Fix64 h = ((Fix64.FromInt(fc.Mastery[p]) + first) * _value.Weight[p] + _value.Bonus[p] + _value.Urgent[p] + _forecast.InsightGain(p, _start) * 100) / cost;
            _rank[p] = h;
            if (h > maxHeuristic) maxHeuristic = h;
            if (_prior[p] > maxPrior) maxPrior = _prior[p];
        }
        foreach (int p in _candidates) _rank[p] = _rank[p] / maxHeuristic + SparkTuning.PriorWeight * _prior[p] / maxPrior;
        // Stable insertion sort, descending rank; ties keep ascending id.
        for (int a = 1; a < _candidates.Count; a++)
            for (int b = a; b > 0 && _rank[_candidates[b]] > _rank[_candidates[b - 1]]; b--)
                (_candidates[b], _candidates[b - 1]) = (_candidates[b - 1], _candidates[b]);
    }

    private void TraceFrontierDecision(AiContext ctx)
    {
        if (!FrontierDecisionTraceEnabledForDiagnostics || FrontierDecisionTraceSinkForDiagnostics is null) return;
        ForecastCatalog fc = _fc!;
        int key2 = fc.Catalog.IndexOf("KEY-2"), key3 = fc.Catalog.IndexOf("KEY-3");
        if (key2 < 0 || key3 < 0 || !_start.Done[key2] || _start.Done[key3]) return;

        string liveSlots = string.Join(',', Enumerable.Range(0, CivResearch.SlotCount).Select(sl => ProjectId(ctx.Research.Slot(sl))));
        string liveQueue = string.Join(',', ctx.Research.Queue.Select(ProjectId));
        string plan = string.Join(',', _plan.Select(ProjectId));
        string progress = string.Join(" ", Enumerable.Range(0, _frontierDecisionPrerequisites.Length).Select(i =>
        {
            int p = _frontierDecisionPrerequisites[i];
            if (p < 0) return FrontierDecisionPrerequisiteIds[i] + "=missing";
            string progressValue, deltaValue;
            if (_start.Done[p])
            {
                progressValue = "done";
                deltaValue = "completed";
            }
            else if (!_frontierDecisionProgressCaptured)
            {
                progressValue = _start.Progress[p].ToDoubleForDisplay().ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
                deltaValue = "n/a";
            }
            else
            {
                Fix64 delta = _start.Progress[p] - _frontierDecisionPreviousProgress[i];
                progressValue = _start.Progress[p].ToDoubleForDisplay().ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
                deltaValue = delta < Fix64.Zero ? "reset" : delta.ToDoubleForDisplay().ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            }
            return $"{fc.Catalog.Projects[p].Id}:{_state[p]}:progress={progressValue}:delta={deltaValue}:{Selection(p)}";
        }));
        string requirements = string.Join(" | ", Enumerable.Range(0, _frontierDecisionPrerequisites.Length).Select(i =>
        {
            int p = _frontierDecisionPrerequisites[i];
            if (p < 0) return FrontierDecisionPrerequisiteIds[i] + "<-missing";
            int[] missing = fc.Requires[p].Where(r => !_start.Done[r]).ToArray();
            int[] any = fc.RequiresAny[p];
            string direct = missing.Length == 0 ? "none" : string.Join(',', missing.Select(r => $"{fc.Catalog.Projects[r].Id}:{_state[r]}"));
            string oneOf = any.Length == 0 ? "" : ";any=" + (any.Any(r => _start.Done[r]) ? "satisfied" : string.Join(',', any.Select(r => $"{fc.Catalog.Projects[r].Id}:{_state[r]}")));
            return $"{fc.Catalog.Projects[p].Id}<-{direct}{oneOf}";
        }));
        var selected = new List<int>(_plan);
        for (int sl = 0; sl < CivResearch.SlotCount; sl++) if (ctx.Research.Slot(sl) >= 0) selected.Add(ctx.Research.Slot(sl));
        foreach (int p in ctx.Research.Queue) selected.Add(p);
        var candidates = new List<string>();
        int shown = Math.Min(6, _candidates.Count);
        for (int i = 0; i < shown; i++)
        {
            int p = _candidates[i];
            int ownEta = _forecast.DoneAt[p];
            Fix64? first = _forecast.ExpectedFirstPointsForDiagnostics(p, ownEta);
            int eta = _value.RivalEta[p];
            string ownEtaSeasons = ownEta < 0 ? "inf" : FormatEtaSeasons(ownEta);
            string rivalEtaSeasons = eta == int.MaxValue ? "inf" : FormatEtaSeasons(eta);
            string firstValue = first is { } expectedFirst
                ? expectedFirst.ToDoubleForDisplay().ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                : "n/a";
            candidates.Add($"{i + 1}:{fc.Catalog.Projects[p].Id} state={_state[p]} score={_rank[p].ToDoubleForDisplay():F3} " +
                $"first={firstValue}/{fc.FirstPoints[p].ToDoubleForDisplay():F2} ownEta={ownEtaSeasons} rivalEta={rivalEtaSeasons} selected={selected.Contains(p)}");
        }
        FrontierDecisionTraceSinkForDiagnostics.Invoke(
            $"A3_FRONTIER_DECISION season={ctx.Season} era={_start.Era} adults={ctx.Own.Adults} population={ctx.Own.Population} insightPerYear={ctx.Own.InsightPerYear.ToDoubleForDisplay():F2} " +
            $"prereqs=[{progress}] unmet=[{requirements}] liveSlots=[{liveSlots}] queue=[{liveQueue}] plan=[{plan}] top=[{string.Join(" | ", candidates)}]");
        for (int i = 0; i < _frontierDecisionPrerequisites.Length; i++)
            if (_frontierDecisionPrerequisites[i] >= 0) _frontierDecisionPreviousProgress[i] = _start.Progress[_frontierDecisionPrerequisites[i]];
        _frontierDecisionProgressCaptured = true;

        string ProjectId(int p) => p >= 0 && p < fc.Count ? fc.Catalog.Projects[p].Id : "-";
        string FormatEtaSeasons(int steps)
            => Fix64.FromRatio(steps, _forecast.StepsPerSeason).ToDoubleForDisplay().ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        string Selection(int p)
        {
            int slot = -1, queue = -1, proposedPlan = -1;
            for (int i = 0; i < CivResearch.SlotCount; i++) if (ctx.Research.Slot(i) == p) { slot = i; break; }
            for (int i = 0; i < ctx.Research.Queue.Count; i++) if (ctx.Research.Queue[i] == p) { queue = i; break; }
            for (int i = 0; i < _plan.Count; i++) if (_plan[i] == p) { proposedPlan = i; break; }
            return $"selected(slot={slot},queue={queue},plan={proposedPlan})";
        }
    }

    /// <summary>Whether a project can follow a partial plan: available now, or one step away with the missing step in it.</summary>
    private bool CanFollow(int p, int[] seq, int length)
    {
        ForecastCatalog fc = _fc!;
        if (_start.HorseBlocked[p]) return false;
        for (int i = 0; i < length; i++) if (seq[i] == p) return false;
        if (_state[p] is ProjectState.Available or ProjectState.Slotted) return true;
        foreach (int r in fc.Requires[p]) if (!_start.Done[r] && !Contains(seq, length, r)) return false;
        if (fc.RequiresAny[p].Length > 0)
        {
            bool any = false;
            foreach (int r in fc.RequiresAny[p]) if (_start.Done[r] || Contains(seq, length, r)) { any = true; break; }
            if (!any) return false;
        }
        if (fc.IsKeystone[p])
        {
            int era = fc.BreadthEra[p], count = _start.DoneByEra[era];
            for (int i = 0; i < length; i++) if (fc.Era[seq[i]] == era && !fc.IsKeystone[seq[i]]) count++;
            if (count < fc.BreadthMin[p]) return false;
        }
        return !_start.SeenBlocked[p] && !_start.HorseBlocked[p];
    }

    private static bool IsHorseDependent(ForecastCatalog catalog, int project, int horseProject)
    {
        if (project == horseProject) return true;
        var stack = new Stack<int>();
        var visited = new bool[catalog.Count];
        stack.Push(project);
        while (stack.Count != 0)
        {
            int current = stack.Pop();
            if (visited[current]) continue;
            visited[current] = true;
            foreach (int requirement in catalog.Requires[current])
            {
                if (requirement == horseProject) return true;
                stack.Push(requirement);
            }
        }
        return false;
    }

    private static bool Contains(int[] seq, int length, int p)
    {
        for (int i = 0; i < length; i++) if (seq[i] == p) return true;
        return false;
    }

    private readonly struct Node
    {
        public Node(int[] seq, int length, Fix64 utility) { Seq = seq; Length = length; Utility = utility; }
        public int[] Seq { get; }
        public int Length { get; }
        public Fix64 Utility { get; }
    }

    /// <summary>
    /// Beam search over the order of the next <see cref="SparkTuning.SearchDepth"/> projects (14 §4.2), each partial plan
    /// valued by a rollout in which the Council fills whatever the plan leaves open. Width from the difficulty.
    /// </summary>
    private void Search(AiContext ctx)
    {
        ForecastCatalog fc = _fc!;
        int width = Math.Max(1, _profile.BeamWidth);
        LastBaseline = _forecast.Run(ReadOnlySpan<int>.Empty, _value, promoteKeystone: true);
        var best = new Node(Array.Empty<int>(), 0, LastBaseline.Utility);
        // Keystone routing (14 §4.2 step 4, §4.3): the most time-critical projects, the head of the next keystone's critical
        // path with its forced backfills, hold Primary and Secondary; the search orders everything after them.
        CriticalProjects(ctx);
        int firstDepth = 1;
        if (_critical.Count > 0)
        {
            int[] head = _critical.ToArray();
            best = new Node(head, head.Length, _forecast.Run(head, _value, promoteKeystone: true).Utility);
            firstDepth = head.Length + 1;
        }
        var beam = new List<Node> { best };
        var children = new List<Node>();
        for (int depth = firstDepth; depth <= SparkTuning.SearchDepth; depth++)
        {
            int perNode = Math.Min(_profile.Level == Difficulty.Legend ? SparkTuning.LegendMaxCandidates : SparkTuning.MaxCandidates, width / 2 + SparkTuning.ExtraCandidates);
            if (_profile.Level == Difficulty.Legend && depth == firstDepth)
                perNode = Math.Min(SparkTuning.LegendFirstExpansionCandidates, width / 2 + SparkTuning.ExtraCandidates);
            children.Clear();
            foreach (Node node in beam)
            {
                int tried = 0;
                foreach (int c in _candidates)
                {
                    if (tried == perNode) break;
                    if (!CanFollow(c, node.Seq, node.Length)) continue;
                    var seq = new int[depth];
                    Array.Copy(node.Seq, seq, node.Length);
                    seq[depth - 1] = c;
                    ForecastResult r = _forecast.Run(seq, _value, promoteKeystone: true);
                    children.Add(new Node(seq, depth, r.Utility));
                    tried++;
                }
            }
            if (children.Count == 0) break;
            // Stable: equal utilities keep generation order (beam order, then prior order).
            for (int a = 1; a < children.Count; a++)
                for (int b = a; b > 0 && children[b].Utility > children[b - 1].Utility; b--)
                    (children[b], children[b - 1]) = (children[b - 1], children[b]);
            beam.Clear();
            for (int i = 0; i < children.Count && i < width; i++) beam.Add(children[i]);
            if (beam[0].Utility > best.Utility) best = beam[0];
        }

        // Commitment (14 §3.3, against dithering): the plan in force is kept unless the search beats it by a margin. Swapping
        // costs no progress, but a plan reshuffled every season spreads Insight thin and finishes everything later.
        _current.Clear();
        for (int sl = 0; sl < CivResearch.SlotCount; sl++)
        {
            int q = ctx.Research.Slot(sl);
            if (q >= 0 && !_start.Done[q]) _current.Add(q);
        }
        foreach (int q in ctx.Research.Queue)
            if (!_start.Done[q] && !_current.Contains(q) && _state[q] >= ProjectState.Glimpsed) _current.Add(q);
        Fix64 currentUtility = Fix64.MinValue;
        if (_current.Count > 0)
            currentUtility = _forecast.Run(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_current), _value, promoteKeystone: true).Utility;
        Fix64 margin = Fix64.Max(SparkTuning.CommitmentFloor, Fix64.Abs(currentUtility == Fix64.MinValue ? Fix64.Zero : currentUtility) * SparkTuning.CommitmentShare);
        _plan.Clear();
        // A hard event (14 §3.3): the threat or war reading jumped since the last decision, so the plan in force is not kept.
        bool shaken = Fix64.Abs(ctx.Intent.DefenseUrgency - _lastDefense) >= SparkTuning.IntentShock
            || Fix64.Abs(ctx.Intent.AttackReadiness - _lastAttack) >= SparkTuning.IntentShock;
        _lastDefense = ctx.Intent.DefenseUrgency;
        _lastAttack = ctx.Intent.AttackReadiness;
        if (!shaken && currentUtility != Fix64.MinValue && best.Utility < currentUtility + margin)
            foreach (int q in _current) _plan.Add(q);
        else
            for (int i = 0; i < best.Length; i++) _plan.Add(best.Seq[i]);
        for (int i = _critical.Count - 1; i >= 0; i--) { _plan.Remove(_critical[i]); _plan.Insert(0, _critical[i]); }
        ApplyPriorPicks(ctx);
        LastForecast = _forecast.Run(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_plan), _value, promoteKeystone: true);
        // The rest of the plan is what the best rollout researched next: the queue keeps the slots busy until the next decision.
        for (int i = 0; i < _forecast.CompletedCount && _plan.Count < SparkTuning.PlanLength; i++)
        {
            int p = _forecast.CompletionOrder[i];
            if (_plan.Contains(p) || _start.Done[p] || _state[p] < ProjectState.Glimpsed || _state[p] > ProjectState.Slotted) continue;
            _plan.Add(p);
        }
        // Keystone routing (14 §4.3, blunder "keystone stall"): a ready keystone always takes Primary.
        int key = fc.Catalog.KeystoneLeaving(_start.Era);
        if (key >= 0 && _state[key] is ProjectState.Available or ProjectState.Slotted)
        {
            _plan.Remove(key);
            _plan.Insert(0, key);
        }

        // B29 reports a longer ETA when the normal planner horizon misses KEY-4. This separate
        // rollout uses the finalized plan but never feeds the planner, LastForecast, or plan choice.
        int key3 = fc.Catalog.IndexOf("KEY-3");
        if (ShouldRunB29ReportForecastForDiagnostics(LastForecast.Key4 >= 0, key3 >= 0 && _start.Done[key3]))
        {
            _b29ReportForecast.Prepare(_start, B29ReportHorizonSeasons);
            LastB29ReportForecastForDiagnostics = _b29ReportForecast.Run(
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_plan), _value, promoteKeystone: true);
            MarkB29ReportForecastCapturedForDiagnostics();
        }
    }

    internal bool ShouldRunB29ReportForecastForDiagnostics(bool primaryHasKey4, bool key3Done)
        => B29ReportForecastEnabledForDiagnostics && !_b29ReportForecastCaptured && !primaryHasKey4 && key3Done;

    internal void MarkB29ReportForecastCapturedForDiagnostics() => _b29ReportForecastCaptured = true;

    /// <summary>
    /// The available projects with the longest chains still ahead of them inside the next keystone's closure (backfills
    /// included, 07 F8): delaying them delays the keystone one for one. The keystone itself once ready. Up to
    /// <see cref="SparkTuning.ClosureSlots"/>; none when the closure has nothing available (its next steps are already in
    /// the slots' hands, or only breadth is missing, which any project of the era serves).
    /// </summary>
    private void CriticalProjects(AiContext ctx)
    {
        _critical.Clear();
        _lateClosureCatchup = false;
        ForecastCatalog fc = _fc!;
        int key = fc.Catalog.KeystoneLeaving(_start.Era);
        bool[]? closure = fc.RemainingClosure(_start.Era, p => _start.Done[p]);
        if (key < 0 || closure is null || _start.Done[key]) return;
        if (_spec.Level == Difficulty.Chieftain && _start.Era == ResearchSystem.LastResearchEra)
            foreach (RivalBelief rival in ctx.Belief.Rivals)
                if (rival.Civ != ctx.Civ && rival.Era > _start.Era) { _lateClosureCatchup = true; break; }
        if (_state[key] is ProjectState.Available or ProjectState.Slotted) { _critical.Add(key); return; }
        int[] depth = _depth;
        Array.Clear(depth);
        for (int p = 0; p < fc.Count; p++) if (closure[p] && !_start.Done[p]) depth[p] = 1;
        for (int pass = 0; pass < 40; pass++)
        {
            bool changed = false;
            for (int q = 0; q < fc.Count; q++)
            {
                if (depth[q] == 0) continue;
                foreach (int r in fc.Requires[q])
                    if (depth[r] > 0 && depth[r] < depth[q] + 1) { depth[r] = depth[q] + 1; changed = true; }
                foreach (int r in fc.RequiresAny[q])
                    if (closure[r] && depth[r] > 0 && depth[r] < depth[q] + 1) { depth[r] = depth[q] + 1; changed = true; }
            }
            if (!changed) break;
        }
        int closureSlots = _lateClosureCatchup ? SparkTuning.LateCatchupClosureSlots
            : E2ClosureSlotOverrideForDiagnostics && _spec.Level == Difficulty.Warlord && _start.Era == 2
                ? 1
            : _spec.Level == Difficulty.Chieftain && _start.Era == ResearchSystem.LastResearchEra
                ? SparkTuning.ChieftainBronzeClosureSlots
                : SparkTuning.ClosureSlots;
        while (_critical.Count < closureSlots)
        {
            int best = -1;
            for (int p = 0; p < fc.Count; p++)
            {
                if (depth[p] == 0 || p == key || _critical.Contains(p) || _state[p] is not (ProjectState.Available or ProjectState.Slotted)) continue;
                // Longest chain first; among equals the one with the most progress (keeps the work in hand), then the lowest id.
                if (best < 0 || depth[p] > depth[best] || (depth[p] == depth[best] && _start.Progress[p] > _start.Progress[best])) best = p;
            }
            if (best < 0) break;
            _critical.Add(best);
        }
    }

    /// <summary>
    /// The lower levels' deliberate imperfection (14 §9.2): a share of the explicitly ordered picks comes straight from the
    /// Council's prior. Drawn from the civilization's own deterministic stream, never from a clock.
    /// </summary>
    private void ApplyPriorPicks(AiContext ctx)
    {
        int percent = _profile.CouncilPriorPercent;
        if (percent <= 0 || _plan.Count == 0) return;
        // The civilization's own stream for this part and season (rule D3). AiContext.Stream would do, but its civ mixing
        // (civ × 0x9E3779B97F4A7C15 outside an unchecked block) overflows for civilization 2 and up; reported to the integrator.
        Pcg32 stream = Pcg32.ForStream(ctx.MatchSeed, StreamPart, (ulong)ctx.Civ, ctx.Season);
        bool protectBronzeClosure = _spec.Level == Difficulty.Chieftain && _start.Era == ResearchSystem.LastResearchEra;
        for (int i = 0; i < _plan.Count; i++)
        {
            uint roll = stream.NextBelow(100);
            if ((_lateClosureCatchup || protectBronzeClosure) && _critical.Contains(_plan[i])) continue;
            if (roll >= (uint)percent) continue;
            int pick = -1;
            Fix64 bestPrior = Fix64.Zero;
            foreach (int p in _fc!.Numeric)
                if (_prior[p] > bestPrior && !_plan.Contains(p)) { bestPrior = _prior[p]; pick = p; }
            if (pick >= 0) _plan[i] = pick;
        }
    }

    // ---- orders ---------------------------------------------------------------------------

    private void Write(AiContext ctx)
    {
        AiResearchPort port = ctx.Research;
        Span<int> target = stackalloc int[CivResearch.SlotCount];
        target.Fill(-1);
        int filled = 0;
        foreach (int p in _plan)
        {
            if (filled == CivResearch.SlotCount) break;
            if (_state[p] is ProjectState.Available or ProjectState.Slotted) target[filled++] = p;
        }
        for (int s = 0; s < filled; s++)
            if (port.Slot(s) != target[s]) port.SetSlot(s, target[s]);
        port.ClearQueue();
        // The keystone waits at the head of the queue: the moment its last prerequisite lands, the cascade slots it, and the
        // next decision moves it to Primary (the Council pulls it at once; the Spark acts only at season ends).
        int keystone = _fc!.Catalog.KeystoneLeaving(_start.Era);
        if (keystone >= 0 && !_start.Done[keystone] && _state[keystone] == ProjectState.Glimpsed) port.Enqueue(keystone);
        foreach (int p in _plan)
        {
            if (port.Queue.Count >= 8) break;
            bool slotted = false;
            for (int s = 0; s < filled; s++) if (target[s] == p) slotted = true;
            if (!slotted) port.Enqueue(p);
        }
        for (int s = 0; s < CivResearch.SlotCount; s++)
        {
            int p = port.Slot(s);
            if (p == _lastSlots[s]) continue;
            _lastSlots[s] = p;
            if (p >= 0) ctx.Note("Spark", s == 0 ? "Primary" : s == 1 ? "Secondary" : "Tertiary", p, s, LastForecast.Utility - LastBaseline.Utility, Reason(p));
        }
    }

    /// <summary>The top reason a project was chosen (docs/MVP/14 §11).</summary>
    private string Reason(int p)
    {
        ForecastCatalog fc = _fc!;
        if (_lateClosureCatchup && _critical.Contains(p)) return "late KEY-4 catch-up";
        bool[]? closure = fc.RemainingClosure(_start.Era, p => _start.Done[p]);
        if (fc.IsKeystone[p] || (closure is not null && closure[p])) return "keystone path";
        if (_lineageCode[p] is "DEF" or "WAR" && _value.Urgent[p] >= SparkTuning.DefenseBonus / 4)
            return "threat: defense first";
        if (_militaryPath[p] && _value.Urgent[p] >= SparkTuning.DefenseBonus / 4)
            return "threat: defense prerequisite";
        if (_forecast.InsightGain(p, _start).Raw > 0) return "insight gain";
        if (_start.FirstBy[p] < 0)
        {
            int mine = _forecast.DoneAt[p];
            int eta = _value.RivalEta[p];
            if (eta != int.MaxValue)
                eta = Math.Max(0, eta - Math.Min(eta, _value.FirstsEtaPessimismSteps));
            if (mine >= 0 && (eta == int.MaxValue || eta - mine >= _value.MarginSteps)) return "First within reach";
        }
        if (fc.Lineage[p] >= 0 && _start.KnowHow[fc.Lineage[p]] * 4 >= _start.Cost[p]) return "know-how";
        if (_start.Cost[p] < fc.Catalog.Projects[p].Cost) return "diffusion discount";
        return "best forecast";
    }

    // ---- events between decisions ---------------------------------------------------------

    /// <summary>
    /// A keystone that has just become ready takes Primary at once (14 §4.3), as the Council would pull it, instead of
    /// waiting in a lower slot for the season's decision. The project it displaces goes back to the queue.
    /// </summary>
    public void OnResearchStep(AiContext ctx)
    {
        AiResearchPort port = ctx.Research;
        int key = ctx.Catalog.KeystoneLeaving(port.Era);
        if (key < 0 || port.Slot(0) == key) return;
        ProjectState state = port.State(key);
        if (state is not (ProjectState.Available or ProjectState.Slotted)) return;
        int displaced = port.Slot(0);
        bool wasSlotted = state == ProjectState.Slotted;
        port.SetSlot(0, key);
        if (!wasSlotted && displaced >= 0) port.Enqueue(displaced);
        ctx.Note("Spark", "Primary", key, 0, Fix64.Zero, "keystone ready");
        _lastSlots[0] = key;
    }

    // ---- saved state ----------------------------------------------------------------------

    public void Hash(ref StateHasher h)
    {
        h.Add(_lastDecision);
        h.Add(_lastSlots);
        h.Add(_eraSeason);
        h.Add(_lastDefense);
        h.Add(_lastAttack);
        _tracker.Hash(ref h);
    }

    public void Write(BinaryWriter w)
    {
        w.Write(_lastDecision);
        foreach (int s in _lastSlots) w.Write(s);
        w.Write(_lastDefense.Raw);
        w.Write(_lastAttack.Raw);
        w.Write(_eraSeason.Length);
        foreach (int e in _eraSeason) w.Write(e);
        _tracker.Write(w);
    }

    public void Read(BinaryReader r)
    {
        _lastDecision = r.ReadInt32();
        for (int i = 0; i < _lastSlots.Length; i++) _lastSlots[i] = r.ReadInt32();
        _lastDefense = Fix64.FromRaw(r.ReadInt64());
        _lastAttack = Fix64.FromRaw(r.ReadInt64());
        _eraSeason = new int[r.ReadInt32()];
        for (int i = 0; i < _eraSeason.Length; i++) _eraSeason[i] = r.ReadInt32();
        _tracker.Read(r);
    }
}
