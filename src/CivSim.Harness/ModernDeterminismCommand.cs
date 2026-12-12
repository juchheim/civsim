using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CivSim.Sim.Ai;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>Runs the B8-03 Modern replay and snapshot-resume acceptance sample.</summary>
internal static class ModernDeterminismCommand
{
    private const int RequiredMatches = 1_000;
    private const int RequiredHorizonMinutes = 220;
    private const ulong FirstSeed = 20261211;
    private static readonly EconomyArchetype[] Archetypes =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    public static int Run(string[] args)
    {
        string? packPath = null;
        string? fingerprintOut = null, checkFingerprint = null;
        int matches = RequiredMatches, minutes = RequiredHorizonMinutes;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = Next(args, ref i); break;
                case "--matches": matches = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--minutes": minutes = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--fingerprint-out": fingerprintOut = Next(args, ref i); break;
                case "--check-fingerprint": checkFingerprint = Next(args, ref i); break;
                default: throw new ArgumentException($"Unknown option '{args[i]}'.");
            }
        }
        if (packPath is null) throw new ArgumentException("modern-determinism requires --pack FILE.");
        if (matches <= 0 || minutes <= 0) throw new ArgumentOutOfRangeException(nameof(matches), "Match count and horizon must be positive.");

        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        ResearchCatalog catalog = new(pack);
        int era8ProjectCount = 0, era8NumericCount = 0;
        foreach (ProjectDef project in catalog.Projects)
        {
            if (project.Era != 8) continue;
            era8ProjectCount++;
            if (project.Numeric) era8NumericCount++;
        }
        if (era8ProjectCount != 66 || era8NumericCount != 66)
        {
            Console.Error.WriteLine($"B8-03 FAIL: Modern determinism requires all 66 era-8 projects numeric; loaded {era8NumericCount}/{era8ProjectCount} numeric era-8 projects.");
            return 1;
        }
        long ticks = checked((long)minutes * 600);
        int workerCount = Math.Max(1, Environment.ProcessorCount - 1);
        Console.WriteLine($"B8-03 Modern determinism: {matches} matches, {minutes} minutes ({(minutes >= RequiredHorizonMinutes ? "full E8 horizon" : "diagnostic horizon")}); replay checksum verification and exact snapshot continuation; {workerCount} workers");
        var failures = new ConcurrentQueue<string>();
        int completed = 0;
        string? sampleFingerprint = null;
        var timer = Stopwatch.StartNew();
        Parallel.For(0, matches, new ParallelOptions { MaxDegreeOfParallelism = workerCount }, index =>
        {
            ulong seed = FirstSeed + (ulong)index;
            try
            {
                GeneratedWorld world = WorldGenerator.Generate(seed);
                MatchModel live = MatchModel.Create(seed, pack, world, Archetypes,
                    Array.Empty<CivControl>(), rules: ChapterRules.Modern);
                MatchModel restored = MatchModel.Create(seed, pack, world, Archetypes,
                    Array.Empty<CivControl>(), rules: ChapterRules.Modern);
                long checkpoint = Math.Max(1, ticks / 2);
                var runner = new SimRunner(live);
                runner.Advance(checkpoint);

                byte[] checkpointSnapshot = WriteSnapshot(live);
                using (var snapshot = new MemoryStream(checkpointSnapshot, writable: false))
                using (var reader = new BinaryReader(snapshot, Encoding.UTF8, leaveOpen: true))
                    restored.ReadSnapshot(reader);
                if (restored.ComputeChecksum() != runner.CurrentChecksum)
                    throw new InvalidDataException($"snapshot checksum mismatch at tick {checkpoint}");
                byte[] restoredCheckpointSnapshot = WriteSnapshot(restored);
                if (!checkpointSnapshot.AsSpan().SequenceEqual(restoredCheckpointSnapshot))
                    throw new InvalidDataException($"snapshot bytes changed after immediate restore at tick {checkpoint}");

                var resumedRunner = new SimRunner(restored, startTick: checkpoint);
                runner.Advance(ticks - checkpoint);
                resumedRunner.Advance(ticks - checkpoint);
                if (restored.ComputeChecksum() != runner.CurrentChecksum)
                    throw new InvalidDataException($"snapshot continuation mismatch at tick {ticks}");
                byte[] liveFinalSnapshot = WriteSnapshot(live);
                byte[] restoredFinalSnapshot = WriteSnapshot(restored);
                if (!liveFinalSnapshot.AsSpan().SequenceEqual(restoredFinalSnapshot))
                    throw new InvalidDataException($"snapshot bytes differ after continuation at tick {ticks}");

                MatchReplay replay = MatchReplay.FromRun(seed, pack, Archetypes, runner,
                    WorldEconomyInput.FromGeneratedWorld(world).Fingerprint, ChapterRules.Modern);
                using var replayStream = new MemoryStream();
                replay.Write(replayStream);
                byte[] replayBytes = replayStream.ToArray();
                replayStream.Position = 0;
                MatchReplay decoded = MatchReplay.Read(replayStream);
                ReplayVerification verified = decoded.Verify(pack);
                if (!verified.Ok)
                    throw new InvalidDataException($"replay mismatch at tick {verified.FirstMismatchTick}: {verified.Message}");
                if (index == 0)
                    sampleFingerprint = CreateFingerprint(pack, seed, minutes, checkpoint, runner.CurrentChecksum,
                        checkpointSnapshot, liveFinalSnapshot, replayBytes);
            }
            catch (Exception e)
            {
                failures.Enqueue($"match {index} seed {seed}: {e.GetType().Name}: {e.Message}");
            }
            int done = Interlocked.Increment(ref completed);
            if (done % 25 == 0 || done == matches)
                Console.WriteLine($"  B8-03 progress {done}/{matches}; {timer.Elapsed.TotalMinutes:F1} min elapsed");
        });
        timer.Stop();
        if (sampleFingerprint is not null)
        {
            if (fingerprintOut is not null)
                File.WriteAllText(fingerprintOut, sampleFingerprint, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (checkFingerprint is not null)
            {
                string expected = File.ReadAllText(checkFingerprint).Replace("\r\n", "\n", StringComparison.Ordinal);
                if (!StringComparer.Ordinal.Equals(expected, sampleFingerprint))
                    failures.Enqueue($"modern-v1 fingerprint differs from {checkFingerprint}");
            }
            Console.WriteLine("B8-03 modern-v1 fingerprint (match 0):");
            Console.Write(sampleFingerprint);
        }
        else if (fingerprintOut is not null || checkFingerprint is not null)
            failures.Enqueue("fingerprint sample was not produced");
        Console.WriteLine($"B8-03 result: {matches - failures.Count}/{matches} Modern matches passed; elapsed {timer.Elapsed:hh\\:mm\\:ss}");
        foreach (string failure in failures) Console.WriteLine("  FAIL " + failure);
        if (!failures.IsEmpty)
        {
            Console.WriteLine("B8-03 replay/snapshot sample FAIL");
            return 1;
        }
        if (matches != RequiredMatches || minutes < RequiredHorizonMinutes)
        {
            Console.WriteLine($"B8-03 DIAGNOSTIC: acceptance requires {RequiredMatches} matches and at least {RequiredHorizonMinutes} minutes");
            return 2;
        }
        Console.WriteLine("B8-03 replay/snapshot sample PASS");
        return 0;
    }

    private static string Next(string[] args, ref int index)
    {
        if (++index >= args.Length) throw new ArgumentException("Missing option value.");
        return args[index];
    }

    private static byte[] WriteSnapshot(MatchModel model)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true)) model.WriteSnapshot(writer);
        return stream.ToArray();
    }

    private static string CreateFingerprint(ContentPack pack, ulong seed, int minutes, long checkpoint,
        ulong finalChecksum, byte[] checkpointSnapshot, byte[] finalSnapshot, byte[] replay)
    {
        static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        return string.Join('\n',
            "format=CivSim.ModernDeterminism.v1",
            $"horizon_scope={(minutes >= RequiredHorizonMinutes ? "modern-e8-full-horizon" : "diagnostic")}",
            $"content_sha256={Convert.ToHexString(pack.Hash).ToLowerInvariant()}",
            "era8_numeric=66/66",
            $"seed={seed.ToString(CultureInfo.InvariantCulture)}",
            $"minutes={minutes.ToString(CultureInfo.InvariantCulture)}",
            $"checkpoint_tick={checkpoint.ToString(CultureInfo.InvariantCulture)}",
            $"final_tick={(checked((long)minutes * 600)).ToString(CultureInfo.InvariantCulture)}",
            $"final_checksum={finalChecksum:x16}",
            $"checkpoint_snapshot_sha256={Hash(checkpointSnapshot)}",
            $"final_snapshot_sha256={Hash(finalSnapshot)}",
            $"replay_sha256={Hash(replay)}",
            string.Empty);
    }
}
