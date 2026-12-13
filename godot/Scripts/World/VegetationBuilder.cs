using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Stromy z osmExtra.json cez MultiMeshInstance3D. Kmeň a koruna sú dva
/// instancované draw cally pre celý svet; farba a mierka sú per-instancia.
/// </summary>
public static class VegetationBuilder
{
    private sealed class Occupancy
    {
        private readonly Dictionary<long, List<int>> _cells = new();
        private readonly List<BuildingCollider> _items;
        private const float Cell = 40f;

        public Occupancy(List<BuildingCollider> items)
        {
            _items = items;
            for (int i = 0; i < items.Count; i++)
            {
                var c = items[i];
                int x0 = Mathf.FloorToInt((c.Center.X - c.HalfW - 3) / Cell);
                int x1 = Mathf.FloorToInt((c.Center.X + c.HalfW + 3) / Cell);
                int z0 = Mathf.FloorToInt((c.Center.Y - c.HalfD - 3) / Cell);
                int z1 = Mathf.FloorToInt((c.Center.Y + c.HalfD + 3) / Cell);
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                    {
                        long key = Key(x, z);
                        if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = new List<int>();
                        list.Add(i);
                    }
            }
        }

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        public bool Inside(Vector2 p)
        {
            if (!_cells.TryGetValue(Key(Mathf.FloorToInt(p.X / Cell), Mathf.FloorToInt(p.Y / Cell)), out var list))
                return false;
            foreach (int i in list)
            {
                var c = _items[i];
                Vector2 d = p - c.Center;
                float ca = Mathf.Cos(c.Angle), sa = Mathf.Sin(c.Angle);
                float lx = d.X * ca + d.Y * sa;
                float lz = -d.X * sa + d.Y * ca;
                if (Mathf.Abs(lx) <= c.HalfW + 1.5f && Mathf.Abs(lz) <= c.HalfD + 1.5f) return true;
            }
            return false;
        }
    }

    public static MultiMeshInstance3D Build(HeightField hf, WorldData world, RoutePath route, Node3D parent)
    {
        var occ = new Occupancy(BuildingBuilder.Colliders);
        var transforms = new List<Transform3D>(world.Trees.Count);
        var colors = new List<Color>(world.Trees.Count);

        var rng = new RandomNumberGenerator { Seed = 770031 };
        int skippedBld = 0, skippedWet = 0, skippedRoad = 0;

        void TryTree(Vector2 p, int variant, bool avenue)
        {
            if (occ.Inside(p)) { skippedBld++; return; }
            if (hf.WaterDist2(p.X, p.Y) < 49f) { skippedWet++; return; }
            if (!avenue && route.NearestS(p) < 6f) { skippedRoad++; return; }
            float y = hf.GetHeight(p.X, p.Y);
            if (y < -0.5f) { skippedWet++; return; }
            float sc = variant == 3 ? 1.35f + rng.Randf() * 0.55f : 0.8f + rng.Randf() * 0.5f;
            float rx = 0.85f + rng.Randf() * 0.32f;
            float ry = 0.80f + rng.Randf() * 0.38f;
            float rz = 0.85f + rng.Randf() * 0.32f;
            float rot = rng.Randf() * Mathf.Tau;
            var basis = new Basis(Vector3.Up, rot).Scaled(new Vector3(sc * rx, sc * ry, sc * rz));
            transforms.Add(new Transform3D(basis, new Vector3(p.X, y - 0.25f, p.Y)));

            // Albedo je v lineárnom priestore: 0,42 „zelená“ z webu vyšla ako
            // mätová. Tmavšie hodnoty držia stromy v reálnej zeleni.
            Color col = variant switch
            {
                1 => new Color(0.055f, 0.145f, 0.045f),
                2 => new Color(0.135f, 0.165f, 0.050f),
                3 => new Color(0.060f, 0.190f, 0.055f),
                _ => new Color(0.075f, 0.175f, 0.050f),
            };
            col = col.Lightened(rng.RandfRange(-0.02f, 0.045f));
            colors.Add(col);
        }

        foreach (var p in world.Trees.A) TryTree(p, 0, false);
        foreach (var p in world.Trees.B) TryTree(p, 1, false);
        foreach (var p in world.Trees.C) TryTree(p, 2, false);
        foreach (var p in world.Trees.Ave) TryTree(p, 0, true);
        foreach (var p in world.Trees.T) TryTree(p, 3, false);

        int n = transforms.Count;
        var trunkMesh = BuildTrunkMesh();
        var canopyMesh = BuildCanopyMesh();
        var trunkMm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = trunkMesh,
            InstanceCount = n,
        };
        var canopyMm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = canopyMesh,
            InstanceCount = n,
        };
        for (int i = 0; i < n; i++)
        {
            trunkMm.SetInstanceTransform(i, transforms[i]);
            canopyMm.SetInstanceTransform(i, transforms[i]);
            canopyMm.SetInstanceColor(i, colors[i]);
        }

        var trunkNode = new MultiMeshInstance3D
        {
            Name = "Kmeny",
            Multimesh = trunkMm,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.24f, 0.17f), Roughness = 0.95f },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        var canopyNode = new MultiMeshInstance3D
        {
            Name = "Koruny",
            Multimesh = canopyMm,
            MaterialOverride = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = 0.92f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                // priehľadové presvetlenie listov (fake translucency)
                BacklightEnabled = true,
                Backlight = new Color(0.10f, 0.20f, 0.05f),
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        parent.AddChild(trunkNode);
        parent.AddChild(canopyNode);
        GD.Print($"[vegetácia] {n} stromov inštancovaných · vynechané: budovy {skippedBld}, voda {skippedWet}, trasa {skippedRoad}");
        return canopyNode;
    }

    private static ArrayMesh BuildTrunkMesh()
    {
        var cyl = new CylinderMesh
        {
            TopRadius = 0.11f,
            BottomRadius = 0.27f,
            Height = 2.9f,
            RadialSegments = 7,
            Rings = 2,
        };
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.AppendFrom(cyl, 0, new Transform3D(Basis.Identity, new Vector3(0, 1.45f, 0)));
        // dve konáre, aby koruna nestála na kolmej palici
        var branch = new CylinderMesh
        {
            TopRadius = 0.045f, BottomRadius = 0.09f, Height = 1.5f,
            RadialSegments = 5, Rings = 1,
        };
        st.AppendFrom(branch, 0, new Transform3D(
            new Basis(Vector3.Back, 0.55f), new Vector3(0.42f, 2.55f, 0.10f)));
        st.AppendFrom(branch, 0, new Transform3D(
            new Basis(Vector3.Right, 0.50f), new Vector3(-0.32f, 2.75f, -0.22f)));
        return st.Commit();
    }

    /// <summary>
    /// Koruna: tri prekryté, mierne zdeformované elipsoidy. Sféry z webu
    /// vyzerali ako lízanky; šum na polomere a nižšie odtiene spodku dajú
    /// objem aj bez textúry. Tri laloky = ~280 trojuholníkov na strom.
    /// </summary>
    private static ArrayMesh BuildCanopyMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int baseIdx = 0;
        baseIdx += Blob(st, baseIdx, new Vector3(0f, 3.45f, 0f), new Vector3(1.60f, 1.35f, 1.55f), 1.7f, 1.0f, 10, 7);
        baseIdx += Blob(st, baseIdx, new Vector3(0.85f, 4.30f, 0.30f), new Vector3(1.00f, 0.85f, 0.95f), 4.1f, 1.04f, 7, 5);
        Blob(st, baseIdx, new Vector3(-0.85f, 4.10f, -0.35f), new Vector3(0.95f, 0.80f, 0.90f), 7.3f, 0.94f, 7, 5);
        st.GenerateNormals();
        return st.Commit();
    }

    private static int Blob(SurfaceTool st, int baseIdx, Vector3 center, Vector3 radii, float seed, float shade, int lat, int lon)
    {
        for (int i = 0; i <= lat; i++)
        {
            float theta = Mathf.Pi * i / lat;
            for (int j = 0; j <= lon; j++)
            {
                float phi = Mathf.Tau * j / lon;
                // deterministický šum: žiadne dve vetvy nevyzerajú rovnako
                float n = 1f
                    + 0.16f * Mathf.Sin(phi * 2.7f + seed) * Mathf.Sin(theta * 3.1f + seed * 1.7f)
                    + 0.07f * Mathf.Sin(phi * 5.3f + theta * 4.1f + seed * 2.3f);
                float sx = Mathf.Sin(theta) * Mathf.Cos(phi);
                float sy = Mathf.Cos(theta);
                float sz = Mathf.Sin(theta) * Mathf.Sin(phi);
                var p = center + new Vector3(sx * radii.X * n, sy * radii.Y * n, sz * radii.Z * n);
                // spodok koruny tmavší, vrchol svetlejší
                float k = Mathf.Lerp(0.66f, 1.10f, (sy + 1f) * 0.5f) * shade;
                st.SetColor(new Color(k, k, k));
                st.SetUV(new Vector2(phi / Mathf.Tau, theta / Mathf.Pi));
                st.AddVertex(p);
            }
        }
        for (int i = 0; i < lat; i++)
        {
            for (int j = 0; j < lon; j++)
            {
                int a = baseIdx + i * (lon + 1) + j;
                int b = a + 1;
                int c = a + (lon + 1);
                int d = c + 1;
                st.AddIndex(a); st.AddIndex(c); st.AddIndex(b);
                st.AddIndex(b); st.AddIndex(c); st.AddIndex(d);
            }
        }
        return (lat + 1) * (lon + 1);
    }
}
