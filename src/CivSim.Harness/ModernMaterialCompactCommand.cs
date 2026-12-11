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
using CivSim.Sim.World;

namespace CivSim.Harness;

/// <summary>Live Council-to-caravan diagnostic for the Modern aluminium Compact fallback.</summary>
internal static class ModernMaterialCompactCommand
{
    private const ulong DefaultSeed = 20261210;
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
                default: throw new ArgumentException($"Unknown modern-material-compact option '{args[i]}'.");
            }
        }
        if (packPath is null) throw new ArgumentException("modern-material-compact needs --pack FILE.");

        ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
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
        match.Economy.FixtureBuildIronStructure(buyerHome, "launch_site");
        match.Economy.FixtureStartIronBuild(buyerHome, "orbital_launch");
        // Modern caravan invoices are paid in food. Make payment liquidity deterministic so this probe measures Compact routing.
        match.Economy.FixtureStock(buyerHome, "G-DRIED", Fix64.FromInt(200));
        match.Economy.FixtureStock(sellerHome, "G-ALUMINIUM", Fix64.FromInt(40));
        match.Politics.ForceContact(buyer, seller);
        match.Politics.FixtureSetRelations(buyer, seller, 20);
        match.Politics.ClearEvents();

        var access = match.Economy.ModernBauxiteAccessFor(buyer);
        bool need = match.Economy.NeedsModernAluminiumImport(buyer);
        int policySeller = match.Politics.ModernMaterialSellerFor(buyer);
        Fix64 buildNeed = match.Economy.TradeNeed(buyerHome, "G-ALUMINIUM", 4);
        Fix64 buyerStock = match.Economy.GoodStock(buyerHome, "G-ALUMINIUM");
        Fix64 buyerPaymentStock = match.Economy.GoodStock(buyerHome, "G-DRIED");
        Fix64 sellerStock = match.Economy.GoodStock(sellerHome, "G-ALUMINIUM");
        Console.WriteLine($"M-E8 Modern aluminium Compact fallback seed={seed}: buyer={buyer} seller={seller} " +
                          $"activeBuild=orbital_launch progress={match.Economy.FixtureIronBuildProgress(buyerHome).ToDoubleForDisplay():F2} " +
                          $"need={need} buildTradeNeed={buildNeed.ToDoubleForDisplay():F2} buyerStock={buyerStock.ToDoubleForDisplay():F2} " +
                          $"buyerPaymentStock={buyerPaymentStock.ToDoubleForDisplay():F2} " +
                          $"access=(deposits:{access.AccessibleDeposits},rivalHeld:{access.RivalHeldDeposits},poweredFactories:{access.PoweredFactorySites}) " +
                          $"requestedSeller={policySeller} sellerStock={sellerStock.ToDoubleForDisplay():F2} " +
                          $"mandate={match.Research.Mandate(buyer)}/{match.Research.MandateCap(buyer)} " +
                          $"compactCost={match.Politics.DecreeCost(buyer, DecreeKind.Compact)}");

        bool setupPassed = need && access.PoweredFactorySites == 0 && policySeller == seller &&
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
        for (int season = 0; season < maxSeasons; season++)
        {
            AdvanceToNextSeason(runner);
            contract = match.Politics.Compacts.FirstOrDefault(c => c.Active && c.BuyerCiv == buyer &&
                c.SellerCiv == seller && c.Good == TradeGood.Aluminium);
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
        Console.WriteLine($"M-E8 Modern aluminium Compact fallback: {(setupPassed && requested && sellerAccepted && delivered ? "PASS" : "FAIL")} " +
                          $"request={requested} sellerAccepted={sellerAccepted} contract={(contract is null ? "none" : contract.Id.ToString(CultureInfo.InvariantCulture))} " +
                          $"active={contract?.Active ?? false} deliveries={contract?.Deliveries ?? 0} " +
                          $"delivered={contract?.Delivered.ToDoubleForDisplay() ?? 0:F2} " +
                          $"lastVolume={contract?.LastVolume.ToDoubleForDisplay() ?? 0:F2} refusal={refusal}");
        return requested && sellerAccepted && delivered ? 0 : 1;
    }

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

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
