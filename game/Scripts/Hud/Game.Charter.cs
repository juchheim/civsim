using System;
using CivSim.Game.Ui;
using CivSim.Sim.Politics;
using CivSim.Sim.View;
using Godot;

namespace CivSim.Game;

/// <summary>The Modern GOV-17 public, irreversible World Charter choice (docs/MVP/42 §8.4 and 47 §5.7).</summary>
public partial class Game
{
    private sealed record CharterCard(int Id, string Name, string Tagline, string Easier, string Price, string Rivals, string Nuclear);

    private static readonly CharterCard[] CharterCards =
    {
        new(1, "Concord", "Blocs and law",
            "Diplomacy and trade projects cost 15% less. Pacts cost no Relations to form, and your assembly votes count double.",
            "A conquest war needs an assembly majority. War related Cohesion losses are doubled.",
            "Other peoples are more willing to join your blocs.",
            "First use voids your Concord benefits and removes you from every pact. Former partners keep the nuclear umbrella only while an active Concord member with DEF-14 remains in their pact."),
        new(2, "Ascendancy", "Power and deterrence",
            "War, defense and industrial projects cost 15% less. Levies drill 20% better.",
            "Relations with each non ally drift down by 1 a year. You cannot win an assembly vote against Concord.",
            "Coalitions against your civilization form sooner.",
            "Rivals price your retaliation threat 50% higher; your first use Legacy penalty is 25% lower."),
        new(3, "Renown", "Culture and science",
            "Art, communication, learning and inquiry projects cost 15% less. Soft claim reaches 50% farther and Thriving Legacy counts 10% more.",
            "You have no deterrence bonus; pacts cost double to join.",
            "You seem harmless until you lead; then your broadcast soft claim can provoke Relations loss.",
            "First use costs double and removes your soft claim."),
    };

    private VBoxContainer? _charterCards;
    private Action<int>? _charterChosen;
    private bool _charterChoiceQueued;
    private bool _charterPreviewActive;
    private bool _charterPendingWasVisible;
    private int _pendingCouncilCharterPresentation;
    private int _pendingCouncilCharterCiv = -1;
    private Control? _charterSealOverlay;
    private VBoxContainer? _charterSealContent;
    private ColorRect? _charterSealScrim;
    private UiCharterEmblem? _charterSealEmblem;
    private Label? _charterSealTitle, _charterSealText;
    private Tween? _charterSealTween;
    private int _charterPresentationToken;

    private void BuildCharterMoment()
    {
        _charterModal = MakeModal("world-charter", 1280, 740, "Choose your Charter",
            "Make one public, irreversible commitment. The Charter changes your research costs, diplomatic rules and nuclear price.",
            () => false);
        _charterCards = UiKit.Column(UiTokens.Sp3);
        // Long descriptions must scroll inside the fixed sheet so all three columns stay visible on shorter displays.
        _charterModal.Body.AddChild(UiKit.Scroll(_charterCards));
        PopulateCharterCards(0, ChooseWorldCharter);
        _charterModal.Actions.AddChild(UiKit.Text("If you do not choose within one season, the Council chooses from your civilization's Leaning.", "CaptionTertiary", wrap: true));
        BuildCharterSealOverlay();
    }

    private void BuildCharterSealOverlay()
    {
        if (_hudRoot is null) return;
        _charterSealOverlay = new Control
        {
            Name = "CharterSealMoment",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _charterSealOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _charterSealScrim = new ColorRect
        {
            Color = new Color("#0b1218"),
            Modulate = new Color(1, 1, 1, 0),
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        _charterSealScrim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _charterSealOverlay.AddChild(_charterSealScrim);

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _charterSealContent = UiKit.Column(UiTokens.Sp3);
        _charterSealContent.Alignment = BoxContainer.AlignmentMode.Center;
        _charterSealContent.Modulate = new Color(1, 1, 1, 0);
        _charterSealEmblem = new UiCharterEmblem(UiCharterEmblem.Concord, 148f)
        {
            PivotOffset = new Vector2(74, 74),
            Scale = new Vector2(0.55f, 0.55f),
        };
        _charterSealTitle = UiKit.Text("CHARTER SEALED", "Display", UiTokens.TextPrimary);
        _charterSealTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _charterSealText = UiKit.Text("Chosen by your Council from your civilization's Leaning.", "BodySecondary", UiTokens.TextSecondary, wrap: true);
        _charterSealText.HorizontalAlignment = HorizontalAlignment.Center;
        _charterSealContent.AddChild(_charterSealEmblem);
        _charterSealContent.AddChild(_charterSealTitle);
        _charterSealContent.AddChild(_charterSealText);
        center.AddChild(_charterSealContent);
        _charterSealOverlay.AddChild(center);
        _hudRoot.AddChild(_charterSealOverlay);
    }

    private void PopulateCharterCards(int councilPick, Action<int> chosen)
    {
        if (_charterCards is null) return;
        _charterChosen = chosen;
        foreach (Node child in _charterCards.GetChildren()) child.QueueFree();

        var row = UiKit.Row(UiTokens.Sp3);
        row.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        foreach (CharterCard charter in CharterCards)
        {
            var panel = UiKit.Panel("CardPanel");
            panel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            panel.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            var content = UiKit.Column(UiTokens.Sp2);
            content.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            panel.AddChild(UiKit.Margin(content, UiTokens.Sp3, UiTokens.Sp3, UiTokens.Sp3, UiTokens.Sp3));

            var heading = UiKit.Row(UiTokens.Sp2);
            heading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            heading.AddChild(new UiCharterEmblem(charter.Id, 68f));
            var name = UiKit.Column(UiTokens.Sp1);
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.AddChild(UiKit.Text(charter.Name, "Title", wrap: true));
            name.AddChild(UiKit.Text(charter.Tagline, "BodySecondary", wrap: true));
            if (charter.Id == councilPick) name.AddChild(UiKit.Chip("Your Council's pick"));
            heading.AddChild(name);
            content.AddChild(heading);
            content.AddChild(UiKit.Divider());
            AddCharterSection(content, "MAKES EASIER", charter.Easier);
            AddCharterSection(content, "WHAT IT COSTS", charter.Price);
            AddCharterSection(content, "HOW OTHERS SEE IT", charter.Rivals);
            AddCharterSection(content, "THE BOMB", charter.Nuclear);
            content.AddChild(UiKit.Spacer(expand: true));
            int pick = charter.Id;
            content.AddChild(UiKit.Primary($"Choose {charter.Name}", () => ChooseCharter(pick), null,
                UiGlyph.None, UiTokens.ControlM, charter.Id == councilPick));
            row.AddChild(panel);
        }
        _charterCards.AddChild(row);
    }

    private static void AddCharterSection(VBoxContainer content, string heading, string body)
    {
        content.AddChild(UiKit.Text(heading, "EyebrowTertiary"));
        content.AddChild(UiKit.Text(body, "Body", wrap: true));
    }

    private void TryShowCharterMoment(MatchFrame frame)
    {
        if (_charterModal is null) return;
        if (_charterPreviewActive) return;
        if (!frame.Modern.Active)
        {
            _charterPendingWasVisible = false;
            _charterChoiceQueued = false;
            if (_charterModal.Open) CloseModal(_charterModal);
            return;
        }
        if (frame.Modern.CharterPending)
        {
            _charterPendingWasVisible = true;
            TryOpenCharterMoment(frame);
            return;
        }

        bool councilSelected = _charterPendingWasVisible && !_charterChoiceQueued && frame.Modern.Charter > 0;
        _charterPendingWasVisible = false;
        if (councilSelected)
        {
            _pendingCouncilCharterPresentation = frame.Modern.Charter;
            _pendingCouncilCharterCiv = frame.ViewerCiv;
        }
        _charterChoiceQueued = false;
        if (_charterModal.Open) CloseModal(_charterModal);
        TryPlayCouncilCharterPresentation();
    }

    private void TryOpenCharterMoment(MatchFrame frame)
    {
        if (_charterModal is null || _charterChoiceQueued || _charterModal.Open || _ui.AnyModal || _researchWebVisible ||
            frame.ViewerCiv < 0 || _session?.CanIssueCommands != true)
            return;

        PopulateCharterCards(frame.Modern.CharterRecommendation, ChooseWorldCharter);
        OpenModal(_charterModal);
    }

    private void TryPlayCouncilCharterPresentation()
    {
        if (_pendingCouncilCharterPresentation is < UiCharterEmblem.Concord or > UiCharterEmblem.Renown ||
            _pendingCouncilCharterCiv < 0 || _charterSealOverlay?.Visible == true || _ui.AnyModal || _researchWebVisible || _session?.IsReplay == true)
            return;
        int charter = _pendingCouncilCharterPresentation;
        int civ = _pendingCouncilCharterCiv;
        _pendingCouncilCharterPresentation = 0;
        _pendingCouncilCharterCiv = -1;
        int token = ++_charterPresentationToken;
        ShowCouncilCharterSeal(charter, civ, token);
    }

    private void ShowCouncilCharterSeal(int charter, int civ, int token)
    {
        if (_charterSealOverlay is null || _charterSealScrim is null || _charterSealContent is null ||
            _charterSealEmblem is null || _charterSealTitle is null || _charterSealText is null)
        {
            FocusCharterCapital(civ, charter);
            return;
        }

        _charterSealTween?.Kill();
        _charterSealEmblem.Charter = charter;
        _charterSealEmblem.QueueRedraw();
        _charterSealEmblem.Scale = Vector2.One;
        UiKit.SetText(_charterSealTitle, "CHARTER SEALED");
        UiKit.SetText(_charterSealText, $"{CharterName((byte)charter)} · chosen by your Council from your civilization's Leaning.");
        _charterSealOverlay.Modulate = Colors.White;
        _charterSealScrim.Modulate = new Color(1, 1, 1, 0);
        _charterSealContent.Modulate = new Color(1, 1, 1, 0);
        _charterSealEmblem.Scale = _uiSettings.ReduceMotion ? Vector2.One : new Vector2(0.55f, 0.55f);
        _charterSealOverlay.Visible = true;
        if (_hudRoot is not null) _hudRoot.MoveChild(_charterSealOverlay, _hudRoot.GetChildCount() - 1);

        if (_uiSettings.ReduceMotion)
        {
            _charterSealScrim.Modulate = Colors.White;
            _charterSealContent.Modulate = Colors.White;
            GetTree().CreateTimer(0.7).Timeout += () =>
            {
                if (token == _charterPresentationToken) FinishCouncilCharterSeal(civ, charter);
            };
            return;
        }

        Tween tween = CreateTween();
        _charterSealTween = tween;
        tween.TweenProperty(_charterSealScrim, "modulate:a", 0.82f, 0.22)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.Parallel().TweenProperty(_charterSealContent, "modulate:a", 1.0f, 0.28)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.Parallel().TweenProperty(_charterSealEmblem, "scale", new Vector2(1.12f, 1.12f), 0.42)
            .SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tween.Chain().TweenProperty(_charterSealEmblem, "scale", Vector2.One, 0.14)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenInterval(0.72);
        tween.TweenProperty(_charterSealOverlay, "modulate:a", 0.0f, 0.26)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.In);
        tween.TweenCallback(Callable.From(() =>
        {
            if (token == _charterPresentationToken) FinishCouncilCharterSeal(civ, charter);
        }));
    }

    private void FinishCouncilCharterSeal(int civ, int charter)
    {
        if (_charterSealOverlay is not null)
        {
            _charterSealOverlay.Visible = false;
            _charterSealOverlay.Modulate = Colors.White;
        }
        _charterSealTween = null;
        FocusCharterCapital(civ, charter);
    }

    private void FocusCharterCapital(int civ, int charter)
    {
        if (_current is null || _camera is null) return;
        int tile = CharterCapitalTile(civ);
        if (tile < 0) return;
        Vector3 center = TileCenter(tile % _current.Width, tile / _current.Width);
        _yaw = _yawTarget = Mathf.DegToRad(30.0f);
        _pitch = Mathf.DegToRad(40.0f);
        MoveCameraTo(new Vector3(center.X + 0.3f, _terrainHeights[tile], center.Z + 0.2f), 5.0f);
        _visualRenderer?.Call("raise_charter_badge", tile, charter);
    }

    private int CharterCapitalTile(int civ)
    {
        if (_current is null || civ < 0 || civ >= _current.CivCount) return -1;
        for (int i = 0; i < _current.SettlementCount; i++)
            if (_current.SettlementCiv[i] == civ &&
                (_current.SettlementFlags[i] & (ushort)SettlementViewFlags.Capital) != 0)
                return _current.SettlementTile[i];
        return -1;
    }

    private void ShowCharterMoment(int councilPick, Action<int>? chosen)
    {
        if (_charterModal is null) return;
        _charterPreviewActive = true;
        PopulateCharterCards(councilPick, chosen ?? (_ => { }));
        OpenModal(_charterModal);
    }

    private void ChooseCharter(int charter)
    {
        _charterPreviewActive = false;
        if (_charterModal is not null) CloseModal(_charterModal);
        _charterChosen?.Invoke(charter);
    }

    private void ChooseWorldCharter(int charter)
    {
        if (_session is null || _current is null || _current.ViewerCiv < 0 || !_session.CanIssueCommands ||
            charter is < (int)WorldCharter.Concord or > (int)WorldCharter.Renown) return;
        QueueCommand(PlayerCommands.ChooseWorldCharter(_session.Tick, _current.ViewerCiv, (WorldCharter)charter));
        _charterChoiceQueued = true;
        if (_charterModal is { Open: true } modal) CloseModal(modal);
    }

    private void ResetCharterMoment()
    {
        _charterPresentationToken++;
        _charterChoiceQueued = false;
        _charterPreviewActive = false;
        _charterPendingWasVisible = false;
        _pendingCouncilCharterPresentation = 0;
        _pendingCouncilCharterCiv = -1;
        _charterSealTween?.Kill();
        _charterSealTween = null;
        if (_charterSealOverlay is not null)
        {
            _charterSealOverlay.Visible = false;
            _charterSealOverlay.Modulate = Colors.White;
        }
        if (_charterModal is { Open: true } modal) CloseModal(modal);
    }

    private static string CharterName(byte charter) => (WorldCharter)charter switch
    {
        WorldCharter.Concord => "Concord",
        WorldCharter.Ascendancy => "Ascendancy",
        WorldCharter.Renown => "Renown",
        _ => "no Charter",
    };
}
