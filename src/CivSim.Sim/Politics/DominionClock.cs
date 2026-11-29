using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;

namespace CivSim.Sim.Politics;

/// <summary>What the Dominion clock announced at a season end (docs/MVP/43 §8.1a). Transient: not hashed and not saved.</summary>
public enum DominionEventKind : byte
{
    /// <summary>A civilization's share crossed 40%: a public warning to every civilization.</summary>
    Warning = 1,
    /// <summary>A civilization qualified (at least 50% of habitable land and at least twice the runner-up) and its five-year clock started.</summary>
    ClockStarted = 2,
    /// <summary>The leader failed a clause at a season end: the clock is back to zero.</summary>
    ClockBroken = 3,
    /// <summary>The clock reached five years: the civilization wins by Dominion and the match ends for everyone.</summary>
    Won = 4,
}

/// <param name="Kind">What happened.</param>
/// <param name="Civ">The civilization concerned (the leader).</param>
/// <param name="ShareBasisPoints">Its share of all habitable land at that season end, in basis points.</param>
public readonly record struct DominionEvent(DominionEventKind Kind, int Civ, int ShareBasisPoints);

/// <summary>
/// The Dominion victory (docs/MVP/01 §7.2, docs/MVP/41 §6, docs/MVP/43 §8.1a; owner decisions 2026-11-28): a civilization **qualifies** at a season
/// end when its share of all habitable land (owned weight over all habitable weight, Free Folk and unclaimed land included) is at least 50% **and**
/// at least twice the next-largest *civilization's* share. The clock runs while the same civilization qualifies at every season end and **wins at 20
/// consecutive season ends (five years)**; one failed check resets it to zero. Any civilization's win, a rival's included, ends the match for everyone.
/// A public warning fires each time a civilization crosses 40%.
/// <para>
/// Only a match of the Industry chapter has one (decision D18 of docs/MVP/43): every older chapter keeps its own endings and its bytes unchanged. The
/// state is hashed into the match checksum and written as an optional snapshot trailer in that chapter only. All numbers are drafts for the
/// acceptance series (B7-04); integers only, ties go to the lower civilization id.
/// </para>
/// </summary>
public sealed class DominionClock
{
    /// <summary>Share (basis points) a civilization must hold to qualify: 50%.</summary>
    public const int QualifyShareBasisPoints = 5_000;
    /// <summary>The leader must also hold at least this multiple of the runner-up's share.</summary>
    public const int RunnerUpMultiple = 2;
    /// <summary>Consecutive qualifying season ends that win: 20 (five years).</summary>
    public const int WinSeasons = 20;
    /// <summary>Share (basis points) whose upward crossing broadcasts the public warning: 40%.</summary>
    public const int WarningShareBasisPoints = 4_000;
    /// <summary>A civilization that fell under this share (35%) may be warned about again on its next crossing of 40% (draft hysteresis, so a share hovering at 40% does not repeat the alert every season).</summary>
    public const int RearmShareBasisPoints = 3_500;

    private const uint TrailerMagic = 0x434D4F44; // "DOMC" little-endian
    private const int TrailerVersion = 1;

    private readonly int _civs;
    private readonly bool[] _warned;
    private readonly List<DominionEvent> _events = new();
    private int _leader = -1, _clock, _startSeason = -1, _winner = -1, _winSeason = -1;

    public DominionClock(int civilizations)
    {
        if (civilizations < 1) throw new ArgumentOutOfRangeException(nameof(civilizations));
        _civs = civilizations;
        _warned = new bool[civilizations];
    }

    /// <summary>The civilization whose clock is running, or -1.</summary>
    public int Leader => _leader;
    /// <summary>Consecutive qualifying season ends so far (0 when no clock runs), up to <see cref="WinSeasons"/>.</summary>
    public int ClockSeasons => _clock;
    /// <summary>Season in which the running clock started (its first qualifying season end), or -1.</summary>
    public int StartSeason => _startSeason;
    /// <summary>Seasons left before the leader wins if it keeps qualifying; <see cref="WinSeasons"/> when no clock runs.</summary>
    public int SeasonsLeft => _winner >= 0 ? 0 : WinSeasons - _clock;
    /// <summary>True from the season end at which a civilization completed the clock; the match is over at the end of <see cref="WinSeason"/>.</summary>
    public bool HasWinner => _winner >= 0;
    /// <summary>The civilization that won by Dominion, or -1.</summary>
    public int Winner => _winner;
    /// <summary>The season whose end completed the winner's clock, or -1.</summary>
    public int WinSeason => _winSeason;
    /// <summary>The season in which the winner's final, unbroken run began, or -1 (kept after the win, for the end screen).</summary>
    public int WinnerRunStartSeason => _winner >= 0 ? _startSeason : -1;
    /// <summary>What the last <see cref="OnSeasonEnd"/> announced. Cleared at the next one; never saved.</summary>
    public IReadOnlyList<DominionEvent> LastEvents => _events;

    /// <summary>
    /// The standing at this instant: the largest civilization, its share and the runner-up's (the next-largest civilization, 0 if none owns land),
    /// in basis points. Pure; the frame uses it to show both numbers that would break a running clock.
    /// </summary>
    public static void Standing(ReadOnlySpan<int> shares, out int leader, out int leaderBasisPoints, out int runnerUpBasisPoints)
    {
        leader = -1; leaderBasisPoints = 0; runnerUpBasisPoints = 0;
        for (int c = 0; c < shares.Length; c++)
        {
            int share = shares[c];
            if (leader < 0 || share > leaderBasisPoints) { runnerUpBasisPoints = leaderBasisPoints; leader = c; leaderBasisPoints = share; }
            else if (share > runnerUpBasisPoints) runnerUpBasisPoints = share;
        }
        if (leaderBasisPoints == 0) leader = -1;
    }

    /// <summary>The standing of <paramref name="territory"/> now (see <see cref="Standing(ReadOnlySpan{int}, out int, out int, out int)"/>).</summary>
    public static void Standing(Territory territory, int civilizations, out int leader, out int leaderBasisPoints, out int runnerUpBasisPoints)
    {
        Span<int> shares = stackalloc int[civilizations];
        for (int c = 0; c < shares.Length; c++) shares[c] = territory.ShareBasisPoints(c);
        Standing(shares, out leader, out leaderBasisPoints, out runnerUpBasisPoints);
    }

    /// <summary>True when the standing meets both clauses: at least 50% and at least twice the runner-up.</summary>
    public static bool Qualifies(int leaderBasisPoints, int runnerUpBasisPoints)
        => leaderBasisPoints >= QualifyShareBasisPoints && (long)leaderBasisPoints >= (long)RunnerUpMultiple * runnerUpBasisPoints;

    /// <summary>
    /// The season-end check. Call once per season after territory has been updated; <paramref name="season"/> is tick / season ticks. Does nothing once
    /// a civilization has won.
    /// </summary>
    public void OnSeasonEnd(Territory territory, int season)
    {
        Span<int> shares = stackalloc int[_civs];
        for (int c = 0; c < shares.Length; c++) shares[c] = territory.ShareBasisPoints(c);
        OnSeasonEnd(shares, season);
    }

    /// <summary>The season-end check on explicit shares (basis points of all habitable land, one per civilization); the rule itself, testable without a map.</summary>
    public void OnSeasonEnd(ReadOnlySpan<int> shares, int season)
    {
        if (shares.Length != _civs) throw new ArgumentException("One share per civilization is required.", nameof(shares));
        _events.Clear();
        if (_winner >= 0) return;

        for (int c = 0; c < _civs; c++)
        {
            int share = shares[c];
            if (share >= WarningShareBasisPoints && !_warned[c]) { _warned[c] = true; _events.Add(new DominionEvent(DominionEventKind.Warning, c, share)); }
            else if (share < RearmShareBasisPoints) _warned[c] = false;
        }

        Standing(shares, out int leader, out int leaderShare, out int runnerUp);
        if (leader >= 0 && Qualifies(leaderShare, runnerUp))
        {
            if (_clock > 0 && _leader == leader) _clock++;
            else
            {
                _leader = leader; _clock = 1; _startSeason = season;
                _events.Add(new DominionEvent(DominionEventKind.ClockStarted, leader, leaderShare));
            }
            if (_clock >= WinSeasons)
            {
                _winner = leader; _winSeason = season;
                _events.Add(new DominionEvent(DominionEventKind.Won, leader, leaderShare));
            }
        }
        else if (_clock > 0)
        {
            _events.Add(new DominionEvent(DominionEventKind.ClockBroken, _leader, shares[_leader]));
            _leader = -1; _clock = 0; _startSeason = -1;
        }
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_leader); hasher.Add(_clock); hasher.Add(_startSeason); hasher.Add(_winner); hasher.Add(_winSeason);
        foreach (bool warned in _warned) hasher.Add(warned);
    }

    internal void WriteTrailer(BinaryWriter writer)
    {
        writer.Write(TrailerMagic);
        writer.Write(TrailerVersion);
        writer.Write(_civs);
        writer.Write(_leader); writer.Write(_clock); writer.Write(_startSeason); writer.Write(_winner); writer.Write(_winSeason);
        foreach (bool warned in _warned) writer.Write(warned);
    }

    internal void ReadTrailer(BinaryReader reader)
    {
        if (reader.ReadUInt32() != TrailerMagic || reader.ReadInt32() != TrailerVersion || reader.ReadInt32() != _civs)
            throw new InvalidDataException("The snapshot has no Dominion clock for this match.");
        int leader = reader.ReadInt32(), clock = reader.ReadInt32(), start = reader.ReadInt32(), winner = reader.ReadInt32(), winSeason = reader.ReadInt32();
        if (leader < -1 || leader >= _civs || winner < -1 || winner >= _civs || clock < 0 || clock > WinSeasons)
            throw new InvalidDataException("The snapshot contains an invalid Dominion clock.");
        for (int c = 0; c < _civs; c++) _warned[c] = reader.ReadBoolean();
        _leader = leader; _clock = clock; _startSeason = start; _winner = winner; _winSeason = winSeason;
        _events.Clear();
    }
}
