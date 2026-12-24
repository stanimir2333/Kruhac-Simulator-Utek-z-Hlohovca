using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Príbehová kampaň: 10 misií, 2 akty. Act I — Zámok (krádež Octavie,
/// vyzdvihnutie Petra pod mostom, útek pred mestskou policiou, skrýša pri
/// Urbánku, nočný drift). Act II — Hlohovecká realita (uzavretý most,
/// kruháčová zápcha, vojna o parkovanie na Sihoti, výtlky na okreske,
/// finálny sprint na stanicu). Medzi misiami hrá CutsceneManager filmové
/// scénky s kĺbovými rigmi JÁ a Petra (PanicSit v aute, SmokeChill pri
/// kapote). Po misii 10 sa odomkne Voľná jazda a všetky misie idú
/// replayovať z mapy [M] (čísla 1–0).
///
/// Stav pre HUD/minimapu má rovnaký tvar ako starý MissionSystem
/// (Active, TimeLeft, StatLine, Progress), takže Hud/Minimap len čítajú.
/// </summary>
public partial class MissionManager : Node
{
    // ---------- definície misií ----------
    public sealed class MissionDef
    {
        public string Name = "";
        public string Hint = "";
        public float Limit;      // 0 = bez limitu
        public float Target;
    }

    public readonly MissionDef[] Missions =
    {
        new() { Name = "MISIA 1 · RÁNO NA ZÁMKU",      Hint = "naštartuj Octaviu [F pri aute] a zíď z kopca na hlavnú cestu", Limit = 0,   Target = 180 },
        new() { Name = "MISIA 2 · POD MOSTOM",         Hint = "most Váh · vyzdvihni Petra pod mostom do 180 s",               Limit = 180, Target = 0 },
        new() { Name = "MISIA 3 · SIRÉNY NA 513-KE",   Hint = "strat políciu z dohľadu na 3 s",                                 Limit = 240, Target = 3 },
        new() { Name = "MISIA 4 · SKRÝŠA PRI URBÁNKU", Hint = "vyjdi na Urbánek nad mestom",                                    Limit = 240, Target = 0 },
        new() { Name = "MISIA 5 · NOČNÝ DRIFT CEZ MESTO", Hint = "1 000 drift bodov · ručná brzda = SPACE",                     Limit = 360, Target = 1000 },
        new() { Name = "MISIA 6 · ZASE ZAVRETÝ MOST!", Hint = "prejdi okolo bariér a pokračuj za mostom",                       Limit = 240, Target = 0 },
        new() { Name = "MISIA 7 · NEKONEČNÝ KRUHÁČ",   Hint = "4 kruháče v poradí · klaksón [H] uvoľní stres",                 Limit = 280, Target = 4 },
        new() { Name = "MISIA 8 · PARKOVANIE NA SIHOTI", Hint = "zaparkuj na 3 miestach · zastav v kruhu, neškrab autá",         Limit = 180, Target = 3 },
        new() { Name = "MISIA 9 · TANKODROM NA OKRESKE", Hint = "obchádzaj výtlky · v zelenom kruhu sa opravíš [FIXCAR zóna]",  Limit = 240, Target = 0 },
        new() { Name = "MISIA 10 · POSLEDNÝ VLAK ZO STANICE", Hint = "z Zámku na stanicu · 3 hviezdičky polície",               Limit = 300, Target = 0 },
    };

    public string[] MissionNames
    {
        get
        {
            var arr = new string[Missions.Length];
            for (int i = 0; i < Missions.Length; i++) arr[i] = Missions[i].Name;
            return arr;
        }
    }

    // ---------- verejný stav (HUD / minimapa) ----------
    public int Active { get; private set; } = -1;
    public float TimeLeft { get; private set; }
    public string StatLine { get; private set; } = "";
    public float Progress { get; private set; }
    public bool Finished { get; private set; }
    public bool CampaignStarted { get; private set; }
    public bool FreeRoamUnlocked { get; private set; }
    public readonly bool[] Completed = new bool[10];
    public int WantedStars { get; private set; }
    public bool HasTarget { get; private set; }
    public Vector2 TargetPos;
    public float TargetRadius = 30f;
    public readonly List<Vector3> PolicePositions = new();

    // ---------- wiring (nastavuje Main) ----------
    public PlayerVehicle Player;
    public RoutePath Route;
    public HeightField Heights;
    public Hud Hud;
    public CutsceneManager Cutscene;
    public CharacterRig RigJa;
    public CharacterRig RigPeter;
    public Action<float> SetDayPhase;      // t: 0 = poludnie, 0,25 ≈ západ, 0,5 = polnoc
    public Func<float> GetDayPhase = () => 0f;
    public Action<bool> SetTimeFrozen;

    // ---------- interný stav ----------
    private bool _objective;
    private int _stage;
    private float _driftBase, _lastDrift, _driftGain;
    private int _hitsBase;
    private Vector2 _m1Start;
    private Vector3 _peterSeatLocal = new(0.40f, 0.30f, 0.05f);
    private bool _peterInCar;
    private float _peterTalkT;
    private float _losTimer;
    private int _roundsDone;
    private readonly List<float> _roundList = new();
    private int _parked;
    private float _parkStopT;
    private int _scrapes;
    private float _scrapeCooldown;
    private bool _parkZoneActive;
    private readonly List<Vector3> _potholes = new();
    private bool _fixedOnce;
    private float _potholeCooldown;
    private Vector2 _endTarget;
    private readonly List<(Vector3 C, float R)> _blockers = new();
    private float _blockCooldown;
    private int _barrierHits;

    private Node3D _props;
    private readonly List<Node3D> _policeCars = new();
    private readonly List<(MeshInstance3D Red, MeshInstance3D Blue, OmniLight3D Light)> _beacons = new();
    private float _beaconT;
    private readonly List<Vector3> _policePos = new();
    private MeshInstance3D _marker;
    private Label3D _markerLabel;
    private readonly RandomNumberGenerator _rng = new() { Seed = 513513 };

    public void Setup()
    {
        _props = new Node3D { Name = "Kampaňové rekvizity" };
        AddChild(_props);
        BuildMarker();
        if (RigJa != null) RigJa.Visible = false;
        if (RigPeter != null) RigPeter.Visible = false;
        // načítaj splnené misie z uloženého progresu (user://kruhac_progress.cfg)
        for (int i = 0; i < Completed.Length && i < ProgressSave.MissionCount; i++)
            Completed[i] = ProgressSave.MissionDone[i];
        FreeRoamUnlocked = ProgressSave.AllMissionsDone();
    }

    // ================= VEREJNÉ API =================

    /// <summary>Hlavný [F] — zadá ďalšiu nesplnenú misiu, alebo povie stav.</summary>
    public void Interact()
    {
        if (Cutscene != null && Cutscene.Playing) return;
        if (Active >= 0)
        {
            Hud?.PeterSay($"PETER: Makaj! {Missions[Active].Name} · {StatLine}", 5);
            return;
        }
        int next = -1;
        for (int i = 0; i < Completed.Length; i++)
            if (!Completed[i]) { next = i; break; }
        if (next < 0)
        {
            Hud?.Toast("VOĽNÁ JAZDA · misie si vyber v mape [M] číslami 1–0");
            Hud?.PeterSay("PETER: Hotovo, šéfe. Celé Hlohovce je tvoje. V mape [M] si pustíš ktorúkoľvek misiu znova.", 6);
            return;
        }
        StartMission(next);
    }

    public void Cancel()
    {
        Active = -1;
        Finished = false;
        _objective = false;
        WantedStars = 0;
        _peterInCar = false;
        ClearDynamic();
        HasTarget = false;
    }

    /// <summary>Spustí misiu. skipIntro = preskočí úvodnú scénku (selftest/screenshoty).</summary>
    public void StartMission(int index, bool replay = false, bool skipIntro = false)
    {
        if (Cutscene != null && Cutscene.Playing) Cutscene.Skip();
        ClearDynamic();
        CampaignStarted = true;
        Active = ((index % 10) + 10) % 10;
        var m = Missions[Active];
        TimeLeft = m.Limit;
        Finished = false;
        Progress = 0;
        StatLine = "";
        _objective = false;
        _stage = 0;
        _losTimer = 0;
        _roundsDone = 0;
        _parked = 0;
        _scrapes = 0;
        _driftGain = 0;
        _barrierHits = 0;
        _fixedOnce = false;
        _potholeCooldown = 0;
        _blockCooldown = 0;
        _driftBase = _lastDrift = Player != null ? Player.DriftTotal : 0;
        _hitsBase = Player != null ? Player.CollisionHits : 0;
        WantedStars = 0;
        _peterInCar = false;
        HasTarget = false;

        switch (Active)
        {
            case 0: SetupM1(skipIntro); break;
            case 1: SetupM2(); break;
            case 2: SetupM3(); break;
            case 3: SetupM4(); break;
            case 4: SetupM5(); break;
            case 5: SetupM6(skipIntro); break;
            case 6: SetupM7(); break;
            case 7: SetupM8(skipIntro); break;
            case 8: SetupM9(); break;
            case 9: SetupM10(); break;
        }
        GD.Print($"[kampaň] štart {m.Name} replay={replay}");
    }

    /// <summary>Hlavná slučka — volá Main každý snímok po legacy misiách.</summary>
    public void UpdateCampaign(float dt)
    {
        UpdatePolice(dt);
        UpdateBeacons(dt);
        if (_peterInCar) SeatPeterInCar();
        if (Active < 0) return;
        if (Cutscene != null && Cutscene.Playing) return;

        var m = Missions[Active];
        if (_objective && m.Limit > 0)
        {
            TimeLeft -= dt;
            if (TimeLeft <= 0) { Fail("čas vypršal"); return; }
        }
        if (!_objective) return;
        switch (Active)
        {
            case 0: UpdateM1(dt); break;
            case 1: UpdateM2(dt); break;
            case 2: UpdateM3(dt); break;
            case 3: UpdateM4(dt); break;
            case 4: UpdateM5(dt); break;
            case 5: UpdateM6(dt); break;
            case 6: UpdateM7(dt); break;
            case 7: UpdateM8(dt); break;
            case 8: UpdateM9(dt); break;
            case 9: UpdateM10(dt); break;
        }
    }

    // ================= CIELE + PROGREs =================

    private void Complete(int nextMission, string toast)
    {
        Completed[Active] = true;
        ProgressSave.SetMissionDone(Active);
        Hud?.Toast("MISIA SPLNENÁ · " + toast);
        GD.Print($"[kampaň] splnené: {Missions[Active].Name}");
        int done = Active;
        Active = -1;
        Finished = true;
        _objective = false;
        WantedStars = 0;
        HasTarget = false;
        ClearDynamic();
        if (done == 9)
        {
            FreeRoamUnlocked = true;
            PlayFinaleOutro();
            return;
        }
        if (nextMission >= 0) StartMission(nextMission);
        else
        {
            Hud?.Toast("VOĽNÁ JAZDA ODOMKNUTÁ · replay misií v mape [M]");
            Hud?.PeterSay("PETER: Misia splnená! Stlač [F] a dám ti ďalšiu, alebo si vyber v mape [M].", 6);
        }
    }

    private void Fail(string reason)
    {
        string name = Active >= 0 ? Missions[Active].Name : "";
        Hud?.Toast($"MISIA ZLYHALA · {reason}");
        Hud?.PeterSay($"PETER: {reason.CapitalizeFirst()}… Nevadí, vydýchni. [F] = znova, mapa [M] = výber misie.", 6);
        GD.Print($"[kampaň] zlyhala {name}: {reason}");
        Active = -1;
        Finished = true;
        _objective = false;
        WantedStars = 0;
        HasTarget = false;
        _peterInCar = false;
        ClearDynamic();
    }

    private void BeginObjective(string toast)
    {
        _objective = true;
        Hud?.Toast(toast);
    }

    private void SetTarget(Vector2 pos, float radius, string label)
    {
        TargetPos = pos;
        TargetRadius = radius;
        HasTarget = true;
        if (_marker != null)
        {
            float y = Heights != null ? Heights.GetHeight(pos.X, pos.Y) : 0;
            _marker.GlobalPosition = new Vector3(pos.X, y + 0.08f, pos.Y);
            _marker.Visible = true;
        }
        if (_markerLabel != null) _markerLabel.Text = label;
    }

    private void ClearDynamic()
    {
        if (_props != null)
            foreach (var c in _props.GetChildren()) c.QueueFree();
        _policeCars.Clear();
        _beacons.Clear();
        _policePos.Clear();
        PolicePositions.Clear();
        _potholes.Clear();
        _blockers.Clear();
        if (_marker != null) _marker.Visible = false;
        if (_markerLabel != null) _markerLabel.Visible = false;
    }

    // ================= POMOCNÍCI =================

    private Vector2 PlayerXZ => new(Player.X, Player.Z);

    private float PlayerS() => Route.NearestS(PlayerXZ);

    private Vector3 GroundAt(Vector2 xz, float s = -1)
    {
        float y = Heights.GetHeight(xz.X, xz.Y);
        if (Route != null)
        {
            float ss = s >= 0 ? s : Route.NearestS(xz);
            y = Heights.WheelGroundY(xz.X, xz.Y, ss, Route.LateralAt(ss, xz));
        }
        return new Vector3(xz.X, y, xz.Y);
    }

    private void WarpPlayer(Vector2 xz, float latHintForRoad = 0)
    {
        float s = Route.NearestS(xz);
        Vector2 q = Route.Pose(s, latHintForRoad, out float h);
        Player.ResetTo(q.X, q.Y, Heights.WheelGroundY(q.X, q.Y, s, latHintForRoad), h);
    }

    private void WarpPlayerToS(float s, float lat)
    {
        Vector2 q = Route.Pose(s, lat, out float h);
        Player.ResetTo(q.X, q.Y, Heights.WheelGroundY(q.X, q.Y, s, lat), h);
    }

    private static Vector3 Fwd(float heading) => new(Mathf.Sin(heading), 0, Mathf.Cos(heading));

    private static Basis BasisFromHeading(float heading) => Basis.FromEuler(new Vector3(0, heading, 0));

    private void PlaceRig(CharacterRig rig, Vector3 pos, float faceHeading)
    {
        if (rig == null) return;
        rig.GlobalPosition = pos;
        rig.Rotation = new Vector3(0, faceHeading, 0);
        rig.Visible = true;
    }

    private static float HeadingTo(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        return Mathf.Atan2(d.X, d.Z);
    }

    private void SeatPeterInCar()
    {
        if (RigPeter == null || Player == null) return;
        var wp = new Vector3(Player.X, Player.Y, Player.Z) + BasisFromHeading(Player.Heading) * _peterSeatLocal;
        RigPeter.GlobalPosition = wp;
        RigPeter.Rotation = new Vector3(0, Player.Heading, 0);
        RigPeter.Visible = true;
        if (RigPeter.CurrentAnim != "PanicSit") RigPeter.PlayAnim("PanicSit");
    }

    private void PeterShout(string text, float sec = 4f)
    {
        _peterTalkT = sec;
        RigPeter?.PlayAnim("PanicSit");
        Hud?.PeterSay("PETER: " + text, sec);
    }

    private static Material VertexMat(float rough = 0.85f) => new StandardMaterial3D
    {
        VertexColorUseAsAlbedo = true,
        Roughness = rough,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    private static MeshInstance3D GeoMesh(Geo g, Material mat, string name = "")
    {
        return new MeshInstance3D
        {
            Name = name,
            Mesh = MeshKit.Commit(new[] { (g, mat) }),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
    }

    private Label3D MakeLabel(string text, Color col, float size = 0.045f)
    {
        return new Label3D
        {
            Text = text,
            FontSize = 40,
            PixelSize = size,
            Modulate = col,
            OutlineSize = 10,
            OutlineModulate = new Color(0.02f, 0.03f, 0.03f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
        };
    }

    private void BuildMarker()
    {
        _marker = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 2.6f, OuterRadius = 3.0f, Rings = 32, RingSegments = 8 },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 0.72f, 0.15f, 0.75f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                NoDepthTest = true,
            },
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_marker);
        _markerLabel = MakeLabel("", new Color(1f, 0.8f, 0.25f));
        _markerLabel.Position = new Vector3(0, 3.2f, 0);
        _markerLabel.Visible = false;
        _marker.AddChild(_markerLabel);
    }

    private void ShowMarkerLabel(bool on)
    {
        if (_markerLabel != null) _markerLabel.Visible = on && HasTarget;
    }

    // ---------- rekvizity: bariéry, kužele, majáky ----------

    private void SpawnBarricade(Vector3 pos, float heading, float width = 3.4f, bool beacon = true)
    {
        var root = new Node3D { Name = "Bariéra" };
        root.Rotation = new Vector3(0, heading, 0);
        _props.AddChild(root);
        root.GlobalPosition = pos;

        var g = new Geo();
        var orange = new Color(0.95f, 0.42f, 0.05f);
        var white = new Color(0.92f, 0.92f, 0.90f);
        var dark = new Color(0.12f, 0.12f, 0.13f);
        // doska so striedajúcimi pruhmi
        for (int i = 0; i < 6; i++)
        {
            float x = -width * 0.5f + width * (i + 0.5f) / 6f;
            g.RoundedBox(new Vector3(x, 0.95f, 0), new Vector3(width / 6f - 0.02f, 0.30f, 0.07f),
                i % 2 == 0 ? orange : white, 0.15f);
        }
        g.RoundedBox(new Vector3(-width * 0.5f + 0.12f, 0.45f, 0), new Vector3(0.10f, 0.90f, 0.10f), dark, 0.2f);
        g.RoundedBox(new Vector3(width * 0.5f - 0.12f, 0.45f, 0), new Vector3(0.10f, 0.90f, 0.10f), dark, 0.2f);
        g.RoundedBox(new Vector3(-width * 0.5f + 0.12f, 0.05f, 0), new Vector3(0.34f, 0.08f, 0.30f), dark, 0.2f);
        g.RoundedBox(new Vector3(width * 0.5f - 0.12f, 0.05f, 0), new Vector3(0.34f, 0.08f, 0.30f), dark, 0.2f);
        root.AddChild(GeoMesh(g, VertexMat(0.8f), "Doska"));

        // StaticBody3D kolízia (hrá expicitne rieši MissionManager manuálne)
        var body = new StaticBody3D();
        var shape = new CollisionShape3D();
        shape.Shape = new BoxShape3D { Size = new Vector3(width, 1.1f, 0.5f) };
        shape.Position = new Vector3(0, 0.55f, 0);
        body.AddChild(shape);
        root.AddChild(body);

        if (beacon)
        {
            var lamp = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.22f, 0.16f, 0.22f) },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(1f, 0.55f, 0.08f),
                    EmissionEnabled = true,
                    Emission = new Color(1f, 0.55f, 0.08f),
                    EmissionEnergyMultiplier = 2.2f,
                },
                Position = new Vector3(0, 1.22f, 0),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(lamp);
            var light = new OmniLight3D
            {
                Position = new Vector3(0, 1.4f, 0),
                LightColor = new Color(1f, 0.6f, 0.12f),
                LightEnergy = 0.9f,
                OmniRange = 9f,
                ShadowEnabled = false,
            };
            root.AddChild(light);
            _beacons.Add((lamp, lamp, light)); // rovnaký mesh: bliká energia svetla
        }

        _blockers.Add((pos, width * 0.55f));
    }

    private void SpawnCone(Vector3 pos)
    {
        var g = new Geo();
        var orange = new Color(0.95f, 0.42f, 0.05f);
        var white = new Color(0.92f, 0.92f, 0.90f);
        g.Tube(new Vector3(0, 0.02f, 0), new Vector3(0, 0.52f, 0), 0.17f, 0.045f, orange, 12);
        g.Tube(new Vector3(0, 0.24f, 0), new Vector3(0, 0.34f, 0), 0.128f, 0.108f, white, 12, caps: false);
        g.RoundedBox(new Vector3(0, 0.025f, 0), new Vector3(0.36f, 0.05f, 0.36f), orange.Darkened(0.15f), 0.25f);
        var mi = GeoMesh(g, VertexMat(0.85f), "Kužel");
        _props.AddChild(mi);
        mi.GlobalPosition = pos;
        _blockers.Add((pos, 0.45f));
    }

    private void SpawnBarrierLine(float s, float[] lats, bool withCones = true)
    {
        foreach (float lat in lats)
        {
            Vector2 xz = Route.Pose(s, lat, out float h);
            SpawnBarricade(GroundAt(xz, s), h + Mathf.Pi / 2f);
            if (withCones)
            {
                Vector2 c1 = Route.Pose(s - 6, lat - 1.8f, out _);
                Vector2 c2 = Route.Pose(s + 6, lat + 1.8f, out _);
                SpawnCone(GroundAt(c1, s - 6));
                SpawnCone(GroundAt(c2, s + 6));
            }
        }
    }

    /// <summary>Manuálna kolízia s rekvizitami (hráčova fyzika je kinematická).</summary>
    private bool ResolveBlockers()
    {
        if (_blockCooldown > 0) _blockCooldown -= 0.016f;
        bool hit = false;
        Vector2 pp = PlayerXZ;
        foreach (var (c, r) in _blockers)
        {
            Vector2 cen = new(c.X, c.Z);
            float d = pp.DistanceTo(cen);
            float minD = r + 1.15f;
            if (d >= minD || d < 1e-4f) continue;
            Vector2 n = (pp - cen) / d;
            pp = cen + n * minD;
            Player.X = pp.X; Player.Z = pp.Y;
            if (_blockCooldown <= 0)
            {
                _blockCooldown = 0.6f;
                _barrierHits++;
                Player.Speed *= 0.35f;
                Player.LatV *= 0.4f;
                Player.Stress = Mathf.Min(1f, Player.Stress + 0.25f);
                Hud?.Toast("BARIÉRA! Pozor na podvozok");
                hit = true;
            }
        }
        return hit;
    }

    // ---------- polícia ----------

    private void SpawnPolice(int count)
    {
        ClearPoliceOnly();
        for (int i = 0; i < count; i++)
        {
            var car = new Node3D { Name = "PolicajnéPremium" };
            var mi = new MeshInstance3D
            {
                Mesh = CarModels.Build(0, true),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            car.AddChild(mi);
            // majáky: červený + modrý box na streche
            var red = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.34f, 0.14f, 0.22f) },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.9f, 0.08f, 0.06f),
                    EmissionEnabled = true,
                    Emission = new Color(1f, 0.1f, 0.08f),
                    EmissionEnergyMultiplier = 2.4f,
                },
                Position = new Vector3(-0.22f, 1.58f, -0.2f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            var blue = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.34f, 0.14f, 0.22f) },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.1f, 0.25f, 0.95f),
                    EmissionEnabled = true,
                    Emission = new Color(0.15f, 0.3f, 1f),
                    EmissionEnergyMultiplier = 2.4f,
                },
                Position = new Vector3(0.22f, 1.58f, -0.2f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            car.AddChild(red);
            car.AddChild(blue);
            var light = new OmniLight3D
            {
                Position = new Vector3(0, 1.9f, 0),
                LightColor = new Color(0.5f, 0.4f, 1f),
                LightEnergy = 0.8f,
                OmniRange = 10f,
                ShadowEnabled = false,
            };
            car.AddChild(light);
            _props.AddChild(car);
            _policeCars.Add(car);
            _beacons.Add((red, blue, light));
            PlacePoliceBehind(car, i);
        }
        SyncPolicePositions();
    }

    private void ClearPoliceOnly()
    {
        foreach (var c in _policeCars) c.QueueFree();
        _policeCars.Clear();
        while (_beacons.Count > 0 && _policeCars.Count == 0)
        {
            // majáky policajtov sú posledné pridané; bezpečne zmažeme všetky
            // a bariérové svetlá sa obnovia až pri novom spawne bariér
            _beacons.Clear();
            break;
        }
        _policePos.Clear();
        PolicePositions.Clear();
    }

    private void PlacePoliceBehind(Node3D car, int index)
    {
        float s = PlayerS() - 28f - index * 18f;
        Vector2 xz = Route.Pose(Mathf.Max(0, s), -GameConfig.LaneOffset, out float h);
        car.GlobalPosition = GroundAt(xz, s);
        car.Rotation = new Vector3(0, h, 0);
    }

    private void SyncPolicePositions()
    {
        PolicePositions.Clear();
        foreach (var c in _policeCars) PolicePositions.Add(c.GlobalPosition);
    }

    private void UpdatePolice(float dt)
    {
        if (_policeCars.Count == 0) return;
        SyncPolicePositions();
        float maxSpeed = (WantedStars >= 3 ? 68f : 56f);
        Vector3 target = new Vector3(Player.X, Player.Y, Player.Z) + Fwd(Player.Heading) * Mathf.Min(18f, Player.Kmh * 0.12f);
        for (int i = 0; i < _policeCars.Count; i++)
        {
            var car = _policeCars[i];
            Vector3 pos = car.GlobalPosition;
            Vector3 to = target - pos;
            to.Y = 0;
            float dist = to.Length();
            if (dist > 300f)
            {
                PlacePoliceBehind(car, i);
                continue;
            }
            float wantHeading = Mathf.Atan2(to.X, to.Z);
            float cur = car.Rotation.Y;
            float diff = Mathf.Wrap(wantHeading - cur, -Mathf.Pi, Mathf.Pi);
            float turn = Mathf.Clamp(diff, -1.6f * dt, 1.6f * dt);
            car.Rotation = new Vector3(0, cur + turn, 0);
            float spd = Mathf.Min(maxSpeed, 12f + dist * 0.35f);
            if (Player.Kmh < 5) spd = Mathf.Min(spd, 16f);
            Vector3 step = Fwd(car.Rotation.Y) * spd * dt;
            var np = pos + step;
            np.Y = GroundAt(new Vector2(np.X, np.Z)).Y;
            car.GlobalPosition = np;
        }
        SyncPolicePositions();
    }

    private void UpdateBeacons(float dt)
    {
        if (_beacons.Count == 0) return;
        _beaconT += dt;
        bool phase = _beaconT % 0.7f < 0.35f;
        foreach (var (red, blue, light) in _beacons)
        {
            if (red != blue)
            {
                red.Visible = phase;
                blue.Visible = !phase;
                light.LightColor = phase ? new Color(1f, 0.25f, 0.2f) : new Color(0.3f, 0.4f, 1f);
            }
            else if (light != null)
            {
                light.LightEnergy = phase ? 1.2f : 0.15f;
            }
        }
    }

    private float NearestPoliceDist()
    {
        float best = float.MaxValue;
        foreach (var p in PolicePositions)
        {
            float d = new Vector2(p.X - Player.X, p.Z - Player.Z).Length();
            if (d < best) best = d;
        }
        return best;
    }

    private static string Stars(int n) => n <= 0 ? "" : " · " + new string('★', n);

    // ================= MISIA 1 — RÁNO NA ZÁMKU =================

    private void SetupM1(bool skipIntro)
    {
        Vector2 castle = GameConfig.LandmarkCastle;
        WarpPlayer(castle, 3.5f);
        _m1Start = PlayerXZ;
        SetTimeFrozen?.Invoke(true);
        SetDayPhase?.Invoke(0.02f); // studené ráno

        // lavička pri zámku + strieborná Octavia je hráčovo auto (procedurálne)
        var bench = new Geo();
        var wood = new Color(0.32f, 0.20f, 0.10f);
        var iron = new Color(0.10f, 0.10f, 0.11f);
        bench.RoundedBox(new Vector3(0, 0.46f, 0), new Vector3(1.9f, 0.07f, 0.45f), wood, 0.2f);
        bench.RoundedBox(new Vector3(0, 0.78f, -0.20f), new Vector3(1.9f, 0.28f, 0.06f), wood, 0.2f);
        bench.RoundedBox(new Vector3(-0.8f, 0.23f, 0), new Vector3(0.08f, 0.46f, 0.4f), iron, 0.2f);
        bench.RoundedBox(new Vector3(0.8f, 0.23f, 0), new Vector3(0.08f, 0.46f, 0.4f), iron, 0.2f);
        var benchMi = GeoMesh(bench, VertexMat(0.9f), "Lavička");
        // lavička pri aute (nie pri landmarku — warp hráča sadne na trasu)
        Vector2 benchXz = PlayerXZ + new Vector2(6, -4);
        benchMi.Rotation = new Vector3(0, 0.7f, 0);
        _props.AddChild(benchMi);
        benchMi.GlobalPosition = GroundAt(benchXz);

        // JÁ sedí/stojí pri lavičke; Peter zatiaľ mimo scénu
        Vector3 benchPos = GroundAt(benchXz + new Vector2(0.5f, 1.2f));
        Vector3 carPos = new(Player.X, Player.Y, Player.Z);
        PlaceRig(RigJa, benchPos, HeadingTo(benchPos, carPos));
        RigJa?.PlayAnim("IdleBreathe");
        if (RigPeter != null) RigPeter.Visible = false;

        SetTarget(_m1Start, 12f, "OCTAVIA");
        ShowMarkerLabel(true);

        if (skipIntro || Cutscene == null)
        {
            RigJa.Visible = false;
            BeginObjective("MISIA 1 · naštartuj Octaviu a zíď na hlavnú cestu");
            return;
        }

        Vector3 door = carPos + BasisFromHeading(Player.Heading) * new Vector3(1.25f, 0, 0.4f);
        door.Y = Player.Y;
        var lines = new List<CutsceneLine>
        {
            L("JA", "Au… hlava. Zámok? Kde… ako som sa tu ocitol?",
                "IdleBreathe", "IdleBreathe", CutsceneManager.ShotKind.CloseJa),
            L("JA", "Strieborná Octavia 1.9 TDI. Kľúče v zapaľovaní. Nikto sa nepozerá…",
                "Walk", "IdleBreathe", CutsceneManager.ShotKind.HeroCar,
                () => Cutscene.MoveRig(RigJa, door, 1.6f, "Walk")),
            L("JA", "Ospravedlňujem sa, majiteľ. Len si ju rýchlo požičiam.",
                "TalkGesture", "IdleBreathe", CutsceneManager.ShotKind.OverShoulderJa),
        };
        Cutscene.Play(lines, () =>
        {
            if (RigJa != null) RigJa.Visible = false;
            SetTimeFrozen?.Invoke(false);
            BeginObjective("MISIA 1 · naštartuj Octaviu [W] a zíď z kopca na hlavnú cestu");
        });
        Hud?.Toast(Missions[0].Name, 3f);
    }

    private void UpdateM1(float dt)
    {
        float d = PlayerXZ.DistanceTo(_m1Start);
        Progress = Mathf.Clamp(d / Missions[0].Target, 0, 1);
        StatLine = $"{d:F0} / {Missions[0].Target:F0} m od Zámku{Stars(WantedStars)} · {TimeSuffix()}";
        if (_stage == 0 && Player.Kmh > 8) _stage = 1;
        if (d >= Missions[0].Target && _stage >= 1)
        {
            Complete(1, "Octavia ukradnutá, si na úteku!");
        }
    }

    // ================= MISIA 2 — POD MOSTOM =================

    private void SetupM2()
    {
        float s = Route.BridgeS0 + 45;
        Vector2 target = Route.Pose(s, 5.5f, out _);
        SetTarget(target, 26f, "PETER · POD MOSTOM");
        ShowMarkerLabel(true);
        JarPeterAtBridgeIdle();
        // Peter stojí pod mostom (rig pri teréne)
        Vector2 pxz = target + new Vector2(-3, 3);
        PlaceRig(RigPeter, GroundAt(pxz, s), Player.Heading);
        RigPeter?.PlayAnim("IdleBreathe");
        BeginObjective("MISIA 2 · dojdi pod most Váhu k Petrovi");
    }

    private void JarPeterAtBridgeIdle() { /* rig sa ukladá v SetupM2 */ }

    private void UpdateM2(float dt)
    {
        float d = PlayerXZ.DistanceTo(TargetPos);
        Progress = Mathf.Clamp(1f - d / 1200f, 0, 1);
        StatLine = $"k Petrovi {d:F0} m · {TimeSuffix()}";
        if (d < 26f && Player.Kmh < 25f)
        {
            PlayPickupCutscene();
        }
    }

    private void PlayPickupCutscene()
    {
        // obe postavy pri aute; Peter odovzdá balíček a sadá na sedadlo spolujazdca
        Vector3 carPos = new(Player.X, Player.Y, Player.Z);
        var basis = BasisFromHeading(Player.Heading);
        Vector3 doorR = carPos + basis * new Vector3(1.35f, 0, 0.3f);
        Vector3 front = carPos + basis * new Vector3(0, 0, 3.2f);
        doorR.Y = GroundAt(new Vector2(doorR.X, doorR.Z)).Y;
        front.Y = GroundAt(new Vector2(front.X, front.Z)).Y;
        PlaceRig(RigJa, doorR, HeadingTo(doorR, front + Vector3.Left));
        PlaceRig(RigPeter, front, HeadingTo(front, doorR));
        RigJa?.PlayAnim("TalkGesture");
        RigPeter?.PlayAnim("TalkGesture");

        var lines = new List<CutsceneLine>
        {
            L("PETER", "Si tu! Balíček je tvoj — len ho odhoď u Urbánka a ani slovo policajtom.",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.TwoShot),
            L("JA", "Peter, ty si ma vyťahal z postele na toto? Čo je vnútri?",
                "TalkGesture", "IdleBreathe", CutsceneManager.ShotKind.OverShoulderPeter),
            L("PETER", "Nič, čo by ťa malo zaujímať. Hlavne — počuj to? Sirény!",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.ClosePeter),
            L("PETER", "Sadám k tebe. Šoféruj, ako keby ti horel zadok!",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.PassengerCam,
                () =>
                {
                    _peterInCar = true;
                    SeatPeterInCar();
                    if (RigJa != null) RigJa.Visible = false;
                }),
        };
        // počas scénky je Peter už v aute pri poslednom riadku; ostatné riadky ho majú pri aute stáť
        Cutscene.Play(lines, () =>
        {
            _peterInCar = true;
            if (RigJa != null) RigJa.Visible = false;
            StartMission(2);
        });
        // scénka práve beží — Objective automaticky zamrzne (UpdateCampaign return)
        _objective = false;
    }

    // ================= MISIA 3 — SIRÉNY =================

    private void SetupM3()
    {
        WantedStars = 2;
        SpawnPolice(2);
        _losTimer = 0;
        _peterTalkT = 0;
        _peterInCar = true;
        if (RigJa != null) RigJa.Visible = false;
        SeatPeterInCar();
        SetTarget(new Vector2(99999, 99999), 1, "");
        HasTarget = false;
        BeginObjective("MISIA 3 · strat políciu na 3 s bez dohľadu");
        Hud?.PeterSay("PETER: Dve hviezdy! Choď ako keby ťa naháňal sám majiteľ Octavie!", 6);
    }

    private void UpdateM3(float dt)
    {
        float pd = NearestPoliceDist();
        bool hidden = pd > 110f;
        if (hidden) _losTimer += dt; else _losTimer = 0;
        Progress = Mathf.Clamp(_losTimer / Missions[2].Target, 0, 1);
        StatLine = $"polícia {pd:F0} m · bez dohľadu {_losTimer:F1} / {Missions[2].Target:F0} s{Stars(WantedStars)} · {TimeSuffix()}";

        _peterTalkT -= dt;
        if (_peterTalkT <= 0)
        {
            _peterTalkT = 7f;
            string[] lines =
            {
                "Brzdi! Nie, nebrzdi! Bože, ja zomriem v cudzej Octavii!",
                "Sú za nami, sú za nami! Hej, vidím ich v zrkadle!",
                "Tu je zákruta, doprava! Alebo doľava? Predsa len doprava!",
                "Ak nás chytia, ja som len náhodný spolujazdec, jasné?!",
                "Toto auto má takýto zvuk len keď ideš dobre. Rýchlejšie!",
            };
            PeterShout(lines[_rng.RandiRange(0, lines.Length - 1)], 4.5f);
        }

        if (_losTimer >= Missions[2].Target)
        {
            WantedStars = 0;
            ClearPoliceOnly();
            Complete(3, "polícii si zmizol!");
        }
        else if (TimeLeft <= 0)
        {
            Fail("polícia ťa dobehla");
        }
    }

    // ================= MISIA 4 — SKRÝŠA PRI URBÁNKU =================

    private void SetupM4()
    {
        SetTarget(GameConfig.LandmarkUrban, 40f, "URBÁNEK");
        ShowMarkerLabel(true);
        BeginObjective("MISIA 4 · vyjdi strmým kopcom na Urbánek");
    }

    private void UpdateM4(float dt)
    {
        float d = PlayerXZ.DistanceTo(GameConfig.LandmarkUrban);
        Progress = Mathf.Clamp(1f - d / 1500f, 0, 1);
        StatLine = $"na Urbánok {d:F0} m · {TimeSuffix()}";
        if (d < 42f && Player.Kmh < 20f)
        {
            _objective = false;
            PlayHideoutCutscene();
        }
    }

    private void PlayHideoutCutscene()
    {
        // obaja opretí o kapotu, pohľad na mesto, obloha do súmraku
        Vector3 carPos = new(Player.X, Player.Y, Player.Z);
        var basis = BasisFromHeading(Player.Heading);
        Vector3 toCity = new Vector3(-1200f, carPos.Y, -1250f) - carPos;
        float cityHeading = Mathf.Atan2(toCity.X, toCity.Z);
        Vector3 hoodL = carPos + basis * new Vector3(-0.55f, 0, 2.35f);
        Vector3 hoodR = carPos + basis * new Vector3(0.55f, 0, 2.35f);
        hoodL.Y = GroundAt(new Vector2(hoodL.X, hoodL.Z)).Y;
        hoodR.Y = GroundAt(new Vector2(hoodR.X, hoodR.Z)).Y;
        PlaceRig(RigJa, hoodL, cityHeading);
        PlaceRig(RigPeter, hoodR, cityHeading);
        RigJa?.PlayAnim("SmokeChill");
        RigPeter?.PlayAnim("SmokeChill");
        _peterInCar = false;

        // súmrak
        float from = GetDayPhase();
        var tw = CreateTween();
        tw.TweenMethod(Callable.From<float>(t => SetDayPhase?.Invoke(t)), from, 0.235f, 5.0f);

        var lines = new List<CutsceneLine>
        {
            L("PETER", "Vidíš to? Celé Hlohovce pod nami. Ticho, len Váh dole hučí.",
                "SmokeChill", "SmokeChill", CutsceneManager.ShotKind.Wide),
            L("JA", "Balíček je schovaný. Teraz by sa hodil len… pokoj a benzín.",
                "SmokeChill", "SmokeChill", CutsceneManager.ShotKind.TwoShot),
            L("PETER", "Súmrak, prázdne cesty dole… Vieš čo? Hodný drift pred nocou by sa zišiel.",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.OverShoulderJa),
        };
        Cutscene.Play(lines, () =>
        {
            if (RigJa != null) RigJa.Visible = false;
            if (RigPeter != null) RigPeter.Visible = false;
            SetTimeFrozen?.Invoke(true); // drž súmrak počas driftu
            StartMission(4);
        });
    }

    // ================= MISIA 5 — NOČNÝ DRIFT =================

    private void SetupM5()
    {
        _driftBase = _lastDrift = Player.DriftTotal;
        _driftGain = 0;
        SetDayPhase?.Invoke(0.235f);
        SetTimeFrozen?.Invoke(true);
        HasTarget = false;
        BeginObjective($"MISIA 5 · {Missions[4].Target:F0} drift bodov, kým nesadne noc");
        Hud?.PeterSay("PETER: Súmrak je tvoj. Jeden veľký drift cez celé mesto!", 5);
    }

    private void UpdateM5(float dt)
    {
        float cur = Player.DriftTotal;
        if (cur > _lastDrift) _driftGain += cur - _lastDrift;
        _lastDrift = cur;
        Progress = Mathf.Clamp(_driftGain / Missions[4].Target, 0, 1);
        StatLine = $"{_driftGain:F0} / {Missions[4].Target:F0} b · {TimeSuffix()}";
        if (_driftGain >= Missions[4].Target)
        {
            SetTimeFrozen?.Invoke(false);
            Complete(5, "drift jak hrom!");
        }
    }

    // ================= MISIA 6 — ZASE ZAVRETÝ MOST =================

    private void SetupM6(bool skipIntro)
    {
        // hráč čaká pred bariérami na moste; bariéry nechávajú medzeru vľavo (lat +3)
        float s0 = Route.BridgeS0 + 30;
        WarpPlayerToS(Route.BridgeS0 - 35, GameConfig.LaneOffset);
        SpawnBarrierLine(Route.BridgeS0 + 55, new float[] { -3.2f, -0.4f, 2.4f });
        SpawnCone(GroundAt(Route.Pose(Route.BridgeS0 + 42, -3.5f, out _), Route.BridgeS0 + 42));
        SpawnCone(GroundAt(Route.Pose(Route.BridgeS0 + 42, 3.5f, out _), Route.BridgeS0 + 42));
        _endTarget = Route.Pose(Route.BridgeS1 + 160, 0, out _);
        SetTarget(_endTarget, 30f, "ZA MOSTOM");
        ShowMarkerLabel(true);
        SetDayPhase?.Invoke(0.06f);
        SetTimeFrozen?.Invoke(false);

        // Peter pri aute kontroluje telefón
        Vector3 carPos = new(Player.X, Player.Y, Player.Z);
        var basis = BasisFromHeading(Player.Heading);
        Vector3 pPos = carPos + basis * new Vector3(1.5f, 0, 1.2f);
        pPos.Y = GroundAt(new Vector2(pPos.X, pPos.Z)).Y;
        Vector3 jPos = carPos + basis * new Vector3(-1.5f, 0, 1.2f);
        jPos.Y = GroundAt(new Vector2(jPos.X, jPos.Z)).Y;
        PlaceRig(RigPeter, pPos, HeadingTo(pPos, carPos));
        PlaceRig(RigJa, jPos, HeadingTo(jPos, carPos));
        RigPeter?.PlayAnim("TalkGesture");
        RigJa?.PlayAnim("IdleBreathe");
        _peterInCar = false;

        if (skipIntro || Cutscene == null)
        {
            if (RigJa != null) RigJa.Visible = false;
            if (RigPeter != null) RigPeter.Visible = false;
            BeginObjective("MISIA 6 · obíď bariéry medzerou popri kužeľoch");
            return;
        }

        var lines = new List<CutsceneLine>
        {
            L("PETER", "Ty kokos, zas opravujú most, kolóna stojí až po Kaufland!",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.ClosePeter),
            L("JA", "Jak to obídeme? Cez tie kužele a bariéry sa mi nechce…",
                "TalkGesture", "IdleBreathe", CutsceneManager.ShotKind.OverShoulderPeter),
            L("PETER", "Medzera je vľavo. Pomaly, centimeter po centimetri — odpruženie ti poďakuje.",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.TwoShot),
        };
        Cutscene.Play(lines, () =>
        {
            if (RigJa != null) RigJa.Visible = false;
            if (RigPeter != null) RigPeter.Visible = false;
            _peterInCar = true;
            SeatPeterInCar();
            BeginObjective("MISIA 6 · prejdi medzerou pri bariérach na druhú stranu");
        });
    }

    private void UpdateM6(float dt)
    {
        ResolveBlockers();
        float d = PlayerXZ.DistanceTo(_endTarget);
        Progress = Mathf.Clamp(1f - d / 900f, 0, 1);
        StatLine = $"za most {d:F0} m · nárazy do bariér {_barrierHits}{Stars(WantedStars)} · {TimeSuffix()}";
        if (d < 34f)
        {
            if (_barrierHits >= 4) Fail("Octavia má rozbitý podvozok od bariér");
            else Complete(6, "most je tvoja nočná mora, ale zvládnuté!");
        }
    }

    // ================= MISIA 7 — NEKONEČNÝ KRUHÁČ =================

    private void SetupM7()
    {
        _roundList.Clear();
        float cur = PlayerS();
        var ahead = new List<float>();
        foreach (float s in Route.RoundaboutS)
            if (s > cur + 20) ahead.Add(s);
        ahead.Sort();
        foreach (float s in ahead)
        {
            if (_roundList.Count >= 4) break;
            _roundList.Add(s);
        }
        if (_roundList.Count == 0)
            foreach (float s in Route.RoundaboutS) _roundList.Add(s);
        while (_roundList.Count > 4) _roundList.RemoveAt(_roundList.Count - 1);
        _roundsDone = 0;
        SetDayPhase?.Invoke(0.20f);
        SetTimeFrozen?.Invoke(true); // piata hodina večer — čas stojí, stres rastie
        _peterInCar = true;
        UpdateRoundTarget();
        BeginObjective("MISIA 7 · prejdi 4 kruháče · stres drž pod stropom");
    }

    private void UpdateRoundTarget()
    {
        if (_roundsDone >= _roundList.Count) return;
        float s = _roundList[_roundsDone];
        Vector2 p = Route.Pose(s, 0, out _);
        SetTarget(p, 42f, $"KRUHÁČ {_roundsDone + 1}/4");
        ShowMarkerLabel(true);
    }

    private void UpdateM7(float dt)
    {
        float d = PlayerXZ.DistanceTo(TargetPos);
        Progress = _roundList.Count == 0 ? 0 : (float)_roundsDone / 4f;
        StatLine = $"kruháč {_roundsDone + 1}/4 · za {d:F0} m · stres {Player.Stress * 100:F0} % · {TimeSuffix()}";
        if (Player.Stress >= 0.98f)
        {
            Fail("stres na maxime — Peter otvoril dvere a vyskočil");
            return;
        }
        if (d < 42f)
        {
            _roundsDone++;
            Hud?.Toast($"KRUHÁČ {_roundsDone}/4 · prejdený!");
            if (_roundsDone >= 4)
            {
                SetTimeFrozen?.Invoke(false);
                Complete(7, "špička zvládnutá bez infarktu!");
            }
            else UpdateRoundTarget();
        }
    }

    // ================= MISIA 8 — PARKOVANIE NA SIHOTI =================

    private readonly List<Vector2> _parkSpots = new();
    private readonly List<Vector3> _parkCars = new();

    private void SetupM8(bool skipIntro)
    {
        _parkSpots.Clear();
        _parkCars.Clear();
        SetDayPhase?.Invoke(0.30f);
        SetTimeFrozen?.Invoke(false);
        float baseS = PlayerS() + 250;
        float span = 90f;
        for (int i = 0; i < 3; i++)
        {
            float s = baseS + i * span;
            float lat = i % 2 == 0 ? -6.5f : 6.5f;
            Vector2 spot = Route.Pose(s, lat, out float h);
            _parkSpots.Add(spot);
            // zle zaparkované SUV po oboch stranách medzery
            foreach (float off in new float[] { -3.6f, 3.6f })
            {
                Vector2 suvXz = Route.Pose(s + off * 2.2f, lat + 2.9f * (lat > 0 ? -1 : 1), out float sh2);
                var suv = new MeshInstance3D
                {
                    Mesh = CarModels.Build(3, true),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                };
                _props.AddChild(suv);
                suv.GlobalPosition = GroundAt(suvXz, s);
                suv.Rotation = new Vector3(0, sh2 + Mathf.Pi / 2f + (i % 2 == 0 ? 0.2f : -0.15f), 0);
                _parkCars.Add(suv.GlobalPosition);
                _blockers.Add((suv.GlobalPosition, 1.9f));
            }
            _ = h;
        }

        if (skipIntro || Cutscene == null)
        {
            _peterInCar = true;
            SeatPeterInCar();
            UpdateParkTarget();
            BeginObjective("MISIA 8 · zaparkuj do 3 medzier na Sihoti");
            return;
        }

        // Peter ukazuje z okna na prvú medzeru
        Vector3 carPos = new(Player.X, Player.Y, Player.Z);
        Vector3 spotW = GroundAt(_parkSpots[0]);
        Vector3 pPos = carPos + BasisFromHeading(Player.Heading) * new Vector3(1.4f, 0, 0.8f);
        pPos.Y = GroundAt(new Vector2(pPos.X, pPos.Z)).Y;
        PlaceRig(RigPeter, pPos, HeadingTo(pPos, spotW));
        PlaceRig(RigJa, carPos + BasisFromHeading(Player.Heading) * new Vector3(-1.4f, 0, 0.8f), HeadingTo(carPos, spotW));
        if (RigJa != null) RigJa.GlobalPosition = new Vector3(RigJa.GlobalPosition.X, GroundAt(new Vector2(RigJa.GlobalPosition.X, RigJa.GlobalPosition.Z)).Y, RigJa.GlobalPosition.Z);
        RigPeter?.PlayAnim("TalkGesture");
        RigJa?.PlayAnim("IdleBreathe");
        _peterInCar = false;

        var lines = new List<CutsceneLine>
        {
            L("PETER", "Tam sa zmestíš len na zrkadlá, bráško! Vidíš tú medzeru medzi SUV?",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.ClosePeter),
            L("JA", "Tri takéto miesta? Na Sihoti? To je vojna, nie parkovanie…",
                "TalkGesture", "IdleBreathe", CutsceneManager.ShotKind.OverShoulderPeter),
            L("PETER", "Bez škrabancov, inak nás susedia z balkónov zhltnú. A jeden zavolal aj policajtov…",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.TwoShot),
        };
        Cutscene.Play(lines, () =>
        {
            if (RigJa != null) RigJa.Visible = false;
            if (RigPeter != null) RigPeter.Visible = false;
            _peterInCar = true;
            SeatPeterInCar();
            UpdateParkTarget();
            BeginObjective("MISIA 8 · 3 presné parkovania · zastav v kruhu na 1,5 s");
        });
    }

    private void UpdateParkTarget()
    {
        if (_parked >= _parkSpots.Count) return;
        SetTarget(_parkSpots[_parked], 9f, $"PARKOVANIE {_parked + 1}/3");
        ShowMarkerLabel(true);
    }

    private void UpdateM8(float dt)
    {
        ResolveBlockers();
        float d = PlayerXZ.DistanceTo(TargetPos);
        bool stopped = Player.Kmh < 4f;
        if (d < 9f && stopped)
        {
            _parkStopT += dt;
            StatLine = $"parkovanie {_parked + 1}/3 · drž pozíciu {_parkStopT:F1} / 1,5 s · škrabance {_scrapes} · {TimeSuffix()}";
            if (_parkStopT >= 1.5f)
            {
                _parked++;
                _parkStopT = 0;
                Hud?.Toast($"ZAPARKOVANÉ {_parked}/3 · {_parked} medzier je doma!");
                if (_parked >= 3)
                {
                    _peterInCar = true;
                    Complete(7 + 1, "Sihoť parkovacia vojna vyhraná!");
                    return;
                }
                UpdateParkTarget();
            }
        }
        else
        {
            _parkStopT = 0;
            StatLine = $"medzera {_parked + 1}/3 · {d:F0} m · škrabance {_scrapes}/3 · {TimeSuffix()}";
        }
        Progress = _parked / 3f;

        // škrabance: tesná blízkosť SUV pri jazde
        _scrapeCooldown -= dt;
        if (_scrapeCooldown <= 0)
        {
            foreach (var c in _parkCars)
            {
                float cd = new Vector2(c.X - Player.X, c.Z - Player.Z).Length();
                if (cd < 3.1f && Player.Kmh > 6f)
                {
                    _scrapes++;
                    _scrapeCooldown = 2.5f;
                    Player.Stress = Mathf.Min(1f, Player.Stress + 0.2f);
                    Hud?.Toast($"ŠKRABANEC ({_scrapes}/3) · susedov lak…");
                    if (_scrapes >= 3)
                    {
                        Fail("tri škrabance — sused volá mestskú políciu");
                        return;
                    }
                    break;
                }
            }
        }
    }

    // ================= MISIA 9 — TANKODROM =================

    private void SetupM9()
    {
        float s0 = PlayerS() + 30;
        _potholes.Clear();
        var dark = new Color(0.05f, 0.045f, 0.04f);
        for (int i = 0; i < 8; i++)
        {
            float s = s0 + 90 + i * 75;
            float lat = new float[] { -1.4f, 1.2f, 0f, -1.8f, 1.6f, -0.6f, 1.0f, -1.2f }[i];
            Vector2 xz = Route.Pose(s, lat, out float _);
            var disc = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 1.25f, BottomRadius = 1.45f, Height = 0.06f, RadialSegments = 18 },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = dark, Roughness = 1f },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            Vector3 w = GroundAt(xz, s);
            _props.AddChild(disc);
            disc.GlobalPosition = w + Vector3.Up * 0.03f;
            _potholes.Add(w);
        }
        // FIXCAR pit-stop zóna v strede úseku
        float fixS = s0 + 350;
        Vector2 fixXz = Route.Pose(fixS, 3.2f, out _);
        var ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 2.4f, OuterRadius = 2.85f, Rings = 28, RingSegments = 8 },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.25f, 0.95f, 0.35f, 0.8f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                NoDepthTest = true,
            },
            Position = GroundAt(fixXz, fixS) + Vector3.Up * 0.08f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        ring.Name = "FixCarZóna";
        _props.AddChild(ring);
        var lbl = MakeLabel("FIXCAR · OPRAVA", new Color(0.4f, 1f, 0.5f));
        _props.AddChild(lbl);
        lbl.GlobalPosition = ring.GlobalPosition + Vector3.Up * 2.4f;

        _endTarget = Route.Pose(s0 + 680, 0, out _);
        SetTarget(_endTarget, 26f, "ŠULEKOVO");
        ShowMarkerLabel(true);
        _peterInCar = true;
        SeatPeterInCar();
        BeginObjective("MISIA 9 · prejdi tankodromom, výtlky ti varia motor");
        Hud?.PeterSay("PETER: Každý výtlk je ako rana do motorovej hlavy. Drž sa v zelenom kruhu, tam ťa dajú dokopy.", 6);
    }

    private void UpdateM9(float dt)
    {
        _potholeCooldown -= dt;
        float dEnd = PlayerXZ.DistanceTo(_endTarget);
        Progress = Mathf.Clamp(1f - dEnd / 700f, 0, 1);
        StatLine = $"cieľ {dEnd:F0} m · teplota {Player.Temp * 100:F0} % · {TimeSuffix()}";

        if (_potholeCooldown <= 0)
        {
            foreach (var p in _potholes)
            {
                float d = new Vector2(p.X - Player.X, p.Z - Player.Z).Length();
                if (d < 1.7f && Player.Kmh > 18f)
                {
                    _potholeCooldown = 1.2f;
                    Player.Temp = Mathf.Min(1f, Player.Temp + 0.34f);
                    Player.Stress = Mathf.Min(1f, Player.Stress + 0.18f);
                    Player.Speed *= 0.62f;
                    Hud?.Toast("VÝTLK! Teplota vyletela — choď do zeleného FIXCAR kruhu");
                    Hud?.PeterSay("PETER: Au au au! Chladiaca kvapalina je všade, len nie v motore!", 4);
                    break;
                }
            }
        }

        // FIXCAR zóna: prejazd opraví (raz za prejazd kruhom)
        if (!_fixedOnce)
        {
            float s = PlayerS();
            Vector2 fixXz = Route.Pose(PlayerS() - 0, 0, out _); // placeholder, vzdialenosť počítame nižšie
            _ = fixXz; _ = s;
            // vzdialenosť od stredu zóny: uložená v _props node menom FixCarZóna
            var zone = _props.GetNodeOrNull<Node3D>("FixCarZóna");
            if (zone != null)
            {
                float zd = new Vector2(zone.GlobalPosition.X - Player.X, zone.GlobalPosition.Z - Player.Z).Length();
                if (zd < 4.5f)
                {
                    _fixedOnce = true;
                    Player.Temp = 0.2f;
                    Player.Stress = Mathf.Max(0f, Player.Stress - 0.4f);
                    Hud?.Toast("OPRAVENÉ · chladiaca kvapalina doplnená");
                    Hud?.PeterSay("PETER: Svätý pokoj. Teraz dávaj bacha, ďalšie výtlky sú ešte pred nami.", 5);
                }
            }
        }

        if (Player.Temp >= 0.99f && Player.Kmh > 30f)
        {
            Fail("motor sa prevaril na tankodrome");
            return;
        }
        if (dEnd < 28f)
        {
            Complete(9, "pothole slalom prežitý!");
        }
    }

    // ================= MISIA 10 — POSLEDNÝ VLAK =================

    private void SetupM10()
    {
        WarpPlayer(GameConfig.LandmarkCastle, 3.5f);
        SetDayPhase?.Invoke(0.46f); // noc
        SetTimeFrozen?.Invoke(false);
        WantedStars = 3;
        _peterInCar = true;
        SeatPeterInCar();
        if (RigJa != null) RigJa.Visible = false;

        // roadblock na moste: bariéry + policajné autá s majákmi
        SpawnBarrierLine(Route.BridgeS0 + 80, new float[] { -3.0f, 0f, 3.0f });
        for (int i = 0; i < 2; i++)
        {
            float s = Route.BridgeS0 + 70 + i * 16;
            Vector2 xz = Route.Pose(s, i == 0 ? -2.6f : 4.4f, out float h);
            var cop = new MeshInstance3D
            {
                Mesh = CarModels.Build(0, true),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            _props.AddChild(cop);
            cop.GlobalPosition = GroundAt(xz, s);
            cop.Rotation = new Vector3(0, h + Mathf.Pi / 2f, 0);
            _blockers.Add((cop.GlobalPosition, 2.2f));
            // majáky na zaparkovaných autách
            var red = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.34f, 0.14f, 0.22f) },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.9f, 0.08f, 0.06f),
                    EmissionEnabled = true,
                    Emission = new Color(1f, 0.1f, 0.08f),
                    EmissionEnergyMultiplier = 2.4f,
                },
                Position = cop.GlobalPosition + new Vector3(-0.22f, 1.58f, -0.2f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            var blue = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.34f, 0.14f, 0.22f) },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.1f, 0.25f, 0.95f),
                    EmissionEnabled = true,
                    Emission = new Color(0.15f, 0.3f, 1f),
                    EmissionEnergyMultiplier = 2.4f,
                },
                Position = cop.GlobalPosition + new Vector3(0.22f, 1.58f, -0.2f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _props.AddChild(red);
            _props.AddChild(blue);
            _beacons.Add((red, blue, null));
        }
        SpawnPolice(2);

        SetTarget(GameConfig.LandmarkStation, 34f, "ŽELEZNIČNÁ STANICA");
        ShowMarkerLabel(true);
        BeginObjective("MISIA 10 · z Zámku na stanicu skôr, než príde vlak");
        Hud?.PeterSay("PETER: Tri hviezdy a posledný vlak! Toto je ono — nepomôže ani svätosť!", 6);
    }

    private void UpdateM10(float dt)
    {
        ResolveBlockers();
        float d = PlayerXZ.DistanceTo(GameConfig.LandmarkStation);
        Progress = Mathf.Clamp(1f - d / 2600f, 0, 1);
        StatLine = $"stanica {d:F0} m{Stars(WantedStars)} · {TimeSuffix()}";
        if (d < 36f && Player.Kmh < 60f)
        {
            WantedStars = 0;
            ClearPoliceOnly();
            Complete(-1, "vlak máš! Peter nastupuje…");
        }
        else if (d < 36f)
        {
            Hud?.Toast("Spomaľ — vlak neuteká, ale Peter áno!");
        }
    }

    private void PlayFinaleOutro()
    {
        Vector3 carPos = new(Player.X, Player.Y, Player.Z);
        var basis = BasisFromHeading(Player.Heading);
        Vector3 doorL = carPos + basis * new Vector3(-1.4f, 0, 0.6f);
        Vector3 doorR = carPos + basis * new Vector3(1.4f, 0, 0.6f);
        doorL.Y = GroundAt(new Vector2(doorL.X, doorL.Z)).Y;
        doorR.Y = GroundAt(new Vector2(doorR.X, doorR.Z)).Y;
        float faceEach = HeadingTo(doorL, doorR);
        PlaceRig(RigJa, doorL, faceEach);
        PlaceRig(RigPeter, doorR, HeadingTo(doorR, doorL));
        RigJa?.PlayAnim("TalkGesture");
        RigPeter?.PlayAnim("TalkGesture");
        _peterInCar = false;

        Vector2 station = GameConfig.LandmarkStation;
        Vector3 platform = GroundAt(station + new Vector2(-14, -30));
        var lines = new List<CutsceneLine>
        {
            L("PETER", "Vlak… stíham ho. Zachránil si mi kožu aj túto jazdu, vieš?",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.TwoShot),
            L("JA", "Choď, Peter. A tie balíčky… nechaj v minulosti.",
                "TalkGesture", "IdleBreathe", CutsceneManager.ShotKind.OverShoulderJa),
            L("PETER", "Dík, bráško. Ak budeš v Hlohovci zase — vieš, kde ma nájsť. Čau!",
                "IdleBreathe", "TalkGesture", CutsceneManager.ShotKind.ClosePeter,
                () => Cutscene.MoveRig(RigPeter, platform, 4.2f, "Walk")),
        };
        Cutscene.Play(lines, () =>
        {
            if (RigPeter != null) RigPeter.Visible = false;
            if (RigJa != null) RigJa.Visible = false;
            Hud?.Toast("VOĽNÁ JAZDA ODOMKNUTÁ · všetky misie v mape [M]");
            Hud?.PeterSay("PETER: (z nástupišťa) ČAU! A bez teba by som ten vlak nestihol!", 7);
        });
    }

    // ================= spoločné =================

    private string TimeSuffix()
    {
        if (Missions[Active].Limit <= 0) return "";
        return $" · {Mathf.Max(0, TimeLeft):F0} s";
    }

    private static CutsceneLine L(string speaker, string text, string animJa, string animPeter,
                                 CutsceneManager.ShotKind shot, Action onStart = null)
    {
        return new CutsceneLine
        {
            Speaker = speaker,
            Text = text,
            AnimJa = animJa,
            AnimPeter = animPeter,
            Shot = shot,
            OnStart = onStart,
        };
    }
}

/// <summary>Malá pomôcka: prvé písmeno veľké (slovenské hlášky).</summary>
public static class CampaignTextExt
{
    public static string CapitalizeFirst(this string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        return char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
