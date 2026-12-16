using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>
/// E3 food and fuel (WP7, docs/MVP/22 §9, 23 §6.2, §8, §11, 07d R4): the ard's 40% field limit and halved field labor with ox
/// pairs, canals over fields within 2 tiles of a river, fallow and manuring by the herds, dairying, horses, salt pans, bakeries,
/// the pass-through steps 09 gives carts, redistribution and market towns, GOV-04's redistribution of stores, and the
/// households' hearths, kilns and building upkeep that burn wood (with deadwood first). All of it applies only to settlements of
/// civilizations past KEY-3, so E0–E2 behavior is unchanged.
/// </summary>
public sealed partial class LivingEconomyModel
{
    private bool[] _nearRiver = Array.Empty<bool>();

    private sealed class ModernFoodTrimSnapshot
    {
        public Fix64 Stock, Need, Reserve, Capacity, Excess, Surplus, EligibleDeficit, FuelAvailable, TruckFoodCapacity,
            FeasibleMovable, FeasibleCapLossOverlap, FoodLostToCap;
        public int HungryPairs, ReachablePairs, EligiblePairs, RailEligiblePairs, TruckEligiblePairs, FuelRejectedPairs, RoomEligiblePairs;
        public int FeasibilityGateMask, TransferModeMask, ReceiverNotMemberPairs, ReceiverNoCivicPairs, ReceiverNoHeadroomPairs;
        public int Gov04DistanceRejectedPairs, FreshFoodRouteRejectedPairs, RailRoutePairs, TruckRoutePairs;
        public int TruckNoFuelPairs, TruckFuelAvailablePairs;
    }

    private sealed class ModernFoodTrimFeasibilityReasons
    {
        public int GateMask, TransferModeMask, ReceiverNotMemberPairs, ReceiverNoCivicPairs, ReceiverNoHeadroomPairs;
        public int Gov04DistanceRejectedPairs, FreshFoodRouteRejectedPairs, RailRoutePairs, TruckRoutePairs;
        public int TruckNoFuelPairs, TruckFuelAvailablePairs;
    }

    // At-trim diagnostic bit meanings: gate bits 0..6 are no donor surplus, non-Modern mode, missing KEY-8,
    // outside Bronze, missing donor Civic, donor not a member, and neither GOV-04 nor supermarkets. Transfer-mode bits
    // 0 and 1 indicate GOV-04 and supermarkets respectively. These are telemetry only and never affect food decisions.

    // Diagnostic-only Modern food-transfer ledger. It is deliberately absent from hashing/snapshots and is never read by food decisions.
    private sealed class ModernFoodShareDiagnostic
    {
        public int Civilization, Donor, Gov04Reach = -1, NetworkReach = -1, CallsStart, CallsHarvest, CallsGov04, CallsBasicGov04, CallsTrim;
        public Fix64 DonorStock, DonorNeed, Reserve, Surplus, MaxSurplus;
        public Fix64 ReceiverStockSum, ReceiverNeedSum, ReceiverCapacitySum, ReceiverDeficitSum, OneSeasonDeficitEligible;
        public Fix64 Requested, EligibleRequested, Moved, FuelAvailable, FuelUsed, FoodLostToCap;
        public int HungryPairs, EligiblePairs, OneSeasonEligiblePairs, ReachRejected, SurplusRejected, TechRejected, LandRejected;
        public int VehicleRejected, FuelRejected, FuelLimitedPairs, LandConnectedPairs, RailEligiblePairs, TruckEligiblePairs;
        public int MaxDistance;
        public List<ModernFoodTrimSnapshot>? TrimSnapshots;
    }

    // determinism-allow: diagnostics are explicitly ordered by this key before output.
    private readonly SortedDictionary<(int Civilization, int Donor), ModernFoodShareDiagnostic> _modernFoodShareDiagnostics = new();
    private int _modernFoodShareDiagnosticSeason = -1;
    internal bool ModernFoodRedistributionDiagnosticsEnabled { get; set; }

    private void BeginModernFoodShareDiagnostics(int season)
    {
        if (!ModernFoodRedistributionDiagnosticsEnabled || !ModernChain)
        {
            _modernFoodShareDiagnosticSeason = -1;
            return;
        }
        _modernFoodShareDiagnosticSeason = season;
        _modernFoodShareDiagnostics.Clear();
    }

    /// <summary>Adjust the food ledger for a transfer against the endpoints' current-season post-spoil snapshots.</summary>
    private static void RecordModernFoodLedgerTransfer(SettlementState donor, SettlementState receiver, Fix64 amount)
    {
        if (amount <= Fix64.Zero) return;
        donor.LedgerModernFoodTransfers -= amount;
        if (donor.LedgerFoodFinalizedThisSeason) donor.LedgerEnd -= amount;
        if (!receiver.LedgerFoodFinalizedThisSeason) return;
        receiver.LedgerModernFoodTransfers += amount;
        receiver.LedgerEnd += amount;
    }

    internal string ModernFoodRedistributionDiagnosticFor(int civilization)
    {
        if (!ModernFoodRedistributionDiagnosticsEnabled || _modernFoodShareDiagnosticSeason < 0) return string.Empty;
        var output = new StringBuilder();
        foreach (ModernFoodShareDiagnostic d in _modernFoodShareDiagnostics.Values
                     .Where(item => item.Civilization == civilization).OrderBy(item => item.Donor))
        {
            if (output.Length > 0) output.Append('|');
            output.Append(d.Donor).Append("{m=");
            if (d.CallsStart > 0) output.Append('S');
            if (d.CallsHarvest > 0) output.Append('H');
            if (d.CallsGov04 > 0) output.Append('G');
            if (d.CallsBasicGov04 > 0) output.Append('B');
            if (d.CallsTrim > 0 || d.TrimSnapshots is { Count: > 0 }) output.Append('T');
            output.Append(",d=").Append(FoodDiag(d.DonorStock)).Append('/').Append(FoodDiag(d.DonorNeed))
                .Append('/').Append(FoodDiag(d.Reserve)).Append('/').Append(FoodDiag(d.Surplus))
                .Append('/').Append(FoodDiag(d.MaxSurplus))
                .Append(",r=").Append(FoodDiag(d.ReceiverStockSum)).Append('/').Append(FoodDiag(d.ReceiverNeedSum))
                .Append('/').Append(FoodDiag(d.ReceiverCapacitySum)).Append('/').Append(FoodDiag(d.ReceiverDeficitSum))
                .Append(",n=").Append(d.HungryPairs).Append('/').Append(d.EligiblePairs).Append('/').Append(d.OneSeasonEligiblePairs)
                .Append(",one=").Append(FoodDiag(d.OneSeasonDeficitEligible))
                .Append(",dist=").Append(d.MaxDistance).Append("/g").Append(d.Gov04Reach < 0 ? "na" : d.Gov04Reach.ToString(CultureInfo.InvariantCulture))
                .Append("/n").Append(d.NetworkReach < 0 ? "na" : d.NetworkReach == int.MaxValue ? "all" : d.NetworkReach.ToString(CultureInfo.InvariantCulture))
                .Append(",route=").Append(d.LandConnectedPairs).Append('/').Append(d.RailEligiblePairs).Append('/').Append(d.TruckEligiblePairs)
                .Append(",rej=").Append(d.ReachRejected).Append('/').Append(d.SurplusRejected).Append('/').Append(d.TechRejected)
                .Append('/').Append(d.LandRejected).Append('/').Append(d.VehicleRejected).Append('/').Append(d.FuelRejected)
                .Append(",q=").Append(FoodDiag(d.Requested)).Append('/').Append(FoodDiag(d.EligibleRequested))
                .Append('/').Append(FoodDiag(d.Moved)).Append(",fuel=").Append(FoodDiag(d.FuelAvailable)).Append('/').Append(FoodDiag(d.FuelUsed))
                .Append(",fl=").Append(d.FuelLimitedPairs).Append(",cap=").Append(FoodDiag(d.FoodLostToCap));
            if (d.TrimSnapshots is { Count: > 0 })
            {
                output.Append(",at=");
                for (int i = 0; i < d.TrimSnapshots.Count; i++)
                {
                    if (i > 0) output.Append(';');
                    output.Append(FoodTrimSnapshotDiagnostic(d.TrimSnapshots[i]));
                }
            }
            output.Append('}');
        }
        return output.ToString();
    }

    private static string FoodDiag(Fix64 value) => value.ToDoubleForDisplay().ToString("F1", CultureInfo.InvariantCulture);

    private ModernFoodShareDiagnostic? FoodShareDiagnostic(int civ, SettlementState donor, int reach, char phase)
    {
        if (!ModernFoodRedistributionDiagnosticsEnabled || !ModernChain || _modernFoodShareDiagnosticSeason < 0)
            return null;
        if (!_modernFoodShareDiagnostics.TryGetValue((civ, donor.Id), out ModernFoodShareDiagnostic? diagnostic))
        {
            diagnostic = new ModernFoodShareDiagnostic { Civilization = civ, Donor = donor.Id };
            _modernFoodShareDiagnostics.Add((civ, donor.Id), diagnostic);
        }
        if (phase == 'S') diagnostic.CallsStart++;
        else if (phase == 'H') diagnostic.CallsHarvest++;
        else if (phase == 'G') diagnostic.CallsGov04++;
        else if (phase == 'B') diagnostic.CallsBasicGov04++;
        else if (phase == 'T') diagnostic.CallsTrim++;
        bool modernSupermarkets = ModernChain && Done(civ, "FOD-13") && Done(civ, "TRN-13");
        bool gov04Phase = phase is 'G' or 'B' || phase == 'T' && !modernSupermarkets;
        if (gov04Phase) diagnostic.Gov04Reach = reach;
        else diagnostic.NetworkReach = reach;
        Fix64 stock = FoodStores(donor), need = FoodNeed(donor, false);
        bool oneSeasonReserve = phase is 'S' or 'H' || phase == 'T' && modernSupermarkets;
        Fix64 reserve = need * Fix64.FromInt(oneSeasonReserve ? 1 : 2);
        Fix64 surplus = Fix64.Max(Fix64.Zero, stock - reserve);
        diagnostic.DonorStock = stock;
        diagnostic.DonorNeed = need;
        diagnostic.Reserve = reserve;
        diagnostic.Surplus = surplus;
        diagnostic.MaxSurplus = Fix64.Max(diagnostic.MaxSurplus, surplus);
        return diagnostic;
    }

    private ModernFoodShareDiagnostic? FoodTrimDiagnostic(SettlementState donor)
    {
        if (!ModernFoodRedistributionDiagnosticsEnabled || !ModernChain || _modernFoodShareDiagnosticSeason < 0)
            return null;
        if (!_modernFoodShareDiagnostics.TryGetValue((donor.Civilization, donor.Id), out ModernFoodShareDiagnostic? diagnostic))
        {
            diagnostic = new ModernFoodShareDiagnostic { Civilization = donor.Civilization, Donor = donor.Id };
            _modernFoodShareDiagnostics.Add((donor.Civilization, donor.Id), diagnostic);
        }
        return diagnostic;
    }

    private ModernFoodTrimSnapshot RecordModernFoodTrimSnapshot(ModernFoodShareDiagnostic diagnostic, SettlementState donor,
        Fix64 stock, Fix64 need, Fix64 reserve, Fix64 capacity, Fix64 excess)
    {
        Fix64 surplus = Fix64.Max(Fix64.Zero, stock - reserve);
        int hungry = 0, reachable = 0, eligible = 0, railEligible = 0, truckEligible = 0, roomEligible = 0;
        int fuelRejected = 0;
        Fix64 eligibleDeficit = Fix64.Zero, truckFoodCapacity = Fix64.Zero;
        bool supermarkets = Done(donor.Civilization, "FOD-13") && Done(donor.Civilization, "TRN-13");
        bool gov04 = HasProject(donor.Civilization, "GOV-04");
        int gov04Reach = gov04 ? ShareReach(donor.Civilization) : -1;
        Fix64 fuelAvailable = supermarkets ? ModernStock(donor, ModernGood.Fuel) : Fix64.Zero;

        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState receiver = _settlements[i];
            if (receiver.Id == donor.Id || !IsMember(receiver, donor.Civilization) || receiver.Civic is null) continue;
            Fix64 receiverNeed = FoodNeed(receiver, false);
            Fix64 receiverStock = FoodStores(receiver);
            Fix64 oneSeasonDeficit = Fix64.Max(Fix64.Zero, receiverNeed - receiverStock);
            if (oneSeasonDeficit <= Fix64.Zero) continue;
            hungry++;

            if (supermarkets)
            {
                bool landConnected = LandConnected(donor.SiteTile, receiver.SiteTile);
                if (landConnected) reachable++;
                bool route = ModernFreshFoodRoute(donor, receiver, out Fix64 fuelPerRation);
                if (route)
                {
                    eligible++;
                    eligibleDeficit += oneSeasonDeficit;
                    if (FoodStorageCapacity(receiver) - receiverStock > Fix64.Zero) roomEligible++;
                    if (fuelPerRation > Fix64.Zero)
                    {
                        truckEligible++;
                        truckFoodCapacity += Fix64.Min(oneSeasonDeficit, fuelAvailable / fuelPerRation);
                    }
                    else
                    {
                        railEligible++;
                    }
                }
                else if (landConnected && Done(donor.Civilization, "FOD-12") && ModernFoodTrucksRunning(donor) &&
                         fuelAvailable <= Fix64.Zero)
                {
                    fuelRejected++;
                }
            }
            else if (gov04)
            {
                int distance = HexGrid.Distance(donor.SiteTile, receiver.SiteTile, _world.Width);
                if (distance <= gov04Reach)
                {
                    reachable++;
                    eligible++;
                    eligibleDeficit += oneSeasonDeficit;
                    if (FoodStorageCapacity(receiver) - receiverStock > Fix64.Zero) roomEligible++;
                }
            }
        }

        diagnostic.DonorStock = stock;
        diagnostic.DonorNeed = need;
        diagnostic.Reserve = reserve;
        diagnostic.Surplus = surplus;
        diagnostic.MaxSurplus = Fix64.Max(diagnostic.MaxSurplus, surplus);
        Fix64 feasibleMovable = ModernFoodTrimFeasibleCapacity(donor, surplus, fuelAvailable, supermarkets, gov04, gov04Reach,
            out ModernFoodTrimFeasibilityReasons feasibilityReasons);
        var snapshot = new ModernFoodTrimSnapshot
        {
            Stock = stock,
            Need = need,
            Reserve = reserve,
            Capacity = capacity,
            Excess = excess,
            Surplus = surplus,
            HungryPairs = hungry,
            ReachablePairs = reachable,
            EligiblePairs = eligible,
            EligibleDeficit = eligibleDeficit,
            RailEligiblePairs = railEligible,
            TruckEligiblePairs = truckEligible,
            FuelAvailable = fuelAvailable,
            TruckFoodCapacity = truckFoodCapacity,
            FeasibleMovable = feasibleMovable,
            FuelRejectedPairs = fuelRejected,
            RoomEligiblePairs = roomEligible,
            FeasibilityGateMask = feasibilityReasons.GateMask,
            TransferModeMask = feasibilityReasons.TransferModeMask,
            ReceiverNotMemberPairs = feasibilityReasons.ReceiverNotMemberPairs,
            ReceiverNoCivicPairs = feasibilityReasons.ReceiverNoCivicPairs,
            ReceiverNoHeadroomPairs = feasibilityReasons.ReceiverNoHeadroomPairs,
            Gov04DistanceRejectedPairs = feasibilityReasons.Gov04DistanceRejectedPairs,
            FreshFoodRouteRejectedPairs = feasibilityReasons.FreshFoodRouteRejectedPairs,
            RailRoutePairs = feasibilityReasons.RailRoutePairs,
            TruckRoutePairs = feasibilityReasons.TruckRoutePairs,
            TruckNoFuelPairs = feasibilityReasons.TruckNoFuelPairs,
            TruckFuelAvailablePairs = feasibilityReasons.TruckFuelAvailablePairs,
        };
        (diagnostic.TrimSnapshots ??= new List<ModernFoodTrimSnapshot>()).Add(snapshot);
        return snapshot;
    }

    /// <summary>
    /// Upper bound on additional food a donor could move at this instant, given its remaining reserve surplus, receivers' real
    /// storage headroom, and one shared remaining fuel stock. Zero-fuel routes are allocated first, then truck routes from least
    /// fuel per ration to most fuel per ration; this maximizes movable rations and is an evidence ceiling, not transfer behavior.
    /// </summary>
    private Fix64 ModernFoodTrimFeasibleCapacity(SettlementState donor, Fix64 donorSurplus, Fix64 fuelAvailable,
        bool supermarkets, bool gov04, int gov04Reach, out ModernFoodTrimFeasibilityReasons reasons)
    {
        int civ = donor.Civilization;
        reasons = new ModernFoodTrimFeasibilityReasons();
        if (gov04) reasons.TransferModeMask |= 1;
        if (supermarkets) reasons.TransferModeMask |= 2;
        if (donorSurplus <= Fix64.Zero) reasons.GateMask |= 1 << 0;
        if (!ModernChain) reasons.GateMask |= 1 << 1;
        if (!Done(civ, "KEY-8")) reasons.GateMask |= 1 << 2;
        if (!CivInBronze(civ)) reasons.GateMask |= 1 << 3;
        if (donor.Civic is null) reasons.GateMask |= 1 << 4;
        if (!IsMember(donor, civ)) reasons.GateMask |= 1 << 5;
        if (!supermarkets && !gov04) reasons.GateMask |= 1 << 6;

        Fix64 noFuelCapacity = Fix64.Zero;
        var truckRoutes = new List<(Fix64 Headroom, Fix64 FuelPerRation)>();
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState receiver = _settlements[i];
            if (receiver.Id == donor.Id) continue;
            if (!IsMember(receiver, donor.Civilization))
            {
                reasons.ReceiverNotMemberPairs++;
                continue;
            }
            if (receiver.Civic is null)
            {
                reasons.ReceiverNoCivicPairs++;
                continue;
            }
            Fix64 headroom = FoodStorageCapacity(receiver) - FoodStores(receiver);
            if (headroom <= Fix64.Zero)
            {
                reasons.ReceiverNoHeadroomPairs++;
                continue;
            }

            if (supermarkets)
            {
                if (!ModernFreshFoodRoute(donor, receiver, out Fix64 fuelPerRation))
                {
                    if (fuelPerRation > Fix64.Zero)
                    {
                        reasons.TruckRoutePairs++;
                        if (fuelAvailable <= Fix64.Zero) reasons.TruckNoFuelPairs++;
                        else reasons.TruckFuelAvailablePairs++;
                    }
                    else
                    {
                        reasons.FreshFoodRouteRejectedPairs++;
                    }
                    continue;
                }
                if (fuelPerRation <= Fix64.Zero)
                {
                    reasons.RailRoutePairs++;
                    noFuelCapacity += headroom;
                }
                else
                {
                    reasons.TruckRoutePairs++;
                    if (fuelAvailable <= Fix64.Zero) reasons.TruckNoFuelPairs++;
                    else reasons.TruckFuelAvailablePairs++;
                    truckRoutes.Add((headroom, fuelPerRation));
                }
            }
            else if (gov04)
            {
                if (HexGrid.Distance(donor.SiteTile, receiver.SiteTile, _world.Width) <= gov04Reach)
                    noFuelCapacity += headroom;
                else
                    reasons.Gov04DistanceRejectedPairs++;
            }
        }

        // Continue measuring route reasons even when an upstream donor or technology gate rejects capacity.
        if (reasons.GateMask != 0) return Fix64.Zero;

        Fix64 remainingDonor = donorSurplus;
        Fix64 moved = Fix64.Min(remainingDonor, noFuelCapacity);
        remainingDonor -= moved;
        Fix64 remainingFuel = fuelAvailable;
        truckRoutes.Sort((left, right) => left.FuelPerRation.CompareTo(right.FuelPerRation));
        foreach ((Fix64 headroom, Fix64 fuelPerRation) in truckRoutes)
        {
            if (remainingDonor <= Fix64.Zero || remainingFuel <= Fix64.Zero) break;
            Fix64 truckMove = Fix64.Min(headroom, Fix64.Min(remainingDonor, remainingFuel / fuelPerRation));
            if (truckMove <= Fix64.Zero) continue;
            moved += truckMove;
            remainingDonor -= truckMove;
            remainingFuel -= truckMove * fuelPerRation;
        }
        return moved;
    }

    private static string FoodTrimSnapshotDiagnostic(ModernFoodTrimSnapshot snapshot)
        => string.Join("/",
            FoodDiag(snapshot.Stock), FoodDiag(snapshot.Need), FoodDiag(snapshot.Reserve), FoodDiag(snapshot.Capacity),
            FoodDiag(snapshot.Excess), FoodDiag(snapshot.Surplus),
            snapshot.HungryPairs.ToString(CultureInfo.InvariantCulture),
            snapshot.ReachablePairs.ToString(CultureInfo.InvariantCulture),
            snapshot.EligiblePairs.ToString(CultureInfo.InvariantCulture), FoodDiag(snapshot.EligibleDeficit),
            snapshot.RailEligiblePairs.ToString(CultureInfo.InvariantCulture),
            snapshot.TruckEligiblePairs.ToString(CultureInfo.InvariantCulture), FoodDiag(snapshot.FuelAvailable),
            FoodDiag(snapshot.TruckFoodCapacity), snapshot.FuelRejectedPairs.ToString(CultureInfo.InvariantCulture),
            FoodDiag(snapshot.FoodLostToCap), snapshot.RoomEligiblePairs.ToString(CultureInfo.InvariantCulture),
            FoodDiag(snapshot.FeasibleMovable), FoodDiag(snapshot.FeasibleCapLossOverlap),
            snapshot.FeasibilityGateMask.ToString(CultureInfo.InvariantCulture),
            snapshot.TransferModeMask.ToString(CultureInfo.InvariantCulture),
            snapshot.ReceiverNotMemberPairs.ToString(CultureInfo.InvariantCulture),
            snapshot.ReceiverNoCivicPairs.ToString(CultureInfo.InvariantCulture),
            snapshot.ReceiverNoHeadroomPairs.ToString(CultureInfo.InvariantCulture),
            snapshot.Gov04DistanceRejectedPairs.ToString(CultureInfo.InvariantCulture),
            snapshot.FreshFoodRouteRejectedPairs.ToString(CultureInfo.InvariantCulture),
            snapshot.RailRoutePairs.ToString(CultureInfo.InvariantCulture),
            snapshot.TruckRoutePairs.ToString(CultureInfo.InvariantCulture),
            snapshot.TruckNoFuelPairs.ToString(CultureInfo.InvariantCulture),
            snapshot.TruckFuelAvailablePairs.ToString(CultureInfo.InvariantCulture),
            snapshot.FeasibleMovable.Raw.ToString(CultureInfo.InvariantCulture),
            snapshot.FeasibleCapLossOverlap.Raw.ToString(CultureInfo.InvariantCulture));

    private void RecordModernFoodShareDecision(ModernFoodShareDiagnostic? d, SettlementState receiver,
        Fix64 receiverStock, Fix64 receiverNeed, Fix64 capacity, Fix64 deficit, Fix64 oneSeasonDeficit, int distance, Fix64 donorSurplus,
        bool inReach, bool landConnected, bool railEligible, bool truckEligible, Fix64 fuelAvailable,
        Fix64 requested, Fix64 moved, Fix64 fuelUsed, string rejection)
    {
        if (d is null) return;
        d.HungryPairs++;
        d.ReceiverStockSum += receiverStock;
        d.ReceiverNeedSum += receiverNeed;
        d.ReceiverCapacitySum += capacity;
        d.ReceiverDeficitSum += deficit;
        d.MaxDistance = Math.Max(d.MaxDistance, distance);
        d.Requested += requested;
        d.Moved += moved;
        d.FuelAvailable += fuelAvailable;
        d.FuelUsed += fuelUsed;
        if (landConnected) d.LandConnectedPairs++;
        if (railEligible) d.RailEligiblePairs++;
        if (truckEligible) d.TruckEligiblePairs++;
        switch (rejection)
        {
            case "reach": d.ReachRejected++; break;
            case "surplus": d.SurplusRejected++; break;
            case "tech": d.TechRejected++; break;
            case "land": d.LandRejected++; break;
            case "vehicle": d.VehicleRejected++; break;
            case "fuel": d.FuelRejected++; break;
            default:
                if (donorSurplus > Fix64.Zero && inReach)
                {
                    d.EligiblePairs++;
                    d.EligibleRequested += requested;
                    if (oneSeasonDeficit > Fix64.Zero)
                    {
                        d.OneSeasonEligiblePairs++;
                        d.OneSeasonDeficitEligible += oneSeasonDeficit;
                    }
                    if (moved < Fix64.Min(requested, donorSurplus)) d.FuelLimitedPairs++;
                }
                break;
        }
    }

    private void InitializeFood()
    {
        _nearRiver = new bool[_world.TileCount];
        int reach = _civic.CanalRiverDist;
        for (int tile = 0; tile < _world.TileCount; tile++)
            foreach (int t in RangeTiles(tile))
                if (_world.Tile(t).River && HexGrid.Distance(tile, t, _world.Width) <= reach) { _nearRiver[tile] = true; break; }
    }

    private bool E3Food(SettlementState s) => s.Civic is not null && CivInBronze(s.Civilization);

    /// <summary>Fields a settlement may keep: a quarter of the range in E2, 40% with the ard (AGR-05, 07d R4).</summary>
    private int E3FieldLimit(SettlementState s, int e2Limit)
    {
        if (!E3Food(s) || !HasProject(s.Civilization, "AGR-05")) return e2Limit;
        return RangeTiles(s.SiteTile).Length * 4 / 10;
    }

    private int CanalCandidates(SettlementState s)
    {
        if (s.Civic is not { } c || !HasProject(s.Civilization, "AGR-06")) return 0;
        int n = 0;
        foreach (int tile in s.FieldTiles) if (_nearRiver[tile] && !c.Canals.Contains(tile)) n++;
        return n;
    }

    private int NextCanalTile(SettlementState s)
    {
        if (s.Civic is not { } c || !HasProject(s.Civilization, "AGR-06")) return -1;
        foreach (int tile in s.FieldTiles) if (_nearRiver[tile] && !c.Canals.Contains(tile)) return tile;
        return -1;
    }

    private bool HasCanal(SettlementState s, int tile) => s.Civic is { } c && c.Canals.Contains(tile);

    /// <summary>A canal's yield (AGR-06): ×1.5, ×2 on Arid or Desert ground where soil then counts in full.</summary>
    private Fix64 IrrigationFactor(SettlementState s, int tile, out bool fullSoil)
    {
        fullSoil = false;
        if (!E3Food(s) || !HasCanal(s, tile)) return Fix64.One;
        WorldEconomyTile t = _world.Tile(tile);
        if ((ClimateBand)t.ClimateId == ClimateBand.Arid || (Biome)t.BiomeId == Biome.Desert)
        {
            fullSoil = true;
            return Fix64.FromInt(2);
        }
        Fix64 m = Modifier(s.Civilization, "irrigated_yield");
        return m > Fix64.Zero ? m : Fix64.One;
    }

    /// <summary>Work-seasons a year the fields need: 1 each, half where an ox pair ploughs (one pair per 4 fields, 6 with NRG-02).</summary>
    private Fix64 FieldLaborNeed(SettlementState s)
    {
        int fields = s.FieldTiles.Count;
        Fix64 cropShare = FiefFieldCropShare(s);
        Fix64 croppedFields = Fix64.FromInt(fields) * cropShare;
        Fix64 need = croppedFields;
        Fix64 oxPloughed = Fix64.Zero;
        if (E3Food(s) && HasProject(s.Civilization, "AGR-05"))
        {
            int pairs = (s.DomesticCattle / 2).FloorToInt();
            int perPair = HasProject(s.Civilization, "NRG-02") ? _civic.ArdPerPairNrg02 : _civic.ArdPerPair;
            Fix64 oxCapacity = Fix64.FromInt(Math.Min(fields, pairs * perPair)) * cropShare * FiefDraftStrength(s);
            oxPloughed = Fix64.Min(croppedFields, oxCapacity);
            need -= oxPloughed * Fix64.Half;
        }
        if (FiefHorseCollar(s))
        {
            int perHorse = HasProject(s.Civilization, "NRG-02") ? _civic.ArdPerPairNrg02 : _civic.ArdPerPair;
            Fix64 horseCapacity = Fix64.FromInt(s.Civic!.Horses) * Fix64.FromInt(perHorse * 2) * cropShare * FiefDraftStrength(s);
            Fix64 horsePloughed = Fix64.Min(Fix64.Max(Fix64.Zero, croppedFields - oxPloughed), horseCapacity);
            need -= horsePloughed * Fix64.Half;
        }
        return (FourCourse(s) ? need * FourCourseLabor : need) * FarmLaborFactor(s); // AGR-13's reaper (Industry): exactly 1 elsewhere
    }

    /// <summary>
    /// Soil loss per harvest: the E2 modifiers, with AGR-07's ×0.4 only on the share of fields the herds manure (2 cattle or 6 sheep
    /// per 4 fields, docs/MVP/22 §9).
    /// </summary>
    private Fix64 SoilLossModifier(SettlementState s)
    {
        Fix64 mod = Modifier(s.Civilization, "soil_fertility_loss");
        if (!HasProject(s.Civilization, "AGR-07")) return mod;
        Fix64 agr07 = Fix64.One;
        foreach (EconomyEffect e in _content.Effects)
            if (e.Kind == "mod" && e.Stat == "soil_fertility_loss" && e.Value is { } v && _content.Projects[e.ProjectIndex].Id == "AGR-07") agr07 = v;
        if (agr07 <= Fix64.Zero || agr07 == Fix64.One) return mod;
        int fields = Math.Max(1, s.FieldTiles.Count);
        Fix64 cattle = s.DomesticCattle * 4 / (_civic.ManureCattle * fields);
        Fix64 sheep = s.DomesticSmallStock * 4 / (_civic.ManureSheep * fields);
        Fix64 share = E3Food(s) ? Fix64.Min(Fix64.One, Fix64.Max(cattle, sheep)) : Fix64.One;
        return mod / agr07 * (Fix64.One + share * (agr07 - Fix64.One));
    }

    /// <summary>How much of a flooded field's harvest is lost: all of it in E2; AGR-06 and NUM-06 halve the loss each.</summary>
    private Fix64 FloodLoss(SettlementState s)
    {
        if (!E3Food(s)) return Fix64.One;
        return Fix64.Clamp(Modifier(s.Civilization, "flood_loss"), Fix64.Zero, Fix64.One);
    }

    /// <summary>Pastures a settlement keeps: 2 in E2; in E3 up to 15% of its range, the share the herds need for the ard and manuring.</summary>
    private int PastureLimit(SettlementState s)
        => E3Food(s) && (HasProject(s.Civilization, "HUS-03") || HasProject(s.Civilization, "HUS-04"))
            ? Math.Max(2, RangeTiles(s.SiteTile).Length * 15 / 100) : 2;

    /// <summary>Dairying (HUS-05): half the herd's food again as milk, without slaughter.</summary>
    private Fix64 DairyIncome(SettlementState s)
    {
        if (!E3Food(s) || !HasProject(s.Civilization, "HUS-05")) return Fix64.Zero;
        Fix64 mult = Modifier(s.Civilization, "herd_food_without_slaughter");
        if (mult <= Fix64.One) return Fix64.Zero;
        return DomesticAnnualHerdMeat(s) * (mult - Fix64.One) * FoodValue(Good.DriedFood, s);
    }

    private void Milk(SettlementState s, Fix64 meatThisSeason)
    {
        if (!E3Food(s) || !HasProject(s.Civilization, "HUS-05") || meatThisSeason <= Fix64.Zero) return;
        Fix64 mult = Modifier(s.Civilization, "herd_food_without_slaughter");
        if (mult <= Fix64.One) return;
        EnsureMetal(s).Goods[(int)MetalGood.Milk] += meatThisSeason * (mult - Fix64.One);
    }

    /// <summary>Horse taming (HUS-07): 1 ws an animal, at most 15% of a wild horse herd in range a year, 2 to a pasture.</summary>
    private Fix64 TameHorses(SettlementState s, Fix64 work, int year)
    {
        if (!E3Food(s) || !HasProject(s.Civilization, "HUS-07") || work <= Fix64.Zero) return work;
        CivicState c = s.Civic!;
        int room = _civic.HorsePerPasture * s.Structures[(int)Structure.Pasture] - c.Horses;
        if (room <= 0) return work;
        for (int i = 0; i < _wildHerds.Length && room > 0 && work >= _civic.HorseLabor; i++)
        {
            WildHerdState herd = _wildHerds[i];
            if (herd.Species != HerdSpecies.Horse || herd.CurrentAnimals < Fix64.One || herd.TamingYear != year ||
                !IsWithinRange(s.SiteTile, herd.CurrentTile)) continue;
            Fix64 allowed = Fix64.Min(FiefWildHarvestable(herd, s.Civilization), herd.CurrentAnimals) * _civic.HorseTameShare - herd.TamedThisYear;
            int tame = Math.Min(room, Math.Min((work / _civic.HorseLabor).FloorToInt(), allowed.FloorToInt()));
            if (tame <= 0) continue;
            herd.CurrentAnimals -= Fix64.FromInt(tame);
            herd.TamedThisYear += Fix64.FromInt(tame);
            c.Horses += tame;
            room -= tame;
            work -= _civic.HorseLabor * tame;
        }
        return work;
    }

    private bool HasTameableHorses(SettlementState s)
    {
        if (!E3Food(s) || !HasProject(s.Civilization, "HUS-07") || s.Structures[(int)Structure.Pasture] <= 0) return false;
        if (_civic.HorsePerPasture * s.Structures[(int)Structure.Pasture] <= s.Civic!.Horses) return false;
        int year = checked((int)(_seasonsCompleted / 4));
        foreach (WildHerdState herd in _wildHerds)
            if (herd.Species == HerdSpecies.Horse && herd.CurrentAnimals >= Fix64.One && herd.TamingYear == year &&
                FiefWildHarvestable(herd, s.Civilization) > Fix64.Zero &&
                herd.TamedThisYear < herd.CurrentAnimals * _civic.HorseTameShare && IsWithinRange(s.SiteTile, herd.CurrentTile)) return true;
        return false;
    }

    /// <summary>
    /// The settlement's food-value multiplier this season: Bakeries (FOD-08: grain +20% for 40 people each) apply to grain only and
    /// are kept apart; the rest are 09's cap steps that 10/23 give no stock mechanism (check_e3 passes them through): carts (TRN-05
    /// ×1.06, with a cart per 25 people), redistribution (GOV-04 ×1.04), market towns (TRD-05 ×1.05, and
    /// ×1.25 net in a Town on two or more routes).
    /// </summary>
    private static readonly Fix64 PalaceSiteFoodValue = Fix64.Parse("1.6");

    private Fix64 FoodValuePassThrough(SettlementState s, CivicState c)
    {
        int civ = s.Civilization;
        int pop = Math.Max(1, Population(s.Id));
        c.BakeryShare = HasProject(civ, "FOD-08") && c.Bakeries > 0
            ? Fix64.Min(Fix64.One, _civic.BakeryPeople * c.Bakeries / pop) : Fix64.Zero;
        if (!CohesionLive(s)) return Fix64.One;
        Fix64 mult = Fix64.One;
        // The seat of the realm is fed by tribute from the rest of it, so the Palace site carries more people than its own
        // land would: capitals reach City size without the realm having to claim more ground (07d, B17 capital food).
        if (c.Tier >= 1 && PalaceSite(civ) == s.Id) mult *= PalaceSiteFoodValue;
        if (HasProject(civ, "TRN-05") && s.Metal is { } m)
        {
            Fix64 carts = Fix64.Min(Fix64.One, m.Goods[(int)MetalGood.Cart] * 25 / pop);
            mult *= Fix64.One + Fix64.FromRatio(6, 100) * carts;
        }
        if (HasProject(civ, "GOV-04")) mult *= Fix64.FromRatio(104, 100);
        if (HasProject(civ, "TRD-05"))
        {
            mult *= Fix64.FromRatio(105, 100);
            if (c.Tier >= 1 && (TradeRoutes?.RoutesAt(s.Id) ?? 0) >= _civic.MarketTownRoutes) mult *= _civic.MarketTownFoodCap / Fix64.FromRatio(105, 100);
        }
        return mult;
    }

    /// <summary>The bakery and pass-through multipliers on a good's food value at a settlement (1 before KEY-3).</summary>
    private Fix64 SettlementFoodValueMult(SettlementState s, Good good)
    {
        if (s.Civic is not { } c) return Fix64.One;
        Fix64 mult = c.FoodValueMult;
        if (good == Good.Grain && c.BakeryShare > Fix64.Zero) mult *= Fix64.One + _civic.BakeryValue * c.BakeryShare;
        // Iron keeps the original water-mill rule byte-for-byte. Fief grain value is proportional to the share of residents
        // covered by source capacity and the grinding job's allocation from the shared power ledger.
        if (good == Good.Grain && IronChain)
        {
            if (FiefChain)
                mult *= Fix64.One + _civic.MillValue * MillPower(s).GrainCoverage;
            else if (MillFactor(s) > Fix64.Zero)
                mult *= Fix64.One + _civic.MillValue * MillFactor(s) * Fix64.Min(Fix64.One, _civic.MillPeople / Math.Max(1, Population(s.Id)));
        }
        return mult;
    }

    /// <summary>
    /// GOV-04 Tribute & Redistribution (docs/MVP/23 §16) retains two seasons of food before a normal donation. Modern supermarket
    /// transfers retain one season, use powered rail or fueled trucks, and are also called after the annual harvest before cap trimming.
    /// </summary>
    private void RedistributeFood(int onlyCiv = -1, SettlementState? onlyDonor = null)
    {
        for (int civ = 0; civ < _completedProjects.Length; civ++)
        {
            if (onlyCiv >= 0 && civ != onlyCiv) continue;
            bool modernSupermarkets = ModernChain && Done(civ, "FOD-13") && Done(civ, "TRN-13");
            if (!CivInBronze(civ) || !HasProject(civ, "GOV-04") && !modernSupermarkets) continue;
            int reach = modernSupermarkets ? int.MaxValue : ShareReach(civ);
            char diagnosticPhase = onlyDonor is not null ? 'T' : modernSupermarkets ? (onlyCiv >= 0 ? 'H' : 'S') : 'B';
            int passes = modernSupermarkets ? 3 : 1;
            for (int pass = 0; pass < passes; pass++)
            {
                int[]? prioritizedReceivers = modernSupermarkets ? ModernFoodReceiverOrder(civ) : null;
                int receiverCount = prioritizedReceivers?.Length ?? _settlements.Count;
                for (int receiverOrder = 0; receiverOrder < receiverCount; receiverOrder++)
                {
                    int r = prioritizedReceivers is null ? receiverOrder : prioritizedReceivers[receiverOrder];
                    SettlementState receiver = _settlements[r];
                    if (!IsMember(receiver, civ) || receiver.Civic is null) continue;
                    Fix64 receiverNeed = FoodNeed(receiver, false);
                    Fix64 target;
                    if (modernSupermarkets)
                    {
                        Fix64 capacity = FoodStorageCapacity(receiver);
                        target = pass switch
                        {
                            0 => Fix64.Min(capacity, receiverNeed),
                            1 => Fix64.Min(capacity, receiverNeed * Fix64.FromInt(2)),
                            _ => capacity,
                        };
                    }
                    else
                    {
                        target = receiverNeed;
                    }
                    Fix64 receiverStock = FoodStores(receiver);
                    Fix64 oneSeasonDeficit = Fix64.Max(Fix64.Zero, receiverNeed - receiverStock);
                    Fix64 deficit = target - receiverStock;
                    int donorCount = onlyDonor is null ? _settlements.Count : 1;
                    for (int d = 0; d < donorCount && deficit > Fix64.Zero; d++)
                    {
                        SettlementState donor = onlyDonor ?? _settlements[d];
                        if (donor.Id == receiver.Id || !IsMember(donor, civ) || donor.Civic is null) continue;
                        int distance = HexGrid.Distance(donor.SiteTile, receiver.SiteTile, _world.Width);
                        if (distance > reach && !ModernFoodRedistributionDiagnosticsEnabled) continue;
                        Fix64 reserveSeasons = modernSupermarkets ? Fix64.One : Fix64.FromInt(2);
                        Fix64 donorStock = FoodStores(donor), donorNeed = FoodNeed(donor, false);
                        Fix64 reserve = donorNeed * reserveSeasons;
                        Fix64 surplus = Fix64.Max(Fix64.Zero, donorStock - reserve);
                        ModernFoodShareDiagnostic? diagnostic = ModernFoodRedistributionDiagnosticsEnabled && ModernChain
                            ? FoodShareDiagnostic(civ, donor, reach, diagnosticPhase) : null;
                        bool landConnected = false, railEligible = false, truckActive = false;
                        Fix64 fuelAvailable = Fix64.Zero;
                        if (diagnostic is not null)
                        {
                            landConnected = LandConnected(donor.SiteTile, receiver.SiteTile);
                            fuelAvailable = ModernStock(donor, ModernGood.Fuel);
                            bool freshFoodRoute = ModernFreshFoodRoute(donor, receiver, out Fix64 routeFuelPerRation);
                            railEligible = freshFoodRoute && routeFuelPerRation <= Fix64.Zero;
                            truckActive = routeFuelPerRation > Fix64.Zero;
                        }
                        bool truckEligible = truckActive && fuelAvailable > Fix64.Zero;
                        if (distance > reach)
                        {
                            RecordModernFoodShareDecision(diagnostic, receiver, receiverStock, receiverNeed,
                                FoodStorageCapacity(receiver), deficit, oneSeasonDeficit, distance, surplus, false, landConnected,
                                railEligible, truckEligible, fuelAvailable, deficit, Fix64.Zero, Fix64.Zero, "reach");
                            continue;
                        }
                        if (surplus <= Fix64.Zero)
                        {
                            RecordModernFoodShareDecision(diagnostic, receiver, receiverStock, receiverNeed,
                                FoodStorageCapacity(receiver), deficit, oneSeasonDeficit, distance, surplus, true, landConnected,
                                railEligible, truckEligible, fuelAvailable, deficit, Fix64.Zero, Fix64.Zero, "surplus");
                            continue;
                        }
                        Fix64 truckFuelPerRation = Fix64.Zero;
                        if (modernSupermarkets && !ModernFreshFoodRoute(donor, receiver, out truckFuelPerRation))
                        {
                            string rejection = !Done(civ, "FOD-12") ? "tech" : !landConnected ? "land" :
                                !railEligible && !truckActive ? "vehicle" : !railEligible && fuelAvailable <= Fix64.Zero ? "fuel" : "vehicle";
                            RecordModernFoodShareDecision(diagnostic, receiver, receiverStock, receiverNeed,
                                FoodStorageCapacity(receiver), deficit, oneSeasonDeficit, distance, surplus, true, landConnected,
                                railEligible, truckEligible, fuelAvailable, deficit, Fix64.Zero, Fix64.Zero, rejection);
                            continue;
                        }
                        Fix64 move = Fix64.Min(deficit, surplus);
                        if (truckFuelPerRation > Fix64.Zero)
                            move = Fix64.Min(move, ModernStock(donor, ModernGood.Fuel) / truckFuelPerRation);
                        if (move <= Fix64.Zero)
                        {
                            RecordModernFoodShareDecision(diagnostic, receiver, receiverStock, receiverNeed,
                                FoodStorageCapacity(receiver), deficit, oneSeasonDeficit, distance, surplus, true, landConnected,
                                railEligible, truckEligible, fuelAvailable, deficit, Fix64.Zero, Fix64.Zero,
                                truckFuelPerRation > Fix64.Zero ? "fuel" : "surplus");
                            continue;
                        }
                        ConsumeStoredFoodValue(donor, move);
                        GiveGoods(r, move);
                        Fix64 fuelUsed = Fix64.Zero;
                        if (truckFuelPerRation > Fix64.Zero)
                        {
                            fuelUsed = move * truckFuelPerRation;
                            AddStock(donor, ModernSlot(ModernGood.Fuel), -fuelUsed);
                            RecordModernMotorFuelUse(donor, fuelUsed);
                        }
                        RecordModernFoodShareDecision(diagnostic, receiver, receiverStock, receiverNeed,
                            FoodStorageCapacity(receiver), deficit, oneSeasonDeficit, distance, surplus, true, landConnected,
                            railEligible, truckEligible, fuelAvailable, deficit, move, fuelUsed, string.Empty);
                        RecordSupplyTransfer(donor.Id, receiver.Id, "G-FOOD", move);
                        if (onlyDonor is not null) RecordModernFoodLedgerTransfer(donor, receiver, move);
                        deficit -= move;
                    }
                }
            }
        }
    }

    /// <summary>Modern transfers serve the lowest food-per-need towns first, with stable settlement-id tie breaking.</summary>
    private int[] ModernFoodReceiverOrder(int civ)
    {
        var receivers = new List<int>();
        for (int i = 0; i < _settlements.Count; i++)
        {
            SettlementState settlement = _settlements[i];
            if (IsMember(settlement, civ) && settlement.Civic is not null) receivers.Add(i);
        }
        receivers.Sort((left, right) =>
        {
            SettlementState a = _settlements[left];
            SettlementState b = _settlements[right];
            Fix64 aNeed = Fix64.Max(Fix64.One, FoodNeed(a, false));
            Fix64 bNeed = Fix64.Max(Fix64.One, FoodNeed(b, false));
            int ratioOrder = (FoodStores(a) / aNeed).CompareTo(FoodStores(b) / bNeed);
            return ratioOrder != 0 ? ratioOrder : left.CompareTo(right);
        });
        return receivers.ToArray();
    }

    /// <summary>Shares this town's food under Modern GOV-04 up to nearby towns' available storage.</summary>
    private void RedistributeModernGov04Food(SettlementState donor, char diagnosticPhase = 'G')
    {
        int civ = donor.Civilization;
        if (!ModernChain || !Done(civ, "KEY-8") || !HasProject(civ, "GOV-04") || !CivInBronze(civ) ||
            donor.Civic is null || !IsMember(donor, civ)) return;
        int reach = ShareReach(civ);
        ModernFoodShareDiagnostic? diagnostic = FoodShareDiagnostic(civ, donor, reach, diagnosticPhase);
        Fix64 surplus = FoodStores(donor) - FoodNeed(donor, false) * Fix64.FromInt(2);
        if (surplus <= Fix64.Zero) return;

        for (int pass = 0; pass < 3 && surplus > Fix64.Zero; pass++)
        {
            foreach (int r in ModernFoodReceiverOrder(civ))
            {
                SettlementState receiver = _settlements[r];
                if (receiver.Id == donor.Id) continue;
                int distance = HexGrid.Distance(donor.SiteTile, receiver.SiteTile, _world.Width);
                if (distance > reach && !ModernFoodRedistributionDiagnosticsEnabled) continue;
                Fix64 need = FoodNeed(receiver, false);
                Fix64 capacity = FoodStorageCapacity(receiver);
                Fix64 target = pass switch
                {
                    0 => Fix64.Min(capacity, need),
                    1 => Fix64.Min(capacity, need * Fix64.FromInt(2)),
                    _ => capacity,
                };
                Fix64 deficit = target - FoodStores(receiver);
                if (deficit <= Fix64.Zero) continue;
                Fix64 receiverStock = FoodStores(receiver);
                Fix64 oneSeasonDeficit = Fix64.Max(Fix64.Zero, need - receiverStock);
        bool landConnected = false, railEligible = false, truckEligible = false;
        Fix64 fuelAvailable = Fix64.Zero;
        if (diagnostic is not null)
        {
            landConnected = LandConnected(donor.SiteTile, receiver.SiteTile);
            fuelAvailable = ModernStock(donor, ModernGood.Fuel);
            bool freshFoodRoute = ModernFreshFoodRoute(donor, receiver, out Fix64 routeFuelPerRation);
            railEligible = freshFoodRoute && routeFuelPerRation <= Fix64.Zero;
            truckEligible = freshFoodRoute && routeFuelPerRation > Fix64.Zero && fuelAvailable > Fix64.Zero;
        }
                if (distance > reach)
                {
                    RecordModernFoodShareDecision(diagnostic, receiver, receiverStock, need, capacity, deficit, oneSeasonDeficit, distance, surplus,
                        false, landConnected, railEligible, truckEligible, fuelAvailable, deficit, Fix64.Zero, Fix64.Zero, "reach");
                    continue;
                }
                Fix64 move = Fix64.Min(deficit, surplus);
                if (move <= Fix64.Zero) continue;
                ConsumeStoredFoodValue(donor, move);
                GiveGoods(r, move);
                RecordModernFoodShareDecision(diagnostic, receiver, receiverStock, need, capacity, deficit, oneSeasonDeficit, distance, surplus,
                    true, landConnected, railEligible, truckEligible, fuelAvailable, deficit, move, Fix64.Zero, string.Empty);
                RecordSupplyTransfer(donor.Id, receiver.Id, "G-FOOD", move);
                if (diagnosticPhase == 'T') RecordModernFoodLedgerTransfer(donor, receiver, move);
                surplus -= move;
                if (surplus <= Fix64.Zero) break;
            }
        }
    }

    /// <summary>Salt from coastal pans (MIN-06): 1 L a work-season on a Warm, Arid or Temperate coast in Summer, from craft labor.</summary>
    private void PanSalt(SettlementState s, MetalState m, MetalPlan plan, int season, ref Fix64 craftPool)
    {
        if (!Done(s.Civilization, "MIN-06") || season % 4 != 1 || craftPool <= Fix64.Zero) return;
        Fix64 net = plan.Want[MetalSlot(MetalGood.Salt)] - m.Goods[(int)MetalGood.Salt];
        if (net <= Fix64.Zero || BestRangeDeposit(s, MetalGood.Salt, out _) >= 0) return;
        bool pans = false;
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            WorldEconomyTile t = _world.Tile(tile);
            if ((Biome)t.BiomeId == Biome.Coast && (ClimateBand)t.ClimateId is ClimateBand.Warm or ClimateBand.Arid or ClimateBand.Temperate) { pans = true; break; }
        }
        if (!pans) return;
        Fix64 rate = BaseRate("salt", Fix64.One);
        Fix64 litres = Fix64.Min(net, craftPool * rate);
        m.Goods[(int)MetalGood.Salt] += litres;
        craftPool -= litres / rate;
    }

    // ---- wood for hearths, kilns and building (the fuel demand WP6 found missing, 07d §14) ----------------

    /// <summary>
    /// Wood a settlement burns or builds with this season beyond its one E2 hearth (metal_sim.py's non-metal demand, docs/MVP/10 §5):
    /// a hearth (1.5 L a season, 3 in Winter) for each 35 people beyond the first, kiln firing (pottery and lime, 0.2 L a person a
    /// year where a kiln stands), building and repairs (0.15 L a person a year) and a Bakery's 2 L a season.
    /// </summary>
    private Fix64 E3FuelNeed(SettlementState s, bool winter)
    {
        E3FuelParts(s, winter, out Fix64 heat, out Fix64 other);
        // FIR-11 coal firing (docs/MVP/38 §5.1): zero outside a Discovery match, so every other chapter's demand is exactly heat + other.
        return heat - (DiscoveryChain ? CoalHeatRelief(s, heat) : Fix64.Zero) + other;
    }

    /// <summary>The wood demand split into what burns for heat (hearths and kilns, the part coal can replace) and what is built or baked.</summary>
    private void E3FuelParts(SettlementState s, bool winter, out Fix64 heat, out Fix64 other)
    {
        heat = other = Fix64.Zero;
        if (!E3Food(s)) return;
        int pop = Population(s.Id);
        if (pop == 0) return;
        Fix64 households = Fix64.Max(Fix64.One, Fix64.FromInt(pop) / _civic.HearthPeople);
        Fix64 hearth = (households - Fix64.One) * (winter ? Fix64.FromInt(3) : Fix64.FromRatio(3, 2));
        Fix64 kiln = s.Structures[(int)Structure.Kiln] > 0 ? Fix64.FromInt(pop) * _civic.KilnWood / 4 : Fix64.Zero;
        Fix64 build = Fix64.FromInt(pop) * _civic.BuildWood / 4;
        Fix64 bakery = Fix64.FromInt(2 * (s.Civic?.Bakeries ?? 0));
        heat = hearth + kiln;
        other = build + bakery;
    }

    /// <summary>
    /// Burns the season's E3 fuel: deadwood of the range's forest stands first (0.5 L a tile a season, docs/MVP/23 §7.4, never
    /// stocked; a stand's deadwood serves one settlement a season), then cut wood from the stores.
    /// </summary>
    private void BurnE3Fuel(SettlementState s, bool winter, bool[] deadwoodUsed)
    {
        Fix64 need = E3FuelNeed(s, winter);
        if (need <= Fix64.Zero) return;
        if (DiscoveryChain) BurnCoalForHeat(s, winter);
        Fix64 perTile = _civic.Deadwood / 4;
        foreach (int tile in RangeTiles(s.SiteTile))
        {
            if (need <= Fix64.Zero) break;
            if (!IsForestTile(tile) || deadwoodUsed[tile] || _woodStock[tile] < _bronzeConstants.ClearedBelow) continue;
            deadwoodUsed[tile] = true;
            need -= Fix64.Min(need, perTile);
        }
        Fix64 fromStores = Fix64.Min(need, Fix64.Max(Fix64.Zero, s.Stores[(int)Good.Wood]));
        s.Stores[(int)Good.Wood] -= fromStores;
        RecordLocalWoodUse(s, fromStores, "fuel");
        AddMetalStat(s.Civilization, StatOtherWood, fromStores);
    }
}
