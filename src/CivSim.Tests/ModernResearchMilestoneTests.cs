using CivSim.Sim.Ai;
using CivSim.Sim.Ai.Forecast;
using CivSim.Sim.Numerics;

namespace CivSim.Tests;

public sealed class ModernResearchMilestoneTests
{
    [Fact]
    public void Spark_wires_soft_oil_and_electronics_objectives_only_in_Modern_E8()
    {
        var catalog = new ForecastCatalog(TestPack.Catalog, ceilingEra: 12, modernOilKey8Prerequisites: true);
        int min13 = catalog.Catalog.IndexOf("MIN-13");
        int lrn12 = catalog.Catalog.IndexOf("LRN-12");
        int key9 = catalog.Catalog.IndexOf("KEY-9");
        Assert.All(new[] { min13, lrn12, key9 }, index => Assert.True(index >= 0));
        // The shared test catalog intentionally keeps E8 draft. Mark the three catalog entries numeric in this isolated
        // wiring fixture; no research forecast or game rules are run with this synthetic catalog state.
        catalog.IsNumeric[min13] = true;
        catalog.IsNumeric[lrn12] = true;
        catalog.IsNumeric[key9] = true;

        var valuation = new ForecastValuation(catalog.Count);
        var done = new bool[catalog.Count];
        ResearchSpark.AddModernMilestoneObjectives(valuation, catalog, isModern: true, era: 8,
            key8Season: 100, currentSeason: 105, stepsPerSeason: 4, done);

        Assert.Equal(2, valuation.Milestones.Count);
        ForecastMilestoneObjective oil = valuation.Milestones[0];
        Assert.Equal(min13, oil.TargetProject);
        Assert.Equal(-1, oil.DeadlineProject);
        Assert.Equal(19 * 4, oil.DeadlineOffsetSteps);
        Assert.Equal(12 * 4, oil.DownstreamLeadSteps);
        Assert.Equal(ModernValue(), oil.Value);

        ForecastMilestoneObjective electronics = valuation.Milestones[1];
        Assert.Equal(lrn12, electronics.TargetProject);
        Assert.Equal(key9, electronics.DeadlineProject);
        Assert.Equal(20 * 4, electronics.DownstreamLeadSteps);
        Assert.Equal(ModernValue(), electronics.Value);

        valuation.Milestones.Clear();
        ResearchSpark.AddModernMilestoneObjectives(valuation, catalog, isModern: true, era: 7,
            key8Season: 100, currentSeason: 105, stepsPerSeason: 4, done);
        Assert.Empty(valuation.Milestones);
        ResearchSpark.AddModernMilestoneObjectives(valuation, catalog, isModern: false, era: 8,
            key8Season: 100, currentSeason: 105, stepsPerSeason: 4, done);
        Assert.Empty(valuation.Milestones);
    }

    private static Fix64 ModernValue() => SparkTuning.ModernMilestoneValue;
}
