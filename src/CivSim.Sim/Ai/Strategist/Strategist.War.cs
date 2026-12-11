using System;
using System.Collections.Generic;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Randomness;
using CivSim.Sim.World;

namespace CivSim.Sim.Ai;

public sealed partial class Strategist
{
    // ---- war options (14 §6.2, §6.3) --------------------------------------------------------

    private static readonly ulong OccupationReliefStream = Hash64.OfString("strategist.assault.occupation-relief");

    /// <summary>
    /// For every contacted rival, the best settlement to take: projected force ratio at arrival against its believed
    /// defenders and walls (≥ 1.5 without a palisade, ≥ 1.8 with an inferred palisade, ≥ 2.0 with an observed one),
    /// a Monte Carlo of the assault and occupation hold against
    /// relief, and the war's value in Legacy over the horizon, less its casualties and reputation cost.
    /// </summary>
    private void ReadWarOptions(StrategistView v, SeasonRead s, IStrategistActions act)
    {
        int width = v.Belief.Map.Width;
        int trials = StrategistTuning.Trials(v.Profile);
        int ownCount = Math.Max(1, v.Own.Settlements.Count);
        int ownAvgPop = Math.Max(1, v.Own.Population / ownCount);
        // A settlement's worth of land: own Dominion a year ÷ own settlements (a fair share of the 100 a year if unknown yet).
        Fix64 perYear = _dominionRate * 4;
        if (perYear <= Fix64.Zero) perYear = StrategistTuning.DominionPerYear / Math.Max(2, _civs);
        Fix64 landPerSettlement = perYear / ownCount;

        for (int o = 0; o < _civs; o++)
        {
            if (o == v.Civ) continue;
            RivalRead read = s.Rivals[o];
            PairView p = v.Own.Others[o];
            RivalMemory m = _memory[o];
            if (p.AtWar) RecordWarCapture(v, o, m);
            if (!read.Contacted || p.Allied || p.CollectiveSecurityPartner)
            {
                CampaignEvaluationObserverForDiagnostics?.Invoke(new CampaignEvaluationDiagnostic(v.Civ, o, v.Season,
                    -1, -1, -1, -1, 0, 0, Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero, false, false, false,
                    p.Allied ? "not-evaluated: rival allied" : p.CollectiveSecurityPartner ? "not-evaluated: collective-security partner" : "not-evaluated: no contact",
                    "globalForce=not-evaluated", NuclearReplyValuation.None));
                continue;
            }
            WarOption? best = null;
            List<Site> warTargets = SelectWarTargets(read.Sites, StrategistTuning.RaidTargetsConsidered);
            List<WarOption>? diagnosticOptions = CampaignEvaluationObserverForDiagnostics is null
                ? null : new List<WarOption>(warTargets.Count);
            if (warTargets.Count == 0)
                CampaignEvaluationObserverForDiagnostics?.Invoke(new CampaignEvaluationDiagnostic(v.Civ, o, v.Season,
                    -1, -1, -1, -1, 0, 0, Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero, false, false, false,
                    "not-evaluated: no fresh known campaign target", "globalForce=not-evaluated", NuclearReplyValuation.None));
            foreach (Site site in warTargets)
            {
                WarOption option = EvaluateAssault(v, s, read, m, site, width, trials, landPerSettlement, ownAvgPop);
                option.TacticallyViable = option.Feasible;
                ApplyLaunchBlockers(v, s, read, option, width);
                TraceSiegeCampaignCandidate(v, read, site, option, width, selected: true);
                if (CampaignEvaluationObserverForDiagnostics is not null)
                    option.GlobalForceDiagnostic = FormatGlobalForceUpperBound(v, read, option, width);
                diagnosticOptions?.Add(option);
                if (best is null || (option.Feasible && !best.Feasible) ||
                    (option.Feasible == best.Feasible && option.TacticallyViable && !best.TacticallyViable) ||
                    (option.Feasible == best.Feasible && option.TacticallyViable == best.TacticallyViable && option.Value > best.Value))
                    best = option;
            }
            if (diagnosticOptions is not null)
                foreach (WarOption option in diagnosticOptions)
                    CampaignEvaluationObserverForDiagnostics!(new CampaignEvaluationDiagnostic(v.Civ, o, v.Season,
                        option.Settlement, option.Tile, option.OriginSettlement, option.AlternateOriginSettlement, option.Attackers,
                        option.AlternateOriginAttackers, option.Ratio, option.Required, option.CaptureChance,
                        option.Value, option.TacticallyViable, option.Feasible, ReferenceEquals(option, best), option.Why,
                        option.GlobalForceDiagnostic, option.NuclearReply, option.ValueWithoutNuclearReply,
                        option.NuclearReplyValueDelta, option.NuclearReplyValueMultiplier));
            if (SiegeCampaignObserverForDiagnostics is not null)
                foreach (Site site in read.Sites)
                {
                    bool selected = false;
                    foreach (Site selectedSite in warTargets)
                        if (selectedSite.Settlement == site.Settlement) { selected = true; break; }
                    if (!selected) TraceSiegeCampaignCandidate(v, read, site, option: null, width: width, selected: false);
                }
            if (best is null) continue;
            // Windows: strike before the rival's walls arrive, or while it is in distress (14 §6.2).
            RivalBelief r = v.Belief.Rivals[o];
            Fix64 window = Fix64.Zero;
            if (Believed(r, _def02) && !Believed(r, _def03) && r.Era >= 2) window += Fix64.FromRatio(15, 100);
            if (m.FieldTrend > Fix64.Zero && read.Field > Fix64.Zero && m.FieldTrend * 8 > read.Field / 10) window += Fix64.FromRatio(10, 100);
            foreach (Site site in read.Sites) if (site.Distress) { window += Fix64.FromRatio(10, 100); break; }
            // Legend times a war for when the target's fighters are away on raids or assaults (14 §7.3).
            if (v.Profile.Opponent == OpponentModel.FullCoalition && r.PartiesAwaySeen > 0) window += StrategistTuning.CommittedElsewhereWindow;
            best.Window = window;
            read.War = best;
            if (s.BestWar is null || (best.Feasible && !s.BestWar.Feasible) ||
                (best.Feasible == s.BestWar.Feasible && best.Value > s.BestWar.Value)) s.BestWar = best;
        }
    }

    /// <summary>
    /// Keep the nearest targets and reserve one evaluation for the weakest fresh settlement. Input must retain
    /// ReadSites' nearest-own-distance then settlement-id ordering so equal defenses prefer the nearer site.
    /// </summary>
    internal static List<Site> SelectWarTargets(IReadOnlyList<Site> sites, int limit)
    {
        if (limit <= 0 || sites.Count == 0) return new List<Site>();

        var fresh = new List<Site>(sites.Count);
        foreach (Site site in sites)
            if (site.Stale <= StrategistTuning.StaleSeasons) fresh.Add(site);
        if (fresh.Count <= limit) return fresh;
        if (limit == 1) return new List<Site> { fresh[0] };

        int nearestCount = limit - 1;
        var selected = fresh.GetRange(0, nearestCount);
        Site weakest = fresh[nearestCount];
        Fix64 weakestDefense = weakest.DefendStrength * weakest.Defenses.Multiplier();
        for (int i = nearestCount + 1; i < fresh.Count; i++)
        {
            Site candidate = fresh[i];
            Fix64 defense = candidate.DefendStrength * candidate.Defenses.Multiplier();
            // read.Sites is ordered by distance then settlement id, so leaving equal values untouched is deterministic.
            if (defense < weakestDefense)
            {
                weakest = candidate;
                weakestDefense = defense;
            }
        }
        selected.Add(weakest);
        return selected;
    }

    private void ApplyLaunchBlockers(StrategistView v, SeasonRead s, RivalRead read, WarOption option, int width,
        IReadOnlyList<SettlementDeparture>? departureOverride = null)
    {
        if (!option.Feasible) return;
        PairView pair = v.Own.Others[read.Civ];
        // Truces are kept unless breaking pays by a wide margin (14 §7.2).
        if (pair.InTruce && !pair.AtWar && option.Value < StrategistTuning.PactBreakMargin * StrategistTuning.TruceBreakLegacy)
        {
            option.Feasible = false;
            option.Why = "a truce holds and breaking it would not pay";
            return;
        }
        // Never leave a settlement next to another known raider needlessly weak (14 §6.4).
        for (int x = 0; x < _civs; x++)
            if (x != v.Civ && x != read.Civ && s.Rivals[x].EffectiveThreat >= StrategistTuning.ThreatNoticeAt * 2)
            {
                option.Feasible = false;
                option.Why = $"civ {x} threatens us (threat {F2(s.Rivals[x].EffectiveThreat)})";
                return;
            }
        // Evaluate the counterattack against the home army left by this exact target's proposed campaign.
        IReadOnlyList<SettlementDeparture> departures = departureOverride ?? CampaignDepartures(v, option.Tile, width);
        (Fix64 reply, OwnSettlement? exposed) = CounterThreat(v, read, width, departures, option.Settlement);
        if (exposed is not null)
        {
            option.Feasible = false;
            option.Why = $"civ {read.Civ}'s army ({F1(reply)}) could take our settlement {exposed.Index} after the campaign leaves";
            return;
        }
        // Declaring needs hostile Relations or the Raid posture (13 §8.1): without either, and without the Posture lever, no war.
        bool declarable = pair.AtWar || pair.Relations < Diplomacy.HostileBelow || v.Own.Posture == Posture.Raid || Done(v, _gov02);
        if (!declarable)
        {
            option.Feasible = false;
            option.Why = $"war would pay ({option.Why}) but Relations {pair.Relations} are not hostile and there is no Raid posture";
        }
    }

    /// <summary>
    /// The strongest locally gatherable rival force (up to 60% of each settlement's fighters, never fewer than four
    /// left at home) and the weakest post-departure own settlement in its reach that it could storm at 1.5 ratio after
    /// nearby relief, or null.
    /// </summary>
    private List<SettlementDeparture> CampaignDepartures(StrategistView v, int targetTile, int width)
    {
        // OwnViewBuilder appends settlements in ascending settlement id. Keep that order in this
        // compact list so all lookups are deterministic and do not depend on a hash collection.
        var departures = new List<SettlementDeparture>(v.Own.Settlements.Count);
        OwnSettlement? origin = BestCampaignOrigin(v, targetTile, width);
        if (origin is null) return departures;
        foreach (OwnSettlement settlement in v.Own.Settlements)
        {
            if (HexGrid.Distance(settlement.Tile, origin.Tile, width) > StrategistTuning.ArmyGatherRange) continue;
            int allowed = Math.Max(0, Math.Min(settlement.Fighters - PoliticsSystem.CampaignHomeReserve, settlement.Fighters * 6 / 10));
            if (allowed > 0) departures.Add(new SettlementDeparture(settlement.Index, allowed));
        }
        return departures;
    }

    private string FormatGlobalForceUpperBound(StrategistView v, RivalRead read, WarOption option, int width)
    {
        if (option.OriginSettlement < 0)
            return "globalForce=unavailable";
        OwnSettlement? origin = v.Own.SettlementAt(option.OriginSettlement);
        if (origin is null) return "globalForce=unavailable";

        int globalAttackers = 0, outsideAttackers = 0;
        Fix64 globalForce = Fix64.Zero, outsideForce = Fix64.Zero;
        var departures = new List<SettlementDeparture>(v.Own.Settlements.Count);
        foreach (OwnSettlement settlement in v.Own.Settlements)
        {
            if (settlement.Fighters <= 0) continue;
            int allowed = Math.Max(0, Math.Min(settlement.Fighters - PoliticsSystem.CampaignHomeReserve,
                settlement.Fighters * 6 / 10));
            if (allowed <= 0) continue;
            Fix64 perFighter = settlement.AttackingStrength / settlement.Fighters * StrategistTuning.PartyPickBonus;
            Fix64 settlementForce = perFighter * allowed;
            globalAttackers += allowed;
            globalForce += settlementForce;
            if (HexGrid.Distance(settlement.Tile, origin.Tile, width) > StrategistTuning.ArmyGatherRange)
            {
                outsideAttackers += allowed;
                outsideForce += settlementForce;
            }
            departures.Add(new SettlementDeparture(settlement.Index, allowed));
        }

        Fix64 globalRatio = option.BelievedDefense > Fix64.Zero
            ? globalForce / option.BelievedDefense : Fix64.FromInt(10);
        (Fix64 counterArmy, OwnSettlement? exposed) = CounterThreat(v, read, width, departures, option.Settlement);
        string exposure = exposed is null ? "none" : $"s{exposed.Index}";
        return $"globalForceUpperBound=attackers:{globalAttackers};force:{F2(globalForce)};" +
            $"outsideGather:{outsideAttackers}/{F2(outsideForce)};ratio:{F2(globalRatio)}/{F2(option.Required)};" +
            $"sameBelievedDefense:{F2(option.BelievedDefense)};counterExposureBlocked:{exposed is not null};" +
            $"counterExposureSite:{exposure};counterArmy:{F1(counterArmy)}";
    }

    private static List<SettlementDeparture> RaidDepartures(OwnSettlement origin, int partySize)
    {
        int leaving = Math.Min(Math.Max(0, origin.Fighters - 4), Math.Max(0, partySize));
        var departures = new List<SettlementDeparture>(1);
        if (leaving > 0) departures.Add(new SettlementDeparture(origin.Index, leaving));
        return departures;
    }

    internal readonly record struct SettlementDeparture(int Settlement, int Fighters);

    private OwnSettlement? BestCampaignOrigin(StrategistView v, int targetTile, int width)
    {
        if (!UseMaxCampaignOriginForDiagnostics) return BestOrigin(v, targetTile, width);
        var candidates = new List<CampaignOriginCandidate>(v.Own.Settlements.Count);
        foreach (OwnSettlement settlement in v.Own.Settlements)
            candidates.Add(new CampaignOriginCandidate(settlement.Index, settlement.Tile, settlement.Adults, settlement.Fighters));
        int selected = CampaignOriginSelector.BestOrigin(candidates, targetTile, width);
        return v.Own.SettlementAt(selected);
    }

    private static int DepartingFighters(OwnSettlement settlement, IReadOnlyList<SettlementDeparture> departures)
    {
        // The list is ascending by settlement id; stop at the matching id or its insertion point.
        foreach (SettlementDeparture departure in departures)
        {
            if (departure.Settlement == settlement.Index) return departure.Fighters;
            if (departure.Settlement > settlement.Index) break;
        }
        return 0;
    }

    private static Fix64 ResidualDefense(OwnSettlement settlement, IReadOnlyList<SettlementDeparture> departures)
    {
        int leaving = DepartingFighters(settlement, departures);
        if (settlement.Fighters <= 0 || leaving <= 0) return settlement.DefendingStrength;
        // OwnView exposes aggregate defense rather than per-fighter defense. Estimate the departing share from that
        // aggregate; using attacking strength here can erase the whole garrison when attack ratings exceed defense.
        Fix64 leavingShare = Fix64.Min(Fix64.One,
            Fix64.FromRatio(leaving, settlement.Fighters) * StrategistTuning.PartyPickBonus);
        Fix64 leavingStrength = settlement.DefendingStrength * leavingShare;
        return Fix64.Max(Fix64.Zero, settlement.DefendingStrength - leavingStrength);
    }

    /// <summary>
    /// Runtime advances an occupation in its arrival season before advancing each required holding season, so relief
    /// gets one check on arrival plus one per season held before capture.
    /// </summary>
    internal static int OccupationReliefChecks(int targetPopulation) => Captures.OccupationSeasons(targetPopulation) + 1;

    private (Fix64 Army, OwnSettlement? Exposed) CounterThreat(StrategistView v, RivalRead read, int width,
        IReadOnlyList<SettlementDeparture> departures, int neutralizedSettlement = -1)
    {
        int range = StrategistTuning.RaidRangeReaches * Math.Max(6, read.Reach);
        Fix64 exposedArmy = Fix64.Zero;
        OwnSettlement? weakest = null;
        Fix64 weakestDefense = Fix64.MaxValue;
        foreach (OwnSettlement o in v.Own.Settlements)
        {
            // A counterattack is one campaign gathered around one settlement, just like our own assaults. Pooling all
            // known sites exaggerates distant rival colonies that cannot join the same field army.
            Fix64 army = Fix64.Zero;
            foreach (Site origin in read.Sites)
            {
                if (origin.Settlement == neutralizedSettlement || HexGrid.Distance(o.Tile, origin.Tile, width) > range) continue;
                Fix64 localArmy = Fix64.Zero;
                foreach (Site contributor in read.Sites)
                {
                    if (contributor.Settlement == neutralizedSettlement ||
                        HexGrid.Distance(origin.Tile, contributor.Tile, width) > StrategistTuning.ArmyGatherRange) continue;
                    int available = Math.Max(0, Math.Min(contributor.Fighters - PoliticsSystem.CampaignHomeReserve, contributor.Fighters * 6 / 10));
                    localArmy += contributor.PerAttack * available;
                }
                if (localArmy > army) army = localArmy;
            }
            if (army <= Fix64.Zero) continue;

            Fix64 residual = ResidualDefense(o, departures);
            Fix64 defense = residual * o.Defenses.Multiplier();
            if (army < defense * StrategistTuning.WarRatio * StrategistTuning.CounterMargin || defense >= weakestDefense) continue;
            // Sister settlements within relief range break an occupation (13 §8.2): they bring 60% of their fighters.
            Fix64 relief = Fix64.Zero;
            foreach (OwnSettlement sister in v.Own.Settlements)
            {
                if (ReferenceEquals(sister, o) || sister.Fighters <= 0 || HexGrid.Distance(sister.Tile, o.Tile, width) > StrategistTuning.ReliefRange) continue;
                int sent = DepartingFighters(sister, departures);
                int remaining = Math.Max(0, sister.Fighters - sent);
                int available = Math.Max(0, Math.Min(remaining - 2, remaining * 6 / 10));
                relief += sister.AttackingStrength * available / sister.Fighters * StrategistTuning.PartyPickBonus;
            }
            if (relief >= army * StrategistTuning.ReliefCover) continue;
            weakestDefense = defense;
            weakest = o;
            exposedArmy = army;
        }
        return (exposedArmy, weakest);
    }

    private WarOption EvaluateAssault(StrategistView v, SeasonRead s, RivalRead read, RivalMemory m, Site site, int width, int trials,
        Fix64 landPerSettlement, int ownAvgPop, IReadOnlyList<Fighter>? hostOverride = null,
        IReadOnlyList<SettlementDeparture>? departureOverride = null)
    {
        bool stoneWalls = StoneWallsSeen(v, read.Civ, site.Settlement);
        var option = new WarOption { Civ = read.Civ, Settlement = site.Settlement, Tile = site.Tile, Palisade = site.Defenses.Palisade };
        option.Required = !option.Palisade ? StrategistTuning.WarRatio
            : site.PalisadeInferred ? StrategistTuning.WarRatioInferredPalisade
            : StrategistTuning.WarRatioPalisade;
        bool modernTanksBreakTrenches = v.ModernChapter && site.Defenses.Trenches && Done(v, _war15);
        Defenses assaultDefenses = modernTanksBreakTrenches
            ? site.Defenses with { Trenches = false }
            : site.Defenses;
        OwnSettlement? origin = BestCampaignOrigin(v, site.Tile, width);
        if (origin is null) { option.Why = "no settlement to march from"; return option; }
        option.OriginSettlement = origin.Index;
        option.Travel = HexGrid.Distance(origin.Tile, site.Tile, width);
        int seasons = Math.Max(1, (option.Travel + PoliticsSystem.TilesPerSeason - 1) / PoliticsSystem.TilesPerSeason);
        Fix64 growth = Fix64.One;
        if (m.FieldTrend > Fix64.Zero && read.Field > Fix64.Zero) growth += m.FieldTrend * seasons / read.Field;
        Fix64 believedDefense = site.DefendStrength * assaultDefenses.Multiplier() * growth;
        option.BelievedDefense = believedDefense;

        // The field army: up to 60% of the fighters of every own settlement within the campaign gather radius, strongest first.
        _a.Clear();
        Fix64 force = Fix64.Zero;
        if (hostOverride is not null)
        {
            foreach (Fighter fighter in hostOverride) { _a.Add(fighter); force += fighter.Strength; }
        }
        else
            foreach (OwnSettlement o in v.Own.Settlements)
            {
                if (HexGrid.Distance(o.Tile, origin.Tile, width) > StrategistTuning.ArmyGatherRange || o.Fighters <= 0) continue;
                int allowed = Math.Max(0, Math.Min(o.Fighters - PoliticsSystem.CampaignHomeReserve, o.Fighters * 6 / 10));
                Fix64 each = o.AttackingStrength / o.Fighters * StrategistTuning.PartyPickBonus;
                for (int i = 0; i < allowed; i++) { _a.Add(new Fighter(2_000_000 + _a.Count, each)); force += each; }
            }
        if (modernTanksBreakTrenches)
        {
            force = Fix64.Zero;
            for (int i = 0; i < _a.Count; i++)
            {
                _a[i] = _a[i] with { Strength = Fix64.FromInt(9) };
                force += _a[i].Strength;
            }
        }
        option.Attackers = _a.Count;
        option.AttackForce = force;
        if (_a.Count < PoliticsSystem.CampaignMinimumAttackers)
        {
            (option.AlternateOriginAttackers, option.AlternateOriginSettlement) = MaxAlternateOriginAttackers(v, width, origin.Index);
            option.Why = $"army of {_a.Count} too small to launch a campaign (need {PoliticsSystem.CampaignMinimumAttackers}; {Captures.MinHolders} holders must remain after battle); " +
                         $"best alternate rally origin yields {option.AlternateOriginAttackers} attackers";
            return option;
        }

        // E3 stone walls turn an assault order into an investment. A wall sighting belongs to this settlement only;
        // never infer it from the rival-wide technology/structure evidence. Stores are not in the belief view, so
        // investment prospects are admitted only for a visibly distressed target, a supplied host, and a force with
        // a substantial margin over the investment threshold. The resulting value is a conservative planning proxy,
        // not a claim about the target's stores or a predicted capitulation season.
        if (stoneWalls)
            return EvaluateInvestment(v, s, read, m, site, origin, option, force, width, landPerSettlement);

        // Nearby settlements do not join the initial assault defense; their relief forces fight during occupation below.
        // Projected at arrival: the rival's believed growth over the march (14 §6.2).
        option.Ratio = believedDefense > Fix64.Zero ? force / believedDefense : Fix64.FromInt(10);
        if (option.Ratio < option.Required * Fix64.FromRatio(9, 10))
        {
            option.Why = $"force ratio {F2(option.Ratio)} < {F2(option.Required)}{(option.Palisade ? " (palisade)" : "")}";
            return option;
        }

        Uniform(_b, site.Fighters, site.PerDefend, 0);
        int taken = 0, deaths = 0, wounded = 0;
        ulong stream = Hash64.Combine(Hash64.Combine(AssaultStream, (ulong)(v.Civ * 64 + read.Civ)), (ulong)site.Settlement);
        stream = Hash64.Combine(stream, (ulong)v.Season);
        List<Fighter> reliefTemplate = BuildOccupationRelief(read.Sites, site, width);
        int occupationReliefChecks = OccupationReliefChecks(site.Population);
        for (int t = 0; t < trials; t++)
        {
            ulong assaultTrialStream = Hash64.Combine(stream, (ulong)t);
            BattleResult b = Captures.Assault(_a, _b, assaultDefenses, childrenInside: true, v.MatchSeed, assaultTrialStream);
            deaths += b.AttackerDead.Count;
            wounded += b.AttackerWounded.Count;
            if (!Captures.CanHold(b)) continue;

            List<Fighter> holders = UnhurtFighters(_a, b.AttackerDead, b.AttackerWounded);
            List<Fighter> reliefForce = new(reliefTemplate);
            bool held = true;
            for (int step = 0; step < occupationReliefChecks; step++)
            {
                // AdvanceOccupations checks the surviving, unwounded holders before each season's relief fight.
                if (holders.Count < Captures.MinHolders) { held = false; break; }
                if (reliefForce.Count == 0) continue;

                ulong reliefStream = OccupationTrialStream(v.Civ, read.Civ, site.Settlement, v.Season, t, step);
                BattleResult reliefBattle = Captures.Assault(reliefForce, holders, Defenses.None, childrenInside: false,
                    v.MatchSeed, reliefStream);
                deaths += reliefBattle.DefenderDead.Count;
                wounded += reliefBattle.DefenderWounded.Count;
                if (reliefBattle.Winner == BattleWinner.Attacker) { held = false; break; }

                // The simulation excludes wounded fighters from the next season's occupation force. Carry forward
                // only unhurt survivors on both sides rather than granting a fresh relief army at each step.
                holders = UnhurtFighters(holders, reliefBattle.DefenderDead, reliefBattle.DefenderWounded);
                reliefForce = UnhurtFighters(reliefForce, reliefBattle.AttackerDead, reliefBattle.AttackerWounded);
            }
            if (held) taken++;
        }
        option.CaptureChance = Fix64.FromRatio(taken, trials);
        option.Deaths = Fix64.FromRatio(deaths, trials);
        option.Wounded = Fix64.FromRatio(wounded, trials);
        option.Casualties = option.Deaths + option.Wounded;

        Fix64 popFactor = Fix64.Clamp(Fix64.FromRatio(Math.Max(1, site.Population), ownAvgPop), Fix64.Half, Fix64.FromInt(2));
        Fix64 gain = option.CaptureChance * landPerSettlement * popFactor * s.HorizonYears;
        Fix64 lifeCost = option.Deaths + option.Wounded * StrategistTuning.WoundedLifeShare;
        PairView pair = v.Own.Others[read.Civ];
        RivalBelief rival = v.Belief.Rivals[read.Civ];
        option.NuclearReply = ExpectedConventionalWarReplyCost(v, s, m, pair, rival,
            v.Catalog.IndexOf("WAR-15"), v.Catalog.IndexOf("TRN-15"), v.Catalog.IndexOf("INQ-17"));
        Fix64 cost = lifeCost * s.LifeLegacy + option.NuclearReply.ExpectedCost +
                     (pair.AtWar ? Fix64.Zero : StrategistTuning.WarReputationLegacy);
        if (v.Own.Others[read.Civ].InTruce) cost += StrategistTuning.TruceBreakLegacy;
        Fix64 closeness = Fix64.Max(Fix64.Half, Fix64.One - Fix64.FromRatio(option.Travel, 50));
        option.Value = (gain - cost) * closeness;
        Fix64 costWithoutReply = lifeCost * s.LifeLegacy +
                                 (pair.AtWar ? Fix64.Zero : StrategistTuning.WarReputationLegacy);
        if (v.Own.Others[read.Civ].InTruce) costWithoutReply += StrategistTuning.TruceBreakLegacy;
        option.ValueWithoutNuclearReply = (gain - costWithoutReply) * closeness;
        option.NuclearReplyValueDelta = option.ValueWithoutNuclearReply - option.Value;
        option.NuclearReplyValueMultiplier = closeness;

        // Supply (14 §6.3): no campaign into a winter the marching settlement cannot feed.
        int lands = (v.Season + seasons - 1) % 4;
        bool hungryWinter = lands >= 2 && origin.LateWinterForecast < StrategistTuning.WinterFoodFloor;
        option.OriginWinter = origin.LateWinterForecast;
        option.LandsSeason = lands;
        option.Feasible = option.Ratio >= option.Required && option.CaptureChance >= StrategistTuning.MinCaptureChance &&
                          option.Value > Fix64.Zero && !hungryWinter;
        option.Why = $"ratio {F2(option.Ratio)} (need {F2(option.Required)}{(option.Palisade ? ", palisade" : "")}), capture {F2(option.CaptureChance)}, " +
                     $"value {F1(option.Value)} Legacy (gain {F1(gain)}, cost {F1(cost)}, expected deaths {F2(option.Deaths)}, wounded {F2(option.Wounded)}, nuclear reply {F1(option.NuclearReply.ExpectedCost)}){(hungryWinter ? ", winter food short" : "")}";
        return option;
    }

    /// <summary>Maximum radius-limited force from another runtime-eligible rally settlement; diagnostic only.</summary>
    private static (int Attackers, int Settlement) MaxAlternateOriginAttackers(StrategistView v, int width, int selectedOrigin)
    {
        int maximum = 0;
        int bestSettlement = -1;
        foreach (OwnSettlement candidate in v.Own.Settlements)
        {
            if (candidate.Index == selectedOrigin || candidate.Adults < 8) continue;
            int attackers = 0;
            foreach (OwnSettlement contributor in v.Own.Settlements)
            {
                if (HexGrid.Distance(contributor.Tile, candidate.Tile, width) > StrategistTuning.ArmyGatherRange) continue;
                attackers += Math.Max(0, Math.Min(contributor.Fighters - PoliticsSystem.CampaignHomeReserve,
                    contributor.Fighters * 6 / 10));
            }
            if (attackers > maximum) { maximum = attackers; bestSettlement = candidate.Index; }
        }
        return (maximum, bestSettlement);
    }

    private static bool StoneWallsSeen(StrategistView v, int civ, int settlement)
    {
        foreach (BeliefSettlement belief in v.Belief.Rivals[civ].Settlements)
            if (belief.Settlement == settlement) return belief.StoneWallsSeen;
        return false;
    }

    private WarOption EvaluateInvestment(StrategistView v, SeasonRead s, RivalRead read, RivalMemory memory, Site site, OwnSettlement origin,
        WarOption option, Fix64 force, int width, Fix64 landPerSettlement)
    {
        int seasons = Math.Max(1, (option.Travel + PoliticsSystem.TilesPerSeason - 1) / PoliticsSystem.TilesPerSeason);
        option.LandsSeason = (v.Season + seasons - 1) % 4;
        option.OriginWinter = origin.LateWinterForecast;
        Fix64 defenders = site.DefendStrength * Fix64.FromRatio(11, 10); // home ground; wall multiplier excluded
        option.BelievedDefense = defenders;
        option.Required = Fix64.FromRatio(15, 10); // margin over the 1.2× hard investment gate
        option.Ratio = defenders > Fix64.Zero ? force / defenders : Fix64.FromInt(10);

        // Nearby rival forces can relieve an investment. Count their available field strength pessimistically.
        Fix64 relief = Fix64.Zero;
        foreach (Site other in read.Sites)
        {
            if (ReferenceEquals(other, site) || HexGrid.Distance(other.Tile, site.Tile, width) > StrategistTuning.ReliefRange) continue;
            int available = Math.Max(0, Math.Min(other.Fighters - 2, other.Fighters * 6 / 10));
            relief += other.PerAttack * available;
        }
        Fix64 relievedDefense = defenders + relief;
        bool supplied = HasKnownSupplyPath(v, site.Tile, width);
        bool hungryWinter = option.LandsSeason >= 2 && origin.LateWinterForecast < StrategistTuning.WinterFoodFloor;
        bool weakReliefMargin = relievedDefense > Fix64.Zero && force < relievedDefense * option.Required;
        // Without target stores, visible distress is the ordinary vulnerability signal. In Fief, a ready cannon
        // train at the rally settlement is a second, own-stock signal for a visible walled target.
        bool powderReady = v.Own.FiefChapter && origin.CannonStock >= Fix64.One && origin.PowderStock >= Fix64.FromRatio(1, 4);
        bool favorable = site.Distress || powderReady;
        option.CaptureChance = Fix64.Zero; // deliberately unknown until target-store beliefs exist
        Fix64 conditionalGain = landPerSettlement * s.HorizonYears;
        PairView pair = v.Own.Others[read.Civ];
        RivalBelief rival = v.Belief.Rivals[read.Civ];
        option.NuclearReply = ExpectedConventionalWarReplyCost(v, s, memory, pair, rival,
            v.Catalog.IndexOf("WAR-15"), v.Catalog.IndexOf("TRN-15"), v.Catalog.IndexOf("INQ-17"));
        Fix64 cost = option.NuclearReply.ExpectedCost + (pair.AtWar ? Fix64.Zero : StrategistTuning.WarReputationLegacy);
        if (v.Own.Others[read.Civ].InTruce) cost += StrategistTuning.TruceBreakLegacy;
        option.Value = favorable ? conditionalGain - cost : Fix64.Zero;
        Fix64 costWithoutReply = pair.AtWar ? Fix64.Zero : StrategistTuning.WarReputationLegacy;
        if (v.Own.Others[read.Civ].InTruce) costWithoutReply += StrategistTuning.TruceBreakLegacy;
        option.ValueWithoutNuclearReply = favorable ? conditionalGain - costWithoutReply : Fix64.Zero;
        option.NuclearReplyValueDelta = option.ValueWithoutNuclearReply - option.Value;
        option.NuclearReplyValueMultiplier = favorable ? Fix64.One : Fix64.Zero;
        option.TacticallyViable = option.Ratio >= option.Required && supplied && favorable && !weakReliefMargin && !hungryWinter && option.Value > Fix64.Zero;
        option.Feasible = option.TacticallyViable;
        option.Why = $"Stone Walls: investment ratio {F2(option.Ratio)} (plan needs {F2(option.Required)}; rules gate {F2(Sieges.MinimumInvestmentRatio)}), " +
                     $"{(supplied ? "supplied" : "no known supply path within 8 tiles")}, " +
                     $"{(site.Distress ? "target distress seen" : powderReady ? "own cannon and powder stock support a breach" : "no distress or siege-stock evidence; target stores unknown")}" +
                     (weakReliefMargin ? $", relief strength {F1(relief)} threatens the host" : "") +
                     (hungryWinter ? ", winter food short" : "") +
                     (option.NuclearReply.ExpectedCost > Fix64.Zero ? $", nuclear reply costs {F1(option.NuclearReply.ExpectedCost)} Legacy" : "") +
                     "; stores are unobserved, so capitulation timing is unknown";
        return option;
    }

    /// <summary>Emits one opt-in row per known settlement without feeding diagnostic state back into policy.</summary>
    private void TraceSiegeCampaignCandidate(StrategistView v, RivalRead read, Site site, WarOption? option,
        int width, bool selected)
    {
        Action<SiegeCampaignDiagnostic>? observer = SiegeCampaignObserverForDiagnostics;
        if (observer is null) return;

        bool wallsSeen = StoneWallsSeen(v, read.Civ, site.Settlement);
        bool evaluated = selected && wallsSeen;
        int originId = option?.OriginSettlement ?? -1;
        int attackers = option?.Attackers ?? 0;
        Fix64 force = option?.AttackForce ?? Fix64.Zero;
        Fix64 ratio = Fix64.Zero;
        bool forceEligible = false, supplyEligible = false, signalEligible = false, reliefEligible = false, winterEligible = false;
        string reason;

        if (!selected) reason = "target_not_selected_by_bounded_target_selector";
        else if (!wallsSeen) reason = "target_visibility_stone_walls_not_seen";
        else
        {
            OwnSettlement? origin = v.Own.SettlementAt(originId);
            Fix64 defenders = site.DefendStrength * Fix64.FromRatio(11, 10);
            Fix64 required = Fix64.FromRatio(15, 10);
            ratio = defenders > Fix64.Zero ? force / defenders : Fix64.FromInt(10);
            forceEligible = attackers >= PoliticsSystem.CampaignMinimumAttackers && ratio >= required;
            supplyEligible = HasKnownSupplyPath(v, site.Tile, width);

            Fix64 relief = Fix64.Zero;
            foreach (Site other in read.Sites)
            {
                if (other.Settlement == site.Settlement || HexGrid.Distance(other.Tile, site.Tile, width) > StrategistTuning.ReliefRange) continue;
                int available = Math.Max(0, Math.Min(other.Fighters - 2, other.Fighters * 6 / 10));
                relief += other.PerAttack * available;
            }
            reliefEligible = defenders + relief <= Fix64.Zero || force >= (defenders + relief) * required;
            bool powderReady = v.Own.FiefChapter && origin is not null && origin.CannonStock >= Fix64.One &&
                               origin.PowderStock >= Fix64.FromRatio(1, 4);
            signalEligible = site.Distress || powderReady;
            int seasons = Math.Max(1, ((option?.Travel ?? 0) + PoliticsSystem.TilesPerSeason - 1) / PoliticsSystem.TilesPerSeason);
            int landsSeason = (v.Season + seasons - 1) % 4;
            Fix64 winterFood = origin?.LateWinterForecast ?? Fix64.Zero;
            winterEligible = !(landsSeason >= 2 && winterFood < StrategistTuning.WinterFoodFloor);

            reason = !forceEligible ? "force" : !supplyEligible ? "path_supply" : !signalEligible ? "distress_stock" :
                !reliefEligible ? "relief" : !winterEligible ? "winter" :
                option is not null && !option.Feasible ? $"launch_blocker:{option.Why}" : "eligible";
        }

        observer(new SiegeCampaignDiagnostic(v.Civ, read.Civ, v.Season, site.Settlement, site.Tile,
            site.Stale <= StrategistTuning.StaleSeasons, wallsSeen, selected, evaluated, originId, attackers,
            ratio, forceEligible, supplyEligible, signalEligible, reliefEligible, winterEligible, reason));
    }

    /// <summary>
    /// Mirrors the simulation's 8-tile walking supply rule using only explored terrain. Unknown tiles are impassable,
    /// so an incomplete map can reject a route but cannot invent a supply line through fog.
    /// </summary>
    private static bool HasKnownSupplyPath(StrategistView v, int target, int width)
    {
        MapKnowledge map = v.Belief.Map;
        var knownTiles = new WorldTile[map.TileCount];
        var explored = new bool[map.TileCount];
        for (int tile = 0; tile < map.TileCount; tile++)
            if (map.TryTile(tile, out WorldTile worldTile)) { knownTiles[tile] = worldTile; explored[tile] = true; }
        bool[] passable = HexGrid.BuildWalkingPassability(knownTiles, width, map.Height);
        for (int tile = 0; tile < passable.Length; tile++) passable[tile] &= explored[tile];
        if (!passable[target]) return false;
        int[] distance = HexGrid.WalkingDistancesFrom(width, map.Height, passable, target);
        foreach (OwnSettlement own in v.Own.Settlements)
            if ((uint)own.Tile < (uint)distance.Length && distance[own.Tile] <= Sieges.SupplyReach(v.Own.FiefChapter)) return true;
        return false;
    }

    private static List<Fighter> BuildOccupationRelief(IReadOnlyList<Site> sites, Site target, int width)
    {
        var relief = new List<Fighter>();
        foreach (Site other in sites)
        {
            if (ReferenceEquals(other, target) || HexGrid.Distance(other.Tile, target.Tile, width) > StrategistTuning.ReliefRange) continue;
            int allowed = Math.Max(0, Math.Min(other.Fighters - 2, other.Fighters * 6 / 10));
            long idBase = 3_000_000L + (long)other.Settlement * 10_000L;
            for (int i = 0; i < allowed; i++) relief.Add(new Fighter(idBase + i, other.PerAttack));
        }
        return relief;
    }

    private static List<Fighter> UnhurtFighters(IReadOnlyList<Fighter> fighters, List<long> dead, List<long> wounded)
    {
        var unhurt = new List<Fighter>(fighters.Count);
        foreach (Fighter fighter in fighters)
            if (!dead.Contains(fighter.Id) && !wounded.Contains(fighter.Id)) unhurt.Add(fighter);
        return unhurt;
    }

    private static void RecordWarCapture(StrategistView v, int targetCiv, RivalMemory memory)
    {
        if (memory.LastAssaultTarget < 0 || v.Own.SettlementAt(memory.LastAssaultTarget) is null) return;
        memory.WarCaptures++;
        memory.LastCaptureSeason = v.Season;
        v.Note("Captured", memory.LastAssaultTarget, targetCiv, Fix64.One,
            $"settlement {memory.LastAssaultTarget} of civ {targetCiv} is ours");
        memory.LastAssaultTarget = -1;
    }

    private static ulong OccupationTrialStream(int attacker, int defender, int target, int season, int trial, int step)
    {
        ulong stream = Hash64.Combine(OccupationReliefStream, (ulong)(attacker * 64 + defender));
        stream = Hash64.Combine(stream, (ulong)target);
        stream = Hash64.Combine(stream, (ulong)season);
        stream = Hash64.Combine(stream, (ulong)trial);
        return Hash64.Combine(stream, (ulong)step);
    }

    // ---- peace (14 §6.3 stop rules, §7.2 symmetric acceptance) ------------------------------

    private void DecidePeace(StrategistView v, SeasonRead s, IStrategistActions act)
    {
        for (int o = 0; o < _civs; o++)
        {
            if (o == v.Civ) continue;
            PairView p = v.Own.Others[o];
            RivalMemory m = _memory[o];
            if (!p.AtWar)
            {
                if (m.WarSince >= 0) ResetWar(m);
                continue;
            }
            if (m.WarSince < 0)
            {
                m.WarSince = v.Season;
                m.WarStartAdults = v.Own.Adults;
                m.WeDeclared = m.WarDeclaredSeason == v.Season;
            }
            // Never quit in the middle of taking a settlement (the order would refuse anyway).
            if (v.Own.AssaultsOnTheRoad > 0 || v.Own.Occupations > 0) continue;

            WarOption? option = s.Rivals[o].War;
            bool winnable = option is { TacticallyViable: true } && option.Value > Fix64.Zero;
            string? why = null;
            bool lossesMount = m.WarStartAdults > 0 &&
                               Fix64.FromInt(v.Own.Adults) < Fix64.FromInt(m.WarStartAdults) * (Fix64.One - StrategistTuning.LossesMount);
            if (lossesMount) why = $"losses mount: adults {v.Own.Adults} from {m.WarStartAdults}";
            else if (m.WarCaptures > 0 && !winnable) why = $"objectives met: {m.WarCaptures} settlement(s) taken, no further target";
            else if (!winnable && !m.WeDeclared) why = $"civ {o} declared war and we cannot win it ({option?.Why ?? "no target seen"}); peace and a truce protect us";
            else if (!winnable) why = $"force ratio gone ({option?.Why ?? "no target seen"})";
            else if (v.Season - m.WarSince >= StrategistTuning.FruitlessWarSeasons && m.WarCaptures == 0 &&
                     option!.Ratio < StrategistTuning.PeaceRatio * option.Required)
                why = $"{v.Season - m.WarSince} seasons of war without a capture";
            if (why is null) continue;
            if (act.MakePeace(o))
            {
                v.Note("Peace", o, -1, option?.Ratio ?? Fix64.Zero, why);
                s.Respond(o, "peace made");
                ResetWar(m);
            }
        }
    }

    private static void ResetWar(RivalMemory m)
    {
        m.WarSince = -1;
        m.WeDeclared = false;
        m.WarCaptures = 0;
        m.LastAssaultTarget = -1;
    }

    // ---- declaring war and campaigning (14 §6.2, §6.3) --------------------------------------

    private void DecideWar(StrategistView v, SeasonRead s, IStrategistActions act)
    {
        for (int o = 0; o < _civs; o++)
        {
            if (o == v.Civ) continue;
            PairView p = v.Own.Others[o];
            RivalMemory m = _memory[o];
            WarOption? option = s.Rivals[o].War;
            bool feasible = option is { Feasible: true } && option.Value > Fix64.Zero;

            if (p.AtWar)
            {
                if (!feasible || s.OrderedLaunch || v.Own.AssaultsOnTheRoad > 0 || v.Own.Occupations > 0) continue;
                if (v.Season - m.LastCaptureSeason < StrategistTuning.PacifySeasons) continue;
                Launch(v, s, act, m, option!);
                continue;
            }
            if (p.CollectiveSecurityPartner) continue;

            bool coalitionWarWindow = v.ModernChapter && _plan == GrandPlan.CoalitionAgainstLeader && _planTarget == o &&
                v.Profile.Opponent == OpponentModel.FullCoalition && v.Belief.Rivals[o].PartiesAwaySeen > 0;
            bool wants = (_plan == GrandPlan.Conquer && _planTarget == o) || coalitionWarWindow;
            if (!wants)
            {
                // Hostile neighbours get their war considered and the refusal explained (14 §11).
                if (p.Contacted && p.Relations < Diplomacy.HostileBelow && option is not null && v.Season - m.LastWarNote >= 4)
                {
                    m.LastWarNote = v.Season;
                    v.Note("WarRejected", option.Settlement, o, option.Ratio, feasible ? $"feasible but not worth the plan ({option.Why})" : option.Why);
                }
                continue;
            }
            if (!feasible)
            {
                if (option is not null && v.Season - m.LastWarNote >= 4)
                {
                    m.LastWarNote = v.Season;
                    v.Note("WarRejected", option.Settlement, o, option.Ratio, option.Why);
                }
                continue;
            }
            s.WarPostureWanted = true;
            // Declaring is allowed when Relations are hostile, under Raid posture, or for an ally (13 §8.1).
            bool allowed = p.Relations < Diplomacy.HostileBelow || v.Own.Posture == Posture.Raid;
            if (!allowed && Done(v, _gov02) && act.SetPosture(Posture.Raid))
            {
                v.Note("Posture", (int)Posture.Raid, (int)v.Own.Posture, option!.Ratio, $"{v.Own.Posture} -> Raid: to declare war on civ {o}");
                _lastPostureChange = v.Season;
                allowed = true;
            }
            if (!allowed)
            {
                if (v.Season - m.LastWarNote >= 4)
                {
                    m.LastWarNote = v.Season;
                    v.Note("WarRejected", option!.Settlement, o, option.Ratio, $"war would pay ({option.Why}) but Relations {p.Relations} are not hostile and there is no Raid posture");
                }
                continue;
            }
            int dip12 = v.Catalog.IndexOf("DIP-12");
            if (v.ModernChapter && v.Own.Charter == WorldCharter.Concord && Done(v, dip12) && !p.AssemblyWarAuthorized)
            {
                if (v.Own.PendingAssemblyMotion is null && act.ProposeAssemblyWar(o))
                    v.Note("AssemblyWar", o, -1, option!.Value,
                        "Concord offensive war requires a public one-use DIP-12 mandate");
                continue;
            }
            if (!act.DeclareWar(o)) continue;
            m.WarDeclaredSeason = v.Season;
            m.WarSince = v.Season;
            m.WeDeclared = true;
            m.WarStartAdults = v.Own.Adults;
            m.WarCaptures = 0;
            v.Note("War", option!.Settlement, o, option.Ratio, $"war on civ {o}: {option.Why}");
            if (!s.OrderedLaunch) Launch(v, s, act, m, option);
        }
    }

    /// <summary>
    /// One Modern air raid per season, selected only from fresh rival sightings during an existing war. The Strategist reads
    /// the exact readiness of its own airfields and no hidden target state; the order path rechecks reach, war and fuel.
    /// </summary>
    private static void DecideModernAirRaid(StrategistView v, IStrategistActions act)
    {
        if (!v.ModernChapter || v.Own.Era < 8) return;
        int war15 = v.Catalog.IndexOf("WAR-15"), trn15 = v.Catalog.IndexOf("TRN-15");
        if (war15 < 0 || trn15 < 0 || !v.OwnDone(war15) || !v.OwnDone(trn15)) return;

        BeliefSettlement? bestTarget = null;
        OwnSettlement? bestLaunch = null;
        int bestPopulation = -1, bestStale = int.MaxValue, bestDistance = int.MaxValue, width = v.Belief.Map.Width;
        foreach (RivalBelief rival in v.Belief.Rivals)
        {
            if (rival.Civ == v.Civ || !v.Own.Others[rival.Civ].AtWar) continue;
            foreach (BeliefSettlement target in rival.Settlements)
            {
                int stale = v.Season - target.LastSeenSeason;
                if (stale < 0 || stale > StrategistTuning.StaleSeasons || target.PopulationEstimate <= 0) continue;
                foreach (OwnSettlement launch in v.Own.Settlements)
                {
                    if (!launch.ModernAirRaidReady) continue;
                    int distance = HexGrid.Distance(launch.Tile, target.Tile, width);
                    if (distance > 25) continue;
                    if (target.PopulationEstimate > bestPopulation ||
                        target.PopulationEstimate == bestPopulation && stale < bestStale ||
                        target.PopulationEstimate == bestPopulation && stale == bestStale && distance < bestDistance ||
                        target.PopulationEstimate == bestPopulation && stale == bestStale && distance == bestDistance &&
                        (bestTarget is null || target.Settlement < bestTarget.Settlement ||
                         target.Settlement == bestTarget.Settlement && launch.Index < bestLaunch!.Index))
                    {
                        bestTarget = target;
                        bestLaunch = launch;
                        bestPopulation = target.PopulationEstimate;
                        bestStale = stale;
                        bestDistance = distance;
                    }
                }
            }
        }

        if (bestTarget is null || bestLaunch is null || !act.AirRaid(bestTarget.Settlement, bestLaunch.Index)) return;
        v.Note("AirRaid", bestTarget.Settlement, bestLaunch.Index, Fix64.FromInt(bestPopulation),
            $"at war; fresh sighting ({bestStale} seasons old), estimated population {bestPopulation}, within range {bestDistance}");
    }

    private static void Launch(StrategistView v, SeasonRead s, IStrategistActions act, RivalMemory m, WarOption option)
    {
        if (!act.Assault(option.Settlement)) return;
        s.OrderedLaunch = true;
        m.LastAssaultSeason = v.Season;
        m.LastAssaultTarget = option.Settlement;
        v.Note("Assault", option.Settlement, option.Civ, option.CaptureChance,
            $"p={F2(option.CaptureChance)} lw={F2(option.OriginWinter)} cold={(option.LandsSeason >= 2 ? 1 : 0)} assault on settlement {option.Settlement} of civ {option.Civ} with {option.Attackers}: {option.Why}");
    }
}
