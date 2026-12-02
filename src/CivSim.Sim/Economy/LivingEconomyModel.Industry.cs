using System;
using System.IO;
using CivSim.Sim.Core;
using CivSim.Sim.Numerics;
using CivSim.Sim.Randomness;
using CivSim.Sim.World;

namespace CivSim.Sim.Economy;

/// <summary>
/// The Industry chapter's switch on the economy (docs/MVP/41, M14 WP-E7-4). Like <see cref="DiscoveryChain"/> it is set once from the chapter
/// rules; off, the economy is byte-for-byte the Discovery, Fief, Iron or Bronze economy. It contains the Discovery chain: turning it on turns that
/// chain (and so the Faith &amp; Fief and Iron chains) on.
/// <para>
/// **Plumbing only.** No E7 system reads it yet, so an Industry economy plays exactly like a Discovery one. Each E7 system added later gates on this
/// flag and keeps its state in its own snapshot and hash section, written only when the flag is on, as the Discovery state is.
/// </para>
/// </summary>
public sealed partial class LivingEconomyModel
{
    private bool _industryChain;

    /// <summary>True when the match plays the Industry chapter. Setting it also turns the Discovery chain on.</summary>
    public bool IndustryChain
    {
        get => _industryChain;
        init
        {
            _industryChain = value;
            if (value) DiscoveryChain = true;
        }
    }

    // ---- the Industry goods block (docs/MVP/41 §5.1, M14 WP-E7-5 slice 2) -------------------------------------------------------

    /// <summary>
    /// Industry-only goods, in their own per-settlement array and their own snapshot tail (written and hashed only in an Industry match), after the Discovery goods.
    /// Append only; never renumber. Rails are the railway's rolling stock of iron (WP-E7-6); dynamite and cement feed mining and building.
    /// </summary>
    private enum IndustryGood : byte { Rail, Dynamite, Cement, Cable, CoalTar, SynDye, Fert, Canned, Microscope, Rifle, Count }

    private static string IndustryGoodId(IndustryGood good) => good switch
    {
        IndustryGood.Rail => "G-RAIL", IndustryGood.Dynamite => "G-DYNAMITE", IndustryGood.Cement => "G-CEMENT", IndustryGood.Cable => "G-CABLE",
        IndustryGood.CoalTar => "G-COALTAR", IndustryGood.SynDye => "G-SYNDYE", IndustryGood.Fert => "G-FERT", IndustryGood.Canned => "G-CANNED", IndustryGood.Microscope => "G-MICROSCOPE", IndustryGood.Rifle => "G-RIFLE", _ => "",
    };

    private static int IndustrySlotBase => DiscoverySlotBase + (int)DiscoveryGood.Count;
    private static int IndustrySlot(IndustryGood good) => IndustrySlotBase + (int)good;

    private const uint IndustryGoodsSnapshotMagic = 0x4455_4E49; // "INUD" little-endian
    private const ulong IndustryGoodsTag = 0x494E_4455_5354_4752; // "INDUSTGR"

    private Fix64 IndustryStock(SettlementState s, IndustryGood good) => Stock(s, IndustrySlot(good));

    private static bool HasIndustryGoods(SettlementState s)
    {
        if (s.IndustryGoods is not { } goods) return false;
        foreach (Fix64 amount in goods) if (amount != Fix64.Zero) return true;
        return false;
    }

    private void HashIndustryGoods(ref StateHasher hash)
    {
        if (!IndustryChain) return;
        bool any = false;
        for (int i = 0; i < _settlements.Count; i++)
        {
            if (!HasIndustryGoods(_settlements[i])) continue;
            if (!any) { hash.Add(IndustryGoodsTag); any = true; }
            hash.Add(i);
            hash.Add(_settlements[i].IndustryGoods!);
        }
    }

    private void WriteIndustryGoods(BinaryWriter writer)
    {
        if (!IndustryChain) return;
        writer.Write(IndustryGoodsSnapshotMagic);
        int count = 0;
        for (int i = 0; i < _settlements.Count; i++) if (_settlements[i].IndustryGoods is not null) count++;
        writer.Write(count);
        for (int i = 0; i < _settlements.Count; i++)
        {
            if (_settlements[i].IndustryGoods is not { } goods) continue;
            writer.Write(i);
            WriteFixArray(writer, goods);
        }
    }

    private void ReadIndustryGoods(BinaryReader reader)
    {
        if (!IndustryChain) return;
        if (reader.ReadUInt32() != IndustryGoodsSnapshotMagic) throw new InvalidDataException("The snapshot has no Industry goods section.");
        int count = reader.ReadInt32();
        if (count < 0 || count > _settlements.Count) throw new InvalidDataException("Invalid Industry goods settlement count.");
        int previous = -1;
        for (int n = 0; n < count; n++)
        {
            int index = reader.ReadInt32();
            if (index <= previous || index >= _settlements.Count) throw new InvalidDataException("Invalid Industry goods settlement index.");
            previous = index;
            var goods = new Fix64[(int)IndustryGood.Count];
            ReadFixArray(reader, goods);
            foreach (Fix64 amount in goods) if (amount < Fix64.Zero) throw new InvalidDataException("Snapshot contains a negative Industry good stock.");
            _settlements[index].IndustryGoods = goods;
        }
    }

    /// <summary>Tests only: the litres or pieces of an Industry good a settlement holds.</summary>
    internal Fix64 FixtureIndustryGood(int settlementIndex, string goodId)
    {
        for (int g = 0; g < (int)IndustryGood.Count; g++)
            if (IndustryGoodId((IndustryGood)g) == goodId) return IndustryStock(_settlements[settlementIndex], (IndustryGood)g);
        throw new ArgumentException($"No Industry good '{goodId}'.", nameof(goodId));
    }

    // ---- the puddling mill and the Bessemer converter (MET-14, MET-15) -----------------------------------------------------

    /// <summary>Mills of each kind one civilization runs: the first-pass capacity bound (the ledger of e7_power_oracle Part C is far from binding it).</summary>
    private const int MaxPuddlingMills = 3, MaxConverters = 2, MaxGenerators = 3;

    /// <summary>Power units a mill or converter draws a season from the shared ledger once the factory, the grinding and the sawing have theirs (P, docs/MVP/41 §5.1).</summary>
    private static readonly Fix64 MillPowerUnits = Fix64.FromInt(5);

    /// <summary>Engineers a mill or converter needs: the same crew as an engine (the registry's puddler is counted in the engineer role until a role of its own lands).</summary>
    private const int MillCrewSize = EngineersPerEngine;

    private int PuddlingCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.PuddlingMill) : 0;
    private int ConverterCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.BessemerConverter) : 0;
    private int GeneratorCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.GeneratorHouse) : 0;
    private int SteamSawmillCount(SettlementState s) => IndustryChain ? IronWorksCount(s, IronStructure.SteamSawmill) : 0;

    /// <summary>Power units a generator draws a season and the electricity it gives back: 10 in, 8 out (docs/MVP/41 §5.1, P). There is no grid (E8); the electricity is local.</summary>
    private static readonly Fix64 GeneratorPowerUnits = Fix64.FromInt(10), GeneratorElectricity = Fix64.FromInt(8);

    /// <summary>Local electricity a town's running generators make this season (zero outside Industry): the readout the telegraph and the night lights will draw on.</summary>
    internal Fix64 ElectricityUnits(int settlementIndex)
        => IndustryChain && (uint)settlementIndex < (uint)_settlements.Count ? GeneratorElectricity * MillsRunning(_settlements[settlementIndex]).Generators : Fix64.Zero;

    /// <summary>Crews the town's mills and converters ask for (one per standing works) once MET-14 is learned and coal can be had; they are staffed from the engineer role.</summary>
    private int MillCrewsWanted(SettlementState s)
        => IndustryChain && CoalObtainable(s)
            ? (Done(s.Civilization, "MET-14") ? PuddlingCount(s) + ConverterCount(s) : 0) + (Done(s.Civilization, "NRG-08") ? GeneratorCount(s) : 0) + WaterworksCrewsWanted(s)
            : 0;

    /// <summary>
    /// How many mills and converters work this season: crews left over after the engines are crewed (engines first), each taking its power units from what the
    /// ledger has left; puddling mills are served before converters.
    /// </summary>
    private (int Puddling, int Converters, int Generators) MillsRunning(SettlementState s)
    {
        bool mills = Done(s.Civilization, "MET-14"), converters = mills && Done(s.Civilization, "MET-15"), generators = Done(s.Civilization, "NRG-08");
        int puddlingCount = mills ? PuddlingCount(s) : 0, converterCount = converters ? ConverterCount(s) : 0, generatorCount = generators ? GeneratorCount(s) : 0;
        if (puddlingCount + converterCount + generatorCount == 0) return (0, 0, 0);
        if (StrikeOn(s)) { puddlingCount = 0; converterCount = 0; } // a strike idles the mills; the generator house runs on
        int held = EngineersHeld(s);
        int crews = Math.Max(0, held / MillCrewSize - Math.Min(EngineCount(s), held / EngineersPerEngine));
        Fix64 unused = MillPower(s).Unused;
        int puddling = 0, bessemer = 0, generating = 0;
        // Served in this order, each from the ledger's leftover power and the crews left after the engines.
        while (puddling < puddlingCount && crews > 0 && unused >= MillPowerUnits) { puddling++; crews--; unused -= MillPowerUnits; }
        while (bessemer < converterCount && crews > 0 && unused >= MillPowerUnits) { bessemer++; crews--; unused -= MillPowerUnits; }
        while (generating < generatorCount && crews > 0 && unused >= GeneratorPowerUnits && SteamPowerHours(s) >= GeneratorPowerUnits) { generating++; crews--; unused -= GeneratorPowerUnits; }
        return (puddling, bessemer, generating);
    }

    /// <summary>Whether a recipe that needs this works can run now (staffed, powered, learned).</summary>
    private bool IndustryWorksRunning(SettlementState s, string structureId)
    {
        if (!IndustryChain) return false;
        if (structureId == "puddling_mill") return PuddlingCount(s) > 0 && MillsRunning(s).Puddling > 0;
        if (structureId == "bessemer_converter") return ConverterCount(s) > 0 && MillsRunning(s).Converters > 0;
        return false;
    }

    /// <summary>A mill is wanted where iron is smelted or held and the civilization has fewer than its first-pass cap.</summary>
    private bool PuddlingMillWanted(SettlementState s)
        => CivWorksCount(s.Civilization, IronStructure.PuddlingMill) < MaxPuddlingMills &&
           (CokeSmeltingActive(s) || Stock(s, MetalSlot(MetalGood.Iron)) > Fix64.Zero || s.Metal is { Smelters: > 0 });

    private bool ConverterWanted(SettlementState s)
        => CivWorksCount(s.Civilization, IronStructure.BessemerConverter) < MaxConverters && PuddlingCount(s) > 0;

    /// <summary>
    /// What the planner wants of the Industry chain (terminal wants; the recipes back-chain iron and coal): a few litres of wrought iron and a few rails where a
    /// puddling mill works, steel where a converter does, a stock of cement in a town that has learned it, a little dynamite where blasting is learned, and the
    /// coal the works burn on hand so a camp is opened for them. The consumers (railways, rifles, building rows) arrive in later slices.
    /// </summary>
    private void IndustryWants(SettlementState s, MetalPlan plan)
    {
        if (!IndustryChain) return;
        (int puddling, int converters, _) = MillsRunning(s);
        void Want(int slot, int target) { Fix64 t = Fix64.FromInt(target); if (t > Stock(s, slot)) plan.Terminal[slot] = Fix64.Max(plan.Terminal[slot], t); }
        if (puddling > 0)
        {
            Want(SlotOf("G-WROUGHT"), 12 * puddling);
            Want(IndustrySlot(IndustryGood.Rail), 6 * puddling);
            int line = RailTilesNeeded(s.Civilization);                                  // a line the realm wants: its rolling mills make the rails it takes
            if (line > 0 && RealmRails(s.Civilization) < Fix64.FromInt(line)) Want(IndustrySlot(IndustryGood.Rail), Math.Min(40, line + 6));
        }
        if (converters > 0) Want(SlotOf("G-STEEL"), 8 * converters);
        if (Done(s.Civilization, "CHM-09") && s.Civic is { Tier: >= 1 } && s.Structures[(int)Structure.Kiln] > 0) Want(IndustrySlot(IndustryGood.Cement), 12);
        if (Done(s.Civilization, "MIN-12") && Done(s.Civilization, "CHM-11") && s.Civic is { Tier: >= 1 }) Want(IndustrySlot(IndustryGood.Dynamite), 4);
        int works = PuddlingCount(s) + ConverterCount(s);
        if (works > 0 && Done(s.Civilization, "MET-14")) Want(DiscoverySlot(DiscoveryGood.Coal), 20 * works);
        if (Done(s.Civilization, "SEA-14") && (CoalingStationCount(s) > 0 || IronWorksCount(s, IronStructure.Harbor) > 0)) Want(DiscoverySlot(DiscoveryGood.Coal), 8);
        FarmWants(s, (slot, target) => Want(slot, target));
        IroncladWants(s, (slot, target) => Want(slot, target));
        if (Done(s.Civilization, "CER-12") && Population(s.Id) >= 50 && !MicroscopeHeld(s.Civilization)) Want(IndustrySlot(IndustryGood.Microscope), 1); // one microscope in the realm
        if (GasworksCount(s) > 0 && Done(s.Civilization, "CHM-10")) { Want(IndustrySlot(IndustryGood.SynDye), 6); Want(SlotOf("G-DYEDCLOTH"), 6); }
        if (Done(s.Civilization, "COM-19") && IronWorksCount(s, IronStructure.Harbor) > 0 && IsColony(s) && CableCount(s) == 0) Want(IndustrySlot(IndustryGood.Cable), CableLengths);
    }

    /// <summary>Soot a season from the Industry works: each running mill or converter adds what a factory does to its tile and the ring around it (P).</summary>
    private int SootWorks(SettlementState s)
    {
        (int puddling, int converters, _) = MillsRunning(s);
        int steamSaws = SteamSawmillCount(s) > 0 && Done(s.Civilization, "WOD-11") && SteamPowerHours(s) > Fix64.Zero ? SteamSawmillCount(s) : 0;
        return puddling + converters + steamSaws;
    }

    /// <summary>Tests only: the mills and converters running, the engineers held, and the ledger's unused power hours.</summary>
    internal (int Puddling, int Converters, int Engineers, Fix64 Unused, int Generators) FixtureMills(int settlementIndex)
    {
        SettlementState s = _settlements[settlementIndex];
        (int p, int c, int g) = MillsRunning(s);
        return (p, c, EngineersHeld(s), MillPower(s).Unused, g);
    }

    // ---- firedamp, MIN-17 and dynamite (docs/MVP/41 §5.1, M14 WP-E7-5 slice 3) -------------------------------------------------

    private static readonly ulong FiredampStream = Hash64.OfString("economy.firedamp");

    /// <summary>Firedamp chance a deep coal camp rolls each season once MIN-11 has opened the deep seams: 1% (P, e7 docs 41 §5.1).</summary>
    private const int FiredampPerMille = 10;
    /// <summary>MIN-17 (safety lamp and ventilation) cuts the firedamp chance by 80% (P).</summary>
    private const int FiredampPerMilleWithLamps = 2;

    /// <summary>Camps that suffered firedamp this match so far (a diagnostic; not part of the hashed or saved state).</summary>
    internal int FiredampEvents { get; private set; }

    /// <summary>Crew figures struck by firedamp this season, waiting for the death pass of the same season; empty again by the end of it.</summary>
    private readonly System.Collections.Generic.List<long> _firedampVictims = new();

    /// <summary>
    /// The season roll of one camp: a built coal camp on a deep seam (depth tier 3 or more) of a civilization that has MIN-11 rolls a seeded firedamp chance.
    /// On a strike the camp is idle this season (no digging) and a quarter of its crew, at least one, are killed by injury in this season's death pass.
    /// </summary>
    private bool FiredampStrikes(SettlementState s, MiningCampState camp, int season)
    {
        if (!IndustryChain || !camp.Built || !Done(s.Civilization, "MIN-11")) return false;
        WorldDeposit d = _world.Deposit(camp.Tile);
        if (d.Kind != DepositKind.Coal || d.Depth < FloodDepth || _ore[camp.Tile] <= Fix64.Zero) return false;
        int perMille = Done(s.Civilization, "MIN-17") ? FiredampPerMilleWithLamps : FiredampPerMille;
        Pcg32 rng = Pcg32.ForStream(_seed, FiredampStream, (ulong)(uint)camp.Id, season);
        if (!rng.NextChance((uint)perMille, 1000u)) return false;
        int crew = 0;
        foreach (FigureState f in Residents(s.Id)) if (f.Camp == camp.Id) crew++;
        int killed = Math.Max(1, crew / 4), taken = 0;
        foreach (FigureState f in Residents(s.Id))
        {
            if (taken >= killed) break;
            if (f.Camp != camp.Id) continue;
            _firedampVictims.Add(f.Id);
            taken++;
        }
        FiredampEvents++;
        _notes.Add(new IndustryNote(IndustryNoteKind.Firedamp, s.Id, taken));
        return true;
    }

    /// <summary>Dynamite (MIN-12 with CHM-11) is the blasting agent where it is in store; powder remains the fallback.</summary>
    private bool DynamiteBlasting(SettlementState s)
        => IndustryChain && Done(s.Civilization, "MIN-12") && Done(s.Civilization, "CHM-11") &&
           Stock(s, IndustrySlot(IndustryGood.Dynamite)) >= BlastingMinDynamite;

    /// <summary>Dynamite a litre of blasted ore or stone costs: half the powder's, as it is the stronger charge (P).</summary>
    private static readonly Fix64 BlastingDynamitePerLitre = Fix64.FromRatio(1, 100);
    private static readonly Fix64 BlastingMinDynamite = Fix64.FromRatio(1, 20);

    /// <summary>Pays the dynamite for litres dug or quarried under dynamite blasting (all there is, if the store runs short mid-season).</summary>
    private void PayBlastingDynamite(SettlementState s, Fix64 litres)
    {
        if (litres <= Fix64.Zero) return;
        int slot = IndustrySlot(IndustryGood.Dynamite);
        Fix64 pay = Fix64.Min(Stock(s, slot), litres * BlastingDynamitePerLitre);
        if (pay > Fix64.Zero) AddStock(s, slot, -pay);
    }

    /// <summary>Tests only: the crew struck this season (cleared by the death pass), and a direct firedamp roll for one camp.</summary>
    internal int FixtureFiredampVictims => _firedampVictims.Count;
    internal int FixtureCampId(int settlementIndex, int tile)
    {
        foreach (MiningCampState camp in _camps) if (camp.Parent == _settlements[settlementIndex].Id && camp.Tile == tile) return camp.Id;
        return -1;
    }
    internal bool FixtureFiredampStrikes(int settlementIndex, int tile, int season)
    {
        foreach (MiningCampState camp in _camps)
            if (camp.Parent == _settlements[settlementIndex].Id && camp.Tile == tile) return FiredampStrikes(_settlements[settlementIndex], camp, season);
        return false;
    }
    internal void FixtureClearFiredampVictims() => _firedampVictims.Clear();
    internal long[] FixtureFiredampVictimIds() => _firedampVictims.ToArray();
    internal bool FixtureFigureAlive(long figureId)
    {
        foreach (FigureState f in _figures) if (f.Id == figureId) return true;
        return false;
    }
    internal int FixtureCampCrew(int settlementIndex, int tile)
    {
        int campId = FixtureCampId(settlementIndex, tile), n = 0;
        if (campId < 0) return 0;
        foreach (FigureState f in Residents(_settlements[settlementIndex].Id)) if (f.Camp == campId) n++;
        return n;
    }
    internal bool FixtureCampBuilt(int settlementIndex, int tile)
    {
        foreach (MiningCampState camp in _camps) if (camp.Parent == _settlements[settlementIndex].Id && camp.Tile == tile) return camp.Built;
        return false;
    }

    // ---- building and machining rows (docs/MVP/41 §5.1) --------------------------------------------------------------------------

    /// <summary>Cement a large or infrastructure work spends at completion once BLD-14 is learned (P).</summary>
    private static readonly Fix64 CementPerLargeWork = Fix64.FromInt(4);

    /// <summary>BLD-14 reinforced concrete: large and infrastructure works, and the factory, cost 30% less labor while the town holds the cement for them (P).</summary>
    private static readonly Fix64 ConcreteLaborFactor = Fix64.FromRatio(7, 10);

    private bool ConcreteWork(IronSpec spec) => spec.Large || spec.Infrastructure || spec.Name == "factory";

    private Fix64 ConcreteLabor(SettlementState s, IronSpec spec)
        => IndustryChain && Done(s.Civilization, "BLD-14") && ConcreteWork(spec) && Stock(s, IndustrySlot(IndustryGood.Cement)) >= CementPerLargeWork
            ? ConcreteLaborFactor : Fix64.One;

    /// <summary>Spends the cement of a finished large work (all there is, if the store ran short during the work).</summary>
    private void PayConcrete(SettlementState s, IronStructure kind)
    {
        if (!IndustryChain || !Done(s.Civilization, "BLD-14") || !ConcreteWork(IronSpecs[(int)kind])) return;
        int slot = IndustrySlot(IndustryGood.Cement);
        Fix64 pay = Fix64.Min(Stock(s, slot), CementPerLargeWork);
        if (pay > Fix64.Zero) AddStock(s, slot, -pay);
    }

    /// <summary>MEC-11 machine tools raise the factory's craft ceiling from x2 to x3 (docs/MVP/41 §5.1); the multiplier is on the factory's own coverage, never a free stack.</summary>
    private Fix64 FactoryCeilingGain(SettlementState s) => IndustryChain && Done(s.Civilization, "MEC-11") ? Fix64.FromInt(2) : Fix64.One;

    /// <summary>A steam sawmill saws twice as fast as the water mill (WOD-09's x4 becomes x8) and works wherever steam power is held (WOD-11).</summary>
    private bool SteamSawmillWorking(SettlementState s) => SteamSawmillCount(s) > 0 && Done(s.Civilization, "WOD-11") && SteamPowerHours(s) > Fix64.Zero;
}
