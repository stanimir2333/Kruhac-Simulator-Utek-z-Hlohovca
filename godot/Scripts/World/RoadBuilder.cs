using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Cesty, trasa 513, chodníky, kruháče, železnica, zábradlia a zvodidlá.
/// Geometria ide do ChunkBatch buniek po 300 m (WorldCulling) — za doľahom
/// a za kamerou sa nič nevykresľuje.
/// Port src/world/roads.js (geometria pásov, šírky z OSM).
/// </summary>
public static class RoadBuilder
{
    // Zdieľané s StreetProps — ozdobné stĺpiky mosta sedia na tej istej línii.
    public const float BridgeRailLat = 5.34f;
    public const float BridgeRailPostSpacing = 2.4f;
    public const float WalkSurfaceLift = 0.31f;

    private const float GuardLat = 5.70f;
    private const float GuardScanStep = 2f;
    private const float GuardPostSpacing = 4f;
    private static readonly (float D, float Y)[] GuardBeamProfile =
    {
        (0.000f, 0.780f),
        (0.055f, 0.725f),
        (0.020f, 0.625f),
        (0.055f, 0.525f),
        (0.000f, 0.470f),
    };

    public static void Build(HeightField hf, OsmMap map, RoutePath route, Node3D parent)
    {
        var asphalt = new ChunkBatch();
        var islandSt = new ChunkBatch();
        var routeSt = new ChunkBatch();
        var walkSt = new ChunkBatch();
        var dirtSt = new ChunkBatch();
        var railSt = new ChunkBatch();
        var metalSt = new ChunkBatch();
        var curbSt = new ChunkBatch();
        var railingSt = new ChunkBatch();
        var guardSt = new ChunkBatch();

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
        // 3) trasa 513 + chodníky + zábradlia a zvodidlá
        BuildRoute(hf, route, routeSt, walkSt, curbSt);
        BuildBridgeRailing(hf, route, railingSt);
        // 4) kruháče: asfaltový prstenec + vyvýšený zelený ostrov s obrubníkom
        foreach (var rb in map.Rounds)
        {
            BuildRoundabout(hf, rb, asphalt, islandSt, curbSt);
            BuildRoundaboutRailing(hf, rb, railingSt);
        }
        BuildRouteGuardrails(hf, route, map, guardSt);
        // 5) železnica
        foreach (var rl in map.Rails) BuildRail(hf, rl, railSt, metalSt);

        AddMesh(parent, "Cesty", asphalt, AsphaltMaterial());
        AddMesh(parent, "Trasa513", routeSt, RouteMaterial());
        AddMesh(parent, "Chodníky", walkSt, WalkMaterial());
        AddMesh(parent, "PoľnéCesty", dirtSt, DirtMaterial());
        AddMesh(parent, "Ostrovčeky", islandSt, IslandMaterial());
        AddMesh(parent, "Železnica", railSt, RailBallastMaterial());
        AddMesh(parent, "Koľajnice", metalSt, MetalMaterial());
        AddMesh(parent, "Obrubníky", curbSt, CurbMaterial());
        AddMesh(parent, "Zábradlia", railingSt, RailingMaterial());
        AddMesh(parent, "Zvodidlá", guardSt, GuardrailMaterial());
        GD.Print($"[cesty] {map.Roads.Count} ciest z OSM · {roadQuads} segmentov");
    }

    private static void AddMesh(Node3D parent, string name, ChunkBatch st, Material mat)
        => st.CommitAll(parent, name, mat);

    // ---------- pás pozdĺž polyline ----------
    /// <summary>Pás vozovky pozdĺž polyline. Výška sa počíta v KAŽDOM rohu
    /// zvlášť (nie z výšky stredovej čiary) a priečne aj pozdĺžne je rozdelený —
    /// inak sa široké alebo dlhé úseky na svahu vznášali nad terénom.</summary>
    private static void Ribbon(ChunkBatch st, IReadOnlyList<Vector2> pts, float halfW,
                               Func<Vector2, float> yAt, float uMeters, float vMeters)
    {
        if (pts.Count < 2) return;
        int nPts = pts.Count;
        // smer v každom bode z okolitých bodov (hladké napojenie segmentov)
        var frames = new Vector2[nPts];
        for (int i = 0; i < nPts; i++)
        {
            Vector2 a = pts[Math.Max(0, i - 1)], b = pts[Math.Min(nPts - 1, i + 1)];
            Vector2 t = b - a;
            float l = t.Length();
            t = l > 1e-5f ? t / l : Vector2.Right;
            frames[i] = new Vector2(-t.Y, t.X);
        }
        const int Lanes = 2;
        float dist = 0;
        for (int i = 1; i < nPts; i++)
        {
            Vector2 a = pts[i - 1], b = pts[i];
            float len = a.DistanceTo(b);
            if (len < 0.05f) continue;
            int steps = Mathf.Max(1, Mathf.CeilToInt(len / 6f));
            for (int s = 0; s < steps; s++)
            {
                float f0 = s / (float)steps, f1 = (s + 1) / (float)steps;
                Vector2 p0 = a.Lerp(b, f0), p1 = a.Lerp(b, f1);
                Vector2 n0 = frames[i - 1].Lerp(frames[i], f0).Normalized();
                Vector2 n1 = frames[i - 1].Lerp(frames[i], f1).Normalized();
                float v0 = (dist + len * f0) / vMeters, v1 = (dist + len * f1) / vMeters;
                for (int lane = 0; lane < Lanes; lane++)
                {
                    // od ľavého (+n) okraja k pravému (−n) — rovnaké vinutie ako predtým
                    float o0 = halfW - 2f * halfW * lane / Lanes;
                    float o1 = halfW - 2f * halfW * (lane + 1) / Lanes;
                    Vector2 q00 = p0 + n0 * o0, q01 = p0 + n0 * o1;
                    Vector2 q10 = p1 + n1 * o0, q11 = p1 + n1 * o1;
                    Vector3 V(Vector2 q) => new(q.X, yAt(q), q.Y);
                    float u0 = (halfW - o0) / uMeters, u1 = (halfW - o1) / uMeters;
                    st.Quad(V(q00), V(q01), V(q11), V(q10), u0, u1, v0, v1);
                }
            }
            dist += len;
        }
    }

    // ---------- trasa ----------
    private static void BuildRoute(HeightField hf, RoutePath route, ChunkBatch road, ChunkBatch walk,
                                   ChunkBatch curb)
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
            // Výška každého okraja zvlášť (WheelGroundY rešpektuje mostovku cez
            // s/lat) — na svahu sa okraje vozovky a chodníka nevnásajú.
            float lat = halfW + curbW;
            float LatY(float l) => hf.WheelGroundY(p.X + rightV.X * l, p.Y + rightV.Y * l, s, l);
            float roadLift = 0.12f;
            float curbTop = roadLift + 0.19f;
            float walkLift = roadLift + 0.19f; // chodník je na hornej ploche obruby
            left[i] = new Vector3(p.X + rightV.X * halfW, LatY(halfW) + roadLift, p.Y + rightV.Y * halfW);
            right[i] = new Vector3(p.X - rightV.X * halfW, LatY(-halfW) + roadLift, p.Y - rightV.Y * halfW);
            lCurbA[i] = left[i];
            lCurbB[i] = new Vector3(p.X + rightV.X * halfW, LatY(halfW) + curbTop, p.Y + rightV.Y * halfW);
            lCurbC[i] = new Vector3(p.X + rightV.X * lat, LatY(lat) + curbTop, p.Y + rightV.Y * lat);
            rCurbA[i] = right[i];
            rCurbB[i] = new Vector3(p.X - rightV.X * halfW, LatY(-halfW) + curbTop, p.Y - rightV.Y * halfW);
            rCurbC[i] = new Vector3(p.X - rightV.X * lat, LatY(-lat) + curbTop, p.Y - rightV.Y * lat);
            float walkLat = halfW + 2.0f;
            lWalkL[i] = new Vector3(p.X + rightV.X * walkLat, LatY(walkLat) + walkLift, p.Y + rightV.Y * walkLat);
            lWalkR[i] = lCurbC[i];
            rWalkL[i] = rCurbC[i];
            rWalkR[i] = new Vector3(p.X - rightV.X * walkLat, LatY(-walkLat) + walkLift, p.Y - rightV.Y * walkLat);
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

    }

    // ---------- zábradlia a zvodidlá ----------
    private static void RouteStation(RoutePath route, HeightField hf, float s, float lat,
                                     out Vector3 point, out Vector3 right, out Vector3 fwd, out float groundY)
    {
        Vector2 q = route.Pose(s, lat, out float h);
        groundY = hf.WheelGroundY(q.X, q.Y, s, lat);
        right = new Vector3(-Mathf.Cos(h), 0f, Mathf.Sin(h));
        fwd = new Vector3(Mathf.Sin(h), 0f, Mathf.Cos(h));
        point = new Vector3(q.X, groundY, q.Y);
    }

    /// <summary>Kváder v lokálnej sústave (right, Y, fwd) — bočné steny, vrch a voliteľne spodok.</summary>
    private static void OrientedBox(ChunkBatch cb, Vector3 center, Vector3 right, Vector3 fwd,
                                    float halfRight, float halfY, float halfFwd, bool bottom = false)
    {
        Vector3 up = Vector3.Up;
        Vector3 Pos(float lr, float ly, float lf) => center + right * lr + up * ly + fwd * lf;
        cb.QuadN(Pos(halfRight, -halfY, -halfFwd), Pos(halfRight, -halfY, halfFwd),
                 Pos(halfRight, halfY, halfFwd), Pos(halfRight, halfY, -halfFwd), right, 0f, 1f, 0f, 1f);
        cb.QuadN(Pos(-halfRight, -halfY, -halfFwd), Pos(-halfRight, -halfY, halfFwd),
                 Pos(-halfRight, halfY, halfFwd), Pos(-halfRight, halfY, -halfFwd), -right, 0f, 1f, 0f, 1f);
        cb.QuadN(Pos(-halfRight, -halfY, halfFwd), Pos(halfRight, -halfY, halfFwd),
                 Pos(halfRight, halfY, halfFwd), Pos(-halfRight, halfY, halfFwd), fwd, 0f, 1f, 0f, 1f);
        cb.QuadN(Pos(-halfRight, -halfY, -halfFwd), Pos(halfRight, -halfY, -halfFwd),
                 Pos(halfRight, halfY, -halfFwd), Pos(-halfRight, halfY, -halfFwd), -fwd, 0f, 1f, 0f, 1f);
        cb.QuadN(Pos(-halfRight, halfY, -halfFwd), Pos(halfRight, halfY, -halfFwd),
                 Pos(halfRight, halfY, halfFwd), Pos(-halfRight, halfY, halfFwd), up, 0f, 1f, 0f, 1f);
        if (bottom)
            cb.QuadN(Pos(-halfRight, -halfY, -halfFwd), Pos(halfRight, -halfY, -halfFwd),
                     Pos(halfRight, -halfY, halfFwd), Pos(-halfRight, -halfY, halfFwd), -up, 0f, 1f, 0f, 1f);
    }

    /// <summary>Hranolový nosník medzi dvoma bodmi trasy (madlo, priečky, spodný lem).</summary>
    private static void BeamSegment(ChunkBatch cb, Vector3 p0, Vector3 p1, Vector3 r0, Vector3 r1,
                                    float halfWidth, float halfHeight)
    {
        Vector3 up = Vector3.Up;
        Vector3 aLo = p0 - r0 * halfWidth - up * halfHeight;
        Vector3 aHi = p0 - r0 * halfWidth + up * halfHeight;
        Vector3 bLo = p0 + r0 * halfWidth - up * halfHeight;
        Vector3 bHi = p0 + r0 * halfWidth + up * halfHeight;
        Vector3 cLo = p1 - r1 * halfWidth - up * halfHeight;
        Vector3 cHi = p1 - r1 * halfWidth + up * halfHeight;
        Vector3 dLo = p1 + r1 * halfWidth - up * halfHeight;
        Vector3 dHi = p1 + r1 * halfWidth + up * halfHeight;
        Vector3 rn = (r0 + r1).Normalized();
        cb.QuadN(bLo, dLo, dHi, bHi, rn, 0f, 1f, 0f, 1f);
        cb.QuadN(aLo, cLo, cHi, aHi, -rn, 0f, 1f, 0f, 1f);
        cb.QuadN(aHi, bHi, dHi, cHi, up, 0f, 1f, 0f, 1f);
        cb.QuadN(aLo, bLo, dLo, cLo, -up, 0f, 1f, 0f, 1f);
    }

    /// <summary>Mostné zábradlie na okraji chodníka (lat ±5,34 — chodník končí na 5,5):
    /// stĺpiky po 2,4 m s pätkou a golierom, tyčové výplne, spodný lem a súvislé
    /// madlo 1,16 m nad chodníkom. Ozdobné stĺpiky rieši StreetProps na tej istej línii.</summary>
    private static void BuildBridgeRailing(HeightField hf, RoutePath route, ChunkBatch cb)
    {
        if (route.BridgeS1 <= route.BridgeS0) return;
        float len = route.BridgeS1 - route.BridgeS0;
        int spans = Mathf.Max(1, Mathf.CeilToInt(len / BridgeRailPostSpacing));
        float step = len / spans;
        for (int side = -1; side <= 1; side += 2)
        {
            float lat = side * BridgeRailLat;
            var pts = new Vector3[spans + 1];
            var rights = new Vector3[spans + 1];
            var fwds = new Vector3[spans + 1];
            for (int i = 0; i <= spans; i++)
            {
                float s = route.BridgeS0 + i * step;
                RouteStation(route, hf, s, lat, out Vector3 p, out Vector3 r, out Vector3 t, out float gy);
                pts[i] = new Vector3(p.X, gy + WalkSurfaceLift, p.Z);
                rights[i] = r;
                fwds[i] = t;
            }
            for (int i = 0; i <= spans; i++)
            {
                Vector3 b = pts[i];
                // pätka: kotvová doska, liatinový golier a štíhly stĺpik
                OrientedBox(cb, b + Vector3.Up * 0.02f, rights[i], fwds[i], 0.11f, 0.02f, 0.11f);
                OrientedBox(cb, b + Vector3.Up * 0.085f, rights[i], fwds[i], 0.07f, 0.045f, 0.07f);
                OrientedBox(cb, b + Vector3.Up * 0.615f, rights[i], fwds[i], 0.04f, 0.485f, 0.04f);
            }
            for (int i = 0; i < spans; i++)
            {
                Vector3 up = Vector3.Up;
                // súvislé madlo (vrch ~1,16 m nad chodníkom) a spodný lem
                BeamSegment(cb, pts[i] + up * 1.13f, pts[i + 1] + up * 1.13f,
                    rights[i], rights[i + 1], 0.045f, 0.03f);
                BeamSegment(cb, pts[i] + up * 0.18f, pts[i + 1] + up * 0.18f,
                    rights[i], rights[i + 1], 0.022f, 0.02f);
                for (int j = 1; j <= 5; j++)
                {
                    float f = j / 6f;
                    float s = route.BridgeS0 + (i + f) * step;
                    RouteStation(route, hf, s, lat, out Vector3 p, out Vector3 r, out Vector3 t, out float gy);
                    OrientedBox(cb, new Vector3(p.X, gy + WalkSurfaceLift + 0.65f, p.Z),
                        r, t, 0.012f, 0.45f, 0.012f);
                }
            }
        }
    }

    /// <summary>Zábradlie okolo zeleného ostrova kruháča (vnútri na okraji zelene):
    /// stĺpiky s pätkou, dve priečky a zvislé prúty — čistý obvodový rám.</summary>
    private static void BuildRoundaboutRailing(HeightField hf, Roundabout rb, ChunkBatch cb)
    {
        // ostrovček má polomer rb.Radius − 2,9 m; zábradlie je 0,55 m vnútri
        float islR = Mathf.Max(2f, rb.Radius - 2.9f);
        float fenceR = islR - 0.55f;
        if (fenceR < 2.4f) return;
        float islY = hf.GetHeight(rb.Center.X, rb.Center.Y) + 0.30f;
        int seg = Mathf.Max(12, Mathf.RoundToInt(Mathf.Tau * fenceR / 2.4f));
        var P = new Vector3[seg];
        var R = new Vector3[seg];
        var T = new Vector3[seg];
        for (int i = 0; i < seg; i++)
        {
            float a = Mathf.Tau * i / seg;
            float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
            float x = rb.Center.X + ca * fenceR;
            float z = rb.Center.Y + sa * fenceR;
            float y = islY; // horná plocha vyvýšeného zeleného ostrova
            P[i] = new Vector3(x, y, z);
            R[i] = new Vector3(ca, 0f, sa);
            T[i] = new Vector3(-sa, 0f, ca);
        }
        for (int i = 0; i < seg; i++)
        {
            Vector3 b = P[i];
            OrientedBox(cb, b + Vector3.Up * 0.0175f, R[i], T[i], 0.09f, 0.0175f, 0.09f);
            OrientedBox(cb, b + Vector3.Up * 0.075f, R[i], T[i], 0.06f, 0.04f, 0.06f);
            OrientedBox(cb, b + Vector3.Up * 0.49f, R[i], T[i], 0.035f, 0.46f, 0.035f);
            OrientedBox(cb, b + Vector3.Up * 0.962f, R[i], T[i], 0.048f, 0.022f, 0.048f);
            int n = (i + 1) % seg;
            Vector3 up = Vector3.Up;
            BeamSegment(cb, b + up * 0.91f, P[n] + up * 0.91f, R[i], R[n], 0.032f, 0.028f);
            BeamSegment(cb, b + up * 0.18f, P[n] + up * 0.18f, R[i], R[n], 0.024f, 0.02f);
            for (int j = 1; j <= 4; j++)
            {
                float f = j / 5f;
                float a = Mathf.Tau * (i + f) / seg;
                float x = rb.Center.X + Mathf.Cos(a) * fenceR;
                float z = rb.Center.Y + Mathf.Sin(a) * fenceR;
                float gy = islY;
                Vector3 r = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 t = new(-Mathf.Sin(a), 0f, Mathf.Cos(a));
                OrientedBox(cb, new Vector3(x, gy + 0.54f, z), r, t, 0.011f, 0.345f, 0.011f);
            }
        }
    }

    private static float DistSqPointSeg(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float l2 = ab.LengthSquared();
        if (l2 < 1e-6f) return p.DistanceSquaredTo(a);
        float t = Mathf.Clamp((p - a).Dot(ab) / l2, 0f, 1f);
        return p.DistanceSquaredTo(a + ab * t);
    }

    /// <summary>Miesto pre zvodidlo je zablokované: pri moste, kruháči, križovatke
    /// s OSM cestou alebo pri smerovom stĺpiku (inak by zvodidlo prešlo cez vjazd).</summary>
    private static bool GuardBlocked(float s, int side, float len, RoutePath route, OsmMap map,
        List<(Vector2 A, Vector2 B, float Clear, float MinX, float MaxX, float MinZ, float MaxZ)> segs)
    {
        if (s < 8f || s > len - 8f) return true;
        if (route.BridgeS1 > route.BridgeS0 && s >= route.BridgeS0 - 5f && s <= route.BridgeS1 + 5f)
            return true;
        Vector2 q = route.Pose(s, side * GuardLat, out _);
        foreach (var rb in map.Rounds)
        {
            float rr = rb.Radius + 2.5f;
            if (q.DistanceSquaredTo(rb.Center) < rr * rr) return true;
        }
        foreach (var seg in segs)
        {
            if (q.X < seg.MinX - seg.Clear || q.X > seg.MaxX + seg.Clear ||
                q.Y < seg.MinZ - seg.Clear || q.Y > seg.MaxZ + seg.Clear) continue;
            if (DistSqPointSeg(q, seg.A, seg.B) < seg.Clear * seg.Clear) return true;
        }
        // smerové tabule v StreetProps: s = 120 + n*145, strana sa strieda
        for (float ss = 120f; ss < len - 80f; ss += 145f)
        {
            int signSide = ((int)(ss / 145f)) % 2 == 0 ? 1 : -1;
            if (signSide == side && Mathf.Abs(s - ss) < 2.2f) return true;
        }
        // autobusové zastávky v StreetProps: 4× pozdĺž trasy, strana sa strieda
        for (int i = 0; i < 4; i++)
        {
            float ss = len * (0.18f + i * 0.22f);
            int stopSide = i % 2 == 0 ? 1 : -1;
            if (stopSide == side && Mathf.Abs(s - ss) < 4.5f) return true;
        }
        return false;
    }

    /// <summary>Oceľové zvodidlo (dvojvlnný W-beam) pozdĺž trasy mimo chodníka na
    /// lat ±5,70: vlnitý profil, stĺpiky po 4 m s kotvovou pätkou a zapustením.</summary>
    private static void BuildGuardrailRun(HeightField hf, RoutePath route, int side,
                                          float s0, float s1, ChunkBatch cb)
    {
        float runLen = s1 - s0;
        int spans = Mathf.Max(1, Mathf.CeilToInt(runLen / GuardPostSpacing));
        float step = runLen / spans;
        int n = spans + 1;
        var pts = new Vector3[n];
        var toward = new Vector3[n];
        var fwd = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            RouteStation(route, hf, s0 + i * step, side * GuardLat,
                out Vector3 p, out Vector3 r, out Vector3 t, out _);
            pts[i] = p;
            toward[i] = -side * r; // smer k vozovke
            fwd[i] = t;
        }
        for (int i = 0; i < spans; i++)
        {
            Vector3 up = Vector3.Up;
            Vector3 midToward = (toward[i] + toward[i + 1]).Normalized();
            for (int k = 0; k < GuardBeamProfile.Length - 1; k++)
            {
                var pA = GuardBeamProfile[k];
                var pB = GuardBeamProfile[k + 1];
                Vector3 a = pts[i] + toward[i] * pA.D + up * pA.Y;
                Vector3 b = pts[i + 1] + toward[i + 1] * pA.D + up * pA.Y;
                Vector3 c = pts[i + 1] + toward[i + 1] * pB.D + up * pB.Y;
                Vector3 d = pts[i] + toward[i] * pB.D + up * pB.Y;
                float nd = -(pB.Y - pA.Y);
                float ny = pB.D - pA.D;
                Vector3 nrm = (midToward * nd + up * ny).Normalized();
                cb.QuadN(a, b, c, d, nrm, 0f, 1f, 0f, 1f);
            }
            // zadná strana profilu a horný/spodný lem
            Vector3 aBackTop = pts[i] - toward[i] * 0.022f + up * 0.78f;
            Vector3 bBackTop = pts[i + 1] - toward[i + 1] * 0.022f + up * 0.78f;
            Vector3 aBackBot = pts[i] - toward[i] * 0.022f + up * 0.47f;
            Vector3 bBackBot = pts[i + 1] - toward[i + 1] * 0.022f + up * 0.47f;
            Vector3 backN = -midToward;
            cb.QuadN(aBackBot, bBackBot, bBackTop, aBackTop, backN, 0f, 1f, 0f, 1f);
            cb.QuadN(pts[i] + up * 0.78f, pts[i + 1] + up * 0.78f, bBackTop, aBackTop,
                up, 0f, 1f, 0f, 1f);
            cb.QuadN(pts[i] + up * 0.47f, pts[i + 1] + up * 0.47f, bBackBot, aBackBot,
                Vector3.Down, 0f, 1f, 0f, 1f);
        }
        // čelné uzavierky krajov pásu
        for (int end = 0; end < 2; end++)
        {
            int idx = end == 0 ? 0 : n - 1;
            Vector3 en = end == 0 ? -fwd[idx] : fwd[idx];
            Vector3 a = pts[idx] - toward[idx] * 0.022f + Vector3.Up * 0.47f;
            Vector3 b = pts[idx] + toward[idx] * 0.055f + Vector3.Up * 0.47f;
            Vector3 c = pts[idx] + toward[idx] * 0.055f + Vector3.Up * 0.78f;
            Vector3 d = pts[idx] - toward[idx] * 0.022f + Vector3.Up * 0.78f;
            cb.QuadN(a, b, c, d, en, 0f, 1f, 0f, 1f);
        }
        // stĺpiky s pätkou, mierne za pásom (mimo vozovky aj chodníka)
        for (int i = 0; i < n; i++)
        {
            Vector3 c = pts[i] - toward[i] * 0.055f;
            OrientedBox(cb, c + Vector3.Up * 0.02f, toward[i], fwd[i], 0.08f, 0.02f, 0.105f);
            OrientedBox(cb, c + Vector3.Up * 0.275f, toward[i], fwd[i], 0.04f, 0.525f, 0.07f);
        }
    }

    private static void BuildRouteGuardrails(HeightField hf, RoutePath route, OsmMap map, ChunkBatch cb)
    {
        float len = route.Length;
        if (len < 40f) return;
        var segs = new List<(Vector2 A, Vector2 B, float Clear, float MinX, float MaxX, float MinZ, float MaxZ)>();
        foreach (var line in map.Roads)
        {
            if (line.Points.Count < 2) continue;
            float clear = line.Width + 0.6f;
            for (int i = 1; i < line.Points.Count; i++)
            {
                Vector2 a = line.Points[i - 1], b = line.Points[i];
                segs.Add((a, b, clear,
                    Mathf.Min(a.X, b.X), Mathf.Max(a.X, b.X),
                    Mathf.Min(a.Y, b.Y), Mathf.Max(a.Y, b.Y)));
            }
        }
        for (int side = -1; side <= 1; side += 2)
        {
            bool inRun = false;
            float runStart = 0f;
            int count = Mathf.CeilToInt(len / GuardScanStep);
            for (int k = 0; k <= count; k++)
            {
                float s = Mathf.Min(k * GuardScanStep, len);
                bool ok = k < count && !GuardBlocked(s, side, len, route, map, segs);
                if (ok && !inRun)
                {
                    inRun = true;
                    runStart = s;
                }
                else if (!ok && inRun)
                {
                    inRun = false;
                    float runEnd = s - GuardScanStep;
                    if (runEnd - runStart >= 12f)
                        BuildGuardrailRun(hf, route, side, runStart, runEnd, cb);
                }
            }
        }
    }

    // ---------- kruháče ----------
    /// <summary>Okružná križovatka podľa web portu: asfaltový prstenec 6 m široký
    /// okolo stredu (R−3..R+3), plný vyvýšený trávnatý ostrovček (R−2,9) a obrubník
    /// s valcovou stenou 0,35 m pod terén. Predtým chýbal stred ostrovčeka aj obruba
    /// a prstenec mal opačné vinutie (zhora bol neviditeľný).</summary>
    private static void BuildRoundabout(HeightField hf, Roundabout rb, ChunkBatch asphalt,
                                        ChunkBatch island, ChunkBatch curb)
    {
        const int seg = 80;
        float outer = rb.Radius + 3f;
        float inner = Mathf.Max(2f, rb.Radius - 3f);
        float islR = Mathf.Max(1.5f, rb.Radius - 2.9f);
        float cy = hf.GetHeight(rb.Center.X, rb.Center.Y);
        float islY = cy + 0.30f; // ostrovček je o 30 cm nad vozovkou/terénom
        float roadY = cy + 0.10f;
        Vector3 At(float r, float a, float y)
        {
            float x = rb.Center.X + Mathf.Cos(a) * r;
            float z = rb.Center.Y + Mathf.Sin(a) * r;
            return new Vector3(x, y, z);
        }
        Vector3 AtGround(float r, float a, float lift)
        {
            float x = rb.Center.X + Mathf.Cos(a) * r;
            float z = rb.Center.Y + Mathf.Sin(a) * r;
            return new Vector3(x, hf.GetHeight(x, z) + lift, z);
        }
        float arc = Mathf.Tau * rb.Radius / seg;
        for (int i = 0; i < seg; i++)
        {
            float a0 = i / (float)seg * Mathf.Tau, a1 = (i + 1) / (float)seg * Mathf.Tau;
            // asfaltový prstenec — vinutie zhodné s cestnými pásmi (vidno zhora)
            asphalt.Quad(At(inner, a0, roadY), At(outer, a0, roadY),
                         At(outer, a1, roadY), At(inner, a1, roadY),
                         0f, (outer - inner) / 5f, i * arc / 5f, (i + 1) * arc / 5f);
            // plný ostrovček (vejár od stredu) — tráva na svetových UV
            Vector3 ctr = new(rb.Center.X, islY, rb.Center.Y);
            Vector3 p0 = At(islR, a0, islY), p1 = At(islR, a1, islY);
            Vector2 U(Vector3 p) => new(p.X / 4f, p.Z / 4f);
            island.Tri(ctr, p0, p1, Vector3.Up, U(ctr), U(p0), U(p1));
            // obrubník ostrovčeka: horná 0,35 m široká plocha + vonkajšia stena
            float cr0 = islR - 0.35f;
            curb.Quad(At(cr0, a0, islY + 0.02f), At(islR, a0, islY + 0.02f),
                      At(islR, a1, islY + 0.02f), At(cr0, a1, islY + 0.02f),
                      0f, 0.35f / 2f, i * arc / 2f, (i + 1) * arc / 2f);
            Vector3 w0t = At(islR, a0, islY + 0.02f), w1t = At(islR, a1, islY + 0.02f);
            Vector3 w0b = AtGround(islR, a0, -0.35f), w1b = AtGround(islR, a1, -0.35f);
            Vector3 wn = new(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
            curb.QuadN(w0b, w1b, w1t, w0t, wn, i * arc / 2f, (i + 1) * arc / 2f, 0f, 0.37f / 2f);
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
            // obruby sú tenké steny z oboch strán viditeľné — bez toho borce
            // obrubníka z niektorých uhlov mizli
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _curbMat = m;
        return m;
    }

    /// <summary>Tráva ostrovčeka kruháča — rovnaké foto textúry ako terén,
    /// UV sú planárne vo svetových metroch (x/4, z/4).</summary>
    private static StandardMaterial3D IslandMaterial()
    {
        var tex = AssetTextures.LoadTexture("res://Data/terrain/grass_diffuse.jpg");
        var nrm = AssetTextures.LoadTexture("res://Data/terrain/terrain_normal.jpg");
        var rough = AssetTextures.LoadTexture("res://Data/terrain/grass_roughness.jpg");
        return new StandardMaterial3D
        {
            Roughness = 0.96f,
            AlbedoTexture = tex,
            NormalEnabled = nrm != null,
            NormalTexture = nrm,
            NormalScale = 0.45f,
            RoughnessTexture = rough,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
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

    /// <summary>Zábradlia (most, ostrovy kruháčov): tmavý náterovaný kov.</summary>
    private static StandardMaterial3D RailingMaterial()
        => new() { AlbedoColor = new Color(0.20f, 0.22f, 0.25f), Metallic = 0.62f, Roughness = 0.42f };

    /// <summary>Zvodidlá: galvanizovaná oceľ.</summary>
    private static StandardMaterial3D GuardrailMaterial()
        => new() { AlbedoColor = new Color(0.58f, 0.60f, 0.63f), Metallic = 0.78f, Roughness = 0.34f };
}
