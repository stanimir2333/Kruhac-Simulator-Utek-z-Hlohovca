using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>Pomocné načítanie textúr z pôvodných webových assetov + procedurálne fallbacky.</summary>
public static class AssetTextures
{
    // Rýchla práca s pixelmi: zápis do byte[] a jeden Image.CreateFromData
    // namiesto miliónov SetPixel/GetPixel volaní do enginu (tie trvali
    // niekoľko sekúnd pri štarte).
    private static byte B8(float v) => (byte)Mathf.Clamp((int)(v * 255f + 0.5f), 0, 255);

    /// <summary>Spravovaný xorshift RNG — žiadne volania do enginu v pixelových
    /// slučkách (RandomNumberGenerator.RandfRange bol P/Invoke na každý pixel).</summary>
    private struct FastRng
    {
        private uint _s;
        public FastRng(uint seed) { _s = seed == 0 ? 1u : seed; }
        public float Next()
        {
            _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5;
            return (_s & 0xFFFFFFu) / 16777216f;
        }
        public float Range(float a, float b) => a + (b - a) * Next();
    }

    private static ImageTexture Finish(byte[] data, int w, int h, Image.Format fmt = Image.Format.Rgb8)
    {
        var img = Image.CreateFromData(w, h, false, fmt, data);
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    public static Image LoadImage(string resPath)
    {
        byte[] bytes = FileAccess.GetFileAsBytes(resPath);
        if (bytes != null && bytes.Length > 0)
        {
            var img = new Image();
            Error err = resPath.EndsWith(".jpg") || resPath.EndsWith(".jpeg")
                ? img.LoadJpgFromBuffer(bytes)
                : img.LoadPngFromBuffer(bytes);
            if (err == Error.Ok) return WithMipmaps(img);
        }
        // export: súbor je importovaný ako textúra, nie surový
        return WithMipmaps(GD.Load<Texture2D>(resPath)?.GetImage());
    }

    /// <summary>Mipmapy sú kritické pre minifikáciu (tráva, asfalt, fasády v
    /// diaľke bez mipchainu blikali a šumeli). Surové buffer-loadované obrázky
    /// žiadne nemajú, preto ich dopočítame hneď po načítaní.</summary>
    private static Image WithMipmaps(Image img)
    {
        if (img == null) return null;
        if (img.HasMipmaps()) return img;
        if (img.IsCompressed() && img.Decompress() != Error.Ok) return img;
        img.GenerateMipmaps();
        return img;
    }

    public static ImageTexture LoadTexture(string resPath)
    {
        var img = LoadImage(resPath);
        return img != null ? ImageTexture.CreateFromImage(img) : null;
    }

    /// <summary>Procedurálna asfaltová textúra s jemným šumom.</summary>
    public static ImageTexture Asphalt(int size = 256, int seed = 7)
    {
        var px = new byte[size * size * 3];
        var rng = new FastRng((uint)seed);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = rng.Range(-0.05f, 0.05f);
                float g = 0.24f + n + 0.03f * Mathf.Sin((x + y) * 0.35f);
                int i = (y * size + x) * 3;
                px[i] = B8(g); px[i + 1] = B8(g); px[i + 2] = B8(g * 1.03f);
            }
        return Finish(px, size, size);
    }

    // Hladký pseudo-noise (svetová hodnota) pre asfaltové škvrny a praskliny
    private static float HashPx(int x, int y, uint seed)
    {
        uint h = (uint)(x * 374761393 + y * 668265263) ^ (seed * 2246822519u);
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFF) / 65535f;
    }

    private static float NoisePx(float x, float y, uint seed)
    {
        int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
        float fx = x - xi, fy = y - yi;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        float a = HashPx(xi, yi, seed), b = HashPx(xi + 1, yi, seed);
        float c = HashPx(xi, yi + 1, seed), d = HashPx(xi + 1, yi + 1, seed);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    private static float FbmPx(float x, float y, uint seed, int oct = 4)
    {
        float v = 0f, amp = 0.5f, norm = 0f;
        for (int i = 0; i < oct; i++)
        {
            v += NoisePx(x, y, seed + (uint)i * 17u) * amp;
            norm += amp;
            x *= 2.03f; y *= 2.03f; amp *= 0.5f;
        }
        return v / norm;
    }

    /// <summary>Asfalt hlavnej trasy 513 (šírka 7 m, výška 12 m = 1024 px):
    /// viacvrstvový šum, stopy pneumatík v jazdných pruhoch, záplaty, jemné
    /// praskliny, opotrebované prerušované stredové čiary a krajnice.</summary>
    public static ImageTexture RouteAsphalt(int w = 512, int h = 1024)
    {
        var px = new byte[w * h * 3];
        var rng = new FastRng(513u);
        float mPerPx = 7f / w; // šírka vozovky 7 m
        // stopy pneumatík: dva pruhy, v každom dve dráhy kolies
        float[] wheelX = { 0.25f - 0.105f, 0.25f + 0.105f, 0.75f - 0.105f, 0.75f + 0.105f };
        for (int y = 0; y < h; y++)
        {
            float fy = y / (float)h;
            for (int x = 0; x < w; x++)
            {
                float fx = x / (float)w;
                // viacvrstvový asfaltový šum (veľké škvrny + zrno + jemný šum)
                float macro = FbmPx(fx * 6f, fy * 12f, 5u, 4);
                float grain = FbmPx(fx * 90f, fy * 180f, 9u, 3);
                float g = 0.200f + (macro - 0.5f) * 0.075f + (grain - 0.5f) * 0.060f + rng.Range(-0.018f, 0.018f);
                float r = g * 1.00f, gg = g * 0.995f, b = g * 1.035f;
                // záplaty (tmavší, novší asfalt): dve oblasti zafixované v dlaždici
                bool patch = (fy > 0.10f && fy < 0.32f && fx > 0.08f && fx < 0.44f)
                          || (fy > 0.58f && fy < 0.82f && fx > 0.55f && fx < 0.95f);
                if (patch)
                {
                    r *= 0.86f; gg *= 0.86f; b *= 0.89f;
                }
                // dráhy kolies: uhladené, o niečo tmavšie (opotrebený asfalt)
                float wheel = 0f;
                for (int k = 0; k < 4; k++)
                {
                    float d = Mathf.Abs(fx - wheelX[k]) * 7f;
                    wheel = Mathf.Max(wheel, 1f - Mathf.Clamp(d / 0.46f, 0f, 1f));
                }
                if (wheel > 0f)
                {
                    r *= 1f - 0.085f * wheel; gg *= 1f - 0.085f * wheel; b *= 1f - 0.08f * wheel;
                }
                // praskliny: úzke tmavé línie pozdĺž hrán noise poľa
                float c1 = FbmPx(fx * 7f, fy * 9f, 31u, 3);
                float c2 = FbmPx(fx * 19f, fy * 27f, 37u, 3);
                float crack = Mathf.Max(1f - Mathf.Clamp(Mathf.Abs(c1 - 0.5f) / 0.012f, 0f, 1f),
                                       1f - Mathf.Clamp(Mathf.Abs(c2 - 0.5f) / 0.010f, 0f, 1f));
                crack *= Mathf.Clamp((macro - 0.30f) * 2.2f, 0f, 1f);
                if (crack > 0.01f)
                {
                    r *= 1f - 0.55f * crack; gg *= 1f - 0.55f * crack; b *= 1f - 0.52f * crack;
                }
                // okraj vozovky: špinavý prach/štrk pri obrubníku
                float edge = Mathf.Min(fx, 1f - fx);
                if (edge < 0.07f)
                {
                    float dirt = (1f - edge / 0.07f) * 0.35f;
                    r = Mathf.Lerp(r, 0.30f, dirt * 0.5f);
                    gg = Mathf.Lerp(gg, 0.28f, dirt * 0.5f);
                    b = Mathf.Lerp(b, 0.24f, dirt * 0.5f);
                }
                // ---------- dopravné značenie ----------
                float paint = 0f;
                // prerušovaná stredová čiara: 2× (3 m čiara + 3 m medzera) na 12 m
                float dashY = fy * 12f; // metre pozdĺž cesty
                float inDash = (dashY % 6f) < 3f ? 1f : 0f;
                float cx = Mathf.Abs(fx - 0.5f) * 7f; // metre od stredu
                if (cx < 0.075f && inDash > 0.5f) paint = 1f - Mathf.Clamp((cx - 0.045f) / 0.03f, 0f, 1f);
                // krajnica: súvislá čiara 0,25 m od okraja
                float ex = Mathf.Abs(edge * 7f - 0.28f);
                if (ex < 0.06f) paint = Mathf.Max(paint, 1f - Mathf.Clamp((ex - 0.03f) / 0.03f, 0f, 1f));
                if (paint > 0f)
                {
                    // opotrebovaná farba: šum znižuje krytie, guma čiarne stiera
                    float wear = Mathf.Clamp(0.62f + 0.50f * grain + 0.22f * (macro - 0.5f), 0f, 1f);
                    wear *= 1f - 0.35f * wheel;
                    float k = paint * wear;
                    r = Mathf.Lerp(r, 0.82f, k);
                    gg = Mathf.Lerp(gg, 0.82f, k);
                    b = Mathf.Lerp(b, 0.76f, k);
                }
                int i = (y * w + x) * 3;
                px[i] = B8(r); px[i + 1] = B8(gg); px[i + 2] = B8(b);
            }
        }
        return Finish(px, w, h);
    }

    // ---------- FASÁDY ----------
    // Jeden modul = 3x3 m (rovnaké UV ako steny v BuildingBuilder). Okná majú
    // rám, parapet so zvislým tieňom a sklo s odleskom; bez toho boli budovy
    // biele krabice s bodkami.
    private enum FacadeKind { House, Panel, Industrial, Civic }

    private static ImageTexture Facade(int size, Color baseCol, FacadeKind kind, int seed)
    {
        int W = size, H = size;
        var px = new byte[W * H * 3];
        var rng = new FastRng((uint)seed);
        float S = size;

        void Put(int x, int y, float r, float g, float b)
        {
            int i = (y * W + x) * 3;
            px[i] = B8(r); px[i + 1] = B8(g); px[i + 2] = B8(b);
        }
        void PutC(int x, int y, Color c) => Put(x, y, c.R, c.G, c.B);
        void Mul(int x, int y, float k)
        {
            int i = (y * W + x) * 3;
            px[i] = (byte)(px[i] * k);
            px[i + 1] = (byte)(px[i + 1] * k);
            px[i + 2] = (byte)(px[i + 2] * k);
        }

        // omietka / panel: jemný šum + zvislé fľaky + veľkoplošná škvrnitosť
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = rng.Range(-0.028f, 0.028f);
                n += 0.012f * Mathf.Sin(y * 0.09f + x * 0.013f);
                // pomalá škvrnitosť omietky — plochá farba pôsobí ako CRT pozadie
                n += 0.020f * Mathf.Sin(x * 0.021f + seed * 0.7f) * Mathf.Sin(y * 0.017f + seed * 1.3f);
                if (kind == FacadeKind.Industrial)
                    n += 0.03f * Mathf.Sin(x * 0.42f); // vlnitý plech
                Put(x, y, Mathf.Clamp(baseCol.R + n, 0, 1), Mathf.Clamp(baseCol.G + n, 0, 1), Mathf.Clamp(baseCol.B + n, 0, 1));
            }

        void Rect(int x0, int y0, int x1, int y1, Color c)
        {
            for (int y = Mathf.Max(0, y0); y < Mathf.Min(size, y1); y++)
                for (int x = Mathf.Max(0, x0); x < Mathf.Min(size, x1); x++)
                    PutC(x, y, c);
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
                    PutC(x, y, c);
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
                        int pxx = Mathf.Clamp(sx + dx, 0, size - 1);
                        Mul(pxx, y, 1f - f);
                    }
                }
            }
        }
        // dažďové steky z hornej hrany modulu
        for (int k = 0; k < size / 5; k++)
        {
            int sx = (int)(rng.Next() * size);
            int ys = (int)(rng.Next() * size * 0.5f);
            int len = (int)(size * (0.08f + rng.Next() * 0.30f));
            float a = 0.05f + rng.Next() * 0.10f;
            for (int y = ys; y < Mathf.Min(size, ys + len); y++)
            {
                float f = a * (1f - (y - ys) / (float)len);
                Mul(sx, y, 1f - f);
            }
        }
        return Finish(px, W, H);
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
    private static ImageTexture Emission(int size, FacadeKind kind, int variant)
    {
        int W = size, H = size;
        var px = new byte[W * H * 3];   // čierna = žiadna emisia
        float S = size;
        int v = ((variant % 3) + 3) % 3;
        void Put(int x, int y, float r, float g, float b)
        {
            int i = (y * W + x) * 3;
            px[i] = B8(r); px[i + 1] = B8(g); px[i + 2] = B8(b);
        }

        void LitWindow(float cx, float cy, float w, float h, bool mullions, bool blinds,
                       Color warm, float bright)
        {
            int x0 = (int)(cx - w * 0.5f), x1 = (int)(cx + w * 0.5f);
            int y0 = (int)(cy - h * 0.5f), y1 = (int)(cy + h * 0.5f);
            for (int y = Mathf.Max(0, y0); y < Mathf.Min(size, y1); y++)
                for (int x = Mathf.Max(0, x0); x < Mathf.Min(size, x1); x++)
                {
                    float u = (x - x0) / Mathf.Max(1f, x1 - x0);
                    float vv = (y - y0) / Mathf.Max(1f, y1 - y0);
                    // nerovnomerné osvetlenie miestnosti (lampa, záclona, TV)
                    float g = 0.78f + 0.22f * (1f - Mathf.Abs(vv - 0.62f) * 1.6f);
                    g *= 0.84f + 0.16f * Mathf.Sin(u * 7.0f + y * 0.11f);
                    if (blinds && vv < 0.32f) g *= 0.10f;      // žalúzie hore
                    if (mullions && Mathf.Abs(u - 0.5f) < 0.030f) g *= 0.06f;
                    if (mullions && Mathf.Abs(vv - 0.55f) < 0.024f) g *= 0.06f;
                    // jemná tmavá linka pod okenným rámom
                    if (vv > 0.94f) g *= 0.55f;
                    Put(x, y, warm.R * g * bright, warm.G * g * bright, warm.B * g * bright);
                }
        }

        var warm = new Color(1.0f, 0.78f, 0.46f);
        var warmWhite = new Color(1.0f, 0.90f, 0.72f);
        var cool = new Color(0.62f, 0.78f, 1.0f);
        switch (kind)
        {
            case FacadeKind.Panel:
                // tri varianty bytov: teplé svetlo, chladný TV/PC odtieň, stlmené svetlo
                if (v == 0)
                    LitWindow(S * 0.52f, S * 0.33f, S * 0.42f, S * 0.38f, true, true, warm, 1.0f);
                else if (v == 1)
                    LitWindow(S * 0.52f, S * 0.33f, S * 0.42f, S * 0.38f, true, true, cool, 0.58f);
                else
                    LitWindow(S * 0.52f, S * 0.33f, S * 0.42f, S * 0.38f, true, true, warmWhite, 0.34f);
                break;
            case FacadeKind.House:
                // domy nežiaria rovnako: raz ľavé okno, raz pravé, raz len slabá lampa
                if (v == 0)
                {
                    LitWindow(S * 0.27f, S * 0.30f, S * 0.24f, S * 0.30f, true, true, warm, 1.0f);
                    LitWindow(S * 0.71f, S * 0.30f, S * 0.24f, S * 0.30f, true, true, warmWhite, 0.55f);
                }
                else if (v == 1)
                {
                    LitWindow(S * 0.71f, S * 0.30f, S * 0.24f, S * 0.30f, true, true, warm, 0.88f);
                }
                else
                {
                    LitWindow(S * 0.27f, S * 0.30f, S * 0.24f, S * 0.30f, true, true, warmWhite, 0.40f);
                }
                break;
            case FacadeKind.Industrial:
                // pásové okná: segmenty sa striedajú (niektoré dielne svietia, iné sú tmavé)
                int segW = (int)(S * 0.16f);
                int xa = 0, k = 0;
                while (xa < size)
                {
                    int xb = Mathf.Min(size, xa + segW);
                    int y0 = (int)(S * 0.245f), y1 = (int)(S * 0.295f);
                    bool hall = v == 0;
                    float lit = hall ? ((k % 3 == 0) ? 0.30f : 0.95f)
                                     : ((k % 4 == 2) ? 0.18f : 0.62f);
                    for (int y = y0; y < y1; y++)
                        for (int x = xa + 3; x < xb - 3; x++)
                        {
                            float vv = (y - y0) / Mathf.Max(1f, y1 - y0);
                            float g = lit * (0.72f + 0.28f * (1f - Mathf.Abs(vv - 0.55f) * 1.8f));
                            var c = hall ? ((k % 4 == 1) ? cool : warmWhite)
                                         : ((k % 3 == 0) ? warm : cool);
                            Put(x, y, c.R * g, c.G * g, c.B * g);
                        }
                    xa = xb; k++;
                }
                break;
            default: // Civic — vysoké úzke okná, chodba a kancelária
                if (v == 0)
                {
                    LitWindow(S * 0.25f, S * 0.38f, S * 0.16f, S * 0.44f, false, false, warmWhite, 0.95f);
                    LitWindow(S * 0.75f, S * 0.38f, S * 0.16f, S * 0.44f, false, false, warm, 0.85f);
                }
                else if (v == 1)
                    LitWindow(S * 0.25f, S * 0.38f, S * 0.16f, S * 0.44f, false, false, cool, 0.72f);
                else
                    LitWindow(S * 0.75f, S * 0.38f, S * 0.16f, S * 0.44f, false, false, warm, 0.48f);
                break;
        }
        return Finish(px, W, H);
    }

    public static ImageTexture PanelEmission(int size = 512, int variant = 0) => Emission(size, FacadeKind.Panel, variant);
    public static ImageTexture HouseEmission(int size = 512, int variant = 0) => Emission(size, FacadeKind.House, variant);
    public static ImageTexture IndustrialEmission(int size = 512, int variant = 0) => Emission(size, FacadeKind.Industrial, variant);
    public static ImageTexture CivicEmission(int size = 512, int variant = 0) => Emission(size, FacadeKind.Civic, variant);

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
        byte[] src = img.GetData();
        var dst = new byte[w * h * 3];
        for (int i = 0, n = w * h; i < n; i++)
        {
            int si = i * 3, di = i * 3;
            float lum = (src[si] * 0.299f + src[si + 1] * 0.587f + src[si + 2] * 0.114f) / 255f;
            float r = Mathf.Lerp(0.16f, 0.88f, Mathf.Clamp((lum - 0.16f) / 0.34f, 0f, 1f));
            byte rb = B8(r);
            dst[di] = rb; dst[di + 1] = rb; dst[di + 2] = rb;
        }
        return Finish(dst, w, h);
    }

    /// <summary>Kôra stromu: pozdĺžne brázdy, priečne praskliny a zrno.
    /// Sivé odtiene (tint dodá materiál), aby nahrádzala plochú hnedú.</summary>
    public static ImageTexture Bark(int size = 256, int seed = 61)
    {
        var px = new byte[size * size * 3];
        var rng = new FastRng((uint)seed);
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
                g += rng.Range(-0.035f, 0.035f);
                g = Mathf.Clamp(g, 0.12f, 1.0f);
                int i = (y * size + x) * 3;
                px[i] = B8(g); px[i + 1] = B8(g * 0.97f); px[i + 2] = B8(g * 0.92f);
            }
        return Finish(px, size, size);
    }

    /// <summary>Plochá strecha: jemný štrk / šedý betón. Farbu (šedá, atika,
    /// technika) doručí vertex tint, textúra je preto neutrálna a svetlá.</summary>
    public static ImageTexture RoofTexture(int size = 256, int seed = 71)
    {
        var px = new byte[size * size * 3];
        var rng = new FastRng((uint)seed);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                // vrúbkovaný štrk: zrno + drobné kamienky + jemné pásy
                float n = rng.Range(-0.075f, 0.075f) + 0.028f * Mathf.Sin(y * 0.37f + x * 0.11f);
                float pebble = rng.Next() < 0.05f ? rng.Range(-0.11f, 0.08f) : 0f;
                float g = Mathf.Clamp(0.84f + n + pebble, 0.30f, 1.0f);
                int i = (y * size + x) * 3;
                px[i] = B8(g); px[i + 1] = B8(g * 0.995f); px[i + 2] = B8(g * 0.98f);
            }
        return Finish(px, size, size);
    }

    /// <summary>Škridlová krytina pre šikmé strechy: rady škridiel so škárami,
    /// svetlým stredom každého dielu a tmavším prekrytím. Textúra je neutrálna
    /// (šedá), tmavý červeno-hnedý odtieň a svahové osvetlenie dodá vertex tint.
    /// </summary>
    public static ImageTexture TileRoofTexture(int size = 256, int seed = 73)
    {
        var px = new byte[size * size * 3];
        var rng = new FastRng((uint)seed);
        const int Rows = 12;   // rady škridiel
        const int Cols = 8;    // škridly v rade
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float ry = y / (float)size * Rows;
                float rx = x / (float)size * Cols;
                int row = (int)ry;
                // striedavý posun radov (škáry sa neprekrývajú)
                float shift = (row & 1) == 0 ? 0.0f : 0.5f;
                float cx = rx + shift;
                int col = (int)cx % Cols;
                float ly = ry - row;
                float lx = cx - Mathf.Floor(cx);
                // náhodná svetlosť dielu + jemný gradient v rámci škridly
                uint h = (uint)(row * 73856093 ^ col * 19349663 ^ seed * 83492791);
                h ^= h >> 13; h *= 1274126177u; h ^= h >> 16;
                float tileVar = 0.86f + (h & 0xFF) / 255f * 0.18f;
                float grad = 0.90f + 0.14f * Mathf.Sin(ly * Mathf.Pi);
                // prekrytie na spodku škridly (tmavá linka) a zvislá škára
                float overlap = ly > 0.86f ? 0.48f : (ly > 0.78f ? 0.78f : 1.0f);
                float joint = lx < 0.055f || lx > 0.945f ? 0.62f : 1.0f;
                float n = rng.Range(-0.035f, 0.035f);
                float g = Mathf.Clamp(tileVar * grad * overlap * joint + n, 0.22f, 1.0f);
                int i = (y * size + x) * 3;
                px[i] = B8(g);
                px[i + 1] = B8(g * 0.98f);
                px[i + 2] = B8(g * 0.97f);
            }
        return Finish(px, size, size);
    }

    /// <summary>Listová textúra: zelený šum s priehľadnými dierami.</summary>
    public static ImageTexture Leaves(int size = 128, Color tint = default)
    {
        if (tint == default) tint = new Color(0.20f, 0.42f, 0.14f);
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        var rng = new FastRng(42u);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = rng.Next();
                var c = tint.Lightened(rng.Range(-0.15f, 0.2f));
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
        var rng = new FastRng((uint)seed);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float n = 0.80f + rng.Range(-0.22f, 0.18f);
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
        byte[] src = img.GetData();
        var lum = new float[w * h];
        for (int i = 0, n = w * h; i < n; i++)
        {
            int si = i * 3;
            lum[i] = (src[si] * 0.299f + src[si + 1] * 0.587f + src[si + 2] * 0.114f) / 255f;
        }
        var dst = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int xl = (x + w - 1) % w, xr = (x + 1) % w;
                int yu = (y + h - 1) % h, yd = (y + 1) % h;
                float dx = (lum[y * w + xr] - lum[y * w + xl]) * strength;
                float dy = (lum[yd * w + x] - lum[yu * w + x]) * strength;
                var n = new Vector3(-dx, -dy, 1f).Normalized();
                int di = (y * w + x) * 3;
                dst[di] = B8(n.X * 0.5f + 0.5f);
                dst[di + 1] = B8(n.Y * 0.5f + 0.5f);
                dst[di + 2] = B8(n.Z * 0.5f + 0.5f);
            }
        return Finish(dst, w, h);
    }

    /// <summary>Slovenská značka najvyššej dovolenej rýchlosti (biely podklad,
    /// červený prstenec, „50“ zo siedmich segmentov) — bez textu by tabuľa
    /// vyzerala ako prázdny plech.</summary>
    public static ImageTexture SpeedSign(int size = 128)
    {
        // RGBA: mimo kruhu je priehľadné pozadie, takže dopravná značka je naozaj
        // okrúhla (predtým svietil biely štvorec okolo červeného prstenca).
        var buf = new byte[size * size * 4];
        void PutC(int x, int y, Color col)
        {
            int i = (y * size + x) * 4;
            buf[i] = B8(col.R); buf[i + 1] = B8(col.G); buf[i + 2] = B8(col.B); buf[i + 3] = B8(col.A);
        }
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float r = new Vector2(x + 0.5f - c, y + 0.5f - c).Length() / size;
                if (r > 0.468f) PutC(x, y, new Color(0.10f, 0.10f, 0.10f, 0f));
                else if (r > 0.400f) PutC(x, y, new Color(0.72f, 0.06f, 0.05f, 1f));
                else if (r > 0.340f) PutC(x, y, new Color(0.92f, 0.92f, 0.90f, 1f));
                else PutC(x, y, new Color(0.94f, 0.94f, 0.92f, 1f));
            }

        void Rect(float x0, float y0, float w, float h, Color col)
        {
            int px0 = Mathf.RoundToInt(x0 * size), px1 = Mathf.RoundToInt((x0 + w) * size);
            int py0 = Mathf.RoundToInt(y0 * size), py1 = Mathf.RoundToInt((y0 + h) * size);
            for (int y = Mathf.Max(0, py0); y < Mathf.Min(size, py1); y++)
                for (int x = Mathf.Max(0, px0); x < Mathf.Min(size, px1); x++)
                    PutC(x, y, col);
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
        return Finish(buf, size, size, Image.Format.Rgba8);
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
        var rng = new FastRng(77u);
        for (int g = 0; g < 7; g++)
        {
            if (g == 2) continue; // medzera medzi blokmi
            int gx = band + 12 + g * 26;
            int gy0 = 26, gy1 = h - 26;
            for (int b = 0; b < 3; b++)
                Rect(gx + b * 7 + (int)rng.Range(-1f, 1f), gy0, gx + b * 7 + 4, gy1, ink);
            for (int b = 0; b < 2; b++)
                Rect(gx, gy0 + 12 + b * 22, gx + 18, gy0 + 16 + b * 22, ink);
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Betónová dlažba chodníkov so škárami a jemným zrnom.</summary>
    public static ImageTexture SidewalkTexture(int size = 256, int seed = 31)
    {
        var px = new byte[size * size * 3];
        var rng = new FastRng((uint)seed);
        int tiles = 4;
        int ts = size / tiles;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int tx = x / ts, ty = y / ts;
                int lx = x % ts, ly = y % ts;
                bool joint = lx < 3 || ly < 3;
                float tileVar = ((tx * 37 + ty * 17) & 7) / 7f * 0.06f - 0.03f;
                float grain = rng.Range(-0.025f, 0.025f);
                float v = joint ? 0.34f + grain * 0.5f : 0.58f + tileVar + grain;
                int i = (y * size + x) * 3;
                px[i] = B8(v); px[i + 1] = B8(v * 0.99f); px[i + 2] = B8(v * 0.95f);
            }
        return Finish(px, size, size);
    }

    /// <summary>Zvetraný betón obrubníkov s drobnými škvrnami.</summary>
    public static ImageTexture CurbTexture(int size = 128, int seed = 43)
    {
        var px = new byte[size * size * 3];
        var rng = new FastRng((uint)seed);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float seam = (x % 64) < 2 ? -0.14f : 0f;
                float dirt = (1f - y / (float)size) * -0.07f;
                float v = 0.62f + rng.Range(-0.04f, 0.04f) + seam + dirt;
                int i = (y * size + x) * 3;
                px[i] = B8(v); px[i + 1] = B8(v * 0.98f); px[i + 2] = B8(v * 0.94f);
            }
        return Finish(px, size, size);
    }

    /// <summary>Drevené podvaly a drvený štrk pod koľajnicami.</summary>
    public static ImageTexture BallastTexture(int size = 256, int seed = 59)
    {
        var px = new byte[size * size * 3];
        var rng = new FastRng((uint)seed);
        for (int y = 0; y < size; y++)
        {
            bool sleeper = (y % 42) < 11;
            for (int x = 0; x < size; x++)
            {
                int i = (y * size + x) * 3;
                if (sleeper && x > 26 && x < size - 26)
                {
                    float w = rng.Range(-0.03f, 0.03f) + 0.02f * Mathf.Sin(y * 0.7f);
                    px[i] = B8(0.24f + w); px[i + 1] = B8(0.19f + w); px[i + 2] = B8(0.14f + w);
                }
                else
                {
                    float g = rng.Range(-0.07f, 0.07f);
                    float v = 0.36f + g;
                    px[i] = B8(v * 1.04f); px[i + 1] = B8(v * 0.98f); px[i + 2] = B8(v * 0.92f);
                }
            }
        }
        return Finish(px, size, size);
    }

    public static ImageTexture White()
    {
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgb8);
        img.Fill(Colors.White);
        return ImageTexture.CreateFromImage(img);
    }
}
