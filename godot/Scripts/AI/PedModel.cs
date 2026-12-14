using Godot;

namespace Kruhac;

/// <summary>
/// Spoločný model človeka pre chodcov aj Petra. Namiesto krabíc z webového
/// portu: loftovaný trup (širšie ramená, zúžený pás), valcovité končatiny so
/// zápästiami a rukami, elipsoidová hlava s ušami, nosom, očami a vlasmi.
/// Jeden človek = clothes (biela, inštančná farba = tričko) + skin/body
/// (pokožka, rifle, topánky, vlasy). ~700 trojuholníkov.
/// </summary>
public static class PedModel
{
    public static readonly Color Skin = new(0.82f, 0.62f, 0.47f);
    public static readonly Color SkinDark = new(0.72f, 0.53f, 0.39f);
    public static readonly Color Pants = new(0.15f, 0.17f, 0.21f);
    public static readonly Color Shoe = new(0.08f, 0.08f, 0.09f);
    public static readonly Color Hair = new(0.09f, 0.06f, 0.045f);
    public static readonly Color Eye = new(0.14f, 0.13f, 0.14f);

    // rozmery (m): 1,78 m postava, oči 1,65
    public const float ShoulderY = 1.405f;
    public const float ShoulderX = 0.205f;

    /// <summary>Nohy, boky, krk, hlava, vlasy, oči. Bez rúk (tie sú v AddArm).</summary>
    public static void AddBody(Geo g)
    {
        // boky (rifle) — prekrývajú spodok trupu
        g.LoftY(new[]
        {
            (0.86f, 0.150f, 0.100f), (0.94f, 0.163f, 0.107f), (1.02f, 0.158f, 0.104f),
        }, Pants, 14, 0.82f);

        foreach (int s in new[] { -1, 1 })
        {
            float x = s * 0.088f;
            // stehno
            g.Tube(new Vector3(x, 0.90f, 0), new Vector3(s * 0.098f, 0.50f, 0.002f), 0.088f, 0.062f, Pants, 10, caps: false);
            // lýtko
            g.Tube(new Vector3(s * 0.098f, 0.52f, 0.002f), new Vector3(s * 0.102f, 0.10f, 0.012f), 0.066f, 0.044f, Pants, 10, caps: false);
            // topánka: zaoblená, špička dopredu
            g.RoundedBox(new Vector3(s * 0.104f, 0.055f, 0.055f), new Vector3(0.115f, 0.11f, 0.29f), Shoe, 0.34f);
        }

        // krk
        g.Tube(new Vector3(0, 1.40f, 0), new Vector3(0, 1.525f, 0.004f), 0.058f, 0.052f, SkinDark, 10, caps: false);

        // hlava
        var head = new Vector3(0, 1.625f, 0.006f);
        g.Ellipsoid(head, new Vector3(0.088f, 0.115f, 0.096f), Skin, 12, 16, 0.92f, 0.16f);
        // čeľusť
        g.Ellipsoid(new Vector3(0, 1.585f, 0.022f), new Vector3(0.066f, 0.055f, 0.078f), Skin, 8, 12, 0.9f, 0.1f);
        // uši
        foreach (int s in new[] { -1, 1 })
            g.Ellipsoid(new Vector3(s * 0.087f, 1.632f, 0.002f), new Vector3(0.016f, 0.032f, 0.022f), SkinDark, 6, 8, 1f, 0.1f);
        // nos + oči + obočie
        g.Ellipsoid(new Vector3(0, 1.622f, 0.095f), new Vector3(0.017f, 0.026f, 0.020f), Skin, 5, 7, 1f, 0.05f);
        foreach (int s in new[] { -1, 1 })
        {
            g.Ellipsoid(new Vector3(s * 0.034f, 1.648f, 0.084f), new Vector3(0.012f, 0.011f, 0.010f), Eye, 4, 6, 1f, 0f);
            g.Ellipsoid(new Vector3(s * 0.034f, 1.671f, 0.082f), new Vector3(0.021f, 0.005f, 0.008f), Hair, 3, 5, 1f, 0f);
        }

        // vlasy: temeno + zadná časť, mierne vzadu, aby nezakryli tvár
        g.Ellipsoid(new Vector3(0, 1.688f, -0.012f), new Vector3(0.092f, 0.070f, 0.100f), Hair, 9, 14, 0.88f, 0.14f, 0.03f, 1.3f);
        g.Ellipsoid(new Vector3(0, 1.615f, -0.052f), new Vector3(0.086f, 0.075f, 0.060f), Hair, 8, 12, 0.9f, 0.12f);
    }

    /// <summary>Trup (tričko/vesta). Farba = biela, aby ju inštancia mohla zafarbiť.</summary>
    public static void AddTorso(Geo g, Color col)
    {
        g.LoftY(new[]
        {
            (0.98f, 0.152f, 0.101f), (1.06f, 0.150f, 0.099f), (1.16f, 0.164f, 0.108f),
            (1.27f, 0.188f, 0.120f), (1.36f, 0.202f, 0.126f), (1.415f, 0.196f, 0.118f),
            (1.445f, 0.110f, 0.086f),
        }, col, 18, 0.80f);
        // golier
        g.LoftY(new[]
        {
            (1.425f, 0.078f, 0.066f), (1.462f, 0.070f, 0.060f),
        }, new Color(0.92f, 0.92f, 0.92f), 10, 0.9f, caps: false);
    }

    /// <summary>
    /// Jedna ruka. <paramref name="origin"/> = ramenný kĺb, ruka visí dole a
    /// mierne von. Sleeve ide do clothes, predlaktie a dlaň do skin.
    /// </summary>
    public static void AddArm(Geo clothes, Geo skin, Vector3 origin, int side, Color sleeve)
    {
        float sx = side; // −1 = ľavá (v tomto svete −x)
        Vector3 elbow = origin + new Vector3(sx * 0.050f, -0.295f, 0.012f);
        Vector3 wrist = origin + new Vector3(sx * 0.068f, -0.535f, 0.030f);
        // rukáv
        clothes.Tube(origin + new Vector3(sx * 0.006f, 0.010f, 0), elbow, 0.060f, 0.048f, sleeve, 10, caps: false);
        clothes.Tube(elbow, elbow + new Vector3(sx * 0.004f, -0.060f, 0.002f), 0.048f, 0.045f, sleeve, 10, caps: false);
        // predlaktie + dlaň
        skin.Tube(elbow + new Vector3(sx * 0.004f, -0.055f, 0.002f), wrist, 0.044f, 0.033f, Skin, 9, caps: false);
        Vector3 hand = wrist + new Vector3(sx * 0.004f, -0.052f, 0.004f);
        skin.Ellipsoid(hand, new Vector3(0.036f, 0.058f, 0.030f), Skin, 7, 10, 0.95f, 0.15f);
    }

    // ---------- časti animovaného chodca (MultiMesh na časť, pivoty v kĺboch) ----------
    // Biela vertex farba = podklad, ktorý prefarbí inštančná farba (tričko, rifle,
    // pokožka, vlasy). Tmavé časti (oči, topánky) ostanú tmavé pri akejkoľvek
    // inštancii, lebo sa násobia farbou blízko nuly.
    public const float HipY = 0.94f;
    public const float KneeY = 0.51f;
    public const float HipX = 0.095f;

    private static readonly Color White = new(1f, 1f, 1f);

    /// <summary>Boky (rifle) — absolútne Y, statická časť na koreni tela.</summary>
    public static void AddHipsPart(Geo g)
    {
        g.LoftY(new[]
        {
            (0.86f, 0.150f, 0.100f), (0.94f, 0.163f, 0.107f), (1.02f, 0.158f, 0.104f),
        }, White, 14, 0.82f);
    }

    /// <summary>Hlava + krk + tvár. Biela pokožka = inštančná farba, oči tmavé.</summary>
    public static void AddHeadPart(Geo g)
    {
        g.Tube(new Vector3(0, 1.40f, 0), new Vector3(0, 1.525f, 0.004f), 0.058f, 0.052f, SkinDark, 10, caps: false);
        g.Ellipsoid(new Vector3(0, 1.625f, 0.006f), new Vector3(0.088f, 0.115f, 0.096f), White, 12, 16, 0.92f, 0.16f);
        g.Ellipsoid(new Vector3(0, 1.585f, 0.022f), new Vector3(0.066f, 0.055f, 0.078f), White, 8, 12, 0.9f, 0.1f);
        foreach (int s in new[] { -1, 1 })
            g.Ellipsoid(new Vector3(s * 0.087f, 1.632f, 0.002f), new Vector3(0.016f, 0.032f, 0.022f), SkinDark, 6, 8, 1f, 0.1f);
        g.Ellipsoid(new Vector3(0, 1.622f, 0.095f), new Vector3(0.017f, 0.026f, 0.020f), White, 5, 7, 1f, 0.05f);
        foreach (int s in new[] { -1, 1 })
        {
            g.Ellipsoid(new Vector3(s * 0.034f, 1.648f, 0.084f), new Vector3(0.012f, 0.011f, 0.010f), Eye, 4, 6, 1f, 0f);
            g.Ellipsoid(new Vector3(s * 0.034f, 1.671f, 0.082f), new Vector3(0.021f, 0.005f, 0.008f), Eye, 3, 5, 1f, 0f);
        }
    }

    /// <summary>Vlasy — samostatná časť, inštančná farba = farba vlasov.</summary>
    public static void AddHairPart(Geo g)
    {
        g.Ellipsoid(new Vector3(0, 1.688f, -0.012f), new Vector3(0.092f, 0.070f, 0.100f), White, 9, 14, 0.88f, 0.14f, 0.03f, 1.3f);
        g.Ellipsoid(new Vector3(0, 1.615f, -0.052f), new Vector3(0.086f, 0.075f, 0.060f), White, 8, 12, 0.9f, 0.12f);
    }

    /// <summary>Stehno, pivot v kyčli (0,0,0) = (±HipX, HipY) v priestore tela.</summary>
    public static void AddUpperLeg(Geo g, int side)
    {
        g.Tube(new Vector3(0, -0.04f, 0), new Vector3(side * 0.012f, -0.44f, 0.002f), 0.088f, 0.066f, White, 10, caps: false);
    }

    /// <summary>Lýtko + topánka, pivot v kolene = (±0.098, KneeY). Topánka ostáva tmavá.</summary>
    public static void AddLowerLeg(Geo g, int side)
    {
        g.Tube(new Vector3(0, -0.02f, 0), new Vector3(side * 0.004f, -0.41f, 0.010f), 0.066f, 0.044f, White, 10, caps: false);
        g.RoundedBox(new Vector3(side * 0.006f, -0.455f, 0.055f), new Vector3(0.115f, 0.11f, 0.29f), Shoe, 0.34f);
    }

    /// <summary>Nadúdie v rukáve, pivot v ramene = (±ShoulderX, ShoulderY).</summary>
    public static void AddUpperArmPart(Geo g, int side)
    {
        g.Tube(new Vector3(side * 0.006f, 0.008f, 0), new Vector3(side * 0.050f, -0.295f, 0.012f), 0.060f, 0.048f, White, 10, caps: false);
    }

    /// <summary>Predlaktie + dlaň (pokožka), pivot v lakti = rameno + (side·0.050, −0.295, 0.012).</summary>
    public static void AddLowerArmPart(Geo g, int side)
    {
        g.Tube(new Vector3(side * 0.004f, -0.010f, 0.002f), new Vector3(side * 0.068f, -0.245f, 0.018f), 0.044f, 0.033f, White, 9, caps: false);
        g.Ellipsoid(new Vector3(side * 0.072f, -0.297f, 0.022f), new Vector3(0.036f, 0.058f, 0.030f), White, 7, 10, 0.95f, 0.15f);
    }

    /// <summary>Hotová hlava s čiapkou (Peter) — čiapka sedí nad vlasmi.</summary>
    public static void AddCap(Geo g, Color col)
    {
        g.Ellipsoid(new Vector3(0, 1.694f, -0.006f), new Vector3(0.096f, 0.072f, 0.100f), col, 8, 14, 0.9f, 0.12f);
        // šilt
        g.RoundedBox(new Vector3(0, 1.672f, 0.108f), new Vector3(0.150f, 0.020f, 0.105f), col.Darkened(0.12f), 0.3f);
    }
}
