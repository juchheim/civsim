using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>
/// The Iron chapter's metal ledger (docs/MVP/25 §4, 26 §2.3). Everything here is additive and inert unless the match plays the Iron
/// chapter (<see cref="IronChain"/>): the Iron goods live in <see cref="MetalState.IronGoods"/>, outside the arrays a Bronze checksum and
/// snapshot cover, and the Iron recipes sit in their own list, so the Bronze planner never sees them.
/// </summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>Goods that exist only in the Iron chapter. Append only; this prefix is the slot order in Iron snapshots.</summary>
    private enum IronGood : byte
    {
        Wrought, Steel, Kit11, Kit12, Arms3, Arms4, Plank, Engine, BlownGlass, FiredBrick, Tile, Barrel, Grape, Olive, Wine, OilPlant,
        Count
    }

    /// <summary>Fief-only goods. Stored in a separate snapshot tail so Iron keeps its original goods array and checksum.</summary>
    private enum FiefGood : byte { Saltpeter, Sulfur, CastIron, Powder, Cannon, Paper, Book, Spirits, CrucibleSteel, Arms5, Count }

    private const int IronGoodsBeforeFief = (int)IronGood.Count;
    private static int FiefSlotBase => IronSlotBase + (int)IronGood.Count;
    private static int FiefSlot(FiefGood good) => FiefSlotBase + (int)good;

    private static string FiefGoodId(FiefGood good) => good switch
    {
        FiefGood.Saltpeter => "G-SALTPETER", FiefGood.Sulfur => "G-SULFUR", FiefGood.CastIron => "G-CAST",
        FiefGood.Powder => "G-POWDER", FiefGood.Cannon => "G-CANNON", FiefGood.Paper => "G-PAPER", FiefGood.Book => "G-BOOK",
        FiefGood.Spirits => "G-SPIRITS", FiefGood.CrucibleSteel => "G-CSTEEL", FiefGood.Arms5 => "G-ARMS5", _ => "",
    };

    private static string IronGoodId(IronGood good) => good switch
    {
        IronGood.Wrought => "G-WROUGHT", IronGood.Steel => "G-STEEL", IronGood.Kit11 => "G-TOOL11", IronGood.Kit12 => "G-TOOL12",
        IronGood.Arms3 => "G-ARMS3", IronGood.Arms4 => "G-ARMS4", IronGood.Plank => "G-PLANK", IronGood.Engine => "G-ENGINE",
        IronGood.BlownGlass => "G-BLOWNGLASS", IronGood.FiredBrick => "G-FBRICK", IronGood.Tile => "G-TILE", IronGood.Barrel => "G-BARREL",
        IronGood.Grape => "G-GRAPE", IronGood.Olive => "G-OLIVE", IronGood.Wine => "G-WINE", IronGood.OilPlant => "G-OILPLANT",
        _ => "",
    };

    /// <summary>Iron goods take slots after the E3 goods and the Bronze metal goods, so every existing slot keeps its number.</summary>
    private static int IronSlotBase => SlotCount;
    private static int IronSlot(IronGood good) => IronSlotBase + (int)good;

    private const ulong IronTag = 0x4952_4F4E_4348_4149; // "IRONCHAI"
    private const uint IronSnapshotMagic = 0x4E4F5249;   // "IRON" little-endian

    private CompiledRecipe[] _ironRecipes = Array.Empty<CompiledRecipe>();
    private CompiledRecipe[] _ironChainRecipes = Array.Empty<CompiledRecipe>();
    /// <summary>Every compiled recipe in content order (ascending order, then id): the Bronze list with the Iron recipes in place.</summary>
    private CompiledRecipe[] _allRecipes = Array.Empty<CompiledRecipe>();
    private bool _ironChain;
    // Derived once per season from current catchments; deliberately absent from hashes and snapshots.
    private int[] _ironFuelHubAssignments = Array.Empty<int>();
    private bool[] _ironLocalKitProducers = Array.Empty<bool>();
    private bool _ironFuelHubAssignmentsReady;
    // Catchment scores remain stable while one pending-fission resolution searches for sites.
    // Generation tags bound invalidation work and keep this derived cache out of snapshots/hashes.
    // Ordered by key (never hashed); lookups are binary searches, so no iteration order can leak into the sim.
    private readonly SortedList<long, (int Generation, Fix64 Local, Fix64 Shared)> _ironFissionFuelScores = new();
    private int _ironFissionFuelScoreGeneration;
    // Supplier choice depends on ore availability, local source access, population and hub structures.
    // Cache each hub for the current dependency generation; mutations below invalidate in O(1).
    private int[] _ironOreSupplierGenerationByHub = Array.Empty<int>();
    private int[] _ironOreSupplierIdByHub = Array.Empty<int>();
    private int _ironOreSupplierGeneration = 1;
    private readonly record struct IronFuelWoodSourceKey(int SiteTile, int Reach, int HubId, int HubTile, int HubReach);
    // The ordered (tile, distance) forest search is geometry only. Keep one derived version per settlement; the
    // key covers reach and the assigned hub, so research or catchment changes naturally select a fresh version.
    private IronFuelWoodSourceKey[] _ironFuelWoodSourceKeys = Array.Empty<IronFuelWoodSourceKey>();
    private (int Tile, int HaulDistance)[][] _ironFuelWoodSourceCache = Array.Empty<(int Tile, int HaulDistance)[]>();

    internal void InvalidateIronOreSupplierAssignments()
    {
        _ironOreSupplierGeneration = unchecked(_ironOreSupplierGeneration + 1);
        if (_ironOreSupplierGeneration != 0) return;
        Array.Clear(_ironOreSupplierGenerationByHub);
        _ironOreSupplierGeneration = 1;
    }

    /// <summary>Slots the planner tracks: the E3 and Bronze goods, plus the Iron goods in the Iron chapter.</summary>
    private int PlanSlots => SlotCount + (_ironChain ? (int)IronGood.Count : 0) + (_fiefChain ? (int)FiefGood.Count + (int)BowGood.Count + (int)DiscoveryGood.Count : 0) + (_industryChain ? (int)IndustryGood.Count : 0) + (ModernChain ? (int)ModernGood.Count : 0);

    /// <summary>
    /// True when the match plays the Iron chapter (<c>MatchModel</c> sets it from the chapter rules). Off, the Iron recipes cannot run, no Iron
    /// state is hashed or written, and E4 project completions are not recorded: the economy is byte-for-byte the Bronze economy.
    /// </summary>
    public bool IronChain
    {
        get => _ironChain;
        init
        {
            _ironChain = value;
            // Iron-only recipes join the planner in Iron; Fief's additional recipes join only after its own mode flag is set.
            if (value) _compiledRecipes = _ironChainRecipes;
            ConfigureMetalRecipeExecutionOrder();
        }
    }

    /// <summary>The last era whose project completions the economy records: one past <see cref="MaxEra"/> in the Iron chapter, two past it in Faith &amp; Fief, three in Discovery.</summary>
    private int ProjectCeiling => ModernChain ? MaxEra + 5 : IndustryChain ? MaxEra + 4 : DiscoveryChain ? MaxEra + 3 : FiefChain ? MaxEra + 2 : IronChain ? MaxEra + 1 : MaxEra;

    /// <summary>Stock of an Iron good in a settlement (zero before the chapter's first batch).</summary>
    private Fix64 IronStock(SettlementState s, IronGood good) => Stock(s, IronSlot(good));

    /// <summary>
    /// The Iron chapter's first claim on the chain (docs/MVP/25 §4): a T11 kit for every adult who does not hold one, wanted by a settlement
    /// with a forge that knows MET-09. After KEY-4, the best reachable forest catchment is the fuel hub; it plans for assigned settlements
    /// without a qualified local smith, while an existing satellite forge with a full local wood factor can cover its own adults. Whole kits
    /// travel through existing sharing. The want expands through the same recipe graph and labor cap.
    /// </summary>
    private void IronKitWant(SettlementState s, MetalState m, MetalPlan plan)
    {
        if (!IronChain || m.Forges <= 0 || !Done(s.Civilization, "MET-09")) return;
        bool hubs = IronFuelHubsEnabled(s.Civilization);
        bool localSatellite = hubs && IronLocalKitProducer(s);
        if (hubs && IronFuelHubFor(s).Id != s.Id && !localSatellite) return;
        // A local satellite owns its own kit demand. Fuel hubs plan for other assigned settlements, less kits already made and waiting.
        Fix64 needKits = Fix64.FromInt(IronKitsLacking(s)) + (localSatellite ? Fix64.Zero : SisterKitDeficit(s));
        // A thin forest asks for fewer new and replacement kits, but iron already in store (smelted earlier or imported by compact) is always worth forging
        // into kits: when wrought stock is already available, the kit recipe uses only 0.08 L of direct charcoal.
        // With MET-10 the kits wanted are steel-edge T12 (replacing a worn or missing kit, never an early upgrade of a working one); steel and wrought
        // iron in store both count, since carburizing stored wrought iron is cheap (0.2 charcoal for 0.4 steel).
        bool steel = Done(s.Civilization, "MET-10");
        Fix64 iron = IronStock(s, IronGood.Wrought) + m.Goods[(int)MetalGood.Iron] * Fix64.FromRatio(4, 5) + (steel ? IronStock(s, IronGood.Steel) : Fix64.Zero);
        Fix64 fromStore = iron / WroughtPerKit;
        Fix64 wanted = Fix64.Max(needKits * IronWoodFactor(s, m), Fix64.Min(needKits, fromStore));
        IronGood targetKit = steel ? IronGood.Kit12 : IronGood.Kit11;
        IronGood otherTierKit = steel ? IronGood.Kit11 : IronGood.Kit12;
        // ExpandWants subtracts stock of the selected output tier from this terminal target.
        // Pre-net the other tier only, since either tier can satisfy the shared holder deficit.
        int targetSlot = IronSlot(targetKit);
        plan.Terminal[targetSlot] = Fix64.Max(plan.Terminal[targetSlot],
            Fix64.Max(IronStock(s, targetKit), wanted - IronStock(s, otherTierKit)));
    }

    /// <summary>Provisional aggregate forest-share threshold where the Iron chain's demand factor reaches full strength.</summary>
    private static readonly Fix64 IronWoodFull = Fix64.FromRatio(70, 100);
    /// <summary>Provisional aggregate forest-share threshold where the Iron chain's demand factor reaches zero.</summary>
    private static readonly Fix64 IronWoodFloor = Fix64.FromRatio(50, 100);
    /// <summary>Extra forest margin beyond shared-settlement reach for physical charcoal hauling.</summary>
    private const int IronFuelReachBuffer = 8;
    /// <summary>Smaller siting margin keeps new Iron hubs centered on reachable stands rather than the outer haul edge.</summary>
    private const int IronFuelSitingBuffer = 4;
    /// <summary>Consolidated hub traffic makes each outer-band charcoal haul 25% more labor-efficient; distance remains charged.</summary>
    private static readonly Fix64 IronFuelOuterHaulMultiplier = Fix64.FromRatio(3, 4);
    /// <summary>Double metal-facility construction capacity between KEY-4 and MET-09 to prepare the Iron chain before its mature-work window.</summary>
    private static readonly Fix64 IronPreRouteBuildCapMultiplier = Fix64.FromInt(2);

    /// <summary>Forest stock Iron's charcoal chain can reach, excluding rival-held tiles.</summary>
    private Fix64 IronForestWoodInReach(SettlementState s)
    {
        int reach = IronFuelPlanningReach(s);
        Fix64 total = Fix64.Zero;
        foreach (int tile in ReachTiles(s.SiteTile, reach))
            if (IsForestTile(tile) && !IsRivalTile(s.Civilization, tile)) total += _woodStock[tile];
        return total;
    }

    /// <summary>
    /// Once Iron domestic sharing is available, any Iron fuel consumer can add that network's reach plus an eight-tile forest margin to physical charcoal hauling.
    /// Existing per-litre haul work is still charged for every tile outside the local cutting radius.
    /// </summary>
    private int IronFuelCharcoalReach(SettlementState s)
    {
        int margin = IronFuelReachBufferOverride >= 0 ? IronFuelReachBufferOverride : IronFuelReachBuffer;
        return IronFuelDomesticCharcoalReach(s) + (IronFuelHubsEnabled(s.Civilization) ? margin : 0);
    }

    /// <summary>Local catchment used for siting and the forest throttle; physical hauling can reach four tiles farther.</summary>
    private int IronFuelPlanningReach(SettlementState s)
    {
        return IronFuelDomesticCharcoalReach(s) + (IronFuelHubsEnabled(s.Civilization) ? IronFuelSitingBuffer : 0);
    }

    /// <summary>Existing charcoal radius plus domestic sharing reach, before Iron's outer physical-haul margin.</summary>
    private int IronFuelDomesticCharcoalReach(SettlementState s)
    {
        int charcoalReach = Done(s.Civilization, "TRN-05") ? _bronzeConstants.CharcoalReachCarts : _bronzeConstants.CharcoalReach;
        return IronFuelHubsEnabled(s.Civilization) ? charcoalReach + IronShareReach(s.Civilization) : charcoalReach;
    }

    /// <summary>Unique forest tiles accessible directly or through one directly assigned hub, ordered by charged route distance.</summary>
    private (int Tile, int HaulDistance)[] IronFuelWoodSources(SettlementState s, int reach)
    {
        bool sharedMode = IronHubFuelSharingEnabled && IronFuelHubsEnabled(s.Civilization);
        SettlementState hub = sharedMode ? IronFuelHubFor(s) : s;
        int hubReach = sharedMode && hub.Id != s.Id ? IronFuelCharcoalReach(hub) : -1;
        bool cacheable = (uint)s.Id < (uint)_settlements.Count && ReferenceEquals(_settlements[s.Id], s);
        IronFuelWoodSourceKey key = new(s.SiteTile, reach, sharedMode ? hub.Id : -1,
            sharedMode ? hub.SiteTile : -1, hubReach);
        if (cacheable)
        {
            if (_ironFuelWoodSourceCache.Length != _settlements.Count)
            {
                Array.Resize(ref _ironFuelWoodSourceCache, _settlements.Count);
                Array.Resize(ref _ironFuelWoodSourceKeys, _settlements.Count);
            }
            if (_ironFuelWoodSourceCache[s.Id] is { } cached && _ironFuelWoodSourceKeys[s.Id] == key)
                return cached;
        }

        // Preserve the production path's original ReachTiles ordering and avoid the sharing-map work unless the diagnostic
        // candidate is explicitly enabled. The distance tie order is already nearest-first in ReachTiles.
        if (!sharedMode)
        {
            ReadOnlySpan<int> tiles = ReachTiles(s.SiteTile, reach);
            var sources = new (int Tile, int HaulDistance)[tiles.Length];
            for (int i = 0; i < tiles.Length; i++)
                sources[i] = (tiles[i], HexGrid.Distance(s.SiteTile, tiles[i], _world.Width));
            if (cacheable)
            {
                _ironFuelWoodSourceKeys[s.Id] = key;
                _ironFuelWoodSourceCache[s.Id] = sources;
            }
            return sources;
        }

        // Candidate (tile, distance) pairs from the direct catchment and, when assigned, through the hub. A tile reachable both ways keeps
        // its shorter distance. Sorting by tile id then distance makes the first pair per tile the shortest, with no hash-ordered collection.
        var candidates = new List<(int Tile, int HaulDistance)>();
        foreach (int tile in ReachTiles(s.SiteTile, reach))
            candidates.Add((tile, HexGrid.Distance(s.SiteTile, tile, _world.Width)));

        if (hub.Id != s.Id)
        {
            int memberToHub = HexGrid.Distance(s.SiteTile, hub.SiteTile, _world.Width);
            foreach (int tile in ReachTiles(hub.SiteTile, hubReach))
                candidates.Add((tile, memberToHub + HexGrid.Distance(hub.SiteTile, tile, _world.Width)));
        }

        candidates.Sort((a, b) => a.Tile != b.Tile ? a.Tile.CompareTo(b.Tile) : a.HaulDistance.CompareTo(b.HaulDistance));
        var unique = new List<(int Tile, int HaulDistance)>(candidates.Count);
        foreach (var candidate in candidates)
            if (unique.Count == 0 || unique[^1].Tile != candidate.Tile)
                unique.Add(candidate);

        var result = unique.OrderBy(pair => pair.HaulDistance).ThenBy(pair => pair.Tile).ToArray();
        if (cacheable)
        {
            _ironFuelWoodSourceKeys[s.Id] = key;
            _ironFuelWoodSourceCache[s.Id] = result;
        }
        return result;
    }

    /// <summary>
    /// How much Iron-chain production the settlement's forest allows, from 0 to 1: the standing wood in charcoal reach as a share of its
    /// start, scaled linearly between <see cref="IronWoodFloor"/> and <see cref="IronWoodFull"/>. It is stateless (recomputed from the forest each season) and
    /// governs only what the Iron chain *wants*: kits already made keep working, bloom and wrought iron in store are still forged, and the Bronze chain
    /// is untouched. A settlement with no forest baseline is not throttled (it has no wood to protect and the chain will find none to burn).
    /// </summary>
    private Fix64 IronWoodFactor(SettlementState s, MetalState m)
    {
        if (m.ForestAtStart <= Fix64.Zero) return Fix64.One;
        Fix64 standingWood = IronForestWoodInReach(s);
        // Compare the Q32.32 ratio in a wide intermediate before converting it back to Fix64. A tiny positive
        // forest baseline can make standingWood / ForestAtStart exceed Fix64's representable range; the result
        // is already saturated at these thresholds, so that ratio never needs to fit in Fix64.
        Int128 shareRaw = ((Int128)standingWood.Raw << Fix64.FractionalBits) / m.ForestAtStart.Raw;
        if (shareRaw <= IronWoodFloor.Raw) return Fix64.Zero;
        if (shareRaw >= IronWoodFull.Raw) return Fix64.One;

        Fix64 share = Fix64.FromRaw(checked((long)shareRaw));
        return (share - IronWoodFloor) / (IronWoodFull - IronWoodFloor);
    }

    /// <summary>
    /// Limits only new Iron-chain terminal wants to the wood the settlement can physically burn this season. The ordinary forest
    /// factor is useful for hub siting, but its zero-baseline fallback cannot distinguish a fuel-poor site from an unmeasured one.
    /// Existing charcoal and intermediate metal stocks are already netted by <see cref="ExpandWants"/> and remain usable.
    /// </summary>
    private Fix64 IronFuelTerminalDemandScale(SettlementState s, MetalPlan plan, Fix64[] fullTerminal)
    {
        if (!IronChain || !Done(s.Civilization, "MET-09")) return Fix64.One;

        Fix64 localWood = Fix64.Max(Fix64.Zero, s.Stores[(int)Good.Wood] - WoodReserve);
        Fix64 availableWood = localWood + IT6ReachWood(s).Harvestable;
        Array.Copy(fullTerminal, plan.Terminal, plan.Terminal.Length);
        ExpandWants(s, plan);
        Fix64 fullWoodDemand = PlannedCharcoalWood(s, plan);
        if (fullWoodDemand <= availableWood) return Fix64.One;

        Fix64[] baselineTerminal = (Fix64[])fullTerminal.Clone();
        for (int slot = 0; slot < baselineTerminal.Length; slot++)
            if (IsIronFuelDemandSlot(slot)) baselineTerminal[slot] = Fix64.Zero;
        Array.Copy(baselineTerminal, plan.Terminal, plan.Terminal.Length);
        ExpandWants(s, plan);
        Fix64 baselineWoodDemand = PlannedCharcoalWood(s, plan);
        if (baselineWoodDemand >= availableWood || fullWoodDemand <= baselineWoodDemand) return Fix64.Zero;

        Fix64 scale = Fix64.Clamp((availableWood - baselineWoodDemand) / (fullWoodDemand - baselineWoodDemand), Fix64.Zero, Fix64.One);
        // Fixed-point recipe expansion can move by a small amount when fractional terminal batches cross an output boundary.
        // Recheck the actual plan after scaling and correct it a few times so the final demand stays inside the fuel budget.
        for (int correction = 0; correction < 4; correction++)
        {
            Fix64[] scaled = ScaleIronFuelTerminalDemand(fullTerminal, scale);
            Array.Copy(scaled, plan.Terminal, plan.Terminal.Length);
            ExpandWants(s, plan);
            Fix64 scaledWoodDemand = PlannedCharcoalWood(s, plan);
            if (scaledWoodDemand <= availableWood) return scale;
            if (scaledWoodDemand <= baselineWoodDemand) return Fix64.Zero;
            Fix64 correctionScale = Fix64.Clamp((availableWood - baselineWoodDemand) / (scaledWoodDemand - baselineWoodDemand), Fix64.Zero, Fix64.One);
            if (correctionScale >= Fix64.One) return scale;
            scale *= correctionScale;
        }
        return scale;
    }

    private static Fix64[] ScaleIronFuelTerminalDemand(Fix64[] terminal, Fix64 scale)
    {
        var result = (Fix64[])terminal.Clone();
        if (scale >= Fix64.One) return result;
        for (int slot = 0; slot < result.Length; slot++)
            if (IsIronFuelDemandSlot(slot)) result[slot] *= scale;
        return result;
    }

    private static bool IsIronFuelDemandSlot(int slot)
        => slot == MetalSlot(MetalGood.Iron) ||
           slot == IronSlot(IronGood.Wrought) || slot == IronSlot(IronGood.Steel) ||
           slot == IronSlot(IronGood.Kit11) || slot == IronSlot(IronGood.Kit12) ||
           slot == IronSlot(IronGood.Arms3) || slot == IronSlot(IronGood.Arms4) ||
           slot == IronSlot(IronGood.Engine);

    private Fix64 PlannedCharcoalWood(SettlementState s, MetalPlan plan)
    {
        Fix64 wood = Fix64.Zero;
        for (int r = 0; r < _compiledRecipes.Length; r++)
        {
            CompiledRecipe recipe = _compiledRecipes[r];
            if (recipe.IsCharcoal && plan.Batches[r] > Fix64.Zero)
                wood += plan.Batches[r] * InputQuantity(s, recipe, 0);
        }
        return wood;
    }

    /// <summary>
    /// Existing satellite facilities may make their own kits when the site's local forest reaches the full Iron wood factor. This uses idle
    /// forge/smelter capacity at a productive site without making a second facility investment or assigning its sisters' demand twice.
    /// </summary>
    private bool IronLocalKitProducer(SettlementState s)
    {
        if (!IronFuelHubsEnabled(s.Civilization) || (uint)s.Id >= (uint)_settlements.Count) return false;
        EnsureIronFuelHubAssignments();
        return (uint)s.Id < (uint)_ironLocalKitProducers.Length && _ironLocalKitProducers[s.Id];
    }

    /// <summary>Screen and test switch: turn the Iron chapter's sharing between sister settlements off. On in production.</summary>
    internal bool IronSharingEnabled { get; set; } = true;
    /// <summary>Controlled candidate: an Iron settlement may haul from its directly assigned fuel hub's catchment. Off in production pending acceptance.</summary>
    internal bool IronHubFuelSharingEnabled { get; set; }
    /// <summary>Optional diagnostic override for the Iron fuel-haul margin; -1 preserves the current default.</summary>
    internal int IronFuelReachBufferOverride { get; set; } = -1;

    /// <summary>
    /// For the view: the state of a settlement's forge in the Iron chapter. 0 no forge (or not the Iron chapter), 1 a forge standing idle (nothing in store to
    /// forge, or the civilization does not yet know MET-09), 2 a forge at work: it knows MET-09, has iron, wrought iron or steel to forge, and adults still
    /// lacking a worn-in iron kit to forge for (or kits to make for its forgeless sisters).
    /// </summary>
    public int ForgeStateAt(int settlementIndex)
    {
        if (!IronChain || (uint)settlementIndex >= (uint)_settlements.Count) return 0;
        SettlementState s = _settlements[settlementIndex];
        if (s.Metal is not { Forges: > 0 } m || IsFreeFolk(s)) return 0;
        if (!Done(s.Civilization, "MET-09")) return 1;
        bool material = IronStock(s, IronGood.Wrought) + IronStock(s, IronGood.Steel) + m.Goods[(int)MetalGood.Iron] > Fix64.Zero;
        bool wanted = (!IronFuelHubsEnabled(s.Civilization) || IronFuelHubFor(s).Id == s.Id) &&
            (IronKitsLacking(s) > 0 || SisterKitDeficit(s) > Fix64.Zero);
        return material && wanted ? 2 : 1;
    }

    /// <summary>The distance within which sister settlements share Iron goods: the E3 sharing reach, or none when sharing is switched off.</summary>
    private int IronShareReach(int civ) => IronSharingEnabled ? ShareReach(civ) : -1;

    /// <summary>Iron production can be concentrated only after KEY-4 enables the Iron chapter's existing sister-town sharing network.</summary>
    private bool IronFuelHubsEnabled(int civ) => IronChain && Done(civ, "KEY-4") && IronShareReach(civ) >= 0;

    private void InvalidateIronFuelHubAssignments()
    {
        _ironFuelHubAssignments = Array.Empty<int>();
        _ironLocalKitProducers = Array.Empty<bool>();
        _ironFuelHubAssignmentsReady = false;
    }

    /// <summary>
    /// The wood endowment visible to a prospective Iron smith. Forest at radii 4 through the charcoal reach is weighted most: it remains
    /// available to Iron after radius-3 local cutting, while haul cost falls with distance. Nearby forest still contributes, but at a lower
    /// weight because household and building uses compete for it. Growth adds an annual renewal signal so recovering forest remains viable.
    /// </summary>
    private Fix64 IronFuelCatchmentScore(int civ, int site, bool includeSharedReach = false)
    {
        int reach = Done(civ, "TRN-05") ? _bronzeConstants.CharcoalReachCarts : _bronzeConstants.CharcoalReach;
        if (includeSharedReach && IronFuelHubsEnabled(civ)) reach += IronShareReach(civ) + IronFuelSitingBuffer;
        Fix64 score = Fix64.Zero;
        foreach (int tile in ReachTiles(site, reach))
        {
            if (!IsForestTile(tile) || IsRivalTile(civ, tile)) continue;
            int distance = HexGrid.Distance(site, tile, _world.Width);
            Fix64 weight = distance <= Radius
                ? Fix64.FromRatio(1, 4)
                : Fix64.FromRatio(reach + 1 - distance, reach - Radius + 1);
            Fix64 standing = StandingWoodAvailableToIron(tile);
            Fix64 annualGrowth = _world.Tile(tile).WoodGrowthPerYear;
            score += (standing + annualGrowth) * weight;
        }
        return score;
    }

    private (Fix64 Local, Fix64 Shared) IronFuelFissionCatchmentScores(int civ, int site, bool reuseDuringResolution)
    {
        long key = ((long)civ << 32) | (uint)site;
        if (reuseDuringResolution && _ironFissionFuelScores.TryGetValue(key, out var cached) &&
            cached.Generation == _ironFissionFuelScoreGeneration)
            return (cached.Local, cached.Shared);

        int localReach = Done(civ, "TRN-05") ? _bronzeConstants.CharcoalReachCarts : _bronzeConstants.CharcoalReach;
        int sharedReach = localReach + IronShareReach(civ) + IronFuelSitingBuffer;
        Fix64 local = Fix64.Zero, shared = Fix64.Zero;
        foreach (int tile in ReachTiles(site, sharedReach))
        {
            if (!IsForestTile(tile) || IsRivalTile(civ, tile)) continue;
            int distance = HexGrid.Distance(site, tile, _world.Width);
            Fix64 standingAndGrowth = StandingWoodAvailableToIron(tile) + _world.Tile(tile).WoodGrowthPerYear;
            shared += standingAndGrowth * IronFuelCatchmentWeight(distance, sharedReach);
            if (distance <= localReach)
                local += standingAndGrowth * IronFuelCatchmentWeight(distance, localReach);
        }

        if (reuseDuringResolution)
            _ironFissionFuelScores[key] = (_ironFissionFuelScoreGeneration, local, shared);
        return (local, shared);
    }

    private static Fix64 IronFuelCatchmentWeight(int distance, int reach)
        => distance <= Radius
            ? Fix64.FromRatio(1, 4)
            : Fix64.FromRatio(reach + 1 - distance, reach - Radius + 1);

    /// <summary>
    /// Bounded preference used when an Iron-era daughter site is chosen. Food and political fit remain the base score; productive wood in
    /// the charcoal haul catchment can raise it by up to 30 percent.
    /// </summary>
    internal Fix64 IronFuelSitingMultiplier(int civ, int tile)
    {
        if (!IronFuelHubsEnabled(civ) || (uint)tile >= (uint)_world.TileCount) return Fix64.One;
        Fix64 fuelScore = IronFuelCatchmentScore(civ, tile, includeSharedReach: true);
        return Fix64.One + Fix64.Min(Fix64.FromRatio(3, 10), fuelScore / Fix64.FromInt(100));
    }

    /// <summary>
    /// Assigns a settlement to the highest-scoring local-maximum smith site it can directly share with. A hub must already have both a forge
    /// and smelter so it can make kits from supplied ore; local maxima keep every selected hub an actual producer even where a civilization's
    /// settlement graph is wider than one sharing radius. Assignments are derived once per season, need no serialized state, and use settlement
    /// id as a stable tie-break. If no reachable forest has stock or growth, production remains local as a fallback.
    /// </summary>
    private SettlementState IronFuelHubFor(SettlementState s)
    {
        if (!IronFuelHubsEnabled(s.Civilization) || (uint)s.Id >= (uint)_settlements.Count) return s;
        EnsureIronFuelHubAssignments();
        int hub = _ironFuelHubAssignments[s.Id];
        return (uint)hub < (uint)_settlements.Count ? _settlements[hub] : s;
    }

    private void EnsureIronFuelHubAssignments()
    {
        if (_ironFuelHubAssignmentsReady && _ironFuelHubAssignments.Length == _settlements.Count) return;

        int count = _settlements.Count;
        var scores = new Fix64[count];
        var live = new bool[count];
        var eligible = new bool[count];
        var localMaximum = new bool[count];
        var assignments = new int[count];
        for (int i = 0; i < count; i++)
        {
            SettlementState settlement = _settlements[i];
            assignments[i] = i;
            if (settlement.Metal is null || IsFreeFolk(settlement) || Population(settlement.Id) <= 0) continue;
            live[i] = true;
            eligible[i] = settlement.Metal is { Forges: > 0, Smelters: > 0 };
            scores[i] = IronFuelCatchmentScore(settlement.Civilization, settlement.SiteTile, includeSharedReach: true);
        }

        for (int i = 0; i < count; i++)
        {
            if (!eligible[i] || scores[i] <= Fix64.Zero) continue;
            SettlementState candidate = _settlements[i];
            int reach = IronShareReach(candidate.Civilization);
            bool isMaximum = true;
            for (int j = 0; j < count; j++)
            {
                if (i == j || !eligible[j]) continue;
                SettlementState other = _settlements[j];
                if (other.Civilization != candidate.Civilization ||
                    HexGrid.Distance(candidate.SiteTile, other.SiteTile, _world.Width) > reach) continue;
                if (scores[j] > scores[i] || (scores[j] == scores[i] && other.Id < candidate.Id))
                { isMaximum = false; break; }
            }
            localMaximum[i] = isMaximum;
        }

        for (int i = 0; i < count; i++)
        {
            if (!live[i]) continue;
            SettlementState settlement = _settlements[i];
            int reach = IronShareReach(settlement.Civilization);
            int best = -1;
            for (int j = 0; j < count; j++)
            {
                if (!localMaximum[j]) continue;
                SettlementState candidate = _settlements[j];
                if (candidate.Civilization != settlement.Civilization ||
                    HexGrid.Distance(settlement.SiteTile, candidate.SiteTile, _world.Width) > reach) continue;
                if (best < 0 || scores[j] > scores[best] || (scores[j] == scores[best] && candidate.Id < _settlements[best].Id)) best = j;
            }
            if (best >= 0) assignments[i] = best;
        }

        var localProducers = new bool[count];
        for (int i = 0; i < count; i++)
        {
            SettlementState settlement = _settlements[i];
            if (assignments[i] == i || settlement.Metal is not { Forges: > 0, Smelters: > 0 } m || m.ForestAtStart <= Fix64.Zero ||
                !(HasLocalIronOreSource(settlement) || IronStock(settlement, IronGood.Wrought) > Fix64.Zero ||
                  IronStock(settlement, IronGood.Steel) > Fix64.Zero || m.Goods[(int)MetalGood.Iron] > Fix64.Zero ||
                  m.Goods[(int)MetalGood.IronOre] > Fix64.Zero)) continue;
            localProducers[i] = IronWoodFactor(settlement, m) >= Fix64.One;
        }
        _ironFuelHubAssignments = assignments;
        _ironLocalKitProducers = localProducers;
        _ironFuelHubAssignmentsReady = true;
    }

    /// <summary>Adults of a settlement with no iron kit, or whose iron kit is about to wear out.</summary>
    private int IronKitsLacking(SettlementState s)
    {
        int lacking = 0;
        foreach (FigureState f in Residents(s.Id))
        {
            if (f.Age < 14) continue;
            if (Rank(f.Kit) < Rank(11) || f.KitLeft <= ExpectedSeasonWear) lacking++;
        }
        return lacking;
    }

    /// <summary>Adults who did tool work last season and lack a usable T11/T12 kit; sharing runs before the next season's assignments.</summary>
    private int IronToolWorkersLacking(SettlementState s)
    {
        int lacking = 0;
        foreach (FigureState f in Residents(s.Id))
        {
            if (f.Age < 14 || f.WorkThisSeason <= Fix64.Zero) continue;
            bool didToolWork = f.Job is EconomyJob.Farm or EconomyJob.Chop or EconomyJob.Gather or EconomyJob.Craft or EconomyJob.Build ||
                f.Task is MetalTask.Build or MetalTask.Mine or MetalTask.Charcoal or MetalTask.Smelt or MetalTask.SmeltArsenic;
            if (!didToolWork) continue;
            if (Rank(f.Kit) < Rank(11) || f.KitLeft <= ExpectedSeasonWear) lacking++;
        }
        return lacking;
    }

    /// <summary>Toolworkers from the previous season who still lack a usable Iron kit; available before this season's work is assigned.</summary>
    private int IronToolWorkersLackingLastSeason(SettlementState s)
    {
        int lacking = 0;
        foreach (FigureState f in Residents(s.Id))
        {
            if (f.Age < 14 || !f.WorkedWithToolLastSeason) continue;
            if (Rank(f.Kit) < Rank(11) || f.KitLeft <= ExpectedSeasonWear) lacking++;
        }
        return lacking;
    }

    /// <summary>Whether last season's usable Iron kit holders fell below the 70% floor for toolworkers.</summary>
    private bool IronToolWorkersBelowCoverageFloorLastSeason(SettlementState s)
    {
        int workers = 0, covered = 0;
        foreach (FigureState f in _figures)
        {
            if (f.SettlementId != s.Id || f.Age < 14 || !f.WorkedWithToolLastSeason) continue;
            workers++;
            if (Rank(f.Kit) >= Rank(11) && f.KitLeft > ExpectedSeasonWear) covered++;
        }
        return workers > 0 && covered < (workers * 7 + 9) / 10;
    }

    /// <summary>Reassigns an idle, service-positive Iron kit to a current tool worker who has no usable Iron tier.</summary>
    private void ReassignIdleIronKitsToToolWorkers(SettlementState s, Fix64[] toolWork)
    {
        var recipients = new List<int>();
        var donors = new List<int>();
        foreach (FigureState f in Residents(s.Id))
        {
            int i = f.Index;
            if (f.Age < 14) continue;
            if (toolWork[i] > Fix64.Zero && (f.Kit == 0 || f.KitLeft <= Fix64.Zero || Rank(f.Kit) < Rank(11)))
                recipients.Add(i);
            else if (toolWork[i] <= Fix64.Zero && f.Kit is 11 or 12 && f.KitLeft > Fix64.Zero)
                donors.Add(i);
        }
        if (recipients.Count == 0 || donors.Count == 0) return;

        recipients.Sort((a, b) =>
        {
            int byWork = toolWork[b].CompareTo(toolWork[a]);
            if (byWork != 0) return byWork;
            FigureState fa = _figures[a], fb = _figures[b];
            int byState = (fa.Kit == 0 ? 0 : fa.KitLeft <= Fix64.Zero ? 1 : 2)
                .CompareTo(fb.Kit == 0 ? 0 : fb.KitLeft <= Fix64.Zero ? 1 : 2);
            return byState != 0 ? byState : fa.Id.CompareTo(fb.Id);
        });
        // Give up the least remaining service first; all transferred wear stays with the kit.
        donors.Sort((a, b) => _figures[a].KitLeft.CompareTo(_figures[b].KitLeft));

        int moves = Math.Min(recipients.Count, donors.Count);
        for (int i = 0; i < moves; i++)
        {
            FigureState recipient = _figures[recipients[i]], donor = _figures[donors[i]];
            byte tier = donor.Kit;
            Fix64 left = donor.KitLeft;
            if (recipient.Kit is >= 8 and <= 10 && recipient.KitLeft > Fix64.Zero && _tierDefs[recipient.Kit] is { } old)
            {
                Fix64 copper = old.MetalPerKit * _bronzeConstants.RemeltShare;
                s.Metal!.Goods[(int)MetalGood.Copper] += copper;
                AddMetalStat(s.Civilization, StatRemeltCopper, copper);
            }
            if (recipient.Kit is 11 or 12)
                RecordIT6IronKitRetired(s.Civilization, s.Id, recipient.Kit, Fix64.One, "holder-redistribution");
            donor.Kit = 0;
            donor.KitLeft = Fix64.Zero;
            recipient.Kit = tier;
            recipient.KitLeft = left;
        }
    }

    private Fix64 IronKitsInStore(SettlementState s) => IronStock(s, IronGood.Kit11) + IronStock(s, IronGood.Kit12);

    /// <summary>A sister settlement this one can send goods to or take them from: same civilization, a living metal economy, within the sharing reach.</summary>
    private bool IronSister(SettlementState s, SettlementState other, int reach)
        => other != s && other.Civilization == s.Civilization && other.Metal is not null && !IsFreeFolk(other) && Population(other.Id) > 0 &&
           HexGrid.Distance(other.SiteTile, s.SiteTile, _world.Width) <= reach;

    /// <summary>Whether a settlement can relay kits through a hub's assigned Iron supply catchment.</summary>
    private bool IronCoverageRelayCandidate(SettlementState hub, SettlementState donor)
    {
        if (donor.Id == hub.Id) return true;
        int reach = Math.Max(IronShareReach(hub.Civilization), IronFuelPlanningReach(hub));
        return IronSister(hub, donor, reach) && HasLocalIronOreSource(donor);
    }

    /// <summary>Whether this site has its own workable iron source (in range, at a camp, or on its own land within mining reach).</summary>
    private bool HasLocalIronOreSource(SettlementState s)
        => HasLocalIronOreSourceAt(s.Civilization, s.SiteTile, s.Id);

    private bool HasLocalIronOreSourceAt(int civ, int siteTile, int settlementId)
    {
        foreach (int tile in RangeTiles(siteTile))
        {
            bool mineHead = settlementId >= 0 && _settlements[settlementId].Metal is { } m && m.MineHeads.Contains(tile);
            if (SourceBit(civ, tile) == SourceIron && MineRate(civ, tile, mineHead, out _) > Fix64.Zero) return true;
        }
        if (CampsForParent(settlementId) is { } camps)
            foreach (MiningCampState camp in camps)
                if (SourceBit(civ, camp.Tile) == SourceIron && MineRate(civ, camp.Tile, camp.MineHead, out _) > Fix64.Zero)
                    return true;
        foreach (int tile in ReachTiles(siteTile, MiningReach(civ, siteTile)))
            if (IsOwnTile(civ, tile) && SourceBit(civ, tile) == SourceIron && MineRate(civ, tile, false, out _) > Fix64.Zero) return true;
        return false;
    }

    /// <summary>
    /// Chooses one direct sister supplier for a wooded hub. Once fuel hubs are active, the ore catchment can use the hub's full planning
    /// reach; a local mine does not exclude a supplemental supplier when its output cannot meet the hub's kit demand. Active mines win,
    /// then the closest source, then settlement id. One supplier per hub avoids duplicating its ore target across nearby mine towns.
    /// </summary>
    private SettlementState? IronOreSupplierForHub(SettlementState hub)
    {
        if (!IronFuelHubsEnabled(hub.Civilization) || !Done(hub.Civilization, "MET-09") ||
            hub.Metal is not { Forges: > 0, Smelters: > 0 }) return null;
        if ((uint)hub.Id < (uint)_settlements.Count && ReferenceEquals(_settlements[hub.Id], hub))
        {
            if (_ironOreSupplierIdByHub.Length != _settlements.Count)
            {
                _ironOreSupplierIdByHub = new int[_settlements.Count];
                _ironOreSupplierGenerationByHub = new int[_settlements.Count];
                _ironOreSupplierGeneration = 1;
            }
            int index = hub.Id;
            if (_ironOreSupplierGenerationByHub[index] == _ironOreSupplierGeneration)
            {
                int supplierId = _ironOreSupplierIdByHub[index];
                return supplierId >= 0 ? _settlements[supplierId] : null;
            }
            SettlementState? selected = FindIronOreSupplierForHub(hub);
            _ironOreSupplierIdByHub[index] = selected?.Id ?? -1;
            _ironOreSupplierGenerationByHub[index] = _ironOreSupplierGeneration;
            return selected;
        }
        return FindIronOreSupplierForHub(hub);
    }

    private SettlementState? FindIronOreSupplierForHub(SettlementState hub)
    {
        int reach = Math.Max(IronShareReach(hub.Civilization), IronFuelPlanningReach(hub));
        SettlementState? best = null;
        bool bestDigging = false;
        int bestDistance = int.MaxValue;
        foreach (SettlementState candidate in _settlements)
        {
            if (!IronSister(hub, candidate, reach) || !HasLocalIronOreSource(candidate)) continue;
            bool digging = CanDig(candidate, MetalGood.IronOre);
            int distance = HexGrid.Distance(hub.SiteTile, candidate.SiteTile, _world.Width);
            if (best is null || digging && !bestDigging || digging == bestDigging &&
                (distance < bestDistance || distance == bestDistance && candidate.Id < best.Id))
            {
                best = candidate;
                bestDigging = digging;
                bestDistance = distance;
            }
        }
        return best;
    }

    /// <summary>Iron ore a hub can actually consume after its current bloom stock and ore store are counted.</summary>
    private Fix64 IronFuelOreNeed(SettlementState hub)
    {
        if (hub.Metal is not { } m) return Fix64.Zero;
        Fix64 bloomNeed = Fix64.Max(Fix64.Zero, IronBloomNeed(hub) - m.Goods[(int)MetalGood.Iron]);
        return Fix64.Max(Fix64.Zero, bloomNeed * Fix64.FromInt(4) - m.Goods[(int)MetalGood.IronOre]);
    }

    /// <summary>The current ore deficit of hubs for which this settlement is the sole selected local mine supplier.</summary>
    private Fix64 SisterIronOreDeficit(SettlementState supplier)
    {
        if (!IronFuelHubsEnabled(supplier.Civilization)) return Fix64.Zero;
        Fix64 need = Fix64.Zero;
        foreach (SettlementState hub in _settlements)
        {
            if (!IronSister(supplier, hub, Math.Max(IronShareReach(supplier.Civilization), IronFuelPlanningReach(hub))) ||
                IronFuelHubFor(hub).Id != hub.Id) continue;
            if (IronOreSupplierForHub(hub)?.Id == supplier.Id) need += IronFuelOreNeed(hub);
        }
        return need;
    }

    /// <summary>
    /// The iron kits assigned sister settlements within the sharing reach still lack (their adults without an iron kit, less kits they already
    /// hold). Before KEY-4 the existing forgeless-sister rule applies; after KEY-4 the catchment hub smiths for assigned sisters, including one
    /// that already has an idle forge. Zero without the sharing research (SOC-07 or GOV-04).
    /// </summary>
    private Fix64 SisterKitDeficit(SettlementState s)
    {
        int reach = IronShareReach(s.Civilization);
        if (reach < 0) return Fix64.Zero;
        bool hubs = IronFuelHubsEnabled(s.Civilization);
        if (hubs && IronFuelHubFor(s).Id != s.Id) return Fix64.Zero;
        Fix64 deficit = Fix64.Zero;
        foreach (SettlementState sister in _settlements)
        {
            if (!IronSister(s, sister, reach)) continue;
            if (hubs)
            {
                if (IronFuelHubFor(sister).Id != s.Id) continue;
                if (IronLocalKitProducer(sister)) continue;
            }
            else if (sister.Metal!.Forges > 0) continue;
            deficit += Fix64.Max(Fix64.Zero, Fix64.FromInt(IronKitsLacking(sister)) - IronKitsInStore(sister));
        }
        return deficit;
    }

    /// <summary>
    /// Before KEY-4, the bloom forge sisters without a mine still lack, which a local iron source smelts from their kit and store deficit.
    /// After KEY-4 this stays zero: raw ore is supplied to the catchment hub so bloomery fuel is burned at the wooded producer.
    /// </summary>
    private Fix64 SisterBloomDeficit(SettlementState s, MetalState m)
    {
        int reach = IronShareReach(s.Civilization);
        if (reach < 0 || ((m.Access & SourceIron) == 0 && !CanDig(s, MetalGood.IronOre))) return Fix64.Zero;
        // Once hubs are active, raw ore travels to the wood-rich hub; bloom is made where its charcoal catchment is.
        if (IronFuelHubsEnabled(s.Civilization)) return Fix64.Zero;
        Fix64 deficit = Fix64.Zero;
        foreach (SettlementState sister in _settlements)
        {
            if (!IronSister(s, sister, reach) || sister.Metal!.Forges <= 0) continue;
            if (CanDig(sister, MetalGood.IronOre)) continue; // it digs iron now; a deposit it merely could open a camp on does not count
            deficit += Fix64.Max(Fix64.Zero, IronBloomNeed(sister) - sister.Metal.Goods[(int)MetalGood.Iron]);
        }
        return deficit * IronWoodFactor(s, m);
    }

    /// <summary>
    /// Moves Iron kits and bloom between sister settlements of a civilization (called from <c>ShareMetals</c> in the Iron chapter, after the Bronze goods):
    /// whole kits, best tier first, serve current tool workers before the broader adult target; bloom goes to a production hub that lacks its own iron source.
    /// Nothing is created: each move debits the donor as it credits the receiver.
    /// </summary>
    private void ShareIronGoods(int civ, int reach, int season)
    {
        // Raw ore moves to the wooded hub; the bloomery and forge both consume charcoal there.
        for (int r = 0; r < _settlements.Count; r++)
        {
            SettlementState hub = _settlements[r];
            if (hub.Civilization != civ || hub.Metal is not { } hm || IsFreeFolk(hub) || Population(hub.Id) == 0 ||
                IronFuelHubFor(hub).Id != hub.Id) continue;
            SettlementState? supplier = IronOreSupplierForHub(hub);
            if (supplier?.Metal is not { } sm) continue;
            Fix64 need = IronFuelOreNeed(hub);
            Fix64 localReserve = IronFuelHubFor(supplier).Id == supplier.Id ? IronFuelOreNeed(supplier) : Fix64.Zero;
            Fix64 surplus = Fix64.Max(Fix64.Zero, sm.Goods[(int)MetalGood.IronOre] - localReserve);
            Fix64 move = Fix64.Min(need, surplus);
            if (move <= Epsilon) continue;
            sm.Goods[(int)MetalGood.IronOre] -= move;
            hm.Goods[(int)MetalGood.IronOre] += move;
            RecordSupplyTransfer(supplier.Id, hub.Id, MetalGoodId(MetalGood.IronOre), move);
            int extraHaulDistance = Math.Max(0, HexGrid.Distance(supplier.SiteTile, hub.SiteTile, _world.Width) - IronShareReach(civ));
            if (extraHaulDistance > 0)
            {
                Fix64 haulDivisor = Done(civ, "TRN-05") ? Fix64.FromInt(5) : Fix64.One;
                Fix64 manualHaulPerLitre = HaulPerLitreTile * extraHaulDistance / haulDivisor * FiefHorseHaulFactor(supplier);
                Fix64 truckHaulPerLitre = ModernTruckHaul(supplier, manualHaulPerLitre, extraHaulDistance, out Fix64 truckFuelPerLitre);
                Fix64 truckFuelAvailable = truckFuelPerLitre > Fix64.Zero ? ModernStock(supplier, ModernGood.Fuel) : Fix64.Zero;
                Fix64 motorizedMove = truckFuelPerLitre > Fix64.Zero
                    ? Fix64.Min(move, truckFuelAvailable / truckFuelPerLitre)
                    : Fix64.Zero;
                Fix64 manualMove = move - motorizedMove;
                Fix64 haulLabor = motorizedMove * truckHaulPerLitre + manualMove * manualHaulPerLitre;
                if (motorizedMove > Fix64.Zero)
                {
                    Fix64 fuelUsed = motorizedMove * truckFuelPerLitre;
                    AddStock(supplier, ModernSlot(ModernGood.Fuel), -fuelUsed);
                    RecordModernMotorFuelUse(supplier, fuelUsed);
                }
                AddMetalStat(civ, StatMetalLabor, haulLabor);
                RecordIT6OreHaul(civ, haulLabor, ironOre: true);
            }
        }

        ShareIronKitStock(civ, reach, toolWorkersOnly: true, season);
        ShareIronKitStock(civ, reach, toolWorkersOnly: false, season);
        ShareIdleIronKitHolders(civ, reach, season);

        for (int r = 0; r < _settlements.Count; r++)
        {
            SettlementState receiver = _settlements[r];
            if (receiver.Civilization != civ || receiver.Metal is not { Forges: > 0 } rm || IsFreeFolk(receiver) || Population(receiver.Id) == 0) continue;
            if (IronFuelHubsEnabled(civ) && IronFuelHubFor(receiver).Id != receiver.Id) continue;
            if (IronFuelHubsEnabled(civ) && IronOreSupplierForHub(receiver) is not null) continue;
            if (CanDig(receiver, MetalGood.IronOre)) continue;
            Fix64 need = IronBloomNeed(receiver) - rm.Goods[(int)MetalGood.Iron];
            for (int d = 0; d < _settlements.Count && need > Epsilon; d++)
            {
                if (d == r || !IronSister(receiver, _settlements[d], reach)) continue;
                SettlementState donor = _settlements[d];
                Fix64 surplus = donor.Metal!.Goods[(int)MetalGood.Iron] - IronBloomNeed(donor);
                Fix64 move = Fix64.Min(need, surplus);
                if (move <= Epsilon) continue;
                donor.Metal.Goods[(int)MetalGood.Iron] -= move;
                rm.Goods[(int)MetalGood.Iron] += move;
                RecordSupplyTransfer(donor.Id, receiver.Id, MetalGoodId(MetalGood.Iron), move);
                need -= move;
            }
        }
    }

    private void ShareIronKitStock(int civ, int reach, bool toolWorkersOnly, int season)
    {
        for (int r = 0; r < _settlements.Count; r++)
        {
            SettlementState receiver = _settlements[r];
            if (receiver.Civilization != civ || receiver.Metal is null || IsFreeFolk(receiver) || Population(receiver.Id) == 0) continue;
            int receiverNeed = toolWorkersOnly ? IronToolWorkersLacking(receiver) : IronKitsLacking(receiver);
            Fix64 need = Fix64.Max(Fix64.Zero, Fix64.FromInt(receiverNeed) - IronKitsInStore(receiver));
            for (int d = 0; d < _settlements.Count && need >= Fix64.One; d++)
            {
                if (d == r || !IronSister(receiver, _settlements[d], reach)) continue;
                SettlementState donor = _settlements[d];
                int donorNeed = toolWorkersOnly ? IronToolWorkersLacking(donor) : IronKitsLacking(donor);
                Fix64 surplus = IronKitsInStore(donor) - Fix64.FromInt(donorNeed);
                for (int t = 12; t >= 11 && surplus >= Fix64.One && need >= Fix64.One; t--)
                {
                    IronGood kit = t == 12 ? IronGood.Kit12 : IronGood.Kit11;
                    Fix64 move = Fix64.FromInt(Fix64.Min(Fix64.Min(need, surplus), IronStock(donor, kit)).FloorToInt());
                    if (move <= Fix64.Zero) continue;
                    AddStock(donor, IronSlot(kit), -move);
                    AddStock(receiver, IronSlot(kit), move);
                    RecordSupplyTransfer(donor.Id, receiver.Id, IronGoodId(kit), move);
                    RecordIT6KitTransfer(donor, receiver, t, move, season, holderTransfer: false);
                    need -= move;
                    surplus -= move;
                }
            }
        }
    }

    /// <summary>
    /// Moves one idle, service-positive holder to a sister settlement with recent tool work but no idle Iron holder.
    /// The receiver keeps the kit on an otherwise idle adult when possible; a settlement with no spare adult can
    /// receive it directly on a recent toolworker who lacks a live Iron kit.
    /// </summary>
    private void ShareIdleIronKitHolders(int civ, int reach, int season)
    {
        for (int r = 0; r < _settlements.Count; r++)
        {
            SettlementState receiver = _settlements[r];
            if (receiver.Civilization != civ || receiver.Metal is null || IsFreeFolk(receiver) || Population(receiver.Id) == 0) continue;
            bool hasRecentToolWork = false;
            bool hasIdleIronHolder = false;
            bool hasServicePositiveIronHolder = false;
            int servicePositiveIronHolderCount = 0;
            int reserveFigure = -1;
            int uncoveredToolWorker = -1;
            int receiverAdultCohort = 0;
            int receiverRecentToolWorkers = 0;
            int coveredRecentToolWorkers = 0;
            var uncoveredToolWorkers = new List<int>();
            var idleUnkittedAdults = new List<int>();
            foreach (FigureState figure in Residents(receiver.Id))
            {
                int i = figure.Index;
                if (figure.Age < 14) continue;
                receiverAdultCohort++;
                hasRecentToolWork |= figure.WorkedWithToolLastSeason;
                bool hasServicePositiveIronKit = (figure.Kit is 11 or 12) && figure.KitLeft > Fix64.Zero;
                bool hasUsableIronKitForNextSeason = hasServicePositiveIronKit && figure.KitLeft > ExpectedSeasonWear;
                if (figure.WorkedWithToolLastSeason)
                {
                    receiverRecentToolWorkers++;
                    if (hasUsableIronKitForNextSeason) coveredRecentToolWorkers++;
                }
                hasServicePositiveIronHolder |= hasServicePositiveIronKit;
                if (hasServicePositiveIronKit) servicePositiveIronHolderCount++;
                if (!figure.WorkedWithToolLastSeason && hasServicePositiveIronKit)
                    hasIdleIronHolder = true;
                if (!figure.WorkedWithToolLastSeason && figure.Kit is not (11 or 12))
                {
                    if (reserveFigure < 0) reserveFigure = i;
                    idleUnkittedAdults.Add(i);
                }
                if (figure.WorkedWithToolLastSeason && !hasUsableIronKitForNextSeason)
                {
                    if (uncoveredToolWorker < 0) uncoveredToolWorker = i;
                    uncoveredToolWorkers.Add(i);
                }
            }
            bool recentFissionDaughterCoverageGap = receiver.Fissions == 0 &&
                season - receiver.LastFissionSeason is >= 0 and <= 12 && IronToolWorkersLacking(receiver) > 0;
            bool largeRelayRebound = receiverRecentToolWorkers >= 40 && Population(receiver.Id) >= 110 &&
                !IronLocalKitProducer(receiver);
            SettlementState receiverHub = IronFuelHubsEnabled(civ) ? IronFuelHubFor(receiver) : receiver;
            bool largeHubCoveragePreparation = receiverRecentToolWorkers > 0 &&
                (Population(receiver.Id) >= 110 || receiverAdultCohort >= 30) &&
                receiverHub.Id != receiver.Id && !IronLocalKitProducer(receiver);
            int projectedToolWorkers = Math.Max(receiverRecentToolWorkers + (largeRelayRebound ? 3 : 2),
                largeHubCoveragePreparation ? receiverAdultCohort : 0);
            int projectedCoverageFloor = projectedToolWorkers * 7 / 10 +
                (projectedToolWorkers * 7 % 10 == 0 ? 0 : 1);
            int directCoverageTarget = Math.Min(receiverRecentToolWorkers, projectedCoverageFloor);
            int receiverCurrentCoverageFloor = (receiverRecentToolWorkers * 7 + 9) / 10;
            bool receiverNeedsCurrentCoverage = receiverRecentToolWorkers > 0 &&
                coveredRecentToolWorkers < receiverCurrentCoverageFloor;
            bool receiverNeedsProjectedCoverage = coveredRecentToolWorkers < directCoverageTarget ||
                (projectedCoverageFloor > receiverRecentToolWorkers && reserveFigure >= 0);
            // A relay-only site can already meet its current floor yet still have one idle adult
            // available to hold the single kit needed for its projected two-worker rebound.
            bool relayOnlyProjectedCoverage = !IronLocalKitProducer(receiver) && !largeHubCoveragePreparation &&
                !hasIdleIronHolder && projectedCoverageFloor > receiverRecentToolWorkers && reserveFigure >= 0;
            bool freshDaughterCoverageSeed = recentFissionDaughterCoverageGap &&
                !hasServicePositiveIronHolder && uncoveredToolWorkers.Count > 0;
            // A small site can pause tool work after establishing its Iron route, then resume with
            // a larger cohort before a new toolworker exists to trigger sharing. While that route
            // marker is fresh, stage only the missing idle holders for its projected floor.
            bool recentlyRelayedRouteRecovery = !hasRecentToolWork && receiverNeedsProjectedCoverage &&
                reserveFigure >= 0 && servicePositiveIronHolderCount < projectedCoverageFloor &&
                season - receiver.LastIronHolderShareSeason is >= 1 and <= 12;
            bool receiverNeedsCoverageRelay = receiverNeedsCurrentCoverage ||
                largeHubCoveragePreparation && receiverNeedsProjectedCoverage || recentlyRelayedRouteRecovery ||
                relayOnlyProjectedCoverage;
            int coverageSupplyHubId = -1;
            // A receiver below its live 70% floor may need the same assigned Iron supply chain
            // that already serves its hub, even when that route is longer than social sharing.
            // Keep the entire local-mine candidate set eligible: the single preferred ore supplier
            // may change as mines start or stop digging within the receiver's coverage window.
            if (receiverNeedsCoverageRelay && IronFuelHubsEnabled(civ)) coverageSupplyHubId = receiverHub.Id;
            if ((!hasRecentToolWork && !recentlyRelayedRouteRecovery) ||
                (hasIdleIronHolder && !receiverNeedsCoverageRelay)) continue;

            // Existing route holders normally gate a batch top-up. A fresh fission daughter
            // with uncovered recent toolworkers may seed its current 70% floor at once, so a
            // single first handoff does not consume the whole 12-season response window.
            // Ordinary idle adults can still seed other receivers one holder at a time.
            bool coverageTopUp = receiverNeedsProjectedCoverage &&
                (hasServicePositiveIronHolder || freshDaughterCoverageSeed);
            int recipientFigure = reserveFigure >= 0 ? reserveFigure :
                hasServicePositiveIronHolder ? uncoveredToolWorker : -1;
            int directTransfersNeeded = Math.Max(0, directCoverageTarget - coveredRecentToolWorkers);
            // Aim for the 70% floor after two more workers join, while assigning all available
            // current uncovered workers first. If that projected floor exceeds the current
            // cohort, keep one additional holder on an idle adult when one is available.
            int reboundBufferNeed = recentlyRelayedRouteRecovery
                ? projectedCoverageFloor - servicePositiveIronHolderCount
                : projectedCoverageFloor - coveredRecentToolWorkers - directTransfersNeeded;
            int reboundBufferTransfersNeeded = coverageTopUp
                ? Math.Min(idleUnkittedAdults.Count, Math.Max(0, reboundBufferNeed))
                : 0;
            if (!largeHubCoveragePreparation)
                reboundBufferTransfersNeeded = Math.Min(1, reboundBufferTransfersNeeded);
            int transfersNeeded = coverageTopUp
                ? directTransfersNeeded + reboundBufferTransfersNeeded
                : 1;
            if (transfersNeeded <= 0 || (!coverageTopUp && recipientFigure < 0) ||
                (coverageTopUp && uncoveredToolWorkers.Count == 0 && reboundBufferTransfersNeeded == 0)) continue;
            int nextUncoveredWorker = 0;
            int nextIdleUnkittedAdult = 0;
            for (int d = 0; d < _settlements.Count; d++)
            {
                if (transfersNeeded <= 0) break;
                if (d == r) continue;
                SettlementState donor = _settlements[d];
                bool directSister = IronSister(receiver, donor, reach);
                bool coverageSupplyLink = receiverNeedsCoverageRelay &&
                    coverageSupplyHubId >= 0 &&
                    IronCoverageRelayCandidate(_settlements[coverageSupplyHubId], donor);
                if (!directSister && !coverageSupplyLink) continue;
                bool hadActiveIronToolWorkersLastSeason = false;
                int recentToolWorkers = 0;
                int donorCoveredRecentToolWorkers = 0;
                int servicePositiveIronHolders = 0;
                foreach (FigureState figure in Residents(donor.Id))
                {
                    if (figure.Age < 14) continue;
                    if (figure.WorkedWithToolLastSeason)
                    {
                        recentToolWorkers++;
                        if (figure.Kit is 11 or 12 && figure.KitLeft > Fix64.Zero)
                        {
                            donorCoveredRecentToolWorkers++;
                            hadActiveIronToolWorkersLastSeason = true;
                        }
                    }
                    if (figure.Kit is 11 or 12 && figure.KitLeft > Fix64.Zero)
                        servicePositiveIronHolders++;
                }
                bool recentFissionDaughterDonor = donor.Fissions == 0 &&
                    season - donor.LastFissionSeason is >= 0 and <= 12;
                if (recentFissionDaughterDonor) continue;
                int donorCurrentCoverageFloor = (recentToolWorkers * 7 + 9) / 10;
                if (recentToolWorkers > 0 && donorCoveredRecentToolWorkers < donorCurrentCoverageFloor) continue;
                bool recentlyFissionedDonor = donor.Fissions > 0 &&
                    season - donor.LastFissionSeason is >= 0 and <= 12;
                // A settlement may have other tool work, or a large unassigned holder pool,
                // before its Iron route has actually served a worker. Keep those kits local
                // until an Iron-equipped worker establishes that the surplus is idle. During
                // the route ramp, retain a second additional holder for larger recent cohorts.
                // In a larger town with a small recent cohort, keep its last spare for a worker
                // rebound. After a recent fission, do the same when the active cohort is larger;
                // the split can leave a just-large-enough reserve that would otherwise be shared.
                // Smaller towns keep the existing reserve so they can supply under-covered sisters.
                if (!hadActiveIronToolWorkersLastSeason) continue;
                // Start with one spare holder for compact donors; the projected-coverage branch
                // below adds route growth and attrition reserves when the donor already covers workers.
                bool largeLowCohortDonor = Population(donor.Id) >= 20 && recentToolWorkers <= 5;
                int growthBuffer = recentToolWorkers >= 3 && Population(donor.Id) >= 20 ? 2 : 1;
                // Fission can temporarily shrink the parent's recent worker count even though
                // those workers are likely to rebound. Keep two holders beyond the reduced cohort
                // throughout the 12-season post-split window before relaying any further spare.
                if (recentlyFissionedDonor)
                    growthBuffer = Math.Max(growthBuffer, 2);
                // Towns with only three to five recent toolworkers can still rebound sharply
                // during a route window. Keep a wider local reserve before letting them relay
                // their idle holders; otherwise one season's small cohort can understate the
                // coverage needed by the next season's working cohort.
                if (largeLowCohortDonor && recentToolWorkers >= 3)
                    growthBuffer = Math.Max(growthBuffer, 4);
                bool lastReboundHolder = Population(donor.Id) >= 20 &&
                    servicePositiveIronHolders == recentToolWorkers + growthBuffer + 1 &&
                    (recentToolWorkers <= 2 || donor.Fissions > 0 &&
                        season - donor.LastFissionSeason is >= 0 and <= 12);
                if (lastReboundHolder)
                    growthBuffer++;
                int minimumHolderReserve = recentToolWorkers + growthBuffer;
                // A daughter that is still establishing its first tool route may need one more
                // holder from a sister; retain at least one donor spare beyond recent toolworkers.
                if (recentFissionDaughterCoverageGap && !largeLowCohortDonor &&
                    minimumHolderReserve > recentToolWorkers + 1)
                    minimumHolderReserve--;
                int donorProjectedGrowthBuffer = growthBuffer;
                // When filling a sister's projected coverage, a donor that currently meets
                // its own 70% floor may share only above its own projected floor. Compact
                // donors keep an extra holder for within-window attrition; recent splits and
                // known rebound boundaries retain their existing reserve.
                if (receiverNeedsProjectedCoverage && recentToolWorkers > 0 &&
                    donorCoveredRecentToolWorkers * 10 >= recentToolWorkers * 7)
                {
                    int currentCoverageFloor = (recentToolWorkers * 7 + 9) / 10;
                    bool compactDonorNeedsProjectedReserve = Population(donor.Id) < 20;
                    // Compact import-dependent sites face the same two-worker route rebound
                    // as receivers and need one holder to absorb a death or replacement during
                    // the window. Keep both in their reserve before relaying a sister's kit.
                    donorProjectedGrowthBuffer += compactDonorNeedsProjectedReserve ? 1 : 0;
                    int projectedDonorCoverageFloor = ((recentToolWorkers + donorProjectedGrowthBuffer) * 7 + 9) / 10;
                    int recentReboundReserve = lastReboundHolder || recentlyFissionedDonor ||
                        largeLowCohortDonor && recentToolWorkers >= 3
                        ? recentToolWorkers + growthBuffer
                        : compactDonorNeedsProjectedReserve ? projectedDonorCoverageFloor + 1 : 0;
                    minimumHolderReserve = Math.Max(currentCoverageFloor, recentReboundReserve);
                }
                if (servicePositiveIronHolders <= minimumHolderReserve) continue;
                var donors = new List<int>();
                foreach (FigureState figure in Residents(donor.Id))
                {
                    if (figure.Age >= 14 && !figure.WorkedWithToolLastSeason &&
                        figure.Kit is 11 or 12 && figure.KitLeft > Fix64.Zero)
                        donors.Add(figure.Index);
                }
                donors.Sort((a, b) =>
                {
                    int byTier = _figures[b].Kit.CompareTo(_figures[a].Kit);
                    if (byTier != 0) return byTier;
                    int byWear = _figures[a].KitLeft.CompareTo(_figures[b].KitLeft);
                    return byWear != 0 ? byWear : _figures[a].Id.CompareTo(_figures[b].Id);
                });
                int donorCapacity = Math.Min(donors.Count, servicePositiveIronHolders - minimumHolderReserve);
                int moves = Math.Min(transfersNeeded, donorCapacity);
                bool lowCohortLargeDonor = largeLowCohortDonor;
                // The cooldown protects a rebound-prone donor from repeated relay depletion.
                // Allow another transfer when a sister is currently below the I-T2 floor; the
                // donor's reserve and holder-pool rebound floor still cap every such transfer.
                if (lowCohortLargeDonor && season - donor.LastIronHolderShareSeason <= 12 &&
                    !receiverNeedsCoverageRelay) continue;
                if (lowCohortLargeDonor)
                {
                    // Large, low-cohort settlements can rebound sharply within one I-T2
                    // window. Keep 70% of their current holder pool plus one projected
                    // worker, and don't draw it down again during that 12-season window.
                    int reboundReserve = ((servicePositiveIronHolders + 1) * 7 + 9) / 10;
                    moves = Math.Min(moves, Math.Max(0, servicePositiveIronHolders - reboundReserve));
                }
                for (int moveIndex = 0; moveIndex < moves; moveIndex++)
                {
                    int recipientIndex;
                    if (coverageTopUp && nextUncoveredWorker < uncoveredToolWorkers.Count)
                        recipientIndex = uncoveredToolWorkers[nextUncoveredWorker++];
                    else if (coverageTopUp && nextIdleUnkittedAdult < reboundBufferTransfersNeeded)
                        recipientIndex = idleUnkittedAdults[nextIdleUnkittedAdult++];
                    else if (!coverageTopUp)
                        recipientIndex = recipientFigure;
                    else
                        break;
                    FigureState recipient = _figures[recipientIndex];
                    FigureState donorFigure = _figures[donors[moveIndex]];
                    byte tier = donorFigure.Kit;
                    Fix64 left = donorFigure.KitLeft;
                    RecordIT2KitShareDecision(season, donor, receiver, recentToolWorkers, donorCoveredRecentToolWorkers,
                        servicePositiveIronHolders, donorProjectedGrowthBuffer, minimumHolderReserve, donorCapacity, moves,
                        receiverRecentToolWorkers, coveredRecentToolWorkers, projectedToolWorkers, projectedCoverageFloor,
                        receiverNeedsProjectedCoverage, hasIdleIronHolder);
                    if (recipient.Kit is >= 8 and <= 10 && recipient.KitLeft > Fix64.Zero && _tierDefs[recipient.Kit] is { } old)
                    {
                        Fix64 copper = old.MetalPerKit * _bronzeConstants.RemeltShare;
                        receiver.Metal.Goods[(int)MetalGood.Copper] += copper;
                        AddMetalStat(civ, StatRemeltCopper, copper);
                    }
                    if (recipient.Kit is 11 or 12)
                        RecordIT6IronKitRetired(civ, receiver.Id, recipient.Kit, Fix64.One, "holder-share-replacement");
                    donorFigure.Kit = 0;
                    donorFigure.KitLeft = Fix64.Zero;
                    recipient.Kit = tier;
                    recipient.KitLeft = left;
                    RecordIT6KitTransfer(donor, receiver, tier, Fix64.One, season, holderTransfer: true);
                    receiver.LastIronHolderShareSeason = season;
                    transfersNeeded--;
                }
                if (moves > 0 && lowCohortLargeDonor)
                    donor.LastIronHolderShareSeason = season;
            }
        }
    }

    /// <summary>Wrought iron in one T11 kit (docs/MVP/26 §2.3).</summary>
    private static readonly Fix64 WroughtPerKit = Fix64.FromRatio(8, 100);

    /// <summary>Iron bloom in one T11 kit: 0.08 wrought, and a forge batch turns 0.5 bloom into 0.4 wrought (docs/MVP/26 §2.3).</summary>
    private static readonly Fix64 BloomPerKit = Fix64.FromRatio(1, 10);
    /// <summary>Bloom iron per T12 kit: 0.15 steel requires 0.15 wrought, or 0.1875 bloom through the forge and bloomery recipes.</summary>
    private static readonly Fix64 BloomPerSteelKit = Fix64.FromRatio(3, 16);

    /// <summary>
    /// A settlement that sells iron under a compact keeps a bloom reserve of a litre per 20 people on top of its own chain's need, so a
    /// caravan has a surplus to carry. Only a settlement that can dig iron (or has a camp on it) makes one.
    /// </summary>
    private void IronExportWant(SettlementState s, MetalState m, MetalPlan plan, int pop)
    {
        if (!IronChain) return;
        // Bloom for forge sisters that have no iron of their own, smelted here.
        plan.Terminal[MetalSlot(MetalGood.Iron)] += SisterBloomDeficit(s, m);
        if (IronTrade is not { } trade || !trade.SellsIron(s.Civilization)) return;
        if ((m.Access & SourceIron) == 0 && !CanDig(s, MetalGood.IronOre)) return;
        plan.Terminal[MetalSlot(MetalGood.Iron)] += Fix64.FromRatio(pop, 20) * IronWoodFactor(s, m);
    }

    /// <summary>
    /// What a settlement needs of iron bloom for its own replacement kits: the kits it lacks (adults with no iron kit or one about to wear out,
    /// less kits in store), less the bloom already represented by wrought iron or, after MET-10, steel in store. T12 needs more bloom iron
    /// than T11 because its steel input consumes 0.15 wrought per kit.
    /// </summary>
    private Fix64 IronBloomNeed(SettlementState s)
    {
        if (!Done(s.Civilization, "MET-09")) return Fix64.Zero;
        if (IronFuelHubsEnabled(s.Civilization) && IronFuelHubFor(s).Id != s.Id) return Fix64.Zero;
        Fix64 kits = Fix64.Max(Fix64.Zero, Fix64.FromInt(IronKitsLacking(s)) - IronKitsInStore(s)) + SisterKitDeficit(s);
        bool steel = Done(s.Civilization, "MET-10");
        Fix64 inStore = IronStock(s, IronGood.Wrought) * Fix64.FromRatio(5, 4) +
            (steel ? IronStock(s, IronGood.Steel) * Fix64.FromRatio(5, 4) : Fix64.Zero);
        return Fix64.Max(Fix64.Zero, kits * (steel ? BloomPerSteelKit : BloomPerKit) - inStore);
    }

    internal bool FixtureIsIronFuelHub(int settlementIndex)
    {
        if ((uint)settlementIndex >= (uint)_settlements.Count) throw new ArgumentOutOfRangeException(nameof(settlementIndex));
        return !IronFuelHubsEnabled(_settlements[settlementIndex].Civilization) ||
            IronFuelHubFor(_settlements[settlementIndex]).Id == _settlements[settlementIndex].Id;
    }

    internal int FixtureIronFuelHubAssignment(int settlementIndex)
    {
        if ((uint)settlementIndex >= (uint)_settlements.Count) throw new ArgumentOutOfRangeException(nameof(settlementIndex));
        return IronFuelHubFor(_settlements[settlementIndex]).Id;
    }

    internal bool FixtureHasLocalIronOreSource(int settlementIndex)
        => HasLocalIronOreSource(_settlements[settlementIndex]);

    internal bool FixtureHasLocalIronOreSourceAt(int civ, int siteTile)
        => HasLocalIronOreSourceAt(civ, siteTile, settlementId: -1);

    internal int FixtureIronOreSupplierForHub(int settlementIndex)
        => IronOreSupplierForHub(_settlements[settlementIndex])?.Id ?? -1;

    internal Fix64 FixtureIronFuelOreNeed(int settlementIndex) => IronFuelOreNeed(_settlements[settlementIndex]);

    internal void FixtureShareIronGoods(int civ) => ShareIronGoods(civ, IronShareReach(civ), season: 0);

    internal bool FixtureIronLocalKitProducer(int settlementIndex)
    {
        if ((uint)settlementIndex >= (uint)_settlements.Count) throw new ArgumentOutOfRangeException(nameof(settlementIndex));
        return IronLocalKitProducer(_settlements[settlementIndex]);
    }

    internal Fix64 FixtureIronFuelCatchmentScore(int settlementIndex)
    {
        if ((uint)settlementIndex >= (uint)_settlements.Count) throw new ArgumentOutOfRangeException(nameof(settlementIndex));
        SettlementState s = _settlements[settlementIndex];
        return IronFuelCatchmentScore(s.Civilization, s.SiteTile);
    }

    internal Fix64 FixtureIronFuelSitingMultiplier(int civ, int tile) => IronFuelSitingMultiplier(civ, tile);

    internal Fix64 FixtureIronFuelCatchmentScoreAt(int civ, int tile) => IronFuelCatchmentScore(civ, tile);

    internal int FixtureIronFuelCharcoalReach(int settlementIndex) => IronFuelCharcoalReach(_settlements[settlementIndex]);

    internal int FixtureIronFuelHaulDistanceToTile(int settlementIndex, int tile)
    {
        SettlementState s = _settlements[settlementIndex];
        foreach ((int sourceTile, int haulDistance) in IronFuelWoodSources(s, IronFuelCharcoalReach(s)))
            if (sourceTile == tile) return haulDistance;
        return -1;
    }

    /// <summary>
    /// Hands the settlement's Iron kits to its adults (docs/MVP/26 §2.2): current tool workers who lack an Iron tier first, then other adults who
    /// lack an Iron tier, then T11 holders needing an early T12 upgrade. Within each group, no-kit and worn-kit holders precede other candidates;
    /// each gets the best Iron tier in store that beats what they carry. Bronze kits remelt as the E3 rule does; Iron kits are never refunded.
    /// The kit moves from store to figure, so it exists once.
    /// </summary>
    private void IssueIronKits(SettlementState s, MetalState m, Fix64[] toolWork)
    {
        if (m.IronGoods is null) return;
        int civ = s.Civilization;
        int top = Done(civ, "MET-10") ? 12 : Done(civ, "MET-09") ? 11 : 0;
        if (top == 0) return;
        var order = new List<int>();
        foreach (FigureState f in Residents(s.Id))
        {
            int i = f.Index;
            if (f.Age < 14) continue;
            if (f.Kit == 0 || f.KitLeft <= Fix64.Zero || Rank(f.Kit) < Rank(top)) order.Add(i);
        }
        order.Sort((a, b) =>
        {
            FigureState fa = _figures[a], fb = _figures[b];
            // The balance target is coverage of actual tool workers. When stock is scarce, give current tool workers an Iron kit before
            // adults not assigned to tool work; among existing T11 holders, keep upgrades behind adults who still lack any Iron tier.
            bool aNeedsIron = fa.Kit == 0 || fa.KitLeft <= Fix64.Zero || Rank(fa.Kit) < Rank(11);
            bool bNeedsIron = fb.Kit == 0 || fb.KitLeft <= Fix64.Zero || Rank(fb.Kit) < Rank(11);
            int pa = aNeedsIron ? (toolWork[a] > Fix64.Zero ? 0 : 1) : (toolWork[a] > Fix64.Zero ? 2 : 3);
            int pb = bNeedsIron ? (toolWork[b] > Fix64.Zero ? 0 : 1) : (toolWork[b] > Fix64.Zero ? 2 : 3);
            if (pa != pb) return pa.CompareTo(pb);
            int byState = (fa.Kit == 0 ? 0 : fa.KitLeft <= Fix64.Zero ? 1 : 2)
                .CompareTo(fb.Kit == 0 ? 0 : fb.KitLeft <= Fix64.Zero ? 1 : 2);
            if (byState != 0) return byState;
            int byLeft = fa.KitLeft.CompareTo(fb.KitLeft);
            return byLeft != 0 ? byLeft : fa.Id.CompareTo(fb.Id);
        });
        foreach (int i in order)
        {
            FigureState f = _figures[i];
            int give = 0;
            for (int t = top; t >= 11; t--)
            {
                if (IronStock(s, t == 12 ? IronGood.Kit12 : IronGood.Kit11) < Fix64.One) continue;
                if (f.Kit != 0 && f.KitLeft > Fix64.Zero && Rank(t) <= Rank(f.Kit)) continue;
                give = t;
                break;
            }
            if (give == 0) continue;
            int oldTier = f.Kit;
            Fix64 oldLeft = f.KitLeft;
            if (f.Kit is >= 8 and <= 10 && f.KitLeft > Fix64.Zero && _tierDefs[f.Kit] is { } old)
            {
                Fix64 copper = old.MetalPerKit * _bronzeConstants.RemeltShare;
                m.Goods[(int)MetalGood.Copper] += copper;
                AddMetalStat(civ, StatRemeltCopper, copper);
            }
            AddStock(s, IronSlot(give == 12 ? IronGood.Kit12 : IronGood.Kit11), -Fix64.One);
            RecordIT6IronKitIssued(s, give, oldTier, oldLeft);
            f.Kit = (byte)give;
            f.KitLeft = ServiceOf(give);
        }
    }

    // ---- recipes --------------------------------------------------------------------------------

    /// <summary>
    /// Finishes planned T12 kits from steel already on hand before the current season makes more steel.
    /// In a thin settlement the pooled metal work can run out while the normal recipe order converts a
    /// small steel reserve into another fraction; prioritizing the issue kit first lets existing steel
    /// cover current tool workers without increasing the seasonal labor or fuel budget.
    /// </summary>
    private Fix64 PrioritizeExistingIronKit12(SettlementState s, MetalState m, MetalPlan plan,
        ref Fix64 metalPool, ref Fix64 craftPool)
    {
        if (!IronChain || !Done(s.Civilization, "MET-10") || IronToolWorkersLacking(s) <= 0) return Fix64.Zero;
        for (int r = 0; r < _compiledRecipes.Length; r++)
        {
            CompiledRecipe recipe = _compiledRecipes[r];
            if (recipe.Def.Id != "make_tool12" || plan.Batches[r] <= Fix64.Zero || !RecipeAvailable(s, recipe)) continue;
            Fix64 steelPerBatch = Fix64.Zero;
            for (int input = 0; input < recipe.InputSlots.Length; input++)
                if (Array.IndexOf(recipe.InputSlots[input], IronSlot(IronGood.Steel)) >= 0)
                    steelPerBatch += InputQuantity(s, recipe, input);
            if (steelPerBatch <= Fix64.Zero) return Fix64.Zero;
            Fix64 alreadyAvailableSteel = IronStock(s, IronGood.Steel);
            Fix64 existingSteelCap = alreadyAvailableSteel / steelPerBatch;
            Fix64 plannedFromExistingSteel = Fix64.Min(plan.Batches[r], existingSteelCap);
            if (plannedFromExistingSteel <= Fix64.Zero) return Fix64.Zero;
            Fix64 made = RunRecipe(s, recipe, plannedFromExistingSteel, plan.AnyMetalKit, ref metalPool, ref craftPool);
            if (made > Fix64.Zero) RecordRecipe(s.Civilization, recipe, made, OutputQuantity(s, recipe));
            return made;
        }
        return Fix64.Zero;
    }

    /// <summary>
    /// Runs one Iron recipe as the craft step would (docs/MVP/26 §2.3): the same scarcest-input and labor limits as <see cref="RunRecipe"/>, inputs
    /// debited before the output is credited. Returns the batches made; zero when the chapter is off, the recipe is locked, or the structure is missing.
    /// </summary>
    private Fix64 RunIronRecipe(SettlementState s, string recipeId, Fix64 planned, ref Fix64 craftPool)
    {
        if (!IronChain || s.Metal is null) return Fix64.Zero;
        foreach (CompiledRecipe recipe in _ironRecipes)
        {
            if (recipe.Def.Id != recipeId) continue;
            if (!RecipeAvailable(s, recipe)) return Fix64.Zero;
            Fix64 metalPool = Fix64.Zero;
            return RunRecipe(s, recipe, planned, anyMetalKit: false, ref metalPool, ref craftPool);
        }
        return Fix64.Zero;
    }

    // ---- hashing and snapshots ------------------------------------------------------------------

    private static bool HasIronState(MetalState m)
        => HasAnyGoods(m.IronGoods) || HasAnyGoods(m.FiefGoods) || HasAnyWork(m.IronWorks) || m.IronBuildKind >= 0 || m.IronTerraces is { Count: > 0 } || m.IronSoldiersSupplied > 0 || m.IronFacing is { Count: > 0 } || m.IronFaith is not null || m.IronPledgeTo != 0 || m.IronWait != 0 || m.IronShelf is not null;

    private static bool HasAnyGoods(Fix64[]? goods)
    {
        if (goods is null) return false;
        foreach (Fix64 amount in goods) if (amount != Fix64.Zero) return true;
        return false;
    }

    private static bool HasAnyWork(int[]? works)
    {
        if (works is null) return false;
        foreach (int count in works) if (count != 0) return true;
        return false;
    }

    /// <summary>Iron structure kinds that existed when the first Iron checksums were fixed; later kinds are hashed only while non-zero so a match that builds none keeps its checksum.</summary>
    private const int IronKindsFirst = (int)IronStructure.Press + 1;
    /// <summary>The E5-only structure slots belong to Fief snapshots, leaving the Iron snapshot layout unchanged.</summary>
    private const int IronStructuresBeforeFief = (int)IronStructure.Windmill;

    /// <summary>Test hook: write the Iron section with this many structure kinds, as a snapshot from before the Arsenal did (Fief version 47 and older).</summary>
    internal int? FixtureLegacyIronStructureCount { get; set; }

    private int SnapshotIronStructureCount => ModernChain && (FiefSnapshotVersionForRestore == ModernSnapshotVersion || FiefSnapshotVersionForRestore == ModernPreNuclearWinterDurationSnapshotVersion)
        ? (int)IronStructure.Count
        : ModernChain && FiefSnapshotVersionForRestore == ModernPreTerritoryCohesionSnapshotVersion
            ? (int)IronStructure.Count
        : ModernChain && FiefSnapshotVersionForRestore == ModernPreArcFurnaceSnapshotVersion
            ? (int)IronStructure.ElectricArcFurnace
        : ModernChain && FiefSnapshotVersionForRestore == ModernPreAquacultureSnapshotVersion
            ? (int)IronStructure.AquacultureFarm
        : ModernChain && FiefSnapshotVersionForRestore == ModernGridSnapshotVersion
        ? (int)IronStructure.HydroelectricDam
        : ModernChain && FiefSnapshotVersionForRestore == 52
            ? (int)IronStructure.OilWell
        : ModernChain && FiefSnapshotVersionForRestore == ModernOilSnapshotVersion
            ? (int)IronStructure.ResearchLaboratory
        : ModernChain && FiefSnapshotVersionForRestore == ModernResearchLabSnapshotVersion
            ? (int)IronStructure.ComputingCenter
        : ModernChain && FiefSnapshotVersionForRestore == ModernPreOpenPitSnapshotVersion
            ? (int)IronStructure.ComputingCenter
        : ModernChain && FiefSnapshotVersionForRestore == ModernPreviousSnapshotVersion
            ? (int)IronStructure.NuclearReactor
        : ModernChain && FiefSnapshotVersionForRestore == ModernReactorSnapshotVersion
            ? (int)IronStructure.Highway
        : ModernChain && FiefSnapshotVersionForRestore == 62
            ? (int)IronStructure.RadarStation
        : ModernChain && FiefSnapshotVersionForRestore == ModernPreLaunchSnapshotVersion
            ? (int)IronStructure.LaunchSite
        : ModernChain && FiefSnapshotVersionForRestore == ModernPreBauxiteReserveSnapshotVersion
            ? (int)IronStructure.Count
        : ModernChain && FiefSnapshotVersionForRestore >= ModernTransportSnapshotVersion && FiefSnapshotVersionForRestore < ModernSnapshotVersion
            ? (int)IronStructure.BroadcastStudio
        : IndustryChain ? ModernChain ? (int)IronStructure.Count : (int)IronStructure.PowerStation : DiscoveryChain ? (int)IronStructure.WattEngine : FiefChain ? (int)IronStructure.AtmosphericEngine : IronStructuresBeforeFief;

    private static void HashLaterIronKinds(ref StateHasher hash, int[]? works, int kindCount)
    {
        if (works is null) return;
        for (int k = IronKindsFirst; k < Math.Min(works.Length, kindCount); k++)
            if (works[k] != 0) { hash.Add(0x4B494E44 + k); hash.Add(works[k]); }
    }

    private void HashIron(ref StateHasher hash)
    {
        if (!IronChain) return;
        hash.Add(IronTag);
        for (int i = 0; i < _settlements.Count; i++)
        {
            if (_settlements[i].Metal is not { } m || !HasIronState(m)) continue;
            hash.Add(i);
            hash.Add(m.IronGoods ?? new Fix64[(int)IronGood.Count]);
            hash.Add(m.IronBuildKind);
            hash.Add(m.IronBuildProgress);
            hash.Add(m.IronSoldiersSupplied);
            for (int k = 0; k < IronKindsFirst; k++) hash.Add(m.IronWorks is { } w ? w[k] : 0);
            HashLaterIronKinds(ref hash, m.IronWorks, SnapshotIronStructureCount);
            hash.Add(m.IronTerraces?.Count ?? 0);
            if (m.IronTerraces is not null) foreach (int tile in m.IronTerraces) hash.Add(tile);
            hash.Add(m.IronFacing?.Count ?? 0);
            if (m.IronFacing is not null) foreach (int civ in m.IronFacing) hash.Add(civ);
            hash.Add(m.IronPledgeTo);
            hash.Add(m.IronWait);
            hash.Add(m.IronShelf is null ? 0 : IronKindsFirst);
            if (m.IronShelf is not null) for (int k = 0; k < IronKindsFirst; k++) hash.Add(m.IronShelf[k]);
            if (m.IronShelf is not null) for (int k = IronKindsFirst; k < Math.Min(m.IronShelf.Length, SnapshotIronStructureCount); k++) if (m.IronShelf[k] != Fix64.Zero) { hash.Add(0x4B494E44 + k); hash.Add(m.IronShelf[k]); }
            hash.Add(m.IronFaith?.Length ?? 0);
            if (m.IronFaith is not null) for (int k = 0; k < m.IronFaith.Length; k++) { hash.Add(m.IronFaith[k]); hash.Add(m.IronFaithSeason![k]); }
            if (FiefChain) hash.Add(m.FiefGoods.Length > 0 ? m.FiefGoods : new Fix64[(int)FiefGood.Count]);
        }
    }

    private void WriteIron(BinaryWriter writer)
    {
        if (!IronChain) return;
        int structureCount = FixtureLegacyIronStructureCount ?? SnapshotIronStructureCount;
        writer.Write(IronSnapshotMagic);
        int count = 0;
        for (int i = 0; i < _settlements.Count; i++) if (_settlements[i].Metal is { } m && HasIronState(m)) count++;
        writer.Write(count);
        for (int i = 0; i < _settlements.Count; i++)
        {
            if (_settlements[i].Metal is not { } m || !HasIronState(m)) continue;
            writer.Write(i);
            WriteFixArray(writer, m.IronGoods ?? new Fix64[(int)IronGood.Count]);
            writer.Write(m.IronBuildKind);
            writer.Write(m.IronBuildProgress.Raw);
            writer.Write(m.IronSoldiersSupplied);
            for (int k = 0; k < structureCount; k++) writer.Write(m.IronWorks is { } w && k < w.Length ? w[k] : 0);
            writer.Write(m.IronTerraces?.Count ?? 0);
            if (m.IronTerraces is not null) foreach (int tile in m.IronTerraces) writer.Write(tile);
            writer.Write(m.IronFacing?.Count ?? 0);
            if (m.IronFacing is not null) foreach (int civ in m.IronFacing) writer.Write(civ);
            writer.Write(m.IronPledgeTo);
            writer.Write(m.IronWait);
            int shelfCount = Math.Min(m.IronShelf?.Length ?? 0, structureCount);
            writer.Write(shelfCount);
            if (m.IronShelf is not null) for (int k = 0; k < shelfCount; k++) writer.Write(m.IronShelf[k].Raw);
            writer.Write(m.IronFaith?.Length ?? 0);
            if (m.IronFaith is not null) for (int k = 0; k < m.IronFaith.Length; k++) { writer.Write(m.IronFaith[k].Raw); writer.Write(m.IronFaithSeason![k]); }
            if (FiefChain) WriteFixArray(writer, m.FiefGoods.Length > 0 ? m.FiefGoods : new Fix64[(int)FiefGood.Count]);
        }
    }

    private void ReadIron(BinaryReader reader)
    {
        if (!IronChain) return;
        // Snapshots written before the Arsenal (Fief version 47 and older) hold one structure kind fewer.
        int structureCount = FiefChain && FiefSnapshotVersionForRestore < 48 ? (int)IronStructure.Arsenal : SnapshotIronStructureCount;
        if (reader.ReadUInt32() != IronSnapshotMagic) throw new InvalidDataException("The snapshot has no Iron-chapter economy section.");
        int count = reader.ReadInt32();
        if (count < 0 || count > _settlements.Count) throw new InvalidDataException("Invalid Iron-chapter settlement count.");
        int previous = -1;
        for (int n = 0; n < count; n++)
        {
            int index = reader.ReadInt32();
            if (index <= previous || index >= _settlements.Count || _settlements[index].Metal is not { } metal)
                throw new InvalidDataException("Invalid Iron-chapter settlement index.");
            previous = index;
            var iron = new Fix64[(int)IronGood.Count];
            ReadFixArray(reader, iron);
            foreach (Fix64 amount in iron) if (amount < Fix64.Zero) throw new InvalidDataException("Snapshot contains a negative Iron-good stock.");
            metal.IronGoods = iron;
            metal.IronBuildKind = reader.ReadInt32();
            metal.IronBuildProgress = Fix64.FromRaw(reader.ReadInt64());
            metal.IronSoldiersSupplied = reader.ReadInt32();
            if (metal.IronSoldiersSupplied < 0) throw new InvalidDataException("Negative Iron-chapter soldier count.");
            if (metal.IronBuildKind < -1 || metal.IronBuildKind >= structureCount || metal.IronBuildProgress < Fix64.Zero)
                throw new InvalidDataException("Invalid Iron-chapter build state.");
            var works = new int[(int)IronStructure.Count]; // always full length: gates index every kind, and a kind past the snapshot's count is simply zero
            bool any = false;
            for (int k = 0; k < structureCount; k++)
            {
                works[k] = reader.ReadInt32();
                if (works[k] < 0) throw new InvalidDataException("Negative Iron-chapter structure count.");
                any |= works[k] > 0;
            }
            metal.IronWorks = any ? works : null;
            int terraces = reader.ReadInt32();
            if (terraces < 0 || terraces > _world.TileCount) throw new InvalidDataException("Invalid Iron-chapter terrace count.");
            metal.IronTerraces = terraces == 0 ? null : new List<int>(terraces);
            for (int t = 0; t < terraces; t++)
            {
                int tile = reader.ReadInt32();
                if ((uint)tile >= (uint)_world.TileCount) throw new InvalidDataException("Invalid Iron-chapter terrace tile.");
                metal.IronTerraces!.Add(tile);
            }
            int facings = reader.ReadInt32();
            if (facings < 0 || facings > 8) throw new InvalidDataException("Invalid Iron-chapter frontier count.");
            metal.IronFacing = facings == 0 ? null : new List<int>(facings);
            for (int f = 0; f < facings; f++)
            {
                int civ = reader.ReadInt32();
                if (civ < 0) throw new InvalidDataException("Invalid Iron-chapter frontier civilization.");
                metal.IronFacing!.Add(civ);
            }
            metal.IronPledgeTo = reader.ReadInt32();
            if ((uint)metal.IronPledgeTo > (uint)_settlements.Count) throw new InvalidDataException("Invalid Iron-chapter pledge.");
            metal.IronWait = reader.ReadInt32();
            int shelved = reader.ReadInt32();
            if (metal.IronWait < 0 || shelved < 0 || shelved > structureCount) throw new InvalidDataException("Invalid Iron-chapter shelf.");
            metal.IronShelf = shelved == 0 ? null : new Fix64[(int)IronStructure.Count];
            for (int k = 0; k < shelved; k++)
            {
                metal.IronShelf![k] = Fix64.FromRaw(reader.ReadInt64());
                if (metal.IronShelf[k] < Fix64.Zero) throw new InvalidDataException("Negative shelved Iron progress.");
            }
            int faiths = reader.ReadInt32();
            if (faiths < 0 || faiths > CivilizationCount) throw new InvalidDataException("Invalid Iron-chapter faith count.");
            metal.IronFaith = faiths == 0 ? null : new Fix64[faiths];
            metal.IronFaithSeason = faiths == 0 ? null : new int[faiths];
            for (int k = 0; k < faiths; k++)
            {
                metal.IronFaith![k] = Fix64.FromRaw(reader.ReadInt64());
                metal.IronFaithSeason![k] = reader.ReadInt32();
                if (metal.IronFaith[k] < Fix64.Zero || metal.IronFaith[k] > Fix64.One) throw new InvalidDataException("Invalid Iron-chapter faith share.");
            }
            if (FiefChain)
            {
                var fiefGoods = new Fix64[(int)FiefGood.Count];
                if (FiefSnapshotVersionForRestore >= 47) ReadFixArray(reader, fiefGoods);
                else
                {
                    var legacyLength = FiefSnapshotVersionForRestore >= 46 ? (int)FiefGood.CrucibleSteel : (int)FiefGood.Spirits;
                    var legacyFiefGoods = new Fix64[legacyLength];
                    ReadFixArray(reader, legacyFiefGoods);
                    Array.Copy(legacyFiefGoods, fiefGoods, legacyFiefGoods.Length);
                }
                foreach (Fix64 amount in fiefGoods) if (amount < Fix64.Zero) throw new InvalidDataException("Snapshot contains a negative Fief-good stock.");
                metal.FiefGoods = fiefGoods;
            }
        }
    }

    // ---- farming ----------------------------------------------------------------------------------------

    /// <summary>Share of a field's labor that is harvesting, the stage the AGR-09 scythe speeds (provisional; the catalog gives no split).</summary>
    private static readonly Fix64 ScytheHarvestShare = Fix64.FromRatio(1, 3);

    /// <summary>The scythe's harvest-stage output per work (AGR-09: x2).</summary>
    private static readonly Fix64 ScytheMult = Fix64.FromInt(2);

    /// <summary>The best base field yield in the world (grassland); the mouldboard plough lifts heavy forest soil to it (AGR-10).</summary>
    private static readonly Fix64 PrimeFieldYield = Fix64.FromInt(3);

    /// <summary>
    /// Extra effective farm work from an iron scythe: a farmer with a T11 or T12 kit in a civilization that knows AGR-09 gets harvest-stage output x2 on the
    /// harvest share of the work. It is extra *work*, so it only raises a harvest where the settlement was short of farm labor (its fields are filled
    /// by work, never by hand), and the kit's own harvest-labor saving is a separate, existing bonus. No population-food grant.
    /// </summary>
    private Fix64 ScytheFarmBonus(FigureState f, Fix64 work)
        => IronChain && f.Kit >= 11 && Done(f.Civilization, "AGR-09")
            ? work * SkillMultiplier(f, SkillFamily.Farm) * ScytheHarvestShare * (ScytheMult - Fix64.One)
            : Fix64.Zero;

    /// <summary>
    /// A tile's base field yield for a civilization: the mouldboard plough (AGR-10, Iron chapter) makes a heavy-soil temperate-forest plot (the forest biome
    /// with a clay deposit) prime farmland, the world's best base yield, and changes nothing else (no universal bonus).
    /// </summary>
    private Fix64 FieldBaseYield(int civ, in WorldEconomyTile tile)
        => IronChain && tile.Clay && (Biome)tile.BiomeId == Biome.TemperateForest && Done(civ, "AGR-10")
            ? Fix64.Max(tile.FieldYieldPerYear, PrimeFieldYield)
            : tile.FieldYieldPerYear;

    // ---- the state layer: administrators, provinces and the feudal contract ------------------------------------

    /// <summary>How far, in walking tiles, a province seat's governor reaches (docs/MVP/26 §3.3; provisional).</summary>
    private const int ProvinceRadius = 12;

    /// <summary>The projects whose Overreach relief the Iron chapter scopes (staffed administrator, governed province, maintained roads) instead of applying civilization-wide.</summary>
    private bool IsScopedAdminProject(int projectIndex)
    {
        string id = _content.Projects[projectIndex].Id;
        return id is "GOV-07" or "TER-08" or "COM-08" or "COM-12" or "COM-19";
    }

    /// <summary>The Overreach relief a scoped project's `admin` effect gives, from the content (zero when it has none).</summary>
    private Fix64 ScopedOverreach(string projectId)
    {
        foreach (EconomyEffect e in _content.Effects)
            if (e.Kind == "admin" && e.Overreach is { } r && _content.Projects[e.ProjectIndex].Id == projectId) return r;
        return Fix64.Zero;
    }

    private bool LandConnected(int siteA, int siteB) => (_walkFrom[siteA] ??= WalkingCosts(siteA))[siteB] != int.MaxValue;

    private bool HasStaffedRole(SettlementState s, byte role)
    {
        foreach (FigureState f in Residents(s.Id)) if (f.Role == role && f.Age is >= 14 and < 60) return true;
        return false;
    }

    /// <summary>GOV-07: the census office works only with an administrator at the capital; a vacant office gives no relief (docs/MVP/26 §3.3).</summary>
    private bool HasStaffedAdministrator(int civ)
        => CapitalOf(civ) is int capital and >= 0 && HasStaffedRole(_settlements[capital], Role.Administrator);

    /// <summary>
    /// Whether a settlement should keep a governor (TER-08): a town other than the capital, joined to it by land, that is itself beyond the free Overreach
    /// distance or has a member settlement within the province radius that is. Few seats result: a governor takes an adult from the fields full time.
    /// </summary>
    private bool WantsGovernor(SettlementState s)
    {
        if (!IronChain || !Done(s.Civilization, "TER-08") || s.Civic is not { Tier: >= 1 } || !IsMember(s, s.Civilization)) return false;
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id || !LandConnected(_settlements[capital].SiteTile, s.SiteTile)) return false;
        if (WalkingTiles(_settlements[capital].SiteTile, s.SiteTile) > _civic.OverreachFree) return true;
        foreach (SettlementState o in _settlements)
            if (o != s && IsMember(o, s.Civilization) && WalkingTiles(s.SiteTile, o.SiteTile) <= ProvinceRadius &&
                WalkingTiles(_settlements[capital].SiteTile, o.SiteTile) > _civic.OverreachFree) return true;
        return false;
    }

    /// <summary>
    /// The index of the staffed province seat that governs this settlement, or -1: the nearest settlement (by walking tiles, then lowest index) within the
    /// province radius, joined by land, whose governor is in post. The capital is governed directly. A seat whose governor has gone, or that has been cut off
    /// or captured, projects nothing, and the assignment is read from the staffed roles each time, so it is rebuilt every season without being stored.
    /// </summary>
    private int GovernorSeatOf(SettlementState s)
    {
        int civ = s.Civilization;
        if (!IronChain || !Done(civ, "TER-08")) return -1;
        int capital = CapitalOf(civ);
        if (capital < 0 || capital == s.Id) return -1;
        int best = -1, bestWalk = int.MaxValue;
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState seat = _settlements[i];
            if (!IsMember(seat, civ) || i == capital || !HasStaffedRole(seat, Role.Governor) || !LandConnected(seat.SiteTile, s.SiteTile) ||
                !LandConnected(_settlements[capital].SiteTile, seat.SiteTile)) continue;
            int walk = seat.Id == s.Id ? 0 : WalkingTiles(seat.SiteTile, s.SiteTile);
            if (walk > ProvinceRadius || walk >= bestWalk) continue;
            best = i;
            bestWalk = walk;
        }
        return best;
    }

    /// <summary>
    /// The settlement's Overreach relief: the civilization's unscoped relief, plus the census (GOV-07, only with a staffed administrator at the capital) and
    /// its province (TER-08, only in a province whose governor is in post). They combine as 1 - the product of (1 - r), as every `admin` relief does.
    /// </summary>
    private Fix64 AdminReductionAt(SettlementState s)
    {
        int civ = s.Civilization;
        Fix64 keep = Fix64.One - AdminReductionOf(civ);
        if (!IronChain) return Fix64.One - keep;
        if (Done(civ, "GOV-07") && HasStaffedAdministrator(civ)) keep *= Fix64.One - Fix64.Min(Fix64.One, ScopedOverreach("GOV-07"));
        if (GovernorSeatOf(s) >= 0) keep *= Fix64.One - Fix64.Min(Fix64.One, ScopedOverreach("TER-08"));
        // Courier relays (COM-08) work along maintained roads: the relief reaches only a road-linked settlement.
        if (Done(civ, "COM-08") && RoadLinked(s)) keep *= Fix64.One - Fix64.Min(Fix64.One, ScopedOverreach("COM-08"));
        // The telegraph (COM-12, docs/MVP/41 §5.2) relieves a town its wire or cable serves, under one cap with GOV-12 (see WireKeep).
        if (IndustryChain && Done(civ, "COM-12") && WireServes(s)) keep *= WireKeep(civ);
        return Fix64.One - keep;
    }

    /// <summary>True while a settlement is in a governed province and the civilization holds GOV-09: the feudal contract (docs/MVP/25 §6; Q4 resolved).</summary>
    private bool UnderFeudalContract(SettlementState s) => IronChain && Done(s.Civilization, "GOV-09") && GovernorSeatOf(s) >= 0;

    /// <summary>
    /// What is left of the distance-from-the-capital strain on Cohesion: none under a feudal contract (Q4: distance and span pressure only), half with
    /// citizenship (SOC-10), otherwise all of it. Famine, defeat and the other strains are untouched.
    /// </summary>
    private Fix64 DistanceStrainFactor(SettlementState s)
        => UnderFeudalContract(s) ? Fix64.Zero : IronChain ? Modifier(s.Civilization, "distance_contribution_to_cohesion_decay") : Fix64.One;

    /// <summary>What is left of the Admin-span strain: none under a feudal contract, otherwise all of it.</summary>
    private Fix64 SpanStrainFactor(SettlementState s) => UnderFeudalContract(s) ? Fix64.Zero : Fix64.One;

    // ---- soldiers and iron arms (WAR-07, WAR-08) ---------------------------------------------------------

    /// <summary>Upkeep of a standing soldier, in rations a season (docs/MVP/25 Q8 candidate; provisional).</summary>
    private static readonly Fix64 SoldierUpkeep = Fix64.FromRatio(1, 4);

    /// <summary>
    /// Standing soldier slots (WAR-07): a tenth of the settlement's working-age adults, a fifth once WAR-08 is known. Capacity is a ceiling, not a free army:
    /// the slots are staffed with real adults who drill all season instead of working, and are suspended while food is short (security below 0.8).
    /// </summary>
    private int SoldierSlots(SettlementState s)
    {
        if (!IronChain || !Done(s.Civilization, "WAR-07") || s.FoodSecurity < Fix64.FromRatio(8, 10)) return 0;
        int adults = 0;
        foreach (FigureState f in Residents(s.Id)) if (f.Age is >= 14 and < 60 && f.Camp < 0) adults++;
        Fix64 share = Done(s.Civilization, "WAR-08") ? Fix64.FromRatio(1, 5) : Fix64.FromRatio(1, 10);
        return (Fix64.FromInt(adults) * share).FloorToInt();
    }

    /// <summary>Pays the season's soldier upkeep from food in store; soldiers whose upkeep cannot be paid do not fight as professionals this season.</summary>
    private void PaySoldierUpkeep(SettlementState s, int soldiers)
    {
        MetalState? m = s.Metal;
        if (!IronChain || m is null) return;
        Fix64 cost = SoldierUpkeep * soldiers;
        if (soldiers > 0 && FoodStores(s) >= cost) { ConsumeFoodStocks(s, cost); m.IronSoldiersSupplied = soldiers; }
        else m.IronSoldiersSupplied = 0;
    }

    /// <summary>
    /// Iron arms for the standing soldiers (WAR-08): a set for each soldier in post and one spare, of the best tier the civilization can make (steel-edge
    /// arms with MET-10). They are wanted only by a settlement with a forge; the want expands through wrought iron or steel, wood and leather or hide.
    /// </summary>
    private void IronArmsWant(SettlementState s, MetalState m, MetalPlan plan)
    {
        if (!IronChain || m.Forges <= 0 || !Done(s.Civilization, "WAR-08")) return;
        int soldiers = 0;
        foreach (FigureState f in Residents(s.Id)) if (f.Role == Role.Soldier) soldiers++;
        if (soldiers == 0) return;
        // Each post has its own upgrade target. Lower-grade or previously-issued stock covers the ordinary arms
        // baseline; it must not make the planner believe the newly researched professional tier is already equipped.
        if (FiefChain && Done(s.Civilization, "MET-11"))
        {
            int slot = FiefSlot(FiefGood.Arms5);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(Fix64.FromInt(soldiers + 1), Stock(s, slot)));
        }
        else if (Done(s.Civilization, "MET-10"))
        {
            int slot = IronSlot(IronGood.Arms4);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(Fix64.FromInt(soldiers + 1), IronStock(s, IronGood.Arms4)));
        }
        else
        {
            int slot = IronSlot(IronGood.Arms3);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(Fix64.FromInt(soldiers + 1), IronStock(s, IronGood.Arms3)));
        }
    }

    /// <summary>
    /// The Iron chapter's craft goods are wanted in modest standing amounts, one for each twenty people, like the E3 luxuries (docs/MVP/23 §3): blown glass (CER-07),
    /// fired brick for the roofs of a town (CER-08), pressed wine and oil (FOR-08 and a press), and enough barrels for the liquids in store (WOD-07). What there is
    /// no producer for stays unmet: grapes and olives come only from grafted orchards, and nothing is created to fill a want.
    /// </summary>
    private void IronCraftWants(SettlementState s, MetalState m, MetalPlan plan)
    {
        if (!IronChain) return;
        int civ = s.Civilization;
        Fix64 perTwenty = Fix64.FromInt((Population(s.Id) + 19) / 20);
        void Want(IronGood good, Fix64 target)
        {
            Fix64 have = IronStock(s, good);
            if (target > have) plan.Terminal[IronSlot(good)] += target - have;
        }
        if (Done(civ, "CER-07") && m.Smelters > 0) Want(IronGood.BlownGlass, perTwenty); // blow_glass runs in a smelter
        if (Done(civ, "CER-08") && s.Structures[(int)Structure.Kiln] > 0) Want(IronGood.FiredBrick, perTwenty);
        if (Done(civ, "FOR-08") && Done(civ, "MEC-05") && IronWorksCount(s, IronStructure.Press) > 0)
        {
            Want(IronGood.Wine, perTwenty);
            Want(IronGood.OilPlant, perTwenty);
        }
        if (Done(civ, "WOD-07"))
        {
            Fix64 liquids = IronStock(s, IronGood.Grape) + IronStock(s, IronGood.Olive) + IronStock(s, IronGood.Wine) + IronStock(s, IronGood.OilPlant);
            Want(IronGood.Barrel, Fix64.FromInt((liquids / BarrelLitres + Fix64.FromRatio(99, 100)).FloorToInt())); // one barrel to ten litres, rounded up
        }
    }

    /// <summary>Litres of wine or oil a barrel holds (provisional).</summary>
    private static readonly Fix64 BarrelLitres = Fix64.FromInt(10);

    /// <summary>
    /// Seasonal spoilage of grapes, olives, wine and oil (registry <c>goods.yaml</c>: 20%, 10%, 20%, 10% a season), cut by 40% for the share of them that sits in
    /// barrels (WOD-07, "liquid storage loss x0.60", one barrel to ten litres). The barrel itself wears out like any good (40 seasons). Barrels in transit are not
    /// modelled: no compact carries wine or oil.
    /// </summary>
    private void SpoilIronLiquids(MetalState m)
    {
        if (m.IronGoods is not { } iron) return;
        Fix64 liquids = iron[(int)IronGood.Grape] + iron[(int)IronGood.Olive] + iron[(int)IronGood.Wine] + iron[(int)IronGood.OilPlant];
        if (liquids <= Fix64.Zero) return;
        Fix64 covered = Fix64.Min(Fix64.One, iron[(int)IronGood.Barrel] * BarrelLitres / liquids);
        Fix64 keep = Fix64.One - Fix64.FromRatio(4, 10) * covered; // share of the usual loss that still happens
        iron[(int)IronGood.Grape] -= iron[(int)IronGood.Grape] * Fix64.FromRatio(2, 10) * keep;
        iron[(int)IronGood.Olive] -= iron[(int)IronGood.Olive] * Fix64.FromRatio(1, 10) * keep;
        iron[(int)IronGood.Wine] -= iron[(int)IronGood.Wine] * Fix64.FromRatio(2, 10) * keep;
        iron[(int)IronGood.OilPlant] -= iron[(int)IronGood.OilPlant] * Fix64.FromRatio(1, 10) * keep;
    }

    /// <summary>Iron arms and siege engines wear out by age like the Bronze arms: a share of the stock each season, one over the service life (24 seasons iron, 48 steel-edge, 12 for an engine).</summary>
    private void WearIronGoods(SettlementState settlement, MetalState m)
    {
        if (m.IronGoods is not { } iron) return;
        SpoilIronLiquids(m);
        foreach (IronGood g in new[] { IronGood.Barrel })
        {
            int t = _content.TradeGoodIndex(IronGoodId(g));
            int seasons = t >= 0 ? _content.TradeGoods[t].ServiceSeasons : 0;
            if (seasons > 0 && iron[(int)g] > Fix64.Zero)
                iron[(int)g] = AgeCraftedDurableGood(settlement, IronGoodId(g), iron[(int)g], seasons);
        }
    }

    // ---- Wonders and leagues (LRN-06, SEA-08, BLD-11, DIP-07) -------------------------------------------

    private static bool IsWonder(IronStructure kind) => kind is IronStructure.GreatLibrary or IronStructure.GreatLighthouse or IronStructure.GreatDome or IronStructure.GothicCathedral or IronStructure.RenaissancePalace or IronStructure.GreatExhibitionHall or IronStructure.OrbitalLaunchWonder;

    /// <summary>The research project a Wonder completes, which earns its Legacy.</summary>
    private static string WonderProject(IronStructure kind) => kind switch
    {
        IronStructure.GreatLibrary => "LRN-06", IronStructure.GreatLighthouse => "SEA-08", IronStructure.GothicCathedral => "BLD-12", IronStructure.RenaissancePalace => "BLD-13", IronStructure.GreatExhibitionHall => "BLD-17", IronStructure.OrbitalLaunchWonder => "WAY-15", _ => "BLD-11",
    };

    /// <summary>The civilization that holds a Wonder, or -1: there is one of each in the world, and it belongs to whoever holds the town it stands in.</summary>
    private int WonderOwnerCiv(IronStructure kind)
    {
        foreach (SettlementState s in _settlements) if (IronWorksCount(s, kind) > 0) return s.Civilization;
        return -1;
    }

    /// <summary>True when the civilization holds the Great Lighthouse (SEA-08), the Great Library (LRN-06) or the Great Dome (BLD-11), named by its structure id.</summary>
    public bool HoldsWonder(int civ, string structure)
    {
        if (!IronChain) return false;
        for (int k = 0; k < IronSpecs.Length; k++)
            if (IronSpecs[k].Name == structure && IsWonder((IronStructure)k)) return WonderOwnerCiv((IronStructure)k) == civ;
        return false;
    }

    /// <summary>
    /// A civilization builds a Wonder in its most populous town of tier 1 or more (a harbor town for the Lighthouse), one at a time, when nobody holds it yet.
    /// </summary>
    private bool WonderWanted(SettlementState s, IronStructure kind)
    {
        if (s.Civic is not { Tier: >= 1 } || IronWorksCount(s, kind) > 0 || WonderOwnerCiv(kind) >= 0) return false;
        bool harbor = kind == IronStructure.GreatLighthouse;
        SettlementState? best = null;
        foreach (SettlementState o in _settlements)
        {
            bool launchSite = kind == IronStructure.OrbitalLaunchWonder;
            if (o.Civilization != s.Civilization || o.Civic is not { Tier: >= 1 } || harbor && IronWorksCount(o, IronStructure.Harbor) == 0 ||
                launchSite && (o.Civic is not { Tier: >= 2 } || IronWorksCount(o, IronStructure.LaunchSite) == 0)) continue;
            if (best is null || Population(o.Id) > Population(best.Id)) best = o;
        }
        return best?.Id == s.Id;
    }

    private bool WantsMasterMason(SettlementState s)
        => FiefChain && Done(s.Civilization, "STN-13") &&
           (s.Metal is { IronBuildKind: >= 0 } m && IronSpecs[m.IronBuildKind] is { Large: true, Stone: true } ||
            Done(s.Civilization, "BLD-12") && WonderWanted(s, IronStructure.GothicCathedral) ||
            DiscoveryChain && Done(s.Civilization, "BLD-13") && WonderWanted(s, IronStructure.RenaissancePalace) ||
            IndustryChain && Done(s.Civilization, "BLD-17") && WonderWanted(s, IronStructure.GreatExhibitionHall));

    private int MasterMasonHeads(int settlementIndex)
    {
        if (!FiefChain) return 0;
        int n = 0;
        foreach (FigureState f in Residents(_settlements[settlementIndex].Id)) if (f.Role == Role.MasterMason) n++;
        return n;
    }

    /// <summary>The settlement a league member's labor is pledged to, if that settlement is still building a Wonder.</summary>
    private SettlementState? PledgedWonder(MetalState m)
    {
        if (m.IronPledgeTo <= 0 || m.IronPledgeTo > _settlements.Count) return null;
        SettlementState target = _settlements[m.IronPledgeTo - 1];
        return target.Metal is { IronBuildKind: >= 0 } tm && IsWonder((IronStructure)tm.IronBuildKind) ? target : null;
    }

    /// <summary>The settlement of a civilization that is building a Wonder now, or -1 (what its league partners may pledge to).</summary>
    public int WonderUnderConstruction(int civ)
    {
        foreach (SettlementState s in _settlements)
            if (s.Civilization == civ && s.Metal is { IronBuildKind: >= 0 } m && IsWonder((IronStructure)m.IronBuildKind)) return s.Id;
        return -1;
    }

    /// <summary>The civilization's most populous town of tier 1 or more: the one it can spare to a league partner's Wonder; -1 when none.</summary>
    public int LeagueContributor(int civ)
    {
        int best = -1;
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || s.Civic is not { Tier: >= 1 } || IsFreeFolk(s)) continue;
            if (best < 0 || Population(s.Id) > Population(best)) best = s.Id;
        }
        return best;
    }

    /// <summary>Points a settlement's Iron build labor at another settlement's Wonder (-1 stops it). Set each season by politics for league members.</summary>
    public void SetWonderPledge(int settlementIndex, int builderSettlement)
    {
        if (!IronChain) return;
        SettlementState s = _settlements[settlementIndex];
        if (builderSettlement < 0 && s.Metal is null) return;
        EnsureMetal(s).IronPledgeTo = builderSettlement < 0 ? 0 : builderSettlement + 1;
    }

    /// <summary>
    /// How much faster knowledge reaches a road-linked town (TRN-07 adopt x2, COM-08 adopt x2): the distance lag of its adoption is divided by 2 with paved roads and by
    /// 4 once courier relays run on them. 1 for a town with no complete road, and always 1 outside the Iron chapter.
    /// </summary>
    public int RoadAdoptionDivisor(int settlementIndex)
    {
        SettlementState s = _settlements[settlementIndex];
        if (!IronChain || !RoadLinked(s)) return 1;
        return (Done(s.Civilization, "TRN-07") ? 2 : 1) * (Done(s.Civilization, "COM-08") ? 2 : 1);
    }

    // ---- read-outs for the view layer (all read-only; nothing here changes state) ------------------------

    /// <summary>The number of Iron works kinds, the stride of the frame's per-settlement works counts.</summary>
    public static int IronWorkKindCount => (int)IronStructure.Count;

    /// <summary>The registry id of an Iron works kind (for the front end's string table), or "" when out of range.</summary>
    public static string IronWorkId(int kind) => (uint)kind < (uint)IronSpecs.Length ? IronSpecs[kind].Name : "";

    /// <summary>How many of an Iron works kind a settlement holds.</summary>
    public int IronWorkAt(int settlementIndex, int kind)
        => IronChain && (uint)kind < (uint)IronStructure.Count ? IronWorksCount(_settlements[settlementIndex], (IronStructure)kind) : 0;

    /// <summary>The Iron structure under construction in a settlement (kind -1 when none) and its progress in permille of its labor.</summary>
    public (int Kind, int Permille) IronBuildAt(int settlementIndex)
    {
        if (!IronChain || _settlements[settlementIndex] is not { Metal: { IronBuildKind: >= 0 } m } s) return (-1, 0);
        Fix64 labor = IronLaborOf(s, IronSpecs[m.IronBuildKind]);
        return (m.IronBuildKind, labor <= Fix64.Zero ? 1000 : (int)Math.Clamp((m.IronBuildProgress * 1000 / labor).FloorToInt(), 0, 1000));
    }

    /// <summary>Adults of a civilization who carry a T11 or a T12 iron kit, and its adults in all (harness and screens: how far iron has spread).</summary>
    public (int T11, int T12, int Adults) IronKitHolders(int civ)
    {
        int t11 = 0, t12 = 0, adults = 0;
        foreach (FigureState f in _figures)
        {
            if (f.Civilization != civ || f.Age < 14) continue;
            adults++;
            if (f.Kit == 11) t11++;
            else if (f.Kit == 12) t12++;
        }
        return (t11, t12, adults);
    }

    /// <summary>What the structure under construction still lacks, as a string of materials short ("block 3/8 wood 2/8"), or "" when it is fully supplied or nothing is being built (screens and the harness).</summary>
    public string IronBuildShortages(int settlementIndex)
    {
        SettlementState s = _settlements[settlementIndex];
        if (!IronChain || s.Metal is not { IronBuildKind: >= 0 } m) return "";
        IronSpec spec = IronSpecs[m.IronBuildKind];
        var parts = new List<string>();
        void Check(string name, Fix64 have, Fix64 need)
        {
            if (need > Fix64.Zero && have < need) parts.Add($"{name} {have.ToDoubleForDisplay():0.##}/{need.ToDoubleForDisplay():0.##}");
        }
        Check("block", m.Goods[(int)MetalGood.Block], Fix64.FromInt(spec.Block));
        Check("ashlar", m.Goods[(int)MetalGood.Ashlar], Fix64.FromInt(spec.Ashlar));
        Check("wood", s.Stores[(int)Good.Wood], ModernTimberCost(s, Fix64.FromInt(spec.Wood)));
        Check("bloom", m.Goods[(int)MetalGood.Iron], Fix64.FromInt(spec.Bloom));
        Check("wheel", m.Goods[(int)MetalGood.Wheel], Fix64.FromInt(spec.Wheel));
        Check("plank", IronStock(s, IronGood.Plank), Fix64.FromInt(spec.Plank));
        Check("glass", m.Goods[(int)MetalGood.Glass], Fix64.FromInt(spec.Glass));
        Check("plate glass", RealmPlateGlass(s.Civilization), Fix64.FromInt(spec.PlateGlass));
        Check("copper", m.Goods[(int)MetalGood.Copper], Fix64.FromInt(spec.Copper) + ModernGridCopperNeed(s, spec));
        Check("steel", IronStock(s, IronGood.Steel), Fix64.FromInt(spec.Steel) + ModernGridSteelNeed(s, spec));
        Check("aluminium", ModernStock(s, ModernGood.Aluminium), Fix64.FromInt(spec.Aluminium));
        Check("cement", Stock(s, IndustrySlot(IndustryGood.Cement)), ModernHighwayCementNeed(s, spec));
        Check("alloy", ModernStock(s, ModernGood.Alloy), Fix64.Max(ModernReactorAlloyNeed(spec), ModernEnrichmentAlloyNeed(spec)));
        Check("transistors", ModernStock(s, ModernGood.Transistor), ModernComputingTransistorNeed(spec));
        return string.Join(" ", parts);
    }

    /// <summary>Soldiers in post and fed this season at a settlement (the supplied count the army uses).</summary>
    public int SoldiersAt(int settlementIndex) => IronChain ? _settlements[settlementIndex].Metal?.IronSoldiersSupplied ?? 0 : 0;

    public int ScholarsAt(int settlementIndex)
    {
        if (!IronChain) return 0;
        int n = 0;
        foreach (FigureState f in Residents(_settlements[settlementIndex].Id)) if (f.Role == Role.Scholar) n++;
        return n;
    }

    /// <summary>The settlement a town's Iron build labor is pledged to this season (a league contribution), or -1.</summary>
    public int PledgeOf(int settlementIndex) => IronChain ? (_settlements[settlementIndex].Metal?.IronPledgeTo ?? 0) - 1 : -1;

    /// <summary>The settlement holding a Wonder (named by its structure id), or -1 when nobody holds it.</summary>
    public int WonderSettlement(string structure)
    {
        if (!IronChain) return -1;
        for (int k = 0; k < IronSpecs.Length; k++)
            if (IronSpecs[k].Name == structure && IsWonder((IronStructure)k))
                foreach (SettlementState s in _settlements) if (IronWorksCount(s, (IronStructure)k) > 0) return s.Id;
        return -1;
    }

    /// <summary>Trade multiplier for a pilgrimage route whose destination is this settlement; dormant until a built Gothic Cathedral qualifies as the endpoint.</summary>
    public Fix64 PilgrimageTradeMultiplier(int destinationSettlement)
    {
        if (!FiefChain || (uint)destinationSettlement >= (uint)_settlements.Count) return Fix64.One;
        SettlementState destination = _settlements[destinationSettlement];
        if (IronWorksCount(destination, IronStructure.GothicCathedral) == 0) return Fix64.One;
        return Modifier(destination.Civilization, "pilgrimage_trade");
    }

    /// <summary>
    /// How many of a civilization's staffed institutions stand idle (docs/MVP/25 §11 "idle staffed institutions"): an academy with no scholar, a castle with no
    /// garrison, a galley with no crew, a temple with no missionary once BEL-09 is known. Telemetry for the AI blunder counters; it changes nothing.
    /// </summary>
    public int IronIdleInstitutions(int civ)
    {
        if (!IronChain) return 0;
        int idle = 0;
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ || IsFreeFolk(s)) continue;
            int scholars = 0, missionaries = 0;
            foreach (FigureState f in Residents(s.Id))
            {
                if (f.Role == Role.Scholar) scholars++;
                else if (f.Role == Role.Missionary) missionaries++;
            }
            if (Done(civ, "LRN-05") && IronWorksCount(s, IronStructure.Academy) > scholars) idle++;
            if (IronWorksCount(s, IronStructure.Monastery) > 0 && MonksAt(s.Id) == 0) idle++;
            if (FiefChain && IronWorksCount(s, IronStructure.Hospital) > 0 && !HospitalStaffed(s)) idle++;
            if (IronWorksCount(s, IronStructure.Castle) > 0 && !CastleGarrisoned(s.Id)) idle++;
            if (IronWorksCount(s, IronStructure.Galley) > 0 && !CrewedGalley(s.Id)) idle++;
            if (DiscoveryChain && IronWorksCount(s, IronStructure.Galleon) > 0 && !CrewedGalleon(s.Id)) idle++;
            if (Done(civ, "BEL-09") && s.Civic is { Temples: > 0 } && missionaries == 0) idle++;
        }
        return idle;
    }

    /// <summary>For the view: the tiles of the terraces (AGR-08) a settlement has raised on its hillsides, in the order they were built.</summary>
    public void IronTerraceTilesForView(int settlementIndex, List<int> into)
    {
        if (!IronChain || (uint)settlementIndex >= (uint)_settlements.Count) return;
        if (_settlements[settlementIndex].Metal?.IronTerraces is { } tiles) into.AddRange(tiles);
    }

    /// <summary>For the view: the civilizations the frontier wall segments (DEF-07) of a settlement face, one bit per civilization (0 to 7).</summary>
    public int FrontierFacingMaskAt(int settlementIndex)
    {
        if (!IronChain || (uint)settlementIndex >= (uint)_settlements.Count) return 0;
        int mask = 0;
        if (_settlements[settlementIndex].Metal?.IronFacing is { } facing)
            foreach (int civ in facing) if ((uint)civ < 8) mask |= 1 << civ;
        return mask;
    }

    /// <summary>For the view: the index of the settlement whose staffed governor (TER-08) governs this one (itself for a seat), or -1: not governed or not the Iron chapter.</summary>
    public int ProvinceSeatAt(int settlementIndex)
        => IronChain && (uint)settlementIndex < (uint)_settlements.Count ? GovernorSeatOf(_settlements[settlementIndex]) : -1;

    /// <summary>The settlement is a province seat or member under a feudal contract (GOV-09): its local defense is stronger.</summary>
    public bool UnderFeudalContractAt(int settlementIndex) => UnderFeudalContract(_settlements[settlementIndex]);

    // ---- walls, castles and siege engines (DEF-06 to DEF-08, WAR-09) -------------------------------------

    /// <summary>A land tile with a sea (ocean or coast) tile beside it: a place a ship can tie up. Lakes and rivers are not harbors.</summary>
    private bool IsPortSite(int tile)
    {
        Span<int> neighbors = stackalloc int[6];
        int count = HexGrid.Neighbors(tile, _world.Width, _world.Height, neighbors);
        for (int k = 0; k < count; k++)
            if ((Biome)_world.Tile(neighbors[k]).BiomeId is Biome.Ocean or Biome.Coast) return true;
        return false;
    }

    /// <summary>Academies one civilization keeps (provisional): scholars are the largest single Insight role, so they are bounded by buildings, not by demand.</summary>
    private const int MaxAcademies = 3;
    private const int MaxMonasteries = 3;

    private int CivWorksCount(int civ, IronStructure kind)
    {
        int n = 0;
        foreach (SettlementState o in _settlements) if (o.Civilization == civ) n += IronWorksCount(o, kind);
        return n;
    }

    /// <summary>One scholar for each academy, once the civilization knows LRN-05 (the role is staffed from the town's adults, as a priest is; it does not create a person).</summary>
    private int ScholarSlots(SettlementState s)
    {
        if (!IronChain || !Done(s.Civilization, "LRN-05")) return 0;
        int slots = MuseumSeats(s) + IronWorksCount(s, IronStructure.Academy) +
            (FiefChain && Done(s.Civilization, "LRN-08") ? IronWorksCount(s, IronStructure.University) : 0) + SocietySeats(s);
        if (!FiefChain || !Done(s.Civilization, "LRN-07")) return slots;

        int monasteries = IronWorksCount(s, IronStructure.Monastery);
        int schools = IronWorksCount(s, IronStructure.CathedralSchool);
        int institutionSlots = monasteries + schools;
        slots += institutionSlots;

        int monks = MonksAt(s.Id);
        int staffedMonasteries = Math.Min(monasteries, monks / 4);
        int residentScholars = 0;
        foreach (FigureState f in Residents(s.Id)) if (f.Role == Role.Scholar) residentScholars++;
        int staffedSchools = residentScholars > 0 ? schools : 0;
        int staffedInstitutions = staffedMonasteries + staffedSchools;
        // LRN-07's 1.5 cap is converted to whole seats by nearest integer, with halves rounded up.
        // Base seats exist per monastery/school; bonus seats come only from staffed institutions.
        Fix64 bonusCapacity = Fix64.FromInt(staffedInstitutions) * (Modifier(s.Civilization, "scholar_cap") - Fix64.One);
        slots += Math.Max(0, (bonusCapacity + Fix64.Half).FloorToInt());
        return slots;
    }

    private int MonkSlots(SettlementState s)
        => FiefChain && Done(s.Civilization, "BEL-10") ? 4 * IronWorksCount(s, IronStructure.Monastery) : 0;

    private bool HospitalStaffed(SettlementState s)
    {
        if (!FiefChain || !Done(s.Civilization, "MED-07") || IronWorksCount(s, IronStructure.Hospital) == 0) return false;
        int physicians = 0, attendants = 0;
        foreach (FigureState f in Residents(s.Id))
        {
            if (f.Role == Role.Physician) physicians++;
            else if (f.Role == Role.Attendant) attendants++;
        }
        return physicians >= 1 && attendants >= 2;
    }

    public int MonkHeads(int civ)
    {
        if (!FiefChain) return 0;
        int n = 0;
        foreach (FigureState f in _figures)
            if (f.Role == Role.Monk && f.Civilization == civ) n++;
        return n;
    }

    public int MonksAt(int settlementIndex)
    {
        if (!FiefChain) return 0;
        int n = 0;
        foreach (FigureState f in Residents(_settlements[settlementIndex].Id)) if (f.Role == Role.Monk) n++;
        return n;
    }

    /// <summary>Scholars in post across a civilization, for the research system's Insight (48 a year each in the registry).</summary>
    public int ScholarHeads(int civ)
    {
        if (!IronChain) return 0;
        int n = 0;
        foreach (FigureState f in _figures)
            if (f.Role == Role.Scholar && f.Civilization == civ) n++;
        return n;
    }

    /// <summary>Scholar-equivalent Insight heads; university scholars contribute an additional half head in Fief.</summary>
    public Fix64 ScholarInsightHeads(int civ)
    {
        if (!FiefChain) return Fix64.FromInt(ScholarHeads(civ));
        Fix64 n = Fix64.Zero;
        foreach (SettlementState s in _settlements)
        {
            if (s.Civilization != civ) continue;
            int scholars = 0;
            foreach (FigureState f in Residents(s.Id)) if (f.Role == Role.Scholar) scholars++;
            n += Fix64.FromInt(scholars);
            if (Done(civ, "LRN-08") && IronWorksCount(s, IronStructure.University) > 0)
                n += Fix64.FromRatio(scholars, 2);
        }
        return n;
    }

    /// <summary>Fields a river town needs before it builds a water mill: there must be grain to grind (provisional).</summary>
    private const int MillFields = 6;

    /// <summary>Soldiers who crew a war galley (docs/MVP/26 §4 asks for a crew; four, like an engine, provisional).</summary>
    private const int GalleyCrew = 4;
    /// <summary>Soldiers who crew a galleon (SEA-13; six, a half again over a galley, provisional). While it holds a station they are out of the defense pool.</summary>
    public const int GalleonCrew = 6;

    /// <summary>A seaport's group cap multiplier (SEA-07 port_city_cap_support).</summary>
    private static readonly Fix64 PortGroupCapMult = Fix64.FromRatio(12, 10);

    /// <summary>
    /// How far a frontier segment reaches: a rival settlement this close is a neighbour worth a wall (hex tiles; provisional). Twelve is where two Iron claims
    /// meet (two radii of 5 and a gap of 2), the same border a castle stands on; at six no segment was built in 48 civilizations (docs/MVP/28 §9). It only picks the
    /// neighbour a segment faces: the tiles the segment guards are <c>PoliticsSystem.FrontierGuardTiles</c> from the town.
    /// </summary>
    private const int FrontierReach = 12;
    /// <summary>
    /// A castle is built on a border town: a rival settlement within this many tiles (provisional). Twelve is two Iron-era claim radii (5 + 5) and a gap of two
    /// tiles, the distance at which two civilizations' claims meet; eight left castles with 1 town in 40 on the measured maps (docs/MVP/28 §9).
    /// </summary>
    private const int CastleReach = 12;
    /// <summary>Soldiers needed in post for a castle to hold its region (the catalog says "garrison required"; the Captures minimum is four).</summary>
    private const int CastleGarrison = 4;
    /// <summary>Claim strength of a garrisoned castle's settlement (docs/MVP/26 §3.2 "strong claim anchor"; radius is already 5 in the Iron era; provisional).</summary>
    private static readonly Fix64 CastleClaimMult = Fix64.FromRatio(12, 10);
    /// <summary>Charcoal an engine in the field burns each season (docs/MVP/26 §3.2; provisional).</summary>
    private static readonly Fix64 EngineUpkeep = Fix64.FromRatio(1, 5);

    private bool HasStoneWalls(SettlementState s) => s.Structures[(int)Structure.StoneWalls] > 0;

    /// <summary>Hex distance to the nearest settlement of another civilization (Free Folk excluded), or a large number when none.</summary>
    private int NearestForeignDistance(SettlementState s)
    {
        int best = int.MaxValue;
        foreach (SettlementState o in _settlements)
        {
            if (o.Civilization == s.Civilization || o.Civilization < 0 || IsFreeFolk(o)) continue;
            best = Math.Min(best, HexGrid.Distance(o.SiteTile, s.SiteTile, _world.Width));
        }
        return best;
    }

    private bool IsFaced(SettlementState s, int civ) => s.Metal?.IronFacing?.Contains(civ) == true;

    /// <summary>The lowest-numbered rival civilization with a settlement within <see cref="FrontierReach"/> that none of this settlement's segments face yet; -1 when none.</summary>
    private int NextFrontierFacing(SettlementState s)
    {
        int best = -1;
        foreach (SettlementState o in _settlements)
        {
            if (o.Civilization == s.Civilization || o.Civilization < 0 || IsFreeFolk(o) || IsFaced(s, o.Civilization)) continue;
            if (HexGrid.Distance(o.SiteTile, s.SiteTile, _world.Width) > FrontierReach) continue;
            if (best < 0 || o.Civilization < best) best = o.Civilization;
        }
        return best;
    }

    /// <summary>
    /// A harbor stands in the settlement (SEA-07). Its port city holds 20% more people in its group cap, so a seaport can grow past an inland town of the same food,
    /// housing and water; those three still bind separately, so it never creates food, water or houses. It is also the end of a harbor-to-harbor trade route.
    /// </summary>
    public bool HasHarbor(int settlementIndex)
        => IronChain && IronWorksCount(_settlements[settlementIndex], IronStructure.Harbor) > 0;

    /// <summary>A war galley lies at this harbor with a crew of four supplied soldiers in post (SEA-09): the only ship that can blockade.</summary>
    public bool CrewedGalley(int settlementIndex)
        => IronChain && _settlements[settlementIndex] is { } s && IronWorksCount(s, IronStructure.Harbor) > 0 &&
           (IronWorksCount(s, IronStructure.Galley) > 0 && s.Metal is { } m && m.IronSoldiersSupplied >= GalleyCrew || CrewedGalleon(settlementIndex) || CrewedIronclad(settlementIndex));

    /// <summary>A galleon lies at this harbor with its crew of six supplied soldiers in post (SEA-13, Discovery only): it blockades like a galley and escorts convoys.</summary>
    public bool CrewedGalleon(int settlementIndex)
        => DiscoveryChain && _settlements[settlementIndex] is { } s && IronWorksCount(s, IronStructure.Harbor) > 0 && IronWorksCount(s, IronStructure.Galleon) > 0 &&
           s.Metal is { } m && m.IronSoldiersSupplied >= GalleonCrew;

    /// <summary>The station ship is wrecked or beaten and is gone: the galleon first, when there is one, else the galley.</summary>
    public void LoseGalley(int settlementIndex)
    {
        if (!IronChain || _settlements[settlementIndex].Metal?.IronWorks is not { } works) return;
        if (IndustryChain && works[(int)IronStructure.Ironclad] > 0 && CrewedIronclad(settlementIndex)) works[(int)IronStructure.Ironclad]--;
        else if (DiscoveryChain && works[(int)IronStructure.Galleon] > 0 && CrewedGalleon(settlementIndex)) works[(int)IronStructure.Galleon]--;
        else if (works[(int)IronStructure.Galley] > 0) works[(int)IronStructure.Galley]--;
    }

    /// <summary>A gatehouse stands on the settlement's wall (DEF-06): the wall's intact multiplier rises from 3.0 to 4.5.</summary>
    public bool HasGatehouse(int settlementIndex)
        => IronChain && _settlements[settlementIndex] is { } s && HasStoneWalls(s) && IronWorksCount(s, IronStructure.Gatehouse) > 0;

    /// <summary>A built frontier segment of this settlement faces the civilization (DEF-07): crossing it is harder, and only it.</summary>
    public bool FrontierWallFacing(int settlementIndex, int civ)
        => IronChain && _settlements[settlementIndex] is { } s && IronWorksCount(s, IronStructure.FrontierWall) > 0 && IsFaced(s, civ);

    /// <summary>A castle stands here and its garrison is in post and fed (DEF-08, WAR-07): the settlement is a strongpoint and a strong claim anchor.</summary>
    public bool CastleGarrisoned(int settlementIndex)
        => IronChain && _settlements[settlementIndex] is { } s && IronWorksCount(s, IronStructure.Castle) > 0 && s.Metal is { } m && m.IronSoldiersSupplied >= CastleGarrison;

    /// <summary>A Discovery settlement has a built DEF-10 bastion fort (it also needs its castle's garrison in post to count, see <c>PoliticsSystem.DefensesOf</c>).</summary>
    public bool BastionFortBuilt(int settlementIndex)
        => DiscoveryChain && IronWorksCount(_settlements[settlementIndex], IronStructure.BastionFort) > 0;

    /// <summary>A Fief settlement has a built DEF-09 concentric-castle upgrade.</summary>
    public bool ConcentricCastleBuilt(int settlementIndex)
        => FiefChain && IronWorksCount(_settlements[settlementIndex], IronStructure.ConcentricCastle) > 0;

    /// <summary>
    /// A professional army keeps a siege train (WAR-09): a forge town with soldiers wants one engine for every four of them, at most two. An engine is
    /// forged from wood, blocks and wrought iron (<c>make_siege_engine</c>); the want expands through the same graph as the arms.
    /// </summary>
    private void IronEngineWant(SettlementState s, MetalState m, MetalPlan plan)
    {
        if (!IronChain || m.Forges <= 0 || !Done(s.Civilization, "WAR-09")) return;
        int soldiers = m.IronSoldiersSupplied;
        int wanted = Math.Min(2, soldiers / 4);
        if (wanted <= 0) return;
        int slot = IronSlot(IronGood.Engine);
        plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(Fix64.FromInt(wanted), IronStock(s, IronGood.Engine)));
    }

    /// <summary>Takes up to <paramref name="max"/> whole engines from a settlement's store for a campaign train; returns how many left.</summary>
    public int TakeEngines(int settlementIndex, int max)
    {
        if (!IronChain || max <= 0) return 0;
        SettlementState s = _settlements[settlementIndex];
        int n = Math.Min(max, IronStock(s, IronGood.Engine).FloorToInt());
        if (n > 0) AddStock(s, IronSlot(IronGood.Engine), -Fix64.FromInt(n));
        return n;
    }

    /// <summary>Returns engines to a settlement's store when a siege ends (they came home with the host).</summary>
    public void ReturnEngines(int settlementIndex, int count)
    {
        if (!IronChain || count <= 0) return;
        AddStock(_settlements[settlementIndex], IronSlot(IronGood.Engine), Fix64.FromInt(count));
    }

    /// <summary>
    /// Pays one season of engine upkeep from the home settlement's charcoal (0.2 each) and returns how many engines ran; an engine whose charcoal is not in
    /// store stands idle that season (docs/MVP/25 §7: the train must be supplied).
    /// </summary>
    public int PayEngineUpkeep(int homeSettlement, int engines)
    {
        if (!IronChain || engines <= 0 || (uint)homeSettlement >= (uint)_settlements.Count) return 0;
        SettlementState s = _settlements[homeSettlement];
        int slot = MetalSlot(MetalGood.Charcoal);
        int running = Math.Min(engines, (Stock(s, slot) / EngineUpkeep).FloorToInt());
        if (running > 0) AddStock(s, slot, -EngineUpkeep * running);
        return running;
    }

    // ---- organized faith (BEL-09) ----------------------------------------------------------------------

    /// <summary>One year of a missionary's conversion: 1% of the eligible non-adherents (docs/MVP/25 §6); a season is a quarter of it.</summary>
    private static readonly Fix64 ConversionPerSeason = Fix64.FromRatio(1, 400);
    /// <summary>No settlement holds more than a quarter of its people in one foreign faith.</summary>
    private static readonly Fix64 ConversionCap = Fix64.FromRatio(1, 4);
    /// <summary>Extra claim pressure a foreign faith lends its civilization in a settlement where it is spreading, at the cap (BEL-09 soft_claim_pressure +5%).</summary>
    private static readonly Fix64 FaithClaimPressure = Fix64.FromRatio(5, 100);

    /// <summary>One missionary for each Temple, once the civilization knows Organized Faith (a role staffed by an adult who preaches all season).</summary>
    private int MissionarySlots(SettlementState s)
        => IronChain && Done(s.Civilization, "BEL-09") && s.Civic is { Temples: > 0 } c ? c.Temples : 0;

    /// <summary>How many missionaries are in post at a settlement.</summary>
    public int Missionaries(int settlementIndex)
    {
        if (!IronChain) return 0;
        int n = 0;
        foreach (FigureState f in Residents(_settlements[settlementIndex].Id)) if (f.Role == Role.Missionary) n++;
        return n;
    }

    /// <summary>The share of a settlement's people who follow a civilization's faith (0 until a missionary has come).</summary>
    public Fix64 FaithShare(int settlementIndex, int faithCiv)
        => IronChain && _settlements[settlementIndex].Metal?.IronFaith is { } faith && (uint)faithCiv < (uint)faith.Length ? faith[faithCiv] : Fix64.Zero;

    /// <summary>
    /// One missionary-season of preaching (BEL-09): converts 1% a year of the people who do not yet follow the faith, never past a quarter of the settlement, never in
    /// the faith's own civilization. Ownership never changes. Returns the share converted this season.
    /// </summary>
    public Fix64 ConvertTo(int settlementIndex, int faithCiv, int season)
    {
        SettlementState s = _settlements[settlementIndex];
        if (!IronChain || faithCiv == s.Civilization || (uint)faithCiv >= (uint)CivilizationCount) return Fix64.Zero;
        MetalState m = EnsureMetal(s);
        if (m.IronFaith is null)
        {
            m.IronFaith = new Fix64[CivilizationCount];
            m.IronFaithSeason = new int[CivilizationCount];
            Array.Fill(m.IronFaithSeason, -1);
        }
        Fix64 now = m.IronFaith[faithCiv];
        Fix64 gain = Fix64.Min(ConversionCap - now, ConversionPerSeason * (Fix64.One - now));
        if (gain > Fix64.Zero) m.IronFaith[faithCiv] = now + gain;
        m.IronFaithSeason![faithCiv] = season; // the preacher came, even if the settlement is at its cap
        return Fix64.Max(Fix64.Zero, gain);
    }

    /// <summary>
    /// The claim emission a faith lends its civilization at a settlement, as a share of the settlement's own emission: up to 5% at a quarter converted, and only while a
    /// missionary keeps coming (this season or the last). It adds to the faith civilization's claim around the town and never moves the town itself.
    /// </summary>
    public Fix64 FaithClaimShare(int settlementIndex, int faithCiv, int season)
    {
        if (!IronChain || _settlements[settlementIndex].Metal is not { IronFaith: { } faith, IronFaithSeason: { } last } || (uint)faithCiv >= (uint)faith.Length) return Fix64.Zero;
        return faith[faithCiv] > Fix64.Zero && season - last[faithCiv] <= 1 ? faith[faithCiv] / ConversionCap * FaithClaimPressure : Fix64.Zero;
    }

    // ---- roads, bridges and relays (TRN-07, TRN-08, COM-08) ------------------------------------------------

    /// <summary>River tiles on the straight line from the capital to a settlement: a road over them is incomplete without a bridge (TRN-08). Zero for the capital.</summary>
    private int RiversOnLink(SettlementState s)
    {
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id) return 0;
        HexGrid.Coordinates(_settlements[capital].SiteTile, _world.Width, out int fx, out int fy);
        HexGrid.Coordinates(s.SiteTile, _world.Width, out int tx, out int ty);
        int steps = Math.Max(1, HexGrid.Distance(_settlements[capital].SiteTile, s.SiteTile, _world.Width));
        int rivers = 0;
        for (int k = 0; k <= steps; k++)
            if (_world.Tile(HexGrid.Index(fx + (tx - fx) * k / steps, fy + (ty - fy) * k / steps, _world.Width, _world.Height)).River) rivers++;
        return rivers;
    }

    /// <summary>
    /// The tiles of a settlement's paved link to its capital, from the capital to the settlement along the same straight line the bridge and Cohesion rules use, when the
    /// link is complete (a road, and a bridge where it crosses a river) and the civilization knows TRN-07. Empty otherwise. Politics adds the road's claim bonus on them.
    /// </summary>
    public void RoadClaimTiles(int settlementIndex, List<int> into)
    {
        SettlementState s = _settlements[settlementIndex];
        if (!IronChain || !Done(s.Civilization, "TRN-07") || !RoadLinked(s)) return;
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id) return;
        HexGrid.Coordinates(_settlements[capital].SiteTile, _world.Width, out int fx, out int fy);
        HexGrid.Coordinates(s.SiteTile, _world.Width, out int tx, out int ty);
        int steps = Math.Max(1, HexGrid.Distance(_settlements[capital].SiteTile, s.SiteTile, _world.Width));
        for (int k = 0; k <= steps; k++) into.Add(HexGrid.Index(fx + (tx - fx) * k / steps, fy + (ty - fy) * k / steps, _world.Width, _world.Height));
    }

    /// <summary>
    /// For the view: the tiles of a settlement's paved link to its capital, from the capital to the settlement along the straight line the road, bridge and
    /// Cohesion rules use, once the road is built (TRN-07), whether or not a needed bridge is yet. False (and nothing added) with no road or for the capital.
    /// <paramref name="bridged"/> says a bridge stands, so a river tile on the line is crossed; without one the road stops at the river.
    /// </summary>
    public bool RoadTilesForView(int settlementIndex, List<int> into, out bool bridged)
    {
        bridged = false;
        if (!IronChain || (uint)settlementIndex >= (uint)_settlements.Count) return false;
        SettlementState s = _settlements[settlementIndex];
        if (IronWorksCount(s, IronStructure.Road) == 0) return false;
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id) return false;
        bridged = IronWorksCount(s, IronStructure.Bridge) > 0;
        HexGrid.Coordinates(_settlements[capital].SiteTile, _world.Width, out int fx, out int fy);
        HexGrid.Coordinates(s.SiteTile, _world.Width, out int tx, out int ty);
        int steps = Math.Max(1, HexGrid.Distance(_settlements[capital].SiteTile, s.SiteTile, _world.Width));
        for (int k = 0; k <= steps; k++) into.Add(HexGrid.Index(fx + (tx - fx) * k / steps, fy + (ty - fy) * k / steps, _world.Width, _world.Height));
        return true;
    }

    private bool RoadWanted(SettlementState s)
    {
        int civ = s.Civilization;
        if (IronWorksCount(s, IronStructure.Road) > 0 || !IsMember(s, civ)) return false;
        int capital = CapitalOf(civ);
        return capital >= 0 && capital != s.Id && LandConnected(_settlements[capital].SiteTile, s.SiteTile) &&
            WalkingTiles(_settlements[capital].SiteTile, s.SiteTile) > _civic.OverreachFree;
    }

    /// <summary>A settlement is road-linked to its capital when it has a paved link and, if that link crosses a river, a bridge too.</summary>
    private bool RoadLinked(SettlementState s)
        => IronChain && IronWorksCount(s, IronStructure.Road) > 0 && (RiversOnLink(s) == 0 || IronWorksCount(s, IronStructure.Bridge) > 0);

    /// <summary>
    /// The walking distance to the capital as the Cohesion strain sees it: a road-linked settlement moves x1.5 faster along its link (TRN-07), so the
    /// distance counts as two thirds, rounded up. Unlinked settlements, and every Bronze settlement, keep the plain walk.
    /// </summary>
    private int RoadAdjustedWalk(SettlementState s, int walk)
        => IndustryChain && RailRunning(s) ? Math.Max(1, (walk + 4) / 5) // TRN-12: a running railway moves people and armies five times faster along its line
        : RoadLinked(s) && Done(s.Civilization, "TRN-07")
            ? (DiscoveryChain && Done(s.Civilization, "TRN-10") ? (walk * 4 + 8) / 9 : (walk * 2 + 2) / 3) // TRN-10 maintained roads: a further x1.5 (road_speed)
            : walk;

    // ---- orchards (FOR-08) ---------------------------------------------------------------------------------

    /// <summary>Orchard plots one iron-knife holder can graft and keep grafted (provisional).</summary>
    private const int GraftedPlotsPerBlade = 2;

    /// <summary>
    /// FOR-08 grafting: a mature orchard plot gives twice the fruit when it is grafted, and a plot is grafted when a T11 or T12 kit holder of the settlement has
    /// it among the (two) plots he or she keeps (plots in order). Without an iron blade no plot is grafted; a Bronze economy never grafts. Fruit is the only
    /// output here: wine and oil need the press chain, which is not built yet.
    /// </summary>
    private Fix64 GraftedOrchardFactor(SettlementState s, int plotIndex)
    {
        if (!IronChain || !Done(s.Civilization, "FOR-08")) return Fix64.One;
        int blades = 0;
        foreach (FigureState f in Residents(s.Id)) if (f.Age >= 14 && f.Kit >= 11) blades++;
        return plotIndex < blades * GraftedPlotsPerBlade ? Fix64.FromInt(2) : Fix64.One;
    }

    /// <summary>
    /// A grafted orchard plot also gives a litre of grapes or olives a year (docs/MVP/26 §2.1: 1 L per orchard work-season of the grafted plot): olives on dry ground
    /// (grassland, savanna, open woodland), grapes on wet or wooded ground (forest, wetland), none elsewhere. They are goods for pressing and trade, not food in store,
    /// so they feed no one and create no calories.
    /// </summary>
    private void HarvestGrafted(SettlementState s, OrchardPlot plot, int plotIndex)
    {
        if (!IronChain || GraftedOrchardFactor(s, plotIndex) <= Fix64.One) return;
        IronGood crop = (Biome)_world.Tile(plot.Tile).BiomeId switch
        {
            Biome.GrasslandSteppe or Biome.Savanna or Biome.OpenWoodland => IronGood.Olive,
            Biome.TemperateForest or Biome.TropicalForest or Biome.Wetland => IronGood.Grape,
            _ => IronGood.Count,
        };
        if (crop != IronGood.Count) AddStock(s, IronSlot(crop), Fix64.One);
    }

    // ---- public grain (FOD-09) ----------------------------------------------------------------------------

    /// <summary>The most a town can take in as public grain in a season, as a share of a ration per person (the transfer's capacity limit; provisional).</summary>
    private static readonly Fix64 PublicGrainRate = Fix64.FromRatio(1, 4);

    /// <summary>
    /// Public grain supply (docs/MVP/26 §5.2, FOD-09): a town or city holds a reserve target of one ration per person, and grain moves to it from sister
    /// settlements in sharing reach, but only the grain a donor holds above its own one-season winter need, and at most a quarter-ration per person per
    /// season. Physical grain moves from one store to another, so none is created; the catalog's "+25% cap" is the outcome the oracle looks for, not a multiplier
    /// applied here. Returns the grain units moved, for tests and screens.
    /// </summary>
    private Fix64 SharePublicGrain(int civ, int reach)
    {
        if (!Done(civ, "FOD-09")) return Fix64.Zero;
        Fix64 movedTotal = Fix64.Zero;
        for (int r = 0; r < _settlements.Count; r++)
        {
            SettlementState receiver = _settlements[r];
            int pop = Population(receiver.Id);
            if (receiver.Civilization != civ || IsFreeFolk(receiver) || pop == 0 || receiver.Civic is not { Tier: >= 1 }) continue;
            Fix64 need = Fix64.Min(Fix64.FromInt(pop) - FoodStores(receiver), Fix64.FromInt(pop) * PublicGrainRate);
            Fix64 receiverValue = FoodValue(Good.Grain, receiver);
            for (int d = 0; d < _settlements.Count && need > Epsilon && receiverValue > Fix64.Zero; d++)
            {
                SettlementState donor = _settlements[d];
                if (d == r || donor.Civilization != civ || IsFreeFolk(donor) || Population(donor.Id) == 0 ||
                    HexGrid.Distance(donor.SiteTile, receiver.SiteTile, _world.Width) > reach) continue;
                Fix64 surplus = FoodStores(donor) - FoodNeed(donor, true); // above its one-season winter reserve
                Fix64 donorValue = FoodValue(Good.Grain, donor);
                if (surplus <= Epsilon || donorValue <= Fix64.Zero) continue;
                Fix64 units = Fix64.Min(Fix64.Min(need / receiverValue, surplus / donorValue), donor.Stores[(int)Good.Grain]);
                if (units <= Epsilon) continue;
                donor.Stores[(int)Good.Grain] -= units;
                receiver.Stores[(int)Good.Grain] += units;
                RecordSupplyTransfer(donor.Id, receiver.Id, "G-GRAIN", units);
                need -= units * receiverValue;
                movedTotal += units;
            }
        }
        return movedTotal;
    }

    // ---- water and health -------------------------------------------------------------------------------

    /// <summary>A town's water-limited size before any aqueduct: 60 people plus 8 for each fresh-water tile in its range, at most 150 (provisional; the oracle screen used 80).</summary>
    private Fix64 WaterCapBase(SettlementState s)
    {
        int fresh = 0;
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            WorldEconomyTile t = _world.Tile(tile);
            if (t.River || t.Lake || t.FreshWater) fresh++;
        }
        // A windlass well (MEC-04) reaches a deep source and counts as a fresh-water tile; it adds no new source to the map.
        return Fix64.FromInt(Math.Min(150, 60 + 8 * (fresh + IronWorksCount(s, IronStructure.WindlassWell))));
    }

    /// <summary>
    /// The water-limited size of a town (docs/MVP/25 §5, 26 §3.2): an aqueduct raises it by 40%, and it creates neither food nor housing. It binds only in the
    /// Iron chapter once a civilization has its own KEY-4 (E4 is hidden before then); otherwise there is no limit. It is one more term in the cap that
    /// makes a town bud, so a town short of water splits instead of crowding.
    /// </summary>
    private Fix64 WaterCap(SettlementState s)
    {
        if (!IronChain || !Done(s.Civilization, "KEY-4")) return Plenty;
        Fix64 cap = WaterCapBase(s);
        return IronWorksCount(s, IronStructure.Aqueduct) > 0 ? cap * Fix64.FromRatio(14, 10) : cap;
    }

    /// <summary>Density-disease pressure multiplier from an aqueduct (x0.85) and a bathhouse (x0.75) in the Iron chapter; they multiply when both stand.</summary>
    private Fix64 IronSanitationFactor(SettlementState s)
    {
        if (!IronChain) return Fix64.One;
        Fix64 factor = Fix64.One;
        if (IronWorksCount(s, IronStructure.Aqueduct) > 0) factor *= Fix64.FromRatio(85, 100);
        if (IronWorksCount(s, IronStructure.Bathhouse) > 0) factor *= Fix64.FromRatio(75, 100);
        return factor;
    }

    /// <summary>
    /// MED-05 (medical texts) strengthens the care effects already in play by 15% of their reduction, without compounding on itself: a care
    /// multiplier m becomes 1 - (1 - m) x 1.15 (0.70 becomes 0.655). It applies in the Iron chapter to remedies, wound care, midwives and sickness
    /// care; the physician role is a separate piece.
    /// </summary>
    private Fix64 MedCare(int civ, Fix64 multiplier)
        => IronChain && Done(civ, "MED-05") ? Fix64.Max(Fix64.Zero, Fix64.One - (Fix64.One - multiplier) * Fix64.FromRatio(115, 100)) : multiplier;

    // ---- construction ---------------------------------------------------------------------------------

    /// <summary>
    /// Structures only the Iron chapter builds (docs/MVP/26 §3.2). They are kept apart from the E2/E3 <c>Structure</c> array, which every Bronze hash
    /// covers. Append only; the order is the order a settlement considers them.
    /// </summary>
    private enum IronStructure : byte
    {
        Crane, WindlassWell, Terrace, Aqueduct, Bathhouse, Theatre, Road, Bridge, Gatehouse, FrontierWall, Castle, Harbor, Galley, Academy, GreatLibrary, GreatLighthouse, GreatDome, Press,
        // Appended after the first Iron checksums were fixed (docs/MVP/29): hashed only while non-zero, see HashIronWorks.
        WaterMill, Colonnade,
        // Faith & Fief (docs/MVP/27 §5.1, §5.2; M12 WP-E5-5): built only in a Fief match, appended after the Iron structures and hashed only while non-zero.
        Windmill, Sawmill, BlastFurnace, Monastery, University, Hospital, ConcentricCastle, PowderMill, PrintShop, ClockTower, GothicCathedral, CathedralSchool,
        // The Arsenal (docs/MVP/37-arsenal.md) retires PowderMill: that entry keeps its number so saved games and hashes stay valid, but nothing builds it.
        Arsenal,
        // The Discovery chapter (docs/MVP/38 §5.1): built and counted only in a Discovery match, written to snapshots only there (SnapshotIronStructureCount).
        AtmosphericEngine, CokeOven, NavigationCanal, Galleon, Factory, ExchangeHouse, BastionFort, BotanicalGarden, LearnedSociety, RenaissancePalace,
        // The Industry chapter (docs/MVP/41 §5.1, M14 WP-E7-5): built and counted only in an Industry match, written to snapshots only there (SnapshotIronStructureCount).
        WattEngine, PuddlingMill, BessemerConverter, SteamSawmill, GeneratorHouse,
        // Rail, wire and steam at sea (docs/MVP/41 §5.2, M14 WP-E7-6): built and counted only in an Industry match.
        Railway, TelegraphLine, CableStation, CoalingStation,
        // The factory town (docs/MVP/41 §5.3, M14 WP-E7-7): built and counted only in an Industry match.
        TerraceBlock, Gasworks,
        // Public health (docs/MVP/41 §5.4, M14 WP-E7-8): built and counted only in an Industry match.
        SewerSystem, Waterworks,
        // Mind and state (docs/MVP/41 §5.5, M14 WP-E7-9): built and counted only in an Industry match.
        Polytechnic, Museum, GreatExhibitionHall,
        // War (docs/MVP/41 §5.7, M14 WP-E7-10): built and counted only in an Industry match.
        CoastalBattery, Ironclad,
        // Modern grid (docs/MVP/42 §5.1): structures and link rows, inert outside Modern.
        PowerStation, GridLine,
        // Modern clean grid sources (appended after the first Modern snapshot; WP-E8-5).
        HydroelectricDam,
        // Oil extraction and refining (docs/MVP/42 §5.2, WP-E8-6).
        OilWell, Refinery,
        // R&D laboratories (docs/MVP/42 §5.4, WP-E8-8); appended after Modern snapshot v53.
        ResearchLaboratory, ComputingCenter,
        NuclearReactor,
        Highway, Airfield,
        // Cultural broadcasting (docs/MVP/42 §5.6, WP-E8-9).
        BroadcastStudio,
        // Nuclear arsenal foundations (docs/MVP/43 §6.5.1; E8 only).
        EnrichmentWorks, RadarStation,
        // E8 launch and intelligence systems; append-only for snapshots and hashes.
        LaunchSite, OrbitalLaunchWonder, IntelligenceService,
        // Aquaculture (HNT-14): Modern fish farm, independent of wild fish stocks.
        AquacultureFarm,
        // Scrap recycling and electric steelmaking (FIR-14).
        ElectricArcFurnace,
        Count
    }

    /// <summary>What a structure needs: its unlocking project, labor in work-seasons, and materials paid at completion (docs/MVP/26 §3.2; all provisional).</summary>
    private readonly record struct IronSpec(string Name, string Unlock, int Labor, int Block, int Ashlar, int Wood, int Bloom,
        bool Large = false, bool Stone = false, bool Infrastructure = false, int Wheel = 0, int Plank = 0, int Glass = 0, int PlateGlass = 0,
        int Copper = 0, int Steel = 0, int Alloy = 0, int Aluminium = 0);

    // Large: a treadwheel crane halves the labor (MEC-06). Stone: STN-12 shortens stone work. Infrastructure: surveying (NUM-07) shortens fields, roads and aqueducts.
    private static readonly IronSpec[] IronSpecs =
    {
        new("crane", "MEC-06", 16, 0, 0, 8, 2),
        new("windlass_well", "MEC-04", 8, 0, 0, 4, 0),
        new("terrace", "AGR-08", 8, 4, 0, 2, 0, Infrastructure: true),
        new("aqueduct", "BLD-10", 40, 20, 8, 5, 0, Large: true, Stone: true, Infrastructure: true),
        new("bathhouse", "MED-06", 20, 8, 0, 4, 0, Stone: true),
        new("theatre_arena", "ART-08", 24, 12, 0, 4, 0, Stone: true),
        // A paved link from a settlement to its capital (provisional: the catalog gives no road cost). Surveying shortens it; a bridge is the 26 §3.2 row.
        new("road", "TRN-07", 12, 6, 0, 0, 0, Infrastructure: true),
        new("bridge", "TRN-08", 16, 6, 2, 2, 0, Stone: true),
        // Defense works (docs/MVP/26 §3.2): a gatehouse on a wall, a frontier segment facing one neighbour, a castle on the border.
        new("gatehouse", "DEF-06", 30, 12, 0, 6, 0, Stone: true),
        new("frontier_wall_segment", "DEF-07", 12, 4, 0, 2, 0, Stone: true),
        new("castle", "DEF-08", 60, 0, 20, 12, 2, Large: true, Stone: true),
        // A harbor on a coast site (docs/MVP/26 §3.2): piers of block and timber.
        new("harbor", "SEA-07", 24, 8, 0, 12, 0, Stone: true),
        // A war galley (docs/MVP/25 §7): timber and iron fittings, laid down at a harbor.
        new("galley", "SEA-09", 20, 0, 0, 14, 1),
        // An academy: a hall of block and timber (docs/MVP/26 §3.2).
        new("academy", "LRN-05", 16, 8, 0, 2, 0, Stone: true),
        // The three Iron Wonders (docs/MVP/25 Q7: buildable as normal Wonders; the catalog gives no cost, so these are provisional and sized like the E3 ziggurat's 200 work-seasons).
        new("great_library", "LRN-06", 150, 60, 40, 30, 4, Large: true, Stone: true),
        new("great_lighthouse", "SEA-08", 120, 40, 30, 40, 4, Large: true, Stone: true),
        new("great_dome", "BLD-11", 180, 80, 60, 20, 6, Large: true, Stone: true),
        // A screw press for wine and oil (docs/MVP/26 §3.2): timber and two litres of bloom for the screw.
        new("press", "MEC-05", 8, 0, 0, 4, 2),
        // A water mill on a river (docs/MVP/26 §3.2, registry water_mill): the wheel is a made good, the rest is block and timber.
        new("water_mill", "NRG-03", 18, 6, 0, 8, 0, Stone: true, Wheel: 1),
        // The colonnade of a Temple (registry temple_tier2): dressed stone and timber.
        new("temple_tier2", "STN-12", 16, 0, 8, 4, 0, Stone: true),
        // Faith & Fief (all provisional, docs/MVP/27 §5): a windmill is a timber post mill (18 wood, one wheel, no dressed blocks: blocks were the late-game bottleneck that left second sources unbuilt, F-T2); a sawmill timber, block and a litre of bloom for the saw;
        // a blast furnace is block (the registry's 16 block and 8 fired brick, counted as 24 block) and timber.
        new("windmill", "NRG-05", 24, 0, 0, 18, 0, Wheel: 1),
        new("sawmill", "WOD-09", 20, 4, 0, 10, 1),
        new("blast_furnace", "MET-12", 40, 24, 0, 6, 0, Stone: true),
        new("monastery", "BEL-10", 30, 12, 0, 6, 0, Stone: true),
        new("university", "LRN-08", 40, 16, 0, 6, 0, Stone: true, Plank: 4),
        new("hospital", "MED-07", 24, 8, 0, 4, 0, Stone: true),
        // DEF-09 concentric fortification: a Fief-only upgrade, built at an already garrisoned castle.
        new("concentric_castle", "DEF-09", 80, 0, 24, 12, 2, Large: true, Stone: true),
        // CHM-07 gunpowder workshop (all first-pass values provisional).
        new("powder_mill", "CHM-07", 16, 4, 0, 8, 0),
        // COM-10 print shop (catalog materials; build only in Fief).
        new("print_shop", "COM-10", 16, 0, 0, 4, 1, Plank: 2),
        // MEC-08 Clock Tower (Fief): 30 work, ten block, one bloom iron, four timber.
        new("clock_tower", "MEC-08", 30, 10, 0, 4, 1),
        // BLD-12 Gothic Cathedral (Fief): draft registry hypothesis; one world Wonder, staffed Master Mason, glass glazing input.
        new("gothic_cathedral", "BLD-12", 120, 0, 40, 20, 0, Large: true, Stone: true, Glass: 4),
        // LRN-07 cathedral school: draft fit hypothesis matched to the monastery's construction scale.
        new("cathedral_school", "LRN-07", 30, 12, 0, 6, 0, Stone: true),
        // Arsenal (docs/MVP/37-arsenal.md): provisional cost, above a castle and below a wonder.
        new("arsenal", "WAR-12", 100, 12, 24, 12, 4, Large: true, Stone: true),
        // NRG-06 atmospheric engine (registry: 4 cast iron, 8 block, 6 timber; the cast iron is counted as bloom iron), a Discovery-only structure.
        new("atmospheric_engine", "NRG-06", 36, 8, 0, 6, 4, Stone: true),
        // FIR-12 coke oven (registry: 12 fired brick, 4 clay; the brick is counted as block as the blast furnace's is, the clay is not charged).
        new("coke_oven", "FIR-12", 20, 12, 0, 2, 0, Stone: true),
        // TRN-11 navigation canal (registry: 2.0 labor and 1 timber a tile; provisional 12 tiles of line).
        new("navigation_canal", "TRN-11", 24, 0, 0, 12, 0, Infrastructure: true),
        // A galleon (SEA-13, docs/MVP/38 §5.2): the Discovery war and convoy ship, laid down at a harbor (timber and iron; provisional).
        new("galleon", "SEA-13", 30, 0, 0, 20, 4),
        // A factory (MEC-10, docs/MVP/38 §5.7): block, timber and cast iron (the registry's 4 cast, counted as iron; provisional).
        new("factory", "MEC-10", 50, 20, 0, 10, 4, Stone: true),
        // An exchange house (TRD-11, docs/MVP/38 §5.2): the registry's 14 block and 6 wood, in a harbor town (provisional).
        new("exchange_house", "TRD-11", 30, 14, 0, 6, 0, Stone: true),
        // A bastion fort (DEF-10, docs/MVP/38 §5.6): the registry's 40 block and 20 fired brick, counted as block (provisional).
        new("bastion_fort", "DEF-10", 70, 60, 0, 0, 0, Stone: true),
        // A botanical garden (FOR-09, docs/MVP/38 §5.4): the registry's 4 wood and 6 stone (provisional); it works only with a botanist.
        new("botanical_garden", "FOR-09", 20, 0, 6, 4, 0),
        // A learned society (LRN-09, docs/MVP/38 §5.3): the registry's 10 block, 4 wood and 4 planks (provisional); it works only with scholars in it.
        new("learned_society", "LRN-09", 24, 10, 0, 4, 0, Stone: true, Plank: 4),
        // The Renaissance Palace (BLD-13, docs/MVP/38 §5.7): the registry's 50 ashlar, 20 wood and 6 plate glass, 150 work-seasons; one in the world, a staffed master mason (provisional).
        new("renaissance_palace", "BLD-13", 150, 0, 50, 20, 0, Large: true, Stone: true, PlateGlass: 6),
        // The Industry works (docs/MVP/41 §5.1; registry costs, the cast and wrought iron counted as bloom iron and the fired brick as block, as the E6 engine's were; all provisional).
        new("watt_engine", "NRG-07", 40, 8, 0, 6, 6, Stone: true),
        new("puddling_mill", "MET-14", 50, 28, 0, 0, 4, Stone: true),
        new("bessemer_converter", "MET-15", 60, 32, 0, 0, 6, Stone: true),
        new("steam_sawmill", "WOD-11", 30, 6, 0, 8, 3, Stone: true),
        new("generator_house", "NRG-08", 30, 8, 0, 0, 7, Stone: true),
        // A railway (TRN-12, registry: 3.0 labor and 1 sleeper timber a tile, 1 rail a tile; the rails are paid separately, by the line's length): the fixed part of a line of about 12 tiles.
        new("railway", "TRN-12", 36, 0, 0, 12, 0, Infrastructure: true),
        // A telegraph line (COM-12, registry: 0.5 labor, 1 timber and 0.1 copper a tile; the fixed part of a line of about 12 tiles) and a cable station (COM-19, registry: 10 block, 4 timber and 4 cable, the cable paid separately).
        new("telegraph_line", "COM-12", 10, 0, 0, 12, 1, Infrastructure: true),
        new("cable_station", "COM-19", 40, 10, 0, 4, 0, Stone: true),
        // A coaling station (SEA-18, registry: 8 block and 6 timber): a bunker at a harbor or colony where steamships take coal.
        new("coaling_station", "SEA-18", 20, 8, 0, 6, 0, Stone: true),
        // A terrace block (BLD-18, registry: 20 fired brick, 8 tile and 4 timber): stone block and timber stand in for the brick, as the coaling station does.
        new("terrace_block", "BLD-18", 25, 16, 0, 6, 0, Stone: true),
        // A gasworks (FIR-13, registry: 14 fired brick, 4 cast iron and 6 block): block and timber stand in for the brick.
        new("gasworks", "FIR-13", 35, 16, 0, 2, 0, Stone: true),
        // A sewer system (MED-12, registry: 24 fired brick, 6 cement and 12 block) and a waterworks (MED-16, registry: 4 wrought iron, 10 block and 4 cement): block stands in for the brick.
        new("sewer_system", "MED-12", 60, 24, 0, 0, 0, Stone: true, Infrastructure: true),
        new("waterworks", "MED-16", 35, 10, 0, 0, 4, Stone: true),
        // A polytechnic institute (LRN-15, registry: 14 block, 6 plank and 4 glass) and a museum (ART-11, registry: 12 block, 4 plank and 4 glass).
        new("polytechnic", "LRN-15", 30, 14, 0, 0, 0, Stone: true, Plank: 6, Glass: 4),
        new("museum", "ART-11", 28, 12, 0, 0, 0, Stone: true, Plank: 4, Glass: 4),
        // The Great Exhibition Hall (BLD-17, registry: 24 wrought iron, 10 plate glass and 30 block): raw iron stands in for the wrought iron; plate glass comes from the realm's stores as the palace's does.
        new("great_exhibition_hall", "BLD-17", 160, 30, 0, 0, 24, Large: true, Stone: true, PlateGlass: 10),
        // A coastal battery (DEF-11, registry: 20 block and 8 cast iron) and an ironclad (SEA-17: iron plate and timber from a harbor yard, steel plate paid on completion).
        new("coastal_battery", "DEF-11", 40, 20, 0, 0, 8, Large: true, Stone: true),
        new("ironclad", "SEA-17", 90, 0, 0, 12, 24),
        // Modern coal power (docs/MVP/42 §5.1; 30 units on 10 L reuses the E7 Watt input until E8 fit data exists).
        new("power_station", "NRG-09", 80, 30, 0, 0, 0, Stone: true, Copper: 7, Steel: 6),
        // One capital link to a settlement; labor and copper/steel scale with route length (0.5 ws and 0.1 of each per tile).
        new("grid_line", "NRG-09", 0, 0, 0, 0, 0, Infrastructure: true),
        // A staffed river dam supplies the shared grid without fuel (docs/MVP/42 §5.1; output provisional).
        new("hydroelectric_dam", "NRG-11", 100, 60, 0, 0, 0, Stone: true, Steel: 8),
        // An oil well taps a finite, seep-signaled field; the refinery's recipe turns crude into fuel (docs/MVP/42 §5.2; yields provisional).
        new("oil_well", "MIN-13", 35, 0, 0, 8, 0, Steel: 2),
        new("refinery", "MIN-13", 60, 20, 0, 0, 0, Stone: true, Steel: 3),
        // A staffed R&D laboratory adds one researcher (docs/MVP/42 §5.4; registry materials).
        new("research_laboratory", "LRN-12", 40, 16, 0, 0, 0, Stone: true, Glass: 4, Steel: 2),
        // The staffed computing center raises researcher output (docs/MVP/42 §5.4; provisional materials).
        new("computing_center", "MEC-13", 50, 20, 0, 0, 0, Stone: true, Glass: 4, Copper: 6, Steel: 8),
        // Nuclear fission is a high-output, fuel-free source; alloy stock is made through MET-16/17.
        new("reactor", "NRG-12", 120, 40, 0, 0, 0, Stone: true),
        // Highways are capital links (2 work, 1 cement and 0.1 steel per route tile); airfields are fueled hubs.
        new("highway", "TRN-14", 0, 0, 0, 0, 0, Infrastructure: true),
        new("airfield", "TRN-15", 55, 0, 0, 0, 8, Stone: true),
        // A staffed city studio projects culture into nearby rival territory (docs/MVP/42 §5.6; provisional cost).
        new("broadcast_studio", "ART-12", 35, 12, 0, 0, 0, Stone: true, Steel: 4),
        // WAR-16 enrichment works: one staffed City on the grid; concrete is charged through the large-work rule.
        new("enrichment_works", "WAR-16", 160, 0, 0, 0, 0, Large: true, Stone: true, Alloy: 20),
        // DEF-13 radar protects nearby settlements from bomber interception checks (docs/MVP/42 §5.8a).
        new("radar_station", "DEF-13", 55, 20, 0, 0, 0, Stone: true, Copper: 4, Steel: 10),
        // WAY-15's two-step orbital project and WAR-19 intelligence service (docs/MVP/42 §5.8).
        new("launch_site", "WAY-15", 70, 24, 0, 0, 0, Stone: true, Steel: 12, Aluminium: 8),
        new("orbital_launch", "WAY-15", 180, 40, 0, 0, 0, Large: true, Stone: true, Glass: 8, Steel: 20, Aluminium: 20),
        new("intelligence_service", "WAR-19", 45, 14, 0, 0, 0, Stone: true, Glass: 4, Copper: 4, Steel: 4),
        // HNT-14 fish farm: provisional block, timber and steel costs; it produces independently of tile stocks.
        new("aquaculture_farm", "HNT-14", 30, 8, 0, 4, 0, Stone: true, Steel: 2),
        // FIR-14 arc furnace: provisional grid-connected scrap recycler.
        new("electric_arc_furnace", "FIR-14", 70, 20, 0, 0, 0, Stone: true, Copper: 4, Steel: 8),
    };

    /// <summary>
    /// The labor a structure costs this settlement: its listed work-seasons, shortened by the civilization's general construction research (BLD-11, MEC-04:
    /// stat <c>build_labor</c>), stone-work research (STN-12), surveying for fields, roads and aqueducts (NUM-07, an efficiency of 1.15 meaning labor /1.15), and
    /// a crane for large works (x0.5). Each factor is exactly 1 until its project is complete, so the Bronze economy is unaffected.
    /// </summary>
    private Fix64 IronLaborOf(SettlementState s, IronSpec spec)
    {
        int civ = s.Civilization;
        Fix64 baseLabor = spec.Name == "grid_line" ? Fix64.FromRatio(ModernGridLineTiles(s), 2) :
            spec.Name == "highway" ? Fix64.FromInt(ModernHighwayTiles(s) * 2) : Fix64.FromInt(spec.Labor);
        Fix64 labor = baseLabor * Modifier(civ, "build_labor");
        labor *= CityBuildLaborFactor(s); // BLD-13 (Discovery): a City builds faster
        if (spec.Stone) labor *= Modifier(civ, "stone_build_labor");
        if (spec.Infrastructure)
        {
            Fix64 efficiency = Modifier(civ, "infrastructure_efficiency");
            if (efficiency > Fix64.Zero) labor /= efficiency;
        }
        if (spec.Large && IronWorksCount(s, IronStructure.Crane) > 0) labor *= Fix64.Half;
        if (IndustryChain) labor *= ConcreteLabor(s, spec); // BLD-14 (docs/MVP/41 §5.1)
        if (IndustryChain && spec.Name == "factory") labor /= Fix64.Max(Fix64.One, Modifier(civ, "factory_build_speed")); // TRD-12: factories build twice as fast
        if (FiefChain && spec.Large && spec.Stone && MasterMasonHeads(s.Id) > 0) labor /= Modifier(civ, "large_stone_works_speed");
        return labor;
    }

    /// <summary>Crop output of a terraced hillside plot, in the same unit as a tile's field yield (provisional; a flat tile yields 0.6 to 3.0 by biome).</summary>
    private static readonly Fix64 TerraceYield = Fix64.FromInt(2);

    private int IronWorksCount(SettlementState s, IronStructure kind)
        => s.Metal?.IronWorks is { } w && (uint)kind < (uint)w.Length ? w[(int)kind] : 0;

    private int IronTerraceCount(SettlementState s) => s.Metal?.IronTerraces?.Count ?? 0;

    private bool IsIronTerrace(SettlementState s, int tile) => s.Metal?.IronTerraces?.Contains(tile) == true;

    /// <summary>The next hillside tile a settlement could terrace: a Mountain tile in range that is no one's field or orchard, lowest index first; -1 when none.</summary>
    private int NextTerraceTile(SettlementState s)
    {
        int best = -1;
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            if ((Biome)_world.Tile(tile).BiomeId != Biome.Mountain || ModernReservoirTile(tile) || _fieldOwner[tile] >= 0 || IsOrchardOccupied(tile) || !IsPlotTile(s, tile)) continue;
            if (best < 0 || tile < best) best = tile;
        }
        return best;
    }

    /// <summary>True when every flat tile the settlement can field is already a field, or its field allowance is used: the case for terracing a hillside.</summary>
    private bool NaturalFieldsFull(SettlementState s)
    {
        int natural = s.FieldTiles.Count - IronTerraceCount(s);
        if (natural >= FieldLimit(s) - IronTerraceCount(s)) return true;
        return !CanPlaceField(s);
    }

    /// <summary>Whether the settlement wants this Iron work now: every gate of <see cref="IronGate"/> is open, the town's own appetite included.</summary>
    private bool IronBuildWanted(SettlementState s, IronStructure kind) => IronGate(s, kind, includeAppetite: true).Open;

    /// <summary>Whether a started structure can still be finished: a transient change in why it was wanted (a town slipping a tier for a season) does not throw away labor already spent.</summary>
    private bool IronBuildFeasible(SettlementState s, IronStructure kind)
        => kind switch
        {
            // Fief windmills are the one repeatable mill structure: a second source may be built while the
            // coverage appetite remains open, and an in-progress build must remain feasible at count 1.
            IronStructure.Windmill => FiefChain && IronWorksCount(s, kind) < 2,
            IronStructure.PowerStation => ModernChain && CapitalOf(s.Civilization) == s.Id && IronWorksCount(s, kind) < MaxModernPowerStations,
            IronStructure.GridLine => ModernChain && IronWorksCount(s, kind) == 0 && s.Id != CapitalOf(s.Civilization),
            IronStructure.HydroelectricDam => ModernChain && IronWorksCount(s, kind) == 0 && CivWorksCount(s.Civilization, kind) < MaxModernHydroDams,
            IronStructure.OilWell => ModernChain && IronWorksCount(s, kind) == 0 && CivWorksCount(s.Civilization, kind) < MaxModernOilWells,
            IronStructure.Refinery => ModernChain && OilWellCount(s) > 0 && IronWorksCount(s, kind) == 0 && CivWorksCount(s.Civilization, kind) < MaxModernRefineries,
            IronStructure.ResearchLaboratory => ModernChain && IronWorksCount(s, kind) == 0,
            IronStructure.ComputingCenter => ModernChain && ModernComputingCenterSiteGate(s).Open && CivModernComputingCenterSlotsInUse(s.Civilization, s.Id) < 1,
            IronStructure.EnrichmentWorks => ModernChain && s.Civic is { Tier: >= 2 } && CivWorksCount(s.Civilization, kind) < MaxModernEnrichmentWorks && ModernGridConnected(s),
            IronStructure.LaunchSite or IronStructure.IntelligenceService => ModernChain && s.Civic is { Tier: >= 2 } && IronWorksCount(s, kind) == 0 && CivWorksCount(s.Civilization, kind) < 1,
            IronStructure.OrbitalLaunchWonder => ModernChain && IronWorksCount(s, kind) == 0 && IronWorksCount(s, IronStructure.LaunchSite) > 0 && WonderOwnerCiv(kind) < 0,
            IronStructure.RadarStation => ModernChain && IronWorksCount(s, kind) == 0,
            IronStructure.NuclearReactor => ModernChain && CapitalOf(s.Civilization) == s.Id && CivWorksCount(s.Civilization, kind) < MaxModernReactors,
            IronStructure.AquacultureFarm => ModernChain && IronWorksCount(s, kind) == 0,
            IronStructure.ElectricArcFurnace => ModernChain && IronWorksCount(s, kind) == 0,
            IronStructure.Highway or IronStructure.Airfield or IronStructure.BroadcastStudio => ModernChain && IronWorksCount(s, kind) == 0,
            IronStructure.Terrace => NextTerraceTile(s) >= 0,
            IronStructure.WindlassWell => IronWorksCount(s, kind) < 2,
            IronStructure.Gatehouse => IronWorksCount(s, kind) == 0 && HasStoneWalls(s),
            IronStructure.FrontierWall => IronWorksCount(s, kind) < 2 && NextFrontierFacing(s) >= 0,
            IronStructure.Arsenal => IronWorksCount(s, kind) == 0 && ArsenalConstructionStoneCanFinish(s),
            IronStructure.GreatLibrary or IronStructure.GreatLighthouse or IronStructure.GreatDome or IronStructure.GothicCathedral or IronStructure.RenaissancePalace or IronStructure.GreatExhibitionHall => IronWorksCount(s, kind) == 0 && WonderOwnerCiv(kind) < 0,
            _ => IronWorksCount(s, kind) == 0,
        };

    /// <summary>
    /// Chooses the Iron structure to build (first the settlement wants, in enum order) and asks the chain for the materials it lacks. Called from
    /// <c>PrimaryWants</c>, before the wants are expanded, so the stone and bloom it needs are planned like any other want.
    /// </summary>
    private void IronBuildWants(SettlementState s, MetalState m, MetalPlan plan)
    {
        if (!IronChain) return;
        int civ = s.Civilization;
        if (m.IronBuildKind >= 0 && (!Done(civ, IronSpecs[m.IronBuildKind].Unlock) || !IronBuildFeasible(s, (IronStructure)m.IronBuildKind)))
        {
            if (m.IronBuildKind == (int)IronStructure.Arsenal && m.IronBuildProgress > Fix64.Zero)
                (m.IronShelf ??= new Fix64[(int)IronStructure.Count])[m.IronBuildKind] = m.IronBuildProgress;
            m.IronBuildKind = -1; // nothing is paid before completion; Arsenal labor stays shelved if its stone network disappears.
            m.IronBuildProgress = Fix64.Zero;
        }
        // A player's build focus (docs/MVP/30): "build this next" takes the slot (the labor already put into the one it replaces is shelved and comes back when that
        // one is built again), and it is not shelved for waiting on materials, because the player chose to wait. "Skip" lets the slot go to the next wanted work.
        bool focused = false;
        if (BuildFocusPrefers(s, BuildTrack.Iron, out int focusKind) && Done(civ, IronSpecs[focusKind].Unlock) &&
            IronGate(s, (IronStructure)focusKind, includeAppetite: false).Open)
        {
            if (m.IronBuildKind != focusKind) SwitchIronBuild(s, m, focusKind);
            m.IronWait = 0;
            focused = true;
        }
        else if (m.IronBuildKind >= 0 && BuildFocusSkips(s, BuildTrack.Iron, m.IronBuildKind))
        {
            int other = NextWantedIronKind(s, m, civ, skip: m.IronBuildKind, passShelved: false);
            if (other >= 0) SwitchIronBuild(s, m, other);
            else
            {
                if (m.IronBuildProgress > Fix64.Zero) (m.IronShelf ??= new Fix64[(int)IronStructure.Count])[m.IronBuildKind] = m.IronBuildProgress;
                m.IronBuildKind = -1;
                m.IronBuildProgress = Fix64.Zero;
                m.IronWait = 0;
            }
        }
        // Reserve a fuel-capable first power station, then the first well/refinery pair. Waiting for an older
        // active build to complete made some civilizations miss the 24-season oil window.
        if (!focused && ModernChain)
        {
            int priority = -1;
            // If this civilization can fuel a coal/refined-fuel station now, establish the first source before
            // committing its only queue to the oil pair. A live grid helps the lab and electronics chain scale;
            // oil remains first when no station can pass its fuel gate.
            bool noGeneratingSource = CivWorksCount(civ, IronStructure.PowerStation) == 0 &&
                CivWorksCount(civ, IronStructure.HydroelectricDam) == 0 &&
                CivWorksCount(civ, IronStructure.NuclearReactor) == 0;
            if (noGeneratingSource && CivModernStructureSlotsInUse(civ, IronStructure.PowerStation) == 0 &&
                ModernPowerStationWanted(civ) &&
                m.IronBuildKind != (int)IronStructure.OilWell &&
                m.IronBuildKind != (int)IronStructure.Refinery)
            {
                int powerStation = (int)IronStructure.PowerStation;
                if (IronKindOpen(s, m, civ, powerStation, passShelved: false)) priority = powerStation;
            }
            if (priority < 0 && CivModernStructureSlotsInUse(civ, IronStructure.OilWell) == 0)
            {
                int oilWell = (int)IronStructure.OilWell;
                if (IronKindOpen(s, m, civ, oilWell, passShelved: false)) priority = oilWell;
            }
            else if (priority < 0 && CivModernStructureSlotsInUse(civ, IronStructure.Refinery) == 0)
            {
                int refinery = (int)IronStructure.Refinery;
                if (IronKindOpen(s, m, civ, refinery, passShelved: false)) priority = refinery;
            }
            else if (priority < 0 && CivWorksCount(civ, IronStructure.OilWell) > 0 &&
                     CivWorksCount(civ, IronStructure.Refinery) > 0 &&
                     CivWorksCount(civ, IronStructure.PowerStation) == 0 &&
                     ModernGridProjectedCapacity(civ) <= Fix64.Zero)
            {
                // A staffed, grid-usable source must exist before the electronics chain can scale. Do not let
                // unrelated late Modern projects occupy the capital's only build slot while the network is dark.
                int powerStation = (int)IronStructure.PowerStation;
                if (IronKindOpen(s, m, civ, powerStation, passShelved: false)) priority = powerStation;
            }
            else if (priority < 0 && CivModernComputingCenterSlotsInUse(civ) == 0 &&
                     (ModernTransistorNeedRemaining(civ) <= Fix64.Zero || ModernPoweredSilicaProducerAvailable(civ)) &&
                     m.IronBuildKind != (int)IronStructure.OilWell &&
                     m.IronBuildKind != (int)IronStructure.Refinery)
            {
                int computingCenter = (int)IronStructure.ComputingCenter;
                if (IronKindOpen(s, m, civ, computingCenter, passShelved: false)) priority = computingCenter;
            }
            if (priority < 0 && ModernComputingCenterLabTarget(civ) == s.Id &&
                (m.IronBuildKind < 0 ||
                 ModernBuildMaterialPriorityRank(civ, IronSpecs[m.IronBuildKind].Name) >
                 ModernBuildMaterialPriorityRank(civ, IronSpecs[(int)IronStructure.ResearchLaboratory].Name)))
            {
                int researchLab = (int)IronStructure.ResearchLaboratory;
                if (IronKindOpen(s, m, civ, researchLab, passShelved: false)) priority = researchLab;
            }
            if (priority >= 0 && priority != m.IronBuildKind)
            {
                SwitchIronBuild(s, m, priority);
                m.IronWait = 0;
            }
        }
        // A fully worked Modern project may be shelved after waiting for inputs. Once pooled materials make it payable,
        // finish it before starting another project; otherwise the civilization-wide material route can strand it forever.
        if (!focused && m.IronShelf is { } modernShelf)
        {
            int resume = FundedWorkedModernBuild(s, m, modernShelf);
            if (resume >= 0 && resume != m.IronBuildKind) SwitchIronBuild(s, m, resume);
        }
        // A structure that is fully worked but has stood unpaid for IronPatienceSeasons does not hold the queue: its progress is shelved and the town turns to something it can finish.
        if (m.IronBuildKind >= 0 && !focused)
        {
            IronSpec current = IronSpecs[m.IronBuildKind];
            bool workedOut = m.IronBuildProgress >= IronLaborOf(s, current);
            m.IronWait = workedOut && !CanPayIronBuild(s, m, current) ? m.IronWait + 1 : 0;
            int patience = ModernBuildPatience(current);
            if (m.IronWait >= patience)
            {
                int other = NextWantedIronKind(s, m, civ, skip: m.IronBuildKind, passShelved: false);
                if (other >= 0) SwitchIronBuild(s, m, other);
                m.IronWait = 0;
            }
        }
        // The same deficit windmill takes the slot from a longer build at once (the shelf keeps the other build's progress), so that its stone work, timber and wheel are planned like
        // any current build's; while it stands shelved and fully worked, the town plans only its wheel and blocks.
        int millKind = !focused ? FiefMillDeficitKind(s, civ) : -1;
        if (millKind >= 0 && m.IronBuildKind != millKind)
        {
            IronSpec millSpec = IronSpecs[millKind];
            // Taking the slot is what funds the windmill: only the current build gets its stone work, timber and wheel planned. A windmill that was fully worked and then
            // shelved for want of materials does not retake the slot until they are in store, so a town without stone cannot hold its queue hostage.
            bool shelvedWorked = m.IronShelf is { } shelf && shelf[millKind] > Fix64.Zero && shelf[millKind] >= IronLaborOf(s, millSpec);
            if (!shelvedWorked || CanPayIronBuild(s, m, millSpec, millKind)) SwitchIronBuild(s, m, millKind);
            else
            {
                if (millSpec.Block > 0)
                {
                    int slot = MetalSlot(MetalGood.Block);
                    plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(m.Goods[(int)MetalGood.Block], Fix64.FromInt(millSpec.Block)));
                }
                if (millSpec.Wheel > 0)
                {
                    int slot = MetalSlot(MetalGood.Wheel);
                    plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(m.Goods[(int)MetalGood.Wheel], Fix64.FromInt(millSpec.Wheel)));
                }
            }
        }
        if (m.IronBuildKind < 0)
        {
            int next = NextWantedIronKind(s, m, civ, skip: -1, passShelved: false);
            if (next < 0) next = NextWantedIronKind(s, m, civ, skip: -1, passShelved: true);
            if (next >= 0) SwitchIronBuild(s, m, next);
        }
        if (m.IronBuildKind < 0) return;
        IronSpec spec = IronSpecs[m.IronBuildKind];
        if (spec.Block > 0) SetMetalMaterial(MetalGood.Block, spec.Block);
        if (spec.Ashlar > 0) SetMetalMaterial(MetalGood.Ashlar, spec.Ashlar);
        if (spec.Bloom > 0) SetMetalMaterial(MetalGood.Iron, spec.Bloom);
        if (spec.Wheel > 0) SetMetalMaterial(MetalGood.Wheel, spec.Wheel);
        if (spec.Plank > 0)
        {
            int slot = IronSlot(IronGood.Plank);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(IronStock(s, IronGood.Plank), Fix64.FromInt(spec.Plank)));
        }
        if (spec.Glass > 0) SetMetalMaterial(MetalGood.Glass, spec.Glass);
        if (spec.Copper > 0) SetMetalMaterial(MetalGood.Copper, spec.Copper);
        if (spec.Steel > 0) SetIronMaterial(IronGood.Steel, Fix64.FromInt(spec.Steel));
        Fix64 cementNeed = ModernHighwayCementNeed(s, spec);
        if (cementNeed > Fix64.Zero)
        {
            int slot = IndustrySlot(IndustryGood.Cement);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(Stock(s, slot), cementNeed));
        }
        Fix64 alloyNeed = Fix64.Max(ModernReactorAlloyNeed(spec), ModernEnrichmentAlloyNeed(spec));
        if (alloyNeed > Fix64.Zero)
        {
            int slot = ModernSlot(ModernGood.Alloy);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(Stock(s, slot), alloyNeed));
        }
        Fix64 transistorNeed = ModernComputingTransistorNeed(spec);
        if (transistorNeed > Fix64.Zero)
        {
            int slot = ModernSlot(ModernGood.Transistor);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(Stock(s, ModernSlot(ModernGood.Transistor)), transistorNeed));
        }
        if (spec.Name == "grid_line")
        {
            SetMetalMaterialAmount(MetalGood.Copper, ModernGridCopperNeed(s, spec));
            SetIronMaterial(IronGood.Steel, ModernGridSteelNeed(s, spec));
        }
        // Plate glass is drawn from the whole realm's stores (see RealmPlateGlass), so it is wanted by DiscoveryInstrumentWants, where it can be made, not here.

        void SetMetalMaterial(MetalGood good, int amount) => SetMetalMaterialAmount(good, Fix64.FromInt(amount));

        void SetMetalMaterialAmount(MetalGood good, Fix64 amount)
        {
            int slot = MetalSlot(good);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(m.Goods[(int)good], amount));
        }

        void SetIronMaterial(IronGood good, Fix64 amount)
        {
            int slot = IronSlot(good);
            plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Fix64.Max(IronStock(s, good), amount));
        }
    }

    private int FundedWorkedModernBuild(SettlementState s, MetalState metal, Fix64[] shelf)
    {
        int civ = s.Civilization;
        int best = -1, bestPriority = int.MaxValue;
        int count = Math.Min(shelf.Length, IronSpecs.Length);
        for (int kind = 0; kind < count; kind++)
        {
            Fix64 progress = shelf[kind];
            if (progress <= Fix64.Zero) continue;
            IronSpec spec = IronSpecs[kind];
            IronStructure structure = (IronStructure)kind;
            if (!IsModernBuildStructure(spec.Name) || progress < IronLaborOf(s, spec) ||
                !IronBuildFeasible(s, structure) ||
                (ModernChain && structure == IronStructure.ResearchLaboratory && CivWorksCount(civ, structure) == 0 && ModernFirstLabBuildOwnedElsewhere(s)) ||
                (structure == IronStructure.ComputingCenter && !IronBuildWanted(s, structure)) ||
                BuildFocusSkips(s, BuildTrack.Iron, kind) || !CanPayIronBuild(s, metal, spec, kind)) continue;
            int priority = ModernBuildMaterialPriorityRank(civ, spec.Name);
            if (priority < bestPriority || (priority == bestPriority && (best < 0 || kind < best)))
            {
                best = kind;
                bestPriority = priority;
            }
        }
        return best;
    }

    /// <summary>
    /// Off, an Iron structure's timber is not part of the town's wood target and only turns up by chance (the pre-2026-11-13 behavior). Diagnostics and tests only.
    /// </summary>
    internal bool IronBuildWoodProcurementEnabled { get; set; } = true;

    /// <summary>
    /// The timber the Iron structure under construction needs in store, in litres (its listed wood, not the shortfall: the planner adds it to the wood target, so
    /// woodcutters work until the store holds the fuel buffer plus this). Zero outside the Iron chapter and with no structure under way. The basic list and a player's
    /// build focus already ask for their timber this way (docs/MVP/30); Iron works did not, and "lacks wood" was the commonest reason a fully worked Iron structure
    /// stood unbuilt while the world's forests were 93% intact (docs/MVP/balance/m12-wp7-build-wood.md).
    /// </summary>
    private Fix64 IronBuildWoodProcurementNeed(SettlementState s)
    {
        if (!IronChain || !IronBuildWoodProcurementEnabled || s.Metal is not { IronBuildKind: >= 0 } m) return Fix64.Zero;
        return ModernTimberCost(s, Fix64.FromInt(IronSpecs[m.IronBuildKind].Wood));
    }

    /// <summary>Seasons a fully worked structure may stand unpaid before the town shelves it and builds something else (provisional).</summary>
    private const int IronPatienceSeasons = 8;
    /// <summary>Modern structures wait longer for civilization-wide electronics, fuel, and construction inputs.</summary>
    private const int ModernBuildPatienceSeasons = 32;
    /// <summary>Core power, oil, and research infrastructure must not wait a full 32-season cycle behind stranded Modern works.</summary>
    private const int ModernCoreBuildPatienceSeasons = 12;

    private int ModernBuildPatience(IronSpec spec)
    {
        if (!ModernChain || !IsModernBuildStructure(spec.Name)) return IronPatienceSeasons;
        return spec.Name is "power_station" or "grid_line" or "hydroelectric_dam" or "oil_well" or "refinery" or
            "research_laboratory" or "computing_center" or "reactor"
            ? ModernCoreBuildPatienceSeasons
            : ModernBuildPatienceSeasons;
    }

    /// <summary>The first wanted structure kind in enum order (not <paramref name="skip"/>); kinds shelved fully worked and waiting on materials come last unless <paramref name="passShelved"/>.</summary>
    private int NextWantedIronKind(SettlementState s, MetalState m, int civ, int skip, bool passShelved)
    {
        int arsenal = (int)IronStructure.Arsenal;
        if (arsenal != skip && ArsenalConquestPriorityFor(civ) && IronKindOpen(s, m, civ, arsenal, passShelved)) return arsenal;

        CivilizationDirection direction = Guidance?.DirectionOf(civ) ?? CivilizationDirection.Balanced;
        if (direction != CivilizationDirection.Balanced)
        {
            int preferred = -1, bestPreference = 0;
            for (int k = 0; k < (int)IronStructure.Count; k++)
            {
                if (ModernChain && Array.IndexOf(ModernInfrastructureFirst, (IronStructure)k) >= 0) continue;
                if (k == skip || !IronKindOpen(s, m, civ, k, passShelved)) continue;
                int preference = CivilizationGuidance.BuildPreference(direction, IronWorkId(k));
                if (preference <= bestPreference) continue;
                preferred = k;
                bestPreference = preference;
            }
            if (preferred >= 0) return preferred;
        }
        // A Fief town whose mills cover under 60% of its grain wants its second windmill ahead of the queue (D12, F-T2).
        int deficitMill = FiefMillDeficitKind(s, civ);
        if (deficitMill >= 0 && deficitMill != skip && IronKindOpen(s, m, civ, deficitMill, passShelved)) return deficitMill;
        // Defense works are taken first (docs/MVP/28 §9): they are wanted only by a walled town (gatehouse) or a walled border town (castle, with the crane that halves
        // its labor), they are cheap or rare, and at the end of the enum order they were reached by 1 walled town in 20.
        foreach (IronStructure first in DefenseFirst)
        {
            int d = (int)first;
            if (d != skip && IronKindOpen(s, m, civ, d, passShelved)) return d;
        }
        // Reserve the first oil well/refinery before broad grid and dam work, so the M-T2 route starts early.
        // Once a powered silica producer or the full transistor order exists, let the first computing center
        // proceed in another eligible town without interrupting an active well/refinery project.
        if (ModernChain && CivWorksCount(civ, IronStructure.OilWell) == 0)
        {
            if (CivWorksCount(civ, IronStructure.PowerStation) == 0 &&
                CivWorksCount(civ, IronStructure.HydroelectricDam) == 0 &&
                CivWorksCount(civ, IronStructure.NuclearReactor) == 0 &&
                CivModernStructureSlotsInUse(civ, IronStructure.PowerStation) == 0 &&
                ModernPowerStationWanted(civ))
            {
                int firstPowerStation = (int)IronStructure.PowerStation;
                if (firstPowerStation != skip && IronKindOpen(s, m, civ, firstPowerStation, passShelved))
                    return firstPowerStation;
            }
            int firstOilWell = (int)IronStructure.OilWell;
            if (firstOilWell != skip && IronKindOpen(s, m, civ, firstOilWell, passShelved)) return firstOilWell;
        }
        if (ModernChain && CivWorksCount(civ, IronStructure.Refinery) == 0)
        {
            int firstRefinery = (int)IronStructure.Refinery;
            if (firstRefinery != skip && IronKindOpen(s, m, civ, firstRefinery, passShelved)) return firstRefinery;
        }
        if (ModernChain && CivModernComputingCenterSlotsInUse(civ) == 0 &&
            (ModernTransistorNeedRemaining(civ) <= Fix64.Zero || ModernPoweredSilicaProducerAvailable(civ)))
        {
            int firstComputingCenter = (int)IronStructure.ComputingCenter;
            if (firstComputingCenter != skip && IronKindOpen(s, m, civ, firstComputingCenter, passShelved)) return firstComputingCenter;
        }
        if (ModernChain)
            foreach (IronStructure first in ModernInfrastructureFirst)
            {
                int kind = (int)first;
                if (kind != skip && IronKindOpen(s, m, civ, kind, passShelved)) return kind;
            }
        for (int k = 0; k < (int)IronStructure.Count; k++)
            if (k != skip && IronKindOpen(s, m, civ, k, passShelved)) return k;
        return -1;
    }

    /// <summary>
    /// The windmill's kind index when this Fief town already has a mill but its modeled grain coverage is under the draft 60% screen, so a second windmill is wanted
    /// (the appetite and the two-windmill cap are in <see cref="IronGate"/>); -1 otherwise. Without this a second source waited behind whatever else the town was
    /// building and was funded in one season of twelve (F-T2 natural cohort, seeds 20700066 and 20701208).
    /// </summary>
    private int FiefMillDeficitKind(SettlementState s, int civ)
    {
        if (!FiefChain || !Done(civ, "NRG-05")) return -1;
        if (IronWorksCount(s, IronStructure.WaterMill) + IronWorksCount(s, IronStructure.Windmill) == 0) return -1;
        int kind = (int)IronStructure.Windmill;
        return IronBuildWanted(s, IronStructure.Windmill) && !BuildFocusSkips(s, BuildTrack.Iron, kind) ? kind : -1;
    }

    private static readonly IronStructure[] DefenseFirst = { IronStructure.Gatehouse, IronStructure.FrontierWall, IronStructure.Crane, IronStructure.Castle, IronStructure.ConcentricCastle, IronStructure.Arsenal };
    private static readonly IronStructure[] ModernInfrastructureFirst =
    {
        IronStructure.PowerStation, IronStructure.ResearchLaboratory,
        IronStructure.GridLine, IronStructure.HydroelectricDam,
        IronStructure.OilWell, IronStructure.ComputingCenter, IronStructure.Refinery,
    };

    private bool IronKindOpen(SettlementState s, MetalState m, int civ, int k, bool passShelved)
    {
        if (!Done(civ, IronSpecs[k].Unlock) || !IronBuildWanted(s, (IronStructure)k) || BuildFocusSkips(s, BuildTrack.Iron, k)) return false;
        if (ModernChain && k == (int)IronStructure.ResearchLaboratory &&
            CivWorksCount(civ, IronStructure.ResearchLaboratory) == 0 && ModernFirstLabBuildOwnedElsewhere(s)) return false;
        return passShelved || m.IronShelf is not { } shelf || shelf[k] <= Fix64.Zero || shelf[k] < IronLaborOf(s, IronSpecs[k]);
    }

    /// <summary>While the first Modern lab is unfinished, one current or shelved lab project owns its shared material path.</summary>
    private bool ModernFirstLabBuildOwnedElsewhere(SettlementState s)
    {
        int lab = (int)IronStructure.ResearchLaboratory;
        foreach (SettlementState other in _settlements)
        {
            if (other.Id == s.Id || other.Civilization != s.Civilization || IsFreeFolk(other) || other.Metal is not { } metal) continue;
            // A zero-progress current build still owns the first-lab slot. Positive shelved work does too,
            // so a fully worked lab that yielded its local queue cannot cause another town to start one.
            if (metal.IronBuildKind == lab || metal.IronShelf is { } shelf && shelf.Length > lab && shelf[lab] > Fix64.Zero) return true;
        }
        return false;
    }

    /// <summary>Finds a center-capable town that should receive a local lab before the one E8 center slot is used.</summary>
    private int ModernComputingCenterLabTarget(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)CivilizationCount) return -1;
        EnsureModernComputingCenterLabTargetCapacity();
        int season = checked((int)_seasonsCompleted);
        if (_modernComputingCenterLabTargetSeason[civ] == season)
            return _modernComputingCenterLabTargetSettlement[civ];
        _modernComputingCenterLabTargetSeason[civ] = season;
        _modernComputingCenterLabTargetSettlement[civ] = -1;

        if (Done(civ, "KEY-9") || !Done(civ, "LRN-12") ||
            !Done(civ, "MEC-13") || !Done(civ, "INQ-18") ||
            CivWorksCount(civ, IronStructure.ComputingCenter) > 0 ||
            CivModernComputingCenterSlotsInUse(civ) > 0) return -1;

        int best = -1;
        Fix64 bestCoverage = Fix64.FromInt(-1);
        int bestPopulation = -1;
        foreach (SettlementState candidate in _settlements)
        {
            if (candidate.Civilization != civ || IsFreeFolk(candidate) || candidate.Metal is null ||
                candidate.Civic is not { Tier: >= 1 } || Population(candidate.Id) < 80 ||
                ResearchLaboratoryCount(candidate) > 0 ||
                !IronBuildFeasible(candidate, IronStructure.ResearchLaboratory) ||
                !IronBuildWanted(candidate, IronStructure.ResearchLaboratory)) continue;

            Fix64 coverage = FactoryCount(candidate) > 0 ? FactoryCoverage(candidate) : Fix64.Zero;
            int population = Population(candidate.Id);
            if (best < 0 || coverage > bestCoverage ||
                (coverage == bestCoverage && (population > bestPopulation ||
                 (population == bestPopulation && candidate.Id < best))))
            {
                best = candidate.Id;
                bestCoverage = coverage;
                bestPopulation = population;
            }
        }
        _modernComputingCenterLabTargetSettlement[civ] = best;
        return best;
    }

    private void EnsureModernComputingCenterLabTargetCapacity()
    {
        if (_modernComputingCenterLabTargetSettlement.Length == CivilizationCount) return;
        _modernComputingCenterLabTargetSettlement = new int[CivilizationCount];
        _modernComputingCenterLabTargetSeason = new int[CivilizationCount];
        Array.Fill(_modernComputingCenterLabTargetSettlement, -1);
        Array.Fill(_modernComputingCenterLabTargetSeason, -1);
    }

    /// <summary>Makes <paramref name="kind"/> the current build, keeping the progress of the one it replaces on the shelf and bringing back any of its own.</summary>
    private void SwitchIronBuild(SettlementState s, MetalState m, int kind)
    {
        if (m.IronBuildKind >= 0 && m.IronBuildProgress > Fix64.Zero) (m.IronShelf ??= new Fix64[(int)IronStructure.Count])[m.IronBuildKind] = m.IronBuildProgress;
        m.IronBuildKind = kind;
        m.IronBuildProgress = Fix64.Zero;
        if (m.IronShelf is { } shelf) { m.IronBuildProgress = shelf[kind]; shelf[kind] = Fix64.Zero; }
        m.IronWait = 0;
    }

    /// <summary>Whether the structure's materials are all in store now (the test <see cref="TryPayIronBuild"/> applies, without paying).</summary>
    private bool CanPayIronBuild(SettlementState s, MetalState m, IronSpec spec, int kind = -1)
    {
        int buildKind = kind >= 0 ? kind : m.IronBuildKind;
        bool reserveModernMaterials = ModernChain && (uint)buildKind < (uint)IronSpecs.Length &&
            IsModernBuildStructure(IronSpecs[buildKind].Name);
        int buildPriority = reserveModernMaterials ? ModernBuildMaterialPriorityRank(s.Civilization, IronSpecs[buildKind].Name) : int.MaxValue;
        Fix64 Available(int slot, Fix64 stock)
            => reserveModernMaterials
                ? Fix64.Max(Fix64.Zero, stock - ModernBuildMaterialReserveExcluding(s, slot, buildKind, buildPriority))
                : stock;

        return Available(MetalSlot(MetalGood.Block), m.Goods[(int)MetalGood.Block]) >= Fix64.FromInt(spec.Block) &&
               Available(MetalSlot(MetalGood.Ashlar), m.Goods[(int)MetalGood.Ashlar]) >= Fix64.FromInt(spec.Ashlar) &&
               Available(MetalSlot(MetalGood.Iron), m.Goods[(int)MetalGood.Iron]) >= Fix64.FromInt(spec.Bloom) &&
               Available((int)Good.Wood, s.Stores[(int)Good.Wood]) >= ModernTimberCost(s, Fix64.FromInt(spec.Wood)) &&
               Available(MetalSlot(MetalGood.Wheel), m.Goods[(int)MetalGood.Wheel]) >= Fix64.FromInt(spec.Wheel) &&
               Available(IronSlot(IronGood.Plank), IronStock(s, IronGood.Plank)) >= Fix64.FromInt(spec.Plank) &&
               Available(MetalSlot(MetalGood.Glass), m.Goods[(int)MetalGood.Glass]) >= Fix64.FromInt(spec.Glass) &&
               Available(MetalSlot(MetalGood.Copper), m.Goods[(int)MetalGood.Copper]) >= Fix64.FromInt(spec.Copper) + ModernGridCopperNeed(s, spec) &&
               Available(IronSlot(IronGood.Steel), IronStock(s, IronGood.Steel)) >= Fix64.FromInt(spec.Steel) + ModernGridSteelNeed(s, spec) &&
               Available(IndustrySlot(IndustryGood.Cement), Stock(s, IndustrySlot(IndustryGood.Cement))) >= ModernHighwayCementNeed(s, spec) &&
               Available(ModernSlot(ModernGood.Alloy), ModernStock(s, ModernGood.Alloy)) >= ModernReactorAlloyNeed(spec) &&
               Available(ModernSlot(ModernGood.Alloy), ModernStock(s, ModernGood.Alloy)) >= ModernEnrichmentAlloyNeed(spec) &&
               Available(ModernSlot(ModernGood.Transistor), ModernStock(s, ModernGood.Transistor)) >= ModernComputingTransistorNeed(spec) &&
               Available(ModernSlot(ModernGood.Aluminium), ModernStock(s, ModernGood.Aluminium)) >= Fix64.FromInt(spec.Aluminium) &&
               (spec.PlateGlass == 0 || RealmPlateGlass(s.Civilization) >= Fix64.FromInt(spec.PlateGlass));
    }

    /// <summary>Work-seasons per litre of stone dressed from a block into ashlar (the E3 recipe: 0.5 with a T8+ kit).</summary>
    private static readonly Fix64 DressLabor = Fix64.Half;

    /// <summary>The stone work the structure under construction still needs: quarrying the blocks it lacks (MIN-03) and dressing ashlar from them (STN-11).</summary>
    private Fix64 IronStoneLabor(SettlementState s, MetalState m, IronSpec spec)
    {
        Fix64 labor = Fix64.Zero;
        if (!Done(s.Civilization, "MIN-03")) return labor;
        Fix64 ashlarShort = Done(s.Civilization, "STN-11") ? Fix64.Max(Fix64.Zero, Fix64.FromInt(spec.Ashlar) - m.Goods[(int)MetalGood.Ashlar]) : Fix64.Zero;
        Fix64 blocksShort = Fix64.Max(Fix64.Zero, Fix64.FromInt(spec.Block) + ashlarShort - m.Goods[(int)MetalGood.Block]);
        if (blocksShort > Fix64.Zero) labor += blocksShort / QuarryRate(s);
        return labor + ashlarShort * DressLabor;
    }

    /// <summary>
    /// Spends the stone share of the season's build labor: quarries the blocks the structure lacks from the stone in range, then dresses ashlar from blocks above what
    /// the structure needs as blocks. Returns the labor it used.
    /// </summary>
    private Fix64 SpendStoneLabor(SettlementState s, MetalState m, IronSpec spec, Fix64 available)
    {
        Fix64 used = Fix64.Zero;
        if (available <= Fix64.Zero || !Done(s.Civilization, "MIN-03")) return used;
        bool dress = Done(s.Civilization, "STN-11");
        Fix64 ashlarShort = dress ? Fix64.Max(Fix64.Zero, Fix64.FromInt(spec.Ashlar) - m.Goods[(int)MetalGood.Ashlar]) : Fix64.Zero;
        Fix64 blocksShort = Fix64.Max(Fix64.Zero, Fix64.FromInt(spec.Block) + ashlarShort - m.Goods[(int)MetalGood.Block]);
        if (blocksShort > Fix64.Zero)
        {
            Fix64 rate = QuarryRate(s);
            Fix64 wanted = Fix64.Min(blocksShort, available * rate);
            Fix64 got = TakeRangeStone(s, wanted);
            // The ground within three tiles is spent by the time Iron works are wanted (docs/MVP/28 §9): quarry on from the wider reach civic buildings and walls use.
            if (got < wanted) got += TakeReachStone(s, wanted - got);
            if (got < wanted && (IronStructure)m.IronBuildKind == IronStructure.Arsenal)
                got += TakeArsenalNetworkStone(s.Id, wanted - got);
            m.Goods[(int)MetalGood.Block] += got;
            used += got / rate;
        }
        if (ashlarShort > Fix64.Zero)
        {
            Fix64 spare = Fix64.Max(Fix64.Zero, m.Goods[(int)MetalGood.Block] - Fix64.FromInt(spec.Block));
            Fix64 made = Fix64.Min(Fix64.Min(ashlarShort, spare), (available - used) / DressLabor);
            if (made > Fix64.Zero)
            {
                m.Goods[(int)MetalGood.Block] -= made;
                m.Goods[(int)MetalGood.Ashlar] += made;
                used += made * DressLabor;
            }
        }
        return used;
    }

    /// <summary>The labor the Iron structure under construction can take this season: what it still needs, within its share of the settlement's work.</summary>
    private Fix64 IronBuildLabor(SettlementState s, MetalState m, Fix64 totalWork)
    {
        if (!IronChain) return Fix64.Zero;
        if (PledgedWonder(m) is { } wonder)
            return Fix64.Min(Fix64.Max(Fix64.Zero, IronLaborOf(wonder, IronSpecs[wonder.Metal!.IronBuildKind]) - wonder.Metal.IronBuildProgress), totalWork * _civic.IronBuildShare);
        if (m.IronBuildKind < 0) return Fix64.Zero;
        Fix64 remaining = Fix64.Max(Fix64.Zero, IronLaborOf(s, IronSpecs[m.IronBuildKind]) - m.IronBuildProgress);
        // Quarrying and dressing the stone the structure still lacks are part of the same share of work: without a claim of their own they got whatever craft labor was
        // left over, which in a busy town is none, and every stone building stood finished and unpaid (seen in the first whole Iron matches).
        return Fix64.Min(remaining + IronStoneLabor(s, m, IronSpecs[m.IronBuildKind]), totalWork * _civic.IronBuildShare);
    }

    /// <summary>
    /// Adds the season's assigned labor to the Iron structure under construction and completes it once its labor is in and its materials are in
    /// store. Returns labor beyond what the structure needed, which goes back to the metal pool.
    /// </summary>
    private Fix64 RunIronBuild(SettlementState s, MetalState m, MetalPlan plan)
    {
        if (!IronChain) return Fix64.Zero;
        if (PledgedWonder(m) is { } pledgedTo)
        {
            // A league member's labor goes into the builder's Wonder instead of its own works: delivered work, never multiplied (DIP-07).
            Fix64 wonderLabor = IronLaborOf(pledgedTo, IronSpecs[pledgedTo.Metal!.IronBuildKind]);
            Fix64 room = Fix64.Max(Fix64.Zero, wonderLabor - pledgedTo.Metal.IronBuildProgress);
            Fix64 given = Fix64.Min(room, plan.IronBuildAssigned);
            pledgedTo.Metal.IronBuildProgress += given;
            return plan.IronBuildAssigned - given;
        }
        if (m.IronBuildKind < 0) return Fix64.Zero;
        IronSpec spec = IronSpecs[m.IronBuildKind];
        Fix64 labor = IronLaborOf(s, spec), over = Fix64.Zero;
        Fix64 stoneUsed = SpendStoneLabor(s, m, spec, plan.IronBuildAssigned);
        m.IronBuildProgress += plan.IronBuildAssigned - stoneUsed;
        if (m.IronBuildProgress > labor) { over = m.IronBuildProgress - labor; m.IronBuildProgress = labor; }
        if (m.IronBuildProgress < labor || !TryPayIronBuild(s, m, spec)) return over;
        CompleteIronBuild(s, m, (IronStructure)m.IronBuildKind);
        m.IronBuildKind = -1;
        m.IronBuildProgress = Fix64.Zero;
        return over;
    }

    /// <summary>The bloom the Iron structure under construction needs at payment, held back from recipes (zero when nothing is being built).</summary>
    private Fix64 IronBloomReserve(SettlementState s)
        => s.Metal is { IronBuildKind: >= 0 } m ? Fix64.FromInt(IronSpecs[m.IronBuildKind].Bloom) : Fix64.Zero;

    private bool TryPayIronBuild(SettlementState s, MetalState m, IronSpec spec)
    {
        if (!CanPayIronBuild(s, m, spec, m.IronBuildKind)) return false;
        if (m.IronBuildKind == (int)IronStructure.Terrace && NextTerraceTile(s) < 0) return false;
        if (m.IronBuildKind == (int)IronStructure.FrontierWall && NextFrontierFacing(s) < 0) return false;
        if (IsWonder((IronStructure)m.IronBuildKind) && WonderOwnerCiv((IronStructure)m.IronBuildKind) >= 0) return false; // someone else finished it first: there is one of each
        AddStock(s, MetalSlot(MetalGood.Block), -Fix64.FromInt(spec.Block));
        AddStock(s, MetalSlot(MetalGood.Ashlar), -Fix64.FromInt(spec.Ashlar));
        AddStock(s, MetalSlot(MetalGood.Iron), -Fix64.FromInt(spec.Bloom));
        AddStock(s, MetalSlot(MetalGood.Wheel), -Fix64.FromInt(spec.Wheel));
        AddStock(s, (int)Good.Wood, -ModernTimberCost(s, Fix64.FromInt(spec.Wood)));
        AddStock(s, IronSlot(IronGood.Plank), -Fix64.FromInt(spec.Plank));
        AddStock(s, MetalSlot(MetalGood.Glass), -Fix64.FromInt(spec.Glass));
        AddStock(s, MetalSlot(MetalGood.Copper), -(Fix64.FromInt(spec.Copper) + ModernGridCopperNeed(s, spec)));
        AddStock(s, IronSlot(IronGood.Steel), -(Fix64.FromInt(spec.Steel) + ModernGridSteelNeed(s, spec)));
        AddStock(s, IndustrySlot(IndustryGood.Cement), -ModernHighwayCementNeed(s, spec));
        AddStock(s, ModernSlot(ModernGood.Alloy), -ModernReactorAlloyNeed(spec));
        AddStock(s, ModernSlot(ModernGood.Alloy), -ModernEnrichmentAlloyNeed(spec));
        AddStock(s, ModernSlot(ModernGood.Transistor), -ModernComputingTransistorNeed(spec));
        AddStock(s, ModernSlot(ModernGood.Aluminium), -Fix64.FromInt(spec.Aluminium));
        if (spec.PlateGlass > 0) PayRealmPlateGlass(s, spec.PlateGlass);
        return true;
    }

    private void CompleteIronBuild(SettlementState s, MetalState m, IronStructure kind)
    {
        if (kind == IronStructure.HydroelectricDam) _modernDamRiverComponents = null;
        if (kind == IronStructure.FrontierWall) (m.IronFacing ??= new List<int>()).Add(NextFrontierFacing(s)); // before the count rises: the facing is the civ this segment answers
        if (m.IronWorks is not { } works || works.Length < (int)IronStructure.Count)
        {
            Array.Resize(ref m.IronWorks, (int)IronStructure.Count);
            works = m.IronWorks!;
        }
        works[(int)kind]++;
        PayConcrete(s, kind);
        PayRails(s, kind);
        PayCable(s, kind);
        PayIroncladSteel(s, kind);
        if (IsWonder(kind)) { _wondersBuilt.Add((s.Civilization, WonderProject(kind))); NoteWonderBuilder(s); } // the Wonder's Legacy (docs/MVP/22 §3.3) and its builder's deed (docs/MVP/40)
        if (kind == IronStructure.Terrace)
        {
            int tile = NextTerraceTile(s);
            _fieldOwner[tile] = s.Id;
            s.FieldTiles.Add(tile);
            (m.IronTerraces ??= new List<int>()).Add(tile);
        }
    }
}
