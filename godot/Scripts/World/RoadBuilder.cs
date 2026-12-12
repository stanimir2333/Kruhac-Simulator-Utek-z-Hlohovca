using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Cesty, trasa 513, chodníky, kruháče, železnica a zábradlie mosta.
/// Všetko je zbatchované do niekoľkých ArrayMesh draw callov.
/// Port src/world/roads.js (geometria pásov, šírky z OSM).
/// </summary>
public static class RoadBuilder
{
    public static void Build(HeightField hf, OsmMap map, RoutePath route, Node3D parent)
    {
        var asphalt = new SurfaceTool(); asphalt.Begin(Mesh.PrimitiveType.Triangles);
        var routeSt = new SurfaceTool(); routeSt.Begin(Mesh.PrimitiveType.Triangles);
        var walkSt = new SurfaceTool(); walkSt.Begin(Mesh.PrimitiveType.Triangles);
        var dirtSt = new SurfaceTool(); dirtSt.Begin(Mesh.PrimitiveType.Triangles);
        var railSt = new SurfaceTool(); railSt.Begin(Mesh.PrimitiveType.Triangles);
        var metalSt = new SurfaceTool(); metalSt.Begin(Mesh.PrimitiveType.Triangles);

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
        BuildRoute(hf, route, routeSt, walkSt, metalSt);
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
        GD.Print($"[cesty] {map.Roads.Count} ciest z OSM · {roadQuads} segmentov");
    }

    private static void AddMesh(Node3D parent, string name, SurfaceTool st, Material mat)
    {
        var mesh = st.Commit();
        if (mesh == null || mesh.GetSurfaceCount() == 0) return;
        parent.AddChild(new MeshInstance3D { Name = name, Mesh = mesh, MaterialOverride = mat });
    }

    // ---------- pás pozdĺž polyline ----------
    private static void Ribbon(SurfaceTool st, IReadOnlyList<Vector2> pts, float halfW,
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
            Quad(st, aL, aR, bR, bL, u0, u1, v0, v1);
            dist += len;
        }
    }

    private static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                             float u0, float u1, float v0, float v1)
    {
        var n = (b - a).Cross(d - a).Normalized();
        if (n.Y < 0) n = -n;
        Vert(st, a, n, new Vector2(u0, v0));
        Vert(st, b, n, new Vector2(u1, v0));
        Vert(st, c, n, new Vector2(u1, v1));
        Vert(st, a, n, new Vector2(u0, v0));
        Vert(st, c, n, new Vector2(u1, v1));
        Vert(st, d, n, new Vector2(u0, v1));
    }

    private static void Vert(SurfaceTool st, Vector3 p, Vector3 n, Vector2 uv)
    {
        st.SetNormal(n);
        st.SetUV(uv);
        st.AddVertex(p);
    }

    // ---------- trasa ----------
    private static void BuildRoute(HeightField hf, RoutePath route, SurfaceTool road, SurfaceTool walk, SurfaceTool metal)
    {
        const float halfW = 3.5f;
        int n = GameConfig.RouteSamples;
        var left = new Vector3[n + 1];
        var right = new Vector3[n + 1];
        var lWalkL = new Vector3[n + 1];
        var lWalkR = new Vector3[n + 1];
        var rWalkL = new Vector3[n + 1];
        var rWalkR = new Vector3[n + 1];
        for (int i = 0; i <= n; i++)
        {
            float s = i * route.Length / n;
            Vector2 p = route.Points[i];
            float h = route.Heading[i];
            Vector2 fwd = new(Mathf.Sin(h), Mathf.Cos(h));
            Vector2 rightV = new(-Mathf.Cos(h), Mathf.Sin(h));
            float y = hf.WheelGroundY(p.X, p.Y, s, 0) + 0.04f;
            left[i] = new Vector3(p.X + rightV.X * halfW, y, p.Y + rightV.Y * halfW);
            right[i] = new Vector3(p.X - rightV.X * halfW, y, p.Y - rightV.Y * halfW);
            float yw = y + 0.16f;
            lWalkL[i] = new Vector3(p.X + rightV.X * (halfW + 1.9f), yw, p.Y + rightV.Y * (halfW + 1.9f));
            lWalkR[i] = new Vector3(p.X + rightV.X * (halfW + 0.1f), yw, p.Y + rightV.Y * (halfW + 0.1f));
            rWalkL[i] = new Vector3(p.X - rightV.X * (halfW + 0.1f), yw, p.Y - rightV.Y * (halfW + 0.1f));
            rWalkR[i] = new Vector3(p.X - rightV.X * (halfW + 1.9f), yw, p.Y - rightV.Y * (halfW + 1.9f));
            _ = fwd;
        }
        float step = route.Length / n;
        for (int i = 1; i <= n; i++)
        {
            float v0 = (i - 1) * step / 12f, v1 = i * step / 12f;
            Quad(road, left[i - 1], right[i - 1], right[i], left[i], 0, 1, v0, v1);
            Quad(walk, lWalkL[i - 1], lWalkR[i - 1], lWalkR[i], lWalkL[i], 0, 1, v0, v1);
            Quad(walk, rWalkL[i - 1], rWalkR[i - 1], rWalkR[i], rWalkL[i], 0, 1, v0, v1);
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
                    Quad(metal, a, b, c, d, 0, 1, 0, 1);
                }
            }
        }
    }

    // ---------- kruháče ----------
    private static void BuildRoundabout(HeightField hf, Roundabout rb, SurfaceTool asphalt, SurfaceTool green)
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
            Quad(asphalt, At(outer, a0, 0.08f), At(inner, a0, 0.08f), At(inner, a1, 0.08f), At(outer, a1, 0.08f), 0, 1, 0, 1);
            Quad(green, At(inner, a0, 0.12f), At(1.5f, a0, 0.12f), At(1.5f, a1, 0.12f), At(inner, a1, 0.12f), 0, 1, 0, 1);
        }
    }

    // ---------- železnica ----------
    private static void BuildRail(HeightField hf, List<Vector2> pts, SurfaceTool ballast, SurfaceTool rails)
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

    // ---------- materiály ----------
    private static StandardMaterial3D AsphaltMaterial()
    {
        var m = new StandardMaterial3D { Roughness = 0.95f, Metallic = 0.0f };
        m.AlbedoTexture = AssetTextures.LoadTexture("res://Data/terrain/asphalt_diffuse.jpg") ?? AssetTextures.Asphalt();
        m.NormalTexture = AssetTextures.LoadTexture("res://Data/terrain/asphalt_normal.jpg");
        m.RoughnessTexture = AssetTextures.LoadTexture("res://Data/terrain/asphalt_roughness.jpg");
        m.Uv1Scale = new Vector3(1, 1, 1);
        return m;
    }

    private static StandardMaterial3D RouteMaterial()
    {
        var m = new StandardMaterial3D { Roughness = 0.9f, Metallic = 0.0f };
        m.AlbedoTexture = AssetTextures.RouteAsphalt();
        m.NormalTexture = AssetTextures.LoadTexture("res://Data/terrain/asphalt_normal.jpg");
        return m;
    }

    private static StandardMaterial3D WalkMaterial()
    {
        var m = new StandardMaterial3D { AlbedoColor = new Color(0.58f, 0.57f, 0.54f), Roughness = 0.95f };
        return m;
    }

    private static StandardMaterial3D DirtMaterial()
    {
        var m = new StandardMaterial3D { Roughness = 1f };
        m.AlbedoTexture = AssetTextures.LoadTexture("res://Data/terrain/dirt_diffuse.jpg");
        return m;
    }

    private static StandardMaterial3D RailBallastMaterial()
        => new() { AlbedoColor = new Color(0.35f, 0.32f, 0.29f), Roughness = 1f };

    private static StandardMaterial3D MetalMaterial()
        => new() { AlbedoColor = new Color(0.42f, 0.44f, 0.46f), Metallic = 0.8f, Roughness = 0.35f };
}
