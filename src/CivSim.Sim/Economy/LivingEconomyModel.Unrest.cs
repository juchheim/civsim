using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;

namespace CivSim.Sim.Economy;

/// <summary>
/// Unrest and strikes in the factory town (WP-E7-7 slice 2, docs/MVP/41 §5.3). A town with a factory or a mill keeps an unrest reading (0 to about 100) built from what the
/// sim already knows: the operatives' share of its adults, the pollution on its tile, crowding against its housing, a food shortfall and low Cohesion. Above a threshold it
/// rolls a seeded strike each season (its factory and mills idle for that season). SOC-13 and GOV-16 each halve the odds (typed <c>strike_odds</c>); GOV-16 also caps factory
/// coverage (typed <c>factory_coverage_cap</c>). Factory work drains the town's Cohesion (SOC-13 halves it), and a town with repeated strikes and low Cohesion feeds the existing
/// secession counter, at the rate GOV-13 lowers (typed <c>secession_roll</c>). Nothing runs outside the Industry chapter; the state is hashed and snapshotted only there.
/// </summary>
public enum IndustryNoteKind : byte { Strike = 1, Firedamp = 2 }

/// <summary>Something the Industry economy wants told: its kind, the town, and a count (the strike run, the miners killed).</summary>
/// <summary><see cref="Why"/> is a strike's main cause, read at the moment it began (<c>UnrestWhyOf</c>: 1 hands, 2 smoke, 3 crowding, 4 hunger, 5 loose hold; 0 for other notes).</summary>
public readonly record struct IndustryNote(IndustryNoteKind Kind, int Settlement, int Count, int Why = 0);

public sealed partial class LivingEconomyModel
{
    /// <summary>Unrest above this strikes at all; each point above adds this many permille a season, up to the cap (provisional: a healthy factory town reads about 20, a dirty hungry crowded one over 60).</summary>
    private const int UnrestThreshold = 30, StrikePermillePerPoint = 8, StrikePermilleCap = 400;
    /// <summary>Cohesion lost to factory work in a town whose factory is crewed by half its operatives or more; SOC-13 halves it (provisional).</summary>
    private const int FactoryCohesionDrain = 6;
    /// <summary>A run of this many strikes with Cohesion below this feeds the secession counter (provisional).</summary>
    private const int StrikeFeedRun = 2, StrikeFeedBelow = 30;

    private static readonly ulong StrikeStream = Hash64.OfString("economy.strike");
    private static readonly ulong StrikeFeedStream = Hash64.OfString("economy.strike.secession");

    private const uint UnrestSnapshotMagic = 0x5254_4E55; // "UNTR" little-endian
    private const ulong UnrestTag = 0x554E_5245_5354_3031; // "UNREST01"

    private readonly List<bool> _struck = new();
    private readonly List<IndustryNote> _notes = new();

    /// <summary>Moves the notes the economy made since the last call (a strike began, firedamp killed miners) into <paramref name="into"/> and clears them: told to the Chronicle by politics, never state.</summary>
    public int TakeIndustryNotes(List<IndustryNote> into)
    {
        int n = _notes.Count;
        into.AddRange(_notes);
        _notes.Clear();
        return n;
    }
    private readonly List<byte> _strikeRun = new();

    private void EnsureUnrest(int id)
    {
        while (_struck.Count <= id) { _struck.Add(false); _strikeRun.Add(0); }
    }

    /// <summary>A town with a factory or a mill: the only kind that can strike.</summary>
    private bool FactoryTown(SettlementState s)
        => IndustryChain && (FactoryCount(s) > 0 || PuddlingCount(s) + ConverterCount(s) > 0);

    private bool StrikeOn(SettlementState s) => IndustryChain && s.Id < _struck.Count && _struck[s.Id];

    private int StrikeRunOf(SettlementState s) => s.Id < _strikeRun.Count ? _strikeRun[s.Id] : 0;

    /// <summary>The town's unrest reading: operatives' share of adults, pollution, crowding, a food shortfall and low Cohesion, summed (each part capped).</summary>
    private int UnrestOf(SettlementState s) { (int a, int b, int c, int d, int e) = UnrestParts(s); return a + b + c + d + e; }

    /// <summary>The five parts of the reading in order: the factory's load, smoke, crowding, hunger, low Cohesion (what a strike's reason is read from).</summary>
    private (int Load, int Smoke, int Crowd, int Hunger, int Loose) UnrestParts(SettlementState s)
    {
        int pop = Math.Max(1, Population(s.Id));
        int adults = Math.Max(1, pop * 6 / 10);
        int load = Math.Min(30, OperativesHeld(s) * 100 / adults);
        int smoke = Math.Min(25, (PollutionAt(s.SiteTile) / 4).FloorToInt());
        Fix64 housing = HousingCap(s);
        int crowd = housing > Fix64.Zero ? Math.Min(20, (Fix64.Max(Fix64.Zero, Fix64.FromInt(pop) / housing - Fix64.One) * 100).FloorToInt()) : 0;
        int hunger = Math.Min(30, ((Fix64.One - s.FoodSecurity) * 30).FloorToInt());
        int loose = Math.Clamp((60 - CohesionPoints(s.Cohesion)) / 2, 0, 20);
        return (load, smoke, crowd, hunger, loose);
    }

    /// <summary>What presses hardest on a restless town: 1 the factory's hands, 2 smoke, 3 crowding, 4 hunger, 5 a loose hold on the town (0 when nothing does).</summary>
    private byte UnrestWhyOf(SettlementState s)
    {
        var p = UnrestParts(s);
        int[] v = { p.Load, p.Smoke, p.Crowd, p.Hunger, p.Loose };
        int best = 0;
        for (int i = 1; i < v.Length; i++) if (v[i] > v[best]) best = i;
        return v[best] <= 0 ? (byte)0 : (byte)(best + 1);
    }

    private int StrikeOddsPermille(SettlementState s)
    {
        int over = UnrestOf(s) - UnrestThreshold;
        if (over <= 0) return 0;
        Fix64 odds = Fix64.FromInt(Math.Min(StrikePermilleCap, over * StrikePermillePerPoint)) * Modifier(s.Civilization, "strike_odds");
        return odds.FloorToInt();
    }

    /// <summary>Season step: a factory town rolls its strike for this season (a seeded stream per town and season; a town that is not a factory town is calm).</summary>
    private void RollStrike(SettlementState s)
    {
        if (!IndustryChain) return;
        EnsureUnrest(s.Id);
        bool struck = false, was = _struck[s.Id];
        if (FactoryTown(s))
        {
            int odds = StrikeOddsPermille(s);
            struck = odds > 0 && Pcg32.ForStream(_seed, StrikeStream, (ulong)s.Id, checked((int)_seasonsCompleted)).NextBelow(1000) < (uint)odds;
            if (struck) _strikeRun[s.Id] = (byte)Math.Min(255, _strikeRun[s.Id] + 1);
            else if (_strikeRun[s.Id] > 0) _strikeRun[s.Id]--;
        }
        else _strikeRun[s.Id] = 0;
        _struck[s.Id] = struck;
        if (struck && !was) _notes.Add(new IndustryNote(IndustryNoteKind.Strike, s.Id, StrikeRunOf(s), UnrestWhyOf(s))); // the mill hands walked out (a Chronicle line)
    }

    /// <summary>The Cohesion target a factory's work takes off a town (SOC-13 halves it; zero without a crewed factory or outside Industry).</summary>
    private int FactoryDrainOf(SettlementState s)
    {
        if (!IndustryChain || FactoryCount(s) == 0 || OperativesHeld(s) < FactoryOperatives / 2) return 0;
        return Done(s.Civilization, "SOC-13") ? FactoryCohesionDrain / 2 : FactoryCohesionDrain;
    }

    /// <summary>
    /// Whether this season's low Cohesion counts toward secession because of strikes: a run of strikes, Cohesion under 30, and a seeded roll at GOV-13's rate (1 without it).
    /// </summary>
    private bool StrikeFeedsSecession(SettlementState s, int cohesion, int season)
    {
        if (!IndustryChain || StrikeRunOf(s) < StrikeFeedRun || cohesion >= StrikeFeedBelow) return false;
        Fix64 rate = Fix64.Min(Fix64.One, Modifier(s.Civilization, "secession_roll"));
        if (rate >= Fix64.One) return true;
        return Pcg32.ForStream(_seed, StrikeFeedStream, (ulong)s.Id, season).NextBelow(1000) < (uint)(rate * 1000).FloorToInt();
    }

    // ---- snapshot and hash ------------------------------------------------------------------------------

    private bool UnrestEntry(int id) => id < _struck.Count && (_struck[id] || _strikeRun[id] != 0);

    private void HashUnrest(ref StateHasher hash)
    {
        if (!IndustryChain) return;
        bool any = false;
        for (int i = 0; i < _struck.Count; i++)
        {
            if (!UnrestEntry(i)) continue;
            if (!any) { hash.Add(UnrestTag); any = true; }
            hash.Add(i);
            hash.Add(_struck[i] ? 1 : 0);
            hash.Add((int)_strikeRun[i]);
        }
    }

    private void WriteUnrest(BinaryWriter writer)
    {
        if (!IndustryChain) return;
        writer.Write(UnrestSnapshotMagic);
        int count = 0;
        for (int i = 0; i < _struck.Count; i++) if (UnrestEntry(i)) count++;
        writer.Write(count);
        for (int i = 0; i < _struck.Count; i++)
        {
            if (!UnrestEntry(i)) continue;
            writer.Write(i);
            writer.Write(_struck[i]);
            writer.Write(_strikeRun[i]);
        }
    }

    private void ReadUnrest(BinaryReader reader)
    {
        if (!IndustryChain) return;
        if (reader.ReadUInt32() != UnrestSnapshotMagic) throw new InvalidDataException("The snapshot has no Industry unrest section.");
        int count = reader.ReadInt32();
        if (count < 0 || count > _settlements.Count) throw new InvalidDataException("Invalid Industry unrest count.");
        _struck.Clear(); _strikeRun.Clear();
        int previous = -1;
        for (int n = 0; n < count; n++)
        {
            int id = reader.ReadInt32();
            if (id <= previous || id >= _settlements.Count) throw new InvalidDataException("Invalid Industry unrest settlement.");
            previous = id;
            EnsureUnrest(id);
            _struck[id] = reader.ReadBoolean();
            _strikeRun[id] = reader.ReadByte();
        }
    }

    private void CopyUnrestFrom(LivingEconomyModel source)
    {
        _struck.Clear(); _struck.AddRange(source._struck);
        _strikeRun.Clear(); _strikeRun.AddRange(source._strikeRun);
    }

    /// <summary>The share of a civilization's factory towns that are striking or about to (unrest over the threshold): the Council's urgency to answer them (SOC-13, GOV-16).</summary>
    public Fix64 FactoryUnrestShare(int civ)
    {
        if (!IndustryChain) return Fix64.Zero;
        int towns = 0, restless = 0;
        foreach (SettlementState s in _settlements)
        {
            if (!IsMember(s, civ) || !FactoryTown(s)) continue;
            towns++;
            if (StrikeOn(s) || UnrestOf(s) > UnrestThreshold) restless++;
        }
        return towns == 0 ? Fix64.Zero : Fix64.FromInt(restless) / towns;
    }

    /// <summary>The share of a civilization's towns whose tile is smoky (pollution of 20 or more): the Council's urgency for smoke abatement and clean water (FIR-16, MED-12, MED-16).</summary>
    public Fix64 SmokeShare(int civ)
    {
        if (!IndustryChain) return Fix64.Zero;
        int towns = 0, smoky = 0;
        foreach (SettlementState s in _settlements)
        {
            if (!IsMember(s, civ)) continue;
            towns++;
            if (PollutionAt(s.SiteTile) >= Fix64.FromInt(20)) smoky++;
        }
        return towns == 0 ? Fix64.Zero : Fix64.FromInt(smoky) / towns;
    }

    // ---- fixtures ---------------------------------------------------------------------------------------

    internal int FixtureUnrest(int settlementIndex) => UnrestOf(_settlements[settlementIndex]);
    internal int FixtureStrikeOdds(int settlementIndex) => StrikeOddsPermille(_settlements[settlementIndex]);
    internal bool FixtureStrikeOn(int settlementIndex) => StrikeOn(_settlements[settlementIndex]);
    internal int FixtureStrikeRun(int settlementIndex) => StrikeRunOf(_settlements[settlementIndex]);
    internal int FixtureFactoryDrain(int settlementIndex) => FactoryDrainOf(_settlements[settlementIndex]);
    internal void FixtureSetStrike(int settlementIndex, bool on, int run) { EnsureUnrest(settlementIndex); _struck[settlementIndex] = on; _strikeRun[settlementIndex] = (byte)run; }
    internal bool FixtureStrikeFeeds(int settlementIndex, int cohesion, int season) => StrikeFeedsSecession(_settlements[settlementIndex], cohesion, season);
    internal void FixtureSetFoodSecurity(int settlementIndex, Fix64 value) => _settlements[settlementIndex].FoodSecurity = value;
    internal void FixtureRollStrike(int settlementIndex) => RollStrike(_settlements[settlementIndex]);
}
