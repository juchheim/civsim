using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>
/// <c>e8-audit</c> (docs/MVP/42 §3.4, §9 M-T2, §11 WP-E8-3): a read-only geography audit for Modern and the Apex prerequisites.
/// It reports oil-seep and deposit reach, bauxite reach, river sites for dams, and the amount of continental land/coast that can
/// support five sites spaced at least 15 hexes apart. It generates worlds without changing worldgen or its fingerprints.
/// Oil transport, ownership growth, and actual uplink construction are not simulated here; the reach and spacing measures are
/// fixed geography inputs for those later systems.
/// <code>civsim-harness e8-audit [--first N] [--seeds N] [--threads N] [--csv FILE]</code>
/// The report is a function of the seed range alone; <c>digest</c> hashes every per-start record.
/// </summary>
internal static class E8GeographyAudit
{
    private const int E8Reach = 80;
    private const int OilOwnedReach = 4;
    private const int OilSeepPairReach = 10;
    private const int UplinkSpacing = 15;
    private const int Far = 999;

    private sealed class Rec
    {
        public ulong Seed;
        public int Civ, Continent;
        public int WorldOil, WorldOilSeeps, WorldBauxite, WorldRivers, WorldLand;
        public int OilSeepsReach, OilDepositsReach, OilDepositsSameReach;
        public int OilPairedFieldsOwnedReach;
        public int OilNearest = Far, OilNearestSame = Far;
        public int BauxiteReach, BauxiteNearest = Far;
        public int RiverSitesReach, RiverNearest = Far;
        public int ContinentLand, ContinentCoast, SpacedLandSites, SpacedCoastSites;

        public int[] Values() => new[]
        {
            Continent, WorldOil, WorldOilSeeps, WorldBauxite, WorldRivers, WorldLand,
            OilSeepsReach, OilDepositsReach, OilDepositsSameReach, OilPairedFieldsOwnedReach, OilNearest, OilNearestSame,
            BauxiteReach, BauxiteNearest, RiverSitesReach, RiverNearest,
            ContinentLand, ContinentCoast, SpacedLandSites, SpacedCoastSites
        };

        public string Line() => Seed.ToString(CultureInfo.InvariantCulture) + "," + Civ.ToString(CultureInfo.InvariantCulture) + "," +
            string.Join(',', Values().Select(v => v.ToString(CultureInfo.InvariantCulture)));

        public const string Header = "seed,civ,continent,worldOil,worldOilSeeps,worldBauxite,worldRivers,worldLand," +
            "oilSeepsReach,oilDepositsReach,oilDepositsSameReach,oilPairedFieldsOwnedReach,oilNearest,oilNearestSame,bauxiteReach,bauxiteNearest," +
            "riverSitesReach,riverNearest,continentLand,continentCoast,spacedLandSites,spacedCoastSites";
    }

    public static int Run(string[] args)
    {
        ulong first = 1;
        int seeds = 10_000;
        int threads = Math.Max(1, Environment.ProcessorCount - 1);
        string? csv = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--first":
                case "--seed": first = ulong.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seeds": seeds = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--threads": threads = Math.Max(1, int.Parse(Next(args, ref i), CultureInfo.InvariantCulture)); break;
                case "--csv": csv = Next(args, ref i); break;
                default:
                    Console.Error.WriteLine("usage: civsim-harness e8-audit [--first N] [--seeds N] [--threads N] [--csv FILE]");
                    return 2;
            }
        }
        Console.Write(AuditRange(first, seeds, threads, csv, n => Console.Error.WriteLine($"audited {n:N0}/{seeds:N0} seeds")));
        return 0;
    }

    internal static string AuditRange(ulong first, int seeds, int threads, string? csv = null, Action<int>? progress = null)
    {
        if (seeds < 1) throw new ArgumentOutOfRangeException(nameof(seeds), "Audit count must be positive.");
        _ = checked(first + (ulong)(seeds - 1));
        var worlds = new Rec[seeds][];
        int done = 0;
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) }, i =>
        {
            worlds[i] = AuditWorld(first + (ulong)i);
            int n = System.Threading.Interlocked.Increment(ref done);
            if (n % 250 == 0) progress?.Invoke(n);
        });

        var all = new List<Rec>(seeds * 4);
        var digestInput = new StringBuilder();
        foreach (Rec[] world in worlds)
        foreach (Rec record in world)
        {
            all.Add(record);
            digestInput.Append(record.Line()).Append('\n');
        }
        using var sha = SHA256.Create();
        string digest = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(digestInput.ToString()))).ToLowerInvariant();
        if (csv is not null) File.WriteAllText(csv, Rec.Header + "\n" + digestInput);
        return Report(first, seeds, all, worlds, digest);
    }

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"{args[i - 1]} needs a value.");
        return args[i];
    }

    private static Rec[] AuditWorld(ulong seed)
    {
        GeneratedWorld world = WorldGenerator.Generate(seed);
        WorldTile[] tiles = world.Tiles.ToArray();
        int width = world.Width;
        var starts = new int[world.Starts.Length];
        for (int civ = 0; civ < starts.Length; civ++) starts[civ] = world.Starts[civ].Tile;
        int worldOil = 0, worldSeeps = 0, worldBauxite = 0, worldRivers = 0, worldLand = 0;
        var depthThreeOilFields = new List<int>();
        var barrenOilSeeps = new List<int>();
        for (int tile = 0; tile < tiles.Length; tile++)
        {
            WorldTile t = tiles[tile];
            if (!t.IsLand) continue;
            worldLand++;
            if (t.Deposit == DepositKind.Oil)
            {
                worldOil++;
                if (t.DepositDepth == 3) depthThreeOilFields.Add(tile);
            }
            if (t.Deposit == DepositKind.Bauxite) worldBauxite++;
            if (t.SurfaceEvidence == SurfaceEvidence.OilSeep) worldSeeps++;
            if (t.SurfaceEvidence == SurfaceEvidence.OilSeep && t.Deposit == DepositKind.None) barrenOilSeeps.Add(tile);
            if ((t.Flags & TileFlags.River) != 0) worldRivers++;
        }

        var recs = new Rec[starts.Length];
        for (int civ = 0; civ < starts.Length; civ++)
        {
            int start = starts[civ];
            int continent = tiles[start].Continent;
            var r = new Rec
            {
                Seed = seed, Civ = civ, Continent = continent,
                WorldOil = worldOil, WorldOilSeeps = worldSeeps, WorldBauxite = worldBauxite,
                WorldRivers = worldRivers, WorldLand = worldLand
            };
            var landSites = new List<int>();
            var coastSites = new List<int>();
            for (int tile = 0; tile < tiles.Length; tile++)
            {
                WorldTile t = tiles[tile];
                if (!t.IsLand || t.Continent != continent) continue;
                landSites.Add(tile);
                if ((t.Flags & TileFlags.CoastAdjacent) != 0) coastSites.Add(tile);
                int distance = HexGrid.Distance(start, tile, width);
                if (t.SurfaceEvidence == SurfaceEvidence.OilSeep)
                {
                    r.OilNearest = Math.Min(r.OilNearest, distance);
                    if (distance <= E8Reach) r.OilSeepsReach++;
                }
                if (t.Deposit == DepositKind.Oil)
                {
                    r.OilNearestSame = Math.Min(r.OilNearestSame, distance);
                    if (distance <= E8Reach) r.OilDepositsSameReach++;
                }
                else if (t.Deposit == DepositKind.Bauxite)
                {
                    r.BauxiteNearest = Math.Min(r.BauxiteNearest, distance);
                    if (distance <= E8Reach) r.BauxiteReach++;
                }
                if ((t.Flags & TileFlags.River) != 0)
                {
                    r.RiverNearest = Math.Min(r.RiverNearest, distance);
                    if (distance <= E8Reach) r.RiverSitesReach++;
                }
            }
            foreach (int oilTile in depthThreeOilFields)
            {
                int startDistance = HexGrid.Distance(start, oilTile, width);
                if (startDistance <= SettlementCoreRules.CoreRadius || startDistance > OilOwnedReach) continue;
                if (barrenOilSeeps.Any(seepTile =>
                        HexGrid.Distance(oilTile, seepTile, width) is > 0 and <= OilSeepPairReach))
                    r.OilPairedFieldsOwnedReach++;
            }
            // Include all deposits within range, even if they lie across a continent boundary; same-continent counts remain separate.
            for (int tile = 0; tile < tiles.Length; tile++)
                if (tiles[tile].IsLand && tiles[tile].Deposit == DepositKind.Oil && HexGrid.Distance(start, tile, width) <= E8Reach)
                    r.OilDepositsReach++;

            r.ContinentLand = landSites.Count;
            r.ContinentCoast = coastSites.Count;
            r.SpacedLandSites = GreedySpacedSites(landSites, width, start);
            r.SpacedCoastSites = GreedySpacedSites(coastSites, width, start);
            recs[civ] = r;
        }
        return recs;
    }

    /// <summary>One representative per 15-tile grid cell, then deterministic farthest-point packing. This is a valid lower bound, not a maximum independent set.</summary>
    private static int GreedySpacedSites(List<int> candidates, int width, int start)
    {
        if (candidates.Count == 0) return 0;
        const int sampleCell = 15;
        var representatives = new Dictionary<int, (int Tile, int Score)>();
        foreach (int tile in candidates)
        {
            int x = tile % width, y = tile / width;
            int cellX = x / sampleCell, cellY = y / sampleCell;
            int centerX = cellX * sampleCell + sampleCell / 2;
            int centerY = cellY * sampleCell + sampleCell / 2;
            int dx = Math.Abs(x - centerX), dy = Math.Abs(y - centerY);
            int score = dx * dx + dy * dy;
            int key = cellY * ((width + sampleCell - 1) / sampleCell) + cellX;
            if (!representatives.TryGetValue(key, out var current) || score < current.Score || (score == current.Score && tile < current.Tile))
                representatives[key] = (tile, score);
        }
        candidates = representatives.Values.Select(value => value.Tile).OrderBy(tile => tile).ToList();
        var chosen = new List<int>();
        int first = candidates.OrderBy(t => HexGrid.Distance(start, t, width)).ThenBy(t => t).First();
        chosen.Add(first);
        while (true)
        {
            int best = -1, bestDistance = -1;
            foreach (int candidate in candidates)
            {
                int nearest = chosen.Min(site => HexGrid.Distance(site, candidate, width));
                if (nearest > bestDistance || (nearest == bestDistance && (best < 0 || candidate < best)))
                { best = candidate; bestDistance = nearest; }
            }
            if (best < 0 || bestDistance < UplinkSpacing) break;
            chosen.Add(best);
        }
        return chosen.Count;
    }

    private static string Report(ulong first, int seeds, List<Rec> all, Rec[][] worlds, string digest)
    {
        string I(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        string P(int count, int total) => total == 0 ? "n/a" : (100.0 * count / total).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        string Dist(IEnumerable<int> values)
        {
            var sorted = values.OrderBy(v => v).ToArray();
            if (sorted.Length == 0) return "n/a";
            int At(double q) => sorted[Math.Min(sorted.Length - 1, (int)(q * sorted.Length))];
            return $"min {sorted[0]:N0} p10 {At(.1):N0} median {At(.5):N0} p90 {At(.9):N0} max {sorted[^1]:N0}";
        }
        string Has(Func<Rec, bool> test) => P(all.Count(test), all.Count);
        var o = new StringBuilder();
        void L(string line = "") => o.Append(line).Append('\n');
        L($"e8-audit seeds {first}..{first + (ulong)seeds - 1} ({I(seeds)} worlds, {I(all.Count)} starts)");
        L($"digest {digest}");
        L($"Definitions: static start, hex distance, same-continent resources; E8 reach {E8Reach}; uplink spacing {UplinkSpacing}.");
        L("Spacing samples one representative per 15-tile grid cell, then uses deterministic farthest-point packing; it is a valid lower bound, not a maximum.");
        L("This is geography only: it does not simulate oil discovery through play, drilling, transport, territory growth, or actual construction.");
        L();
        L("== Oil and bauxite reach ==");
        L($"world oil deposits / oil-seep clues / bauxite deposits: {Dist(worlds.Select(w => w[0].WorldOil))} / {Dist(worlds.Select(w => w[0].WorldOilSeeps))} / {Dist(worlds.Select(w => w[0].WorldBauxite))}");
        L($"starts with an oil-seep clue on own continent within reach: {Has(r => r.OilSeepsReach > 0)}");
        L($"starts with an oil deposit on own continent within reach: {Has(r => r.OilDepositsSameReach > 0)}");
        L($"starts with any oil deposit within reach (including another continent): {Has(r => r.OilDepositsReach > 0)}");
        L($"starts with a depth-three oil field within owned reach, paired with a barren seep within {OilSeepPairReach} hexes: {Has(r => r.OilPairedFieldsOwnedReach > 0)}");
        L($"paired depth-three oil fields within owned reach per start: {Dist(all.Select(r => r.OilPairedFieldsOwnedReach))}");
        L($"nearest oil-seep clue on own continent (hex): {Dist(all.Select(r => r.OilNearest))}");
        L($"nearest oil deposit on own continent (hex): {Dist(all.Select(r => r.OilNearestSame))}");
        L($"starts with bauxite on own continent within reach: {Has(r => r.BauxiteReach > 0)}");
        L($"nearest bauxite on own continent (hex): {Dist(all.Select(r => r.BauxiteNearest))}");
        L();
        L("== Dams and uplink geography ==");
        L($"starts with a river tile on own continent within reach: {Has(r => r.RiverSitesReach > 0)}");
        L($"river tiles on own continent within reach: {Dist(all.Select(r => r.RiverSitesReach))}; nearest river tile: {Dist(all.Select(r => r.RiverNearest))}");
        L($"land / coast-adjacent tiles on own continent: {Dist(all.Select(r => r.ContinentLand))} / {Dist(all.Select(r => r.ContinentCoast))}");
        L($"greedy 15-spaced land / coastal sites on own continent: {Dist(all.Select(r => r.SpacedLandSites))} / {Dist(all.Select(r => r.SpacedCoastSites))}");
        L($"starts with at least five spaced land sites: {Has(r => r.SpacedLandSites >= 5)}; at least five spaced coastal sites: {Has(r => r.SpacedCoastSites >= 5)}");
        return o.ToString();
    }
}
