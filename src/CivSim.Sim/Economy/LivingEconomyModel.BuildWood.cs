using System;
using System.Collections.Generic;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>Timber for Iron construction (docs/MVP/balance/m12-wp7-build-wood.md): the wider-reach felling that lets a town whose own range is cut out still get wood, and read-only diagnostics.</summary>
public sealed partial class LivingEconomyModel
{
    private int[] _modernGlassBuildTargetSettlement = Array.Empty<int>();
    private int[] _modernGlassBuildProducerSettlement = Array.Empty<int>();
    private Fix64[] _modernGlassBuildTargetNeed = Array.Empty<Fix64>();

    /// <summary>Off, a town fells wood only within its own range (radius 3). Diagnostics and tests only; on by default in the Iron chapter.</summary>
    internal bool IronChopReachEnabled { get; set; } = true;

    /// <summary>The wider felling reach, in tiles: the same 8 a town already quarries stone over (docs/MVP/28 §9, <c>TakeReachStone</c>).</summary>
    private const int WoodReachTiles = 8;

    /// <summary>
    /// Fells up to <paramref name="amount"/> litres from the forest tiles beyond a town's own range and within <see cref="WoodReachTiles"/>, in proportion to each
    /// stand's standing stock (so no stand is stripped before its neighbours), never from a rival civilization's tile and never below the 5 L a tile keeps to stay
    /// forest (<see cref="StandingWoodAvailableToIron"/>). The wood moves from the forest ledger to the town's store at the full amount, so the forest and local-stock
    /// ledgers still close exactly; what a longer carry would cost is not modeled (the labor spent chopping is the same). Returns the litres felled.
    /// </summary>
    private Fix64 HarvestReachWood(SettlementState s, Fix64 amount)
    {
        if (amount <= Fix64.Zero) return Fix64.Zero;
        ReadOnlySpan<int> ring = ReachTiles(s.SiteTile, WoodReachTiles);
        Fix64 standing = Fix64.Zero;
        foreach (int tile in ring)
        {
            if (HexGrid.Distance(s.SiteTile, tile, _world.Width) <= Radius || !IsForestTile(tile) || IsRivalTile(s.Civilization, tile)) continue;
            standing += StandingWoodAvailableToIron(tile);
        }
        if (standing <= Fix64.Zero) return Fix64.Zero;
        Fix64 share = Fix64.Min(amount, standing) / standing, taken = Fix64.Zero;
        foreach (int tile in ring)
        {
            if (HexGrid.Distance(s.SiteTile, tile, _world.Width) <= Radius || !IsForestTile(tile) || IsRivalTile(s.Civilization, tile)) continue;
            Fix64 available = StandingWoodAvailableToIron(tile);
            Fix64 take = Fix64.Min(available, available * share);
            RecordB13StandingWoodRemoval(tile, take, "chop", _woodStock[tile]);
            _woodStock[tile] -= take;
            taken += take;
        }
        return taken;
    }

    /// <summary>
    /// Where a town's timber stands: its own wood store, the standing wood within its own range (radius 3), the standing wood within its Iron reach, and the wood
    /// held in sister towns' stores within sharing reach. Used by the harness to tell a town with no forest from a town the forest cannot reach.
    /// </summary>
    internal (Fix64 Store, Fix64 InRange, Fix64 InReach, Fix64 SisterStores) IronWoodContext(int settlementIndex)
    {
        SettlementState s = _settlements[settlementIndex];
        Fix64 sister = Fix64.Zero;
        int reach = Math.Max(0, ShareReach(s.Civilization));
        for (int d = 0; d < _settlements.Count; d++)
        {
            SettlementState other = _settlements[d];
            if (d == settlementIndex || other.Civilization != s.Civilization || IsFreeFolk(other)) continue;
            if (HexGrid.Distance(other.SiteTile, s.SiteTile, _world.Width) <= reach) sister += other.Stores[(int)Good.Wood];
        }
        return (s.Stores[(int)Good.Wood], StandingWoodInRange(s.SiteTile), IronForestWoodInReach(s), sister);
    }

    /// <summary>
    /// Where a town's stone stands: the quarry stone within its own range (radius 3) and within the wider quarry reach (8), and the blocks and ashlar held in sister
    /// towns' stores within sharing reach. Read-only, for the harness.
    /// </summary>
    internal (Fix64 InRange, Fix64 InReach, Fix64 SisterBlocks, Fix64 SisterAshlar) IronStoneContext(int settlementIndex)
    {
        SettlementState s = _settlements[settlementIndex];
        Fix64 inRange = Fix64.Zero, inReach = Fix64.Zero;
        foreach (int tile in RangeTiles(s.SiteTile)) inRange += _stoneStock[tile];
        foreach (int tile in ReachTiles(s.SiteTile, 8)) if (!IsRivalTile(s.Civilization, tile)) inReach += _stoneStock[tile];
        Fix64 blocks = Fix64.Zero, ashlar = Fix64.Zero;
        int reach = Math.Max(0, ShareReach(s.Civilization));
        for (int d = 0; d < _settlements.Count; d++)
        {
            SettlementState other = _settlements[d];
            if (d == settlementIndex || other.Civilization != s.Civilization || IsFreeFolk(other) || other.Metal is null) continue;
            if (HexGrid.Distance(other.SiteTile, s.SiteTile, _world.Width) > reach) continue;
            blocks += other.Metal.Goods[(int)MetalGood.Block];
            ashlar += other.Metal.Goods[(int)MetalGood.Ashlar];
        }
        return (inRange, inReach, blocks, ashlar);
    }

    /// <summary>Off, a town builds only from the blocks and ashlar it holds itself. Diagnostics and tests only; on by default in the Iron chapter.</summary>
    internal bool IronBuildStoneSharingEnabled { get; set; } = true;

    /// <summary>
    /// Sister towns lend the stone an Iron structure under construction lacks (docs/MVP/balance/m12-wp7-build-wood.md). In long Iron matches the towns stuck
    /// on "block" had no quarry stone left within 8 tiles while sister towns held 40 to 130 litres of dressed ashlar they were not using. A donor gives only what its own
    /// structure under construction does not need: first ashlar for ashlar, then blocks for blocks, then spare ashlar for any block still short (dressed stone is
    /// as good as a block, only dearer). Physical stone moves from one store to another, so none is created or lost; it is the same kind of transfer as public grain
    /// and Iron kits, within the same sharing reach (SOC-07 / GOV-04), and it runs only in the Iron chapter. Returns the litres moved.
    /// </summary>
    private Fix64 ShareBuildStone(int civ, int reach)
    {
        if (!IronChain || !IronBuildStoneSharingEnabled) return Fix64.Zero;
        Fix64 moved = Fix64.Zero;
        for (int r = 0; r < _settlements.Count; r++)
        {
            SettlementState receiver = _settlements[r];
            if (receiver.Civilization != civ || IsFreeFolk(receiver) || Population(receiver.Id) == 0 || receiver.Metal is not { IronBuildKind: >= 0 } rm) continue;
            IronSpec spec = IronSpecs[rm.IronBuildKind];
            Fix64 needAshlar = Fix64.Max(Fix64.Zero, Fix64.FromInt(spec.Ashlar) - rm.Goods[(int)MetalGood.Ashlar]);
            Fix64 needBlock = Fix64.Max(Fix64.Zero, Fix64.FromInt(spec.Block) - rm.Goods[(int)MetalGood.Block]);
            if (needAshlar <= Epsilon && needBlock <= Epsilon) continue;
            for (int pass = 0; pass < 3; pass++)
            {
                if ((pass == 0 && needAshlar <= Epsilon) || (pass >= 1 && needBlock <= Epsilon)) continue;
                MetalGood donated = pass == 1 ? MetalGood.Block : MetalGood.Ashlar; // passes 0 and 2 draw on ashlar, pass 1 on blocks
                for (int d = 0; d < _settlements.Count; d++)
                {
                    if ((pass == 0 ? needAshlar : needBlock) <= Epsilon) break;
                    SettlementState donor = _settlements[d];
                    if (d == r || donor.Civilization != civ || IsFreeFolk(donor) || donor.Metal is not { } dm ||
                        HexGrid.Distance(donor.SiteTile, receiver.SiteTile, _world.Width) > reach) continue;
                    Fix64 own = Fix64.Zero;
                    if (dm.IronBuildKind >= 0)
                    {
                        IronSpec ds = IronSpecs[dm.IronBuildKind];
                        own = donated == MetalGood.Ashlar ? Fix64.FromInt(ds.Ashlar) : Fix64.FromInt(ds.Block);
                    }
                    Fix64 surplus = dm.Goods[(int)donated] - own;
                    if (surplus <= Epsilon) continue;
                    Fix64 take = Fix64.Min(pass == 0 ? needAshlar : needBlock, surplus);
                    dm.Goods[(int)donated] -= take;
                    rm.Goods[(int)(pass == 0 ? MetalGood.Ashlar : MetalGood.Block)] += take;
                    RecordSupplyTransfer(donor.Id, receiver.Id, MetalGoodId(donated), take);
                    if (pass == 0) needAshlar -= take; else needBlock -= take;
                    moved += take;
                }
            }
        }
        return moved;
    }

    /// <summary>
    /// Modern towns pool advanced materials toward the closest-to-funded active E8 build that needs each good across the civilization. A town keeps the largest
    /// per-good reserve required by its active or worked, shelved Modern projects; any surplus can be reassigned within the civilization.
    /// </summary>
    private Fix64 ShareModernBuildMaterials(int civ)
    {
        if (!ModernChain) return Fix64.Zero;
        RefreshModernTransistorTarget(civ);
        RefreshModernAluminiumTarget(civ);
        if (!IronSharingEnabled) return Fix64.Zero;
        EnsureModernGlassBuildTargetCapacity();
        _modernGlassBuildTargetSettlement[civ] = -1;
        _modernGlassBuildProducerSettlement[civ] = -1;
        _modernGlassBuildTargetNeed[civ] = Fix64.Zero;
        Fix64 moved = Fix64.Zero;

        Fix64 Transfer(int slot, string goodId)
        {
            var target = ModernBuildMaterialPriority(civ, slot);
            if (target is not { } selected) return Fix64.Zero;
            SettlementState receiver = selected.Settlement;
            Fix64 required = ModernBuildMaterialNeed(receiver, selected.Spec, slot);
            Fix64 need = Fix64.Max(Fix64.Zero, required - Stock(receiver, slot));
            if (need <= Fix64.Zero) return Fix64.Zero;
            int targetPriority = ModernBuildMaterialPriorityRank(civ, selected.Spec.Name);
            Fix64 given = Fix64.Zero;
            for (int d = 0; d < _settlements.Count && need > Fix64.Zero; d++)
            {
                SettlementState donor = _settlements[d];
                if (donor.Id == receiver.Id || donor.Civilization != civ || IsFreeFolk(donor)) continue;
                Fix64 surplus = Stock(donor, slot);
                // A higher-priority civilization build may draw from stock held for lower-priority local projects;
                // those projects can gather their inputs again after the first oil, power, and computing chain is built.
                surplus = Fix64.Max(Fix64.Zero, surplus - ModernBuildMaterialReserve(
                    donor, slot, targetPriority, includeTargetedCenterBlocks: false));
                if (surplus <= Fix64.Zero) continue;
                Fix64 take = Fix64.Min(need, surplus);
                AddStock(donor, slot, -take);
                AddStock(receiver, slot, take);
                RecordSupplyTransfer(donor.Id, receiver.Id, goodId, take);
                need -= take;
                given += take;
            }
            return given;
        }

        moved += Transfer(MetalSlot(MetalGood.Block), MetalGoodId(MetalGood.Block));
        moved += Transfer(MetalSlot(MetalGood.Ashlar), MetalGoodId(MetalGood.Ashlar));
        moved += Transfer(MetalSlot(MetalGood.Glass), MetalGoodId(MetalGood.Glass));
        moved += Transfer(MetalSlot(MetalGood.Copper), MetalGoodId(MetalGood.Copper));
        moved += Transfer(IronSlot(IronGood.Steel), IronGoodId(IronGood.Steel));
        moved += Transfer(IndustrySlot(IndustryGood.Cement), IndustryGoodId(IndustryGood.Cement));
        moved += Transfer(ModernSlot(ModernGood.Alloy), ModernGoodId(ModernGood.Alloy));
        moved += Transfer(ModernSlot(ModernGood.Transistor), ModernGoodId(ModernGood.Transistor));
        moved += ShareModernTransistorInputs(civ);
        moved += ShareModernComputingCenterMaterials(civ);
        moved += ShareModernAluminiumTarget(civ);

        var glassTarget = ModernBuildMaterialPriority(civ, MetalSlot(MetalGood.Glass));
        if (glassTarget is { } selectedGlass)
        {
            SettlementState glassReceiver = selectedGlass.Settlement;
            int glassSlot = MetalSlot(MetalGood.Glass);
            Fix64 glassNeed = Fix64.Max(Fix64.Zero, ModernBuildMaterialNeed(glassReceiver, selectedGlass.Spec, glassSlot) - Stock(glassReceiver, glassSlot));
            if (glassNeed > Fix64.Zero)
            {
                _modernGlassBuildTargetSettlement[civ] = glassReceiver.Id;
                _modernGlassBuildProducerSettlement[civ] = ModernBuildGlassProducer(civ, glassReceiver, glassNeed);
                _modernGlassBuildTargetNeed[civ] = glassNeed;
            }
        }
        return moved;
    }

    /// <summary>Shares the first center's remaining inputs after its local lab and transistor order are ready.</summary>
    private Fix64 ShareModernComputingCenterMaterials(int civ)
    {
        if (!ModernChain || !IronSharingEnabled || (uint)civ >= (uint)CivilizationCount || !Done(civ, "KEY-8"))
            return Fix64.Zero;
        int receiverId = ModernComputingCenterMaterialTarget(civ);
        if (receiverId < 0) return Fix64.Zero;

        SettlementState receiver = _settlements[receiverId];
        IronSpec spec = IronSpecs[(int)IronStructure.ComputingCenter];
        int priority = ModernBuildMaterialPriorityRank(civ, spec.Name);
        Fix64 moved = Fix64.Zero;

        Fix64 Transfer(int slot, string goodId)
        {
            Fix64 need = Fix64.Max(Fix64.Zero, ModernBuildMaterialNeed(receiver, spec, slot) - Stock(receiver, slot));
            Fix64 given = Fix64.Zero;
            for (int d = 0; d < _settlements.Count && need > Fix64.Zero; d++)
            {
                SettlementState donor = _settlements[d];
                if (donor.Id == receiverId || donor.Civilization != civ || IsFreeFolk(donor)) continue;
                Fix64 reserve = ModernBuildMaterialReserve(donor, slot, priority, includeTargetedCenterBlocks: false);
                reserve = Fix64.Max(reserve, ModernOilExpansionMaterialReserve(donor, slot));
                Fix64 surplus = Stock(donor, slot) - reserve;
                if (surplus <= Fix64.Zero) continue;
                Fix64 take = Fix64.Min(need, surplus);
                AddStock(donor, slot, -take);
                AddStock(receiver, slot, take);
                RecordSupplyTransfer(donor.Id, receiverId, goodId, take);
                need -= take;
                given += take;
            }
            return given;
        }

        moved += Transfer(MetalSlot(MetalGood.Block), MetalGoodId(MetalGood.Block));
        moved += Transfer(MetalSlot(MetalGood.Glass), MetalGoodId(MetalGood.Glass));
        moved += Transfer(MetalSlot(MetalGood.Copper), MetalGoodId(MetalGood.Copper));
        moved += Transfer(IronSlot(IronGood.Steel), IronGoodId(IronGood.Steel));
        moved += Transfer(ModernSlot(ModernGood.Transistor), ModernGoodId(ModernGood.Transistor));
        return moved;
    }

    /// <summary>Keep inputs already committed to additional wells/refineries out of lower-priority center transfers.</summary>
    private Fix64 ModernOilExpansionMaterialReserve(SettlementState settlement, int slot)
    {
        if (!ModernChain || settlement.Metal is not { } metal) return Fix64.Zero;
        Fix64 reserve = Fix64.Zero;
        void Include(int kind)
        {
            if (kind < 0 || kind >= IronSpecs.Length) return;
            IronSpec spec = IronSpecs[kind];
            if (spec.Name is not ("oil_well" or "refinery")) return;
            reserve += ModernBuildMaterialNeed(settlement, spec, slot);
        }

        Include(metal.IronBuildKind);
        if (metal.IronShelf is { } shelf)
            for (int kind = 0; kind < Math.Min(shelf.Length, IronSpecs.Length); kind++)
                if (shelf[kind] > Fix64.Zero) Include(kind);
        return reserve;
    }

    private int ModernComputingCenterMaterialTarget(int civ)
    {
        const IronStructure structure = IronStructure.ComputingCenter;
        int kind = (int)structure;
        if (CivWorksCount(civ, structure) > 0 ||
            ModernCivilizationTransistorStock(civ) < ModernComputingTransistorNeed(IronSpecs[kind])) return -1;

        bool HasHigherPriorityBuild(MetalState metal)
        {
            bool HigherPriority(int activeKind)
                => activeKind >= 0 && activeKind < IronSpecs.Length && activeKind != kind &&
                   ModernBuildMaterialPriorityRank(civ, IronSpecs[activeKind].Name) <
                   ModernBuildMaterialPriorityRank(civ, IronSpecs[kind].Name);

            if (HigherPriority(metal.IronBuildKind)) return true;
            if (metal.IronShelf is not { } shelf) return false;
            int count = Math.Min(shelf.Length, IronSpecs.Length);
            for (int candidate = 0; candidate < count; candidate++)
                if (shelf[candidate] > Fix64.Zero && HigherPriority(candidate)) return true;
            return false;
        }

        // Continue funding a center already in progress or shelved before choosing a fresh eligible lab town.
        foreach (SettlementState candidate in _settlements)
            if (candidate.Civilization == civ && !IsFreeFolk(candidate) && candidate.Metal is { } metal &&
                (metal.IronBuildKind == kind || metal.IronShelf is { } shelf && kind < shelf.Length && shelf[kind] > Fix64.Zero) &&
                ModernComputingCenterSiteGate(candidate).Open && !HasHigherPriorityBuild(metal) &&
                !BuildFocusSkips(candidate, BuildTrack.Iron, kind))
                return candidate.Id;

        foreach (SettlementState candidate in _settlements)
        {
            if (candidate.Civilization != civ || IsFreeFolk(candidate) || candidate.Metal is not { } metal ||
                !ModernComputingCenterSiteGate(candidate).Open || HasHigherPriorityBuild(metal) ||
                BuildFocusSkips(candidate, BuildTrack.Iron, kind) || !IronBuildWanted(candidate, structure)) continue;
            return candidate.Id;
        }
        return -1;
    }

    private Fix64 ShareModernTransistorInputs(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)_modernTransistorProducerSettlement.Length) return Fix64.Zero;
        int receiverId = _modernTransistorReceiverSettlement[civ];
        int producerId = _modernTransistorProducerSettlement[civ];
        if (receiverId < 0 || producerId < 0) return Fix64.Zero;
        SettlementState producer = _settlements[producerId];
        Fix64 need = ModernTransistorNeedRemaining(civ);
        if (need <= Fix64.Zero) return Fix64.Zero;

        Fix64 moved = Fix64.Zero;
        void TransferInput(int slot, Fix64 perTransistor, string goodId)
        {
            Fix64 deficit = Fix64.Max(Fix64.Zero, need * perTransistor - Stock(producer, slot));
            for (int d = 0; d < _settlements.Count && deficit > Fix64.Zero; d++)
            {
                SettlementState donor = _settlements[d];
                if (donor.Id == producerId || donor.Civilization != civ || IsFreeFolk(donor)) continue;
                Fix64 surplus = Stock(donor, slot);
                if (slot == MetalSlot(MetalGood.Copper))
                    surplus = Fix64.Max(Fix64.Zero, surplus - ModernBuildMaterialReserve(donor, slot));
                Fix64 take = Fix64.Min(deficit, surplus);
                if (take <= Fix64.Zero) continue;
                AddStock(donor, slot, -take);
                AddStock(producer, slot, take);
                RecordSupplyTransfer(donor.Id, producer.Id, goodId, take);
                deficit -= take;
                moved += take;
            }
        }

        // At 0.025 silicon per transistor, two stone per sand and 0.5 silicon per sand require 0.1 stone per transistor.
        // Share stored inputs here; the silica recipe draws directly from any own, non-rival eight-tile quarry so
        // construction at the powered factory cannot consume the electronics feedstock first.
        TransferInput((int)Good.Stone, Fix64.Parse("0.1"), StoreSlotId((int)Good.Stone));
        TransferInput(ModernSlot(ModernGood.Silicon), Fix64.Parse("0.025"), ModernGoodId(ModernGood.Silicon));
        TransferInput(MetalSlot(MetalGood.Copper), Fix64.Parse("0.05"), MetalGoodId(MetalGood.Copper));
        return moved;
    }

    private Fix64 ShareModernAluminiumTarget(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)_modernAluminiumReceiverSettlement.Length) return Fix64.Zero;
        int receiverId = _modernAluminiumTargetIsAlloy[civ]
            ? _modernAluminiumProducerSettlement[civ]
            : _modernAluminiumReceiverSettlement[civ];
        if (receiverId < 0) return Fix64.Zero;
        SettlementState receiver = _settlements[receiverId];
        int slot = ModernSlot(ModernGood.Aluminium);
        Fix64 need = Fix64.Max(Fix64.Zero, ModernAluminiumTargetDemand(civ) - ModernStock(receiver, ModernGood.Aluminium));
        Fix64 moved = Fix64.Zero;
        for (int d = 0; d < _settlements.Count && need > Fix64.Zero; d++)
        {
            SettlementState donor = _settlements[d];
            if (donor.Id == receiverId || donor.Civilization != civ || IsFreeFolk(donor)) continue;
            Fix64 take = Fix64.Min(need, ModernStock(donor, ModernGood.Aluminium));
            if (take <= Fix64.Zero) continue;
            AddStock(donor, slot, -take);
            AddStock(receiver, slot, take);
            RecordSupplyTransfer(donor.Id, receiverId, ModernGoodId(ModernGood.Aluminium), take);
            need -= take;
            moved += take;
        }
        return moved;
    }

    private void EnsureModernGlassBuildTargetCapacity()
    {
        if (_modernGlassBuildTargetSettlement.Length == _completedProjects.Length) return;
        _modernGlassBuildTargetSettlement = new int[_completedProjects.Length];
        Array.Fill(_modernGlassBuildTargetSettlement, -1);
        _modernGlassBuildProducerSettlement = new int[_completedProjects.Length];
        Array.Fill(_modernGlassBuildProducerSettlement, -1);
        _modernGlassBuildTargetNeed = new Fix64[_completedProjects.Length];
    }

    private int ModernBuildGlassProducer(int civ, SettlementState receiver, Fix64 glassNeed)
    {
        bool HasGlassFeed(SettlementState candidate)
        {
            Fix64 stoneNeed = glassNeed / 2;
            Fix64 limeNeed = glassNeed / 5;
            bool stoneAvailable = Stock(candidate, (int)Good.Stone) >= stoneNeed || ModernGlassStoneInReach(candidate);
            bool limeAvailable = Stock(candidate, MetalSlot(MetalGood.Lime)) >= limeNeed ||
                (stoneAvailable && Done(civ, "CHM-03") && candidate.Structures[(int)Structure.Kiln] > 0);
            return stoneAvailable && limeAvailable;
        }

        if (receiver.Metal is { Smelters: > 0 } && HasGlassFeed(receiver)) return receiver.Id;
        int best = -1, bestSmelters = 0, bestPopulation = 0;
        int fallback = -1, fallbackSmelters = 0, fallbackPopulation = 0;
        foreach (SettlementState candidate in _settlements)
        {
            if (candidate.Id == receiver.Id || candidate.Civilization != civ || IsFreeFolk(candidate) ||
                Population(candidate.Id) == 0 || candidate.Metal is not { Smelters: > 0 } metal) continue;
            int population = Population(candidate.Id);
            bool better(int current, int currentSmelters, int currentPopulation)
                => metal.Smelters > currentSmelters ||
                   (metal.Smelters == currentSmelters && (population > currentPopulation ||
                    (population == currentPopulation && (current < 0 || candidate.Id < current))));
            if (better(fallback, fallbackSmelters, fallbackPopulation))
            {
                fallback = candidate.Id;
                fallbackSmelters = metal.Smelters;
                fallbackPopulation = population;
            }
            if (!HasGlassFeed(candidate)) continue;
            if (better(best, bestSmelters, bestPopulation))
            {
                best = candidate.Id;
                bestSmelters = metal.Smelters;
                bestPopulation = population;
            }
        }
        return best >= 0 ? best : receiver.Metal is { Smelters: > 0 } ? receiver.Id : fallback;
    }

    private (SettlementState Settlement, IronSpec Spec)? ModernBuildMaterialPriority(int civ, int slot)
    {
        (SettlementState Settlement, IronSpec Spec)? best = null;
        int bestPriority = int.MaxValue;
        Fix64 bestCompleteness = Fix64.FromInt(-1), bestProgress = Fix64.FromInt(-1);
        bool bestIsActive = false;

        void Consider(SettlementState candidate, MetalState metal, int kind, Fix64 progress, bool isActive)
        {
            IronSpec spec = IronSpecs[kind];
            if (!IsModernBuildStructure(spec.Name)) return;
            if (!isActive && !IronBuildFeasible(candidate, (IronStructure)kind)) return;
            if (!isActive && kind == (int)IronStructure.ComputingCenter && !IronBuildWanted(candidate, IronStructure.ComputingCenter)) return;
            if (isActive && CanPayIronBuild(candidate, metal, spec, kind)) return;
            if (!isActive && progress < IronLaborOf(candidate, spec)) return;

            Fix64 requiredForSlot = ModernBuildMaterialNeed(candidate, spec, slot);
            if (requiredForSlot <= Fix64.Zero || Stock(candidate, slot) >= requiredForSlot) return;
            Fix64 required = Fix64.Zero, held = Fix64.Zero;
            void Include(Fix64 amount, Fix64 stock)
            {
                if (amount <= Fix64.Zero) return;
                required += amount;
                held += Fix64.Min(amount, Fix64.Max(Fix64.Zero, stock));
            }

            Include(Fix64.FromInt(spec.Block), Stock(candidate, MetalSlot(MetalGood.Block)));
            Include(Fix64.FromInt(spec.Ashlar), Stock(candidate, MetalSlot(MetalGood.Ashlar)));
            Include(Fix64.FromInt(spec.Bloom), Stock(candidate, MetalSlot(MetalGood.Iron)));
            Include(ModernTimberCost(candidate, Fix64.FromInt(spec.Wood)), Stock(candidate, (int)Good.Wood));
            Include(Fix64.FromInt(spec.Wheel), Stock(candidate, MetalSlot(MetalGood.Wheel)));
            Include(Fix64.FromInt(spec.Plank), Stock(candidate, IronSlot(IronGood.Plank)));
            Include(Fix64.FromInt(spec.Glass), Stock(candidate, MetalSlot(MetalGood.Glass)));
            Include(Fix64.FromInt(spec.Copper) + ModernGridCopperNeed(candidate, spec), Stock(candidate, MetalSlot(MetalGood.Copper)));
            Include(Fix64.FromInt(spec.Steel) + ModernGridSteelNeed(candidate, spec), Stock(candidate, IronSlot(IronGood.Steel)));
            Include(Fix64.FromInt(spec.Aluminium), Stock(candidate, ModernSlot(ModernGood.Aluminium)));
            Include(ModernHighwayCementNeed(candidate, spec), Stock(candidate, IndustrySlot(IndustryGood.Cement)));
            Include(ModernReactorAlloyNeed(spec) + ModernEnrichmentAlloyNeed(spec), Stock(candidate, ModernSlot(ModernGood.Alloy)));
            Include(ModernComputingTransistorNeed(spec), Stock(candidate, ModernSlot(ModernGood.Transistor)));
            Include(Fix64.FromInt(spec.PlateGlass), RealmPlateGlass(civ));
            Fix64 completeness = required > Fix64.Zero ? held / required : Fix64.Zero;
            Fix64 progressFraction = IronLaborOf(candidate, spec) > Fix64.Zero
                ? progress / IronLaborOf(candidate, spec)
                : Fix64.Zero;
            int priority = ModernBuildMaterialPriorityRank(civ, spec.Name);
            if (best is null || priority < bestPriority ||
                (priority == bestPriority && (completeness > bestCompleteness ||
                 (completeness == bestCompleteness && (isActive && !bestIsActive ||
                  (isActive == bestIsActive && (progressFraction > bestProgress ||
                   (progressFraction == bestProgress && candidate.Id < best.Value.Settlement.Id))))))))
            {
                best = (candidate, spec);
                bestPriority = priority;
                bestCompleteness = completeness;
                bestProgress = progressFraction;
                bestIsActive = isActive;
            }
        }

        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState candidate = _settlements[i];
            if (candidate.Civilization != civ || IsFreeFolk(candidate) || candidate.Metal is not { } metal) continue;
            if (metal.IronBuildKind >= 0)
                Consider(candidate, metal, metal.IronBuildKind, metal.IronBuildProgress, isActive: true);
            if (metal.IronShelf is { } shelf)
            {
                int count = Math.Min(shelf.Length, IronSpecs.Length);
                for (int kind = 0; kind < count; kind++)
                    if (shelf[kind] > Fix64.Zero)
                        Consider(candidate, metal, kind, shelf[kind], isActive: false);
            }
        }
        return best;
    }

    /// <summary>Plans glass production for the prioritized Modern build, locally or in a sister town.</summary>
    private void ModernBuildGlassExportWant(SettlementState producer, MetalPlan plan)
    {
        if (!ModernChain || producer.Metal is not { Smelters: > 0 }) return;
        int slot = MetalSlot(MetalGood.Glass), civ = producer.Civilization;
        EnsureModernGlassBuildTargetCapacity();
        int receiver = _modernGlassBuildTargetSettlement[civ];
        if (receiver < 0 || _modernGlassBuildProducerSettlement[civ] != producer.Id) return;
        // Keep a local construction site's glass in primary craft wants too; otherwise the build-specific target
        // disappears when that town is selected as the producer and glass competes only as a secondary luxury.
        Fix64 need = _modernGlassBuildTargetNeed[civ];
        if (need <= Fix64.Zero) return;
        plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], Stock(producer, slot) + need);
    }

    internal string ModernBuildMaterialRouteFor(int civ, string goodId)
    {
        int slot = SlotOf(goodId);
        var target = ModernBuildMaterialPriority(civ, slot);
        if (slot == NoSlot || target is not { } selected) return $"{goodId}:none";
        SettlementState receiver = selected.Settlement;
        Fix64 required = ModernBuildMaterialNeed(receiver, selected.Spec, slot);
        if (required <= Fix64.Zero) return $"{goodId}:none";
        Fix64 available = Fix64.Zero;
        var donors = new List<string>();
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState donor = _settlements[i];
            if (donor.Id == receiver.Id || donor.Civilization != civ || IsFreeFolk(donor)) continue;
            Fix64 stock = Stock(donor, slot);
            if (stock <= Epsilon) continue;
            available += stock;
            donors.Add($"{donor.Id}:{stock.ToDoubleForDisplay():F2}");
        }
        return $"{goodId}:{receiver.Id}:{Stock(receiver, slot).ToDoubleForDisplay():F2}/{required.ToDoubleForDisplay():F2}:" +
            $"donors={available.ToDoubleForDisplay():F2}[{string.Join(',', donors)}]";
    }

    internal string ModernBuildGlassRouteFor(int civ)
    {
        if (!ModernChain || (uint)civ >= (uint)_completedProjects.Length) return "none";
        EnsureModernGlassBuildTargetCapacity();
        int receiver = _modernGlassBuildTargetSettlement[civ];
        int producer = _modernGlassBuildProducerSettlement[civ];
        Fix64 need = _modernGlassBuildTargetNeed[civ];
        return receiver < 0 ? "none" : $"{receiver}>{producer}:{need.ToDoubleForDisplay():F2}";
    }

    private static bool IsModernBuildStructure(string name)
        => name is "power_station" or "grid_line" or "hydroelectric_dam" or "oil_well" or "refinery" or
            "research_laboratory" or "computing_center" or "reactor" or "highway" or "airfield" or
            "broadcast_studio" or "enrichment_works" or "launch_site" or "orbital_launch" or "intelligence_service" or "aquaculture_farm" or "electric_arc_furnace";

    private int ModernBuildMaterialPriorityRank(int civ, string name) => name switch
    {
        "oil_well" => CivWorksCount(civ, IronStructure.OilWell) == 0 ? 0 : 7,
        "refinery" => CivWorksCount(civ, IronStructure.Refinery) == 0 ? 1 : 7,
        "power_station" => CivWorksCount(civ, IronStructure.PowerStation) == 0 ? 2 : 5,
        "research_laboratory" => CivWorksCount(civ, IronStructure.ResearchLaboratory) == 0 ? 3 : 8,
        "computing_center" => CivWorksCount(civ, IronStructure.ComputingCenter) == 0 ? 4 : 8,
        "hydroelectric_dam" or "reactor" => 5,
        "grid_line" => 6,
        "electric_arc_furnace" => CivWorksCount(civ, IronStructure.ElectricArcFurnace) == 0 ? 7 : 8,
        "launch_site" or "orbital_launch" => 7,
        "intelligence_service" => 8,
        _ => 10,
    };

    /// <summary>Construction inputs held at a site for its active or worked, shelved Modern projects.</summary>
    private Fix64 ModernBuildMaterialReserve(SettlementState s, int slot, int belowPriority = int.MaxValue,
        bool includeTargetedCenterBlocks = true)
    {
        if (!ModernChain || s.Metal is not { } metal) return Fix64.Zero;
        Fix64 reserve = Fix64.Zero;
        void Include(int kind)
        {
            if ((uint)kind >= (uint)IronSpecs.Length || !IsModernBuildStructure(IronSpecs[kind].Name)) return;
            if (ModernBuildMaterialPriorityRank(s.Civilization, IronSpecs[kind].Name) >= belowPriority) return;
            reserve = Fix64.Max(reserve, ModernBuildMaterialNeed(s, IronSpecs[kind], slot));
        }

        if (metal.IronBuildKind >= 0) Include(metal.IronBuildKind);
        if (metal.IronShelf is { } shelf)
            for (int kind = 0; kind < shelf.Length; kind++)
                if (shelf[kind] > Fix64.Zero) Include(kind);
        if (slot == MetalSlot(MetalGood.Glass))
        {
            EnsureModernGlassBuildTargetCapacity();
            int receiver = _modernGlassBuildTargetSettlement[s.Civilization];
            int producer = _modernGlassBuildProducerSettlement[s.Civilization];
            if (receiver >= 0 && receiver != s.Id && producer == s.Id)
                reserve = Fix64.Max(reserve, _modernGlassBuildTargetNeed[s.Civilization]);
        }
        if (slot == MetalSlot(MetalGood.Copper) && (uint)s.Civilization < (uint)_modernTransistorProducerSettlement.Length &&
            _modernTransistorProducerSettlement[s.Civilization] == s.Id)
        {
            int receiver = _modernTransistorReceiverSettlement[s.Civilization];
            if (receiver >= 0)
            {
                Fix64 remaining = ModernTransistorNeedRemaining(s.Civilization);
                reserve = Fix64.Max(reserve, remaining * Fix64.Parse("0.05"));
            }
        }
        if (includeTargetedCenterBlocks && slot == MetalSlot(MetalGood.Block))
        {
            RefreshModernBuildBlockTarget(s.Civilization);
            int receiver = _modernBuildBlockReceiverSettlement[s.Civilization];
            if (receiver >= 0 && receiver != s.Id && _modernBuildBlockProducerSettlement[s.Civilization] == s.Id)
            {
                IronSpec center = IronSpecs[(int)IronStructure.ComputingCenter];
                Fix64 need = Fix64.Max(Fix64.Zero,
                    ModernBuildMaterialNeed(_settlements[receiver], center, slot) - Stock(_settlements[receiver], slot));
                reserve = Fix64.Max(reserve, need);
            }
        }
        return reserve;
    }

    private Fix64 ModernBuildMaterialReserveExcluding(SettlementState s, int slot, int excludedKind, int belowPriority = int.MaxValue)
    {
        if (!ModernChain || s.Metal is not { } metal) return Fix64.Zero;
        Fix64 reserve = Fix64.Zero;
        void Include(int kind)
        {
            if (kind == excludedKind || (uint)kind >= (uint)IronSpecs.Length || !IsModernBuildStructure(IronSpecs[kind].Name)) return;
            if (ModernBuildMaterialPriorityRank(s.Civilization, IronSpecs[kind].Name) >= belowPriority) return;
            reserve = Fix64.Max(reserve, ModernBuildMaterialNeed(s, IronSpecs[kind], slot));
        }

        if (metal.IronBuildKind >= 0) Include(metal.IronBuildKind);
        if (metal.IronShelf is { } shelf)
            for (int kind = 0; kind < shelf.Length; kind++)
                if (shelf[kind] > Fix64.Zero) Include(kind);
        return reserve;
    }

    private Fix64 ModernBuildMaterialNeed(SettlementState s, IronSpec spec, int slot)
    {
        if (slot == MetalSlot(MetalGood.Block)) return Fix64.FromInt(spec.Block);
        if (slot == MetalSlot(MetalGood.Ashlar)) return Fix64.FromInt(spec.Ashlar);
        if (slot == MetalSlot(MetalGood.Glass)) return Fix64.FromInt(spec.Glass);
        if (slot == MetalSlot(MetalGood.Copper)) return Fix64.FromInt(spec.Copper) + ModernGridCopperNeed(s, spec);
        if (slot == IronSlot(IronGood.Steel)) return Fix64.FromInt(spec.Steel) + ModernGridSteelNeed(s, spec);
        if (slot == ModernSlot(ModernGood.Aluminium)) return Fix64.FromInt(spec.Aluminium);
        if (slot == IndustrySlot(IndustryGood.Cement)) return ModernHighwayCementNeed(s, spec);
        if (slot == ModernSlot(ModernGood.Alloy)) return ModernReactorAlloyNeed(spec) + ModernEnrichmentAlloyNeed(spec);
        if (slot == ModernSlot(ModernGood.Transistor)) return ModernComputingTransistorNeed(spec);
        return Fix64.Zero;
    }

    // ---- fixtures (tests only) ------------------------------------------------------------------------

    internal Fix64 FixtureShareBuildStone(int civ) => ShareBuildStone(civ, Math.Max(0, ShareReach(civ)));

    /// <summary>Starts an Iron structure (by its registry work id) on a town with a given share of its labor already done, as the planner would have selected it.</summary>
    internal void FixtureSetIronBuild(int settlementIndex, string kind, Fix64 progress)
    {
        SettlementState s = _settlements[settlementIndex];
        MetalState m = EnsureMetal(s);
        for (int k = 0; k < (int)IronStructure.Count; k++)
            if (IronWorkId(k) == kind) { m.IronBuildKind = k; m.IronBuildProgress = progress; return; }
        throw new ArgumentException($"No Iron structure '{kind}'.", nameof(kind));
    }

    internal Fix64 FixtureBlockStock(int settlementIndex, bool ashlar)
        => _settlements[settlementIndex].Metal?.Goods[(int)(ashlar ? MetalGood.Ashlar : MetalGood.Block)] ?? Fix64.Zero;

    /// <summary>A forest tile beyond a town's own range (more than 3) and within the 8-tile felling reach, or -1 when its reach holds none.</summary>
    internal int FixtureForestRingTile(int settlementIndex)
    {
        SettlementState s = _settlements[settlementIndex];
        foreach (int tile in ReachTiles(s.SiteTile, WoodReachTiles))
            if (HexGrid.Distance(s.SiteTile, tile, _world.Width) > Radius && IsForestTile(tile) && !IsRivalTile(s.Civilization, tile)) return tile;
        return -1;
    }

    /// <summary>Empties the wood in a town's own range, so the only standing wood it can reach lies in the ring.</summary>
    internal void FixtureClearOwnRangeWood(int settlementIndex)
    {
        foreach (int tile in RangeTiles(_settlements[settlementIndex].SiteTile)) _woodStock[tile] = Fix64.Zero;
        InvalidateIronFuelHubAssignments();
    }

    internal Fix64 FixtureHarvestWood(int settlementIndex, Fix64 amount) => HarvestWoodSpread(_settlements[settlementIndex], amount);
    internal Fix64 FixtureWoodStock(int tile) => _woodStock[tile];
    internal Fix64 FixtureStandingWoodTotal() { Fix64 t = Fix64.Zero; foreach (Fix64 w in _woodStock) t += w; return t; }
    internal Fix64 FixtureWoodStore(int settlementIndex) => _settlements[settlementIndex].Stores[(int)Good.Wood];
    internal Fix64 FixtureBuildWoodNeed(int settlementIndex) => IronBuildWoodProcurementNeed(_settlements[settlementIndex]);
}
