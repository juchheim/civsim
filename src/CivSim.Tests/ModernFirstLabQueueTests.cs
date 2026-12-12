using System.IO;
using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Tests;

public sealed class ModernFirstLabQueueTests
{
    private const ulong Seed = 20261216;
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    private static MatchModel Prepared(out int first, out int second)
    {
        var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel match = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        first = Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == 0);
        second = Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == 1);
        match.Economy.FixtureSetCivilizationAndResidents(second, 0);
        foreach (int settlement in new[] { first, second })
        {
            match.Economy.FixtureSetTier(settlement, 1);
            match.Economy.FixtureAddPeople(settlement, 100, age: 20);
        }
        match.Economy.FixtureComplete(0, "KEY-3", "KEY-8", "LRN-12");
        return match;
    }

    [Fact]
    public void Automatic_selection_serializes_the_first_lab_until_completion_but_player_focus_can_override()
    {
        MatchModel match = Prepared(out int first, out int second);
        LivingEconomyModel economy = match.Economy;
        int lab = economy.FixtureIronKindOf("research_laboratory");

        Assert.Equal(lab, economy.FixtureRunIronBuildWants(first).Kind);

        // A zero-progress current build still owns the single first-lab slot.
        economy.FixtureStartIronBuild(first, "research_laboratory");
        Assert.NotEqual(lab, economy.FixtureRunIronBuildWants(second).Kind);

        // Shelving positive work retains ownership and prevents a second material queue.
        economy.FixtureSetIronBuild(first, "research_laboratory", Fix64.One);
        economy.FixtureShelfIronBuild(first);
        Assert.NotEqual(lab, economy.FixtureRunIronBuildWants(second).Kind);

        // The player build focus remains an explicit override of autonomous selection.
        economy.Step(0, new[]
        {
            PlayerCommands.SetBuildFocus(0, 0, second, LivingEconomyModel.FocusCode.Iron(lab)),
        });
        Assert.Equal(lab, economy.FixtureRunIronBuildWants(second).Kind);

        int extendedFocusCode = LivingEconomyModel.FocusCode.Iron(lab);
        using var snapshot = new MemoryStream();
        using (var writer = new BinaryWriter(snapshot, System.Text.Encoding.UTF8, leaveOpen: true)) match.WriteSnapshot(writer);
        var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
        MatchModel restored = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        snapshot.Position = 0;
        using (var reader = new BinaryReader(snapshot)) restored.ReadSnapshot(reader);
        Assert.Equal(extendedFocusCode, restored.Economy.BuildFocusAt(second, out bool restoredSkip));
        Assert.False(restoredSkip);
        Assert.Equal(lab, restored.Economy.FixtureRunIronBuildWants(second).Kind);

        economy.Step(1, new[] { PlayerCommands.ClearBuildFocus(1, 0, second) });
        economy.FixtureDropIronBuild(second);
        // Once the first lab exists, normal AI selection can start another.
        economy.FixtureCompleteIron(first, "research_laboratory");
        Assert.Equal(lab, economy.FixtureRunIronBuildWants(second).Kind);
    }

    [Fact]
    public void First_lab_guard_is_inactive_outside_Modern()
    {
        int LegacyChoice(bool firstLabInProgress)
        {
            var controls = Seats.Select(archetype => CivControl.Ai(Difficulty.Warlord, archetype)).ToArray();
            MatchModel match = MatchModel.Create(Seed + 1, TestPack.Pack, WorldGenerator.Generate(Seed + 1), Seats, controls,
                rules: ChapterRules.Iron);
            int first = Enumerable.Range(0, match.Economy.SettlementCount)
                .First(settlement => match.Economy.SettlementLite(settlement).Civilization == 0);
            int second = Enumerable.Range(0, match.Economy.SettlementCount)
                .First(settlement => match.Economy.SettlementLite(settlement).Civilization == 1);
            match.Economy.FixtureSetCivilizationAndResidents(second, 0);
            match.Economy.FixtureComplete(0, "KEY-3", "LRN-12");
            if (firstLabInProgress) match.Economy.FixtureSetIronBuild(first, "research_laboratory", Fix64.One);
            return match.Economy.FixtureRunIronBuildWants(second).Kind;
        }

        Assert.Equal(LegacyChoice(firstLabInProgress: false), LegacyChoice(firstLabInProgress: true));
    }
}
