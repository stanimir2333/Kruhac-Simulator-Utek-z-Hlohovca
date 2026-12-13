using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Pouličné vybavenie trasy 513 a hlavných ulíc: verejné osvetlenie, slovenské
/// dopravné značky, autobusové zastávky a stĺpiky mostného zábradlia. Všetko
/// cez MultiMeshInstance3D — 128 lámp, 30 značiek a 4 zastávky stoja 6 draw
/// callov namiesto 160 uzlov.
/// </summary>
public static class StreetProps
{
    public static void Build(HeightField hf, RoutePath route, Node3D parent)
    {
        float len = route.Length;
        if (len < 60f) return;

        // ---------- verejné osvetlenie ----------
        var lampXf = new List<Transform3D>();
        var lensXf = new List<Transform3D>();
        for (float s = 45f; s < len - 45f; s += 28f)
        {
            int side = ((int)(s / 28f)) % 2 == 0 ? 1 : -1;
            float lat = side * 6.2f;
            Vector2 p = route.Pose(s, lat, out float h);
            float y = hf.WheelGroundY(p.X, p.Y, s, lat);
            // +X miestnej sústavy mieri k ceste
            var basis = new Basis(Vector3.Up, side > 0 ? h : h + Mathf.Pi);
            lampXf.Add(new Transform3D(basis, new Vector3(p.X, y, p.Y)));
            lensXf.Add(new Transform3D(basis, new Vector3(p.X, y, p.Y)));
        }
        parent.AddChild(Instances("Pouličné osvetlenie", BuildLamp(), lampXf, MetalMat(), false));
        parent.AddChild(Instances("Svetlá lámp", BuildLampLens(), lensXf, LensMat(), false));

        // ---------- dopravné značky ----------
        var signXf = new List<Transform3D>();
        for (float s = 120f; s < len - 80f; s += 145f)
        {
            int side = ((int)(s / 145f)) % 2 == 0 ? 1 : -1;
            float lat = side * 5.6f;
            Vector2 p = route.Pose(s, lat, out float h);
            float y = hf.WheelGroundY(p.X, p.Y, s, lat);
            var basis = new Basis(Vector3.Up, side > 0 ? h : h + Mathf.Pi);
            signXf.Add(new Transform3D(basis, new Vector3(p.X, y, p.Y)));
        }
        parent.AddChild(Instances("Značky", BuildSignPost(), signXf, MetalMat(), false));
        parent.AddChild(Instances("Tabule značiek", BuildSignFace(), signXf, SignMat(), false));

        // ---------- autobusové zastávky ----------
        var stopXf = new List<Transform3D>();
        for (int i = 0; i < 4; i++)
        {
            float s = len * (0.18f + i * 0.22f);
            int side = i % 2 == 0 ? 1 : -1;
            float lat = side * 8.5f;
            Vector2 p = route.Pose(s, lat, out float h);
            float y = hf.WheelGroundY(p.X, p.Y, s, lat);
            var basis = new Basis(Vector3.Up, side > 0 ? h : h + Mathf.Pi);
            stopXf.Add(new Transform3D(basis, new Vector3(p.X, y, p.Y)));
        }
        parent.AddChild(Instances("Autobusové zastávky", BuildBusStop(), stopXf, VertexMat(), true));

        // ---------- stĺpiky mostného zábradlia ----------
        if (route.BridgeS1 > route.BridgeS0)
        {
            var postXf = new List<Transform3D>();
            for (float s = route.BridgeS0; s <= route.BridgeS1; s += 3f)
                for (int side = -1; side <= 1; side += 2)
                {
                    float lat = side * 4.25f;
                    Vector2 p = route.Pose(s, lat, out _);
                    float y = hf.WheelGroundY(p.X, p.Y, s, lat);
                    postXf.Add(new Transform3D(Basis.Identity, new Vector3(p.X, y + 1.3f, p.Y)));
                }
            parent.AddChild(Instances("Stĺpiky mosta", BuildBridgePost(), postXf, MetalMat(), false));
        }

        GD.Print($"[ulica] lampy {lampXf.Count} · značky {signXf.Count} · zastávky {stopXf.Count}");
    }

    private static MultiMeshInstance3D Instances(string name, ArrayMesh mesh,
                                                 List<Transform3D> list, Material mat, bool colors)
    {
        if (list.Count == 0) return new MultiMeshInstance3D { Name = name };
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = false,
            Mesh = mesh,
            InstanceCount = list.Count,
        };
        for (int i = 0; i < list.Count; i++) mm.SetInstanceTransform(i, list[i]);
        _ = colors;
        return new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
    }

    // ---------- geometria ----------
    private static ArrayMesh BuildLamp()
    {
        var g = new Geo();
        var dark = new Color(0.17f, 0.18f, 0.19f);
        var metal = new Color(0.34f, 0.35f, 0.37f);
        g.RoundedBox(new Vector3(0, 0.22f, 0), new Vector3(0.52f, 0.44f, 0.52f), dark, 0.2f);
        g.Tube(new Vector3(0, 0.18f, 0), new Vector3(0, 7.15f, 0), 0.095f, 0.070f, metal, 12);
        g.Tube(new Vector3(0, 7.15f, 0), new Vector3(1.45f, 7.48f, 0), 0.065f, 0.050f, metal, 8);
        g.RoundedBox(new Vector3(1.58f, 7.44f, 0), new Vector3(0.62f, 0.18f, 0.30f), dark, 0.3f);
        // kotviaci plech pätky
        g.RoundedBox(new Vector3(0, 0.05f, 0), new Vector3(0.62f, 0.10f, 0.62f), dark, 0.1f);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    private static ArrayMesh BuildLampLens()
    {
        var g = new Geo();
        g.RoundedBox(new Vector3(1.58f, 7.33f, 0), new Vector3(0.50f, 0.06f, 0.23f), Colors.White, 0.25f);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    private static ArrayMesh BuildSignPost()
    {
        var g = new Geo();
        var metal = new Color(0.52f, 0.54f, 0.56f);
        g.Tube(new Vector3(0, 0, 0), new Vector3(0, 2.45f, 0), 0.05f, 0.045f, metal, 8);
        g.RoundedBox(new Vector3(0, 0.06f, 0), new Vector3(0.22f, 0.12f, 0.22f), metal, 0.2f);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    /// <summary>Tabuľa s UV — Geo UV nemá, preto SurfaceTool. Dve líca (aj zozadu).</summary>
    private static ArrayMesh BuildSignFace()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float y0 = 1.78f, y1 = 2.50f, half = 0.36f, x = 0.062f;
        // predná strana (+X)
        SignQuad(st, new Vector3(x, y0, -half), new Vector3(x, y0, half),
            new Vector3(x, y1, half), new Vector3(x, y1, -half), Vector3.Right);
        // zadná strana (−X)
        SignQuad(st, new Vector3(-x, y0, half), new Vector3(-x, y0, -half),
            new Vector3(-x, y1, -half), new Vector3(-x, y1, half), Vector3.Left);
        return st.Commit();
    }

    private static void SignQuad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
    {
        if ((b - a).Cross(c - a).Dot(n) < 0) (b, d) = (d, b);
        void V(Vector3 p, Vector2 uv)
        {
            st.SetNormal(n);
            st.SetUV(uv);
            st.AddVertex(p);
        }
        V(a, new Vector2(0, 1)); V(b, new Vector2(0, 0)); V(c, new Vector2(1, 0));
        V(a, new Vector2(0, 1)); V(c, new Vector2(1, 0)); V(d, new Vector2(1, 1));
    }

    private static ArrayMesh BuildBusStop()
    {
        var g = new Geo();
        var frame = new Color(0.30f, 0.31f, 0.33f);
        var roof = new Color(0.22f, 0.23f, 0.24f);
        var glass = new Color(0.62f, 0.70f, 0.72f);
        var bench = new Color(0.42f, 0.28f, 0.17f);
        // štyri nohy + rám
        foreach (int sx in new[] { -1, 1 })
            foreach (int sz in new[] { -1, 1 })
            {
                g.Tube(new Vector3(sx * 2.15f, 0, sz * 0.95f), new Vector3(sx * 2.15f, 2.65f, sz * 0.95f),
                    0.055f, 0.050f, frame, 8);
            }
        // strecha (mierne sklonená k ceste) + okapová lišta
        g.RoundedBox(new Vector3(0, 2.72f, 0), new Vector3(4.6f, 0.10f, 2.3f), roof, 0.08f);
        g.RoundedBox(new Vector3(0, 2.62f, 0.98f), new Vector3(4.6f, 0.14f, 0.10f), frame, 0.1f);
        // zadná presklená stena (tri panely)
        for (int i = -1; i <= 1; i++)
            g.RoundedBox(new Vector3(i * 1.45f, 1.42f, -1.02f), new Vector3(1.35f, 1.95f, 0.04f), glass, 0.03f);
        // lavička
        g.RoundedBox(new Vector3(0, 0.48f, -0.55f), new Vector3(3.1f, 0.09f, 0.42f), bench, 0.15f);
        g.RoundedBox(new Vector3(0, 0.86f, -0.78f), new Vector3(3.1f, 0.38f, 0.07f), bench, 0.15f);
        foreach (int sx in new[] { -1, 1 })
            g.Tube(new Vector3(sx * 1.35f, 0, -0.60f), new Vector3(sx * 1.35f, 0.46f, -0.60f), 0.04f, 0.04f, frame, 6);
        // koš
        g.Tube(new Vector3(1.85f, 0, 0.55f), new Vector3(1.85f, 0.72f, 0.55f), 0.18f, 0.20f, new Color(0.20f, 0.28f, 0.22f), 10);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    private static ArrayMesh BuildBridgePost()
    {
        var g = new Geo();
        var metal = new Color(0.40f, 0.42f, 0.44f);
        g.RoundedBox(new Vector3(0, 0, 0), new Vector3(0.10f, 1.10f, 0.10f), metal, 0.15f);
        g.RoundedBox(new Vector3(0, 0.52f, 0), new Vector3(0.16f, 0.10f, 0.22f), metal, 0.15f);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    // ---------- materiály ----------
    private static StandardMaterial3D VertexMat()
        => new() { VertexColorUseAsAlbedo = true, Roughness = 0.72f, Metallic = 0.10f };

    private static StandardMaterial3D MetalMat()
        => new() { VertexColorUseAsAlbedo = true, Roughness = 0.42f, Metallic = 0.75f };

    private static StandardMaterial3D LensMat()
        => new()
        {
            AlbedoColor = new Color(1f, 0.96f, 0.84f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.94f, 0.78f),
            EmissionEnergyMultiplier = 1.1f,
            Roughness = 0.2f,
        };

    private static StandardMaterial3D SignMat()
    {
        var m = new StandardMaterial3D
        {
            AlbedoTexture = AssetTextures.SpeedSign(),
            Roughness = 0.55f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        return m;
    }
}
