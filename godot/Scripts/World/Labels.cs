using Godot;

namespace Kruhac;

/// <summary>Menovky ulíc, POI a miestnych názvov ako billboard Label3D.</summary>
public static class Labels
{
    public static void Build(HeightField hf, OsmMap map, RoutePath route, Node3D parent)
    {
        int count = 0;
        foreach (var st in route.StreetsScaled)
        {
            float s = (st.S0 + st.S1) * 0.5f;
            Vector2 p = route.Pose(s, 0, out _);
            Add(parent, st.Name, p, hf.GetHeight(p.X, p.Y) + 6.5f, 42, new Color(1f, 0.94f, 0.75f));
            count++;
        }
        foreach (var t in map.TLabels)
        {
            Add(parent, t.Name, t.Pos, hf.GetHeight(t.Pos.X, t.Pos.Y) + 4f, 30, new Color(0.92f, 0.94f, 0.98f));
            count++;
        }
        foreach (var p in map.Pois)
        {
            Add(parent, p.Name, p.Pos, hf.GetHeight(p.Pos.X, p.Pos.Y) + 5f, 34, new Color(1f, 0.78f, 0.38f));
            count++;
        }
        GD.Print($"[menovky] {count} Label3D");
    }

    private static void Add(Node3D parent, string text, Vector2 p, float y, int size, Color color)
    {
        var lbl = new Label3D
        {
            Text = text,
            Position = new Vector3(p.X, y, p.Y),
            FontSize = size,
            PixelSize = 0.06f,
            Modulate = color,
            OutlineSize = 12,
            OutlineModulate = new Color(0.05f, 0.06f, 0.08f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = false,
            DoubleSided = true,
            Shaded = false,
            VisibilityRangeEnd = GameConfig.RenderDistance,
            VisibilityRangeEndMargin = 100f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(lbl);
        WorldCulling.Register(lbl);
    }
}
