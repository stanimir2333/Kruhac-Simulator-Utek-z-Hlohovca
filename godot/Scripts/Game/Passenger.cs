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

        // Rovnaký človek ako chodci (PedModel); Peter má oranžovú vestu,
        // rifle a čiapku. Pravá ruka je samostatný uzol, aby mohol mávať.
        var vest = new Color(0.95f, 0.42f, 0.06f).SrgbToLinear();
        var capCol = new Color(0.95f, 0.58f, 0.08f).SrgbToLinear();

        var cloth = new Geo();
        var flesh = new Geo();
        PedModel.AddTorso(cloth, vest);
        PedModel.AddBody(flesh);
        PedModel.AddCap(flesh, capCol);
        PedModel.AddArm(cloth, flesh, new Vector3(-PedModel.ShoulderX, PedModel.ShoulderY, 0), -1, vest);
        MeshInstance(_body, cloth, Vector3.Zero);
        MeshInstance(_body, flesh, Vector3.Zero, skin: true);

        _arm = new Node3D { Position = new Vector3(PedModel.ShoulderX, PedModel.ShoulderY, 0) };
        _body.AddChild(_arm);
        var armCloth = new Geo();
        var armFlesh = new Geo();
        PedModel.AddArm(armCloth, armFlesh, Vector3.Zero, 1, vest);
        MeshInstance(_arm, armCloth, Vector3.Zero);
        MeshInstance(_arm, armFlesh, Vector3.Zero, skin: true);

        // Značka misie: plochý prstenec na zemi pod Petrom. Predtým bol otočený
        // o 90° okolo X (zvislý obruč) — z diaľky to bol obrovský žltý oblúk.
        _ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.72f, OuterRadius = 0.88f, Rings = 24, RingSegments = 8 },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 0.72f, 0.15f, 0.55f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                NoDepthTest = true,
            },
            Position = new Vector3(0, 0.06f, 0),
        };
        AddChild(_ring);

        Label = new Label3D
        {
            // GTA IV štýl: malý čistý štítok nad hlavou, nie obrovský zlatý nápis
            Text = "PETER",
            Position = new Vector3(0, 2.95f, 0),
            FontSize = 22,
            PixelSize = 0.035f,
            Modulate = new Color(0.95f, 0.94f, 0.90f),
            OutlineSize = 6,
            OutlineModulate = new Color(0.02f, 0.02f, 0.02f),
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
        // ruka zdvihnutá nad hlavu (rameno = koreň uzla), máva v rozsahu ±0,4 rad
        if (_arm != null) _arm.Rotation = new Vector3(0, 0, 1.86f + Mathf.Sin(_bob * 6f) * 0.40f);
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
    /// <summary>Jeden surface s vertex farbami; <paramref name="tint"/> je len fallback.</summary>
    private static void MeshInstance(Node3D parent, Geo geo, Vector3 pos, bool skin = false)
    {
        var mat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = skin ? 0.56f : 0.82f,
            MetallicSpecular = skin ? 0.42f : 0.28f,
            SubsurfScatterEnabled = skin,
            SubsurfScatterStrength = skin ? 0.18f : 0f,
            SubsurfScatterSkinMode = true,
        };
        parent.AddChild(new MeshInstance3D
        {
            Mesh = MeshKit.Commit(new[] { (geo, (Material)mat) }),
            Position = pos,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
    }
}
