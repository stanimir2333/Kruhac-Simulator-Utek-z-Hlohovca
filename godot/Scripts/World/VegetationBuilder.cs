using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Stromy z osmExtra.json cez MultiMeshInstance3D. Listnaté stromy sú teraz
/// procedurálne vetvené: kmeň s koreňovým nábehom a 3 úrovne rozvetvenia
/// (konáre → vetvičky → výhonky) s náhodným náklonom, koruna z alfa-testovaných
/// listových kvádrov zoskupených na koncoch vetiev. Štyri archetypy (3 listnaté
/// + smrek), každý = 2 inštancované draw cally (kôra + koruna), farba a mierka
/// sú per-instancia. Okolo hráča padajú listy (TreeLeafSystem).
/// </summary>
public static class VegetationBuilder
{
    public static Material SharedLeafMaterial { get; private set; }
    private static Material _needleMaterial;

    /// <summary>Nastaví sneh na listoch stromov a kríkov (0 = leto, 1 = zima).</summary>
    public static void SetSnow(float amount)
    {
        float s = Mathf.Clamp(amount, 0f, 1f);
        if (SharedLeafMaterial is ShaderMaterial lm) lm.SetShaderParameter("snow_amount", s);
        if (_needleMaterial is ShaderMaterial nm) nm.SetShaderParameter("snow_amount", s);
    }

    /// <summary>Jeden archetyp stromu: dva meshe (kôra, koruna) + rozmery koruny.</summary>
    private sealed class Archetype
    {
        public ArrayMesh Bark;
        public ArrayMesh Leaves;
        public float CrownR;   // polomer koruny (pre padajúce listy)
        public float Height;   // výška stromu (pre padajúce listy)
    }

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
        var lists = new List<(Transform3D Xf, Color Col)>[4];
        for (int i = 0; i < 4; i++) lists[i] = new List<(Transform3D, Color)>();
        // polohy listnatých stromov pre padajúce listy (pos, polomer koruny, výška koruny)
        var spots = new List<(Vector3 Pos, float R, float Top)>();

        var broadArch = new[]
        {
            BuildBroadleaf(1101, 2.5f),  // dub: mohutný kmeň, široká koruna
            BuildBroadleaf(2202, 2.0f),  // buk: nižší, rozložitý
            BuildBroadleaf(3303, 3.1f),  // lipa (avenúry): vyšší kmeň
        };
        var coniferArch = BuildConifer(4404);

        var rng = new RandomNumberGenerator { Seed = 770031 };
        int skippedBld = 0, skippedWet = 0, skippedRoad = 0;

        bool Place(Vector2 p, bool avenue, float scLo, float scHi, out Transform3D xf, out float sc)
        {
            xf = default;
            sc = 0f;
            if (occ.Inside(p)) { skippedBld++; return false; }
            if (hf.WaterDist2(p.X, p.Y) < 49f) { skippedWet++; return false; }
            if (!avenue && route.NearestS(p) < 6f) { skippedRoad++; return false; }
            float y = hf.GetHeight(p.X, p.Y);
            if (y < -0.5f) { skippedWet++; return false; }
            sc = rng.RandfRange(scLo, scHi);
            float rx = 0.85f + rng.Randf() * 0.32f;
            float ry = 0.80f + rng.Randf() * 0.38f;
            float rz = 0.85f + rng.Randf() * 0.32f;
            float rot = rng.Randf() * Mathf.Tau;
            var basis = new Basis(Vector3.Up, rot);
            // mierny náklon celého stromu — žiadne dva stromy nestoja rovnako
            var tiltAxis = new Vector3(rng.RandfRange(-1f, 1f), 0f, rng.RandfRange(-1f, 1f));
            if (tiltAxis.LengthSquared() > 0.001f)
                basis = new Basis(tiltAxis.Normalized(), rng.RandfRange(0f, 0.07f)) * basis;
            basis = basis.Scaled(new Vector3(sc * rx, sc * ry, sc * rz));
            xf = new Transform3D(basis, new Vector3(p.X, y - 0.25f, p.Y));
            return true;
        }

        // ---------- LISTNATÉ ----------
        void Broad(Vector2 p, int variant, bool avenue)
        {
            int archIdx = variant == 3 ? 2 : variant;
            if (!Place(p, avenue, variant == 3 ? 1.35f : 0.95f, variant == 3 ? 1.90f : 1.32f, out var xf, out float sc)) return;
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
            lists[archIdx].Add((xf, col));
            // padajúce listy: poloha pri zemi + rozmery koruny archetypu
            var arch = broadArch[archIdx];
            spots.Add((new Vector3(p.X, hf.GetHeight(p.X, p.Y), p.Y), arch.CrownR * sc, arch.Height * sc + 0.25f));
        }

        void Conifer(Vector2 p)
        {
            if (!Place(p, false, 1.15f, 1.95f, out var xf, out _)) return;
            var col = new Color(0.045f, 0.115f, 0.052f).Lightened(rng.RandfRange(-0.015f, 0.03f));
            lists[3].Add((xf, col));
        }

        foreach (var p in world.Trees.A) Broad(p, 0, false);
        foreach (var p in world.Trees.B) Broad(p, 1, false);
        foreach (var p in world.Trees.C) Broad(p, 2, false);
        foreach (var p in world.Trees.Ave) Broad(p, 0, true);
        foreach (var p in world.Trees.T) Conifer(p);

        // ---------- materiály ----------
        // kôra: procedurálna textúra brázd + normálová mapa (Sobel) — plochý
        // hnedý kmeň bol pri chodníku prvý, čo prezradil procedurálny svet
        var barkTex = AssetTextures.Bark(256, 61);
        var barkNrm = AssetTextures.NormalFromAlbedo(barkTex, 2.4f);
        StandardMaterial3D BarkMat(Color tint) => new()
        {
            AlbedoColor = tint,
            AlbedoTexture = barkTex,
            NormalEnabled = barkNrm != null,
            NormalTexture = barkNrm,
            NormalScale = 1.15f,
            Roughness = 0.95f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        // kôra mierne odtieňovaná per archetyp (dub svetlejší, lipa šedšia)
        var barkMats = new StandardMaterial3D[]
        {
            BarkMat(new Color(0.46f, 0.35f, 0.24f)),
            BarkMat(new Color(0.40f, 0.30f, 0.22f)),
            BarkMat(new Color(0.44f, 0.36f, 0.29f)),
        };
        var coniferBarkMat = BarkMat(new Color(0.36f, 0.26f, 0.20f));
        var leafMat = FoliageMaterial(LeafCardTexture());
        var needleMat = FoliageMaterial(NeedleCardTexture());
        SharedLeafMaterial = leafMat;
        _needleMaterial = needleMat;

        MultiMeshInstance3D first = null;
        for (int a = 0; a < 3; a++)
        {
            if (lists[a].Count == 0) continue;
            Instances(parent, $"Kmeny{a}", broadArch[a].Bark, lists[a], barkMats[a], false);
            var koruny = Instances(parent, $"Koruny{a}", broadArch[a].Leaves, lists[a], leafMat, true);
            first ??= koruny;
        }
        Instances(parent, "SmrekyKmeny", coniferArch.Bark, lists[3], coniferBarkMat, false);
        Instances(parent, "Smreky", coniferArch.Leaves, lists[3], needleMat, true);

        // ---------- padajúce listy okolo hráča ----------
        var leafFx = new TreeLeafSystem();
        leafFx.Init(hf, spots, leafMat);
        parent.AddChild(leafFx);

        GD.Print($"[vegetácia] {lists[0].Count + lists[1].Count + lists[2].Count + lists[3].Count} stromov " +
                 $"({lists[3].Count} ihličnanov, 4 archetypy) inštancovaných · " +
                 $"vynechané: budovy {skippedBld}, voda {skippedWet}, trasa {skippedRoad}");
        return first;
    }

    /// <summary>Stromy po bunkách 300 m (WorldCulling): jeden MultiMesh na bunku
    /// s originom v jej strede a lokálnymi transformmi inštancií, inak by jediný
    /// celosvetový MultiMesh posielal do renderu všetkých ~7 800 stromov vždy.</summary>
    private static MultiMeshInstance3D Instances(Node3D parent, string name, ArrayMesh mesh,
                                                 List<(Transform3D Xf, Color Col)> list,
                                                 Material mat, bool colored)
    {
        var cells = new Dictionary<long, (Vector3 Center, List<(Transform3D Xf, Color Col)> Items)>();
        foreach (var item in list)
        {
            var o = item.Xf.Origin;
            int cx = Mathf.FloorToInt(o.X / ChunkBatch.Cell);
            int cz = Mathf.FloorToInt(o.Z / ChunkBatch.Cell);
            long key = ((long)cx << 32) ^ (uint)cz;
            if (!cells.TryGetValue(key, out var cell))
            {
                cell = (new Vector3((cx + 0.5f) * ChunkBatch.Cell, 0f, (cz + 0.5f) * ChunkBatch.Cell),
                        new List<(Transform3D, Color)>());
                cells[key] = cell;
            }
            cell.Items.Add(item);
        }

        MultiMeshInstance3D first = null;
        foreach (var kv in cells)
        {
            var center = kv.Value.Center;
            var items = kv.Value.Items;
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = colored,
                Mesh = mesh,
                InstanceCount = items.Count,
            };
            for (int i = 0; i < items.Count; i++)
            {
                var xf = items[i].Xf;
                mm.SetInstanceTransform(i, new Transform3D(xf.Basis, xf.Origin - center));
                if (colored) mm.SetInstanceColor(i, items[i].Col);
            }
            var mmi = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                Position = center,
                // lokálna AABB bunky: frustum culling bez tohoto berie celý svet
                CustomAabb = new Aabb(new Vector3(-160f, -5f, -160f), new Vector3(320f, 45f, 320f)),
            };
            parent.AddChild(mmi);
            WorldCulling.Register(mmi);
            first ??= mmi;
        }
        return first;
    }

    // ---------- PROCEDURÁLNA KORUNA ----------

    /// <summary>Listnatý archetyp: kmeň s koreňovým nábehom + rekurzívne
    /// vetvenie (3 úrovne) a listové klastríky na koncoch vetiev.</summary>
    private static Archetype BuildBroadleaf(int seed, float trunkTop)
    {
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        var bark = new SurfaceTool();
        bark.Begin(Mesh.PrimitiveType.Triangles);
        var leaf = new SurfaceTool();
        leaf.Begin(Mesh.PrimitiveType.Triangles);

        // kmeň: koreňová pätka, plynulé zúženie po trunkTop
        float[] ys = { 0f, 0.15f, 0.5f, trunkTop * 0.6f, trunkTop };
        float[] rs = { 0.34f, 0.26f, 0.21f, 0.18f, 0.15f };
        Tapered(bark, ys, rs, 8);

        // hlavné rozvetvenie z vrcholu kmeňa, mierne naklonené
        var dir = new Vector3(rng.RandfRange(-0.25f, 0.25f), 1f, rng.RandfRange(-0.25f, 0.25f)).Normalized();
        Grow(bark, leaf, new Vector3(0f, trunkTop, 0f), dir, 1.7f, 0.14f, 3, rng);

        bark.GenerateNormals();
        leaf.GenerateNormals();
        // tangenty pre normálovú mapu kôry (UV aj normály sú nastavené)
        bark.GenerateTangents();
        return new Archetype
        {
            Bark = bark.Commit(),
            Leaves = leaf.Commit(),
            CrownR = 2.3f,
            Height = trunkTop + 4.6f,
        };
    }

    /// <summary>Rekurzívny konár: segment kôry + pri depth 0 listový klastrík.
    /// Každá úroveň sa rozdvojí až trojí s náhodným sklonom a dĺžkou.</summary>
    private static void Grow(SurfaceTool bark, SurfaceTool leaf, Vector3 start, Vector3 dir,
                             float len, float rad, int depth, RandomNumberGenerator rng)
    {
        var end = start + dir * len;
        Segment(bark, start, dir, len, rad, rad * 0.62f, depth >= 2 ? 5 : depth == 1 ? 4 : 3, rng);
        if (depth <= 0)
        {
            LeafCluster(leaf, end + dir * 0.2f, 0.55f + rad * 2.5f, rng);
            return;
        }
        int forks = depth == 3 ? 2 : (rng.Randf() < 0.30f ? 3 : 2);
        for (int f = 0; f < forks; f++)
        {
            // konáre sa rozchádzajú do šírky, vetvičky mieria aj hore (fototropizmus)
            float spread = depth >= 2 ? rng.RandfRange(0.55f, 0.95f) : rng.RandfRange(0.40f, 0.75f);
            var d = ForkDir(dir, spread, rng);
            d = (d + Vector3.Up * 0.22f).Normalized();
            Grow(bark, leaf, end - dir * len * 0.08f, d,
                 len * rng.RandfRange(0.62f, 0.78f), rad * 0.58f, depth - 1, rng);
        }
        // časť vetvičiek dostane klastrík aj na polovičke — koruna nie je dutá
        if (depth == 1 && rng.Randf() < 0.55f)
            LeafCluster(leaf, end, 0.45f, rng);
    }

    /// <summary>Zmení smer konára: náhodný rolovací uhol okolo osi + sklon.</summary>
    private static Vector3 ForkDir(Vector3 dir, float ang, RandomNumberGenerator rng)
    {
        Vector3 a = Mathf.Abs(dir.Y) < 0.9f ? Vector3.Up : Vector3.Right;
        Vector3 perp = dir.Cross(a).Normalized();
        Vector3 rolled = new Basis(dir, rng.Randf() * Mathf.Tau) * perp;
        return (new Basis(rolled, ang) * dir).Normalized();
    }

    /// <summary>Zúžený valec pozdĺž ľubovoľnej osi (3 prstence, stredný chveje sa).</summary>
    private static void Segment(SurfaceTool st, Vector3 start, Vector3 dir, float len,
                                float r0, float r1, int seg, RandomNumberGenerator rng)
    {
        var up = dir.Normalized();
        Vector3 a = Mathf.Abs(up.Y) < 0.9f ? Vector3.Up : Vector3.Right;
        var u = up.Cross(a).Normalized();
        var v = up.Cross(u);
        // dva prstence (vstup a výstup) — stredový prstenec zdvíhal počet
        // trojuholníkov na dvojnásobok a pri korune nebol vidno
        var ring = new Vector3[2, seg];
        for (int r = 0; r < 2; r++)
        {
            float rad = Mathf.Lerp(r0, r1, r);
            var c = start + up * (len * r);
            for (int i = 0; i < seg; i++)
            {
                float ang = Mathf.Tau * i / seg;
                ring[r, i] = c + (u * Mathf.Cos(ang) + v * Mathf.Sin(ang)) * rad;
            }
        }
        // UV pre textúru kôry: U 2× okolo obvodu, V po dĺžke konára
        float v1 = len * 1.1f;
        void V(Vector3 p, float u, float v)
        {
            st.SetUV(new Vector2(u, v));
            st.AddVertex(p);
        }
        for (int i = 0; i < seg; i++)
        {
            int j = (i + 1) % seg;
            float u0 = i / (float)seg * 2f, u1 = (i + 1) / (float)seg * 2f;
            V(ring[0, i], u0, 0f);
            V(ring[1, i], u0, v1);
            V(ring[0, j], u1, 0f);
            V(ring[0, j], u1, 0f);
            V(ring[1, i], u0, v1);
            V(ring[1, j], u1, v1);
        }
    }

    /// <summary>Klastrík listov: 8–12 náhodne natočených kvádrov s alfa textúrou
    /// v guľovom oblaku; šum jasu dodáva variáciu odtieňov zelené.</summary>
    private static void LeafCluster(SurfaceTool st, Vector3 center, float radius, RandomNumberGenerator rng)
    {
        int n = 6 + (int)(rng.Randf() * 4f);
        for (int q = 0; q < n; q++)
        {
            var off = new Vector3(rng.RandfRange(-1f, 1f), rng.RandfRange(-0.7f, 0.7f), rng.RandfRange(-1f, 1f)) * radius;
            float s = rng.RandfRange(0.36f, 0.64f);
            var ax = new Vector3(rng.RandfRange(-1f, 1f), rng.RandfRange(-1f, 1f), rng.RandfRange(-1f, 1f));
            if (ax.LengthSquared() < 0.001f) ax = Vector3.Right;
            ax = ax.Normalized();
            Vector3 a = Mathf.Abs(ax.Y) < 0.9f ? Vector3.Up : Vector3.Right;
            var bx = ax.Cross(a).Normalized();
            var by = ax.Cross(bx);
            float k = rng.RandfRange(0.78f, 1.12f);
            st.SetColor(new Color(k, k, k));
            var c = center + off;
            st.SetUV(new Vector2(0, 0)); st.AddVertex(c - bx * s - by * s);
            st.SetUV(new Vector2(1, 0)); st.AddVertex(c + bx * s - by * s);
            st.SetUV(new Vector2(1, 1)); st.AddVertex(c + bx * s + by * s);
            st.SetUV(new Vector2(0, 0)); st.AddVertex(c - bx * s - by * s);
            st.SetUV(new Vector2(1, 1)); st.AddVertex(c + bx * s + by * s);
            st.SetUV(new Vector2(0, 1)); st.AddVertex(c - bx * s + by * s);
        }
    }

    /// <summary>Ihličnan: kmeň s koreňovým nábehom, prasleny krátkych previsnutých
    /// konárov a štyri vrstvy kužeľov s rozstrapkaným obvodom (ihličie).</summary>
    private static Archetype BuildConifer(int seed)
    {
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        var bark = new SurfaceTool();
        bark.Begin(Mesh.PrimitiveType.Triangles);
        Tapered(bark, new[] { 0f, 0.16f, 0.45f, 1.6f, 2.9f, 4.25f },
                new[] { 0.40f, 0.30f, 0.22f, 0.18f, 0.12f, 0.055f }, 7);

        // prasleny konárov — smrek nemá holú palicu
        for (int w = 0; w < 4; w++)
        {
            float y = 1.5f + w * 0.85f;
            int nb = 3 + (w % 2);
            for (int b = 0; b < nb; b++)
            {
                float ang = Mathf.Tau * b / nb + w * 0.7f;
                var d = new Vector3(Mathf.Cos(ang), -0.30f - w * 0.03f, Mathf.Sin(ang)).Normalized();
                Segment(bark, new Vector3(0f, y, 0f) + d * 0.1f, d, 1.15f - w * 0.18f, 0.05f, 0.018f, 4, rng);
            }
        }

        var leaf = new SurfaceTool();
        leaf.Begin(Mesh.PrimitiveType.Triangles);
        Tier(leaf, 2.05f, 2.55f, 1.42f, 1.3f);
        Tier(leaf, 3.20f, 2.30f, 1.18f, 2.7f);
        Tier(leaf, 4.25f, 2.05f, 0.92f, 4.1f);
        Tier(leaf, 5.15f, 1.95f, 0.62f, 5.9f);
        bark.GenerateNormals();
        leaf.GenerateNormals();
        bark.GenerateTangents();
        return new Archetype { Bark = bark.Commit(), Leaves = leaf.Commit(), CrownR = 1.6f, Height = 7.9f };
    }

    /// <summary>Materiál listov: shader foliage.gdshader — alfa-scizor textúra,
    /// per-instancia zelená × per-vertex tieňovanie, falošná translucencia
    /// zozadu (Backlight) a vietor vo vertex shadere. Bez shadera (chýba súbor)
    /// padá na StandardMaterial3D, aby stromy nikdy nezmizli.</summary>
    private static Material FoliageMaterial(Texture2D tex)
    {
        var shader = GD.Load<Shader>("res://Shaders/foliage.gdshader");
        if (shader != null)
        {
            var sm = new ShaderMaterial { Shader = shader };
            sm.SetShaderParameter("leaf_tex", tex);
            sm.SetShaderParameter("backlight_color", new Vector3(0.10f, 0.19f, 0.05f));
            sm.SetShaderParameter("wind_strength", 1.0f);
            sm.SetShaderParameter("alpha_scissor", 0.26f);
            return sm;
        }
        return new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = tex,
            Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
            AlphaScissorThreshold = 0.5f,
            Roughness = 0.9f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            BacklightEnabled = true,
            Backlight = new Color(0.12f, 0.22f, 0.06f),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        };
    }

    /// <summary>128×128 procedurálna textúra listovej karty: 54 prekrývajúcich
    /// sa listov s tmavou žilou. Hustejšie pokrytie zabraňuje strate koruny
    /// v mipmapách na vzdialených stromoch (predtým ostávali holé konáre).</summary>
    private static Texture2D LeafCardTexture()
    {
        int size = 128;
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        img.Fill(new Color(0f, 0f, 0f, 0f));
        var rng = new RandomNumberGenerator { Seed = 4477 };
        for (int i = 0; i < 54; i++)
        {
            float cx = rng.RandfRange(0.16f, 0.84f) * size;
            float cy = rng.RandfRange(0.16f, 0.84f) * size;
            float rw = rng.RandfRange(14f, 26f);
            float rh = rw * rng.RandfRange(0.46f, 0.72f);
            float ang = rng.Randf() * Mathf.Tau, ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
            float g = rng.RandfRange(0.76f, 1.0f);
            var col = new Color(0.84f * g, 0.94f * g, 0.66f * g, 1f);
            var vein = new Color(0.60f * g, 0.72f * g, 0.44f * g, 1f);
            int rad = (int)Mathf.Ceil(rw);
            for (int y = Mathf.Max(0, (int)cy - rad); y < Mathf.Min(size, (int)cy + rad); y++)
                for (int x = Mathf.Max(0, (int)cx - rad); x < Mathf.Min(size, (int)cx + rad); x++)
                {
                    float dx = x - cx, dy = y - cy;
                    float u = (dx * ca + dy * sa) / rw, v = (-dx * sa + dy * ca) / rh;
                    float d = u * u + v * v;
                    if (d <= 1f)
                        img.SetPixel(x, y, Mathf.Abs(v) < 0.10f * (1f - d * 0.8f) ? vein : col);
                }
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>64×64 textúra ihličia (smrek): husté tenké ihlice na priehľadnom
    /// pozadí, dlaždicová (repeat) — vrstvy kužeľa sú mapované viacnásobne.</summary>
    private static Texture2D NeedleCardTexture()
    {
        int size = 64;
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        img.Fill(new Color(0f, 0f, 0f, 0f));
        var rng = new RandomNumberGenerator { Seed = 8821 };
        for (int i = 0; i < 180; i++)
        {
            float cx = rng.RandfRange(0f, size);
            float cy = rng.RandfRange(0f, size);
            float ang = rng.RandfRange(-0.7f, 0.7f) - Mathf.Pi * 0.5f;
            float len = rng.RandfRange(8f, 15f);
            float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang);
            float g = rng.RandfRange(0.76f, 1.0f);
            var col = new Color(0.80f * g, 0.92f * g, 0.66f * g, 1f);
            for (int s = 0; s < (int)len; s++)
            {
                int ix = Mathf.RoundToInt(cx + dx * s) & (size - 1);
                int iy = Mathf.RoundToInt(cy + dy * s) & (size - 1);
                img.SetPixel(ix, iy, col);
                img.SetPixel((ix + 1) & (size - 1), iy, col);
                img.SetPixel(ix, (iy + 1) & (size - 1), col);
            }
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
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
        void V(Vector3 p, float u, float v)
        {
            st.SetUV(new Vector2(u, v));
            st.AddVertex(p);
        }
        for (int r = 0; r < ys.Length - 1; r++)
            for (int i = 0; i < seg; i++)
            {
                int j = (i + 1) % seg;
                float u0 = i / (float)seg * 2f, u1 = (i + 1) / (float)seg * 2f;
                float v0 = ys[r] * 0.9f, v1 = ys[r + 1] * 0.9f;
                V(pos[r, i], u0, v0);
                V(pos[r + 1, i], u0, v1);
                V(pos[r, j], u1, v0);
                V(pos[r, j], u1, v0);
                V(pos[r + 1, i], u0, v1);
                V(pos[r + 1, j], u1, v1);
            }
        // koreňová pätka (dno) + vrchol
        int last = ys.Length - 1;
        var bottom = new Vector3(0, ys[0], 0);
        var top = new Vector3(0, ys[last], 0);
        for (int i = 0; i < seg; i++)
        {
            int j = (i + 1) % seg;
            V(bottom, 0.5f, 0.5f); V(pos[0, j], 0.5f, 0.5f); V(pos[0, i], 0.5f, 0.5f);
            V(top, 0.5f, 0.5f); V(pos[last, i], 0.5f, 0.5f); V(pos[last, j], 0.5f, 0.5f);
        }
    }

    /// <summary>Ihličnanová vrstva: kužeľ s rozstrapkaným obvodom a tieňovaním.</summary>
    private static void Tier(SurfaceTool st, float yBase, float h, float rad, float seed)
    {
        const int lat = 2, lon = 7;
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
        void V(int i, int j)
        {
            float k = shade[i, j];
            st.SetColor(new Color(k, k, k));
            // dlaždicové UV (ihličie je repeat textúra po celej vrstve)
            st.SetUV(new Vector2(j / (float)lon * 4f, i / (float)lat * 3f));
            st.AddVertex(pos[i, j]);
        }
        for (int i = 0; i < lat; i++)
            for (int j = 0; j < lon; j++)
            {
                V(i, j); V(i + 1, j); V(i, j + 1);
                V(i, j + 1); V(i + 1, j); V(i + 1, j + 1);
            }
    }
}
