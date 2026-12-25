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
    // strechy nemajú emisiu — držia sa po jednej na zónu a bunku (nie 3× variant)
    private static readonly Dictionary<(int Zone, int Cx, int Cz), Batch> RoofBatches = new();
    // Materiály prevzorkované podľa zóny a variantu emisie okien — držia sa
    // staticky, aby ich SetNight() mohol v noci rozsvietiť bez prerábania sveta.
    private static readonly StandardMaterial3D[] ZoneMats = new StandardMaterial3D[6 * EmissionVariants];
    private static readonly StandardMaterial3D[] RoofMats = new StandardMaterial3D[6];
    private static readonly float[] VariantEnergy = { 1.0f, 0.92f, 0.82f };
    private static float _night = -1f;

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
    /// Volá Main.ApplyDayPhase(); emisná mapa je súčasť povrchu fasády,
    /// takže nepribúda ani jeden draw call.</summary>
    public static void SetNight(float night)
    {
        night = Mathf.Clamp(night, 0f, 1f);
        if (Mathf.Abs(night - _night) < 0.002f) return;
        _night = night;
        for (int z = 0; z < 6; z++)
            for (int v = 0; v < EmissionVariants; v++)
            {
                int idx = z * EmissionVariants + v;
                if (ZoneMats[idx] != null)
                    ZoneMats[idx].EmissionEnergyMultiplier = night * 1.65f * VariantEnergy[v];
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
            var roofBatch = GetRoofBatch(zone, b.ObBCenter);
            Color tint = palette[(built + zone) % palette.Length];
            AppendWalls(batch.Walls, b, baseY, topY, tint, collisionFaces);
            // vstup: portál, schod a strieška na najdlhšej stene (nie pri halách)
            if (zone != 2 && b.W > 4.5f && b.D > 4.5f) AppendEntrance(batch.Walls, b, baseY, tint);
            // Domy a kostoly majú šikmú strechu len vtedy, keď sa OBB strecha
            // naozaj zmestí na pôdorys (plocha pôdorysu / OBB > 0,68). Inak
            // (L-kové krídla) by strecha visela nad dvorom — taká budova
            // dostane plochú strechu s atikou.
            float fill = b.W * b.D > 1f ? FootArea(b) / (b.W * b.D) : 0f;
            bool pitched = zone == 0 || zone == 3;
            if (pitched && fill >= 0.75f)
            {
                // takmer obdĺžnikový dom: sedlo/valba s presahom a rímsou
                float rh = AppendPitchedRoof(roofBatch.Roofs, b, topY, zone == 3 ? 0.55f : 0.42f);
                AppendChimney(roofBatch.Roofs, b, topY, rh);
            }
            else if (pitched)
            {
                // L-kové a inak členité domy: šikmá strecha z výškovej funkcie
                // vzdialenosti od pôdorysu (valba) — OBB strecha by visela nad dvorom
                AppendTentRoof(roofBatch.Roofs, b, topY, zone == 3 ? 0.55f : 0.42f);
            }
            else
            {
                AppendFlatRoof(roofBatch.Roofs, b, topY, zone == 1 || zone >= 4);
                AppendRoofProps(roofBatch.Roofs, b, topY, zone);
            }
            // strojovňa výťahu na vysokých panelákoch
            if (zone == 1 && hh >= 15f) AppendMachineRoom(roofBatch.Roofs, b, topY);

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
    // Stena sa skladá z pásov: tmavý sokel (0,55 m), mach pri päte (zelenkastá
    // škvrna vytrácajúca sa do ~1 m nad terénom), hlavná fasáda, špinavý pás
    // pod rímsou a svetlá rímsa pod strechou. Každá stena má navyše jemný
    // náhodný odtieň, aby fasády neboli všetky z jednej farby. Je to len
    // rozdelenie quadu, takže detail nestojí ani jeden draw call navyše —
    // farba sa násobí s fasádnou textúrou.
    private static void AppendWalls(FastSurface st, BuildingData b, float y0, float y1,
                                    Color tint, List<Vector3> collision)
    {
        var fp = b.Footprint;
        int n = fp.Length;
        float dist = 0;
        float plinth = Mathf.Min(0.55f, (y1 - y0) * 0.22f);
        float cornice = Mathf.Min(0.24f, (y1 - y0) * 0.12f);
        var plinthCol = new Color(0.22f, 0.20f, 0.175f);
        var corniceCol = tint.Lightened(0.10f);
        // deterministický generátor zvetrávania — rovnaká budova = rovnaké škvrny
        var rng = new RandomNumberGenerator { Seed = (ulong)(uint)((int)(b.ObBCenter.X * 0.31f) * 73856093 ^ (int)(b.ObBCenter.Y * 0.57f) * 19349663) };
        float grimeBand = Mathf.Min(0.85f, (y1 - y0) * 0.16f);   // špina pod rímsou
        const float MossTop = 1.65f;                              // ~1 m nad terénom (y0+0,6)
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
                Mathf.Clamp(tint.B * noise, 0f, 1f));
            // sokel + mach pri päte: zelenkastá škvrna od terénu, hore vynehnáva.
            // Namiesto 6 pásov je jeden quad s plynulým prechodom farieb
            // (vertex colour interpoluje) — šetrí vrcholy aj čas stavby.
            WallStrip(st, a, c, y0, y0 + plinth, y0, u0, u1, nrm, plinthCol);
            float mg0 = y0 + plinth, mg1 = y0 + 0.6f + MossTop;
            WallStripGrad(st, a, c, mg0, mg1, y0, u0, u1, nrm,
                wallCol.Lerp(moss, 0.50f), wallCol);
            // hlavná fasáda + plynulý pás špiny pod rímsou
            WallStrip(st, a, c, mg1, y1 - cornice - grimeBand, y0, u0, u1, nrm, wallCol);
            var grime = wallCol.Darkened(0.22f);
            WallStripGrad(st, a, c, y1 - cornice - grimeBand, y1 - cornice, y0, u0, u1, nrm, wallCol, grime);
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

    /// <summary>Zvislý pás steny medzi dvoma výškami; V je od základne budovy,
    /// aby sokel, rímsa aj okná sedeli na spoločnej 3 m mriežke.</summary>
    private static void WallStrip(FastSurface st, Vector2 a, Vector2 c, float ya, float yb,
                                  float baseY, float u0, float u1, Vector3 nrm, Color col)
    {
        var pa = new Vector3(a.X, ya, a.Y);
        var pb = new Vector3(c.X, ya, c.Y);
        var pc = new Vector3(c.X, yb, c.Y);
        var pd = new Vector3(a.X, yb, a.Y);
        Quad(st, pa, pb, pc, pd, nrm, u0, u1, (ya - baseY) / 3f, (yb - baseY) / 3f, col);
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
        Vector2 ta = new(u0, v1), tb = new(u1, v1), tc = new(u1, v0), td = new(u0, v0);
        st.AddQuad(pa, pb, pc, pd, nrm, ta, tb, tc, td, colBottom, colBottom, colTop, colTop);
    }

    private static void Quad(FastSurface st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n,
                             float u0, float u1, float v0, float v1, Color tint)
    {
        // a=bl, b=br, c=tr, d=tl
        // Godot berie prednú stranu CW: kríž (b−a)×(c−a) musí ukazovať PROTI normále.
        // AddQuad vinutie sám otočí podľa normály a zdieľa 4 vrcholy (6 indexov).
        Vector2 ta = new(u0, v1), tb = new(u1, v1), tc = new(u1, v0), td = new(u0, v0);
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
        Vert(st, a, n, new Vector2(a.X * 0.18f, a.Z * 0.18f), col);
        Vert(st, b, n, new Vector2(b.X * 0.18f, b.Z * 0.18f), col);
        Vert(st, c, n, new Vector2(c.X * 0.18f, c.Z * 0.18f), col);
    }

    private static void RoofQuad(FastSurface st, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                                 Vector3 hint, Color col)
    {
        RoofTri(st, a, b, c, hint, col);
        RoofTri(st, a, c, d, hint, col);
    }

    /// <summary>
    /// Sedlová alebo valbová strecha nad OBB pôdorysom, s presahom 0,35 m a
    /// zvislou rímsou. Predĺžené domy dostanú sedlo (štíty), štvorcové valbu.
    /// Vracia výšku hrebeňa nad stenou.
    /// </summary>
    private static float AppendPitchedRoof(FastSurface st, BuildingData b, float y, float ratio)
    {
        float ov = 0.35f;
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

        var plain = new Color(0.20f, 0.065f, 0.035f);
        var shade = new Color(0.13f, 0.045f, 0.026f);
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

    /// <summary>Technika na plochej streche: klimatizácie, odvzdušnenie, anténa.</summary>
    private static void AppendRoofProps(FastSurface st, BuildingData b, float y, int zone)
    {
        var rng = new RandomNumberGenerator { Seed = (ulong)(uint)((int)(b.ObBCenter.X * 0.29f) * 83492791 ^ (int)(b.ObBCenter.Y * 0.43f) * 2097593) };
        var rot = new Basis(Vector3.Up, -b.Angle);
        Vector3 W(float lx, float ly, float lz) => new Vector3(b.ObBCenter.X, 0, b.ObBCenter.Y) + rot * new Vector3(lx, ly, lz);
        float lxMax = Mathf.Max(0.4f, b.W * 0.5f - 1.5f);
        float lzMax = Mathf.Max(0.4f, b.D * 0.5f - 1.5f);
        int units = zone == 2 ? 3 : (b.W * b.D > 260f ? 2 : 1);
        for (int i = 0; i < units; i++)
        {
            float lx = rng.RandfRange(-lxMax, lxMax), lz = rng.RandfRange(-lzMax, lzMax);
            var c = W(lx, y + 0.50f, lz);
            var ac = new Color(0.36f, 0.37f, 0.40f);
            Box(st, c, new Vector3(1.15f, 0.78f, 0.92f), b.Angle, ac);
            Box(st, c + new Vector3(0, 0.42f, 0), new Vector3(0.82f, 0.08f, 0.64f), b.Angle, new Color(0.070f, 0.074f, 0.082f));
        }
        // odvzdušňovacie potrubia
        for (int i = 0; i < 2; i++)
        {
            float lx = rng.RandfRange(-lxMax, lxMax), lz = rng.RandfRange(-lzMax, lzMax);
            Box(st, W(lx, y + 0.55f, lz), new Vector3(0.14f, 1.10f, 0.14f), b.Angle, new Color(0.22f, 0.23f, 0.25f));
        }
        // anténny stožiar
        if (rng.Randf() < 0.55f)
        {
            float lx = rng.RandfRange(-lxMax, lxMax), lz = rng.RandfRange(-lzMax, lzMax);
            Box(st, W(lx, y + 1.30f, lz), new Vector3(0.06f, 2.60f, 0.06f), b.Angle, new Color(0.070f, 0.074f, 0.082f));
            Box(st, W(lx, y + 1.95f, lz), new Vector3(0.62f, 0.04f, 0.04f), b.Angle, new Color(0.070f, 0.074f, 0.082f));
            Box(st, W(lx, y + 2.25f, lz), new Vector3(0.42f, 0.04f, 0.04f), b.Angle, new Color(0.070f, 0.074f, 0.082f));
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
        Box(st, door, new Vector3(1.25f, 2.20f, 0.10f), angle, new Color(0.022f, 0.018f, 0.015f));
        // rám dverí
        Box(st, door + new Vector3(0, 0.0f, 0), new Vector3(1.45f, 2.36f, 0.04f), angle, tint.Darkened(0.20f));
        // schod a strieška
        Vector3 step = new(mid.X + nrm.X * 0.45f, y0 + 0.08f, mid.Y + nrm.Y * 0.45f);
        Box(st, step, new Vector3(1.85f, 0.16f, 0.90f), angle, new Color(0.24f, 0.22f, 0.19f));
        Vector3 canopy = new(mid.X + nrm.X * 0.42f, y0 + 2.55f, mid.Y + nrm.Y * 0.42f);
        Box(st, canopy, new Vector3(1.95f, 0.12f, 0.95f), angle, tint.Darkened(0.22f));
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
        if (idx == null || idx.Length < 3) { AppendFlatRoof(st, b, y, false); return; }
        float rh = Mathf.Clamp(Mathf.Min(b.W, b.D) * ratio, 1.0f, 5.0f);
        float slope = rh / Mathf.Max(0.5f, Mathf.Min(b.W, b.D) * 0.5f);
        var plain = new Color(0.20f, 0.065f, 0.035f);
        var shade = new Color(0.13f, 0.045f, 0.026f);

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
        var col = new Color(0.125f, 0.125f, 0.14f);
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
        var pcol = new Color(0.36f, 0.32f, 0.25f);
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
            Box(st, capC, new Vector3(len * 0.5f + t, 0.03f, t + 0.03f), ang, new Color(0.49f, 0.45f, 0.38f));
        }
    }

    /// <summary>Strojovňa výťahu, vetracie šachty a vstup na strechu paneláku.</summary>
    private static void AppendMachineRoom(FastSurface st, BuildingData b, float y)
    {
        float h = y + 0.14f;
        var rot = new Basis(Vector3.Up, -b.Angle);
        Vector3 W(float lx, float ly, float lz) => new Vector3(b.ObBCenter.X, 0, b.ObBCenter.Y) + rot * new Vector3(lx, ly, lz);
        float lx = Mathf.Clamp(b.W * 0.18f, 1.2f, b.W * 0.5f - 2.0f);
        if (lx < 0.6f) { lx = 0f; }
        var con = new Color(0.42f, 0.39f, 0.32f);
        var c = W(lx, h + 1.30f, -Mathf.Min(1.5f, b.D * 0.18f));
        Box(st, c, new Vector3(1.75f, 1.30f, 1.35f), b.Angle, con);
        // plochá strieška strojovne + dvere
        Box(st, c + new Vector3(0, 1.36f, 0), new Vector3(1.90f, 0.06f, 1.50f), b.Angle, new Color(0.09f, 0.09f, 0.095f));
        var door = W(lx, h + 0.95f, -Mathf.Min(1.5f, b.D * 0.18f) + 1.36f);
        Box(st, door, new Vector3(0.55f, 0.95f, 0.04f), b.Angle, new Color(0.052f, 0.056f, 0.060f));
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
        const float Module = 3f;        // rovnaké ako UV stien a AssetTextures
        int floors = Mathf.FloorToInt((y1 - y0) / Module);
        if (floors < 2) return;

        const float WinU = 0.52f;       // stred okna v module
        const float SillV = 0.52f;      // spodok okna od vrchu modulu
        const float HalfW = 1.05f;      // šírka balkóna 2,1 m
        const float HalfD = 0.55f;      // hĺbka 1,1 m
        const float RailH = 0.98f;
        Color slabCol = tint.Darkened(0.10f);
        Color railCol = new(0.42f, 0.44f, 0.46f);
        int total = 0;

        for (int i = 0; i < n; i++)
        {
            Vector2 a = fp[i], c = fp[(i + 1) % n];
            float len = a.DistanceTo(c);
            if (len < 2f * HalfW + 1.0f) continue;
            Vector2 dir = (c - a) / len;
            Vector2 nrm = new(-dir.Y, dir.X);
            Vector2 mid = (a + c) * 0.5f;
            if (nrm.Dot(mid - b.Center) < 0) nrm = -nrm; // smerom von z budovy
            float angle = Mathf.Atan2(dir.Y, dir.X);

            for (float u = WinU * Module; u + HalfW < len; u += Module)
            {
                if (u - HalfW < 0.2f) continue;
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
        Quad(st, a, b, cc, d, n, 0f, 1f, 0f, 1f, col);
    }

    private static void Box(FastSurface st, Vector3 center, Vector3 half, float angle, Color col)
    {
        var rot = new Basis(Vector3.Up, -angle);
        Vector3 P(float x, float y, float z) => center + rot * new Vector3(x * half.X, y * half.Y, z * half.Z);
        var n = rot * Vector3.Up;
        // vrch + spodok
        Quad(st, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), n, 0, 1, 0, 1, col);
        Quad(st, P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), -n, 0, 1, 0, 1, col);
        // boky
        Quad(st, P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), rot * Vector3.Back, 0, 1, 0, 1, col);
        Quad(st, P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), rot * Vector3.Forward, 0, 1, 0, 1, col);
        Quad(st, P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1), rot * Vector3.Right, 0, 1, 0, 1, col);
        Quad(st, P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), rot * Vector3.Left, 0, 1, 0, 1, col);
    }

    // ---------- materiály ----------
    private static StandardMaterial3D ZoneMaterial(int zone, int variant)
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

    private static StandardMaterial3D RoofMaterial(int zone)
    {
        var tex = AssetTextures.RoofTexture(256, 70 + zone);
        var nrm = AssetTextures.NormalFromAlbedo(tex, 1.9f);
        var m = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.88f,
            AlbedoTexture = tex,
            NormalEnabled = nrm != null,
            NormalTexture = nrm,
            NormalScale = 0.85f,
            // pri --dbgroof: ploché farby bez osvetlenia, aby bolo vidno,
            // ktorý trojuholník patrí ktorému dielu strechy
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        m.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        return m;
    }
}
