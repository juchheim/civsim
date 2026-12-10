using System;
using System.Collections.Generic;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;
using CivSim.Sim.World;

namespace CivSim.Sim.Politics;

public sealed partial class PoliticsSystem
{
    private const int GiftIntervalSeasons = 8;
    private const int BarterIntervalSeasons = 4;
    private const int RaidCooldownSeasons = 8;
    private const int ForecastTrials = 12;
    private static readonly Fix64 GiftValue = Fix64.FromInt(5);
    private static readonly Fix64 BarterValue = Fix64.FromInt(6);
    private static readonly Fix64 FoodExportSafetyFloor = Fix64.FromRatio(9, 10);
    private static readonly Fix64 TradeGain = Fix64.FromRatio(11, 10);
    private static readonly Fix64 LifeValue = Fix64.FromInt(8);
    private static readonly Fix64 RaidRelationsCost = Fix64.FromInt(6);

    /// <summary>Gate targets whose goods change hands in barter, so a partner's sight of them becomes yours (docs/MVP/13 §4.2).</summary>
    private static readonly string[] TradedGoods = { "Clay", "Native copper", "Salt", "Tin", "Gold or Silver", "Coal", "Silk moths" };

    // ---- the Civ Mind, version 0 ----------------------------------------------------------

    /// <summary>
    /// The rule set every civilization runs once a season (docs/MVP/05 §6.2, 13): alliances, gifts, barter, raids, war and
    /// peace. It reads true state, not what its figures have seen; the belief state and forecast model of M6 replace it.
    /// </summary>
    private void RunCivMinds()
    {
        var launched = new bool[_civs];
        for (int c = 0; c < _civs; c++)
            for (int o = 0; o < _civs; o++)
            {
                // A human seat stays hands-on in Balanced. Choosing a direction opts the autonomous Civ Mind into
                // future discretionary decisions; explicit commands still use the same order rules in every direction.
                if (c == o || _externalMind[c] && DirectionOf(c) == CivilizationDirection.Balanced || !_dip.Contacted(c, o)) continue;
                if (c < o) MaybeAlly(c, o);
                if (_dip.Allied(c, o)) continue;
                if (_dip.AtWar(c, o))
                {
                    if (!launched[c] && ConsiderCampaign(c, o)) launched[c] = true;
                    if (c < o) ConsiderPeace(c, o);
                    continue;
                }
                if (!launched[c] && ConsiderGift(c, o)) launched[c] = true;
                if (c < o && ConsiderBarter(c, o)) launched[c] = true;
                if (!launched[c] && ConsiderRaid(c, o)) launched[c] = true;
                if (c < o || !_dip.AtWar(c, o)) ConsiderWar(c, o);
            }
    }

    private void MaybeAlly(int a, int b)
    {
        if (_dip.AtWar(a, b) || _dip.Allied(a, b) || _dip.Relations(a, b) <= Diplomacy.AllianceAbove) return;
        if (!_research.IsDone(a, _p.Dip03) || !_research.IsDone(b, _p.Dip03)) return;
        _dip.Ally(a, b);
        _events.Add(new PoliticsEvent(_tick, (byte)a, PoliticsEventKind.AllianceFormed, b, 0, 0));
        _events.Add(new PoliticsEvent(_tick, (byte)b, PoliticsEventKind.AllianceFormed, a, 0, 0));
    }

    private int NearestOwnSettlement(int civ, int tile)
    {
        int best = -1, bestDistance = int.MaxValue;
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] != civ || _free[s]) continue;
            int d = HexGrid.Distance(_sTile[s], tile, _width);
            if (d < bestDistance) { bestDistance = d; best = s; }
        }
        return best;
    }

    /// <summary>Walking distance in tiles between two tiles, or int.MaxValue when there is no way.</summary>
    private int Walk(int from, int to) => WalkFrom(from)[to];

    private static int SeasonsFor(int tiles) => Math.Max(1, (tiles + TilesPerSeason - 1) / TilesPerSeason);

    /// <summary>
    /// The settlement a party sets out from: the nearest to the target that can spare eight fighters, else the one with most.
    /// A hamlet of six cannot raid however close it is.
    /// </summary>
    private int BestOrigin(int civ, int targetTile)
    {
        int best = -1, bestDistance = int.MaxValue, fullest = -1, mostFighters = -1;
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] != civ || _free[s]) continue;
            int fighters = AdultCount(s);
            if (fighters > mostFighters) { mostFighters = fighters; fullest = s; }
            int d = HexGrid.Distance(_sTile[s], targetTile, _width);
            if (fighters >= 8 && d < bestDistance) { bestDistance = d; best = s; }
        }
        return best >= 0 ? best : fullest;
    }

    private int BestCampaignOrigin(int civ, int targetTile)
    {
        if (!_maxCampaignOriginForDiagnostics[civ]) return BestOrigin(civ, targetTile);
        var candidates = new List<CampaignOriginCandidate>();
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] != civ || _free[s]) continue;
            List<Fighter> fighters = Fighters(s, attacking: true, out _);
            candidates.Add(new CampaignOriginCandidate(s, _sTile[s], AdultCount(s), fighters.Count));
        }
        return CampaignOriginSelector.BestOrigin(candidates, targetTile, _width);
    }

    private (int Origin, int Target) ClosestPair(int civ, int other, int targetSettlement = -1)
    {
        if (targetSettlement >= 0)
        {
            if ((uint)targetSettlement >= (uint)_sCount || _sCiv[targetSettlement] != other || _free[targetSettlement] || _sPop[targetSettlement] <= 0)
                return (-1, -1);
            int origin = -1, distance = int.MaxValue;
            for (int s = 0; s < _sCount; s++)
            {
                if (_sCiv[s] != civ || _free[s]) continue;
                int d = HexGrid.Distance(_sTile[s], _sTile[targetSettlement], _width);
                if (d < distance) { distance = d; origin = s; }
            }
            return (origin, targetSettlement);
        }

        int bestA = -1, bestB = -1, best = int.MaxValue;
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] != civ || _free[s]) continue;
            for (int t = 0; t < _sCount; t++)
            {
                if (_sCiv[t] != other || _free[t]) continue;
                int d = HexGrid.Distance(_sTile[s], _sTile[t], _width);
                if (d < best) { best = d; bestA = s; bestB = t; }
            }
        }
        return (bestA, bestB);
    }

    // ---- gifts and barter -----------------------------------------------------------------

    private bool ConsiderGift(int c, int o)
    {
        if (!_research.IsDone(c, _p.Trd01)) return false;
        int rel = _dip.Relations(c, o);
        int interval = DirectionOf(c) == CivilizationDirection.Prosperity ? GiftIntervalSeasons / 2 : GiftIntervalSeasons;
        if (rel < Diplomacy.HostileBelow || rel > 60 || _season - _dip.LastGift(c, o) < interval) return false;
        if ((Posture)_posture[c] is Posture.Raid) return false;
        return TryGift(c, o);
    }

    /// <summary>Sends a gift party if the hard rules allow (TRD-01, contact, no war, food to spare); desirability is the caller's.</summary>
    private bool TryGift(int c, int o, int targetSettlement = -1)
    {
        if (!_research.IsDone(c, _p.Trd01) || !_dip.Contacted(c, o) || _dip.AtWar(c, o) ||
            _season - _dip.LastGift(c, o) < 2 || HasFoodExportShortage(c)) return false;
        (int origin, int target) = ClosestPair(c, o, targetSettlement);
        if (origin < 0) return false;
        int travel = Travel(c, _sTile[origin], _sTile[target]);
        if (travel == int.MaxValue) return false;
        if (_economy.FoodStores(origin) < GiftValue * 4) return false;
        List<Fighter> party = PickParty(origin, c, 3, attacking: true, out List<long> ids);
        if (party.Count < 2) return false;
        Fix64 taken = _economy.TakeGoods(origin, GiftValue, LootPreference.FoodOnly);
        if (taken <= Fix64.Zero) return false;
        var e = new Expedition { Kind = ExpeditionKind.Gift, Civ = c, TargetCiv = o, FromSettlement = origin, ToSettlement = target,
            ArriveSeason = _season + SeasonsFor(travel), Value = taken };
        for (int i = 0; i < ids.Count; i++) { e.Members.Add(ids[i]); e.Strengths.Add(party[i].Strength); }
        _expeditions.Add(e);
        _dip.RecordGift(c, o, _season);
        return true;
    }

    private bool ConsiderBarter(int a, int b)
    {
        if (!_research.IsDone(a, _p.Trd02) || !_research.IsDone(b, _p.Trd02)) return false;
        int interval = DirectionOf(a) == CivilizationDirection.Prosperity ? BarterIntervalSeasons / 2 : BarterIntervalSeasons;
        if (_dip.Relations(a, b) <= 0 || _season - _dip.LastBarter(a, b) < interval) return false;
        return TryBarter(a, b);
    }

    /// <summary>Sends a barter trip if the hard rules allow (TRD-02 on both sides, Peaceful, none in flight).</summary>
    private bool TryBarter(int a, int b, int targetSettlement = -1)
    {
        if (!_research.IsDone(a, _p.Trd02) || !_research.IsDone(b, _p.Trd02) || _dip.Relations(a, b) <= 0 ||
            !_dip.Contacted(a, b) || _dip.AtWar(a, b) || _season - _dip.LastBarter(a, b) < 2 || HasFoodExportShortage(a)) return false;
        foreach (Expedition e in _expeditions)
            if (e.Kind == ExpeditionKind.Barter && (e.Civ == a && e.TargetCiv == b || e.Civ == b && e.TargetCiv == a)) return false;
        (int origin, int target) = ClosestPair(a, b, targetSettlement);
        if (origin < 0) return false;
        int travel = Travel(a, _sTile[origin], _sTile[target]);
        if (travel == int.MaxValue) return false;
        if (_economy.FoodStores(origin) < BarterValue * 4) return false;
        List<Fighter> party = PickParty(origin, a, 3, attacking: true, out List<long> ids);
        if (party.Count < 2) return false;
        Fix64 taken = _economy.TakeGoods(origin, BarterValue, LootPreference.FoodOnly);
        if (taken <= Fix64.Zero) return false;
        var trip = new Expedition { Kind = ExpeditionKind.Barter, Civ = a, TargetCiv = b, FromSettlement = origin, ToSettlement = target,
            ArriveSeason = _season + SeasonsFor(travel), Value = taken };
        for (int i = 0; i < ids.Count; i++) { trip.Members.Add(ids[i]); trip.Strengths.Add(party[i].Strength); }
        _expeditions.Add(trip);
        _dip.RecordBarter(a, b, _season);
        return true;
    }

    private ulong TradedGoodsMask()
    {
        ulong mask = 0;
        foreach (string good in TradedGoods)
        {
            int t = _catalog.GateTargetIndex(good);
            if (t >= 0) mask |= 1UL << t;
        }
        return mask;
    }

    // ---- raids ----------------------------------------------------------------------------

    private bool Hungry(int civ)
    {
        for (int s = 0; s < _sCount; s++)
            if (_sCiv[s] == civ && !_free[s] && _economy.SettlementLite(s).LastFoodSecurity < Fix64.FromRatio(8, 10)) return true;
        return false;
    }

    /// <summary>Food gifts and barter wait until every settlement in the sender's civilization is above the short-food band.</summary>
    private bool HasFoodExportShortage(int civ)
    {
        for (int s = 0; s < _sCount; s++)
            if (_sCiv[s] == civ && !_free[s] && _sPop[s] > 0 &&
                _economy.SettlementLite(s).LastFoodSecurity < FoodExportSafetyFloor) return true;
        return false;
    }

    private bool ConsiderRaid(int c, int o)
    {
        if (!_research.IsDone(c, _p.War02)) return false;
        Posture posture = (Posture)_posture[c];
        if (posture is Posture.Fortify or Posture.Prosper) return false;
        CivilizationDirection direction = DirectionOf(c);
        if (AvoidsDiscretionaryConflict(direction) && posture != Posture.Raid) return false;
        if (_dip.InTruce(c, o, _season) || _season - _dip.LastRaidBy(c, o) < RaidCooldownSeasons) return false;
        if (_pacts.Count > 0 && HasPact(c, o)) return false;
        bool wants = posture == Posture.Raid || direction == CivilizationDirection.Offensive || _dip.Relations(c, o) < Diplomacy.HostileBelow ||
                     (_archetypes[c] == EconomyArchetype.Warlord && Hungry(c) && _dip.Relations(c, o) < 10);
        if (!wants) return false;
        return LaunchRaid(c, o, forecast: true);
    }

    /// <summary>
    /// Sends a raid now. With <paramref name="forecast"/> the Elders rehearse it first and stay home unless the odds and the
    /// value are good (the Civ Mind's rule); without it the raid goes regardless (a scenario hook for tests and the harness).
    /// </summary>
    public bool LaunchRaid(int c, int o, bool forecast)
    {
        Posture posture = (Posture)_posture[c];
        (int origin, int target) = ClosestPair(c, o);
        if (origin < 0) { Trace?.Invoke("raid: no pair"); return false; }
        origin = BestOrigin(c, _sTile[target]);
        int adults = AdultCount(origin);
        int percent = posture == Posture.Raid ? 30 : 20; // of the adults, rounded up (13 §5.2)
        int size = Math.Max(4, (adults * percent + 99) / 100);
        return SendRaid(c, o, origin, target, size, forecast);
    }

    /// <summary>Sends a raid party of up to <paramref name="size"/> from <paramref name="origin"/> to a chosen settlement.</summary>
    private bool SendRaid(int c, int o, int origin, int target, int size, bool forecast)
    {
        int travel = Travel(c, _sTile[origin], _sTile[target]);
        if (travel == int.MaxValue || (forecast && travel > ReachOf(c) * 3)) { Trace?.Invoke($"raid: travel {travel}"); return false; }
        Levy? levy = LevyFor(c, target);
        List<Fighter> party;
        List<long> ids;
        if (levy is null)
            party = PickParty(origin, c, size, attacking: true, out ids, battleTile: _sTile[target]);
        else
        {
            party = new List<Fighter>();
            ids = new List<long>();
            for (int i = 0; i < levy.Members.Count; i++)
            {
                long id = levy.Members[i];
                if (!_economy.TryFigure(id, out _) || _economy.IsWounded(id)) continue;
                party.Add(FighterOf(id, levy.Strengths[i]));
                ids.Add(id);
            }
        }
        if (party.Count < 4) { Trace?.Invoke($"raid: party {party.Count}"); return false; }

        if (forecast)
        {
            // The Elders' forecast: rehearse the raid against what is there and go if it pays and the odds are good enough.
            List<Fighter> defenders = Fighters(target, attacking: false, out _, _sTile[target]);
            Defenses defenses = DefensesOf(target);
            Weapon(c, out bool ranged);
            int wins = 0, deaths = 0;
            for (int t = 0; t < ForecastTrials; t++)
            {
                RaidOutcome rehearsal = Raids.Resolve(party, defenders, defenses, ranged, _seed, ForecastStream ^ (ulong)(c * 4099 + o * 97 + t) ^ (ulong)_season * 7919UL);
                if (rehearsal.Success) wins++;
                deaths += rehearsal.Battle.AttackerDead.Count;
            }
            Fix64 p = Fix64.FromRatio(wins, ForecastTrials);
            Fix64 net = Raids.NetValue(p, Raids.CarryPerRaider * party.Count, Fix64.FromRatio(deaths, ForecastTrials), LifeValue, RaidRelationsCost);
            Trace?.Invoke($"raid forecast civ{c}->civ{o}: party {party.Count} vs {defenders.Count} defenders, success {p.ToDoubleForDisplay():F2}, net {net.ToDoubleForDisplay():F1}");
            if (p < _raidMargin[c] || net <= Fix64.Zero) return false;
        }

        if (levy is not null && !TryTakeLevy(c, target, out party)) return false;
        if (levy is not null)
        {
            ids.Clear();
            foreach (Fighter fighter in party) ids.Add(fighter.Id);
        }

        var e = new Expedition { Kind = ExpeditionKind.Raid, Civ = c, TargetCiv = o, FromSettlement = origin, ToSettlement = target,
            ArriveSeason = _season + SeasonsFor(travel) };
        for (int i = 0; i < ids.Count; i++) { e.Members.Add(ids[i]); e.Strengths.Add(party[i].Strength); }
        _expeditions.Add(e);
        RaidCount++;
        _events.Add(new PoliticsEvent(_tick, (byte)c, PoliticsEventKind.RaidLaunched, o, party.Count, target));
        return true;
    }

    private int AdultCount(int settlement)
    {
        var records = new List<LivingEconomyModel.FighterRecord>();
        _economy.ListFightingAge(settlement, records);
        int n = 0;
        foreach (var r in records) if (r.Age < 45) n++;
        return n;
    }

    // ---- war, campaigns, peace ------------------------------------------------------------

    private Fix64 FieldStrength(int civ)
    {
        Fix64 total = Fix64.Zero;
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] != civ || _free[s]) continue;
            foreach (Fighter f in Fighters(s, attacking: true, out _)) total += f.Strength;
        }
        return total;
    }

    private void ConsiderWar(int c, int o)
    {
        if (_dip.AtWar(c, o) || _dip.Allied(c, o) || AreCollectiveSecurityPartners(c, o) || _dip.InTruce(c, o, _season) || RepublicDelaysWar(c, o)) return;
        if (_pacts.Count > 0 && HasPact(c, o)) return;
        if (!_research.IsDone(c, _p.War02)) return;
        Posture posture = (Posture)_posture[c];
        if (posture is Posture.Fortify or Posture.Prosper) return;
        CivilizationDirection direction = DirectionOf(c);
        if (AvoidsDiscretionaryConflict(direction) && posture != Posture.Raid) return;
        if (_dip.Relations(c, o) >= Diplomacy.HostileBelow) return;
        if (posture != Posture.Raid && direction != CivilizationDirection.Offensive && _archetypes[c] != EconomyArchetype.Warlord) return;
        // A war of conquest needs the field: one and a half times the rival's strength (13 §8.4).
        if (FieldStrength(c) < FieldStrength(o) * Fix64.FromRatio(15, 10)) return;

        // The built-in Civ Mind can still start wars for Council-controlled seats. Apply the same
        // Concord assembly rule used by explicit war orders and the Strategist: only a defensive
        // pact entry is exempt, and every other declaration waits for its one-use mandate.
        bool defensivePactEntry = IsDefensivePactEntry(c, o);
        if (CharterOf(c) == WorldCharter.Concord && !defensivePactEntry)
        {
            int authorizationIndex = c * _civs + o;
            if (!_assemblyWarAuthorizations[authorizationIndex])
            {
                if (!_assemblyMotion.HasValue) OrderAssemblyWarAuthorization(c, o);
                return;
            }
            _assemblyWarAuthorizations[authorizationIndex] = false;
        }
        DeclareWarAcrossCollectivePacts(c, o);
    }

    private bool ConsiderCampaign(int c, int o)
    {
        CivilizationDirection direction = DirectionOf(c);
        if (AvoidsDiscretionaryConflict(direction) && (Posture)_posture[c] != Posture.Raid) return false;
        return LaunchAssault(c, o, requireOdds: true);
    }

    /// <summary>
    /// Sends the field army against the rival's nearest settlement. With <paramref name="requireOdds"/> it goes only with 1.5
    /// times the defenders' effective strength (13 §8.4); without it, regardless (a scenario hook).
    /// </summary>
    public bool LaunchAssault(int c, int o, bool requireOdds)
    {
        (int origin, int target) = ClosestPair(c, o);
        if (origin < 0) return false;
        return SendAssault(c, o, target, requireOdds);
    }

    private bool SendAssault(int c, int o, int target, bool requireOdds)
    {
        bool walled = DefensesOf(target).StoneWalls;
        if (walled && UnderInvestment(target)) return false;
        foreach (Expedition e in _expeditions) if (e.Kind == ExpeditionKind.Assault && e.Civ == c && e.TargetCiv == o) return false;
        foreach (Occupation occ in _occupations) if (occ.Civ == c && _sCiv[occ.Settlement] == o) return false;
        int origin = BestCampaignOrigin(c, _sTile[target]);
        if (origin < 0) return false;
        int travel = Travel(c, _sTile[origin], _sTile[target]);
        if (travel == int.MaxValue || (requireOdds && travel > ReachOf(c) * 3)) return false;

        // The field army: up to 60% of the fighters in every own settlement within the campaign gather radius.
        var force = new List<Fighter>();
        var ids = new List<long>();
        Fix64 strength = Fix64.Zero;
        for (int s = 0; s < _sCount; s++)
        {
            if (_sCiv[s] != c || _free[s] || HexGrid.Distance(_sTile[s], _sTile[origin], _width) > CampaignGatherRange) continue;
            List<Fighter> here = Fighters(s, attacking: true, out List<long> hereIds, _sTile[target]);
            int allowed = Math.Max(0, Math.Min(here.Count - CampaignHomeReserve, here.Count * 6 / 10));
            var ordered = new List<Fighter>(here);
            ordered.Sort((x, y) => x.Strength != y.Strength ? y.Strength.CompareTo(x.Strength) : x.Id.CompareTo(y.Id));
            for (int i = 0; i < allowed; i++) { force.Add(ordered[i]); ids.Add(ordered[i].Id); strength += ordered[i].Strength; }
        }
        // A raised levy stands against its chosen target and supplies the next assault/investment host.
        Levy? levy = LevyFor(c, target);
        if (levy is not null)
        {
            force.Clear(); ids.Clear(); strength = Fix64.Zero;
            for (int i = 0; i < levy.Members.Count; i++)
            {
                long id = levy.Members[i];
                if (!_economy.TryFigure(id, out _) || _economy.IsWounded(id)) continue;
                force.Add(FighterOf(id, levy.Strengths[i])); ids.Add(id); strength += levy.Strengths[i];
            }
        }
        Fix64 defence = Fix64.Zero;
        foreach (Fighter f in Fighters(target, attacking: false, out _, _sTile[target])) defence += f.Strength;
        if (walled)
        {
            // The 1.2 threshold includes home ground (×1.1), but excludes the ×3 wall multiplier.
            defence *= Fix64.FromRatio(11, 10);
        }
        else
        {
            Defenses defenses = DefensesOf(target, c);
            ApplyModernTankCounter(c, force, ref defenses);
            strength = Fix64.Zero;
            foreach (Fighter fighter in force) strength += fighter.Strength;
            defence *= defenses.Multiplier();
        }
        int minimumAttackers = requireOdds ? CampaignMinimumAttackers : Captures.MinHolders;
        if (force.Count < minimumAttackers) return false;
        if (walled)
        {
            if (!Sieges.CanInvest(strength, defence)) return false;
        }
        else if (requireOdds && strength < defence * Fix64.FromRatio(15, 10)) return false;
        if (levy is not null && !TryTakeLevy(c, target, out _)) return false;
        var assault = new Expedition { Kind = ExpeditionKind.Assault, Civ = c, TargetCiv = o, FromSettlement = origin, ToSettlement = target,
            ArriveSeason = _season + SeasonsFor(travel) };
        for (int i = 0; i < ids.Count; i++) { assault.Members.Add(ids[i]); assault.Strengths.Add(force[i].Strength); }
        _expeditions.Add(assault);
        _events.Add(new PoliticsEvent(_tick, (byte)c, PoliticsEventKind.AssaultLaunched, o, force.Count, target));
        return true;
    }

    private void ConsiderPeace(int a, int b)
    {
        int since = _warSince[a * _civs + b];
        int age = _season - since;
        CivilizationDirection direction = DirectionOf(a);
        int peaceAfter = AvoidsDiscretionaryConflict(direction) ? 8 : 12;
        bool weary = age >= peaceAfter || _failedCampaigns[a * _civs + b] >= 2 || _failedCampaigns[b * _civs + a] >= 2;
        if (!weary || age < 4) return;
        if (!TryEndWar(a, b)) return;
        _events.Add(new PoliticsEvent(_tick, (byte)a, PoliticsEventKind.PeaceMade, b, age, 0));
        _events.Add(new PoliticsEvent(_tick, (byte)b, PoliticsEventKind.PeaceMade, a, age, 0));
        _failedCampaigns[a * _civs + b] = 0;
        _failedCampaigns[b * _civs + a] = 0;
    }

    private CivilizationDirection DirectionOf(int civ) => Guidance?.DirectionOf(civ) ?? CivilizationDirection.Balanced;

    private static bool AvoidsDiscretionaryConflict(CivilizationDirection direction)
        => direction is CivilizationDirection.Defensive or CivilizationDirection.Growth or
            CivilizationDirection.Prosperity or CivilizationDirection.Discovery;

    /// <summary>Whether an assault between the pair is still traveling, investing, or holding an occupation.</summary>
    private bool HasUnresolvedAssault(int a, int b)
    {
        foreach (Expedition expedition in _expeditions)
            if (expedition.Kind == ExpeditionKind.Assault && IsPair(expedition.Civ, expedition.TargetCiv, a, b)) return true;
        foreach (Investment investment in _investments)
            if (IsPair(investment.Civ, investment.TargetCiv, a, b)) return true;
        foreach (Occupation occupation in _occupations)
            if (IsPair(occupation.Civ, _sCiv[occupation.Settlement], a, b)) return true;
        return false;
    }

    private static bool IsPair(int first, int second, int a, int b)
        => first == a && second == b || first == b && second == a;

    // ---- parties arrive -------------------------------------------------------------------

    private void ResolveExpeditions()
    {
        var arriving = new List<Expedition>();
        foreach (Expedition e in _expeditions) if (e.ArriveSeason <= _season) arriving.Add(e);
        // Raids on caravans meet them on the road, before any caravan unloads this season (docs/MVP/22 §6.3).
        foreach (Expedition e in arriving)
        {
            if (e.Kind != ExpeditionKind.Raid || e.TargetParty < 0 || !_expeditions.Remove(e)) continue;
            ArriveCaravanRaid(e);
        }
        foreach (Expedition e in arriving)
        {
            if (e.Kind == ExpeditionKind.Raid && e.TargetParty >= 0) continue;
            if (!_expeditions.Remove(e)) continue;
            if (TurnedBackAtSea(e)) continue;
            if (e.Kind == ExpeditionKind.Raid && e.TargetCampId >= 0)
            {
                ArriveMiningCampRaid(e);
                continue;
            }
            switch (e.Kind)
            {
                case ExpeditionKind.Gift: ArriveGift(e); break;
                case ExpeditionKind.Barter: ArriveBarter(e); break;
                case ExpeditionKind.Raid: ArriveRaid(e); break;
                case ExpeditionKind.Assault: ArriveAssault(e); break;
                case ExpeditionKind.Explore: ArriveExplore(e); break;
                case ExpeditionKind.Caravan: ArriveCaravan(e); break;
            }
        }
    }

    private List<Fighter> AliveFighters(Expedition e, out List<long> ids)
    {
        var list = new List<Fighter>();
        ids = new List<long>();
        for (int i = 0; i < e.Members.Count; i++)
        {
            if (!_economy.TryFigure(e.Members[i], out _) || _economy.IsWounded(e.Members[i])) continue;
            list.Add(FighterOf(e.Members[i], e.Strengths[i]));
            ids.Add(e.Members[i]);
        }
        return list;
    }

    private bool TargetStillThere(Expedition e)
        => e.ToSettlement < _sCount && !_free[e.ToSettlement] && _sCiv[e.ToSettlement] == e.TargetCiv;

    private void ArriveGift(Expedition e)
    {
        if (!TargetStillThere(e)) { _economy.GiveGoods(e.FromSettlement, e.Value); return; }
        if (HasFoodExportShortage(e.Civ)) { _economy.GiveGoods(e.FromSettlement, e.Value); return; }
        // Spoilage on the road costs a tenth; the goods become the recipients' (13 §4.1).
        _economy.GiveGoods(e.ToSettlement, e.Value * Fix64.FromRatio(9, 10));
        int delta = Math.Max(2, 10 - 2 * Math.Max(0, _dip.GiftsThisYear(e.Civ, e.TargetCiv) - 1));
        _dip.Shift(e.Civ, e.TargetCiv, delta);
        Gifts++;
        _events.Add(new PoliticsEvent(_tick, (byte)e.Civ, PoliticsEventKind.Gift, e.TargetCiv, e.Value.FloorToInt(), delta));
    }

    private void ArriveBarter(Expedition e)
    {
        if (e.Leg == 0)
        {
            if (!TargetStillThere(e)) { _economy.GiveGoods(e.FromSettlement, e.Value); return; }
            if (HasFoodExportShortage(e.Civ)) { _economy.GiveGoods(e.FromSettlement, e.Value); return; }
            // In the Bronze Age the partner answers with trade goods valued by scarcity (docs/MVP/22 §6.1), else food for food.
            (TradeGood good, Fix64 quantity) = ChooseBarterGood(e.Civ, e.FromSettlement, e.ToSettlement, e.Value);
            if (good != TradeGood.None)
            {
                _economy.GiveGoods(e.ToSettlement, e.Value);
                ulong traded = TradedGoodsMask();
                _research.AddSeen(e.Civ, _research.SeenMask(e.TargetCiv) & traded);
                _research.AddSeen(e.TargetCiv, _research.SeenMask(e.Civ) & traded);
                e.Leg = 1;
                e.Good = good;
                e.Cargo = quantity;
                e.ArriveSeason = _season + Math.Max(1, SeasonsFor(Travel(e.Civ, _sTile[e.ToSettlement], _sTile[e.FromSettlement])));
                _expeditions.Add(e);
                return;
            }
            // Both sides gain at least 10% in value (13 §4.2): the partner gets our goods and loads theirs for the way back.
            _economy.GiveGoods(e.ToSettlement, e.Value * TradeGain);
            Fix64 back = _economy.TakeGoods(e.ToSettlement, e.Value, LootPreference.FoodOnly);
            ulong goods = TradedGoodsMask();
            _research.AddSeen(e.Civ, _research.SeenMask(e.TargetCiv) & goods);
            _research.AddSeen(e.TargetCiv, _research.SeenMask(e.Civ) & goods);
            e.Leg = 1;
            e.Value = back;
            e.ArriveSeason = _season + Math.Max(1, SeasonsFor(Travel(e.Civ, _sTile[e.ToSettlement], _sTile[e.FromSettlement])));
            _expeditions.Add(e);
            return;
        }
        if (e.Good != TradeGood.None) Unload(e.FromSettlement, e.Good, e.Cargo);
        else _economy.GiveGoods(e.FromSettlement, e.Value * TradeGain);
        _dip.Shift(e.Civ, e.TargetCiv, 3);
        BarterTrips++;
        _events.Add(new PoliticsEvent(_tick, (byte)e.Civ, PoliticsEventKind.Barter, e.TargetCiv, e.Value.FloorToInt(), 0));
    }

    private void ArriveRaid(Expedition e)
    {
        int c = e.Civ, o = e.TargetCiv;
        if (!TargetStillThere(e)) return;
        List<Fighter> raiders = AliveFighters(e, out _);
        if (raiders.Count < 3) return;
        List<Fighter> defenders = Fighters(e.ToSettlement, attacking: false, out _, _sTile[e.ToSettlement]);
        Defenses defenses = DefensesOf(e.ToSettlement);
        Weapon(c, out bool ranged);
        bool withdrawIfAlerted = RaidResponseOf(e.ToSettlement) == RaidResponse.Withdraw;
        bool preparedWarning = withdrawIfAlerted && e.WarnedTargetCiv == o &&
            e.WarnedTargetSettlement == e.ToSettlement && e.WarningSeason >= 0 && e.WarningSeason < _season;
        ulong stream = RaidStream ^ (ulong)(c * 4099 + o * 97) ^ (ulong)_season * 104729UL;
        RaidOutcome outcome = Raids.Resolve(raiders, defenders, defenses, ranged, _seed, stream,
            withdrawIfAlerted, preparedWarning);
        outcome = RepelAtFrontier(outcome, c, e.ToSettlement, stream);
        RaidOutcome? shadowStand = null;
        if (outcome.Withdrew && IsRaidWithdrawalTraceTargetForDiagnostics(o))
            shadowStand = Raids.Resolve(raiders, defenders, defenses, ranged, _seed, stream, withdrawIfAlerted: false);
        ObserveSettlementRaid(e.ToSettlement, _season, raiders.Count, c);
        ApplyCasualties(outcome.Battle.AttackerDead, outcome.Battle.AttackerWounded, "settlementRaid");
        ApplyCasualties(outcome.Battle.DefenderDead, outcome.Battle.DefenderWounded, "settlementRaid");
        NoteBattleDeeds(raiders, defenders, outcome.Battle, e.ToSettlement);

        Fix64 loot = Fix64.Zero;
        if (outcome.Success)
        {
            loot = _economy.TakeGoods(e.ToSettlement, outcome.LootCapacity, LootPreference.PreservedFoodThenToolsThenFresh);
            _economy.GiveGoods(e.FromSettlement, loot * Fix64.FromRatio(8, 10));
            for (int i = 0; i < outcome.StructuresBurned; i++) _economy.BurnStructure(e.ToSettlement);
            RaidsSucceeded++;
        }
        if (IsRaidWithdrawalTraceTargetForDiagnostics(o))
            AddRaidWithdrawalArrivalTraceForDiagnostics(RaidWithdrawalPolicy.FormatArrivalTrace(_season, e.ToSettlement,
                c, raiders.Count, withdrawIfAlerted ? RaidResponse.Withdraw : RaidResponse.Stand, outcome.Surprised,
                outcome.Success, outcome.Withdrew, loot.FloorToInt(), outcome.Battle.DefenderDead.Count,
                outcome.Battle.DefenderWounded.Count, shadowStand, preparedWarning, outcome.SurpriseRoll));
        bool atWar = _dip.AtWar(c, o);
        bool peaceful = _dip.Relations(c, o) > 0;
        bool deaths = outcome.Battle.DefenderDead.Count > 0;
        // Target Cohesion -10 (-5 with burial rites); the raiders +5 on success and -10 on failure (13 §5.4).
        _economy.AdjustCohesion(e.ToSettlement, WarCohesion(o, Fix64.FromRatio(_research.IsDone(o, _p.Bel01) ? -5 : -10, 100)));
        _economy.NoteRaided(e.ToSettlement);
        if (e.FromSettlement < _sCount) _economy.AdjustCohesion(e.FromSettlement, WarCohesion(c, Fix64.FromRatio(outcome.Success ? 5 : -10, 100)));
        _dip.Shift(c, o, deaths ? -50 : -30);
        if (peaceful && !atWar) _dip.AdjustReputation(c, -10);
        _dip.RecordRaid(c, o, _season);
        int fight = PoliticsEvent.PackFight(raiders.Count, defenders.Count,
            outcome.Battle.AttackerDead.Count + outcome.Battle.AttackerWounded.Count, outcome.Battle.DefenderDead.Count + outcome.Battle.DefenderWounded.Count);
        // The raiders bring home Raids.DeliveredLootShare of what was taken; the target lost all of it.
        _events.Add(new PoliticsEvent(_tick, (byte)c, PoliticsEventKind.RaidResolved, o, outcome.Success ? 1 : 0, (loot * Raids.DeliveredLootShare).FloorToInt(), _sTile[e.ToSettlement], fight));
        _events.Add(new PoliticsEvent(_tick, (byte)o, PoliticsEventKind.RaidResolved, c, outcome.Success ? 2 : 3, loot.FloorToInt(), _sTile[e.ToSettlement], fight));
    }

    /// <summary>
    /// A raid that would have succeeded crosses the target's built frontier segment (DEF-07) with probability 0.3; otherwise the raiders cannot get over it and
    /// turn back with no loot (the losses of the fight stand). Only a segment facing the raiders' civilization counts, and only a successful raid is affected.
    /// </summary>
    private RaidOutcome RepelAtFrontier(RaidOutcome outcome, int raiderCiv, int targetSettlement, ulong stream)
    {
        if (!outcome.Success || outcome.Withdrew || !_economy.IronChain || !_research.IsDone(_sCiv[targetSettlement], _p.Def07) ||
            !_economy.FrontierWallFacing(targetSettlement, raiderCiv)) return outcome;
        Pcg32 rng = Pcg32.ForStream(_seed, stream ^ 0x46524F4E54494552UL, (ulong)targetSettlement, _season);
        if (rng.NextFix01() < Sieges.FrontierRaidSuccess) return outcome;
        return new RaidOutcome
        {
            Success = false, Surprised = outcome.Surprised, SurpriseRoll = outcome.SurpriseRoll, Withdrew = false, Battle = outcome.Battle,
            LootCapacity = Fix64.Zero, StructuresBurned = 0,
        };
    }

    internal RaidOutcome FixtureRepelAtFrontier(RaidOutcome outcome, int raiderCiv, int targetSettlement, ulong stream) => RepelAtFrontier(outcome, raiderCiv, targetSettlement, stream);

    private void ArriveMiningCampRaid(Expedition e)
    {
        if (!_economy.TryMiningCampById(e.TargetCampId, out MiningCampView camp) || camp.Civilization != e.TargetCiv || camp.Tile != e.TargetTile || camp.Crew < 2)
            return;
        List<Fighter> raiders = AliveFighters(e, out _);
        if (raiders.Count < 3) return;
        var records = new List<LivingEconomyModel.FighterRecord>();
        _economy.ListMiningCampCrew(camp.Id, records);
        Fix64 defenderStrength = Weapon(e.TargetCiv, out _) * Fix64.FromRatio(6, 10);
        var defenders = new List<Fighter>(records.Count);
        foreach (LivingEconomyModel.FighterRecord record in records)
            if (!record.Wounded) defenders.Add(FighterOf(record.Id, defenderStrength));
        Weapon(e.Civ, out bool ranged);
        RaidOutcome outcome = Raids.Resolve(raiders, defenders, Defenses.None, ranged, _seed,
            RaidStream ^ 0x4D494E4543414D50UL ^ (ulong)(e.Civ * 4099 + camp.Id * 97) ^ (ulong)_season * 104729UL);
        ApplyCasualties(outcome.Battle.AttackerDead, outcome.Battle.AttackerWounded, "miningCampRaid");
        ApplyCasualties(outcome.Battle.DefenderDead, outcome.Battle.DefenderWounded, "miningCampRaid");
        NoteBattleDeeds(raiders, defenders, outcome.Battle, e.FromSettlement);

        Fix64 loot = Fix64.Zero;
        if (outcome.Success)
        {
            string? ore = _economy.MiningCampGoodId(camp.Deposit);
            Fix64 unitValue = ore is null ? Fix64.Zero : _economy.GoodBarterValue(ore);
            if (ore is not null && unitValue > Fix64.Zero)
            {
                Fix64 moved = _economy.TransferGood(camp.ParentSettlementIndex, e.FromSettlement, ore,
                    outcome.LootCapacity * Raids.DeliveredLootShare / unitValue);
                loot = moved * unitValue;
            }
            RaidsSucceeded++;
        }
        bool atWar = _dip.AtWar(e.Civ, e.TargetCiv);
        bool peaceful = _dip.Relations(e.Civ, e.TargetCiv) > 0;
        bool deaths = outcome.Battle.DefenderDead.Count > 0;
        _economy.AdjustCohesion(camp.ParentSettlementIndex, WarCohesion(e.TargetCiv, Fix64.FromRatio(_research.IsDone(e.TargetCiv, _p.Bel01) ? -5 : -10, 100)));
        _economy.NoteRaided(camp.ParentSettlementIndex);
        _economy.AdjustCohesion(e.FromSettlement, WarCohesion(e.Civ, Fix64.FromRatio(outcome.Success ? 5 : -10, 100)));
        _dip.Shift(e.Civ, e.TargetCiv, deaths ? -50 : -30);
        if (peaceful && !atWar) _dip.AdjustReputation(e.Civ, -10);
        _dip.RecordRaid(e.Civ, e.TargetCiv, _season);
        int fight = PoliticsEvent.PackFight(raiders.Count, defenders.Count,
            outcome.Battle.AttackerDead.Count + outcome.Battle.AttackerWounded.Count, outcome.Battle.DefenderDead.Count + outcome.Battle.DefenderWounded.Count);
        _events.Add(new PoliticsEvent(_tick, (byte)e.Civ, PoliticsEventKind.RaidResolved, e.TargetCiv,
            outcome.Success ? 1 : 0, loot.FloorToInt(), camp.Tile, fight));
        _events.Add(new PoliticsEvent(_tick, (byte)e.TargetCiv, PoliticsEventKind.RaidResolved, e.Civ,
            outcome.Success ? 2 : 3, loot.FloorToInt(), camp.Tile, fight));
    }

    private void ArriveAssault(Expedition e)
    {
        int c = e.Civ, o = e.TargetCiv;
        if (!TargetStillThere(e)) return;
        // Keep the guard for out-of-band war-state changes; ordinary peace is blocked until this assault resolves.
        if (!_dip.AtWar(c, o)) return;
        List<Fighter> attackers = AliveFighters(e, out _);
        if (attackers.Count < Captures.MinHolders) return;
        if (DefensesOf(e.ToSettlement).StoneWalls)
        {
            BeginInvestment(e);
            return;
        }
        List<Fighter> defenders = Fighters(e.ToSettlement, attacking: false, out _, _sTile[e.ToSettlement]);
        Defenses defenses = DefensesOf(e.ToSettlement, c);
        ApplyModernTankCounter(c, attackers, ref defenses);
        BattleResult result = Captures.Assault(attackers, defenders, defenses, childrenInside: true, _seed, AssaultStream ^ (ulong)(c * 4099 + o * 97) ^ (ulong)_season * 7907UL);
        ApplyCasualties(result.AttackerDead, result.AttackerWounded, "assault");
        ApplyCasualties(result.DefenderDead, result.DefenderWounded, "assault");
        NoteBattleDeeds(attackers, defenders, result, e.ToSettlement);
        bool won = Captures.CanHold(result);
        int fight = PoliticsEvent.PackFight(attackers.Count, defenders.Count,
            result.AttackerDead.Count + result.AttackerWounded.Count, result.DefenderDead.Count + result.DefenderWounded.Count);
        _events.Add(new PoliticsEvent(_tick, (byte)c, PoliticsEventKind.AssaultResolved, o, won ? 1 : 0, e.ToSettlement, _sTile[e.ToSettlement], fight));
        _events.Add(new PoliticsEvent(_tick, (byte)o, PoliticsEventKind.AssaultResolved, c, won ? 2 : 3, e.ToSettlement, _sTile[e.ToSettlement], fight));
        if (!won)
        {
            _failedCampaigns[c * _civs + o]++;
            return;
        }
        var occupation = new Occupation { Civ = c, Settlement = e.ToSettlement, SinceSeason = _season,
            RequiredSeasons = Captures.OccupationSeasons(_sPop[e.ToSettlement]) };
        for (int i = 0; i < e.Members.Count; i++)
        {
            long id = e.Members[i];
            bool fought = false;
            foreach (Fighter f in attackers) if (f.Id == id) { fought = true; break; }
            // Survivors are the ones who fought and neither fell nor were hurt.
            if (fought && !result.AttackerDead.Contains(id) && !result.AttackerWounded.Contains(id))
            { occupation.Members.Add(id); occupation.Strengths.Add(e.Strengths[i]); }
        }
        _occupations.Add(occupation);
        _events.Add(new PoliticsEvent(_tick, (byte)c, PoliticsEventKind.Occupied, o, occupation.Members.Count, e.ToSettlement));
    }

    // ---- occupation and capture -----------------------------------------------------------

    private void AdvanceOccupations()
    {
        var done = new List<Occupation>();
        foreach (Occupation occ in _occupations)
        {
            var holders = new List<Fighter>();
            for (int i = 0; i < occ.Members.Count; i++)
                if (_economy.TryFigure(occ.Members[i], out _) && !_economy.IsWounded(occ.Members[i]))
                    holders.Add(FighterOf(occ.Members[i], occ.Strengths[i]));
            int loser = _sCiv[occ.Settlement];
            if (holders.Count < Captures.MinHolders || _free[occ.Settlement])
            {
                _events.Add(new PoliticsEvent(_tick, (byte)occ.Civ, PoliticsEventKind.OccupationBroken, loser, occ.Settlement, 0));
                done.Add(occ);
                continue;
            }
            if (ReliefBreaksOccupation(occ, holders))
            {
                _events.Add(new PoliticsEvent(_tick, (byte)occ.Civ, PoliticsEventKind.OccupationBroken, loser, occ.Settlement, 1));
                done.Add(occ);
                continue;
            }
            if (_season - occ.SinceSeason >= occ.RequiredSeasons)
            {
                Capture(occ, loser);
                done.Add(occ);
            }
        }
        foreach (Occupation occ in done) _occupations.Remove(occ);
    }

    /// <summary>A relief force from the loser's nearby settlements fights the occupiers; if it breaks them the hold fails (13 §8.2).</summary>
    private bool ReliefBreaksOccupation(Occupation occ, List<Fighter> holders)
    {
        int loser = _sCiv[occ.Settlement];
        var relief = new List<Fighter>();
        for (int s = 0; s < _sCount; s++)
        {
            if (s == occ.Settlement || _sCiv[s] != loser || _free[s]) continue;
            if (HexGrid.Distance(_sTile[s], _sTile[occ.Settlement], _width) > 8) continue;
            List<Fighter> here = Fighters(s, attacking: true, out _);
            int allowed = Math.Max(0, Math.Min(here.Count - 2, here.Count * 6 / 10));
            for (int i = 0; i < allowed; i++) relief.Add(here[i]);
        }
        if (relief.Count == 0) return false;
        BattleResult result = Captures.Assault(relief, holders, Defenses.None, childrenInside: false, _seed,
            AssaultStream ^ 0x4C4945UL ^ (ulong)(occ.Settlement * 131) ^ (ulong)_season * 6151UL);
        ApplyCasualties(result.AttackerDead, result.AttackerWounded, "occupationRelief");
        ApplyCasualties(result.DefenderDead, result.DefenderWounded, "occupationRelief");
        return result.Winner == BattleWinner.Attacker;
    }

    /// <summary>
    /// The settlement changes hands (docs/MVP/13 §8.3): about half its people stay and join the captor; the rest walk to
    /// the loser's nearest settlement, or become Free Folk if there is none within reach. Assimilated people are
    /// unsettled until their Cohesion recovers.
    /// </summary>
    private void Capture(Occupation occ, int loser, int assimilationPenalty = 0)
    {
        int s = occ.Settlement, captor = occ.Civ;
        var people = new List<FigureView>();
        _economy.ListFigures(s, people);
        int staying = AssimilatedShare(captor, loser, people.Count, assimilationPenalty);
        // Who stays is drawn by lot, not by age or sex.
        Pcg32 rng = Pcg32.ForStream(_seed, CaptureStream, (ulong)s, _season);
        var order = new List<long>();
        foreach (FigureView p in people) order.Add(p.Id);
        for (int i = order.Count - 1; i > 0; i--)
        {
            int j = (int)rng.NextBelow((uint)(i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }
        var fleeing = new List<long>();
        for (int i = staying; i < order.Count; i++) fleeing.Add(order[i]);
        fleeing.Sort();

        int refuge = NearestRefuge(loser, s);
        if (fleeing.Count > 0)
        {
            if (refuge >= 0) foreach (long id in fleeing) _economy.RelocateFigure(id, refuge);
            else FoundFreeFolk(loser, s, fleeing);
        }
        _economy.TransferSettlement(s, captor);
        RefreshSettlements();
        // Taken people carry a Cohesion debt of 20 points that recovers at 2 a season (13 §8.3); from the captor's KEY-3 the
        // economy's live Cohesion holds it instead (07d R7: captured C 25, with the configured term and recovery).
        if (!_economy.NoteCaptured(s))
        {
            Fix64 debt = Fix64.FromRatio(20, 100);
            _economy.AdjustCohesion(s, -debt);
            _cohesionDebt[s] = debt;
        }
        _dip.Shift(captor, loser, -70);
        CaptureCount++;
        _events.Add(new PoliticsEvent(_tick, (byte)captor, PoliticsEventKind.Captured, loser, s, staying));
        _events.Add(new PoliticsEvent(_tick, (byte)loser, PoliticsEventKind.Captured, captor, s, -staying));
    }

    private int AssimilatedShare(int captor, int loser, int people, int assimilationPenalty = 0)
    {
        int percent = 50;
        if (_research.IsDone(captor, _p.Gov03)) percent += 10;
        if (_dip.Relations(captor, loser) > Diplomacy.HostileBelow) percent += 10;
        if (_season - _dip.LastRaidBy(captor, loser) <= 8) percent -= 20;
        return people * Math.Clamp(percent - assimilationPenalty, 0, 100) / 100;
    }

    private int NearestRefuge(int loser, int lost)
    {
        int best = -1, bestDistance = 16;
        for (int s = 0; s < _sCount; s++)
        {
            if (s == lost || _sCiv[s] != loser || _free[s]) continue;
            int d = HexGrid.Distance(_sTile[s], _sTile[lost], _width);
            if (d < bestDistance) { bestDistance = d; best = s; }
        }
        return best;
    }

    /// <summary>People with nowhere to go found a neutral camp near the lost settlement (13 §9).</summary>
    private void FoundFreeFolk(int loser, int lost, List<long> people)
    {
        int best = -1, bestDistance = int.MaxValue;
        for (int tile = 0; tile < _generated.TileCount; tile++)
        {
            WorldTile t = _generated.TileAt(tile);
            if (t.HabitableWeight == 0 || t.Biome == Biome.Mountain || !_economy.IsCleanCoreSite(tile)) continue;
            bool clear = true;
            for (int s = 0; s < _sCount && clear; s++)
                if (HexGrid.Distance(_sTile[s], tile, _width) < 7) clear = false;
            if (!clear) continue;
            int d = HexGrid.Distance(_sTile[lost], tile, _width);
            if (d < bestDistance) { bestDistance = d; best = tile; }
        }
        if (best < 0) return;
        int id = _economy.FoundSettlement(loser, best, people);
        RefreshSettlements();
        _free[id] = true;
        _events.Add(new PoliticsEvent(_tick, (byte)loser, PoliticsEventKind.FreeFolkFounded, -1, id, people.Count));
    }

    /// <summary>
    /// Puts the civilization's best fighters in a settlement it has just beaten, as if an assault had won (a scenario hook):
    /// the hold then runs its course and the settlement changes hands unless relief breaks it.
    /// </summary>
    public bool Occupy(int attacker, int settlement)
    {
        int origin = BestOrigin(attacker, _sTile[settlement]);
        if (origin < 0) return false;
        List<Fighter> party = PickParty(origin, attacker, 8, attacking: true, out List<long> ids, stayHome: 0);
        if (party.Count < Captures.MinHolders) return false;
        var occupation = new Occupation { Civ = attacker, Settlement = settlement, SinceSeason = _season,
            RequiredSeasons = Captures.OccupationSeasons(_sPop[settlement]) };
        for (int i = 0; i < ids.Count; i++) { occupation.Members.Add(ids[i]); occupation.Strengths.Add(party[i].Strength); }
        _occupations.Add(occupation);
        _events.Add(new PoliticsEvent(_tick, (byte)attacker, PoliticsEventKind.Occupied, _sCiv[settlement], occupation.Members.Count, settlement));
        return true;
    }

    /// <summary>Makes peace or war directly (a scenario hook; the Civ Mind decides in play).</summary>
    public void SetWar(int a, int b, bool war)
    {
        if (war && !_dip.AtWar(a, b))
        {
            _dip.DeclareWar(a, b);
            RecordWarInitiator(a, b);
            _warSince[a * _civs + b] = _season;
            _warSince[b * _civs + a] = _season;
            Wars++;
        }
        else if (!war && _dip.AtWar(a, b))
        {
            _dip.MakePeace(a, b, _season);
            ClearWarInitiator(a, b);
        }
    }

    /// <summary>
    /// DIP-09: a resident embassy stands between two civilizations that have met, are not at war and have not turned hostile (relations at or above zero); a stranger does
    /// not stay at the court of an enemy. It needs no order: one embassy per rival, kept while those conditions hold. Read live, nothing is stored.
    /// </summary>
    public bool ResidentEmbassy(int civ, int other)
        => civ != other && _dip.Contacted(civ, other) && !_dip.AtWar(civ, other) && _dip.Relations(civ, other) >= 0;
}
