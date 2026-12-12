using System;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Ai.Forecast;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;

namespace CivSim.Tests;

/// <summary>The forecast model's own rules (docs/MVP/14 §3.2): deterministic, bounded in iterations, and fed exact own state.</summary>
public class ForecastModelTests
{
    private static readonly Lazy<(MatchModel Match, ForecastStart Start)> Minute8 = new(() =>
    {
        var fc = new ForecastCatalog(TestPack.Catalog);
        MatchModel match = ForecastTestKit.Match(777);
        var runner = new SimRunner(match);
        var tracker = new KnowHowTracker();
        for (int s = 0; s < 32; s++)
        {
            runner.Advance(ResearchSystem.SeasonTicks);
            tracker.Observe(new SystemReadout(match.Research, 1), match.Politics.Season);
        }
        return (match, ForecastTestKit.Capture(match, 1, tracker, fc));
    });

    [Fact]
    public void A_rollout_is_a_pure_function_of_its_start_and_plan()
    {
        ForecastStart start = Minute8.Value.Start;
        var a = new ResearchForecast(start.Catalog, ForecastTuning.PlannerStepsPerSeason);
        var b = new ResearchForecast(start.Catalog, ForecastTuning.PlannerStepsPerSeason);
        a.Prepare(start, 90);
        b.Prepare(start, 90);
        var value = new ForecastValuation(start.Catalog.Count);
        for (int p = 0; p < value.RivalEta.Length; p++) value.RivalEta[p] = 40 + p % 50;
        int[] plan = start.Catalog.Numeric.Where(p => !start.Done[p]).Take(4).ToArray();
        ForecastResult first = a.Run(plan, value, promoteKeystone: true);
        int[] doneAt = a.DoneAt.ToArray();
        a.Run(ReadOnlySpan<int>.Empty);                       // a different run in between leaves no trace
        ForecastResult again = a.Run(plan, value, promoteKeystone: true);
        ForecastResult other = b.Run(plan, value, promoteKeystone: true);
        Assert.Equal(first, again);
        Assert.Equal(first, other);
        Assert.Equal(doneAt, a.DoneAt);
        Assert.Equal(doneAt, b.DoneAt);
        Assert.True(first.Completed > 20 && first.Utility > Fix64.Zero);

        var exhausted = new ForecastStart(start.Catalog);
        Array.Fill(exhausted.Done, true);
        a.Prepare(exhausted, 1);
        ForecastResult noCompletions = a.Run(ReadOnlySpan<int>.Empty);
        Assert.Equal(0, noCompletions.Completed);
        Assert.All(a.DoneAt, step => Assert.Equal(-1, step));
    }

    [Fact]
    public void A_rollout_costs_a_fixed_number_of_steps_whatever_the_plan()
    {
        // The budget is counted in iterations (14 §12): a rollout never takes more than horizon × steps-per-season steps.
        ForecastStart start = Minute8.Value.Start;
        var f = new ResearchForecast(start.Catalog, ForecastTuning.PlannerStepsPerSeason);
        f.Prepare(start, 60);
        foreach (int take in new[] { 0, 3, 11 })
        {
            int[] plan = start.Catalog.Numeric.Where(p => !start.Done[p]).Take(take).ToArray();
            ForecastResult r = f.Run(plan);
            Assert.InRange(r.Steps, 1, 60 * ForecastTuning.PlannerStepsPerSeason);
        }
        Assert.Equal(3, f.Rollouts);
    }

    [Fact]
    public void A_soft_milestone_rewards_forecast_completion_only_while_it_has_deadline_slack()
    {
        Assert.Equal(Fix64.FromInt(12), ForecastMilestoneObjective.Evaluate(
            targetDoneStep: 68, deadlineStep: 100, downstreamLeadSteps: 20, fadeSteps: 12, value: Fix64.FromInt(12)));
        Assert.Equal(Fix64.FromInt(6), ForecastMilestoneObjective.Evaluate(
            targetDoneStep: 74, deadlineStep: 100, downstreamLeadSteps: 20, fadeSteps: 12, value: Fix64.FromInt(12)));
        Assert.Equal(Fix64.Zero, ForecastMilestoneObjective.Evaluate(
            targetDoneStep: 80, deadlineStep: 100, downstreamLeadSteps: 20, fadeSteps: 12, value: Fix64.FromInt(12)));
        Assert.Equal(Fix64.Zero, ForecastMilestoneObjective.Evaluate(
            targetDoneStep: 81, deadlineStep: 100, downstreamLeadSteps: 20, fadeSteps: 12, value: Fix64.FromInt(12)));
        Assert.Equal(Fix64.Zero, ForecastMilestoneObjective.Evaluate(
            targetDoneStep: -1, deadlineStep: 100, downstreamLeadSteps: 20, fadeSteps: 12, value: Fix64.FromInt(12)));
    }

    [Fact]
    public void A_forecast_milestone_adds_score_for_an_on_time_target_completion()
    {
        ForecastStart start = Minute8.Value.Start;
        ForecastCatalog catalog = start.Catalog;
        int target = catalog.Numeric.First(p => !start.Done[p] && !start.SeenBlocked[p] &&
            catalog.Era[p] <= start.Era && catalog.Requires[p].All(required => start.Done[required]) &&
            (catalog.RequiresAny[p].Length == 0 || catalog.RequiresAny[p].Any(required => start.Done[required])));
        var forecast = new ResearchForecast(catalog, ForecastTuning.PlannerStepsPerSeason);
        forecast.Prepare(start, 90);
        int[] plan = { target };
        ForecastResult baseline = forecast.Run(plan, promoteKeystone: true);
        int targetStep = forecast.DoneAt[target];
        Assert.True(targetStep >= 0, "the selected available target should complete in the rollout");

        var valuation = new ForecastValuation(catalog.Count);
        valuation.Milestones.Add(new ForecastMilestoneObjective(target, DeadlineProject: -1,
            DeadlineOffsetSteps: targetStep + 24, DownstreamLeadSteps: 0, FadeSteps: 12, Value: Fix64.FromInt(12)));
        ForecastResult scored = forecast.Run(plan, valuation, promoteKeystone: true);

        Assert.Equal(targetStep, forecast.DoneAt[target]);
        Assert.True(scored.Utility > baseline.Utility);
    }

    [Fact]
    public void An_empty_population_has_no_commons_to_normalize_and_forecast_does_not_overflow()
    {
        var fc = new ForecastCatalog(TestPack.Catalog);
        var start = new ForecastStart(fc);
        start.KnowHowGen[0] = Fix64.One;
        var forecast = new ResearchForecast(fc, ForecastTuning.PlannerStepsPerSeason);

        forecast.Prepare(start, 1);
        ForecastResult result = forecast.Run(ReadOnlySpan<int>.Empty);

        Assert.Equal(Fix64.Zero, forecast.KnowHowUsed);
        Assert.True(result.Utility >= Fix64.Zero);
    }

    [Fact]
    public void A_forecast_crosses_keystones_and_counts_Mastery_by_era()
    {
        // From minute 8 (E1) the Council's own order reaches KEY-2 inside fifteen minutes; every project done is worth at least
        // one Mastery point and E1 projects two (docs/MVP/01 §7.1).
        ForecastStart start = Minute8.Value.Start;
        var f = new ResearchForecast(start.Catalog);
        f.Prepare(start, 60);
        ForecastResult baseline = f.Run(ReadOnlySpan<int>.Empty, promoteKeystone: true);
        Assert.True(baseline.Key2 > 0, "KEY-2 within fifteen minutes of minute 8");
        Assert.True(baseline.Era >= 2);
        Assert.True(baseline.Mastery > Fix64.FromInt(baseline.Completed - 1));
    }

    [Fact]
    public void The_AI_recovers_its_elders_from_its_own_Commons_Insight()
    {
        // The Spark reads only the port and the own view; its estimate of the elders must match research's own count.
        var ctl = CivControl.Ai(Difficulty.Warlord, EconomyArchetype.Sage);
        MatchModel match = ForecastTestKit.Match(20261019, ctl, CivControl.Council, CivControl.Council, CivControl.Council);
        var runner = new SimRunner(match);
        var fc = new ForecastCatalog(TestPack.Catalog);
        foreach (int minutes in new[] { 3, 9 })
        {
            runner.Advance(minutes * ForecastTestKit.TicksPerMinute - runner.Tick);
            AiContext ctx = match.Ai!.SeatOf(0)!.Context;
            var start = new ForecastStart(fc);
            start.CaptureResearch(new PortReadout(ctx.Research), 0, EconomyArchetype.Sage);
            ForecastPeople people = start.EstimatePeople(ctx.Own.Population, ctx.Own.Adults, ctx.Own.Settlements.Count);
            InsightInputs exact = match.Research.ForecastInsightInputs(0);
            Assert.InRange((people.Elders - exact.Elders).ToDoubleForDisplay(), -1.0, 1.0);
            Assert.Equal(exact.Adults, people.Adults);
        }
    }
}
