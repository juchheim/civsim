using System.Linq;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

/// <summary>Staffed schooling, polytechnics and museums (LRN-10, LRN-15, ART-11) (M14 WP-E7-9 slice 1, docs/MVP/41 §5.5): every benefit needs its people in post. Industry only.</summary>
public class IndustrySchoolTests
{
    private const ulong Seed = 20261019;
    private static readonly string[] Kit = { "MET-08", "NRG-03", "MIN-04", "MIN-09", "NRG-06", "NRG-07", "MEC-10", "LRN-05", "LRN-04", "COM-05" };
    private static readonly Fix64 Tol = Fix64.FromRatio(1, 1000);

    private static BronzeFixture Town(int people, params string[] extra)
    {
        BronzeFixture f = BronzeFixture.CreateIndustryWithCoal(TestPack.Pack, Seed, people, Kit.Concat(extra).ToArray());
        f.Economy.FixtureSetTier(0, 1);
        f.Economy.FixtureAddDiscoveryGood(0, "G-COAL", Fix64.FromInt(3000));
        return f;
    }

    [Fact]
    public void A_school_asks_for_a_teacher_and_the_town_staffs_one_from_its_adults()
    {
        BronzeFixture f = Town(200, "LRN-10");
        f.Economy.FixtureSetSchools(0, 2);
        Assert.Equal(2, f.Economy.FixtureTeachersWanted(0));
        Assert.False(f.Economy.FixtureSchoolsTaught(0), "nobody is in post before the first season");
        f.RunSeasons(3);
        Assert.Equal(2, f.Economy.FixtureTeachersHeld(0));
        Assert.True(f.Economy.FixtureSchoolsTaught(0));
        Assert.Equal(Fix64.One, f.Economy.TaughtShare(f.Economy.FixtureCivOf(0)));

        BronzeFixture unlearned = Town(200);                       // schools stand, LRN-10 is not learned
        unlearned.Economy.FixtureSetSchools(0, 2);
        unlearned.RunSeasons(3);
        Assert.Equal(0, unlearned.Economy.FixtureTeachersWanted(0));
        Assert.Equal(0, unlearned.Economy.FixtureTeachersHeld(0));
        Assert.Equal(Fix64.Zero, unlearned.Economy.TaughtShare(unlearned.Economy.FixtureCivOf(0)));
    }

    [Fact]
    public void An_empty_school_has_no_effect_and_a_teacherless_town_adds_nothing_to_the_taught_share()
    {
        BronzeFixture f = Town(200, "LRN-10");
        f.Economy.FixtureSetSchools(0, 1);
        Assert.False(f.Economy.FixtureSchoolsTaught(0));
        Assert.Equal(Fix64.Zero, f.Economy.TaughtShare(f.Economy.FixtureCivOf(0)));
        f.RunSeasons(3);
        Assert.Equal(Fix64.One, f.Economy.TaughtShare(f.Economy.FixtureCivOf(0)));
        f.Economy.FixtureSetSchools(0, 5);                          // five schools: the town asks for five teachers and has fewer
        Assert.Equal(5, f.Economy.FixtureTeachersWanted(0));
        Assert.False(f.Economy.FixtureSchoolsTaught(0), "each school needs its own teacher");

        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 200, Kit.Concat(new[] { "LRN-10" }).ToArray());
        d.Economy.FixtureSetTier(0, 1);
        d.Economy.FixtureSetSchools(0, 2);
        d.RunSeasons(3);
        Assert.Equal(0, d.Economy.FixtureTeachersWanted(0));
        Assert.Equal(Fix64.Zero, d.Economy.TaughtShare(d.Economy.FixtureCivOf(0)));
    }

    [Fact]
    public void A_polytechnic_takes_two_teachers_and_trains_the_factory_crews_by_a_tenth_only_while_staffed()
    {
        BronzeFixture f = Town(240, "LRN-10", "LRN-15");
        f.Economy.FixtureSetIronWork(0, "polytechnic", 1);
        Assert.Equal(2, f.Economy.FixtureTeachersWanted(0));
        Assert.Equal(Fix64.One, f.Economy.FixturePolytechnicCoverageFactor(0));
        f.RunSeasons(3);
        Assert.True(f.Economy.FixturePolytechnicStaffed(0));
        Assert.True(Fix64.Abs(f.Economy.FixturePolytechnicCoverageFactor(0) - Fix64.FromRatio(11, 10)) < Tol);

        BronzeFixture empty = Town(240, "LRN-10", "LRN-15");
        empty.Economy.FixtureSetIronWork(0, "polytechnic", 1);
        Assert.False(empty.Economy.FixturePolytechnicStaffed(0));
        Assert.Equal(Fix64.One, empty.Economy.FixturePolytechnicCoverageFactor(0));
    }

    [Fact]
    public void The_polytechnic_and_museum_gates_need_their_project_a_town_and_a_museum_a_City()
    {
        BronzeFixture f = Town(240, "LRN-15", "ART-11");
        f.Economy.FixtureSetIronWork(0, "watt_engine", 1);
        f.RunSeasons(1);
        Assert.True(f.Economy.FixtureIronGateOpen(0, "polytechnic", includeAppetite: false));
        Assert.False(f.Economy.FixtureIronGateOpen(0, "museum", includeAppetite: false), "a museum wants a City");
        f.Economy.FixtureSetTier(0, 2);
        Assert.True(f.Economy.FixtureIronGateOpen(0, "museum", includeAppetite: false));
        Assert.True(f.Economy.FixtureIronGateOpen(0, "museum", includeAppetite: true), "240 people want one");
        f.Economy.FixtureSetIronWork(0, "polytechnic", 1);
        Assert.False(f.Economy.FixtureIronGateOpen(0, "polytechnic", includeAppetite: false), "one to a town");

        Assert.False(Town(240).Economy.FixtureIronGateOpen(0, "polytechnic", includeAppetite: false), "no LRN-15");
        BronzeFixture d = BronzeFixture.CreateDiscoveryWithCoal(TestPack.Pack, Seed, 240, Kit.Concat(new[] { "LRN-15", "ART-11" }).ToArray());
        d.Economy.FixtureSetTier(0, 2);
        Assert.False(d.Economy.FixtureIronGateOpen(0, "polytechnic", includeAppetite: false));
        Assert.False(d.Economy.FixtureIronGateOpen(0, "museum", includeAppetite: false));
    }

    [Fact]
    public void An_empty_museum_does_nothing_and_a_staffed_one_needs_the_scholar_it_adds_a_seat_for()
    {
        BronzeFixture f = Town(300, "ART-11");
        f.Economy.FixtureSetTier(0, 2);
        f.Economy.FixtureSetIronWork(0, "museum", 1);
        Assert.False(f.Economy.FixtureMuseumStaffed(0), "nobody is in post before the first season");
        f.RunSeasons(4);
        Assert.True(f.Economy.FixtureMuseumStaffed(0), $"scholars held {f.Economy.ScholarsAt(0)}");
        BronzeFixture none = Town(300);
        none.Economy.FixtureSetTier(0, 2);
        none.Economy.FixtureSetIronWork(0, "museum", 1);
        none.RunSeasons(4);
        Assert.False(none.Economy.FixtureMuseumStaffed(0), "no ART-11, no museum");
        f.Economy.FixtureSetTier(0, 2); none.Economy.FixtureSetTier(0, 2);                                  // the seasons may have demoted the fixture's tier
        Assert.Equal(none.Economy.FixtureCohesionTarget(0) + 2, f.Economy.FixtureCohesionTarget(0));   // a staffed museum lifts its City by 2
    }
}
