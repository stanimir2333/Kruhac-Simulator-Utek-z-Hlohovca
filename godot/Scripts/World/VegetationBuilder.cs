using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Stromy z osmExtra.json cez MultiMeshInstance3D. Dve sady: listnaté (A/B/C/Ave)
/// a ihličnaté (T). Každá sada = kmeň + koruna, teda dokopy 4 inštancované
/// draw cally pre celý svet; farba a mierka sú per-instancia.
/// Ihličnany mali predtým rovnakú guľu ako listnáče — teraz majú vrstvené
/// kužele, listnáče šesť prekrytých lalokov so šumom.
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
        var broad = new List<(Transform3D Xf, Color Col)>(world.Trees.Count);
        var conifer = new List<(Transform3D Xf, Color Col)>(world.Trees.T.Count);

        var rng = new RandomNumberGenerator { Seed = 770031 };
        int skippedBld = 0, skippedWet = 0, skippedRoad = 0;

        bool Place(Vector2 p, bool avenue, float scLo, float scHi, out Transform3D xf)
        {
            xf = default;
            if (occ.Inside(p)) { skippedBld++; return false; }
            if (hf.WaterDist2(p.X, p.Y) < 49f) { skippedWet++; return false; }
            if (!avenue && route.NearestS(p) < 6f) { skippedRoad++; return false; }
            float y = hf.GetHeight(p.X, p.Y);
            if (y < -0.5f) { skippedWet++; return false; }
            float sc = rng.RandfRange(scLo, scHi);
            float rx = 0.85f + rng.Randf() * 0.32f;
            float ry = 0.80f + rng.Randf() * 0.38f;
            float rz = 0.85f + rng.Randf() * 0.32f;
            float rot = rng.Randf() * Mathf.Tau;
            var basis = new Basis(Vector3.Up, rot).Scaled(new Vector3(sc * rx, sc * ry, sc * rz));
            xf = new Transform3D(basis, new Vector3(p.X, y - 0.25f, p.Y));
            return true;
        }

        // ---------- LISTNATÉ ----------
        void Broad(Vector2 p, int variant, bool avenue)
        {
            if (!Place(p, avenue, variant == 3 ? 1.35f : 0.95f, variant == 3 ? 1.90f : 1.32f, out var xf)) return;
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
            broad.Add((xf, col));
        }

        void Conifer(Vector2 p)
        {
            if (!Place(p, false, 1.15f, 1.95f, out var xf)) return;
            var col = new Color(0.045f, 0.115f, 0.052f).Lightened(rng.RandfRange(-0.015f, 0.03f));
            conifer.Add((xf, col));
        }

        foreach (var p in world.Trees.A) Broad(p, 0, false);
        foreach (var p in world.Trees.B) Broad(p, 1, false);
        foreach (var p in world.Trees.C) Broad(p, 2, false);
        foreach (var p in world.Trees.Ave) Broad(p, 0, true);
        foreach (var p in world.Trees.T) Conifer(p);

        var barkMat = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.24f, 0.17f), Roughness = 0.95f };
        var leafMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = AssetTextures.FoliageNoise(),
            Roughness = 0.88f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            // priehľadové presvetlenie listov (fake translucency)
            BacklightEnabled = true,
            Backlight = new Color(0.12f, 0.22f, 0.06f),
        };
        leafMat.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps;

        var broadCanopy = Instances("Koruny", BuildBroadleafCanopy(), broad, leafMat, true);
        var broadTrunk = Instances("Kmeny", BuildTrunkMesh(false), broad, barkMat, false);
        var coniferCanopy = Instances("Smreky", BuildConiferCanopy(), conifer, leafMat, true);
        var coniferTrunk = Instances("SmrekyKmeny", BuildTrunkMesh(true), conifer,
            new StandardMaterial3D { AlbedoColor = new Color(0.26f, 0.19f, 0.14f), Roughness = 0.95f }, false);

        parent.AddChild(broadTrunk);
        parent.AddChild(broadCanopy);
        parent.AddChild(coniferTrunk);
        parent.AddChild(coniferCanopy);
        GD.Print($"[vegetácia] {broad.Count + conifer.Count} stromov ({conifer.Count} ihličnanov) inštancovaných · " +
                 $"vynechané: budovy {skippedBld}, voda {skippedWet}, trasa {skippedRoad}");
        return broadCanopy;
    }

    private static MultiMeshInstance3D Instances(string name, ArrayMesh mesh,
                                                 List<(Transform3D Xf, Color Col)> list,
                                                 Material mat, bool colored)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = colored,
            Mesh = mesh,
            InstanceCount = list.Count,
        };
        for (int i = 0; i < list.Count; i++)
        {
            mm.SetInstanceTransform(i, list[i].Xf);
            if (colored) mm.SetInstanceColor(i, list[i].Col);
        }
        return new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
    }

    /// <summary>
    /// Kmeň s rozšírenou pätou (koreňový nábeh) a plynulým zúžením — dutý
    /// valec z CylinderMesh mal kolmý rez 90° a stromy stáli na palici.
    /// </summary>
    private static ArrayMesh BuildTrunkMesh(bool conifer)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        // (výška, polomer): prvé dva prstence tvoria koreňový rozšírený nábeh
        float[] ys = conifer
            ? new[] { 0f, 0.16f, 0.45f, 1.6f, 2.9f, 4.25f }
            : new[] { 0f, 0.14f, 0.42f, 1.1f, 2.2f, 2.95f };
        float[] rs = conifer
            ? new[] { 0.40f, 0.30f, 0.22f, 0.18f, 0.12f, 0.055f }
            : new[] { 0.52f, 0.38f, 0.28f, 0.21f, 0.15f, 0.10f };
        Tapered(st, ys, rs, conifer ? 12 : 14);
        if (conifer) return st.Commit();

        // tri konáre, aby koruna nestála na kolmej palici
        var branch = new CylinderMesh
        {
            TopRadius = 0.038f, BottomRadius = 0.085f, Height = 1.6f,
            RadialSegments = 6, Rings = 2,
        };
        st.AppendFrom(branch, 0, new Transform3D(new Basis(Vector3.Back, 0.55f), new Vector3(0.42f, 2.55f, 0.10f)));
        st.AppendFrom(branch, 0, new Transform3D(new Basis(Vector3.Right, 0.50f), new Vector3(-0.32f, 2.75f, -0.22f)));
        st.AppendFrom(branch, 0, new Transform3D(new Basis(Vector3.Forward, 0.45f), new Vector3(0.06f, 2.95f, 0.36f)));
        st.AppendFrom(branch, 0, new Transform3D(new Basis(Vector3.Back, 0.62f) * new Basis(Vector3.Right, 0.25f),
            new Vector3(-0.10f, 2.45f, 0.30f)));
        return st.Commit();
    }

    /// <summary>Zvislý kmeň z prstencov (výška, polomer), s vrchnou aj spodnou
    /// pokrievkou. Normály z vinutia, nie z válca, takže nábeh hladko nadväzuje.</summary>
    private static void Tapered(SurfaceTool st, float[] ys, float[] rs, int seg)
    {
        var pos = new Vector3[ys.Length, seg];
        for (int r = 0; r < ys.Length; r++)
            for (int i = 0; i < seg; i++)
            {
                float a = Mathf.Tau * i / seg;
                pos[r, i] = new Vector3(Mathf.Cos(a) * rs[r], ys[r], Mathf.Sin(a) * rs[r]);
            }
        for (int r = 0; r < ys.Length - 1; r++)
            for (int i = 0; i < seg; i++)
            {
                int j = (i + 1) % seg;
                st.AddVertex(pos[r, i]);
                st.AddVertex(pos[r + 1, i]);
                st.AddVertex(pos[r, j]);
                st.AddVertex(pos[r, j]);
                st.AddVertex(pos[r + 1, i]);
                st.AddVertex(pos[r + 1, j]);
            }
        // koreňová pätka (dno) + vrchol
        int last = ys.Length - 1;
        var bottom = new Vector3(0, ys[0], 0);
        var top = new Vector3(0, ys[last], 0);
        for (int i = 0; i < seg; i++)
        {
            int j = (i + 1) % seg;
            st.AddVertex(bottom); st.AddVertex(pos[0, j]); st.AddVertex(pos[0, i]);
            st.AddVertex(top); st.AddVertex(pos[last, i]); st.AddVertex(pos[last, j]);
        }
        st.GenerateNormals();
    }

    /// <summary>
    /// Koruna listnáča: šesť prekrytých, zdeformovaných elipsoidov v rôznych
    /// výškach. Sféry z webu vyzerali ako lízanky; šum na polomere a nižšie
    /// odtiene spodku dajú objem aj bez textúry.
    /// </summary>
    private static ArrayMesh BuildBroadleafCanopy()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int baseIdx = 0;
        baseIdx += Blob(st, baseIdx, new Vector3(0f, 3.35f, 0f), new Vector3(1.72f, 1.28f, 1.62f), 1.7f, 1.00f, 9, 8);
        baseIdx += Blob(st, baseIdx, new Vector3(0.96f, 4.05f, 0.34f), new Vector3(1.02f, 0.86f, 0.96f), 4.1f, 1.05f, 7, 6);
        baseIdx += Blob(st, baseIdx, new Vector3(-0.88f, 3.90f, -0.32f), new Vector3(0.98f, 0.82f, 0.92f), 7.3f, 0.95f, 7, 6);
        baseIdx += Blob(st, baseIdx, new Vector3(0.10f, 4.55f, -0.52f), new Vector3(0.86f, 0.72f, 0.82f), 2.9f, 1.10f, 6, 5);
        baseIdx += Blob(st, baseIdx, new Vector3(-0.34f, 4.22f, 0.86f), new Vector3(0.80f, 0.66f, 0.76f), 5.5f, 1.04f, 6, 5);
        Blob(st, baseIdx, new Vector3(1.20f, 3.55f, -0.58f), new Vector3(0.74f, 0.62f, 0.72f), 8.6f, 0.92f, 6, 5);
        st.GenerateNormals();
        return st.Commit();
    }

    /// <summary>Ihličnan: štyri vrstvy kužeľov s rozstrapkaným obvodom.</summary>
    private static ArrayMesh BuildConiferCanopy()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int idx = 0;
        idx += Tier(st, idx, 2.05f, 2.55f, 1.42f, 1.3f);
        idx += Tier(st, idx, 3.20f, 2.30f, 1.18f, 2.7f);
        idx += Tier(st, idx, 4.25f, 2.05f, 0.92f, 4.1f);
        Tier(st, idx, 5.15f, 1.95f, 0.62f, 5.9f);
        st.GenerateNormals();
        return st.Commit();
    }

    private static int Tier(SurfaceTool st, int baseIdx, float yBase, float h, float rad, float seed)
    {
        const int lat = 3, lon = 10;
        var pos = new Vector3[lat + 1, lon + 1];
        var shade = new float[lat + 1, lon + 1];
        for (int i = 0; i <= lat; i++)
        {
            float t = i / (float)lat;
            float y = yBase + h * t;
            float r = rad * Mathf.Pow(1f - t, 0.85f);
            for (int j = 0; j <= lon; j++)
            {
                float phi = Mathf.Tau * j / lon;
                // rozstrapkanie okraja: hlbšie pri spodku vrstvy
                float jag = 1f + (1f - t) * (0.16f * Mathf.Sin(phi * 5f + seed) + 0.10f * Mathf.Sin(phi * 9f + seed * 2.1f));
                pos[i, j] = new Vector3(Mathf.Cos(phi) * r * jag,
                                        y + (1f - t) * 0.10f * Mathf.Sin(phi * 3f + seed),
                                        Mathf.Sin(phi) * r * jag);
                shade[i, j] = Mathf.Lerp(0.55f, 1.0f, t);
            }
        }
        // neindexovaný zápis (kmeň aj koruna v jednom SurfaceTool nesmú miešať indexy)
        void V(int i, int j)
        {
            float k = shade[i, j];
            st.SetColor(new Color(k, k, k));
            st.SetUV(new Vector2(j / (float)lon, i / (float)lat));
            st.AddVertex(pos[i, j]);
        }
        for (int i = 0; i < lat; i++)
            for (int j = 0; j < lon; j++)
            {
                V(i, j); V(i + 1, j); V(i, j + 1);
                V(i, j + 1); V(i + 1, j); V(i + 1, j + 1);
            }
        _ = baseIdx;
        return 0;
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
