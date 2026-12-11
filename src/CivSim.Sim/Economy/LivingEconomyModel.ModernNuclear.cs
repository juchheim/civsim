using System;
using System.Collections.Generic;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;

namespace CivSim.Sim.Economy;

/// <summary>Modern nuclear-arms production and maintenance (docs/MVP/43 §6.5.1).</summary>
public sealed partial class LivingEconomyModel
{
    private const int MaxModernEnrichmentWorks = 1;
    private const int ModernEnrichmentOperators = 6;
    private static readonly Fix64 ModernEnrichmentPowerDemand = Fix64.FromInt(40);
    private static readonly Fix64 ModernWarheadPowerUpkeep = Fix64.FromInt(2);
    private static readonly Fix64 ModernWarheadAlloyUpkeep = Fix64.One;
    private static readonly Fix64 ModernWarheadProductionPerSeason = Fix64.FromRatio(1, 8);
    private const int ModernRocketAlloyCost = 10;
    private const int ModernRocketFuelCost = 10;

    /// <summary>Military upkeep discount granted while the civilization is party to an arms-control treaty.</summary>
    internal Func<int, Fix64>? ModernWarheadUpkeepFactor { get; set; }

    private int EnrichmentWorksCount(SettlementState s)
        => ModernChain ? IronWorksCount(s, IronStructure.EnrichmentWorks) : 0;

    private bool ModernEnrichmentWorksStaffed(SettlementState s)
        => ModernChain && EnrichmentWorksCount(s) > 0 && Done(s.Civilization, "WAR-16") &&
           OperatorsHeld(s) >= ModernOperatorsWanted(s);

    private Fix64 ModernNuclearGridDemand(SettlementState s)
    {
        if (!ModernChain) return Fix64.Zero;
        Fix64 works = ModernEnrichmentWorksStaffed(s) ? ModernEnrichmentPowerDemand : Fix64.Zero;
        Fix64 upkeep = ModernWarheadUpkeepFactor?.Invoke(s.Civilization) ?? Fix64.One;
        return works + ModernStock(s, ModernGood.Warhead) * ModernWarheadPowerUpkeep * upkeep + ModernArcFurnaceGridDemand(s);
    }

    private Fix64 ModernEnrichmentAlloyNeed(IronSpec spec)
        => ModernChain && spec.Name == "enrichment_works" ? Fix64.FromInt(spec.Alloy) : Fix64.Zero;

    /// <summary>Finds the unique E8 enrichment works city for a civilization, or -1.</summary>
    internal int ModernEnrichmentWorksSettlement(int civ)
    {
        if (!ModernChain || !Done(civ, "WAR-16")) return -1;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ && EnrichmentWorksCount(settlement) > 0) return settlement.Id;
        return -1;
    }

    internal Fix64 ModernNuclearWarheadCount(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return Fix64.Zero;
        Fix64 count = Fix64.Zero;
        foreach (SettlementState settlement in _settlements)
            if (settlement.Civilization == civ) count += ModernStock(settlement, ModernGood.Warhead);
        return count;
    }

    /// <summary>Returns the enrichment site when an own rocket launch is currently funded and legal, otherwise -1.</summary>
    internal int ModernNuclearRocketReadySettlement(int civ)
    {
        if (!ModernChain || !Done(civ, "INQ-17")) return -1;
        int worksId = ModernEnrichmentWorksSettlement(civ);
        if (worksId < 0) return -1;
        SettlementState works = _settlements[worksId];
        return ModernStock(works, ModernGood.Alloy) >= Fix64.FromInt(ModernRocketAlloyCost) &&
            ModernStock(works, ModernGood.Fuel) >= Fix64.FromInt(ModernRocketFuelCost)
            ? worksId : -1;
    }

    /// <summary>Whether the enrichment works currently hold a complete warhead spendable by either launch route.</summary>
    internal bool ModernNuclearLaunchWarheadReady(int civ)
    {
        int worksId = ModernEnrichmentWorksSettlement(civ);
        return worksId >= 0 && ModernStock(_settlements[worksId], ModernGood.Warhead) >= Fix64.One;
    }

    /// <summary>
    /// Atomically checks and pays for one E8 launch. Delivery 0 is a bomber from an operational airfield;
    /// delivery 1 is a rocket from the enrichment works. One warhead is removed when the launch is accepted.
    /// </summary>
    internal bool TrySpendModernNuclearLaunch(int civ, int launchSettlement, int delivery)
    {
        if (!ModernChain || (uint)launchSettlement >= (uint)_settlements.Count) return false;
        SettlementState launch = _settlements[launchSettlement];
        if (launch.Civilization != civ) return false;
        int worksId = ModernEnrichmentWorksSettlement(civ);
        if (worksId < 0) return false;
        SettlementState works = _settlements[worksId];
        if (ModernStock(works, ModernGood.Warhead) < Fix64.One) return false;

        if (delivery == 0)
        {
            if (!Done(civ, "WAR-15") || !Done(civ, "TRN-15") || !ModernAirfieldOperational(launch)) return false;
        }
        else if (delivery == 1)
        {
            if (!Done(civ, "INQ-17") || launchSettlement != worksId ||
                ModernStock(works, ModernGood.Alloy) < Fix64.FromInt(ModernRocketAlloyCost) ||
                ModernStock(works, ModernGood.Fuel) < Fix64.FromInt(ModernRocketFuelCost)) return false;
            AddStock(works, ModernSlot(ModernGood.Alloy), Fix64.FromInt(-ModernRocketAlloyCost));
            AddStock(works, ModernSlot(ModernGood.Fuel), Fix64.FromInt(-ModernRocketFuelCost));
        }
        else return false;

        AddStock(works, ModernSlot(ModernGood.Warhead), -Fix64.One);
        return true;
    }

    /// <summary>Seeded deterministic casualty application used by Modern strikes.</summary>
    internal int ModernStrikeKillFigures(int settlementId, int count, ulong seed, ulong stream)
        => ModernKillFigures(settlementId, count, seed, stream, EconomyDeathCause.NuclearStrike, "nuclear-strike-death");

    /// <summary>Seeded deterministic conventional casualties from a Modern air raid.</summary>
    internal int ModernAirRaidKillFigures(int settlementId, int count, ulong seed, ulong stream)
        => ModernKillFigures(settlementId, count, seed, stream, EconomyDeathCause.Violence, "air-raid-death");

    private int ModernKillFigures(int settlementId, int count, ulong seed, ulong stream, EconomyDeathCause cause, string retirementReason)
    {
        if (!ModernChain || (uint)settlementId >= (uint)_settlements.Count || count <= 0) return 0;
        var ids = new List<long>();
        for (int i = 0; i < FigureCount; i++)
        {
            FigureView figure = Figure(i);
            if (figure.SettlementId == settlementId) ids.Add(figure.Id);
        }
        if (ids.Count == 0) return 0;
        count = Math.Min(count, ids.Count);
        Pcg32 rng = Pcg32.ForStream(seed, stream, (ulong)(uint)settlementId, _seasonsCompleted);
        for (int i = ids.Count - 1; i > 0; i--)
        {
            int j = (int)rng.NextBelow((uint)(i + 1));
            (ids[i], ids[j]) = (ids[j], ids[i]);
        }
        int killed = 0;
        for (int i = 0; i < count; i++) if (KillFigureByModernStrike(ids[i], cause, retirementReason)) killed++;
        return killed;
    }

    private bool KillFigureByModernStrike(long figureId, EconomyDeathCause cause, string retirementReason)
    {
        int index = FigureIndex(figureId);
        if (index < 0) return false;
        FigureState figure = _figures[index];
        RecordIT6IronKitRetired(figure.Civilization, figure.SettlementId, figure.Kit, Fix64.One, retirementReason);
        _lastDeathEvents.Add(new EconomyDeathEvent(
            figure.Id, figure.Civilization, figure.SettlementId, figure.Age, figure.Female,
            figure.PregnancySeasons, cause, Fix64.Zero, Fix64.Zero, Fix64.Zero,
            Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero, Fix64.Zero));
        RemoveFigureAt(index);
        return true;
    }

    /// <summary>Destroys structures stored on the specified tile without removing its people or material stores.</summary>
    internal void ModernDestroyStructuresAtTile(int tile)
    {
        if (!ModernChain || unchecked((uint)tile) >= unchecked((uint)_world.TileCount)) return;
        foreach (SettlementState settlement in _settlements)
        {
            if (settlement.SiteTile != tile) continue;
            Array.Clear(settlement.Structures);
            if (settlement.Civic is { } civic) civic.BuildKind = CivicBuild.None;
            if (settlement.Metal is not { } metal) continue;
            if (metal.IronWorks is { } works) Array.Clear(works);
            metal.IronBuildKind = -1;
            metal.IronBuildProgress = Fix64.Zero;
            metal.IronTerraces?.Clear();
            metal.IronFacing?.Clear();
            if (!Done(settlement.Civilization, "DEF-14") && settlement.ModernGoods is { } goods)
                goods[ModernSlot(ModernGood.Warhead)] = Fix64.Zero;
        }
    }

    /// <summary>
    /// Pays warhead upkeep from the works city's alloy store and the delivered grid share. Any fraction that cannot be maintained is lost;
    /// new production begins after upkeep, so newly assembled warheads first pay next season.
    /// </summary>
    private void AdvanceModernNuclearWorks(SettlementState s)
    {
        if (!ModernChain || !Done(s.Civilization, "WAR-16")) return;

        Fix64 warheads = ModernStock(s, ModernGood.Warhead);
        if (warheads > Fix64.Zero)
        {
            Fix64 upkeep = ModernWarheadUpkeepFactor?.Invoke(s.Civilization) ?? Fix64.One;
            Fix64 alloyPerWarhead = ModernWarheadAlloyUpkeep * upkeep;
            Fix64 maintainable = Fix64.Min(warheads * s.ModernGridCoverage, ModernStock(s, ModernGood.Alloy) / alloyPerWarhead);
            Fix64 alloyUsed = maintainable * alloyPerWarhead;
            if (alloyUsed > Fix64.Zero) AddStock(s, ModernSlot(ModernGood.Alloy), -alloyUsed);
            if (maintainable < warheads) AddStock(s, ModernSlot(ModernGood.Warhead), maintainable - warheads);
        }

        if (!ModernEnrichmentWorksStaffed(s) || s.ModernGridCoverage <= Fix64.Zero) return;
        AddStock(s, ModernSlot(ModernGood.Warhead), ModernWarheadProductionPerSeason * s.ModernGridCoverage);
    }
}
