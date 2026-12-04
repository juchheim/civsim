using System;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;

namespace CivSim.Sim.Economy;

/// <summary>
/// Boom and bust, and terraced housing (WP-E7-7 slice 3, docs/MVP/41 §5.3). TRD-12 doubles the build speed of factories (typed <c>factory_build_speed</c>) and gives each civilization a seeded
/// yearly cycle: one bust year in five, in which factory coverage runs at four fifths and no new factory starts. The roll is a pure function of the seed, the civilization and the year,
/// so nothing is stored and a replay busts in the same years. BLD-18's terrace block raises the housing cap of a Town or City by a third of its size again (x1.3) and, until the town has
/// waterworks or sewers, adds a fifth to its endemic disease. Industry only.
/// </summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>One year in five is a bust (200 permille), and a bust runs the factories at this share (provisional, from docs/MVP/41 §5.3).</summary>
    private const int BustPermille = 200;
    private static readonly Fix64 BustCoverage = Fix64.FromRatio(8, 10);
    private static readonly ulong BustStream = Hash64.OfString("economy.bust");

    /// <summary>Housing a terrace block adds (x1.3) and the crowding disease it brings without clean water (x1.2).</summary>
    private static readonly Fix64 TerraceHousing = Fix64.FromRatio(13, 10), TerraceFever = Fix64.FromRatio(12, 10);

    /// <summary>The year number a roll reads: four seasons to a year.</summary>
    private int CurrentYear => FixtureYearOverride ?? checked((int)(_seasonsCompleted / 4));

    /// <summary>Tests only: read the boom-and-bust roll for this year instead of the clock's.</summary>
    internal int? FixtureYearOverride { get; set; }

    /// <summary>Whether this is a bust year for the civilization: TRD-12 learned, and the seeded roll for (civilization, year) lands under one in five.</summary>
    private bool BustYear(int civ) => BustYearAt(civ, CurrentYear);

    private bool BustYearAt(int civ, int year)
    {
        if (!IndustryChain || !Done(civ, "TRD-12")) return false;
        int chance = BustPermille;
        // TRD-13 stabilizes the existing seeded cycle; keep the same stream and yearly draw so the effect changes only
        // the bust threshold and remains deterministic across Modern replays.
        if (ModernChain && Done(civ, "TRD-13")) chance = chance * 2 / 5;
        return Pcg32.ForStream(_seed, BustStream, (ulong)civ, year).NextBelow(1000) < (uint)chance;
    }

    private int TerraceBlockCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.TerraceBlock) : 0;

    /// <summary>x1.3 on the housing cap of a Town or City with a terrace block (BLD-18); 1 elsewhere.</summary>
    private Fix64 TerraceHousingFactor(SettlementState s)
        => TerraceBlockCount(s) > 0 && Done(s.Civilization, "BLD-18") && s.Civic is { Tier: >= 1 } ? TerraceHousing : Fix64.One;

    /// <summary>x1.2 on the endemic hazard of a terraced town without clean water (BLD-18); 1 elsewhere.</summary>
    private Fix64 TerraceFeverFactor(int settlementId)
    {
        if (!IndustryChain || (uint)settlementId >= (uint)_settlements.Count) return Fix64.One;
        SettlementState s = _settlements[settlementId];
        return TerraceBlockCount(s) > 0 && Done(s.Civilization, "BLD-18") && !CleanWaterIn(s) ? TerraceFever : Fix64.One;
    }

    /// <summary>The coke a batch of distilled coal also makes (the registry's second output: 3 coal give 0.4 tar and 2 coke).</summary>
    private static readonly Fix64 DistilledCokePerBatch = Fix64.FromInt(2);

    private int GasworksCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.Gasworks) : 0;

    /// <summary>
    /// FIR-13's lit city: a City with a gasworks and coal to burn works its craft 10% better on the long winter nights (typed <c>city_night_output</c>; the sim has no day, so night is
    /// the winter season). Exactly 1 anywhere else. The city Insight half of the row is left to the research side.
    /// </summary>
    private Fix64 GasLightFactor(SettlementState s, CompiledRecipe r)
    {
        if (r.Def.Order < CraftOrder || s.Civic is not { Tier: >= 2 } || GasworksCount(s) == 0 || (_tick / SeasonTicks) % 4 != 3) return Fix64.One;
        if (Stock(s, DiscoverySlot(DiscoveryGood.Coal)) <= Fix64.Zero) return Fix64.One;
        return Fix64.Max(Fix64.One, Modifier(s.Civilization, "city_night_output"));
    }

    // ---- fixtures ---------------------------------------------------------------------------------------

    internal Fix64 FixtureGasLight(int settlementIndex, string recipeId) => GasLightFactor(_settlements[settlementIndex], FixtureRecipeById(recipeId));
    internal bool FixtureBustYearAt(int civ, int year) => BustYearAt(civ, year);
    internal bool FixtureBustYear(int civ) => BustYear(civ);
    internal Fix64 FixtureTerraceHousingFactor(int settlementIndex) => TerraceHousingFactor(_settlements[settlementIndex]);
    internal Fix64 FixtureTerraceFeverFactor(int settlementIndex) => TerraceFeverFactor(settlementIndex);
}
