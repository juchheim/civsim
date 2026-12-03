using CivSim.Game.Ui;
using CivSim.Sim.Politics;
using CivSim.Sim.View;
using Godot;

namespace CivSim.Game;

/// <summary>The Modern GOV-17 public, irreversible World Charter choice.</summary>
public partial class Game
{
    private bool _charterChoiceQueued;

    private void BuildCharterMoment()
    {
        _charterModal = MakeModal("world-charter", 1020, 560, "The World Charter",
            "Your civilization will make one public, irreversible commitment. Each Charter lowers research costs in its favored fields.",
            () => false);

        var cards = new GridContainer { Columns = 3, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        cards.AddThemeConstantOverride("h_separation", UiTokens.Sp3);
        cards.AddThemeConstantOverride("v_separation", UiTokens.Sp3);
        AddCharterCard(cards, WorldCharter.Concord, "Concord", "Diplomacy and trade projects cost 15% less Insight.");
        AddCharterCard(cards, WorldCharter.Ascendancy, "Ascendancy", "War, defense and industrial projects cost 15% less Insight.");
        AddCharterCard(cards, WorldCharter.Renown, "Renown", "Art, communication, learning and inquiry projects cost 15% less Insight.");
        _charterModal.Body.AddChild(cards);
        _charterModal.Actions.AddChild(UiKit.Text("If no choice is made within one season, the Council chooses from your civilization's Leaning.", "Caption", wrap: true));
    }

    private void AddCharterCard(GridContainer cards, WorldCharter charter, string title, string description)
    {
        var panel = UiKit.Panel("CardPanel");
        panel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        panel.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        var content = UiKit.Column(UiTokens.Sp3);
        content.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        content.AddChild(UiKit.Text(title, "Title", wrap: true));
        content.AddChild(UiKit.Text(description, "BodySecondary", wrap: true));
        var spacer = new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        content.AddChild(spacer);
        UiButton choose = UiKit.Primary($"Choose {title}", () => ChooseWorldCharter(charter), "This public choice cannot be changed.", UiGlyph.None, 42);
        choose.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        content.AddChild(choose);
        panel.AddChild(content);
        cards.AddChild(panel);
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
        OpenModal(_charterModal);
    }

    private void ChooseWorldCharter(WorldCharter charter)
    {
        if (_session is null || _current is null || _current.ViewerCiv < 0 || !_session.CanIssueCommands) return;
        QueueCommand(PlayerCommands.ChooseWorldCharter(_session.Tick, _current.ViewerCiv, charter));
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
