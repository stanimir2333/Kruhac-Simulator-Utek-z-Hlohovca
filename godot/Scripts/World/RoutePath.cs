using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Trasa 513 ako centripetálna Catmull-Rom krivka (rovnaké správanie ako
/// THREE.CatmullRomCurve3 v src/world/roads.js:buildRoute), prevzorkovaná na
/// 1601 ekvidistantných bodov. Drží aj preškálované staničenia mosta/ulíc.
/// </summary>
public sealed class RoutePath
{
    public readonly Vector2[] Points = new Vector2[GameConfig.RouteSamples + 1];
    public readonly float[] Heading = new float[GameConfig.RouteSamples + 1];
    public float Length { get; private set; } = 1f;
    public float BridgeS0 { get; private set; }
    public float BridgeS1 { get; private set; }
    public float BridgeLen { get; private set; }
    public readonly List<StreetName> StreetsScaled = new();
    public readonly List<float> RoundaboutS = new();

    // obálky blokov bodov trasy pre rýchle NearestS (blok = 64 vzoriek, krok 2)
    private const int NearBlock = 64;
    private Rect2[] _nearBox = System.Array.Empty<Rect2>();
    private float[] _nearLb = System.Array.Empty<float>();

    public RoutePath(IReadOnlyList<Vector2> control, float osmLength, Vector3 bridge,
                     IEnumerable<StreetName> streets, IEnumerable<Roundabout> roundabouts)
    {
        if (control.Count < 2) throw new ArgumentException("trasa potrebuje aspoň 2 body");
        BuildSpaced(control);
        BuildNearestIndex();
        float k = Length / Mathf.Max(1f, osmLength);
        BridgeS0 = bridge.X * k;
        BridgeS1 = bridge.Y * k;
        BridgeLen = bridge.Z;
        if (streets != null)
            foreach (var s in streets) StreetsScaled.Add(new StreetName { S0 = s.S0 * k, S1 = s.S1 * k, Name = s.Name });
        if (roundabouts != null)
            foreach (var r in roundabouts) RoundaboutS.Add(r.S * k);
    }

    private void BuildSpaced(IReadOnlyList<Vector2> ctrl)
    {
        // 1) husté vzorky po segmentoch (centripetálna Catmull-Rom)
        var dense = new List<Vector2>();
        int n = ctrl.Count;
        for (int i = 0; i < n - 1; i++)
        {
            Vector2 p0 = ctrl[Math.Max(0, i - 1)];
            Vector2 p1 = ctrl[i];
            Vector2 p2 = ctrl[i + 1];
            Vector2 p3 = ctrl[Math.Min(n - 1, i + 2)];
            for (int k = 0; k < 24; k++)
                dense.Add(CatmullRom(p0, p1, p2, p3, k / 24f));
        }
        dense.Add(ctrl[n - 1]);

        // 2) kumulatívne dĺžky
        var cum = new float[dense.Count];
        for (int i = 1; i < dense.Count; i++)
            cum[i] = cum[i - 1] + dense[i].DistanceTo(dense[i - 1]);
        Length = Mathf.Max(1f, cum[^1]);

        // 3) ekvidistantné prevzorkovanie na 1601 bodov
        int src = 0;
        for (int i = 0; i <= GameConfig.RouteSamples; i++)
        {
            float target = Length * i / GameConfig.RouteSamples;
            while (src < dense.Count - 2 && cum[src + 1] < target) src++;
            float span = cum[src + 1] - cum[src];
            float t = span > 1e-5f ? (target - cum[src]) / span : 0f;
            Points[i] = dense[src].Lerp(dense[src + 1], Mathf.Clamp(t, 0f, 1f));
        }

        // 4) kurzy + rozbalenie + kĺzavý priemer (ako buildRoute)
        var raw = new float[GameConfig.RouteSamples + 1];
        for (int i = 0; i <= GameConfig.RouteSamples; i++)
        {
            int a = Math.Max(0, i - 1), b = Math.Min(GameConfig.RouteSamples, i + 1);
            raw[i] = Mathf.Atan2(Points[b].X - Points[a].X, Points[b].Y - Points[a].Y);
        }
        var unwrapped = new float[GameConfig.RouteSamples + 1];
        float prev = raw[0];
        unwrapped[0] = prev;
        for (int i = 1; i <= GameConfig.RouteSamples; i++)
        {
            float d = raw[i] - prev;
            if (d > Mathf.Pi) d -= Mathf.Pi * 2;
            else if (d < -Mathf.Pi) d += Mathf.Pi * 2;
            prev += d;
            unwrapped[i] = prev;
        }
        for (int i = 0; i <= GameConfig.RouteSamples; i++)
        {
            float sum = 0; int c = 0;
            for (int j = Math.Max(0, i - 4); j <= Math.Min(GameConfig.RouteSamples, i + 4); j++) { sum += unwrapped[j]; c++; }
            Heading[i] = sum / c;
        }
    }

    private static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        float t0 = 0f;
        float t1 = t0 + Mathf.Sqrt(p0.DistanceTo(p1));
        float t2 = t1 + Mathf.Sqrt(p1.DistanceTo(p2));
        float t3 = t2 + Mathf.Sqrt(p2.DistanceTo(p3));
        if (t1 <= t0) t1 = t0 + 1e-4f;
        if (t2 <= t1) t2 = t1 + 1e-4f;
        if (t3 <= t2) t3 = t2 + 1e-4f;
        float tt = Mathf.Lerp(t1, t2, t);

        Vector2 a1 = (t1 - tt) / (t1 - t0) * p0 + (tt - t0) / (t1 - t0) * p1;
        Vector2 a2 = (t2 - tt) / (t2 - t1) * p1 + (tt - t1) / (t2 - t1) * p2;
        Vector2 a3 = (t3 - tt) / (t3 - t2) * p2 + (tt - t2) / (t3 - t2) * p3;
        Vector2 b1 = (t2 - tt) / (t2 - t0) * a1 + (tt - t0) / (t2 - t0) * a2;
        Vector2 b2 = (t3 - tt) / (t3 - t1) * a2 + (tt - t1) / (t3 - t1) * a3;
        return (t2 - tt) / (t2 - t1) * b1 + (tt - t1) / (t2 - t1) * b2;
    }

    public float HeadingAt(float s)
    {
        float f = Mathf.Clamp(s / Length * GameConfig.RouteSamples, 0, GameConfig.RouteSamples - 1);
        int i = (int)f;
        float t = f - i;
        float d = Heading[i + 1] - Heading[i];
        if (d > Mathf.Pi) d -= Mathf.Pi * 2; else if (d < -Mathf.Pi) d += Mathf.Pi * 2;
        return Heading[i] + d * t;
    }

    public Vector2 PointAt(float s)
    {
        float f = Mathf.Clamp(s / Length * GameConfig.RouteSamples, 0, GameConfig.RouteSamples - 1);
        int i = (int)f;
        return Points[i].Lerp(Points[i + 1], f - i);
    }

    /// <summary>Pozícia na trase + laterálny posun. Rovnaká konvencia ako routePose().</summary>
    public Vector2 Pose(float s, float lat, out float heading)
    {
        heading = HeadingAt(s);
        Vector2 c = PointAt(s);
        return new Vector2(c.X + (-Mathf.Cos(heading)) * lat, c.Y + Mathf.Sin(heading) * lat);
    }

    private void BuildNearestIndex()
    {
        int n = GameConfig.RouteSamples + 1;
        int blocks = (n + NearBlock - 1) / NearBlock;
        _nearBox = new Rect2[blocks];
        _nearLb = new float[blocks];
        for (int b = 0; b < blocks; b++)
        {
            int i0 = b * NearBlock, i1 = Math.Min(n - 1, i0 + NearBlock - 1);
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = i0; i <= i1; i += 2)
            {
                var p = Points[i];
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }
            _nearBox[b] = new Rect2(minX, minY, maxX - minX, maxY - minY);
        }
    }

    /// <summary>Najbližší bod trasy. Rovnaký výsledok ako pôvodný sken každého
    /// druhého bodu, ale bloky ďaleko od bodu preskočí podľa dolnej medze
    /// vzdialenosti k obálke bloku (blízko trasy stačí prejsť 1–2 bloky).</summary>
    public float NearestS(Vector2 p)
    {
        int blocks = _nearBox.Length;
        for (int b = 0; b < blocks; b++)
        {
            var box = _nearBox[b];
            float dx = p.X < box.Position.X ? box.Position.X - p.X : (p.X > box.End.X ? p.X - box.End.X : 0f);
            float dy = p.Y < box.Position.Y ? box.Position.Y - p.Y : (p.Y > box.End.Y ? p.Y - box.End.Y : 0f);
            _nearLb[b] = dx * dx + dy * dy;
        }
        int best = -1;
        float bd = float.MaxValue;
        for (int b = 0; b < blocks; b++)
        {
            if (_nearLb[b] > bd) continue;
            int i0 = b * NearBlock, i1 = Math.Min(GameConfig.RouteSamples, i0 + NearBlock - 1);
            for (int i = i0; i <= i1; i += 2)
            {
                float d = Points[i].DistanceSquaredTo(p);
                if (d < bd) { bd = d; best = i; }
            }
        }
        if (best < 0) return 0f;
        int lo = Math.Max(0, best - 2), hi = Math.Min(GameConfig.RouteSamples, best + 2);
        for (int i = lo; i <= hi; i++)
        {
            float d = Points[i].DistanceSquaredTo(p);
            if (d < bd) { bd = d; best = i; }
        }
        return best * Length / GameConfig.RouteSamples;
    }

    public float LateralAt(float s, Vector2 p)
    {
        float h = HeadingAt(s);
        Vector2 c = PointAt(s);
        Vector2 right = new(-Mathf.Cos(h), Mathf.Sin(h));
        return (p - c).Dot(right);
    }
}
