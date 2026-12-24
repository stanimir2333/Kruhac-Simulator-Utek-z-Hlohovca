using Godot;

namespace Kruhac;

/// <summary>
/// Atmosféra: ProceduralSkyMaterial, ACES tonemapping, exponeciálna aj
/// volumetrická hmla, Glow a smerové slnko s PCF soft tieňmi.
/// Navyše škáluje efekty podľa GameConfig.GraphicsQuality (0 = rýchle,
/// 1 = extrém: dlhé SSR odrazy, SSIL, SDFGI, ReflectionProbe nad hráčom).
/// </summary>
public static class SkyEnvironment
{
    private static Godot.Environment _env;
    private static DirectionalLight3D _sun;
    private static DirectionalLight3D _fill;
    private static Node3D _parent;
    private static ReflectionProbe _probe;
    private static MeshInstance3D _water;
    private static float _appliedQ = -1f;
    private static float _appliedDist = -1f;
    private static Vector3 _probePos = new(1e9f, 0f, 0f);

    public static (DirectionalLight3D Sun, DirectionalLight3D Moon, Godot.Environment Env) Build(Node3D parent)
    {
        _parent = parent;
        var skyMat = new ProceduralSkyMaterial
        {
            // hlbšia modrá v zenite, teplejší opár pri obzore a zem ladená
            // do farby lúk — obloha tak splýva s terénom bez tvrdej linky
            SkyTopColor = new Color(0.15f, 0.34f, 0.68f),
            SkyHorizonColor = new Color(0.64f, 0.76f, 0.89f),
            SkyCurve = 0.12f,
            SkyEnergyMultiplier = 0.94f,
            GroundBottomColor = new Color(0.19f, 0.23f, 0.17f),
            GroundHorizonColor = new Color(0.52f, 0.57f, 0.50f),
            GroundCurve = 0.07f,
            SunAngleMax = 14f,
            SunCurve = 0.10f,
        };
        var sky = new Sky { SkyMaterial = skyMat };

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            // obloha dáva chladné vyplnenie tieňov, zvyšok teplý neutrál
            AmbientLightColor = new Color(0.58f, 0.67f, 0.82f),
            AmbientLightSkyContribution = 0.72f,
            AmbientLightEnergy = 1.0f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            // AgX: prirodzenejší roll-off svetiel bez vyblednutých/neónových farieb
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 1.24f,
            TonemapWhite = 5f,
            TonemapAgxWhite = 5f,
            TonemapAgxContrast = 1.10f,

            // priestorové tienenie: dostane hĺbku do zákutí, pod stromy a pod autá
            SsaoEnabled = true,
            SsaoRadius = 1.7f,
            SsaoIntensity = 1.25f,
            SsaoPower = 1.45f,
            SsaoDetail = 0.6f,
            SsaoHorizon = 0.06f,
            SsaoSharpness = 0.98f,
            SsaoLightAffect = 0.55f,

            // jemné farebné ladenie, aby HDR scéna nebola vyblednutá
            AdjustmentEnabled = true,
            AdjustmentBrightness = 1.0f,
            AdjustmentContrast = 1.03f,
            AdjustmentSaturation = 1.03f,

            GlowEnabled = true,
            GlowIntensity = 0.22f,
            GlowStrength = 1.0f,
            GlowBloom = 0.07f,
            GlowHdrThreshold = 1.25f,

            FogEnabled = true,
            // Depth hmla: do 12 % doľahu je čisto, na konci doľahu úplne hustá.
            // Nič za ňou sa nevykresľuje (kamera.Far + WorldCulling).
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogLightColor = new Color(0.56f, 0.68f, 0.82f),
            FogLightEnergy = 0.62f,
            FogDensity = 0.0036f,
            FogDepthBegin = 90f,
            FogDepthEnd = 500f,
            FogDepthCurve = 1.45f,
            FogAerialPerspective = 0.30f,
            FogSkyAffect = 0.22f,

            VolumetricFogEnabled = true,
            VolumetricFogDensity = 0.0008f,
            VolumetricFogAlbedo = new Color(0.72f, 0.80f, 0.88f),
            VolumetricFogAnisotropy = 0.30f,
            VolumetricFogLength = 160f,
            VolumetricFogDetailSpread = 1.6f,
            VolumetricFogAmbientInject = 0.4f,
            VolumetricFogSkyAffect = 0.20f,
        };
        _env = env;
        parent.AddChild(new WorldEnvironment { Name = "Prostredie", Environment = env });

        var sun = new DirectionalLight3D
        {
            Name = "Slnko",
            RotationDegrees = new Vector3(-42, 138, 0),
            LightEnergy = 1.22f,
            LightColor = new Color(1.0f, 0.95f, 0.86f),
            ShadowEnabled = true,
            ShadowBias = 0.05f,
            ShadowNormalBias = 1.0f,
            ShadowBlur = 1.2f,
            LightAngularDistance = 0.6f,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
            // kaskáda splitov: prvý diel tesne okolo auta (±6 % doľahu)
            // = ostrý kontaktný tieň kolies a plotov namiesto mazľavej škvrny
            DirectionalShadowSplit1 = 0.06f,
            DirectionalShadowSplit2 = 0.18f,
            DirectionalShadowSplit3 = 0.45f,
            DirectionalShadowMaxDistance = 380f,
            DirectionalShadowBlendSplits = true,
            SkyMode = DirectionalLight3D.SkyModeEnum.LightAndSky,
        };
        _sun = sun;
        parent.AddChild(sun);

        // Mesačný svit: v noci má svet smer, inak je mesto iba plochá modrá kaša.
        var moon = new DirectionalLight3D
        {
            Name = "Mesiac",
            RotationDegrees = new Vector3(-58, -42, 0),
            LightEnergy = 0f,
            LightColor = new Color(0.55f, 0.68f, 1.0f),
            ShadowEnabled = false,
            SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly,
        };
        parent.AddChild(moon);

        // doplnkové svetlo: chladný protismer od slnka, bez tieňov — dá
        // tieňovej strane áut a budov tvar, inak bola iba plochá čierna
        _fill = new DirectionalLight3D
        {
            Name = "Doplnok",
            RotationDegrees = new Vector3(-28, -42, 0),
            LightEnergy = 0.18f,
            LightColor = new Color(0.60f, 0.72f, 0.95f),
            ShadowEnabled = false,
            SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly,
        };
        parent.AddChild(_fill);
        return (sun, moon, env);
    }

    /// <summary>Nastaví výkon doplnkového svetla podľa fázy dňa (deň = chladný
    /// protisvit, noc = jemné modré vyplnenie pod mesiacom).</summary>
    public static void SetDayAmount(float day, float night)
    {
        if (_fill == null) return;
        day = Mathf.Clamp(day, 0f, 1f);
        night = Mathf.Clamp(night, 0f, 1f);
        _fill.LightEnergy = 0.22f * day + 0.06f * night;
        _fill.LightColor = new Color(0.60f, 0.72f, 0.95f).Lerp(new Color(0.42f, 0.52f, 0.80f), night);
    }

    /// <summary>Hladina z WaterBuilder — pre škálovanie odrazov podľa kvality.</summary>
    public static void SetWater(MeshInstance3D water) => _water = water;

    /// <summary>
    /// Poll kvality grafiky: volá Main každý snímok. Zmena hodnoty prepíše
    /// nastavenia prostredia; poloha sondy nasleduje hráča vždy.
    /// </summary>
    public static void UpdateQuality(float q, Vector3 focus)
    {
        q = Mathf.Clamp(q, 0f, 1f);
        if (!Mathf.IsEqualApprox(q, _appliedQ))
        {
            _appliedQ = q;
            Apply(q);
        }
        // Sonda odrazov: re-render 6 stien scény je drahý, preto sa posúva len
        // keď sa hráč vzdiali > 40 m (Once mód sa prekreslí pri zmene transformu).
        if (_probe != null && _probePos.DistanceSquaredTo(focus) > 40f * 40f)
        {
            _probePos = focus;
            _probe.GlobalPosition = focus;
        }
        ApplyDistance(GameConfig.RenderDistance);
    }

    /// <summary>Doľah/hmla zo settings: hmla zhustne presne na konci doľahu,
    /// kamera aj visibility range končia tesne za ňou.</summary>
    private static void ApplyDistance(float distance)
    {
        if (_env == null) return;
        distance = Mathf.Clamp(distance, GameConfig.MinRenderDistance, GameConfig.MaxRenderDistance);
        if (Mathf.IsEqualApprox(distance, _appliedDist)) return;
        _appliedDist = distance;
        _env.FogMode = Godot.Environment.FogModeEnum.Depth;
        _env.FogDepthBegin = distance * 0.12f;
        _env.FogDepthEnd = distance * 0.95f;
        _env.FogDepthCurve = 1.35f;
        _env.FogDensity = 2.2f / distance; // fallback pre staré uložené scény
        _env.VolumetricFogLength = Mathf.Min(160f, distance * 0.45f);
        if (_sun != null)
            _sun.DirectionalShadowMaxDistance = Mathf.Min(_sun.DirectionalShadowMaxDistance, distance * 0.8f);
    }

    private static void Apply(float q)
    {
        if (_env == null) return;

        // ---------- SSR odrazy: kroky a dosah rastú s kvalitou ----------
        _env.SsrEnabled = q >= 0.45f;
        _env.SsrMaxSteps = Mathf.RoundToInt(Mathf.Lerp(12f, 72f, q));
        _env.SsrFadeIn = Mathf.Lerp(0.30f, 0.10f, q);
        _env.SsrFadeOut = Mathf.Min(Mathf.Lerp(10f, 60f, q), GameConfig.RenderDistance * 0.8f);
        _env.SsrDepthTolerance = Mathf.Lerp(0.20f, 0.05f, q);

        // ---------- tienenie okolia: SSAO + SSIL ----------
        _env.SsaoEnabled = q >= 0.25f;
        _env.SsaoRadius = Mathf.Lerp(1.0f, 2.3f, q);
        _env.SsaoIntensity = 1.25f * Mathf.Lerp(0.45f, 1.1f, q);
        _env.SsilEnabled = q >= 0.55f;
        _env.SsilRadius = Mathf.Lerp(3.5f, 8f, q);
        _env.SsilIntensity = 1.2f * Mathf.Lerp(0.3f, 1.0f, q);

        // ---------- globálne osvetlenie (SDFGI) len na extrémnej kvalite ----------
        _env.SdfgiEnabled = q >= 0.90f;
        _env.SdfgiEnergy = Mathf.Lerp(0.9f, 1.35f, q);
        _env.SdfgiMaxDistance = Mathf.Min(Mathf.Lerp(140f, 280f, q), GameConfig.RenderDistance);

        // ---------- glow: CycleBloom prepisuje GlowIntensity, meníme len Strength/Bloom ----------
        _env.GlowStrength = Mathf.Lerp(0.7f, 1.55f, q);
        _env.GlowBloom = Mathf.Lerp(0.05f, 0.16f, q);
        _env.GlowHdrThreshold = Mathf.Lerp(1.35f, 1.05f, q);

        // ---------- volumetrická hmla: na najnižšej kvalite vypnutá ----------
        _env.VolumetricFogEnabled = q >= 0.45f;
        _env.VolumetricFogDensity = 0.0011f * Mathf.Lerp(0.6f, 1.3f, q);
        _env.VolumetricFogLength = Mathf.Min(160f, GameConfig.RenderDistance * 0.45f);

        // ---------- tiene smerového svetla ----------
        if (_sun != null)
        {
            _sun.ShadowBlur = Mathf.Lerp(0.6f, 2.0f, q);
            _sun.DirectionalShadowMaxDistance = Mathf.Min(Mathf.Lerp(150f, 460f, q), GameConfig.RenderDistance * 0.8f);
            _sun.DirectionalShadowBlendSplits = true;
            var fq = q < 0.25f ? RenderingServer.ShadowQuality.Hard
                   : q < 0.50f ? RenderingServer.ShadowQuality.SoftLow
                   : q < 0.75f ? RenderingServer.ShadowQuality.SoftMedium
                   : q < 0.95f ? RenderingServer.ShadowQuality.SoftHigh
                   : RenderingServer.ShadowQuality.SoftUltra;
            RenderingServer.DirectionalSoftShadowFilterSetQuality(fq);
        }

        // ---------- ReflectionProbe: zrkadlové odrazy okolia (vodná hladina) ----------
        bool wantProbe = q >= 0.55f;
        if (wantProbe && _probe == null)
        {
            _probe = new ReflectionProbe
            {
                Name = "SondaOdrazov",
                Size = new Vector3(170f, 100f, 170f),
                BoxProjection = true,
                Intensity = 1.0f,
                EnableShadows = false,
                // voda je priesvitná a nezúčastňuje sa SSR — zrkadlovosť na nej
                // dosiahneme sondou. Once = prekreslí sa len pri zmene polohy
                // (viď UpdateQuality), nie 6× za snímok ako Always.
                UpdateMode = ReflectionProbe.UpdateModeEnum.Once,
            };
            _parent?.AddChild(_probe);
            _probePos = new Vector3(1e9f, 0f, 0f);
        }
        else if (!wantProbe && _probe != null)
        {
            _probe.QueueFree();
            _probe = null;
        }
        if (_probe != null)
        {
            _probe.Intensity = Mathf.Lerp(0.7f, 1.4f, q);
            _probe.UpdateMode = ReflectionProbe.UpdateModeEnum.Once;
            _probePos = new Vector3(1e9f, 0f, 0f); // vynúti prvý odraz po zmene kvality
        }

        // ---------- voda: pokojnejšia hladina pri vysokej kvalite = zrkadlo ----------
        if (_water?.MaterialOverride is ShaderMaterial m)
            m.SetShaderParameter("ripple_strength", Mathf.Lerp(0.30f, 0.08f, q));
    }
}
