using System;
using CivSim.Game.Ui;
using CivSim.Sim.View;
using Godot;

namespace CivSim.Game;

/// <summary>The left map-tools rail: compass, map layers with a legend, and Beacon mode (spec §3.5).</summary>
public partial class Game
{
    private PanelContainer? _rail, _legendCard;
    private UiButton? _compassButton, _claimsButton, _foodButton, _methodsButton, _resourcesButton, _depositsButton, _tradeButton, _supplyButton, _cohesionButton, _healthButton, _forestButton, _beaconButton;
    private Label? _layersLabel;
    private Control? _legendClaims, _legendFood, _legendMethods, _legendResources, _legendDeposits, _legendTrade, _legendSupply, _legendCohesion, _legendHealth, _legendForest, _legendBeacon;
    private Control? _railDivider, _markersDivider;
    private Label? _markersLabel;

    private void CreateRail()
    {
        _rail = UiKit.Panel("HudPanel", "MapTools");
        var column = UiKit.Column(UiTokens.Sp1);
        column.Alignment = BoxContainer.AlignmentMode.Begin;
        _compassButton = UiKit.IconButton(UiGlyph.CompassRose, "Turn: Q / E · click for north", TurnToNorth, 36, 26);
        column.AddChild(_compassButton);
        _railDivider = UiKit.Divider();
        column.AddChild(_railDivider);
        _layersLabel = UiKit.Text("LAYERS", "EyebrowTertiary");
        _layersLabel.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(_layersLabel);
        // Two groups (docs/MVP/ui-ux-pass2.md §7). LAYERS tint the map and replace each other; MARKERS draw on top of any layer.
        // Every button has its own mark, so the icon-only rail of compact windows stays readable.
        _claimsButton = RailToggle("Claims", UiGlyph.LayerClaims, "Who holds the land, and how firmly", () => SetMapOverlay(1));
        _foodButton = RailToggle("Food", UiGlyph.LayerFood, "Which settlements have enough food", () => SetMapOverlay(2));
        _methodsButton = RailToggle("Methods", UiGlyph.LayerMethods, "How good your people's tools are", () => SetMapOverlay(3));
        _depositsButton = RailToggle("Deposits", UiGlyph.LayerDeposits, "Identified deposits and geological clues.", () => SetMapOverlay(4));
        _tradeButton = RailToggle("Trade", UiGlyph.LayerTrade, "Active compact routes; tin routes are highlighted.", () => SetMapOverlay(5));
        _supplyButton = RailToggle("Supply", UiGlyph.Link, "Goods moving between settlements: internal sharing, trade, gifts, and tribute. Arrows show direction; rings mark shortages.", () => SetMapOverlay(8));
        _cohesionButton = RailToggle("Cohesion", UiGlyph.LayerCohesion, "Settlement Cohesion bands.", () => SetMapOverlay(6));
        _healthButton = RailToggle("Health", UiGlyph.LayerHealth, "Where sickness rages in your towns, why it began there, and the way it travelled in the last three years. The land greys so the lines stand out.", () => SetMapOverlay(9));
        _forestButton = RailToggle("Wood", UiGlyph.LayerForest, "Standing wood on the land you can see now: depleted (under 5 L), low (5–14 L), medium (15–24 L) and dense (25 L or more).", () => SetMapOverlay(7));
        _resourcesButton = RailToggle("Resources", UiGlyph.LayerResources, "Identified resources and geological clues (R). Shows on top of any layer.", () => SetResourcesVisible(!_resourcesVisible));
        column.AddChild(_claimsButton);
        column.AddChild(_foodButton);
        column.AddChild(_methodsButton);
        column.AddChild(_depositsButton);
        column.AddChild(_tradeButton);
        column.AddChild(_supplyButton);
        column.AddChild(_cohesionButton);
        column.AddChild(_healthButton);
        column.AddChild(_forestButton);
        _markersDivider = UiKit.Divider();
        column.AddChild(_markersDivider);
        _markersLabel = UiKit.Text("MARKERS", "EyebrowTertiary");
        _markersLabel.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(_markersLabel);
        column.AddChild(_resourcesButton);
        _beaconButton = RailToggle("Beacon", UiGlyph.Beacon, "A Beacon biases scouting and future settlement sites. Beacon mode (B) previews its influence and settlement fit before placing, moving, or removing.", ToggleBeaconMode);
        _beaconButton.Visible = false;
        column.AddChild(_beaconButton);
        _rail.AddChild(column);
        _hudRoot!.AddChild(_rail);

        BuildLegendCard();
        RefreshOverlayState();
    }

    private UiButton RailToggle(string text, UiGlyph glyph, string tooltip, Action pressed)
    {
        var button = new UiButton
        {
            Text = text,
            Glyph = glyph,
            GlyphTop = true,
            GlyphSize = 22,
            ToggleMode = true,
            ThemeTypeVariation = "RailButtonTall",
            CustomMinimumSize = new Vector2(73, 54),
            TooltipText = tooltip,
        };
        button.AddThemeFontSizeOverride("font_size", UiTokens.FontSmall);
        button.Pressed += pressed;
        return button;
    }

    private void BuildLegendCard()
    {
        _legendCard = UiKit.Panel("CardPanel", "LegendCard");
        _legendCard.Visible = false;
        _legendCard.CustomMinimumSize = new Vector2(233, 0);
        var host = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };

        VBoxContainer Block() { var v = UiKit.Column(UiTokens.Sp2); v.Visible = false; host.AddChild(v); return v; }
        VBoxContainer claims = Block(), food = Block(), methods = Block(), resources = Block();
        VBoxContainer deposits = Block(), trade = Block(), supply = Block(), cohesion = Block(), health = Block(), forest = Block(), beacon = Block();
        _legendClaims = claims; _legendFood = food; _legendMethods = methods; _legendResources = resources;
        _legendDeposits = deposits; _legendTrade = trade; _legendSupply = supply; _legendCohesion = cohesion; _legendHealth = health; _legendForest = forest; _legendBeacon = beacon;

        claims.AddChild(UiKit.Text("CLAIMS", "EyebrowTertiary"));
        claims.AddChild(GradientBar(new Color(0.5f, 0.5f, 0.45f, 0.25f), UiTokens.Accent));
        var claimRow = UiKit.Row(0);
        claimRow.AddChild(UiKit.Text("Weak", "Caption"));
        claimRow.AddChild(UiKit.Spacer(expand: true));
        claimRow.AddChild(UiKit.Text("Strong", "Caption"));
        claims.AddChild(claimRow);
        claims.AddChild(UiKit.Text("70+ makes land yours. Hover a tile for the top three claims.", "CaptionTertiary", wrap: true, minWidth: 207));

        food.AddChild(UiKit.Text("FOOD", "EyebrowTertiary"));
        AddSwatch(food, new Color("#338C38"), "Well fed");
        AddSwatch(food, new Color("#C79E29"), "Tight");
        AddSwatch(food, new Color("#D4541F"), "Short");
        AddSwatch(food, new Color("#A6141A"), "Famine");
        food.AddChild(UiKit.Text("Autumn and winter show the forecast for late winter.", "CaptionTertiary", wrap: true, minWidth: 207));

        methods.AddChild(UiKit.Text("METHODS", "EyebrowTertiary"));
        methods.AddChild(GradientBar(new Color("#1F6B9C"), new Color("#9140B3")));
        var methodRow = UiKit.Row(0);
        methodRow.AddChild(UiKit.Text("Older tools", "Caption"));
        methodRow.AddChild(UiKit.Spacer(expand: true));
        methodRow.AddChild(UiKit.Text("Newer tools", "Caption"));
        methods.AddChild(methodRow);
        AddSwatch(methods, new Color("#FF8A1A"), "A better method is blocked — hover for why");

        resources.AddChild(UiKit.Text("RESOURCES", "EyebrowTertiary"));
        resources.AddChild(UiKit.Text("Named markers are identified deposits. Pale marks are clues that need surveying.", "Caption", wrap: true, minWidth: 207));

        deposits.AddChild(UiKit.Text("DEPOSITS & MINES", "EyebrowTertiary"));
        AddSwatch(deposits, new Color("#f2ad1e"), "Tin");
        AddSwatch(deposits, new Color("#dc6e33"), "Copper ores");
        AddSwatch(deposits, new Color("#ad70c8"), "Arsenical copper (always deep)");
        AddSwatch(deposits, new Color("#d3b674"), "Unidentified clue");
        AddSwatch(deposits, new Color("#f5e17a"), "Worked deposit");
        AddSwatch(deposits, new Color("#3de8ad"), "Within mining reach");
        deposits.AddChild(UiKit.Text("Deep deposits can only be dug with Shaft Mining; hover a tile to see whether it is deep.", "CaptionTertiary", wrap: true, minWidth: 207));
        deposits.AddChild(UiKit.Text("Surface finds appear in sight. Research identifies local deposits; remote sensing maps them all.", "CaptionTertiary", wrap: true, minWidth: 207));

        trade.AddChild(UiKit.Text("TRADE", "EyebrowTertiary"));
        AddSwatch(trade, new Color("#34c7d1"), "Compact route");
        AddSwatch(trade, new Color("#f2ad1e"), "Tin route or caravan");

        supply.AddChild(UiKit.Text("SUPPLY NETWORKS", "EyebrowTertiary"));
        AddSupplyLineSwatch(supply, new Color("#00d982"), "Shared food");
        AddSupplyLineSwatch(supply, new Color("#368dff"), "Shared materials and tools");
        AddSupplyLineSwatch(supply, new Color("#00dce8"), "Trade route or caravan");
        AddSupplyLineSwatch(supply, new Color("#c16bff"), "Gift or barter in transit");
        AddSupplyLineSwatch(supply, new Color("#ff9b22"), "Tribute");
        AddSwatch(supply, new Color("#ffb226"), "Short food or building materials");
        AddSwatch(supply, new Color("#ff4c43"), "Food famine");
        supply.AddChild(UiKit.Text("Line colors show transfer type. Labels name the good and amount; arrowheads point to the receiver. Rings mark shortages.", "CaptionTertiary", wrap: true, minWidth: 207));

        cohesion.AddChild(UiKit.Text("COHESION", "EyebrowTertiary"));
        AddSwatch(cohesion, new Color("#338C38"), "Strong");
        AddSwatch(cohesion, new Color("#C79E29"), "Steady");
        AddSwatch(cohesion, new Color("#D4541F"), "Strained");
        AddSwatch(cohesion, new Color("#A6141A"), "Fraying");
        cohesion.AddChild(UiKit.Text("Hover a settlement for band, overreach, and span strain.", "CaptionTertiary", wrap: true, minWidth: 207));

        health.AddChild(UiKit.Text("HEALTH", "EyebrowTertiary"));
        AddSwatch(health, new Color("#c3d12a"), "Fever");
        AddSwatch(health, new Color("#b0903c"), "Flux");
        AddSwatch(health, new Color("#e0702c"), "Pox");
        AddSwatch(health, new Color("#8a55c0"), "Plague");
        health.AddChild(UiKit.Text("A line runs from the town that gave the sickness to the town that took it. Brighter is newer; it fades over three years.", "CaptionTertiary", wrap: true, minWidth: 207));
        health.AddChild(UiKit.Text("Signs by a sick town: a crowd, it began there (crowding and foul water); an arrow, caught from another of your towns; a cart, it came with a trade delivery.", "CaptionTertiary", wrap: true, minWidth: 207));

        forest.AddChild(UiKit.Text("WOOD", "EyebrowTertiary"));
        AddSwatch(forest, new Color("#c98a3d"), "Depleted (<5 L)");
        AddSwatch(forest, new Color("#65ab4d"), "Low (5–14 L)");
        AddSwatch(forest, new Color("#2e8747"), "Medium (15–24 L)");
        AddSwatch(forest, new Color("#145f38"), "Dense (25+ L)");
        forest.AddChild(UiKit.Text("Shown on land in current sight. Wood per tile, in litres.", "CaptionTertiary", wrap: true, minWidth: 207));

        beacon.AddChild(UiKit.Text("BEACON FIELD · SITE FIT", "EyebrowTertiary"));
        beacon.AddChild(GradientBar(new Color("#e65242"), new Color("#4dcc7a")));
        var beaconStrength = UiKit.Row(0);
        beaconStrength.AddChild(UiKit.Text("0%", "Caption"));
        beaconStrength.AddChild(UiKit.Spacer(expand: true));
        beaconStrength.AddChild(UiKit.Text("100%", "Caption"));
        beacon.AddChild(beaconStrength);
        AddSwatch(beacon, new Color("#4dcc7a"), "High legal fit (85–100%)");
        AddSwatch(beacon, new Color("#f5ad37"), "Moderate legal fit (60–84%)");
        AddSwatch(beacon, new Color("#e65242"), "Low legal fit (<60%)");
        AddSwatch(beacon, new Color("#9f3441"), "Blocked · hover for the reason");
        AddSwatch(beacon, new Color("#c7d9de"), "Unexplored · estimate unavailable");
        beacon.AddChild(UiKit.Text("Tile colors show relative site score after Beacon bias. Percent is a score, not a chance; hover any tile for its exact blocker. The field extends 15 hexes from the cursor.", "CaptionTertiary", wrap: true, minWidth: 207));

        _legendCard.AddChild(host);
        _hudRoot!.AddChild(_legendCard);
    }

    private static Control GradientBar(Color from, Color to)
    {
        var gradient = new Gradient();
        gradient.SetColor(0, from);
        gradient.SetColor(1, to);
        var texture = new GradientTexture1D { Gradient = gradient, Width = 128 };
        return new TextureRect
        {
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            CustomMinimumSize = new Vector2(0, 12),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
    }

    private static void AddSwatch(VBoxContainer parent, Color color, string text)
    {
        var row = UiKit.Row(UiTokens.Sp2);
        var swatch = new ColorRect { Color = color, CustomMinimumSize = new Vector2(13, 13), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddChild(swatch);
        row.AddChild(UiKit.Text(text, "Caption", wrap: true, minWidth: 180));
        parent.AddChild(row);
    }

    private static void AddSupplyLineSwatch(VBoxContainer parent, Color color, string text)
    {
        var row = UiKit.Row(UiTokens.Sp1);
        var line = new ColorRect
        {
            Color = color,
            CustomMinimumSize = new Vector2(20, 4),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var arrow = UiKit.Text("▶", "Caption", color, minWidth: 12);
        row.AddChild(line);
        row.AddChild(arrow);
        row.AddChild(UiKit.Text(text, "Caption", wrap: true, minWidth: 180));
        parent.AddChild(row);
    }

    private void LayoutRail()
    {
        if (_rail is null) return;
        float m = Margin;
        float top = m + TopBandHeight + 13;
        float width = _compact ? 55 : 89;
        AnchorTo(_rail, 0, 0, 0, 0, m, top + (_devVisible ? 110 : 0), m + width, top + (_devVisible ? 110 : 0));
        _rail.CustomMinimumSize = new Vector2(width, 0);
        _rail.Size = new Vector2(width, 0);
        foreach (UiButton? button in new[] { _claimsButton, _foodButton, _methodsButton, _resourcesButton, _depositsButton, _tradeButton, _supplyButton, _cohesionButton, _healthButton, _forestButton, _beaconButton })
        {
            if (button is null) continue;
            if (_compact)
            {
                button.GlyphTop = false;
                button.GlyphSize = 22;
                button.Text = "";
                button.ThemeTypeVariation = "IconButton";
                button.CustomMinimumSize = new Vector2(36, 36);
            }
            else
            {
                button.GlyphTop = true;
                button.Text = button == _claimsButton ? "Claims" : button == _foodButton ? "Food" : button == _methodsButton ? "Methods" : button == _resourcesButton ? "Resources"
                    : button == _depositsButton ? "Deposits" : button == _tradeButton ? "Trade" : button == _supplyButton ? "Supply" : button == _cohesionButton ? "Cohesion" : button == _healthButton ? "Health" : button == _forestButton ? "Wood" : "Beacon";
                button.ThemeTypeVariation = "RailButtonTall";
                button.CustomMinimumSize = new Vector2(73, 54);
            }
        }
        if (_layersLabel is not null) _layersLabel.Visible = !_compact;
        if (_markersLabel is not null) _markersLabel.Visible = !_compact;
        if (_legendCard is not null)
        {
            _legendCard.Position = new Vector2(m + width + 8, top);
        }
        RefreshOverlayState();
    }

    private void RefreshRail(MatchFrame frame)
    {
        if (_beaconButton is null) return;
        bool available = frame.FocusBeaconsAllowed > 0;
        UiKit.SetVisible(_beaconButton, available);
        if (available)
        {
            int left = Math.Max(0, frame.FocusBeaconsAllowed - frame.FocusBeaconsPlaced);
            if (!_compact) UiKit.SetText(_beaconButton, left > 0 ? $"Beacon · {left} left" : "Beacon · replace");
            _beaconButton.TooltipText = left > 0
                ? "Beacon mode (B): move over a tile to preview influence and settlement fit; click an empty tile to place or a Beacon to remove."
                : "Slots are full. Beacon mode (B): move over a tile to preview influence and settlement fit; click an empty tile to move the nearest Beacon or click one to remove.";
            _beaconButton.SetPressedNoSignal(_beaconMode);
            _beaconButton.Disabled = false;
        }
    }

    private void RefreshCompass()
    {
        if (_compassButton is null) return;
        _compassButton.GlyphRotation = _yaw;
    }

    private void TurnToNorth()
    {
        float turns = Mathf.Round(_yaw / Mathf.Tau);
        _yawTarget = turns * Mathf.Tau;
        _uiSettings.HintsTurned = true;
        if (_uiSettings.ReduceMotion) { _yaw = _yawTarget; UpdateCamera(); }
    }

    private void SetMapOverlay(int mode)
    {
        _mapOverlay = _mapOverlay == mode ? 0 : mode;
        _visualRenderer?.Call("set_overlay", _mapOverlay == 8 || _mapOverlay == 9 ? 0 : _mapOverlay);
        _visualRenderer?.Call("set_supply_network_visible", _mapOverlay == 8);
        _visualRenderer?.Call("set_health_layer", _mapOverlay == 9);
        RefreshOverlayState();
    }

    private void SetResourcesVisible(bool visible)
    {
        _resourcesVisible = visible;
        if (_current is not null) UpdateKnownResources(_current);
        RefreshOverlayState();
    }

    private void RefreshOverlayState()
    {
        if (_claimsButton is null) return;
        _claimsButton.SetPressedNoSignal(_mapOverlay == 1);
        _foodButton!.SetPressedNoSignal(_mapOverlay == 2);
        _methodsButton!.SetPressedNoSignal(_mapOverlay == 3);
        _resourcesButton!.SetPressedNoSignal(_resourcesVisible);
        _depositsButton!.SetPressedNoSignal(_mapOverlay == 4);
        _tradeButton!.SetPressedNoSignal(_mapOverlay == 5);
        _supplyButton!.SetPressedNoSignal(_mapOverlay == 8);
        _cohesionButton!.SetPressedNoSignal(_mapOverlay == 6);
        _healthButton!.SetPressedNoSignal(_mapOverlay == 9);
        _forestButton!.SetPressedNoSignal(_mapOverlay == 7);
        if (_legendCard is null) return;
        UiButton? anchor = _beaconMode ? _beaconButton : OverlayButton(_mapOverlay);
        _legendClaims!.Visible = !_beaconMode && _mapOverlay == 1 && !_resourcesVisible;
        _legendFood!.Visible = !_beaconMode && _mapOverlay == 2 && !_resourcesVisible;
        _legendMethods!.Visible = !_beaconMode && _mapOverlay == 3 && !_resourcesVisible;
        _legendDeposits!.Visible = !_beaconMode && _mapOverlay == 4 && !_resourcesVisible;
        _legendTrade!.Visible = !_beaconMode && _mapOverlay == 5 && !_resourcesVisible;
        _legendSupply!.Visible = !_beaconMode && _mapOverlay == 8 && !_resourcesVisible;
        _legendCohesion!.Visible = !_beaconMode && _mapOverlay == 6 && !_resourcesVisible;
        _legendHealth!.Visible = !_beaconMode && _mapOverlay == 9 && !_resourcesVisible;
        _legendForest!.Visible = !_beaconMode && _mapOverlay == 7 && !_resourcesVisible;
        _legendResources!.Visible = !_beaconMode && _resourcesVisible;
        _legendBeacon!.Visible = _beaconMode;
        _legendCard.Visible = anchor is not null || _beaconMode;
        if (anchor is not null) CallDeferred(nameof(PositionLegend));
    }

    private void PositionLegend()
    {
        if (_legendCard is null || _rail is null) return;
        UiButton? anchor = _beaconMode ? _beaconButton : OverlayButton(_mapOverlay);
        if (!_beaconMode && _resourcesVisible) anchor = _resourcesButton;
        if (anchor is null) return;
        _legendCard.Position = new Vector2(_rail.Position.X + _rail.Size.X + 8, anchor.GlobalPosition.Y);
    }

    private UiButton? OverlayButton(int mode) => mode switch
    {
        1 => _claimsButton, 2 => _foodButton, 3 => _methodsButton, 4 => _depositsButton, 5 => _tradeButton, 6 => _cohesionButton, 7 => _forestButton, 8 => _supplyButton, 9 => _healthButton,
        _ => _resourcesVisible ? _resourcesButton : null,
    };

    private void ReadOverlayArgument()
    {
        string? overlay = ArgumentValue("--overlay=")?.ToLowerInvariant();
        if (overlay is null) return;
        _mapOverlay = overlay switch { "claims" => 1, "food" => 2, "methods" => 3, "deposits" => 4, "trade" => 5, "cohesion" => 6, "forest" => 7, "supply" or "networks" => 8, "health" => 9, _ => 0 };
        _resourcesVisible = overlay == "resources";
        _visualRenderer?.Call("set_overlay", _mapOverlay == 8 || _mapOverlay == 9 ? 0 : _mapOverlay);
        _visualRenderer?.Call("set_supply_network_visible", _mapOverlay == 8);
        _visualRenderer?.Call("set_health_layer", _mapOverlay == 9);
        RefreshOverlayState();
    }
}
