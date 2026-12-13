using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Priestorová mriežka OBB kolízií budov, zdieľaná autom aj peším hráčom.
/// Query vráti najbližšie budovy a <see cref="Resolve"/> vytlačí kruh von.
/// </summary>
public sealed class BuildingGrid
{
    public const float CellSize = 80f;
    private readonly Dictionary<long, List<int>> _cells = new();
    private readonly List<BuildingCollider> _items;

    public BuildingGrid(List<BuildingCollider> items)
    {
        _items = items;
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i];
            // opisný polomer (nie max. polovička): otočená dlhá budova má
            // obálku väčšiu než HalfW, inak by chýbala v rohových bunkách
            float r = Mathf.Sqrt(c.HalfW * c.HalfW + c.HalfD * c.HalfD) + 4;
            int x0 = Mathf.FloorToInt((c.Center.X - r) / CellSize);
            int x1 = Mathf.FloorToInt((c.Center.X + r) / CellSize);
            int z0 = Mathf.FloorToInt((c.Center.Y - r) / CellSize);
            int z1 = Mathf.FloorToInt((c.Center.Y + r) / CellSize);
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

    /// <summary>Vytlačí kruh (p, radius) z budov v rozsahu výšok. Vráti max. prienik.
    /// Kolízia ide po skutočnom pôdoryse (Poly), takže sedí s vykreslenými stenami
    /// aj pri L-tvaroch a dvoroch; OBB je len širokopásmový filter.</summary>
    public float Resolve(ref Vector2 p, float radius, float bottom, float top)
    {
        float worst = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            int cx = Mathf.FloorToInt(p.X / CellSize), cz = Mathf.FloorToInt(p.Y / CellSize);
            if (!_cells.TryGetValue(Key(cx, cz), out var list)) break;
            bool moved = false;
            foreach (int i in list)
            {
                var c = _items[i];
                if (top < c.Bottom || bottom > c.Top) continue;
                // OBB širokopásmový test (obálka je o niečo väčšia než pôdorys)
                Vector2 d = p - c.Center;
                float ca = Mathf.Cos(c.Angle), sa = Mathf.Sin(c.Angle);
                float lx = d.X * ca + d.Y * sa;
                float lz = -d.X * sa + d.Y * ca;
                float ex = c.HalfW + radius + 1.0f, ez = c.HalfD + radius + 1.0f;
                if (Mathf.Abs(lx) >= ex || Mathf.Abs(lz) >= ez) continue;

                if (c.Poly != null && c.Poly.Length >= 3)
                {
                    if (ResolveCirclePoly(ref p, c.Poly, radius, out float pen))
                    {
                        worst = Mathf.Max(worst, pen);
                        moved = true;
                    }
                }
                else
                {
                    float penX = ex - radius - Mathf.Abs(lx), penZ = ez - radius - Mathf.Abs(lz);
                    if (penX <= 0 || penZ <= 0) continue;
                    float px = 0, pz = 0;
                    if (penX < penZ) px = Mathf.Sign(lx) * penX; else pz = Mathf.Sign(lz) * penZ;
                    p += new Vector2(px * ca - pz * sa, px * sa + pz * ca);
                    worst = Mathf.Max(worst, Mathf.Min(penX, penZ));
                    moved = true;
                }
            }
            if (!moved) break;
        }
        return worst;
    }

    /// <summary>Kruh vs. ľubovoľný (aj nekonvexný) polygón. Ak je stred dnu, vytlačí
    /// ho von za najbližšiu hranu; ak je vonku, ale bližšie než radius, odtlačí.
    /// Upraví p a vráti prienik.</summary>
    private static bool ResolveCirclePoly(ref Vector2 p, Vector2[] poly, float radius, out float pen)
    {
        pen = 0;
        int n = poly.Length;
        float bestD2 = float.MaxValue;
        Vector2 bestQ = p;
        bool inside = false;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            Vector2 a = poly[j], b = poly[i];
            // ray crossing (inside test)
            if ((b.Y > p.Y) != (a.Y > p.Y) &&
                p.X < (a.X - b.X) * (p.Y - b.Y) / (a.Y - b.Y) + b.X)
                inside = !inside;
            // najbližší bod na hrane
            Vector2 ab = b - a;
            float l2 = ab.LengthSquared();
            float t = l2 > 1e-9f ? Mathf.Clamp((p - a).Dot(ab) / l2, 0f, 1f) : 0f;
            Vector2 q = a + ab * t;
            float d2 = (p - q).LengthSquared();
            if (d2 < bestD2) { bestD2 = d2; bestQ = q; }
        }
        float dist = Mathf.Sqrt(bestD2);
        if (inside)
        {
            Vector2 dir = dist > 1e-4f ? (bestQ - p) / dist : new Vector2(1, 0);
            p = bestQ + dir * radius;
            pen = dist + radius;
            return true;
        }
        if (dist >= radius) return false;
        Vector2 outDir = dist > 1e-4f ? (p - bestQ) / dist : new Vector2(1, 0);
        p = bestQ + outDir * radius;
        pen = radius - dist;
        return true;
    }
}
