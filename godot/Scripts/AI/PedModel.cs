using Godot;

namespace Kruhac;

/// <summary>
/// Spoločný model človeka pre chodcov, Petra aj cutscénové rigy.
/// Model už nie je poskladaný z gúľ a rúr: hlava má viacvrstvový profil
/// (čeľusť, líca, čelo, temeno), prsty na rukách, topánky s podrážkou,
/// jazykom a šnúrkami, oblečenie so švami, golierom, zipsom a vreckami.
/// Diely zostávajú v rovnakých kĺboch ako predtým, takže animácie sedia.
/// </summary>
public static class PedModel
{
    // hodnoty sú lineárne (Godot 3D farby); predtým boli zapísané ako sRGB,
    // takže pokožka a oblečenie v slnku vyzerali vyblednuté/neónové
    public static readonly Color Skin = new(0.52f, 0.31f, 0.18f);
    public static readonly Color SkinDark = new(0.36f, 0.19f, 0.10f);
    public static readonly Color Pants = new(0.030f, 0.040f, 0.062f);
    public static readonly Color Shoe = new(0.016f, 0.016f, 0.019f);
    public static readonly Color Hair = new(0.016f, 0.010f, 0.007f);
    public static readonly Color Eye = new(0.020f, 0.014f, 0.010f);
    private static readonly Color White = new(1f, 1f, 1f);

    // rozmery (m): 1,78 m postava, oči 1,65
    public const float ShoulderY = 1.405f;
    public const float ShoulderX = 0.205f;
    public const float HipY = 0.94f;
    public const float KneeY = 0.51f;
    public const float HipX = 0.095f;

    // ---------- KĹBY (rovnaké pre chodcov aj CharacterRig) ----------
    public static Vector3 Shoulder(int side) => new(side * ShoulderX, ShoulderY, 0f);
    public static Vector3 Hip(int side) => new(side * HipX, HipY, 0f);
    public static Vector3 Knee(int side) => new(side * 0.098f, KneeY, 0f);
    public static Vector3 ElbowOffset(int side) => new(side * 0.050f, -0.295f, 0.012f);
    public static Vector3 KneeOffset(int side) => new(side * 0.003f, KneeY - HipY, 0.002f);
    public static Vector3 WristOffset(int side) => new(side * 0.018f, -0.240f, 0.018f);

    private static Color Scale(Color c, float k)
        => new(Mathf.Clamp(c.R * k, 0f, 1.6f), Mathf.Clamp(c.G * k, 0f, 1.6f), Mathf.Clamp(c.B * k, 0f, 1.6f), c.A);

    private static void Chain(Geo g, Color col, int seg, params (Vector3 P, float R)[] pts)
    {
        for (int i = 0; i < pts.Length - 1; i++)
            g.Tube(pts[i].P, pts[i + 1].P, pts[i].R, pts[i + 1].R, col, seg, caps: false);
    }

    // ---------- CELÉ TELO (Peter, stojaca postava) ----------
    public static void AddBody(Geo g)
    {
        AddHipsGeometry(g, Vector3.Zero, Pants);
        for (int s = -1; s <= 1; s += 2)
        {
            AddUpperLegGeometry(g, Hip(s), s, Pants);
            AddLowerLegGeometry(g, Knee(s), s, Pants, Shoe);
        }
        AddHeadGeometry(g, Vector3.Zero, Skin, false);
        AddHairGeometry(g, Vector3.Zero, Hair, false, default, true);
    }

    /// <summary>Trup (tričko/mikina/vesta). Všetky detaily sú odtieňom základnej farby,
    /// takže pri bielej pre chodcov ich prefarbí inštančná farba.</summary>
    public static void AddTorso(Geo g, Color col)
        => AddTorsoGeometry(g, new Vector3(0f, 0.95f, 0f), col, true);

    /// <summary>Trup v lokálnych súradniciach kĺbu v páse (CharacterRig má pivot 0,95 m).</summary>
    public static void AddTorsoGeometry(Geo g, Vector3 o, Color col, bool jacket)
    {
        float X(float x) => o.X + x;
        float Y(float y) => o.Y + y;
        float Z(float z) => o.Z + z;
        var rings = new (float Y, float Rx, float Rz, float Cx, float Cz)[]
        {
            (Y(0.022f), 0.143f, 0.092f, o.X, o.Z),
            (Y(0.038f), 0.151f, 0.099f, o.X, o.Z),
            (Y(0.095f), 0.146f, 0.096f, o.X, o.Z),
            (Y(0.175f), 0.158f, 0.103f, o.X, o.Z),
            (Y(0.270f), 0.181f, 0.114f, o.X, o.Z + 0.004f),
            (Y(0.355f), 0.198f, 0.123f, o.X, o.Z + 0.006f),
            (Y(0.415f), 0.205f, 0.124f, o.X, o.Z + 0.003f),
            (Y(0.448f), 0.188f, 0.111f, o.X, o.Z),
            (Y(0.472f), 0.136f, 0.090f, o.X, o.Z),
            (Y(0.486f), 0.089f, 0.073f, o.X, o.Z),
            (Y(0.497f), 0.073f, 0.063f, o.X, o.Z),
        };
        g.LoftYProfile(rings, col, 20, 0.82f);

        // spodný lem a golier — ohraničujú siluetu odevu
        g.LoftYProfile(new[]
        {
            (Y(0.014f), 0.151f, 0.099f, o.X, o.Z + 0.001f),
            (Y(0.028f), 0.161f, 0.106f, o.X, o.Z + 0.001f),
            (Y(0.052f), 0.160f, 0.105f, o.X, o.Z + 0.001f),
        }, Scale(col, jacket ? 0.82f : 0.95f), 20, 0.82f, caps: false);
        g.LoftYProfile(new[]
        {
            (Y(0.463f), 0.099f, 0.079f, o.X, o.Z + 0.004f),
            (Y(0.486f), 0.080f, 0.068f, o.X, o.Z + 0.004f),
            (Y(0.505f), 0.075f, 0.064f, o.X, o.Z + 0.003f),
        }, Scale(col, 0.88f), 16, 0.9f, caps: false);

        // zips / gombíky vpredu
        var dark = Scale(col, 0.58f);
        g.Tube(new Vector3(X(0f), Y(0.055f), Z(0.102f)), new Vector3(X(0f), Y(0.200f), Z(0.113f)), 0.006f, 0.006f, dark, 6, caps: false);
        g.Tube(new Vector3(X(0f), Y(0.200f), Z(0.113f)), new Vector3(X(0f), Y(0.335f), Z(0.126f)), 0.006f, 0.006f, dark, 6, caps: false);
        g.Tube(new Vector3(X(0f), Y(0.335f), Z(0.126f)), new Vector3(X(0f), Y(0.452f), Z(0.118f)), 0.006f, 0.005f, dark, 6, caps: false);

        if (jacket)
        {
            // vrecká na bruchu (šikmé, aby neboli dva rovnaké obdĺžniky)
            for (int s = -1; s <= 1; s += 2)
            {
                g.Tube(new Vector3(X(s * 0.050f), Y(0.112f), Z(0.108f)), new Vector3(X(s * 0.118f), Y(0.145f), Z(0.102f)),
                    0.009f, 0.009f, Scale(col, 0.74f), 6, caps: true);
                g.Tube(new Vector3(X(s * 0.050f), Y(0.094f), Z(0.110f)), new Vector3(X(s * 0.118f), Y(0.127f), Z(0.103f)),
                    0.009f, 0.009f, Scale(col, 0.74f), 6, caps: true);
            }
            // šnúrky kapucne
            for (int s = -1; s <= 1; s += 2)
                Chain(g, Scale(col, 0.93f), 6,
                    (new Vector3(X(s * 0.026f), Y(0.468f), Z(0.078f)), 0.006f),
                    (new Vector3(X(s * 0.032f), Y(0.410f), Z(0.126f)), 0.0055f),
                    (new Vector3(X(s * 0.030f), Y(0.365f), Z(0.130f)), 0.005f));
            // šev cez ramená
            g.Tube(new Vector3(X(-0.196f), Y(0.425f), Z(0.010f)), new Vector3(X(-0.10f), Y(0.478f), Z(0.020f)),
                0.006f, 0.006f, Scale(col, 0.72f), 6, caps: false);
            g.Tube(new Vector3(X(0.196f), Y(0.425f), Z(0.010f)), new Vector3(X(0.10f), Y(0.478f), Z(0.020f)),
                0.006f, 0.006f, Scale(col, 0.72f), 6, caps: false);
        }
    }

    // ---------- BOKY (rifle) ----------
    public static void AddHipsPart(Geo g) => AddHipsGeometry(g, Vector3.Zero, White);

    public static void AddHipsGeometry(Geo g, Vector3 o, Color col)
    {
        g.LoftYProfile(new[]
        {
            (o.Y + 0.835f, 0.148f, 0.100f, o.X, o.Z),
            (o.Y + 0.875f, 0.158f, 0.106f, o.X, o.Z),
            (o.Y + 0.940f, 0.163f, 0.108f, o.X, o.Z - 0.002f),
            (o.Y + 0.995f, 0.157f, 0.104f, o.X, o.Z - 0.001f),
            (o.Y + 1.030f, 0.150f, 0.100f, o.X, o.Z),
        }, col, 18, 0.84f);
        // opasok + pracka
        g.LoftYProfile(new[]
        {
            (o.Y + 0.997f, 0.160f, 0.107f, o.X, o.Z),
            (o.Y + 1.012f, 0.161f, 0.108f, o.X, o.Z),
            (o.Y + 1.028f, 0.157f, 0.105f, o.X, o.Z),
        }, Scale(col, 0.42f), 18, 0.84f, caps: false);
        g.RoundedBox(new Vector3(o.X, o.Y + 1.012f, o.Z + 0.109f), new Vector3(0.050f, 0.034f, 0.014f),
            new Color(0.72f, 0.68f, 0.50f), 0.30f);
    }

    // ---------- HLAVA + KRK ----------
    public static void AddHeadPart(Geo g) => AddHeadGeometry(g, Vector3.Zero, White, false);

    /// <summary>Hlava s krkom. Súradnice sú absolútne (stred hlavy 1,625 m); pre rig
    /// sa posunie o <paramref name="o"/> = (0, −1,45, 0).</summary>
    public static void AddHeadGeometry(Geo g, Vector3 o, Color skin, bool cap)
    {
        // krk ako lievik medzi ramenami a lebkou
        g.LoftYProfile(new[]
        {
            (o.Y + 1.392f, 0.066f, 0.060f, o.X, o.Z + 0.002f),
            (o.Y + 1.440f, 0.058f, 0.055f, o.X, o.Z + 0.003f),
            (o.Y + 1.505f, 0.053f, 0.052f, o.X, o.Z + 0.005f),
            (o.Y + 1.540f, 0.057f, 0.056f, o.X, o.Z + 0.007f),
        }, Scale(skin, 0.86f), 14, 0.95f);
        // hrtanový hrbol
        g.Ellipsoid(new Vector3(o.X, o.Y + 1.478f, o.Z + 0.057f), new Vector3(0.017f, 0.022f, 0.012f),
            Scale(skin, 0.9f), 6, 8, 1f, 0.08f);

        // lebka: brada → sánka → líca → oči → čelo → temeno
        g.LoftYProfile(new[]
        {
            (o.Y + 1.505f, 0.040f, 0.046f, o.X, o.Z + 0.026f),
            (o.Y + 1.525f, 0.058f, 0.066f, o.X, o.Z + 0.024f),
            (o.Y + 1.552f, 0.071f, 0.083f, o.X, o.Z + 0.018f),
            (o.Y + 1.586f, 0.081f, 0.092f, o.X, o.Z + 0.010f),
            (o.Y + 1.622f, 0.087f, 0.097f, o.X, o.Z + 0.005f),
            (o.Y + 1.660f, 0.087f, 0.096f, o.X, o.Z + 0.001f),
            (o.Y + 1.700f, 0.083f, 0.090f, o.X, o.Z - 0.004f),
            (o.Y + 1.729f, 0.070f, 0.077f, o.X, o.Z - 0.007f),
            (o.Y + 1.745f, 0.044f, 0.049f, o.X, o.Z - 0.009f),
        }, skin, 24, 0.92f);

        // Tvár drží hlavne profil lebky. Prerastené lícnice a čeľusť boli takmer
        // koplanárne s profilom a pri pohľade zblízka sa hádali v hĺbke (bodkovanie).
        foreach (int s in new[] { -1, 1 })
        {
            // ucho + boltec — zvonka preč, aby nekolidovalo s lebkou
            g.Ellipsoid(new Vector3(o.X + s * 0.092f, o.Y + 1.632f, o.Z + 0.002f), new Vector3(0.016f, 0.033f, 0.021f),
                Scale(skin, 0.94f), 8, 10, 1f, 0.10f);
            g.Torus(new Vector3(o.X + s * 0.103f, o.Y + 1.635f, o.Z + 0.001f), new Vector3(s, 0f, 0f),
                0.022f, 0.0055f, Scale(skin, 1.02f), 12, 6, 0.4f, 4.9f, Vector3.Up);
            g.Ellipsoid(new Vector3(o.X + s * 0.101f, o.Y + 1.632f, o.Z + 0.003f), new Vector3(0.007f, 0.018f, 0.010f),
                Scale(skin, 0.68f), 6, 8, 0.95f, 0f);
            // očné okolie + oči (tmavá dúhovka, malý odlesk) — jasne pred tvárou
            g.Ellipsoid(new Vector3(o.X + s * 0.035f, o.Y + 1.648f, o.Z + 0.091f), new Vector3(0.022f, 0.016f, 0.011f),
                Scale(skin, 0.72f), 8, 10, 0.95f, 0.04f);
            g.Ellipsoid(new Vector3(o.X + s * 0.034f, o.Y + 1.648f, o.Z + 0.099f), new Vector3(0.0125f, 0.0085f, 0.0065f),
                Eye, 7, 10, 1f, 0f);
            g.Ellipsoid(new Vector3(o.X + s * 0.030f, o.Y + 1.651f, o.Z + 0.104f), new Vector3(0.0030f, 0.0030f, 0.0020f),
                new Color(2.6f, 2.5f, 2.3f), 5, 6, 1f, 0f);
        }

        // nos: koreň, chrbát, hrot a krídelká
        g.Tube(new Vector3(o.X, o.Y + 1.655f, o.Z + 0.094f), new Vector3(o.X, o.Y + 1.620f, o.Z + 0.110f),
            0.011f, 0.014f, skin, 8, caps: false);
        g.Ellipsoid(new Vector3(o.X, o.Y + 1.610f, o.Z + 0.113f), new Vector3(0.017f, 0.014f, 0.017f),
            Scale(skin, 1.03f), 8, 10, 1f, 0.06f);
        foreach (int s in new[] { -1, 1 })
            g.Ellipsoid(new Vector3(o.X + s * 0.013f, o.Y + 1.602f, o.Z + 0.105f), new Vector3(0.009f, 0.007f, 0.009f),
                Scale(skin, 0.92f), 6, 8, 1f, 0f);

        // pery a ústa
        g.Ellipsoid(new Vector3(o.X, o.Y + 1.574f, o.Z + 0.094f), new Vector3(0.026f, 0.007f, 0.011f),
            Scale(skin, 0.78f), 7, 10, 1f, 0.04f);
        g.Ellipsoid(new Vector3(o.X, o.Y + 1.563f, o.Z + 0.092f), new Vector3(0.022f, 0.006f, 0.010f),
            Scale(skin, 0.84f), 7, 10, 1f, 0.04f);
        g.Tube(new Vector3(o.X - 0.023f, o.Y + 1.568f, o.Z + 0.099f), new Vector3(o.X, o.Y + 1.566f, o.Z + 0.104f),
            0.0022f, 0.0026f, Scale(skin, 0.48f), 5, caps: false);
        g.Tube(new Vector3(o.X, o.Y + 1.566f, o.Z + 0.104f), new Vector3(o.X + 0.023f, o.Y + 1.568f, o.Z + 0.098f),
            0.0026f, 0.0022f, Scale(skin, 0.48f), 5, caps: false);
    }

    // ---------- VLASY, OBOČIE, ČIAPKA ----------
    public static void AddHairPart(Geo g) => AddHairGeometry(g, Vector3.Zero, White, false, default, true);

    public static void AddHairGeometry(Geo g, Vector3 o, Color hair, bool cap, Color capCol, bool brows)
    {
        Vector3 H(float x, float y, float z) => new(o.X + x, o.Y + 1.625f + y, o.Z + 0.006f + z);

        if (brows)
        {
            foreach (int s in new[] { -1, 1 })
                g.Tube(H(s * 0.015f, 0.046f, 0.079f), H(s * 0.040f, 0.050f, 0.076f), 0.0052f, 0.0048f, hair, 6, caps: true);
        }

        if (cap) { AddCapGeometry(g, o, capCol); return; }

        // temeno a zadná časť účesu
        g.Ellipsoid(H(0f, 0.064f, -0.017f), new Vector3(0.095f, 0.064f, 0.102f), hair, 12, 18, 0.9f, 0.14f, 0.025f, 1.3f);
        g.Ellipsoid(H(0f, -0.004f, -0.052f), new Vector3(0.088f, 0.086f, 0.065f), hair, 10, 14, 0.92f, 0.12f, 0.02f, 2.1f);
        foreach (int s in new[] { -1, 1 })
        {
            g.Ellipsoid(H(s * 0.077f, 0.025f, -0.012f), new Vector3(0.026f, 0.070f, 0.078f), hair, 9, 12, 0.93f, 0.12f);
            g.Ellipsoid(H(s * 0.081f, -0.012f, 0.030f), new Vector3(0.014f, 0.040f, 0.020f), hair, 7, 10, 1f, 0.1f);
        }
        // ofina: sedem prameňov, stredné dlhšie, krajné kratšie
        for (int k = -3; k <= 3; k++)
        {
            float x = k * 0.022f;
            float len = 0.024f + (Mathf.Abs(k) < 2 ? 0.010f : 0f);
            g.Ellipsoid(H(x, 0.069f - Mathf.Abs(k) * 0.002f, 0.068f - Mathf.Abs(k) * 0.008f),
                new Vector3(0.021f, len, 0.030f), Scale(hair, 0.94f + 0.05f * (k & 1)), 7, 10, 0.95f, 0.12f, 0.03f, k * 0.9f);
        }
        // jazvy vlasov pri krku
        for (int k = -2; k <= 2; k++)
            g.Ellipsoid(H(k * 0.028f, -0.070f, -0.038f + Mathf.Abs(k) * 0.008f), new Vector3(0.020f, 0.040f, 0.026f),
                Scale(hair, 0.92f), 7, 10, 0.95f, 0.10f);
    }

    /// <summary>Hotová čiapka (Peter) — sedí na temene, s gombíkom, švami a šiltom.</summary>
    public static void AddCap(Geo g, Color col) => AddCapGeometry(g, Vector3.Zero, col);

    private static void AddCapGeometry(Geo g, Vector3 o, Color col)
    {
        Vector3 H(float x, float y, float z) => new(o.X + x, o.Y + 1.625f + y, o.Z + 0.006f + z);
        // korunka
        g.Ellipsoid(H(0f, 0.082f, -0.012f), new Vector3(0.100f, 0.062f, 0.104f), col, 12, 18, 0.9f, 0.12f);
        // predný panel + gombík
        g.Ellipsoid(H(0f, 0.090f, 0.046f), new Vector3(0.086f, 0.040f, 0.062f), Scale(col, 1.04f), 9, 14, 0.92f, 0.10f);
        g.Ellipsoid(H(0f, 0.142f, -0.012f), new Vector3(0.014f, 0.009f, 0.014f), Scale(col, 0.82f), 6, 8, 1f, 0f);
        // švy od gombíka k okraju
        for (int k = 0; k < 5; k++)
        {
            float a = Mathf.Lerp(-1.25f, 1.25f, k / 4f);
            Vector3 p0 = H(0f, 0.142f, -0.012f);
            Vector3 p1 = H(Mathf.Sin(a) * 0.090f, 0.092f, -0.012f + Mathf.Cos(a) * 0.090f);
            g.Tube(p0, p1, 0.0032f, 0.003f, Scale(col, 0.76f), 5, caps: false);
        }
        // šilt: zaoblený, vpredu mierne dole
        g.RoundedBox(H(0f, 0.070f, 0.112f), new Vector3(0.166f, 0.016f, 0.112f), Scale(col, 0.93f), 0.34f);
        g.Ellipsoid(H(0f, 0.071f, 0.155f), new Vector3(0.078f, 0.009f, 0.032f), Scale(col, 0.88f), 6, 12, 1f, 0.06f);
    }

    // ---------- NOHY ----------
    public static void AddUpperLeg(Geo g, int side) => AddUpperLeg(g, side, White);
    public static void AddUpperLeg(Geo g, int side, Color pants)
        => AddUpperLegGeometry(g, Hip(side), side, pants);

    /// <summary>Stehno s pivotom v boku. Šírka a hĺbka sa menia po dĺžke (sedací sval,
    /// koleno), aby noha nebola rovná rúra.</summary>
    public static void AddUpperLegGeometry(Geo g, Vector3 o, int side, Color pants)
    {
        g.LoftYProfile(new[]
        {
            (o.Y + 0.040f, 0.080f, 0.088f, o.X - side * 0.006f, o.Z),
            (o.Y - 0.010f, 0.091f, 0.101f, o.X - side * 0.004f, o.Z + 0.002f),
            (o.Y - 0.090f, 0.094f, 0.105f, o.X, o.Z + 0.006f),
            (o.Y - 0.190f, 0.085f, 0.096f, o.X + side * 0.003f, o.Z + 0.003f),
            (o.Y - 0.300f, 0.073f, 0.081f, o.X + side * 0.004f, o.Z),
            (o.Y - 0.390f, 0.063f, 0.070f, o.X + side * 0.003f, o.Z - 0.002f),
            (o.Y - 0.432f, 0.059f, 0.066f, o.X + side * 0.003f, o.Z),
        }, pants, 16, 0.9f);
    }

    public static void AddLowerLeg(Geo g, int side) => AddLowerLeg(g, side, White, Shoe);
    public static void AddLowerLeg(Geo g, int side, Color pants, Color shoe)
        => AddLowerLegGeometry(g, Knee(side), side, pants, shoe);

    /// <summary>Koleno, lýtko, manžeta a topánka s podrážkou, špicou, jazykom a šnúrkami.</summary>
    public static void AddLowerLegGeometry(Geo g, Vector3 o, int side, Color pants, Color shoe)
    {
        // koleno je menšia vnútorná guľa — väčšia by mala rovnaký polomer ako
        // koniec stehna a lýtka a hádzala by sa s nimi v hĺbke
        g.Ellipsoid(new Vector3(o.X, o.Y, o.Z), new Vector3(0.053f, 0.054f, 0.058f), pants, 10, 14, 0.92f, 0.10f);
        g.LoftYProfile(new[]
        {
            (o.Y - 0.010f, 0.058f, 0.064f, o.X, o.Z),
            (o.Y - 0.085f, 0.061f, 0.076f, o.X + side * 0.002f, o.Z - 0.008f),
            (o.Y - 0.170f, 0.056f, 0.068f, o.X + side * 0.002f, o.Z - 0.005f),
            (o.Y - 0.270f, 0.046f, 0.052f, o.X + side * 0.002f, o.Z),
            (o.Y - 0.365f, 0.038f, 0.042f, o.X + side * 0.002f, o.Z + 0.004f),
            (o.Y - 0.400f, 0.035f, 0.038f, o.X + side * 0.002f, o.Z + 0.006f),
        }, pants, 16, 0.92f);
        // manžeta nohavice nad topánkou
        g.LoftYProfile(new[]
        {
            (o.Y - 0.352f, 0.041f, 0.045f, o.X + side * 0.002f, o.Z + 0.004f),
            (o.Y - 0.395f, 0.040f, 0.044f, o.X + side * 0.002f, o.Z + 0.005f),
        }, Scale(pants, 0.82f), 14, 0.92f, caps: false);

        // topánka: päta vzadu, špička vpredu (+Z)
        float fx = o.X + side * 0.002f;
        float fy = o.Y - 0.447f;
        float fz = o.Z + 0.058f;
        var soleCol = Scale(shoe, 0.62f);
        var upperCol = shoe;
        var accentCol = Scale(shoe, 1.32f);
        g.RoundedBox(new Vector3(fx, o.Y - 0.492f, fz), new Vector3(0.114f, 0.036f, 0.300f), soleCol, 0.23f);
        g.RoundedBox(new Vector3(fx, fy, fz - 0.005f), new Vector3(0.104f, 0.084f, 0.268f), upperCol, 0.36f);
        // špica a päta
        g.Ellipsoid(new Vector3(fx, fy - 0.006f, fz + 0.086f), new Vector3(0.052f, 0.043f, 0.062f), accentCol, 9, 14, 0.9f, 0.12f);
        g.Ellipsoid(new Vector3(fx, fy + 0.002f, fz - 0.105f), new Vector3(0.050f, 0.046f, 0.045f), Scale(shoe, 0.9f), 8, 12, 0.92f, 0.1f);
        // jazyk a šnúrky
        g.RoundedBox(new Vector3(fx, o.Y - 0.408f, fz - 0.022f), new Vector3(0.050f, 0.020f, 0.082f), Scale(shoe, 0.82f), 0.32f);
        for (int k = 0; k < 4; k++)
            g.Tube(new Vector3(fx - 0.033f, o.Y - 0.400f + k * 0.002f, fz - 0.056f + k * 0.024f),
                   new Vector3(fx + 0.033f, o.Y - 0.400f + k * 0.002f, fz - 0.056f + k * 0.024f),
                0.0042f, 0.0042f, new Color(0.72f, 0.72f, 0.70f), 5, caps: true);
        // lem okolo členka a bočný pásik
        g.Torus(new Vector3(fx, o.Y - 0.394f, o.Z + 0.004f), Vector3.Up, 0.044f, 0.010f, Scale(shoe, 0.8f), 14, 6);
        foreach (int s in new[] { -1, 1 })
            g.Tube(new Vector3(fx + s * 0.052f, fy - 0.018f, fz - 0.045f),
                   new Vector3(fx + s * 0.052f, fy - 0.024f, fz + 0.060f),
                0.0055f, 0.0055f, accentCol, 5, caps: false);
    }

    // ---------- RUKY ----------
    public static void AddUpperArmPart(Geo g, int side) => AddUpperArmGeometry(g, Vector3.Zero, side, White);
    public static void AddUpperArmPart(Geo g, int side, Color cloth) => AddUpperArmGeometry(g, Vector3.Zero, side, cloth);

    public static void AddUpperArmGeometry(Geo g, Vector3 o, int side, Color cloth)
    {
        Vector3 el = o + ElbowOffset(side);
        // ramenný klb je malá vnútorná guľa; jej stred je nižšie pod začiatkom
        // rukáva, aby neprevýšila otvorený prvý prstenec a nerobila bodkovaný lem
        Vector3 sh = new(o.X + side * 0.002f, o.Y - 0.044f, o.Z);
        g.Ellipsoid(sh, new Vector3(0.044f, 0.040f, 0.050f), cloth, 8, 12, 0.94f, 0.10f);
        // rukáv pozdĺž kosti: tri úseky so zúžením a dvoma záhybmi
        Vector3 a = new(o.X + side * 0.002f, o.Y - 0.004f, o.Z);
        Vector3 b = a + new Vector3(side * 0.018f, -0.110f, 0.004f);
        Vector3 c = a + new Vector3(side * 0.034f, -0.210f, 0.009f);
        Vector3 d = el;
        Chain(g, cloth, 12, (a, 0.064f), (b, 0.060f), (c, 0.055f), (d, 0.050f));
        Vector3 axis = (d - a).Normalized();
        float len = (d - a).Length();
        g.Torus(a + axis * (len * 0.48f), axis, 0.061f, 0.0062f, Scale(cloth, 0.88f), 12, 6);
        g.Torus(a + axis * (len * 0.72f), axis, 0.058f, 0.006f, Scale(cloth, 0.90f), 12, 6);
        // rukávová manžeta tesne nad lakťom — väčší polomer, aby sa nehádzala s rukávom
        g.Torus(d - axis * 0.028f, axis, 0.054f, 0.0075f, Scale(cloth, 0.84f), 14, 6);
    }

    public static void AddLowerArmPart(Geo g, int side) => AddLowerArmGeometry(g, Vector3.Zero, side, White);
    public static void AddLowerArmPart(Geo g, int side, Color skin) => AddLowerArmGeometry(g, Vector3.Zero, side, skin);

    /// <summary>Lakeť, predlaktie, zápästie a dlaň s piatimi prstami. Pivot je v lakti.</summary>
    public static void AddLowerArmGeometry(Geo g, Vector3 o, int side, Color skin)
    {
        Vector3 el = new(o.X, o.Y, o.Z);
        Vector3 wrist = o + WristOffset(side);
        g.Ellipsoid(el + new Vector3(0f, -0.004f, 0f), new Vector3(0.044f, 0.045f, 0.048f), Scale(skin, 0.96f), 10, 14, 0.95f, 0.10f);
        Vector3 mid = el.Lerp(wrist, 0.38f) + new Vector3(side * 0.004f, 0f, 0.004f);
        Vector3 low = el.Lerp(wrist, 0.78f);
        Chain(g, skin, 12, (el + new Vector3(side * 0.004f, -0.016f, 0.002f), 0.041f),
            (mid, 0.046f), (low, 0.036f), (wrist, 0.030f));
        // zápästná kosť
        g.Ellipsoid(wrist + new Vector3(0f, -0.014f, 0.004f), new Vector3(0.032f, 0.030f, 0.030f), skin, 8, 10, 0.96f, 0.08f);

        // dlaň: tenká v X (hrúbka), široká v Z (od palca po malíček)
        Vector3 palm = wrist + new Vector3(side * 0.002f, -0.050f, 0.004f);
        g.RoundedBox(palm, new Vector3(0.036f, 0.092f, 0.076f), skin, 0.34f);
        g.Ellipsoid(palm + new Vector3(0f, 0.012f, 0f), new Vector3(0.020f, 0.048f, 0.038f), skin, 8, 12, 0.95f, 0.08f);

        // štyri prsty (ukazovák → malíček), mierne pokrčené do dlane
        float[] fz = { 0.027f, 0.009f, -0.009f, -0.026f };
        float[] fl = { 0.061f, 0.068f, 0.062f, 0.050f };
        for (int k = 0; k < 4; k++)
        {
            Vector3 p0 = palm + new Vector3(-side * 0.002f, -0.044f, fz[k]);
            Vector3 p1 = p0 + new Vector3(-side * 0.006f, -fl[k] * 0.55f, fz[k] * 0.06f);
            Vector3 p2 = p1 + new Vector3(-side * 0.015f, -fl[k] * 0.45f, 0f);
            g.Ellipsoid(p0 + new Vector3(0f, 0.004f, 0f), new Vector3(0.0115f, 0.013f, 0.0108f), skin, 6, 8, 1f, 0.06f);
            g.Tube(p0, p1, 0.0102f, 0.0092f, skin, 7, caps: false);
            g.Ellipsoid(p1, new Vector3(0.0098f, 0.0098f, 0.0098f), Scale(skin, 0.97f), 6, 8, 1f, 0.06f);
            g.Tube(p1, p2, 0.0092f, 0.0076f, skin, 7, caps: false);
            g.Ellipsoid(p2, new Vector3(0.0080f, 0.0100f, 0.0078f), Scale(skin, 0.97f), 6, 8, 1f, 0.06f);
        }
        // palec — z vnútornej strany dlane, oproti prstom
        Vector3 t0 = palm + new Vector3(-side * 0.004f, -0.004f, 0.038f);
        Vector3 t1 = t0 + new Vector3(-side * 0.011f, -0.038f, 0.020f);
        Vector3 t2 = t1 + new Vector3(-side * 0.009f, -0.030f, -0.004f);
        g.Ellipsoid(t0, new Vector3(0.015f, 0.017f, 0.015f), skin, 7, 9, 1f, 0.08f);
        g.Tube(t0, t1, 0.0135f, 0.0115f, skin, 8, caps: false);
        g.Ellipsoid(t1, new Vector3(0.0118f, 0.0118f, 0.0118f), Scale(skin, 0.97f), 7, 9, 1f, 0.06f);
        g.Tube(t1, t2, 0.0112f, 0.0088f, skin, 8, caps: false);
        g.Ellipsoid(t2, new Vector3(0.0095f, 0.0115f, 0.0090f), Scale(skin, 0.97f), 6, 8, 1f, 0.06f);
    }

    /// <summary>Jedna ruka pre statickú postavu (Peter): rameno → lakeť → dlaň s prstami.</summary>
    public static void AddArm(Geo clothes, Geo skin, Vector3 origin, int side, Color sleeve)
    {
        AddUpperArmGeometry(clothes, origin, side, sleeve);
        AddLowerArmGeometry(skin, origin + ElbowOffset(side), side, Skin);
    }
}
