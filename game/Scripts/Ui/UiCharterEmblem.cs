using System;
using Godot;

namespace CivSim.Game.Ui;

/// <summary>
/// One of the three Charter emblems (docs/MVP/47 §5.7), drawn flat in code so it works at any size in a card: a coloured plate with a gold rim and a glyph. It is the interface twin of the map's
/// <c>badge_concord</c>, <c>badge_ascendancy</c> and <c>badge_renown</c> meshes (art_mod_marks.gd), kept in step by hand: two interlocked rings over an olive sprig for Concord, a shield crossed by a
/// lightning bar for Ascendancy, laurel branches round a lens and a wave for Renown.
/// </summary>
public partial class UiCharterEmblem : Control
{
    public const int Concord = 1, Ascendancy = 2, Renown = 3;

    private static readonly Color Gold = new("#d8b24a");
    private static readonly Color GoldDark = new("#a98a30");
    private static readonly Color Teal = new("#1f5a5c");
    private static readonly Color Crimson = new("#8a2a28");
    private static readonly Color Purple = new("#4a2c6a");
    private static readonly Color Olive = new("#6a8a3a");
    private static readonly Color Cream = new("#e8e0c0");

    public int Charter { get; set; } = Concord;

    public UiCharterEmblem(int charter, float size = 112f)
    {
        Charter = charter;
        CustomMinimumSize = new Vector2(size, size);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        float s = Math.Min(Size.X, Size.Y);
        if (s <= 1f) s = Math.Min(CustomMinimumSize.X, CustomMinimumSize.Y);
        var c = new Vector2(Size.X * 0.5f, Size.Y * 0.5f);
        float u = s / 2.3f;   // one "badge unit": the plate's radius is 1.15 of it, as the mesh's plate is 1.15 of its glyph square
        Color plate = Charter switch { Ascendancy => Crimson, Renown => Purple, _ => Teal };
        DrawCircle(c, u * 1.15f, plate);
        DrawArc(c, u * 1.06f, 0f, Mathf.Tau, 48, Gold, Math.Max(2f, u * 0.08f), true);
        switch (Charter)
        {
            case Ascendancy: DrawShield(c, u); break;
            case Renown: DrawLaurel(c, u); break;
            default: DrawRings(c, u); break;
        }
    }

    private void DrawRings(Vector2 c, float u)
    {
        float r = u * 0.42f, w = Math.Max(2.5f, u * 0.13f);
        DrawArc(c + new Vector2(-u * 0.28f, -u * 0.2f), r, 0f, Mathf.Tau, 36, Gold, w, true);
        DrawArc(c + new Vector2(u * 0.28f, -u * 0.2f), r, 0f, Mathf.Tau, 36, GoldDark, w, true);
        // the olive sprig: an arc of stem with a pair of leaves at each of three points
        DrawArc(c + new Vector2(0f, -u * 0.05f), u * 0.74f, Mathf.DegToRad(52f), Mathf.DegToRad(128f), 12, Olive, Math.Max(2f, u * 0.06f), true);
        for (int k = 0; k < 3; k++)
        {
            float a = Mathf.DegToRad(62f + 22f * k);
            var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * u * 0.74f + new Vector2(0f, -u * 0.05f);
            DrawColoredPolygon(new[] { p, p + new Vector2(-u * 0.2f, u * 0.05f), p + new Vector2(-u * 0.1f, u * 0.17f) }, Olive);
            DrawColoredPolygon(new[] { p, p + new Vector2(u * 0.2f, u * 0.05f), p + new Vector2(u * 0.1f, u * 0.17f) }, Olive);
        }
    }

    private void DrawShield(Vector2 c, float u)
    {
        var shield = new[]
        {
            c + new Vector2(-u * 0.52f, -u * 0.62f), c + new Vector2(u * 0.52f, -u * 0.62f), c + new Vector2(u * 0.52f, u * 0.08f), c + new Vector2(0f, u * 0.76f), c + new Vector2(-u * 0.52f, u * 0.08f),
        };
        DrawColoredPolygon(shield, Gold);
        var inner = new[]
        {
            c + new Vector2(-u * 0.36f, -u * 0.5f), c + new Vector2(u * 0.36f, -u * 0.5f), c + new Vector2(u * 0.36f, u * 0.04f), c + new Vector2(0f, u * 0.56f), c + new Vector2(-u * 0.36f, u * 0.04f),
        };
        DrawColoredPolygon(inner, GoldDark.Darkened(0.15f));
        // the lightning bar: two stacked wedges meeting at a waist
        DrawColoredPolygon(new[] { c + new Vector2(-u * 0.05f, -u * 0.5f), c + new Vector2(u * 0.3f, -u * 0.5f), c + new Vector2(u * 0.08f, -u * 0.04f), c + new Vector2(-u * 0.24f, -u * 0.04f) }, Cream);
        DrawColoredPolygon(new[] { c + new Vector2(-u * 0.3f, -u * 0.1f), c + new Vector2(u * 0.22f, -u * 0.1f), c + new Vector2(-u * 0.04f, u * 0.5f), c + new Vector2(-u * 0.1f, u * 0.5f) }, Cream);
    }

    private void DrawLaurel(Vector2 c, float u)
    {
        // a lens (an eye of two arcs) with a wave across it, between two laurel branches
        DrawArc(c, u * 0.34f, 0f, Mathf.Tau, 28, Gold, Math.Max(2.5f, u * 0.09f), true);
        DrawCircle(c, u * 0.22f, new Color("#9fd8ff"));
        for (int k = 0; k < 3; k++)
        {
            var p = c + new Vector2(-u * 0.3f + u * 0.3f * k, 0f);
            DrawColoredPolygon(new[] { p, p + new Vector2(u * 0.14f, -u * 0.1f), p + new Vector2(u * 0.3f, 0f), p + new Vector2(u * 0.14f, u * 0.08f) }, new Color("#1f2430"));
        }
        for (int side = -1; side <= 1; side += 2)
            for (int k = 0; k < 6; k++)
            {
                float a = side < 0 ? Mathf.DegToRad(200f - 20f * k + 100f) : Mathf.DegToRad(340f + 20f * k - 100f);
                a = side < 0 ? Mathf.DegToRad(110f + 18f * k) : Mathf.DegToRad(70f - 18f * k);
                var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * u * 0.78f;
                var tip = p + new Vector2(Mathf.Cos(a + side * 1.0f), Mathf.Sin(a + side * 1.0f)) * u * 0.2f;
                DrawColoredPolygon(new[] { p, tip, p + new Vector2(0f, u * 0.1f) }, Gold);
            }
    }
}
