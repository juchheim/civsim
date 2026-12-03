using System;
using CivSim.Game.Ui;
using Godot;

namespace CivSim.Game;

/// <summary>
/// The Modern age's two world-level interface pieces (docs/MVP/47 §5.6 and §5.7): the climate gauge and the Charter Moment. Neither is wired to the simulation yet: the Modern frame's climate value will
/// feed <see cref="SetClimateGauge"/>, and GOV-17's completion will call <see cref="ShowCharterMoment"/> with the Council's pick. They are reachable in a scenario (modern-charter, modern-gauge).
/// </summary>
public partial class Game
{
    private ModalView? _charterModal;
    private VBoxContainer? _charterCards;
    private UiClimateGauge? _climateGauge;
    private Action<int>? _charterChosen;

    private static readonly (string Name, string Tagline, string Easier, string Price, string Rivals, string Bomb)[] Charters =
    {
        ("Concord", "Blocs and law",
            "Diplomacy and trade projects cost 15% less. Pacts cost no Relations to form. Your votes in the world assembly count double.",
            "You cannot declare a war of conquest without an assembly majority. Keeping an army costs twice as much Cohesion.",
            "Seen as a partner: other peoples join your blocs more readily.",
            "Never first with the bomb: striking first voids this Charter and dissolves your pacts. Your partners shelter under your umbrella."),
        ("Ascendancy", "Power and deterrence",
            "War, defense and industry projects cost 15% less. Your levies drill 20% better.",
            "Your Relations with every people who is not an ally slip by one a year. You never win an assembly vote against a Concord member.",
            "A coalition forms against you sooner.",
            "A declared first-strike doctrine: rivals fear your threat half again as much, and the price of striking first is a quarter lighter."),
        ("Renown", "Culture and science",
            "Art, communication, learning and inquiry projects cost 15% less. Your soft claim reaches half as far again, and your thriving people count 10% more.",
            "The weakest defense: no deterrence bonus, and pacts cost double to join.",
            "Seen as harmless until you lead; then your soft claim provokes them.",
            "Striking first costs double, and you lose your soft claim."),
    };

    /// <summary>Builds the Charter Moment (a modal with the three Charters side by side) and the climate gauge; called once with the other modals.</summary>
    private void BuildCharterMoment()
    {
        _charterModal = MakeModal("charter", 1280, 740, "Choose your Charter", "You commit once, for the rest of the match. Every other people will see which you chose.", () => false);
        _charterCards = UiKit.Column(UiTokens.Sp3);
        _charterModal.Body.AddChild(_charterCards);
        _climateGauge = new UiClimateGauge { Visible = false };
        // the right edge under the top-right icons, clear of the toast stack that fills the lower right
        _climateGauge.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _climateGauge.OffsetLeft = -60f;
        _climateGauge.OffsetRight = -20f;
        _climateGauge.OffsetTop = 104f;
        _climateGauge.OffsetBottom = 304f;
        _hudRoot!.AddChild(_climateGauge);
    }

    /// <summary>
    /// Opens the Charter Moment. <paramref name="councilPick"/> (1 to 3) is the Charter the player's Council would pick if they leave it, shown on its card; <paramref name="chosen"/> receives the choice.
    /// </summary>
    private void ShowCharterMoment(int councilPick, Action<int>? chosen)
    {
        if (_charterModal is null || _charterCards is null) return;
        _charterChosen = chosen;
        foreach (Node child in _charterCards.GetChildren()) child.QueueFree();
        var row = UiKit.Row(UiTokens.Sp3);
        row.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        for (int i = 0; i < Charters.Length; i++)
        {
            int charter = i + 1;
            var (name, tagline, easier, price, rivals, bomb) = Charters[i];
            var card = UiKit.Panel("CardPanel");
            card.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            card.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            var col = UiKit.Column(UiTokens.Sp2);
            card.AddChild(UiKit.Margin(col, UiTokens.Sp3, UiTokens.Sp3, UiTokens.Sp3, UiTokens.Sp3));
            var head = UiKit.Row(UiTokens.Sp3);
            head.AddChild(new UiCharterEmblem(charter, 92f));
            var names = UiKit.Column(UiTokens.Sp1);
            names.AddChild(UiKit.Text(name, "Title"));
            names.AddChild(UiKit.Text(tagline, "BodySecondary"));
            if (charter == councilPick) names.AddChild(UiKit.Chip("Your Council's pick"));
            head.AddChild(names);
            col.AddChild(head);
            col.AddChild(UiKit.Divider());
            col.AddChild(UiKit.Text("MAKES EASIER", "EyebrowTertiary"));
            col.AddChild(UiKit.Text(easier, "Body", wrap: true));
            col.AddChild(UiKit.Text("WHAT IT COSTS", "EyebrowTertiary"));
            col.AddChild(UiKit.Text(price, "Body", wrap: true));
            col.AddChild(UiKit.Text("HOW OTHERS SEE IT", "EyebrowTertiary"));
            col.AddChild(UiKit.Text(rivals, "Body", wrap: true));
            col.AddChild(UiKit.Text("THE BOMB", "EyebrowTertiary"));
            col.AddChild(UiKit.Text(bomb, "Body", wrap: true));
            col.AddChild(UiKit.Spacer(expand: true));
            int pick = charter;
            col.AddChild(UiKit.Primary($"Adopt the {name} Charter", () => ChooseCharter(pick), null, UiGlyph.None, UiTokens.ControlM, charter == councilPick));
            row.AddChild(card);
        }
        _charterCards.AddChild(row);
        _charterCards.AddChild(UiKit.Text(councilPick >= 1 && councilPick <= 3
            ? $"If you do not choose, your Council will: it leans toward the {Charters[councilPick - 1].Name} Charter."
            : "Choose carefully: the Charter cannot be changed.", "CaptionTertiary", wrap: true));
        OpenModal(_charterModal);
    }

    private void ChooseCharter(int charter)
    {
        if (_charterModal is not null) CloseModal(_charterModal);
        _charterChosen?.Invoke(charter);
    }

    /// <summary>Sets the climate gauge (value and the event threshold, both 0 to 100) and shows or hides it; the map's haze follows the same value.</summary>
    private void SetClimateGauge(bool show, float value, float threshold)
    {
        if (_climateGauge is null) return;
        _climateGauge.Value = value;
        _climateGauge.Threshold = threshold;
        _climateGauge.Visible = show;
        _visualRenderer?.Call("set_climate", show ? value : 0.0f);
    }
}
