using System;
using System.Collections.Generic;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.Research;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>Where controlled fuel-fixture forest is placed relative to the settlement's radius-3 cutting area.</summary>
public enum FuelForestPlacement
{
    /// <summary>Tiles lie within radius 3, so no charcoal haul is needed.</summary>
    Nearby,
    /// <summary>Tiles lie at radii 4–8, so charcoal requires hauling within the default reach.</summary>
    HaulOnly,
    /// <summary>Tiles lie at radii 9–12, so charcoal requires the cart-extended reach.</summary>
    CartOnly,
}

/// <summary>Controlled terrain and water profiles for the Fief food oracle's five geography fixtures.</summary>
internal enum FiefLandGeography
{
    NonRiver,
    River,
    Hill,
    Inland,
    Coastal,
}

/// <summary>
/// The economy fixture of docs/MVP/22 §16 B12 and B13 (the live counterpart of <c>metal_sim.py</c>): one settlement of a
/// given size on a generated map, its radius-3 range given 13 forest tiles of 30 L (22 §5.5), a copper-ore surface
/// deposit, a tin placer and a deep arsenical deposit in range, every E0–E2 project plus KEY-3 and the metal projects
/// done, fed from outside to prevent starvation. Fixed-population fixtures can freeze demography explicitly. Fixture
/// state only; never part of a match.
/// </summary>
internal sealed class BronzeFixture
{
    public const int Settlement = 0;
    public LivingEconomyModel Economy { get; }
    public int CopperTile { get; }
    public int TinTile { get; }
    public int ArsenicTile { get; }
    public int SaltpeterTile { get; private set; } = -1;
    public int SulfurTile { get; private set; } = -1;
    /// <summary>A surface copper deposit beyond the range (5–6 tiles out), for mining camps; -1 when the map has no land there.</summary>
    public int CampTile { get; }
    public int[] ForestTiles { get; }
    /// <summary>A surface iron deposit on own land four tiles out (beyond the settlement's range of 3, inside mining reach) when built with <c>CreateIronWithCamp</c>; otherwise -1.</summary>
    public int IronTile { get; private set; } = -1;
    /// <summary>The hillside tile (biome Mountain, no field yield) when built with <c>CreateTerraceScenario</c>; otherwise -1.</summary>
    public int TerraceTile { get; private set; } = -1;
    private long _tick;

    public long Tick => _tick;

    private BronzeFixture(LivingEconomyModel economy, int copper, int tin, int arsenic, int camp, int[] forest)
    {
        Economy = economy; CopperTile = copper; TinTile = tin; ArsenicTile = arsenic; CampTile = camp; ForestTiles = forest;
    }

    /// <param name="people">Settlement size (about 35% adults, 12% elders, the rest children: the live mix of 22 §5.6).</param>
    /// <param name="coppice">Whether WOD-04 Coppicing is known.</param>
    /// <param name="extraProjects">More projects to complete (e.g. MIN-05, WAR-05).</param>
    public static BronzeFixture Create(ContentPack pack, ulong seed, int people, bool coppice, bool tin = true, bool arsenic = true,
        params string[] extraProjects) => Create(pack, seed, people, coppice, tin, arsenic, shaftMining: true, extraProjects);

    public static BronzeFixture Create(ContentPack pack, ulong seed, int people, bool coppice, bool tin, bool arsenic, bool shaftMining,
        params string[] extraProjects)
        => Create(pack, seed, people, coppice, tin, arsenic, shaftMining, holdPopulation: false, extraProjects);

    public static BronzeFixture Create(ContentPack pack, ulong seed, int people, bool coppice, bool tin, bool arsenic,
        bool shaftMining, bool holdPopulation, params string[] extraProjects)
        => Build(pack, seed, people, coppice, tin, arsenic, shaftMining, holdPopulation, ironChain: false, ironCamp: false, extraProjects);

    /// <summary>The same settlement in an economy that plays the Iron chapter (docs/MVP/25 §3), with Coppicing, tin and arsenic known.</summary>
    public static BronzeFixture CreateIron(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true, ironCamp: false, extraProjects);

    /// <summary>
    /// An Iron-chapter settlement with no iron in range and one surface iron deposit on own land four tiles out, for iron-camp fixtures. Any iron
    /// world generation placed within four tiles is removed so the camp tile is the only source.
    /// </summary>
    public static BronzeFixture CreateIronWithCamp(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => CreateWithIronTile(pack, seed, people, ironChain: true, extraProjects);

    /// <summary>The same camp settlement in the Faith &amp; Fief chapter (which contains the Iron chain), for the E5 systems.</summary>
    public static BronzeFixture CreateFiefWithCamp(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true, ironCamp: true,
            extraProjects, fiefChain: true);

    /// <summary>
    /// The camp settlement in the Discovery chapter (which contains the Faith &amp; Fief chain), with one own coal deposit three tiles out: no saltpeter
    /// or sulfur, and the camp tile left as copper. For the coal, coke and steam systems of docs/MVP/38 §5.1.
    /// </summary>
    public static BronzeFixture CreateDiscoveryWithCoal(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true, ironCamp: true,
            extraProjects, fiefChain: true, discoveryChain: true, coalDeposit: true);

    /// <summary>The Discovery camp settlement with its coal seam at depth tier 3, the depth that floods without a pumping engine (docs/MVP/38 §5.1).</summary>
    public static BronzeFixture CreateDiscoveryWithDeepCoal(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true, ironCamp: true,
            extraProjects, fiefChain: true, discoveryChain: true, coalDeposit: true, coalDepth: 3);

    /// <summary>The camp settlement in the Industry chapter (which contains the Discovery chain) with one own coal deposit three tiles out, for the E7 steam, iron and mining systems (docs/MVP/41 §5.1).</summary>
    public static BronzeFixture CreateIndustryWithCoal(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true, ironCamp: true,
            extraProjects, fiefChain: true, discoveryChain: true, coalDeposit: true, industryChain: true);

    /// <summary>The Industry camp settlement with its coal seam at depth tier 3 (it floods without a pumping engine).</summary>
    public static BronzeFixture CreateIndustryWithDeepCoal(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true, ironCamp: true,
            extraProjects, fiefChain: true, discoveryChain: true, coalDeposit: true, coalDepth: 3, industryChain: true);

    /// <summary>The Discovery camp settlement with no coal deposit anywhere near, for the towns that must keep the Fief furnace.</summary>
    public static BronzeFixture CreateDiscoveryWithoutCoal(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true, ironCamp: true,
            extraProjects, fiefChain: true, discoveryChain: true, coalDeposit: false);

    /// <summary>The Faith &amp; Fief camp settlement with a coal deposit on own land: outside Discovery coal must stay inert.</summary>
    public static BronzeFixture CreateFiefWithCoalDeposit(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true, ironCamp: true,
            extraProjects, fiefChain: true, coalDeposit: true);

    public static BronzeFixture CreateFiefWithPowderDeposits(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true,
            ironCamp: true, extraProjects, fiefChain: true, fiefChemistryDeposits: true);

    public static BronzeFixture CreateFiefWithPowderCamp(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true,
            ironCamp: true, extraProjects, fiefChain: true, fiefChemistryDeposits: true, fiefChemistryCamp: true);

    public static BronzeFixture CreateIronWithPowderDeposits(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false,
            ironChain: true, ironCamp: true, extraProjects, fiefChemistryDeposits: true);

    public static BronzeFixture CreateBronzeWithPowderDeposits(ContentPack pack, ulong seed, int people, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false,
            ironChain: false, ironCamp: false, extraProjects, fiefChemistryDeposits: true);

    /// <summary>A controlled Fief food fixture with one of the five land and water profiles used by F-T4.</summary>
    public static BronzeFixture CreateFiefLandGeography(ContentPack pack, ulong seed, int people, FiefLandGeography geography,
        params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain: true,
            ironCamp: true, extraProjects, fiefChain: true, landGeography: geography);

    /// <summary>The iron-camp settlement in either chapter, so a Bronze economy can be compared against the Iron one on the same world.</summary>
    public static BronzeFixture CreateWithIronTile(ContentPack pack, ulong seed, int people, bool ironChain, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain, ironCamp: true, extraProjects);

    /// <summary>
    /// A settlement for the fuel check (docs/MVP/25 I-T6): either chapter, with an iron camp site four tiles out, Coppicing known or not, and
    /// <paramref name="forestTiles"/> forested tiles in range (13 in the other fixtures; fewer is a low-wood start).
    /// </summary>
    public static BronzeFixture CreateFuelScenario(ContentPack pack, ulong seed, int people, bool ironChain, bool coppice, int forestTiles,
        params string[] extraProjects)
        => Build(pack, seed, people, coppice, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain, ironCamp: true,
            extraProjects, forestTiles);

    /// <summary>The fixed-population form of <see cref="CreateFuelScenario"/>, for steady-state fuel and forest-flow screens.</summary>
    public static BronzeFixture CreateFixedPopulationFuelScenario(ContentPack pack, ulong seed, int people, bool ironChain, bool coppice, int forestTiles,
        params string[] extraProjects)
        => Build(pack, seed, people, coppice, tin: true, arsenic: true, shaftMining: true, holdPopulation: true, ironChain, ironCamp: true,
            extraProjects, forestTiles);

    /// <summary>A fixed-population Fief fixture for WP-E5-5's furnace fuel gate, with a controlled low-wood start.</summary>
    public static BronzeFixture CreateFixedPopulationFiefFuelScenario(ContentPack pack, ulong seed, int people, bool coppice, int forestTiles,
        params string[] extraProjects)
        => Build(pack, seed, people, coppice, tin: true, arsenic: true, shaftMining: true, holdPopulation: true, ironChain: true,
            ironCamp: true, extraProjects, forestTiles, fiefChain: true);

    /// <summary>A fixed-population spatial counterfactual with forest at a controlled distance from the settlement.</summary>
    public static BronzeFixture CreateFixedPopulationSpatialFuelScenario(ContentPack pack, ulong seed, int people, bool ironChain,
        bool coppice, int forestTiles, FuelForestPlacement placement, params string[] extraProjects)
        => Build(pack, seed, people, coppice, tin: true, arsenic: true, shaftMining: true, holdPopulation: true, ironChain, ironCamp: true,
            extraProjects, forestTiles, fuelForestPlacement: placement);

    /// <summary>A settlement with one hillside in range, for terrace fixtures, in either chapter.</summary>
    public static BronzeFixture CreateTerraceScenario(ContentPack pack, ulong seed, int people, bool ironChain, params string[] extraProjects)
        => Build(pack, seed, people, coppice: true, tin: true, arsenic: true, shaftMining: true, holdPopulation: false, ironChain, ironCamp: false,
            extraProjects, forestCount: 13, terrace: true);

    private static BronzeFixture Build(ContentPack pack, ulong seed, int people, bool coppice, bool tin, bool arsenic,
        bool shaftMining, bool holdPopulation, bool ironChain, bool ironCamp, string[] extraProjects, int forestCount = 13,
        bool terrace = false, FuelForestPlacement? fuelForestPlacement = null, bool fiefChain = false,
        FiefLandGeography? landGeography = null, bool fiefChemistryDeposits = false, bool fiefChemistryCamp = false,
        bool discoveryChain = false, bool coalDeposit = false, byte coalDepth = 1, bool industryChain = false)
    {
        GeneratedWorld generated = WorldGenerator.Generate(seed);
        WorldEconomyInput source = WorldEconomyInput.FromGeneratedWorld(generated);
        int start = source.StartingTile(0);
        var range = new List<int>();
        for (int t = 0; t < source.TileCount; t++)
        {
            int d = HexGrid.Distance(start, t, source.Width);
            if (d >= 1 && d <= 3 && source.Tile(t).BiomeId is not ((int)Biome.Ocean or (int)Biome.Coast)) range.Add(t);
        }
        range.Sort((a, b) =>
        {
            int da = HexGrid.Distance(start, a, source.Width), db = HexGrid.Distance(start, b, source.Width);
            return da != db ? db.CompareTo(da) : a.CompareTo(b);
        });
        if (range.Count < 16) throw new InvalidOperationException("The fixture start needs at least 16 land tiles in range.");
        int copper = range[0], tinTile = range[1], arsenicTile = range[2];
        var tiles = new WorldEconomyTile[source.TileCount];
        var deposits = new WorldDeposit[source.TileCount];
        for (int t = 0; t < tiles.Length; t++) { tiles[t] = source.Tile(t); deposits[t] = source.Deposit(t); }
        // The range's deposits are the fixture's own: clear the generated ones so only the three below count.
        foreach (int t in range) if (deposits[t].Kind is DepositKind.CopperOre or DepositKind.ArsenicalCopper or DepositKind.Tin) deposits[t] = default;
        deposits[copper] = new WorldDeposit(DepositKind.CopperOre, 2, 1);
        if (tin) deposits[tinTile] = new WorldDeposit(DepositKind.Tin, 2, 1);
        if (arsenic) deposits[arsenicTile] = new WorldDeposit(DepositKind.ArsenicalCopper, 2, 2);
        if (fiefChemistryDeposits)
        {
            deposits[range[3]] = new WorldDeposit(DepositKind.Saltpeter, 2, 1);
            deposits[range[4]] = new WorldDeposit(DepositKind.Sulfur, 2, 1);
        }
        int campTile = -1;
        for (int t = 0; t < source.TileCount && campTile < 0; t++)
        {
            int d = HexGrid.Distance(start, t, source.Width);
            if (d is 5 or 6 && source.Tile(t).BiomeId is not ((int)Biome.Ocean or (int)Biome.Coast or (int)Biome.Ice or (int)Biome.Peak))
                campTile = t;
        }
        if (campTile >= 0) deposits[campTile] = new WorldDeposit(DepositKind.CopperOre, 2, 1);
        if (coalDeposit) deposits[range[3]] = new WorldDeposit(DepositKind.Coal, 2, coalDepth);
        if (fiefChemistryDeposits && fiefChemistryCamp && campTile >= 0)
            deposits[campTile] = new WorldDeposit(DepositKind.Saltpeter, 2, 1);
        int ironTile = -1;
        if (ironCamp)
        {
            for (int t = 0; t < source.TileCount; t++)
                if (HexGrid.Distance(start, t, source.Width) <= 4 && deposits[t].Kind == DepositKind.Iron) deposits[t] = default;
            for (int t = 0; t < source.TileCount && ironTile < 0; t++)
                if (t != campTile && HexGrid.Distance(start, t, source.Width) == 4 && deposits[t].Kind == DepositKind.None &&
                    source.Tile(t).BiomeId is not ((int)Biome.Ocean or (int)Biome.Coast or (int)Biome.Ice or (int)Biome.Peak))
                    ironTile = t;
            if (ironTile < 0) throw new InvalidOperationException("The fixture start has no land four tiles out for an iron camp.");
            deposits[ironTile] = new WorldDeposit(DepositKind.Iron, 2, 1);
        }
        int terraceTile = -1;
        if (terrace)
        {
            // One hillside in range that is neither a deposit tile nor forest: the last non-deposit tile of the range outside the core.
            // Outside the reserved core (docs/MVP/31 §3.3): a terrace never stands in ring 1.
            for (int i = range.Count - 1; i >= 3 && terraceTile < 0; i--)
                if ((i >= 16 || range.Count < 17) && HexGrid.Distance(start, range[i], source.Width) > LivingEconomyModel.DefaultSettlementCoreRadius)
                    terraceTile = range[i];
            if (terraceTile < 0) throw new InvalidOperationException("The fixture start has no spare tile for a hillside.");
            tiles[terraceTile] = tiles[terraceTile] with { BiomeId = (int)Biome.Mountain, FieldYieldPerYear = Fix64.Zero, InitialWood = Fix64.Zero };
            deposits[terraceTile] = default;
        }
        var forest = new List<int>();
        if (fuelForestPlacement is { } placement)
        {
            int minDistance = placement switch
            {
                FuelForestPlacement.Nearby => 1,
                FuelForestPlacement.HaulOnly => 4,
                FuelForestPlacement.CartOnly => 9,
                _ => throw new ArgumentOutOfRangeException(nameof(fuelForestPlacement)),
            };
            int maxDistance = placement switch
            {
                FuelForestPlacement.Nearby => 3,
                FuelForestPlacement.HaulOnly => 8,
                FuelForestPlacement.CartOnly => 12,
                _ => throw new ArgumentOutOfRangeException(nameof(fuelForestPlacement)),
            };
            var candidates = new List<(int Tile, int Distance)>();
            for (int t = 0; t < tiles.Length; t++)
            {
                int d = HexGrid.Distance(start, t, source.Width);
                bool land = tiles[t].BiomeId is not ((int)Biome.Ocean or (int)Biome.Coast or (int)Biome.Ice or (int)Biome.Peak);
                if (d <= 12 && land)
                    tiles[t] = tiles[t] with { InitialWood = Fix64.Zero, WoodGrowthPerYear = Fix64.Zero };
                if (d >= minDistance && d <= maxDistance && land && deposits[t].Kind == DepositKind.None)
                    candidates.Add((t, d));
            }
            candidates.Sort((a, b) => a.Distance != b.Distance ? b.Distance.CompareTo(a.Distance) : a.Tile.CompareTo(b.Tile));
            if (candidates.Count < forestCount)
                throw new InvalidOperationException($"The fixture start needs {forestCount} land tiles at radii {minDistance}–{maxDistance}.");
            for (int i = 0; i < forestCount; i++) forest.Add(candidates[i].Tile);
            foreach (int t in forest)
                tiles[t] = tiles[t] with { BiomeId = (int)Biome.TemperateForest, InitialWood = Fix64.FromInt(30), WoodGrowthPerYear = Fix64.FromInt(2) };
        }
        else
        {
            for (int i = 3; i < range.Count && forest.Count < forestCount; i++) forest.Add(range[i]);
            forest.Remove(terraceTile);
            foreach (int t in range)
                if (!forest.Contains(t) && tiles[t].InitialWood >= Fix64.FromInt(15)) tiles[t] = tiles[t] with { InitialWood = Fix64.FromInt(4) };
            foreach (int t in forest)
                tiles[t] = tiles[t] with { BiomeId = (int)Biome.TemperateForest, InitialWood = Fix64.FromInt(30), WoodGrowthPerYear = Fix64.FromInt(2) };
        }
        if (landGeography is { } geography) ConfigureFiefLandGeography(tiles, range, geography);
        var starts = new int[source.CivilizationCount];
        for (int c = 0; c < starts.Length; c++) starts[c] = source.StartingTile(c);
        var world = new WorldEconomyInput(source.Width, source.Height, tiles, starts, source.Herds, deposits);
        var content = EconomyContent.FromPack(pack);
        ChapterMode contentFingerprintMode = industryChain ? ChapterMode.Industry : discoveryChain ? ChapterMode.Discovery : fiefChain ? ChapterMode.Fief : ironChain ? ChapterMode.Iron : ChapterMode.Bronze;
        var economy = new LivingEconomyModel(seed, content, world, ReadOnlySpan<EconomyArchetype>.Empty,
            contentFingerprintMode: contentFingerprintMode)
        {
            FixtureHoldSettlements = true,
            FixtureHoldPopulation = holdPopulation,
            IronChain = ironChain,
            FiefChain = fiefChain,
            DiscoveryChain = discoveryChain,
            IndustryChain = industryChain,
        };

        var projects = new List<string>();
        foreach (EconomyProject p in content.Projects)
            if (p.Era <= 2 && (coppice || p.Id != "WOD-04")) projects.Add(p.Id);
        projects.AddRange(new[] { "KEY-3", "MET-03", "MET-04", "MET-05", "FIR-09" });
        if (shaftMining) projects.Add("MIN-04");
        projects.AddRange(extraProjects);
        economy.FixtureComplete(0, projects.ToArray());

        // Ages as the live E3 mix (22 §5.6): 35% adults of 14-44, 12% elders, the rest children of 0-13, the founding band included.
        int adults = people * 35 / 100, elders = people * 12 / 100;
        int children = Math.Max(0, people - adults - elders);
        int have = economy.Population(economy.SettlementLite(Settlement).Id);
        for (int i = 0; i < adults - 8; i++) economy.FixtureAddPeople(Settlement, 1, 14 + i * 31 / Math.Max(1, adults - 8));
        for (int i = 0; i < elders - 2; i++) economy.FixtureAddPeople(Settlement, 1, 45 + i * 15 / Math.Max(1, elders - 2));
        for (int i = 0; i < children - 2; i++) economy.FixtureAddPeople(Settlement, 1, i * 14 / Math.Max(1, children - 2));
        _ = have;
        // The forge (MET-03), furnaces (FIR-07, FIR-09) and mine heads (MIN-04) come before MET-05 in research, so the fixture
        // starts with them: the clock of T18 starts at the re-kit, not at the first forge.
        economy.FixtureBuild(Settlement, "forge");
        economy.FixtureBuild(Settlement, "kiln");
        economy.FixtureBuild(Settlement, "smelter");
        economy.FixtureBuild(Settlement, "mine_head", copper);
        economy.FixtureBuild(Settlement, "mine_head", tinTile);
        if (shaftMining) economy.FixtureBuild(Settlement, "mine_head", arsenicTile);
        economy.FixtureStock(Settlement, "G-STONE", Fix64.FromInt(20));
        economy.FixtureStock(Settlement, "G-CLAY", Fix64.FromInt(12));
        economy.FixtureStock(Settlement, "G-LEATHER", Fix64.FromInt(4));
        economy.FixtureStock(Settlement, "G-WOOD", Fix64.FromInt(20));
        return new BronzeFixture(economy, copper, tinTile, arsenicTile, campTile, forest.ToArray())
        {
            IronTile = ironTile, TerraceTile = terraceTile,
            SaltpeterTile = fiefChemistryDeposits ? (fiefChemistryCamp && campTile >= 0 ? campTile : range[3]) : -1,
            SulfurTile = fiefChemistryDeposits ? range[4] : -1,
        };
    }

    private static void ConfigureFiefLandGeography(WorldEconomyTile[] tiles, List<int> range, FiefLandGeography geography)
    {
        Fix64 soil = geography switch
        {
            FiefLandGeography.NonRiver => Fix64.Parse("0.70"),
            FiefLandGeography.River => Fix64.Parse("0.85"),
            FiefLandGeography.Hill => Fix64.Parse("0.45"),
            FiefLandGeography.Inland => Fix64.Parse("0.65"),
            FiefLandGeography.Coastal => Fix64.Parse("0.55"),
            _ => throw new ArgumentOutOfRangeException(nameof(geography)),
        };
        Fix64 forageFactor = geography == FiefLandGeography.Inland ? Fix64.Half : Fix64.One;

        foreach (int tile in range)
        {
            WorldEconomyTile input = tiles[tile];
            bool coast = geography == FiefLandGeography.Coastal && tile == range[0];
            bool river = geography == FiefLandGeography.River;
            Fix64 fish = river ? Fix64.Parse("4.8") : coast ? Fix64.FromInt(6) : Fix64.Zero;
            tiles[tile] = input with
            {
                BiomeId = (int)Biome.GrasslandSteppe,
                SoilFertility = soil,
                FieldYieldPerYear = soil * Fix64.FromInt(4),
                InitialForage = input.InitialForage * forageFactor,
                SpringForage = input.SpringForage * forageFactor,
                SummerForage = input.SummerForage * forageFactor,
                AutumnForage = input.AutumnForage * forageFactor,
                WinterForage = input.WinterForage * forageFactor,
                River = river,
                Lake = false,
                Coast = coast,
                FreshWater = river,
                SalmonRun = false,
                InitialFish = fish / Fix64.FromInt(2),
                FishGrowthPerYear = fish,
                Elevation = geography == FiefLandGeography.Hill ? (byte)170 : (byte)100,
            };
        }
    }

    /// <summary>Runs whole seasons, topping the stores up to a season of food before each so the settlement neither starves nor splits.</summary>
    public void RunSeasons(int seasons)
    {
        for (int s = 0; s < seasons; s++)
        {
            int pop = Economy.Population(Economy.SettlementLite(Settlement).Id);
            Fix64 food = Economy.FoodStores(Settlement);
            // A season and a fifth of food: enough not to starve, not so much that the planner frees food labor (stores ≥ 2× need).
            Fix64 target = Fix64.FromInt(pop) * Fix64.FromRatio(6, 5);
            if (food < target) Economy.FixtureStock(Settlement, "G-GRAIN", target - food);
            for (int t = 0; t < LivingEconomyModel.SeasonTicks; t++) Economy.Step(_tick++, ReadOnlySpan<Command>.Empty);
        }
    }

    /// <summary>Runs one tick carrying a player command (fixture only).</summary>
    public void Apply(Command command) => Economy.Step(_tick++, new[] { command });

    /// <summary>Runs whole seasons without adding external food; used to make shortage fixtures reproducible.</summary>
    public void RunSeasonsWithoutFoodTopUp(int seasons)
    {
        for (int s = 0; s < seasons; s++)
            for (int t = 0; t < LivingEconomyModel.SeasonTicks; t++) Economy.Step(_tick++, ReadOnlySpan<Command>.Empty);
    }

    /// <summary>Share of the settlement's adults (14+) carrying a bronze kit (rung 6).</summary>
    public Fix64 BronzeShare()
    {
        MetalReadout m = Economy.Metal(Settlement);
        return m.Adults == 0 ? Fix64.Zero : Fix64.FromInt(m.Kits9 + m.Kits10) / m.Adults;
    }

    /// <summary>Standing wood on the fixture's forest tiles.</summary>
    public Fix64 StandingWood()
    {
        Fix64 total = Fix64.Zero;
        foreach (int t in ForestTiles) total += Economy.StandingWood(t);
        return total;
    }
}
