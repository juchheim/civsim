using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Content;
using CivSim.Sim.Content;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>The golden numbers of docs/MVP/16 §7, reproduced by the C# tooling from the YAML catalog.</summary>
public class ContentGoldenTests
{
    private static readonly Lazy<(ContentSet Set, Report Report)> Real = new(() =>
    {
        (ContentSet set, Report report) = ContentFixture.Load();
        Validator.Run(set, report);
        return (set, report);
    });

    private static ContentSet Set => Real.Value.Set;

    [Fact]
    public void Real_content_loads_and_validates_with_no_errors_and_no_warnings()
    {
        Report report = Real.Value.Report;
        Assert.True(report.ErrorCount == 0 && report.WarningCount == 0, ContentFixture.Describe(report));
    }

    [Fact]
    public void Counts_match_the_golden_numbers()
    {
        Analysis a = Analysis.Compute(Set);
        Assert.Equal(521, a.Projects);
        Assert.Equal(10, a.Keystones);
        Assert.Equal(33, a.Lineages);
        Assert.Equal(174, a.ByTheme["craft"]);
        Assert.Equal(165, a.ByTheme["kin"]);
        Assert.Equal(182, a.ByTheme["reach"]);
        Assert.Equal(new[] { 34, 59, 52, 65, 56, 49, 41, 55, 60, 50 }, a.ByEra);
        Assert.Equal(new[] { "COM-01", "FIR-01", "FOR-01", "HNT-01", "SOC-01", "STN-01", "WAY-01" }, a.Starters);
    }

    [Fact]
    public void The_first_eight_eras_are_numeric_and_the_rest_are_draft()
    {
        foreach (Project p in Set.Projects)
        {
            bool numeric = p.Era <= 7; // E0-E4, Faith & Fief with KEY-6 (docs/MVP/27), Discovery with KEY-7 (docs/MVP/38) and Industry with KEY-8 (docs/MVP/41, promoted in WP-E7-13)
            Assert.Equal(numeric ? "numeric" : "draft", p.Status);
        }
        Assert.Equal(419, Set.Projects.Count(p => p.Status == "numeric")); // 271 through E4 + 49 E5 projects + KEY-6 + 41 E6 projects + KEY-7 + 55 E7 projects + KEY-8
    }

    [Fact]
    public void Keystone_closures_match_the_reference_scripts()
    {
        Analysis a = Analysis.Compute(Set);
        Assert.Equal(new[] { 11, 28, 70, 108, 152, 173, 209, 226, 277, 337 }, a.KeystoneMeasures.Select(m => m.Closure));
        Assert.Equal(new[] { 11, 11, 17, 18, 17, 12, 10, 10, 14, 13 }, a.KeystoneMeasures.Select(m => m.InEraCritical));
        Assert.Equal(new[] { 13, 14, 20, 21, 21, 16, 14, 20, 18, 17 }, a.KeystoneMeasures.Select(m => m.Breadth));
    }

    [Fact]
    public void Every_lineage_meets_the_cross_theme_rule()
    {
        Analysis a = Analysis.Compute(Set);
        Assert.Equal(33, a.CrossThemeByLineage.Count);
        Assert.All(a.CrossThemeByLineage, kv => Assert.True(kv.Value >= Validator.CrossThemeMinimum, $"{kv.Key} {kv.Value:P0}"));
    }

    [Fact]
    public void Critical_gates_are_exactly_the_six_the_design_expects()
    {
        var critical = new Graph(Set).GateImpacts().Where(g => g.IsKeystoneCritical)
            .ToDictionary(g => g.Target, g => g.BlockedKeystones[0]);
        Assert.Equal(new Dictionary<string, string>
        {
            ["clay"] = "KEY-3", ["native copper"] = "KEY-3", ["wolves"] = "KEY-4", ["wild goats or sheep"] = "KEY-4",
            ["coal"] = "KEY-7", ["oil seep"] = "KEY-10",
        }, critical);
    }

    [Fact]
    public void Key5_coinage_path_does_not_require_precious_metal_discovery()
    {
        Project coinage = Set.ById["TRD-06"];
        Assert.Contains("MET-03", coinage.Requires);
        Assert.DoesNotContain("MET-07", coinage.Requires);
        Assert.DoesNotContain("MET-07", new Graph(Set).Closure("KEY-5"));
    }

    [Fact]
    public void The_graph_is_acyclic_and_everything_is_reachable()
    {
        var graph = new Graph(Set);
        Assert.Null(graph.FindCycle());
        Assert.Equal(531, graph.Reachable().Count);
    }

    [Fact]
    public void Costs_follow_era_base_times_type_multiplier()
    {
        Assert.Equal(Fix64.FromInt(22), Set.CostOf(Set.ById["STN-01"]));                 // E0, M
        Assert.Equal(Set.EraBase(1)!.Value * Set.TypeMult("S")!.Value, Set.CostOf(Set.ById["BLD-02"])); // E1, S, no override
        Assert.Equal(Fix64.FromInt(150) * Set.TypeMult("I")!.Value, Set.CostOf(Set.ById["TRD-03"])); // E2, I (1.5), no override
        Assert.Equal(Fix64.FromInt(150) * Set.TypeMult("I")!.Value * 2, Set.CostOf(Set.ById["SOC-06"])); // overridden: 2x (docs/MVP/28 §16)
        Assert.Equal(Fix64.FromInt(55), Set.CostOf(Set.ById["KEY-1"]));                  // E0 keystone, 2.5 x 22
        Assert.Equal(Fix64.FromInt(375), Set.CostOf(Set.ById["KEY-3"]));                  // 2.5 x 150 = 375
    }

    [Fact]
    public void Cost_overrides_state_their_reason_and_the_late_project_doublings_are_exactly_twice_the_derived_cost()
    {
        // Late projects of E0 to E3 (docs/MVP/28 §16), E4 (§7), E5 (docs/MVP/27 §6 D9) E6 (docs/MVP/38 §6 D9) and E7 (docs/MVP/41 §12 D5) carry cost =
        // 2 x EraBase x type multiplier, written as a whole number, with a cost_reason that cites the document.
        // The derived cost is the base the doubling is checked against.
        var doubled = new List<Project>();
        foreach (Project p in Set.Regular)
        {
            if (p.CostOverride is not { } cost) continue;
            Assert.False(string.IsNullOrWhiteSpace(p.CostReason), $"{p.Id} overrides its cost without a cost_reason");
            bool lateE7 = p.CostReason!.Contains("docs/MVP/41 §12 D5", StringComparison.Ordinal);
            bool lateE6 = p.CostReason!.Contains("docs/MVP/38 §6 D9", StringComparison.Ordinal);
            bool lateE5 = p.CostReason!.Contains("docs/MVP/27 §6 D9", StringComparison.Ordinal);
            bool late16 = !lateE5 && !lateE6 && !lateE7 && p.CostReason.Contains("docs/MVP/28 §16", StringComparison.Ordinal);
            bool late7 = p.CostReason.Contains("docs/MVP/28 §7", StringComparison.Ordinal);
            if (!late16 && !late7 && !lateE5 && !lateE6 && !lateE7) continue;
            Assert.True(late16 ? p.Era is >= 0 and <= 3 : late7 ? p.Era == 4 : lateE7 ? p.Era == 7 : lateE6 ? p.Era == 6 : p.Era == 5,
                $"{p.Id}: era {p.Era} does not match its reason: {p.CostReason}");
            Fix64 derived = Set.EraBase(p.Era)!.Value * Set.TypeMult(p.Type)!.Value;
            Fix64 twice = derived * 2;
            Assert.Equal(Fix64.FromInt(twice.RoundToInt()), cost); // whole number nearest to 2 x derived
            Assert.True(Fix64.Abs(cost - twice) <= Fix64.Half, $"{p.Id}: cost {cost} vs 2 x derived {twice}");
            // Exactly twice when the doubled cost is a whole number (an S project at 22 x 1.2 = 26.4 doubles to 52.8, written 53).
            if (twice.Raw % Fix64.OneRaw == 0) Assert.Equal(twice, cost);
            doubled.Add(p);
        }
        Assert.Equal(80, doubled.Count(p => p.Era is >= 0 and <= 3 && p.CostReason!.Contains("§16", StringComparison.Ordinal)));
        Assert.Equal(28, doubled.Count(p => p.CostReason!.Contains("§7", StringComparison.Ordinal)));
        Assert.Equal(7, doubled.Count(p => p.Era == 5 && p.CostReason!.Contains("D9", StringComparison.Ordinal)));
        Assert.Equal(8, doubled.Count(p => p.Era == 6 && p.CostReason!.Contains("D9", StringComparison.Ordinal)));
        Assert.Equal(22, doubled.Count(p => p.Era == 7 && p.CostReason!.Contains("D5", StringComparison.Ordinal))); // docs/MVP/41 §12 D5
    }

    [Fact]
    public void Method_ladders_are_collected_from_project_effects()
    {
        var ladders = Validator.Ladders(Set);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 6, 7 }, ladders["chop"].Select(r => r.Rung)); // rung 6 by MET-04 or MET-05; E4 rung 7 by MET-09
        Assert.Equal(new[] { "STN-01", "STN-02", "STN-04", "STN-08", "MET-03", "MET-04", "MET-05", "MET-09" }, ladders["chop"].Select(r => r.Project.Id));
        Assert.Equal(new[] { 1, 2 }, ladders["mine"].Select(r => r.Rung));
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, ladders["hunt"].Select(r => r.Rung));
        Assert.Equal(new[] { 1, 2, 3, 4 }, ladders["forage"].Select(r => r.Rung));
    }

    [Fact]
    public void The_pack_builds_with_a_stable_hash_and_round_trips()
    {
        var report = new Report();
        ContentPack? a = PackBuilder.Build(Set, report);
        ContentPack? b = PackBuilder.Build(ContentFixture.Load().Set, new Report());
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(a!.Bytes, b!.Bytes);
        Assert.Equal(a.HashHex, b.HashHex);

        ContentPack loaded = ContentPack.Load(a.Bytes);
        Assert.Equal(a.HashHex, loaded.HashHex);
        Assert.Equal(531, loaded.List("projects").Count);
        Assert.Equal(a.Bytes, CanonicalJson.Write(loaded.Root)); // read then write reproduces the bytes

        ContentValue stn01 = loaded.List("projects").First(p => p.GetString("id") == "STN-01");
        Assert.Equal(Fix64.FromInt(22), stn01.GetFix("cost"));
        Assert.Equal("craft", stn01.GetString("theme"));
    }

    [Fact]
    public void The_pack_matches_the_committed_golden_summary()
    {
        // The CI job runs the same comparison on macOS and Windows: identical content must give identical bytes.
        ContentPack pack = PackBuilder.Build(Set, new Report())!;
        string summary = string.Join("\n", $"format={ContentPack.FormatName} version={ContentPack.FormatVersion}",
            $"projects={pack.List("projects").Count}", $"bytes={pack.Bytes.Length}", $"hash={pack.HashHex}");
        string expected = File.ReadAllText(RepoPaths.Golden("content-pack.txt")).Replace("\r\n", "\n").Trim();
        Assert.Equal(expected, summary);
    }
}
