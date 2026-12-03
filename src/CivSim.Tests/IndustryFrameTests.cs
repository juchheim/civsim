using System;
using System.Linq;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>The Industry block of the view frame (M14 WP-E7-12 slice 1, docs/MVP/41 §9): the viewer's own towns only, inactive outside the Industry chapter.</summary>
public sealed class IndustryFrameTests
{
    private const ulong Seed = 20261024;
    private static readonly Lazy<GeneratedWorld> World = new(() => WorldGenerator.Generate(Seed));
    private static readonly EconomyArchetype[] Balanced =
        { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };

    private static MatchModel Match(ChapterRules rules) => MatchModel.Create(Seed, TestPack.Pack, World.Value, Balanced, default, rules: rules);

    private static MatchFrame Frame(MatchModel match, int viewer)
    {
        var frame = new MatchFrame();
        new FrameBuilder(match, viewer).Build(match, frame);
        return frame;
    }

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount).First(s => match.Economy.SettlementLite(s).Civilization == civ);

    private static int Row(MatchFrame f, int settlement) => Enumerable.Range(0, f.SettlementCount).First(w => f.SettlementIndex[w] == settlement);

    [Fact]
    public void The_block_is_inactive_in_every_older_chapter_and_active_in_Industry()
    {
        foreach (ChapterRules rules in new[] { ChapterRules.Bronze, ChapterRules.Iron, ChapterRules.Fief, ChapterRules.Discovery })
        {
            MatchModel older = Match(rules);
            new SimRunner(older).Advance(5);
            IndustryFrame f = Frame(older, 0).Industry;
            Assert.False(f.Active);
            Assert.False(f.BustYear);
            Assert.Equal(-1, f.LegacyLeader);
        }
        MatchModel match = Match(ChapterRules.Industry);
        new SimRunner(match).Advance(5);
        Assert.True(Frame(match, 0).Industry.Active);
    }

    [Fact]
    public void An_own_town_shows_its_smoke_strike_line_wire_and_institutes()
    {
        MatchModel match = Match(ChapterRules.Industry);
        new SimRunner(match).Advance(5);
        int home = Home(match, 0);
        int tile = match.Economy.SettlementLite(home).SiteTile;
        match.Economy.FixtureSetPollution(tile, Fix64.FromInt(42));
        match.Economy.FixtureSetStrike(home, true, 2);
        foreach (string work in new[] { "railway", "telegraph_line", "terrace_block", "polytechnic", "museum", "waterworks" }) match.Economy.FixtureSetIronWork(home, work, 1);
        MatchFrame frame = Frame(match, 0);
        int w = Row(frame, home);
        IndustryFrame f = frame.Industry;
        Assert.Equal(42, f.Pollution[w]);
        Assert.Equal(1, f.Strike[w]);
        Assert.Equal(2, f.StrikeRun[w]);
        Assert.Equal(1, f.Rail[w]);                 // stands, but the capital has no line to run
        Assert.Equal(1, f.Telegraph[w]);            // stands, no operator yet
        Assert.Equal(1, f.Terrace[w]);
        Assert.Equal(1, f.Polytechnic[w]);          // unlearned and unstaffed: standing only
        Assert.Equal(1, f.Museum[w]);
        Assert.Equal(1, f.Waterworks[w]);
        Assert.Equal(0, f.Lit[w]);
        Assert.Equal(0, f.Sewer[w]);
    }

    [Fact]
    public void Nobody_sees_a_rivals_town_and_a_spectator_sees_no_town_at_all()
    {
        MatchModel match = Match(ChapterRules.Industry);
        new SimRunner(match).Advance(5);
        int home = Home(match, 0);
        match.Economy.FixtureSetPollution(match.Economy.SettlementLite(home).SiteTile, Fix64.FromInt(60));
        match.Economy.FixtureSetStrike(home, true, 1);
        MatchFrame rival = Frame(match, 1);
        for (int w = 0; w < rival.SettlementCount; w++)
            if (rival.SettlementIndex[w] == home) { Assert.Equal(0, rival.Industry.Pollution[w]); Assert.Equal(0, rival.Industry.Strike[w]); }
        MatchFrame spectator = Frame(match, -1);
        Assert.True(spectator.Industry.Active);
        for (int w = 0; w < spectator.SettlementCount; w++) { Assert.Equal(0, spectator.Industry.Pollution[w]); Assert.Equal(0, spectator.Industry.Strike[w]); }
        Assert.False(spectator.Industry.BustYear);
    }

    [Fact]
    public void Chimneys_and_lamps_carry_across_the_land_but_a_rivals_counts_and_pollution_do_not()
    {
        MatchModel match = Match(ChapterRules.Industry);
        new SimRunner(match).Advance(5);
        int home = Home(match, 0), rivalHome = Home(match, 1);
        match.Economy.FixtureSetIronWork(home, "watt_engine", 1);
        match.Economy.FixtureSetIronWork(rivalHome, "watt_engine", 1);
        match.Economy.FixtureSetPollution(match.Economy.SettlementLite(rivalHome).SiteTile, Fix64.FromInt(60));
        MatchFrame own = Frame(match, 0);
        // the viewer's own town: the chimney bit follows its working Watt engine
        Assert.Equal(IndustryFrame.ChimneyWatt, own.Industry.Chimneys[Row(own, home)] & IndustryFrame.ChimneyWatt);
        // a rival town: only the chimney bit, and only while it is in sight now; never its count, pollution or strike
        int r = own.IndexOfSettlement(rivalHome);
        if (r >= 0)
        {
            bool seen = (own.SettlementFlags[r] & (ushort)SettlementViewFlags.Remembered) == 0;
            Assert.Equal(seen ? IndustryFrame.ChimneyWatt : 0, own.Industry.Chimneys[r] & IndustryFrame.ChimneyWatt);
            Assert.Equal(0, own.Industry.WattEngines[r]);
            Assert.Equal(0, own.Industry.Pollution[r]);
            Assert.Equal(0, own.Industry.Strike[r]);
        }
        // a spectator is given no readout at all
        MatchFrame spectator = Frame(match, -1);
        for (int w = 0; w < spectator.SettlementCount; w++) Assert.Equal(0, spectator.Industry.Chimneys[w]);
    }

    [Fact]
    public void A_sick_own_town_tells_where_the_sickness_came_from_and_never_names_a_town_it_cannot_see()
    {
        MatchModel match = Match(ChapterRules.Industry);
        var runner = new SimRunner(match);
        runner.Advance(5);
        int home = Home(match, 0), rivalHome = Home(match, 1);
        // plague arrives with a delivery from a rival's town the viewer cannot see
        match.Economy.FixtureSetOutbreak(home, OutbreakClass.Plague);
        match.Economy.FixtureSetOutbreakOrigin(home, 2, rivalHome, 0);
        MatchFrame frame = Frame(match, 0);
        int w = Row(frame, home);
        Assert.Equal(2, frame.SettlementOutbreakKind[w]);          // arrived by trade
        bool rivalSeen = frame.IndexOfSettlement(rivalHome) >= 0 && (frame.SettlementFlags[frame.IndexOfSettlement(rivalHome)] & (ushort)SettlementViewFlags.Remembered) == 0;
        if (!rivalSeen) Assert.Equal(-1, frame.SettlementOutbreakFrom[w]);   // an unseen partner is not named, and no line is drawn from it
        else Assert.Equal(rivalHome, frame.SettlementOutbreakFrom[w]);
        // a rival sees nothing of it
        MatchFrame rival = Frame(match, 1);
        int rw = rival.IndexOfSettlement(home);
        if (rw >= 0) { Assert.Equal(0, rival.SettlementOutbreak[rw]); Assert.Equal(0, rival.SettlementOutbreakKind[rw]); }
        // the Chronicle line carries the same origin
        // a jump the viewer can name is kept on the trail, one it cannot is shown by its badge alone
        Assert.Equal(rivalSeen ? 1 : 0, frame.SpreadCount);
    }

    [Fact]
    public void The_civilization_block_names_a_bust_year_and_the_Legacy_leader()
    {
        MatchModel match = Match(ChapterRules.Industry);
        new SimRunner(match).Advance(5);
        Assert.Equal(-1, Frame(match, 0).Industry.LegacyLeader);
        match.Research.FixtureAddMasteryLegacy(2, Fix64.FromInt(1000));
        Assert.Equal(2, Frame(match, 0).Industry.LegacyLeader);
        Assert.Equal(2, Frame(match, 1).Industry.LegacyLeader);                  // public: every viewer sees the same leader

        Assert.False(Frame(match, 0).Industry.BustYear);
        match.Economy.FixtureComplete(0, "TRD-12");
        int bust = Enumerable.Range(0, 300).First(y => match.Economy.FixtureBustYearAt(0, y));
        match.Economy.FixtureYearOverride = bust;
        Assert.True(Frame(match, 0).Industry.BustYear);
        Assert.False(Frame(match, 1).Industry.BustYear);                         // civilization 1 has not learned it
    }

    private static bool Told(MatchFrame f, ViewEventKind kind)
    {
        for (int i = 0; i < f.EventCount; i++) if (f.Events[i].Kind == kind) return true;
        return false;
    }

    [Fact]
    public void A_strike_and_a_bust_year_are_told_to_the_Chronicle_of_their_own_civilization_only()
    {
        MatchModel match = Match(ChapterRules.Industry);
        var runner = new SimRunner(match);
        runner.Advance(5);
        int home = Home(match, 0);
        int tile = match.Economy.SettlementLite(home).SiteTile;
        match.Economy.FixtureSetIronWork(home, "factory", 1);                         // a factory town
        match.Economy.FixtureComplete(0, "TRD-12");
        match.Economy.FixtureYearOverride = Enumerable.Range(0, 300).First(y => match.Economy.FixtureBustYearAt(0, y));
        var mine = new FrameBuilder(match, 0);
        var theirs = new FrameBuilder(match, 1);
        var frame = new MatchFrame();
        var rivalFrame = new MatchFrame();
        bool strike = false, bust = false, rivalSaw = false;
        for (int season = 0; season < 40 && !(strike && bust); season++)
        {
            match.Economy.FixtureSetPollution(tile, Fix64.FromInt(100));             // strain the town so a strike is likely each season
            match.Economy.FixtureSetFoodSecurity(home, Fix64.Zero);
            match.Economy.FixtureSetStoredCohesion(home, Fix64.FromRatio(6, 10));
            runner.Advance(150);
            mine.Build(match, frame);
            theirs.Build(match, rivalFrame);
            for (int e = 0; e < frame.EventCount; e++)
                if (frame.Events[e].Kind == ViewEventKind.StrikeBegan)
                {
                    Assert.InRange(frame.Events[e].B, 1, 5);          // the cause rides with the strike so the toast can say what to do
                    Assert.True(frame.Events[e].A >= 1, "and the run of strikes");
                }
            strike |= Told(frame, ViewEventKind.StrikeBegan);
            bust |= Told(frame, ViewEventKind.BustBegan);
            rivalSaw |= Told(rivalFrame, ViewEventKind.StrikeBegan) || Told(rivalFrame, ViewEventKind.BustBegan);
        }
        Assert.True(strike, "the town's strike reached its Chronicle");
        Assert.True(bust, "the bust year reached the Chronicle");
        Assert.False(rivalSaw, "a rival's Chronicle does not carry our strikes or busts");
    }

    [Fact]
    public void A_sickness_in_an_own_town_is_told_once_and_marked_in_the_frame_and_a_rival_does_not_see_it()
    {
        MatchModel match = Match(ChapterRules.Industry);
        var runner = new SimRunner(match);
        runner.Advance(5);
        int home = Home(match, 0);
        var mine = new FrameBuilder(match, 0);
        var theirs = new FrameBuilder(match, 1);
        var frame = new MatchFrame();
        var rival = new MatchFrame();
        mine.Build(match, frame);
        theirs.Build(match, rival);                                                    // the quiet baseline
        Assert.Equal(0, frame.SettlementOutbreak[Row(frame, home)]);

        match.Economy.FixtureSetOutbreak(home, OutbreakClass.Flux);
        runner.Advance(1);
        mine.Build(match, frame);
        theirs.Build(match, rival);
        int row = Row(frame, home);
        Assert.Equal((int)OutbreakClass.Flux, frame.SettlementOutbreak[row] & 0x0F);
        int told = 0;
        for (int e = 0; e < frame.EventCount; e++)
            if (frame.Events[e].Kind == ViewEventKind.OutbreakBegan && frame.Events[e].Settlement == home) { told++; Assert.Equal((int)OutbreakClass.Flux, frame.Events[e].A); }
        Assert.Equal(1, told);
        Assert.False(Told(rival, ViewEventKind.OutbreakBegan), "a rival's Chronicle does not carry our sickness");
        for (int w = 0; w < rival.SettlementCount; w++) Assert.Equal(0, rival.SettlementOutbreak[w] & 0x0F);

        runner.Advance(1);                                                             // still sick next frame: not told again
        mine.Build(match, frame);
        int again = 0;                                                                 // the Chronicle window still holds the first telling, and no second one
        for (int e = 0; e < frame.EventCount; e++) if (frame.Events[e].Kind == ViewEventKind.OutbreakBegan && frame.Events[e].Settlement == home) again++;
        Assert.Equal(1, again);
        Assert.Equal((int)OutbreakClass.Flux, frame.SettlementOutbreak[Row(frame, home)] & 0x0F);
    }

    [Fact]
    public void A_restless_factory_town_names_what_presses_on_it_hardest()
    {
        MatchModel match = Match(ChapterRules.Industry);
        new SimRunner(match).Advance(5);
        int home = Home(match, 0);
        match.Economy.FixtureSetIronWork(home, "factory", 1);
        match.Economy.FixtureSetPollution(match.Economy.SettlementLite(home).SiteTile, Fix64.Zero);
        match.Economy.FixtureSetFoodSecurity(home, Fix64.One);
        match.Economy.FixtureSetStoredCohesion(home, Fix64.One);
        MatchFrame calm = Frame(match, 0);
        Assert.Equal(0, calm.Industry.UnrestWhy[Row(calm, home)] == 0 || calm.Industry.Unrest[Row(calm, home)] <= 30 ? 0 : -1);
        match.Economy.FixtureSetFoodSecurity(home, Fix64.Zero);                               // hunger is now the heaviest part (up to 30 of 100)
        MatchFrame hungry = Frame(match, 0);
        Assert.Equal(4, hungry.Industry.UnrestWhy[Row(hungry, home)]);
        match.Economy.FixtureSetPollution(match.Economy.SettlementLite(home).SiteTile, Fix64.FromInt(100));
        match.Economy.FixtureSetFoodSecurity(home, Fix64.FromRatio(9, 10));                    // a little hunger, a lot of smoke
        MatchFrame smoky = Frame(match, 0);
        Assert.Equal(2, smoky.Industry.UnrestWhy[Row(smoky, home)]);
    }
}
