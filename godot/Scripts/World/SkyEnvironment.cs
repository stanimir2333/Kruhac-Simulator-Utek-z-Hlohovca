using Godot;

namespace Kruhac;

/// <summary>
/// Atmosféra: ProceduralSkyMaterial, ACES tonemapping, exponeciálna aj
/// volumetrická hmla, Glow a smerové slnko s PCF soft tieňmi.
/// </summary>
public static class SkyEnvironment
{
    public static (DirectionalLight3D Sun, DirectionalLight3D Moon, Godot.Environment Env) Build(Node3D parent)
    {
        var skyMat = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.22f, 0.42f, 0.74f),
            SkyHorizonColor = new Color(0.74f, 0.82f, 0.90f),
            SkyCurve = 0.16f,
            SkyEnergyMultiplier = 1.12f,
            GroundBottomColor = new Color(0.32f, 0.34f, 0.27f),
            GroundHorizonColor = new Color(0.66f, 0.70f, 0.64f),
            GroundCurve = 0.10f,
            SunAngleMax = 16f,
            SunCurve = 0.18f,
        };
        var sky = new Sky { SkyMaterial = skyMat };

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.85f,
            AmbientLightEnergy = 0.9f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 1.06f,
            TonemapWhite = 6f,

            // priestorové tienenie: dostane hĺbku do zákutí, pod stromy a pod autá
            SsaoEnabled = true,
            SsaoRadius = 1.7f,
            SsaoIntensity = 1.65f,
            SsaoPower = 1.45f,
            SsaoDetail = 0.6f,
            SsaoHorizon = 0.06f,
            SsaoSharpness = 0.98f,
            SsaoLightAffect = 0.55f,

            // jemné farebné ladenie, aby HDR scéna nebola vyblednutá
            AdjustmentEnabled = true,
            AdjustmentBrightness = 1.02f,
            AdjustmentContrast = 1.06f,
            AdjustmentSaturation = 1.10f,

            GlowEnabled = true,
            GlowIntensity = 0.32f,
            GlowStrength = 1.0f,
            GlowBloom = 0.10f,
            GlowHdrThreshold = 1.15f,

            FogEnabled = true,
            FogMode = Godot.Environment.FogModeEnum.Exponential,
            FogLightColor = new Color(0.68f, 0.76f, 0.84f),
            FogLightEnergy = 0.9f,
            FogDensity = 0.00012f,
            FogAerialPerspective = 0.55f,
            FogSkyAffect = 0.25f,

            VolumetricFogEnabled = true,
            VolumetricFogDensity = 0.0011f,
            VolumetricFogAlbedo = new Color(0.78f, 0.84f, 0.90f),
            VolumetricFogAnisotropy = 0.35f,
            VolumetricFogLength = 160f,
            VolumetricFogDetailSpread = 1.6f,
            VolumetricFogAmbientInject = 0.6f,
            VolumetricFogSkyAffect = 0.25f,
        };
        parent.AddChild(new WorldEnvironment { Name = "Prostredie", Environment = env });

        var sun = new DirectionalLight3D
        {
            Name = "Slnko",
            RotationDegrees = new Vector3(-42, 138, 0),
            LightEnergy = 1.45f,
            LightColor = new Color(1.0f, 0.96f, 0.88f),
            ShadowEnabled = true,
            ShadowBias = 0.05f,
            ShadowNormalBias = 1.0f,
            ShadowBlur = 1.2f,
            LightAngularDistance = 0.6f,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
            DirectionalShadowMaxDistance = 380f,
            DirectionalShadowBlendSplits = true,
            SkyMode = DirectionalLight3D.SkyModeEnum.LightAndSky,
        };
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
        return (sun, moon, env);
    }
}
