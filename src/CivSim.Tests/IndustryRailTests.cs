using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;

namespace CivSim.Tests;

/// <summary>The railway (TRN-12; M14 WP-E7-6 slice 1, docs/MVP/41 §5.2): a link to the capital paid in rails, fed with coal, five times faster for people, twenty times cheaper to haul along, cut by a foreign tile. Industry only.</summary>
public class IndustryRailTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "TRN-07", "TRN-12" };

    private static BronzeFixture Line(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureSetIronWork(0, "railway", 1);
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        return f;
    }

    [Fact]
    public void A_running_line_cuts_the_walk_to_a_fifth_hauls_twenty_times_cheaper_and_beats_the_road_and_the_canal()
    {
        BronzeFixture f = Line();
        Assert.True(f.Economy.FixtureRailRunning(0));
        Assert.Equal(4, f.Economy.FixtureRoadAdjustedWalk(0, 20));                    // a fifth, rounded up
        Assert.Equal(1, f.Economy.FixtureRoadAdjustedWalk(0, 1));
        Assert.Equal(Fix64.FromInt(20), f.Economy.FixtureRailHaulDivisor(0, Fix64.One));
        Assert.Equal(Fix64.FromInt(20), f.Economy.FixtureRailHaulDivisor(0, Fix64.FromInt(10)));  // replaces the canal's x10, does not stack

        // With a road as well the faster of the two serves: the line.
        f.Economy.FixtureSetIronWork(0, "road", 1);
        Assert.Equal(4, f.Economy.FixtureRoadAdjustedWalk(0, 20));
    }

    [Fact]
    public void A_line_with_no_coal_for_its_trains_without_TRN12_or_in_Discovery_does_nothing()
    {
        BronzeFixture dry = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, Kit);
        dry.Economy.FixtureSetTier(0, 1);
        dry.Economy.FixtureSetIronWork(0, "railway", 1);
        Assert.False(dry.Economy.FixtureRailRunning(0));
        Assert.Equal(20, dry.Economy.FixtureRoadAdjustedWalk(0, 20));
        Assert.Equal(Fix64.One, dry.Economy.FixtureRailHaulDivisor(0, Fix64.One));

        BronzeFixture unlearned = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, new[] { "MET-08", "NRG-03", "MIN-04", "MIN-09", "TRN-07" });
        unlearned.Economy.FixtureSetTier(0, 1);
        unlearned.Economy.FixtureSetIronWork(0, "railway", 1);
        unlearned.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        Assert.False(unlearned.Economy.FixtureRailRunning(0));

        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 100, Kit);
        disc.Economy.FixtureSetTier(0, 1);
        disc.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(50));
        Assert.False(disc.Economy.FixtureRailRunning(0));
        Assert.Equal(20, disc.Economy.FixtureRoadAdjustedWalk(0, 20));
    }

    [Fact]
    public void A_standing_line_burns_a_tenth_of_a_litre_a_tile_each_season_and_idles_when_the_coal_is_gone()
    {
        BronzeFixture f = Line();
        int tiles = f.Economy.FixtureRailTiles(0);
        Fix64 before = f.Economy.CoalStock(0);
        f.RunSeasons(1);
        Fix64 burned = before - f.Economy.CoalStock(0);
        Assert.True(Fix64.Abs(burned - Fix64.FromRatio(1, 10) * tiles) < Fix64.FromRatio(1, 1000), $"burned {burned} for {tiles} tile(s)");

        // Take the coal away: the line idles and burns nothing.
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", -f.Economy.CoalStock(0));
        Assert.False(f.Economy.FixtureRailRunning(0));
    }

    [Fact]
    public void A_line_is_built_to_a_real_capital_with_rails_in_store_and_the_rails_are_spent_on_completion()
    {
        MatchModel match = TownMatch(out int civ, out int town, out int capital);
        Assert.NotEqual(capital, town);
        match.Economy.FixtureComplete(civ, new[] { "TRN-12" });
        match.Economy.FixtureSetIronWork(town, "bridge", 1);                   // a river on the line is bridged
        int tiles = match.Economy.FixtureRailTiles(town);
        Assert.True(tiles >= 1);

        Assert.False(match.Economy.FixtureIronGateOpen(town, "railway", includeAppetite: false), "no rails in store");
        Assert.Equal(CivSim.Sim.Economy.BuildWhy.NeedsRails, match.Economy.FixtureIronGate(town, "railway", false).Why);
        match.Economy.FixtureSetGoodStock(town, "G-RAIL", Fix64.FromInt(tiles + 5));
        var gate = match.Economy.FixtureIronGate(town, "railway", false);
        Assert.True(gate.Open, gate.ToString());
        match.Economy.FixtureCompleteIron(town, "railway");
        Assert.True(Fix64.Abs(match.Economy.FixtureIndustryGood(town, "G-RAIL") - Fix64.FromInt(5)) < Fix64.FromRatio(1, 1000), "a rail a tile spent");
        Assert.False(match.Economy.FixtureIronGateOpen(town, "railway", includeAppetite: false), "one line to a town");

        // Without TRN-12 nothing is built.
        MatchModel other = TownMatch(out int c2, out int t2, out _);
        other.Economy.FixtureSetGoodStock(t2, "G-RAIL", Fix64.FromInt(50));
        Assert.False(other.Economy.FixtureIronGateOpen(t2, "railway", includeAppetite: false), "TRN-12");
        Assert.Equal(c2, other.Economy.FixtureCivOf(t2));
    }

    [Fact]
    public void A_foreign_tile_on_the_line_cuts_it()
    {
        MatchModel match = TownMatch(out int civ, out int town, out int capital);
        match.Economy.FixtureComplete(civ, new[] { "TRN-12" });
        match.Economy.FixtureSetIronWork(town, "railway", 1);
        match.Economy.FixtureAddDiscoveryGood(town, "G-COAL", Fix64.FromInt(50));
        match.Economy.TileOwnership = new Owners(-1);
        bool linked = match.Economy.FixtureRailRunning(town);
        match.Economy.TileOwnership = new Owners((civ + 1) % 4);                   // every tile belongs to a rival
        Assert.False(match.Economy.FixtureRailRunning(town));
        Assert.True(match.Economy.FixtureRailCut(town));
        match.Economy.TileOwnership = new Owners(-1);
        Assert.False(match.Economy.FixtureRailCut(town));
        _ = linked; _ = capital;
    }

    private sealed class Owners : CivSim.Sim.Economy.ITileOwnership
    {
        private readonly int _owner;
        public Owners(int owner) => _owner = owner;
        public int OwnerOf(int tile) => _owner;
    }

    /// <summary>An Industry match run until some civilization holds a capital and at least one other town; returns the civilization and both settlements.</summary>
    private static MatchModel TownMatch(out int civ, out int town, out int capital)
    {
        const ulong seed = 4242;
        var seats = new[] { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        var controls = seats.Select(a => CivSim.Sim.Ai.CivControl.Ai(CivSim.Sim.Ai.Difficulty.Warlord, a)).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, CivSim.Sim.World.WorldGenerator.Generate(seed), seats, controls, rules: ChapterRules.Industry);
        var runner = new SimRunner(match);
        for (long t = 0; t < 80; t++)
        {
            runner.Advance(ResearchSystem.SeasonTicks);
            if (Pair(match, out civ, out town, out capital)) return match;
        }
        Assert.True(Pair(match, out civ, out town, out capital), "a civilization with two towns by season 60");
        return match;
    }

    private static bool Pair(MatchModel match, out int civ, out int town, out int capital)
    {
        civ = town = capital = -1;
        LivingEconomyModel eco = match.Economy;
        for (int c = 0; c < 4; c++)
        {
            int cap = eco.FixtureCapitalOf(c);
            if (cap < 0) continue;
            for (int s = 0; s < eco.SettlementCount; s++)
            {
                if (s == cap || eco.SettlementLite(s).Civilization != c || match.Politics.IsFreeFolk(s) || !eco.FixtureRailSite(s)) continue;
                civ = c; town = s; capital = cap;
                return true;
            }
        }
        return false;
    }
}
