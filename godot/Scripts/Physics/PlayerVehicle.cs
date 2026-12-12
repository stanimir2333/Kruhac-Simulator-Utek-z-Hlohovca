using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Hráčove auto: arkádová fyzika s 4-bodovým odpružením, bicyklovým modelom
/// zatáčania, šmykom, prevodovkou, prehrievaním, turbom, ručnou brzdou,
/// drift bodovaním a OBB kolíziami s budovami.
/// Port src/physics/vehicle.js.
/// </summary>
public partial class PlayerVehicle : Node3D
{
    // stav vozidla
    public float Speed;        // m/s vpred
    public float LatV;         // bočná zložka
    public float Heading;
    public float Steer;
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

    // kolízna mriežka budov (zdieľaná s peším režimom)
    private BuildingGrid _grid;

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

    // ---------- vzhľad auta ----------
    private void BuildVisual()
    {
        _visual = new Node3D { Name = "Karoséria" };
        AddChild(_visual);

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

        Box(new Vector3(1.8f, 0.42f, 4.3f), new Vector3(0, 0.52f, 0), paint);
        Box(new Vector3(1.72f, 0.30f, 1.2f), new Vector3(0, 0.78f, 1.25f), paint);   // kapota
        Box(new Vector3(1.52f, 0.46f, 1.9f), new Vector3(0, 0.98f, -0.15f), glass);  // kabína
        Box(new Vector3(1.62f, 0.16f, 2.1f), new Vector3(0, 1.23f, -0.2f), paint);   // strecha
        Box(new Vector3(1.8f, 0.32f, 0.7f), new Vector3(0, 0.62f, -1.95f), paint);   // zadok
        Box(new Vector3(1.5f, 0.08f, 0.34f), new Vector3(0, 1.06f, -1.95f), dark);   // spojler
        Box(new Vector3(0.5f, 0.20f, 0.12f), new Vector3(-0.62f, 0.68f, 2.16f), headMat);
        Box(new Vector3(0.5f, 0.20f, 0.12f), new Vector3(0.62f, 0.68f, 2.16f), headMat);
        Box(new Vector3(0.45f, 0.18f, 0.10f), new Vector3(-0.62f, 0.68f, -2.16f), _brakeMat);
        Box(new Vector3(0.45f, 0.18f, 0.10f), new Vector3(0.62f, 0.68f, -2.16f), _brakeMat);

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
            _visual.AddChild(w);
            _wheels[i] = w;
        }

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
        _visual.AddChild(_headL);
        _visual.AddChild(_headR);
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
        _visual.AddChild(mi);
    }

    // ---------- kolízie ----------
    public BuildingGrid Grid => _grid;
    public void SetColliders(List<BuildingCollider> colliders) => _grid = new BuildingGrid(colliders);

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

    // ---------- fyzika ----------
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
                GD.Print($"[dbg] t speed={Speed:F2} m/s ({Kmh:F0} km/h) gear={Gear} thr={Throttle} dt={dt:F4} y={Y:F1}");
            }
        }

        Throttle = DebugDrive ? DebugThrottle : ((Input.IsPhysicalKeyPressed(Key.W) || Input.IsPhysicalKeyPressed(Key.Up)) ? 1f : 0f);
        BrakeInput = DebugDrive ? 0f : ((Input.IsPhysicalKeyPressed(Key.S) || Input.IsPhysicalKeyPressed(Key.Down)) ? 1f : 0f);
        float steerIn = DebugDrive ? DebugSteer
                      : ((Input.IsPhysicalKeyPressed(Key.D) || Input.IsPhysicalKeyPressed(Key.Right)) ? 1f : 0f)
                      - ((Input.IsPhysicalKeyPressed(Key.A) || Input.IsPhysicalKeyPressed(Key.Left)) ? 1f : 0f);
        SteerInput = steerIn;
        Handbrake = !DebugDrive && Input.IsPhysicalKeyPressed(Key.Space);
        if (Noclip) { StepNoclip(dt); return; }

        // riadenie: uhol klesá s rýchlosťou, vracanie je rýchlejšie
        float maxSteer = Mathf.Lerp(0.62f, 0.10f, Mathf.Clamp(Mathf.Abs(Speed) / 35f, 0, 1));
        float target = steerIn * maxSteer;
        if (Mathf.Abs(steerIn) > 0.01f) Steer = Mathf.Lerp(Steer, target, 1 - Mathf.Exp(-9 * dt));
        else
        {
            float rate = Mathf.Min(6.5f + Mathf.Abs(Speed) * 0.10f, 5f + 6.5f);
            Steer = Mathf.MoveToward(Steer, 0, rate * dt);
        }

        // prevody
        float kmh = Kmh;
        int[] shift = { 30, 60, 95, 135, 185 };
        while (Gear < 6 && kmh > shift[Gear - 1]) Gear++;
        while (Gear > 1 && kmh < shift[Gear - 2] - 8) Gear--;

        // motor
        float vmax = TurboOn ? Engine.TurboVmax : Engine.Vmax;
        float overheat = Temp > 0.92f ? Mathf.Lerp(1f, 0.55f, (Temp - 0.92f) / 0.08f) : 1f;
        if (Fuel <= 0) vmax = Mathf.Min(vmax, 50f / GameConfig.KmhPerMps);
        float drive = Engine.GearAcc[Gear] * Throttle * Mathf.Max(0.12f, 1 - Mathf.Abs(Speed) / Engine.GearVmax[Gear]) * overheat;
        if (TurboOn) drive *= 1.35f;
        if (Speed >= 0)
        {
            Speed += drive * dt;
            if (Speed > vmax) Speed = Mathf.MoveToward(Speed, vmax, 14 * dt);
        }
        else Speed += drive * dt;

        Braking = BrakeInput > 0.01f;
        if (Braking)
        {
            if (Speed > 0.4f) Speed = Mathf.Max(0, Speed - 15.5f * BrakeInput * dt);
            else Speed = Mathf.Max(GameConfig.MinReverseSpeed, Speed - 3.4f * BrakeInput * dt);
        }
        // odpor + motorová brzda
        if (Throttle < 0.01f && !Braking)
            Speed = Mathf.MoveToward(Speed, 0, (1.1f + 0.00012f * Speed * Speed * 1000f) * dt);
        Speed -= 0.006f * Speed * dt;
        if (Handbrake) Speed = Mathf.MoveToward(Speed, 0, 4.2f * dt);

        // zatáčanie + šmyk
        float grip = Handbrake ? 0.42f : 1f;
        float yawRate = Speed * Mathf.Tan(Steer) / 2.55f * Mathf.Lerp(0.55f, 1f, grip);
        Heading += yawRate * dt;
        float slipForce = -yawRate * Speed * 0.115f + Steer * Speed * 0.055f;
        LatV += slipForce * dt;
        LatV *= Mathf.Exp(-(Handbrake ? 1.5f : 4.6f) * dt);
        LatV = Mathf.Clamp(LatV, -14, 14);

        // pohyb
        float fwdX = Mathf.Sin(Heading), fwdZ = Mathf.Cos(Heading);
        float rgtX = Mathf.Cos(Heading), rgtZ = -Mathf.Sin(Heading);
        X += (fwdX * Speed + rgtX * LatV) * dt;
        Z += (fwdZ * Speed + rgtZ * LatV) * dt;

        // výška + odpruženie zo 4 kolies
        SampleSuspension(dt);

        ResolveBuildingCollisions();

        // medze sveta
        var b = HeightsBounds;
        X = Mathf.Clamp(X, b.X + 20, b.Z - 20);
        Z = Mathf.Clamp(Z, b.Y + 20, b.W - 20);

        // drift body
        float slip = Mathf.Atan2(Mathf.Abs(LatV), Mathf.Max(1f, Mathf.Abs(Speed)));
        Drifting = Mathf.Abs(Speed) > GameConfig.DriftMinSpeed && Mathf.Abs(Steer) > GameConfig.DriftMinSteer && slip > GameConfig.DriftMinSlip;
        if (Drifting)
        {
            _driftCombo += dt;
            DriftMult = Mathf.Min(5f, 1f + Mathf.Floor(_driftCombo / 2f) * 0.5f);
            DriftPending += Mathf.Abs(Speed) * slip * 14f * DriftMult * dt;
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

        // teplota, palivo, stres, otáčky
        bool stationary = Mathf.Abs(Speed) < 1f;
        float heat = Throttle > 0.1f ? 0.0006f * Mathf.Abs(Speed) : (stationary ? 0.03f : -0.012f);
        Temp = Mathf.Clamp(Temp + heat * dt, 0, 1);
        Fuel = Mathf.Clamp(Fuel - (0.0002f + 0.0009f * Throttle) * dt, 0, 1);
        Stress = Mathf.Clamp(Stress + (Mathf.Abs(Speed) > 30 ? 0.008f : -0.004f) * dt, 0, 1);
        Rpm = Engine.Idle + (Engine.Range - Engine.Idle) *
              Mathf.Clamp(Mathf.Abs(Speed) / Engine.GearVmax[Gear], 0, 1) * 0.9f + Throttle * 250f;

        // transformácia
        Position = new Vector3(X, Y, Z);
        Rotation = new Vector3(0, Heading, 0);
        _visual.Rotation = new Vector3(Pitch, 0, Roll);

        // kolesá
        _wheelSpin += Speed * dt / 0.34f;
        for (int i = 0; i < 4; i++)
        {
            _wheels[i].Rotation = new Vector3(_wheelSpin, i < 2 ? Steer : 0, 0);
        }
        if (_brakeMat != null)
            _brakeMat.EmissionEnergyMultiplier = Braking || Handbrake ? 2.6f : 0.35f;
    }

    private HeightField _heights;
    public Vector4 HeightsBounds = new(-1000, -1000, 1000, 1000);

    public void BindWorld(HeightField hf) { _heights = hf; HeightsBounds = hf.Bounds; }

    private void SampleSuspension(float dt)
    {
        if (_heights == null) { Y = Mathf.Lerp(Y, 0.5f, 1 - Mathf.Exp(-10 * dt)); return; }
        float fwdX = Mathf.Sin(Heading), fwdZ = Mathf.Cos(Heading);
        float rgtX = Mathf.Cos(Heading), rgtZ = -Mathf.Sin(Heading);
        float[] ox = { -0.82f, 0.82f, -0.82f, 0.82f };
        float[] oz = { 1.30f, 1.30f, -1.30f, -1.30f };
        float sum = 0;
        float front = 0, rear = 0, left = 0, right = 0;
        for (int i = 0; i < 4; i++)
        {
            float wx = X + fwdX * oz[i] + rgtX * ox[i];
            float wz = Z + fwdZ * oz[i] + rgtZ * ox[i];
            float gy = _heights.GetHeight(wx, wz);
            float target = gy - Y;
            // kriticky tlmená pružina (semi-implicitný Euler, stabilná pri 60 Hz)
            float acc = (target - Sus[i]) * 55f - SusV[i] * 11f;
            SusV[i] = Mathf.Clamp(SusV[i] + acc * dt, -8f, 8f);
            Sus[i] = Mathf.Clamp(Sus[i] + SusV[i] * dt, -0.35f, 0.35f);
            float wheelY = gy + Sus[i];
            sum += wheelY;
            if (i < 2) front += wheelY; else rear += wheelY;
            if (i % 2 == 0) left += wheelY; else right += wheelY;
        }
        float avg = sum / 4f;
        Y = Mathf.Lerp(Y, avg + 0.45f, 1 - Mathf.Exp(-12 * dt));
        float targetPitch = Mathf.Atan2((front / 2) - (rear / 2), 2.6f);
        float targetRoll = Mathf.Atan2((left / 2) - (right / 2), 1.64f);
        Pitch = Mathf.Lerp(Pitch, Mathf.Clamp(targetPitch, -0.12f, 0.12f), 1 - Mathf.Exp(-8 * dt));
        Roll = Mathf.Lerp(Roll, Mathf.Clamp(targetRoll, -0.13f, 0.13f), 1 - Mathf.Exp(-8 * dt));
        if (!float.IsFinite(Y) || !float.IsFinite(Pitch) || !float.IsFinite(Roll))
        {
            GD.PrintErr($"[fyzika] neplatný stav: Y={Y} avg={avg} sum={sum} sus0={Sus[0]} susV0={SusV[0]} X={X} Z={Z}");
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

    // ---------- akcie ----------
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
        Rpm = spec.Idle;
    }

    public void SetPaint(Color color)
    {
        if (_paintMat != null) _paintMat.AlbedoColor = color;
    }

    public void ToggleTurbo() => TurboOn = !TurboOn;

    public void Repair()
    {
        Speed = 0; LatV = 0; Temp = 0.2f; Stress = 0; Fuel = 1f;
        DriftPending = 0; DriftMult = 1; _driftCombo = 0;
    }

    public void ResetTo(float x, float z, float y, float heading)
    {
        X = x; Z = z; Y = y; Heading = heading;
        Speed = 0; LatV = 0; Steer = 0; Gear = 1;
        Position = new Vector3(X, Y, Z);
        Rotation = new Vector3(0, Heading, 0);
    }

    public void SetWheelVisuals(bool visible)
    {
        foreach (var w in _wheels) if (w != null) w.Visible = visible;
    }
}
