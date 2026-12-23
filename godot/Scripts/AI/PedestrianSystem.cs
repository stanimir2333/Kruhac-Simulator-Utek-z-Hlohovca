using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Chodci v štýle GTA: animovaná postava z 12 častí (MultiMesh na časť tela),
/// hojdanie rúk a nôh synchronizované s rýchlosťou, mierne kolísanie tela.
/// Prebehnutie autom vyššou rýchlosťou = ragdoll let s rýchlosťou auta,
/// kotrmelce, tupý úder (procedurálne AudioStreamWav) a krvavá fľaká na ceste;
/// telo ~20 s leží ako mŕtvola, potom mizne. Pomalý kontakt telo len odstrčí.
/// Chodci nikdy neubĺžajú hráčovmu autu — žiadne poškodenie ani game over.
/// Hustota sa číta živo z GameConfig.PedDensity každý snímok, takže posúvač
/// v nastaveniach platí okamžite. Port src/ai/pedestrians.js (rozšírený).
/// </summary>
public partial class PedestrianSystem : Node3D
{
    private sealed class Ped
    {
        public int Road;
        public float T;
        public int Dir;
        public float Speed;
        public float Lat;
        public float Scale;
        public float Phase;
        public float Flee;
        public int State;      // 0 = chodec, 1 = letí (ragdoll), 2 = mŕtvola, 3 = mizne
        public float Timer;    // čas v aktuálnom stave (2 = zostávajúci čas mŕtvol)
        public Vector2 Pos;
        public float Heading;
        public float Y;
        public Vector3 Vel;        // rýchlosť letu po zásahu
        public Vector3 SpinAxis;   // os kotrmelca
        public float Spin, SpinRate;
        public readonly float[] Joint = new float[8]; // zamrznuté kĺby po zásahu
        public Color Jacket, PantsC, SkinC, HairC;
        public bool Hidden;
    }

    // indexy častí = indexy MultiMesh-ov
    private const int PTorso = 0, PHips = 1, PHead = 2, PHair = 3,
        PUArmL = 4, PUArmR = 5, PLArmL = 6, PLArmR = 7,
        PULegL = 8, PULegR = 9, PLLegL = 10, PLLegR = 11;
    private const int PartCount = 12;
    private const int BloodMax = 64;

    private const int MaxPeds = 192;   // kapacita inštancií (horná hranica hustoty)
    private const int BasePeds = 128;  // populácia pri hustote 1.0 (~2× pôvodných 64)
    private const float FleeRadius = 68f;
    private const float CorpseTime = 20f;  // ako dlho leží mŕtvola, kým nezmizne
    private const float KillSpeed = 5.0f;  // m/s (~18 km/h) — pod tým len odstrčenie
    private const int Rate = 22050;

    private static readonly Transform3D ZeroXf = new(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero);
    // kĺby v priestore tela (súhlasí s PedModel)
    private static readonly Vector3 ShoulderL = new(-PedModel.ShoulderX, PedModel.ShoulderY, 0);
    private static readonly Vector3 ShoulderR = new(PedModel.ShoulderX, PedModel.ShoulderY, 0);
    private static readonly Vector3 ElbowL = ShoulderL + new Vector3(-0.050f, -0.295f, 0.012f);
    private static readonly Vector3 ElbowR = ShoulderR + new Vector3(0.050f, -0.295f, 0.012f);
    private static readonly Vector3 HipL = new(-PedModel.HipX, PedModel.HipY, 0);
    private static readonly Vector3 HipR = new(PedModel.HipX, PedModel.HipY, 0);
    private static readonly Vector3 KneeL = new(-0.098f, PedModel.KneeY, 0);
    private static readonly Vector3 KneeR = new(0.098f, PedModel.KneeY, 0);

    // palety sú v sRGB priestore; do lineárneho ich prevádza L() nižšie
    private static Color L(float r, float g, float b) => new Color(r, g, b).SrgbToLinear();
    private static readonly Color[] Jackets =
    {
        L(0.72f, 0.20f, 0.18f), L(0.16f, 0.30f, 0.55f), L(0.20f, 0.45f, 0.25f),
        L(0.85f, 0.75f, 0.25f), L(0.55f, 0.30f, 0.55f), L(0.85f, 0.85f, 0.82f),
        L(0.25f, 0.25f, 0.28f), L(0.85f, 0.45f, 0.15f), L(0.60f, 0.68f, 0.70f),
        L(0.35f, 0.22f, 0.14f),
    };
    private static readonly Color[] PantsCols =
    {
        L(0.22f, 0.28f, 0.40f), L(0.15f, 0.17f, 0.21f), L(0.35f, 0.30f, 0.24f),
        L(0.48f, 0.44f, 0.38f), L(0.10f, 0.10f, 0.12f), L(0.55f, 0.52f, 0.46f),
    };
    private static readonly Color[] SkinTones =
    {
        L(0.85f, 0.66f, 0.50f), L(0.78f, 0.58f, 0.42f), L(0.60f, 0.42f, 0.30f),
        L(0.42f, 0.29f, 0.20f),
    };
    private static readonly Color[] HairCols =
    {
        L(0.09f, 0.06f, 0.045f), L(0.22f, 0.13f, 0.07f), L(0.42f, 0.28f, 0.13f),
        L(0.66f, 0.52f, 0.28f), L(0.72f, 0.70f, 0.66f),
    };

    private readonly List<Ped> _peds = new();
    private readonly RandomNumberGenerator _rng = new() { Seed = 424242 };
    private List<RoadLine> _roads = new();
    private HeightField _hf;
    private readonly MultiMesh[] _mm = new MultiMesh[PartCount];
    private MultiMesh _mmBlood;
    private int _bloodNext;
    private int _frame;
    private AudioStreamPlayer3D _thud;
    private readonly List<AudioStreamWav> _thuds = new();
    private PlayerVehicle _player;
    public bool Active;

    /// <summary>Hráčovo auto — nájde sa v rodičovi (Main), PedestrianSystem ho
    /// neprijíma v Init, aby sa nemusel meniť podpis volania v Main.</summary>
    private PlayerVehicle PlayerCar
    {
        get
        {
            if (_player != null) return _player;
            if (GetParent() is Node p)
                foreach (Node c in p.GetChildren())
                    if (c is PlayerVehicle v) { _player = v; break; }
            return _player;
        }
    }

    public void Init(HeightField hf, OsmMap map, Node3D parent)
    {
        _hf = hf;
        foreach (var r in map.Roads)
            if (r.Points.Count >= 2 && r.Width >= 3.0f) _roads.Add(r);
        if (_roads.Count == 0) return;

        BuildPedMeshes();
        BuildBloodMesh();
        BuildThudSounds();

        for (int i = 0; i < MaxPeds; i++)
        {
            var p = new Ped();
            Respawn(p);
            WriteColors(i, p);
            _peds.Add(p);
        }
        // MultiMesh inštancie štartujú ako identita v bode 0 — skry všetky,
        // WritePed ich zapne podľa skutočnej pozície
        for (int i = 0; i < MaxPeds; i++) HideInstance(i);
        for (int i = 0; i < BloodMax; i++) _mmBlood.SetInstanceTransform(i, ZeroXf);
    }

    private void Respawn(Ped p)
    {
        p.Road = _rng.RandiRange(0, _roads.Count - 1);
        var pts = _roads[p.Road].Points;
        p.T = _rng.RandfRange(0, pts.Count - 1.01f);
        p.Dir = _rng.Randf() < 0.5f ? 1 : -1;
        p.Speed = _rng.RandfRange(1.1f, 1.8f);
        p.Lat = (_rng.Randf() < 0.5f ? -1 : 1) * (_roads[p.Road].Width + 2.2f + _rng.Randf() * 1.5f);
        p.Scale = _rng.RandfRange(0.92f, 1.08f);
        p.Phase = _rng.Randf() * Mathf.Tau;
        p.Flee = 0;
        p.State = 0;
        p.Timer = 0;
        p.Vel = Vector3.Zero;
        p.Hidden = false;
        p.Jacket = Jackets[_rng.RandiRange(0, Jackets.Length - 1)];
        p.PantsC = PantsCols[_rng.RandiRange(0, PantsCols.Length - 1)];
        p.SkinC = SkinTones[_rng.RandiRange(0, SkinTones.Length - 1)];
        p.HairC = HairCols[_rng.RandiRange(0, HairCols.Length - 1)];
    }

    public void SetActive(bool on)
    {
        Active = on;
        if (Visible != on) Visible = on;
    }

    /// <summary>Aktívna populácia — číta sa každý snímok, posúvač hustoty platí okamžite.</summary>
    private int ActiveCount()
        => Mathf.Clamp((int)(BasePeds * GameConfig.PedDensity), 12, MaxPeds);

    public void Update(float dt, Vector3 focus)
    {
        if (_mm[0] == null || !Active) return;
        int want = ActiveCount();
        Vector2 fp = new(focus.X, focus.Z);
        // vzdialenostné cullovanie: chodec ďalej ako doľah sa vôbec nekreslí ani
        // neanimuje (MultiMesh je celosvetový, bez toho by sa posielalo všetkých 192)
        float cullR = Mathf.Min(GameConfig.RenderDistance * 0.8f, 320f);
        float cull2 = cullR * cullR;
        _frame++;
        for (int i = 0; i < _peds.Count; i++)
        {
            var p = _peds[i];
            if (i >= want)
            {
                if (!p.Hidden) { HideInstance(i); p.Hidden = true; }
                continue;
            }
            float ddx = p.Pos.X - fp.X, ddz = p.Pos.Y - fp.Y;
            float d2 = ddx * ddx + ddz * ddz;
            if (d2 > cull2)
            {
                if (!p.Hidden) { HideInstance(i); p.Hidden = true; }
                continue;
            }
            p.Hidden = false;

            // LOD: chodec ďaleko od kamery sa animuje len každý 2.–3. snímok
            // (12 MultiMesh zápisov na chodca je najdrahšia časť Update)
            int step = d2 > 140f * 140f ? 3 : d2 > 60f * 60f ? 2 : 1;
            if (step > 1 && (_frame + i) % step != 0) continue;

            switch (p.State)
            {
                case 1: Ragdoll(p, dt); break;
                case 2: Corpse(p, dt); break;
                case 3: // miznutie do zeme
                    p.Timer -= dt;
                    p.Y -= 0.55f * dt;
                    if (p.Timer <= 0)
                    {
                        Respawn(p);
                        WriteColors(i, p);
                    }
                    break;
                default: Walk(p, dt, fp); break;
            }
            WritePed(i, p);
        }
    }

    // ---------- chôdza ----------
    private void Walk(Ped p, float dt, Vector2 fp)
    {
        var pts = _roads[p.Road].Points;
        float moveSpeed = p.Flee > 0 ? 4.2f : p.Speed;

        if (p.Flee > 0)
        {
            p.Flee -= dt;
            Vector2 away = (p.Pos - fp);
            if (away.LengthSquared() < 0.01f) away = Vector2.Right;
            p.Pos += away.Normalized() * (moveSpeed * dt);
            p.Heading = Mathf.Atan2(away.X, away.Y);
            if (p.Flee <= 0)
            {
                // vráť sa na najbližšiu cestu
                int best = p.Road;
                float bd = float.MaxValue;
                for (int r = 0; r < _roads.Count; r++)
                {
                    var q = _roads[r].Points;
                    for (int k = 0; k < q.Count; k += 6)
                    {
                        float d = q[k].DistanceSquaredTo(p.Pos);
                        if (d < bd) { bd = d; best = r; }
                    }
                }
                p.Road = best;
                p.T = 0;
                for (int k = 0; k < _roads[best].Points.Count; k++)
                    if (_roads[best].Points[k].DistanceSquaredTo(p.Pos) < bd) { bd = _roads[best].Points[k].DistanceSquaredTo(p.Pos); p.T = k; }
            }
        }
        else
        {
            if (fp.DistanceTo(p.Pos) < FleeRadius * 0.35f) p.Flee = Mathf.Max(p.Flee, 1.2f);
            p.T += p.Dir * p.Speed * dt / Mathf.Max(0.5f, pts[Mathf.Clamp((int)p.T, 0, pts.Count - 2)].DistanceTo(pts[Mathf.Clamp((int)p.T + 1, 0, pts.Count - 1)]));
            if (p.T <= 0.02f || p.T >= pts.Count - 1.02f)
            {
                p.Dir = -p.Dir;
                p.T = Mathf.Clamp(p.T, 0.02f, pts.Count - 1.02f);
            }
            int idx = Mathf.Clamp((int)p.T, 0, pts.Count - 2);
            Vector2 a = pts[idx].Lerp(pts[idx + 1], p.T - idx);
            Vector2 dir = (pts[idx + 1] - pts[idx]).Normalized() * p.Dir;
            Vector2 side = new(-dir.Y, dir.X);
            p.Pos = a + side * p.Lat;
            p.Heading = Mathf.Atan2(dir.X, dir.Y);
        }

        // fáza chôdze = frekvencia krokov podľa rýchlosti (krok ~0.75 m)
        p.Phase += dt * Mathf.Tau * moveSpeed / 0.75f;
        p.Y = _hf.GetHeight(p.Pos.X, p.Pos.Y);
        RunOverCheck(p);
    }

    // ---------- prebehnutie autom ----------
    private void RunOverCheck(Ped p)
    {
        var car = PlayerCar;
        if (car == null) return;
        float dx = p.Pos.X - car.X, dz = p.Pos.Y - car.Z;
        float sh = Mathf.Sin(car.Heading), ch = Mathf.Cos(car.Heading);
        float along = dx * sh + dz * ch;   // pozdĺžna os auta
        float across = dx * ch - dz * sh;  // priečna os
        if (Mathf.Abs(along) > 2.55f || Mathf.Abs(across) > 1.25f) return;
        float spd = Mathf.Abs(car.Speed);
        if (spd < 0.6f) return;

        if (spd < KillSpeed)
        {
            // pomalý kontakt: len odstrčenie bokom, žiadna ujma ani panika zo zásahu
            float nx = dx, nz = dz, len = Mathf.Sqrt(nx * nx + nz * nz);
            if (len < 0.01f) { nx = ch; nz = sh; len = 1f; }
            p.Pos += new Vector2(nx / len, nz / len) * 0.9f;
            p.Flee = Mathf.Max(p.Flee, 1.5f);
            return;
        }

        // GTA-style prebehnutie: telo letí s rýchlosťou auta + kop hore, kotúľa sa
        p.State = 1;
        p.Y = car.Y + 0.55f;
        Vector3 fwd = new(sh, 0, ch);
        Vector3 rgt = new(ch, 0, -sh);
        float kick = 2.0f + spd * 0.16f;
        p.Vel = fwd * (car.Speed * 0.9f)
              + rgt * _rng.RandfRange(-1.5f, 1.5f)
              + Vector3.Up * kick;
        p.SpinAxis = new Vector3(_rng.RandfRange(-1f, 1f), 0, _rng.RandfRange(-1f, 1f)).Normalized();
        p.Spin = 0;
        p.SpinRate = _rng.RandfRange(4f, 9f);
        for (int j = 0; j < p.Joint.Length; j++) p.Joint[j] = _rng.RandfRange(-1.3f, 1.3f);
        PlayThud(p.Pos, Mathf.Clamp(spd / 25f, 0.4f, 1f));
        Flee(p.Pos);
        // úmyselne sa hráčovi autu nič nestane — chodci neubĺžajú
    }

    private void Ragdoll(Ped p, float dt)
    {
        p.Vel.Y -= 20f * dt; // mierne zväčšená gravitácia = arkádový oblúk letu
        p.Pos += new Vector2(p.Vel.X, p.Vel.Z) * dt;
        p.Y += p.Vel.Y * dt;
        p.Spin += p.SpinRate * dt;
        float gy = _hf.GetHeight(p.Pos.X, p.Pos.Y);
        if (p.Y <= gy + 0.12f && p.Vel.Y < 0)
        {
            p.State = 2;
            p.Timer = CorpseTime;
            p.Y = gy + 0.10f;
            p.Heading = Mathf.Atan2(p.Vel.X, p.Vel.Z); // ležiace telo v smere letu
            p.Vel *= 0.25f;                            // ešte krátke došmyknutie
            AddBlood(p.Pos, gy);
            PlayThud(p.Pos, 0.3f);
        }
    }

    private void Corpse(Ped p, float dt)
    {
        p.Timer -= dt;
        Vector2 v = new(p.Vel.X, p.Vel.Z);
        if (v.LengthSquared() > 0.001f)
        {
            p.Pos += v * dt;
            p.Vel *= Mathf.Max(0f, 1f - 6f * dt);
        }
        if (p.Timer <= 0)
        {
            p.State = 3;
            p.Timer = 1.2f;
        }
    }

    // ---------- kreslenie častí ----------
    private void WritePed(int i, Ped p)
    {
        Transform3D root;
        if (p.State == 0)
        {
            float speed = p.Flee > 0 ? 4.2f : p.Speed;
            var basis = new Basis(Vector3.Up, p.Heading)
                      * new Basis(Vector3.Right, Mathf.Clamp(speed * 0.03f, 0f, 0.14f));
            root = new Transform3D(basis.Scaled(Vector3.One * p.Scale),
                new Vector3(p.Pos.X, p.Y + Mathf.Abs(Mathf.Sin(p.Phase)) * 0.045f, p.Pos.Y));
            float amp = 0.35f + 0.30f * Mathf.Clamp(speed / 4f, 0f, 1f);
            float s = Mathf.Sin(p.Phase);
            SetJoint(i, root, PUArmL, ShoulderL, -s * amp);
            SetJoint(i, root, PUArmR, ShoulderR, s * amp);
            SetJoint(i, root, PLArmL, ElbowL, -0.45f - Mathf.Max(0f, -s) * 0.5f);
            SetJoint(i, root, PLArmR, ElbowR, -0.45f - Mathf.Max(0f, s) * 0.5f);
            SetJoint(i, root, PULegL, HipL, s * amp);
            SetJoint(i, root, PULegR, HipR, -s * amp);
            SetJoint(i, root, PLLegL, KneeL, Mathf.Max(0f, Mathf.Sin(p.Phase + 2.3f)) * amp * 1.6f);
            SetJoint(i, root, PLLegR, KneeR, Mathf.Max(0f, Mathf.Sin(p.Phase + Mathf.Pi + 2.3f)) * amp * 1.6f);
        }
        else if (p.State == 1)
        {
            var basis = new Basis(p.SpinAxis, p.Spin).Scaled(Vector3.One * p.Scale);
            root = new Transform3D(basis, new Vector3(p.Pos.X, p.Y, p.Pos.Y));
            WriteFrozen(i, root, p);
        }
        else
        {
            // mŕtvola na chrbte, mierne pod resting uhlom, aby telo nelevitovalo
            var basis = (new Basis(Vector3.Up, p.Heading) * new Basis(Vector3.Right, -1.52f))
                .Scaled(Vector3.One * p.Scale);
            root = new Transform3D(basis, new Vector3(p.Pos.X, p.Y, p.Pos.Y));
            WriteFrozen(i, root, p);
        }
        _mm[PTorso].SetInstanceTransform(i, root);
        _mm[PHips].SetInstanceTransform(i, root);
        _mm[PHead].SetInstanceTransform(i, root);
        _mm[PHair].SetInstanceTransform(i, root);
    }

    private void WriteFrozen(int i, Transform3D root, Ped p)
    {
        SetJoint(i, root, PUArmL, ShoulderL, p.Joint[0]);
        SetJoint(i, root, PUArmR, ShoulderR, p.Joint[1]);
        SetJoint(i, root, PLArmL, ElbowL, p.Joint[2]);
        SetJoint(i, root, PLArmR, ElbowR, p.Joint[3]);
        SetJoint(i, root, PULegL, HipL, p.Joint[4]);
        SetJoint(i, root, PULegR, HipR, p.Joint[5]);
        SetJoint(i, root, PLLegL, KneeL, p.Joint[6]);
        SetJoint(i, root, PLLegR, KneeR, p.Joint[7]);
    }

    private void SetJoint(int i, Transform3D root, int part, Vector3 joint, float angle)
        => _mm[part].SetInstanceTransform(i, root * new Transform3D(new Basis(Vector3.Right, angle), joint));

    private void WriteColors(int i, Ped p)
    {
        _mm[PTorso].SetInstanceColor(i, p.Jacket);
        _mm[PUArmL].SetInstanceColor(i, p.Jacket);
        _mm[PUArmR].SetInstanceColor(i, p.Jacket);
        _mm[PHips].SetInstanceColor(i, p.PantsC);
        _mm[PULegL].SetInstanceColor(i, p.PantsC);
        _mm[PULegR].SetInstanceColor(i, p.PantsC);
        _mm[PLLegL].SetInstanceColor(i, p.PantsC);
        _mm[PLLegR].SetInstanceColor(i, p.PantsC);
        _mm[PHead].SetInstanceColor(i, p.SkinC);
        _mm[PLArmL].SetInstanceColor(i, p.SkinC);
        _mm[PLArmR].SetInstanceColor(i, p.SkinC);
        _mm[PHair].SetInstanceColor(i, p.HairC);
    }

    private void HideInstance(int i)
    {
        for (int part = 0; part < PartCount; part++)
            _mm[part].SetInstanceTransform(i, ZeroXf);
    }

    public void Flee(Vector2 origin)
    {
        foreach (var p in _peds)
            if (p.State == 0 && p.Pos.DistanceTo(origin) < FleeRadius) p.Flee = Mathf.Max(p.Flee, 5f);
    }

    /// <summary>Lúč proti telu chodca (len živých chodcov, nie mŕtvol). Vráti najbližší zásah.</summary>
    public bool Raycast(Vector3 origin, Vector3 dir, float range, out Vector3 hit, out int index)
    {
        hit = Vector3.Zero;
        index = -1;
        float best = range;
        for (int i = 0; i < _peds.Count; i++)
        {
            var p = _peds[i];
            if (p.State != 0) continue;
            float py = _hf.GetHeight(p.Pos.X, p.Pos.Y);
            Vector3 center = new(p.Pos.X, py + 0.95f, p.Pos.Y);
            float d = RaySphere(origin, dir, center, 0.45f);
            if (d >= 0 && d < best) { best = d; index = i; }
            // hlava
            Vector3 head = new(p.Pos.X, py + 1.62f, p.Pos.Y);
            d = RaySphere(origin, dir, head, 0.22f);
            if (d >= 0 && d < best) { best = d; index = i; }
        }
        if (index < 0) return false;
        hit = origin + dir * best;
        return true;
    }

    private static float RaySphere(Vector3 o, Vector3 d, Vector3 c, float r)
    {
        Vector3 oc = o - c;
        float b = oc.Dot(d);
        float cc = oc.Dot(oc) - r * r;
        float disc = b * b - cc;
        if (disc < 0) return -1;
        float t = -b - Mathf.Sqrt(disc);
        return t >= 0 ? t : -1;
    }

    /// <summary>Zásah zbraňou: malý ragdoll skok do vzduchu, bez krvi na ceste.</summary>
    public void Hit(int index)
    {
        if (index < 0 || index >= _peds.Count) return;
        var p = _peds[index];
        if (p.State != 0) return;
        p.State = 1;
        p.Y = _hf.GetHeight(p.Pos.X, p.Pos.Y) + 0.6f;
        p.Vel = new Vector3(_rng.RandfRange(-2f, 2f), 3.2f, _rng.RandfRange(-2f, 2f));
        p.SpinAxis = Vector3.Right;
        p.Spin = 0;
        p.SpinRate = _rng.RandfRange(-6f, 6f);
        for (int j = 0; j < p.Joint.Length; j++) p.Joint[j] = _rng.RandfRange(-1.3f, 1.3f);
        Flee(p.Pos);
    }

    // ---------- meshe, krv, zvuk ----------
    private static readonly Color BloodCol = new(0.30f, 0.015f, 0.012f);

    /// <summary>
    /// 12 častí tela: trup a rukávy (oblečenie), boky + nohy (rifle), hlava +
    /// predlaktia (pokožka), vlasy. Biela vertex farba = inštančná farba.
    /// </summary>
    private void BuildPedMeshes()
    {
        var geo = new Geo[PartCount];
        for (int k = 0; k < PartCount; k++) geo[k] = new Geo();

        // davoví chodci = nízky detail (plný model drží Peter a cutscény)
        Geo.LowDetail = true;
        try
        {
            PedModel.AddTorso(geo[PTorso], new Color(1f, 1f, 1f));
            PedModel.AddHipsPart(geo[PHips]);
            PedModel.AddHeadPart(geo[PHead]);
            PedModel.AddHairPart(geo[PHair]);
            PedModel.AddUpperArmPart(geo[PUArmL], -1);
            PedModel.AddUpperArmPart(geo[PUArmR], 1);
            PedModel.AddLowerArmPart(geo[PLArmL], -1);
            PedModel.AddLowerArmPart(geo[PLArmR], 1);
            PedModel.AddUpperLeg(geo[PULegL], -1);
            PedModel.AddUpperLeg(geo[PULegR], 1);
            PedModel.AddLowerLeg(geo[PLLegL], -1);
            PedModel.AddLowerLeg(geo[PLLegR], 1);
        }
        finally { Geo.LowDetail = false; }

        for (int k = 0; k < PartCount; k++)
        {
            var mmi = new MultiMeshInstance3D
            {
                Name = $"Chodec{k}",
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            _mm[k] = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = MeshKit.Commit(new[] { (geo[k], (Material)null) }),
                InstanceCount = MaxPeds,
            };
            mmi.Multimesh = _mm[k];
            // pokožka je hladšia a s jemným podpovrchovým rozptylom, oblečenie matné
            bool skinPart = k == PHead || k == PLArmL || k == PLArmR;
            bool hairPart = k == PHair;
            mmi.MaterialOverride = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = skinPart ? 0.56f : hairPart ? 0.52f : 0.82f,
                MetallicSpecular = skinPart ? 0.42f : 0.28f,
                SubsurfScatterEnabled = skinPart,
                SubsurfScatterStrength = skinPart ? 0.18f : 0f,
                SubsurfScatterSkinMode = true,
            };
            AddChild(mmi);
        }
    }

    /// <summary>Tmavočervená fľaká — plochý zúbkovaný disk na ceste, ring buffer.</summary>
    private void BuildBloodMesh()
    {
        var g = new Geo();
        int n = 9;
        for (int k = 0; k < n; k++)
        {
            float a0 = Mathf.Tau * k / n, a1 = Mathf.Tau * (k + 1) / n;
            float r0 = 0.42f + 0.13f * Mathf.Sin(k * 2.7f);
            float r1 = 0.42f + 0.13f * Mathf.Sin((k + 1) * 2.7f);
            g.Tri(new Vector3(0, 0, 0),
                  new Vector3(Mathf.Cos(a0) * r0, 0, Mathf.Sin(a0) * r0),
                  new Vector3(Mathf.Cos(a1) * r1, 0, Mathf.Sin(a1) * r1), BloodCol);
        }
        var mmi = new MultiMeshInstance3D
        {
            Name = "Krv",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _mmBlood = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = MeshKit.Commit(new[] { (g, (Material)null) }),
            InstanceCount = BloodMax,
        };
        mmi.Multimesh = _mmBlood;
        mmi.MaterialOverride = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.55f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        AddChild(mmi);
    }

    private void BuildThudSounds()
    {
        for (int k = 0; k < 3; k++)
            _thuds.Add(MakeWav(ThudWave(101 + k)));
        _thud = new AudioStreamPlayer3D
        {
            Name = "Úder",
            UnitSize = 40f,
            MaxDistance = 160f,
            VolumeDb = -8f,
        };
        AddChild(_thud);
    }

    /// <summary>Tupý úder tela o kapotu: nízkofrekvenčný náraz + prefiltrovaný šum.</summary>
    private static float[] ThudWave(int seed)
    {
        var rng = new RandomNumberGenerator { Seed = (ulong)seed };
        int n = (int)(Rate * 0.28f);
        var s = new float[n];
        float prev = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float env = Mathf.Exp(-t * 16f);
            prev = prev * 0.80f + rng.RandfRange(-1f, 1f) * 0.20f; // dolná priepust = tuposť
            float thump = Mathf.Sin(Mathf.Tau * (65f - t * 90f) * t) * Mathf.Exp(-t * 20f);
            s[i] = (prev * 1.6f + thump * 0.9f) * env;
        }
        return s;
    }

    private static AudioStreamWav MakeWav(float[] samples)
    {
        var wav = new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = Rate,
            Stereo = false,
            LoopMode = AudioStreamWav.LoopModeEnum.Disabled,
            LoopBegin = 0,
            LoopEnd = samples.Length,
        };
        var bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            short v = (short)(Mathf.Clamp(samples[i], -1f, 1f) * 32767f);
            bytes[i * 2] = (byte)(v & 0xff);
            bytes[i * 2 + 1] = (byte)((v >> 8) & 0xff);
        }
        wav.Data = bytes;
        return wav;
    }

    private void PlayThud(Vector2 pos, float power)
    {
        if (_thud == null || _thuds.Count == 0) return;
        _thud.Stream = _thuds[_rng.RandiRange(0, _thuds.Count - 1)];
        _thud.VolumeDb = Mathf.Lerp(-16f, -2f, power);
        _thud.PitchScale = _rng.RandfRange(0.9f, 1.1f);
        _thud.Position = new Vector3(pos.X, _hf.GetHeight(pos.X, pos.Y) + 0.5f, pos.Y);
        _thud.Play();
    }

    /// <summary>Krvavá fľaká pod telom (ring buffer inštancií).</summary>
    private void AddBlood(Vector2 pos, float groundY)
    {
        if (_mmBlood == null) return;
        int idx = _bloodNext;
        _bloodNext = (_bloodNext + 1) % BloodMax;
        var basis = new Basis(Vector3.Up, _rng.Randf() * Mathf.Tau)
            .Scaled(Vector3.One * _rng.RandfRange(0.8f, 1.35f));
        _mmBlood.SetInstanceTransform(idx, new Transform3D(basis, new Vector3(pos.X, groundY + 0.04f, pos.Y)));
    }
}
