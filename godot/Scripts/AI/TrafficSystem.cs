using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Civilná doprava: až 128 áut v jednom MultiMesh draw calle na typ karosérie.
/// Autá jazdia po cestnej sieti z OSM, brzdia pred hráčom aj pred sebou, a v
/// kruháčoch prepnú na kruhovú dráhu a dávajú prednosť. Aktívny počet sa číta
/// živo z GameConfig.TrafficDensity každý snímok — posúvač v nastaveniach platí
/// okamžite (nadbytočné autá sa skryú, uvoľnené sa hneď zapojia). Port
/// src/ai/traffic.js (zjednodušený).
/// </summary>
public partial class TrafficSystem : Node3D
{
    private sealed class Car
    {
        public int Road;
        public float T;
        public int Dir;
        public float Speed = 10;
        public float Lat = 1.75f;
        public int Mode;       // 0 = cesta, 1 = kruháč
        public int Round;
        public float Angle;
        public float ExitAngle;
        public float Turn;
        public float Scale = 1;
        public int Vt;         // typ karosérie (CarModels.Types)
        public int Slot;       // index v MultiMesh-i svojho typu
        public bool Hidden;    // skryté nad rámec aktívnej hustoty
        public bool Culled;    // skryté lebo je ďaleko od hráča (distance cull)
        public bool Braking;   // aktuálne brzdí (pre brzdové svetlá)
        public bool GlowOn;    // inštancia žiari v prídavnom MultiMesh-i
        public Vector2 Pos;    // poloha z 1. priechodu (pre brzdenie medzi autami)
    }

    private const int MaxCars = 128;  // kapacita inštancií (horná hranica hustoty)
    private const int BaseCars = 88;  // počet pri hustote 1.0 (~2× pôvodných 44)
    private static readonly Transform3D ZeroXf = new(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero);

    private List<RoadLine> _roads = new();
    private List<Car> _cars = new();
    private Car[] _vis = System.Array.Empty<Car>();
    private readonly MultiMesh[] _mm = new MultiMesh[4];
    private readonly MultiMeshInstance3D[] _mmi = new MultiMeshInstance3D[4];
    // prídavné brzdové svetlá: inštancia sa objaví len keď auto brzdí
    private readonly MultiMesh[] _brakeMm = new MultiMesh[4];
    private readonly MultiMeshInstance3D[] _brakeMmi = new MultiMeshInstance3D[4];
    private HeightField _hf;
    private OsmMap _map;
    private RoutePath _route;
    private readonly RandomNumberGenerator _rng = new() { Seed = 20260927 };

    public void Init(HeightField hf, OsmMap map, RoutePath route, Node3D parent)
    {
        _hf = hf;
        _map = map;
        _route = route;
        _roads.Clear();
        for (int i = 0; i < map.Roads.Count; i++)
        {
            var r = map.Roads[i];
            if (r.Points.Count >= 2 && r.Width >= 2.2f)
            {
                _roads.Add(r);
            }
        }
        if (_roads.Count == 0) return;

        BuildNextTable();

        // 4 typy karosérií ako web (sedan/hatch/dodávka/SUV): každý typ má
        // vlastný MultiMesh, takže 4 draw calls + sklo. Inštančná farba
        // násobí vertex farby dielov (lak biely, sklo a kolesá tmavé).
        // paleta je v sRGB, MultiMesh COLOR očakáva lineárne hodnoty
        Color CarPaint(float r, float g, float b) => new Color(r, g, b).SrgbToLinear();
        var colors = new[]
        {
            CarPaint(0.75f, 0.12f, 0.10f), CarPaint(0.16f, 0.30f, 0.62f),
            CarPaint(0.85f, 0.85f, 0.83f), CarPaint(0.12f, 0.12f, 0.13f),
            CarPaint(0.55f, 0.56f, 0.58f), CarPaint(0.20f, 0.45f, 0.25f),
            CarPaint(0.86f, 0.62f, 0.08f), CarPaint(0.45f, 0.18f, 0.52f),
        };
        for (int i = 0; i < MaxCars; i++)
        {
            int ri = _rng.RandiRange(0, _roads.Count - 1);
            _cars.Add(new Car
            {
                Road = ri,
                T = _rng.RandfRange(0, _roads[ri].Points.Count - 1.01f),
                Dir = _rng.Randf() < 0.5f ? 1 : -1,
                Speed = _rng.RandfRange(7, 14),
                Lat = 1.6f + _rng.Randf() * 0.5f,
                Scale = 0.92f + _rng.Randf() * 0.2f,
                Vt = CarModels.NextVt(i),
            });
        }
        _vis = new Car[_cars.Count];
        var perType = new int[4];
        foreach (var c in _cars) perType[c.Vt]++;
        var slots = new int[4];
        for (int t = 0; t < 4; t++)
        {
            if (perType[t] == 0) continue;
            _mmi[t] = new MultiMeshInstance3D
            {
                Name = "Doprava" + t,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            _mm[t] = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = CarModels.Build(t, lod: true),
                InstanceCount = perType[t],
            };
            _mmi[t].Multimesh = _mm[t];
            parent.AddChild(_mmi[t]);

            _brakeMmi[t] = new MultiMeshInstance3D
            {
                Name = "Brzdy" + t,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _brakeMm[t] = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = false,
                Mesh = CarModels.BuildBrakeGlow(t),
                InstanceCount = perType[t],
            };
            _brakeMmi[t].Multimesh = _brakeMm[t];
            parent.AddChild(_brakeMmi[t]);
            for (int s = 0; s < perType[t]; s++)
                _brakeMm[t].SetInstanceTransform(s, ZeroXf);
        }
        var colorIdx = new int[4];
        for (int i = 0; i < _cars.Count; i++)
        {
            var c = _cars[i];
            c.Slot = slots[c.Vt]++;
            int ci = colorIdx[c.Vt]++;
            _mm[c.Vt].SetInstanceColor(c.Slot, colors[(i + ci) % colors.Length]);
        }
        GD.Print($"[doprava] {_cars.Count} áut na {_roads.Count} cestách · typy {perType[0]}/{perType[1]}/{perType[2]}/{perType[3]} · hustota {GameConfig.TrafficDensity:F2} → aktívnych {Mathf.Clamp((int)(BaseCars * GameConfig.TrafficDensity), 8, _cars.Count)}");
    }

    private void BuildNextTable()
    {
        // _nextAtEnd[road*2 + (dir>0?0:1)] = najbližšia nadväzujúca cesta
        int n = _roads.Count;
        var table = new int[n * 2];
        for (int i = 0; i < n; i++)
        {
            var pts = _roads[i].Points;
            Vector2 endF = pts[^1], endB = pts[0];
            for (int dir = 0; dir < 2; dir++)
            {
                Vector2 e = dir == 0 ? endF : endB;
                int best = -1;
                float bd = 70f * 70f;
                for (int j = 0; j < n; j++)
                {
                    if (j == i) continue;
                    var q = _roads[j].Points;
                    float d0 = e.DistanceSquaredTo(q[0]);
                    float d1 = e.DistanceSquaredTo(q[^1]);
                    if (d0 < bd) { bd = d0; best = j * 2; }
                    if (d1 < bd) { bd = d1; best = j * 2 + 1; }
                }
                table[i * 2 + dir] = best;
            }
        }
        _nextTable = table;
    }

    private int[] _nextTable = System.Array.Empty<int>();
    /// <summary>Stredy áut vrátane výšky (Y) — bez Y by auto na moste narazilo do
    /// neviditeľnej steny auta, ktoré ide po ceste pod mostom.</summary>
    public readonly List<Vector3> Positions = new();

    public void Update(float dt, PlayerVehicle player)
    {
        if (_mm[0] == null && _mm[1] == null && _mm[2] == null && _mm[3] == null) return;
        Positions.Clear();
        // aktívny počet sa číta každý snímok — posúvač hustoty platí okamžite
        int want = Mathf.Clamp((int)(BaseCars * GameConfig.TrafficDensity), 8, _cars.Count);
        Vector2 pp = new(player.X, player.Z);
        // vizuálny distance cull: autá ďalej ako doľah sa neposielajú do MultiMeshu
        float cullR = Mathf.Min(GameConfig.RenderDistance * 0.85f, 420f);
        float cull2 = cullR * cullR;

        // 1. priechod: hustota + distance cull; viditeľné autá sa zozbierajú do _vis
        // (AI potom beží len nad nimi, brzdenie je O(vis²) namiesto O(n²))
        int vis = 0;
        for (int ci = 0; ci < _cars.Count; ci++)
        {
            var car = _cars[ci];
            if (ci >= want)
            {
                // nad rámec hustoty: auto sa skryje a nerobí AI (slot ostáva jeho)
                if (!car.Hidden)
                {
                    car.Hidden = true;
                    _mm[car.Vt].SetInstanceTransform(car.Slot, ZeroXf);
                    if (car.GlowOn)
                    {
                        _brakeMm[car.Vt].SetInstanceTransform(car.Slot, ZeroXf);
                        car.GlowOn = false;
                    }
                }
                continue;
            }
            car.Hidden = false;
            var pts = _roads[car.Road].Points;
            // distance cull: auto ďaleko od hráča sa neanimuje ani nekreslí
            Vector2 curPos = car.Mode == 0
                ? Sample(pts, car.T)
                : _map.Rounds[car.Round].Center +
                  new Vector2(Mathf.Cos(car.Angle), Mathf.Sin(car.Angle)) * (_map.Rounds[car.Round].Radius + 4f);
            float pdx = curPos.X - pp.X, pdz = curPos.Y - pp.Y;
            if (pdx * pdx + pdz * pdz > cull2)
            {
                if (!car.Culled)
                {
                    car.Culled = true;
                    _mm[car.Vt].SetInstanceTransform(car.Slot, ZeroXf);
                    if (car.GlowOn)
                    {
                        _brakeMm[car.Vt].SetInstanceTransform(car.Slot, ZeroXf);
                        car.GlowOn = false;
                    }
                }
                continue;
            }
            car.Culled = false;
            car.Pos = curPos;
            _vis[vis++] = car;
        }

        // 2. priechod: AI viditeľných áut
        for (int vi = 0; vi < vis; vi++)
        {
            var car = _vis[vi];
            var pts = _roads[car.Road].Points;
            Vector2 pos = car.Pos;
            Vector2 fwd = Forward(pts, car.T, car.Dir);
            float target = 13f;

            // prednosť hráčovi
            Vector2 toPlayer = pp - pos;
            float dp2 = toPlayer.LengthSquared();
            if (dp2 < 49f) target = 0;
            else if (dp2 < 324f && toPlayer.Dot(fwd) > 0.45f * Mathf.Sqrt(dp2)) target = 0;

            // brzdi za iným viditeľným autom
            for (int oi = 0; oi < vis; oi++)
            {
                var o = _vis[oi];
                if (o == car || o.Mode != car.Mode) continue;
                Vector2 d = o.Pos - pos;
                float d2 = d.LengthSquared();
                if (d2 < 100f && d.Dot(fwd) > 0.6f * Mathf.Sqrt(d2))
                    target = Mathf.Min(target, o.Speed * 0.7f);
            }

            if (car.Mode == 0)
            {
                // vjazd do kruháča
                for (int r = 0; r < _map.Rounds.Count; r++)
                {
                    var rb = _map.Rounds[r];
                    if (pos.DistanceTo(rb.Center) < rb.Radius + 26)
                    {
                        car.Mode = 1;
                        car.Round = r;
                        car.Angle = Mathf.Atan2(pos.Y - rb.Center.Y, pos.X - rb.Center.X);
                        car.Turn = _rng.Randf() < 0.5f ? 1 : -1;
                        car.ExitAngle = car.Angle + car.Turn * Mathf.Pi * 0.8f;
                        break;
                    }
                }
                car.T += car.Dir * car.Speed * dt / Mathf.Max(1f, SegmentLen(pts, car.T));
                if (car.T <= 0.02f || car.T >= pts.Count - 1.02f)
                {
                    int dirIdx = car.T >= pts.Count - 1.02f ? 0 : 1;
                    int next = _nextTable[car.Road * 2 + dirIdx];
                    if (next >= 0)
                    {
                        car.Road = next / 2;
                        car.Dir = (next & 1) == 0 ? 1 : -1;
                        car.T = car.Dir > 0 ? 0.02f : _roads[car.Road].Points.Count - 1.02f;
                    }
                    else
                    {
                        car.Road = _rng.RandiRange(0, _roads.Count - 1);
                        car.T = _rng.RandfRange(0, _roads[car.Road].Points.Count - 1.01f);
                        car.Dir = 1;
                    }
                    pts = _roads[car.Road].Points;
                }
            }
            else
            {
                var rb = _map.Rounds[car.Round];
                // daj prednosť autám v kruháči
                for (int oi = 0; oi < vis; oi++)
                {
                    var o = _vis[oi];
                    if (o == car || o.Mode != 1 || o.Round != car.Round) continue;
                    float da = Mathf.Wrap(o.Angle - car.Angle, 0, Mathf.Tau);
                    if (da < 0.7f) target = Mathf.Min(target, 5f);
                }
                target = Mathf.Max(target, 4f);
                car.Angle += car.Turn * car.Speed * dt / Mathf.Max(6f, rb.Radius + 4);
                Vector2 cp = rb.Center + new Vector2(Mathf.Cos(car.Angle), Mathf.Sin(car.Angle)) * (rb.Radius + 4);
                // výjazd
                if (Mathf.Wrap((car.Angle - car.ExitAngle) * car.Turn, 0, Mathf.Tau) < 0.25f)
                {
                    int best = -1;
                    float bd = 40f * 40f;
                    for (int j = 0; j < _roads.Count; j++)
                    {
                        var q = _roads[j].Points;
                        for (int k = 0; k < q.Count; k += 8)
                        {
                            float d = cp.DistanceSquaredTo(q[k]);
                            if (d < bd) { bd = d; best = j; }
                        }
                    }
                    if (best >= 0)
                    {
                        car.Mode = 0;
                        car.Road = best;
                        float bt = 0, bdd = float.MaxValue;
                        var q = _roads[best].Points;
                        for (int k = 0; k < q.Count; k++)
                        {
                            float d = cp.DistanceSquaredTo(q[k]);
                            if (d < bdd) { bdd = d; bt = k; }
                        }
                        car.T = Mathf.Clamp(bt, 0.02f, q.Count - 1.02f);
                        car.Dir = 1;
                    }
                }
                pos = cp;
                fwd = new Vector2(Mathf.Cos(car.Angle + car.Turn * Mathf.Pi * 0.5f), Mathf.Sin(car.Angle + car.Turn * Mathf.Pi * 0.5f));
            }

            bool braking = target < car.Speed - 0.6f || (target < 0.4f && car.Speed > 0.3f);
            car.Braking = braking;
            car.Speed = Mathf.MoveToward(car.Speed, target, (target < car.Speed ? 9f : 3.5f) * dt);
            Vector2 finalPos = car.Mode == 0 ? Sample(_roads[car.Road].Points, car.T) : pos;
            // výška rešpektuje mostovú palubu trasy 513 (WheelGroundY), inak by
            // autá na moste išli po dne údolia pod ním
            float s = 0, lat = 0;
            if (_route != null)
            {
                s = _route.NearestS(finalPos);
                lat = _route.LateralAt(s, finalPos);
            }
            float y = _hf.WheelGroundY(finalPos.X, finalPos.Y, s, lat) + 0.02f;
            Positions.Add(new Vector3(finalPos.X, y, finalPos.Y));
            float heading = Mathf.Atan2(fwd.X, fwd.Y);
            var basis = new Basis(Vector3.Up, heading).Scaled(Vector3.One * car.Scale);
            var xf = new Transform3D(basis, new Vector3(finalPos.X, y, finalPos.Y));
            _mm[car.Vt].SetInstanceTransform(car.Slot, xf);
            if (braking)
            {
                _brakeMm[car.Vt].SetInstanceTransform(car.Slot, xf);
                car.GlowOn = true;
            }
            else if (car.GlowOn)
            {
                _brakeMm[car.Vt].SetInstanceTransform(car.Slot, ZeroXf);
                car.GlowOn = false;
            }
        }
    }

    private static Vector2 Sample(List<Vector2> pts, float t)
    {
        int i = Mathf.Clamp((int)t, 0, pts.Count - 2);
        float f = Mathf.Clamp(t - i, 0, 1);
        return pts[i].Lerp(pts[i + 1], f);
    }

    private static Vector2 Forward(List<Vector2> pts, float t, int dir)
    {
        int i = Mathf.Clamp((int)t, 0, pts.Count - 2);
        Vector2 d = (pts[i + 1] - pts[i]).Normalized();
        return dir > 0 ? d : -d;
    }

    private static float SegmentLen(List<Vector2> pts, float t)
    {
        int i = Mathf.Clamp((int)t, 0, pts.Count - 2);
        return Mathf.Max(0.5f, pts[i].DistanceTo(pts[i + 1]));
    }
}
