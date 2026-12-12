using CivSim.Sim.Numerics;

namespace CivSim.Sim.Ai;

/// <summary>
/// The research planner's weights (docs/MVP/14 §4, §14: AI parameters are data, tuned in the harness). Every value here was
/// set against the Spark bench (SparkBenchTests): AI civilizations against Council neighbours on mirrored seeds.
/// </summary>
public static class SparkTuning
{
    /// <summary>Projects the beam search orders explicitly (14 §4.2: "the next ~6 projects").</summary>
    public const int SearchDepth = 6;
    /// <summary>
    /// Slots forced onto the next keystone's critical path while its closure has available projects, ahead of the search.
    /// Zero: the search with keystone tempo already routes the keystone (the ready keystone itself is always forced into
    /// Primary), and forcing the closure costs Firsts. Harness duel against the Council (16 seeds, 32 matches, with tempo 25):
    /// 2 slots 75%, 1 slot 88%, 0 slots 97% wins on Legacy.
    /// </summary>
    public const int ClosureSlots = 0;
    /// <summary>One KEY-4 closure slot for Chieftain during E3, starting at KEY-3, to avoid late breadth catch-up stalls.</summary>
    public const int ChieftainBronzeClosureSlots = 1;
    /// <summary>Late Chieftain catch-up slots after a rival announces KEY-4; preserves one unfinished closure project in Primary.</summary>
    public const int LateCatchupClosureSlots = 1;
    /// <summary>Children tried per beam node: half the beam width plus this, capped at 6 except Legend's first search expansion.</summary>
    public const int ExtraCandidates = 3;
    public const int MaxCandidates = 6;
    /// <summary>Legend trades some beam width for one extra candidate at every deeper expansion.</summary>
    public const int LegendMaxCandidates = 7;
    /// <summary>Legend's first search expansion may spend four extra rollouts per decision within its fixed relative budget.</summary>
    public const int LegendFirstExpansionCandidates = 12;
    /// <summary>Slots plus the research queue: the plan written each decision, so slots never idle between decisions.</summary>
    public const int PlanLength = 11;
    /// <summary>The shortest horizon, in seasons (14 §4.1: "at least 2 years of sim time").</summary>
    public const int MinHorizonSeasons = 8;
    /// <summary>The Firsts race margin: a First is sure only a season ahead of the best rival (14 §4.4).</summary>
    public const int FirstMarginSeasons = 1;
    /// <summary>Bounds on the fastest rival's estimated pace relative to ours (from public keystone times).</summary>
    public static readonly Fix64 RivalPaceMin = Fix64.FromRatio(7, 10);
    public static readonly Fix64 RivalPaceMax = Fix64.FromInt(2);
    /// <summary>
    /// How well a rival's pace is known: the Firsts race is uncertain by this share of the time until the rival's ETA, so
    /// a project the rival reaches in ten minutes is contested over a six-minute window (±3), not a knife edge. 0.2 and 0.3
    /// bench alike; 0.3 is kept for the weaker seats, where the leader's pace is least certain.
    /// </summary>
    public static readonly Fix64 RivalEtaUncertainty = Fix64.FromRatio(3, 10);
    /// <summary>
    /// Keystone tempo in Legacy points per season earlier (14 §4.3): the era it opens brings cheaper backfills (EraLag 0.7),
    /// the next era's Firsts and the Era Boon sooner, more than the horizon's flat time weight credits. Duel (16 seeds, no
    /// closure slots): 10 → 94%, 25 → 97%, 100 → 84%.
    /// </summary>
    public static readonly Fix64 KeystoneTempo = Fix64.FromInt(25);
    /// <summary>A new plan replaces the one in force only if its forecast utility is higher by this share (or this floor).</summary>
    public static readonly Fix64 CommitmentShare = Fix64.FromRatio(2, 100);
    public static readonly Fix64 CommitmentFloor = Fix64.FromInt(3);
    /// <summary>A change this large in the Strategist's DefenseUrgency or AttackReadiness is a hard event that lifts the commitment.</summary>
    public static readonly Fix64 IntentShock = Fix64.FromRatio(1, 4);

    /// <summary>
    /// Archetype style (14 §9.1): a completion's Legacy is weighted by 1 + StyleWeight × (Leaning − 1/3) for its theme, so a
    /// Builder leans to Craft and a Wanderer to Reach without giving up competence. Balanced civilizations are unaffected.
    /// </summary>
    public static readonly Fix64 StyleWeight = Fix64.FromRatio(6, 10);
    /// <summary>Signature lineages inside the leaning (Warlord: WAR and DEF; Sage: LRN and BEL), a flat bonus per completion.</summary>
    public static readonly Fix64 SignatureBonus = Fix64.FromInt(3);
    /// <summary>Research-path value for MET-04/05 when the corresponding ore route is visible and reachable (22 §13.2).</summary>
    public static readonly Fix64 BronzeRouteBonus = Fix64.FromInt(3);
    /// <summary>A deterministic preference for the higher-durability tin route when both metal routes are feedable.</summary>
    public static readonly Fix64 TinRouteTieBreak = Fix64.FromRatio(1, 4);
    /// <summary>
    /// The Strategist's readings turned into research value (14 §6.4: "DEF and WAR projects jump in priority"): Legacy-points
    /// equivalent added to a DEF/WAR project at full DefenseUrgency, to a WAR project at full AttackReadiness, and to a TER,
    /// WAY or SOC project at full FrontierValue.
    /// </summary>
    public static readonly Fix64 DefenseBonus = Fix64.FromInt(40);
    public static readonly Fix64 AttackBonus = Fix64.FromInt(30);
    public static readonly Fix64 FrontierBonus = Fix64.FromInt(8);
    /// <summary>Legacy-equivalent value of GOV-02's posture lever while an open frontier can still be expanded.</summary>
    public static readonly Fix64 PostureUnlockBonus = Fix64.FromInt(36);
    /// <summary>Warlord step toward GOV-02 when open land remains; the A2 Grower cohort spent 344/512 seasons frontier-open but locked.</summary>
    public static readonly Fix64 WarlordPostureUnlockBonus = Fix64.FromInt(46);
    /// <summary>Legend step toward GOV-02, keeping its frontier valuation ahead of Warlord.</summary>
    public static readonly Fix64 LegendPostureUnlockBonus = Fix64.FromInt(80);
    /// <summary>Modest value for food and lean-season capabilities while settlements are food insecure.</summary>
    public static readonly Fix64 FoodNeedBonus = Fix64.FromInt(10);
    /// <summary>Modern urgency for the FOD-13 supermarket prerequisite path while settlements remain food insecure.</summary>
    public static readonly Fix64 ModernFoodPathBonus = Fix64.FromInt(12);
    /// <summary>Modern urgency for refrigeration's prerequisite path, matched to the full supermarket route.</summary>
    public static readonly Fix64 ModernColdStoragePathBonus = Fix64.FromInt(12);
    /// <summary>Modern urgency for the tractor, fertilizer and Green Revolution yield path while settlements remain food insecure.</summary>
    public static readonly Fix64 ModernFoodProductionPathBonus = Fix64.FromInt(24);
    /// <summary>Strong Modern urgency for the LRN-12/MEC-13/INQ-18 path that unlocks the lab and computing-center route.</summary>
    public static readonly Fix64 ModernElectronicsPathBonus = Fix64.FromInt(24);
    /// <summary>Additional Modern urgency for LRN-12's lab path, whose staffed researchers compound later Insight.</summary>
    public static readonly Fix64 ModernLabPathBonus = Fix64.FromInt(12);
    /// <summary>Target-only trial urgency for LRN-12 after the pre-KEY-9 electronics gate missed on research timing.</summary>
    public static readonly Fix64 ModernLrn12FinishBonus = Fix64.FromInt(12);
    /// <summary>Provisional score for meeting one of the Modern research-paced production milestones in the forecast.</summary>
    public static readonly Fix64 ModernMilestoneValue = Fix64.FromInt(12);
    /// <summary>Estimated seasons from MIN-13 completion to the oil-to-capital-fuel route becoming usable.</summary>
    public const int ModernOilMilestoneLeadSeasons = 12;
    /// <summary>Estimated seasons from LRN-12 to a staffed center and four transistors.</summary>
    public const int ModernElectronicsMilestoneLeadSeasons = 20;
    /// <summary>Seasons over which the forecast milestone score fades to zero near its latest feasible target ETA.</summary>
    public const int ModernMilestoneFadeSeasons = 12;
    /// <summary>Strong Modern urgency for the grid, oil and motor routes that sustain capacity and transport fuel.</summary>
    public static readonly Fix64 ModernEnergyPathBonus = Fix64.FromInt(48);
    /// <summary>Additional Modern urgency for MET-16's finite bauxite survey and aluminium feedstock.</summary>
    public static readonly Fix64 ModernBauxitePathBonus = Fix64.FromInt(24);
    public static readonly Fix64 LeanNeedBonus = Fix64.FromInt(12);
    /// <summary>Modest value for cohesion effects while a settlement is strained.</summary>
    public static readonly Fix64 CohesionNeedBonus = Fix64.FromInt(8);
    /// <summary>Urgent projects receive this additional value only while the corresponding need is acute.</summary>
    public static readonly Fix64 NeedUrgencyBonus = Fix64.FromInt(8);
    /// <summary>The Strategist's readings are worth their full bonus only if answered at once, nothing after this many seasons.</summary>
    public const int UrgencySeasons = 8;
    /// <summary>Option value (14 §4.1) per project that transitively needs this one (hub emphasis, 03 §4.3), in Legacy points.</summary>
    public static readonly Fix64 HubBonus = Fix64.FromRatio(1, 10);
    /// <summary>Option value of a project on the next keystone's closure: forced, so done early is never wasted (07 F8).</summary>
    public static readonly Fix64 ClosureBonus = Fix64.FromInt(2);
    /// <summary>Small Modern-only preference for E8 projects in KEY-10's closure, leaving KEY-9 closure value dominant.</summary>
    public static readonly Fix64 ApexPreparationBonus = Fix64.One;
    /// <summary>Extra preference for unfinished E8 KEY-10 prerequisites after KEY-9 when the Strategist selects ApexRace.</summary>
    public static readonly Fix64 ApexRacePreparationBonus = Fix64.One;
    /// <summary>How the Council prior enters the search ordering, relative to the forecast heuristic (both normalized to 1).</summary>
    public static readonly Fix64 PriorWeight = Fix64.One;
}
