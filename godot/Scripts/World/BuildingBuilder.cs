using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

public sealed class BuildingCollider
{
    public Vector2 Center;
    public float HalfW, HalfD, Angle, Bottom, Top;
    /// <summary>Presný pôdorys v svetových súradniciach — kolízia auta/pešieho
    /// ide po skutočných stenách, nie po obálkovom OBB (to robilo neviditeľné steny).</summary>
    public Vector2[] Poly;
}

/// <summary>
/// 6 181 budov zbatchovaných podľa typu A priestorovej bunky (300 m), aby
/// frustum + dištančný culling vedeli vynechať celé štvrte. Každý chunk má
/// origin v strede bunky a vrcholy lokálne — inak by vzdialenosť vyšla od
/// začiatku mapy. Paneláky majú okennú mriežku a balkóny, rodinné domy šikmé
/// strechy. Kolízia: jeden ConcavePolygonShape3D + OBB zoznam pre odpory auta.
/// </summary>
public static class BuildingBuilder
{
    public static readonly List<BuildingCollider> Colliders = new();

    /// <summary>Strana priestorovej bunky v metroch (budovy sa delia po 300 m).</summary>
    private const float ChunkCell = 300f;

    private sealed class Batch
    {
        public FastSurface Walls = new();
        public FastSurface Roofs = new();
        public Vector3 Center;   // stred bunky — origin výsledného MeshInstance3D
    }

    private const int EmissionVariants = 3;
    private static readonly Dictionary<(int Zone, int Variant, int Cx, int Cz), Batch> Batches = new();
    // Ploché strechy (štrk, atika, strojovňa) a šikmé strechy (škridly, komín)
    // majú odlišnú textúru, preto vlastný batch na zónu a bunku — chunkovanie
    // aj culling ostávajú rovnaké.
    private static readonly Dictionary<(int Zone, int Cx, int Cz), Batch> RoofBatches = new();
    private static readonly Dictionary<(int Zone, int Cx, int Cz), Batch> PitchedRoofBatches = new();
    // Materiály fasád (ShaderMaterial — procedurálne okná) a striech — držia sa
    // staticky, aby ich SetNight() mohol v noci rozsvietiť bez prerábania sveta.
    private static readonly Material[] ZoneMats = new Material[6 * EmissionVariants];
    private static readonly StandardMaterial3D[] RoofMats = new StandardMaterial3D[6];
    private static readonly StandardMaterial3D[] PitchedRoofMats = new StandardMaterial3D[6];
    private static readonly float[] VariantEnergy = { 1.0f, 0.92f, 0.82f };
    private static float _night = -1f;
    // cache foto textúr stien/striech (každý súbor sa dekóduje raz)
    private static readonly Dictionary<string, ImageTexture> BuildingTexCache = new();

    /// <summary>Načíta foto PBR textúru z Data/buildings (raz, s cache).
    /// Pri chýbajúcom súbore vráti null → použije sa procedurálny fallback.</summary>
    private static ImageTexture BuildingTex(string file)
    {
        if (BuildingTexCache.TryGetValue(file, out var cached)) return cached;
        var tex = AssetTextures.LoadTexture($"res://Data/buildings/{file}");
        BuildingTexCache[file] = tex;
        return tex;
    }

    /// <summary>Deterministický variant osvetlenia okien pre budovu (0..2):
    /// susedné paneláky/domy tak v noci nesvietia všetky rovnako.</summary>
    private static int EmissionVariant(BuildingData b)
    {
        unchecked
        {
            uint h = (uint)((int)(b.ObBCenter.X * 7.3f) * 73856093 ^ (int)(b.ObBCenter.Y * 11.7f) * 19349663
                            ^ (int)(b.Area * 3.1f) * 83492791);
            h ^= h >> 13;
            h *= 1274126177u;
            h ^= h >> 16;
            float r = (h & 0xFFFF) / 65535f;
            return r < 0.48f ? 0 : (r < 0.80f ? 1 : 2);
        }
    }

    /// <summary>0 = deň (okná nesvietia), 1 = noc (teplé svetlo v oknách).
    /// Volá Main.ApplyDayPhase(); emisia je súčasťou shaderu fasády, takže
    /// nepribúda ani jeden draw call. Starý StandardMaterial fallback ostáva
    /// podporovaný, keby sa shader nepodarilo načítať.</summary>
    public static void SetNight(float night)
    {
        night = Mathf.Clamp(night, 0f, 1f);
        if (Mathf.Abs(night - _night) < 0.002f) return;
        _night = night;
        for (int z = 0; z < 6; z++)
            for (int v = 0; v < EmissionVariants; v++)
            {
                int idx = z * EmissionVariants + v;
                if (ZoneMats[idx] is ShaderMaterial sm)
                    sm.SetShaderParameter("night", night);
                else if (ZoneMats[idx] is StandardMaterial3D std)
                    std.EmissionEnergyMultiplier = night * 1.65f * VariantEnergy[v];
            }
    }

    /// <summary>Vráti (a pri prvom použití založí) batch pre zónu + variant + bunku.</summary>
    private static Batch GetBatch(int zone, int variant, Vector2 pos)
    {
        int cx = Mathf.FloorToInt(pos.X / ChunkCell);
        int cz = Mathf.FloorToInt(pos.Y / ChunkCell);
        var key = (zone, variant, cx, cz);
        if (Batches.TryGetValue(key, out var b)) return b;
        b = new Batch
        {
            Center = new Vector3((cx + 0.5f) * ChunkCell, 0f, (cz + 0.5f) * ChunkCell),
        };
        b.Walls.Begin(Mesh.PrimitiveType.Triangles);
        Batches[key] = b;
        return b;
    }

    /// <summary>Batch pre strechy: zóna + bunka bez variantu emisie.</summary>
    private static Batch GetRoofBatch(int zone, Vector2 pos)
    {
        int cx = Mathf.FloorToInt(pos.X / ChunkCell);
        int cz = Mathf.FloorToInt(pos.Y / ChunkCell);
        var key = (zone, cx, cz);
        if (RoofBatches.TryGetValue(key, out var b)) return b;
        b = new Batch
        {
            Center = new Vector3((cx + 0.5f) * ChunkCell, 0f, (cz + 0.5f) * ChunkCell),
        };
        b.Roofs.Begin(Mesh.PrimitiveType.Triangles);
        RoofBatches[key] = b;
        return b;
    }

    /// <summary>Batch pre šikmé (škridlové) strechy: zóna + bunka.</summary>
    private static Batch GetPitchedBatch(int zone, Vector2 pos)
    {
        int cx = Mathf.FloorToInt(pos.X / ChunkCell);
        int cz = Mathf.FloorToInt(pos.Y / ChunkCell);
        var key = (zone, cx, cz);
        if (PitchedRoofBatches.TryGetValue(key, out var b)) return b;
        b = new Batch
        {
            Center = new Vector3((cx + 0.5f) * ChunkCell, 0f, (cz + 0.5f) * ChunkCell),
        };
        b.Roofs.Begin(Mesh.PrimitiveType.Triangles);
        PitchedRoofBatches[key] = b;
        return b;
    }

    private static readonly Color[] ZoneColors =
    {
        new(0.94f, 0.92f, 0.88f), // 0 domy
        new(0.92f, 0.69f, 0.58f), // 1 paneláky
        new(0.63f, 0.66f, 0.69f), // 2 priemysel
        new(0.88f, 0.82f, 0.70f), // 3 kostoly
        new(0.86f, 0.84f, 0.78f), // 4 občianske
        new(0.74f, 0.75f, 0.72f), // 5 služby
    };

    public static void Build(HeightField hf, OsmMap map, RoutePath route, Node3D parent)
    {
        Colliders.Clear();
        BuildRouteGrid(route);
        int routeSkipped = 0;
        Batches.Clear();
        RoofBatches.Clear();
        PitchedRoofBatches.Clear();
        var collisionFaces = new List<Vector3>(map.Buildings.Count * 30);

        // tint je len jemný nádych — farbu fasády nesie textúra, nie dvojité
        // násobenie (predtým boli budovy vyblednuté a šedé)
        var palette = new Color[]
        {
            new(1.00f, 0.98f, 0.95f), new(0.96f, 0.94f, 0.90f), new(0.92f, 0.94f, 0.96f),
            new(0.99f, 0.95f, 0.88f), new(0.94f, 0.97f, 0.92f), new(0.97f, 0.93f, 0.90f),
        };

        int built = 0, skipped = 0;
        foreach (var b in map.Buildings)
        {
            int npt = b.Footprint.Length;
            if (npt < 3) { skipped++; continue; }
            ComputeObb(b);
            if (b.W < 0.5f || b.D < 0.5f) { skipped++; continue; }
            b.Area = b.W * b.D;
            int zone = BldZone(b.Kind, b.Area);
            if (zone < 0 || zone > 5) zone = 0;
            b.Zone = zone;

            float hh = b.Height;
            if (!(hh > 0)) hh = zone == 1 ? 12 : 5.5f;
            if (zone == 1 && hh < 11) hh = Mathf.Max(11, Mathf.Ceil(hh / 3) * 3);
            else if (zone == 0 && hh < 5.5f) hh = 5.5f;
            else if (zone == 2 && hh < 5) hh = 5;
            float area = b.Area;
            if (zone == 1 && hh > 30 && area < 900) hh = 18;
            if (zone == 0 && hh > 18) hh = 12;
            if ((zone == 3 || zone == 4) && hh > 35 && area < 1200) hh = 18;

            // základ pod najnižším rohom footprintu
            float minY = float.MaxValue;
            foreach (var p in b.Footprint) minY = Mathf.Min(minY, hf.GetHeight(p.X, p.Y));
            float baseY = minY - 0.6f;
            float topY = baseY + hh;

            var batch = GetBatch(zone, EmissionVariant(b), b.ObBCenter);
            Color tint = palette[(built + zone) % palette.Length];
            AppendWalls(batch.Walls, b, baseY, topY, tint, collisionFaces);
            // vstup: portál, schod a strieška na najdlhšej stene (nie pri halách)
            if (zone != 2 && b.W > 4.5f && b.D > 4.5f) AppendEntrance(batch.Walls, b, baseY, tint);
            // skutočný geometrický reliéf fasády (nie len shader): vystúpená
            // rímsa, zvody dažďa v rohoch a klimatizačné jednotky na stenách
            AppendCornice(batch.Walls, b, baseY, topY, tint, zone);
            AppendDownpipes(batch.Walls, b, baseY, topY);
            AppendWallUnits(batch.Walls, b, baseY, topY, zone);
            // Strecha podľa pôdorysu a zóny:
            //  - malé/úzke domy, kostoly a malé občianske stavby → sedlo/valba
            //    (alebo stanová strecha pre L-kové pôdorysy),
            //  - paneláky, haly a veľké/dlhé budovy → plochá strecha s atikou,
            //    strojovňou a vetracími šachtami.
            // OBB strecha sa smie použiť len keď vypĺňa pôdorys (fill ≥ 0,85)
            // a celá leží nad ním — inak (L-kové krídla) by visela nad dvorom.
            float fill = b.W * b.D > 1f ? FootArea(b) / (b.W * b.D) : 0f;
            float pitchRatio = zone == 3 ? 0.55f : 0.42f;
            bool pitched = WantPitchedRoof(b, zone);
            // OBB sedlová/valbová strecha sa použije len keď pôdorys naozaj
            // vypĺňa OBB (žiadny dvor v záreze) — inak stanová strecha, ktorá
            // kopíruje presný pôdorys a nad dvorom nevisí.
            bool boxRoof = fill >= 0.85f && RoofFitsFootprint(b);
            if (pitched && !boxRoof && !CanTriangulate(b.Footprint))
                pitched = false;
            if (pitched)
            {
                var roofBatch = GetPitchedBatch(zone, b.ObBCenter);
                if (boxRoof)
                {
                    // takmer obdĺžnikový pôdorys: sedlo/valba s presahom 0,3 m
                    float rh = AppendPitchedRoof(roofBatch.Roofs, b, topY, pitchRatio);
                    AppendChimney(roofBatch.Roofs, b, topY, rh);
                }
                else
                {
                    // L-kové a členité pôdorysy: stanová strecha z výškovej
                    // funkcie vzdialenosti od obvodu — nič nevisí nad dvorom
                    AppendTentRoof(roofBatch.Roofs, b, topY, pitchRatio);
                }
            }
            else
            {
                var roofBatch = GetRoofBatch(zone, b.ObBCenter);
                AppendFlatRoof(roofBatch.Roofs, b, topY, true);
                AppendRoofProps(roofBatch.Roofs, b, topY, zone);
                // strojovňa výťahu: všetky paneláky a väčšie ploché budovy
                if (zone == 1 || (area >= 420f && Mathf.Min(b.W, b.D) >= 9f))
                    AppendMachineRoom(roofBatch.Roofs, b, topY, zone);
            }

            if (zone == 1 && hh >= 15) AppendBalconies(batch.Walls, b, baseY, topY, tint);

            if (OnRoute(b.Footprint)) { routeSkipped++; }
            else
            {
                Colliders.Add(new BuildingCollider
                {
                    Center = b.ObBCenter,
                    HalfW = b.W * 0.5f,
                    HalfD = b.D * 0.5f,
                    Angle = b.Angle,
                    Bottom = baseY,
                    Top = topY,
                    Poly = (Vector2[])b.Footprint.Clone(),
                });
            }
            built++;
        }

        // materiály + uzly: jeden MeshInstance3D na zónu A bunku, origin v strede
        // bunky (vrcholy sú lokálne), aby dištančný culling vedel vynechať štvrť
        int drawn = 0;
        foreach (var kv in Batches)
        {
            int z = kv.Key.Zone;
            int v = kv.Key.Variant;
            int idx = z * EmissionVariants + v;
            var b = kv.Value;
            ZoneMats[idx] ??= ZoneMaterial(z, v);
            drawn += AddChunk(parent, b, $"Budovy{v}", b.Walls, ZoneMats[idx]);
        }
        foreach (var kv in RoofBatches)
        {
            int z = kv.Key.Zone;
            var b = kv.Value;
            RoofMats[z] ??= RoofMaterial(z);
            drawn += AddChunk(parent, b, "Strechy", b.Roofs, RoofMats[z]);
        }
        foreach (var kv in PitchedRoofBatches)
        {
            int z = kv.Key.Zone;
            var b = kv.Value;
            PitchedRoofMats[z] ??= PitchedRoofMaterial(z);
            drawn += AddChunk(parent, b, "SikmeStrechy", b.Roofs, PitchedRoofMats[z]);
        }

        if (collisionFaces.Count > 0)
        {
            var body = new StaticBody3D { Name = "BudovyKolízia" };
            var shape = new ConcavePolygonShape3D
            {
                Data = collisionFaces.ToArray(),
                BackfaceCollision = true,
            };
            body.AddChild(new CollisionShape3D { Shape = shape });
            parent.AddChild(body);
        }
        GD.Print($"[budovy] {built} zbatchovaných, {skipped} preskočených · bez kolízie na trase {routeSkipped} · " +
                 $"kolízne trojuholníky {collisionFaces.Count / 3} · {drawn} chunkoch po {ChunkCell} m");
    }

    /// <summary>Commitne stenu alebo strechu jednej bunky; vráti 1 ak uzol vznikol.
    /// Vrcholy posúva o −Center ručne (SurfaceTool nemá transform), normály, UV
    /// aj vertex farby ostávajú nedotknuté.</summary>
    private static int AddChunk(Node3D parent, Batch b, string prefix, FastSurface st, Material mat)
    {
        int cx = Mathf.RoundToInt(b.Center.X / ChunkCell - 0.5f);
        int cz = Mathf.RoundToInt(b.Center.Z / ChunkCell - 0.5f);
        // tangenty pre normálové mapy fasád a striech (UV aj normály už máme)
        st.GenerateTangents();
        var mesh = CommitShifted(st, b.Center);
        if (mesh == null) return 0;
        var mi = new MeshInstance3D
        {
            Name = $"{prefix}_{cx}_{cz}",
            Mesh = mesh,
            Position = b.Center,
            MaterialOverride = mat,
        };
        parent.AddChild(mi);
        WorldCulling.Register(mi);
        return 1;
    }

    /// <summary>Commitne SurfaceTool a posunie vrcholy o −offset, aby uzol mohol
    /// sedieť v strede chunku. Normály, UV a farby sa nemenia.</summary>
    private static ArrayMesh CommitShifted(FastSurface st, Vector3 offset)
        => st.ToMesh(offset);

    // Budovy priamo na trase 513 ostávajú VYKRESLENÉ (všetkých 6 181), ale bez
    // kolízie, aby neblokovali misijnú jazdu. Rovnaký dôvod ako bldOnRoad vo web verzii.
    private static Dictionary<long, List<Vector2>> _routeGrid;
    private const float RouteCell = 50f;

    private static void BuildRouteGrid(RoutePath route)
    {
        _routeGrid = new Dictionary<long, List<Vector2>>();
        for (int i = 0; i <= GameConfig.RouteSamples; i += 2)
        {
            Vector2 p = route.Points[i];
            long key = ((long)Mathf.FloorToInt(p.X / RouteCell) << 32) ^ (uint)Mathf.FloorToInt(p.Y / RouteCell);
            if (!_routeGrid.TryGetValue(key, out var list)) _routeGrid[key] = list = new List<Vector2>();
            list.Add(p);
        }
    }

    private static bool OnRoute(Vector2[] fp)
    {
        if (_routeGrid == null) return false;
        const float r = 10f;
        int n = fp.Length;
        // kontroluj vrcholy AJ stredy hrán — dlhá budova môže mať rohy ďaleko od
        // trasy a predsa do nej zasahovať (inak by jej OBB blokoval jazdu)
        for (int i = 0; i < n; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            Vector2 mid = (a + c) * 0.5f;
            if (NearRoute(a, r) || NearRoute(mid, r)) return true;
        }
        return false;
    }

    private static bool NearRoute(Vector2 p, float r)
    {
        int gx = Mathf.FloorToInt(p.X / RouteCell), gz = Mathf.FloorToInt(p.Y / RouteCell);
        for (int ax = -1; ax <= 1; ax++)
            for (int az = -1; az <= 1; az++)
            {
                long key = ((long)(gx + ax) << 32) ^ (uint)(gz + az);
                if (!_routeGrid.TryGetValue(key, out var list)) continue;
                foreach (var q in list)
                    if (q.DistanceSquaredTo(p) < r * r) return true;
            }
        return false;
    }

    public static int BldZone(string tag, float area)
    {
        switch (tag)
        {
            case "apartments": return 1;
            case "industrial":
            case "warehouse": return 2;
            case "church": return 3;
            case "retail":
            case "commercial":
            case "office":
            case "school":
            case "hospital":
            case "kindergarten":
            case "government": return 4;
            case "detached":
            case "house": return 0;
            case "service":
            case "roof":
            case "greenhouse":
            case "guardhouse":
            case "parking":
            case "sports_centre":
            case "train_station": return 5;
        }
        if (area >= 1200) return 2;
        return 0;
    }

    private static void ComputeObb(BuildingData b)
    {
        int npt = b.Footprint.Length;
        int bi = 0;
        float bl = 0;
        for (int k = 0; k < npt; k++)
        {
            Vector2 a = b.Footprint[k], q = b.Footprint[(k + 1) % npt];
            float l = a.DistanceTo(q);
            if (l > bl) { bl = l; bi = k; }
        }
        Vector2 e = b.Footprint[(bi + 1) % npt] - b.Footprint[bi];
        float ang = Mathf.Atan2(-e.Y, e.X);
        float c = Mathf.Cos(-ang), s = Mathf.Sin(-ang);
        float mnx = 1e9f, mxx = -1e9f, mnz = 1e9f, mxz = -1e9f;
        foreach (var p in b.Footprint)
        {
            float dx = p.X - b.Center.X, dz = p.Y - b.Center.Y;
            float rx = dx * c - dz * s;
            float rz = dx * s + dz * c;
            if (rx < mnx) mnx = rx; if (rx > mxx) mxx = rx;
            if (rz < mnz) mnz = rz; if (rz > mxz) mxz = rz;
        }
        b.W = mxx - mnx;
        b.D = mxz - mnz;
        b.Angle = ang;
        float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
        b.ObBCenter = new Vector2(
            b.Center.X + ((mnx + mxx) * 0.5f) * ca - ((mnz + mxz) * 0.5f) * sa,
            b.Center.Y + ((mnx + mxx) * 0.5f) * sa + ((mnz + mxz) * 0.5f) * ca);
    }

    // ---------- steny ----------
    // Stena sa skladá z pásov nad zemou (terén = y0 + 0,6 m): tmavošedý
    // betónový sokel, tesne nad ním pás machu (zelenkastá škvrna vytrácajúca
    // sa do steny), hlavná fasáda, špinavý pás pod rímsou a svetlá rímsa pod
    // strechou. Alpha zložka vertex farby nesie masku fasády pre
    // facade.gdshader: 1 = hlavná fasádna plocha (smú na nej byť procedurálne
    // okná), 0 = sokel/mach/rímsa a všetky pridružené diely (balkóny, dvere,
    // komín…). Špina pod rímsou ostáva fasádou (mask 1), len stmaví farbu
    // steny; farby sa násobia v shaderi.
    private static void AppendWalls(FastSurface st, BuildingData b, float y0, float y1,
                                    Color tint, List<Vector3> collision)
    {
        var fp = b.Footprint;
        int n = fp.Length;
        float dist = 0;
        float h = y1 - y0;
        float plinth = Mathf.Min(0.5f, h * 0.22f);
        float cornice = Mathf.Min(0.24f, h * 0.12f);
        var plinthCol = new Color(0.18f, 0.185f, 0.19f, 0f);   // tmavošedý betón, maska 0
        var corniceCol = Masked(tint.Lightened(0.10f), 0f);
        // deterministický generátor zvetrávania — rovnaká budova = rovnaké škvrny
        var rng = new RandomNumberGenerator { Seed = (ulong)(uint)((int)(b.ObBCenter.X * 0.31f) * 73856093 ^ (int)(b.ObBCenter.Y * 0.57f) * 19349663) };
        float grimeBand = Mathf.Min(0.85f, h * 0.16f);          // špina pod rímsou
        // terén je ~0,6 m nad spodkom steny (základ zapustený na svahoch);
        // sokel aj mach sa merajú od terénu, aby boli naozaj vidieť
        float ground = y0 + Mathf.Min(0.6f, h * 0.35f);
        float sokelTop = ground + plinth;
        float mainTop = y1 - cornice - grimeBand;
        // mach ~0,3 m nad soklom; končí pod spodkom prízemných okien (0,84 m
        // nad terénom), takže maska neoreže najnižšie okná
        const float MossBand = 0.30f;
        float mossTop = Mathf.Min(sokelTop + MossBand, mainTop);
        var moss = new Color(0.10f, 0.145f, 0.045f);
        for (int i = 0; i < n; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            float len = a.DistanceTo(c);
            if (len < 0.05f) continue;
            var nrm = new Vector3(-(c.Y - a.Y), 0, c.X - a.X).Normalized();
            float u0 = dist / 3f, u1 = (dist + len) / 3f;
            // jemný náhodný odtieň steny — fasády nie sú všetky rovnaké
            float noise = rng.RandfRange(0.95f, 1.05f);
            var wallCol = new Color(
                Mathf.Clamp(tint.R * noise, 0f, 1f), Mathf.Clamp(tint.G * noise, 0f, 1f),
                Mathf.Clamp(tint.B * noise, 0f, 1f), 1f);
            // sokel (od zapusteného základu po terén + 0,5 m) a mach nad ním
            // majú masku 0 — procedurálne okná sa cez ne nekreslia
            WallStrip(st, a, c, y0, sokelTop, y0, u0, u1, nrm, plinthCol);
            WallStripGrad(st, a, c, sokelTop, mossTop, y0, u0, u1, nrm,
                Masked(wallCol.Lerp(moss, 0.50f), 0f), Masked(wallCol, 0f));
            // hlavná fasáda (maska 1) vrátane špiny pod rímsou — špina len
            // stmaví vertex farbu, okná v hornom podlaží ostávajú viditeľné
            WallStrip(st, a, c, mossTop, mainTop, y0, u0, u1, nrm, wallCol);
            var grime = wallCol.Darkened(0.22f);
            WallStripGrad(st, a, c, mainTop, y1 - cornice, y0, u0, u1, nrm,
                wallCol, grime);
            WallStrip(st, a, c, y1 - cornice, y1, y0, u0, u1, nrm, corniceCol);

            var pa = new Vector3(a.X, y0, a.Y);
            var pb = new Vector3(c.X, y0, c.Y);
            var pc = new Vector3(c.X, y1, c.Y);
            var pd = new Vector3(a.X, y1, a.Y);
            collision.Add(pa); collision.Add(pb); collision.Add(pc);
            collision.Add(pa); collision.Add(pc); collision.Add(pd);
            dist += len;
        }
    }

    /// <summary>Zvislý pás steny medzi dvoma výškami; V je skutočná výška od
    /// základne budovy / 3 m (rastie nahor), U je vzdialenosť po obvode / 3 m,
    /// takže procedurálne okná v shaderi sedia na 3×3 m modul.</summary>
    private static void WallStrip(FastSurface st, Vector2 a, Vector2 c, float ya, float yb,
                                  float baseY, float u0, float u1, Vector3 nrm, Color col)
    {
        var pa = new Vector3(a.X, ya, a.Y);
        var pb = new Vector3(c.X, ya, c.Y);
        var pc = new Vector3(c.X, yb, c.Y);
        var pd = new Vector3(a.X, yb, a.Y);
        float v0 = (ya - baseY) / 3f, v1 = (yb - baseY) / 3f;
        Vector2 ta = new(u0, v0), tb = new(u1, v0), tc = new(u1, v1), td = new(u0, v1);
        st.AddQuad(pa, pb, pc, pd, nrm, ta, tb, tc, td, col, col, col, col);
    }

    /// <summary>Zvislý pás steny s plynulým prechodom farby zdola nahor.</summary>
    private static void WallStripGrad(FastSurface st, Vector2 a, Vector2 c, float ya, float yb,
                                      float baseY, float u0, float u1, Vector3 nrm, Color colBottom, Color colTop)
    {
        var pa = new Vector3(a.X, ya, a.Y);
        var pb = new Vector3(c.X, ya, c.Y);
        var pc = new Vector3(c.X, yb, c.Y);
        var pd = new Vector3(a.X, yb, a.Y);
        float v0 = (ya - baseY) / 3f, v1 = (yb - baseY) / 3f;
        Vector2 ta = new(u0, v0), tb = new(u1, v0), tc = new(u1, v1), td = new(u0, v1);
        st.AddQuad(pa, pb, pc, pd, nrm, ta, tb, tc, td, colBottom, colBottom, colTop, colTop);
    }

    /// <summary>Kópia farby s inou alpha (maska fasády pre facade.gdshader).</summary>
    private static Color Masked(Color c, float a) => new(c.R, c.G, c.B, a);

    private static void Quad(FastSurface st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n,
                             Color tint)
    {
        // a=bl, b=br, c=tr, d=tl; UV vo svetových metroch, aby sa krytina na
        // krabiciach (atika, technika, komín) neťahala cez celú dlhú stenu
        // Godot berie prednú stranu CW: kríž (b−a)×(c−a) musí ukazovať PROTI normále.
        // AddQuad vinutie sám otočí podľa normály a zdieľa 4 vrcholy (6 indexov).
        Vector2 ta = RoofUV(a, n), tb = RoofUV(b, n), tc = RoofUV(c, n), td = RoofUV(d, n);
        st.AddQuad(a, b, c, d, n, ta, tb, tc, td, tint, tint, tint, tint);
    }

    private static void Vert(FastSurface st, Vector3 p, Vector3 n, Vector2 uv, Color c)
    {
        st.SetNormal(n);
        st.SetUV(uv);
        st.SetColor(c);
        st.AddVertex(p);
    }

    // ---------- strechy ----------
    /// <summary>Plocha pôdorysu (shoelace) — rozhoduje, či sa OBB strecha vôbec
    /// zmestí na dom (L-kový pôdorys by inak dostal strechu cez dvor).</summary>
    private static float FootArea(BuildingData b)
    {
        var fp = b.Footprint;
        float a = 0;
        for (int i = 0, n = fp.Length; i < n; i++)
        {
            Vector2 p = fp[i], q = fp[(i + 1) % n];
            a += p.X * q.Y - q.X * p.Y;
        }
        return Mathf.Abs(a) * 0.5f;
    }

    /// <summary>Rozhodne, či má budova dostať šikmú strechu. Paneláky a haly
    /// vždy plochú; domy, kostoly a malé občianske/služobné stavby šikmú len
    /// pri malom/úzkom pôdoryse — veľké a dlhé budovy dostanú plochú s atikou.</summary>
    private static bool WantPitchedRoof(BuildingData b, int zone)
    {
        float minSide = Mathf.Min(b.W, b.D);
        float maxSide = Mathf.Max(b.W, b.D);
        switch (zone)
        {
            case 0: return b.Area <= 480f && minSide <= 20f && maxSide <= 36f;
            case 3: return b.Area <= 2400f;
            case 4: return b.Area <= 420f && minSide <= 16f && maxSide <= 28f;
            case 5: return b.Area <= 180f && minSide <= 12f && maxSide <= 20f;
            default: return false;
        }
    }

    /// <summary>Snímateľný pôdorys pre ear clipping (stanová/plochá strecha).</summary>
    private static bool CanTriangulate(Vector2[] fp)
    {
        int[] idx = Geometry2D.TriangulatePolygon(fp);
        return idx != null && idx.Length >= 3;
    }

    /// <summary>Bod vo vnútri pôdorysu (ray casting) — stráž pre strešné
    /// technológie, aby nestáli nad dvorom L-kového pôdorysu.</summary>
    private static bool InsidePoly(Vector2 p, Vector2[] fp)
    {
        bool inside = false;
        for (int i = 0, j = fp.Length - 1; i < fp.Length; j = i++)
        {
            Vector2 a = fp[i], b = fp[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) &&
                p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>Overí, či sedlová/valbová strecha nad OBB pôdorysom nevisí
    /// nad dvorom: vzorkuje OBB mriežku a každý bod musí byť vnútri pôdorysu
    /// alebo najviac 0,32 m od jeho obvodu (presah krytiny je 0,3 m).</summary>
    private static bool RoofFitsFootprint(BuildingData b)
    {
        var rot = new Basis(Vector3.Up, -b.Angle);
        const int Samples = 7;
        for (int ix = 0; ix < Samples; ix++)
            for (int iz = 0; iz < Samples; iz++)
            {
                float lx = ((ix / (float)(Samples - 1)) - 0.5f) * b.W;
                float lz = ((iz / (float)(Samples - 1)) - 0.5f) * b.D;
                Vector3 off = rot * new Vector3(lx, 0f, lz);
                Vector2 p = b.ObBCenter + new Vector2(off.X, off.Z);
                if (!InsidePoly(p, b.Footprint) && DistToOutline(p, b.Footprint) > 0.32f)
                    return false;
            }
        return true;
    }

    /// <summary>Obdĺžnikový pôdorys (stred + otočenie) celý vnútri pôdorysu
    /// budovy aspoň s okrajom margin.</summary>
    private static bool RectInsidePoly(Vector2 center, float angle, float halfW, float halfD,
                                       Vector2[] fp, float margin = 0.35f)
    {
        var rot = new Basis(Vector3.Up, -angle);
        float ex = halfW + margin, ez = halfD + margin;
        // rohy, stredy hrán aj stred — na L-kovom pôdoryse nesmie krabica
        // pretínať zárez len rohmi mimo neho
        for (int ix = -1; ix <= 1; ix++)
            for (int iz = -1; iz <= 1; iz++)
            {
                Vector3 w = rot * new Vector3(ix * ex, 0f, iz * ez);
                if (!InsidePoly(center + new Vector2(w.X, w.Z), fp)) return false;
            }
        return true;
    }

    /// <summary>UV pre strešnú krytinu: riadky škridiel idú pozdĺž spádovnice
    /// (vodorovná os pozdĺž odkvapu, os V po svahu). Smer je odvodený z normály
    /// strešnej roviny, takže škridly lícujú z odkvapom aj na otočených domoch
    /// a na susedných trojuholníkoch tej istej roviny na seba nadväzujú.</summary>
    private static Vector2 RoofUV(Vector3 p, Vector3 n)
    {
        Vector3 uDir = new(-n.Z, 0f, n.X);
        if (uDir.LengthSquared() < 1e-6f) uDir = Vector3.Right;
        else uDir = uDir.Normalized();
        Vector3 vDir = n.Cross(uDir).Normalized();
        return new Vector2(p.Dot(uDir) / 2.5f, p.Dot(vDir) / 3.6f);
    }

    /// <summary>Trojuholník strechy s normálou z vinutia otočenou podľa hrotu.
    /// Predtým mali všetky svahy normálu (0,1,0) — strecha sa tvárila ako plochá
    /// a osvetlenie bolo plošne nesprávne.</summary>
    private static void RoofTri(FastSurface st, Vector3 a, Vector3 b, Vector3 c, Vector3 hint, Color col)
    {
        Vector3 raw = (b - a).Cross(c - a);
        if (raw.LengthSquared() < 1e-10f) return;
        raw = raw.Normalized();
        // normála je vždy podľa hintu (nikdy dole), ale vinutie musí byť CW
        // zhora: kríž (b−a)×(c−a) musí ukazovať PROTI normále (Godot front face),
        // inak je viditeľná strana backface a engine normálu otočí nadol.
        Vector3 n = raw.Dot(hint) < 0 ? -raw : raw;
        if (raw.Dot(n) > 0) (b, c) = (c, b);
        Vert(st, a, n, RoofUV(a, n), col);
        Vert(st, b, n, RoofUV(b, n), col);
        Vert(st, c, n, RoofUV(c, n), col);
    }

    private static void RoofQuad(FastSurface st, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                                 Vector3 hint, Color col)
    {
        RoofTri(st, a, b, c, hint, col);
        RoofTri(st, a, c, d, hint, col);
    }

    /// <summary>
    /// Sedlová alebo valbová strecha nad OBB pôdorysom, s presahom presne 0,3 m
    /// a zvislou rímsou. Predĺžené domy dostanú sedlo (štíty), štvorcové valbu.
    /// Vracia výšku hrebeňa nad stenou.
    /// </summary>
    private static float AppendPitchedRoof(FastSurface st, BuildingData b, float y, float ratio)
    {
        const float ov = 0.3f;
        float w = b.W + ov * 2f, d = b.D + ov * 2f;   // pôdorys vrátane presahu
        float rh = Mathf.Clamp(Mathf.Min(b.W, b.D) * ratio, 1.25f, 5.2f);
        bool ridgeX = w >= d;
        float across = ridgeX ? d : w;
        float along = ridgeX ? w : d;
        bool gable = along / Mathf.Max(0.1f, across) > 1.45f;
        float ridgeHalf = gable ? along * 0.5f : Mathf.Max(0f, (along - across) * 0.5f);
        float top = y;           // presah leží v rovine hornej hrany steny
        float ry = y + rh;

        float ca = Mathf.Cos(b.Angle), sa = Mathf.Sin(b.Angle);
        // P(a, ly, c): a = pozdĺž hrebeňa, c = naprieč (lokálne OBB súradnice)
        Vector3 P(float a, float ly, float c) => ridgeX
            ? new Vector3(b.ObBCenter.X + a * ca - c * sa, ly, b.ObBCenter.Y + a * sa + c * ca)
            : new Vector3(b.ObBCenter.X + c * ca - a * sa, ly, b.ObBCenter.Y + c * sa + a * ca);
        Vector3 Hint(float a, float y2, float c) => ridgeX
            ? new Vector3(a, y2, c) : new Vector3(c, y2, a);

        Vector3 E(int sa2, int sc) => P(sa2 * along * 0.5f, top, sc * across * 0.5f);
        Vector3 R(int s) => P(s * ridgeHalf, ry, 0);

        // tmavá červeno-hnedá škridla (textúra je neutrálna, farbu dáva tint)
        var plain = new Color(0.30f, 0.095f, 0.052f);
        var shade = new Color(0.19f, 0.060f, 0.034f);
        // dva svahy — normála vždy nahor (strecha nikdy nemá líce dolu),
        // takže vinutie nemôže ostať otočené a svah nezmizne
        RoofQuad(st, E(-1, 1), E(1, 1), R(1), R(-1), Vector3.Up, plain);
        RoofQuad(st, E(1, -1), E(-1, -1), R(-1), R(1), Vector3.Up, shade);

        if (gable)
        {
            // štítové steny (zvislé) — bez nich je pod hrebeňom diera do podkrovia
            RoofTri(st, E(-1, 1), E(-1, -1), R(-1), Hint(-1, 0, 0), plain);
            RoofTri(st, E(1, -1), E(1, 1), R(1), Hint(1, 0, 0), shade);
        }
        else
        {
            // valbové (kyplové) konce
            RoofTri(st, E(-1, 1), E(-1, -1), R(-1), Vector3.Up, shade);
            RoofTri(st, E(1, -1), E(1, 1), R(1), Vector3.Up, shade);
        }

        // zvislá rímsa po obvode (0,24 m) — prekrýva styk strechy so stenou,
        // takže strecha nikdy nezrezáva hornú hranu fasády
        float fy = 0.24f;
        var fascia = new Color(0.095f, 0.050f, 0.032f);
        void Fascia(Vector3 a, Vector3 c2, Vector3 hint)
        {
            RoofQuad(st, a, c2, c2 - Vector3.Up * fy, a - Vector3.Up * fy, hint, fascia);
        }
        Fascia(E(-1, 1), E(1, 1), Hint(0, 0, 1));
        Fascia(E(1, -1), E(-1, -1), Hint(0, 0, -1));
        Fascia(E(1, 1), E(1, -1), Hint(1, 0, 0));
        Fascia(E(-1, -1), E(-1, 1), Hint(-1, 0, 0));

        return rh;
    }

    /// <summary>Komín na hrebeni sedlovej strechy + krycia doska.</summary>
    private static void AppendChimney(FastSurface st, BuildingData b, float y, float roofH)
    {
        var rng = new RandomNumberGenerator { Seed = (ulong)(uint)((int)(b.ObBCenter.X * 0.41f) * 73856093 ^ (int)(b.ObBCenter.Y * 0.67f) * 19349663) };
        bool ridgeX = b.W >= b.D;
        float ridgeLen = ridgeX ? b.W : b.D;
        float along = rng.RandfRange(-0.30f, 0.30f) * ridgeLen;
        var rot = new Basis(Vector3.Up, -b.Angle);
        Vector3 W(float lx, float ly, float lz) => new Vector3(b.ObBCenter.X, 0, b.ObBCenter.Y) + rot * new Vector3(lx, ly, lz);
        float top = y + roofH;
        var body = W(ridgeX ? along : 0, top + 0.25f, ridgeX ? 0 : along);
        Box(st, body, new Vector3(0.58f, 1.25f, 0.58f), b.Angle, new Color(0.24f, 0.085f, 0.045f));
        var cap = W(ridgeX ? along : 0, top + 0.92f, ridgeX ? 0 : along);
        Box(st, cap, new Vector3(0.74f, 0.10f, 0.74f), b.Angle, new Color(0.31f, 0.28f, 0.24f));
        Box(st, cap + new Vector3(0, 0.06f, 0), new Vector3(0.34f, 0.04f, 0.34f), b.Angle, new Color(0.020f, 0.018f, 0.018f));
    }

    /// <summary>Nájde voľné miesto pre strešný box (stred v XZ) celý vnútri
    /// pôdorysu — na L-kových plochých strechách nič nevisí nad dvorom.</summary>
    private static bool TryRoofSpot(BuildingData b, RandomNumberGenerator rng,
                                    float halfW, float halfD, float margin, out Vector2 spot)
    {
        var rot = new Basis(Vector3.Up, -b.Angle);
        float lxMax = Mathf.Max(0.15f, b.W * 0.5f - halfW - 0.5f);
        float lzMax = Mathf.Max(0.15f, b.D * 0.5f - halfD - 0.5f);
        for (int attempt = 0; attempt < 16; attempt++)
        {
            float lx = rng.RandfRange(-lxMax, lxMax);
            float lz = rng.RandfRange(-lzMax, lzMax);
            Vector3 off = rot * new Vector3(lx, 0f, lz);
            Vector2 c = b.ObBCenter + new Vector2(off.X, off.Z);
            if (RectInsidePoly(c, b.Angle, halfW, halfD, b.Footprint, margin))
            {
                spot = c;
                return true;
            }
        }
        spot = b.ObBCenter;
        return RectInsidePoly(b.ObBCenter, b.Angle, halfW, halfD, b.Footprint, margin);
    }

    /// <summary>Technika na plochej streche: klimatizácie, vetracie šachty
    /// (aspoň pre paneláky a väčšie ploché budovy), odvzdušnenie a anténa.</summary>
    private static void AppendRoofProps(FastSurface st, BuildingData b, float y, int zone)
    {
        var rng = new RandomNumberGenerator { Seed = (ulong)(uint)((int)(b.ObBCenter.X * 0.29f) * 83492791 ^ (int)(b.ObBCenter.Y * 0.43f) * 2097593) };
        float baseY = y + 0.14f;   // vrch strešnej dosky
        int units = zone == 2 ? 3 : (b.W * b.D > 260f ? 2 : 1);
        var ac = new Color(0.36f, 0.37f, 0.40f);
        for (int i = 0; i < units; i++)
        {
            if (!TryRoofSpot(b, rng, 0.55f, 0.42f, 0.25f, out var spot)) continue;
            var c = new Vector3(spot.X, baseY + 0.36f, spot.Y);
            Box(st, c, new Vector3(0.55f, 0.36f, 0.42f), b.Angle, ac);
            Box(st, c + new Vector3(0, 0.40f, 0), new Vector3(0.44f, 0.05f, 0.32f), b.Angle, new Color(0.070f, 0.074f, 0.082f));
        }
        // vetracie šachty: paneláky 2–3, väčšie ploché budovy 2, malé 1
        int vents = zone == 1 ? (b.Area >= 500f ? 3 : 2) : (b.Area >= 260f ? 2 : 1);
        var shaft = new Color(0.43f, 0.43f, 0.41f);
        var shaftCap = new Color(0.25f, 0.26f, 0.27f);
        for (int i = 0; i < vents; i++)
        {
            if (!TryRoofSpot(b, rng, 0.32f, 0.32f, 0.22f, out var spot)) continue;
            float h = rng.RandfRange(0.55f, 0.95f);
            var c = new Vector3(spot.X, baseY + h, spot.Y);
            Box(st, c, new Vector3(0.30f, h, 0.30f), b.Angle, shaft);
            Box(st, c + Vector3.Up * (h + 0.04f), new Vector3(0.37f, 0.05f, 0.37f), b.Angle, shaftCap);
            Box(st, c + Vector3.Up * (h + 0.10f), new Vector3(0.19f, 0.03f, 0.19f), b.Angle, new Color(0.055f, 0.058f, 0.062f));
        }
        // odvzdušňovacie komíny
        for (int i = 0; i < 2; i++)
        {
            if (!TryRoofSpot(b, rng, 0.12f, 0.12f, 0.2f, out var spot)) continue;
            var c = new Vector3(spot.X, baseY + 0.45f, spot.Y);
            Box(st, c, new Vector3(0.09f, 0.45f, 0.09f), b.Angle, new Color(0.22f, 0.23f, 0.25f));
        }
        // anténny stožiar
        if (rng.Randf() < 0.55f && TryRoofSpot(b, rng, 0.12f, 0.12f, 0.15f, out var ant))
        {
            var pole = new Color(0.070f, 0.074f, 0.082f);
            Box(st, new Vector3(ant.X, baseY + 1.30f, ant.Y), new Vector3(0.03f, 1.30f, 0.03f), b.Angle, pole);
            Box(st, new Vector3(ant.X, baseY + 1.95f, ant.Y), new Vector3(0.31f, 0.02f, 0.02f), b.Angle, pole);
            Box(st, new Vector3(ant.X, baseY + 2.25f, ant.Y), new Vector3(0.21f, 0.02f, 0.02f), b.Angle, pole);
        }
    }

    /// <summary>Vstupný portál: tmavé dvere, kamenný schod a strieška.</summary>
    private static void AppendEntrance(FastSurface st, BuildingData b, float y0, Color tint)
    {
        var fp = b.Footprint;
        int n = fp.Length;
        int bi = -1;
        float bl = 0;
        for (int i = 0; i < n; i++)
        {
            float l = fp[i].DistanceTo(fp[(i + 1) % n]);
            if (l > bl) { bl = l; bi = i; }
        }
        if (bi < 0 || bl < 3f) return;
        Vector2 a = fp[bi], c = fp[(bi + 1) % n];
        Vector2 mid = (a + c) * 0.5f;
        Vector2 dir = (c - a) / bl;
        Vector2 nrm = new(-dir.Y, dir.X);
        if (nrm.Dot(mid - b.Center) < 0) nrm = -nrm;
        float angle = Mathf.Atan2(dir.Y, dir.X);
        Vector3 door = new(mid.X + nrm.X * 0.06f, y0 + 1.10f, mid.Y + nrm.Y * 0.06f);
        Box(st, door, new Vector3(1.25f, 2.20f, 0.10f), angle, Masked(new Color(0.022f, 0.018f, 0.015f), 0f));
        // rám dverí
        Box(st, door + new Vector3(0, 0.0f, 0), new Vector3(1.45f, 2.36f, 0.04f), angle, Masked(tint.Darkened(0.20f), 0f));
        // schod a strieška
        Vector3 step = new(mid.X + nrm.X * 0.45f, y0 + 0.08f, mid.Y + nrm.Y * 0.45f);
        Box(st, step, new Vector3(1.85f, 0.16f, 0.90f), angle, Masked(new Color(0.24f, 0.22f, 0.19f), 0f));
        Vector3 canopy = new(mid.X + nrm.X * 0.42f, y0 + 2.55f, mid.Y + nrm.Y * 0.42f);
        Box(st, canopy, new Vector3(1.95f, 0.12f, 0.95f), angle, Masked(tint.Darkened(0.22f), 0f));
    }

    /// <summary>Vzdialenosť bodu od obvodu pôdorysu (najbližšia hrana).</summary>
    private static float DistToOutline(Vector2 p, Vector2[] fp)
    {
        float best = float.MaxValue;
        for (int i = 0, n = fp.Length; i < n; i++)
        {
            Vector2 a = fp[i], b = fp[(i + 1) % n];
            Vector2 ab = b - a;
            float l2 = ab.LengthSquared();
            float t = l2 > 1e-6f ? Mathf.Clamp((p - a).Dot(ab) / l2, 0f, 1f) : 0f;
            float d = p.DistanceSquaredTo(a + ab * t);
            if (d < best) best = d;
        }
        return Mathf.Sqrt(best);
    }

    /// <summary>
    /// Šikmá strecha nad lubovoľným (aj L-kovým) pôdorysom: výška strechy je
    /// smernica × vzdialenosť od obvodu. Pôdorys sa rozdelí ear clippingom a
    /// každý trojuholník sa raz poddelí, aby vnútorné body dostali výšku —
    /// inak by ostala plochá alebo by sa cez dom prehlbilo údolie.
    /// </summary>
    private static void AppendTentRoof(FastSurface st, BuildingData b, float y, float ratio)
    {
        var fp = b.Footprint;
        int[] idx = Geometry2D.TriangulatePolygon(fp);
        if (idx == null || idx.Length < 3) { AppendFlatRoof(st, b, y, true); return; }
        float rh = Mathf.Clamp(Mathf.Min(b.W, b.D) * ratio, 1.0f, 5.0f);
        float slope = rh / Mathf.Max(0.5f, Mathf.Min(b.W, b.D) * 0.5f);
        var plain = new Color(0.30f, 0.095f, 0.052f);
        var shade = new Color(0.19f, 0.060f, 0.034f);

        float H(Vector2 p) => Mathf.Min(rh, slope * DistToOutline(p, fp));
        Vector3 V(Vector2 p, bool boundary) => new(p.X, y + (boundary ? 0f : H(p)), p.Y);

        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            Vector2 a = fp[idx[i]], b2 = fp[idx[i + 1]], c = fp[idx[i + 2]];
            Vector2 ab = (a + b2) * 0.5f, bc = (b2 + c) * 0.5f, ca = (c + a) * 0.5f;
            Vector2 g = (a + b2 + c) / 3f;
            Vector3 A = V(a, true), B = V(b2, true), C = V(c, true);
            Vector3 AB = V(ab, false), BC = V(bc, false), CA = V(ca, false), G = V(g, false);
            RoofTri(st, A, AB, CA, Vector3.Up, plain);
            RoofTri(st, AB, B, BC, Vector3.Up, shade);
            RoofTri(st, CA, BC, C, Vector3.Up, shade);
            // stredový „stan“ okolo ťažiska
            RoofTri(st, AB, BC, G, Vector3.Up, plain);
            RoofTri(st, BC, CA, G, Vector3.Up, shade);
            RoofTri(st, CA, AB, G, Vector3.Up, plain);
        }

        // zvislá rímsa po obvode (prekrýva styk strechy so stenou)
        float fy = 0.22f;
        var fascia = new Color(0.095f, 0.050f, 0.032f);
        for (int i = 0, n = fp.Length; i < n; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            Vector2 dir = c - a;
            if (dir.LengthSquared() < 1e-4f) continue;
            dir = dir.Normalized();
            Vector2 outN = new(dir.Y, -dir.X);
            if (outN.Dot((a + c) * 0.5f - b.Center) < 0) outN = -outN;
            Vector3 pa = new(a.X, y, a.Y), pc = new(c.X, y, c.Y);
            RoofQuad(st, pa, pc, pc - Vector3.Up * fy, pa - Vector3.Up * fy,
                new Vector3(outN.X, 0, outN.Y), fascia);
        }
    }

    /// <summary>
    /// Plochá strecha: krytina je triangulovaná zo SKUTOČNÉHO pôdorysu cez
    /// Geometry2D.TriangulatePolygon (ear clipping), takže L-kové a inak duté
    /// budovy nemajú dieru ani prekrížené trojuholníky. Parapet je obvodová
    /// stena po každej hrane pôdorysu, nie dve krabice cez celú strechu.
    /// </summary>
    private static void AppendFlatRoof(FastSurface st, BuildingData b, float y, bool parapet)
    {
        var fp = b.Footprint;
        int n = fp.Length;
        float slabY = y + 0.14f;
        // plochá strecha = šedý štrk/betón (textúra je neutrálny štrk)
        var col = new Color(0.33f, 0.33f, 0.34f);
        int[] idx = Geometry2D.TriangulatePolygon(fp);
        if (idx != null && idx.Length >= 3)
        {
            for (int i = 0; i + 2 < idx.Length; i += 3)
                RoofTri(st,
                    new Vector3(fp[idx[i]].X, slabY, fp[idx[i]].Y),
                    new Vector3(fp[idx[i + 1]].X, slabY, fp[idx[i + 1]].Y),
                    new Vector3(fp[idx[i + 2]].X, slabY, fp[idx[i + 2]].Y),
                    Vector3.Up, col);
        }
        else
        {
            // fallback pre degenerovaný pôdorys: vejár okolo stredu
            var ctr = new Vector3(b.Center.X, slabY, b.Center.Y);
            for (int i = 0; i < n; i++)
                RoofTri(st, ctr, new Vector3(fp[i].X, slabY, fp[i].Y),
                    new Vector3(fp[(i + 1) % n].X, slabY, fp[(i + 1) % n].Y), Vector3.Up, col);
        }
        if (!parapet) return;

        const float ph = 0.62f;   // výška atiky
        const float t = 0.16f;    // hrúbka atiky
        var pcol = new Color(0.42f, 0.42f, 0.41f);                 // betónová atika
        var capCol = new Color(0.58f, 0.57f, 0.54f);               // svetlejšia krycia doska
        for (int i = 0; i < n; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            float len = a.DistanceTo(c);
            if (len < 0.3f) continue;
            Vector2 dir = (c - a) / len;
            Vector2 inw = new(-dir.Y, dir.X);
            Vector2 mid = (a + c) * 0.5f;
            if (inw.Dot(b.Center - mid) < 0) inw = -inw;
            float ang = Mathf.Atan2(dir.Y, dir.X);
            var ctr = new Vector3(mid.X + inw.X * t, y + ph * 0.5f, mid.Y + inw.Y * t);
            Box(st, ctr, new Vector3(len * 0.5f + t, ph * 0.5f, t), ang, pcol);
            // krycia doska atiky (svetlejšia, 3 cm)
            var capC = new Vector3(mid.X + inw.X * t, y + ph + 0.015f, mid.Y + inw.Y * t);
            Box(st, capC, new Vector3(len * 0.5f + t, 0.03f, t + 0.03f), ang, capCol);
        }
    }

    /// <summary>Strojovňa výťahu na plochej streche (paneláky a väčšie ploché
    /// budovy): betónová krabica s tieniacou doskou a dvierkami, umiestnená
    /// celá vnútri pôdorysu.</summary>
    private static void AppendMachineRoom(FastSurface st, BuildingData b, float y, int zone)
    {
        float baseY = y + 0.14f;
        var rot = new Basis(Vector3.Up, -b.Angle);
        float halfW = Mathf.Min(1.55f, Mathf.Max(0.85f, b.W * 0.18f));
        float halfD = Mathf.Min(1.25f, Mathf.Max(0.75f, b.D * 0.16f));
        float halfH = zone == 1 ? 1.15f : 1.0f;
        Vector2 spot = b.ObBCenter;
        bool placed = false;
        float lx = Mathf.Max(0f, b.W * 0.5f - halfW - 0.8f);
        float zOff = -Mathf.Min(1.2f, b.D * 0.15f);
        foreach (float ox in new[] { lx, -lx, lx * 0.5f, -lx * 0.5f, 0f })
        {
            Vector3 off = rot * new Vector3(ox, 0f, zOff);
            Vector2 c = b.ObBCenter + new Vector2(off.X, off.Z);
            if (RectInsidePoly(c, b.Angle, halfW, halfD, b.Footprint, 0.35f))
            {
                spot = c;
                placed = true;
                break;
            }
        }
        if (!placed)
        {
            var rng = new RandomNumberGenerator { Seed = (ulong)(uint)((int)(b.ObBCenter.X * 0.53f) * 73856093 ^ (int)(b.ObBCenter.Y * 0.37f) * 19349663) };
            if (!TryRoofSpot(b, rng, halfW, halfD, 0.3f, out spot)) return;
        }
        var con = zone == 1 ? new Color(0.40f, 0.40f, 0.39f) : new Color(0.44f, 0.44f, 0.42f);
        var ctr = new Vector3(spot.X, baseY + halfH, spot.Y);
        Box(st, ctr, new Vector3(halfW, halfH, halfD), b.Angle, con);
        // plochá krycia doska strojovne (tmavšia, ako plech)
        Box(st, ctr + Vector3.Up * (halfH + 0.04f), new Vector3(halfW + 0.12f, 0.05f, halfD + 0.12f),
            b.Angle, new Color(0.15f, 0.155f, 0.16f));
        // dvierka na strane +Z
        Vector3 doorOff = rot * new Vector3(0f, 0f, halfD + 0.04f);
        Box(st, new Vector3(spot.X + doorOff.X, baseY + 0.85f, spot.Y + doorOff.Z),
            new Vector3(0.46f, 0.80f, 0.03f), b.Angle, new Color(0.12f, 0.125f, 0.13f));
    }

    private static void Tri(FastSurface st, Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        var n = (b - a).Cross(c - a).Normalized();
        if (n.Y < 0) n = -n;
        Vert(st, a, n, new Vector2(a.X * 0.2f, a.Z * 0.2f), col);
        Vert(st, b, n, new Vector2(b.X * 0.2f, b.Z * 0.2f), col);
        Vert(st, c, n, new Vector2(c.X * 0.2f, c.Z * 0.2f), col);
    }

    // ---------- balkóny ----------
    // Balkóny sú prilepené k SKUTOČNÝM stenám pôdorysu (nie k obálkovému OBB),
    // a ich stĺpce aj výšky sedia na 3 m modul fasádnej textúry: okno paneláku je
    // v strede modulu (U 0,52) so spodkom 1,44 m nad podlažím, takže doska
    // balkóna leží presne v parapete okna. Predtým viseli vo vzduchu a boli
    // posunuté oproti oknám.
    private static void AppendBalconies(FastSurface st, BuildingData b, float y0, float y1, Color tint)
    {
        var fp = b.Footprint;
        int n = fp.Length;
        const float Module = 3f;        // rovnaké ako UV stien a facade.gdshader
        int floors = Mathf.FloorToInt((y1 - y0) / Module);
        if (floors < 2) return;

        const float WinU = 0.52f;       // stred okna v module (rovnaké ako shader)
        const float SillV = 0.52f;      // spodok okna od vrchu modulu
        const float HalfW = 1.05f;      // šírka balkóna 2,1 m
        const float HalfD = 0.55f;      // hĺbka 1,1 m
        const float RailH = 0.98f;
        Color slabCol = Masked(tint.Darkened(0.10f), 0f);
        Color railCol = new Color(0.42f, 0.44f, 0.46f, 0f);
        int total = 0;
        float dist = 0f;                // rovnaký obvodový beh ako UV.x stien

        for (int i = 0; i < n; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            float len = a.DistanceTo(c);
            if (len < 0.05f) continue;
            if (len < 2f * HalfW + 1.0f) { dist += len; continue; }
            Vector2 dir = (c - a) / len;
            Vector2 nrm = new(-dir.Y, dir.X);
            Vector2 mid = (a + c) * 0.5f;
            if (nrm.Dot(mid - b.Center) < 0) nrm = -nrm; // smerom von z budovy
            float angle = Mathf.Atan2(dir.Y, dir.X);

            // balkóny sedia na stredoch okien svetového modulu (m + WinU) * 3
            int m0 = Mathf.CeilToInt((dist + HalfW + 0.2f) / Module - WinU);
            for (int m = m0; ; m++)
            {
                float u = (m + WinU) * Module - dist;
                if (u + HalfW > len - 0.2f) break;
                Vector2 wallPt = a + dir * u;
                for (int f = 1; f < floors && total < 6000; f++)
                {
                    // modul f (zdola): y0 + f*3 .. y0+(f+1)*3; spodok okna =
                    // podlažie + (1 - SillV) * Module = 1,44 m
                    float slabTop = y0 + f * Module + (1f - SillV) * Module;
                    var slabC = new Vector3(
                        wallPt.X + nrm.X * (HalfD + 0.02f),
                        slabTop - 0.09f,
                        wallPt.Y + nrm.Y * (HalfD + 0.02f));
                    Box(st, slabC, new Vector3(HalfW, 0.09f, HalfD), angle, slabCol);

                    // zábradlie: zvislé stĺpiky pri vonkajšej hrane + madlo.
                    // Materiál budov je obojstranný (CullMode Disabled), takže
                    // tenké stĺpiky a madlá stačia ako 2 skrížené quady namiesto
                    // plných boxov. Šetrí to ~60 % vrcholov (predtým ~6 M
                    // vrcholov len za balkóny) a zrýchli štart aj render.
                    Vector2 outer = wallPt + nrm * (HalfD * 2f + 0.02f);
                    Vector3 dir3 = new(dir.X, 0f, dir.Y);
                    Vector3 nrm3 = new(nrm.X, 0f, nrm.Y);
                    Vector3 up = Vector3.Up;
                    Vector3 nCross = dir3.Cross(nrm3);
                    if (nCross.Y < 0f) nCross = -nCross;
                    for (int k = 0; k < 5; k++)
                    {
                        float lat = (-1f + 2f * k / 4f) * (HalfW - 0.10f);
                        Vector2 post = outer + dir * lat;
                        var pc = new Vector3(post.X, slabTop + RailH * 0.5f, post.Y);
                        ThinStrip(st, pc, dir3, up, 0.035f, RailH * 0.5f, nCross, railCol);
                        ThinStrip(st, pc, nrm3, up, 0.035f, RailH * 0.5f, dir3, railCol);
                    }
                    var railTop = new Vector3(outer.X, slabTop + RailH, outer.Y);
                    ThinStrip(st, railTop, dir3, up, HalfW, 0.04f, nCross, railCol);
                    ThinStrip(st, railTop, dir3, nrm3, HalfW, 0.045f, up, railCol);
                    // bočné madlá na krajoch dosky (aby nebolo otvorené do strán)
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        Vector2 side = wallPt + dir * (sgn * (HalfW - 0.04f)) + nrm * (HalfD * 0.5f);
                        var sc = new Vector3(side.X, slabTop + RailH * 0.5f, side.Y);
                        ThinStrip(st, sc, nrm3, up, HalfD * 0.5f, RailH * 0.5f, dir3, railCol);
                        ThinStrip(st, sc, nrm3, dir3, HalfD * 0.5f, 0.035f, up, railCol);
                    }
                    total++;
                }
            }
            dist += len;
        }
    }

    /// <summary>Obojstranný tenký pás (jeden quad = 2 trojuholníky) v rovine
    /// osi u a v, so stredom c a normálou n.</summary>
    private static void ThinStrip(FastSurface st, Vector3 c, Vector3 u, Vector3 v,
                                  float halfU, float halfV, Vector3 n, Color col)
    {
        Vector3 a = c - u * halfU - v * halfV;
        Vector3 b = c + u * halfU - v * halfV;
        Vector3 cc = c + u * halfU + v * halfV;
        Vector3 d = c - u * halfU + v * halfV;
        // pridružené diely (zábradlia) nikdy nemajú fasádne okná
        Quad(st, a, b, cc, d, n, Masked(col, 0f));
    }

    private static void Box(FastSurface st, Vector3 center, Vector3 half, float angle, Color col)
    {
        // alpha 0 (maska fasády) dostávajú krabice v stenovom batchi od
        // volajúceho — balkóny, dvere, markízy; na ne shader nekreslí okná.
        // Strešná technika, atika a komín idú do strešného materiálu (alpha 1).
        var rot = new Basis(Vector3.Up, -angle);
        Vector3 P(float x, float y, float z) => center + rot * new Vector3(x * half.X, y * half.Y, z * half.Z);
        var n = rot * Vector3.Up;
        // vrch + spodok
        Quad(st, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), n, col);
        Quad(st, P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), -n, col);
        // boky
        Quad(st, P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), rot * Vector3.Back, col);
        Quad(st, P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), rot * Vector3.Forward, col);
        Quad(st, P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1), rot * Vector3.Right, col);
        Quad(st, P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), rot * Vector3.Left, col);
    }

    // ---------- geometrický reliéf fasády ----------
    /// <summary>Vystúpená rímsa po obvode strechy. Doteraz bola rímsa len
    /// namaľovaný pruh vo farbe steny; teraz je to skutočná geometria, ktorá
    /// láme siluetu budovy a vrhá tieň na stenu.</summary>
    private static void AppendCornice(FastSurface st, BuildingData b, float y0, float y1,
                                      Color tint, int zone)
    {
        var fp = b.Footprint;
        int n = fp.Length;
        float h = y1 - y0;
        if (h < 2.6f || n < 3) return;
        float protrude = zone == 2 ? 0.12f : 0.17f;
        float thick = zone == 1 ? 0.26f : 0.22f;
        var col = Masked(tint.Darkened(0.06f), 0f);
        var under = Masked(tint.Darkened(0.40f), 0f);
        float yb = y1 - thick, yt = y1 + 0.03f;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            float len = a.DistanceTo(c);
            if (len < 0.05f) continue;
            Vector2 dir = (c - a) / len;
            Vector2 nrm = new(-dir.Y, dir.X);
            Vector2 mid = (a + c) * 0.5f;
            if (nrm.Dot(mid - b.Center) < 0) nrm = -nrm;
            Vector2 ao = a + nrm * protrude;
            Vector2 co = c + nrm * protrude;
            Vector3 a0 = new(a.X, yb, a.Y), c0 = new(c.X, yb, c.Y);
            Vector3 a1 = new(a.X, yt, a.Y), c1v = new(c.X, yt, c.Y);
            Vector3 ao0 = new(ao.X, yb, ao.Y), co0 = new(co.X, yb, co.Y);
            Vector3 ao1 = new(ao.X, yt, ao.Y), co1 = new(co.X, yt, co.Y);
            Vector3 outN = new(nrm.X, 0f, nrm.Y);
            // čelná plocha rímsy, spodná (vidno z ulice) a vrchná
            Quad(st, ao0, co0, co1, ao1, outN, col);
            Quad(st, a0, c0, co0, ao0, -Vector3.Up, under);
            Quad(st, a1, c1v, co1, ao1, Vector3.Up, col);
        }
    }

    /// <summary>Zvod dažďa (odkvapová rúra) v rohoch budovy — tenký stĺpik
    /// prilepený k fasáde; dáva zvislú líniu a hĺbku na inak plochej stene.</summary>
    private static void AppendDownpipes(FastSurface st, BuildingData b, float y0, float y1)
    {
        var fp = b.Footprint;
        int n = fp.Length;
        float h = y1 - y0;
        if (h < 3.2f || n < 3) return;
        // vonkajšie normály hrán (rovnaká orientácia ako pri stenách)
        var en = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            float len = a.DistanceTo(c);
            if (len < 0.05f) { en[i] = Vector2.Zero; continue; }
            Vector2 dir = (c - a) / len;
            Vector2 nrm = new(-dir.Y, dir.X);
            if (nrm.Dot((a + c) * 0.5f - b.Center) < 0) nrm = -nrm;
            en[i] = nrm;
        }
        int seed = (int)(b.ObBCenter.X * 0.73f) * 73856093 ^ (int)(b.ObBCenter.Y * 0.91f) * 19349663;
        int start = Mathf.Abs(seed) % n;
        int wanted = b.W * b.D > 220f ? 2 : 1;
        var pipeCol = new Color(0.205f, 0.215f, 0.225f, 0f);
        var capCol = new Color(0.12f, 0.125f, 0.13f, 0f);
        float ya = y0 + 0.55f, yb = y1 - 0.28f;
        if (yb - ya < 1.2f) return;
        int placed = 0;
        for (int k = 0; k < n && placed < wanted; k++)
        {
            int i = (start + k * (n / 2)) % n;
            Vector2 outN = en[(i - 1 + n) % n] + en[i];
            if (outN.LengthSquared() < 0.05f) continue;
            outN = outN.Normalized();
            Vector2 corner = fp[i];
            if (outN.Dot(corner - b.Center) < 0) continue;   // konkávny roh
            Vector2 pos = corner + outN * 0.11f;
            float half = (yb - ya) * 0.5f;
            var ctr = new Vector3(pos.X, ya + half, pos.Y);
            Box(st, ctr, new Vector3(0.055f, half, 0.055f), 0f, pipeCol);
            // objímky (dve) a lievik pod strechou
            float bracketH = y1 - 0.65f;
            Box(st, new Vector3(pos.X, bracketH, pos.Y), new Vector3(0.075f, 0.05f, 0.075f), 0f, capCol);
            Box(st, new Vector3(pos.X, ya + 0.9f, pos.Y), new Vector3(0.075f, 0.05f, 0.075f), 0f, capCol);
            placed++;
        }
    }

    /// <summary>Klimatizačné jednotky na stene (domy, občianske a služby) —
    /// skutočné boxy s mriežkou, ktoré vrhajú tieň a lámu plochú fasádu.</summary>
    private static void AppendWallUnits(FastSurface st, BuildingData b, float y0, float y1, int zone)
    {
        if (zone != 0 && zone != 4 && zone != 5) return;
        var fp = b.Footprint;
        int n = fp.Length;
        float h = y1 - y0;
        if (h < 4.2f || n < 3) return;
        int floors = Mathf.FloorToInt((h - 0.6f) / 3f);
        if (floors < 1) return;
        int seed = (int)(b.ObBCenter.X * 0.47f) * 83492791 ^ (int)(b.ObBCenter.Y * 0.63f) * 2097593;
        var rng = new RandomNumberGenerator { Seed = (ulong)(uint)seed };
        int wanted = zone == 0 ? (h > 6.2f ? 2 : 1) : 2;
        var acCol = new Color(0.58f, 0.59f, 0.57f, 0f);
        var acTop = new Color(0.34f, 0.35f, 0.35f, 0f);
        var grille = new Color(0.14f, 0.15f, 0.16f, 0f);
        const float Module = 3f;
        int placed = 0;
        float dist = 0f;
        for (int i = 0; i < n && placed < wanted; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            float len = a.DistanceTo(c);
            if (len < 2.6f) { dist += len; continue; }
            Vector2 dir = (c - a) / len;
            Vector2 nrm = new(-dir.Y, dir.X);
            Vector2 mid = (a + c) * 0.5f;
            if (nrm.Dot(mid - b.Center) < 0) nrm = -nrm;
            float angle = Mathf.Atan2(dir.Y, dir.X);
            int m0 = Mathf.CeilToInt(dist / Module);
            int m1 = Mathf.FloorToInt((dist + len) / Module) - 1;
            if (m1 < m0) { dist += len; continue; }
            if (rng.Randf() < 0.45f) { dist += len; continue; }
            int m = m0 + Mathf.Abs((int)(rng.Randf() * (m1 - m0 + 1))) % (m1 - m0 + 1);
            int f = Mathf.Abs((int)(rng.Randf() * floors)) % floors;
            float u = (m + 0.5f) * Module - dist;      // stred okenného modulu
            float ud = Mathf.Clamp(u + rng.RandfRange(0.55f, 0.95f), 0.6f, len - 0.6f);
            Vector2 wp = a + dir * ud;
            float y = y0 + f * Module + 1.02f;
            Vector3 ctr = new(wp.X + nrm.X * 0.19f, y, wp.Y + nrm.Y * 0.19f);
            Box(st, ctr, new Vector3(0.42f, 0.30f, 0.17f), angle, acCol);
            // horná krycia lišta a tmavá mriežka na čelnej strane
            Vector3 up = new(0f, 0.31f, 0f);
            Box(st, ctr + up, new Vector3(0.44f, 0.035f, 0.18f), angle, acTop);
            Vector3 outN = new(nrm.X, 0f, nrm.Y);
            Box(st, ctr + outN * 0.175f, new Vector3(0.30f, 0.20f, 0.02f), angle, grille);
            placed++;
            dist += len;
        }
    }

    // ---------- materiály ----------
    /// <summary>Fasáda = ShaderMaterial s procedurálnymi oknami vo svetových
    /// súradniciach (facade.gdshader). Keby shader chýbal, vráti sa starý
    /// StandardMaterial s textúrou fasády, aby hra ostala hrateľná.</summary>
    private static Material ZoneMaterial(int zone, int variant)
    {
        var shader = GD.Load<Shader>("res://Shaders/facade.gdshader");
        if (shader != null)
        {
            var m = new ShaderMaterial { Shader = shader };
            m.SetShaderParameter("zone_kind", zone);
            m.SetShaderParameter("light_variant", variant);
            m.SetShaderParameter("night", Mathf.Clamp(_night, 0f, 1f));
            m.SetShaderParameter("wall_tint", zone switch
            {
                1 => new Color(0.84f, 0.68f, 0.55f),   // paneláky
                0 => new Color(0.91f, 0.88f, 0.80f),   // domy
                3 => new Color(0.86f, 0.80f, 0.68f),   // kostoly
                4 => new Color(0.82f, 0.85f, 0.81f),   // občianske
                2 => new Color(0.62f, 0.64f, 0.66f),   // priemysel
                _ => new Color(0.88f, 0.85f, 0.78f),   // služby
            });
            ApplyWallTextures(m, zone);
            return m;
        }
        return LegacyZoneMaterial(zone, variant);
    }

    /// <summary>Foto PBR textúry steny podľa zóny: omietka (domy, kostoly,
    /// občianske), betón (paneláky, priemysel), tehla (služby).</summary>
    private static void ApplyWallTextures(ShaderMaterial m, int zone)
    {
        string alb = zone switch
        {
            1 or 2 => "concrete_diffuse.jpg",
            5 => "brick.jpg",
            _ => "wall.jpg",
        };
        string nrm = zone switch
        {
            1 or 2 => "concrete_normal.jpg",
            5 => "brick_normal.jpg",
            _ => "wall_normal.jpg",
        };
        string rgh = zone switch
        {
            1 or 2 => "concrete_roughness.jpg",
            5 => "brick_roughness.jpg",
            0 or 3 or 4 => "wall_roughness.jpg",
            _ => "concrete_roughness.jpg",
        };
        var tAlb = BuildingTex(alb);
        if (tAlb == null) return; // bez fototextúry ostane procedurálna omietka
        m.SetShaderParameter("wall_diffuse", tAlb);
        var tNrm = nrm.Length > 0 ? BuildingTex(nrm) : null;
        if (tNrm != null) m.SetShaderParameter("wall_normal", tNrm);
        var tRgh = BuildingTex(rgh);
        if (tRgh != null) m.SetShaderParameter("wall_roughness", tRgh);
        m.SetShaderParameter("wall_tile", zone switch { 2 => 4.0f, 1 => 3.0f, 5 => 2.0f, _ => 2.5f });
        m.SetShaderParameter("photo_mix", tNrm != null ? 1.0f : 0.65f);
    }

    private static StandardMaterial3D LegacyZoneMaterial(int zone, int variant)
    {
        var m = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.92f,
            Metallic = 0.0f,
            // Pôdorysy z OSM nemajú jednotné vinutie (CW aj CCW) — obojstranný
            // materiál je jediná spoľahlivá ochrana, aby sa stena/strecha
            // nevykreslila zvnútra a neostala v nej diera. Cena je len fill rate.
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        m.AlbedoTexture = zone switch
        {
            1 => AssetTextures.PanelFacade(512, new Color(0.84f, 0.68f, 0.55f)),
            0 => AssetTextures.HouseFacade(512, new Color(0.91f, 0.88f, 0.80f)),
            3 => AssetTextures.CivicFacade(512, new Color(0.86f, 0.80f, 0.68f)),
            4 => AssetTextures.CivicFacade(512, new Color(0.82f, 0.85f, 0.81f)),
            2 => AssetTextures.IndustrialFacade(512, new Color(0.62f, 0.64f, 0.66f)),
            _ => AssetTextures.HouseFacade(512, new Color(0.88f, 0.85f, 0.78f)),
        };
        m.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        m.Uv1Triplanar = false;
        // reliéf okenných rámov a škár (Sobel zo svetlosti fasády) — bez neho
        // vyzerala fasáda ako namaľovaná na skle
        m.NormalEnabled = true;
        m.NormalTexture = AssetTextures.NormalFromAlbedo(m.AlbedoTexture, 1.4f);
        m.NormalScale = 0.8f;
        // sklo je hladké, omietka matná — odvodené zo svetlosti fasády
        m.RoughnessTexture = AssetTextures.RoughnessFromAlbedo(m.AlbedoTexture);
        m.Roughness = 1.0f;
        // emisia okien: v noci fasády ožijú teplými oknami (SetNight)
        m.EmissionEnabled = true;
        m.Emission = Colors.White;
        // Multiply = emisný štítok (okná) krát farba; Add by pripočítal bielu
        // k celej stene a fasády by v noci vyhoreli do biela
        m.EmissionOperator = BaseMaterial3D.EmissionOperatorEnum.Multiply;
        m.EmissionTexture = zone switch
        {
            1 => AssetTextures.PanelEmission(512, variant),
            0 => AssetTextures.HouseEmission(512, variant),
            3 => AssetTextures.CivicEmission(512, variant),
            4 => AssetTextures.CivicEmission(512, variant),
            2 => AssetTextures.IndustrialEmission(512, variant),
            _ => AssetTextures.HouseEmission(512, variant),
        };
        m.EmissionEnergyMultiplier = 0f;
        return m;
    }

    /// <summary>Plochá strecha: neutrálny šedý štrk, farbu riešia vertex farby
    /// (šedý betón, atika, technika).</summary>
    private static StandardMaterial3D RoofMaterial(int zone)
    {
        // foto štrk zo strechy (Data/buildings), inak procedurálny štrk
        var photo = BuildingTex("gravel.jpg");
        var tex = photo ?? AssetTextures.RoofTexture(256, 70 + zone);
        var photoN = photo != null ? BuildingTex("gravel_normal.jpg") : null;
        var nrm = photoN ?? AssetTextures.NormalFromAlbedo(tex, 1.5f);
        var m = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.94f,
            Metallic = 0.0f,
            AlbedoTexture = tex,
            NormalEnabled = nrm != null,
            NormalTexture = nrm,
            NormalScale = 0.65f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var photoR = photo != null ? BuildingTex("gravel_roughness.jpg") : null;
        if (photoR != null)
        {
            m.RoughnessTexture = photoR;
            m.Roughness = 1.0f;
        }
        m.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        return m;
    }

    /// <summary>Šikmá strecha: tmavá červeno-hnedá škridlová krytina — neutrálna
    /// textúra škridiel × vertex tint (tmavý červeno-hnedý odtieň svahov).</summary>
    private static StandardMaterial3D PitchedRoofMaterial(int zone)
    {
        // foto škridlová krytina zo súboru roof_tile (Data/buildings)
        var photo = BuildingTex("roof_tile.jpg");
        var tex = photo ?? AssetTextures.TileRoofTexture(256, 73 + zone);
        var photoN = photo != null ? BuildingTex("roof_tile_normal.jpg") : null;
        var nrm = photoN ?? AssetTextures.NormalFromAlbedo(tex, 2.2f);
        var m = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.80f,
            Metallic = 0.0f,
            AlbedoTexture = tex,
            NormalEnabled = nrm != null,
            NormalTexture = nrm,
            NormalScale = 1.0f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var photoR = photo != null ? BuildingTex("roof_tile_roughness.jpg") : null;
        if (photoR != null)
        {
            m.RoughnessTexture = photoR;
            m.Roughness = 1.0f;
        }
        m.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        return m;
    }
}
