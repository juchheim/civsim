using System;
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
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>Reproducible live-territory M-T6 check for the three-projector pressure cap and ownership invariant.</summary>
internal static class ModernSoftClaimCommand
{
    private const ulong DefaultSeed = 20261207;
    private static readonly EconomyArchetype[] Archetypes =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    public static int Run(string[] args)
    {
        string? packPath = null;
        ulong seed = DefaultSeed;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = Next(args, ref i); break;
                case "--seed": seed = ulong.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                default: throw new ArgumentException($"Unknown modern-soft-claim option '{args[i]}'.");
            }
        }
        if (packPath is null) throw new ArgumentException("modern-soft-claim requires --pack FILE.");

        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        GeneratedWorld world = WorldGenerator.Generate(seed);
        CivControl[] controls = { CivControl.Council, CivControl.Council, CivControl.Council, CivControl.Council };
        MatchModel match = MatchModel.Create(seed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        var runner = new SimRunner(match);
        runner.Advance(5);

        int target = Home(match, 1), source0 = Home(match, 0), source2 = Home(match, 2), source3 = Home(match, 3);
        int sourceTile = match.Economy.SettlementLite(source0).SiteTile;
        int targetTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount).FirstOrDefault(tile =>
            tile != sourceTile && match.Economy.FixtureIsHabitableSite(tile) &&
            HexGrid.Distance(sourceTile, tile, match.Economy.FixtureWorldWidth) is >= 7 and <= 9 &&
            !Enumerable.Range(0, match.Economy.SettlementCount)
                .Any(settlement => match.Economy.SettlementLite(settlement).SiteTile == tile), -1);
        if (targetTile < 0) throw new InvalidOperationException("No unoccupied habitable target tile is in the seeded 7–9 tile range.");
        match.Economy.FixtureMoveSite(target, targetTile);
        AdvanceSeasons(runner, 2);
        if (match.Politics.Territory.OwnerOf(targetTile) != 1)
            throw new InvalidOperationException($"Setup failed: target tile {targetTile} is not civ 1 owned before broadcasts.");

        MoveSourceNearTarget(match, source2, 2, targetTile, seed);
        MoveSourceNearTarget(match, source3, 3, targetTile, seed);
        AdvanceSeasons(runner, 2);
        int ownerBefore = match.Politics.Territory.OwnerOf(targetTile);
        if (ownerBefore != 1) throw new InvalidOperationException($"Setup failed: target tile {targetTile} changed owner before broadcasts (owner={ownerBefore}).");

        Fix64 claimEmissionBefore = match.Politics.FixtureEmissionOf(target);
        int cohesionTargetBefore = match.Economy.FixtureCohesionTarget(target);
        foreach ((int civ, int settlement) in new[] { (0, source0), (2, source2), (3, source3) })
        {
            match.Economy.FixtureAddPeople(settlement, 2, age: 20);
            match.Economy.FixtureComplete(civ, "ART-12", "COM-14");
            match.Economy.FixtureSetIronWork(settlement, "broadcast_studio", 1);
            match.Economy.FixtureSetOperatorRoles(settlement, 1);
        }

        uint projectorMask = match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile);
        int pressure = match.Economy.ModernSoftClaimPressureAtTile(1, targetTile);
        int cohesionTargetAfter = match.Economy.FixtureCohesionTarget(target);
        Fix64 claimEmissionAfter = match.Politics.FixtureEmissionOf(target);
        bool capPassed = projectorMask == 0b1101 && pressure == 15 && cohesionTargetAfter == cohesionTargetBefore - 15;
        bool claimChannelPassed = claimEmissionAfter == claimEmissionBefore;
        int ownerAfterSetup = match.Politics.Territory.OwnerOf(targetTile);

        AdvanceSeasons(runner, 8);
        int ownerAfterEightSeasons = match.Politics.Territory.OwnerOf(targetTile);
        bool ownerPassed = ownerBefore == 1 && ownerAfterSetup == 1 && ownerAfterEightSeasons == 1;
        bool passed = capPassed && claimChannelPassed && ownerPassed;

        Console.WriteLine($"M-T6 three-projector diagnostic: {(passed ? "PASS" : "FAIL")} seed={seed} " +
                          $"targetTile={targetTile} projectorMask=0x{projectorMask:x} pressure={pressure} " +
                          $"cohesionTarget={cohesionTargetBefore}→{cohesionTargetAfter} " +
                          $"claimEmission={claimEmissionBefore.Raw}→{claimEmissionAfter.Raw} " +
                          $"owner={ownerBefore}→{ownerAfterSetup}→{ownerAfterEightSeasons} seasons=8 " +
                          $"ticks={runner.Tick} checksum={runner.CurrentChecksum:x16}");
        bool rangeBoundaryPassed = RunRangeBoundaryDiagnostic(pack, seed);
        bool contestedOwnershipPassed = RunContestedOwnershipDiagnostic(pack, seed);
        bool rangeModifiersPassed = RunRangeModifierDiagnostic(pack, seed);
        return passed && rangeBoundaryPassed && contestedOwnershipPassed && rangeModifiersPassed ? 0 : 1;
    }

    private static bool RunRangeModifierDiagnostic(ContentPack pack, ulong seed)
    {
        ulong modifierSeed = seed ^ 0x3c6ef372fe94f82bUL;
        GeneratedWorld world = WorldGenerator.Generate(modifierSeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(modifierSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        runner.Advance(5);

        int source = Home(match, 0), target = Home(match, 1);
        int[] thresholds = { 9, 10, 18, 19, 27, 28, 41, 42 };
        int targetTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => match.Economy.FixtureIsHabitableSite(tile) &&
                !Enumerable.Range(0, match.Economy.SettlementCount)
                    .Any(other => other != target && match.Economy.SettlementLite(other).SiteTile == tile))
            .OrderBy(tile => Mix(modifierSeed, 1, tile))
            .FirstOrDefault(tile => thresholds.All(distance => FindRangeSite(match, tile, distance, source) >= 0), -1);
        if (targetTile < 0)
        {
            Console.WriteLine($"M-T6 range modifiers: FAIL seed={modifierSeed} reason=no-target-with-exact-range-sites");
            return false;
        }

        match.Economy.FixtureMoveSite(target, targetTile);
        int key8 = match.Research.Catalog.IndexOf("KEY-8");
        if (key8 < 0)
        {
            Console.WriteLine($"M-T6 range modifiers: FAIL seed={modifierSeed} reason=missing-KEY-8");
            return false;
        }
        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject, key8, 0, 0));
        runner.Advance(1);
        match.Economy.FixtureAddPeople(source, 2, age: 20);
        match.Economy.FixtureComplete(0, "ART-12", "COM-14");
        match.Economy.FixtureSetIronWork(source, "broadcast_studio", 1);
        match.Economy.FixtureSetOperatorRoles(source, 1);
        AdvanceSeasons(runner, 2);
        if (match.Politics.Territory.OwnerOf(targetTile) != 1)
        {
            Console.WriteLine($"M-T6 range modifiers: FAIL seed={modifierSeed} targetTile={targetTile} " +
                              $"owner={match.Politics.Territory.OwnerOf(targetTile)} reason=target-not-rival-owned");
            return false;
        }

        bool baselinePassed = CheckRangeThreshold(match, source, target, targetTile, 9);
        match.Economy.FixtureComplete(0, "ART-13");
        bool art13Passed = CheckRangeThreshold(match, source, target, targetTile, 18);
        match.Economy.FixtureComplete(0, "COM-15");
        bool com15Passed = CheckRangeThreshold(match, source, target, targetTile, 27);

        int gov17 = match.Research.Catalog.IndexOf("GOV-17");
        if (gov17 < 0)
        {
            Console.WriteLine($"M-T6 range modifiers: FAIL seed={modifierSeed} reason=missing-GOV-17");
            return false;
        }
        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject, gov17, 0, 0));
        runner.Submit(PlayerCommands.ChooseWorldCharter(runner.Tick, 0, WorldCharter.Renown));
        runner.Advance(1);
        bool renownSelected = match.Politics.CharterOf(0) == WorldCharter.Renown;
        bool renownPassed = renownSelected && CheckRangeThreshold(match, source, target, targetTile, 41);

        // Recompute live ownership after the exact-range probes; the broadcasts must leave rival title alone.
        AdvanceSeasons(runner, 2);
        bool ownerStable = match.Politics.Territory.OwnerOf(targetTile) == 1;
        bool passed = baselinePassed && art13Passed && com15Passed && renownPassed && ownerStable;
        Console.WriteLine($"M-T6 range modifiers: {(passed ? "PASS" : "FAIL")} seed={modifierSeed} targetTile={targetTile} " +
                          $"baseline9={baselinePassed} ART13_18={art13Passed} COM15_27={com15Passed} " +
                          $"Renown40.5→41={renownPassed} renownSelected={renownSelected} ownerStable={ownerStable} " +
                          $"checksum={runner.CurrentChecksum:x16}");
        return passed;
    }

    private static bool CheckRangeThreshold(MatchModel match, int source, int target, int targetTile, int range)
    {
        int inside = FindRangeSite(match, targetTile, range, source);
        int outside = FindRangeSite(match, targetTile, range + 1, source);
        if (inside < 0 || outside < 0) return false;
        match.Economy.FixtureMoveSite(source, inside);
        uint insideMask = match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile);
        int insideOwner = match.Politics.Territory.OwnerOf(targetTile);
        Fix64 insideEmission = match.Politics.FixtureEmissionOf(target);
        int insideClaim = match.Politics.Territory.ClaimOf(1, targetTile);
        int[] insideClaims = Enumerable.Range(0, 4).Select(civ => match.Politics.Territory.ClaimOf(civ, targetTile)).ToArray();

        match.Economy.FixtureMoveSite(source, outside);
        uint outsideMask = match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile);
        int outsideOwner = match.Politics.Territory.OwnerOf(targetTile);
        Fix64 outsideEmission = match.Politics.FixtureEmissionOf(target);
        int outsideClaim = match.Politics.Territory.ClaimOf(1, targetTile);
        int[] outsideClaims = Enumerable.Range(0, 4).Select(civ => match.Politics.Territory.ClaimOf(civ, targetTile)).ToArray();
        return (insideMask & 1u) != 0 && (outsideMask & 1u) == 0 &&
               insideOwner == 1 && outsideOwner == 1 && insideEmission == outsideEmission && insideClaim == outsideClaim &&
               insideClaims.SequenceEqual(outsideClaims);
    }

    private static int FindRangeSite(MatchModel match, int targetTile, int distance, int movableSettlement)
        => Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => tile != targetTile && match.Economy.FixtureIsHabitableSite(tile) &&
                HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) == distance &&
                !Enumerable.Range(0, match.Economy.SettlementCount)
                    .Any(other => other != movableSettlement && match.Economy.SettlementLite(other).SiteTile == tile))
            .OrderBy(tile => Mix((ulong)targetTile, distance, tile))
            .FirstOrDefault(-1);

    private static bool RunContestedOwnershipDiagnostic(ContentPack pack, ulong seed)
    {
        ulong boundarySeed = seed ^ 0xbf58476d1ce4e5b9UL;
        GeneratedWorld world = WorldGenerator.Generate(boundarySeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(boundarySeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        var runner = new SimRunner(match);
        runner.Advance(5);

        int target = Home(match, 1), challenger = Home(match, 0), secondProjector = Home(match, 2);
        int targetTile = match.Economy.SettlementLite(target).SiteTile;
        int challengerTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => match.Economy.FixtureIsHabitableSite(tile) &&
                HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) == 1 &&
                !Enumerable.Range(0, match.Economy.SettlementCount)
                    .Any(other => other != challenger && match.Economy.SettlementLite(other).SiteTile == tile))
            .OrderBy(tile => Mix(boundarySeed, 0, tile))
            .FirstOrDefault(-1);
        if (challengerTile < 0)
        {
            Console.WriteLine($"M-T6 contested ownership: FAIL seed={boundarySeed} reason=no-adjacent-habitable-challenger-site");
            return false;
        }
        int secondProjectorTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => tile != targetTile && tile != challengerTile && match.Economy.FixtureIsHabitableSite(tile) &&
                HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) == 9 &&
                !Enumerable.Range(0, match.Economy.SettlementCount)
                    .Any(other => other != challenger && other != secondProjector && match.Economy.SettlementLite(other).SiteTile == tile))
            .OrderBy(tile => Mix(boundarySeed, 2, tile))
            .FirstOrDefault(-1);
        if (secondProjectorTile < 0)
        {
            Console.WriteLine($"M-T6 contested ownership: FAIL seed={boundarySeed} targetTile={targetTile} " +
                              "reason=no-distance-9-second-projector-site");
            return false;
        }

        // Add operator-capable residents before the contested baseline so studio staffing cannot alter claim emissions.
        match.Economy.FixtureAddPeople(challenger, 2, age: 20);
        match.Economy.FixtureAddPeople(secondProjector, 2, age: 20);
        match.Economy.FixtureMoveSite(challenger, challengerTile);
        match.Economy.FixtureMoveSite(secondProjector, secondProjectorTile);
        AdvanceSeasons(runner, 2);
        int ownerBefore = match.Politics.Territory.OwnerOf(targetTile);
        int incumbentClaimBefore = match.Politics.Territory.ClaimOf(1, targetTile);
        int challengerClaimBefore = match.Politics.Territory.ClaimOf(0, targetTile);
        bool contested = ownerBefore == 1 && incumbentClaimBefore > 0 && challengerClaimBefore > 0 &&
                         (long)challengerClaimBefore * 100 >= (long)incumbentClaimBefore * 75 &&
                         (long)challengerClaimBefore * 6 < (long)incumbentClaimBefore * 5;
        if (!contested)
        {
            Console.WriteLine($"M-T6 contested ownership: FAIL seed={boundarySeed} targetTile={targetTile} " +
                              $"challengerTile={challengerTile} owner={ownerBefore} claims={incumbentClaimBefore}/{challengerClaimBefore} " +
                              "reason=live-claim-ratio-not-in-contested-band");
            return false;
        }

        int cohesionBefore = match.Economy.FixtureCohesionTarget(target);
        Fix64 emissionBefore = match.Politics.FixtureEmissionOf(target);
        Fix64 challengerEmissionBefore = match.Politics.FixtureEmissionOf(challenger);
        match.Economy.FixtureComplete(0, "ART-12", "COM-14");
        match.Economy.FixtureSetIronWork(challenger, "broadcast_studio", 1);
        match.Economy.FixtureSetOperatorRoles(challenger, 1);
        match.Economy.FixtureComplete(2, "ART-12", "COM-14");
        match.Economy.FixtureSetIronWork(secondProjector, "broadcast_studio", 1);
        match.Economy.FixtureSetOperatorRoles(secondProjector, 1);

        int cohesionAfter = match.Economy.FixtureCohesionTarget(target);
        Fix64 emissionAfter = match.Politics.FixtureEmissionOf(target);
        Fix64 challengerEmissionAfter = match.Politics.FixtureEmissionOf(challenger);
        int incumbentClaimAfter = match.Politics.Territory.ClaimOf(1, targetTile);
        int challengerClaimAfter = match.Politics.Territory.ClaimOf(0, targetTile);
        uint projectors = match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile);
        int cohesionPressure = match.Economy.ModernSoftClaimPressureAtTile(1, targetTile);
        int ownerAfterSetup = match.Politics.Territory.OwnerOf(targetTile);

        AdvanceSeasons(runner, 8);
        int ownerAfterEightSeasons = match.Politics.Territory.OwnerOf(targetTile);
        bool pressureApplied = projectors == 0b0101 && cohesionPressure == 10 && cohesionAfter == cohesionBefore - 10;
        bool claimChannelStable = incumbentClaimAfter == incumbentClaimBefore && challengerClaimAfter == challengerClaimBefore &&
                                  emissionAfter == emissionBefore && challengerEmissionAfter == challengerEmissionBefore;
        bool ownershipStable = ownerAfterSetup == 1 && ownerAfterEightSeasons == 1;
        bool passed = pressureApplied && claimChannelStable && ownershipStable;
        Console.WriteLine($"M-T6 contested ownership: {(passed ? "PASS" : "FAIL")} seed={boundarySeed} " +
                          $"targetTile={targetTile} challengerTile={challengerTile} secondProjectorTile={secondProjectorTile} " +
                          $"claims={incumbentClaimBefore}/{challengerClaimBefore} " +
                          $"projectors=0x{projectors:x} cohesion={cohesionBefore}→{cohesionAfter} pressure={cohesionPressure} " +
                          $"claimsAfter={incumbentClaimAfter}/{challengerClaimAfter} emissionsStable={claimChannelStable} " +
                          $"owner={ownerBefore}→{ownerAfterSetup}→{ownerAfterEightSeasons}");
        return passed;
    }

    private static bool RunRangeBoundaryDiagnostic(ContentPack pack, ulong seed)
    {
        ulong edgeSeed = seed ^ 0x94d049bb133111ebUL;
        GeneratedWorld world = WorldGenerator.Generate(edgeSeed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(edgeSeed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        var runner = new SimRunner(match);
        runner.Advance(5);

        int source = Home(match, 0), target = Home(match, 1);
        int sourceTile = match.Economy.SettlementLite(source).SiteTile;
        int width = match.Economy.FixtureWorldWidth;
        int targetTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => tile != sourceTile && match.Economy.FixtureIsHabitableSite(tile) &&
                HexGrid.Distance(sourceTile, tile, width) == 9 &&
                !Enumerable.Range(0, match.Economy.SettlementCount)
                    .Any(settlement => match.Economy.SettlementLite(settlement).SiteTile == tile))
            .OrderBy(tile => Mix(edgeSeed, 1, tile))
            .FirstOrDefault(-1);
        if (targetTile < 0)
        {
            Console.WriteLine($"M-T6 range boundary: FAIL seed={edgeSeed} reason=no-distance-9-target");
            return false;
        }
        match.Economy.FixtureMoveSite(target, targetTile);
        AdvanceSeasons(runner, 2);
        int ownerBefore = match.Politics.Territory.OwnerOf(targetTile);

        int outOfRangeTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => tile != targetTile && match.Economy.FixtureIsHabitableSite(tile) &&
                HexGrid.Distance(targetTile, tile, width) == 10 &&
                !Enumerable.Range(0, match.Economy.SettlementCount)
                    .Any(settlement => match.Economy.SettlementLite(settlement).SiteTile == tile))
            .OrderBy(tile => Mix(edgeSeed, 0, tile))
            .FirstOrDefault(-1);
        if (outOfRangeTile < 0 || ownerBefore != 1)
        {
            Console.WriteLine($"M-T6 range boundary: FAIL seed={edgeSeed} targetTile={targetTile} " +
                              $"owner={ownerBefore} reason={(outOfRangeTile < 0 ? "no-distance-10-site" : "target-not-owned")}");
            return false;
        }

        match.Economy.FixtureAddPeople(source, 2, age: 20);
        match.Economy.FixtureComplete(0, "ART-12", "COM-14");
        match.Economy.FixtureSetIronWork(source, "broadcast_studio", 1);
        match.Economy.FixtureSetOperatorRoles(source, 1);
        uint inRangeMask = match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile);
        match.Economy.FixtureMoveSite(source, outOfRangeTile);
        uint beyondRangeMask = match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile);
        int ownerBeyondRange = match.Politics.Territory.OwnerOf(targetTile);
        match.Economy.FixtureMoveSite(source, sourceTile);
        uint restoredMask = match.Economy.ModernSoftClaimProjectorsAtTile(1, targetTile);
        bool passed = ownerBefore == 1 && ownerBeyondRange == 1 && (inRangeMask & 1u) != 0 &&
                      (beyondRangeMask & 1u) == 0 && (restoredMask & 1u) != 0;
        Console.WriteLine($"M-T6 range boundary: {(passed ? "PASS" : "FAIL")} seed={edgeSeed} " +
                          $"targetTile={targetTile} owner={ownerBefore}→{ownerBeyondRange} " +
                          $"sourceDistance=9→10 masks=0x{inRangeMask:x}→0x{beyondRangeMask:x}→0x{restoredMask:x}");
        return passed;
    }

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

    private static void MoveSourceNearTarget(MatchModel match, int settlement, int civ, int targetTile, ulong seed)
    {
        int site = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => tile != targetTile && match.Economy.FixtureIsHabitableSite(tile) &&
                HexGrid.Distance(targetTile, tile, match.Economy.FixtureWorldWidth) is >= 7 and <= 9 &&
                !Enumerable.Range(0, match.Economy.SettlementCount)
                    .Any(other => other != settlement && match.Economy.SettlementLite(other).SiteTile == tile))
            .OrderBy(tile => Mix(seed, civ, tile))
            .FirstOrDefault(-1);
        if (site < 0) throw new InvalidOperationException($"No unoccupied habitable source site for civ {civ} in broadcast range.");
        match.Economy.FixtureMoveSite(settlement, site);
    }

    private static uint Mix(ulong seed, int civ, int tile)
    {
        ulong value = seed ^ ((ulong)(uint)civ << 32) ^ (uint)tile;
        value ^= value >> 30;
        value *= 0xbf58476d1ce4e5b9UL;
        value ^= value >> 27;
        value *= 0x94d049bb133111ebUL;
        value ^= value >> 31;
        return (uint)value;
    }

    private static void AdvanceSeasons(SimRunner runner, int seasons)
    {
        for (int season = 0; season < seasons; season++)
        {
            long remainder = runner.Tick % ResearchSystem.SeasonTicks;
            runner.Advance(remainder == 0 ? ResearchSystem.SeasonTicks : ResearchSystem.SeasonTicks - remainder);
        }
    }

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"Missing value after {args[i - 1]}.");
        return args[i];
    }
}
