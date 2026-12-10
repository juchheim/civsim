using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Politics;

/// <summary>A DIP-07 wonder league or a Modern DIP-16 collective-security pact.</summary>
public sealed class League
{
    public List<int> Members { get; } = new();
    /// <summary>Modern-only classification, persisted in the Modern Charter snapshot tail.</summary>
    public bool CollectiveSecurity { get; set; }
}

/// <summary>
/// Leagues and collective-security pacts (DIP-07, DIP-16). A DIP-07 league is a set of mutually allied civilizations; when a member builds a Wonder, each partner may
/// pledge the Iron build labor of its most populous town for the season. A Modern DIP-16 pact is a standing bloc with mutual defense and shared embargoes.
/// </summary>
public sealed partial class PoliticsSystem
{
    private const int MaxLeagueMembers = 4;
    private readonly List<League> _leagues = new();

    public IReadOnlyList<League> Leagues => _leagues;

    public int LeagueOf(int civ)
    {
        for (int i = 0; i < _leagues.Count; i++) if (_leagues[i].Members.Contains(civ)) return i;
        return -1;
    }

    public bool InCollectiveSecurityPact(int civ)
    {
        int league = LeagueOf(civ);
        return _economy.ModernChain && league >= 0 && _leagues[league].CollectiveSecurity;
    }

    /// <summary>Whether two civilizations are protected by the same active DIP-16 pact.</summary>
    public bool AreCollectiveSecurityPartners(int a, int b)
        => a != b && InCollectiveSecurityPact(a) && LeagueOf(a) == LeagueOf(b);

    private bool ModernPactResearch(int civ) => _economy.ModernChain && Done(civ, _p.Dip16);

    /// <summary>Modern pact entry charge in Relations, with Charter prices from docs/MVP/42 §8.4.</summary>
    private int ModernPactJoinRelationsCost(int civ)
    {
        WorldCharter charter = CharterBenefitsVoided(civ) ? WorldCharter.None : CharterOf(civ);
        return charter switch
        {
            WorldCharter.Concord => 0,
            WorldCharter.Renown => 20,
            _ => 10,
        };
    }

    private bool PactMembersReady(League league)
    {
        if (!league.CollectiveSecurity) return false;
        foreach (int member in league.Members) if (!ModernPactResearch(member)) return false;
        return league.Members.Count >= 2;
    }

    /// <summary>
    /// Found a DIP-07 league or a DIP-16 collective-security pact, bring a partner into one, or upgrade a complete DIP-07 league. DIP-07 leagues require mutual
    /// alliances; Modern pacts require DIP-16 on every member and contact, but do not require the separate bilateral alliance. A pact protects at most four members.
    /// </summary>
    public bool OrderLeague(int civ, int partner)
    {
        if (!_economy.IronChain || (uint)civ >= (uint)_civs || (uint)partner >= (uint)_civs || civ == partner) return false;
        bool modernProposer = ModernPactResearch(civ);
        bool modernPact = modernProposer && ModernPactResearch(partner);
        if (modernProposer)
        {
            if (!modernPact || !_dip.Contacted(civ, partner) || _dip.AtWar(civ, partner)) return false;
        }
        else if (_p.Dip07 < 0 || !_research.IsDone(civ, _p.Dip07) || !_dip.Allied(civ, partner) || _dip.AtWar(civ, partner)) return false;
        int mine = LeagueOf(civ), theirs = LeagueOf(partner);
        if (mine >= 0 && mine == theirs)
        {
            League existing = _leagues[mine];
            if (!modernPact || existing.CollectiveSecurity) return false;
            foreach (int member in existing.Members)
            {
                if (member == civ) continue;
                if (!ModernPactResearch(member) || !_dip.Contacted(civ, member) || _dip.AtWar(civ, member)) return false;
            }
            existing.CollectiveSecurity = true;
            foreach (int member in existing.Members)
                _events.Add(new PoliticsEvent(_tick, (byte)member, PoliticsEventKind.LeagueJoined, -1, existing.Members.Count, 2));
            return true;
        }
        if (mine >= 0 && theirs >= 0) return false;
        int joiningMember = mine >= 0 ? partner : civ;
        if (mine < 0 && theirs < 0)
        {
            var league = new League { CollectiveSecurity = modernPact };
            league.Members.Add(Math.Min(civ, partner));
            league.Members.Add(Math.Max(civ, partner));
            _leagues.Add(league);
            if (modernPact)
                _dip.Shift(joiningMember, joiningMember == civ ? partner : civ, -ModernPactJoinRelationsCost(joiningMember));
        }
        else
        {
            League into = _leagues[mine >= 0 ? mine : theirs];
            int joiner = mine >= 0 ? partner : civ;
            if (into.Members.Count >= MaxLeagueMembers) return false;
            if (modernPact)
            {
                if (into.CollectiveSecurity && !PactMembersReady(into)) return false;
                foreach (int member in into.Members)
                    if (!ModernPactResearch(member) || !_dip.Contacted(joiner, member) || _dip.AtWar(joiner, member)) return false;
                int joinCost = ModernPactJoinRelationsCost(joiner);
                foreach (int member in into.Members) _dip.Shift(joiner, member, -joinCost);
                into.CollectiveSecurity = true;
            }
            else
            {
                if (into.CollectiveSecurity) return false;
                foreach (int member in into.Members) if (!_dip.Allied(joiner, member) || _dip.AtWar(joiner, member)) return false;
            }
            into.Members.Add(joiner);
            into.Members.Sort();
        }
        League formed = _leagues[LeagueOf(civ)];
        int eventType = formed.CollectiveSecurity ? 2 : 0;
        foreach (int member in formed.Members)
            _events.Add(new PoliticsEvent(_tick, (byte)member, PoliticsEventKind.LeagueJoined,
                member == joiningMember ? (member == civ ? partner : civ) : joiningMember, formed.Members.Count, eventType));
        return true;
    }

    /// <summary>Leave a Modern pact. The existing DIP-04 break terms supply the Relations and reputation cost.</summary>
    public bool OrderLeaveCollectiveSecurity(int civ)
    {
        if (!_economy.ModernChain || (uint)civ >= (uint)_civs) return false;
        int leagueIndex = LeagueOf(civ);
        if (leagueIndex < 0 || !PactMembersReady(_leagues[leagueIndex])) return false;
        League league = _leagues[leagueIndex];
        int before = league.Members.Count;
        foreach (int member in league.Members)
        {
            if (member == civ) continue;
            // Preserve the existing alliance invariant: leaving a pact also ends a separate bilateral alliance, then applies
            // the configured pact-break Relations penalty without being clamped at the alliance floor.
            _dip.BreakAlliance(civ, member);
            _dip.Shift(civ, member, _trade.PactBreakRelations);
        }
        _dip.AdjustReputation(civ, _trade.PactBreakReputation);
        league.Members.Remove(civ);
        _events.Add(new PoliticsEvent(_tick, (byte)civ, PoliticsEventKind.LeagueEnded, -1, before, 2));
        foreach (int member in league.Members)
            _events.Add(new PoliticsEvent(_tick, (byte)member, PoliticsEventKind.LeagueEnded, civ, before, 2));
        if (league.Members.Count < 2) _leagues.RemoveAt(leagueIndex);
        return true;
    }

    /// <summary>Apply mutual defense to an ordinary war declaration: a defender's pact partners enter against the attacker.</summary>
    private void DeclareWarAcrossCollectivePacts(int attacker, int defender)
    {
        // DIP-16 is collective defense, not an offensive alliance. An attack on a pact member
        // brings the other defenders into the war, but a member who starts a war does so alone.
        int[] attackers = new[] { attacker }, defenders = PactWarParticipants(defender);
        foreach (int a in attackers)
        foreach (int d in defenders)
        {
            if (a == d || _dip.AtWar(a, d)) continue;
            if (_pacts.Count > 0) BreakPacts(a, d);
            _dip.DeclareWar(a, d);
            RecordWarInitiator(a, d);
            _warSince[a * _civs + d] = _season;
            _warSince[d * _civs + a] = _season;
            Wars++;
            _events.Add(new PoliticsEvent(_tick, (byte)a, PoliticsEventKind.WarDeclared, d, 0, 0));
            _events.Add(new PoliticsEvent(_tick, (byte)d, PoliticsEventKind.WarDeclared, a, 1, 0));
        }
    }

    private int[] PactWarParticipants(int civ)
    {
        int league = LeagueOf(civ);
        return InCollectiveSecurityPact(civ) ? _leagues[league].Members.ToArray() : new[] { civ };
    }

    /// <summary>A season of league life: members who have fallen out of the alliance leave; partners pledge labor to a member's Wonder in progress.</summary>
    private void AdvanceLeagues()
    {
        if (!_economy.IronChain) return;
        for (int i = _leagues.Count - 1; i >= 0; i--)
        {
            League league = _leagues[i];
            bool collectiveSecurity = PactMembersReady(league);
            for (int a = league.Members.Count - 1; a >= 0; a--)
            {
                if (collectiveSecurity) break;
                bool fallenOut = false;
                foreach (int other in league.Members)
                    if (other != league.Members[a] && (!_dip.Allied(league.Members[a], other) || _dip.AtWar(league.Members[a], other))) { fallenOut = true; break; }
                if (!fallenOut) continue;
                _events.Add(new PoliticsEvent(_tick, (byte)league.Members[a], PoliticsEventKind.LeagueEnded, -1, league.Members.Count, 0));
                league.Members.RemoveAt(a);
            }
            if (league.Members.Count < 2) _leagues.RemoveAt(i);
        }
        // Pledges are decided fresh each season: first none, then each partner of a builder.
        for (int s = 0; s < _sCount; s++) _economy.SetWonderPledge(s, -1);
        foreach (League league in _leagues)
        {
            if (league.CollectiveSecurity) continue; // a security bloc shares defense and embargoes, not DIP-07 Wonder labor
            foreach (int builder in league.Members)
            {
                int site = _economy.WonderUnderConstruction(builder);
                if (site < 0) continue;
                foreach (int partner in league.Members)
                {
                    if (partner == builder) continue;
                    int contributor = _economy.LeagueContributor(partner);
                    if (contributor < 0 || _economy.WonderUnderConstruction(partner) >= 0) continue; // a partner building its own Wonder keeps its labor for it
                    _economy.SetWonderPledge(contributor, site);
                    _dip.Shift(partner, builder, 1);
                }
            }
        }
        AdvanceFiefInheritance(_season);
    }

    private void HashLeagues(ref StateHasher h)
    {
        h.Add(_leagues.Count);
        foreach (League league in _leagues)
        {
            h.Add(league.Members.Count); foreach (int m in league.Members) h.Add(m);
            if (_economy.ModernChain) h.Add(league.CollectiveSecurity);
        }
    }

    private void WriteLeagues(BinaryWriter w)
    {
        w.Write(_leagues.Count);
        foreach (League league in _leagues) { w.Write(league.Members.Count); foreach (int m in league.Members) w.Write(m); }
    }

    private void ReadLeagues(BinaryReader r)
    {
        _leagues.Clear();
        int count = r.ReadInt32();
        if (count < 0 || count > _civs) throw new InvalidDataException("Snapshot league count is invalid.");
        for (int i = 0; i < count; i++)
        {
            var league = new League();
            int members = r.ReadInt32();
            if (members < 2 || members > MaxLeagueMembers) throw new InvalidDataException("Snapshot league size is invalid.");
            for (int m = 0; m < members; m++)
            {
                int civ = r.ReadInt32();
                if ((uint)civ >= (uint)_civs || m > 0 && league.Members[m - 1] >= civ) throw new InvalidDataException("Snapshot league member or order is invalid.");
                league.Members.Add(civ);
            }
            _leagues.Add(league);
        }
    }

    internal void FixtureAdvanceLeagues() => AdvanceLeagues();
    internal void FixtureAlly(int a, int b) => _dip.Ally(a, b);
}
