using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using CivSim.Sim.Ai;
using CivSim.Sim.Content;
using CivSim.Sim.Core;
using CivSim.Sim.Economy;
using CivSim.Sim.Numerics;
using CivSim.Sim.Politics;
using CivSim.Sim.Research;
using CivSim.Sim.View;
using CivSim.Sim.World;

namespace CivSim.Game;

/// <summary>Owns the deterministic match thread and publishes only viewer-filtered frames to Godot.</summary>
public sealed class SimulationSession : IDisposable
{
    private const int TicksPerSecond = 10;
    private const int PublishEveryTicks = 10;
    // The Bronze chapter (docs/MVP/22 §3.1) ends the match at the end of the season in which the human completes KEY-4, 12 seasons
    // after the first rival does (there is no year cap). The rule lives in the sim (MatchEnd) so replays and saves agree on it.

    private readonly MatchModel _match;
    private readonly SimRunner _runner;
    private readonly FrameBuilder _builder;

    /// <summary>Whether published frames carry each own settlement's build outlook (the Building tab is open); off keeps the frame build allocation-free.</summary>
    public bool WantBuildOutlooks
    {
        get => _builder.WantBuildOutlooks;
        set
        {
            if (_builder.WantBuildOutlooks == value) return;
            _builder.WantBuildOutlooks = value;
            if (value) { Volatile.Write(ref _republish, 1); _wake.Set(); } // a paused match publishes nothing on its own
        }
    }

    private int _republish;
    private readonly Thread _thread;
    private readonly object _stateLock = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly ConcurrentQueue<Command> _commands = new();
    private readonly List<Command> _recordedCommands = new();
    private readonly List<ChecksumRecord> _recordedChecksums = new();
    private readonly List<ChecksumRecord> _expectedReplayChecksums = new();
    private readonly ulong _seed;
    private readonly byte[] _packHash;
    private readonly int _viewerCiv;
    /// <summary>The human's civilization for the chapter's first clause, or -1 when watching with no seat.</summary>
    private readonly int _humanSeat;
    private readonly Difficulty _difficulty;
    private readonly bool _replayMode;
    private readonly long _replayTargetTick;
    private volatile bool _running = true;
    private int _paused;
    private int _speedIndex = 1;
    private int _runnerChecksumCount;
    private int _replayChecksumsMatched;
    private long _publishedTick;
    private int _matchEnded;
    private int _retireRequested;
    private int _retired;
    private int _chapterSeasonsLeft = -1;
    private int _endReason;
    private int _endCiv = -1;
    private int _replayFinished;
    private int _initialStartMinute;
    private string? _replayStatus;

    public SimulationSession(ulong seed, ContentPack pack, int startMinute = 0, int viewerCiv = 0,
        Difficulty difficulty = Difficulty.Chieftain, ChapterMode mode = ChapterMode.Bronze)
        : this(seed, pack, startMinute, viewerCiv, difficulty, null, null, mode)
    {
    }

    private SimulationSession(ulong seed, ContentPack pack, int startMinute, int viewerCiv, Difficulty difficulty,
        GameSaveData? saveData, Replay? replay, ChapterMode mode = ChapterMode.Bronze)
    {
        if (startMinute < 0) throw new ArgumentOutOfRangeException(nameof(startMinute));
        if (saveData is not null && startMinute != 0) throw new ArgumentException("A saved match cannot also use a start minute.");
        if (replay is not null && saveData is not null) throw new ArgumentException("A session cannot load both a save and a replay.");
        _seed = seed;
        _packHash = (byte[])pack.Hash.Clone();
        _viewerCiv = viewerCiv;
        _humanSeat = viewerCiv;
        _difficulty = difficulty;
        _replayMode = replay is not null;
        _replayTargetTick = replay?.TotalTicks ?? 0;
        _initialStartMinute = startMinute;

        World = WorldGenerator.Generate(seed);
        WorldView = CivSim.Sim.View.WorldView.FromGenerated(World);
        var archetypes = StandardArchetypes();
        // Developer aid (--autoplay-start with --start-minute): the player's civilization is played by the stock AI during the skip-ahead, and handed back at the end of it.
        bool autoplay = startMinute > 0 && saveData is null && replay is null && Array.IndexOf(Godot.OS.GetCmdlineUserArgs(), "--autoplay-start") >= 0;
        var controls = StandardControls(difficulty);
        if (autoplay) controls[0] = CivControl.Ai(Difficulty.Warlord, EconomyArchetype.Builder);
        _match = MatchModel.Create(seed, pack, World, archetypes, controls, playerCouncil: false, gentleStart: true,
            rules: ChapterRules.For(saveData?.Mode ?? mode));
        // Civilization 0 is the human seat: political orders come from the front end.
        if (!autoplay) _match.Politics.SetExternalMind(0, true);

        if (saveData is not null)
        {
            using var snapshot = new MemoryStream(saveData.Snapshot, writable: false);
            using var reader = new BinaryReader(snapshot);
            _match.ReadSnapshot(reader);
            if (snapshot.Position != snapshot.Length || _match.Economy.Tick != saveData.Tick)
                throw new InvalidDataException("The save snapshot tick or length is invalid.");
            if (_match.ComputeChecksum() != saveData.StateChecksum)
                throw new InvalidDataException("The save snapshot checksum does not match its header.");
            if (_match.Ai is not null)
                foreach (AiWhyEntry entry in saveData.AiWhyEntries)
                    _match.Ai.Log.Add(new AiDecision(entry.Tick, entry.Tick / ResearchSystem.SeasonTicks > int.MaxValue
                        ? int.MaxValue : (int)(entry.Tick / ResearchSystem.SeasonTicks), entry.Civ, entry.Layer,
                        entry.Kind, -1, -1, Fix64.FromRaw(entry.ScoreRaw), entry.Reason));
            _runner = new SimRunner(_match, saveData.ChecksumInterval, saveData.Tick);
            _recordedCommands.AddRange(saveData.Commands);
            _recordedChecksums.AddRange(saveData.Checksums);
            _runnerChecksumCount = 0;
            _speedIndex = saveData.SpeedIndex;
            _paused = saveData.Paused ? 1 : 0;
            foreach (Command pending in saveData.QueuedCommands) _commands.Enqueue(pending);
        }
        else
        {
            _runner = new SimRunner(_match, replay?.ChecksumInterval ?? SimRunner.DefaultChecksumInterval);
            if (replay is not null)
            {
                if (!replay.ContentHash.AsSpan().SequenceEqual(pack.Hash))
                    throw new InvalidDataException("Replay content hash differs from the loaded content pack.");
                if (replay.TotalTicks < 0 || replay.ChecksumInterval <= 0)
                    throw new InvalidDataException("Replay tick count or checksum interval is invalid.");
                foreach (Command command in replay.Commands) _runner.Submit(command);
                _expectedReplayChecksums.AddRange(replay.Checksums);
                _speedIndex = 1;
                _paused = replay.TotalTicks == 0 ? 1 : 0;
                if (replay.TotalTicks == 0)
                {
                    _replayFinished = 1;
                    _replayStatus = "Replay is empty.";
                }
            }
            else if (startMinute > 0)
            {
                _runner.Advance((long)startMinute * 60 * TicksPerSecond);
                if (autoplay) HandBackToPlayer(startMinute);
#if DEBUG
                if (Array.IndexOf(Godot.OS.GetCmdlineUserArgs(), "--dev-island-colony") >= 0) DevIslandColony();
#endif
            }
        }

        _builder = new FrameBuilder(_match, viewerCiv);
        if (saveData is not null)
        {
            using var viewState = new MemoryStream(saveData.ViewState, writable: false);
            using var reader = new BinaryReader(viewState);
            _builder.ReadState(reader);
            if (viewState.Position != viewState.Length) throw new InvalidDataException("Unexpected trailing view-state data in save.");
        }

        Frames = new FrameStore();
        Frames.Reserve(figures: 4096, settlements: 128, herds: _match.Economy.WildHerdCount,
            parties: 128, plots: 4096, aiWhy: 32);
        Frames.BuildAndPublish(_builder, _match);
        _publishedTick = _runner.Tick;
        UpdateChapter();
        if (!_replayMode && IsMatchOver()) _matchEnded = 1;

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "CivSim simulation",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
    }

    public GeneratedWorld World { get; }
    public WorldView WorldView { get; }
    public FrameStore Frames { get; }
#if DEBUG
    /// <summary>Dev only: the index of the rival village the island colony targets (-1 until <c>--dev-island-colony</c> has run).</summary>
    public int DevRivalSettlement { get; private set; } = -1;

    /// <summary>
    /// Dev only (<c>--dev-island-colony</c>, debug builds): moves civilization 0's fighting-age people to the island nearest a
    /// rival village and gives them the outrigger, so a party can be seen sailing (docs/MVP/21). It writes the economy directly,
    /// outside the command path, so a match started this way is never a valid replay; it exists for screenshots.
    /// </summary>
    private void DevIslandColony()
    {
        PoliticsSystem politics = _match.Politics;
        var probe = new FrameBuilder(_match, -1);
        var frame = new MatchFrame();
        probe.Build(_match, frame);
        int home = -1, rivalTile = -1;
        for (int i = 0; i < frame.SettlementCount; i++)
        {
            if (home < 0 && frame.SettlementCiv[i] == 0) home = frame.SettlementTile[i];
            if (rivalTile < 0 && frame.SettlementCiv[i] == 1) { rivalTile = frame.SettlementTile[i]; DevRivalSettlement = frame.SettlementIndex[i]; }
        }
        if (home < 0 || rivalTile < 0) { Godot.GD.Print($"DEV island colony: no home/rival (home {home}, rival {rivalTile})"); return; }
        foreach (string project in new[] { "SEA-04", "WAR-02" })
            _runner.Submit(new Command(_runner.Tick, 0, CommandKind.CompleteProject, _match.Research.Catalog.IndexOf(project), 0, 0));
        _runner.Advance(2);
        int island = -1, best = int.MaxValue;
        for (int t = 0; t < frame.Width * frame.Height; t++)
            if (politics.IsIsland(t) && politics.CanReach(0, home, t) && HexGrid.Distance(t, rivalTile, frame.Width) < best)
            { best = HexGrid.Distance(t, rivalTile, frame.Width); island = t; }
        if (island < 0) { Godot.GD.Print("DEV island colony: no reachable island"); return; }
        var people = new List<long>();
        for (int i = 0; i < frame.FigureCount; i++)
            if (frame.FigureCiv[i] == 0 || frame.FigureCiv[i] is 2 or 3 && i % 2 == 0) people.Add(frame.FigureId[i]);   // plenty of fighters; half of the far civilizations stay put
        _match.Economy.FoundSettlement(0, island, people);
        politics.ForceContact(0, 1);
        _runner.Advance(160);
        Godot.GD.Print($"DEV island colony: {people.Count} people moved to island tile {island} (rival at {rivalTile}, home {home}); sail={politics.CanSail(0)}");
    }
#endif

    public long Tick => Interlocked.Read(ref _publishedTick);
    public bool Paused => Volatile.Read(ref _paused) != 0;
    public double Speed => SpeedAt(Volatile.Read(ref _speedIndex));
    public bool MatchEnded => Volatile.Read(ref _matchEnded) != 0;
    /// <summary>True when a live human seat may end the match and show the current standings.</summary>
    public bool CanRetire => !_replayMode && _humanSeat >= 0 && !MatchEnded;
    /// <summary>Years between a rival's final keystone and the end of the age.</summary>
    public int CountdownYears => Math.Max(1, _match.Rules.CountdownSeasons(_match.Research.Catalog) / 4);
    /// <summary>True when the match plays the opt-in Iron chapter, which ends on KEY-5 rather than KEY-4.</summary>
    public bool IsIron => _match.Rules.IsIron;
    /// <summary>False in Faith &amp; Fief and Discovery: a rival's final keystone starts no clock there, so no countdown text or chip may be shown.</summary>
    public bool HasRivalCountdown => _match.Rules.HasRivalCountdown;
    /// <summary>
    /// Seasons left in the Iron Age countdown once a rival has completed KEY-4 (6 years = 24 seasons at the start), or -1 while no
    /// countdown runs. Published by the simulation thread with every frame; the human completing KEY-4 ends the match sooner.
    /// </summary>
    public int ChapterSeasonsLeft => Volatile.Read(ref _chapterSeasonsLeft);
    /// <summary>Why the match ended (a <see cref="MatchEndReason"/>), or 0 while it runs.</summary>
    public MatchEndReason EndReason => (MatchEndReason)Volatile.Read(ref _endReason);
    /// <summary>The civilization whose keystone or Dominion ended the match, or -1 while it runs.</summary>
    public int EndCiv => Volatile.Read(ref _endCiv);
    /// <summary>How hard the rival peoples think. It decides their behaviour, so saves and replays must carry it.</summary>
    public Difficulty Difficulty => _difficulty;
    public ChapterMode Mode => _match.Rules.Mode;
    public bool IsReplay => _replayMode;
    public bool ReplayFinished => Volatile.Read(ref _replayFinished) != 0;
    public string ReplayStatus => Volatile.Read(ref _replayStatus) ?? "Replay is playing.";
    public bool CanSave => _initialStartMinute == 0 && !_replayMode;
    public bool CanIssueCommands => !_replayMode && !MatchEnded;

    /// <summary>Commands waiting for the next simulation tick, including while the match is paused.</summary>
    public Command[] PendingCommands => _commands.ToArray();

    internal static SimulationSession Restore(GameSaveData save, ContentPack pack)
        => new(save.Seed, pack, 0, save.ViewerCiv, save.Difficulty, save, null);

    internal static SimulationSession Watch(Replay replay, ContentPack pack, Difficulty difficulty, int viewerCiv = 0,
        ChapterMode mode = ChapterMode.Bronze)
        => new(replay.MatchSeed, pack, 0, viewerCiv, difficulty, null, replay, mode);

    public void SetPaused(bool paused)
    {
        if (MatchEnded || ReplayFinished) paused = true;
        Volatile.Write(ref _paused, paused ? 1 : 0);
        _wake.Set();
    }

    public void TogglePaused() => SetPaused(!Paused);

    /// <summary>Ends the current live match at the next simulation publish and displays its Legacy standings.</summary>
    public void Retire()
    {
        if (!CanRetire) return;
        Volatile.Write(ref _retireRequested, 1);
        SetPaused(false);
    }

    public void SetSpeedIndex(int index)
    {
        Volatile.Write(ref _speedIndex, Math.Clamp(index, 0, 3));
        _wake.Set();
    }

    public void ChangeSpeed(int delta) => SetSpeedIndex(Math.Clamp(Volatile.Read(ref _speedIndex) + delta, 0, 3));

    public void Queue(Command command)
    {
        if (!CanIssueCommands) return;
        _commands.Enqueue(command);
        _wake.Set();
    }

    /// <summary>Fog-fair player preview, read on the simulation lock and with no rival belief supplied.</summary>
    public DecreeForecast PreviewDecree(int civ, DecreeKind kind, int target, int extra)
    {
        lock (_stateLock)
            return DecreeForecaster.Forecast(_match.Politics, civ, kind, target, extra, belief: null);
    }

    /// <summary>Read-only outer-core preview for the renderer's debug gallery, synchronized with the simulation thread.</summary>
    internal int PreviewOuterCore(int site, ushort districtMask, Span<int> tiles, Span<byte> districts, Span<byte> positions)
    {
        lock (_stateLock)
            return _match.Economy.PreviewOuterCore(site, districtMask, tiles, districts, positions);
    }

    /// <summary>Read-only Beacon placement estimate, synchronized with the deterministic simulation thread.</summary>
    public BeaconSitePreview PreviewBeaconPlacement(int civ, int tile)
    {
        lock (_stateLock)
            return _match.Politics.PreviewBeaconPlacement(civ, tile);
    }

    /// <summary>Site-fit heatmap and exact blocker reasons for explored tiles in a prospective Beacon's field.</summary>
    public BeaconSiteFieldPreview PreviewBeaconFieldPlacement(int civ, int tile)
    {
        lock (_stateLock)
            return _match.Politics.PreviewBeaconFieldPlacement(civ, tile);
    }

    /// <summary>Own settlements within reach of a founding site with the donor figures a refusal is judged by, read on the simulation lock.</summary>
    public System.Collections.Generic.List<FoundDonorStatus> FoundDonorStatuses(int civ, int tile)
    {
        var statuses = new System.Collections.Generic.List<FoundDonorStatus>();
        lock (_stateLock)
            _match.Politics.FoundDonorStatuses(civ, tile, statuses);
        return statuses;
    }

    internal GameSaveData CaptureSave(ulong onboardingSeen, bool introDismissed)
    {
        if (!CanSave) throw new InvalidOperationException("Development fast-forward sessions cannot be saved.");
        lock (_stateLock)
        {
            using var snapshotStream = new MemoryStream();
            using (var writer = new BinaryWriter(snapshotStream, System.Text.Encoding.UTF8, leaveOpen: true))
                _match.WriteSnapshot(writer);
            using var viewStream = new MemoryStream();
            using (var writer = new BinaryWriter(viewStream, System.Text.Encoding.UTF8, leaveOpen: true))
                _builder.WriteState(writer);
            var whyEntries = new List<AiWhyEntry>(32);
            IReadOnlyList<AiDecision>? decisions = _match.Ai?.Log.Entries;
            if (decisions is not null)
            {
                int count = Math.Min(32, decisions.Count);
                int first = decisions.Count - count;
                for (int i = first; i < decisions.Count; i++)
                {
                    AiDecision decision = decisions[i];
                    whyEntries.Add(new AiWhyEntry(decision.Tick, (byte)decision.Civ, decision.Layer,
                        decision.Kind, decision.Score.Raw, decision.Reason));
                }
            }
            return new GameSaveData
            {
                Seed = _seed,
                ViewerCiv = _viewerCiv,
                Difficulty = _difficulty,
                Mode = _match.Rules.Mode,
                Tick = _runner.Tick,
                ChecksumInterval = _runner.ChecksumInterval,
                SpeedIndex = Volatile.Read(ref _speedIndex),
                Paused = Paused,
                StateChecksum = _runner.CurrentChecksum,
                PackHash = (byte[])_packHash.Clone(),
                Snapshot = snapshotStream.ToArray(),
                ViewState = viewStream.ToArray(),
                Commands = new List<Command>(_recordedCommands),
                Checksums = new List<ChecksumRecord>(_recordedChecksums),
                QueuedCommands = new List<Command>(_commands.ToArray()),
                AiWhyEntries = whyEntries,
                OnboardingSeen = onboardingSeen,
                IntroDismissed = introDismissed,
            };
        }
    }

    public Replay CreateReplay()
    {
        lock (_stateLock)
        {
            return new Replay
            {
                MatchSeed = _seed,
                ContentHash = (byte[])_packHash.Clone(),
                ChecksumInterval = _runner.ChecksumInterval,
                TotalTicks = _runner.Tick,
                Commands = new List<Command>(_recordedCommands),
                Checksums = new List<ChecksumRecord>(_recordedChecksums),
            };
        }
    }

    private void Run()
    {
        while (_running)
        {
            if (Paused)
            {
                if (Interlocked.Exchange(ref _republish, 0) == 1)
                    lock (_stateLock) Frames.BuildAndPublish(_builder, _match);
                _wake.WaitOne(200);
                continue;
            }

            int speedIndex = Volatile.Read(ref _speedIndex);
            double speed = SpeedAt(speedIndex);
            long started = Stopwatch.GetTimestamp();
            bool stop = false;
            lock (_stateLock)
            {
                if (!_running) break;
                if (Paused) continue;
                if (Volatile.Read(ref _retireRequested) != 0 && !_replayMode)
                {
                    Volatile.Write(ref _retired, 1);
                    Volatile.Write(ref _matchEnded, 1);
                    stop = true;
                }
                if (!stop)
                {
                    while (_commands.TryDequeue(out Command command))
                    {
                        Command applied = command with { Tick = _runner.Tick };
                        _runner.Submit(applied);
                        if (!_replayMode) _recordedCommands.Add(applied);
                    }

                    long steps = PublishEveryTicks;
                    if (_replayMode) steps = Math.Min(steps, Math.Max(0, _replayTargetTick - _runner.Tick));
                    for (long step = 0; step < steps; step++)
                    {
                        _runner.Advance(1);
                        CaptureNewChecksums();
                        if (_replayMode && ReplayFinished)
                        {
                            stop = true;
                            break;
                        }
                        if (_replayMode && _runner.Tick >= _replayTargetTick)
                        {
                            FinishReplay();
                            stop = true;
                            break;
                        }
                        if (!_replayMode && IsMatchOver())
                        {
                            Volatile.Write(ref _matchEnded, 1);
                            stop = true;
                            break;
                        }
                    }
                }
                Frames.BuildAndPublish(_builder, _match);
                UpdateChapter();
                Interlocked.Exchange(ref _publishedTick, _runner.Tick);
            }

            if (stop) SetPaused(true);
            if (!_running || Paused) continue;

            double targetSeconds = PublishEveryTicks / (TicksPerSecond * speed);
            double elapsed = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
            int waitMs = (int)Math.Max(0, (targetSeconds - elapsed) * 1000.0);
            if (waitMs > 0) _wake.WaitOne(waitMs);
        }
    }

    private void CaptureNewChecksums()
    {
        IReadOnlyList<ChecksumRecord> current = _runner.Checksums;
        while (_runnerChecksumCount < current.Count)
        {
            ChecksumRecord actual = current[_runnerChecksumCount++];
            if (_replayMode)
            {
                if (_replayChecksumsMatched >= _expectedReplayChecksums.Count ||
                    _expectedReplayChecksums[_replayChecksumsMatched] != actual)
                {
                    Volatile.Write(ref _replayStatus, $"Checksum mismatch at tick {actual.Tick}.");
                    Volatile.Write(ref _replayFinished, 1);
                    Volatile.Write(ref _paused, 1);
                    return;
                }
                _replayChecksumsMatched++;
            }
            else _recordedChecksums.Add(actual);
        }
    }

    private void FinishReplay()
    {
        if (_replayChecksumsMatched == _expectedReplayChecksums.Count)
            Volatile.Write(ref _replayStatus, _replayChecksumsMatched == 0
                ? "Replay finished; no periodic checksums were recorded."
                : $"Replay finished; {_replayChecksumsMatched:N0} periodic checksums match.");
        else
            Volatile.Write(ref _replayStatus, $"Replay ended before all checksums were reached ({_replayChecksumsMatched}/{_expectedReplayChecksums.Count}).");
        Volatile.Write(ref _replayFinished, 1);
    }

    private MatchEnd Chapter() => _match.EndOfMatch(_humanSeat >= 0 ? _humanSeat : -1);

    private bool IsMatchOver() => Chapter().IsOver(_runner.Tick);

    /// <summary>Publishes the countdown and the end reason for the front end (called on the simulation thread).</summary>
    private void UpdateChapter()
    {
        if (Volatile.Read(ref _retired) != 0)
        {
            Volatile.Write(ref _chapterSeasonsLeft, -1);
            Volatile.Write(ref _endReason, (int)MatchEndReason.Retired);
            Volatile.Write(ref _endCiv, -1);
            return;
        }
        MatchEnd end = Chapter();
        Volatile.Write(ref _chapterSeasonsLeft, end.CountdownRunning ? end.SeasonsLeft(_runner.Tick) : -1);
        Volatile.Write(ref _endReason, end.IsOver(_runner.Tick) ? (int)end.Reason : 0);
        Volatile.Write(ref _endCiv, end.IsOver(_runner.Tick) ? end.Civ : -1);
    }

    private static EconomyArchetype[] StandardArchetypes() => new[]
    {
        EconomyArchetype.Balanced, EconomyArchetype.Grower,
        EconomyArchetype.Builder, EconomyArchetype.Wanderer,
    };

    /// <summary>The end of an autoplay skip-ahead: the AI lets go of civilization 0 and the player takes over a grown realm.</summary>
    private void HandBackToPlayer(int minute)
    {
        _match.Ai?.ReleaseSeat(0, _match.Research, _match.Politics);
        int towns = 0, projects = 0;
        for (int s = 0; s < _match.Economy.SettlementCount; s++) if (_match.Economy.SettlementLite(s).Civilization == 0) towns++;
        foreach (ProjectDef p in _match.Research.Catalog.Projects) if (_match.Research.IsDone(0, p.Index)) projects++;
        Godot.GD.Print($"autoplay: civilization 0 handed back at minute {minute}: {towns} settlements, {projects} projects researched, era {_match.Research.Era(0)}.");
    }

    private static CivControl[] StandardControls(Difficulty difficulty) => new[]
    {
        CivControl.Council,
        CivControl.Ai(difficulty, EconomyArchetype.Grower),
        CivControl.Ai(difficulty, EconomyArchetype.Builder),
        CivControl.Ai(difficulty, EconomyArchetype.Wanderer),
    };

    private static double SpeedAt(int index) => index switch
    {
        0 => 0.5,
        1 => 1.0,
        2 => 2.0,
        _ => 4.0,
    };

    public void Dispose()
    {
        _running = false;
        _wake.Set();
        if (_thread.IsAlive && Thread.CurrentThread != _thread) _thread.Join();
        _wake.Dispose();
    }
}
