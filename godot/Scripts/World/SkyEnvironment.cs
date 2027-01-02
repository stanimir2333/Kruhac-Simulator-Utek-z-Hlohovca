using Godot;

namespace Kruhac;

/// <summary>
/// Atmosféra: vlastná procedurálna obloha (sky.gdshader — slnko, mesiac,
/// hviezdy, oblaky), ACES tonemapping s jemným farebným ladením, exponeciálna
/// aj volumetrická hmla (jednotný fog kontrolér pre počasie + kvalitu),
/// Glow a smerové slnko s PCF soft tieňmi.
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
    private static ShaderMaterial _skyMat;
    private static float _appliedQ = -1f;
    private static float _appliedDist = -1f;
    private static Vector3 _probePos = new(1e9f, 0f, 0f);
    private static bool _storm;

    public static ShaderMaterial SkyMaterial => _skyMat;
    public static bool Storm => _storm;

    public static (DirectionalLight3D Sun, DirectionalLight3D Moon, Godot.Environment Env) Build(Node3D parent)
    {
        _parent = parent;
        _storm = false;
        _appliedQ = -1f;
        _appliedDist = -1f;
        var shader = GD.Load<Shader>("res://Shaders/sky.gdshader");
        _skyMat = new ShaderMaterial { Shader = shader };
        var sky = new Sky
        {
            SkyMaterial = _skyMat,
            // statický shader bez TIME — Incremental rozloží prepočet radiačnej
            // mapy do viacerých snímok, takže zmena fázy dňa nespôsobí záseky
            ProcessMode = Sky.ProcessModeEnum.Incremental,
            RadianceSize = Sky.RadianceSizeEnum.Size256,
        };

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            // obloha dáva chladné vyplnenie tieňov, zvyšok teplý neutrál
            // GTA IV: chladnejšie, menej nasýtené okolité svetlo
            AmbientLightColor = new Color(0.54f, 0.61f, 0.70f),
            AmbientLightSkyContribution = 0.62f,
            AmbientLightEnergy = 1.18f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            // ACES: filmový kontrast a prirodzené podanie svetiel/odleskov
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 1.12f,
            TonemapWhite = 7.5f,

            // priestorové tienenie: dostane hĺbku do zákutí, pod stromy a pod autá
            SsaoEnabled = true,
            SsaoRadius = 1.9f,
            SsaoIntensity = 1.55f,
            SsaoPower = 1.6f,
            SsaoDetail = 0.75f,
            SsaoHorizon = 0.05f,
            SsaoSharpness = 0.98f,
            SsaoLightAffect = 0.65f,

            // jemné farebné ladenie pre ACES (kontrast + sýtosť bez neónu)
            AdjustmentEnabled = true,
            AdjustmentBrightness = 1.05f,
            AdjustmentContrast = 1.09f,
            AdjustmentSaturation = 1.04f,

            // silnejší glow (pouličné lampy, svetlá áut, slnko v opare)
            GlowEnabled = true,
            GlowIntensity = 0.60f,
            GlowStrength = 1.35f,
            GlowBloom = 0.18f,
            GlowHdrThreshold = 0.95f,

            FogEnabled = true,
            // Depth hmla: do 12 % doľahu je čisto, na konci doľahu úplne hustá.
            // Nič za ňou sa nevykresľuje (kamera.Far + WorldCulling).
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogLightColor = new Color(0.58f, 0.61f, 0.63f),
            FogLightEnergy = 0.82f,
            FogDensity = 0.0042f,
            FogDepthBegin = 70f,
            FogDepthEnd = 500f,
            FogDepthCurve = 1.45f,
            FogAerialPerspective = 0.34f,
            FogSkyAffect = 0.24f,

            VolumetricFogEnabled = true,
            VolumetricFogDensity = 0.0016f,
            VolumetricFogAlbedo = new Color(0.76f, 0.79f, 0.82f),
            // vyššia anizotropia = viac dopredného rozptylu → viditeľné slnečné
            // lúče (god rays) v hmle popri budovách a stromoch
            VolumetricFogAnisotropy = 0.58f,
            VolumetricFogLength = 180f,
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
            LightEnergy = 1.12f,
            LightColor = new Color(1.0f, 0.93f, 0.82f),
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
            // objemové slnečné lúče (volumetric fog shafts) — sila sa ladí v ApplyFog
            LightVolumetricFogEnergy = 2.4f,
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
        _fill.LightEnergy = 0.30f * day + 0.08f * night;
        _fill.LightColor = new Color(0.58f, 0.66f, 0.80f).Lerp(new Color(0.40f, 0.48f, 0.72f), night);
    }

    /// <summary>Hladina z WaterBuilder — pre škálovanie odrazov podľa kvality.</summary>
    public static void SetWater(MeshInstance3D water) => _water = water;

    /// <summary>Búrka/dážď: zhusťuje hmlu, ale stále rešpektuje kvalitu (volumetrická
    /// hmla ostáva vypnutá pod q=0.45) a doľah z nastavení.</summary>
    public static void SetStorm(bool on)
    {
        if (_storm == on) return;
        _storm = on;
        ApplyFog();
    }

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

    private static float CurrentQuality()
        => _appliedQ >= 0f ? Mathf.Clamp(_appliedQ, 0f, 1f) : Mathf.Clamp(GameConfig.GraphicsQuality, 0f, 1f);

    /// <summary>Jednotný fog kontrolér: deň/noc (Main), búrka (WeatherFx),
    /// kvalita (volumetrická hmla) aj doľah idú cez jedno miesto.</summary>
    private static void ApplyFog()
    {
        if (_env == null) return;
        float q = CurrentQuality();
        float distance = Mathf.Clamp(GameConfig.RenderDistance, GameConfig.MinRenderDistance, GameConfig.MaxRenderDistance);
        _env.FogMode = Godot.Environment.FogModeEnum.Depth;
        _env.FogDepthBegin = distance * (_storm ? 0.06f : 0.12f);
        _env.FogDepthEnd = distance * (_storm ? 0.58f : 0.95f);
        _env.FogDepthCurve = _storm ? 1.65f : 1.35f;
        _env.FogDensity = _storm ? 0.0045f : 2.2f / distance;
        _env.FogAerialPerspective = _storm ? 0.56f : 0.36f;
        _env.FogSkyAffect = _storm ? 0.42f : 0.24f;

        _env.VolumetricFogEnabled = q >= 0.45f;
        _env.VolumetricFogDensity = (_storm ? 0.0034f : 0.0014f) * Mathf.Lerp(0.6f, 1.3f, q);
        _env.VolumetricFogLength = Mathf.Min(180f, distance * 0.45f);
        _env.VolumetricFogAnisotropy = _storm ? 0.30f : Mathf.Lerp(0.45f, 0.68f, q);
        _env.VolumetricFogAlbedo = _storm ? new Color(0.60f, 0.64f, 0.68f) : new Color(0.76f, 0.79f, 0.82f);
        // slnečné lúče cez hmytu: v búrke slabšie, v noci (slnko pod obzorom) nulové
        if (_sun != null)
        {
            float sunUp = Mathf.Clamp(_sun.LightEnergy / 1.12f, 0f, 1f);
            _sun.LightVolumetricFogEnergy = (q >= 0.45f ? 1f : 0f) * sunUp * (_storm ? 0.5f : Mathf.Lerp(1.6f, 3.2f, q));
        }
    }

    private static void ApplySunShadow()
    {
        if (_sun == null) return;
        float q = CurrentQuality();
        float distance = Mathf.Clamp(GameConfig.RenderDistance, GameConfig.MinRenderDistance, GameConfig.MaxRenderDistance);
        // vždy prepočítaj z q a doľahu — žiadne trvalé zmenšovanie cez Min(current)
        _sun.ShadowBlur = Mathf.Lerp(0.6f, 2.0f, q);
        _sun.DirectionalShadowMaxDistance = Mathf.Min(Mathf.Lerp(150f, 460f, q), distance * 0.8f);
        _sun.DirectionalShadowBlendSplits = true;
        var fq = q < 0.25f ? RenderingServer.ShadowQuality.Hard
               : q < 0.50f ? RenderingServer.ShadowQuality.SoftLow
               : q < 0.75f ? RenderingServer.ShadowQuality.SoftMedium
               : q < 0.95f ? RenderingServer.ShadowQuality.SoftHigh
               : RenderingServer.ShadowQuality.SoftUltra;
        RenderingServer.DirectionalSoftShadowFilterSetQuality(fq);
    }

    /// <summary>Doľah/hmla zo settings: hmla zhustne presne na konci doľahu,
    /// kamera aj visibility range končia tesne za ňou.</summary>
    private static void ApplyDistance(float distance)
    {
        if (_env == null) return;
        distance = Mathf.Clamp(distance, GameConfig.MinRenderDistance, GameConfig.MaxRenderDistance);
        if (Mathf.IsEqualApprox(distance, _appliedDist)) return;
        _appliedDist = distance;
        ApplyFog();
        ApplySunShadow();
        // SSR fade-out drž v medziach nového doľahu
        if (_appliedQ >= 0.45f)
            _env.SsrFadeOut = Mathf.Min(Mathf.Lerp(10f, 60f, _appliedQ), distance * 0.8f);
    }

    private static void Apply(float q)
    {
        if (_env == null) return;

        // ---------- SSR odrazy: kroky a dosah rastú s kvalitou ----------
        // GTA IV mokré ulice: SSR zapnuté už od strednej kvality
        _env.SsrEnabled = q >= 0.35f;
        _env.SsrMaxSteps = Mathf.RoundToInt(Mathf.Lerp(12f, 96f, q));
        _env.SsrFadeIn = Mathf.Lerp(0.30f, 0.10f, q);
        _env.SsrFadeOut = Mathf.Min(Mathf.Lerp(10f, 60f, q), GameConfig.RenderDistance * 0.8f);
        _env.SsrDepthTolerance = Mathf.Lerp(0.20f, 0.05f, q);

        // ---------- tienenie okolia: SSAO + SSIL ----------
        _env.SsaoEnabled = q >= 0.25f;
        _env.SsaoRadius = Mathf.Lerp(1.1f, 2.6f, q);
        _env.SsaoIntensity = 1.55f * Mathf.Lerp(0.50f, 1.15f, q);
        _env.SsaoPower = Mathf.Lerp(1.40f, 1.75f, q);
        _env.SsilEnabled = q >= 0.55f;
        _env.SsilRadius = Mathf.Lerp(3.5f, 8f, q);
        _env.SsilIntensity = 1.35f * Mathf.Lerp(0.3f, 1.0f, q);

        // ---------- globálne osvetlenie (SDFGI) len na extrémnej kvalite ----------
        _env.SdfgiEnabled = q >= 0.90f;
        _env.SdfgiEnergy = Mathf.Lerp(0.9f, 1.35f, q);
        _env.SdfgiMaxDistance = Mathf.Min(Mathf.Lerp(140f, 280f, q), GameConfig.RenderDistance);

        // ---------- glow: CycleBloom prepisuje GlowIntensity, meníme len Strength/Bloom ----------
        _env.GlowStrength = Mathf.Lerp(0.9f, 1.65f, q);
        _env.GlowBloom = Mathf.Lerp(0.10f, 0.20f, q);
        _env.GlowHdrThreshold = Mathf.Lerp(1.25f, 0.95f, q);

        // ---------- hmla a tiene smerového svetla (jednotné prepočítanie) ----------
        ApplyFog();
        ApplySunShadow();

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
