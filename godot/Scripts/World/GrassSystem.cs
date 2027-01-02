using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Prírodné detaily sveta:
/// 1) Dynamický prstenec hustej 3D trávy okolo kamery (MultiMesh, bez popovania,
///    škáluje sa podľa GameConfig.GraphicsQuality, nulové tieňové passy).
/// 2) Lúčne kvety (púpavy, margarétky, levanduľa/maky) v zhlukoch.
/// 3) Listnaté kríky pri brehoch Váhu, stromoch, parkoch a na svahu zámku
///    (používajú foliage.gdshader → vietor + sneh).
/// 4) Kamene/balvany pri rieke a na strmých svahoch.
/// </summary>
public static class GrassSystem
{
    private const float MaskCell = 3.0f;
    private static byte[] _mask;
    private static int _mw, _mh;
    private static float _x0, _z0;

    private static HeightField _hf;
    private static ShaderMaterial _grassMat;
    private static ShaderMaterial _flowerMat;
    private static MultiMesh _grassMm;
    private static MultiMeshInstance3D _grassMmi;
    private static int _grassCap;
    private static int _lastGridX = int.MinValue;
    private static int _lastGridZ = int.MinValue;
    private static float _appliedRadius = -1f;
    private static float _appliedQ = -1f;
    private static float _appliedSnow = 0f;
    private static float _appliedWet = 0f;

    private static readonly Color[] FlowerPalette =
    {
        new(0.95f, 0.80f, 0.16f), // púpava
        new(0.94f, 0.94f, 0.88f), // margarétka
        new(0.68f, 0.56f, 0.88f), // lúčny zvonček / levanduľa
        new(0.86f, 0.24f, 0.20f), // vlčí mak
        new(0.96f, 0.90f, 0.42f), // iskerník
    };

    public static void Build(HeightField hf, OsmMap map, RoutePath route, Node3D parent)
    {
        _hf = hf;
        _lastGridX = int.MinValue;
        _lastGridZ = int.MinValue;
        _appliedRadius = -1f;
        _appliedQ = -1f;

        BuildMask(hf, map, route);

        var grassShader = GD.Load<Shader>("res://Shaders/grass.gdshader");
        _grassMat = new ShaderMaterial { Shader = grassShader };
        _grassMat.SetShaderParameter("grass_tex", GrassCardTexture());
        _grassMat.SetShaderParameter("use_texture", true);
        _grassMat.SetShaderParameter("alpha_scissor", 0.25f);
        _grassMat.SetShaderParameter("blade_height", 0.48f);
        _grassMat.SetShaderParameter("wind_strength", 1.0f);
        _grassMat.SetShaderParameter("snow_amount", _appliedSnow);
        _grassMat.SetShaderParameter("wetness", _appliedWet);

        _flowerMat = new ShaderMaterial { Shader = grassShader };
        _flowerMat.SetShaderParameter("use_texture", false);
        _flowerMat.SetShaderParameter("blade_height", 0.42f);
        _flowerMat.SetShaderParameter("wind_strength", 0.85f);
        _flowerMat.SetShaderParameter("snow_amount", _appliedSnow);
        _flowerMat.SetShaderParameter("wetness", _appliedWet);

        // ---------- dynamický prstenec 3D trávy okolo kamery ----------
        _grassCap = 12000;
        var grassMesh = BuildGrassTuftMesh();
        _grassMm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = grassMesh,
            InstanceCount = _grassCap,
            VisibleInstanceCount = 0,
        };
        _grassMmi = new MultiMeshInstance3D
        {
            Name = "TrávaStreaming",
            Multimesh = _grassMm,
            MaterialOverride = _grassMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-120f, -20f, -120f), new Vector3(240f, 40f, 240f)),
        };
        parent.AddChild(_grassMmi);

        // ---------- statické lúčne kvety, kríky a kamene (chunkované 300 m) ----------
        int flowerCount = BuildFlowers(hf, parent);
        int bushCount = BuildBushes(hf, parent);
        int rockCount = BuildRocks(hf, parent);

        GD.Print($"[príroda] tráva max {_grassCap} · kvety {flowerCount} · kríky {bushCount} · kamene {rockCount}");
    }

    /// <summary>Aktualizuje prstenec trávy okolo kamery (volá Main v _Process).</summary>
    public static void Update(Vector3 camPos, float quality)
    {
        if (_hf == null || _grassMm == null || _grassMmi == null) return;
        quality = Mathf.Clamp(quality, 0f, 1f);

        // Na najslabších mobiloch (q < 0.12) trávu úplne skryjeme
        if (quality < 0.12f)
        {
            _grassMmi.Visible = false;
            return;
        }
        _grassMmi.Visible = true;

        float radius = Mathf.Lerp(26f, 64f, quality);
        float step = Mathf.Lerp(1.85f, 1.05f, quality);
        float fadeStart = radius * 0.62f;

        _grassMat?.SetShaderParameter("focus_pos", camPos);
        _grassMat?.SetShaderParameter("fade_start", fadeStart);
        _grassMat?.SetShaderParameter("fade_end", radius);

        // len keď sa hráč/kamera pohne o >= 4 m (alebo zmení kvalita), obnovíme bunky
        int cellX = Mathf.FloorToInt(camPos.X / 4.0f);
        int cellZ = Mathf.FloorToInt(camPos.Z / 4.0f);
        bool qChanged = Mathf.Abs(quality - _appliedQ) > 0.08f;
        if (cellX == _lastGridX && cellZ == _lastGridZ && !qChanged && _appliedRadius > 0f)
            return;

        _lastGridX = cellX;
        _lastGridZ = cellZ;
        _appliedQ = quality;
        _appliedRadius = radius;

        // origin uzla sleduje kameru, lokálne transformy sú relatívne k stredu
        var origin = new Vector3(camPos.X, 0f, camPos.Z);
        _grassMmi.Position = origin;
        _grassMmi.CustomAabb = new Aabb(new Vector3(-radius - 8f, -120f, -radius - 8f),
                                        new Vector3((radius + 8f) * 2f, 260f, (radius + 8f) * 2f));

        int gx0 = Mathf.FloorToInt((camPos.X - radius) / step);
        int gx1 = Mathf.CeilToInt((camPos.X + radius) / step);
        int gz0 = Mathf.FloorToInt((camPos.Z - radius) / step);
        int gz1 = Mathf.CeilToInt((camPos.Z + radius) / step);
        float r2 = radius * radius;
        int written = 0;

        for (int gz = gz0; gz <= gz1 && written < _grassCap; gz++)
        {
            for (int gx = gx0; gx <= gx1 && written < _grassCap; gx++)
            {
                uint h = Hash(gx, gz);
                // organické zhlukovité rozmiestnenie (žiadna rovnomerná mriežka)
                float clumping = Mathf.Sin(gx * 0.23f + gz * 0.19f) * Mathf.Cos(gx * 0.17f - gz * 0.29f);
                float skipProb = clumping > 0.25f ? 0.08f : (clumping > -0.2f ? 0.30f : 0.62f);
                if ((h & 0xFF) / 255f < skipProb) continue;

                float jx = (((h >> 4) & 0xFF) / 255f - 0.5f) * step * 1.15f;
                float jz = (((h >> 12) & 0xFF) / 255f - 0.5f) * step * 1.15f;
                float wx = (gx + 0.5f) * step + jx;
                float wz = (gz + 0.5f) * step + jz;

                float dx = wx - camPos.X, dz = wz - camPos.Z;
                if (dx * dx + dz * dz > r2) continue;

                if (IsBlocked(wx, wz)) continue;
                float wy = _hf.GetHeight(wx, wz);
                if (wy < -0.15f) continue;

                // preskočiť veľmi strmé skaly (tam sú kamene a hlina)
                float hR = _hf.GetHeight(wx + 1.5f, wz);
                float hU = _hf.GetHeight(wx, wz + 1.5f);
                if (Mathf.Abs(hR - wy) > 0.78f || Mathf.Abs(hU - wy) > 0.78f) continue;

                float rot = (((h >> 20) & 0xFF) / 255f) * Mathf.Tau;
                float scH = 0.62f + (((h >> 8) & 0x7F) / 127f) * 0.78f;
                float scW = 0.90f + (((h >> 16) & 0x7F) / 127f) * 0.75f;
                var basis = new Basis(Vector3.Up, rot).Scaled(new Vector3(scW, scH, scW));
                _grassMm.SetInstanceTransform(written, new Transform3D(basis, new Vector3(wx - origin.X, wy - 0.04f, wz - origin.Z)));

                // farebná variácia zladená s jasom terénu (presný stred medzi tmavou a svetlou lúkou)
                float tone = ((h >> 24) & 0xFF) / 255f;
                // lineárne farby zladené s albedom terénu po ACES (svetlejšie
                // trsy predtým v noci svietili ako neón proti tmavej lúke)
                Color col;
                // GTA IV: menej sýte, prachomšie zelené trsy
                if (tone < 0.55f)
                    col = new Color(0.23f, 0.285f, 0.15f).Lerp(new Color(0.275f, 0.305f, 0.16f), tone / 0.55f);
                else if (tone < 0.85f)
                    col = new Color(0.275f, 0.305f, 0.16f).Lerp(new Color(0.32f, 0.31f, 0.175f), (tone - 0.55f) / 0.30f);
                else
                    col = new Color(0.40f, 0.34f, 0.19f); // prirodzené teplé suchšie trsy

                _grassMm.SetInstanceColor(written, col);
                written++;
            }
        }
        _grassMm.VisibleInstanceCount = written;
    }

    public static void SetSnow(float amount)
    {
        _appliedSnow = Mathf.Clamp(amount, 0f, 1f);
        _grassMat?.SetShaderParameter("snow_amount", _appliedSnow);
        _flowerMat?.SetShaderParameter("snow_amount", _appliedSnow);
    }

    public static void SetWetness(float amount)
    {
        _appliedWet = Mathf.Clamp(amount, 0f, 1f);
        _grassMat?.SetShaderParameter("wetness", _appliedWet);
        _flowerMat?.SetShaderParameter("wetness", _appliedWet);
    }

    /// <summary>Aktualizuje focus pozíciu aj pre kvety (jednotný shader).</summary>
    public static void UpdateFlowerFocus(Vector3 camPos)
    {
        _flowerMat?.SetShaderParameter("focus_pos", camPos);
        _flowerMat?.SetShaderParameter("fade_start", 110f);
        _flowerMat?.SetShaderParameter("fade_end", 155f);
    }

    // ---------- 2D maska ciest, vody, budov a železnice ----------
    private static void BuildMask(HeightField hf, OsmMap map, RoutePath route)
    {
        _x0 = hf.Bounds.X;
        _z0 = hf.Bounds.Y;
        float w = hf.Bounds.Z - hf.Bounds.X;
        float h = hf.Bounds.W - hf.Bounds.Y;
        _mw = Mathf.Max(1, Mathf.CeilToInt(w / MaskCell));
        _mh = Mathf.Max(1, Mathf.CeilToInt(h / MaskCell));
        _mask = new byte[_mw * _mh];

        // 1) cesty
        foreach (var line in map.Roads)
            RasterLine(line.Points, line.Width + 1.8f);
        foreach (var line in map.Dirt)
            RasterLine(line.Points, line.Width + 0.9f);
        foreach (var rl in map.Rails)
            RasterLine(rl, 3.2f);
        foreach (var rb in map.Rounds)
            RasterDisc(rb.Center.X, rb.Center.Y, rb.Radius + 1.5f);

        // 2) hlavná trasa 513 + chodníky + autobusové zastávky
        for (int i = 1; i < route.Points.Length; i++)
            RasterSegment(route.Points[i - 1], route.Points[i], 6.4f);
        for (int i = 0; i < 4; i++)
        {
            float s = route.Length * (0.18f + i * 0.22f);
            int side = i % 2 == 0 ? 1 : -1;
            Vector2 bp = route.Pose(s, side * 8.5f, out _);
            RasterDisc(bp.X, bp.Y, 4.6f);
        }

        // 3) budovy (OBB raster)
        foreach (var c in BuildingBuilder.Colliders)
        {
            float rad = Mathf.Sqrt(c.HalfW * c.HalfW + c.HalfD * c.HalfD) + 1.5f;
            int ix0 = Mathf.Max(0, Mathf.FloorToInt((c.Center.X - rad - _x0) / MaskCell));
            int ix1 = Mathf.Min(_mw - 1, Mathf.CeilToInt((c.Center.X + rad - _x0) / MaskCell));
            int iz0 = Mathf.Max(0, Mathf.FloorToInt((c.Center.Y - rad - _z0) / MaskCell));
            int iz1 = Mathf.Min(_mh - 1, Mathf.CeilToInt((c.Center.Y + rad - _z0) / MaskCell));
            float ca = Mathf.Cos(c.Angle), sa = Mathf.Sin(c.Angle);
            float hw = c.HalfW + 0.8f, hd = c.HalfD + 0.8f;
            for (int iz = iz0; iz <= iz1; iz++)
            {
                float wz = _z0 + (iz + 0.5f) * MaskCell - c.Center.Y;
                for (int ix = ix0; ix <= ix1; ix++)
                {
                    float wx = _x0 + (ix + 0.5f) * MaskCell - c.Center.X;
                    float lx = wx * ca + wz * sa;
                    float lz = -wx * sa + wz * ca;
                    if (Mathf.Abs(lx) <= hw && Mathf.Abs(lz) <= hd)
                        _mask[iz * _mw + ix] = 1;
                }
            }
        }

        // 4) Váh a potoky
        for (int iz = 0; iz < _mh; iz++)
        {
            float wz = _z0 + (iz + 0.5f) * MaskCell;
            int row = iz * _mw;
            for (int ix = 0; ix < _mw; ix++)
            {
                if (_mask[row + ix] != 0) continue;
                float wx = _x0 + (ix + 0.5f) * MaskCell;
                if (hf.WaterDist2(wx, wz) < 36f)
                    _mask[row + ix] = 1;
            }
        }
    }

    private static bool IsBlocked(float wx, float wz)
    {
        if (_mask == null) return false;
        int ix = Mathf.FloorToInt((wx - _x0) / MaskCell);
        int iz = Mathf.FloorToInt((wz - _z0) / MaskCell);
        if (ix < 0 || iz < 0 || ix >= _mw || iz >= _mh) return true;
        return _mask[iz * _mw + ix] != 0;
    }

    private static void RasterLine(IReadOnlyList<Vector2> pts, float radius)
    {
        for (int i = 1; i < pts.Count; i++)
            RasterSegment(pts[i - 1], pts[i], radius);
    }

    private static void RasterSegment(Vector2 a, Vector2 b, float radius)
    {
        float len = a.DistanceTo(b);
        int steps = Mathf.Max(1, Mathf.CeilToInt(len / (MaskCell * 0.7f)));
        for (int k = 0; k <= steps; k++)
        {
            float t = k / (float)steps;
            RasterDisc(Mathf.Lerp(a.X, b.X, t), Mathf.Lerp(a.Y, b.Y, t), radius);
        }
    }

    private static void RasterDisc(float cx, float cz, float radius)
    {
        float r2 = radius * radius;
        int ix0 = Mathf.Max(0, Mathf.FloorToInt((cx - radius - _x0) / MaskCell));
        int ix1 = Mathf.Min(_mw - 1, Mathf.CeilToInt((cx + radius - _x0) / MaskCell));
        int iz0 = Mathf.Max(0, Mathf.FloorToInt((cz - radius - _z0) / MaskCell));
        int iz1 = Mathf.Min(_mh - 1, Mathf.CeilToInt((cz + radius - _z0) / MaskCell));
        for (int iz = iz0; iz <= iz1; iz++)
        {
            float dz = _z0 + (iz + 0.5f) * MaskCell - cz;
            int row = iz * _mw;
            for (int ix = ix0; ix <= ix1; ix++)
            {
                float dx = _x0 + (ix + 0.5f) * MaskCell - cx;
                if (dx * dx + dz * dz <= r2) _mask[row + ix] = 1;
            }
        }
    }

    // ---------- statické kvety, kríky a kamene (chunkované 300 m) ----------
    private static int BuildFlowers(HeightField hf, Node3D parent)
    {
        var rng = new RandomNumberGenerator { Seed = 314159 };
        var items = new List<(Transform3D Xf, Color Col)>(4500);
        float x0 = hf.Bounds.X + 200f, x1 = hf.Bounds.Z - 200f;
        float z0 = hf.Bounds.Y + 200f, z1 = hf.Bounds.W - 200f;

        // 280 lúčnych zhlukov po ~12 kvetoch
        for (int p = 0; p < 280; p++)
        {
            float px = rng.RandfRange(x0, x1);
            float pz = rng.RandfRange(z0, z1);
            if (IsBlocked(px, pz)) continue;
            float py = hf.GetHeight(px, pz);
            if (py < 0.2f || py > 95f) continue;

            Color baseCol = FlowerPalette[rng.RandiRange(0, FlowerPalette.Length - 1)];
            int n = rng.RandiRange(8, 16);
            for (int k = 0; k < n; k++)
            {
                float ang = rng.Randf() * Mathf.Tau;
                float dist = rng.RandfRange(0.4f, 6.5f);
                float fx = px + Mathf.Cos(ang) * dist;
                float fz = pz + Mathf.Sin(ang) * dist;
                if (IsBlocked(fx, fz)) continue;
                float fy = hf.GetHeight(fx, fz);
                if (fy < 0.1f) continue;
                float sc = rng.RandfRange(0.75f, 1.35f);
                var basis = new Basis(Vector3.Up, rng.Randf() * Mathf.Tau).Scaled(new Vector3(sc, sc, sc));
                items.Add((new Transform3D(basis, new Vector3(fx, fy - 0.02f, fz)),
                           baseCol.Lightened(rng.RandfRange(-0.08f, 0.08f))));
            }
        }
        SpawnChunked(parent, "LúčneKvety", BuildFlowerMesh(), items, _flowerMat, true, false, 160f);
        return items.Count;
    }

    private static int BuildBushes(HeightField hf, Node3D parent)
    {
        var rng = new RandomNumberGenerator { Seed = 271828 };
        var items = new List<(Transform3D Xf, Color Col)>(1600);
        float x0 = hf.Bounds.X + 180f, x1 = hf.Bounds.Z - 180f;
        float z0 = hf.Bounds.Y + 180f, z1 = hf.Bounds.W - 180f;

        for (int i = 0; i < 3600 && items.Count < 1400; i++)
        {
            float bx = rng.RandfRange(x0, x1);
            float bz = rng.RandfRange(z0, z1);
            if (IsBlocked(bx, bz)) continue;
            float by = hf.GetHeight(bx, bz);
            if (by < -0.1f) continue;
            float wd2 = hf.WaterDist2(bx, bz);
            // väčšia pravdepodobnosť pri brehoch a na kopcoch
            if (wd2 > 900f && rng.Randf() > 0.35f) continue;

            float sc = rng.RandfRange(0.75f, 1.65f);
            var basis = new Basis(Vector3.Up, rng.Randf() * Mathf.Tau)
                .Scaled(new Vector3(sc * rng.RandfRange(0.9f, 1.2f), sc * rng.RandfRange(0.7f, 1.15f), sc * rng.RandfRange(0.9f, 1.2f)));
            var col = new Color(0.09f, 0.175f, 0.06f).Lightened(rng.RandfRange(-0.02f, 0.06f));
            items.Add((new Transform3D(basis, new Vector3(bx, by - 0.12f, bz)), col));
        }

        var mat = VegetationBuilder.SharedLeafMaterial;
        SpawnChunked(parent, "Kríky", BuildBushMesh(), items, mat, true, true, 320f);
        return items.Count;
    }

    private static int BuildRocks(HeightField hf, Node3D parent)
    {
        var rng = new RandomNumberGenerator { Seed = 909101 };
        var items = new List<(Transform3D Xf, Color Col)>(900);
        float x0 = hf.Bounds.X + 180f, x1 = hf.Bounds.Z - 180f;
        float z0 = hf.Bounds.Y + 180f, z1 = hf.Bounds.W - 180f;

        for (int i = 0; i < 4200 && items.Count < 750; i++)
        {
            float rx = rng.RandfRange(x0, x1);
            float rz = rng.RandfRange(z0, z1);
            if (IsBlocked(rx, rz)) continue;
            float ry = hf.GetHeight(rx, rz);
            if (ry < -0.5f) continue;

            float wd2 = hf.WaterDist2(rx, rz);
            float hR = hf.GetHeight(rx + 2f, rz);
            float hU = hf.GetHeight(rx, rz + 2f);
            float slope = Mathf.Max(Mathf.Abs(hR - ry), Mathf.Abs(hU - ry));

            // kamene sa sústreďujú pri Váhu a na strmých svahoch (hradný kopec)
            if (wd2 > 1400f && slope < 0.35f && rng.Randf() > 0.12f) continue;

            float sc = wd2 < 400f ? rng.RandfRange(0.45f, 1.35f) : rng.RandfRange(0.65f, 2.25f);
            var basis = new Basis(Vector3.Up, rng.Randf() * Mathf.Tau)
                .Scaled(new Vector3(sc * rng.RandfRange(0.8f, 1.35f), sc * rng.RandfRange(0.45f, 0.90f), sc * rng.RandfRange(0.8f, 1.35f)));
            var col = new Color(0.42f, 0.41f, 0.39f).Lightened(rng.RandfRange(-0.08f, 0.08f));
            items.Add((new Transform3D(basis, new Vector3(rx, ry - sc * 0.18f, rz)), col));
        }

        var rockMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.92f,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.SchlickGgx,
            AlbedoTexture = AssetTextures.LoadTexture("res://Data/terrain/dirt_diffuse.jpg"),
            NormalEnabled = true,
            NormalTexture = AssetTextures.LoadTexture("res://Data/terrain/terrain_normal.jpg"),
            NormalScale = 0.75f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        SpawnChunked(parent, "Kamene", BuildRockMesh(), items, rockMat, true, true, 320f);
        return items.Count;
    }

    private static void SpawnChunked(Node3D parent, string name, ArrayMesh mesh,
                                     List<(Transform3D Xf, Color Col)> list,
                                     Material mat, bool colored, bool castShadow, float maxDistOverride)
    {
        if (list.Count == 0 || mat == null) return;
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
                CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                Position = center,
                CustomAabb = new Aabb(new Vector3(-160f, -10f, -160f), new Vector3(320f, 35f, 320f)),
            };
            parent.AddChild(mmi);
            if (maxDistOverride < 200f)
            {
                mmi.VisibilityRangeEnd = maxDistOverride;
                mmi.VisibilityRangeEndMargin = 35f;
                mmi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
            }
            else
            {
                WorldCulling.Register(mmi);
            }
        }
    }

    // ---------- procedurálne meshe ----------

    /// <summary>Trs trávy: 3 prekrížené textúrované karty (6 trojuholníkov
    /// spolu!) s jemnou alfa textúrou tenkých zakrivených stebiel.</summary>
    private static ArrayMesh BuildGrassTuftMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        const float halfW = 0.44f;
        const float h = 0.46f;
        for (int b = 0; b < 3; b++)
        {
            float ang = b * Mathf.Pi / 3f + 0.12f * b;
            float dx = Mathf.Cos(ang) * halfW, dz = Mathf.Sin(ang) * halfW;
            // mierny sklon vrchu von — vyzerá husto aj pri pohľade zhora
            float nx = -Mathf.Sin(ang) * 0.08f, nz = Mathf.Cos(ang) * 0.08f;

            var bl = new Vector3(-dx, 0f, -dz);
            var br = new Vector3(dx, 0f, dz);
            var tr = new Vector3(dx * 1.06f + nx, h, dz * 1.06f + nz);
            var tl = new Vector3(-dx * 1.06f + nx, h, -dz * 1.06f + nz);

            // V=1 dole (koreň), V=0 hore (špička)
            st.SetColor(Colors.White); st.SetUV(new Vector2(0f, 1f)); st.AddVertex(bl);
            st.SetColor(Colors.White); st.SetUV(new Vector2(1f, 1f)); st.AddVertex(br);
            st.SetColor(Colors.White); st.SetUV(new Vector2(1f, 0f)); st.AddVertex(tr);

            st.SetColor(Colors.White); st.SetUV(new Vector2(0f, 1f)); st.AddVertex(bl);
            st.SetColor(Colors.White); st.SetUV(new Vector2(1f, 0f)); st.AddVertex(tr);
            st.SetColor(Colors.White); st.SetUV(new Vector2(0f, 0f)); st.AddVertex(tl);
        }
        st.GenerateNormals();
        return st.Commit();
    }

    /// <summary>128×96 procedurálna textúra lúčneho trsu: 22 tenkých zakrivených
    /// stebiel trávy s tmavším koreňom a svetlou špičkou na alfa pozadí.</summary>
    private static Texture2D GrassCardTexture()
    {
        const int w = 128, h = 96;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        // priehľadné pixely majú farbu lúky (nie čiernu), inak mipmapy
        // miešajú RGB s čiernou a tráva v diaľke sype tmavé bodky
        img.Fill(new Color(0.48f, 0.58f, 0.34f, 0f));
        var rng = new RandomNumberGenerator { Seed = 202612 };

        for (int i = 0; i < 24; i++)
        {
            float baseX = rng.RandfRange(0.10f, 0.90f) * w;
            float tipH = rng.RandfRange(0.45f, 0.96f) * h;
            float lean = rng.RandfRange(-18f, 18f);
            float baseW = rng.RandfRange(2.4f, 4.4f);
            float shade = rng.RandfRange(0.70f, 1.0f);

            int steps = (int)tipH;
            for (int s = 0; s < steps; s++)
            {
                float t = s / Mathf.Max(1f, tipH);
                float cx = baseX + lean * (t * t);
                int py = h - 1 - s;
                if (py < 0 || py >= h) continue;
                float hw = baseW * (1f - t * 0.88f);
                // prirodzená zelená (sRGB textúra), farbu a odtieň doladí per-instancia COLOR
                var col = new Color(
                    Mathf.Lerp(0.40f, 0.68f, t) * shade,
                    Mathf.Lerp(0.48f, 0.76f, t) * shade,
                    Mathf.Lerp(0.28f, 0.48f, t) * shade,
                    1f);
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - hw));
                int x1 = Mathf.Min(w - 1, Mathf.CeilToInt(cx + hw));
                for (int px = x0; px <= x1; px++)
                    img.SetPixel(px, py, col);
            }
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Lúčny kvet: stonka (len 1 úzky pás) + šikmý 4-listový kvietok.</summary>
    private static ArrayMesh BuildFlowerMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        // zelená stonka
        var stemCol = new Color(0.22f, 0.42f, 0.12f);
        st.SetColor(stemCol); st.AddVertex(new Vector3(-0.025f, 0f, 0f));
        st.SetColor(stemCol); st.AddVertex(new Vector3(0.025f, 0f, 0f));
        st.SetColor(stemCol); st.AddVertex(new Vector3(0f, 0.34f, 0f));

        // 2 prekrížené farebné kvietkové karty na vrchu (COLOR.rgb z inštancie)
        for (int k = 0; k < 2; k++)
        {
            float a = k * Mathf.Pi * 0.5f;
            float cx = Mathf.Cos(a) * 0.11f, cz = Mathf.Sin(a) * 0.11f;
            var c0 = new Vector3(-cx, 0.30f, -cz);
            var c1 = new Vector3(cx, 0.30f, cz);
            var c2 = new Vector3(cx * 0.7f, 0.44f, cz * 0.7f);
            var c3 = new Vector3(-cx * 0.7f, 0.44f, -cz * 0.7f);
            st.SetColor(Colors.White); st.AddVertex(c0);
            st.SetColor(Colors.White); st.AddVertex(c1);
            st.SetColor(Colors.White); st.AddVertex(c2);
            st.SetColor(Colors.White); st.AddVertex(c0);
            st.SetColor(Colors.White); st.AddVertex(c2);
            st.SetColor(Colors.White); st.AddVertex(c3);
        }
        st.GenerateNormals();
        return st.Commit();
    }

    /// <summary>Krík: 7 prekrížených listových kariet v nízkej kopule.</summary>
    private static ArrayMesh BuildBushMesh()
    {
        var rng = new RandomNumberGenerator { Seed = 6611 };
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        for (int i = 0; i < 7; i++)
        {
            float ang = i * Mathf.Tau / 7f + rng.RandfRange(-0.25f, 0.25f);
            float rad = i == 0 ? 0.05f : rng.RandfRange(0.28f, 0.62f);
            float y = i == 0 ? 0.72f : rng.RandfRange(0.36f, 0.68f);
            var c = new Vector3(Mathf.Cos(ang) * rad, y, Mathf.Sin(ang) * rad);
            float s = rng.RandfRange(0.50f, 0.74f);
            var ax = new Vector3(rng.RandfRange(-1f, 1f), rng.RandfRange(-0.6f, 0.6f), rng.RandfRange(-1f, 1f)).Normalized();
            Vector3 up = Mathf.Abs(ax.Y) < 0.9f ? Vector3.Up : Vector3.Right;
            var bx = ax.Cross(up).Normalized();
            var by = ax.Cross(bx);
            float k = rng.RandfRange(0.75f, 1.10f);
            st.SetColor(new Color(k, k, k));
            st.SetUV(new Vector2(0, 0)); st.AddVertex(c - bx * s - by * s);
            st.SetUV(new Vector2(1, 0)); st.AddVertex(c + bx * s - by * s);
            st.SetUV(new Vector2(1, 1)); st.AddVertex(c + bx * s + by * s);
            st.SetUV(new Vector2(0, 0)); st.AddVertex(c - bx * s - by * s);
            st.SetUV(new Vector2(1, 1)); st.AddVertex(c + bx * s + by * s);
            st.SetUV(new Vector2(0, 1)); st.AddVertex(c - bx * s + by * s);
        }
        st.GenerateNormals();
        return st.Commit();
    }

    /// <summary>Kameň / balvan: jemne zdeformovaná guľa s machom na vrchnej strane.</summary>
    private static ArrayMesh BuildRockMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int lat = 5, lon = 8;
        var pts = new Vector3[lat + 1, lon + 1];
        for (int i = 0; i <= lat; i++)
        {
            float v = i / (float)lat;
            float theta = v * Mathf.Pi;
            for (int j = 0; j <= lon; j++)
            {
                float phi = (j % lon) / (float)lon * Mathf.Tau;
                float n = 0.80f + 0.22f * Mathf.Sin(phi * 3f + theta * 2.3f)
                                + 0.14f * Mathf.Cos(phi * 5f - theta * 3.1f);
                float r = 0.65f * n;
                pts[i, j] = new Vector3(
                    Mathf.Sin(theta) * Mathf.Cos(phi) * r,
                    Mathf.Cos(theta) * r * 0.72f + 0.22f,
                    Mathf.Sin(theta) * Mathf.Sin(phi) * r);
            }
        }
        for (int i = 0; i < lat; i++)
        {
            for (int j = 0; j < lon; j++)
            {
                void V(int a, int b)
                {
                    var p = pts[a, b];
                    float moss = Mathf.Clamp((p.Y - 0.30f) * 2.0f, 0f, 1f);
                    var col = new Color(0.68f, 0.66f, 0.62f).Lerp(new Color(0.45f, 0.56f, 0.38f), moss * 0.45f);
                    st.SetColor(col);
                    st.SetUV(new Vector2(b / (float)lon, a / (float)lat));
                    st.AddVertex(p);
                }
                V(i, j); V(i, j + 1); V(i + 1, j);
                V(i, j + 1); V(i + 1, j + 1); V(i + 1, j);
            }
        }
        st.GenerateNormals();
        return st.Commit();
    }

    private static uint Hash(int x, int z)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + z * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }
}
