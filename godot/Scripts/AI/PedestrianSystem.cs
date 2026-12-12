using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Chodci na chodníkoch (MultiMesh, jeden draw call). Pri streľbe alebo
/// priblížení hráča pešo utekajú; zásah ich na čas vyradí.
/// Port zjednodušenej časti src/ai/pedestrians.js.
/// </summary>
public partial class PedestrianSystem : Node3D
{
    private sealed class Ped
    {
        public int Road;
        public float T;
        public int Dir;
        public float Speed;
        public float Lat;
        public float Scale;
        public float Phase;
        public float Flee;
        public bool Alive = true;
        public float Respawn;
        public Vector2 Pos;
        public float Heading;
    }

    private const int Count = 64;
    private const float FleeRadius = 68f;
    private readonly List<Ped> _peds = new();
    private readonly RandomNumberGenerator _rng = new() { Seed = 424242 };
    private List<RoadLine> _roads = new();
    private HeightField _hf;
    private MultiMesh _mm;
    public bool Active;

    public void Init(HeightField hf, OsmMap map, Node3D parent)
    {
        _hf = hf;
        foreach (var r in map.Roads)
            if (r.Points.Count >= 2 && r.Width >= 3.0f) _roads.Add(r);
        if (_roads.Count == 0) return;

        var mmi = new MultiMeshInstance3D
        {
            Name = "Chodci",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = BuildPedMesh(),
            InstanceCount = Count,
        };
        mmi.Multimesh = _mm;
        mmi.MaterialOverride = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.85f,
        };
        parent.AddChild(mmi);

        var shirt = new[]
        {
            new Color(0.72f, 0.20f, 0.18f), new Color(0.16f, 0.30f, 0.55f),
            new Color(0.20f, 0.45f, 0.25f), new Color(0.85f, 0.75f, 0.25f),
            new Color(0.55f, 0.30f, 0.55f), new Color(0.85f, 0.85f, 0.82f),
            new Color(0.25f, 0.25f, 0.28f), new Color(0.85f, 0.45f, 0.15f),
        };
        for (int i = 0; i < Count; i++)
        {
            var p = new Ped();
            Respawn(p);
            _peds.Add(p);
            _mm.SetInstanceColor(i, shirt[i % shirt.Length]);
        }
    }

    private void Respawn(Ped p)
    {
        p.Road = _rng.RandiRange(0, _roads.Count - 1);
        var pts = _roads[p.Road].Points;
        p.T = _rng.RandfRange(0, pts.Count - 1.01f);
        p.Dir = _rng.Randf() < 0.5f ? 1 : -1;
        p.Speed = _rng.RandfRange(1.1f, 1.8f);
        p.Lat = (_rng.Randf() < 0.5f ? -1 : 1) * (_roads[p.Road].Width + 2.2f + _rng.Randf() * 1.5f);
        p.Scale = _rng.RandfRange(0.92f, 1.08f);
        p.Phase = _rng.Randf() * Mathf.Tau;
        p.Flee = 0;
        p.Alive = true;
        p.Respawn = 0;
    }

    public void SetActive(bool on)
    {
        Active = on;
        if (Visible != on) Visible = on;
    }

    public void Update(float dt, Vector3 focus)
    {
        if (_mm == null || !Active) return;
        Vector2 fp = new(focus.X, focus.Z);
        for (int i = 0; i < _peds.Count; i++)
        {
            var p = _peds[i];
            if (!p.Alive)
            {
                p.Respawn -= dt;
                if (p.Respawn <= 0) Respawn(p);
                else { _mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero)); continue; }
            }
            var pts = _roads[p.Road].Points;
            p.Phase += dt * (p.Flee > 0 ? 11f : 6f);

            if (p.Flee > 0)
            {
                p.Flee -= dt;
                Vector2 away = (p.Pos - fp);
                if (away.LengthSquared() < 0.01f) away = Vector2.Right;
                p.Pos += away.Normalized() * (4.2f * dt);
                p.Heading = Mathf.Atan2(away.X, away.Y);
                if (p.Flee <= 0)
                {
                    // vráť sa na najbližšiu cestu
                    int best = p.Road;
                    float bd = float.MaxValue;
                    for (int r = 0; r < _roads.Count; r++)
                    {
                        var q = _roads[r].Points;
                        for (int k = 0; k < q.Count; k += 6)
                        {
                            float d = q[k].DistanceSquaredTo(p.Pos);
                            if (d < bd) { bd = d; best = r; }
                        }
                    }
                    p.Road = best;
                    p.T = 0;
                    for (int k = 0; k < _roads[best].Points.Count; k++)
                        if (_roads[best].Points[k].DistanceSquaredTo(p.Pos) < bd) { bd = _roads[best].Points[k].DistanceSquaredTo(p.Pos); p.T = k; }
                }
            }
            else
            {
                if (fp.DistanceTo(p.Pos) < FleeRadius * 0.35f) p.Flee = Mathf.Max(p.Flee, 1.2f);
                p.T += p.Dir * p.Speed * dt / Mathf.Max(0.5f, pts[Mathf.Clamp((int)p.T, 0, pts.Count - 2)].DistanceTo(pts[Mathf.Clamp((int)p.T + 1, 0, pts.Count - 1)]));
                if (p.T <= 0.02f || p.T >= pts.Count - 1.02f)
                {
                    p.Dir = -p.Dir;
                    p.T = Mathf.Clamp(p.T, 0.02f, pts.Count - 1.02f);
                }
                int idx = Mathf.Clamp((int)p.T, 0, pts.Count - 2);
                Vector2 a = pts[idx].Lerp(pts[idx + 1], p.T - idx);
                Vector2 dir = (pts[idx + 1] - pts[idx]).Normalized() * p.Dir;
                Vector2 side = new(-dir.Y, dir.X);
                p.Pos = a + side * p.Lat;
                p.Heading = Mathf.Atan2(dir.X, dir.Y);
            }

            float y = _hf.GetHeight(p.Pos.X, p.Pos.Y);
            float bob = Mathf.Abs(Mathf.Sin(p.Phase)) * 0.05f;
            var basis = new Basis(Vector3.Up, p.Heading).Scaled(Vector3.One * p.Scale);
            _mm.SetInstanceTransform(i, new Transform3D(basis, new Vector3(p.Pos.X, y + bob, p.Pos.Y)));
        }
    }

    public void Flee(Vector2 origin)
    {
        foreach (var p in _peds)
            if (p.Alive && p.Pos.DistanceTo(origin) < FleeRadius) p.Flee = Mathf.Max(p.Flee, 5f);
    }

    /// <summary>Lúč proti telu chodca. Vráti najbližší zásah.</summary>
    public bool Raycast(Vector3 origin, Vector3 dir, float range, out Vector3 hit, out int index)
    {
        hit = Vector3.Zero;
        index = -1;
        float best = range;
        for (int i = 0; i < _peds.Count; i++)
        {
            var p = _peds[i];
            if (!p.Alive) continue;
            float py = _hf.GetHeight(p.Pos.X, p.Pos.Y);
            Vector3 center = new(p.Pos.X, py + 0.95f, p.Pos.Y);
            float d = RaySphere(origin, dir, center, 0.45f);
            if (d >= 0 && d < best) { best = d; index = i; }
            // hlava
            Vector3 head = new(p.Pos.X, py + 1.62f, p.Pos.Y);
            d = RaySphere(origin, dir, head, 0.22f);
            if (d >= 0 && d < best) { best = d; index = i; }
        }
        if (index < 0) return false;
        hit = origin + dir * best;
        return true;
    }

    private static float RaySphere(Vector3 o, Vector3 d, Vector3 c, float r)
    {
        Vector3 oc = o - c;
        float b = oc.Dot(d);
        float cc = oc.Dot(oc) - r * r;
        float disc = b * b - cc;
        if (disc < 0) return -1;
        float t = -b - Mathf.Sqrt(disc);
        return t >= 0 ? t : -1;
    }

    public void Hit(int index)
    {
        if (index < 0 || index >= _peds.Count) return;
        var p = _peds[index];
        if (!p.Alive) return;
        p.Alive = false;
        p.Respawn = 14f;
        Flee(p.Pos);
    }

    private static ArrayMesh BuildPedMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var shirt = new Color(1, 1, 1);
        var pants = new Color(0.30f, 0.30f, 0.34f);
        var skin = new Color(0.85f, 0.66f, 0.50f);
        var shoe = new Color(0.12f, 0.12f, 0.13f);
        Box(st, new Vector3(0.44f, 0.55f, 0.26f), new Vector3(0, 1.18f, 0), shirt);
        Box(st, new Vector3(0.16f, 0.52f, 0.18f), new Vector3(-0.11f, 0.52f, 0), pants);
        Box(st, new Vector3(0.16f, 0.52f, 0.18f), new Vector3(0.11f, 0.52f, 0), pants);
        Box(st, new Vector3(0.12f, 0.55f, 0.14f), new Vector3(-0.29f, 1.15f, 0), shirt);
        Box(st, new Vector3(0.12f, 0.55f, 0.14f), new Vector3(0.29f, 1.15f, 0), shirt);
        Box(st, new Vector3(0.18f, 0.10f, 0.28f), new Vector3(-0.11f, 0.06f, 0.05f), shoe);
        Box(st, new Vector3(0.18f, 0.10f, 0.28f), new Vector3(0.11f, 0.06f, 0.05f), shoe);
        var head = new SphereMesh { Radius = 0.15f, Height = 0.30f, RadialSegments = 8, Rings = 5 };
        st.AppendFrom(head, 0, new Transform3D(Basis.Identity, new Vector3(0, 1.60f, 0)));
        var m = st.Commit();
        // hlava má kožovú farbu: nastavíme ju ako druhú surface
        var outMesh = new ArrayMesh();
        outMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, m.SurfaceGetArrays(0));
        return outMesh;
    }

    private static void Box(SurfaceTool st, Vector3 size, Vector3 center, Color color)
    {
        Vector3 h = size * 0.5f;
        Vector3[] c =
        {
            center + new Vector3(-h.X, -h.Y, -h.Z), center + new Vector3(h.X, -h.Y, -h.Z),
            center + new Vector3(h.X, -h.Y, h.Z), center + new Vector3(-h.X, -h.Y, h.Z),
            center + new Vector3(-h.X, h.Y, -h.Z), center + new Vector3(h.X, h.Y, -h.Z),
            center + new Vector3(h.X, h.Y, h.Z), center + new Vector3(-h.X, h.Y, h.Z),
        };
        void Q(int a, int b, int cc, int d, Vector3 n)
        {
            V(st, c[a], n, color); V(st, c[b], n, color); V(st, c[cc], n, color);
            V(st, c[a], n, color); V(st, c[cc], n, color); V(st, c[d], n, color);
        }
        Q(0, 1, 2, 3, Vector3.Down);
        Q(4, 7, 6, 5, Vector3.Up);
        Q(0, 4, 5, 1, Vector3.Forward);
        Q(3, 2, 6, 7, Vector3.Back);
        Q(0, 3, 7, 4, Vector3.Left);
        Q(1, 5, 6, 2, Vector3.Right);
    }

    private static void V(SurfaceTool st, Vector3 p, Vector3 n, Color c)
    {
        st.SetNormal(n); st.SetColor(c); st.AddVertex(p);
    }
}
