using System;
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

/// <summary>Live Modern routes and the visible grid-cut marker used by the E8 world renderer (A-3, docs/MVP/47).</summary>
public sealed class ModernRouteGridViewTests
{
    private const ulong Seed = 20261218;
    private static readonly EconomyArchetype[] Seats =
        { EconomyArchetype.Builder, EconomyArchetype.Grower, EconomyArchetype.Warlord, EconomyArchetype.Sage };

    [Fact]
    public void Live_highway_airfield_and_cut_grid_frame_state_matches_their_operational_conditions()
    {
        CivControl[] controls = Enumerable.Repeat(CivControl.Council, Seats.Length).ToArray();
        MatchModel match = MatchModel.Create(Seed, TestPack.Pack, WorldGenerator.Generate(Seed), Seats, controls,
            rules: ChapterRules.Modern);
        match.Economy.FixtureComplete(0, "KEY-8", "NRG-09", "TRN-14", "TRN-15");

        int capital = Home(match, 0);
        int target = Home(match, 1);
        match.Economy.FixtureSetCivilizationAndResidents(target, 0);
        int capitalTile = match.Economy.SettlementLite(capital).SiteTile;
        int targetTile = FindConnectedTarget(match, capital, target);
        int[] path = HexPath(capitalTile, targetTile, match.Economy.FixtureWorldWidth,
            match.Economy.FixtureWorldTileCount / match.Economy.FixtureWorldWidth);
        Assert.True(path.Length >= 4, $"Expected a visible cut point on the route: {capitalTile}->{targetTile}.");

        SetFuel(match, capital, Fix64.Zero);
        SetFuel(match, target, Fix64.Zero);
        var builder = new FrameBuilder(match, 0);
        var frame = new MatchFrame();
        builder.Build(match, frame);

        Assert.Equal(1, frame.Modern.HighwayRouteCount);
        Assert.Equal((byte)0, frame.Modern.HighwayTrafficVehicleCount[0]); // paved route, no fuel, bare road
        Assert.Equal(0, frame.Modern.AirRouteCount);
        int targetRow = SettlementRow(frame, target);
        Assert.Equal(-1, frame.Modern.SettlementGridLineCutTile[targetRow]);

        SetFuel(match, capital, Fix64.FromRatio(1, 2));
        builder.Build(match, frame);
        Assert.Equal(1, frame.Modern.HighwayRouteCount);
        Assert.Equal((byte)1, frame.Modern.HighwayTrafficVehicleCount[0]);

        match.Economy.FixtureSetIronWork(capital, "airfield", 1);
        match.Economy.FixtureSetIronWork(target, "airfield", 1);
        match.Economy.FixtureSetOperatorRoles(capital, 1);
        match.Economy.FixtureSetOperatorRoles(target, 1);
        SetFuel(match, capital, Fix64.One);
        SetFuel(match, target, Fix64.One);
        builder.Build(match, frame);
        Assert.Equal(1, frame.Modern.AirRouteCount);
        Assert.Equal(capitalTile, frame.Modern.AirRouteFromTile[0]);
        Assert.Equal(targetTile, frame.Modern.AirRouteToTile[0]);
        Assert.Equal((byte)2, frame.Modern.HighwayTrafficVehicleCount[0]);

        int cutTile = path[path.Length / 2];
        Assert.Equal((byte)TileVisibility.Visible, frame.Visibility[cutTile]);
        var rivalClaim = new[] { new ClaimSource(1, cutTile, 0, Fix64.FromInt(10)) };
        match.Politics.Territory.Update(rivalClaim, Array.Empty<ClaimSource>());
        match.Politics.Territory.Update(rivalClaim, Array.Empty<ClaimSource>());
        Assert.Equal(1, match.Politics.Territory.OwnerOf(cutTile));

        builder.Build(match, frame);
        targetRow = SettlementRow(frame, target);
        Assert.Equal(cutTile, frame.Modern.SettlementGridLineCutTile[targetRow]);
        Assert.Equal(1, frame.Modern.HighwayRouteCount); // cut grid wires do not remove the paved highway
        Assert.Equal((byte)1, frame.Modern.HighwayTrafficVehicleCount[0]); // half traffic tokens, still active with fuel
        Assert.Equal(1, frame.Modern.AirRouteCount); // operational airfield pair does not depend on the land grid
    }

    private static int FindConnectedTarget(MatchModel match, int capital, int target)
    {
        int capitalTile = match.Economy.SettlementLite(capital).SiteTile;
        match.Economy.FixtureSetIronWork(target, "highway", 1);
        match.Economy.FixtureSetIronWork(target, "grid_line", 1);
        match.Economy.FixtureSetIronWork(target, "bridge", 1);
        foreach (int tile in Enumerable.Range(0, match.Economy.FixtureWorldTileCount)
                     .Where(tile => match.Economy.FixtureIsHabitableSite(tile) &&
                         HexGrid.Distance(capitalTile, tile, match.Economy.FixtureWorldWidth) is >= 4 and <= 6 &&
                         Enumerable.Range(0, match.Economy.SettlementCount)
                             .All(settlement => match.Economy.SettlementLite(settlement).SiteTile != tile)))
        {
            match.Economy.FixtureMoveSite(target, tile);
            if (match.Economy.ModernGridLineCutTileAt(target) == -1 && match.Economy.ModernHighwayConnectedAt(target))
                return tile;
        }
        throw new InvalidOperationException($"Seed {Seed} had no connected, uncut Modern route site for the live frame fixture.");
    }

    private static void SetFuel(MatchModel match, int settlement, Fix64 amount)
    {
        Fix64 current = match.Economy.RefinedFuelLitres(settlement);
        match.Economy.FixtureStock(settlement, "G-FUEL", amount - current);
    }

    private static int Home(MatchModel match, int civ)
        => Enumerable.Range(0, match.Economy.SettlementCount)
            .First(settlement => match.Economy.SettlementLite(settlement).Civilization == civ);

    private static int SettlementRow(MatchFrame frame, int settlement)
    {
        for (int row = 0; row < frame.SettlementCount; row++)
            if (frame.SettlementIndex[row] == settlement) return row;
        throw new InvalidOperationException($"Settlement {settlement} is missing from the viewer's live frame.");
    }

    private static int[] HexPath(int fromTile, int toTile, int width, int height)
    {
        HexGrid.Coordinates(fromTile, width, out int fromX, out int fromY);
        HexGrid.Coordinates(toTile, width, out int toX, out int toY);
        int fromQ = fromX - (fromY - (fromY & 1)) / 2;
        int toQ = toX - (toY - (toY & 1)) / 2;
        int steps = Math.Max(1, HexGrid.Distance(fromTile, toTile, width));
        long dq = toQ - fromQ, dr = toY - fromY;
        var path = new int[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            long qn = (long)fromQ * steps + dq * i;
            long rn = (long)fromY * steps + dr * i;
            long yn = -qn - rn;
            long q = Round(qn, steps), cubeY = Round(yn, steps), r = Round(rn, steps);
            long qe = Math.Abs(q * steps - qn), ye = Math.Abs(cubeY * steps - yn), re = Math.Abs(r * steps - rn);
            if (qe >= ye && qe >= re) q = -cubeY - r;
            else if (ye >= re) cubeY = -q - r;
            else r = -q - cubeY;
            int row = checked((int)r);
            int column = checked((int)(q + (row - (row & 1)) / 2));
            path[i] = HexGrid.Index(column, row, width, height);
        }
        return path;
    }

    private static long Round(long numerator, int denominator)
    {
        long half = denominator / 2;
        return numerator >= 0 ? (numerator + half) / denominator : -((-numerator + half) / denominator);
    }
}
