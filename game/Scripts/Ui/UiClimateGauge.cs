using System;
using Godot;

namespace CivSim.Game.Ui;

/// <summary>
/// The world's climate gauge (docs/MVP/47 §5.6, D6): a slim vertical gauge for shared climate stress, 0 to 100, filling from the bottom, green through amber to red. It shows at the world zoom and is
/// public: every civilization's emissions feed one value. The map's warm haze follows the same number. Stress scales drought and flood odds continuously from its first positive value after the first KEY-8;
/// there is no separate event threshold to mark.
/// </summary>
public partial class UiClimateGauge : Control
{
    private static readonly Color Frame = new("#F5EAD733");
    private static readonly Color Back = new("#140A06D9");
    private static readonly Color Low = new("#7fae5a");
    private static readonly Color Mid = new("#e0b02a");
    private static readonly Color High = new("#c0392b");
    private float _value;
    private bool _active;
    public float Value { get => _value; set { _value = Mathf.Clamp(value, 0f, 100f); QueueRedraw(); } }
    public bool Active { get => _active; set { _active = value; QueueRedraw(); } }

    public UiClimateGauge()
    {
        CustomMinimumSize = new Vector2(34f, 190f);
        MouseFilter = MouseFilterEnum.Pass;
        TooltipText = "Climate stress: every civilization's emissions add to one shared number. After the first KEY-8, drought and flood odds rise gradually with stress.";
    }

    public override void _Draw()
    {
        var area = new Rect2(10f, 6f, 14f, Size.Y - 28f);
        DrawRect(new Rect2(area.Position - new Vector2(3f, 3f), area.Size + new Vector2(6f, 6f)), Back);
        float fill = _active ? area.Size.Y * _value / 100f : 0f;
        // the fill is drawn in bands, so the colour shifts along the bar rather than changing as a whole
        int bands = 20;
        for (int i = 0; i < bands; i++)
        {
            float f0 = (float)i / bands, f1 = (float)(i + 1) / bands;
            float y0 = area.End.Y - area.Size.Y * f1, y1 = area.End.Y - area.Size.Y * f0;
            if (y1 < area.End.Y - fill) continue;
            float top = Math.Max(y0, area.End.Y - fill);
            Color col = f0 < 0.5f ? Low.Lerp(Mid, f0 * 2f) : Mid.Lerp(High, (f0 - 0.5f) * 2f);
            DrawRect(new Rect2(area.Position.X, top, area.Size.X, y1 - top), col);
        }
        DrawRect(area, Frame, false, 1.5f);
        var font = ThemeDB.FallbackFont;
        string label = _active ? $"{Mathf.RoundToInt(_value)}%" : "OFF";
        DrawString(font, new Vector2(2f, Size.Y - 8f), label, HorizontalAlignment.Center, Size.X - 4f, 13, Frame);
    }
}
