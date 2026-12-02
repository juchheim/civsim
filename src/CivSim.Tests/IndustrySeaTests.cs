using System;
using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Steamships, coaling stations and trawlers (SEA-14, SEA-18, HNT-13; M14 WP-E7-6 slice 3, docs/MVP/41 §5.2). Industry only.</summary>
public sealed class IndustrySeaTests
{
    private const ulong Seed = 20261019;
    private static readonly Lazy<CivSim.Sim.Content.ContentPack> Pack = new(() => TestPack.WithNumeric("KEY-6", "SEA-07", "HNT-12"));
    private static readonly EconomyArchetype[] Balanced =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };

    private static BronzeFixture Port(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, new[] { "MET-08", "NRG-03", "MIN-04", "MIN-09", "SEA-14" }.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureSetIronWork(0, "harbor", 1);
        return f;
    }

    // ---- coaling points ---------------------------------------------------------------------------------

    [Fact]
    public void A_home_harbor_with_a_season_of_coal_is_a_coaling_point_and_a_colony_needs_a_station()
    {
        BronzeFixture f = Port();
        Assert.False(f.Economy.FixtureCoalingPoint(0), "no coal in the bunker");
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(10));
        Assert.True(f.Economy.FixtureCoalingPoint(0));
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(-9));
        Assert.False(f.Economy.FixtureCoalingPoint(0), "less than a season's burn");

        BronzeFixture noHarbor = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, new[] { "MET-08", "NRG-03", "MIN-04", "MIN-09", "SEA-14" });
        noHarbor.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(10));
        Assert.False(noHarbor.Economy.FixtureCoalingPoint(0), "ships need a harbor");

        BronzeFixture colony = Port("SEA-18", "TER-11");
        colony.Economy.FixtureTreatTownsAsColonies = true;
        colony.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(10));
        Assert.False(colony.Economy.FixtureCoalingPoint(0), "a colony's harbor alone is not in steam range");
        colony.Economy.FixtureSetIronWork(0, "coaling_station", 1);
        Assert.True(colony.Economy.FixtureCoalingPoint(0), "its coaling station brings it in");

        BronzeFixture unlearned = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, new[] { "MET-08", "NRG-03", "MIN-04", "MIN-09" });
        unlearned.Economy.FixtureSetIronWork(0, "harbor", 1);
        unlearned.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(10));
        Assert.False(unlearned.Economy.FixtureCoalingPoint(0), "SEA-14");
        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 100, new[] { "SEA-14" });
        Assert.False(disc.Economy.FixtureCoalingPoint(0), "Discovery has no steamships");
    }

    [Fact]
    public void A_coaling_point_burns_two_litres_a_season_and_stops_being_one_when_the_bunker_runs_low()
    {
        BronzeFixture f = Port();
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(5));
        f.Economy.FixtureBurnSteamBase(0);
        Assert.Equal(Fix64.FromInt(3), f.Economy.CoalStock(0));
        f.Economy.FixtureBurnSteamBase(0);
        Assert.Equal(Fix64.One, f.Economy.CoalStock(0));
        Assert.False(f.Economy.FixtureCoalingPoint(0), "less than a season's burn: the ships are out of steam range");
        f.Economy.FixtureBurnSteamBase(0);                     // nothing is burned below a season's worth
        Assert.Equal(Fix64.One, f.Economy.CoalStock(0));
    }

    [Fact]
    public void The_coaling_station_gate_needs_SEA18_a_harbor_or_colony_and_is_wanted_only_at_a_colony()
    {
        BronzeFixture f = Port("SEA-18", "TER-11");
        Assert.True(f.Economy.FixtureIronGateOpen(0, "coaling_station", includeAppetite: false));
        Assert.False(f.Economy.FixtureIronGateOpen(0, "coaling_station", includeAppetite: true), "a home harbor needs no bunker of its own");
        f.Economy.FixtureTreatTownsAsColonies = true;
        Assert.True(f.Economy.FixtureIronGateOpen(0, "coaling_station", includeAppetite: true));
        f.Economy.FixtureSetIronWork(0, "coaling_station", 1);
        Assert.False(f.Economy.FixtureIronGateOpen(0, "coaling_station", includeAppetite: false), "one to a town");

        Assert.False(Port().Economy.FixtureIronGateOpen(0, "coaling_station", includeAppetite: false), "SEA-18");
        BronzeFixture inland = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 100, new[] { "SEA-14", "SEA-18" });
        inland.Economy.FixtureSetTier(0, 1);
        Assert.False(inland.Economy.FixtureIronGateOpen(0, "coaling_station", includeAppetite: false), "no harbor, no colony");
        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 100, new[] { "SEA-14", "SEA-18" });
        Assert.False(disc.Economy.FixtureIronGateOpen(0, "coaling_station", includeAppetite: false));
    }

    // ---- steam routes: speed and loss -------------------------------------------------------------------------

    [Fact]
    public void A_route_between_two_coaling_points_is_a_steam_route_and_loses_half_as_many_ships()
    {
        MatchModel match = Match(ChapterRules.Industry);
        (int civ, int a, int b) = TwoTowns(match);
        LivingEconomyModel eco = match.Economy;
        eco.FixtureComplete(civ, new[] { "SEA-14" });
        int tileA = eco.FixtureSiteTile(a), tileB = eco.FixtureSiteTile(b);
        Assert.False(match.Politics.FixtureSteamRoute(civ, tileA, tileB), "no bunkers yet");
        foreach (int s in new[] { a, b }) { eco.FixtureSetIronWork(s, "harbor", 1); eco.FixtureAddDiscoveryGood(s, "G-COAL", Fix64.FromInt(10)); }
        Assert.True(match.Politics.FixtureSteamRoute(civ, tileA, tileB));
        Assert.Equal(60, match.Politics.FixtureSteamRisk(civ, tileA, tileB, 120));
        Assert.Equal(0, match.Politics.FixtureSteamRisk(civ, tileA, tileB, 0));

        eco.FixtureAddDiscoveryGood(b, "G-COAL", Fix64.FromInt(-10));                    // one end runs out of coal: out of steam range, the old loss
        Assert.False(match.Politics.FixtureSteamRoute(civ, tileA, tileB));
        Assert.Equal(120, match.Politics.FixtureSteamRisk(civ, tileA, tileB, 120));

        MatchModel disc = Match(ChapterRules.Discovery);
        (int dc, int da, int db) = TwoTowns(disc);
        disc.Economy.FixtureComplete(dc, new[] { "SEA-14" });
        Assert.False(disc.Politics.FixtureSteamRoute(dc, disc.Economy.FixtureSiteTile(da), disc.Economy.FixtureSiteTile(db)), "Discovery has no steamships");
    }

    // ---- trawlers -------------------------------------------------------------------------------------------

    [Fact]
    public void A_trawler_fleet_fishes_the_banks_three_times_as_fast_as_the_E6_fleet_and_only_in_Industry()
    {
        (MatchModel match, SimRunner runner, int s, int tile) = Coast(ChapterRules.Industry);
        LivingEconomyModel eco = match.Economy;
        int civ = eco.SettlementLite(s).Civilization;
        Grant(runner, match, civ, "KEY-5", "KEY-6", "SEA-07", "HNT-12");
        eco.FixtureBuildIronStructure(s, "harbor");
        Assert.Equal(Fix64.FromInt(3), eco.FixtureFishTileRate(s, tile, Fix64.One));          // the E6 fleet
        eco.FixtureComplete(civ, new[] { "HNT-13" });
        Assert.Equal(Fix64.FromInt(9), eco.FixtureFishTileRate(s, tile, Fix64.One));          // trawlers: x3 on top

        (MatchModel disc, SimRunner dr, int ds, int dt) = Coast(ChapterRules.Discovery);
        int dciv = disc.Economy.SettlementLite(ds).Civilization;
        Grant(dr, disc, dciv, "KEY-5", "KEY-6", "SEA-07", "HNT-12");
        disc.Economy.FixtureBuildIronStructure(ds, "harbor");
        disc.Economy.FixtureComplete(dciv, new[] { "HNT-13" });
        Assert.Equal(Fix64.FromInt(3), disc.Economy.FixtureFishTileRate(ds, dt, Fix64.One));   // Discovery ignores HNT-13
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    private static MatchModel Match(ChapterRules rules)
    {
        const ulong seed = 4242;
        var seats = new[] { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        var controls = seats.Select(a => CivSim.Sim.Ai.CivControl.Ai(CivSim.Sim.Ai.Difficulty.Warlord, a)).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), seats, controls, rules: rules);
        var runner = new SimRunner(match);
        for (int i = 0; i < 80; i++)
        {
            runner.Advance(ResearchSystem.SeasonTicks);
            LivingEconomyModel eco = match.Economy;
            for (int c = 0; c < 4; c++)
            {
                int count = 0;
                for (int s = 0; s < eco.SettlementCount; s++) if (eco.SettlementLite(s).Civilization == c && !match.Politics.IsFreeFolk(s)) count++;
                if (count >= 2) return match;
            }
        }
        Assert.Fail("a civilization with two towns by season 80");
        return match;
    }

    private static (int Civ, int A, int B) TwoTowns(MatchModel match)
    {
        LivingEconomyModel eco = match.Economy;
        for (int c = 0; c < 4; c++)
        {
            int first = -1;
            for (int s = 0; s < eco.SettlementCount; s++)
            {
                if (eco.SettlementLite(s).Civilization != c || match.Politics.IsFreeFolk(s)) continue;
                if (first < 0) first = s; else return (c, first, s);
            }
        }
        Assert.Fail("two towns of one civilization");
        return default;
    }

    private static (MatchModel Match, SimRunner Runner, int Settlement, int Tile) Coast(ChapterRules rules)
    {
        GeneratedWorld world = WorldGenerator.Generate(20261024);
        MatchModel match = MatchModel.Create(20261024, Pack.Value, world, Balanced, default, rules: rules);
        (int site, int water) = match.Economy.FixtureFindFleetSite();
        Assert.True(site >= 0, "a coast with open water two or three tiles out");
        match.Economy.FixtureMoveSite(0, site);
        return (match, new SimRunner(match), 0, water);
    }

    private static void Grant(SimRunner runner, MatchModel match, int civ, params string[] projects)
    {
        foreach (string project in projects)
        {
            runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject, match.Research.Catalog.IndexOf(project), 0, 0));
            runner.Advance(2);
        }
    }
}
