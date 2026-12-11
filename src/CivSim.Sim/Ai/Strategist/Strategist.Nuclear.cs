using System;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.World;

namespace CivSim.Sim.Ai;

public sealed partial class Strategist
{
    /// <summary>
    /// First use is reserved for a directly observed assault that threatens the capital or the last settlement. The
    /// strike must be expected to reduce the arriving force below the capture threshold after casualties, and the
    /// threatened Legacy must exceed the Charter-scaled first-use price and a known nuclear reply.
    /// </summary>
    private static void DecideModernNuclearFirstUse(StrategistView v, SeasonRead s, IStrategistActions act)
    {
        if (!v.ModernChapter || v.Own.Era < 8 || v.Own.ModernNuclearWarheads < Fix64.One) return;
        int war16 = v.Catalog.IndexOf("WAR-16");
        if (war16 < 0 || !v.OwnDone(war16)) return;

        int war15 = v.Catalog.IndexOf("WAR-15"), trn15 = v.Catalog.IndexOf("TRN-15");
        int inq17 = v.Catalog.IndexOf("INQ-17"), def14 = v.Catalog.IndexOf("DEF-14");
        int livingSettlements = 0;
        foreach (OwnSettlement settlement in v.Own.Settlements) if (settlement.Population > 0) livingSettlements++;
        bool lastSettlement = livingSettlements == 1;
        int bestTarget = -1, bestLaunch = -1;
        NuclearDelivery bestDelivery = NuclearDelivery.Bomber;
        Fix64 bestValue = Fix64.Zero;
        string bestReason = "";
        bool bestTargetBelievedDef14 = false;

        foreach (IncomingParty party in v.Belief.IncomingParties)
        {
            if (party.Kind != ExpeditionKind.Assault || party.ArriveSeason < v.Season || party.ArriveSeason > v.Season + 1 ||
                party.PartySize < Captures.MinHolders || (uint)party.Civ >= (uint)v.Own.Others.Length ||
                (uint)party.Civ >= (uint)v.Belief.Rivals.Length) continue;

            PairView pair = v.Own.Others[party.Civ];
            if (!pair.AtWar || pair.NuclearAggressor) continue; // This policy prices first use only; retaliation has its own path.
            OwnSettlement? threatened = v.Own.SettlementAt(party.TargetSettlement);
            if (threatened is null || (!threatened.IsCapital && !lastSettlement) || threatened.Defenses.StoneWalls) continue;

            RivalBelief rival = v.Belief.Rivals[party.Civ];
            BeliefSettlement? source = FreshSettlement(rival, party.FromSettlement, v.Season);
            if (source is null) continue;
            bool eliminationThreat = lastSettlement && threatened.Population > 0;
            bool knownSecondStrike = Believed(rival, def14);
            if (knownSecondStrike && !eliminationThreat) continue;

            Fix64 attackPerFigure = rival.WeaponStrength > Fix64.Zero ? rival.WeaponStrength : Fix64.One;
            if (threatened.Defenses.Trenches && Believed(rival, war15)) attackPerFigure = Fix64.FromInt(9);
            Fix64 attack = Fix64.FromInt(party.PartySize) * attackPerFigure;
            Fix64 defense = threatened.DefendingStrength * threatened.Defenses.Multiplier();
            if (defense <= Fix64.Zero || attack < defense * Fix64.FromRatio(3, 2)) continue;

            int target = party.FromSettlement;
            bool hasRocket = v.Own.ModernNuclearRocketSettlement >= 0 && inq17 >= 0 && v.OwnDone(inq17);
            int launch = -1;
            NuclearDelivery delivery = NuclearDelivery.Bomber;
            Fix64 hitChance = Fix64.Zero;
            if (hasRocket)
            {
                launch = v.Own.ModernNuclearRocketSettlement;
                delivery = NuclearDelivery.Rocket;
                hitChance = Fix64.One;
            }
            else
            {
                int bestAirfieldDistance = int.MaxValue;
                foreach (OwnSettlement airfield in v.Own.Settlements)
                {
                    if (!airfield.ModernNuclearBomberReady || war15 < 0 || !v.OwnDone(war15) || trn15 < 0 || !v.OwnDone(trn15)) continue;
                    int distance = HexGrid.Distance(airfield.Tile, source.Tile, v.Belief.Map.Width);
                    if (distance > 25 || distance > bestAirfieldDistance || distance == bestAirfieldDistance && airfield.Index > launch) continue;
                    launch = airfield.Index;
                    bestAirfieldDistance = distance;
                    delivery = NuclearDelivery.Bomber;
                    // Assume the maximum documented radar interception chance even when the Strategist cannot confirm
                    // coverage, so fogged radar cannot make a first-use forecast optimistic.
                    hitChance = Fix64.Half;
                }
            }
            if (launch < 0 || hitChance <= Fix64.Zero) continue;

            // A campaign can gather figures from settlements around its origin, so price only a conservative lower
            // estimate of fighters contributed by the freshly seen origin city. The strike removes 60% of that group.
            if (source.FightersEstimate <= 0) continue;
            Fix64 originForce = Fix64.Min(Fix64.FromInt(party.PartySize), Fix64.FromInt(source.FightersEstimate) * Fix64.FromRatio(45, 100));
            Fix64 attackRemoved = originForce * attackPerFigure * Fix64.FromRatio(6, 10) * hitChance;
            Fix64 afterStrike = attack - attackRemoved;
            if (afterStrike >= defense) continue;

            int threatenedPopulation = eliminationThreat ? v.Own.Population : threatened.Population;
            Fix64 avoidedLoss = Fix64.FromInt(threatenedPopulation) * s.LifeLegacy * hitChance;
            Fix64 currentFactor = v.Own.ModernNuclearLegacyFactor;
            Fix64 nextFactor = v.Own.ModernNuclearLegacyFactorAfterFirstUse;
            Fix64 unadjustedLegacy = currentFactor > Fix64.Zero ? v.Own.Legacy / currentFactor : v.Own.Legacy;
            Fix64 firstUsePrice = Fix64.Max(Fix64.Zero, unadjustedLegacy * (currentFactor - nextFactor));
            Fix64 retaliationPrice = ExpectedNuclearReplyLoss(v, pair, rival, war15, trn15, inq17, s.LifeLegacy);
            Fix64 value = avoidedLoss - firstUsePrice - retaliationPrice;
            if (value <= bestValue) continue;

            bestTarget = target;
            bestLaunch = launch;
            bestDelivery = delivery;
            bestValue = value;
            bestTargetBelievedDef14 = knownSecondStrike;
            bestReason = $"assault on {(eliminationThreat ? "last settlement" : "capital")} arrives in {party.ArriveSeason - v.Season} seasons; projected attack {F2(attack / defense)}x defense falls to {F2(afterStrike / defense)}x after strike; expected Legacy saved {F2(avoidedLoss)} exceeds first-use price {F2(firstUsePrice)} and nuclear reply {F2(retaliationPrice)}; targetDEF14Belief={bestTargetBelievedDef14.ToString().ToLowerInvariant()}";
        }

        if (bestTarget < 0 || !act.NuclearStrike(bestTarget, bestLaunch, bestDelivery)) return;
        v.Note("NuclearFirstUse", bestTarget, bestLaunch, bestValue,
            $"emergency first use by {bestDelivery}; {bestReason}");
    }

    private static Fix64 ExpectedNuclearReplyLoss(StrategistView v, PairView rivalPair, RivalBelief rival,
        int war15, int trn15, int inq17, Fix64 lifeLegacy)
    {
        int seasonsSinceTest = rivalPair.NuclearTestSeason >= 0 ? v.Season - rivalPair.NuclearTestSeason : rivalPair.NuclearHasStruck ? 0 : -1;
        if (seasonsSinceTest < 0 || seasonsSinceTest < 8 && !rivalPair.NuclearHasStruck && !rivalPair.NuclearWarheadsKnown) return Fix64.Zero;
        bool canDeliver = rivalPair.NuclearHasStruck || Believed(rival, inq17) || Believed(rival, war15) && Believed(rival, trn15);
        if (!canDeliver) return Fix64.Zero;

        OwnSettlement? largest = null;
        foreach (OwnSettlement settlement in v.Own.Settlements)
            if (largest is null || settlement.Population > largest.Population) largest = settlement;
        if (largest is null) return Fix64.Zero;
        // The count is hidden; estimate one deliverable warhead per eight seasons after the public test. A staffed
        // intelligence service or arms-control treaty reveals the exact stock; a strike proves delivery capability.
        Fix64 believedWarheads = rivalPair.NuclearWarheadsKnown
            ? rivalPair.NuclearWarheads
            : Fix64.FromInt(Math.Max(1, seasonsSinceTest / 8));
        if (believedWarheads <= Fix64.Zero) return Fix64.Zero;
        return Fix64.FromRatio(6, 10) * Fix64.FromInt(largest.Population) * lifeLegacy * believedWarheads;
    }

    private static NuclearReplyValuation DiagnoseNuclearReply(StrategistView v, PairView pair, RivalBelief rival,
        int war15, int trn15, int inq17, Fix64 lifeLegacy, bool directDefender, RivalMemory memory)
    {
        int publicTestAge = pair.NuclearTestSeason >= 0 ? v.Season - pair.NuclearTestSeason : pair.NuclearHasStruck ? 0 : -1;
        bool def14Believed = Believed(rival, v.Catalog.IndexOf("DEF-14"));
        Fix64 believedWarheads = pair.NuclearWarheadsKnown
            ? pair.NuclearWarheads
            : publicTestAge >= 0 ? Fix64.FromInt(Math.Max(1, publicTestAge / 8)) : Fix64.Zero;
        bool canDeliver = pair.NuclearHasStruck || Believed(rival, inq17) || Believed(rival, war15) && Believed(rival, trn15);
        Fix64 replyLoss = Fix64.Zero;
        if (publicTestAge >= 0 && !(publicTestAge < 8 && !pair.NuclearHasStruck && !pair.NuclearWarheadsKnown) &&
            canDeliver && believedWarheads > Fix64.Zero)
        {
            OwnSettlement? largest = null;
            foreach (OwnSettlement settlement in v.Own.Settlements)
                if (largest is null || settlement.Population > largest.Population) largest = settlement;
            if (largest is not null)
                replyLoss = Fix64.FromRatio(6, 10) * Fix64.FromInt(largest.Population) * lifeLegacy * believedWarheads;
        }

        if (replyLoss <= Fix64.Zero)
            return new NuclearReplyValuation(Fix64.Zero, Fix64.Zero, believedWarheads,
                pair.NuclearWarheadsKnown, def14Believed, publicTestAge, "none");

        // Direct defenders reach 0.8 after losing a city in this war. A Concord umbrella member uses the ordinary
        // answer chance unless it has already demonstrated nuclear use.
        Fix64 answerChance = pair.NuclearHasStruck ? Fix64.One
            : directDefender && memory.WarCaptures > 0 ? Fix64.FromRatio(8, 10)
            : Fix64.FromRatio(3, 10);
        if (pair.Charter == WorldCharter.Ascendancy) answerChance = Fix64.Min(Fix64.One, answerChance * Fix64.FromRatio(3, 2));
        return new NuclearReplyValuation(replyLoss * answerChance, answerChance, believedWarheads,
            pair.NuclearWarheadsKnown, def14Believed, publicTestAge,
            directDefender ? "direct" : "concord-umbrella");
    }

    private static NuclearReplyValuation ExpectedConventionalWarReplyCost(StrategistView v, SeasonRead s, RivalMemory memory,
        PairView pair, RivalBelief rival, int war15, int trn15, int inq17)
    {
        NuclearReplyValuation best = DiagnoseNuclearReply(v, pair, rival, war15, trn15, inq17,
            s.LifeLegacy, directDefender: true, memory);
        if (pair.CollectiveSecurityPactId < 0) return best;

        int def14 = v.Catalog.IndexOf("DEF-14");
        if (def14 < 0) return best;
        foreach (PairView member in v.Own.Others)
        {
            if (member.Civ == pair.Civ || member.CollectiveSecurityPactId != pair.CollectiveSecurityPactId ||
                member.Charter != WorldCharter.Concord || member.NuclearAggressor ||
                (uint)member.Civ >= (uint)v.Belief.Rivals.Length) continue;

            RivalBelief memberBelief = v.Belief.Rivals[member.Civ];
            if (!Believed(memberBelief, def14)) continue;
            NuclearReplyValuation umbrella = DiagnoseNuclearReply(v, member, memberBelief, war15, trn15, inq17,
                s.LifeLegacy, directDefender: false, memory);
            if (umbrella.ExpectedCost > best.ExpectedCost) best = umbrella;
        }
        return best;
    }

    private static BeliefSettlement? FreshSettlement(RivalBelief rival, int settlement, int season)
    {
        foreach (BeliefSettlement belief in rival.Settlements)
            if (belief.Settlement == settlement && season - belief.LastSeenSeason is >= 0 and <= 1) return belief;
        return null;
    }

}
