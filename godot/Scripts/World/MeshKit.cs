using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Spoločný stavebný materiál pre procedurálne modely (chodci, zbrane, autá,
/// stromy, detaily budov). Drží pozície/normály/farby a ponúka primitívy so
/// smooth normálami — krabice samé o sebe vyzerali ako Lego, preto tu sú
/// zaoblené boxy, elipsoidy, rúry a loftované obrysy.
/// Súradnice: Y nahor, +Z dopredu (rovnako ako modely áut).
/// </summary>
public sealed class Geo
{
    public readonly List<Vector3> P = new();
    public readonly List<Vector3> N = new();
    public readonly List<Color> C = new();

    public int Count => P.Count;

    public void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        Vector3 n = (b - a).Cross(c - a);
        if (n.LengthSquared() > 1e-12f) n = n.Normalized();
        TriN(a, b, c, n, n, n, col);
    }

    public void TriN(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Color col)
    {
        P.Add(a); N.Add(na); C.Add(col);
        P.Add(b); N.Add(nb); C.Add(col);
        P.Add(c); N.Add(nc); C.Add(col);
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
    {
        Tri(a, b, c, col);
        Tri(a, c, d, col);
    }

    public void QuadN(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Color col)
    {
        TriN(a, b, c, n, n, n, col);
        TriN(a, c, d, n, n, n, col);
    }

    /// <summary>Štvoruholník s automatickým pretočením podľa normály (Godot = CCW).</summary>
    public void QuadFace(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Color col)
    {
        if ((b - a).Cross(c - a).Dot(n) < 0) (b, d) = (d, b);
        QuadN(a, b, c, d, n, col);
    }

    /// <summary>Trojuholník, ktorý si sám otočí vinutie tak, aby sedelo s normálami.</summary>
    public void TriAuto(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Color col)
    {
        if ((b - a).Cross(c - a).Dot(na + nb + nc) < 0)
        {
            (b, c) = (c, b);
            (nb, nc) = (nc, nb);
        }
        TriN(a, b, c, na, nb, nc, col);
    }

    /// <summary>Krabica so zrazenými hranami — každá stena má 4 vnútorné vrcholy.</summary>
    public void RoundedBox(Vector3 center, Vector3 size, Color col, float bevel = 0.12f)
    {
        Vector3 h = size * 0.5f;
        float t = Mathf.Min(Mathf.Min(h.X, h.Y), h.Z) * Mathf.Clamp(bevel, 0f, 0.45f);
        // 6 stien: +X, −X, +Y, −Y, +Z, −Z (vnútorný obdĺžnik so skosenou hranou)
        void Face(Vector3 n, Vector3 u, Vector3 v, float du, float dv)
        {
            Vector3 c0 = center + n * (h.X * Mathf.Abs(n.X) + h.Y * Mathf.Abs(n.Y) + h.Z * Mathf.Abs(n.Z));
            // ofset steny od stredu podľa normály (len jedna os je nenulová)
            c0 = center + new Vector3(n.X != 0 ? Mathf.Sign(n.X) * h.X : 0,
                                      n.Y != 0 ? Mathf.Sign(n.Y) * h.Y : 0,
                                      n.Z != 0 ? Mathf.Sign(n.Z) * h.Z : 0);
            Vector3 a = c0 - u * (du - t) - v * (dv - t);
            Vector3 b = c0 + u * (du - t) - v * (dv - t);
            Vector3 c = c0 + u * (du - t) + v * (dv - t);
            Vector3 d = c0 - u * (du - t) + v * (dv - t);
            // skosený lem: zmenšený obrys posunutý dovnútra
            Vector3 a2 = a - u * t - v * t - n * t;
            Vector3 b2 = b + u * t - v * t - n * t;
            Vector3 c2 = c + u * t + v * t - n * t;
            Vector3 d2 = d - u * t + v * t - n * t;
            QuadFace(a, b, c, d, n, col);
            QuadFace(a, a2, b2, b, (n - v).Normalized(), col);
            QuadFace(b, b2, c2, c, (n + u).Normalized(), col);
            QuadFace(c, c2, d2, d, (n + v).Normalized(), col);
            QuadFace(d, d2, a2, a, (n - u).Normalized(), col);
        }
        Face(Vector3.Right, Vector3.Forward, Vector3.Up, h.Z, h.Y);
        Face(Vector3.Left, Vector3.Back, Vector3.Up, h.Z, h.Y);
        Face(Vector3.Up, Vector3.Right, Vector3.Forward, h.X, h.Z);
        Face(Vector3.Down, Vector3.Right, Vector3.Back, h.X, h.Z);
        Face(Vector3.Back, Vector3.Right, Vector3.Up, h.X, h.Y);
        Face(Vector3.Forward, Vector3.Left, Vector3.Up, h.X, h.Y);
    }

    /// <summary>Elipsoid s tvarovým exponentom (1 = guľa, &lt;1 = hranatejšie).</summary>
    public void Ellipsoid(Vector3 center, Vector3 radii, Color col, int lat = 10, int lon = 14,
                          float shape = 1f, float shade = 0.22f, float noise = 0f, float seed = 0f)
    {
        var pos = new List<Vector3>();
        var nrm = new List<Vector3>();
        for (int i = 0; i <= lat; i++)
        {
            float theta = Mathf.Pi * i / lat;
            for (int j = 0; j <= lon; j++)
            {
                float phi = Mathf.Tau * j / lon;
                float sx = Mathf.Sin(theta) * Mathf.Cos(phi);
                float sy = Mathf.Cos(theta);
                float sz = Mathf.Sin(theta) * Mathf.Sin(phi);
                float k = 1f;
                if (noise > 0f)
                    k += noise * (Mathf.Sin(phi * 2.7f + seed) * Mathf.Sin(theta * 3.1f + seed * 1.7f)
                        + 0.45f * Mathf.Sin(phi * 5.3f + theta * 4.1f + seed * 2.3f));
                float x = Mathf.Sign(sx) * Mathf.Pow(Mathf.Abs(sx), shape) * radii.X * k;
                float y = Mathf.Sign(sy) * Mathf.Pow(Mathf.Abs(sy), shape) * radii.Y * k;
                float z = Mathf.Sign(sz) * Mathf.Pow(Mathf.Abs(sz), shape) * radii.Z * k;
                pos.Add(center + new Vector3(x, y, z));
                nrm.Add(new Vector3(x / (radii.X * radii.X), y / (radii.Y * radii.Y), z / (radii.Z * radii.Z)).Normalized());
            }
        }
        int n = lon + 1;
        for (int i = 0; i < lat; i++)
            for (int j = 0; j < lon; j++)
            {
                int a = i * n + j, b = a + 1, c = a + n, d = c + 1;
                float k = Mathf.Lerp(1f - shade, 1f + shade * 0.35f, (pos[c].Y - center.Y + radii.Y) / (2f * radii.Y));
                Color cc = new(col.R * k, col.G * k, col.B * k, col.A);
                TriAuto(pos[a], pos[d], pos[c], nrm[a], nrm[d], nrm[c], cc);
                TriAuto(pos[a], pos[c], pos[b], nrm[a], nrm[c], nrm[b], cc);
            }
    }

    /// <summary>Rúra/kužeľ medzi dvoma bodmi s eliptickým prierezom.</summary>
    public void Tube(Vector3 a, Vector3 b, float ra, float rb, Color col, int seg = 10,
                     float edge = 0.5f, bool caps = true)
    {
        Vector3 axis = b - a;
        if (axis.LengthSquared() < 1e-10f) return;
        axis = axis.Normalized();
        Vector3 u = Mathf.Abs(axis.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up.Cross(axis).Normalized();
        Vector3 v = axis.Cross(u).Normalized();
        var pa = new Vector3[seg];
        var pb = new Vector3[seg];
        var na = new Vector3[seg];
        var nb = new Vector3[seg];
        float slope = (ra - rb) / Mathf.Max(1e-4f, (b - a).Length());
        for (int i = 0; i < seg; i++)
        {
            float t = Mathf.Tau * i / seg;
            Vector3 d = u * Mathf.Cos(t) + v * Mathf.Sin(t);
            pa[i] = a + d * ra;
            pb[i] = b + d * rb;
            na[i] = (d - axis * slope).Normalized();
            nb[i] = (d + axis * slope).Normalized();
        }
        for (int i = 0; i < seg; i++)
        {
            int j = (i + 1) % seg;
            TriAuto(pa[i], pa[j], pb[j], na[i], na[j], nb[j], col);
            TriAuto(pa[i], pb[j], pb[i], na[i], nb[j], nb[i], col);
        }
        if (caps)
        {
            for (int i = 0; i < seg; i++)
            {
                int j = (i + 1) % seg;
                TriAuto(a, pa[j], pa[i], -axis, -axis, -axis, col);
                TriAuto(b, pb[i], pb[j], axis, axis, axis, col);
            }
        }
    }

    /// <summary>Loftovaný zväzok pier (krivky tela): rings po Y s eliptickým prierezom.</summary>
    public void LoftY(IReadOnlyList<(float Y, float Rx, float Rz)> rings, Color col, int seg = 16,
                      float shape = 0.8f, bool caps = true)
    {
        int nr = rings.Count;
        if (nr < 2) return;
        var pos = new Vector3[nr, seg];
        var nrm = new Vector3[nr, seg];
        for (int r = 0; r < nr; r++)
        {
            var ring = rings[r];
            for (int i = 0; i < seg; i++)
            {
                float t = Mathf.Tau * i / seg;
                float cx = Mathf.Cos(t), sz = Mathf.Sin(t);
                pos[r, i] = new Vector3(
                    ring.Rx * Mathf.Sign(cx) * Mathf.Pow(Mathf.Abs(cx), shape),
                    ring.Y,
                    ring.Rz * Mathf.Sign(sz) * Mathf.Pow(Mathf.Abs(sz), shape));
                float nx = cx / Mathf.Max(1e-4f, ring.Rx);
                float nz = sz / Mathf.Max(1e-4f, ring.Rz);
                nrm[r, i] = new Vector3(nx, 0, nz).Normalized();
            }
        }
        for (int r = 0; r < nr - 1; r++)
            for (int i = 0; i < seg; i++)
            {
                int j = (i + 1) % seg;
                TriAuto(pos[r, i], pos[r, j], pos[r + 1, j], nrm[r, i], nrm[r, j], nrm[r + 1, j], col);
                TriAuto(pos[r, i], pos[r + 1, j], pos[r + 1, i], nrm[r, i], nrm[r + 1, j], nrm[r + 1, i], col);
            }
        if (caps)
        {
            Vector3 top = new(0, rings[nr - 1].Y, 0), bot = new(0, rings[0].Y, 0);
            for (int i = 0; i < seg; i++)
            {
                int j = (i + 1) % seg;
                TriAuto(top, pos[nr - 1, i], pos[nr - 1, j], Vector3.Up, Vector3.Up, Vector3.Up, col);
                TriAuto(bot, pos[0, j], pos[0, i], Vector3.Down, Vector3.Down, Vector3.Down, col);
            }
        }
    }

    /// <summary>Pridá inú geometriu s transformáciou (otočená rukoväť hlavne, hlaveň...).</summary>
    public void AppendTransformed(Geo src, Transform3D xf)
    {
        for (int i = 0; i < src.P.Count; i++)
        {
            P.Add(xf * src.P[i]);
            N.Add(xf.Basis * src.N[i]);
            C.Add(src.C[i]);
        }
    }

    public void AppendTo(SurfaceTool st)
    {
        for (int i = 0; i < P.Count; i++)
        {
            st.SetNormal(N[i]);
            st.SetColor(C[i]);
            st.AddVertex(P[i]);
        }
    }
}

public static class MeshKit
{
    /// <summary>Zloží ArrayMesh po povrchoch; prázdny povrch sa preskočí a index sa neposúva.</summary>
    public static ArrayMesh Commit(IReadOnlyList<(Geo G, Material M)> surfaces)
    {
        var mesh = new ArrayMesh();
        int surf = 0;
        foreach (var (g, m) in surfaces)
        {
            if (g == null || g.Count == 0) continue;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            g.AppendTo(st);
            st.Commit(mesh);
            if (m != null) mesh.SurfaceSetMaterial(surf, m);
            surf++;
        }
        return mesh;
    }

    public static StandardMaterial3D Mat(Color albedo, float roughness = 0.85f, float metallic = 0f)
        => new()
        {
            AlbedoColor = albedo,
            Roughness = roughness,
            Metallic = metallic,
        };
}
