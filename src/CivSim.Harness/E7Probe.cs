using System;
using System.Collections.Generic;
using System.Globalization;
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
/// <c>e7-probe</c> (docs/MVP/41 §3.4, §6, §10 WP-E7-3): the live half of the E7 audit. Plays whole Industry-mode matches with the stock AI (the same four archetypes and
/// Warlord rivals as <c>discovery-match</c>) and reads, once a season and without writing anything: (1) how big the largest civilization's share of habitable land gets and
/// when it first reaches 25%, one third, 40% and 50%, when a Dominion clock first starts, and whether anyone wins by Dominion; (2) the coal still in the ground and the coal
/// held in stores, so the burn (what leaves the ground) can be read against the reserve; (3) the season each civilization completes KEY-4 to KEY-7.
/// E7 rows are draft, so no civilization researches past KEY-7 yet; the probe therefore measures the world as the Discovery systems and the E7 era rows
/// (reach 50, claim radius 7) shape it. <code>civsim-harness e7-probe --pack FILE [--seed N] [--seeds N] [--minutes N]</code>
/// </summary>
internal static class E7Probe
{
    private static readonly EconomyArchetype[] Archetypes = { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
    private const int CoalLitresPerTile = 6_000;

    public static int Run(string[] args)
    {
        string? packPath = null;
        ulong first = 1;
        int seeds = 1, minutes = 120;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = args[++i]; break;
                case "--seed": first = ulong.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--seeds": seeds = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--minutes": minutes = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                default: Console.Error.WriteLine($"Unknown option '{args[i]}'."); return 2;
            }
        }
        if (packPath is null) { Console.Error.WriteLine("e7-probe needs --pack FILE."); return 2; }
        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        for (int n = 0; n < seeds; n++) Play(first + (ulong)n, pack, minutes);
        return 0;
    }

    private static void Play(ulong seed, ContentPack pack, int minutes)
    {
        GeneratedWorld world = WorldGenerator.Generate(seed);
        var controls = new CivControl[Archetypes.Length];
        for (int c = 0; c < controls.Length; c++) controls[c] = CivControl.Ai(Difficulty.Warlord, Archetypes[c]);
        MatchModel match = MatchModel.Create(seed, pack, world, Archetypes, controls, rules: ChapterRules.Industry);
        var runner = new SimRunner(match);
        ResearchSystem research = match.Research;
        int civs = Archetypes.Length;
        int[] keys = { research.Catalog.IndexOf("KEY-4"), research.Catalog.IndexOf("KEY-5"), research.Catalog.IndexOf("KEY-6"), research.Catalog.IndexOf("KEY-7") };
        var keySeason = new int[civs, keys.Length];
        var keyInsight = new double[civs, keys.Length]; // Insight a year (four seasons a minute, so also a minute) in the season the keystone completed
        for (int c = 0; c < civs; c++) for (int k = 0; k < keys.Length; k++) keySeason[c, k] = -1;

        // Coal in the ground, read from the economy's ore array (private; read-only through reflection) at the world's coal tiles.
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var ore = (Fix64[])typeof(LivingEconomyModel).GetField("_ore", F)!.GetValue(match.Economy)!;
        var coalTiles = new List<int>();
        for (int t = 0; t < world.Tiles.Length; t++) if (world.Tiles[t].IsLand && world.Tiles[t].Deposit == DepositKind.Coal) coalTiles.Add(t);
        double GroundCoal() { double sum = 0; foreach (int t in coalTiles) sum += ore[t].ToDoubleForDisplay(); return sum; }
        double StoredCoal() { double sum = 0; for (int s = 0; s < match.Economy.SettlementCount; s++) sum += match.Economy.CoalLitres(s).ToDoubleForDisplay(); return sum; }

        double ground0 = GroundCoal();
        int[] firstAt = { -1, -1, -1, -1 };      // shares of at least 25%, 33%, 40%, 50% (basis points 2500, 3300, 4000, 5000)
        int[] thresholds = { 2500, 3300, 4000, 5000 };
        int firstQualify = -1, peakLeader = -1, peakShare = 0, peakSeason = -1;
        long limit = minutes * 600L;
        MatchEnd end = match.EndOfMatch();
        int season = 0;
        var samples = new List<string>();
        while (runner.Tick < limit && !end.IsOver(runner.Tick))
        {
            runner.Advance(150);
            season = checked((int)(runner.Tick / 150L));
            DominionClock.Standing(match.Politics.Territory, civs, out int leader, out int share, out int runnerUp);
            for (int k = 0; k < thresholds.Length; k++) if (firstAt[k] < 0 && share >= thresholds[k]) firstAt[k] = season;
            if (firstQualify < 0 && DominionClock.Qualifies(share, runnerUp)) firstQualify = season;
            if (share > peakShare) { peakShare = share; peakLeader = leader; peakSeason = season; }
            for (int c = 0; c < civs; c++)
                for (int k = 0; k < keys.Length; k++)
                    if (keySeason[c, k] < 0 && keys[k] >= 0 && research.IsDone(c, keys[k])) { keySeason[c, k] = season; keyInsight[c, k] = research.InsightPerYear(c).ToDoubleForDisplay(); }
            if (season % 40 == 0)
                samples.Add($"s{season,4} (min {season / 4,3}) leader civ{leader} {share / 100.0,5:F1}% runner-up {runnerUp / 100.0,5:F1}% | coal ground {GroundCoal(),8:F0} L stored {StoredCoal(),7:F0} L | settlements {match.Economy.SettlementCount}");
            end = match.EndOfMatch();
        }
        double ground1 = GroundCoal();
        string Min(int s) => s < 0 ? "never" : $"min {s / 4.0:F1}";
        Console.WriteLine($"seed={seed} ticks={runner.Tick} (minute {runner.Tick / 600}) over={end.IsOver(runner.Tick)} reason={end.Reason} winner={end.Civ} final={match.ComputeChecksum():x16}");
        foreach (string line in samples) Console.WriteLine("  " + line);
        Console.WriteLine($"  largest share {peakShare / 100.0:F1}% (civ{peakLeader}) at {Min(peakSeason)}; first >=25%: {Min(firstAt[0])}, >=33%: {Min(firstAt[1])}, >=40%: {Min(firstAt[2])}, >=50%: {Min(firstAt[3])}; first qualifying (50% and 2x): {Min(firstQualify)}; Dominion clock now {(match.Dominion!.ClockSeasons)} of 20, winner {match.Dominion.Winner}");
        Console.WriteLine($"  coal: ground at start {ground0:F0} L ({coalTiles.Count} tiles x {CoalLitresPerTile:N0}), now {ground1:F0} L; mined so far {ground0 - ground1:F0} L ({(ground0 - ground1) / Math.Max(1, season):F1} L a season on average)");
        for (int c = 0; c < civs; c++)
            Console.WriteLine($"  civ{c} {Archetypes[c]}: KEY-4 {Min(keySeason[c, 0])} KEY-5 {Min(keySeason[c, 1])} KEY-6 {Min(keySeason[c, 2])} KEY-7 {Min(keySeason[c, 3])} era={research.Era(c)} insight/min at KEY-4..7 {keyInsight[c, 0]:F0} {keyInsight[c, 1]:F0} {keyInsight[c, 2]:F0} {keyInsight[c, 3]:F0} land {match.Politics.Territory.ShareBasisPoints(c) / 100.0:F1}%");
    }
}
