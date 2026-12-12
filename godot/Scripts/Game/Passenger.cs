using Godot;

namespace Kruhac;

/// <summary>
/// Peter, zadávateľ misií, stojí pri štarte kolóny (s = 8, +7 m od pruhu).
/// Mával, komentuje a klávesou [F] zadáva misie.
/// Port src/game/peter.js.
/// </summary>
public partial class Passenger : Node3D
{
    public Vector2 Pos;
    public Label3D Label;
    public const float TalkRadius = 16f;
    public const float GreetRadius = 70f;

    private Node3D _body;
    private Node3D _arm;
    private MeshInstance3D _ring;
    private bool _greeted;
    private float _bob;
    private int _nextMission;
    private float _talkCooldown;

    private static readonly string[] IdleLines =
    {
        "PETER: Čau! Ja som Peter. Stojím tu od rána v kolóne.",
        "PETER: [F] = pokec · zadám ti misiu. Nemusíš vystupovať.",
        "PETER: Urbánek downhill? Ručná = SPACE, drift = body.",
        "PETER: Most ponad Váh? Celý čas cez 180, neškrtni zábradlie.",
        "PETER: Keď sa stratíš, napíš WARPPETER a som tu.",
        "PETER: Státie varí motor. Plíž sa plynulo, ako ja na obed.",
    };

    private static readonly string[] Briefs =
    {
        "PETER: Choď na Urbánek a nadriftuj 2 500 bodov. Ručná = SPACE. Drž sa v zóne!",
        "PETER: Preleť most ponad Váh celý cez 180 km/h. Zábradlia sa ani nedotkni!",
    };

    public void Build(HeightField hf, RoutePath route)
    {
        Pos = route.Pose(8, GameConfig.LaneOffset + 7, out _);
        float y = hf.GetHeight(Pos.X, Pos.Y);
        Position = new Vector3(Pos.X, y, Pos.Y);

        _body = new Node3D();
        AddChild(_body);

        var vest = Mat(new Color(1f, 0.48f, 0f), 0.2f);
        var jeans = Mat(new Color(0.14f, 0.20f, 0.36f));
        var skin = Mat(new Color(0.90f, 0.70f, 0.52f));
        var cap = Mat(new Color(1f, 0.68f, 0f));

        Box(_body, new Vector3(0.52f, 0.9f, 0.32f), new Vector3(0, 1.25f, 0), vest);
        Box(_body, new Vector3(0.42f, 0.75f, 0.30f), new Vector3(0, 0.55f, 0), jeans);
        Box(_body, new Vector3(0.2f, 0.12f, 0.34f), new Vector3(-0.16f, 0.08f, 0.04f), Mat(new Color(0.08f, 0.08f, 0.09f)));
        Box(_body, new Vector3(0.2f, 0.12f, 0.34f), new Vector3(0.16f, 0.08f, 0.04f), Mat(new Color(0.08f, 0.08f, 0.09f)));
        var head = Sphere(_body, 0.20f, new Vector3(0, 1.92f, 0), skin);
        _ = head;
        Box(_body, new Vector3(0.44f, 0.10f, 0.42f), new Vector3(0, 2.13f, 0), cap);
        Box(_body, new Vector3(0.34f, 0.06f, 0.24f), new Vector3(0, 2.08f, 0.20f), cap);

        _arm = new Node3D { Position = new Vector3(0.32f, 1.55f, 0) };
        _body.AddChild(_arm);
        Box(_arm, new Vector3(0.14f, 0.62f, 0.14f), new Vector3(0, -0.30f, 0), vest);

        _ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 1.1f, OuterRadius = 1.35f, Rings = 20, RingSegments = 6 },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 0.72f, 0.15f, 0.55f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            Position = new Vector3(0, 0.12f, 0),
            RotationDegrees = new Vector3(90, 0, 0),
        };
        AddChild(_ring);

        Label = new Label3D
        {
            Text = "PETER · MISIE",
            Position = new Vector3(0, 3.1f, 0),
            FontSize = 34,
            PixelSize = 0.05f,
            Modulate = new Color(1f, 0.8f, 0.25f),
            OutlineSize = 10,
            OutlineModulate = new Color(0.05f, 0.04f, 0.02f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = false,
        };
        AddChild(Label);
    }

    public void UpdatePeter(float dt, PlayerVehicle player, MissionSystem missions, Hud hud)
    {
        _bob += dt;
        if (_body != null)
            _body.Position = new Vector3(0, Mathf.Abs(Mathf.Sin(_bob * 2.2f)) * 0.06f, 0);
        if (_arm != null) _arm.Rotation = new Vector3(0, 0, -2.4f + Mathf.Sin(_bob * 6f) * 0.45f);
        if (_ring != null)
        {
            float s = 1f + 0.08f * Mathf.Sin(_bob * 2.4f);
            _ring.Scale = new Vector3(s, 1, s);
        }
        if (_talkCooldown > 0) _talkCooldown -= dt;

        float d = new Vector2(player.X, player.Z).DistanceTo(Pos);
        if (!_greeted && d < GreetRadius)
        {
            _greeted = true;
            _talkCooldown = 5;
            hud?.PeterSay("PETER máva pri krajnici: „Zastav pri mne a stlač [F] — mám pre teba misie!“", 6);
        }
        if (_greeted && d < TalkRadius && _talkCooldown <= 0 && missions.Active < 0)
        {
            _talkCooldown = 12;
            hud?.PeterSay(IdleLines[_nextMission % IdleLines.Length], 5);
        }
    }

    public void Interact(PlayerVehicle player, MissionSystem missions, Hud hud)
    {
        float d = new Vector2(player.X, player.Z).DistanceTo(Pos);
        if (d > TalkRadius)
        {
            hud?.Toast("Peter je ďaleko — vráť sa k štartu kolóny");
            return;
        }
        if (missions.Active >= 0)
        {
            hud?.PeterSay($"PETER: Makaj! {missions.Missions[missions.Active].Name} · ostáva {Mathf.Max(0, missions.TimeLeft):F0} s.", 5);
            return;
        }
        int i = _nextMission % 2;
        _nextMission++;
        missions.StartMission(i, player);
        hud?.PeterSay(Briefs[i], 7);
        hud?.Toast("MISIA ZAČALA · " + missions.Missions[i].Name);
    }

    // ---------- pomocníci ----------
    private static StandardMaterial3D Mat(Color c, float metal = 0.05f) => new()
    {
        AlbedoColor = c,
        Roughness = 0.8f,
        Metallic = metal,
    };

    private static void Box(Node3D parent, Vector3 size, Vector3 pos, Material mat)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = mat,
            Position = pos,
        });
    }

    private static MeshInstance3D Sphere(Node3D parent, float r, Vector3 pos, Material mat)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = r, Height = r * 2, RadialSegments = 10, Rings = 6 },
            MaterialOverride = mat,
            Position = pos,
        };
        parent.AddChild(mi);
        return mi;
    }
}
