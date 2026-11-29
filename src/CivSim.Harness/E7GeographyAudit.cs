using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using CivSim.Sim.Economy;
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>
/// <c>e7-audit</c> (docs/MVP/41 §3.4, §13, §10 WP-E7-3): a read-only audit of the existing world generator for the places Industry leans on geography.
/// (1) Coal: engines, mills, rails and steamships all burn it, so how much coal a start can reach, uncontested, decides whether basins run dry inside the age.
/// (2) Iron: wrought iron and steel for rails, boilers and rifles. (3) Rail geometry: how far a line must run from a start to its coal and to the other start
/// of its pair. (4) Offshore fish banks (HNT-13 trawlers). It generates worlds with <see cref="WorldGenerator"/> and never writes them: worldgen output,
/// fingerprints and every golden are untouched. Definitions are fixed here before any result is read.
/// <code>
/// civsim-harness e7-audit [--first N] [--seeds N] [--threads N] [--csv FILE]
/// </code>
/// The report is a function of the seed range alone; <c>digest</c> hashes every per-start record.
/// </summary>
internal static class E7GeographyAudit
{
    // ---- fixed definitions ------------------------------------------------------------------------------

    /// <summary>content/registries/eras.yaml: E6 routine reach 35 and E7 routine reach 50 (a civilization past its own KEY-7 reads the E7 row); the E7 claim radius is 7.</summary>
    private const int E6Reach = 35, E7Reach = 50, ClaimRadius7 = 7;
    /// <summary>Litres in one coal tile (Discovery and later, OreLitres) and in one iron tile (6,000 x 3, the Fief reserve expansion).</summary>
    private const int CoalLitresPerTile = 6_000, IronLitresPerTile = 18_000;
    /// <summary>Seasons in the planned E7 age: 32 minutes at four seasons a minute.</summary>
    private const int AgeSeasons = 128;
    /// <summary>Civilization-wide coal burns to test the reserve against, litres a season (draft bracket: a handful of engines, then mills, kilns and gasworks, then rails and steamships).</summary>
    private static readonly int[] Burns = { 50, 100, 200, 400, 800 };
    private const int Far = 999;

    private sealed class Rec
    {
        public ulong Seed;
        public int Civ;
        public int OwnContinent;
        public int WorldCoal, WorldCoalOwnContinent, WorldIron, WorldBanks, WorldLandTiles;
        public int CoalNearest = Far, CoalNearestSame = Far, CoalWalk = -1;
        public int Coal35U, Coal50U, Coal50Same;
        public int IronNearestSame = Far, IronWalk = -1, Iron50U;
        public int MateHex = Far, MateWalk = -1;
        public int NearestWater = Far, Banks16, Banks24, Banks36;

        public int CoalLitres50U => Coal50U * CoalLitresPerTile;
        public int CoalLitres35U => Coal35U * CoalLitresPerTile;

        private List<(string Name, int Value)>? _cols;

        public List<(string Name, int Value)> Columns() => _cols ??= new List<(string, int)>
        {
            ("continent", OwnContinent), ("worldCoal", WorldCoal), ("worldCoalOwnContinent", WorldCoalOwnContinent), ("worldIron", WorldIron),
            ("worldBanks", WorldBanks), ("worldLand", WorldLandTiles),
            ("coalNearest", CoalNearest), ("coalNearestSame", CoalNearestSame), ("coalWalk", CoalWalk),
            ("coal35U", Coal35U), ("coal50U", Coal50U), ("coal50Same", Coal50Same),
            ("ironNearestSame", IronNearestSame), ("ironWalk", IronWalk), ("iron50U", Iron50U),
            ("mateHex", MateHex), ("mateWalk", MateWalk),
            ("nearestWater", NearestWater), ("banks16", Banks16), ("banks24", Banks24), ("banks36", Banks36),
        };

        public string Line()
        {
            var sb = new StringBuilder();
            sb.Append(Seed).Append(',').Append(Civ);
            foreach ((string _, int v) in Columns()) sb.Append(',').Append(v.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static string Header(Rec any) => "seed,civ," + string.Join(',', any.Columns().Select(c => c.Name));
    }

    // ---- driver -----------------------------------------------------------------------------------------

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
                    Console.Error.WriteLine("usage: civsim-harness e7-audit [--first N] [--seeds N] [--threads N] [--csv FILE]");
                    return 2;
            }
        }
        Console.Write(AuditRange(first, seeds, threads, csv, n => Console.Error.WriteLine($"audited {n:N0}/{seeds:N0} seeds")));
        return 0;
    }

    /// <summary>The whole report for a seed range. A pure function of the range: thread count and timing cannot change a byte of it.</summary>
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
        foreach (Rec[] w in worlds) all.AddRange(w);

        var digestInput = new StringBuilder();
        foreach (Rec r in all) digestInput.Append(r.Line()).Append('\n');
        using var sha = SHA256.Create();
        string digest = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(digestInput.ToString()))).ToLowerInvariant();
        if (csv is not null) File.WriteAllText(csv, Rec.Header(all[0]) + "\n" + digestInput);
        return Report(first, seeds, all, worlds, digest);
    }

    /// <summary>Per-start counters for a seed range (exposed so tests can check consistency without parsing the report).</summary>
    internal static IReadOnlyList<IReadOnlyList<(string Name, int Value)>> Counters(ulong first, int seeds, int threads)
    {
        var list = new List<IReadOnlyList<(string, int)>>();
        var worlds = new Rec[seeds][];
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) }, i => worlds[i] = AuditWorld(first + (ulong)i));
        foreach (Rec[] w in worlds) foreach (Rec r in w) list.Add(r.Columns());
        return list;
    }

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"{args[i - 1]} needs a value.");
        return args[i];
    }

    // ---- per-world measurement --------------------------------------------------------------------------

    private static Rec[] AuditWorld(ulong seed)
    {
        GeneratedWorld world = WorldGenerator.Generate(seed);
        int w = world.Width, h = world.Height;
        WorldTile[] tiles = world.Tiles.ToArray();
        WorldEconomyInput econ = WorldEconomyInput.FromGeneratedWorld(world);
        int[] starts = new int[world.Starts.Length];
        for (int c = 0; c < starts.Length; c++) starts[c] = world.Starts[c].Tile;

        var coal = new List<int>();
        var iron = new List<int>();
        var water = new List<int>();
        var banks = new List<int>();
        int land = 0;
        for (int t = 0; t < tiles.Length; t++)
        {
            WorldTile tile = tiles[t];
            if (tile.IsLand)
            {
                land++;
                if (tile.Deposit == DepositKind.Coal) coal.Add(t);
                if (tile.Deposit == DepositKind.Iron) iron.Add(t);
            }
            else
            {
                water.Add(t);
                // An offshore bank: a water tile with no fish of its own, where a Discovery or Industry match grows one (LivingEconomyModel.Fleet).
                if (econ.Tile(t).FishGrowthPerYear <= Fix64Zero) banks.Add(t);
            }
        }

        bool[] passable = HexGrid.BuildWalkingPassability(tiles, w, h);
        var recs = new Rec[starts.Length];
        for (int c = 0; c < starts.Length; c++)
        {
            int s = starts[c];
            int own = tiles[s].Continent;
            int[] walk = HexGrid.WalkingDistancesFrom(w, h, passable, s);
            var r = new Rec { Seed = seed, Civ = c, OwnContinent = own, WorldCoal = coal.Count, WorldIron = iron.Count, WorldBanks = banks.Count, WorldLandTiles = land };
            foreach (int t in coal)
            {
                int d = HexGrid.Distance(s, t, w);
                bool same = tiles[t].Continent == own;
                r.CoalNearest = Math.Min(r.CoalNearest, d);
                if (same)
                {
                    r.WorldCoalOwnContinent++;
                    r.CoalNearestSame = Math.Min(r.CoalNearestSame, d);
                    if (walk[t] != int.MaxValue && (r.CoalWalk < 0 || walk[t] < r.CoalWalk)) r.CoalWalk = walk[t];
                    if (d <= E7Reach) r.Coal50Same++;
                }
                if (same && d <= E6Reach && Uncontested(s, d, t, starts, w)) r.Coal35U++;
                if (same && d <= E7Reach && Uncontested(s, d, t, starts, w)) r.Coal50U++;
            }
            foreach (int t in iron)
            {
                int d = HexGrid.Distance(s, t, w);
                if (tiles[t].Continent != own) continue;
                r.IronNearestSame = Math.Min(r.IronNearestSame, d);
                if (walk[t] != int.MaxValue && (r.IronWalk < 0 || walk[t] < r.IronWalk)) r.IronWalk = walk[t];
                if (d <= E7Reach && Uncontested(s, d, t, starts, w)) r.Iron50U++;
            }
            int mate = c ^ 1;
            r.MateHex = HexGrid.Distance(s, starts[mate], w);
            r.MateWalk = walk[starts[mate]] == int.MaxValue ? -1 : walk[starts[mate]];
            foreach (int t in water) r.NearestWater = Math.Min(r.NearestWater, HexGrid.Distance(s, t, w));
            foreach (int t in banks)
            {
                int d = HexGrid.Distance(s, t, w);
                if (d <= 16) r.Banks16++;
                if (d <= 24) r.Banks24++;
                if (d <= 36) r.Banks36++;
            }
            recs[c] = r;
        }
        return recs;
    }

    private static readonly CivSim.Sim.Numerics.Fix64 Fix64Zero = CivSim.Sim.Numerics.Fix64.Zero;

    /// <summary>True when the tile is strictly nearer <paramref name="own"/> than any other start (ties belong to no one).</summary>
    private static bool Uncontested(int own, int distance, int tile, int[] starts, int width)
    {
        foreach (int other in starts)
        {
            if (other == own) continue;
            if (HexGrid.Distance(other, tile, width) <= distance) return false;
        }
        return true;
    }

    // ---- report -----------------------------------------------------------------------------------------

    private static string Report(ulong first, int seeds, List<Rec> all, Rec[][] worlds, string digest)
    {
        var o = new StringBuilder();
        void L(string text = "") => o.Append(text).Append('\n');
        string I(int v) => v.ToString("N0", CultureInfo.InvariantCulture);
        string P(Func<Rec, bool> pick, List<Rec>? group = null) { var g = group ?? all; int k = g.Count(pick); return $"{Pct(k, g.Count)} ({I(k)}/{I(g.Count)})"; }

        L($"e7-audit seeds {first}..{first + (ulong)seeds - 1} ({I(seeds)} worlds, {I(all.Count)} starts)");
        L($"digest {digest}");
        L();
        L("== 1. Denominators and definitions ==");
        L($"worlds {I(seeds)}; starts {I(all.Count)}. Static starts only: each start is a lone settlement at its start tile; no expansion, no rivals' growth, no daughter villages.");
        L($"coal tile = a land tile whose Deposit is Coal, {I(CoalLitresPerTile)} litres (OreLitres, Discovery and later); iron tile = Deposit Iron, {I(IronLitresPerTile)} litres (6,000 x 3, the Fief reserve expansion).");
        L($"reach: E6 routine reach {E6Reach}; E7 routine reach {E7Reach} (a civilization past its own KEY-7); claim radius {ClaimRadius7} at E7. Hex distance, as the sim measures it.");
        L("uncontested = same continent and strictly nearer this start than any other start. Walk = land tiles on the least-step passable path (a strait is not crossed).");
        L($"age = {AgeSeasons} seasons (32 minutes). Burn brackets are civilization-wide litres of coal a season, draft: {string.Join(", ", Burns)}.");
        L();

        L("== 2. World truth per world ==");
        L($"coal tiles on the map: {Dist(Each(worlds, x => x[0].WorldCoal))}");
        L($"iron tiles on the map: {Dist(Each(worlds, x => x[0].WorldIron))}");
        L($"offshore bank tiles on the map: {Dist(Each(worlds, x => x[0].WorldBanks))}");
        L($"land tiles on the map: {Dist(Each(worlds, x => x[0].WorldLandTiles))}");
        L($"worlds with no coal at all: {Pct(Each(worlds, x => x[0].WorldCoal).Count(v => v == 0), seeds)}; no iron: {Pct(Each(worlds, x => x[0].WorldIron).Count(v => v == 0), seeds)}");
        L();

        L("== 3. COAL reserve a start can reach (N-T2: does a basin run dry inside the age?) ==");
        L($"nearest coal tile, own continent (hex): {Dist(all.ConvertAll(r => r.CoalNearestSame))}");
        L($"cumulative share of starts with own-continent coal within: {Cdf(all, r => r.CoalNearestSame, 8, 16, 25, 35, 50, 70)}");
        L($"coal tiles uncontested within {E6Reach}: {Dist(all.ConvertAll(r => r.Coal35U))}");
        L($"coal tiles uncontested within {E7Reach}: {Dist(all.ConvertAll(r => r.Coal50U))}");
        L($"coal litres uncontested within {E7Reach} (x {I(CoalLitresPerTile)}): {Dist(all.ConvertAll(r => r.CoalLitres50U))}");
        L($"** NO uncontested coal within {E6Reach}: {P(r => r.Coal35U == 0)};  within {E7Reach}: {P(r => r.Coal50U == 0)}");
        L($"   same continent, contested or not, within {E7Reach}: none for {P(r => r.Coal50Same == 0)}");
        L($"   no coal on the start's own continent at all: {P(r => r.CoalNearestSame == Far)}");
        L("seasons of cover (reserve litres uncontested within " + E7Reach + " divided by the burn) against the " + AgeSeasons + "-season age; share of starts whose reserve runs out before the age ends:");
        foreach (int burn in Burns)
        {
            int need = burn * AgeSeasons;
            L($"  burn {burn,4} L/season (needs {I(need)} L over the age): short for {P(r => r.CoalLitres50U < need)}");
        }
        L("(A start short at a bracket must trade, import over a contested border, take a rival's seam, or stay a coal-poor Industry civilization: N-T2 asks that it still reaches KEY-8.)");
        L();

        L("== 4. IRON for wrought iron, steel, rails and rifles ==");
        L($"nearest iron tile, own continent (hex): {Dist(all.ConvertAll(r => r.IronNearestSame))}");
        L($"iron tiles uncontested within {E7Reach}: {Dist(all.ConvertAll(r => r.Iron50U))}");
        L($"** NO uncontested iron within {E7Reach}: {P(r => r.Iron50U == 0)}");
        L();

        L("== 5. RAIL geometry (a line is a link structure; cost grows with its length) ==");
        L($"walk steps from the start to the nearest own-continent coal tile (unreachable by land -1 excluded): {Dist(all.Where(r => r.CoalWalk >= 0).Select(r => r.CoalWalk).ToList())}");
        L($"  starts with own-continent coal but no land path to it: {P(r => r.CoalNearestSame != Far && r.CoalWalk < 0)}");
        L($"walk steps to the nearest own-continent iron tile: {Dist(all.Where(r => r.IronWalk >= 0).Select(r => r.IronWalk).ToList())}");
        L($"hex distance to the other start of the pair (mate): {Dist(all.ConvertAll(r => r.MateHex))}");
        L($"  walk steps to the mate (-1 = other continent or no land path excluded): {Dist(all.Where(r => r.MateWalk >= 0).Select(r => r.MateWalk).ToList())}");
        L($"  starts with no land path to their mate: {P(r => r.MateWalk < 0)}");
        L($"cumulative share of starts whose coal is within walking distance: {Cdf(all.Where(r => r.CoalWalk >= 0).ToList(), r => r.CoalWalk, 10, 20, 30, 40, 60)}");
        L();

        L("== 6. OFFSHORE banks (HNT-13 trawlers) ==");
        L($"nearest water tile (hex): {Dist(all.ConvertAll(r => r.NearestWater))}");
        L($"bank tiles within 16 / 24 / 36 hex of the start: {Dist(all.ConvertAll(r => r.Banks16))} | {Dist(all.ConvertAll(r => r.Banks24))} | {Dist(all.ConvertAll(r => r.Banks36))}");
        L($"** NO bank within 24 hex of the start: {P(r => r.Banks24 == 0)}; within 36: {P(r => r.Banks36 == 0)}");
        L("A bank regrows 4.8 a year to a cap of 7.2 (LivingEconomyModel.Fleet); a bank tile's sustainable yield is its growth, so trawlers at x3 take it down in months. Whether fishing out matters is a live question, not a geography one.");
        L();
        L("Not measured here (needs live matches): when a Dominion share first becomes reachable; which E7 era rows post-KEY-7 Discovery rivals already read. See the WP-E7-3 report.");
        return o.ToString();
    }

    private static List<int> Each(Rec[][] worlds, Func<Rec[], int> f) => worlds.Select(f).ToList();
    private static string Pct(int k, int n) => n == 0 ? "n/a" : (100.0 * k / n).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string Dist(List<int> v)
    {
        if (v.Count == 0) return "n/a";
        var s = v.OrderBy(x => x).ToList();
        int At(double q) => s[Math.Min(s.Count - 1, (int)(q * s.Count))];
        return $"min {s[0]:N0} p10 {At(0.1):N0} p25 {At(0.25):N0} median {At(0.5):N0} p75 {At(0.75):N0} p90 {At(0.9):N0} max {s[^1]:N0}";
    }

    private static string Cdf(List<Rec> group, Func<Rec, int> f, params int[] cuts)
        => string.Join(", ", cuts.Select(c => $"<={c}: {Pct(group.Count(x => f(x) <= c), group.Count)}"));
}
