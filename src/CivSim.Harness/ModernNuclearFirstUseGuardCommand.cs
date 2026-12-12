using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using CivSim.Sim.Ai;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>Focused M-T11 check of the Strategist's known second-strike-holder first-use guard.</summary>
internal static class ModernNuclearFirstUseGuardCommand
{
    private const int CivCount = 4;
    private const int Attacker = 0;
    private const int Defender = 1;
    private const int Capital = 0;
    private const int OtherTown = 1;
    private const int EnemyOrigin = 10;

    private readonly record struct Outcome(bool Ordered, int Target, string Reason);

    public static int Run(string[] args)
    {
        string? packPath = null;
        ulong seed = 20261219;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = Next(args, ref i); break;
                case "--seed": seed = ulong.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                default: throw new ArgumentException($"Unknown modern-nuclear-first-use-guard option '{args[i]}'.");
            }
        }
        if (packPath is null) throw new ArgumentException("modern-nuclear-first-use-guard requires --pack FILE.");

        ContentPack pack = ContentPack.Load(System.IO.File.ReadAllBytes(packPath));
        ResearchCatalog catalog = new(pack);
        int def14 = Required(catalog, "DEF-14");
        int war15 = Required(catalog, "WAR-15");
        int war16 = Required(catalog, "WAR-16");
        int inq17 = Required(catalog, "INQ-17");

        Outcome knownHolderNotEliminated = Evaluate(pack, catalog, seed, def14, war15, war16, inq17,
            knowsSecondStrike: true, lastSettlement: false);
        Outcome noKnownSecondStrike = Evaluate(pack, catalog, seed, def14, war15, war16, inq17,
            knowsSecondStrike: false, lastSettlement: false);
        Outcome knownHolderAtElimination = Evaluate(pack, catalog, seed, def14, war15, war16, inq17,
            knowsSecondStrike: true, lastSettlement: true);

        bool passed = !knownHolderNotEliminated.Ordered && noKnownSecondStrike.Ordered && knownHolderAtElimination.Ordered;
        Console.WriteLine($"M-T11 nuclear first-use guard: {(passed ? "PASS" : "FAIL")} seed={seed} " +
            $"knownSecondStrike/nonElimination={knownHolderNotEliminated.Ordered} " +
            $"unknownSecondStrike/nonElimination={noKnownSecondStrike.Ordered} " +
            $"knownSecondStrike/elimination={knownHolderAtElimination.Ordered}");
        Console.WriteLine($"  known-holder guard: ordered={knownHolderNotEliminated.Ordered} reason={knownHolderNotEliminated.Reason}");
        Console.WriteLine($"  no-known-holder control: ordered={noKnownSecondStrike.Ordered} target={noKnownSecondStrike.Target} reason={noKnownSecondStrike.Reason}");
        Console.WriteLine($"  elimination exception: ordered={knownHolderAtElimination.Ordered} target={knownHolderAtElimination.Target} reason={knownHolderAtElimination.Reason}");
        return passed ? 0 : 1;
    }

    private static Outcome Evaluate(ContentPack pack, ResearchCatalog catalog, ulong seed, int def14, int war15,
        int war16, int inq17, bool knowsSecondStrike, bool lastSettlement)
    {
        const int season = 24;
        var world = WorldGenerator.Generate(seed);
        var belief = new Belief(Attacker, CivCount, catalog.Count,
            new MapKnowledge(world.Tiles.ToArray(), world.Width, world.Height));
        belief.Season = season;
        RivalBelief rival = belief.Rivals[Defender];
        rival.Aware = true;
        rival.Contacted = true;
        rival.LastSeenSeason = season;
        rival.AtWar = true;
        rival.ProjectBelieved[war15] = true;
        if (knowsSecondStrike) rival.ProjectBelieved[def14] = true;
        rival.Settlements.Add(new BeliefSettlement
        {
            Settlement = EnemyOrigin,
            Tile = 2,
            LastSeenSeason = season,
            FirstSeenSeason = 0,
            PopulationEstimate = 100,
            FightersEstimate = 40,
        });
        belief.IncomingParties.Add(new IncomingParty
        {
            Civ = Defender,
            Kind = ExpeditionKind.Assault,
            FromSettlement = EnemyOrigin,
            TargetSettlement = Capital,
            ArriveSeason = season,
            PartySize = 17,
        });

        var own = new OwnView
        {
            Civ = Attacker,
            Era = 8,
            Season = season,
            Population = lastSettlement ? 100 : 200,
            Legacy = Fix64.One,
            ModernNuclearWarheads = Fix64.One,
            ModernNuclearLegacyFactor = Fix64.One,
            ModernNuclearLegacyFactorAfterFirstUse = Fix64.FromRatio(85, 100),
            ModernNuclearRocketSettlement = Capital,
        };
        own.Settlements.Add(new OwnSettlement
        {
            Index = Capital,
            Tile = 0,
            Population = 100,
            IsCapital = true,
            DefendingStrength = Fix64.FromInt(35),
            Defenses = new Defenses(false, false, false, false, false, false, false, false, false, false,
                Trenches: true),
        });
        own.Settlements.Add(new OwnSettlement
        {
            Index = OtherTown,
            Tile = 1,
            Population = lastSettlement ? 0 : 100,
        });
        own.Others = new PairView[CivCount];
        for (int civ = 0; civ < CivCount; civ++) own.Others[civ] = new PairView { Civ = civ };
        own.Others[Defender].AtWar = true;

        var log = new AiLog();
        var view = new StrategistView
        {
            Civ = Attacker,
            Season = season,
            Tick = season * ResearchSystem.SeasonTicks,
            MatchSeed = seed,
            Spec = new AiSpec(Difficulty.Warlord, EconomyArchetype.Warlord),
            Profile = DifficultyProfile.From(pack, Difficulty.Warlord),
            Own = own,
            Belief = belief,
            Intent = new StrategicIntent(),
            Catalog = catalog,
            ModernChapter = true,
            OwnDone = project => project == war16 || project == inq17,
            Log = log,
        };
        var read = new SeasonRead(view, CivCount) { LifeLegacy = Fix64.FromInt(10) };
        var actions = new Recorder();
        MethodInfo policy = typeof(Strategist).GetMethod("DecideModernNuclearFirstUse",
            BindingFlags.NonPublic | BindingFlags.Static) ??
            throw new MissingMethodException(typeof(Strategist).FullName, "DecideModernNuclearFirstUse");
        Type memoryType = typeof(Strategist).Assembly.GetType("CivSim.Sim.Ai.RivalMemory") ??
            throw new TypeLoadException("Could not load Strategist rival memory type.");
        Array memory = Array.CreateInstance(memoryType, CivCount);
        for (int civ = 0; civ < CivCount; civ++)
            memory.SetValue(Activator.CreateInstance(memoryType, nonPublic: true), civ);
        policy.Invoke(null, new object[] { view, read, actions, memory });
        AiDecision note = default;
        foreach (AiDecision entry in log.Entries)
            if (entry.Kind == "NuclearFirstUse") { note = entry; break; }
        return new Outcome(actions.TargetSettlement >= 0, actions.TargetSettlement, note.Reason ?? "no nuclear first-use decision");
    }

    private static int Required(ResearchCatalog catalog, string id)
    {
        int index = catalog.IndexOf(id);
        return index >= 0 ? index : throw new InvalidDataException($"Content pack is missing {id}.");
    }

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"Missing value after {args[i - 1]}.");
        return args[i];
    }

    private sealed class Recorder : IStrategistActions
    {
        public int TargetSettlement { get; private set; } = -1;
        public bool Gift(int toCiv) => false;
        public bool Barter(int withCiv) => false;
        public bool Raid(int targetSettlement, int partySize) => false;
        public bool Assault(int targetSettlement) => false;
        public bool DeclareWar(int civ) => false;
        public bool MakePeace(int civ) => false;
        public bool Ally(int civ) => false;
        public bool NuclearStrike(int targetSettlement, int launchSettlement, NuclearDelivery delivery)
        {
            TargetSettlement = targetSettlement;
            return true;
        }
        public bool SetPosture(Posture posture) => false;
        public bool PlaceBeacon(int tile) => false;
        public void RemoveBeacon(int index) { }
    }
}
