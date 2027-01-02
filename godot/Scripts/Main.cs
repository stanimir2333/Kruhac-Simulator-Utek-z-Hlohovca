using System.Diagnostics;
using Godot;

namespace Kruhac;

/// <summary>
/// Vstupný bod Godot portu. Postaví svet z pôvodných OSM dát, hráča, Petra,
/// dopravu, misie, cheaty, rádio, SFX a HUD, a riadi herný loop.
/// </summary>
public partial class Main : Node3D
{
    public HeightField Heights;
    public RoutePath Route;
    public WorldData World;

    private PlayerVehicle _player;
    private Passenger _peter;
    private TrafficSystem _traffic;
    private MissionSystem _missions;
    private MissionManager _campaign;
    private CutsceneManager _cutscene;
    private CharacterRig _rigJa;
    private CharacterRig _rigPeter;
    private bool _wasCutscenePlaying;
    private CheatSystem _cheats;
    private CheatSystem.Api _cheatApi;
    private RadioSystem _radio;
    private SfxSystem _sfx;
    private Hud _hud;
    private Camera3D _camera;
    private PedestrianSystem _peds;
    private WeaponSystem _weapons;
    private OnFoot _onfoot;
    private Garage _garage;
    private SettingsPanel _settings;
    private PauseMenu _pauseMenu;
    private bool _settingsFromPause;
    private TouchControls _touch;
    private WeatherFx _weather;
    private PostFx _postFx;
    private BridgeLights _bridgeLights;
    private MultiplayerManager _net;
    private ShaderMaterial _terrainMat;
    private DirectionalLight3D _sun;
    private DirectionalLight3D _moon;
    private Godot.Environment _env;
    private ShaderMaterial _skyMat;
    private float _lastSkyT = -99f;
    private bool _lastSkyStorm;
    private AudioStreamPlayer _thunder;

    private Vector3 _camPos;
    private bool _started, _paused, _muted, _timeFreeze, _isDay = true, _storm;
    // GTA IV nálada: štart neskôr popoludní, nízke teplé slnko a dlhé tiene
    private float _dayTime = 0.185f;
    private int _bloomIdx = 1;
    private float _stormT;
    private readonly RandomNumberGenerator _rng = new() { Seed = 513 };
    private bool _shotMode;
    private int _shotKind;
    private int _shotFrames;
    private float _shotTime;
    private bool _shotCamReady;
    private float _appliedGfx = -1f;
    private float _appliedFar = -1f;
    private bool _perf;
    private float _perfT;

    public override void _Ready()
    {
        GD.Print("Kruháč Simulator: Útek z Hlohovca · Godot port");
        var bootWatch = Stopwatch.StartNew();
        long bootLast = 0;
        void BootStep(string name)
        {
            long now = bootWatch.ElapsedMilliseconds;
            GD.Print($"[boot] {name}: {now - bootLast} ms (spolu {now} ms)");
            bootLast = now;
        }
        GameInput.EnsureActions();
        ProgressSave.Load();
        GameConfig.Mobile = OS.HasFeature("mobile") || OS.HasFeature("android") || OS.HasFeature("ios");

        // ---------- svet z pôvodných dát ----------
        WorldCulling.Clear();
        World = MapLoader.Load();
        BootStep("dáta");
        var map = World.Map;
        Route = new RoutePath(map.Route, map.RouteLength, map.Bridge, map.Streets, map.Roundabouts);
        Heights = new HeightField(map, Route);
        BootStep("HeightField");
        Heights.BuildTerrainGrid();
        BootStep("mriežka");

        (_sun, _moon, _env) = SkyEnvironment.Build(this);
        _skyMat = SkyEnvironment.SkyMaterial;
        var terrainMesh = TerrainBuilder.Build(Heights, this);
        BootStep("terén");
        _terrainMat = terrainMesh?.MaterialOverride as ShaderMaterial;
        RoadBuilder.Build(Heights, map, Route, this);
        BootStep("cesty");
        SkyEnvironment.SetWater(WaterBuilder.Build(Heights, map, this));
        BootStep("voda");
        BuildingBuilder.Build(Heights, map, Route, this);
        BootStep("budovy");
        VegetationBuilder.Build(Heights, World, Route, this);
        BootStep("vegetácia");
        GrassSystem.Build(Heights, map, Route, this);
        BootStep("tráva");
        Labels.Build(Heights, map, Route, this);
        StreetProps.Build(Heights, Route, this);
        BootStep("ulica");

        // ---------- hráč ----------
        _player = new PlayerVehicle();
        AddChild(_player);
        _player.BindWorld(Heights, Route);
        _player.SetColliders(BuildingBuilder.Colliders);
        Vector2 start = Route.Pose(8, GameConfig.LaneOffset, out float sh);
        _player.Init(start.X, start.Y, Heights.WheelGroundY(start.X, start.Y, 8, GameConfig.LaneOffset), sh);
        _player.ControlsEnabled = false;

        // ---------- Peter ----------
        _peter = new Passenger();
        AddChild(_peter);
        _peter.Build(Heights, Route);

        // ---------- doprava ----------
        _traffic = new TrafficSystem();
        AddChild(_traffic);
        _traffic.Init(Heights, map, Route, this);
        BootStep("hráč+doprava");

        // ---------- misie + cheaty ----------
        _missions = new MissionSystem();
        AddChild(_missions);
        // ---------- kampaň: rigy, cutscény, 10 misií ----------
        _rigJa = SpawnRig("res://Scenes/PlayerCharacter.tscn", new Vector3(-1812, 0, -133));
        _rigPeter = SpawnRig("res://Scenes/PeterCharacter.tscn", new Vector3(-1808, 0, -140));
        _cutscene = SpawnCutscene();
        _cheats = new CheatSystem();
        AddChild(_cheats);
        _cheatApi = new CheatSystem.Api
        {
            Car = _player,
            Peter = _peter,
            Hf = Heights,
            Route = Route,
            Toast = OnCheatToast,
            Playing = () => _started && !_paused,
            OnWarp = () => { },
            SetDay = SetDay,
            IsDay = () => _isDay,
            ToggleTimeFreeze = ToggleTimeFreeze,
            ToggleSnow = ToggleSnow,
            ToggleStorm = ToggleStorm,
        };

        // ---------- audio ----------
        _radio = new RadioSystem();
        AddChild(_radio);
        _radio.Init(this);
        _sfx = new SfxSystem();
        AddChild(_sfx);
        _sfx.Init(this);
        _thunder = new AudioStreamPlayer();
        AddChild(_thunder);
        var thunder = ResourceLoader.Load<AudioStream>("res://Audio/thunder-1.mp3");
        if (thunder == null && FileAccess.FileExists("res://Audio/thunder-1.mp3"))
            thunder = new AudioStreamMP3 { Data = FileAccess.GetFileAsBytes("res://Audio/thunder-1.mp3") };
        _thunder.Stream = thunder;

        // ---------- GTA IV filmový post-processing (pod HUD) ----------
        _postFx = new PostFx();
        AddChild(_postFx);

        // ---------- HUD ----------
        _hud = new Hud();
        AddChild(_hud);
        _hud.Build();
        _hud.SetPlayerName(ProgressSave.PlayerName);
        _hud.Minimap.Configure(Heights, map, Route, _player, _traffic, _missions, _peter);
        _hud.BigMap.Configure(Heights, map, Route, _player, _traffic, _missions, _peter);
        // kampaň: rigy + cutscene + manager (Setup až po kamere, viď nižšie)
        _hud.ShowMenu(true);
        BootStep("HUD+kampaň");

        // ---------- kamera ----------
        _camera = new Camera3D { Fov = 60, Near = 0.15f, Far = GameConfig.RenderDistance + 30f };
        // jemný cinematic DOF: popredie ostré, vzdialené mesto sa mäkko rozleje
        var camAttr = new CameraAttributesPractical
        {
            DofBlurFarEnabled = true,
            DofBlurFarDistance = 130f,
            DofBlurFarTransition = 160f,
            DofBlurAmount = 0.05f,
        };
        _camera.Attributes = camAttr;
        AddChild(_camera);
        _camera.MakeCurrent();
        // kampaň: až teraz máme kameru — setup manageru + minimáp
        _campaign = new MissionManager { Name = "Kampaň" };
        AddChild(_campaign);
        _campaign.Player = _player;
        _campaign.Route = Route;
        _campaign.Heights = Heights;
        _campaign.Hud = _hud;
        _campaign.Cutscene = _cutscene;
        _campaign.RigJa = _rigJa;
        _campaign.RigPeter = _rigPeter;
        _campaign.SetDayPhase = t => { _dayTime = t; ApplyDayPhase(t); };
        _campaign.GetDayPhase = () => _dayTime;
        _campaign.SetTimeFrozen = b => _timeFreeze = b;
        _campaign.Setup();
        if (_cutscene != null) _cutscene.Setup(_camera, _rigJa, _rigPeter, _player);
        _hud.Minimap.ConfigureCampaign(_campaign);
        _hud.BigMap.ConfigureCampaign(_campaign);
        Vector3 fwd = new(Mathf.Sin(sh), 0, Mathf.Cos(sh));
        _camPos = new Vector3(start.X, _player.Y, start.Y) - fwd * 7.2f + Vector3.Up * 2.7f;
        _camera.Position = _camPos;

        // ---------- pešo, zbrane, chodci, garáž, nastavenia, počasie, most ----------
        _peds = new PedestrianSystem();
        AddChild(_peds);
        _peds.Init(Heights, map, this);
        _weapons = new WeaponSystem();
        AddChild(_weapons);
        _weapons.Init(_camera, _peds, _hud, _sfx, this);
        _settings = new SettingsPanel();
        AddChild(_settings);
        _settings.Init(CycleBloom, OnSettingsClosed);
        _pauseMenu = new PauseMenu();
        AddChild(_pauseMenu);
        _pauseMenu.Init(OnPauseResume, OnPauseRestart, OnPauseSettings, OnPauseQuit);
        _touch = new TouchControls();
        AddChild(_touch);
        _touch.Init();
        // dotykové ovládanie: HUD panely sa posunú mimo joysticku a tlačidiel
        _hud.ApplyTouchLayout(_touch.Enabled);
        _onfoot = new OnFoot();
        AddChild(_onfoot);
        _onfoot.Init(_player, Heights, Route, _camera, _peds, _weapons, _hud, () => _settings.Sensitivity);
        _touch.Look = d => _onfoot.Look(d);
        _garage = new Garage();
        AddChild(_garage);
        _garage.Init(_player, _hud);
        _weather = new WeatherFx();
        AddChild(_weather);
        _weather.Init(this, _terrainMat);
        _bridgeLights = new BridgeLights();
        AddChild(_bridgeLights);
        _bridgeLights.Init(Heights, Route, this);

        // ---------- multiplayer (P2P cez WebRTC, 4-znakové kódy miestností) ----------
        _net = new MultiplayerManager();
        AddChild(_net);
        _net.Init(_player, _hud, this, () => _started && !_paused);
        _net.SessionReady = OnNetSessionReady;
        _hud.HostRequested = nm => { ProgressSave.SetPlayerName(nm); _net.HostGame(nm); };
        _hud.JoinRequested = (nm, code) => { ProgressSave.SetPlayerName(nm); _net.JoinGame(nm, code); };
        BootStep("zvyšok");

        GD.Print($"[svet] blds {map.Buildings.Count} · stromy {World.Trees.Count} · trasa {Route.Length:F0} m");
        GD.Print("[boot] pripravený · ENTER = štart");
        // debug snímky kampane (cutscény/bariéry/HUD)
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a == "--shotcastle") { _shotMode = true; _shotKind = 21; StartGame(); _campaign?.StartMission(0); }
            else if (a == "--shotbridge") { _shotMode = true; _shotKind = 22; StartGame(); _campaign?.StartMission(5, skipIntro: true); }
            else if (a == "--shothud") { _shotMode = true; _shotKind = 23; StartGame(); _campaign?.StartMission(0, skipIntro: true); }
        }

        // Headless verifikácia: `godot --headless -- --autoplay` spustí hru bez menu.
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg == "--autoplay") StartGame();
            if (arg == "--shot") { _shotMode = true; _shotKind = 1; StartGame(); }
            if (arg == "--shot2") { _shotMode = true; _shotKind = 2; StartGame(); }
            if (arg == "--shot3") { _shotMode = true; _shotKind = 3; StartGame(); }
            if (arg == "--shot4") { _shotMode = true; _shotKind = 4; StartGame(); WarpToS((Route.BridgeS0 + Route.BridgeS1) * 0.5f); }
            if (arg == "--shot5")
            {
                _shotMode = true; _shotKind = 5; StartGame();
                WarpToS(Route.NearestS(new Vector2(0, 0)));
            }
            if (arg == "--shotfoot")
            {
                _shotMode = true; _shotKind = 6; StartGame();
                _onfoot.ExitCar();
                _weapons.DebugFire();
            }
            // detailné snímky geometrie: dom so sedlovou strechou, panelák
            // s atikou/balkónmi a hráčovo auto zblízka
            if (arg == "--shotbld") { _shotMode = true; _shotKind = 7; StartGame(); }
            if (arg == "--shotpanel") { _shotMode = true; _shotKind = 8; StartGame(); }
            if (arg == "--shotcar") { _shotMode = true; _shotKind = 9; StartGame(); }
            if (arg == "--shotroof") { _shotMode = true; _shotKind = 10; StartGame(); }
            if (arg == "--shottent") { _shotMode = true; _shotKind = 12; StartGame(); }
            if (arg == "--shotclose") { _shotMode = true; _shotKind = 13; StartGame(); }
            if (arg == "--shotped") { _shotMode = true; _shotKind = 31; StartGame(); }
            if (arg == "--shotprops") { _shotMode = true; _shotKind = 32; StartGame(); }
            if (arg == "--shotnight")
            {
                _shotMode = true; _shotKind = 33; StartGame();
                WarpToS(Route.NearestS(new Vector2(0, 0)));
                _dayTime = 0.5f; _timeFreeze = true; ApplyDayPhase(0.5f);
            }
            if (arg == "--drive")
            {
                _player.DebugDrive = true;
                _player.DebugThrottle = 1f;
                _player.DebugSteer = 0.25f;
            }
            if (arg == "--selftest") RunSelfTest();
            if (arg == "--perf")
            {
                _perf = true;
                StartGame();
                PrintPerfBreakdown();
            }
        }

        // Headless / debug multiplayer: --mp-host [--mp-code=ABCD] · --mp-join=ABCD · --mp-name=Meno
        string mpName = null, mpJoin = null, mpCode = null;
        bool mpHost = false;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg == "--mp-host") mpHost = true;
            else if (arg.StartsWith("--mp-code=")) mpCode = arg[10..];
            else if (arg.StartsWith("--mp-join=")) mpJoin = arg[10..];
            else if (arg.StartsWith("--mp-name=")) mpName = arg[10..];
        }
        if (mpName != null) _hud.SetPlayerName(mpName);
        if (mpHost) _net.HostGame(mpName, mpCode);
        else if (mpJoin != null) _net.JoinGame(mpName, mpJoin);
    }

    /// <summary>Multiplayer je pripravený (host po otvorení miestnosti, klient po welcome).</summary>
    private void OnNetSessionReady()
    {
        if (!_started)
        {
            // klient dostane vlastný slot — aby sa autá nerodili na sebe
            if (_net.InRoom && _net.LocalId > 0)
            {
                float s = 8f + _net.LocalId * 8f;
                Vector2 sp = Route.Pose(s, GameConfig.LaneOffset, out float sh);
                _player.ResetTo(sp.X, sp.Y, Heights.WheelGroundY(sp.X, sp.Y, s, GameConfig.LaneOffset), sh);
            }
            StartGame();
        }
        if (_net.InRoom)
            _hud.Toast($"MIESTNOSŤ {_net.RoomCode} · hráči {_net.PlayerCount}/{MultiplayerManager.MaxPlayers}", 3f);
    }

    /// <summary>Najbližšia budova daného typu (pre snímky geometrie v --shot režime).</summary>
    private BuildingData NearestBuilding(int zone, Vector2 near, float maxArea, float minFill = 0f)
    {
        BuildingData best = null;
        float bd = float.MaxValue;
        foreach (var b in World.Map.Buildings)
        {
            if (b.Zone != zone) continue;
            if (b.W * b.D > maxArea) continue;
            if (FillOf(b) < minFill) continue;
            float d = b.Center.DistanceSquaredTo(near);
            if (d < bd) { bd = d; best = b; }
        }
        return best;
    }

    /// <summary>Najizolovanejšia budova daného typu (pre snímku geometrie).</summary>
    private BuildingData MostIsolated(int zone, float maxArea, float minFill, float maxFill = 2f)
    {
        BuildingData best = null;
        float bestScore = -1f;
        foreach (var b in World.Map.Buildings)
        {
            if (b.Zone != zone || b.W * b.D > maxArea) continue;
            float f = FillOf(b);
            if (f < minFill || f > maxFill) continue;
            float score = 999f;
            foreach (var o in World.Map.Buildings)
            {
                if (o == b) continue;
                float d = new Vector2(o.Center.X - b.Center.X, o.Center.Y - b.Center.Y).Length()
                          - Mathf.Max(o.W, o.D) * 0.5f;
                if (d < score) score = d;
            }
            if (score > bestScore) { bestScore = score; best = b; }
        }
        return best;
    }

    private static float FillOf(BuildingData b)
    {
        var fp = b.Footprint;
        float a = 0;
        for (int i = 0, n = fp.Length; i < n; i++)
        {
            Vector2 p = fp[i], q = fp[(i + 1) % n];
            a += p.X * q.Y - q.X * p.Y;
        }
        return Mathf.Abs(a) * 0.5f / Mathf.Max(1f, b.W * b.D);
    }

    /// <summary>Kamera na detail strechy: vyberie smer s najväčším odstupom od
    /// okolitých budov, aby dom nebol zaseknutý za fasádou suseda.</summary>
    /// <summary>Pohľad zhora na strechu (kontrola triangulácie, dier a prekrytí).</summary>
    private void SetupRoofShot(bool tent)
    {
        BuildingData b = null;
        float bestScore = -1f;
        foreach (var o in World.Map.Buildings)
        {
            if (o.Zone != 0 || o.W * o.D > 900f) continue;
            float f = FillOf(o);
            if (tent ? (f < 0.45f || f > 0.70f) : f < 0.85f) continue;
            float score = 999f;
            foreach (var q in World.Map.Buildings)
            {
                if (q == o) continue;
                float d = new Vector2(q.Center.X - o.Center.X, q.Center.Y - o.Center.Y).Length()
                          - Mathf.Max(q.W, q.D) * 0.5f;
                if (d < score) score = d;
            }
            if (score > bestScore) { bestScore = score; b = o; }
        }
        if (b == null) return;
        float baseY = Heights.GetHeight(b.Center.X, b.Center.Y);
        var tgt = new Vector3(b.Center.X, baseY + 6f, b.Center.Y);
        _camera.Position = tgt + new Vector3(0, 42f, 0.01f);
        _camera.LookAt(tgt);
        _camera.Fov = 40;
        _shotCamReady = true;
        GD.Print($"[shot] strecha zhora {b.Center.X:F0},{b.Center.Y:F0} W{b.W:F1} D{b.D:F1} ang {b.Angle:F2} fill {FillOf(b):F2}");
    }

    private void SetupBuildingShot(bool house)
    {
        var b = _shotKind == 12
            ? MostIsolated(0, 900f, 0.40f, 0.72f)
            : house ? MostIsolated(0, 320f, 0.75f) : MostIsolated(1, 99999f, 0f);
        if (b == null) return;
        float baseY = Heights.GetHeight(b.Center.X, b.Center.Y);
        float up = house ? 2.5f : 6.0f;
        float dist = house ? 30f : 55f;
        var tgt = new Vector3(b.Center.X, baseY + up, b.Center.Y);
        Vector3 bestDir = new(0.7f, 0, 0.7f);
        float bestScore = -1f;
        for (int k = 0; k < 12; k++)
        {
            float a = Mathf.Tau * k / 12f;
            Vector3 dir = new(Mathf.Cos(a), 0, Mathf.Sin(a));
            Vector3 pos = tgt + dir * dist;
            float score = 999f;
            foreach (var o in World.Map.Buildings)
            {
                if (o == b) continue;
                float d = new Vector2(o.Center.X - pos.X, o.Center.Y - pos.Z).Length()
                          - Mathf.Max(o.W, o.D) * 0.5f;
                if (d < score) score = d;
            }
            if (score > bestScore) { bestScore = score; bestDir = dir; }
        }
        // snímka členitej strechy z osvetlenej strany (slnko svieti z ~138°)
        if (_shotKind == 12) bestDir = new Vector3(0.67f, 0, -0.74f).Normalized();
        _camera.Position = tgt + bestDir * dist + Vector3.Up * (house ? 16f : 26f);
        _camera.LookAt(tgt);
        _camera.Fov = 42;
        _shotCamReady = true;
        GD.Print($"[shot] budova {b.Center.X:F0},{b.Center.Y:F0} W{b.W:F1} D{b.D:F1} H{b.Height:F1} " +
                 $"zone {b.Zone} fill {FillOf(b):F2}");
    }

    /// <summary>Detailný šikmý pohľad na fasádu zblízka ( kontrola POM hĺbky
    /// okien, rímsy, zvodov a jednotiek na stene).</summary>
    private void SetupCloseShot()
    {
        var b = MostIsolated(1, 99999f, 0f) ?? MostIsolated(0, 320f, 0.75f);
        if (b == null) return;
        float baseY = Heights.GetHeight(b.Center.X, b.Center.Y);
        var tgt = new Vector3(b.Center.X, baseY + 5.5f, b.Center.Y);
        // smer s najväčším odstupom od susedov (rovnako ako pri širokom zábere)
        Vector3 bestDir = new(0.7f, 0, 0.7f);
        float bestScore = -1f;
        for (int k = 0; k < 12; k++)
        {
            float a = Mathf.Tau * k / 12f;
            Vector3 dir = new(Mathf.Cos(a), 0, Mathf.Sin(a));
            Vector3 pos = tgt + dir * 26f;
            float score = 999f;
            foreach (var o in World.Map.Buildings)
            {
                if (o == b) continue;
                float d = new Vector2(o.Center.X - pos.X, o.Center.Y - pos.Z).Length()
                          - Mathf.Max(o.W, o.D) * 0.5f;
                if (d < score) score = d;
            }
            if (score > bestScore) { bestScore = score; bestDir = dir; }
        }
        Vector3 side = new(-bestDir.Z, 0, bestDir.X);
        _camera.Position = tgt + bestDir * 9f + side * 8f + Vector3.Up * 1.2f;
        _camera.LookAt(tgt + Vector3.Up * 1.5f);
        _camera.Fov = 46;
        _shotCamReady = true;
        GD.Print($"[shot] fasáda zblízka {b.Center.X:F0},{b.Center.Y:F0} W{b.W:F1} D{b.D:F1} H{b.Height:F1} zone {b.Zone}");
    }

    private void WarpToS(float s)
    {
        Vector2 q = Route.Pose(s, 0, out float h);
        _player.ResetTo(q.X, q.Y, Heights.WheelGroundY(q.X, q.Y, s, 0), h);
        GD.Print($"[warp] s={s:F1} -> {q.X:F1},{q.Y:F1} h={h:F2}");
    }

    private void PrintPerfBreakdown()
    {
        var byName = new System.Collections.Generic.Dictionary<string, (long Tris, int Nodes)>();
        void Walk(Node n)
        {
            long tris = 0;
            if (n is MultiMeshInstance3D mmi && mmi.Multimesh?.Mesh != null)
            {
                long one = 0;
                for (int s = 0; s < mmi.Multimesh.Mesh.GetSurfaceCount(); s++)
                {
                    var arr = mmi.Multimesh.Mesh.SurfaceGetArrays(s);
                    var idx = arr[(int)Mesh.ArrayType.Index].AsInt32Array();
                    if (idx.Length > 0) one += idx.Length / 3;
                    else one += arr[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length / 3;
                }
                tris = one * mmi.Multimesh.InstanceCount;
            }
            else if (n is MeshInstance3D mi && mi.Mesh != null)
            {
                for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                {
                    var arr = mi.Mesh.SurfaceGetArrays(s);
                    var idx = arr[(int)Mesh.ArrayType.Index].AsInt32Array();
                    if (idx.Length > 0) tris += idx.Length / 3;
                    else tris += arr[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length / 3;
                }
            }
            string key = n.Name.ToString();
            while (key.Length > 0 && key[^1] >= '0' && key[^1] <= '9') key = key[..^1];
            if (tris > 0)
            {
                if (!byName.TryGetValue(key, out var e)) e = (0, 0);
                byName[key] = (e.Tris + tris, e.Nodes + 1);
            }
            foreach (Node c in n.GetChildren()) Walk(c);
        }
        foreach (Node c in GetChildren()) Walk(c);
        var list = new System.Collections.Generic.List<(string Key, long Tris, int Nodes)>();
        foreach (var kv in byName) list.Add((kv.Key, kv.Value.Tris, kv.Value.Nodes));
        list.Sort((a, b) => b.Tris.CompareTo(a.Tris));
        foreach (var (k, t, n) in list) GD.Print($"[perf-src] {k}: {t} tris in {n} nodes");
    }

    /// <summary>Headless kontrola kľúčových herných ciest (misie, cheaty, rádio, HUD).</summary>
    private void RunSelfTest()
    {
        StartGame();
        _peter.Interact(_player, _missions, _hud);
        _missions.StartMission(0, _player);
        _missions.StartMission(1, _player);
        _missions.Cancel();
        foreach (char c in "WARPBRIDGE") _cheats.Key(c, _cheatApi);
        foreach (char c in "FIXCAR") _cheats.Key(c, _cheatApi);
        foreach (char c in "TURBO") _cheats.Key(c, _cheatApi);
        foreach (char c in "NOCLIP") _cheats.Key(c, _cheatApi);
        _cheats.Key('n', _cheatApi);
        _radio.Next();
        _radio.Prev();
        _garage.OpenGarage();
        _garage.ApplyIndex(1);
        _garage.Close();
        _settings.OpenPanel();
        _settings.Close();
        _weapons.SetEnabled(true);
        _weapons.Select(2);
        _weapons.SetEnabled(false);
        _weather.SetSnow(0.5f);
        _weather.SetSnow(0f);
        _weather.SetRain(true);
        _weather.SetRain(false);
        _bridgeLights.Update(0.016f, true);
        _peds.SetActive(true);
        _peds.Update(0.016f, _camera.GlobalPosition);
        _peds.SetActive(false);
        _onfoot.ExitCar();
        _onfoot.Update(0.016f);
        _onfoot.EnterCar();
        _hud.Toast("selftest");
        _hud.PeterSay("selftest");
        _hud.CheatToast("SELFTEST");
        // kampaň: štart misií 0/5/9 bez úvodných scénok + skip cutscény
        _campaign?.StartMission(0, skipIntro: true);
        _campaign?.Cancel();
        _campaign?.StartMission(5, skipIntro: true);
        _campaign?.Cancel();
        _campaign?.StartMission(9, skipIntro: true);
        _campaign?.Cancel();
        _cutscene?.Skip();
        _hud.RefreshReplayList(_campaign);
        GD.Print("[selftest] OK · misie, cheaty, rádio, HUD, kampaň");
        GetTree().Quit();
    }

    // ---------- herný loop ----------
    public override void _Process(double delta)
    {
        float dt = Mathf.Min((float)delta, 0.05f);
        if (_perf)
        {
            _perfT += (float)delta;
            if (_perfT >= 1f)
            {
                _perfT -= 1f;
                GD.Print($"[perf] {Engine.GetFramesPerSecond():F0} fps · " +
                         $"{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} DC · " +
                         $"{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)} tri");
            }
        }
        // ---------- doľah/hmla: kamera končí v hmle, chunky za ňou sa neposielajú do renderu ----------
        WorldCulling.Apply(GameConfig.RenderDistance);
        if (_camera != null)
        {
            float far = GameConfig.RenderDistance + 30f;
            if (!Mathf.IsEqualApprox(far, _appliedFar)) { _appliedFar = far; _camera.Far = far; }
        }
        // ---------- kvalita grafiky (poll nastavení) + dotykové ovládanie ----------
        float q = GameConfig.GraphicsQuality;
        if (!Mathf.IsEqualApprox(q, _appliedGfx))
        {
            _appliedGfx = q;
            var vp = GetViewport();
            if (vp != null)
            {
                // staršie telefony: 3D scéna v menšom rozlíšení, bez MSAA
                vp.Scaling3DScale = Mathf.Lerp(0.55f, 1f, q);
                vp.Msaa3D = q < 0.2f ? Viewport.Msaa.Disabled : Viewport.Msaa.Msaa2X;
            }
        }
        _postFx?.SetQuality(q);
        SkyEnvironment.UpdateQuality(q,
            new Vector3(_player.X, _player.Y + 24f, _player.Z));
        if (_camera != null)
        {
            GrassSystem.Update(_camera.GlobalPosition, q);
            GrassSystem.UpdateFlowerFocus(_camera.GlobalPosition);
            StreetProps.UpdateLights(dt, _camera.GlobalPosition, q);
        }
        if (_touch != null)
        {
            _touch.LookMode = _onfoot?.Active ?? false;
            // mapa nechá ovládanie zapnuté — MAPA tlačidlo ju vie zavrieť
            _touch.Paused = _paused && !(_hud?.BigMapVisible ?? false);
        }
        if (_started && !_paused)
        {
            _traffic.Update(dt, _player);
            _player.TrafficPositions = _traffic.Positions;
            // povrch: mokrá cesta ~84 % gripu, sneh ~58 % (fyzika číta GripScale)
            float snow = _weather?.SnowAmount ?? 0f;
            _player.GripScale = snow > 0.05f ? 0.58f : (_storm ? 0.84f : 1f);
            _missions.UpdateMission(dt, _player, Route, _hud);
            _campaign?.UpdateCampaign(dt);
            // uloženie nového drift rekordu (až keď sa drift uzavrie do banky)
            if (_player.DriftPending <= 0f && _player.DriftBanked > ProgressSave.BestDrift + 0.5f)
            {
                ProgressSave.SetBestDrift(_player.DriftBanked);
                _hud.Toast($"NOVÝ DRIFT REKORD · {_player.DriftBanked:F0}", 2.2f);
            }
            bool cutPlaying = _cutscene != null && _cutscene.Playing;
            if (cutPlaying && !_wasCutscenePlaying) _player.ControlsEnabled = false;
            if (!cutPlaying && _wasCutscenePlaying)
            {
                _cutscene.ReleaseCamera();
                _player.ControlsEnabled = !_paused && !(_onfoot?.Active ?? false);
                // kamera skočí späť za auto — bez trhania
                Vector3 fwd0 = new(Mathf.Sin(_player.Heading), 0, Mathf.Cos(_player.Heading));
                _camPos = new Vector3(_player.X, _player.Y, _player.Z) - fwd0 * 9.5f + Vector3.Up * 3.6f;
            }
            _wasCutscenePlaying = cutPlaying;
            _peter.UpdatePeter(dt, _player, _missions, _hud);
            _onfoot?.Update(dt);
            _peds?.Update(dt, _camera.GlobalPosition);
            UpdateDayNight(dt);
            if (_storm) UpdateStorm(dt);
            _sfx.UpdateEngine(_player.Rpm, _player.Throttle, _player.Drifting, _player.TurboOn, _player.Handbrake && _player.Kmh > 20);
        }
        _weather?.Update(dt, _camera.GlobalPosition);
        _bridgeLights?.Update(dt, !_isDay);
        UpdateCamera(dt);
        if (_campaign != null && _campaign.Active >= 0) _hud.UpdateHudCampaign(dt, _player, _campaign, _radio);
        else _hud.UpdateHud(dt, _player, _missions, _radio);

        if (_shotMode)
        {
            _shotFrames++;
            _shotTime += dt;
            if (_shotKind == 2)
            {
                _hud.Visible = false;
                _camera.Position = new Vector3(_player.X, _player.Y + 260, _player.Z + 40);
                _camera.LookAt(new Vector3(_player.X, _player.Y, _player.Z));
                _camera.Fov = 60;
            }
            if (_shotKind == 3)
            {
                _hud.Visible = false;
                _env.FogEnabled = false;
                _env.VolumetricFogEnabled = false;
                Vector3 back = new(-Mathf.Sin(_player.Heading), 0, -Mathf.Cos(_player.Heading));
                _camera.Position = new Vector3(_player.X, _player.Y + 8, _player.Z) + back * 16;
                _camera.LookAt(new Vector3(_player.X, _player.Y + 1, _player.Z));
                _camera.Fov = 60;
            }
            if (_shotKind == 10 || _shotKind == 11)
            {
                _hud.Visible = false;
                _env.FogEnabled = false;
                _env.VolumetricFogEnabled = false;
                if (!_shotCamReady) SetupRoofShot(false);
            }
                            if (_shotKind == 7 || _shotKind == 8 || _shotKind == 12)
                {
                    _hud.Visible = false;
                    _env.FogEnabled = false;
                    _env.VolumetricFogEnabled = false;
                    if (!_shotCamReady) SetupBuildingShot(_shotKind == 7);
                }
            if (_shotKind == 13)
            {
                _hud.Visible = false;
                _env.FogEnabled = false;
                _env.VolumetricFogEnabled = false;
                if (!_shotCamReady) SetupCloseShot();
            }
            if (_shotKind == 9)
            {
                _hud.Visible = false;
                _env.FogEnabled = false;
                _env.VolumetricFogEnabled = false;
                Vector3 fwd = new(Mathf.Sin(_player.Heading), 0, Mathf.Cos(_player.Heading));
                Vector3 rgt = new(Mathf.Cos(_player.Heading), 0, -Mathf.Sin(_player.Heading));
                var tgt = new Vector3(_player.X, _player.Y + 0.8f, _player.Z);
                _camera.Position = tgt - fwd * 4.6f + rgt * 3.4f + Vector3.Up * 2.1f;
                _camera.LookAt(tgt);
                _camera.Fov = 45;
            }
            if (_shotKind == 21 || _shotKind == 22 || _shotKind == 23)
            {
                // --shotcastle/bridge/hud: HUD ostáva (23), kamera cutscény (21/22)
                if (_shotKind == 21 || _shotKind == 22)
                {
                    _hud.Visible = false;
                    _env.FogEnabled = false;
                    _env.VolumetricFogEnabled = false;
                }
                if (_shotKind == 22)
                {
                    // pohľad na bariéry na moste: bariéry na s=A+55, auto na A−35
                    float bs = Route.BridgeS0 + 55;
                    Vector2 bxz = Route.Pose(bs, 0, out _);
                    var tgt = new Vector3(bxz.X, Heights.WheelGroundY(bxz.X, bxz.Y, bs, 0) + 1f, bxz.Y);
                    Vector3 fwd = new(Mathf.Sin(_player.Heading), 0, Mathf.Cos(_player.Heading));
                    Vector3 rgt = new(Mathf.Cos(_player.Heading), 0, -Mathf.Sin(_player.Heading));
                    _camera.Position = tgt - fwd * 14f + rgt * 6f + Vector3.Up * 3.4f;
                    _camera.LookAt(tgt + fwd * 2f);
                    _camera.Fov = 62;
                }
            }
            if (_shotKind == 31)
            {
                // detail postavy (Peter): kontrola anatomického modelu a tváre
                _hud.Visible = false;
                _env.FogEnabled = false;
                _env.VolumetricFogEnabled = false;
                if (_peter.Label != null) _peter.Label.Visible = false;
                Vector3 pp = _peter.Position;
                _camera.Position = pp + new Vector3(1.25f, 1.28f, 2.55f);
                _camera.LookAt(pp + new Vector3(0f, 1.02f, 0f));
                _camera.Fov = 36f;
            }
            if (_shotKind == 32)
            {
                // detail Ulice: zastávka, lampa, značka a obrubník na jednom zábere
                _hud.Visible = false;
                _env.FogEnabled = false;
                _env.VolumetricFogEnabled = false;
                float ss = Route.Length * 0.18f;
                Vector2 sp = Route.Pose(ss, 8.5f, out _);
                float sy = Heights.WheelGroundY(sp.X, sp.Y, ss, 8.5f);
                Vector2 cp = Route.Pose(ss - 9f, 0.5f, out _);
                float cy = Heights.WheelGroundY(cp.X, cp.Y, ss - 9f, 0.5f);
                _camera.Position = new Vector3(cp.X, cy + 2.6f, cp.Y);
                _camera.LookAt(new Vector3(sp.X, sy + 1.45f, sp.Y));
                _camera.Fov = 56f;
            }
            if (_shotKind == 33)
            {
                // nočný záber: osvetlenie ulice, lampy, okná a obloha
                _hud.Visible = false;
            }
            if (_shotTime >= 4f)
            {
                GD.Print($"[shot] hráč {_player.X:F1},{_player.Y:F1},{_player.Z:F1} heading {_player.Heading:F2} · rýchlosť {_player.Kmh:F1} km/h · kolízie {_player.CollisionHits} · kamera {_camera.Position}");
                var img = GetViewport().GetTexture().GetImage();
                string file = _shotKind switch
                {
                    2 => "/tmp/opencode/kruhac_shot2.png",
                    3 => "/tmp/opencode/kruhac_shot3.png",
                    4 => "/tmp/opencode/kruhac_shot4.png",
                    5 => "/tmp/opencode/kruhac_shot5.png",
                    6 => "/tmp/opencode/kruhac_shot6.png",
                    7 => "/tmp/opencode/kruhac_bld.png",
                    8 => "/tmp/opencode/kruhac_panel.png",
                    9 => "/tmp/opencode/kruhac_car.png",
                    10 => "/tmp/opencode/kruhac_roof.png",
                    11 => "/tmp/opencode/kruhac_tent.png",
                    12 => "/tmp/opencode/kruhac_tent2.png",
                    13 => "/tmp/opencode/kruhac_close.png",
                    21 => "/tmp/opencode/kruhac_castle.png",
                    22 => "/tmp/opencode/kruhac_bridge.png",
                    23 => "/tmp/opencode/kruhac_hud.png",
                    31 => "/tmp/opencode/kruhac_ped.png",
                    32 => "/tmp/opencode/kruhac_props.png",
                    33 => "/tmp/opencode/kruhac_night.png",
                    _ => "/tmp/opencode/kruhac_shot.png",
                };
                img.SavePng(file);
                GD.Print("[shot] uložené");
                GetTree().Quit();
            }
        }
    }

    private void UpdateCamera(float dt)
    {
        if (_player == null || _camera == null) return;
        // snímkové režimy 7..32 majú vlastnú kameru — UpdateCamera by ju prepísal
        if (_shotMode && _shotKind >= 7 && _shotKind <= 32) return;
        if (_onfoot != null && _onfoot.Active) return; // kameru drží peší režim
        if (_cutscene != null && _cutscene.Playing) return; // kameru drží cutscéna
        Vector3 carPos = new(_player.X, _player.Y, _player.Z);
        Vector3 fwd = new(Mathf.Sin(_player.Heading), 0, Mathf.Cos(_player.Heading));
        // GTA IV chase kamera: nižšie, bližšie k autu, užší FOV
        float dist = _player.Noclip ? 13f : Mathf.Lerp(6.6f, 9.0f, Mathf.Clamp(_player.Kmh / 260f, 0, 1));
        float height = _player.Noclip ? 6.5f : 2.55f;
        Vector3 desired = carPos - fwd * dist + Vector3.Up * height;
        _camPos = _camPos.Lerp(desired, 1 - Mathf.Exp(-7f * dt));
        _camera.Position = _camPos;
        _camera.LookAt(carPos + fwd * 5.5f + Vector3.Up * 1.15f);
        _camera.Fov = Mathf.Lerp(58f, 74f, Mathf.Clamp(_player.Kmh / 240f, 0, 1));
    }

    // ---------- vstup (InputMap akcie: klávesnica + gamepad) ----------
    public override void _UnhandledInput(InputEvent @event)
    {
        Key code = Key.None;
        if (@event is InputEventKey k)
        {
            if (!k.Pressed || k.Echo) return;
            code = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
            // cheat buffer: písmená a–z (WASD jazdia ďalej, buffer ich neruší)
            char c = KeyToChar(code);
            bool cheatMatched = false;
            if (c != '\0' && _cheats != null)
            {
                _cheats.Key(c, _cheatApi);
                cheatMatched = _cheats.LastMatched;
            }
            else if (_cheats != null) _cheats.Cancel();
            if (cheatMatched) return;
        }
        else if (@event is InputEventJoypadButton jb)
        {
            if (!jb.Pressed) return;
        }
        else return;

        bool typing = _cheats?.Locked ?? false;

        // replay misií v mape [M]: čísla 1–0 spustia misiu (len keď je mapa otvorená)
        if (_hud.BigMapVisible && _campaign != null && (_cutscene == null || !_cutscene.Playing) && code != Key.None)
        {
            int replayIdx = -1;
            if (code >= Key.Key1 && code <= Key.Key9) replayIdx = (int)(code - Key.Key1);
            else if (code == Key.Key0) replayIdx = 9;
            if (replayIdx >= 0)
            {
                ToggleBigMap();
                _campaign.StartMission(replayIdx, replay: true);
                _hud.SetReplayPanel(false, _campaign);
                _hud.Toast($"REPLAY · {_campaign.Missions[replayIdx].Name}");
                return;
            }
        }

        // ---------- modálne okná: garáž / nastavenia ----------
        if (_garage != null && _garage.Open)
        {
            if (Action(@event, GameInput.Pause) || Action(@event, GameInput.Garage)) { _garage.Close(); SetPaused(false); }
            else if (code == Key.Key1) _garage.ApplyIndex(0);
            else if (code == Key.Key2) _garage.ApplyIndex(1);
            return;
        }
        if (_settings != null && _settings.Open)
        {
            if (Action(@event, GameInput.Pause)) { _settings.Close(); OnSettingsClosed(); }
            return;
        }

        // ---------- pauza / štart ----------
        if (_started && Action(@event, GameInput.Pause))
        {
            if (_hud.BigMapVisible) { ToggleBigMap(); return; }
            TogglePauseMenu();
            return;
        }
        if (Action(@event, GameInput.Confirm) && (!_started || _hud.MenuVisible))
        {
            StartGame();
            return;
        }
        if (typing || !_started || _paused) return;

        if (Action(@event, GameInput.Confirm)) { _onfoot.Toggle(); return; }

        if (Action(@event, GameInput.Interact))
        {
            if (_cutscene != null && _cutscene.Playing) { _cutscene.Skip(); return; }
            if (_onfoot != null && _onfoot.Active) { _peter.Interact(_player, _missions, _hud); return; }
            if (_campaign != null) { _campaign.Interact(); if (_campaign.Active < 0) _peter.Interact(_player, _missions, _hud); }
            else _peter.Interact(_player, _missions, _hud);
            return;
        }
        if (Action(@event, GameInput.RadioPrev)) { _radio.Prev(); return; }
        if (Action(@event, GameInput.RadioNext)) { if (!_player.Noclip) _radio.Next(); return; }
        if (Action(@event, GameInput.Mute)) { ToggleMute(); return; }
        if (Action(@event, GameInput.Map)) { ToggleBigMap(); if (_campaign != null) _hud.SetReplayPanel(_hud.BigMapVisible, _campaign); return; }
        if (Action(@event, GameInput.Bloom)) { CycleBloom(); return; }
        if (Action(@event, GameInput.Garage)) { _garage.OpenGarage(); SetPaused(true); return; }
        if (Action(@event, GameInput.Storm)) { ToggleStorm(); return; }
        if (Action(@event, GameInput.Turbo))
        {
            if (_onfoot.Active) return;
            _player.ToggleTurbo();
            _hud.Toast(_player.TurboOn ? "TURBO ZAPNUTÉ" : "TURBO VYPNUTÉ");
            return;
        }
        if (Action(@event, GameInput.Horn))
        {
            if (_onfoot.Active) return;
            _player.Horn(); _sfx.Horn(); _hud.Toast("Klaksón · stres uvoľnený", 1.2f);
            return;
        }
        if (Action(@event, GameInput.Restart))
        {
            if (_onfoot.Active) return; // R pešo = prebiť zbraň
            Restart();
        }
    }

    private static bool Action(InputEvent e, string action) => e.IsActionPressed(action);

    private static char KeyToChar(Key k)
    {
        if (k >= Key.A && k <= Key.Z) return (char)('a' + (k - Key.A));
        return '\0';
    }

    private void StartGame()
    {
        _started = true;
        _garage?.Close();
        _settings?.Close();
        _pauseMenu?.Close();
        _settingsFromPause = false;
        SetPaused(false);
        _hud.ShowMenu(false);
        _radio.Play();
        _hud.Toast("ŠTART · [F] kampaň/Peter · mapa [M] · Esc pauza", 3f);
    }

    private void SetPaused(bool on)
    {
        _paused = on;
        if (!on)
        {
            _pauseMenu?.Close();
            _settingsFromPause = false;
        }
        _player.ControlsEnabled = !on && !(_onfoot?.Active ?? false);
        if (on) Input.MouseMode = Input.MouseModeEnum.Visible;
        else if (_onfoot?.Active ?? false) Input.MouseMode = Input.MouseModeEnum.Captured;
        else Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    // ---------- pauza [Esc] ----------
    private void TogglePauseMenu()
    {
        if (_pauseMenu == null) return;
        if (_pauseMenu.Open)
        {
            _pauseMenu.Close();
            SetPaused(false);
        }
        else
        {
            _pauseMenu.OpenMenu();
            SetPaused(true);
        }
    }

    private void OnPauseResume()
    {
        _pauseMenu?.Close();
        SetPaused(false);
    }

    private void OnPauseRestart()
    {
        _pauseMenu?.Close();
        Restart();
        SetPaused(false);
    }

    private void OnPauseSettings()
    {
        _pauseMenu?.Close();
        _settingsFromPause = true;
        _settings.OpenPanel();
        SetPaused(true);
    }

    private void OnSettingsClosed()
    {
        if (_settingsFromPause)
        {
            // z nastavení späť do pauzy (nie hneď do jazdy)
            _settingsFromPause = false;
            _pauseMenu?.OpenMenu();
            SetPaused(true);
        }
        else SetPaused(false);
    }

    private void OnPauseQuit()
    {
        ProgressSave.Save();
        GetTree().Quit();
    }

    private void ToggleBigMap()
    {
        _hud.ToggleBigMap();
        SetPaused(_hud.BigMapVisible);
        if (_hud.BigMapVisible) _hud.Toast("MAPA TRASY · M zavrieť", 1.6f);
    }

    private void Restart()
    {
        Vector2 start = Route.Pose(8, GameConfig.LaneOffset, out float sh);
        _player.ResetTo(start.X, start.Y, Heights.WheelGroundY(start.X, start.Y, 8, GameConfig.LaneOffset), sh);
        _player.Repair();
        _missions.Cancel();
        _campaign?.Cancel();
        _hud.Toast("Reštart na štarte kolóny. Nádrž dotankovaná.");
    }

    private void ToggleMute()
    {
        _muted = !_muted;
        AudioServer.SetBusMute(0, _muted);
        _radio.MasterMuted = _muted;
        _sfx.SetMuted(_muted);
        _hud.Toast(_muted ? "ZVUK VYPNUTÝ · X" : "ZVUK ZAPNUTÝ · X", 1.4f);
    }

    private void CycleBloom()
    {
        _bloomIdx = (_bloomIdx + 1) % 3;
        float[] intensity = { 0f, 0.72f, 1.15f };
        _env.GlowEnabled = _bloomIdx != 0;
        _env.GlowIntensity = intensity[_bloomIdx];
        _hud.Toast("Bloom: " + new[] { "VYP.", "SLABÝ", "JASNÝ" }[_bloomIdx], 1.4f);
    }

    // ---------- deň / noc ----------
    private void UpdateDayNight(float dt)
    {
        if (!_timeFreeze)
        {
            _dayTime = Mathf.PosMod(_dayTime + dt / 480f, 1f);
            ApplyDayPhase(_dayTime);
        }
    }

    private void ApplyDayPhase(float t)
    {
        float elev = Mathf.Cos(t * Mathf.Tau);          // 1 = poludnie, -1 = polnoc
        // Slnko nikdy nie je presne v zenite: pri -90° miznú tiene (padajú presne
        // pod objekt) a celý svet vyzerá plochý. Najvyššie poludňajšie slnko je
        // 62° nad obzorom, ráno/večer 22°.
        float sunPitch = -(22f + 40f * Mathf.Clamp(elev, 0f, 1f));
        _sun.RotationDegrees = new Vector3(sunPitch, 138f + t * 360f, 0);
        // GTA IV / zlatá hodina: nižšie slnko, teplé svetlo a dlhé tiene
        _sun.LightEnergy = Mathf.Max(0, elev) * 1.42f + 0.02f;
        // teplé slnko nízko nad obzorom, jemne biele na poludnie
        float warm = Mathf.Clamp(1f - elev * 1.9f, 0f, 1f);
        _sun.LightColor = new Color(1f, 0.94f, 0.83f).Lerp(new Color(1f, 0.55f, 0.26f), warm);
        // mesiac svieti, keď je slnko pod obzorom
        float night = Mathf.Clamp(-elev, 0f, 1f);
        if (_moon != null)
        {
            _moon.LightEnergy = night * night * 0.62f;
            _moon.RotationDegrees = new Vector3(-28f - 30f * night, 318f + t * 360f, 0);
        }
        _env.AmbientLightEnergy = 0.30f + Mathf.Max(0, elev) * 0.52f + night * 0.18f;
        _env.BackgroundEnergyMultiplier = 0.12f + Mathf.Clamp(elev + 0.2f, 0, 1) * 0.95f;
        // noc je tmavá zámerne, ale oko má vidieť obrysy — mierne pridvihneme expozíciu
        _env.TonemapExposure = Mathf.Lerp(1.04f, 1.24f, night);

        // ---------- hmla: farba deň/noc + búrka (hustotu rieši SkyEnvironment) ----------
        // modrosivý opar namiesto mliečnej šedej — obraz zostáva kontrastný
        Color dayFog = new(0.62f, 0.70f, 0.80f), nightFog = new(0.016f, 0.026f, 0.050f);
        Color fogCol = nightFog.Lerp(dayFog, Mathf.Clamp(elev + 0.15f, 0, 1)).Lerp(new Color(0.92f, 0.62f, 0.40f), warm * 0.22f);
        if (SkyEnvironment.Storm)
            fogCol = fogCol.Lerp(new Color(0.08f, 0.10f, 0.13f).Lerp(new Color(0.40f, 0.45f, 0.50f), Mathf.Clamp(elev + 0.2f, 0, 1)), 0.72f);
        _env.FogLightColor = fogCol;

        // ---------- obloha: farby podľa fázy dňa (sky.gdshader) ----------
        float dayMix = Mathf.Clamp(elev + 0.1f, 0f, 1f);
        float duskBand = Mathf.Clamp(1f - Mathf.Abs(elev - 0.06f) * 4.5f, 0f, 1f);
        // letné nebo: sýty blankyt hore, svetlý obzor, teplý pás pri slnku
        Color dayTop = new(0.09f, 0.24f, 0.54f);
        Color dayHor = new(0.62f, 0.74f, 0.88f);
        Color sunsetHor = new(0.98f, 0.56f, 0.30f);
        Color skyTop = new Color(0.010f, 0.018f, 0.052f).Lerp(dayTop, dayMix);
        Color skyHor = new Color(0.042f, 0.058f, 0.098f)
            .Lerp(dayHor, Mathf.Clamp(elev + 0.15f, 0f, 1f))
            .Lerp(sunsetHor, duskBand * 0.70f);
        Color groundCol = new Color(0.045f, 0.055f, 0.045f).Lerp(new Color(0.15f, 0.17f, 0.11f), dayMix);
        Vector3 toSun = _sun.GlobalTransform.Basis.Z;
        Vector3 toMoon = _moon != null ? _moon.GlobalTransform.Basis.Z : -toSun;

        // Voda: odrazy a lesk sa synchronizujú každú snímku (lacné)
        WaterBuilder.SetSunInfo(toSun, _sun.LightColor, _sun.LightEnergy, skyHor);

        // Sky shader: uniformy prepisuj len po kvantovaní fázy dňa (~1× za
        // sekundu), aby sa radiačná mapa neprepočítavala každú snímku.
        float skyDelta = Mathf.Abs(Mathf.PosMod(t - _lastSkyT + 0.5f, 1f) - 0.5f);
        bool stormChanged = _lastSkyStorm != SkyEnvironment.Storm;
        if (_skyMat != null && (skyDelta > 0.0015f || stormChanged))
        {
            _lastSkyT = t;
            _lastSkyStorm = SkyEnvironment.Storm;
            float nightAmt = Mathf.Clamp((0.08f - elev) / 0.35f, 0f, 1f);
            float sunsetAmt = Mathf.Clamp(1f - Mathf.Abs(elev - 0.02f) * 3.2f, 0f, 1f);
            float starAmt = Mathf.Clamp((0.02f - elev) / 0.22f, 0f, 1f);
            bool storm = SkyEnvironment.Storm;
            Color cloudCol = new Color(0.92f, 0.93f, 0.96f)
                .Lerp(new Color(0.96f, 0.64f, 0.42f), sunsetAmt * 0.55f)
                .Lerp(new Color(0.06f, 0.075f, 0.11f), Mathf.Max(nightAmt * 0.85f, storm ? 0.45f : 0f));
            _skyMat.SetShaderParameter("top_color", skyTop);
            _skyMat.SetShaderParameter("horizon_color", skyHor);
            _skyMat.SetShaderParameter("ground_color", groundCol);
            _skyMat.SetShaderParameter("sunset_color", new Color(0.95f, 0.52f, 0.28f).Lerp(new Color(1f, 0.72f, 0.42f), dayMix * 0.5f));
            _skyMat.SetShaderParameter("sun_dir", toSun);
            _skyMat.SetShaderParameter("sun_color", _sun.LightColor);
            _skyMat.SetShaderParameter("sun_energy", Mathf.Clamp(_sun.LightEnergy, 0f, 2f));
            _skyMat.SetShaderParameter("moon_dir", toMoon);
            _skyMat.SetShaderParameter("night_amount", nightAmt);
            _skyMat.SetShaderParameter("sunset_amount", sunsetAmt);
            _skyMat.SetShaderParameter("star_amount", starAmt);
            _skyMat.SetShaderParameter("cloud_amount", storm ? 0.92f : 0.50f);
            _skyMat.SetShaderParameter("cloud_color", cloudCol);
            _skyMat.SetShaderParameter("cloud_dark", Mathf.Clamp(nightAmt * 0.8f + (storm ? 0.38f : 0f), 0f, 1f));
            // slnečné lúče: najsilnejšie nízko nad obzorom, v búrke a v noci slabé
            float lowSun = Mathf.Clamp(1f - elev * 0.85f, 0f, 1f);
            float rayAmt = Mathf.Clamp((elev + 0.04f) * 3.5f, 0f, 1f) * lowSun;
            if (storm) rayAmt *= 0.22f;
            _skyMat.SetShaderParameter("sun_rays", rayAmt);
        }

        _isDay = elev > 0;
        // okná budov a pouličné lampy sa rozsvietia pri súmraku (deň = 0, noc = 1)
        float nightBlend = Mathf.Clamp((0.12f - elev) / 0.28f, 0f, 1f);
        BuildingBuilder.SetNight(nightBlend);
        StreetProps.SetNight(nightBlend);
        CarModels.SetNight(nightBlend);
        SkyEnvironment.SetDayAmount(Mathf.Clamp(elev, 0f, 1f), Mathf.Clamp(-elev, 0f, 1f));
        _player?.SetNight(nightBlend);
    }

    private void SetDay(bool day)
    {
        _isDay = day;
        _dayTime = day ? 0f : 0.5f;
        ApplyDayPhase(_dayTime);
    }

    private void ToggleTimeFreeze()
    {
        _timeFreeze = !_timeFreeze;
        _hud.Toast(_timeFreeze ? "ČAS ZASTAVENÝ" : "Čas beží ďalej");
    }

    // ---------- búrka / zima ----------
    private void ToggleStorm()
    {
        _storm = !_storm;
        _weather?.SetRain(_storm);
        _hud.Toast(_storm ? "BÚRKA: ZAP. · dážď, blesky a hrom" : "BÚRKA: VYP. · cesty schnú");
    }

    private void ToggleSnow()
    {
        bool on = (_weather?.SnowAmount ?? 0f) <= 0.01f;
        _weather?.SetSnow(on ? 0.85f : 0f);
        _hud.Toast(on ? "ZIMA: sneh zapnutý (pokrývka 85 %)" : "ZIMA: sneh vypnutý");
    }

    private void UpdateStorm(float dt)
    {
        _stormT -= dt;
        if (_stormT > 0) return;
        _stormT = _rng.RandfRange(4f, 12f);
        _thunder?.Play();
        float baseEnergy = _sun.LightEnergy;
        _sun.LightEnergy = 4.0f;
        _env.AmbientLightEnergy = 2.2f;
        var tw = CreateTween();
        tw.TweenProperty(_sun, "light_energy", baseEnergy, 0.4f);
        tw.Parallel().TweenProperty(_env, "ambient_light_energy", 0.25f, 0.5f);
    }

    private CharacterRig SpawnRig(string path, Vector3 pos)
    {
        var scene = ResourceLoader.Load<PackedScene>(path);
        if (scene == null) { GD.PrintErr($"[kampaň] chýba scéna {path}"); return null; }
        var rig = scene.Instantiate<CharacterRig>();
        rig.Name = path.Contains("Peter") ? "PeterRig" : "JaRig";
        AddChild(rig);
        rig.GlobalPosition = pos;
        rig.Visible = false;
        return rig;
    }

    private CutsceneManager SpawnCutscene()
    {
        var scene = ResourceLoader.Load<PackedScene>("res://Scenes/CutsceneRig.tscn");
        if (scene == null) { GD.PrintErr("[kampaň] chýba CutsceneRig.tscn"); return null; }
        var cs = scene.Instantiate<CutsceneManager>();
        cs.Name = "Cutscény";
        AddChild(cs);
        return cs;
    }

    private void OnCheatToast(string msg)
    {
        if (_hud == null) return;
        if (msg.StartsWith("CHEAT: ")) _hud.CheatToast(msg[7..]);
        else _hud.Toast(msg);
    }
}
