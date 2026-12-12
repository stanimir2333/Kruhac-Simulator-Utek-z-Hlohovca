using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

public sealed class BuildingCollider
{
    public Vector2 Center;
    public float HalfW, HalfD, Angle, Bottom, Top;
}

/// <summary>
/// 6 181 budov zbatchovaných podľa typu do niekoľkých ArrayMesh draw callov.
/// Paneláky majú okennú mriežku a balkóny, rodinné domy šikmé strechy.
/// Kolízia: jeden ConcavePolygonShape3D + OBB zoznam pre rýchle odpory auta.
/// </summary>
public static class BuildingBuilder
{
    public static readonly List<BuildingCollider> Colliders = new();

    private sealed class Batch
    {
        public SurfaceTool Walls = new();
        public SurfaceTool Roofs = new();
    }

    private static readonly Color[] ZoneColors =
    {
        new(0.94f, 0.92f, 0.88f), // 0 domy
        new(0.92f, 0.69f, 0.58f), // 1 paneláky
        new(0.63f, 0.66f, 0.69f), // 2 priemysel
        new(0.88f, 0.82f, 0.70f), // 3 kostoly
        new(0.86f, 0.84f, 0.78f), // 4 občianske
        new(0.74f, 0.75f, 0.72f), // 5 služby
    };

    public static void Build(HeightField hf, OsmMap map, RoutePath route, Node3D parent)
    {
        Colliders.Clear();
        BuildRouteGrid(route);
        int routeSkipped = 0;
        var batches = new Batch[6];
        for (int i = 0; i < 6; i++)
        {
            batches[i] = new Batch();
            batches[i].Walls.Begin(Mesh.PrimitiveType.Triangles);
            batches[i].Roofs.Begin(Mesh.PrimitiveType.Triangles);
        }
        var collisionFaces = new List<Vector3>(map.Buildings.Count * 30);

        var palette = new Color[]
        {
            new(0.93f, 0.91f, 0.86f), new(0.90f, 0.86f, 0.78f), new(0.84f, 0.72f, 0.62f),
            new(0.88f, 0.80f, 0.68f), new(0.82f, 0.83f, 0.80f), new(0.90f, 0.78f, 0.66f),
        };

        int built = 0, skipped = 0;
        foreach (var b in map.Buildings)
        {
            int npt = b.Footprint.Length;
            if (npt < 3) { skipped++; continue; }
            ComputeObb(b);
            if (b.W < 0.5f || b.D < 0.5f) { skipped++; continue; }
            b.Area = b.W * b.D;
            int zone = BldZone(b.Kind, b.Area);
            if (zone < 0 || zone > 5) zone = 0;
            b.Zone = zone;

            float hh = b.Height;
            if (!(hh > 0)) hh = zone == 1 ? 12 : 5.5f;
            if (zone == 1 && hh < 11) hh = Mathf.Max(11, Mathf.Ceil(hh / 3) * 3);
            else if (zone == 0 && hh < 5.5f) hh = 5.5f;
            else if (zone == 2 && hh < 5) hh = 5;
            float area = b.Area;
            if (zone == 1 && hh > 30 && area < 900) hh = 18;
            if (zone == 0 && hh > 18) hh = 12;
            if ((zone == 3 || zone == 4) && hh > 35 && area < 1200) hh = 18;

            // základ pod najnižším rohom footprintu
            float minY = float.MaxValue;
            foreach (var p in b.Footprint) minY = Mathf.Min(minY, hf.GetHeight(p.X, p.Y));
            float baseY = minY - 0.6f;
            float topY = baseY + hh;

            var batch = batches[zone];
            Color tint = palette[(built + zone) % palette.Length];
            AppendWalls(batch.Walls, b, baseY, topY, tint, collisionFaces);
            if (zone == 0 || zone == 3)
                AppendPitchedRoof(batch.Roofs, b, topY, zone == 3 ? 0.55f : 0.42f);
            else
                AppendFlatRoof(batch.Roofs, b, topY, zone == 1);

            if (zone == 1 && hh >= 15) AppendBalconies(batch.Walls, b, baseY, topY, tint);

            if (OnRoute(b.Footprint)) { routeSkipped++; }
            else
            {
                Colliders.Add(new BuildingCollider
                {
                    Center = b.ObBCenter,
                    HalfW = b.W * 0.5f,
                    HalfD = b.D * 0.5f,
                    Angle = b.Angle,
                    Bottom = baseY,
                    Top = topY,
                });
            }
            built++;
        }

        // materiály + uzly
        for (int z = 0; z < 6; z++)
        {
            var walls = batches[z].Walls.Commit();
            if (walls != null && walls.GetSurfaceCount() > 0)
            {
                var mi = new MeshInstance3D { Name = $"Budovy_{z}", Mesh = walls };
                mi.MaterialOverride = ZoneMaterial(z);
                parent.AddChild(mi);
            }
            var roofs = batches[z].Roofs.Commit();
            if (roofs != null && roofs.GetSurfaceCount() > 0)
            {
                var mi = new MeshInstance3D { Name = $"Strechy_{z}", Mesh = roofs };
                mi.MaterialOverride = RoofMaterial(z);
                parent.AddChild(mi);
            }
        }

        if (collisionFaces.Count > 0)
        {
            var body = new StaticBody3D { Name = "BudovyKolízia" };
            var shape = new ConcavePolygonShape3D
            {
                Data = collisionFaces.ToArray(),
                BackfaceCollision = true,
            };
            body.AddChild(new CollisionShape3D { Shape = shape });
            parent.AddChild(body);
        }
        GD.Print($"[budovy] {built} zbatchovaných, {skipped} preskočených · bez kolízie na trase {routeSkipped} · kolízne trojuholníky {collisionFaces.Count / 3}");
    }

    // Budovy priamo na trase 513 ostávajú VYKRESLENÉ (všetkých 6 181), ale bez
    // kolízie, aby neblokovali misijnú jazdu. Rovnaký dôvod ako bldOnRoad vo web verzii.
    private static Dictionary<long, List<Vector2>> _routeGrid;
    private const float RouteCell = 50f;

    private static void BuildRouteGrid(RoutePath route)
    {
        _routeGrid = new Dictionary<long, List<Vector2>>();
        for (int i = 0; i <= GameConfig.RouteSamples; i += 2)
        {
            Vector2 p = route.Points[i];
            long key = ((long)Mathf.FloorToInt(p.X / RouteCell) << 32) ^ (uint)Mathf.FloorToInt(p.Y / RouteCell);
            if (!_routeGrid.TryGetValue(key, out var list)) _routeGrid[key] = list = new List<Vector2>();
            list.Add(p);
        }
    }

    private static bool OnRoute(Vector2[] fp)
    {
        if (_routeGrid == null) return false;
        const float r = 10f;
        foreach (var p in fp)
        {
            int gx = Mathf.FloorToInt(p.X / RouteCell), gz = Mathf.FloorToInt(p.Y / RouteCell);
            for (int ax = -1; ax <= 1; ax++)
                for (int az = -1; az <= 1; az++)
                {
                    long key = ((long)(gx + ax) << 32) ^ (uint)(gz + az);
                    if (!_routeGrid.TryGetValue(key, out var list)) continue;
                    foreach (var q in list)
                        if (q.DistanceSquaredTo(p) < r * r) return true;
                }
        }
        return false;
    }

    public static int BldZone(string tag, float area)
    {
        switch (tag)
        {
            case "apartments": return 1;
            case "industrial":
            case "warehouse": return 2;
            case "church": return 3;
            case "retail":
            case "commercial":
            case "office":
            case "school":
            case "hospital":
            case "kindergarten":
            case "government": return 4;
            case "detached":
            case "house": return 0;
            case "service":
            case "roof":
            case "greenhouse":
            case "guardhouse":
            case "parking":
            case "sports_centre":
            case "train_station": return 5;
        }
        if (area >= 1200) return 2;
        return 0;
    }

    private static void ComputeObb(BuildingData b)
    {
        int npt = b.Footprint.Length;
        int bi = 0;
        float bl = 0;
        for (int k = 0; k < npt; k++)
        {
            Vector2 a = b.Footprint[k], q = b.Footprint[(k + 1) % npt];
            float l = a.DistanceTo(q);
            if (l > bl) { bl = l; bi = k; }
        }
        Vector2 e = b.Footprint[(bi + 1) % npt] - b.Footprint[bi];
        float ang = Mathf.Atan2(-e.Y, e.X);
        float c = Mathf.Cos(-ang), s = Mathf.Sin(-ang);
        float mnx = 1e9f, mxx = -1e9f, mnz = 1e9f, mxz = -1e9f;
        foreach (var p in b.Footprint)
        {
            float dx = p.X - b.Center.X, dz = p.Y - b.Center.Y;
            float rx = dx * c - dz * s;
            float rz = dx * s + dz * c;
            if (rx < mnx) mnx = rx; if (rx > mxx) mxx = rx;
            if (rz < mnz) mnz = rz; if (rz > mxz) mxz = rz;
        }
        b.W = mxx - mnx;
        b.D = mxz - mnz;
        b.Angle = ang;
        float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
        b.ObBCenter = new Vector2(
            b.Center.X + ((mnx + mxx) * 0.5f) * ca - ((mnz + mxz) * 0.5f) * sa,
            b.Center.Y + ((mnx + mxx) * 0.5f) * sa + ((mnz + mxz) * 0.5f) * ca);
    }

    // ---------- steny ----------
    private static void AppendWalls(SurfaceTool st, BuildingData b, float y0, float y1,
                                    Color tint, List<Vector3> collision)
    {
        var fp = b.Footprint;
        int n = fp.Length;
        float dist = 0;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            float len = a.DistanceTo(c);
            if (len < 0.05f) continue;
            var pa = new Vector3(a.X, y0, a.Y);
            var pb = new Vector3(c.X, y0, c.Y);
            var pc = new Vector3(c.X, y1, c.Y);
            var pd = new Vector3(a.X, y1, a.Y);
            // stena = 2 trojuholníky, UV v metroch (fasáda sa opakuje po 3 m)
            float u0 = dist / 3f, u1 = (dist + len) / 3f;
            float v0 = 0, v1 = (y1 - y0) / 3f;
            var nrm = new Vector3(-(c.Y - a.Y), 0, c.X - a.X).Normalized();
            Quad(st, pa, pb, pc, pd, nrm, u0, u1, v0, v1, tint);
            collision.Add(pa); collision.Add(pb); collision.Add(pc);
            collision.Add(pa); collision.Add(pc); collision.Add(pd);
            dist += len;
        }
    }

    private static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n,
                             float u0, float u1, float v0, float v1, Color tint)
    {
        // a=bl, b=br, c=tr, d=tl
        Vert(st, a, n, new Vector2(u0, v1), tint);
        Vert(st, b, n, new Vector2(u1, v1), tint);
        Vert(st, c, n, new Vector2(u1, v0), tint);
        Vert(st, a, n, new Vector2(u0, v1), tint);
        Vert(st, c, n, new Vector2(u1, v0), tint);
        Vert(st, d, n, new Vector2(u0, v0), tint);
    }

    private static void Vert(SurfaceTool st, Vector3 p, Vector3 n, Vector2 uv, Color c)
    {
        st.SetNormal(n);
        st.SetUV(uv);
        st.SetColor(c);
        st.AddVertex(p);
    }

    // ---------- strechy ----------
    private static void AppendPitchedRoof(SurfaceTool st, BuildingData b, float y, float ratio)
    {
        float w = b.W + 0.7f, d = b.D + 0.7f;
        float rh = Mathf.Clamp(Mathf.Min(w, d) * ratio, 1.2f, 5.0f);
        Vector3 Local(float lx, float ly, float lz)
        {
            float ca = Mathf.Cos(b.Angle), sa = Mathf.Sin(b.Angle);
            return new Vector3(b.ObBCenter.X + lx * ca - lz * sa, ly, b.ObBCenter.Y + lx * sa + lz * ca);
        }
        var col = new Color(0.36f, 0.19f, 0.14f);
        var nrm = new Vector3(0, 1, 0);
        if (w >= d)
        {
            // hrebeň pozdĺž X
            var e0 = Local(-w / 2, y, d / 2); var e1 = Local(w / 2, y, d / 2);
            var r0 = Local(-w / 2, y + rh, 0); var r1 = Local(w / 2, y + rh, 0);
            var e2 = Local(-w / 2, y, -d / 2); var e3 = Local(w / 2, y, -d / 2);
            Quad(st, e0, e1, r1, r0, nrm, 0, w / 3, 0, 1, col);
            Quad(st, e3, e2, r0, r1, nrm, 0, w / 3, 0, 1, col);
            Tri(st, e0, r0, e2, col); Tri(st, e1, e3, r1, col);
        }
        else
        {
            var e0 = Local(w / 2, y, -d / 2); var e1 = Local(w / 2, y, d / 2);
            var r0 = Local(0, y + rh, -d / 2); var r1 = Local(0, y + rh, d / 2);
            var e2 = Local(-w / 2, y, -d / 2); var e3 = Local(-w / 2, y, d / 2);
            Quad(st, e0, e1, r1, r0, nrm, 0, d / 3, 0, 1, col);
            Quad(st, e3, e2, r0, r1, nrm, 0, d / 3, 0, 1, col);
            Tri(st, e1, e0, r0, col); Tri(st, e2, e3, r1, col);
        }
    }

    private static void AppendFlatRoof(SurfaceTool st, BuildingData b, float y, bool parapet)
    {
        float w = b.W, d = b.D;
        float ca = Mathf.Cos(b.Angle), sa = Mathf.Sin(b.Angle);
        Vector3 P(float lx, float lz) => new(b.ObBCenter.X + lx * ca - lz * sa, y + 0.15f, b.ObBCenter.Y + lx * sa + lz * ca);
        var col = new Color(0.28f, 0.28f, 0.29f);
        var a = P(-w / 2, -d / 2); var c = P(w / 2, -d / 2); var dd = P(w / 2, d / 2); var e = P(-w / 2, d / 2);
        Tri(st, a, c, dd, col); Tri(st, a, dd, e, col);
        if (parapet)
        {
            float ph = 0.8f;
            var pcol = new Color(0.62f, 0.58f, 0.52f);
            var n = new Vector3(0, 1, 0);
            Box(st, new Vector3(b.ObBCenter.X, y + ph / 2, b.ObBCenter.Y), new Vector3(w / 2, ph / 2, 0.18f), b.Angle, pcol);
            Box(st, new Vector3(b.ObBCenter.X, y + ph / 2, b.ObBCenter.Y), new Vector3(0.18f, ph / 2, d / 2), b.Angle, pcol);
        }
    }

    private static void Tri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        var n = (b - a).Cross(c - a).Normalized();
        if (n.Y < 0) n = -n;
        Vert(st, a, n, new Vector2(a.X * 0.2f, a.Z * 0.2f), col);
        Vert(st, b, n, new Vector2(b.X * 0.2f, b.Z * 0.2f), col);
        Vert(st, c, n, new Vector2(c.X * 0.2f, c.Z * 0.2f), col);
    }

    // ---------- balkóny ----------
    private static void AppendBalconies(SurfaceTool st, BuildingData b, float y0, float y1, Color tint)
    {
        int floors = Mathf.FloorToInt((y1 - y0) / 3f);
        int cols = Mathf.FloorToInt(Mathf.Max(b.W, b.D) / 3.2f);
        if (floors < 2 || cols < 1) return;
        int total = 0;
        for (int f = 1; f < floors && total < 4000; f++)
        {
            for (int c = 0; c < cols && total < 4000; c += 2)
            {
                float along = (c - (cols - 1) * 0.5f) * 3.2f;
                float side = b.D * 0.5f + 0.9f;
                var local = new Vector3(along, y0 + f * 3f, side);
                var center = new Vector3(b.ObBCenter.X, 0, b.ObBCenter.Y);
                var rot = new Basis(Vector3.Up, -b.Angle);
                var world = center + rot * local;
                Box(st, world, new Vector3(1.1f, 0.08f, 0.45f), b.Angle, tint.Darkened(0.12f));
                Box(st, world + new Vector3(0, 0.5f, 0.35f), new Vector3(1.1f, 0.5f, 0.04f), b.Angle, tint.Darkened(0.05f));
                total++;
            }
        }
    }

    private static void Box(SurfaceTool st, Vector3 center, Vector3 half, float angle, Color col)
    {
        var rot = new Basis(Vector3.Up, -angle);
        Vector3 P(float x, float y, float z) => center + rot * new Vector3(x * half.X, y * half.Y, z * half.Z);
        var n = rot * Vector3.Up;
        // vrch
        Quad(st, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), n, 0, 1, 0, 1, col);
        // boky
        Quad(st, P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), rot * Vector3.Back, 0, 1, 0, 1, col);
        Quad(st, P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), rot * Vector3.Forward, 0, 1, 0, 1, col);
    }

    // ---------- materiály ----------
    private static StandardMaterial3D ZoneMaterial(int zone)
    {
        var m = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.92f,
            Metallic = 0.0f,
        };
        m.AlbedoTexture = zone switch
        {
            1 => AssetTextures.PanelFacade(256, new Color(0.84f, 0.68f, 0.55f)),
            0 => AssetTextures.HouseFacade(256, new Color(0.90f, 0.87f, 0.79f)),
            3 => AssetTextures.HouseFacade(256, new Color(0.84f, 0.79f, 0.68f)),
            4 => AssetTextures.HouseFacade(256, new Color(0.82f, 0.84f, 0.80f)),
            _ => AssetTextures.PanelFacade(256, new Color(0.62f, 0.64f, 0.66f)),
        };
        m.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps;
        m.Uv1Triplanar = false;
        return m;
    }

    private static StandardMaterial3D RoofMaterial(int zone)
    {
        var m = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.85f,
        };
        return m;
    }
}
