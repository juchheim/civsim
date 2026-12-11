using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;
using CivSim.Sim.World;

namespace CivSim.Sim.Politics;

/// <summary>Delivery route for an E8 nuclear strike (docs/MVP/43 §6.5.2).</summary>
public enum NuclearDelivery : byte
{
    Bomber = 0,
    Rocket = 1,
}

public sealed partial class PoliticsSystem
{
    private const ulong ModernNuclearStrikeStream = 0x4D4F_444E_5354_524B;
    private const ulong ModernNuclearStrikeHashTag = 0x4D4F_444E_5354_5231;
    private const ulong ModernNuclearUseHashTag = 0x4D4F_444E_5553_4531;
    private const ulong ModernNuclearAccidentStream = 0x4D4F_444E_4143_4349;
    private const ulong ModernArmsControlHashTag = 0x4D4F_444E_4152_4D53;
    private const ulong ModernNuclearCohesionHashTag = 0x4D4F_444E_434F_4845;
    private static readonly Fix64 ModernArmsControlWarheadCap = Fix64.FromInt(3);
    private readonly List<ModernNuclearStrike> _modernNuclearStrikes = new();
    private readonly List<ModernNuclearCohesionEffect> _modernNuclearCohesionEffects = new();
    private int _nextModernNuclearStrikeId;

    private readonly record struct ModernNuclearStrike(int Id, int Attacker, int Defender, int TargetSettlement, int LaunchSettlement, NuclearDelivery Delivery);
    private readonly record struct ModernNuclearCohesionEffect(int Settlement, Fix64 AppliedDelta, int ExpiresSeason);

    /// <summary>Direct AI order path; the same legality and stock checks as a player strike apply.</summary>
    internal bool OrderModernStrikeFromAi(int civ, int targetSettlement, int deliveryValue, int launchSettlement)
    {
        var command = new Command(_tick, (byte)civ, CommandKind.Strike, targetSettlement, deliveryValue, launchSettlement);
        return OrderModernStrike(civ, targetSettlement, deliveryValue, launchSettlement, command, reportFailure: false);
    }

    private bool OrderModernStrike(int civ, int targetSettlement, int deliveryValue, int launchSettlement, in Command command, bool reportFailure = true)
    {
        if (!_research.Rules.IsModern || !Done(civ, _catalog.IndexOf("WAR-16")) ||
            (uint)targetSettlement >= (uint)_sCount || (uint)launchSettlement >= (uint)_sCount ||
            deliveryValue is < (int)NuclearDelivery.Bomber or > (int)NuclearDelivery.Rocket)
        {
            if (reportFailure) Refused(command, targetSettlement, OrderRefusalReason.InvalidTarget);
            return false;
        }

        (int Id, int Civilization, int SiteTile, Fix64 LastFoodSecurity, Fix64 LateWinterFoodForecast, int Fissions) target = _economy.SettlementLite(targetSettlement);
        (int Id, int Civilization, int SiteTile, Fix64 LastFoodSecurity, Fix64 LateWinterFoodForecast, int Fissions) launch = _economy.SettlementLite(launchSettlement);
        int defender = target.Civilization;
        if (defender == civ || defender < 0 || defender >= _civs || _economy.IsFreeFolkSettlement(targetSettlement) ||
            _economy.Population(targetSettlement) <= 0 || launch.Civilization != civ ||
            _economy.IsFreeFolkSettlement(launchSettlement))
        {
            if (reportFailure) Refused(command, targetSettlement, OrderRefusalReason.InvalidTarget);
            return false;
        }
        if (!SightedRecently(civ, targetSettlement) && !ModernAirSurveySeesTile(civ, target.SiteTile))
        {
            if (reportFailure) Refused(command, targetSettlement, OrderRefusalReason.OutOfReach);
            return false;
        }
        if (!_dip.AtWar(civ, defender))
        {
            if (reportFailure) Refused(command, targetSettlement, OrderRefusalReason.RequirementsNotMet);
            return false;
        }
        if (deliveryValue == (int)NuclearDelivery.Bomber && HexGrid.Distance(launch.SiteTile, target.SiteTile, _width) > 25)
        {
            if (reportFailure) Refused(command, targetSettlement, OrderRefusalReason.OutOfReach);
            return false;
        }
        if (!_economy.TrySpendModernNuclearLaunch(civ, launchSettlement, deliveryValue))
        {
            if (reportFailure) Refused(command, targetSettlement, OrderRefusalReason.RequirementsNotMet);
            return false;
        }

        var strike = new ModernNuclearStrike(_nextModernNuclearStrikeId++, civ, defender, targetSettlement, launchSettlement, (NuclearDelivery)deliveryValue);
        _modernNuclearStrikes.Add(strike);
        bool firstUse = !_modernNuclearHasStruck[defender];
        bool retaliationAgainstFirstUser = !firstUse && NuclearAggressorOf(defender);
        _modernNuclearHasStruck[civ] = true;
        if (firstUse)
        {
            if (_modernNuclearFirstUseStrikes[civ] < ushort.MaxValue) _modernNuclearFirstUseStrikes[civ]++;
            ApplyModernNuclearFirstUse(strike);
        }
        else if (retaliationAgainstFirstUser)
        {
            ApplyModernNuclearRetaliationRelations(civ, defender);
        }
        AddNuclearStrikeEvent(strike, PoliticsEventKind.NuclearStrikeLaunched);
        return true;
    }

    private bool OrderModernArmsControlTreaty(int civ, int partner, in Command command)
    {
        if (!_research.Rules.IsModern || (uint)civ >= (uint)_civs || (uint)partner >= (uint)_civs || partner == civ ||
            _p.Dip13 < 0 || !Done(civ, _p.Dip13) || !Done(partner, _p.Dip13) ||
            !Done(civ, _catalog.IndexOf("WAR-16")) || !Done(partner, _catalog.IndexOf("WAR-16")) ||
            !_dip.Contacted(civ, partner) || _dip.AtWar(civ, partner) || _dip.Relations(civ, partner) < 0 ||
            ArmsControlPartnerOf(civ) >= 0 || ArmsControlPartnerOf(partner) >= 0 ||
            NuclearWarheadCount(civ) > ModernArmsControlWarheadCap || NuclearWarheadCount(partner) > ModernArmsControlWarheadCap)
            return false;

        _modernArmsControlPartner[civ] = partner;
        _modernArmsControlPartner[partner] = civ;
        _events.Add(new PoliticsEvent(_tick, (byte)civ, PoliticsEventKind.ArmsControlTreatySigned, partner, 3, 0));
        _events.Add(new PoliticsEvent(_tick, (byte)partner, PoliticsEventKind.ArmsControlTreatySigned, civ, 3, 0));
        return true;
    }

    /// <summary>Apply the diplomatic consequence of a public WAR-16 test to non-partners who know the tester.</summary>
    private void ApplyModernNuclearTestConsequences(long tick)
    {
        if (!_research.Rules.IsModern) return;
        int war16 = _catalog.IndexOf("WAR-16");
        if (war16 < 0) return;

        for (int tester = 0; tester < _civs; tester++)
        {
            if (!Done(tester, war16) || _research.CompletedTick(tester, war16) != tick) continue;
            for (int other = 0; other < _civs; other++)
            {
                if (other == tester || !_dip.Contacted(other, tester)) continue;
                bool partner = _dip.Allied(other, tester) || AreCollectiveSecurityPartners(other, tester) ||
                               ArmsControlPartnerOf(other) == tester || HasPact(other, tester);
                if (!partner) _dip.Shift(other, tester, -10);
            }
        }
    }

    private void CheckModernArmsControlCaps()
    {
        if (!_research.Rules.IsModern) return;
        for (int civ = 0; civ < _civs; civ++)
            if (ArmsControlPartnerOf(civ) >= 0 && NuclearWarheadCount(civ) > ModernArmsControlWarheadCap)
                BreakModernArmsControlTreaty(civ);
    }

    private void BreakModernArmsControlTreaty(int violator)
    {
        int partner = ArmsControlPartnerOf(violator);
        if (partner < 0) return;
        int count = (NuclearWarheadCount(violator) + Fix64.Half).FloorToInt();
        _modernArmsControlPartner[violator] = -1;
        _modernArmsControlPartner[partner] = -1;
        _dip.BreakAlliance(violator, partner);
        _dip.Shift(violator, partner, -60);
        _dip.AdjustReputation(violator, -20);
        _events.Add(new PoliticsEvent(_tick, (byte)violator, PoliticsEventKind.ArmsControlTreatyBroken, partner, count, violator));
        _events.Add(new PoliticsEvent(_tick, (byte)partner, PoliticsEventKind.ArmsControlTreatyBroken, violator, count, violator));
    }

    private void ResolveModernNuclearAccidents()
    {
        if (!_research.Rules.IsModern || _season % 4 != 0) return;
        const int denominator = 1_000_000;
        for (int civ = 0; civ < _civs; civ++)
        {
            int works = _economy.ModernEnrichmentWorksSettlement(civ);
            Fix64 warheads = NuclearWarheadCount(civ);
            if (works < 0 || warheads <= Fix64.Zero) continue;
            Fix64 chance = warheads * Fix64.FromRatio(1, 500); // one percent for each five warheads
            if (_p.Dip13 >= 0 && Done(civ, _p.Dip13)) chance *= Fix64.FromRatio(1, 10);
            int numerator = Math.Clamp((chance * Fix64.FromInt(denominator)).RoundToInt(), 0, denominator);
            if (numerator == 0 || !Pcg32.ForStream(_seed, ModernNuclearAccidentStream, (ulong)(uint)civ, _season)
                    .NextChance((uint)numerator, (uint)denominator)) continue;

            int tile = _economy.SettlementLite(works).SiteTile;
            _economy.ApplyModernNuclearAccidentFallout(tile);
            for (int observer = 0; observer < _civs; observer++)
                if (observer == civ || _dip.Contacted(observer, civ))
                    _events.Add(new PoliticsEvent(_tick, (byte)observer, PoliticsEventKind.NuclearAccident, civ, works, 50, tile));
        }
    }

    private void ApplyModernNuclearFirstUse(ModernNuclearStrike strike)
    {
        int aggressor = strike.Attacker;
        for (int settlement = 0; settlement < _economy.SettlementCount; settlement++)
        {
            var town = _economy.SettlementLite(settlement);
            if (town.Civilization == aggressor && !_economy.IsFreeFolkSettlement(settlement) && _economy.Population(settlement) > 0)
                AddModernNuclearTemporaryCohesion(settlement, -Fix64.FromRatio(10, 100));
        }

        for (int other = 0; other < _civs; other++)
        {
            if (other == aggressor || !NuclearStrikeVisibleTo(other, strike)) continue;
            _dip.MarkAware(aggressor, other);
            _dip.BreakAlliance(aggressor, other);
            _dip.Shift(aggressor, other, -60);
        }

        if (CharterOf(aggressor) == WorldCharter.Concord && _modernNuclearFirstUseStrikes[aggressor] == 1)
            DissolveCollectiveSecurityPactForNuclearUse(aggressor);

        _modernNuclearPendingEmbargo[aggressor] = true;
        ScheduleNuclearEmbargo();
        int penaltyPercent = ((Fix64.One - NuclearLegacyFactor(aggressor)) * Fix64.FromInt(100)).RoundToInt();
        Fix64 responseWarheads = NuclearWarheadCount(strike.Defender);
        byte bomberResponseReady = (byte)(CanNuclearBomberRespond(strike.Defender, strike.Attacker, strike.LaunchSettlement) ? 1 : 0);
        byte rocketResponseReady = (byte)(CanNuclearRocketRespond(strike.Defender, strike.Attacker, strike.LaunchSettlement) ? 1 : 0);
        int def14 = _catalog.IndexOf("DEF-14");
        byte targetDef14 = def14 < 0 ? (byte)2 : (byte)(_research.IsDone(strike.Defender, def14) ? 1 : 0);
        _nuclearFirstUseSnapshots.Add(new NuclearFirstUseSnapshot(aggressor, strike.Defender, _tick, strike.TargetSettlement,
            targetDef14, responseWarheads.Raw, bomberResponseReady, rocketResponseReady));
        for (int observer = 0; observer < _civs; observer++)
        {
            if (!NuclearStrikeVisibleTo(observer, strike)) continue;
            _events.Add(new PoliticsEvent(_tick, (byte)observer, PoliticsEventKind.NuclearFirstUse,
                aggressor, _modernNuclearFirstUseStrikes[aggressor], penaltyPercent));
        }
    }

    private bool CanNuclearBomberRespond(int defender, int attacker, int revealedTargetSettlement)
    {
        if (!_research.Rules.IsModern || !_dip.AtWar(defender, attacker) ||
            !_economy.ModernNuclearLaunchWarheadReady(defender) ||
            !_research.IsDone(defender, _catalog.IndexOf("WAR-15")) ||
            !_research.IsDone(defender, _catalog.IndexOf("TRN-15"))) return false;

        if ((uint)revealedTargetSettlement >= (uint)_economy.SettlementCount ||
            _economy.Population(revealedTargetSettlement) <= 0 ||
            (!SightedRecently(defender, revealedTargetSettlement) &&
             !ModernAirSurveySeesTile(defender, _economy.SettlementLite(revealedTargetSettlement).SiteTile))) return false;

        int targetTile = _economy.SettlementLite(revealedTargetSettlement).SiteTile;
        for (int settlement = 0; settlement < _economy.SettlementCount; settlement++)
        {
            var town = _economy.SettlementLite(settlement);
            if (town.Civilization == defender && _economy.Population(settlement) > 0 &&
                _economy.ModernAirfieldOperationalAtSettlement(defender, settlement) &&
                HexGrid.Distance(town.SiteTile, targetTile, _width) <= 25) return true;
        }
        return false;
    }

    private bool CanNuclearRocketRespond(int defender, int attacker, int revealedTargetSettlement)
    {
        if (!_research.Rules.IsModern || !_dip.AtWar(defender, attacker) ||
            !_economy.ModernNuclearLaunchWarheadReady(defender) ||
            _economy.ModernNuclearRocketReadySettlement(defender) < 0) return false;
        return (uint)revealedTargetSettlement < (uint)_economy.SettlementCount &&
               _economy.Population(revealedTargetSettlement) > 0 &&
               (SightedRecently(defender, revealedTargetSettlement) || ModernAirSurveySeesTile(defender,
                   _economy.SettlementLite(revealedTargetSettlement).SiteTile));
    }

    private void ApplyModernNuclearStrikeCohesion(int defender, int targetSettlement, int hits)
    {
        if (hits <= 0) return;
        _economy.AdjustCohesion(targetSettlement, -Fix64.FromRatio(15, 100) * Fix64.FromInt(hits));
        Fix64 rally = Fix64.FromRatio(5, 100) * Fix64.FromInt(hits);
        for (int settlement = 0; settlement < _economy.SettlementCount; settlement++)
        {
            if (settlement == targetSettlement) continue;
            var town = _economy.SettlementLite(settlement);
            if (town.Civilization == defender && !_economy.IsFreeFolkSettlement(settlement) && _economy.Population(settlement) > 0)
                AddModernNuclearTemporaryCohesion(settlement, rally);
        }
    }

    private void AddModernNuclearTemporaryCohesion(int settlement, Fix64 requestedDelta)
    {
        if (!_research.Rules.IsModern || (uint)settlement >= (uint)_economy.SettlementCount || requestedDelta == Fix64.Zero) return;
        Fix64 before = _economy.SettlementCohesion(settlement);
        _economy.AdjustCohesion(settlement, requestedDelta);
        Fix64 applied = _economy.SettlementCohesion(settlement) - before;
        if (applied != Fix64.Zero)
            _modernNuclearCohesionEffects.Add(new ModernNuclearCohesionEffect(settlement, applied, checked(_season + 8)));
    }

    private void ResolveModernNuclearCohesionEffects()
    {
        if (!_research.Rules.IsModern) return;
        for (int i = _modernNuclearCohesionEffects.Count - 1; i >= 0; i--)
        {
            ModernNuclearCohesionEffect effect = _modernNuclearCohesionEffects[i];
            if (_season < effect.ExpiresSeason) continue;
            if ((uint)effect.Settlement < (uint)_economy.SettlementCount)
                _economy.AdjustCohesion(effect.Settlement, -effect.AppliedDelta);
            _modernNuclearCohesionEffects.RemoveAt(i);
        }
    }

    private void ApplyModernNuclearRetaliationRelations(int retaliator, int firstUser)
    {
        for (int thirdParty = 0; thirdParty < _civs; thirdParty++)
        {
            if (thirdParty == retaliator || thirdParty == firstUser) continue;
            _dip.MarkAware(retaliator, thirdParty);
            _dip.BreakAlliance(retaliator, thirdParty);
            _dip.Shift(retaliator, thirdParty, -20);
        }
    }

    private void DissolveCollectiveSecurityPactForNuclearUse(int civ)
    {
        int leagueIndex = LeagueOf(civ);
        if (leagueIndex < 0 || !_leagues[leagueIndex].CollectiveSecurity) return;
        League league = _leagues[leagueIndex];
        int before = league.Members.Count;
        foreach (int member in league.Members)
        {
            if (member == civ) continue;
            _dip.BreakAlliance(civ, member);
        }
        league.Members.Remove(civ);
        _events.Add(new PoliticsEvent(_tick, (byte)civ, PoliticsEventKind.LeagueEnded, -1, before, 2));
        foreach (int member in league.Members)
            _events.Add(new PoliticsEvent(_tick, (byte)member, PoliticsEventKind.LeagueEnded, civ, before, 2));
        if (league.Members.Count < 2) _leagues.RemoveAt(leagueIndex);
    }

    private void ScheduleNuclearEmbargo()
    {
        if (_assemblyMotion.HasValue || _p.Dip12 < 0) return;
        for (int target = 0; target < _civs; target++)
        {
            if (!_modernNuclearPendingEmbargo[target]) continue;
            for (int proposer = 0; proposer < _civs; proposer++)
            {
                if (proposer == target || !_research.IsDone(proposer, _p.Dip12) || !_dip.Contacted(proposer, target)) continue;
                _modernNuclearPendingEmbargo[target] = false;
                ProposeAssemblyMotion(proposer, target, WorldAssemblyMotionKind.Sanctions, TradeGood.None);
                return;
            }
        }
    }

    /// <summary>AI policy: answer one incoming strike per civilization per season when a legal delivery is available.</summary>
    private void QueueAiNuclearRetaliations(long tick)
    {
        if (!_research.Rules.IsModern || _modernNuclearStrikes.Count == 0) return;
        int pendingAtStart = _modernNuclearStrikes.Count;
        var considered = new bool[_civs * _civs];
        for (int i = 0; i < pendingAtStart; i++)
        {
            ModernNuclearStrike incoming = _modernNuclearStrikes[i];
            int defender = incoming.Defender;
            int pair = defender * _civs + incoming.Attacker;
            if ((uint)defender >= (uint)_civs || (uint)incoming.Attacker >= (uint)_civs || considered[pair]) continue;
            considered[pair] = true;
            if ((!_research.IsAiControlled(defender) && !_modernNuclearRetaliationOrder[defender]) ||
                _modernNuclearRetaliatedSeason[pair] == _season ||
                !_dip.AtWar(defender, incoming.Attacker) || !Done(defender, _catalog.IndexOf("WAR-16"))) continue;

            var targets = new List<int>();
            for (int settlement = 0; settlement < _economy.SettlementCount; settlement++)
            {
                var candidate = _economy.SettlementLite(settlement);
                if (candidate.Civilization != incoming.Attacker || _economy.IsFreeFolkSettlement(settlement) ||
                    (!SightedRecently(defender, settlement) && !ModernAirSurveySeesTile(defender, candidate.SiteTile))) continue;
                targets.Add(settlement);
            }
            // Do not rank retaliation targets using the enemy's exact population. A stale sighting remains a legal target
            // candidate; OrderModernStrike rechecks current ownership, population, reach, war and delivery before spending.
            targets.Sort();

            bool launched = false;
            int works = _economy.ModernEnrichmentWorksSettlement(defender);
            int rocketry = _catalog.IndexOf("INQ-17");
            foreach (int target in targets)
            {
                if (works >= 0 && Done(defender, rocketry))
                {
                    var rocket = new Command(tick, (byte)defender, CommandKind.Strike, target, (int)NuclearDelivery.Rocket, works);
                    launched = OrderModernStrike(defender, target, (int)NuclearDelivery.Rocket, works, rocket, reportFailure: false);
                    if (launched) break;
                }
                for (int launch = 0; launch < _economy.SettlementCount && !launched; launch++)
                {
                    var origin = _economy.SettlementLite(launch);
                    if (origin.Civilization != defender || _economy.IsFreeFolkSettlement(launch) ||
                        HexGrid.Distance(origin.SiteTile, _economy.SettlementLite(target).SiteTile, _width) > 25) continue;
                    var bomber = new Command(tick, (byte)defender, CommandKind.Strike, target, (int)NuclearDelivery.Bomber, launch);
                    launched = OrderModernStrike(defender, target, (int)NuclearDelivery.Bomber, launch, bomber, reportFailure: false);
                }
                if (launched) break;
            }
            if (launched) _modernNuclearRetaliatedSeason[pair] = _season;
        }
    }

    private void ResolveModernNuclearStrikes()
    {
        if (_modernNuclearStrikes.Count == 0) return;

        // Roll all defenses against the same start-of-resolution state before applying any casualty or structure effects.
        var intercepted = new bool[_modernNuclearStrikes.Count];
        var successful = new List<ModernNuclearStrike>(_modernNuclearStrikes.Count);
        for (int i = 0; i < _modernNuclearStrikes.Count; i++)
        {
            ModernNuclearStrike strike = _modernNuclearStrikes[i];
            if ((uint)strike.TargetSettlement >= (uint)_economy.SettlementCount) continue;
            var target = _economy.SettlementLite(strike.TargetSettlement);
            bool validTarget = target.Civilization == strike.Defender && !_economy.IsFreeFolkSettlement(strike.TargetSettlement) &&
                               _economy.Population(strike.TargetSettlement) > 0;
            bool radar = strike.Delivery == NuclearDelivery.Bomber && _economy.ModernRadarCoversTile(strike.Defender, target.SiteTile);
            bool stopped = validTarget && radar && Pcg32.ForStream(_seed, ModernNuclearStrikeStream, (ulong)(uint)strike.Id, _season).NextChance(1, 2);
            intercepted[i] = stopped;
            if (validTarget && !stopped) successful.Add(strike);
        }

        // Casualties at a shared target are combined from the initial population, so queued order cannot change the result.
        successful.Sort(static (a, b) => a.TargetSettlement != b.TargetSettlement
            ? a.TargetSettlement.CompareTo(b.TargetSettlement) : a.Id.CompareTo(b.Id));
        int cursor = 0;
        Span<int> neighbors = stackalloc int[6];
        while (cursor < successful.Count)
        {
            int targetId = successful[cursor].TargetSettlement;
            int end = cursor + 1;
            while (end < successful.Count && successful[end].TargetSettlement == targetId) end++;
            int hits = end - cursor;
            int initialPopulation = _economy.Population(targetId);
            bool humanRightsNorm = Done(successful[cursor].Defender, _p.Bel14);
            for (int hit = cursor; hit < end && !humanRightsNorm; hit++)
                humanRightsNorm = Done(successful[hit].Attacker, _p.Bel14);
            Fix64 survivorShare = Fix64.One;
            for (int hit = 0; hit < hits; hit++) survivorShare *= Fix64.FromRatio(2, 5);
            int survivors = Math.Clamp((Fix64.FromInt(initialPopulation) * survivorShare + Fix64.Half).FloorToInt(), 0, initialPopulation);
            if (humanRightsNorm && initialPopulation > 0) survivors = Math.Max(1, survivors);
            int killed = _economy.ModernStrikeKillFigures(targetId, initialPopulation - survivors, _seed, ModernNuclearStrikeStream);

            int center = _economy.SettlementLite(targetId).SiteTile;
            _economy.ModernDestroyStructuresAtTile(center);
            int neighborCount = HexGrid.Neighbors(center, _width, _height, neighbors);
            for (int n = 0; n < neighborCount; n++) _economy.ModernDestroyStructuresAtTile(neighbors[n]);
            for (int hit = cursor; hit < end; hit++) _economy.ApplyModernNuclearFallout(center);
            ApplyModernNuclearStrikeCohesion(successful[cursor].Defender, targetId, hits);

            if (_economy.Population(targetId) < 6 && !humanRightsNorm)
            {
                bool secondStrike = Done(successful[cursor].Defender, _catalog.IndexOf("DEF-14"));
                _economy.RazeSettlement(targetId, preserveModernWarheads: secondStrike);
            }

            // Physical consequences are combined per target. For the per-strike event log, apportion that
            // group casualty total in stable strike-ID order so summing the resolved hits still equals deaths.
            int casualtiesPerStrike = killed / hits;
            int extraCasualties = killed % hits;
            for (int hit = cursor; hit < end; hit++)
            {
                int strikeCasualties = casualtiesPerStrike + (hit - cursor < extraCasualties ? 1 : 0);
                AddNuclearStrikeResolutionEvents(successful[hit], intercepted: false, casualties: strikeCasualties);
            }
            cursor = end;
        }

        for (int i = 0; i < _modernNuclearStrikes.Count; i++)
        {
            ModernNuclearStrike strike = _modernNuclearStrikes[i];
            if (!intercepted[i])
            {
                bool wasResolved = false;
                foreach (ModernNuclearStrike hit in successful)
                    if (hit.Id == strike.Id) { wasResolved = true; break; }
                if (!wasResolved) AddNuclearStrikeResolutionEvents(strike, intercepted: false, casualties: 0);
            }
            else AddNuclearStrikeResolutionEvents(strike, intercepted: true, casualties: 0);
        }
        _modernNuclearStrikes.Clear();
    }

    private void AddNuclearStrikeEvent(ModernNuclearStrike strike, PoliticsEventKind kind)
    {
        int tile = _economy.SettlementLite(strike.TargetSettlement).SiteTile;
        int originTile = _economy.SettlementLite(strike.LaunchSettlement).SiteTile;
        for (int observer = 0; observer < _civs; observer++)
        {
            bool involved = observer == strike.Attacker || observer == strike.Defender;
            if (!NuclearStrikeVisibleTo(observer, strike.Attacker, strike.Defender, originTile, tile)) continue;
            bool witnessed = !involved;

            // PoliticsEvent.Civ is the record's audience. For a witness, Other identifies the launcher;
            // Fight marks the third-party launch record for the view/HUD.
            int other = observer == strike.Attacker ? strike.Defender : strike.Attacker;
            _events.Add(new PoliticsEvent(_tick, (byte)observer, kind, other,
                strike.TargetSettlement, (int)strike.Delivery, tile, Fight: witnessed ? 1 : 0, OriginTile: originTile));
        }
    }

    /// <summary>Whether a civilization learns of a strike from involvement or knowledge of its launch or target tile (docs/MVP/43 §6.5.2, §6.5.5).</summary>
    private bool NuclearStrikeVisibleTo(int observer, ModernNuclearStrike strike)
    {
        if ((uint)observer >= (uint)_civs) return false;
        int targetTile = _economy.SettlementLite(strike.TargetSettlement).SiteTile;
        int originTile = _economy.SettlementLite(strike.LaunchSettlement).SiteTile;
        return NuclearStrikeVisibleTo(observer, strike.Attacker, strike.Defender, originTile, targetTile);
    }

    private bool NuclearStrikeVisibleTo(int observer, int attacker, int defender, int originTile, int targetTile)
        => (uint)observer < (uint)_civs && (observer == attacker || observer == defender ||
           KnowsTile(observer, originTile) || KnowsTile(observer, targetTile));

    private void AddNuclearStrikeResolutionEvents(ModernNuclearStrike strike, bool intercepted, int casualties)
    {
        PoliticsEventKind kind = intercepted ? PoliticsEventKind.NuclearStrikeIntercepted : PoliticsEventKind.NuclearStrikeResolved;
        int tile = _economy.SettlementLite(strike.TargetSettlement).SiteTile;
        int originTile = _economy.SettlementLite(strike.LaunchSettlement).SiteTile;
        _events.Add(new PoliticsEvent(_tick, (byte)strike.Attacker, kind, strike.Defender,
            strike.TargetSettlement, casualties, tile, OriginTile: originTile));
        _events.Add(new PoliticsEvent(_tick, (byte)strike.Defender, kind, strike.Attacker,
            strike.TargetSettlement, casualties, tile, OriginTile: originTile));
    }

    private void HashModernNuclearStrikes(ref StateHasher hash)
    {
        hash.Add(ModernNuclearStrikeHashTag);
        hash.Add(_nextModernNuclearStrikeId);
        hash.Add(_modernNuclearStrikes.Count);
        foreach (ModernNuclearStrike strike in _modernNuclearStrikes)
        {
            hash.Add(strike.Id); hash.Add(strike.Attacker); hash.Add(strike.Defender);
            hash.Add(strike.TargetSettlement); hash.Add(strike.LaunchSettlement); hash.Add((int)strike.Delivery);
        }
    }

    private void HashModernNuclearUseState(ref StateHasher hash)
    {
        bool any = false;
        for (int civ = 0; civ < _civs && !any; civ++)
            any = _modernNuclearHasStruck[civ] || _modernNuclearFirstUseStrikes[civ] != 0 || _modernNuclearPendingEmbargo[civ];
        if (!any) return;
        hash.Add(ModernNuclearUseHashTag);
        for (int civ = 0; civ < _civs; civ++)
        {
            hash.Add(_modernNuclearHasStruck[civ]);
            hash.Add((int)_modernNuclearFirstUseStrikes[civ]);
            hash.Add(_modernNuclearPendingEmbargo[civ]);
        }
    }

    private void HashModernArmsControlState(ref StateHasher hash)
    {
        bool any = false;
        for (int civ = 0; civ < _civs && !any; civ++) any = _modernArmsControlPartner[civ] >= 0;
        if (!any) return;
        hash.Add(ModernArmsControlHashTag);
        foreach (int partner in _modernArmsControlPartner) hash.Add(partner);
    }

    private void HashModernNuclearCohesionEffects(ref StateHasher hash)
    {
        if (_modernNuclearCohesionEffects.Count == 0) return;
        hash.Add(ModernNuclearCohesionHashTag);
        hash.Add(_modernNuclearCohesionEffects.Count);
        foreach (ModernNuclearCohesionEffect effect in _modernNuclearCohesionEffects)
        {
            hash.Add(effect.Settlement); hash.Add(effect.AppliedDelta); hash.Add(effect.ExpiresSeason);
        }
    }

    private void WriteModernNuclearStrikeSnapshot(BinaryWriter writer)
    {
        writer.Write(_nextModernNuclearStrikeId);
        writer.Write(_modernNuclearStrikes.Count);
        foreach (ModernNuclearStrike strike in _modernNuclearStrikes)
        {
            writer.Write(strike.Id); writer.Write(strike.Attacker); writer.Write(strike.Defender);
            writer.Write(strike.TargetSettlement); writer.Write(strike.LaunchSettlement); writer.Write((byte)strike.Delivery);
        }
    }

    private void ReadModernNuclearStrikeSnapshot(BinaryReader reader)
    {
        _modernNuclearStrikes.Clear();
        _nextModernNuclearStrikeId = reader.ReadInt32();
        int count = reader.ReadInt32();
        if (_nextModernNuclearStrikeId < 0 || count < 0 || count > 100_000)
            throw new InvalidDataException("Snapshot contains invalid pending nuclear strikes.");
        int previousId = -1;
        for (int i = 0; i < count; i++)
        {
            int id = reader.ReadInt32();
            int attacker = reader.ReadInt32();
            int defender = reader.ReadInt32();
            int target = reader.ReadInt32();
            int launch = reader.ReadInt32();
            byte delivery = reader.ReadByte();
            if (id <= previousId || id >= _nextModernNuclearStrikeId || (uint)attacker >= (uint)_civs ||
                (uint)defender >= (uint)_civs || attacker == defender || (uint)target >= (uint)_economy.SettlementCount ||
                (uint)launch >= (uint)_economy.SettlementCount || delivery > (byte)NuclearDelivery.Rocket)
                throw new InvalidDataException("Snapshot contains an invalid pending nuclear strike.");
            _modernNuclearStrikes.Add(new ModernNuclearStrike(id, attacker, defender, target, launch, (NuclearDelivery)delivery));
            previousId = id;
        }
    }

    private void WriteModernNuclearRetaliationSnapshot(BinaryWriter writer)
    {
        writer.Write(_modernNuclearRetaliatedSeason.Length);
        foreach (int season in _modernNuclearRetaliatedSeason) writer.Write(season);
        writer.Write(_modernNuclearRetaliationOrder.Length);
        foreach (bool enabled in _modernNuclearRetaliationOrder) writer.Write(enabled);
    }

    private void ReadModernNuclearRetaliationSnapshot(BinaryReader reader, bool includesOrders)
    {
        int count = reader.ReadInt32();
        if (count != _modernNuclearRetaliatedSeason.Length)
            throw new InvalidDataException("Snapshot contains invalid nuclear retaliation state.");
        for (int civ = 0; civ < count; civ++)
        {
            int season = reader.ReadInt32();
            if (season < -1 || season > _season)
                throw new InvalidDataException("Snapshot contains an invalid nuclear retaliation season.");
            _modernNuclearRetaliatedSeason[civ] = season;
        }
        if (!includesOrders) return;
        int orderCount = reader.ReadInt32();
        if (orderCount != _modernNuclearRetaliationOrder.Length)
            throw new InvalidDataException("Snapshot contains invalid nuclear retaliation orders.");
        for (int civ = 0; civ < orderCount; civ++) _modernNuclearRetaliationOrder[civ] = reader.ReadBoolean();
    }

    private void WriteModernNuclearUseSnapshot(BinaryWriter writer)
    {
        for (int civ = 0; civ < _civs; civ++)
        {
            writer.Write(_modernNuclearHasStruck[civ]);
            writer.Write(_modernNuclearFirstUseStrikes[civ]);
            writer.Write(_modernNuclearPendingEmbargo[civ]);
        }
    }

    private void ReadModernNuclearUseSnapshot(BinaryReader reader)
    {
        for (int civ = 0; civ < _civs; civ++)
        {
            bool hasStruck = reader.ReadBoolean();
            ushort firstUseStrikes = reader.ReadUInt16();
            bool pendingEmbargo = reader.ReadBoolean();
            if (firstUseStrikes > 0 && !hasStruck)
                throw new InvalidDataException("Snapshot contains nuclear first use without a recorded launch.");
            _modernNuclearHasStruck[civ] = hasStruck;
            _modernNuclearFirstUseStrikes[civ] = firstUseStrikes;
            _modernNuclearPendingEmbargo[civ] = pendingEmbargo;
        }
    }

    private void WriteModernArmsControlSnapshot(BinaryWriter writer)
    {
        foreach (int partner in _modernArmsControlPartner) writer.Write(partner);
    }

    private void ReadModernArmsControlSnapshot(BinaryReader reader)
    {
        for (int civ = 0; civ < _civs; civ++)
        {
            int partner = reader.ReadInt32();
            if (partner < -1 || partner >= _civs || partner == civ)
                throw new InvalidDataException("Snapshot contains an invalid arms-control partner.");
            _modernArmsControlPartner[civ] = partner;
        }
        for (int civ = 0; civ < _civs; civ++)
        {
            int partner = _modernArmsControlPartner[civ];
            if (partner < 0) continue;
            if (_modernArmsControlPartner[partner] != civ || _p.Dip13 < 0 || !Done(civ, _p.Dip13) || !Done(partner, _p.Dip13))
                throw new InvalidDataException("Snapshot contains an inconsistent arms-control treaty.");
        }
    }

    private void WriteModernNuclearCohesionSnapshot(BinaryWriter writer)
    {
        writer.Write(_modernNuclearCohesionEffects.Count);
        foreach (ModernNuclearCohesionEffect effect in _modernNuclearCohesionEffects)
        {
            writer.Write(effect.Settlement); writer.Write(effect.AppliedDelta.Raw); writer.Write(effect.ExpiresSeason);
        }
    }

    private void ReadModernNuclearCohesionSnapshot(BinaryReader reader)
    {
        _modernNuclearCohesionEffects.Clear();
        int count = reader.ReadInt32();
        if (count < 0 || count > 1_000_000)
            throw new InvalidDataException("Snapshot contains invalid temporary nuclear Cohesion effects.");
        for (int i = 0; i < count; i++)
        {
            int settlement = reader.ReadInt32();
            Fix64 appliedDelta = Fix64.FromRaw(reader.ReadInt64());
            int expiresSeason = reader.ReadInt32();
            if ((uint)settlement >= (uint)_economy.SettlementCount || appliedDelta == Fix64.Zero || expiresSeason < 0)
                throw new InvalidDataException("Snapshot contains an invalid temporary nuclear Cohesion effect.");
            _modernNuclearCohesionEffects.Add(new ModernNuclearCohesionEffect(settlement, appliedDelta, expiresSeason));
        }
    }
}
