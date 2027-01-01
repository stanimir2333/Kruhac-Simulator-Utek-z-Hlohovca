using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Pouličné vybavenie trasy 513 a hlavných ulíc: verejné osvetlenie, slovenské
/// dopravné značky, autobusové zastávky a stĺpiky mostného zábradlia. Všetko
/// cez MultiMeshInstance3D — 128 lámp, 30 značiek a 4 zastávky stoja 6 draw
/// callov namiesto 160 uzlov.
/// </summary>
public static class StreetProps
{
    private const int LightPoolSize = 12;
    // rozmery lampy (1 jednotka = 1 m) — zdieľané telom, šošovkami aj svetelným poolom
    private const float LampLensX = 2.35f;
    private const float LampLensY = 7.895f;
    private const float LampHeadY = 7.96f;
    private static StandardMaterial3D _lensMat;
    private static StandardMaterial3D _signMat;
    private static float _lastNight = -1f;
    private static float _night;
    private static float _lightTimer;
    private static OmniLight3D[] _lightPool;
    // svetové pozície LED modulov lámp (stred svietidla ~7,9 m nad zemou)
    private static readonly List<Vector3> _lampLights = new();
    private static readonly int[] _pickedLamp = new int[LightPoolSize];
    private static readonly bool[] _lampUsed = new bool[512];

    /// <summary>Nastaví jas lámp a značiek (deň = jemné sklo, noc = teplý jantár).</summary>
    public static void SetNight(float night)
    {
        night = Mathf.Clamp(night, 0f, 1f);
        _night = night;
        if (_lensMat == null || Mathf.Abs(night - _lastNight) < 0.005f) return;
        _lastNight = night;
        _lensMat.EmissionEnergyMultiplier = Mathf.Lerp(0.15f, 4.2f, night);
        _lensMat.AlbedoColor = new Color(0.86f, 0.88f, 0.86f).Lerp(new Color(1f, 0.90f, 0.68f), night);
        // dopravné značky v noci jemne presvitajú (retroreflexná fólia v svetlách áut)
        if (_signMat != null)
            _signMat.EmissionEnergyMultiplier = night * 0.16f;
    }

    /// <summary>Bazén skutočných OmniLight3D pre najbližšie pouličné lampy okolo
    /// kamery — v noci osvetľujú cestu, chodník a okolie bez tieňov. Počet
    /// svetiel škáluje podľa kvality (0 na najnižšej) a poloha sa obnovuje
    /// ~5× za sekundu, takže 128 lámp stojí len niekoľko svetiel v klastri.</summary>
    public static void UpdateLights(float dt, Vector3 camPos, float quality)
    {
        if (_lightPool == null || _lampLights.Count == 0) return;
        _lightTimer -= dt;
        if (_lightTimer > 0f) return;
        _lightTimer = 0.18f;

        int want = quality < 0.20f ? 0
                 : quality < 0.45f ? 3
                 : quality < 0.65f ? 6
                 : quality < 0.85f ? 8 : 12;
        if (GameConfig.Mobile) want = Mathf.Min(want, 6);
        if (_night <= 0.02f) want = 0;
        int count = Mathf.Min(want, _lightPool.Length);
        int lamps = Mathf.Min(_lampLights.Count, _lampUsed.Length);

        if (count == 0)
        {
            for (int k = 0; k < _lightPool.Length; k++)
            {
                if (!_lightPool[k].Visible) continue;
                _lightPool[k].Visible = false;
                _lightPool[k].LightEnergy = 0f;
            }
            return;
        }

        for (int i = 0; i < lamps; i++) _lampUsed[i] = false;
        const float maxDist2 = 82f * 82f;
        int found = 0;
        for (int k = 0; k < count; k++)
        {
            int best = -1;
            float bestD = maxDist2;
            for (int i = 0; i < lamps; i++)
            {
                if (_lampUsed[i]) continue;
                float d = _lampLights[i].DistanceSquaredTo(camPos);
                if (d < bestD) { bestD = d; best = i; }
            }
            if (best < 0) break;
            _lampUsed[best] = true;
            _pickedLamp[found++] = best;
        }

        for (int k = 0; k < _lightPool.Length; k++)
        {
            var l = _lightPool[k];
            if (k >= found)
            {
                if (l.Visible) l.Visible = false;
                l.LightEnergy = 0f;
                continue;
            }
            int idx = _pickedLamp[k];
            l.GlobalPosition = _lampLights[idx];
            // jemne odlišný príkon lámp (skutočné LED svietidlá nie sú rovnaké)
            float perf = 0.90f + 0.10f * Mathf.Sin(idx * 12.9898f);
            l.LightEnergy = _night * 5.4f * perf;
            l.Visible = true;
        }
    }

    public static void Build(HeightField hf, RoutePath route, Node3D parent)
    {
        _lampLights.Clear();
        _lightPool = null;
        _night = 0f;
        _lastNight = -1f;
        _lightTimer = 0f;
        float len = route.Length;
        if (len < 60f) return;

        // ---------- verejné osvetlenie ----------
        var lampXf = new List<Transform3D>();
        var lensXf = new List<Transform3D>();
        for (float s = 45f; s < len - 45f; s += 28f)
        {
            int side = ((int)(s / 28f)) % 2 == 0 ? 1 : -1;
            float lat = side * 6.2f;
            Vector2 p = route.Pose(s, lat, out float h);
            float y = hf.WheelGroundY(p.X, p.Y, s, lat);
            // +X miestnej sústavy mieri k ceste
            var basis = new Basis(Vector3.Up, side > 0 ? h : h + Mathf.Pi);
            lampXf.Add(new Transform3D(basis, new Vector3(p.X, y, p.Y)));
            lensXf.Add(new Transform3D(basis, new Vector3(p.X, y, p.Y)));
            _lampLights.Add(new Vector3(p.X, y, p.Y) + basis * new Vector3(LampLensX, LampLensY, 0f));
        }
        parent.AddChild(Instances("Pouličné osvetlenie", BuildLamp(), lampXf, MetalMat(), false));
        parent.AddChild(Instances("Svetlá lámp", BuildLampLens(), lensXf, LensMat(), false));

        // bazén skutočných svetiel lámp (v noci ich UpdateLights prepína podľa kamery)
        var poolRoot = new Node3D { Name = "Svetlá lámp (bazén)" };
        parent.AddChild(poolRoot);
        _lightPool = new OmniLight3D[LightPoolSize];
        for (int i = 0; i < LightPoolSize; i++)
        {
            var l = new OmniLight3D
            {
                Name = $"LampaSvetlo{i}",
                Visible = false,
                ShadowEnabled = false,
                OmniRange = 25f,
                OmniAttenuation = 1.25f,
                LightColor = new Color(1.0f, 0.78f, 0.48f),
                LightEnergy = 0f,
                LightSpecular = 0.55f,
                LightIndirectEnergy = 1.0f,
                // jemná žiara v hmle okolo lampy (volumetrické svetelné kužele)
                LightVolumetricFogEnergy = 1.35f,
            };
            poolRoot.AddChild(l);
            _lightPool[i] = l;
        }

        // ---------- dopravné značky ----------
        var signXf = new List<Transform3D>();
        for (float s = 120f; s < len - 80f; s += 145f)
        {
            int side = ((int)(s / 145f)) % 2 == 0 ? 1 : -1;
            float lat = side * 5.6f;
            Vector2 p = route.Pose(s, lat, out float h);
            float y = hf.WheelGroundY(p.X, p.Y, s, lat);
            var basis = new Basis(Vector3.Up, side > 0 ? h : h + Mathf.Pi);
            signXf.Add(new Transform3D(basis, new Vector3(p.X, y, p.Y)));
        }
        parent.AddChild(Instances("Značky", BuildSignPost(), signXf, MetalMat(), false));
        parent.AddChild(Instances("Tabule značiek", BuildSignFace(), signXf, SignMat(), false));

        // ---------- autobusové zastávky ----------
        var stopXf = new List<Transform3D>();
        for (int i = 0; i < 4; i++)
        {
            float s = len * (0.18f + i * 0.22f);
            int side = i % 2 == 0 ? 1 : -1;
            float lat = side * 8.5f;
            Vector2 p = route.Pose(s, lat, out float h);
            float y = hf.WheelGroundY(p.X, p.Y, s, lat);
            var basis = new Basis(Vector3.Up, side > 0 ? h : h + Mathf.Pi);
            stopXf.Add(new Transform3D(basis, new Vector3(p.X, y, p.Y)));
        }
        // zastávka má dva povrchy (rám + priehľadné sklo), materiály nesie mesh
        parent.AddChild(Instances("Autobusové zastávky", BuildBusStop(), stopXf, null, true));

        // ---------- ozdobné stĺpiky mostného zábradlia ----------
        // Sedia na tej istej línii ako stĺpiky v RoadBuilderi (každý piaty = 12 m),
        // pätka na chodníku, hlava tesne pod madlom.
        if (route.BridgeS1 > route.BridgeS0)
        {
            var postXf = new List<Transform3D>();
            float span = route.BridgeS1 - route.BridgeS0;
            int spans = Mathf.Max(1, Mathf.CeilToInt(span / RoadBuilder.BridgeRailPostSpacing));
            float step = span / spans;
            for (int i = 0; i <= spans; i++)
            {
                if (i % 5 != 0 && i != spans) continue;
                float s = route.BridgeS0 + i * step;
                for (int side = -1; side <= 1; side += 2)
                {
                    float lat = side * RoadBuilder.BridgeRailLat;
                    Vector2 p = route.Pose(s, lat, out float h);
                    float y = hf.WheelGroundY(p.X, p.Y, s, lat) + RoadBuilder.WalkSurfaceLift;
                    postXf.Add(new Transform3D(new Basis(Vector3.Up, h), new Vector3(p.X, y, p.Y)));
                }
            }
            parent.AddChild(Instances("Stĺpiky mosta", BuildBridgePost(), postXf, MetalMat(), false));
        }

        // ---------- cestné smerové stĺpiky (biele s červeným odrazovým pásom) ----------
        var postRoadXf = new List<Transform3D>();
        for (float s = 30f; s < len - 30f; s += 26f)
        {
            if (route.BridgeS1 > route.BridgeS0 && s >= route.BridgeS0 - 6f && s <= route.BridgeS1 + 6f)
                continue;
            for (int side = -1; side <= 1; side += 2)
            {
                float lat = side * 4.45f;
                Vector2 p = route.Pose(s, lat, out float h);
                float y = hf.WheelGroundY(p.X, p.Y, s, lat);
                var basis = new Basis(Vector3.Up, side > 0 ? h : h + Mathf.Pi);
                postRoadXf.Add(new Transform3D(basis, new Vector3(p.X, y, p.Y)));
            }
        }
        if (postRoadXf.Count > 0)
            parent.AddChild(Instances("Smerové stĺpiky", BuildDelineator(), postRoadXf, VertexMat(), false));

        GD.Print($"[ulica] lampy {lampXf.Count} · značky {signXf.Count} · zastávky {stopXf.Count} · stĺpiky {postRoadXf.Count}");
    }

    private static MultiMeshInstance3D Instances(string name, ArrayMesh mesh,
                                                 List<Transform3D> list, Material mat, bool colors)
    {
        if (list.Count == 0) return new MultiMeshInstance3D { Name = name };
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = false,
            Mesh = mesh,
            InstanceCount = list.Count,
        };
        for (int i = 0; i < list.Count; i++) mm.SetInstanceTransform(i, list[i]);
        _ = colors;
        return new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
    }

    // ---------- geometria ----------
    /// <summary>Pouličná lampa (~8 m): pätka s kotvami, liatinový podstavec,
    /// tvarovaný stĺp s revíznou skrinkou, oblúkové rameno s výstuhou siahajúce
    /// ~2,35 m nad vozovku a LED svietidlo s rebrami a oddelenými šošovkami.</summary>
    private static ArrayMesh BuildLamp()
    {
        var g = new Geo();
        var dark = new Color(0.15f, 0.16f, 0.17f);
        var metal = new Color(0.36f, 0.37f, 0.39f);
        var trim = new Color(0.50f, 0.51f, 0.52f);
        // betónová pätka, oceľová kotvová doska a štyri skrutky
        g.RoundedBox(new Vector3(0f, 0.055f, 0f), new Vector3(0.72f, 0.11f, 0.72f), new Color(0.40f, 0.40f, 0.38f), 0.18f);
        g.RoundedBox(new Vector3(0f, 0.135f, 0f), new Vector3(0.50f, 0.05f, 0.50f), dark, 0.20f);
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                g.Tube(new Vector3(sx * 0.195f, 0.155f, sz * 0.195f),
                    new Vector3(sx * 0.195f, 0.195f, sz * 0.195f),
                    0.028f, 0.022f, trim, 6, caps: true);
        // liatinový podstavec (osemuholník) s ozdobnými prstencami
        g.LoftY(new[]
        {
            (0.16f, 0.170f, 0.170f), (0.24f, 0.160f, 0.160f), (0.52f, 0.118f, 0.118f),
            (0.72f, 0.095f, 0.095f), (0.80f, 0.085f, 0.085f),
        }, dark, 8, 0.78f);
        g.Torus(new Vector3(0f, 0.72f, 0f), Vector3.Up, 0.098f, 0.020f, trim, 16, 7);
        g.Torus(new Vector3(0f, 0.24f, 0f), Vector3.Up, 0.160f, 0.015f, trim, 16, 7);
        // stĺp so zúžením a spojmi
        g.LoftY(new[]
        {
            (0.76f, 0.082f, 0.082f), (1.60f, 0.074f, 0.074f), (3.40f, 0.065f, 0.065f),
            (5.40f, 0.058f, 0.058f), (7.00f, 0.054f, 0.054f), (7.62f, 0.050f, 0.050f),
        }, metal, 14, 0.95f);
        g.Torus(new Vector3(0f, 1.14f, 0f), Vector3.Up, 0.075f, 0.012f, trim, 12, 6);
        g.Torus(new Vector3(0f, 3.36f, 0f), Vector3.Up, 0.067f, 0.012f, trim, 12, 6);
        g.Torus(new Vector3(0f, 6.62f, 0f), Vector3.Up, 0.062f, 0.012f, trim, 12, 6);
        // revízna skrinka / dvierka na stĺpe
        g.RoundedBox(new Vector3(0f, 1.32f, -0.086f), new Vector3(0.10f, 0.42f, 0.03f), dark, 0.30f);
        g.RoundedBox(new Vector3(0f, 1.32f, -0.103f), new Vector3(0.060f, 0.065f, 0.008f), trim, 0.30f);
        // oblúkové rameno nad vozovku a šikmá výstuha
        Vector3[] arm =
        {
            new(0f, 7.40f, 0f), new(0.24f, 7.75f, 0f), new(0.64f, 7.95f, 0f),
            new(1.14f, 8.02f, 0f), new(1.64f, 8.01f, 0f), new(2.00f, 7.98f, 0f),
        };
        for (int i = 0; i < arm.Length - 1; i++)
            g.Tube(arm[i], arm[i + 1], 0.050f - i * 0.0012f, 0.048f - i * 0.0012f, metal, 10, caps: i == 0);
        g.Tube(new Vector3(0.055f, 6.62f, 0f), new Vector3(0.95f, 7.93f, 0f), 0.026f, 0.018f, metal, 8, caps: true);
        g.Torus(new Vector3(0f, 6.62f, 0f), Vector3.Up, 0.064f, 0.014f, trim, 12, 6);
        // LED svietidlo: telo, chladiaci blok s rebrami a prstenec pri ramene
        g.RoundedBox(new Vector3(LampLensX, LampHeadY, 0f), new Vector3(0.74f, 0.115f, 0.32f), dark, 0.34f);
        g.RoundedBox(new Vector3(LampLensX, LampHeadY + 0.075f, 0f), new Vector3(0.58f, 0.045f, 0.24f),
            new Color(0.24f, 0.25f, 0.27f), 0.30f);
        for (int i = 0; i < 7; i++)
            g.RoundedBox(new Vector3(LampLensX - 0.26f + i * 0.085f, LampHeadY + 0.125f, 0f),
                new Vector3(0.032f, 0.055f, 0.20f), new Color(0.30f, 0.31f, 0.33f), 0.25f);
        g.Torus(new Vector3(LampLensX - 0.40f, 7.98f, 0f), Vector3.Right, 0.058f, 0.016f, trim, 12, 6);
        // fotobuňka na vrchu krytu a ozdobná špica stĺpa
        g.Ellipsoid(new Vector3(LampLensX + 0.27f, LampHeadY + 0.092f, 0.095f),
            new Vector3(0.030f, 0.024f, 0.030f), trim, 6, 10, 1f, 0.08f);
        g.Ellipsoid(new Vector3(0f, 7.67f, 0f), new Vector3(0.062f, 0.075f, 0.062f), dark, 8, 12, 1f, 0.10f);
        g.Tube(new Vector3(0f, 7.73f, 0f), new Vector3(0f, 7.89f, 0f), 0.022f, 0.006f, trim, 6, caps: true);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    private static ArrayMesh BuildLampLens()
    {
        var g = new Geo();
        // tri oddelené LED moduly pod rebrovaním (stred = svetelný zdroj v _lampLights)
        for (int i = -1; i <= 1; i++)
            g.RoundedBox(new Vector3(LampLensX + i * 0.23f, LampLensY, 0f),
                new Vector3(0.175f, 0.055f, 0.235f), Colors.White, 0.30f);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    private static ArrayMesh BuildSignPost()
    {
        var g = new Geo();
        var metal = new Color(0.52f, 0.54f, 0.56f);
        var dark = new Color(0.20f, 0.21f, 0.22f);
        g.RoundedBox(new Vector3(0, 0.035f, 0), new Vector3(0.30f, 0.07f, 0.30f), dark, 0.22f);
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                g.Tube(new Vector3(sx * 0.105f, 0.065f, sz * 0.105f), new Vector3(sx * 0.105f, 0.09f, sz * 0.105f), 0.017f, 0.014f, metal, 6, caps: true);
        g.LoftY(new[]
        {
            (0.06f, 0.060f, 0.060f), (0.22f, 0.048f, 0.048f), (1.20f, 0.043f, 0.043f),
            (2.42f, 0.041f, 0.041f), (2.50f, 0.038f, 0.038f),
        }, metal, 12, 0.95f);
        g.Ellipsoid(new Vector3(0f, 2.51f, 0f), new Vector3(0.046f, 0.035f, 0.046f), metal, 7, 10, 1f, 0.08f);
        // objímky držia tabuľu 6 cm pred stĺpom
        foreach (float y in new[] { 1.83f, 2.43f })
        {
            g.RoundedBox(new Vector3(0.032f, y, 0f), new Vector3(0.075f, 0.055f, 0.075f), dark, 0.28f);
            g.Torus(new Vector3(0f, y, 0f), Vector3.Up, 0.047f, 0.012f, dark, 12, 6);
        }
        // zadná výstužná lišta tabule
        g.Tube(new Vector3(0.050f, 1.80f, -0.25f), new Vector3(0.050f, 1.80f, 0.25f), 0.016f, 0.016f, dark, 6, caps: true);
        g.Tube(new Vector3(0.050f, 2.47f, -0.25f), new Vector3(0.050f, 2.47f, 0.25f), 0.016f, 0.016f, dark, 6, caps: true);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    /// <summary>Tabuľa s UV — Geo UV nemá, preto SurfaceTool. Dve líca (aj zozadu).</summary>
    private static ArrayMesh BuildSignFace()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float y0 = 1.78f, y1 = 2.50f, half = 0.36f, x = 0.062f;
        // predná strana (+X)
        SignQuad(st, new Vector3(x, y0, -half), new Vector3(x, y0, half),
            new Vector3(x, y1, half), new Vector3(x, y1, -half), Vector3.Right);
        // zadná strana (−X)
        SignQuad(st, new Vector3(-x, y0, half), new Vector3(-x, y0, -half),
            new Vector3(-x, y1, -half), new Vector3(-x, y1, half), Vector3.Left);
        return st.Commit();
    }

    private static void SignQuad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
    {
        if ((b - a).Cross(c - a).Dot(n) < 0) (b, d) = (d, b);
        void V(Vector3 p, Vector2 uv)
        {
            st.SetNormal(n);
            st.SetUV(uv);
            st.AddVertex(p);
        }
        V(a, new Vector2(0, 1)); V(b, new Vector2(0, 0)); V(c, new Vector2(1, 0));
        V(a, new Vector2(0, 1)); V(c, new Vector2(1, 0)); V(d, new Vector2(1, 1));
    }

    /// <summary>Autobusová zastávka: oceľový rám, trojdielna sklonená strecha s odkvapmi,
    /// presklená zadná aj bočné steny s rámovaním, lavička z lamiel, cestovný poriadok
    /// a odpadkový koš. Všetko v jednom MultiMesh batching-u.</summary>
    private static ArrayMesh BuildBusStop()
    {
        var g = new Geo();
        var gg = new Geo();   // priehľadné sklo — vlastný surface s GlassMat
        var frame = new Color(0.27f, 0.29f, 0.31f);
        var frameLight = new Color(0.43f, 0.45f, 0.47f);
        var roof = new Color(0.17f, 0.20f, 0.22f);
        var bench = new Color(0.52f, 0.34f, 0.19f);
        var concrete = new Color(0.46f, 0.45f, 0.43f);
        // betónová nástupná plošina
        g.RoundedBox(new Vector3(0, 0.055f, 0), new Vector3(4.9f, 0.11f, 2.65f), concrete, 0.18f);
        // nosné stĺpy s pätkovými plechmi, šesť kusov
        foreach (int sx in new[] { -1, 1 })
        {
            foreach (float pz in new[] { -0.96f, 0.22f, 0.96f })
            {
                g.RoundedBox(new Vector3(sx * 2.15f, 0.14f, pz), new Vector3(0.20f, 0.06f, 0.20f), frameLight, 0.24f);
                g.Tube(new Vector3(sx * 2.15f, 0.13f, pz), new Vector3(sx * 2.15f, 2.68f, pz), 0.052f, 0.045f, frame, 10, caps: false);
                g.Torus(new Vector3(sx * 2.15f, 0.30f, pz), Vector3.Up, 0.055f, 0.012f, frameLight, 10, 6);
            }
        }
        // priečne a pozdĺžne nosníky strechy
        foreach (int sz in new[] { -1, 1 })
            g.Tube(new Vector3(-2.22f, 2.66f, sz * 0.96f), new Vector3(2.22f, 2.66f, sz * 0.96f), 0.042f, 0.042f, frame, 8, caps: true);
        foreach (int sx in new[] { -1, 1 })
            g.Tube(new Vector3(sx * 2.15f, 2.66f, -1.04f), new Vector3(sx * 2.15f, 2.66f, 1.04f), 0.040f, 0.040f, frame, 8, caps: true);
        // strecha: stredný panel + dva sklonené krídla (kvôli tomu sú to samostatné Geo)
        g.RoundedBox(new Vector3(0, 2.845f, 0), new Vector3(4.95f, 0.075f, 1.18f), roof, 0.16f);
        for (int sgn = -1; sgn <= 1; sgn += 2)
        {
            var wing = new Geo();
            wing.RoundedBox(Vector3.Zero, new Vector3(4.95f, 0.070f, 0.90f), roof, 0.16f);
            var basis = new Basis(Vector3.Right, sgn > 0 ? 0.160f : -0.160f);
            g.AppendTransformed(wing, new Transform3D(basis, new Vector3(0, 2.790f, sgn * 1.010f)));
            // odkvapová rúra a lem na okraji krídla
            g.Tube(new Vector3(-2.42f, 2.705f, sgn * 1.405f), new Vector3(2.42f, 2.705f, sgn * 1.405f), 0.060f, 0.060f, frameLight, 8, caps: true);
            g.Tube(new Vector3(-2.42f, 2.80f, sgn * 0.62f), new Vector3(2.42f, 2.80f, sgn * 0.62f), 0.040f, 0.040f, frame, 6, caps: true);
        }
        // zadná presklená stena: tri sklenené panely so zvislými stĺpikmi a dvoma priečkami
        for (int i = -1; i <= 1; i++)
            gg.RoundedBox(new Vector3(i * 1.40f, 1.44f, -0.995f), new Vector3(1.30f, 1.90f, 0.035f), Colors.White, 0.06f);
        foreach (float mx in new[] { -0.705f, 0.705f })
            g.Tube(new Vector3(mx, 0.44f, -1.015f), new Vector3(mx, 2.48f, -1.015f), 0.032f, 0.032f, frame, 8, caps: false);
        foreach (float my in new[] { 0.46f, 2.45f })
            g.Tube(new Vector3(-2.10f, my, -1.015f), new Vector3(2.10f, my, -1.015f), 0.035f, 0.035f, frame, 8, caps: true);
        // bočné vetrolamy (sklo + rám)
        foreach (int sx in new[] { -1, 1 })
        {
            gg.RoundedBox(new Vector3(sx * 2.15f, 1.44f, -0.39f), new Vector3(0.032f, 1.84f, 1.06f), Colors.White, 0.06f);
            g.Tube(new Vector3(sx * 2.15f, 2.45f, -0.95f), new Vector3(sx * 2.15f, 2.45f, 0.22f), 0.032f, 0.032f, frame, 7, caps: true);
            g.Tube(new Vector3(sx * 2.15f, 0.45f, -0.95f), new Vector3(sx * 2.15f, 0.45f, 0.22f), 0.032f, 0.032f, frame, 7, caps: true);
        }
        // lavička: päť lamiel sedadla + štyri lišty operadla, liatinové boky a nohy
        for (int i = 0; i < 5; i++)
            g.RoundedBox(new Vector3(0, 0.485f, -0.685f + i * 0.074f), new Vector3(3.15f, 0.036f, 0.062f), bench, 0.30f);
        for (int i = 0; i < 4; i++)
            g.RoundedBox(new Vector3(0, 0.68f + i * 0.115f, -0.865f - i * 0.010f), new Vector3(3.15f, 0.082f, 0.034f), bench, 0.30f);
        foreach (int sx in new[] { -1, 1 })
        {
            float x = sx * 1.42f;
            Chain(g, frame, 8,
                (new Vector3(x, 0.11f, -0.60f), 0.038f), (new Vector3(x, 0.44f, -0.60f), 0.036f),
                (new Vector3(x, 0.49f, -0.42f), 0.034f));
            Chain(g, frame, 8,
                (new Vector3(x, 0.46f, -0.52f), 0.034f), (new Vector3(x, 0.76f, -0.54f), 0.032f),
                (new Vector3(x, 0.76f, -0.88f), 0.032f));
            g.Tube(new Vector3(x, 0.46f, -0.84f), new Vector3(x, 0.92f, -0.87f), 0.030f, 0.028f, frame, 8, caps: true);
            g.Ellipsoid(new Vector3(x, 0.80f, -0.52f), new Vector3(0.040f, 0.036f, 0.045f), frameLight, 7, 10, 1f, 0.08f);
        }
        g.Tube(new Vector3(-1.42f, 0.80f, -0.52f), new Vector3(1.42f, 0.80f, -0.52f), 0.036f, 0.036f, frame, 8, caps: true);
        foreach (int sx in new[] { -1, 1 })
            g.Tube(new Vector3(sx * 1.10f, 0.11f, -0.52f), new Vector3(sx * 1.10f, 0.45f, -0.52f), 0.034f, 0.032f, frame, 8, caps: false);
        // informačná tabuľa (cestovný poriadok) v zadnom rohu
        g.RoundedBox(new Vector3(-1.72f, 1.54f, -0.955f), new Vector3(0.68f, 1.02f, 0.055f), frame, 0.18f);
        g.RoundedBox(new Vector3(-1.72f, 1.54f, -0.985f), new Vector3(0.58f, 0.91f, 0.018f), new Color(0.88f, 0.88f, 0.82f), 0.10f);
        g.RoundedBox(new Vector3(-1.72f, 1.92f, -0.997f), new Vector3(0.52f, 0.12f, 0.012f), new Color(0.16f, 0.34f, 0.62f), 0.12f);
        for (int k = 0; k < 6; k++)
            g.RoundedBox(new Vector3(-1.72f, 1.76f - k * 0.105f, -0.997f), new Vector3(0.48f - (k % 3) * 0.05f, 0.034f, 0.010f),
                k % 2 == 0 ? new Color(0.30f, 0.30f, 0.30f) : new Color(0.56f, 0.16f, 0.14f), 0.12f);
        // odpadkový koš so šikmým vekom a obručami
        g.LoftY(new[]
        {
            (0.11f, 0.165f, 0.165f), (0.18f, 0.205f, 0.205f), (0.58f, 0.215f, 0.215f), (0.66f, 0.195f, 0.195f),
        }, new Color(0.18f, 0.27f, 0.21f), 12, 0.94f);
        g.Torus(new Vector3(1.84f, 0.60f, 0.56f), Vector3.Up, 0.214f, 0.017f, frameLight, 16, 6);
        g.Torus(new Vector3(1.84f, 0.23f, 0.56f), Vector3.Up, 0.205f, 0.014f, frame, 16, 6);
        g.RoundedBox(new Vector3(1.84f, 0.685f, 0.56f), new Vector3(0.40f, 0.055f, 0.40f), frame, 0.30f);
        g.Ellipsoid(new Vector3(1.84f, 0.725f, 0.56f), new Vector3(0.09f, 0.02f, 0.09f), new Color(0.05f, 0.05f, 0.05f), 6, 10, 1f, 0f);
        return MeshKit.Commit(new (Geo, Material)[] { (g, VertexMat()), (gg, GlassMat()) });
    }

    private static StandardMaterial3D GlassMat()
    {
        var m = new StandardMaterial3D
        {
            // jemne tónované sklo zastávky (predtým mliečne modré a takmer nepriehľadné)
            AlbedoColor = new Color(0.08f, 0.12f, 0.14f, 0.26f),
            Roughness = 0.10f,
            Metallic = 0.15f,
            MetallicSpecular = 0.65f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        return m;
    }

    private static void Chain(Geo g, Color col, int seg, params (Vector3 P, float R)[] pts)
    {
        for (int i = 0; i < pts.Length - 1; i++)
            g.Tube(pts[i].P, pts[i + 1].P, pts[i].R, pts[i + 1].R, col, seg, caps: false);
    }

    /// <summary>Ozdobný liatinový stĺpik mostného zábradlia: kotvová pätka,
    /// tvarovaný podstavec, reflexný pás a obruče. Origin je na chodníku (y = 0),
    /// výška 1,10 m lícuje so spodnou hranou madla v RoadBuilderi.</summary>
    private static ArrayMesh BuildBridgePost()
    {
        var g = new Geo();
        var metal = new Color(0.36f, 0.39f, 0.42f);
        var trim = new Color(0.52f, 0.55f, 0.58f);
        g.RoundedBox(new Vector3(0f, 0.022f, 0f), new Vector3(0.28f, 0.044f, 0.28f), metal, 0.24f);
        g.LoftY(new[]
        {
            (0.044f, 0.132f, 0.132f), (0.12f, 0.122f, 0.122f), (0.22f, 0.098f, 0.098f),
            (0.30f, 0.080f, 0.080f), (0.42f, 0.070f, 0.070f), (0.86f, 0.060f, 0.060f),
            (1.04f, 0.064f, 0.064f), (1.10f, 0.072f, 0.072f),
        }, metal, 12, 0.82f);
        // reflexný pás (svetlá krémová) a dve ozdobné obruče
        g.LoftY(new[]
        {
            (0.560f, 0.068f, 0.068f), (0.575f, 0.072f, 0.072f),
            (0.685f, 0.072f, 0.072f), (0.700f, 0.068f, 0.068f),
        }, new Color(0.86f, 0.80f, 0.62f), 12, 0.82f, caps: false);
        g.Torus(new Vector3(0f, 0.115f, 0f), Vector3.Up, 0.126f, 0.017f, trim, 14, 6);
        g.Torus(new Vector3(0f, 1.04f, 0f), Vector3.Up, 0.070f, 0.014f, trim, 14, 6);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    // ---------- materiály ----------
    private static StandardMaterial3D VertexMat()
        => new() { VertexColorUseAsAlbedo = true, Roughness = 0.72f, Metallic = 0.04f };

    private static StandardMaterial3D MetalMat()
        => new() { VertexColorUseAsAlbedo = true, Roughness = 0.42f, Metallic = 0.68f };

    /// <summary>Slovenský smerový stĺpik (biely plast, čierny golier, červený/oranžový odraz).</summary>
    private static ArrayMesh BuildDelineator()
    {
        var g = new Geo();
        g.RoundedBox(new Vector3(0, 0.44f, 0), new Vector3(0.11f, 0.88f, 0.065f), new Color(0.92f, 0.92f, 0.90f), 0.16f);
        g.RoundedBox(new Vector3(0, 0.72f, 0), new Vector3(0.118f, 0.16f, 0.072f), new Color(0.14f, 0.14f, 0.15f), 0.10f);
        g.RoundedBox(new Vector3(0, 0.72f, 0.036f), new Vector3(0.06f, 0.11f, 0.014f), new Color(0.92f, 0.24f, 0.14f), 0.10f);
        g.RoundedBox(new Vector3(0, 0.72f, -0.036f), new Vector3(0.06f, 0.11f, 0.014f), new Color(0.94f, 0.92f, 0.88f), 0.10f);
        return MeshKit.Commit(new[] { (g, (Material)null) });
    }

    private static StandardMaterial3D LensMat()
    {
        _lensMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.94f, 0.93f, 0.86f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.86f, 0.58f),
            EmissionEnergyMultiplier = 0.25f,
            Roughness = 0.18f,
        };
        return _lensMat;
    }

    private static StandardMaterial3D SignMat()
    {
        var tex = AssetTextures.SpeedSign();
        var m = new StandardMaterial3D
        {
            AlbedoTexture = tex,
            Roughness = 0.42f,
            Metallic = 0.10f,
            Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
            AlphaScissorThreshold = 0.5f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            // v noci značka mierne presvitá (SetNight riadi intenzitu)
            EmissionEnabled = true,
            Emission = Colors.White,
            EmissionTexture = tex,
            EmissionOperator = BaseMaterial3D.EmissionOperatorEnum.Multiply,
            EmissionEnergyMultiplier = 0f,
        };
        m.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        _signMat = m;
        return m;
    }
}
