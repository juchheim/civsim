using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>The public Charter moment previews the Council's choice and closes after one irreversible choice (GOV-17, docs/MVP/42 §8.4).</summary>
public sealed class ModernCharterPreviewTests
{
    private const ulong Seed = 20261209;
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Fact]
    public void The_pending_moment_shows_the_council_choice_and_closes_after_the_first_charter()
    {
        CivControl[] controls =
        {
            CivControl.Council,
            CivControl.Ai(Difficulty.Warlord, Seats[1]),
            CivControl.Ai(Difficulty.Warlord, Seats[2]),
            CivControl.Ai(Difficulty.Warlord, Seats[3]),
        };
        var pack = TestPack.WithNumeric("GOV-17");
        MatchModel match = MatchModel.Create(Seed, pack, WorldGenerator.Generate(Seed), Seats, controls,
            playerCouncil: false, rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        var runner = new SimRunner(match);

        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
            match.Research.Catalog.IndexOf("KEY-8"), 0, 0));
        runner.Advance(1);
        runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
            match.Research.Catalog.IndexOf("GOV-17"), 0, 0));
        runner.Advance(1);

        Assert.True(match.Research.IsDone(0, match.Research.Catalog.IndexOf("GOV-17")));
        Assert.Equal(WorldCharter.None, match.Politics.CharterOf(0));
        var builder = new FrameBuilder(match, 0);
        var frame = new MatchFrame();
        builder.Build(match, frame);
        Assert.True(frame.Modern.CharterPending);
        Assert.Equal((byte)match.Politics.CouncilWorldCharter(0), frame.Modern.CharterRecommendation);

        runner.Submit(PlayerCommands.ChooseWorldCharter(runner.Tick, 0, WorldCharter.Renown));
        runner.Advance(1);
        builder.Build(match, frame);
        Assert.Equal(WorldCharter.Renown, match.Politics.CharterOf(0));
        Assert.False(frame.Modern.CharterPending);
        Assert.Equal((byte)WorldCharter.None, frame.Modern.CharterRecommendation);

        runner.Submit(PlayerCommands.ChooseWorldCharter(runner.Tick, 0, WorldCharter.Concord));
        runner.Advance(1);
        Assert.Equal(WorldCharter.Renown, match.Politics.CharterOf(0));
    }
}
