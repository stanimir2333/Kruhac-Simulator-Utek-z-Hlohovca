using Godot;

namespace Kruhac;

/// <summary>
/// Vzdialené auto iného hráča v multiplayeri. Vizuál je rovnaký loftovaný
/// sedan ako hráčovo auto (CarModels), lak podľa slotu hráča a menovka nad
/// strechou. Stav chodí zo siete ~15 Hz; pozícia a heading sa vyhladzujú.
/// </summary>
public partial class RemoteCar : Node3D
{
    public int PlayerId;
    public string PlayerName = "Hráč";

    private Label3D _label;
    private Vector3 _targetPos;
    private float _targetHeading;
    private Vector3 _pos;
    private float _heading;
    private bool _hasState;

    public void Build(int id, string name, Color paintColor)
    {
        PlayerId = id;
        PlayerName = name;
        Name = $"RemoteCar{id}";

        var paint = new StandardMaterial3D
        {
            AlbedoColor = paintColor,
            Metallic = 0.28f,
            Roughness = 0.36f,
            ClearcoatEnabled = true,
            Clearcoat = 0.85f,
            ClearcoatRoughness = 0.07f,
            MetallicSpecular = 0.52f,
            VertexColorUseAsAlbedo = true,
        };
        var mesh = CarModels.Build(0, withWheels: true, lod: false);
        var body = new MeshInstance3D
        {
            Name = "Karoséria",
            Mesh = mesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        body.SetSurfaceOverrideMaterial(0, paint);
        AddChild(body);

        _label = new Label3D
        {
            Name = "Menovka",
            Text = name,
            Position = new Vector3(0, 2.05f, 0),
            FontSize = 44,
            PixelSize = 0.012f,
            Modulate = new Color(1f, 0.96f, 0.86f),
            OutlineSize = 12,
            OutlineModulate = new Color(0.03f, 0.04f, 0.06f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            DoubleSided = true,
            Shaded = false,
            NoDepthTest = false,
        };
        AddChild(_label);
    }

    public void SetPlayerName(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        PlayerName = name;
        if (_label != null) _label.Text = name;
    }

    /// <summary>Cieľový stav zo siete. Prvý stav sa hneď nasnapuje (bez skoku z 0,0,0).</summary>
    public void SetState(Vector3 pos, float heading)
    {
        _targetPos = pos;
        _targetHeading = heading;
        if (!_hasState)
        {
            _hasState = true;
            _pos = pos;
            _heading = heading;
            Position = pos;
            Rotation = new Vector3(0, heading, 0);
        }
    }

    public override void _Process(double delta)
    {
        if (!_hasState) return;
        float dt = Mathf.Min((float)delta, 0.05f);
        float k = 1f - Mathf.Exp(-14f * dt);
        _pos = _pos.Lerp(_targetPos, k);
        _heading = Mathf.LerpAngle(_heading, _targetHeading, k);
        Position = _pos;
        Rotation = new Vector3(0, _heading, 0);
    }
}
