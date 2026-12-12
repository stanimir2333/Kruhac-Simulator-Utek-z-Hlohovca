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

            Color col = variant switch
            {
                1 => new Color(0.16f, 0.34f, 0.13f),
                2 => new Color(0.30f, 0.38f, 0.14f),
                3 => new Color(0.18f, 0.45f, 0.16f),
                _ => new Color(0.21f, 0.42f, 0.15f),
            };
            col = col.Lightened(rng.RandfRange(-0.06f, 0.10f));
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
                Roughness = 0.9f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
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
            TopRadius = 0.13f,
            BottomRadius = 0.24f,
            Height = 2.6f,
            RadialSegments = 6,
            Rings = 1,
        };
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.AppendFrom(cyl, 0, new Transform3D(Basis.Identity, new Vector3(0, 1.3f, 0)));
        return st.Commit();
    }

    private static ArrayMesh BuildCanopyMesh()
    {
        var s1 = new SphereMesh { Radius = 1.7f, Height = 3.4f, RadialSegments = 8, Rings = 4 };
        var s2 = new SphereMesh { Radius = 1.15f, Height = 2.3f, RadialSegments = 7, Rings = 3 };
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.AppendFrom(s1, 0, new Transform3D(Basis.Identity, new Vector3(0, 3.6f, 0)));
        st.AppendFrom(s2, 0, new Transform3D(Basis.Identity, new Vector3(0.15f, 5.0f, -0.1f)));
        return st.Commit();
    }
}
