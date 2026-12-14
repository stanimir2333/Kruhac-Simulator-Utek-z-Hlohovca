using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Geometrie AI áut (sedan / hatch / dodávka / SUV) podľa webovej verzie
/// (src/ai/carmodels.js): loft karosérie, skosená kabína so sklom, strecha,
/// nárazníky, svetlá, kolesá a podbehy. Vertex farby držia kontrast dielov;
/// inštančná farba z MultiMesh násobí lak. Dve surface: lak+detaily a sklo.
/// Port so zjednodušenými drobnosťami (interiér, lišty, anténa, výfuk).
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

    private static readonly Spec Sedan = new()
    {
        Hull = new[]
        {
            new Vector4(-2.02f, 0.72f, 0.34f, 0.72f), new Vector4(-1.92f, 0.85f, 0.27f, 0.88f),
            new Vector4(-1.70f, 0.90f, 0.24f, 0.96f), new Vector4(-1.30f, 0.905f, 0.23f, 1.00f),
            new Vector4(-0.60f, 0.905f, 0.22f, 1.005f), new Vector4(0.20f, 0.905f, 0.22f, 1.00f),
            new Vector4(0.60f, 0.90f, 0.23f, 0.985f), new Vector4(1.05f, 0.895f, 0.24f, 0.955f),
            new Vector4(1.55f, 0.885f, 0.26f, 0.925f), new Vector4(1.86f, 0.855f, 0.30f, 0.86f),
            new Vector4(1.98f, 0.80f, 0.33f, 0.80f), new Vector4(2.02f, 0.68f, 0.38f, 0.70f),
        },
        Cabin = new CabinSpec
        {
            B0 = -1.05f, B1 = 0.60f, Bh = 0.850f, T0 = -0.88f, T1 = 0.22f, Th = 0.755f,
            Yb = 1.00f, Yt = 1.435f, R = 0.22f,
            Roof = new[] { 0f, 0.030f, 0.050f, 0.060f }, Scales = new[] { 1f, 0.97f, 0.86f, 0.62f },
        },
        Front = new EndSpec { Z = 2.06f, W = 1.78f, Y = 0.42f, H = 0.30f, D = 0.20f, Gw = 0.92f, Gh = 0.20f, Gy = 0.66f, Bars = 4, Plate = true, Py = 0.44f },
        Rear = new EndSpec { Z = -2.05f, W = 1.76f, Y = 0.42f, H = 0.30f, D = 0.20f, Plate = true, Py = 0.50f },
        Head = new Vector3(0.58f, 0.70f, 2.00f), Brake = new Vector3(0.60f, 0.68f, -1.99f),
        Wp = new[] { new Vector2(-0.785f, 1.35f), new Vector2(0.785f, 1.35f), new Vector2(-0.785f, -1.35f), new Vector2(0.785f, -1.35f) },
        ArchR = 0.43f,
    };

    private static readonly Spec Hatch = new()
    {
        Hull = new[]
        {
            new Vector4(-1.94f, 0.70f, 0.34f, 0.74f), new Vector4(-1.86f, 0.84f, 0.27f, 0.90f),
            new Vector4(-1.65f, 0.89f, 0.24f, 1.00f), new Vector4(-1.30f, 0.895f, 0.23f, 1.00f),
            new Vector4(-0.60f, 0.895f, 0.22f, 1.00f), new Vector4(0.20f, 0.895f, 0.22f, 1.00f),
            new Vector4(0.55f, 0.89f, 0.23f, 0.985f), new Vector4(1.00f, 0.885f, 0.24f, 0.955f),
            new Vector4(1.45f, 0.875f, 0.26f, 0.93f), new Vector4(1.75f, 0.845f, 0.30f, 0.86f),
            new Vector4(1.90f, 0.80f, 0.33f, 0.79f), new Vector4(1.95f, 0.68f, 0.38f, 0.70f),
        },
        Cabin = new CabinSpec
        {
            B0 = -1.78f, B1 = 0.55f, Bh = 0.845f, T0 = -1.38f, T1 = 0.18f, Th = 0.748f,
            Yb = 1.00f, Yt = 1.505f, R = 0.22f,
            Roof = new[] { 0f, 0.030f, 0.050f, 0.058f }, Scales = new[] { 1f, 0.97f, 0.86f, 0.62f },
        },
        Front = new EndSpec { Z = 1.99f, W = 1.76f, Y = 0.42f, H = 0.30f, D = 0.18f, Gw = 0.88f, Gh = 0.18f, Gy = 0.68f, Bars = 3, Plate = true, Py = 0.44f },
        Rear = new EndSpec { Z = -1.97f, W = 1.74f, Y = 0.42f, H = 0.30f, D = 0.18f, Plate = true, Py = 0.52f },
        Head = new Vector3(0.56f, 0.66f, 1.94f), Brake = new Vector3(0.58f, 0.80f, -1.90f),
        Wp = new[] { new Vector2(-0.785f, 1.20f), new Vector2(0.785f, 1.20f), new Vector2(-0.785f, -1.28f), new Vector2(0.785f, -1.28f) },
        ArchR = 0.43f,
    };

    private static readonly Spec Van = new()
    {
        Hull = new[]
        {
            new Vector4(-2.02f, 0.76f, 0.36f, 0.86f), new Vector4(-1.94f, 0.86f, 0.28f, 1.00f),
            new Vector4(-1.75f, 0.90f, 0.25f, 1.05f), new Vector4(-0.60f, 0.905f, 0.24f, 1.05f),
            new Vector4(0.40f, 0.905f, 0.23f, 1.05f), new Vector4(0.95f, 0.90f, 0.24f, 1.03f),
            new Vector4(1.40f, 0.89f, 0.26f, 1.00f), new Vector4(1.75f, 0.865f, 0.30f, 0.94f),
            new Vector4(1.95f, 0.80f, 0.34f, 0.86f), new Vector4(2.02f, 0.68f, 0.40f, 0.76f),
        },
        Cabin = new CabinSpec
        {
            B0 = -2.00f, B1 = 1.20f, Bh = 0.885f, T0 = -1.98f, T1 = 0.86f, Th = 0.815f,
            Yb = 1.03f, Yt = 1.90f, R = 0.18f, VanGlass = true,
            Roof = new[] { 0f, 0.018f, 0.032f, 0.040f }, Scales = new[] { 1f, 0.99f, 0.95f, 0.75f },
        },
        Front = new EndSpec { Z = 2.06f, W = 1.82f, Y = 0.44f, H = 0.32f, D = 0.20f, Gw = 1.00f, Gh = 0.22f, Gy = 0.72f, Bars = 3, Plate = true, Py = 0.44f },
        Rear = new EndSpec { Z = -2.05f, W = 1.82f, Y = 0.44f, H = 0.32f, D = 0.20f, Plate = true, Py = 0.46f },
        Head = new Vector3(0.66f, 0.78f, 1.98f), Brake = new Vector3(0.74f, 1.15f, -2.00f),
        Wp = new[] { new Vector2(-0.80f, 1.55f), new Vector2(0.80f, 1.55f), new Vector2(-0.80f, -1.60f), new Vector2(0.80f, -1.60f) },
        ArchR = 0.46f,
        Rails = true,
    };

    private static readonly Spec Suv = new()
    {
        Hull = new[]
        {
            new Vector4(-2.02f, 0.74f, 0.36f, 0.86f), new Vector4(-1.94f, 0.86f, 0.28f, 1.00f),
            new Vector4(-1.72f, 0.90f, 0.25f, 1.09f), new Vector4(-1.20f, 0.905f, 0.24f, 1.10f),
            new Vector4(-0.40f, 0.905f, 0.23f, 1.10f), new Vector4(0.35f, 0.90f, 0.23f, 1.09f),
            new Vector4(0.65f, 0.895f, 0.24f, 1.07f), new Vector4(1.10f, 0.89f, 0.26f, 1.03f),
            new Vector4(1.55f, 0.88f, 0.28f, 1.00f), new Vector4(1.86f, 0.85f, 0.32f, 0.94f),
            new Vector4(1.98f, 0.80f, 0.35f, 0.86f), new Vector4(2.02f, 0.68f, 0.40f, 0.76f),
        },
        Cabin = new CabinSpec
        {
            B0 = -1.92f, B1 = 0.62f, Bh = 0.860f, T0 = -1.78f, T1 = 0.25f, Th = 0.780f,
            Yb = 1.10f, Yt = 1.66f, R = 0.20f,
            Roof = new[] { 0f, 0.026f, 0.042f, 0.050f }, Scales = new[] { 1f, 0.98f, 0.90f, 0.66f },
        },
        Front = new EndSpec { Z = 2.07f, W = 1.80f, Y = 0.46f, H = 0.32f, D = 0.20f, Gw = 0.94f, Gh = 0.20f, Gy = 0.76f, Bars = 4, Plate = true, Py = 0.46f },
        Rear = new EndSpec { Z = -2.06f, W = 1.80f, Y = 0.46f, H = 0.32f, D = 0.20f, Plate = true, Py = 0.54f },
        Head = new Vector3(0.60f, 0.80f, 2.00f), Brake = new Vector3(0.62f, 0.88f, -1.99f),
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
    public static ArrayMesh Build(int type, bool withWheels = true)
    {
        var cfg = Types[type];
        var paint = new Geo();
        var glass = new Geo();
        var metal = new Geo();
        var rubber = new Geo();
        var lens = new Geo();
        var tail = new Geo();
        var amber = new Geo();
        var interior = new Geo();
        var shadow = new Geo();
        var plate = new Geo();
        var cb = cfg.Cabin;

        // karoséria: hladký loft s vyšším počtom obvodových bodov
        Hull(paint, cfg.Hull, 48, 0.42f);

        // kabína: sklenený pás + strecha
        var br = MakePlanRing(cb.B0, cb.B1, cb.Bh, cb.R, 12, 5);
        var tr = MakePlanRing(cb.T0, cb.T1, cb.Th, cb.R * 0.85f, 12, 5);
        Band(paint, glass, br, cb.Yb, tr, cb.Yt, cb, cb.Yb + 0.034f);
        RoofCap(paint, tr.Pts, cb.Yt, cb.Roof, cb.Scales);

        // podbehy + kolesá
        foreach (var w in cfg.Wp)
        {
            float sx = Mathf.Sign(w.X);
            // podbeh je až za kolesom, aby ráfik nezmizol za čiernym diskom
            Well(rubber, sx * 0.79f, 0.33f, w.Y, cfg.ArchR + 0.012f);
            // lem blatníka: vymedzí otvor kolesa, bez neho guma splývala s lakom
            ArchLip(paint, w.X + sx * 0.132f, sx, 0.33f, w.Y, cfg.ArchR + 0.026f);
            if (withWheels) Wheel(rubber, metal, new Vector3(w.X, 0.33f, w.Y), 0.33f, 0.30f);
        }

        // nárazníky, mriežka, svetlá, ŠPZ
        EndCap(paint, metal, rubber, lens, tail, amber, plate, cfg.Front, 1, cfg.Head);
        EndCap(paint, metal, rubber, lens, tail, amber, plate, cfg.Rear, -1, cfg.Brake);

        Trim(paint, metal, rubber, amber, cfg);
        Cabin(interior, cfg);
        ContactShadow(shadow, cfg.Rear.Z, cfg.Front.Z, cfg.Front.W * 0.5f);

        return Commit(paint, glass, metal, rubber, lens, tail, amber, interior, shadow, plate);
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
        // celý interiér musí zostať POD strechou, inak čnie nad karosériu
        Vector3 wc = new(-0.34f, cb.Yb + 0.27f, cb.B1 - 0.46f);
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

        // predné sedadlá (sedák + operadlo) a zadná lavica
        for (int sx = -1; sx <= 1; sx += 2)
        {
            float x = sx * inner * 0.26f;
            Box(g, new Vector3(0.40f, 0.11f, 0.50f),
                new Vector3(x, cb.Yb + 0.08f, cb.B0 + 0.62f), seat);
            Box(g, new Vector3(0.40f, 0.34f, 0.12f),
                new Vector3(x, cb.Yb + 0.25f, cb.B0 + 0.34f), seat);
            Box(g, new Vector3(0.16f, 0.08f, 0.08f),
                new Vector3(x, cb.Yb + 0.42f, cb.B0 + 0.35f), trim);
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

    private static ArrayMesh Commit(Geo paint, Geo glass, Geo metal, Geo rubber, Geo lens, Geo tail, Geo amber,
                                    Geo interior, Geo shadow, Geo plate)
    {
        var mesh = new ArrayMesh();
        int surf = 0;
        AppendSurface(mesh, ref surf, paint, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            // kovový lak: nižšia drsnosť + silnejší clearcoat — odlesky na
            // kapote a boku robia auto „mokrým“, nie matným
            Metallic = 0.15f,
            Roughness = 0.32f,
            ClearcoatEnabled = true,
            Clearcoat = 0.65f,
            ClearcoatRoughness = 0.12f,
            // strešná kupola a spodok sú zložené z prstencov s vlastným
            // vinutím; obojstranný lak zaručí, že strecha nezmizne z pohľadu
            // zhora a cez otvor nevidno sedačky
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, glass, new StandardMaterial3D
        {
            // tónované sklo: priesvitné a lesklé — predtým bolo takmer čierne
            // a auto vyzeralo ako krabica s čiernymi dierami
            AlbedoColor = new Color(0.12f, 0.16f, 0.21f, 0.66f),
            Metallic = 0.72f,
            Roughness = 0.06f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, metal, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Metallic = 1.0f,
            Roughness = 0.24f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, rubber, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Metallic = 0.0f,
            Roughness = 0.92f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, lens, new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.97f, 0.86f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.96f, 0.84f),
            EmissionEnergyMultiplier = 0.7f,
            Roughness = 0.12f,
            Metallic = 0.2f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, tail, new StandardMaterial3D
        {
            AlbedoColor = new Color(0.55f, 0.05f, 0.04f),
            EmissionEnabled = true,
            Emission = new Color(0.85f, 0.06f, 0.03f),
            EmissionEnergyMultiplier = 0.45f,
            Roughness = 0.18f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
        AppendSurface(mesh, ref surf, amber, new StandardMaterial3D
        {
            AlbedoColor = new Color(0.85f, 0.42f, 0.05f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.50f, 0.08f),
            EmissionEnergyMultiplier = 0.35f,
            Roughness = 0.20f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        });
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
        return mesh;
    }

    /// <summary>Lem blatníka: plochý polkruhový prstenec nad kolesom.</summary>
    private static void ArchLip(Geo g, float x, float side, float cy, float cz, float r)
    {
        int seg = 20;
        float ro = r + 0.040f, ri = r - 0.006f;
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Pi * i / seg, a1 = Mathf.Pi * (i + 1) / seg;
            Vector3 o0 = new(x, cy + Mathf.Sin(a0) * ro, cz + Mathf.Cos(a0) * ro);
            Vector3 o1 = new(x, cy + Mathf.Sin(a1) * ro, cz + Mathf.Cos(a1) * ro);
            Vector3 i0 = new(x, cy + Mathf.Sin(a0) * ri, cz + Mathf.Cos(a0) * ri);
            Vector3 i1 = new(x, cy + Mathf.Sin(a1) * ri, cz + Mathf.Cos(a1) * ri);
            g.QuadN(o0, o1, i1, i0, new Vector3(side, 0, 0), Tone(TonePaint));
        }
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

    // ---------- LOFT KAROSÉRIE ----------
    private static void Hull(Geo g, Vector4[] stations, int n, float pw)
    {
        int ns = stations.Length;
        var pos = new Vector3[ns * n];
        var col = new Color[ns * n];
        for (int s = 0; s < ns; s++)
        {
            float z = stations[s].X, hw = stations[s].Y, yb = stations[s].Z, yt = stations[s].W;
            float cy = (yb + yt) * 0.5f, hy = (yt - yb) * 0.5f;
            for (int i = 0; i < n; i++)
            {
                float th = i / (float)n * Mathf.Tau;
                float cx = Mathf.Cos(th), sy = Mathf.Sin(th);
                float x = hw * Mathf.Sign(cx) * Mathf.Pow(Mathf.Abs(cx), pw);
                float y = cy + hy * Mathf.Sign(sy) * Mathf.Pow(Mathf.Abs(sy), pw);
                pos[s * n + i] = new Vector3(x, y, z);
                col[s * n + i] = (y - yb) < (yt - yb) * 0.10f ? Tone(ToneMid) : Tone(TonePaint);
            }
        }
        var nrm = new Vector3[ns * n];
        for (int s = 0; s < ns - 1; s++)
            for (int i = 0; i < n; i++)
            {
                int i2 = (i + 1) % n;
                int a = s * n + i, b = s * n + i2, c = (s + 1) * n + i2, d = (s + 1) * n + i;
                Vector3 fn = (pos[b] - pos[a]).Cross(pos[c] - pos[a]);
                nrm[a] += fn; nrm[b] += fn; nrm[c] += fn; nrm[d] += fn;
            }
        for (int k = 0; k < nrm.Length; k++)
            nrm[k] = nrm[k].LengthSquared() > 1e-12f ? nrm[k].Normalized() : Vector3.Up;
        for (int s = 0; s < ns - 1; s++)
            for (int i = 0; i < n; i++)
            {
                int i2 = (i + 1) % n;
                int a = s * n + i, b = s * n + i2, c = (s + 1) * n + i2, d = (s + 1) * n + i;
                // poradie b/c: Godot front-face je v tomto loftu opačne, inak
                // sa celý bok karosérie odreže a cez auto vidno dovnútra
                g.TriN(pos[a], pos[c], pos[b], nrm[a], nrm[c], nrm[b], col[a]);
                g.TriN(pos[a], pos[d], pos[c], nrm[a], nrm[d], nrm[c], col[a]);
            }
        // čelá
        Vector3 c0 = new(0, (stations[0].Z + stations[0].W) * 0.5f, stations[0].X);
        for (int i = 0; i < n; i++)
        {
            int i2 = (i + 1) % n;
            g.Tri(c0, pos[i2], pos[i], Tone(TonePaint));
        }
        int last = (ns - 1) * n;
        Vector3 c1 = new(0, (stations[^1].Z + stations[^1].W) * 0.5f, stations[^1].X);
        for (int i = 0; i < n; i++)
        {
            int i2 = (i + 1) % n;
            g.Tri(c1, pos[last + i], pos[last + i2], Tone(TonePaint));
        }
    }

    // ---------- PÔDORYS KABÍNY ----------
    private sealed class PlanRing
    {
        public readonly List<Vector2> Pts = new();
        public int Fr, Right, Rr, Rl, Left, Fl, N, NS, NC;
    }

    private static PlanRing MakePlanRing(float z0, float z1, float hw, float r, int nS, int nC)
    {
        var rr = Mathf.Min(r, Mathf.Min(hw * 0.9f, (z1 - z0) * 0.45f));
        var ring = new PlanRing { NS = nS, NC = nC };
        var pts = ring.Pts;
        for (int i = 0; i < nS; i++) pts.Add(new Vector2(-hw + rr + 2 * (hw - rr) * i / (nS - 1), z1));
        ring.Fr = pts.Count;
        for (int i = 0; i < nC; i++)
        {
            float a = Mathf.Pi / 2 * (1 - (i + 1) / (float)(nC + 1));
            pts.Add(new Vector2(hw - rr + Mathf.Cos(a) * rr, z1 - rr + Mathf.Sin(a) * rr));
        }
        ring.Right = pts.Count;
        for (int i = 0; i < nS; i++) pts.Add(new Vector2(hw, z1 - rr - (z1 - z0 - 2 * rr) * i / (nS - 1)));
        ring.Rr = pts.Count;
        for (int i = 0; i < nC; i++)
        {
            float a = -Mathf.Pi / 2 * (i + 1) / (nC + 1);
            pts.Add(new Vector2(hw - rr + Mathf.Cos(a) * rr, z0 + rr + Mathf.Sin(a) * rr));
        }
        for (int i = 0; i < nS; i++) pts.Add(new Vector2(hw - rr - 2 * (hw - rr) * i / (nS - 1), z0));
        ring.Rl = pts.Count;
        for (int i = 0; i < nC; i++)
        {
            float a = -Mathf.Pi / 2 - Mathf.Pi / 2 * (i + 1) / (nC + 1);
            pts.Add(new Vector2(-hw + rr + Mathf.Cos(a) * rr, z0 + rr + Mathf.Sin(a) * rr));
        }
        ring.Left = pts.Count;
        for (int i = 0; i < nS; i++) pts.Add(new Vector2(-hw, z0 + rr + (z1 - z0 - 2 * rr) * i / (nS - 1)));
        ring.Fl = pts.Count;
        for (int i = 0; i < nC; i++)
        {
            float a = Mathf.Pi - Mathf.Pi / 2 * (i + 1) / (nC + 1);
            pts.Add(new Vector2(-hw + rr + Mathf.Cos(a) * rr, z1 - rr + Mathf.Sin(a) * rr));
        }
        ring.N = pts.Count;
        return ring;
    }

    // ---------- PÁS SKLA MEDZI SPODNÝM A HORNÝM OBRYSOM ----------
    private static void Band(Geo paint, Geo glass, PlanRing bottom, float yb,
                             PlanRing top, float yt, CabinSpec cb, float trimY)
    {
        int n = bottom.Pts.Count;
        float zmin = 1e9f, zmax = -1e9f;
        foreach (var p in bottom.Pts) { if (p.Y < zmin) zmin = p.Y; if (p.Y > zmax) zmax = p.Y; }
        float zc = (zmin + zmax) * 0.5f;
        float f = (trimY - yb) / Mathf.Max(1e-4f, yt - yb);
        for (int i = 0; i < n; i++)
        {
            int i2 = (i + 1) % n;
            Vector2 b0 = bottom.Pts[i], b1 = bottom.Pts[i2], t0 = top.Pts[i], t1 = top.Pts[i2];
            Vector3 a = new(b0.X, yb, b0.Y), b = new(b1.X, yb, b1.Y);
            Vector3 c = new(t1.X, yt, t1.Y), d = new(t0.X, yt, t0.Y);
            float ox = (b0.X + b1.X + t0.X + t1.X) * 0.25f;
            float oz = (b0.Y + b1.Y + t0.Y + t1.Y) * 0.25f - zc;
            Vector3 u = b - a, v = c - a;
            Vector3 nn = u.Cross(v);
            bool flip = (nn.X * ox + nn.Z * oz) < 0;
            Vector3 a2 = a, b2 = b;
            if (f > 0)
            {
                a2 = a.Lerp(d, f); a2.Y = trimY;
                b2 = b.Lerp(c, f); b2.Y = trimY;
                if (flip) paint.Quad(a, a2, b2, b, Tone(ToneDark));
                else paint.Quad(a, b, b2, a2, Tone(ToneDark));
            }
            bool isGlass = !cb.VanGlass || GlassVan(i, bottom);
            // stĺpiky A/B/C majú farbu karosérie — bez nich je celá kabína
            // jeden čierny pás a auto vyzerá ako akvárium
            if (IsPillar(i, bottom)) isGlass = false;
            var dst = isGlass ? glass : paint;
            if (flip) dst.Quad(a2, d, c, b2, GlassCol);
            else dst.Quad(a2, b2, c, d, GlassCol);
        }
    }

    private static bool IsPillar(int i, PlanRing r)
    {
        int n = r.N;
        int[] corners = { r.Fr, r.Right, r.Rr, r.Rl, r.Left, r.Fl };
        foreach (int c in corners)
        {
            int d = Mathf.Abs(i - c);
            d = Mathf.Min(d, n - d);
            if (d <= 1) return true;
        }
        // B-stĺpik v strede rovnej bočnice
        int bR = (r.Right + r.Rr) / 2;
        int bL = (r.Rl + r.Left) / 2;
        int dR = Mathf.Abs(i - bR), dL = Mathf.Abs(i - bL);
        dR = Mathf.Min(dR, n - dR);
        dL = Mathf.Min(dL, n - dL);
        return dR <= 1 || dL <= 1;
    }

    private static bool GlassVan(int i, PlanRing r)
    {
        if (i >= r.Right && i < r.Rr) return (i - r.Right) < 2;
        if (i >= r.Left) return (r.N - i) <= 2;
        return true;
    }

    // ---------- STREŠNÁ KUPOLA ----------
    private static void RoofCap(Geo g, List<Vector2> top, float yt, float[] roof, float[] scales)
    {
        int n = top.Count;
        float cx = 0, cz = 0;
        foreach (var p in top) { cx += p.X / n; cz += p.Y / n; }
        var heights = new float[roof.Length];
        for (int i = 0; i < roof.Length; i++) heights[i] = yt + roof[i];
        var pos = new List<Vector3>();
        var ringStart = new int[scales.Length];
        for (int r = 0; r < scales.Length; r++)
        {
            ringStart[r] = pos.Count;
            foreach (var p in top)
                pos.Add(new Vector3(cx + (p.X - cx) * scales[r], heights[r], cz + (p.Y - cz) * scales[r]));
        }
        int ctr = pos.Count;
        pos.Add(new Vector3(cx, heights[^1], cz));
        var nrm = new Vector3[pos.Count];
        void Acc(int a, int b, int c)
        {
            Vector3 fn = (pos[b] - pos[a]).Cross(pos[c] - pos[a]);
            nrm[a] += fn; nrm[b] += fn; nrm[c] += fn;
        }
        for (int r = 0; r < scales.Length - 1; r++)
            for (int i = 0; i < n; i++)
            {
                int i2 = (i + 1) % n;
                int a = ringStart[r] + i, b = ringStart[r] + i2, c = ringStart[r + 1] + i2, d = ringStart[r + 1] + i;
                Acc(a, d, c); Acc(a, c, b);
            }
        for (int i = 0; i < n; i++) Acc(ctr, ringStart[^1] + i, ringStart[^1] + (i + 1) % n);
        for (int k = 0; k < nrm.Length; k++)
            nrm[k] = nrm[k].LengthSquared() > 1e-12f ? nrm[k].Normalized() : Vector3.Up;
        for (int r = 0; r < scales.Length - 1; r++)
            for (int i = 0; i < n; i++)
            {
                int i2 = (i + 1) % n;
                int a = ringStart[r] + i, b = ringStart[r] + i2, c = ringStart[r + 1] + i2, d = ringStart[r + 1] + i;
                g.TriN(pos[a], pos[d], pos[c], nrm[a], nrm[d], nrm[c], Tone(TonePaint));
                g.TriN(pos[a], pos[c], pos[b], nrm[a], nrm[c], nrm[b], Tone(TonePaint));
            }
        for (int i = 0; i < n; i++)
        {
            int a = ctr, b = ringStart[^1] + i, c = ringStart[^1] + (i + 1) % n;
            g.TriN(pos[a], pos[b], pos[c], nrm[a], nrm[b], nrm[c], Tone(TonePaint));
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

    // ---------- NÁRAZNÍK, MRIEŽKA, SVETLÁ, ŠPZ ----------
    private static void EndCap(Geo paint, Geo metal, Geo rubber, Geo lens, Geo tail, Geo amber, Geo plate, EndSpec o, int dir, Vector3 L)
    {
        float zc = o.Z - dir * o.D * 0.5f;
        Box(paint, new Vector3(o.W, o.H, o.D), new Vector3(0, o.Y, zc), Tone(TonePaint));
        Box(rubber, new Vector3(o.W * 0.97f, o.H * 0.46f, o.D * 0.97f),
            new Vector3(0, o.Y - o.H * 0.55f, zc + dir * 0.004f), Tone(ToneMid));
        if (o.Gw > 0)
        {
            float gz = o.Z - dir * 0.055f;
            Box(rubber, new Vector3(o.Gw, o.Gh, 0.06f), new Vector3(0, o.Gy, gz), Tone(ToneDark));
            int bars = o.Bars > 0 ? o.Bars : 3;
            for (int i = 0; i < bars; i++)
            {
                float y = o.Gy - o.Gh * 0.34f + i * (o.Gh * 0.68f / Mathf.Max(1, bars - 1));
                Box(metal, new Vector3(o.Gw - 0.10f, 0.014f, 0.024f), new Vector3(0, y, gz + dir * 0.034f), Tone(ToneChr));
            }
        }
        // svetlá: menšie a vsadené — veľké obdĺžniky robili zo zadku auta
        // detskú hračku. Kryt zostáva, ale je užší a nižší.
        for (int sx = -1; sx <= 1; sx += 2)
        {
            Box(metal, new Vector3(0.47f, 0.235f, 0.10f), new Vector3(sx * L.X, L.Y, L.Z - dir * 0.03f), Tone(ToneDark));
            Box(dir > 0 ? lens : tail, new Vector3(0.39f, 0.155f, 0.02f),
                new Vector3(sx * L.X, L.Y, L.Z + dir * 0.03f), Colors.White);
            // vodorovná deliaca lišta v svetle (smerovka vs. brzda)
            Box(rubber, new Vector3(0.39f, 0.012f, 0.024f),
                new Vector3(sx * L.X, L.Y - 0.01f, L.Z + dir * 0.033f), Tone(ToneDark));
        }
        if (o.Plate)
        {
            Box(rubber, new Vector3(0.48f, 0.165f, 0.03f), new Vector3(0, o.Py, o.Z + dir * 0.01f), Tone(ToneDark));
            // ŠPZ: textúrovaná predná stena (EÚ pás + znaky), nie holý plech —
            // zrkadlenie pre zadnú stranu, aby znaky nečítali vopriaky
            float pz = o.Z + dir * 0.027f;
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
            Box(amber, new Vector3(0.17f, 0.075f, 0.02f),
                new Vector3(sx * (o.W * 0.5f - 0.14f), o.Y + o.H * 0.32f, o.Z + dir * 0.012f), Colors.White);
            Box(amber, new Vector3(0.02f, 0.055f, 0.13f),
                new Vector3(sx * (o.W * 0.5f - 0.01f), o.Y + o.H * 0.20f, o.Z - dir * 0.12f), Colors.White);
        }
        // hmlovka v nárazníku s čiernym lôžkom
        for (int sx = -1; sx <= 1; sx += 2)
        {
            Box(rubber, new Vector3(0.20f, 0.085f, 0.02f),
                new Vector3(sx * 0.52f, o.Y - o.H * 0.30f, o.Z + dir * 0.010f), Tone(ToneDark));
            Box(lens, new Vector3(0.16f, 0.055f, 0.015f),
                new Vector3(sx * 0.52f, o.Y - o.H * 0.30f, o.Z + dir * 0.022f), Colors.White);
        }
    }

    // ---------- DROBNÉ DIELY KAROSÉRIE ----------
    private static void Trim(Geo paint, Geo metal, Geo rubber, Geo amber, Spec cfg)
    {
        var cb = cfg.Cabin;

        // zrkadlá: nožička + kryt
        for (int sx = -1; sx <= 1; sx += 2)
        {
            Box(paint, new Vector3(0.14f, 0.05f, 0.06f),
                new Vector3(sx * (cb.Th + 0.06f), cb.Yb + 0.055f, cb.B1 - 0.10f), Tone(TonePaint));
            Box(paint, new Vector3(0.16f, 0.11f, 0.13f),
                new Vector3(sx * (cb.Th + 0.16f), cb.Yb + 0.09f, cb.B1 - 0.10f), Tone(TonePaint));
            Box(paint, new Vector3(0.12f, 0.08f, 0.02f),
                new Vector3(sx * (cb.Th + 0.16f), cb.Yb + 0.09f, cb.B1 - 0.035f), Tone(ToneDark));
        }

        // kľučky dverí + bočné lišty
        for (int sx = -1; sx <= 1; sx += 2)
        {
            Box(metal, new Vector3(0.02f, 0.035f, 0.20f),
                new Vector3(sx * (cfg.Front.W * 0.5f + 0.005f), 0.88f, cb.B1 - 0.55f), Tone(ToneChr));
            Box(rubber, new Vector3(0.05f, 0.10f, 1.55f),
                new Vector3(sx * (cfg.Front.W * 0.5f - 0.02f), 0.60f, 0.0f), Tone(ToneDark));
        }

        // stierače na čelnom skle
        for (int i = 0; i < 2; i++)
            Box(rubber, new Vector3(0.44f, 0.014f, 0.025f),
                new Vector3(-0.20f + i * 0.40f, cb.Yb + 0.055f, cb.B1 - 0.02f - i * 0.02f), Tone(ToneDark));

        // anténa na streche
        Box(metal, new Vector3(0.016f, 0.26f, 0.016f),
            new Vector3(-cb.Th * 0.55f, cb.Yt + 0.16f, cb.T0 + 0.28f), Tone(ToneDark));

        // deliace špáry dverí: bez nich je bok jediná hladká plocha
        float sideX = 0f;
        foreach (var s in cfg.Hull) sideX = Mathf.Max(sideX, s.Y);
        sideX += 0.004f;
        float[] seams = { cb.B1, (cb.B1 + cb.B0) * 0.5f, cb.B0 };
        for (int sx = -1; sx <= 1; sx += 2)
            foreach (float sz in seams)
                Box(rubber, new Vector3(0.010f, 0.40f, 0.010f),
                    new Vector3(sx * sideX, 0.70f, sz), Tone(0.08f));

        // strešné lyžiny (dodávka/SUV)
        if (cfg.Rails)
        {
            float len = Mathf.Abs(cb.T1 - cb.T0);
            float zc = (cb.T0 + cb.T1) * 0.5f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                Box(metal, new Vector3(0.032f, 0.030f, len * 0.86f),
                    new Vector3(sx * cb.Th * 0.72f, cb.Yt + 0.030f, zc), Tone(ToneChr));
                Box(rubber, new Vector3(0.024f, 0.045f, 0.040f),
                    new Vector3(sx * cb.Th * 0.72f, cb.Yt + 0.005f, cb.T0 + 0.10f), Tone(ToneDark));
                Box(rubber, new Vector3(0.024f, 0.045f, 0.040f),
                    new Vector3(sx * cb.Th * 0.72f, cb.Yt + 0.005f, cb.T1 - 0.10f), Tone(ToneDark));
            }
        }

        // tretie brzdové svetlo v hrane kufra / dverí batožiny
        Box(amber, new Vector3(0.42f, 0.030f, 0.012f),
            new Vector3(0, cb.Yb + 0.075f, cb.B0 - 0.01f), new Color(0.6f, 0.05f, 0.04f));

        // dvojité výfuky so skrutkovým koncovým nástavcom
        for (int sx = -1; sx <= 1; sx += 2)
        {
            Box(rubber, new Vector3(0.10f, 0.07f, 0.14f),
                new Vector3(sx * 0.52f, 0.31f, cfg.Rear.Z + 0.02f), Tone(0.35f));
            Box(metal, new Vector3(0.085f, 0.060f, 0.055f),
                new Vector3(sx * 0.52f, 0.300f, cfg.Rear.Z + 0.09f), Tone(ToneChr));
        }
        float z0 = cfg.Hull[1].X, z1 = cfg.Hull[^2].X;
        Box(rubber, new Vector3(1.52f, 0.10f, Mathf.Abs(z1 - z0) * 0.88f),
            new Vector3(0, 0.30f, (z0 + z1) * 0.5f), Tone(0.06f));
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
