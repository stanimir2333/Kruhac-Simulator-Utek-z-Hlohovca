using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Hráčove auto: arkádová fyzika s bicyklovým modelom, saturáciou pneumatík
/// (tanh), prenosom záťaže, 4-bodovým odpružením, prevodovkou, prehrievaním,
/// turbom, ručnou brzdou, drift bodovaním a OBB kolíziami s budovami.
/// Port src/physics/vehicle.js:updateVehicle s rovnakými konštantami
/// (HANDLING), takže sa správa ako webová verzia.
/// Konvencia: kladný Steer = doľava, heading rastie doľava (input.axis()).
/// </summary>
public partial class PlayerVehicle : Node3D
{
    // ---------- KONŠTANTY (src/physics/vehicle.js: HANDLING) ----------
    private const float Gravity = 9.81f;
    private const float SteerLow = 0.62f, SteerHigh = 0.10f, SteerRef = 35f;
    private const float SteerResponse = 9f, SteerReturnBase = 6.5f, SteerReturnSpeed = 0.10f, SteerReturnMax = 5f;
    private const float FrontStiff = 11.0f, RearStiff = 10.2f;
    private const float FrontMu = 1.00f, RearMu = 1.07f, HandMu = 0.45f;
    private const float PowerLoss = 0.16f, CounterGain = 0.30f, TireLowSpeed = 6.5f, MinMu = 0.12f;
    private const float BrakeAcc = 15.5f, ReverseAcc = 3.4f, EngineBrake = 1.1f;
    private const float Rolling = 0.006f, Aero = 0.00012f, HandbrakeAcc = 4.2f, Overspeed = 14f;
    private const float DriveGainMax = 1.4f, SlideDrag = 0.10f;
    private const float SusHz = 1.7f, SusDamping = 0.62f, SusLongTransfer = 0.0048f, SusLatTransfer = 0.0052f;
    private const float SusTravel = 0.115f, PitchGain = 1.30f, RollGain = 1.45f;
    private const float PitchMax = 0.11f, RollMax = 0.13f, BumpGain = 8f, BumpMax = 2.2f, BumpSpeedLoss = 0.35f;
    private const float BodyMass = 1250f, BodyInertia = 1800f, BodyFront = 1.15f, BodyRear = 1.40f;
    private const float YawDamp = 0.50f, SlipYawDamp = 1.5f;
    private const float EmptyFuelMaxKmh = 50f;
    private readonly int[] _gearShiftKmh = { 30, 60, 95, 135, 185 };

    // ---------- STAV VOZIDLA ----------
    public float Speed;        // m/s vpred (vLong)
    public float LatV;         // bočná zložka (kladná doľava)
    public float Heading;
    public float Steer;        // −1..1 normované riadenie (nie radiány)
    public float YawRate;
    public float Grade;
    public float AccLong, AccLat;
    public int Gear = 1;
    public float Rpm;
    public float Temp = 0.2f;
    public float Stress;
    public float Fuel = 1f;
    public bool TurboOn;
    public bool Handbrake;
    public bool Noclip;
    public bool ControlsEnabled = true;
    public GameConfig.EngineSpec Engine = GameConfig.Tdi;

    // diagnostika / headless test jazdy
    public bool DebugDrive;
    public float DebugThrottle, DebugSteer;
    public int CollisionHits;
    private float _dbgT;

    // odpruženie karosérie (vizuál): 0 = pravý predný, 1 = ľavý predný,
    // 2 = pravý zadný, 3 = ľavý zadný (rgt v tomto svete mieri doľava)
    public float Pitch, Roll;
    public float X, Z, Y;
    public readonly float[] Sus = new float[4];
    public readonly float[] SusV = new float[4];

    // drift
    public bool Drifting;
    public float DriftPending, DriftBanked, DriftMult = 1;
    public float DriftTotal => DriftBanked + DriftPending;
    private float _driftCombo, _driftIdle;

    // vstup / telemetria
    public float Throttle, BrakeInput, SteerInput;
    public bool Braking;
    public float Kmh => Mathf.Abs(Speed) * GameConfig.KmhPerMps;

    // uzly
    private Node3D _visual;
    private readonly Node3D[] _wheels = new Node3D[4];
    private StandardMaterial3D _brakeMat;
    private StandardMaterial3D _paintMat;
    private SpotLight3D _headL, _headR;
    private float _wheelSpin;

    // svet
    private BuildingGrid _grid;
    private HeightField _heights;
    private RoutePath _route;
    public Vector4 HeightsBounds = new(-1000, -1000, 1000, 1000);
    /// <summary>Stredy AI áut z TrafficSystem (aktualizuje Main každý snímok).</summary>
    public IReadOnlyList<Vector2> TrafficPositions;

    public override void _Ready()
    {
        Name = "Hráč";
        BuildVisual();
        Heading = 0;
    }

    public void Init(float x, float z, float y, float heading)
    {
        X = x; Z = z; Y = y; Heading = heading;
        Position = new Vector3(X, Y, Z);
        Rotation = new Vector3(0, Heading, 0);
    }

    // ---------- VZHĽAD AUTA ----------
    private Node3D _shell;

    private void BuildVisual()
    {
        // Rovnaká zostava ako web (cars.js: bodyRig): karoséria sa nakláňa
        // okolo ťažiska 0,45 m nad zemou, kolesá zostávajú na zemi.
        _visual = new Node3D { Name = "Karoséria", Position = new Vector3(0, 0.45f, 0) };
        AddChild(_visual);
        _shell = new Node3D { Name = "KarosériaShell", Position = new Vector3(0, -0.45f, 0) };
        _visual.AddChild(_shell);

        var paint = new StandardMaterial3D
        {
            AlbedoColor = new Color(1.0f, 0.55f, 0.05f),
            Metallic = 0.55f,
            Roughness = 0.28f,
        };
        _paintMat = paint;
        var glass = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.06f, 0.09f, 0.12f),
            Metallic = 0.4f,
            Roughness = 0.08f,
        };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.05f, 0.06f), Roughness = 0.8f };
        _brakeMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.45f, 0.02f, 0.02f),
            EmissionEnabled = true,
            Emission = new Color(0.8f, 0.02f, 0.02f),
            EmissionEnergyMultiplier = 0.4f,
        };
        var headMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.96f, 0.82f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.96f, 0.8f),
            EmissionEnergyMultiplier = 1.6f,
        };

        // Skutočný model z webovej verzie (OBJ, rovnaké súbory ako assets/models).
        Mesh body = LoadModel("skoda_body.obj");
        Mesh tyre = LoadModel("skoda_tyre.obj");
        Mesh rim = LoadModel("skoda_wheel.obj");
        if (body != null && tyre != null && rim != null) BuildObjCar(body, tyre, rim, paint);
        else BuildBoxCar(paint, glass, dark, headMat);

        // svetlá: rovnaké pozície ako web (cars.js: lights(), y 0,76, z ±2,11)
        Box(new Vector3(0.5f, 0.20f, 0.12f), new Vector3(-0.71f, 0.76f, 2.11f), headMat);
        Box(new Vector3(0.5f, 0.20f, 0.12f), new Vector3(0.71f, 0.76f, 2.11f), headMat);
        Box(new Vector3(0.45f, 0.18f, 0.10f), new Vector3(-0.71f, 0.78f, -2.11f), _brakeMat);
        Box(new Vector3(0.45f, 0.18f, 0.10f), new Vector3(0.71f, 0.78f, -2.11f), _brakeMat);

        _headL = new SpotLight3D
        {
            Position = new Vector3(-0.6f, 0.75f, 2.1f),
            LightColor = new Color(1f, 0.95f, 0.8f),
            LightEnergy = 2.4f, SpotRange = 55f, SpotAngle = 38f, SpotAttenuation = 0.8f,
            ShadowEnabled = false,
        };
        _headR = new SpotLight3D
        {
            Position = new Vector3(0.6f, 0.75f, 2.1f),
            LightColor = new Color(1f, 0.95f, 0.8f),
            LightEnergy = 2.4f, SpotRange = 55f, SpotAngle = 38f, SpotAttenuation = 0.8f,
            ShadowEnabled = false,
        };
        _shell.AddChild(_headL);
        _shell.AddChild(_headR);
    }

    private static Mesh LoadModel(string file)
    {
        string path = "res://Models/" + file;
        var mesh = ResourceLoader.Exists(path) ? GD.Load<Mesh>(path) : null;
        if (mesh == null) GD.PushWarning($"[model] chýba {path} — používam krabicové auto");
        return mesh;
    }

    /// <summary>
    /// Karoséria z OBJ presne ako web: rotácia Z −90°, Y 180°, mierka
    /// 0,0368 (XZ) / 0,0308 (Y); stred v XZ, spodok karosérie 0,45 m nad zemou.
    /// </summary>
    private void BuildObjCar(Mesh body, Mesh tyre, Mesh rim, StandardMaterial3D paint)
    {
        const float sxz = 0.0368f, sy = 0.0308f;
        Basis rot = new Basis(Vector3.Up, Mathf.Pi) * new Basis(Vector3.Back, -Mathf.Pi / 2);
        Basis scale = new Basis(new Vector3(sxz, 0, 0), new Vector3(0, sy, 0), new Vector3(0, 0, sxz));
        Basis bodyBasis = scale * rot;
        Aabb bb = TransformedAabb(body, bodyBasis);
        float cx = bb.Position.X + bb.Size.X * 0.5f;
        float cz = bb.Position.Z + bb.Size.Z * 0.5f;
        _shell.AddChild(new MeshInstance3D
        {
            Name = "KarosériaOBJ",
            Mesh = body,
            MaterialOverride = paint,
            Transform = new Transform3D(bodyBasis, new Vector3(-cx, -bb.Position.Y + 0.45f, -cz)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });

        Basis wheelBasis = Basis.Identity.Scaled(Vector3.One * sxz) * new Basis(Vector3.Back, Mathf.Pi / 2);
        var tyreMat = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.08f, 0.09f), Roughness = 0.9f };
        var rimMat = new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.80f, 0.79f), Metallic = 0.45f, Roughness = 0.38f };
        float[] wx = { -0.82f, 0.82f, -0.82f, 0.82f };
        float[] wz = { 1.35f, 1.35f, -1.35f, -1.35f };
        for (int i = 0; i < 4; i++)
        {
            var w = new Node3D { Position = new Vector3(wx[i], 0.33f, wz[i]) };
            w.AddChild(new MeshInstance3D { Mesh = tyre, MaterialOverride = tyreMat, Transform = new Transform3D(wheelBasis, Vector3.Zero) });
            w.AddChild(new MeshInstance3D { Mesh = rim, MaterialOverride = rimMat, Transform = new Transform3D(wheelBasis, Vector3.Zero) });
            AddChild(w);
            _wheels[i] = w;
        }
    }

    private static Aabb TransformedAabb(Mesh mesh, Basis basis)
    {
        Aabb a = mesh.GetAabb();
        Vector3 mn = new(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 mx = new(float.MinValue, float.MinValue, float.MinValue);
        for (int i = 0; i < 8; i++)
        {
            Vector3 p = a.Position + new Vector3(
                (i & 1) != 0 ? a.Size.X : 0,
                (i & 2) != 0 ? a.Size.Y : 0,
                (i & 4) != 0 ? a.Size.Z : 0);
            p = basis * p;
            mn = new Vector3(Mathf.Min(mn.X, p.X), Mathf.Min(mn.Y, p.Y), Mathf.Min(mn.Z, p.Z));
            mx = new Vector3(Mathf.Max(mx.X, p.X), Mathf.Max(mx.Y, p.Y), Mathf.Max(mx.Z, p.Z));
        }
        return new Aabb(mn, mx - mn);
    }

    /// <summary>Záložné krabicové auto (keď sa OBJ nepodarí načítať).</summary>
    private void BuildBoxCar(StandardMaterial3D paint, StandardMaterial3D glass,
                             StandardMaterial3D dark, StandardMaterial3D headMat)
    {
        Box(new Vector3(1.8f, 0.42f, 4.3f), new Vector3(0, 0.52f, 0), paint);
        Box(new Vector3(1.72f, 0.30f, 1.2f), new Vector3(0, 0.78f, 1.25f), paint);   // kapota
        Box(new Vector3(1.52f, 0.46f, 1.9f), new Vector3(0, 0.98f, -0.15f), glass);  // kabína
        Box(new Vector3(1.62f, 0.16f, 2.1f), new Vector3(0, 1.23f, -0.2f), paint);   // strecha
        Box(new Vector3(1.8f, 0.32f, 0.7f), new Vector3(0, 0.62f, -1.95f), paint);   // zadok
        Box(new Vector3(1.5f, 0.08f, 0.34f), new Vector3(0, 1.06f, -1.95f), dark);   // spojler

        var wheelMesh = new CylinderMesh
        {
            TopRadius = 0.34f, BottomRadius = 0.34f, Height = 0.26f,
            RadialSegments = 14, Rings = 1,
        };
        var wheelMat = new StandardMaterial3D { AlbedoColor = new Color(0.07f, 0.07f, 0.08f), Roughness = 0.85f };
        float[] wx = { -0.86f, 0.86f, -0.86f, 0.86f };
        float[] wz = { 1.35f, 1.35f, -1.35f, -1.35f };
        for (int i = 0; i < 4; i++)
        {
            var w = new Node3D { Position = new Vector3(wx[i], 0.36f, wz[i]) };
            var mi = new MeshInstance3D { Mesh = wheelMesh, MaterialOverride = wheelMat, RotationDegrees = new Vector3(0, 0, 90) };
            w.AddChild(mi);
            AddChild(w);
            _wheels[i] = w;
        }
    }

    private void Box(Vector3 size, Vector3 pos, Material mat)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = mat,
            Position = pos,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        _shell.AddChild(mi);
    }

    // ---------- KOLÍZIE + SVET ----------
    public BuildingGrid Grid => _grid;
    public void SetColliders(List<BuildingCollider> colliders) => _grid = new BuildingGrid(colliders);

    public void BindWorld(HeightField hf, RoutePath route = null)
    {
        _heights = hf;
        _route = route;
        HeightsBounds = hf.Bounds;
    }

    /// <summary>Výška vozovky/terénu vrátane mostovej rampy (ako driveY vo web verzii).</summary>
    private float GroundY(float x, float z, float s, float lat)
        => _heights == null ? 0f : (_route != null ? _heights.WheelGroundY(x, z, s, lat) : _heights.GetHeight(x, z));

    private void ResolveBuildingCollisions()
    {
        if (_grid == null) return;
        Vector2 p = new(X, Z);
        float pen = _grid.Resolve(ref p, 1.15f, Y - 0.2f, Y + 0.9f);
        if (pen <= 0) return;
        X = p.X;
        Z = p.Y;
        float impact = Mathf.Abs(Speed) * 0.5f;
        Speed *= 0.55f;
        LatV *= 0.4f;
        CollisionHits++;
        Stress = Mathf.Min(1, Stress + Mathf.Min(0.3f, impact * 0.02f));
        if (DriftPending > 0) { DriftPending = 0; DriftMult = 1; _driftCombo = 0; }
    }

    /// <summary>
    /// Kolízia s AI dopravou: hráč je úsečka pozdĺž auta, cudzie auto kruh.
    /// Oproti webu (OBB SAT) zjednodušené, ale auto sa už neprepadne cez
    /// stojacu kolónu a protiidúce autá v druhom pruhu neklamú (3,5 m > 2,45).
    /// </summary>
    private void ResolveTrafficCollisions()
    {
        if (TrafficPositions == null || TrafficPositions.Count == 0) return;
        const float CarR = 0.9f, AiR = 1.55f;
        float minD = CarR + AiR;
        float fx = Mathf.Sin(Heading), fz = Mathf.Cos(Heading);
        Vector2 a = new(X - fx * 1.5f, Z - fz * 1.5f);
        Vector2 b = new(X + fx * 1.5f, Z + fz * 1.5f);
        for (int i = 0; i < TrafficPositions.Count; i++)
        {
            Vector2 tp = TrafficPositions[i];
            Vector2 ab = b - a;
            float len2 = ab.LengthSquared();
            float t = len2 > 1e-6f ? Mathf.Clamp((tp - a).Dot(ab) / len2, 0, 1) : 0;
            Vector2 q = a + ab * t;
            Vector2 d = q - tp;
            float dist = d.Length();
            if (dist >= minD) continue;
            Vector2 n = dist > 1e-4f ? d / dist : new Vector2(fz, -fx); // doľava
            float pen = minD - dist;
            X += n.X * pen;
            Z += n.Y * pen;
            a += n * pen;
            b += n * pen;
            float impact = Mathf.Abs(Speed) * 0.4f + Mathf.Abs(LatV) * 0.2f;
            Speed *= 0.72f;
            LatV *= 0.5f;
            CollisionHits++;
            Stress = Mathf.Min(1, Stress + Mathf.Min(0.25f, impact * 0.015f));
            if (DriftPending > 0) { DriftPending = 0; DriftMult = 1; _driftCombo = 0; }
        }
    }

    private static float Clampf(float x, float lo, float hi) => x < lo ? lo : (x > hi ? hi : x);

    private static float Smooth01(float t)
    {
        t = Clampf(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    // ---------- FYZIKA ----------
    public override void _PhysicsProcess(double delta)
    {
        if (!ControlsEnabled) return;
        float dt = Mathf.Clamp((float)delta, 0.001f, 0.05f);
        if (DebugDrive)
        {
            _dbgT += dt;
            if (_dbgT >= 1f)
            {
                _dbgT = 0;
                GD.Print($"[dbg] t speed={Speed:F2} m/s ({Kmh:F0} km/h) gear={Gear} thr={Throttle} steer={Steer:F2} heading={Heading:F2} pos={X:F1},{Z:F1} y={Y:F1} dt={dt:F4}");
            }
        }

        Throttle = DebugDrive ? DebugThrottle : ((Input.IsPhysicalKeyPressed(Key.W) || Input.IsPhysicalKeyPressed(Key.Up)) ? 1f : 0f);
        BrakeInput = DebugDrive ? 0f : ((Input.IsPhysicalKeyPressed(Key.S) || Input.IsPhysicalKeyPressed(Key.Down)) ? 1f : 0f);
        // ROVNAKÁ KONVENCIA AKO WEB: A/← = +1 (doľava), D/→ = −1 (doprava).
        // Predtým tu bolo D − A, preto sa auto točilo naopak než hráč čakal.
        float steerIn = DebugDrive ? DebugSteer
                      : ((Input.IsPhysicalKeyPressed(Key.A) || Input.IsPhysicalKeyPressed(Key.Left)) ? 1f : 0f)
                      - ((Input.IsPhysicalKeyPressed(Key.D) || Input.IsPhysicalKeyPressed(Key.Right)) ? 1f : 0f);
        SteerInput = steerIn;
        Handbrake = !DebugDrive && Input.IsPhysicalKeyPressed(Key.Space);
        if (Noclip) { StepNoclip(dt); return; }

        // ---------- RIADENIE: uhol klesá s rýchlosťou, vracia sa samo ----------
        float aspd0 = Mathf.Abs(Speed);
        float steerMax = SteerHigh + (SteerLow - SteerHigh) * (1 - Smooth01(aspd0 / SteerRef));
        float sresp = Mathf.Abs(steerIn) > 0.01f ? SteerResponse
            : SteerReturnBase + Mathf.Min(SteerReturnMax, aspd0 * SteerReturnSpeed);
        Steer += (steerIn - Steer) * Mathf.Min(1, sresp * dt);
        Steer = Clampf(Steer, -1, 1);
        float steerDelta = Steer * steerMax;

        // ---------- PREVODOVKA, PALIVO, STROP ----------
        int gears = 6;
        int g = Math.Max(1, Math.Min(gears, Gear));
        float vg = Engine.GearVmax[g];
        float vmaxEff = Fuel <= 0 ? EmptyFuelMaxKmh / GameConfig.KmhPerMps
                                 : (TurboOn ? Engine.TurboVmax : Engine.Vmax);

        // ---------- SKLON A SCHOD TERÉNU (DEM, obrubníky, most) ----------
        float s0 = 0, lat0 = 0;
        if (_route != null)
        {
            Vector2 p0 = new(X, Z);
            s0 = _route.NearestS(p0);
            lat0 = _route.LateralAt(s0, p0);
        }
        float groundHere = GroundY(X, Z, s0, lat0);
        float dyGround = groundHere - Y;
        float grade = Clampf(dyGround / Mathf.Max(0.5f, aspd0 * dt), -0.45f, 0.45f);
        Grade += (grade - Grade) * Mathf.Min(1, 8 * dt);
        float bump = 0;
        if (aspd0 > 0.8f && Mathf.Abs(dyGround) > 0.05f && Mathf.Abs(dyGround) < 0.8f)
        {
            bump = Clampf(dyGround * BumpGain, -BumpMax, BumpMax);
            Speed -= Mathf.Sign(Speed == 0 ? 1 : Speed) * Mathf.Min(aspd0, Mathf.Abs(dyGround) * BumpSpeedLoss);
        }

        // ---------- INTEGRÁCIA (podkroky ako web, max 20 ms) ----------
        float vLong = Speed, vLat = LatV, r = YawRate;
        int steps = Math.Max(1, Math.Min(5, Mathf.CeilToInt(dt / 0.02f)));
        float sh = dt / steps;
        float ayFSum = 0, ayRSum = 0, longSum = 0;
        float fx = Mathf.Sin(Heading), fz = Mathf.Cos(Heading);
        for (int step = 0; step < steps; step++)
        {
            float av = Mathf.Abs(vLong);
            float dir = vLong >= 0 ? 1f : -1f;

            // priečna dynamika: uhly šmyku oboch náprav voči smeru kolies
            float absL = Mathf.Max(0.5f, av);
            float alphaF = Mathf.Atan2(vLat + r * BodyFront, absL) - steerDelta * dir;
            float alphaR = Mathf.Atan2(vLat - r * BodyRear, absL);
            float muF = FrontMu, muR = RearMu;

            // kontra-riadenie pri šmyku
            float counter = 0;
            if (Mathf.Abs(steerIn) > 0.15f && Mathf.Abs(vLat) > 0.3f)
                counter = Clampf((steerIn * vLat) / (Mathf.Abs(vLat) + 0.25f), 0, 1) * Mathf.Abs(steerIn);
            if (Handbrake)
            {
                muR *= HandMu;
            }
            else
            {
                float power = Throttle * Mathf.Min(1, av / 16f) * (1 - counter * 0.75f);
                muR *= 1 - PowerLoss * power;
                muR += CounterGain * counter;
            }
            muR = Clampf(muR, MinMu, RearMu);
            muF = Clampf(muF, MinMu, FrontMu);

            float gripK = Smooth01(av / (TireLowSpeed * 0.5f));
            float shareF = BodyRear / (BodyFront + BodyRear);
            float shareR = BodyFront / (BodyFront + BodyRear);
            float ayF = -muF * Gravity * shareF * (float)Math.Tanh((FrontStiff * alphaF) / (muF * shareF));
            float ayR = -muR * Gravity * shareR * (float)Math.Tanh((RearStiff * alphaR) / (muR * shareR));

            // trecia kružnica: bočné zaťaženie zadku uberá ťah
            float latUseR = Mathf.Min(1, Mathf.Abs(ayR) / Mathf.Max(0.01f, muR * Gravity * shareR));
            float driveScale = Mathf.Sqrt(Mathf.Max(0, 1 - latUseR * latUseR));

            float driveGain = Mathf.Min(DriveGainMax, Mathf.Max(0, 1 - Mathf.Max(0, vLong) / vg));
            float boost = TurboOn ? 1.65f : 1f; // TURBO_TQ z missions.js
            float longAcc = Throttle * Engine.GearAcc[g] * boost * driveGain * driveScale;
            if (BrakeInput > 0.01f)
            {
                if (vLong > 0.3f) longAcc -= BrakeInput * BrakeAcc;
                else longAcc -= BrakeInput * ReverseAcc;
            }
            if (Throttle < 0.05f && av > 1) longAcc -= dir * EngineBrake;
            longAcc -= vLong * Rolling + dir * Aero * vLong * vLong;
            longAcc -= Gravity * Grade;
            if (Handbrake) longAcc -= dir * HandbrakeAcc;
            longAcc -= dir * Mathf.Abs(vLat) * SlideDrag;

            float mOverI = BodyMass / BodyInertia;
            r += mOverI * (BodyFront * ayF - BodyRear * ayR) * gripK * sh;
            float slipFrac = Mathf.Min(1, Mathf.Abs(vLat) / Mathf.Max(2, av));
            r *= 1 - Mathf.Min(0.5f, (YawDamp + SlipYawDamp * slipFrac) * sh);
            vLat += ((ayF + ayR) * gripK - vLong * r) * sh;
            vLong += longAcc * sh;

            // pri malej rýchlosti prevláda kinematický model
            float lowK = 1 - Smooth01(av / TireLowSpeed);
            if (lowK > 0.001f)
            {
                float kin = vLong * Mathf.Tan(steerDelta) / (BodyFront + BodyRear);
                r += (kin - r) * lowK * Mathf.Min(1, 12 * sh);
                vLat *= 1 - lowK * Mathf.Min(1, 12 * sh);
            }
            // strop yaw nad 150 km/h (diaľničná stabilita, ručná ho vypne)
            if (!Handbrake && av > 30)
            {
                float cap = 0.6f + 1.9f * (1 - Smooth01((av - 30) / 45));
                r = Clampf(r, -cap, cap);
            }
            if (vLong < GameConfig.MinReverseSpeed) vLong = GameConfig.MinReverseSpeed;
            if (vLong > vmaxEff) vLong = Mathf.Max(vmaxEff, vLong - Overspeed * sh);
            vLong = Clampf(vLong, -1e4f, 1e4f);

            // svetová rýchlosť a posun (rgt = (fz, −fx) = ľavá os)
            float wx = fx * vLong + fz * vLat;
            float wz = fz * vLong - fx * vLat;
            X += wx * sh;
            Z += wz * sh;
            Heading += r * sh;
            fx = Mathf.Sin(Heading); fz = Mathf.Cos(Heading);
            ayFSum += ayF; ayRSum += ayR; longSum += longAcc;
        }
        Speed = vLong;
        LatV = vLat;
        YawRate = float.IsFinite(r) ? r : 0;
        if (!float.IsFinite(Speed)) Speed = 0;
        if (!float.IsFinite(LatV)) LatV = 0;
        if (!float.IsFinite(Heading)) Heading = 0;
        // záťažové zrýchlenia pre odpruženie (web: accLong/accLat)
        float ayAvg = (ayFSum + ayRSum) / steps;
        float longAvg = longSum / steps;
        AccLong += (longAvg - AccLong) * Mathf.Min(1, 10 * dt);
        AccLat += (ayAvg - AccLat) * Mathf.Min(1, 10 * dt);

        // ---------- VÝŠKA + ODPRUŽENIE ----------
        SampleGroundAndSuspension(dt, bump);

        ResolveTrafficCollisions();
        ResolveBuildingCollisions();

        // medze sveta
        var b = HeightsBounds;
        X = Mathf.Clamp(X, b.X + 20, b.Z - 20);
        Z = Mathf.Clamp(Z, b.Y + 20, b.W - 20);

        // ---------- DRIFT BODY ----------
        float slipAngle = Mathf.Atan2(Mathf.Abs(LatV), Mathf.Max(1f, Mathf.Abs(Speed)));
        Drifting = (Mathf.Abs(Speed) > GameConfig.DriftMinSpeed && slipAngle > GameConfig.DriftMinSlip)
            || (Handbrake && Mathf.Abs(Speed) > GameConfig.DriftMinSpeed && Mathf.Abs(Steer) > GameConfig.DriftMinSteer);
        if (Drifting)
        {
            _driftCombo += dt;
            DriftMult = Mathf.Min(5f, 1f + Mathf.Floor(_driftCombo / 2f) * 0.5f);
            DriftPending += Mathf.Abs(Speed) * slipAngle * 14f * DriftMult * dt;
            _driftIdle = 0;
        }
        else
        {
            _driftIdle += dt;
            if (_driftIdle > 0.7f && DriftPending > 0)
            {
                DriftBanked += DriftPending;
                DriftPending = 0;
                DriftMult = 1;
                _driftCombo = 0;
            }
        }

        // ---------- TEPLOTA, PALIVO, STRES, OTÁČKY ----------
        float kmh = Kmh;
        Gear = kmh < _gearShiftKmh[0] ? 1 : kmh < _gearShiftKmh[1] ? 2 :
                kmh < _gearShiftKmh[2] ? 3 : kmh < _gearShiftKmh[3] ? 4 :
                kmh < _gearShiftKmh[4] ? 5 : 6;
        bool stationary = Mathf.Abs(Speed) < 1f;
        Temp = Mathf.Clamp(Temp + ((stationary ? 0.03f : -0.012f) + Mathf.Abs(AccLong) * 0.0006f) * dt, 0, 1);
        Fuel = Mathf.Clamp(Fuel - (0.0002f + 0.0009f * Throttle) * dt, 0, 1);
        Stress = Mathf.Clamp(Stress + (Mathf.Abs(Speed) > 30 ? 0.008f : -0.004f) * dt, 0, 1);
        Rpm = Engine.Idle + (Engine.Range - Engine.Idle) *
              Mathf.Clamp(Mathf.Abs(Speed) / Engine.GearVmax[Gear], 0, 1) * 0.9f + Throttle * 250f;
        Braking = BrakeInput > 0.01f;

        // ---------- TRANSFORMÁCIA ----------
        Position = new Vector3(X, Y, Z);
        Rotation = new Vector3(0, Heading, 0);
        _visual.Rotation = new Vector3(Pitch, 0, Roll);

        // kolesá
        _wheelSpin += Speed * dt / 0.34f;
        float wheelSteer = Steer * 0.49f; // vizuálny uhol (~28°), ako syncMesh
        for (int i = 0; i < 4; i++)
        {
            _wheels[i].Rotation = new Vector3(_wheelSpin, i < 2 ? wheelSteer : 0, 0);
        }
        if (_brakeMat != null)
            _brakeMat.EmissionEnergyMultiplier = Braking || Handbrake ? 2.6f : 0.35f;
    }

    // indexy: 0 = pravý predný, 1 = ľavý predný, 2 = pravý zadný, 3 = ľavý zadný
    // (rgt = (cos h, −sin h) mieri v tomto svete doľava)
    private static readonly float[] WheelOx = { -0.82f, 0.82f, -0.82f, 0.82f };
    private static readonly float[] WheelOz = { 1.30f, 1.30f, -1.30f, -1.30f };
    private readonly float[] _gy = new float[4];

    private void SampleGroundAndSuspension(float dt, float bump)
    {
        if (_heights == null) { Y = Mathf.Lerp(Y, 0.5f, 1 - Mathf.Exp(-10 * dt)); return; }
        float fwdX = Mathf.Sin(Heading), fwdZ = Mathf.Cos(Heading);
        float rgtX = Mathf.Cos(Heading), rgtZ = -Mathf.Sin(Heading);
        float s = 0, lat = 0;
        if (_route != null)
        {
            Vector2 p = new(X, Z);
            s = _route.NearestS(p);
            lat = _route.LateralAt(s, p);
        }
        for (int i = 0; i < 4; i++)
            _gy[i] = GroundY(X + fwdX * WheelOz[i] + rgtX * WheelOx[i], Z + fwdZ * WheelOz[i] + rgtZ * WheelOx[i], s, lat);

        // karoséria = priemer kolies (web: v.y = terrainY)
        float avg = (_gy[0] + _gy[1] + _gy[2] + _gy[3]) * 0.25f;
        float d = (avg - Y) * Mathf.Min(1, dt * 10);
        d = Mathf.Clamp(d, -12 * dt, 12 * dt);
        Y += d;

        // 4-bodové odpruženie: prenos záťaže -> pitch/squat/roll
        float omega = Mathf.Tau * SusHz;
        float damp = 2 * SusDamping * omega;
        float frontT = -AccLong * SusLongTransfer;  // brzdenie -> predok dolu
        float rearT = AccLong * SusLongTransfer;    // akcelerácia -> zadok dolu
        float leftT = -AccLat * SusLatTransfer;     // ľavá zákruta -> pravý bok dolu
        float rightT = AccLat * SusLatTransfer;
        int ssteps = Math.Max(1, Mathf.CeilToInt(dt / 0.02f));
        float ssh = dt / ssteps;
        for (int k = 0; k < ssteps; k++)
        {
            for (int i = 0; i < 4; i++)
            {
                // i 0,2 = pravý bok, i 1,3 = ľavý bok
                float target = (i < 2 ? frontT : rearT) + ((i == 0 || i == 2) ? rightT : leftT);
                if (bump != 0 && k == 0) SusV[i] += bump;
                float acc = (target - Sus[i]) * omega * omega - SusV[i] * damp;
                SusV[i] += acc * ssh;
                Sus[i] += SusV[i] * ssh;
                if (Sus[i] > SusTravel) { Sus[i] = SusTravel; if (SusV[i] > 0) SusV[i] = 0; }
                else if (Sus[i] < -SusTravel) { Sus[i] = -SusTravel; if (SusV[i] < 0) SusV[i] = 0; }
            }
        }
        float frontC = (Sus[0] + Sus[1]) * 0.5f;
        float rearC = (Sus[2] + Sus[3]) * 0.5f;
        float leftC = (Sus[1] + Sus[3]) * 0.5f;
        float rightC = (Sus[0] + Sus[2]) * 0.5f;
        float pitchT = Clampf((frontC - rearC) * PitchGain, -PitchMax, PitchMax);
        float rollT = Clampf((rightC - leftC) * RollGain, -RollMax, RollMax);

        // sklon terénu (vizuál): predok vyššie = nos hore, ľavý bok vyššie = roll vľavo
        float frontY = (_gy[0] + _gy[1]) * 0.5f;
        float rearY = (_gy[2] + _gy[3]) * 0.5f;
        float leftY = (_gy[1] + _gy[3]) * 0.5f;
        float rightY = (_gy[0] + _gy[2]) * 0.5f;
        float slopePitch = Mathf.Atan2(rearY - frontY, 2.6f);
        float slopeRoll = Mathf.Atan2(leftY - rightY, 1.64f);

        Pitch = Mathf.Lerp(Pitch, Clampf(slopePitch + pitchT, -0.35f, 0.35f), Mathf.Min(1, 18 * dt));
        Roll = Mathf.Lerp(Roll, Clampf(slopeRoll + rollT, -0.35f, 0.35f), Mathf.Min(1, 18 * dt));

        // záťažové zrýchlenia vyhladené (web: accLong/accLat)
        // (volajúci ich dopĺňa z poslednej integrácie)
        if (!float.IsFinite(Y) || !float.IsFinite(Pitch) || !float.IsFinite(Roll))
        {
            GD.PrintErr($"[fyzika] neplatný stav: Y={Y} X={X} Z={Z}");
            for (int i = 0; i < 4; i++) { Sus[i] = 0; SusV[i] = 0; }
            Y = _heights.GetHeight(X, Z);
            Pitch = Roll = 0;
        }
    }

    private void StepNoclip(float dt)
    {
        float spd = 14 * (Input.IsPhysicalKeyPressed(Key.E) ? 3 : 1) * dt;
        float vsp = 12 * (Input.IsPhysicalKeyPressed(Key.E) ? 3 : 1) * dt;
        float fx = Mathf.Sin(Heading), fz = Mathf.Cos(Heading);
        float rx = -fz, rz = fx;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsPhysicalKeyPressed(Key.Up)) { X += fx * spd; Z += fz * spd; }
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsPhysicalKeyPressed(Key.Down)) { X -= fx * spd; Z -= fz * spd; }
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsPhysicalKeyPressed(Key.Right)) { X += rx * spd; Z += rz * spd; }
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsPhysicalKeyPressed(Key.Left)) { X -= rx * spd; Z -= rz * spd; }
        if (Input.IsPhysicalKeyPressed(Key.Space)) Y += vsp;
        if (Input.IsPhysicalKeyPressed(Key.Shift)) Y -= vsp;
        Y = Mathf.Clamp(Y, -25, 400);
        X = Mathf.Clamp(X, HeightsBounds.X, HeightsBounds.Z);
        Z = Mathf.Clamp(Z, HeightsBounds.Y, HeightsBounds.W);
        Speed = 0;
        Position = new Vector3(X, Y, Z);
        Rotation = new Vector3(0, Heading, 0);
    }

    // ---------- AKCIE ----------
    public void Horn()
    {
        Stress = Mathf.Max(0, Stress - 0.35f);
    }

    public void SetEngine(GameConfig.EngineSpec spec)
    {
        if (spec == null) return;
        Engine = spec;
        Gear = 1;
        Speed = 0;
        LatV = 0;
        YawRate = 0;
        Rpm = spec.Idle;
    }

    public void SetPaint(Color color)
    {
        if (_paintMat != null) _paintMat.AlbedoColor = color;
    }

    public void ToggleTurbo() => TurboOn = !TurboOn;

    public void Repair()
    {
        Speed = 0; LatV = 0; YawRate = 0; Temp = 0.2f; Stress = 0; Fuel = 1f;
        DriftPending = 0; DriftMult = 1; _driftCombo = 0;
    }

    public void ResetTo(float x, float z, float y, float heading)
    {
        X = x; Z = z; Y = y; Heading = heading;
        Speed = 0; LatV = 0; Steer = 0; YawRate = 0; Gear = 1;
        Position = new Vector3(X, Y, Z);
        Rotation = new Vector3(0, Heading, 0);
    }

    public void SetWheelVisuals(bool visible)
    {
        foreach (var w in _wheels) if (w != null) w.Visible = visible;
    }
}
