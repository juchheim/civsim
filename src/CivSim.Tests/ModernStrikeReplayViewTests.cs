using System;
using System.IO;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Resolved strike renderer rows and fallout survive a match snapshot replay unchanged (E8 A-7).</summary>
public sealed class ModernStrikeReplayViewTests
{
    [Fact]
    public void Resolved_strike_renderer_rows_and_fallout_match_after_snapshot_replay()
    {
        const ulong seed = 20261219;
        var (live, liveRunner, launchTile, targetTile, liveBuilder, liveViewState, pendingMatchSnapshot) = Prepare(seed);
        liveRunner.Advance(ResearchSystem.SeasonTicks);
        var liveFrame = new MatchFrame();
        liveBuilder.Build(live, liveFrame);
        int[] liveStrikeRows = ModernStrikeView.ToRendererRows(liveFrame);

        Assert.Equal(3, liveStrikeRows.Length);
        Assert.Equal(launchTile, liveStrikeRows[0]);
        Assert.Equal(targetTile, liveStrikeRows[1]);
        Assert.Contains(liveFrame.Events.Take(liveFrame.EventCount), e =>
            e.Kind == ViewEventKind.NuclearStrikeResolved && e.Tile == targetTile && e.C == launchTile && e.A > 0);
        Assert.Contains(Enumerable.Range(0, liveFrame.Modern.FalloutTileCount),
            index => liveFrame.Modern.FalloutTile[index] == targetTile && liveFrame.Modern.FalloutLevel[index] == 100);

        MatchModel replay = NewMatch(seed);
        using (var stream = new MemoryStream(pendingMatchSnapshot, writable: false))
        using (var reader = new BinaryReader(stream)) replay.ReadSnapshot(reader);
        var replayBuilder = new FrameBuilder(replay, 0);
        using (var stream = new MemoryStream(liveViewState, writable: false))
        using (var reader = new BinaryReader(stream)) replayBuilder.ReadState(reader);
        var replayFrame = new MatchFrame();
        replayBuilder.Build(replay, replayFrame);
        var replayRunner = new SimRunner(replay, startTick: replay.Economy.Tick);
        replayRunner.Advance(ResearchSystem.SeasonTicks);
        replayBuilder.Build(replay, replayFrame);

        Assert.Equal(liveStrikeRows, ModernStrikeView.ToRendererRows(replayFrame));
        Assert.Equal(liveFrame.Modern.FalloutTileCount, replayFrame.Modern.FalloutTileCount);
        Assert.Equal(liveFrame.Modern.FalloutTile.Take(liveFrame.Modern.FalloutTileCount),
            replayFrame.Modern.FalloutTile.Take(replayFrame.Modern.FalloutTileCount));
        Assert.Equal(liveFrame.Modern.FalloutLevel.Take(liveFrame.Modern.FalloutTileCount),
            replayFrame.Modern.FalloutLevel.Take(replayFrame.Modern.FalloutTileCount));
        Assert.Equal(live.ComputeChecksum(), replay.ComputeChecksum());
    }

    private static (MatchModel Match, SimRunner Runner, int LaunchTile, int TargetTile,
        FrameBuilder Builder, byte[] ViewState, byte[] MatchSnapshot) Prepare(ulong seed)
    {
        MatchModel match = NewMatch(seed);
        var runner = new SimRunner(match);
        Grant(match, runner, "KEY-8", "WAR-16");
        Grant(match, runner, "INQ-17");
        int launch = Home(match, 0);
        int target = Home(match, 1);
        int viewerTile = match.Economy.SettlementLite(launch).SiteTile;
        int originalTargetTile = match.Economy.SettlementLite(target).SiteTile;
        int worldWidth = match.Economy.FixtureWorldWidth;
        int targetTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => match.Economy.FixtureIsHabitableSite(tile) &&
                HexGrid.Distance(viewerTile, tile, worldWidth) is >= 2 and <= 5 &&
                Enumerable.Range(0, match.Economy.SettlementCount)
                    .All(settlement => settlement == target || match.Economy.SettlementLite(settlement).SiteTile != tile))
            .OrderBy(tile => HexGrid.Distance(viewerTile, tile, worldWidth))
            .ThenBy(tile => tile)
            .First();
        match.Economy.FixtureMoveSite(target, targetTile);
        match.Economy.FixtureSetIronWork(launch, "enrichment_works", 1);
        match.Economy.FixtureStock(launch, "G-WARHEAD", Fix64.One);
        match.Economy.FixtureStock(launch, "G-ALLOY", Fix64.FromInt(10));
        match.Economy.FixtureStock(launch, "G-FUEL", Fix64.FromInt(10));
        match.Economy.FixtureAddPeople(target, 100, age: 30);
        match.Politics.ForceContact(0, 1);
        match.Politics.FixtureReveal(0, originalTargetTile);
        match.Politics.FixtureReveal(0, targetTile);
        if (!match.Politics.SightedRecently(0, target))
            throw new InvalidOperationException("The strike fixture target is not in the attacker's sighting record.");
        if (match.Economy.ModernNuclearRocketReadySettlement(0) != launch)
            throw new InvalidOperationException("The strike fixture rocket site is not ready.");
        if (!match.Politics.OrderWar(0, 1)) throw new InvalidOperationException("The strike fixture could not declare war.");
        if (!match.Politics.OrderModernStrikeFromAi(0, target, (int)NuclearDelivery.Rocket, launch))
            throw new InvalidOperationException("The strike fixture could not queue its rocket strike.");

        int launchTile = match.Economy.SettlementLite(launch).SiteTile;
        var builder = new FrameBuilder(match, 0);
        builder.Build(match, new MatchFrame());
        return (match, runner, launchTile, targetTile, builder, ViewState(builder), Snapshot(match));
    }

    private static MatchModel NewMatch(ulong seed)
    {
        EconomyArchetype[] seats =
            { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, seats.Length).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), seats, controls,
            rules: ChapterRules.Modern);
        match.Research.DiagnosticDraftProjectGrantsEnabled = true;
        return match;
    }

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

    private static void Grant(MatchModel match, SimRunner runner, params string[] projects)
    {
        foreach (string project in projects)
            runner.Submit(new Command(runner.Tick, 0, CommandKind.CompleteProject,
                match.Research.Catalog.IndexOf(project), 0, 0));
        runner.Advance(1);
    }

    private static byte[] Snapshot(MatchModel match)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        match.WriteSnapshot(writer);
        return stream.ToArray();
    }

    private static byte[] ViewState(FrameBuilder builder)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        builder.WriteState(writer);
        return stream.ToArray();
    }
}
