using Godot;

namespace Kruhac;

/// <summary>
/// Dúhové svetlá mosta Váh: rad farebných gúľ na zábradlí, ktoré v noci
/// plynule menia farbu. Port svetelnej časti src/world/bridgelights.js.
/// </summary>
public partial class BridgeLights : Node3D
{
    private MultiMesh _mm;
    private int _count;
    private float _hue, _beat;

    public void Init(HeightField hf, RoutePath route, Node3D parent)
    {
        if (route.BridgeS1 <= route.BridgeS0) return;
        float s0 = Mathf.Max(0, route.BridgeS0 - 10), s1 = route.BridgeS1 + 10;
        int n = Mathf.Max(2, Mathf.RoundToInt((s1 - s0) / 6f));
        _count = n * 2;
        _mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new SphereMesh { Radius = 0.14f, Height = 0.28f, RadialSegments = 10, Rings = 5 },
            InstanceCount = _count,
        };
        var mmi = new MultiMeshInstance3D
        {
            Name = "Dúhové svetlá mosta",
            Multimesh = _mm,
            MaterialOverride = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                EmissionEnabled = true,
                Emission = Colors.White,
                EmissionEnergyMultiplier = 1.1f,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(mmi);

        int i = 0;
        for (int k = 0; k < n; k++)
        {
            float s = s0 + (s1 - s0) * (k / (float)(n - 1));
            for (int side = 0; side < 2; side++)
            {
                // gule sedia na madle mostného zábradlia (rovnaká línia ako RoadBuilder)
                float lat = side == 0 ? RoadBuilder.BridgeRailLat : -RoadBuilder.BridgeRailLat;
                Vector2 p = route.Pose(s, lat, out _);
                float y = hf.WheelGroundY(p.X, p.Y, s, lat) + RoadBuilder.WalkSurfaceLift + 1.30f;
                _mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(p.X, y, p.Y)));
                _mm.SetInstanceColor(i, Colors.White);
                i++;
            }
        }
        GD.Print($"[most] dúhové svetlá: {_count}");
    }

    public void Update(float dt, bool night)
    {
        if (_mm == null) return;
        _hue = Mathf.PosMod(_hue + dt * 0.07f, 1f);
        _beat += dt;
        float pulse = 0.72f + 0.28f * Mathf.Sin(_beat * Mathf.Tau * 2.75f);
        for (int j = 0; j < _count; j++)
        {
            float h = Mathf.PosMod(_hue + j * 0.013f, 1f);
            float v = (night ? 1f : 0.28f) * pulse;
            _mm.SetInstanceColor(j, Color.FromHsv(h, 0.85f, v));
        }
    }
}
