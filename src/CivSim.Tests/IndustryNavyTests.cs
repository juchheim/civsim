using System;
using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Coastal batteries and ironclads (DEF-11, SEA-17) (M14 WP-E7-10 slice 2, docs/MVP/41 §5.7; e7_combat_oracle Part 2): a manned battery shuts a harbor to unarmored fleets, and only a fleet of ironclads opens it. Industry only.</summary>
public sealed class IndustryNavyTests
{
    private const ulong Seed = 20261024;
    private static readonly Lazy<CivSim.Sim.Content.ContentPack> Pack = new(() => TestPack.WithNumeric(
        "KEY-4", "KEY-6", "TRD-06", "WAY-06", "TRD-07", "HUS-09", "SEA-07", "SEA-09", "WAR-07", "SEA-11", "SEA-12", "SEA-13"));
    private static readonly Lazy<GeneratedWorld> World = new(() => WorldGenerator.Generate(Seed));
    private static readonly EconomyArchetype[] Balanced =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };

    private static int Settlement(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount).First(s => match.Economy.SettlementLite(s).Civilization == civ && !match.Politics.IsFreeFolk(s));

    private static void Grant(MatchModel match, SimRunner runner, int civ, params string[] projects)
    {
        foreach (string project in projects)
            runner.Submit(new Command(runner.Tick, (byte)civ, CommandKind.CompleteProject, match.Research.Catalog.IndexOf(project), 0, 0));
        runner.Advance(1);
    }

    /// <summary>Civilization 0 with a harbor, a galleon and a crew; civilization 2 across the sea with a harbor, at war and in contact. SEA-17 and DEF-11 are learned, nothing is built.</summary>
    private static (MatchModel Match, SimRunner Runner, int Home, int Target) Rig(ChapterRules rules)
    {
        MatchModel match = MatchModel.Create(Seed, Pack.Value, World.Value, Balanced, default, rules: rules);
        var runner = new SimRunner(match);
        Grant(match, runner, 0, "KEY-4", "SEA-04", "KEY-5", "KEY-6", "KEY-7", "SEA-07", "SEA-09", "WAR-07", "TRD-07", "SEA-12", "SEA-13");
        Grant(match, runner, 2, "KEY-4", "SEA-07");
        int home = Settlement(match, 0), target = Settlement(match, 2);
        match.Economy.FixtureSetTier(home, 1);
        match.Economy.FixtureSetTier(target, 1);
        match.Economy.FixtureBuildIronStructure(home, "harbor");
        match.Economy.FixtureBuildIronStructure(target, "harbor");
        match.Economy.FixtureComplete(0, "SEA-17");
        match.Economy.FixtureComplete(2, "DEF-11");
        match.Politics.SetExternalMind(0, true);
        match.Politics.SetExternalMind(2, true);
        match.Politics.ForceContact(0, 2);
        match.Politics.FixtureReveal(0, match.Economy.SettlementLite(target).SiteTile);
        match.Politics.SetWar(0, 2, true);
        return (match, runner, home, target);
    }

    [Fact]
    public void The_battery_and_ironclad_gates_need_the_project_a_harbor_a_crew_and_for_the_ship_steel_plate()
    {
        (MatchModel match, _, int home, int target) = Rig(ChapterRules.Industry);
        Assert.True(BuildWhy.NeedsSoldiers == match.Economy.FixtureIronGate(home, "ironclad", false).Why, match.Economy.FixtureIronGate(home, "ironclad", false).ToString());
        match.Economy.FixtureSetSoldiersSupplied(home, LivingEconomyModel.IroncladCrew);
        Assert.Equal(BuildWhy.NeedsSteelPlate, match.Economy.FixtureIronGate(home, "ironclad", false).Why);
        match.Economy.FixtureSetGoodStock(home, "G-STEEL", Fix64.FromInt(10));
        Assert.True(match.Economy.FixtureIronGateOpen(home, "ironclad", includeAppetite: false));
        match.Economy.FixtureBuildIronStructure(home, "ironclad");
        Assert.False(match.Economy.FixtureIronGateOpen(home, "ironclad", includeAppetite: false), "one to a harbor");

        Assert.Equal(BuildWhy.NeedsSoldiers, match.Economy.FixtureIronGate(target, "coastal_battery", false).Why);
        match.Economy.FixtureSetSoldiersSupplied(target, LivingEconomyModel.BatteryCrew);
        Assert.True(match.Economy.FixtureIronGateOpen(target, "coastal_battery", includeAppetite: false));
        Assert.False(match.Economy.FixtureIronGateOpen(home, "coastal_battery", includeAppetite: false), "DEF-11 is learned by civilization 2 only");

        (MatchModel disc, _, int dHome, _) = Rig(ChapterRules.Discovery);
        disc.Economy.FixtureSetSoldiersSupplied(dHome, LivingEconomyModel.IroncladCrew);
        Assert.False(disc.Economy.FixtureIronGateOpen(dHome, "ironclad", includeAppetite: false));
        Assert.False(disc.Economy.FixtureIronGateOpen(dHome, "coastal_battery", includeAppetite: false));
    }

    [Fact]
    public void A_manned_battery_makes_the_harbor_immune_to_a_galleon_blockade_and_an_empty_one_does_not()
    {
        (MatchModel match, _, int home, int target) = Rig(ChapterRules.Industry);
        match.Economy.FixtureBuildIronStructure(home, "galleon");
        match.Economy.FixtureSetSoldiersSupplied(home, LivingEconomyModel.GalleonCrew);
        match.Economy.FixtureBuildIronStructure(target, "coastal_battery");
        Assert.False(match.Economy.GarrisonedBattery(target), "no gunners");
        Assert.Null(match.Politics.BlockadeRefusal(0, target, out _));                     // an empty battery stops nothing
        match.Economy.FixtureSetSoldiersSupplied(target, LivingEconomyModel.BatteryCrew);
        Assert.True(match.Economy.GarrisonedBattery(target));
        Assert.Equal("coastal battery", match.Politics.BlockadeRefusal(0, target, out _));
        Assert.False(match.Politics.OrderBlockade(0, target));
    }

    [Fact]
    public void Only_a_fleet_of_four_crewed_ironclads_closes_a_manned_batterys_harbor_and_the_ship_on_station_leaves_the_defense_pool()
    {
        (MatchModel match, _, int home, int target) = Rig(ChapterRules.Industry);
        match.Economy.FixtureBuildIronStructure(target, "coastal_battery");
        match.Economy.FixtureSetSoldiersSupplied(target, LivingEconomyModel.BatteryCrew);
        match.Economy.FixtureSetIronWork(home, "ironclad", 3);
        match.Economy.FixtureSetSoldiersSupplied(home, LivingEconomyModel.IroncladCrew);
        Assert.True(match.Economy.CrewedIronclad(home));
        Assert.Equal(3, match.Economy.FixtureIroncladFleet(0));
        Assert.False(match.Politics.OrderBlockade(0, target), "three ironclads are a speed bump, not a breach");
        match.Economy.FixtureSetIronWork(home, "ironclad", LivingEconomyModel.BatteryBreachFleet);
        Assert.Equal(LivingEconomyModel.BatteryBreachFleet, match.Economy.FixtureIroncladFleet(0));
        match.Economy.FixtureSetSoldierRoles(home, 12);
        int before = match.Politics.OwnDefendersOf(0, home).Count;
        Assert.True(match.Politics.OrderBlockade(0, target));
        Assert.Equal(before - LivingEconomyModel.IroncladCrew, match.Politics.OwnDefendersOf(0, home).Count);

        // A galleon alone cannot hold the station when the harbor has the battery, but an ironclad blockades an open harbor like a galley.
        (MatchModel open, _, int h2, int t2) = Rig(ChapterRules.Industry);
        open.Economy.FixtureSetIronWork(h2, "ironclad", 1);
        open.Economy.FixtureSetSoldiersSupplied(h2, LivingEconomyModel.IroncladCrew);
        Assert.True(open.Economy.CrewedGalley(h2), "an ironclad holds a station like a galley");
        Assert.True(open.Politics.OrderBlockade(0, t2));
    }

    [Fact]
    public void A_battery_that_goes_up_lifts_a_galleon_blockade_and_Discovery_has_no_battery()
    {
        (MatchModel match, SimRunner runner, int home, int target) = Rig(ChapterRules.Industry);
        match.Economy.FixtureBuildIronStructure(home, "galleon");
        match.Economy.FixtureSetSoldiersSupplied(home, LivingEconomyModel.GalleonCrew);
        Assert.True(match.Politics.OrderBlockade(0, target));
        match.Economy.FixtureBuildIronStructure(target, "coastal_battery");
        match.Economy.FixtureSetSoldiersSupplied(target, LivingEconomyModel.BatteryCrew);
        runner.Advance(400);                                                              // a season or two: the station is checked each season
        Assert.Empty(match.Politics.Blockades);

        (MatchModel disc, _, int dh, int dt) = Rig(ChapterRules.Discovery);
        Assert.False(disc.Economy.GarrisonedBattery(dt));
        Assert.NotEqual("coastal battery", disc.Politics.BlockadeRefusal(0, dt, out _));
    }

    [Fact]
    public void Every_structure_kind_has_its_spec_in_the_same_place()
    {
        // The spec table is indexed by the enum (checked from the Industry kinds on; the older names are irregular): a spec inserted out of order silently turns one structure into another (found when the battery landed before the hall).
        foreach ((string kind, string spec) in LivingEconomyModel.FixtureIronKindSpecNames())
        {
            string expected = kind switch
            {
                "NuclearReactor" => "reactor",
                "OrbitalLaunchWonder" => "orbitallaunch",
                _ => kind.Replace("_", ""),
            };
            Assert.True(string.Equals(expected, spec.Replace("_", ""), StringComparison.OrdinalIgnoreCase), $"enum {kind} has spec {spec}");
        }
    }
}
