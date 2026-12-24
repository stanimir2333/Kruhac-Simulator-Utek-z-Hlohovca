using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Cesty, trasa 513, chodníky, kruháče, železnica a zábradlie mosta.
/// Geometria ide do ChunkBatch buniek po 300 m (WorldCulling) — za doľahom
/// a za kamerou sa nič nevykresľuje.
/// Port src/world/roads.js (geometria pásov, šírky z OSM).
/// </summary>
public static class RoadBuilder
{
    public static void Build(HeightField hf, OsmMap map, RoutePath route, Node3D parent)
    {
        var asphalt = new ChunkBatch();
        var routeSt = new ChunkBatch();
        var walkSt = new ChunkBatch();
        var dirtSt = new ChunkBatch();
        var railSt = new ChunkBatch();
        var metalSt = new ChunkBatch();
        var curbSt = new ChunkBatch();

        int roadQuads = 0;
        // 1) mestské cesty z OSM (L[0] = polovičná šírka)
        foreach (var line in map.Roads)
        {
            if (line.Points.Count < 2) continue;
            Ribbon(asphalt, line.Points, line.Width, p => hf.GetHeight(p.X, p.Y) + 0.07f, 5f, 5f);
            roadQuads += line.Points.Count - 1;
        }
        // 2) poľné cesty
        foreach (var line in map.Dirt)
        {
            if (line.Points.Count < 2) continue;
            Ribbon(dirtSt, line.Points, line.Width, p => hf.GetHeight(p.X, p.Y) + 0.08f, 4f, 4f);
        }
        // 3) trasa 513 + chodníky + zábradlie mosta
        BuildRoute(hf, route, routeSt, walkSt, metalSt, curbSt);
        // 4) kruháče: asfaltový prstenec + zelený ostrov
        foreach (var rb in map.Rounds) BuildRoundabout(hf, rb, asphalt, dirtSt);
        // 5) železnica
        foreach (var rl in map.Rails) BuildRail(hf, rl, railSt, metalSt);

        AddMesh(parent, "Cesty", asphalt, AsphaltMaterial());
        AddMesh(parent, "Trasa513", routeSt, RouteMaterial());
        AddMesh(parent, "Chodníky", walkSt, WalkMaterial());
        AddMesh(parent, "PoľnéCesty", dirtSt, DirtMaterial());
        AddMesh(parent, "Železnica", railSt, RailBallastMaterial());
        AddMesh(parent, "Koľajnice", metalSt, MetalMaterial());
        AddMesh(parent, "Obrubníky", curbSt, CurbMaterial());
        GD.Print($"[cesty] {map.Roads.Count} ciest z OSM · {roadQuads} segmentov");
    }

    private static void AddMesh(Node3D parent, string name, ChunkBatch st, Material mat)
        => st.CommitAll(parent, name, mat);

    // ---------- pás pozdĺž polyline ----------
    private static void Ribbon(ChunkBatch st, IReadOnlyList<Vector2> pts, float halfW,
                               Func<Vector2, float> yAt, float uMeters, float vMeters)
    {
        if (pts.Count < 2) return;
        float dist = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            Vector2 a = pts[i - 1], b = pts[i];
            Vector2 t = b - a;
            float len = t.Length();
            if (len < 0.05f) continue;
            t /= len;
            Vector2 n = new(-t.Y, t.X);
            var aL = new Vector3(a.X + n.X * halfW, yAt(a), a.Y + n.Y * halfW);
            var aR = new Vector3(a.X - n.X * halfW, yAt(a), a.Y - n.Y * halfW);
            var bL = new Vector3(b.X + n.X * halfW, yAt(b), b.Y + n.Y * halfW);
            var bR = new Vector3(b.X - n.X * halfW, yAt(b), b.Y - n.Y * halfW);
            float u0 = 0, u1 = halfW * 2 / uMeters;
            float v0 = dist / vMeters, v1 = (dist + len) / vMeters;
            st.Quad(aL, aR, bR, bL, u0, u1, v0, v1);
            dist += len;
        }
    }

    // ---------- trasa ----------
    private static void BuildRoute(HeightField hf, RoutePath route, ChunkBatch road, ChunkBatch walk,
                                   ChunkBatch metal, ChunkBatch curb)
    {
        const float halfW = 3.5f;
        const float curbW = 0.30f;
        int n = GameConfig.RouteSamples;
        var left = new Vector3[n + 1];
        var right = new Vector3[n + 1];
        var lWalkL = new Vector3[n + 1];
        var lWalkR = new Vector3[n + 1];
        var rWalkL = new Vector3[n + 1];
        var rWalkR = new Vector3[n + 1];
        var lCurbA = new Vector3[n + 1];
        var lCurbB = new Vector3[n + 1];
        var lCurbC = new Vector3[n + 1];
        var rCurbA = new Vector3[n + 1];
        var rCurbB = new Vector3[n + 1];
        var rCurbC = new Vector3[n + 1];
        for (int i = 0; i <= n; i++)
        {
            float s = i * route.Length / n;
            Vector2 p = route.Points[i];
            float h = route.Heading[i];
            Vector2 rightV = new(-Mathf.Cos(h), Mathf.Sin(h));
            // vozovka o 0,12 m vyššie ako terén; obruba má 0,19 m, takže chodník
            // a vozovka sa už nikde nepretínajú (predtým z-fighting na moste)
            float y = hf.WheelGroundY(p.X, p.Y, s, 0) + 0.12f;
            left[i] = new Vector3(p.X + rightV.X * halfW, y, p.Y + rightV.Y * halfW);
            right[i] = new Vector3(p.X - rightV.X * halfW, y, p.Y - rightV.Y * halfW);
            float yw = y + 0.19f;
            float lat = halfW + curbW;
            lCurbA[i] = left[i];
            lCurbB[i] = new Vector3(p.X + rightV.X * halfW, yw, p.Y + rightV.Y * halfW);
            lCurbC[i] = new Vector3(p.X + rightV.X * lat, yw, p.Y + rightV.Y * lat);
            rCurbA[i] = right[i];
            rCurbB[i] = new Vector3(p.X - rightV.X * halfW, yw, p.Y - rightV.Y * halfW);
            rCurbC[i] = new Vector3(p.X - rightV.X * lat, yw, p.Y - rightV.Y * lat);
            lWalkL[i] = new Vector3(p.X + rightV.X * (halfW + 2.0f), yw, p.Y + rightV.Y * (halfW + 2.0f));
            lWalkR[i] = lCurbC[i];
            rWalkL[i] = rCurbC[i];
            rWalkR[i] = new Vector3(p.X - rightV.X * (halfW + 2.0f), yw, p.Y - rightV.Y * (halfW + 2.0f));
        }
        float step = route.Length / n;
        for (int i = 1; i <= n; i++)
        {
            float v0 = (i - 1) * step / 12f, v1 = i * step / 12f;
            road.Quad(left[i - 1], right[i - 1], right[i], left[i], 0, 1, v0, v1);
            walk.Quad(lWalkL[i - 1], lWalkR[i - 1], lWalkR[i], lWalkL[i], 0, 1, v0, v1);
            walk.Quad(rWalkL[i - 1], rWalkR[i - 1], rWalkR[i], rWalkL[i], 0, 1, v0, v1);

            // obruba: zvislá čelná stena + horná plocha, obě strany
            float u0 = (i - 1) * step / 2f, u1 = i * step / 2f;
            float ch = Mathf.Cos(route.Heading[i]), sh = Mathf.Sin(route.Heading[i]);
            curb.QuadN(lCurbA[i - 1], lCurbA[i], lCurbB[i], lCurbB[i - 1],
                new Vector3(ch, 0, -sh), u0, u1, 0, 0.19f);
            curb.QuadN(lCurbB[i - 1], lCurbB[i], lCurbC[i], lCurbC[i - 1], Vector3.Up, u0, u1, 0, 0.30f);
            curb.QuadN(rCurbA[i], rCurbA[i - 1], rCurbB[i - 1], rCurbB[i],
                new Vector3(-ch, 0, sh), u0, u1, 0, 0.19f);
            curb.QuadN(rCurbC[i - 1], rCurbC[i], rCurbB[i], rCurbB[i - 1], Vector3.Up, u0, u1, 0, 0.30f);
        }

        // zábradlie mosta: zvislé pásy po oboch stranách mostovky
        if (route.BridgeS1 > route.BridgeS0)
        {
            int i0 = Mathf.Clamp(Mathf.FloorToInt(route.BridgeS0 / route.Length * n), 0, n);
            int i1 = Mathf.Clamp(Mathf.CeilToInt(route.BridgeS1 / route.Length * n), 0, n);
            for (int i = i0; i < i1; i++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 p0 = route.Points[i], p1 = route.Points[i + 1];
                    float h0 = route.Heading[i], h1 = route.Heading[i + 1];
                    Vector2 r0 = new Vector2(-Mathf.Cos(h0), Mathf.Sin(h0)) * (7.0f * side);
                    Vector2 r1 = new Vector2(-Mathf.Cos(h1), Mathf.Sin(h1)) * (7.0f * side);
                    float y0 = hf.WheelGroundY(p0.X, p0.Y, i * route.Length / n, 0);
                    float y1 = hf.WheelGroundY(p1.X, p1.Y, (i + 1) * route.Length / n, 0);
                    Vector3 a = new(p0.X + r0.X, y0 + 0.2f, p0.Y + r0.Y);
                    Vector3 b = new(p1.X + r1.X, y1 + 0.2f, p1.Y + r1.Y);
                    Vector3 c = b + Vector3.Up * 1.1f;
                    Vector3 d = a + Vector3.Up * 1.1f;
                    metal.Quad(a, b, c, d, 0, 1, 0, 1);
                }
            }
        }
    }

    // ---------- kruháče ----------
    private static void BuildRoundabout(HeightField hf, Roundabout rb, ChunkBatch asphalt, ChunkBatch green)
    {
        const int seg = 48;
        float outer = rb.Radius;
        float inner = Mathf.Max(2f, rb.Radius - 7f);
        Vector3 At(float r, float a, float lift)
        {
            float x = rb.Center.X + Mathf.Cos(a) * r;
            float z = rb.Center.Y + Mathf.Sin(a) * r;
            return new Vector3(x, hf.GetHeight(x, z) + lift, z);
        }
        for (int i = 0; i < seg; i++)
        {
            float a0 = i / (float)seg * Mathf.Tau, a1 = (i + 1) / (float)seg * Mathf.Tau;
            asphalt.Quad(At(outer, a0, 0.08f), At(inner, a0, 0.08f), At(inner, a1, 0.08f), At(outer, a1, 0.08f), 0, 1, 0, 1);
            green.Quad(At(inner, a0, 0.12f), At(1.5f, a0, 0.12f), At(1.5f, a1, 0.12f), At(inner, a1, 0.12f), 0, 1, 0, 1);
        }
    }

    // ---------- železnica ----------
    private static void BuildRail(HeightField hf, List<Vector2> pts, ChunkBatch ballast, ChunkBatch rails)
    {
        if (pts.Count < 2) return;
        Ribbon(ballast, pts, 2.4f, p => hf.GetHeight(p.X, p.Y) + 0.10f, 4f, 4f);
        for (int side = -1; side <= 1; side += 2)
        {
            var off = new List<Vector2>();
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 a = pts[Math.Max(0, i - 1)], b = pts[Math.Min(pts.Count - 1, i + 1)];
                Vector2 t = (b - a).Normalized();
                Vector2 n = new(-t.Y, t.X);
                off.Add(pts[i] + n * (0.75f * side));
            }
            Ribbon(rails, off, 0.09f, p => hf.GetHeight(p.X, p.Y) + 0.16f, 1f, 1f);
        }
    }

    private static StandardMaterial3D _asphaltMat, _routeMat, _walkMat, _curbMat;

    /// <summary>Mokrá cesta počas dažďa: zníži drsnosť a zľahka stmavne asfalt.</summary>
    public static void SetWetness(float wetness)
    {
        float w = Mathf.Clamp(wetness, 0f, 1f);
        if (_asphaltMat != null)
        {
            _asphaltMat.Roughness = Mathf.Lerp(0.95f, 0.24f, w);
            _asphaltMat.AlbedoColor = Colors.White.Lerp(new Color(0.62f, 0.65f, 0.68f), w);
            // mokrý asfalt = tenký lesklý film na povrchu (clearcoat)
            _asphaltMat.ClearcoatEnabled = w > 0.02f;
            _asphaltMat.Clearcoat = 0.60f * w;
            _asphaltMat.ClearcoatRoughness = 0.10f;
        }
        if (_routeMat != null)
        {
            _routeMat.Roughness = Mathf.Lerp(0.90f, 0.22f, w);
            _routeMat.AlbedoColor = Colors.White.Lerp(new Color(0.65f, 0.67f, 0.70f), w);
            _routeMat.ClearcoatEnabled = w > 0.02f;
            _routeMat.Clearcoat = 0.65f * w;
            _routeMat.ClearcoatRoughness = 0.09f;
        }
        if (_walkMat != null)
        {
            _walkMat.Roughness = Mathf.Lerp(0.95f, 0.36f, w);
            _walkMat.ClearcoatEnabled = w > 0.02f;
            _walkMat.Clearcoat = 0.40f * w;
            _walkMat.ClearcoatRoughness = 0.14f;
        }
        if (_curbMat != null)
        {
            _curbMat.Roughness = Mathf.Lerp(0.94f, 0.40f, w);
            _curbMat.ClearcoatEnabled = w > 0.02f;
            _curbMat.Clearcoat = 0.35f * w;
            _curbMat.ClearcoatRoughness = 0.16f;
        }
    }

    // ---------- materiály ----------
    private static StandardMaterial3D AsphaltMaterial()
    {
        var nrm = AssetTextures.LoadTexture("res://Data/terrain/asphalt_normal.jpg");
        var rough = AssetTextures.LoadTexture("res://Data/terrain/asphalt_roughness.jpg");
        var m = new StandardMaterial3D
        {
            Roughness = 0.95f,
            Metallic = 0.0f,
            AlbedoTexture = AssetTextures.LoadTexture("res://Data/terrain/asphalt_diffuse.jpg") ?? AssetTextures.Asphalt(),
            NormalEnabled = nrm != null,
            NormalTexture = nrm,
            NormalScale = 0.30f,
            RoughnessTexture = rough,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            Uv1Scale = new Vector3(1, 1, 1),
        };
        _asphaltMat = m;
        return m;
    }

    private static StandardMaterial3D RouteMaterial()
    {
        var nrm = AssetTextures.LoadTexture("res://Data/terrain/asphalt_normal.jpg");
        var m = new StandardMaterial3D
        {
            Roughness = 0.90f,
            Metallic = 0.0f,
            AlbedoTexture = AssetTextures.RouteAsphalt(),
            NormalEnabled = nrm != null,
            NormalTexture = nrm,
            NormalScale = 0.26f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        _routeMat = m;
        return m;
    }

    private static StandardMaterial3D WalkMaterial()
    {
        var tex = AssetTextures.SidewalkTexture(256, 31);
        var nrm = AssetTextures.NormalFromAlbedo(tex, 1.8f);
        var m = new StandardMaterial3D
        {
            AlbedoTexture = tex,
            NormalEnabled = nrm != null,
            NormalTexture = nrm,
            NormalScale = 0.26f,
            Roughness = 0.95f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        _walkMat = m;
        return m;
    }

    private static StandardMaterial3D CurbMaterial()
    {
        var tex = AssetTextures.CurbTexture(128, 43);
        var m = new StandardMaterial3D
        {
            AlbedoTexture = tex,
            Roughness = 0.94f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        _curbMat = m;
        return m;
    }

    private static StandardMaterial3D DirtMaterial()
    {
        var tex = AssetTextures.LoadTexture("res://Data/terrain/dirt_diffuse.jpg");
        var nrm = AssetTextures.LoadTexture("res://Data/terrain/terrain_normal.jpg");
        return new StandardMaterial3D
        {
            Roughness = 1f,
            AlbedoTexture = tex,
            NormalEnabled = nrm != null,
            NormalTexture = nrm,
            NormalScale = 0.55f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }

    private static StandardMaterial3D RailBallastMaterial()
    {
        var tex = AssetTextures.BallastTexture(256, 59);
        var nrm = AssetTextures.NormalFromAlbedo(tex, 2.2f);
        return new StandardMaterial3D
        {
            AlbedoTexture = tex,
            NormalEnabled = nrm != null,
            NormalTexture = nrm,
            NormalScale = 0.85f,
            Roughness = 0.98f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }

    private static StandardMaterial3D MetalMaterial()
        => new() { AlbedoColor = new Color(0.42f, 0.44f, 0.46f), Metallic = 0.8f, Roughness = 0.35f };
}
