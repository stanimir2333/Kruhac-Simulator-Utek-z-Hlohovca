using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Geometrie AI áut (sedan / hatch / dodávka / SUV): ostrá trojboxová
/// karoséria s rovnými plochami, A/B/C stĺpikmi a sklonenými sklami, viac
/// surface (lak, sklo, kov, guma, svetlá, interiér, tieň, ŠPZ, ráfiky, plast).
/// Vertex farby držia kontrast dielov; inštančná farba z MultiMesh násobí lak.
/// </summary>
public static class CarModels
{
    private const float TonePaint = 1.0f, ToneDark = 0.10f, ToneMid = 0.38f, ToneChr = 0.80f;
    private static readonly Color LensCol = new(1.35f, 1.32f, 1.24f);
    private static readonly Color TailCol = new(0.95f, 0.20f, 0.16f);
    private static readonly Color GlassCol = new(1, 1, 1);
    private static readonly Color RubberCol = new(0.10f, 0.10f, 0.11f);
    private static readonly Color ChromeCol = new(0.72f, 0.74f, 0.76f);

    // ---------- KONFIGURÁCIA TYPOV (carmodels.js) ----------
    public sealed class CabinSpec
    {
        public float B0, B1, Bh, T0, T1, Th, Yb, Yt, R;
        public float[] Roof;
        public float[] Scales;
        public bool VanGlass;
    }

    public sealed class EndSpec
    {
        public float Z, W, Y, H, D, Gw, Gh, Gy, Py;
        public int Bars;
        public bool Plate;
    }

    public sealed class Spec
    {
        public Vector4[] Hull;
        public CabinSpec Cabin;
        public EndSpec Front, Rear;
        public Vector3 Head, Brake;
        public Vector2[] Wp;
        public float ArchR;
        /// <summary>Strešné lyžiny (dodávka/SUV) — bez nich vyzerajú ako kombi.</summary>
        public bool Rails;
    }

    // ---------- KONFIGURÁCIA TYPOV (ostré 3-boxtvary) ----------
    private static readonly Spec Sedan = new()
    {
        // ostrý trojbox: kufor, kabína, dlhá kapota; pevné stanice = žiadne Catmull-Rom
        Hull = new[]
        {
            new Vector4(-2.02f, 0.82f, 0.36f, 0.78f), new Vector4(-1.96f, 0.89f, 0.28f, 0.93f),
            new Vector4(-1.86f, 0.905f, 0.24f, 0.975f), new Vector4(-1.40f, 0.91f, 0.22f, 0.985f),
            new Vector4(-0.98f, 0.91f, 0.22f, 0.985f), new Vector4(-0.15f, 0.91f, 0.22f, 0.985f),
            new Vector4(0.66f, 0.905f, 0.22f, 0.975f), new Vector4(1.32f, 0.90f, 0.23f, 0.955f),
            new Vector4(1.78f, 0.885f, 0.27f, 0.915f), new Vector4(1.96f, 0.84f, 0.32f, 0.86f),
            new Vector4(2.02f, 0.74f, 0.38f, 0.76f),
        },
        Cabin = new CabinSpec
        {
            B0 = -0.99f, B1 = 0.66f, Bh = 0.840f, T0 = -0.80f, T1 = 0.18f, Th = 0.720f,
            Yb = 1.00f, Yt = 1.44f, R = 0.18f,
            Roof = new[] { 0f, 0.012f, 0.020f, 0.018f }, Scales = new[] { 1f, 0.97f, 0.86f, 0.62f },
        },
        Front = new EndSpec { Z = 2.07f, W = 1.78f, Y = 0.52f, H = 0.34f, D = 0.22f, Gw = 0.95f, Gh = 0.15f, Gy = 0.60f, Bars = 4, Plate = true, Py = 0.43f },
        Rear = new EndSpec { Z = -2.06f, W = 1.78f, Y = 0.52f, H = 0.34f, D = 0.22f, Plate = true, Py = 0.46f },
        Head = new Vector3(0.63f, 0.61f, 2.00f), Brake = new Vector3(0.61f, 0.61f, -2.00f),
        Wp = new[] { new Vector2(-0.785f, 1.35f), new Vector2(0.785f, 1.35f), new Vector2(-0.785f, -1.35f), new Vector2(0.785f, -1.35f) },
        ArchR = 0.43f,
    };

    private static readonly Spec Hatch = new()
    {
        Hull = new[]
        {
            new Vector4(-2.02f, 0.82f, 0.36f, 0.78f), new Vector4(-1.96f, 0.89f, 0.28f, 0.93f),
            new Vector4(-1.88f, 0.905f, 0.24f, 0.98f), new Vector4(-1.50f, 0.91f, 0.22f, 0.985f),
            new Vector4(-0.80f, 0.91f, 0.22f, 0.985f), new Vector4(0.0f, 0.91f, 0.22f, 0.985f),
            new Vector4(0.60f, 0.905f, 0.22f, 0.975f), new Vector4(1.28f, 0.90f, 0.23f, 0.955f),
            new Vector4(1.74f, 0.885f, 0.27f, 0.915f), new Vector4(1.92f, 0.84f, 0.32f, 0.86f),
            new Vector4(2.00f, 0.74f, 0.38f, 0.76f),
        },
        Cabin = new CabinSpec
        {
            B0 = -1.74f, B1 = 0.58f, Bh = 0.840f, T0 = -1.38f, T1 = 0.14f, Th = 0.720f,
            Yb = 1.00f, Yt = 1.51f, R = 0.18f,
            Roof = new[] { 0f, 0.012f, 0.020f, 0.018f }, Scales = new[] { 1f, 0.97f, 0.86f, 0.62f },
        },
        Front = new EndSpec { Z = 2.03f, W = 1.76f, Y = 0.52f, H = 0.34f, D = 0.20f, Gw = 0.90f, Gh = 0.14f, Gy = 0.60f, Bars = 3, Plate = true, Py = 0.43f },
        Rear = new EndSpec { Z = -2.05f, W = 1.76f, Y = 0.52f, H = 0.34f, D = 0.22f, Plate = true, Py = 0.46f },
        Head = new Vector3(0.61f, 0.61f, 1.98f), Brake = new Vector3(0.60f, 0.60f, -2.00f),
        Wp = new[] { new Vector2(-0.785f, 1.20f), new Vector2(0.785f, 1.20f), new Vector2(-0.785f, -1.28f), new Vector2(0.785f, -1.28f) },
        ArchR = 0.43f,
    };

    private static readonly Spec Van = new()
    {
        Hull = new[]
        {
            new Vector4(-2.03f, 0.82f, 0.38f, 0.84f), new Vector4(-1.98f, 0.90f, 0.30f, 0.98f),
            new Vector4(-1.85f, 0.915f, 0.26f, 1.04f), new Vector4(-1.00f, 0.915f, 0.24f, 1.055f),
            new Vector4(0.0f, 0.915f, 0.24f, 1.055f), new Vector4(0.80f, 0.91f, 0.24f, 1.045f),
            new Vector4(1.35f, 0.90f, 0.25f, 1.02f), new Vector4(1.78f, 0.885f, 0.28f, 0.975f),
            new Vector4(1.96f, 0.84f, 0.33f, 0.90f), new Vector4(2.02f, 0.74f, 0.38f, 0.80f),
        },
        Cabin = new CabinSpec
        {
            B0 = -2.00f, B1 = 1.22f, Bh = 0.875f, T0 = -1.96f, T1 = 0.86f, Th = 0.810f,
            Yb = 1.055f, Yt = 1.90f, R = 0.14f, VanGlass = true,
            Roof = new[] { 0f, 0.010f, 0.016f, 0.016f }, Scales = new[] { 1f, 0.99f, 0.95f, 0.75f },
        },
        Front = new EndSpec { Z = 2.07f, W = 1.82f, Y = 0.54f, H = 0.36f, D = 0.22f, Gw = 1.02f, Gh = 0.16f, Gy = 0.64f, Bars = 3, Plate = true, Py = 0.44f },
        Rear = new EndSpec { Z = -2.06f, W = 1.82f, Y = 0.54f, H = 0.36f, D = 0.22f, Plate = true, Py = 0.46f },
        Head = new Vector3(0.66f, 0.63f, 2.00f), Brake = new Vector3(0.68f, 0.63f, -2.00f),
        Wp = new[] { new Vector2(-0.80f, 1.55f), new Vector2(0.80f, 1.55f), new Vector2(-0.80f, -1.60f), new Vector2(0.80f, -1.60f) },
        ArchR = 0.46f,
        Rails = true,
    };

    private static readonly Spec Suv = new()
    {
        Hull = new[]
        {
            new Vector4(-2.03f, 0.82f, 0.36f, 0.84f), new Vector4(-1.97f, 0.89f, 0.28f, 0.98f),
            new Vector4(-1.86f, 0.905f, 0.25f, 1.06f), new Vector4(-1.30f, 0.91f, 0.23f, 1.085f),
            new Vector4(-0.50f, 0.91f, 0.23f, 1.09f), new Vector4(0.35f, 0.905f, 0.23f, 1.08f),
            new Vector4(0.70f, 0.90f, 0.24f, 1.06f), new Vector4(1.30f, 0.895f, 0.25f, 1.02f),
            new Vector4(1.80f, 0.88f, 0.29f, 0.96f), new Vector4(1.97f, 0.83f, 0.34f, 0.88f),
            new Vector4(2.03f, 0.74f, 0.40f, 0.80f),
        },
        Cabin = new CabinSpec
        {
            B0 = -1.86f, B1 = 0.64f, Bh = 0.840f, T0 = -1.62f, T1 = 0.22f, Th = 0.740f,
            Yb = 1.10f, Yt = 1.68f, R = 0.16f,
            Roof = new[] { 0f, 0.014f, 0.022f, 0.020f }, Scales = new[] { 1f, 0.98f, 0.90f, 0.66f },
        },
        Front = new EndSpec { Z = 2.08f, W = 1.80f, Y = 0.56f, H = 0.36f, D = 0.22f, Gw = 0.96f, Gh = 0.16f, Gy = 0.64f, Bars = 4, Plate = true, Py = 0.45f },
        Rear = new EndSpec { Z = -2.07f, W = 1.80f, Y = 0.56f, H = 0.36f, D = 0.22f, Plate = true, Py = 0.48f },
        Head = new Vector3(0.62f, 0.64f, 2.00f), Brake = new Vector3(0.62f, 0.65f, -2.00f),
        Wp = new[] { new Vector2(-0.80f, 1.40f), new Vector2(0.80f, 1.40f), new Vector2(-0.80f, -1.40f), new Vector2(0.80f, -1.40f) },
        ArchR = 0.47f,
        Rails = true,
    };

    public static readonly Spec[] Types = { Sedan, Hatch, Van, Suv };

    // distribúcia typov (carmodels.js: VT_SEQ)
    private static readonly int[] VtSeq = { 0, 1, 0, 1, 0, 2, 1, 0, 3, 1, 0, 2, 1, 3, 0, 1 };
    public static int NextVt(int seq) => VtSeq[seq % VtSeq.Length];

    // ---------- GEOMETRIA ----------
    private sealed class Geo
    {
        public static bool LowDetail = false;
        public readonly List<Vector3> P = new();
        public readonly List<Vector3> N = new();
        public readonly List<Color> C = new();
        public readonly List<Vector2> T = new();   // UV — iba ŠPZ; prázdne = bez mapovania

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

        /// <summary>Štvoruholník s normálou n. Geometrický krížový súčin ladí
        /// s n, ale Godot má predné steny v smere hodinových ručičiek (ich krížový
        /// súčin mieri PROTI normále), preto sa trojuholníky vyskladajú opačne —
        /// bez toho boli steny karosérií zvonku odstránené back-face cullingom
        /// a autá vyzerali priesvitne.</summary>
        public void QuadFace(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Color col)
        {
            if ((b - a).Cross(c - a).Dot(n) < 0) (b, d) = (d, b);
            TriN(a, d, c, n, n, n, col);
            TriN(a, c, b, n, n, n, col);
        }

        /// <summary>Zrazená krabica (6 stien + skosené hrany) namiesto ostrého kvádra.</summary>
        public void RoundedBox(Vector3 center, Vector3 size, Color col, float bevel = 0.18f)
        {
            Vector3 h = size * 0.5f;
            if (LowDetail)
            {
                Vector3[] k =
                {
                    center + new Vector3(-h.X, -h.Y, -h.Z), center + new Vector3(h.X, -h.Y, -h.Z),
                    center + new Vector3(h.X, -h.Y, h.Z), center + new Vector3(-h.X, -h.Y, h.Z),
                    center + new Vector3(-h.X, h.Y, -h.Z), center + new Vector3(h.X, h.Y, -h.Z),
                    center + new Vector3(h.X, h.Y, h.Z), center + new Vector3(-h.X, h.Y, h.Z),
                };
                QuadFace(k[0], k[1], k[2], k[3], Vector3.Down, col);
                QuadFace(k[4], k[7], k[6], k[5], Vector3.Up, col);
                QuadFace(k[0], k[4], k[5], k[1], Vector3.Forward, col);
                QuadFace(k[3], k[2], k[6], k[7], Vector3.Back, col);
                QuadFace(k[0], k[3], k[7], k[4], Vector3.Left, col);
                QuadFace(k[1], k[5], k[6], k[2], Vector3.Right, col);
                return;
            }
            float t = Mathf.Min(Mathf.Min(h.X, h.Y), h.Z) * Mathf.Clamp(bevel, 0f, 0.45f);
            void Face(Vector3 n, Vector3 u, Vector3 v, float du, float dv)
            {
                Vector3 c0 = center + new Vector3(n.X != 0 ? Mathf.Sign(n.X) * h.X : 0,
                                                  n.Y != 0 ? Mathf.Sign(n.Y) * h.Y : 0,
                                                  n.Z != 0 ? Mathf.Sign(n.Z) * h.Z : 0);
                Vector3 a = c0 - u * (du - t) - v * (dv - t);
                Vector3 b = c0 + u * (du - t) - v * (dv - t);
                Vector3 c = c0 + u * (du - t) + v * (dv - t);
                Vector3 d = c0 - u * (du - t) + v * (dv - t);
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
            Face(Vector3.Right, Vector3.Back, Vector3.Up, h.Z, h.Y);
            Face(Vector3.Left, Vector3.Forward, Vector3.Up, h.Z, h.Y);
            Face(Vector3.Up, Vector3.Right, Vector3.Back, h.X, h.Z);
            Face(Vector3.Down, Vector3.Right, Vector3.Forward, h.X, h.Z);
            Face(Vector3.Back, Vector3.Left, Vector3.Up, h.X, h.Y);
            Face(Vector3.Forward, Vector3.Right, Vector3.Up, h.X, h.Y);
        }

        /// <summary>Prstenec okolo osi (lem ráfika, obruč, ozdobná lišta).</summary>
        public void Torus(Vector3 center, Vector3 axis, float majorR, float minorR, Color col,
                          int majorSeg = 20, int minorSeg = 7, float arcStart = 0f,
                          float arcEnd = Mathf.Tau, Vector3? startDir = null)
        {
            if (LowDetail) { majorSeg = Mathf.Max(4, majorSeg / 2); minorSeg = Mathf.Max(3, minorSeg / 2); }
            axis = axis.LengthSquared() > 1e-12f ? axis.Normalized() : Vector3.Up;
            Vector3 u;
            if (startDir.HasValue)
            {
                u = startDir.Value - axis * startDir.Value.Dot(axis);
                if (u.LengthSquared() < 1e-10f) u = axis.Cross(Vector3.Right);
            }
            else u = Mathf.Abs(axis.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up.Cross(axis);
            u = u.Normalized();
            Vector3 v = axis.Cross(u).Normalized();
            var pos = new Vector3[majorSeg + 1, minorSeg + 1];
            var nrm = new Vector3[majorSeg + 1, minorSeg + 1];
            float span = arcEnd - arcStart;
            for (int i = 0; i <= majorSeg; i++)
            {
                float a = arcStart + span * i / majorSeg;
                Vector3 radial = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                for (int j = 0; j <= minorSeg; j++)
                {
                    float b = Mathf.Tau * j / minorSeg;
                    Vector3 n = radial * Mathf.Cos(b) + axis * Mathf.Sin(b);
                    pos[i, j] = center + radial * (majorR + minorR * Mathf.Cos(b)) + axis * (minorR * Mathf.Sin(b));
                    nrm[i, j] = n;
                }
            }
            for (int i = 0; i < majorSeg; i++)
                for (int j = 0; j < minorSeg; j++)
                {
                    TriN(pos[i, j], pos[i + 1, j], pos[i + 1, j + 1], nrm[i, j], nrm[i + 1, j], nrm[i + 1, j + 1], col);
                    TriN(pos[i, j], pos[i + 1, j + 1], pos[i, j + 1], nrm[i, j], nrm[i + 1, j + 1], nrm[i, j + 1], col);
                }
            if (Mathf.Abs(span - Mathf.Tau) > 1e-4f)
            {
                for (int e = 0; e <= 1; e++)
                {
                    int i = e == 0 ? 0 : majorSeg;
                    float a = arcStart + span * i / majorSeg;
                    Vector3 radial = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                    Vector3 c = center + radial * majorR;
                    Vector3 n = e == 0 ? -v : v;
                    for (int j = 0; j < minorSeg; j++)
                        TriN(c, pos[i, j], pos[i, j + 1], n, n, n, col);
                }
            }
        }

        /// <summary>Stvoruholník s UV mapovaním (predná stena ŠPZ). Geometria
        /// musí obsahovať VÝHRADNE UV quady — inak sa mapovanie poplies.</summary>
        public void QuadUv(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Color col,
                           Vector2 ta, Vector2 tb, Vector2 tc, Vector2 td)
        {
            void V(Vector3 p, Vector3 nn, Color cc, Vector2 t)
            {
                P.Add(p); N.Add(nn); C.Add(cc); T.Add(t);
            }
            V(a, n, col, ta); V(b, n, col, tb); V(c, n, col, tc);
            V(a, n, col, ta); V(c, n, col, tc); V(d, n, col, td);
        }

        /// <summary>Rúra medzi dvoma bodmi (volant, lúče) — kužeľový prierez.</summary>
        public void Tube(Vector3 a, Vector3 b, float r0, float r1, Color col, int seg = 8, bool caps = false)
        {
            if (LowDetail) seg = Mathf.Max(4, seg / 2);
            Vector3 axis = b - a;
            if (axis.LengthSquared() < 1e-9f) return;
            axis = axis.Normalized();
            Vector3 u = Mathf.Abs(axis.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up.Cross(axis).Normalized();
            Vector3 v = axis.Cross(u).Normalized();
            var pa = new Vector3[seg];
            var pb = new Vector3[seg];
            var na = new Vector3[seg];
            var nb = new Vector3[seg];
            float slope = (r0 - r1) / Mathf.Max(1e-4f, (b - a).Length());
            for (int i = 0; i < seg; i++)
            {
                float t = Mathf.Tau * i / seg;
                Vector3 d = u * Mathf.Cos(t) + v * Mathf.Sin(t);
                pa[i] = a + d * r0;
                pb[i] = b + d * r1;
                na[i] = (d - axis * slope).Normalized();
                nb[i] = (d + axis * slope).Normalized();
            }
            for (int i = 0; i < seg; i++)
            {
                int j = (i + 1) % seg;
                TriN(pa[i], pa[j], pb[j], na[i], na[j], nb[j], col);
                TriN(pa[i], pb[j], pb[i], na[i], nb[j], nb[i], col);
            }
            if (!caps) return;
            for (int i = 0; i < seg; i++)
            {
                int j = (i + 1) % seg;
                TriN(a, pa[j], pa[i], -axis, -axis, -axis, col);
                TriN(b, pb[i], pb[j], axis, axis, axis, col);
            }
        }
    }

    private static Color Tone(float t) => new(t, t, t);
    private static Color Tone(Color c) => c;

    /// <summary>
    /// Zostaví mesh typu. Surfaces: lak (clearcoat PBR), sklo, kov/chróm,
    /// guma, predné a zadné svetlá. Oddelenie kovu od laku je hlavný rozdiel
    /// oproti webu — jeden materiál s metallic 0,35 robil z ráfikov aj laku
    /// rovnakú šedú plastelínu.
    /// </summary>
    /// <param name="withWheels">
    /// Hráčove auto má kolesá ako samostatné uzly (otáčajú sa a zatáčajú), preto
    /// sa do jeho karosérie pečené kolesá nepridávajú.
    /// </param>
    public static ArrayMesh Build(int type, bool withWheels = true, bool lod = false)
    {
        // lod = AI doprava (ľahký mesh); hráč a misijné autá stavajú plný detail
        Geo.LowDetail = lod;
        try { return BuildInternal(type, withWheels, lod); }
        finally { Geo.LowDetail = false; }
    }

    private static ArrayMesh BuildInternal(int type, bool withWheels, bool lod)
    {
        var cfg = Types[type];
        var paint = new Geo();
        var glass = new Geo();
        var metal = new Geo();
        var rubber = new Geo();
        var plastic = new Geo();
        var alloy = new Geo();
        var lens = new Geo();
        var tail = new Geo();
        var amber = new Geo();
        var interior = new Geo();
        var shadow = new Geo();
        var plate = new Geo();
        var cb = cfg.Cabin;

        // ostrá trojboxová karoséria: rovné plochy s hranami, žiadne oblúky
        SharpBody(paint, cfg);
        // kabína: kolmé stĺpiky A/B/C, sklonené predné aj zadné sklo, strecha
        SharpCabin(paint, glass, rubber, cb);

        // podbehy + kolesá
        float sideX = 0f;
        foreach (var s in cfg.Hull) sideX = Mathf.Max(sideX, s.Y);
        foreach (var w in cfg.Wp)
        {
            float sx = Mathf.Sign(w.X);
            // tmavý podbeh je tesne nad bočnou plochou — vytvára kruhový výrez
            // okolo kolesa, keďže karoséria je teraz rovná krabica
            Well(rubber, sx * (sideX + 0.003f), 0.33f, w.Y, cfg.ArchR);
            // lem blatníka: vymedzí otvor kolesa, bez neho guma splývala s lakom
            ArchLip(paint, sx * (sideX + 0.012f), sx, 0.33f, w.Y, cfg.ArchR + 0.026f);
            if (withWheels)
            {
                if (lod) WheelLow(rubber, alloy, new Vector3(w.X, 0.33f, w.Y), 0.33f, 0.30f);
                else WheelDetailed(rubber, alloy, new Vector3(w.X, 0.33f, w.Y), 0.33f, 0.30f);
            }
        }

        // nárazníky, mriežka, svetlá, ŠPZ
        EndCap(paint, metal, rubber, plastic, lens, tail, amber, plate, cfg.Front, 1, cfg.Head);
        EndCap(paint, metal, rubber, plastic, lens, tail, amber, plate, cfg.Rear, -1, cfg.Brake);

        Trim(paint, metal, rubber, plastic, amber, tail, cfg, sideX);
        if (!lod) Cabin(interior, cfg);
        ContactShadow(shadow, cfg.Rear.Z, cfg.Front.Z, cfg.Front.W * 0.5f);

        return Commit(paint, glass, metal, rubber, lens, tail, amber, interior, shadow, plate, alloy, plastic);
    }

    /// <summary>Viditeľná kabína za tónovaným sklom: palubovka, volant, sedadlá.
    /// Bez nej bolo cez sklo vidno prázdnu karosériu (auto vyzeralo ako vaňa).</summary>
    private static void Cabin(Geo g, Spec cfg)
    {
        var cb = cfg.Cabin;
        var dash = new Color(0.055f, 0.055f, 0.06f);
        var seat = new Color(0.075f, 0.070f, 0.075f);
        var trim = new Color(0.16f, 0.15f, 0.14f);
        // vnútorná šírka kabíny (nie šírka celej karosérie — predtým sedačky
        // trčali z auta ako plošina nad dverami)
        float inner = cb.Th * 1.55f;

        // palubovka + stredový tunel
        Box(g, new Vector3(inner * 0.94f, 0.24f, 0.34f),
            new Vector3(0, cb.Yb + 0.20f, cb.B1 - 0.28f), dash);
        Box(g, new Vector3(0.18f, 0.14f, (cb.B1 - cb.B0) * 0.55f),
            new Vector3(0, cb.Yb + 0.10f, (cb.B1 + cb.B0) * 0.5f + 0.15f), trim);

        // volant: prstenec + tri lúče (torus z rúr, aby nebol hranatý);
        // celý interiér musí zostať POD strechou, inak čnie nad karosériu.
        // Vodič je vľavo (+X je pri predku +Z ľavá strana auta).
        Vector3 wc = new(0.34f, cb.Yb + 0.27f, cb.B1 - 0.46f);
        const int ringSeg = 16;
        for (int i = 0; i < ringSeg; i++)
        {
            float a0 = Mathf.Tau * i / ringSeg, a1 = Mathf.Tau * (i + 1) / ringSeg;
            Vector3 p0 = wc + new Vector3(Mathf.Cos(a0) * 0.15f, Mathf.Sin(a0) * 0.15f, 0);
            Vector3 p1 = wc + new Vector3(Mathf.Cos(a1) * 0.15f, Mathf.Sin(a1) * 0.15f, 0);
            g.Tube(p0, p1, 0.018f, 0.018f, dash, 6);
        }
        for (int i = 0; i < 3; i++)
        {
            float a = Mathf.Tau * i / 3f + 0.4f;
            Vector3 e = wc + new Vector3(Mathf.Cos(a) * 0.14f, Mathf.Sin(a) * 0.14f, 0);
            g.Tube(wc, e, 0.013f, 0.011f, trim, 5);
        }

        // predné sedadlá (sedák + operadlo) a zadná lavica — predné sedia
        // relatívne k prednej hrane kabíny, aby boli pri volante aj v dodávke
        float frontSeatZ = cb.B1 - 0.72f;
        for (int sx = -1; sx <= 1; sx += 2)
        {
            float x = sx * inner * 0.26f;
            Box(g, new Vector3(0.40f, 0.11f, 0.50f),
                new Vector3(x, cb.Yb + 0.08f, frontSeatZ), seat);
            Box(g, new Vector3(0.40f, 0.34f, 0.12f),
                new Vector3(x, cb.Yb + 0.25f, frontSeatZ - 0.28f), seat);
            Box(g, new Vector3(0.16f, 0.07f, 0.08f),
                new Vector3(x, cb.Yb + 0.34f, frontSeatZ - 0.27f), trim);
        }
        // zadná lavica musí zostať POD zadným sklom — pri B0-0,10 trčala
        // z karosérie nad kufor ako plošina
        Box(g, new Vector3(inner * 0.94f, 0.11f, 0.44f),
            new Vector3(0, cb.Yb + 0.08f, cb.B0 + 0.42f), seat);
        Box(g, new Vector3(inner * 0.94f, 0.30f, 0.11f),
            new Vector3(0, cb.Yb + 0.22f, cb.B0 + 0.20f), seat);
    }

    /// <summary>Mäkký kontaktný tieň v geometrii auta — MultiMesh nevie Decal,
    /// tak každá inštancia nesie vlastný priesvitný elipsový tieň pod sebou.</summary>
    private static void ContactShadow(Geo g, float zRear, float zFront, float halfW)
    {
        int seg = 24;
        float len = (zFront - zRear) * 0.5f + 0.18f;
        float zc = (zFront + zRear) * 0.5f;
        float wid = halfW * 0.92f;
        const float y = 0.018f;
        void V(Vector3 p, float a)
        {
            g.P.Add(p);
            g.N.Add(Vector3.Up);
            g.C.Add(new Color(0f, 0f, 0f, a));
        }
        Vector3 c = new(0, y, zc);
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Tau * i / seg, a1 = Mathf.Tau * (i + 1) / seg;
            Vector3 p0 = new(Mathf.Cos(a0) * wid, y, zc + Mathf.Sin(a0) * len);
            Vector3 p1 = new(Mathf.Cos(a1) * wid, y, zc + Mathf.Sin(a1) * len);
            V(c, 0.50f); V(p0, 0f); V(p1, 0f);
        }
    }

    // Zdieľané svetelné materiály pre všetky autá — SetNight() rozsvieti
    // predné aj zadné svetlá naraz bez prerábania meshov.
    private static StandardMaterial3D _lensMat, _tailMat, _amberMat;
    private static float _lastNight = -1f;

    /// <summary>0 = deň (sklo svetla), 1 = noc (predné svetlá svietia, zadné
    /// červené sú jasnejšie). Volá Main.ApplyDayPhase().</summary>
    public static void SetNight(float night)
    {
        night = Mathf.Clamp(night, 0f, 1f);
        if (Mathf.Abs(night - _lastNight) < 0.005f) return;
        _lastNight = night;
        if (_lensMat != null)
        {
            _lensMat.EmissionEnergyMultiplier = Mathf.Lerp(0.32f, 2.6f, night);
            _lensMat.AlbedoColor = new Color(0.86f, 0.86f, 0.80f).Lerp(new Color(1f, 0.97f, 0.86f), night);
        }
        if (_tailMat != null)
            _tailMat.EmissionEnergyMultiplier = Mathf.Lerp(0.26f, 1.75f, night);
        if (_amberMat != null)
            _amberMat.EmissionEnergyMultiplier = Mathf.Lerp(0.30f, 1.25f, night);
    }

    private static StandardMaterial3D _brakeGlowMat;

    /// <summary>Prídavný lesk brzdových svetiel pre AI MultiMesh autá — jeden
    /// malý mesh na typ, inštancia sa objaví len keď auto brzdí. Zdieľaný
    /// materiál zadných svetiel sa tak nemusí meniť per-auto.</summary>
    public static ArrayMesh BuildBrakeGlow(int type)
    {
        var cfg = Types[type];
        var g = new Geo();
        float gz = cfg.Rear.Z - 0.036f;
        for (int sx = -1; sx <= 1; sx += 2)
            g.RoundedBox(new Vector3(sx * cfg.Brake.X, cfg.Brake.Y, gz),
                new Vector3(0.40f, 0.145f, 0.014f), Colors.White, 0.22f);
        // tretie brzdové svetlo pod hornou hranou zadného skla
        g.RoundedBox(new Vector3(0, cfg.Cabin.Yt - 0.095f, cfg.Cabin.T0 - 0.062f),
            new Vector3(0.34f, 0.026f, 0.014f), Colors.White, 0.22f);
        _brakeGlowMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.10f, 0.04f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            EmissionEnabled = true,
            Emission = new Color(1f, 0.08f, 0.03f),
            EmissionEnergyMultiplier = 3.4f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var mesh = new ArrayMesh();
        int surf = 0;
        AppendSurface(mesh, ref surf, g, _brakeGlowMat);
        return mesh;
    }

    private static ArrayMesh Commit(Geo paint, Geo glass, Geo metal, Geo rubber, Geo lens, Geo tail, Geo amber,
                                    Geo interior, Geo shadow, Geo plate, Geo alloy, Geo plastic)
    {
        var mesh = new ArrayMesh();
        int surf = 0;
        AppendSurface(mesh, ref surf, paint, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            // kovový lak s clearcoatom: presné PBR hodnoty pre lesklý lak áut
            Metallic = 0.60f,
            Roughness = 0.25f,
            ClearcoatEnabled = true,
            Clearcoat = 1.0f,
            ClearcoatRoughness = 0.10f,
            MetallicSpecular = 0.55f,
            // poistka proti dieram v karosérii (LOD geometria má tenké plochy)
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, glass, new StandardMaterial3D
        {
            // tmavé reflexné sklo (metallic 0.9 + nízka drsnosť). Bez priehľadnosti:
            // AI autá (LOD) nemajú interiér, takže priesvitné sklo ich robilo
            // doslova priehľadné — cez kabínu bolo vidno cestu a svet za autom.
            AlbedoColor = new Color(0.035f, 0.055f, 0.075f),
            Metallic = 0.90f,
            Roughness = 0.05f,
            MetallicSpecular = 0.62f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, metal, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Metallic = 1.0f,
            Roughness = 0.20f,
            MetallicSpecular = 0.62f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, rubber, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Metallic = 0.0f,
            Roughness = 0.92f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        _lensMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.97f, 0.86f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.96f, 0.84f),
            EmissionEnergyMultiplier = 0.32f,
            Roughness = 0.10f,
            Metallic = 0.2f,
            ClearcoatEnabled = true,
            Clearcoat = 0.8f,
            ClearcoatRoughness = 0.04f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        AppendSurface(mesh, ref surf, lens, _lensMat);
        _tailMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.55f, 0.05f, 0.04f),
            EmissionEnabled = true,
            Emission = new Color(0.85f, 0.06f, 0.03f),
            EmissionEnergyMultiplier = 0.26f,
            Roughness = 0.16f,
            ClearcoatEnabled = true,
            Clearcoat = 0.7f,
            ClearcoatRoughness = 0.05f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        AppendSurface(mesh, ref surf, tail, _tailMat);
        _amberMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.85f, 0.42f, 0.05f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.50f, 0.08f),
            EmissionEnergyMultiplier = 0.30f,
            Roughness = 0.18f,
            ClearcoatEnabled = true,
            Clearcoat = 0.6f,
            ClearcoatRoughness = 0.06f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        AppendSurface(mesh, ref surf, amber, _amberMat);
        AppendSurface(mesh, ref surf, interior, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.86f,
            Metallic = 0.0f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, shadow, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoColor = Colors.White,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DisableReceiveShadows = true,
        });
        // ŠPZ — textúrovaná značka (EU pás + znaky), posledný surface, aby
        // hráčov override (0 = lak, 1 = sklo) ostal netknutý
        AppendSurface(mesh, ref surf, plate, new StandardMaterial3D
        {
            AlbedoTexture = AssetTextures.LicensePlate(),
            Roughness = 0.35f,
            Metallic = 0.05f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        // hliníkové ráfiky: presné metallic 0.85 / roughness 0.20
        AppendSurface(mesh, ref surf, alloy, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoColor = Colors.White,
            Metallic = 0.85f,
            Roughness = 0.20f,
            MetallicSpecular = 0.62f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        // matný tmavosivý plast (spodné lišty, soky, mriežky, zrkadlá)
        AppendSurface(mesh, ref surf, plastic, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoColor = Colors.White,
            Metallic = 0.0f,
            Roughness = 0.85f,
            MetallicSpecular = 0.35f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        return mesh;
    }

    /// <summary>Lem blatníka: vyvýšený polkruhový lem z 3D rúry okolo kolesa.
    /// Predtým to bol iba plochý pás, ktorý z uhla takmer zmizol.</summary>
    private static void ArchLip(Geo g, float x, float side, float cy, float cz, float r)
    {
        float major = r - 0.014f;
        g.Torus(new Vector3(x, cy, cz), new Vector3(-1f, 0f, 0f), major, 0.032f,
            Tone(TonePaint), 22, 8, 0f, Mathf.Pi, Vector3.Back);
        // jemné vnútorné zosilnenie lemu (tmavší spodok)
        g.Torus(new Vector3(x + side * 0.006f, cy, cz), new Vector3(-1f, 0f, 0f), major - 0.026f, 0.013f,
            Tone(ToneDark), 22, 6, 0f, Mathf.Pi, Vector3.Back);
    }

    private static void AppendSurface(ArrayMesh mesh, ref int surf, Geo g, Material mat)
    {
        if (g.P.Count == 0) return;
        bool uv = g.T.Count == g.P.Count && g.T.Count > 0;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < g.P.Count; i++)
        {
            st.SetNormal(g.N[i]);
            st.SetColor(g.C[i]);
            if (uv) st.SetUV(g.T[i]);
            st.AddVertex(g.P[i]);
        }
        st.Commit(mesh);
        mesh.SurfaceSetMaterial(surf++, mat);
    }

    // ---------- OSTRÁ TROJBOXOVÁ KAROSÉRIA ----------
    /// <summary>Plochý štvoruholník s vlastnou normálou (žiadne vyhladzovanie);
    /// hint určí vonkajšiu stranu, QuadFace zjednotí vinutie s normálou.</summary>
    private static void FlatQuad(Geo g, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, Vector3 hint)
    {
        Vector3 n = (b - a).Cross(c - a);
        if (n.LengthSquared() < 1e-12f) n = (c - a).Cross(d - a);
        if (n.LengthSquared() < 1e-12f) n = hint;
        n = n.Normalized();
        if (n.Dot(hint) < 0f) n = -n;
        g.QuadFace(a, b, c, d, n, col);
    }

    /// <summary>Priečny rez karosérie: ploché dno, rovné boky, skosené rameno
    /// a vystúpený stred kapoty (dve ostré lomové línie).</summary>
    private static Vector2[] BodySection(float hw, float yb, float yt)
    {
        float h = Mathf.Max(0.05f, yt - yb);
        float rx = Mathf.Min(0.11f, hw * 0.16f);
        float ry = Mathf.Min(0.075f, h * 0.18f);
        float shoulder = Mathf.Min(0.13f, h * 0.26f);
        float chamfer = Mathf.Min(0.06f, hw * 0.10f);
        float k = Mathf.Clamp((h - 0.20f) / 0.45f, 0f, 1f);
        float cx = Mathf.Min(0.44f, hw * 0.56f);
        float crease = 0.016f * k, ridge = 0.026f * k;
        return new[]
        {
            new Vector2(-hw + rx, yb), new Vector2(hw - rx, yb),
            new Vector2(hw, yb + ry), new Vector2(hw, yt - shoulder),
            new Vector2(hw - chamfer, yt), new Vector2(cx, yt + crease),
            new Vector2(0f, yt + ridge), new Vector2(-cx, yt + crease),
            new Vector2(-hw + chamfer, yt), new Vector2(-hw, yt - shoulder),
            new Vector2(-hw, yb + ry),
        };
    }

    private static void SharpBody(Geo g, Spec cfg)
    {
        var st = cfg.Hull;
        int ns = st.Length;
        var rings = new Vector3[ns][];
        for (int s = 0; s < ns; s++)
        {
            var sec = BodySection(st[s].Y, st[s].Z, st[s].W);
            var ring = new Vector3[sec.Length];
            for (int i = 0; i < sec.Length; i++)
                ring[i] = new Vector3(sec[i].X, sec[i].Y, st[s].X);
            rings[s] = ring;
        }
        for (int s = 0; s < ns - 1; s++)
        {
            float cy = (st[s].Z + st[s].W + st[s + 1].Z + st[s + 1].W) * 0.25f;
            int n = rings[s].Length;
            for (int i = 0; i < n; i++)
            {
                int i2 = (i + 1) % n;
                Vector3 a = rings[s][i], b = rings[s][i2];
                Vector3 c = rings[s + 1][i2], d = rings[s + 1][i];
                Vector3 mid = (a + b + c + d) * 0.25f;
                Vector3 hint = new(mid.X, mid.Y - cy, 0f);
                if (hint.LengthSquared() < 1e-8f) hint = Vector3.Up;
                hint = hint.Normalized();
                Color col = hint.Y < -0.55f ? Tone(ToneMid) : Tone(TonePaint);
                FlatQuad(g, a, b, c, d, col, hint);
            }
        }
        CapFace(g, rings[ns - 1], Vector3.Back, Tone(TonePaint));
        CapFace(g, rings[0], Vector3.Forward, Tone(TonePaint));
    }

    private static void CapFace(Geo g, Vector3[] ring, Vector3 n, Color col)
    {
        Vector3 ctr = Vector3.Zero;
        foreach (var p in ring) ctr += p;
        ctr /= ring.Length;
        for (int i = 0; i < ring.Length; i++)
        {
            Vector3 p = ring[i], q = ring[(i + 1) % ring.Length];
            if ((p - ctr).Cross(q - ctr).Dot(n) < 0f) (p, q) = (q, p);
            g.TriN(ctr, p, q, n, n, n, col);
        }
    }

    // ---------- KABÍNA: A/B/C STĹPIKY, SKLONENÉ SKLÁ, STRECHA ----------
    private static void SharpCabin(Geo paint, Geo glass, Geo rubber, CabinSpec cb)
    {
        float yb = cb.Yb, yt = cb.Yt;
        float Bh = cb.Bh, Th = cb.Th;
        float B0 = cb.B0, B1 = cb.B1, T0 = cb.T0, T1 = cb.T1;
        Color pc = Tone(TonePaint);

        // --- čelné sklo + rám na prednej sklopenej rovine ---
        Vector3 FrontPt(float t, float x) => new(x, Mathf.Lerp(yb, yt, t), Mathf.Lerp(B1, T1, t));
        Vector3 fN = new Vector3(0f, B1 - T1, yt - yb).Normalized();
        const float fT0 = 0.055f, fT1 = 0.945f, fInset = 0.085f;
        Vector3 FOut(float t, float s) => FrontPt(t, s * Mathf.Lerp(Bh, Th, t));
        Vector3 FGl(float t, float s) => FrontPt(t, s * (Mathf.Lerp(Bh, Th, t) - fInset));
        FlatQuad(paint, FOut(0f, -1f), FOut(0f, 1f), FOut(fT0, 1f), FOut(fT0, -1f), pc, fN);
        FlatQuad(paint, FOut(fT1, -1f), FOut(fT1, 1f), FOut(1f, 1f), FOut(1f, -1f), pc, fN);
        for (int s = -1; s <= 1; s += 2)
            FlatQuad(paint, FOut(fT0, s), FOut(fT1, s), FGl(fT1, s), FGl(fT0, s), pc, fN);
        Vector3 fo = fN * 0.004f;
        FlatQuad(glass, FGl(fT0, -1f) + fo, FGl(fT0, 1f) + fo,
            FGl(fT1, 1f) + fo, FGl(fT1, -1f) + fo, GlassCol, fN);

        // --- zadné sklo + rám na zadnej sklopenej rovine ---
        Vector3 RearPt(float t, float x) => new(x, Mathf.Lerp(yt, yb, t), Mathf.Lerp(T0, B0, t));
        Vector3 rN = new Vector3(0f, 0.9f, -1.0f).Normalized();
        const float rT0 = 0.075f, rT1 = 0.955f;
        float rInset = cb.VanGlass ? 0.12f : 0.14f;
        Vector3 ROut(float t, float s) => RearPt(t, s * Mathf.Lerp(Th, Bh, t));
        Vector3 RGl(float t, float s) => RearPt(t, s * (Mathf.Lerp(Th, Bh, t) - rInset));
        FlatQuad(paint, ROut(0f, -1f), ROut(0f, 1f), ROut(rT0, 1f), ROut(rT0, -1f), pc, rN);
        FlatQuad(paint, ROut(rT1, -1f), ROut(rT1, 1f), ROut(1f, 1f), ROut(1f, -1f), pc, rN);
        for (int s = -1; s <= 1; s += 2)
            FlatQuad(paint, ROut(rT0, s), ROut(rT1, s), RGl(rT1, s), RGl(rT0, s), pc, rN);
        Vector3 ro = rN * 0.004f;
        if (!cb.VanGlass)
        {
            FlatQuad(glass, RGl(rT0, -1f) + ro, RGl(rT0, 1f) + ro,
                RGl(rT1, 1f) + ro, RGl(rT1, -1f) + ro, GlassCol, rN);
        }
        else
        {
            // dodávka: dve okná zadných dverí oddelené stredovým stĺpikom
            const float mid = 0.06f;
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 a1 = RGl(rT0, s) + ro, a2 = RGl(rT1, s) + ro;
                Vector3 b1 = RearPt(rT0, s * mid) + ro, b2 = RearPt(rT1, s * mid) + ro;
                FlatQuad(glass, a1, a2, b2, b1, GlassCol, rN);
            }
            Vector3 mo = rN * 0.003f;
            FlatQuad(paint, RearPt(rT0, -mid) + mo, RearPt(rT0, mid) + mo,
                RearPt(rT1, mid) + mo, RearPt(rT1, -mid) + mo, pc, rN);
        }

        // --- strecha s jemným stredovým hrebeňom ---
        const float crown = 0.018f;
        Vector3 cf = new(0f, yt + crown, T1), cr = new(0f, yt + crown, T0);
        FlatQuad(paint, new Vector3(-Th, yt, T1), new Vector3(-Th, yt, T0), cr, cf, pc, Vector3.Up);
        FlatQuad(paint, cf, cr, new Vector3(Th, yt, T0), new Vector3(Th, yt, T1), pc, Vector3.Up);

        // --- boky: A/B/C stĺpiky, okná, strešná lišta a spodný lem ---
        float wA = 0.095f;
        float wCb = cb.VanGlass ? 0.12f : 0.20f;
        float wCt = cb.VanGlass ? 0.08f : 0.11f;
        float wB = cb.VanGlass ? 0.12f : 0.10f;
        float fB = cb.VanGlass ? 0.30f : 0.44f;
        float gBot = yb + 0.035f, gTop = yt - 0.065f;
        float zBf0 = B1 - wA, zBb0 = B0 + wCb;
        float zTf0 = T1 - wA, zTb0 = T0 + wCt;
        float bBot = Mathf.Lerp(zBf0, zBb0, fB);
        float bTop = Mathf.Lerp(zTf0, zTb0, fB);
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 sh = new(s, 0f, 0f);
            Vector3 SidePt(float y, float z)
            {
                float t = Mathf.Clamp((y - yb) / Mathf.Max(1e-4f, yt - yb), 0f, 1f);
                return new Vector3(s * Mathf.Lerp(Bh, Th, t), y, z);
            }
            // A stĺpik
            FlatQuad(paint, SidePt(yb, B1), SidePt(yb, B1 - wA), SidePt(yt, T1 - wA), SidePt(yt, T1), pc, sh);
            // C stĺpik
            FlatQuad(paint, SidePt(yb, B0 + wCb), SidePt(yb, B0), SidePt(yt, T0), SidePt(yt, T0 + wCt), pc, sh);
            // B stĺpik
            FlatQuad(paint, SidePt(yb, bBot + wB * 0.5f), SidePt(yb, bBot - wB * 0.5f),
                SidePt(yt, bTop - wB * 0.5f), SidePt(yt, bTop + wB * 0.5f), pc, sh);
            // strešná lišta nad oknami (farba karosérie)
            FlatQuad(paint, SidePt(gTop, zTf0), SidePt(gTop, zTb0), SidePt(yt, zTb0), SidePt(yt, zTf0), pc, sh);
            // tmavý spodný lem okien
            Vector3 so = sh * 0.004f;
            FlatQuad(rubber, SidePt(yb, zBf0) + so, SidePt(yb, zBb0) + so,
                SidePt(gBot, zBb0) + so, SidePt(gBot, zBf0) + so, Tone(0.06f), sh);
            Vector3 go = sh * 0.002f;
            if (cb.VanGlass)
            {
                // predné okno dverí + plná bočnica vzadu
                FlatQuad(glass, SidePt(gBot, zBf0) + go, SidePt(gBot, bBot + wB * 0.5f) + go,
                    SidePt(gTop, bTop + wB * 0.5f) + go, SidePt(gTop, zTf0) + go, GlassCol, sh);
                FlatQuad(paint, SidePt(gBot, bBot - wB * 0.5f), SidePt(gBot, zBb0),
                    SidePt(gTop, zTb0), SidePt(gTop, bTop - wB * 0.5f), pc, sh);
            }
            else
            {
                FlatQuad(glass, SidePt(gBot, zBf0) + go, SidePt(gBot, bBot + wB * 0.5f) + go,
                    SidePt(gTop, bTop + wB * 0.5f) + go, SidePt(gTop, zTf0) + go, GlassCol, sh);
                FlatQuad(glass, SidePt(gBot, bBot - wB * 0.5f) + go, SidePt(gBot, zBb0) + go,
                    SidePt(gTop, zTb0) + go, SidePt(gTop, bTop - wB * 0.5f) + go, GlassCol, sh);
            }
        }
    }


    // ---------- PODBEH + KOLESO ----------
    private static void Well(Geo g, float x, float cy, float cz, float r)
    {
        int seg = 24;
        Vector3 center = new(x, cy, cz);
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Pi * i / seg, a1 = Mathf.Pi * (i + 1) / seg;
            Vector3 p0 = new(x, cy + Mathf.Sin(a0) * r, cz + Mathf.Cos(a0) * r);
            Vector3 p1 = new(x, cy + Mathf.Sin(a1) * r, cz + Mathf.Cos(a1) * r);
            g.Tri(center, p0, p1, Tone(ToneDark));
        }
    }

    /// <summary>Koleso: guma (behúň + bočnice), ráfik s 5 lúčmi a brzdový kotúč.</summary>
    private static void Wheel(Geo rubber, Geo metal, Vector3 c, float radius, float width)
    {
        // 48 segmentov: hladký behúň bez viditeľných hrán
        const int seg = 48;
        float x0 = c.X - width * 0.5f, x1 = c.X + width * 0.5f;
        Vector3 cc0 = new(x0, c.Y, c.Z), cc1 = new(x1, c.Y, c.Z);
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Tau * i / seg, a1 = Mathf.Tau * (i + 1) / seg;
            float s0 = Mathf.Sin(a0), c0 = Mathf.Cos(a0), s1 = Mathf.Sin(a1), c1 = Mathf.Cos(a1);
            Vector3 p0 = new(x0, c.Y + s0 * radius, c.Z + c0 * radius);
            Vector3 p1 = new(x0, c.Y + s1 * radius, c.Z + c1 * radius);
            Vector3 q0 = new(x1, c.Y + s0 * radius, c.Z + c0 * radius);
            Vector3 q1 = new(x1, c.Y + s1 * radius, c.Z + c1 * radius);
            // behúň + skosená bočnica
            Vector3 p0i = new(x0, c.Y + s0 * radius * 0.96f, c.Z + c0 * radius * 0.96f);
            Vector3 p1i = new(x0, c.Y + s1 * radius * 0.96f, c.Z + c1 * radius * 0.96f);
            Vector3 q0i = new(x1, c.Y + s0 * radius * 0.96f, c.Z + c0 * radius * 0.96f);
            Vector3 q1i = new(x1, c.Y + s1 * radius * 0.96f, c.Z + c1 * radius * 0.96f);
            rubber.Quad(p0, q0, q1, p1, RubberCol);
            rubber.Quad(p0, p0i, p1i, p1, RubberCol);
            rubber.Quad(q0, q1, q1i, q0i, RubberCol);
            rubber.Tri(cc0, p1, p0, RubberCol);
            rubber.Tri(cc1, q0, q1, RubberCol);
        }

        // ráfik na vonkajšej strane
        float side = Mathf.Sign(c.X == 0 ? 1 : c.X);
        float xr = c.X + side * (width * 0.5f + 0.014f);
        float rr = radius * 0.60f;
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Tau * i / seg, a1 = Mathf.Tau * (i + 1) / seg;
            Vector3 p0 = new(xr, c.Y + Mathf.Sin(a0) * rr, c.Z + Mathf.Cos(a0) * rr);
            Vector3 p1 = new(xr, c.Y + Mathf.Sin(a1) * rr, c.Z + Mathf.Cos(a1) * rr);
            metal.Tri(new Vector3(xr, c.Y, c.Z), p0, p1, ChromeCol);
        }
        // 5 lúčov na vonkajší strane + stredová matica
        for (int i = 0; i < 5; i++)
        {
            float ang = Mathf.Tau * i / 5f;
            Spoke(metal, xr + side * 0.006f, side, c.Y, c.Z, ang, 0.045f, rr * 0.94f, 0.035f);
        }
        metal.Tri(new Vector3(xr + side * 0.012f, c.Y + 0.055f, c.Z),
                  new Vector3(xr + side * 0.012f, c.Y - 0.028f, c.Z + 0.048f),
                  new Vector3(xr + side * 0.012f, c.Y - 0.028f, c.Z - 0.048f), Tone(0.55f));

        // obruč ráfika: vyvýšený lem po obvode disku — ráfik bez neho vyzerá
        // ako plochý papierový disk
        const int rimSeg = 24;
        var lipPrev = Vector3.Zero;
        for (int i = 0; i <= rimSeg; i++)
        {
            float a = Mathf.Tau * i / rimSeg;
            var p = new Vector3(xr + side * 0.012f, c.Y + Mathf.Sin(a) * rr, c.Z + Mathf.Cos(a) * rr);
            if (i > 0) metal.Tube(lipPrev, p, 0.012f, 0.012f, ChromeCol, 5);
            lipPrev = p;
        }
        // stredová matica + päť skrutiek (detail, ale čítateľný z 2 m)
        for (int i = 0; i < 5; i++)
        {
            float ang = Mathf.Tau * i / 5f + 0.3f;
            Box(metal, new Vector3(0.015f, 0.015f, 0.015f),
                new Vector3(xr + side * 0.012f, c.Y + Mathf.Sin(ang) * rr * 0.30f, c.Z + Mathf.Cos(ang) * rr * 0.30f), Tone(0.50f));
        }

        // brzdový kotúč za ráfikom (statický voči karosérii, ale vidno ho cez lúče)
        float xd = c.X - side * 0.045f;
        for (int i = 0; i < 12; i++)
        {
            float a0 = Mathf.Tau * i / 12, a1 = Mathf.Tau * (i + 1) / 12;
            Vector3 p0 = new(xd, c.Y + Mathf.Sin(a0) * radius * 0.55f, c.Z + Mathf.Cos(a0) * radius * 0.55f);
            Vector3 p1 = new(xd, c.Y + Mathf.Sin(a1) * radius * 0.55f, c.Z + Mathf.Cos(a1) * radius * 0.55f);
            metal.Tri(new Vector3(xd, c.Y, c.Z), p0, p1, Tone(0.42f));
        }
    }

    /// <summary>Ľahké koleso pre AI dopravu: 12-segmentová guma + plochý ráfik.
    /// Plné koleso s drážkami, lúčmi a brzdovým kotúčom má hráč a misie.</summary>
    private static void WheelLow(Geo rubber, Geo metal, Vector3 c, float radius, float width)
    {
        const int seg = 12;
        float x0 = c.X - width * 0.5f, x1 = c.X + width * 0.5f;
        var cc0 = new Vector3(x0, c.Y, c.Z);
        var cc1 = new Vector3(x1, c.Y, c.Z);
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Tau * i / seg, a1 = Mathf.Tau * (i + 1) / seg;
            float s0 = Mathf.Sin(a0), co0 = Mathf.Cos(a0), s1 = Mathf.Sin(a1), co1 = Mathf.Cos(a1);
            var p0 = new Vector3(x0, c.Y + s0 * radius, c.Z + co0 * radius);
            var p1 = new Vector3(x0, c.Y + s1 * radius, c.Z + co1 * radius);
            var q0 = new Vector3(x1, c.Y + s0 * radius, c.Z + co0 * radius);
            var q1 = new Vector3(x1, c.Y + s1 * radius, c.Z + co1 * radius);
            rubber.Quad(p0, q0, q1, p1, RubberCol);
            rubber.Tri(cc0, p1, p0, RubberCol);
            rubber.Tri(cc1, q0, q1, RubberCol);
        }
        float side = Mathf.Sign(c.X == 0 ? 1f : c.X);
        float xr = c.X + side * (width * 0.5f + 0.012f);
        float rr = radius * 0.60f;
        var ctr = new Vector3(xr, c.Y, c.Z);
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Tau * i / seg, a1 = Mathf.Tau * (i + 1) / seg;
            var p0 = new Vector3(xr, c.Y + Mathf.Sin(a0) * rr, c.Z + Mathf.Cos(a0) * rr);
            var p1 = new Vector3(xr, c.Y + Mathf.Sin(a1) * rr, c.Z + Mathf.Cos(a1) * rr);
            metal.Tri(ctr, p0, p1, ChromeCol);
        }
    }

    /// <summary>Plochý lúč ráfika v rovine YZ (obojstranný, cull je vypnutý).</summary>
    private static void Spoke(Geo g, float x, float side, float cy, float cz, float ang, float r0, float r1, float halfW)
    {
        Vector3 radial = new(0, Mathf.Sin(ang), Mathf.Cos(ang));
        Vector3 tang = new(0, Mathf.Cos(ang), -Mathf.Sin(ang));
        Vector3 ctr = new(x, cy, cz);
        Vector3 a = ctr + radial * r0 - tang * halfW * 0.55f;
        Vector3 b = ctr + radial * r0 + tang * halfW * 0.55f;
        Vector3 d = ctr + radial * r1 - tang * halfW;
        Vector3 e = ctr + radial * r1 + tang * halfW;
        g.QuadN(a, b, e, d, new Vector3(side, 0, 0), ChromeCol);
    }

    /// <summary>Koleso: profilovaná pneumatika s obvodovými drážkami a zaoblenou
    /// bočnicou, lisovaný ráfik s rozvidlenými lúčmi, brzdový kotúč s treňou a maticami.</summary>
    private static void WheelDetailed(Geo rubber, Geo metal, Vector3 c, float radius, float width)
    {
        const int seg = 36;
        float side = Mathf.Sign(c.X == 0 ? 1f : c.X);
        float hw = width * 0.5f;
        float x0 = c.X - hw;
        float[] pf = { -1.00f, -0.95f, -0.84f, -0.62f, -0.42f, -0.38f, -0.20f, -0.16f,
                        0.16f, 0.20f, 0.38f, 0.42f, 0.62f, 0.84f, 0.95f, 1.00f };
        float[] pr = { 0.68f, 0.81f, 0.93f, 0.995f, 1.00f, 0.972f, 1.00f, 0.972f,
                       0.972f, 1.00f, 0.972f, 1.00f, 0.995f, 0.93f, 0.81f, 0.68f };
        int k = pf.Length;
        var nrm = new Vector3[k];
        for (int j = 0; j < k; j++)
        {
            int ja = Mathf.Max(0, j - 1), jb = Mathf.Min(k - 1, j + 1);
            float dx = (pf[jb] - pf[ja]) * hw;
            float dr = (pr[jb] - pr[ja]) * radius;
            float nx = -dr, nr = dx;
            float nl = Mathf.Sqrt(nx * nx + nr * nr);
            if (nl < 1e-6f) { nx = 0; nr = 1; nl = 1; }
            nrm[j] = new Vector3(nx / nl, nr / nl, 0f);
        }
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Tau * i / seg, a1 = Mathf.Tau * (i + 1) / seg;
            float s0 = Mathf.Sin(a0), c0 = Mathf.Cos(a0), s1 = Mathf.Sin(a1), c1 = Mathf.Cos(a1);
            for (int j = 0; j < k - 1; j++)
            {
                Vector3 P0(float s, float co) => new Vector3(x0 + pf[j] * hw, c.Y + s * pr[j] * radius, c.Z + co * pr[j] * radius);
                Vector3 P1(float s, float co) => new Vector3(x0 + pf[j + 1] * hw, c.Y + s * pr[j + 1] * radius, c.Z + co * pr[j + 1] * radius);
                Vector3 N0(float s, float co) => new Vector3(nrm[j].X, nrm[j].Y * s, nrm[j].Z * co).Normalized();
                Vector3 N1(float s, float co) => new Vector3(nrm[j + 1].X, nrm[j + 1].Y * s, nrm[j + 1].Z * co).Normalized();
                rubber.TriN(P0(s0, c0), P1(s0, c0), P1(s1, c1), N0(s0, c0), N1(s0, c0), N1(s1, c1), RubberCol);
                rubber.TriN(P0(s0, c0), P1(s1, c1), P0(s1, c1), N0(s0, c0), N1(s1, c1), N0(s1, c1), RubberCol);
            }
        }
        float xOuter = c.X + side * hw;
        var wallCol = new Color(0.13f, 0.13f, 0.14f);
        rubber.Torus(new Vector3(c.X + side * hw * 0.90f, c.Y, c.Z), new Vector3(1f, 0f, 0f),
            radius * 0.865f, 0.009f, wallCol, 30, 6);
        rubber.Torus(new Vector3(c.X - side * hw * 0.90f, c.Y, c.Z), new Vector3(1f, 0f, 0f),
            radius * 0.865f, 0.008f, wallCol, 24, 6);

        float rr = radius * 0.61f;
        float faceX = xOuter - side * 0.014f;
        float backX = c.X - side * 0.04f;
        metal.Tube(new Vector3(backX, c.Y, c.Z), new Vector3(faceX, c.Y, c.Z), rr * 0.92f, rr, Tone(0.46f), 28, caps: false);
        metal.Torus(new Vector3(faceX + side * 0.006f, c.Y, c.Z), new Vector3(1f, 0f, 0f), rr * 1.015f, 0.018f, ChromeCol, 28, 7);
        metal.Torus(new Vector3(xOuter - side * 0.052f, c.Y, c.Z), new Vector3(1f, 0f, 0f), rr * 0.915f, 0.011f, Tone(0.38f), 24, 6);

        float xd = xOuter - side * 0.085f;
        metal.Tube(new Vector3(xd - side * 0.012f, c.Y, c.Z), new Vector3(xd + side * 0.012f, c.Y, c.Z),
            rr * 0.84f, rr * 0.84f, Tone(0.36f), 28, caps: true);
        metal.Torus(new Vector3(xd + side * 0.014f, c.Y, c.Z), new Vector3(1f, 0f, 0f), rr * 0.56f, 0.012f, Tone(0.50f), 20, 6);
        float ca = 0.95f;
        metal.RoundedBox(new Vector3(xd + side * 0.004f, c.Y + Mathf.Sin(ca) * rr * 0.68f, c.Z + Mathf.Cos(ca) * rr * 0.68f),
            new Vector3(0.062f, 0.19f, 0.11f), new Color(0.78f, 0.10f, 0.06f), 0.3f);

        Vector3 radial(float a) => new Vector3(0f, Mathf.Sin(a), Mathf.Cos(a));
        float hubX = faceX - side * 0.020f;
        for (int i = 0; i < 5; i++)
        {
            float a = Mathf.Tau * i / 5f + 0.31f;
            Vector3 hub = new Vector3(hubX, c.Y, c.Z) + radial(a) * rr * 0.19f;
            for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                Vector3 rim = new Vector3(faceX + side * 0.008f, c.Y, c.Z) + radial(a + sgn * 0.14f) * rr * 0.94f;
                Vector3 mid = new Vector3(faceX - side * 0.006f, c.Y, c.Z) + radial(a + sgn * 0.055f) * rr * 0.56f;
                metal.Tube(hub, mid, 0.020f, 0.015f, ChromeCol, 6, caps: false);
                metal.Tube(mid, rim, 0.015f, 0.010f, ChromeCol, 6, caps: true);
            }
        }
        metal.Tube(new Vector3(hubX - side * 0.030f, c.Y, c.Z), new Vector3(hubX + side * 0.034f, c.Y, c.Z),
            rr * 0.25f, rr * 0.23f, Tone(0.58f), 18, caps: true);
        metal.Torus(new Vector3(hubX + side * 0.036f, c.Y, c.Z), new Vector3(1f, 0f, 0f), rr * 0.13f, 0.010f, Tone(0.34f), 14, 6);
        metal.Tube(new Vector3(hubX + side * 0.034f, c.Y, c.Z), new Vector3(hubX + side * 0.046f, c.Y, c.Z),
            rr * 0.085f, rr * 0.075f, Tone(0.72f), 12, caps: true);
        for (int i = 0; i < 5; i++)
        {
            float a = Mathf.Tau * i / 5f + 0.9f;
            Vector3 p = new Vector3(hubX + side * 0.030f, c.Y, c.Z) + radial(a) * rr * 0.35f;
            metal.Tube(p, p + new Vector3(side * 0.020f, 0f, 0f), 0.013f, 0.012f, Tone(0.42f), 6, caps: true);
        }
    }

    // ---------- NÁRAZNÍK, MRIEŽKA, SVETLÁ, ŠPZ ----------
    // ---------- NÁRAZNÍK, MRIEŽKA, SVETLÁ, ŠPZ ----------
    private static void EndCap(Geo paint, Geo metal, Geo rubber, Geo plastic, Geo lens, Geo tail, Geo amber, Geo plate,
                               EndSpec o, int dir, Vector3 L)
    {
        float zc = o.Z - dir * o.D * 0.5f;
        // ostrý nárazník (malé skosenie) a matný tmavosivý spodný lem
        paint.RoundedBox(new Vector3(0, o.Y, zc), new Vector3(o.W, o.H, o.D), Tone(TonePaint), 0.12f);
        plastic.RoundedBox(new Vector3(0, o.Y - o.H * 0.44f, zc),
            new Vector3(o.W * 0.96f, o.H * 0.40f, o.D * 0.98f), Tone(0.18f), 0.10f);
        // splitter vpredu / difúzor vzadu
        plastic.RoundedBox(new Vector3(0, o.Y - o.H * 0.66f, zc + dir * (o.D * 0.42f)),
            new Vector3(o.W * 0.90f, 0.04f, 0.075f), Tone(0.11f), 0.12f);
        float outerZ = o.Z;
        if (o.Gw > 0)
        {
            float gz = outerZ + dir * 0.006f;
            plastic.RoundedBox(new Vector3(0, o.Gy, gz), new Vector3(o.Gw, o.Gh, 0.045f), Tone(0.08f), 0.10f);
            int bars = o.Bars > 0 ? o.Bars : 3;
            for (int i = 0; i < bars; i++)
            {
                float y = o.Gy - o.Gh * 0.34f + i * (o.Gh * 0.68f / Mathf.Max(1, bars - 1));
                metal.RoundedBox(new Vector3(0, y, gz + dir * 0.028f),
                    new Vector3(o.Gw - 0.10f, 0.018f, 0.022f), Tone(ToneChr), 0.15f);
            }
            metal.RoundedBox(new Vector3(0, o.Gy + o.Gh * 0.5f, gz + dir * 0.018f),
                new Vector3(o.Gw + 0.03f, 0.022f, 0.028f), Tone(ToneChr), 0.15f);
            metal.RoundedBox(new Vector3(0, o.Gy - o.Gh * 0.5f, gz + dir * 0.018f),
                new Vector3(o.Gw + 0.03f, 0.022f, 0.028f), Tone(ToneChr), 0.15f);
            metal.Torus(new Vector3(0, o.Gy, gz + dir * 0.042f), new Vector3(0, 0, 1),
                0.060f, 0.010f, Tone(ToneChr), 16, 6);
            metal.Tube(new Vector3(0, o.Gy, gz + dir * 0.028f), new Vector3(0, o.Gy, gz + dir * 0.048f),
                0.044f, 0.038f, Tone(0.62f), 12, caps: true);
        }
        // svetlá: zapustené do čelnej plochy nárazníka, kryt + šošovka/moduly
        float lz = outerZ + dir * 0.010f;
        for (int sx = -1; sx <= 1; sx += 2)
        {
            // tmavý kryt je zapustený za šošovku, aby sklo neprekryl
            plastic.RoundedBox(new Vector3(sx * L.X, L.Y, outerZ - dir * 0.028f),
                new Vector3(0.46f, 0.22f, 0.07f), Tone(0.09f), 0.12f);
            (dir > 0 ? lens : tail).RoundedBox(new Vector3(sx * L.X, L.Y, lz + dir * 0.006f),
                new Vector3(0.40f, 0.155f, 0.026f), Colors.White, 0.12f);
            rubber.RoundedBox(new Vector3(sx * L.X, L.Y - 0.010f, lz + dir * 0.022f),
                new Vector3(0.39f, 0.014f, 0.012f), Tone(0.08f), 0.12f);
            if (dir > 0)
            {
                lens.Tube(new Vector3(sx * L.X - sx * 0.10f, L.Y, lz + dir * 0.012f),
                    new Vector3(sx * L.X - sx * 0.10f, L.Y, lz + dir * 0.036f),
                    0.060f, 0.054f, Colors.White, 14, caps: true);
                lens.Tube(new Vector3(sx * L.X + sx * 0.095f, L.Y, lz + dir * 0.012f),
                    new Vector3(sx * L.X + sx * 0.095f, L.Y, lz + dir * 0.032f),
                    0.046f, 0.041f, Colors.White, 12, caps: true);
            }
            else
            {
                for (int k = -1; k <= 1; k++)
                    tail.RoundedBox(new Vector3(sx * L.X + k * 0.115f, L.Y + 0.022f, lz + dir * 0.022f),
                        new Vector3(0.085f, 0.030f, 0.010f), Colors.White, 0.15f);
            }
        }
        if (o.Plate)
        {
            plastic.RoundedBox(new Vector3(0, o.Py, outerZ + dir * 0.012f),
                new Vector3(0.50f, 0.18f, 0.032f), Tone(0.07f), 0.12f);
            float pz = outerZ + dir * 0.030f;
            const float hw = 0.21f, hh = 0.0525f;
            var nrm = new Vector3(0, 0, dir);
            var white = Tone(TonePaint);
            var tA = new Vector2(0, 1); var tB = new Vector2(1, 1);
            var tC = new Vector2(1, 0); var tD = new Vector2(0, 0);
            if (dir > 0)
                plate.QuadUv(new Vector3(-hw, o.Py - hh, pz), new Vector3(hw, o.Py - hh, pz),
                             new Vector3(hw, o.Py + hh, pz), new Vector3(-hw, o.Py + hh, pz),
                             nrm, white, tA, tB, tC, tD);
            else
                plate.QuadUv(new Vector3(hw, o.Py - hh, pz), new Vector3(-hw, o.Py - hh, pz),
                             new Vector3(-hw, o.Py + hh, pz), new Vector3(hw, o.Py + hh, pz),
                             nrm, white, tA, tB, tC, tD);
        }
        // smerovky na rohoch + bočné obrysové svetlo
        for (int sx = -1; sx <= 1; sx += 2)
        {
            amber.RoundedBox(new Vector3(sx * (o.W * 0.5f - 0.16f), o.Y + o.H * 0.24f, outerZ + dir * 0.008f),
                new Vector3(0.17f, 0.062f, 0.022f), Colors.White, 0.16f);
            amber.RoundedBox(new Vector3(sx * (o.W * 0.5f + 0.012f), o.Y + o.H * 0.10f, outerZ - dir * 0.12f),
                new Vector3(0.022f, 0.045f, 0.13f), Colors.White, 0.16f);
        }
        // hmlovky v spodnom plastovom leme
        for (int sx = -1; sx <= 1; sx += 2)
        {
            float fy = o.Y - o.H * 0.44f;
            float fz = outerZ + dir * 0.006f;
            plastic.RoundedBox(new Vector3(sx * 0.54f, fy, fz), new Vector3(0.21f, 0.085f, 0.028f), Tone(0.06f), 0.15f);
            var fog = dir > 0 ? lens : tail;
            fog.RoundedBox(new Vector3(sx * 0.54f, fy, fz + dir * 0.016f),
                new Vector3(0.15f, 0.050f, 0.016f), Colors.White, 0.16f);
            if (o.Gw <= 0)
            {
                for (int k = -2; k <= 2; k++)
                    plastic.RoundedBox(new Vector3(k * 0.18f, o.Y - o.H * 0.68f, outerZ - dir * 0.02f),
                        new Vector3(0.035f, 0.055f, 0.14f), Tone(0.10f), 0.12f);
            }
        }
    }

    // ---------- DROBNÉ DIELY KAROSÉRIE ----------
    private static void Trim(Geo paint, Geo metal, Geo rubber, Geo plastic, Geo amber, Geo tail, Spec cfg, float sideX)
    {
        var cb = cfg.Cabin;

        // zrkadlá: lakovaný kryt, tmavé zrkadlo, nožička a smerovka
        for (int sx = -1; sx <= 1; sx += 2)
        {
            float mz = cb.B1 - 0.13f;
            float mx = sx * (sideX + 0.085f);
            plastic.RoundedBox(new Vector3(sx * (cb.Bh + 0.035f), cb.Yb + 0.032f, mz),
                new Vector3(0.08f, 0.035f, 0.055f), Tone(0.14f), 0.16f);
            paint.RoundedBox(new Vector3(mx, cb.Yb + 0.070f, mz),
                new Vector3(0.17f, 0.10f, 0.13f), Tone(TonePaint), 0.18f);
            plastic.RoundedBox(new Vector3(mx, cb.Yb + 0.072f, mz - 0.068f),
                new Vector3(0.13f, 0.078f, 0.012f), Tone(0.06f), 0.15f);
            amber.RoundedBox(new Vector3(mx, cb.Yb + 0.045f, mz + 0.055f),
                new Vector3(0.10f, 0.020f, 0.020f), Colors.White, 0.15f);
        }

        float minY = 1f, maxY = 0f;
        foreach (var h in cfg.Hull) { minY = Mathf.Min(minY, h.Z); maxY = Mathf.Max(maxY, h.W); }
        float doorBot = minY + 0.14f, doorTop = maxY - 0.16f;
        float frontZ = -1000f, rearZ = 1000f;
        foreach (var w in cfg.Wp) { frontZ = Mathf.Max(frontZ, w.Y); rearZ = Mathf.Min(rearZ, w.Y); }

        // kľučky dverí (predné aj zadné) + bočné lišty + prahy
        for (int sx = -1; sx <= 1; sx += 2)
        {
            float hx = sx * (sideX + 0.010f);
            float hy = Mathf.Min(maxY - 0.22f, 0.80f);
            metal.RoundedBox(new Vector3(hx, hy, cb.B1 - 0.40f),
                new Vector3(0.026f, 0.032f, 0.16f), Tone(ToneChr), 0.15f);
            if (!cb.VanGlass)
                metal.RoundedBox(new Vector3(hx, hy, cb.B1 - 0.98f),
                    new Vector3(0.026f, 0.032f, 0.16f), Tone(ToneChr), 0.15f);
            // bočná ochranná lišta (matný plast)
            plastic.RoundedBox(new Vector3(sx * (sideX + 0.008f), 0.50f, (cb.B1 + cb.B0) * 0.5f),
                new Vector3(0.022f, 0.050f, Mathf.Abs(cb.B1 - cb.B0) * 0.78f), Tone(0.18f), 0.15f);
            // bočný znak / smerovka za predným blatníkom
            amber.RoundedBox(new Vector3(sx * (sideX + 0.012f), 0.66f, cb.B1 + 0.10f),
                new Vector3(0.022f, 0.040f, 0.13f), Colors.White, 0.15f);
            // prah medzi kolesami
            float sillLen = Mathf.Max(0.6f, (frontZ - rearZ) - 2f * (cfg.ArchR + 0.02f));
            plastic.RoundedBox(new Vector3(sx * (sideX + 0.012f), 0.295f, (frontZ + rearZ) * 0.5f),
                new Vector3(0.035f, 0.095f, sillLen), Tone(0.15f), 0.12f);
        }

        // stierače na čelnom skle
        for (int i = 0; i < 2; i++)
        {
            float wx = -0.20f + i * 0.40f;
            float wz = cb.B1 - 0.03f - i * 0.02f;
            rubber.RoundedBox(new Vector3(wx, cb.Yb + 0.060f, wz),
                new Vector3(0.42f, 0.014f, 0.020f), Tone(0.08f), 0.2f);
            metal.Tube(new Vector3(wx - 0.20f, cb.Yb + 0.055f, wz - 0.04f),
                new Vector3(wx - 0.08f, cb.Yb + 0.085f, wz + 0.025f), 0.007f, 0.006f, Tone(0.3f), 5);
        }

        // anténa na streche — šikmá tyč so základňou
        Vector3 antBase = new(-cb.Th * 0.55f, cb.Yt + 0.015f, cb.T0 + 0.30f);
        rubber.Tube(antBase, antBase + new Vector3(-0.02f, 0.045f, -0.01f), 0.028f, 0.018f, Tone(0.12f), 8, caps: true);
        metal.Tube(antBase + new Vector3(0f, 0.03f, 0f), antBase + new Vector3(-0.11f, 0.42f, -0.06f),
            0.010f, 0.004f, Tone(0.2f), 6, caps: true);

        // deliace špáry dverí: bez nich je bok jediná hladká plocha
        float seamX = sideX + 0.004f;
        float fB = cb.VanGlass ? 0.30f : 0.44f;
        float doorSplit = Mathf.Lerp(cb.B1 - 0.10f, cb.B0 + 0.12f, fB);
        float[] seams = { cb.B1 - 0.10f, doorSplit, cb.B0 + 0.12f };
        for (int sx = -1; sx <= 1; sx += 2)
            foreach (float sz in seams)
                rubber.Tube(new Vector3(sx * seamX, doorBot, sz), new Vector3(sx * seamX, doorTop, sz),
                    0.008f, 0.008f, Tone(0.08f), 5, caps: false);

        // palivové veko na zadnom blatníku
        for (int sx = -1; sx <= 1; sx += 2)
            paint.Tube(new Vector3(sx * (sideX - 0.006f), 0.80f, cfg.Rear.Z + 0.55f),
                new Vector3(sx * (sideX + 0.010f), 0.80f, cfg.Rear.Z + 0.55f), 0.075f, 0.071f, Tone(0.92f), 16, caps: true);

        // aerodynamický lízátko na kufri (sedan / hatch)
        if (!cfg.Rails)
            paint.RoundedBox(new Vector3(0, cb.Yb + 0.012f, cb.B0 - 0.07f),
                new Vector3(cb.Bh * 1.35f, 0.028f, 0.11f), Tone(TonePaint), 0.14f);

        // strešné lyžiny (dodávka/SUV)
        if (cfg.Rails)
        {
            float len = Mathf.Abs(cb.T1 - cb.T0);
            float zc = (cb.T0 + cb.T1) * 0.5f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                metal.RoundedBox(new Vector3(sx * (cb.Th - 0.045f), cb.Yt + 0.030f, zc),
                    new Vector3(0.034f, 0.028f, len * 0.84f), Tone(ToneChr), 0.16f);
                plastic.RoundedBox(new Vector3(sx * (cb.Th - 0.045f), cb.Yt + 0.006f, cb.T0 + 0.12f),
                    new Vector3(0.030f, 0.045f, 0.055f), Tone(0.12f), 0.15f);
                plastic.RoundedBox(new Vector3(sx * (cb.Th - 0.045f), cb.Yt + 0.006f, cb.T1 - 0.12f),
                    new Vector3(0.030f, 0.045f, 0.055f), Tone(0.12f), 0.15f);
            }
        }

        // tretie brzdové svetlo pod hornou hranou zadného skla (tail = reaguje na brzdu)
        tail.RoundedBox(new Vector3(0, cb.Yt - 0.095f, cb.T0 - 0.045f),
            new Vector3(0.36f, 0.028f, 0.018f), Colors.White, 0.15f);

        // dvojité výfuky: kónická koncovka s tmavým vnútrom
        for (int sx = -1; sx <= 1; sx += 2)
        {
            Vector3 ex = new(sx * 0.52f, cfg.Rear.Y - cfg.Rear.H * 0.5f - 0.025f, cfg.Rear.Z + 0.06f);
            metal.Tube(ex + new Vector3(0, 0, 0.07f), ex + new Vector3(0, 0, -0.045f), 0.042f, 0.052f, Tone(ToneChr), 14, caps: false);
            metal.Torus(ex + new Vector3(0, 0, -0.046f), new Vector3(0, 0, 1), 0.050f, 0.009f, Tone(0.82f), 14, 6);
            rubber.Tube(ex + new Vector3(0, 0, -0.047f), ex + new Vector3(0, 0, -0.040f), 0.041f, 0.041f, Tone(0.03f), 12, caps: true);
        }
        // podlaha / spodok karosérie
        float z0 = cfg.Hull[1].X, z1 = cfg.Hull[^2].X;
        Box(plastic, new Vector3(1.56f, 0.09f, Mathf.Abs(z1 - z0) * 0.90f),
            new Vector3(0, 0.26f, (z0 + z1) * 0.5f), Tone(0.06f));
    }


    private static void Box(Geo g, Vector3 size, Vector3 center, Color col)
    {
        Vector3 h = size * 0.5f;
        Vector3[] c =
        {
            center + new Vector3(-h.X, -h.Y, -h.Z), center + new Vector3(h.X, -h.Y, -h.Z),
            center + new Vector3(h.X, -h.Y, h.Z), center + new Vector3(-h.X, -h.Y, h.Z),
            center + new Vector3(-h.X, h.Y, -h.Z), center + new Vector3(h.X, h.Y, -h.Z),
            center + new Vector3(h.X, h.Y, h.Z), center + new Vector3(-h.X, h.Y, h.Z),
        };
        g.QuadN(c[0], c[1], c[2], c[3], Vector3.Down, col);
        g.QuadN(c[4], c[7], c[6], c[5], Vector3.Up, col);
        g.QuadN(c[0], c[4], c[5], c[1], Vector3.Forward, col);
        g.QuadN(c[3], c[2], c[6], c[7], Vector3.Back, col);
        g.QuadN(c[0], c[3], c[7], c[4], Vector3.Left, col);
        g.QuadN(c[1], c[5], c[6], c[2], Vector3.Right, col);
    }
}
