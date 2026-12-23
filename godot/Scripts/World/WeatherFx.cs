using Godot;

namespace Kruhac;

/// <summary>
/// Počasie a sezóna: padajúci sneh + snehová pokrývka terénu (ZIMA),
/// dážď (BURKA), padajúce listy. Častice žijú v kvádri okolo kamery.
/// Port src/world/snow.js, leaves.js a dažďovej časti storm.js.
/// </summary>
public partial class WeatherFx : Node3D
{
    private CpuParticles3D _snow, _rain, _leaves;
    private ShaderMaterial _terrainMat;
    private Godot.Environment _env;
    private float _snowAmount;
    public float SnowAmount => _snowAmount;
    public bool Raining { get; private set; }

    public void Init(Node3D parent, ShaderMaterial terrainMat, Godot.Environment env)
    {
        _terrainMat = terrainMat;
        _env = env;

        _snow = MakeParticles(parent, "Sneh", 900, 9f,
            new Vector3(60, 26, 60), new Vector3(0, -2.1f, 0), 18,
            new Vector2(0.10f, 0.10f), new Color(0.95f, 0.96f, 1f, 0.95f), false);
        _rain = MakeParticles(parent, "Dážď", 1400, 1.1f,
            new Vector3(44, 22, 44), new Vector3(0, -24f, 0), 12,
            new Vector2(0.025f, 0.65f), new Color(0.62f, 0.72f, 0.85f, 0.45f), false);
        _leaves = MakeParticles(parent, "Listy", 140, 11f,
            new Vector3(34, 10, 34), new Vector3(0.4f, -0.75f, 0.2f), 60,
            new Vector2(0.10f, 0.07f), new Color(0.62f, 0.52f, 0.18f, 0.9f), true);

        _snow.Visible = false;
        _rain.Visible = false;
    }

    private static CpuParticles3D MakeParticles(Node3D parent, string name, int amount, float life,
        Vector3 box, Vector3 gravity, float spread, Vector2 size, Color color, bool bright)
    {
        var mat = new StandardMaterial3D
        {
            ShadingMode = bright ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
            AlbedoColor = color,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            VertexColorUseAsAlbedo = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var p = new CpuParticles3D
        {
            Name = name,
            Amount = amount,
            Lifetime = life,
            Preprocess = life * 0.7f,
            LocalCoords = false,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box,
            EmissionBoxExtents = box,
            Gravity = gravity,
            Direction = new Vector3(0, -1, 0),
            Spread = spread,
            InitialVelocityMin = 0.2f,
            InitialVelocityMax = 1.4f,
            ScaleAmountMin = 0.5f,
            ScaleAmountMax = 1.3f,
            Color = Colors.White,
            Mesh = new QuadMesh { Size = size, Material = mat },
        };
        parent.AddChild(p);
        return p;
    }

    public void SetSnow(float amount)
    {
        _snowAmount = Mathf.Clamp(amount, 0, 1);
        if (_snow != null) _snow.Visible = _snowAmount > 0.01f;
        _terrainMat?.SetShaderParameter("snow_amount", _snowAmount);
        VegetationBuilder.SetSnow(_snowAmount);
        GrassSystem.SetSnow(_snowAmount);
    }

    public void SetRain(bool on)
    {
        Raining = on;
        if (_rain != null) _rain.Visible = on;
        float wet = on ? 1f : 0f;
        _terrainMat?.SetShaderParameter("wetness", wet);
        GrassSystem.SetWetness(wet);
        RoadBuilder.SetWetness(wet);
        if (_env != null)
        {
            float dist = GameConfig.RenderDistance;
            _env.FogDepthBegin = on ? dist * 0.06f : dist * 0.12f;
            _env.FogDepthEnd = on ? dist * 0.58f : dist * 0.95f;
            _env.FogDensity = on ? 0.0045f : 2.2f / dist;
            _env.FogLightColor = on ? new Color(0.46f, 0.52f, 0.58f) : new Color(0.68f, 0.76f, 0.84f);
            _env.VolumetricFogDensity = on ? 0.0038f : 0.0012f;
        }
    }

    public void Update(float dt, Vector3 focus)
    {
        if (_snow != null) _snow.Position = focus + Vector3.Up * 20f;
        if (_rain != null) _rain.Position = focus + Vector3.Up * 16f;
        if (_leaves != null) _leaves.Position = focus + Vector3.Up * 7f;
    }
}
