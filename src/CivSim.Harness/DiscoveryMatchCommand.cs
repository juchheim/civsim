using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>
/// Plays whole Discovery-chapter matches with the stock AI (docs/MVP/38, M13 WP-E6-12): the diagnostic that answers whether a match can reach KEY-6 and KEY-7 and what the E6 systems
/// do on the way. Nothing here changes the simulation. <c>--grant-e5</c> grants a civilization every E5 project, KEY-6 included, when it completes KEY-5 (E5 is still draft, and the stock AI researches only numeric rows; unlike fief-match, KEY-6 does not end this chapter);
/// <c>--grant-e6</c> additionally grants every E6 project except KEY-7 when KEY-6 is done (the E6 rows are numeric since WP-E6-12, so without it the AI researches them itself). Both are draft-row diagnostics; <c>--grant-e6</c> implies <c>--grant-e5</c>.
/// </summary>
internal static class DiscoveryMatchCommand
{
    private static readonly EconomyArchetype[] Archetypes = { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
    private static readonly string[] Structures =
        { "atmospheric_engine", "coke_oven", "navigation_canal", "galleon", "factory", "exchange_house", "bastion_fort", "harbor", "castle", "concentric_castle", "hospital", "botanical_garden", "learned_society", "renaissance_palace", "academy", "university",
          // The Industry chapter (WP-E7-11): the answers the AI should be building.
          "watt_engine", "puddling_mill", "bessemer_converter", "steam_sawmill", "generator_house", "railway", "telegraph_line", "cable_station", "coaling_station", "terrace_block", "gasworks", "sewer_system", "waterworks", "polytechnic", "museum", "great_exhibition_hall", "coastal_battery", "ironclad" };

    /// <summary>Diagnostic: the civilization whose settlements, population and research are printed every eight seasons (-1 = off). Reads only.</summary>
    private static int _traceCiv = -1;

    /// <summary>Diagnostic: civilization 0 is run by the hands-off Council (what a human gets when they only set research) instead of the stock AI. Off by default.</summary>
    private static bool _councilCiv0;

    /// <summary>Diagnostic (WP-E7-14): the Industry sample's acceptance readout (deaths by cause and the pollution share, strikes, busts, secessions, coal, land, figures, tick time). Reads only.</summary>
    private static bool _e7Stats, _tickTimes;
    private static readonly List<(double Ms, long Tick)> SlowTicks = new();
    private static readonly double[] MsByOffset = new double[150];
    private static long _timedTicks;

    public static int Run(string[] args)
    {
        string? packPath = null;
        ulong first = 20261019;
        int seeds = 1, minutes = 110;
        bool grantE5 = false, grantE6 = false;
        int resumeAt = 0;
        _traceCiv = -1;
        _councilCiv0 = false;
        ChapterRules rules = ChapterRules.Discovery;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = args[++i]; break;
                case "--seed": first = ulong.Parse(args[++i]); break;
                case "--seeds": seeds = int.Parse(args[++i]); break;
                case "--minutes": minutes = int.Parse(args[++i]); break;
                case "--grant-e5": grantE5 = true; break;
                case "--grant-e6": grantE6 = true; break;
                case "--mode": rules = args[++i] switch { "fief" => ChapterRules.Fief, "industry" => ChapterRules.Industry, "modern" => ChapterRules.Modern, _ => ChapterRules.Discovery }; break;
                case "--resume-at": resumeAt = int.Parse(args[++i]); break;
                case "--trace-civ": _traceCiv = int.Parse(args[++i]); break;
                case "--council-civ0": _councilCiv0 = true; break;
                case "--e7-stats": _e7Stats = true; break;
                case "--tick-times": _tickTimes = true; break;
                default: Console.Error.WriteLine($"Unknown option '{args[i]}'."); return 2;
            }
        }
        if (packPath is null) { Console.Error.WriteLine("discovery-match needs --pack FILE."); return 2; }
        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        for (int n = 0; n < seeds; n++) Play(first + (ulong)n, pack, minutes, grantE5, grantE6, resumeAt, rules);
        return 0;
    }

    /// <summary>Diagnostic: the first tiles whose forage stock differs, with the per-tile state that regrowth reads (read through reflection; nothing is written).</summary>
    /// <summary>
    /// Blunder telemetry for the Industry chapter (WP-E7-11, N-T8): for each civilization and each E7 structure, how many of its towns can build it now, and why the rest cannot
    /// (the first closed gate, counted). A structure a civilization has researched and no town can build for a reason that no town can lift is a blunder or a missing want.
    /// </summary>
    private static void PrintIndustryTelemetry(MatchModel match, int civs)
    {
        string[] names = { "watt_engine", "puddling_mill", "bessemer_converter", "steam_sawmill", "generator_house", "railway", "telegraph_line", "cable_station", "coaling_station",
            "terrace_block", "gasworks", "sewer_system", "waterworks", "polytechnic", "museum", "great_exhibition_hall", "coastal_battery", "ironclad" };
        string[] projects = { "NRG-07", "MET-14", "MET-15", "WOD-11", "NRG-08", "TRN-12", "COM-12", "COM-19", "SEA-18", "BLD-18", "FIR-13", "MED-12", "MED-16", "LRN-15", "ART-11", "BLD-17", "DEF-11", "SEA-17" };
        for (int c = 0; c < civs; c++)
        {
            Console.WriteLine($"  e7 civ{c}:");
            for (int n = 0; n < names.Length; n++)
            {
                var why = new SortedDictionary<string, int>(StringComparer.Ordinal);
                int towns = 0, built = 0;
                bool learned = match.Economy.CivHasProject(c, projects[n]);
                for (int s = 0; s < match.Economy.SettlementCount; s++)
                {
                    if (match.Economy.SettlementLite(s).Civilization != c) continue;
                    towns++;
                    BuildGate g = match.Economy.FixtureIronGate(s, names[n], true);
                    if (g.Open)
                    {
                        why["open"] = why.GetValueOrDefault("open") + 1;
                        (int building, int permille) = match.Economy.IronBuildAt(s);       // what the town is busy with instead: a late kind waits behind it
                        string doing = "open:" + (building < 0 ? "idle" : LivingEconomyModel.IronWorkId(building));
                        why[doing] = why.GetValueOrDefault(doing) + 1;
                        continue;
                    }
                    string key = g.Why.ToString();
                    why[key] = why.GetValueOrDefault(key) + 1;
                }
                int kind = Enumerable.Range(0, LivingEconomyModel.IronWorkKindCount).First(k => LivingEconomyModel.IronWorkId(k) == names[n]);
                for (int s = 0; s < match.Economy.SettlementCount; s++)
                    if (match.Economy.SettlementLite(s).Civilization == c) built += match.Economy.IronWorkAt(s, kind);
                Console.WriteLine($"    {names[n],-22} learned={learned,-5} built={built,-3} towns={towns,-3} | " + string.Join(" ", why.Select(kv => $"{kv.Key}={kv.Value}")));
            }
        }
    }

    private static void TileDiff(LivingEconomyModel a, LivingEconomyModel b)
    {
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object? Get(LivingEconomyModel m, string name) => typeof(LivingEconomyModel).GetField(name, F)?.GetValue(m);
        var fa = (Fix64[])Get(a, "_forageStock")!; var fb = (Fix64[])Get(b, "_forageStock")!;
        int shown = 0, total = 0;
        for (int t = 0; t < fa.Length; t++)
        {
            if (fa[t] == fb[t]) continue;
            total++;
            if (shown++ >= 6) continue;
            string Cell(string name) => Get(a, name) is Array xa && Get(b, name) is Array xb && t < xa.Length ? $"{name}={xa.GetValue(t)}|{xb.GetValue(t)}" : $"{name}=?";
            Console.WriteLine($"    tile {t}: forage {fa[t].Raw} vs {fb[t].Raw} (diff {fa[t].Raw - fb[t].Raw}); {Cell("_fieldOwner")} {Cell("_wildfireSeasonsRemaining")} {Cell("_forestState")} {Cell("_forestLowSeasons")}");
        }
        Console.WriteLine($"    forage tiles differing: {total}");
        for (int t = 0; t < fa.Length; t++)
        {
            if (fa[t] == fb[t]) continue;
            object? Call(LivingEconomyModel m, string name, params object[] args) => typeof(LivingEconomyModel).GetMethod(name, F)!.Invoke(m, args);
            int ownerA = (int)Call(a, "FirstSettlementForageOwner", t)!, ownerB = (int)Call(b, "FirstSettlementForageOwner", t)!;
            Console.WriteLine($"    tile {t}: owner {ownerA} vs {ownerB}");
            foreach (var m in new[] { a, b })
            {
                int owner = (int)Call(m, "FirstSettlementForageOwner", t)!;
                if (owner < 0) continue;
                var settlements = (System.Collections.IList)Get(m, "_settlements")!;
                int civ = (int)(settlements[owner]!.GetType().GetField("Civilization")?.GetValue(settlements[owner]) ?? settlements[owner]!.GetType().GetProperty("Civilization")!.GetValue(settlements[owner])!);
                Console.WriteLine($"      civ {civ}: winter_forage_stock {Call(m, "Modifier", civ, "winter_forage_stock")}, autumn_forage {Call(m, "Modifier", civ, "autumn_forage")}, winterMult {Get(m, "_winterForageMultiplier")}, seasons {Get(m, "_seasonsCompleted")}");
            }
            break;
        }
    }

    /// <summary>Diagnostic: lists the fields (by path) that differ between two economies, comparing live objects with reflection; derived caches show up too, so read the names.</summary>
    private static void DeepDiff(object? a, object? b, string path, int depth, List<string> found, HashSet<object> seen)
    {
        if (found.Count >= 4000 || depth > 6) return;
        if (a is null || b is null) return; // a lazily built cache on one side only: not state
        Type t = a.GetType();
        if (t != b.GetType()) { found.Add($"{path}: type"); return; }
        if (t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal)) { if (!a.Equals(b)) found.Add($"{path}: {a} vs {b}"); return; }
        if (a is Array xa)
        {
            var xb = (Array)b;
            if (xa.Rank != 1)
            {
                if (xa.Length != xb.Length) { found.Add($"{path}: length {xa.Length} vs {xb.Length}"); return; }
                var ea = xa.GetEnumerator(); var eb = xb.GetEnumerator(); int n = 0;
                while (ea.MoveNext() && eb.MoveNext()) { if (!Equals(ea.Current, eb.Current)) { found.Add($"{path}[flat {n}]: {ea.Current} vs {eb.Current}"); break; } n++; }
                return;
            }
            if (xa.Length != xb.Length) { found.Add($"{path}: length {xa.Length} vs {xb.Length}"); return; }
            if (t.GetElementType()!.IsPrimitive) { for (int i = 0; i < xa.Length; i++) if (!Equals(xa.GetValue(i), xb.GetValue(i))) { found.Add($"{path}[{i}]: {xa.GetValue(i)} vs {xb.GetValue(i)}"); break; } return; }
            for (int i = 0; i < xa.Length && found.Count < 4000; i++) DeepDiff(xa.GetValue(i), xb.GetValue(i), $"{path}[{i}]", depth + 1, found, seen);
            return;
        }
        if (a is System.Collections.IList la)
        {
            var lb = (System.Collections.IList)b;
            if (la.Count != lb.Count) { found.Add($"{path}: count {la.Count} vs {lb.Count}"); return; }
            for (int i = 0; i < la.Count && found.Count < 4000; i++) DeepDiff(la[i], lb[i], $"{path}[{i}]", depth + 1, found, seen);
            return;
        }
        if (t.Namespace is null || !t.Namespace.StartsWith("CivSim", StringComparison.Ordinal)) return;
        if (!t.IsValueType && !t.Namespace.StartsWith("CivSim.Sim.Economy", StringComparison.Ordinal)) return; // peer systems hold their own state
        if (!t.IsValueType && !seen.Add(a)) return;
        foreach (var f in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
            if (!f.FieldType.IsPointer && !typeof(Delegate).IsAssignableFrom(f.FieldType) && !(f.Name.Contains("ecipes") || f.Name is "_content" or "_world" or "_catalog" or "_pack" or "_coppiced" || f.Name.Contains("TileOwnership"))) DeepDiff(f.GetValue(a), f.GetValue(b), $"{path}.{f.Name}", depth + 1, found, seen);
    }

    private static byte[] EconomyBytes(MatchModel m)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true)) m.Economy.WriteSnapshot(writer);
        return stream.ToArray();
    }

    private static string Parts(MatchModel m)
    {
        var r = new StateHasher(); m.Research.Hash(ref r);
        var p = new StateHasher(); m.Politics.Hash(ref p);
        var a = new StateHasher(); m.Ai?.Hash(ref a);
        return $"[economy {m.Economy.ComputeChecksum():x8} research {r.Finish():x8} politics {p.Finish():x8} ai {a.Finish():x8}]";
    }

    private static void Play(ulong seed, ContentPack pack, int minutes, bool grantE5, bool grantE6, int resumeAt, ChapterRules rules)
    {
        GeneratedWorld world = WorldGenerator.Generate(seed);
        var controls = new CivControl[Archetypes.Length];
        for (int c = 0; c < controls.Length; c++) controls[c] = CivControl.Ai(Difficulty.Warlord, Archetypes[c]);
        if (_councilCiv0) controls[0] = CivControl.Council;
        MatchModel match = MatchModel.Create(seed, pack, world, Archetypes, controls, rules: rules);
        match.Research.DiagnosticDraftProjectGrantsEnabled = grantE5 || grantE6;
        var runner = new SimRunner(match);
        MatchModel? twin = null;
        SimRunner? twinRunner = null;
        MatchModel? twin2 = null;
        SimRunner? twin2Runner = null;
        long resumeTick = resumeAt * 600L;
        bool diverged = false;
        ResearchSystem research = match.Research;
        int civs = Archetypes.Length;
        int key5 = research.Catalog.IndexOf("KEY-5"), key6 = research.Catalog.IndexOf("KEY-6"), key7 = research.Catalog.IndexOf("KEY-7");
        int key8 = research.Catalog.IndexOf("KEY-8"), key9 = research.Catalog.IndexOf("KEY-9");
        var grantedE5 = new bool[civs];
        var grantedE6 = new bool[civs];
        int[] keys = rules.IsModern ? new[] { key5, key6, key7, key8, key9 } : new[] { key5, key6, key7, key8 };
        var seasonOf = new int[civs, keys.Length];
        for (int c = 0; c < civs; c++) for (int k = 0; k < keys.Length; k++) seasonOf[c, k] = -1;
        int[] apexPreparationAtKey9 = new int[civs];
        Array.Fill(apexPreparationAtKey9, -1);
        long limit = minutes * 600L;
        var e7 = new E7SampleStats(civs);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        MatchEnd end = match.EndOfMatch();
        while (runner.Tick < limit && !end.IsOver(runner.Tick))
        {
            if (grantE5 || grantE6)
                for (int c = 0; c < civs; c++)
                {
                    if (grantedE5[c] || !research.IsDone(c, key5)) continue;
                    grantedE5[c] = true;
                    foreach (ProjectDef p in research.Catalog.Projects)
                        if (p.Era == 5) { runner.Submit(new Command(runner.Tick, (byte)c, CommandKind.CompleteProject, p.Index, 0, 0)); twinRunner?.Submit(new Command(runner.Tick, (byte)c, CommandKind.CompleteProject, p.Index, 0, 0)); }
                }
            if (grantE6)
                for (int c = 0; c < civs; c++)
                {
                    if (grantedE6[c] || !research.IsDone(c, key6)) continue;
                    grantedE6[c] = true;
                    foreach (ProjectDef p in research.Catalog.Projects)
                        if (p.Era == 6 && p.Index != key7) { runner.Submit(new Command(runner.Tick, (byte)c, CommandKind.CompleteProject, p.Index, 0, 0)); twinRunner?.Submit(new Command(runner.Tick, (byte)c, CommandKind.CompleteProject, p.Index, 0, 0)); }
                }
            if (twinRunner is not null && !diverged)
            {
                for (int t = 0; t < 150 && !diverged; t++)
                {
                    runner.Advance(1); twinRunner.Advance(1); twin2Runner?.Advance(1);
                    if (twin!.Economy.ComputeChecksum() != match.Economy.ComputeChecksum()) { diverged = true; Console.WriteLine($"  economy diverged at tick {runner.Tick} (season offset {t})");
                        if (twin2 is not null) Console.WriteLine($"  second restore: equals first twin {twin2.Economy.ComputeChecksum() == twin.Economy.ComputeChecksum()}, equals live {twin2.Economy.ComputeChecksum() == match.Economy.ComputeChecksum()}");
                        byte[] a = EconomyBytes(match), b = EconomyBytes(twin);
                        int first = -1, count = 0;
                        for (int k = 0; k < Math.Min(a.Length, b.Length); k++) if (a[k] != b[k]) { if (first < 0) first = k; count++; }
                        Console.WriteLine($"  economy snapshot: {a.Length:N0} vs {b.Length:N0} bytes, first difference at byte {first:N0}, {count:N0} bytes differ");
                        TileDiff(match.Economy, twin.Economy);
                        int clusters = 0, startAt = -1, last = -1;
                        for (int k = 0; k <= Math.Min(a.Length, b.Length) && clusters < 14; k++)
                        {
                            bool d = k < Math.Min(a.Length, b.Length) && a[k] != b[k];
                            if (d && startAt < 0) startAt = k;
                            if (d) last = k;
                            if (startAt >= 0 && (!d && k - last > 64)) { Console.WriteLine($"    diff run {startAt:N0}..{last:N0} (~{(startAt - 100) / 128004.0:F2} arrays in)"); clusters++; startAt = -1; }
                        } }
                }
            }
            else if (_tickTimes)
            {
                for (int t = 0; t < 150; t++)
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    runner.Advance(1);
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    MsByOffset[(int)(runner.Tick % 150)] += ms;
                    _timedTicks++;
                    if (ms > 4) { SlowTicks.Add((ms, runner.Tick)); }
                    if (_e7Stats) e7.Observe(match);
                }
            }
            else if (_e7Stats) { for (int t = 0; t < 150; t++) { runner.Advance(1); twinRunner?.Advance(1); e7.Observe(match); } }
            else { runner.Advance(150); twinRunner?.Advance(150); }
            if (twin is not null && !diverged && twin.ComputeChecksum() != match.ComputeChecksum()) { diverged = true; Console.WriteLine($"  first divergence after tick {runner.Tick}: {Parts(match)} vs {Parts(twin)}"); }
            if (resumeAt > 0 && twin is null && runner.Tick >= resumeTick)
            {
                // Resume check: snapshot the live match, restore it into a fresh model and run both on with the same commands.
                using var stream = new MemoryStream();
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true)) match.WriteSnapshot(writer);
                long snapshotBytes = stream.Length;
                stream.Position = 0;
                twin = MatchModel.Create(seed, pack, world, Archetypes, controls, rules: rules);
                twin.Research.DiagnosticDraftProjectGrantsEnabled = grantE5 || grantE6;
                byte[] snapshotCopy = stream.ToArray();
                using (var reader = new BinaryReader(new MemoryStream(snapshotCopy))) twin.ReadSnapshot(reader);
                twin2 = MatchModel.Create(seed, pack, world, Archetypes, controls, rules: rules);
                twin2.Research.DiagnosticDraftProjectGrantsEnabled = grantE5 || grantE6;
                using (var reader2 = new BinaryReader(new MemoryStream(snapshotCopy))) twin2.ReadSnapshot(reader2);
                twin2Runner = new SimRunner(twin2, startTick: runner.Tick);
                twinRunner = new SimRunner(twin, startTick: runner.Tick);
                if (Environment.GetEnvironmentVariable("CIVSIM_DEEPDIFF") == "1")
                {
                    var found = new List<string>();
                    DeepDiff(match.Economy, twin.Economy, "economy", 0, found, new HashSet<object>(ReferenceEqualityComparer.Instance));
                    foreach (string line in found) if (!(line.Contains("Ledger") || line.Contains("Scratch") || line.Contains("Stamp") || line.Contains("Generation") || line.Contains("B28") || line.Contains("Telemetry") || line.Contains("Trace"))) Console.WriteLine("    deepdiff " + line);
                }
                Console.WriteLine($"  resume: snapshot at tick {runner.Tick} ({snapshotBytes:N0} bytes), checksums {match.ComputeChecksum():x16} vs {twin.ComputeChecksum():x16}");
            }
            int season = checked((int)(runner.Tick / 150L));
            if (_traceCiv >= 0 && _traceCiv < civs && season % 8 == 0)
            {
                int towns = 0, people = 0, free = 0; Fix64 food = Fix64.Zero; string cohesion = "";
                for (int s = 0; s < match.Economy.SettlementCount; s++)
                {
                    if (match.Economy.SettlementLite(s).Civilization != _traceCiv) continue;
                    SettlementView v = match.Economy.Settlement(s);
                    towns++; people += v.Population; food += v.FoodStores;
                    if (match.Politics.IsFreeFolk(s)) free++;
                    cohesion += $" [{s}:pop{v.Population} coh{match.Economy.SettlementCohesion(s).ToDoubleForDisplay():F2}{(match.Politics.IsFreeFolk(s) ? " FREE" : "")}]";
                }
                int figs = 0, grown = 0, orphan = 0;
                for (int f = 0; f < match.Economy.FigureCount; f++)
                {
                    FigureView fv = match.Economy.Figure(f);
                    if (fv.Civilization != _traceCiv) continue;
                    figs++; if (fv.Age >= 14) grown++;
                    if (match.Economy.SettlementLite(0).Id < 0) orphan++;
                }
                {
                    const System.Reflection.BindingFlags RF = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    var rt = typeof(ResearchSystem);
                    var civObj = ((Array)rt.GetField("_civs", RF)!.GetValue(research)!).GetValue(_traceCiv)!;
                    var mods = (Fix64[])civObj.GetType().GetField("ModMult")!.GetValue(civObj)!;
                    int sc = (int)rt.GetField("_statCommons", RF)!.GetValue(research)!, se = (int)rt.GetField("_statElder", RF)!.GetValue(research)!;
                    Console.WriteLine($"    mods: commons={mods[sc].ToDoubleForDisplay():F3} elder={mods[se].ToDoubleForDisplay():F3} eraBoon={((Fix64)civObj.GetType().GetField("EraBoonInsight")!.GetValue(civObj)!).ToDoubleForDisplay():F3} commonsPerYear={((Fix64)civObj.GetType().GetField("CommonsPerYear")!.GetValue(civObj)!).ToDoubleForDisplay():F2}");
                }
                Console.WriteLine($"  trace s{season} civ{_traceCiv}: figures={figs} grown={grown} towns={towns} freefolk={free} people={people} food={food.ToDoubleForDisplay():F0} done={research.DoneCount(_traceCiv)} era={research.Era(_traceCiv)} insight/yr={research.InsightPerYear(_traceCiv).ToDoubleForDisplay():F1}{cohesion}");
            }
            for (int c = 0; c < civs; c++)
                for (int k = 0; k < keys.Length; k++)
                    if (seasonOf[c, k] < 0 && keys[k] >= 0 && research.IsDone(c, keys[k]))
                        seasonOf[c, k] = season;
            end = match.EndOfMatch();
        }
        if (rules.IsModern)
        {
            var completedApexPreparation = new HashSet<int>[civs];
            for (int c = 0; c < civs; c++) completedApexPreparation[c] = new HashSet<int>();
            var capturedApexReadiness = new bool[civs];
            foreach (ResearchEvent researchEvent in research.Events)
            {
                if (researchEvent.Kind != ResearchEventKind.Completed || researchEvent.Civ >= civs) continue;
                int civ = researchEvent.Civ;
                if (researchEvent.Project == key9)
                {
                    apexPreparationAtKey9[civ] = completedApexPreparation[civ].Count;
                    capturedApexReadiness[civ] = true;
                }
                else if (!capturedApexReadiness[civ] && research.Catalog.IsModernApexPreparation(researchEvent.Project))
                    completedApexPreparation[civ].Add(researchEvent.Project);
            }
        }
        if (_traceCiv >= 0)
            foreach (PoliticsEvent e in match.Politics.Events)
                if (e.Civ == _traceCiv || e.Other == _traceCiv) Console.WriteLine($"  event s{e.Tick / 150} civ{e.Civ} {e.Kind} other={e.Other} a={e.A} b={e.B}");
        if (twin is not null) Console.WriteLine($"  resume check: {(twin.ComputeChecksum() == match.ComputeChecksum() ? "IDENTICAL" : "DIVERGED")} at tick {runner.Tick}: {match.ComputeChecksum():x16} vs {twin.ComputeChecksum():x16}");
        if (_e7Stats) e7.Print(match, civs, runner.Tick, clock.Elapsed.TotalMilliseconds);
        if (_tickTimes)
        {
            double total = 0; foreach (double v in MsByOffset) total += v;
            Console.WriteLine($"  tick times: {_timedTicks:N0} ticks, mean {total / Math.Max(1, _timedTicks):F2} ms, {SlowTicks.Count:N0} over 4 ms");
            SlowTicks.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            for (int i = 0; i < Math.Min(12, SlowTicks.Count); i++) Console.WriteLine($"    {SlowTicks[i].Ms,8:F1} ms at tick {SlowTicks[i].Tick} (offset {SlowTicks[i].Tick % 150})");
            var byOffset = new List<(double Ms, int Off)>();
            for (int o = 0; o < 150; o++) byOffset.Add((MsByOffset[o], o));
            byOffset.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            Console.WriteLine("    heaviest season offsets (sum over run): " + string.Join(", ", byOffset.Take(6).Select(x => $"{x.Off}:{x.Ms:F0}ms")));
        }
        Console.WriteLine($"seed={seed} ticks={runner.Tick} over={end.IsOver(runner.Tick)} reason={end.Reason} winner={end.Civ} final={match.ComputeChecksum():x16}");
        for (int c = 0; c < civs; c++)
        {
            string key9Season = rules.IsModern ? $" KEY-9 s{seasonOf[c, 4]}" : string.Empty;
            string apexReadiness = rules.IsModern
                ? apexPreparationAtKey9[c] >= 0
                    ? $" ApexReady={apexPreparationAtKey9[c]}/{research.Catalog.ModernApexPreparationCount}"
                    : " ApexReady=NA"
                : string.Empty;
            Console.WriteLine($"  civ{c} {Archetypes[c]}: KEY-5 s{seasonOf[c, 0]} KEY-6 s{seasonOf[c, 1]} KEY-7 s{seasonOf[c, 2]} KEY-8 s{seasonOf[c, 3]}{key9Season}{apexReadiness} projects={research.Catalog.Projects.Count(p => research.IsDone(c, p.Index))} era={research.Era(c)} insight/yr={research.InsightPerYear(c)} KEY-6 progress={research.Progress(c, key6)} of {research.EffectiveCost(c, key6)}");
        }
        if (rules.IsModern)
        {
            foreach (int c in Enumerable.Range(0, civs))
            {
                bool[]? key9Closure = research.Catalog.RemainingClosure(8, p => research.IsDone(c, p));
                int e8Done = research.Catalog.Projects.Count(p => p.Era == 8 && !p.IsKeystone && research.IsDone(c, p.Index));
                string missing = key9Closure is null ? "unavailable" : string.Join(" ", research.Catalog.Projects
                    .Where(p => key9Closure[p.Index] && !research.IsDone(c, p.Index))
                    .OrderBy(p => p.Era).ThenBy(p => p.Id, StringComparer.Ordinal)
                    .Select(p => $"{p.Id}:{research.Progress(c, p.Index).ToDoubleForDisplay():F0}/{research.EffectiveCost(c, p.Index).ToDoubleForDisplay():F0}"));
                Console.WriteLine($"  modern civ{c}: E8 breadth {e8Done}/{research.Catalog.EraBreadth[8]}, missing KEY-9 closure [{missing}]");
            }
        }
        var kinds = Structures.Select(name => Array.FindIndex(Enumerable.Range(0, LivingEconomyModel.IronWorkKindCount).ToArray(), k => LivingEconomyModel.IronWorkId(k) == name)).ToArray();
        var totals = new int[Structures.Length];
        var perCiv = new int[civs, Structures.Length];
        int settlements = match.Economy.SettlementCount, coalSettlements = 0;
        for (int s = 0; s < settlements; s++)
        {
            int civ = match.Economy.SettlementLite(s).Civilization;
            for (int j = 0; j < Structures.Length; j++)
            {
                if (kinds[j] < 0) continue;
                int count = match.Economy.IronWorkAt(s, kinds[j]);
                totals[j] += count;
                if ((uint)civ < (uint)civs) perCiv[civ, j] += count;
            }
            if (match.Economy.CoalLitres(s) > Fix64.Zero) coalSettlements++;
        }
        var goodTotals = new System.Text.StringBuilder();
        foreach (string good in new[] { "G-ALKALI", "G-PLATEGLASS", "G-PARTS", "G-CHRONOMETER", "G-TELESCOPE" })
        {
            Fix64 total = Fix64.Zero;
            for (int s = 0; s < settlements; s++) total += match.Economy.DiscoveryGoodStock(s, good);
            goodTotals.Append($"{good}={total.ToDoubleForDisplay():F1} ");
        }
        Console.WriteLine("  goods: " + goodTotals.ToString().TrimEnd());
        // Diagnostic (reads only): what each civilization's forges hold and what ore it can reach, so a stalled arms tier can be told from a missing ore.
        for (int c = 0; c < civs; c++)
        {
            var kits = new int[6]; int towns = 0, forges = 0;
            string[] kitGoods = { "G-ARMS1", "G-ARMS2A", "G-ARMS2T", "G-ARMS3", "G-ARMS4", "G-ARMS5" };
            for (int s = 0; s < settlements; s++)
            {
                if (match.Economy.SettlementLite(s).Civilization != c) continue;
                towns++;
                forges += match.Economy.Metal(s).Forges;
                for (int k = 0; k < kitGoods.Length; k++) kits[k] += match.Economy.GoodStock(s, kitGoods[k]).FloorToInt();
            }
            MetalStatistics ms = match.Economy.MetalStats(c);
            Console.WriteLine($"  arms civ{c}: towns={towns} forges={forges} stock copper={kits[0]} arsenical={kits[1]} tin={kits[2]} iron={kits[3]} tempered={kits[4]} crucible={kits[5]} | " +
                $"ore reach cu={match.Economy.CivHasOreSource(c, DepositKind.CopperOre)} as={match.Economy.CivHasOreSource(c, DepositKind.ArsenicalCopper)} tin={match.Economy.CivHasOreSource(c, DepositKind.Tin)} iron={match.Economy.CivHasOreSource(c, DepositKind.Iron)} coal={match.Economy.CivHasOreSource(c, DepositKind.Coal)} | " +
                $"cast so far: kits8={ms.Kits8.ToDoubleForDisplay():F0} kits9={ms.Kits9.ToDoubleForDisplay():F0} kits10={ms.Kits10.ToDoubleForDisplay():F0} armsCast={ms.ArmsCast.ToDoubleForDisplay():F0} tinMade={ms.Tin.ToDoubleForDisplay():F0}");
        }
        if (rules.IsIndustry) PrintIndustryTelemetry(match, civs);
        var musketsOf = new int[civs];
        for (int s = 0; s < settlements; s++)
        {
            int owner = match.Economy.SettlementLite(s).Civilization;
            if ((uint)owner < (uint)civs) musketsOf[owner] += match.Economy.MusketsAt(s);
        }
        for (int c = 0; c < civs; c++)
        {
            var mine = match.Legends.Records.Where(r => r.Civilization == c).ToList();
            string byDeed = string.Join(" ", Enum.GetValues<CivSim.Sim.Legends.LegendDeed>().Select(d => $"{d}={mine.Count(r => r.Deed == d)}"));
            string firsts = string.Join(",", mine.Take(8).Select(r => $"s{r.BornSeason}"));
            Console.WriteLine($"  legends civ{c}: born {mine.Count} (living {mine.Count(r => r.DiedSeason < 0)}) by deed {byDeed}; first at {firsts}");
        }
        Console.WriteLine("  muskets held: " + string.Join(", ", Enumerable.Range(0, civs).Select(c => $"civ{c}={musketsOf[c]}")));
        if (Environment.GetEnvironmentVariable("CIVSIM_CHAINDIAG") == "1")
        {
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var avail = typeof(LivingEconomyModel).GetMethod("FixtureRecipeAvailable", F)!;
            string[] recipes = { "make_alkali", "make_plate_glass", "make_parts", "make_chronometer", "make_telescope" };
            string[] inputs = { "G-GLASS", "G-ALKALI", "G-STEEL", "G-WROUGHT", "G-PLATEGLASS", "G-PARTS", "G-SALT", "G-LIME", "G-COAL", "G-CHAR" };
            for (int c = 0; c < civs; c++)
            {
                var can = new int[recipes.Length]; var have = new int[inputs.Length]; int towns = 0;
                for (int s = 0; s < settlements; s++)
                {
                    if (match.Economy.SettlementLite(s).Civilization != c) continue;
                    towns++;
                    for (int r = 0; r < recipes.Length; r++) if ((bool)avail.Invoke(match.Economy, new object[] { s, recipes[r] })!) can[r]++;
                    for (int g = 0; g < inputs.Length; g++) if (match.Economy.DiscoveryGoodStock(s, inputs[g]) > Fix64.Zero || match.Economy.FiefStockPublic(s, inputs[g]) > Fix64.Zero) have[g]++;
                }
                int pb = match.Economy.WonderUnderConstruction(c);
                if (pb >= 0)
                    Console.WriteLine($"    palace town {pb}: can-run " + string.Join(" ", recipes.Select(n => $"{n}={(bool)avail.Invoke(match.Economy, new object[] { pb, n })!}")) + " | stock " +
                        string.Join(" ", inputs.Select(n => $"{n}={(match.Economy.DiscoveryGoodStock(pb, n) + match.Economy.FiefStockPublic(pb, n)).ToDoubleForDisplay():F1}")) + $" pop={match.Economy.Population(pb)}");
                Console.WriteLine($"  chain civ{c}: towns={towns} can-run " + string.Join(" ", recipes.Select((n, r) => $"{n}={can[r]}")) + " | towns holding " + string.Join(" ", inputs.Select((n, g) => $"{n}={have[g]}")));
            }
        }
        Console.WriteLine("  instruments held at a harbor: " + string.Join(", ", Enumerable.Range(0, civs).Select(c => $"civ{c} chronometer={match.Economy.ChronometerHeld(c)} telescope={match.Economy.TelescopeHeld(c)}")));
        Console.WriteLine("  palace: " + string.Join(", ", Enumerable.Range(0, civs).Select(c =>
        {
            if (match.Economy.HoldsWonder(c, "renaissance_palace")) return $"civ{c} HELD";
            int builder = match.Economy.WonderUnderConstruction(c);
            return builder < 0 ? $"civ{c} not started" : $"civ{c} building {LivingEconomyModel.IronWorkId(match.Economy.IronBuildAt(builder).Kind)} [{match.Economy.IronBuildShortages(builder)}]";
        })));
        {
            var laneFrame = new CivSim.Sim.View.MatchFrame();
            new CivSim.Sim.View.FrameBuilder(match, -1).Build(match, laneFrame); // a spectator's frame lists every route, so every deep-ocean lane
            Console.WriteLine($"  ocean lanes (deep-ocean trade routes in the world): {laneFrame.Discovery.LaneCount} of {laneFrame.RouteCount} routes");
        }
        Console.WriteLine("  built: " + string.Join(", ", Structures.Select((name, j) => $"{name}={totals[j]}")) + $"; settlements={settlements}, holding coal={coalSettlements}, colonies={match.Economy.ColonyCount()}");
    }
}
