using System;
using System.IO;
using System.Linq;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Research;

namespace CivSim.Tests;

/// <summary>
/// The Industry chapter mode (docs/MVP/41, M14 WP-E7-4): a fifth, opt-in mode that contains the Discovery chapter (and so Faith &amp; Fief and Iron),
/// opens E7 after a civilization's own KEY-7, ends on the human's KEY-8 and starts no clock for a rival's. Plumbing only: no E7 system runs yet, and every
/// Bronze, Iron, Fief and Discovery byte, hash and end rule is unchanged (B7-01).
/// </summary>
public class IndustryChapterTests
{
    private const int Season = ResearchSystem.SeasonTicks;
    private const string PromotedE6 = "COM-11"; // requires only COM-10
    private const string PromotedE7 = "NRG-07"; // an E7 row, promoted only to test the era bound

    // ---- the rules, for every mode ---------------------------------------------------------------------

    [Fact]
    public void Industry_rules_open_E7_and_contain_Discovery_Fief_and_Iron()
    {
        ChapterRules i = ChapterRules.Industry;
        Assert.Equal(ChapterMode.Industry, i.Mode);
        Assert.Equal((byte)4, (byte)ChapterMode.Industry);   // appended after Discovery (3); never renumbered
        Assert.Equal(7, i.LastResearchEra);
        Assert.Equal(ResearchSystem.LastResearchEra, i.EconomyMaxEra);
        Assert.True(i.IsIron && i.IsFief && i.IsDiscovery && i.IsIndustry);
        Assert.True(i.HasMode);
        Assert.False(i.HasRivalCountdown);
        Assert.Same(i, ChapterRules.For(ChapterMode.Industry));
    }

    [Fact]
    public void The_flag_table_for_every_mode_is_containment_and_only_Industry_is_Industry()
    {
        // (mode, IsIron, IsFief, IsDiscovery, IsIndustry, HasMode, ceiling, rivalCountdown)
        var table = new (ChapterRules Rules, bool Iron, bool Fief, bool Discovery, bool Industry, bool HasMode, int Ceiling, bool Countdown)[]
        {
            (ChapterRules.Bronze,    false, false, false, false, false, 3, true),
            (ChapterRules.Iron,      true,  false, false, false, true,  4, true),
            (ChapterRules.Fief,      true,  true,  false, false, true,  5, false),
            (ChapterRules.Discovery, true,  true,  true,  false, true,  6, false),
            (ChapterRules.Industry,  true,  true,  true,  true,  true,  7, false),
        };
        foreach (var row in table)
        {
            Assert.Equal(row.Iron, row.Rules.IsIron);
            Assert.Equal(row.Fief, row.Rules.IsFief);
            Assert.Equal(row.Discovery, row.Rules.IsDiscovery);
            Assert.Equal(row.Industry, row.Rules.IsIndustry);
            Assert.Equal(row.HasMode, row.Rules.HasMode);
            Assert.Equal(row.Ceiling, row.Rules.LastResearchEra);
            Assert.Equal(row.Countdown, row.Rules.HasRivalCountdown);
            Assert.Same(row.Rules, ChapterRules.For(row.Rules.Mode));
        }
        foreach (ChapterMode mode in Enum.GetValues<ChapterMode>()) Assert.NotNull(ChapterRules.For(mode)); // every mode has rules
    }

    // ---- the end rule, on a pack where KEY-6, KEY-7, KEY-8 and one E6 and one E7 project are numeric -------

    [Fact]
    public void The_Industry_end_keystone_is_KEY8_and_Industry_with_no_KEY8_has_no_end()
    {
        ResearchCatalog catalog = TestPack.Catalog;
        Assert.Equal(catalog.IndexOf("KEY-8"), catalog.KeystoneLeaving(ChapterRules.Industry.LastResearchEra));
        ResearchRig rig = new(civs: 4, rules: ChapterRules.Industry);
        MatchEnd end = MatchEnd.Evaluate(rig.Research, humanSeat: 0);
        Assert.Equal(MatchEndReason.None, end.Reason);
        Assert.False(end.HasEnd);
    }

    [Fact]
    public void KEY7_no_longer_ends_the_match_and_a_rivals_KEY8_starts_no_clock_but_the_humans_KEY8_ends_it()
    {
        var catalog = new ResearchCatalog(PromotedPack());
        ResearchRig rig = new(civs: 4, catalog: catalog, rules: ChapterRules.Industry);
        foreach (int civ in new[] { 0, 2 })
        {
            Grant(rig, civ, "KEY-4", 10); Grant(rig, civ, "KEY-5", 12); Grant(rig, civ, "KEY-6", 14);
            Grant(rig, civ, "KEY-7", 20);
            Assert.Equal(7, rig.Research.Era(civ));
        }
        Assert.False(MatchEnd.Evaluate(rig.Research, humanSeat: 0).HasEnd); // KEY-7 ends Discovery, not Industry

        Grant(rig, 2, "KEY-8", 30); // a rival: no countdown at all
        MatchEnd afterRival = MatchEnd.Evaluate(rig.Research, humanSeat: 0);
        Assert.Equal((MatchEndReason.None, -1, -1), (afterRival.Reason, afterRival.CountdownCiv, afterRival.CountdownStartSeason));
        Assert.False(MatchEnd.Evaluate(rig.Research, humanSeat: -1).HasEnd);

        Grant(rig, 0, "KEY-8", 40); // the human: the chapter ends at the end of that season
        MatchEnd end = MatchEnd.Evaluate(rig.Research, humanSeat: 0);
        Assert.Equal(MatchEndReason.HumanKeystone, end.Reason);
        Assert.Equal((40, 0), (end.EndSeason, end.Civ));

        // The same grants in Discovery end the match at KEY-7, as before.
        ResearchRig discovery = new(civs: 4, catalog: catalog, rules: ChapterRules.Discovery);
        foreach (string key in new[] { "KEY-4", "KEY-5", "KEY-6", "KEY-7" }) Grant(discovery, 0, key, key == "KEY-7" ? 20 : 10);
        Assert.Equal(MatchEndReason.HumanKeystone, MatchEnd.Evaluate(discovery.Research, humanSeat: 0).Reason);
    }

    [Fact]
    public void E6_rows_still_open_in_Industry_and_E7_rows_open_only_after_the_civilizations_own_KEY7()
    {
        var catalog = new ResearchCatalog(PromotedPack());
        int e6 = catalog.IndexOf(PromotedE6), e7 = catalog.IndexOf(PromotedE7);
        Assert.True(catalog.Projects[e6].Numeric && catalog.Projects[e7].Numeric);

        // Discovery never opens E7, even for a civilization past KEY-7.
        ResearchRig discovery = new(civs: 4, catalog: catalog, rules: ChapterRules.Discovery);
        foreach (string key in new[] { "KEY-4", "KEY-5", "KEY-6" }) Grant(discovery, 0, key, 10);
        Assert.Equal(ProjectState.Hidden, discovery.Research.State(0, e7));
        discovery.Do(discovery.Grant(0, PromotedE7));
        Assert.False(discovery.Research.IsDone(0, e7));

        ResearchRig industry = new(civs: 4, catalog: catalog, rules: ChapterRules.Industry);
        foreach (string key in new[] { "KEY-4", "KEY-5", "KEY-6" }) Grant(industry, 0, key, 10);
        Assert.NotEqual(ProjectState.Hidden, industry.Research.State(0, e6));   // the E6 row is open in Industry too
        Assert.Equal(ProjectState.Hidden, industry.Research.State(0, e7));      // E7 waits for the civilization's own KEY-7
        industry.Do(industry.Grant(0, PromotedE7));
        Assert.False(industry.Research.IsDone(0, e7));
        Grant(industry, 0, "KEY-7", 20);
        industry.Do(industry.Grant(1, PromotedE7));
        Assert.False(industry.Research.IsDone(1, e7));                          // another civilization (no KEY-7) is unaffected
        industry.Do(industry.Grant(0, PromotedE7));
        Assert.True(industry.Research.IsDone(0, e7));                           // the grant is accepted once the civilization's own KEY-7 is done

        // E8 stays Hidden: the chapter ends at KEY-8.
        foreach (ProjectDef p in catalog.Projects)
            if (p.Era >= 8) Assert.Equal(ProjectState.Hidden, industry.Research.State(0, p.Index));
    }

    [Fact]
    public void The_forecast_catalog_reports_KEY8_only_inside_Industry()
    {
        var catalog = new ResearchCatalog(PromotedPack());
        int e7 = catalog.IndexOf(PromotedE7), key8 = catalog.IndexOf("KEY-8");
        var discovery = new CivSim.Sim.Ai.Forecast.ForecastCatalog(catalog, ChapterRules.Discovery.LastResearchEra);
        var industry = new CivSim.Sim.Ai.Forecast.ForecastCatalog(catalog, ChapterRules.Industry.LastResearchEra);
        Assert.False(discovery.IsNumeric[e7]);
        Assert.False(discovery.IsNumeric[key8]);
        Assert.True(industry.IsNumeric[e7]);
        Assert.True(industry.IsNumeric[key8]);
    }

    // ---- hashes, snapshots, replays and the economy ------------------------------------------------------

    [Fact]
    public void The_five_modes_hash_differently()
    {
        ulong Hash(ChapterRules? rules)
        {
            var h = new StateHasher();
            new ResearchRig(civs: 4, rules: rules).Research.Hash(ref h);
            return h.Finish();
        }
        ulong[] all = { Hash(null), Hash(ChapterRules.Iron), Hash(ChapterRules.Fief), Hash(ChapterRules.Discovery), Hash(ChapterRules.Industry) };
        Assert.Equal(5, all.Distinct().Count());
    }

    [Fact]
    public void An_Industry_economy_runs_every_chain_and_plays_exactly_like_a_Discovery_one()
    {
        const ulong seed = 4242;
        MatchModel Make(ChapterRules rules) => MatchModel.Create(seed, TestPack.Pack, WorldGen(seed), default, default, rules: rules);
        MatchModel discovery = Make(ChapterRules.Discovery), industry = Make(ChapterRules.Industry);
        Assert.Same(ChapterRules.Industry, industry.Rules);
        Assert.False(discovery.Economy.IndustryChain);
        Assert.True(industry.Economy.IronChain && industry.Economy.FiefChain && industry.Economy.DiscoveryChain && industry.Economy.IndustryChain);

        foreach (MatchModel m in new[] { discovery, industry })
            for (long t = 0; t < 12 * Season; t++) m.Step(t, default);
        // No E7 system exists yet, so the two worlds agree on what people and settlements did; only the mode (and so the checksum) differs.
        Assert.Equal(discovery.Economy.SettlementCount, industry.Economy.SettlementCount);
        for (int s = 0; s < discovery.Economy.SettlementCount; s++)
            Assert.Equal(discovery.Economy.Population(s), industry.Economy.Population(s));
        Assert.NotEqual(discovery.ComputeChecksum(), industry.ComputeChecksum());
    }

    [Fact]
    public void Snapshots_carry_the_Industry_mode_and_no_mode_reads_another_modes_save()
    {
        const ulong seed = 4242;
        MatchModel Make(ChapterRules rules) => MatchModel.Create(seed, TestPack.Pack, WorldGen(seed), default, default, rules: rules);
        ChapterRules[] modes = { ChapterRules.Bronze, ChapterRules.Iron, ChapterRules.Fief, ChapterRules.Discovery, ChapterRules.Industry };
        MatchModel[] matches = modes.Select(Make).ToArray();
        foreach (MatchModel m in matches)
            for (long t = 0; t < 3 * Season; t++) m.Step(t, default);
        byte[][] saves = matches.Select(Snapshot).ToArray();

        MatchModel restored = Make(ChapterRules.Industry);
        Restore(restored, saves[4]);
        Assert.Equal(matches[4].ComputeChecksum(), restored.ComputeChecksum());

        // Every other pairing is refused, in both directions.
        for (int saved = 0; saved < modes.Length; saved++)
            for (int loading = 0; loading < modes.Length; loading++)
            {
                if (saved == loading) continue;
                int s = saved, l = loading;
                Assert.ThrowsAny<Exception>(() => Restore(Make(modes[l]), saves[s]));
            }
    }

    [Fact]
    public void Match_replays_record_the_Industry_mode_and_do_not_verify_as_Discovery()
    {
        const ulong seed = 31337;
        var seats = new[] { EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced, EconomyArchetype.Balanced };
        ulong fingerprint = WorldEconomyInput.FromGeneratedWorld(WorldGen(seed)).Fingerprint;
        MatchModel match = MatchModel.Create(seed, TestPack.Pack, WorldGen(seed), seats, default, rules: ChapterRules.Industry);
        var runner = new SimRunner(match);
        runner.Advance(2 * Season);
        MatchReplay replay = MatchReplay.FromRun(seed, TestPack.Pack, seats, runner, fingerprint, ChapterRules.Industry);
        Assert.Same(ChapterRules.Industry, replay.Rules);
        Assert.True(replay.Verify(TestPack.Pack).Ok);

        using var bytes = new MemoryStream();
        replay.Write(bytes);
        byte[] raw = bytes.ToArray();
        Assert.Equal(MatchReplay.ModeFormatVersion, BitConverter.ToUInt32(raw, 4)); // no new format number
        Assert.Equal((byte)ChapterMode.Industry, raw[8]);
        bytes.Position = 0;
        MatchReplay read = MatchReplay.Read(bytes);
        Assert.Same(ChapterRules.Industry, read.Rules);
        Assert.True(read.Verify(TestPack.Pack).Ok);

        MatchReplay asDiscovery = MatchReplay.FromRun(seed, TestPack.Pack, seats, runner, fingerprint, ChapterRules.Discovery);
        Assert.False(asDiscovery.Verify(TestPack.Pack).Ok);

        raw[8] = 5; // the first unassigned mode byte is refused, not guessed
        Assert.Throws<InvalidDataException>(() => MatchReplay.Read(new MemoryStream(raw)));
    }

    // ---- helpers ---------------------------------------------------------------------------------------

    /// <summary>
    /// The pack with KEY-6, KEY-7, KEY-8, one E6 project (COM-11) and one E7 project (NRG-07) numeric. The validator forbids a partly promoted age,
    /// so the pack is compiled without validation, as the Discovery mode-bound test does.
    /// </summary>
    private static ContentPack PromotedPack() => TestPack.Pack; // E7 is promoted for real (WP-E7-13): the pack as it stands

    private static ContentPack PartlyPromotedPackFromTheDraftEra()
    {
        var files = ContentFixture.Files();
        foreach ((string path, string id) in new[]
        {
            ("catalog/com-language-writing-communication.yaml", PromotedE6), ("catalog/nrg-energy-power.yaml", PromotedE7),
            ("catalog/keystones.yaml", "KEY-6"), ("catalog/keystones.yaml", "KEY-7"), ("catalog/keystones.yaml", "KEY-8"),
        })
        {
            int index = files.FindIndex(f => f.Path == path);
            string text = files[index].Text;
            int at = text.IndexOf($"id: {id}", StringComparison.Ordinal);
            int status = text.IndexOf("status: draft", at, StringComparison.Ordinal);
            files[index] = (files[index].Path, text[..status] + "status: numeric" + text[(status + "status: draft".Length)..]);
        }
        (CivSim.Content.ContentSet set, _) = ContentFixture.Load(files);
        return ContentPack.FromTree(CivSim.Content.PackBuilder.Compile(set));
    }

    private static void Grant(ResearchRig rig, int civ, string id, int season)
    {
        rig.Tick = season * (long)Season + 5;
        rig.Do(rig.Grant(civ, id));
    }

    private static CivSim.Sim.World.GeneratedWorld WorldGen(ulong seed) => CivSim.Sim.World.WorldGenerator.Generate(seed);

    private static byte[] Snapshot(MatchModel m)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true)) m.WriteSnapshot(writer);
        return stream.ToArray();
    }

    private static void Restore(MatchModel m, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var reader = new BinaryReader(stream);
        m.ReadSnapshot(reader);
    }
}
