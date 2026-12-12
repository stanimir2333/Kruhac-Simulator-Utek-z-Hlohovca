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
            float r = Mathf.Max(c.HalfW, c.HalfD) + 4;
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

    /// <summary>Vytlačí kruh (p, radius) z budov v rozsahu výšok. Vráti max. prienik.</summary>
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
                Vector2 d = p - c.Center;
                float ca = Mathf.Cos(c.Angle), sa = Mathf.Sin(c.Angle);
                float lx = d.X * ca + d.Y * sa;
                float lz = -d.X * sa + d.Y * ca;
                float ex = c.HalfW + radius, ez = c.HalfD + radius;
                if (Mathf.Abs(lx) >= ex || Mathf.Abs(lz) >= ez) continue;
                float penX = ex - Mathf.Abs(lx), penZ = ez - Mathf.Abs(lz);
                float px = 0, pz = 0;
                if (penX < penZ) px = Mathf.Sign(lx) * penX; else pz = Mathf.Sign(lz) * penZ;
                p += new Vector2(px * ca - pz * sa, px * sa + pz * ca);
                worst = Mathf.Max(worst, Mathf.Min(penX, penZ));
                moved = true;
            }
            if (!moved) break;
        }
        return worst;
    }
}
