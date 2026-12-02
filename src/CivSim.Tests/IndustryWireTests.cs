using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;

namespace CivSim.Tests;

/// <summary>The telegraph and the cable (COM-12, COM-19; M14 WP-E7-6 slice 2, docs/MVP/41 §5.2): -40% Overreach for a served town, under one cap with GOV-12. Industry only.</summary>
public class IndustryWireTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "COM-12" };

    private static BronzeFixture Town(params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureSetIronWork(0, "telegraph_line", 1);
        f.RunSeasons(2);                                       // the operator comes into post
        return f;
    }

    [Fact]
    public void A_crewed_line_relieves_overreach_by_forty_percent_and_the_cap_with_GOV12_holds_at_sixty()
    {
        BronzeFixture f = Town();
        Assert.True(f.Economy.FixtureTelegraphRunning(0), "an engineer works the line");
        Assert.True(Fix64.Abs(f.Economy.FixtureAdminReductionAt(0) - Fix64.FromRatio(4, 10)) < Fix64.FromRatio(1, 1000));

        // With GOV-12 (which leaves 0.6 of the strain) the pair leaves 0.4 in all: -60%, not -64%.
        BronzeFixture both = Town("GOV-12");
        Fix64 keep = Fix64.One - both.Economy.FixtureAdminReductionAt(0);
        Assert.True(Fix64.Abs(keep * Fix64.FromRatio(6, 10) - Fix64.FromRatio(4, 10)) < Fix64.FromRatio(1, 1000), $"left {keep * Fix64.FromRatio(6, 10)}");
        Assert.True(Fix64.Abs(both.Economy.FixtureWireKeep(0) - Fix64.FromRatio(2, 3)) < Fix64.FromRatio(1, 1000));
    }

    [Fact]
    public void No_line_no_crew_no_COM12_or_a_Discovery_match_gives_no_relief()
    {
        BronzeFixture noLine = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, Kit);
        noLine.Economy.FixtureSetTier(0, 1);
        noLine.RunSeasons(2);
        Assert.Equal(Fix64.Zero, noLine.Economy.FixtureAdminReductionAt(0));

        BronzeFixture unlearned = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, new[] { "MET-08", "NRG-03", "MIN-04", "MIN-09" });
        unlearned.Economy.FixtureSetTier(0, 1);
        unlearned.Economy.FixtureSetIronWork(0, "telegraph_line", 1);
        unlearned.RunSeasons(2);
        Assert.Equal(Fix64.Zero, unlearned.Economy.FixtureAdminReductionAt(0));
        Assert.False(unlearned.Economy.FixtureTelegraphRunning(0));

        BronzeFixture crewless = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, Kit);
        crewless.Economy.FixtureSetTier(0, 1);
        crewless.Economy.FixtureSetIronWork(0, "telegraph_line", 1);
        Assert.False(crewless.Economy.FixtureTelegraphRunning(0), "nobody is in post before the first season");

        BronzeFixture disc = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 120, Kit);
        disc.Economy.FixtureSetTier(0, 1);
        disc.RunSeasons(2);
        Assert.Equal(Fix64.Zero, disc.Economy.FixtureAdminReductionAt(0));
        Assert.False(disc.Economy.FixtureIronGateOpen(0, "telegraph_line", includeAppetite: false));
        Assert.False(disc.Economy.FixtureIronGateOpen(0, "cable_station", includeAppetite: false));
    }

    [Fact]
    public void A_cabled_colony_is_served_pays_cable_for_its_station_and_loses_the_relief_to_a_blockade()
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, Kit.Concat(new[] { "COM-19", "TER-11" }).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureTreatTownsAsColonies = true;            // a real colony needs a sea between two lands; the test says this town is one
        Assert.True(f.Economy.FixtureIsColony(0));

        // The gate: a harbor, the colony, cable in store; one station to a town.
        Assert.False(f.Economy.FixtureIronGateOpen(0, "cable_station", includeAppetite: false), "no harbor");
        f.Economy.FixtureSetIronWork(0, "harbor", 1);
        Assert.Equal(BuildWhy.NeedsCable, f.Economy.FixtureIronGate(0, "cable_station", false).Why);
        f.Economy.FixtureSetGoodStock(0, "G-CABLE", Fix64.FromInt(7));
        Assert.True(f.Economy.FixtureIronGateOpen(0, "cable_station", includeAppetite: false));
        f.Economy.FixtureCompleteIron(0, "cable_station");
        Assert.True(Fix64.Abs(f.Economy.FixtureIndustryGood(0, "G-CABLE") - Fix64.FromInt(3)) < Fix64.FromRatio(1, 1000), "4 lengths paid");
        Assert.False(f.Economy.FixtureIronGateOpen(0, "cable_station", includeAppetite: false), "one station to a town");

        // Crewed, it serves the colony; a blockade cuts it.
        f.RunSeasons(2);
        Assert.True(f.Economy.FixtureCableRunning(0), $"an operator works the station ({f.Economy.FixtureWireCrewsAvailable(0)} engineers spare)");
        Assert.True(Fix64.Abs(f.Economy.FixtureAdminReductionAt(0) - Fix64.FromRatio(4, 10)) < Fix64.FromRatio(1, 1000), $"the cable gives the telegraph relief across the sea: {f.Economy.FixtureAdminReductionAt(0)}");
        f.Economy.SiteAdvisor = new Blockade(0);
        Assert.False(f.Economy.FixtureCableRunning(0), "a blockade cuts the cable");
        Assert.Equal(Fix64.Zero, f.Economy.FixtureAdminReductionAt(0));
        f.Economy.SiteAdvisor = null;

        // Without COM-19 the station does nothing, and a non-colony needs no cable.
        BronzeFixture noCom = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, Kit.Concat(new[] { "TER-11" }).ToArray());
        noCom.Economy.FixtureSetTier(0, 1);
        noCom.Economy.FixtureTreatTownsAsColonies = true;
        noCom.Economy.FixtureSetIronWork(0, "cable_station", 1);
        noCom.RunSeasons(2);
        Assert.False(noCom.Economy.FixtureCableRunning(0));
        BronzeFixture home = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, 120, Kit.Concat(new[] { "COM-19", "TER-11" }).ToArray());
        home.Economy.FixtureSetTier(0, 1);
        home.Economy.FixtureSetIronWork(0, "harbor", 1);
        home.Economy.FixtureSetGoodStock(0, "G-CABLE", Fix64.FromInt(7));
        Assert.False(home.Economy.FixtureIronGateOpen(0, "cable_station", includeAppetite: false), "only an overseas colony takes a cable station");
    }

    private sealed class Blockade : IFissionSiteAdvisor
    {
        private readonly int _blocked;
        public Blockade(int blocked) => _blocked = blocked;
        public bool Allows(int civ, int tile) => true;
        public BeaconSiteBlockReason SiteBlockReason(int civ, int tile) => BeaconSiteBlockReason.None;
        public Fix64 Multiplier(int civ, int tile) => Fix64.One;
        public Fix64 PreviewMultiplier(int civ, int tile, int beaconTile, int replacedBeaconIndex) => Fix64.One;
        public int SettleReach(int civ) => 14;
        public bool Reachable(int civ, int fromTile, int toTile) => true;
        public bool VoyageLost(int civ, int fromTile, int toTile, int season) => false;
        public bool CutOffBySea(int settlement) => settlement == _blocked;
        public bool OverseasExchange(int civ) => false;
    }
}
