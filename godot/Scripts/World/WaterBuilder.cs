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
        var batch = new ChunkBatch();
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
                batch.QuadN(left[i - 1], right[i - 1], right[i], left[i], Vector3.Up, 0f, 1f, v0, v1);
                quads++;
                dist += seg;
            }
            strips++;
        }

        if (quads == 0) return null;
        // jeden zdieľaný materiál pre všetky chunky; prvý uzol slúži SkyEnvironment
        var first = batch.CommitAll(parent, "Váh", BuildMaterial());
        GD.Print($"[voda] {strips} pásov hladiny");
        return first;
    }

    private static ShaderMaterial _waterMat;

    /// <summary>Synchronizuje farbu oblohy a slnka do odrazov a lesku vodnej hladiny.</summary>
    public static void SetSunInfo(Vector3 sunDir, Color sunColor, float sunEnergy, Color skyTint)
    {
        if (_waterMat == null) return;
        _waterMat.SetShaderParameter("sun_dir", sunDir);
        _waterMat.SetShaderParameter("sun_color", sunColor);
        _waterMat.SetShaderParameter("sun_energy", sunEnergy);
        _waterMat.SetShaderParameter("sky_tint", skyTint);
    }

    /// <summary>Dážď: na hladine pribudnú drobné krúžky a mierne vzrastie drsnosť.</summary>
    public static void SetRain(bool on)
    {
        if (_waterMat == null) return;
        _waterMat.SetShaderParameter("rain", on ? 1f : 0f);
    }

    private static ShaderMaterial BuildMaterial()
    {
        var shader = GD.Load<Shader>("res://Shaders/water.gdshader");
        var mat = new ShaderMaterial { Shader = shader };
        mat.SetShaderParameter("ripple_tex", AssetTextures.LoadTexture("res://Data/terrain/terrain_normal.jpg") ?? AssetTextures.White());
        _waterMat = mat;
        return mat;
    }
}
