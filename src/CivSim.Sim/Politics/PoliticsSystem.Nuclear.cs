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
    private readonly List<ModernNuclearStrike> _modernNuclearStrikes = new();
    private int _nextModernNuclearStrikeId;

    private readonly record struct ModernNuclearStrike(int Id, int Attacker, int Defender, int TargetSettlement, int LaunchSettlement, NuclearDelivery Delivery);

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
        if (!SightedRecently(civ, targetSettlement))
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
        AddNuclearStrikeEvent(strike, PoliticsEventKind.NuclearStrikeLaunched);
        return true;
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

            var targets = new List<(int Settlement, int Population)>();
            for (int settlement = 0; settlement < _economy.SettlementCount; settlement++)
            {
                var candidate = _economy.SettlementLite(settlement);
                int population = _economy.Population(settlement);
                if (candidate.Civilization != incoming.Attacker || _economy.IsFreeFolkSettlement(settlement) ||
                    population <= 0 || !SightedRecently(defender, settlement)) continue;
                targets.Add((settlement, population));
            }
            targets.Sort(static (a, b) => a.Population != b.Population
                ? b.Population.CompareTo(a.Population) : a.Settlement.CompareTo(b.Settlement));

            bool launched = false;
            int works = _economy.ModernEnrichmentWorksSettlement(defender);
            int rocketry = _catalog.IndexOf("INQ-17");
            foreach ((int target, _) in targets)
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
            Fix64 survivorShare = Fix64.One;
            for (int hit = 0; hit < hits; hit++) survivorShare *= Fix64.FromRatio(2, 5);
            int survivors = Math.Clamp((Fix64.FromInt(initialPopulation) * survivorShare + Fix64.Half).FloorToInt(), 0, initialPopulation);
            int killed = _economy.ModernStrikeKillFigures(targetId, initialPopulation - survivors, _seed, ModernNuclearStrikeStream);

            int center = _economy.SettlementLite(targetId).SiteTile;
            _economy.ModernDestroyStructuresAtTile(center);
            int neighborCount = HexGrid.Neighbors(center, _width, _height, neighbors);
            for (int n = 0; n < neighborCount; n++) _economy.ModernDestroyStructuresAtTile(neighbors[n]);
            for (int hit = cursor; hit < end; hit++) _economy.ApplyModernNuclearFallout(center);

            if (_economy.Population(targetId) < 6)
            {
                bool secondStrike = Done(successful[cursor].Defender, _catalog.IndexOf("DEF-14"));
                _economy.RazeSettlement(targetId, preserveModernWarheads: secondStrike);
            }

            for (int hit = cursor; hit < end; hit++) AddNuclearStrikeResolutionEvents(successful[hit], intercepted: false, killed);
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
        _events.Add(new PoliticsEvent(_tick, (byte)strike.Attacker, kind, strike.Defender, strike.TargetSettlement, (int)strike.Delivery, tile));
        _events.Add(new PoliticsEvent(_tick, (byte)strike.Defender, kind, strike.Attacker, strike.TargetSettlement, (int)strike.Delivery, tile));
    }

    private void AddNuclearStrikeResolutionEvents(ModernNuclearStrike strike, bool intercepted, int casualties)
    {
        PoliticsEventKind kind = intercepted ? PoliticsEventKind.NuclearStrikeIntercepted : PoliticsEventKind.NuclearStrikeResolved;
        int tile = _economy.SettlementLite(strike.TargetSettlement).SiteTile;
        _events.Add(new PoliticsEvent(_tick, (byte)strike.Attacker, kind, strike.Defender, strike.TargetSettlement, casualties, tile));
        _events.Add(new PoliticsEvent(_tick, (byte)strike.Defender, kind, strike.Attacker, strike.TargetSettlement, casualties, tile));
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
}
