using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Randomness;

namespace CivSim.Sim.Politics;

/// <summary>Public status of the one Modern World Assembly motion currently awaiting its scheduled meeting.</summary>
public readonly record struct WorldAssemblyMotion(int Proposer, int Target, TradeGood Good, int MeetingSeason);

/// <summary>DIP-12's seeded annual assembly: proposals, public ballots and binding embargo resolutions.</summary>
public sealed partial class PoliticsSystem
{
    private static readonly ulong AssemblyScheduleStream = Hash64.OfString("politics.world_assembly.schedule");
    private const int AssemblyMeetingInterval = 4;
    private const int AssemblyYesRelationThreshold = -20;
    private WorldAssemblyMotion? _assemblyMotion;

    /// <summary>The public motion awaiting the next seeded assembly meeting, if one has been proposed.</summary>
    public WorldAssemblyMotion? PendingAssemblyMotion => _assemblyMotion;

    /// <summary>Propose a sanctions motion (None) or an embargo of one trade good against a contacted civilization.</summary>
    public bool OrderAssemblyVote(int civ, int target, TradeGood good)
    {
        if (!_economy.ModernChain || _p.Dip12 < 0 || (uint)civ >= (uint)_civs || (uint)target >= (uint)_civs ||
            civ == target || !_research.IsDone(civ, _p.Dip12) || !_dip.Contacted(civ, target) || _assemblyMotion.HasValue ||
            !IsAssemblyGood(good)) return false;

        int meetingSeason = NextAssemblyMeetingAfter(_season);
        _assemblyMotion = new WorldAssemblyMotion(civ, target, good, meetingSeason);
        PublishAssemblyEvent(observer => new PoliticsEvent(_tick, (byte)observer, PoliticsEventKind.AssemblyMotionProposed,
            target, civ, EncodeProposal(good, meetingSeason)));
        return true;
    }

    /// <summary>Called once at each season end after contacts have been updated.</summary>
    private void AdvanceWorldAssembly()
    {
        if (!_economy.ModernChain || _assemblyMotion is not { } motion || _season < motion.MeetingSeason) return;

        var ballots = new List<(int Civ, int Weight, bool Yes)>();
        int yesWeight = 0, noWeight = 0;
        for (int civ = 0; civ < _civs; civ++)
        {
            if (civ == motion.Target || _p.Dip12 < 0 || !_research.IsDone(civ, _p.Dip12) || !_dip.Contacted(civ, motion.Target)) continue;
            bool yes = civ == motion.Proposer || _dip.AtWar(civ, motion.Target) || _dip.Relations(civ, motion.Target) <= AssemblyYesRelationThreshold;
            int weight = CharterOf(civ) == WorldCharter.Concord ? 2 : 1;
            ballots.Add((civ, weight, yes));
            if (yes) yesWeight += weight;
            else noWeight += weight;
        }

        bool charterBlocked = CharterOf(motion.Proposer) == WorldCharter.Ascendancy &&
                              CharterOf(motion.Target) == WorldCharter.Concord;
        bool passed = yesWeight > noWeight && !charterBlocked;
        PublishAssemblyBallots(motion, ballots);
        PublishAssemblyEvent(observer => new PoliticsEvent(_tick, (byte)observer, PoliticsEventKind.AssemblyVoteResolved,
            motion.Target, (int)motion.Good, EncodeResult(yesWeight, noWeight, charterBlocked)));

        if (passed)
        {
            foreach (var ballot in ballots)
            {
                int voter = ballot.Civ;
                if (motion.Good == TradeGood.None)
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
                    motion.Target, voter, EncodeBallot(motion.Good, weight, yes)));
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

    private static int EncodeProposal(TradeGood good, int meetingSeason)
        => checked((meetingSeason << 4) | (int)good);

    private static int EncodeBallot(TradeGood good, int weight, bool yes)
        => (int)good | (weight << 8) | (yes ? 1 << 16 : 0);

    private static int EncodeResult(int yesWeight, int noWeight, bool charterBlocked)
        => yesWeight | (noWeight << 10) | (charterBlocked ? 1 << 20 : 0);

    private void HashWorldAssembly(ref StateHasher h)
    {
        h.Add(_assemblyMotion.HasValue);
        if (_assemblyMotion is not { } motion) return;
        h.Add(motion.Proposer); h.Add(motion.Target); h.Add((int)motion.Good); h.Add(motion.MeetingSeason);
    }

    private void WriteWorldAssemblySnapshot(BinaryWriter w)
    {
        w.Write(_assemblyMotion.HasValue);
        if (_assemblyMotion is not { } motion) return;
        w.Write(motion.Proposer); w.Write(motion.Target); w.Write((byte)motion.Good); w.Write(motion.MeetingSeason);
    }

    private void ReadWorldAssemblySnapshot(BinaryReader r)
    {
        _assemblyMotion = null;
        if (!r.ReadBoolean()) return;
        int proposer = r.ReadInt32(), target = r.ReadInt32();
        TradeGood good = (TradeGood)r.ReadByte();
        int meetingSeason = r.ReadInt32();
        if ((uint)proposer >= (uint)_civs || (uint)target >= (uint)_civs || proposer == target ||
            !IsAssemblyGood(good) || meetingSeason <= _season || _p.Dip12 < 0 || !_research.IsDone(proposer, _p.Dip12))
            throw new InvalidDataException("The Modern World Assembly motion is invalid.");
        _assemblyMotion = new WorldAssemblyMotion(proposer, target, good, meetingSeason);
    }
}
