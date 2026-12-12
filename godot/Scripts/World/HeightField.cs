using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Výškový model terénu: SRTM DEM (R=high byte, G=low byte), korekcia z OSM
/// bodov <c>ele=</c>, koryto Váhu, koridor trasy a mostová rampa.
/// Port src/world/height.js — rovnaké konštanty, rovnaké poradie výpočtu.
/// </summary>
public sealed class HeightField
{
    public readonly OsmMap Map;
    public readonly RoutePath Route;

    // hranice sveta = bbox ± 400 m (computeBounds)
    public Vector4 Bounds; // x0, z0, x1, z1

    private float[] _dem;
    private int _demW, _demH;

    private int _eleN;
    private float[] _elePx = Array.Empty<float>();
    private float[] _elePz = Array.Empty<float>();
    private float[] _eleR = Array.Empty<float>();
    private float[] _eleA = Array.Empty<float>();

    // vodné vzorky + mriežka
    private readonly List<float> _wpx = new(), _wpz = new(), _whw = new();
    private readonly List<bool> _wbig = new();
    private float _wgCs;
    private int _wgNx, _wgNz;
    private int[] _wgHead = Array.Empty<int>(), _wgNext = Array.Empty<int>();

    // profil trasy (most)
    private float[] _routeY = Array.Empty<float>();
    private bool _roadsReady;
    private int _rgNx, _rgNz;
    private float _rgCs;
    private int[] _rgHead = Array.Empty<int>(), _rgNext = Array.Empty<int>();
    private float[] _rgY = Array.Empty<float>();
    private float[] _rgDeck = Array.Empty<float>();
    private readonly int[] _rgIds = new int[GameConfig.RouteSamples / 2 + 2];

    public float DeckY;
    private float[] _roundC; // x,z,r,y

    private float[] _meshGrid;
    public bool MeshReady { get; private set; }

    // simplex
    private readonly byte[] _sxP = new byte[512];
    private static readonly float[] SxG = { 1, 1, -1, 1, 1, -1, -1, -1, 1, 0, -1, 0, 0, 1, 0, -1 };

    public HeightField(OsmMap map, RoutePath route)
    {
        Map = map;
        Route = route;
        BuildSimplexPerm();
        ComputeBounds();
        LoadDem();
        BuildElevModel();
        PruneWaterLines();
        BuildWaterSamples();
        BuildRouteProfile();
        BuildRoundHeights();
    }

    public void ComputeBounds()
    {
        var b = Map.Bbox;
        Bounds = new Vector4(b[0] - GameConfig.BoundsPadding, b[1] - GameConfig.BoundsPadding,
                             b[2] + GameConfig.BoundsPadding, b[3] + GameConfig.BoundsPadding);
    }

    public float Width => Bounds.Z - Bounds.X;
    public float Depth => Bounds.W - Bounds.Y;
    public float CellW => Width / GameConfig.TerrainSegments;
    public float CellD => Depth / GameConfig.TerrainSegments;

    // ---------- DEM ----------
    private void LoadDem()
    {
        const string path = "res://Data/terrain/hlohovec_dem.png";
        Image img = null;
        byte[] bytes = FileAccess.GetFileAsBytes(path);
        if (bytes != null && bytes.Length > 0)
        {
            var raw = new Image();
            if (raw.LoadPngFromBuffer(bytes) == Error.Ok) img = raw;
        }
        // v exporte je surové PNG nahradené importovanou textúrou
        if (img == null) img = GD.Load<Texture2D>(path)?.GetImage();
        if (img == null)
        {
            GD.PushWarning($"[DEM] chýba {path} — terén bez SRTM podkladu");
            return;
        }
        _demW = img.GetWidth();
        _demH = img.GetHeight();
        if (_demW != GameConfig.DemSize || _demH != GameConfig.DemSize)
            GD.PushWarning($"[DEM] rozmer {_demW}x{_demH} != {GameConfig.DemSize}");

        const float baseAlt = 130.0f - GameConfig.EleDatum; // meta.base - datum
        const float scale = 0.1f;
        _dem = new float[_demW * _demH];
        float lo = float.MaxValue, hi = float.MinValue;
        for (int y = 0; y < _demH; y++)
        {
            for (int x = 0; x < _demW; x++)
            {
                Color c = img.GetPixel(x, y);
                int q = Mathf.RoundToInt(c.R * 255f) * 256 + Mathf.RoundToInt(c.G * 255f);
                float v = baseAlt + q * scale;
                _dem[y * _demW + x] = v;
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
        }
        GD.Print($"[DEM] SRTM {_demW}x{_demH}, herná Y {lo:F1}..{hi:F1} m");
    }

    public float DemAt(float x, float z)
    {
        if (_dem == null) return 0f;
        float x0 = Bounds.X, z0 = Bounds.Y;
        float cw = Width / (_demW - 1), cd = Depth / (_demH - 1);
        float fx = (x - x0) / cw, fz = (z - z0) / cd;
        fx = Mathf.Clamp(fx, 0, _demW - 1.001f);
        fz = Mathf.Clamp(fz, 0, _demH - 1.001f);
        int ix = (int)fx, iz = (int)fz;
        float u = fx - ix, v = fz - iz;
        float a = _dem[iz * _demW + ix], b = _dem[iz * _demW + ix + 1];
        float c = _dem[(iz + 1) * _demW + ix], d = _dem[(iz + 1) * _demW + ix + 1];
        return (a + (c - a) * v) * (1 - u) + (b + (d - b) * v) * u;
    }

    // ---------- OSM ele korekcie ----------
    public static float BumpK(float d2, float radius)
    {
        float q = 1f - d2 / (radius * radius);
        if (q <= 0) return 0f;
        float q2 = q * q;
        return q2 * q2 * (4 * q + 1);
    }

    private void BuildElevModel()
    {
        var ok = new List<ElevPoint>();
        foreach (var p in Map.Elev)
            if (p.Elevation > GameConfig.EleFloor && p.Elevation < GameConfig.EleCeil) ok.Add(p);
        if (ok.Count > 2)
        {
            var sorted = new List<float>();
            foreach (var p in ok) sorted.Add(p.Elevation);
            sorted.Sort();
            float med = sorted[sorted.Count >> 1];
            ok.RemoveAll(p => Math.Abs(p.Elevation - med) > GameConfig.EleOutlier);
        }
        _eleN = ok.Count;
        if (_eleN == 0) return;
        _elePx = new float[_eleN]; _elePz = new float[_eleN];
        _eleR = new float[_eleN]; _eleA = new float[_eleN];
        var b = new double[_eleN];
        for (int i = 0; i < _eleN; i++)
        {
            _elePx[i] = ok[i].Pos.X; _elePz[i] = ok[i].Pos.Y;
            _eleR[i] = GameConfig.EleRadius;
            b[i] = (ok[i].Elevation - GameConfig.EleDatum) - DemAt(_elePx[i], _elePz[i]);
        }
        var K = new double[_eleN, _eleN];
        for (int i = 0; i < _eleN; i++)
            for (int j = 0; j < _eleN; j++)
            {
                float dx = _elePx[j] - _elePx[i], dz = _elePz[j] - _elePz[i];
                K[i, j] = BumpK(dx * dx + dz * dz, _eleR[j]);
            }
        var M = new double[_eleN, _eleN + 1];
        for (int i = 0; i < _eleN; i++)
        {
            for (int j = 0; j < _eleN; j++)
            {
                double s = 0;
                for (int k = 0; k < _eleN; k++) s += K[k, i] * K[k, j];
                M[i, j] = s;
            }
            double t = 0;
            for (int k = 0; k < _eleN; k++) t += K[k, i] * b[k];
            M[i, _eleN] = t;
        }
        double tr = 0;
        for (int i = 0; i < _eleN; i++) tr += M[i, i];
        double lam = tr * 1e-7;
        for (int i = 0; i < _eleN; i++) M[i, i] += lam;
        for (int c = 0; c < _eleN; c++)
        {
            int piv = c;
            for (int r = c; r < _eleN; r++) if (Math.Abs(M[r, c]) > Math.Abs(M[piv, c])) piv = r;
            if (piv != c)
                for (int k = c; k <= _eleN; k++) (M[c, k], M[piv, k]) = (M[piv, k], M[c, k]);
            double d = M[c, c];
            if (Math.Abs(d) < 1e-9) continue;
            for (int k = c; k <= _eleN; k++) M[c, k] /= d;
            for (int r = 0; r < _eleN; r++)
            {
                if (r == c) continue;
                double f = M[r, c];
                if (f == 0) continue;
                for (int k = c; k <= _eleN; k++) M[r, k] -= f * M[c, k];
            }
        }
        for (int i = 0; i < _eleN; i++) _eleA[i] = (float)M[i, _eleN];
        GD.Print($"[výšky] OSM ele: {Map.Elev.Count} uzlov -> {_eleN} použitých");
    }

    public float OsmElevAt(float x, float z)
    {
        float s = 0;
        for (int i = 0; i < _eleN; i++)
        {
            float c = _eleA[i];
            if (c > -0.02f && c < 0.02f) continue;
            float dx = x - _elePx[i], dz = z - _elePz[i], d2 = dx * dx + dz * dz, r = _eleR[i];
            if (d2 < r * r) s += c * BumpK(d2, r);
        }
        return Mathf.Clamp(s, -GameConfig.EleMaxFix, GameConfig.EleMaxFix);
    }

    // ---------- simplex ----------
    private void BuildSimplexPerm()
    {
        long s = 1337;
        var p = new byte[256];
        for (int i = 0; i < 256; i++) p[i] = (byte)i;
        float Rnd()
        {
            s = (s * 1103515245 + 12345) & 0x7fffffff;
            return s / (float)0x7fffffff;
        }
        for (int i = 255; i > 0; i--)
        {
            int j = (int)(Rnd() * (i + 1));
            (p[i], p[j]) = (p[j], p[i]);
        }
        for (int i = 0; i < 512; i++) _sxP[i] = p[i & 255];
    }

    public float SxNoise(float x, float z)
    {
        const float F = 0.3660254037844386f, G = 0.21132486540518713f;
        float s = (x + z) * F;
        int i = Mathf.FloorToInt(x + s), j = Mathf.FloorToInt(z + s);
        float t = (i + j) * G, x0 = x - (i - t), z0 = z - (j - t);
        int i1 = x0 > z0 ? 1 : 0, j1 = x0 > z0 ? 0 : 1;
        float x1 = x0 - i1 + G, z1 = z0 - j1 + G, x2 = x0 - 1 + 2 * G, z2 = z0 - 1 + 2 * G;
        int ii = i & 255, jj = j & 255;
        float n = 0;
        float t0 = 0.5f - x0 * x0 - z0 * z0;
        if (t0 > 0) { t0 *= t0; int g = (_sxP[ii + _sxP[jj]] & 7) * 2; n += t0 * t0 * (SxG[g] * x0 + SxG[g + 1] * z0); }
        float t1 = 0.5f - x1 * x1 - z1 * z1;
        if (t1 > 0) { t1 *= t1; int g = (_sxP[ii + i1 + _sxP[jj + j1]] & 7) * 2; n += t1 * t1 * (SxG[g] * x1 + SxG[g + 1] * z1); }
        float t2 = 0.5f - x2 * x2 - z2 * z2;
        if (t2 > 0) { t2 *= t2; int g = (_sxP[ii + 1 + _sxP[jj + 1]] & 7) * 2; n += t2 * t2 * (SxG[g] * x2 + SxG[g + 1] * z2); }
        return 70f * n;
    }

    public static float Smooth01(float t)
    {
        t = Mathf.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public float TerrainRelief(float x, float z)
        => SxNoise(x * GameConfig.TerrainDetailFreq + 3.7f, z * GameConfig.TerrainDetailFreq - 1.2f) * 0.35f;

    public float LandAt(float x, float z) => DemAt(x, z) + OsmElevAt(x, z) + TerrainRelief(x, z);

    // ---------- voda ----------
    private float ValleyFloor(float x, float z, float r1, float r2)
    {
        float lo = DemAt(x, z);
        for (int i = 0; i < 8; i++)
        {
            float a = i * 0.7853981634f;
            float dx = Mathf.Cos(a), dz = Mathf.Sin(a);
            float v = DemAt(x + dx * r1, z + dz * r1);
            if (v < lo) lo = v;
            v = DemAt(x + dx * r2, z + dz * r2);
            if (v < lo) lo = v;
        }
        return lo;
    }

    public void PruneWaterLines()
    {
        if (_dem == null) return;
        var kept = new List<WaterLine>();
        int cutRuns = 0, cutPts = 0;
        foreach (var line in Map.Water)
        {
            int n = line.Points.Count;
            if (n < 2) continue;
            bool big = line.Width >= 10;
            float tol = big ? GameConfig.RiverValley : GameConfig.RiverValleyStream;
            var run = new List<Vector2>();
            var bestRun = new List<Vector2>();
            foreach (var p in line.Points)
            {
                if (DemAt(p.X, p.Y) - ValleyFloor(p.X, p.Y, 260, 520) < tol) run.Add(p);
                else
                {
                    cutPts++;
                    if (run.Count > bestRun.Count) bestRun = new List<Vector2>(run);
                    run.Clear();
                }
            }
            if (run.Count > bestRun.Count) bestRun = new List<Vector2>(run);
            if (bestRun.Count < 2) { cutRuns++; continue; }
            if (bestRun.Count < n) cutRuns++;
            var nl = new WaterLine { Width = line.Width };
            nl.Points.AddRange(bestRun);
            kept.Add(nl);
        }
        if (cutRuns > 0) GD.Print($"[VODA] {cutRuns} línií s úsekom mimo údolia zahodených ({cutPts} bodov)");
        Map.Water.Clear();
        Map.Water.AddRange(kept);
    }

    public static List<Vector2> ResampleLine(IReadOnlyList<Vector2> pts, float step)
    {
        var outp = new List<Vector2>();
        for (int i = 1; i < pts.Count; i++)
        {
            Vector2 a = pts[i - 1], b = pts[i];
            float len = a.DistanceTo(b);
            if (len < 1e-4f) continue;
            int n = Math.Max(1, Mathf.RoundToInt(len / step));
            for (int k = (i == 1 ? 0 : 1); k <= n; k++) outp.Add(a.Lerp(b, k / (float)n));
        }
        if (outp.Count < 2) outp.AddRange(pts);
        return outp;
    }

    private void BuildWaterSamples()
    {
        _wpx.Clear(); _wpz.Clear(); _whw.Clear(); _wbig.Clear();
        foreach (var line in Map.Water)
        {
            if (line.Points.Count < 2) continue;
            bool big = line.Width >= 10;
            var r = ResampleLine(line.Points, big ? 20 : 14);
            float halfW = big ? line.Width * 0.75f : Mathf.Max(4, line.Width * 0.5f + 3);
            foreach (var p in r)
            {
                _wpx.Add(p.X); _wpz.Add(p.Y); _whw.Add(halfW); _wbig.Add(big);
            }
        }
        int n = _wpx.Count;
        _wgCs = GameConfig.WaterGridReach + 2;
        _wgNx = Mathf.CeilToInt(Width / _wgCs);
        _wgNz = Mathf.CeilToInt(Depth / _wgCs);
        _wgHead = new int[_wgNx * _wgNz];
        Array.Fill(_wgHead, -1);
        _wgNext = new int[n];
        for (int i = 0; i < n; i++)
        {
            int cx = Mathf.Clamp((int)((_wpx[i] - Bounds.X) / _wgCs), 0, _wgNx - 1);
            int cz = Mathf.Clamp((int)((_wpz[i] - Bounds.Y) / _wgCs), 0, _wgNz - 1);
            int c = cz * _wgNx + cx;
            _wgNext[i] = _wgHead[c];
            _wgHead[c] = i;
        }
        GD.Print($"[VODA] {Map.Water.Count} línií, {n} vzoriek hladiny");
    }

    /// <summary>Koryto: vráti delta Y; riverF = vplyv rieky 0..1.</summary>
    public float RiverCarveAt(float x, float z, out float riverF)
    {
        riverF = 0;
        float best = 0;
        int ccx = Mathf.FloorToInt((x - Bounds.X) / _wgCs), ccz = Mathf.FloorToInt((z - Bounds.Y) / _wgCs);
        for (int ax = -1; ax <= 1; ax++)
            for (int az = -1; az <= 1; az++)
            {
                int cx = ccx + ax, cz = ccz + az;
                if (cx < 0 || cz < 0 || cx >= _wgNx || cz >= _wgNz) continue;
                int id = _wgHead[cz * _wgNx + cx];
                while (id >= 0)
                {
                    float dx = _wpx[id] - x, dz = _wpz[id] - z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 < GameConfig.WaterGridReach * GameConfig.WaterGridReach)
                    {
                        float d = Mathf.Sqrt(d2), w = _whw[id];
                        if (_wbig[id])
                        {
                            float t = 1 - Smooth01((d - w) / GameConfig.RiverBank);
                            if (-GameConfig.RiverDepth * t < best) best = -GameConfig.RiverDepth * t;
                            if (t > riverF) riverF = t;
                        }
                        else if (d < w + 40)
                        {
                            float t = 1 - Smooth01((d - w) / 30f);
                            if (-2.2f * t < best) best = -2.2f * t;
                        }
                    }
                    id = _wgNext[id];
                }
            }
        return best;
    }

    public float RiverBedY(float x, float z)
    {
        float land = LandAt(x, z);
        return land + RiverCarveAt(x, z, out _);
    }

    public float RiverWaterY(float x, float z) => RiverBedY(x, z) + GameConfig.RiverWaterLift;

    /// <summary>Štvorcová vzdialenosť k najbližšej vzorke vodnej línie (pre vegetáciu).</summary>
    public float WaterDist2(float x, float z)
    {
        if (_wpx.Count == 0) return 1e18f;
        float best = 1e18f;
        int ccx = Mathf.FloorToInt((x - Bounds.X) / _wgCs), ccz = Mathf.FloorToInt((z - Bounds.Y) / _wgCs);
        for (int ax = -1; ax <= 1; ax++)
            for (int az = -1; az <= 1; az++)
            {
                int cx = ccx + ax, cz = ccz + az;
                if (cx < 0 || cz < 0 || cx >= _wgNx || cz >= _wgNz) continue;
                int id = _wgHead[cz * _wgNx + cx];
                while (id >= 0)
                {
                    float dx = _wpx[id] - x, dz = _wpz[id] - z;
                    float d = dx * dx + dz * dz;
                    if (d < best) best = d;
                    id = _wgNext[id];
                }
            }
        return best;
    }

    // ---------- profil trasy ----------
    private static float[] SmoothBox(float[] src, int w, int passes)
    {
        int n = src.Length;
        var a = (float[])src.Clone();
        var b = new float[n];
        for (int p = 0; p < passes; p++)
        {
            for (int i = 0; i < n; i++)
            {
                float s = 0; int c = 0;
                for (int k = -w; k <= w; k++)
                {
                    int j = i + k;
                    if (j < 0 || j >= n) continue;
                    s += a[j]; c++;
                }
                b[i] = s / c;
            }
            Array.Copy(b, a, n);
        }
        return a;
    }

    private static void LimitGrade(float[] y, float ds)
    {
        float lim = GameConfig.RoadMaxGrade * ds;
        for (int it = 0; it < 24; it++)
        {
            int moved = 0;
            for (int i = 1; i < y.Length; i++)
            {
                float d = y[i] - y[i - 1];
                if (d > lim) { float t = (d - lim) * 0.5f; y[i] -= t; y[i - 1] += t; moved++; }
                else if (d < -lim) { float t = (-d - lim) * 0.5f; y[i] += t; y[i - 1] -= t; moved++; }
            }
            if (moved == 0) break;
        }
    }

    private void BuildRouteProfile()
    {
        int n = GameConfig.RouteSamples;
        float ds = Mathf.Max(0.5f, Route.Length / n);
        _routeY = new float[n + 1];
        for (int i = 0; i <= n; i++)
        {
            Vector2 p = Route.Points[i];
            _routeY[i] = LandAt(p.X, p.Y);
        }
        int win = Mathf.Max(1, Mathf.RoundToInt(GameConfig.ProfileSmooth / ds));
        _routeY = SmoothBox(_routeY, win, 2);
        LimitGrade(_routeY, ds);

        int ia = Mathf.Clamp(Mathf.RoundToInt(Route.BridgeS0 / ds), 0, n);
        int ib = Mathf.Clamp(Mathf.RoundToInt(Route.BridgeS1 / ds), 0, n);
        float dk = Mathf.Max(_routeY[ia], _routeY[ib]) + GameConfig.DeckRise;
        float bedMax = GameConfig.RiverRefY + GameConfig.RiverDepth;
        for (float s2 = Route.BridgeS0 - 20; s2 <= Route.BridgeS1 + 20; s2 += 4)
        {
            int j2 = Mathf.Clamp(Mathf.RoundToInt(s2 / ds), 0, n);
            Vector2 p = Route.Points[j2];
            float by = RiverBedY(p.X, p.Y);
            if (by > bedMax) bedMax = by;
        }
        if (dk < bedMax + GameConfig.RiverClear) dk = bedMax + GameConfig.RiverClear;
        DeckY = dk;
        for (int i = 0; i <= n; i++)
        {
            float b = DeckBlend(i * ds);
            if (b > 0) _routeY[i] += (dk - _routeY[i]) * b;
        }

        // mriežka dotazov na koridor trasy
        _rgCs = GameConfig.CorridorFade + 6;
        _rgNx = Mathf.CeilToInt(Width / _rgCs);
        _rgNz = Mathf.CeilToInt(Depth / _rgCs);
        _rgHead = new int[_rgNx * _rgNz];
        Array.Fill(_rgHead, -1);
        int count = 0;
        for (int i = 0; i <= n; i += 2) _rgIds[count++] = i;
        _rgY = _routeY;
        _rgDeck = new float[n + 1];
        for (int i = 0; i <= n; i++) _rgDeck[i] = DeckBlend(i * ds);
        _rgNext = new int[count];
        for (int k = 0; k < count; k++)
        {
            int i = _rgIds[k];
            Vector2 p = Route.Points[i];
            int cx = Mathf.Clamp((int)((p.X - Bounds.X) / _rgCs), 0, _rgNx - 1);
            int cz = Mathf.Clamp((int)((p.Y - Bounds.Y) / _rgCs), 0, _rgNz - 1);
            int c = cz * _rgNx + cx;
            _rgNext[k] = _rgHead[c];
            _rgHead[c] = k;
        }
        _roadsReady = true;
        GD.Print($"[trasa] {Route.Length:F0} m · most {Route.BridgeS0:F0}..{Route.BridgeS1:F0} m · deck Y {DeckY:F1}");
    }

    private float RoadCorridorAt(float x, float z, out float deck)
    {
        deck = 0;
        if (!_roadsReady) return -1;
        int ccx = Mathf.FloorToInt((x - Bounds.X) / _rgCs), ccz = Mathf.FloorToInt((z - Bounds.Y) / _rgCs);
        float bd = float.MaxValue, by = 0, bestDeck = 0, sy = 0; int sn = 0;
        for (int ax = -1; ax <= 1; ax++)
            for (int az = -1; az <= 1; az++)
            {
                int cx = ccx + ax, cz = ccz + az;
                if (cx < 0 || cz < 0 || cx >= _rgNx || cz >= _rgNz) continue;
                int id = _rgHead[cz * _rgNx + cx];
                while (id >= 0)
                {
                    int i = _rgIds[id];
                    Vector2 p = Route.Points[i];
                    float dx = p.X - x, dz = p.Y - z;
                    float d = dx * dx + dz * dz;
                    if (d < bd - 0.01f || (d < bd + 0.01f && _rgDeck[i] > bestDeck)) { bd = d; by = _rgY[i]; bestDeck = _rgDeck[i]; }
                    if (d <= 25) { sy += _rgY[i]; sn++; }
                    id = _rgNext[id];
                }
            }
        deck = bestDeck;
        if (sn > 1) by = sy / sn;
        return bd < float.MaxValue ? by : float.MinValue;
    }

    public float DeckBlend(float s)
    {
        if (Route.BridgeS1 <= Route.BridgeS0) return 0f;
        float r = GameConfig.RampLength;
        if (s <= Route.BridgeS0 - r || s >= Route.BridgeS1 + r) return 0f;
        if (s >= Route.BridgeS0 && s <= Route.BridgeS1) return 1f;
        if (s < Route.BridgeS0) return Smooth01((s - (Route.BridgeS0 - r)) / r);
        return Smooth01(((Route.BridgeS1 + r) - s) / r);
    }

    private void BuildRoundHeights()
    {
        var rb = Map.Rounds;
        if (rb.Count == 0) return;
        var ph = new float[rb.Count];
        for (int i = 0; i < rb.Count; i++) ph[i] = HeightAtAnalytic(rb[i].Center.X, rb[i].Center.Y);
        _roundC = new float[rb.Count * 4];
        for (int i = 0; i < rb.Count; i++)
        {
            _roundC[i * 4] = rb[i].Center.X;
            _roundC[i * 4 + 1] = rb[i].Center.Y;
            _roundC[i * 4 + 2] = rb[i].Radius;
            _roundC[i * 4 + 3] = ph[i];
        }
    }

    // ---------- analytická výška ----------
    public float HeightAtAnalytic(float x, float z)
    {
        float h = DemAt(x, z) + OsmElevAt(x, z);
        float carve = RiverCarveAt(x, z, out float riverF);
        h += TerrainRelief(x, z) * (1 - 0.8f * riverF);
        h += carve;
        if (_roadsReady)
        {
            float py = RoadCorridorAt(x, z, out _);
            if (py > float.MinValue)
            {
                float d = Mathf.Sqrt(NearestRouteDist2(x, z));
                if (d < GameConfig.CorridorFade)
                {
                    float w = 1 - Smooth01((d - GameConfig.CorridorFlat) / (GameConfig.CorridorFade - GameConfig.CorridorFlat));
                    w *= (1 - riverF);
                    if (w > 0)
                    {
                        float df = py - h;
                        float fix = (df > GameConfig.CorridorMaxFix || df < -GameConfig.CorridorMaxFix)
                            ? GameConfig.CorridorMaxFix / Mathf.Abs(df) : 1f;
                        h += df * w * fix;
                    }
                }
            }
        }
        if (_roundC != null)
        {
            for (int i = 0; i < _roundC.Length; i += 4)
            {
                float dx = x - _roundC[i], dz = z - _roundC[i + 1];
                float d2 = dx * dx + dz * dz;
                float inner = _roundC[i + 2] + 8, rr = inner + 30;
                if (d2 < rr * rr)
                {
                    float t = 1 - Smooth01((Mathf.Sqrt(d2) - inner) / 22f);
                    h += (_roundC[i + 3] - h) * t;
                }
            }
        }
        return h;
    }

    private float NearestRouteDist2(float x, float z)
    {
        // orientačne: najbližší vzorkovaný bod trasy (mriežka koridoru už prešla)
        int best = 0;
        float bd = float.MaxValue;
        for (int i = 0; i <= GameConfig.RouteSamples; i += 4)
        {
            float d = Route.Points[i].DistanceSquaredTo(new Vector2(x, z));
            if (d < bd) { bd = d; best = i; }
        }
        return bd;
    }

    // ---------- mriežka terénu ----------
    public void BuildTerrainGrid()
    {
        int w = GameConfig.TerrainSegments + 1;
        _meshGrid = new float[w * w];
        for (int iz = 0; iz < w; iz++)
        {
            float z = Bounds.Y + CellD * iz;
            for (int ix = 0; ix < w; ix++)
            {
                float x = Bounds.X + CellW * ix;
                _meshGrid[iz * w + ix] = HeightAtAnalytic(x, z);
            }
        }
        MeshReady = true;
        int bad = 0;
        foreach (float v in _meshGrid) if (!float.IsFinite(v)) bad++;
        GD.Print($"[terén] mriežka 513x513 hotová · neplatné výšky {bad}");
    }

    public float[] MeshGrid => _meshGrid;

    public float MeshSample(float x, float z)
    {
        if (!MeshReady) return HeightAtAnalytic(x, z);
        int seg = GameConfig.TerrainSegments, w = seg + 1;
        float fx = Mathf.Clamp((x - Bounds.X) / CellW, 0, seg - 0.001f);
        float fz = Mathf.Clamp((z - Bounds.Y) / CellD, 0, seg - 0.001f);
        int ix = (int)fx, iz = (int)fz;
        float u = fx - ix, v = fz - iz;
        float ya = _meshGrid[iz * w + ix], yb = _meshGrid[(iz + 1) * w + ix];
        float yd = _meshGrid[iz * w + ix + 1];
        if (u + v <= 1) return ya + (yb - ya) * v + (yd - ya) * u;
        float yc = _meshGrid[(iz + 1) * w + ix + 1];
        return yc + (yb - yc) * (1 - u) + (yd - yc) * (1 - v);
    }

    public float GetHeight(float x, float z) => MeshReady ? MeshSample(x, z) : HeightAtAnalytic(x, z);

    public float RoadLift(float x, float z) => 0.05f;

    public float WheelGroundY(float x, float z, float s, float lat)
    {
        if (lat > -7 && lat < 7)
        {
            float b = DeckBlend(s);
            if (b > 0)
            {
                float t = GetHeight(x, z) + RoadLift(x, z);
                return t + (DeckY - t) * b;
            }
        }
        return GetHeight(x, z) + RoadLift(x, z);
    }
}
