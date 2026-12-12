using Godot;

namespace Kruhac;

/// <summary>
/// Atmosféra: ProceduralSkyMaterial, ACES tonemapping, exponeciálna aj
/// volumetrická hmla, Glow a smerové slnko s PCF soft tieňmi.
/// </summary>
public static class SkyEnvironment
{
    public static (DirectionalLight3D Sun, Godot.Environment Env) Build(Node3D parent)
    {
        var skyMat = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.26f, 0.45f, 0.72f),
            SkyHorizonColor = new Color(0.72f, 0.80f, 0.88f),
            SkyCurve = 0.18f,
            SkyEnergyMultiplier = 1.0f,
            GroundBottomColor = new Color(0.30f, 0.32f, 0.26f),
            GroundHorizonColor = new Color(0.62f, 0.66f, 0.62f),
            GroundCurve = 0.10f,
            SunAngleMax = 24f,
            SunCurve = 0.28f,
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
            TonemapExposure = 1.05f,
            TonemapWhite = 6f,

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
            VolumetricFogDensity = 0.0012f,
            VolumetricFogAlbedo = new Color(0.76f, 0.82f, 0.88f),
            VolumetricFogLength = 140f,
            VolumetricFogDetailSpread = 1.4f,
            VolumetricFogAmbientInject = 0.6f,
            VolumetricFogSkyAffect = 0.25f,
        };
        parent.AddChild(new WorldEnvironment { Name = "Prostredie", Environment = env });

        var sun = new DirectionalLight3D
        {
            Name = "Slnko",
            RotationDegrees = new Vector3(-42, 138, 0),
            LightEnergy = 1.25f,
            LightColor = new Color(1.0f, 0.96f, 0.88f),
            ShadowEnabled = true,
            ShadowBias = 0.06f,
            ShadowNormalBias = 1.2f,
            ShadowBlur = 1.0f,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
            DirectionalShadowMaxDistance = 380f,
            SkyMode = DirectionalLight3D.SkyModeEnum.LightAndSky,
        };
        parent.AddChild(sun);
        return (sun, env);
    }
}
