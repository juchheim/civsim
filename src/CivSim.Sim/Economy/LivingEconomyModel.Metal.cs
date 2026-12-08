using System;
using System.Collections.Generic;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

internal readonly record struct B12T18Snapshot(int SettlementId, int Civilization, int Season, int Offset,
    int Adults, int Rung6Adults, string Detail, string Census);

internal readonly record struct B12T18PlanSnapshot(int SettlementId, int Civilization, int Season, int Tier,
    string BuildKind, int Adults, int Rung6Adults, int Forges, int Smelters, Fix64 TotalWork, Fix64 PushCap,
    Fix64 FoodSecurity, Fix64 LateWinterForecast,
    Fix64 PrimaryChain, Fix64 PrimaryScale, Fix64 SecondaryChain, Fix64 SecondaryScale,
    Fix64 BuildAssigned, Fix64 BuildNeed, Fix64 BuildRequested, Fix64 BuildCap,
    Fix64 MineAssigned, Fix64 MineNeed,
    Fix64 CharcoalAssigned, Fix64 CharcoalNeed, Fix64 SmeltAssigned, Fix64 SmeltNeed,
    Fix64 CopperOreStock, Fix64 CopperOreWant, Fix64 ArsenicalOreStock, Fix64 ArsenicalOreWant,
    Fix64 TinOreStock, Fix64 TinOreWant, Fix64 CharcoalStock, Fix64 CharcoalWant,
    Fix64 FireAssigned, Fix64 CareAssigned, Fix64 StaffAssigned, Fix64 ScoutAssigned,
    Fix64 UpkeepAssigned, Fix64 OrchardAssigned, Fix64 FoodRequested, Fix64 FoodAssigned, Fix64 CivicAssigned,
    Fix64 ConstructionAssigned, Fix64 HerdAssigned, Fix64 MaterialAssigned,
    Fix64 AdultUnusedWork, Fix64 ChildUnusedWork, Fix64 CivicBuildTransfer, string CivicTransferBlock);

/// <summary>
/// The Bronze Age economy's season (docs/MVP/22 §5, 23 §4–§7): the planner decides how many kits, arms and crafted goods
/// it wants, expands that backwards through the recipes into ore, charcoal and labor, reserves at most
/// <c>MetalPushLaborCap</c> of the settlement's work for it, and the craft step runs the recipes in ascending order, each
/// limited by its scarcest input. Kits are per figure; their tier's typed <c>mods</c> apply to the figure that carries one.
/// </summary>
public sealed partial class LivingEconomyModel
{
    private const int NoSlot = int.MinValue;
    /// <summary>Recipes from this order on are crafts: they run on craft labor, not on the metal chain's reserved labor.</summary>
    private const int CraftOrder = 45;
    /// <summary>Fief's guaranteed arsenical-copper catchment in generated worlds.</summary>
    private const int FiefArsenicalReach = 25;
    private static int MetalSlot(MetalGood good) => (int)Good.Count + (int)good;
    private static int SlotCount => (int)Good.Count + (int)MetalGood.Count;
    // Derived run order for the Fief craft pass; planning and recipe slot indices keep registry order unchanged.
    private int[] _metalRecipeExecutionOrder = Array.Empty<int>();

    private sealed class CompiledRecipe
    {
        public required EconomyRecipe Def;
        public required int[][] InputSlots;
        public required Fix64[] InputQuantity;
        public int OutputSlot;
        public Fix64 OutputQuantity;
        public byte Task;
        public bool IsCharcoal;
        public bool Enabled;
    }

    private sealed class MetalPlan
    {
        public MetalPlan(int recipes, int slots)
        {
            Batches = new Fix64[recipes];
            Want = new Fix64[slots];
            Terminal = new Fix64[slots];
            SisterTerminal = new Fix64[slots];
        }

        /// <summary>The part of <see cref="Terminal"/> made or dug for sister settlements.</summary>
        public readonly Fix64[] SisterTerminal;

        public int Tier;
        public readonly Fix64[] Batches;
        public readonly Fix64[] Want;
        public readonly Fix64[] Terminal;
        public Fix64 Budget;
        public Fix64 MilitaryAssemblyNeed, MilitaryAssemblyReserved;
        public Fix64 CraftWorkBeforeTools, CraftWorkAfterTools;
        // Labor buckets, in the order figures are assigned to them.
        public Fix64 BuildNeed, BuildRequested, BuildCap, MineNeed, CharcoalNeed, SmeltNeed;
        public Fix64 BuildAssigned, MineAssigned, CharcoalAssigned, SmeltAssigned;
        /// <summary>The Iron chapter's construction bucket (docs/MVP/26 §3.2): labor wanted and given this season.</summary>
        public Fix64 IronBuildNeed, IronBuildAssigned;
        /// <summary>Civic build work moved onto the first Forge/Kiln this season so it completes (already inside BuildAssigned).</summary>
        public Fix64 CivicBuildTransfer;
        /// <summary>Why the completion-only transfer did not fire for a first Forge/Kiln (diagnostic; empty when it fired or did not apply).</summary>
        public string CivicTransferBlock = "";
        /// <summary>Ore slots the season's wants cannot be met from (see <see cref="BlockChainForUnobtainableOre"/>); null when the rule is off or nothing is blocked.</summary>
        public bool[]? BlockedOres;
        public Fix64 MineProductive;
        public Fix64 CampWork;
        public Fix64 TotalWork;
        public Fix64 PushCap;
        public bool IronKitCapMarginApplied;
        public Fix64 PrimaryChain;
        public Fix64 SecondaryChain;
        public Fix64 PrimaryScale = Fix64.One;
        public Fix64 SecondaryScale;
        public int Rung6Adults;
        public Fix64 MeanChopRate = Fix64.FromInt(8);
        public bool AnyMetalKit;
        public int Adults;
    }

    private Fix64[] _metalBarter = Array.Empty<Fix64>();
    /// <summary>Harness tracing of the craft step; null (and free) in matches.</summary>
    internal System.Text.StringBuilder? MetalDebug;
    internal int MetalDebugSettlementId = -1;
    internal int MetalDebugSeasonFrom = int.MinValue;
    internal int MetalDebugSeasonThrough = int.MaxValue;
    private SortedSet<int>? _b12MiningTraceCaptured;
    private SortedList<int, int>? _b12T18FirstCastSeason;
    internal bool B12MiningWantTraceEnabled { get; set; }
    internal List<string> B12MiningWantTrace { get; } = new();
    /// <summary>Candidate B12 rule; on by default, switchable so a screen can compare against the unchanged allocation.</summary>
    internal bool CivicToMetalCompletionEnabled { get; set; } = true;
    /// <summary>B12 (07d, 2026-10-31): adults take their share of the reserved metal labor before food. On by default; the harness can switch it off.</summary>
    internal bool AdultsTakeMetalReserveFirst { get; set; } = true;
    /// <summary>Candidate B12 rule: plan no charcoal or smelting for an ore the settlement cannot dig, buy or be sent. Off by default.</summary>
    internal bool BlockChainForUnobtainableOre { get; set; }
    /// <summary>B12 (07d, 2026-10-31): a settlement with an unmet ore want opens its own camp even when a sister's camp is assumed to supply it. On by default.</summary>
    internal bool OpenOwnCampDespiteSister { get; set; } = true;
    /// <summary>B12 (07d, 2026-10-31): a different settlement of the civilization may open its own camp on a tile that already carries a sister's camp. On by default.</summary>
    internal bool AllowSecondCampOnTile { get; set; } = true;
    /// <summary>Screen only: standing wood a mine head consumes (docs/MVP/23 §6.3: 6 L).</summary>
    internal Fix64 MineHeadWood { get; set; } = Fix64.FromInt(6);
    /// <summary>Screen only: multiplies the metal chain's labor cap (MetalChainLaborCap, not the build cap). 1 in production.</summary>
    internal Fix64 ChainCapMultiplier { get; set; } = Fix64.One;
    /// <summary>Screen only: multiplies the metal build cap (forge, furnaces, mine heads). 1 in production.</summary>
    internal Fix64 BuildCapMultiplier { get; set; } = Fix64.One;
    /// <summary>Whether the completion-only transfer may take Market-town housing labor for a funded first facility's final sliver.</summary>
    internal bool CivicToMetalReleasesHousing { get; set; }
    /// <summary>Whether it may also take canal labor (screen only).</summary>
    internal bool CivicToMetalReleasesCanals { get; set; }
    /// <summary>Total labor the completion-only rule has moved; diagnostic only, never part of state.</summary>
    internal Fix64 CivicToMetalTransferred { get; private set; }
    internal bool B12T18TraceEnabled { get; set; }
    internal bool B12CensusTraceEnabled { get; set; }
    internal List<B12T18Snapshot>? B12T18Snapshots { get; private set; }
    internal List<B12T18PlanSnapshot>? B12T18PlanSnapshots { get; private set; }
    internal bool B12CampOpenTraceEnabled { get; set; }
    internal List<string> B12CampOpenTrace { get; } = new();
    internal bool B12CopperShareTraceEnabled { get; set; }
    internal List<string> B12CopperShareTrace { get; } = new();
    internal Fix64 B12CopperShareShortfallTotal { get; private set; }
    private readonly EconomyToolTier?[] _tierDefs = new EconomyToolTier?[13];

    private void CompileRecipes()
    {
        _metalBarter = new Fix64[(int)MetalGood.Count];
        for (int g = 0; g < (int)MetalGood.Count; g++) _metalBarter[g] = _content.BarterValue(MetalGoodId((MetalGood)g));
        foreach (EconomyToolTier tier in _content.ToolTiers)
            if (tier.Tier is >= 8 and <= 12) _tierDefs[tier.Tier] = tier;

        var compiled = new List<CompiledRecipe>();
        var iron = new List<CompiledRecipe>();
        var fief = new List<CompiledRecipe>();
        var ironChain = new List<CompiledRecipe>();
        var merged = new List<CompiledRecipe>();
        foreach (EconomyRecipe r in _content.Recipes)
        {
            bool enabled = r.Outputs.Length > 0;
            var slots = new int[r.Inputs.Length][];
            var quantities = new Fix64[r.Inputs.Length];
            for (int i = 0; i < r.Inputs.Length; i++)
            {
                var alternatives = new List<int>();
                foreach (string id in r.Inputs[i].Goods)
                {
                    int slot = SlotOf(id);
                    if (slot != NoSlot) alternatives.Add(slot);
                }
                if (alternatives.Count == 0) enabled = false;
                slots[i] = alternatives.ToArray();
                quantities[i] = r.Inputs[i].Quantity;
            }
            int output = r.Outputs.Length > 0 ? SlotOf(r.Outputs[0].Good) : NoSlot;
            bool touchesFief = output >= FiefSlotBase;
            bool touchesIron = output >= IronSlotBase && output < FiefSlotBase;
            foreach (int[] alternatives in slots)
                foreach (int slot in alternatives)
                {
                    touchesFief |= slot >= FiefSlotBase;
                    touchesIron |= slot >= IronSlotBase && slot < FiefSlotBase;
                }
            // Recipes that touch coal or coke (docs/MVP/38 §5.1) exist only in a Discovery match.
            bool touchesDiscovery = output >= DiscoverySlotBase;
            foreach (int[] alternatives in slots)
                foreach (int slot in alternatives)
                    touchesDiscovery |= slot >= DiscoverySlotBase;
            if (touchesDiscovery && !_discoveryChain) enabled = false;
            // Recipes that touch rails, dynamite or cement (docs/MVP/41 §5.1) exist only in an Industry match.
            bool touchesIndustry = output >= IndustrySlotBase;
            foreach (int[] alternatives in slots)
                foreach (int slot in alternatives)
                    touchesIndustry |= slot >= IndustrySlotBase;
            if (touchesIndustry && !_industryChain) enabled = false;
            if (output == NoSlot || output < (int)Good.Count) enabled = false; // the craft step stocks E3 goods only
            var entry = new CompiledRecipe
            {
                Def = r, InputSlots = slots, InputQuantity = quantities, OutputSlot = output,
                OutputQuantity = r.Outputs.Length > 0 ? r.Outputs[0].Quantity : Fix64.Zero,
                Task = TaskOfPractice(r.Practice), IsCharcoal = output == MetalSlot(MetalGood.Charcoal),
                Enabled = enabled,
            };
            if (touchesFief) fief.Add(entry);
            else if (touchesIron) iron.Add(entry);
            else compiled.Add(entry);
            if (!touchesFief) ironChain.Add(entry);
            merged.Add(entry);
        }
        _compiledRecipes = compiled.ToArray();
        _ironRecipes = iron.ToArray();
        _ironChainRecipes = ironChain.ToArray();
        _allRecipes = merged.ToArray();
    }

    private void ConfigureMetalRecipeExecutionOrder()
    {
        var executionOrder = new int[_compiledRecipes.Length];
        for (int i = 0; i < executionOrder.Length; i++) executionOrder[i] = i;
        if (_fiefChain)
        {
            Array.Sort(executionOrder, (left, right) =>
            {
                CompiledRecipe a = _compiledRecipes[left], b = _compiledRecipes[right];
                int aKitTier = FiefWeaponKitTier(a.Def.Id), bKitTier = FiefWeaponKitTier(b.Def.Id);
                int aGroup = a.Def.Order < CraftOrder ? 0 : a.Def.Id == "crucible_steel" ? 1 : aKitTier > 0 ? 2 : 3;
                int bGroup = b.Def.Order < CraftOrder ? 0 : b.Def.Id == "crucible_steel" ? 1 : bKitTier > 0 ? 2 : 3;
                int byGroup = aGroup.CompareTo(bGroup);
                if (byGroup != 0) return byGroup;
                if (aGroup == 2)
                {
                    int byTier = bKitTier.CompareTo(aKitTier);
                    if (byTier != 0) return byTier;
                }
                int byOrder = a.Def.Order.CompareTo(b.Def.Order);
                return byOrder != 0 ? byOrder : StringComparer.Ordinal.Compare(a.Def.Id, b.Def.Id);
            });
        }
        _metalRecipeExecutionOrder = executionOrder;
    }

    private static int FiefWeaponKitTier(string recipeId) => recipeId switch
    {
        "make_crucible_arms" => 6,
        "make_steel_arms" => 5,
        "make_iron_arms" => 4,
        "cast_arms2t" => 3,
        "cast_arms2a" => 2,
        "cast_arms1" => 1,
        _ => -1,
    };

    private int SlotOf(string goodId)
    {
        int e2 = GoodIndex(goodId);
        if (e2 >= 0) return e2;
        for (int g = 0; g < (int)MetalGood.Count; g++)
            if (MetalGoodId((MetalGood)g) == goodId) return MetalSlot((MetalGood)g);
        for (int g = 0; g < (int)IronGood.Count; g++)
            if (IronGoodId((IronGood)g) == goodId) return IronSlot((IronGood)g);
        for (int g = 0; g < (int)FiefGood.Count; g++)
            if (FiefGoodId((FiefGood)g) == goodId) return FiefSlot((FiefGood)g);
        for (int g = 0; g < (int)BowGood.Count; g++)
            if (BowGoodId((BowGood)g) == goodId) return BowSlot((BowGood)g);
        for (int g = 0; g < (int)DiscoveryGood.Count; g++)
            if (DiscoveryGoodId((DiscoveryGood)g) == goodId) return DiscoverySlot((DiscoveryGood)g);
        for (int g = 0; g < (int)IndustryGood.Count; g++)
            if (IndustryGoodId((IndustryGood)g) == goodId) return IndustrySlot((IndustryGood)g);
        if (ModernChain)
            for (int g = 0; g < (int)ModernGood.Count; g++)
                if (ModernGoodId((ModernGood)g) == goodId) return ModernSlot((ModernGood)g);
        return NoSlot;
    }

    private static Fix64 Stock(SettlementState s, int slot)
    {
        if (slot < (int)Good.Count) return s.Stores[slot];
        if (slot >= ModernSlotBase) return s.ModernGoods is { Length: > 0 } modern ? modern[slot - ModernSlotBase] : Fix64.Zero;
        if (slot >= IndustrySlotBase) return s.IndustryGoods is { Length: > 0 } industry ? industry[slot - IndustrySlotBase] : Fix64.Zero;
        if (slot >= DiscoverySlotBase) return s.DiscoveryGoods is { Length: > 0 } discovery ? discovery[slot - DiscoverySlotBase] : Fix64.Zero;
        if (slot >= BowSlotBase) return s.FiefGoods is { Length: > 0 } bows ? bows[slot - BowSlotBase] : Fix64.Zero;
        if (slot >= FiefSlotBase) return s.Metal is { FiefGoods.Length: > 0 } metal ? metal.FiefGoods[slot - FiefSlotBase] : Fix64.Zero;
        if (slot >= IronSlotBase) return s.Metal?.IronGoods is { } iron ? iron[slot - IronSlotBase] : Fix64.Zero;
        int metalSlot = slot - (int)Good.Count;
        if (metalSlot == (int)MetalGood.Ochre && s.Metal is null) return s.SurfaceOchre;
        return s.Metal is { } m ? m.Goods[metalSlot] : Fix64.Zero;
    }

    private void AddStock(SettlementState s, int slot, Fix64 amount)
    {
        if (slot < (int)Good.Count)
        {
            if (slot == (int)Good.Wood && amount < Fix64.Zero) RecordLocalWoodUse(s, -amount, "metal");
            s.Stores[slot] = Fix64.Max(Fix64.Zero, s.Stores[slot] + amount);
        }
        else if (slot >= ModernSlotBase)
        {
            Fix64[] modern = s.ModernGoods ??= new Fix64[(int)ModernGood.Count];
            modern[slot - ModernSlotBase] = Fix64.Max(Fix64.Zero, modern[slot - ModernSlotBase] + amount);
        }
        else if (slot >= IndustrySlotBase)
        {
            Fix64[] industry = s.IndustryGoods ??= new Fix64[(int)IndustryGood.Count];
            industry[slot - IndustrySlotBase] = Fix64.Max(Fix64.Zero, industry[slot - IndustrySlotBase] + amount);
        }
        else if (slot >= DiscoverySlotBase)
        {
            Fix64[] discovery = s.DiscoveryGoods ??= new Fix64[(int)DiscoveryGood.Count];
            discovery[slot - DiscoverySlotBase] = Fix64.Max(Fix64.Zero, discovery[slot - DiscoverySlotBase] + amount);
        }
        else if (slot >= BowSlotBase)
        {
            Fix64[] bows = s.FiefGoods ??= new Fix64[(int)BowGood.Count];
            bows[slot - BowSlotBase] = Fix64.Max(Fix64.Zero, bows[slot - BowSlotBase] + amount);
        }
        else if (slot >= FiefSlotBase)
        {
            MetalState state = EnsureMetal(s);
            if (state.FiefGoods.Length == 0) state.FiefGoods = new Fix64[(int)FiefGood.Count];
            Fix64[] fief = state.FiefGoods;
            fief[slot - FiefSlotBase] = Fix64.Max(Fix64.Zero, fief[slot - FiefSlotBase] + amount);
        }
        else if (slot >= IronSlotBase)
        {
            Fix64[] iron = EnsureMetal(s).IronGoods ??= new Fix64[(int)IronGood.Count];
            iron[slot - IronSlotBase] = Fix64.Max(Fix64.Zero, iron[slot - IronSlotBase] + amount);
        }
        else
        {
            int metalSlot = slot - (int)Good.Count;
            if (metalSlot == (int)MetalGood.Ochre && s.Metal is null)
            {
                s.SurfaceOchre = Fix64.Max(Fix64.Zero, s.SurfaceOchre + amount);
                return;
            }
            MetalState m = EnsureMetal(s);
            m.Goods[metalSlot] = Fix64.Max(Fix64.Zero, m.Goods[metalSlot] + amount);
        }
    }

    private MetalState EnsureMetal(SettlementState s)
    {
        if (s.Metal is { } existing) return existing;
        var m = new MetalState
        {
            // The Iron fuel guard covers the same forest catchment charcoal can haul from; preserve the E0–E3 local-range baseline.
            ForestAtStart = IronChain ? IronForestWoodInReach(s) : StandingWoodInRange(s.SiteTile),
        };
        m.Goods[(int)MetalGood.Ochre] = s.SurfaceOchre;
        s.SurfaceOchre = Fix64.Zero;
        s.Metal = m;
        InvalidateIronOreSupplierAssignments();
        return m;
    }

    private bool Done(int civ, string projectId) => HasProject(civ, projectId);

    private bool AnyDone(int civ, int[] projects)
    {
        foreach (int p in projects) if ((uint)p < (uint)_completedProjects[civ].Length && _completedProjects[civ][p]) return true;
        return false;
    }

    private bool TierKnown(int civ, int tier) => _tierDefs[tier] is { } def && AnyDone(civ, def.UnlockedBy);

    private static int Rank(int tier) => tier switch { 8 => 1, 9 => 2, 10 => 3, 11 => 4, 12 => 5, _ => 0 };

    private static MetalGood KitGood(int tier) => tier switch { 8 => MetalGood.Kit8, 9 => MetalGood.Kit9, _ => MetalGood.Kit10 };

    // ---- kits -----------------------------------------------------------------------------------

    private Fix64 ServiceOf(int tier) => _tierDefs[tier]?.ServiceWs ?? Fix64.FromInt(12);

    /// <summary>Kit quality falls linearly from 1.2 new to 0.7 at replacement and on to 0.5, where it breaks (docs/MVP/23 §4.1).</summary>
    private Fix64 KitQuality(FigureState f)
    {
        if (f.Kit == 0) return Fix64.One;
        Fix64 service = ServiceOf(f.Kit);
        Fix64 slope = (KitNewQuality - _bronzeConstants.ReplaceQuality) / service;
        return Fix64.Clamp(_bronzeConstants.ReplaceQuality + slope * f.KitLeft, _bronzeConstants.BreakQuality, KitNewQuality);
    }

    /// <summary>The work left on a kit when it breaks: below replacement by the dormancy tail (×1.4 the service life).</summary>
    private Fix64 KitBreakLeft(int tier)
    {
        Fix64 service = ServiceOf(tier);
        Fix64 slope = (KitNewQuality - _bronzeConstants.ReplaceQuality) / service;
        return (_bronzeConstants.BreakQuality - _bronzeConstants.ReplaceQuality) / slope;
    }

    private void ApplyKitWear(FigureState figure, Fix64 work)
    {
        if (figure.Kit == 0) return;
        int tier = figure.Kit;
        RecordIT6IronKitWork(figure.Civilization, tier, work);
        figure.KitLeft -= work;
        if (figure.KitLeft <= KitBreakLeft(tier))
        {
            RecordIT6IronKitBreak(figure.Civilization, figure.SettlementId, tier);
            figure.Kit = 0;
            figure.KitLeft = Fix64.Zero;
        }
    }

    /// <summary>The figure's kit multiplier for a stat, applied once whatever the civilization knows (docs/MVP/23 §1.3).</summary>
    private Fix64 KitMod(FigureState f, string stat)
        => f.Kit != 0 && _tierDefs[f.Kit] is { } def ? def.Mod(stat) : Fix64.One;

    /// <summary>The Chop rung a figure's kit gives it (5 copper, 6 bronze of either alloy), or -1 when it has no usable metal kit.</summary>
    private int KitChopRung(FigureState f)
    {
        if (f.Kit == 0) return -1;
        int rung = f.Kit == 8 ? 5 : f.Kit >= 11 ? 7 : 6; // iron kits chop at MET-09's rung 7 (docs/MVP/26 §2.2)
        return ChopRungMult(f.Civilization, rung) > Fix64.Zero ? rung : -1;
    }

    private Fix64 ChopRungMult(int civ, int rung) => MethodMult(civ, "chop", rung);

    // Method multipliers by (action, rung) per civilization: asked for every figure every season, changed only by completions.
    private Fix64[]?[]? _methodMultCache;
    private static readonly Fix64 Uncomputed = Fix64.FromInt(-1);
    /// <summary>A new miner's skill multiplier (0.8, docs/MVP/05 skills): the plan budgets mining for the unskilled.</summary>
    private static readonly Fix64 UnskilledMiner = Fix64.FromRatio(4, 5);
    /// <summary>Quantities below this (a millionth) are rounding dust and end a loop.</summary>
    private static readonly Fix64 Epsilon = Fix64.FromRaw(4295);
    private static readonly Fix64 ArsenicInjury = Fix64.FromRatio(13, 10);
    private static readonly Fix64 CattleMilk = Fix64.FromRatio(5, 2);
    private static readonly Fix64 SmallStockMilk = Fix64.FromRatio(4, 5);

    /// <summary>The researched method multiplier of a rung of chop or mine, 0 when the civilization lacks it.</summary>
    private Fix64 MethodMult(int civ, string action, int rung)
    {
        int slot = (action == "chop" ? 0 : 16) + rung;
        if (rung is < 0 or >= 16 || action is not ("chop" or "mine")) return ComputeMethodMult(civ, action, rung);
        _methodMultCache ??= new Fix64[]?[_completedProjects.Length];
        Fix64[] cache = _methodMultCache[civ] ??= NewMethodCache();
        if (cache[slot] == Uncomputed) cache[slot] = ComputeMethodMult(civ, action, rung);
        return cache[slot];
    }

    private static Fix64[] NewMethodCache()
    {
        var cache = new Fix64[32];
        Array.Fill(cache, Uncomputed);
        return cache;
    }

    private Fix64 ComputeMethodMult(int civ, string action, int rung)
    {
        ReadOnlySpan<EconomyEffect> effects = _content.Effects;
        for (int i = 0; i < effects.Length; i++)
        {
            EconomyEffect e = effects[i];
            if (e.Kind == "method" && e.Action == action && e.Rung == rung && _completedProjects[civ][e.ProjectIndex])
                return e.Mult ?? Fix64.One;
        }
        return Fix64.Zero;
    }

    /// <summary>A figure's chop output per work-season with its metal kit (base 2 L × the rung × kit quality), before skill and wood modifiers.</summary>
    private Fix64 KitChopRate(FigureState f)
    {
        int rung = KitChopRung(f);
        if (rung < 0) return Fix64.Zero;
        Fix64 rate = BaseRate("chop", Fix64.FromInt(3)) * ChopRungMult(f.Civilization, rung) * KitQuality(f);
        // The WOD-08 saw rides on a T12 kit only: chop x1.4 against the T12 iron axe (docs/MVP/26 §2.2).
        if (f.Kit == 12 && Done(f.Civilization, "WOD-08") && Done(f.Civilization, "MET-10")) rate *= SawChopMult;
        return rate * ModernChainsawChopMultiplier(f.Civilization);
    }

    private static readonly Fix64 SawChopMult = Fix64.FromRatio(14, 10);

    private Fix64 BaseRate(string action, Fix64 fallback)
    {
        foreach (EconomyAction a in _content.Actions)
            if (a.Id == action && a.BaseRate is { } rate) return rate;
        return fallback;
    }

    private void WearAndIssueKits(SettlementState s, MetalState m, int tier, Fix64[] toolWork)
    {
        int civ = s.Civilization;
        // Wear by the season's tool work; a kit that cannot be replaced is worked on to its break point (the dormancy tail).
        foreach (FigureState f in Residents(s.Id))
        {
            if (f.Kit == 0) continue;
            ApplyKitWear(f, toolWork[f.Index]);
        }
        // Move idle Iron kits to current tool workers before making new assignments, then hand out any stock.
        if (IronChain)
        {
            ReassignIdleIronKitsToToolWorkers(s, toolWork);
            IssueIronKits(s, m, toolWork);
        }
        // Hand out the kits in stock: those without a kit first, then worn kits, then upgrades, oldest kits first.
        var order = new List<int>();
        foreach (FigureState f in Residents(s.Id))
        {
            if (f.Age < 14) continue;
            if (f.Kit == 0 || f.KitLeft <= Fix64.Zero || (tier != 0 && Rank(f.Kit) < Rank(tier))) order.Add(f.Index);
        }
        order.Sort((a, b) =>
        {
            FigureState fa = _figures[a], fb = _figures[b];
            int pa = fa.Kit == 0 ? 0 : fa.KitLeft <= Fix64.Zero ? 1 : 2, pb = fb.Kit == 0 ? 0 : fb.KitLeft <= Fix64.Zero ? 1 : 2;
            if (pa != pb) return pa.CompareTo(pb);
            int byLeft = fa.KitLeft.CompareTo(fb.KitLeft);
            return byLeft != 0 ? byLeft : fa.Id.CompareTo(fb.Id);
        });
        foreach (int i in order)
        {
            FigureState f = _figures[i];
            int give = 0;
            if (tier != 0 && m.Goods[(int)KitGood(tier)] >= Fix64.One) give = tier;
            else
                for (int t = 10; t >= 8; t--)
                {
                    if (m.Goods[(int)KitGood(t)] < Fix64.One) continue;
                    if (f.Kit != 0 && f.KitLeft > Fix64.Zero && Rank(t) <= Rank(f.Kit)) continue;
                    give = t;
                    break;
                }
            if (give == 0) continue;
            if (f.Kit != 0 && f.KitLeft > Fix64.Zero && _tierDefs[f.Kit] is { } old)
            {
                // An early upgrade remelts the old kit: half its metal comes back as copper (arsenic burns off, 23 §4.1).
                Fix64 copper = old.MetalPerKit * _bronzeConstants.RemeltShare;
                m.Goods[(int)MetalGood.Copper] += copper;
                AddMetalStat(civ, StatRemeltCopper, copper);
            }
            // A worn Iron kit can still be in its dormancy tail (KitLeft <= 0 but
            // above the break point). If Iron stock cannot replace it, the Bronze
            // hand-out below may overwrite it; account for that physical retirement.
            if (f.Kit is 11 or 12)
                RecordIT6IronKitRetired(civ, s.Id, f.Kit, Fix64.One, "bronze-kit-overwrite");
            m.Goods[(int)KitGood(give)] -= Fix64.One;
            f.Kit = (byte)give;
            f.KitLeft = ServiceOf(give);
        }
        RecordIT6ToolWorkers(s, toolWork);
    }

    // ---- access, sharing and the best tier ---------------------------------------------------------

    private bool OreUnlocked(int civ, DepositKind kind) => kind switch
    {
        DepositKind.CopperOre => CivInBronze(civ),
        DepositKind.ArsenicalCopper => Done(civ, "MET-04"),
        DepositKind.Tin => Done(civ, "MET-05"),
        DepositKind.Iron => Done(civ, "MET-08"),
        DepositKind.Gold or DepositKind.Silver => Done(civ, "MET-07"),
        DepositKind.Salt => Done(civ, "MIN-06"),
        DepositKind.Saltpeter or DepositKind.Sulfur => FiefChain && Done(civ, "CHM-07"),
        DepositKind.Coal => DiscoveryChain && Done(civ, "MIN-09"),
        DepositKind.Bauxite => ModernChain && Done(civ, "MET-16"),
        _ => false,
    };

    private static MetalGood? OreGood(DepositKind kind) => kind switch
    {
        DepositKind.CopperOre => MetalGood.CopperOre,
        DepositKind.ArsenicalCopper => MetalGood.ArsenicalOre,
        DepositKind.Tin => MetalGood.TinOre,
        DepositKind.Iron => MetalGood.IronOre,
        DepositKind.Gold or DepositKind.Silver => MetalGood.Gold,
        DepositKind.Salt => MetalGood.Salt,
        _ => null,
    };

    private static FiefGood? FiefOreGood(DepositKind kind) => kind switch
    {
        DepositKind.Saltpeter => FiefGood.Saltpeter,
        DepositKind.Sulfur => FiefGood.Sulfur,
        _ => null,
    };

    /// <summary>Whether a civilization can dig a deposit at all: the ore is unlocked and depth 2 needs Shaft Mining (docs/MVP/23 §7.1).</summary>
    private bool DepositWorkable(int civ, int tile)
    {
        WorldDeposit d = _world.Deposit(tile);
        bool modernBauxite = ModernChain && d.Kind == DepositKind.Bauxite;
        if (_ore[tile] <= Fix64.Zero || (OreGood(d.Kind) is null && (!FiefChain || FiefOreGood(d.Kind) is null) && (!DiscoveryChain || DiscoveryOreGood(d.Kind) is null) && !modernBauxite) || !OreUnlocked(civ, d.Kind)) return false;
        return d.Depth < 2 || Done(civ, "MIN-04");
    }

    private bool HasMineHead(SettlementState s, int tile) => s.Metal is { } m && m.MineHeads.Contains(tile);

    /// <summary>Litres of ore per productive work-season at a deposit: base × deposit factor × the mine rung (docs/MVP/23 §6.2, §7.1).</summary>
    private Fix64 MineRate(int civ, int tile, bool mineHead, out bool fireSetting)
    {
        fireSetting = false;
        WorldDeposit d = _world.Deposit(tile);
        Fix64 rate;
        if (d.Kind is DepositKind.Gold or DepositKind.Silver) rate = BaseRate("pan_gold", Fix64.FromRatio(1, 10));
        else if (d.Kind == DepositKind.Salt) rate = BaseRate("salt", Fix64.One);
        else if (d.Kind is DepositKind.Saltpeter or DepositKind.Sulfur) rate = BaseRate("mine", Fix64.FromInt(2));
        else
        {
            Fix64 factor = d.Kind == DepositKind.Tin ? Fix64.Half : Fix64.One;
            rate = BaseRate("mine", Fix64.FromInt(2)) * factor;
            if (mineHead && Done(civ, "MIN-04"))
            {
                Fix64 fire = MethodMult(civ, "mine", 2);
                Fix64 shaft = MethodMult(civ, "mine", 1);
                if (fire > Fix64.Zero) { fireSetting = true; rate *= fire; }
                else if (shaft > Fix64.Zero) rate *= shaft;
                else if (d.Depth >= 2) rate = Fix64.Zero;
            }
            else if (d.Depth >= 2) rate = Fix64.Zero;
        }

        // MIN-08 is a Fief-only bonus for known veins within the civilization's own territory.
        // Ownership is the economy's existing visibility/claim boundary; don't boost unowned or rival deposits.
        if (rate > Fix64.Zero && FiefChain && Done(civ, "MIN-08") && _ore[tile] > Fix64.Zero &&
            d.Kind != DepositKind.None && IsOwnTile(civ, tile))
            rate *= Fix64.FromRatio(5, 4);
        // Increase flow from the existing strategic deposits; the larger finite reserve and catchment provide no new nodes.
        if (rate > Fix64.Zero && FiefChain && (d.Kind is DepositKind.Tin or DepositKind.CopperOre or DepositKind.ArsenicalCopper or
            DepositKind.Iron or DepositKind.Saltpeter or DepositKind.Sulfur))
            rate *= Fix64.FromRatio(3, 2);
        // MIN-14 (Modern): open-pit extraction on shallow deposits triples yield and halves labor per litre.
        // MineRate is litres per work-season, so both documented factors combine into x6 productivity.
        if (rate > Fix64.Zero && ModernChain && d.Depth <= 1 && Done(civ, "MIN-14")) rate *= Fix64.FromInt(6);
        return rate;
    }

    internal Fix64 FixtureMineRate(int civ, int tile)
        => DepositWorkable(civ, tile) ? MineRate(civ, tile, mineHead: false, out _) : Fix64.Zero;

    internal int FixtureFirstUnknownDepositTile()
    {
        for (int tile = 0; tile < _world.TileCount; tile++)
            if (_world.Deposit(tile).Kind == DepositKind.None || _ore[tile] <= Fix64.Zero) return tile;
        return -1;
    }

    private bool IsOwnTile(int civ, int tile)
    {
        if (TileOwnership is { } ownership) return ownership.OwnerOf(tile) == civ;
        foreach (SettlementState s in _settlements)
            if (s.Civilization == civ && HexGrid.Distance(s.SiteTile, tile, _world.Width) <= 4 && Population(s.Id) > 0) return true;
        return false;
    }

    private bool IsRivalTile(int civ, int tile)
        => TileOwnership is { } ownership && ownership.OwnerOf(tile) is int owner && owner >= 0 && owner != civ;

    private int ShareReach(int civ)
    {
        int reach = Done(civ, "GOV-04") ? _bronzeConstants.ShareReachGov04 : Done(civ, "SOC-07") ? _bronzeConstants.ShareReach : -1;
        return reach >= 0 && FiefChain ? reach + 4 : reach;
    }

    /// <summary>
    /// Season start (before any settlement works): Bronze state for every settlement of a civilization past KEY-3, mining
    /// camp crews and closures, strategic goods shared between sister settlements, and each settlement's access.
    /// </summary>
    private void BronzeSeasonStart(int season)
    {
        InvalidateIronFuelHubAssignments();
        InvalidateIronOreSupplierAssignments();
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState s = _settlements[i];
            if (s.Metal is null && CivInBronze(s.Civilization) && Population(s.Id) > 0) EnsureMetal(s);
        }
        MaintainCamps(season);
        ShareMetals(season);
        ShareDefenseWood(season);
        ShipArsenalSupplies(); // the Arsenal's supply network (docs/MVP/37 §4)
        for (int i = 0; i < _settlements.Count; i++)
            if (_settlements[i].Metal is { } m) m.Access = ComputeAccess(_settlements[i]);
    }

    /// <summary>
    /// SOC-07/GOV-04 sister-settlement stores support a queued Palisade with reachable surplus wood.
    /// No wood is created: donors keep seasonal fuel and active construction reserves, and the closest
    /// to completion defense receives scarce stores first.
    /// </summary>
    private void ShareDefenseWood(int season)
    {
        int wood = (int)Good.Wood;
        for (int civ = 0; civ < _completedProjects.Length; civ++)
        {
            int reach = ShareReach(civ);
            if (reach < 0) continue;

            var receivers = new List<SettlementState>();
            foreach (SettlementState settlement in _settlements)
                if (IsMember(settlement, civ) && !HasPhysicalDefense(settlement) &&
                    CanBuild(civ, Structure.Palisade) && settlement.BuildTarget == Structure.Palisade)
                    receivers.Add(settlement);
            receivers.Sort((a, b) =>
            {
                Fix64 aRemaining = Fix64.Max(Fix64.Zero, StructureBuildLabor(a, Structure.Palisade) - a.BuildProgress);
                Fix64 bRemaining = Fix64.Max(Fix64.Zero, StructureBuildLabor(b, Structure.Palisade) - b.BuildProgress);
                int remaining = aRemaining.CompareTo(bRemaining);
                return remaining != 0 ? remaining : a.Id.CompareTo(b.Id);
            });

            foreach (SettlementState receiver in receivers)
            {
                bool receiverHasMetalPlan = receiver.Metal is not null && CivInBronze(civ);
                Fix64 target = ProactivePalisadeWoodTarget(receiver, season, receiverHasMetalPlan);
                Fix64 deficit = Fix64.Max(Fix64.Zero, target - receiver.Stores[wood]);
                if (deficit <= Fix64.Zero) continue;

                for (int d = 0; d < _settlements.Count && deficit > Fix64.Zero; d++)
                {
                    SettlementState donor = _settlements[d];
                    if (donor.Id == receiver.Id || !IsMember(donor, civ) ||
                        HexGrid.Distance(donor.SiteTile, receiver.SiteTile, _world.Width) > reach) continue;

                    Fix64 reserve = DefenseWoodDonorReserve(donor, season);
                    Fix64 surplus = Fix64.Max(Fix64.Zero, donor.Stores[wood] - reserve);
                    Fix64 moved = Fix64.Min(deficit, surplus);
                    if (moved <= Fix64.Zero) continue;

                    donor.Stores[wood] -= moved;
                    receiver.Stores[wood] += moved;
                    RecordSupplyTransfer(donor.Id, receiver.Id, "G-WOOD", moved);
                    RecordLocalWoodUse(donor, moved, "other");
                    RecordLocalWoodInflow(receiver, moved, chop: false);
                    deficit -= moved;
                }
            }
        }
    }

    private Fix64 DefenseWoodDonorReserve(SettlementState settlement, int season)
    {
        Fix64 fuelAndHearth = E3FuelNeed(settlement, season % 4 == 3) + Fix64.FromInt(2);
        Fix64 committedBuild = StructureWoodRequirement(settlement, settlement.BuildTarget, season);
        Fix64 reserve = fuelAndHearth + committedBuild;
        if (!HasPhysicalDefense(settlement) && settlement.BuildTarget == Structure.Palisade)
            reserve = Fix64.Max(reserve, ProactivePalisadeWoodTarget(settlement, season,
                metalPlanAvailable: settlement.Metal is not null && CivInBronze(settlement.Civilization)));
        if (settlement.Civic is { } civic)
        {
            reserve += CivicMaterials(settlement, civic.BuildKind).Wood;
            if (civic.Dwelling != (byte)Structure.Count)
                reserve += DwellingMaterials(settlement, (Structure)civic.Dwelling).Wood;
        }
        return reserve;
    }

    private Fix64 StructureWoodRequirement(SettlementState settlement, Structure structure, int season)
        => structure switch
        {
            Structure.LeanTo or Structure.HideTent or Structure.Lookout or Structure.Pasture => ModernTimberCost(settlement, Fix64.One),
            Structure.PitHouse => ModernTimberCost(settlement, Fix64.FromInt(4)),
            Structure.WattleHouse => ModernTimberCost(settlement, Fix64.FromInt(3)),
            Structure.Longhouse => ModernTimberCost(settlement, Fix64.FromInt(12)),
            Structure.ThornBarrier => ModernTimberCost(settlement, Fix64.FromInt(2)),
            Structure.Weir => ModernTimberCost(settlement, Fix64.FromInt(3)),
            Structure.Hillfort => ModernTimberCost(settlement, Fix64.FromInt(10)),
            Structure.Palisade => RequiredPalisadeWood(settlement, season),
            Structure.DryingRack => ModernTimberCost(settlement, Fix64.Half),
            _ => Fix64.Zero,
        };

    private void ShareMetals(int season)
    {
        SettlementState? traceReceiver = null, traceDonor = null;
        Fix64 receiverWantBefore = Fix64.Zero, receiverStockBefore = Fix64.Zero, donorWantBefore = Fix64.Zero, donorStockBefore = Fix64.Zero;
        Fix64 receiverTransfer = Fix64.Zero;
        bool traceShare = B12CopperShareTraceEnabled && season is >= 255 and <= 267 &&
            _settlements.Count > 11 && _settlements[0].Civilization == 0 && _settlements[11].Civilization == 0;
        if (traceShare && _settlements[0].Metal is { } trm && _settlements[11].Metal is { } tdm)
        {
            traceReceiver = _settlements[0]; traceDonor = _settlements[11];
            int copperIndex = Array.IndexOf(SharedGoods, MetalGood.CopperOre), copperSlot = (int)MetalGood.CopperOre;
            receiverWantBefore = trm.ShareWant[copperIndex]; receiverStockBefore = trm.Goods[copperSlot];
            donorWantBefore = tdm.ShareWant[copperIndex]; donorStockBefore = tdm.Goods[copperSlot];
        }
        for (int civ = 0; civ < _completedProjects.Length; civ++)
        {
            if (ModernChain)
            {
                ShareModernStationCoal(civ);
                ShareModernStationFuel(civ);
            }
            int reach = ShareReach(civ);
            if (reach < 0) continue;
            for (int k = 0; k < SharedGoods.Length; k++)
            {
                if (SharedGoods[k] is MetalGood.Kit8 or MetalGood.Kit9 or MetalGood.Kit10) continue;
                int g = (int)SharedGoods[k];
                for (int r = 0; r < _settlements.Count; r++)
                {
                    SettlementState receiver = _settlements[r];
                    if (receiver.Civilization != civ || receiver.Metal is not { } rm || IsFreeFolk(receiver)) continue;
                    Fix64 need = rm.ShareWant[k] - rm.Goods[g];
                    for (int d = 0; d < _settlements.Count && need > Fix64.Zero; d++)
                    {
                        if (d == r) continue;
                        SettlementState donor = _settlements[d];
                        if (donor.Civilization != civ || donor.Metal is not { } dm || IsFreeFolk(donor) ||
                            HexGrid.Distance(donor.SiteTile, receiver.SiteTile, _world.Width) > reach) continue;
                        Fix64 surplus = dm.Goods[g] - dm.ShareWant[k];
                        if (surplus <= Fix64.Zero) continue;
                        Fix64 move = Fix64.Min(need, surplus);
                        if (traceShare && receiver.Id == 0 && donor.Id == 11 && SharedGoods[k] == MetalGood.CopperOre)
                            receiverTransfer += move;
                        dm.Goods[g] -= move;
                        rm.Goods[g] += move;
                        RecordSupplyTransfer(donor.Id, receiver.Id, MetalGoodId(SharedGoods[k]), move);
                        need -= move;
                    }
                }
            }
            // Cast kits travel as whole kits, any tier, best first: a settlement without a forge takes what its smiths send.
            for (int r = 0; r < _settlements.Count; r++)
            {
                SettlementState receiver = _settlements[r];
                if (receiver.Civilization != civ || receiver.Metal is not { } rm || IsFreeFolk(receiver)) continue;
                Fix64 need = KitWant(rm) - KitStock(rm);
                for (int d = 0; d < _settlements.Count && need >= Fix64.One; d++)
                {
                    if (d == r) continue;
                    SettlementState donor = _settlements[d];
                    if (donor.Civilization != civ || donor.Metal is not { } dm || IsFreeFolk(donor) ||
                        HexGrid.Distance(donor.SiteTile, receiver.SiteTile, _world.Width) > reach) continue;
                    Fix64 surplus = KitStock(dm) - KitWant(dm);
                    for (int t = 10; t >= 8 && surplus >= Fix64.One && need >= Fix64.One; t--)
                    {
                        int g = (int)KitGood(t);
                        Fix64 move = Fix64.FromInt(Fix64.Min(Fix64.Min(need, surplus), dm.Goods[g]).FloorToInt());
                        if (move <= Fix64.Zero) continue;
                        dm.Goods[g] -= move;
                        rm.Goods[g] += move;
                        RecordSupplyTransfer(donor.Id, receiver.Id, MetalGoodId((MetalGood)g), move);
                        need -= move;
                        surplus -= move;
                    }
                }
            }
            if (IronChain && IronSharingEnabled)
            {
                ShareIronGoods(civ, reach, season);
                SharePublicGrain(civ, reach);
                ShareBuildStone(civ, reach);
                if (ModernChain) ShareModernBuildMaterials(civ);
            }
        }
        if (traceShare && traceReceiver?.Metal is { } afterReceiver && traceDonor?.Metal is { } afterDonor)
        {
            int g = (int)MetalGood.CopperOre;
            Fix64 shortfall = Fix64.Max(Fix64.Zero, afterReceiver.ShareWant[Array.IndexOf(SharedGoods, MetalGood.CopperOre)] - afterReceiver.Goods[g]);
            B12CopperShareShortfallTotal += shortfall;
            B12CopperShareTrace.Add($"season={season} phase=share s0 copperWant={F(receiverWantBefore)} stockBefore={F(receiverStockBefore)} stockAfter={F(afterReceiver.Goods[g])} postShareShortfall={F(shortfall)} " +
                $"s11 copperWant={F(donorWantBefore)} stockBefore={F(donorStockBefore)} stockAfter={F(afterDonor.Goods[g])} s11ToS0Transfer={F(receiverTransfer)}");
        }
    }

    private static Fix64 KitStock(MetalState m)
        => m.Goods[(int)MetalGood.Kit8] + m.Goods[(int)MetalGood.Kit9] + m.Goods[(int)MetalGood.Kit10];

    private static Fix64 KitWant(MetalState m)
    {
        Fix64 want = Fix64.Zero;
        for (int k = 0; k < SharedGoods.Length; k++)
            if (SharedGoods[k] is MetalGood.Kit8 or MetalGood.Kit9 or MetalGood.Kit10) want += m.ShareWant[k];
        return want;
    }

    private byte ComputeAccess(SettlementState s)
    {
        int civ = s.Civilization;
        Fix64 min = _bronzeConstants.AccessMin;
        int reach = ShareReach(civ);
        byte access = 0;
        bool Holds(SettlementState x, MetalGood a, MetalGood b)
            => x.Metal is { } xm && xm.Goods[(int)a] + xm.Goods[(int)b] >= min;
        bool Has(MetalGood a, MetalGood b)
        {
            if (Holds(s, a, b)) return true;
            if (reach < 0) return false;
            foreach (SettlementState other in _settlements)
                if (other != s && other.Civilization == civ && !IsFreeFolk(other) && !IsFreeFolk(s) && HexGrid.Distance(other.SiteTile, s.SiteTile, _world.Width) <= reach &&
                    Holds(other, a, b)) return true;
            return false;
        }
        if (Has(MetalGood.CopperOre, MetalGood.Copper)) access |= AccessCopper;
        if (Has(MetalGood.ArsenicalOre, MetalGood.ArsenicalBronze)) access |= AccessArsenic;
        if (Has(MetalGood.TinOre, MetalGood.Tin)) access |= AccessTin;
        foreach (int tile in RangeTiles(s.SiteTile))
            access |= SourceBit(civ, tile);
        foreach (MiningCampState camp in _camps)
            if (camp.Parent == s.Id) access |= SourceBit(civ, camp.Tile);
        // A workable deposit on own land is a source. In Fief, unclaimed arsenical-copper deposits are also
        // available to an in-reach camp; the camp claims the tile, while rival-held deposits remain protected.
        if ((access & (SourceCopper | SourceArsenic | SourceTin)) != (SourceCopper | SourceArsenic | SourceTin) ||
            (IronChain && (access & SourceIron) == 0))
        {
            int sourceReach = MiningReach(civ, s.SiteTile);
            if (FiefChain) sourceReach = Math.Max(sourceReach, FiefArsenicalReach);
            foreach (int tile in ReachTiles(s.SiteTile, sourceReach))
            {
                byte bit = SourceBit(civ, tile);
                if (bit == 0 || (access & bit) != 0) continue;
                MetalGood? ore = OreGood(_world.Deposit(tile).Kind);
                if (ore is not { } good || HexGrid.Distance(s.SiteTile, tile, _world.Width) > MiningReachForOre(civ, s.SiteTile, good)) continue;
                if (CanUseMetalDepositFromCampReach(civ, tile, good)) access |= bit;
            }
        }
        if (IronFuelHubsEnabled(civ) && IronOreSupplierForHub(s) is not null) access |= AccessIron;
        return access;
    }

    private byte SourceBit(int civ, int tile)
    {
        if (!DepositWorkable(civ, tile)) return 0;
        return _world.Deposit(tile).Kind switch
        {
            DepositKind.CopperOre => SourceCopper,
            DepositKind.ArsenicalCopper => SourceArsenic,
            DepositKind.Tin => SourceTin,
            DepositKind.Iron => IronChain ? SourceIron : (byte)0, // iron is a camp source only in the Iron chapter
            _ => 0,
        };
    }

    /// <summary>
    /// The best kit tier the settlement can make now (docs/MVP/22 §5.4, 23 §7.3): tin bronze needs tin and copper,
    /// arsenical bronze needs arsenical ore, copper needs copper; each from stores, a sister settlement or a workable
    /// deposit. 0 when none (stone tools only).
    /// </summary>
    private int BestCastTier(SettlementState s)
    {
        if (s.Metal is not { } m) return 0;
        int civ = s.Civilization;
        Fix64 copperPerKit = RecipeInputPerOutput(s, "cast_t8", MetalGood.Kit8, MetalGood.Copper);
        bool copper = (m.Access & (AccessCopper | SourceCopper)) != 0 ||
            (copperPerKit > Fix64.Zero && m.Goods[(int)MetalGood.Copper] >= copperPerKit);
        bool tin = (m.Access & (AccessTin | SourceTin)) != 0;
        bool arsenic = (m.Access & (AccessArsenic | SourceArsenic)) != 0;
        Fix64 tinBronzePerKit = RecipeInputPerOutput(s, "cast_t10", MetalGood.Kit10, MetalGood.Bronze);
        Fix64 arsenicalBronzePerKit = RecipeInputPerOutput(s, "cast_t9", MetalGood.Kit9, MetalGood.ArsenicalBronze);
        bool hasCastableTinBronze = tinBronzePerKit > Fix64.Zero && m.Goods[(int)MetalGood.Bronze] >= tinBronzePerKit;
        if (TierKnown(civ, 10) && (hasCastableTinBronze || (tin && copper)))
        {
            Fix64 tinPerBronze = RecipeInputPerOutput(s, "alloy_bronze", MetalGood.Bronze, MetalGood.Tin);
            Fix64 copperPerBronze = RecipeInputPerOutput(s, "alloy_bronze", MetalGood.Bronze, MetalGood.Copper);
            bool localTin = HasLocalMetalInput(s, MetalGood.Tin, MetalGood.TinOre,
                tinBronzePerKit * tinPerBronze, "smelt_tin");
            bool localCopper = HasLocalMetalInput(s, MetalGood.Copper, MetalGood.CopperOre,
                tinBronzePerKit * copperPerBronze, "smelt_copper");
            bool localArsenic = HasLocalMetalInput(s, MetalGood.ArsenicalBronze, MetalGood.ArsenicalOre,
                arsenicalBronzePerKit, "cosmelt_arsenical");
            if (!hasCastableTinBronze && (!localTin || !localCopper) && TierKnown(civ, 9) && localArsenic)
                return 9;
            return 10;
        }
        if (TierKnown(civ, 9) && (arsenicalBronzePerKit > Fix64.Zero &&
            m.Goods[(int)MetalGood.ArsenicalBronze] >= arsenicalBronzePerKit || arsenic)) return 9;
        if (TierKnown(civ, 8) && copper) return 8;
        return 0;
    }

    /// <summary>Local stock or workable local ore sufficient for a recipe-sized amount; sister access is deliberately excluded.</summary>
    private bool HasLocalMetalInput(SettlementState s, MetalGood metal, MetalGood ore, Fix64 requiredMetal, string smeltRecipe)
    {
        if (requiredMetal <= Fix64.Zero) return false;
        MetalState m = s.Metal!;
        Fix64 oreYield = RecipeOutputPerInput(s, smeltRecipe, metal, ore);
        if (oreYield <= Fix64.Zero) return false;
        Fix64 localOre = m.Goods[(int)ore];
        int civ = s.Civilization;
        foreach (int tile in RangeTiles(s.SiteTile))
            if (OreGood(_world.Deposit(tile).Kind) == ore && IsLocalMetalDepositWorkable(civ, tile, HasMineHead(s, tile)))
                localOre += _ore[tile];
        // Camps extend local supply beyond the settlement's ordinary collection radius. In-range camps were already
        // included above, so count only the outlying camp deposits here.
        foreach (MiningCampState camp in _camps)
            if (camp.Parent == s.Id && HexGrid.Distance(s.SiteTile, camp.Tile, _world.Width) > Radius &&
                OreGood(_world.Deposit(camp.Tile).Kind) == ore && IsLocalMetalDepositWorkable(civ, camp.Tile, camp.MineHead))
                localOre += _ore[camp.Tile];
        Fix64 metalEquivalent = m.Goods[(int)metal] + localOre * oreYield;
        return metalEquivalent >= requiredMetal;
    }

    private bool IsLocalMetalDepositWorkable(int civ, int tile, bool mineHead)
        => _ore[tile] > Fix64.Zero && DepositWorkable(civ, tile) && !IsRivalTile(civ, tile) &&
            MineRate(civ, tile, mineHead, out _) > Fix64.Zero;

    private Fix64 RecipeInputPerOutput(SettlementState s, string recipeId, MetalGood output, MetalGood input)
    {
        int outputSlot = MetalSlot(output), inputSlot = MetalSlot(input);
        foreach (CompiledRecipe recipe in _compiledRecipes)
        {
            if (!string.Equals(recipe.Def.Id, recipeId, StringComparison.Ordinal) || recipe.OutputSlot != outputSlot) continue;
            Fix64 outputQuantity = OutputQuantity(s, recipe);
            if (outputQuantity <= Fix64.Zero) return Fix64.Zero;
            for (int i = 0; i < recipe.InputSlots.Length; i++)
                if (Array.IndexOf(recipe.InputSlots[i], inputSlot) >= 0)
                    return InputQuantity(s, recipe, i) / outputQuantity;
            return Fix64.Zero;
        }
        return Fix64.Zero;
    }

    private Fix64 RecipeOutputPerInput(SettlementState s, string recipeId, MetalGood output, MetalGood input)
    {
        int outputSlot = MetalSlot(output), inputSlot = MetalSlot(input);
        foreach (CompiledRecipe recipe in _compiledRecipes)
        {
            if (!string.Equals(recipe.Def.Id, recipeId, StringComparison.Ordinal) || recipe.OutputSlot != outputSlot) continue;
            for (int i = 0; i < recipe.InputSlots.Length; i++)
                if (Array.IndexOf(recipe.InputSlots[i], inputSlot) >= 0)
                {
                    Fix64 inputQuantity = InputQuantity(s, recipe, i);
                    return inputQuantity <= Fix64.Zero ? Fix64.Zero : OutputQuantity(s, recipe) / inputQuantity;
                }
            return Fix64.Zero;
        }
        return Fix64.Zero;
    }

    private MethodFallbackReason DormancyReason(SettlementState s, int tier)
    {
        if (s.Metal is not { } m) return MethodFallbackReason.None;
        int civ = s.Civilization;
        if (TierKnown(civ, 10) && tier < 10 && (m.Access & (AccessTin | SourceTin)) == 0) return MethodFallbackReason.NoTin;
        if (TierKnown(civ, 9) && tier < 9 && (m.Access & (AccessArsenic | SourceArsenic)) == 0) return MethodFallbackReason.NoArsenic;
        if (TierKnown(civ, 8) && tier == 0) return MethodFallbackReason.NoOre;
        if (m.FuelShortSeasons > 0) return MethodFallbackReason.NoFuel;
        return MethodFallbackReason.None;
    }

    // ---- planning --------------------------------------------------------------------------------

    private bool RecipeAvailable(SettlementState s, CompiledRecipe r)
    {
        if (!r.Enabled || !AnyDone(s.Civilization, r.Def.UnlockedBy)) return false;
        // FIB-14 replaces the natural fiber source for Modern cloth only while an operational factory has plastic or crude
        // available. Otherwise the existing wool/plant-fiber recipe remains the live producer.
        if (ModernChain && r.Def.Id == "weave_cloth" && ModernSyntheticClothFeedstockAvailable(s)) return false;
        if (ModernChain && r.Def.Id == "synthetic_cloth" && !ModernSyntheticClothFeedstockAvailable(s)) return false;
        // Where iron can be coke-smelted the bloomery gives way to it (docs/MVP/38 §5.1); everywhere else the Fief bloomery and furnace run as before.
        if (DiscoveryChain && r.Def.Id == "bloomery" && CokeSmeltingActive(s)) return false;
        if (ModernChain && (r.Def.Id is "grow_silicon" or "smelt_aluminium") && s.ModernGridCoverage <= Fix64.Zero) return false;
        if (ModernChain && r.Def.Id == "electric_arc_steel" && !ModernArcFurnaceRunning(s)) return false;
        if (ModernChain && ModernArcFurnaceRunning(s) && (r.Def.Id is "carburize_steel" or "bessemer_steel")) return false;
        if (r.Def.Structures.Length == 0) return true;
        MetalState? m = s.Metal;
        foreach (string id in r.Def.Structures)
        {
            if (id == "kiln" && s.Structures[(int)Structure.Kiln] > 0) return true;
            if (id == "smelter" && m is not null && m.Smelters > 0) return true;
            if (id == "forge" && m is not null && m.Forges > 0) return true;
            if (id == "press" && IronWorksCount(s, IronStructure.Press) > 0) return true;
            if (id == "blast_furnace" && FiefChain && IronWorksCount(s, IronStructure.BlastFurnace) > 0) return true;
            if ((id == "puddling_mill" || id == "bessemer_converter") && IndustryWorksRunning(s, id)) return true;
            if (id == "gasworks" && GasworksCount(s) > 0) return true;
            if (id == "refinery" && ModernRefineryRunning(s)) return true;
            if (id == "electric_arc_furnace" && ModernArcFurnaceRunning(s)) return true;
            if (id == "arsenal" && HasArsenal(s)) return true; // the powder mill is retired (docs/MVP/37): a legacy one no longer runs recipes
            if (id == "monastery" && MonasteryStaffed(s)) return true;
            if (id == "print_shop" && FiefChain && IronWorksCount(s, IronStructure.PrintShop) > 0 && RoleHeads(s.Id).Scribes > 0) return true;
            if (id == "factory" && FactoryCoverage(s) > Fix64.Zero) return true;
        }
        return false;
    }

    private bool BellowsActive(SettlementState s, CompiledRecipe r)
        => r.Def.Bellows && s.Metal is { Smelters: > 0 } && Done(s.Civilization, "FIR-09");

    private Fix64 OutputQuantity(SettlementState s, CompiledRecipe r)
    {
        Fix64 q = BellowsActive(s, r) ? r.OutputQuantity * Modifier(s.Civilization, "smelt_yield") : r.OutputQuantity;
        if (FiefChain)
            q *= FiefMilitaryIntermediateYield(r.Def.Id);
        if (DiscoveryChain) q *= AlkaliOutputFactor(s, r);
        if (ModernChain && (r.Def.Id is "grow_silicon" or "smelt_aluminium")) q *= s.ModernGridCoverage;
        if (ModernChain && r.Def.Id == "electric_arc_steel") q *= s.ModernGridCoverage;
        return FurnaceActive(s, r) ? q * FurnaceOutputFactor(s) : q;
    }

    /// <summary>
    /// Fief-only throughput fit for traced constrained intermediates. The seed-125 forge trace fulfilled about 58% of
    /// arsenical co-smelt and charcoal plans; the factors reduce raw ore/wood needed per military-ready intermediate.
    /// Existing wrought/steel, crucible steel, and bronze fits keep their recipe-to-kit batch targets. No deposits are added.
    /// Earlier eras keep the registry yields unchanged.
    /// </summary>
    private static Fix64 FiefMilitaryIntermediateYield(string recipeId) => recipeId switch
    {
        "burn_charcoal" => Fix64.FromRatio(3, 2),
        "cosmelt_arsenical" => Fix64.FromInt(2),
        "forge_wrought" or "carburize_steel" => Fix64.FromRatio(5, 4),
        "crucible_steel" => Fix64.FromRatio(4, 3),
        "alloy_bronze" => Fix64.FromRatio(6, 5),
        _ => Fix64.One,
    };

    private Fix64 InputQuantity(SettlementState s, CompiledRecipe r, int input)
    {
        Fix64 q = r.InputQuantity[input];
        // WP-E5-7 draft fit: artisan loss is modeled as 5% extra input per recipe batch.
        // Guilds improve the craft-quality index by 20%, represented conservatively as
        // a 1/1.2 reduction to that loss. This never changes recipe output or tool life.
        if (FiefChain && FiefCraftLossApplies(r))
            q *= Fix64.One + FiefRecipeWasteRate(s.Civilization);
        if (BellowsActive(s, r) && Array.IndexOf(r.InputSlots[input], MetalSlot(MetalGood.Charcoal)) >= 0)
            q *= Modifier(s.Civilization, "charcoal_per_smelt");
        if (DiscoveryChain && r.Def.Id == "make_coke" && IronWorksCount(s, IronStructure.CokeOven) > 0) q *= CokeOvenCoalFactor;
        if (FurnaceActive(s, r))
        {
            // Output remains tied to the x4 factor. Default charcoal remains x2; the opt-in Fief fit varies only its input factor.
            q *= Array.IndexOf(r.InputSlots[input], MetalSlot(MetalGood.Charcoal)) >= 0
                ? FurnaceCharcoalInputFactor(s) : FurnaceOutputFactor(s);
        }
        return q;
    }

    private Fix64 RecipeLabor(SettlementState s, CompiledRecipe r, bool anyMetalKit)
    {
        Fix64 labor = r.Def.Labor;
        string id = r.Def.Id;
        if (id is "make_wheel" or "build_cart" or "build_chariot") labor *= Modifier(s.Civilization, "wheel_and_cart_labor");
        // Dressing stone takes twice as long without a T8+ kit (docs/MVP/23 §5).
        if (id == "dress_stone" && !anyMetalKit) labor *= 2;
        if (DiscoveryChain && id == "make_coke" && IronWorksCount(s, IronStructure.CokeOven) > 0) labor *= CokeOvenLaborFactor;
        if (DiscoveryChain) labor *= InstrumentCalcFactor(s.Civilization, id); // NUM-10: the calculation behind parts and instruments
        // Outside Fief preserve Iron's water-mill rule. In Fief these jobs draw from one budget in priority order:
        // grinding, sawing, then powered craft and bellows work.
        if (IronChain && (r.Def.Bellows || IsMillPowered(id)))
        {
            if (FiefChain)
            {
                bool sawing = id == "saw_planks";
                Fix64 poweredLabor = sawing && IronWorksCount(s, IronStructure.Sawmill) > 0 && Done(s.Civilization, "WOD-09")
                    ? SawmillLaborMult : _civic.MillLabor;
                if (sawing && SteamSawmillWorking(s)) poweredLabor = SawmillLaborMult / 2; // WOD-11: x2 over the water mill, anywhere there is steam
                labor *= MillPoweredLaborFactor(s, sawing ? MillPowerJob.Sawing : MillPowerJob.Craft, poweredLabor);
            }
            else if (MillLaborFactor(s) is var millFactor && millFactor != Fix64.One)
                labor *= millFactor;
        }
        if (DiscoveryChain) labor *= FactoryLaborFactor(s);
        if (ModernChain && r.Def.Id == "assemble_consumer_goods" && Done(s.Civilization, "CHM-13"))
            labor *= Fix64.FromRatio(6, 10); // Petrochemical feedstock makes household goods 40% cheaper to assemble.
        return FiefRecipeLabor(s, r, labor);
    }

    private static bool IsMillPowered(string recipeId)
        => recipeId is "saw_planks" or "forge_wrought" or "carburize_steel" or "make_tool11" or "make_tool12" or "make_iron_arms" or "make_steel_arms";

    private MetalPlan PlanMetal(SettlementState s, Fix64 totalWork)
    {
        MetalState m = EnsureMetal(s);
        int civ = s.Civilization;
        var plan = new MetalPlan(_compiledRecipes.Length, PlanSlots);
        plan.Tier = BestCastTier(s);
        m.Reason = DormancyReason(s, plan.Tier);

        // Who carries what: the kit summary feeds charcoal labor and the craft labor of dressing stone.
        int adults = 0, needKits = 0, rung6Adults = 0;
        Fix64 chopSum = Fix64.Zero;
        Fix64 e2Chop = ActionRate("chop", Fix64.FromInt(3), s, "chop") * Modifier(civ, "wood_yield");
        foreach (FigureState f in Residents(s.Id))
        {
            if (f.Age < 14) continue;
            adults++;
            if (f.Kit is 9 or 10) rung6Adults++;
            Fix64 kitRate = KitChopRate(f);
            if (kitRate > Fix64.Zero) { chopSum = Fix64.Max(chopSum, kitRate * Modifier(civ, "wood_yield")); plan.AnyMetalKit = true; }
            else chopSum = Fix64.Max(chopSum, e2Chop);
            if (plan.Tier != 0 && (f.Kit == 0 || f.KitLeft <= ExpectedSeasonWear || Rank(f.Kit) < Rank(plan.Tier))) needKits++;
        }
        plan.Adults = adults;
        plan.Rung6Adults = rung6Adults;
        // The colliers fell their wood with the best axe in the settlement (as metal_sim.py does).
        if (adults > 0) plan.MeanChopRate = Fix64.Max(Fix64.One, chopSum);
        int pop = Population(s.Id);

        // Kits and arms come first; the other goods get what is left of the push cap (docs/MVP/23 §7.3).
        PrimaryWants(s, m, plan, pop, needKits);
        if (DiscoveryChain) EngineCoalWants(s, plan);
        if (IndustryChain) IndustryWants(s, plan);
        if (ModernChain) ModernOilWants(s, plan);
        if (ModernChain) ModernGoodsWants(s, plan);
        var primaryTerminalUnscaled = (Fix64[])plan.Terminal.Clone();
        SecondaryWants(s, m, plan, pop);
        // Exports are secondary to equipping the supplier's own people. They still use residual chain capacity and are
        // delivered through the ordinary military-input sharing pass after this season's local arms are made.
        AddSisterMilitaryIntermediateProductionWants(s, plan);
        var fullTerminalUnscaled = (Fix64[])plan.Terminal.Clone();
        Fix64 ironFuelDemandScale = IronFuelTerminalDemandScale(s, plan, fullTerminalUnscaled);
        Fix64[] primaryTerminal = ScaleIronFuelTerminalDemand(primaryTerminalUnscaled, ironFuelDemandScale);
        Fix64[] fullTerminal = ScaleIronFuelTerminalDemand(fullTerminalUnscaled, ironFuelDemandScale);
        Array.Copy(primaryTerminal, plan.Terminal, plan.Terminal.Length);
        ExpandWants(s, plan);
        var primaryBatches = (Fix64[])plan.Batches.Clone();
        var primaryWant = (Fix64[])plan.Want.Clone();
        (Fix64 mineA, Fix64 charA, Fix64 smeltA) = ChainLabor(s, plan);
        Array.Copy(fullTerminal, plan.Terminal, plan.Terminal.Length);
        ExpandWants(s, plan);
        (Fix64 mineAll, Fix64 charAll, Fix64 smeltAll) = ChainLabor(s, plan);

        plan.BuildRequested = PlanMetalBuild(s, m, plan);
        if (BlockChainForUnobtainableOre && BlockedOreSlots(s, m, plan) is { } blocked)
        {
            // The ore wants stay in the plan above so a MineHead is still chosen; the labor and batches of everything that
            // would consume an ore nobody can dig are planned again without it.
            plan.BlockedOres = blocked;
            Array.Copy(primaryTerminal, plan.Terminal, plan.Terminal.Length);
            ExpandWants(s, plan);
            primaryBatches = (Fix64[])plan.Batches.Clone();
            primaryWant = (Fix64[])plan.Want.Clone();
            (mineA, charA, smeltA) = ChainLabor(s, plan);
            Array.Copy(fullTerminal, plan.Terminal, plan.Terminal.Length);
            ExpandWants(s, plan);
            (mineAll, charAll, smeltAll) = ChainLabor(s, plan);
        }
        plan.BuildCap = totalWork * _bronzeConstants.PushCap * BuildCapMultiplier;
        if (IronFuelHubsEnabled(civ) && !Done(civ, "MET-09"))
            plan.BuildCap *= IronPreRouteBuildCapMultiplier;
        plan.BuildNeed = plan.BuildRequested;
        Fix64 cap = totalWork * _bronzeConstants.ChainCap * ChainCapMultiplier;
        // Preserve the calibration's original fixed-point operation order: base cap first, then the post-route ratio.
        // The mathematically equivalent absolute cap can round differently and shift discrete kit transfers.
        if (IronChain && Done(civ, "MET-09"))
            cap *= _bronzeConstants.IronPostRouteChainCap / _bronzeConstants.ChainCap;
        // Fief's arms chain needs more ore and intermediate throughput than the earlier tool-only calibration.
        // Give it a 50% margin when food security is stable; retain the food-stress throttle below.
        if (FiefChain && s.FoodSecurity >= Fix64.FromRatio(8, 10))
            cap *= Fix64.FromRatio(3, 2);
        // A local Iron hub that is below the 70% usable-holder floor gets a production margin until the next season's
        // coverage recovers. The 20% margin closes short route windows where the ordinary push cap leaves a few workers
        // unequipped; it expires as soon as the floor is met. Compact steel batches keep their existing 10% margin.
        bool undercoveredIronKitHub = IronChain && IronFuelHubsEnabled(civ) && Done(civ, "MET-09") &&
            IronFuelHubFor(s).Id == s.Id && IronToolWorkersBelowCoverageFloorLastSeason(s);
        bool compactSteelKitBatch = IronChain && IronFuelHubsEnabled(civ) && Done(civ, "MET-10") && IronFuelHubFor(s).Id == s.Id &&
            Population(s.Id) < 20 && IronToolWorkersLackingLastSeason(s) > 0 && IronStock(s, IronGood.Steel) > Fix64.Zero;
        if (undercoveredIronKitHub)
        {
            cap *= Fix64.FromRatio(6, 5);
            plan.IronKitCapMarginApplied = true;
        }
        else if (compactSteelKitBatch)
        {
            cap *= Fix64.FromRatio(11, 10);
            plan.IronKitCapMarginApplied = true;
        }
        if (s.FoodSecurity < Fix64.FromRatio(8, 10)) cap *= Fix64.Half;
        // Building the forge, furnaces and mine heads is construction, not the push: it takes up to another tenth of the
        // work (MetalPushLaborCap bounds the chain itself, docs/MVP/23 §7.3), so a slow build cannot starve the kits.
        Fix64 chainA = mineA + charA + smeltA;
        plan.BuildNeed = Fix64.Min(plan.BuildNeed, plan.BuildCap);
        plan.IronBuildNeed = IronBuildLabor(s, m, totalWork);
        Fix64 laborB = Fix64.Max(Fix64.Zero, mineAll + charAll + smeltAll - chainA);
        Fix64 chainCap = cap;
        Fix64 scaleA = chainA <= chainCap || chainA <= Fix64.Zero ? Fix64.One : chainCap / chainA;
        Fix64 left = Fix64.Max(Fix64.Zero, chainCap - chainA * scaleA);
        Fix64 scaleB = laborB <= Fix64.Zero ? Fix64.Zero : laborB <= left ? Fix64.One : left / laborB;
        plan.TotalWork = totalWork;
        plan.PushCap = chainCap;
        plan.PrimaryChain = chainA;
        plan.SecondaryChain = laborB;
        plan.PrimaryScale = scaleA;
        plan.SecondaryScale = scaleB;
        for (int r = 0; r < plan.Batches.Length; r++)
        {
            if (_compiledRecipes[r].Def.Order >= CraftOrder) continue; // finishing crafts run on craft labor, unscaled
            Fix64 extra = Fix64.Max(Fix64.Zero, plan.Batches[r] - primaryBatches[r]);
            plan.Batches[r] = primaryBatches[r] * scaleA + extra * scaleB;
        }
        for (int k = 0; k < plan.Want.Length; k++)
        {
            Fix64 extra = Fix64.Max(Fix64.Zero, plan.Want[k] - primaryWant[k]);
            plan.Want[k] = primaryWant[k] * scaleA + extra * scaleB;
        }
        // What this settlement itself needs of each shared good (sister settlements send toward it next season).
        for (int k = 0; k < SharedGoods.Length; k++)
        {
            int slot = MetalSlot(SharedGoods[k]);
            m.ShareWant[k] = Fix64.Max(Fix64.Zero, plan.Want[slot] - plan.SisterTerminal[slot]);
        }
        (plan.MineNeed, plan.CharcoalNeed, plan.SmeltNeed) = ChainLabor(s, plan);
        plan.Budget = plan.BuildNeed + plan.IronBuildNeed + plan.MineNeed + plan.CharcoalNeed + plan.SmeltNeed;
        plan.MilitaryAssemblyNeed = MilitaryAssemblyLabor(s, plan);
        return plan;
    }

    /// <summary>One-shot B12 diagnosis for cast-capable settlements that assign no direct mining labor.</summary>
    private void TraceB12MiningPlanIfNeeded(SettlementState s, MetalPlan plan, int season)
    {
        if (!B12MiningWantTraceEnabled || plan.Tier < 9 || plan.MineAssigned > Fix64.Zero)
            return;

        MetalState m = s.Metal!;
        bool hasBuiltCamp = false;
        foreach (MiningCampState camp in _camps)
            if (camp.Parent == s.Id && camp.Built && _ore[camp.Tile] > Fix64.Zero) { hasBuiltCamp = true; break; }

        var candidates = new List<(MetalGood Good, int Tile, Fix64 Rate, int Distance)>();
        for (int g = 0; g < 4; g++)
        {
            MetalGood good = (MetalGood)g;
            int tile = BestRangeDeposit(s, good, out Fix64 rate);
            int distance = tile < 0 ? -1 : HexGrid.Distance(s.SiteTile, tile, _world.Width);
            if (tile < 0)
            {
                int nearest = -1, nearestDistance = int.MaxValue;
                foreach (int reachable in ReachTiles(s.SiteTile, MiningReach(s.Civilization, s.SiteTile)))
                {
                    if (OreGood(_world.Deposit(reachable).Kind) != good || !DepositWorkable(s.Civilization, reachable) || IsRivalTile(s.Civilization, reachable)) continue;
                    int d = HexGrid.Distance(s.SiteTile, reachable, _world.Width);
                    if (d >= nearestDistance) continue;
                    Fix64 candidateRate = MineRate(s.Civilization, reachable, HasMineHead(s, reachable), out _);
                    if (candidateRate <= Fix64.Zero) continue;
                    nearest = reachable; nearestDistance = d; rate = candidateRate;
                }
                tile = nearest;
                distance = nearest < 0 ? -1 : nearestDistance;
            }
            if (tile >= 0) candidates.Add((good, tile, rate, distance));
        }
        if (!hasBuiltCamp && candidates.Count == 0) return;

        _b12MiningTraceCaptured ??= new SortedSet<int>();
        if (!_b12MiningTraceCaptured.Add(s.Id)) return;

        static string F(Fix64 value) => value.ToDoubleForDisplay().ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        var oreParts = new List<string>();
        for (int g = 0; g < 4; g++)
        {
            MetalGood good = (MetalGood)g;
            Fix64 want = plan.Want[MetalSlot(good)];
            Fix64 stock = m.Goods[g];
            int candidateIndex = candidates.FindIndex(x => x.Good == good);
            string chosen = candidateIndex >= 0
                ? $"tile{candidates[candidateIndex].Tile}/{_world.Deposit(candidates[candidateIndex].Tile).Kind}@d{candidates[candidateIndex].Distance}:rate={F(candidates[candidateIndex].Rate)} oreLeft={F(_ore[candidates[candidateIndex].Tile])}"
                : "none";
            oreParts.Add($"{MetalGoodId(good)} want={F(want)} local={F(stock)} deficit={F(want - stock)} chosen={chosen}");
        }
        var campParts = new List<string>();
        foreach (MiningCampState camp in _camps)
        {
            if (camp.Parent != s.Id) continue;
            MetalGood? good = OreGood(_world.Deposit(camp.Tile).Kind);
            Fix64 want = good is { } g ? plan.Want[MetalSlot(g)] : Fix64.Zero;
            Fix64 stock = good is { } gg ? m.Goods[(int)gg] : Fix64.Zero;
            campParts.Add($"tile{camp.Tile}/{_world.Deposit(camp.Tile).Kind} built={camp.Built} crew={CampCrewCount(camp)} " +
                $"head={camp.MineHead} oreLeft={F(_ore[camp.Tile])} want={F(want)} local={F(stock)} net={F(want * 2 - stock)} rate={F(MineRate(s.Civilization, camp.Tile, camp.MineHead, out _))}");
        }

        B12MiningWantTrace.Add($"B12 mining want season={season} civ={s.Civilization} settlement=s{s.Id} castTier={plan.Tier} accessMask={m.Access} " +
            $"totalWork={F(plan.TotalWork)} pushCap={F(plan.PushCap)} primaryChain={F(plan.PrimaryChain)} secondaryChain={F(plan.SecondaryChain)} " +
            $"primaryScale={F(plan.PrimaryScale)} secondaryScale={F(plan.SecondaryScale)} campWork={F(plan.CampWork)} " +
            $"build={F(plan.BuildAssigned)}/{F(plan.BuildNeed)} mine={F(plan.MineAssigned)}/{F(plan.MineNeed)} " +
            $"charcoal={F(plan.CharcoalAssigned)}/{F(plan.CharcoalNeed)} smelt={F(plan.SmeltAssigned)}/{F(plan.SmeltNeed)} " +
            $"ores=[{string.Join(';', oreParts)}] camps=[{string.Join(';', campParts)}]");
    }

    private void CaptureB12T18Snapshot(SettlementState s, MetalPlan plan, int season,
        Fix64 fireAssigned, Fix64 careAssigned, Fix64 staffAssigned, Fix64 scoutAssigned,
        Fix64 upkeepAssigned, Fix64 orchardAssigned, Fix64 foodRequested, Fix64 foodAssigned, Fix64 civicAssigned,
        Fix64 constructionAssigned, Fix64 herdAssigned, Fix64 materialAssigned)
    {
        // Capture the exact normal-call plan before RunMetal consumes these assignments. The harness joins
        // these opt-in samples to live-input cohort checkpoints by settlement and season.
        if (B12CensusTraceEnabled && plan.Tier >= 9 && s.Metal is { } censusMetal)
        {
            B12T18PlanSnapshots ??= new List<B12T18PlanSnapshot>();
            Fix64 adultUnusedWork = Fix64.Zero;
            Fix64 childUnusedWork = Fix64.Zero;
            foreach (FigureState figure in Residents(s.Id))
            {
                Fix64 unused = Fix64.Max(Fix64.Zero, WorkCapacity(figure) - figure.WorkThisSeason);
                if (figure.Age >= 14) adultUnusedWork += unused;
                else childUnusedWork += unused;
            }
            B12T18PlanSnapshots.Add(new B12T18PlanSnapshot(s.Id, s.Civilization, season, plan.Tier,
                censusMetal.BuildKind.ToString(), plan.Adults, plan.Rung6Adults, censusMetal.Forges, censusMetal.Smelters, plan.TotalWork, plan.PushCap,
                s.FoodSecurity, s.LateWinterForecast,
                plan.PrimaryChain, plan.PrimaryScale, plan.SecondaryChain, plan.SecondaryScale,
                plan.BuildAssigned, plan.BuildNeed, plan.BuildRequested, plan.BuildCap,
                plan.MineAssigned, plan.MineNeed,
                plan.CharcoalAssigned, plan.CharcoalNeed, plan.SmeltAssigned, plan.SmeltNeed,
                censusMetal.Goods[(int)MetalGood.CopperOre], plan.Want[MetalSlot(MetalGood.CopperOre)],
                censusMetal.Goods[(int)MetalGood.ArsenicalOre], plan.Want[MetalSlot(MetalGood.ArsenicalOre)],
                censusMetal.Goods[(int)MetalGood.TinOre], plan.Want[MetalSlot(MetalGood.TinOre)],
                censusMetal.Goods[(int)MetalGood.Charcoal], plan.Want[MetalSlot(MetalGood.Charcoal)],
                fireAssigned, careAssigned, staffAssigned, scoutAssigned,
                upkeepAssigned, orchardAssigned, foodRequested, foodAssigned, civicAssigned,
                constructionAssigned, herdAssigned, materialAssigned, adultUnusedWork, childUnusedWork, plan.CivicBuildTransfer, plan.CivicTransferBlock));
        }
        if ((!B12T18TraceEnabled && !B12CensusTraceEnabled) || plan.Tier < 9 || s.Metal is not { Forges: > 0 } m) return;
        _b12T18FirstCastSeason ??= new SortedList<int, int>();
        if (!_b12T18FirstCastSeason.TryGetValue(s.Id, out int firstSeason))
        {
            firstSeason = season;
            _b12T18FirstCastSeason.Add(s.Id, firstSeason);
        }
        int offset = season - firstSeason;
        if (offset is not (0 or 4 or 8 or 12)) return;

        MetalReadout readout = Metal(s.Id);
        var oreParts = new List<string>();
        for (int g = 0; g < 3; g++)
        {
            MetalGood good = (MetalGood)g;
            Fix64 want = plan.Want[MetalSlot(good)];
            Fix64 stock = m.Goods[g];
            int tile = BestRangeDeposit(s, good, out Fix64 rate);
            int distance = tile < 0 ? -1 : HexGrid.Distance(s.SiteTile, tile, _world.Width);
            if (tile < 0)
            {
                int closest = -1, closestDistance = int.MaxValue;
                foreach (int candidate in ReachTiles(s.SiteTile, MiningReach(s.Civilization, s.SiteTile)))
                {
                    if (OreGood(_world.Deposit(candidate).Kind) != good || !DepositWorkable(s.Civilization, candidate) ||
                        !IsOwnTile(s.Civilization, candidate) || IsRivalTile(s.Civilization, candidate)) continue;
                    int d = HexGrid.Distance(s.SiteTile, candidate, _world.Width);
                    if (d >= closestDistance) continue;
                    Fix64 candidateRate = MineRate(s.Civilization, candidate, HasMineHead(s, candidate), out _);
                    if (candidateRate <= Fix64.Zero) continue;
                    closest = candidate; closestDistance = d; rate = candidateRate;
                }
                tile = closest;
                distance = closest < 0 ? -1 : closestDistance;
            }
            bool inDirectRange = false;
            if (tile >= 0)
                foreach (int rangeTile in RangeTiles(s.SiteTile))
                    if (rangeTile == tile) { inDirectRange = true; break; }
            bool campReach = tile >= 0 && !inDirectRange;
            string chosen = tile >= 0
                ? $"tile{tile}/{_world.Deposit(tile).Kind}@d{distance}:scope={(campReach ? "camp-reachable-own" : "direct-range")}:" +
                    $"own={IsOwnTile(s.Civilization, tile)} rival={IsRivalTile(s.Civilization, tile)} rate={F(rate)} oreLeft={F(_ore[tile])}"
                : "none";
            oreParts.Add($"{MetalGoodId(good)} want={F(want)} currentStock={F(stock)} deficit={F(want - stock)} usable={chosen}");
        }
        var camps = new List<string>();
        foreach (MiningCampState camp in _camps)
        {
            if (camp.Parent != s.Id) continue;
            MetalGood? good = OreGood(_world.Deposit(camp.Tile).Kind);
            Fix64 want = good is { } g ? plan.Want[MetalSlot(g)] : Fix64.Zero;
            Fix64 stock = good is { } gg ? m.Goods[(int)gg] : Fix64.Zero;
            camps.Add($"tile{camp.Tile}/{_world.Deposit(camp.Tile).Kind} built={camp.Built} crew={CampCrewCount(camp)} head={camp.MineHead} " +
                $"own={IsOwnTile(s.Civilization, camp.Tile)} rival={IsRivalTile(s.Civilization, camp.Tile)} oreLeft={F(_ore[camp.Tile])} " +
                $"rate={F(MineRate(s.Civilization, camp.Tile, camp.MineHead, out _))} want={F(want)} " +
                $"currentStock={F(stock)} targetNet={F(want * 2 - stock)}");
        }
        int rung6Adults = readout.Kits9 + readout.Kits10;
        Fix64 cuStock = m.Goods[(int)MetalGood.CopperOre], cuWant = plan.Want[MetalSlot(MetalGood.CopperOre)];
        Fix64 tinStock = m.Goods[(int)MetalGood.TinOre], tinWant = plan.Want[MetalSlot(MetalGood.TinOre)];
        Fix64 charStock = m.Goods[(int)MetalGood.Charcoal], charWant = plan.Want[MetalSlot(MetalGood.Charcoal)];
        int localKits = readout.Kits9 + readout.Kits10;
        Fix64 localKitStores = m.Goods[(int)MetalGood.Kit9] + m.Goods[(int)MetalGood.Kit10];
        int sisterKits = 0;
        Fix64 sisterKitStores = Fix64.Zero;
        int shareReach = ShareReach(s.Civilization);
        if (shareReach >= 0)
            foreach (SettlementState sister in _settlements)
                if (sister != s && sister.Civilization == s.Civilization && sister.Metal is { } sm && !IsFreeFolk(sister) &&
                    HexGrid.Distance(s.SiteTile, sister.SiteTile, _world.Width) <= shareReach)
                {
                    MetalReadout sr = Metal(sister.Id);
                    sisterKits += sr.Kits9 + sr.Kits10;
                    sisterKitStores += sm.Goods[(int)MetalGood.Kit9] + sm.Goods[(int)MetalGood.Kit10];
                }
        Fix64 assignedChain = plan.MineAssigned + plan.CharcoalAssigned + plan.SmeltAssigned;
        Fix64 primaryScaled = plan.PrimaryChain * plan.PrimaryScale;
        Fix64 primaryAssigned = Fix64.Min(assignedChain, primaryScaled);
        Fix64 secondaryAssigned = Fix64.Max(Fix64.Zero, assignedChain - primaryAssigned);
        Fix64 cuGap = Fix64.Max(Fix64.Zero, cuWant - cuStock), tinGap = Fix64.Max(Fix64.Zero, tinWant - tinStock), charGap = Fix64.Max(Fix64.Zero, charWant - charStock);
        string largestConstraint;
        if (readout.Adults > 0 && rung6Adults * 100 >= readout.Adults * 70) largestConstraint = "at-target";
        else if (m.Forges <= 0 || m.Smelters <= 0) largestConstraint = "forge/smelter capacity";
        else if (plan.PrimaryScale < Fix64.Parse("0.999") || plan.SecondaryScale < Fix64.Parse("0.999")) largestConstraint = "10% chain push-cap";
        else if (cuGap >= tinGap && cuGap >= charGap && cuGap > Fix64.Parse("0.01")) largestConstraint = "copper ore stock";
        else if (tinGap >= charGap && tinGap > Fix64.Parse("0.01")) largestConstraint = "tin ore stock";
        else if (charGap > Fix64.Parse("0.01")) largestConstraint = "charcoal stock";
        else if (assignedChain + Fix64.Parse("0.01") < primaryScaled + plan.SecondaryChain * plan.SecondaryScale) largestConstraint = "chain work assignment";
        else largestConstraint = "kit demand/turnover beyond current chain plan";
        string census = $"copperOre={F(cuStock)}/{F(cuWant)} tinOre={F(tinStock)}/{F(tinWant)} charcoal={F(charStock)}/{F(charWant)} " +
            $"forge/smelter={m.Forges}/{m.Smelters} kitsLocal={localKits}+store{F(localKitStores)} kitsSisters={sisterKits}+store{F(sisterKitStores)} " +
            $"chainPrimary={F(plan.PrimaryChain)} need*scale={F(primaryScaled)} assigned={F(primaryAssigned)} chainSecondary={F(plan.SecondaryChain)} need*scale={F(plan.SecondaryChain * plan.SecondaryScale)} assigned={F(secondaryAssigned)} " +
            $"largestUnmet={largestConstraint}";
        int accessMask = m.Access;
        string access = $"stored(cu={(accessMask & AccessCopper) != 0},as={(accessMask & AccessArsenic) != 0},tin={(accessMask & AccessTin) != 0}) " +
            $"source(cu={(accessMask & SourceCopper) != 0},as={(accessMask & SourceArsenic) != 0},tin={(accessMask & SourceTin) != 0})";
        string detail = $"accessMask={accessMask} {access} castTier={readout.CastTier} forge/smelter={m.Forges}/{m.Smelters} " +
            $"coverage={rung6Adults}/{readout.Adults} " +
            $"currentStocks[cuore={F(readout.CopperOre)} asore={F(readout.ArsenicalOre)} tinore={F(readout.TinOre)} charcoal={F(readout.Charcoal)}; oreDelivery=not-tracked] " +
            $"work[total={F(plan.TotalWork)} cap={F(plan.PushCap)} primary={F(plan.PrimaryChain)}*{F(plan.PrimaryScale)} " +
            $"secondary={F(plan.SecondaryChain)}*{F(plan.SecondaryScale)} camp={F(plan.CampWork)} " +
            $"build={F(plan.BuildAssigned)}/{F(plan.BuildNeed)} mine={F(plan.MineAssigned)}/{F(plan.MineNeed)} " +
            $"charcoal={F(plan.CharcoalAssigned)}/{F(plan.CharcoalNeed)} smelt={F(plan.SmeltAssigned)}/{F(plan.SmeltNeed)}] " +
            $"ores[{string.Join(';', oreParts)}] camps[{(camps.Count == 0 ? "none" : string.Join(';', camps))}]";
        B12T18Snapshots ??= new List<B12T18Snapshot>();
        B12T18Snapshots.Add(new B12T18Snapshot(s.Id, s.Civilization, season, offset, readout.Adults,
            rung6Adults, detail, census));
    }

    private static string F(Fix64 value) => value.ToDoubleForDisplay().ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Labor of the metal chain for the plan's batches and wants: in-range mining, charcoal (with cutting) and the recipes of orders 20–40.</summary>
    private bool IsEssentialTransportRecipe(int outputSlot) => SlotOf("G-CART") == outputSlot;

    private bool IsDiscretionaryFinishingRecipe(CompiledRecipe recipe)
        => recipe.Def.Order >= CraftOrder && !(FiefChain && recipe.Def.Id == "crucible_steel") &&
            !IsModernConstructionProductionRecipe(recipe) &&
            !IsMilitaryAssemblyRecipe(recipe.OutputSlot) && !IsEssentialTransportRecipe(recipe.OutputSlot);

    /// <summary>Modern materials with active construction or electronics demand get craft labor before discretionary finishing goods.</summary>
    private bool IsModernConstructionProductionRecipe(CompiledRecipe recipe)
        => ModernChain && (recipe.Def.Id is "glass" or "refine_crude" or "crush_silica" or "grow_silicon" or
            "smelt_aluminium" or "make_alloy_steel" or "fabricate_transistor");

    private string MilitaryInputReadiness(SettlementState s, CompiledRecipe recipe, Fix64 batches)
    {
        var fields = new List<string>();
        for (int i = 0; i < recipe.Def.Inputs.Length; i++)
        {
            Fix64 held = Fix64.Zero;
            foreach (string good in recipe.Def.Inputs[i].Goods)
            {
                int slot = SlotOf(good);
                if (slot != NoSlot) held += Stock(s, slot);
            }
            Fix64 need = InputQuantity(s, recipe, i) * batches;
            fields.Add($"{string.Join('|', recipe.Def.Inputs[i].Goods)}={F(held)}/{F(need)}");
        }
        return string.Join(',', fields);
    }

    private Fix64 MilitaryAssemblyLabor(SettlementState s, MetalPlan plan)
    {
        Fix64 need = Fix64.Zero;
        for (int r = 0; r < _compiledRecipes.Length; r++)
        {
            CompiledRecipe recipe = _compiledRecipes[r];
            if (recipe.Def.Order < CraftOrder || plan.Batches[r] <= Fix64.Zero || !IsMilitaryAssemblyRecipe(recipe.OutputSlot)) continue;
            need += plan.Batches[r] * RecipeLabor(s, recipe, plan.AnyMetalKit);
        }
        return need;
    }

    private bool IsMilitaryAssemblyRecipe(int outputSlot)
    {
        foreach (string id in new[]
        {
            "G-ARMS1", "G-ARMS2A", "G-ARMS2T", "G-ARMS3", "G-ARMS4", "G-ARMS5",
            "G-WHEEL", "G-CROSSBOW", "G-LONGBOW", "G-CHARIOT", "G-ENGINE", "G-CANNON", "G-POWDER", "G-MUSKET", "G-RIFLE",
        })
            if (SlotOf(id) == outputSlot) return true;
        return false;
    }

    private (Fix64 Mine, Fix64 Charcoal, Fix64 Smelt) ChainLabor(SettlementState s, MetalPlan plan)
    {
        Fix64 mine = MiningLaborNeed(s, plan), charcoal = Fix64.Zero, smelt = Fix64.Zero;
        for (int r = 0; r < _compiledRecipes.Length; r++)
        {
            CompiledRecipe recipe = _compiledRecipes[r];
            if (plan.Batches[r] <= Fix64.Zero || recipe.Def.Order >= CraftOrder) continue;
            Fix64 labor = plan.Batches[r] * RecipeLabor(s, recipe, plan.AnyMetalKit);
            if (recipe.IsCharcoal)
            {
                // Cutting the wood is part of burning charcoal: 6 L of standing wood per litre at the settlement's chop rate.
                Fix64 storedWood = Fix64.Max(Fix64.Zero, s.Stores[(int)Good.Wood] - WoodReserve);
                Fix64 cut = Fix64.Max(Fix64.Zero, plan.Batches[r] * recipe.InputQuantity[0] - storedWood);
                charcoal += labor + cut / plan.MeanChopRate;
            }
            else smelt += labor;
        }
        return (mine, charcoal, smelt);
    }

    /// <summary>
    /// The first claim on metal labor (docs/MVP/23 §4): a kit of the best castable tier for every adult who needs one, the
    /// kits and ores that sister settlements without a forge or a deposit lack, and arms to four per hundred people plus
    /// the spares (23 §4.2).
    /// </summary>
    private void PrimaryWants(SettlementState s, MetalState m, MetalPlan plan, int pop, int needKits)
    {
        int civ = s.Civilization;
        // MET-09's Iron kits replace the ordinary tier's re-kit demand. Asking for both tiers duplicates a kit for the same adult,
        // wastes charcoal on Bronze casts, and competes with the sustainable Iron route's first 12-season equipment cohort.
        bool ironRekit = IronChain && Done(civ, "MET-09");
        if (plan.Tier != 0 && !ironRekit)
        {
            int slot = MetalSlot(KitGood(plan.Tier));
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(Fix64.FromInt(needKits), m.Goods[(int)KitGood(plan.Tier)]));
        }
        IronKitWant(s, m, plan);
        IronExportWant(s, m, plan, pop);
        IronBuildWants(s, m, plan);
        if (ModernChain) ModernBuildGlassExportWant(s, plan);
        IronCraftWants(s, m, plan);
        Fix64 ironHubOreNeed = SisterIronOreDeficit(s);
        if (ironHubOreNeed > Fix64.Zero)
        {
            plan.Terminal[MetalSlot(MetalGood.IronOre)] += ironHubOreNeed;
            plan.SisterTerminal[MetalSlot(MetalGood.IronOre)] += ironHubOreNeed;
        }
        int reach = ShareReach(civ);
        if (reach >= 0)
        {
            // A settlement with a forge casts for sister settlements within the sharing reach that have none (docs/MVP/22
            // §5.7's shared stores): their want of kits, of any tier, arrives here as kits of this settlement's tier.
            if (m.Forges > 0 && plan.Tier != 0)
                foreach (SettlementState sister in _settlements)
                {
                    if (sister == s || sister.Civilization != civ || sister.Metal is not { } sm || sm.Forges > 0 || IsFreeFolk(sister) ||
                        HexGrid.Distance(sister.SiteTile, s.SiteTile, _world.Width) > reach) continue;
                    Fix64 deficit = Fix64.Zero;
                    for (int t = 8; t <= 10; t++)
                    {
                        int k = Array.IndexOf(SharedGoods, KitGood(t));
                        deficit += sm.ShareWant[k] - sm.Goods[(int)KitGood(t)];
                    }
                    if (deficit <= Fix64.Zero) continue;
                    plan.Terminal[MetalSlot(KitGood(plan.Tier))] += deficit;
                    plan.SisterTerminal[MetalSlot(KitGood(plan.Tier))] += deficit;
                }
            // A settlement that can dig an ore also digs what its sister settlements lack and cannot dig.
            for (int k = 0; k < SharedGoods.Length; k++)
            {
                MetalGood ore = SharedGoods[k];
                byte bit = ore switch { MetalGood.CopperOre => SourceCopper, MetalGood.ArsenicalOre => SourceArsenic, MetalGood.TinOre => SourceTin, _ => (byte)0 };
                if (bit == 0 || (m.Access & bit) == 0) continue;
                foreach (SettlementState sister in _settlements)
                {
                    if (sister == s || sister.Civilization != civ || sister.Metal is not { } sm || (sm.Access & bit) != 0 || IsFreeFolk(sister) ||
                        HexGrid.Distance(sister.SiteTile, s.SiteTile, _world.Width) > reach) continue;
                    Fix64 deficit = sm.ShareWant[k] - sm.Goods[(int)ore];
                    if (deficit <= Fix64.Zero) continue;
                    plan.Terminal[MetalSlot(ore)] += deficit;
                    plan.SisterTerminal[MetalSlot(ore)] += deficit;
                }
            }
        }

        if (FiefChain && m.Forges > 0 && plan.Tier != 0)
        {
            int support = SisterFighterArmsSupportBatches(s, plan.Tier);
            if (support > 0)
            {
                int slot = MetalSlot(KitGood(plan.Tier));
                Fix64 wanted = Fix64.FromInt(support);
                plan.Terminal[slot] += wanted;
                plan.SisterTerminal[slot] += wanted;
            }
        }

    }

    /// <summary>
    /// Modest stocks of the other E3 goods (docs/MVP/23 §3, §5), wanted after kits and arms. Coarse where the goods' sinks
    /// (Cohesion, sanitation, walls, caravans) belong to later work packages: one luxury of each kind per 20 people.
    /// </summary>
    private void SecondaryWants(SettlementState s, MetalState m, MetalPlan plan, int pop)
    {
        int civ = s.Civilization;
        void Want(MetalGood good, Fix64 target)
        {
            Fix64 have = m.Goods[(int)good];
            if (target > have) plan.Terminal[MetalSlot(good)] = Fix64.Max(plan.Terminal[MetalSlot(good)], target);
        }
        Fix64 perTwenty = Fix64.FromInt((pop + 19) / 20);
        if (Done(civ, "MET-06")) Want(MetalGood.FineBronze, perTwenty);
        if (Done(civ, "WOD-06")) Want(MetalGood.Turned, perTwenty);
        if (Done(civ, "CER-05")) Want(MetalGood.Faience, perTwenty);
        if (Done(civ, "CER-06")) Want(MetalGood.Glass, perTwenty);
        if (Done(civ, "FIB-08")) Want(MetalGood.DyedCloth, perTwenty);
        if (Done(civ, "MEC-03")) Want(MetalGood.Wheel, Fix64.FromInt(2));
        if (Done(civ, "TRN-05")) Want(MetalGood.Cart, Fix64.FromInt((pop + 24) / 25));
        if (Done(civ, "WAR-06"))
            plan.Terminal[MetalSlot(MetalGood.Chariot)] = Fix64.Max(plan.Terminal[MetalSlot(MetalGood.Chariot)],
                Fix64.Max(Fix64.FromInt(pop / 50), m.Goods[(int)MetalGood.Chariot]));
        if (Done(civ, "STN-11")) Want(MetalGood.Ashlar, Fix64.FromInt(Math.Max(10, CivicCutStoneWant(s))));
        else if (Done(civ, "MIN-03") && CivicCutStoneWant(s) > 0) Want(MetalGood.Block, Fix64.FromInt(CivicCutStoneWant(s)));
        if (Done(civ, "CHM-05")) Want(MetalGood.Soap, perTwenty);
        if (Done(civ, "CHM-04")) Want(MetalGood.Dye, Fix64.One);
        if (Done(civ, "HUS-05"))
        {
            int cheese = MetalSlot(MetalGood.Cheese);
            plan.Terminal[cheese] = Fix64.Max(plan.Terminal[cheese], m.Goods[(int)MetalGood.Cheese] + m.Goods[(int)MetalGood.Milk] * 4 / 6);
        }
        if (Done(civ, "FOD-07")) Want(MetalGood.Salted, Fix64.FromInt(pop) / 2);
        if (Done(civ, "HUS-06")) Want(MetalGood.WoolGarment, Fix64.FromInt((pop + 9) / 10));
        if (Done(civ, "MET-07")) Want(MetalGood.Gold, perTwenty / 10);
        // The standing litre of bloom is, in the Iron chapter, a pump for kits (the forge turns it into wrought iron, then it is smelted again), so a thin
        // forest throttles it with the rest of the Iron chain (see IronWoodFactor).
        if (Done(civ, "MET-08")) Want(MetalGood.Iron, IronChain ? IronWoodFactor(s, m) : Fix64.One);
        if (Done(civ, "MIN-06")) Want(MetalGood.Salt, Fix64.One);
        FiefBowWants(s, m, plan);
        DiscoveryMusketWants(s, plan);
        IndustryRifleWants(s, plan);
        FiefLearningWants(s, plan);
        // Food, fuel, tools and transport maintenance above keep their normal priority. Military readiness is a
        // secondary target: cover the fighting-age population with ordinary arms, then separately upgrade posts.
        WantBaselineArms(s, m, plan);
        FiefWeaponWants(s, plan);
        IronArmsWant(s, m, plan);
        IronEngineWant(s, m, plan);
        DiscoveryInstrumentWants(s, plan);
    }

    private void WantBaselineArms(SettlementState s, MetalState m, MetalPlan plan)
    {
        int civ = s.Civilization;
        if (!TierKnown(civ, 8) || plan.Tier == 0) return;
        int fighters = 0;
        foreach (FigureState f in Residents(s.Id)) if (f.Age >= 14) fighters++;
        int forgeBuffer = s.FoodSecurity >= Fix64.FromRatio(8, 10) ? FiefForgeArmsBuffer(s) : 0;
        Fix64 target = Fix64.FromInt(fighters + _bronzeConstants.SpareArms + forgeBuffer);
        Fix64 have = Fix64.FromInt(Math.Min(target.FloorToInt(), TotalIssuedWeaponStock(s)));
        if (target <= have) return;
        bool war05 = Done(civ, "WAR-05");
        MetalGood arms = war05 && plan.Tier == 10 ? MetalGood.Arms2T
            : war05 && (plan.Tier == 9 || m.Goods[(int)MetalGood.ArsenicalBronze] >= Fix64.FromRatio(3, 10)) ? MetalGood.Arms2A
            : MetalGood.Arms1;
        int slot = MetalSlot(arms);
        plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], m.Goods[(int)arms] + target - have);
    }

    /// <summary>
    /// Expands the season's wants backwards through the recipes into gross wants of every input and the batches each
    /// recipe should run (a fixed point over the recipe graph, so same-order chains such as wheels into carts resolve).
    /// </summary>
    private void ExpandWants(SettlementState s, MetalPlan plan)
    {
        int n = _compiledRecipes.Length;
        var available = new bool[n];
        for (int r = 0; r < n; r++) available[r] = RecipeAvailable(s, _compiledRecipes[r]);
        Fix64[] maxBatches = FeasibleBatches(s, available, plan.BlockedOres);
        Array.Copy(plan.Terminal, plan.Want, plan.Want.Length);
        var next = new Fix64[plan.Want.Length];
        for (int pass = 0; pass < 8; pass++)
        {
            Array.Copy(plan.Terminal, next, next.Length);
            Array.Clear(plan.Batches);
            for (int r = n - 1; r >= 0; r--)
            {
                if (!available[r]) continue;
                CompiledRecipe recipe = _compiledRecipes[r];
                Fix64 net = plan.Want[recipe.OutputSlot] - Stock(s, recipe.OutputSlot);
                Fix64 output = OutputQuantity(s, recipe);
                if (net <= Fix64.Zero || output <= Fix64.Zero) continue;
                // A good with several producers is planned on the first that is available; the others top it up next season.
                if (FirstProducer(s, recipe.OutputSlot, available) != r) continue;
                Fix64 batches = MinBatchesForNet(net, output, maxBatches[r]);
                if (batches <= Fix64.Zero) continue;
                plan.Batches[r] = batches;
                for (int i = 0; i < recipe.InputSlots.Length; i++)
                    next[PreferredSlot(s, recipe.InputSlots[i], batches * InputQuantity(s, recipe, i))] += batches * InputQuantity(s, recipe, i);
            }
            bool same = true;
            for (int k = 0; k < next.Length; k++) if (next[k] != plan.Want[k]) { same = false; break; }
            Array.Copy(next, plan.Want, next.Length);
            if (same) break;
        }
    }

    /// <summary>
    /// Caps a recipe's net demand by its physically feasible batches before dividing. Tiny positive recipe
    /// outputs can make <c>net / output</c> exceed Fix64 even though the feasible batch count is bounded.
    /// </summary>
    private static Fix64 MinBatchesForNet(Fix64 net, Fix64 output, Fix64 maxBatches)
    {
        if (net <= Fix64.Zero || output <= Fix64.Zero || maxBatches <= Fix64.Zero) return Fix64.Zero;

        Int128 maxOutputRaw = ((Int128)output.Raw * maxBatches.Raw) >> Fix64.FractionalBits;
        if (maxOutputRaw < net.Raw) return maxBatches;

        // Clamp the raw quotient before converting it to Fix64. A very small positive output can make
        // net/output exceed Fix64's representable range even though the feasible recipe batches are bounded.
        Int128 batchesRaw = ((Int128)net.Raw << Fix64.FractionalBits) / output.Raw;
        if (batchesRaw >= maxBatches.Raw) return maxBatches;
        return Fix64.FromRaw(checked((long)batchesRaw));
    }

    private static readonly Fix64 Plenty = Fix64.FromInt(100_000);

    /// <summary>
    /// The most batches each recipe could run this season (a forward pass in run order): its inputs are what is in stock,
    /// what earlier recipes could make, and, without limit, ores the settlement can dig, standing wood for charcoal, ochre
    /// and quarried blocks. The plan never reserves labor for a recipe its inputs cannot feed.
    /// </summary>
    private Fix64[] FeasibleBatches(SettlementState s, bool[] available, bool[]? blockedOres = null)
    {
        var potential = new Fix64[PlanSlots];
        for (int slot = 0; slot < PlanSlots; slot++) potential[slot] = Stock(s, slot);
        MetalState m = s.Metal!;
        int civ = s.Civilization;
        foreach (MetalGood ore in new[] { MetalGood.CopperOre, MetalGood.ArsenicalOre, MetalGood.TinOre, MetalGood.IronOre, MetalGood.Gold, MetalGood.Salt })
            if (CanDig(s, ore)) potential[MetalSlot(ore)] = Plenty;
        // A deposit the planner may open a camp on, or a sister that digs it, counts too: the want is what opens the camp.
        if ((m.Access & (SourceCopper | AccessCopper)) != 0) potential[MetalSlot(MetalGood.CopperOre)] = Plenty;
        if ((m.Access & (SourceArsenic | AccessArsenic)) != 0) potential[MetalSlot(MetalGood.ArsenicalOre)] = Plenty;
        if ((m.Access & (SourceTin | AccessTin)) != 0) potential[MetalSlot(MetalGood.TinOre)] = Plenty;
        if (IronChain && (m.Access & (SourceIron | AccessIron)) != 0) potential[MetalSlot(MetalGood.IronOre)] = Plenty; // own or shared hub supply
        if (ModernOilCanBeProduced(s)) potential[ModernSlot(ModernGood.Crude)] = Plenty;
        if (ModernBauxiteDepositInReach(s)) potential[ModernSlot(ModernGood.Bauxite)] = Plenty;
        if (ModernChain && Done(civ, "CER-14") && ModernTransistorInputsWanted(s) && ModernSilicaStoneAvailable(s) > Fix64.Zero)
            potential[(int)Good.Stone] = Plenty;
        if (ModernChain && ModernGlassStoneNeed(s) > Fix64.Zero && ModernGlassStoneInReach(s))
            potential[(int)Good.Stone] = Plenty;
        if (blockedOres is not null)
            for (int slot = 0; slot < PlanSlots; slot++)
                if (blockedOres[slot]) potential[slot] = Stock(s, slot);
        if (Done(civ, "MIN-01") && HasResourceInRange(s, _ochreStock)) potential[MetalSlot(MetalGood.Ochre)] = Plenty;
        if (Done(civ, "MIN-03"))
        {
            Fix64 quarryable = Stock(s, MetalSlot(MetalGood.Block));
            foreach (int tile in RangeTiles(s.SiteTile)) quarryable += _stoneStock[tile];
            potential[MetalSlot(MetalGood.Block)] = Fix64.Min(Plenty, quarryable);
        }
        if (FiefChain)
            foreach (FiefGood ore in new[] { FiefGood.Saltpeter, FiefGood.Sulfur })
                if (BestRangeFiefDeposit(s, ore, out _) >= 0 || HasFiefOreCamp(s, ore) || HasFiefDepositInReach(s, ore))
                    potential[FiefSlot(ore)] = Plenty;
        if (DiscoveryChain && CoalObtainable(s)) potential[DiscoverySlot(DiscoveryGood.Coal)] = Plenty;
        var result = new Fix64[_compiledRecipes.Length];
        for (int r = 0; r < _compiledRecipes.Length; r++)
        {
            if (!available[r]) continue;
            CompiledRecipe recipe = _compiledRecipes[r];
            Fix64 batches = Plenty;
            for (int i = 0; i < recipe.InputSlots.Length; i++)
            {
                Fix64 have = Fix64.Zero;
                foreach (int slot in recipe.InputSlots[i])
                    have += recipe.IsCharcoal && slot == (int)Good.Wood ? Plenty : potential[slot];
                Fix64 q = InputQuantity(s, recipe, i);
                if (q > Fix64.Zero) batches = Fix64.Min(batches, Fix64.Min(Plenty, have) / q);
            }
            result[r] = batches;
            potential[recipe.OutputSlot] = Fix64.Min(Plenty, potential[recipe.OutputSlot] + batches * OutputQuantity(s, recipe));
        }
        _ = m;
        return result;
    }

    /// <summary>Ore slots wanted beyond the stock that the settlement cannot obtain this season; null when none.</summary>
    private bool[]? BlockedOreSlots(SettlementState s, MetalState m, MetalPlan plan)
    {
        bool[]? blocked = null;
        foreach (MetalGood ore in new[] { MetalGood.CopperOre, MetalGood.ArsenicalOre, MetalGood.TinOre })
        {
            int slot = MetalSlot(ore);
            if (plan.Want[slot] <= m.Goods[(int)ore] || CanObtainOre(s, ore)) continue;
            blocked ??= new bool[PlanSlots];
            blocked[slot] = true;
        }
        return blocked;
    }

    /// <summary>Whether ore can come this season: stored or shared stock, a deposit dug at a positive rate (a deep one needs its MineHead), or an own-land deposit a camp could open at a positive rate.</summary>
    private bool CanObtainOre(SettlementState s, MetalGood ore)
    {
        MetalState m = s.Metal!;
        if (ore == MetalGood.IronOre && (m.Access & AccessIron) != 0) return true;
        byte stored = ore switch { MetalGood.CopperOre => AccessCopper, MetalGood.ArsenicalOre => AccessArsenic, _ => AccessTin };
        if ((m.Access & stored) != 0) return true;
        int civ = s.Civilization;
        foreach (int tile in RangeTiles(s.SiteTile))
            if (OreGood(_world.Deposit(tile).Kind) == ore && IsLocalMetalDepositWorkable(civ, tile, HasMineHead(s, tile))) return true;
        foreach (MiningCampState camp in _camps)
            if (camp.Parent == s.Id && OreGood(_world.Deposit(camp.Tile).Kind) == ore && IsLocalMetalDepositWorkable(civ, camp.Tile, camp.MineHead)) return true;
        foreach (int tile in ReachTiles(s.SiteTile, MiningReachForOre(civ, s.SiteTile, ore)))
            if (OreGood(_world.Deposit(tile).Kind) == ore && CanUseMetalDepositFromCampReach(civ, tile, ore) &&
                IsLocalMetalDepositWorkable(civ, tile, false)) return true;
        return false;
    }

    private bool CanUseMetalDepositFromCampReach(int civ, int tile, MetalGood ore)
    {
        if (IsRivalTile(civ, tile)) return false;
        return IsOwnTile(civ, tile) || FiefChain && ore == MetalGood.ArsenicalOre;
    }

    private int MiningReachForOre(int civ, int site, MetalGood ore)
    {
        int reach = MiningReach(civ, site);
        return FiefChain && ore == MetalGood.ArsenicalOre ? Math.Max(reach, FiefArsenicalReach) : reach;
    }

    /// <summary>Whether the settlement can dig an ore this season: a workable deposit in range or one of its camps on it.</summary>
    private bool CanDig(SettlementState s, MetalGood ore)
    {
        int civ = s.Civilization;
        foreach (int tile in RangeTiles(s.SiteTile))
            if (OreGood(_world.Deposit(tile).Kind) == ore && _ore[tile] > Fix64.Zero &&
                DepositWorkable(civ, tile) && !IsRivalTile(civ, tile) && MineRate(civ, tile, HasMineHead(s, tile), out _) > Fix64.Zero)
                return true;
        foreach (MiningCampState camp in _camps)
            if (camp.Parent == s.Id && OreGood(_world.Deposit(camp.Tile).Kind) == ore && _ore[camp.Tile] > Fix64.Zero &&
                DepositWorkable(civ, camp.Tile) && !IsRivalTile(civ, camp.Tile) && MineRate(civ, camp.Tile, camp.MineHead, out _) > Fix64.Zero)
                return true;
        return false;
    }

    private int FirstProducer(SettlementState s, int slot, bool[] available)
    {
        for (int r = 0; r < _compiledRecipes.Length; r++)
            if (available[r] && _compiledRecipes[r].OutputSlot == slot) return r;
        return -1;
    }

    /// <summary>An "A|B" input is planned on the first alternative that covers it, else on the first.</summary>
    private static int PreferredSlot(SettlementState s, int[] slots, Fix64 need)
    {
        foreach (int slot in slots) if (Stock(s, slot) >= need) return slot;
        return slots[0];
    }

    private Fix64 MiningLaborNeed(SettlementState s, MetalPlan plan)
    {
        Fix64 labor = Fix64.Zero;
        int civ = s.Civilization;
        for (int g = 0; g < (int)MetalGood.Count; g++)
        {
            Fix64 net = plan.Want[MetalSlot((MetalGood)g)] - s.Metal!.Goods[g];
            if (net <= Fix64.Zero) continue;
            int tile = BestRangeDeposit(s, (MetalGood)g, out Fix64 rate);
            if (tile < 0 || rate <= Fix64.Zero) continue;
            labor += Fix64.Min(net, _ore[tile]) / (rate * UnskilledMiner);
        }
        if (ModernChain)
        {
            Fix64 net = plan.Want[ModernSlot(ModernGood.Bauxite)] - ModernStock(s, ModernGood.Bauxite);
            if (net > Fix64.Zero)
            {
                int tile = BestModernBauxiteDeposit(s, out Fix64 rate);
                if (tile >= 0 && rate > Fix64.Zero) labor += Fix64.Min(net, _ore[tile]) / (rate * UnskilledMiner);
            }
        }
        if (FiefChain)
            foreach (FiefGood ore in new[] { FiefGood.Saltpeter, FiefGood.Sulfur })
            {
                Fix64 net = plan.Want[FiefSlot(ore)] - Stock(s, FiefSlot(ore));
                if (net <= Fix64.Zero) continue;
                int tile = BestRangeFiefDeposit(s, ore, out Fix64 rate);
                if (tile >= 0 && rate > Fix64.Zero) labor += Fix64.Min(net, _ore[tile]) / (rate * UnskilledMiner);
            }
        _ = civ;
        return labor;
    }

    private int BestRangeDeposit(SettlementState s, MetalGood good, out Fix64 rate)
    {
        rate = Fix64.Zero;
        int best = -1;
        int civ = s.Civilization;
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            WorldDeposit d = _world.Deposit(tile);
            if (OreGood(d.Kind) != good || !DepositWorkable(civ, tile) || IsRivalTile(civ, tile)) continue;
            Fix64 r = MineRate(civ, tile, HasMineHead(s, tile), out _);
            if (r <= Fix64.Zero) continue;
            if (best < 0 || r > rate) { best = tile; rate = r; }
        }
        return best;
    }

    private int BestRangeFiefDeposit(SettlementState s, FiefGood good, out Fix64 rate)
    {
        rate = Fix64.Zero;
        int best = -1;
        if (!FiefChain) return best;
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            if (FiefOreGood(_world.Deposit(tile).Kind) != good || !DepositWorkable(s.Civilization, tile) || IsRivalTile(s.Civilization, tile)) continue;
            Fix64 candidateRate = MineRate(s.Civilization, tile, false, out _);
            if (candidateRate > rate) { rate = candidateRate; best = tile; }
        }
        return best;
    }

    private bool HasFiefOreCamp(SettlementState s, FiefGood good)
    {
        if (!FiefChain) return false;
        foreach (MiningCampState camp in _camps)
            if (camp.Parent == s.Id && FiefOreGood(_world.Deposit(camp.Tile).Kind) == good && DepositWorkable(s.Civilization, camp.Tile)) return true;
        return false;
    }

    private bool HasFiefDepositInReach(SettlementState s, FiefGood good)
    {
        if (!FiefChain) return false;
        foreach (int tile in ReachTiles(s.SiteTile, FiefOreReach(s)))
            if (FiefOreGood(_world.Deposit(tile).Kind) == good && DepositWorkable(s.Civilization, tile) && IsOwnTile(s.Civilization, tile) && !IsRivalTile(s.Civilization, tile)) return true;
        return false;
    }

    private Fix64 DigFiefOre(SettlementState s, int tile, FiefGood good, Fix64 rate, Fix64 productive, Fix64 want)
    {
        if (!FiefChain || FiefOreGood(_world.Deposit(tile).Kind) != good) return Fix64.Zero;
        Fix64 dug = Fix64.Min(want, Fix64.Min(_ore[tile], productive * rate));
        if (dug > Fix64.Zero)
        {
            _ore[tile] -= dug;
            MarkModernOpenPitScar(s.Civilization, tile);
            EmitModernMinePollution(s, tile, dug);
            AddStock(s, FiefSlot(good), dug);
        }
        return dug;
    }

    /// <summary>Chooses the metal structure to build next (forge, kiln, smelter, mine head) and returns its remaining labor.</summary>
    private Fix64 PlanMetalBuild(SettlementState s, MetalState m, MetalPlan plan)
    {
        int civ = s.Civilization;
        if (m.BuildKind != MetalBuild.None && !MaterialsObtainable(s, m.BuildKind))
        {
            m.BuildKind = MetalBuild.None; m.BuildTile = -1; m.BuildProgress = Fix64.Zero;
            s.Stores[(int)Good.Clay] += m.SiteClay; s.Stores[(int)Good.Stone] += m.SiteStone;
            m.SiteClay = Fix64.Zero; m.SiteStone = Fix64.Zero;
        }
        if (m.BuildKind == MetalBuild.None)
        {
            bool ironHubNeedsChain = IronChain && Done(civ, "MET-09") && IronFuelHubFor(s).Id == s.Id &&
                (IronKitsLacking(s) > 0 || SisterKitDeficit(s) > Fix64.Zero);
            bool smelting = plan.Want[MetalSlot(MetalGood.CopperOre)] > Fix64.Zero || plan.Want[MetalSlot(MetalGood.ArsenicalOre)] > Fix64.Zero ||
                            plan.Want[MetalSlot(MetalGood.TinOre)] > Fix64.Zero || plan.Want[MetalSlot(MetalGood.Copper)] > Fix64.Zero ||
                            plan.Want[MetalSlot(MetalGood.Bronze)] > Fix64.Zero || plan.Want[MetalSlot(MetalGood.ArsenicalBronze)] > Fix64.Zero ||
                            plan.Tier != 0 || ironHubNeedsChain && m.Forges > 0; // Iron hubs need a bloomery even without a local Bronze tier
            bool casting = plan.Tier != 0 || plan.Terminal[MetalSlot(MetalGood.Arms1)] > Fix64.Zero || ironHubNeedsChain;
            // Every settlement that can cast builds its own forge, then a furnace (docs/MVP/23 §7.3: the chain is per settlement).
            bool mayBuildForge = !IronFuelHubsEnabled(civ) || !Done(civ, "MET-09") || IronFuelHubFor(s).Id == s.Id;
            if (Done(civ, "MET-03") && m.Forges == 0 && casting && mayBuildForge && MaterialsObtainable(s, MetalBuild.Forge)) m.BuildKind = MetalBuild.Forge;
            else if (smelting && m.Forges > 0 && s.Structures[(int)Structure.Kiln] == 0 && m.Smelters == 0 && CanBuild(civ, Structure.Kiln) &&
                     MaterialsObtainable(s, MetalBuild.Kiln)) m.BuildKind = MetalBuild.Kiln;
            else if (smelting && m.Forges > 0 && Done(civ, "FIR-09") && m.Smelters == 0 && MaterialsObtainable(s, MetalBuild.Smelter)) m.BuildKind = MetalBuild.Smelter;
            else if (Done(civ, "MIN-04"))
            {
                for (int g = 0; g < (int)MetalGood.Count && m.BuildKind == MetalBuild.None; g++)
                {
                    if (plan.Want[MetalSlot((MetalGood)g)] <= m.Goods[g]) continue;
                    foreach (int tile in RangeTiles(s.SiteTile))
                    {
                        WorldDeposit d = _world.Deposit(tile);
                        if (OreGood(d.Kind) != (MetalGood)g || m.MineHeads.Contains(tile) || !DepositWorkable(civ, tile) || IsRivalTile(civ, tile)) continue;
                        m.BuildKind = MetalBuild.MineHead;
                        m.BuildTile = tile;
                        break;
                    }
                }
            }
        }
        if (m.BuildKind == MetalBuild.None) return Fix64.Zero;
        return Fix64.Max(Fix64.Zero, MetalBuildLabor(m.BuildKind) - m.BuildProgress) + MaterialLabor(s, m.BuildKind);
    }

    private bool SisterHasForge(SettlementState s)
    {
        int reach = ShareReach(s.Civilization);
        if (reach < 0) return false;
        foreach (SettlementState o in _settlements)
            if (o != s && o.Civilization == s.Civilization && !IsFreeFolk(o) && !IsFreeFolk(s) && o.Metal is { } om && (om.Forges > 0 || om.BuildKind == MetalBuild.Forge) &&
                Population(o.Id) > 0 && HexGrid.Distance(o.SiteTile, s.SiteTile, _world.Width) <= reach) return true;
        return false;
    }

    private static (int Clay, int Stone) MetalBuildMaterials(MetalBuild kind) => kind switch
    {
        MetalBuild.Forge => (2, 2),
        MetalBuild.Kiln => (3, 2),
        MetalBuild.Smelter => (4, 3),
        _ => (0, 0),
    };

    /// <summary>Clay per work-season: from a clay deposit in range (4.5 L), else at a riverbank, lake shore or wetland edge (1.5 L), else subsoil (0.75 L), candidate input-flow fit.</summary>
    private Fix64 ClayRate(SettlementState s, out bool deposit)
    {
        deposit = false;
        foreach (int tile in RangeTiles(s.SiteTile))
            if (_clayStock[tile] > Fix64.Zero) { deposit = true; return Fix64.Parse("4.5"); }
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            WorldEconomyTile t = _world.Tile(tile);
            if (t.River || t.Lake || (Biome)t.BiomeId == Biome.Wetland) return Fix64.Parse("1.5");
        }
        // Anywhere else a little clay for moulds and furnace linings can be dug from subsoil, slowly (a WP6 decision:
        // without it most E3 settlements could never build a forge, docs/MVP/07d "WP6 live results").
        return Fix64.Parse("0.75");
    }

    /// <summary>Whether a metal structure's clay and stone can be had: in stores, dug in range, or sent by a sister settlement.</summary>
    private bool MaterialsObtainable(SettlementState s, MetalBuild kind)
    {
        (int clay, int stone) = MetalBuildMaterials(kind);
        if (kind == MetalBuild.MineHead) return TakeWood(s, s.SiteTile, MineHeadWood, commit: false) >= MineHeadWood;
        Fix64 stoneInRange = s.Stores[(int)Good.Stone];
        foreach (int tile in RangeTiles(s.SiteTile)) stoneInRange += _stoneStock[tile];
        if (stoneInRange + s.Metal!.SiteStone < Fix64.FromInt(stone)) return false;
        if (kind == MetalBuild.Smelter && s.Stores[(int)Good.Leather] + s.Stores[(int)Good.Hide] < Fix64.FromInt(2)) return false;
        return s.Stores[(int)Good.Clay] + s.Metal!.SiteClay >= Fix64.FromInt(clay) || ClayRate(s, out _) > Fix64.Zero || SisterClay(s, Fix64.FromInt(clay)) >= 0;
    }

    /// <summary>The index of a sister settlement within the sharing reach that can spare <paramref name="need"/> clay, or -1.</summary>
    private int SisterClay(SettlementState s, Fix64 need)
    {
        int reach = ShareReach(s.Civilization);
        if (reach < 0) return -1;
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState o = _settlements[i];
            if (o == s || o.Civilization != s.Civilization || IsFreeFolk(o) || IsFreeFolk(s) || HexGrid.Distance(o.SiteTile, s.SiteTile, _world.Width) > reach) continue;
            if (o.Stores[(int)Good.Clay] >= need + Fix64.FromInt(3)) return i;
        }
        return -1;
    }

    private Fix64 MaterialLabor(SettlementState s, MetalBuild kind)
    {
        (int clay, int stone) = MetalBuildMaterials(kind);
        MetalState m = s.Metal!;
        Fix64 labor = Fix64.Zero;
        Fix64 missingClay = Fix64.Max(Fix64.Zero, Fix64.FromInt(clay) - m.SiteClay - s.Stores[(int)Good.Clay]);
        Fix64 missingStone = Fix64.Max(Fix64.Zero, Fix64.FromInt(stone) - m.SiteStone - s.Stores[(int)Good.Stone]);
        Fix64 clayRate = ClayRate(s, out _);
        if (missingClay > Fix64.Zero && clayRate > Fix64.Zero) labor += missingClay / clayRate;
        labor += missingStone;
        return labor;
    }

    /// <summary>
    /// Brings a metal structure's clay and stone to the site (from the stores, a sister settlement, or dug in range with the
    /// builders' labor); returns the labor left for building. Site materials are out of the stores, so mudbrick-making
    /// cannot eat them.
    /// </summary>
    private Fix64 GatherForBuild(SettlementState s, MetalBuild kind, Fix64 labor)
    {
        MetalState m = s.Metal!;
        (int clay, int stone) = MetalBuildMaterials(kind);
        Fix64 missingClay = Fix64.Max(Fix64.Zero, Fix64.FromInt(clay) - m.SiteClay);
        Fix64 fromStores = Fix64.Min(missingClay, s.Stores[(int)Good.Clay]);
        s.Stores[(int)Good.Clay] -= fromStores; m.SiteClay += fromStores; missingClay -= fromStores;
        if (missingClay > Fix64.Zero && SisterClay(s, missingClay) is int sister and >= 0)
        {
            _settlements[sister].Stores[(int)Good.Clay] -= missingClay;
            m.SiteClay += missingClay;
            missingClay = Fix64.Zero;
        }
        if (missingClay > Fix64.Zero && labor > Fix64.Zero)
        {
            Fix64 rate = ClayRate(s, out bool deposit);
            if (rate > Fix64.Zero)
            {
                Fix64 got = Fix64.Min(missingClay, labor * rate);
                if (deposit)
                {
                    Fix64 left = got;
                    foreach (int tile in RangeTiles(s.SiteTile))
                    {
                        Fix64 take = Fix64.Min(left, _clayStock[tile]);
                        _clayStock[tile] -= take;
                        left -= take;
                        if (left <= Fix64.Zero) break;
                    }
                    got -= left;
                }
                m.SiteClay += got;
                labor -= got / rate;
            }
        }
        Fix64 missingStone = Fix64.Max(Fix64.Zero, Fix64.FromInt(stone) - m.SiteStone);
        Fix64 stoneStores = Fix64.Min(missingStone, s.Stores[(int)Good.Stone]);
        s.Stores[(int)Good.Stone] -= stoneStores; m.SiteStone += stoneStores; missingStone -= stoneStores;
        if (missingStone > Fix64.Zero && labor > Fix64.Zero)
        {
            Fix64 want = Fix64.Min(missingStone, labor);
            Fix64 left = want;
            foreach (int tile in RangeTiles(s.SiteTile))
            {
                Fix64 take = Fix64.Min(left, _stoneStock[tile]);
                _stoneStock[tile] -= take;
                left -= take;
                if (left <= Fix64.Zero) break;
            }
            m.SiteStone += want - left;
            labor -= want - left;
        }
        return Fix64.Max(Fix64.Zero, labor);
    }

    private static Fix64 MetalBuildLabor(MetalBuild kind) => kind switch
    {
        MetalBuild.Forge => Fix64.FromInt(2),
        MetalBuild.Kiln => Fix64.FromInt(2),
        MetalBuild.Smelter => Fix64.FromInt(3),
        MetalBuild.MineHead => Fix64.FromInt(4),
        _ => Fix64.Zero,
    };

    private bool TryPayMetalBuild(SettlementState s, MetalBuild kind)
    {
        MetalState m = s.Metal!;
        Fix64[] st = s.Stores;
        (int clay, int stone) = MetalBuildMaterials(kind);
        if (m.SiteClay < Fix64.FromInt(clay) || m.SiteStone < Fix64.FromInt(stone)) return false;
        int leather = (int)Good.Leather, hide = (int)Good.Hide;
        if (kind == MetalBuild.Smelter)
        {
            if (st[leather] + st[hide] < Fix64.FromInt(2)) return false;
            Fix64 fromLeather = Fix64.Min(st[leather], Fix64.FromInt(2));
            st[leather] -= fromLeather; st[hide] -= Fix64.FromInt(2) - fromLeather;
        }
        if (kind == MetalBuild.MineHead && TakeWood(s, s.SiteTile, MineHeadWood, commit: false) < MineHeadWood) return false;
        if (kind == MetalBuild.MineHead) TakeWood(s, s.SiteTile, MineHeadWood, commit: true);
        // Leftover site materials go back to the stores.
        st[(int)Good.Clay] += m.SiteClay - Fix64.FromInt(clay);
        st[(int)Good.Stone] += m.SiteStone - Fix64.FromInt(stone);
        m.SiteClay = Fix64.Zero;
        m.SiteStone = Fix64.Zero;
        return true;
    }

    // ---- assignment ---------------------------------------------------------------------------------

    /// <summary>Gives a figure metal work in the plan's bucket order: building, mining, charcoal, smelting and casting.</summary>
    private void AssignMetalWork(FigureState figure, int index, Fix64 amount, MetalPlan plan, Fix64[] toolWork)
    {
        while (amount > Fix64.Zero)
        {
            Fix64 part;
            if (plan.BuildAssigned < plan.BuildNeed)
            {
                part = Fix64.Min(amount, plan.BuildNeed - plan.BuildAssigned);
                Assign(figure, EconomyJob.Build, part);
                if (figure.Task == 0) figure.Task = MetalTask.Build;
                plan.BuildAssigned += part;
            }
            else if (plan.IronBuildAssigned < plan.IronBuildNeed)
            {
                part = Fix64.Min(amount, plan.IronBuildNeed - plan.IronBuildAssigned);
                Assign(figure, EconomyJob.Build, part);
                if (figure.Task == 0) figure.Task = MetalTask.Build;
                plan.IronBuildAssigned += part;
            }
            else if (plan.MineAssigned < plan.MineNeed)
            {
                part = Fix64.Min(amount, plan.MineNeed - plan.MineAssigned);
                Assign(figure, EconomyJob.Gather, part);
                if (figure.Task == 0) figure.Task = MetalTask.Mine;
                plan.MineAssigned += part;
                plan.MineProductive += part * SkillMultiplier(figure, SkillFamily.Gather) * KitMod(figure, "mine");
                PracticeFigure(figure, SkillFamily.Gather, part);
            }
            else if (plan.CharcoalAssigned < plan.CharcoalNeed)
            {
                part = Fix64.Min(amount, plan.CharcoalNeed - plan.CharcoalAssigned);
                Assign(figure, EconomyJob.Chop, part);
                if (figure.Task == 0) figure.Task = MetalTask.Charcoal;
                plan.CharcoalAssigned += part;
            }
            else if (plan.SmeltAssigned < plan.SmeltNeed)
            {
                part = Fix64.Min(amount, plan.SmeltNeed - plan.SmeltAssigned);
                Assign(figure, EconomyJob.Craft, part);
                TraceWp7CraftAssignment(figure, part, "smelting");
                if (figure.Task == 0) figure.Task = MetalTask.Smelt;
                plan.SmeltAssigned += part;
            }
            else break;
            toolWork[index] += part;
            amount -= part;
        }
    }

    /// <summary>
    /// Completion-only transfer: when the settlement's first Forge (or first Kiln, with no Smelter) has every clay and stone
    /// secured and the normal assignments left less work than it still needs, the exact remainder moves from discretionary
    /// civic construction to that build. Both are adult Build work already counted in WorkThisSeason and toolWork, so nothing
    /// is added; housing, canals, Markets and Bakeries keep their labor. Returns the labor moved out of the civic assignment.
    /// </summary>
    private static Fix64 Block(MetalPlan plan, string reason)
    {
        plan.CivicTransferBlock = reason;
        return Fix64.Zero;
    }

    private Fix64 TransferCivicWorkToMetalCompletion(SettlementState s, MetalPlan plan, Fix64 civicAssigned,
        Fix64 civicCanals, Fix64 civicHousing)
    {
        if (!CivicToMetalCompletionEnabled || civicAssigned <= Fix64.Zero || s.Metal is not { } m || s.Civic is not { } c) return Fix64.Zero;
        bool firstFacility = m.BuildKind == MetalBuild.Forge || (m.BuildKind == MetalBuild.Kiln && m.Smelters == 0);
        if (!firstFacility) return Fix64.Zero;
        if (c.BuildKind is CivicBuild.Market or CivicBuild.Bakery) return Block(plan, $"civic-{c.BuildKind}");
        if (MaterialLabor(s, m.BuildKind) > Fix64.Zero) return Block(plan, "materials");
        Fix64 remaining = MetalBuildLabor(m.BuildKind) - m.BuildProgress - plan.BuildAssigned;
        if (remaining <= Fix64.Zero) return Fix64.Zero;
        if (plan.BuildAssigned + remaining > plan.BuildNeed) return Block(plan, "build-need");
        // WorkCivic multiplies the labor by the Corvée before filling the housing and canal pools; keep enough raw labor for both.
        Fix64 corvee = CorveeLaborMult(s);
        Fix64 protectedRaw = (CivicToMetalReleasesCanals ? Fix64.Zero : civicCanals) + (CivicToMetalReleasesHousing ? Fix64.Zero : civicHousing);
        Fix64 protectedLabor = corvee > Fix64.Zero ? protectedRaw / corvee : protectedRaw;
        Fix64 discretionary = civicAssigned - Fix64.Min(civicAssigned, protectedLabor);
        if (remaining > discretionary)
            return Block(plan, !B12CensusTraceEnabled ? "civic-surplus" : $"civic-surplus need={remaining.ToDoubleForDisplay():F2} civic={civicAssigned.ToDoubleForDisplay():F2} housing={civicHousing.ToDoubleForDisplay():F2} canals={civicCanals.ToDoubleForDisplay():F2} kind={c.BuildKind}");
        plan.BuildAssigned += remaining;
        plan.CivicBuildTransfer = remaining;
        CivicToMetalTransferred += remaining;
        return remaining;
    }

    private static Fix64 Unassigned(MetalPlan plan)
        => plan.BuildNeed - plan.BuildAssigned + plan.MineNeed - plan.MineAssigned + plan.CharcoalNeed - plan.CharcoalAssigned +
           plan.SmeltNeed - plan.SmeltAssigned;

    private void PracticeFigure(FigureState figure, SkillFamily family, Fix64 work)
    {
        int column = (int)family;
        int level = figure.SkillLevels[column];
        if (level >= MaxSkillLevel || work <= Fix64.Zero) return;
        Fix64 progress = figure.SkillPractice[column] + SkillSpreadWork(figure, work);
        while (level < MaxSkillLevel)
        {
            Fix64 threshold = level < 6 ? SkillWorkPerLevel : VeteranSkillWorkPerLevel;
            if (progress < threshold) break;
            progress -= threshold;
            level++;
        }
        figure.SkillLevels[column] = (byte)level;
        figure.SkillPractice[column] = level == MaxSkillLevel ? Fix64.Zero : progress;
    }

    // ---- the season's work ---------------------------------------------------------------------------

    private void RunMetal(SettlementState s, MetalPlan plan, Fix64 craftLeft, Fix64[] toolWork, int season)
    {
        MetalState m = s.Metal!;
        int civ = s.Civilization;
        SupplyFromHerds(s, m);
        if (ModernChain) PumpModernOil(s, plan);

        // 1. The metal structure under construction.
        Fix64 spare = Fix64.Zero;
        if (m.BuildKind != MetalBuild.None)
        {
            m.BuildProgress += GatherForBuild(s, m.BuildKind, plan.BuildAssigned);
            if (m.BuildProgress >= MetalBuildLabor(m.BuildKind) && TryPayMetalBuild(s, m.BuildKind))
            {
                MetalBuild completedBuild = m.BuildKind;
                spare += m.BuildProgress - MetalBuildLabor(m.BuildKind);
                switch (m.BuildKind)
                {
                    case MetalBuild.Forge: m.Forges++; break;
                    case MetalBuild.Smelter: m.Smelters++; break;
                    case MetalBuild.Kiln: s.Structures[(int)Structure.Kiln]++; break;
                    case MetalBuild.MineHead: if (m.BuildTile >= 0 && !m.MineHeads.Contains(m.BuildTile)) m.MineHeads.Add(m.BuildTile); break;
                }
                if (completedBuild is MetalBuild.Forge or MetalBuild.Smelter or MetalBuild.MineHead)
                    InvalidateIronOreSupplierAssignments();
                m.BuildKind = MetalBuild.None;
                m.BuildTile = -1;
                m.BuildProgress = Fix64.Zero;
            }
        }
        spare += RunIronBuild(s, m, plan);

        // SOC-08: full-time Miners, Smiths and Potters in Towns and Cities work 30% faster (docs/MVP/22 §8.5).
        Fix64 specialist = s.Civic is { Tier: >= 1 } && Done(civ, "SOC-08") ? _civic.SpecialistRate : Fix64.One;
        // 2. Mining in range (a settlement job): the miners' work is shared among the wanted ores in proportion to the
        // labor each needs, then what one ore leaves goes to the next in the fixed good order.
        Fix64 productive = plan.MineProductive * specialist;
        var oreNeed = new Fix64[(int)MetalGood.Count];
        Fix64 needSum = Fix64.Zero;
        for (int g = 0; g < (int)MetalGood.Count; g++)
        {
            Fix64 net = plan.Want[MetalSlot((MetalGood)g)] - m.Goods[g];
            if (net <= Fix64.Zero || BestRangeDeposit(s, (MetalGood)g, out Fix64 rate) < 0 || rate <= Fix64.Zero) continue;
            oreNeed[g] = net / rate;
            needSum += oreNeed[g];
        }
        for (int round = 0; round < 2 && productive > Epsilon && needSum > Fix64.Zero; round++)
        {
            Fix64 pool = productive;
            for (int g = 0; g < (int)MetalGood.Count && productive > Epsilon; g++)
            {
                if (oreNeed[g] <= Fix64.Zero) continue;
                Fix64 share = round == 0 ? Fix64.Min(productive, pool * oreNeed[g] / needSum) : productive;
                Fix64 net = plan.Want[MetalSlot((MetalGood)g)] - m.Goods[g];
                // Each pass empties a deposit, meets the want or spends the work; a few passes cover several deposits of one ore.
                for (int pass = 0; pass < 4 && net > Epsilon && share > Epsilon; pass++)
                {
                    int tile = BestRangeDeposit(s, (MetalGood)g, out Fix64 rate);
                    if (tile < 0) break;
                    Fix64 dug = Dig(s, tile, rate, share, net, HasMineHead(s, tile));
                    if (dug <= Epsilon) break;
                    Fix64 used = Fix64.Min(share, dug / rate);
                    share -= used;
                    productive = Fix64.Max(Fix64.Zero, productive - used);
                    net -= dug;
                }
            }
        }
        if (FiefChain)
            foreach (FiefGood ore in new[] { FiefGood.Saltpeter, FiefGood.Sulfur })
            {
                Fix64 net = plan.Want[FiefSlot(ore)] - Stock(s, FiefSlot(ore));
                int tile = BestRangeFiefDeposit(s, ore, out Fix64 rate);
                if (tile < 0 || rate <= Fix64.Zero || net <= Epsilon || productive <= Epsilon) continue;
                Fix64 dug = DigFiefOre(s, tile, ore, rate, productive, net);
                productive = Fix64.Max(Fix64.Zero, productive - dug / rate);
            }
        if (ModernChain)
        {
            Fix64 net = plan.Want[ModernSlot(ModernGood.Bauxite)] - ModernStock(s, ModernGood.Bauxite);
            for (int pass = 0; pass < 4 && net > Epsilon && productive > Epsilon; pass++)
            {
                int tile = BestModernBauxiteDeposit(s, out Fix64 rate);
                if (tile < 0 || rate <= Fix64.Zero) break;
                Fix64 dug = DigModernBauxite(s, tile, rate, productive, net);
                if (dug <= Epsilon) break;
                productive = Fix64.Max(Fix64.Zero, productive - dug / rate);
                net -= dug;
            }
        }
        if (plan.MineAssigned > Fix64.Zero && plan.MineProductive > Fix64.Zero)
            spare += plan.MineAssigned * productive / (plan.MineProductive * specialist);


        // 4. The craft step: every recipe in ascending order, then id, each limited by its scarcest input.
        Fix64 metalPool = (plan.CharcoalAssigned + plan.SmeltAssigned) * specialist + spare;
        bool arsenic = false;
        bool fuelShort = false;
        bool traceSettlement = MetalDebug is not null &&
            (MetalDebugSettlementId < 0 || s.Id == MetalDebugSettlementId) &&
            season >= MetalDebugSeasonFrom && season <= MetalDebugSeasonThrough;
        if (traceSettlement)
        {
            Fix64 rangeStone = Fix64.Zero;
            foreach (int tile in RangeTiles(s.SiteTile)) rangeStone += _stoneStock[tile];
            Fix64 dressPlan = Fix64.Zero;
            for (int r = 0; r < _compiledRecipes.Length; r++)
                if (_compiledRecipes[r].Def.Id == "dress_stone") { dressPlan = plan.Batches[r]; break; }
            var ironPlan = new System.Text.StringBuilder();
            for (int r = 0; r < _compiledRecipes.Length; r++)
            {
                CompiledRecipe recipe = _compiledRecipes[r];
                if (recipe.OutputSlot < IronSlotBase) continue;
                if (ironPlan.Length > 0) ironPlan.Append(' ');
                ironPlan.Append(recipe.Def.Id).Append('=').Append(plan.Batches[r].ToDoubleForDisplay().ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            }
            RefreshModernTransistorTarget(civ);
            string modernTransistorState = ModernChain
                ? $" modernElectronics(receiver={_modernTransistorReceiverSettlement[civ]},producer={_modernTransistorProducerSettlement[civ]},wanted={ModernTransistorInputsWanted(s)},feedstone={ModernSilicaStoneInReach(s)},grid={s.ModernGridCoverage.ToDoubleForDisplay():F4},factory={FactoryCoverage(s).ToDoubleForDisplay():F4},remaining={ModernTransistorNeedRemaining(civ).ToDoubleForDisplay():F2},silicon={ModernStock(s, ModernGood.Silicon).ToDoubleForDisplay():F2},stone={Stock(s, (int)Good.Stone).ToDoubleForDisplay():F2},siliconWant={plan.Want[ModernSlot(ModernGood.Silicon)].ToDoubleForDisplay():F2})"
                : string.Empty;
            MetalDebug!.AppendLine($"s{s.Id} civ{civ} season{season} foodSec {F(s.FoodSecurity)} craftLeft {craftLeft.ToDoubleForDisplay():F2} assemblyNeed {F(plan.MilitaryAssemblyNeed)} assemblyReserved {F(plan.MilitaryAssemblyReserved)} toolsBefore {F(plan.CraftWorkBeforeTools)} toolsAfter {F(plan.CraftWorkAfterTools)} metalPool {metalPool.ToDoubleForDisplay():F2} rangeStone {rangeStone.ToDoubleForDisplay():F1} block {m.Goods[(int)MetalGood.Block].ToDoubleForDisplay():F1} ashlar {m.Goods[(int)MetalGood.Ashlar].ToDoubleForDisplay():F1} dressPlan {dressPlan.ToDoubleForDisplay():F2} " +
                $"work={plan.TotalWork.ToDoubleForDisplay():F2} pushCap={plan.PushCap.ToDoubleForDisplay():F2} kitCapMargin={plan.IronKitCapMarginApplied} chainPrimary={plan.PrimaryChain.ToDoubleForDisplay():F2}x{plan.PrimaryScale.ToDoubleForDisplay():F2} chainSecondary={plan.SecondaryChain.ToDoubleForDisplay():F2}x{plan.SecondaryScale.ToDoubleForDisplay():F2} assigned(mine/char/smelt)={plan.MineAssigned.ToDoubleForDisplay():F2}/{plan.CharcoalAssigned.ToDoubleForDisplay():F2}/{plan.SmeltAssigned.ToDoubleForDisplay():F2} " +
                $"rawStock cuOre={F(m.Goods[(int)MetalGood.CopperOre])} asOre={F(m.Goods[(int)MetalGood.ArsenicalOre])} tinOre={F(m.Goods[(int)MetalGood.TinOre])} feOre={F(m.Goods[(int)MetalGood.IronOre])} charcoal={F(m.Goods[(int)MetalGood.Charcoal])} " +
                $"ironStock ore={m.Goods[(int)MetalGood.IronOre].ToDoubleForDisplay():F2} iron={m.Goods[(int)MetalGood.Iron].ToDoubleForDisplay():F2} charcoal={m.Goods[(int)MetalGood.Charcoal].ToDoubleForDisplay():F2} wrought={IronStock(s, IronGood.Wrought).ToDoubleForDisplay():F2} steel={IronStock(s, IronGood.Steel).ToDoubleForDisplay():F2} T11={IronStock(s, IronGood.Kit11).ToDoubleForDisplay():F2} T12={IronStock(s, IronGood.Kit12).ToDoubleForDisplay():F2}; ironPlan {ironPlan}{modernTransistorState}");
        }
        Fix64 earlyIronKit12Made = Fix64.Zero;
        bool earlyIronKit12Attempted = false;
        Fix64 plannedBlockInput = Fix64.Zero;
        int blockSlot = MetalSlot(MetalGood.Block);
        for (int r = 0; r < _compiledRecipes.Length; r++)
        {
            CompiledRecipe candidate = _compiledRecipes[r];
            if (plan.Batches[r] <= Fix64.Zero) continue;
            for (int input = 0; input < candidate.InputSlots.Length; input++)
                if (Array.IndexOf(candidate.InputSlots[input], blockSlot) >= 0)
                    plannedBlockInput += plan.Batches[r] * InputQuantity(s, candidate, input);
        }
        bool modernCenterBlocksWanted = ModernChain && ModernBuildBlockProducerFor(civ) == s.Id &&
            plan.Want[blockSlot] > m.Goods[(int)MetalGood.Block];
        if (plannedBlockInput > Fix64.Zero || modernCenterBlocksWanted)
        {
            // The fixed-point planner may not retain an Iron recipe's block input in the shared terminal vector.
            // Preserve actual recipe demand, and let a prioritized Modern computing-center request quarry blocks at
            // the best civ-owned stone site even when no Ashlar recipe independently asks for them.
            if (plannedBlockInput > Fix64.Zero)
                plan.Want[blockSlot] = Fix64.Max(plan.Want[blockSlot], m.Goods[(int)MetalGood.Block] + plannedBlockInput);
            QuarryBlocks(s, m, plan, ref craftLeft, modernCenterBlocksWanted);
        }
        var deferredFinishing = new Fix64[_compiledRecipes.Length];
        for (int executionIndex = 0; executionIndex < _metalRecipeExecutionOrder.Length; executionIndex++)
        {
            int r = _metalRecipeExecutionOrder[executionIndex];
            CompiledRecipe recipe = _compiledRecipes[r];
            if (IsDiscretionaryFinishingRecipe(recipe))
            {
                deferredFinishing[r] = plan.Batches[r];
                continue;
            }
            if (recipe.IsCharcoal)
            {
                if (plan.Batches[r] > Fix64.Zero && RecipeAvailable(s, recipe))
                {
                    Fix64 charcoalMade = BurnCharcoal(s, m, recipe, plan,
                        Fix64.Min(plan.Batches[r], CharcoalNeededNow(s, plan, r)), ref metalPool, ref craftLeft, out fuelShort);
                    if (traceSettlement)
                        MetalDebug!.Append($" {recipe.Def.Id}:{plan.Batches[r].ToDoubleForDisplay():F2}->{charcoalMade.ToDoubleForDisplay():F2}(pool {metalPool.ToDoubleForDisplay():F2}/{craftLeft.ToDoubleForDisplay():F2})");
                    if (charcoalMade > Fix64.Zero) RecordRecipe(civ, recipe, charcoalMade, OutputQuantity(s, recipe));
                }
                if (!earlyIronKit12Attempted)
                {
                    earlyIronKit12Attempted = true;
                    earlyIronKit12Made = PrioritizeExistingIronKit12(s, m, plan, ref metalPool, ref craftLeft);
                    if (traceSettlement)
                        MetalDebug!.Append($" early-existing-steel-tool12:{earlyIronKit12Made.ToDoubleForDisplay():F2}(pool {metalPool.ToDoubleForDisplay():F2}/{craftLeft.ToDoubleForDisplay():F2})");
                }
                continue;
            }
            if (plan.Batches[r] <= Fix64.Zero || !RecipeAvailable(s, recipe)) continue;
            Fix64 planned = recipe.Def.Id == "make_tool12"
                ? Fix64.Max(Fix64.Zero, plan.Batches[r] - earlyIronKit12Made)
                : plan.Batches[r];
            if (planned <= Fix64.Zero) continue;
            if (recipe.OutputSlot == MetalSlot(MetalGood.Salted)) PanSalt(s, m, plan, season, ref craftLeft);
            string inputReadiness = traceSettlement
                ? MilitaryInputReadiness(s, recipe, planned) : "";
            Fix64 made = RunRecipe(s, recipe, planned, plan.AnyMetalKit, ref metalPool, ref craftLeft);
            if (traceSettlement)
                MetalDebug!.Append($" {recipe.Def.Id}:{planned.ToDoubleForDisplay():F2}->{made.ToDoubleForDisplay():F2}(pool {metalPool.ToDoubleForDisplay():F2}/{craftLeft.ToDoubleForDisplay():F2})" +
                    (inputReadiness.Length == 0 ? "" : $" inputs=[{inputReadiness}]"));
            if (made <= Fix64.Zero) continue;
            RecordRecipe(civ, recipe, made, OutputQuantity(s, recipe));
            if (recipe.Def.Id == "cosmelt_arsenical") arsenic = true;
        }
        // Readiness has first claim on finishing goods and their shared inputs; any unspent work or materials
        // are released immediately to discretionary output during this same season.
        for (int r = 0; r < deferredFinishing.Length; r++)
        {
            Fix64 planned = deferredFinishing[r];
            if (planned <= Fix64.Zero || !RecipeAvailable(s, _compiledRecipes[r])) continue;
            CompiledRecipe recipe = _compiledRecipes[r];
            Fix64 made = RunRecipe(s, recipe, planned, plan.AnyMetalKit, ref metalPool, ref craftLeft);
            if (traceSettlement)
                MetalDebug!.Append($" {recipe.Def.Id}:{planned.ToDoubleForDisplay():F2}->{made.ToDoubleForDisplay():F2}(deferred pool {metalPool.ToDoubleForDisplay():F2}/{craftLeft.ToDoubleForDisplay():F2})");
            if (made > Fix64.Zero) RecordRecipe(civ, recipe, made, OutputQuantity(s, recipe));
        }
        if (traceSettlement) MetalDebug!.AppendLine();
        m.FuelShortSeasons = fuelShort ? m.FuelShortSeasons + 1 : 0;
        RecordIT6FuelShort(civ, fuelShort, Done(civ, "MET-09"));
        if (arsenic && Done(civ, "MET-04"))
            foreach (FigureState f in Residents(s.Id))
                if (f.Task == MetalTask.Smelt) f.Task = MetalTask.SmeltArsenic;

        // 5. Kits: wear by this season's tool work, then hand out what was cast.
        WearAndIssueKits(s, m, plan.Tier, toolWork);

        // 6. Non-military goods that wear by age. Arms, chariots and engines were aged before planning, so
        // output completed this season remains usable until next season.
        for (int g = 0; g < (int)MetalGood.Count; g++)
        {
            if ((MetalGood)g is MetalGood.Arms1 or MetalGood.Arms2A or MetalGood.Arms2T or MetalGood.Chariot) continue;
            if (m.Goods[g] <= Fix64.Zero) continue;
            int t = _content.TradeGoodIndex(MetalGoodId((MetalGood)g));
            int seasons = t >= 0 ? _content.TradeGoods[t].ServiceSeasons : 0;
            if (seasons > 0) m.Goods[g] = AgeCraftedDurableGood(s, MetalGoodId((MetalGood)g), m.Goods[g], seasons);
        }

        if (IronChain) WearIronGoods(s, m);
        if (ModernChain) AdvanceModernNuclearWorks(s);

        // 7. Statistics for the harness (T17): labor, people.
        Fix64 work = Fix64.Zero;
        foreach (FigureState f in Residents(s.Id)) work += f.WorkThisSeason;
        AddMetalStat(civ, StatLabor, work);
        // Metal labor is what the chain used: the reserved labor less what the recipes left idle, plus the camp crews' work.
        Fix64 idleMetal = Fix64.Min(metalPool, plan.CharcoalAssigned + plan.SmeltAssigned + spare);
        // T17 counts mining, charcoal and smelting (22 §5.6); building the forge and furnaces is construction.
        AddMetalStat(civ, StatMetalLabor, plan.MineAssigned + plan.CharcoalAssigned + plan.SmeltAssigned - idleMetal + plan.CampWork);
        RecordIT6FiefMetalLabor(civ, plan.MineAssigned, plan.CharcoalAssigned, plan.SmeltAssigned,
            plan.CampWork, idleMetal);
        AddMetalStat(civ, StatPeopleSeasons, Fix64.FromInt(Population(s.Id)));
        RecordIT6MetalFacilityBuild(civ, plan.BuildAssigned);
        OpenCampsIfNeeded(s, plan, season);
    }

    /// <summary>Age prior-season military stock before planning; current-season production is not depreciated immediately.</summary>
    private void WearMilitaryGoodsBeforePlanning(SettlementState settlement)
    {
        if (settlement.Metal is not { } m) return;
        foreach (MetalGood good in new[] { MetalGood.Arms1, MetalGood.Arms2A, MetalGood.Arms2T, MetalGood.Chariot })
        {
            Fix64 stock = m.Goods[(int)good];
            if (stock <= Fix64.Zero) continue;
            int t = _content.TradeGoodIndex(MetalGoodId(good));
            int seasons = t >= 0 ? _content.TradeGoods[t].ServiceSeasons : 0;
            if (seasons > 0) m.Goods[(int)good] = AgeCraftedDurableGood(settlement, MetalGoodId(good), stock, seasons);
        }
        if (IronChain && m.IronGoods is { } iron)
            foreach (IronGood good in new[] { IronGood.Arms3, IronGood.Arms4, IronGood.Engine })
            {
                Fix64 stock = iron[(int)good];
                if (stock <= Fix64.Zero) continue;
                int t = _content.TradeGoodIndex(IronGoodId(good));
                int seasons = t >= 0 ? _content.TradeGoods[t].ServiceSeasons : 0;
                if (seasons <= 0) continue;
                if (good == IronGood.Engine)
                {
                    // Fractional output is unfinished assembly work toward a whole 24-work engine, not a finished engine to age.
                    Fix64 unfinished = stock - Fix64.FromInt(stock.FloorToInt());
                    Fix64 finished = Fix64.FromInt(stock.FloorToInt());
                    iron[(int)good] = AgeCraftedDurableGood(settlement, IronGoodId(good), finished, seasons) + unfinished;
                }
                else iron[(int)good] = AgeCraftedDurableGood(settlement, IronGoodId(good), stock, seasons);
            }
        if (FiefChain)
        {
            Fix64 stock = Stock(settlement, FiefSlot(FiefGood.Arms5));
            int t = _content.TradeGoodIndex(FiefGoodId(FiefGood.Arms5));
            int seasons = t >= 0 ? _content.TradeGoods[t].ServiceSeasons : 0;
            if (stock > Fix64.Zero && seasons > 0)
                AddStock(settlement, FiefSlot(FiefGood.Arms5), AgeCraftedDurableGood(settlement, FiefGoodId(FiefGood.Arms5), stock, seasons) - stock);
        }
    }

    private void RecordRecipe(int civ, CompiledRecipe recipe, Fix64 batches, Fix64 outputPerBatch)
    {
        Fix64 made = batches * outputPerBatch;
        switch (recipe.Def.Id)
        {
            case "alloy_bronze": AddMetalStat(civ, StatBronze, made); break;
            case "cosmelt_arsenical": AddMetalStat(civ, StatArsenicalBronze, made); break;
            case "smelt_copper": AddMetalStat(civ, StatCopper, made); break;
            case "smelt_tin": AddMetalStat(civ, StatTin, made); break;
            case "burn_charcoal": AddMetalStat(civ, StatCharcoal, made); break;
            case "cast_t8": AddMetalStat(civ, StatKits8, made); break;
            case "cast_t9": AddMetalStat(civ, StatKits9, made); break;
            case "cast_t10": AddMetalStat(civ, StatKits10, made); break;
            case "cast_arms1": AddMetalStat(civ, StatArmsCast, made); break;
            case "cast_arms2a": case "cast_arms2t": AddMetalStat(civ, StatArmsCast, made); AddMetalStat(civ, StatBronzeArms, made); break;
        }
    }

    /// <summary>
    /// Charcoal the later recipes can actually burn this season: each planned recipe that takes charcoal, limited by its
    /// other inputs as they stand now (ore just dug, metal in stock), less the charcoal in store. Charcoal is burned to use.
    /// </summary>
    private Fix64 CharcoalNeededNow(SettlementState s, MetalPlan plan, int charcoalRecipe)
    {
        int charcoal = MetalSlot(MetalGood.Charcoal);
        var stock = new Fix64[PlanSlots];
        for (int slot = 0; slot < PlanSlots; slot++) stock[slot] = Stock(s, slot);
        Fix64 need = Fix64.Zero;
        for (int r = charcoalRecipe + 1; r < _compiledRecipes.Length; r++)
        {
            CompiledRecipe recipe = _compiledRecipes[r];
            if (plan.Batches[r] <= Fix64.Zero || !RecipeAvailable(s, recipe)) continue;
            Fix64 batches = plan.Batches[r];
            Fix64 charPer = Fix64.Zero;
            for (int i = 0; i < recipe.InputSlots.Length; i++)
            {
                Fix64 q = InputQuantity(s, recipe, i);
                if (Array.IndexOf(recipe.InputSlots[i], charcoal) >= 0) { charPer += q; continue; }
                Fix64 have = Fix64.Zero;
                foreach (int slot in recipe.InputSlots[i]) have += stock[slot];
                if (q > Fix64.Zero) batches = Fix64.Min(batches, have / q);
            }
            if (charPer <= Fix64.Zero || batches <= Fix64.Zero) continue;
            need += batches * charPer;
            // What this recipe makes feeds the next ones (copper into bronze into kits).
            stock[recipe.OutputSlot] += batches * OutputQuantity(s, recipe);
        }
        Fix64 net = need - Stock(s, charcoal);
        return net <= Fix64.Zero ? Fix64.Zero : net / OutputQuantity(s, _compiledRecipes[charcoalRecipe]);
    }

    /// <summary>Runs one recipe for up to <paramref name="planned"/> batches; returns the batches made.</summary>
    /// <summary>
    /// What a recipe may draw of a slot. Construction inputs are held back from production recipes so a worked structure can keep the materials it is waiting to pay.
    /// In Iron, the bloom claim prevents the kit chain from consuming build iron; Modern extends the same protection to advanced structure materials.
    /// </summary>
    private Fix64 AvailableStock(SettlementState s, int slot)
    {
        Fix64 stock = Stock(s, slot);
        Fix64 reserve = slot == MetalSlot(MetalGood.Iron) && IronChain ? IronBloomReserve(s) : Fix64.Zero;
        if (ModernChain) reserve += ModernBuildMaterialReserve(s, slot);
        return Fix64.Max(Fix64.Zero, stock - Fix64.Min(stock, reserve));
    }

    private Fix64 AvailableStockForRecipe(SettlementState s, CompiledRecipe recipe, int slot)
    {
        Fix64 available = AvailableStock(s, slot);
        if (!ModernChain || recipe.Def.Id != "fabricate_transistor" || slot != MetalSlot(MetalGood.Copper) ||
            !ModernTransistorInputsWanted(s)) return available;

        int civ = s.Civilization;
        int receiver = _modernTransistorReceiverSettlement[civ];
        if (receiver != s.Id) return available;
        Fix64 transistorsNeeded = ModernTransistorNeedRemaining(civ);
        if (transistorsNeeded <= Fix64.Zero) return available;

        Fix64 stock = Stock(s, slot);
        Fix64 reservedForOtherBuilds = ModernBuildMaterialReserveExcluding(s, slot, (int)IronStructure.ComputingCenter);
        Fix64 copperAvailableWithoutCenterReserve = Fix64.Max(Fix64.Zero, stock - reservedForOtherBuilds);
        Fix64 componentCopperNeed = transistorsNeeded * Fix64.Parse("0.05");
        Fix64 releasedCenterReserve = Fix64.Max(Fix64.Zero, copperAvailableWithoutCenterReserve - available);
        return available + Fix64.Min(componentCopperNeed, releasedCenterReserve);
    }

    private Fix64 RunRecipe(SettlementState s, CompiledRecipe recipe, Fix64 planned, bool anyMetalKit, ref Fix64 metalPool, ref Fix64 craftPool)
    {
        Fix64 labor = RecipeLabor(s, recipe, anyMetalKit);
        Fix64 pool = metalPool + craftPool;
        Fix64 batches = planned;
        if (labor > Fix64.Zero) batches = Fix64.Min(batches, pool / labor);
        for (int i = 0; i < recipe.InputSlots.Length; i++)
        {
            Fix64 have = Fix64.Zero;
            foreach (int slot in recipe.InputSlots[i])
            {
                have += AvailableStockForRecipe(s, recipe, slot);
                if (ModernChain && recipe.Def.Id == "crush_silica" && slot == (int)Good.Stone)
                    have += ModernSilicaStoneAvailable(s) - Stock(s, (int)Good.Stone);
            }
            Fix64 q = InputQuantity(s, recipe, i);
            if (q > Fix64.Zero) batches = Fix64.Min(batches, have / q);
        }
        if (ModernChain && recipe.Def.Id == "fabricate_transistor")
        {
            Fix64 outputPerBatch = OutputQuantity(s, recipe);
            if (outputPerBatch > Fix64.Zero)
            {
                // Keep every Modern recipe pass inside the one center order, even after another
                // pass fills it. The planned batch count can be stale while construction consumes
                // newly made stock, so positive demand is not a safe condition for applying the cap.
                Fix64 remaining = ModernTransistorNeedRemaining(s.Civilization) -
                    ModernEconomyFlowFor(s.Civilization).TransistorsMade;
                batches = Fix64.Min(batches, Fix64.Max(Fix64.Zero, remaining) / outputPerBatch);
            }
        }
        if (batches <= Fix64.Zero) return Fix64.Zero;
        RecordIT6Recipe(s, recipe, batches);
        Action<string>? wp7Observer = FiefWp7TraceObserverForDiagnostics;
        Fix64[][]? inputStocksBefore = null;
        if (wp7Observer is not null)
        {
            inputStocksBefore = new Fix64[recipe.InputSlots.Length][];
            for (int i = 0; i < recipe.InputSlots.Length; i++)
            {
                inputStocksBefore[i] = new Fix64[recipe.InputSlots[i].Length];
                for (int j = 0; j < recipe.InputSlots[i].Length; j++)
                    inputStocksBefore[i][j] = AvailableStockForRecipe(s, recipe, recipe.InputSlots[i][j]);
            }
        }
        string? wp7TraceRow = null;
        if (FiefChain)
        {
            CivicState civic = EnsureCivic(s);
            Fix64 wasteRate = FiefCraftLossApplies(recipe) ? FiefRecipeWasteRate(s.Civilization) : Fix64.Zero;
            for (int i = 0; i < recipe.InputQuantity.Length; i++)
                civic.GuildRecipeWaste += batches * recipe.InputQuantity[i] * wasteRate;
            Fix64 quality = Modifier(s.Civilization, "craft_quality");
            Fix64 apprenticeship = Modifier(s.Civilization, "apprenticeship_speed");
            civic.CraftQualityUnits += batches * quality;
            // Retained as telemetry for the same multiplier that now reduces craft-role recipe labor.
            civic.CraftRoleTraining += batches * labor * apprenticeship;
            bool guilds = Done(s.Civilization, "SOC-11");
            Fix64 training = batches * labor * apprenticeship;
            if (wp7Observer is not null)
            {
                Fix64 loss = Fix64.Zero;
                var inputs = new System.Text.StringBuilder();
                for (int i = 0; i < recipe.InputQuantity.Length; i++)
                {
                    Fix64 declared = recipe.InputQuantity[i];
                    Fix64 effective = InputQuantity(s, recipe, i);
                    loss += batches * (effective - declared);
                    if (i > 0) inputs.Append(';');
                    inputs.Append(i).Append('[');
                    for (int slot = 0; slot < recipe.InputSlots[i].Length; slot++)
                    {
                        if (slot > 0) inputs.Append('|');
                        inputs.Append(StoreSlotId(recipe.InputSlots[i][slot]));
                    }
                    inputs.Append("]:").Append(declared.Raw).Append(':').Append(effective.Raw);
                }
                wp7TraceRow = $"wp7-soc11 seed={_seed} season={_seasonsCompleted} civ={s.Civilization} settlement={s.Id} recipe={recipe.Def.Id} batches={batches.Raw} inputs={inputs} declaredLoss={loss.Raw} expectedLoss={loss.Raw} output={(batches * OutputQuantity(s, recipe)).Raw} qualityIndex={quality.Raw} role=craft trainingWork={training.Raw} soc11={guilds.ToString().ToLowerInvariant()}";
            }
        }
        for (int i = 0; i < recipe.InputSlots.Length; i++)
        {
            Fix64 need = batches * InputQuantity(s, recipe, i);
            foreach (int slot in recipe.InputSlots[i])
            {
                Fix64 take = Fix64.Min(need, AvailableStockForRecipe(s, recipe, slot));
                AddStock(s, slot, -take);
                need -= take;
                if (need > Fix64.Zero && ModernChain && recipe.Def.Id == "crush_silica" && slot == (int)Good.Stone)
                {
                    Fix64 quarried = TakeReachStone(s, need);
                    need -= quarried;
                    if (need > Fix64.Zero)
                    {
                        foreach (SettlementState quarryTown in _settlements)
                        {
                            if (need <= Fix64.Zero) break;
                            if (quarryTown.Id == s.Id || quarryTown.Civilization != s.Civilization || IsFreeFolk(quarryTown)) continue;
                            need -= TakeReachStone(quarryTown, need);
                        }
                    }
                }
                if (need <= Fix64.Zero) break;
            }
        }
        string? inputActual = null;
        if (wp7Observer is not null && inputStocksBefore is not null)
        {
            var actual = new System.Text.StringBuilder();
            for (int i = 0; i < recipe.InputSlots.Length; i++)
                for (int j = 0; j < recipe.InputSlots[i].Length; j++)
                {
                    if (actual.Length > 0) actual.Append(';');
                    int slot = recipe.InputSlots[i][j];
                    actual.Append(i).Append(':').Append(StoreSlotId(slot)).Append(':')
                        .Append((inputStocksBefore[i][j] - AvailableStockForRecipe(s, recipe, slot)).Raw);
                }
            inputActual = actual.ToString();
        }
        Fix64 outputMade = batches * OutputQuantity(s, recipe);
        AddStock(s, recipe.OutputSlot, outputMade);
        if (ModernChain)
        {
            if (recipe.Def.Id == "refine_crude") RecordModernFlow(s.Civilization, ModernFlowKind.FuelRefined, outputMade);
            else if (recipe.Def.Id == "grow_silicon") RecordModernFlow(s.Civilization, ModernFlowKind.SiliconGrown, outputMade);
            else if (recipe.Def.Id == "fabricate_transistor") RecordModernFlow(s.Civilization, ModernFlowKind.TransistorsMade, outputMade);
            else if (recipe.Def.Id == "smelt_aluminium") RecordModernFlow(s.Civilization, ModernFlowKind.AluminiumSmelted, outputMade);
            else if (recipe.Def.Id == "make_alloy_steel") RecordModernFlow(s.Civilization, ModernFlowKind.AlloyMade, outputMade);
            else if (recipe.Def.Id == "polymerize_plastic") EmitModernPetrochemicalPollution(s, batches);
        }
        if (IndustryChain && recipe.Def.Id == "distil_coal") AddStock(s, DiscoverySlot(DiscoveryGood.Coke), batches * DistilledCokePerBatch); // the second output (a recipe makes one slot): FIR-13's coke
        SpendLabor(batches * labor, recipe.Def.Order < CraftOrder, ref metalPool, ref craftPool);
        if (wp7Observer is not null && wp7TraceRow is not null && inputActual is not null)
            wp7Observer(wp7TraceRow + " inputActual=" + inputActual);
        return batches;
    }

    private static void SpendLabor(Fix64 labor, bool metalFirst, ref Fix64 metalPool, ref Fix64 craftPool)
    {
        if (metalFirst)
        {
            Fix64 a = Fix64.Min(labor, metalPool); metalPool -= a; labor -= a;
            craftPool = Fix64.Max(Fix64.Zero, craftPool - labor);
        }
        else
        {
            Fix64 a = Fix64.Min(labor, craftPool); craftPool -= a; labor -= a;
            metalPool = Fix64.Max(Fix64.Zero, metalPool - labor);
        }
    }

    /// <summary>
    /// Charcoal (docs/MVP/23 §7.4): wood comes from the settlement's cut wood above a hearth-and-building reserve, then from
    /// the standing stock of forest tiles, nearest first, in range and then out to the clamp reach (8 tiles, 12 with
    /// carts) at the haul cost. Never from deadwood. Returns the batches (litres of charcoal) made.
    /// </summary>
    private Fix64 BurnCharcoal(SettlementState s, MetalState m, CompiledRecipe recipe, MetalPlan plan, Fix64 planned,
        ref Fix64 metalPool, ref Fix64 craftPool, out bool fuelShort)
    {
        fuelShort = false;
        Fix64 charcoalOutput = OutputQuantity(s, recipe);
        Fix64 plannedCharcoal = planned * charcoalOutput;
        bool traceFuelSupply = IT6AccountingTraceEnabled && IronChain && Done(s.Civilization, "MET-09");
        Fix64 reachableWoodBefore = Fix64.Zero, harvestableWoodBefore = Fix64.Zero;
        Fix64 inRangeWoodBefore = Fix64.Zero, outerReachWoodBefore = Fix64.Zero;
        Fix64 localWoodBefore = Fix64.Zero, woodFactorBefore = Fix64.Zero;
        if (traceFuelSupply)
        {
            (reachableWoodBefore, harvestableWoodBefore, _, inRangeWoodBefore, outerReachWoodBefore, _) = IT6ReachWood(s);
            localWoodBefore = Fix64.Max(Fix64.Zero, s.Stores[(int)Good.Wood] - WoodReserve);
            woodFactorBefore = IronWoodFactor(s, m);
        }
        Fix64 woodPer = recipe.InputQuantity[0];
        Fix64 burn = RecipeLabor(s, recipe, plan.AnyMetalKit);
        Fix64 made = Fix64.Zero;
        Fix64 woodUsed = Fix64.Zero;
        Fix64 haulLabor = Fix64.Zero;
        // From cut wood first.
        Fix64 stored = Fix64.Max(Fix64.Zero, s.Stores[(int)Good.Wood] - WoodReserve);
        if (stored > Fix64.Zero && planned > Fix64.Zero)
        {
            Fix64 batches = Fix64.Min(planned, stored / woodPer);
            if (burn > Fix64.Zero) batches = Fix64.Min(batches, (metalPool + craftPool) / burn);
            if (batches > Fix64.Zero)
            {
                s.Stores[(int)Good.Wood] -= batches * woodPer;
                RecordLocalWoodUse(s, batches * woodPer, "metal");
                SpendLabor(batches * burn, true, ref metalPool, ref craftPool);
                made += batches;
                woodUsed += batches * woodPer;
                planned -= batches;
            }
        }
        // Then the range's standing stock, cut across its forest tiles in proportion to what each holds (clamps move through
        // the woods, as metal_sim.py draws), so coppiced stands regrow everywhere; then beyond the range, nearest first, hauled.
        int reach = IronFuelCharcoalReach(s);
        (int Tile, int HaulDistance)[] tiles = IronFuelWoodSources(s, reach);
        Fix64 haulDivisor = Done(s.Civilization, "TRN-05") ? Fix64.FromInt(5) : Fix64.One;
        Fix64 inRange = Fix64.Zero;
        foreach (int tile in RangeTiles(s.SiteTile))
            if (IsForestTile(tile) && !IsRivalTile(s.Civilization, tile)) inRange += StandingWoodAvailableToIron(tile);
        if (planned > Fix64.Zero && inRange > Fix64.Zero)
        {
            Fix64 perBatch = burn + woodPer / plan.MeanChopRate;
            Fix64 batches = Fix64.Min(planned, inRange / woodPer);
            if (perBatch > Fix64.Zero) batches = Fix64.Min(batches, (metalPool + craftPool) / perBatch);
            if (batches > Fix64.Zero)
            {
                Fix64 wood = batches * woodPer, share = wood / inRange, taken = Fix64.Zero;
                int most = -1;
                foreach (int tile in RangeTiles(s.SiteTile))
                {
                    if (!IsForestTile(tile) || IsRivalTile(s.Civilization, tile)) continue;
                    Fix64 available = StandingWoodAvailableToIron(tile);
                    if (available <= Fix64.Zero) continue;
                    Fix64 take = Fix64.Min(available, available * share);
                    if (most < 0 || available > StandingWoodAvailableToIron(most)) most = tile;
                    RecordB13StandingWoodRemoval(tile, take, B13MetalWoodCause(s), _woodStock[tile]);
                    _woodStock[tile] -= take;
                    taken += take;
                }
                if (most >= 0 && taken < wood)
                {
                    Fix64 rest = Fix64.Min(wood - taken, StandingWoodAvailableToIron(most));
                    RecordB13StandingWoodRemoval(most, rest, B13MetalWoodCause(s), _woodStock[most]);
                    _woodStock[most] -= rest;
                    taken += rest;
                }
                Fix64 done = taken / woodPer;
                SpendLabor(done * perBatch, true, ref metalPool, ref craftPool);
                made += done;
                woodUsed += taken;
                planned -= done;
                m.ClampTile = most;
            }
        }
        foreach ((int tile, int routeDistance) in tiles)
        {
            if (planned <= Fix64.Zero || metalPool + craftPool <= Fix64.Zero) break;
            int distance = routeDistance;
            if (distance <= Radius) continue;
            if (!IsForestTile(tile) || IsRivalTile(s.Civilization, tile)) continue;
            Fix64 available = StandingWoodAvailableToIron(tile);
            if (available <= Fix64.Zero) continue;
            Fix64 haul = HaulPerLitreTile * distance / haulDivisor;
            if (IronFuelHubsEnabled(s.Civilization) && distance > IronFuelDomesticCharcoalReach(s))
                haul *= IronFuelOuterHaulMultiplier;
            haul *= FiefHorseHaulFactor(s);
            Fix64 perBatch = burn + woodPer / plan.MeanChopRate + haul;
            Fix64 batches = Fix64.Min(planned, available / woodPer);
            if (perBatch > Fix64.Zero) batches = Fix64.Min(batches, (metalPool + craftPool) / perBatch);
            if (batches <= Fix64.Zero) continue;
            RecordB13StandingWoodRemoval(tile, batches * woodPer, B13MetalWoodCause(s), _woodStock[tile]);
            _woodStock[tile] -= batches * woodPer;
            SpendLabor(batches * perBatch, true, ref metalPool, ref craftPool);
            made += batches;
            woodUsed += batches * woodPer;
            haulLabor += batches * haul;
            planned -= batches;
            m.ClampTile = tile;
        }
        if (planned > Fix64.FromRatio(1, 100) && metalPool + craftPool > Fix64.FromRatio(1, 100)) fuelShort = true;
        Fix64 unmetCharcoal = fuelShort ? planned * charcoalOutput : Fix64.Zero;
        RecordIT6CharcoalPlan(s, plannedCharcoal, unmetCharcoal, Done(s.Civilization, "MET-09"), fuelShort,
            reachableWoodBefore, harvestableWoodBefore, inRangeWoodBefore, outerReachWoodBefore,
            localWoodBefore, metalPool + craftPool, woodFactorBefore);
        if (made > Fix64.Zero) m.Goods[(int)MetalGood.Charcoal] += made * charcoalOutput;
        AddMetalStat(s.Civilization, StatCharcoalWood, woodUsed);
        RecordIT6CharcoalHaul(s.Civilization, haulLabor);
        return made;
    }

    /// <summary>Iron wood harvesting, fuel and builds leave each forest tile at or above the game's 5 L cleared-woodland threshold.</summary>
    private Fix64 StandingWoodAvailableToIron(int tile)
    {
        Fix64 reserve = IronChain ? _bronzeConstants.ClearedBelow : Fix64.Zero;
        return Fix64.Max(Fix64.Zero, _woodStock[tile] - reserve);
    }

    /// <summary>Tiles within <paramref name="reach"/> of a site, nearest first, then by id (derived and cached; never state).</summary>
    private ReadOnlySpan<int> ReachTiles(int site, int reach)
    {
        int[]? cached = _reachTiles[site];
        int width = _world.Width;
        if (cached is null || cached.Length == 0 || HexGrid.Distance(site, cached[^1], width) < reach)
        {
            var list = new List<int>();
            int max = Math.Max(reach, 12);
            int height = _world.Height;
            HexGrid.Coordinates(site, width, out int x, out int y);
            for (int ny = Math.Max(0, y - max); ny <= Math.Min(height - 1, y + max); ny++)
            for (int nx = Math.Max(0, x - max - 1); nx <= Math.Min(width - 1, x + max + 1); nx++)
            {
                int tile = ny * width + nx;
                if (HexGrid.Distance(site, tile, width) <= max) list.Add(tile);
            }
            list.Sort((a, b) =>
            {
                int da = HexGrid.Distance(site, a, width), db = HexGrid.Distance(site, b, width);
                return da != db ? da.CompareTo(db) : a.CompareTo(b);
            });
            cached = _reachTiles[site] = list.ToArray();
        }

        // The cached array is sorted by distance then tile id, so binary search returns
        // the same prefix as Filter without rescanning or allocating a copy per query.
        int lo = 0, hi = cached.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (HexGrid.Distance(site, cached[mid], width) <= reach) lo = mid + 1;
            else hi = mid;
        }
        return cached.AsSpan(0, lo);
    }

    /// <summary>
    /// Quarried blocks for dressing (MIN-03: 2 L a work-season, docs/MVP/10 §5.4; KEY-3 books them as their own good), from
    /// the stone of the range at the quarry rate of the best kit in the settlement (×1.1 copper, ×1.3 bronze).
    /// </summary>
    private void QuarryBlocks(SettlementState s, MetalState m, MetalPlan plan, ref Fix64 craftPool, bool modernBuildReach = false)
    {
        if (!Done(s.Civilization, "MIN-03")) return;
        Fix64 net = plan.Want[MetalSlot(MetalGood.Block)] - m.Goods[(int)MetalGood.Block];
        if (net <= Fix64.Zero || craftPool <= Fix64.Zero) return;
        Fix64 rate = QuarryRate(s);
        Fix64 want = Fix64.Min(net, craftPool * rate);
        Fix64 got = TakeRangeStone(s, want);
        if (modernBuildReach && got < want) got += TakeReachStone(s, want - got);
        if (BlastingOutput(s) > Fix64.One) PayBlastingPowder(s, got);
        m.Goods[(int)MetalGood.Block] += got;
        craftPool -= got / rate;
    }

    private Fix64 QuarryRate(SettlementState s)
    {
        Fix64 best = Fix64.One;
        foreach (FigureState f in Residents(s.Id))
            if (f.Kit != 0) best = Fix64.Max(best, KitMod(f, "quarry"));
        return BaseRate("quarry", Fix64.FromInt(3)) * best * BlastingOutput(s);
    }

    private Fix64 TakeRangeStone(SettlementState s, Fix64 amount)
    {
        Fix64 left = amount;
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            Fix64 take = Fix64.Min(left, _stoneStock[tile]);
            _stoneStock[tile] -= take;
            left -= take;
            if (left <= Fix64.Zero) break;
        }
        return amount - left;
    }

    /// <summary>Wool from sheep (HUS-06: 0.5 L a year each) and milk from the herds (HUS-05), the raw goods of wool garments and cheese.</summary>
    private void SupplyFromHerds(SettlementState s, MetalState m)
    {
        int civ = s.Civilization;
        if (Done(civ, "HUS-06")) m.Goods[(int)MetalGood.Wool] += s.DomesticSmallStock * Fix64.Half / 4 * FiefHerdYield(s);
        // Milk comes with the herd work (HUS-05 dairying, LivingEconomyModel.Food: half the herd's food again, WP7).
    }

    /// <summary>Digs ore at a tile with <paramref name="productive"/> skill- and kit-weighted work-seasons; returns litres dug.</summary>
    private Fix64 Dig(SettlementState s, int tile, Fix64 rate, Fix64 productive, Fix64 want, bool mineHead)
    {
        MetalState m = s.Metal!;
        MetalGood good = OreGood(_world.Deposit(tile).Kind)!.Value;
        Fix64 ironFireWood = Fix64.Zero;
        Fix64 litres = Fix64.Min(want, Fix64.Min(_ore[tile], productive * rate));
        if (litres <= Fix64.Zero) return Fix64.Zero;
        MineRate(s.Civilization, tile, mineHead, out bool fireSetting);
        if (fireSetting)
        {
            // Fire-setting burns half a litre of wood per litre of ore, from cut wood, else the nearest standing stock.
            Fix64 wood = litres * _bronzeConstants.FireSettingWood;
            Fix64 fromStore = Fix64.Min(wood, Fix64.Max(Fix64.Zero, s.Stores[(int)Good.Wood] - WoodReserve));
            s.Stores[(int)Good.Wood] -= fromStore;
            RecordLocalWoodUse(s, fromStore, "metal");
            Fix64 rest = wood - fromStore;
            foreach (int t in RangeTiles(s.SiteTile))
            {
                if (rest <= Fix64.Zero) break;
                if (!IsForestTile(t)) continue;
                Fix64 take = Fix64.Min(rest, StandingWoodAvailableToIron(t));
                RecordB13StandingWoodRemoval(t, take, B13MetalWoodCause(s), _woodStock[t]);
                _woodStock[t] -= take;
                rest -= take;
            }
            if (rest > Fix64.Zero)
            {
                // Not enough wood: the shortfall is dug at the Shaft rate instead.
                Fix64 shaft = MethodMult(s.Civilization, "mine", 1);
                Fix64 fire = MethodMult(s.Civilization, "mine", 2);
                if (fire > Fix64.Zero && shaft > Fix64.Zero) litres -= rest / _bronzeConstants.FireSettingWood * (Fix64.One - shaft / fire);
            }
            AddMetalStat(s.Civilization, StatFireSettingWood, wood - rest);
            if (good == MetalGood.IronOre) ironFireWood = wood - rest;
        }
        litres = Fix64.Max(Fix64.Zero, Fix64.Min(litres, _ore[tile]));
        Fix64 oreBeforeMining = _ore[tile];
        _ore[tile] -= litres;
        MarkModernOpenPitScar(s.Civilization, tile);
        EmitModernMinePollution(s, tile, litres);
        if (good == MetalGood.IronOre && oreBeforeMining > Fix64.Zero && _ore[tile] <= Fix64.Zero)
            InvalidateIronOreSupplierAssignments();
        m.Goods[(int)good] += litres;
        AddMetalStat(s.Civilization, StatOreMined, litres);
        if (good == MetalGood.IronOre) RecordIT6IronOre(s.Civilization, litres, ironFireWood);
        return litres;
    }

    // ---- mining camps ---------------------------------------------------------------------------------

    private int CampCrewCount(MiningCampState camp)
    {
        int n = 0;
        foreach (FigureState f in Residents(camp.Parent)) if (f.Camp == camp.Id) n++;
        return n;
    }

    private int CampCrewCap(int civ)
    {
        Fix64 mod = Modifier(civ, "mining_camp_crew");
        return mod != Fix64.One && mod > Fix64.Zero ? mod.FloorToInt() : _bronzeConstants.CampCrew;
    }

    /// <summary>
    /// Keeps every camp crewed from its parent (4, or 6 with MIN-04's mining_camp_crew) and closes camps whose deposit is
    /// exhausted, whose parent is gone or which cannot keep two miners (docs/MVP/22 §5.2).
    /// </summary>
    private void MaintainCamps(int season)
    {
        for (int c = _camps.Count - 1; c >= 0; c--)
        {
            MiningCampState camp = _camps[c];
            SettlementState parent = _settlements[camp.Parent];
            int cap = Math.Clamp(camp.Target, _bronzeConstants.CampMinCrew, CampCrewCap(parent.Civilization));
            int crew = CampCrewCount(camp);
            List<FigureState> residents = Residents(parent.Id);
            for (int i = residents.Count - 1; i >= 0 && crew > cap; i--)
                if (residents[i].Camp == camp.Id) { residents[i].Camp = -1; crew--; }
            if (crew < cap)
            {
                for (int i = 0; i < residents.Count && crew < cap; i++)
                {
                    FigureState f = residents[i];
                    if (f.Camp >= 0 || f.Age is < 14 or >= 45 || f.WoundSeasons > 0 || f.IllnessSeasons > 0) continue;
                    if (f.Id == parent.FireKeeperId) continue;
                    f.Camp = camp.Id;
                    crew++;
                }
            }
            bool exhausted = _ore[camp.Tile] <= Fix64.Zero;
            if (exhausted || crew < _bronzeConstants.CampMinCrew || Population(parent.Id) == 0 || !CivInBronze(parent.Civilization))
            {
                foreach (FigureState f in residents) if (f.Camp == camp.Id) f.Camp = -1;
                _camps.RemoveAt(c);
                InvalidateCampsByParent();
            }
        }
        _ = season;
    }

    /// <summary>The camps' season: build, then dig and haul home what the parent wants; returns the crews' work.</summary>
    private Fix64 DigCampAmount(SettlementState s, int tile, MetalGood? good, FiefGood? fiefGood,
        DiscoveryGood? discoveryGood, Fix64 rate, Fix64 amount, bool mineHead)
    {
        Fix64 productive = amount / rate;
        return good is { } metalGood
            ? Dig(s, tile, rate, productive, amount, mineHead)
            : fiefGood is { } fiefOre
                ? DigFiefOre(s, tile, fiefOre, rate, productive, amount)
                : DigDiscoveryOre(s, tile, discoveryGood!.Value, rate, productive, amount);
    }

    private Fix64 WorkCamps(SettlementState s, MetalPlan plan, Fix64[] toolWork, int season)
    {
        MetalState m = s.Metal!;
        int civ = s.Civilization;
        Fix64 total = Fix64.Zero;
        Fix64 truckFuelRemaining = ModernTrucksRunning(s) ? ModernStock(s, ModernGood.Fuel) : Fix64.Zero;
        Fix64 truckFuelUsed = Fix64.Zero;
        Fix64 copperCampDug = Fix64.Zero;
        Fix64 copperStockBefore = s.Metal!.Goods[(int)MetalGood.CopperOre];
        foreach (MiningCampState camp in _camps)
        {
            if (camp.Parent != s.Id) continue;
            MetalGood? good = OreGood(_world.Deposit(camp.Tile).Kind);
            FiefGood? fiefGood = FiefChain ? FiefOreGood(_world.Deposit(camp.Tile).Kind) : null;
            DiscoveryGood? discoveryGood = DiscoveryChain ? DiscoveryOreGood(_world.Deposit(camp.Tile).Kind) : null;
            if (good is null && fiefGood is null && discoveryGood is null) continue;
            if (IndustryChain && FiredampStrikes(s, camp, season)) continue; // docs/MVP/41 §5.1: the camp is idle this season and part of its crew is lost
            int goodSlot = good is { } metalGood ? MetalSlot(metalGood) : fiefGood is { } fiefSlotGood ? FiefSlot(fiefSlotGood) : DiscoverySlot(discoveryGood!.Value);
            Fix64 want = plan.Want[goodSlot];
            Fix64 net = want * 2 - Stock(s, goodSlot);
            Fix64 haulDivisor = Done(civ, "TRN-05") ? Fix64.FromInt(5) : Fix64.One;
            if (discoveryGood is not null) haulDivisor = CoalHaulDivisor(s, haulDivisor);
            if (IndustryChain && RailRunning(s)) haulDivisor = Fix64.Max(haulDivisor, RailHaulDivisor); // docs/MVP/41 §5.2: x20 on everything a linked town hauls
            Fix64 haul = HaulPerLitreTile * camp.Distance / haulDivisor * FiefHorseHaulFactor(s);
            Fix64 truckHaul = ModernTruckHaul(s, haul, camp.Distance, out Fix64 truckFuelPerLitre);
            Fix64 idle = Fix64.Zero;
            int crewCount = 0;
            foreach (FigureState f in Residents(s.Id))
            {
                if (f.Camp != camp.Id) continue;
                Fix64 available = WorkCapacity(f) - f.CareWorkThisSeason - f.FireWorkThisSeason;
                if (available <= Fix64.Zero) continue;
                Fix64 used = Fix64.Zero;
                if (!camp.Built)
                {
                    Fix64 part = Fix64.Min(available, Fix64.FromInt(2) - camp.Progress);
                    camp.Progress += part;
                    used += part;
                    if (camp.Progress >= Fix64.FromInt(2)) camp.Built = true;
                }
                else if (!camp.MineHead && Done(civ, "MIN-04") && TakeWood(s, camp.Tile, MineHeadWood, commit: false) >= MineHeadWood)
                {
                    Fix64 part = Fix64.Min(available, Fix64.FromInt(4) - camp.HeadProgress);
                    camp.HeadProgress += part;
                    used += part;
                    if (camp.HeadProgress >= Fix64.FromInt(4)) { camp.MineHead = true; TakeWood(s, camp.Tile, MineHeadWood, commit: true); }
                }
                Fix64 left = available - used;
                if (camp.Built && left > Fix64.Zero && net > Fix64.Zero && _ore[camp.Tile] > Fix64.Zero)
                {
                    Fix64 rate = MineRate(civ, camp.Tile, camp.MineHead, out _);
                    if (discoveryGood is not null) rate *= FloodedSeamFactor(s, camp.Tile);
                    Fix64 blasting = BlastingOutput(s);
                    rate *= blasting;
                    Fix64 effective = rate * SkillMultiplier(f, SkillFamily.Gather) * KitMod(f, "mine");
                    if (effective > Fix64.Zero)
                    {
                        // Each litre costs digging plus haul. Trucks use fuel to cut off-rail haul; rail keeps its existing x20 rate.
                        Fix64 digPerLitre = Fix64.One / effective;
                        Fix64 dug = Fix64.Zero;
                        Fix64 spent = Fix64.Zero;
                        Fix64 haulSpent = Fix64.Zero;
                        if (truckFuelPerLitre > Fix64.Zero && truckFuelRemaining > Fix64.Zero)
                        {
                            Fix64 truckPerLitre = digPerLitre + truckHaul;
                            Fix64 motorLitres = Fix64.Min(net, Fix64.Min(left / truckPerLitre, truckFuelRemaining / truckFuelPerLitre));
                            if (motorLitres > Fix64.Zero)
                            {
                                Fix64 motorDug = DigCampAmount(s, camp.Tile, good, fiefGood, discoveryGood, effective, motorLitres, camp.MineHead);
                                Fix64 motorSpent = motorDug * truckPerLitre;
                                Fix64 fuel = motorDug * truckFuelPerLitre;
                                dug += motorDug;
                                spent += motorSpent;
                                haulSpent += motorDug * truckHaul;
                                net -= motorDug;
                                left -= motorSpent;
                                truckFuelRemaining -= fuel;
                                truckFuelUsed += fuel;
                            }
                        }
                        if (net > Fix64.Zero && left > Fix64.Zero && _ore[camp.Tile] > Fix64.Zero)
                        {
                            Fix64 manualPerLitre = digPerLitre + haul;
                            Fix64 manualLitres = Fix64.Min(net, left / manualPerLitre);
                            if (manualLitres > Fix64.Zero)
                            {
                                Fix64 manualDug = DigCampAmount(s, camp.Tile, good, fiefGood, discoveryGood, effective, manualLitres, camp.MineHead);
                                Fix64 manualSpent = manualDug * manualPerLitre;
                                dug += manualDug;
                                spent += manualSpent;
                                haulSpent += manualDug * haul;
                                net -= manualDug;
                                left -= manualSpent;
                            }
                        }
                        if (B12CopperShareTraceEnabled && s.Id == 11 && season is >= 255 and <= 267 && good == MetalGood.CopperOre)
                            copperCampDug += dug;
                        if (blasting > Fix64.One) PayBlastingPowder(s, dug);
                        if (good is { } hauledGood) RecordIT6OreHaul(civ, haulSpent, hauledGood == MetalGood.IronOre);
                        used += spent;
                        PracticeFigure(f, SkillFamily.Gather, spent);
                    }
                }
                crewCount++;
                idle += Fix64.Max(Fix64.Zero, available - used);
                if (used <= Fix64.Zero) continue;
                Assign(f, EconomyJob.Gather, used);
                if (f.Task == 0) f.Task = MetalTask.Mine;
                toolWork[f.Index] += used;
                total += used;
            }
            // The crew follows the need: one more miner while ore falls short, one fewer while a miner's work goes unused.
            if (camp.Built && net > Fix64.FromRatio(1, 10)) camp.Target = Math.Min(CampCrewCap(civ), Math.Max(camp.Target, crewCount) + 1);
            else if (idle >= Fix64.One) camp.Target = Math.Max(_bronzeConstants.CampMinCrew, Math.Min(camp.Target, crewCount) - 1);
        }
        if (B12CopperShareTraceEnabled && s.Id == 11 && season is >= 255 and <= 267)
        {
            Fix64 copperWant = plan.Want[MetalSlot(MetalGood.CopperOre)];
            B12CopperShareTrace.Add($"season={season} phase=s11-camp copperWant={F(copperWant)} stockBefore={F(copperStockBefore)} campNetProductionDelivered={F(copperCampDug)} stockAfter={F(s.Metal!.Goods[(int)MetalGood.CopperOre])}");
        }
        if (truckFuelUsed > Fix64.Zero)
        {
            AddStock(s, ModernSlot(ModernGood.Fuel), -truckFuelUsed);
            RecordModernMotorFuelUse(s, truckFuelUsed);
        }
        _ = season;
        return total;
    }

    /// <summary>
    /// The planner opens a camp (docs/MVP/23 §7.2) when it wants an ore no deposit in range supplies: on a workable deposit
    /// of that ore on its own land within mining reach, nearest first. In Fief, existing unclaimed arsenical deposits may
    /// also be opened; rival-held deposits are never eligible.
    /// </summary>
    private void OpenCampsIfNeeded(SettlementState s, MetalPlan plan, int season)
    {
        MetalState m = s.Metal!;
        int civ = s.Civilization;
        string targetDecision = "not-evaluated";
        for (int g = 0; g < (int)MetalGood.Count; g++)
        {
            MetalGood good = (MetalGood)g;
            if (good is not (MetalGood.CopperOre or MetalGood.ArsenicalOre or MetalGood.TinOre) && !(IronChain && good == MetalGood.IronOre)) continue;
            if (good == MetalGood.IronOre && (m.Access & AccessIron) != 0 && (m.Access & SourceIron) == 0) continue;
            bool tierNeeds = plan.Tier switch
            {
                8 => good == MetalGood.CopperOre,
                9 => good == MetalGood.ArsenicalOre,
                10 => good is MetalGood.CopperOre or MetalGood.TinOre,
                _ => false,
            };
            if (plan.Want[MetalSlot(good)] <= m.Goods[g] && !(tierNeeds && m.Goods[g] < Fix64.FromInt(2)))
            { if (TraceTargetCampDecision(s, season) && good == MetalGood.CopperOre) targetDecision = "ore-not-wanted"; continue; }
            if (BestRangeDeposit(s, good, out _) >= 0)
            { if (TraceTargetCampDecision(s, season) && good == MetalGood.CopperOre) targetDecision = "direct-range-deposit-supplies"; if (B12MiningWantTraceEnabled && HasSourceBit(m, good)) CountCampAttempt($"{good}/skip:direct-range-deposit"); continue; }
            bool have = false;
            foreach (MiningCampState camp in _camps)
                if (camp.Parent == s.Id && OreGood(_world.Deposit(camp.Tile).Kind) == good) { have = true; break; }
            if (have)
            { if (TraceTargetCampDecision(s, season) && good == MetalGood.CopperOre) targetDecision = "local-camp-supplies"; if (B12MiningWantTraceEnabled && HasSourceBit(m, good)) CountCampAttempt($"{good}/skip:local-camp"); continue; }
            // A sister within the sharing reach that digs this ore already supplies it (docs/MVP/22 §5.7).
            int share = ShareReach(civ);
            if (share >= 0)
                foreach (MiningCampState camp in _camps)
                {
                    SettlementState p = _settlements[camp.Parent];
                    if (p != s && p.Civilization == civ && !IsFreeFolk(p) && OreGood(_world.Deposit(camp.Tile).Kind) == good &&
                        HexGrid.Distance(p.SiteTile, s.SiteTile, _world.Width) <= share) { have = true; break; }
                }
            if (have && !OpenOwnCampDespiteSister)
            { if (TraceTargetCampDecision(s, season) && good == MetalGood.CopperOre) targetDecision = "sister-camp-supplies"; if (B12MiningWantTraceEnabled && HasSourceBit(m, good)) CountCampAttempt($"{good}/skip:sister-camp"); continue; }
            int reach = MiningReachForOre(civ, s.SiteTile, good);
            int candidateTiles = 0;
            foreach (int tile in ReachTiles(s.SiteTile, reach))
            {
                if (OreGood(_world.Deposit(tile).Kind) != good || !CanUseMetalDepositFromCampReach(civ, tile, good)) continue;
                candidateTiles++;
                MiningCampResult result = TryOpenCamp(s, tile, HexGrid.Distance(s.SiteTile, tile, _world.Width), decreed: false, season);
                if (B12MiningWantTraceEnabled && HasSourceBit(m, good)) CountCampAttempt($"{good}/{result}");
                if (TraceTargetCampDecision(s, season) && good == MetalGood.CopperOre && tile == 7401)
                    targetDecision = $"target-attempt-{result}";
                if (result == MiningCampResult.Opened) break;
            }
            if (candidateTiles == 0 && B12MiningWantTraceEnabled && HasSourceBit(m, good))
            {
                // Why no own tile: classify the best remaining deposit of this ore in reach.
                string best = "no-deposit-in-reach";
                foreach (int tile in ReachTiles(s.SiteTile, reach))
                {
                    if (OreGood(_world.Deposit(tile).Kind) != good || _ore[tile] <= Fix64.Zero) continue;
                    bool inRange = HexGrid.Distance(s.SiteTile, tile, _world.Width) <= Radius;
                    string kind = IsRivalTile(civ, tile) ? "rival-owned" : "unowned";
                    string depth = _world.Deposit(tile).Depth >= 2 ? "deep" : "shallow";
                    string label = $"{kind}-{(inRange ? "in-range" : "beyond-range")}-{depth}";
                    if (best == "no-deposit-in-reach" || (kind == "unowned" && !best.StartsWith("unowned", StringComparison.Ordinal))) best = label;
                }
                CountCampAttempt($"{good}/NoOwnTile:{best}");
            }
        }
        if (FiefChain)
            foreach (FiefGood ore in new[] { FiefGood.Saltpeter, FiefGood.Sulfur })
            {
                if (plan.Want[FiefSlot(ore)] <= Stock(s, FiefSlot(ore)) || BestRangeFiefDeposit(s, ore, out _) >= 0 || HasFiefOreCamp(s, ore)) continue;
                int reach = FiefOreReach(s);
                foreach (int tile in ReachTiles(s.SiteTile, reach))
                {
                    if (FiefOreGood(_world.Deposit(tile).Kind) != ore || !IsOwnTile(civ, tile) || IsRivalTile(civ, tile)) continue;
                    TryOpenCamp(s, tile, HexGrid.Distance(s.SiteTile, tile, _world.Width), decreed: false, season);
                    break;
                }
            }
        if (DiscoveryChain) OpenCoalCampIfWanted(s, plan, season);
        if (TraceTargetCampDecision(s, season)) AppendB12CampOpenTrace(s, season, plan, targetDecision);
    }

    private static bool HasSourceBit(MetalState m, MetalGood ore)
        => (m.Access & ore switch { MetalGood.CopperOre => SourceCopper, MetalGood.ArsenicalOre => SourceArsenic, _ => SourceTin }) != 0;

    /// <summary>Opt-in tally of camp-open attempts by ore and result for unmet ore wants (harness diagnostic only).</summary>
    internal SortedList<string, int>? B12CampAttemptCounts;

    private void CountCampAttempt(string key)
    {
        B12CampAttemptCounts ??= new SortedList<string, int>(StringComparer.Ordinal);
        B12CampAttemptCounts[key] = B12CampAttemptCounts.TryGetValue(key, out int n) ? n + 1 : 1;
    }

    private bool TraceTargetCampDecision(SettlementState s, int season) =>
        B12CampOpenTraceEnabled && s.Id == 0 && s.Civilization == 0 && season is >= 255 and <= 267;

    private void AppendB12CampOpenTrace(SettlementState s, int season, MetalPlan plan, string decision)
    {
        const int tile = 7401;
        int distance = HexGrid.Distance(s.SiteTile, tile, _world.Width);
        int reach = MiningReach(s.Civilization, s.SiteTile);
        Fix64 storeWood = s.Stores[(int)Good.Wood];
        Fix64 availableWood = TakeWood(s, tile, Fix64.FromInt(2), commit: false);
        string local = "none";
        foreach (MiningCampState camp in _camps)
            if (camp.Parent == s.Id && OreGood(_world.Deposit(camp.Tile).Kind) == MetalGood.CopperOre)
            { local = $"camp{camp.Id}/tile{camp.Tile}/d{camp.Distance}/built{camp.Built}/crew{CampCrewCount(camp)}"; break; }
        string sister = "none";
        foreach (MiningCampState camp in _camps)
        {
            SettlementState source = _settlements[camp.Parent];
            int sisterDistance = HexGrid.Distance(source.SiteTile, s.SiteTile, _world.Width);
            if (source.Civilization == s.Civilization && source.Id != s.Id && OreGood(_world.Deposit(camp.Tile).Kind) == MetalGood.CopperOre)
            { sister = $"s{source.Id}/tile{camp.Tile}/d{sisterDistance}/withinShare{sisterDistance <= ShareReach(s.Civilization)}/built{camp.Built}/crew{CampCrewCount(camp)}"; break; }
        }
        MiningCampResult check = CheckOpenCamp(s, tile);
        B12CampOpenTrace.Add($"season={season} civ0/s0 target=tile{tile}/CopperOre distance={distance} reach={reach} own={IsOwnTile(s.Civilization,tile)} rival={IsRivalTile(s.Civilization,tile)} " +
            $"ore={F(_ore[tile])} woodStore={F(storeWood)} woodAvailable={F(availableWood)} freeAdultCrew={FreeMiningCrew(s)} localCamp={local} sisterCamp={sister} " +
            $"planTier={plan.Tier} copperWant={F(plan.Want[MetalSlot(MetalGood.CopperOre)])} copperStock={F(s.Metal!.Goods[(int)MetalGood.CopperOre])} " +
            $"plannerDecision={decision} CheckOpenCamp={check}");
    }

    private int MiningReach(int civ, int site)
    {
        int reach = Done(civ, "TRN-05") ? _bronzeConstants.MineReachCarts : _bronzeConstants.MineReach;
        WorldEconomyTile t = _world.Tile(site);
        if (Done(civ, "SEA-05") && (t.River || t.Coast || t.Lake)) reach = Math.Max(reach, _bronzeConstants.MineReachWater);
        // Fief's larger metal demand justifies a wider catchment for existing deposits. This changes access only;
        // reserves remain finite and no resource nodes are added.
        if (FiefChain) reach += 4;
        return reach;
    }

    private MiningCampResult TryOpenCamp(SettlementState parent, int tile, int distance, bool decreed, int season)
    {
        MiningCampResult eligibility = CheckOpenCamp(parent, tile);
        if (eligibility != MiningCampResult.Opened) return eligibility;

        int civ = parent.Civilization;
        TakeWood(parent, tile, Fix64.FromInt(2), commit: true);
        int free = FreeMiningCrew(parent);
        int cap = Math.Min(CampCrewCap(civ), free / 2);
        var camp = new MiningCampState
        {
            Id = _nextCampId++, Parent = parent.Id, Tile = tile, Opened = season, Distance = distance, Decreed = decreed, Target = cap,
        };
        _camps.Add(camp);
        InvalidateCampsByParent();
        int crew = 0;
        foreach (FigureState f in Residents(parent.Id))
        {
            if (crew >= cap) break;
            if (f.Camp >= 0 || f.Age is < 14 or >= 45 || f.WoundSeasons > 0 || f.IllnessSeasons > 0) continue;
            if (f.Id == parent.FireKeeperId) continue;
            f.Camp = camp.Id;
            crew++;
        }
        EnsureMetal(parent);
        return MiningCampResult.Opened;
    }

    private MiningCampResult CheckOpenCamp(SettlementState parent, int tile)
    {
        int civ = parent.Civilization;
        WorldDeposit d = _world.Deposit(tile);
        if (OreGood(d.Kind) is null && (!FiefChain || FiefOreGood(d.Kind) is null) && (!DiscoveryChain || DiscoveryOreGood(d.Kind) is null) || _ore[tile] <= Fix64.Zero) return MiningCampResult.NoDeposit;
        if (!OreUnlocked(civ, d.Kind)) return MiningCampResult.NotUnlocked;
        if (d.Depth >= 2 && !Done(civ, "MIN-04")) return MiningCampResult.NeedsShaftMining;
        if (IsRivalTile(civ, tile)) return MiningCampResult.RivalOwned;
        foreach (MiningCampState other in _camps)
            if (other.Tile == tile && (!AllowSecondCampOnTile || other.Parent == parent.Id)) return MiningCampResult.AlreadyOpen;
        foreach (SettlementState s in _settlements) if (s.SiteTile == tile) return MiningCampResult.NoDeposit;
        if (InReservedCore(tile, null)) return MiningCampResult.InSettlementCore; // no camp in a living settlement's core (docs/MVP/31 §3.3)
        if (TakeWood(parent, tile, Fix64.FromInt(2), commit: false) < Fix64.FromInt(2)) return MiningCampResult.NoCrew;
        // A camp takes its crew from the parent; leave at least half the parent's working adults at home.
        if (FreeMiningCrew(parent) < _bronzeConstants.CampMinCrew * 2) return MiningCampResult.NoCrew;
        return MiningCampResult.Opened;
    }

    private int FreeMiningCrew(SettlementState parent)
    {
        int free = 0;
        foreach (FigureState f in Residents(parent.Id))
            if (f.Camp < 0 && f.Age is >= 14 and < 45 && f.WoundSeasons == 0 && f.IllnessSeasons == 0) free++;
        return free;
    }

    /// <summary>Checks whether the nearest settlement can open a mining camp now, including the required wood and available crew.</summary>
    public MiningCampResult CheckOpenMiningCamp(int civ, int tile)
        => CheckOpenMiningCamp(civ, tile, walkingTiles: -1, out _, out _);

    private MiningCampResult CheckOpenMiningCamp(int civ, int tile, int walkingTiles,
        out SettlementState? parent, out int distance)
    {
        parent = null;
        distance = int.MaxValue;
        if (!_bronzeActive || !CivInBronze(civ)) return MiningCampResult.NotBronze;
        if ((uint)tile >= (uint)_world.TileCount) return MiningCampResult.NoDeposit;
        int best = int.MaxValue;
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || Population(s.Id) == 0 || IsFreeFolk(s)) continue;
            int d = HexGrid.Distance(s.SiteTile, tile, _world.Width);
            if (d < best) { best = d; parent = s; }
        }
        if (parent is null) return MiningCampResult.NoParent;
        distance = walkingTiles >= 0 ? walkingTiles : best;
        if (distance <= Radius) return MiningCampResult.InRange;
        MetalGood? ore = OreGood(_world.Deposit(tile).Kind);
        int reach = ore is { } good ? MiningReachForOre(civ, parent.SiteTile, good) : MiningReach(civ, parent.SiteTile);
        if (distance > reach) return MiningCampResult.OutOfReach;
        return CheckOpenCamp(parent, tile);
    }

    /// <summary>
    /// Opens a mining camp on a deposit for the <c>Open a mine</c> Decree (docs/MVP/22 §4.3; WP8 executes the Decree): the
    /// civilization's nearest settlement sends 4 miners, or 6 with MIN-04. Unlike the planner, the Decree may open on unclaimed land,
    /// never on a rival's. <paramref name="walkingTiles"/> overrides the hex distance when the caller has measured the walk.
    /// </summary>
    public MiningCampResult OpenMiningCamp(int civ, int tile, int walkingTiles = -1)
    {
        MiningCampResult eligibility = CheckOpenMiningCamp(civ, tile, walkingTiles,
            out SettlementState? parent, out int distance);
        if (eligibility != MiningCampResult.Opened || parent is null) return eligibility;
        return TryOpenCamp(parent, tile, distance, decreed: true, checked((int)_seasonsCompleted));
    }

    /// <summary>
    /// A stand-in for the Strategist's <c>Open a mine</c> Decree (WP8/WP9 own the real one), used by the measurement
    /// harness only: for each of copper ore, arsenical copper and tin that the civilization can dig and has no camp on, it
    /// opens a camp on the nearest workable deposit within mining reach of one of its settlements. Returns camps opened.
    /// </summary>
    internal int EmulateMineDecrees(int civ)
    {
        if (!_bronzeActive || !CivInBronze(civ)) return 0;
        int opened = 0;
        foreach (DepositKind kind in new[] { DepositKind.CopperOre, DepositKind.ArsenicalCopper, DepositKind.Tin })
        {
            if (!OreUnlocked(civ, kind)) continue;
            bool have = false;
            foreach (MiningCampState camp in _camps)
                if (_settlements[camp.Parent].Civilization == civ && _world.Deposit(camp.Tile).Kind == kind) { have = true; break; }
            if (have) continue;
            int best = -1, bestDistance = int.MaxValue;
            foreach (SettlementState s in _settlements)
            {
                if (s.Civilization != civ || Population(s.Id) == 0) continue;
                bool inRange = false;
                foreach (int tile in RangeTiles(s.SiteTile))
                    if (_world.Deposit(tile).Kind == kind && DepositWorkable(civ, tile)) { inRange = true; break; }
                if (inRange) { best = -1; bestDistance = -1; break; }
                int reach = kind == DepositKind.ArsenicalCopper
                    ? MiningReachForOre(civ, s.SiteTile, MetalGood.ArsenicalOre)
                    : MiningReach(civ, s.SiteTile);
                foreach (int tile in ReachTiles(s.SiteTile, reach))
                {
                    if (_world.Deposit(tile).Kind != kind || !DepositWorkable(civ, tile) || IsRivalTile(civ, tile)) continue;
                    int d = HexGrid.Distance(s.SiteTile, tile, _world.Width);
                    if (d <= Radius || d >= bestDistance) continue;
                    best = tile; bestDistance = d;
                }
            }
            if (best >= 0 && OpenMiningCamp(civ, best) == MiningCampResult.Opened) opened++;
        }
        return opened;
    }

    /// <summary>
    /// Timber for a mine head or camp: the settlement's cut wood first, then standing wood cut on the forest tiles nearest
    /// <paramref name="center"/> within 3 (the builders fell it themselves). With <paramref name="commit"/> false only counts.
    /// </summary>
    private Fix64 TakeWood(SettlementState s, int center, Fix64 amount, bool commit)
    {
        Fix64 got = Fix64.Min(amount, s.Stores[(int)Good.Wood]);
        if (commit)
        {
            s.Stores[(int)Good.Wood] -= got;
            RecordLocalWoodUse(s, got, "metal");
        }
        foreach (int tile in ReachTiles(center, Radius))
        {
            if (got >= amount) break;
            if (!IsForestTile(tile)) continue;
            Fix64 take = Fix64.Min(amount - got, StandingWoodAvailableToIron(tile));
            if (commit) { RecordB13StandingWoodRemoval(tile, take, B13MetalWoodCause(s), _woodStock[tile]); _woodStock[tile] -= take; }
            got += take;
        }
        return got;
    }

    // ---- chop with metal kits (docs/MVP/23 §6.2: rungs 5 and 6) ------------------------------------------

    private bool AnyMetalChopper(SettlementState s, Fix64[,] actionWork)
    {
        if (s.Metal is null) return false;
        foreach (int i in _actionWorkTouchedRows)
            if (actionWork[i, (int)SkillFamily.Chop] > Fix64.Zero && KitChopRung(_figures[i]) >= 0) return true;
        return false;
    }

    /// <summary>
    /// Chop for a settlement where some choppers carry metal kits: each kit holder works at its own rung (copper axe 4.5,
    /// bronze axe 6.0) and kit quality; the rest share the settlement's stone tools as before.
    /// </summary>
    /// <summary>
    /// From KEY-3 the settlement chops to a stock, not without end (a WP6 decision, docs/MVP/07d "WP6 live results"): a year
    /// of hearth fuel and building wood (24 L) plus this season's charcoal wood. The E0–E2 economy, which never needed
    /// standing forest to last, chops whatever its woodcutters can; left so, a town hoards hundreds of litres and
    /// strips its range whether or not it smelts. Returns the most to cut this season (at least a hundredth of a litre).
    /// </summary>
    private Fix64 WoodChopLimit(SettlementState s, MetalPlan plan)
    {
        Fix64 charcoal = Fix64.Zero;
        for (int r = 0; r < _compiledRecipes.Length; r++)
            if (_compiledRecipes[r].IsCharcoal) charcoal += plan.Batches[r] * _compiledRecipes[r].InputQuantity[0];
        Fix64 target = Fix64.FromInt(24) + charcoal;
        return Fix64.Max(Fix64.FromRatio(1, 100), target - s.Stores[(int)Good.Wood]);
    }

    /// <summary>
    /// Bronze Age woodcutting (WP6): fells <paramref name="amount"/> litres across the range's wooded tiles in proportion to
    /// their standing stock, not tile by tile in id order as E0–E2 do, so regrowth (×2 coppiced) works on every stand.
    /// </summary>
    private Fix64 HarvestWoodSpread(SettlementState s, Fix64 amount)
    {
        if (amount <= Fix64.Zero) return Fix64.Zero;
        // Timber is felled in the forest stands (tiles of 15 L or more at the start); scrub and grass only where there are none.
        Fix64 standing = Fix64.Zero;
        bool forest = false;
        foreach (int tile in RangeTiles(s.SiteTile))
            if (IsForestTile(tile)) { standing += StandingWoodAvailableToIron(tile); forest = true; }
        if (!forest) foreach (int tile in RangeTiles(s.SiteTile)) standing += _woodStock[tile];
        Fix64 taken = Fix64.Zero;
        if (standing > Fix64.Zero)
        {
            Fix64 want = Fix64.Min(amount, standing), share = want / standing;
            foreach (int tile in RangeTiles(s.SiteTile))
            {
                if (forest && !IsForestTile(tile)) continue;
                Fix64 available = forest ? StandingWoodAvailableToIron(tile) : _woodStock[tile];
                Fix64 take = Fix64.Min(available, available * share);
                RecordB13StandingWoodRemoval(tile, take, "chop", _woodStock[tile]);
                _woodStock[tile] -= take;
                taken += take;
            }
        }
        // Iron chapter only: a town whose own range is felled out cuts the rest from the forest within the wider reach (docs/MVP/balance/m12-wp7-build-wood.md).
        if (IronChain && IronChopReachEnabled && taken < amount) taken += HarvestReachWood(s, amount - taken);
        if (taken <= Fix64.Zero) return Fix64.Zero;
        if (ModernChain && Done(s.Civilization, "WOD-13") && forest)
            ModernChainsawClearForest(s, taken / 2); // x2 saleable chop plus one extra baseline's worth cleared from the stand (x3 total).
        s.Stores[(int)Good.Wood] += taken;
        RecordLocalWoodInflow(s, taken, chop: true);
        return taken;
    }

    private void ModernChainsawClearForest(SettlementState s, Fix64 extraClear)
    {
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            if (extraClear <= Fix64.Zero) break;
            if (!IsForestTile(tile) || IsRivalTile(s.Civilization, tile)) continue;
            Fix64 available = StandingWoodAvailableToIron(tile);
            Fix64 take = Fix64.Min(extraClear, available);
            if (take <= Fix64.Zero) continue;
            RecordB13StandingWoodRemoval(tile, take, "modern_clear", _woodStock[tile]);
            _woodStock[tile] -= take;
            extraClear -= take;
        }
    }

    private void ChopWithKits(SettlementState s, Fix64[,] actionWork, Fix64 chopWork, Fix64 limit)
    {
        int civ = s.Civilization;
        int column = (int)SkillFamily.Chop;
        Fix64 kitWork = Fix64.Zero;
        foreach (int i in _actionWorkTouchedRows)
            if (KitChopRung(_figures[i]) >= 0) kitWork += actionWork[i, column];
        Fix64 otherWork = Fix64.Max(Fix64.Zero, chopWork - kitWork);
        Fix64 appliedOther = LimitActionWorkByTool(s, "chop", otherWork);
        if (otherWork > Fix64.Zero && appliedOther < otherWork)
        {
            Fix64 scale = appliedOther / otherWork;
            foreach (int i in _actionWorkTouchedRows)
                if (KitChopRung(_figures[i]) < 0) actionWork[i, column] *= scale;
        }
        Fix64 woodYield = Modifier(civ, "wood_yield");
        Fix64 e2Rate = ActionRate("chop", Fix64.FromInt(3), s, "chop", toolWork: appliedOther) * woodYield;
        Fix64 wood = Fix64.Zero;
        foreach (int i in _actionWorkTouchedRows)
        {
            FigureState f = _figures[i];
            Fix64 work = actionWork[i, column];
            if (work <= Fix64.Zero) continue;
            Fix64 rate = KitChopRung(f) >= 0 ? KitChopRate(f) * woodYield * ModernChainsawChopMultiplier(civ) : e2Rate;
            wood += work * SkillMultiplier(f, SkillFamily.Chop) * rate;
        }
        AddMetalStat(civ, StatChopWood, HarvestWoodSpread(s, Fix64.Min(wood, limit)));
        if (s.Id == 35 && _b28LocalWoodLedger is { } woodLedger) woodLedger.EffectiveChopWork += kitWork + appliedOther;
        WearActionTool(s, "chop", appliedOther, e2Rate);
        PracticeSkill(actionWork, SkillFamily.Chop);
    }

    /// <summary>Farm work by figures whose kit lightens harvest labor (×0.8 for bronze) counts for more (docs/MVP/23 §4.1).</summary>
    private Fix64 KitFarmBonus(SettlementState s, Fix64[,] actionWork)
    {
        if (s.Metal is null) return Fix64.Zero;
        Fix64 bonus = Fix64.Zero;
        int column = (int)SkillFamily.Farm;
        foreach (int i in _actionWorkTouchedRows)
        {
            FigureState f = _figures[i];
            Fix64 work = actionWork[i, column];
            if (work <= Fix64.Zero || f.Kit == 0) continue;
            Fix64 mod = KitMod(f, "harvest_labor");
            if (mod > Fix64.Zero && mod < Fix64.One) bonus += work * SkillMultiplier(f, SkillFamily.Farm) * (Fix64.One / mod - Fix64.One);
            bonus += ScytheFarmBonus(f, work);
        }
        return bonus;
    }

    /// <summary>Building work by a kit holder on a timber structure goes further (×0.95 copper, ×0.85 bronze labor).</summary>
    private Fix64 KitBuildBonus(SettlementState s, FigureState f, Fix64 work)
    {
        if (s.Metal is null || f.Kit == 0 || !IsTimberStructure(s.BuildTarget)) return Fix64.Zero;
        Fix64 mod = KitMod(f, "timber_build_labor");
        return mod > Fix64.Zero && mod < Fix64.One ? work * (Fix64.One / mod - Fix64.One) : Fix64.Zero;
    }

    private static bool IsTimberStructure(Structure structure) => structure is Structure.LeanTo or Structure.PitHouse or
        Structure.WattleHouse or Structure.Longhouse or Structure.DryingRack or Structure.ThornBarrier or Structure.Lookout or
        Structure.Weir or Structure.Pasture or Structure.Palisade;

    // ---- forests (docs/MVP/22 §5.5, 23 §7.4) -----------------------------------------------------------

    /// <summary>Coppicing (WOD-04) doubles regrowth on tiles within a settlement's radius; derived each season from settlements.</summary>
    private void RefreshCoppicing()
    {
        Array.Clear(_coppiced);
        foreach (SettlementState s in _settlements)
        {
            if (!CivInBronze(s.Civilization) || !Done(s.Civilization, "WOD-04") || Population(s.Id) == 0) continue;
            foreach (int tile in RangeTiles(s.SiteTile)) _coppiced[tile] = true;
        }
    }

    private Fix64 WoodRegrowth(int tile, Fix64 seasonal)
    {
        if (!_bronzeActive || !_coppiced[tile]) return seasonal;
        // The first settlement in id order whose range covers the tile applies its civilization's wood_regrowth modifier.
        foreach (SettlementState s in _settlements)
        {
            if (!CivInBronze(s.Civilization) || !Done(s.Civilization, "WOD-04") || HexGrid.Distance(s.SiteTile, tile, _world.Width) > Radius) continue;
            return seasonal * Modifier(s.Civilization, "wood_regrowth");
        }
        return seasonal;
    }

    /// <summary>Cleared below 5 L, grassland after 4 seasons below 1 L, forest again from 15 L (docs/MVP/23 §7.4).</summary>
    private void UpdateForestState(int tile)
    {
        if (!IsForestTile(tile)) return;
        Fix64 stock = _woodStock[tile];
        if (stock >= _bronzeConstants.RestoreAt) { _forestState[tile] = 0; _forestLowSeasons[tile] = 0; return; }
        if (stock < _bronzeConstants.ClearedBelow && _forestState[tile] == 0) _forestState[tile] = 1;
        if (stock < _bronzeConstants.GrassBelow)
        {
            if (_forestLowSeasons[tile] < byte.MaxValue) _forestLowSeasons[tile]++;
            if (_forestLowSeasons[tile] >= _bronzeConstants.GrassSeasons) _forestState[tile] = 2;
        }
        else _forestLowSeasons[tile] = 0;
    }

    /// <summary>A cleared forest tile forages as open woodland, then as grassland.</summary>
    private Fix64 ClearedForageFactor(int tile)
    {
        if (_forestState.Length == 0 || _forestState[tile] == 0) return Fix64.One;
        Biome biome = (Biome)_world.Tile(tile).BiomeId;
        Fix64 own = WorldEconomyInput.ForageMultiplierOf(biome);
        if (own <= Fix64.Zero) return Fix64.One;
        Biome now = _forestState[tile] == 1 ? Biome.OpenWoodland : Biome.GrasslandSteppe;
        return WorldEconomyInput.ForageMultiplierOf(now) / own;
    }

    // ---- preserved foods (cheese, salted) count as food -----------------------------------------------

    private Fix64 MetalFoodStores(SettlementState s)
    {
        if (s.Metal is not { } m) return Fix64.Zero;
        Fix64 food = m.Goods[(int)MetalGood.Cheese] + m.Goods[(int)MetalGood.Salted] + m.Goods[(int)MetalGood.Milk] + CannedStock(s); // FOD-11's canned food is a ration a unit
        return food <= Fix64.Zero ? Fix64.Zero : food * FoodValue(Good.DriedFood, s);
    }

    private Fix64 ConsumeMetalFood(SettlementState s, Fix64 amount)
    {
        if (s.Metal is not { } m || amount <= Fix64.Zero) return amount;
        Fix64 value = FoodValue(Good.DriedFood, s);
        if (value <= Fix64.Zero) return amount;
        foreach (MetalGood good in new[] { MetalGood.Milk, MetalGood.Salted, MetalGood.Cheese })
        {
            Fix64 take = Fix64.Min(amount / value, m.Goods[(int)good]);
            m.Goods[(int)good] -= take;
            amount -= take * value;
            if (amount <= Fix64.Zero) break;
        }
        if (IndustryChain && amount > Fix64.Zero)
        {
            Fix64 take = Fix64.Min(amount / value, CannedStock(s));
            if (take > Fix64.Zero) { AddStock(s, IndustrySlot(IndustryGood.Canned), -take); amount -= take * value; }
        }
        return amount;
    }

    private void SpoilMetalFood(SettlementState s, Fix64 storageFactor, Fix64 modernModifier)
    {
        if (s.Metal is not { } m) return;
        foreach (MetalGood good in new[] { MetalGood.Milk, MetalGood.Cheese, MetalGood.Salted })
        {
            int t = _content.TradeGoodIndex(MetalGoodId(good));
            Fix64 spoilage = Fix64.Zero;
            for (int i = 0; i < _content.Goods.Length; i++)
                if (_content.Goods[i].Id == MetalGoodId(good)) { spoilage = _content.Goods[i].Spoilage; break; }
            _ = t;
            Fix64 factor = good == MetalGood.Milk ? Fix64.One : storageFactor;
            m.Goods[(int)good] *= Fix64.One - Fix64.Clamp(spoilage * factor * modernModifier, Fix64.Zero, Fix64.One);
        }
    }

    /// <summary>A daughter band takes two fifths of the parent's metal stores (cast kits stay; figures carry their own).</summary>
    private void SplitMetal(SettlementState parent, SettlementState daughter)
    {
        if (parent.Metal is not { } pm) return;
        MetalState dm = EnsureMetal(daughter);
        for (int g = 0; g < (int)MetalGood.Count; g++)
        {
            Fix64 move = pm.Goods[g] * Fix64.FromRatio(2, 5);
            if (move <= Fix64.Zero) continue;
            pm.Goods[g] -= move;
            dm.Goods[g] += move;
        }
    }
}
