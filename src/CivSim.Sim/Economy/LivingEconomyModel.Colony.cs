using System;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;

namespace CivSim.Sim.Economy;

/// <summary>
/// Overseas colonies (TER-11, docs/MVP/38 §5.2, M13 WP-E6-6 slice 2). A colony is a member settlement the capital cannot reach on foot (it lies across water),
/// of a civilization that has TER-11, in the Discovery chapter. It pays the ordinary distance Overreach strain and a share of it again for the sea, a blockade
/// of its harbor strains it further, and while its Cohesion is low it rolls once a year for independence from a seeded stream (replay-stable, never by score).
/// Nothing is stored: the roll is recomputed from its key. Outside Discovery every method here answers "no colony".
/// </summary>
public sealed partial class LivingEconomyModel
{
    /// <summary>A colony pays this share of its ordinary Overreach strain again, for the sea (provisional).</summary>
    private static readonly Fix64 ColonyStrainShare = Fix64.Half;
    /// <summary>A colony whose harbor is blockaded loses this many Cohesion points of target (provisional).</summary>
    private const int ColonyBlockadeStrain = 10;
    /// <summary>A colony rolls for independence at a year end while its Cohesion is below this (provisional).</summary>
    private const int ColonyIndependenceBelow = 45;
    /// <summary>Yearly independence odds in permille, and the extra when the colony is cut off by a blockade (provisional).</summary>
    private const int ColonyIndependencePermille = 60, ColonyCutOffPermille = 60;

    private static readonly ulong ColonyStream = Hash64.OfString("economy.colony");

    /// <summary>Whether this settlement is an overseas colony of its civilization (TER-11, Discovery only).</summary>
    private bool IsColony(SettlementState s)
    {
        if (!DiscoveryChain || s.Civic is { Seceded: true } || !Done(s.Civilization, "TER-11")) return false;
        int capital = CapitalOf(s.Civilization);
        if (FixtureTreatTownsAsColonies) return true;
        if (capital < 0 || capital == s.Id) return false;
        int site = _settlements[capital].SiteTile;
        int[] cost = _walkFrom[site] ??= WalkingCosts(site);
        return cost[s.SiteTile] == int.MaxValue;
    }

    /// <summary>The extra Cohesion strain a colony carries: a share of its Overreach for the sea, and a blockade's.</summary>
    private Fix64 ColonyStrain(SettlementState s, Fix64 overreach)
    {
        if (!IsColony(s)) return Fix64.Zero;
        Fix64 strain = overreach * ColonyStrainShare * (IndustryChain && CableRunning(s) ? Fix64.Half : Fix64.One); // COM-19: a cabled colony strains half as much for the sea
        if (IndustryChain) strain *= Modifier(s.Civilization, "colony_sea_strain"); // TER-16: a governed colony strains half as much again
        if (SiteAdvisor?.CutOffBySea(s.Id) == true) strain += Fix64.FromInt(ColonyBlockadeStrain);
        return strain;
    }

    /// <summary>A year-end independence roll for a colony in low Cohesion; true when it leaves.</summary>
    private bool ColonyBreaksAway(SettlementState s, int cohesion, int season)
    {
        if (cohesion >= ColonyIndependenceBelow || !IsColony(s)) return false;
        int odds = ColonyIndependencePermille + (SiteAdvisor?.CutOffBySea(s.Id) == true ? ColonyCutOffPermille : 0);
        if (IndustryChain && Done(s.Civilization, "TER-16")) odds = GovernedColonyOdds(s, odds);
        if (IndustryChain) odds = (Fix64.FromInt(odds) * Fix64.Min(Fix64.One, Modifier(s.Civilization, "secession_roll"))).FloorToInt(); // GOV-13
        Pcg32 roll = Pcg32.ForStream(_seed, ColonyStream, (ulong)s.Id, season);
        return roll.NextBelow(1000) < (uint)odds;
    }

    /// <summary>A governed colony (TER-16) is steadier when small and restless when large: 20 permille plus a fifth of a permille per head up to 140, a third of that when cabled, plus a blockade's.</summary>
    private int GovernedColonyOdds(SettlementState s, int ungoverned)
    {
        int odds = Math.Min(GovernedOddsCap, GovernedOddsBase + Population(s.Id) / GovernedOddsHeads);
        if (CableRunning(s)) odds /= 3;
        return odds + (ungoverned - ColonyIndependencePermille);
    }

    private const int GovernedOddsBase = 20, GovernedOddsCap = 140, GovernedOddsHeads = 5;
    /// <summary>The share of a governed colony's grain that goes home to the mother city each season under TER-16: a tenth, and only from a full granary.</summary>
    private static readonly Fix64 ColonyStapleShare = Fix64.FromRatio(1, 10);
    /// <summary>A colony sends grain home only while its food stores cover this many seasons of its own need.</summary>
    private const int ColonyStapleKeepSeasons = 4;

    /// <summary>
    /// Season step (TER-16, Industry): a governed, fed colony sends a tenth of its grain to the capital. Nothing is made or lost (the same units leave one store and
    /// enter the other); a colony that is not well stocked, is blockaded or is the capital itself sends nothing.
    /// </summary>
    private void SendColonyStaple(SettlementState s)
    {
        if (!IsColony(s) || !Done(s.Civilization, "TER-16")) return;
        int capital = CapitalOf(s.Civilization);
        if (capital < 0 || capital == s.Id || SiteAdvisor?.CutOffBySea(s.Id) == true) return;
        if (FoodStores(s) < FoodNeed(s, false) * ColonyStapleKeepSeasons) return;
        Fix64 send = s.Stores[(int)Good.Grain] * ColonyStapleShare;
        if (send <= Fix64.Zero) return;
        s.Stores[(int)Good.Grain] -= send;
        _settlements[capital].Stores[(int)Good.Grain] += send;
    }

    internal Fix64 FixtureGrain(int settlement) => _settlements[settlement].Stores[(int)Good.Grain];
    internal void FixtureSetGrain(int settlement, Fix64 amount) => _settlements[settlement].Stores[(int)Good.Grain] = amount;

    internal bool CivHasProject(int civ, string id) => (uint)civ < (uint)_completedProjects.Length && HasProject(civ, id);
    internal Fix64 FixtureColonyStrain(int settlement, Fix64 overreach) => ColonyStrain(_settlements[settlement], overreach);
    internal int FixtureGovernedOdds(int settlement) => GovernedColonyOdds(_settlements[settlement], ColonyIndependencePermille);
    internal void FixtureSendColonyStaple(int settlement) => SendColonyStaple(_settlements[settlement]);

    /// <summary>Whether a settlement is an overseas colony of its civilization right now (a founding Moment and the colony states read this).</summary>
    public bool IsOverseasColony(int settlementIndex) => (uint)settlementIndex < (uint)_settlements.Count && IsColony(_settlements[settlementIndex]);

    /// <summary>How many settlements are overseas colonies of their civilization (TER-11; a harness readout).</summary>
    public int ColonyCount()
    {
        int n = 0;
        foreach (SettlementState s in _settlements) if (IsColony(s)) n++;
        return n;
    }

    /// <summary>Tests only: every member town but the capital counts as an overseas colony (a real colony needs a world with a sea between two lands).</summary>
    internal bool FixtureTreatTownsAsColonies { get; set; }

    internal bool FixtureIsColony(int settlement) => IsColony(_settlements[settlement]);

    /// <summary>Tests only: the settlement secedes now, as a year-end roll would have made it.</summary>
    internal void FixtureSecede(int settlement) { SettlementState s = _settlements[settlement]; Secede(s, EnsureCivic(s)); }

    internal bool FixtureColonyBreaksAway(int settlement, int cohesion, int season) => ColonyBreaksAway(_settlements[settlement], cohesion, season);
}
