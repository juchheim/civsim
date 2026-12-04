using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>
/// Food in the Industry chapter (WP-E7-8 slice 2, docs/MVP/41 §5.6). AGR-13's seed drill and reaper lift field yield to the doc 09 §5 cap target (1.4^0.9 = 1.354) and cut the hands the
/// fields need to 0.6 (typed <c>farm_labor</c>; the freed adults go to other work, they are not erased). FOR-11's cultivars add the typed <c>crop_yield</c> x1.3 (target 1.4^0.8 = 1.309).
/// AGR-18's superphosphate adds x1.2 on the fields it is spread on, and INQ-14 improves crop yields x1.2; both are inside one budget so their combination never passes
/// <see cref="FieldYieldCap"/>. FOD-11's canned food is food (a ration a unit, like dried food) and, while a town holds a tenth of a ration a head, halves its famine deaths (typed
/// <c>famine_loss</c>). NUM-12 doubles the stock the planner keeps of canned food. Industry only; nothing here changes an older chapter.
/// </summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>AGR-13's yield step (1.4 to the 0.9, doc 09 §5) and the budget the three yield steps share (1.354 x 1.3 = 1.76, a little over: 1.8).</summary>
    private static readonly Fix64 FarmMachineYield = Fix64.FromRatio(1354, 1000), FieldYieldCap = Fix64.FromRatio(18, 10);
    /// <summary>AGR-18's gain where superphosphate is spread (the typed field_output x1.2).</summary>
    private static readonly Fix64 FertilizerYield = Fix64.FromRatio(12, 10);
    /// <summary>AGR-15's high-yield varieties double fields where AGR-18 fertilizer is actually spread.</summary>
    private static readonly Fix64 GreenRevolutionYield = Fix64.FromInt(2);
    /// <summary>A town holds canned food enough to halve its famine when it has this share of a ration a head.</summary>
    private static readonly Fix64 CannedReservePerHead = Fix64.FromRatio(1, 10);

    private int FieldCount(SettlementState s) => s.FieldTiles.Count;

    /// <summary>Superphosphate a year's spreading takes: one for each two fields.</summary>
    private Fix64 FertilizerNeed(SettlementState s) => Fix64.FromInt((FieldCount(s) + 1) / 2);

    /// <summary>Whether the town has enough superphosphate in store to spread this year (AGR-18 learned, fields to spread it on).</summary>
    private bool Fertilized(SettlementState s)
        => IndustryChain && Done(s.Civilization, "AGR-18") && FieldCount(s) > 0 && Stock(s, IndustrySlot(IndustryGood.Fert)) >= FertilizerNeed(s);

    /// <summary>The Industry chapter's field-yield factor (exactly 1 outside it): AGR-13 and FOR-11 and, where it is spread, AGR-18, under one budget.</summary>
    private Fix64 IndustryFieldYield(SettlementState s)
    {
        if (!IndustryChain) return Fix64.One;
        int civ = s.Civilization;
        Fix64 yield = Fix64.One;
        if (Done(civ, "AGR-13")) yield *= FarmMachineYield;
        if (Done(civ, "FOR-11")) yield *= Fix64.Max(Fix64.One, Modifier(civ, "crop_yield"));
        if (Fertilized(s)) yield *= FertilizerYield;
        if (ModernChain && Done(civ, "INQ-14")) yield *= Fix64.FromRatio(12, 10);
        yield = Fix64.Min(yield, Fix64.Max(FieldYieldCap, FertilizerYield));
        if (Done(civ, "AGR-15") && Fertilized(s)) yield *= GreenRevolutionYield;
        return yield;
    }

    /// <summary>The share of the fields' labor a town still needs: AGR-13 takes it to 0.6; fueled AGR-14 tractors take it to 0.2.</summary>
    private Fix64 FarmLaborFactor(SettlementState s)
        => ModernTractorsRunning(s) ? Fix64.FromRatio(2, 10)
            : IndustryChain && Done(s.Civilization, "AGR-13") ? Modifier(s.Civilization, "farm_labor") : Fix64.One;

    /// <summary>FOD-12 reduces food spoilage in proportion to actual grid coverage; without power there is no refrigeration.</summary>
    private Fix64 RefrigerationSpoilageFactor(SettlementState s)
    {
        if (!ModernChain || !Done(s.Civilization, "FOD-12")) return Fix64.One;
        return Fix64.One - Fix64.FromRatio(9, 10) * s.ModernGridCoverage;
    }

    /// <summary>Season step at the harvest (once a year): the superphosphate a town spread this year leaves its store.</summary>
    private void SpendFertilizer(SettlementState s)
    {
        if (!Fertilized(s)) return;
        AddStock(s, IndustrySlot(IndustryGood.Fert), -FertilizerNeed(s));
    }

    private Fix64 CannedStock(SettlementState s) => IndustryChain ? Stock(s, IndustrySlot(IndustryGood.Canned)) : Fix64.Zero;

    /// <summary>x0.5 on the starvation deaths of a town with a canned reserve and FOD-11 (typed famine_loss); 1 elsewhere.</summary>
    private Fix64 CannedFamineFactor(int settlementId)
    {
        if (!IndustryChain || (uint)settlementId >= (uint)_settlements.Count) return Fix64.One;
        SettlementState s = _settlements[settlementId];
        if (!Done(s.Civilization, "FOD-11")) return Fix64.One;
        return CannedStock(s) >= CannedReservePerHead * Population(s.Id) ? Fix64.Min(Fix64.One, Modifier(s.Civilization, "famine_loss")) : Fix64.One;
    }

    /// <summary>The planner's wants for food (terminal wants): superphosphate for the fields, and a reserve of canned food a tenth of a ration a head (NUM-12 doubles it).</summary>
    private void FarmWants(SettlementState s, Action<int, int> want)
    {
        if (!IndustryChain) return;
        int civ = s.Civilization;
        if (Done(civ, "AGR-18") && FieldCount(s) > 0) want(IndustrySlot(IndustryGood.Fert), FertilizerNeed(s).FloorToInt());
        if (Done(civ, "FOD-11") && s.Civic is { Tier: >= 1 })
            want(IndustrySlot(IndustryGood.Canned), Math.Max(8, Population(s.Id) / 10) * (Done(civ, "NUM-12") ? 2 : 1));
    }

    /// <summary>Cans of food a town must hold to supply an army or a party that carries canned food (provisional).</summary>
    private const int ArmyCannedStore = 10;

    /// <summary>The town can supply a force with canned food (FOD-11 learned, ten cans in store): its supply range doubles (typed army_supply_range x2).</summary>
    internal bool ArmyRations(int settlementIndex)
        => IndustryChain && (uint)settlementIndex < (uint)_settlements.Count && _settlements[settlementIndex] is { } s && Done(s.Civilization, "FOD-11") && CannedStock(s) >= Fix64.FromInt(ArmyCannedStore);

    /// <summary>The civilization has such a town anywhere (its explorers and parties carry the cans).</summary>
    internal bool RealmRations(int civ)
    {
        if (!IndustryChain) return false;
        for (int i = 0; i < _settlements.Count; i++) if (_settlements[i].Civilization == civ && ArmyRations(i)) return true;
        return false;
    }

    /// <summary>The multiplier canned food puts on the supply range of an army (the typed stat; exactly 1 outside Industry).</summary>
    internal Fix64 ArmySupplyMultiplier(int civ) => IndustryChain ? Fix64.Max(Fix64.One, Modifier(civ, "army_supply_range")) : Fix64.One;

    // ---- fixtures ---------------------------------------------------------------------------------------

    internal Fix64 FixtureIndustryFieldYield(int settlementIndex) => IndustryFieldYield(_settlements[settlementIndex]);
    internal Fix64 FixtureFarmLaborFactor(int settlementIndex) => FarmLaborFactor(_settlements[settlementIndex]);
    internal bool FixtureFertilized(int settlementIndex) => Fertilized(_settlements[settlementIndex]);
    internal Fix64 FixtureCannedFamineFactor(int settlementIndex) => CannedFamineFactor(settlementIndex);
    internal (int Fert, int Canned) FixtureFarmWants(int settlementIndex)
    {
        int fert = 0, canned = 0;
        FarmWants(_settlements[settlementIndex], (slot, target) => { if (slot == IndustrySlot(IndustryGood.Fert)) fert = target; else if (slot == IndustrySlot(IndustryGood.Canned)) canned = target; });
        return (fert, canned);
    }
    internal Fix64 FixtureFoodStores(int settlementIndex) => FoodStores(_settlements[settlementIndex]);
    internal void FixtureSpendFertilizer(int settlementIndex) => SpendFertilizer(_settlements[settlementIndex]);
}
