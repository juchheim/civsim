using System;
using System.Collections.Generic;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;

namespace CivSim.Sim.Politics;

/// <summary>What stands between a raider and the stores (docs/MVP/13 §5.3, §6.2).</summary>
public readonly record struct Defenses(
    bool ThornBarrier, bool Palisade, bool Watchers, bool Dogs, bool SignalFires, bool AlarmCalls, bool HillSite,
    bool Archery, bool Night, bool RaidedRecently, bool Hillfort = false, bool StoneWalls = false, bool HillfortRefuge = false,
    bool BronzeRules = false, bool Gatehouse = false, bool Castle = false, bool Feudal = false, bool ConcentricCastle = false,
    bool PowderBreach = false, bool BastionFort = false, bool Trenches = false)
{
    public static readonly Defenses None = default;

    /// <summary>The intact wall multiplier with a gatehouse and towers (docs/MVP/25 §7: 3 to 4.5).</summary>
    public static readonly Fix64 IntactTowerWall = Fix64.FromRatio(9, 2);
    /// <summary>A province under a feudal contract defends itself 15% better (GOV-09 local_defense x1.15).</summary>
    public static readonly Fix64 FeudalLocalDefense = Fix64.FromRatio(115, 100);
    /// <summary>A garrisoned castle is a strongpoint: defenders fight at x1.25 (provisional; the catalog names the castle a strongpoint without a number).</summary>
    public static readonly Fix64 CastleStrongpoint = Fix64.FromRatio(5, 4);
    /// <summary>DEF-09's fitted upgrade to an already garrisoned castle; x1.25 × x1.5 = x1.875, below the 1.9 storm crossover.</summary>
    public static readonly Fix64 ConcentricCastleMultiplier = Fix64.FromRatio(3, 2);

    /// <summary>
    /// DEF-10's bastion fort, an alternative to the concentric step for the storm multiplier (the two never stack; docs/MVP/38 §5.6, e6_combat_oracle.py Part 2): defenders fight at x1.5 on top of the garrisoned castle
    /// (1.25 x 1.5 = 1.875, below the 1.9 storm crossover). Its other job is the wall below.
    /// </summary>
    public static readonly Fix64 BastionStormMultiplier = Fix64.FromRatio(3, 2);
    /// <summary>The bastion's wall on the integrity track: 1.5 times a gatehouse wall (oracle Part 1: a three-cannon train needs one to two more seasons).</summary>
    public static readonly Fix64 BastionWall = Fix64.FromRatio(27, 4);
    /// <summary>DEF-12's provisional Modern trench-line multiplier, the middle value in e8_combat_oracle's 2.0–3.0 sweep.</summary>
    public static readonly Fix64 ModernTrenchMultiplier = Fix64.FromRatio(5, 2);

    /// <summary>Product of the defense multipliers on defenders' strength (13 §6.2; Bronze barriers replace each other).</summary>
    public Fix64 Multiplier()
    {
        Fix64 m = Fix64.FromRatio(11, 10);
        bool modernBarrier = BronzeRules || Hillfort || StoneWalls;
        Fix64 barrier = StoneWalls && PowderBreach ? Fix64.Zero : Fix64.One;
        if (modernBarrier)
        {
            if (ThornBarrier) barrier = Fix64.FromRatio(13, 10);
            if (Palisade) barrier = Fix64.Max(barrier, Fix64.FromInt(2));
            if (Hillfort) barrier = Fix64.Max(barrier, Fix64.FromRatio(5, 2));
            // A gatehouse and towers on a standing wall lift its intact multiplier from 3.0 to 4.5 (DEF-06).
            if (StoneWalls)
            {
                Fix64 wall = Gatehouse ? IntactTowerWall : Fix64.FromInt(3);
                if (PowderBreach) wall *= Fix64.FromRatio(3, 10);
                barrier = Fix64.Max(barrier, wall);
            }
        }
        else
        {
            // Preserve the E0–E2 combat model; Bronze barriers replace each other from KEY-3 onward.
            if (ThornBarrier) m = m * Fix64.FromRatio(13, 10);
            if (Palisade) m = m * Fix64.FromInt(2);
        }
        if (modernBarrier) m = m * barrier;
        if (HillSite) m = m * Fix64.FromRatio(12, 10);
        if (Castle) m = m * CastleStrongpoint * (ConcentricCastle ? ConcentricCastleMultiplier : BastionFort ? BastionStormMultiplier : Fix64.One);
        if (Feudal) m = m * FeudalLocalDefense;
        if (Trenches) m *= ModernTrenchMultiplier;
        if (Archery && (modernBarrier ? barrier > Fix64.One : ThornBarrier || Palisade)) m = m * Fix64.FromRatio(5, 4);
        return m;
    }

    /// <summary>Hillforts and walls shelter raided stores; walls cannot be assaulted in E3.</summary>
    public Fix64 LootMultiplier() => Hillfort || StoneWalls || HillfortRefuge ? Fix64.FromRatio(1, 4) : Fix64.One;
    public bool CanBeAssaulted() => !StoneWalls || PowderBreach;
}

/// <summary>How a raid went.</summary>
public sealed class RaidOutcome
{
    public bool Success { get; init; }
    public bool Surprised { get; init; }
    /// <summary>The surprise-probability draw before a prepared withdrawal can override it.</summary>
    public bool SurpriseRoll { get; init; }
    public bool Withdrew { get; init; }
    public BattleResult Battle { get; init; } = new();
    /// <summary>Rations of goods the surviving, unwounded raiders can carry away (zero on failure).</summary>
    public Fix64 LootCapacity { get; init; }
    /// <summary>Flammable structures burned (docs/MVP/13 §5.4).</summary>
    public int StructuresBurned { get; init; }
}

/// <summary>
/// Raid resolution (docs/MVP/13 §5): a surprise check inside three tiles, then rounds of combat. A raid succeeds when
/// the defenders break before the raiders do; raiders break at 30% losses before any loot (40% after), defenders
/// at 60% (children inside). No captives are taken.
/// </summary>
public static class Raids
{
    public static readonly Fix64 BaseSurprise = Fix64.FromRatio(60, 100);
    public static readonly Fix64 RaiderBreak = Fix64.FromRatio(30, 100);
    public static readonly Fix64 DefenderBreak = Fix64.FromRatio(40, 100);
    public static readonly Fix64 DefenderBreakWithChildren = Fix64.FromRatio(60, 100);
    public static readonly Fix64 CarryPerRaider = Fix64.FromInt(4);
    public const int MaxRounds = 15;

    /// <summary>Probability that the target is caught unready (13 §5.3): alarm calls ×0.8, dogs ×0.5, watchers ×0.3, night +15 points, a raid within a year −20.</summary>
    public static Fix64 SurpriseChance(in Defenses d)
    {
        Fix64 p = BaseSurprise;
        if (d.AlarmCalls) p = p * Fix64.FromRatio(8, 10);
        if (d.Dogs) p = p * Fix64.Half;
        if (d.Watchers) p = p * Fix64.FromRatio(3, 10);
        if (d.Night) p += Fix64.FromRatio(15, 100);
        if (d.RaidedRecently) p -= Fix64.FromRatio(20, 100);
        return Fix64.Clamp(p, Fix64.Zero, Fix64.FromRatio(95, 100));
    }

    /// <summary>
    /// Fraction of the defending adults who reach the fight (13 §6.1: adults within two tiles fight, the others run
    /// home): few when the raid catches the camp unready, most when it was warned. Fitted to the table of 13 §5.5.
    /// </summary>
    public static Fix64 MobilizedShare(bool surprised, bool signalFires = false) => surprised ? (signalFires ? SignalSurprisedShare : SurprisedShare) : AlertShare;

    public static readonly Fix64 SurprisedShare = Fix64.FromRatio(40, 100);
    public static readonly Fix64 AlertShare = Fix64.FromRatio(52, 100);
    /// <summary>With signal fires (COM-04 and a signal post within twenty tiles) a surprised settlement mobilizes 70% of the way to the alerted share: "response time -70%" (provisional reading, docs/MVP/29).</summary>
    public static readonly Fix64 SignalSurprisedShare = Fix64.FromRatio(484, 1000);
    /// <summary>Share of carried goods that reaches the home settlement (the other 20% is lost on the return journey).</summary>
    public static readonly Fix64 DeliveredLootShare = Fix64.FromRatio(8, 10);

    public static RaidOutcome Resolve(IReadOnlyList<Fighter> raiders, IReadOnlyList<Fighter> defenders, in Defenses defenses,
        bool raiderRanged, ulong seed, ulong stream, bool withdrawIfAlerted = false, bool preparedWithdrawal = false)
    {
        Pcg32 rng = Pcg32.ForStream(seed, stream, 1, 0);
        bool surprised = rng.NextFix01() < SurpriseChance(defenses);

        // Withdrawal is a response to an alerted ordinary settlement raid. A visibly warned party can still be
        // withdrawn if the surprise roll would otherwise catch the settlement unready. Keep the draw first so this
        // exception does not shift any deterministic random streams. A withdrawal has no combat rounds and therefore
        // receives the single structure-burning roll specified for that case.
        if (withdrawIfAlerted && (!surprised || preparedWithdrawal))
        {
            int withdrawalBurn = rng.NextBelow(2) == 0 ? 1 : 0;
            return new RaidOutcome
            {
                Success = true, Surprised = false, SurpriseRoll = surprised, Withdrew = true,
                Battle = new BattleResult { Winner = BattleWinner.Attacker, AttackerSurvivors = raiders.Count,
                    DefenderSurvivors = defenders.Count },
                LootCapacity = CarryPerRaider * raiders.Count * defenses.LootMultiplier(),
                StructuresBurned = withdrawalBurn,
            };
        }

        // Only the defenders who reach the fight count; picked by lot so no one is always the one at home.
        Fix64 share = MobilizedShare(surprised, defenses.SignalFires);
        var fighting = new List<Fighter>(defenders.Count);
        foreach (Fighter f in defenders)
            if (share >= Fix64.One || rng.NextFix01() < share) fighting.Add(f);

        var setup = new BattleSetup(Fix64.One, defenses.Multiplier(), surprised, RaiderBreak, DefenderBreak,
            MaxRounds, raiderRanged);
        BattleResult battle = Combat.Fight(raiders, fighting, setup, seed, stream ^ 0x5241494455UL);
        bool success = battle.Winner == BattleWinner.Attacker;

        int burned = 0;
        if (success)
            // Each round of the raid the raiders burn one flammable structure with even odds (13 §5.4).
            for (int round = 0; round < battle.Rounds; round++)
                if (rng.NextBelow(2) == 0) burned++;
        int carriers = battle.AttackerSurvivors;
        return new RaidOutcome
        {
            Success = success,
            Surprised = surprised,
            SurpriseRoll = surprised,
            Battle = battle,
            LootCapacity = success ? CarryPerRaider * carriers * defenses.LootMultiplier() : Fix64.Zero,
            StructuresBurned = Math.Min(burned, 3),
        };
    }

    /// <summary>
    /// Net value to the raider of an unprovoked raid, in rations (13 §11 F4): the loot, less a life at
    /// <paramref name="lifeValue"/> per raider dead, less the Relations and reputation cost of the raid.
    /// </summary>
    public static Fix64 NetValue(Fix64 successShare, Fix64 expectedLoot, Fix64 expectedRaiderDeaths, Fix64 lifeValue, Fix64 relationsCost)
        => successShare * expectedLoot - expectedRaiderDeaths * lifeValue - relationsCost;
}

/// <summary>
/// Capturing a settlement (docs/MVP/13 §8.2): a battle at the settlement; if its defenders break or die and the attacker
/// still has at least four fighters, the attacker holds it for one season (a camp or hamlet) or two (a village or
/// larger) and the settlement changes hands.
/// </summary>
public static class Captures
{
    public const int MinHolders = 4;

    public static BattleResult Assault(IReadOnlyList<Fighter> attackers, IReadOnlyList<Fighter> defenders, in Defenses defenses,
        bool childrenInside, ulong seed, ulong stream)
    {
        // E3 stone walls cannot be assaulted; callers use an investment/siege instead.
        if (!defenses.CanBeAssaulted()) return new BattleResult { Winner = BattleWinner.StandOff };
        var setup = new BattleSetup(Fix64.One, defenses.Multiplier(), DefendersSurprised: false,
            AttackerBreak: Fix64.FromRatio(4, 10), DefenderBreak: childrenInside ? Raids.DefenderBreakWithChildren : Fix64.FromRatio(4, 10),
            MaxRounds: Raids.MaxRounds, AttackerRangedFirst: false);
        return Combat.Fight(attackers, defenders, setup, seed, stream);
    }

    public static bool CanHold(BattleResult assault) => assault.Winner == BattleWinner.Attacker && assault.AttackerSurvivors >= MinHolders;

    /// <summary>Seasons the attacker must hold the settlement tile: one for a camp or hamlet, two for a village or larger.</summary>
    public static int OccupationSeasons(int population) => population <= 150 ? 1 : 2;
}

/// <summary>State and season step for a Bronze investment (docs/MVP/22 §7.4, 07d R5).</summary>
public readonly record struct SiegeState(Fix64 BesiegerStrength, Fix64 UnwalledDefenderStrength,
    Fix64 DefenderStrength, Fix64 StoresSeasons, int BesiegerFoodSeasons, int Season);

public enum SiegeResult : byte { Ongoing, Capitulated, Lifted, Sally }

public static class Sieges
{
    public static readonly Fix64 MinimumInvestmentRatio = Fix64.FromRatio(12, 10);
    public static readonly Fix64 WallDefenseMultiplier = Fix64.FromInt(3);
    public static readonly Fix64 RationNeed = Fix64.FromRatio(75, 100);
    public static readonly Fix64 LowStoresCapitulationChance = Fix64.FromRatio(35, 100);
    public static readonly Fix64 EmptyStoresCapitulationChance = Fix64.FromRatio(70, 100);
    public static readonly Fix64 DesertionPerUnsuppliedSeason = Fix64.FromRatio(10, 100);
    public static readonly int SupplyReachTiles = 8;
    /// <summary>Fief siege supply reach in walking tiles (docs/MVP/37 §7): rival towns sit 9 tiles apart in most land pairs, one more than the Iron reach of 8.</summary>
    public const int FiefSupplyReachTiles = 10;
    public static int SupplyReach(bool fief) => fief ? FiefSupplyReachTiles : SupplyReachTiles;

    /// <summary>Crew an engine needs (docs/MVP/26 §3.2), drawn from the host's members.</summary>
    public const int CrewPerEngine = 4;
    /// <summary>The share of otherwise-successful raids that get across a built frontier segment (DEF-07: raid success x0.3).</summary>
    public static readonly Fix64 FrontierRaidSuccess = Fix64.FromRatio(3, 10);
    /// <summary>Engines one host can bring (provisional): a siege train, not an arsenal.</summary>
    public const int MaxEngines = 3;
    /// <summary>Maximum cannons carried by one siege host (draft WP-E5-8 fit hypothesis).</summary>
    public const int MaxCannons = 3;
    /// <summary>A powder-backed cannon contributes twice one engine's wall damage (draft WP-E5-8 fit hypothesis).</summary>
    public static readonly Fix64 CannonWallDamage = Fix64.FromInt(2);
    /// <summary>Draft WP-E5-8 per-adult, per-siege-turn crew attrition chance.</summary>
    public static readonly Fix64 BaseSiegeCrewAttrition = Fix64.FromRatio(1, 100);
    /// <summary>DEF-09 relative increase to siege-crew attrition against a garrisoned concentric castle.</summary>
    public static readonly Fix64 ConcentricCrewAttritionMultiplier = Fix64.FromRatio(125, 100);
    /// <summary>Seasons an engine lasts in the field before it is spent (G-ENGINE durability, 12 seasons).</summary>
    public const int EngineSeasons = 12;
    /// <summary>Share of an intact 3.0 wall one running engine reduces each season (provisional): two seasons for a lone engine against a bare wall, calibrated to the x0.4 intention.</summary>
    public static readonly Fix64 BreachPerEngine = Fix64.FromRatio(1, 2);

    /// <summary>Seeded per-person WP-E5 crew attrition roll, independent of member iteration order.</summary>
    public static bool RollCrewAttrition(ulong seed, int settlement, int season, long figureId, bool def09Concentric)
    {
        ulong entity = unchecked(((ulong)(uint)settlement << 32) ^ (ulong)figureId);
        Pcg32 rng = Pcg32.ForStream(seed, Hash64.OfString("politics.siege.crew-attrition"), entity, season);
        int threshold = (BaseSiegeCrewAttrition * (def09Concentric ? ConcentricCrewAttritionMultiplier : Fix64.One) * Fix64.FromInt(10_000)).FloorToInt();
        return rng.NextBelow(10_000) < (uint)threshold;
    }

    /// <summary>
    /// The wall's integrity after a season of engine fire (WAR-09): each running engine takes <see cref="BreachPerEngine"/> of an intact wall, scaled down by a stronger
    /// wall (a gatehouse's 4.5 against 3.0 makes the same engines take half again as long). Never below zero; zero is a breach.
    /// </summary>
    public static Fix64 Batter(Fix64 integrity, Fix64 runningEngines, Fix64 wallMultiplier)
    {
        if (runningEngines <= Fix64.Zero) return integrity;
        Fix64 scale = wallMultiplier > Fix64.Zero ? Fix64.FromInt(3) / wallMultiplier : Fix64.One;
        Fix64 left = integrity - BreachPerEngine * runningEngines * scale;
        // A thirds-of-a-wall step leaves a rounding crumb that is not a standing wall: anything under a millionth is a breach.
        return left <= Fix64.FromRaw(4295) ? Fix64.Zero : left;
    }

    public static Fix64 Batter(Fix64 integrity, int runningEngines, Fix64 wallMultiplier)
        => Batter(integrity, Fix64.FromInt(runningEngines), wallMultiplier);

    /// <summary>Investment requires a host at least 1.2× the settlement's unwalled field strength.</summary>
    public static bool CanInvest(Fix64 besieger, Fix64 unwalledDefenders)
        => besieger >= unwalledDefenders * MinimumInvestmentRatio;

    /// <summary>
    /// Advance one season. The settlement rations at 75% of need; supplied besiegers retain strength, while an unsupplied
    /// host has one season of food then loses 10% each season. Return values distinguish a relief, sally, or capitulation.
    /// </summary>
    public static SiegeResult Advance(ref SiegeState state, bool supplied, ulong seed, ulong stream, ulong settlement = 0)
    {
        state = state with { Season = state.Season + 1, StoresSeasons = Fix64.Max(Fix64.Zero, state.StoresSeasons - RationNeed) };
        Fix64 besieger = state.BesiegerStrength;
        int food = state.BesiegerFoodSeasons;
        if (!supplied && food <= 0) besieger *= Fix64.One - DesertionPerUnsuppliedSeason;
        else if (!supplied) food--;

        state = state with { BesiegerStrength = besieger, BesiegerFoodSeasons = food };
        if (besieger < state.UnwalledDefenderStrength * Fix64.FromRatio(11, 10) * MinimumInvestmentRatio) return SiegeResult.Lifted;
        if (Fix64.FromRatio(11, 10) * state.UnwalledDefenderStrength > Fix64.FromRatio(8, 10) * besieger)
            return SiegeResult.Sally;

        Fix64 chance = state.StoresSeasons.Raw == 0 ? EmptyStoresCapitulationChance
            : state.StoresSeasons < Fix64.One ? LowStoresCapitulationChance : Fix64.Zero;
        if (chance.Raw > 0)
        {
            Pcg32 rng = Pcg32.ForStream(seed, stream, settlement, state.Season);
            if (rng.NextFix01() < chance) return SiegeResult.Capitulated;
        }
        return SiegeResult.Ongoing;
    }
}
