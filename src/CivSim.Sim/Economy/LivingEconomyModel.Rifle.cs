using System;
using CivSim.Sim.Numerics;

namespace CivSim.Sim.Economy;

/// <summary>
/// The rifle rung (WAR-14, WP-E7-10 slice 1, docs/MVP/41 §5.7, e7_combat_oracle Part 1). After WAR-14 a levy fighter carries a rifle in place of a musket: one for each levy fighter (the
/// bows' count, at most 40 a town), made at a forge from steel, wood and machine parts (0.4, 0.5 and 0.2 a rifle), at most three a season, in a season of enough food and from no more than
/// half the cut wood above the reserve; a rifle counts against the levy weapons a town holds and wears out in 60 seasons. Industry only. The weapon's strength and the war's Cohesion price
/// are the politics side's (<c>Combat.RifleStrength</c>, the typed <c>war_cohesion_cost</c>).
/// </summary>
public sealed partial class LivingEconomyModel
{
    internal const int RiflesPerSeason = 3;

    /// <summary>Rifles exist for a civilization that has WAR-14, in an Industry match.</summary>
    internal bool RiflesKnown(int civ) => IndustryChain && Done(civ, "WAR-14");

    private void IndustryRifleWants(SettlementState s, MetalPlan plan)
    {
        if (!RiflesKnown(s.Civilization) || s.FoodSecurity < LevyBowFoodFloor) return;
        int slot = IndustrySlot(IndustryGood.Rifle);
        int held = Stock(s, slot).FloorToInt();
        int deficit = Math.Min(RiflesPerSeason, LevyBowTarget(s) - held);
        if (deficit <= 0) return;
        CompiledRecipe? recipe = ProducerOf(slot);
        if (recipe is null || !RecipeAvailable(s, recipe)) return;
        Fix64 wood = InputOf(recipe, (int)Good.Wood), steel = InputOf(recipe, SlotOf("G-STEEL")), parts = InputOf(recipe, DiscoverySlot(DiscoveryGood.Parts));
        Fix64 spareWood = Fix64.Max(Fix64.Zero, s.Stores[(int)Good.Wood] - WoodReserve) * LevyBowWoodShare;
        Fix64 make = Fix64.FromInt(deficit);
        if (wood > Fix64.Zero) make = Fix64.Min(make, spareWood / wood);
        if (steel > Fix64.Zero) make = Fix64.Min(make, Stock(s, SlotOf("G-STEEL")) / steel);
        if (parts > Fix64.Zero) make = Fix64.Min(make, Stock(s, DiscoverySlot(DiscoveryGood.Parts)) / parts);
        make = Fix64.Max(Fix64.Zero, make);
        if (make > Fix64.Zero) plan.Terminal[slot] += Stock(s, slot) + make;
    }

    /// <summary>A rifle in store wears out by the registry's service life (60 seasons). Industry only.</summary>
    private void WearRifles(SettlementState s)
    {
        if (!IndustryChain) return;
        int slot = IndustrySlot(IndustryGood.Rifle);
        Fix64 stock = Stock(s, slot);
        if (stock <= Fix64.Zero) return;
        int t = _content.TradeGoodIndex("G-RIFLE");
        int seasons = t >= 0 ? _content.TradeGoods[t].ServiceSeasons : 0;
        if (seasons > 0) AddStock(s, slot, AgeCraftedDurableGood(s, "G-RIFLE", stock, seasons) - stock);
    }

    /// <summary>Rifles a settlement holds now (an Industry match with WAR-14; zero otherwise).</summary>
    public int RiflesAt(int settlementIndex)
        => (uint)settlementIndex < (uint)_settlements.Count && RiflesKnown(_settlements[settlementIndex].Civilization)
            ? Stock(_settlements[settlementIndex], IndustrySlot(IndustryGood.Rifle)).FloorToInt() : 0;

    /// <summary>A civilization-wide stat as the politics side reads it (the war's Cohesion price, WAR-14's typed x1.5).</summary>
    internal Fix64 CivModifier(int civ, string stat) => (uint)civ < (uint)_completedProjects.Length ? Modifier(civ, stat) : Fix64.One;

    internal Fix64 FixtureRifleWant(int settlementIndex)
    {
        SettlementState s = _settlements[settlementIndex];
        EnsureMetal(s);
        var plan = new MetalPlan(_compiledRecipes.Length, PlanSlots);
        IndustryRifleWants(s, plan);
        return plan.Terminal[IndustrySlot(IndustryGood.Rifle)];
    }
}
