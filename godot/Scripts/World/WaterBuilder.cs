using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Hladina Váhu a potokov: pás pozdĺž orezaných OSM vodných línií, výška
/// hladiny vždy 1,5 m nad dnom vlastného koryta. ShaderMaterial s vlnkami,
/// Fresnelovým odrazom a depth fade.
/// </summary>
public static class WaterBuilder
{
    public static MeshInstance3D Build(HeightField hf, OsmMap map, Node3D parent)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int strips = 0;
        int quads = 0;

        foreach (var line in map.Water)
        {
            if (line.Points.Count < 2) continue;
            bool big = line.Width >= 10;
            var pts = HeightField.ResampleLine(line.Points, big ? 12f : 9f);
            if (pts.Count < 2) continue;
            float halfW = big ? line.Width * 0.5f : Mathf.Max(2.5f, line.Width * 0.35f + 1.5f);

            var left = new Vector3[pts.Count];
            var right = new Vector3[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 a = pts[Math.Max(0, i - 1)];
                Vector2 b = pts[Math.Min(pts.Count - 1, i + 1)];
                Vector2 t = (b - a).Normalized();
                Vector2 n = new(-t.Y, t.X);
                Vector2 p = pts[i];
                float y = hf.RiverWaterY(p.X, p.Y) + 0.08f;
                left[i] = new Vector3(p.X + n.X * halfW, y, p.Y + n.Y * halfW);
                right[i] = new Vector3(p.X - n.X * halfW, y, p.Y - n.Y * halfW);
            }
            float dist = 0;
            for (int i = 1; i < pts.Count; i++)
            {
                float seg = pts[i].DistanceTo(pts[i - 1]);
                float v0 = dist / 18f, v1 = (dist + seg) / 18f;
                Quad(st, left[i - 1], right[i - 1], right[i], left[i], v0, v1);
                quads++;
                dist += seg;
            }
            strips++;
        }

        if (quads == 0) return null;
        var mesh = st.Commit();
        var mi = new MeshInstance3D
        {
            Name = "Váh",
            Mesh = mesh,
            MaterialOverride = BuildMaterial(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(mi);
        GD.Print($"[voda] {strips} pásov hladiny");
        return mi;
    }

    private static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float v0, float v1)
    {
        var n = Vector3.Up;
        Vert(st, a, n, new Vector2(0, v0));
        Vert(st, b, n, new Vector2(1, v0));
        Vert(st, c, n, new Vector2(1, v1));
        Vert(st, a, n, new Vector2(0, v0));
        Vert(st, c, n, new Vector2(1, v1));
        Vert(st, d, n, new Vector2(0, v1));
    }

    private static void Vert(SurfaceTool st, Vector3 p, Vector3 n, Vector2 uv)
    {
        st.SetNormal(n);
        st.SetUV(uv);
        st.AddVertex(p);
    }

    private static ShaderMaterial BuildMaterial()
    {
        var shader = GD.Load<Shader>("res://Shaders/water.gdshader");
        var mat = new ShaderMaterial { Shader = shader };
        mat.SetShaderParameter("ripple_tex", AssetTextures.LoadTexture("res://Data/terrain/terrain_normal.jpg") ?? AssetTextures.White());
        return mat;
    }
}
