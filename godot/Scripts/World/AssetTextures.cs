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

        // omietka / panel: jemný šum + zvislé fľaky
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = rng.RandfRange(-0.022f, 0.022f);
                n += 0.012f * Mathf.Sin(y * 0.09f + x * 0.013f);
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

        void Window(float cx, float cy, float w, float h, bool mullions, bool blinds)
        {
            int x0 = (int)(cx - w * 0.5f), x1 = (int)(cx + w * 0.5f);
            int y0 = (int)(cy - h * 0.5f), y1 = (int)(cy + h * 0.5f);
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

    public static ImageTexture White()
    {
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgb8);
        img.Fill(Colors.White);
        return ImageTexture.CreateFromImage(img);
    }
}
