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

    private void BuildCharterMoment()
    {
        _charterModal = MakeModal("world-charter", 1280, 740, "Choose your Charter",
            "Make one public, irreversible commitment. The Charter changes your research costs, diplomatic rules and nuclear price.",
            () => false);
        _charterCards = UiKit.Column(UiTokens.Sp3);
        _charterModal.Body.AddChild(_charterCards);
        PopulateCharterCards(0, ChooseWorldCharter);
        _charterModal.Actions.AddChild(UiKit.Text("If you do not choose within one season, the Council chooses from your civilization's Leaning.", "CaptionTertiary", wrap: true));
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
            heading.AddChild(new UiCharterEmblem(charter.Id, 68f));
            var name = UiKit.Column(UiTokens.Sp1);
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
        if (!frame.Modern.Active || !frame.Modern.CharterPending)
        {
            _charterChoiceQueued = false;
            if (_charterModal.Open) CloseModal(_charterModal);
            return;
        }
        if (_charterChoiceQueued || _charterModal.Open || _ui.AnyModal || _researchWebVisible ||
            frame.ViewerCiv < 0 || _session?.CanIssueCommands != true)
            return;

        PopulateCharterCards(frame.Modern.CharterRecommendation, ChooseWorldCharter);
        OpenModal(_charterModal);
    }

    private void ShowCharterMoment(int councilPick, Action<int>? chosen)
    {
        if (_charterModal is null) return;
        PopulateCharterCards(councilPick, chosen ?? (_ => { }));
        OpenModal(_charterModal);
    }

    private void ChooseCharter(int charter)
    {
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
        _charterChoiceQueued = false;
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
