using System;
using Godot;

namespace Kruhac;

/// <summary>
/// Peší režim prvej osoby: vystúpenie z auta (Enter), chôdza/beh/skok,
/// myšou pohľad, kolízie s budovami a autom. Port src/game/onfoot.js
/// (bez animovaného tela — kamera je v hlave, ako vo web verzii).
/// </summary>
public partial class OnFoot : Node
{
    public const float EnterRadius = 3.8f;
    private const float FootRadius = 0.34f;
    private const float WalkSpeed = 4.5f;
    private const float RunSpeed = 7.4f;
    private const float BackSpeed = 2.9f;
    private const float JumpSpeed = 5.2f;
    private const float Gravity = 18f;
    private const float EyeH = 1.62f;
    private const float PitchMax = 1.05f;

    public bool Active;
    public bool CameraActive => Active;

    private PlayerVehicle _car;
    private HeightField _hf;
    private RoutePath _route;
    private Camera3D _cam;
    private PedestrianSystem _peds;
    private WeaponSystem _weapons;
    private BuildingGrid _grid;
    private Hud _hud;
    private Func<float> _sens = () => 1f;

    private Vector3 _pos;
    private float _yaw, _pitch, _vy, _bob;
    private bool _grounded = true;
    private bool _nearShown;

    public void Init(PlayerVehicle car, HeightField hf, RoutePath route, Camera3D cam,
                     PedestrianSystem peds, WeaponSystem weapons, Hud hud, Func<float> sens)
    {
        _car = car; _hf = hf; _route = route; _cam = cam;
        _peds = peds; _weapons = weapons; _hud = hud;
        _grid = car?.Grid;
        if (sens != null) _sens = sens;
        _pos = new Vector3(car.X, car.Y + 0.5f, car.Z);
        _yaw = car.Heading;
    }

    public void Toggle()
    {
        if (Active) EnterCar();
        else ExitCar();
    }

    public void ExitCar()
    {
        if (Active || _car == null) return;
        if (_car.Kmh > 30)
        {
            _hud?.Toast("Zastav pred vystúpením (menej ako 30 km/h)");
            return;
        }
        float h = _car.Heading;
        Vector2 right = new(Mathf.Cos(h), -Mathf.Sin(h));
        float x = _car.X + right.X * 2.2f;
        float z = _car.Z + right.Y * 2.2f;
        _pos = new Vector3(x, GroundAt(x, z), z);
        _yaw = h;
        _pitch = -0.07f;
        _vy = 0;
        _grounded = true;
        Active = true;
        _car.ControlsEnabled = false;
        _car.Speed = 0;
        _car.LatV = 0;
        _peds?.SetActive(true);
        _weapons?.SetEnabled(true);
        Input.MouseMode = Input.MouseModeEnum.Captured;
        _hud?.Toast("PEŠO · WASD chôdza · SHIFT beh · SPACE skok · ENTER naspäť do auta", 4f);
    }

    public void EnterCar()
    {
        if (!Active || _car == null) return;
        Vector2 p = new(_pos.X, _pos.Z);
        Vector2 c = new(_car.X, _car.Z);
        if (p.DistanceTo(c) > EnterRadius)
        {
            _hud?.Toast($"Auto je ďaleko ({p.DistanceTo(c):F0} m) — vráť sa k nemu");
            return;
        }
        Active = false;
        _car.ControlsEnabled = true;
        _peds?.SetActive(false);
        _weapons?.SetEnabled(false);
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _hud?.SetCrosshair(false);
        _hud?.Toast("Späť v aute");
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Active || Input.MouseMode != Input.MouseModeEnum.Captured) return;
        if (@event is InputEventMouseMotion mm)
        {
            float s = 0.0022f * _sens();
            _yaw -= mm.Relative.X * s;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * s, -PitchMax, PitchMax);
        }
    }

    public void Update(float dt)
    {
        if (!Active || _car == null) return;

        float f = (Input.IsPhysicalKeyPressed(Key.W) || Input.IsPhysicalKeyPressed(Key.Up) ? 1 : 0)
                - (Input.IsPhysicalKeyPressed(Key.S) || Input.IsPhysicalKeyPressed(Key.Down) ? 1 : 0);
        float r = (Input.IsPhysicalKeyPressed(Key.D) || Input.IsPhysicalKeyPressed(Key.Right) ? 1 : 0)
                - (Input.IsPhysicalKeyPressed(Key.A) || Input.IsPhysicalKeyPressed(Key.Left) ? 1 : 0);
        bool run = Input.IsPhysicalKeyPressed(Key.Shift);
        bool jump = Input.IsPhysicalKeyPressed(Key.Space);

        // Konvencia webovej verzie (src/game/onfoot.js): foot.yaw = car.h,
        // pohyb je (sin yaw, cos yaw) a kamera sa otáča o +PI (Godot/three
        // kamera mieri na −Z). Predtým chýbalo +PI a WASD išlo opačne.
        Vector3 fwd = new(Mathf.Sin(_yaw), 0, Mathf.Cos(_yaw));
        Vector3 right = new(-Mathf.Cos(_yaw), 0, Mathf.Sin(_yaw));
        Vector3 move = fwd * f + right * r;
        if (move.LengthSquared() > 1)
            move = move.Normalized();
        float speed = f < 0 ? BackSpeed : (run ? RunSpeed : WalkSpeed);
        _pos += move * speed * dt;

        // kolízie s budovami
        Vector2 p2 = new(_pos.X, _pos.Z);
        if (_grid != null)
        {
            float pen = _grid.Resolve(ref p2, FootRadius, _pos.Y - 0.1f, _pos.Y + 1.7f);
            if (pen > 0) { _pos.X = p2.X; _pos.Z = p2.Y; }
        }
        PushCarOut();

        var b = _hf.Bounds;
        _pos.X = Mathf.Clamp(_pos.X, b.X + 5, b.Z - 5);
        _pos.Z = Mathf.Clamp(_pos.Z, b.Y + 5, b.W - 5);

        // výška / skok
        float ground = GroundAt(_pos.X, _pos.Z);
        if (_pos.Y <= ground + 0.02f)
        {
            _pos.Y = ground;
            _vy = 0;
            _grounded = true;
            if (jump) { _vy = JumpSpeed; _grounded = false; }
        }
        else
        {
            _vy -= Gravity * dt;
            _pos.Y += _vy * dt;
            if (_pos.Y <= ground) { _pos.Y = ground; _vy = 0; _grounded = true; }
        }

        if (move.LengthSquared() > 0.01f && _grounded) _bob += dt * speed * 1.7f;
        float bobY = Mathf.Sin(_bob) * 0.03f;

        _cam.Position = new Vector3(_pos.X, _pos.Y + EyeH + bobY, _pos.Z);
        _cam.Rotation = new Vector3(_pitch + _weapons.Recoil * 0.7f, _yaw + Mathf.Pi, 0);

        _weapons?.Update(dt, true);

        float dist = new Vector2(_pos.X, _pos.Z).DistanceTo(new Vector2(_car.X, _car.Z));
        if (dist < EnterRadius && !_nearShown)
        {
            _nearShown = true;
            _hud?.Toast("[ENTER] nasadnúť do auta", 1.8f);
        }
        else if (dist > EnterRadius + 2) _nearShown = false;
    }

    /// <summary>Výška terénu/vozovky vrátane mostovej rampy (ako pri aute).</summary>
    private float GroundAt(float x, float z)
    {
        if (_route == null) return _hf.GetHeight(x, z);
        Vector2 p = new(x, z);
        float s = _route.NearestS(p);
        float lat = _route.LateralAt(s, p);
        return _hf.WheelGroundY(x, z, s, lat);
    }

    private void PushCarOut()
    {
        if (_car == null) return;
        Vector2 d = new(_pos.X - _car.X, _pos.Z - _car.Z);
        float ca = Mathf.Cos(_car.Heading), sa = Mathf.Sin(_car.Heading);
        // inverzná rotácia auta: lokálne x = doľava (+X pri h=0), z = dopredu (+Z)
        float lx = d.X * ca - d.Y * sa;
        float lz = d.X * sa + d.Y * ca;
        float ex = 0.92f + FootRadius, ez = 2.1f + FootRadius;
        if (Mathf.Abs(lx) >= ex || Mathf.Abs(lz) >= ez) return;
        if (_pos.Y > _car.Y + 2.0f) return;
        float penX = ex - Mathf.Abs(lx), penZ = ez - Mathf.Abs(lz);
        float px = 0, pz = 0;
        if (penX < penZ) px = Mathf.Sign(lx) * penX; else pz = Mathf.Sign(lz) * penZ;
        _pos.X += px * ca + pz * sa;
        _pos.Z += -px * sa + pz * ca;
    }
}
