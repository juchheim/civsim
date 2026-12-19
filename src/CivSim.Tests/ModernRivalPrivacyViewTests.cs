using System.Linq;
using CivSim.Sim.Ai;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.View;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Tests;

/// <summary>Modern public skyline cues never expose a rival's private town operations or stores.</summary>
public sealed class ModernRivalPrivacyViewTests
{
    [Fact]
    public void Visible_rival_airfield_uses_public_skyline_while_private_stocks_and_operations_stay_hidden()
    {
        const ulong seed = 20261219;
        EconomyArchetype[] seats =
            { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, seats.Length).ToArray();
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGenerator.Generate(seed), seats, controls,
            rules: ChapterRules.Modern);

        int rivalTown = Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == 1);
        int viewerTown = Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == 0);
        int viewerTile = match.Economy.SettlementLite(viewerTown).SiteTile;
        int worldWidth = match.Economy.FixtureWorldWidth;
        int rivalTile = Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
            .Where(tile => match.Economy.FixtureIsHabitableSite(tile) &&
                HexGrid.Distance(viewerTile, tile, worldWidth) is >= 2 and <= 5 &&
                Enumerable.Range(0, match.Economy.SettlementCount)
                    .All(settlement => settlement == rivalTown || match.Economy.SettlementLite(settlement).SiteTile != tile))
            .OrderBy(tile => HexGrid.Distance(viewerTile, tile, worldWidth))
            .ThenBy(tile => tile)
            .First();
        match.Economy.FixtureMoveSite(rivalTown, rivalTile);
        match.Economy.FixtureComplete(1, "KEY-8", "TRN-15");
        match.Economy.FixtureSetIronWork(rivalTown, "airfield", 1);
        match.Economy.FixtureAddPeople(rivalTown, 20, age: 30);
        match.Economy.FixtureSetOperatorRoles(rivalTown, 1);
        SetStock(match, rivalTown, "G-FUEL", Fix64.FromInt(37));
        SetStock(match, rivalTown, "G-CRUDE", Fix64.FromInt(23));
        SetStock(match, rivalTown, "G-SILICON", Fix64.FromInt(11));
        SetStock(match, rivalTown, "G-TRANSISTOR", Fix64.FromInt(7));
        SetStock(match, rivalTown, "G-WARHEAD", Fix64.One);

        match.Politics.ForceContact(0, 1);
        match.Politics.FixtureReveal(0, rivalTile);
        var frame = new MatchFrame();
        new FrameBuilder(match, 0).Build(match, frame);

        int row = Enumerable.Range(0, frame.SettlementCount)
            .First(index => frame.SettlementIndex[index] == rivalTown);
        Assert.Equal((byte)TileVisibility.Visible, frame.Visibility[rivalTile]);
        Assert.True((match.Economy.ModernOperatingFlagsAt(rivalTown) & (1 << 6)) != 0,
            "The rival airfield should be operational in the simulation fixture.");
        Assert.True((frame.Modern.SettlementSkylineFlags[row] & ModernFrame.SkylineAirfield) != 0,
            "The visible public skyline byte should retain the rival airfield cue.");

        Assert.Equal((ushort)0, frame.Modern.SettlementOperatingFlags[row]);
        Assert.Equal((byte)0, frame.Modern.SettlementGridCoveragePercent[row]);
        Assert.Equal(-1, frame.Modern.SettlementGridLineCutTile[row]);
        Assert.Equal(0, frame.Modern.SettlementGridFuelUsedRaw[row]);
        Assert.Equal(0, frame.Modern.SettlementCrudeOilLitres[row]);
        Assert.Equal(0, frame.Modern.SettlementRefinedFuelLitres[row]);
        Assert.Equal(0, frame.Modern.SettlementSiliconStockRaw[row]);
        Assert.Equal(0, frame.Modern.SettlementTransistorStockRaw[row]);
        Assert.Equal((byte)0, frame.Modern.SettlementComputingCenterBuilt[row]);
        Assert.Equal(0, frame.Modern.SettlementEmissions[row]);

        Assert.True(match.Politics.NuclearWarheadCount(1) >= Fix64.One,
            "The rival should hold a warhead that the viewer frame does not publish.");
        Assert.Equal(0, frame.Modern.NuclearWarheadCountRaw);
        Assert.Equal((byte)0, frame.CivNuclearWarheadsKnown[1]);
        Assert.Equal(0, frame.CivNuclearWarheads[1]);
        Assert.Equal(0, frame.Modern.RefinedFuelLitres);
        Assert.Equal(0, frame.Modern.CrudeOilLitres);
        Assert.Equal(0, frame.Modern.SiliconStockRaw);
        Assert.Equal(0, frame.Modern.TransistorStockRaw);
    }

    private static void SetStock(MatchModel match, int settlement, string good, Fix64 desired)
        => match.Economy.FixtureStock(settlement, good, desired - match.Economy.GoodStock(settlement, good));
}
