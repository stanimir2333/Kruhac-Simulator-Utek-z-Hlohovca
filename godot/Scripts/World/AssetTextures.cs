using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>Pomocné načítanie textúr z pôvodných webových assetov + procedurálne fallbacky.</summary>
public static class AssetTextures
{
    public static Image LoadImage(string resPath)
    {
        byte[] bytes = FileAccess.GetFileAsBytes(resPath);
        if (bytes != null && bytes.Length > 0)
        {
            var img = new Image();
            Error err = resPath.EndsWith(".jpg") || resPath.EndsWith(".jpeg")
                ? img.LoadJpgFromBuffer(bytes)
                : img.LoadPngFromBuffer(bytes);
            if (err == Error.Ok) return img;
        }
        // export: súbor je importovaný ako textúra, nie surový
        return GD.Load<Texture2D>(resPath)?.GetImage();
    }

    public static ImageTexture LoadTexture(string resPath)
    {
        var img = LoadImage(resPath);
        return img != null ? ImageTexture.CreateFromImage(img) : null;
    }

    /// <summary>Procedurálna asfaltová textúra s jemným šumom.</summary>
    public static ImageTexture Asphalt(int size = 256, int seed = 7)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = rng.RandfRange(-0.05f, 0.05f);
                float g = 0.24f + n + 0.03f * Mathf.Sin((x + y) * 0.35f);
                img.SetPixel(x, y, new Color(g, g, g * 1.03f));
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Asfalt s čiarami: stredová čiara a krajnice pre hlavnú trasu.</summary>
    public static ImageTexture RouteAsphalt(int w = 256, int h = 512)
    {
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        var rng = new RandomNumberGenerator { Seed = 513 };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float n = rng.RandfRange(-0.04f, 0.04f);
                float g = 0.235f + n;
                var c = new Color(g, g, g * 1.04f);
                float cx = Mathf.Abs(x - w * 0.5f);
                bool dash = (y % 96) < 52;
                if (cx < 2.2f && dash) c = new Color(0.92f, 0.92f, 0.86f);       // stred
                if (x < 3 || x > w - 4) c = new Color(0.85f, 0.85f, 0.82f);       // krajnice
                img.SetPixel(x, y, c);
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    // ---------- FASÁDY ----------
    // Jeden modul = 3x3 m (rovnaké UV ako steny v BuildingBuilder). Okná majú
    // rám, parapet so zvislým tieňom a sklo s odleskom; bez toho boli budovy
    // biele krabice s bodkami.
    private enum FacadeKind { House, Panel, Industrial, Civic }

    private static ImageTexture Facade(int size, Color baseCol, FacadeKind kind, int seed)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        float S = size;

        // omietka / panel: jemný šum + zvislé fľaky + veľkoplošná škvrnitosť
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = rng.RandfRange(-0.028f, 0.028f);
                n += 0.012f * Mathf.Sin(y * 0.09f + x * 0.013f);
                // pomalá škvrnitosť omietky — plochá farba pôsobí ako CRT pozadie
                n += 0.020f * Mathf.Sin(x * 0.021f + seed * 0.7f) * Mathf.Sin(y * 0.017f + seed * 1.3f);
                if (kind == FacadeKind.Industrial)
                    n += 0.03f * Mathf.Sin(x * 0.42f); // vlnitý plech
                img.SetPixel(x, y, new Color(
                    Mathf.Clamp(baseCol.R + n, 0, 1), Mathf.Clamp(baseCol.G + n, 0, 1),
                    Mathf.Clamp(baseCol.B + n, 0, 1)));
            }

        void Rect(int x0, int y0, int x1, int y1, Color c)
        {
            for (int y = Mathf.Max(0, y0); y < Mathf.Min(size, y1); y++)
                for (int x = Mathf.Max(0, x0); x < Mathf.Min(size, x1); x++)
                    img.SetPixel(x, y, c);
        }

        // evidencia okien pre zvetrávanie (steky špiny pod parapetom)
        var wins = new List<(int X0, int X1, int Y1)>();

        void Window(float cx, float cy, float w, float h, bool mullions, bool blinds)
        {
            int x0 = (int)(cx - w * 0.5f), x1 = (int)(cx + w * 0.5f);
            int y0 = (int)(cy - h * 0.5f), y1 = (int)(cy + h * 0.5f);
            wins.Add((x0, x1, y1));
            // rám
            var frame = baseCol.Lightened(0.28f);
            Rect(x0 - 3, y0 - 3, x1 + 3, y1 + 3, frame);
            // sklo: studený gradient + odlesk v ľavom hornom rohu
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    float g = (y - y0) / Mathf.Max(1f, y1 - y0);
                    float gloss = Mathf.Clamp(1f - (Mathf.Abs(x - x0 - (y1 - y) * 0.6f) / (0.35f * w)), 0f, 1f);
                    float v = Mathf.Lerp(0.30f, 0.13f, g) + gloss * 0.10f;
                    var c = new Color(v * 0.72f, v * 0.85f, v);
                    if (blinds && y < y0 + h * 0.35f)
                        c = c.Lerp(new Color(0.55f, 0.52f, 0.46f), 0.55f);
                    img.SetPixel(x, y, c);
                }
            if (mullions)
            {
                Rect((int)cx - 1, y0, (int)cx + 1, y1, frame);
                Rect(x0, (int)(y0 + h * 0.45f) - 1, x1, (int)(y0 + h * 0.45f) + 1, frame);
            }
            // parapet: svetlá doska + tieň pod oknom
            Rect(x0 - 6, y1 + 3, x1 + 6, y1 + 8, baseCol.Lightened(0.42f));
            Rect(x0 - 4, y1 + 8, x1 + 4, y1 + 12, baseCol.Darkened(0.22f));
            // nadokenný preklad
            Rect(x0 - 5, y0 - 8, x1 + 5, y0 - 3, baseCol.Lightened(0.18f));
        }

        switch (kind)
        {
            case FacadeKind.Panel:
                // panelové škáry na hranách modulu (vertikálna + horizontálna)
                Rect(0, 0, 4, size, baseCol.Darkened(0.16f));
                Rect(0, 0, size, 5, baseCol.Darkened(0.16f));
                Rect(4, 0, 7, size, baseCol.Lightened(0.10f));
                Rect(0, 5, size, 8, baseCol.Lightened(0.10f));
                Window(S * 0.52f, S * 0.33f, S * 0.42f, S * 0.38f, true, true);
                break;
            case FacadeKind.House:
                // sokel (kamenný pás pri zemi = spodok textúry)
                Rect(0, (int)(S * 0.90f), size, size, baseCol.Darkened(0.30f));
                Rect(0, (int)(S * 0.895f), size, (int)(S * 0.905f), baseCol.Lightened(0.15f));
                Window(S * 0.27f, S * 0.30f, S * 0.24f, S * 0.30f, true, true);
                Window(S * 0.71f, S * 0.30f, S * 0.24f, S * 0.30f, true, true);
                // rohové tienenie modulu
                Rect(0, 0, 5, size, baseCol.Darkened(0.10f));
                break;
            case FacadeKind.Industrial:
                // pásové okná vysoko nad sebou
                Rect(0, (int)(S * 0.24f), size, (int)(S * 0.30f), new Color(0.12f, 0.16f, 0.19f));
                Rect(0, (int)(S * 0.24f), size, (int)(S * 0.26f), baseCol.Lightened(0.35f));
                for (int x = 0; x < size; x += (int)(S * 0.16f))
                    Rect(x, (int)(S * 0.24f), x + 3, (int)(S * 0.30f), baseCol.Lightened(0.30f));
                Rect(0, (int)(S * 0.86f), size, size, baseCol.Darkened(0.25f));
                Rect(0, 0, 5, size, baseCol.Darkened(0.12f));
                break;
            default: // Civic — vysoké úzke okná, pilastre
                Rect(0, 0, 8, size, baseCol.Lightened(0.16f));
                Rect((int)(S * 0.5f) - 4, 0, (int)(S * 0.5f) + 4, size, baseCol.Lightened(0.16f));
                Rect(size - 8, 0, size, size, baseCol.Lightened(0.16f));
                Window(S * 0.25f, S * 0.38f, S * 0.16f, S * 0.44f, false, false);
                Window(S * 0.75f, S * 0.38f, S * 0.16f, S * 0.44f, false, false);
                break;
        }

        // ---------- zvetrávanie ----------
        // špinavé steky pod oknami (dáždové stekanie z parapetu) + náhodné
        // zvislé pramene špiny — bez nich vyzerá fasáda ako čerstvo natretá
        foreach (var (wx0, wx1, wy1) in wins)
        {
            int cnt = 3 + (wx0 + wy1) % 3;
            for (int s = 0; s < cnt; s++)
            {
                int sx = wx0 + (wx1 - wx0) * (s + 1) / (cnt + 1) + (wy1 * (s + 2) % 5) - 2;
                int len = size / 8 + (wy1 * (s + 3) + wx0) % (size / 6);
                for (int y = wy1 + 10; y < Mathf.Min(size, wy1 + 10 + len); y++)
                {
                    float f = 0.22f * (1f - (y - wy1 - 10) / (float)len);
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int px = Mathf.Clamp(sx + dx, 0, size - 1);
                        var c = img.GetPixel(px, y);
                        img.SetPixel(px, y, new Color(c.R * (1 - f), c.G * (1 - f), c.B * (1 - f)));
                    }
                }
            }
        }
        // dažďové steky z hornej hrany modulu
        for (int k = 0; k < size / 5; k++)
        {
            int sx = (int)(rng.Randf() * size);
            int ys = (int)(rng.Randf() * size * 0.5f);
            int len = (int)(size * (0.08f + rng.Randf() * 0.30f));
            float a = 0.05f + rng.Randf() * 0.10f;
            for (int y = ys; y < Mathf.Min(size, ys + len); y++)
            {
                float f = a * (1f - (y - ys) / (float)len);
                var c = img.GetPixel(sx, y);
                img.SetPixel(sx, y, new Color(c.R * (1 - f), c.G * (1 - f), c.B * (1 - f)));
            }
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Fasáda paneláku: panelové škáry, okenný rám, parapet (modul 3×3 m).</summary>
    public static ImageTexture PanelFacade(int size = 512, Color baseCol = default)
    {
        if (baseCol == default) baseCol = new Color(0.86f, 0.70f, 0.57f);
        return Facade(size, baseCol, FacadeKind.Panel, 11);
    }

    /// <summary>Fasáda rodinného domu: omietka, dve okná s rámom a soklom.</summary>
    public static ImageTexture HouseFacade(int size = 512, Color baseCol = default)
    {
        if (baseCol == default) baseCol = new Color(0.90f, 0.87f, 0.79f);
        return Facade(size, baseCol, FacadeKind.House, 23);
    }

    /// <summary>Priemyselná hala: vlnitý plech + pásové okná.</summary>
    public static ImageTexture IndustrialFacade(int size = 512, Color baseCol = default)
    {
        if (baseCol == default) baseCol = new Color(0.62f, 0.64f, 0.66f);
        return Facade(size, baseCol, FacadeKind.Industrial, 37);
    }

    /// <summary>Občianska budova: pilastre a vysoké úzke okná.</summary>
    public static ImageTexture CivicFacade(int size = 512, Color baseCol = default)
    {
        if (baseCol == default) baseCol = new Color(0.83f, 0.84f, 0.80f);
        return Facade(size, baseCol, FacadeKind.Civic, 53);
    }

    // ---------- EMISIA OKIEN (NOC) ----------
    // Rovnaká mriežka okien ako Facade() — v noci sa rozsvietia teplé okná.
    // Emisná mapa je čierna všade okrem okien, takže stojí 0 draw callov
    // navyše (jeden povrch fasády, len pribudne druhá textúra).
    private static ImageTexture Emission(int size, FacadeKind kind)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        img.Fill(Colors.Black);
        float S = size;

        void LitWindow(float cx, float cy, float w, float h, bool mullions, bool blinds,
                       Color warm, float bright)
        {
            int x0 = (int)(cx - w * 0.5f), x1 = (int)(cx + w * 0.5f);
            int y0 = (int)(cy - h * 0.5f), y1 = (int)(cy + h * 0.5f);
            for (int y = Mathf.Max(0, y0); y < Mathf.Min(size, y1); y++)
                for (int x = Mathf.Max(0, x0); x < Mathf.Min(size, x1); x++)
                {
                    float u = (x - x0) / Mathf.Max(1f, x1 - x0);
                    float v = (y - y0) / Mathf.Max(1f, y1 - y0);
                    // nerovnomerné osvetlenie miestnosti (lampa, záclona, TV)
                    float g = 0.78f + 0.22f * (1f - Mathf.Abs(v - 0.62f) * 1.6f);
                    g *= 0.84f + 0.16f * Mathf.Sin(u * 7.0f + y * 0.11f);
                    if (blinds && v < 0.32f) g *= 0.10f;      // žalúzie hore
                    if (mullions && Mathf.Abs(u - 0.5f) < 0.030f) g *= 0.06f;
                    if (mullions && Mathf.Abs(v - 0.55f) < 0.024f) g *= 0.06f;
                    // jemná tmavá linka pod okenným rámom
                    if (v > 0.94f) g *= 0.55f;
                    img.SetPixel(x, y, new Color(warm.R * g * bright, warm.G * g * bright, warm.B * g * bright));
                }
        }

        var warm = new Color(1.0f, 0.78f, 0.46f);
        var warmWhite = new Color(1.0f, 0.90f, 0.72f);
        var cool = new Color(0.70f, 0.82f, 1.0f);
        switch (kind)
        {
            case FacadeKind.Panel:
                LitWindow(S * 0.52f, S * 0.33f, S * 0.42f, S * 0.38f, true, true, warm, 1.0f);
                break;
            case FacadeKind.House:
                // jedno okno rozsvietené, druhé stlmené (záclona) — domy nežiaria rovnako
                LitWindow(S * 0.27f, S * 0.30f, S * 0.24f, S * 0.30f, true, true, warm, 1.0f);
                LitWindow(S * 0.71f, S * 0.30f, S * 0.24f, S * 0.30f, true, true, warmWhite, 0.55f);
                break;
            case FacadeKind.Industrial:
                // pásové okná: segmenty sa striedajú (niektoré dielne svietia, iné sú tmavé)
                int segW = (int)(S * 0.16f);
                int xa = 0, k = 0;
                while (xa < size)
                {
                    int xb = Mathf.Min(size, xa + segW);
                    int y0 = (int)(S * 0.245f), y1 = (int)(S * 0.295f);
                    float lit = (k % 3 == 0) ? 0.30f : 0.95f;
                    for (int y = y0; y < y1; y++)
                        for (int x = xa + 3; x < xb - 3; x++)
                        {
                            float v = (y - y0) / Mathf.Max(1f, y1 - y0);
                            float g = lit * (0.72f + 0.28f * (1f - Mathf.Abs(v - 0.55f) * 1.8f));
                            var c = (k % 4 == 1) ? cool : warmWhite;
                            img.SetPixel(x, y, new Color(c.R * g, c.G * g, c.B * g));
                        }
                    xa = xb; k++;
                }
                break;
            default: // Civic — vysoké úzke okná, chodba a kancelária
                LitWindow(S * 0.25f, S * 0.38f, S * 0.16f, S * 0.44f, false, false, warmWhite, 0.95f);
                LitWindow(S * 0.75f, S * 0.38f, S * 0.16f, S * 0.44f, false, false, warm, 0.85f);
                break;
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    public static ImageTexture PanelEmission(int size = 512) => Emission(size, FacadeKind.Panel);
    public static ImageTexture HouseEmission(int size = 512) => Emission(size, FacadeKind.House);
    public static ImageTexture IndustrialEmission(int size = 512) => Emission(size, FacadeKind.Industrial);
    public static ImageTexture CivicEmission(int size = 512) => Emission(size, FacadeKind.Civic);

    /// <summary>Hrubosť odvodená zo svetlosti fasády: sklo je tmavé a hladké,
    /// omietka svetlá a matná. Grayscale do všetkých kanálov (Godot číta G).</summary>
    public static ImageTexture RoughnessFromAlbedo(Texture2D tex)
    {
        if (tex == null) return null;
        var img = tex.GetImage();
        if (img == null) return null;
        if (img.IsCompressed()) img.Decompress();
        img.Convert(Image.Format.Rgb8);
        int w = img.GetWidth(), h = img.GetHeight();
        var outImg = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Color c = img.GetPixel(x, y);
                float lum = c.R * 0.299f + c.G * 0.587f + c.B * 0.114f;
                float r = Mathf.Lerp(0.16f, 0.88f, Mathf.Clamp((lum - 0.16f) / 0.34f, 0f, 1f));
                outImg.SetPixel(x, y, new Color(r, r, r));
            }
        outImg.GenerateMipmaps();
        return ImageTexture.CreateFromImage(outImg);
    }

    /// <summary>Kôra stromu: pozdĺžne brázdy, priečne praskliny a zrno.
    /// Sivé odtiene (tint dodá materiál), aby nahrádzala plochú hnedú.</summary>
    public static ImageTexture Bark(int size = 256, int seed = 61)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float fx = x / (float)size * Mathf.Tau;
                float fy = y / (float)size * Mathf.Tau;
                float ridge = Mathf.Abs(Mathf.Sin(fx * 5f + Mathf.Sin(fy * 2f + seed * 0.37f) * 1.1f));
                ridge = Mathf.Pow(ridge, 0.55f);
                float g = 0.56f + 0.44f * ridge;
                g *= 0.84f + 0.20f * Mathf.Sin(fy * 4f + Mathf.Sin(fx * 3f + seed) * 1.4f);
                float crack = Mathf.Pow(Mathf.Abs(Mathf.Sin(fy * 7f + Mathf.Sin(fx * 2f + seed) * 0.8f)), 8f);
                g -= crack * 0.34f;
                g += rng.RandfRange(-0.035f, 0.035f);
                g = Mathf.Clamp(g, 0.12f, 1.0f);
                img.SetPixel(x, y, new Color(g, g * 0.97f, g * 0.92f));
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Strešná krytina: tmavý štrk / plech s jemnými pruhmi.</summary>
    public static ImageTexture RoofTexture(int size = 256, int seed = 71)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = rng.RandfRange(-0.06f, 0.06f) + 0.03f * Mathf.Sin(y * 0.5f);
                // svetlý štrk: farbu strechy doručí vertex tint (sedlová vs plochá)
                float g = Mathf.Clamp(0.86f + n, 0f, 1f);
                img.SetPixel(x, y, new Color(g, g * 0.98f, g * 0.95f));
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Listová textúra: zelený šum s priehľadnými dierami.</summary>
    public static ImageTexture Leaves(int size = 128, Color tint = default)
    {
        if (tint == default) tint = new Color(0.20f, 0.42f, 0.14f);
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        var rng = new RandomNumberGenerator { Seed = 42 };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = rng.Randf();
                var c = tint.Lightened(rng.RandfRange(-0.15f, 0.2f));
                c.A = n > 0.42f ? 1f : 0f;
                img.SetPixel(x, y, c);
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Listový šum (nepriehľadný) — koruny stromov bez neho boli ploché.</summary>
    public static ImageTexture FoliageNoise(int size = 128, int seed = 91)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = 0.80f + rng.RandfRange(-0.22f, 0.18f);
                n *= 0.94f + 0.06f * Mathf.Sin(x * 0.45f) * Mathf.Sin(y * 0.38f);
                img.SetPixel(x, y, new Color(n, n * 1.02f, n * 0.92f));
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>
    /// Normálová mapa odvodená zo svetlosti fasády (Sobel). Okná a škáry tým
    /// dostanú reálny reliéf pri bočnom svetle — bez nej boli steny ploché.
    /// </summary>
    public static ImageTexture NormalFromAlbedo(Texture2D tex, float strength = 1.6f)
    {
        if (tex == null) return null;
        var img = tex.GetImage();
        if (img == null) return null;
        if (img.IsCompressed()) img.Decompress();
        img.Convert(Image.Format.Rgb8);
        int w = img.GetWidth(), h = img.GetHeight();
        var lum = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Color c = img.GetPixel(x, y);
                lum[y * w + x] = c.R * 0.299f + c.G * 0.587f + c.B * 0.114f;
            }
        var outImg = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int xl = (x + w - 1) % w, xr = (x + 1) % w;
                int yu = (y + h - 1) % h, yd = (y + 1) % h;
                float dx = (lum[y * w + xr] - lum[y * w + xl]) * strength;
                float dy = (lum[yd * w + x] - lum[yu * w + x]) * strength;
                var n = new Vector3(-dx, -dy, 1f).Normalized();
                outImg.SetPixel(x, y, new Color(n.X * 0.5f + 0.5f, n.Y * 0.5f + 0.5f, n.Z * 0.5f + 0.5f));
            }
        outImg.GenerateMipmaps();
        return ImageTexture.CreateFromImage(outImg);
    }

    /// <summary>Slovenská značka najvyššej dovolenej rýchlosti (biely podklad,
    /// červený prstenec, „50“ zo siedmich segmentov) — bez textu by tabuľa
    /// vyzerala ako prázdny plech.</summary>
    public static ImageTexture SpeedSign(int size = 128)
    {
        // RGBA: mimo kruhu je priehľadné pozadie, takže dopravná značka je naozaj
        // okrúhla (predtým svietil biely štvorec okolo červeného prstenca).
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        img.Fill(new Color(0.94f, 0.94f, 0.92f, 0f));
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float r = new Vector2(x + 0.5f - c, y + 0.5f - c).Length() / size;
                if (r > 0.468f) img.SetPixel(x, y, new Color(0.10f, 0.10f, 0.10f, 0f));
                else if (r > 0.400f) img.SetPixel(x, y, new Color(0.72f, 0.06f, 0.05f, 1f));
                else if (r > 0.340f) img.SetPixel(x, y, new Color(0.92f, 0.92f, 0.90f, 1f));
                else img.SetPixel(x, y, new Color(0.94f, 0.94f, 0.92f, 1f));
            }

        void Rect(float x0, float y0, float w, float h, Color col)
        {
            int px0 = Mathf.RoundToInt(x0 * size), px1 = Mathf.RoundToInt((x0 + w) * size);
            int py0 = Mathf.RoundToInt(y0 * size), py1 = Mathf.RoundToInt((y0 + h) * size);
            for (int y = Mathf.Max(0, py0); y < Mathf.Min(size, py1); y++)
                for (int x = Mathf.Max(0, px0); x < Mathf.Min(size, px1); x++)
                    img.SetPixel(x, y, col);
        }
        // digit v normovaných súradniciach (0..1), hrúbka 0,055
        void Digit(float ox, char ch)
        {
            float w = 0.20f, h = 0.34f, t = 0.05f, y = 0.36f;
            bool a = ch == '0' || ch == '5', b = ch == '0', cc = ch == '0' || ch == '5',
                 d = ch == '0' || ch == '5', e = ch == '0', f = ch == '0' || ch == '5',
                 g = ch == '5';
            var ink = new Color(0.08f, 0.08f, 0.08f);
            if (a) Rect(ox, y, w, t, ink);
            if (g) Rect(ox, y + h * 0.5f - t * 0.5f, w, t, ink);
            if (d) Rect(ox, y + h - t, w, t, ink);
            if (f) Rect(ox, y, t, h * 0.5f, ink);
            if (e) Rect(ox, y + h * 0.5f, t, h * 0.5f, ink);
            if (b) Rect(ox + w - t, y, t, h * 0.5f, ink);
            if (cc) Rect(ox + w - t, y + h * 0.5f, t, h * 0.5f, ink);
        }
        Digit(0.30f, '5');
        Digit(0.52f, '0');
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>EÚ šPZ: modrý pás s hviezdami, čierny rám a pseudo-znáky.
    /// Generovaná za behu — žiadny externý asset; z diaľky čitateľná ako značka.</summary>
    public static ImageTexture LicensePlate(int w = 256, int h = 128)
    {
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        img.Fill(new Color(0.93f, 0.93f, 0.90f));
        void Rect(int x0, int y0, int x1, int y1, Color c)
        {
            for (int y = Mathf.Max(0, y0); y < Mathf.Min(h, y1); y++)
                for (int x = Mathf.Max(0, x0); x < Mathf.Min(w, x1); x++)
                    img.SetPixel(x, y, c);
        }
        // modrý EU pás vľavo so svetlými bodkami (hviezdy)
        int band = (int)(w * 0.14f);
        Rect(0, 0, band, h, new Color(0.10f, 0.16f, 0.45f));
        for (int i = 0; i < 4; i++)
        {
            int cy = (int)((i + 0.5f) * h / 4f);
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                    if (dx * dx + dy * dy <= 9)
                        img.SetPixel(band / 2 + dx, cy + dy, new Color(0.92f, 0.86f, 0.35f));
        }
        // čierny rám
        var ink = new Color(0.09f, 0.09f, 0.10f);
        Rect(0, 0, w, 4, ink); Rect(0, h - 4, w, h, ink);
        Rect(0, 0, 4, h, ink); Rect(w - 4, 0, w, h, ink);
        Rect(band, 0, band + 3, h, ink);
        // pseudo-znáky: dva bloky (BA 123AB) z čiarkovej „sedemsegmentovky"
        var rng = new RandomNumberGenerator { Seed = 77 };
        for (int g = 0; g < 7; g++)
        {
            if (g == 2) continue; // medzera medzi blokmi
            int gx = band + 12 + g * 26;
            int gy0 = 26, gy1 = h - 26;
            for (int b = 0; b < 3; b++)
                Rect(gx + b * 7 + (int)rng.RandfRange(-1f, 1f), gy0, gx + b * 7 + 4, gy1, ink);
            for (int b = 0; b < 2; b++)
                Rect(gx, gy0 + 12 + b * 22, gx + 18, gy0 + 16 + b * 22, ink);
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Betónová dlažba chodníkov so škárami a jemným zrnom.</summary>
    public static ImageTexture SidewalkTexture(int size = 256, int seed = 31)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        int tiles = 4;
        int ts = size / tiles;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int tx = x / ts, ty = y / ts;
                int lx = x % ts, ly = y % ts;
                bool joint = lx < 3 || ly < 3;
                float tileVar = ((tx * 37 + ty * 17) & 7) / 7f * 0.06f - 0.03f;
                float grain = rng.RandfRange(-0.025f, 0.025f);
                float v = joint ? 0.34f + grain * 0.5f : 0.58f + tileVar + grain;
                img.SetPixel(x, y, new Color(v, v * 0.99f, v * 0.95f));
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Zvetraný betón obrubníkov s drobnými škvrnami.</summary>
    public static ImageTexture CurbTexture(int size = 128, int seed = 43)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float seam = (x % 64) < 2 ? -0.14f : 0f;
                float dirt = (1f - y / (float)size) * -0.07f;
                float v = 0.62f + rng.RandfRange(-0.04f, 0.04f) + seam + dirt;
                img.SetPixel(x, y, new Color(v, v * 0.98f, v * 0.94f));
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Drevené podvaly a drvený štrk pod koľajnicami.</summary>
    public static ImageTexture BallastTexture(int size = 256, int seed = 59)
    {
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        for (int y = 0; y < size; y++)
        {
            bool sleeper = (y % 42) < 11;
            for (int x = 0; x < size; x++)
            {
                if (sleeper && x > 26 && x < size - 26)
                {
                    float w = rng.RandfRange(-0.03f, 0.03f) + 0.02f * Mathf.Sin(y * 0.7f);
                    img.SetPixel(x, y, new Color(0.24f + w, 0.19f + w, 0.14f + w));
                }
                else
                {
                    float g = rng.RandfRange(-0.07f, 0.07f);
                    float v = 0.36f + g;
                    img.SetPixel(x, y, new Color(v * 1.04f, v * 0.98f, v * 0.92f));
                }
            }
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    public static ImageTexture White()
    {
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgb8);
        img.Fill(Colors.White);
        return ImageTexture.CreateFromImage(img);
    }
}
