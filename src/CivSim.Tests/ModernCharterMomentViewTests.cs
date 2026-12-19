using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>GOV-17 exposes the real Council recommendation for a human choice window, then resolves it hands-off (E8 A-10).</summary>
public sealed class ModernCharterMomentViewTests
{
    [Fact]
    public void Gov17_frame_opens_for_one_season_then_carries_the_councils_leaning_pick()
    {
        const ulong seed = 20261219;
        EconomyArchetype[] seats =
            { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, seats.Length).ToArray();
        var pack = TestPack.WithNumeric("GOV-17"); // Exercise the real project command and its live frame, with the draft row enabled for this fixture.
        MatchModel match = MatchModel.Create(seed, pack, WorldGenerator.Generate(seed), seats, controls,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        int gov17 = match.Research.Catalog.IndexOf("GOV-17");
        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
            match.Research.Catalog.IndexOf("KEY-8"), 0, 0));
        runner.Advance(1);
        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject, gov17, 0, 0));
        runner.Advance(1);
        Assert.True(match.Research.IsDone(0, gov17));

        WorldCharter councilPick = match.Politics.CouncilWorldCharter(0);
        var builder = new FrameBuilder(match, 0);
        var frame = new MatchFrame();
        builder.Build(match, frame);
        Assert.True(frame.Modern.CharterPending);
        Assert.Equal((byte)0, frame.Modern.Charter);
        Assert.Equal((byte)councilPick, frame.Modern.CharterRecommendation);

        runner.Advance(ResearchSystem.SeasonTicks - 1);
        Assert.Equal(WorldCharter.None, match.Politics.CharterOf(0));
        builder.Build(match, frame);
        Assert.True(frame.Modern.CharterPending);

        runner.Advance(1);
        Assert.Equal(councilPick, match.Politics.CharterOf(0));
        builder.Build(match, frame);
        Assert.False(frame.Modern.CharterPending);
        Assert.Equal((byte)councilPick, frame.Modern.Charter);
    }

    [Fact]
    public void Human_charter_order_wins_before_the_council_deadline()
    {
        const ulong seed = 20261220;
        EconomyArchetype[] seats =
            { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, seats.Length).ToArray();
        var pack = TestPack.WithNumeric("GOV-17");
        MatchModel match = MatchModel.Create(seed, pack, WorldGenerator.Generate(seed), seats, controls,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);
        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
            match.Research.Catalog.IndexOf("KEY-8"), 0, 0));
        runner.Advance(1);
        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
            match.Research.Catalog.IndexOf("GOV-17"), 0, 0));
        runner.Advance(1);
        Assert.Equal(WorldCharter.None, match.Politics.CharterOf(0));

        runner.Submit(new Command(runner.Tick, 0, CommandKind.ChooseWorldCharter,
            (int)WorldCharter.Renown, 0, 0));
        runner.Advance(1);

        Assert.Equal(WorldCharter.Renown, match.Politics.CharterOf(0));
    }
}
