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

    /// <summary>Fasáda paneláku: okenná mriežka (jeden modul 3x3 m).</summary>
    public static ImageTexture PanelFacade(int size = 256, Color baseCol = default)
    {
        if (baseCol == default) baseCol = new Color(0.84f, 0.68f, 0.55f);
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        img.Fill(baseCol);
        int win = size / 8;
        for (int wy = 0; wy < 2; wy++)
            for (int wx = 0; wx < 2; wx++)
            {
                int ox = size / 4 + wx * size / 2 - win / 2;
                int oy = size / 8 + wy * size / 2;
                for (int y = oy; y < oy + win; y++)
                    for (int x = ox; x < ox + win; x++)
                    {
                        float v = 0.16f + 0.10f * ((x * 7 + y * 13) % 11) / 11f;
                        img.SetPixel(x, y, new Color(v * 0.6f, v * 0.8f, v));
                    }
                // parapet
                for (int x = ox - 2; x < ox + win + 2; x++)
                    img.SetPixel(x, oy + win, baseCol.Darkened(0.18f));
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Fasáda rodinného domu: omietka + menšie okná.</summary>
    public static ImageTexture HouseFacade(int size = 256, Color baseCol = default)
    {
        if (baseCol == default) baseCol = new Color(0.90f, 0.87f, 0.79f);
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        img.Fill(baseCol);
        int win = size / 7;
        for (int wy = 0; wy < 2; wy++)
        {
            int oy = size / 5 + wy * size / 2;
            int ox = size / 3;
            for (int y = oy; y < oy + win; y++)
                for (int x = ox; x < ox + win; x++)
                    img.SetPixel(x, y, new Color(0.18f, 0.24f, 0.30f));
            for (int x = ox - 2; x < ox + win + 2; x++) img.SetPixel(x, oy + win, baseCol.Darkened(0.25f));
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

    public static ImageTexture White()
    {
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgb8);
        img.Fill(Colors.White);
        return ImageTexture.CreateFromImage(img);
    }
}
