using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Sim.Content;
using CivSim.Sim.Numerics;

namespace CivSim.Content;

/// <summary>
/// The rule checks of docs/MVP/16 §6.1 (V2 to V18; V1 is the loader and schema). Each finding is an error or a
/// warning in the <see cref="Report"/>.
/// </summary>
public static class Validator
{
    public const double CrossThemeMinimum = 0.35;

    public static Report Run(ContentSet set)
    {
        var report = new Report();
        return Run(set, report);
    }

    public static Report Run(ContentSet set, Report report)
    {
        CheckEras(set, report);
        CheckReferences(set, report);

        var graph = new Graph(set);
        List<string>? cycle = graph.FindCycle();
        if (cycle is not null)
            report.Error("V3", "catalog", "prerequisite cycle: " + string.Join(" -> ", cycle));

        CheckEraOrder(set, report);
        CheckCrossTheme(set, report);
        CheckEffects(set, report);
        CheckLadders(set, report);
        CheckRegistryCompleteness(set, report);
        CheckCosts(set, report);
        CheckPractice(set, report);
        CheckText(set, report);
        CheckCapTargets(set, report);
        CheckHazardCoverage(set, report);
        CheckHasGatesAndDecrees(set, report);
        CheckE4DraftScope(set, report);
        CheckE5DraftScope(set, report);
        CheckE6DraftScope(set, report);
        CheckE7DraftScope(set, report);
        CheckE8PromotionScope(set, report);

        if (cycle is null && !report.HasErrorsOf("V2"))
        {
            CheckReachability(set, graph, report);
            CheckGates(set, graph, report);
            CheckBreadth(set, graph, report);
            CheckOpenings(set, report);
        }
        return report;
    }

    private static string At(Project p) => $"{p.File}:{p.Line}";

    /// <summary>A warning on a project, unless its author accepted that code (with a reason).</summary>
    private static void Warn(Report report, Project p, string code, string message)
    {
        if (p.Ack.Contains(code)) return;
        report.Warning(code, At(p), message);
    }

    // ---- V15 cap targets -------------------------------------------------------------------------
    // These are the food, lean and housing targets in 09 §5.2 through E8, including effects
    // forced back into later research eras. Earlier-era outcomes may be mediated by yields/builds;
    // any explicit numeric cap effect is still checked, and E8 targets must be explicit before promotion.
    // Group caps are direct ladder values, not multipliers.
    private static readonly (string Project, string Cap, double Mult, double Take)[] CapTargets =
    {
        ("FOR-01", "food", 1.10, 1.0), ("HNT-01", "food", 1.12, 1.0), ("FOD-01", "food", 1.10, 1.0),
        ("HNT-02", "food", 1.04, 1.0), ("FOR-03", "food", 1.08, 1.0), ("HNT-03", "food", 1.04, 1.0),
        ("WAY-02", "food", 1.05, 1.0), ("HNT-07", "food", 1.10, 0.6), ("FOR-04", "food", 1.10, 1.0),
        ("HNT-04", "food", 1.10, 0.7), ("FOD-04", "food", 1.05, 1.0), ("FOR-05", "food", 1.04, 1.0),
        ("FOR-06", "food", 1.06, 1.0), ("AGR-01", "food", 1.30, 1.0), ("AGR-02", "food", 1.22, 1.0),
        ("FOD-05", "food", 1.05, 1.0), ("AGR-03", "food", 1.08, 0.5), ("HNT-09", "food", 1.08, 0.4),
        ("FOR-07", "food", 1.08, 0.4), ("HUS-02", "food", 1.04, 1.0),
        ("FOD-06", "food", 1.05, 1.0), ("HNT-06", "food", 1.03, 1.0),
        ("FOR-03", "lean", 1.25, 1.0), ("FOR-02", "lean", 1.10, 1.0), ("FOD-02", "lean", 1.15, 1.0),
        ("FOD-03", "lean", 1.30, 1.0),
        ("BLD-01", "housing", 1.25, 1.0), ("BLD-02", "housing", 1.20, 1.0),
        ("BLD-03", "housing", 1.50, 1.0), ("BLD-05", "housing", 1.50, 1.0),
        ("SOC-04", "housing", 1.30, 1.0),
        ("BLD-04", "housing", 1.50, 1.0), ("SOC-06", "housing", 1.50, 1.0),
        ("BLD-06", "housing", 1.50, 1.0),
        // E3 (including HUS-02 and FOD-06, whose forced-backfill targets are above).
        ("HUS-03", "food", 1.08, 1.0), ("HUS-04", "food", 1.05, 1.0),
        ("AGR-05", "food", 1.17, 1.0), ("TRN-05", "food", 1.06, 1.0),
        ("HUS-05", "food", 1.08, 0.5), ("AGR-06", "food", 1.17, 1.0),
        ("TRD-05", "food", 1.05, 1.0), ("AGR-07", "food", 1.10, 0.6),
        ("GOV-04", "food", 1.04, 1.0), ("SOC-09", "housing", 1.60, 1.0),
        ("FOD-07", "lean", 1.05, 1.0), ("HUS-05", "lean", 1.05, 1.0), ("WOD-05", "housing", 1.05, 1.0),
        // E4 (HNT-06 is already listed above as a forced-backfill target).
        ("AGR-09", "food", 1.20, 1.0), ("TRN-07", "food", 1.06, 0.7),
        ("AGR-08", "food", 1.10, 0.5), ("MEC-05", "food", 1.04, 0.6),
        ("FOR-08", "food", 1.08, 0.4), ("FOD-09", "food", 1.15, 0.4),
        ("SEA-07", "food", 1.08, 0.5), ("AGR-10", "food", 1.25, 1.0),
        ("BLD-07", "housing", 1.20, 1.0), ("BLD-09", "housing", 1.30, 1.0),
        ("BLD-10", "housing", 1.40, 0.6), ("BLD-11", "housing", 1.20, 0.5),
        // E5.
        ("BEL-10", "food", 1.05, 1.0), ("AGR-11", "food", 1.35, 0.9),
        ("NRG-05", "food", 1.08, 0.6), ("TER-10", "food", 1.05, 0.6),
        ("HUS-10", "food", 1.15, 0.7), ("FIR-10", "housing", 1.15, 0.5),
        // E6.
        ("AGR-12", "food", 1.35, 0.9), ("HUS-11", "food", 1.10, 0.5),
        ("FOR-10", "food", 1.20, 0.6), ("TRN-11", "food", 1.10, 0.7),
        ("HNT-12", "food", 1.08, 0.4), ("BLD-13", "housing", 1.30, 0.5),
        // E7.
        ("TRN-12", "food", 1.50, 1.0), ("AGR-13", "food", 1.40, 0.9),
        ("FOR-11", "food", 1.40, 0.8), ("FOD-11", "food", 1.05, 0.6),
        ("MED-12", "housing", 1.50, 0.8), ("BLD-14", "housing", 1.20, 0.6),
        ("BLD-18", "housing", 1.30, 1.0),
        // E8.
        ("CHM-12", "food", 1.50, 0.9), ("FOD-12", "food", 1.10, 0.8),
        ("AGR-14", "food", 1.15, 0.8), ("AGR-15", "food", 2.00, 0.7),
        ("FOD-13", "food", 1.15, 0.6), ("TRN-13", "housing", 1.10, 1.0),
        ("BLD-15", "housing", 2.00, 0.7), ("TER-13", "housing", 1.30, 0.6),
    };

    private static void CheckCapTargets(ContentSet set, Report report)
    {
        const double tolerance = 0.10;
        var expected = CapTargets.ToDictionary(x => (x.Project, x.Cap));
        var actual = new Dictionary<(string Project, string Cap), (double Mult, double Take, Project Owner)>();
        foreach (Project p in set.Projects.Where(p => p.Era <= 8 &&
                     (p.Status == "numeric" || p.Era == 8 && p.Status == "draft")))
        foreach (Effect e in p.Effects.Where(e => e.Kind == "cap" && e.Str("cap") is "food" or "lean" or "housing"))
        {
            if (e.Num("mult") is not { } mult || e.Str("cap") is not { } cap) continue;
            actual[(p.Id, cap)] = (mult.ToDoubleForDisplay(), e.Num("take")?.ToDoubleForDisplay() ?? 1.0, p);
        }

        foreach (var target in CapTargets)
        {
            double expectedMult = Math.Pow(target.Mult, target.Take);
            if (!actual.TryGetValue((target.Project, target.Cap), out var found))
            {
                if (set.ById.TryGetValue(target.Project, out Project? legacy) && legacy.Era < 8)
                    continue;
                string location = set.ById.TryGetValue(target.Project, out Project? p) ? At(p) : "catalog";
                report.Warning("V15", location,
                    $"{target.Project}: missing numeric {target.Cap} cap multiplier; target is ×{expectedMult:F3} (09 §5.2)");
                continue;
            }
            double actualMult = Math.Pow(found.Mult, found.Take);
            double delta = (actualMult - expectedMult) / expectedMult;
            if (Math.Abs(delta) > tolerance)
                Warn(report, found.Owner, "V15",
                    $"{target.Project}: {target.Cap} cap multiplier is ×{actualMult:F3}, target ×{expectedMult:F3} ({delta:+0%;-0%;0%}; tolerance ±10%, 09 §5.2)");
        }

        foreach (var item in actual)
            if (!expected.ContainsKey(item.Key))
                Warn(report, item.Value.Owner, "V15",
                    $"{item.Key.Project}: unlisted numeric {item.Key.Cap} cap multiplier ×{Math.Pow(item.Value.Mult, item.Value.Take):F3}; add its target to V15 if intentional (09 §5.2)");
    }

    // ---- V16 hazard coverage ---------------------------------------------------------------------
    // 07c §5 defines the E0 cause shares and the age-band target ratios. Project hazard values are
    // already population-average effects and are applied directly (11 §1). The E0 mix is
    // the reference; E1 and E2 add that era's numeric projects cumulatively. This is a catalog-level
    // warning proxy for the live C3 check, not a replacement for measuring deaths in the simulation.
    private static void CheckHazardCoverage(ContentSet set, Report report)
    {
        const double tolerance = 0.10;
        var childShares = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["endemic"] = .45, ["epidemic"] = 0, ["starvation"] = .20, ["exposure"] = .20,
            ["injury"] = .10, ["predators"] = .05, ["violence"] = 0,
        };
        var adultShares = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["endemic"] = .30, ["epidemic"] = 0, ["starvation"] = .15, ["exposure"] = .15,
            ["injury"] = .25, ["predators"] = .05, ["violence"] = .10,
        };
        var targets = new Dictionary<(int Era, string Band), double>
        {
            [(1, "child")] = .917, [(1, "adult")] = .917, [(1, "elder")] = 1.000,
            [(2, "child")] = .972, [(2, "adult")] = 1.000, [(2, "elder")] = 1.075,
        };
        var effects = new Dictionary<int, List<(string Cause, double Mult, string? Scope)>>();
        foreach (Project p in set.Projects.Where(p => p.Status == "numeric" && p.Era <= 2))
        foreach (Effect e in p.Effects.Where(e => e.Kind == "hazard" && e.Str("cause") is not null))
        {
            if (e.Num("mult") is not { } raw || e.Str("cause") is not { } cause) continue;
            int effectiveEra = p.IsKeystone ? p.Enters : p.Era;
            if (effectiveEra > 2) continue;
            if (!effects.TryGetValue(effectiveEra, out List<(string Cause, double Mult, string? Scope)>? eraEffects))
                effects[effectiveEra] = eraEffects = new List<(string Cause, double Mult, string? Scope)>();
            eraEffects.Add((cause, raw.ToDoubleForDisplay(), e.Str("scope")));
        }

        double BandHazard(string band, int throughEra)
        {
            double total = 0;
            IReadOnlyDictionary<string, double> shares = band == "child" ? childShares : adultShares;
            foreach (var cause in shares)
            {
                double factor = 1;
                for (int era = 0; era <= throughEra; era++)
                    if (effects.TryGetValue(era, out var causeEffects))
                        foreach (var effect in causeEffects)
                            if (effect.Cause == cause.Key)
                            {
                                double mult = effect.Mult;
                                if (effect.Scope == "hunters" && cause.Key == "injury")
                                {
                                    // 07c §5 assumes 60% of adult injury occurs while hunting;
                                    // hunter-scoped modifiers affect that share, not all injury.
                                    if (band == "child") continue;
                                    mult = 1 + .60 * (mult - 1);
                                }
                                factor *= mult;
                            }
                total += cause.Value * factor;
            }

            // Age-band hazards apply to all child mortality. Age-0 and maternal effects are weighted
            // using the assumptions in 07c §5: infants contribute 1/6 of child deaths; childbirth 6% of adults.
            if (band == "child")
            {
                double childFactor = 1, infantFactor = 1;
                for (int era = 0; era <= throughEra; era++)
                    if (effects.TryGetValue(era, out var ageBandEffects))
                        foreach (var effect in ageBandEffects)
                        {
                            if (effect.Cause == "child") childFactor *= effect.Mult;
                            if (effect.Cause == "age0") infantFactor *= effect.Mult;
                        }
                total *= childFactor * (5.0 / 6.0 + infantFactor / 6.0);
            }
            else if (band == "adult")
            {
                double maternalFactor = 1;
                for (int era = 0; era <= throughEra; era++)
                    if (effects.TryGetValue(era, out var maternalEffects))
                        foreach (var effect in maternalEffects)
                            if (effect.Cause == "maternal") maternalFactor *= effect.Mult;
                total *= .94 + .06 * maternalFactor;
            }
            else // Elders: 40% senescence is unaffected; remaining 60% follows adult causes.
                total = .40 + .60 * total;
            return total;
        }

        foreach (var target in targets)
        {
            double baseline = BandHazard(target.Key.Band, 0);
            double measured = BandHazard(target.Key.Band, target.Key.Era) / baseline;
            double delta = (measured - target.Value) / target.Value;
            if (Math.Abs(delta) > tolerance)
                report.Warning("V16", "catalog",
                    $"E{target.Key.Era} {target.Key.Band} mortality ratio vs E0 is {measured:F3}; target {target.Value:F3} ({delta:+0%;-0%;0%}, tolerance ±10%; 09 §4.1, 07c §5)");
        }
    }

    // ---- eras and keystone chain ------------------------------------------------------------------
    private static void CheckEras(ContentSet set, Report report)
    {
        Registry eras = set.Reg("eras");
        for (int i = 0; i < 10; i++)
            if (eras.Find(i.ToString()) is null) report.Error("V2", eras.File, $"era {i} is missing (eras must be 0..9)");
        foreach (Project k in set.Keystones)
        {
            if (k.Enters != k.Era + 1) report.Error("V5", At(k), $"{k.Id}: enters era {k.Enters} but leaves era {k.Era}");
            if (k.BreadthEra != k.Era) report.Error("V5", At(k), $"{k.Id}: breadth counts era {k.BreadthEra} but the keystone leaves era {k.Era}");
        }
        int[] expectedEras = Enumerable.Range(0, 10).ToArray();
        int[] actual = set.Keystones.Select(k => k.Era).OrderBy(e => e).ToArray();
        if (!actual.SequenceEqual(expectedEras))
            report.Error("V5", "catalog/keystones.yaml", $"expected one keystone leaving each era 0..9, found eras [{string.Join(",", actual)}]");
    }

    // ---- V2 references -----------------------------------------------------------------------------
    private static void CheckReferences(ContentSet set, Report report)
    {
        foreach (Project p in set.Projects)
        {
            foreach (string r in p.AllRequirements())
                if (!set.ById.ContainsKey(r)) report.Error("V2", At(p), $"{p.Id} requires unknown project {r}");
            if (p.Requires.Contains(p.Id) || p.RequiresAny.Contains(p.Id)) report.Error("V3", At(p), $"{p.Id} requires itself");
            if (p.RequiresAny.Count == 1) Warn(report, p, "V2", $"{p.Id}: a one-of group with a single alternative is just a requirement");
        }

        void Ref(string registry, string field, string location, string? id, bool allowStart = false)
        {
            if (id is null || (allowStart && id == "start")) return;
            if (!set.ById.ContainsKey(id)) report.Error("V2", location, $"{registry}: {field} refers to unknown project {id}");
        }
        foreach (ContentValue g in set.Reg("goods").Records)
            foreach (string id in g.GetStringList("first_from")) Ref("goods", g.GetString("id") + ".first_from", $"{set.Reg("goods").File}:{g.Line}", id, true);
        foreach (ContentValue s in set.Reg("structures").Records) Ref("structures", s.GetString("id") + ".unlocked_by", $"{set.Reg("structures").File}:{s.Line}", s.GetString("unlocked_by"));
        foreach (ContentValue t in set.Reg("tools").Records)
            foreach (string id in t.GetStringList("unlocked_by")) Ref("tools", t.GetString("id") + ".unlocked_by", $"{set.Reg("tools").File}:{t.Line}", id, true);
        foreach (ContentValue r in set.Reg("roles").Records) Ref("roles", r.GetString("id") + ".unlocked_by", $"{set.Reg("roles").File}:{r.Line}", r.GetString("unlocked_by"));
        foreach (ContentValue o in set.Reg("openings").Records)
            foreach (string id in o.GetStringList("steps")) Ref("openings", o.GetString("id") + ".steps", $"{set.Reg("openings").File}:{o.Line}", id);
    }

    // ---- V4 and V5 era order ----------------------------------------------------------------------
    private static void CheckEraOrder(ContentSet set, Report report)
    {
        foreach (Project p in set.Projects)
        {
            foreach (string r in p.AllRequirements())
            {
                if (!set.ById.TryGetValue(r, out Project? req)) continue;
                if (req.Era > p.Era) report.Error("V4", At(p), $"{p.Id} (era {p.Era}) requires {r} from later era {req.Era}");
                if (p.IsKeystone && req.Era != p.Era)
                    report.Error("V5", At(p), $"keystone {p.Id} leaves era {p.Era} but its prerequisite {r} is in era {req.Era}");
            }
        }
    }

    // ---- V6 cross-theme ---------------------------------------------------------------------------
    private static void CheckCrossTheme(ContentSet set, Report report)
    {
        foreach (Lineage lin in set.Lineages)
        {
            var late = set.Regular.Where(p => p.Lineage == lin.Code && p.Era >= 1).ToList();
            if (late.Count == 0) continue;
            int cross = late.Count(p => p.AllRequirements().Any(r => set.ById.TryGetValue(r, out Project? q) && q.Theme != p.Theme));
            double ratio = (double)cross / late.Count;
            if (ratio < CrossThemeMinimum)
                report.Error("V6", lin.File, $"lineage {lin.Code}: only {cross}/{late.Count} ({ratio:P0}) of E1+ projects have a cross-theme prerequisite (minimum {CrossThemeMinimum:P0})");
        }
    }

    // ---- V7 reachability, V8 gates, V9 breadth ----------------------------------------------------
    private static void CheckReachability(ContentSet set, Graph graph, Report report)
    {
        HashSet<string> reach = graph.Reachable();
        foreach (Project p in set.Projects)
            if (!reach.Contains(p.Id)) report.Error("V7", At(p), $"{p.Id} cannot be reached from the starter projects");
    }

    private static void CheckGates(ContentSet set, Graph graph, Report report)
    {
        var guaranteed = new HashSet<string>(StringComparer.Ordinal);
        foreach (ContentValue g in set.Reg("guarantees").Records)
            if (g.GetString("gate") is { } gate) guaranteed.Add(Graph.Normalize(gate));
        foreach (GateImpact impact in graph.GateImpacts())
            if (impact.IsKeystoneCritical && !guaranteed.Contains(impact.Target))
                report.Error("V8", "registries/guarantees.yaml",
                    $"the gate [Seen: {impact.Target}] blocks {impact.BlockedKeystones[0]} if never satisfied, but world generation has no guarantee for it");
    }

    private static void CheckBreadth(ContentSet set, Graph graph, Report report)
    {
        foreach (Project k in set.Keystones)
        {
            int critical = graph.InEraCritical(k);
            int free = k.BreadthMin - critical;
            if (free < 0)
                report.Error("V9", At(k), $"{k.Id}: breadth {k.BreadthMin} is below its own era's critical path ({critical})");
            else if (free < 3)
                Warn(report, k, "V9", $"{k.Id}: only {free} free picks beyond the critical path (breadth {k.BreadthMin}, critical {critical}); target is 3 or more");
        }
    }

    // ---- V10 effects -------------------------------------------------------------------------------
    private static void CheckEffects(ContentSet set, Report report)
    {
        foreach (Project p in set.Projects)
        {
            if (p.Ack.Count > 0 && string.IsNullOrWhiteSpace(p.AckReason)) report.Error("V13", At(p), $"{p.Id} accepts warnings [{string.Join(", ", p.Ack)}] but gives no ack_reason");
            if (p.Effects.Count == 0) report.Error("V10", At(p), $"{p.Id} has no effects");
            foreach (Effect e in p.Effects) EffectSpecs.Validate(e.Map, p.Status, p.Id, p.File, report);
        }
    }

    // ---- V11 method ladders -----------------------------------------------------------------------
    public static Dictionary<string, List<(int Rung, Project Project, Effect Effect)>> Ladders(ContentSet set)
    {
        var map = new Dictionary<string, List<(int, Project, Effect)>>(StringComparer.Ordinal);
        foreach (Project p in set.Projects)
            foreach (Effect e in p.Effects)
            {
                if (e.Kind != "method" || e.Str("action") is not { } action || e.Int("rung") is not { } rung) continue;
                if (!map.TryGetValue(action, out var list)) map[action] = list = new();
                list.Add(((int)rung, p, e));
            }
        foreach (var list in map.Values) list.Sort((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : string.CompareOrdinal(a.Item2.Id, b.Item2.Id));
        return map;
    }

    private static void CheckLadders(ContentSet set, Report report)
    {
        Registry actions = set.Reg("actions");
        foreach (var (action, rungs) in Ladders(set))
        {
            ContentValue? def = actions.Find(action);
            if (def is null) continue; // unknown action: reported as a reference error in CheckRegistryCompleteness
            if (def.GetString("class") != "family")
                report.Error("V11", $"{actions.File}:{def.Line}", $"'{action}' has method rungs but is declared an activity, not a family");

            for (int i = 1; i < rungs.Count; i++)
                if (rungs[i].Rung == rungs[i - 1].Rung && !IsAlternateRoute(set, rungs[i - 1], rungs[i]))
                    report.Error("V11", At(rungs[i].Project), $"ladder '{action}': rung {rungs[i].Rung} is defined by both {rungs[i - 1].Project.Id} and {rungs[i].Project.Id}");
            int first = rungs[0].Rung;
            if (first > 1) report.Error("V11", At(rungs[0].Project), $"ladder '{action}' starts at rung {first}; it must start at 0 or 1");
            var distinct = rungs.Select(r => r.Rung).Distinct().ToList();
            for (int i = 1; i < distinct.Count; i++)
                if (distinct[i] != distinct[i - 1] + 1)
                    report.Error("V11", At(rungs.First(r => r.Rung == distinct[i]).Project), $"ladder '{action}' skips rung {distinct[i - 1] + 1}");

            Fix64? prev = null;
            string? prevMeasure = null;
            foreach (var (rung, project, effect) in rungs)
            {
                string measure = effect.Has("rate") ? "rate" : "mult";
                Fix64 value = (measure == "rate" ? effect.Num("rate") : effect.Num("mult")) ?? Fix64.Zero;
                if (prev is { } pv && prevMeasure == measure && value < pv)
                    Warn(report, project, "V11", $"ladder '{action}': rung {rung} ({project.Id}) is slower than the previous rung ({value} < {pv}); fine only if it trades speed for something else");
                prev = value;
                prevMeasure = measure;
            }
        }
    }

    /// <summary>
    /// The alternate-route rule of V11 (docs/MVP/23 §6.2): two projects may define the same rung when neither
    /// requires the other, some project lists both in one <c>requires_any</c>, and the rungs agree in mult or rate.
    /// </summary>
    private static bool IsAlternateRoute(ContentSet set, (int Rung, Project Project, Effect Effect) a, (int Rung, Project Project, Effect Effect) b)
    {
        if (a.Project.Id == b.Project.Id) return false;
        if (DependsOn(set, a.Project, b.Project.Id) || DependsOn(set, b.Project, a.Project.Id)) return false;
        bool listedTogether = false;
        foreach (Project p in set.Projects)
            if (p.RequiresAny.Contains(a.Project.Id) && p.RequiresAny.Contains(b.Project.Id)) { listedTogether = true; break; }
        if (!listedTogether) return false;
        return a.Effect.Has("rate") == b.Effect.Has("rate") && a.Effect.Num("mult") == b.Effect.Num("mult") && a.Effect.Num("rate") == b.Effect.Num("rate");
    }

    private static bool DependsOn(ContentSet set, Project from, string target)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<Project>();
        stack.Push(from);
        while (stack.Count > 0)
        {
            Project p = stack.Pop();
            foreach (string r in p.AllRequirements())
            {
                if (r == target) return true;
                if (seen.Add(r) && set.ById.TryGetValue(r, out Project? q)) stack.Push(q);
            }
        }
        return false;
    }

    // ---- V12 registry completeness ----------------------------------------------------------------
    private static void CheckRegistryCompleteness(ContentSet set, Report report)
    {
        HashSet<string> goods = set.Reg("goods").Ids(), structures = set.Reg("structures").Ids(), roles = set.Reg("roles").Ids(), actions = set.Reg("actions").Ids(), tools = set.Reg("tools").Ids();
        var usedGoods = new HashSet<string>(StringComparer.Ordinal);
        var usedStructures = new HashSet<string>(StringComparer.Ordinal);
        var usedRoles = new HashSet<string>(StringComparer.Ordinal);
        var usedActions = new HashSet<string>(StringComparer.Ordinal);
        var usedTools = new HashSet<string>(StringComparer.Ordinal);

        foreach (Project p in set.Projects)
            foreach (Effect e in p.Effects)
            {
                string at = $"{p.File}:{e.Line}";
                void Need(HashSet<string> registry, HashSet<string> used, string registryName, string? id)
                {
                    if (id is null) return;
                    used.Add(id);
                    if (!registry.Contains(id)) report.Error("V12", at, $"{p.Id}: {e.Kind} refers to {registryName} '{id}', which is not in the registry");
                }
                switch (e.Kind)
                {
                    case "good": Need(goods, usedGoods, "good", e.Str("id")); break;
                    case "build": case "wonder": Need(structures, usedStructures, "structure", e.Str("structure")); break;
                    case "role": Need(roles, usedRoles, "role", e.Str("id")); break;
                    case "defense": Need(structures, usedStructures, "structure", e.Str("structure")); break;
                    case "tier":
                        foreach (string need in e.Map.GetStringList("needs")) Need(structures, usedStructures, "structure", need);
                        break;
                    case "unlock_action": Need(actions, usedActions, "action", e.Str("action")); break;
                    case "method":
                        Need(actions, usedActions, "action", e.Str("action"));
                        Need(tools, usedTools, "tool", e.Str("tool"));
                        break;
                    case "unlock":
                        if (e.Str("project") is { } pid && !set.ById.ContainsKey(pid)) report.Error("V2", at, $"{p.Id}: unlock refers to unknown project {pid}");
                        break;
                }
            }

        // E4 introduces separate system-job practice rows for activities such as siege_assault.
        // A mapped Know-how activity is a real E4 draft reference even when it is not a project's
        // research-practice action. Keep this limited to activities mapped to an E4 draft lineage.
        foreach (ContentValue a in set.Reg("practice").Records)
        {
            string id = a.GetString("id") ?? "";
            if (!actions.Contains(id)) continue;
            if (set.Projects.Any(p => p.Era == 4 && p.Status == "draft" && a.Get("knowhow")?.Get(p.Lineage) is not null))
                usedActions.Add(id);
        }

        void Unused(string registry, HashSet<string> used, Func<ContentValue, bool> relevant)
        {
            foreach (ContentValue r in set.Reg(registry).Records)
            {
                string id = r.GetString("id") ?? "";
                if (!used.Contains(id) && relevant(r))
                    report.Warning("V12", $"{set.Reg(registry).File}:{r.Line}", $"{registry} entry '{id}' is not used by any numeric project");
            }
        }
        bool NumericOwner(string? projectId) => projectId is not null && set.ById.TryGetValue(projectId, out Project? p) && p.Status != "draft";
        Unused("goods", usedGoods, r => r.GetStringList("first_from").Any(NumericOwner));
        Unused("structures", usedStructures, r => NumericOwner(r.GetString("unlocked_by")));
        Unused("roles", usedRoles, r => NumericOwner(r.GetString("unlocked_by")));
        Unused("actions", usedActions, r => r.GetString("class") == "activity");

        CheckRecipes(set, report, goods, structures);

        // a structure's unlocking project should actually build or wonder it
        foreach (ContentValue s in set.Reg("structures").Records)
        {
            string id = s.GetString("id") ?? "";
            if (set.ById.TryGetValue(s.GetString("unlocked_by") ?? "", out Project? owner) && owner.Status != "draft"
                && !owner.Effects.Any(e => (e.Kind is "build" or "wonder") && e.Str("structure") == id))
                report.Warning("V12", $"{set.Reg("structures").File}:{s.Line}", $"structure '{id}' says {owner.Id} unlocks it, but {owner.Id} has no build effect for it");
        }
    }

    // ---- recipes registry (docs/MVP/23 §5) ---------------------------------------------------------
    private static void CheckRecipes(ContentSet set, Report report, HashSet<string> goods, HashSet<string> structures)
    {
        Registry reg = set.Reg("recipes");
        HashSet<string> practice = set.Reg("practice").Ids();
        foreach (ContentValue r in reg.Records)
        {
            string id = r.GetString("id") ?? "?";
            string at = $"{reg.File}:{r.Line}";
            foreach (string pid in r.GetStringList("unlocked_by"))
                if (!set.ById.ContainsKey(pid)) report.Error("V2", at, $"recipe {id}: unlocked_by refers to unknown project {pid}");
            foreach (string sid in r.GetStringList("structure"))
                if (!structures.Contains(sid)) report.Error("V12", at, $"recipe {id}: structure '{sid}' is not in the registry");
            if (r.Get("practice")?.ToString() is { } pr && !practice.Contains(pr))
                report.Error("V14", at, $"recipe {id}: practice '{pr}' is not in the practice registry");
            foreach (string side in new[] { "inputs", "outputs" })
            {
                if (r.Get(side) is not { Kind: ValueKind.Map } map) continue;
                foreach (KeyValuePair<string, ContentValue> entry in map.Entries)
                    foreach (string good in entry.Key.Split('|'))
                        if (!goods.Contains(good)) report.Error("V12", at, $"recipe {id}: {side} refers to good '{good}', which is not in the registry");
            }
        }
    }

    // ---- V19 [Has] gates, V20 mandate decrees -----------------------------------------------------
    // A [Has: X] gate blocks use per settlement, so X must be something the world can place: a deposit that
    // declares `has_gate: X` (docs/MVP/23 §7.1).
    private static void CheckHasGatesAndDecrees(ContentSet set, Report report)
    {
        var mapped = new HashSet<string>(StringComparer.Ordinal);
        foreach (ContentValue d in set.Reg("deposits").Records)
            if (d.GetString("has_gate") is { } g) mapped.Add(Graph.Normalize(g));
        foreach (Project p in set.Projects)
        {
            foreach (Gate g in p.Gates)
                if (g.Kind == "has" && !mapped.Contains(Graph.Normalize(g.Target)))
                    report.Error("V19", At(p), $"{p.Id}: [Has: {g.Target}] maps to no deposit; give the deposit a has_gate in registries/deposits.yaml");
            foreach (Effect e in p.Effects)
                if (e.Kind == "mandate" && e.Str("decree") is { } decree && Array.IndexOf(EffectSpecs.Decrees, decree) < 0)
                    report.Error("V20", $"{p.File}:{e.Line}", $"{p.Id}: mandate decree '{decree}' is not a known Decree (one of {string.Join(", ", EffectSpecs.Decrees)})");
        }
    }

    // ---- V21 E4 integrity -------------------------------------------------------------------------
    // E4 was typed as draft first and is promoted as one body: every E4 row is numeric, or none is, so a chapter never
    // plays half of the Iron Age. The chapter rules (ChapterRules, WP5) keep a Bronze match from reaching any of them.
    private static void CheckE4DraftScope(ContentSet set, Report report)
    {
        int numeric = set.Projects.Count(p => p.Era == 4 && p.Status != "draft");
        foreach (Project p in set.Projects.Where(p => p.Era == 4))
        {
            if (numeric > 0 && p.Status == "draft")
                report.Error("V21", At(p), $"{p.Id}: E4 rows are promoted together; this one is still draft while {numeric} are numeric");
            if (numeric == 0 && p.Status != "draft")
                report.Error("V21", At(p), $"{p.Id}: E4 rows are promoted together; this status is not draft");
            if (set.CostOf(p) is null)
                report.Error("V21", At(p), $"{p.Id}: E4 draft has no computed cost");
            if (p.Effects.Count == 0)
                report.Error("V21", At(p), $"{p.Id}: E4 draft needs at least one typed effect");
            foreach (Effect e in p.Effects)
                if (e.Kind == EffectSpecs.Prose)
                    report.Error("V21", $"{p.File}:{e.Line}", $"{p.Id}: E4 draft effects must be typed; prose effects are not allowed");
            if (string.IsNullOrWhiteSpace(p.Flavor))
                report.Error("V21", At(p), $"{p.Id}: E4 draft needs flavor text");
            if (string.IsNullOrWhiteSpace(p.Moment))
                report.Error("V21", At(p), $"{p.Id}: E4 draft needs Moment text");
        }
    }

    // ---- V22 E5 integrity -------------------------------------------------------------------------
    // E5 follows the E4 pattern (docs/MVP/27): typed as draft first, then promoted as one body, so a chapter never plays half of the
    // Faith & Fief age. Moments are optional in the game (E5 uses the generic kit) but the rows carry one, so they are required here too.
    private static void CheckE5DraftScope(ContentSet set, Report report)
    {
        int numeric = set.Projects.Count(p => p.Era == 5 && p.Status != "draft");
        foreach (Project p in set.Projects.Where(p => p.Era == 5))
        {
            if (numeric > 0 && p.Status == "draft")
                report.Error("V22", At(p), $"{p.Id}: E5 rows are promoted together; this one is still draft while {numeric} are numeric");
            if (numeric == 0 && p.Status != "draft")
                report.Error("V22", At(p), $"{p.Id}: E5 rows are promoted together; this status is not draft");
            if (set.CostOf(p) is null)
                report.Error("V22", At(p), $"{p.Id}: E5 draft has no computed cost");
            if (p.Effects.Count == 0)
                report.Error("V22", At(p), $"{p.Id}: E5 draft needs at least one typed effect");
            foreach (Effect e in p.Effects)
                if (e.Kind == EffectSpecs.Prose)
                    report.Error("V22", $"{p.File}:{e.Line}", $"{p.Id}: E5 draft effects must be typed; prose effects are not allowed");
            if (string.IsNullOrWhiteSpace(p.Flavor))
                report.Error("V22", At(p), $"{p.Id}: E5 draft needs flavor text");
            if (string.IsNullOrWhiteSpace(p.Moment))
                report.Error("V22", At(p), $"{p.Id}: E5 draft needs Moment text");
        }
    }

    // ---- V23 E6 integrity -------------------------------------------------------------------------
    // E6 follows the E4 and E5 pattern (docs/MVP/38): typed as draft first, then promoted as one body, so a chapter never plays half of the
    // Discovery age. Moments are optional in the game (E6 uses the generic kit) but the rows carry one, so they are required here too.
    private static void CheckE6DraftScope(ContentSet set, Report report)
    {
        int numeric = set.Projects.Count(p => p.Era == 6 && p.Status != "draft");
        foreach (Project p in set.Projects.Where(p => p.Era == 6))
        {
            if (numeric > 0 && p.Status == "draft")
                report.Error("V23", At(p), $"{p.Id}: E6 rows are promoted together; this one is still draft while {numeric} are numeric");
            if (numeric == 0 && p.Status != "draft")
                report.Error("V23", At(p), $"{p.Id}: E6 rows are promoted together; this status is not draft");
            if (set.CostOf(p) is null)
                report.Error("V23", At(p), $"{p.Id}: E6 draft has no computed cost");
            if (p.Effects.Count == 0)
                report.Error("V23", At(p), $"{p.Id}: E6 draft needs at least one typed effect");
            foreach (Effect e in p.Effects)
                if (e.Kind == EffectSpecs.Prose)
                    report.Error("V23", $"{p.File}:{e.Line}", $"{p.Id}: E6 draft effects must be typed; prose effects are not allowed");
            if (string.IsNullOrWhiteSpace(p.Flavor))
                report.Error("V23", At(p), $"{p.Id}: E6 draft needs flavor text");
            if (string.IsNullOrWhiteSpace(p.Moment))
                report.Error("V23", At(p), $"{p.Id}: E6 draft needs Moment text");
        }
    }

    // ---- V24 E7 integrity -------------------------------------------------------------------------
    // E7 follows the E4 and E5 pattern (docs/MVP/41): typed as draft first, then promoted as one body, so a chapter never plays half of the
    // Industry age. Moments are optional in the game (E7 uses the generic kit) but the rows carry one, so they are required here too.
    private static void CheckE7DraftScope(ContentSet set, Report report)
    {
        int numeric = set.Projects.Count(p => p.Era == 7 && p.Status != "draft");
        foreach (Project p in set.Projects.Where(p => p.Era == 7))
        {
            if (numeric > 0 && p.Status == "draft")
                report.Error("V24", At(p), $"{p.Id}: E7 rows are promoted together; this one is still draft while {numeric} are numeric");
            if (numeric == 0 && p.Status != "draft")
                report.Error("V24", At(p), $"{p.Id}: E7 rows are promoted together; this status is not draft");
            if (set.CostOf(p) is null)
                report.Error("V24", At(p), $"{p.Id}: E7 draft has no computed cost");
            if (p.Effects.Count == 0)
                report.Error("V24", At(p), $"{p.Id}: E7 draft needs at least one typed effect");
            foreach (Effect e in p.Effects)
                if (e.Kind == EffectSpecs.Prose)
                    report.Error("V24", $"{p.File}:{e.Line}", $"{p.Id}: E7 draft effects must be typed; prose effects are not allowed");
            if (string.IsNullOrWhiteSpace(p.Flavor))
                report.Error("V24", At(p), $"{p.Id}: E7 draft needs flavor text");
            if (string.IsNullOrWhiteSpace(p.Moment))
                report.Error("V24", At(p), $"{p.Id}: E7 draft needs Moment text");
        }
    }

    // ---- V25 E8 integrity -------------------------------------------------------------------------
    // Modern content is promoted as one body: either all 66 E8 nodes are drafts or all are numeric.
    // GOV-17 is the approved Charter commitment on KEY-9's path; the registry inputs are the first oracle-fit values.
    private static void CheckE8PromotionScope(ContentSet set, Report report)
    {
        Project[] e8 = set.Projects.Where(p => p.Era == 8).ToArray();
        Project[] modern = e8.Where(p => !p.IsKeystone).ToArray();
        if (modern.Length != 65)
            report.Error("V25", "catalog", $"E8 scope is {modern.Length} regular projects; expected 65");
        if (e8.Length != 66)
            report.Error("V25", "catalog", $"E8 scope is {e8.Length} total projects; expected 66 including KEY-9");

        bool allDraft = e8.Length == 66 && e8.All(p => p.Status == "draft");
        bool allNumeric = e8.Length == 66 && e8.All(p => p.Status == "numeric");
        if (!allDraft && !allNumeric)
            report.Error("V25", "catalog", "E8 promotion must be complete: all 66 projects, including KEY-9, must be draft or numeric together");

        foreach (Project p in e8)
        {
            if (p.Effects.Count == 0 || p.Effects.Any(effect => effect.Kind == EffectSpecs.Prose))
                report.Error("V25", At(p), $"{p.Id}: E8 projects must carry typed effects; prose effects are not allowed");
        }

        foreach ((string id, string type) in new[]
        {
            ("GOV-17", "I"), ("DIP-16", "I"), ("WAR-19", "I"), ("NRG-17", "M"), ("WAY-15", "W")
        })
        {
            if (!set.ById.TryGetValue(id, out Project? p) || p.Era != 8 || p.Type != type)
                report.Error("V25", "catalog", $"{id}: approved E8 endgame project must exist in era 8 with type {type}");
        }

        foreach (string id in new[] { "G-CRUDE", "G-FUEL", "G-ALUMINIUM", "G-ALLOY", "G-PLASTIC", "G-SILICON", "G-WARHEAD", "G-FERT", "G-SCRAP" })
            if (set.Reg("goods").Find(id) is null)
                report.Error("V25", set.Reg("goods").File, $"Modern economy requires goods registry entry {id}");
        foreach (string id in new[]
        {
            "enrichment_works", "power_station", "grid_line", "hydroelectric_dam", "reactor", "oil_well", "refinery",
            "highway", "airfield", "studio", "research_laboratory", "launch_site", "radar_station", "aquaculture_farm", "electric_arc_furnace"
        })
            if (set.Reg("structures").Find(id) is null)
                report.Error("V25", set.Reg("structures").File, $"Modern systems require structure registry entry {id}");
        foreach (string id in new[] { "researcher", "operator" })
            if (set.Reg("roles").Find(id) is null)
                report.Error("V25", set.Reg("roles").File, $"Modern systems require role registry entry {id}");

        if (set.ById.TryGetValue("GOV-17", out Project? charter) &&
            (!charter.Requires.Contains("GOV-14", StringComparer.Ordinal) || !charter.Requires.Contains("DIP-12", StringComparer.Ordinal)))
            report.Error("V25", At(charter), "GOV-17 must require GOV-14 and DIP-12");

        if (set.ById.TryGetValue("KEY-9", out Project? key9))
        {
            if (key9.Era != 8 || key9.Enters != 9)
                report.Error("V25", At(key9), "KEY-9 must be the keystone leaving Modern for Information");
            if (!key9.Requires.Contains("GOV-17", StringComparer.Ordinal))
                report.Error("V25", At(key9), "KEY-9 must require the approved GOV-17 World Charter");
            if (key9.BreadthEra != 8 || key9.BreadthMin != 22)
                report.Error("V25", At(key9), "KEY-9 breadth must be {era: 8, min: 22}");
        }
        else report.Error("V25", "catalog/keystones.yaml", "KEY-9 is required");

        ContentValue? era8 = set.Reg("eras").Find("8");
        if (era8 is null || era8.GetInt("base_cost") != 400_000 || era8.GetInt("breadth") != 22)
            report.Error("V25", set.Reg("eras").File, "Modern era inputs must be base_cost 400000 and breadth 22");
    }

    // ---- V13 costs --------------------------------------------------------------------------------
    private static void CheckCosts(ContentSet set, Report report)
    {
        foreach (Project p in set.Projects)
        {
            if (p.CostOverride is not null && string.IsNullOrWhiteSpace(p.CostReason))
                report.Error("V13", At(p), $"{p.Id} overrides its cost but gives no cost_reason");
            if (set.CostOf(p) is null)
                report.Error("V13", At(p), $"{p.Id}: cannot compute a cost (missing era {p.Era} base cost or type multiplier {p.Type})");
        }
    }

    // ---- V14 practice -----------------------------------------------------------------------------
    private static void CheckPractice(ContentSet set, Report report)
    {
        Registry practice = set.Reg("practice");
        HashSet<string> lineageCodes = set.Lineages.Select(l => l.Code).ToHashSet(StringComparer.Ordinal);
        foreach (ContentValue a in practice.Records)
        {
            foreach (string field in new[] { "knowhow", "knowhow_from_era2" })
            {
                if (a.Get(field) is not { Kind: ValueKind.Map } map) continue;
                long sum = 0;
                foreach (KeyValuePair<string, ContentValue> e in map.Entries)
                {
                    sum += e.Value.IntValue;
                    if (!lineageCodes.Contains(e.Key)) report.Error("V14", $"{practice.File}:{a.Line}", $"practice '{a.GetString("id")}' {field} names unknown lineage {e.Key}");
                }
                if (sum != 100) report.Error("V14", $"{practice.File}:{a.Line}", $"practice '{a.GetString("id")}' {field} sums to {sum}, not 100");
            }
        }

        HashSet<string> actions = practice.Ids();
        foreach (Project p in set.Projects)
        {
            bool e4Draft = p.Era == 4;
            if ((p.Status == "draft" && !e4Draft) || (p.IsKeystone && !e4Draft)) continue;
            if (p.Practice.Count == 0) { report.Error("V14", At(p), $"{p.Id} ({p.Status}) has no practice"); continue; }
            int sum = p.Practice.Sum(x => x.Share);
            if (sum != 100) report.Error("V14", At(p), $"{p.Id}: practice shares sum to {sum}, not 100");
            bool feeds = false;
            foreach (PracticeShare s in p.Practice)
            {
                if (!actions.Contains(s.Action)) { report.Error("V14", At(p), $"{p.Id}: practice action '{s.Action}' is not in the practice registry"); continue; }
                if (practice.Find(s.Action)?.Get("knowhow")?.Get(p.Lineage) is not null) feeds = true;
            }
            if (!feeds)
            {
                string message = $"{p.Id}: none of its practice actions feeds its own lineage {p.Lineage}";
                if (e4Draft)
                {
                    if (!p.IsKeystone) report.Error("V14", At(p), message);
                }
                else Warn(report, p, "V14", message);
            }
        }
    }

    // ---- V17 text ---------------------------------------------------------------------------------
    private static void CheckText(ContentSet set, Report report)
    {
        foreach (Project p in set.Projects)
        {
            if (p.Status == "draft" && p.Era != 4) continue;
            if (string.IsNullOrWhiteSpace(p.Flavor)) report.Error("V17", At(p), $"{p.Id} ({p.Status}) has no flavor line");
            if (p.Era <= 4 && string.IsNullOrWhiteSpace(p.Moment)) report.Error("V17", At(p), $"{p.Id} (era {p.Era}) has no moment text");
        }
    }

    // ---- V18 openings -----------------------------------------------------------------------------
    private static void CheckOpenings(ContentSet set, Report report)
    {
        Registry reg = set.Reg("openings");
        foreach (ContentValue o in reg.Records)
        {
            string name = o.GetString("id") ?? "?";
            string at = $"{reg.File}:{o.Line}";
            var done = new HashSet<string>(StringComparer.Ordinal);
            int era = 0;
            foreach (string step in o.GetStringList("steps"))
            {
                if (!set.ById.TryGetValue(step, out Project? p)) continue; // V2 already reported it
                if (!done.Add(step)) { report.Error("V18", at, $"opening '{name}': {step} appears twice"); continue; }
                if (p.IsKeystone)
                {
                    if (p.Era != era) { report.Error("V18", at, $"opening '{name}': {step} leaves era {p.Era} but the opening is in era {era}"); break; }
                    int inEra = done.Count(id => set.ById[id] is { IsKeystone: false } q && q.Era == era);
                    if (inEra < p.BreadthMin) report.Error("V18", at, $"opening '{name}': {step} needs {p.BreadthMin} era-{era} projects but only {inEra} are done");
                    era++;
                }
                else if (p.Era > era)
                {
                    report.Error("V18", at, $"opening '{name}': {step} is an era-{p.Era} project in era {era}");
                }
                foreach (string r in p.Requires)
                    if (!done.Contains(r)) report.Error("V18", at, $"opening '{name}': {step} needs {r} first");
                if (p.RequiresAny.Count > 0 && !p.RequiresAny.Any(done.Contains))
                    report.Error("V18", at, $"opening '{name}': {step} needs one of [{string.Join(", ", p.RequiresAny)}] first");
            }
        }
    }
}

public static class ReportExtensions
{
    public static bool HasErrorsOf(this Report report, string code) => report.Count(code, Severity.Error) > 0;
}
