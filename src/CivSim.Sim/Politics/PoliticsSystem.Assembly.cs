using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Randomness;

namespace CivSim.Sim.Politics;

/// <summary>The motion type the Modern World Assembly can decide.</summary>
public enum WorldAssemblyMotionKind : byte { Embargo, Sanctions, WarAuthorization }

/// <summary>Public status of the one Modern World Assembly motion currently awaiting its scheduled meeting.</summary>
public readonly record struct WorldAssemblyMotion(int Proposer, int Target, WorldAssemblyMotionKind Kind, TradeGood Good, int MeetingSeason);

/// <summary>DIP-12's seeded annual assembly: proposals, public ballots and binding embargo resolutions.</summary>
public sealed partial class PoliticsSystem
{
    private static readonly ulong AssemblyScheduleStream = Hash64.OfString("politics.world_assembly.schedule");
    private const int AssemblyMeetingInterval = 4;
    private const int AssemblyYesRelationThreshold = -20;
    private WorldAssemblyMotion? _assemblyMotion;
    private readonly bool[] _assemblyWarAuthorizations = Array.Empty<bool>();

    /// <summary>The public motion awaiting the next seeded assembly meeting, if one has been proposed.</summary>
    public WorldAssemblyMotion? PendingAssemblyMotion => _assemblyMotion;

    /// <summary>Propose a sanctions motion (None) or an embargo of one trade good against a contacted civilization.</summary>
    public bool OrderAssemblyVote(int civ, int target, TradeGood good)
    {
        if (!CanProposeAssemblyMotion(civ, target) || !IsAssemblyGood(good)) return false;

        return ProposeAssemblyMotion(civ, target, good == TradeGood.None ? WorldAssemblyMotionKind.Sanctions : WorldAssemblyMotionKind.Embargo, good);
    }

    /// <summary>Propose a public, one-use authorization for Concord to declare an offensive war on a contacted target.</summary>
    public bool OrderAssemblyWarAuthorization(int civ, int target)
    {
        if (!CanProposeAssemblyMotion(civ, target) || CharterOf(civ) != WorldCharter.Concord || HasAssemblyWarAuthorization(civ, target) ||
            _dip.AtWar(civ, target) || _dip.Allied(civ, target) || AreCollectiveSecurityPartners(civ, target)) return false;
        return ProposeAssemblyMotion(civ, target, WorldAssemblyMotionKind.WarAuthorization, TradeGood.None);
    }

    /// <summary>Whether an assembly majority has authorized this civilization's next offensive war against the target.</summary>
    public bool HasAssemblyWarAuthorization(int civ, int target)
        => (uint)civ < (uint)_civs && (uint)target < (uint)_civs && _assemblyWarAuthorizations[civ * _civs + target];

    /// <summary>Whether a Modern collective-security member can join an existing war between its bloc and the target's bloc.</summary>
    public bool CanEnterCollectiveDefense(int civ, int target)
        => (uint)civ < (uint)_civs && (uint)target < (uint)_civs && IsDefensivePactEntry(civ, target);

    private bool CanProposeAssemblyMotion(int civ, int target)
        => _economy.ModernChain && _p.Dip12 >= 0 && (uint)civ < (uint)_civs && (uint)target < (uint)_civs &&
           civ != target && _research.IsDone(civ, _p.Dip12) && _dip.Contacted(civ, target) && !_assemblyMotion.HasValue;

    private bool ProposeAssemblyMotion(int civ, int target, WorldAssemblyMotionKind kind, TradeGood good)
    {
        int meetingSeason = NextAssemblyMeetingAfter(_season);
        _assemblyMotion = new WorldAssemblyMotion(civ, target, kind, good, meetingSeason);
        PublishAssemblyEvent(observer => new PoliticsEvent(_tick, (byte)observer, PoliticsEventKind.AssemblyMotionProposed,
            target, civ, EncodeProposal(kind, good, meetingSeason)));
        return true;
    }

    /// <summary>Called once at each season end after contacts have been updated.</summary>
    private void AdvanceWorldAssembly()
    {
        if (!_economy.ModernChain) return;
        if (!_assemblyMotion.HasValue) ScheduleNuclearEmbargo();
        if (_assemblyMotion is not { } motion || _season < motion.MeetingSeason) return;

        var ballots = new List<(int Civ, int Weight, bool Yes)>();
        int yesWeight = 0, noWeight = 0;
        for (int civ = 0; civ < _civs; civ++)
        {
            if (civ == motion.Target || _p.Dip12 < 0 || !_research.IsDone(civ, _p.Dip12) || !_dip.Contacted(civ, motion.Target)) continue;
            bool yes = civ == motion.Proposer || _dip.AtWar(civ, motion.Target) || _dip.Relations(civ, motion.Target) <= AssemblyYesRelationThreshold;
            int weight = ConcordCharterActive(civ) ? 2 : 1;
            ballots.Add((civ, weight, yes));
            if (yes) yesWeight += weight;
            else noWeight += weight;
        }

        bool charterBlocked = CharterOf(motion.Proposer) == WorldCharter.Ascendancy &&
                              CharterOf(motion.Target) == WorldCharter.Concord;
        bool passed = yesWeight > noWeight && !charterBlocked;
        PublishAssemblyBallots(motion, ballots);
        PublishAssemblyEvent(observer => new PoliticsEvent(_tick, (byte)observer, PoliticsEventKind.AssemblyVoteResolved,
            motion.Target, PackKindAndGood(motion.Kind, motion.Good), EncodeResult(yesWeight, noWeight, charterBlocked)));

        if (passed)
        {
            if (motion.Kind == WorldAssemblyMotionKind.WarAuthorization)
                _assemblyWarAuthorizations[motion.Proposer * _civs + motion.Target] = true;
            else foreach (var ballot in ballots)
            {
                int voter = ballot.Civ;
                if (motion.Kind == WorldAssemblyMotionKind.Sanctions)
                {
                    for (int value = (int)TradeGood.Tin; value < (int)TradeGood.Iron; value++)
                        ApplyEmbargo(voter, motion.Target, (TradeGood)value, on: true);
                }
                else ApplyEmbargo(voter, motion.Target, motion.Good, on: true);
            }
        }
        _assemblyMotion = null;
    }

    private void PublishAssemblyBallots(WorldAssemblyMotion motion, List<(int Civ, int Weight, bool Yes)> ballots)
    {
        foreach (int observer in AssemblyMembers())
            foreach ((int voter, int weight, bool yes) in ballots)
                _events.Add(new PoliticsEvent(_tick, (byte)observer, PoliticsEventKind.AssemblyVoteCast,
                    motion.Target, voter, EncodeBallot(motion.Kind, motion.Good, weight, yes)));
    }

    private void PublishAssemblyEvent(Func<int, PoliticsEvent> create)
    {
        foreach (int member in AssemblyMembers()) _events.Add(create(member));
    }

    private IEnumerable<int> AssemblyMembers()
    {
        if (!_economy.ModernChain || _p.Dip12 < 0) yield break;
        for (int civ = 0; civ < _civs; civ++)
            if (_research.IsDone(civ, _p.Dip12)) yield return civ;
    }

    private int NextAssemblyMeetingAfter(int season)
    {
        uint meetingSeasonOfYear = Pcg32.ForStream(_seed, AssemblyScheduleStream, 0, 0).NextBelow(AssemblyMeetingInterval);
        int offset = ((int)meetingSeasonOfYear - season % AssemblyMeetingInterval + AssemblyMeetingInterval) % AssemblyMeetingInterval;
        if (offset == 0) offset = AssemblyMeetingInterval;
        return checked(season + offset);
    }

    private static bool IsAssemblyGood(TradeGood good)
        => good == TradeGood.None || good is >= TradeGood.Tin and < TradeGood.Iron;

    private static int EncodeProposal(WorldAssemblyMotionKind kind, TradeGood good, int meetingSeason)
        => checked((meetingSeason << 6) | ((int)kind << 4) | (int)good);

    private static int EncodeBallot(WorldAssemblyMotionKind kind, TradeGood good, int weight, bool yes)
        => (int)good | (weight << 8) | (yes ? 1 << 16 : 0) | ((int)kind << 20);

    private static int EncodeResult(int yesWeight, int noWeight, bool charterBlocked)
        => yesWeight | (noWeight << 10) | (charterBlocked ? 1 << 20 : 0);

    private static int PackKindAndGood(WorldAssemblyMotionKind kind, TradeGood good)
        => (int)good | ((int)kind << 8);

    private bool IsDefensivePactEntry(int civ, int target)
    {
        if (!InCollectiveSecurityPact(civ)) return false;
        int[] attackers = PactWarParticipants(civ), defenders = PactWarParticipants(target);
        foreach (int attacker in attackers)
            foreach (int defender in defenders)
                if (_dip.AtWar(attacker, defender) && _warInitiator[attacker * _civs + defender] == defender) return true;
        return false;
    }

    private void RecordWarInitiator(int attacker, int defender)
    {
        _warInitiator[attacker * _civs + defender] = attacker;
        _warInitiator[defender * _civs + attacker] = attacker;
    }

    private void ClearWarInitiator(int a, int b)
    {
        _warInitiator[a * _civs + b] = -1;
        _warInitiator[b * _civs + a] = -1;
    }

    private bool AssemblyWarAuthorizedOrDefensive(int civ, int target)
        => CharterOf(civ) != WorldCharter.Concord || IsDefensivePactEntry(civ, target) || HasAssemblyWarAuthorization(civ, target);

    private void HashWorldAssembly(ref StateHasher h)
    {
        h.Add(_assemblyMotion.HasValue);
        if (_assemblyMotion is { } motion)
        {
            h.Add(motion.Proposer); h.Add(motion.Target); h.Add((int)motion.Kind); h.Add((int)motion.Good); h.Add(motion.MeetingSeason);
        }
        foreach (bool authorized in _assemblyWarAuthorizations) h.Add(authorized);
        foreach (int initiator in _warInitiator) h.Add(initiator);
    }

    private void WriteWorldAssemblySnapshot(BinaryWriter w)
    {
        w.Write(_assemblyMotion.HasValue);
        if (_assemblyMotion is { } motion)
        {
            w.Write(motion.Proposer); w.Write(motion.Target); w.Write((byte)motion.Kind); w.Write((byte)motion.Good); w.Write(motion.MeetingSeason);
        }
        w.Write(_assemblyWarAuthorizations.Length);
        foreach (bool authorized in _assemblyWarAuthorizations) w.Write(authorized);
        w.Write(_warInitiator.Length);
        foreach (int initiator in _warInitiator) w.Write(initiator);
    }

    private void ReadWorldAssemblySnapshot(BinaryReader r, int version)
    {
        _assemblyMotion = null;
        Array.Clear(_assemblyWarAuthorizations);
        if (r.ReadBoolean())
        {
            int proposer = r.ReadInt32(), target = r.ReadInt32();
            WorldAssemblyMotionKind kind;
            TradeGood good;
            if (version >= 4)
            {
                kind = (WorldAssemblyMotionKind)r.ReadByte();
                good = (TradeGood)r.ReadByte();
            }
            else
            {
                good = (TradeGood)r.ReadByte();
                kind = good == TradeGood.None ? WorldAssemblyMotionKind.Sanctions : WorldAssemblyMotionKind.Embargo;
            }
            int meetingSeason = r.ReadInt32();
            if ((uint)proposer >= (uint)_civs || (uint)target >= (uint)_civs || proposer == target ||
                (byte)kind > (byte)WorldAssemblyMotionKind.WarAuthorization || (kind == WorldAssemblyMotionKind.WarAuthorization
                    ? good != TradeGood.None || CharterOf(proposer) != WorldCharter.Concord
                    : !IsAssemblyGood(good) || kind == WorldAssemblyMotionKind.Embargo && good == TradeGood.None || kind == WorldAssemblyMotionKind.Sanctions && good != TradeGood.None) ||
                meetingSeason <= _season || _p.Dip12 < 0 || !_research.IsDone(proposer, _p.Dip12))
                throw new InvalidDataException("The Modern World Assembly motion is invalid.");
            _assemblyMotion = new WorldAssemblyMotion(proposer, target, kind, good, meetingSeason);
        }
        if (version >= 4)
        {
            int count = r.ReadInt32();
            if (count != _assemblyWarAuthorizations.Length) throw new InvalidDataException("The Modern World Assembly authorization state is invalid.");
            for (int i = 0; i < count; i++) _assemblyWarAuthorizations[i] = r.ReadBoolean();
        }
        if (version >= 12)
        {
            int count = r.ReadInt32();
            if (count != _warInitiator.Length) throw new InvalidDataException("The Modern war-entry state is invalid.");
            for (int i = 0; i < count; i++)
            {
                int initiator = r.ReadInt32();
                if (initiator < -1 || initiator >= _civs) throw new InvalidDataException("The Modern war-entry state is invalid.");
                _warInitiator[i] = initiator;
            }
        }
    }
}
