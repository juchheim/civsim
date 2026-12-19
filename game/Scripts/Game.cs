using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using CivSim.Sim.Core;
using CivSim.Sim.Content;
using CivSim.Sim.Economy;
using CivSim.Sim.Legends;
using CivSim.Sim.View;
using CivSim.Sim.World;
using CivSim.Sim.Research;
using CivSim.Sim.Politics;
using CivSim.Game.Looks;
using CivSim.Game.Ui;
using Godot;

namespace CivSim.Game;

/// <summary>The Godot presentation layer. It reads MatchFrame only and sends orders through a queue.</summary>
public partial class Game : Node3D
{
    private const float HexWidth = 1.0f;
    private const float RowSpacing = 0.8660254f;
    private const float HexRadius = 0.5773503f;
    private const float MapUnit = HexLayout.Unit;

    private static readonly Color[] CivColors =
    {
        new("#E69F00"), new("#56B4E9"), new("#009E73"), new("#F0E442"),
        new("#0072B2"), new("#D55E00"), new("#CC79A7"), new("#4D4D4D"),
    };

    private static readonly Color[] SpeciesColors =
    {
        new("#8b5a33"), new("#3b2c22"), new("#4a3d33"), new("#5a3d26"), new("#9a6a3c"),
        new("#8c8478"), new("#e3d9c3"), new("#c79a5f"), new("#c8a26e"), new("#8f8372"),
    };

    private SimulationSession? _session;
    private ContentPack? _contentPack;
    private IGameLook _look = null!;
    private Node3D? _visualRenderer;
    private Camera3D? _camera;
    private DirectionalLight3D? _sun;
    private Godot.Environment? _environment;
    private ShaderMaterial? _terrainMaterial;
    private ShaderMaterial? _waterMaterial;
    private Image? _stateImage;
    private ImageTexture? _stateTexture;
    private MeshInstance3D? _terrainNode;
    private MeshInstance3D? _waterNode;
    private MeshInstance3D? _riverNode;
    private MeshInstance3D? _borderNode;
    private MultiMeshInstance3D? _figureBodyNode;
    private MultiMeshInstance3D? _figureHeadNode;
    private MultiMeshInstance3D? _figureCarryNode;
    private MultiMeshInstance3D? _herdNode;
    private MultiMeshInstance3D? _campNode;
    private MultiMeshInstance3D? _beaconNode;
    private MultiMeshInstance3D? _bannerPoleNode;
    private MultiMeshInstance3D? _bannerFlagNode;
    private MultiMeshInstance3D? _orchardCanopyNode;
    private MultiMeshInstance3D? _resourceNode;
    private MultiMeshInstance3D?[] _structureNodes = Array.Empty<MultiMeshInstance3D?>();
    private MultiMesh[] _structureMeshes = Array.Empty<MultiMesh>();
    private Mesh[] _structureModels = Array.Empty<Mesh>();
    private ResearchCatalog? _catalog;
    private readonly Dictionary<MultiMesh, float[]> _instanceBuffers = new();
    private readonly List<Transform3D> _bodyTransforms = new(4096), _headTransforms = new(4096), _carryTransforms = new(4096);
    private readonly List<Color> _bodyColors = new(4096), _headColors = new(4096), _carryColors = new(4096);
    private readonly List<Transform3D> _animalTransforms = new(4096);
    private readonly List<Color> _animalColors = new(4096);

    private MatchFrame? _current;
    private MatchFrame? _previous;
    private long _currentSequence;
    private int _structureSignature = int.MinValue;
    private int _width;
    private int _height;
    private float[] _terrainHeights = Array.Empty<float>();
    private Vector3 _target;
    private float _zoom = 20.0f;
    private float _yaw = -0.6f;
    private float _pitch = Mathf.DegToRad(45.0f);
    private double _renderTick;
    private string? _screenshotPath;
    private float _screenshotTimer;
    private int _benchmarkSeconds;
    private bool _benchmarkConfigured;
    private bool _benchmarkMatrix;
    private string[] _benchmarkOverlays = Array.Empty<string>();
    private int _benchmarkCaseIndex;
    private string _benchmarkOverlay = "none";
    private double _benchmarkWarmupRemaining;
    private readonly Stopwatch _benchmarkWatch = new();
    private readonly Stopwatch _benchmarkWindowWatch = new();
    private int _benchmarkFrames;
    private int _benchmarkWindowFrames;
    private long _benchmarkStartTick;
    private double _benchmarkFrameUpdateMs;
    private double _benchmarkMaxFrameUpdateMs;
    private int _benchmarkFrameUpdates;
    private double _benchmarkWindowMaxProcessMs;
    private double _benchmarkWindowMaxFrameGapMs;
    private double _benchmarkWindowMaxApplyMs;
    private double _benchmarkWindowMaxRenderTickMs;
    private double _benchmarkWindowMaxHudMs;
    private double _benchmarkWindowMaxSessionMs;
    private double _benchmarkMinWindowMaxProcessMs;
    private double _benchmarkMinWindowMaxFrameGapMs;
    private double _benchmarkMinWindowMaxApplyMs;
    private double _benchmarkMinWindowMaxRenderTickMs;
    private double _benchmarkMinWindowMaxHudMs;
    private double _benchmarkMinWindowMaxSessionMs;
    private long _benchmarkLastFrameTimestamp;
    private double _benchmarkMinWindowFps = double.MaxValue;
    private int _lastSeason = -1;
    private double _hudRefreshMs, _benchmarkHudMs;
    private float _lerpOverride = -1f;
    private bool _resourcesVisible;
    private int _mapOverlay;
    private int _benchmarkRenderFigureLimit;

    public override void _Ready()
    {
        _look = LoadLook();
        DisplayServer.WindowSetTitle($"CivSim — {_look.Name}");
        string? packPath = FindPackPath();
        if (packPath is null)
        {
            ShowBootError();
            return;
        }

        try
        {
            ulong seed = ReadSeed();
            ContentPack pack = ContentPack.Load(File.ReadAllBytes(packPath));
            _contentPack = pack;
            _catalog = new ResearchCatalog(pack);
            _benchmarkRenderFigureLimit = ReadBenchmarkRenderFigureLimit();
            int startMinute = ReadStartMinute();
            int viewerCiv = ReadViewerCiv();
            _session = new SimulationSession(seed, pack, startMinute, viewerCiv, CivSim.Game.Ui.UiSettings.Load().Difficulty, ReadChapter());
            GD.Print($"chapter: {_session.Mode}");
            if (_session.Mode == CivSim.Sim.Research.ChapterMode.Fief)
                DisplayServer.WindowSetTitle($"CivSim — {_look.Name} · Faith & Fief");
            else if (_session.Mode == CivSim.Sim.Research.ChapterMode.Modern)
                DisplayServer.WindowSetTitle($"CivSim — {_look.Name} · Modern");
            _width = _session.WorldView.Width;
            _height = _session.WorldView.Height;
            _terrainHeights = MakeHeights(_session.WorldView);
            if (_session.Frames.TryAcquire())
            {
                _previous = _session.Frames.Previous;
                _current = _session.Frames.Current;
                if (_current is not null)
                {
                    _currentSequence = _current.Sequence;
                    _renderTick = _previous?.Tick ?? _current.Tick;
                }
            }
            if (_current is null) throw new InvalidOperationException("Simulation did not publish its initial MatchFrame.");
            if (OS.IsDebugBuild() && HasArgument("--dev-sea"))
            {
                ApplyDevSea(_session, _current);
                _terrainHeights = MakeHeights(_session.WorldView);   // the shore sits lower: heights follow the new water
            }
            RebuildVisualRenderer(_current, _session);
            UpdateSettlementMapLabels(_current);
            _resourceNode = CreateMultiMeshNode(_look.CreateSphere(), "KnownResourceDeposits", _look.LitVertexMaterial());
            _resourceNode.Visible = false;
            ReadOverlayArgument();
            CreateHud(seed);
            UpdateKnownResources(_current);
            FrameCapital(instant: true);
            ReadCaptureArgument();
            _benchmarkSeconds = ReadBenchmarkSeconds();
            _benchmarkConfigured = _benchmarkSeconds > 0;
            if (_benchmarkSeconds > 0)
            {
                _session.SetPaused(false);
                _session.SetSpeedIndex(1);
                DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
                _benchmarkOverlays = ReadBenchmarkMatrix();
                _benchmarkMatrix = _benchmarkOverlays.Length > 0;
                if (_benchmarkMatrix)
                {
                    _benchmarkCaseIndex = 0;
                    ConfigureBenchmarkCase();
                    _benchmarkWarmupRemaining = 1.0;
                    GD.Print($"M7A benchmark matrix ready: {3 * _benchmarkOverlays.Length} cases, " +
                             $"{_current?.FigureCount ?? 0} figures, live 1x simulation, 1s warm-up + {_benchmarkSeconds}s per case.");
                }
                else
                {
                    int zoomLevel = ReadBenchmarkZoom();
                    _benchmarkOverlay = ReadOverlayName();
                    _benchmarkStartTick = _session.Tick;
                    // FrameCapital starts an eased move to the capital. Do not let its
                    // pending target overwrite the benchmark's requested zoom next frame.
                    _moveAnimating = false;
                    SetZoom(zoomLevel switch { 0 => 5.0f, 1 => 12.0f, 2 => 40.0f, _ => 90.0f });
                    _benchmarkWarmupRemaining = 2.0;
                    GD.Print($"M7A benchmark ready: Z{zoomLevel}, overlay={_benchmarkOverlay}, {_current?.FigureCount ?? 0} figures, " +
                             $"live 1x simulation (paused={_session.Paused}), 2s warm-up + {_benchmarkSeconds}s measurement.");
                }
            }
        }
        catch (Exception ex)
        {
            GD.PushError($"CivSim startup failed: {ex}");
            ShowBootError(ex.Message);
        }
    }

    public override void _ExitTree()
    {
        _session?.Dispose();
        _session = null;
    }

    public override void _Process(double delta)
    {
        if (_session is null || _current is null) return;
        long processStarted = _benchmarkSeconds > 0 ? Stopwatch.GetTimestamp() : 0;
        if (_session.Frames.TryAcquire())
        {
            MatchFrame? newest = _session.Frames.Current;
            if (newest is not null && newest.Sequence != _currentSequence)
            {
                _previous = _session.Frames.Previous;
                _current = newest;
                _currentSequence = newest.Sequence;
                _renderTick = _previous?.Tick ?? newest.Tick;
                long frameUpdateStarted = _benchmarkSeconds > 0 ? Stopwatch.GetTimestamp() : 0;
                ApplyNewFrame(newest);
                if (_benchmarkSeconds > 0)
                {
                    double updateMs = (Stopwatch.GetTimestamp() - frameUpdateStarted) * 1000.0 / Stopwatch.Frequency;
                    _benchmarkFrameUpdateMs += updateMs;
                    _benchmarkMaxFrameUpdateMs = Math.Max(_benchmarkMaxFrameUpdateMs, updateMs);
                    _benchmarkWindowMaxApplyMs = Math.Max(_benchmarkWindowMaxApplyMs, updateMs);
                    _benchmarkFrameUpdates++;
                }
            }
        }

        long sessionStateStarted = _benchmarkSeconds > 0 ? Stopwatch.GetTimestamp() : 0;
        UpdateSessionState();
        if (_benchmarkSeconds > 0)
            _benchmarkWindowMaxSessionMs = Math.Max(_benchmarkWindowMaxSessionMs,
                (Stopwatch.GetTimestamp() - sessionStateStarted) * 1000.0 / Stopwatch.Frequency);

        if (!_session.Paused)
            _renderTick = Math.Min(_current.Tick, _renderTick + delta * 10.0 * _session.Speed);
        float alpha = FrameAlpha(_renderTick);
        UpdateActors(alpha);
        if (_visualRenderer is not null)
        {
            RenderingServer.GlobalShaderParameterSet("fig_lerp", _lerpOverride >= 0 ? _lerpOverride : alpha);
            long renderTickStarted = _benchmarkSeconds > 0 ? Stopwatch.GetTimestamp() : 0;
            _visualRenderer.Call("set_render_tick", (float)_renderTick, _benchmarkSeconds > 0);
            if (_benchmarkSeconds > 0)
                _benchmarkWindowMaxRenderTickMs = Math.Max(_benchmarkWindowMaxRenderTickMs,
                    (Stopwatch.GetTimestamp() - renderTickStarted) * 1000.0 / Stopwatch.Frequency);
        }
        long hudStarted = Stopwatch.GetTimestamp();
        TickHud(delta);
        double hudMs = (Stopwatch.GetTimestamp() - hudStarted) * 1000.0 / Stopwatch.Frequency;
        _uiUpdateMs = _uiUpdateMs * 0.95 + hudMs * 0.05;
        if (_benchmarkSeconds > 0)
            _benchmarkWindowMaxHudMs = Math.Max(_benchmarkWindowMaxHudMs, hudMs);

        if (_screenshotPath is not null && !_benchmarkConfigured && !_scenarioActive)
        {
            _screenshotTimer += (float)delta;
            if (_screenshotTimer >= 3.0f)
            {
                Error result = SaveScreenshot(_screenshotPath);
                GD.Print($"Screenshot {result}: {_screenshotPath}");
                _screenshotPath = null;
                GetTree().Quit();
            }
        }
        if (_benchmarkSeconds > 0)
        {
            double processMs = (Stopwatch.GetTimestamp() - processStarted) * 1000.0 / Stopwatch.Frequency;
            _benchmarkWindowMaxProcessMs = Math.Max(_benchmarkWindowMaxProcessMs, processMs);
            RecordBenchmarkFrame(delta);
        }
    }

    private System.Collections.Generic.List<int> _natural = new();   // --scenario=ind-natural: the tiles of the most industrial own towns
    private static int _devCoastTile = -1;   // --dev-ind-coast: the tile of the town given the Industry sea works

    private string? FindPackPath()
    {
        string projectDir = ProjectSettings.GlobalizePath("res://");
        string? envPath = System.Environment.GetEnvironmentVariable("CIVSIM_PACK");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath)) return Path.GetFullPath(envPath);
        string[] candidates =
        {
            Path.Combine(projectDir, "civsim.pack"),
            Path.GetFullPath(Path.Combine(projectDir, "..", "civsim.pack")),
        };
        foreach (string path in candidates)
            if (File.Exists(path)) return path;
        return null;
    }

    private static ulong ReadSeed()
    {
        string[] args = OS.GetCmdlineUserArgs();
        foreach (string arg in args)
            if (arg.StartsWith("--seed=", StringComparison.Ordinal) &&
                ulong.TryParse(arg.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong seed))
                return seed;
        // Scripted captures, benchmarks and scenarios depend on a reproducible world.
        if (args.Any(arg =>
                arg.StartsWith("--benchmark-", StringComparison.Ordinal) ||
                arg.StartsWith("--start-minute=", StringComparison.Ordinal) ||
                arg.StartsWith("--research-era=", StringComparison.Ordinal) ||
                arg.StartsWith("--screenshot=", StringComparison.Ordinal) ||
                arg.StartsWith("--scenario=", StringComparison.Ordinal) ||
                arg == "--fief-playtest" ||
                arg.StartsWith("--shots=", StringComparison.Ordinal)))
            return 20261019UL;
        // A normal player launch gets a fresh world every time.
        return (ulong)Random.Shared.NextInt64(1, 1_000_000_000);
    }

    private static int ReadStartMinute()
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--start-minute=", StringComparison.Ordinal) &&
                int.TryParse(arg.Substring("--start-minute=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minute))
                return Math.Clamp(minute, 0, 240);
        return 0;
    }

    /// <summary>
    /// New matches play the whole game: every age, E0 to E7, ending with the human's KEY-8 (Electrification) or a civilization that holds the world for five years. A Modern playtest can be
    /// selected explicitly with <c>--chapter=modern</c>; earlier chapters can also be selected with <c>--chapter=discovery|fief|iron|bronze</c>, or their playtest aliases. Saves and replays keep the chapter they were made in.
    /// </summary>
    private static CivSim.Sim.Research.ChapterMode ReadChapter()
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (string.Equals(arg, "--chapter=modern", StringComparison.OrdinalIgnoreCase))
                return CivSim.Sim.Research.ChapterMode.Modern;
            if (string.Equals(arg, "--chapter=industry", StringComparison.OrdinalIgnoreCase))
                return CivSim.Sim.Research.ChapterMode.Industry;
            if (string.Equals(arg, "--discovery-playtest", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "--chapter=discovery", StringComparison.OrdinalIgnoreCase))
                return CivSim.Sim.Research.ChapterMode.Discovery;
            if (string.Equals(arg, "--fief-playtest", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "--chapter=fief", StringComparison.OrdinalIgnoreCase))
                return CivSim.Sim.Research.ChapterMode.Fief;
            if (string.Equals(arg, "--chapter=iron", StringComparison.OrdinalIgnoreCase))
                return CivSim.Sim.Research.ChapterMode.Iron;
            if (string.Equals(arg, "--chapter=bronze", StringComparison.OrdinalIgnoreCase))
                return CivSim.Sim.Research.ChapterMode.Bronze;
        }
        return CivSim.Sim.Research.ChapterMode.Industry;
    }

    private static int ReadViewerCiv()
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--viewer=", StringComparison.Ordinal) &&
                int.TryParse(arg.Substring("--viewer=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int viewer))
                return viewer == -1 ? -1 : Math.Clamp(viewer, 0, 3);
        return 0;
    }

    private void ReadCaptureArgument()
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--screenshot=", StringComparison.Ordinal))
                _screenshotPath = Path.GetFullPath(arg.Substring("--screenshot=".Length));
    }

    private static int ReadBenchmarkSeconds()
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--benchmark-seconds=", StringComparison.Ordinal) &&
                int.TryParse(arg.Substring("--benchmark-seconds=".Length), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int seconds))
                return Math.Clamp(seconds, 1, 60);
        return 0;
    }

    private static int ReadBenchmarkZoom()
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--benchmark-zoom=", StringComparison.Ordinal) &&
                int.TryParse(arg.Substring("--benchmark-zoom=".Length), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int zoom))
                return Math.Clamp(zoom, 0, 3);
        return 0;
    }

    private static int ReadBenchmarkRenderFigureLimit()
    {
        if (ReadBenchmarkSeconds() == 0) return 0;
        string? value = ArgumentValue("--benchmark-render-figures=");
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count > 0
            ? count
            : 0;
    }

    private static string[] ReadBenchmarkMatrix()
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--benchmark-matrix=", StringComparison.Ordinal))
            {
                string value = arg.Substring("--benchmark-matrix=".Length).ToLowerInvariant();
                if (value == "all") return new[] { "claims", "food", "methods", "resources", "deposits", "trade", "cohesion", "forest" };
                return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(value => value is "claims" or "food" or "methods" or "resources" or "deposits" or "trade" or "cohesion" or "forest")
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
            }
        return Array.Empty<string>();
    }

    private static string ReadOverlayName()
    {
        string overlay = ArgumentValue("--overlay=")?.ToLowerInvariant() ?? "none";
        return overlay is "claims" or "food" or "methods" or "resources" or "deposits" or "trade" or "cohesion" or "forest" ? overlay : "none";
    }

    /// <summary>Largest per-publish move (in tiles) a figure or herd glides across (walkers cover up to ~4 tiles a second). A farther jump is a relocation: fade out where it was, fade in where it is.</summary>
    private const float MaxGlideTiles = 4.5f;

    private static int IronWorkKindCount() => CivSim.Sim.Economy.LivingEconomyModel.IronWorkKindCount;

    /// <summary>The index of an Iron works kind by its id ("castle", "gatehouse" ...), or -1.</summary>
    private static int IronKindIndex(string id)
    {
        for (int k = 0; k < IronWorkKindCount(); k++)
            if (CivSim.Sim.Economy.LivingEconomyModel.IronWorkId(k) == id) return k;
        return -1;
    }

    private static readonly int WoolStoreSlot = StoreSlotIndex("G-WOOL");
    private static readonly int ChariotStoreSlot = StoreSlotIndex("G-CHARIOT");

    private static int StoreSlotIndex(string id)
    {
        for (int slot = 0; slot < MatchFrame.StoreSlots; slot++)
            if (LivingEconomyModel.StoreSlotId(slot) == id) return slot;
        return -1;
    }

    private static bool HasLocalStock(MatchFrame frame, int settlement, int slot)
    {
        if (slot < 0) return false;
        int at = settlement * MatchFrame.StoreSlots + slot;
        return (uint)at < (uint)frame.SettlementStores.Length && frame.SettlementStores[at] > 0;
    }

    /// <summary>Land that holds standing wood (forest, woodland, scrub, wetland, mountain). Sea, ice, tundra, desert and peaks hold none.</summary>
    internal static bool CarriesWood(Biome biome) => biome is not (Biome.Ocean or Biome.Coast or Biome.Ice or Biome.Tundra or Biome.Desert or Biome.Peak);

    internal static string WoodBandName(int band) => band switch { 0 => "depleted (under 5 L)", 1 => "low (5–14 L)", 2 => "medium (15–24 L)", _ => "dense (25 L or more)" };

    /// <summary>Pretend a few people are Legends so the larger figure and the name plate can be inspected (<c>--legend-debug</c>).</summary>
    private static readonly bool LegendDebug = OS.GetCmdlineUserArgs().Contains("--legend-debug");


    private static Godot.Collections.Dictionary BuildFramePayload(MatchFrame frame, WorldView world, bool includeWorld,
        MatchFrame? previous = null, IdLink? figureLink = null, IdLink? herdLink = null,
        int figureLimit = 0, SimulationSession? session = null)
    {
        int tiles = frame.Width * frame.Height;
        const int figureStride = 11, herdStride = 7;
        long maxGlide = (long)(MaxGlideTiles * MapUnit);
        long maxGlideSquared = maxGlide * maxGlide;
        var relocated = new List<int>();
        int renderedFigureCount = figureLimit > 0 ? Math.Min(frame.FigureCount, figureLimit) : frame.FigureCount;
        var figures = new int[renderedFigureCount * figureStride];
        var legendNames = new Godot.Collections.Dictionary();
        for (int i = 0; i < renderedFigureCount; i++)
        {
            int o = i * figureStride;
            figures[o] = frame.FigureX[i];
            figures[o + 1] = frame.FigureY[i];
            figures[o + 2] = frame.FigureCiv[i];
            figures[o + 3] = frame.FigureAge[i];
            figures[o + 4] = frame.FigureActivity[i];
            // what is carried rides in bits 16-19, the tool kit held (0 none, 1..5 = kits 8..12: copper to steel) in bits 20-23
            int kitCode = frame.FigureKit[i] >= 8 ? Math.Min(frame.FigureKit[i] - 7, 15) : 0;
            figures[o + 5] = frame.FigureFlags[i] | (frame.FigureCarry[i] << 16) | (kitCode << 20);
            figures[o + 6] = frame.FigureToolRung[i];
            figures[o + 7] = frame.FigureSettlement[i];
            figures[o + 8] = (int)(frame.FigureId[i] & 0x3fffffff);
            // Previous position for gliding: -1 = new this publish (fade in); equal to the current one = no glide.
            int px = frame.FigureX[i], py = frame.FigureY[i];
            if (previous is not null && figureLink is not null && i < figureLink.Count)
            {
                int prev = figureLink.PreviousIndex(i);
                if (prev < 0) { px = -1; py = -1; }
                else
                {
                    long dx = previous.FigureX[prev] - frame.FigureX[i], dy = previous.FigureY[prev] - frame.FigureY[i];
                    if (dx * dx + dy * dy <= maxGlideSquared) { px = previous.FigureX[prev]; py = previous.FigureY[prev]; }
                    else { px = -1; py = -1; relocated.Add(prev); }
                }
            }
            figures[o + 9] = px;
            figures[o + 10] = py;
            if (LegendDebug && i % 3 == 1) { figures[o + 5] |= (int)FigureFlags.Legend; legendNames[figures[o + 8]] = "Yoketa · First discoverer"; }
        }
        // The viewer's living Legends, by figure id: "Ama · Founder" (docs/MVP/40 §6). The renderer draws a plate for each flagged figure that has one.
        for (int k = 0; k < frame.LegendCount; k++)
            if (frame.LegendDied[k] < 0)
                legendNames[(int)(frame.LegendFigure[k] & 0x3fffffff)] = LegendNames.Compose(frame.LegendName[k]) + " · " + LegendDeedWord((LegendDeed)frame.LegendDeed[k]);

        // People who left (or relocated) this publish stay where they stood for one glide and fade out.
        int removedCount = previous is not null && figureLink is not null ? figureLink.RemovedCount : 0;
        int ghostCount = figureLimit > 0 ? 0 : Math.Min(160, removedCount + relocated.Count);
        var ghosts = new int[ghostCount * 8];
        for (int g = 0; g < ghostCount; g++)
        {
            int i = g < relocated.Count ? relocated[g] : figureLink!.Removed(g - relocated.Count);
            int o = g * 8;
            ghosts[o] = previous!.FigureX[i];
            ghosts[o + 1] = previous.FigureY[i];
            ghosts[o + 2] = previous.FigureCiv[i];
            ghosts[o + 3] = previous.FigureAge[i];
            ghosts[o + 4] = previous.FigureActivity[i];
            ghosts[o + 5] = previous.FigureFlags[i];
            ghosts[o + 6] = previous.FigureSettlement[i];
            ghosts[o + 7] = (int)(previous.FigureId[i] & 0x3fffffff);
        }

        var herds = new int[frame.HerdCount * herdStride];
        for (int i = 0; i < frame.HerdCount; i++)
        {
            int o = i * herdStride;
            herds[o] = frame.HerdX[i];
            herds[o + 1] = frame.HerdY[i];
            herds[o + 2] = frame.HerdSpecies[i];
            herds[o + 3] = frame.HerdAnimals[i];
            herds[o + 4] = frame.HerdId[i];
            int px = frame.HerdX[i], py = frame.HerdY[i];
            if (previous is not null && herdLink is not null && i < herdLink.Count)
            {
                int prev = herdLink.PreviousIndex(i);
                if (prev < 0) { px = -1; py = -1; }
                else
                {
                    long dx = previous.HerdX[prev] - frame.HerdX[i], dy = previous.HerdY[prev] - frame.HerdY[i];
                    if (dx * dx + dy * dy <= maxGlideSquared) { px = previous.HerdX[prev]; py = previous.HerdY[prev]; }
                }
            }
            herds[o + 5] = px;
            herds[o + 6] = py;
        }

        var settlements = new Godot.Collections.Array();
        int kinds = MatchFrame.StructureKinds;
#if DEBUG
        // --dev-ziggurat=0..4: pretend the biggest settlement is raising (1 to 3) or has raised (4) its BLD-08 ziggurat, to photograph it
        int forcedZigguratStage = ArgumentValue("--dev-ziggurat=") is { } zigArg && int.TryParse(zigArg, out int zigStage) ? zigStage : -1;
        int forcedZigguratAt = -1;
        // --dev-temple=N: the biggest settlement has raised N BEL-06 temples
        int forcedTemples = ArgumentValue("--dev-temple=") is { } templeArg && int.TryParse(templeArg, out int templeCount) ? templeCount : -1;
        int forcedTempleAt = -1;
        // --dev-leanto=N: the capital stands in a camp of N lean-tos and nothing sturdier (the early-village look)
        int forcedLeanTos = ArgumentValue("--dev-leanto=") is { } leanArg && int.TryParse(leanArg, out int leanCount) ? leanCount : -1;
        int forcedLeanToAt = -1;
        // --dev-houses=N: the capital (the same one) stands instead in N wattle houses, N mudbrick houses and N longhouses (photographing roof looks)
        int forcedHouses = ArgumentValue("--dev-houses=") is { } houseArg && int.TryParse(houseArg, out int houseCount) ? houseCount : -1;
        // --dev-walls=1..3 [--dev-gatehouse] [--dev-castle=1..4]: the same capital has stone walls (rings 1 to 3), a gatehouse, and a castle going up
        // (1 to 3) or built (4); to photograph the defenses without playing to the Iron Age
        int forcedWalls = ArgumentValue("--dev-walls=") is { } wallArg && int.TryParse(wallArg, out int wallCount) ? wallCount : -1;
        bool forcedGatehouse = HasArgument("--dev-gatehouse");
        int forcedCastle = ArgumentValue("--dev-castle=") is { } castleArg && int.TryParse(castleArg, out int castleStage) ? castleStage : -1;
        bool forcedDefense = forcedWalls > 0 || forcedGatehouse || forcedCastle > 0;
        // --dev-forge=1|2 (idle or at work) and --dev-soldiers=N: the viewer civilization's biggest town has a forge and a standing garrison
        int forcedForge = ArgumentValue("--dev-forge=") is { } forgeArg && int.TryParse(forgeArg, out int forgeState) ? forgeState : -1;
        int forcedSoldiers = ArgumentValue("--dev-soldiers=") is { } soldierArg && int.TryParse(soldierArg, out int soldierCount) ? soldierCount : -1;
        // --dev-works: it also has an academy, a theatre or arena, a bathhouse, a crane and an aqueduct; --dev-site=1..3: and a press going up (stage 1 to 3)
        bool forcedWorks = HasArgument("--dev-works");
        bool forcedDisc = HasArgument("--dev-disc-works"); // Discovery industry on the biggest town: engine, oven and factory, coal in store, power on
        // --dev-ind-works[=strike]: Industry works on the biggest town (engine, mills, converter, generator, gasworks, pump house, polytechnic, museum, terraces), at work; =strike idles them
        bool forcedInd = HasArgument("--dev-ind-works") || HasArgument("--dev-ind-works=strike");
        bool forcedStrike = HasArgument("--dev-ind-works=strike");
        // --dev-modern-works: renderer QA on a real Modern MatchFrame/world, without waiting to research E8 or build the works.
        bool forcedModern = HasArgument("--dev-modern-works");
        // --dev-wonders: the biggest town has the Great Dome and the Great Library, and the biggest town with the sea beside it the Great Lighthouse
        bool forcedWonders = HasArgument("--dev-wonders");
        // --dev-faith=PERMILLE: a rival's faith holds that share of the biggest town; --dev-province: it is a province seat under the feudal contract
        int forcedFaith = ArgumentValue("--dev-faith=") is { } faithArg && int.TryParse(faithArg, out int faithShare) ? faithShare : -1;
        bool forcedProvince = HasArgument("--dev-province");
        // --dev-trades: the biggest town has a press, a windlass well, a frontier wall facing the next civilization and a war galley (with --dev-harbor), and a rival
        // blockades its harbor (with --dev-blockade); --dev-terraces: two land neighbours of it are terraced fields
        bool forcedTrades = HasArgument("--dev-trades");
        bool forcedBlockade = HasArgument("--dev-blockade");
        bool forcedTerraces = HasArgument("--dev-terraces");
        int forcedSite = ArgumentValue("--dev-site=") is { } siteArg && int.TryParse(siteArg, out int siteStage) ? siteStage : -1;
        int forcedWorkAt = -1;
        if (forcedForge >= 0 || forcedSoldiers >= 0 || forcedWorks || forcedDisc || forcedInd || forcedModern || forcedSite > 0 || forcedWonders || forcedFaith >= 0 || forcedProvince || forcedTrades)
            for (int i = 0; i < frame.SettlementCount; i++)
                if (frame.SettlementCiv[i] == Math.Max(0, frame.ViewerCiv) && (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0
                    && (forcedWorkAt < 0 || frame.SettlementPopulation[i] > frame.SettlementPopulation[forcedWorkAt])) forcedWorkAt = i;
        // --dev-harbor: the biggest settlement (the viewer's first) with the sea beside it has a harbor
        int forcedHarborAt = -1;
        bool forcedIndCoast = HasArgument("--dev-ind-coast");   // --dev-ind-coast: the Industry sea works (harbor, ironclad, coaling and cable stations, coastal battery) go to a town that really stands on a coast (docs/MVP/46 §7b)
        if (HasArgument("--dev-harbor") || forcedWonders || forcedBlockade || forcedTrades || forcedIndCoast)
        {
            Span<int> neighbours = stackalloc int[6];
            for (int pass = 0; pass < 2 && forcedHarborAt < 0; pass++)
                for (int i = 0; i < frame.SettlementCount; i++)
                {
                    if ((frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) != 0) continue;
                    if (pass == 0 && frame.SettlementCiv[i] != Math.Max(0, frame.ViewerCiv)) continue;
                    int count = CivSim.Sim.World.HexGrid.Neighbors(frame.SettlementTile[i], frame.Width, frame.Height, neighbours);
                    bool coast = false;
                    for (int k = 0; k < count; k++) if (world.Biome[neighbours[k]] <= 1) coast = true;
                    if (coast && (forcedHarborAt < 0 || frame.SettlementPopulation[i] > frame.SettlementPopulation[forcedHarborAt])) forcedHarborAt = i;
                }
        }
        if (forcedLeanTos > 0 || forcedHouses > 0 || forcedDefense)
            for (int i = 0; i < frame.SettlementCount; i++)
                if (frame.SettlementCiv[i] == Math.Max(0, frame.ViewerCiv) && (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0
                    && (forcedLeanToAt < 0 || frame.SettlementPopulation[i] > frame.SettlementPopulation[forcedLeanToAt]))
                    forcedLeanToAt = i;
        if (forcedZigguratStage > 0)
            for (int i = 0; i < frame.SettlementCount; i++)
                if ((frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0
                    && (forcedZigguratAt < 0 || frame.SettlementPopulation[i] > frame.SettlementPopulation[forcedZigguratAt]))
                    forcedZigguratAt = i;
        if (forcedTemples > 0)
            for (int i = 0; i < frame.SettlementCount; i++)
                if ((frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0
                    && (forcedTempleAt < 0 || frame.SettlementPopulation[i] > frame.SettlementPopulation[forcedTempleAt]))
                    forcedTempleAt = i;
#endif
        var coreOuterBySettlement = new Godot.Collections.Array[frame.SettlementCount];
        for (int i = 0; i < coreOuterBySettlement.Length; i++) coreOuterBySettlement[i] = new Godot.Collections.Array();
        for (int row = 0; row < frame.CoreOuterCount; row++)
        {
            int settlementRow = frame.CoreOuterSettlement[row];
            if ((uint)settlementRow >= (uint)coreOuterBySettlement.Length) continue;
            var outer = new Godot.Collections.Array();
            outer.Add(frame.CoreOuterTile[row]);
            outer.Add((int)frame.CoreOuterDistrict[row]);
            outer.Add((int)frame.CoreOuterPosition[row]);
            coreOuterBySettlement[settlementRow].Add(outer);
        }
        for (int i = 0; i < frame.SettlementCount; i++)
        {
            var structures = new int[kinds];
            for (int kind = 0; kind < kinds; kind++)
                structures[kind] = frame.SettlementStructures[i * kinds + kind];
            byte ironPropGoods = frame.Iron.Active && i < frame.Iron.PropGoods.Length ? frame.Iron.PropGoods[i] : (byte)0;
            var settlement = new Godot.Collections.Dictionary
            {
                ["tile"] = frame.SettlementTile[i],
                ["civ"] = (int)frame.SettlementCiv[i],
                ["population"] = frame.SettlementPopulation[i],
                ["food"] = (int)frame.SettlementFood[i],
                ["structures"] = structures,
                ["halls"] = (int)frame.SettlementHalls[i],
                ["temples"] = (int)frame.SettlementTemples[i],
                ["ziggurats"] = (int)frame.SettlementZiggurats[i],
                ["zigguratPermille"] = (int)frame.SettlementZigguratPermille[i],
                ["coreFront"] = (int)frame.SettlementCoreFront[i],
                ["coreOuter"] = coreOuterBySettlement[i],
                ["remembered"] = (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) != 0,
                ["fireLit"] = (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.FireLit) != 0,
                ["capital"] = (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Capital) != 0,
                ["index"] = frame.SettlementIndex[i],
                ["cohesion"] = frame.SettlementCohesion[i],
                ["overreach"] = frame.SettlementOverreach[i],
                ["spanPenalty"] = frame.SettlementSpanPenalty[i],
                ["woolStock"] = HasLocalStock(frame, i, WoolStoreSlot),
                ["chariotStock"] = HasLocalStock(frame, i, ChariotStoreSlot),
                ["barrelStock"] = (ironPropGoods & IronFrame.PropBarrelStock) != 0,
                ["plankStock"] = (ironPropGoods & IronFrame.PropPlankStock) != 0,
                ["blownGlassStock"] = (ironPropGoods & IronFrame.PropBlownGlassStock) != 0,
            };
            int supplyShortage = frame.SettlementFood[i] >= 2 ? frame.SettlementFood[i] : 0;
            int econAt = i * EconField.Stride;
            if ((frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Own) != 0 &&
                frame.SettlementEcon[econAt + EconField.Valid] != 0 &&
                frame.SettlementEcon[econAt + EconField.BlockerNeed] > frame.SettlementEcon[econAt + EconField.BlockerHave])
                supplyShortage = Math.Max(supplyShortage, 2);
            settlement["supplyShortage"] = supplyShortage;
            if (frame.Modern.Active)
            {
                settlement["modernGrid"] = i < frame.Modern.SettlementGridCoveragePercent.Length ? (int)frame.Modern.SettlementGridCoveragePercent[i] : 0;
                settlement["modernGridCutTile"] = i < frame.Modern.SettlementGridLineCutTile.Length ? frame.Modern.SettlementGridLineCutTile[i] : -1;
                settlement["modernCrude"] = i < frame.Modern.SettlementCrudeOilLitres.Length ? frame.Modern.SettlementCrudeOilLitres[i] : 0;
                settlement["modernFuel"] = i < frame.Modern.SettlementRefinedFuelLitres.Length ? frame.Modern.SettlementRefinedFuelLitres[i] : 0;
                settlement["modernEmissions"] = i < frame.Modern.SettlementEmissions.Length ? frame.Modern.SettlementEmissions[i] : 0;
                settlement["modernOperating"] = i < frame.Modern.SettlementOperatingFlags.Length ? (int)frame.Modern.SettlementOperatingFlags[i] : 0;
                settlement["modernSkyline"] = i < frame.Modern.SettlementSkylineFlags.Length ? (int)frame.Modern.SettlementSkylineFlags[i] : 0;
            }
#if DEBUG
            bool forcedModernOwn = forcedModern && frame.Modern.Active && frame.SettlementCiv[i] == Math.Max(0, frame.ViewerCiv) &&
                (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0;
            if (forcedModernOwn)
            {
                settlement["modernPreview"] = i == forcedWorkAt; // view-only site fallback for the Modern art fixture
                settlement["modernGrid"] = 75;
                settlement["modernCrude"] = 120;
                settlement["modernFuel"] = 60;
                settlement["modernEmissions"] = 38;
                settlement["modernOperating"] = 8191; // all documented Modern work bits, for active-state mesh variants
                settlement["modernSkyline"] = 255;     // public tower, station, refinery, airfield, mast, reactor and lit-grid cues
            }
#endif
            // the share, in percent, of its fighters holding a crossbow, a longbow and the war bow (docs/MVP/36): the figures carrying bows follow it
            settlement["bows"] = new int[] { frame.SettlementBowPct[i * 3], frame.SettlementBowPct[i * 3 + 1], frame.SettlementBowPct[i * 3 + 2] };
            settlement["muskets"] = i < frame.SettlementMusketPct.Length ? frame.SettlementMusketPct[i] : 0; // the drilled levy's look follows the muskets a town holds (docs/MVP/38 §5.6, 39 §6)
            // The Iron chapter's works at this settlement (counts per kind, in the order of "ironWorkIds"), the soldiers posted, and the build under way.
            if (frame.Iron.Active && frame.Iron.WorkKinds > 0 && (i + 1) * frame.Iron.WorkKinds <= frame.Iron.Works.Length)
            {
                var works = new int[frame.Iron.WorkKinds];
                for (int k = 0; k < works.Length; k++) works[k] = frame.Iron.Works[i * works.Length + k];
                settlement["ironWorks"] = works;
                settlement["soldiers"] = i < frame.Iron.Soldiers.Length ? (int)frame.Iron.Soldiers[i] : 0;
                settlement["forge"] = i < frame.Iron.Forge.Length ? (int)frame.Iron.Forge[i] : 0;
                settlement["faithOur"] = i < frame.Iron.OurFaithPermille.Length ? (int)frame.Iron.OurFaithPermille[i] : 0;
                settlement["faithForeign"] = i < frame.Iron.ForeignFaithPermille.Length ? (int)frame.Iron.ForeignFaithPermille[i] : 0;
                settlement["faithCiv"] = i < frame.Iron.ForeignFaithCiv.Length ? (int)frame.Iron.ForeignFaithCiv[i] : -1;
                settlement["missionaries"] = i < frame.Iron.Missionaries.Length ? (int)frame.Iron.Missionaries[i] : 0;
                settlement["facing"] = i < frame.Iron.FacingMask.Length ? (int)frame.Iron.FacingMask[i] : 0;
                settlement["provinceSeat"] = i < frame.Iron.ProvinceSeat.Length ? (int)frame.Iron.ProvinceSeat[i] : -1;
                settlement["contract"] = i < frame.Iron.Contract.Length ? (int)frame.Iron.Contract[i] : 0;
                settlement["ironBuildKind"] = i < frame.Iron.BuildKind.Length ? (int)frame.Iron.BuildKind[i] : -1;
                settlement["ironBuildPermille"] = i < frame.Iron.BuildPermille.Length ? (int)frame.Iron.BuildPermille[i] : 0;
            }
#if DEBUG
            if (forcedModernOwn && (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Capital) == 0 &&
                IronKindIndex("grid_line") is >= 0 and int modernGridLineAt)
            {
                var modernWorks = settlement.ContainsKey("ironWorks")
                    ? (int[])settlement["ironWorks"]
                    : new int[IronWorkKindCount()];
                if (modernGridLineAt < modernWorks.Length) modernWorks[modernGridLineAt] = 1;
                settlement["ironWorks"] = modernWorks;
            }
#endif
            if (frame.Fief.Active)
            {
                settlement["fiefWaterMillSources"] = i < frame.Fief.WaterMillSources.Length ? frame.Fief.WaterMillSources[i] : 0;
                settlement["fiefWindmillSources"] = i < frame.Fief.WindmillSources.Length ? frame.Fief.WindmillSources[i] : 0;
                settlement["fiefAvailablePowerHours"] = i < frame.Fief.AvailablePowerHours.Length ? frame.Fief.AvailablePowerHours[i] : 0L;
                settlement["fiefGrainCoverage"] = i < frame.Fief.GrainCoverage.Length ? frame.Fief.GrainCoverage[i] : 0L;
                settlement["fiefSawingUsed"] = i < frame.Fief.SawingUsed.Length ? frame.Fief.SawingUsed[i] : 0L;
                settlement["fiefCraftUsed"] = i < frame.Fief.CraftUsed.Length ? frame.Fief.CraftUsed[i] : 0L;
                settlement["fiefMonks"] = i < frame.Fief.Monks.Length ? (int)frame.Fief.Monks[i] : 0;
                settlement["fiefMonasteries"] = i < frame.Fief.Monasteries.Length ? (int)frame.Fief.Monasteries[i] : 0;
                settlement["fiefUniversities"] = i < frame.Fief.Universities.Length ? (int)frame.Fief.Universities[i] : 0;
                settlement["fiefHospitals"] = i < frame.Fief.Hospitals.Length ? (int)frame.Fief.Hospitals[i] : 0;
                settlement["fiefScholars"] = i < frame.Fief.Scholars.Length ? (int)frame.Fief.Scholars[i] : 0;
                settlement["fiefHospitalStaffed"] = i < frame.Fief.HospitalStaffed.Length && frame.Fief.HospitalStaffed[i] != 0;
                settlement["fiefConcentricCastle"] = i < frame.Fief.ConcentricCastle.Length && frame.Fief.ConcentricCastle[i] != 0;
                settlement["fiefArsenalStocked"] = i < frame.Fief.ArsenalStocked.Length && frame.Fief.ArsenalStocked[i] != 0;
            }
            if (frame.Discovery.Active)
            {
                settlement["discEngineers"] = i < frame.Discovery.Engineers.Length ? (int)frame.Discovery.Engineers[i] : 0;
                settlement["discOperatives"] = i < frame.Discovery.Operatives.Length ? (int)frame.Discovery.Operatives[i] : 0;
                settlement["discColony"] = i < frame.Discovery.Colony.Length ? (int)frame.Discovery.Colony[i] : 0;
                settlement["discGardenStaffed"] = i < frame.Discovery.GardenStaffed.Length && frame.Discovery.GardenStaffed[i] != 0;
                settlement["discCoal"] = i < frame.Discovery.CoalLitres.Length ? frame.Discovery.CoalLitres[i] : 0L;
                settlement["discEngines"] = i < frame.Discovery.Engines.Length ? (int)frame.Discovery.Engines[i] : 0;
                settlement["discOvens"] = i < frame.Discovery.Ovens.Length ? (int)frame.Discovery.Ovens[i] : 0;
                settlement["discFactoryCoverage"] = i < frame.Discovery.FactoryCoverage.Length ? frame.Discovery.FactoryCoverage[i] : 0L;
                settlement["discSoot"] = i < frame.Discovery.Soot.Length ? frame.Discovery.Soot[i] : 0L;
                settlement["discCanal"] = i < frame.Discovery.Canal.Length && frame.Discovery.Canal[i] != 0;
                settlement["discFleet"] = i < frame.Discovery.Fleet.Length && frame.Discovery.Fleet[i] != 0;
                settlement["discCargo"] = i < frame.Discovery.Cargo.Length ? (int)frame.Discovery.Cargo[i] : 0;
                settlement["discCrop"] = i < frame.Discovery.Crop.Length ? (int)frame.Discovery.Crop[i] : 0;
                // per-work state bytes (docs/MVP/39 §8.1): mine, engine, oven, factory, garden, society, exchange, galleon; low three bits state, the rest the reason
                if ((i + 1) * DiscoveryFrame.WorkKinds <= frame.Discovery.Work.Length)
                    settlement["discWorks"] = frame.Discovery.Work.AsSpan(i * DiscoveryFrame.WorkKinds, DiscoveryFrame.WorkKinds).ToArray();
            }
            if (frame.Industry.Active)
            {
                // the Industry readout of the viewer's own towns (docs/MVP/46 §9): counts of works at work, the pump house, institutes and lines, smoke, strikes and lamps
                IndustryFrame ind = frame.Industry;
                static int At(byte[] a, int k) => k < a.Length ? a[k] : 0;
                settlement["indWatt"] = At(ind.WattEngines, i);
                settlement["indMills"] = At(ind.Mills, i);
                settlement["indConverters"] = At(ind.Converters, i);
                settlement["indGenerators"] = At(ind.Generators, i);
                settlement["indTeachers"] = At(ind.Teachers, i);
                settlement["indPollution"] = At(ind.Pollution, i);
                settlement["indUnrest"] = At(ind.Unrest, i);
                settlement["indStrike"] = At(ind.Strike, i);
                settlement["indRail"] = At(ind.Rail, i);
                settlement["indTelegraph"] = At(ind.Telegraph, i);
                settlement["indCable"] = At(ind.Cable, i);
                settlement["indLit"] = At(ind.Lit, i);
                settlement["indSewer"] = At(ind.Sewer, i);
                settlement["indTerrace"] = At(ind.Terrace, i);
                settlement["indWaterworks"] = At(ind.Waterworks, i);
                settlement["indPolytechnic"] = At(ind.Polytechnic, i);
                settlement["indMuseum"] = At(ind.Museum, i);
                // a rival town in sight shows only what carries across the land: chimneys at work, a haze over them, and lamps at night (no counts, no strike)
                int chim = At(ind.Chimneys, i);
                if (chim != 0 && At(ind.Pollution, i) == 0 && At(ind.WattEngines, i) + At(ind.Mills, i) + At(ind.Converters, i) + At(ind.Generators, i) == 0)
                {
                    if ((chim & IndustryFrame.ChimneyWatt) != 0) settlement["indWatt"] = 1;
                    if ((chim & IndustryFrame.ChimneyMill) != 0) settlement["indMills"] = 1;
                    if ((chim & IndustryFrame.ChimneyConverter) != 0) settlement["indConverters"] = 1;
                    if ((chim & IndustryFrame.ChimneyGenerator) != 0) settlement["indGenerators"] = 1;
                    if ((chim & IndustryFrame.ChimneyLit) != 0) settlement["indLit"] = 1;
                    if ((chim & ~IndustryFrame.ChimneyLit) != 0) settlement["indPollution"] = 30;
                }
            }
#if DEBUG
            if (forcedInd && frame.Industry.Active && frame.SettlementCiv[i] == Math.Max(0, frame.ViewerCiv) && (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0)
            {
                // every own town is linked by rail and wire to the capital (=strike: the line is cut) and its air is thick
                settlement["indRail"] = forcedStrike ? 3 : 2; settlement["indTelegraph"] = 2; settlement["indLit"] = 1; settlement["indPollution"] = 70;
            }
            if (i == forcedWorkAt)
            {
                if (forcedForge >= 0) settlement["forge"] = forcedForge;
                if (forcedFaith >= 0)
                {
                    settlement["faithForeign"] = forcedFaith;
                    settlement["faithCiv"] = (Math.Max(0, frame.ViewerCiv) + 1) % 4;
                }
                if (forcedTrades)
                {
                    var tradeWorks = new int[IronWorkKindCount()];
                    if (settlement.ContainsKey("ironWorks")) ((int[])settlement["ironWorks"]).CopyTo(tradeWorks, 0);
                    foreach (string id in new[] { "press", "windlass_well", "frontier_wall_segment" })
                        if (IronKindIndex(id) is >= 0 and int tradeAt) tradeWorks[tradeAt] = 1;
                    settlement["ironWorks"] = tradeWorks;
                    settlement["facing"] = 1 << ((Math.Max(0, frame.ViewerCiv) + 1) % 4);
                }
                if (forcedProvince) { settlement["provinceSeat"] = i; settlement["contract"] = 1; }
                if (forcedWonders)
                {
                    var wonderWorks = new int[IronWorkKindCount()];
                    if (settlement.ContainsKey("ironWorks")) ((int[])settlement["ironWorks"]).CopyTo(wonderWorks, 0);
                    foreach (string id in new[] { "great_dome", "great_library" })
                        if (IronKindIndex(id) is >= 0 and int wonderAt) wonderWorks[wonderAt] = 1;
                    settlement["ironWorks"] = wonderWorks;
                }
                if (forcedSoldiers >= 0) settlement["soldiers"] = forcedSoldiers;
                if (forcedDisc && frame.Discovery.Active)
                {
                    var discWorks = new int[IronWorkKindCount()];
                    if (settlement.ContainsKey("ironWorks")) ((int[])settlement["ironWorks"]).CopyTo(discWorks, 0);
                    foreach (string id in new[] { "atmospheric_engine", "coke_oven", "factory", "castle", "bastion_fort", "botanical_garden", "learned_society", "exchange_house", "print_shop", "harbor", "galleon" })
                        if (IronKindIndex(id) is >= 0 and int discAt) discWorks[discAt] = 1;
                    settlement["ironWorks"] = discWorks;
                    settlement["discCoal"] = 40L << 32;
                    settlement["discFactoryCoverage"] = 1L << 32;
                    settlement["discEngineers"] = 2;
                    settlement["discOperatives"] = 3;
                    settlement["discSoot"] = 6L << 32; settlement["discCanal"] = true; settlement["discFleet"] = true;
                    settlement["discColony"] = HasArgument("--dev-colony=4") ? 4 : HasArgument("--dev-colony=3") ? 3 : HasArgument("--dev-colony=1") ? 1 : 2; // a colony in a state, to see the overlay
                    if (HasArgument("--dev-disc-more"))
                    {
                        settlement["discCargo"] = 1023; settlement["discCrop"] = OS.GetCmdlineUserArgs().Contains("--dev-disc-tobacco") ? 3 : 1;   // every crate and the maize staple, to see them
                        settlement["discWorks"] = new byte[] { 1, 1, 1, 1, 1, 1, 1, 1 };   // every work reads working, so a crewed galleon wears its anchor
                    }
                    if (ArgumentValue("--dev-disc-site=") is { } siteName && IronKindIndex(siteName) is >= 0 and int siteAt)
                    {
                        discWorks[siteAt] = 0;   // the named work is still going up: no finished one, a build site at 40%
                        settlement["ironWorks"] = discWorks;
                        settlement["ironBuildKind"] = siteAt;
                        settlement["ironBuildPermille"] = 400;
                    }
                    if (HasArgument("--dev-disc-states"))
                    {
                        // work states as the sim reports them (state | reason << 3): engine blocked (no coal), oven working, factory dormant (no operatives), garden, society and exchange dormant, galleon blocked (no crew)
                        settlement["discWorks"] = new byte[] { 1, 4 | 2 << 3, 1, 3 | 5 << 3, 3 | 7 << 3, 3 | 8 << 3, 3 | 9 << 3, 4 | 10 << 3 };
                        settlement["discCoal"] = 0L;
                    }
                }
                if (forcedInd && frame.Industry.Active)
                {
                    var indWorks = new int[IronWorkKindCount()];
                    if (settlement.ContainsKey("ironWorks")) ((int[])settlement["ironWorks"]).CopyTo(indWorks, 0);
                    foreach (string id in new[] { "watt_engine", "puddling_mill", "bessemer_converter", "generator_house", "gasworks", "waterworks", "polytechnic", "museum", "terrace_block", "sewer_system", "factory", "ironclad", "coaling_station", "cable_station", "coastal_battery", "great_exhibition_hall" })
                        if (IronKindIndex(id) is >= 0 and int indAt) indWorks[indAt] = id == "terrace_block" ? 2 : 1;
                    settlement["ironWorks"] = indWorks;
                    settlement["indWatt"] = 1; settlement["indMills"] = 1; settlement["indConverters"] = 1; settlement["indGenerators"] = 1; settlement["indLit"] = 1;
                    settlement["indSewer"] = 1; settlement["indWaterworks"] = 2; settlement["indPolytechnic"] = 2; settlement["indMuseum"] = 2; settlement["indStrike"] = forcedStrike ? 1 : 0;
                    settlement["discOperatives"] = 3; settlement["discFactoryCoverage"] = 1L << 32; settlement["discSoot"] = 6L << 32;
                }
                if (forcedModernOwn)
                {
                    var modernWorks = new int[IronWorkKindCount()];
                    if (settlement.ContainsKey("ironWorks")) ((int[])settlement["ironWorks"]).CopyTo(modernWorks, 0);
                    foreach (string id in new[] { "power_station", "hydroelectric_dam", "oil_well", "refinery", "research_laboratory", "computing_center", "reactor", "highway", "airfield", "broadcast_studio", "enrichment_works", "radar_station", "launch_site", "orbital_launch", "intelligence_service", "electric_arc_furnace" })
                        if (IronKindIndex(id) is >= 0 and int modernAt) modernWorks[modernAt] = 1;
                    if (IronKindIndex("terrace_block") is >= 0 and int suburbAt) modernWorks[suburbAt] = Math.Max(modernWorks[suburbAt], 2);
                    settlement["ironWorks"] = modernWorks;
                    int launchAt = IronKindIndex("orbital_launch");
                    if (launchAt >= 0) { settlement["ironBuildKind"] = launchAt; settlement["ironBuildPermille"] = 500; }
                }
                if (forcedWorks || forcedSite > 0)
                {
                    var works = new int[IronWorkKindCount()];
                    if (settlement.ContainsKey("ironWorks")) ((int[])settlement["ironWorks"]).CopyTo(works, 0);
                    if (forcedWorks)
                        foreach (string id in new[] { "academy", "theatre_arena", "bathhouse", "crane", "aqueduct" })
                            if (IronKindIndex(id) is >= 0 and int at) works[at] = 1;
                    settlement["ironWorks"] = works;
                    if (forcedSite > 0 && IronKindIndex("press") is >= 0 and int pressAt)
                    {
                        settlement["ironBuildKind"] = pressAt;
                        settlement["ironBuildPermille"] = Math.Clamp(forcedSite, 1, 3) * 333 - 200;
                    }
                }
            }
            if (i == forcedHarborAt)
            {
                var harborWorks = new int[IronWorkKindCount()];
                if (settlement.ContainsKey("ironWorks")) ((int[])settlement["ironWorks"]).CopyTo(harborWorks, 0);
                int harborAt = IronKindIndex("harbor"), lighthouseAt = IronKindIndex("great_lighthouse");
                if (harborAt >= 0 && (HasArgument("--dev-harbor") || forcedBlockade || forcedTrades || forcedIndCoast)) harborWorks[harborAt] = 1;
                if (forcedIndCoast && frame.Industry.Active)
                {
                    foreach (string id in new[] { "ironclad", "coaling_station", "cable_station", "coastal_battery" })
                        if (IronKindIndex(id) is >= 0 and int coastAt) harborWorks[coastAt] = 1;
                    _devCoastTile = frame.SettlementTile[i];
                    GD.Print($"DEVCOAST row={i} tile={frame.SettlementTile[i]} civ={frame.SettlementCiv[i]} pop={frame.SettlementPopulation[i]}");
                }
                if (forcedTrades && IronKindIndex("galley") is >= 0 and int galleyAt) harborWorks[galleyAt] = 1;
                if (lighthouseAt >= 0 && forcedWonders) harborWorks[lighthouseAt] = 1;
                settlement["ironWorks"] = harborWorks;
            }
            if (i == forcedLeanToAt && forcedDefense)
            {
                var kindsForced = new int[IronWorkKindCount()];
                if (settlement.ContainsKey("ironWorks")) ((int[])settlement["ironWorks"]).CopyTo(kindsForced, 0);
                int castleAt = IronKindIndex("castle"), gateAt = IronKindIndex("gatehouse");
                if (forcedGatehouse && gateAt >= 0) kindsForced[gateAt] = 1;
                if (forcedCastle >= 4 && castleAt >= 0) kindsForced[castleAt] = 1;
                settlement["ironWorks"] = kindsForced;
                if (forcedWalls > 0) { structures[19] = forcedWalls; settlement["structures"] = structures; }   // Structure.StoneWalls
                if (forcedCastle is >= 1 and <= 3 && castleAt >= 0)
                {
                    settlement["ironBuildKind"] = castleAt;
                    settlement["ironBuildPermille"] = forcedCastle * 333 - 200;
                }
                settlement["soldiers"] = Math.Max(4, (int)settlement.GetValueOrDefault("soldiers", 0));
            }
            if (i == forcedLeanToAt && !forcedDefense)
            {
                for (int kind = 1; kind <= 6; kind++) structures[kind] = 0;    // lean-to .. longhouse
                if (forcedHouses > 0) { structures[4] = structures[5] = structures[6] = forcedHouses; }
                else structures[1] = forcedLeanTos;
                settlement["structures"] = structures;
                settlement["halls"] = 0;
            }
            if (i == forcedTempleAt) settlement["temples"] = forcedTemples;
            if (i == forcedZigguratAt)
            {
                settlement["ziggurats"] = forcedZigguratStage >= 4 ? 1 : 0;
                settlement["zigguratPermille"] = forcedZigguratStage >= 4 ? 0 : forcedZigguratStage * 333 - 200;
            }
#endif
            settlements.Add(settlement);
        }
#if DEBUG
        // --dev-core-gallery: six settlements dressed as one of each stage for the settlement-core captures (Game.CoreGallery.cs)
        if (HasArgument("--dev-core-gallery") && session is not null) ApplyCoreGallery(frame, world, settlements, session);
#endif

        var monuments = new int[frame.MonumentCount * 5];
        for (int i = 0; i < frame.MonumentCount; i++)
        {
            monuments[i * 5] = frame.MonumentTile[i];
            monuments[i * 5 + 1] = frame.MonumentCiv[i];
            monuments[i * 5 + 2] = (int)frame.MonumentTick[i];
            monuments[i * 5 + 3] = frame.MonumentPopulation[i];
            monuments[i * 5 + 4] = i;
        }

        // worn trails: per trail (level, civ, trade, start, length), and one flat list of tiles (-1 = gap)
        var trailMeta = new int[frame.TrailCount * 5];
        for (int i = 0; i < frame.TrailCount; i++)
        {
            trailMeta[i * 5] = frame.TrailLevel[i];
            trailMeta[i * 5 + 1] = frame.TrailCiv[i];
            trailMeta[i * 5 + 2] = frame.TrailTrade[i] ? 1 : 0;
            trailMeta[i * 5 + 3] = frame.TrailStart[i];
            trailMeta[i * 5 + 4] = frame.TrailLength[i];
        }

        // paved roads (TRN-07): per road (settlement index, start, length, bridged) and one flat list of tiles (-1 = not in sight)
        int roadCount = frame.Iron.Active ? frame.Iron.RoadCount : 0;
        var roadMeta = new int[roadCount * 4];
        for (int i = 0; i < roadCount; i++)
        {
            roadMeta[i * 4] = frame.Iron.RoadSettlement[i];
            roadMeta[i * 4 + 1] = frame.Iron.RoadStart[i];
            roadMeta[i * 4 + 2] = frame.Iron.RoadLength[i];
            roadMeta[i * 4 + 3] = frame.Iron.RoadBridged[i];
        }
        int[] roadTiles = frame.Iron.Active ? Slice(frame.Iron.RoadTiles, frame.Iron.RoadTileCount) : Array.Empty<int>();
#if DEBUG
        // --dev-roads: paved, bridged roads from the capital to the viewer civilization's other towns (or the nearest town) to photograph them
        if (HasArgument("--dev-roads"))
        {
            int capitalAt = -1;
            for (int i = 0; i < frame.SettlementCount; i++)
                if (frame.SettlementCiv[i] == Math.Max(0, frame.ViewerCiv) && (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0
                    && (capitalAt < 0 || frame.SettlementPopulation[i] > frame.SettlementPopulation[capitalAt])) capitalAt = i;
            var metaList = new List<int>();
            var tileList = new List<int>();
            for (int i = 0; i < frame.SettlementCount && capitalAt >= 0; i++)
            {
                if (i == capitalAt || (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) != 0) continue;
                int from = frame.SettlementTile[capitalAt], to = frame.SettlementTile[i];
                int steps = Math.Max(1, CivSim.Sim.World.HexGrid.Distance(from, to, frame.Width));
                if (steps > 45) continue;
                CivSim.Sim.World.HexGrid.Coordinates(from, frame.Width, out int fx, out int fy);
                CivSim.Sim.World.HexGrid.Coordinates(to, frame.Width, out int tx, out int ty);
                metaList.AddRange(new[] { i, tileList.Count, steps + 1, 1 });
                for (int k = 0; k <= steps; k++) tileList.Add(CivSim.Sim.World.HexGrid.Index(fx + (tx - fx) * k / steps, fy + (ty - fy) * k / steps, frame.Width, frame.Height));
            }
            if (metaList.Count == 0 && capitalAt >= 0 && frame.Discovery.Active)
            {
                // dev aid: a straight road, capital end first, to the first settlement's tile from a land tile eight hexes away, so the turnpike's gate and coach show
                int home = frame.SettlementTile[capitalAt], far = -1;
                for (int tile = 0; tile < frame.Width * frame.Height && far < 0; tile++)
                    if (world.Biome[tile] > 1 && HexLayout.Distance(tile, home, frame.Width) == 8) far = tile;
                if (far >= 0)
                {
                    CivSim.Sim.World.HexGrid.Coordinates(far, frame.Width, out int fx, out int fy);
                    CivSim.Sim.World.HexGrid.Coordinates(home, frame.Width, out int tx, out int ty);
                    metaList.AddRange(new[] { capitalAt, 0, 9, 1 });
                    for (int k = 0; k <= 8; k++) tileList.Add(CivSim.Sim.World.HexGrid.Index(fx + (tx - fx) * k / 8, fy + (ty - fy) * k / 8, frame.Width, frame.Height));
                    DevRoadFarTile = tileList[6];   // the gate tile: two out from the town
                }
            }
            roadMeta = metaList.ToArray();
            roadTiles = tileList.ToArray();
        }
#endif

        // sieges the viewer is party to or sees (WAR-09): per siege (settlement index in the sim, besieger, engines, seasons, wall integrity in permille, the
        // tile the besieger's host comes from or -1)
        int siegeCount = frame.Iron.Active ? frame.Iron.SiegeCount : 0;
        var sieges = new int[siegeCount * 6];
        for (int i = 0; i < siegeCount; i++)
        {
            sieges[i * 6] = frame.Iron.SiegeSettlement[i];
            sieges[i * 6 + 1] = frame.Iron.SiegeBesieger[i];
            sieges[i * 6 + 2] = frame.Iron.SiegeEngines[i];
            sieges[i * 6 + 3] = frame.Iron.SiegeSeasons[i];
            sieges[i * 6 + 4] = frame.Iron.SiegeIntegrityPermille[i];
            sieges[i * 6 + 5] = frame.Iron.SiegeOriginTile[i];
        }
#if DEBUG
        // --dev-siege=INTEGRITY (permille, 0 to 1000): the viewer civilization's biggest town is besieged by a rival with three engines; --dev-siege-from=TILE
        // says where from (otherwise a way the renderer picks)
        if (ArgumentValue("--dev-siege=") is { } siegeArg && int.TryParse(siegeArg, out int siegeIntegrity))
        {
            int besiegedAt = -1;
            for (int i = 0; i < frame.SettlementCount; i++)
                if (frame.SettlementCiv[i] == Math.Max(0, frame.ViewerCiv) && (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0
                    && (besiegedAt < 0 || frame.SettlementPopulation[i] > frame.SettlementPopulation[besiegedAt])) besiegedAt = i;
            if (besiegedAt >= 0)
            {
                int from = ArgumentValue("--dev-siege-from=") is { } fromArg && int.TryParse(fromArg, out int fromTile) ? fromTile : -1;
                sieges = new[] { frame.SettlementIndex[besiegedAt], (Math.Max(0, frame.ViewerCiv) + 1) % 4, 3, 2, Math.Clamp(siegeIntegrity, 0, 1000), from };
            }
        }
#endif

        // terraced fields (AGR-08) and harbor blockades (SEA-09)
        int[] terraceTiles = frame.Iron.Active ? Slice(frame.Iron.TerraceTiles, frame.Iron.TerraceTileCount) : Array.Empty<int>();
        int blockadeCount = frame.Iron.Active ? frame.Iron.BlockadeCount : 0;
        var blockades = new int[blockadeCount * 3];
        for (int i = 0; i < blockadeCount; i++)
        {
            blockades[i * 3] = frame.Iron.BlockadeHarbor[i];
            blockades[i * 3 + 1] = frame.Iron.BlockadeCiv[i];
            blockades[i * 3 + 2] = frame.Iron.BlockadeOrigin[i];
        }

#if DEBUG
        if (forcedTerraces || forcedBlockade)
        {
            int capitalAt = -1;
            for (int i = 0; i < frame.SettlementCount; i++)
                if (frame.SettlementCiv[i] == Math.Max(0, frame.ViewerCiv) && (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0
                    && (capitalAt < 0 || frame.SettlementPopulation[i] > frame.SettlementPopulation[capitalAt])) capitalAt = i;
            if (capitalAt >= 0 && forcedTerraces)
            {
                Span<int> around = stackalloc int[6];
                int found = CivSim.Sim.World.HexGrid.Neighbors(frame.SettlementTile[capitalAt], frame.Width, frame.Height, around);
                var extra = new List<int>(terraceTiles);
                for (int k = 0; k < found && extra.Count < 3; k++) if (world.Biome[around[k]] > 1) extra.Add(around[k]);
                terraceTiles = extra.ToArray();
            }
        }
#endif
#if DEBUG
        if (forcedBlockade && forcedHarborAt >= 0) blockades = new[] { frame.SettlementIndex[forcedHarborAt], (Math.Max(0, frame.ViewerCiv) + 1) % 4, 0 };
#endif
        // small-prop looks of the Iron Age per civilization, and the tributes and leagues the viewer is party to
        int[] ironLooks = frame.Iron.Active ? (int[])frame.Iron.CivLooks.Clone() : Array.Empty<int>();
        int tributeCount = frame.Iron.Active ? frame.Iron.TributeCount : 0;
        var tributes = new int[tributeCount * 2];
        for (int i = 0; i < tributeCount; i++) { tributes[i * 2] = frame.Iron.TributeOverlord[i]; tributes[i * 2 + 1] = frame.Iron.TributeSubject[i]; }
        int[] leagues = frame.Iron.Active ? Slice(frame.Iron.LeagueMembers, frame.Iron.LeagueCount) : Array.Empty<int>();
        int[] modernBlocs = ModernBlocMasks(frame);
        int[] modernFallout = ModernFallout(frame);
        int[] modernReservoir = ModernReservoir(frame);
        int[] modernSoftClaim = ModernSoftClaim(frame);
        int[] modernHighwayRoutes = ModernRoutePairs(frame.Modern, true);
        int[] modernHighwayTraffic = ModernHighwayTraffic(frame.Modern);
        int[] modernAirRoutes = ModernRoutePairs(frame.Modern, false);
        int[] modernFrontEdges = ModernFrontEdges(frame.Modern);
#if DEBUG
        {
            int viewerCivDev = Math.Max(0, frame.ViewerCiv), nextCiv = (viewerCivDev + 1) % 4;
            if (HasArgument("--dev-tribute")) tributes = new[] { nextCiv, viewerCivDev };
            if (HasArgument("--dev-league")) leagues = new[] { (1 << viewerCivDev) | (1 << nextCiv) };
            if (HasArgument("--dev-roads") && frame.Discovery.Active && viewerCivDev < ironLooks.Length) ironLooks[viewerCivDev] |= IronFrame.LookTurnpike;
            if (HasArgument("--dev-ind-works") && frame.Industry.Active && viewerCivDev < ironLooks.Length) ironLooks[viewerCivDev] |= IronFrame.LookSteam;   // the viewer holds SEA-14: its lanes carry steamships   // the viewer holds TRN-10, to see the gate and coach
            if (forcedModern && frame.Modern.Active)
            {
                int capitalTile = -1, routeTile = -1;
                for (int i = 0; i < frame.SettlementCount; i++)
                {
                    if (frame.SettlementCiv[i] != viewerCivDev || (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) != 0) continue;
                    if ((frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Capital) != 0) capitalTile = frame.SettlementTile[i];
                    else if (routeTile < 0) routeTile = frame.SettlementTile[i];
                }
                if (capitalTile < 0)
                    for (int i = 0; i < frame.SettlementCount; i++)
                        if (frame.SettlementCiv[i] == viewerCivDev && (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0)
                        { capitalTile = frame.SettlementTile[i]; break; }
                if (capitalTile >= 0 && routeTile >= 0)
                {
                    modernHighwayRoutes = new[] { capitalTile, routeTile };
                    modernHighwayTraffic = new[] { 7 };
                    modernAirRoutes = new[] { capitalTile, routeTile };
                }
                if (HasArgument("--dev-modern-grid-cut") && capitalTile >= 0)
                {
                    modernAirRoutes = Array.Empty<int>(); // keep the grid-cut flag clear in this renderer-only preview
                    for (int route = 0; route < modernHighwayTraffic.Length; route++)
                        if (modernHighwayTraffic[route] > 0)
                            modernHighwayTraffic[route] = Math.Max(1, (modernHighwayTraffic[route] + 1) / 2);
                    for (int i = 0; i < frame.SettlementCount; i++)
                    {
                        if (frame.SettlementCiv[i] != viewerCivDev || (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Capital) != 0 ||
                            (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) != 0) continue;
                        int cutTile = ModernLineMidpoint(capitalTile, frame.SettlementTile[i], frame.Width, frame.Height);
                        if (cutTile < 0) continue;
                        var settlement = (Godot.Collections.Dictionary)settlements[i];
                        settlement["modernGridCutTile"] = cutTile;
                    }
                }
                if (HasArgument("--dev-modern-idle-highway"))
                    modernHighwayTraffic = new int[modernHighwayRoutes.Length / 2];
            }
        }
#endif

        var plots = new int[frame.PlotCount * 2];
        for (int i = 0; i < frame.PlotCount; i++)
        {
            plots[i * 2] = frame.PlotTile[i];
            plots[i * 2 + 1] = frame.PlotKind[i];
        }
#if DEBUG
        if (forcedTerraces)
        {
            // the terraced tiles are fields too: make sure each one is a plot
            var withTerraces = new List<int>(plots);
            foreach (int tile in terraceTiles)
            {
                bool present = false;
                for (int i = 0; i < plots.Length; i += 2) if (plots[i] == tile) { present = true; withTerraces[i + 1] = 0; }
                if (!present) { withTerraces.Add(tile); withTerraces.Add(0); }
            }
            plots = withTerraces.ToArray();
        }
#endif

        byte[] foodOverlay = BuildFoodOverlay(frame);
        Godot.Collections.Array supplyFlows = BuildSupplyFlows(frame);
        byte[] forecastOverlay = BuildFoodForecastOverlay(frame);
        byte[] methodOverlay = BuildMethodOverlay(frame);
        byte[] methodFallbackOverlay = BuildMethodFallbackOverlay(frame);
        byte[] e3OverlayBytes = BuildE3OverlayBytes(frame, world);
        // Every visible tile that can hold wood is banded by its standing stock; sea, ice, tundra, desert and peaks hold none and stay clear.
        var forestOverlay = new byte[tiles];
        for (int tile = 0; tile < tiles; tile++)
            if (frame.Visibility[tile] == (byte)TileVisibility.Visible && CarriesWood((Biome)world.Biome[tile])) forestOverlay[tile] = (byte)(frame.ForestBand[tile] + 1);

        // How full each visible tile's stand of wood is, in sixteenths (0-15): the renderer thins and restores its trees to match.
        var forestFill = new byte[tiles];
        for (int tile = 0; tile < tiles; tile++)
            if (frame.Visibility[tile] == (byte)TileVisibility.Visible) forestFill[tile] = (byte)(frame.ForestFill[tile] >> 4);

        // Texture bytes are built here (fast) instead of pixel by pixel in the renderer's script.
        var stateBytes = new byte[tiles * 4];
        var overlayBytes = new byte[tiles * 4];
        for (int i = 0; i < tiles; i++)
        {
            int o = i * 4;
            stateBytes[o] = (byte)Math.Clamp(frame.Owner[i] + 1, 0, 255);
            stateBytes[o + 1] = frame.Claim[i];
            stateBytes[o + 2] = frame.Visibility[i] switch { 0 => (byte)0, 1 => (byte)128, _ => (byte)255 };
            stateBytes[o + 3] = (byte)Math.Clamp(frame.Claimant[i] + 1, 0, 255);
            overlayBytes[o] = foodOverlay[i];
            overlayBytes[o + 1] = forecastOverlay[i];
            overlayBytes[o + 2] = methodOverlay[i];
            overlayBytes[o + 3] = methodFallbackOverlay[i];
        }
        var owners = new int[tiles];
        for (int i = 0; i < tiles; i++) owners[i] = frame.Owner[i];
        var claimants = ToIntArray(frame.Claimant, tiles);
        var payload = new Godot.Collections.Dictionary
        {
            ["width"] = frame.Width,
            ["height"] = frame.Height,
            ["tick"] = frame.Tick,
            ["year"] = frame.Year,
            ["seasonOfYear"] = frame.SeasonOfYear,
            ["owner"] = owners,
            ["claimant"] = claimants,
            ["claim"] = Slice(frame.Claim, tiles),
            ["visibility"] = Slice(frame.Visibility, tiles),
            ["camps"] = Slice(frame.CampTile, frame.CampCount),
            ["campCiv"] = ToIntArray(frame.CampCiv, frame.CampCount),
            ["campKind"] = Slice(frame.CampKind, frame.CampCount),
            ["campParent"] = Slice(frame.CampParent, frame.CampCount),
            ["campDeposit"] = Slice(frame.CampDeposit, frame.CampCount),
            ["campCrew"] = ToIntArray(frame.CampCrew, frame.CampCount),
            ["campBuilt"] = Slice(frame.CampBuilt, frame.CampCount),
            ["campMineHead"] = Slice(frame.CampMineHead, frame.CampCount),
            ["beacons"] = Slice(frame.BeaconTile, frame.BeaconCount),
            ["beaconCiv"] = ToIntArray(frame.BeaconCiv, frame.BeaconCount),
            ["stateBytes"] = stateBytes,
            ["overlayBytes"] = overlayBytes,
            ["e3OverlayBytes"] = e3OverlayBytes,
            ["forestOverlay"] = forestOverlay,
            ["forestFill"] = forestFill,
            ["supplyFlows"] = supplyFlows,
            ["figures"] = figures,
            ["legends"] = legendNames,
            ["renderedFigureCount"] = renderedFigureCount,
            ["ghosts"] = ghosts,
            ["herds"] = herds,
            ["settlements"] = settlements,
            ["monuments"] = monuments,
            ["seaTier"] = ToIntArray(frame.CivSeaTier, frame.CivSeaTier.Length),
            ["signalCivs"] = ToIntArray(frame.CivSignals, frame.CivSignals.Length),
            ["burnLearned"] = BurnLearnedTicks(frame),
            ["feastLearned"] = LearnedTicks(frame.CivFeastLearned),
            ["dogCivs"] = ToIntArray(frame.CivDogs, frame.CivDogs.Length),
            ["civLooks"] = ToIntArray(frame.CivLooks, frame.CivLooks.Length),
            ["civCharters"] = ToIntArray(frame.CivCharter, frame.CivCharter.Length),
            ["trailMeta"] = trailMeta,
            ["trailTiles"] = Slice(frame.TrailTiles, frame.TrailTileCount),
            ["sieges"] = sieges,
            ["ironLooks"] = ironLooks,
            ["tributes"] = tributes,
            ["leagues"] = leagues,
            ["modernBlocs"] = modernBlocs,
            ["modernFallout"] = modernFallout,
            ["modernReservoir"] = modernReservoir,
            ["modernSoftClaim"] = modernSoftClaim,
            ["modernHighwayRoutes"] = modernHighwayRoutes,
            ["modernHighwayTraffic"] = modernHighwayTraffic,
            ["modernAirRoutes"] = modernAirRoutes,
            ["modernFrontEdges"] = modernFrontEdges,
            ["modernStrikes"] = ModernStrikes(frame),
            ["terraceTiles"] = terraceTiles,
            ["blockades"] = blockades,
            ["viewerCiv"] = frame.ViewerCiv,
            ["outbreaks"] = Outbreaks(frame),
            ["spreads"] = Spreads(frame),
            ["fiefActive"] = frame.Fief.Active,
            ["discoveryActive"] = frame.Discovery.Active,
            ["industryActive"] = frame.Industry.Active,
            ["modernActive"] = frame.Modern.Active,
            ["modernClimateActive"] = frame.Modern.ClimateActive,
            ["modernClimateStressPercent"] = frame.Modern.ClimateStressPercent,
            ["discLanes"] = DiscoveryLanes(frame, world),
            ["discCapitalTile"] = frame.Discovery.CapitalTile,
            ["discPits"] = DiscoveryPits(frame, world),
            ["discWrecks"] = DiscoveryWrecks(frame, world),
            ["discFoundings"] = DiscoveryFoundings(frame, world),
            ["discSocietyStaffed"] = frame.Discovery.SocietyStaffed,
            ["discExchangeStaffed"] = frame.Discovery.ExchangeStaffed,
            ["discChronometer"] = frame.Discovery.ChronometerHeld,
            ["discTelescope"] = frame.Discovery.TelescopeHeld,
            ["discEmbassyMask"] = frame.Discovery.EmbassyMask,
            ["roadMeta"] = roadMeta,
            ["roadTiles"] = roadTiles,
            ["plots"] = plots,
            ["foodOverlay"] = foodOverlay,
            ["forecastOverlay"] = forecastOverlay,
            ["methodOverlay"] = methodOverlay,
            ["methodFallbackOverlay"] = methodFallbackOverlay,
        };
        if (includeWorld)
        {
            payload["biome"] = world.Biome;
            payload["elevation"] = world.Elevation;
            var worldFlags = new int[tiles];
            for (int i = 0; i < tiles; i++) worldFlags[i] = world.Flags[i];
            payload["flags"] = worldFlags;
            var ironIds = new Godot.Collections.Array();
            for (int k = 0; k < IronWorkKindCount(); k++) ironIds.Add(CivSim.Sim.Economy.LivingEconomyModel.IronWorkId(k));
            payload["ironWorkIds"] = ironIds;
            var coreDistrictIds = new Godot.Collections.Array();
            foreach (string name in Enum.GetNames<CoreDistrict>())
                if (name != nameof(CoreDistrict.Count)) coreDistrictIds.Add(name);
            payload["coreDistrictIds"] = coreDistrictIds;
        }
        return payload;
    }

    /// <summary>Collective-security pact membership for the Modern world pennants; excludes ordinary Iron leagues.</summary>
    private static int[] ModernBlocMasks(MatchFrame frame)
    {
        if (!frame.Modern.Active || !frame.Iron.Active || frame.Iron.LeagueCount == 0) return Array.Empty<int>();
        var masks = new List<int>();
        for (int i = 0; i < frame.Iron.LeagueCount; i++)
            if (i < frame.Iron.LeagueCollectiveSecurity.Length && frame.Iron.LeagueCollectiveSecurity[i] != 0)
                masks.Add(frame.Iron.LeagueMembers[i]);
        return masks.ToArray();
    }

    /// <summary>Visible Modern fallout as tile/level pairs. The simulation frame has already applied fog-of-war filtering.</summary>
    private static int[] ModernFallout(MatchFrame frame)
    {
        ModernFrame modern = frame.Modern;
        if (!modern.Active || modern.FalloutTileCount == 0) return Array.Empty<int>();
        var pairs = new int[modern.FalloutTileCount * 2];
        for (int i = 0; i < modern.FalloutTileCount; i++)
        {
            pairs[i * 2] = modern.FalloutTile[i];
            pairs[i * 2 + 1] = modern.FalloutLevel[i];
        }
        return pairs;
    }

    /// <summary>Visible Modern reservoir tiles. The simulation frame has already applied fog-of-war filtering.</summary>
    private static int[] ModernReservoir(MatchFrame frame)
    {
        ModernFrame modern = frame.Modern;
        if (!modern.Active || modern.ReservoirTileCount == 0) return Array.Empty<int>();
        var tiles = new int[modern.ReservoirTileCount];
        Array.Copy(modern.ReservoirTile, tiles, modern.ReservoirTileCount);
        return tiles;
    }

    /// <summary>Viewer-filtered soft-claim projections as tile, projector civ, strength-percent triples.</summary>
    private static int[] ModernSoftClaim(MatchFrame frame)
    {
        ModernFrame modern = frame.Modern;
        if (!modern.Active || modern.SoftClaimCount == 0) return Array.Empty<int>();
        var triples = new int[modern.SoftClaimCount * 3];
        for (int i = 0; i < modern.SoftClaimCount; i++)
        {
            triples[i * 3] = modern.SoftClaimTile[i];
            triples[i * 3 + 1] = modern.SoftClaimProjectorCiv[i];
            triples[i * 3 + 2] = modern.SoftClaimStrength[i];
        }
        return triples;
    }

    /// <summary>Viewer-owned Modern transport routes flattened as from/to tile pairs.</summary>
    private static int[] ModernRoutePairs(ModernFrame modern, bool highway)
    {
        if (!modern.Active) return Array.Empty<int>();
        int count = highway ? modern.HighwayRouteCount : modern.AirRouteCount;
        if (count == 0) return Array.Empty<int>();
        int[] from = highway ? modern.HighwayRouteFromTile : modern.AirRouteFromTile;
        int[] to = highway ? modern.HighwayRouteToTile : modern.AirRouteToTile;
        var pairs = new int[count * 2];
        for (int i = 0; i < count; i++)
        {
            pairs[i * 2] = from[i];
            pairs[i * 2 + 1] = to[i];
        }
        return pairs;
    }

    /// <summary>Renderer vehicle-token counts aligned with the viewer-owned connected highway pairs.</summary>
    private static int[] ModernHighwayTraffic(ModernFrame modern)
    {
        if (!modern.Active || modern.HighwayRouteCount == 0) return Array.Empty<int>();
        var vehicles = new int[modern.HighwayRouteCount];
        for (int i = 0; i < vehicles.Length; i++)
            vehicles[i] = i < modern.HighwayTrafficVehicleCount.Length ? modern.HighwayTrafficVehicleCount[i] : 0;
        return vehicles;
    }

    /// <summary>Interior axial tile used only by the Debug Modern cut-line renderer fixture.</summary>
    private static int ModernLineMidpoint(int fromTile, int toTile, int width, int height)
    {
        int steps = CivSim.Sim.World.HexGrid.Distance(fromTile, toTile, width);
        if (steps < 2) return -1;
        CivSim.Sim.World.HexGrid.Coordinates(fromTile, width, out int fromX, out int fromY);
        CivSim.Sim.World.HexGrid.Coordinates(toTile, width, out int toX, out int toY);
        int fromQ = fromX - (fromY - (fromY & 1)) / 2;
        int toQ = toX - (toY - (toY & 1)) / 2;
        int at = Math.Clamp(steps / 2, 1, steps - 1);
        long qNumerator = (long)fromQ * steps + (long)(toQ - fromQ) * at;
        long rNumerator = (long)fromY * steps + (long)(toY - fromY) * at;
        long yNumerator = -qNumerator - rNumerator;
        long q = RoundModernLineCoordinate(qNumerator, steps);
        long cubeY = RoundModernLineCoordinate(yNumerator, steps);
        long r = RoundModernLineCoordinate(rNumerator, steps);
        long qError = Math.Abs(q * steps - qNumerator);
        long yError = Math.Abs(cubeY * steps - yNumerator);
        long rError = Math.Abs(r * steps - rNumerator);
        if (qError >= yError && qError >= rError) q = -cubeY - r;
        else if (yError >= rError) cubeY = -q - r;
        else r = -q - cubeY;
        int row = checked((int)r);
        int column = checked((int)(q + (row - (row & 1)) / 2));
        return CivSim.Sim.World.HexGrid.Index(column, row, width, height);
    }

    private static long RoundModernLineCoordinate(long numerator, int denominator)
    {
        long half = denominator / 2;
        return numerator >= 0
            ? (numerator + half) / denominator
            : -((-numerator + half) / denominator);
    }

    /// <summary>Viewer-visible DEF-12 front-line edges flattened as adjacent tile pairs.</summary>
    private static int[] ModernFrontEdges(ModernFrame modern)
    {
        if (!modern.Active || modern.FrontEdgeCount == 0) return Array.Empty<int>();
        var pairs = new int[modern.FrontEdgeCount * 2];
        for (int i = 0; i < modern.FrontEdgeCount; i++)
        {
            pairs[i * 2] = modern.FrontEdgeTileA[i];
            pairs[i * 2 + 1] = modern.FrontEdgeTileB[i];
        }
        return pairs;
    }

    /// <summary>Recent successful nuclear strikes already filtered through the viewer's event stream: origin tile, target tile, strike tick.</summary>
    private static int[] ModernStrikes(MatchFrame frame)
    {
        if (!frame.Modern.Active || frame.EventCount == 0) return Array.Empty<int>();
        const int maxStrikes = 8;
        var rows = new List<int>(maxStrikes * 3);
        for (int i = 0; i < frame.EventCount; i++)
        {
            ViewEvent ev = frame.Events[i];
            // A resolved row with casualties identifies a real impact; intercepted launches and empty targets leave no crater.
            if (ev.Kind != ViewEventKind.NuclearStrikeResolved || ev.A <= 0 || ev.C < 0 || ev.Tile < 0) continue;
            // Omniscient gallery frames contain one resolution record for each side; draw one trail for each strike.
            if (frame.ViewerCiv < 0 && ev.Other >= 0 && ev.Civ > ev.Other) continue;
            rows.Add(ev.C);
            rows.Add(ev.Tile);
            rows.Add((int)Math.Clamp(ev.Tick, 0, int.MaxValue));
            if (rows.Count > maxStrikes * 3) rows.RemoveRange(0, 3);
        }
        return rows.ToArray();
    }

    /// <summary>Viewer-fair E3 map layers: known deposits, mine status, settlement Cohesion bands and compact routes.</summary>
    /// <summary>The Discovery frame's ocean lanes flattened for the renderer: from tile, to tile, civilization, volume in permille, four ints a lane (docs/MVP/39 §7.2).</summary>
    /// <summary>Tiles the dev work-state aid (<c>--dev-disc-states</c>) picked, so the capture scenario can frame them. Always declared (the scenarios compile in every build); only a Debug run sets them.</summary>
    internal static int DevPitTile = -1, DevWreckTile = -1, DevCaneTile = -1, DevFoundingTile = -1, DevRoadFarTile = -1;

    /// <summary>The viewer's worked deep coal pits, two ints each: tile, state (1 flooded, 2 pumped).</summary>
    private static int[] DiscoveryPits(MatchFrame frame, WorldView world)
    {
        DiscoveryFrame d = frame.Discovery;
#if DEBUG
        if (d.Active && d.PitCount == 0 && frame.SettlementCount > 0 && (OS.GetCmdlineUserArgs().Contains("--dev-disc-states") || OS.GetCmdlineUserArgs().Contains("--dev-disc-pumped")))
        {
            // dev aid: the coal tile nearest the first settlement shows as a flooded pit
            int home = frame.SettlementTile[0], coal = -1;
            for (int tile = 0; tile < frame.Width * frame.Height; tile++)
                if (world.Deposit[tile] == (byte)DepositKind.Coal && (coal < 0 || HexLayout.Distance(tile, home, frame.Width) < HexLayout.Distance(coal, home, frame.Width))) coal = tile;
            if (coal >= 0) { DevPitTile = coal; return new[] { coal, OS.GetCmdlineUserArgs().Contains("--dev-disc-pumped") ? 2 : 1 }; }
        }
#endif
        if (!d.Active || d.PitCount == 0) return Array.Empty<int>();
        var flat = new int[d.PitCount * 2];
        for (int i = 0; i < d.PitCount; i++) { flat[i * 2] = d.PitTile[i]; flat[i * 2 + 1] = d.PitState[i]; }
        return flat;
    }

    /// <summary>New colonies the viewer was told of in the last few seconds (docs/MVP/39 §7.3): the tile and when the HUD heard of it. Main thread only.</summary>
    internal static readonly List<(int Tile, ulong At)> ColonyFoundings = new();
    private const ulong FoundingShownMs = 12000;

    internal static void NoteColonyFounded(int tile) => ColonyFoundings.Add((tile, Time.GetTicksMsec()));

    /// <summary>The tiles of the foundings still on show: a beached caravel and settlers stand there for a few seconds, then the list empties.</summary>
    /// <summary>
    /// The viewer's sick towns for the map: (tile, strength in permille, flags) a town. Fever is mild, plague worst; the second and last season of one is fainter. Flags: the low three bits are the
    /// <see cref="OutbreakClass"/>, bits 3 to 4 where it came from (0 home-grown or unknown, 1 caught from another of the viewer's towns, 2 arrived with a trade delivery) and bit 5 the second season.
    /// </summary>
    private static int[] Outbreaks(MatchFrame frame)
    {
        var list = new List<int>();
        for (int i = 0; i < frame.SettlementCount; i++)
        {
            int packed = frame.SettlementOutbreak[i];
            int sick = packed & 0x0F;
            if (sick == 0) continue;
            int strength = sick switch { 1 => 450, 2 => 600, 3 => 800, _ => 1000 };
            bool second = (packed & 0x10) != 0;
            if (second) strength = strength * 7 / 10;
            list.Add(frame.SettlementTile[i]); list.Add(strength); list.Add(sick | (frame.SettlementOutbreakKind[i] & 3) << 3 | (second ? 1 << 5 : 0));
        }
#if DEBUG
        DevOutbreaks(frame, list, null);
#endif
        return list.ToArray();
    }

    /// <summary>How sickness travelled in the last three years: (from tile, to tile, kind | class << 4, seasons ago) a jump, oldest first. Only jumps whose two towns are both on the map.</summary>
    private static int[] Spreads(MatchFrame frame)
    {
        var list = new List<int>();
        for (int e = 0; e < frame.SpreadCount; e++)
        {
            int from = frame.IndexOfSettlement(frame.SpreadFrom[e]), to = frame.IndexOfSettlement(frame.SpreadTo[e]);
            if (from < 0 || to < 0) continue;
            list.Add(frame.SettlementTile[from]); list.Add(frame.SettlementTile[to]);
            list.Add((frame.SpreadKind[e] & 15) | (frame.SpreadClass[e] & 15) << 4); list.Add(frame.SpreadAge[e]);
        }
#if DEBUG
        DevOutbreaks(frame, null, list);
#endif
        return list.ToArray();
    }

#if DEBUG
    /// <summary>
    /// <c>--dev-outbreak</c> (Debug builds): for captures, the viewer's first four towns are made sick as a chain that the sim rarely shows in one frame: fever starts at the first town, flux is caught from it by the
    /// second, pox by the third from the second, plague arrives at the fourth by trade from the first; with older jumps behind them. View only: the simulation is not touched.
    /// </summary>
    private static void DevOutbreaks(MatchFrame frame, List<int>? outbreaks, List<int>? spreads)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--dev-outbreak")) return;
        var own = new List<int>();
        for (int i = 0; i < frame.SettlementCount; i++)
            if (frame.SettlementCiv[i] == Math.Max(0, frame.ViewerCiv) && (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) == 0 && frame.SettlementPopulation[i] > 0) own.Add(i);
        if (own.Count < 2) return;
        // the towns nearest the first one make the chain, so the jumps are short enough to see together
        int firstTile = frame.SettlementTile[own[0]];
        own.Sort((x, y) =>
        {
            int dx1 = frame.SettlementTile[x] % frame.Width - firstTile % frame.Width, dy1 = frame.SettlementTile[x] / frame.Width - firstTile / frame.Width;
            int dx2 = frame.SettlementTile[y] % frame.Width - firstTile % frame.Width, dy2 = frame.SettlementTile[y] / frame.Width - firstTile / frame.Width;
            return (dx1 * dx1 + dy1 * dy1).CompareTo(dx2 * dx2 + dy2 * dy2);
        });
        // (town, class, origin kind, source town, second season, seasons ago)
        var chain = new (int town, int cls, int kind, int source, bool second, int ago)[]
        {
            (0, 1, 0, -1, true, 0), (1, 2, 1, 0, false, 0), (2, 3, 1, 1, false, 0), (3, 4, 2, 0, false, 0),
        };
        if (outbreaks is not null)
        {
            outbreaks.Clear();
            foreach (var c in chain)
            {
                if (c.town >= own.Count) continue;
                int row = own[c.town], strength = c.cls switch { 1 => 450, 2 => 600, 3 => 800, _ => 1000 };
                if (c.second) strength = strength * 7 / 10;
                outbreaks.Add(frame.SettlementTile[row]); outbreaks.Add(strength); outbreaks.Add(c.cls | c.kind << 3 | (c.second ? 1 << 5 : 0));
            }
        }
        if (spreads is not null)
        {
            spreads.Clear();
            foreach (var c in chain)
            {
                if (c.town >= own.Count || c.source < 0 || c.source >= own.Count) continue;
                spreads.Add(frame.SettlementTile[own[c.source]]); spreads.Add(frame.SettlementTile[own[c.town]]); spreads.Add(c.kind | c.cls << 4); spreads.Add(c.ago);
            }
            // two older jumps still fading on the trail
            if (own.Count >= 3) { spreads.Add(frame.SettlementTile[own[0]]); spreads.Add(frame.SettlementTile[own[2]]); spreads.Add(1 | 1 << 4); spreads.Add(7); }
        }
    }
#endif

    private static int[] DiscoveryFoundings(MatchFrame frame, WorldView world)
    {
        ulong now = Time.GetTicksMsec();
        ColonyFoundings.RemoveAll(f => now - f.At > FoundingShownMs);
#if DEBUG
        if (frame.Discovery.Active && ColonyFoundings.Count == 0 && frame.SettlementCount > 0 && OS.GetCmdlineUserArgs().Contains("--dev-disc-more"))
        {
            // dev aid: a founding on the land hex next to the first settlement's, on a coast if it can
            int home = frame.SettlementTile[0], best = -1;
            for (int tile = 0; tile < frame.Width * frame.Height; tile++)
            {
                if (world.Biome[tile] <= 1 || HexLayout.Distance(tile, home, frame.Width) != 2) continue;
                if (best < 0) best = tile;
            }
            if (best >= 0) { DevFoundingTile = best; return new[] { best }; }
        }
#endif
        if (!frame.Discovery.Active || ColonyFoundings.Count == 0) return Array.Empty<int>();
        var tiles = new int[ColonyFoundings.Count];
        for (int i = 0; i < tiles.Length; i++) tiles[i] = ColonyFoundings[i].Tile;
        return tiles;
    }

    /// <summary>The viewer's voyages lost in the last season, two ints each: tile, age in ticks.</summary>
    private static int[] DiscoveryWrecks(MatchFrame frame, WorldView world)
    {
        DiscoveryFrame d = frame.Discovery;
#if DEBUG
        if (d.Active && d.WreckCount == 0 && frame.SettlementCount > 0 && OS.GetCmdlineUserArgs().Contains("--dev-disc-states"))
        {
            // dev aid: a wreck on the open-water tile nearest the first settlement, at least four hexes out
            int home = frame.SettlementTile[0], sea = -1;
            for (int tile = 0; tile < frame.Width * frame.Height; tile++)
            {
                if (world.Biome[tile] > 1) continue;
                int dist = HexLayout.Distance(tile, home, frame.Width);
                if (dist >= 4 && (sea < 0 || dist < HexLayout.Distance(sea, home, frame.Width))) sea = tile;
            }
            if (sea >= 0) { DevWreckTile = sea; return new[] { sea, 0 }; }
        }
#endif
        if (!d.Active || d.WreckCount == 0) return Array.Empty<int>();
        var flat = new int[d.WreckCount * 2];
        for (int i = 0; i < d.WreckCount; i++) { flat[i * 2] = d.WreckTile[i]; flat[i * 2 + 1] = d.WreckAge[i]; }
        return flat;
    }

    private static int[] DiscoveryLanes(MatchFrame frame, WorldView world)
    {
        DiscoveryFrame d = frame.Discovery;
#if DEBUG
        if (d.Active && d.LaneCount == 0 && frame.SettlementCount > 0 && OS.GetCmdlineUserArgs().Contains("--dev-disc-works"))
        {
            // dev aid: one lane from the first settlement to the nearest sea tile at least twelve hexes out, so the overlay can be seen before a played match has a deep-ocean route
            int home = frame.SettlementTile[0], sea = -1;
            for (int tile = 0; tile < frame.Width * frame.Height; tile++)
            {
                if (world.Biome[tile] > 1) continue;
                int dist = HexLayout.Distance(tile, home, frame.Width);
                if (dist >= 12 && (sea < 0 || dist < HexLayout.Distance(sea, home, frame.Width))) sea = tile;
            }
            if (sea >= 0) return new[] { home, sea, 0, 800 };
        }
#endif
        if (!d.Active || d.LaneCount == 0) return Array.Empty<int>();
        var flat = new int[d.LaneCount * 4];
        for (int i = 0; i < d.LaneCount; i++)
        {
            flat[i * 4] = d.LaneFromTile[i]; flat[i * 4 + 1] = d.LaneToTile[i]; flat[i * 4 + 2] = d.LaneCiv[i]; flat[i * 4 + 3] = d.LaneVolume[i];
        }
        return flat;
    }

    private static byte[] BuildE3OverlayBytes(MatchFrame frame, WorldView world)
    {
        const int stride = 4;
        int tiles = frame.Width * frame.Height;
        var data = new byte[tiles * stride];
        for (int tile = 0; tile < tiles; tile++)
        {
            if (frame.KnownDeposits[tile] != 0 && world.Deposit[tile] != (byte)DepositKind.None)
                data[tile * stride] = (byte)(world.Deposit[tile] + 1);
            else if (frame.DepositClues[tile] != 0)
                data[tile * stride] = 23; // generic clue marker; the deposit kind stays hidden
            // G is a bitfield: 1 worked, 2 reachable, 4 depth-2 deposit (known deposits only), 8 exhausted (with 1).
            int mine = (frame.DepositWorked[tile] != 0 ? 1 : 0) | (frame.MiningReach[tile] != 0 ? 2 : 0)
                | (frame.DepositWorked[tile] == 2 ? 8 : 0);
            if (frame.KnownDeposits[tile] != 0 && world.DepositDepth[tile] >= 2) mine |= 4;
            data[tile * stride + 1] = (byte)mine;
        }
        // Discovery: a worked deep coal seam no engine pumps is flooded (16), one an engine drains is pumped (32) (docs/MVP/39 §4.1); the bit rides the mine byte so the pit is redrawn when its state changes
        for (int i = 0; i < frame.Discovery.PitCount; i++)
            if (frame.Discovery.PitState[i] is 1 or 2 && (uint)frame.Discovery.PitTile[i] < (uint)tiles) data[frame.Discovery.PitTile[i] * stride + 1] |= (byte)(frame.Discovery.PitState[i] == 1 ? 16 : 32);
#if DEBUG
        if (frame.Discovery.Active && OS.GetCmdlineUserArgs().Contains("--dev-disc-works") && frame.SettlementCount > 0)
        {
            // dev aid: the two coal tiles nearest the first settlement show as known; the nearer is dug (a working pit), the other dug out (a spent one)
            int home = frame.SettlementTile[0], first = -1, second = -1;
            for (int tile = 0; tile < tiles; tile++)
            {
                if (world.Deposit[tile] != (byte)DepositKind.Coal) continue;
                int d = HexLayout.Distance(tile, home, frame.Width);
                if (first < 0 || d < HexLayout.Distance(first, home, frame.Width)) { second = first; first = tile; }
                else if (second < 0 || d < HexLayout.Distance(second, home, frame.Width)) second = tile;
            }
            if (first >= 0) { data[first * stride] = (byte)(DepositKind.Coal + 1); data[first * stride + 1] = (byte)(OS.GetCmdlineUserArgs().Contains("--dev-disc-pumped") ? 1 | 32 : OS.GetCmdlineUserArgs().Contains("--dev-disc-states") ? 1 | 16 : 1); }
            if (second >= 0) { data[second * stride] = (byte)(DepositKind.Coal + 1); data[second * stride + 1] = 1 | 8; }
        }
        if (frame.Discovery.Active && OS.GetCmdlineUserArgs().Contains("--dev-disc-more") && frame.SettlementCount > 0)
        {
            // dev aid: a sugar-cane deposit on a land tile two hexes from the first settlement, so the cane field shows (when the realm owns it and holds FOD-10)
            int home = frame.SettlementTile[0], cane = -1;
            for (int tile = 0; tile < tiles && cane < 0; tile++)
                if (world.Biome[tile] > 1 && HexLayout.Distance(tile, home, frame.Width) == 3 && data[tile * stride] == 0) cane = tile;
            if (cane >= 0) { DevCaneTile = cane; data[cane * stride] = (byte)(DepositKind.Sugarcane + 1); }
        }
#endif
        for (int i = 0; i < frame.SettlementCount; i++)
        {
            int tile = frame.SettlementTile[i];
            if ((uint)tile >= (uint)tiles || (frame.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) != 0) continue;
            data[tile * stride + 2] = (byte)(frame.SettlementCohesion[i] + 1);
        }
        for (int route = 0; route < frame.RouteCount; route++)
        {
            int from = frame.RouteFromTile[route], to = frame.RouteToTile[route];
            if ((uint)from >= (uint)tiles || (uint)to >= (uint)tiles) continue;
            int distance = HexLayout.Distance(from, to, frame.Width);
            int tinCode = frame.RouteGood[route] == 1 ? (byte)2 : (byte)1;
            for (int step = 0; step <= distance; step++)
            {
                int x = distance == 0 ? HexLayout.CenterX(from, frame.Width)
                    : (HexLayout.CenterX(from, frame.Width) * (distance - step) + HexLayout.CenterX(to, frame.Width) * step) / distance;
                int y = distance == 0 ? HexLayout.CenterY(from, frame.Width)
                    : (HexLayout.CenterY(from, frame.Width) * (distance - step) + HexLayout.CenterY(to, frame.Width) * step) / distance;
                int tile = HexLayout.NearestTile(x, y, frame.Width, frame.Height);
                if ((uint)tile >= (uint)tiles) continue;
                int o = tile * stride + 3;
                if (data[o] == 0 || tinCode == 2) data[o] = (byte)tinCode;
            }
        }
        for (int i = 0; i < frame.PartyCount; i++)
        {
            if ((PartyKind)frame.PartyKind[i] != PartyKind.Caravan) continue;
            int tile = HexLayout.NearestTile(frame.PartyX[i], frame.PartyY[i], frame.Width, frame.Height);
            if ((uint)tile >= (uint)tiles) continue;
            data[tile * stride + 3] = frame.PartyGood[i] == 1 ? (byte)4 : (byte)3;
        }
        return data;
    }

    private static Godot.Collections.Array BuildSupplyFlows(MatchFrame frame)
    {
        var flows = new Godot.Collections.Array();
        void Add(int fromSettlement, int toSettlement, byte kind, string good, double amount)
        {
            int fromRow = frame.IndexOfSettlement(fromSettlement), toRow = frame.IndexOfSettlement(toSettlement);
            if (fromRow < 0 || toRow < 0) return;
            flows.Add(new Godot.Collections.Dictionary
            {
                ["from"] = frame.SettlementTile[fromRow], ["to"] = frame.SettlementTile[toRow],
                ["kind"] = kind, ["good"] = good, ["label"] = SupplyGoodLabel(good), ["amount"] = amount,
            });
        }

        for (int i = 0; i < frame.SupplyTransferCount; i++)
            Add(frame.SupplyTransferFrom[i], frame.SupplyTransferTo[i],
                frame.SupplyTransferKind[i] == 1 ? (byte)3 : (byte)0, frame.SupplyTransferGood[i],
                frame.SupplyTransferAmount[i] / 4294967296.0);
        for (int i = 0; i < frame.RouteCount; i++)
        {
            string good = Enum.GetName(typeof(TradeGood), frame.RouteGood[i]) ?? "Goods";
            Add(frame.RouteSellerSettlement[i], frame.RouteBuyerSettlement[i], 1, good, frame.RouteVolumePermille[i] / 1000.0);
        }
        for (int i = 0; i < frame.PartyCount; i++)
        {
            PartyKind kind = (PartyKind)frame.PartyKind[i];
            if (kind is not (PartyKind.Gift or PartyKind.Barter or PartyKind.Caravan)) continue;
            byte flowKind = kind is PartyKind.Gift or PartyKind.Barter ? (byte)2 : (byte)1;
            string good = frame.PartyGood[i] == 0 ? "Food" : Enum.GetName(typeof(TradeGood), frame.PartyGood[i]) ?? "Goods";
            Add(frame.PartyFrom[i], frame.PartyTo[i], flowKind, good, frame.PartyCargoPermille[i] / 1000.0);
        }
        return flows;
    }

    private static T[] Slice<T>(T[] values, int count)
    {
        var result = new T[count];
        Array.Copy(values, result, count);
        return result;
    }

    private static int[] BurnLearnedTicks(MatchFrame frame) => LearnedTicks(frame.CivBurnLearned);

    /// <summary>Ticks as ints for the renderer, -1 where not yet learned.</summary>
    private static int[] LearnedTicks(long[] ticks)
    {
        var result = new int[ticks.Length];
        for (int i = 0; i < result.Length; i++) result[i] = ticks[i] < 0 ? -1 : (int)Math.Min(ticks[i], int.MaxValue);
        return result;
    }

    private static int[] ToIntArray(byte[] values, int count)
    {
        var result = new int[count];
        for (int i = 0; i < count; i++) result[i] = values[i];
        return result;
    }

    private static int[] ToIntArray(ushort[] values, int count)
    {
        var result = new int[count];
        for (int i = 0; i < count; i++) result[i] = values[i];
        return result;
    }

    private static int[] ToIntArray(sbyte[] values, int count)
    {
        var result = new int[count];
        for (int i = 0; i < count; i++) result[i] = values[i];
        return result;
    }

    private static int[] ToIntArray(short[] values, int count)
    {
        var result = new int[count];
        for (int i = 0; i < count; i++) result[i] = values[i];
        return result;
    }

    private void RecordBenchmarkFrame(double delta)
    {
        long frameTimestamp = Stopwatch.GetTimestamp();
        if (_benchmarkWarmupRemaining > 0)
        {
            _benchmarkWarmupRemaining -= delta;
            if (_benchmarkWarmupRemaining <= 0)
            {
                _benchmarkWatch.Restart();
                _benchmarkWindowWatch.Restart();
                _benchmarkLastFrameTimestamp = frameTimestamp;
                _benchmarkWindowMaxProcessMs = 0;
                _benchmarkWindowMaxFrameGapMs = 0;
                _benchmarkWindowMaxApplyMs = 0;
                _benchmarkWindowMaxRenderTickMs = 0;
                _benchmarkWindowMaxHudMs = 0;
                _benchmarkWindowMaxSessionMs = 0;
                _visualRenderer?.Call("reset_render_tick_profile");
            }
            return;
        }

        if (_benchmarkLastFrameTimestamp != 0)
        {
            double frameGapMs = (frameTimestamp - _benchmarkLastFrameTimestamp) * 1000.0 / Stopwatch.Frequency;
            _benchmarkWindowMaxFrameGapMs = Math.Max(_benchmarkWindowMaxFrameGapMs, frameGapMs);
        }
        _benchmarkLastFrameTimestamp = frameTimestamp;

        _benchmarkFrames++;
        _benchmarkWindowFrames++;
        if (_benchmarkWindowWatch.Elapsed.TotalSeconds >= 1.0)
        {
            double windowFps = _benchmarkWindowFrames / _benchmarkWindowWatch.Elapsed.TotalSeconds;
            if (windowFps < _benchmarkMinWindowFps)
            {
                _benchmarkMinWindowFps = windowFps;
                _benchmarkMinWindowMaxProcessMs = _benchmarkWindowMaxProcessMs;
                _benchmarkMinWindowMaxFrameGapMs = _benchmarkWindowMaxFrameGapMs;
                _benchmarkMinWindowMaxApplyMs = _benchmarkWindowMaxApplyMs;
                _benchmarkMinWindowMaxRenderTickMs = _benchmarkWindowMaxRenderTickMs;
                _benchmarkMinWindowMaxHudMs = _benchmarkWindowMaxHudMs;
                _benchmarkMinWindowMaxSessionMs = _benchmarkWindowMaxSessionMs;
            }
            _benchmarkWindowFrames = 0;
            _benchmarkWindowWatch.Restart();
            _benchmarkWindowMaxProcessMs = 0;
            _benchmarkWindowMaxFrameGapMs = 0;
            _benchmarkWindowMaxApplyMs = 0;
            _benchmarkWindowMaxRenderTickMs = 0;
            _benchmarkWindowMaxHudMs = 0;
            _benchmarkWindowMaxSessionMs = 0;
        }

        if (_benchmarkWatch.Elapsed.TotalSeconds < _benchmarkSeconds) return;
        double elapsed = _benchmarkWatch.Elapsed.TotalSeconds;
        double averageFps = _benchmarkFrames / elapsed;
        long simulationTicks = _session is null ? 0 : _session.Tick - _benchmarkStartTick;
        bool simulationPaused = _session?.Paused ?? true;
        int renderObjects = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);
        int renderPrimitives = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        int renderDrawCalls = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        int zoom = _zoom switch { < 7 => 0, < 22 => 1, < 60 => 2, _ => 3 };
        GD.Print($"M7A_PERF zoom=Z{zoom} overlay={_benchmarkOverlay} sample={_benchmarkCaseIndex + 1} figures={_current?.FigureCount ?? 0} " +
                 $"rendered_figures={Math.Min(_current?.FigureCount ?? 0, _benchmarkRenderFigureLimit > 0 ? _benchmarkRenderFigureLimit : int.MaxValue)} " +
                 $"simulation_paused={simulationPaused} tick_advance={simulationTicks} " +
                 $"seconds={elapsed:F2} frames={_benchmarkFrames} avg_fps={averageFps:F1} " +
                 $"min_1s_fps={_benchmarkMinWindowFps:F1} " +
                 $"min_1s_max_process_ms={_benchmarkMinWindowMaxProcessMs:F2} " +
                 $"min_1s_max_frame_gap_ms={_benchmarkMinWindowMaxFrameGapMs:F2} " +
                 $"min_1s_max_apply_ms={_benchmarkMinWindowMaxApplyMs:F2} " +
                 $"min_1s_max_render_tick_ms={_benchmarkMinWindowMaxRenderTickMs:F2} " +
                 $"min_1s_max_hud_ms={_benchmarkMinWindowMaxHudMs:F2} " +
                 $"min_1s_max_session_ms={_benchmarkMinWindowMaxSessionMs:F2} " +
                 $"render_objects={renderObjects} render_primitives={renderPrimitives} draw_calls={renderDrawCalls} " +
                 $"frame_updates={_benchmarkFrameUpdates} avg_frame_update_ms=" +
                 $"{(_benchmarkFrameUpdates > 0 ? _benchmarkFrameUpdateMs / _benchmarkFrameUpdates : 0):F2} " +
                 $"max_frame_update_ms={_benchmarkMaxFrameUpdateMs:F2}");
        if (_visualRenderer is not null)
            GD.Print("M7A_RENDER_TICK_PROFILE " + _visualRenderer.Call("get_render_tick_profile").ToString());
        if (_screenshotPath is not null)
        {
            Error result = SaveScreenshot(_screenshotPath);
            GD.Print($"Screenshot {result}: {_screenshotPath}");
        }
        if (_benchmarkMatrix && _benchmarkCaseIndex + 1 < 3 * _benchmarkOverlays.Length)
        {
            _benchmarkCaseIndex++;
            ConfigureBenchmarkCase();
            return;
        }
        _benchmarkSeconds = 0;
        GetTree().Quit();
    }

    private void ShowBootError(string details = "")
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        var label = new Label
        {
            Position = new Vector2(48, 48),
            Size = new Vector2(1300, 300),
            Text = "CivSim content pack not found.\nBuild it from the repository root:\n\n" +
                   "dotnet run --project src/CivSim.Cli -c Release -- build-pack --out civsim.pack\n\n" + details,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        label.AddThemeFontOverride("font", UiTheme.Regular);
        label.AddThemeFontSizeOverride("font_size", UiTokens.FontHeading);
        label.AddThemeColorOverride("font_color", UiTokens.TextPrimary);
        layer.AddChild(label);
    }

    private Error SaveScreenshot(string path)
    {
        using ViewportTexture texture = GetViewport().GetTexture();
        using Image image = texture.GetImage();
        return image.SavePng(path);
    }

    private void CreateEnvironment()
    {
        var skyMaterial = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color("#456f9c"),
            SkyHorizonColor = new Color("#d1dedf"),
            GroundHorizonColor = new Color("#aababb"),
            GroundBottomColor = new Color("#536a6a"),
            SunAngleMax = 18.0f,
        };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = skyMaterial },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightColor = new Color("#a4bed8"),
            AmbientLightSkyContribution = 0.48f,
            AmbientLightEnergy = 0.65f,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 1.0f,
            SsaoEnabled = true,
            SsaoRadius = 0.4f,
            SsaoIntensity = 1.5f,
            FogEnabled = true,
            FogLightColor = new Color("#b8cbd0"),
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogDepthBegin = 80.0f,
            FogDepthEnd = 320.0f,
            FogDepthCurve = 1.2f,
        };
        _environment = env;
        AddChild(new WorldEnvironment { Environment = env });

        _sun = new DirectionalLight3D
        {
            Rotation = new Vector3(Mathf.DegToRad(-40), Mathf.DegToRad(-35), 0),
            LightColor = new Color("#ffe4bd"),
            LightEnergy = 1.8f,
            ShadowEnabled = true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowMaxDistance = 110.0f,
            ShadowBias = 0.035f,
            ShadowNormalBias = 0.7f,
        };
        AddChild(_sun);
    }

    private void CreateCamera()
    {
        _camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = _zoom,
            Near = 0.05f,
            Far = 600.0f,
            Current = true,
        };
        AddChild(_camera);
    }

    private void CreateTerrain(WorldView world)
    {
        _terrainMaterial = new ShaderMaterial
        {
            Shader = _look.TerrainShader,
        };
        _waterMaterial = new ShaderMaterial
        {
            Shader = _look.WaterShader,
        };
        CreateStateTexture(world.Width, world.Height);
        _terrainMaterial.SetShaderParameter("tile_state", _stateTexture!);
        _waterMaterial.SetShaderParameter("tile_state", _stateTexture!);

        ArrayMesh ground = BuildTerrainMesh(world);
        _terrainNode = new MeshInstance3D { Name = "HexTerrain", Mesh = ground, MaterialOverride = _terrainMaterial };
        _terrainNode.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
        AddChild(_terrainNode);

        ArrayMesh water = BuildWaterMesh(world);
        _waterNode = new MeshInstance3D { Name = "WaterAndLakes", Mesh = water, MaterialOverride = _waterMaterial };
        _waterNode.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        AddChild(_waterNode);

        ArrayMesh rivers = BuildRiverMesh(world);
        _riverNode = new MeshInstance3D
        {
            Name = "Rivers",
            Mesh = rivers,
            MaterialOverride = _waterMaterial,
        };
        _riverNode.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        AddChild(_riverNode);
        CreateTerrainBorderNode();
    }

    private void CreateStateTexture(int width, int height)
    {
        _stateImage = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
        byte[] data = new byte[width * height * 4];
        _stateImage.SetData(width, height, false, Image.Format.Rgba8, data);
        _stateTexture = ImageTexture.CreateFromImage(_stateImage);
    }

    private ArrayMesh BuildTerrainMesh(WorldView world)
    {
        var data = new MeshData();
        Span<int> neighbors = stackalloc int[6];
        for (int tile = 0; tile < world.TileCount; tile++)
        {
            int x = tile % world.Width;
            int y = tile / world.Width;
            Vector3 center = TileCenter(x, y);
            float top = _terrainHeights[tile];
            byte biome = world.Biome[tile];
            Color baseColor = _look.TerrainColor(biome);
            float variation = 0.955f + ((x * 13 + y * 29 + tile * 7) & 7) * 0.012f;
            baseColor = new Color(baseColor.R * variation, baseColor.G * variation, baseColor.B * variation, 1).SrgbToLinear();
            Vector2 stateUv = TileUv(x, y, world.Width, world.Height);

            for (int edge = 0; edge < 6; edge++)
            {
                Vector2 a2 = HexCorner(edge) * HexRadius;
                Vector2 b2 = HexCorner((edge + 1) % 6) * HexRadius;
                Vector3 a = center + new Vector3(a2.X, 0, a2.Y);
                Vector3 b = center + new Vector3(b2.X, 0, b2.Y);
                Color ca = Shade(baseColor, 0.96f + edge * 0.008f);
                Color cb = Shade(baseColor, 1.02f - edge * 0.006f);
                data.Triangle(center with { Y = top }, a with { Y = top }, b with { Y = top },
                    baseColor, ca, cb, stateUv, stateUv, stateUv, true);
            }

            HexLayout.Neighbors(tile, world.Width, world.Height, neighbors);
            for (int edge = 0; edge < 6; edge++)
            {
                int next = neighbors[edge];
                float lower = next >= 0 ? _terrainHeights[next] : -0.85f;
                if (top - lower < 0.075f) continue;
                Vector2 a2 = HexCorner(edge) * HexRadius;
                Vector2 b2 = HexCorner((edge + 1) % 6) * HexRadius;
                Vector3 highA = center + new Vector3(a2.X, top, a2.Y);
                Vector3 highB = center + new Vector3(b2.X, top, b2.Y);
                Vector3 lowA = highA with { Y = lower };
                Vector3 lowB = highB with { Y = lower };
                Color cliff = _look.CliffColor(biome).SrgbToLinear();
                data.Triangle(highA, lowA, lowB, Shade(cliff, 1.0f), Shade(cliff, 0.77f), Shade(cliff, 0.82f),
                    stateUv, stateUv, stateUv, false);
                data.Triangle(highA, lowB, highB, Shade(cliff, 1.0f), Shade(cliff, 0.82f), Shade(cliff, 0.94f),
                    stateUv, stateUv, stateUv, false);
            }
        }
        return data.ToMesh();
    }

    private ArrayMesh BuildWaterMesh(WorldView world)
    {
        var data = new MeshData();
        for (int tile = 0; tile < world.TileCount; tile++)
        {
            if (world.Biome[tile] > (byte)Biome.Coast) continue;
            int x = tile % world.Width;
            int y = tile / world.Width;
            Vector3 center = TileCenter(x, y);
            Vector2 uv = TileUv(x, y, world.Width, world.Height);
            const float waterHeight = -0.035f;
            Color water = Colors.White;
            for (int edge = 0; edge < 6; edge++)
            {
                Vector2 a2 = HexCorner(edge) * HexRadius;
                Vector2 b2 = HexCorner((edge + 1) % 6) * HexRadius;
                data.Triangle(center with { Y = waterHeight },
                    (center + new Vector3(a2.X, waterHeight, a2.Y)),
                    (center + new Vector3(b2.X, waterHeight, b2.Y)), water, water, water, uv, uv, uv, true);
            }
        }
        return data.ToMesh();
    }

    private ArrayMesh BuildRiverMesh(WorldView world)
    {
        var data = new MeshData();
        Span<int> neighbors = stackalloc int[6];
        for (int tile = 0; tile < world.TileCount; tile++)
        {
            if (!world.HasRiver(tile)) continue;
            int x = tile % world.Width;
            int y = tile / world.Width;
            Vector3 start = TileCenter(x, y);
            start.Y = Math.Max(_terrainHeights[tile], 0.02f) + 0.016f;
            HexLayout.Neighbors(tile, world.Width, world.Height, neighbors);
            int links = 0;
            for (int edge = 0; edge < 6; edge++)
            {
                int next = neighbors[edge];
                if (next < 0 || next <= tile || !world.HasRiver(next)) continue;
                links++;
                Vector3 end = TileCenter(next % world.Width, next / world.Width);
                end.Y = Math.Max(_terrainHeights[next], 0.02f) + 0.016f;
                AddRibbon(data, start, end, 0.075f, new Color("#4d9aa4").SrgbToLinear(),
                    TileUv(x, y, world.Width, world.Height), TileUv(next % world.Width, next / world.Width, world.Width, world.Height));
            }
            if (links == 0)
            {
                Vector3 end = start + new Vector3(0.18f, 0, 0.09f);
                AddRibbon(data, start, end, 0.07f, new Color("#4d9aa4").SrgbToLinear(),
                    TileUv(x, y, world.Width, world.Height), TileUv(x, y, world.Width, world.Height));
            }
        }
        return data.ToMesh();
    }

    private void CreateActors()
    {
        _figureBodyNode = CreateMultiMeshNode(_look.CreateFigureBody(), "People", _look.UnshadedVertexMaterial());
        _figureHeadNode = CreateMultiMeshNode(_look.CreateSphere(), "Heads", _look.UnshadedVertexMaterial());
        _figureCarryNode = CreateMultiMeshNode(_look.CreateBox(new Vector3(0.08f, 0.08f, 0.08f)), "Carry", _look.UnshadedVertexMaterial());
        _herdNode = CreateMultiMeshNode(_look.CreateSphere(), "WildHerds", _look.LitVertexMaterial());
        _campNode = CreateMultiMeshNode(_look.CreateStructure(1), "SeasonalCamps", _look.LitVertexMaterial());
        _beaconNode = CreateMultiMeshNode(_look.CreateStructure(13), "Beacons", _look.LitVertexMaterial());
        _bannerPoleNode = CreateMultiMeshNode(_look.CreateCylinder(0.018f, 0.018f, 0.62f, 6), "SettlementBannerPoles", _look.LitVertexMaterial());
        _bannerFlagNode = CreateMultiMeshNode(_look.CreateBox(new Vector3(0.24f, 0.15f, 0.025f)), "SettlementBanners", _look.UnshadedVertexMaterial());
        _orchardCanopyNode = CreateMultiMeshNode(_look.CreateSphere(), "OrchardCanopies", _look.LitVertexMaterial());
        _resourceNode = CreateMultiMeshNode(_look.CreateSphere(), "KnownResourceDeposits", _look.LitVertexMaterial());
        _resourceNode.Visible = false;

        int kinds = MatchFrame.StructureKinds;
        _structureNodes = new MultiMeshInstance3D?[kinds];
        _structureMeshes = new MultiMesh[kinds];
        _structureModels = new Mesh[kinds];
        for (int kind = 0; kind < kinds; kind++)
        {
            _structureModels[kind] = _look.CreateStructure(kind);
            _structureNodes[kind] = CreateMultiMeshNode(_structureModels[kind], $"Structure_{kind}", _look.LitVertexMaterial());
            _structureMeshes[kind] = _structureNodes[kind]!.Multimesh!;
        }
    }

    private void ConfigureBenchmarkCase()
    {
        if (_session is null || _current is null || !_benchmarkMatrix || _benchmarkOverlays.Length == 0) return;
        int zoom = _benchmarkCaseIndex / _benchmarkOverlays.Length;
        _benchmarkOverlay = _benchmarkOverlays[_benchmarkCaseIndex % _benchmarkOverlays.Length];
        _mapOverlay = _benchmarkOverlay switch { "claims" => 1, "food" => 2, "methods" => 3, _ => 0 };
        _resourcesVisible = _benchmarkOverlay == "resources";
        _visualRenderer?.Call("set_overlay", _mapOverlay);
        RefreshOverlayState();
        UpdateKnownResources(_current);
        _moveAnimating = false;
        SetZoom(zoom switch { 0 => 5.0f, 1 => 12.0f, _ => 40.0f });
        _benchmarkStartTick = _session.Tick;
        _benchmarkFrames = 0;
        _benchmarkWindowFrames = 0;
        _benchmarkFrameUpdateMs = 0;
        _benchmarkMaxFrameUpdateMs = 0;
        _benchmarkFrameUpdates = 0;
        _benchmarkWindowMaxProcessMs = 0;
        _benchmarkWindowMaxFrameGapMs = 0;
        _benchmarkWindowMaxApplyMs = 0;
        _benchmarkWindowMaxRenderTickMs = 0;
        _benchmarkWindowMaxHudMs = 0;
        _benchmarkWindowMaxSessionMs = 0;
        _benchmarkMinWindowMaxProcessMs = 0;
        _benchmarkMinWindowMaxFrameGapMs = 0;
        _benchmarkMinWindowMaxApplyMs = 0;
        _benchmarkMinWindowMaxRenderTickMs = 0;
        _benchmarkMinWindowMaxHudMs = 0;
        _benchmarkMinWindowMaxSessionMs = 0;
        _benchmarkLastFrameTimestamp = 0;
        _benchmarkMinWindowFps = double.MaxValue;
        _benchmarkWatch.Reset();
        _benchmarkWindowWatch.Reset();
        _benchmarkWarmupRemaining = 1.0;
    }

    private void ApplyNewFrame(MatchFrame frame)
    {
        UpdateSettlementMapLabels(frame);
        if (_visualRenderer is not null && _session is not null)
        {
            long started = Stopwatch.GetTimestamp();
            var payload = BuildFramePayload(frame, _session.WorldView, includeWorld: false, _previous, _session.Frames.Figures, _session.Frames.Herds,
                _benchmarkRenderFigureLimit, _session);
            double payloadMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            _visualRenderer.Call("update_frame", payload);
            if (OS.GetCmdlineUserArgs().Contains("--perf-debug"))
                GD.Print($"M7A_FRAME_HOST payload={payloadMs:F2}ms figures={frame.FigureCount} herds={frame.HerdCount}");
        }
        UpdateKnownResources(frame);
        ProcessEndTimeline(frame);
        long hudRefreshStarted = Stopwatch.GetTimestamp();
        RefreshHud(frame);
        _hudRefreshMs = (Stopwatch.GetTimestamp() - hudRefreshStarted) * 1000.0 / Stopwatch.Frequency;
        if (_benchmarkSeconds > 0) _benchmarkHudMs = Math.Max(_benchmarkHudMs, _hudRefreshMs);
    }

    private void RebuildVisualRenderer(MatchFrame frame, SimulationSession session)
    {
        if (_visualRenderer is not null)
        {
            RemoveChild(_visualRenderer);
            _visualRenderer.QueueFree();
        }
        string rendererPath = ProjectSettings.GetSetting(
            "civsim/renderer_script", "res://Renderer/LowPoly3DView.gd").AsString();
        var rendererScript = GD.Load<GDScript>(rendererPath)
            ?? throw new InvalidOperationException($"Could not load renderer script '{rendererPath}'.");
        _visualRenderer = rendererScript.New().AsGodotObject() as Node3D
            ?? throw new InvalidOperationException("Could not instantiate the M7a low-poly renderer.");
        AddChild(_visualRenderer);
        _visualRenderer.Call("setup_frame", BuildFramePayload(frame, session.WorldView, includeWorld: true,
            figureLimit: _benchmarkRenderFigureLimit, session: session));
        _camera = _visualRenderer.GetNode<Camera3D>("Camera3D");
    }

    private void UpdateTileState(MatchFrame frame)
    {
        if (_stateImage is null || _stateTexture is null) return;
        byte[] data = new byte[frame.Width * frame.Height * 4];
        for (int tile = 0; tile < frame.Width * frame.Height; tile++)
        {
            int offset = tile * 4;
            data[offset] = (byte)Math.Clamp(frame.Owner[tile] + 1, 0, 255);
            data[offset + 1] = frame.Claim[tile];
            data[offset + 2] = (byte)(frame.Visibility[tile] * 127);
            data[offset + 3] = 255;
        }
        _stateImage.SetData(frame.Width, frame.Height, false, Image.Format.Rgba8, data);
        _stateTexture.Update(_stateImage);
    }

    private void UpdateKnownResources(MatchFrame frame)
    {
        if (_resourceNode?.Multimesh is null || _session is null) return;
        _resourceNode.Visible = _resourcesVisible;
        var transforms = new List<Transform3D>();
        var colors = new List<Color>();
        if (_resourcesVisible)
        {
            WorldView world = _session.WorldView;
            for (int tile = 0; tile < world.TileCount; tile++)
            {
                bool identified = frame.KnownDeposits[tile] != 0;
                bool clue = frame.DepositClues[tile] != 0;
                if (!identified && !clue) continue;
                Vector3 center = TileCenter(tile % frame.Width, tile / frame.Width);
                float size = 0.055f;
                Color color = new Color("#d3b674").SrgbToLinear();
                if (identified)
                {
                    byte raw = world.Deposit[tile];
                    if (raw == (byte)DepositKind.None) continue;
                    size = 0.08f + world.DepositAmount[tile] * 0.012f;
                    color = DepositColor((DepositKind)raw).SrgbToLinear();
                }
                transforms.Add(TransformAt(center + new Vector3(0, _terrainHeights[tile] + 0.11f, 0), tile * 0.37f,
                    new Vector3(size, size, size)));
                colors.Add(color);
            }
        }
        SetInstances(_resourceNode.Multimesh, transforms, colors);
    }

    private static Color DepositColor(DepositKind kind) => kind switch
    {
        DepositKind.Stone => new Color("#a5a39c"),
        DepositKind.Flint => new Color("#626a72"),
        DepositKind.Clay => new Color("#a86145"),
        DepositKind.Ochre => new Color("#cf8738"),
        DepositKind.NativeCopper or DepositKind.CopperOre or DepositKind.ArsenicalCopper => new Color("#b56e4a"),
        DepositKind.Tin or DepositKind.Silver => new Color("#c4c7c0"),
        DepositKind.Gold => new Color("#e4c24c"),
        DepositKind.Iron => new Color("#696d72"),
        DepositKind.Salt => new Color("#ece6d3"),
        DepositKind.Coal or DepositKind.Oil => new Color("#383936"),
        DepositKind.Saltpeter or DepositKind.Sulfur => new Color("#cfb34e"),
        DepositKind.Bauxite or DepositKind.RareEarths or DepositKind.Lithium => new Color("#8496b0"),
        DepositKind.SilkMoths => new Color("#bd8bb1"),
        DepositKind.Sugarcane => new Color("#72a54e"),
        _ => new Color("#9a9a92"),
    };

    private void UpdateBorders(MatchFrame frame)
    {
        if (_borderNode is null) return;
        var data = new MeshData();
        Span<int> neighbors = stackalloc int[6];
        for (int tile = 0; tile < frame.Width * frame.Height; tile++)
        {
            int owner = frame.Owner[tile];
            if (owner < 0 || frame.Visibility[tile] == (byte)TileVisibility.Unknown) continue;
            int x = tile % frame.Width;
            int y = tile / frame.Width;
            Vector3 center = TileCenter(x, y);
            float top = _terrainHeights[tile] + 0.016f;
            HexLayout.Neighbors(tile, frame.Width, frame.Height, neighbors);
            for (int edge = 0; edge < 6; edge++)
            {
                int next = neighbors[edge];
                int other = next >= 0 ? frame.Owner[next] : -1;
                if (other == owner && next >= 0) continue;
                if (next >= 0 && frame.Visibility[next] == (byte)TileVisibility.Unknown) continue;
                Vector2 center2 = new(center.X, center.Z);
                Vector2 edgeA = center2 + HexCorner(edge) * HexRadius;
                Vector2 edgeB = center2 + HexCorner((edge + 1) % 6) * HexRadius;
                Color civ = CivColor(owner).SrgbToLinear();
                AddRibbon(data, new Vector3(edgeA.X, top, edgeA.Y), new Vector3(edgeB.X, top, edgeB.Y), 0.042f,
                    new Color(0.06f, 0.07f, 0.07f), frame.Width, frame.Height);
                AddRibbon(data, new Vector3(edgeA.X, top + 0.002f, edgeA.Y), new Vector3(edgeB.X, top + 0.002f, edgeB.Y), 0.022f,
                    civ, frame.Width, frame.Height);
            }
        }
        _borderNode.Mesh = data.ToMesh();
    }

    private void UpdateStructures(MatchFrame frame)
    {
        int signature = StructureDigest(frame);
        if (signature == _structureSignature) return;
        _structureSignature = signature;
        int kinds = MatchFrame.StructureKinds;
        var transforms = new List<Transform3D>[kinds];
        var colors = new List<Color>[kinds];
        for (int kind = 0; kind < kinds; kind++)
        {
            transforms[kind] = new List<Transform3D>();
            colors[kind] = new List<Color>();
        }
        var poles = new List<Transform3D>();
        var poleColors = new List<Color>();
        var flags = new List<Transform3D>();
        var flagColors = new List<Color>();
        var camps = new List<Transform3D>();
        var campColors = new List<Color>();
        var beacons = new List<Transform3D>();
        var beaconColors = new List<Color>();
        var orchardCanopies = new List<Transform3D>();
        var orchardColors = new List<Color>();

        for (int s = 0; s < frame.SettlementCount; s++)
        {
            if ((frame.SettlementFlags[s] & (ushort)SettlementViewFlags.Remembered) != 0) continue;
            int tile = frame.SettlementTile[s];
            int civ = frame.SettlementCiv[s];
            Vector3 center = TileCenter(tile % frame.Width, tile / frame.Width);
            float y = _terrainHeights[tile] + 0.035f;
            Color tint = CivColor(civ).SrgbToLinear();
            float seed = (tile % 29) * 0.11f;
            int slot = 0;
            for (int kind = 0; kind < kinds; kind++)
            {
                int count = frame.SettlementStructures[s * kinds + kind];
                if (count <= 0) continue;
                for (int i = 0; i < Math.Min(count, 24); i++)
                {
                    float angle = seed + slot * 2.3999632f;
                    float radius = slot == 0 && kind == 0 ? 0 : Math.Min(0.46f, 0.115f * Mathf.Sqrt(slot + 0.7f));
                    float sx = center.X + Mathf.Cos(angle) * radius;
                    float sz = center.Z + Mathf.Sin(angle) * radius;
                    int placedTile = HexLayout.NearestTile((int)(sx * MapUnit), (int)(sz / RowSpacing * MapUnit), frame.Width, frame.Height);
                    float sy = _terrainHeights[placedTile >= 0 ? placedTile : tile] + 0.025f;
                    float scale = kind switch
                    {
                        0 => 0.50f, 1 or 2 => 0.72f, 3 or 4 or 5 or 6 => 0.82f,
                        12 => 0.92f, 13 => 1.12f, 15 => 0.92f, 16 => 0.86f, 17 => 1.0f,
                        _ => 0.64f,
                    };
                    var pos = new Vector3(sx, sy + (kind == 17 ? 0.16f : 0), sz);
                    transforms[kind].Add(TransformAt(pos, angle, new Vector3(scale, scale, scale)));
                    colors[kind].Add(_look.StructureTint(kind, tint));
                    if (kind == 17)
                    {
                        orchardCanopies.Add(TransformAt(new Vector3(sx, sy + 0.47f, sz), angle,
                            new Vector3(0.18f, 0.22f, 0.18f)));
                        orchardColors.Add(new Color("#638541").SrgbToLinear());
                    }
                    slot++;
                }
            }
            poles.Add(TransformAt(new Vector3(center.X + 0.10f, y + 0.31f, center.Z - 0.08f), 0,
                new Vector3(1, 1, 1)));
            poleColors.Add(new Color("#806342").SrgbToLinear());
            flags.Add(TransformAt(new Vector3(center.X + 0.10f, y + 0.55f, center.Z - 0.08f), 0,
                new Vector3(1, 1, 1)));
            flagColors.Add(tint);
        }

        for (int i = 0; i < frame.CampCount; i++)
        {
            int tile = frame.CampTile[i];
            Vector3 center = TileCenter(tile % frame.Width, tile / frame.Width);
            camps.Add(TransformAt(new Vector3(center.X + 0.08f, _terrainHeights[tile] + 0.03f, center.Z - 0.05f),
                tile * 0.01f, new Vector3(0.76f, 0.72f, 0.76f)));
            campColors.Add(CivColor(frame.CampCiv[i]).SrgbToLinear());
        }
        for (int i = 0; i < frame.BeaconCount; i++)
        {
            int tile = frame.BeaconTile[i];
            Vector3 center = TileCenter(tile % frame.Width, tile / frame.Width);
            beacons.Add(TransformAt(new Vector3(center.X, _terrainHeights[tile] + 0.22f, center.Z), 0,
                new Vector3(0.36f, 1.35f, 0.36f)));
            beaconColors.Add(CivColor(frame.BeaconCiv[i]).SrgbToLinear());
        }

        for (int kind = 0; kind < kinds; kind++) SetInstances(_structureMeshes[kind], transforms[kind], colors[kind]);
        SetInstances(_bannerPoleNode?.Multimesh, poles, poleColors);
        SetInstances(_bannerFlagNode?.Multimesh, flags, flagColors);
        SetInstances(_campNode?.Multimesh, camps, campColors);
        SetInstances(_beaconNode?.Multimesh, beacons, beaconColors);
        SetInstances(_orchardCanopyNode?.Multimesh, orchardCanopies, orchardColors);
    }

    private static int StructureDigest(MatchFrame frame)
    {
        unchecked
        {
            int hash = 17;
            int kinds = MatchFrame.StructureKinds;
            for (int s = 0; s < frame.SettlementCount; s++)
            {
                hash = hash * 31 + frame.SettlementTile[s];
                hash = hash * 31 + frame.SettlementCiv[s];
                hash = hash * 31 + frame.SettlementFlags[s];
                for (int kind = 0; kind < kinds; kind++) hash = hash * 31 + frame.SettlementStructures[s * kinds + kind];
            }
            for (int i = 0; i < frame.CampCount; i++) hash = hash * 31 + frame.CampTile[i] * 7 + frame.CampCiv[i];
            for (int i = 0; i < frame.BeaconCount; i++) hash = hash * 31 + frame.BeaconTile[i] * 7 + frame.BeaconCiv[i];
            return hash;
        }
    }

    private void UpdateActors(float alpha)
    {
        if (_visualRenderer is not null) return;
        if (_current is null || _session is null) return;
        MatchFrame current = _current;
        MatchFrame? previous = _previous;
        IdLink links = _session.Frames.Figures;
        int count = current.FigureCount;
        List<Transform3D> bodyTransforms = _bodyTransforms, headTransforms = _headTransforms, carryTransforms = _carryTransforms;
        List<Color> bodyColors = _bodyColors, headColors = _headColors, carryColors = _carryColors;
        bodyTransforms.Clear(); headTransforms.Clear(); carryTransforms.Clear();
        bodyColors.Clear(); headColors.Clear(); carryColors.Clear();
        for (int i = 0; i < count; i++)
        {
            float x = current.FigureX[i] / MapUnit;
            float z = current.FigureY[i] / MapUnit * RowSpacing;
            int prev = previous is not null && i < links.Count ? links.PreviousIndex(i) : -1;
            if (prev >= 0 && previous is not null)
            {
                float px = previous.FigureX[prev] / MapUnit;
                float pz = previous.FigureY[prev] / MapUnit * RowSpacing;
                x = Mathf.Lerp(px, x, alpha);
                z = Mathf.Lerp(pz, z, alpha);
            }
            int tile = Math.Clamp(current.FigureTile[i], 0, _terrainHeights.Length - 1);
            float y = _terrainHeights[tile];
            float scale = current.FigureAge[i] switch { 0 => 0.62f, 2 => 0.92f, _ => 1.0f };
            long id = current.FigureId[i];
            float angle = StableAngle(id);
            if (prev >= 0 && previous is not null)
            {
                float dx = current.FigureX[i] - previous.FigureX[prev];
                float dz = current.FigureY[i] - previous.FigureY[prev];
                if (Math.Abs(dx) + Math.Abs(dz) > 1) angle = Mathf.Atan2(dx, dz);
            }
            // People share tile-centre positions in the frame. Give each a stable spot
            // within that tile so hearth crowds remain individuals at the close zoom.
            float scatterRadius = 0.31f * Mathf.Sqrt((float)((ulong)id & 0xFFFF) / 65535.0f);
            x += Mathf.Cos(StableAngle(id ^ 0x5bd1e995L)) * scatterRadius;
            z += Mathf.Sin(StableAngle(id ^ 0x27d4eb2fL)) * scatterRadius;
            var ground = new Vector3(x, y, z);
            bodyTransforms.Add(TransformAt(ground + new Vector3(0, 0.16f * scale, 0), angle,
                new Vector3(scale, scale, scale)));
            headTransforms.Add(TransformAt(ground + new Vector3(0, 0.34f * scale, 0), angle,
                new Vector3(0.075f * scale, 0.075f * scale, 0.075f * scale)));
            Color civ = (current.FigureFlags[i] & (ushort)FigureFlags.FreeFolk) != 0
                ? new Color("#88877f").SrgbToLinear()
                : CivColor(current.FigureCiv[i]).SrgbToLinear();
            bodyColors.Add(civ);
            headColors.Add(new Color("#c5a078").SrgbToLinear());
            int carry = current.FigureCarry[i];
            float markerScale = carry == 0 ? 0.001f : 0.065f;
            Color carryColor = carry switch
            {
                1 or 6 => new Color("#d6ae43"), 2 => new Color("#a34431"), 3 => new Color("#4d9aa4"),
                4 => new Color("#805333"), 5 => new Color("#74716a"), 7 or 8 => new Color("#bf8c58"),
                _ => new Color("#afafaf"),
            };
            carryTransforms.Add(TransformAt(ground + new Vector3(0.09f * scale, 0.20f * scale, 0.02f), angle,
                new Vector3(markerScale, markerScale, markerScale)));
            carryColors.Add(carryColor.SrgbToLinear());
        }
        SetInstances(_figureBodyNode?.Multimesh, bodyTransforms, bodyColors);
        SetInstances(_figureHeadNode?.Multimesh, headTransforms, headColors);
        SetInstances(_figureCarryNode?.Multimesh, carryTransforms, carryColors);

        List<Transform3D> animalTransforms = _animalTransforms;
        List<Color> animalColors = _animalColors;
        animalTransforms.Clear();
        animalColors.Clear();
        for (int i = 0; i < current.HerdCount; i++)
        {
            float baseX = current.HerdX[i] / MapUnit;
            float baseZ = current.HerdY[i] / MapUnit * RowSpacing;
            int tile = Math.Clamp(current.HerdTile[i], 0, _terrainHeights.Length - 1);
            float y = _terrainHeights[tile] + 0.04f;
            int species = current.HerdSpecies[i] % SpeciesColors.Length;
            int animals = Math.Clamp((current.HerdAnimals[i] + 3) / 5, 1, 6);
            float heading = StableAngle(current.HerdId[i] * 13L + 5);
            for (int j = 0; j < animals; j++)
            {
                float angle = heading + j * 2.3999632f;
                float radius = 0.06f * Mathf.Sqrt(j + 0.4f);
                float size = species is 1 or 3 or 8 ? 1.2f : species == 9 ? 0.72f : 1.0f;
                var pos = new Vector3(baseX + Mathf.Cos(angle) * radius, y, baseZ + Mathf.Sin(angle) * radius);
                animalTransforms.Add(TransformAt(pos + new Vector3(0, 0.1f * size, 0), angle,
                    new Vector3(0.19f * size, 0.12f * size, 0.28f * size)));
                animalColors.Add(SpeciesColors[species].SrgbToLinear());
            }
        }
        for (int i = 0; i < current.PredatorCount; i++)
        {
            int tile = Math.Clamp(current.PredatorTile[i], 0, _terrainHeights.Length - 1);
            Vector3 center = TileCenter(tile % current.Width, tile / current.Width);
            animalTransforms.Add(TransformAt(center + new Vector3(0, _terrainHeights[tile] + 0.11f, 0), i * 0.53f,
                new Vector3(0.23f, 0.14f, 0.32f)));
            animalColors.Add(new Color("#45362c").SrgbToLinear());
        }
        SetInstances(_herdNode?.Multimesh, animalTransforms, animalColors);
    }

    private float FrameAlpha(double renderTick)
    {
        if (_current is null || _previous is null || _current.Tick <= _previous.Tick) return 1.0f;
        return Mathf.Clamp((float)((renderTick - _previous.Tick) / (_current.Tick - _previous.Tick)), 0, 1);
    }

    private void ApplySeasonLight(int season)
    {
        if (_visualRenderer is not null)
        {
            _visualRenderer.Call("set_season", season);
            return;
        }
        if (_sun is null || _environment is null) return;
        bool winter = season == 3;
        _sun.LightColor = winter ? new Color("#e4ebf4") : new Color("#ffe6bf");
        _sun.LightEnergy = winter ? 1.45f : 1.8f;
        _environment.AmbientLightEnergy = winter ? 0.78f : 0.65f;
        _environment.AmbientLightColor = winter ? new Color("#a6bed4") : new Color("#a4bed8");
    }

    private void CreateTerrainBorderNode()
    {
        if (_borderNode is not null) return;
        _borderNode = new MeshInstance3D
        {
            Name = "TerritoryBorders",
            MaterialOverride = _look.UnshadedVertexMaterial(),
        };
        _borderNode.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        AddChild(_borderNode);
    }


    /// <summary>
    /// Dev aid (<c>--dev-sea</c>, Debug builds): the human's start is never beside the sea, so the harbor, quay, galleon and anchor cannot be photographed there. This turns the town's front tile and one more neighbouring
    /// land tiles of the start into shallow coast water in the view's own copy of the map (the simulation never sees it), so <c>--dev-harbor</c> finds a coast. For captures only.
    /// </summary>
    private static void ApplyDevSea(SimulationSession session, MatchFrame frame)
    {
        WorldView view = session.WorldView;
        foreach (WorldStart start in session.World.Starts)
        {
            if (start.Civilization != 0) continue;
            int row = -1;
            for (int i = 0; i < frame.SettlementCount; i++) if (frame.SettlementTile[i] == start.Tile) row = i;
            // the town's front is the side the sim says it faces (the layout builds the quay there); with none given the renderer falls back to tile % 6
            int front = row >= 0 && frame.SettlementCoreFront.Length > row && frame.SettlementCoreFront[row] < 6 ? frame.SettlementCoreFront[row] : start.Tile % 6;
            for (int k = 0; k < 2; k++)
            {
                int tile = CivSim.Sim.World.HexGrid.Step(start.Tile, (front + k * 2) % 6, view.Width, view.Height);
                if (tile >= 0) view.Biome[tile] = (byte)Biome.Coast;   // shallow water, as a real shore is: the quay and the ship sit at the right height
            }
        }
    }

    private static float[] MakeHeights(WorldView world)
    {
        var heights = new float[world.TileCount];
        for (int tile = 0; tile < world.TileCount; tile++)
        {
            byte biome = world.Biome[tile];
            float elevation = world.Elevation[tile];
            if (biome == (byte)Biome.Ocean) heights[tile] = -0.7f;
            else if (biome == (byte)Biome.Coast) heights[tile] = -0.14f;
            else if (biome == (byte)Biome.Mountain) heights[tile] = Mathf.Snapped(1.0f + (elevation - 183.0f) / 42.0f * 0.3f, 0.1f);
            else if (biome == (byte)Biome.Peak) heights[tile] = Mathf.Snapped(1.3f + (elevation - 226.0f) / 14.0f * 0.2f, 0.1f);
            else heights[tile] = Math.Max(0.08f, Mathf.Snapped(0.08f + Mathf.Clamp((elevation - 70) / 112.0f, 0, 1) * 0.85f, 0.1f));
        }
        Span<int> neighbors = stackalloc int[6];
        for (int tile = 0; tile < world.TileCount; tile++)
        {
            if (world.Biome[tile] <= (byte)Biome.Coast || world.Biome[tile] >= (byte)Biome.Mountain) continue;
            HexLayout.Neighbors(tile, world.Width, world.Height, neighbors);
            for (int i = 0; i < 6; i++)
                if (neighbors[i] >= 0 && world.Biome[neighbors[i]] <= (byte)Biome.Coast)
                {
                    heights[tile] = Math.Min(heights[tile], 0.08f);
                    break;
                }
        }
        return heights;
    }

    private static Color CivColor(int civ) => civ < 0 ? new Color("#88877f") : CivColors[civ % CivColors.Length];

    private static Color Shade(Color color, float scale) => new(
        Math.Clamp(color.R * scale, 0, 1), Math.Clamp(color.G * scale, 0, 1), Math.Clamp(color.B * scale, 0, 1), color.A);

    private static IGameLook LoadLook()
    {
        string look = ProjectSettings.GetSetting("civsim/look", "low_poly_3d").AsString();
        return look switch
        {
            "low_poly_3d" => new LowPoly3DLook(),
            _ => throw new InvalidOperationException($"Unsupported civsim/look '{look}'."),
        };
    }

    private static Vector3 TileCenter(int x, int y) => new(x + 0.5f + ((y & 1) == 1 ? 0.5f : 0), 0, (y + 0.5f) * RowSpacing);

    private static Vector2 TileUv(int x, int y, int width, int height) => new((x + 0.5f) / width, (y + 0.5f) / height);

    private static Vector2 HexCorner(int i)
    {
        float angle = Mathf.DegToRad(60.0f * i - 30.0f);
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
    }

    private static float StableAngle(long id)
    {
        unchecked
        {
            ulong value = (ulong)id;
            value ^= value >> 33;
            value *= 0xff51afd7ed558ccdUL;
            value ^= value >> 33;
            value *= 0xc4ceb9fe1a85ec53UL;
            value ^= value >> 33;
            return (float)(value & 0xFFFFFF) / 16777216.0f * Mathf.Tau;
        }
    }

    private static Transform3D TransformAt(Vector3 position, float angle, Vector3 scale)
        => new(new Basis(Vector3.Up, angle).Scaled(scale), position);

    private MultiMeshInstance3D CreateMultiMeshNode(Mesh mesh, string name, Material material)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = mesh,
            InstanceCount = 0,
        };
        var node = new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(node);
        return node;
    }

    private void SetInstances(MultiMesh? multimesh, List<Transform3D> transforms, List<Color> colors)
    {
        if (multimesh is null) return;
        int count = transforms.Count;
        if (multimesh.InstanceCount != count) multimesh.InstanceCount = count;
        if (count == 0) return;
        if (!_instanceBuffers.TryGetValue(multimesh, out float[]? packed) || packed.Length < count * 16)
        {
            packed = new float[count * 16];
            _instanceBuffers[multimesh] = packed;
        }
        for (int i = 0; i < count; i++)
        {
            Transform3D t = transforms[i];
            int offset = i * 16;
            packed[offset] = t.Basis.X.X;
            packed[offset + 1] = t.Basis.Y.X;
            packed[offset + 2] = t.Basis.Z.X;
            packed[offset + 3] = t.Origin.X;
            packed[offset + 4] = t.Basis.X.Y;
            packed[offset + 5] = t.Basis.Y.Y;
            packed[offset + 6] = t.Basis.Z.Y;
            packed[offset + 7] = t.Origin.Y;
            packed[offset + 8] = t.Basis.X.Z;
            packed[offset + 9] = t.Basis.Y.Z;
            packed[offset + 10] = t.Basis.Z.Z;
            packed[offset + 11] = t.Origin.Z;
            Color color = colors[i];
            packed[offset + 12] = color.R;
            packed[offset + 13] = color.G;
            packed[offset + 14] = color.B;
            packed[offset + 15] = color.A;
        }
        RenderingServer.MultimeshSetBuffer(multimesh.GetRid(), packed.AsSpan(0, count * 16));
    }

    private sealed class MeshData
    {
        public readonly List<Vector3> Vertices = new(400_000);
        public readonly List<Vector3> Normals = new(400_000);
        public readonly List<Color> Colors = new(400_000);
        public readonly List<Vector2> Uvs = new(400_000);

        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc,
            Vector2 ua, Vector2 ub, Vector2 uc, bool upward)
        {
            Vector3 normal = (b - a).Cross(c - a);
            if (normal.LengthSquared() < 0.0000001f) return;
            normal = normal.Normalized();
            if (upward && normal.Y < 0)
            {
                (b, c) = (c, b);
                (cb, cc) = (cc, cb);
                (ub, uc) = (uc, ub);
                normal = -normal;
            }
            Vertices.Add(a); Vertices.Add(b); Vertices.Add(c);
            Normals.Add(normal); Normals.Add(normal); Normals.Add(normal);
            Colors.Add(ca); Colors.Add(cb); Colors.Add(cc);
            Uvs.Add(ua); Uvs.Add(ub); Uvs.Add(uc);
        }

        public ArrayMesh ToMesh()
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = Vertices.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = Normals.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = Colors.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = Uvs.ToArray();
            var mesh = new ArrayMesh();
            if (Vertices.Count > 0) mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }

    private static void AddRibbon(MeshData data, Vector3 start, Vector3 end, float width, Color color, int mapWidth, int mapHeight)
    {
        Vector2 uv = new(0.5f / mapWidth, 0.5f / mapHeight);
        AddRibbon(data, start, end, width, color, uv, uv);
    }

    private static void AddRibbon(MeshData data, Vector3 start, Vector3 end, float width, Color color, Vector2 startUv, Vector2 endUv)
    {
        Vector2 direction = new Vector2(end.X - start.X, end.Z - start.Z);
        if (direction.LengthSquared() < 0.00001f) return;
        direction = direction.Normalized();
        Vector2 side = new(-direction.Y, direction.X);
        side *= width * 0.5f;
        Vector3 a = start + new Vector3(side.X, 0, side.Y);
        Vector3 b = start - new Vector3(side.X, 0, side.Y);
        Vector3 c = end - new Vector3(side.X, 0, side.Y);
        Vector3 d = end + new Vector3(side.X, 0, side.Y);
        data.Triangle(a, b, c, color, color, color, startUv, startUv, endUv, true);
        data.Triangle(a, c, d, color, color, color, startUv, endUv, endUv, true);
    }
}
