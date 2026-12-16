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

/// <summary>Live Council-to-caravan diagnostic for the Modern aluminium Compact fallback.</summary>
internal static class ModernMaterialCompactCommand
{
    private const ulong DefaultSeed = 20261210;
    private const ulong DefaultRivalHeldSeed = 20261300;
    private static readonly EconomyArchetype[] Archetypes =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    public static int Run(string[] args)
    {
        string? packPath = null;
        ulong seed = DefaultSeed;
        bool seedSpecified = false;
        bool rivalHeldOnly = false;
        bool rivalHeldFixture = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pack": packPath = Next(args, ref i); break;
                case "--seed": seed = ulong.Parse(Next(args, ref i), CultureInfo.InvariantCulture); seedSpecified = true; break;
                case "--rival-held": rivalHeldOnly = true; break;
                case "--rival-held-fixture": rivalHeldFixture = true; break;
                default: throw new ArgumentException($"Unknown modern-material-compact option '{args[i]}'.");
            }
        }
        if (rivalHeldOnly && rivalHeldFixture)
            throw new ArgumentException("Choose either --rival-held or --rival-held-fixture.");
        if (packPath is null) throw new ArgumentException("modern-material-compact needs --pack FILE.");

        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
        if (rivalHeldOnly)
            return RunRivalHeldFallback(pack, seedSpecified ? seed : DefaultRivalHeldSeed);

        GeneratedWorld world = WorldGenerator.Generate(seed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(seed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);

        const int buyer = 0, seller = 1;
        int buyerHome = Home(match, buyer), sellerHome = Home(match, seller);
        Grant(match, runner, buyer, "KEY-3", "KEY-8", "MET-16", "WAY-15");
        runner.Submit(new Command(runner.Tick, checked((byte)buyer), CommandKind.SetCouncil, 1, 0, 0));
        runner.Advance(1);
        var rivalBauxiteTiles = new HashSet<int>();
        if (rivalHeldFixture)
        {
            var buyerSites = new List<int>();
            for (int settlement = 0; settlement < match.Economy.SettlementCount; settlement++)
                if (match.Economy.SettlementLite(settlement).Civilization == buyer)
                    buyerSites.Add(match.Economy.SettlementLite(settlement).SiteTile);
            for (int tile = 0; tile < world.TileCount; tile++)
            {
                if (world.TileAt(tile).Deposit != DepositKind.Bauxite) continue;
                foreach (int site in buyerSites)
                    if (HexGrid.Distance(site, tile, world.Width) <= 80)
                    {
                        rivalBauxiteTiles.Add(tile);
                        break;
                    }
            }
            if (rivalBauxiteTiles.Count == 0)
            {
                Console.WriteLine($"M-E8 rival-held bauxite fixture seed={seed}: FAIL no bauxite deposits in buyer survey reach.");
                return 1;
            }
            ITileOwnership existingOwnership = match.Economy.TileOwnership
                ?? throw new InvalidOperationException("Modern economy is missing its politics ownership source.");
            match.Economy.TileOwnership = new TileOwnershipOverlay(existingOwnership, rivalBauxiteTiles, seller);
        }
        match.Economy.FixtureBuildIronStructure(buyerHome, "launch_site");
        match.Economy.FixtureStartIronBuild(buyerHome, "orbital_launch");
        // Give the fixture enough food storage for the route window; without granaries, the seasonal storage cap drops staged payment stock.
        for (int i = 0; i < 32; i++) match.Economy.FixtureBuildStructure(buyerHome, "granary");
        int buyerPopulation = Math.Max(1, match.Economy.Population(buyerHome));
        Fix64 stagedDried = match.Economy.FoodStorageCapacity(buyerHome);
        match.Economy.FixtureSetGoodStock(buyerHome, "G-DRIED", stagedDried);
        // Reserve enough seller stock to cover its own construction demand and the Compact's 20-unit export target.
        match.Economy.FixtureStock(sellerHome, "G-ALUMINIUM", Fix64.FromInt(80));
        match.Politics.ForceContact(buyer, seller);
        match.Politics.FixtureSetRelations(buyer, seller, 20);
        match.Politics.ClearEvents();

        var access = match.Economy.ModernBauxiteAccessFor(buyer);
        bool need = match.Economy.NeedsModernAluminiumImport(buyer);
        int policySeller = match.Politics.ModernMaterialSellerFor(buyer, TradeGood.Aluminium);
        Fix64 buildNeed = match.Economy.TradeNeed(buyerHome, "G-ALUMINIUM", 4);
        Fix64 sellerBuildNeed = match.Economy.TradeNeed(sellerHome, "G-ALUMINIUM", 4);
        Fix64 buyerStock = match.Economy.GoodStock(buyerHome, "G-ALUMINIUM");
        Fix64 buyerPaymentStock = match.Economy.GoodStock(buyerHome, "G-DRIED");
        Fix64 buyerFoodBefore = match.Economy.FoodStores(buyerHome);
        Fix64 buyerAluminiumUnitValue = match.Politics.UnitValue(buyerHome, TradeGood.Aluminium);
        Fix64 sellerStock = match.Economy.GoodStock(sellerHome, "G-ALUMINIUM");
        Console.WriteLine($"M-E8 Modern aluminium Compact fallback seed={seed}: buyer={buyer} seller={seller} " +
                          $"rivalHeldFixture={rivalHeldFixture} overriddenBauxiteTiles={rivalBauxiteTiles.Count} " +
                          $"activeBuild=orbital_launch progress={match.Economy.FixtureIronBuildProgress(buyerHome).ToDoubleForDisplay():F2} " +
                          $"need={need} buildTradeNeed={buildNeed.ToDoubleForDisplay():F2} buyerStock={buyerStock.ToDoubleForDisplay():F2} " +
                          $"buyerPopulation={buyerPopulation} buyerPaymentStock={buyerPaymentStock.ToDoubleForDisplay():F2} buyerFoodValue={buyerFoodBefore.ToDoubleForDisplay():F2} " +
                          $"buyerAluminiumUnitValue={buyerAluminiumUnitValue.ToDoubleForDisplay():F2} sellerBuildNeed={sellerBuildNeed.ToDoubleForDisplay():F2} " +
                          $"access=(deposits:{access.AccessibleDeposits},rivalHeld:{access.RivalHeldDeposits},poweredFactories:{access.PoweredFactorySites}) " +
                          $"requestedSeller={policySeller} sellerStock={sellerStock.ToDoubleForDisplay():F2} " +
                          $"mandate={match.Research.Mandate(buyer)}/{match.Research.MandateCap(buyer)} " +
                          $"compactCost={match.Politics.DecreeCost(buyer, DecreeKind.Compact)}");

        bool accessSetupPassed = rivalHeldFixture
            ? access.AccessibleDeposits == 0 && access.RivalHeldDeposits > 0 && access.PoweredFactorySites == 0
            : access.PoweredFactorySites == 0;
        bool setupPassed = need && accessSetupPassed && policySeller == seller &&
                           match.Research.MandateUnlocked(buyer) &&
                           match.Research.Mandate(buyer) >= match.Politics.DecreeCost(buyer, DecreeKind.Compact) &&
                           sellerStock > Fix64.Zero;
        if (!setupPassed)
        {
            Console.WriteLine("M-E8 Modern aluminium Compact fallback: FAIL setup requirements were not staged.");
            return 1;
        }

        Compact? contract = null;
        const int maxSeasons = 16;
        bool rivalLandStayedUnavailable = !rivalHeldFixture ||
                                          (access.AccessibleDeposits == 0 && access.RivalHeldDeposits > 0);
        for (int season = 0; season < maxSeasons; season++)
        {
            AdvanceToNextSeason(runner);
            access = match.Economy.ModernBauxiteAccessFor(buyer);
            contract = match.Politics.Compacts.FirstOrDefault(c => c.Active && c.BuyerCiv == buyer &&
                c.SellerCiv == seller && c.Good == TradeGood.Aluminium);
            if (rivalHeldFixture)
                rivalLandStayedUnavailable &= access.AccessibleDeposits == 0 && access.RivalHeldDeposits > 0;
            if (contract is { Deliveries: > 0 } && contract.Delivered >= buildNeed) break;
        }

        bool requested = match.Politics.Events.Any(e => e.Civ == buyer && e.Kind == PoliticsEventKind.DecreeResolved &&
            e.A == (int)DecreeKind.Compact && e.B == contract?.Id);
        bool sellerAccepted = contract is not null && match.Politics.Events.Any(e => e.Civ == seller &&
            e.Kind == PoliticsEventKind.CompactSigned && e.Other == buyer && e.A == contract.Id);
        bool delivered = contract is { Deliveries: > 0 } && contract.Delivered >= buildNeed;
        int tradeSeller = contract?.LastSeller ?? -1;
        int tradeBuyer = contract?.LastBuyer ?? -1;
        Fix64 tradedSellerNeed = tradeSeller >= 0 ? match.Economy.TradeNeed(tradeSeller, "G-ALUMINIUM", 4) : Fix64.Zero;
        Fix64 tradedSellerStock = tradeSeller >= 0 ? match.Economy.GoodStock(tradeSeller, "G-ALUMINIUM") : Fix64.Zero;
        Fix64 tradedBuyerStock = tradeBuyer >= 0 ? match.Economy.GoodStock(tradeBuyer, "G-ALUMINIUM") : Fix64.Zero;
        Fix64 buyerFoodAfter = match.Economy.GoodStock(buyerHome, "G-DRIED");
        Fix64 buyerFoodValueAfter = match.Economy.FoodStores(buyerHome);
        bool rivalLandStillUnavailable = !rivalHeldFixture || rivalLandStayedUnavailable;
        string refusal = string.Join(',', match.Politics.Events.Where(e => e.Civ == buyer &&
                e.Kind == PoliticsEventKind.DecreeRefused && e.A == (int)DecreeKind.Compact)
            .Select(e => ((OrderRefusalReason)e.B).ToString()).Distinct());
        Console.WriteLine($"M-E8 Modern aluminium Compact fallback: {(setupPassed && requested && sellerAccepted && delivered ? "PASS" : "FAIL")} " +
                          $"request={requested} sellerAccepted={sellerAccepted} contract={(contract is null ? "none" : contract.Id.ToString(CultureInfo.InvariantCulture))} " +
                          $"active={contract?.Active ?? false} deliveries={contract?.Deliveries ?? 0} " +
                          $"delivered={contract?.Delivered.ToDoubleForDisplay() ?? 0:F2}/{buildNeed.ToDoubleForDisplay():F2} " +
                          $"tradeHubs={tradeSeller}>{tradeBuyer} sellerNeed={tradedSellerNeed.ToDoubleForDisplay():F2} " +
                          $"sellerAluminiumAfter={tradedSellerStock.ToDoubleForDisplay():F2} buyerAluminiumAfter={tradedBuyerStock.ToDoubleForDisplay():F2} " +
                          $"buyerDriedAfter={buyerFoodAfter.ToDoubleForDisplay():F2} buyerFoodValueAfter={buyerFoodValueAfter.ToDoubleForDisplay():F2} " +
                          $"rivalLandStillUnavailable={rivalLandStillUnavailable} " +
                          $"lastVolume={contract?.LastVolume.ToDoubleForDisplay() ?? 0:F2} refusal={refusal}");
        return requested && sellerAccepted && delivered && rivalLandStillUnavailable ? 0 : 1;
    }

    /// <summary>
    /// Exercises the documented D13 edge where all workable bauxite in survey reach is rival-held. Seed 20261300/civ 2
    /// had this condition late in its trace; wait for that live ownership state, then stage an active aluminum-consuming
    /// build and prove the existing Compact path supplies it without granting access to rival land.
    /// </summary>
    private static int RunRivalHeldFallback(ContentPack pack, ulong seed)
    {
        GeneratedWorld world = WorldGenerator.Generate(seed);
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, 4).ToArray();
        MatchModel match = MatchModel.Create(seed, pack, world, Archetypes, controls, playerCouncil: false,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);

        const int buyer = 2;
        Grant(match, runner, buyer, "KEY-3", "KEY-8", "MET-16", "WAY-15");
        runner.Submit(new Command(runner.Tick, checked((byte)buyer), CommandKind.SetCouncil, 1, 0, 0));
        runner.Advance(1);

        // Let the seeded world reach the ownership state documented for civ 2 in seed 20261300. This is bounded and
        // read-only with respect to map setup: territory changes only through the normal seasonal simulation.
        const int maxSetupSeasons = 900;
        int setupSeasons = 0;
        var access = match.Economy.ModernBauxiteAccessFor(buyer);
        while (setupSeasons < maxSetupSeasons &&
               !(access.AccessibleDeposits == 0 && access.RivalHeldDeposits > 0 && access.PoweredFactorySites == 0))
        {
            AdvanceToNextSeason(runner);
            setupSeasons++;
            access = match.Economy.ModernBauxiteAccessFor(buyer);
        }

        Console.WriteLine($"M-E8 rival-held bauxite setup seed={seed} buyer={buyer} " +
                          $"seasonsWaited={setupSeasons} access=(deposits:{access.AccessibleDeposits}," +
                          $"rivalHeld:{access.RivalHeldDeposits},poweredFactories:{access.PoweredFactorySites})");
        if (access.AccessibleDeposits != 0 || access.RivalHeldDeposits == 0 || access.PoweredFactorySites != 0)
        {
            Console.WriteLine("M-E8 rival-held bauxite Compact fallback: FAIL seeded world did not reach the required access state.");
            return 1;
        }

        if (!TryHome(match, buyer, out int buyerHome))
        {
            Console.WriteLine("M-E8 rival-held bauxite Compact fallback: FAIL buyer has no surviving settlement after setup.");
            return 1;
        }

        // Remove any prior civilization stock so the staged construction has a real aluminum deficit.
        for (int settlement = 0; settlement < match.Economy.SettlementCount; settlement++)
            if (match.Economy.SettlementLite(settlement).Civilization == buyer)
                match.Economy.FixtureSetGoodStock(settlement, "G-ALUMINIUM", Fix64.Zero);

        match.Economy.FixtureBuildIronStructure(buyerHome, "launch_site");
        match.Economy.FixtureStartIronBuild(buyerHome, "orbital_launch");
        match.Economy.FixtureSetGoodStock(buyerHome, "G-DRIED", Fix64.FromInt(200));

        int seller = -1;
        for (int candidate = 0; candidate < 4; candidate++)
        {
            if (candidate == buyer) continue;
            match.Politics.ForceContact(buyer, candidate);
            match.Politics.FixtureSetRelations(buyer, candidate, 20);
        }
        seller = match.Politics.ModernMaterialSellerFor(buyer, TradeGood.Aluminium);
        int sellerHomeForReport = -1;
        if (seller >= 0 && TryHome(match, seller, out sellerHomeForReport))
        {
            match.Economy.FixtureSetGoodStock(sellerHomeForReport, "G-ALUMINIUM", Fix64.FromInt(40));
        }
        else seller = -1;
        match.Economy.FixtureInvalidateModernAluminiumTarget(buyer);
        match.Politics.ClearEvents();

        bool need = match.Economy.NeedsModernAluminiumImport(buyer);
        bool existingAluminiumImport = match.Politics.BuysAluminium(buyer);
        Fix64 buildNeed = match.Economy.TradeNeed(buyerHome, "G-ALUMINIUM", 4);
        string buildRoute = match.Economy.ModernBuildMaterialRouteFor(buyer, "G-ALUMINIUM");
        Fix64 buyerStock = match.Economy.GoodStock(buyerHome, "G-ALUMINIUM");
        Fix64 sellerStock = sellerHomeForReport >= 0
            ? match.Economy.GoodStock(sellerHomeForReport, "G-ALUMINIUM")
            : Fix64.Zero;
        Console.WriteLine($"M-E8 rival-held bauxite Compact fallback seed={seed}: buyer={buyer} seller={seller} " +
                          $"activeBuild=orbital_launch progress={match.Economy.FixtureIronBuildProgress(buyerHome).ToDoubleForDisplay():F2} " +
                          $"need={need} buildTradeNeed={buildNeed.ToDoubleForDisplay():F2} buildRoute={buildRoute} buyerStock={buyerStock.ToDoubleForDisplay():F2} " +
                          $"access=(deposits:{access.AccessibleDeposits},rivalHeld:{access.RivalHeldDeposits},poweredFactories:{access.PoweredFactorySites}) " +
                          $"sellerStock={sellerStock.ToDoubleForDisplay():F2} " +
                          $"existingAluminiumImport={existingAluminiumImport} " +
                          $"mandate={match.Research.Mandate(buyer)}/{match.Research.MandateCap(buyer)} " +
                          $"compactCost={match.Politics.DecreeCost(buyer, DecreeKind.Compact)}");

        bool setupPassed = seller >= 0 && need && access.AccessibleDeposits == 0 &&
                           access.RivalHeldDeposits > 0 && access.PoweredFactorySites == 0 &&
                           !existingAluminiumImport && buildNeed > Fix64.Zero &&
                           match.Research.MandateUnlocked(buyer) &&
                           match.Research.Mandate(buyer) >= match.Politics.DecreeCost(buyer, DecreeKind.Compact) &&
                           sellerStock > Fix64.Zero;
        if (!setupPassed)
        {
            Console.WriteLine("M-E8 rival-held bauxite Compact fallback: FAIL staged requirements were not met.");
            return 1;
        }

        Compact? contract = null;
        const int maxSeasons = 16;
        for (int season = 0; season < maxSeasons; season++)
        {
            AdvanceToNextSeason(runner);
            contract = match.Politics.Compacts.FirstOrDefault(c => c.Active && c.BuyerCiv == buyer &&
                c.SellerCiv == seller && c.Good == TradeGood.Aluminium);
            access = match.Economy.ModernBauxiteAccessFor(buyer);
            if (contract is not null && contract.Deliveries > 0) break;
        }

        bool requested = match.Politics.Events.Any(e => e.Civ == buyer && e.Kind == PoliticsEventKind.DecreeResolved &&
            e.A == (int)DecreeKind.Compact && e.B == contract?.Id);
        bool sellerAccepted = contract is not null && match.Politics.Events.Any(e => e.Civ == seller &&
            e.Kind == PoliticsEventKind.CompactSigned && e.Other == buyer && e.A == contract.Id);
        bool delivered = contract is { Deliveries: > 0 } && contract.Delivered > Fix64.Zero;
        string refusal = string.Join(',', match.Politics.Events.Where(e => e.Civ == buyer &&
                e.Kind == PoliticsEventKind.DecreeRefused && e.A == (int)DecreeKind.Compact)
            .Select(e => ((OrderRefusalReason)e.B).ToString()).Distinct());
        bool rivalLandStillUnavailable = access.AccessibleDeposits == 0 && access.RivalHeldDeposits > 0;
        Console.WriteLine($"M-E8 rival-held bauxite Compact fallback: " +
                          $"{(setupPassed && requested && sellerAccepted && delivered && rivalLandStillUnavailable ? "PASS" : "FAIL")} " +
                          $"request={requested} sellerAccepted={sellerAccepted} contract={(contract is null ? "none" : contract.Id.ToString(CultureInfo.InvariantCulture))} " +
                          $"active={contract?.Active ?? false} deliveries={contract?.Deliveries ?? 0} " +
                          $"delivered={contract?.Delivered.ToDoubleForDisplay() ?? 0:F2} " +
                          $"rivalLandStillUnavailable={rivalLandStillUnavailable} " +
                          $"remainingAccess=(deposits:{access.AccessibleDeposits},rivalHeld:{access.RivalHeldDeposits},poweredFactories:{access.PoweredFactorySites}) " +
                          $"refusal={refusal}");
        return requested && sellerAccepted && delivered && rivalLandStillUnavailable ? 0 : 1;
    }

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

    private sealed class TileOwnershipOverlay : ITileOwnership
    {
        private readonly ITileOwnership _source;
        private readonly HashSet<int> _rivalTiles;
        private readonly int _rivalOwner;

        public TileOwnershipOverlay(ITileOwnership source, HashSet<int> rivalTiles, int rivalOwner)
        {
            _source = source;
            _rivalTiles = rivalTiles;
            _rivalOwner = rivalOwner;
        }

        public int OwnerOf(int tile) => _rivalTiles.Contains(tile) ? _rivalOwner : _source.OwnerOf(tile);
    }

    private static bool TryHome(MatchModel match, int civ, out int settlement)
    {
        for (int i = 0; i < match.Economy.SettlementCount; i++)
            if (match.Economy.SettlementLite(i).Civilization == civ && match.Economy.Population(i) > 0)
            {
                settlement = i;
                return true;
            }
        settlement = -1;
        return false;
    }

    private static void Grant(MatchModel match, SimRunner runner, int civ, params string[] projects)
    {
        foreach (string project in projects)
        {
            int index = match.Research.Catalog.IndexOf(project);
            if (index < 0) throw new InvalidDataException($"Content pack is missing {project}.");
            runner.Submit(new Command(runner.Tick, checked((byte)civ), CommandKind.CompleteProject, index, 0, 0));
            runner.Advance(1);
            if (!match.Research.IsDone(civ, index))
                throw new InvalidOperationException($"Diagnostic project grant did not complete {project} for civ {civ}.");
        }
    }

    private static void AdvanceToNextSeason(SimRunner runner)
    {
        long remainder = runner.Tick % ResearchSystem.SeasonTicks;
        runner.Advance(remainder == 0 ? ResearchSystem.SeasonTicks : ResearchSystem.SeasonTicks - remainder);
    }

    private static string Next(string[] args, ref int i)
    {
        if (++i >= args.Length) throw new ArgumentException($"{args[i - 1]} needs a value.");
        return args[i];
    }
}
